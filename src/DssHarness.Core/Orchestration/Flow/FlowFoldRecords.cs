using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Results;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// The run's write-ahead ledger of its folds, <c>folds.jsonl</c>: each fold a <c>fold</c> or a <c>delete-agent</c> step
/// made, every path it meant to write with the digest the main tree held there before, written before the verb is called,
/// and the digest it left there after - so nothing reaches the main tree unrecorded, and a crash between the two leaves an
/// intent the next attempt settles - and each commit a <c>commit</c> step made of them, its staged set written before the
/// first <c>git add</c> and marked committed after; and each time an agent's own change left it otherwise. What an entry
/// took of its agent's own change is kept in a file of its own by the entry's id (<see cref="FlowOwnChanges"/>), so the
/// ledger stays as small as the paths it names. Written a line for each change (<see cref="FlowFoldChange"/>), inside the
/// run's own section, and read as what its lines come to (<see cref="EntryLog{TFile, TLine}"/>). An earlier release kept it
/// whole in <c>folds.json</c>, in schema 1, which is read as it stands until a change of it is written.
/// </summary>
/// <param name="Schema">The schema of the ledger whole, 1, which a document of an earlier release says; a log of its changes says its own.</param>
/// <param name="Run">The run's name.</param>
/// <param name="Folds">Every fold the run made or meant to make, in the order intended.</param>
public sealed record FlowFoldLedgerFile(int Schema, string Run, IReadOnlyList<FlowFoldEntry> Folds) : ILoggedRecord<FlowFoldLedgerFile, FlowFoldChange>
{
    /// <summary>The ledger's folds, by the place each one's id says.</summary>
    internal static readonly NumberedEntries<FlowFoldEntry> FoldsById = new(FlowFoldEntry.IdPrefix);

    /// <summary>The ledger's commits, by the place each one's id says.</summary>
    internal static readonly NumberedEntries<FlowCommitEntry> CommitsById = new(FlowCommitEntry.IdPrefix);

    /// <summary>The ledger's moves, by the place each one's id says.</summary>
    internal static readonly NumberedEntries<FlowOwnMove> MovesById = new(FlowOwnMove.IdPrefix);

    /// <summary>Every commit a <c>commit</c> step of the run staged, in the order staged; none in a ledger written before there were any.</summary>
    public IReadOnlyList<FlowCommitEntry> Commits { get; init; } = [];

    /// <summary>
    /// Every time an agent's own change left it other than by a fold of the run, in the order written; none in a ledger
    /// written before there were any.
    /// </summary>
    public IReadOnlyList<FlowOwnMove> Moves { get; init; } = [];

    /// <summary>What is wrong with a ledger read whole, its entries held as one change of a ledger before any (<see cref="FlowFoldChange.Problem"/>); null when nothing is.</summary>
    public string? Problem()
        => new SchemaAlone(Schema).Problem(WholeSchema)
            ?? (string.IsNullOrWhiteSpace(Run) ? "it names no run"
            : Whole()?.Problem(Begun(Run)));

    /// <summary>What the folds found by each of these keys are found for: nothing the ledger is asked each step looks through it whole, whose work they hold among it (<see cref="FoldsOfWork"/>).</summary>
    private enum FoundFor
    {
        /// <summary>Every fold of the agent.</summary>
        Agent,

        /// <summary>Every fold the step's instance made.</summary>
        Step,

        /// <summary>Every settled fold the run's graph has not taken.</summary>
        Ungraphed,

        /// <summary>Every settled fold that names the path.</summary>
        Settled,

        /// <summary>Every fold a commit owes the path of (<see cref="FlowFoldPath.Owed"/>).</summary>
        Owed,

        /// <summary>Every fold whose change of the path no commit of the run took, and git ignored when last asked: apart from those owed, so one more of a path git ignores reads none of them.</summary>
        Ignored,

        /// <summary>Every fold that may have changed the path in the main tree (<see cref="FlowFoldEntry.MayHaveChanged"/>).</summary>
        Changed,

        /// <summary>Every fold that may have ended part way through its write (<see cref="FlowFoldEntry.MayBePartWay"/>).</summary>
        PartWay,
    }

    private KeptIndex<FlowFoldEntry, (FoundFor For, string Key)> _folds;
    private KeptIndex<FlowCommitEntry, (string? State, string? Of, string? Repository)> _commits;
    private KeptIndex<FlowOwnMove, (string Path, string? Agent)> _moves;

    /// <summary>The folds by whose work each may hold: the carrier of the work item its step stands in, and the agent.</summary>
    private KeptIndex<FlowFoldEntry, (string? Carrier, string? Agent)> _foldsOfWork;

    /// <summary>The moves by whose work each may hold, as the folds are.</summary>
    private KeptIndex<FlowOwnMove, (string? Carrier, string? Agent)> _movesOfWork;

    private EntryIndex<FlowFoldEntry, (FoundFor For, string Key)> FoldsFound => _folds.Of(Folds, KeysOf);

    private EntryIndex<FlowCommitEntry, (string? State, string? Of, string? Repository)> CommitsFound => _commits.Of(Commits, KeysOf);

    private EntryIndex<FlowOwnMove, (string Path, string? Agent)> MovesFound => _moves.Of(Moves, KeysOf);

    private static IEnumerable<(FoundFor, string)> KeysOf(FlowFoldEntry fold)
        =>
        [
            (FoundFor.Agent, fold.Agent),
            (FoundFor.Step, fold.Instance),
            .. fold.Settled && fold.Graphed != true ? [(FoundFor.Ungraphed, string.Empty)] : Array.Empty<(FoundFor, string)>(),
            .. fold.Settled ? fold.Paths.Select(path => (FoundFor.Settled, path.Path)) : [],
            .. fold.Paths.Where(path => path.Uncommitted).Select(path => (path.Owed ? FoundFor.Owed : FoundFor.Ignored, path.Path)),
            .. fold.Paths.Where(fold.MayHaveChanged).Select(path => (FoundFor.Changed, path.Path)),
            .. fold.MayBePartWay ? [(FoundFor.PartWay, string.Empty)] : Array.Empty<(FoundFor, string)>(),
        ];

    /// <summary>
    /// A commit is found by its state in its repository, by that of its step's alone, and by each fold it took, whatever its state; a staged set by its step in
    /// any repository too, and one of a submodule by that submodule, whatever its state.
    /// </summary>
    private static IEnumerable<(string?, string?, string?)> KeysOf(FlowCommitEntry commit)
        =>
        [
            (commit.State, null, commit.Repository),
            (commit.State, commit.Instance, commit.Repository),
            .. commit.State == FlowCommitEntry.Staged ? [(commit.State, commit.Instance, EveryRepository)] : Array.Empty<(string?, string?, string?)>(),
            .. commit.Repository is { } submodule ? [(null, null, submodule)] : Array.Empty<(string?, string?, string?)>(),
            .. commit.Folds.Select(fold => ((string?)null, (string?)fold, (string?)null)),
        ];

    /// <summary>What a staged set is found by whatever repository it is of: no path of a submodule.</summary>
    private const string EveryRepository = "*";

    /// <summary>What an entry of the ledger is found by for whose work it may hold: the carrier of the work item the step that made it stands in, where one did, and its agent.</summary>
    private static IEnumerable<(string?, string?)> WorkOf(FlowInstanceTree ids, string? instance, string agent)
        => instance is null ? [(null, agent)] : [(FlowItems.CarrierOf(ids, instance), null), (null, agent)];

