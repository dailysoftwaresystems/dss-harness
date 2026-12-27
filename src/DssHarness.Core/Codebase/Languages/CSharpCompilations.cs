using DssHarness.Core.FileSystem;
using DssHarness.Core.Output;
using DssHarness.Core.Walks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Emit;
using Microsoft.CodeAnalysis.Text;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// The compilation of each target framework of each C# project, as its build compiles it: the command line its build tool
/// gives (<see cref="CSharpProjects.AskAsync"/>) read by the compiler's own parser - its sources, its options, its
/// references - with the sources its generators wrote (<see cref="CSharpProjects.GenerateAsync"/>) read as files, and each
/// reference to another project's output made the compilation of the very build of it that writes that file, compiled first:
/// never another framework's, and never what the file holds - a repository project's output is no code outside, however
/// old. Nothing of the repository runs, and nothing is emitted but a build's metadata, which the generators of a project
/// that references it are given (<see cref="CSharpCompiling.Metadata"/>): a compilation is what the compiler binds its code
/// by (<c>GetSemanticModel</c>).
/// An assembly is read once while its id holds (<see cref="CSharpAssemblyIds"/>); each build's command line is read once
/// (<see cref="CommandLines"/>), what it compiles said once from it (<see cref="Plan"/>), and a project whose command line
/// cannot be read, or a source of which is not there, is said with why there.
/// </summary>
/// <param name="fileSystem">Reads the sources, what the generators wrote and the referenced assemblies.</param>
/// <param name="paths">How the tree's file system compares paths, asked of it once a bind (<see cref="PathCase.In"/>).</param>
/// <param name="root">The tree's root, from which each reason a reference is left out with names the paths it writes (<see cref="Said"/>).</param>
/// <param name="place">Where the resolver keeps what it made of the tree, each path below which such a reason names by its name alone.</param>
/// <param name="binding">
/// The compiler its compilations are made with (<see cref="CSharpBinding"/>): an SDK's, where it runs in that SDK's load context
/// - a project whose build runs another is compiled by that one's share of the bind (<see cref="Others"/>) -; the one the tool
/// ships with where none is given.
/// </param>
public sealed class CSharpCompilations(IFileSystem fileSystem, StringComparer paths, string root, string place, CSharpBinding? binding = null)
{
    /// <summary>The tree's root (<see cref="Said"/>).</summary>
    internal string Root { get; } = root ?? throw new ArgumentNullException(nameof(root));

    /// <summary>Where the resolver keeps what it made of the tree (<see cref="Said"/>).</summary>
    internal string Place { get; } = place ?? throw new ArgumentNullException(nameof(place));

    /// <summary>The compiler its compilations are made with.</summary>
    private readonly CSharpBinding _binding = binding ?? CSharpBinding.Shipped;

    /// <summary>
    /// What its compilations are made and its command lines parsed with: the compiler loaded beside this code, of the SDK whose
    /// load context it runs in - else the one the tool ships with -, as a resolver's index names it and each bound file's key holds.
    /// </summary>
    public CSharpBoundWith BoundWith => _binding.BoundWith;

    /// <summary>
    /// How paths compare where the tree is, as its file system answers for itself (<see cref="PathCase.In"/>), asked once a
    /// bind: C#'s reading's one rule of it, which every table of a project's files, outputs and analyzers keys by.
    /// </summary>
    public StringComparer Paths { get; } = paths ?? throw new ArgumentNullException(nameof(paths));

    /// <summary>
    /// <paramref name="why"/>, a reason a reference of a build is left out with, as every tree says it: each path below the
    /// place the resolver keeps of the tree by its name alone, each below the tree's root from it (<see cref="PathsInText.FromRoot"/>).
    /// The one saying of such a reason, made where it is made (<see cref="CSharpUnreferenced.Of"/>): the doubts a bind says
    /// of it, what a project's generators ran without (<see cref="CSharpLeftOut"/>) and the key that holds that read the one
    /// text, so a worktree whose project reads what the main checkout's reads has the base's key, and what a view serves of the
    /// base names no place of the main checkout. A step each character.
    /// </summary>
    /// <param name="why">The reason, as it was made.</param>
    internal string Said(string why) => PathsInText.FromRoot(AsGiven?.Invoke(why) ?? why, Root, Place, Paths);

    /// <summary>What writes a text's paths of the tree, and of the place the resolver keeps of it, as each is given here (<see cref="CodeGraphTreeRoot.Spelling"/>): a tool names them by where their links lead too. Null where that is the same.</summary>
    internal Func<string, string>? AsGiven => _asGiven.Value;

    private readonly Lazy<Func<string, string>?> _asGiven = new(() => CodeGraphTreeRoot.Spelling(fileSystem, root, place));

    /// <summary>
    /// The other compilers' shares of each bind its projects are compiled in (<see cref="ICompilerBinds"/>), which compile each
    /// project whose build runs another compiler than its own; null where it is given none: such a project is not compiled.
    /// </summary>
    internal ICompilerBinds? Others { get; init; }

    /// <summary>
    /// Each assembly read, by its path and the id of what was read (<see cref="CSharpAssemblyIds"/>): read once while its id holds,
    /// kept by these compilations alone - a bind's, a sync's - and gone with them, never a store of the process's that keeps
    /// every assembly any sync ever read.
    /// </summary>
    private readonly Dictionary<(string Path, string Id), PortableExecutableReference> _assemblies = [];

    /// <summary>The version of some of the tree's sources these compilations are made of in place of the tree's (<see cref="CompilerVersion"/>); null where they are the tree's.</summary>
    internal CompilerVersion? Version { get; init; }

    /// <summary>The sources of the tree's these compilations read, held to what the tree lists: one for every share of a bind.</summary>
    internal SourceReads Reads { get; init; } = new(fileSystem, paths);

    /// <summary>Each project reading's command lines as the compiler's parser read them, by the reading: read once however often asked.</summary>
    private readonly Dictionary<CSharpProjectRead, IReadOnlyList<CSharpCommandLineArguments>> _commandLines = new(ReferenceEqualityComparer.Instance);

    /// <summary>Why each build of each project reading does not read, by the reading: asked once however often it is.</summary>
    private readonly Dictionary<CSharpProjectRead, IReadOnlyList<string?>> _unread = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// The command line of each build of <paramref name="read"/>, in the order of its builds, as the compiler's own parser reads
    /// it from the project's folder: parsed once for the reading, so its plan, its compilation and whatever else reads what it
    /// compiles - its sources, its analyzers, its additional files - read the one parse.
    /// </summary>
    /// <param name="read">What the build tool said of a project.</param>
    public IReadOnlyList<CSharpCommandLineArguments> CommandLines(CSharpProjectRead read)
    {
        ArgumentNullException.ThrowIfNull(read);

        if (!_commandLines.TryGetValue(read, out var parsed))
        {
            var directory = Path.GetDirectoryName(read.Project)!;
            var elsewhere = ElsewhereOf(read) is not null;
            _commandLines[read] = parsed = [.. read.Builds.Select(build => Parsed(build.Arguments, directory, elsewhere))];
        }

        return parsed;
    }

    /// <summary>
    /// A command line as this compiler's parser reads it from <paramref name="directory"/>: whole; where its build runs another
    /// compiler (<paramref name="elsewhere"/>) and this one refuses it, without each argument this one refuses by itself - a
    /// language version or an option it does not know, which that compiler reads (<see cref="CSharpShare"/>) - so what the
    /// line names is told all the same. Whether the line reads is that compiler's to say (<see cref="Unread(CSharpProjectRead, int)"/>).
    /// </summary>
    private static CSharpCommandLineArguments Parsed(IReadOnlyList<string> arguments, string directory, bool elsewhere)
    {
        var parsed = Parse(arguments, directory);
        return elsewhere && Refusal(parsed) is not null ? Parse(arguments.Where(argument => Refusal(Parse(["one.cs", argument], directory)) is null), directory) : parsed;
    }

    /// <summary>The command line <paramref name="arguments"/> as the compiler loaded beside this code reads it from <paramref name="directory"/>: the one parse of one.</summary>
    /// <param name="arguments">A build's command line.</param>
    /// <param name="directory">The folder of its project, which its paths are read from.</param>
    internal static CSharpCommandLineArguments Parse(IEnumerable<string> arguments, string directory)
    {
        Work.Step();
        return CSharpCommandLineParser.Default.Parse(arguments, directory, sdkDirectory: null);
    }

    /// <summary>
    /// What each build of each of <paramref name="projects"/> compiles, said from its command line alone - its sources and what
    /// its generators wrote, by their full paths, each as it is there - and whether it compiles, else why not: no source's
    /// text read and nothing compiled, so what a project's key is made of is known before any of it is (<see cref="Compile"/>).
    /// Of a project whose build runs another compiler, whether it compiles is asked of that one, and whether that one compiles
    /// anything (<see cref="Unread(CSharpProjectRead, int)"/>), so this plan alone says which builds of the bind compile,
    /// whichever compiler compiles them.
    /// </summary>
    /// <param name="projects">Each project, with what the generators of each of its builds wrote, in the order of its builds.</param>
    public IReadOnlyList<CSharpPlanned> Plan(IReadOnlyList<CSharpProjectSources> projects)
    {
        ArgumentNullException.ThrowIfNull(projects);

        var planned = new List<CSharpPlanned>();

        foreach (var project in projects)
        {
            Work.Step();

            var elsewhere = ElsewhereOf(project.Read);

            if (project.Read.Why is { } why)
            {
                planned.Add(new CSharpPlanned(project.Read.Project, string.Empty, [], [], why, Compiles: false) { Elsewhere = elsewhere });
                continue;
            }

            var commandLines = CommandLines(project.Read);

            for (var at = 0; at < project.Read.Builds.Count; at++)
            {
                planned.Add(Planned(project.Read, at, commandLines[at], at < project.Generated.Count ? project.Generated[at] : null) with { Elsewhere = elsewhere, At = at });
            }
        }

        // Each reason as every tree says it, once, whoever reads it from here: a file's mark, another project's reference, a key.
        return [.. planned.Select(plan => plan.Why is { } said ? plan with { Why = Said(said) } : plan)];
    }

    /// <summary>
    /// The folder of the compiler the build of <paramref name="read"/> runs, where it is another than the SDK's these
    /// compilations are made with (<see cref="CSharpCompilers"/>) - a global.json nearer the project than the tree's root chose
    /// another SDK, or the SDK the tree's build runs changed since it was asked: what it compiles is bound by its own build's
    /// compiler alone (<see cref="Others"/>), never another's. Null where it runs that compiler, where its build names none,
    /// and where these compilations are made with the compiler the tool ships with.
    /// </summary>
    /// <param name="read">What the build tool said of a project.</param>
    internal string? ElsewhereOf(CSharpProjectRead read)
    {
        ArgumentNullException.ThrowIfNull(read);
        return _binding.Folder is not null && read.Compiler is { } own && Path.GetDirectoryName(own) is { } folder && !Runs(folder) ? Path.GetFullPath(folder) : null;
    }

    /// <summary>The folder of the compiler these compilations are made with, where it is an SDK's; null where it is the one the tool ships with.</summary>
    internal string? Folder => _binding.Folder;

    /// <summary>Whether the compiler these compilations are made with is an SDK's at <paramref name="folder"/>.</summary>
    /// <param name="folder">The folder of a compiler, by its full path.</param>
    internal bool Runs(string folder) => _binding.Folder is { } compiler && Paths.Equals(Path.GetFullPath(folder), Path.GetFullPath(compiler));

    /// <summary>Why a project whose build runs the compiler at <paramref name="folder"/>, another than these compilations', is not compiled; null where that compiler compiles it.</summary>
    private string? Unfit(string folder)
        => Others is { } others
            ? others.Unfit(folder)
            : $"its build runs the compiler at '{folder}', and its tree is bound by SDK '{BoundWith.Sdk}''s at '{_binding.Folder}'";

    /// <summary>
    /// What the project <paramref name="read"/> is bound with, as its key names it: these compilations' compiler, or the one its
    /// build runs where that is another that compiles it.
    /// </summary>
    /// <param name="read">What the build tool said of the project.</param>
    internal CSharpBoundWith BoundWithOf(CSharpProjectRead read)
        => ElsewhereOf(read) is { } folder && Others is CSharpShares shares && shares.At(folder) is { Compiler: { } compiler } part ? new CSharpBoundWith(part.Sdk, compiler) : BoundWith;

