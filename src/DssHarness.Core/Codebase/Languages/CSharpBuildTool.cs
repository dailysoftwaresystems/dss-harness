using System.Text.Json.Nodes;
using DssHarness.Core.Build;
using DssHarness.Core.Codebase.MSBuild;
using DssHarness.Core.Codebase.ToolServers;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Json;
using DssHarness.Core.Output;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// The program C#'s projects are asked of MSBuild through (<c>DssHarness.BuildTool</c>), one process for each SDK their builds run
/// while one tree is bound - of that bind alone (<see cref="CodeGraphBind"/>), in its isolation and until its stop - where a start of the build tool a question costs more than its answer: the same questions, of the
/// SDK's own MSBuild, by its own interface. What it does not answer - a question it cannot put, one MSBuild refused, all of
/// them once it has gone - is asked by a start of its own as before, and said (<see cref="LetGoAsync"/>) but where that start
/// failed too: that failure is the project's own.
/// </summary>
/// <param name="runner">Starts the program.</param>
/// <param name="environment">The variables a start of the build tool has.</param>
/// <param name="program">The program's assembly.</param>
/// <param name="sdkOf">The folder of the SDK a build run in a folder runs; or why it is none.</param>
internal sealed class CSharpBuildTool(IProcessRunner runner, IReadOnlyDictionary<string, string?> environment, string program, Func<string, CancellationToken, Task<(string? Folder, string? Why)>> sdkOf) : IKeptWhileBound
{
    /// <summary>The program's assembly, beside this one.</summary>
    public static string Program { get; } = Path.Combine(AppContext.BaseDirectory, "dssharness-buildtool.dll");

    /// <summary>Each program running, by the folder of the SDK whose MSBuild it answers with, and the folder whose file-based apps alone it is asked of; none of the one all projects share.</summary>
    private readonly Dictionary<(string Sdk, string? From), ToolServer> _running = [];

    /// <summary>Each folder a file-based app of which the shared program did not answer of: its apps are asked of a program of its own from then on.</summary>
    private readonly HashSet<(string Sdk, string From)> _own = [];

    /// <summary>Why each question left to a start of its own was, by its project, not known yet to be the program's lack.</summary>
    private readonly Dictionary<string, string> _left = new(StringComparer.Ordinal);

    /// <summary>What is to be said, in order: once of a project, by the first question of it left, and once of a program that has gone.</summary>
    private readonly List<string> _said = [];

    /// <summary>Each project already said to be left to starts of its own.</summary>
    private readonly HashSet<string> _told = new(StringComparer.Ordinal);

    /// <summary>Each program that has gone, none started in its place again until the tree is bound.</summary>
    private readonly HashSet<(string Sdk, string? From)> _gone = [];

    /// <summary>Whether a file the programs read may have moved since the last question.</summary>
    private bool _moved;

    /// <summary>Each program that is to read anew before its next question.</summary>
    private readonly HashSet<(string Sdk, string? From)> _stale = [];

    /// <summary>The member of a build's answer that says how many evaluations it cost beside MSBuild's own.</summary>
    internal const string ComparedMember = "Compared";

    /// <summary>
    /// How many evaluations the programs made to tell whether a project another refers to is evaluated alike in each folder, since this began: it grows with the projects, not with what each refers to, where their files
    /// read nothing by the folder.
    /// </summary>
    internal int Compared { get; private set; }

    /// <summary>Has each program read what it is asked of anew: a restore writes what an evaluation imports.</summary>
    public void Moved() => _moved = true;

    /// <summary>The folder of the SDK a build run in <paramref name="folder"/> runs, whose MSBuild is asked of a project there; null where it cannot be told.</summary>
    /// <param name="folder">The folder.</param>
    /// <param name="cancellationToken">Stops what is asked for it.</param>
    public async Task<string?> SdkAsync(string folder, CancellationToken cancellationToken) => (await sdkOf(folder, cancellationToken).ConfigureAwait(false)).Folder;

