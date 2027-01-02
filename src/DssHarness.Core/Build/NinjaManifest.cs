using System.Runtime.InteropServices;
using System.Text;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;

namespace DssHarness.Core.Build;

/// <summary>How a ninja manifest says one output is built.</summary>
/// <param name="Rule">The rule that builds it.</param>
/// <param name="Outputs">Every path its build line produces, the implicit ones too.</param>
/// <param name="Inputs">
/// Every path a change to which rebuilds it: its explicit inputs, then its implicit ones. What it is
/// only ordered after, or validated by, never rebuilds it, and is left out.
/// </param>
/// <param name="Source">Its first explicit input, the source a compile rule compiles; <see langword="null"/> when it has none.</param>
/// <param name="Deps">
/// How the edge records its dependencies - <c>gcc</c> or <c>msvc</c> - as ninja reads its <c>deps</c>:
/// the build line's own binding, else its rule's, else its file's; <see langword="null"/> when none says.
/// </param>
/// <param name="Command">
/// The command it runs, as ninja evaluates it for this build line, followed by what its response file
/// holds where its rule writes one; empty for a phony.
/// </param>
public sealed record NinjaEdge(
    string Rule,
    IReadOnlyList<string> Outputs,
    IReadOnlyList<string> Inputs,
    string? Source,
    string? Deps,
    string Command)
{
    /// <summary>
    /// What ninja prints of the edge on its status line, as it evaluates the edge's <c>description</c> - else its command,
    /// where the description is empty; empty for a phony.
    /// </summary>
    public string Description { get; init; } = string.Empty;

    /// <summary>
    /// Whether the edge runs in ninja's <c>console</c> pool, whose output reaches the terminal as it runs, so ninja prints
    /// its status line as it starts and what it says of a failure after everything it printed.
    /// </summary>
    public bool Console { get; init; }

    /// <summary>What it is only ordered after, or is validated by: built with it, and none of what rebuilds it.</summary>
    public IReadOnlyList<string> OrderedAfter { get; init; } = [];
}

/// <summary>
/// What a ninja build directory's manifest declares about how each output is built, read the way
/// ninja reads it: <c>build.ninja</c> and every file it includes, with ninja's escapes undone and its
/// variables evaluated.
/// </summary>
/// <remarks>
/// <para>
/// Across the files, because CMake writes its rules to <c>CMakeFiles/rules.ninja</c> and only includes
/// that file from <c>build.ninja</c>: read alone, <c>build.ninja</c> never says how any object records
/// its dependencies. A file an <c>include</c> names shares the scope it is included into; one a
/// <c>subninja</c> names sees the rules and variables declared before it, and its own are its own.
/// Every path is read from the build directory, as ninja run there reads it, and a file read once is
/// not read again.
/// </para>
/// <para>
/// With the escapes undone, because a path in a build line is spelled with them: CMake names a
/// source by its absolute path, so on Windows its drive's colon arrives as <c>$:</c> and a space in
/// it as <c>$ </c>, and read raw <c>C$:\src\main.c</c> is no file at all. A line ending in an
/// unescaped <c>$</c> continues on the next.
/// </para>
/// <para>
/// With the variables evaluated when ninja evaluates them: a path, a file's own binding and a build
/// line's binding as they are read, in the file's scope; a rule's binding - its command among them -
/// for each build line once every file is read, where <c>$in</c> and <c>$out</c> are the line's own
/// explicit paths and the line's own binding outranks its rule's, which outranks its file's. So the
/// options a compile was given are read from the command it ran: CMake's rule adds <c>/TP</c> to
/// every C++ compile, and each build line's <c>FLAGS</c> the header it force-includes with <c>/FI</c>.
/// </para>
/// </remarks>
public sealed class NinjaManifest
{
    private readonly Dictionary<string, NinjaEdge> _edges = new(StringComparer.Ordinal);

    /// <summary>Each build line's edge, once, in the order the lines were read.</summary>
    private readonly List<NinjaEdge> _lines = [];

    /// <summary>The build lines read, each with what it is evaluated with once every file is read.</summary>
    private readonly List<(BuildStatement Line, Rule? Rule, Dictionary<string, string> Bindings, Scope Scope)> _read = [];

    private readonly List<(string File, string Why)> _passedOver = [];
    private readonly List<(string File, Exception Raised)> _unread = [];

    private NinjaManifest()
    {
    }

