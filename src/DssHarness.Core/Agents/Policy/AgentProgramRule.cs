using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Json;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;
using DssHarness.Core.Testing.Shards;

namespace DssHarness.Core.Agents.Policy;

/// <summary>The machine an agent's program is found and judged on.</summary>
/// <param name="Files">Its file system.</param>
/// <param name="Windows">Whether it is Windows.</param>
/// <param name="Path">The PATH the program is started with; null where none is set.</param>
/// <param name="Directory">Where the program starts, which a relative path is read from.</param>
/// <param name="IsExecutable">Whether a file is one this machine starts.</param>
/// <param name="AgentPlaces">Every place an agent's work can write, each as its links lead (<see cref="PathContainment.PlaceOf"/>).</param>
internal sealed record ProgramGround(IFileSystem Files, bool Windows, string? Path, string Directory, Func<string, bool> IsExecutable, IReadOnlyList<string> AgentPlaces)
{
    /// <summary>Whether a file only stands in the place of a program that is not installed (<see cref="Platform.IFilePermissions.StandsIn"/>); none does where nothing says so.</summary>
    public Func<string, bool> StandsIn { get; init; } = _ => false;

    /// <summary>Whether <paramref name="path"/> leads into a place an agent's work can write.</summary>
    /// <param name="path">A whole path.</param>
    /// <exception cref="UntoldPathException">Where it leads cannot be told past a place, which is named.</exception>
    public bool Agents(string path)
        => Holds(PathContainment.PlaceOf(Files, path));

    /// <summary>Whether <paramref name="place"/>, where a path leads, lies in a place an agent's work can write.</summary>
    /// <param name="place">The place.</param>
    public bool Holds(string place) => AgentPlaces.Any(each => PathContainment.IsInsideOrSame(each, place, PathCase.Compared));

    private readonly string? _downloads;

    /// <summary>Where every file fetched from the web is kept, as its links lead; null where none is.</summary>
    public string? Downloads
    {
        get => _downloads;
        init
        {
            _downloads = value;
            Places = value is null ? null : new AgentProgramPlaces(Files, Directory, value, Windows);
        }
    }

    /// <summary>Tells a word that names a place under <see cref="Downloads"/>; null where there is no such place.</summary>
    public AgentProgramPlaces? Places { get; private init; }

    /// <summary>The same machine, the program starting in <paramref name="directory"/>.</summary>
    /// <param name="directory">The directory, whole.</param>
    public ProgramGround In(string directory) => this with { Directory = directory, Downloads = Downloads };

    /// <summary>The file the call has the program's output written to, whole; null where its answer holds it.</summary>
    public string? Out { get; init; }

    /// <summary>What Windows' <c>npm.cmd</c> on the PATH would start - Node.js, and npm's own script -, which npm itself says; null where that is not known.</summary>
    public (string Node, string Script)? Npm { get; init; }

    /// <summary>The agent's own tree, as its links lead, whose programs its work built; null where it has none.</summary>
    public string? Tree { get; init; }

    /// <summary>Whether <paramref name="file"/>, whole, stands in the agent's own tree.</summary>
    /// <param name="file">The file, as its links lead.</param>
    public bool InTree(string file) => Tree is not null && PathContainment.IsInsideOrSame(Tree, file, PathCase.Compared);

    /// <summary>
    /// Whether <paramref name="path"/> is a script or a program of the agent's own: a file of its tree, that no package
    /// manager put there and that bears no known program's name.
    /// </summary>
    /// <param name="path">The path, as a call's word gives it.</param>
    /// <exception cref="UntoldPathException">Where it leads cannot be told past a place, which is named.</exception>
    public bool IsOwn(string path)
        => Places?.PlaceOf(path) is { } place && InTree(place) && Tree is { } tree && !AgentProgramData.IsInstalled(Files, tree, place) && !AgentProgramRule.IsNamedInATable(place)
            && Files.KindOf(place) == PathKind.File;

    /// <summary>Whether <paramref name="path"/>, whole, lies on a drive that is another machine's share, told by the drive alone; none does off Windows.</summary>
    /// <param name="path">The path.</param>
    public bool OnAShare(string path)
        => Windows && (PlatformPaths.NamesAShare(path) || (PlatformPaths.NamesADrive(path) && new DriveInfo(path[..1]).DriveType == DriveType.Network));
}

/// <summary>What a program an agent names comes to: the file it starts, or why it is not run - one or the other.</summary>
/// <param name="File">The file, whole; the script, where the call names a Windows batch file that starts one (<see cref="By"/>).</param>
/// <param name="Refusal">Why it is not run, as a clause.</param>
/// <param name="Missing">Whether it is refused for there being no such file, rather than for what it is.</param>
internal readonly record struct ProgramJudged(string? File, string? Refusal, bool Missing = false)
{
    /// <summary>
    /// How <see cref="File"/> is started where the call names a batch file a package manager wrote for it: Node.js, which runs it; the batch file, which is never started;
    /// and what that puts before <c>NODE_PATH</c>. Null where the file is started itself.
    /// </summary>
    public (string Node, string Batch, string? Modules)? By { get; init; }

    /// <summary>Whether the tool knows the program, and each its words have it start: one that does its own work, by its name, or one of the agent's own tree, which its work built. One it does not know is held by the isolation alone.</summary>
    public bool Known { get; init; }

    /// <summary>Why it is run inside the isolation alone though it is known, as a sentence; null where that is no matter.</summary>
    public string? Unheld { get; init; }

    /// <summary>Where among the call's arguments stand those that are code written out for it, or for a program they have it start (<see cref="ProgramTable.TextsAt"/>): run as a script of the agent's is, and no path. Null where none of these programs is one the table knows to take code so.</summary>
    public IReadOnlySet<int>? Texts { get; init; }

    /// <summary>The option that names a file of code to the last program whose code written out is judged as any word is, and how such a file's name ends (<see cref="ProgramRow.CodeFile"/>); null where the call starts none.</summary>
    public (string Option, string Ending)? CodeFile { get; init; }

    /// <summary>What keeps it from code of packages no agent wrote where no isolation holds it: words, an environment and what the answer says; null where nothing need.</summary>
    public PackageHooks? Kept { get; init; }
}

