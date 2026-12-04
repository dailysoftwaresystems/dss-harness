using System.Text.Json;
using DssHarness.Core.Configuration;
using DssHarness.Core.Mutations;
using DssHarness.Core.Results;
using DssHarness.Core.Testing;

namespace DssHarness.Tests;

/// <summary>
/// prove-affected-tests over a repository of its own, built for real by the SDK on this machine and run by a test program
/// of its own through its shard form, with no package and so no network: three arms, one whose change three test classes
/// reach, one that one reaches, and one whose only test finds what it changes by names it computes, which none of its
/// strings holds - a link the codebase graph does not hold, as the C# reader's reflection limit says, where a name a
/// string holds is followed - which the proof names as missed, with where the graph knows the test.
/// </summary>
public sealed class AffectedProofTests
{
    /// <summary>
    /// The repository's test program: its tests are the public static methods marked [Fact] of each class whose name ends in
    /// Tests, each true where it holds. It lists each - its class as its unit, its file beside it - runs those of the units
    /// in the file OWN_UNITS names, or every one, and reports what it ran, as JUnit, in each directory it is given.
    /// </summary>
    private const string Program = """
        using System.Reflection;
        using System.Xml.Linq;

        var tests = typeof(Shop.Price).Assembly.GetTypes()
            .Where(type => type.Name.EndsWith("Tests", StringComparison.Ordinal))
            .OrderBy(type => type.FullName, StringComparer.Ordinal)
            .SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.Static)
                .Where(method => method.GetCustomAttribute<Shop.FactAttribute>() is not null)
                .OrderBy(method => method.Name, StringComparer.Ordinal)
                .Select(method => (Type: type, Method: method)))
            .ToList();

        if (args.Contains("--list"))
        {
            foreach (var (type, method) in tests)
            {
                Console.WriteLine($"{type.FullName}\t{type.FullName}.{method.Name}\ttests/{type.Name}.cs");
            }

            return 0;
        }

        var units = Environment.GetEnvironmentVariable("OWN_UNITS") is { Length: > 0 } file ? File.ReadAllLines(file) : null;
        var ran = tests.Where(test => units is null || units.Contains(test.Type.FullName)).Select(test => (test.Type, test.Method, Passed: Passes(test.Method))).ToList();

        foreach (var directory in args.Where(argument => argument.StartsWith("--report=", StringComparison.Ordinal)).Select(argument => argument["--report=".Length..]).Distinct())
        {
            Directory.CreateDirectory(directory);
            new XElement(
                "testsuite",
                ran.Select(test => new XElement(
                    "testcase",
                    new XAttribute("classname", test.Type.FullName!),
                    new XAttribute("name", test.Method.Name),
                    new XAttribute("time", "0.1"),
                    test.Passed ? null : new XElement("failure", new XAttribute("message", "it does not hold")))))
                .Save(Path.Combine(directory, "shop.xml"));
        }

        var failed = ran.Count(test => !test.Passed);
        Console.WriteLine(failed == 0 ? $"{ran.Count} tests passed" : $"{failed} of {ran.Count} tests failed");

        return failed == 0 ? 0 : 1;

        static bool Passes(MethodInfo method)
        {
            try
            {
                return (bool)method.Invoke(null, null)!;
            }
            catch (TargetInvocationException)
            {
                return false;
            }
        }
        """;

