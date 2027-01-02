using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using DssHarness.Core.Hosts;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;

namespace DssHarness.Tests;

/// <summary>
/// Runs the real <c>DssHarness</c> CLI. End-to-end tests exercise the built program
/// rather than calling services directly, so argument parsing, dependency wiring and exit
/// codes are all covered by the same assertion.
/// </summary>
public static class CliRunner
{
    /// <summary>
    /// Longest a single CLI invocation may run before the test fails as hung: a guard against a hang, well above the
    /// slowest real run. The Windows arm64 runner's speed wanders threefold between runs - a check-mutations sweep of
    /// the fixture that took under a minute there ran past five, with nothing hung - and the suite's own notices name
    /// a test still running every two minutes, so a hang is named long before this ends it.
    /// </summary>
    private static readonly TimeSpan Budget = TimeSpan.FromMinutes(15);

    private static readonly Lazy<string> Built = new(LocateCliAssembly, LazyThreadSafetyMode.PublicationOnly);

    private static readonly Lazy<string> CliAssembly = new(OnTrial, LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>
    /// The variables that give a CLI <paramref name="directory"/> for this tool's per-user state, in place of the test
    /// process's own it inherits (<see cref="TestHost.UserStateDirectory"/>): for a test that reads or holds what the CLI
    /// keeps there - a hold, a record, a cache - as its own, apart from every other test's. The machine's own user keeps a
    /// settings file and records every command of theirs shares, and they are no test's: read, the count of heavy legs a
    /// developer's machine admits would put every test's legs in one queue, beside the developer's own runs, and write
    /// each test repository's history into the developer's records.
    /// </summary>
    /// <param name="directory">The directory the CLI keeps the tool's per-user state in.</param>
    public static Dictionary<string, string?> OwnUserState(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);

        return new(StringComparer.Ordinal) { [UserState.Variable] = directory };
    }

    /// <summary>The variable that names npm's cache - and with it where npm writes the log of each of its runs.</summary>
    public const string NpmCacheVariable = "npm_config_cache";

    /// <summary>
    /// The cache of npm's every CLI a test starts is given (<see cref="Request"/>), of this test process's own: below
    /// <see cref="TestHost.UserStateDirectory"/>, removed as the process ends. A CLI that finds the Claude Code a run's advisor,
    /// a step or a side-task starts asks npm where its global packages are (<c>npm root -g</c>) - a run started of a workflow
    /// that names the advisor init writes does, on a model of its first tier - and npm writes a log of each run into its
    /// cache, which is otherwise the machine user's own.
    /// </summary>
    public static string NpmCache => Path.Combine(TestHost.UserStateDirectory, "npm-cache");

    /// <summary>
    /// The CLI assembly the tests run: the build a host's DssHarness is compared with, laid as one on trial (<see cref="LaidOnTrial"/>), so what it keeps in the
    /// account's isolation directory, which no variable moves, it keeps in a folder of this test process's own.
    /// </summary>
    public static string CliAssemblyPath => CliAssembly.Value;

    /// <summary>The CLI assembly where it was built: what is read, or loaded, and never started - started there, it would read and write the machine user's own records of what launches write.</summary>
    public static string BuiltAssemblyPath => Built.Value;

    /// <summary>
    /// The program that starts that assembly, beside it, as a host starts its DssHarness: what a host whose agent is this
    /// build runs, where a test reaches one on this machine.
    /// </summary>
    public static string CliProgram => Path.ChangeExtension(CliAssembly.Value, OperatingSystem.IsWindows() ? ".exe" : null);