    /// <summary>The keys <see cref="WorkOf(FlowInstanceTree, string?, string)"/> gives the entries of any of <paramref name="carriers"/> or <paramref name="agents"/>.</summary>
    private static IEnumerable<(string?, string?)> WorkOf(IEnumerable<string> carriers, IEnumerable<string> agents)
        => carriers.Select(carrier => ((string?)carrier, (string?)null)).Concat(agents.Select(agent => ((string?)null, (string?)agent)));

    /// <summary>A move after a fold is found by each path it names, with the agent a step of the run made it of; with none where a command run by hand did.</summary>
    private static IEnumerable<(string, string?)> KeysOf(FlowOwnMove move)
        => move.After is null ? [] : move.Paths.Select(path => (path, move.Instance is null ? null : move.Agent));

    /// <summary>Every fold of <paramref name="agent"/>, in the order intended.</summary>
    /// <param name="agent">The agent.</param>
    internal IReadOnlyList<FlowFoldEntry> FoldsOfAgent(string agent) => FoldsFound.Of([(FoundFor.Agent, agent)]);

    /// <summary>Every fold of <paramref name="agent"/>, the newest first.</summary>
    /// <param name="agent">The agent.</param>
    internal IEnumerable<FlowFoldEntry> NewestFoldsOfAgent(string agent) => FoldsFound.NewestFirst((FoundFor.Agent, agent));

    /// <summary>Every fold the steps of the instances <paramref name="steps"/> made, in the order intended.</summary>
    /// <param name="steps">The instances.</param>
    internal IReadOnlyList<FlowFoldEntry> FoldsOfSteps(params IEnumerable<string> steps) => FoldsFound.Of(steps.Select(step => (FoundFor.Step, step)));

    /// <summary>
    /// Every fold that may hold work of the work items <paramref name="carriers"/> carry, in the order intended: each a step
    /// made that stands in one of them, and each of one of <paramref name="agents"/>. However many others the run folded,
    /// none of them is looked at.
    /// </summary>
    /// <param name="ids">The run's instances, which say whose item a step stands in.</param>
    /// <param name="carriers">Each instance that carries one of those items (<see cref="FlowItems.CarriersOf"/>).</param>
    /// <param name="agents">Each agent their steps worked in (<see cref="FlowItems.AgentsOf"/>).</param>
    internal IReadOnlyList<FlowFoldEntry> FoldsOfWork(FlowInstanceTree ids, IEnumerable<string> carriers, IEnumerable<string> agents)
        => _foldsOfWork.Of(Folds, fold => WorkOf(ids, fold.Instance, fold.Agent), ids).Of(WorkOf(carriers, agents));

    /// <summary>Every move that may hold work of the work items <paramref name="carriers"/> carry, in the order written, as <see cref="FoldsOfWork"/> finds the folds.</summary>
    /// <param name="ids">The run's instances, which say whose item a step stands in.</param>
    /// <param name="carriers">Each instance that carries one of those items.</param>
    /// <param name="agents">Each agent their steps worked in.</param>
    internal IReadOnlyList<FlowOwnMove> MovesOfWork(FlowInstanceTree ids, IEnumerable<string> carriers, IEnumerable<string> agents)
        => _movesOfWork.Of(Moves, move => WorkOf(ids, move.Instance, move.Agent), ids).Of(WorkOf(carriers, agents));

    /// <summary>Every commit that took any of <paramref name="folds"/>, in the order staged, whatever became of it.</summary>
    /// <param name="folds">The folds' ids.</param>
    internal IReadOnlyList<FlowCommitEntry> CommitsThatTook(IEnumerable<string> folds) => CommitsFound.Of(folds.Select(fold => ((string?)null, (string?)fold, (string?)null)));

    /// <summary>Every settled fold the run's graph has not taken yet, in the order intended.</summary>
    internal IReadOnlyList<FlowFoldEntry> UngraphedFolds => FoldsFound.Of([(FoundFor.Ungraphed, string.Empty)]);

    /// <summary>Every fold that may have ended part way through its write and is its agent's newest, in the order intended: one its agent folded again after is that fold's.</summary>
    internal IEnumerable<FlowFoldEntry> FoldsPartWay
        => FoldsFound.Of([(FoundFor.PartWay, string.Empty)]).Where(fold => NewestFoldsOfAgent(fold.Agent).First().Id == fold.Id);

    /// <summary>
    /// Every fold that says otherwise of a path than git answers now, in the order intended: each that a commit owes one of
    /// <paramref name="ignored"/>, and each that says one of <paramref name="others"/>, which no commit took, is ignored.
    /// </summary>
    /// <param name="ignored">The paths git ignores.</param>
    /// <param name="others">The paths it does not.</param>
    internal IReadOnlyList<FlowFoldEntry> FoldsMarkedOtherwise(IEnumerable<string> ignored, IEnumerable<string> others)
        => FoldsFound.Of([.. ignored.Select(path => (FoundFor.Owed, path)), .. others.Select(path => (FoundFor.Ignored, path))]);

    /// <summary>
    /// What tells what a commit owes at each of <paramref name="paths"/>, in the order intended: every fold it owes one of,
    /// and the newest settled fold that names each.
    /// </summary>
    /// <param name="paths">The paths.</param>
    internal IReadOnlyList<FlowFoldEntry> FoldsThatOwe(IReadOnlyCollection<string> paths)
        => FoldsFound.Of(paths.Select(path => (FoundFor.Owed, path)), newestOf: paths.Select(path => (FoundFor.Settled, path)));

    /// <summary>The newest fold that may have changed <paramref name="path"/> in the main tree (<see cref="FlowFoldEntry.MayHaveChanged"/>); null where none may.</summary>
    /// <param name="path">The path.</param>
    internal FlowFoldEntry? NewestFoldThatChanged(string path) => FoldsFound.NewestFirst((FoundFor.Changed, path)).FirstOrDefault();

    /// <summary>
    /// The newest fold a move of <paramref name="path"/> comes after, that a command run by hand made, or a step of
    /// <paramref name="agent"/>: null where there is none. Folds are only added, so the newest move of them comes after the
    /// newest fold any of them does.
    /// </summary>
    /// <param name="path">The path.</param>
    /// <param name="agent">The agent.</param>
    internal string? NewestFoldMovedAfter(string path, string agent)
        => new[] { null, agent }
            .Select(by => MovesFound.NewestFirst((path, by)).FirstOrDefault()?.After)
            .OfType<string>()
            .MaxBy(id => OrchestrationRules.PlaceOf(id, FlowFoldEntry.IdPrefix));

    /// <summary>The staged sets the commit step <paramref name="instance"/> made that nothing settled yet, in the order staged.</summary>
    /// <param name="instance">The step's instance.</param>
    internal IReadOnlyList<FlowCommitEntry> StagedBy(string instance) => CommitsFound.Of([(FlowCommitEntry.Staged, instance, EveryRepository)]);

    /// <summary>Every commit made in one repository, or only those of the commit step <paramref name="instance"/>, the newest first.</summary>
    /// <param name="instance">The step's instance; null for every one of the run's.</param>
    /// <param name="repository">The submodule, by its path from the tree's root; null for the tree's own repository.</param>
    internal IEnumerable<FlowCommitEntry> NewestCommits(string? instance = null, string? repository = null) => CommitsFound.NewestFirst((FlowCommitEntry.Committed, instance, repository));

    /// <summary>
    /// The newest commit made in each submodule, the innermost before the one around it: the order they are published in, for each stands in the one after. None
    /// where the run made none in any.
    /// </summary>
    internal IReadOnlyList<FlowCommitEntry> NewestInSubmodules
        => [.. Submodules.OrderByDescending(path => path.Count(letter => letter == '/')).ThenBy(path => path, StringComparer.Ordinal).Select(path => NewestCommits(repository: path).FirstOrDefault()).OfType<FlowCommitEntry>()];

