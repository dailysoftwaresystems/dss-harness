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
        var machine = new Started(new ProcessRunner(new HostPlatform(), FilePermissionsFactory.Create()));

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
    /// Where one of several cannot be restored, it alone is said to have failed, in its own restore's words, and it alone is restored again by itself. Red where the others carry its
    /// failure, or each is run anew.
    /// </summary>
    [Fact]
    public async Task OneOfSeveralThatCannotBeRestored_FailsAlone_InItsOwnWords()
    {
        using var build = new MsbuildDouble();
        var projects = Shops(new MsbuildProject(), new MsbuildProject { Packages = ["Gone"] }, new MsbuildProject());

        var prepared = await PrepareAsync(build, projects);

        Assert.Equal(["dssharness-restore", "S1.csproj"], Restores(build.Started).Select(request => Path.GetFileName(request.Arguments[1])).Select(name => name.StartsWith("dssharness-restore-", StringComparison.Ordinal) ? "dssharness-restore" : name));
        Assert.Contains("Unable to find package Gone", prepared[projects[1]]!.Doubt, StringComparison.Ordinal);
        Assert.All([projects[0], projects[2]], one => Assert.Null(Assert.IsType<ResolverPrepared.Ran>(prepared[one]).Failed));

        // Each is said by its own command, whichever others were restored with it.
        Assert.All(projects, one => Assert.StartsWith($"dotnet restore {one} ", prepared[one]!.Command, StringComparison.Ordinal));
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

    private static List<ProcessRequest> Restores(IEnumerable<ProcessRequest> started) => [.. started.Where(request => request.Arguments[0] == "restore")];

    /// <summary>Every file a restore wrote below the tree, by its path, with its bytes and when it was written.</summary>
    private Dictionary<string, (string Bytes, DateTime At)> Written()
        => Directory.EnumerateFiles(_temp.Path, "*", SearchOption.AllDirectories).Where(file => file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .ToDictionary(file => file, file => (Convert.ToHexString(File.ReadAllBytes(file)), File.GetLastWriteTimeUtc(file)));

    /// <summary>The machine's own programs, what was started of them kept.</summary>
    private sealed class Started(IProcessRunner inner) : IProcessRunner
    {
        public List<ProcessRequest> Requests { get; } = [];

        public Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
        {
            Requests.Add(request);
            return inner.RunAsync(request, cancellationToken);
        }

        public ProgramLocation Locate(string command) => inner.Locate(command);

        public ProgramLocation Locate(string command, string startsIn) => inner.Locate(command, startsIn);
    }
}
