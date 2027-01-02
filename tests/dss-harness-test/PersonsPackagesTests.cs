using System.IO.Compression;
using System.Text.Json;
using DssHarness.Core.Agents.Isolation;
using DssHarness.Core.Configuration;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;

namespace DssHarness.Tests;

/// <summary>
/// The person's packages of NuGet's laid in the isolation's own folder (<see cref="PersonsPackages"/>): which folder is theirs,
/// what a checkout names of it, and real restores inside the isolation that find them and choose no other version by them.
/// </summary>
public sealed class PersonsPackagesTests
{
    private static readonly PhysicalFileSystem Files = new(FilePermissionsFactory.Create());

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// A restore inside the isolation finds the package the person alone has, and what that needs, though no source has it;
    /// <c>$(NuGetPackageRoot)</c> names the folder it is in; a floating version, and one neither has, are the repository's source's,
    /// not the later or the nearer one the person has; and nothing of the person's folder is changed. Red where nothing is laid
    /// (NU1101), and where the person's folder is read as a source or as a fallback.
    /// </summary>
    /// <param name="major">The first number of the .NET SDK that restores.</param>
    [Theory]
    [InlineData(10)]
    [InlineData(11)]
    public async Task ARestoreInsideTheIsolation_FindsThePersonsPackages_AndChoosesNoOtherVersionByThem_ForReal(int major)
    {
        RealIsolation.NeedsADesktop();
        var dotnet = RealIsolation.Runner().Locate("dotnet").Path;
        Assert.SkipWhen(dotnet is null, "This machine has no dotnet on its PATH.");
        Assert.SkipWhen(Environment.GetEnvironmentVariable(PersonsPackages.Variable) is { Length: > 0 }, $"This machine's own packages are where {PersonsPackages.Variable} says, which is not the folder of the test's home.");
        using var temp = new TempDirectory();
        var sdk = await SdkAsync(dotnet!, major, temp.Path);
        Assert.SkipWhen(sdk is null, $"This machine has no .NET SDK {major}.");

        using var home = RealIsolation.Home();
        var platform = RealIsolation.Platform();
        _ = await RealIsolation.ProvedAsync(platform, temp.Path, system: true, "every system has one", "isolation");
        var persons = home.Combine(".nuget", "packages");
        Unpacked(persons, "own.persons", "1.0.0", "own.needed", "[1.0.0, )");
        Unpacked(persons, "own.needed", "1.0.0");
        Unpacked(persons, "own.floating", "1.5.0");
        Unpacked(persons, "own.least", "1.0.5");
        var feed = home.Combine("feed");
        Packed(feed, "own.floating", "1.2.0");
        Packed(feed, "own.least", "1.0.7");
        var launch = await RealIsolation.StepLaunchAsync(temp, home, platform, before: async kit =>
        {
            foreach (var (file, text) in new[]
            {
                ("global.json", $$"""{ "sdk": { "version": "{{sdk}}", "rollForward": "disable", "allowPrerelease": true } }"""),
                ("nuget.config", $"<configuration><packageSources><clear /><add key=\"own\" value=\"{feed}\" /></packageSources></configuration>"),
                ("Directory.Build.props", "<Project><PropertyGroup><Persons>1.0.0</Persons></PropertyGroup></Project>"),
                ("Directory.Build.targets", "<Project><PropertyGroup><Found Condition=\"Exists('$(NuGetPackageRoot)own.persons/1.0.0/own.persons.nuspec')\">yes</Found></PropertyGroup></Project>"),
                ("App.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net$(BundledNETCoreAppTargetFrameworkVersion)</TargetFramework><UseAppHost>false</UseAppHost>"
                    + "<DisableImplicitFrameworkReferences>true</DisableImplicitFrameworkReferences></PropertyGroup><ItemGroup><PackageReference Include=\"own.persons\" Version=\"$(Persons)\" />"
                    + "<PackageReference Include=\"own.floating\" Version=\"1.*\" /><PackageReference Include=\"own.least\" Version=\"1.0.1\" /></ItemGroup></Project>"),

                // Named by another project: a version a floating one passes over, though it is laid; and one that is not, for SDK 10 would take it for the
                // one asked for that nobody has.
                ("Other.props", "<Project><ItemGroup><PackageReference Include=\"own.least\" Version=\"1.0.5\" /><PackageReference Include=\"own.floating\" Version=\"1.5.0\" /></ItemGroup></Project>"),
            })
            {
                await File.WriteAllTextAsync(Path.Combine(kit.Main, file), text, Token);
            }

            await kit.Harness.CommitAllAsync(kit.Main, "a project", Token);
        });
        var config = new HarnessConfig { Worktrees = OrchestrationKit.Settings };
        var isolation = RealIsolation.Isolation(platform, launch.Kit.Harness.GitClient, launch.Kit.Harness.FileSystem, home.Path);
        var before = Held(persons);

        using var leg = await isolation.ForExecutionAsync(
            config, ExecutionGrounds.OfLeg(config, launch.Kit.Main, launch.Worktree, launch.Worktree, [], [new IsolatedStart("dotnet", "the leg starts it")]), launch.Kit.Main, Token);
        var inside = leg.ForProcess!;
        var restored = await RealIsolation.InsideAsync(inside, launch.Worktree, dotnet!, "restore", "App.csproj");

        Assert.True(restored.ExitCode == 0, $"restore exited {restored.ExitCode}: {restored.StandardOutput}{restored.StandardError}");
        using var assets = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(launch.Worktree, "obj", "project.assets.json"), Token));
        Assert.Equal(
            ["own.floating/1.2.0", "own.least/1.0.7", "own.needed/1.0.0", "own.persons/1.0.0"],
            assets.RootElement.GetProperty("libraries").EnumerateObject().Select(library => library.Name).Order(StringComparer.Ordinal));
        var laid = leg.Profile!.Environment.Single(one => one.Key == PersonsPackages.Variable).Value;
        Assert.Equal((true, false), (Directory.Exists(Path.Combine(laid, "own.floating", "1.5.0")), Directory.Exists(Path.Combine(laid, "own.least", "1.0.5"))));
        Assert.Equal("yes", (await RealIsolation.InsideAsync(inside, launch.Worktree, dotnet!, "msbuild", "App.csproj", "-getProperty:Found")).StandardOutput.Trim());
        Assert.Equal(before, Held(persons));
    }

    /// <summary>
    /// The person's folder is the one NuGet keeps theirs in: the variable's, else the one the nearest configuration at or above their
    /// checkout names, else the one their own configuration names, else NuGet's own; none where it is not there.
    /// </summary>
    [Fact]
    public void TheFolder_IsWhereNuGetKeepsThePersons_AndNoneWhereThereIsNone()
    {
        using var temp = new TempDirectory();
        var host = new HomedPlatform(temp.Combine("home"), roaming: OperatingSystem.IsWindows() ? temp.Combine("home", "roaming") : null);
        var checkout = Made("above", "main");
        string? Asked(string? variable = null) => PersonsPackages.Folder(Files, host, name => name == PersonsPackages.Variable ? variable : null, checkout);
        string Made(params string[] parts) => Directory.CreateDirectory(temp.Combine(parts)).FullName;
        void Configured(string file, string folder)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, $"<configuration><config><add key=\"GlobalPackagesFolder\" value=\"{folder}\" /></config></configuration>");
        }

        Assert.Null(Asked());
        var standing = Made("home", ".nuget", "packages");
        Assert.Equal(standing, Asked());

        // Their own configuration's, and not NuGet's own place then, though it is there.
        Configured(DotnetHome.NuGetConfiguration(host, _ => null), temp.Combine("theirs"));
        Assert.Null(Asked());
        var theirs = Made("theirs");
        Assert.Equal(theirs, Asked());

        Configured(temp.Combine("above", "nuget.config"), "kept");
        var kept = Made("above", "kept");
        Assert.Equal(kept, Asked());

        // A file that is none is passed over, as is one that names no folder.
        File.WriteAllText(temp.Combine("above", "nuget.config"), "<configuration>");
        Assert.Equal(theirs, Asked());

        var moved = Made("moved");
        Assert.Equal(moved, Asked(moved));
        Assert.Null(Asked(temp.Combine("gone")));
    }

    /// <summary>
    /// A version is named as NuGet's folder names it, a range by its lowest; one with no lowest, a floating one, and any name that is no
    /// directory's of the folder, are none.
    /// </summary>
    [Theory]
    [InlineData("Own.A", "1.2.3", "own.a/1.2.3")]
    [InlineData("own.a", "1.0", "own.a/1.0.0")]
    [InlineData("own.a", "01.2.3.0", "own.a/1.2.3")]
    [InlineData("own.a", "1.2.3.4-RC.1+sha.5", "own.a/1.2.3.4-rc.1")]
    [InlineData("own.a", "[1.2.3]", "own.a/1.2.3")]
    [InlineData("own.a", "[1.2, 2.0)", "own.a/1.2.0")]
    [InlineData("own.a", "(1.2, 2.0)", null)]
    [InlineData("own.a", "(, 2.0]", null)]
    [InlineData("own.a", "1.*", null)]
    [InlineData("own.a", "1.0.0-*", null)]
    [InlineData("own.a", "$(Version)", null)]
    [InlineData("own.a", "", null)]
    [InlineData("own.a", "1.0.0-../../x", null)]
    [InlineData("../own.a", "1.0.0", null)]
    [InlineData("..", "1.0.0", null)]
    [InlineData("own/a", "1.0.0", null)]
    public void AVersion_IsNamedAsNuGetsFolderNamesIt(string id, string range, string? named)
        => Assert.Equal(named, PersonsPackages.PackageOf(id, range) is { } package ? $"{package.Id}/{package.Version}" : null);

    /// <summary>
    /// What a checkout names: of projects restored, what their restores resolved and fetched besides, and nothing a central list
    /// names unused; of one that was not, what the files write of what it refers to, at each value its property has; and always its tools,
    /// the SDKs that are packages and its locks' packages.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void WhatACheckoutNames_IsWhatItsRestoresResolved_OrWhatItWrites(bool restored)
    {
        using var temp = new TempDirectory();
        temp.WriteFile("src/a/a.csproj", """<Project Sdk="Own.Sdk/3.0.0"><ItemGroup><PackageReference Include="own.central" /><PackageReference Include="own.child"><Version>$(Child)</Version></PackageReference></ItemGroup></Project>""");
        temp.WriteFile("Directory.Packages.props", """<Project><ItemGroup><PackageVersion Include="own.central" Version="2.0.0" /><PackageVersion Include="own.unused" Version="2.0.0" /></ItemGroup></Project>""");
        temp.WriteFile("Directory.Build.props", """<Project><PropertyGroup><Child>4.0.0</Child></PropertyGroup><PropertyGroup Condition="'$(X)' == ''"><Child>5.0.0</Child></PropertyGroup></Project>""");
        temp.WriteFile("global.json", """{ "msbuild-sdks": { "Own.Other.Sdk": "1.1.0" } }""");
        temp.WriteFile(".config/dotnet-tools.json", """{ "tools": { "own.tool": { "version": "6.0.0", "commands": ["own"] } } }""");
        temp.WriteFile("src/a/packages.lock.json", """{ "dependencies": { "net10.0": { "own.locked": { "type": "Direct", "resolved": "7.0.0", "contentHash": "AA==" }, "a": { "type": "Project" } } } }""");

        if (restored)
        {
            temp.WriteFile("src/a/obj/project.assets.json", """
                { "libraries": { "own.central/2.0.0": { "type": "package" }, "own.deep/8.0.0": { "type": "package" }, "b/1.0.0": { "type": "project" } },
                  "project": { "frameworks": { "net10.0": { "dependencies": { "Own.Central": { "target": "Package", "version": "[2.0.0, )" }, "own.float": { "target": "Package", "version": "[1.*, )" } }, "downloadDependencies": [ { "name": "Own.Pack", "version": "[9.0.0, 9.0.0]" } ] } } } }
                """);
        }

        var (packages, locked, asked) = PersonsPackages.NamedIn(
            Files, temp.Path, ["src/a/a.csproj", "Directory.Packages.props", "Directory.Build.props", "global.json", ".config/dotnet-tools.json", "src/a/packages.lock.json", "gone.props"]);

        string[] always = ["own.locked/7.0.0", "own.other.sdk/1.1.0", "own.sdk/3.0.0", "own.tool/6.0.0", "own.central/2.0.0"];
        Assert.Equal(
            always.Concat(restored ? ["own.deep/8.0.0", "own.pack/9.0.0"] : ["own.child/4.0.0", "own.child/5.0.0"]).Order(StringComparer.Ordinal),
            packages.Select(package => $"{package.Id}/{package.Version}").Order(StringComparer.Ordinal));
        Assert.Equal(new PersonsPackages.Package("own.locked", "7.0.0"), Assert.Single(locked).Key);
        Assert.Equal(
            restored ? [("own.central", "2.0.0")] : [("own.central", "2.0.0"), ("own.child", "4.0.0"), ("own.child", "5.0.0")],
            asked.OrderBy(one => $"{one.Id}/{one.Version}", StringComparer.Ordinal));
    }

    /// <summary>
    /// Laid are the packages named and those they need, however far and in a ring, each whole in the person's folder: none NuGet had not
    /// finished unpacking, and none a lock holds to other bytes; one whose <c>.nupkg</c> is gone is, as NuGet itself takes it.
    /// </summary>
    [Fact]
    public void WhatIsLaid_IsWhatIsWhole_AndWhatALockAllows()
    {
        using var temp = new TempDirectory();
        Unpacked(temp.Path, "own.a", "1.0.0", "own.b", "1.0.0");
        Unpacked(temp.Path, "own.b", "1.0.0", "own.a", "1.0.0");
        Unpacked(temp.Path, "own.part", "1.0.0", "own.a", "1.0.0");
        File.Delete(temp.Combine("own.part", "1.0.0", ".nupkg.metadata"));
        Unpacked(temp.Path, "own.held", "1.0.0");
        Unpacked(temp.Path, "own.other", "1.0.0");
        PersonsPackages.Package Of(string id) => new(id, "1.0.0");

        var laid = PersonsPackages.Closure(
            Files, temp.Path, new([Of("own.a"), Of("own.part"), Of("own.held"), Of("own.other"), Of("own.gone")], new() { [Of("own.held")] = "AA==", [Of("own.other")] = "BB==" }, []));

        Assert.Equal(["own.a", "own.b", "own.held"], laid.Select(package => package.Id).Order(StringComparer.Ordinal));
    }

    /// <summary>Of a package a project asks for at a version the person has not, or at one that is not told, none is laid: its nearest would be taken for it. One asked for at a version they have is, at each they have.</summary>
    [Theory]
    [InlineData("1.0.0", "own.a/1.0.0 own.a/2.0.0")]
    [InlineData("0.9.0", "")]
    [InlineData(null, "")]
    public void APackageAskedForAtAVersionThePersonHasNot_IsNotLaidAtAnother(string? asked, string laid)
    {
        using var temp = new TempDirectory();
        Unpacked(temp.Path, "own.a", "1.0.0");
        Unpacked(temp.Path, "own.a", "2.0.0");

        Assert.Equal(laid, string.Join(' ', PersonsPackages.Closure(Files, temp.Path, new([new("own.a", "1.0.0"), new("own.a", "2.0.0")], [], [("own.a", "2.0.0"), ("own.a", asked)]))
            .Select(package => $"{package.Id}/{package.Version}").Order(StringComparer.Ordinal)));
    }

    /// <summary>
    /// A folder that is there is left as it is, a restore's or an earlier laying's; one that is not is whole at once, a link in a package
    /// copied as none; and nothing is left where it was made, laid or not.
    /// </summary>
    [Fact]
    public async Task AFolderThatIsThere_IsLeftAsItIs_AndNothingIsLeftWhereItWasMade()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var checkout = Directory.CreateDirectory(temp.Combine("main")).FullName;
        await harness.InitializeGitRepositoryAsync(checkout, Token);
        File.WriteAllText(Path.Combine(checkout, "a.csproj"), """<Project><ItemGroup><PackageReference Include="own.a" Version="1.0.0" /></ItemGroup></Project>""");
        await harness.CommitAllAsync(checkout, "a project", Token);
        var persons = temp.Combine("persons");
        Unpacked(persons, "own.a", "1.0.0");
        Directory.CreateDirectory(temp.Combine("scope"));
        Task<(int Laid, string? Why)> LaidAsync(string into) => PersonsPackages.LayAsync(harness.FileSystem, harness.GitClient, persons, checkout, into, temp.Combine("making"), Token);

        Assert.Equal((1, null), await LaidAsync(temp.Combine("scope", "nuget")));
        Assert.Equal(Held(Path.Combine(persons, "own.a")).Length, Held(temp.Combine("scope", "nuget", "own.a")).Length);
        Assert.False(Path.Exists(temp.Combine("making")));

        Directory.Delete(temp.Combine("scope", "nuget", "own.a"), recursive: true);
        Assert.Equal((0, null), await LaidAsync(temp.Combine("scope", "nuget")));
        Assert.Empty(Directory.EnumerateFileSystemEntries(temp.Combine("scope", "nuget")));

        // The scope's own directory gone, nothing can be put in place, and that is said with its cause.
        var (none, why) = await LaidAsync(temp.Combine("gone", "nuget"));
        Assert.Equal(0, none);
        Assert.StartsWith($"the packages in '{persons}' that '{checkout}' names could not be copied for the agents' work, so its restore fetches them or finds none: ", why, StringComparison.Ordinal);
        Assert.False(Path.Exists(temp.Combine("making")));
    }

    /// <summary>The newest SDK of <paramref name="major"/> this machine has; null where it has none.</summary>
    private static async Task<string?> SdkAsync(string dotnet, int major, string directory)
        => (await RealIsolation.Runner().RunAsync(new ProcessRequest { FileName = dotnet, Arguments = ["--list-sdks"], WorkingDirectory = directory }, Token)).StandardOutput
            .Split('\n').Select(line => line.Split(' ')[0]).LastOrDefault(version => version.StartsWith($"{major}.", StringComparison.Ordinal));

    /// <summary>A package of the smallest kind, as NuGet keeps one unpacked.</summary>
    private static void Unpacked(string folder, string id, string version, string? needs = null, string? at = null)
    {
        var directory = Directory.CreateDirectory(Path.Combine(folder, id, version)).FullName;
        File.WriteAllText(Path.Combine(directory, $"{id}.nuspec"), Nuspec(id, version, needs, at));
        File.WriteAllText(Path.Combine(directory, $"{id}.{version}.nupkg.sha512"), "AA==");
        File.WriteAllText(Path.Combine(directory, ".nupkg.metadata"), """{ "version": 2, "contentHash": "AA==", "source": null }""");
    }

    /// <summary>The same package as a source holds it.</summary>
    private static void Packed(string feed, string id, string version)
    {
        Directory.CreateDirectory(feed);
        using var package = ZipFile.Open(Path.Combine(feed, $"{id}.{version}.nupkg"), ZipArchiveMode.Create);
        using var writer = new StreamWriter(package.CreateEntry($"{id}.nuspec").Open());
        writer.Write(Nuspec(id, version, null, null));
    }

    private static string Nuspec(string id, string version, string? needs, string? at)
        => $"<package><metadata><id>{id}</id><version>{version}</version><authors>a</authors><description>d</description>"
            + (needs is null ? string.Empty : $"<dependencies><dependency id=\"{needs}\" version=\"{at}\" /></dependencies>") + "</metadata></package>";

    /// <summary>Each entry below <paramref name="folder"/>, with when a file was written and what it holds.</summary>
    private static string[] Held(string folder)
        => [.. Directory.EnumerateFileSystemEntries(folder, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal)
            .Select(path => $"{path} {(File.Exists(path) ? $"{File.GetLastWriteTimeUtc(path):O} {File.ReadAllText(path)}" : string.Empty)}")];
}
