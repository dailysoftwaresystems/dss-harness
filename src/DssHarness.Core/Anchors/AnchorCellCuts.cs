using System.Text.RegularExpressions;
using DssHarness.Core.Text;

namespace DssHarness.Core.Anchors;

/// <summary>How a cell's text is cut (<see cref="AnchorCellCuts"/>).</summary>
public enum AnchorCutKind
{
    /// <summary>An id cut where a line ends.</summary>
    IdAtALineEnd,

    /// <summary>An id with a space after one of its hyphens.</summary>
    IdWithASpace,

    /// <summary>A path broken across a line after a '/'.</summary>
    PathAtALineEnd,

    /// <summary>A path with a space after a '/'.</summary>
    PathWithASpace,
}

/// <summary>One id or path a cell would store broken.</summary>
/// <param name="Kind">How it is cut.</param>
/// <param name="Heading">The cell, by its heading.</param>
/// <param name="Shown">The cut text, on one line, as a refusal shows it.</param>
/// <param name="Stored">As the cell would store it.</param>
public sealed record AnchorCellCut(AnchorCutKind Kind, string Heading, string Shown, string Stored)
{
    /// <summary>Why it is refused, as the commands that write a row say it; whoever says it otherwise says it by <see cref="Kind"/>.</summary>
    public string Why => $"The {Heading} holds " + Kind switch
    {
        AnchorCutKind.IdAtALineEnd => $"an anchor id cut where a line ends ('{Shown}'): stored, the line break is a space, "
            + "so the row would hold an id no search for the real one finds. Keep every id whole on one line.",
        AnchorCutKind.IdWithASpace => $"an anchor id with a space after one of its hyphens ('{Shown}'), which cuts it in two. Keep every id whole.",
        AnchorCutKind.PathAtALineEnd => $"a path broken across a line after a '/' ('{Shown}'): stored, the path has a space in it. Write every path whole on one line.",
        _ => $"a path with a space after a '/' ('{Shown}', as it would be stored), which cuts it in two. Write every path whole.",
    };
}

/// <summary>
/// What a cell would store broken, refused before it is written: a cell is stored on one line, each line break a space
/// (<see cref="AnchorCells.Flatten"/>), so an id or a path that a line break or a space cuts is stored as a false one no
/// search for the real one finds.
/// </summary>
/// <remarks>
/// Two cuts were paid for once by a consumer: a composer that joined wrapped lines stored three paths cut after a
/// <c>/</c> - <c>tests/hir/ test_x.cpp</c> - in a registry, and an id wrapped after a hyphen is stored as two words.
/// <list type="bullet">
/// <item>An id cut where a line ends is found as check-anchor-citations finds one (<see cref="AnchorIdScanner"/>): at a
/// hyphen that ends the line, or where the next line carries it on into a row's id.</item>
/// <item>An id with a space after one of its hyphens - typed, or left by a composer that joined the lines - spanning the
/// segments a citation carries: so <c>the D- prefix</c> is no id cut, and <c>D-AREA- TOPIC</c> is one.</item>
/// <item>A path's directory ending a line before a file's name, in the text as written.</item>
/// <item>A path with a space after a <c>/</c> before a file's name, as the cell will be stored, where it starts at a
/// directory at the top of the tree, named as the tree spells it.</item>
/// </list>
/// A file's name is a word holding <c>_</c>, <c>.</c> or <c>-</c> and ending in a letter or a digit, so prose passes that
/// only looks like a path - "no src/hir/ or src/mir/", a sentence ending "read/ write." - as does a name with neither, such
/// as <c>Makefile</c>, which no rule can tell from a word. A cut the cell already held is history, and is not judged again.
/// <para>
/// Each pattern is matched by the linear engine (<see cref="LinearRegex"/>), which looks neither behind nor ahead: what
/// may not stand just before or just after a cut is matched as a character of the match's own, or the text's start or
/// end, around the cut itself (the group <c>cut</c>), and each search goes on from the cut's end - so a character that
/// ended one cut may begin the next.
/// </para>
/// </remarks>
public sealed class AnchorCellCuts
{
    /// <summary>What comes just before a path: the text's start, or a character no path holds, which would make it the tail of a longer word.</summary>
    private const string NotAfterPathCharacter = "(?:^|[^A-Za-z0-9_./-])";

    /// <summary>What comes just after a file's name: a character no path holds, or the text's end.</summary>
    private const string NotBeforePathCharacter = @"(?:[^A-Za-z0-9_./-]|\z)";

    /// <summary>The directories a path runs through, each ended by its '/'.</summary>
    private const string Directories = "(?:[A-Za-z0-9_.-]+/)*";

    /// <summary>A file's name, as a word that could be one: holding '_', '.' or '-', and ending in a letter or a digit.</summary>
    private const string FileName = @"\.?[A-Za-z0-9]+[_.-][A-Za-z0-9_./-]*[A-Za-z0-9]";

    /// <summary>
    /// A file's name at a sentence's end, the period after it no part of it: one ending in two letters or digits, so the
    /// abbreviations prose is full of - "e.g.", "i.e.", "a.m." - are none.
    /// </summary>
    private const string FileNameEndingASentence = @"\.?[A-Za-z0-9]+[_.-][A-Za-z0-9_./-]*[A-Za-z0-9]{2}";

