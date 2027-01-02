using System.Collections.Frozen;
using System.Text;
using System.Text.RegularExpressions;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;
using DssHarness.Core.Text;

namespace DssHarness.Core.Build;

/// <summary>
/// The response files MSBuild reads: the nearest <see cref="AboveName"/>, in the directory of what it builds or above it,
/// the <see cref="BesideName"/> in that directory, and each one its command line names; and, of each, the files its lines
/// name. What they hold is arguments to MSBuild, so they choose the build or the tests as the command line does, and
/// nothing MSBuild keeps says what they held. The one beside MSBuild itself is the SDK's, which comes with none, and
/// another SDK compiles again. One walk reads them (<see cref="Files"/>), for a build's <see cref="Given"/> and for the
/// witness of a leg's tests; and by the same rules what they give an evaluation (<see cref="Evaluation"/>), which C#'s code
/// graph carries on the command line of each run of the build tool it starts, told to read none of them itself.
/// </summary>
/// <remarks>
/// <para>
/// Read as MSBuild's own source reads them, checked against the .NET SDK 10.0.115, and measured with the .NET SDKs 10.0.115
/// and 11.0.100, with <c>dotnet msbuild</c> and with <c>dotnet test</c> on VSTest and on Microsoft.Testing.Platform:
/// <see cref="AboveName"/> is read from the directory of what is built up, the nearest alone, never the one in the
/// directory MSBuild was started in; <see cref="BesideName"/> from the directory of what is built; a file that a line or the
/// command line names is looked for in the directory MSBuild was started in, whichever names it, and <c>dotnet</c> itself
/// reads the files its command line names. A property one gives is a global property, as one typed is, and nothing tells
/// them apart: a typed one wins. A line starting with <c>#</c> says nothing, <c>%MSBuildThisFileDirectory%</c> is the
/// file's own directory, another <c>%NAME%</c> is that variable's value where it is set and stands as written where it
/// is not - as an escape such as <c>%3B</c> does. An argument that only starts as one that names a file names none.
/// </para>
/// </remarks>
internal static class MSBuildResponseFiles
{
    /// <summary>The name of the one read from the nearest directory up.</summary>
    public const string AboveName = "Directory.Build.rsp";

    /// <summary>The name of the one read from beside what is built.</summary>
    public const string BesideName = "MSBuild.rsp";

    private const string OwnDirectory = "%MSBuildThisFileDirectory%";

    /// <summary>
    /// <see cref="OwnDirectory"/> as MSBuild finds it in a line (its <c>GatherResponseFileSwitch</c>): a regular expression
    /// of it, its case ignored, whose replacement is the file's directory - so that each <c>$</c> in the directory says
    /// there what it says in .NET's replacements, as it does for MSBuild. Its case is ignored culture-invariant, as every
    /// regular expression of the tool's is (<see cref="LinearRegex"/>), where MSBuild's is by the culture it runs in: the
    /// same name save in the few letters a culture cases otherwise, such as the dotted and dotless i.
    /// </summary>
    private static readonly Regex OwnDirectoryFound = LinearRegex.Compile(OwnDirectory, RegexOptions.IgnoreCase);

    /// <summary>
    /// The names a switch an evaluation or a restore is given by its response files is carried under (<see cref="Evaluation"/>):
    /// the first name of each the switch table carries (<see cref="Switches"/>), as MSBuild's own table names it, its first
    /// letter a capital: MSBuild reads a switch's name in any case, and
    /// <c>dotnet</c> reads none of these spellings - it reads <c>-p</c>, <c>-property</c>, <c>-restoreProperty</c> and their
    /// like itself, by rules of its own, and passes MSBuild what it made of them ahead of every other argument - so MSBuild
    /// reads their parameters as it reads them in the file, and in the order they are given. A property a run of the graph
    /// gives of its own is spelt so too (<see cref="Set"/>).
    /// </summary>
    internal static IReadOnlyList<string> CarriedNames => [.. Switches.Values.Where(known => known.Gives is Gives.Carried or Gives.Restore).Select(known => known.Name).Distinct().Order(StringComparer.Ordinal)];

    private const string Property = "Property";

    private const string RestoreProperty = "RestoreProperty";

    /// <summary>The global property MSBuild evaluates each project of a graph build with where none is given (its <c>GraphBuilder</c>).</summary>
    private const string GraphBuilt = "IsGraphBuild";

