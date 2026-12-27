using System.Globalization;
using System.Text.Json.Serialization;
using DssHarness.Core.Codebase;
using DssHarness.Core.FileSystem;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// What an agent changed itself, as it was told once its work was about to leave it - by a fold, or by a refresh or a
/// move of its base that takes in what both trees changed - and kept for good, in a file of its own the run's ledger of
/// its folds names by its entry's id (<see cref="OrchestratorLayout.OwnChangesFile"/>). No later tree can tell it: the
/// ledger keeps digests alone, the copies both trees held are pruned as the seed moves on, and one commit takes many
/// folds. Nothing it was handed is in it (<see cref="FoldPlan.Own"/>). It names both sides of each file of that change by
/// their digests, each kept beside it before it is written (<see cref="OwnContents"/>).
/// </summary>
/// <param name="Schema">The file's schema, 1.</param>
/// <param name="Owner">
/// The work item the agent's work was then: the one item every step that made the agent or worked in it was of
/// (<see cref="FlowItems.OwnerOf"/>); null where there was no such one, and whose change it is is not known.
/// </param>
/// <param name="Declarations">Each declaration it added, changed or took out, once for each file.</param>
/// <param name="Files">Each file whose change is no declaration's, or not only theirs, once for each kind of it.</param>
/// <param name="Sides">
/// Both sides of each file it changed, once for each way it changed it: every path of its change has them, or a doubt at
/// the path that says why not, but for one whose sides came to the same.
/// </param>
/// <param name="Doubts">What could not be told, each with why.</param>
public sealed record FlowOwnChanges(
    int Schema,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? Owner,
    IReadOnlyList<FlowOwnDeclaration> Declarations,
    IReadOnlyList<FlowOwnFile> Files,
    IReadOnlyList<FlowOwnSides> Sides,
    IReadOnlyList<FlowOwnDoubt> Doubts)
{
    /// <summary>The schema this build writes and reads.</summary>
    public const int CurrentSchema = 1;

    /// <summary>
    /// What it changed was before it, told of all of it together when it was told (<see cref="CodebaseAffected.Before"/>):
    /// what reached what it took out, and all else of the tree as it stood before it that no later view can say - one for
    /// the whole of it, naming the build of the graph that told it, which another build keeps as none. Null where it
    /// changed nothing a graph lists, where it was not asked, and where it could not be told (<see cref="Unheld"/>).
    /// </summary>
    public GraphBefore? Before { get; init; }

    /// <summary>
    /// Why <see cref="Before"/> could not be told - the run has no graph, or its view could not be synced - so that what
    /// reached each change of it before is not known (<see cref="GraphAffectedDoubts.Unheld"/>); null where it was, and
    /// where it was not asked.
    /// </summary>
    public string? Unheld { get; init; }

    /// <summary>
    /// The lines the agent's own change added and took out, counted of the sides kept as its fold told it: none of a file that
    /// is no text in lines, nor of the registries its rows change. Kept in no record of this: the fold's step keeps it. Null
    /// where a file's sides could not be kept, or read again, and where nobody counted.
    /// </summary>
    [JsonIgnore]
    public FlowChangedLines? Lines { get; init; }

    /// <summary>
    /// Each path of it with what both sides were weighed to hold, whatever was kept of them: none of one that was not
    /// read. What a later telling of the same agent is held to, where its fold is cut off (<see cref="ToldAgain"/>).
    /// </summary>
    public IReadOnlyList<FlowOwnPath> Paths { get; init; } = [];

    /// <summary>Nothing changed, and no doubt of it.</summary>
    public static FlowOwnChanges None { get; } = new(CurrentSchema, null, [], [], [], []);

    /// <summary>This change as one that may be another's, every part of it: nobody is said to have made any.</summary>
    internal FlowOwnChanges MadeByNobodyKnown() => this with
    {
        Declarations = [.. Declarations.Select(node => node with { OwnerUnknown = true })],
        Files = [.. Files.Select(file => file with { OwnerUnknown = true })],
        Sides = [.. Sides.Select(sides => sides with { OwnerUnknown = true })],
    };

    /// <summary>
    /// What is wrong with this file as one of its run's (<see cref="Problem()"/>), then with its owner, which only a reader
    /// that holds the run's instances can tell (<paramref name="ids"/>): one no work item's own instance. Null when nothing is.
    /// </summary>
    /// <param name="ids">The run's instances, as its records hold them (<see cref="FlowItems.Ids"/>).</param>
    public string? Problem(FlowInstanceTree ids)
    {
        ArgumentNullException.ThrowIfNull(ids);

        return Problem()
            ?? (Owner is not null && (!ids.Reads(Owner) || ids.ItemOrNone(Owner) != Owner) ? $"its owner '{Owner}' is not a work item's instance" : null);
    }

    /// <summary>
    /// What is wrong with this file by its shape; null when nothing is. Its owner is held to the form of an instance's id
    /// here; which work item it names is held by a reader of the run's instances (<see cref="Problem(FlowInstanceTree)"/>).
    /// </summary>
    public string? Problem()
        => new SchemaAlone(Schema).Problem(CurrentSchema)
            ?? (Owner is not null && !FlowInstanceId.IsId(Owner) ? $"its owner '{Owner}' is not a work item's instance"
            : Declarations.Select(node => node.Problem()).FirstOrDefault(problem => problem is not null) is { } declaration ? declaration
            : Declarations.GroupBy(node => (node.Id, node.Path)).FirstOrDefault(group => group.Count() > 1) is { } twice ? $"it names '{twice.Key.Id}' of '{twice.Key.Path}' twice"
            : Files.Select(file => file.Problem()).FirstOrDefault(problem => problem is not null) is { } file ? file
            : Files.GroupBy(one => (one.Path, one.Kind)).FirstOrDefault(group => group.Count() > 1) is { } same ? $"it says '{same.Key.Path}' is {same.Key.Kind} twice"
            : Sides.Select(sides => sides.Problem()).FirstOrDefault(problem => problem is not null) is { } side ? side
            : Sides.GroupBy(one => (one.Path, one.Rows)).FirstOrDefault(group => group.Count() > 1) is { } again ? $"it keeps the sides of '{again.Key.Path}' twice"
            : BeforeProblem() is { } before ? before
            : Doubts.Select(doubt => doubt.Problem()).FirstOrDefault(problem => problem is not null) is { } unsound ? unsound
            : Paths.Select(path => path.Problem()).FirstOrDefault(problem => problem is not null) is { } path ? path
            : Paths.GroupBy(path => path.Path, StringComparer.Ordinal).FirstOrDefault(group => group.Count() > 1) is { } repeated ? $"it says what was weighed at '{repeated.Key}' twice"
            : null);

    /// <summary>
    /// What is wrong with what it says its changes changed was before them; null when nothing is. Only its shape is held
    /// here: what its places and steps name is the graph's to read, and a record another build told is kept as none there,
    /// never refused here.
    /// </summary>
    private string? BeforeProblem()
        => Before is not null && Unheld is not null ? "it says both what its changes changed was before them and why that could not be told"
            : Unheld is not null && string.IsNullOrWhiteSpace(Unheld) ? "it says what its changes changed was before them could not be told, and not why"
            : Before is not { } before ? null
            : before.Changes.Select(was => OrchestrationRules.RelativePathProblem(was.Change.Path, "a path of what its changes changed was before")).FirstOrDefault(problem => problem is not null) is { } path ? path
            : before.Changes.GroupBy(was => was.Change).FirstOrDefault(group => group.Count() > 1) is { } twice ? $"it says what '{twice.Key.Id ?? twice.Key.Path}' changed was before it twice"
            : before.Steps.Keys.Any(string.IsNullOrWhiteSpace) ? "what its changes changed was before them names a place by nothing"
            : before.Lacking?.Select(lacked => lacked is not { Lack: { } lack, Files.Count: > 0 } ? "it says something was lacking on a side of its changes, and not what, or of which files" : lack.Problem()).FirstOrDefault(problem => problem is not null) is { } lacking ? lacking
            : null;
}

