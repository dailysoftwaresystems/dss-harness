using DssHarness.Core.Repository;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// What a project file's extract says of other files, gathered as its implementation reads it, alike for every project
/// file: the files its project is built or tested with, each an import, and the files it takes in, each an item
/// (<see cref="ExtractItem"/>).
/// </summary>
/// <remarks>
/// <para>
/// A file a project file imports is part of how its project is built and tested, so a change of it is a change of the
/// whole project, and every test of it follows. So only what decides that is imported - what the tools look for by names
/// of their own (<see cref="Find"/>) and what the file itself gives them (<see cref="Import"/>): a lock file, a
/// runner's configuration, a test's set-up. The project's own code and the data its code reads never are - neither its
/// entry nor what it embeds, copies or packs - since what reaches those follows from what uses them; nor is what only
/// says how code is written, checked, measured or reported on - an <c>.editorconfig</c>, a linter's, a formatter's or a
/// coverage tool's configuration - which changes nothing a test finds; but what the manifest itself gives a linter by a
/// section of its own (<see cref="ConfigExtends.PackageMembers"/>) is what the file names, and is.
/// </para>
/// <para>
/// Each import makes no name visible (<see cref="ExtractImport.Show"/> lets none), so no reference is looked for
/// through it, and none is counted as bound by it. One whose file the tree does not hold is no edge and no doubt, and
/// is one as soon as the file is added.
/// </para>
/// <para>
/// No text longer than a path may be (<see cref="LongestPath"/>) names a file, so none is taken in, looked for or put
/// together (<see cref="Join"/>): a project file that gives each of many names one directory, or one place, never makes
/// more of it than that.
/// </para>
/// </remarks>
/// <param name="path">The project file's path, relative to the tree's root with forward separators.</param>
/// <param name="lines">How many lines it has.</param>
internal sealed class ProjectFiles(string path, int lines)
{
    /// <summary>The longest path that names a file (<see cref="CodeGraphIds.LongestPath"/>).</summary>
    public const int LongestPath = CodeGraphIds.LongestPath;

    private readonly List<ExtractImport> _imports = [];
    private readonly List<ExtractItem> _items = [];
    private readonly List<ExtractDynamic> _doubts = [];

    /// <summary>What its project is built or tested with, in the order it was said.</summary>
    public IReadOnlyList<ExtractImport> Imports => _imports;

    /// <summary>What its project takes in, in the order it was said; <see langword="null"/> where nothing is.</summary>
    public IReadOnlyList<ExtractItem>? Items => _items.Count > 0 ? _items : null;

    /// <summary>Each place where what its project's tools load is not told (<see cref="Wide"/>), in the order it was said.</summary>
    public IReadOnlyList<ExtractDynamic> Doubts => _doubts;

    /// <summary>
    /// Marks <paramref name="line"/>, where what the project's tools load is not told: it may be any file of the project.
    /// </summary>
    /// <param name="line">The line, from 1.</param>
    /// <param name="why">What is not told there.</param>
    /// <param name="kind">The mark's kind, the sign of the limit that says it (<see cref="CodeGraphLimit.Signs"/>).</param>
    public void Wide(int line, string why, string kind)
        => _doubts.Add(new ExtractDynamic(FileExtract.LineWithin(line, lines), ExtractText.Whole(why), kind));

    /// <summary>
    /// The path <paramref name="name"/> in <paramref name="directory"/>, as written; <see langword="null"/> where it would
    /// be longer than any path (<see cref="LongestPath"/>), which their lengths say before anything is put together.
    /// </summary>
    /// <param name="directory">A directory, with no separator at its end.</param>
    /// <param name="name">A path from it.</param>
    public static string? Join(string directory, string name)
        => (long)directory.Length + name.Length < LongestPath ? $"{directory}/{name}" : null;

    /// <summary>
    /// <paramref name="written"/>, what a project file calls its project or one it depends on, as a node's name and a
    /// reference's are: whole text (<see cref="ExtractText.Whole"/>); <see langword="null"/> where it names none - it is
    /// blank, or of several lines.
    /// </summary>
    /// <param name="written">The name, as the file holds it; none names nothing.</param>
    public static string? Name(string? written)
        => string.IsNullOrWhiteSpace(written) || written.AsSpan().ContainsAny('\r', '\n') ? null : ExtractText.Whole(written);