/// <summary>
/// The one judgment of the program an agent's <c>run_program</c> or <c>run_programs</c> call names: one program, never a
/// shell. Read by its name, by the table of programs (<see cref="ProgramTable"/>), and by the file it is: a shell is
/// refused; so is a batch file, which Windows starts through cmd.exe, whose grammar reads the agent's words - but one a package
/// manager wrote for a script of Node.js's, which is started itself (<see cref="NodeShims"/>); a script a
/// shell runs that lies where an agent's work can write, for an agent could have written it - one installed elsewhere, a
/// version manager's <c>python</c> or <c>mvn</c>, is run, its words reaching it as they are; a file that is no program of
/// this system's own form and has no line to say what runs it; a program
/// that only starts another its words name (env, xargs, sudo, docker) or hands its words to a shell (watch, ssh), for the
/// call names that program itself; a verb or an option that may start one its words do not tell (npm run, sort
/// --compress-program) - one they tell (uv run pytest) is judged as the one the call names is; and git and this tool, which have tools of their own. A link is judged as the file it
/// leads to. A program that runs code of its own language (python, node) or the project's work (dotnet, pytest) is run.
/// </summary>
/// <remarks>
/// It cannot be complete, and no list could: a shell copied under another name, or one a program starts by itself, is not
/// told here. What holds those is the isolation the program runs in, never this list.
/// </remarks>
internal static class AgentProgramRule
{
    /// <summary>The rule a refused program is recorded by.</summary>
    public const string Rule = "one program, never a shell";

    /// <summary>How much of a file's start is read for its first line, past the 256 bytes Linux reads of one and the 512 macOS does.</summary>
    private const int HeadLength = 4096;

    /// <summary>The table's rows of shells and command interpreters for command lines, each by its first name.</summary>
    internal static readonly IReadOnlyList<string> Shells = ["sh", "fish", "nu", "cmd", "pwsh"];

    /// <summary>The table's rows of programs that run code of a language of their own, each by its first name: run, whatever code their words hold.</summary>
    internal static readonly IReadOnlyList<string> Languages =
    [
        "python", "py", "node", "deno", "bun", "perl", "ruby", "php", "R", "lua", "julia", "tclsh", "expect", "awk", "sed", "groovy",
        "elixir", "erl", "escript", "ghc", "racket", "guile", "sbcl", "gdb", "lldb", "vim", "emacs", "pydoc", "java",
    ];

    /// <summary>The table's rows of programs that do a project's work - its packages, builds and tests - each by its first name: run, but with a word that names a shell or hands a command.</summary>
    internal static readonly IReadOnlyList<string> ProjectTools =
    [
        "bunx", "dotnet", "uv", "poetry", "conda", "gem", "composer", "cmake", "ctest", "dart", "flutter", "jest", "vitest", "pytest",
        "mvn", "gradle", "npx", "pnpm", "yarn", "pixi", "go", "cargo", "nix",
    ];

    /// <summary>The table's rows of programs that search files and start another only where an option of theirs names it, each by its first name.</summary>
    internal static readonly IReadOnlyList<string> Finders = ["find", "fd"];

    private static readonly HashSet<ProgramRow> FinderRows = Of(Finders);
    private static readonly HashSet<ProgramRow> ShellRows = Of(Shells);
    private static readonly HashSet<ProgramRow> LanguageRows = Of(Languages);
    private static readonly HashSet<ProgramRow> ProjectRows = Of(ProjectTools);

    private static HashSet<ProgramRow> Of(IReadOnlyList<string> names)
        => new(names.Select(name => ProgramTable.RowOf(name) ?? throw new InvalidOperationException($"the table of programs holds no '{name}'")), ReferenceEqualityComparer.Instance);

    /// <summary>The file <paramref name="program"/> starts with <paramref name="arguments"/>, or why it is not run.</summary>
    /// <param name="program">The program as the call names it.</param>
    /// <param name="arguments">Its arguments.</param>
    /// <param name="ground">The machine it is found on.</param>
    /// <exception cref="UntoldPathException">Where the file leads cannot be told past a place, which is named.</exception>
    public static ProgramJudged Judge(string program, IReadOnlyList<string> arguments, ProgramGround ground)
    {
        ArgumentNullException.ThrowIfNull(program);
        ArgumentNullException.ThrowIfNull(arguments);
        ArgumentNullException.ThrowIfNull(ground);

        // The PATH the program is given holds no place an agent's work can write, so no file put there is ever found by a name.
        ground = ground with { Path = PathOutside(ground) };
        IReadOnlyList<string> words = [program, .. arguments];
        var called = program;
        var said = string.Empty;
        string? file = null;
        (string Node, string Batch, string? Modules)? by = null;
        var known = true;
        var judgedBefore = new HashSet<(string Called, string? KeptIn)>();

        string? unheld = null;
        PackageHooks? kept = null;
        var npmRead = 1;
        HashSet<int>? texts = null;
        (string Option, string Ending)? codeFile = null;

        // Each program the words have another start is judged as the one the call names is: uv run pytest, npx eslint.
        for (ProgramStarted? started = null; ;)
        {
            // One that starts another is the same program however often a chain names it: its file is looked at once.
            var again = judgedBefore.Add((called, started?.KeptIn)) ? null : AgentProgramStarts.In(AgentProgramStarts.Plain(called), words, ground.Windows);
            var looked = again?.Program is null;
            var judged = looked ? One(called, words, ground, started) : new ProgramJudged(null, null) { Known = true };

            if (judged.Refusal is { } refused)
            {
                return judged with { Refusal = said + refused, Missing = judged.Missing && started is null };
            }

            by ??= file is null ? judged.By : null;
            file ??= judged.File;
            known &= judged.Known;

            var next = looked ? Start(called, judged.File, words, ground) : again;

            if (next is not null && ProgramTable.IsNamed(called, "pipenv") && Configured(ground, "Pipfile", "[scripts", nearest: true) is { } pipfile)
            {
                return new(null, $"{said}'{called}' {Starts(next)}: '{pipfile}' names scripts of its own");
            }

            // npm's exec takes npm's options from behind the program it starts too, up to a --: each word looked at once, however often a chain names npm.
            if (next is not null && ProgramTable.IsNamed(called, "npm"))
            {
                var before = arguments.Count + 1 - words.Count;
                var (option, end) = AgentCommandWords.OfNpm(words, Math.Max(1, npmRead - before), words.Count);

                if (option is not null)
                {
                    return new(null, $"{said}'{called}' {Starts(AgentProgramStarts.Untold(option))}");
                }

                npmRead = before + end;
            }

            var (name, own) = Read(called, judged.File, ground);

            // A program's own words are the last of the call's: one it was given otherwise is none of them.
            var row = own ? null : ProgramTable.RowOf(name);
            var written = row is null ? null : ProgramTable.TextsOf(row, name);
            texts ??= written is null ? null : [];
            codeFile = row?.CodeFile ?? codeFile;

            foreach (var text in written is null ? [] : ProgramTable.TextsAt(row!, written, next is null ? words : [.. words.Take(next.At)]))
            {
                if (arguments.Count - words.Count + text is var at and >= 0 && arguments[at] == words[text])
                {
                    texts!.Add(at);
                }
            }

            if (AgentProgramStarts.FileOrScript(name, words) is { } script && !IsFile(ground, script))
            {
                return new(null, $"{said}'{called}' {Starts(AgentProgramStarts.Untold(script))}");
            }

            var fetched = AgentProgramData.Of(name, own, next is null ? words : [.. words.Take(next.At)], next is not null, ground);

            if (fetched.Refusal is { } given)
            {
                return new(null, $"{said}'{called}' {given}");
            }

            var hooks = AgentProgramStarts.HooksOf(name, next is null ? words : [.. words.Take(next.At)], started is null, () => ProgramTable.IsNamed(name, "composer") ? ComposerVersion(judged.File, ground.Files) : NpmVersion(judged.File, ground.Files), setting => DenoSettings(ground, words, setting), () => NpmsPlace(ground), () => NpmrcOutside(ground), () => NpmrcNamed(ground, static name => name is "cache" or "logs-dir") is not null, () => ComposersPlace(ground));

            if (hooks is { Everywhere: true, Unheld: { } everywhere })
            {
                return new(null, $"{said}'{called}' is refused: {everywhere}");
            }

            unheld ??= fetched.Unheld ?? judged.Unheld ?? hooks?.Unheld
                ?? (hooks?.Set == AgentProgramStarts.BundleOff && Configured(ground, Path.Combine(".bundle", "config"), "BUNDLE_AUTO_INSTALL", nearest: false) is { } installing ? $"'{installing}' has it install what is missing, which may run code of packages" : null);
            kept = kept?.With(hooks) ?? hooks;

            if (next is null)
            {
                return new(file, null) { By = by, Known = known, Unheld = unheld, Kept = unheld is null ? kept : null, Texts = texts, CodeFile = codeFile };
            }

            started = next;
            said = said.Length > 0 ? said : $"'{program}' starts another program by its word '{started.By}': ";
            called = started.Program!;
            words = started.Words;
        }
    }

