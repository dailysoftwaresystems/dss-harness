namespace DssHarness.Core.Processes;

/// <summary>
/// Raised when a requested executable is not installed or not on PATH.
/// Distinct from a non-zero exit code: the tool never ran, so callers can
/// report "the instrument could not run" rather than "the command failed".
/// </summary>
/// <param name="fileName">The program as it was asked for.</param>
/// <param name="innerException">What the operating system said, where a start was tried.</param>
/// <param name="standIn">What stands in its place, as <see cref="Platform.IFilePermissions.StandIn"/> says it; <see langword="null"/> where nothing does.</param>
public sealed class ExecutableNotFoundException(string fileName, Exception? innerException = null, string? standIn = null)
    : ProgramStartException(fileName, standIn is null ? Describe(fileName) : $"{Describe(fileName).TrimEnd('.')}: {standIn}.", innerException)
{
    /// <summary>A name is looked up on PATH; a path is not, so for a path the file itself is what is missing.</summary>
    private static string Describe(string fileName)
        => ProcessRunner.IsPath(fileName)
            ? $"Executable '{fileName}' does not exist."
            : $"Executable '{fileName}' was not found on PATH.";
}