/// <summary>One declaration an agent added, changed or took out.</summary>
/// <param name="Id">Its id in the run's codebase graph.</param>
/// <param name="Kind">Its kind (<see cref="CodeNodeKinds.Declarations"/>).</param>
/// <param name="Name">Its qualified name.</param>
/// <param name="Change">What became of it (<see cref="CodeChanges"/>).</param>
/// <param name="Path">The file it is declared in, or was.</param>
/// <param name="Parent">The declaration it is declared inside, by id; null for one at a file's top.</param>
/// <param name="OwnerUnknown">
/// True where the main tree moved in its file too and no piece of the change is proved to stand apart from what it made
/// there, or a refresh or a rebase took it in, so all of the change may be another's: it counts for what is tested, and
/// nobody is said to have made it. Null otherwise; never false.
/// </param>
public sealed record FlowOwnDeclaration(string Id, string Kind, string Name, string Change, string Path, string? Parent = null, bool? OwnerUnknown = null)
{
    /// <summary>
    /// Where it differs among its own lines as the agent's worktree holds them now (<see cref="CodeChangedNode.Lines"/>):
    /// kept in no record, for it is of one moment of one worktree; none of a recorded change, nor of a registry the agent's
    /// rows change, which no worktree holds with them.
    /// </summary>
    [JsonIgnore]
    public IReadOnlyList<CodeLineHunk> Lines { get; init; } = [];