    /// <summary>What the build at <paramref name="at"/> of <paramref name="read"/> compiles, from its command line alone, and whether it does (<see cref="Plan"/>).</summary>
    private CSharpPlanned Planned(CSharpProjectRead read, int at, CSharpCommandLineArguments parsed, CSharpGenerated? generated)
    {
        var (project, build) = (read.Project, read.Builds[at]);

        var unfit = build.Why is null && ElsewhereOf(read) is { } folder ? Unfit(folder) : null;

        if (Unread(read, at) is { } unread)
        {
            return new CSharpPlanned(project, build.TargetFramework, [], [], unfit ?? unread, Compiles: false) { Build = build };
        }

        // What its line names - its assembly among them - is told though the compiler that compiles it does not load.
        if (unfit is not null)
        {
            return new CSharpPlanned(project, build.TargetFramework, [], [], unfit, Compiles: false) { Build = build, CommandLine = parsed };
        }

        var sources = new List<string>();
        var named = new HashSet<string>(Paths);

        foreach (var source in parsed.SourceFiles)
        {
            Work.Step();

            // A file its line names twice, spelled two ways too, is compiled once, as its compiler does; and one it names through the
            // folder above - a source of another folder's - is known by where it leads, as a version and every table name it.
            var full = Path.GetFullPath(source.Path);

            if (!named.Add(full))
            {
                continue;
            }

            if (Version is { } version && version.Texts.TryGetValue(full, out var held))
            {
                // A source the version holds none of is none of what its build compiles there.
                if (held is not null)
                {
                    sources.Add(full);
                }

                continue;
            }

            if (!fileSystem.IsFile(full, out var unlooked))
            {
                return new CSharpPlanned(project, build.TargetFramework, [], [], NotThere(full, unlooked), Compiles: false) { Build = build, CommandLine = parsed };
            }

            sources.Add(full);
        }

        sources.AddRange(Work.Each(Version?.Added.GetValueOrDefault(project) ?? []));

        var made = new List<string>();

        foreach (var file in generated?.Files ?? [])
        {
            Work.Step();

            if (fileSystem.IsFileOrUnlooked(file))
            {
                made.Add(file);
            }
        }

        return new CSharpPlanned(project, build.TargetFramework, sources, made, generated?.Why, Compiles: true)
        {
            Build = build,
            CommandLine = parsed,
            Razor = generated?.Razor is { } files ? made.Where(files.ContainsKey).ToDictionary(file => file, file => files[file], StringComparer.Ordinal) : null,
        };
    }

    /// <summary>Why a build whose source at <paramref name="path"/> is not there, or could not be looked at (<paramref name="unlooked"/>), does not compile.</summary>
    private static string NotThere(string path, Exception? unlooked)
        => !LookedFiles.MayBeThere(unlooked) ? $"its source '{path}' is not there" : $"its source '{path}' could not be looked at: {unlooked.Message.TrimEnd('.')}";

    /// <summary>
    /// Why the command line of the build at <paramref name="at"/> of <paramref name="read"/> does not read: its build tool's
    /// own why, where it gave none; else what the compiler its build runs says of it - another's asked of that one
    /// (<see cref="ICompilerBinds.Unread"/>) -, else what this one's parser does (<see cref="Refusal"/>), which alone reads it
    /// where that one compiles nothing (<see cref="Unfit"/>): the line reads, so what it names is told the same while that compiler
    /// loads no longer as while it did, though no build of it compiles; null where it reads - the one rule of it, whichever compiler compiles the build, which says
    /// which builds a plan holds a command line of (<see cref="CSharpPlanned.CommandLine"/>) and so which tell the units their
    /// assemblies are named under (<see cref="CSharpUnits"/>). Asked once a build of the reading.
    /// </summary>
    /// <param name="read">What the build tool said of the project.</param>
    /// <param name="at">The build's place among the project's.</param>
    internal string? Unread(CSharpProjectRead read, int at)
    {
        ArgumentNullException.ThrowIfNull(read);

        if (!_unread.TryGetValue(read, out var unread))
        {
            var elsewhere = ElsewhereOf(read);
            var asked = elsewhere is not null && Unfit(elsewhere) is null ? Others : null;
            var directory = Path.GetDirectoryName(read.Project)!;
            _unread[read] = unread = [.. read.Builds.Zip(CommandLines(read), (build, line) => build.Why ?? asked?.Unread(elsewhere!, build.Arguments, directory) ?? Refusal(line))];
        }

        return unread[at];
    }

    /// <summary>
    /// The first error of <paramref name="diagnostics"/> as the code has them (<see cref="Errors"/>); null where none is one.
    /// </summary>
    internal static Diagnostic? FirstError(IEnumerable<Diagnostic> diagnostics) => Errors(diagnostics).FirstOrDefault();

    /// <summary>
    /// The errors of <paramref name="diagnostics"/> as the code has them, by where each begins, its id, then its message. The compiler binds
    /// declarations at once and gives its errors as they come, so the first it gives is another from run to run, and what is said of it would be too.
    /// Of an attribute it finds by neither name it gives two alike, and the one of the name as the code writes it comes first here: the other's goes on where that ends.
    /// </summary>
    internal static IEnumerable<Diagnostic> Errors(IEnumerable<Diagnostic> diagnostics)
        => diagnostics.Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
            .OrderBy(error => error.Location.SourceSpan.Start).ThenBy(error => error.Id, StringComparer.Ordinal)
            .ThenBy(error => error.GetMessage(System.Globalization.CultureInfo.InvariantCulture), StringComparer.Ordinal);

    /// <summary>Why a command line does not read, as the compiler's parser that read it says it: its first error; null where it found none.</summary>
    /// <param name="parsed">A command line, parsed (<see cref="Parse"/>).</param>
    internal static string? Refusal(CSharpCommandLineArguments parsed)
        => parsed.Errors.FirstOrDefault(error => error.Severity == DiagnosticSeverity.Error) is { } wrong
            ? $"its compiler command line does not read: {wrong.GetMessage(System.Globalization.CultureInfo.InvariantCulture)}"
            : null;

    /// <summary>
    /// The name of the assembly a build of <paramref name="project"/> whose command line is <paramref name="parsed"/> compiles:
    /// the one its compiler gives it (<see cref="CommandLineArguments.CompilationName"/>), else its project's file's name - the
    /// one owner of it, which its compilation is made with and every id of what it declares is named under, with its project
    /// where another project builds that name too (<see cref="CSharpUnits"/>).
    /// </summary>
    /// <param name="parsed">The build's command line, parsed.</param>
    /// <param name="project">The project's file, by its path.</param>
    internal static string AssemblyOf(CSharpCommandLineArguments parsed, string project)
    {
        ArgumentNullException.ThrowIfNull(parsed);
        return parsed.CompilationName ?? Path.GetFileNameWithoutExtension(project);
    }

    /// <summary>
    /// The options a build of <paramref name="parsed"/> is compiled with: its command line's, its strong name read as the
    /// compiler run from a command line reads it - by the key file it names, found at the folders it looks at
    /// (<see cref="KeyFilesOf"/>) -, which the options alone do not hold: without it a signed project gives no metadata.
    /// </summary>
    internal static CSharpCompilationOptions CompilationOptionsOf(CSharpCommandLineArguments parsed)
        => parsed.CompilationOptions.WithStrongNameProvider(new DesktopStrongNameProvider(parsed.KeyFileSearchPaths));

    /// <summary>
    /// Each path the compiler looks at for the key file a build of <paramref name="parsed"/> is signed with, in order, the
    /// first there the one it reads: the path its command line names where it is a whole one, else that path from each folder
    /// it looks at (<see cref="CommandLineArguments.KeyFileSearchPaths"/>); none where it names none.
    /// </summary>
    internal static IEnumerable<string> KeyFilesOf(CSharpCommandLineArguments parsed)
        => parsed.CompilationOptions.CryptoKeyFile is not { Length: > 0 } file ? []
            : Path.IsPathFullyQualified(file) ? [file]
            : parsed.KeyFileSearchPaths.Where(Path.IsPathFullyQualified).Select(folder => Path.GetFullPath(Path.Combine(folder, file)));

    /// <summary>
    /// The options a build of <paramref name="parsed"/> has its sources parsed with: its command line's, its documentation
    /// comments read as structure where its build writes no documentation file (<see cref="DocumentationMode.None"/>), as the
    /// reading of syntax alone reads them - so a bound file keeps each declaration's summary; what the compiler binds is the
    /// same either way. The compiler is told to follow no value for whether it may be null (<see cref="NullableAnalysis"/>):
    /// that says a build's warnings, never what a name is of, and it is much of the work of a bind. A compiler that does
    /// not know the switch follows them, and answers the same.
    /// </summary>
    internal static CSharpParseOptions OptionsOf(CSharpCommandLineArguments parsed)
        => (parsed.ParseOptions.DocumentationMode == DocumentationMode.None ? parsed.ParseOptions.WithDocumentationMode(DocumentationMode.Parse) : parsed.ParseOptions)
            .WithFeatures([.. parsed.ParseOptions.Features.Where(feature => !string.Equals(feature.Key, NullableAnalysis, StringComparison.OrdinalIgnoreCase)), new(NullableAnalysis, "never")]);

    /// <summary>The compiler's switch for whether it follows each value a body gives for whether it may be null.</summary>
    private const string NullableAnalysis = "run-nullable-analysis";

    /// <summary>
    /// The compilation of each build <paramref name="planned"/> holds of each project <paramref name="only"/> names - every one
    /// where it is null - and of each project those reference, compiled before what references them, each once however
    /// many reference it: what a project's files are bound by, its references' declarations among them. Each is made of what
    /// its plan says - its sources, what its generators wrote, its command line read once - adding only their trees and its
    /// references; a build its plan says does not compile is none, with the plan's why. No other project's sources are read.
    /// What each reference is to is said by the one rule of it (<see cref="CSharpCompiling.ReferencesOf"/>): a reference to a
    /// project <paramref name="planned"/> holds - the one its build marks it with, or each a build of which writes the file it
    /// names by its path alone, or the file a build copies of it, at any remove (<paramref name="writers"/>) - is the
    /// compilation of the build of it whose output the reference's path is or copies (<see cref="CSharpWriters.Written"/>);
    /// where that build is not compiled, no single build writes the file, builds of several projects do or the project
    /// references the build's own in turn, it is to nothing - the file never read - and said with why
    /// (<see cref="CSharpCompiled.Unreferenced"/>). A reference the build tool resolved by its path alone that no build of the
    /// repository writes, from no package and not the framework's (<see cref="CSharpReference.Supplied"/>), is to nothing as
    /// well where a project's build does not read and tells no file it writes (<see cref="CSharpWriters.MayWrite"/>): that
    /// project may write it, so the reference names it, with why - never the file read as code outside, however old. The
    /// projects are compiled as one bind compiles them (<see cref="CSharpCompiling"/>), in the order of
    /// <paramref name="planned"/>'s.
    /// </summary>
    /// <param name="planned">What each build of each project compiles (<see cref="Plan"/>), in the order of the projects.</param>
    /// <param name="writers">
    /// Which projects' builds write or copy each file a reference may name, and which may write what nothing tells: a
    /// resolver's, from what the build tool said of each project, a project whose reading it did not keep among them.
    /// </param>
    /// <param name="only">The projects to compile, by their full paths, with what they reference; null for every one.</param>
    public IReadOnlyList<CSharpCompiled> Compile(IReadOnlyList<CSharpPlanned> planned, CSharpWriters writers, IReadOnlySet<string>? only = null)
    {
        ArgumentNullException.ThrowIfNull(planned);
        ArgumentNullException.ThrowIfNull(writers);

        var byProject = new Dictionary<string, List<CSharpPlanned>>(Paths);

        foreach (var plan in planned)
        {
            Work.Step();
            (byProject.TryGetValue(plan.Project, out var builds) ? builds : byProject[plan.Project] = []).Add(plan);
        }

        var compiling = new CSharpCompiling(this, [.. byProject.Select(project => (project.Key, (IReadOnlyList<(CSharpBuild?, CSharpCommandLineArguments?)>)[.. project.Value.Select(plan => (plan.Build, plan.CommandLine))]))], writers);

        foreach (var (project, plans) in byProject)
        {
            compiling.Add(project, plans);
        }

        return compiling.Compile(only);
    }

