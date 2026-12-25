using System.Buffers;
using System.Text;
using System.Text.RegularExpressions;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;
using DssHarness.Core.Text;

namespace DssHarness.Core.Build;

/// <summary>What one compile of a build read (<see cref="IBuildService.CompiledAsync"/>).</summary>
/// <param name="Source">The file it compiled, whole.</param>
/// <param name="Read">Each file it read, whole, its source among them or not.</param>
public sealed record CompiledSource(string Source, IReadOnlyList<string> Read)
{
    /// <summary>Whether <see cref="Read"/> is all it read; not where nothing says what it did, so it may have read any file.</summary>
    public bool Told { get; init; } = true;

    /// <summary>What it made, whole; <see langword="null"/> where that is not said.</summary>
    public string? Made { get; init; }

    /// <summary>What another compile made (<see cref="Made"/>) that this one read by, a precompiled header: it read what that one did.</summary>
    public IReadOnlyList<string> Through { get; init; } = [];

    /// <summary>
    /// What each of <paramref name="compiles"/> that has a source read, each precompiled header it was made with by the compile that made
    /// that one: as its record names it, or else its build line, as cl's record names neither the header nor what is in it. One whose
    /// command uses a precompiled header that neither names does not say what it read. A step for each file read and each input.
    /// </summary>
    /// <param name="compiles">A build's compiles.</param>
    /// <param name="steps">What the build's steps make from what, where its compiles do not say that of themselves.</param>
    /// <param name="paths">How two paths of the build compare.</param>
    internal static IReadOnlyList<CompiledSource> Of(IReadOnlyList<CompileRead> compiles, IReadOnlyList<BuildStep> steps, StringComparer paths)
    {
        var outputs = compiles.Select(compile => compile.Output).ToHashSet(paths);
        var madeBy = new Dictionary<string, string>(paths);
        var from = new Dictionary<string, List<string>>(paths);

        foreach (var compile in compiles)
        {
            foreach (var made in Work.Each(compile.Makes.Prepend(compile.Output)).Where(IsPrecompiled))
            {
                madeBy.TryAdd(made, compile.Output);
            }
        }

        // A makefile says that a header is made from the object that is made with it, and an object from each header it is made with.
        foreach (var step in steps)
        {
            foreach (var made in Work.Each(step.Makes))
            {
                if (IsPrecompiled(made) && step.From.FirstOrDefault(outputs.Contains) is { } by)
                {
                    madeBy.TryAdd(made, by);
                }
                else if (outputs.Contains(made))
                {
                    if (!from.TryGetValue(made, out var held))
                    {
                        from[made] = held = [];
                    }

                    held.AddRange(Work.Each(step.From).Where(IsPrecompiled));
                }
            }
        }

        var making = madeBy.Values.ToHashSet(paths);

        // The compiles of a target may share one text, which is read once.
        var uses = new Dictionary<string, bool>(ReferenceEqualityComparer.Instance);

        return
        [
            .. compiles.Where(compile => compile.Source is not null).Select(compile =>
            {
                IReadOnlyList<string> through =
                [
                    .. Work.Each((compile.Read ?? []).Concat(compile.From).Concat(from.GetValueOrDefault(compile.Output) ?? []))
                        .Where(IsPrecompiled).Select(file => madeBy.GetValueOrDefault(file)).OfType<string>().Where(made => !paths.Equals(made, compile.Output)).Distinct(paths),
                ];

                return new CompiledSource(compile.Source!, compile.Read ?? [])
                {
                    Made = compile.Output,
                    Through = through,
                    Told = compile.Read is not null && (through.Count > 0 || making.Contains(compile.Output) || compile.Command is not { } command || !Uses(command)),
                };
            }),
        ];

        bool Uses(string command) => uses.TryGetValue(command, out var known) ? known : uses[command] = UsesPrecompiled.IsMatch(command);
    }

    private static bool IsPrecompiled(string path) => path.EndsWith(".pch", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".gch", StringComparison.OrdinalIgnoreCase);

    /// <summary>What a command uses a precompiled header by: cl's own option, and clang's.</summary>
    private static readonly Regex UsesPrecompiled = LinearRegex.Compile(@"(?:^|[\s""])(?:[/-]Yu|-include-pch\b)");
}

/// <summary>One compile, or another step that records what it read, as the build tool that ran it says.</summary>
/// <param name="Output">What it made, whole: where that is gone, the next build makes it again.</param>
/// <param name="Source">What it was made from, whole; <see langword="null"/> where nothing says.</param>
/// <param name="Read">Each file it read, whole, its source among them or not; <see langword="null"/> where nothing says, so it can be any.</param>
/// <param name="Command">
/// The command it ran, with what its own response file holds, or the commands it was one of; <see langword="null"/> where
/// nothing says, so it can look in any directory.
/// </param>
/// <param name="Directory">The directory it ran in, whole, or the one its command goes on from.</param>
/// <param name="AsCl">Whether what it read is what cl prints, which leaves out the system's own headers.</param>
internal sealed record CompileRead(string Output, string? Source, IReadOnlyList<string>? Read, string? Command, string Directory, bool AsCl)
{
    /// <summary>
    /// Whether what it read is what CMake found by looking through its texts, which follows <c>#include</c> alone, and no
    /// name that a macro spells: where one of them includes otherwise, it can have read any file.
    /// </summary>
    public bool Scanned { get; init; }