    /// <summary>What is wrong with this declaration; null when nothing is.</summary>
    public string? Problem()
        => string.IsNullOrWhiteSpace(Id) || string.IsNullOrWhiteSpace(Name) ? "a declaration it names has no id or no name"
            : !CodeNodeKinds.Declarations.Contains(Kind, StringComparer.Ordinal) ? $"'{Kind}' is not a kind of declaration"
            : !CodeChanges.All.Contains(Change, StringComparer.Ordinal) ? $"'{Change}' is not what becomes of a declaration"
            : OrchestrationRules.RelativePathProblem(Path, "a changed path") is { } path ? path
            : Parent is not null && string.IsNullOrWhiteSpace(Parent) ? $"'{Id}' is declared inside nothing it names"
            : OwnerUnknown == false ? $"'{Id}' says its owner is known, which it says by leaving it out"
            : null;
}

/// <summary>One file whose change is no declaration's, or not only theirs.</summary>
/// <param name="Path">The file, relative to the tree and spelt with forward slashes.</param>
/// <param name="Change">What became of the file (<see cref="CodeChanges"/>).</param>
/// <param name="Kind">
/// What of it changed, and why no declaration tells it: one of <see cref="CodeFileChanges"/>, told by its sides, or
/// <see cref="Mode"/> or <see cref="Rows"/>.
/// </param>
/// <param name="OwnerUnknown">
/// True where the main tree moved there too and no piece of that change is proved to stand apart from what it made of the
/// file, or a refresh or a rebase took it in, so all of it may be another's; null otherwise, never false.
/// </param>
public sealed record FlowOwnFile(string Path, string Change, string Kind, bool? OwnerUnknown = null)
{
    /// <summary>Whether the file can be run changed.</summary>
    public const string Mode = "mode";

    /// <summary>An anchor registry the rows the agent filed change as its fold applies them: never a file it wrote.</summary>
    public const string Rows = "rows";

    /// <summary>Every kind.</summary>
    public static readonly IReadOnlyList<string> Kinds = [.. CodeFileChanges.All, Mode, Rows];

    /// <summary>Why the file is told by its path, as a sentence's end.</summary>
    [JsonIgnore]
    public string Why => Kind switch
    {
        Mode => "whether it can be run changed",
        Rows => "the rows the agent filed change it",
        _ => CodeFileChanges.WhyOf(Kind, Change),
    };

    /// <summary>What is wrong with this file; null when nothing is.</summary>
    public string? Problem()
        => OrchestrationRules.RelativePathProblem(Path, "a changed path") is { } path ? path
            : !CodeChanges.All.Contains(Change, StringComparer.Ordinal) ? $"'{Change}' is not what becomes of a file"
            : !Kinds.Contains(Kind, StringComparer.Ordinal) ? $"'{Kind}' is not a kind of change of a file"
            : OwnerUnknown == false ? $"'{Path}' says its owner is known, which it says by leaving it out"
            : null;
}

/// <summary>
/// Both sides of one file an agent changed itself, by which its change can be taken out of a tree and everyone else's left
/// in it: where the tree's file is <paramref name="After"/>, it is <paramref name="Before"/> again, and where others
/// changed it too, a three-way merge takes from it what <paramref name="After"/> did to <paramref name="Before"/>. Where
/// its fold merged the file, these are the side both trees held and the agent's own, never what the merge came to.
/// </summary>
/// <param name="Path">The file, relative to the tree and spelt with forward slashes.</param>
/// <param name="Before">
/// What both trees held there - a committed file as the main checkout would check it out - or, of a registry its rows
/// change, the main tree's file as they were weighed; null where there was none.
/// </param>
/// <param name="After">What the agent's worktree held there, or the registry with its rows applied; null where it held none.</param>
/// <param name="OwnerUnknown">
/// True where some of what lies between them may be another's: the main tree moved there too and some piece of it,
/// however little of a declaration, is not proved to stand apart from what it made there, or a refresh or a rebase took
/// it in. Null otherwise, never false. Whose each change told of the file is, the change itself says.
/// </param>
/// <param name="Rows">True of an anchor registry the rows the agent filed change (<see cref="FlowOwnFile.Rows"/>); null of a file it changed, never false.</param>
public sealed record FlowOwnSides(
    string Path,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] FlowOwnSide? Before,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] FlowOwnSide? After,
    bool? OwnerUnknown = null,
    bool? Rows = null)
{
    /// <summary>What is wrong with these sides; null when nothing is.</summary>
    public string? Problem()
        => OrchestrationRules.RelativePathProblem(Path, "a path whose sides it keeps") is { } path ? path
            : new[] { Before, After }.OfType<FlowOwnSide>().Select(side => side.Problem(Path)).FirstOrDefault(problem => problem is not null) is { } side ? side
            : Before == After ? $"both sides of '{Path}' hold the same"
            : OwnerUnknown == false ? $"the sides of '{Path}' say their owner is known, which they say by leaving it out"
            : Rows == false ? $"the sides of '{Path}' say no rows change it, which they say by leaving it out"
            : null;
}