    /// <summary>
    /// The compiling of the projects <paramref name="projects"/> - a bind's, each as its build tool said it - before any of them
    /// is planned: the order they are compiled in, each after every project of them it references
    /// (<see cref="CSharpCompiling.Order"/>), by which each project's generators run on what it references and each is planned in
    /// turn (<see cref="CSharpCompiling.Add"/>), then compiled.
    /// </summary>
    /// <param name="projects">Each project as its build tool said it, in the order of the tree's listing.</param>
    /// <param name="writers">
    /// Which projects' builds write or copy each file a reference may name, and which may write what nothing tells
    /// (<see cref="CSharpWriters"/>).
    /// </param>
    public CSharpCompiling Compiling(IReadOnlyList<CSharpProjectRead> projects, CSharpWriters writers)
    {
        ArgumentNullException.ThrowIfNull(projects);
        ArgumentNullException.ThrowIfNull(writers);

        var compiling = new CSharpCompiling(this, [.. projects.Select(read => (read.Project, BuildsOf(read)))], writers);
        (Others as CSharpShares)?.Begin(compiling, writers);
        return compiling;
    }

    /// <summary>
    /// <paramref name="projects"/>, each once, with each project they reference by their command lines, at any remove, in the
    /// order the walk reaches them - each as the one rule of a reference says which project's output it names
    /// (<see cref="CSharpCompiling.ReferencedBy"/>), as <paramref name="readOf"/> reads it by its full path; one it reads none of
    /// passed over: what a bind of those projects compiles, its work linear in what they reference.
    /// </summary>
    /// <param name="projects">Each project as its build tool said it.</param>
    /// <param name="readOf">What the build tool said of a project, by its full path; null where it is none of the tree's.</param>
    /// <param name="writers">Which projects' builds write or copy each file a reference may name.</param>
    public IReadOnlyList<CSharpProjectRead> Reaching(IReadOnlyList<CSharpProjectRead> projects, Func<string, CSharpProjectRead?> readOf, CSharpWriters writers)
    {
        ArgumentNullException.ThrowIfNull(projects);
        ArgumentNullException.ThrowIfNull(readOf);
        ArgumentNullException.ThrowIfNull(writers);

        var reached = new List<CSharpProjectRead>();
        var seen = new HashSet<string>(Paths);
        var widening = new Queue<CSharpProjectRead>();

        foreach (var read in projects)
        {
            Work.Step();

            if (seen.Add(read.Project))
            {
                reached.Add(read);
                widening.Enqueue(read);
            }
        }

        while (widening.TryDequeue(out var read))
        {
            foreach (var other in CSharpCompiling.ReferencedBy(writers, read.Project, BuildsOf(read)))
            {
                Work.Step();

                if (seen.Add(other) && readOf(other) is { } next)
                {
                    reached.Add(next);
                    widening.Enqueue(next);
                }
            }
        }

        return reached;
    }

    /// <summary>Each build of <paramref name="read"/> with its command line, parsed once.</summary>
    private IReadOnlyList<(CSharpBuild? Build, CSharpCommandLineArguments? Line)> BuildsOf(CSharpProjectRead read)
        => [.. read.Builds.Zip(CommandLines(read), (build, line) => ((CSharpBuild?)build, (CSharpCommandLineArguments?)line))];

    /// <summary>
    /// What a build of <paramref name="plan"/>'s compiles is made of - its trees, read of its plan's sources and what its
    /// generators wrote, and its options - or why none can be made: the compilation made with the references it is given.
    /// </summary>
    /// <param name="plan">The build.</param>
    /// <param name="parsed">Its command line.</param>
    /// <param name="early">The tree of a source parsed already, taken as its own; null where it was not.</param>
    internal (List<SyntaxTree>? Trees, IReadOnlyList<string> Made, string? Why) TreesOf(CSharpPlanned plan, CSharpCommandLineArguments parsed, Func<string, CSharpParseOptions, SyntaxTree?> early)
    {
        var options = OptionsOf(parsed);
        var read = new List<(string Path, string? Text, SyntaxTree? Tree)>();

        foreach (var source in plan.Sources)
        {
            Work.Step();

            if (early(source, options) is { } tree)
            {
                read.Add((source, null, tree));
                continue;
            }

            if (Read(source) is not { } text)
            {
                return (null, [], NotThere(source, unlooked: null));
            }

            read.Add((source, text, null));
        }

        var made = new List<string>();

        foreach (var file in plan.Generated)
        {
            Work.Step();

            if (TextOf(fileSystem, file) is { } text)
            {
                read.Add((file, text, null));
                made.Add(file);
            }
        }

        // Read one after another and parsed at once, as many as a sync reads (CodebaseGraphService.ReadTogether): a
        // compilation needs every one of them - any may declare what another names - and none's tree needs another's. A parse that fails is thrown as it is, the first of them.
        return ([.. SideBySide.Each(read, one => one.Tree ?? CSharpSyntaxTree.ParseText(SourceText.From(one.Text!), options, one.Path))], made, null);
    }

    /// <summary>The tree of the one file at <paramref name="path"/>, a source or what a generator wrote (<paramref name="generated"/>), parsed under <paramref name="options"/>; null where it is not there.</summary>
    internal SyntaxTree? TreeOf(string path, CSharpParseOptions options, bool generated)
        => (generated ? TextOf(fileSystem, path) : Read(path)) is { } text ? CSharpSyntaxTree.ParseText(SourceText.From(text), options, path) : null;

    /// <summary>The text of the file at <paramref name="path"/>, the version's where these are made of one that holds it (<see cref="Version"/>); null where it is not there.</summary>
    internal string? Read(string path) => Version is { } version && version.Texts.TryGetValue(path, out var text) ? text : Reads.TextOf(path);

    /// <summary>The text of the source at <paramref name="path"/> as <paramref name="fileSystem"/> holds it (<see cref="SourceReads.TextOf(IFileSystem, string)"/>); null where it is not there.</summary>
    /// <param name="fileSystem">The file system the source is read through.</param>
    /// <param name="path">The source's full path.</param>
    internal static string? TextOf(IFileSystem fileSystem, string path) => SourceReads.TextOf(fileSystem, path);

    /// <summary>
    /// The assembly at <paramref name="path"/>, read once while its id (<see cref="CSharpAssemblyIds"/>) holds - kept by the id
    /// of the very bytes read, so one rewritten between its id's read and its own is never kept by the id it had; null where
    /// it is not there.
    /// </summary>
    internal PortableExecutableReference? Assembly(string path)
    {
        if (CSharpAssemblyIds.Of(fileSystem, path) is not { } id)
        {
            return null;
        }

        if (_assemblies.TryGetValue((path, id), out var known))
        {
            return known;
        }

        using var stream = fileSystem.OpenRead(path);
        using var image = new MemoryStream();
        stream.CopyTo(image);
        image.Position = 0;
        var read = CSharpAssemblyIds.Of(image);
        image.Position = 0;

        if (!_assemblies.TryGetValue((path, read), out var assembly))
        {
            _assemblies[(path, read)] = assembly = MetadataReference.CreateFromStream(image, filePath: path);
        }

        return assembly;
    }
}

/// <summary>A C# project, with what the generators of each of its builds wrote, in the order of its builds.</summary>
/// <param name="Read">What its build tool says it is compiled from.</param>
/// <param name="Generated">What the generators of each build wrote.</param>
public sealed record CSharpProjectSources(CSharpProjectRead Read, IReadOnlyList<CSharpGenerated> Generated);

/// <summary>
/// The compiling of one bind's C# projects (<see cref="CSharpCompilations.Compiling"/>, and what
/// <see cref="CSharpCompilations.Compile"/> runs): the order they are compiled in (<see cref="Order"/>) - each after every
/// project of them a build of it references, so a reference is to the compilation of a build compiled first, and one to a
/// project that comes after it - a cycle of references, which no build builds - is to nothing, said; each project's plans
/// added as they are made (<see cref="Add"/>); what each reference of a build is to said by one rule
/// (<see cref="ReferencesOf"/>); and each project compiled once however often it is asked - by the run of a generator that
/// is given its metadata (<see cref="Metadata"/>) and by the bind (<see cref="Compile"/>) - so no source is read twice. One
/// bind's alone: a compiling made again reads every source again, as it stands.
/// </summary>
public sealed class CSharpCompiling
{
    /// <summary>
    /// How a build's metadata is emitted for the compiler that runs a project's generators: as <c>/refonly</c> emits it - its
    /// metadata alone, no private member (Roslyn's <c>CSharpCommandLineParser</c>: <c>metadataOnly: refOnly</c>,
    /// <c>includePrivateMembers: !refOnly &amp;&amp; outputRefFilePath == null</c>), the reference assembly a build gives the
    /// projects that reference it - so its bytes are the same while what it declares is (deterministic, as Roslyn's
    /// <c>Compilation.SerializeToPeStream</c> makes a metadata-only image without private members). An error in a body is none
    /// of it, for no body is compiled; one of its syntax or of a declaration leaves none at all, whatever the options say
    /// (<c>tolerateErrors</c> passes none of the errors <c>CSharpCompilation.CompileMethods</c> stops at before it emits), and
    /// no other call of the compiler gives an image with the declarations that hold - so a reference to such a build is to
    /// nothing, said with the compiler's words (<see cref="Emitted"/>), never to an assembly of another state of the tree.
    /// </summary>
    internal static readonly EmitOptions MetadataOnly = new(metadataOnly: true, tolerateErrors: true, includePrivateMembers: false);

    private readonly CSharpCompilations _compilations;
    private readonly CSharpWriters _writers;

    /// <summary>The compilations it compiles by: the tree's, whose root and place every share of the bind says its reasons from (<see cref="CompilerBind"/>).</summary>
    internal CSharpCompilations Compilations => _compilations;

    /// <summary>The bind this compiles one compiler's share of, whose order and plan are the tree's own compiler's; null where this is that one's.</summary>
    private readonly ICompilerBinds? _bind;

    /// <summary>Each build of another compiler's a reference of a share's is to, by its project: one plan of it however many references are.</summary>
    private readonly Dictionary<string, List<CSharpPlanned>> _foreign;
    private readonly IReadOnlyList<string> _listed;
    private readonly Dictionary<string, int> _order;
    private readonly Dictionary<string, IReadOnlyList<CSharpPlanned>> _plans;
    private readonly Dictionary<string, IReadOnlyList<CSharpCompiled>> _compiled;
    private readonly Dictionary<CSharpPlanned, IReadOnlyList<string>> _outputs = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<CSharpPlanned, CSharpCompiled> _built = new(ReferenceEqualityComparer.Instance);

    /// <summary>The tree of each source read before its build was compiled (<see cref="TreeOf"/>), by its path and what it was parsed under: compiled as it is, never read and parsed again.</summary>
    private readonly Dictionary<(string Path, CSharpParseOptions Options), SyntaxTree> _early = [];
    private readonly Dictionary<CSharpPlanned, IReadOnlyList<CSharpReferenceTo>> _references = new(ReferenceEqualityComparer.Instance);

    /// <summary>The metadata of each build asked of it (<see cref="Metadata"/>), emitted once; of one another compiler compiles, what its share emitted.</summary>
    private readonly Dictionary<CSharpPlanned, CompilerImage> _images = new(ReferenceEqualityComparer.Instance);

