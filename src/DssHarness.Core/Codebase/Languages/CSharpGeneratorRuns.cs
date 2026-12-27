using System.Text.Json.Nodes;
using DssHarness.Core.Codebase.ToolServers;
using DssHarness.Core.Json;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// The program each C# project's generators are run through (<c>DssHarness.BuildTool</c>, given a compiler), one process for each compiler while one tree is bound - of that bind alone
/// (<see cref="CodeGraphBind"/>), in its isolation and until its stop -, where a start of the compiler for each project costs several times its run: the same compiler over the same command line, in the same folder and
/// variables. What it does not answer is run by a start of the compiler as before, and said (<see cref="LetGoAsync"/>): a project whose run ended the program - by its generators, or by waiting for ever -, with each other
/// that has the same analyzers, the rest run by another process of it; a run that does not end as a start's does; and all of them where the program does not run.
/// </summary>
/// <param name="runner">Starts the program.</param>
/// <param name="environment">The variables a start of the compiler has.</param>
/// <param name="program">The program's assembly.</param>
internal sealed class CSharpGeneratorRuns(IProcessRunner runner, IReadOnlyDictionary<string, string?> environment, string program) : IKeptWhileBound
{
    /// <summary>What the runtime is told stands beside the program: nothing, so a generator is never handed an assembly of this tool's.</summary>
    private readonly string _alone = Path.ChangeExtension(program, ".compiler.deps.json");

    /// <summary>Each program running, by its compiler.</summary>
    private readonly Dictionary<string, ToolServer> _running = new(StringComparer.Ordinal);

    /// <summary>Each compiler whose program does not run: none is started for it again until the tree is bound.</summary>
    private readonly HashSet<string> _gone = new(StringComparer.Ordinal);

    /// <summary>The analyzers of each run that ended a program, by what they are together: no program runs them again.</summary>
    private readonly HashSet<string> _ending = new(StringComparer.Ordinal);

    /// <summary>What is to be said, in order.</summary>
    private readonly List<string> _said = [];

    /// <summary>Each project already said to be left to a start.</summary>
    private readonly HashSet<string> _told = new(StringComparer.Ordinal);

    /// <summary>What takes away each folder of copies the programs run analyzers from.</summary>
    private readonly List<Action> _copied = [];

    /// <summary>Has a folder of analyzers' copies, which a program may hold open, taken away by <paramref name="remove"/> once every program has ended.</summary>
    /// <param name="remove">Removes it, whether it is there or not.</param>
    public void Copied(Action remove) => _copied.Add(remove);

    /// <summary>What the compiler at <paramref name="compiler"/> ended with over <paramref name="arguments"/>; null where a start of it is to run them.</summary>
    /// <param name="project">The project file's full path.</param>
    /// <param name="compiler">The compiler's assembly.</param>
    /// <param name="arguments">Its command line.</param>
    /// <param name="analyzers">Each analyzer the command line names, together.</param>
    /// <param name="from">The folder a start of it is made in.</param>
    /// <param name="cancellationToken">Stops it.</param>
    public async Task<ProcessResult?> RunAsync(string project, string compiler, IReadOnlyList<string> arguments, string analyzers, string from, CancellationToken cancellationToken)
    {
        if (_gone.Contains(compiler) || _ending.Contains(analyzers))
        {
            return null;
        }

        if (!_running.TryGetValue(compiler, out var running))
        {
            running = ToolServer.Start(
                runner,
                new ProcessRequest { FileName = CSharpProjects.Dotnet, Arguments = ["exec", "--depsfile", _alone, program, "compiler", compiler], WorkingDirectory = from, Environment = environment },
                new LanguageServerProtocol(),
                cancellationToken: cancellationToken);
            _running[compiler] = running;

            try
            {
                await running.AskAsync("ready", new JsonObject { ["project"] = project, ["from"] = from }, cancellationToken).ConfigureAwait(false);
            }
            catch (ToolServerException ex)
            {
                _gone.Add(compiler);
                _said.Add($"{Named(compiler)}, does not run, so each project's are run by a start of its compiler: {CodeGraphBind.OnOneLine(ex.Message)}");
                await EndAsync(compiler).ConfigureAwait(false);
                return null;
            }
        }

        try
        {
            var asked = new JsonObject { ["project"] = project, ["from"] = from, ["arguments"] = new JsonArray([.. arguments.Select(argument => (JsonNode?)argument)]) };
            var answer = (await running.AskAsync("compile", asked, cancellationToken).ConfigureAwait(false))!.Value;

            if (answer.TryGetProperty("full", out _))
            {
                // It says all it loaded has taken its memory: the next run is another's, begun anew.
                await EndAsync(compiler).ConfigureAwait(false);
            }

            return new ProcessResult(answer.GetProperty("exit").GetInt32(), answer.GetProperty("output").GetString()!, answer.GetProperty("error").GetString()!, TimeSpan.Zero, TimedOut: false);
        }
        catch (ToolServerException ex) when (ex.Refused is { } refused)
        {
            Unlike(project, refused);
            return null;
        }
        catch (ToolServerException ex)
        {
            _ending.Add(analyzers);
            _said.Add($"the generators of '{project}' are run by a start of its compiler, as are those of each project that has the same, for the program that runs C#'s generators ended as it ran them, by them or by what those of a project before had left running: {CodeGraphBind.OnOneLine(ex.Message)}");
            await EndAsync(compiler).ConfigureAwait(false);
            return null;
        }
    }

    /// <summary>Has it said that the generators of <paramref name="project"/> did not run through the program as a start runs them.</summary>
    /// <param name="project">The project file's full path.</param>
    /// <param name="why">What the program's run said.</param>
    public void Unlike(string project, string why)
    {
        if (_told.Add(project))
        {
            _said.Add($"the generators of '{project}' are run by a start of its compiler, for the program that runs C#'s generators did not run them as that does: {CodeGraphBind.OnOneLine(why)}");
        }
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyList<string>> LetGoAsync()
    {
        // All of them are waited for, whatever the end of one raises, and what each says is added once all have ended: two may end at once.
        var running = _running.ToList();
        _running.Clear();
        _said.AddRange((await Task.WhenAll(running.Select(one => CSharpBuildTool.EndedAsync(one.Value, Named(one.Key)))).ConfigureAwait(false)).OfType<string>());

        foreach (var remove in _copied)
        {
            Work.Step();

            try
            {
                remove();
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                // A program that could not be ended holds one, which is said of it: the project's next run finds the copy there, or takes it away.
            }
        }

        var said = _said.ToList();
        _copied.Clear();
        _said.Clear();
        _told.Clear();
        _gone.Clear();
        _ending.Clear();
        return said;
    }

    /// <summary>Ends the program of <paramref name="compiler"/>, what is to be said of its end kept.</summary>
    private async Task EndAsync(string compiler)
    {
        if (_running.Remove(compiler, out var running) && await CSharpBuildTool.EndedAsync(running, Named(compiler)).ConfigureAwait(false) is { } said)
        {
            _said.Add(said);
        }
    }

    private static string Named(string compiler) => $"the program that runs C#'s generators, by the compiler at '{compiler}'";
}