    /// <summary>
    /// Imports what the project's tools look for by names of their own, written nowhere: each of <paramref name="beside"/>
    /// in the file's own directory, and each of <paramref name="above"/> there and in every directory above it, to the
    /// tree's root - every level's, never the nearest's alone: some tools read every level's, one that takes the nearest
    /// looks from where it is run, which no file says, and what it finds often takes in the next one above in words of its
    /// own. Each of those is one import of every level (<see cref="ExtractImport.EveryLevel"/>), so what the extract says
    /// of it is its name alone, however deep the file stands.
    /// </summary>
    /// <param name="beside">Paths from the file's own directory.</param>
    /// <param name="above">Paths from its own directory and from each above it.</param>
    public void Find(IReadOnlyList<string> beside, IReadOnlyList<string> above)
    {
        foreach (var name in beside)
        {
            Import([name], 1);
        }

        foreach (var name in above)
        {
            if (Place(name)?.Written is { } named)
            {
                _imports.Add(new ExtractImport(CodeImportForms.Relative, named, FileExtract.LineWithin(1, lines)) { Show = [], EveryLevel = true });
            }
        }
    }

    /// <summary>
    /// Imports the first of <paramref name="tried"/> that is a file of the tree, each standing in for the one before it;
    /// one that names no file a tree can hold is passed over. A path of the machine (<see cref="CodeGraphTreeRoot.IsAbsolute"/>)
    /// is what every tool that joins a path to a directory - Node's, Python's, MSBuild's, a compiler's - reads as it stands,
    /// whatever the directory: it is imported as one (<see cref="CodeImportForms.Machine"/>), kept as written, its separators
    /// forward ones, and read by the link where the tree stands.
    /// </summary>
    /// <param name="tried">The paths, from the file's own directory, or - of the address form - the addresses.</param>
    /// <param name="line">The line it is written on.</param>
    /// <param name="form">How each is read: <see cref="CodeImportForms.Relative"/>, <see cref="CodeImportForms.Address"/> or <see cref="CodeImportForms.Machine"/>.</param>
    public void Import(IEnumerable<string> tried, int line, string form = CodeImportForms.Relative)
    {
        ArgumentNullException.ThrowIfNull(tried);

        ImportRun(new ExtendsRun(form, [.. tried.Select(target => (ExtendsTarget)target)]), line);
    }

    /// <summary>
    /// Imports the first target of <paramref name="run"/>, what a configuration's value names, that is a file of the tree, as
    /// <see cref="Import"/> imports one, each by the lookup it is tried by.
    /// </summary>
    /// <param name="run">What the value names, as the tool that reads it finds the file.</param>
    /// <param name="line">The line it is written on.</param>
    public void ImportRun(ExtendsRun run, int line)
    {
        ArgumentNullException.ThrowIfNull(run);

        var form = run.Form;
        var first = true;

        foreach (var (written, through) in run.Tried)
        {
            var read = form == CodeImportForms.Relative ? CodeImportForms.OfPath(written) : form;

            if ((read == CodeImportForms.Relative ? Place(written)?.Written : read == CodeImportForms.Machine ? CodeGraphIds.Slashed(Text(written)) : Text(written)) is not { } target)
            {
                continue;
            }

            _imports.Add(ExtendsRun.Import(read, target, FileExtract.LineWithin(line, lines), through, fallback: !first));
            first = false;
        }
    }

    /// <summary>
    /// Imports the file <paramref name="name"/> of the nearest directory that holds one - <paramref name="from"/>, or one
    /// above it - as one import (<see cref="ExtractImport.From"/>), however many directories there are; none where either
    /// is no path of the tree's.
    /// </summary>
    /// <param name="from">The directory looked in first, from the file's own.</param>
    /// <param name="name">A path from each directory.</param>
    /// <param name="line">The line it is written on.</param>
    public void ImportNearest(string from, string name, int line)
    {
        if (Place(from) is { } place && Text(name) is { } target && CodeGraphIds.Normalize(target) is { } named && !string.IsNullOrWhiteSpace(named))
        {
            _imports.Add(new ExtractImport(CodeImportForms.Relative, named, FileExtract.LineWithin(line, lines)) { From = place.Written, Show = [] });
        }
    }

    /// <summary>
    /// Takes in <paramref name="files"/> as one item, but for <paramref name="except"/>: each a path or a glob from the
    /// file's own directory. One that climbs out of the tree, or is no glob a set of files holds, is passed over, and so
    /// is the item where none is left.
    /// </summary>
    /// <param name="files">What is taken in.</param>
    /// <param name="line">The line it is written on.</param>
    /// <param name="except">What is left out of it.</param>
    /// <param name="seen">The template of where the project sees each (<see cref="ExtractItem.Seen"/>); one that is blank says nothing.</param>
    /// <param name="copies">Whether the project copies each there (<see cref="ExtractItem.Copies"/>).</param>
    /// <param name="embedded">The template of the name each is found by (<see cref="ExtractItem.Embedded"/>); one that is blank says nothing.</param>
    /// <param name="builds">Whether the build makes something of each (<see cref="ExtractItem.Builds"/>).</param>
    public void Take(IEnumerable<string> files, int line, IEnumerable<string>? except = null, string? seen = null, bool copies = false, string? embedded = null, bool builds = false)
    {
        ArgumentNullException.ThrowIfNull(files);

        List<string> taken = [.. files.Select(Taken).OfType<string>().Distinct(StringComparer.Ordinal)];

        if (taken.Count == 0)
        {
            return;
        }

        List<string> left = [.. (except ?? []).Select(Taken).OfType<string>().Distinct(StringComparer.Ordinal)];

        _items.Add(new ExtractItem(taken, FileExtract.LineWithin(line, lines))
        {
            Except = left.Count > 0 ? left : null,
            Seen = Template(seen),
            Copies = copies,
            Embedded = Template(embedded),
            Builds = builds,
        });
    }

