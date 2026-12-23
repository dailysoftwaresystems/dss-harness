using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using DssHarness.Core.Configuration;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;
using DssHarness.Core.Testing.Shards;

namespace DssHarness.Tests;

/// <summary>How a shard form is read from an agent's answer, and kept in the configuration for the legs it is for.</summary>
public sealed class ShardFormsTests
{
    private static readonly ShardForm Form = new() { List = ["--list"], Run = ["--only={units}"], Report = ["--report={resultsDir}"] };

    /// <summary>
    /// What an agent answers holds every key, for its schema asks for each, and its variables as a list of their names and
    /// values. It is read as a configuration writes a form: the variables by name, and no key that says nothing.
    /// </summary>
    [Fact]
    public void An_answer_is_read_as_a_configuration_writes_a_form()
        => Assert.Equal(
            """{"list":["--list"],"run":["--only={units}"],"env":{"REPORT":"{resultsDir}/r.xml","TZ":"UTC"}}""",
            ShardForms.Written(ShardForms.Read(JsonNode.Parse("""
                {
                  "list": ["--list"], "run": ["--only={units}"], "report": [],
                  "env": [{ "name": "REPORT", "value": "{resultsDir}/r.xml" }, { "name": "TZ", "value": "UTC" }]
                }
                """))));

    /// <summary>No form is written as none, so two legs with none are told to be alike.</summary>
    [Fact]
    public void No_form_is_written_as_none() => Assert.Null(ShardForms.Written(null));

    /// <summary>An answer that is no form is refused as configuration that does not hold, saying why.</summary>
    [Theory]
    [InlineData("null", "what was answered is no shard form: it is no object")]
    [InlineData("[]", "what was answered is no shard form: it is no object")]
    [InlineData("""{ "list": ["--list"], "env": [{ "value": "UTC" }] }""", "what was answered is no shard form: a variable of its env has no name")]
    public void An_answer_that_is_no_form_is_refused(string answered, string why)
    {
        var refused = Assert.Throws<HarnessException>(() => ShardForms.Read(JsonNode.Parse(answered)));

        Assert.Equal((HarnessExit.ConfigInvalid, why), (refused.ExitCode, refused.Message));
    }

