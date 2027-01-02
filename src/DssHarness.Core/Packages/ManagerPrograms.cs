using DssHarness.Core.Agents.ClaudeCode;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;

namespace DssHarness.Core.Packages;

/// <summary>A program to start: its file, and the words that lead every start of it - the script, where Node.js runs one.</summary>
/// <param name="File">The file, whole.</param>
/// <param name="Leading">The words before every other.</param>
internal sealed record ManagerProgram(string File, IReadOnlyList<string> Leading);

/// <summary>
/// Finds each package manager on this machine's PATH as what really starts. On Linux and macOS that is the file of its name. On
/// Windows a manager is mostly a batch file, whose words cmd.exe would read a second time, so it is never started: what it starts is -
/// npm as npm itself says (<see cref="NpmClient"/>), pnpm and Yarn by the file their package manager wrote (<see cref="NodeShims"/>).
/// </summary>
/// <param name="processRunner">Asks npm which npm it starts.</param>
/// <param name="fileSystem">Reads a batch file.</param>
/// <param name="isExecutable">Whether a file is one this machine starts.</param>
/// <param name="platform">The system this is.</param>
/// <param name="environment">Reads a variable: the PATH.</param>
internal sealed class ManagerPrograms(
    IProcessRunner processRunner,
    IFileSystem fileSystem,
    Func<string, bool> isExecutable,
    IHostPlatform platform,
    Func<string, string?> environment)
{
    private readonly IProcessRunner _processRunner = processRunner;
    private readonly IFileSystem _fileSystem = fileSystem;
    private readonly Func<string, bool> _isExecutable = isExecutable;
    private readonly bool _windows = platform.Current == PlatformId.Windows;
    private readonly IHostPlatform _platform = platform;
    private readonly Func<string, string?> _environment = environment;

    /// <summary>Finds <paramref name="name"/>, or says as a clause why there is nothing to start.</summary>
    /// <param name="name">The program's name.</param>
    /// <param name="say">Says what a stop of npm could not reach or end.</param>
    /// <param name="cancellationToken">Ends the finding.</param>
    public async Task<(ManagerProgram? Program, string? Missing)> FindAsync(string name, Action<string> say, CancellationToken cancellationToken)
    {
        if (name == PackageManagers.Npm.Program)
        {
            var found = await new NpmClient(_processRunner, _fileSystem, _isExecutable, _platform, _environment).FindAsync(say, cancellationToken: cancellationToken).ConfigureAwait(false);

            return found.Npm is { } npm ? (new(npm.Program, npm.Leading), null) : (null, found.Missing);
        }

        var path = _environment(ProcessRunner.PathVariable);
        IReadOnlyList<string> names = _windows ? [$"{name}.exe", $"{name}.cmd"] : [name];
        var located = ProcessRunner.Located(name, names, path, _windows, _isExecutable);

        if (located.Path is not { } file)
        {
            return (null, $"{located.Unstarted($"no {name} is on the PATH")}. Looked for: {string.Join(" and ", names)}");
        }

        if (!BatchFiles.Is(file))
        {
            return (new(file, []), null);
        }

        var text = _fileSystem.ReadAllText(file);

        if (NodeShims.ReadProgram(file, text) is { } program && _isExecutable(program))
        {
            return (new(program, []), null);
        }

        if (NodeShims.Read(file, text) is { } shim && _fileSystem.IsFileOrUnlooked(shim.Script))
        {
            var beside = Path.Combine(Path.GetDirectoryName(file)!, "node.exe");
            var node = _isExecutable(beside) ? beside : ProcessRunner.Located("node", ["node.exe"], path, _windows, _isExecutable).Path;

            return node is null ? (null, $"'{file}' is on the PATH, but no node.exe is beside it or on the PATH to start what it starts") : (new(node, [shim.Script]), null);
        }

        return (null, $"'{file}' is on the PATH, a batch file that starts no script or program this tool can tell and that is there: install {name} anew with its install scripts, or put its .exe on the PATH");
    }
}