    /// <summary>
    /// The version of the npm that <paramref name="file"/>, npm's or npx's, is of, as the <c>package.json</c> of its own package says it, where its
    /// links lead: nothing is started. Null where that is no npm's - a version manager's own program among them, which picks one as it runs.
    /// </summary>
    /// <param name="file">The file started; null where none was found.</param>
    /// <param name="files">Where it is read.</param>
    internal static string? NpmVersion(string? file, IFileSystem files)
    {
        if (file is null || Path.GetDirectoryName(Path.GetDirectoryName(files.ResolveLinks(file))) is not { } package || Path.Combine(package, "package.json") is var said && files.KindOf(said) != PathKind.File)
        {
            return null;
        }

        try
        {
            return JsonDepth.ParseNode(files.ReadAllText(said)) is JsonObject about && about["name"] is JsonValue name && name.TryGetValue<string>(out var named) && named == "npm"
                && about["version"] is JsonValue version && version.TryGetValue<string>(out var text) ? text : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// The version of the composer <paramref name="file"/> is, as the source of its own class says it: composer comes as one file, whose
    /// sources stand in it as they are, or as a Linux distribution's package, which keeps them in the <c>share/php</c> beside the directory of its programs.
    /// Null where none is said there.
    /// </summary>
    /// <param name="file">The file started; null where none was found.</param>
    /// <param name="files">Where it is read.</param>
    internal static string? ComposerVersion(string? file, IFileSystem files)
    {
        if (file is null)
        {
            return null;
        }

        var real = files.ResolveLinks(file);
        var packaged = Path.GetDirectoryName(Path.GetDirectoryName(real)) is { } above ? Path.Combine(above, "share", "php", "Composer", "Composer.php") : null;

        return Said(files.ReadAllText(real)) ?? (packaged is not null && files.KindOf(packaged) == PathKind.File ? Said(files.ReadAllText(packaged)) : null);

        // The declaration alone: the class's own notes give examples of it.
        static string? Said(string text)
        {
            const string Declared = "const VERSION = '";
            var within = false;

            foreach (var line in text.AsSpan().EnumerateLines())
            {
                var words = line.Trim();

                if (!within)
                {
                    within = words is "class Composer" or "class Composer extends PartialComposer";
                    continue;
                }

                words = words.StartsWith("public ") ? words["public ".Length..] : words;

                if (words.StartsWith(Declared) && words[Declared.Length..] is var rest && rest.IndexOf('\'') is var end and > 0)
                {
                    return rest[..end].ToString();
                }
            }

            return null;
        }
    }

    /// <summary>
    /// The name a program's words are read by - the one it is called with, or its file's where an agent could have given that
    /// one - and whether it is the agent's own: a program or a script of its tree, that no package manager put there.
    /// </summary>
    private static (string Name, bool Own) Read(string called, string? file, ProgramGround ground)
    {
        if (file is null || !ground.Agents(file))
        {
            return (called, false);
        }

        var real = ground.Files.ResolveLinks(file);

        return (real, ground.InTree(real) && !AgentProgramData.IsInstalled(ground.Files, ground.Tree!, real) && !IsNamedInATable(real));
    }

    /// <summary>Whether <paramref name="place"/> may be asked for: it lies on this machine's own drives, or on the share the program itself starts on, whose files the tree's are.</summary>
    private static bool IsAsked(ProgramGround ground, string place)
        => !ground.OnAShare(place) || string.Equals(Path.GetPathRoot(place), Path.GetPathRoot(ground.Directory), StringComparison.OrdinalIgnoreCase);

    /// <summary>Where the system opens <paramref name="path"/>, named where the program starts, its links followed; null where it is no path, or lies on another machine or leads to one, which is asked for nothing.</summary>
    private static string? Place(ProgramGround ground, string path)
        => path.Length > 0 && IsAsked(ground, path) && AgentProgramPlaces.Opened(ground.Files, ground.Directory, path) is { } place && IsAsked(ground, place) ? place : null;

    /// <summary>
    /// Whether <paramref name="path"/>, a folder a call has its program start in or a project's file has composer write in, is one of the agent's own tree, there or not yet, and none of what was fetched: where the system
    /// opens it, and where it leads with each <c>..</c> taken off its text, for a program may read it so. One a program would read as another - a <c>${NAME}</c> of its environment, what it takes off the ends
    /// (<see cref="Runtime.ConfinedPaths.IsReadAsGiven"/>) - is none.
    /// </summary>
    /// <param name="ground">The machine.</param>
    /// <param name="path">The folder.</param>
    internal static bool IsOwnFolder(ProgramGround ground, string path)
        => Runtime.ConfinedPaths.Misspelled(path, ground.Windows) is null && Runtime.ConfinedPaths.IsReadAsGiven(path) && !path.Contains("${", StringComparison.Ordinal)
            && new[] { path, Path.GetFullPath(path, Stands(ground)) }.All(spelt => Place(ground, spelt) is { } place && ground.InTree(place) && ground.Places?.Leads(place) != true);

    /// <summary>
    /// Where npm works by itself: the nearest folder at or above where it starts that has a <c>package.json</c> or a <c>node_modules</c>, and in its place the folder above that one whose <c>package.json</c> has it among its
    /// <c>workspaces</c>. Above: that nearest one, where it is not the one npm starts in. Apart: whether that one may lie above the agent's tree (<see cref="NpmWorkspaces.MayLeave"/>), so npm is to be told to look for none
    /// (<see cref="AgentProgramStarts.NpmApart"/>), which only a word does, not its environment; one of the tree is the project's own.
    /// </summary>
    internal static (string? Above, bool Apart) NpmsPlace(ProgramGround ground)
    {
        var stands = Stands(ground);

        for (var directory = stands; directory is not null; directory = Path.GetDirectoryName(directory))
        {
            if (IsFile(ground, Path.Combine(directory, "package.json")) || (Place(ground, Path.Combine(directory, "node_modules")) is { } modules && ground.Files.KindOf(modules) == PathKind.Directory))
            {
                return directory != stands ? (directory, false)
                    : (null, NpmWorkspaces.MayLeave(new RunnerTree(ground.Files, stands, new ProjectScripts()), above => !(Place(ground, above) is { } place && ground.InTree(place))));
            }
        }

        return default;
    }

    /// <summary>
    /// The setting of an <c>.npmrc</c> in the directories of the tree at and above where npm starts, that npm's environment cannot overrule and that may have it write outside
    /// the tree, as a clause; null where none does: a <c>workspace</c>, which may be a folder outside, another file of settings, which may name one, and a name not made of the letters npm's own settings and a registry's are named by, which npm may read as another: by a quote, an escape, a <c>${NAME}</c>, or the <c>;</c> or <c>#</c> that ends it.
    /// </summary>
    private static string? NpmrcOutside(ProgramGround ground)
        => NpmrcNamed(ground, static name => name is "" or "workspace" or "userconfig" or "globalconfig" || !name.All(static letter => char.IsAsciiLetterOrDigit(letter) || letter is '-' or '_' or '.' or ':' or '/' or '@' or '%' or '~'));

    /// <summary>
    /// The first setting <paramref name="asks"/> takes by its name, a list's without its brackets, of an <c>.npmrc</c> in the directories of the tree at and above where npm starts, as a clause that names the
    /// file; one that is not read is said so. Null where there is none.
    /// </summary>
    private static string? NpmrcNamed(ProgramGround ground, Func<string, bool> asks)
    {
        var asked = Above(Stands(ground)).TakeWhile(directory => Place(ground, directory) is { } place && ground.InTree(place));
        string? met = null;

        foreach (var file in asked.Select(folder => Path.Combine(folder, ".npmrc")))
        {
            if (Holds(ground, file, text => (met = text.Split('\r', '\n').Select(static line => line.Split('=')[0].Trim()).FirstOrDefault(Asked)) is not null) == true)
            {
                return $"'{file}' {(met is null ? "is not read" : $"sets '{ReportText.Printable(met)}'")}";
            }
        }

        return null;

        bool Asked(string name)
        {
            var plain = name.EndsWith("[]", StringComparison.Ordinal) ? name[..^2] : name;

            return name is not ("" or [';' or '#', ..]) && asks(plain);
        }

        static IEnumerable<string> Above(string directory)
        {
            for (var at = directory; at is not null; at = Path.GetDirectoryName(at))
            {
                yield return at;
            }
        }
    }

    /// <summary>
    /// Why composer may write outside the agent's tree by a directory the <c>composer.json</c> where it starts names - where its packages, their programs or what it keeps go; null where each is of the tree, or
    /// none is named. Composer would take the first two from its environment, but a value put there would move a project's own; so what the file says is looked at.
    /// </summary>
    /// <param name="ground">The machine.</param>
    private static string? ComposersPlace(ProgramGround ground)
    {
        const string Own = "{$vendor-dir}";
        var file = Path.Combine(ground.Directory, "composer.json");

        if (Place(ground, file) is not { } place)
        {
            return $"where '{file}' leads cannot be asked, and it may name a directory outside what your work may write";
        }

        if (ground.Files.KindOf(place) != PathKind.File)
        {
            return null;
        }

        try
        {
            // One that says a name twice is not read, for which of the two composer takes is its reader's own.
            if ((JsonDepth.ParseNode(ground.Files.ReadAllText(place), JsonDepth.Document with { AllowDuplicateProperties = false }) as JsonObject)?["config"] is not JsonObject config)
            {
                return null;
            }

            var vendor = config["vendor-dir"] is JsonValue named && named.TryGetValue<string>(out var said) ? said : "vendor";

            foreach (var (name, given) in config.Where(static setting => setting.Key.EndsWith("-dir", StringComparison.Ordinal) || setting.Key == "home"))
            {
                // A value composer reads a variable, a home or another setting in is told by none of its text.
                if (given is not JsonValue single || !single.TryGetValue<string>(out var text) || text.Replace(Own, vendor, StringComparison.Ordinal) is not { } value
                    || value.AsSpan().ContainsAny("${") || value is ['%' or '~', ..] || !Runtime.ConfinedPaths.IsReadAsGiven(value) || !IsOwnFolder(ground, Path.Combine(ground.Directory, value)))
                {
                    return $"'{file}' has '{name}' name {ReportText.Printable(given?.ToText() ?? "null")}, which is not told to lie in what your work may write: name a directory of your own tree by its path";
                }
            }
        }
        catch (JsonException unread)
        {
            return $"'{file}' does not read, and may name a directory outside what your work may write: {ReportText.Sentence(unread.Message)}";
        }

        return null;
    }

    /// <summary>Whether a file stands where <paramref name="path"/> leads, as a program that opens it finds one.</summary>
    private static bool IsFile(ProgramGround ground, string path) => Place(ground, path) is { } place && ground.Files.KindOf(place) == PathKind.File;

    /// <summary>
    /// Whether the file of settings at <paramref name="file"/> is one whose text <paramref name="holding"/> takes; null where there is none. One that leads to another machine is asked for nothing
    /// and taken as one, for the program reads it.
    /// </summary>
    private static bool? Holds(ProgramGround ground, string file, Func<string, bool> holding)
        => AgentProgramPlaces.Opened(ground.Files, ground.Directory, file) is not { } place ? null
            : !IsAsked(ground, place) ? true
            : ground.Files.KindOf(place) == PathKind.File ? holding(ground.Files.ReadAllText(place))
            : null;

    /// <summary>
    /// Where a program that is started finds itself, and looks above for its settings: off Windows the system tells it the directory with every link followed, so what lies above
    /// a link's own spelling is not read and what lies above the place it leads to is.
    /// </summary>
    private static string Stands(ProgramGround ground) => ground.Windows ? ground.Directory : PathContainment.PlaceOf(ground.Files, ground.Directory);

    /// <summary>
    /// The file <paramref name="name"/> above where the program starts that holds <paramref name="setting"/>: the nearest one alone (<paramref name="nearest"/>), as pipenv finds its
    /// Pipfile, or any, for bundler reads the one beside its Gemfile, wherever that is; null where none does.
    /// </summary>
    private static string? Configured(ProgramGround ground, string name, string setting, bool nearest)
    {
        for (var directory = Stands(ground); directory is not null; directory = Path.GetDirectoryName(directory))
        {
            var file = Path.Combine(directory, name);

            if (Holds(ground, file, text => text.Contains(setting, StringComparison.Ordinal)) is { } held && (held || nearest))
            {
                return held ? file : null;
            }
        }

        return null;
    }

    /// <summary>
    /// The file of deno's settings that holds <paramref name="setting"/>, above where the program starts or above a file or a directory <paramref name="words"/> name, where deno looks for
    /// it, as its path is spelt and where that leads; null where none does. One that writes a letter by its number may hold any. Each directory is looked in once.
    /// </summary>
    private static string? DenoSettings(ProgramGround ground, IReadOnlyList<string> words, string setting)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var stands = Stands(ground);
        var named = words.Skip(1).Select(word => word.StartsWith('-') ? word[(word.IndexOf('=', StringComparison.Ordinal) is var equals and > 0 ? equals + 1 : word.Length)..] : word)
            .SelectMany(word => Place(ground, word) is { } place ? new[] { Path.GetFullPath(word, stands), place } : []);

        foreach (var start in named.Prepend(stands))
        {
            for (var directory = start; directory is not null && seen.Add(directory); directory = Path.GetDirectoryName(directory))
            {
                foreach (var file in new[] { "deno.json", "deno.jsonc" }.Select(name => Path.Combine(directory, name)))
                {
                    if (Holds(ground, file, text => text.Contains(setting, StringComparison.Ordinal) || text.Contains("\\u", StringComparison.Ordinal)) == true)
                    {
                        return file;
                    }
                }
            }
        }

        return null;
    }

    /// <summary>The program <paramref name="words"/> have the one judged start, read by the name it is called with, then by its file's; null where they start none.</summary>
    private static ProgramStarted? Start(string called, string? file, IReadOnlyList<string> words, ProgramGround ground)
        => AgentProgramStarts.In(AgentProgramStarts.Plain(called), words, ground.Windows)
            ?? (file is not null && ground.Files.ResolveLinks(file) is var real && !IsShim(called, real)
                ? AgentProgramStarts.In(AgentProgramStarts.Plain(real), words, ground.Windows)
                : null);

    /// <summary>
    /// The file <paramref name="program"/> starts with <paramref name="words"/>, or why it is not run, but for a program its
    /// words tell it starts. Where another starts it (<paramref name="by"/>), it is looked for where that one keeps the project's first,
    /// and one found nowhere is judged by its name alone, for what starts it may fetch it.
    /// </summary>
    private static ProgramJudged One(string program, IReadOnlyList<string> words, ProgramGround ground, ProgramStarted? by)
    {
        if (string.IsNullOrWhiteSpace(program) || program.Any(char.IsControl))
        {
            return new(null, "program names none: give a name found on the PATH, or a path", Missing: true);
        }

        if (Runtime.ConfinedPaths.Misspelled(program, ground.Windows) is { } misspelled)
        {
            return new(null, $"'{program}' {misspelled}");
        }

        // What it is by its name is said first, so a shell this machine has not is refused as a shell.
        if (ByName(program, words, ground.Windows) is { } named)
        {
            return new(null, $"'{program}' {named}");
        }

        // Where a path leads is told before anything there is opened, so no share is ever asked for a file.
        if (ProcessRunner.IsPath(program) && Elsewhere(Path.GetFullPath(program, ground.Directory), ground) is { } elsewhere)
        {
            return new(null, $"'{program}' {elsewhere}");
        }

        var there = KeptFile(program, by?.KeptIn, ground) ?? FileOf(program, ground);

        // A batch file is found by no name without its end, so it is looked for by it.
        var batch = !ground.Windows ? null : there is null ? FileOf(program + ".cmd", ground) ?? FileOf(program + ".bat", ground) : BatchFiles.Is(there) ? there : null;

        // Another program would start the batch file itself, by cmd.exe: only what this tool starts is the script in its place.
        if (batch is not null && by is null && OfNode(program, batch, words, ground) is { } script)
        {
            return script;
        }

        if (there is not { } file)
        {
            return batch is not null ? new(null, $"'{program}' {Batch(batch)}")
                : by is null && StandIn(program, ground) is { } standIn ? new(null, $"there is no program '{program}': {standIn}", Missing: true)
                : ProcessRunner.IsPath(program) ? new(null, $"there is no program at '{program}'", Missing: true)
                : by is not null ? new(null, null) { Known = IsKnown(program) }
                : new(null, $"there is no program '{program}' on the PATH, whose directories an agent's work can write are passed over: name one there by its path", Missing: true);
        }

        if (ByFile(file, words, ground, out var runner, out var unheld) is { } refused)
        {
            return new(null, $"'{program}' {refused}");
        }

        // A name says what a file is only where no agent could have given it; a script is no more known than what runs it. One a package
        // manager put in the tree is known by the link it put there as well (.bin/eslint, of eslint.js): what runs it runs any script.
        var real = ground.Files.ResolveLinks(file);
        var known = runner is null
            ? IsKnownFile(file, ground) || (!ground.Agents(file) && IsKnown(program))
            : IsKnownFile(runner, ground) && (IsKnown(real) || (ground.InTree(real) && (!AgentProgramData.IsInstalled(ground.Files, ground.Tree!, real) || IsKnown(file))));

        return new(file, null) { Known = known, Unheld = unheld };
    }

    /// <summary>
    /// The script the batch file <paramref name="batch"/> starts with Node.js, as a package manager wrote it, or why that is not run: judged as the link of the same name is on Linux and
    /// macOS, and started by the Node.js beside the batch file, or on the PATH - never one an agent's work can write. Null where it is no such file, or what it starts is not there,
    /// so that the batch file is judged as any is.
    /// </summary>
    private static ProgramJudged? OfNode(string program, string batch, IReadOnlyList<string> words, ProgramGround ground)
    {
        if (Elsewhere(batch, ground) is not null || ground.Places?.Leads(ground.Files.ResolveLinks(batch)) == true)
        {
            return null;
        }

        string? node;
        string script;
        string? modules = null;

        if (ground.Npm is { } npm && !ProcessRunner.IsPath(program) && ProgramTable.IsNamed(program, "npm"))
        {
            // Its version is read beside it, so one an agent could have written is no npm.
            if (ground.Agents(npm.Script))
            {
                return null;
            }

            (node, script) = npm;
        }
        else if (NodeShims.Read(batch, ground.Files.ReadAllText(batch)) is { } shim)
        {
            var beside = Path.Combine(Path.GetDirectoryName(batch)!, "node.exe");
            node = ground.IsExecutable(beside) && !ground.Agents(beside) ? beside : FileOf("node", ground);
            (script, modules) = shim;
        }
        else
        {
            return null;
        }

        // Where Node.js is told to look is told of no place on a share either, as no word of a call's is.
        if (node is null || BatchFiles.Is(node) || Elsewhere(node, ground) is not null || modules?.Split(';').Any(ground.OnAShare) == true)
        {
            return null;
        }

        if (Elsewhere(script, ground) is { } elsewhere)
        {
            return new(null, $"'{program}' {elsewhere}");
        }

        if (ground.Files.KindOf(script) != PathKind.File)
        {
            return null;
        }

        var real = ground.Files.ResolveLinks(script);

        if (ground.Places?.Leads(real) == true)
        {
            return new(null, $"'{program}' is '{real}', which was fetched from the web and is data, never run");
        }

        if (ByTarget(batch, real, words, ground.Windows) is { } refused)
        {
            return new(null, $"'{program}' is '{real}', which {refused}");
        }

        // As a link of node_modules/.bin is: known by the name it was put there under, for what runs it runs any script.
        var known = !ground.Agents(batch) ? IsKnown(program)
            : IsKnown(real) || (ground.InTree(real) && (!AgentProgramData.IsInstalled(ground.Files, ground.Tree!, real) || IsKnown(batch)));

        return new(script, null) { By = (node, batch, modules), Known = known };
    }

    /// <summary>Whether the file at <paramref name="path"/> is a program that does its own work, by its name, or one the agent's work built in its tree, in this system's own form.</summary>
    private static bool IsKnownFile(string path, ProgramGround ground)
    {
        var real = ground.Files.ResolveLinks(path);

        return IsKnown(real) || (!ground.Agents(path) && IsKnown(path))
            || (ground.InTree(real) && !AgentProgramData.IsInstalled(ground.Files, ground.Tree!, real)
                && (!ground.Windows || Path.GetExtension(real).ToUpperInvariant() is ".EXE" or ".COM"));
    }

    /// <summary>
    /// The program <paramref name="name"/>, no path, that stands in <paramref name="keptIn"/> of the nearest directory above
    /// where the program starts, up to the agent's tree; null where none does.
    /// </summary>
    private static string? KeptFile(string name, string? keptIn, ProgramGround ground)
    {
        if (keptIn is null || ground.Tree is not { } tree || ProcessRunner.IsPath(name))
        {
            return null;
        }

        for (var directory = PathContainment.PlaceOf(ground.Files, ground.Directory); PathContainment.IsInsideOrSame(tree, directory, PathCase.Compared); directory = Path.GetDirectoryName(directory)!)
        {
            foreach (var place in new[] { keptIn, Path.Combine(keptIn, ground.Windows ? "Scripts" : "bin") })
            {
                if (FileOf(Path.Combine(directory, place, name), ground) is { } found)
                {
                    return found;
                }
            }

            if (Path.GetDirectoryName(directory) is null)
            {
                break;
            }
        }

        return null;
    }

    /// <summary>
    /// Why the file <paramref name="file"/>, whose own name was judged already, is not run: by the name of the file its links
    /// - or a Windows short name - lead to, then, off Windows, by what its first line has run it - and that file by its own,
    /// each file looked at once. <paramref name="runner"/> is the program that runs it in the end, where it is a script an
    /// agent's work can write; null where it is not. <paramref name="unheld"/> is why that one, given the line's words alone,
    /// is run under isolation only; null where it is run without.
    /// </summary>
    private static string? ByFile(string file, IReadOnlyList<string> words, ProgramGround ground, out string? runner, out string? unheld)
    {
        runner = null;
        unheld = null;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var said = string.Empty;

        for (var at = file; ;)
        {
            if (Elsewhere(at, ground) is { } elsewhere)
            {
                return said + elsewhere;
            }

            var led = StartedAt(ground, at);
            var real = ground.Windows && ProgramTable.ShortNamed(led) ? ground.Files.FinalPathAt(led) : led;

            if (ground.Places?.Holds(real) == true)
            {
                return $"{said}is '{real}', which was fetched from the web and is data, never run";
            }

            if (new[] { at, real }.FirstOrDefault(each => BatchFiles.Is(WindowsNames.Trimmed(Path.GetFileName(each)))) is { } batch)
            {
                return said + Batch(batch);
            }

            if (ByTarget(at, real, words, ground.Windows) is { } refused)
            {
                return $"{said}is '{real}', which {refused}";
            }

            if (ground.Windows)
            {
                return null;
            }

            if (!seen.Add(real))
            {
                return $"{said}is a script whose first line leads back to itself";
            }

            // One that does not read refuses the call, said by its one asker with why.
            var interpreter = Interpreter(ground.Files, real, out var native);

            if (native)
            {
                return null;
            }

            if (interpreter is null)
            {
                return $"{said}is '{real}', which is no program of this system's own form and has no #! line to say what runs it, so a shell would";
            }

            // An installed script's words reach it one by one, and no agent wrote it: what it then does is its own.
            if (!ground.Agents(real))
            {
                return null;
            }

            said = $"is the script '{real}', whose first line has '{interpreter}' run it, and that ";

            if (Started(interpreter) is not { Count: > 0 } line)
            {
                return $"is the script '{real}', whose first line has '{interpreter}' run it, and what that starts cannot be told: name the program that runs it, with the script among its arguments";
            }

            if (ground.Places is { } places && line.Skip(1).FirstOrDefault(places.Named) is { } fetched)
            {
                return $"{said}is given '{fetched}', which was fetched from the web and is data, never run";
            }

            // It is judged with every word it is given, the script and the call's own among them, as a program the call names is.
            words = [.. line, real, .. words.Skip(1)];

            if (IsShell(line[0]))
            {
                return $"{said}is a shell, and it lies where an agent's work can write: run a runner config.json declares with {AgentLegCalls.RunRunnerToolName}, or name the program the script starts";
            }

            if ((ByName(line[0], words, ground.Windows) ?? (AgentProgramStarts.In(AgentProgramStarts.Plain(line[0]), words, ground.Windows) is { } starting ? Starts(starting) : null)) is { } runs)
            {
                return said + runs;
            }

            // It is started by the system with the line's words alone, so what is given a program the call names is not given this one.
            unheld ??= AgentProgramStarts.HooksOf(line[0], words, called: false, () => null, setting => DenoSettings(ground, words, setting))?.Unheld;

            if (FileOf(line[0], ground) is not { } found)
            {
                return $"is the script '{real}', whose first line has '{interpreter}' run it, which is not there";
            }

            at = found;
            runner = found;
        }
    }

    /// <summary>
    /// The program a <c>#!</c> line starts, with its words: the line's own, or, where it names env, what env starts - its
    /// <c>-S</c> parted as env parts it, joined to the option or not. None where that cannot be told: another option of
    /// env's, a variable it sets, which may be the PATH, or a quote, a <c>\</c> or a <c>$</c> env would read.
    /// </summary>
    private static IReadOnlyList<string> Started(string line)
    {
        var words = line.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);

        if (words.Length == 0 || !ProgramTable.IsNamed(AgentProgramStarts.Plain(words[0]), "env"))
        {
            return words;
        }

        const string Long = "--split-string";
        IReadOnlyList<string> rest = words is [_, var first, ..]
            ? first is "-S" or Long ? words[2..]
                : first.StartsWith("-S", StringComparison.Ordinal) ? [first[2..], .. words[2..]]
                : first.StartsWith(Long + "=", StringComparison.Ordinal) ? [first[(Long.Length + 1)..], .. words[2..]]
                : words[1..]
            : [];

        return rest is [var program, ..] && !program.StartsWith('-') && !program.Contains('=', StringComparison.Ordinal) && !rest.Any(word => word.AsSpan().ContainsAny("'\"\\$#"))
            ? rest
            : [];
    }

