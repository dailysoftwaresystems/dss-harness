using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;

namespace DssHarness.Core.Processes;

/// <summary>
/// The home the .NET CLI and NuGet keep the user's own things in (<see cref="Variable"/>, else the user's home): where NuGet's configuration of the user is, and, for a
/// child that may not write there, a home of the harness's own that stands in for it. NuGet makes that configuration at its first use where none is there, whatever it was
/// asked (its <c>Settings.LoadDefaultSettings</c>), so in an account that never ran it every question of a project fails where the account is read-only.
/// </summary>
public static class DotnetHome
{
    /// <summary>The variable naming the home, before the user's own.</summary>
    public const string Variable = "DOTNET_CLI_HOME";

    /// <summary>The configuration NuGet itself makes: its own source, and nothing else.</summary>
    internal const string DefaultConfiguration =
        """
        <?xml version="1.0" encoding="utf-8"?>
        <configuration>
          <packageSources>
            <add key="nuget.org" value="https://api.nuget.org/v3/index.json" protocolVersion="3" />
          </packageSources>
        </configuration>

        """;

    /// <summary>What else is read below the home, which one that stands in for it leads to: the SDK's own folder, with the user's workloads, and NuGet's credential providers and further configurations.</summary>
    private static readonly string[] Theirs = [".dotnet", Path.Combine(".nuget", "plugins"), Path.Combine(".nuget", "NuGet", "config")];

    /// <summary>The home, as a child started with <paramref name="variables"/> finds it.</summary>
    /// <param name="host">The account.</param>
    /// <param name="variables">The environment.</param>
    public static string Of(IHostPlatform host, Func<string, string?> variables)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(variables);
        return variables(Variable) is { Length: > 0 } named ? named : host.HomeDirectory;
    }

    /// <summary>NuGet's configuration of the user: below the home, but on Windows in the roaming application data.</summary>
    /// <param name="host">The account.</param>
    /// <param name="variables">The environment.</param>
    public static string NuGetConfiguration(IHostPlatform host, Func<string, string?> variables)
    {
        ArgumentNullException.ThrowIfNull(host);
        return host.RoamingApplicationData is { } roaming ? Path.Combine(roaming, "NuGet", "NuGet.Config") : ConfigurationIn(Of(host, variables));
    }

    /// <summary>
    /// The home a child that may not write the user's is given in its place where NuGet's configuration of the user is not there: one below <paramref name="folder"/> with the
    /// configuration NuGet would make, and links to what else of the user's own home is read. Null where the user has one, which is read as it is, or whether they have cannot
    /// be told; and on Windows, where the variable that moves it (<c>APPDATA</c>) moves every program's folder, so no child is given one: there
    /// <see cref="DotnetFirstCommand"/> has NuGet make the user's.
    /// </summary>
    /// <param name="fileSystem">Looks at the user's, and makes the harness's.</param>
    /// <param name="host">The account.</param>
    /// <param name="variables">The environment the child inherits.</param>
    /// <param name="folder">A folder of the harness's that no such child writes.</param>
    /// <param name="cancellationToken">Stops the writing.</param>
    public static string? StandIn(IFileSystem fileSystem, IHostPlatform host, Func<string, string?> variables, string folder, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentException.ThrowIfNullOrEmpty(folder);

        try
        {
            if (host.RoamingApplicationData is not null || fileSystem.IsFileOrUnlooked(NuGetConfiguration(host, variables)))
            {
                return null;
            }

            // One for each home, for its links lead there.
            var home = Path.GetFullPath(Of(host, variables));
            var made = Path.Combine(folder, $"dotnet-{FileContentHash.OfText(home)[..12]}");
            var configuration = ConfigurationIn(made);

            if (!fileSystem.IsFileOrUnlooked(configuration) || fileSystem.ReadAllText(configuration) != DefaultConfiguration)
            {
                fileSystem.CreateDirectory(Path.GetDirectoryName(configuration)!);
                fileSystem.WriteAllTextAtomic(configuration, DefaultConfiguration, cancellationToken);
            }

            foreach (var place in Theirs)
            {
                var (link, theirs) = (Path.Combine(made, place), Path.Combine(home, place));

                if (fileSystem.IsDirectoryOrUnlooked(theirs) && !fileSystem.StandsAtNameOrUnlooked(link))
                {
                    LinkTo(fileSystem, link, theirs);
                }
            }

            return made;
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            // The child is started with the user's own home, as where it has the configuration, and says itself what it could not do.
            return null;
        }
    }

    /// <summary>NuGet's configuration in <paramref name="home"/>.</summary>
    private static string ConfigurationIn(string home) => Path.Combine(home, ".nuget", "NuGet", "NuGet.Config");

    /// <summary>Makes <paramref name="link"/> lead to <paramref name="target"/>, where no other process of the harness's has meanwhile.</summary>
    private static void LinkTo(IFileSystem fileSystem, string link, string target)
    {
        try
        {
            fileSystem.CreateDirectoryLink(link, target);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            // Another made it, or it was not made.
            if (!fileSystem.StandsAtNameOrUnlooked(link))
            {
                throw;
            }
        }
    }
}