    /// <summary>The repository's own files, each by its path: its code, its tests, its project and its arms.</summary>
    private static readonly Dictionary<string, string> Files = new(StringComparer.Ordinal)
    {
        ["Shop.csproj"] = """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <OutputType>Exe</OutputType>
                <TargetFramework>net$(BundledNETCoreAppTargetFrameworkVersion)</TargetFramework>
                <ImplicitUsings>enable</ImplicitUsings>
                <UseAppHost>false</UseAppHost>
                <NuGetAudit>false</NuGetAudit>
              </PropertyGroup>
            </Project>
            """,
        ["Program.cs"] = Program,
        ["src/Fact.cs"] = """
            namespace Shop;

            [AttributeUsage(AttributeTargets.Method)]
            public sealed class FactAttribute : Attribute
            {
            }
            """,
        ["src/Price.cs"] = """
            namespace Shop;

            public static class Price
            {
                public static int Of(int cents) => cents;
            }
            """,
        ["src/Cart.cs"] = """
            namespace Shop;

            public static class Cart
            {
                public static int Total(int[] cents)
                {
                    var total = 0;

                    foreach (var cent in cents)
                    {
                        total += Price.Of(cent);
                    }

                    return total;
                }
            }
            """,
        ["src/Report.cs"] = """
            namespace Shop;

            public static class Report
            {
                public static string Line(int[] cents) => $"total {Cart.Total(cents)}";
            }
            """,
        ["src/Tax.cs"] = """
            namespace Shop;

            public static class Tax
            {
                public static int Rate() => 20;
            }
            """,
        ["tests/PriceTests.cs"] = """
            namespace Shop;

            public static class PriceTests
            {
                [Fact] public static bool APrice_IsItsCents() => Price.Of(5) == 5;
            }
            """,
        ["tests/CartTests.cs"] = """
            namespace Shop;

            public static class CartTests
            {
                [Fact] public static bool ATotal_IsTheSum() => Cart.Total([1, 2]) == 3;
            }
            """,
        ["tests/ReportTests.cs"] = """
            namespace Shop;

            public static class ReportTests
            {
                [Fact] public static bool ALine_SaysTheTotal() => Report.Line([1, 2]) == "total 3";
            }
            """,
        ["tests/DynamicTests.cs"] = """
            namespace Shop;

            public static class DynamicTests
            {
                [Fact] public static bool ATaxFoundByComputedNames_IsTheRate() => (int)Type.GetType(Backwards("xaT.pohS"))!.GetMethod(Backwards("etaR"))!.Invoke(null, null)! == 20;

                private static string Backwards(string name) => string.Concat(name.Reverse());
            }
            """,
        ["mutations/arms.txt"] = """
            # Each arm the proof alone reads: its target, runner, cases and diag left out.
            A | price-of | src/Price.cs | mutations/texts/price.before | mutations/texts/price.after | TEST-RED | - | - | - | - | a price is its cents
            C | price-of | Shop.PriceTests.APrice_IsItsCents | the price
            C | price-of | Shop.CartTests.ATotal_IsTheSum | the total of prices
            C | price-of | Shop.ReportTests.ALine_SaysTheTotal | the line of the total
            G | price-of | Shop.DynamicTests.ATaxFoundByComputedNames_IsTheRate | the tax reads no price
            A | report-line | src/Report.cs | mutations/texts/line.before | mutations/texts/line.after | TEST-RED | - | - | - | - | a line says its total
            C | report-line | Shop.ReportTests.ALine_SaysTheTotal | the line
            G | report-line | Shop.CartTests.ATotal_IsTheSum | the total says no line
            A | tax-rate | src/Tax.cs | mutations/texts/tax.before | mutations/texts/tax.after | TEST-RED | - | - | - | - | the rate is found by computed names
            C | tax-rate | Shop.DynamicTests.ATaxFoundByComputedNames_IsTheRate | the rate
            """,
        ["mutations/texts/price.before"] = "=> cents;",
        ["mutations/texts/price.after"] = "=> cents + 1;",
        ["mutations/texts/line.before"] = "$\"total {",
        ["mutations/texts/line.after"] = "$\"sum {",
        ["mutations/texts/tax.before"] = "=> 20;",
        ["mutations/texts/tax.after"] = "=> 21;",
    };