    /// <summary>
    /// Why the file at <paramref name="path"/> is started from nowhere on this machine's own drives: by where its links
    /// lead, told by their text, before the file is opened. So is an app execution alias (<see cref="StartedAt"/>), by the program it names;
    /// one where an agent's work can write is refused whatever it names, for the system puts none there and an agent alone would have. Null where it is, and off Windows.
    /// </summary>
    private static string? Elsewhere(string path, ProgramGround ground)
    {
        if (!ground.Windows)
        {
            return null;
        }

        if (ground.OnAShare(path))
        {
            return $"lies on a share, '{path}', and an agent's program is started from this machine's own drives alone";
        }

        var led = ground.Files.ResolveLinks(path);

        if (!ground.OnAShare(led) && (ground.InTree(led) || ground.Holds(led)) && ground.Files.AliasTargetOf(led) is { } named)
        {
            return $"is an app execution alias of Windows that starts '{named}', and lies where an agent's work can write, where Windows puts none: name the program itself";
        }

        var real = StartedAt(ground, led);

        return ground.OnAShare(real) ? $"leads to a share, '{real}', and an agent's program is started from this machine's own drives alone"
            : Runtime.ConfinedPaths.Misspelled(real, windows: true) is { } misspelled ? $"leads to '{real}', which {misspelled}"
            : null;
    }