    /// <summary>A key no form has, a value of another kind and a variable given twice are each refused, never passed over.</summary>
    [Theory]
    [InlineData("""{ "list": ["--list"], "select": ["{units}"] }""")]
    [InlineData("""{ "list": "--list" }""")]
    [InlineData("""{ "list": ["--list"], "env": ["TZ"] }""")]
    [InlineData("""{ "list": ["--list"], "env": [{ "name": "TZ", "value": "UTC" }, { "name": "TZ", "value": "CET" }] }""")]
    public void What_no_form_holds_is_never_passed_over(string answered)
    {
        var refused = Assert.Throws<HarnessException>(() => ShardForms.Read(JsonNode.Parse(answered)));

        Assert.Equal(HarnessExit.ConfigInvalid, refused.ExitCode);
        Assert.StartsWith("what was answered is no shard form: ", refused.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A form is kept where each of its legs reads it and no other leg does: in the settings they take, the project's, in
    /// the section of each system they are on. Nothing else of the file changes, its comments among it, and the legs then
    /// have a way, where a leg of another system and one with settings of its own still have none.
    /// </summary>
    [Fact]
    public void A_form_is_kept_in_its_legs_settings_for_each_system_they_are_on()
    {
        var (config, legs) = Alike("mac", "debug");

        var kept = Encoding.UTF8.GetString(ShardForms.Kept(Encoding.UTF8.GetBytes(Configuration), config, legs, Form));

        var expected = Parsed(Configuration);
        var test = expected["projects"]![1]!["test"]!.AsObject();
        test["linux"]!.AsObject()["shard"] = Written;
        test["macos"] = new JsonObject { ["shard"] = Written };

        Assert.True(JsonNode.DeepEquals(expected, Parsed(kept)), kept);
        Assert.Contains("// What every leg runs.", kept, StringComparison.Ordinal);
        Assert.Equal(
            ["mac: the invocation's shard form", "debug: the invocation's shard form", "windows: ", "own: "],
            Ways(kept, "mac", "debug", "windows", "own"));
    }

    /// <summary>A leg with test settings of its own keeps its form there, and a form that is there already is replaced whole.</summary>
    [Fact]
    public void A_leg_with_its_own_settings_keeps_its_form_there_and_another_replaces_it()
    {
        var (config, legs) = Alike("own");

        var first = ShardForms.Kept(Encoding.UTF8.GetBytes(Configuration), config, legs, new ShardForm { List = ["--names"], Run = ["{units}"], Env = new() { ["OUT"] = "{resultsDir}" } });
        var again = Encoding.UTF8.GetString(ShardForms.Kept(first, config, legs, Form));

        var expected = Parsed(Configuration);
        expected["legs"]!["own"]!["test"]!["linux"] = new JsonObject { ["shard"] = Written };

        Assert.True(JsonNode.DeepEquals(expected, Parsed(again)), again);
    }

    /// <summary>
    /// A form is kept in each system's section under the key the configuration spells the system by and its reader reads,
    /// whatever case a leg's os is written in, and the leg then has a way. Red where the key is the os as the leg writes it
    /// (ShardForms.Kept).
    /// </summary>
    [Fact]
    public void A_form_is_kept_under_the_systems_own_spelling_whatever_case_its_legs_os_is_written_in()
    {
        var configuration = Configuration.Replace("\"os\": \"macos\"", "\"os\": \"MacOS\"", StringComparison.Ordinal);
        var legs = Assert.Single(Of(configuration, "mac"));

        var kept = Encoding.UTF8.GetString(ShardForms.Kept(Encoding.UTF8.GetBytes(configuration), Read(configuration), legs, Form));

        var expected = Parsed(configuration);
        expected["projects"]![1]!["test"]!["macos"] = new JsonObject { ["shard"] = Written };

        Assert.True(JsonNode.DeepEquals(expected, Parsed(kept)), kept);
        Assert.Equal(["mac: the invocation's shard form"], Ways(kept, "mac"));
    }

    private static JsonNode Written => JsonNode.Parse(ShardForms.Written(Form)!)!;

    private static JsonNode Parsed(string json)
        => JsonNode.Parse(json, documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip })!;

    private static HarnessConfig Read(string json) => JsonSerializer.Deserialize<HarnessConfig>(json, JsonConfigOptions.Default)!;

    private static IReadOnlyList<LegsAlike> Of(string json, params string[] legs)
        => UnshardedLegs.Alike(Read(json), AppContext.BaseDirectory, new PhysicalFileSystem(FilePermissionsFactory.Create()), legs.Select(leg => new LegAsked(leg, 2)));

    private static (HarnessConfig Config, LegsAlike Legs) Alike(params string[] legs)
        => (Read(Configuration), Assert.Single(Of(Configuration, legs)));

    private static IEnumerable<string> Ways(string json, params string[] legs)
        => legs.Select(leg => $"{leg}: {string.Join(", ", Assert.Single(Of(json, leg)).Serving.Select(strategy => strategy.Runner))}");

    private const string Configuration = """
        {
          "projects": [
            { "name": "tool", "type": "dotnet", "path": "tool.csproj" },
            {
              "name": "app", "type": "dotnet", "path": "app.csproj",
              "test": {
                // What every leg runs.
                "all": { "runner": "ownrunner", "successPattern": "ok" },
                "linux": { "filterArg": "-k" }
              }
            }
          ],
          "legs": {
            "debug": { "os": "linux", "processor": "x86_64", "config": "debug", "project": "app" },
            "mac": { "os": "macos", "processor": "arm64", "config": "debug", "project": "app" },
            "windows": { "os": "windows", "processor": "x86_64", "config": "debug", "project": "app" },
            "own": {
              "os": "linux", "processor": "x86_64", "config": "debug", "project": "app",
              "test": { "all": { "runner": "ownrunner", "successPattern": "ok" } }
            }
          }
        }
        """;
}
