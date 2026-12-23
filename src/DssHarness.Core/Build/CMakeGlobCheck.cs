using DssHarness.Core.FileSystem;
using DssHarness.Core.Processes;

namespace DssHarness.Core.Build;

/// <summary>What a CMake build's own cmake said of its globs with <c>CONFIGURE_DEPENDS</c> (<see cref="CMakeGlobCheck"/>).</summary>
/// <param name="Otherwise">Whether one of them finds otherwise now than it did.</param>
/// <param name="Untold">Why nothing could be told of them, where nothing could; <see langword="null"/> where it was.</param>
public sealed record CMakeGlobsSaid(bool Otherwise, string? Untold);

/// <summary>
/// Asks a CMake build's own cmake - the one its cache names (<c>CMAKE_COMMAND</c>) - whether a glob with
/// <c>CONFIGURE_DEPENDS</c> that its configure ran finds otherwise now: it runs the script CMake writes for that build's
/// tool to run before each build (<c>CMakeFiles/VerifyGlobs.cmake</c>) with <c>-P</c>, as a probe of the build
/// (<see cref="BuildProbes"/>), in the build's directory and environment, inside its isolation. Where one does, the script
/// says <c>-- GLOB mismatch!</c>, as CMake 3.22.1 to 4.3.2 write it, and touches <c>CMakeFiles/cmake.verify_globs</c>, by
/// which that build's tool configures again as it next runs. Asked, and never globbed again here: CMake alone says how it
/// globs - the case of names, brackets, links - as its own version does.
/// </summary>
/// <param name="processRunner">Runs cmake.</param>
/// <param name="fileSystem">Tells whether a build has such globs, and whether the script touched what says so.</param>
/// <param name="clock">Times the wait for cmake's answer; the system's where none is given.</param>
public sealed class CMakeGlobCheck(IProcessRunner processRunner, IFileSystem fileSystem, TimeProvider? clock = null)
{
    /// <summary>What CMake writes the script in, in what it keeps of its own in a build's directory, where it has such globs.</summary>
    public const string ScriptFileName = "VerifyGlobs.cmake";

    /// <summary>What the script touches where a glob finds otherwise.</summary>
    public const string StampFileName = "cmake.verify_globs";

    /// <summary>What the script says where a glob finds otherwise.</summary>
    private const string Mismatch = "GLOB mismatch";

    /// <summary>The cache entry that names the cmake that configured a build.</summary>
    private const string CMakeCommand = "CMAKE_COMMAND";

    private readonly IProcessRunner _processRunner = processRunner;
    private readonly IFileSystem _fileSystem = fileSystem;
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    /// <summary>
    /// What the cmake of the build in <paramref name="buildDirectory"/> says of its globs; <see langword="null"/> where it has
    /// none, as CMake writes the script only for a build that has one.
    /// </summary>
    /// <param name="buildDirectory">The build's directory, whole.</param>
    /// <param name="cmake">The cmake its cache names, or <see langword="null"/> where it names none: then nothing is told.</param>
    /// <param name="programDirectories">The directories the leg's build put around its PATH.</param>
    /// <param name="environment">The environment the leg's phases run in.</param>
    /// <param name="say">
    /// Says, through the output of the caller that owns the operation, what a stop of cmake could not reach or end
    /// (<see cref="UnreachedSaying"/>).
    /// </param>
    /// <param name="told">Told where the wait for cmake stands, every <see cref="Waiting.Waits.SaidEvery"/> it lasts; nothing where null.</param>
    /// <param name="cancellationToken">Ends the probe.</param>
    /// <exception cref="IOException">What says that a glob found otherwise could not be looked up.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not look it up.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> ended the probe.</exception>
    public async Task<CMakeGlobsSaid?> CheckAsync(
        string buildDirectory,
        string? cmake,
        ProgramDirectories programDirectories,
        IReadOnlyDictionary<string, string?> environment,
        Action<string> say,
        Action<Waiting.WaitTold>? told,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(buildDirectory);
        ArgumentNullException.ThrowIfNull(programDirectories);
        ArgumentNullException.ThrowIfNull(environment);

        var script = Path.Combine(buildDirectory, CMakeBuilds.OwnDirectoryName, ScriptFileName);

        if (!_fileSystem.IsFileOrUnlooked(script))
        {
            return null;
        }

        if (string.IsNullOrWhiteSpace(cmake))
        {
            return new(false, $"its cache names no cmake ({CMakeCommand}) to run '{ScriptFileName}' with");
        }

        var stamp = Path.Combine(buildDirectory, CMakeBuilds.OwnDirectoryName, StampFileName);
        var before = _fileSystem.StandingOf(stamp)?.Written;
        ProcessResult result;

        try
        {
            result = await BuildProbes.RunAsync(
                    _processRunner,
                    new ProcessRequest
                    {
                        FileName = ProcessRunner.Anchored(cmake, buildDirectory),
                        Arguments = ["-P", script],
                        ProgramDirectories = programDirectories,
                        Environment = environment,
                        WorkingDirectory = buildDirectory,
                    },
                    $"'cmake -P {ScriptFileName}' to glob again what '{buildDirectory}' globs with CONFIGURE_DEPENDS",
                    $"'cmake -P {ScriptFileName}'",
                    say,
                    told,
                    _clock,
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (ProgramStartException ex)
        {
            return new(false, $"'{cmake}' could not be started to run '{ScriptFileName}': {ex.Message.TrimEnd('.')}");
        }

        if (!result.Succeeded)
        {
            return new(false, $"'{cmake} -P {ScriptFileName}' {(result.TimedOut ? "was ended" : $"exited {result.ExitCode}")}");
        }

        return new(
            result.StandardOutput.Contains(Mismatch, StringComparison.Ordinal)
                || result.StandardError.Contains(Mismatch, StringComparison.Ordinal)
                || before != _fileSystem.StandingOf(stamp)?.Written,
            null);
    }
}