    /// <summary>
    /// Takes in those of <paramref name="files"/> that stand outside the file's own directory, where it says what code its
    /// project has: the code below that directory is the project's already, wherever the file says it is.
    /// </summary>
    /// <param name="files">What is taken in, each a path or a glob from the file's own directory.</param>
    /// <param name="line">The line it is written on.</param>
    /// <param name="except">What is left out of it; what stands below the file's own directory is none of it.</param>
    public void TakeOutside(IEnumerable<string> files, int line, IEnumerable<string>? except = null) => Take(files.Where(IsOutside), line, except?.Where(IsOutside));

    /// <summary>
    /// <paramref name="glob"/> with everything in each directory it may name, as a tool that packs files reads one, or
    /// leaves them out - a path or a wildcard may name a directory as well as a file, which of the two it is told where the
    /// files are, by the glob of the directory's files, since a path is a file alone (<see cref="ExtractItem.Files"/>).
    /// One that is empty is everything.
    /// </summary>
    /// <param name="glob">A glob of a set of files (<see cref="PathText.Glob"/>).</param>
    public static string[] WithContents(string glob)
        => glob.Length == 0 ? ["**"]
            : $"/{glob}".EndsWith("/**", StringComparison.Ordinal) || $"/{glob}".EndsWith("/**/*", StringComparison.Ordinal) ? [glob]
            : $"/{glob}".EndsWith("/*", StringComparison.Ordinal) ? [$"{glob}*"]
            : [glob, $"{glob}/**"];

    /// <summary>
    /// Where <paramref name="written"/>, from the file's own directory, is: as an extract writes it from there - cleaned,
    /// with no climb where it is below that directory - and whole, from the tree's root; <see langword="null"/> where it
    /// names nothing, begins at a root of the machine (<see cref="CodeGraphTreeRoot.IsRooted"/>), climbs out of the tree, is
    /// longer than any path, or is no path's text.
    /// </summary>
    /// <param name="written">A path or a glob, with either separator.</param>
    public (string Written, string Whole)? Place(string written)
    {
        if (Text(written) is not { } text || CodeGraphTreeRoot.IsRooted(text) || CodeGraphIds.Beside(path, text) is not { } whole || whole.Length > LongestPath)
        {
            return null;
        }

        // ../app/a.json of a file in app/ is a.json: only what is outside the directory climbs.
        var directory = CodeGraphIds.DirectoryOf(path);
        var named = whole == directory ? "."
            : directory.Length == 0 ? whole
            : whole.StartsWith(directory + "/", StringComparison.Ordinal) ? whole[(directory.Length + 1)..]
            : CodeGraphIds.Clean(text);

        // Cleaned, "./ " is a blank, which names nothing.
        return string.IsNullOrWhiteSpace(named) ? null : (named, whole);
    }

    /// <summary>Whether <paramref name="written"/>, from the file's own directory, names something outside it.</summary>
    private bool IsOutside(string written) => Place(written) is { } place && (place.Written == ".." || place.Written.StartsWith("../", StringComparison.Ordinal));

    /// <summary><paramref name="written"/> as a file or a glob of an item; <see langword="null"/> where it can be none: a directory above by itself is everything in it.</summary>
    private string? Taken(string written)
    {
        if (Place(written)?.Written is not { } named)
        {
            return null;
        }

        var glob = named.Split('/')[^1] is "." or ".." ? CodeGraphIds.Clean($"{named}/**") : named;

        return new ExtractItem([glob], 1).Problem(1) is null ? glob : null;
    }

    /// <summary>
    /// <paramref name="written"/> as whole text (<see cref="ExtractText.Whole"/>); <see langword="null"/> where it is
    /// longer than any path, blank, an address of the web, or holds a character no path does.
    /// </summary>
    private static string? Text(string written)
        => written.Length > LongestPath || string.IsNullOrWhiteSpace(written) || written.Contains("://", StringComparison.Ordinal) || written.AsSpan().ContainsAnyInRange('\0', '\u001f')
            ? null
            : ExtractText.Whole(written);

    /// <summary><paramref name="written"/>, a name an item gives each of its files, as whole text; <see langword="null"/> where it gives none, or one that is blank.</summary>
    private static string? Template(string? written) => string.IsNullOrWhiteSpace(written) ? null : ExtractText.Whole(written);
}
