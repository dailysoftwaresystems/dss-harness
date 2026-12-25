using System.IO.Compression;
using DssHarness.Core.Execution;
using DssHarness.Core.Hosts;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using NSubstitute;

namespace DssHarness.Tests;

/// <summary>
/// <c>update-tool</c> made by this machine's own <c>dotnet</c>, of a tool of the same package id packed here into a folder that
/// stands for nuget.org: what the real SDKs and the real program an install writes do, where one is too old, or finds no .NET.
/// Everything is kept in a home of the test's own; nothing installed on the machine is asked, nor any network.
/// </summary>
public sealed class ToolUpdateRealTests
{
    private const string Old = "9.0.1";

    private const string New = "9.0.2";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>The SDK the tool runs on is found on this machine, whichever dotnet its PATH names first, and updates the tool, which then starts.</summary>
    [Fact]
    public async Task ATool_IsUpdatedByTheSdkFoundHere_AndStarts()
    {
        using var kit = await Kit.InstalledAsync();

        var outcome = await kit.UpdateAsync();

        Assert.True(outcome.ExitCode == HarnessExit.Success, kit.Told(outcome));
        Assert.Equal($"updated DssHarness in '{kit.Tools}' from {Old} to {New}, and it is listed there as {New} since", outcome.Message);
        Assert.Equal(New, await kit.InstalledSaysAsync());
        kit.AssertNoTrialLeft();
    }

    /// <summary>
    /// A machine whose every dotnet is older than the tool runs on - here each of this machine's that is - changes nothing,
    /// and the old tool starts.
    /// </summary>
    [Fact]
    public async Task WhereEveryDotnetIsTooOld_TheOldToolStays_AndStarts()
    {
        using var kit = await Kit.InstalledAsync();
        var older = new List<string>();

        foreach (var dotnet in kit.Dotnets)
        {
            if (!(await kit.SdksAsync(dotnet)).Any(sdk => sdk.Major >= ToolPackage.MinimumSdkMajor))
            {
                older.Add(dotnet);
            }
        }

        Assert.SkipWhen(older.Count == 0, $"Not tried: a dotnet too old for the tool, as every one of this machine has an SDK it runs on: {string.Join(", ", kit.Dotnets)}.");
        kit.Dotnets = older;

        await kit.AssertRefusedAsync("it needs the .NET 11 SDK, and this machine has ");
    }

    /// <summary>
    /// An SDK 10 refuses a package built for .NET 11, in words that name no .NET: said as what it is, nothing changed, and the
    /// old tool starts. The SDK is chosen by a global.json of the home the update runs dotnet in, beside a newer one.
    /// </summary>
    [Fact]
    public async Task AnSdkTooOldForThePackage_IsToldByWhatItDoesNotFindInIt_AndTheOldToolStays()
    {
        using var kit = await Kit.InstalledAsync();

        Assert.SkipUnless((await kit.SdksAsync(kit.Dotnet)).Any(sdk => sdk.Major == 10), $"Not tried: an SDK 10 given the package, as none stands beside the SDK the tool runs on, of {kit.Dotnet}.");
        File.WriteAllText(Path.Combine(kit.Home, "global.json"), "{ \"sdk\": { \"version\": \"10.0.100\", \"rollForward\": \"latestFeature\" } }\n");

        await kit.AssertRefusedAsync("it is built for a newer .NET than the SDK '");
    }

    /// <summary>
    /// The dotnet that updates the tool has a .NET the tool's own program does not find: it looks in the directory DOTNET_ROOT
    /// names, else the registered place or the installer's, and there an older .NET alone is. The release is put beside the old
    /// tool, does not start, and replaces nothing: the old one, which runs on what is there, still starts there.
    /// </summary>
    [Fact]
    public async Task ANetTheToolsProgramDoesNotFind_ReplacesNothing_AndTheOldToolStillStarts()
    {
        using var kit = await Kit.InstalledAsync();

        kit.Root = kit.OlderRoot();
        Assert.SkipWhen(kit.Root is null, $"Not tried: a tool's program that finds an older .NET alone, as no .NET 10 runtime stands beside the one the tool runs on, of {kit.Dotnet}.");
        Assert.Equal(Old, await kit.InstalledSaysAsync());

        await kit.AssertRefusedAsync("it was put beside the installed one and does not run on this machine, so nothing was changed (exit ");
    }