    /// <summary>
    /// Each arm is made in the leg's own copy and given to the selection a work item's changes are: the arm three test
    /// classes reach selects those three of the four listed and is caught, the arm one reaches selects that one and is
    /// caught, and the arm whose test finds what it changes by computed names selects none and is missed - its test named
    /// with where the graph knows it, the change said to reach no test - so the leg fails. Each arm's proof is kept under
    /// the run's records, the tree's own files stay as they were, and the arms run in no ordinary test run.
    /// </summary>
    [Fact]
    public async Task EachArm_IsSelectedAsAWorkItemsChangesAre_AndOneWhoseTestTheGraphDoesNotReach_IsMissed()
    {
        using var temp = new TempDirectory();

        // A real build, ordered by the times of the files it writes: on a clock that steps, it proves nothing.
        using var clock = new ClockWatch();

        var harness = new HarnessFactory();

        BuildTools.Need(harness.ProcessRunner, "a real build of a test program", "dotnet");

        await harness.InitializeHarnessAsync(temp.Path, TestContext.Current.CancellationToken, Config(harness));

        foreach (var (path, text) in Files)
        {
            temp.WriteFile(path, text + "\n");
        }

        // Ignored, as a repository ignores its builds: committed, a build's own files would be inputs it changes.
        File.AppendAllText(temp.Combine(".gitignore"), "build/\nbin/\nobj/\n");
        await harness.CommitAllAsync(temp.Path, "a shop and its arms", TestContext.Current.CancellationToken);

        var proved = await CliRunner.RunAsync(["prove-affected-tests", "--json", "-C", temp.Path], TestContext.Current.CancellationToken);

        Assert.True(proved.ExitCode == HarnessExit.CommandFailed, proved.StandardError + proved.StandardOutput);
        Assert.DoesNotContain("worktrees.pathBudgetReserve declares", proved.StandardError + proved.StandardOutput, StringComparison.Ordinal);

        using var document = JsonDocument.Parse(proved.StandardOutput);
        var leg = Assert.Single(document.RootElement.GetProperty("legs").EnumerateArray());
        var proofs = leg.GetProperty("proofs").EnumerateArray().ToDictionary(proof => proof.GetProperty("arm").GetString()!, StringComparer.Ordinal);

        Assert.Equal("failed", leg.GetProperty("verdict").GetString());
        Assert.Equal(["price-of", "report-line", "tax-rate"], proofs.Keys);

        Assert.Equal((ProofVerdicts.Caught, 4), (proofs["price-of"].GetProperty("verdict").GetString(), proofs["price-of"].GetProperty("listed").GetInt32()));
        Assert.Equal(["Shop.CartTests", "Shop.PriceTests", "Shop.ReportTests"], Strings(proofs["price-of"], "selected"));
        Assert.Equal(["Shop.CartTests.ATotal_IsTheSum", "Shop.PriceTests.APrice_IsItsCents", "Shop.ReportTests.ALine_SaysTheTotal"], Strings(proofs["price-of"], "red"));

        Assert.Equal((ProofVerdicts.Caught, 4), (proofs["report-line"].GetProperty("verdict").GetString(), proofs["report-line"].GetProperty("listed").GetInt32()));
        Assert.Equal(["Shop.ReportTests"], Strings(proofs["report-line"], "selected"));
        Assert.Equal(["Shop.ReportTests.ALine_SaysTheTotal"], Strings(proofs["report-line"], "red"));

        var missed = proofs["tax-rate"];

        Assert.Equal(
            (ProofVerdicts.Missed, "1 red test(s) the selection did not run: its work item's changes reach no test and leave none in doubt, and no unit is named for it, so it ran none"),
            (missed.GetProperty("verdict").GetString(), missed.GetProperty("detail").GetString()));
        Assert.Empty(Strings(missed, "selected"));
        Assert.Equal(["Shop.DynamicTests.ATaxFoundByComputedNames_IsTheRate"], Strings(missed, "red"));

        var miss = Assert.Single(missed.GetProperty("missed").EnumerateArray());

        Assert.Equal(
            ("Shop.DynamicTests.ATaxFoundByComputedNames_IsTheRate", "'tests/DynamicTests.cs' line 5"),
            (miss.GetProperty("test").GetString(), miss.GetProperty("known").GetString()));
        Assert.Empty(missed.GetProperty("reached").EnumerateArray());

        // Each arm's proof is kept as it was said, beside its sides, its ask and both runs' records.
        foreach (var arm in proofs.Keys)
        {
            var records = Path.Combine(document.RootElement.GetProperty("runDirectory").GetString()!, AffectedProof.RecordsDirectoryName, "debug", arm);

            Assert.Equal(arm, JsonDocument.Parse(File.ReadAllText(Path.Combine(records, AffectedProof.ArmDocumentName))).RootElement.GetProperty("arm").GetString());
            Assert.True(Directory.Exists(Path.Combine(records, AffectedProof.SelectedRun)), records);
            Assert.True(File.Exists(Path.Combine(records, "sides", "0.after")), records);
        }

        // The tree is only ever read; the arms run nowhere else.
        foreach (var (path, text) in Files)
        {
            Assert.Equal(text + "\n", File.ReadAllText(temp.Combine(path)));
        }

        var tested = await CliRunner.RunAsync(["test", "--json", "-C", temp.Path], TestContext.Current.CancellationToken);

        Assert.True(tested.ExitCode == HarnessExit.Success, tested.StandardError + tested.StandardOutput);
    }

    /// <summary>The repository's configuration: one leg of the shop, its tests run by its own program through its shard form, and its arms.</summary>
    private static HarnessConfig Config(HarnessFactory harness) => new()
    {
        BuildConfigs = { ["debug"] = new BuildConfiguration { DotnetConfiguration = "Debug" } },
        Projects =
        {
            new ProjectConfig
            {
                Name = "shop",
                Type = "dotnet",
                Path = "Shop.csproj",
                BuildOutputs = [$"bin/Shop/{BuildOutput.ConfigDirectoryPlaceholder}/Shop.dll"],
                Test = new TestConfig
                {
                    All = new TestInvocation
                    {
                        Runner = TestHost.DotnetExecutable,
                        Args = ["exec", "{buildDir}/bin/Shop/debug/Shop.dll", "--report={resultsDir}"],
                        Results = ["{resultsDir}/shop.xml"],
                        SuccessPattern = "tests passed",
                        CountPattern = @"(?<total>\d+) tests passed",
                        Shard = new ShardForm
                        {
                            List = ["--list"],
                            Env = new() { ["OWN_UNITS"] = "{units}" },
                            Report = ["--report={resultsDir}"],
                        },
                    },
                },
            },
        },
        Legs = { ["debug"] = new LegConfig { Os = harness.Platform.PlatformKey, Processor = harness.Platform.Processor, Project = "shop", Config = "debug" } },
        Mutations = new MutationSettings { Registry = "mutations/arms.txt", TextDirectory = "mutations/texts" },
        Worktrees = new WorktreeSettings { PathBudgetReserve = FixtureReserve },
    };

    /// <summary>
    /// The reserve the proof's leg declares for its build, the fixture being its project: its deepest file, one the
    /// compiler writes under its build directory's obj, lies within it with room to spare - which each build measures,
    /// and says where it does not (the test holds it never says so). The default, measured against CMake and Ninja, would
    /// put a copy under the system's temporary folder past the path limit.
    /// </summary>
    private const int FixtureReserve = 100;

    /// <summary>The strings of <paramref name="element"/>'s array <paramref name="name"/>, in order.</summary>
    private static List<string> Strings(JsonElement element, string name)
        => [.. element.GetProperty(name).EnumerateArray().Select(item => item.GetString()!)];
}
