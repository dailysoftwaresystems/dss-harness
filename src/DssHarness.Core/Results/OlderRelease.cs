namespace DssHarness.Core.Results;

/// <summary>
/// The one owner of what a record in a shape only a release up to 0.7.2 wrote is refused with: this build reads none by a
/// path of its own and turns none into its own shape. Each reader refuses such a record where it meets it, naming its file,
/// with nothing changed; what tells the shape - a schema, a document kept whole, a member - is the reader's, and the words
/// are these.
/// </summary>
internal static class OlderRelease
{
    /// <summary>Why a record is not read, said of it as its subject.</summary>
    /// <param name="shape">What tells such a release wrote it: <c>its schema is 1</c>.</param>
    public static string Wrote(string shape)
        => $"{shape}, which only a release up to 0.7.2 wrote, and this build reads no record of such a release";

    /// <summary>As <see cref="Wrote"/>, of a record of a run, with what is left to do with the run.</summary>
    /// <param name="shape">What tells such a release wrote it.</param>
    public static string BeganTheRun(string shape)
        => $"{Wrote(shape)} - finish the run with that release, or delete it with '{Hosts.ToolPackage.Command} {Orchestration.OrchestratorService.DeleteCommand}'";
}