    /// <summary>
    /// What each switch of MSBuild's own table (its <c>CommandLineSwitches</c>, as MSBuild on .NET builds it - without
    /// <c>-validate</c>, <c>-reportfileaccesses</c> and <c>-waitfordebugger</c>, which it does not know) does to an evaluation
    /// of what it builds, by each name it knows the switch by, its case ignored. Carried, by its first name
    /// (<see cref="CarriedNames"/>): <c>-property</c>, a global property, which an evaluation reads first; <c>-toolsversion</c>,
    /// the toolset it is evaluated by; <c>-interactive</c>, whether <c>MSBuildInteractive</c> is set. A graph build
    /// (<c>-graphbuild</c>) is carried as what MSBuild evaluates each project of one with, <see cref="GraphBuilt"/>.
    /// A restore's own properties (<c>-restoreproperty</c>) are carried for a restore alone (<see cref="Evaluated.Restored"/>):
    /// where one is given, MSBuild evaluates a restore - one <c>-restore</c> runs first, or a build of the <c>Restore</c> target
    /// alone, as <c>dotnet restore</c> runs - by them instead of the global properties.
    /// Refused: <c>-noautoresponse</c>, which MSBuild refuses in a response file it reads unasked. Every other one is
    /// nothing to an evaluation, and none of them is carried: what targets are built (<c>-target</c>), whether a restore runs
    /// first (<c>-restore</c>), loggers and their
    /// parameters and the logs they write (<c>-binarylogger</c>, <c>-filelogger</c>, <c>-profileevaluation</c> among them),
    /// how much is told, how warnings are told, how the build runs (nodes and their reuse, priority, isolation, caches of
    /// results, a question, a check, threads, precompute), what it prints instead of building (help, its version, a
    /// preprocessed project, targets, properties, items, results, features), which project file a folder means; and
    /// <c>-maxcpucount</c>, which sets <c>MSBuildNodeCount</c>, but under <c>dotnet</c> - which starts MSBuild with
    /// <c>-maxcpucount</c> on its command line, which MSBuild reads after every response file - never a response file's.
    /// </summary>
    private static readonly FrozenDictionary<string, (Gives Gives, string Name)> Switches = new (Gives Gives, string[] Names)[]
    {
        (Gives.Carried, [Property, "p"]),
        (Gives.Carried, ["ToolsVersion", "tv"]),
        (Gives.Carried, ["Interactive"]),
        (Gives.Graph, ["graphbuild", "graph"]),
        (Gives.Refused, ["noautoresponse", "noautorsp"]),
        (Gives.Nothing, ["help", "h", "?"]),
        (Gives.Nothing, ["version", "ver"]),
        (Gives.Nothing, ["noconsolelogger", "noconlog"]),
        (Gives.Nothing, ["filelogger", "fl", "filelogger1", "fl1", "filelogger2", "fl2", "filelogger3", "fl3", "filelogger4", "fl4", "filelogger5", "fl5", "filelogger6", "fl6", "filelogger7", "fl7", "filelogger8", "fl8", "filelogger9", "fl9"]),
        (Gives.Nothing, ["distributedfilelogger", "dfl"]),
        (Gives.Nothing, ["target", "t"]),
        (Gives.Nothing, ["logger", "l"]),
        (Gives.Nothing, ["distributedlogger", "dl"]),
        (Gives.Nothing, ["verbosity", "v"]),
        (Gives.Nothing, ["consoleloggerparameters", "clp"]),
        (Gives.Nothing, ["nodemode", "nmode"]),
        (Gives.Nothing, ["maxcpucount", "m"]),
        (Gives.Nothing, ["ignoreprojectextensions", "ignore"]),
        (Gives.Nothing, ["fileloggerparameters", "flp", "fileloggerparameters1", "flp1", "fileloggerparameters2", "flp2", "fileloggerparameters3", "flp3", "fileloggerparameters4", "flp4", "fileloggerparameters5", "flp5", "fileloggerparameters6", "flp6", "fileloggerparameters7", "flp7", "fileloggerparameters8", "flp8", "fileloggerparameters9", "flp9"]),
        (Gives.Nothing, ["livelogger", "ll", "terminallogger", "tl"]),
        (Gives.Nothing, ["terminalloggerparameters", "tlp"]),
        (Gives.Nothing, ["nodereuse", "nr"]),
        (Gives.Nothing, ["preprocess", "pp"]),
        (Gives.Nothing, ["targets", "ts"]),
        (Gives.Nothing, ["warnaserror", "err"]),
        (Gives.Nothing, ["warnnotaserror", "noerr"]),
        (Gives.Nothing, ["warnasmessage", "nowarn"]),
        (Gives.Nothing, ["binarylogger", "bl"]),
        (Gives.Nothing, ["check"]),
        (Gives.Nothing, ["restore", "r"]),
        (Gives.Nothing, ["profileevaluation", "prof"]),
        (Gives.Restore, [RestoreProperty, "rp"]),
        (Gives.Nothing, ["isolateprojects", "isolate"]),
        (Gives.Nothing, ["inputResultsCaches", "irc"]),
        (Gives.Nothing, ["outputResultsCache", "orc"]),
        (Gives.Nothing, ["lowpriority", "low"]),
        (Gives.Nothing, ["question", "q"]),
        (Gives.Nothing, ["detailedsummary", "ds"]),
        (Gives.Nothing, ["getProperty"]),
        (Gives.Nothing, ["getItem"]),
        (Gives.Nothing, ["getTargetResult"]),
        (Gives.Nothing, ["getResultOutputFile"]),
        (Gives.Nothing, ["featureAvailability", "fa"]),
        (Gives.Nothing, ["multithreaded", "mt"]),
        (Gives.Nothing, ["precompute"]),
        (Gives.Nothing, ["parentpacketversion"]),
        (Gives.Nothing, ["nologo"]),
        (Gives.Nothing, ["serverinstanceid"]),
    }.SelectMany(row => row.Names.Select(name => KeyValuePair.Create(name, (row.Gives, row.Names[0])))).ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    /// <summary>Why MSBuild reads no response file it is named (<see cref="Response.Unread"/>).</summary>
    internal enum Unreadable
    {
        /// <summary>No file is there by its name.</summary>
        NotThere,

        /// <summary>MSBuild read it already, by this name or another case of it.</summary>
        Again,

        /// <summary>It is in a folder whose name MSBuild cannot put for its own directory (<see cref="Lines"/>).</summary>
        Unputtable,

        /// <summary>It cannot be read, the read saying why (<see cref="Response.Failure"/>).</summary>
        Failed,
    }

    /// <summary>What a switch does to an evaluation (<see cref="Switches"/>).</summary>
    private enum Gives
    {
        /// <summary>Nothing it evaluates: not carried.</summary>
        Nothing,

        /// <summary>What it evaluates: carried as it is given, by its first name.</summary>
        Carried,

        /// <summary>A graph build: carried as the global property MSBuild evaluates each project of one with - never a restore's.</summary>
        Graph,

