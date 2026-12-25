using System.Text.Json;
using DssHarness.Core.Configuration;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;
using DssHarness.Core.Testing;
using DssHarness.Core.Testing.Affected;

namespace DssHarness.Tests;

/// <summary>
/// The hidden options of <c>test</c> a machine that asks gives the host that runs one of its legs - a work item's ask, red
/// tests to run again, what the run's work items kept, tests named, a listing asked for and each test's outcome kept - read
/// by the built CLI into the request each names, and each value it cannot read refused naming the option.
/// </summary>
public sealed partial class CliEndToEndTests
{
    /// <summary>A work item's ask this build reads, as a host is given it.</summary>
    private static readonly AffectedAsk HiddenAsk = AffectedAsk.NoGraph("items[0]", "a", [], "the run graphs no codebase");

    /// <summary>
    /// Each hidden option, given with a value this build reads, and what the leg is refused for beside it before anything is
    /// built: the refusal is its own option's, so only a request that holds what the option carried meets it.
    /// </summary>
    public static TheoryData<string[], string> HiddenOptionsRead() => new()
    {
        {
            [NamedTestsAsk.Option, Carried(new NamedTestsAsk(["Shop.CartTests.Adds"]).Carried()), "--filter", "Shop"],
            "Leg 'native' is given tests to run by name (--tests) and --filter beside them, so nothing was run: the leg runs the units that hold the tests named, and nothing else chooses among them. Give one or the other."
        },
        {
            [LegListedUnit.Option, "--filter", "Shop"],
            "Leg 'native' is asked to list its tests (--list-tests) and --filter beside it, so nothing was run: a listing runs none of its tests, and nothing chooses among them or splits them. Give one or the other."
        },
        {
            [AgainAsk.Option, Carried(new AgainAsk([new LegRedTest("Shop.CartTests.Adds")]).Carried()), "--filter", "Shop"],
            "Leg 'native' is given red tests to run again and --filter beside them, so nothing was run: the units that hold them are found in its listing (--again). Give no --filter beside it."
        },
        {
            [AffectedAsk.Option, Carried(HiddenAsk.Carried()), "--filter", "Shop"],
            "Leg 'native' is given a work item's ask and --filter beside it, so nothing was run: the units named for the item are in the ask (--affected-ask), and its changes choose the rest. Give no --filter beside it."
        },
        {
            [AffectedTogether.Option, Carried(new AffectedTogether(["Shop.CartTests"], [], null).Carried()), AffectedAsk.Option, Carried(HiddenAsk.Carried())],
            "Leg 'native' is given what the run's work items kept on it (--together) and --affected-ask beside it, so nothing was run: the leg runs what they kept, and the units every leg is given are in it. Give one or the other."
        },
    };

    /// <summary>Each hidden option that carries bytes, given bytes this build does not read, and what it is refused with.</summary>
    public static TheoryData<string[], string> HiddenOptionsUnread() => new()
    {
        {
            [NamedTestsAsk.Option, Carried("""{"schema":1,"tests":[]}"""u8.ToArray())],
            "--tests carries no tests named to run this build reads, so no test was run: it names no test."
        },
        {
            [AgainAsk.Option, Carried(JsonSerializer.SerializeToUtf8Bytes(new { schema = 2, tests = Array.Empty<object>() }))],
            "--again carries no red tests to run again this build reads, so no test was run: its schema is 2, and this build reads 1."
        },
        {
            [AffectedAsk.Option, Carried((HiddenAsk with { Schema = 2 }).Carried())],
            "--affected-ask carries no work item's ask this build reads, so no test was run: its schema is 2, and this build reads 1."
        },
        {
            [AffectedTogether.Option, Carried("""{"units":[" "],"named":[]}"""u8.ToArray())],
            "--together carries nothing this build reads as what the run's work items kept on a leg, so no test was run: it gives a unit that is empty, or spaces alone."
        },
    };

    /// <summary>
    /// A hidden option of <c>test</c> is read by the command line into the request it names, for the legs run here and a
    /// host's alike: given beside what cannot run with it, the leg is refused for that option, naming it, before anything is
    /// built. Unread, the leg would run under the filter alone, or the other option alone, and say nothing of the one the
    /// machine that asked gave - a host would run a whole suite and report it as the choice asked of it.
    /// </summary>
    /// <param name="given">The hidden option and its value, and what is given beside it.</param>
    /// <param name="refused">What the leg is refused with.</param>
    [Theory]
    [MemberData(nameof(HiddenOptionsRead))]
    public async Task AHiddenOptionOfTest_IsReadIntoTheRequestItNames(string[] given, string refused)
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;

        await InitializeEchoingLegAsync(temp, token);

        var test = await CliRunner.RunAsync([TestService.CommandName, "--no-build", "--legs", "native", .. given, "-C", temp.Path], token);