    /// <summary>The newest entry of a commit in <paramref name="submodule"/>, whatever became of it: it says which branch the run's work there is on. Null where the run staged nothing there.</summary>
    /// <param name="submodule">The submodule, by its path from the tree's root.</param>
    internal FlowCommitEntry? NewestIn(string submodule) => CommitsFound.NewestFirst((null, null, submodule)).FirstOrDefault();

    /// <summary>Every submodule the run staged a commit in, by its path from the tree's root, in order.</summary>
    internal IReadOnlyList<string> Submodules => [.. Commits.Select(commit => commit.Repository).OfType<string>().Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];

    /// <summary>The fold named, or null where the ledger holds none.</summary>
    /// <param name="id">The fold's id.</param>
    public FlowFoldEntry? Of(string id) => FoldsById.Of(Folds, id);

    /// <summary>The commit named, or null where the ledger holds none.</summary>
    /// <param name="id">The commit's id.</param>
    public FlowCommitEntry? CommitOf(string id) => CommitsById.Of(Commits, id);

    /// <summary>The schema the log of a ledger's changes says.</summary>
    static int ILoggedRecord<FlowFoldLedgerFile, FlowFoldChange>.LogSchema => WholeSchema + 1;

    private const int WholeSchema = 1;

    /// <summary>The ledger of a run before any fold of it.</summary>
    /// <param name="run">The run's name.</param>
    public static FlowFoldLedgerFile Begun(string run) => new(WholeSchema, run, []);

    /// <summary>The ledger with <paramref name="line"/> taken in: each entry it names over the one of its id, or after the last.</summary>
    /// <param name="line">The change, which may follow what the ledger holds (<see cref="FlowFoldChange.Problem"/>).</param>
    public FlowFoldLedgerFile With(FlowFoldChange line)
    {
        ArgumentNullException.ThrowIfNull(line);

        IReadOnlyList<FlowFoldEntry> putFolds = line.Folds ?? [];
        IReadOnlyList<FlowCommitEntry> putCommits = line.Commits ?? [];
        IReadOnlyList<FlowOwnMove> putMoves = line.Moves ?? [];
        var folds = FoldsById.With(Folds, putFolds);
        var commits = CommitsById.With(Commits, putCommits);
        var moves = MovesById.With(Moves, putMoves);

        return this with
        {
            Folds = folds,
            Commits = commits,
            Moves = moves,
            _folds = _folds.With(Folds, folds, FoldsById.PlacesOf(putFolds)),
            _commits = _commits.With(Commits, commits, CommitsById.PlacesOf(putCommits)),
            _moves = _moves.With(Moves, moves, MovesById.PlacesOf(putMoves)),
            _foldsOfWork = _foldsOfWork.With(Folds, folds, FoldsById.PlacesOf(putFolds)),
            _movesOfWork = _movesOfWork.With(Moves, moves, MovesById.PlacesOf(putMoves)),
        };
    }

    /// <summary>Every entry of the ledger as one change; null where it holds none.</summary>
    public FlowFoldChange? Whole()
        => Folds.Count + Commits.Count + Moves.Count == 0 ? null
            : new(Held(Folds), Held(Commits), Held(Moves));

    private static IReadOnlyList<T>? Held<T>(IReadOnlyList<T> entries) => entries.Count == 0 ? null : entries;
}

/// <summary>
/// One change of the run's ledger of its folds, as a line of <c>folds.jsonl</c> holds it: each fold, commit and move it
/// makes or changes, whole, by its id - so what belongs together is there together or not at all, a commit made and each
/// path of each fold it took among it.
/// </summary>
/// <param name="Folds">The folds made or changed; null where none was.</param>
/// <param name="Commits">The commits made or changed; null where none was.</param>
/// <param name="Moves">The moves made; null where none was.</param>
public sealed record FlowFoldChange(
    IReadOnlyList<FlowFoldEntry>? Folds = null,
    IReadOnlyList<FlowCommitEntry>? Commits = null,
    IReadOnlyList<FlowOwnMove>? Moves = null) : ILoggedLine<FlowFoldLedgerFile>
{
    /// <summary>
    /// Why this change may not follow what <paramref name="file"/> holds, said of the ledger as its subject; null where it
    /// may: each entry right by itself and numbered where it stands, and each one it names there once the change is made.
    /// What an entry it changes said for good it says still - whose fold it is, that its write began, the commit made - for
    /// entries before it were held to that.
    /// </summary>
    /// <param name="file">The ledger as the changes before this one left it.</param>
    public string? Problem(FlowFoldLedgerFile file)
    {
        ArgumentNullException.ThrowIfNull(file);

        IReadOnlyList<FlowFoldEntry> folds = Folds ?? [];
        IReadOnlyList<FlowCommitEntry> commits = Commits ?? [];
        IReadOnlyList<FlowOwnMove> moves = Moves ?? [];

        var entry = folds.Count + commits.Count + moves.Count == 0 ? "it makes and changes nothing"
            : folds.FirstOrDefault(fold => fold.Problem() is not null) is { } wrong ? $"its fold '{wrong.Id}': {wrong.Problem()}"
            : FlowFoldLedgerFile.FoldsById.OutOfOrder(file.Folds, folds) is { } misnumbered ? $"its fold '{misnumbered.Id}' is out of order: ids are f<n>, in the order intended"
            : commits.FirstOrDefault(commit => commit.Problem() is not null) is { } faulty ? $"its commit '{faulty.Id}': {faulty.Problem()}"
            : FlowFoldLedgerFile.CommitsById.OutOfOrder(file.Commits, commits) is { } outOfOrder ? $"its commit '{outOfOrder.Id}' is out of order: ids are c<n>, in the order staged"
            : moves.FirstOrDefault(move => move.Problem() is not null) is { } unsound ? $"its move '{unsound.Id}': {unsound.Problem()}"
            : FlowFoldLedgerFile.MovesById.OutOfOrder(file.Moves, moves) is { } astray ? $"its move '{astray.Id}' is out of order: ids are m<n>, in the order written"
            : null;

        if (entry is not null)
        {
            return entry;
        }

        var after = file.With(this);

        foreach (var commit in commits)
        {
            if (file.CommitOf(commit.Id)?.State == FlowCommitEntry.Committed)
            {
                return $"its commit '{commit.Id}' was made, and nothing changes it after";
            }

            if (commit.Within?.FirstOrDefault(within => after.CommitOf(within) is not { State: FlowCommitEntry.Committed, Repository: not null }) is { } untold)
            {
                return $"its commit '{commit.Id}' settles '{untold}', which it holds as no commit made in a submodule";
            }

            if (commit.Folds.FirstOrDefault(fold => after.Of(fold) is null) is { } unknown)
            {
                return $"its commit '{commit.Id}' names the fold '{unknown}', which it holds none of";
            }
        }

        foreach (var fold in folds)
        {
            if (file.Of(fold.Id) is { } was && (was.Agent != fold.Agent || (was.Began == true && fold.Began != true)))
            {
                return $"its fold '{fold.Id}' says no more whose it is, or that its write began";
            }

            if (fold.Paths.FirstOrDefault(path => path.Committed is { } id && after.CommitOf(id)?.State != FlowCommitEntry.Committed) is { } untaken)
            {
                return $"its fold '{fold.Id}' says '{untaken.Path}' was committed by '{untaken.Committed}', which it holds as no commit made";
            }

            if (fold.Again?.FirstOrDefault(told => !FlowFoldEntry.IsBefore(told.Fold, fold.Id) || after.Of(told.Fold) is not { Began: true } first || first.Agent != fold.Agent) is { } again)
            {
                return $"its fold '{fold.Id}' told '{again.Path}' again of '{again.Fold}', which is no fold of its agent's before it whose write began";
            }
        }

        return moves.FirstOrDefault(move => move.After is { } before && after.Of(before) is null) is { } nowhere
            ? $"a move of it comes after the fold '{nowhere.After}', which it holds none of"
            : null;
    }
}