    /// <summary>The reference to the metadata of each build another compiler compiles, made once however many compilations it is given.</summary>
    private readonly Dictionary<CSharpPlanned, PortableExecutableReference> _across = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// The compiling of <paramref name="projects"/>, each by its full path with each of its builds and the build's command line
    /// as the compiler's parser read it (null where none was read), in order: its order made of what each build's command line
    /// references, as <paramref name="writers"/> say which project's builds write each file - a depth-first walk from each
    /// project in turn, each project gone through once, so the work is linear in the references.
    /// </summary>
    internal CSharpCompiling(CSharpCompilations compilations, IReadOnlyList<(string Project, IReadOnlyList<(CSharpBuild? Build, CSharpCommandLineArguments? Line)> Builds)> projects, CSharpWriters writers)
    {
        _compilations = compilations;
        _writers = writers;
        _listed = [.. projects.Select(project => project.Project)];
        _order = new(compilations.Paths);
        _plans = new(compilations.Paths);
        _compiled = new(compilations.Paths);
        _foreign = new(compilations.Paths);

        var builds = new Dictionary<string, IReadOnlyList<(CSharpBuild? Build, CSharpCommandLineArguments? Line)>>(compilations.Paths);

        foreach (var (project, its) in projects)
        {
            builds.TryAdd(project, its);
        }

        var order = new List<string>();
        var entered = new HashSet<string>(compilations.Paths);

        foreach (var start in _listed)
        {
            if (!entered.Add(start))
            {
                continue;
            }

            var walk = new Stack<(string Project, List<string> Referenced, int At)>();
            walk.Push((start, Referenced(start), 0));

            while (walk.TryPop(out var top))
            {
                Work.Step();

                if (top.At < top.Referenced.Count)
                {
                    walk.Push(top with { At = top.At + 1 });
                    var other = top.Referenced[top.At];

                    if (builds.ContainsKey(other) && entered.Add(other))
                    {
                        walk.Push((other, Referenced(other), 0));
                    }

                    continue;
                }

                _order[top.Project] = order.Count;
                order.Add(top.Project);
            }
        }

        Order = order;

        // The projects a build of the project references by its command line - one not of these among them, which the walk
        // passes over.
        List<string> Referenced(string project) => ReferencedBy(writers, project, builds[project]);
    }

    /// <summary>
    /// The compiling of one compiler's share of <paramref name="bind"/>: of its own projects alone, each added as the tree's own
    /// compiler has planned it (<see cref="Take"/>). Where a project comes in the order, and which build of another compiler's
    /// project a reference is to, is asked of the bind (<see cref="ICompilerBinds.PlaceOf"/>, <see cref="ICompilerBinds.WritingOf"/>),
    /// so a share plans no project but its own, and a compiler more reads none of the others' again.
    /// </summary>
    internal CSharpCompiling(CSharpCompilations compilations, CSharpWriters writers, ICompilerBinds bind)
    {
        _compilations = compilations;
        _writers = writers;
        _bind = bind;
        _listed = [];
        _order = new(compilations.Paths);
        _plans = new(compilations.Paths);
        _compiled = new(compilations.Paths);
        _foreign = new(compilations.Paths);
        Order = [];
    }

    /// <summary>
    /// The projects a build of <paramref name="builds"/>, <paramref name="project"/>'s, references by its command line, each as
    /// the one rule of a reference says which project's output it names (<see cref="CSharpWriters.ReferencesOf"/>).
    /// </summary>
    internal static List<string> ReferencedBy(CSharpWriters writers, string project, IEnumerable<(CSharpBuild? Build, CSharpCommandLineArguments? Line)> builds)
    {
        var referenced = new List<string>();

        foreach (var (build, line) in builds)
        {
            if (build is null || line is null)
            {
                continue;
            }

            foreach (var (_, _, _, projects) in writers.ReferencesOf(project, build, line))
            {
                Work.Step();
                referenced.AddRange(projects);
            }
        }

        return referenced;
    }

    /// <summary>
    /// The projects, by their full paths, in the order they are compiled: each after every one of them a build of it
    /// references, but one that references it in turn - from the first given on, each project's references walked first. None of
    /// a share's, whose projects come in the order of the bind it is of (<see cref="PlaceOf"/>).
    /// </summary>
    public IReadOnlyList<string> Order { get; }

    /// <summary>The place of <paramref name="project"/> in the one order of the bind; null where it is none of its projects.</summary>
    /// <param name="project">A project's full path.</param>
    internal int? PlaceOf(string project) => _bind is { } bind ? bind.PlaceOf(project) : _order.TryGetValue(project, out var at) ? at : null;

    /// <summary>
    /// Adds what each build of <paramref name="project"/> compiles (<see cref="CSharpCompilations.Plan"/>), every build of it:
    /// a project is planned after each project it references (<see cref="Order"/>), so what a reference to it is to is said
    /// once it is.
    /// </summary>
    /// <param name="project">The project's full path, one of the projects given.</param>
    /// <param name="plans">What each build of it compiles, in the order of its builds.</param>
    public void Add(string project, IReadOnlyList<CSharpPlanned> plans)
    {
        ArgumentException.ThrowIfNullOrEmpty(project);
        ArgumentNullException.ThrowIfNull(plans);

        if (PlaceOf(project) is null)
        {
            throw new ArgumentException($"'{project}' is none of the projects compiled.", nameof(project));
        }

        foreach (var plan in plans)
        {
            Work.Step();
            _outputs[plan] = [.. CSharpWriters.Writes(plan.Build, plan.CommandLine, _compilations.Paths)];
        }

        _plans[project] = plans;
    }

    /// <summary>
    /// Plans <paramref name="project"/> (<see cref="CSharpCompilations.Plan"/>) and adds it (<see cref="Add"/>),
    /// and tells the share of the compiler its build runs of it, where this is the tree's own compiler's compiling and that is
    /// another: what is planned of it.
    /// </summary>
    /// <param name="project">One of the projects given, with what the generators of each of its builds wrote.</param>
    internal IReadOnlyList<CSharpPlanned> Take(CSharpProjectSources project)
    {
        ArgumentNullException.ThrowIfNull(project);

        var plans = _compilations.Plan([project]);
        Add(project.Read.Project, plans);

        if (_bind is null && _compilations.Others is CSharpShares shares && _compilations.ElsewhereOf(project.Read) is { } folder)
        {
            shares.Add(folder, project);
        }

        return plans;
    }

    /// <summary>Whether the compiler at <paramref name="folder"/> is the one this compiles with.</summary>
    /// <param name="folder">The folder of a compiler.</param>
    internal bool Compiles(string folder) => _compilations.Runs(folder);

    /// <summary>
    /// Of <paramref name="projects"/>, by their full paths, each this compiler answers of: every one but those another compiler
    /// compiles (<see cref="Elsewhere"/>) - so one whose build runs another compiler that does not load, which no share is
    /// asked of, is answered here, with each build's why, never left unanswered.
    /// </summary>
    /// <param name="projects">Projects added (<see cref="Add"/>).</param>
    internal HashSet<string> Own(IEnumerable<string> projects)
        => new(projects.Where(project => SharedBy(project) is null), _compilations.Paths);

    /// <summary>
    /// The folder of the compiler of each of <paramref name="projects"/> another compiler compiles, once each, in order, with
    /// those of them it compiles, in the order given to this compiling: only those a build of which compiles
    /// (<see cref="CSharpPlanned.Compiles"/>), so each folder has a share (<see cref="Share"/>), told of its own projects alone
    /// - no share is asked of a project whose compiler does not load, or that its compiler does not compile, which is bound to
    /// nothing with why, beside the rest of the tree.
    /// </summary>
    /// <param name="projects">Projects added (<see cref="Add"/>).</param>
    internal IReadOnlyList<(string Folder, IReadOnlyList<string> Projects)> Elsewhere(IReadOnlySet<string> projects)
    {
        var compiles = new Dictionary<string, List<string>>(_compilations.Paths);

        foreach (var project in _listed.Where(projects.Contains))
        {
            Work.Step();

            if (SharedBy(project) is { } folder)
            {
                (compiles.TryGetValue(folder, out var those) ? those : compiles[folder] = []).Add(project);
            }
        }

        return [.. compiles.OrderBy(each => each.Key, StringComparer.Ordinal).Select(each => (each.Key, (IReadOnlyList<string>)each.Value))];
    }

    /// <summary>
    /// The folder of the other compiler that compiles <paramref name="project"/> - one a build of which compiles there - which
    /// its share binds; null where this compiler answers of it (<see cref="Own"/>, <see cref="Elsewhere"/>).
    /// </summary>
    private string? SharedBy(string project) => _plans[project].Where(plan => plan.Compiles).Select(plan => plan.Elsewhere).OfType<string>().FirstOrDefault();

    /// <summary>The share of the compiler at <paramref name="folder"/>, one of <see cref="Elsewhere"/>'s.</summary>
    /// <param name="folder">The folder of the compiler.</param>
    internal ICompilerShare Share(string folder) => ((CSharpShares)_compilations.Others!).ShareOf(folder);

    /// <summary>The metadata of the build at <paramref name="build"/> of <paramref name="project"/> (<see cref="Metadata"/>).</summary>
    internal CompilerImage Image(string project, int build, CancellationToken cancellationToken) => Metadata(_plans[project][build], cancellationToken);

    /// <summary>
    /// Where the sources of the build at <paramref name="build"/> of <paramref name="project"/>, one this compiler compiles,
    /// declare the symbol of the documentation id <paramref name="documented"/> (<see cref="CSharpBinder.SpotsOf"/>), and
    /// whether it is its type's (<see cref="CSharpBinder.ItsTypes"/>); nowhere where it is not compiled, or declares none.
    /// </summary>
    internal CompilerDeclared DeclaredAt(string project, int build, string documented)
    {
        Of(project);

        return _built[_plans[project][build]].Compilation is { } compilation
            && DocumentationCommentId.GetSymbolsForDeclarationId(documented, compilation).FirstOrDefault(symbol => SymbolEqualityComparer.Default.Equals(symbol.ContainingAssembly, compilation.Assembly)) is { } declared
                ? new CompilerDeclared([.. CSharpBinder.SpotsOf(declared).Select(spot => _built[_plans[project][build]].Razor.Spot(spot.Tree, spot.At))], CSharpBinder.ItsTypes(declared))
                : CompilerDeclared.Nowhere;
    }

    /// <summary>
    /// What each reference of <paramref name="build"/> of <paramref name="project"/> is to, in the order of its command line
    /// (<paramref name="line"/>), by the one rule of it: a reference to a project of these - the one its build marks it with,
    /// or each a build of which writes the file it names by its path alone, or the file a build copies of it, at any remove,
    /// as the writers say - is to the build of it whose output the reference's path is or copies
    /// (<see cref="CSharpWriters.Written"/>), where that project comes first (<see cref="Order"/>) and that build compiles as
    /// its plan says; else to nothing, each project with why - it references this project in turn, no single build of it
    /// writes the file, the one that does is not compiled, the project is not read, or builds of several projects write it;
    /// one the build tool resolved by its path alone that no build writes, from no package and not the framework's, is to
    /// nothing of each other project of these whose build does not read and tells no file it writes, as it may write it
    /// (<see cref="CSharpWriters.MayWrite"/>); and any other is to the assembly at its path.
    /// </summary>
    /// <param name="project">The project's full path, one of the projects given.</param>
    /// <param name="build">The build, which marks each reference to another project's output with it.</param>
    /// <param name="line">The build's command line as the compiler's parser read it.</param>
    public IReadOnlyList<CSharpReferenceTo> ReferencesOf(string project, CSharpBuild build, CSharpCommandLineArguments line)
    {
        ArgumentException.ThrowIfNullOrEmpty(project);
        ArgumentNullException.ThrowIfNull(build);
        ArgumentNullException.ThrowIfNull(line);

        var at = PlaceOf(project) ?? throw new ArgumentException($"'{project}' is none of the projects compiled.", nameof(project));
        var references = new List<CSharpReferenceTo>();

        foreach (var (reference, path, said, projects) in _writers.ReferencesOf(project, build, line))
        {
            Work.Step();

            // A project of the repository's output is never read as code outside, however old - one its build marks with the
            // project, one it names by its path alone, a copy of either: the reference is the compilation of the build that
            // writes that very file, else to nothing, with why; and one the build tool resolved by its path alone that a
            // project whose build does not read may write is to nothing, naming it.
            var writing = projects.Where(other => PlaceOf(other) is not null).ToList();
            var unwritten = said is null ? [] : _writers.MayWrite(said).Where(other => PlaceOf(other) is not null && !_compilations.Paths.Equals(other, project)).ToList();

            if (writing is [var other])
            {
                if (PlaceOf(other) >= at)
                {
                    references.Add(new CSharpReferenceTo(reference, path, null, [CSharpUnreferenced.Of(other, "it references this project in turn, so it is compiled after it", _compilations)]));
                    continue;
                }

                var (plan, why) = Writing(other, path, said is { Project: not null, Otherwise: false }, said?.Framework);
                references.Add(plan is not null ? new CSharpReferenceTo(reference, path, plan, []) : new CSharpReferenceTo(reference, path, null, [CSharpUnreferenced.Of(other, why!, _compilations)]));
            }
            else if (writing.Count > 1)
            {
                references.Add(new CSharpReferenceTo(reference, path, null, [.. writing.Select(each => CSharpUnreferenced.Of(each, $"its build and another project's each write '{path}'", _compilations))]));
            }
            else if (unwritten.Count > 0)
            {
                references.Add(new CSharpReferenceTo(reference, path, null, [.. unwritten.Select(each => CSharpUnreferenced.Of(each, _writers.WhyMayWrite(each, path), _compilations))]));
            }
            else
            {
                references.Add(new CSharpReferenceTo(reference, path, null, []));
            }
        }

        return references;
    }

