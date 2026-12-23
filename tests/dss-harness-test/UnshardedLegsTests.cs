using System.Text.Json;
using DssHarness.Core.Configuration;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;
using DssHarness.Core.Testing.Shards;

namespace DssHarness.Tests;

/// <summary>Which of the legs whose tests are asked to run in shards nothing says how to split, and how a way is built.</summary>
public sealed class UnshardedLegsTests : IDisposable
{
    private readonly TempDirectory _temp = new();

    /// <inheritdoc/>
    public void Dispose() => _temp.Dispose();

    /// <summary>A way is built by the shipped workflow, whose files init writes where the configuration declares it, told the leg and the count.</summary>
    [Fact]
    public void A_way_is_built_by_the_shipped_workflow()
        => Assert.Equal(
            "To build a way, declare the workflow 'shard-tests' in config.json's workflows and have 'dssharness init' write its files, unless both are done, "
            + "then run 'dssharness run-orchestrator shard-tests --input leg=linux-debug --input shards=4'.",
            UnshardedLegs.Way("linux-debug", 4));

    /// <summary>
    /// Legs that take the same settings and run the same command are one way's, with the most shards any of them was asked
    /// for, in the order they were asked for, each named as its configuration names it. A leg with settings of its own, or
    /// whose system's section changes the command, has a way of its own.
    /// </summary>
    [Fact]
    public void Legs_that_run_one_command_by_one_setting_are_one_ways()
        => Assert.Equal(
            ["release, debug, mac: rspec in 6", "windows: rspec in 2", "own: rspec in 4"],
            Unsharded(("release", 2), ("windows", 2), ("DEBUG", 6), ("own", 4), ("debug", 3), ("mac", 2)));

    /// <summary>
    /// A way is every leg's that takes its settings on a system of one asked for, whether it was asked for or not, and no
    /// leg's of another system: each would run its tests by it, so each is one it has to be shown to hold for.
    /// </summary>
    [Fact]
    public void A_way_is_every_legs_that_would_use_it()
    {
        Assert.Equal(["release, debug: rspec in 2"], Unsharded(("release", 2)));
        Assert.Equal(["mac: rspec in 3"], Unsharded(("mac", 3)));
        Assert.Empty(Unsharded());
    }

    /// <summary>
    /// A leg one strategy would split, and one that has a form of its own, are asked nothing for; one that two strategies
    /// would is, for nothing says which. A leg the configuration does not declare, and one that runs no tests, are passed
    /// over.
    /// </summary>
    [Fact]
    public void Only_a_leg_that_nothing_or_two_strategies_would_split_is_unsharded()
    {
        Assert.Equal(
            ["either: ./unit in 4"],
            Unsharded(("known", 4), ("formed", 4), ("either", 4), ("undeclared", 4), ("silent", 4)));
        Assert.Equal(
            ["known: ctest", "formed: the invocation's shard form", "either: Catch2, GoogleTest"],
            Alike(("known", 4), ("formed", 4), ("either", 4), ("undeclared", 4), ("silent", 4))
                .Select(legs => $"{legs.Leg}: {string.Join(", ", legs.Serving.Select(strategy => strategy.Runner))}"));
    }

    /// <summary>
    /// Each system keeps a form of its own, so legs of two systems are one way's where their forms say the same, and each
    /// its own where they do not: a better form is shown to hold on every leg the one it replaces was kept for.
    /// </summary>
    [Theory]
    [InlineData("--list", "linux, mac in 3")]
    [InlineData("--names", "linux in 3; mac in 2")]
    public void Legs_of_two_systems_are_one_ways_where_their_forms_say_the_same(string mac, string expected)
    {
        var config = Read($$"""
            {
              "projects": [
                {
                  "name": "app", "type": "dotnet", "path": "app.csproj",
                  "test": {
                    "all": { "runner": "rspec", "successPattern": "passed" },
                    "linux": { "shard": { "list": ["--list"], "run": ["{units}"] } },
                    "macos": { "shard": { "run": ["{units}"], "list": ["{{mac}}"] } }
                  }
                }
              ],
              "legs": {
                "linux": { "os": "linux", "processor": "x86_64", "config": "debug" },
                "mac": { "os": "macos", "processor": "arm64", "config": "debug" }
              }
            }
            """);

        Assert.Equal(
            expected,
            string.Join("; ", UnshardedLegs
                .Alike(config, _temp.Path, Files, [new LegAsked("linux", 3), new LegAsked("mac", 2)])
                .Select(legs => $"{string.Join(", ", legs.Legs.Select(leg => leg.Name))} in {legs.Shards}")));
    }

