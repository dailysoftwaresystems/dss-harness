using DssHarness.Core.Orchestration.Flow;
using NamedFiles = DssHarness.Core.Orchestration.Flow.WorkflowFiles;

namespace DssHarness.Tests;

/// <summary>The files a workflow is made of, as they are checked, written and copied.</summary>
public sealed class WorkflowFilesTests
{
    /// <summary>
    /// A schema is followed by each file beside it that it takes definitions in from, and by those they take theirs in
    /// from in turn, so a copy of the set holds every file its schemas are read by. Each is named once, whichever schemas
    /// take from it, and a schema that cannot be read takes nothing in.
    /// </summary>
    [Fact]
    public void A_schema_is_followed_by_each_file_it_takes_definitions_in_from()
    {
        var definition = WorkflowFileParser.Parse("workflows/flow/flow.yml", """
            name: flow
            steps:
              - name: first
                type: reason
                agent: worker
                prompt: prompts/first.md
                outputs: schemas/first.json
              - name: second
                type: reason
                agent: worker
                prompt: prompts/second.md
                outputs: schemas/second.json
              - name: third
                type: reason
                agent: worker
                prompt: prompts/third.md
                outputs: schemas/third.json
            """);
        var texts = new Dictionary<string, string>
        {
            ["schemas/first.json"] = """{ "properties": { "item": { "$ref": "shared.json#/$defs/item" } } }""",
            ["schemas/shared.json"] = """{ "$defs": { "item": { "properties": { "part": { "$ref": "parts.json#/$defs/part" } } }, "other": { "type": "string" } } }""",
            ["schemas/parts.json"] = """{ "$defs": { "part": { "type": "string" } } }""",
            ["schemas/second.json"] = """{ "properties": { "other": { "$ref": "shared.json#/$defs/other" } } }""",
            ["schemas/third.json"] = "no schema",
        };

        Assert.Equal(
            [
                "agents/worker.md", "prompts/first.md", "schemas/first.json", "schemas/shared.json", "schemas/parts.json",
                "prompts/second.md", "schemas/second.json",
                "prompts/third.md", "schemas/third.json",
            ],
            NamedFiles.AllUnder(definition, file => texts.GetValueOrDefault(file)).Files);
    }
}