        /// <summary>A restore's own properties: carried as they are given, by its first name, for a restore alone.</summary>
        Restore,

        /// <summary>Refused by MSBuild in a response file it reads unasked.</summary>
        Refused,
    }

    /// <summary>
    /// What each response file gives a build of <paramref name="built"/>, by a sentence's name for it, which never says
    /// where it is: one the same wherever it stands gives the same. <see langword="null"/> where that cannot be told, as it
    /// or a file it names cannot be read, or MSBuild fails on it; and no entry where there is no such file.
    /// </summary>
    /// <param name="fileSystem">Reads them.</param>
    /// <param name="built">What is built, whole: a project or a solution, or a directory that holds one.</param>
    /// <param name="startedIn">The directory the build starts in, whole.</param>
    /// <param name="arguments">The command line MSBuild is given: each of its arguments that starts with <c>@</c>, before any <c>--</c>, names a response file.</param>
    /// <param name="variable">The value a variable has for the build, or null where it has none.</param>
    public static IReadOnlyDictionary<string, string?> Given(
        IFileSystem fileSystem,
        string built,
        string startedIn,
        IReadOnlyList<string> arguments,
        Func<string, string?> variable)
    {
        var given = new Dictionary<string, string?>(StringComparer.Ordinal);

        foreach (var root in Files(fileSystem, built, startedIn, arguments, variable))
        {
            given[$"its {root.Spelt}"] = root.Said;
        }

        return given;
    }

    /// <summary>
    /// What the response files MSBuild reads unasked for a build of <paramref name="project"/> give an evaluation of it, read
    /// as MSBuild reads them (its <c>CommandLineParser</c>): the nearest <see cref="AboveName"/> from the project's folder up,
    /// then the <see cref="BesideName"/> beside it, each line as it reads lines (<see cref="Lines"/>), split into arguments
    /// at white space outside quotes (<see cref="Split"/>); an argument starting with <c>@</c>, its quotes gone, the response
    /// file it names, read there and then, looked for from the project's folder, where every run of the graph's starts; any
    /// other a switch, its name between its <c>-</c>, <c>--</c> or <c>/</c> and its first <c>:</c>, its parameters as MSBuild
    /// takes them from the argument as written (<see cref="Parameters"/>). What each switch does to an evaluation is MSBuild's
    /// own table's (<see cref="Switches"/>): one that sets what an evaluation reads is carried, in order, as
    /// <c>-Name:parameters</c> by its name in <see cref="CarriedNames"/>; a graph build as <c>-Property:IsGraphBuild=true</c>
    /// before them, so a global property of that name the files give wins, as MSBuild gives it only where none is; a
    /// restore's own properties for a restore alone (<see cref="Evaluated.Restored"/>); every other one is not. What MSBuild
    /// refuses is said (<see cref="Evaluated.Refused"/>) - the first, the rest carried still: a
    /// switch it does not know, an argument it takes for a project where the command line names one, <c>-noautoresponse</c>,
    /// an <c>@</c> naming no file, a file that is not there, named again - its full path in any case - or that cannot be
    /// read, one in a folder whose name it cannot put for <c>%MSBuildThisFileDirectory%</c> (<see cref="Lines"/>), and a
    /// graph build's value it does not take. Every file is read once, each argument looked at once: linear in
    /// what they hold, however many files name another.
    /// </summary>
    /// <param name="fileSystem">Reads them.</param>
    /// <param name="project">The project file, whole.</param>
    /// <param name="variable">The value a variable has for the build tool, or null where it has none (<see cref="Variable"/>).</param>
    /// <param name="system">
    /// The system the build tool runs on, as the platform seam says it, which says whether an argument starting with <c>/</c> is
    /// a path or a switch (<see cref="NamesAPath"/>).
    /// </param>
    internal static Evaluated Evaluation(IFileSystem fileSystem, string project, Func<string, string?> variable, PlatformId system)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentException.ThrowIfNullOrWhiteSpace(project);
        ArgumentNullException.ThrowIfNull(variable);

        var startedIn = Path.GetDirectoryName(project) ?? project;
        var carried = new List<string>();
        var restored = new List<string>();
        var graphs = new List<(string Parameters, string Written, string Spelt)>();
        string? refused = null;

        // Each argument of each file as the one walk of them hands it (Files, Response.Arguments), in the order MSBuild takes
        // them: what names a file and where it is read are the walk's alone.
        foreach (var file in Files(fileSystem, project, startedIn, [], variable))
        {
            if (file.Lines is null)
            {
                refused ??= Unread(file, file.Spelt, file.Spelt);
                continue;
            }

            foreach (var argument in file.Arguments)
            {
                Work.Step();

                if (argument.Names is { } named)
                {
                    refused ??= named.Lines is null ? Unread(named, named.Spelt, argument.In.Spelt) : null;
                    continue;
                }

                Given(argument.Written, argument.In.Spelt);
            }
        }

        if (graphs.Count > 0)
        {
            var (on, why) = Graph();

            refused ??= why;

            if (on && why is null)
            {
                carried.Insert(0, $"-{Property}:{GraphBuilt}=true");
            }
        }

        return new Evaluated(carried, refused) { Restored = restored };

        // Why MSBuild reads no file named so, by the file spelt so.
        static string Unread(Response file, string name, string by) => file.Unread switch
        {
            Unreadable.NotThere => $"its response file '{by}' names '{name}', a response file that is not there",
            Unreadable.Again => $"its response file '{by}' names '{name}', a response file the build tool read already",
            Unreadable.Unputtable => $"its response file '{file.Spelt}' is in a folder whose name the build tool cannot put for {OwnDirectory}, a '$' in it coming before a number too great to be one",
            _ => $"its response file '{file.Spelt}' cannot be read: {file.Failure}",
        };