    /// <summary>A release that starts and fails at once replaces nothing, said in its own words, and the old tool starts.</summary>
    [Fact]
    public async Task AReleaseThatFailsAsItStarts_ReplacesNothing_AndTheOldToolStillStarts()
    {
        using var kit = await Kit.InstalledAsync(broken: true);

        var outcome = await kit.AssertRefusedAsync("it was put beside the installed one and does not run on this machine, so nothing was changed (exit 3): ");

        Assert.EndsWith(": broken as it starts", outcome.Message, StringComparison.Ordinal);
    }

    /// <summary>A home with the old release installed in a directory of its own, and a folder that holds both.</summary>
    private sealed class Kit : IDisposable
    {
        private readonly TempDirectory _temp = new();
        private readonly HarnessFactory _harness = new();
        private readonly ProcessRunner _runner;
        private readonly HostPlatform _platform = new();
        private string _runtime = string.Empty;

        private Kit()
        {
            var permissions = FilePermissionsFactory.Create();
            _runner = new ProcessRunner(_platform, permissions);
            Dotnets = new DotnetCopies(new LocalProgramResolver(_platform, permissions), _platform).Here();
            Home = Directory.CreateDirectory(_temp.Combine("home")).FullName;
            Feed = Directory.CreateDirectory(_temp.Combine("feed")).FullName;
        }

        /// <summary>The home every dotnet is run in, and keeps what it keeps in.</summary>
        public string Home { get; }

        /// <summary>The folder that stands for nuget.org.</summary>
        private string Feed { get; }

        /// <summary>Where the tool is installed.</summary>
        public string Tools => _temp.Combine("tools");

        /// <summary>The dotnets the update finds: this machine's, in its own order.</summary>
        public IReadOnlyList<string> Dotnets { get; set; }

        /// <summary>The first of them with an SDK the tool runs on.</summary>
        public string Dotnet { get; private set; } = string.Empty;

        /// <summary>The directory DOTNET_ROOT names to every program started; this process's own where null.</summary>
        public string? Root { get; set; }

        public static async Task<Kit> InstalledAsync(bool broken = false)
        {
            var kit = new Kit();

            try
            {
                foreach (var dotnet in kit.Dotnets)
                {
                    if ((await kit.SdksAsync(dotnet)).LastOrDefault(sdk => sdk.Major >= ToolPackage.MinimumSdkMajor) is { } sdk)
                    {
                        (kit.Dotnet, kit._runtime) = (dotnet, Path.Combine(Path.GetDirectoryName(sdk.Location)!, "shared", "Microsoft.NETCore.App"));
                        break;
                    }
                }

                Assert.True(kit.Dotnet.Length > 0, $"none of {string.Join(", ", kit.Dotnets)} has the SDK the tool runs on");

                // The old release is built for .NET 10 and rolls forward, as 0.8.0 is; this machine's own where it has no .NET 10.
                var older = kit.OlderRuntime();
                kit.Pack(Old, older ?? Path.GetDirectoryName(typeof(object).Assembly.Location)!, older is null ? Environment.Version.Major : 10, broken: false);
                kit.Pack(New, Path.GetDirectoryName(typeof(object).Assembly.Location)!, Environment.Version.Major, broken);

                var installed = await kit.RunAsync(new ProcessRequest
                {
                    FileName = kit.Dotnet,
                    Arguments = ToolPackage.ChangeArguments("install", Old, kit.Tools),
                    WorkingDirectory = kit.Home,
                });

                Assert.True(installed.Succeeded, installed.StandardOutput + installed.StandardError);
                Assert.Equal(Old, await kit.InstalledSaysAsync());
                return kit;
            }
            catch
            {
                kit.Dispose();
                throw;
            }
        }

        /// <summary>The newest .NET 10 beside the .NET the tool runs on; null where there is none.</summary>
        private string? OlderRuntime() => Newest(_runtime, "10.*");

        /// <summary>The directory of the newest version <paramref name="pattern"/> matches in <paramref name="directory"/>; null where there is none.</summary>
        private static string? Newest(string directory, string pattern)
            => Directory.EnumerateDirectories(directory, pattern)
                .Where(at => Version.TryParse(Path.GetFileName(at), out _))
                .OrderBy(at => Version.Parse(Path.GetFileName(at)))
                .LastOrDefault();