/// <summary>
/// One commit a <c>commit</c> step made of the folds upstream of it: the paths it stages with what each holds, the folds
/// they settle and the HEAD it commits on, written before the first <c>git add</c>; then committed, with the commit's id,
/// or unstaged, where git refused the commit or a later attempt found no commit took it. A commit made of it that was not
/// its alone - a hook staged more, or git left a path of it out - is kept beside it (<see cref="Strayed"/>), the set left
/// staged for the step's next attempt to settle. Or a commit a step made of config.json alone, which it wrote itself
/// (<see cref="FoldLedger.OwnAsync"/>): it settles no fold, and is written once it is made.
/// </summary>
/// <param name="Id">The entry's id: <c>c&lt;n&gt;</c>, in the order staged.</param>
/// <param name="Instance">The commit step's instance.</param>
/// <param name="Attempt">The attempt of that instance that staged it.</param>
/// <param name="State"><c>staged</c> (written before the first <c>git add</c>, nothing after yet), <c>committed</c> or <c>unstaged</c> - its paths owed still.</param>
/// <param name="Head">The commit HEAD named when it was staged; null where the branch had none yet.</param>
/// <param name="Paths">Each path it stages, with what the main tree holds there, in order.</param>
/// <param name="Folds">The ledger's folds those paths settle, by id, in order.</param>
/// <param name="StagedAt">When it was written.</param>
/// <param name="SettledAt">When it was committed or unstaged; null while it is staged.</param>
/// <param name="Sha">The commit that took its paths - the one it made, or HEAD where an earlier commit had taken them all; null unless it is committed.</param>
/// <param name="Strayed">The commit an attempt made of it that was not its alone, with what it took besides and what of it it left out; null where none was.</param>
/// <param name="Repository">The submodule it is a commit of, by its path from the tree's root; null for the tree's own repository. Its paths are from the tree's root whichever it is, and its commits the repository's own.</param>
/// <param name="Branch">The branch of that submodule it is made on, the run's own there; null for the tree's own repository, where it is the one the run started on.</param>
/// <param name="Within">The commits in submodules it settles, by id: those whose commit it records. A path one of them took is taken by it, for only then does the tree hold it. Null where it records none.</param>
public sealed record FlowCommitEntry(
    string Id,
    string Instance,
    int Attempt,
    string State,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? Head,
    IReadOnlyList<FlowCommitPath> Paths,
    IReadOnlyList<string> Folds,
    [property: JsonConverter(typeof(FlowTimeConverter))] DateTimeOffset StagedAt,
    [property: JsonConverter(typeof(FlowTimeConverter)), JsonIgnore(Condition = JsonIgnoreCondition.Never)] DateTimeOffset? SettledAt = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? Sha = null,
    FlowCommitStray? Strayed = null,
    string? Repository = null,
    string? Branch = null,
    IReadOnlyList<string>? Within = null) : IRecordEntry
{
    /// <summary>The state an entry is written in before its first <c>git add</c>.</summary>
    public const string Staged = "staged";

    /// <summary>The state of an entry whose paths a commit took.</summary>
    public const string Committed = "committed";

    /// <summary>The state of an entry no commit took - git refused it, or a later attempt found none had - its paths unstaged and owed still; or one staged before a commit made meanwhile, what took it kept in an entry after that one (<see cref="FoldLedger.Committed"/>).</summary>
    public const string Unstaged = "unstaged";

    /// <summary>The states an entry stands in.</summary>
    public static readonly IReadOnlyList<string> States = [Staged, Committed, Unstaged];

    /// <summary>The one path a run commits that no fold brought: config.json, which it writes itself.</summary>
    internal const string OwnPath = DssHarness.Core.Repository.HarnessLayout.ConfigFileRelative;

    /// <summary>Whether it is a commit made of config.json alone, which settles no fold.</summary>
    private bool IsOwn => State == Committed && Paths is [{ Path: OwnPath }];

    /// <summary>What a commit's id begins with, before its place.</summary>
    internal const string IdPrefix = "c";

    /// <summary>The id the <paramref name="n"/>-th commit of a run takes.</summary>
    /// <param name="n">Its place, from 1.</param>
    public static string IdOf(int n) => OrchestrationRules.Numbered(IdPrefix, n);

    /// <summary>Whether <paramref name="id"/> is a commit's id, <c>c&lt;n&gt;</c> from 1.</summary>
    /// <param name="id">The id, as a ledger writes it.</param>
    public static bool IsId(string? id) => OrchestrationRules.IsNumbered(id, IdPrefix);

    private static bool IsBefore(string id, string other) => OrchestrationRules.PlaceOf(id, IdPrefix) < OrchestrationRules.PlaceOf(other, IdPrefix);

    /// <summary>What is wrong with this entry; null when nothing is.</summary>
    public string? Problem()
        => !IsId(Id) ? $"'{Id}' is not a commit's id"
            : !FlowInstanceId.IsId(Instance) ? $"'{Instance}' is not an instance id"
            : Attempt < 1 ? $"its attempt is {Attempt.ToString(CultureInfo.InvariantCulture)}, and the first is 1"
            : !States.Contains(State, StringComparer.Ordinal) ? $"'{State}' is not a state a commit stands in"
            : (OrchestrationRules.CommitProblem(Head, "head") ?? OrchestrationRules.CommitProblem(Sha, "commit")) is { } commit ? commit
            : (State == Staged) != (SettledAt is null) ? "it is settled exactly when it is no longer staged"
            : (State == Committed) != (Sha is not null) ? "it names the commit that took its paths exactly where it is committed"
            : Repository is not null && OrchestrationRules.RelativePathProblem(Repository, "the submodule it is a commit of") is { } nowhere ? nowhere
            : (Repository is null) != string.IsNullOrWhiteSpace(Branch) ? "it names the branch it is made on exactly where it is a commit of a submodule"
            : Within?.FirstOrDefault(within => !IsId(within) || !IsBefore(within, Id)) is { } later ? $"it settles '{later}', which is no commit staged before it"
            : Paths.Count == 0 ? "it stages no path"
            : Paths.FirstOrDefault(path => path.Problem() is not null) is { } wrong ? wrong.Problem()
            : Paths.GroupBy(path => path.Path, StringComparer.Ordinal).FirstOrDefault(group => group.Count() > 1) is { } twice ? $"'{twice.Key}' is named twice"
            : (Folds.Count == 0 && !IsOwn) || !Folds.All(FlowFoldEntry.IsId) ? "it names the folds its paths settle, by id"
            : Folds.Distinct(StringComparer.Ordinal).Count() != Folds.Count ? "it names a fold twice"
            : Strayed?.Problem() is { } stray ? $"the commit made of it that was not its alone: {stray}"
            : Strayed?.Besides.FirstOrDefault(path => Paths.Any(staged => staged.Path == path)) is { } own ? $"it says its commit took '{own}' besides it, which it stages"
            : Strayed?.Without.FirstOrDefault(path => !Paths.Any(staged => staged.Path == path)) is { } foreign ? $"it says its commit left out '{foreign}', which it does not stage"
            : null;
}

