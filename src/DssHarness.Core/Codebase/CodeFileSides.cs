namespace DssHarness.Core.Codebase;

/// <summary>What one side of a file's change holds: one of the five kinds below, and no other.</summary>
public abstract record CodeFileSide
{
    private CodeFileSide()
    {
    }

    /// <summary>No file.</summary>
    public static CodeFileSide Nothing { get; } = new None();

    /// <summary>No file (<see cref="Nothing"/>).</summary>
    public sealed record None : CodeFileSide;

    /// <summary>What a commit holds: a blob of the repository, read as git stores it.</summary>
    /// <param name="Id">The blob's id.</param>
    public sealed record Blob(string Id) : CodeFileSide;

    /// <summary>The bytes of a file: one that no longer hashes to what it did is never read as them.</summary>
    /// <param name="At">The file, absolute: one nothing else writes or moves, for it may be opened more than once.</param>
    /// <param name="Digest">The SHA-256 of its content as it was weighed.</param>
    public sealed record Bytes(string At, string Digest) : CodeFileSide;

    /// <summary>The bytes of a file another process may write or move: read from a copy nothing does, made only where they are read.</summary>
    /// <param name="Digest">The SHA-256 of its content as it was weighed.</param>
    /// <param name="CopyAsync">Answers a file that holds that content and nothing else writes or moves; or why there is none, to follow the side it is.</param>
    public sealed record Copied(string Digest, Func<CancellationToken, Task<(string? File, string? Why)>> CopyAsync) : CodeFileSide;

    /// <summary>A file whose bytes cannot be read: what it held is not known.</summary>
    /// <param name="Why">Why not, to follow the side it is.</param>
    public sealed record Unread(string Why) : CodeFileSide;
}

/// <summary>One file's change by its sides, whatever tree or commit each is of.</summary>
/// <param name="Path">The file's path, relative to its tree with forward separators: the sides of one path are of one file.</param>
/// <param name="Before">What it was.</param>
/// <param name="After">What it was made.</param>
public sealed record CodeFileSides(string Path, CodeFileSide Before, CodeFileSide After)
{
    /// <summary>
    /// What another made of <see cref="Before"/>, where another changed the file too: what is not proved to stand apart
    /// from all of it may be either's change. Null where nothing else did.
    /// </summary>
    public CodeFileSide? Other { get; init; }

    /// <summary>Whether what no side's bytes tell changed too: whether it can be run. The file itself is changed then, whatever its code says.</summary>
    public bool Runs { get; init; }

    /// <summary>Whether it was a link before the change, whose <see cref="Before"/> is the target it named: once taken out, no view says it was one.</summary>
    public bool WasLink { get; init; }

    /// <summary>What is said of a file whose <see cref="Before"/> could not be had, to follow the file.</summary>
    /// <param name="why">Why not, to follow the side.</param>
    public static string BeforeUnread(string why) => $"as it was before the change, {why}";

    /// <summary>What is said of a file whose <see cref="After"/> could not be had, to follow the file.</summary>
    /// <param name="why">Why not, to follow the side.</param>
    public static string AfterUnread(string why) => $"as the change made it, {why}";
}

/// <summary>What the changes of files given by their sides are, and what they changed was before them.</summary>
/// <param name="Files">Each file, in the order given.</param>
public sealed record CodebaseGraphCompared(IReadOnlyList<CodeComparedFile> Files)
{
    /// <summary>
    /// What the changes changed was before them, told of all of them together (<see cref="CodebaseAffected.Before"/>): what
    /// reached what they took out, what a declaration they changed or a file they touched no longer reaches or is reached
    /// by, and the doubts there were - what no later view of the tree can say. It names each declaration they told and each
    /// file given that a graph lists and was compared. Null where none was, where it was not asked, and where it could not
    /// be told (<see cref="Unheld"/>).
    /// </summary>
    public GraphBefore? Before { get; init; }

    /// <summary>
    /// Why <see cref="Before"/> could not be told, so that what reached each change before it is not known
    /// (<see cref="GraphAffectedDoubts.Unheld"/>); null where it was, where nothing was compared, and where it was not asked.
    /// </summary>
    public string? Unheld { get; init; }

    /// <summary>
    /// Each file given that is test code in the view before the changes or after them (<see cref="CodebaseGraphQueries.TestFile"/>):
    /// none where <see cref="Before"/> could not be told, or was not asked.
    /// </summary>
    public IReadOnlySet<string> TestFiles { get; init; } = new HashSet<string>(StringComparer.Ordinal);
}