    /// <summary>
    /// The compilation of each build of each project <paramref name="only"/> names - every one where it is null - and of each
    /// project a reference of those is to (<see cref="ReferencesOf"/>), each after what it references, in the order the
    /// projects were given: each compiled once however many reference it, and however often this compiling is asked.
    /// </summary>
    /// <param name="only">The projects to compile, by their full paths, with what they reference; null for every one.</param>
    public IReadOnlyList<CSharpCompiled> Compile(IReadOnlySet<string>? only = null)
        => CompileThese(_listed.Where(project => _plans.ContainsKey(project) && (only is null || only.Contains(project))));

    /// <summary>The compilation of each build of each of <paramref name="projects"/>, and of each project added here those reference, each after what it references, in their order (<see cref="Compile"/>).</summary>
    /// <param name="projects">Projects added (<see cref="Add"/>), by their full paths.</param>
    internal IReadOnlyList<CSharpCompiled> CompileThese(IEnumerable<string> projects)
    {
        var ordered = new List<CSharpCompiled>();
        var collected = new HashSet<string>(_compilations.Paths);

        foreach (var project in projects)
        {
            Collect(project);
        }

        return ordered;

        void Collect(string project)
        {
            Work.Step();

            if (!collected.Add(project))
            {
                return;
            }

            var builds = Of(project);

            foreach (var plan in _plans[project])
            {
                foreach (var to in References(plan))
                {
                    // A share holds its own projects alone: one another compiler compiles is the bind's to say.
                    if (to.Build is { } other && _plans.ContainsKey(other.Project))
                    {
                        Collect(other.Project);
                    }
                }
            }

            ordered.AddRange(builds);
        }
    }

    /// <summary>
    /// The metadata of the build <paramref name="plan"/> compiles, as a reference assembly holds it (<see cref="MetadataOnly"/>),
    /// with the name of its assembly; or why there is none: the build is not compiled, or the compiler emits none of it.
    /// Emitted once, by the compiler the build runs: of a build another compiler compiles, what its share emits
    /// (<see cref="ICompilerShare.Image"/>).
    /// </summary>
    /// <param name="plan">A build of a project added (<see cref="Add"/>), or one another compiler compiles that a reference of a share's is to, as the bind answers it (<see cref="ICompilerBinds.WritingOf"/>).</param>
    /// <param name="cancellationToken">Stops the compiler.</param>
    internal CompilerImage Metadata(CSharpPlanned plan, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(plan);

        return _images.TryGetValue(plan, out var known) ? known
            : _images[plan] = plan is { Compiles: true, Elsewhere: { } folder } && _compilations.Others is { } others
                ? others.Image(folder, plan.Project, plan.At, cancellationToken)
                : Emitted(plan, cancellationToken);
    }

    /// <summary>The trees of the build <paramref name="plan"/> compiles, by their paths, where this compiler compiled it already; none where it did not.</summary>
    internal IReadOnlyDictionary<string, SyntaxTree> Built(CSharpPlanned plan)
        => (_built.GetValueOrDefault(plan)?.Compilation?.SyntaxTrees ?? []).GroupBy(tree => tree.FilePath, _compilations.Paths).ToDictionary(group => group.Key, group => group.First(), _compilations.Paths);

    /// <summary>
    /// The tree of the one file at <paramref name="path"/> of <paramref name="plan"/>'s build, parsed as its compilation parses it; null
    /// where it is not there. A source's is kept for that compilation; what a generator wrote (<paramref name="generated"/>) may be written again before it, and is not.
    /// </summary>
    internal SyntaxTree? TreeOf(CSharpPlanned plan, string path, bool generated)
    {
        if (plan.CommandLine is not { } parsed)
        {
            return null;
        }

        var options = CSharpCompilations.OptionsOf(parsed);

        if (_early.TryGetValue((path, options), out var known))
        {
            return known;
        }

        var tree = _compilations.TreeOf(path, options, generated);

        if (tree is not null && !generated)
        {
            _early[(path, options)] = tree;
        }

        return tree;
    }

    /// <summary>The metadata of the build <paramref name="plan"/> this compiler compiles, emitted now (<see cref="Metadata"/>).</summary>
    private CompilerImage Emitted(CSharpPlanned plan, CancellationToken cancellationToken)
    {

        Of(_plans.ContainsKey(plan.Project) ? plan.Project : throw new ArgumentException($"'{plan.Project}' is not planned.", nameof(plan)));

        if (!_built.TryGetValue(plan, out var compiled))
        {
            throw new ArgumentException($"The build for {plan.TargetFramework} of '{plan.Project}' is none of its plans added.", nameof(plan));
        }

        if (compiled.Compilation is not { } compilation)
        {
            return CompilerImage.None($"its build for {plan.TargetFramework} is not compiled: {compiled.Why}");
        }

        using var image = new MemoryStream();
        var emitted = compilation.Emit(image, options: MetadataOnly, cancellationToken: cancellationToken);

        return emitted.Success
            ? CompilerImage.Of(image.ToArray(), compilation.AssemblyName)
            : CompilerImage.None($"its build for {plan.TargetFramework} gives no metadata: {CSharpCompilations.FirstError(emitted.Diagnostics)?.GetMessage(System.Globalization.CultureInfo.InvariantCulture) ?? "its compiler says no error"}");
    }

    /// <summary>What each reference of <paramref name="plan"/>'s build is to (<see cref="ReferencesOf"/>), said once a plan; none of a build that does not compile.</summary>
    private IReadOnlyList<CSharpReferenceTo> References(CSharpPlanned plan)
    {
        if (!_references.TryGetValue(plan, out var references))
        {
            _references[plan] = references = plan is { Compiles: true, Build: { } build, CommandLine: { } line } ? ReferencesOf(plan.Project, build, line) : [];
        }

        return references;
    }

    /// <summary>
    /// The compilation of each build of <paramref name="project"/>, made once - after each project its references are to, the
    /// first in the order (<see cref="Order"/>), so the walk ends.
    /// </summary>
    private IReadOnlyList<CSharpCompiled> Of(string project)
    {
        Work.Step();

        if (_compiled.TryGetValue(project, out var done))
        {
            return done;
        }

        var builds = new List<CSharpCompiled>();

        foreach (var plan in _plans[project])
        {
            builds.Add(_built[plan] = Build(plan));
        }

        return _compiled[project] = builds;
    }

    /// <summary>
    /// The compilation <paramref name="plan"/> says - its trees (<see cref="CSharpCompilations.TreesOf"/>) and each reference
    /// as it is to (<see cref="ReferencesOf"/>): the compilation of the build of a project it is to, compiled first, a project
    /// it is to nothing of said with why, and an assembly outside read once while its id holds.
    /// </summary>
    private CSharpCompiled Build(CSharpPlanned plan)
    {
        var outputs = _outputs[plan];
        IReadOnlyList<string> untold = [.. (plan.Build?.Untold ?? []).Select(_compilations.Said)];
        IReadOnlyList<string> unmade = [.. (plan.Build?.Unmade ?? []).Select(_compilations.Said)];
        var unkept = plan.Build?.ItemTypes?.Unkept is { } never ? never with { Why = _compilations.Said(never.Why) } : null;
        var refused = plan.Build?.ItemTypes?.Refused is { } refusing ? _compilations.Said(refusing) : null;

        if (plan is not { Compiles: true, CommandLine: { } parsed })
        {
            return new CSharpCompiled(plan.Project, plan.TargetFramework, null, [], [], plan.Why) { Outputs = outputs, ProjectUnread = plan.ProjectUnread, Untold = untold, Unmade = unmade, Unkept = unkept, Refused = refused };
        }

        if (plan.Elsewhere is not null)
        {
            return new CSharpCompiled(plan.Project, plan.TargetFramework, null, plan.Sources, plan.Generated, plan.Why) { Outputs = outputs, Elsewhere = plan.Elsewhere, Untold = untold, Unmade = unmade, Unkept = unkept, Refused = refused };
        }

        var (trees, made, unread) = _compilations.TreesOf(plan, parsed, (path, options) => _early.GetValueOrDefault((path, options)));

        if (trees is null)
        {
            return new CSharpCompiled(plan.Project, plan.TargetFramework, null, [], [], unread is null ? null : _compilations.Said(unread)) { Outputs = outputs, Untold = untold, Unmade = unmade, Unkept = unkept, Refused = refused };
        }

        var references = new List<MetadataReference>();
        var unreferenced = new List<CSharpUnreferenced>();
        var across = new List<CSharpAcross>();

        foreach (var to in References(plan))
        {
            Work.Step();

            if (to.Build is { Elsewhere: { } folder } foreign)
            {
                // A project another compiler compiles: the metadata it emits of it, never a compilation of this one's.
                if (Metadata(foreign) is { Bytes: { } image })
                {
                    if (!_across.TryGetValue(foreign, out var held))
                    {
                        _across[foreign] = held = MetadataReference.CreateFromImage(image, filePath: to.Path);
                    }

                    var reference = held.WithProperties(to.Reference.Properties);
                    var others = _compilations.Others!;
                    references.Add(reference);
                    across.Add(new CSharpAcross(reference, foreign.Project, documented => others.DeclaredAt(folder, foreign.Project, foreign.At, documented)));
                }
                else
                {
                    unreferenced.Add(CSharpUnreferenced.Of(foreign.Project, Metadata(foreign).Why!, _compilations));
                }
            }
            else if (to.Build is { } other)
            {
                Of(other.Project);
                var compiled = _built[other];

                if (compiled.Compilation is { } compilation)
                {
                    references.Add(compilation.ToMetadataReference(to.Reference.Properties.Aliases, to.Reference.Properties.EmbedInteropTypes));
                }
                else
                {
                    unreferenced.Add(CSharpUnreferenced.Of(other.Project, $"its build for {other.TargetFramework} is not compiled: {compiled.Why}", _compilations));
                }
            }
            else if (to.Unreferenced.Count > 0)
            {
                unreferenced.AddRange(to.Unreferenced);
            }
            else if (_compilations.Assembly(to.Path) is { } assembly)
            {
                references.Add(assembly.WithProperties(to.Reference.Properties));
            }
        }

        var name = CSharpCompilations.AssemblyOf(parsed, plan.Project);
        return new CSharpCompiled(plan.Project, plan.TargetFramework, CSharpCompilation.Create(name, trees, references, CSharpCompilations.CompilationOptionsOf(parsed)), plan.Sources, made, plan.Why)
        {
            Outputs = outputs,
            Unreferenced = unreferenced,
            Across = across,
            Razor = CSharpRazorTrees.Of(plan.Razor, _compilations.Paths, _compilations.Read),
            Untold = untold,
            Unmade = unmade,
            Unkept = unkept,
            Refused = refused,
        };
    }

