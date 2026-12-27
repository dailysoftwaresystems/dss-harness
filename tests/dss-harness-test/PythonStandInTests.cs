using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using DssHarness.Core.Hosts;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;

namespace DssHarness.Tests;

/// <summary>
/// The <c>python.exe</c> Windows keeps where no Python is installed is no Python to any look or start of the tool: an app execution alias that only leads to the Microsoft Store, told by what it starts,
/// made here as Windows makes one.
/// </summary>
public sealed class PythonStandInTests
{
    /// <summary>What Windows' own alias of a Python that is not installed starts.</summary>
    private const string Redirector = @"C:\Program Files\WindowsApps\Microsoft.DesktopAppInstaller_1.0_x64__8wekyb3d8bbwe\AppInstallerPythonRedirector.exe";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>The Python a name finds on this machine says its version: whatever is found by it is one, never an entry in its place.</summary>
    [Theory]
    [InlineData("python3")]
    [InlineData("python")]
    public async Task APythonFoundOnThisMachine_IsOneThatRuns(string name)
    {
        var located = PythonTools.Runner.Locate(name);

        if (located.Path is null)
        {
            Assert.Equal(ProgramFound.Nowhere, located.Found);
            await Assert.ThrowsAsync<ExecutableNotFoundException>(() => PythonTools.Runner.RunAsync(new ProcessRequest { FileName = name, Arguments = ["--version"] }, Token));
            return;
        }

        var said = await PythonTools.Runner.RunAsync(new ProcessRequest { FileName = located.Path, Arguments = ["--version"] }, Token);
        Assert.True(said.Succeeded, $"'{located.Path}' ended {said.ExitCode}: {said.StandardOutput}{said.StandardError}");
    }

    /// <summary>
    /// An alias to Windows' redirector is passed by for the Python after it on the PATH; alone, nothing is found and nothing starts, by its name or its path, and each says the entry it met. An alias of
    /// the same name to a Python is one, and so is a file, and an alias of another name to the redirector is not looked into.
    /// </summary>
    [Fact]
    [SupportedOSPlatform("windows")]
    public async Task AnAliasThatOnlyLeadsToTheStore_IsPassedBy_AndNamedWhereNoPythonIsFound()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows keeps an app execution alias.");
        using var temp = new TempDirectory();
        var permissions = FilePermissionsFactory.Create();
        var stub = Alias(temp.WriteFile(Path.Combine("apps", "python.exe"), string.Empty), Redirector);
        var managed = Alias(temp.WriteFile(Path.Combine("managed", "python.exe"), string.Empty), @"C:\Program Files\WindowsApps\PythonSoftwareFoundation.PythonManager_1.0_x64__a\python.exe");
        var other = Alias(temp.WriteFile(Path.Combine("other", "tool.exe"), string.Empty), Redirector);
        var file = temp.WriteFile(Path.Combine("file", "python.exe"), "a program");
        var said = $"'{stub}' is no Python: it is what Windows keeps in the place of one that is not installed, which only leads to the Microsoft Store";

        Assert.Equal((false, true, true, true), (permissions.IsExecutable(stub), permissions.IsExecutable(managed), permissions.IsExecutable(other), permissions.IsExecutable(file)));
        Assert.Equal((true, false, false, false), (permissions.StandsIn(stub), permissions.StandsIn(managed), permissions.StandsIn(other), permissions.StandsIn(file)));

        Assert.Equal(new ProgramLocation("python", ProgramFound.OnPath, file), Located(stub, file));
        Assert.Equal(new ProgramLocation("python", ProgramFound.Nowhere, Reason: said), Located(stub));
        Assert.Equal(new ProgramLocation("python", ProgramFound.Nowhere), Located(other));
        Assert.Equal(new ProgramLocation(stub, ProgramFound.Nowhere, Reason: said), PythonTools.Runner.Locate(stub));

        var named = await Assert.ThrowsAsync<ExecutableNotFoundException>(() => StartAsync("python"));
        Assert.Equal($"Executable 'python' was not found on PATH: {said}.", named.Message);
        var whole = await Assert.ThrowsAsync<ProgramStartException>(() => StartAsync(stub));
        Assert.Equal($"{said}.", whole.Message);

        ProgramLocation Located(params string[] files)
            => ProcessRunner.Located("python", ["python"], string.Join(';', files.Select(Path.GetDirectoryName)), windows: true, permissions.IsExecutable, standsIn: permissions.StandsIn);

        Task<ProcessResult> StartAsync(string program)
            => PythonTools.Runner.RunAsync(
                new ProcessRequest { FileName = program, Arguments = ["--version"], Environment = new Dictionary<string, string?> { ["PATH"] = Path.GetDirectoryName(stub) } }, Token);
    }

    /// <summary>Makes the empty file at <paramref name="path"/> an app execution alias that starts <paramref name="program"/>, as Windows keeps one.</summary>
    [SupportedOSPlatform("windows")]
    private static string Alias(string path, string program)
    {
        const uint SetReparsePoint = 0x000900A4;
        var data = WindowsLinksTests.Aliased(3, "A.Package_a", "A.Package_a!App", program, "0");

        using var handle = File.OpenHandle(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        return DeviceIoControl(handle, SetReparsePoint, data, (uint)data.Length, IntPtr.Zero, 0, out _, IntPtr.Zero) ? path : throw new Win32Exception();
    }

    [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(SafeHandle device, uint code, byte[] given, uint length, IntPtr answer, uint answerLength, out uint written, IntPtr overlapped);
}