    /// <summary>
    /// A path cut as <paramref name="before"/> says before its file's name: within a sentence, or at its end - the group
    /// <c>cut</c> or the group <c>ended</c>.
    /// </summary>
    private static string PathOf(string before)
        => $@"{NotAfterPathCharacter}(?:(?<cut>{before}{FileName}){NotBeforePathCharacter}|(?<ended>{before}{FileNameEndingASentence})\.+{NotBeforePathCharacter})";

    /// <summary>A directory ending a line, and a file's name opening the next: a path the line cut after its '/'.</summary>
    private static readonly Regex WrappedPath = LinearRegex.Compile(
        PathOf($@"[A-Za-z0-9_.-]+/{Directories}[ \t]*{AnchorCells.LineBreakPattern}[ \t]*"));

    /// <summary>One line break, each boundary a value is broken at (<see cref="AnchorCells.LineBreakPattern"/>).</summary>
    private static readonly Regex LineBreak = LinearRegex.Compile(AnchorCells.LineBreakPattern);

    private readonly AnchorIdScanner _scanner;
    private readonly Regex _spacedId;
    private readonly Regex? _spacedPath;

    /// <param name="scanner">How the tree's ids are found, and a cut one told.</param>
    /// <param name="roots">The names of the directories at the top of the tree, where a path a cell cites starts.</param>
    public AnchorCellCuts(AnchorIdScanner scanner, IEnumerable<string> roots)
    {
        ArgumentNullException.ThrowIfNull(scanner);
        ArgumentNullException.ThrowIfNull(roots);

        _scanner = scanner;

        var prefix = Regex.Escape(scanner.Rules.Prefix);
        var segment = AnchorIdRules.Segment;

        _spacedId = LinearRegex.Compile(
            $@"(?:^|[^A-Za-z0-9_-])(?<cut>{prefix}-(?:(?:{segment}-)+[ \t]+{segment}(?:-{segment})*|[ \t]+{segment}(?:-{segment})+))");

        var named = roots.Where(root => root.Length > 0).Distinct(StringComparer.Ordinal).Select(Regex.Escape).ToList();

        _spacedPath = named.Count == 0
            ? null
            : LinearRegex.Compile(PathOf($@"(?:{string.Join('|', named)})/{Directories}[ \t]+"));
    }

    /// <summary>What <paramref name="text"/> would store broken: each cut once, but for those it held already.</summary>
    /// <param name="text">The value as its author wrote it.</param>
    /// <param name="heading">The cell, as a refusal names it.</param>
    /// <param name="stored">What the cell holds now, whose cuts are history; null for a row not written yet.</param>
    /// <param name="hasRow">Whether an id has a row, which says whether a line carries an id on.</param>
    public IReadOnlyList<AnchorCellCut> Of(string text, string heading, string? stored, Func<string, bool> hasRow)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(hasRow);

        var history = stored is null
            ? []
            : Cuts(stored, heading, hasRow).Select(cut => cut.Stored).ToHashSet(StringComparer.Ordinal);

        return [.. Cuts(text, heading, hasRow).DistinctBy(cut => cut.Stored).Where(cut => !history.Contains(cut.Stored))];
    }

    /// <summary>Every cut <paramref name="text"/> holds.</summary>
    private IEnumerable<AnchorCellCut> Cuts(string text, string heading, Func<string, bool> hasRow)
    {
        foreach (var citation in _scanner.Scan(heading, AnchorCells.WithLineFeeds(text), hasRow).Where(citation => citation.Cut))
        {
            yield return new(AnchorCutKind.IdAtALineEnd, heading, citation.Written, citation.Written);
        }

        foreach (var cut in CutsOf(_spacedId, text))
        {
            yield return new(AnchorCutKind.IdWithASpace, heading, cut, AnchorCells.Flatten(cut));
        }

        foreach (var cut in CutsOf(WrappedPath, text))
        {
            yield return new(AnchorCutKind.PathAtALineEnd, heading, Shown(cut), AnchorCells.Flatten(cut));
        }

        if (_spacedPath is not null)
        {
            foreach (var cut in CutsOf(_spacedPath, AnchorCells.Flatten(text)))
            {
                yield return new(AnchorCutKind.PathWithASpace, heading, cut, cut);
            }
        }
    }

    /// <summary>A match holding a line break, each break written as <c>\n</c>, so the refusal is one line.</summary>
    private static string Shown(string text) => LineBreak.Replace(text, @"\n");

    /// <summary>
    /// Each cut <paramref name="pattern"/> finds in <paramref name="text"/>, in order: its group <c>cut</c>, or <c>ended</c> where a sentence ends there, the search going
    /// on from where that group ends, so the character after one cut may be the one before the next.
    /// </summary>
    private static IEnumerable<string> CutsOf(Regex pattern, string text)
    {
        for (var match = pattern.Match(text); match.Success;)
        {
            var cut = match.Groups["cut"] is { Success: true } within ? within : match.Groups["ended"];

            yield return cut.Value;

            match = pattern.Match(text, cut.Index + cut.Length);
        }
    }
}
