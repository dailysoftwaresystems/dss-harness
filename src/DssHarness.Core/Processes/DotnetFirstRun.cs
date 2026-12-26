namespace DssHarness.Core.Processes;

/// <summary>
/// What <c>dotnet</c> does in the user's account at the first command of an SDK it has not run there (its
/// <c>FirstRunExperience</c>), kept from a child of the harness's: the global tools' folder put on the user's PATH and the
/// development certificate made, each with its mark beside (<c>~/.dotnet/&lt;version&gt;.toolpath.sentinel</c>,
/// <c>.aspNetCertificateSentinel</c>) - no work a child was started for, and none it can do inside the isolation, where the
/// account is read-only: the whole command would fail there. Of its third mark, <c>.dotnetFirstUseSentinel</c>, no setting
/// tells: a command that asks a property of the build tool (<c>-getProperty</c>) makes none, and the runtime's own
/// <c>dotnet exec</c> does nothing of it, which is how the graph starts each of its own.
/// </summary>
public static class DotnetFirstRun
{
    /// <summary>The variables a child is started with, so it does neither.</summary>
    public static IReadOnlyDictionary<string, string> Settings { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["DOTNET_ADD_GLOBAL_TOOLS_TO_PATH"] = "false",
        ["DOTNET_GENERATE_ASPNET_CERTIFICATE"] = "false",
    };
}