    /// <summary>
    /// The build of <paramref name="project"/> whose output <paramref name="path"/> is or copies, or why none stands for it: by the
    /// plans added here where it is added here; else, of a share, as the bind's one plan says it, which holds every project's.
    /// </summary>
    /// <param name="project">The project's full path.</param>
    /// <param name="path">The file's full path.</param>
    /// <param name="marked">Whether the build tool marked the reference with the project (<see cref="CSharpReference.Project"/>), built as it is by itself (<see cref="CSharpReference.Otherwise"/>).</param>
    /// <param name="framework">The framework of the project's build it says the reference is to (<see cref="CSharpReference.Framework"/>); null where it says none.</param>
    private (CSharpPlanned? Build, string? Why) Writing(string project, string path, bool marked, string? framework)
    {
        if (_plans.TryGetValue(project, out var plans))
        {
            return Writing(plans, path, _writers.Written(path, project) is { Count: > 0 } origins ? origins : [path], marked, framework);
        }

        var told = _bind?.WritingOf(project, path, marked, framework) ?? throw new InvalidOperationException($"'{project}' comes before a project that references it, and is not planned yet.");

        if (told.Folder is not { } folder)
        {
            return (null, told.Why);
        }

        var known = _foreign.TryGetValue(project, out var those) ? those : _foreign[project] = [];

        if (known.Find(plan => plan.At == told.Build) is not { } foreign)
        {
            known.Add(foreign = new CSharpPlanned(project, told.TargetFramework, [], [], null, Compiles: true) { Elsewhere = folder, At = told.Build });
        }

        return (foreign, null);
    }

    /// <summary>The build of <paramref name="project"/>, one added here, whose output <paramref name="path"/> is or copies, or why none stands for it, as another compiler's share is told it (<see cref="ICompilerBinds.WritingOf"/>).</summary>
    /// <param name="project">The project's full path.</param>
    /// <param name="path">The file's full path.</param>
    /// <param name="marked">Whether the build tool marked the reference with the project.</param>
    /// <param name="framework">The framework it says the reference is to; null where it says none.</param>
    internal CompilerWriting WritingOf(string project, string path, bool marked, string? framework)
    {
        var (plan, why) = Writing(project, path, marked, framework);
        return plan is null ? CompilerWriting.None(why!) : CompilerWriting.Of(plan.Elsewhere ?? _compilations.Folder!, plan.TargetFramework, plan.At);
    }

    /// <summary>
    /// The build of <paramref name="plans"/>, a project's, whose output <paramref name="path"/> is or copies - the one of them
    /// that writes one of <paramref name="origins"/>, the files of the project's that path is or copies
    /// (<see cref="CSharpWriters.Writes(CSharpBuild?, CSharpCommandLineArguments?, StringComparer)"/>), never one of another
    /// framework, where its plan compiles - else why none stands for it: the project is not read, none of its builds writes
    /// the file - with why of each the build tool gives no command line of, which says nothing of what it writes - several
    /// do, or the one that does is not compiled. Where none writes it and the build tool named the project (<paramref name="marked"/>), it is the build of the framework it names, or the project's
    /// only one: a project whose output's folder is made whole from the folder a build begins in writes another file in each build that references it than in its own.
    /// </summary>
    private (CSharpPlanned? Build, string? Why) Writing(IReadOnlyList<CSharpPlanned> plans, string path, IReadOnlyList<string> origins, bool marked, string? framework)
    {
        var writing = plans.Where(plan => _outputs[plan].Any(output => origins.Contains(output, _compilations.Paths))).ToList();

        if (writing.Count == 0 && marked)
        {
            writing = plans is [{ ProjectUnread: false }] ? [.. plans] : [.. plans.Where(plan => string.Equals(plan.TargetFramework, framework, StringComparison.OrdinalIgnoreCase))];
        }

        return writing switch
        {
            [{ Compiles: true } one] => (one, null),
            [var one] => (null, $"its build for {one.TargetFramework} is not compiled: {one.Why}"),
            [] when plans is [{ ProjectUnread: true, Why: { } why }] => (null, $"it is not compiled: {why}"),
            [] => (null, ReportText.Apart(plans.Where(plan => !plan.Compiles && _outputs[plan].Count == 0).Select(plan => $"its build for {plan.TargetFramework} is not compiled: {plan.Why}").Prepend($"none of its builds writes '{path}'"))),
            _ => (null, $"its builds for {ReportText.Listed(writing.Select(build => build.TargetFramework), "and")} each write '{path}'"),
        };
    }
}

/// <summary>
/// What a reference of a build's command line is to, by the one rule of it (<see cref="CSharpCompiling.ReferencesOf"/>): the
/// build of a project of the tree whose output it names, compiled first; nothing, each project of the tree it would be to
/// said with why; or, where it names no project's output, the assembly at its path.
/// </summary>
/// <param name="Reference">The reference as the compiler's parser read it: its aliases, and whether its types are embedded.</param>
/// <param name="Path">Its full path, from its project's folder.</param>
/// <param name="Build">The build of a project of the tree it is to; null where it is to none.</param>
/// <param name="Unreferenced">Each project of the tree it would be to, with why it is to nothing; none where it is to a build, or to the assembly at its path.</param>
public sealed record CSharpReferenceTo(CommandLineReference Reference, string Path, CSharpPlanned? Build, IReadOnlyList<CSharpUnreferenced> Unreferenced);

/// <summary>
/// What a target framework of a C# project compiles, said from its command line alone, before anything of it is compiled
/// (<see cref="CSharpCompilations.Plan"/>): what its compilation will be made of, and whether one can be.
/// </summary>
/// <param name="Project">The project file's full path.</param>
/// <param name="TargetFramework">The framework; empty where the project said none or was not read.</param>
/// <param name="Sources">Each source it compiles, by its full path; none where it does not compile.</param>
/// <param name="Generated">Each file its generators wrote that is there, by its full path.</param>
/// <param name="Why">Why it does not compile, or what keeps what its generators wrote from being all they write as its build runs them (<see cref="CSharpProjectRecord.Made"/>); null where neither.</param>
/// <param name="Compiles">Whether a compilation of it can be made.</param>
public sealed record CSharpPlanned(string Project, string TargetFramework, IReadOnlyList<string> Sources, IReadOnlyList<string> Generated, string? Why, bool Compiles)
{
    /// <summary>
    /// The build planned, whether or not it compiles: what it references and what it writes (<see cref="CSharpCompilations.Compile"/>);
    /// null where its project was not read (<see cref="ProjectUnread"/>), and of a build of another compiler's project a share
    /// references, which the bind's one plan says compiles (<see cref="ICompilerBinds.WritingOf"/>).
    /// </summary>
    public CSharpBuild? Build { get; init; }

    /// <summary>
    /// The folder of the compiler the build runs, where it is another than the one it was planned by, whether or not the build
    /// compiles: where it does, compiled and bound by that one's share (<see cref="CSharpShare"/>); where it does not, by none -
    /// that compiler may compile nothing, and has no share then. Null where it is the one it was planned by.
    /// </summary>
    public string? Elsewhere { get; init; }

    /// <summary>The build's place among its project's.</summary>
    public int At { get; init; }

    /// <summary>
    /// Whether it stands for a project whose build tool says nothing it builds (<see cref="CSharpProjectRead.Why"/>): the one
    /// planned of that project, of no framework, with that why; no build of it is known.
    /// </summary>
    public bool ProjectUnread => Build is null && !Compiles;

    /// <summary>
    /// The build's command line as the compiler's parser read it (<see cref="CSharpCompilations.CommandLines"/>), where it reads
    /// - whether or not the build compiles; null where it does not read, or the build tool gave none.
    /// </summary>
    public CSharpCommandLineArguments? CommandLine { get; init; }

    /// <summary>Each of <see cref="Generated"/> that is of a Razor file, with that file, both by their full paths (<see cref="CSharpGenerated.Razor"/>); null where none is.</summary>
    public IReadOnlyDictionary<string, string>? Razor { get; init; }

    /// <summary>The files a build compiles of the repository's, among others: its sources, and each Razor file what its generator wrote of is compiled.</summary>
    internal IEnumerable<string> Compiled => Razor is null ? Sources : Sources.Concat(Razor.Values.Distinct(StringComparer.Ordinal));
}

/// <summary>
/// The repository's assemblies: the unit each build of its projects names its declarations under, told by every build whose
/// command line reads, and which project writes or copies each file (<see cref="CSharpWriters"/>).
/// </summary>
public sealed class CSharpAssemblies
{
    /// <summary>Which project writes or copies each file, by its full path, and which may write what nothing tells: the one table of it.</summary>
    private readonly CSharpWriters _writers;

    /// <summary>How the tree's file system compares paths (<see cref="CSharpWriters.Paths"/>): what a binding names a file from the root by.</summary>
    public StringComparer Paths => _writers.Paths;

    /// <summary>What they hold, which another compiler's share reads where it stands (<see cref="CSharpShare"/>).</summary>
    internal CompilerAssemblies Table { get; }

    /// <summary>The assemblies <paramref name="table"/> holds, read where it stands.</summary>
    /// <param name="table">The table.</param>
    /// <param name="writers">Which project writes or copies each file.</param>
    internal CSharpAssemblies(CompilerAssemblies table, CSharpWriters writers)
    {
        Table = table;
        _writers = writers;
        Units = new CSharpUnits(table.Units);
    }

    /// <summary>
    /// The unit each build of the repository's projects names its declarations under (<see cref="CSharpUnits"/>), told by every
    /// build whose command line reads: its assembly's name, and its project where another project builds that name too.
    /// </summary>
    public CSharpUnits Units { get; }

    /// <summary>
    /// The assemblies the builds of <paramref name="planned"/> make, each project by its path from <paramref name="root"/>: the
    /// unit of each build whose command line its compiler's parser read, whether or not a compilation of it can be made - the
    /// assembly is the repository's all the same; and the files each writes or copies, as <paramref name="writers"/> say.
    /// </summary>
    /// <param name="planned">Each build of the repository's projects (<see cref="CSharpCompilations.Plan"/>).</param>
    /// <param name="root">The tree's root, which a project's path is named from.</param>
    /// <param name="writers">Which project writes or copies each file, as the build tool said of each (<see cref="CSharpWriters"/>).</param>
    public static CSharpAssemblies Of(IReadOnlyList<CSharpPlanned> planned, string root, CSharpWriters writers)
    {
        ArgumentNullException.ThrowIfNull(writers);
        return FromParts(PartsOf(planned, root, writers.Paths), writers);
    }

    /// <summary>
    /// What the builds of <paramref name="planned"/> give the repository's assemblies, a part for each project below
    /// <paramref name="root"/>, in the order each first comes (<see cref="CSharpAssembliesPart"/>): the unit each build whose
    /// command line its compiler's parser read tells (<see cref="CSharpUnits.AssemblyTold"/>). The one rule of what a project
    /// gives them, which the tree's index keeps (<see cref="CSharpIndexedBind"/>), so a process begun again makes them with no
    /// command line parsed.
    /// </summary>
    /// <param name="planned">Each build of the repository's projects (<see cref="CSharpCompilations.Plan"/>).</param>
    /// <param name="root">The tree's root, which a project's path is named from.</param>
    /// <param name="paths">How the tree's file system compares paths (<see cref="CSharpWriters.Paths"/>).</param>
    public static IReadOnlyList<CSharpAssembliesPart> PartsOf(IReadOnlyList<CSharpPlanned> planned, string root, StringComparer paths)
    {
        ArgumentNullException.ThrowIfNull(planned);
        ArgumentException.ThrowIfNullOrEmpty(root);
        ArgumentNullException.ThrowIfNull(paths);

        var parts = new List<CSharpAssembliesPart>();
        var of = new Dictionary<string, List<string>>(paths);

        foreach (var build in planned)
        {
            Work.Step();

            if (!of.TryGetValue(build.Project, out var units))
            {
                if (CSharpBinder.PathOf(root, build.Project, paths) is not { } path)
                {
                    continue;
                }

                of[build.Project] = units = [];
                parts.Add(new CSharpAssembliesPart(build.Project, path, units));
            }

            if (build is { CommandLine: { } line, Build: not null } && CSharpUnits.AssemblyTold(null, line, build.Project) is { Length: > 0 } unit)
            {
                units.Add(unit);
            }
        }

        return parts;
    }

    /// <summary>
    /// The assemblies <paramref name="parts"/> say the repository's projects' builds make (<see cref="PartsOf"/>), each unit put
    /// in in a step; the files each writes or copies as <paramref name="writers"/> say.
    /// </summary>
    /// <param name="parts">What each project's builds give them.</param>
    /// <param name="writers">Which project writes or copies each file, as the build tool said of each (<see cref="CSharpWriters"/>).</param>
    public static CSharpAssemblies FromParts(IEnumerable<CSharpAssembliesPart> parts, CSharpWriters writers)
    {
        ArgumentNullException.ThrowIfNull(parts);
        ArgumentNullException.ThrowIfNull(writers);

        var assemblies = new CSharpAssemblies(new CompilerAssemblies(writers.Paths), writers);

        foreach (var part in parts)
        {
            foreach (var unit in part.Units)
            {
                Work.Step();
                assemblies.Units.Add(part.Project, part.Path, unit);
            }
        }

        return assemblies;
    }

