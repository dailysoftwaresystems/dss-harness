using System.Text;
using DssHarness.Core.Agents;
using DssHarness.Core.Agents.ClaudeCode;
using DssHarness.Core.Agents.Runtime;

namespace DssHarness.Core.Help;

public static partial class HelpTopics
{
    /// <summary>
    /// The tools an agent works with, for its model: what each does, in short, of what the model is told of it (<see cref="InShort"/>), each from the one table that gives them, and what they share, which no one tool's own words say.
    /// </summary>
    private static string RenderAgentTools()
    {
        var builder = new StringBuilder();

        builder.AppendLine("An agent's tools");
        builder.AppendLine();
        AppendWrapped(
            builder,
            "You are given those of these your step's capabilities allow - read, write, run, web - and those your run has; each says its input itself. "
            + $"On the {ClaudeCodeClient.ClientName} client a name has {ClaudeCodeTools.ServedName(string.Empty)} before it.");
        builder.AppendLine();

        foreach (var tool in AgentTools.Registry)
        {
            AppendWrapped(builder, InShort(tool.Description), $"  {tool.Name}  ");
        }

        builder.AppendLine();
        AppendWrapped(
            builder,
            "What they share. A path is read from your working directory and stays inside the roots you were given; scripts and outputs go under .temp/. "
            + "A long answer comes a page at a time: ask the next with page, and an earlier answer again, by its call's id, with "
            + $"{AgentTools.ReadResult}. Calls that read run side by side, one that writes or runs alone, in the order made. "
            + "A refusal says what to do instead; the same call again is refused again. "
            + $"There is no shell: {AgentProgramCalls.ToolName} starts one program, each argument a word of its own, in the folder its directory names, and {AgentLegCalls.Named} build and test what the repository declares.");
        builder.AppendLine();
        AppendWrapped(builder, $"Each tool in full - its input, what it answers and refuses: {AgentTools.DocumentAddress}. What a person sets of them: 'help {Output.HelpTopicNames.AgentClients}'.");

        return builder.ToString();
    }

    /// <summary>
    /// The first sentence of <paramref name="text"/>, and of one past two lines of the help what stands before its first colon or dash, which tells the parts of it: the model that reads this has the whole beside the tool.
    /// </summary>
    private static string InShort(string text)
    {
        var sentence = text.IndexOf(". ", StringComparison.Ordinal) is var end and > 0 ? text[..(end + 1)] : text;

        return sentence.Length > 160 && new[] { ": ", " - " }.Select(mark => sentence.IndexOf(mark, StringComparison.Ordinal)).Where(at => at > 0).Order().ToList() is [var first, ..] ? sentence[..first] + "." : sentence;
    }
}