    /// <summary>Runs the CLI and returns its result.</summary>
    /// <param name="arguments">The command line after <c>DssHarness</c>.</param>
    /// <param name="cancellationToken">Stops the run.</param>
    /// <param name="workingDirectory">The directory the CLI starts in, or one in no repository (<see cref="Request"/>).</param>
    /// <param name="standardInput">Text the CLI reads on standard input, as a host's DssHarness reads a request.</param>
    /// <param name="environment">
    /// Variables to set for the CLI, or to remove where the value is null, over the environment it inherits - the tool's
    /// per-user state of this process's own among it (<see cref="TestHost.UserStateDirectory"/>), which a test that names
    /// a directory of its own replaces (<see cref="OwnUserState"/>), and npm's cache (<see cref="NpmCache"/>), which one
    /// that names its own replaces.
    /// </param>
    /// <param name="onErrorLine">Told each line of the CLI's standard error as it comes, for a test that goes on from what the CLI said.</param>
    public static async Task<ProcessResult> RunAsync(
        string[] arguments,
        CancellationToken cancellationToken,
        string? workingDirectory = null,
        string? standardInput = null,
        IReadOnlyDictionary<string, string?>? environment = null,
        Action<string>? onErrorLine = null)
    {
        var runner = new ProcessRunner(new HostPlatform(), FilePermissionsFactory.Create());

        var result = await runner.RunAsync(Request(arguments, workingDirectory, standardInput, environment) with { OnErrorLine = onErrorLine }, cancellationToken);

        // A hang reported as "exit code -1 was not 0" would send the reader after the
        // wrong failure.
        Assert.False(
            result.TimedOut,
            $"'{ToolPackage.Command} {string.Join(' ', arguments)}' did not finish within {Budget}.");

        SaidKeys.Hold("the command's standard output", result.StandardOutput);
        SaidKeys.Hold("the command's standard error", result.StandardError);

        return result;
    }

    /// <summary>
    /// How <see cref="RunAsync"/> starts the CLI: this suite's dotnet running the assembly, given npm's cache of this
    /// process's own (<see cref="NpmCache"/>) in the CLI's own environment - never this process's, whose variables every
    /// other program a test starts inherits - under the variables <paramref name="environment"/> sets or removes.
    /// </summary>
    /// <param name="arguments">The command line after <c>DssHarness</c>.</param>
    /// <param name="workingDirectory">
    /// The directory the CLI starts in; where none is given, one in no repository (<see cref="TestHost.TemporaryRoot"/>), never
    /// the test's own: that stands in this checkout, whose configuration and whose slot of keys are its developer's.
    /// </param>
    /// <param name="standardInput">Text the CLI reads on standard input.</param>
    /// <param name="environment">Variables to set for the CLI, or to remove where the value is null.</param>
    internal static ProcessRequest Request(
        string[] arguments,
        string? workingDirectory = null,
        string? standardInput = null,
        IReadOnlyDictionary<string, string?>? environment = null)
    {
        var given = new Dictionary<string, string?>(StringComparer.Ordinal) { [NpmCacheVariable] = NpmCache };

        foreach (var (name, value) in environment ?? new Dictionary<string, string?>(StringComparer.Ordinal))
        {
            given[name] = value;
        }

        return new ProcessRequest
        {
            FileName = TestHost.DotnetExecutable,
            Arguments = ["exec", CliAssembly.Value, .. arguments],
            WorkingDirectory = workingDirectory ?? TestHost.TemporaryRoot,
            StandardInput = standardInput,
            Environment = given,

            // Held open as the machine that reaches a host holds it: the end of a host's input is how the
            // host learns that machine has gone, so input closed at once would cancel the request.
            HoldStandardInputOpen = standardInput is not null,
            Timeout = Budget,
        };
    }

    /// <summary>
    /// Holds <paramref name="result"/> to the exit code <paramref name="expected"/>, saying what the CLI wrote to its
    /// standard error where it exited otherwise: a CI run keeps nothing of a failed test but its assertion, so an exit code
    /// alone would leave the cause of a wrong one unread.
    /// </summary>
    /// <param name="expected">The exit code the command answers with.</param>
    /// <param name="result">The CLI's run.</param>
    public static void ExitedWith(int expected, ProcessResult result)
    {
        ArgumentNullException.ThrowIfNull(result);

        Assert.True(
            result.ExitCode == expected,
            $"The CLI exited {result.ExitCode}, not {expected}; its standard error said:{Environment.NewLine}{result.StandardError}");
    }