/// <summary>
/// The commit an attempt of a <c>commit</c> step made of its staged set that was not the set's alone: a hook staged more
/// into it, or git left a path of the set out - read from what the commit changes against its parent, or holds where it has
/// none. It is left as it is, a person's to keep or undo.
/// </summary>
/// <param name="Sha">The commit made.</param>
/// <param name="Besides">The paths it took that the set does not stage, in git's order.</param>
/// <param name="Without">The paths of the set it did not take, in the set's order.</param>
public sealed record FlowCommitStray(string Sha, IReadOnlyList<string> Besides, IReadOnlyList<string> Without)
{
    /// <summary>What is wrong with this record; null when nothing is.</summary>
    public string? Problem()
        => string.IsNullOrWhiteSpace(Sha) ? "it names no commit"
            : OrchestrationRules.CommitProblem(Sha, "commit") is { } commit ? commit
            : Besides.Count == 0 && Without.Count == 0 ? "it names nothing the commit took besides the set, nor anything it left out"
            : Besides.Concat(Without).Select(path => OrchestrationRules.RelativePathProblem(path, "a path it names")).FirstOrDefault(problem => problem is not null) is { } path ? path
            : null;
}

/// <summary>One path a commit stages, with what the main tree holds there as it is staged.</summary>
/// <param name="Path">The path, relative to the tree and spelt with forward slashes.</param>
/// <param name="Digest">The SHA-256 the main tree holds there; null where it holds no file - a deletion staged, or a submodule.</param>
/// <param name="Commit">The commit it records of the submodule at the path, one the run made there; null for a file.</param>
public sealed record FlowCommitPath(string Path, [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? Digest, string? Commit = null)
{
    /// <summary>What is wrong with this path; null when nothing is.</summary>
    public string? Problem()
        => OrchestrationRules.RelativePathProblem(Path, "a committed path") ?? OrchestrationRules.DigestProblem(Digest, Path, allowNone: true)
            ?? OrchestrationRules.CommitProblem(Commit, "a submodule's commit") ?? (Commit is not null && Digest is not null ? $"'{Path}' is a submodule's commit and a file's digest at once" : null);
}

/// <summary>One fold of the run's ledger: who made it, what it meant to write, and what became of it.</summary>
/// <param name="Id">The entry's id: <c>f&lt;n&gt;</c>, in the order intended.</param>
/// <param name="Instance">The step instance that made it.</param>
/// <param name="Attempt">The attempt of that instance that made it.</param>
/// <param name="Type">The step's type: <c>fold</c> or <c>delete-agent</c>.</param>
/// <param name="Agent">The agent whose work it folds.</param>
/// <param name="State">
/// What became of it: <c>intended</c> (written before the verb is called, and nothing after yet), <c>writing</c> (the verb
/// holds the main tree's lock and begins its write), <c>written</c> (its write is done, or threw part way, and what it left
/// at each path is recorded under that lock, before it let it go; what the verb answered not yet), <c>applied</c> (the
/// verb went through), <c>stopped</c> (it stopped, 21: part way, or - a stop of the step - before it wrote anything),
/// <c>refused</c> (it refused, writing nothing: its trees moved, or a holder stood in the way), <c>failed</c> (it failed
/// otherwise, after it may have written part of it) or <c>interrupted</c> (a crash, or a throw out of the verb, cut it off
/// after its intent, settled by the step: with what it recorded it left, where it was written; as it found each path,
/// where it never began to write; and read from the tree, under its lock, where it was cut off part way through its write,
/// or is an intent whose verb records nothing of its write - <paramref name="ReadFromTree"/>). Each but an intent, a write
/// begun and a refusal says what the main tree held at each path once it was settled.
/// </param>
/// <param name="IntendedAt">When its intent was written.</param>
/// <param name="Paths">Every path it meant to write in the main tree, the registry files its rows change among them, in order.</param>
/// <param name="Rows">The ids of the rows it meant to apply, in order.</param>
/// <param name="SettledAt">When what it left, and then what became of it, was written; null while it is intended or writing.</param>
/// <param name="Graphed">
/// Whether the run's codebase graph took the paths it changed: true once the graph's base was synced by them; null until
/// then - a sync of them that failed, was stopped or was cut off owes them still - and in a run with no graph.
/// </param>
/// <param name="ReadFromTree">
/// True where a crash cut its verb off part way through its write, before it recorded what it left - or left an intent
/// whose verb records nothing of its write (<paramref name="RecordsWrite"/>), which may have written all of it - so what
/// it says it left was read from the main tree after, under the tree's lock: never a file part way through a side-task's
/// write, but a side-task's write made between the crash and that read cannot be told from the fold's own - the one thing
/// the ledger cannot say for certain. Null for every other entry.
/// </param>
/// <param name="RecordsWrite">
/// True where its verb records its own write through the ledger, under the main tree's lock it writes under - that the
/// write begins (<c>writing</c>), then what it left (<c>written</c>) - as every intent the ledger's writer makes says: so
/// an intent of it that a crash leaves never began to write. Null in an entry an earlier release wrote, whose verb recorded
/// nothing of its write, so an intent of it left unsettled may have written all of it, and is read from the tree as a write
/// cut off part way is. Never false.
/// </param>
/// <param name="Told">
/// True where what the fold takes of its agent's own change was told before its intent was written, and is kept under its
/// id (<see cref="FlowOwnChanges"/>), as every intent the ledger's writer makes says. Null in an entry an earlier release
/// wrote, which told none of it: what it changed is not known, and is never taken for nothing. Never false.
/// </param>
/// <param name="Began">
/// True once its write began (<c>writing</c>), and for good: what its agent changed counts as folded only then, for an
/// intent that never began to write left all of it in the agent. Null before, for one that never began, and in an entry an
/// earlier release wrote. Never false.
/// </param>
/// <param name="Again">
/// Each path its agent's own change of which an earlier fold of that agent told and wrote already, and was cut off before
/// it recorded it as shared (<see cref="ToldAgain"/>), as it stood as the write began: whose that change is, the earlier
/// fold's telling says, for the main tree has held it alike ever since. Null where there is none.
/// </param>
public sealed record FlowFoldEntry(
    string Id,
    string Instance,
    int Attempt,
    string Type,
    string Agent,
    string State,
    [property: JsonConverter(typeof(FlowTimeConverter))] DateTimeOffset IntendedAt,
    IReadOnlyList<FlowFoldPath> Paths,
    IReadOnlyList<string> Rows,
    [property: JsonConverter(typeof(FlowTimeConverter)), JsonIgnore(Condition = JsonIgnoreCondition.Never)] DateTimeOffset? SettledAt = null,
    bool? Graphed = null,
    bool? ReadFromTree = null,
    bool? RecordsWrite = null,
    bool? Told = null,
    bool? Began = null,
    IReadOnlyList<FlowToldAgain>? Again = null) : IRecordEntry
{
    /// <summary>The state an entry is written in before its verb is called.</summary>
    public const string Intended = "intended";

    /// <summary>The state the verb writes under the main tree's lock as it begins its write.</summary>
    public const string Writing = "writing";

    /// <summary>The state the verb writes under the main tree's lock once its write is done, or threw part way, with what it left.</summary>
    public const string Written = "written";

    /// <summary>The state of an entry whose verb went through.</summary>
    public const string Applied = "applied";

    /// <summary>The state of an entry whose verb refused, writing nothing.</summary>
    public const string Refused = "refused";

    /// <summary>The state of an entry a crash or a throw out of its verb left unsettled, settled by the step.</summary>
    public const string Interrupted = "interrupted";

    /// <summary>The state of an entry whose verb failed otherwise than by a refusal, after it may have written part of it.</summary>
    public const string Failed = "failed";

    /// <summary>The states an entry stands in.</summary>
    public static readonly IReadOnlyList<string> States = [Intended, Writing, Written, Applied, "stopped", Refused, Failed, Interrupted];

    /// <summary>Whether what its verb wrote cannot be told from the ledger: it is intended, or its write began and recorded nothing yet.</summary>
    [JsonIgnore]
    public bool Unsettled => State is Intended or Writing;

    /// <summary>Whether it says what it left at each path: neither unsettled nor refused.</summary>
    [JsonIgnore]
    public bool Settled => !Unsettled && State != Refused;

    /// <summary>
    /// Whether what its verb wrote, unsettled, is told by the main tree alone: a write begun that recorded nothing after,
    /// or an intent whose verb records nothing of its write (<see cref="RecordsWrite"/>) - either may have written any of
    /// it. An intent whose verb records its write never began to write, and is not.
    /// </summary>
    [JsonIgnore]
    public bool WrittenUnrecorded => State == Writing || (State == Intended && RecordsWrite != true);

    /// <summary>
    /// Whether its write may have ended part way, its verb gone: any but one applied, refused, or never begun. Asked under
    /// the main tree's hold, where a fold still at work is none.
    /// </summary>
    [JsonIgnore]
    internal bool MayBePartWay => WrittenUnrecorded || (Settled && State != Applied);

    /// <summary>
    /// Whether this fold may have changed <paramref name="path"/>, one of its own, in the main tree: it did, or only the
    /// tree tells whether it did, before it is settled or after.
    /// </summary>
    /// <param name="path">The path, as this fold names it.</param>
    internal bool MayHaveChanged(FlowFoldPath path)
    {
        ArgumentNullException.ThrowIfNull(path);
        return Unsettled ? WrittenUnrecorded : ReadFromTree == true || path.Changed == true;
    }

    /// <summary>The step types that fold through the ledger.</summary>
    public static readonly IReadOnlyList<string> Types = ["fold", "delete-agent"];

    /// <summary>What a fold's id begins with, before its place.</summary>
    internal const string IdPrefix = "f";

    /// <summary>The id the <paramref name="n"/>-th fold of a run takes.</summary>
    /// <param name="n">Its place, from 1.</param>
    public static string IdOf(int n) => OrchestrationRules.Numbered(IdPrefix, n);

    /// <summary>Whether <paramref name="id"/> is a fold's id, <c>f&lt;n&gt;</c> from 1.</summary>
    /// <param name="id">The id, as a ledger writes it.</param>
    public static bool IsId(string? id) => OrchestrationRules.IsNumbered(id, IdPrefix);

    /// <summary>Whether the fold <paramref name="one"/> was intended before the fold <paramref name="other"/>.</summary>
    /// <param name="one">The one's id.</param>
    /// <param name="other">The other's id.</param>
    internal static bool IsBefore(string one, string other) => OrchestrationRules.PlaceOf(one, IdPrefix) < OrchestrationRules.PlaceOf(other, IdPrefix);

    /// <summary>What is wrong with this entry; null when nothing is.</summary>
    public string? Problem()
        => !IsId(Id) ? $"'{Id}' is not a fold's id"
            : !FlowInstanceId.IsId(Instance) ? $"'{Instance}' is not an instance id"
            : Attempt < 1 ? $"its attempt is {Attempt.ToString(CultureInfo.InvariantCulture)}, and the first is 1"
            : !Types.Contains(Type, StringComparer.Ordinal) ? $"'{Type}' is not a step that folds"
            : OrchestrationRules.NameProblem(Agent) is { } name ? $"its agent: {name}"
            : !States.Contains(State, StringComparer.Ordinal) ? $"'{State}' is not a state a fold stands in"
            : RecordsWrite == false ? "it says its verb does not record its write, which an entry says by leaving it out"
            : State is Writing or Written && RecordsWrite != true ? $"it stands {State}, which only a verb that records its write writes, and does not say its verb does"
            : Told == false ? "it says its agent's own change was not told, which an entry says by leaving it out"
            : Told == true && RecordsWrite != true ? "it says its agent's own change was told, which only an entry whose verb records its write does, and does not say its verb does"
            : Began == false ? "it says its write never began, which an entry says by leaving it out"
            : Began == true && (Told != true || State is Intended or Refused) ? "it says its write began where it is an intent or a refusal, or its agent's own change was not told"
            : Told == true && Began != true && State is Writing or Written or Applied ? $"it stands {State}, and does not say its write began"
            : Again is { } again && (Began != true || again.Count == 0) ? "it says what it told again of another fold where its write never began, or tells nothing again"
            : Again?.Select(path => path.Problem()).FirstOrDefault(problem => problem is not null) is { } unsound ? unsound
            : Again?.GroupBy(path => path.Path, StringComparer.Ordinal).FirstOrDefault(group => group.Count() > 1) is { } repeated ? $"it says '{repeated.Key}' is told again twice"
            : Unsettled != (SettledAt is null) ? "it is settled exactly when it says what became of it"
            : Paths.FirstOrDefault(path => path.Problem() is not null) is { } wrong ? wrong.Problem()
            : Paths.GroupBy(path => path.Path, StringComparer.Ordinal).FirstOrDefault(group => group.Count() > 1) is { } twice ? $"'{twice.Key}' is named twice"
            : Paths.FirstOrDefault(path => Settled == (path.Changed is null)) is { } unread
                ? $"'{unread.Path}' says what the fold left exactly where it {(Settled ? "was settled" : "recorded nothing of it")}"
            : Rows.Any(string.IsNullOrWhiteSpace) ? "a row it names is empty"
            : Graphed is { } graphed && (!graphed || !Settled) ? "it says the graph took what it changed where it changed nothing yet, or says it did not"
            : ReadFromTree is { } read && (!read || State != Interrupted) ? "it says what it left was read from the tree after a crash where it is no interrupted fold, or says it was not"
            : null;
}

/// <summary>One path of an agent's own change a fold tells again of an earlier one of that agent (<see cref="ToldAgain"/>).</summary>
/// <param name="Path">The path, relative to the tree and spelt with forward slashes.</param>
/// <param name="Fold">The earlier fold's id.</param>
public sealed record FlowToldAgain(string Path, string Fold)
{
    /// <summary>What is wrong with this record; null when nothing is.</summary>
    public string? Problem()
        => OrchestrationRules.RelativePathProblem(Path, "a path told again")
            ?? (FlowFoldEntry.IsId(Fold) ? null : $"it says '{Path}' is told again of '{Fold}', which is not a fold's id");
}

/// <summary>
/// One line of what a fold's write writes down of itself as it goes (<see cref="OrchestratorLayout.FoldWritesFile"/>),
/// under the main tree's lock it is made under: what it left at one path, once the main tree holds that - and, of a merge,
/// the agent's worktree too; before a merge, and before a registry its rows change is written, what it is about to leave there; or, once every file is in, that the fold is about to record what
/// both trees hold as shared.
/// </summary>
/// <param name="Path">The path, relative to the tree and spelt with forward slashes; null of the last line.</param>
/// <param name="Digest">The SHA-256 of what it left there, or is about to; null where it removed the file, and of the line of what is shared.</param>
/// <param name="Shared">True of the line of what is shared alone; null of each other, never false.</param>
/// <param name="Coming">True of the line before a merge or a registry is written, which says nothing was yet; null of each other, never false.</param>
public sealed record FlowFoldWrite(
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? Path,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? Digest,
    bool? Shared = null,
    bool? Coming = null)
{
    /// <summary>What is wrong with this line; null when nothing is.</summary>
    public string? Problem()
        => Shared == false ? "it says nothing is recorded as shared, which it says by leaving it out"
            : Coming == false ? "it says nothing is to be written, which it says by leaving it out"
            : Coming == true && (Path is null || Digest is null || Shared is not null) ? "it says a write is to come, and not at which path or what it is to leave there alone"
            : (Path is null) != (Shared == true) || (Path is null && Digest is not null) ? "it names a path, or says that what both trees hold is recorded as shared, and never both"
            : Path is null ? null
            : OrchestrationRules.RelativePathProblem(Path, "a path it wrote") ?? OrchestrationRules.DigestProblem(Digest, Path, allowNone: true);

    /// <summary>The line <paramref name="write"/> is written as.</summary>
    /// <param name="write">The line, which must be one.</param>
    /// <exception cref="InvalidOperationException">It would not read back.</exception>
    internal static string LineOf(FlowFoldWrite write)
        => write.Problem() is { } problem
            ? throw new InvalidOperationException($"Refusing to write down of a fold's write a line that would not read back: {problem}.")
            : JsonSerializer.Serialize(write, JsonStateFile.LineOptions);
}

/// <summary>
/// One path a fold meant to write, with the digest the main tree held there before, the one it left, and - where it
/// changed it - the run's commit that took it, or that git ignores it, so the run's commits leave it out until git, asked
/// again, no longer does. Whether a run is unfinished
/// is still read from the main tree as well (<see cref="FoldLedger.Uncommitted"/>), so a commit made by hand counts as a
/// step's does.
/// </summary>
/// <param name="Path">The path, relative to the tree and spelt with forward slashes.</param>
/// <param name="What">What the fold does to it: <c>written</c>, <c>deleted</c>, <c>merged</c>, or <c>registry</c> for a registry file its rows change.</param>
/// <param name="Before">The SHA-256 the main tree held there when the intent was written; null where it held no file.</param>
/// <param name="Left">
/// The SHA-256 the fold left there - as its verb recorded it under the tree's lock it wrote under, before it let it go;
/// as it held before where it wrote nothing; as the tree held it after a crash part way through its write - once that was
/// settled; null where that is no file, and while it is intended or writing, and for a refusal.
/// </param>
/// <param name="Changed">Whether what it left is not what it held before; null while it is intended or writing, and for a refusal.</param>
/// <param name="Committed">The id of the run's commit (<see cref="FlowCommitEntry"/>) that took what it left; null while none has.</param>
/// <param name="Ignored">True where git ignores the path, so the run's commits leave it out; null otherwise.</param>
public sealed record FlowFoldPath(
    string Path,
    string What,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? Before,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? Left = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] bool? Changed = null,
    string? Committed = null,
    bool? Ignored = null)
{
    /// <summary>Whether what the fold left here is uncommitted: it changed the path, and no commit of the run took it - git may ignore it.</summary>
    [JsonIgnore]
    public bool Uncommitted => Changed == true && Committed is null;

    /// <summary>Whether a commit owes what the fold left here: it is uncommitted, and git did not ignore it when last asked.</summary>
    [JsonIgnore]
    public bool Owed => Uncommitted && Ignored != true;

    /// <summary>What a fold does to a path, as the ledger names it.</summary>
    public static readonly IReadOnlyList<string> Whats = ["written", "deleted", "merged", "registry"];

    /// <summary>What is wrong with this path; null when nothing is.</summary>
    public string? Problem()
        => OrchestrationRules.RelativePathProblem(Path, "a folded path") is { } path ? path
            : !Whats.Contains(What, StringComparer.Ordinal) ? $"'{What}' is not what a fold does to '{Path}'"
            : (OrchestrationRules.DigestProblem(Before, Path, allowNone: true) ?? OrchestrationRules.DigestProblem(Left, Path, allowNone: true)) is { } digest ? digest
            : Changed is { } changed && changed == string.Equals(Before, Left, StringComparison.Ordinal) ? $"'{Path}' says it changed where what it left is {(changed ? "what it held" : "not what it held")}"
            : Changed is null && Left is not null ? $"'{Path}' names what the fold left and not whether it changed"
            : (Committed is not null || Ignored is not null) && Changed != true ? $"'{Path}' says a commit took it, or that git ignores it, where the fold changed nothing there"
            : Committed is not null && Ignored is not null ? $"'{Path}' says both that a commit took it and that git ignores it"
            : Ignored == false ? $"'{Path}' says git does not ignore it: only that it does is written"
            : Committed is { } id && !FlowCommitEntry.IsId(id) ? $"'{Path}' says '{id}' took it, which is not a commit's id"
            : null;
}