/// <summary>One side of a file an agent changed itself: all that puts it back as it was.</summary>
/// <param name="Digest">The SHA-256 of its bytes, or of a link's target as git stores it, which are kept under it.</param>
/// <param name="Executable">True where it is a file that can be run, on a platform that keeps such a bit; null otherwise, never false.</param>
/// <param name="Link">True where it is a symbolic link, its bytes the target it names; null of a file, never false.</param>
public sealed record FlowOwnSide(string Digest, bool? Executable = null, bool? Link = null)
{
    /// <summary>What is wrong with this side of the file at <paramref name="path"/>; null when nothing is.</summary>
    /// <param name="path">The file it is a side of, as the problem names it.</param>
    public string? Problem(string path)
        => !OrchestrationRules.IsDigest(Digest) ? $"a side of '{path}' is kept under '{Digest}', which is no SHA-256 digest"
            : Executable == false || Link == false ? $"a side of '{path}' says what it is not, which it says by leaving it out"
            : Executable == true && Link == true ? $"a side of '{path}' is a link, which cannot be run"
            : null;
}

/// <summary>One path of an agent's own change, by what each side of it was weighed to hold: the very change, where a later one holds the same on both.</summary>
/// <param name="Path">The path, relative to the tree and spelt with forward slashes.</param>
/// <param name="Before">What both trees held there; null where there was nothing.</param>
/// <param name="After">What the agent's worktree held there; null where it held nothing.</param>
/// <param name="InMain">
/// True where the main tree moved there too, to just what the agent's worktree held - the same file, or none; null
/// otherwise, never false.
/// </param>
public sealed record FlowOwnPath(
    string Path,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] FlowOwnHeld? Before,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] FlowOwnHeld? After,
    bool? InMain = null)
{
    /// <summary>What <paramref name="path"/>, which was read, was weighed to hold.</summary>
    /// <param name="path">A path of an agent's own change.</param>
    internal static FlowOwnPath Of(AgentOwnPath path) => new(
        path.Path,
        path.Before switch
        {
            TwoChangeAncestor.Committed held => FlowOwnHeld.Of(held.Blob, held.Executable, held.Link),
            TwoChangeAncestor.Shared held => FlowOwnHeld.Of(held.Digest, held.Executable, link: false),
            _ => null,
        },
        path.Link is { } target ? FlowOwnHeld.Of(FileContentHash.Of(WholeFiles.BytesOf(target)), executable: false, link: true)
            : path.After is { } file ? FlowOwnHeld.Of(file.Digest, file.Executable, link: false)
            : null,
        path is { MainMoved: true, Untold: null, Link: null } && path.Main == path.After ? true : null);

    /// <summary>What is wrong with this path; null when nothing is.</summary>
    public string? Problem()
        => OrchestrationRules.RelativePathProblem(Path, "a path it weighed") is { } path ? path
            : new[] { Before, After }.OfType<FlowOwnHeld>().Select(held => held.Problem(Path)).FirstOrDefault(problem => problem is not null) is { } held ? held
            : Before == After ? $"both sides of '{Path}' were weighed to hold the same"
            : InMain == false ? $"it says the main tree did not hold '{Path}' alike, which it says by leaving it out"
            : null;
}

/// <summary>What one side of a path was weighed to hold.</summary>
/// <param name="Content">What names its bytes: their SHA-256, or, of what a commit holds, the id git stores them by.</param>
/// <param name="Executable">True where it is a file that can be run, on a platform that keeps such a bit; null otherwise, never false.</param>
/// <param name="Link">True where it is a symbolic link, its bytes the target it names; null of a file, never false.</param>
public sealed record FlowOwnHeld(string Content, bool? Executable = null, bool? Link = null)
{
    /// <summary>What <paramref name="content"/> names the bytes of.</summary>
    internal static FlowOwnHeld Of(string content, bool executable, bool link) => new(content, executable ? true : null, link ? true : null);