    /// <summary>The names of the commands the root help lists, in its order.</summary>
    /// <param name="cancellationToken">Stops the run.</param>
    public static async Task<IReadOnlyList<string>> CommandsAsync(CancellationToken cancellationToken)
    {
        var result = await RunAsync(["--help"], cancellationToken);

        return [.. CommandLines(result.StandardOutput)
            .Select(line => line.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries)[0])
            .Where(name => name.Length > 0)];
    }

    /// <summary>The lines of the root help listing that describe a command.</summary>
    /// <param name="helpOutput">What the root help printed.</param>
    public static IEnumerable<string> CommandLines(string helpOutput)
    {
        ArgumentNullException.ThrowIfNull(helpOutput);

        var inCommands = false;

        foreach (var line in helpOutput.Split('\n').Select(l => l.TrimEnd('\r')))
        {
            if (line.StartsWith("Commands:", StringComparison.Ordinal))
            {
                inCommands = true;
                continue;
            }

            if (!inCommands)
            {
                continue;
            }

            if (line.Trim().Length == 0)
            {
                break;
            }

            yield return line;
        }
    }

    /// <summary>The usage line of a command's own help - the first line under <c>Usage:</c> - trimmed; none where there is none.</summary>
    /// <param name="helpOutput">What the command's own help printed.</param>
    public static string? UsageLine(string helpOutput)
    {
        ArgumentNullException.ThrowIfNull(helpOutput);

        return helpOutput
            .Split('\n')
            .SkipWhile(line => !line.StartsWith("Usage:", StringComparison.Ordinal))
            .Skip(1)
            .FirstOrDefault(line => line.Trim().Length > 0)
            ?.Trim();
    }

    /// <summary>
    /// The arguments a command takes, required or not, in order, each as the usage line of its own help writes it:
    /// <c>&lt;name&gt;</c>, <c>[&lt;name&gt;]</c>, <c>&lt;names&gt;...</c>.
    /// </summary>
    /// <param name="helpOutput">What the command's own help printed.</param>
    public static IReadOnlyList<string> Arguments(string helpOutput)
        => [.. (UsageLine(helpOutput) ?? string.Empty)
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(token => token.StartsWith('<') || token.StartsWith("[<", StringComparison.Ordinal))];

    /// <summary>How many arguments a command requires, as the usage line of its own help names them.</summary>
    /// <param name="helpOutput">What the command's own help printed.</param>
    public static int RequiredArguments(string helpOutput) => Arguments(helpOutput).Count(token => token.StartsWith('<'));

    /// <summary>
    /// Reads the CLI assembly's path from this assembly's metadata, where the build put it
    /// by asking the CLI project for its own output path, from this assembly's own directory: the
    /// two may be run elsewhere than where they were built. Guessing it from directory names
    /// breaks as soon as the output layout changes.
    /// </summary>
    private static string LocateCliAssembly()
    {
        var recorded = typeof(CliRunner).Assembly
            .GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(attribute => attribute.Key == "DssHarnessCliPath")
            ?.Value;

        Assert.False(
            string.IsNullOrEmpty(recorded),
            "This test assembly records no DssHarnessCliPath; the EmbedCliPath build target did not run.");

        var path = Path.GetFullPath(recorded, AppContext.BaseDirectory);

        Assert.True(File.Exists(path), $"The CLI assembly is not at '{path}'. Build the solution first.");
        return path;
    }

    /// <summary>The CLI laid for this test process, by its id, beside those of the processes that run now; what one that has ended left is taken away.</summary>
    private static string OnTrial()
    {
        var trials = Trials;

        foreach (var left in Directory.Exists(trials) ? Directory.GetDirectories(trials) : [])
        {
            if (int.TryParse(Path.GetFileName(left).Split('-')[0], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var id) && !Runs(id))
            {
                Remove(left);
            }
        }

        return LaidOnTrial(Environment.ProcessId.ToString("x", CultureInfo.InvariantCulture));

        static bool Runs(int id)
        {
            try
            {
                using var process = Process.GetProcessById(id);
                return id != Environment.ProcessId;
            }
            catch (ArgumentException)
            {
                return false;
            }
        }
    }

    /// <summary>Where the builds on trial are laid: beside the CLI's own build, on its volume, so each file of one is a file of the build under another name.</summary>
    private static string Trials => Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(BuiltAssemblyPath))!, OwnBuildPlace.Directories[0], OwnBuildPlace.TrialDirectory);

    /// <summary>Lays the CLI as a build on trial named <paramref name="name"/>, and gives its assembly there; it goes as this process ends.</summary>
    /// <param name="name">This process's id in hexadecimal, and what tells it from another of the process's after a hyphen.</param>
    internal static string LaidOnTrial(string name)
    {
        var from = Path.GetDirectoryName(BuiltAssemblyPath)!;
        var folder = Path.Combine(Trials, name);
        Remove(folder);

        foreach (var file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
        {
            var to = Path.Combine(folder, Path.GetRelativePath(from, file));
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            TestLinks.FileLink(to, file);
        }

        AppDomain.CurrentDomain.ProcessExit += (_, _) => Remove(folder);

        return Path.Combine(folder, Path.GetFileName(BuiltAssemblyPath));
    }

    private static void Remove(string folder)
    {
        try
        {
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, recursive: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A program a test started still runs from it: the next test process takes it away.
        }
    }
}
