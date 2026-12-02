using System.Text.Json.Serialization;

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

    /// <summary>What is said of a file whose <see cref="Before"/> could not be had, to follow the file.</summary>
    /// <param name="why">Why not, to follow the side.</param>
    public static string BeforeUnread(string why) => $"as it was before the change, {why}";

    /// <summary>What is said of a file whose <see cref="After"/> could not be had, to follow the file.</summary>
    /// <param name="why">Why not, to follow the side.</param>
    public static string AfterUnread(string why) => $"as the change made it, {why}";
}

/// <summary>What the changes of files given by their sides are, and what reached anything they took out.</summary>
/// <param name="Files">Each file, in the order given.</param>
/// <param name="Reached">
/// Each edge that touched a declaration, or a whole file, the changes took out of the tree, as the tree stood before
/// them: what reached it, and what it reached. None where nothing left the tree, or it was not asked.
/// </param>
public sealed record CodebaseGraphCompared(IReadOnlyList<CodeComparedFile> Files, IReadOnlyList<CodeReach> Reached)
{
    /// <summary>Why what reached what the changes took out could not be told; null where it was, where nothing was taken out, and where it was not asked.</summary>
    public string? Unreached { get; init; }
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
}

/// <summary>
/// One edge of a codebase graph that touched a declaration, or a file, a change took out: no later graph of the tree
/// holds it.
/// </summary>
/// <param name="From">The id of the node it left.</param>
/// <param name="FromPath">A file that declared that node; null where no file did.</param>
/// <param name="To">The id of the node it reached.</param>
/// <param name="ToPath">A file that declared that node; null where no file did.</param>
/// <param name="Kind">Its kind: one of <see cref="CodeEdgeKinds.All"/>.</param>
/// <param name="Confidence">How sure it was: one of <see cref="CodeConfidences.All"/>.</param>
public sealed record CodeReach(
    string From,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? FromPath,
    string To,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? ToPath,
    string Kind,
    string Confidence);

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
