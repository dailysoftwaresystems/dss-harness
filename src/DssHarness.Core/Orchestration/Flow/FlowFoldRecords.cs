using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Results;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// The run's write-ahead ledger of its folds, <c>folds.json</c>: each fold a <c>fold</c> or a <c>delete-agent</c> step
/// made, every path it meant to write with the digest the main tree held there before, written before the verb is called,
/// and the digest it left there after - so nothing reaches the main tree unrecorded, and a crash between the two leaves an
/// intent the next attempt settles - and each commit a <c>commit</c> step made of them, its staged set written before the
/// first <c>git add</c> and marked committed after; and each time an agent's own change left it otherwise. What an entry
/// took of its agent's own change is kept in a file of its own by the entry's id (<see cref="FlowOwnChanges"/>), so the
/// ledger stays as small as the paths it names. Written whole each time, inside the run's own section.
/// </summary>
/// <param name="Schema">The file's schema, 1.</param>
/// <param name="Run">The run's name.</param>
/// <param name="Folds">Every fold the run made or meant to make, in the order intended.</param>
public sealed record FlowFoldLedgerFile(int Schema, string Run, IReadOnlyList<FlowFoldEntry> Folds)
{
    /// <summary>Every commit a <c>commit</c> step of the run staged, in the order staged; none in a ledger written before there were any.</summary>
    public IReadOnlyList<FlowCommitEntry> Commits { get; init; } = [];

    /// <summary>
    /// Every time an agent's own change left it other than by a fold of the run, in the order written; none in a ledger
    /// written before there were any.
    /// </summary>
    public IReadOnlyList<FlowOwnMove> Moves { get; init; } = [];

    /// <summary>What is wrong with this file; null when nothing is.</summary>
    public string? Problem()
        => Schema != 1 ? $"its schema is {Schema.ToString(CultureInfo.InvariantCulture)}, and this build reads 1"
            : string.IsNullOrWhiteSpace(Run) ? "it names no run"
            : Folds.FirstOrDefault(fold => fold.Problem() is not null) is { } wrong ? $"its fold '{wrong.Id}': {wrong.Problem()}"
            : Folds.Select((fold, at) => (fold, at)).FirstOrDefault(pair => !string.Equals(pair.fold.Id, FlowFoldEntry.IdOf(pair.at + 1), StringComparison.Ordinal)) is { fold: { } misnumbered }
                ? $"its fold '{misnumbered.Id}' is out of order: ids are f<n>, in the order intended"
            : Commits.FirstOrDefault(commit => commit.Problem() is not null) is { } faulty ? $"its commit '{faulty.Id}': {faulty.Problem()}"
            : Commits.Select((commit, at) => (commit, at)).FirstOrDefault(pair => !string.Equals(pair.commit.Id, FlowCommitEntry.IdOf(pair.at + 1), StringComparison.Ordinal)) is { commit: { } outOfOrder }
                ? $"its commit '{outOfOrder.Id}' is out of order: ids are c<n>, in the order staged"
            : Commits.SelectMany(commit => commit.Folds.Select(fold => (commit, fold))).FirstOrDefault(pair => Of(pair.fold) is null) is { commit: { } naming } unknown
                ? $"its commit '{naming.Id}' names the fold '{unknown.fold}', which it holds none of"
            : Folds.SelectMany(fold => fold.Paths.Select(path => (fold, path))).FirstOrDefault(pair => pair.path.Committed is { } id && Commits.FirstOrDefault(commit => commit.Id == id) is not { State: FlowCommitEntry.Committed }) is { fold: { } marked } untaken
                ? $"its fold '{marked.Id}' says '{untaken.path.Path}' was committed by '{untaken.path.Committed}', which it holds as no commit made"
            : Moves.FirstOrDefault(move => move.Problem() is not null) is { } unsound ? $"its move '{unsound.Id}': {unsound.Problem()}"
            : Moves.Select((move, at) => (move, at)).FirstOrDefault(pair => !string.Equals(pair.move.Id, FlowOwnMove.IdOf(pair.at + 1), StringComparison.Ordinal)) is { move: { } astray }
                ? $"its move '{astray.Id}' is out of order: ids are m<n>, in the order written"
            : Moves.Select(move => move.After).OfType<string>().Except(Folds.Select(fold => fold.Id), StringComparer.Ordinal).FirstOrDefault() is { } absent
                ? $"a move of it comes after the fold '{absent}', which it holds none of"
            : ToldAgainProblem();

    /// <summary>What is wrong with what its folds told again of another; null when nothing is.</summary>
    private string? ToldAgainProblem()
    {
        var before = new Dictionary<string, FlowFoldEntry>(StringComparer.Ordinal);

        foreach (var fold in Folds)
        {
            foreach (var again in fold.Again ?? [])
            {
                if (!before.TryGetValue(again.Fold, out var first) || first.Began != true || first.Agent != fold.Agent)
                {
                    return $"its fold '{fold.Id}' told '{again.Path}' again of '{again.Fold}', which is no fold of its agent's before it whose write began";
                }
            }

            before.Add(fold.Id, fold);
        }

        return null;
    }

    /// <summary>The entry named, or null where the ledger holds none.</summary>
    /// <param name="id">The entry's id.</param>
    public FlowFoldEntry? Of(string id) => Folds.FirstOrDefault(fold => string.Equals(fold.Id, id, StringComparison.Ordinal));
}

