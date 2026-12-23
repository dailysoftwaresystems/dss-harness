using System.Text;
using System.Text.Json;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;

namespace DssHarness.Tests;

/// <summary>
/// Visual Studio as its installer's vswhere and cmd.exe running vcvarsall.bat show it, with neither
/// installed: an instance in a directory of its own, holding a vcvarsall.bat, and a capture that
/// writes beside the batch file what cmd.exe's own <c>set</c> would, in the UTF-16 it writes under
/// <c>/u</c>.
/// </summary>
/// <remarks>
/// What the capture starts from is what cmd.exe would have: a PATH and a PROMPT of its own, and every
/// variable the request sets over them. vcvarsall.bat then puts its tools ahead on PATH and sets
/// INCLUDE, LIB, the tools version and the processor it set up for.
/// </remarks>
internal sealed class ScriptedVisualStudio : IProcessRunner, IDisposable
{
    /// <summary>The instance's version, as its installer reports it.</summary>
    public const string InstallationVersion = "18.0.11205.157";

    /// <summary>The C++ tools version vcvarsall.bat sets up.</summary>
    public const string ToolsVersion = "14.50.35717";

    /// <summary>
    /// The PATH cmd.exe starts with where the request sets none: a whole path on the system the suite runs on, as cmd.exe's
    /// is on Windows, so a walk of it looks in it there - never one read from where a command starts, which a walk that
    /// does not know that passes by (ProcessRunner.WholeDirectories) - and holds none of the programs a row asks for.
    /// </summary>
    public static string ShellPath { get; } = OperatingSystem.IsWindows() ? @"C:\Windows\system32" : "/absent/windows/system32";

    private readonly TempDirectory _instance = new();
    private readonly List<ProcessRequest> _captures = [];
    private readonly List<ProcessRequest> _probes = [];

    public ScriptedVisualStudio()
    {
        _instance.WriteFile(Path.Combine("VC", "Auxiliary", "Build", "vcvarsall.bat"), "@echo off\r\n");
    }

    /// <summary>Where the instance is.</summary>
    public string InstallationPath => _instance.Path;

    /// <summary>The instance as a survey of the machine reports it.</summary>
    public DeveloperEnvironmentCheck Found => DeveloperEnvironmentCheck.Installed(InstallationPath, InstallationVersion);

    /// <summary>What vswhere prints; the instance, when left out.</summary>
    public string? Instances { get; init; }

    /// <summary>What vswhere exits with.</summary>
    public int VsWhereExitCode { get; init; }

    /// <summary>What the batch file writes to <c>exit.txt</c>: vcvarsall.bat's exit code.</summary>
    public string ExitCode { get; init; } = "0";

    /// <summary>What vcvarsall.bat printed, as the bytes its log holds.</summary>
    public byte[] Log { get; init; } = [];

    /// <summary>What <c>VSCMD_ARG_TGT_ARCH</c> says after; the processor asked for, when left out.</summary>
    public string? ReportedTarget { get; init; }

    /// <summary>
    /// What <c>VCToolsVersion</c> says after; when left out, the toolset <c>-vcvars_ver=</c> asked for, or
    /// <see cref="ToolsVersion"/> where none was.
    /// </summary>
    public string? ReportedToolsVersion { get; init; }

    /// <summary>Whether cmd.exe never ran the batch file, and so wrote nothing beside it.</summary>
    public bool WritesNothing { get; init; }

    /// <summary>Whether the batch file stopped before its last <c>set</c>, leaving no listing of what came after.</summary>
    public bool WritesNoListingAfter { get; init; }

    /// <summary>Whether cmd.exe is nowhere to be started.</summary>
    public bool ShellMissing { get; init; }

    /// <summary>
    /// What each capture waits on before it writes anything, given which capture it is - the first is
    /// 0 - and what stops it; nothing, when left out.
    /// </summary>
    public Func<int, CancellationToken, Task>? Holding { get; init; }

    /// <summary>Every capture started, in order.</summary>
    public IReadOnlyList<ProcessRequest> Captures
    {
        get
        {
            lock (_captures)
            {
                return [.. _captures];
            }
        }
    }

    /// <summary>Every time vswhere was asked, in order.</summary>
    public IReadOnlyList<ProcessRequest> Probes
    {
        get
        {
            lock (_probes)
            {
                return [.. _probes];
            }
        }
    }

    /// <summary>The directory vcvarsall.bat puts first on PATH for a build for <paramref name="target"/>.</summary>
    /// <param name="target">What <c>VSCMD_ARG_TGT_ARCH</c> says: <c>x64</c>, <c>arm64</c>.</param>
    public string BinFor(string target) => Path.Combine(InstallationPath, "VC", "Tools", "MSVC", ToolsVersion, "bin", "Hostx64", target);

    /// <summary>
    /// Puts <paramref name="programs"/> in the directory vcvarsall.bat puts first on PATH for a build for
    /// <paramref name="target"/>, as Visual Studio carries cl, link, and CMake and Ninja with its CMake component.
    /// </summary>
    /// <param name="target">What <c>VSCMD_ARG_TGT_ARCH</c> says: <c>x64</c>, <c>arm64</c>.</param>
    /// <param name="programs">The programs, by name.</param>
    public ScriptedVisualStudio Carrying(string target, params string[] programs)
    {
        foreach (var program in programs)
        {
            _instance.WriteProgram(System.IO.Path.GetRelativePath(_instance.Path, BinFor(target)), program);
        }

        return this;
    }