/// <summary>
/// What a fold family step keeps in its directory, <c>fold.json</c>: what its dry run named and its standing, the question
/// it asked with what that showed, each consent given by name, and how its apply ended - so a step answered after a pause
/// makes its dry run again and applies only where that names what the question showed.
/// </summary>
/// <param name="Instance">The step instance.</param>
/// <param name="Attempt">The attempt that last wrote it.</param>
/// <param name="Agent">The agent the step works on: its <c>of</c>'s, or the target of a step of targets (<see cref="WorkflowStep.WorksOnTargets"/>).</param>
/// <param name="Type">The step's type: <c>fold</c>, <c>delete-agent</c>, <c>refresh</c> or <c>rebase</c>.</param>
/// <param name="Granted">Each consent given by name, in the order given; kept while what it named is what the dry run names.</param>
/// <param name="LeftConflicting">The paths a refresh left out of what it handed for their merge conflicts, where it handed the rest.</param>
/// <param name="Shown">What its last dry run named and stood; null before one was made.</param>
/// <param name="Asked">The question its dry run raised that no answer has come for; null where none waits.</param>
/// <param name="Applied">How its apply ended; null before one was made.</param>
public sealed record FlowFoldRecord(
    string Instance,
    int Attempt,
    string Agent,
    string Type,
    IReadOnlyList<FlowFoldGrant> Granted,
    IReadOnlyList<string> LeftConflicting,
    FlowFoldShown? Shown = null,
    FlowFoldAsked? Asked = null,
    FlowFoldApplied? Applied = null)
{
    /// <summary>The step types whose record this is.</summary>
    public static readonly IReadOnlyList<string> Types = ["fold", "delete-agent", "refresh", "rebase"];

    /// <summary>What is wrong with this record; null when nothing is.</summary>
    public string? Problem()
        => !FlowInstanceId.IsId(Instance) ? $"'{Instance}' is not an instance id"
            : Attempt < 1 ? $"its attempt is {Attempt.ToString(CultureInfo.InvariantCulture)}, and the first is 1"
            : OrchestrationRules.NameProblem(Agent) is { } name ? $"its agent: {name}"
            : !Types.Contains(Type, StringComparer.Ordinal) ? $"'{Type}' is not a step of the fold family"
            : Granted.FirstOrDefault(grant => grant.Problem() is not null) is { } grant ? $"a consent it was given: {grant.Problem()}"
            : Asked?.Problem() is { } asked ? $"its question: {asked}"
            : Shown?.Problem() is { } shown ? $"its dry run: {shown}"
            : Applied?.Problem() is { } applied ? $"its apply: {applied}"
            : LeftConflicting.Any(string.IsNullOrWhiteSpace) ? "a path it left for its conflict is empty"
            : null;
}