    /// <summary>The file that is started where <paramref name="path"/> is, whole: where its links lead, and on Windows on through an app execution alias to the program it names (<see cref="AgentProgramPlaces.Started"/>).</summary>
    private static string StartedAt(ProgramGround ground, string path)
        => ground.Files.ResolveLinks(path) is var led && ground.Windows ? AgentProgramPlaces.Started(ground.Files, led, ground.OnAShare) : led;

    /// <summary>Whether a table of programs holds <paramref name="name"/>, whatever it does.</summary>
    /// <param name="name">The program, by its name or a path.</param>
    internal static bool IsNamedInATable(string name) => ProgramTable.RowOf(name) is not null || AgentProgramStarts.IsEveryday(AgentProgramStarts.Plain(name));

    /// <summary>Whether <paramref name="name"/> is a program that does its own work: a row of the table's, or an everyday one.</summary>
    private static bool IsKnown(string name)
        => AgentProgramStarts.IsEveryday(AgentProgramStarts.Plain(name))
            || (ProgramTable.RowOf(name) is { } row && (row.Role == ProgramRole.OptionCode || LanguageRows.Contains(row) || ProjectRows.Contains(row) || FinderRows.Contains(row)));

    /// <summary>What a refusal of a shell says, after what is one.</summary>
    private const string Shell = "is a shell, and no agent's call runs one: name the program it would run, with its arguments";