        // An argument of the file spelt so, as MSBuild takes it (GatherCommandLineSwitches).
        void Given(string argument, string spelt)
        {
            var unquoted = Unquoted(argument, out var removed);

            if (unquoted.Length == 0)
            {
                return;
            }

            if (unquoted[0] == '@')
            {
                refused ??= $"its response file '{spelt}' gives '@', which names no response file";
                return;
            }

            if (unquoted[0] is not ('-' or '/') || NamesAPath(fileSystem, unquoted, startedIn, system))
            {
                refused ??= $"its response file '{spelt}' gives '{unquoted}', which the build tool takes for a project, where its command line names one";
                return;
            }

            var colon = unquoted.IndexOf(':', StringComparison.Ordinal);
            var indicator = unquoted.StartsWith("--", StringComparison.Ordinal) ? 2 : 1;
            var name = colon < 0 ? unquoted[indicator..] : unquoted[indicator..colon];
            var parameters = colon < 0 ? string.Empty : Parameters(argument, unquoted, removed, colon);

            switch (Switches.TryGetValue(name, out var known) ? known.Gives : (Gives?)null)
            {
                case null:
                    refused ??= $"its response file '{spelt}' gives '{unquoted}', a switch the build tool does not know";
                    break;
                case Gives.Refused:
                    refused ??= $"its response file '{spelt}' gives '{unquoted}', which the build tool refuses in a response file it reads unasked";
                    break;
                case Gives.Carried:
                    carried.Add($"-{known.Name}{parameters}");
                    restored.Add($"-{known.Name}{parameters}");
                    break;
                case Gives.Restore:
                    restored.Add($"-{known.Name}{parameters}");
                    break;
                case Gives.Graph:
                    graphs.Add((parameters, unquoted, spelt));
                    break;
                case Gives.Nothing:
                    break;
            }
        }