/// <summary>
/// One commit a <c>commit</c> step made of the folds upstream of it: the paths it stages with what each holds, the folds
/// they settle and the HEAD it commits on, written before the first <c>git add</c>; then committed, with the commit's id,
/// or unstaged, where git refused the commit or a later attempt found no commit took it. A commit made of it that was not
/// its alone - a hook staged more, or git left a path of it out - is kept beside it (<see cref="Strayed"/>), the set left
/// staged for the step's next attempt to settle.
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
    FlowCommitStray? Strayed = null)
{
    /// <summary>The state an entry is written in before its first <c>git add</c>.</summary>
    public const string Staged = "staged";

    /// <summary>The state of an entry whose paths a commit took.</summary>
    public const string Committed = "committed";

    /// <summary>The state of an entry no commit took - git refused it, or a later attempt found none had - its paths unstaged and owed still.</summary>
    public const string Unstaged = "unstaged";

    /// <summary>The states an entry stands in.</summary>
    public static readonly IReadOnlyList<string> States = [Staged, Committed, Unstaged];

    /// <summary>The id the <paramref name="n"/>-th commit of a run takes.</summary>
    /// <param name="n">Its place, from 1.</param>
    public static string IdOf(int n) => OrchestrationRules.Numbered('c', n);

    /// <summary>Whether <paramref name="id"/> is a commit's id, <c>c&lt;n&gt;</c> from 1.</summary>
    /// <param name="id">The id, as a ledger writes it.</param>
    public static bool IsId(string? id) => OrchestrationRules.IsNumbered(id, 'c');

    /// <summary>What is wrong with this entry; null when nothing is.</summary>
    public string? Problem()
        => !IsId(Id) ? $"'{Id}' is not a commit's id"
            : !FlowInstanceId.IsWellFormed(Instance) ? $"'{Instance}' is not an instance id"
            : Attempt < 1 ? $"its attempt is {Attempt.ToString(CultureInfo.InvariantCulture)}, and the first is 1"
            : !States.Contains(State, StringComparer.Ordinal) ? $"'{State}' is not a state a commit stands in"
            : (OrchestrationRules.CommitProblem(Head, "head") ?? OrchestrationRules.CommitProblem(Sha, "commit")) is { } commit ? commit
            : (State == Staged) != (SettledAt is null) ? "it is settled exactly when it is no longer staged"
            : (State == Committed) != (Sha is not null) ? "it names the commit that took its paths exactly where it is committed"
            : Paths.Count == 0 ? "it stages no path"
            : Paths.FirstOrDefault(path => path.Problem() is not null) is { } wrong ? wrong.Problem()
            : Paths.GroupBy(path => path.Path, StringComparer.Ordinal).FirstOrDefault(group => group.Count() > 1) is { } twice ? $"'{twice.Key}' is named twice"
            : Folds.Count == 0 || !Folds.All(FlowFoldEntry.IsId) ? "it names the folds its paths settle, by id"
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
/// <param name="Digest">The SHA-256 the main tree holds there; null where it holds no file - a deletion staged.</param>
public sealed record FlowCommitPath(string Path, [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? Digest)
{
    /// <summary>What is wrong with this path; null when nothing is.</summary>
    public string? Problem()
        => OrchestrationRules.RelativePathProblem(Path, "a committed path") ?? OrchestrationRules.DigestProblem(Digest, Path, allowNone: true);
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
    IReadOnlyList<FlowToldAgain>? Again = null)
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

    /// <summary>The step types that fold through the ledger.</summary>
    public static readonly IReadOnlyList<string> Types = ["fold", "delete-agent"];

    /// <summary>The id the <paramref name="n"/>-th fold of a run takes.</summary>
    /// <param name="n">Its place, from 1.</param>
    public static string IdOf(int n) => OrchestrationRules.Numbered('f', n);

    /// <summary>Whether <paramref name="id"/> is a fold's id, <c>f&lt;n&gt;</c> from 1.</summary>
    /// <param name="id">The id, as a ledger writes it.</param>
    public static bool IsId(string? id) => OrchestrationRules.IsNumbered(id, 'f');

    /// <summary>What is wrong with this entry; null when nothing is.</summary>
    public string? Problem()
        => !IsId(Id) ? $"'{Id}' is not a fold's id"
            : !FlowInstanceId.IsWellFormed(Instance) ? $"'{Instance}' is not an instance id"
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
/// the agent's worktree too - or, last, that the fold is about to record what both trees hold as shared.
/// </summary>
/// <param name="Path">The path, relative to the tree and spelt with forward slashes; null of the last line.</param>
/// <param name="Digest">The SHA-256 of what it left there; null where it removed the file, and of the last line.</param>
/// <param name="Shared">True of the last line alone; null of each other, never false.</param>
public sealed record FlowFoldWrite(
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? Path,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? Digest,
    bool? Shared = null)
{
    /// <summary>What is wrong with this line; null when nothing is.</summary>
    public string? Problem()
        => Shared == false ? "it says nothing is recorded as shared, which it says by leaving it out"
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
        => !FlowInstanceId.IsWellFormed(Instance) ? $"'{Instance}' is not an instance id"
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
/// <param name="Waited">How long the apply waited for the main tree's lock, held by a side-task's write or command; zero where it did not wait.</param>
 public sealed record FlowFoldApplied(int ExitCode, string Summary, string? Standing = null, AgentFolded? Folded = null, AgentPlanned? Planned = null, string? Ledger = null, TimeSpan Waited = default)
{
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
/// refusal whose only obstacle was a lock another run held; null for every other ending.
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