    /// <summary>What a refusal of a batch file says, after the program's name.</summary>
    private static string Batch(string file)
        => $"is the batch file '{file}', which Windows starts through cmd.exe, a shell: name the program it starts, or run a runner config.json declares with {AgentLegCalls.RunRunnerToolName}";

    /// <summary>What a refusal of a program whose words start one they do not tell says, after its name.</summary>
    private static string Starts(ProgramStarted starting)
        => $"starts, or may start, another program by its word '{starting.By}', and which cannot be told from the call: name that program itself, or run a runner config.json declares with {AgentLegCalls.RunRunnerToolName}";

    /// <summary>What a refusal of a program that starts another says, after its name.</summary>
    private const string Launcher = "starts another program or hands its words to a shell, and a call runs one program: name that program itself";

    /// <summary>
    /// The PATH a program is found on and given: <paramref name="ground"/>'s, without each directory that lies where an
    /// agent's work can write - the directory the program starts in among them, which an entry that is no whole path is read
    /// from - and each whose place cannot be told, which this account may not look into, so nothing an agent put there comes
    /// before the system's; each entry looked at once.
    /// </summary>
    /// <param name="ground">The machine.</param>
    public static string? PathOutside(ProgramGround ground)
    {
        ArgumentNullException.ThrowIfNull(ground);

        return ground.Path is null
            ? null
            : string.Join(Path.PathSeparator, ProcessRunner.WholeDirectories(ground.Path, () => ground.Directory)
                .Where(entry => entry.Whole is { } whole && !ground.OnAShare(whole) && Told(whole))
                .Select(entry => entry.Entry));

        bool Told(string directory)
        {
            try
            {
                return PathContainment.PlaceOrSpelling(ground.Files, directory) is { Why: null } place && !ground.Holds(place.Text);
            }
            catch (Exception unread) when (KnownCauses.FileFailure(unread))
            {
                return false;
            }
        }
    }

