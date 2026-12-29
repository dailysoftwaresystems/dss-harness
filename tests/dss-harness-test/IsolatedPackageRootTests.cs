using System.IO.Compression;
using DssHarness.Core.Agents.Isolation;
using DssHarness.Core.Configuration;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;

namespace DssHarness.Tests;

/// <summary>
/// The folder the isolation has NuGet keep its packages in is named as NuGet names its own: with a separator at its end, which
/// a project that writes a path in it as <c>$(NuGetPackageRoot)some.package/1.0.0</c> takes for there.
/// </summary>
public sealed class IsolatedPackageRootTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>NuGet's packages alone are named so: every other tool is given its cache's directory as it was.</summary>
    [Fact]
    public void NuGetsPackagesAreNamedWithASeparatorAtTheEnd_AndNoOtherCacheIs()
    {
        var caches = Path.GetFullPath("caches");

        Assert.Equal(
            IsolationCaches.Declared.Select(cache => KeyValuePair.Create(
                cache.Variable, Path.Combine(caches, cache.Directory) + (cache.Variable == "NUGET_PACKAGES" ? Path.DirectorySeparatorChar : string.Empty))),
            IsolationCaches.Environment(caches));
    }

    /// <summary>
    /// A project that compiles a file of a package by its path below <c>$(NuGetPackageRoot)</c> is restored and built inside the
    /// isolation. Red where the folder is named without its separator: the path then names a folder beside it (CS2001).
    /// </summary>
    /// <param name="major">The first number of the .NET SDK that builds.</param>
    [Theory]
    [InlineData(10)]
    [InlineData(11)]
    public async Task AProjectThatNamesAFileBelowThePackageRoot_IsBuiltInsideTheIsolation_ForReal(int major)
    {
        RealIsolation.NeedsADesktop();
        var dotnet = RealIsolation.Runner().Locate("dotnet").Path;
        Assert.SkipWhen(dotnet is null, "This machine has no dotnet on its PATH.");
        using var temp = new TempDirectory();
        var listed = await RealIsolation.Runner().RunAsync(new ProcessRequest { FileName = dotnet!, Arguments = ["--list-sdks"], WorkingDirectory = temp.Path }, Token);
        var sdk = listed.StandardOutput.Split('\n').Select(line => line.Split(' ')[0]).LastOrDefault(version => version.StartsWith($"{major}.", StringComparison.Ordinal));
        Assert.SkipWhen(sdk is null, $"This machine has no .NET SDK {major}.");

        using var home = RealIsolation.Home();
        var platform = RealIsolation.Platform();
        _ = await RealIsolation.ProvedAsync(platform, temp.Path, system: true, "every system has one", "isolation");
        var feed = Directory.CreateDirectory(home.Combine("feed")).FullName;

        using (var package = await ZipFile.OpenAsync(Path.Combine(feed, "own.source.1.0.0.nupkg"), ZipArchiveMode.Create, Token))
        {
            foreach (var (name, text) in new[]
            {
                ("own.source.nuspec", "<package><metadata><id>own.source</id><version>1.0.0</version><authors>a</authors><description>d</description></metadata></package>"),
                ("shared/Own.cs", "public static class Own { }"),
            })
            {
                await using var writer = new StreamWriter(await package.CreateEntry(name).OpenAsync(Token));
                await writer.WriteAsync(text);
            }
        }

        var launch = await RealIsolation.StepLaunchAsync(temp, home, platform, before: async kit =>
        {
            foreach (var (file, text) in new[]
            {
                ("global.json", $$"""{ "sdk": { "version": "{{sdk}}", "rollForward": "disable", "allowPrerelease": true } }"""),
                ("nuget.config", $"<configuration><packageSources><clear /><add key=\"own\" value=\"{feed}\" /></packageSources></configuration>"),
                ("App.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net$(BundledNETCoreAppTargetFrameworkVersion)</TargetFramework><UseAppHost>false</UseAppHost>"
                    + "<EnableDefaultCompileItems>false</EnableDefaultCompileItems></PropertyGroup><ItemGroup><PackageReference Include=\"own.source\" Version=\"1.0.0\" />"
                    + "<Compile Include=\"$(NuGetPackageRoot)own.source/1.0.0/shared/Own.cs\" /></ItemGroup></Project>"),
            })
            {
                await File.WriteAllTextAsync(Path.Combine(kit.Main, file), text, Token);
            }

            await kit.Harness.CommitAllAsync(kit.Main, "a project", Token);
        });
        var config = new HarnessConfig { Worktrees = OrchestrationKit.Settings };
        var isolation = RealIsolation.Isolation(platform, launch.Kit.Harness.GitClient, launch.Kit.Harness.FileSystem, home.Path);

        using var leg = await isolation.ForExecutionAsync(
            config, ExecutionGrounds.OfLeg(config, launch.Kit.Main, launch.Worktree, launch.Worktree, [], [new IsolatedStart("dotnet", "the leg starts it")]), launch.Kit.Main, Token);
        var built = await RealIsolation.InsideAsync(leg.ForProcess!, launch.Worktree, dotnet!, "build", "App.csproj", "-nodeReuse:false", "-p:UseSharedCompilation=false");

        Assert.True(built.ExitCode == 0, $"the build exited {built.ExitCode}: {built.StandardOutput}{built.StandardError}");
        Assert.NotEmpty(Directory.EnumerateFiles(Path.Combine(launch.Worktree, "bin"), "App.dll", SearchOption.AllDirectories));
    }
}