/// <summary>What a fold family step's dry run named and stood, as its record keeps it.</summary>
/// <param name="ExitCode">The code the dry run answered with.</param>
/// <param name="Summary">The line it ended on.</param>
/// <param name="Needs">Each consent it lacks, by kind, as <see cref="ConsentKind"/> names them.</param>
/// <param name="Refusals">Each reason it stands refused for, by kind, as <see cref="RefusalKind"/> names them.</param>
/// <param name="Outside">The paths it would write that the step's <c>within</c> leaves out; empty where it names none.</param>
/// <param name="Standing">What it wants of its caller, as <see cref="RequestStanding"/> names it; null where it could not be weighed.</param>
/// <param name="Planned">What its plan names; null where none was measured.</param>
public sealed record FlowFoldShown(
    int ExitCode,
    string Summary,
    IReadOnlyList<string> Needs,
    IReadOnlyList<string> Refusals,
    IReadOnlyList<string> Outside,
    string? Standing = null,
    AgentPlanned? Planned = null)
{
    /// <summary>What is wrong with this entry; null when nothing is.</summary>
    public string? Problem()
        => Standing is not null && !FlowRecordNames.Is<RequestStanding>(Standing) ? $"'{Standing}' is not a standing"
            : Needs.FirstOrDefault(need => !FlowRecordNames.Is<ConsentKind>(need)) is { } need ? $"'{need}' is not a consent"
            : Refusals.FirstOrDefault(reason => !FlowRecordNames.Is<RefusalKind>(reason)) is { } reason ? $"'{reason}' is not a reason a request is refused for"
            : null;
}