/// <summary>One file's change, told by its sides.</summary>
/// <param name="Path">The file's path.</param>
public sealed record CodeComparedFile(string Path)
{
    /// <summary>Why the file could not be compared, so what it changed is not known; null where it was.</summary>
    public string? Uncompared { get; init; }

    /// <summary>Each declaration it added, changed or took out (<see cref="CodebaseGraphChanges.Compared"/>).</summary>
    public IReadOnlyList<CodeChangedNode> Nodes { get; init; } = [];

    /// <summary>
    /// The ids of <see cref="Nodes"/> that may be all another's change too: no piece of what changed in them is proved to
    /// stand apart from what <see cref="CodeFileSides.Other"/> holds. All of them where that, or a side, was not read as text.
    /// </summary>
    public IReadOnlySet<string> MayBeOthers { get; init; } = new HashSet<string>(StringComparer.Ordinal);

    /// <summary>
    /// What became of the file and what of it no declaration of <see cref="Nodes"/> tells, where there is any: one of
    /// <see cref="CodeChanges"/> and one of <see cref="CodeFileChanges"/>. Null where the declarations tell all of it, and
    /// where nothing changed.
    /// </summary>
    public (string Change, string Kind)? Own { get; init; }

    /// <summary>
    /// Whether <see cref="Own"/> may be all another's change too, as <see cref="MayBeOthers"/> says of the declarations:
    /// so it is of a file both added, and of one both took out.
    /// </summary>
    public bool OwnMayBeOthers { get; init; }

    /// <summary>Whether what it says beside its code changed: a comment, or the documentation a declaration begins with (<see cref="FileExtract.BesideCode"/>).</summary>
    public bool Beside { get; init; }

    /// <summary>
    /// Whether what it writes changed, but for what it says beside its code and how it is laid out: its code, a statement that
    /// only binds names, or code no build compiles (<see cref="FileExtract.CodeWritten"/>).
    /// </summary>
    public bool Writes { get; init; }

    /// <summary>Whether it is documentation, by the reader of its language (<see cref="ICodeGraphExtractor.Documents"/>).</summary>
    public bool Documents { get; init; }

    /// <summary>
    /// Whether it changed what a declaration is to those that use it: a type or a member of one added or taken out, or a header
    /// that says otherwise. What a type's own head says beside its header is told with its code (<see cref="GraphBefore.Changes"/>).
    /// </summary>
    public bool Shapes { get; init; }
}

/// <summary>What of a file's change no declaration tells: why the file itself is named as changed.</summary>
public static class CodeFileChanges
{
    /// <summary>The whole file was added or taken out, whatever it declares.</summary>
    public const string Whole = "whole";

    /// <summary>
    /// Lines of a file that declares something, held by no declaration the change tells: outside every declaration - an
    /// import, a comment above one, a statement of the file's own - or of one that moved as it was.
    /// </summary>
    public const string Outside = "outside";

    /// <summary>A file that declares nothing on either side.</summary>
    public const string Undeclared = "undeclared";

    /// <summary>A file that is not text.</summary>
    public const string Binary = "binary";

    /// <summary>A file no graph of the run lists, which none is read of.</summary>
    public const string Unlisted = "unlisted";

    /// <summary>Nothing but how the file is written: blank lines beside its declarations, how its lines end, or its encoding.</summary>
    public const string Layout = "layout";

    /// <summary>Every kind.</summary>
    public static IReadOnlyList<string> All { get; } = [Whole, Outside, Undeclared, Binary, Unlisted, Layout];

    /// <summary>Why a file of <paramref name="kind"/> is named as changed itself, as a sentence's end.</summary>
    /// <param name="kind">One of <see cref="All"/>.</param>
    /// <param name="change">What became of the file: one of <see cref="CodeChanges"/>.</param>
    public static string WhyOf(string kind, string change) => kind switch
    {
        Whole => change == CodeChanges.Added ? "the whole file was added" : "the whole file was removed",
        Outside => "lines no changed declaration holds changed",
        Undeclared => "it declares nothing",
        Binary => "it is not text",
        Unlisted => "no codebase graph of the run lists it",
        Layout => "only its blank lines, its line ends or its encoding changed",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Not a change of a file no declaration tells."),
    };
}