    /// <summary>
    /// What the units are made of (<see cref="CSharpUnits.Lines"/>) and the table of which project writes or copies each file
    /// (<see cref="CSharpWriters.Key"/>), in order: what a project's key holds the digest of (<see cref="CSharpResolver"/>), so a
    /// project that comes to build a name another builds binds every project again, its declarations named under new units, and
    /// so does a build that comes to write what another's reference names. Made anew each time it is asked, a line for each
    /// project at the least: the resolver asks it once, as it comes to hold the assemblies, and keeps its digest.
    /// </summary>
    public string Key => string.Join('\n', Units.Lines.Append(_writers.Key).Order(StringComparer.Ordinal));
}

/// <summary>
/// The compilation of a target framework of a C# project; none where it cannot be made, with why - and why where it was made
/// without what its generators would have written.
/// </summary>
/// <param name="Project">The project file's full path.</param>
/// <param name="TargetFramework">The framework; empty where the project said none or was not read.</param>
/// <param name="Compilation">The compilation; null where none could be made.</param>
/// <param name="Sources">Each source of the project compiled, by its full path.</param>
/// <param name="Generated">Each file its generators wrote and it compiled, by its full path.</param>
/// <param name="Why">Why no compilation was made, or what keeps what its generators wrote from being all they write as its build runs them (<see cref="CSharpProjectRecord.Made"/>); null where neither.</param>
public sealed record CSharpCompiled(string Project, string TargetFramework, CSharpCompilation? Compilation, IReadOnlyList<string> Sources, IReadOnlyList<string> Generated, string? Why)
{
    /// <summary>Each file the build writes as an assembly, by its full path (<see cref="CSharpWriters.Writes(CSharpBuild?, CSharpCommandLineArguments?, StringComparer)"/>): which build of its project a reference names.</summary>
    public IReadOnlyList<string> Outputs { get; init; } = [];

    /// <summary>
    /// Each project of the repository a reference of the build is to whose output no compilation stands for: compiled without
    /// it - its old output never read - so what the code names of it binds to nothing, said with why.
    /// </summary>
    public IReadOnlyList<CSharpUnreferenced> Unreferenced { get; init; } = [];

    /// <summary>The folder of the compiler that compiles it, where it is another than this compiling's: no compilation here, and none wanting. Null where it is this one's.</summary>
    public string? Elsewhere { get; init; }

    /// <summary>
    /// Whether a compiler compiles the build: this compiling, whose compilation it holds, or another SDK's
    /// (<see cref="Elsewhere"/>), never both - the one reading of either, so a build neither compiles is one not compiled, with why.
    /// </summary>
    public bool Compiles => Compilation is not null || Elsewhere is not null;

    /// <summary>Each project of the repository another compiler compiles that the compilation references, by the metadata that compiler emits of it.</summary>
    internal IReadOnlyList<CSharpAcross> Across { get; init; } = [];

    /// <summary>The trees of the compilation that are what the SDK's Razor generator wrote of a file.</summary>
    internal CSharpRazorTrees Razor { get; init; } = CSharpRazorTrees.None;

    /// <summary>Whether it stands for a project not read, as its plan says (<see cref="CSharpPlanned.ProjectUnread"/>): no compilation, its project's why.</summary>
    public bool ProjectUnread { get; init; }

    /// <summary>
    /// Each name of an item type its build makes through a value its build tool's answer makes no type of, with why
    /// (<see cref="CSharpBuild.Untold"/>): each file of its project bound in part (<see cref="CSharpBinder"/>). None where none is.
    /// </summary>
    public IReadOnlyList<string> Untold { get; init; } = [];

    /// <summary>What its build compiles that no sync makes, each with why (<see cref="CSharpBuild.Unmade"/>): each file of its project bound in part. None where all is made.</summary>
    public IReadOnlyList<string> Unmade { get; init; } = [];

    /// <summary>
    /// Why what its build's evaluation read to decide what it imports cannot be watched, with its kind - a path, a call no
    /// state tells, a run of the build tool that did not tell (<see cref="CSharpItemTypes.Unkept"/>): each file of its project
    /// bound in part, said by its kind (<see cref="CSharpBinder"/>). Null where it can.
    /// </summary>
    public CSharpUnkept? Unkept { get; init; }

    /// <summary>
    /// Why its build is read without what its build tool refuses in the project's response files, where a build of it stops
    /// (<see cref="CSharpItemTypes.Refused"/>): each file of its project bound in part (<see cref="CSharpBinder"/>). Null where
    /// it refuses nothing.
    /// </summary>
    public string? Refused { get; init; }
}

/// <summary>
/// The projects of the repository by each file a build of theirs writes as an assembly (<see cref="Writes(CSharpBuild?, CSharpCommandLineArguments?, StringComparer)"/>)
/// or copies of what it references (<see cref="CSharpBuild.Copies"/>), at any remove - a copy of a copy is of what that one
/// copies - by its full path, and the projects a build of which does not read and tells no file it writes
/// (<see cref="MayWrite"/>): the one owner of whether a reference is to a repository build's output - one its build
/// marks with the project it is of (<see cref="CSharpReference.Project"/>), or one that names by its path alone a file a
/// build of the repository writes or copies (a <c>Reference</c>'s <c>HintPath</c>, a <c>Reference</c> to a file) - so either
/// is the compilation of the very build that writes it (<see cref="CSharpCompilations.Compile"/>) and its project's key's,
/// never taken by the file's id (<see cref="CSharpResolver"/>): never that file's bytes as code outside, however old. Made
/// once a bind from what the build tool said of each project.
/// </summary>
public sealed class CSharpWriters
{
    /// <summary>Each file by its full path, with each project whose build writes it - or writes what it copies, at any remove - and the file of that project's it is or copies.</summary>
    private readonly Dictionary<string, List<CompilerWritten>> _at;

    /// <summary>The projects a build of which does not read and tells no file it writes, each once, in the order given.</summary>
    private readonly List<string> _unwritten;

    /// <summary>Why each project of them tells nothing it writes, by its full path: each build of it that does not read, with why.</summary>
    private readonly Dictionary<string, string> _unwrittenWhy;

    /// <summary>The writers <paramref name="table"/> holds, read where it stands.</summary>
    internal CSharpWriters(CompilerWriters table)
    {
        Table = table;
        Paths = table.Paths;
        (_at, _unwritten, _unwrittenWhy) = (table.At, table.Unwritten, table.UnwrittenWhy);
    }

    /// <summary>How the tree's file system compares paths (<see cref="CSharpCompilations.Paths"/>), which the table keys by.</summary>
    public StringComparer Paths { get; }

    /// <summary>What the table holds, which another compiler's share reads where it stands (<see cref="CSharpShare"/>).</summary>
    internal CompilerWriters Table { get; }

    /// <summary>
    /// What the key of the writers is made of, a line for each file with the projects writing it and the file of each it is or
    /// copies, and the projects that tell nothing they write, in order: two that say the same have one.
    /// </summary>
    public string Key
        => string.Join('\n', _at.Select(at => $"{at.Key}\0{string.Join('\0', at.Value.Select(made => $"{made.Project}\0{made.File}"))}")
            .Append($"unwritten\0{string.Join('\0', _unwritten)}")
            .Order(StringComparer.Ordinal));

    /// <summary>
    /// The writers of the files each project's builds write and copy: each file each writes, each copy a build of it makes,
    /// with the projects whose output it copies, at any remove - copies that copy one another each other's - each copy and
    /// each file copied read once, the copies that copy one another as one (<see cref="Components"/>), so the work is linear in
    /// the files, the copies and the projects each comes to; and each project that tells nothing a build of it writes.
    /// </summary>
    /// <param name="projects">
    /// What the build tool said of each project, once each, with the files a build of it writes
    /// (<see cref="Writes(CSharpProjectRead, CSharpCompilations)"/>, as its reading was when it was recorded).
    /// </param>
    /// <param name="paths">How the tree's file system compares paths (<see cref="CSharpCompilations.Paths"/>).</param>
    public static CSharpWriters Of(IEnumerable<(CSharpProjectRead Read, IEnumerable<string> Writes)> projects, StringComparer paths)
    {
        ArgumentNullException.ThrowIfNull(projects);
        return FromParts(projects.Select(project => PartOf(project.Read, project.Writes, paths)), paths);
    }

    /// <summary>
    /// What a project gives the table (<see cref="CSharpWritersPart"/>), of what the build tool said of it
    /// (<paramref name="read"/>) and the files a build of it writes (<paramref name="writes"/>, as its reading was when it was
    /// recorded): those files, why it tells none a build of it writes where it tells none - a project whose build tool said
    /// nothing of it, where its record keeps nothing it writes; one a framework of which it gives no command line of, where
    /// that framework's build is told to write nothing - and each copy a build of it makes. The one rule of what a project
    /// gives the table, which the tree's index keeps (<see cref="CSharpIndexedBind"/>), so a process begun again makes the
    /// table with no record read.
    /// </summary>
    /// <param name="read">What the build tool said of the project.</param>
    /// <param name="writes">The files a build of it writes (<see cref="Writes(CSharpProjectRead, CSharpCompilations)"/>).</param>
    /// <param name="paths">How the tree's file system compares paths (<see cref="CSharpCompilations.Paths"/>).</param>
    public static CSharpWritersPart PartOf(CSharpProjectRead read, IEnumerable<string> writes, StringComparer paths)
    {
        ArgumentNullException.ThrowIfNull(read);
        ArgumentNullException.ThrowIfNull(writes);
        ArgumentNullException.ThrowIfNull(paths);

        IReadOnlyList<string> written = [.. writes];
        IReadOnlyList<string> unread = read.Why is { } why
            ? (written.Count > 0 ? [] : [$"it is not compiled: {why}"])
            : [.. read.Builds.Where(build => build.Why is not null && !Writes(build, null, paths).Any()).Select(build => $"its build for {build.TargetFramework} is not compiled: {build.Why}")];

        return new CSharpWritersPart(read.Project, written, unread.Count > 0 ? ReportText.Apart(unread) : null, [.. read.Builds.SelectMany(build => build.Copies)]);
    }

    /// <summary>
    /// The writers of the files <paramref name="parts"/> say each project's builds write and copy (<see cref="PartOf"/>): each
    /// file each writes, each copy, with the projects whose output it copies, at any remove (<see cref="Copied"/>), and each
    /// project that tells nothing a build of it writes - a step each project, file and copy.
    /// </summary>
    /// <param name="parts">What each project gives the table, once each.</param>
    /// <param name="paths">How the tree's file system compares paths (<see cref="CSharpCompilations.Paths"/>).</param>
    public static CSharpWriters FromParts(IEnumerable<CSharpWritersPart> parts, StringComparer paths)
    {
        ArgumentNullException.ThrowIfNull(parts);
        ArgumentNullException.ThrowIfNull(paths);

        var writers = new CSharpWriters(new CompilerWriters(paths));
        var copies = new Dictionary<string, List<string>>(paths);

        foreach (var part in parts)
        {
            Work.Step();

            foreach (var output in part.Writes)
            {
                Work.Step();
                var made = writers._at.TryGetValue(output, out var known) ? known : writers._at[output] = [];

                if (made is not [.., var last] || !paths.Equals(last.Project, part.Project))
                {
                    made.Add(new CompilerWritten(part.Project, output));
                }
            }

            if (part.Unwritten is { } why && writers._unwrittenWhy.TryAdd(part.Project, why))
            {
                writers._unwritten.Add(part.Project);
            }

            foreach (var copy in part.Copies)
            {
                Work.Step();
                (copies.TryGetValue(copy.Path, out var sources) ? sources : copies[copy.Path] = []).Add(copy.Source);
            }
        }

        writers.Copied(copies);
        return writers;
    }