/// <summary>The question a fold family step's dry run raised, with what it showed and where its answer will stand.</summary>
/// <param name="Kind">The question's kind.</param>
/// <param name="Named">What the question showed: the rows, the cells or the paths it is about.</param>
/// <param name="AnswerAt">Where its answer will stand among the answers the step's visit is given: how many it held when it asked.</param>
public sealed record FlowFoldAsked(string Kind, IReadOnlyList<string> Named, int AnswerAt)
{
    /// <summary>What is wrong with this entry; null when nothing is.</summary>
    public string? Problem()
        => !FlowQuestions.FoldKinds.Contains(Kind, StringComparer.Ordinal) ? $"'{Kind}' is not a question a fold family step asks"
            : AnswerAt < 0 ? $"its answer stands at {AnswerAt.ToString(CultureInfo.InvariantCulture)}"
            : null;
}

/// <summary>One consent a person or a configuration gave a fold family step by name.</summary>
/// <param name="Kind">The question's kind it answered: a consent's, or <c>foldOutside</c>.</param>
/// <param name="Named">What it was given for: exactly what the question showed.</param>
/// <param name="Question">The id of the question it answered.</param>
/// <param name="Answer">The answer: <c>allow</c> or <c>merge</c>.</param>
public sealed record FlowFoldGrant(string Kind, IReadOnlyList<string> Named, string Question, string Answer)
{
    /// <summary>What is wrong with this entry; null when nothing is.</summary>
    public string? Problem()
        => !FlowQuestions.FoldKinds.Contains(Kind, StringComparer.Ordinal) ? $"'{Kind}' is not a question a fold family step asks"
            : !FlowQuestionIds.IsWellFormed(Question) ? $"'{Question}' is not a question's id"
            : !FlowQuestions.GivesConsent(Kind, Answer) ? $"'{Answer}' gives no consent"
            : Named.Count == 0 ? "it names nothing it was given for"
            : null;
}

/// <summary>How a fold family step's apply ended, as its record keeps it.</summary>
/// <param name="ExitCode">The code the apply answered with.</param>
/// <param name="Summary">The line it ended on.</param>
/// <param name="Standing">What it stood, as <see cref="RequestStanding"/> names it; null where it failed or stopped part way.</param>
/// <param name="Folded">What a fold wrote, removed, merged, handed and applied; null where it did none of it.</param>
/// <param name="Planned">What its plan named, measured under its hold; null where none was measured.</param>
/// <param name="Ledger">The id of the ledger entry it was recorded under; null for a refresh and a rebase.</param>
/// <param name="Waited">How long the apply waited for the main tree's lock, held by a side-task's write or leg; zero where it did not wait.</param>
 public sealed record FlowFoldApplied(int ExitCode, string Summary, string? Standing = null, AgentFolded? Folded = null, AgentPlanned? Planned = null, string? Ledger = null, TimeSpan Waited = default)
{
    /// <summary>The lines a fold's own change added and took out (<see cref="FlowOwnChanges.Lines"/>); null where they could not be counted, and for a refresh and a rebase.</summary>
    public FlowChangedLines? Lines { get; init; }

    /// <summary>What is wrong with this entry; null when nothing is.</summary>
    public string? Problem()
        => Standing is not null && !FlowRecordNames.Is<RequestStanding>(Standing) ? $"'{Standing}' is not a standing"
            : null;
}

/// <summary>
/// One target of a step of targets (<see cref="WorkflowStep.WorksOnTargets"/>), as the step's record keeps it: each agent it works on in turn,
/// admitted on its own, and how each ended.
/// </summary>
/// <param name="Agent">The agent.</param>
/// <param name="State">
/// Where it stands: <c>notStarted</c> (its turn has not ended), <c>done</c>, <c>failed</c>, or <c>passedOver</c> (a
/// <c>delete-agent</c> step of the run closed it before its turn).
/// </param>
/// <param name="Attempts">How many attempts its turn has run.</param>
/// <param name="Exit">The code its turn ended with; null until it ended.</param>
/// <param name="Error">Why it ended as it did, where the code alone cannot say.</param>
/// <param name="Cause">
/// What its code alone cannot say of a failed turn, one of <see cref="OutcomeCause"/>'s names exactly: <c>LockHeld</c> for a
/// refusal whose only obstacle was a lock another run held, <c>FilesHeld</c> for one whose only obstacle was files another
/// program held open; null for every other ending.
/// </param>
/// <param name="EndedByQuestion">The kind of the question whose <c>fail</c> answer ended its turn, where one did.</param>
public sealed record FlowTargetRecord(string Agent, string State, int Attempts, int? Exit = null, string? Error = null, string? Cause = null, string? EndedByQuestion = null)
{
    /// <summary>The state of a target whose turn has not ended.</summary>
    public const string NotStarted = "notStarted";

    /// <summary>The state of a target whose turn ended done.</summary>
    public const string Done = "done";

    /// <summary>The state of a target whose turn ended failed.</summary>
    public const string Failed = "failed";

    /// <summary>The state of a target a deletion of the run closed before its turn.</summary>
    public const string PassedOver = "passedOver";

    /// <summary>The states a target stands in.</summary>
    public static readonly IReadOnlyList<string> States = [NotStarted, Done, Failed, PassedOver];

    /// <summary>Whether its turn has ended.</summary>
    [JsonIgnore]
    public bool Ended => State != NotStarted;

    /// <summary>
    /// What is wrong with this entry; null when nothing is. Its agent is held to the one name rule, for it names the
    /// directory the target's records are kept in; and its code to where it stands: a target done names the code of
    /// success, one that failed any other, and one whose turn has not ended, or that was passed over, none.
    /// </summary>
    public string? Problem()
        => OrchestrationRules.NameProblem(Agent) is { } name ? $"its agent: {name}"
            : !States.Contains(State, StringComparer.Ordinal) ? $"'{State}' is not where a target stands"
            : Attempts < 0 ? $"its attempts are {Attempts.ToString(CultureInfo.InvariantCulture)}"
            : State == Failed && Exit is null ? "a target that failed names its code"
            : State == Failed && Exit == HarnessExit.Success ? $"a target that failed names {HarnessExit.Success}, the code of success"
            : State == Done && Exit != HarnessExit.Success ? $"a target done names {HarnessExit.Success}, the code of success, and no other"
            : State is NotStarted or PassedOver && Exit is not null ? $"a target {State} names no code"
            : Cause is { } cause && (!FlowRecordNames.Is<OutcomeCause>(cause) || cause == nameof(OutcomeCause.None)) ? $"'{cause}' is not a cause an ending is recorded with"
            : (Cause ?? EndedByQuestion) is not null && State != Failed ? "only a target that failed names a cause or a question that ended it"
            : null;
}