        /// <summary>
        /// A directory that holds that .NET 10 alone, by links to this machine's; null where there is none. What finds a .NET for a
        /// program there is .NET 10's own, or, where an installer left only the newer one's, that one.
        /// </summary>
        public string? OlderRoot()
        {
            if (OlderRuntime() is not { } runtime)
            {
                return null;
            }

            var root = _temp.Combine("dotnet-10");
            var real = Path.GetDirectoryName(Path.GetDirectoryName(_runtime))!;
            var finders = Path.Combine(real, "host", "fxr");
            var finder = Path.Combine(finders, Path.GetFileName(runtime));

            foreach (var target in new[] { runtime, Directory.Exists(finder) ? finder : Newest(finders, "*")! })
            {
                var link = Path.Combine(root, Path.GetRelativePath(real, target));
                Directory.CreateDirectory(Path.GetDirectoryName(link)!);

                if (OperatingSystem.IsWindows())
                {
                    TestLinks.Junction(link, target);
                }
                else
                {
                    Directory.CreateSymbolicLink(link, target);
                }
            }

            return root;
        }

        /// <summary>The SDKs one dotnet lists.</summary>
        public async Task<IReadOnlyList<SdkListing>> SdksAsync(string dotnet)
            => HostProbes.ReadSdks((await RunAsync(new ProcessRequest { FileName = dotnet, Arguments = ["--list-sdks"], WorkingDirectory = Home })).StandardOutput);

        public Task<CommandOutcome> UpdateAsync()
        {
            var table = Substitute.For<IProcessTable>();
            table.ReadAsync(Arg.Any<CancellationToken>()).Returns(new ProcessTableReading([], null));

            var copies = Substitute.For<IDotnetCopies>();
            copies.Here().Returns(Dotnets);

            return new ToolUpdateService(
                table,
                new FromTheFolder(this),
                new PublishedVersionsDouble(New),
                new RunningToolDouble(New),
                _harness.Identity,
                Substitute.For<IOwnProgram>(),
                copies,
                HostDoubles.Platform(_platform.Current, home: Home),
                _harness.Output,
                new HoldAwakeStore(_harness.FileSystem, Path.Combine(Home, "state", "hold-awake.json"))).RunAsync(new ToolUpdateRequest(ToolPath: Tools), Token);
        }

        /// <summary>Asks the update, refused as the .NET it needs is not there with <paramref name="why"/>, with the old tool where it was and starting.</summary>
        public async Task<CommandOutcome> AssertRefusedAsync(string why)
        {
            var outcome = await UpdateAsync();

            TestContext.Current.TestOutputHelper?.WriteLine(Told(outcome));
            Assert.True(outcome.ExitCode == HarnessExit.ToolMissing, Told(outcome));
            Assert.StartsWith($"DssHarness in '{Tools}' was not updated from {Old} to {New}: {why}", outcome.Message, StringComparison.Ordinal);
            Assert.Contains(outcome.Details!, line => line.StartsWith("To update it, install the .NET 11 SDK or newer (https://dotnet.microsoft.com/download)", StringComparison.Ordinal));
            Assert.Equal(Old, await InstalledSaysAsync());
            AssertNoTrialLeft();
            return outcome;
        }

        /// <summary>No program of a release put on trial is left.</summary>
        public void AssertNoTrialLeft()
        {
            var trials = Path.Combine(Home, ".dotnet", "dssharness-trial");

            Assert.Empty(Directory.Exists(trials) ? Directory.EnumerateFiles(trials, "dssharness*", SearchOption.AllDirectories) : []);
        }

        /// <summary>What the installed tool says its version is, started by the program its install wrote.</summary>
        public async Task<string> InstalledSaysAsync()
        {
            var said = await RunAsync(new ProcessRequest { FileName = Path.Combine(Tools, ToolPackage.ProgramOn(OperatingSystem.IsWindows())), Arguments = ["--version"], WorkingDirectory = Home });

            return said.Succeeded ? said.StandardOutput.Trim() : $"exit {said.ExitCode}: {said.StandardOutput}{said.StandardError}";
        }

        public string Told(CommandOutcome outcome)
            => string.Join('\n', [$"exit {outcome.ExitCode}: {outcome.Message}", .. outcome.Details ?? [], _harness.StandardOutput.ToString(), _harness.StandardError.ToString()]);

        public void Dispose() => _temp.Dispose();