    /// <summary>
    /// Adds each copy of <paramref name="copies"/> - each by its full path with the files it copies - with the projects that
    /// write the file it copies and that file: where that file is a copy too, those of what it copies, at any remove; copies
    /// that copy one another, each other's.
    /// </summary>
    private void Copied(Dictionary<string, List<string>> copies)
    {
        var reached = new Dictionary<string, List<CompilerWritten>>(Paths);
        var alike = new MadeComparer(Paths);

        // A set is told after every set it copies from, so what each of those comes to is known.
        foreach (var members in Components.Of(copies.Keys, path => copies.GetValueOrDefault(path) ?? [], Paths))
        {
            var among = members.ToHashSet(Paths);
            var seen = new HashSet<CompilerWritten>(alike);
            var made = new List<CompilerWritten>();

            foreach (var member in members)
            {
                Work.Step();
                Take(_at.GetValueOrDefault(member) ?? []);

                foreach (var source in (copies.GetValueOrDefault(member) ?? []).Where(source => !among.Contains(source)))
                {
                    Work.Step();
                    Take(reached[source]);
                }
            }

            foreach (var member in members)
            {
                reached[member] = made;
            }

            void Take(IEnumerable<CompilerWritten> from)
            {
                foreach (var each in from)
                {
                    Work.Step();

                    if (seen.Add(each))
                    {
                        made.Add(each);
                    }
                }
            }
        }

        foreach (var copy in copies.Keys)
        {
            Work.Step();
            _at[copy] = reached[copy];
        }
    }

    /// <summary>
    /// The full path of each file a build of <paramref name="read"/> writes as an assembly (<see cref="Writes(CSharpBuild?, CSharpCommandLineArguments?, StringComparer)"/>),
    /// once, in the order of its builds: what the build tool said, whether or not the project can be compiled.
    /// </summary>
    /// <param name="read">What the build tool said of a project.</param>
    /// <param name="compilations">Holds the reading's parsed command lines (<see cref="CSharpCompilations.CommandLines"/>).</param>
    public static IReadOnlyList<string> Writes(CSharpProjectRead read, CSharpCompilations compilations)
    {
        ArgumentNullException.ThrowIfNull(read);
        ArgumentNullException.ThrowIfNull(compilations);
        return [.. read.Builds.Zip(compilations.CommandLines(read), (build, line) => Writes(build, line, compilations.Paths)).SelectMany(writes => writes).Distinct(compilations.Paths)];
    }

    /// <summary>
    /// The full path of each file <paramref name="build"/> writes as an assembly, once: its assembly and its reference assembly
    /// as its build tool says (<see cref="CSharpBuild.Outputs"/>), and its command line's output where that line reads
    /// (<paramref name="line"/>) - each fully qualified; none of a build its project's reading holds none of.
    /// </summary>
    /// <param name="build">The build; null where its project was not read.</param>
    /// <param name="line">Its command line as the compiler's parser read it; null where none was read.</param>
    /// <param name="paths">How the tree's file system compares paths (<see cref="CSharpCompilations.Paths"/>): a file is named once.</param>
    public static IEnumerable<string> Writes(CSharpBuild? build, CSharpCommandLineArguments? line, StringComparer paths)
    {
        ArgumentNullException.ThrowIfNull(paths);

        var compiled = line is { OutputFileName: { Length: > 0 } file, OutputDirectory: { Length: > 0 } folder } && !line.Errors.Any(error => error.Severity == DiagnosticSeverity.Error)
            ? Path.Combine(folder, file)
            : null;

        return (build?.Outputs ?? []).Append(compiled).OfType<string>().Where(Path.IsPathFullyQualified).Select(output => Path.GetFullPath(output)).Distinct(paths);
    }

    /// <summary>
    /// The projects, by their full paths, a build of which writes the file at the full path <paramref name="path"/>, or the file
    /// it copies, at any remove, each once, in the order they were given; none where none does.
    /// </summary>
    /// <param name="path">A file's full path.</param>
    public IReadOnlyList<string> Writing(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        return _at.TryGetValue(path, out var made) ? [.. made.Select(each => each.Project).Distinct(Paths)] : [];
    }

    /// <summary>
    /// The files a build of <paramref name="project"/> writes that the file at the full path <paramref name="path"/> is or
    /// copies, at any remove, by their full paths: which build of the project it is the output of; none where it is none.
    /// </summary>
    /// <param name="path">A file's full path.</param>
    /// <param name="project">A project's full path.</param>
    public IReadOnlyList<string> Written(string path, string project)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(project);
        return _at.TryGetValue(path, out var made) ? [.. made.Where(each => Paths.Equals(each.Project, project)).Select(each => each.File)] : [];
    }

    /// <summary>
    /// The projects of the repository <paramref name="reference"/> is to, by their full paths: the one its build marks it with,
    /// else each a build of which writes the file it names, or the file it copies (<see cref="Writing"/>); none where it is to
    /// no project's output.
    /// </summary>
    /// <param name="reference">A reference a build resolved.</param>
    public IReadOnlyList<string> ProjectsOf(CSharpReference reference)
    {
        ArgumentNullException.ThrowIfNull(reference);
        return reference.Project is { } of ? [of] : Writing(reference.Path);
    }

    /// <summary>
    /// The projects, by their full paths, that may write the file <paramref name="reference"/> names, which no build is told
    /// to write: of one the build tool resolved by its path alone - marked with no project, from no package and not the
    /// framework's (<see cref="CSharpReference.Supplied"/>) - that no build writes or copies, each project that tells nothing
    /// a build of it writes (<see cref="MayWrite"/>); none of any other.
    /// </summary>
    /// <param name="reference">A reference a build resolved.</param>
    public IReadOnlyList<string> MayWrite(CSharpReference reference)
    {
        ArgumentNullException.ThrowIfNull(reference);
        return reference is { Project: null, Supplied: false } && !_at.ContainsKey(reference.Path) ? _unwritten : [];
    }

    /// <summary>
    /// Why a reference to <paramref name="path"/>, which no build of the repository tells it writes, is to nothing of
    /// <paramref name="project"/>, one that tells nothing a build of it writes: it may write it, with why of each build of it that does not
    /// read - the project's own why where it is not read.
    /// </summary>
    /// <param name="project">A project that tells nothing a build of it writes, by its full path.</param>
    /// <param name="path">The file the reference names, by its full path.</param>
    public string WhyMayWrite(string project, string path)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(path);
        return $"it may write '{path}', which none of its builds tells; {_unwrittenWhy[project]}";
    }

    /// <summary>
    /// Each assembly <paramref name="line"/>, the command line of <paramref name="build"/> of the project <paramref name="project"/>,
    /// references, in its order: the reference as the compiler's parser read it, the file's full path from the project's
    /// folder, what the build tool said of it - by that path, the first it says of it - and the projects of the repository it
    /// is to (<see cref="ProjectsOf"/>) - the one its build marks it with, else each a build of which writes that file or the
    /// file it copies. The one reading of what a build's reference is to, which the order projects are compiled in and what
    /// each reference of a compilation is to (<see cref="CSharpCompiling.ReferencesOf"/>) and the assemblies a file of it sees
    /// (<see cref="CodeGraphUnits.Sees"/>) are all made of. Each is read a step of its caller's.
    /// </summary>
    /// <param name="project">The project's file, by its full path.</param>
    /// <param name="build">The build, which marks a reference to a project's output with that project.</param>
    /// <param name="line">The build's command line as the compiler's parser read it.</param>
    public IReadOnlyList<(CommandLineReference Reference, string Path, CSharpReference? Said, IReadOnlyList<string> Projects)> ReferencesOf(string project, CSharpBuild build, CSharpCommandLineArguments line)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(build);
        ArgumentNullException.ThrowIfNull(line);

        var directory = Path.GetDirectoryName(project)!;
        var told = new Dictionary<string, CSharpReference>(Paths);

        foreach (var said in build.References)
        {
            Work.Step();
            told.TryAdd(Path.GetFullPath(said.Path, directory), said);
        }

        var references = new List<(CommandLineReference, string, CSharpReference?, IReadOnlyList<string>)>(line.MetadataReferences.Length);

        foreach (var reference in line.MetadataReferences)
        {
            var path = Path.GetFullPath(reference.Reference, directory);
            var said = told.TryGetValue(path, out var resolved) ? resolved with { Path = path } : null;
            references.Add((reference, path, said, ProjectsOf(said ?? new CSharpReference(path, null))));
        }

        return references;
    }

    /// <summary>Compares what builds write as the tree's file system compares paths.</summary>
    private sealed class MadeComparer(StringComparer paths) : IEqualityComparer<CompilerWritten>
    {
        public bool Equals(CompilerWritten x, CompilerWritten y) => paths.Equals(x.Project, y.Project) && paths.Equals(x.File, y.File);

        public int GetHashCode(CompilerWritten obj) => HashCode.Combine(paths.GetHashCode(obj.Project), paths.GetHashCode(obj.File));
    }
}

/// <summary>
/// A project of the repository a build references that its compilation is made without, and why: made by <see cref="Of"/> alone,
/// which says why as every tree says it, so no maker holds a reason that names a place of one tree's own.
/// </summary>
public sealed record CSharpUnreferenced
{
    private CSharpUnreferenced(string project, string why) => (Project, Why) = (project, why);

    /// <summary>The referenced project file's full path.</summary>
    public string Project { get; }

    /// <summary>Why no compilation of it stands for the file the reference names, as every tree says it (<see cref="CSharpCompilations.Said"/>).</summary>
    public string Why { get; }

    /// <summary>
    /// A reference to <paramref name="project"/> left out, with <paramref name="why"/> as every tree says it
    /// (<see cref="CSharpCompilations.Said"/>): the one maker of every reason a reference is to nothing with, a bind's
    /// (<see cref="CSharpCompiled.Unreferenced"/>, <see cref="CSharpReferenceTo.Unreferenced"/>) and what a project's generators
    /// ran without alike.
    /// </summary>
    /// <param name="project">The referenced project's full path.</param>
    /// <param name="why">Why the reference is to nothing, as it was made.</param>
    /// <param name="compilations">The compilations of the tree, which say it.</param>
    internal static CSharpUnreferenced Of(string project, string why, CSharpCompilations compilations) => new(project, compilations.Said(why));
}

/// <summary>
/// What a project gives the table of which project writes or copies each file (<see cref="CSharpWriters.PartOf"/>): kept in the
/// tree's index (<see cref="CSharpIndexedBind"/>), so the table is made again with no record read.
/// </summary>
/// <param name="Project">The project's file, by its full path.</param>
/// <param name="Writes">Each file a build of it writes as an assembly, by its full path, once, in the order of its builds.</param>
/// <param name="Unwritten">Why it tells nothing a build of it writes (<see cref="CSharpWriters.MayWrite"/>); null where it tells.</param>
/// <param name="Copies">Each copy a build of it makes of what it references, in the order of its builds.</param>
public sealed record CSharpWritersPart(string Project, IReadOnlyList<string> Writes, string? Unwritten, IReadOnlyList<CSharpCopy> Copies)
{
    /// <summary>What is wrong with it; null where nothing is.</summary>
    public string? Problem()
        => string.IsNullOrWhiteSpace(Project) ? "it names no project"
            : Writes is null || Copies is null || Writes.Any(string.IsNullOrWhiteSpace) || Copies.Any(copy => copy is null || string.IsNullOrWhiteSpace(copy.Path) || string.IsNullOrWhiteSpace(copy.Source)) ? "it misses a list"
            : null;
}

/// <summary>
/// What a project's builds give the repository's assemblies (<see cref="CSharpAssemblies.PartsOf"/>): kept in the tree's index
/// (<see cref="CSharpIndexedBind"/>), so they are made again with no command line parsed.
/// </summary>
/// <param name="Project">The project's file, by its full path.</param>
/// <param name="Path">The project's file, by its path from the tree's root with forward separators.</param>
/// <param name="Units">The assembly whose unit each build of it that reads tells (<see cref="CSharpUnits.AssemblyTold"/>), in order.</param>
public sealed record CSharpAssembliesPart(string Project, string Path, IReadOnlyList<string> Units)
{
    /// <summary>What is wrong with it; null where nothing is.</summary>
    public string? Problem()
        => string.IsNullOrWhiteSpace(Project) || string.IsNullOrWhiteSpace(Path) ? "it names no project"
            : Units is null || Units.Any(string.IsNullOrEmpty) ? "it misses a list"
            : null;
}
