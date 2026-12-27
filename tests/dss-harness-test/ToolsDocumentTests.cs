using System.Text.Json.Nodes;
using DssHarness.Core.Agents.ClaudeCode;
using DssHarness.Core.Agents.Runtime;
using DssHarness.Core.Agents.SideTasks;
using DssHarness.Core.Hosts;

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

    /// <summary>The chapter of the page whose sections are the tools an earlier release gave and this one gives none.</summary>
    private const string RetiredChapter = "Retired tools";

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
    /// <c>harness_read</c>'s section says every verb it serves, in the table's order, each with the members it takes in
    /// theirs - each it needs said to be required, and "nothing more" where it takes none - and the verbs that answer in
    /// text, in that order: so a verb or a member added to the table, or moved between verbs, is said where it belongs.
    /// </summary>
    [Fact]
    public void HarnessReadsSection_SaysEveryVerbItServes_WithItsMembers_AndThoseThatAnswerInText()
    {
        var lines = SectionLines(AgentTools.HarnessRead);
        var said = ListUnder(lines, "- **Input:**");

        Assert.Equal(HarnessReadVerbs.Served.Select(verb => verb.Name), said.Select(item => Quoted([item])[0]));
        Assert.All(HarnessReadVerbs.Served.Zip(said), pair =>
        {
            var (verb, item) = pair;

            Assert.Equal([verb.Name, .. verb.Members.Select(member => member.Name)], Quoted([item]));
            Assert.Equal(verb.Members.Count == 0, item.TrimEnd(';', '.') == $"`{verb.Name}`: nothing more");
            Assert.All(verb.Members, member => Assert.Equal(member.Needed, item.Contains($"`{member.Name}` (required)", StringComparison.Ordinal)));
        });
        Assert.Contains(
            $"these answer in text, on both their streams: {string.Join(", ", HarnessReadVerbs.Served.Where(verb => verb.Form == HarnessReadForm.Text).Select(verb => $"`{verb.Name}`"))}; "
                + $"and these in text, as small as it is, and in their document where `{HarnessReadVerbs.JsonMember}` asks it: {string.Join(", ", HarnessReadVerbs.Served.Where(verb => verb.Form == HarnessReadForm.Either).Select(verb => $"`{verb.Name}`"))}.",
            Prose.Words(string.Join('\n', lines)),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// <c>harness_read</c>'s section says every verb it refuses with the reason the tool gives - those left out, the
    /// side-task's, and every other as one that reads a slot or writes the tool's own state - and every option of a served
    /// verb's that is not given, with its reason, in the table's order: the page refuses what the tool refuses, as it says it.
    /// </summary>
    [Fact]
    public void HarnessReadsSection_SaysEveryVerbItRefuses_AndEveryOptionNotGiven_EachWithWhy()
    {
        var lines = SectionLines(AgentTools.HarnessRead);
        var withheld = HarnessReadVerbs.Served.SelectMany(verb => verb.Withheld.Select(option => (Verb: verb.Name, option.Option, option.Why))).ToList();

        Assert.Equal(
            [
                .. HarnessReadVerbs.LeftOut.Select(left => $"`{left.Verb}`: {left.Why};"),
                $"`{SideTaskService.RunCommand}`: {SideTaskService.NoAgentStartsOne};",
                $"every other verb the tool has: {HarnessReadVerbs.WhyNot(HarnessReadVerbs.SlotOrStateVerbs[0])}.",
            ],
            ListUnder(lines, "- **Refuses:**"));
        Assert.NotEmpty(withheld);
        Assert.Equal(
            withheld.Select((option, index) => $"`{option.Option}` of `{option.Verb}`: {option.Why}{(index == withheld.Count - 1 ? '.' : ';')}"),
            ListUnder(lines, "  An option that is not given, saying why:"));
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

    /// <summary>
    /// The chapter on retired tools has a section for each tool an earlier release gave and this one gives none, in the
    /// table's order and no other, each saying the sentence a call of it is refused with; and no other part of the page
    /// names one, so no section reads as if it were still given.
    /// </summary>
    [Fact]
    public void TheRetiredChapter_SaysEveryRetiredTool_WithWhatACallOfItIsRefusedWith_AndNoOtherPartNamesIt()
    {
        var sections = Sections(RetiredChapter);

        Assert.Equal(AgentTools.RetiredTools.Select(tool => tool.Name), sections.Select(section => section.Name));
        Assert.All(AgentTools.RetiredTools, tool =>
        {
            var words = sections.Single(section => section.Name == tool.Name).Words;

            Assert.Contains($"**Refused with:** {tool.Name} is retired: {tool.Gone}; then each part of its work whose tool the step is given - ", words, StringComparison.Ordinal);
            Assert.Contains($" - {string.Join(", ", tool.DoneBy.Select(job => job.Said))} - and where the step is given none of them, the tools it is given.", words, StringComparison.Ordinal);
        });

        var lines = Page.ReplaceLineEndings("\n").Split('\n');
        var start = Array.IndexOf(lines, $"## {RetiredChapter}");
        var rest = string.Join('\n', [.. lines.Take(start), .. lines.Skip(start + 1).SkipWhile(line => !line.StartsWith("## ", StringComparison.Ordinal))]);

        Assert.All(AgentTools.RetiredTools, tool => Assert.DoesNotContain(tool.Name, rest, StringComparison.Ordinal));
    }

    /// <summary>
    /// run_runner's list of what it refuses says each refusal its input's rules make of an agent's value - one for an input
    /// that declares no kind, one its kind refuses, a path the agent's policy does not let it reach - and the directory
    /// filled in out of its step's root, whoever gave the value; and nothing of a line read again for the value.
    /// </summary>
    [Fact]
    public void RunRunnersRefusals_SayEachRefusalOfAValue()
    {
        var words = Sections().Single(section => section.Name == "run_runner").Words;
        var refuses = words[words.IndexOf("**Refuses:**", StringComparison.Ordinal)..];

        Assert.Contains(
            "a value for an input that declares no `kind`, one its kind refuses, or a path the agent's own policy does not "
                + "let it reach as its input's `access` says; a step whose `workingDirectory` its values fill in to an "
                + "absolute path or one climbing out with `..`; a runner that writes the tree",
            refuses,
            StringComparison.Ordinal);
        Assert.DoesNotContain("splices", refuses, StringComparison.Ordinal);
        Assert.DoesNotContain("pattern", refuses, StringComparison.Ordinal);
    }

    /// <summary>
    /// The rule every tool's paths share says what reads and writes the harness's own state: harness_read serves verbs that
    /// read it, and the file tools read it too; none writes it but in an agent's own place inside it - never "no tool reads
    /// it".
    /// </summary>
    [Fact]
    public void ThePathsRule_SaysTheHarnessStateIsWrittenByNoTool_NotThatNoneReadsIt()
    {
        var page = Prose.Words(Page);

        Assert.NotEmpty(HarnessReadVerbs.Served);
        Assert.Contains(
            "No tool reads or writes a credential slot; none writes the harness's own state, which only its verbs write (an agent's own "
                + "place inside it excepted).",
            page,
            StringComparison.Ordinal);
        Assert.DoesNotContain("reads or writes a credential slot or the harness's own state", page, StringComparison.Ordinal);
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

    /// <summary>
    /// The page help names by its address is this page: the address is the project's, on its main branch, and ends with the
    /// path the page is read at here, which reads this page.
    /// </summary>
    [Fact]
    public void TheAddressHelpNames_IsThisPagesPath()
    {
        Assert.StartsWith($"{ToolPackage.ProjectUrl}/blob/main/", AgentTools.DocumentAddress, StringComparison.Ordinal);
        Assert.EndsWith($"/{AgentTools.DocumentPath}", AgentTools.DocumentAddress, StringComparison.Ordinal);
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
    /// The tool sections of the chapter <paramref name="chapter"/> - the tools chapter where none is named - each its name
    /// and its words as a person reads them; a heading in that chapter that is not a tool's name alone fails the test.
    /// </summary>
    private static IReadOnlyList<(string Name, string Words)> Sections(string chapter = ToolsChapter)
        => [.. RawSections(chapter).Select(section => (section.Name, Prose.Words(string.Join('\n', section.Lines))))];

    /// <summary>The lines of the tools chapter's section on <paramref name="tool"/>, as they are stored.</summary>
    private static IReadOnlyList<string> SectionLines(string tool)
        => RawSections().Single(section => section.Name == tool).Lines;

    /// <summary>
    /// The items of the list right under the line of <paramref name="lines"/> that begins with <paramref name="heading"/>,
    /// each with the lines it wraps onto joined by a space: the lines that begin <c>"  - "</c> after it, and those indented
    /// further that carry one on, to the first line that does neither; a line indented as the heading's own wrapping, before
    /// the first item, is the heading's.
    /// </summary>
    private static IReadOnlyList<string> ListUnder(IReadOnlyList<string> lines, string heading)
    {
        var start = lines.ToList().FindIndex(line => line.StartsWith(heading, StringComparison.Ordinal));
        var items = new List<string>();

        Assert.True(start >= 0, $"the section has no line beginning '{heading}'");

        foreach (var line in lines.Skip(start + 1))
        {
            if (line.StartsWith("  - ", StringComparison.Ordinal))
            {
                items.Add(line["  - ".Length..]);
            }
            else if (items.Count > 0 && line.StartsWith("    ", StringComparison.Ordinal))
            {
                items[^1] += " " + line.TrimStart();
            }
            else if (items.Count > 0 || !line.StartsWith("  ", StringComparison.Ordinal) || line.Trim().Length == 0)
            {
                break;
            }
        }

        Assert.NotEmpty(items);
        return items;
    }

    /// <summary>
    /// The tool sections of the chapter <paramref name="chapter"/> - the tools chapter where none is named - each its name
    /// and its lines as they are stored; a heading in that chapter that is not a tool's name alone fails the test.
    /// </summary>
    private static IReadOnlyList<(string Name, IReadOnlyList<string> Lines)> RawSections(string chapter = ToolsChapter)
    {
        var sections = new List<(string Name, List<string> Lines)>();

        foreach (var line in Chapter(chapter))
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

        return [.. sections.Select(section => (section.Name, (IReadOnlyList<string>)section.Lines))];
    }

    /// <summary>Each word of <paramref name="lines"/> in backquotes, in the order they stand.</summary>
    private static IReadOnlyList<string> Quoted(IEnumerable<string> lines)
        => [.. lines.SelectMany(line => line.Split('`').Where((_, index) => index % 2 == 1))];
}