    /// <summary>What is wrong with this side of the file at <paramref name="path"/>; null when nothing is.</summary>
    /// <param name="path">The file it is a side of, as the problem names it.</param>
    public string? Problem(string path)
        => !OrchestrationRules.IsDigest(Content) && OrchestrationRules.CommitProblem(Content, "content") is not null ? $"a side of '{path}' was weighed to hold '{Content}', which names no content"
            : Executable == false || Link == false ? $"what was weighed at a side of '{path}' says what it is not, which it says by leaving it out"
            : null;
}

/// <summary>Something of an agent's own change that could not be told.</summary>
/// <param name="Path">The file it is of; null where it is of no one file, and any may have changed.</param>
/// <param name="Why">Why it could not be told.</param>
public sealed record FlowOwnDoubt([property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? Path, string Why)
{
    /// <summary>Whether what was moved or taken away there stood for what is below it, as a submodule does (<see cref="GraphAffectedDoubt.Below"/>). Never kept: what an agent changed says it of a link by what it weighed (<see cref="FlowOwnHeld.Link"/>).</summary>
    [JsonIgnore]
    public bool Below { get; init; }

    /// <summary>What is wrong with this doubt; null when nothing is.</summary>
    public string? Problem()
        => Path is not null && OrchestrationRules.RelativePathProblem(Path, "a path in doubt") is { } path ? path
            : string.IsNullOrWhiteSpace(Why) ? "a doubt it names does not say why"
            : null;
}

/// <summary>
/// An agent's own change that left it other than by a fold of the run, as the run's ledger of its folds names it: a
/// step's refresh, or its move of the agent's base, about to take in what both trees changed, which it is no longer told
/// from, and so was told first; or a command run by hand - a fold, a deletion, a refresh, a move of its base or a seed -
/// about to take what the agent changed, which no step told. Written by each of them right before it writes anything else.
/// </summary>
/// <param name="Id">The entry's id: <c>m&lt;n&gt;</c>, in the order written.</param>
/// <param name="Instance">The refresh or rebase step's instance; null for a command run by hand.</param>
/// <param name="Agent">The agent.</param>
/// <param name="At">When it was written.</param>
/// <param name="After">
/// The newest fold the ledger held when it was written, by its id, so which of them came first is never a question of the
/// clock; null where it held none.
/// </param>
/// <param name="Paths">Each path whose own change left the agent, or may have, in order.</param>
/// <param name="Told">
/// True where what it changed there was told, and is kept under the entry's id (<see cref="FlowOwnChanges"/>); null for a
/// command run by hand, which tells none, and where a step's could not weigh it. Never false.
/// </param>
public sealed record FlowOwnMove(
    string Id,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? Instance,
    string Agent,
    [property: JsonConverter(typeof(FlowTimeConverter))] DateTimeOffset At,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? After,
    IReadOnlyList<string> Paths,
    bool? Told = null) : IRecordEntry
{
    /// <summary>What a move's id begins with, before its place.</summary>
    internal const string IdPrefix = "m";

    /// <summary>The id the <paramref name="n"/>-th move of a run takes.</summary>
    /// <param name="n">Its place, from 1.</param>
    public static string IdOf(int n) => OrchestrationRules.Numbered(IdPrefix, n);

    /// <summary>Whether <paramref name="id"/> is a move's id, <c>m&lt;n&gt;</c> from 1.</summary>
    /// <param name="id">The id, as a ledger writes it.</param>
    public static bool IsId(string? id) => OrchestrationRules.IsNumbered(id, IdPrefix);

    /// <summary>What is wrong with this entry; null when nothing is.</summary>
    public string? Problem()
        => !IsId(Id) ? $"'{Id}' is not a move's id"
            : Instance is not null && !FlowInstanceId.IsId(Instance) ? $"'{Instance}' is not an instance id"
            : OrchestrationRules.NameProblem(Agent) is { } name ? $"its agent: {name}"
            : Paths.Count == 0 ? "it names no path"
            : Paths.Select(path => OrchestrationRules.RelativePathProblem(path, "a path it names")).FirstOrDefault(problem => problem is not null) is { } wrong ? wrong
            : Paths.Distinct(StringComparer.Ordinal).Count() != Paths.Count ? "it names a path twice"
            : Told == false ? "it says its change was not told, which it says by leaving it out"
            : Told == true && Instance is null ? "it says its change was told, and names no step of the run, and only a step tells one"
            : null;
}