    /// <summary>
    /// Installs the MSVC toolsets <paramref name="toolsets"/> in the instance, each a directory of its own under
    /// <c>VC\Tools\MSVC</c>, as Visual Studio's installer lays them out side by side.
    /// </summary>
    /// <param name="toolsets">The toolsets, as the directories are named.</param>
    public ScriptedVisualStudio WithToolsets(params string[] toolsets)
    {
        foreach (var toolset in toolsets)
        {
            Directory.CreateDirectory(Path.Combine(InstallationPath, "VC", "Tools", "MSVC", toolset));
        }

        return this;
    }

    /// <summary>The INCLUDE vcvarsall.bat sets.</summary>
    public string Include => Path.Combine(InstallationPath, "VC", "Tools", "MSVC", ToolsVersion, "include");

    public async Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();

        if (string.Equals(request.FileName, DeveloperEnvironmentProbe.VsWherePath, StringComparison.OrdinalIgnoreCase))
        {
            lock (_probes)
            {
                _probes.Add(request);
            }

            var answer = Instances ?? JsonSerializer.Serialize(new[] { new { installationPath = InstallationPath, installationVersion = InstallationVersion } });

            return new ProcessResult(VsWhereExitCode, answer, VsWhereExitCode == 0 ? string.Empty : "vswhere: no instances", TimeSpan.Zero, TimedOut: false);
        }

        int index;

        lock (_captures)
        {
            index = _captures.Count;
            _captures.Add(request);
        }

        if (Holding is { } holding)
        {
            await holding(index, cancellationToken);
        }

        if (ShellMissing)
        {
            throw new ExecutableNotFoundException(request.FileName);
        }

        if (WritesNothing)
        {
            return new ProcessResult(1, string.Empty, "The system cannot find the path specified.", TimeSpan.Zero, TimedOut: false);
        }

        var directory = request.WorkingDirectory!;

        // Split as cmd.exe splits call's arguments, at spaces and at '=': vcvarsall.bat reads -vcvars_ver and then the
        // toolset as two arguments.
        var arguments = request.Environment[DeveloperEnvironmentProvider.ArgumentsVariable]!.Split([' ', '='], StringSplitOptions.RemoveEmptyEntries);
        var target = VisualStudioArchitecture.Target(arguments[0]);
        var asked = arguments.Length == 3 && string.Equals(arguments[1], "-vcvars_ver", StringComparison.Ordinal) ? arguments[2] : null;

        var before = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["PATH"] = ShellPath, ["PROMPT"] = "$P$G" };

        foreach (var (name, value) in request.Environment)
        {
            if (value is not null)
            {
                before[name] = value;
            }
        }

        var after = new Dictionary<string, string>(before, StringComparer.OrdinalIgnoreCase)
        {
            ["PATH"] = BinFor(target) + System.IO.Path.PathSeparator + before["PATH"],
            ["INCLUDE"] = Include,
            ["LIB"] = Path.Combine(InstallationPath, "VC", "Tools", "MSVC", ToolsVersion, "lib", target),
            ["VCToolsVersion"] = ReportedToolsVersion ?? asked ?? ToolsVersion,
            ["VSCMD_ARG_TGT_ARCH"] = ReportedTarget ?? target,
            ["VSCMD_VER"] = "18.0.0",
        };

        File.WriteAllBytes(Path.Combine(directory, "before.env"), Encoding.Unicode.GetBytes(Listing(before)));

        if (!WritesNoListingAfter)
        {
            File.WriteAllBytes(Path.Combine(directory, "after.env"), Encoding.Unicode.GetBytes(Listing(after)));
        }

        File.WriteAllBytes(Path.Combine(directory, "exit.txt"), Encoding.Unicode.GetBytes(ExitCode + "\r\n"));
        File.WriteAllBytes(Path.Combine(directory, "vcvarsall.log"), Log);

        return new ProcessResult(0, string.Empty, string.Empty, TimeSpan.Zero, TimedOut: false);
    }

    public DssHarness.Core.Hosts.ProgramLocation Locate(string command) => new(command, DssHarness.Core.Hosts.ProgramFound.OnPath, command);

    public DssHarness.Core.Hosts.ProgramLocation Locate(string command, string startsIn) => Locate(command);

    public void Dispose() => _instance.Dispose();

    /// <summary>A provider that sets up this instance, on a Windows machine with <paramref name="processor"/>.</summary>
    /// <param name="processor">The machine's processor.</param>
    /// <param name="fileSystem">What it writes and reads the capture through; the real one when left out.</param>
    /// <param name="output">Where it says what it warns about; nowhere anyone reads, when left out.</param>
    /// <param name="clock">The clock a capture that lasts is waited on; the machine's own when left out.</param>
    public DeveloperEnvironmentProvider Provider(string processor = "x86_64", IFileSystem? fileSystem = null, IHarnessOutput? output = null, TimeProvider? clock = null)
        => new(
            HostDoubles.Platform(PlatformId.Windows, processor),
            this,
            fileSystem ?? new PhysicalFileSystem(FilePermissionsFactory.Create()),
            output ?? new HarnessFactory().Output,
            clock);

    /// <summary>A survey of a Windows machine on which this is how Visual Studio's installer and instances answer.</summary>
    /// <param name="fileSystem">What the instances' toolsets are listed through; the real one when left out.</param>
    public DeveloperEnvironmentProbe Probe(IFileSystem? fileSystem = null)
        => new(HostDoubles.Platform(PlatformId.Windows), this, fileSystem ?? new PhysicalFileSystem(FilePermissionsFactory.Create()));

    /// <summary>What <c>set</c> lists: one <c>NAME=value</c> to a line.</summary>
    private static string Listing(Dictionary<string, string> variables)
        => string.Concat(variables.Select(pair => $"{pair.Key}={pair.Value}\r\n"));
}