        // Whether the build is a graph build, as MSBuild takes the parameters of every -graphbuild (ProcessGraphBuildSwitch):
        // none, or a NoBuild, is one; a single true or false says; any other it refuses.
        (bool On, string? Refused) Graph()
        {
            var given = new List<(string Value, string Written, string Spelt)>();

            foreach (var (parameters, written, spelt) in graphs)
            {
                Work.Step();
                given.AddRange(Split(parameters.Length > 0 ? parameters[1..] : parameters, ",;", unquote: true).Select(value => (value, written, spelt)));
            }

            if (given.Count == 1 && bool.TryParse(given[0].Value, out var single))
            {
                return (single, null);
            }

            foreach (var (value, written, spelt) in given)
            {
                Work.Step();

                if (!string.IsNullOrWhiteSpace(value) && !value.Trim().Equals("NoBuild", StringComparison.OrdinalIgnoreCase))
                {
                    return (true, $"its response file '{spelt}' gives '{written}', a graph build of a kind the build tool does not know");
                }
            }

            return (true, null);
        }
    }

    /// <summary>
    /// Every response file MSBuild reads for <paramref name="arguments"/> started in <paramref name="startedIn"/>, in the
    /// order it reads them: the nearest <see cref="AboveName"/> from the directory of <paramref name="built"/> up, the
    /// <see cref="BesideName"/> beside it, and then each argument that starts with <c>@</c>, before any <c>--</c>; each with
    /// what it and the files its lines name say (<see cref="Response.Said"/>), and each argument of it and of them in the
    /// order MSBuild takes them, each naming a file with that file (<see cref="Response.Arguments"/>). The one walk of them,
    /// which what they give an evaluation reads (<see cref="Evaluation"/>) and decides nothing of: each file opened where
    /// MSBuild opens it, at the argument naming it, its name's backslashes the system's separators as MSBuild fixes them. A
    /// file is read once: where one names it again, that one cannot be told, as MSBuild ends the build - and a name in
    /// another case is that file named again, whatever the file system, as MSBuild tells them (<see cref="Names"/>). A file
    /// that is not there, cannot be read, or that MSBuild fails on as it reads it (<see cref="Lines"/>), is there with
    /// <see langword="null"/> lines and why (<see cref="Response.Unread"/>); a line naming no file by a bare <c>@</c>, which
    /// MSBuild refuses, leaves what its file says untold.
    /// </summary>
    /// <param name="fileSystem">Reads them.</param>
    /// <param name="built">What is built or tested, whole: a project or a solution, or a directory that holds one.</param>
    /// <param name="startedIn">The directory MSBuild is started in, whole: where each file a line or the command line names is looked for.</param>
    /// <param name="arguments">The command line MSBuild is given: each of its arguments that starts with <c>@</c>, before any <c>--</c>, names a response file.</param>
    /// <param name="variable">The value a variable has for MSBuild, or null where it has none.</param>
    internal static IReadOnlyList<Response> Files(
        IFileSystem fileSystem,
        string built,
        string startedIn,
        IReadOnlyList<string> arguments,
        Func<string, string?> variable)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentException.ThrowIfNullOrWhiteSpace(built);
        ArgumentException.ThrowIfNullOrWhiteSpace(startedIn);
        ArgumentNullException.ThrowIfNull(arguments);
        ArgumentNullException.ThrowIfNull(variable);

        var roots = Unasked(fileSystem, DirectoryOf(fileSystem, built)).ToList();

        // What the command line names, read after the two above and named as it names it; looked for where MSBuild was started.
        roots.AddRange(arguments.TakeWhile(argument => argument != "--")
            .Where(argument => argument.Length > 1 && argument[0] == '@')
            .Select(argument => (MSBuildPaths.Fixed(argument[1..]), argument[1..])));

        var read = new HashSet<string>(Names);
        var files = new List<Response>(roots.Count);

        foreach (var (file, spelt) in roots)
        {
            var root = Open(file, spelt);

            root.Said = Walk(root);
            files.Add(root);
        }

        return files;

        // What a file and the files its lines name say: each line, then each file it names in their order, whole, before the
        // next line of the one naming it; null where one cannot be told - one not read, or a line naming no file by a bare @,
        // which MSBuild refuses. Each argument of each line handed once to the root's arguments, in the order MSBuild takes them: a file a
        // line names opened where MSBuild opens it, at the argument naming it, and read there, ahead of the rest of that
        // line, so the one it reads first is the one read (GatherCommandLineSwitches). On a stack, however many lead on to
        // another: a step each line and each argument.
        string? Walk(Response root)
        {
            var taken = root.Arguments;
            if (root.Lines is null)
            {
                return null;
            }

            var says = new StringBuilder();
            var told = true;
            var pending = new Stack<(Response Holder, int Line, List<string>? Arguments, int At)>();

            pending.Push((root, 0, null, 0));

            while (pending.TryPop(out var position))
            {
                Work.Step();

                var (holder, line, arguments, at) = position;

                if (line >= holder.Lines!.Count)
                {
                    continue;
                }

                if (arguments is null)
                {
                    says.Append(holder.Lines[line]).Append('\n');
                    arguments = Split(holder.Lines[line], string.Empty, unquote: false);
                }

                if (at == arguments.Count)
                {
                    pending.Push((holder, line + 1, null, 0));
                    continue;
                }

                pending.Push((holder, line, arguments, at + 1));

                if (Unquoted(arguments[at], out _) is not ['@', .. var name])
                {
                    taken.Add(new(holder, arguments[at], Names: null));
                    continue;
                }

                // A bare @ names no file, which MSBuild refuses: what the file says is untold, the argument handed as it is.
                if (name.Length == 0)
                {
                    told = false;
                    taken.Add(new(holder, arguments[at], Names: null));
                    continue;
                }

                var next = Open(MSBuildPaths.Fixed(name), name);

                told &= next.Lines is not null;
                taken.Add(new(holder, arguments[at], next));

                if (next.Lines is not null)
                {
                    pending.Push((next, 0, null, 0));
                }
            }

            return told ? says.ToString() : null;
        }

        Response Open(string file, string spelt)
        {
            var whole = SpeltPath.Whole(file, startedIn);

            if (whole is null || !fileSystem.IsFileOrUnlooked(whole))
            {
                return new Response(whole ?? file, spelt) { Lines = null, Unread = Unreadable.NotThere };
            }

            // MSBuild reads none of them twice: it ends the build, which cannot be told from one it reads once.
            if (!read.Add(whole))
            {
                return new Response(whole, spelt) { Lines = null, Unread = Unreadable.Again };
            }

            try
            {
                // One MSBuild fails on cannot be told, as one it cannot read.
                return Lines(fileSystem, whole, variable) is { } lines
                    ? new Response(whole, spelt) { Lines = lines }
                    : new Response(whole, spelt) { Lines = null, Unread = Unreadable.Unputtable };
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                return new Response(whole, spelt) { Lines = null, Unread = Unreadable.Failed, Failure = ex.Message.TrimEnd('.') };
            }
        }
    }

    /// <summary>The directory of what is built or tested: itself where it is a directory, as most are, and the one holding it otherwise.</summary>
    private static string? DirectoryOf(IFileSystem fileSystem, string built)
        => fileSystem.IsDirectoryOrUnlooked(built) ? built : Path.GetDirectoryName(built);

    /// <summary>
    /// The response files MSBuild reads unasked for a build of what is in <paramref name="directory"/>, in the order it reads
    /// them (its <c>CheckAndGatherProjectAutoResponseFile</c>): the nearest <see cref="AboveName"/> from it up, then the
    /// <see cref="BesideName"/> in it, each where it is and by its name alone.
    /// </summary>
    private static IEnumerable<(string File, string Spelt)> Unasked(IFileSystem fileSystem, string? directory)
    {
        foreach (var above in string.IsNullOrEmpty(directory) ? [] : UpwardLookups.FoldersFrom(directory).TakeWhile(above => above.Length > 0))
        {
            if (fileSystem.IsFileOrUnlooked(Path.Combine(above, AboveName)))
            {
                yield return (Path.Combine(above, AboveName), AboveName);

                break;
            }
        }

        if (!string.IsNullOrEmpty(directory) && fileSystem.IsFileOrUnlooked(Path.Combine(directory, BesideName)))
        {
            yield return (Path.Combine(directory, BesideName), BesideName);
        }
    }

    /// <summary>
    /// Each line of the response file at <paramref name="whole"/> as MSBuild reads it (its <c>GatherResponseFileSwitch</c>):
    /// split where a line feed, a carriage return or both end it, as a reader of text reads lines; its leading white space
    /// gone; one starting with <c>#</c> left out; <c>%MSBuildThisFileDirectory%</c>, in any case, replaced as MSBuild
    /// replaces it (<see cref="OwnDirectoryFound"/>) by the file's own directory with a separator after it, read as .NET
    /// reads a replacement - <c>$$</c> one <c>$</c>, <c>$0</c>, <c>${0}</c> or <c>$&amp;</c> what was found, <c>$`</c> what
    /// is before it in the line, <c>$'</c> what is after, <c>$+</c> what was found, <c>$_</c> the whole line, and any other
    /// <c>$</c> as it is; and each <c>%NAME%</c> that variable's value where it has one (<see cref="Expanded"/>).
    /// <see langword="null"/> where MSBuild fails on it: a directory holding a <c>$</c> before a number too great to be one
    /// cannot be read as a replacement, and MSBuild reads it so for each line it reads that is not left out - whether or not
    /// the line holds what is replaced - and fails, its build stopped before it begins.
    /// </summary>
    /// <exception cref="IOException">It cannot be read.</exception>
    /// <exception cref="UnauthorizedAccessException">It cannot be read.</exception>
    private static List<string>? Lines(IFileSystem fileSystem, string whole, Func<string, string?> variable)
    {
        var directory = Path.GetDirectoryName(whole) ?? string.Empty;
        var own = Path.EndsInDirectorySeparator(directory) ? directory : directory + Path.DirectorySeparatorChar;
        var text = fileSystem.ReadAllText(whole).Split(LineEnds, StringSplitOptions.None);

        // A reader of text reads no line after the last line end, and so none of a file that holds nothing: what stands for
        // it here, an empty line, is never one MSBuild replaces in, and fails none of its files.
        var read = text[^1].Length == 0 ? text.Length - 1 : text.Length;
        var lines = new List<string>(text.Length);

        try
        {
            for (var at = 0; at < text.Length; at++)
            {
                var line = text[at].TrimStart();

                if (!line.StartsWith('#'))
                {
                    lines.Add(Expanded(at < read ? OwnDirectoryFound.Replace(line, own) : line, variable));
                }
            }
        }
        catch (RegexParseException)
        {
            return null;
        }

        return lines;
    }

    /// <summary>What ends a line, as a reader of text ends one: the longest first.</summary>
    private static readonly string[] LineEnds = ["\r\n", "\r", "\n"];

    /// <summary>
    /// How MSBuild tells a response file named again from another (its <c>GatherResponseFileSwitch</c>): by the file's full
    /// path, its case ignored, whatever the file system - a name in another case is the file named again, which ends the
    /// build, even where the file system holds two files by those names. By this a file named again is known in an
    /// evaluation's reading and in the walk, and the witness of a leg's tests looks the files up again, so each compares
    /// names by one rule.
    /// </summary>
    internal static StringComparer Names { get; } = StringComparer.OrdinalIgnoreCase;

    /// <summary>
    /// The names <paramref name="line"/> can be given the value of a variable by, as <see cref="Expanded"/> looks each up:
    /// what stands between each <c>%</c> and the next, as none is known to have a value.
    /// </summary>
    /// <param name="line">The text expanded.</param>
    internal static IReadOnlyList<string> Named(string line)
    {
        var named = new List<string>();

        Expanded(line, name =>
        {
            if (name.Length > 0)
            {
                named.Add(name);
            }

            return null;
        });

        return named;
    }

    /// <summary>
    /// <paramref name="line"/> with each <c>%NAME%</c> that has a value replaced by it, as
    /// <see cref="Environment.ExpandEnvironmentVariables"/> replaces them: where one has none, its second <c>%</c> can
    /// start the next.
    /// </summary>
    private static string Expanded(string line, Func<string, string?> variable)
    {
        var expanded = new StringBuilder();
        var from = 0;

        while (from < line.Length && line.IndexOf('%', from + 1) is var next and >= 0)
        {
            if (line[from] == '%' && variable(line[(from + 1)..next]) is { } value)
            {
                expanded.Append(value);
                from = next + 1;
            }
            else
            {
                expanded.Append(line, from, next - from);
                from = next;
            }
        }

        return expanded.Append(line, from, line.Length - from).ToString();
    }

    /// <summary>
    /// The global properties <paramref name="switches"/> give an evaluation, as <see cref="Evaluated.Properties"/> reads them but each value as it is
    /// written, its escapes in it, as MSBuild itself holds one; null where one of them is no property's switch of a run of the graph's (<see cref="Set"/>).
    /// </summary>
    /// <param name="switches">Arguments of MSBuild's.</param>
    internal static Dictionary<string, string>? GlobalProperties(IEnumerable<string> switches)
    {
        var properties = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var given in switches)
        {
            Work.Step();

            if (!given.StartsWith($"-{Property}:", StringComparison.Ordinal))
            {
                return null;
            }

            foreach (var value in Split(given[(Property.Length + 2)..], ",;", unquote: true))
            {
                Work.Step();

                if (value.IndexOf('=', StringComparison.Ordinal) is var equals and > 0)
                {
                    properties[value[..equals]] = value[(equals + 1)..];
                }
            }
        }

        return properties;
    }

    /// <summary>
    /// <paramref name="input"/> split as MSBuild splits a line into arguments and a switch's parameters into values (its
    /// <c>QuotingUtilities.SplitUnquoted</c>): at each of <paramref name="separators"/> - at white space where none are
    /// given - outside quotes, a quote after an even number of backslashes opening or closing them and two in quotes standing
    /// for one; a null character left out; each piece its quotes gone where <paramref name="unquote"/> (<see cref="Unquoted"/>),
    /// and an empty one dropped. Linear in its text.
    /// </summary>
    private static List<string> Split(string input, string separators, bool unquote)
    {
        var split = new StringBuilder(input.Length);
        var pieces = new List<string>();
        var quoted = false;
        var backslashes = 0;

        for (var at = 0; at < input.Length; at++)
        {
            switch (input[at])
            {
                case '\0':
                    break;

                case '\\':
                    split.Append('\\');
                    backslashes++;
                    break;

                case '"':
                    split.Append('"');

                    if (backslashes % 2 == 0)
                    {
                        if (quoted && at < input.Length - 1 && input[at + 1] == '"')
                        {
                            split.Append('"');
                            at++;
                        }

                        quoted = !quoted;
                    }

                    backslashes = 0;
                    break;

                default:
                    if (!quoted && ((separators.Length == 0 && char.IsWhiteSpace(input[at])) || separators.Contains(input[at], StringComparison.Ordinal)))
                    {
                        Piece();
                    }
                    else
                    {
                        split.Append(input[at]);
                    }

                    backslashes = 0;
                    break;
            }
        }

        Piece();

        return pieces;

        void Piece()
        {
            var piece = unquote ? Unquoted(split.ToString(), out _) : split.ToString();

            if (piece.Length > 0)
            {
                pieces.Add(piece);
            }

            split.Clear();
        }
    }

    /// <summary>
    /// <paramref name="input"/> with its quotes gone, as MSBuild takes them away (its <c>QuotingUtilities.Unquote</c>): a
    /// quote after an even number of backslashes opens or closes a quoted part and is gone, two in quotes stand for one, and
    /// the backslashes before a quote are halved; with how many it took away (<paramref name="removed"/>).
    /// </summary>
    internal static string Unquoted(string input, out int removed)
    {
        var unquoted = new StringBuilder(input.Length);
        var quoted = false;
        var backslashes = 0;

        removed = 0;

        for (var at = 0; at < input.Length; at++)
        {
            switch (input[at])
            {
                case '\\':
                    backslashes++;
                    break;

                case '"':
                    unquoted.Append('\\', backslashes / 2);

                    if (backslashes % 2 == 0)
                    {
                        if (quoted && at < input.Length - 1 && input[at + 1] == '"')
                        {
                            unquoted.Append('"');
                            at++;
                        }

                        quoted = !quoted;
                        removed++;
                    }
                    else
                    {
                        unquoted.Append('"');
                    }

                    backslashes = 0;
                    break;

                default:
                    unquoted.Append('\\', backslashes).Append(input[at]);
                    backslashes = 0;
                    break;
            }
        }

        return unquoted.Append('\\', backslashes).ToString();
    }

    /// <summary>
    /// The parameters of the switch <paramref name="argument"/> gives, from its <c>:</c> on, as MSBuild takes them (its
    /// <c>ExtractSwitchParameters</c>): as written, quotes and all, where the quotes of its name close; where a quote opened
    /// before its name runs on, its parameters with their quotes gone where at most that one quote more closes at its end, and
    /// otherwise as written, that quote opened again before them.
    /// </summary>
    /// <param name="argument">The argument as written.</param>
    /// <param name="unquoted">It, its quotes gone.</param>
    /// <param name="removed">How many quotes that took away.</param>
    /// <param name="colon">Where its first <c>:</c> is in <paramref name="unquoted"/>.</param>
    private static string Parameters(string argument, string unquoted, int removed, int colon)
    {
        var at = argument.IndexOf(':', StringComparison.Ordinal);

        _ = Unquoted(argument[..at], out var inName);

        if (inName % 2 == 0)
        {
            return argument[at..];
        }

        var closing = argument.IndexOf('"', at + 1);

        return removed - inName <= 1 && (closing < 0 || closing == argument.Length - 1)
            ? unquoted[colon..]
            : $":\"{argument[(at + 1)..]}";
    }

    /// <summary>
    /// Whether MSBuild takes <paramref name="argument"/>, its quotes gone, for a path rather than a switch (its
    /// <c>FileUtilities.LooksLikeUnixFilePath</c>): never where <paramref name="system"/>, the one it runs on, is Windows;
    /// elsewhere where what runs to its second <c>/</c> is a directory, from the directory MSBuild starts in, or where it
    /// starts with the only one and something is there.
    /// </summary>
    private static bool NamesAPath(IFileSystem fileSystem, string argument, string startedIn, PlatformId system)
    {
        if (system == PlatformId.Windows)
        {
            return false;
        }

        var first = argument.AsSpan(1).IndexOf('/') + 1;

        return first != 0
            ? fileSystem.DirectoryExists(Path.Combine(startedIn, argument[..first]))
            : argument[0] == '/' && (fileSystem.FileExists(argument) || fileSystem.DirectoryExists(argument));
    }

    /// <summary>How a reader of response files is told a variable's value: by its name as <paramref name="environment"/> finds it - the environment a process is started with (<see cref="Processes.ProcessRunner.Sees"/>) - or null where it has none.</summary>
    internal static Func<string, string?> Variable(IReadOnlyDictionary<string, string?> environment)
        => name => environment.TryGetValue(name, out var value) ? value : null;

    /// <summary>
    /// The switch that sets the global property <paramref name="name"/> to <paramref name="value"/> on a run of the build tool
    /// the graph starts, of its own: spelt by the name a response file's is carried under (<see cref="CarriedNames"/>), so
    /// <c>dotnet</c> passes it to MSBuild as written and where it stands - after what the response files give, which it then
    /// wins over, as a property typed wins over a response file's - its value written so MSBuild reads it back as it is
    /// (<see cref="MSBuildArguments.Switched"/>); a restore's own property (<c>-restoreProperty</c>) where
    /// <paramref name="restore"/>.
    /// </summary>
    /// <param name="name">The property's name.</param>
    /// <param name="value">Its value, as it is.</param>
    /// <param name="restore">Whether it is a restore's own property, which MSBuild evaluates a restore by in place of the global properties once one is given.</param>
    internal static string Set(string name, string value, bool restore = false)
        => $"-{(restore ? RestoreProperty : Property)}:{name}={MSBuildArguments.Switched(value)}";

    /// <summary>
    /// What the response files MSBuild reads unasked give an evaluation (<see cref="Evaluation"/>): <see cref="Carried"/>,
    /// the switches carried, in order, each as an argument of MSBuild's to give before every other; and
    /// <see cref="Refused"/>, why what they give is not told - the first thing MSBuild refuses in them - or null where it is.
    /// </summary>
    internal sealed record Evaluated(IReadOnlyList<string> Carried, string? Refused)
    {
        /// <summary>
        /// The switches a restore is given of them, in order, each as an argument of MSBuild's to give before every other:
        /// those carried but a graph build's property - MSBuild restores no graph build as one - and a restore's own
        /// properties (<c>-RestoreProperty</c>), which it evaluates the restore by in place of the global properties where
        /// one is given (<see cref="Restores"/>).
        /// </summary>
        public IReadOnlyList<string> Restored { get; init; } = [];

        /// <summary>Whether a restore's own property is among <see cref="Restored"/>: MSBuild then evaluates the restore by those alone (<see cref="Restoring"/>).</summary>
        public bool Restores => Restored.Any(given => given.StartsWith($"-{RestoreProperty}:", StringComparison.Ordinal));

        /// <summary>
        /// The global properties <see cref="Carried"/> gives an evaluation, each name told apart by no case, as MSBuild reads
        /// each <c>-property</c> switch: its parameters split at each <c>,</c> and <c>;</c> outside quotes, each unquoted (its
        /// <c>CommandLineSwitches</c>: <c>s_parameterSeparators</c>, the property switch's parameters unquoted), each a name
        /// before its first <c>=</c> and its value after it, the last of a name winning (its <c>ProcessPropertySwitch</c>, whose
        /// properties' table ignores case), each value with each <c>%XX</c> the character it escapes, as a run reads one back
        /// (<see cref="MSBuildArguments.Unescaped"/>). A property the response files set so is the user's build's own: a run of
        /// the graph's gives no value of its own of it, nor keeps it off the projects a build references - but the list of
        /// what is kept off them (the graph's run of the build tool), which, where they set it, the graph's run
        /// gives as their value with the names of its own it keeps off them after it (that run). A
        /// step a switch and a value.
        /// </summary>
        public IReadOnlyDictionary<string, string> Properties()
        {
            var properties = GlobalProperties(Carried.Where(given => given.StartsWith($"-{Property}:", StringComparison.Ordinal)))!;
            return properties.ToDictionary(set => set.Key, set => MSBuildArguments.Unescaped(set.Value), StringComparer.OrdinalIgnoreCase);
        }

        /// <summary>
        /// The switches a restore the graph runs is given of them and of the property <paramref name="name"/> it sets to
        /// <paramref name="value"/> of its own, in order: <see cref="Restored"/>; where no restore's own property is among
        /// them, each global property they give as one too; then the graph's property as a global property and as a
        /// restore's own property. So the restore is evaluated by what they give and by the graph's choice whichever MSBuild
        /// evaluates it by - its global properties, or its own properties alone once any is given - never hanging on whether
        /// <c>dotnet</c> or a file gives one: the graph's last, so it wins either way.
        /// </summary>
        /// <param name="name">The property the graph sets of its own.</param>
        /// <param name="value">Its value, as it is.</param>
        public IReadOnlyList<string> Restore(string name, string value)
            => [.. Restored,
                .. Restores ? [] : Restored.Where(given => given.StartsWith($"-{Property}:", StringComparison.Ordinal)).Select(given => $"-{RestoreProperty}{given[(Property.Length + 1)..]}"),
                Set(name, value), Set(name, value, restore: true)];

        /// <summary>
        /// The switches a run that evaluates a project as its restore does - one that writes the dependency graph a restore
        /// restores from - is given of them, in order: <see cref="Restored"/>; or, where a restore's own property is among
        /// them, those as global properties in place of every global property they give, as MSBuild evaluates the restore by
        /// them alone. Equal to <see cref="Carried"/> where the restore and the build are evaluated alike.
        /// </summary>
        public IReadOnlyList<string> Restoring => Restores
            ? [.. Restored.Where(given => !given.StartsWith($"-{Property}:", StringComparison.Ordinal))
                .Select(given => given.StartsWith($"-{RestoreProperty}:", StringComparison.Ordinal) ? $"-{Property}{given[(RestoreProperty.Length + 1)..]}" : given)]
            : Restored;
    }

    /// <summary>
    /// A response file MSBuild reads. <see cref="File"/> is where it is, whole; <see cref="Spelt"/> is how the command
    /// line names it, which for the two read unasked is their name alone, so that one the same wherever it stands reads
    /// as the same; <see cref="Lines"/> is what it says, each line as MSBuild reads it, or <see langword="null"/> where
    /// that cannot be told. <see cref="Said"/> and <see cref="Arguments"/> are set on a file read unasked or named by the
    /// command line alone: what it and the files it names say, in the order MSBuild reads them, or <see langword="null"/>
    /// where one of them cannot be told; and each argument of theirs, once, in the order MSBuild takes them - one that names
    /// a file with that file, so the files it names are each named there once, in the order MSBuild reads them.
    /// </summary>
    internal sealed record Response(string File, string Spelt)
    {
        internal IReadOnlyList<string>? Lines { get; set; }

        /// <summary>Why MSBuild reads it not, where <see cref="Lines"/> is null.</summary>
        internal Unreadable? Unread { get; set; }

        /// <summary>What the read said, where it cannot be read (<see cref="Unreadable.Failed"/>).</summary>
        internal string? Failure { get; set; }

        internal string? Said { get; set; }

        internal List<ResponseArgument> Arguments { get; } = [];
    }

    /// <summary>
    /// An argument of a response file's line, as the one walk of them hands it (<see cref="Files"/>): the file it is in, the
    /// argument as written, and the file it names - opened there - where it names one by <c>@</c>; null of any other.
    /// </summary>
    /// <param name="In">The file it is in.</param>
    /// <param name="Written">The argument, as written.</param>
    /// <param name="Names">The file it names, read where it stands; null where it names none.</param>
    internal sealed record ResponseArgument(Response In, string Written, Response? Names);
}