    /// <summary>
    /// Reads the manifest <paramref name="buildDirectory"/> holds, its paths put in a command as ninja run on
    /// <paramref name="system"/> puts them (<see cref="Quoted"/>).
    /// </summary>
    /// <param name="fileSystem">Reads the files.</param>
    /// <param name="buildDirectory">The directory ninja runs in, whose manifest (<see cref="FileIn"/>) is read first.</param>
    /// <param name="system">
    /// The system ninja runs the build on, as the platform seam says it (<see cref="IHostPlatform.Current"/>): the build runs
    /// where this tool runs, which reads its manifest where it lies. Asked of the caller, never of the process itself, so
    /// whoever reads a manifest says the system its commands are read for.
    /// </param>
    /// <param name="like">A directory whose build says which manifest is read, where this one is configured alone and never built; null of one that is.</param>
    /// <remarks>
    /// A file the manifest names that is not there, or cannot be read, is passed over: what it would
    /// have declared is simply not known, and no object it would have said how to build is excused.
    /// Each is named in <see cref="PassedOver"/>.
    /// </remarks>
    public static NinjaManifest Read(IFileSystem fileSystem, string buildDirectory, PlatformId system, string? like = null)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentException.ThrowIfNullOrWhiteSpace(buildDirectory);

        return ReadFrom(fileSystem, buildDirectory, FileIn(fileSystem, like ?? buildDirectory), system);
    }

    /// <summary>The manifest <paramref name="file"/> of <paramref name="buildDirectory"/>, read as <see cref="Read"/> reads the one that is built.</summary>
    private static NinjaManifest ReadFrom(IFileSystem fileSystem, string buildDirectory, string file, PlatformId system)
    {
        var windows = system == PlatformId.Windows;
        var manifest = new NinjaManifest();
        var read = new HashSet<string>(StringComparer.Ordinal);

        manifest.ReadFile(fileSystem, buildDirectory, file, new Scope(null), read);

        // A rule's bindings are evaluated when the build runs, so against every file's final values.
        foreach (var (line, rule, bindings, scope) in manifest._read)
        {
            var edge = Edge(line, rule, bindings, scope, windows);

            manifest._lines.Add(edge);

            foreach (var output in line.Outputs)
            {
                manifest._edges[Normalize(output)] = edge;
            }
        }

        return manifest;
    }

    /// <summary>
    /// The manifest the build of <paramref name="buildDirectory"/> runs, by its name there: <c>build.ninja</c>, or with Ninja Multi-Config, which writes one for each configuration beside it, that of the one built there
    /// (<see cref="CMakeCache.BuiltIn"/>), as <c>cmake --build --config</c> chooses it.
    /// </summary>
    /// <param name="fileSystem">Reads what the directory was configured with.</param>
    /// <param name="buildDirectory">The directory ninja runs in.</param>
    internal static string FileIn(IFileSystem fileSystem, string buildDirectory)
        => CMakeCache.BuiltIn(fileSystem, buildDirectory) is { } built && fileSystem.IsFileOrUnlooked(Path.Combine(buildDirectory, FileOf(built)))
            ? FileOf(built)
            : NinjaDependencyCheck.ManifestFileName;

    /// <summary>The manifest Ninja Multi-Config writes for <paramref name="configuration"/> alone, by its name in the build directory.</summary>
    internal static string FileOf(string configuration) => $"build-{configuration}.ninja";

    /// <summary>Each file a line of the manifest <paramref name="file"/> of <paramref name="buildDirectory"/> makes, whole: none of what a phony one stands for.</summary>
    /// <param name="fileSystem">Reads it.</param>
    /// <param name="buildDirectory">The directory ninja runs in.</param>
    /// <param name="file">The manifest, by its name there (<see cref="FileOf"/>).</param>
    /// <param name="system">The system ninja runs the build on.</param>
    /// <exception cref="IOException">A file of it was not read.</exception>
    internal static IEnumerable<string> MadeBy(IFileSystem fileSystem, string buildDirectory, string file, PlatformId system)
    {
        var manifest = ReadFrom(fileSystem, buildDirectory, file, system);

        return manifest.PassedOver.FirstOrDefault() is { File: { } passed } over
            ? throw new IOException($"'{passed}', which ninja reads, {over.Why}")
            : Work.Each(manifest._lines).Where(edge => edge.Rule != PhonyRule).SelectMany(edge => edge.Outputs).Select(IncludeSearch.WholeFrom(buildDirectory)).OfType<string>();
    }

    /// <summary>What has ninja read the manifest <see cref="FileIn"/> names: nothing where it is the one ninja reads unasked.</summary>
    /// <param name="fileSystem">Reads what the directory was configured with.</param>
    /// <param name="buildDirectory">The directory ninja runs in.</param>
    internal static IReadOnlyList<string> Given(IFileSystem fileSystem, string buildDirectory)
        => FileIn(fileSystem, buildDirectory) is var name && name == NinjaDependencyCheck.ManifestFileName ? [] : ["-f", name];

    /// <summary>What <paramref name="directory"/> is built by: ninja's manifest, or, where CMake generated makefiles there and none, what those say in its words (<see cref="MakeCompiles.EdgesIn"/>).</summary>
    /// <param name="fileSystem">Reads it.</param>
    /// <param name="directory">The build directory, whole.</param>
    /// <param name="system">The system it is built on.</param>
    /// <param name="like">A directory whose build says which manifest is read, where this one is configured alone and never built; null of one that is.</param>
    /// <exception cref="IOException">What CMake generated for make could not be read, or is not as it is known to be.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not read it.</exception>
    internal static NinjaManifest Of(IFileSystem fileSystem, string directory, PlatformId system, string? like = null)
    {
        if (fileSystem.IsFileOrUnlooked(Path.Combine(directory, NinjaDependencyCheck.ManifestFileName)) || !fileSystem.IsFileOrUnlooked(MakeCompiles.TargetsOf(directory)))
        {
            return Read(fileSystem, directory, system, like);
        }

        return Of(MakeCompiles.EdgesIn(fileSystem, directory));
    }

    /// <summary>A manifest of <paramref name="edges"/> alone.</summary>
    /// <param name="edges">Its steps.</param>
    internal static NinjaManifest Of(IReadOnlyList<NinjaEdge> edges)
    {
        var manifest = new NinjaManifest();

        foreach (var edge in Work.Each(edges))
        {
            manifest._lines.Add(edge);

            foreach (var output in edge.Outputs)
            {
                manifest._edges[Normalize(output)] = edge;
            }
        }

        return manifest;
    }

    /// <summary>Each step it declares, but for one that only names others.</summary>
    /// <param name="buildDirectory">The directory ninja runs in, whole.</param>
    /// <exception cref="IOException">What it declares could not all be read.</exception>
    internal IReadOnlyList<BuildStep> StepsIn(string buildDirectory)
    {
        const string RunsCMake = "RERUN_CMAKE";

        var whole = IncludeSearch.WholeFrom(buildDirectory);

        return PassedOver is [var (file, why), ..]
            ? throw new IOException($"'{file}', which ninja reads, {why}", Unread.FirstOrDefault(unread => unread.File == file).Raised)
            : [.. Edges
                .Where(edge => edge.Rule != PhonyRule)
                .Select(edge => new BuildStep(
                    [.. edge.Outputs.Select(whole).OfType<string>()],
                    [.. edge.Inputs.Select(whole).OfType<string>()],
                    edge.Rule == RunsCMake))];
    }

    /// <summary>
    /// How <paramref name="output"/> is built, or <see langword="null"/> where no build line produces
    /// it. Two spellings of one path find the same build line, as ninja reads them as one node.
    /// </summary>
    /// <param name="output">The output, relative to the build directory.</param>
    public NinjaEdge? EdgeFor(string output)
    {
        ArgumentNullException.ThrowIfNull(output);

        return _edges.GetValueOrDefault(Normalize(output));
    }

    /// <summary>
    /// Each file the manifest was to be read from and was not, as the manifest names it, with why: <c>build.ninja</c>
    /// itself, or a file it includes, that is not there or could not be read. What such a file would have declared is not
    /// known, so a reader to whom not knowing is no answer - one that reads what a build builds, and would take a rule
    /// never read for a target never built - asks here first.
    /// </summary>
    public IReadOnlyList<(string File, string Why)> PassedOver => _passedOver;

    /// <summary>
    /// Each file of <see cref="PassedOver"/> that is there, or may be, and the disk would not give - another program's hold, a
    /// right this account lacks, a look the system would not answer - with what the read raised: a file failure the harness
    /// met, kept for its reader to end in its own code, never taken for a file that is not there.
    /// </summary>
    public IReadOnlyList<(string File, Exception Raised)> Unread => _unread;

    /// <summary>Every path a build line produces, as ninja canonicalizes it, the implicit outputs too.</summary>
    public IReadOnlyCollection<string> Outputs => _edges.Keys;

    /// <summary>
    /// The build lines that build <paramref name="outputs"/>, and every build line building what they read, however far
    /// back - what a change reaching any of them can rebuild on the way to those outputs - each once, in the order first
    /// reached. What a line is only ordered after is not followed unless <paramref name="ordered"/>: it never rebuilds the
    /// line, as <see cref="NinjaEdge.Inputs"/> says, and is built with it.
    /// </summary>
    /// <param name="outputs">The outputs, each relative to the build directory, a target's phony name among them.</param>
    /// <param name="ordered">Whether what is built with each of them is asked for, and not what rebuilds it.</param>
    public IReadOnlyList<NinjaEdge> Closure(IEnumerable<string> outputs, bool ordered = false)
    {
        ArgumentNullException.ThrowIfNull(outputs);

        var seen = new HashSet<NinjaEdge>(ReferenceEqualityComparer.Instance);
        var closure = new List<NinjaEdge>();
        var pending = new Stack<string>(outputs.Reverse());

        while (pending.TryPop(out var output))
        {
            if (EdgeFor(output) is not { } edge || !seen.Add(edge))
            {
                continue;
            }

            closure.Add(edge);

            foreach (var input in (ordered ? edge.Inputs.Concat(edge.OrderedAfter) : edge.Inputs).Reverse())
            {
                pending.Push(input);
            }
        }

        return closure;
    }

    /// <summary>
    /// The file <paramref name="target"/> builds: the first output of the build line that builds it, reached through each
    /// phony line standing for exactly one other path - as CMake names a target by its own name and builds its file
    /// elsewhere, <c>build fixture: phony bin/fixture.exe</c>. <see langword="null"/> where no build line produces it, or a
    /// phony line stands for several paths, or for one nothing builds.
    /// </summary>
    /// <param name="target">The target, as <c>--target</c> names it, or a path relative to the build directory.</param>
    public string? ArtifactOf(string target)
    {
        ArgumentNullException.ThrowIfNull(target);

        var edge = EdgeFor(target);

        // Bounded, so phony lines naming each other - which ninja refuses as a cycle - lead nowhere.
        for (var hops = 0; edge is { Rule: PhonyRule } && hops <= _edges.Count; hops++)
        {
            edge = edge.Inputs.Count == 1 ? EdgeFor(edge.Inputs[0]) : null;
        }

        return edge is { Rule: not PhonyRule, Outputs.Count: > 0 } ? edge.Outputs[0] : null;
    }

    /// <summary>The rule ninja builds nothing by: a line under it only stands for what it reads.</summary>
    public const string PhonyRule = "phony";

    /// <summary>The pool ninja gives the terminal to while an edge in it runs.</summary>
    public const string ConsolePool = "console";

    /// <summary>
    /// Every build line the manifest declares, once each, in the order read: as each was read, and not told from the others
    /// by what it holds, which a command that makes many files says all of in its description.
    /// </summary>
    public IEnumerable<NinjaEdge> Edges => _lines;

    /// <summary>
    /// A path as ninja canonicalizes it: one kind of separator - <c>ninja -t deps</c> spells with
    /// forward slashes what the manifest holds with backslashes - and no <c>.</c> component, doubled
    /// separator or <c>..</c> that follows a name, save the pair a network path opens with, which
    /// ninja on Windows keeps. CMake declares a precompiled header's <c>.pch</c> as
    /// <c>CMakeFiles\t.dir\.\\cmake_pch.c.pch</c>, and every unit built from it names it without them.
    /// </summary>
    internal static string Normalize(string path)
    {
        var components = new List<string>();

        foreach (var component in SpeltPath.WindowsForward(path).Split('/'))
        {
            if (component is "" or ".")
            {
                continue;
            }

            if (component == ".." && components.Count > 0 && components[^1] != "..")
            {
                components.RemoveAt(components.Count - 1);
                continue;
            }

            components.Add(component);
        }

        var canonical = string.Join('/', components);

        return path.Length > 1 && path[0] is '/' or '\\' && path[1] is '/' or '\\' ? "//" + canonical
            : path.StartsWith('/') || path.StartsWith('\\') ? "/" + canonical
            : canonical;
    }

    /// <summary>
    /// <paramref name="text"/> as ninja evaluates it: <c>$$</c>, <c>$ </c> and <c>$:</c> undone, and
    /// <c>$name</c> and <c>${name}</c> replaced by what <paramref name="variable"/> gives for the name.
    /// </summary>
    internal static string Evaluate(string text, Func<string, string> variable)
    {
        var evaluated = new List<char>(text.Length);
        var at = 0;

        while (ToTheNextName(text, ref at, evaluated) is { } name)
        {
            evaluated.AddRange(variable(name).AsSpan());
        }

        return new string(CollectionsMarshal.AsSpan(evaluated));
    }

    /// <summary>
    /// Adds <paramref name="text"/> from <paramref name="at"/> to <paramref name="evaluated"/>, its escapes undone, up to the next
    /// variable it names, and answers that name, <paramref name="at"/> after it; <see langword="null"/> where it names no more.
    /// </summary>
    private static string? ToTheNextName(string text, ref int at, List<char> evaluated)
    {
        for (var index = at; index < text.Length; index++)
        {
            if (text[index] != '$' || index + 1 == text.Length)
            {
                evaluated.Add(text[index]);
                continue;
            }

            var next = text[++index];
            var end = next == '{' ? text.IndexOf('}', index + 1) : -1;

            if (next is '$' or ' ' or ':')
            {
                evaluated.Add(next);
            }
            else if (end > 0)
            {
                at = end + 1;
                return text[(index + 1)..end];
            }
            else if (IsVariableCharacter(next))
            {
                var start = index;

                while (index + 1 < text.Length && IsVariableCharacter(text[index + 1]))
                {
                    index++;
                }

                at = index + 1;
                return text[start..at];
            }
            else
            {
                evaluated.Add('$');
                evaluated.Add(next);
            }
        }

        at = text.Length;
        return null;
    }

    /// <summary>Whether <paramref name="character"/> may be part of a name ninja reads after a bare <c>$</c>.</summary>
    private static bool IsVariableCharacter(char character) => char.IsAsciiLetterOrDigit(character) || character is '_' or '-';

    /// <summary>
    /// The edge <paramref name="line"/> declares, its variables looked up as ninja looks them up for it:
    /// <c>$in</c>, <c>$in_newline</c> and <c>$out</c> the line's own explicit paths, each quoted alike, then the line's
    /// bindings, then its rule's - evaluated for it, a rule binding naming itself evaluating to nothing - then its file's. A
    /// line with no bindings of its own has its file's in their place, so what its file itself binds comes before its rule's,
    /// as ninja 1.13.1 reads it (<c>ManifestParser::ParseEdge</c>, <c>BindingEnv::LookupWithFallback</c>).
    /// </summary>
    /// <remarks>
    /// The rule's bindings a variable comes to are read on a stack of their own, each once however many others name it, what it
    /// wrote copied where it is named again: work linear in the bindings and the text they make. Bindings that name one another
    /// in a ring, which ninja refuses to evaluate, end where one still open is named.
    /// </remarks>
    private static NinjaEdge Edge(BuildStatement line, Rule? rule, Dictionary<string, string> bindings, Scope scope, bool windows)
    {
        string Variable(string name)
        {
            var evaluated = new List<char>();

            // What each of the rule's bindings read so far wrote, as its place in the text; nothing while it is still open.
            var wrote = new Dictionary<string, (int Start, int Length)>(StringComparer.Ordinal);
            var open = new Stack<(string Name, string Text, int At, int Start)>();

            Add(name);

            while (open.TryPop(out var binding))
            {
                // One step for each part of a binding between the names it holds.
                Work.Step();

                if (ToTheNextName(binding.Text, ref binding.At, evaluated) is not { } named)
                {
                    wrote[binding.Name] = (binding.Start, evaluated.Count - binding.Start);
                    continue;
                }

                open.Push(binding);
                Add(named);
            }

            return new string(CollectionsMarshal.AsSpan(evaluated));

            void Add(string named)
            {
                if (wrote.TryGetValue(named, out var written))
                {
                    evaluated.AddRange(CollectionsMarshal.AsSpan(evaluated).Slice(written.Start, written.Length));
                }
                else if (Given(named) is { } given)
                {
                    evaluated.AddRange(given.AsSpan());
                }
                else if (rule is not null && rule.Bindings.TryGetValue(named, out var unevaluated))
                {
                    wrote[named] = default;
                    open.Push((named, unevaluated, 0, evaluated.Count));
                }
                else
                {
                    evaluated.AddRange(scope.Variable(named).AsSpan());
                }
            }
        }

        // What the line itself gives a name, before its rule does.
        string? Given(string name) => name switch
        {
            "in" => string.Join(' ', line.Inputs.Take(line.ExplicitInputs).Select(path => Quoted(path, windows))),
            "in_newline" => string.Join('\n', line.Inputs.Take(line.ExplicitInputs).Select(path => Quoted(path, windows))),
            "out" => string.Join(' ', line.Outputs.Take(line.ExplicitOutputs).Select(path => Quoted(path, windows))),
            _ => (bindings.Count > 0 ? bindings : scope.Variables).GetValueOrDefault(name),
        };

        var deps = Variable("deps");
        var command = Variable("command");
        var response = Variable("rspfile_content");
        var description = Variable("description");

        return new NinjaEdge(
            line.Rule,
            line.Outputs,
            line.Inputs,
            line.Source,
            deps.Length > 0 ? deps : null,
            response.Length > 0 ? command + " " + response : command)
        {
            Description = description.Length > 0 ? description : command,
            Console = Variable("pool") == ConsolePool,
            OrderedAfter = line.OrderedAfter,
        };
    }

    /// <summary>
    /// A path as ninja puts it in a command for <c>$in</c>, <c>$in_newline</c> or <c>$out</c> (its <c>GetWin32EscapedString</c>
    /// and <c>GetShellEscapedString</c>). On Windows, as it is unless a space or a double quote is in it, then in double quotes,
    /// each double quote in it after a backslash, and the backslashes before one, and those at its end, doubled. On another system,
    /// as it is where every character is a letter, a digit or one of <c>_+-./</c>: else in single quotes, each single quote in
    /// it closing them, said by a backslash, and opening them again.
    /// </summary>
    /// <param name="path">The path.</param>
    /// <param name="windows">Whether ninja runs the build on Windows.</param>
    internal static string Quoted(string path, bool windows)
    {
        if (windows ? !path.Any(character => character is ' ' or '"') : path.All(ShellSafe))
        {
            return path;
        }

        var quoted = new StringBuilder(path.Length + 2);

        if (!windows)
        {
            return quoted.Append('\'').Append(path.Replace("'", "'\\''", StringComparison.Ordinal)).Append('\'').ToString();
        }

        var backslashes = 0;
        quoted.Append('"');

        foreach (var character in path)
        {
            if (character == '"')
            {
                quoted.Append('\\', backslashes + 1);
            }

            backslashes = character == '\\' ? backslashes + 1 : 0;
            quoted.Append(character);
        }

        return quoted.Append('\\', backslashes).Append('"').ToString();

        static bool ShellSafe(char character)
            => character is (>= 'A' and <= 'Z') or (>= 'a' and <= 'z') or (>= '0' and <= '9') or '_' or '+' or '-' or '.' or '/';
    }

    /// <summary>
    /// Reads the manifest file <paramref name="name"/> and every file it includes or reads as a subninja, each where it is
    /// named: a file's lines are read in order, an <c>include</c> read whole in its scope before the line after it, and a
    /// <c>subninja</c> in a scope of its own below it.
    /// </summary>
    /// <remarks>
    /// Read on a stack of its own, a file's place in its lines kept while what it names is read, never a recursion: a chain
    /// of includes however long is read to its end. Each file is read once (<paramref name="read"/>), so one named again -
    /// a chain that names a file already read - adds nothing more.
    /// </remarks>
    private void ReadFile(IFileSystem fileSystem, string buildDirectory, string name, Scope scope, HashSet<string> read)
    {
        var readings = new Stack<Reading>();

        Open(name, scope);

        try
        {
            while (readings.TryPeek(out var reading))
            {
                if (!reading.Lines.MoveNext())
                {
                    readings.Pop().Lines.Dispose();
                    continue;
                }

                var line = reading.Lines.Current;

                if (line.TrimStart().Length == 0 || line.TrimStart().StartsWith('#'))
                {
                    continue;
                }

                if (line[0] is ' ' or '\t')
                {
                    if (Binding(line) is not { } binding)
                    {
                        continue;
                    }

                    // A rule's bindings are evaluated for each build line; a build line's, as it is read.
                    if (reading.Rule is not null)
                    {
                        reading.Rule.Bindings[binding.Name] = binding.Value;
                    }
                    else if (reading.Building is not null)
                    {
                        reading.Building[binding.Name] = reading.Scope.Evaluate(binding.Value);
                    }

                    continue;
                }

                reading.Rule = null;
                reading.Building = null;

                var (keyword, remainder) = Statement(line);

                switch (keyword)
                {
                    case "rule":
                        reading.Rule = new Rule();
                        reading.Scope.Rules[remainder.Trim()] = reading.Rule;
                        break;

                    case "build":
                        // Its rule is the one declared by now, whatever a subninja declares later.
                        var statement = BuildLine(remainder, reading.Scope.Variable);
                        reading.Building = new Dictionary<string, string>(StringComparer.Ordinal);
                        _read.Add((statement, reading.Scope.Find(statement.Rule), reading.Building, reading.Scope));
                        break;

                    case "include":
                        Open(reading.Scope.Evaluate(remainder.Trim()), reading.Scope);
                        break;

                    case "subninja":
                        Open(reading.Scope.Evaluate(remainder.Trim()), new Scope(reading.Scope));
                        break;

                    case "default" or "pool":
                        break;

                    default:
                        if (Binding(line) is { } variable)
                        {
                            reading.Scope.Variables[variable.Name] = reading.Scope.Evaluate(variable.Value);
                        }

                        break;
                }
            }
        }
        finally
        {
            while (readings.TryPop(out var unfinished))
            {
                unfinished.Lines.Dispose();
            }
        }

        // Pushes the file's reading, its lines read in order from the next turn, where it is there, readable and not read.
        void Open(string file, Scope within)
        {
            if (SpeltPath.Whole(file, SpeltPath.ByName(buildDirectory)) is not { } path)
            {
                _passedOver.Add((file, "can be no file"));
                return;
            }

            if (!read.Add(path))
            {
                return;
            }

            if (!fileSystem.IsFile(path, out var unlooked))
            {
                // A file the disk would not let be looked at may be there: kept as unread, never said not there.
                // Nor is one of a name the system takes none by, at which no file is.
                if (!LookedFiles.MayBeThere(unlooked))
                {
                    _passedOver.Add((file, "is not there"));
                    return;
                }

                _passedOver.Add((file, $"could not be looked at: {unlooked.Message}"));
                _unread.Add((file, unlooked));
                return;
            }

            string text;

            try
            {
                text = fileSystem.ReadAllText(path);
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                _passedOver.Add((file, $"could not be read: {ex.Message}"));
                _unread.Add((file, ex));
                return;
            }

            readings.Push(new Reading(LogicalLines(text).GetEnumerator(), within));
        }
    }

    /// <summary>
    /// A manifest file being read: what is left of its lines, the scope it is read in, and what the indented lines that
    /// follow a statement bind - its rule's, or its build's.
    /// </summary>
    /// <param name="lines">Its logical lines, read so far.</param>
    /// <param name="scope">The scope it is read in.</param>
    private sealed class Reading(IEnumerator<string> lines, Scope scope)
    {
        public IEnumerator<string> Lines { get; } = lines;

        public Scope Scope { get; } = scope;

        public Rule? Rule { get; set; }

        public Dictionary<string, string>? Building { get; set; }
    }

    /// <summary>The file's lines, each one ending in an unescaped <c>$</c> joined to the next.</summary>
    internal static IEnumerable<string> LogicalLines(string text)
    {
        var pending = new StringBuilder();

        foreach (var raw in text.Split('\n'))
        {
            var line = raw.TrimEnd('\r');

            // A continued line starts where its first character that is not a space does.
            var piece = pending.Length > 0 ? line.TrimStart(' ') : line;

            if (ContinuesOnTheNextLine(piece))
            {
                pending.Append(piece, 0, piece.Length - 1);
                continue;
            }

            pending.Append(piece);
            yield return pending.ToString();
            pending.Clear();
        }

        if (pending.Length > 0)
        {
            yield return pending.ToString();
        }
    }

    /// <summary>Whether <paramref name="line"/> ends in a <c>$</c> that escapes the line's end rather than another <c>$</c>.</summary>
    private static bool ContinuesOnTheNextLine(string line)
    {
        var dollars = 0;

        for (var index = line.Length - 1; index >= 0 && line[index] == '$'; index--)
        {
            dollars++;
        }

        return dollars % 2 == 1;
    }

    /// <summary>A statement's keyword and what follows it.</summary>
    private static (string Keyword, string Remainder) Statement(string line)
    {
        var space = line.IndexOf(' ', StringComparison.Ordinal);

        return space < 0 ? (line, string.Empty) : (line[..space], line[(space + 1)..]);
    }

    /// <summary>
    /// A <c>name = value</c>, or <see langword="null"/> for a line that is not one. The value starts
    /// where the first character after the <c>=</c> that is not a space does, and keeps every one it
    /// ends with, as ninja reads it.
    /// </summary>
    private static (string Name, string Value)? Binding(string line)
    {
        var equals = line.IndexOf('=', StringComparison.Ordinal);

        return equals < 0 ? null : (line[..equals].Trim(), line[(equals + 1)..].TrimStart(' ', '\t'));
    }

    /// <summary>
    /// A build line after <c>build</c>, each path with ninja's escapes undone and its variables
    /// evaluated by <paramref name="variable"/>: what it produces, its rule, and what rebuilds it. A
    /// <c>|</c>, <c>||</c> or <c>|@</c> ends a path as a space does, as ninja reads it, spaced or not;
    /// what follows <c>||</c> or <c>|@</c> is only ordered before it, or validates it, and never
    /// rebuilds it, so it is apart from what does.
    /// </summary>
    internal static BuildStatement BuildLine(string text, Func<string, string>? variable = null)
    {
        variable ??= _ => string.Empty;

        var outputs = new List<string>();
        var inputs = new List<string>();
        var others = new List<string>();
        var explicitOutputs = 0;
        var explicitInputs = 0;
        string? rule = null;
        var part = Part.Outputs;
        var token = new StringBuilder();

        void Flush()
        {
            if (token.Length == 0)
            {
                return;
            }

            var written = token.ToString();
            token.Clear();

            if (part == Part.Rule)
            {
                rule = written;
                part = Part.Inputs;
                return;
            }

            var path = Evaluate(written, variable);

            switch (part)
            {
                case Part.Outputs:
                    outputs.Add(path);
                    explicitOutputs++;
                    break;

                case Part.ImplicitOutputs:
                    outputs.Add(path);
                    break;

                case Part.Inputs:
                    inputs.Add(path);
                    explicitInputs++;
                    break;

                case Part.ImplicitInputs:
                    inputs.Add(path);
                    break;

                case Part.Others:
                    others.Add(path);
                    break;
            }
        }

        for (var index = 0; index < text.Length; index++)
        {
            var character = text[index];

            if (character == '$' && index + 1 < text.Length)
            {
                // An escape or a variable stays as written, to be undone when the path is evaluated.
                token.Append(character).Append(text[++index]);
            }
            else if (character == ' ')
            {
                Flush();
            }
            else if (character == ':' && part is Part.Outputs or Part.ImplicitOutputs)
            {
                Flush();
                part = Part.Rule;
            }
            else if (character == '|')
            {
                Flush();

                var separator = index + 1 < text.Length && text[index + 1] is '|' or '@' ? "|" + text[++index] : "|";

                part = (part, separator) switch
                {
                    (Part.Outputs, "|") => Part.ImplicitOutputs,
                    (Part.Inputs, "|") => Part.ImplicitInputs,
                    (Part.Inputs or Part.ImplicitInputs, _) => Part.Others,
                    _ => part,
                };
            }
            else
            {
                token.Append(character);
            }
        }

        Flush();

        return new BuildStatement(outputs, explicitOutputs, rule ?? string.Empty, inputs, explicitInputs, others);
    }

    /// <summary>A build line as <see cref="BuildLine"/> reads it; see <see cref="NinjaEdge"/> for its parts.</summary>
    /// <param name="Outputs">What it produces: the explicit outputs, then the implicit ones.</param>
    /// <param name="ExplicitOutputs">How many of <paramref name="Outputs"/> are explicit: <c>$out</c>'s.</param>
    /// <param name="Rule">Its rule.</param>
    /// <param name="Inputs">What rebuilds it: the explicit inputs, then the implicit ones.</param>
    /// <param name="ExplicitInputs">How many of <paramref name="Inputs"/> are explicit: <c>$in</c>'s.</param>
    /// <param name="OrderedAfter">What it is only ordered after, or is validated by.</param>
    internal sealed record BuildStatement(
        IReadOnlyList<string> Outputs,
        int ExplicitOutputs,
        string Rule,
        IReadOnlyList<string> Inputs,
        int ExplicitInputs,
        IReadOnlyList<string> OrderedAfter)
    {
        /// <summary>Its first explicit input, or <see langword="null"/> where it has none.</summary>
        public string? Source => ExplicitInputs > 0 ? Inputs[0] : null;
    }

    /// <summary>Where a build line's words go, in the order ninja reads them.</summary>
    private enum Part
    {
        Outputs,
        ImplicitOutputs,
        Rule,
        Inputs,
        ImplicitInputs,
        Others,
    }

    /// <summary>A rule's bindings, as written: each is evaluated for the build line it builds.</summary>
    private sealed class Rule
    {
        public Dictionary<string, string> Bindings { get; } = new(StringComparer.Ordinal);
    }

    /// <summary>The rules and variables a file sees: its own, then those of the file it is a subninja of.</summary>
    private sealed class Scope(Scope? parent)
    {
        /// <summary>The scope of the file this one is a subninja of; null for the manifest's own.</summary>
        private readonly Scope? _parent = parent;

        public Dictionary<string, Rule> Rules { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, string> Variables { get; } = new(StringComparer.Ordinal);

        /// <summary>The rule <paramref name="name"/> names here, or where this file is read from; null where none is declared.</summary>
        /// <remarks>Looked up the scopes in a loop, never a recursion, so a subninja nested however deep finds its rules.</remarks>
        public Rule? Find(string name)
        {
            for (var scope = this; scope is not null; scope = scope._parent)
            {
                if (scope.Rules.TryGetValue(name, out var rule))
                {
                    return rule;
                }
            }

            return null;
        }

        /// <summary>What <paramref name="name"/> is bound to here, or where this file is read from; empty where nothing binds it.</summary>
        /// <remarks>Looked up the scopes in a loop, never a recursion, so a subninja nested however deep finds its variables.</remarks>
        public string Variable(string name)
        {
            for (var scope = this; scope is not null; scope = scope._parent)
            {
                if (scope.Variables.TryGetValue(name, out var value))
                {
                    return value;
                }
            }

            return string.Empty;
        }

        /// <summary><paramref name="text"/> evaluated in this scope.</summary>
        public string Evaluate(string text) => NinjaManifest.Evaluate(text, Variable);
    }
}