    /// <summary>Whether <paramref name="word"/> names a shell.</summary>
    internal static bool IsShell(string word) => ProgramTable.RowOf(word) is { } row && ShellRows.Contains(row);

    /// <summary>Whether a line of <paramref name="words"/>, a program and its words, starts one that is refused by its name and its words, link by link of a chain.</summary>
    /// <param name="words">The program and its words.</param>
    /// <param name="windows">Whether it is started on Windows.</param>
    internal static bool IsRefusedByName(IReadOnlyList<string> words, bool windows)
    {
        while (ByName(words[0], words, windows) is null)
        {
            if (AgentProgramStarts.In(AgentProgramStarts.Plain(words[0]), words, windows) is not { Program: not null } next)
            {
                return false;
            }

            words = next.Words;
        }

        return true;
    }

    /// <summary>Why the program <paramref name="name"/> names is not run with <paramref name="words"/>, by its name; null where its name does not say.</summary>
    private static string? ByName(string name, IReadOnlyList<string> words, bool windows)
    {
        if (Itself(name) is { } itself)
        {
            return itself;
        }

        name = AgentProgramStarts.Plain(name);

        // A program its words tell is judged itself, as one the call names is.
        if (AgentProgramStarts.In(name, words, windows) is { } starting)
        {
            return starting.Program is null ? Starts(starting) : null;
        }

        if (ProgramTable.RowOf(name) is not { } row || LanguageRows.Contains(row) || ReferenceEquals(row, ProgramTable.BatchFile))
        {
            // A batch file is said with its file's place, once it is found.
            return null;
        }

        if (row.Role == ProgramRole.OptionCode || ProjectRows.Contains(row))
        {
            return ProgramTable.HandsCode(row, words) is { } handing ? $"is handed a command to run by its word '{handing}', and a call runs one program: name that program itself"
                : ProjectRows.Contains(row) && words.Skip(1).FirstOrDefault(word => !ProcessRunner.IsPath(word) && IsShell(word)) is { } shell
                    ? $"is given '{shell}', which {Shell}"
                : null;
        }

        return FinderRows.Contains(row) ? OfFinder(row, words) : Launcher;
    }