    /// <summary>What its build line says it makes beside <see cref="Output"/>, whole; none where nothing says.</summary>
    public IEnumerable<string> Makes { get; init; } = [];

    /// <summary>What its build line says it is made from, whole; none where nothing says.</summary>
    public IEnumerable<string> From { get; init; } = [];

    /// <summary>Every file whose text it is known to have read, its source first.</summary>
    public IEnumerable<string> Texts => Source is null ? Read ?? [] : (Read ?? []).Prepend(Source);
}

/// <summary>
/// Which compiles may come to something else for a file that came, or is gone, and that none of them read. A build tool
/// compiles again for a file that a compile read, and never for one it would find before that, or asked for and did not
/// find.
/// </summary>
/// <param name="fileSystem">Looks for what is there.</param>
/// <param name="paths">How paths compare where the files are.</param>
/// <param name="textOf">What a file holds: nothing, where it is not there or cannot be read, as no compile can read it then.</param>
/// <param name="everywhere">What names directories that every compile looks in, as its environment and its compiler do.</param>
/// <param name="systems">The directories of the headers that cl leaves out of what it prints.</param>
/// <param name="windows">What Windows says of where a place is, which tells the machine a path names.</param>
/// <remarks>
/// <para>
/// A compile looks for the files that the ones it reads name, in quotes or between angle brackets: beside each of those,
/// where the name is in quotes, as cl does and what is as it is; and in the directory it runs in, and each that its
/// command, its environment or its compiler names. So what came counts where a name that such a text holds leads to it
/// from one of those, through any link, whatever language the text is in; and what is gone, where that name is in a
/// question whether the file is there, as a compile that read it is made again anyway. A quoted name that is there beside
/// the file that includes it is always that one, and never another. What a framework holds is also found by its name, as
/// Apple's compilers find it: <c>Foo/Bar.h</c> is <c>Foo.framework/Headers/Bar.h</c>, and from what is in a framework,
/// in the ones it holds too. Measured with clang. Each directory on the way to it can be a link, the framework itself
/// among them, whatever the one it leads to is called.
/// </para>
/// <para>
/// In which order a compile looks is not asked, nor whether it reads the line at all. A name that a macro spells is in no
/// text: where one includes by a macro, or the command itself includes, what came counts where it has the name of a file
/// that the compile read, from one of the same directories. A question by such a name is not seen to.
/// </para>
/// </remarks>
internal sealed class IncludeSearch(
    IFileSystem fileSystem,
    StringComparer paths,
    Func<string, string> textOf,
    IReadOnlyCollection<string> everywhere,
    IReadOnlyCollection<string> systems,
    IWindowsPlaces windows)
{
    /// <summary>A name in quotes, after what has a file of that name beside it come first.</summary>
    private static readonly Regex InQuotes = LinearRegex.Compile(
        @"(?<how>#[ \t]*(?:include|import|embed)[ \t]*|__has_(?:include|embed)(?:_next)?[ \t]*\([ \t]*)?""(?<name>[^""\r\n]+)""");

    private static readonly Regex InAngles = LinearRegex.Compile(
        @"(?<how>__has_(?:include|embed)(?:_next)?[ \t]*\([ \t]*)?<(?<name>[^<>\r\n]+)>");

    /// <summary>As Fortran's <c>include</c> has one.</summary>
    private static readonly Regex InApostrophes = LinearRegex.Compile(@"(?<how>)'(?<name>[^'\r\n]+)'");

    /// <summary>An include of what a macro comes to.</summary>
    private static readonly Regex ByMacro = LinearRegex.Compile(@"#[ \t]*(?:include|include_next|import|embed)[ \t]+[A-Za-z_]");

    /// <summary>An include that is none of a C compiler's, as an assembler's own is.</summary>
    private static readonly Regex OfItsOwn = LinearRegex.Compile(@"(?m)^[ \t]*[.%]?[ \t]*(?:include|incbin)\b", RegexOptions.IgnoreCase);

    /// <summary>What ends the name of a framework's directory.</summary>
    private const string Framework = ".framework";

    /// <summary>Where a framework holds its headers.</summary>
    private static readonly string[] Headers = ["Headers", "PrivateHeaders"];

    /// <summary>What a command goes to another directory by, a shell's or CMake's: cmd's first takes <c>/d</c> before it.</summary>
    private static readonly IReadOnlySet<string> Goes = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "cd", "chdir", "pushd" };

    private readonly StringComparison _comparison = PathCase.ComparisonOf(paths);

    /// <summary>What each text names by a name that came or is gone, where it does.</summary>
    private readonly Dictionary<string, List<Mention>> _mentions = new(StringComparer.Ordinal);

    /// <summary>The texts that include by a macro, told only where a file that was read has the name of one that came or is gone.</summary>
    private readonly HashSet<string> _byMacro = new(StringComparer.Ordinal);

    /// <summary>What each command says, by the command itself, which can be of many compiles.</summary>
    private readonly Dictionary<string, Told> _told = new(ReferenceEqualityComparer.Instance);

    private readonly Dictionary<(string Directory, string From), bool> _everywhere = [];

    private readonly RealPaths _real = new(fileSystem);

    /// <summary>The names of what each directory holds.</summary>
    private readonly Dictionary<string, HashSet<string>> _names = new(StringComparer.Ordinal);

    /// <summary>The directories each word names, as they really are, from where it is said.</summary>
    private readonly Dictionary<(string Word, string From), IReadOnlyList<int>> _named = [];

    /// <summary>Each directory that is looked in, by its number, and the other way round: what is asked of many is kept by two of them.</summary>
    private readonly List<string> _directories = [];

    private readonly Dictionary<string, int> _numbers = new(paths);

    /// <summary>Each name that is looked for from directories, by itself.</summary>
    private readonly Dictionary<string, Sought> _sought = new(StringComparer.Ordinal);

    /// <summary>What each name leads to from each directory through a link, by the numbers of both.</summary>
    private readonly Dictionary<(int Directory, int Name), Linked> _linked = [];

    /// <summary>Where the frameworks that each directory is in hold others, by the numbers of those.</summary>
    private readonly Dictionary<string, IReadOnlySet<int>> _frameworks = new(StringComparer.Ordinal);

    /// <summary>A file that came, or is gone.</summary>
    /// <param name="Path">Where it is or was, whole.</param>
    /// <param name="Place">The same, with each link on the way to it followed, and not what it is itself.</param>
    /// <param name="Came">Whether it came.</param>
    private sealed record Changed(string Path, string Place, bool Came);

    /// <summary>A compile, with what it read as it is asked about, each made once, and only where it is.</summary>
    private sealed class Reading(CompileRead compile, StringComparer paths, Func<string, int> numberOf)
    {
        private ILookup<string, string>? _byName;

        private HashSet<int>? _directories;

        public CompileRead Compile { get; } = compile;

        /// <summary>The files it read that have a name.</summary>
        public IEnumerable<string> Named(string name) => (_byName ??= Compile.Texts.ToLookup(file => Path.GetFileName(file), paths))[name];

        /// <summary>Each directory, as it really is, that holds a file it read.</summary>
        public IReadOnlySet<int> Directories
            => _directories ??= [.. Compile.Texts.Select(Path.GetDirectoryName).OfType<string>().Distinct(StringComparer.Ordinal).Select(numberOf)];
    }

    /// <summary>A name that a text holds.</summary>
    /// <param name="Name">The name.</param>
    /// <param name="Quoted">Whether it is in quotes, so it can be looked for beside the text.</param>
    /// <param name="BesideFirst">Whether it is looked for there first.</param>
    /// <param name="Asks">Whether it is asked whether there is one.</param>
    private sealed record Mention(string Name, bool Quoted, bool BesideFirst, bool Asks);

    /// <summary>A name that is looked for from directories.</summary>
    /// <param name="Name">The name, as <see cref="NinjaManifest.Normalize"/> spells it.</param>
    /// <param name="Down">The same, without the steps up that it starts with.</param>
    /// <param name="Framed">
    /// What it is from the directory that holds the framework it names, for each directory that one holds its headers in;
    /// nothing, where it names none.
    /// </param>
    /// <param name="Number">Its number.</param>
    private sealed record Sought(string Name, string Down, IReadOnlyList<string> Framed, int Number);

    /// <summary>What a name leads to from a directory, where a link is on the way to it.</summary>
    /// <param name="Itself">What it leads to as it is; <see langword="null"/> where no link is on the way to that.</param>
    /// <param name="Framed">What each of <see cref="Sought.Framed"/> leads to, where one is.</param>
    private sealed record Linked(string? Itself, IReadOnlyList<string> Framed)
    {
        /// <summary>What most names lead to from most directories.</summary>
        public static Linked Nothing { get; } = new(null, []);
    }

    /// <summary>What a command says.</summary>
    /// <param name="Words">Its words, with those of each response file they name, and of each command that is one of them.</param>
    /// <param name="From">The directories its relative words can be from, whole: the one it runs in, and each it goes to itself.</param>
    private sealed record Told(IReadOnlyCollection<string> Words, IReadOnlyCollection<string> From)
    {
        /// <summary>Whether it names each directory that was asked of.</summary>
        public Dictionary<string, bool> Directories { get; } = new(StringComparer.Ordinal);

        /// <summary>Whether a word of it ends with each file name that was asked of.</summary>
        public Dictionary<string, bool> Files { get; } = new(StringComparer.Ordinal);

        /// <summary>The directories that are looked in for it, as they really are; <see langword="null"/> until they are asked of.</summary>
        public HashSet<int>? Real { get; set; }
    }

    /// <summary>What each of <paramref name="compiles"/> that is in doubt made, with the first file it is in doubt for.</summary>
    /// <param name="compiles">The compiles.</param>
    /// <param name="came">The files that came since, whole.</param>
    /// <param name="gone">Those that are gone since, likewise.</param>
    /// <param name="cancellationToken">Stops the search.</param>
    public IReadOnlyList<(string Output, string File)> InDoubt(
        IReadOnlyList<CompileRead> compiles,
        IReadOnlyCollection<string> came,
        IReadOnlyCollection<string> gone,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(compiles);
        ArgumentNullException.ThrowIfNull(came);
        ArgumentNullException.ThrowIfNull(gone);

        if (compiles.Count == 0 || came.Count + gone.Count == 0)
        {
            return [];
        }

        var changed = came.Select(path => new Changed(path, _real.PlaceOf(path), Came: true))
            .Concat(gone.Select(path => new Changed(path, _real.PlaceOf(path), Came: false)))
            .OrderBy(one => one.Path, StringComparer.Ordinal)
            .ToLookup(one => Path.GetFileName(one.Path), paths);

        ReadTexts(compiles, [.. changed.Select(name => name.Key)], cancellationToken);

        var systemsOwn = OfTheSystems(compiles, [.. changed.SelectMany(name => name).Where(one => one.Came)]);
        var includes = new Dictionary<string, bool>(StringComparer.Ordinal);
        var found = new List<(string Output, string File)>();

        foreach (var compile in compiles)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var reading = new Reading(compile, paths, NumberOf);
            var first = compile.Read is null || (compile.Scanned && compile.Texts.Any(IncludesOtherwise))
                ? changed.First().First().Path
                : FirstNamed(reading, changed)
                    ?? FirstSpelled(reading, compile.Read, changed)
                    ?? systemsOwn.Where(one => compile.AsCl && LooksIn(reading, one.From) && !WasRead(reading, one.File)).Select(one => one.File.Path).FirstOrDefault();

            if (first is not null)
            {
                found.Add((compile.Output, first));
            }
        }

        return found;

        bool IncludesOtherwise(string file)
        {
            if (!includes.TryGetValue(file, out var otherwise))
            {
                var text = textOf(file);

                includes[file] = otherwise = ByMacro.IsMatch(text) || OfItsOwn.IsMatch(text);
            }

            return otherwise;
        }
    }

    /// <summary>The first of <paramref name="changed"/> that a name in what a compile read may lead it to, or to which one did.</summary>
    private string? FirstNamed(Reading reading, ILookup<string, Changed> changed)
    {
        foreach (var text in reading.Compile.Texts)
        {
            foreach (var mention in _mentions.GetValueOrDefault(text) ?? [])
            {
                foreach (var one in changed[LastOf(mention.Name)])
                {
                    if ((one.Came || mention.Asks) && Leads(reading, text, mention, one) && !WasRead(reading, one))
                    {
                        return one.Path;
                    }
                }
            }
        }

        return null;
    }

    /// <summary>
    /// The first of <paramref name="changed"/> that came and that a compile may find by a name no text holds, as it found a
    /// file in <paramref name="read"/>: not the one it was made from, which its command names.
    /// </summary>
    private string? FirstSpelled(Reading reading, IReadOnlyList<string> read, ILookup<string, Changed> changed)
    {
        var compile = reading.Compile;
        var alike = read
            .Where(file => changed.Contains(Path.GetFileName(file)) && (compile.Source is null || !paths.Equals(file, compile.Source)))
            .SelectMany(file => changed[Path.GetFileName(file)].Where(one => one.Came).Select(one => (File: file, One: one)))
            .ToList();

        if (alike.Count == 0)
        {
            return null;
        }

        var byMacro = compile.Texts.Any(_byMacro.Contains);

        return alike
            .Where(one => byMacro || compile.Command is null || EndsAWord(ToldBy(compile, compile.Command), Path.GetFileName(one.One.Path)))
            .Where(one => !WasRead(reading, one.One))
            .Where(one => Froms(one.One.Path, one.File).Concat(Froms(one.One.Place, _real.PlaceOf(one.File)))
                .Any(from => LooksIn(reading, from) || ReadIn(reading, from)))
            .Select(one => one.One.Path)
            .FirstOrDefault();
    }

    /// <summary>Whether <paramref name="mention"/> in <paramref name="text"/> may lead a compile to <paramref name="one"/>.</summary>
    private bool Leads(Reading reading, string text, Mention mention, Changed one)
    {
        var compile = reading.Compile;
        var holder = Path.GetDirectoryName(text) ?? string.Empty;

        if (Path.IsPathRooted(mention.Name))
        {
            return !IsElsewhere(mention.Name, one.Path) && SpeltPath.Whole(mention.Name, compile.Directory) is { } whole && IsAt(whole, one);
        }

        if (mention.Quoted && SpeltPath.Whole(mention.Name, holder) is { } beside)
        {
            if (IsAt(beside, one))
            {
                return true;
            }

            // A resource compiler looks elsewhere first, and another compiler says what it read.
            if (mention.BesideFirst
                && !string.Equals(Path.GetExtension(compile.Source), ".rc", StringComparison.OrdinalIgnoreCase)
                && fileSystem.FileExists(beside))
            {
                return false;
            }
        }

        // What it can be told to look in is any directory, and what a name leads to from one, by a link, any file.
        if (compile.Command is null)
        {
            return true;
        }

        var name = SoughtBy(mention.Name);

        // From a directory that it is below by the name, and, where that leads up first, from any: one that is gone with
        // what it held is told by its name alone. So is what a framework holds, from a directory that can hold that.
        if (Above(one, name.Down).Any(from => name.Down != name.Name || LooksIn(reading, from) || (mention.Quoted && ReadIn(reading, from)))
            || name.Framed.Any(framed => Above(one, framed).Any(from => LooksIn(reading, from) || FrameworksAbove(holder).Contains(NumberOf(from)))))
        {
            return true;
        }

        // And wherever the name goes on to from each one, by a link.
        return DirectoriesOf(ToldBy(compile, compile.Command)).Any(from => LinkedFrom(from, name) is var linked && (Is(linked.Itself) || linked.Framed.Any(Is)))
            || (mention.Quoted && reading.Directories.Any(from => Is(LinkedFrom(from, name).Itself)))
            || FrameworksAbove(holder).Any(from => LinkedFrom(from, name).Framed.Any(Is));

        bool Is(string? path) => path is not null && IsAt(path, one);
    }

    /// <summary>
    /// Whether <paramref name="path"/>, as it is spelt, names a machine that <paramref name="of"/> is not on. Nothing is
    /// asked of that one, nor is the path made whole, which can ask too: what ends a word, or is in quotes, can start as
    /// such a name does and be none.
    /// </summary>
    private bool IsElsewhere(string path, string of)
        => SpeltPath.Machine(path, windows) is { } machine && !string.Equals(machine, SpeltPath.Machine(of, windows), StringComparison.OrdinalIgnoreCase);

    /// <summary>How <paramref name="name"/>, as a text holds it, is looked for from directories.</summary>
    private Sought SoughtBy(string name)
    {
        var normal = NinjaManifest.Normalize(name);

        if (!_sought.TryGetValue(normal, out var sought))
        {
            var down = normal;

            while (down.StartsWith("../", StringComparison.Ordinal))
            {
                down = down[3..];
            }

            string[] framed = normal.IndexOf('/') is > 0 and var cut
                ? [.. Headers.Select(headers => normal[..cut] + Framework + "/" + headers + normal[cut..])]
                : [];

            _sought[normal] = sought = new Sought(normal, down, framed, _sought.Count);
        }

        return sought;
    }

    /// <summary>
    /// Each directory from which <paramref name="name"/>, which leads down alone, leads to <paramref name="one"/>: as that
    /// is spelt, and as it really is.
    /// </summary>
    private IEnumerable<string> Above(Changed one, string name) => new[] { From(one.Path, name), From(one.Place, name) }.OfType<string>();

    /// <summary>
    /// Where the frameworks that <paramref name="directory"/> is in hold others: as it is spelt, through a link or not, and
    /// as it really is, as what says which texts in it were read can say either.
    /// </summary>
    private IReadOnlySet<int> FrameworksAbove(string directory)
    {
        if (!_frameworks.TryGetValue(directory, out var frameworks))
        {
            var held = new HashSet<int>();

            foreach (var path in new[] { directory, _real.Of(directory) })
            {
                for (var above = path; above is not null; above = Path.GetDirectoryName(above))
                {
                    if (above.EndsWith(Framework, StringComparison.OrdinalIgnoreCase))
                    {
                        held.Add(NumberOf(Path.Combine(above, "Frameworks")));
                    }
                }
            }

            _frameworks[directory] = frameworks = held;
        }

        return frameworks;
    }

    /// <summary>Each directory that what a command says, and what every compile is told, names, as it really is.</summary>
    private HashSet<int> DirectoriesOf(Told told)
        => told.Real ??= [.. told.From.SelectMany(from => told.Words.Concat(everywhere).SelectMany(word => DirectoriesIn(word, from)).Append(NumberOf(from)))];

    /// <summary>
    /// Each directory that <paramref name="word"/> names, as it really is: whole or from <paramref name="from"/>, by itself
    /// or after an option spelled in any way. Not one on a machine that <paramref name="from"/> is not on, which would be
    /// asked for it: any word can end as such a name does.
    /// </summary>
    private IReadOnlyList<int> DirectoriesIn(string word, string from)
    {
        if (_named.TryGetValue((word, from), out var known))
        {
            return known;
        }

        var named = new List<int>();

        for (var start = 0; start < word.Length; start++)
        {
            // What its first name is of is there, or none of it is.
            if (Begins(word.AsSpan(start), from)
                && SpeltPath.Whole(word[start..], from) is { } whole
                && fileSystem.DirectoryExists(whole))
            {
                named.Add(NumberOf(whole));
            }
        }

        return _named[(word, from)] = named;
    }

    /// <summary>
    /// Whether <paramref name="path"/> can be there, from <paramref name="from"/>: its first name is, or it is a root alone,
    /// and one that says which - never from a root its text cannot place (<see cref="PlatformPaths.Root"/>).
    /// </summary>
    private bool Begins(ReadOnlySpan<char> path, string from)
    {
        var spelt = path.ToString();

        if (PlatformPaths.Root(spelt) is not { } root)
        {
            return false;
        }

        // A root of one character is that of where it is said from.
        if (root.Length > 1 && IsElsewhere(spelt, from))
        {
            return false;
        }

        var rest = path[root.Length..].TrimStart("/\\");
        var end = rest.IndexOfAny('/', '\\');
        var first = (end < 0 ? rest : rest[..end]).ToString();

        if (first.Length == 0)
        {
            return Path.IsPathFullyQualified(path);
        }

        // What ends in a dot can be any, as can a short name of Windows's, which no listing holds.
        return first[^1] == '.'
            || first.Contains('~', StringComparison.Ordinal)
            || ((root.Length > 0 ? SpeltPath.Whole(root, from) : from) is { } holder && NamesIn(holder).Contains(first));
    }

    /// <summary>What <paramref name="name"/> leads to through a link, from the directory whose number is <paramref name="from"/>.</summary>
    private Linked LinkedFrom(int from, Sought name)
    {
        if (!_linked.TryGetValue((from, name.Number), out var linked))
        {
            var itself = Through(name.Name);
            var framed = name.Framed.Select(Through).OfType<string>().ToList();

            _linked[(from, name.Number)] = linked = itself is null && framed.Count == 0 ? Linked.Nothing : new Linked(itself, framed);
        }

        return linked;

        string? Through(string spelt)
            => SpeltPath.Whole(spelt, _directories[from]) is { } path && !paths.Equals(_real.Of(path), path) ? path : null;
    }

    /// <summary>Whether what is at <paramref name="path"/>, or what that leads to, is <paramref name="one"/>.</summary>
    private bool IsAt(string path, Changed one)
        => paths.Equals(path, one.Path) || paths.Equals(_real.PlaceOf(path), one.Place) || paths.Equals(_real.Of(path), one.Place);

    /// <summary>The number of the directory that <paramref name="directory"/> really is.</summary>
    private int NumberOf(string directory)
    {
        var real = _real.Of(directory);

        if (!_numbers.TryGetValue(real, out var number))
        {
            _numbers[real] = number = _directories.Count;
            _directories.Add(real);
        }

        return number;
    }

    /// <summary>The names of what <paramref name="directory"/> holds: none, where it is not there or cannot be read, as no compile can read it then.</summary>
    private HashSet<string> NamesIn(string directory)
    {
        if (!_names.TryGetValue(directory, out var names))
        {
            try
            {
                // Listed with no look at it before: the way to it was looked at once (RealPaths), and one that is not there lists none.
                names = fileSystem.EnumerateFiles(directory, recursive: false)
                    .Concat(fileSystem.EnumerateDirectories(directory))
                    .Select(path => Path.GetFileName(path))
                    .ToHashSet(paths);
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                names = [];
            }

            _names[directory] = names;
        }

        return names;
    }

    /// <summary>Whether a compile read <paramref name="one"/>: it was there then, or it is made again for it.</summary>
    private bool WasRead(Reading reading, Changed one) => reading.Named(Path.GetFileName(one.Path)).Any(file => IsAt(file, one));

    /// <summary>Whether a compile read a file that <paramref name="directory"/> itself holds.</summary>
    private bool ReadIn(Reading reading, string directory) => reading.Directories.Contains(NumberOf(directory));

    /// <summary>Whether a compile looks in <paramref name="directory"/>: it runs there, or something names it.</summary>
    private bool LooksIn(Reading reading, string directory)
    {
        if (reading.Compile.Command is not { } command)
        {
            return true;
        }

        var told = ToldBy(reading.Compile, command);

        if (!told.Directories.TryGetValue(directory, out var looks))
        {
            told.Directories[directory] = looks = told.From.Contains(directory)
                || told.From.Any(from => EachLooksIn(directory, from) || told.Words.Any(word => Names(word, directory, from)))
                || DirectoriesOf(told).Contains(NumberOf(directory));
        }

        return looks;
    }

    /// <summary>Whether what every compile is told names <paramref name="directory"/>, for one that runs in <paramref name="from"/>.</summary>
    private bool EachLooksIn(string directory, string from)
    {
        if (!_everywhere.TryGetValue((directory, from), out var looks))
        {
            _everywhere[(directory, from)] = looks = everywhere.Any(word => Names(word, directory, from));
        }

        return looks;
    }

    /// <summary>Whether a word of what <paramref name="told"/> says ends with <paramref name="name"/>.</summary>
    private bool EndsAWord(Told told, string name)
    {
        if (!told.Files.TryGetValue(name, out var ends))
        {
            told.Files[name] = ends = told.Words.Any(word => word.EndsWith(name, _comparison));
        }

        return ends;
    }

    /// <summary>
    /// Whether <paramref name="word"/> names <paramref name="directory"/>, whole or from <paramref name="from"/>, by itself
    /// or after an option spelled in any way: <c>-Iinc</c>, <c>/external:Iinc</c>, <c>--include-directory=inc</c>. Not by a
    /// short name of Windows's, which is made long only where it is there: <see cref="DirectoriesOf"/> holds it then.
    /// </summary>
    private bool Names(string word, string directory, string from)
    {
        var path = word.TrimEnd('/', '\\');

        // What ends in a dot can be any.
        if (path.Length == 0 || (path[^1] != '.' && !path.EndsWith(Path.GetFileName(directory), _comparison)))
        {
            return false;
        }

        for (var start = 0; start < path.Length; start++)
        {
            var spelt = path[start..];

            if (!IsElsewhere(spelt, directory) && SpeltPath.Whole(spelt, from) is { } whole && paths.Equals(whole, directory))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// What <paramref name="command"/> of <paramref name="compile"/> says, split into words both as a shell and as cl splits
    /// it, as are each response file that one of them names, and each that is a command itself, for a shell to run.
    /// </summary>
    private Told ToldBy(CompileRead compile, string command)
    {
        if (_told.TryGetValue(command, out var known))
        {
            return known;
        }

        var words = new HashSet<string>(StringComparer.Ordinal);
        var from = new HashSet<string>(paths) { compile.Directory };
        var read = new HashSet<string>(paths);
        var waiting = new Stack<string>([command]);

        while (waiting.TryPop(out var text))
        {
            foreach (var split in new[] { NinjaRebuildGraph.CommandLineArguments(text), ShellWords(text) })
            {
                var at = compile.Directory;
                var goes = false;

                foreach (var word in split)
                {
                    if (goes && !word.Equals("/d", StringComparison.OrdinalIgnoreCase))
                    {
                        at = SpeltPath.Whole(word, at) ?? at;
                        from.Add(at);
                        goes = false;
                    }

                    goes |= Goes.Contains(word);

                    if (!words.Add(word))
                    {
                        continue;
                    }

                    if (word.StartsWith('@'))
                    {
                        foreach (var file in new[] { SpeltPath.Whole(word[1..], at), SpeltPath.Whole(word[1..], compile.Directory) }.OfType<string>().Where(read.Add))
                        {
                            waiting.Push(textOf(file));
                        }
                    }
                    else if (word.Any(char.IsWhiteSpace))
                    {
                        waiting.Push(word);
                    }
                }
            }
        }

        // As a compiler hands options on: -Wp,-I,inc.
        words.UnionWith([.. words.Where(word => word.Contains(',', StringComparison.Ordinal)).SelectMany(word => word.Split(','))]);

        return _told[command] = new Told(words, from);
    }

    /// <summary><paramref name="text"/> split into words as a POSIX shell splits it, where it expands nothing.</summary>
    internal static IEnumerable<string> ShellWords(string text)
    {
        var word = new StringBuilder();
        var started = false;
        var quote = '\0';

        for (var index = 0; index < text.Length; index++)
        {
            var character = text[index];

            if (quote == '\0' && char.IsWhiteSpace(character))
            {
                if (started)
                {
                    yield return word.ToString();
                    word.Clear();
                    started = false;
                }

                continue;
            }

            started = true;

            if (character == quote)
            {
                quote = '\0';
            }
            else if (quote == '\0' && (character is '\'' or '"'))
            {
                quote = character;
            }
            else if (character == '\\' && quote != '\'' && index + 1 < text.Length && (quote == '\0' || text[index + 1] is '"' or '\\' or '$' or '`'))
            {
                word.Append(text[++index]);
            }
            else
            {
                word.Append(character);
            }
        }

        if (started)
        {
            yield return word.ToString();
        }
    }

    /// <summary>
    /// Each of <paramref name="came"/> that one of <paramref name="compiles"/> can find before one of the system's own
    /// headers, with the directory it would be found from: what cl prints names none of those, so nothing says which of them
    /// a compile read.
    /// </summary>
    private List<(Changed File, string From)> OfTheSystems(IReadOnlyList<CompileRead> compiles, IReadOnlyList<Changed> came)
    {
        // Among them those a command names that ninja takes for the system's.
        var headers = compiles.Any(compile => compile.AsCl)
            ? systems
                .Concat(compiles
                    .Where(compile => compile is { AsCl: true, Command: not null })
                    .DistinctBy(compile => compile.Command, ReferenceEqualityComparer.Instance)
                    .Where(compile => NinjaRebuildGraph.TakenForTheSystems(compile.Command!))
                    .SelectMany(compile => ToldBy(compile, compile.Command!).Words)
                    .Where(NinjaRebuildGraph.TakenForTheSystems)
                    .Distinct(StringComparer.Ordinal)
                    .Select(word => word[Math.Max(0, word.IndexOf(":\\", StringComparison.Ordinal) - 1)..])
                    .Where(fileSystem.DirectoryExists))
                .Distinct(paths)
                .Select(directory => (Directory: directory, Names: NamesIn(directory)))
                .ToList()
            : [];

        return headers.Count == 0 ? [] : [.. came.OrderBy(one => one.Path, StringComparer.Ordinal).SelectMany(Found)];

        IEnumerable<(Changed File, string From)> Found(Changed file)
        {
            for (var from = Path.GetDirectoryName(file.Path); from is not null; from = Path.GetDirectoryName(from))
            {
                var name = SpeltPath.Relative(from, file.Path, StringComparison.Ordinal);
                var first = name.Split(Path.DirectorySeparatorChar)[0];

                if (headers.Any(one => one.Names.Contains(first) && fileSystem.FileExists(Path.Combine(one.Directory, name))))
                {
                    yield return (file, from);
                }
            }
        }
    }

    /// <summary>Each directory from which one name leads to <paramref name="path"/>, as from another it leads to <paramref name="like"/>, which has its file name.</summary>
    private IEnumerable<string> Froms(string path, string like)
    {
        while (Path.GetDirectoryName(path) is { } from && Path.GetDirectoryName(like) is { } other)
        {
            yield return from;

            if (!paths.Equals(Path.GetFileName(from), Path.GetFileName(other)))
            {
                yield break;
            }

            (path, like) = (from, other);
        }
    }

    /// <summary>The directory from which <paramref name="name"/>, which leads down alone, leads to <paramref name="path"/>; <see langword="null"/> where it does from none.</summary>
    private string? From(string path, string name)
    {
        var from = Path.GetDirectoryName(path);

        foreach (var part in name.Split('/')[..^1].Reverse())
        {
            if (from is null || !paths.Equals(Path.GetFileName(from), part))
            {
                return null;
            }

            from = Path.GetDirectoryName(from);
        }

        return from is not null && paths.Equals(Path.GetFileName(path), LastOf(name)) ? from : null;
    }

    /// <summary>
    /// Reads what <paramref name="compiles"/> read for what it names by one of <paramref name="names"/>, and, where one of
    /// those files has such a name itself, for whether it includes by a macro.
    /// </summary>
    private void ReadTexts(IReadOnlyList<CompileRead> compiles, string[] names, CancellationToken cancellationToken)
    {
        var any = SearchValues.Create(names, _comparison);
        var called = names.ToHashSet(paths);
        var texts = compiles.SelectMany(compile => compile.Texts).ToHashSet(StringComparer.Ordinal);
        var alike = texts.Any(file => called.Contains(Path.GetFileName(file)));

        foreach (var file in texts)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var text = textOf(file);

            if (alike && ByMacro.IsMatch(text))
            {
                _byMacro.Add(file);
            }

            if (!text.AsSpan().ContainsAny(any))
            {
                continue;
            }

            var mentions = new (Regex Kind, bool Quoted)[] { (InQuotes, true), (InAngles, false), (InApostrophes, true) }
                .SelectMany(kind => kind.Kind.Matches(text)
                    .Select(match => (Name: match.Groups["name"].Value.Trim(), How: match.Groups["how"].Value, kind.Quoted)))
                .Where(one => called.Contains(LastOf(one.Name)))
                .Select(one => new Mention(
                    one.Name,
                    one.Quoted,
                    BesideFirst: one.How.Length > 0 && !one.How.Contains("_next", StringComparison.Ordinal),
                    Asks: one.How.StartsWith("__has_", StringComparison.Ordinal)))
                .Distinct()
                .ToList();

            if (mentions.Count > 0)
            {
                _mentions[file] = mentions;
            }
        }
    }

    /// <summary>The last part of <paramref name="name"/>, whichever separators it has.</summary>
    private static string LastOf(string name) => name[(name.LastIndexOfAny(['/', '\\']) + 1)..];

    /// <summary>
    /// What <paramref name="value"/>, a list of directories, or the words of a command, says: each of either, as it can be
    /// both.
    /// </summary>
    /// <param name="value">What something that a build is given says.</param>
    internal static IEnumerable<string> WordsIn(string value)
        => value.Split([Path.PathSeparator, ';', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Concat(NinjaRebuildGraph.CommandLineArguments(value))
            .Concat(ShellWords(value));

    /// <summary>What makes a path whole from <paramref name="directory"/>, each once, as many compiles read the same file.</summary>
    /// <param name="directory">The directory, whole.</param>
    internal static Func<string, string?> WholeFrom(string directory)
    {
        var known = new Dictionary<string, string?>(StringComparer.Ordinal);

        return path => known.TryGetValue(path, out var whole) ? whole : known[path] = SpeltPath.Whole(path, directory);
    }
}