        /// <summary>Runs a program with the home's own places for all dotnet keeps, nuget.org being the folder.</summary>
        public Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken? cancellationToken = null)
        {
            var environment = new Dictionary<string, string?>(request.Environment, StringComparer.Ordinal)
            {
                ["DOTNET_CLI_HOME"] = Home,
                ["NUGET_PACKAGES"] = Path.Combine(Home, "packages"),
                ["NUGET_HTTP_CACHE_PATH"] = Path.Combine(Home, "http"),
                ["NUGET_SCRATCH"] = Path.Combine(Home, "scratch"),
                ["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1",
                ["DOTNET_NOLOGO"] = "1",
                ["DOTNET_GENERATE_ASPNET_CERTIFICATE"] = "false",
                ["DOTNET_ADD_GLOBAL_TOOLS_TO_PATH"] = "false",
            };

            if (Root is not null)
            {
                environment["DOTNET_ROOT"] = Root;
            }

            return _runner.RunAsync(
                request with
                {
                    Arguments = [.. request.Arguments.Select(argument => argument == ToolPackage.Source ? Feed : argument)],
                    Environment = environment,
                },
                cancellationToken ?? Token);
        }

        /// <summary>
        /// Packs the release <paramref name="version"/>, built for the .NET <paramref name="major"/> against the runtime at
        /// <paramref name="runtime"/>: a program that says its version, or, <paramref name="broken"/>, fails as it starts.
        /// </summary>
        private void Pack(string version, string runtime, int major, bool broken)
        {
            var code = broken
                ? "System.Console.Error.WriteLine(\"broken as it starts\"); return 3;"
                : $"System.Console.WriteLine(\"{version}\"); return 0;";
            using var program = new MemoryStream();
            var made = CSharpCompilation.Create(
                "dssharness",
                [CSharpSyntaxTree.ParseText($"public static class Program {{ public static int Main() {{ {code} }} }}", cancellationToken: Token)],
                [.. new[] { "System.Private.CoreLib.dll", "System.Runtime.dll", "System.Console.dll" }.Select(name => MetadataReference.CreateFromFile(Path.Combine(runtime, name)))],
                new CSharpCompilationOptions(OutputKind.ConsoleApplication)).Emit(program, cancellationToken: Token);

            Assert.True(made.Success, string.Join('\n', made.Diagnostics));

            var folder = $"tools/net{major}.0/any/";
            using var package = new ZipArchive(File.Create(Path.Combine(Feed, $"DssHarness.{version}.nupkg")), ZipArchiveMode.Create);

            Write("DssHarness.nuspec", $"""
                <?xml version="1.0" encoding="utf-8"?>
                <package xmlns="http://schemas.microsoft.com/packaging/2013/05/nuspec.xsd"><metadata><id>DssHarness</id><version>{version}</version><authors>a</authors><description>d</description><packageTypes><packageType name="DotnetTool" /></packageTypes></metadata></package>
                """);
            Write("[Content_Types].xml", """
                <?xml version="1.0" encoding="utf-8"?>
                <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="nuspec" ContentType="application/octet" /><Default Extension="dll" ContentType="application/octet" /><Default Extension="json" ContentType="application/octet" /><Default Extension="xml" ContentType="application/octet" /></Types>
                """);
            Write(folder + "DotnetToolSettings.xml", """
                <?xml version="1.0" encoding="utf-8"?>
                <DotNetCliTool Version="1"><Commands><Command Name="dssharness" EntryPoint="dssharness.dll" Runner="dotnet" /></Commands></DotNetCliTool>
                """);
            Write(folder + "dssharness.runtimeconfig.json", $$"""
                { "runtimeOptions": { "tfm": "net{{major}}.0", "rollForward": "LatestMajor", "framework": { "name": "Microsoft.NETCore.App", "version": "{{major}}.0.0" } } }
                """);

            using var file = package.CreateEntry(folder + "dssharness.dll").Open();
            file.Write(program.ToArray());

            void Write(string name, string text)
            {
                using var writer = new StreamWriter(package.CreateEntry(name).Open());
                writer.Write(text);
            }
        }

        /// <summary>What the update starts its programs with.</summary>
        private sealed class FromTheFolder(Kit kit) : IProcessRunner
        {
            public ProgramLocation Locate(string command) => kit._runner.Locate(command);

            public ProgramLocation Locate(string command, string startsIn) => kit._runner.Locate(command, startsIn);

            public Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default) => kit.RunAsync(request, cancellationToken);
        }
    }
}