    /// <summary>
    /// What MSBuild answers <paramref name="arguments"/> of the project at <paramref name="project"/>, as a start of it given
    /// <paramref name="carried"/> before them would, <paramref name="listed"/> asked beside; null where it is not answered here.
    /// </summary>
    /// <param name="project">The project file's full path.</param>
    /// <param name="carried">What the project's response files give its evaluation.</param>
    /// <param name="arguments">What the run asks.</param>
    /// <param name="listed">What it asks by a response file, an argument each.</param>
    /// <param name="from">The folder the run is started from.</param>
    /// <param name="unfiled">The app the project is of, where it is no file: its text is asked of, and that of each it refers to.</param>
    /// <param name="cancellationToken">Stops it.</param>
    public async Task<JsonPart?> AskAsync(string project, IReadOnlyList<string> carried, IReadOnlyList<string> arguments, IReadOnlyList<string> listed, string from, CSharpApp? unfiled, CancellationToken cancellationToken)
    {
        if (Question(project, carried, arguments, listed, from) is null || await SdkAsync(from, cancellationToken).ConfigureAwait(false) is not { } sdk)
        {
            return null;
        }

        if (_moved)
        {
            _moved = false;
            _stale.UnionWith(_running.Keys);
        }

        // No start is given a project that is no file: what the program all share leaves to one - an evaluation by the folder it stands in, above all - is asked of a program started in the app's own folder.
        if (unfiled is null || !_own.Contains((sdk, from)))
        {
            var answered = await AskedAsync((sdk, null)).ConfigureAwait(false);

            if (answered is not null || unfiled is null)
            {
                return answered;
            }

            _own.Add((sdk, from));
        }

        return await AskedAsync((sdk, from)).ConfigureAwait(false);

        async Task<JsonPart?> AskedAsync((string Sdk, string? From) of)
        {
            if (_gone.Contains(of) || Question(project, carried, arguments, listed, from) is not var (method, asked))
            {
                return null;
            }

            if (unfiled is not null)
            {
                asked["unfiled"] = new JsonObject(unfiled.Projects.Select(one => KeyValuePair.Create(one.Path, (JsonNode?)one.Text)));
            }

            try
            {
                if (_running.TryGetValue(of, out var stale) && _stale.Remove(of))
                {
                    await stale.AskAsync("renew", new JsonObject { ["project"] = project, ["from"] = from }, cancellationToken).ConfigureAwait(false);
                }

                if (!_running.TryGetValue(of, out var running))
                {
                    // One of a folder's own stands at a time: the projects are asked in the order of their paths, a folder's apps together, so another folder's is done with, and started again only where a later turn asks there.
                    if (of.From is not null && _running.Keys.FirstOrDefault(one => one.From is not null) is { From: not null } done && _running.Remove(done, out var ending))
                    {
                        _stale.Remove(done);
                        _said.AddRange(await EndedAsync(ending, NamedOf(done)).ConfigureAwait(false) is { } unwell ? [unwell] : []);
                    }

                    _running[of] = running = ToolServer.Start(
                        runner,
                        new ProcessRequest { FileName = CSharpProjects.Dotnet, Arguments = ["exec", program, .. of.From is null ? (string[])[] : ["own"], sdk], WorkingDirectory = from, Environment = environment },
                        new LanguageServerProtocol(),
                        cancellationToken: cancellationToken);
                }

                var answer = await running.AskAsync(method, asked, cancellationToken).ConfigureAwait(false);
                Compared += answer is { } told && told.TryGetProperty(ComparedMember, out var compared) ? compared.GetInt32() : 0;
                _left.Remove(project);
                return answer;
            }
            catch (ToolServerException ex) when (ex.Refused is { } refused)
            {
                _left[project] = refused;
                return null;
            }
            catch (ToolServerException ex)
            {
                _gone.Add(of);
                _said.Add($"{NamedOf(of)}, answers no more, so {(of.From is null ? "each question of them is a start of the build tool's own" : "no file-based app there is asked of any more")}: {CodeGraphBind.OnOneLine(ex.Message)}");
                return null;
            }
        }
    }

    /// <summary>What a program is called: the one all projects of an SDK share, or one of a folder's own.</summary>
    private static string NamedOf((string Sdk, string? From) of)
        => $"the program C#'s projects are asked of MSBuild through, of the SDK at '{of.Sdk}'{(of.From is null ? string.Empty : $", for the file-based apps in '{of.From}'")}";

    /// <summary>Takes how the start of its own ended that the last question of <paramref name="project"/> was left to: one that failed too is the project's failure, nothing of the program's.</summary>
    /// <param name="project">The project file's full path.</param>
    /// <param name="answered">Whether that start answered it.</param>
    /// <param name="of">The project it is said of, where <paramref name="project"/> is a file of the tool's own made to ask of that one.</param>
    public void Started(string project, bool answered, string of)
    {
        if (_left.Remove(project, out var why) && answered && _told.Add(of))
        {
            _said.Add($"'{of}' is asked by starts of the build tool's own, for the program C#'s projects are asked of MSBuild through did not answer of it: {CodeGraphBind.OnOneLine(why)}");
        }
    }

    /// <summary>Why the last question of <paramref name="project"/> was not answered, where no start of its own can answer it: what MSBuild said, or that the program is gone.</summary>
    /// <param name="project">The project's path.</param>
    public string Unanswered(string project)
        => _left.Remove(project, out var why) ? why : "the program C#'s projects are asked of MSBuild through answers no more, and the project of a file-based app is no file another run could be given";

    /// <inheritdoc/>
    /// <remarks>Each program ended whatever the end of another met; one that could not be, or that another failure ended, is said, for what it answered stands. What of a question they did not answer is said with it.</remarks>
    public async Task<IReadOnlyList<string>> LetGoAsync()
    {
        var running = _running.ToList();
        _running.Clear();

        // All of them are waited for, whatever the end of one raises.
        var ended = await Task.WhenAll(running.Select(one => EndedAsync(one.Value, NamedOf(one.Key)))).ConfigureAwait(false);
        var said = _said.Concat(ended.OfType<string>()).ToList();
        _said.Clear();
        _told.Clear();
        _gone.Clear();
        _own.Clear();
        _left.Clear();
        _stale.Clear();
        _moved = false;
        return said;
    }

    /// <summary>Ends <paramref name="one"/>, called <paramref name="named"/>: null, or what is to be said of an end that was not well.</summary>
    internal static async Task<string?> EndedAsync(ToolServer one, string named)
    {
        return await one.EndAsync().ConfigureAwait(false) is { } why
            ? $"{named}, did not end well: {CodeGraphBind.OnOneLine(why)}"
            : null;
    }

    /// <summary>
    /// The question as the program takes it: what is evaluated or built, under which global properties - what the response
    /// files give, then the run's own, the last of a name winning, as MSBuild reads a command line's - and what of it is
    /// asked. Null where an argument is none of a property, a target, a preprocessed project's file or what is asked of it.
    /// </summary>
    private static (string Method, JsonObject Asked)? Question(string project, IReadOnlyList<string> carried, IReadOnlyList<string> arguments, IReadOnlyList<string> listed, string from)
    {
        const string Target = "-t:", Into = "-pp:", Property = "-getProperty:", Item = "-getItem:";
        var switches = new List<string>(carried);
        var (properties, items) = (new JsonArray(), new JsonArray());
        string? target = null, into = null;

        foreach (var argument in arguments.Concat(listed))
        {
            Work.Step();

            if (argument.StartsWith(Target, StringComparison.Ordinal))
            {
                target = argument[Target.Length..];
            }
            else if (argument.StartsWith(Into, StringComparison.Ordinal))
            {
                into = argument[Into.Length..];
            }
            else if (argument.StartsWith(Property, StringComparison.Ordinal))
            {
                properties.Add(argument[Property.Length..]);
            }
            else if (argument.StartsWith(Item, StringComparison.Ordinal))
            {
                items.Add(argument[Item.Length..]);
            }
            else
            {
                switches.Add(argument);
            }
        }

        if (MSBuildResponseFiles.GlobalProperties(switches) is not { } given)
        {
            return null;
        }

        var asked = new JsonObject { ["project"] = project, ["from"] = from, ["given"] = new JsonObject(given.Select(set => KeyValuePair.Create(set.Key, (JsonNode?)set.Value))), ["properties"] = properties, ["items"] = items };

        if (into is not null)
        {
            asked["into"] = into;
            return ("preprocess", asked);
        }

        if (target is not null)
        {
            asked["target"] = target;
            return ("build", asked);
        }

        return ("evaluate", asked);
    }
}
