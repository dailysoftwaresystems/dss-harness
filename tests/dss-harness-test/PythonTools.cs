using DssHarness.Core.Codebase.Languages;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;

namespace DssHarness.Tests;

/// <summary>The interpreter of Python a test runs a real checker by: the one <see cref="Variable"/> names, else the one on the PATH.</summary>
internal static class PythonTools
{
    /// <summary>The environment variable that names an interpreter whose environment holds mypy, where the one on the PATH does not.</summary>
    public const string Variable = "DSSHARNESS_TESTS_PYTHON";

    /// <summary>The environment variable that names the folder whose <c>node_modules</c> holds pyright, where the PATH has none.</summary>
    public const string PyrightVariable = "DSSHARNESS_TESTS_PYRIGHT";

    /// <summary>A file beside the <c>node_modules</c> that holds pyright, or the program the PATH names; the test is skipped where there is neither or no Node.js, as <see cref="WithAsync"/> skips it, and fails where a folder is named and it holds none, or the machine has no Node.js.</summary>
    public static string Pyright()
    {
        var named = Environment.GetEnvironmentVariable(PyrightVariable);
        var node = Runner.Locate("node").Path;
        HoldsPyright(named, node);
        var program = named is { Length: > 0 } folder ? Path.Combine(folder, "pyright-langserver") : Runner.Locate("pyright-langserver").Path;

        if (program is null || node is null)
        {
            BuildTools.LacksRunner("This machine has no pyright with Node.js, which a real binding of Python by it needs.");
        }

        return program ?? string.Empty;
    }

    /// <summary>Fails the test where <paramref name="folder"/>, what <see cref="PyrightVariable"/> names, holds no pyright, or the machine has no Node.js to run it: a machine that names one is meant to run it, and a skip would be green.</summary>
    /// <param name="folder">The folder; null or empty where none is named, which is no failure.</param>
    /// <param name="node">Where the machine's Node.js is; null where it has none.</param>
    internal static void HoldsPyright(string? folder, string? node)
    {
        if (string.IsNullOrEmpty(folder))
        {
            return;
        }

        Assert.True(File.Exists(Path.Combine(folder, "node_modules", "pyright", "package.json")), $"{PyrightVariable} names '{folder}', which holds no pyright.");
        Assert.True(node is not null, $"{PyrightVariable} names '{folder}', and this machine has no Node.js to run its pyright.");
    }

    /// <summary>Fails the test where <paramref name="interpreter"/>, what <see cref="Variable"/> names, did not have <paramref name="module"/>, as <see cref="HoldsPyright"/> does of pyright.</summary>
    /// <param name="interpreter">The interpreter; null or empty where none is named, which is no failure.</param>
    /// <param name="module">The module it was asked for.</param>
    internal static void NamedHolds(string? interpreter, string module)
        => Assert.True(string.IsNullOrEmpty(interpreter), $"{Variable} names '{interpreter}', which has no {module}.");

    /// <summary>Starts a real program, contained by the built tool.</summary>
    public static ProcessRunner Runner { get; } = new(new HostPlatform(), FilePermissionsFactory.Create(), CliRunner.CliProgram);

    /// <summary>The machine's own files.</summary>
    public static PhysicalFileSystem Files { get; } = new(FilePermissionsFactory.Create());

    /// <summary>
    /// The Python this machine runs a program by, whole: the first of <c>python3</c> and <c>python</c> on the PATH that says its version - never one that is only found, as an entry that leads to a store is.
    /// The test is skipped where none does, saying what each said, or fails where the machine is meant to hold every build tool (<see cref="BuildTools.Lacks(string, bool)"/>).
    /// </summary>
    /// <param name="needs">What needs it, as the reason ends: <c>a real build</c>.</param>
    public static async Task<string> RunsAsync(string needs)
    {
        var said = new List<string>();

        foreach (var name in new[] { "python3", "python" })
        {
            var located = Runner.Locate(name);

            if (located.Path is not { } path)
            {
                said.Add(located.Unstarted($"no {name} is on the PATH"));
                continue;
            }

            try
            {
                var answered = await Runner.RunAsync(new ProcessRequest { FileName = path, Arguments = ["-I", "--version"] }, TestContext.Current.CancellationToken);

                if (answered.Succeeded && answered.StandardOutput.StartsWith("Python 3.", StringComparison.Ordinal))
                {
                    return path;
                }

                said.Add($"'{path}' ends {answered.ExitCode} asked its version: {(answered.StandardOutput + answered.StandardError).Trim()}");
            }
            catch (ProgramStartException failed)
            {
                said.Add(failed.Message);
            }
        }

        BuildTools.Lacks($"This machine runs no Python 3, which {needs} needs: {string.Join("; ", said)}.");
        return string.Empty;
    }

    /// <summary>The interpreter that has the module <paramref name="module"/>; the test is skipped where none has, or fails where the machine names one that lacks it, or is meant to hold every runner (<see cref="BuildTools.LacksRunner(string)"/>).</summary>
    /// <param name="module">The module: <c>mypy</c>.</param>
    /// <param name="needs">What needs it, as the reason ends.</param>
    /// <param name="asked">The option the module is asked to end well with, having done nothing: unittest has no <c>--version</c>.</param>
    public static async Task<string> WithAsync(string module, string needs = "a real binding of Python", string asked = "--version")
    {
        foreach (var python in new[] { Environment.GetEnvironmentVariable(Variable), Runner.Locate("python3").Path, Runner.Locate("python").Path }.Where(python => !string.IsNullOrEmpty(python)))
        {
            try
            {
                if ((await Runner.RunAsync(new ProcessRequest { FileName = python!, Arguments = ["-I", "-m", module, asked] }, TestContext.Current.CancellationToken)).Succeeded)
                {
                    return python!;
                }
            }
            catch (ProgramStartException)
            {
                // No program there: the next is looked at.
            }

            // The one named comes first: no other stands in for it.
            NamedHolds(Environment.GetEnvironmentVariable(Variable), module);
        }

        BuildTools.LacksRunner($"This machine has no Python with {module}, which {needs} needs.");
        return string.Empty;
    }

    /// <summary>The machine, started in the environment of <paramref name="python"/> - in none where it is null - and with the pyright <paramref name="pyright"/> alone.</summary>
    internal sealed class Machine(string? python, string? pyright, IProcessRunner? starts = null) : IProcessRunner
    {
        /// <summary>A resolver of <paramref name="tree"/> that binds by this machine's.</summary>
        public PythonResolver Resolver(CodebaseGraphTree tree)
        {
            ArgumentNullException.ThrowIfNull(tree);
            return new(this, tree.Harness.FileSystem, tree.Store, () => new PythonInstalls(tree.Harness.FileSystem, OperatingSystem.IsWindows(), this));
        }

        public Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default) => (starts ?? Runner).RunAsync(request, cancellationToken);

        public ProgramLocation Locate(string command) => command == "node" ? Runner.Locate(command) : command == "pyright-langserver" && pyright is not null ? new(command, ProgramFound.OnPath, pyright) : new(command, ProgramFound.Nowhere);

        public ProgramLocation Locate(string command, string startsIn) => Locate(command);

        public IReadOnlyDictionary<string, string?> Sees(IReadOnlyDictionary<string, string?> environment)
            => new Dictionary<string, string?>(StringComparer.Ordinal) { ["VIRTUAL_ENV"] = python is null ? null : Path.GetDirectoryName(Path.GetDirectoryName(python)) };
    }
}