    /// <summary>The programs that do what the name they are started by says - a version manager's shim, a box of applets: started by another name, that name alone is read.</summary>
    internal static readonly IReadOnlyList<string> Shims = ["busybox", "toybox", "corepack", "rustup", "volta", "mise"];

    /// <summary>
    /// Why the file <paramref name="real"/>, which <paramref name="called"/> leads to, is not run with <paramref name="words"/>:
    /// by its own name, read as the name the call gives is - but one of the <see cref="Shims"/> started by another name.
    /// </summary>
    private static string? ByTarget(string called, string real, IReadOnlyList<string> words, bool windows)
        => Itself(real) ?? (IsShim(called, real) ? null : ByName(real, words, windows));

    /// <summary>Whether <paramref name="real"/> is one of the <see cref="Shims"/>, started by another name, <paramref name="called"/>.</summary>
    private static bool IsShim(string called, string real) => Shims.Any(shim => ProgramTable.IsNamed(real, shim) && !ProgramTable.IsNamed(called, shim));

    /// <summary>Why a program that searches files is not run with <paramref name="words"/>: an option of theirs has it start another; null where none does.</summary>
    private static string? OfFinder(ProgramRow row, IReadOnlyList<string> words)
    {
        _ = ProgramTable.DirectoryOf(row, words, out var begins);

        return begins is { Read: true, Begin: null } ? null : Launcher;
    }

    /// <summary>Why <paramref name="name"/> is never run whatever its words: a shell, git or this tool.</summary>
    private static string? Itself(string name)
    {
        if (IsShell(name))
        {
            return Shell;
        }

        if (ToolRunners.NamesThisTool(name))
        {
            return $"is this tool, whose verbs {Runtime.AgentTools.HarnessRead} runs and whose legs {AgentLegCalls.Named} run";
        }

        return ProgramTable.IsNamed(name, "git") || ProgramTable.Name(name).StartsWith("git-", StringComparison.OrdinalIgnoreCase)
            ? $"is git, whose history {Runtime.AgentTools.GitHistory} reads, and the harness commits your work itself"
            : null;
    }

    /// <summary>What stands in the place of <paramref name="program"/>, which was not found, as <see cref="Platform.IFilePermissions.StandIn"/> says it; null where nothing does.</summary>
    private static string? StandIn(string program, ProgramGround ground)
        => FileOf(program, ground with { IsExecutable = ground.StandsIn }) is { } at ? Platform.IFilePermissions.StandIn(at) : null;

    /// <summary>The file a process started where the program starts finds for <paramref name="program"/>; null where there is none.</summary>
    private static string? FileOf(string program, ProgramGround ground)
    {
        try
        {
            if (!ProcessRunner.IsPath(program))
            {
                return ProcessRunner.ProgramOnPath([program], ground.Path, ground.Windows, ground.IsExecutable, () => ground.Directory);
            }

            var file = ProcessRunner.ProgramAtPath(Path.Combine(ground.Directory, program), ground.Windows);

            return ground.IsExecutable(file) ? file : null;
        }
        catch (Exception unnamed) when (unnamed is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }

    /// <summary>
    /// What the first line of <paramref name="file"/> has run it, past its <c>#!</c>; null where it has none.
    /// <paramref name="native"/> says it is a program of this system's own form - ELF, or macOS' Mach-O - which nothing else runs.
    /// </summary>
    private static string? Interpreter(IFileSystem files, string file, out bool native)
    {
        using var stream = files.OpenRead(file);
        var head = new byte[HeadLength];
        var read = stream.ReadAtLeast(head, HeadLength, throwOnEndOfStream: false);
        var start = head.AsSpan(0, read);

        native = start is [0x7F, (byte)'E', (byte)'L', (byte)'F', ..]
            or [0xFE, 0xED, 0xFA, 0xCE or 0xCF, ..]
            or [0xCE or 0xCF, 0xFA, 0xED, 0xFE, ..]
            or [0xCA, 0xFE, 0xBA, 0xBE or 0xBF, ..];

        if (start is not [(byte)'#', (byte)'!', ..])
        {
            return null;
        }

        var line = start[2..];
        var end = line.IndexOf((byte)'\n');

        // As the system takes it: a blank and a tab alone are taken off, and any other character is one of the name of the file it opens.
        return Encoding.UTF8.GetString(end < 0 ? line : line[..end]).Trim(' ', '\t');
    }
}
