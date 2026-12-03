using System.Text.Json.Nodes;
using DssHarness.Core.Agents.ClaudeCode;
using DssHarness.Core.Agents.Runtime;

namespace DssHarness.Tests;

/// <summary>
/// The page that says every tool an agent may be given, <c>docs/tools.md</c>, held to the one registry the runtime, the
/// engine's tool server and help read: every tool in the registry's order and no other, each with its names on both
/// kinds of client, its capability, whether it is alone in its turn and every member of its input - so the page never
/// says a tool the code does not have, or leaves out one it has.
/// </summary>
public sealed class ToolsDocumentTests
{
    /// <summary>The chapter of the page whose sections are the tools.</summary>
    private const string ToolsChapter = "The tools";

    /// <summary>The chapter of the page that says Claude Code's own tools.</summary>
    private const string ClaudeCodesChapter = "Claude Code's own tools";

    /// <summary>
    /// The page's tool sections are the registry's tools, in its order, each under a heading that is its name alone -
    /// nothing extra, nothing missing.
    /// </summary>
    [Fact]
    public void TheToolsChapter_SaysEveryToolOfTheRegistry_InItsOrder_AndNoOther()
    {
        Assert.Equal(AgentTools.Registry.Select(tool => tool.Name), Sections().Select(section => section.Name));
    }

    /// <summary>
    /// Each tool's section says its name on the claude-code client, its capability, that it is alone in its turn exactly
    /// where it is a barrier, and every member its input's schema holds.
    /// </summary>
    [Fact]
    public void EachToolsSection_SaysItsNames_ItsCapability_WhetherItIsAloneInItsTurn_AndEveryMemberOfItsInput()
    {
        var sections = Sections().ToDictionary(section => section.Name, section => section.Words, StringComparer.Ordinal);

        Assert.All(AgentTools.Registry, tool =>
        {
            var said = sections[tool.Name];

            Assert.Contains($"**Names:** `{tool.Name}`; Claude Code: `{ClaudeCodeTools.ServedName(tool.Name)}`.", said, StringComparison.Ordinal);
            Assert.Contains($"**Capability:** {tool.Needs.ToString().ToLowerInvariant()}", said, StringComparison.Ordinal);
            Assert.Equal(tool.Barrier, said.Contains("**Alone in its turn.**", StringComparison.Ordinal));
            Assert.All(
                JsonNode.Parse(tool.Schema)!["properties"]!.AsObject().Select(member => member.Key),
                member => Assert.Contains($"`{member}`", said, StringComparison.Ordinal));
        });
    }

    /// <summary>
    /// The chapter on Claude Code's own tools names exactly the ones a side-task's launch keeps and the ones no launch is
    /// ever given, each as Claude Code names it.
    /// </summary>
    [Fact]
    public void ClaudeCodesOwnTools_AreTheOnesASideTaskKeeps_AndTheOnesNeverOffered()
    {
        Assert.Equal(
            [.. ClaudeCodeTools.OwnWeb.Select(tool => tool.Name), .. ClaudeCodeTools.NeverOffered],
            Quoted(Chapter(ClaudeCodesChapter)));
    }

    /// <summary>The README's list of documents links the page, its line read whole.</summary>
    [Fact]
    public void TheReadme_LinksThePage()
    {
        Assert.Contains(
            $"- [Agent tools]({AgentTools.DocumentPath}) — every tool an agent is given, by name on each client, its input and what it may touch\n",
            Prose.Raw("README.md").ReplaceLineEndings("\n"),
            StringComparison.Ordinal);
    }

    /// <summary>The page help names by its address is this page: the address ends with the path the page is read at here.</summary>
    [Fact]
    public void TheAddressHelpNames_IsThisPagesPath()
    {
        Assert.Equal("https://github.com/dailysoftwaresystems/dss-harness/blob/main/docs/tools.md", AgentTools.DocumentAddress);
        Assert.Equal(Page, Prose.Raw(AgentTools.DocumentPath.Split('/')));
    }

    /// <summary>The page as it is stored.</summary>
    private static string Page => Prose.Raw("docs", "tools.md");

    /// <summary>The lines of the chapter of the page under <c>## <paramref name="heading"/></c>, to the next chapter.</summary>
    private static IReadOnlyList<string> Chapter(string heading)
    {
        var lines = Page.ReplaceLineEndings("\n").Split('\n');
        var start = Array.IndexOf(lines, $"## {heading}");

        Assert.True(start >= 0, $"the page has no chapter '{heading}'");

        return [.. lines.Skip(start + 1).TakeWhile(line => !line.StartsWith("## ", StringComparison.Ordinal))];
    }

    /// <summary>
    /// The tool sections of the tools chapter, each its name and its words as a person reads them; a heading in that
    /// chapter that is not a tool's name alone fails the test.
    /// </summary>
    private static IReadOnlyList<(string Name, string Words)> Sections()
    {
        var sections = new List<(string Name, List<string> Lines)>();

        foreach (var line in Chapter(ToolsChapter))
        {
            if (line.StartsWith("### ", StringComparison.Ordinal))
            {
                var heading = line["### ".Length..];

                Assert.Matches("^`[a-z_]+`$", heading);
                sections.Add((heading.Trim('`'), []));
            }
            else if (sections.Count > 0)
            {
                sections[^1].Lines.Add(line);
            }
        }

        return [.. sections.Select(section => (section.Name, Prose.Words(string.Join('\n', section.Lines))))];
    }

    /// <summary>Each word of <paramref name="lines"/> in backquotes, in the order they stand.</summary>
    private static IReadOnlyList<string> Quoted(IEnumerable<string> lines)
        => [.. lines.SelectMany(line => line.Split('`').Where((_, index) => index % 2 == 1))];
}