        Assert.True(test.ExitCode == HarnessExit.UsageError, $"exit {test.ExitCode}: {test.StandardError}");
        Assert.Contains(FailureLine.For(TestService.CommandName, refused), test.StandardError, StringComparison.Ordinal);
    }

    /// <summary>
    /// A hidden option of <c>test</c> given a value this build does not read is refused by the command line, naming the option
    /// and why, and no test runs: a host that ran its leg anyway would run what nobody asked of it.
    /// </summary>
    /// <param name="given">The hidden option and the value it cannot read.</param>
    /// <param name="refused">What the command is refused with.</param>
    [Theory]
    [MemberData(nameof(HiddenOptionsUnread))]
    public async Task AHiddenOptionOfTestGivenWhatItCannotRead_IsRefusedNamingIt(string[] given, string refused)
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;

        await InitializeEchoingLegAsync(temp, token);

        var test = await CliRunner.RunAsync([TestService.CommandName, "--no-build", "--legs", "native", .. given, "-C", temp.Path], token);

        Assert.True(test.ExitCode == HarnessExit.UsageError, $"exit {test.ExitCode}: {test.StandardError}");
        Assert.Contains(FailureLine.For(TestService.CommandName, refused), test.StandardError, StringComparison.Ordinal);
    }

    /// <summary>
    /// The hidden option that asks each leg's line to keep how each test came out - given a host running one leg of a work
    /// item's own test step - is read by the command line into the request: the leg's line in <c>--json</c> keeps every test
    /// its reports named, here none, saying why - its tests write no report the harness reads - and without it keeps nothing
    /// of them. Unread, a host would keep nothing for a work item's own run of a leg it runs whole, and the gate could not
    /// judge a test of it by its own outcome.
    /// </summary>
    /// <param name="asked">Whether the option is given.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheHiddenOptionAskingHowEachTestCameOut_IsReadIntoTheRequest_SoTheLineKeepsWhatItsReportsSaid(bool asked)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var platform = harness.Platform;
        var token = TestContext.Current.CancellationToken;

        await harness.InitializeHarnessAsync(temp.Path, token, new HarnessConfig
        {
            BuildConfigs = { ["debug"] = new BuildConfiguration() },
            Legs =
            {
                ["native"] = new LegConfig
                {
                    Os = platform.PlatformKey,
                    Processor = platform.Processor,
                    Config = "debug",
                    Test = new TestConfig
                    {
                        All = new TestInvocation
                        {
                            Runner = TestHost.DotnetExecutable,
                            Args = ["exec", TestHost.AssemblyPath, "ran"],
                            Env = new EnvironmentVariables { [TestHost.ChildModeVariable] = "echo-command-line" },
                            SuccessPattern = @"\[ran\]",
                        },
                    },
                },
            },
        });

        string[] given = asked ? [LegReported.Option] : [];
        var test = await CliRunner.RunAsync([TestService.CommandName, "--no-build", "--legs", "native", .. given, "--json", "-C", temp.Path], token);

        Assert.True(test.ExitCode == HarnessExit.Success, $"exit {test.ExitCode}: {test.StandardError}");

        using var document = JsonDocument.Parse(test.StandardOutput);
        var line = Assert.Single(document.RootElement.GetProperty("legs").EnumerateArray());

        Assert.Equal(
            asked ? $$"""{"tests":[],"unknown":"{{LegReported.NoReport}}"}""" : null,
            line.TryGetProperty("reported", out var reported) ? JsonSerializer.Serialize(reported) : null);
    }

    /// <summary>The base64 text a hidden option carries <paramref name="bytes"/> as.</summary>
    private static string Carried(byte[] bytes) => Convert.ToBase64String(bytes);

    /// <summary>
    /// A repository of one leg, <c>native</c>, on this machine, whose test command is a child that echoes its command line
    /// and declares no shard strategy's runner, its success the word it is given echoed, as every test command declares
    /// one: what refuses it before the build is the test service's alone.
    /// </summary>
    private static async Task InitializeEchoingLegAsync(TempDirectory temp, CancellationToken cancellationToken)
    {
        var harness = new HarnessFactory();
        var platform = harness.Platform;

        await harness.InitializeHarnessAsync(temp.Path, cancellationToken, new HarnessConfig
        {
            BuildConfigs = { ["debug"] = new BuildConfiguration() },
            Legs =
            {
                ["native"] = new LegConfig
                {
                    Os = platform.PlatformKey,
                    Processor = platform.Processor,
                    Config = "debug",
                    Test = new TestConfig
                    {
                        All = new TestInvocation
                        {
                            Runner = TestHost.DotnetExecutable,
                            Args = ["exec", TestHost.AssemblyPath, "ran"],
                            Env = new EnvironmentVariables { [TestHost.ChildModeVariable] = "echo-command-line" },
                            SuccessPattern = @"\[ran\]",
                        },
                    },
                },
            },
        });
    }
}