    /// <summary>
    /// What a script of the repository starts is read where the leg's tests start: in the directory its settings name,
    /// the leg's own build directory filled in, and at the tree's root where they name one only a running leg has.
    /// </summary>
    [Theory]
    [InlineData("web", "web/package.json", true)]
    [InlineData("{buildDir}/web", "build/x86_64-gcc-debug/web/package.json", true)]
    [InlineData("{resultsDir}", "package.json", true)]
    [InlineData("web", "package.json", false)]
    public void Where_a_legs_tests_start_is_where_its_script_is_read(string directory, string script, bool known)
    {
        _temp.WriteFile(script, """{ "scripts": { "test": "jest" } }""");

        var config = Read($$"""
            {
              "legs": {
                "web": {
                  "os": "linux", "processor": "x86_64", "toolchain": "gcc", "config": "debug",
                  "test": { "all": { "runner": "npm", "args": ["test"], "workingDirectory": "{{directory}}", "successPattern": "ok" } }
                }
              }
            }
            """);

        Assert.Equal(known ? [] : ["web"], UnshardedLegs.Of(config, _temp.Path, Files, [new LegAsked("web", 2)]).Select(legs => legs.Leg));
    }

    private static PhysicalFileSystem Files => new(FilePermissionsFactory.Create());

    private static HarnessConfig Read(string json) => JsonSerializer.Deserialize<HarnessConfig>(json, JsonConfigOptions.Default)!;

    private IEnumerable<string> Unsharded(params (string Leg, int Shards)[] asked)
        => UnshardedLegs.Of(Legs, _temp.Path, Files, asked.Select(one => new LegAsked(one.Leg, one.Shards)))
            .Select(legs => $"{string.Join(", ", legs.Legs.Select(leg => leg.Name))}: {legs.Invocation.Runner} in {legs.Shards}");

    private IReadOnlyList<LegsAlike> Alike(params (string Leg, int Shards)[] asked)
        => UnshardedLegs.Alike(Legs, _temp.Path, Files, asked.Select(one => new LegAsked(one.Leg, one.Shards)));

    private static HarnessConfig Legs => Read("""
        {
          "projects": [
            {
              "name": "app", "type": "dotnet", "path": "app.csproj",
              "test": {
                "all": { "runner": "rspec", "args": ["-q"], "successPattern": "passed" },
                "windows": { "runner": "rspec", "args": ["--tag", "windows"] }
              }
            },
            { "name": "none", "type": "dotnet", "path": "none.csproj" }
          ],
          "defaults": { "project": "app" },
          "legs": {
            "debug": { "os": "linux", "processor": "x86_64", "config": "debug" },
            "release": { "os": "linux", "processor": "x86_64", "config": "release" },
            "mac": { "os": "macos", "processor": "arm64", "config": "debug" },
            "windows": { "os": "windows", "processor": "x86_64", "config": "debug" },
            "own": {
              "os": "linux", "processor": "x86_64", "config": "debug",
              "test": { "all": { "runner": "rspec", "args": ["-q"], "successPattern": "passed" } }
            },
            "known": {
              "os": "linux", "processor": "x86_64", "config": "debug",
              "test": { "all": { "runner": "ctest", "args": ["--test-dir", "{buildDir}"], "successPattern": "passed" } }
            },
            "formed": {
              "os": "linux", "processor": "x86_64", "config": "debug",
              "test": { "all": { "runner": "rspec", "successPattern": "passed", "shard": { "list": ["--list"], "run": ["{units}"] } } }
            },
            "either": {
              "os": "linux", "processor": "x86_64", "config": "debug",
              "test": { "all": { "runner": "./unit", "args": ["--gtest_shuffle", "--rng-seed=1"], "successPattern": "passed" } }
            },
            "silent": { "os": "linux", "processor": "x86_64", "config": "debug", "project": "none" }
          }
        }
        """);
}
