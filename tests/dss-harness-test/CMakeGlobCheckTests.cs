using DssHarness.Core.Build;
using DssHarness.Core.Execution;
using DssHarness.Core.Processes;

namespace DssHarness.Tests;

/// <summary>What a CMake build's own cmake is asked of its globs with CONFIGURE_DEPENDS, and what its answer is taken for.</summary>
public sealed class CMakeGlobCheckTests
{
    /// <summary>
    /// The build's own cmake runs the script CMake wrote for its globs, in the build's directory, with the environment and
    /// the program directories the leg's phases have, inside the isolation the leg holds, as a probe of the build: one that
    /// says a glob finds otherwise, on either stream, or touches what says so, is taken for that, and one that says neither
    /// for found as it was. One that fails, or cannot be started, tells nothing, and is never taken for found as it was.
    /// </summary>
    [Theory]
    [InlineData("said on its errors", 0, "", "-- GLOB mismatch!\n", false, true, null)]
    [InlineData("said on its output", 0, "-- GLOB mismatch!\n", "", false, true, null)]
    [InlineData("touched", 0, "", "", true, true, null)]
    [InlineData("neither", 0, "", "", false, false, null)]
    [InlineData("failed", 1, "", "CMake Error: the script could not be read\n", false, false, "'{cmake} -P VerifyGlobs.cmake' exited 1")]
    [InlineData("unstarted", 0, "", "", false, false, "'{cmake}' could not be started to run 'VerifyGlobs.cmake': '{cmake}' could not be started: Text file busy")]
    public async Task TheBuildsOwnCMake_RunsItsScript_AndWhatItSaysIsTakenAsItIs(string how, int exitCode, string output, string errors, bool touches, bool otherwise, string? untold)
    {
        using var temp = new TempDirectory();
        var fileSystem = new HarnessFactory().FileSystem;
        var build = temp.Combine("build", "core-build");
        var script = temp.WriteFile(Path.Combine("build", "core-build", "CMakeFiles", CMakeGlobCheck.ScriptFileName), "# CMAKE generated file: DO NOT EDIT!\n");
        var stamp = temp.WriteFile(Path.Combine("build", "core-build", "CMakeFiles", CMakeGlobCheck.StampFileName), "checked\n");
        var cmake = temp.Combine("cmake", "bin", "cmake").Replace('\\', '/');
        var environment = new Dictionary<string, string?> { ["CC"] = "gcc" };
        var directories = new ProgramDirectories([temp.Combine("tools")], []);
        var isolation = new ProcessIsolation(new PassThroughMechanism(), new IsolationProfile([], []));
        var started = new List<ProcessRequest>();

        File.SetLastWriteTimeUtc(stamp, DateTime.UtcNow.AddHours(-9));

        var runner = new Answering(asked =>
        {
            started.Add(asked);

            if (how == "unstarted")
            {
                throw new ProgramStartException(cmake, $"'{cmake}' could not be started: Text file busy.");
            }

            if (touches)
            {
                File.SetLastWriteTimeUtc(stamp, DateTime.UtcNow);
            }

            return new ProcessResult(exitCode, output, errors, TimeSpan.Zero, TimedOut: false);
        });

        CMakeGlobsSaid? said;

        using (PhaseIsolation.Enter(isolation, WindowsDouble.Disks()))
        {
            said = await new CMakeGlobCheck(runner, fileSystem)
                .CheckAsync(build, cmake, directories, environment, UnreachedSaid.Nowhere, told: null, TestContext.Current.CancellationToken);
        }

        var request = Assert.Single(started);

        Assert.Equal(new CMakeGlobsSaid(otherwise, untold?.Replace("{cmake}", cmake, StringComparison.Ordinal)), said);
        Assert.Equal($"{cmake} -P {script} in {build}", $"{request.FileName} {string.Join(' ', request.Arguments)} in {request.WorkingDirectory}");
        Assert.Equal(isolation, request.Isolation);
        Assert.Equal(["CC=gcc"], request.Environment.Select(pair => $"{pair.Key}={pair.Value}"));
        Assert.Equal(directories, request.ProgramDirectories);
    }

    /// <summary>
    /// A build for which CMake wrote no script has no glob with CONFIGURE_DEPENDS, and nothing is asked; one whose cache
    /// names no cmake has nothing to ask with, which tells nothing, and is never taken for found as it was.
    /// </summary>
    [Theory]
    [InlineData(false, "/usr/bin/cmake")]
    [InlineData(true, null)]
    public async Task ABuildWithNoScript_OrNoCMakeNamed_IsAskedNothing(bool scripted, string? cmake)
    {
        using var temp = new TempDirectory();
        var build = temp.Combine("build", "core-build");
        var runner = new Answering(_ => throw new InvalidOperationException("Nothing was to be asked."));

        if (scripted)
        {
            temp.WriteFile(Path.Combine("build", "core-build", "CMakeFiles", CMakeGlobCheck.ScriptFileName), "# CMAKE generated file: DO NOT EDIT!\n");
        }

        var said = await new CMakeGlobCheck(runner, new HarnessFactory().FileSystem)
            .CheckAsync(build, cmake, ProgramDirectories.None, new Dictionary<string, string?>(), UnreachedSaid.Nowhere, told: null, TestContext.Current.CancellationToken);

        Assert.Equal(scripted ? new CMakeGlobsSaid(false, "its cache names no cmake (CMAKE_COMMAND) to run 'VerifyGlobs.cmake' with") : null, said);
    }

    /// <summary>Answers each program as <paramref name="answer"/> says: one it cannot start, as a runner does, in what it hands back.</summary>
    private sealed class Answering(Func<ProcessRequest, ProcessResult> answer) : IProcessRunner
    {
        public Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
        {
            try
            {
                return Task.FromResult(answer(request));
            }
            catch (ProgramStartException ex)
            {
                return Task.FromException<ProcessResult>(ex);
            }
        }

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command) => new(command, DssHarness.Core.Hosts.ProgramFound.OnPath, command);

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command, string startsIn) => Locate(command);
    }
}
