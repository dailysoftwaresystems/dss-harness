using System.Text.Json.Nodes;

namespace DssHarness.Tests;

/// <summary>What the tool asks of the runtime it is started on, as the build writes it beside the tool.</summary>
public sealed class ToolRuntimeSettingsTests
{
    /// <summary>A command compiles no method a second time to count how it is used: it ends before the counts give that back.</summary>
    [Fact]
    public void TheTool_AsksForNoCountedCompiling()
    {
        var settings = JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "dssharness.runtimeconfig.json")))!["runtimeOptions"]!["configProperties"]!;

        Assert.False(settings["System.Runtime.TieredPGO"]!.GetValue<bool>());
    }
}
