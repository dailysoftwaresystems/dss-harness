using DssHarness.Core.Codebase;
using DssHarness.Core.Codebase.Languages;
using DssHarness.Core.Codebase.MSBuild;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;

namespace DssHarness.Tests;

/// <summary>The restore of C#'s projects before the graph reads them: a person's own that holds left as it is, and one start for all that need one.</summary>
public sealed class CSharpRestoreTests : IDisposable
{
    private readonly TempDirectory _temp = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <inheritdoc/>
    public void Dispose() => _temp.Dispose();

    /// <summary>
    /// A solution whose projects refer to each other, restored by the person with the machine's own build tool: no restore starts, and what theirs wrote stays byte for byte.
    /// With none restored, or one, one restore is started for all that need it, which leaves the one that holds as it is, and after which each holds as a person's does. Red where a project that
    /// refers to another is never taken for restored, each is restored by itself, or a restore writes beside those its project refers to.
    /// </summary>
    [Theory]
    [InlineData("Shop.slnx", 3)]
    [InlineData("One/One.csproj", 1)]
    [InlineData(null, 0)]
    public async Task ProjectsThatReferToEachOther_KeepAPersonsRestore_AndTheOthersAreRestoredByOneStart(string? restored, int held)
    {
        var framework = $"net{Environment.Version.Major}.{Environment.Version.Minor}";
        string Project(params string[] references) => $"<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>{framework}</TargetFramework></PropertyGroup><ItemGroup>{string.Concat(references.Select(name => $"<ProjectReference Include=\"../{name}/{name}.csproj\" />"))}</ItemGroup></Project>\n";
        _ = CSharpTrees.Write(
            _temp,
            ("One/One.csproj", Project()),
            ("Two/Two.csproj", Project("One")),
            ("A b;c%/A b;c%.csproj", Project("Two", "One")),
            ("Directory.Build.props", "<Project />\n"),
            ("Directory.Build.targets", "<Project />\n"),
            ("Directory.Packages.props", "<Project />\n"),
            ("nuget.config", "<configuration><packageSources><clear /></packageSources></configuration>\n"),
            ("Shop.slnx", "<Solution><Project Path=\"One/One.csproj\" /><Project Path=\"Two/Two.csproj\" /><Project Path=\"A b;c%/A b;c%.csproj\" /></Solution>\n"));
        string[] projects = [.. new[] { "One", "Two", "A b;c%" }.Select(name => _temp.Combine(name, name + ".csproj"))];
        var machine = new Started(new HarnessFactory().ProcessRunner);

        if (restored is not null)
        {
            var run = await machine.RunAsync(new ProcessRequest { FileName = CSharpProjects.Dotnet, Arguments = ["restore", _temp.Combine([.. restored.Split('/')]), "-nologo"], WorkingDirectory = _temp.Path }, Token);
            Assert.True(run.Succeeded, run.StandardOutput + run.StandardError);
            machine.Requests.Clear();
        }

        var before = Written();
        var prepared = await PrepareAsync(machine, projects);

        Assert.Equal(held == 3 ? 0 : 1, Restores(machine.Requests).Count);
        Assert.All(prepared, one => Assert.Null(one.Value?.Doubt));
        Assert.Equal(projects.Skip(held), projects.Where(project => prepared[project] is not null));
        Assert.Equal(before, Written().Where(file => before.ContainsKey(file.Key)).ToDictionary());
        Assert.Equal(held == 3, before.Count == Written().Count);

        if (held == 3)
        {
            return;
        }

        // What it wrote holds for the next process, and what it was given to read is gone.
        Assert.False(File.Exists(Assert.Single(Restores(machine.Requests)).Arguments[1]));
        machine.Requests.Clear();
        Assert.All(await PrepareAsync(machine, projects), one => Assert.Null(one.Value));
        Assert.Empty(Restores(machine.Requests));
    }

    /// <summary>
    /// Where one of several cannot be restored, it alone is said to have failed, in the words the one start said of it, and none is started again: a source that is not reached is waited for once. One
    /// that start said nothing of is restored by itself, which says why. Red where the others carry its failure, or each is run anew.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OneOfSeveralThatCannotBeRestored_FailsAlone_InItsOwnWords(bool named)
    {
        using var build = new MsbuildDouble();
        var projects = Shops(new MsbuildProject(), new MsbuildProject { Packages = ["Gone"] }, new MsbuildProject());

        if (!named)
        {
            build.Fail(projects[1], MsbuildStep.Restore, "error : Unable to find package Gone");
        }

        var prepared = await PrepareAsync(build, projects);

        Assert.DoesNotContain("dssharness-restore-", prepared[projects[1]]!.Doubt, StringComparison.Ordinal);
        Assert.Equal(named ? ["dssharness-restore"] : ["dssharness-restore", "S1.csproj"], Restores(build.Started).Select(request => Path.GetFileName(MsbuildDouble.Given(request)[1])).Select(name => name.StartsWith("dssharness-restore-", StringComparison.Ordinal) ? "dssharness-restore" : name));
        Assert.Contains("Unable to find package Gone", prepared[projects[1]]!.Doubt, StringComparison.Ordinal);
        Assert.All([projects[0], projects[2]], one => Assert.Null(Assert.IsType<ResolverPrepared.Ran>(prepared[one]).Failed));

        // Each is said by its own command, whichever others were restored with it.
        Assert.All(projects, one => Assert.StartsWith($"dotnet msbuild {Path.GetFileName(one)} ", prepared[one]!.Command, StringComparison.Ordinal));
    }

    /// <summary>
    /// Projects whose restores take their packages from other places, or whose response files give them other properties, or that another <c>global.json</c> chooses the SDK of, are restored apart. Red where one restore gives a project another's sources, properties or SDK.
    /// </summary>
    [Fact]
    public async Task ProjectsRestoredOtherwise_AreRestoredApart()
    {
        using var build = new MsbuildDouble();
        var projects = Shops(new MsbuildProject(), new MsbuildProject(), new MsbuildProject(), new MsbuildProject(), new MsbuildProject());
        File.WriteAllText(_temp.Combine("S2", "nuget.config"), "<configuration />\n");
        File.WriteAllText(_temp.Combine("S3", "global.json"), "{}\n");
        File.WriteAllText(_temp.Combine("S4", "Directory.Build.rsp"), "-p:Shop=yes\n");

        _ = await PrepareAsync(build, projects);

        var restores = Restores(build.Started);
        Assert.Equal(4, restores.Count);
        Assert.Equal([_temp.Combine("S0"), _temp.Combine("S2"), _temp.Combine("S3"), _temp.Combine("S4")], restores.Select(request => request.WorkingDirectory).Order(StringComparer.Ordinal));
        Assert.Contains(restores, request => request.WorkingDirectory == _temp.Combine("S2") && request.Arguments.Any(argument => argument.Contains("RestoreConfigFile", StringComparison.Ordinal)));
    }

    /// <summary>What one sync's preparation, of a process of its own, answers of each of <paramref name="projects"/>.</summary>
    private async Task<IReadOnlyDictionary<string, ResolverPrepared?>> PrepareAsync(IProcessRunner build, IReadOnlyList<string> projects)
        => await new ResolverPreparation(build, []).PrepareAllAsync(new CSharpPreparation(CSharpTrees.Files, new CSharpProjects(build, CSharpTrees.Files, TestHost.System, [])), projects, _temp.Path, Token);

    private string[] Shops(params MsbuildProject[] projects)
        => [.. projects.Select((project, at) => CSharpTrees.Write(_temp, ($"S{at}/S{at}.csproj", project.Text)) is not null ? _temp.Combine($"S{at}", $"S{at}.csproj") : string.Empty)];

    /// <summary>
    /// In an account no command of this SDK has run in, one of another having made NuGet's own configuration there, where nothing can be written - as inside the isolation, its account read-only -, a project is restored, read and listed whole, and
    /// the account is left as it was. Red where any command the graph starts does the SDK's first-run work: its mark cannot be made there, and the command fails.
    /// </summary>
    [Fact]
    public async Task InAnAccountTheSdkHasNotRunIn_ThatNothingWrites_AProjectIsRestoredAndRead()
    {
        _ = CSharpTrees.Write(
            _temp,
            ("tree/One/One.csproj", $"<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net{Environment.Version.Major}.{Environment.Version.Minor}</TargetFramework></PropertyGroup></Project>\n"),
            ("tree/One/One.cs", "public class One;\n"),
            ("tree/Directory.Build.props", "<Project />\n"),
            ("tree/Directory.Build.targets", "<Project />\n"),
            ("tree/Directory.Packages.props", "<Project />\n"),
            ("tree/nuget.config", "<configuration><packageSources><clear /></packageSources></configuration>\n"),
            ("account/.nuget/NuGet/NuGet.Config", "<configuration />\n"),
            ("account/.dotnet", "a file, where the marks' folder would be made"));
        var project = _temp.Combine("tree", "One", "One.csproj");

        // Where the system can say so of a folder, nothing at all is written there; elsewhere the marks' folder alone cannot be made.
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(_temp.Combine("account"), UnixFileMode.UserRead | UnixFileMode.UserExecute);
        }

        var machine = new Started(new HarnessFactory().ProcessRunner) { Account = _temp.Combine("account") };
        var projects = new CSharpProjects(machine, CSharpTrees.Files, TestHost.System, []);

        var prepared = await new ResolverPreparation(machine, []).PrepareAllAsync(new CSharpPreparation(CSharpTrees.Files, projects), [project], _temp.Combine("tree"), Token);
        var read = await projects.AskAsync(project, CSharpProjectsTests.Intermediate(project), root: _temp.Combine("tree"), cancellationToken: Token);

        Assert.True(prepared[project] is ResolverPrepared.Ran { Failed: null }, prepared[project]?.Doubt);
        Assert.Null(read.Why);
        Assert.Null(Assert.Single(read.Builds).Why);
        Assert.Equal([".dotnet", ".nuget"], Directory.EnumerateFileSystemEntries(_temp.Combine("account")).Select(Path.GetFileName).Order(StringComparer.Ordinal));

        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(_temp.Combine("account"), UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        // The build tool started by its own assembly is given what dotnet's command gives it.
        var listing = Assert.Single(machine.Requests, request => request.Arguments.Any(argument => argument.StartsWith("-pp:", StringComparison.Ordinal)));
        var sdk = Path.GetDirectoryName(listing.Arguments[1])!;
        Assert.Equal(sdk, Path.TrimEndingDirectorySeparator(listing.Environment["MSBuildExtensionsPath"]!));
        Assert.Equal(Path.Combine(sdk, "Sdks"), listing.Environment["MSBuildSDKsPath"]);
        Assert.True(File.Exists(listing.Environment["DOTNET_HOST_PATH"]));
    }

    /// <summary>
    /// A project of several frameworks is read as one of C# where the machine sets <c>LANGUAGE</c>, as a Linux shell does for its translations: MSBuild takes the variable for the property its own evaluation
    /// leaves unset. Asked by a start of the build tool and through the one program alike. Red where that value is read as the project's language.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AProjectOfSeveralFrameworks_IsOneOfCSharp_WhereTheMachineSetsLANGUAGE(bool through)
    {
        var framework = $"net{Environment.Version.Major}.{Environment.Version.Minor}";
        _ = CSharpTrees.Write(
            _temp,
            ("One/One.csproj", $"<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFrameworks>{framework};netstandard2.1</TargetFrameworks></PropertyGroup>{CSharpTrees.WithoutItsPack(framework)}</Project>\n"),
            ("One/One.cs", "public static class One { }\n"),
            ("Directory.Build.props", "<Project />\n"),
            ("Directory.Build.targets", "<Project />\n"),
            ("Directory.Packages.props", "<Project />\n"),
            ("nuget.config", "<configuration><packageSources><clear /></packageSources></configuration>\n"));
        var project = _temp.Combine("One", "One.csproj");
        var machine = new Started(new HarnessFactory().ProcessRunner) { Language = "en_US:en" };
        var projects = new CSharpProjects(machine, CSharpTrees.Files, TestHost.System);
        var bind = CodeGraphBind.Begin();

        if (through)
        {
            projects.AskThrough(CSharpBuildTool.Program, new CSharpCompilers(machine, CSharpTrees.Files, TestHost.System).SdkFolderAsync);
        }

        var prepared = await new ResolverPreparation(machine, []).PrepareAllAsync(new CSharpPreparation(CSharpTrees.Files, projects), [project], _temp.Path, Token);
        var read = await projects.AskAsync(project, CSharpProjectsTests.Intermediate(project), root: _temp.Path, cancellationToken: Token);

        Assert.Empty(await bind.EndAsync());

        Assert.True(prepared[project] is ResolverPrepared.Ran { Failed: null }, prepared[project]?.Doubt);
        Assert.Null(read.Why);
        Assert.Equal([(framework, null), ("netstandard2.1", null)], read.Builds.Select(build => (build.TargetFramework, build.Why)));
    }

    /// <summary>
    /// A project that builds for several frameworks is restored and read by the machine's own SDK, each framework's build with the compiler command line it gives, though its own evaluation, which imports no language's
    /// targets, names no language; and its file is bound with the links of every framework's build, joined: what one framework's defines alone take in is called there, beside what all of them
    /// compile, each link once; and code is marked unread only where no framework's build takes it. Red where such a project is said to be no C# project: none of its files is bound.
    /// </summary>
    [Fact]
    public async Task AProjectOfSeveralFrameworks_WhoseOwnEvaluationNamesNoLanguage_IsReadForEach()
    {
        var framework = $"net{Environment.Version.Major}.{Environment.Version.Minor}";
        var entries = CSharpTrees.Write(
            _temp,
            ("One/One.csproj", $"<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFrameworks>{framework};netstandard2.1</TargetFrameworks></PropertyGroup>{CSharpTrees.WithoutItsPack(framework)}</Project>\n"),
            ("One/One.cs", """
                public static class One
                {
                    public static void Go()
                    {
                        Each();
                #if NETSTANDARD
                        Older();
                #else
                        Newer();
                #endif
                #if NO_BUILD_DEFINES_IT
                        Never();
                #endif
                    }

                    public static void Each() { }
                    public static void Older() { }
                    public static void Newer() { }
                }

                """),
            ("Directory.Build.props", "<Project />\n"),
            ("Directory.Build.targets", "<Project />\n"),
            ("Directory.Packages.props", "<Project />\n"),
            ("nuget.config", "<configuration><packageSources><clear /></packageSources></configuration>\n"));
        var project = _temp.Combine("One", "One.csproj");
        var machine = new HarnessFactory().ProcessRunner;
        var projects = new CSharpProjects(machine, CSharpTrees.Files, TestHost.System);

        var prepared = await new ResolverPreparation(machine, []).PrepareAllAsync(new CSharpPreparation(CSharpTrees.Files, projects), [project], _temp.Path, Token);
        var read = await projects.AskAsync(project, CSharpProjectsTests.Intermediate(project), root: _temp.Path, cancellationToken: Token);

        Assert.True(prepared[project] is ResolverPrepared.Ran { Failed: null }, prepared[project] is ResolverPrepared.Ran ran ? ran.Failed : prepared[project]?.Doubt);
        Assert.Null(read.Why);
        Assert.Equal([(framework, null), ("netstandard2.1", null)], read.Builds.Select(build => (build.TargetFramework, build.Why)));
        Assert.All(read.Builds, build => Assert.Contains(build.Arguments, argument => argument.EndsWith("One.cs", StringComparison.Ordinal)));

        var front = new CSharpSdkResolver(machine, CSharpTrees.Files, new HarnessFactory().OrchestrationStore, TestHost.System);
        var bound = await CSharpTrees.BoundByAsync(front, machine, _temp, entries);

        Assert.Equal([(12, true)], bound["One/One.cs"].Extract.Dynamic.Select(mark => (mark.Line, mark.Unread)));
        Assert.Equal(
            ["csharp:/One/One.Each()", "csharp:/One/One.Newer()", "csharp:/One/One.Older()"],
            bound["One/One.cs"].Extract.References.Where(reference => reference.From.Whole() == "csharp:/One/One.Go()").SelectMany(reference => reference.Targets!).Order(StringComparer.Ordinal));
    }

    private static List<ProcessRequest> Restores(IEnumerable<ProcessRequest> started) => [.. started.Where(request => MsbuildDouble.Verb(request) == "restore")];

    /// <summary>Every file a restore wrote below the tree, by its path, with its bytes and when it was written.</summary>
    private Dictionary<string, (string Bytes, DateTime At)> Written()
        => Directory.EnumerateFiles(_temp.Path, "*", SearchOption.AllDirectories).Where(file => file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .ToDictionary(file => file, file => (Convert.ToHexString(File.ReadAllBytes(file)), File.GetLastWriteTimeUtc(file)));

    /// <summary>The machine's own programs, what was started of them kept.</summary>
    private sealed class Started(IProcessRunner inner) : IProcessRunner
    {
        public List<ProcessRequest> Requests { get; } = [];

        /// <summary>The account folder its programs are given as <c>dotnet</c>'s; the machine's own where none is.</summary>
        public string? Account { get; init; }

        /// <summary>What its programs find <c>LANGUAGE</c> set to; as the machine has it where none is.</summary>
        public string? Language { get; init; }

        public Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
        {
            Requests.Add(request);

            if (Account is not null)
            {
                // Asserted before it starts: a command not told so would write the account's PATH and make it a certificate.
                Assert.All(DotnetFirstRun.Settings, set => Assert.Equal(set.Value, request.Environment[set.Key]));
                var packages = Environment.GetEnvironmentVariable("NUGET_PACKAGES") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".nuget", "packages");
                request = request with { Environment = new Dictionary<string, string?>(request.Environment) { ["DOTNET_CLI_HOME"] = Account, ["NUGET_PACKAGES"] = packages } };
            }

            if (Language is not null)
            {
                request = request with { Environment = new Dictionary<string, string?>(request.Environment) { ["LANGUAGE"] = Language } };
            }

            return inner.RunAsync(request, cancellationToken);
        }

        public ProgramLocation Locate(string command) => inner.Locate(command);

        public ProgramLocation Locate(string command, string startsIn) => inner.Locate(command, startsIn);
    }
}
