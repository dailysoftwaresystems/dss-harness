using DssHarness.Core.Agents;
using DssHarness.Core.Agents.ClaudeCode;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using static DssHarness.Tests.DeepFlow;

namespace DssHarness.Tests;

/// <summary>
/// A skill in a prompt: the <c>SKILL.md</c> reader (Claude Code's own file, unchanged - its frontmatter's keys each
/// honoured, recorded or refused, its body held to the reads it may make), the lookup in the three places, the text put
/// into a prompt and the folder handed to a step, and the definition's check refusing a missing or unusable skill with
/// every place looked for it.
/// </summary>
public sealed class AgentSkillsTests : IDisposable
{
    private readonly TempDirectory _temp = new();

    public void Dispose() => _temp.Dispose();

    /// <summary>The one skill the tests read, in the tool's own place under the main checkout.</summary>
    private string SkillAt(string place, string name, string text)
    {
        var folder = Path.Combine(_temp.Path, place.Replace('/', Path.DirectorySeparatorChar), name);

        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "SKILL.md"), text);

        return folder;
    }

    private string GoodSkill => """
        ---
        name: release-notes
        description: writes the release notes from the changes
        when_to_use: where a release is asked for
        allowed-tools: Read, Grep
        ---
        Read ${CLAUDE_SKILL_DIR}/changes.md and write the notes.
        The project is in ${CLAUDE_PROJECT_DIR}; this session is ${CLAUDE_SESSION_ID} at ${CLAUDE_EFFORT}.
        A dollar is written \$5.
        """;

    [Fact]
    public void AFileReadsItsKeysAndItsBodyVerbatim()
    {
        var (skill, problems) = AgentSkillFileParser.Parse(GoodSkill, "release-notes");

        Assert.Empty(problems);
        Assert.Equal("release-notes", skill?.Name);
        Assert.Equal("writes the release notes from the changes", skill?.Description);
        Assert.Equal(["Read", "Grep"], skill?.AllowedTools);
        Assert.Equal(
            "Read ${CLAUDE_SKILL_DIR}/changes.md and write the notes.\nThe project is in ${CLAUDE_PROJECT_DIR}; this session is ${CLAUDE_SESSION_ID} at ${CLAUDE_EFFORT}.\nA dollar is written \\$5.",
            skill?.Body);
    }

    /// <summary>The recorded keys are read and recorded, with nothing to do; <c>arguments</c> declares names a body read of one is refused by.</summary>
    [Fact]
    public void TheRecordedKeysAreReadAndArgumentsDeclareNames()
    {
        var (skill, problems) = AgentSkillFileParser.Parse(
            """
            ---
            name: release-notes
            description: writes the notes
            argument-hint: [from, to]
            arguments:
              - from
              - name: to
                description: where the notes end
            user-invocable: false
            disable-model-invocation: true
            paths: [~/notes/**]
            metadata:
              owner: releases
            license: MIT
            compatibility: 2.1.331
            shell: pwsh
            ---
            Writes the notes, from the beginning to the end.
            """,
            "release-notes");

        Assert.Empty(problems);
        Assert.Equal("writes the notes", skill?.Description);
        Assert.Equal(["from", "to"], skill?.DeclaredArguments);
        Assert.Empty(skill!.AllowedTools);
    }

    [Fact]
    public void AFrontmatterThatIsAbsentOrNotClosedIsRefused()
    {
        var (absent, absentProblems) = AgentSkillFileParser.Parse("Writes the notes.\n", "release-notes");
        var (open, openProblems) = AgentSkillFileParser.Parse("---\nname: release-notes\nWrites the notes.\n", "release-notes");

        Assert.Null(absent);
        Assert.Equal(["it holds no frontmatter: '---' on the first line, the skill's keys, '---' again, and the skill's text after it"], absentProblems);
        Assert.Null(open);
        Assert.Equal(["its frontmatter is not closed (no second '---' line)"], openProblems);
    }

    [Fact]
    public void ANameThatIsNotTheFoldersIsRefused()
    {
        var (skill, problems) = AgentSkillFileParser.Parse("---\nname: notes\ndescription: writes the notes\n---\nWrites them.\n", "release-notes");

        Assert.Null(skill);
        Assert.Equal(["its folder is 'release-notes' and line 2 names it 'notes'; Claude Code would call it 'notes'"], problems);
    }

    /// <summary>Each key that changes what runs the skill in Claude Code is refused with its line, for text put into a prompt runs in the step's own agent.</summary>
    [Theory]
    [InlineData("model", "changes what runs the skill in Claude Code, and the model of a step is the step's own configuration")]
    [InlineData("effort", "changes what runs the skill in Claude Code, and the effort of a step is the step's own configuration")]
    [InlineData("context", "runs a skill in a sub-agent of Claude Code")]
    [InlineData("agent", "names the sub-agent of Claude Code a skill runs in")]
    [InlineData("background", "runs a skill in the background of Claude Code")]
    [InlineData("hooks", "makes commands run when the skill is loaded, and this tool runs nothing to build a prompt")]
    [InlineData("disallowed-tools", "takes tools away in Claude Code, and a skill grants nothing and takes nothing: what an agent may do is its definition's and the policy's")]
    public void AKeyThatChangesWhatRunsTheSkill_IsRefusedWithItsLine(string key, string why)
    {
        var (skill, problems) = AgentSkillFileParser.Parse($"---\nname: release-notes\ndescription: writes the notes\n{key}: x\n---\nWrites them.\n", "release-notes");

        Assert.Null(skill);
        Assert.Equal([$"line 4 sets '{key}', which {why}; here its text is put into the step's own prompt. Put a copy without the key in .harness-config/skills/release-notes"], problems);
    }

    /// <summary>
    /// A skill whose <c>allowed-tools</c> names Claude Code's shell - bare, narrowed to its commands, in a list or a string -
    /// is refused wherever it is read, each naming its line and the leg tools that do its work: no agent runs a command line.
    /// </summary>
    [Theory]
    [InlineData("[Read, Bash]", "Bash")]
    [InlineData("Read, Bash(git status:*)", "Bash(git status:*)")]
    public void ASkillWhoseAllowedToolsNameTheShell_IsRefusedWhereverItIsRead(string tools, string shell)
    {
        var (skill, problems) = AgentSkillFileParser.Parse($"---\nname: release-notes\ndescription: writes the notes\nallowed-tools: {tools}\n---\nWrites them.\n", "release-notes");

        Assert.Null(skill);
        Assert.Equal(
            $"line 4 names '{shell}' in allowed-tools, which runs a command, and no agent runs a shell: run_program runs one program, and the leg tools - measure, list_tests, build_leg and "
                + "run_runner - build, test and run what config.json declares. Put a copy without it in .harness-config/skills/release-notes",
            Assert.Single(problems));
    }

    [Fact]
    public void AKeyThisToolDoesNotKnowIsRefusedNamingTheKnown()
    {
        var (skill, problems) = AgentSkillFileParser.Parse("---\nname: release-notes\ndescription: writes the notes\nfrobnicate: x\n---\nWrites them.\n", "release-notes");

        Assert.Null(skill);
        Assert.Equal(
            $"line 4 sets 'frobnicate', a key this tool does not know. Known: {string.Join(", ", AgentSkillFileParser.Known)}",
            Assert.Single(problems));
    }

    /// <summary>A read of an argument, a command run when the skill is loaded, and the reads only a plugin has or this tool does not give a skill: each names its line.</summary>
    [Theory]
    [InlineData("Uses $ARGUMENTS.", "line 7 reads an argument, and a placeholder gives a skill no arguments")]
    [InlineData("Uses $ARGUMENTS[0].", "line 7 reads an argument, and a placeholder gives a skill no arguments")]
    [InlineData("Uses $1 and $2.", "line 7 reads an argument, and a placeholder gives a skill no arguments")]
    [InlineData("Uses !`git log`.", "line 7 runs a command when the skill is loaded, which this tool never does")]
    [InlineData("Uses !(git log).", "line 7 runs a command when the skill is loaded, which this tool never does")]
    [InlineData("Uses ${CLAUDE_PLUGIN_ROOT}.", "line 7 reads ${CLAUDE_PLUGIN_ROOT}, which only a plugin has")]
    [InlineData("Uses ${CLAUDE_PLUGIN_DATA}.", "line 7 reads ${CLAUDE_PLUGIN_DATA}, which only a plugin has")]
    [InlineData("Uses ${CLAUDE_FROBNICATE}.", "line 7 reads ${CLAUDE_FROBNICATE}, which this tool does not give a skill")]
    public void ABodyReadThisToolRefuses_IsRefusedNamingItsLine(string line, string problem)
    {
        var text = $"---\nname: release-notes\ndescription: writes the notes\narguments: [from]\n---\nWrites them.\n{line}\n";

        var (skill, problems) = AgentSkillFileParser.Parse(text, "release-notes");

        Assert.Null(skill);
        Assert.Equal([problem], problems);
    }

    /// <summary>A <c>$name</c> is refused only where the skill's own <c>arguments</c> key declares it; an undeclared one, an exclamation mark in prose and the four substitutions are the skill's text.</summary>
    [Fact]
    public void AnUndeclaredNameAnExclamationMarkAndTheSubstitutionsAreLeftAsWritten()
    {
        var (skill, problems) = AgentSkillFileParser.Parse(
            """
            ---
            name: release-notes
            description: writes the notes
            ---
            The $HOME of the machine, and \$ a dollar.
            How surprising! Not a command, and !(not one either - unmatched.
            ${CLAUDE_SKILL_DIR}, ${CLAUDE_PROJECT_DIR}, ${CLAUDE_SESSION_ID} and ${CLAUDE_EFFORT}.
            """,
            "release-notes");

        Assert.Empty(problems);
        Assert.NotNull(skill);
    }

    [Fact]
    public void ABodyPastSixtyFourThousandCharactersIsRefused()
    {
        // The body is the file's whole text after the closing '---', its last line's end among it.
        var body = new string('x', AgentSkillFileParser.BodyLimit);
        var (skill, problems) = AgentSkillFileParser.Parse($"---\nname: release-notes\ndescription: writes the notes\n---\n{body}\n", "release-notes");

        Assert.Null(skill);
        Assert.Equal([$"it is {(AgentSkillFileParser.BodyLimit + 1).ToString("n0", System.Globalization.CultureInfo.InvariantCulture)} characters, and at most 64,000 are put into a prompt"], problems);
    }

    /// <summary>The block: the body after its substitutions, the folder handed to the step stated, and the bound held again after them.</summary>
    [Fact]
    public void ABlockStatesTheSkillItsPlaceAndTheFolderHandedToTheStep()
    {
        var skill = Found(SkillAt(AgentSkills.HarnessPlace, "release-notes", GoodSkill));

        Assert.Equal(
            "<skill name=\"release-notes\" from=\".harness-config/skills\" directory=\"work/a7/skills/release-notes\">"
                + "\nFiles this skill refers to are in that directory. Read them from there.\n\n"
                + "Read work/a7/skills/release-notes/changes.md and write the notes.\n"
                + "The project is in C:\\repo; this session is s1 at high.\n"
                + "A dollar is written $5.\n"
                + "</skill>",
            skill.Block("work/a7/skills/release-notes", @"C:\repo", "s1", "high", out var problem));

        Assert.Null(problem);
    }

    [Fact]
    public void ABodyPastItsBoundAfterTheSubstitutionsIsRefused()
    {
        // Under the bound as written, past it once the folder's long path is substituted for the token.
        var directory = string.Join("/", Enumerable.Repeat("work/a7/skills", 6)) + "/release-notes";
        var body = new string('x', AgentSkillFileParser.BodyLimit - 100) + "${CLAUDE_SKILL_DIR}";
        SkillAt(AgentSkills.HarnessPlace, "release-notes", $"---\nname: release-notes\ndescription: d\n---\n{body}\n");
        var read = Find("release-notes");

        Assert.NotNull(read);
        Assert.Null(read.Block(directory, @"C:\repo", "s1", "high", out var problem));
        Assert.Equal(
            $"it is {(AgentSkillFileParser.BodyLimit - 100 + directory.Length + 1).ToString("n0", System.Globalization.CultureInfo.InvariantCulture)} characters after its substitutions, and at most 64,000 are put into a prompt",
            problem);
    }

    /// <summary>The first place that has the folder decides, and the repository's come before the user's.</summary>
    [Fact]
    public void TheFirstPlaceThatHasTheFolderDecides_TheRepositorysBeforeTheUsers()
    {
        using var user = new TempDirectory();
        SkillAt(AgentSkills.HarnessPlace, "release-notes", GoodSkill);
        SkillAt(AgentSkills.ClaudePlace, "release-notes", GoodSkill);

        var own = Path.Combine(user.Path, "skills", "release-notes");
        Directory.CreateDirectory(own);
        File.WriteAllText(Path.Combine(own, "SKILL.md"), GoodSkill);

        var found = Find("release-notes", user: user.Path);

        Assert.Equal(".harness-config/skills", found?.From);
        Assert.Equal(Path.Combine(_temp.Path, AgentSkills.HarnessPlace.Replace('/', Path.DirectorySeparatorChar), "release-notes"), found?.Folder);
        Assert.NotNull(found?.Digest);
        Assert.NotNull(found?.FolderDigest);

        // The repository's Claude Code skills before the user's, and the user's directory found by the environment.
        Directory.Delete(Path.Combine(_temp.Path, AgentSkills.HarnessPlace.Replace('/', Path.DirectorySeparatorChar), "release-notes"), true);
        Assert.Equal(".claude/skills", Find("release-notes", user: user.Path)?.From);

        Directory.Delete(Path.Combine(_temp.Path, AgentSkills.ClaudePlace.Replace('/', Path.DirectorySeparatorChar), "release-notes"), true);
        Assert.Equal(Path.Combine(user.Path, "skills"), Find("release-notes", user: user.Path)?.From);
    }

    [Fact]
    public void TheUsersDirectoryIsFoundByTheEnvironmentVariable()
    {
        using var configured = new TempDirectory();
        var own = Path.Combine(configured.Path, "skills", "release-notes");
        Directory.CreateDirectory(own);
        File.WriteAllText(Path.Combine(own, "SKILL.md"), GoodSkill);

        var found = Find("release-notes", user: configured.Path);

        Assert.Equal(own, found?.Folder);
    }

    [Fact]
    public void AMissingSkillNamesEveryPlaceLookedFor()
    {
        var skills = Skills();

        Assert.Equal(
            $"there is no such skill. Looked for:{Environment.NewLine}"
                + $"  {Path.Combine(_temp.Path, ".harness-config", "skills", "release-notes", "SKILL.md")}{Environment.NewLine}"
                + $"  {Path.Combine(_temp.Path, ".claude", "skills", "release-notes", "SKILL.md")}{Environment.NewLine}"
                + $"  {Path.Combine(_temp.Path, "user", ".claude", "skills", "release-notes", "SKILL.md")}{Environment.NewLine}"
                + "A plugin's skill, a managed one and a .claude/commands file are not looked for: copy the skill's folder to .harness-config/skills/release-notes.",
            skills.Missing("release-notes"));
        Assert.Null(skills.Find("release-notes"));
    }

    /// <summary>A <c>SKILL.md</c> that is there and cannot be used is refused: the next place is not tried in its stead.</summary>
    [Fact]
    public void ABrokenSkillIsNotFallenPastToTheNextPlace()
    {
        SkillAt(AgentSkills.HarnessPlace, "release-notes", "---\nname: notes\ndescription: broken\n---\nWrites.\n");
        SkillAt(AgentSkills.ClaudePlace, "release-notes", GoodSkill);

        var found = Find("release-notes");
        Assert.NotNull(found);

        Assert.Equal(
            [$"skill 'release-notes' ('{Path.Combine(_temp.Path, ".harness-config", "skills", "release-notes", "SKILL.md")}') cannot be used: its folder is 'release-notes' and line 2 names it 'notes'; Claude Code would call it 'notes'"],
            found.ProblemsFor(step: Said.Of("release"), agent: null, AgentDefinition.AllCapabilities));
    }

    [Fact]
    public void AFolderHoldingNoSkillMdIsRefused()
    {
        Directory.CreateDirectory(Path.Combine(_temp.Path, AgentSkills.HarnessPlace, "release-notes"));

        var found = Find("release-notes");
        Assert.NotNull(found);

        Assert.Equal(["cannot be used: its folder is there and holds no SKILL.md"], found.Problems);
    }

    /// <summary><c>allowed-tools</c> is honoured as what the skill needs: each tool one the step's agent has, by the one table, and a tool the table does not name refused outright.</summary>
    [Fact]
    public void AllowedToolsAreHeldToTheAgentsCapabilities()
    {
        var skill = Found(SkillAt(AgentSkills.HarnessPlace, "release-notes", "---\nname: release-notes\ndescription: d\nallowed-tools: [Read, Edit, mcp__other__tool]\n---\nWrites.\n"));

        Assert.Equal(
            [
                $"skill 'release-notes' ('{skill.File}') cannot be used by step 'review.comments': it asks for the tool 'Edit', and agent 'reviewer-comments' has no 'write' capability",
                $"skill 'release-notes' ('{skill.File}') cannot be used by step 'review.comments': it asks for the tool 'mcp__other__tool', which no capability of this tool names - an MCP tool, the sub-agent tool and the skill tool among them - and no client of this tool gives an agent one",
            ],
            skill.ProblemsFor(Said.Of("review.comments"), "reviewer-comments", ["read"]));
    }

    [Fact]
    public void AFolderHoldingALinkIsRefused()
    {
        var folder = SkillAt(AgentSkills.HarnessPlace, "release-notes", GoodSkill);
        var assets = Path.Combine(folder, "assets");
        Directory.CreateDirectory(assets);

        TestLinks.OrSkip(() => File.CreateSymbolicLink(Path.Combine(assets, "logo.png"), Path.Combine(_temp.Path, "elsewhere.png")));

        var found = Find("release-notes");
        Assert.NotNull(found);

        Assert.Equal(["cannot be used: its folder holds a link ('assets/logo.png'), and a skill's folder is copied whole"], found.Problems);
        Assert.Null(found.FolderDigest);
    }

    [Fact]
    public void AFolderOfMoreThanFiveHundredFilesIsRefused()
    {
        var folder = SkillAt(AgentSkills.HarnessPlace, "release-notes", GoodSkill);

        for (var file = 0; file <= AgentSkills.FileLimit; file++)
        {
            File.WriteAllText(Path.Combine(folder, $"extra-{file}.txt"), "x");
        }

        var found = Find("release-notes");
        Assert.NotNull(found);

        Assert.Equal([$"cannot be used: its folder holds {AgentSkills.FileLimit + 2} files, and at most {AgentSkills.FileLimit} are handed to a step"], found.Problems);
    }

    [Fact]
    public void AFolderOfMoreThanSixteenMegabytesIsRefused()
    {
        var folder = SkillAt(AgentSkills.HarnessPlace, "release-notes", GoodSkill);
        var large = Path.Combine(folder, "large.bin");
        File.WriteAllText(large, new string('x', (int)AgentSkills.SizeLimit + 1));

        var found = Find("release-notes");
        Assert.NotNull(found);

        var bytes = new FileInfo(Path.Combine(folder, "SKILL.md")).Length + new FileInfo(large).Length;

        Assert.Equal(
            [$"cannot be used: its folder holds {bytes.ToString("n0", System.Globalization.CultureInfo.InvariantCulture)} bytes, and at most 16 MB are handed to a step"],
            found.Problems);
    }

    /// <summary>The digests a step's record names: the SHA-256 of the SKILL.md and of the folder, the folder's over each file's path and content in order.</summary>
    [Fact]
    public void TheDigestsAreOfTheFileAndOfTheFolderWhole()
    {
        var folder = SkillAt(AgentSkills.HarnessPlace, "release-notes", GoodSkill);
        Directory.CreateDirectory(Path.Combine(folder, "assets"));
        File.WriteAllText(Path.Combine(folder, "assets", "notes.txt"), "first");
        File.WriteAllText(Path.Combine(folder, "extra.txt"), "second");

        var found = Find("release-notes");
        Assert.NotNull(found);
        var again = Find("release-notes");
        Assert.NotNull(again);

        Assert.Equal(FileContentHash.Of(System.Text.Encoding.UTF8.GetBytes(GoodSkill)), found.Digest);
        Assert.Equal(found.FolderDigest, again.FolderDigest);

        File.WriteAllText(Path.Combine(folder, "extra.txt"), "changed");
        var changed = Find("release-notes");
        Assert.NotNull(changed);
        Assert.NotEqual(found.FolderDigest, changed.FolderDigest);
    }

    /// <summary>The folder handed to the step: copied whole into the agent's work directory, in place of any earlier copy.</summary>
    [Fact]
    public void TheFolderIsCopiedWholeIntoTheWorkDirectory_InPlaceOfAnEarlierCopy()
    {
        var folder = SkillAt(AgentSkills.HarnessPlace, "release-notes", GoodSkill);
        Directory.CreateDirectory(Path.Combine(folder, "assets"));
        File.WriteAllText(Path.Combine(folder, "assets", "notes.txt"), "first");

        var work = Path.Combine(_temp.Path, "work", "a7");
        var earlier = Path.Combine(work, "skills", "release-notes");
        Directory.CreateDirectory(earlier);
        File.WriteAllText(Path.Combine(earlier, "SKILL.md"), "an earlier copy");
        File.WriteAllText(Path.Combine(earlier, "stale.txt"), "of an earlier copy");

        var found = Find("release-notes");
        Assert.NotNull(found);
        var handed = Skills().Copy(found, work);

        Assert.Equal(Path.Combine(work, "skills", "release-notes"), handed);
        Assert.Equal(GoodSkill, File.ReadAllText(Path.Combine(handed, "SKILL.md")));
        Assert.Equal("first", File.ReadAllText(Path.Combine(handed, "assets", "notes.txt")));
        Assert.Equal(["SKILL.md", "assets"], Directory.GetFileSystemEntries(handed).Select(Path.GetFileName).Order(StringComparer.Ordinal));
    }

    /// <summary>The definition's check: a missing skill named with every place looked for it, at the line of the prompt that names it.</summary>
    [Fact]
    public void AMissingSkillIsRefusedWithEveryPlaceLookedFor()
    {
        var problems = Checked(prompt: "Use {skill.release-notes} here.\n");

        Assert.Equal(
            [
                $"prompt 'prompts/implement.md' line 1 names {{skill.release-notes}}, and there is no such skill. Looked for:{Environment.NewLine}"
                    + $"  {Path.Combine(_temp.Path, ".harness-config", "skills", "release-notes", "SKILL.md")}{Environment.NewLine}"
                    + $"  {Path.Combine(_temp.Path, ".claude", "skills", "release-notes", "SKILL.md")}{Environment.NewLine}"
                    + $"  {Path.Combine(_temp.Path, "user", ".claude", "skills", "release-notes", "SKILL.md")}{Environment.NewLine}"
                    + "A plugin's skill, a managed one and a .claude/commands file are not looked for: copy the skill's folder to .harness-config/skills/release-notes.",
            ],
            problems);
    }

    /// <summary>A skill that is there and cannot be used: the same sentence the lookup owns, said under the definition's check.</summary>
    [Fact]
    public void AnUnusableSkillIsRefusedWhenTheDefinitionIsChecked()
    {
        SkillAt(AgentSkills.HarnessPlace, "release-notes", "---\nname: release-notes\ndescription: d\nallowed-tools: [Read]\n---\nUses ${CLAUDE_PLUGIN_ROOT}.\n");

        var problems = Checked(prompt: "Use {skill.release-notes} here.\n");

        Assert.Equal(
            [
                $"skill 'release-notes' ('{Path.Combine(_temp.Path, ".harness-config", "skills", "release-notes", "SKILL.md")}') cannot be used: line 6 reads ${{CLAUDE_PLUGIN_ROOT}}, which only a plugin has",
            ],
            problems);
    }

    /// <summary>
    /// A skill named inside a larger placeholder is refused where the definition is checked: its text is given only where its
    /// name is all the braces hold, and the run would read it as a value and find none, or drop it unsaid on the side a
    /// <c>??</c> does not take. The same name alone in its braces beside it is no refusal, and hides none.
    /// </summary>
    [Theory]
    [InlineData("Say: {!skill.release-notes}.\n", 1)]
    [InlineData("Say: {empty(run.name) || skill.release-notes}.\n", 1)]
    [InlineData("Say: {run.name ?? skill.release-notes}.\n", 1)]
    [InlineData("Use {skill.release-notes} here.\nSay: {!skill.release-notes}.\n", 2)]
    public void ASkillNamedInsideALargerPlaceholderIsRefused(string prompt, int line)
    {
        SkillAt(AgentSkills.HarnessPlace, "release-notes", GoodSkill);

        Assert.Equal(
            [$"step 'implement' prompt 'prompts/implement.md' line {line} reads 'skill.release-notes' as a value, and a skill is none: its text is given only where its name is all the braces hold, {{skill.release-notes}}"],
            Checked(prompt: prompt));
    }

    /// <summary>A skill named twice in one prompt: once is enough, and both lines are said - twice on one line among them.</summary>
    [Fact]
    public void ASkillNamedTwiceInOnePromptIsRefused()
    {
        SkillAt(AgentSkills.HarnessPlace, "release-notes", GoodSkill);

        Assert.Equal(
            ["prompt 'prompts/implement.md' names {skill.release-notes} twice (lines 1 and 2): once is enough"],
            Checked(prompt: "Use {skill.release-notes} here.\nAnd {skill.release-notes} again.\n"));
        Assert.Equal(
            ["prompt 'prompts/implement.md' names {skill.release-notes} twice (lines 1 and 1): once is enough"],
            Checked(prompt: "Use {skill.release-notes} and {skill.release-notes} here.\n"));
    }

    /// <summary>
    /// A placeholder that names no skill at all is refused, not passed over as the engine's own root, and so is one whose
    /// name is not a folder's name alone - one that reads an index, or reaches past the places a skill is looked for in -
    /// by the one rule of a skill's name, which the lookup holds every name to as well.
    /// </summary>
    [Fact]
    public void APlaceholderThatNamesNoSkillIsRefused()
    {
        const string NoName = "which is no skill's name: a skill is named by its folder's name alone, in letters, digits, '-' and '_', a '.' between two words";

        Assert.Equal(
            ["step 'implement' prompt 'prompts/implement.md' line 1 names {skill.} alone: name one - {skill.<name>} names it by its folder's name"],
            Checked(prompt: "Use {skill.} here.\n"));
        Assert.Equal(
            [$"step 'implement' prompt 'prompts/implement.md' line 1 names {{skill.release-notes[0]}}, {NoName}"],
            Checked(prompt: "Use {skill.release-notes[0]} here.\n"));
        Assert.Equal(
            [$"step 'implement' prompt 'prompts/implement.md' line 1 names {{skill.a/../../outside}}, {NoName}"],
            Checked(prompt: "Use {skill.a/../../outside} here.\n"));

        Assert.Equal(
            "'../outside' is no skill's name: a skill is named by its folder's name alone, in letters, digits, '-' and '_', a '.' between two words (Parameter 'name')",
            Assert.Throws<ArgumentException>(() => Find("../outside")).Message);
    }

    /// <summary>A file that ends at its closing '---' reads an empty body, and an empty file is refused for holding no frontmatter - neither ends the check.</summary>
    [Fact]
    public void AFileThatEndsAtItsClosingLineOrIsEmpty_IsRefusedNeverThrown()
    {
        var (closed, noBody) = AgentSkillFileParser.Parse("---\nname: release-notes\ndescription: d\n---", "release-notes");
        var (empty, noFrontmatter) = AgentSkillFileParser.Parse("", "release-notes");

        Assert.Empty(noBody);
        Assert.Equal("release-notes", closed?.Name);
        Assert.Equal(string.Empty, closed?.Body);
        Assert.Null(empty);
        Assert.Equal(["it holds no frontmatter: '---' on the first line, the skill's keys, '---' again, and the skill's text after it"], noFrontmatter);

        SkillAt(AgentSkills.HarnessPlace, "empty-skill", string.Empty);
        var found = Find("empty-skill");
        Assert.NotNull(found);
        Assert.StartsWith("cannot be used: it holds no frontmatter", Assert.Single(found.Problems), StringComparison.Ordinal);
    }

    /// <summary>A good skill is no problem; one named by a resumePrompt is checked the same; and where the caller gave no lookup none is looked for.</summary>
    [Fact]
    public void AGoodSkillIsNoProblem_AndAResumePromptIsCheckedTheSame()
    {
        SkillAt(AgentSkills.HarnessPlace, "release-notes", GoodSkill);

        Assert.Empty(Checked(prompt: "Use {skill.release-notes} here.\n"));
        Assert.Equal(
            [$"resumePrompt 'prompts/again.md' line 1 names {{skill.another-skill}}, and there is no such skill. Looked for:{Environment.NewLine}  {Path.Combine(_temp.Path, ".harness-config", "skills", "another-skill", "SKILL.md")}{Environment.NewLine}  {Path.Combine(_temp.Path, ".claude", "skills", "another-skill", "SKILL.md")}{Environment.NewLine}  {Path.Combine(_temp.Path, "user", ".claude", "skills", "another-skill", "SKILL.md")}{Environment.NewLine}A plugin's skill, a managed one and a .claude/commands file are not looked for: copy the skill's folder to .harness-config/skills/another-skill."],
            Checked(resume: "Use {skill.another-skill} here.\n"));
        Assert.Empty(Checked(prompt: "Use {skill.release-notes} here.\n", lookup: null));
    }

    /// <summary>
    /// A skill a step inside a group cannot use, and a placeholder of its prompt that names no skill, each say the step's
    /// whole path, as 0.7.2 said them: the words are made only where the skill holds a problem for the step, and then by
    /// the path. Red where a nested step's skill refusals are said by its own name, or the words that stood for the step in
    /// the first asking are said (WorkflowValidator.Skills).
    /// </summary>
    [Fact]
    public void ANestedStepsSkillRefusals_SayItsWholePath()
    {
        SkillAt(AgentSkills.HarnessPlace, "release-notes", "---\nname: release-notes\ndescription: d\nallowed-tools: [Edit]\n---\nWrites.\n");
        var file = Path.Combine(_temp.Path, ".harness-config", "skills", "release-notes", "SKILL.md");

        Assert.Equal(
            [
                "step 'planning.implement' resumePrompt 'prompts/again.md' line 2 names {skill.} alone: name one - {skill.<name>} names it by its folder's name",
                $"skill 'release-notes' ('{file}') cannot be used by step 'planning.implement': it asks for the tool 'Edit', and agent 'implementer' has no 'write' capability",
            ],
            Checked(resume: "Use {skill.release-notes} here.\nAnd {skill.} there.\n"));
    }

    /// <summary>
    /// A skill the prompt of a step at every depth names is looked for once, and no step's words are made where the skill holds
    /// nothing against it: a flow whose every level, 10, 1,000 and 100,000 deep, holds a reason step whose prompt names one
    /// skill the step can use holds, the skill's folder looked for once, in work and text linear in the depth. Red where a
    /// step's words are made to ask what the skill holds against it (WorkflowValidator.Skills), or the skill is looked for
    /// again for each step that names it (WorkflowValidator.SkillOf).
    /// </summary>
    [Fact]
    public void ASkillNamedAtEveryDepth_IsLookedForOnce_WithNoStepsWordsMadeUnsaid()
    {
        SkillAt(AgentSkills.HarnessPlace, "release-notes", GoodSkill);

        var files = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["agents/implementer.md"] = "---\nname: implementer\ndescription: does the work\ncapabilities: [read]\n---\nYou do the work.\n",
            ["prompts/implement.md"] = "Use {skill.release-notes} here.\n",
            ["schemas/implement.json"] = """{ "type": "object", "additionalProperties": false, "properties": { "done": { "type": "boolean" } }, "required": ["done"] }""",
        };
        var looked = new LookedForFileSystem(new PhysicalFileSystem(FilePermissionsFactory.Create()), "release-notes");
        var skills = Skills(looked);

        LinearWork.HoldsAtAnySize(
            size =>
            {
                var definition = Advised(Nest(
                    size,
                    (level, inner) =>
                    [
                        Step(
                            Name("r", level),
                            "reason",
                            ("agent", Text("implementer")),
                            ("prompt", Text("prompts/implement.md")),
                            ("outputs", Text("schemas/implement.json"))),
                        Map(("name", Text(Name("g", level))), ("steps", inner)),
                    ],
                    Step("leaf", "orient")));

                return () =>
                {
                    looked.Times = 0;

                    Assert.Empty(WorkflowValidator.Validate(
                        definition,
                        hasCommitTemplate: false,
                        (path, owner) => owner is null ? files.GetValueOrDefault(path) : null,
                        skills: skills));
                    Assert.Equal(1, looked.Times);
                };
            },
            "a skill named at every depth");
    }

    /// <summary>The body of an agent definition is the system prompt, sent as written: a skill is named in a step's prompt.</summary>
    [Fact]
    public void AnAgentBodyNamesNoSkill()
    {
        SkillAt(AgentSkills.HarnessPlace, "release-notes", GoodSkill);

        var problems = Checked(
            agent: """
                ---
                name: implementer
                description: does the work
                capabilities: [read]
                ---
                You do the work.
                The notes are written by {skill.release-notes}.
                """,
            prompt: "Do the work.\n");

        Assert.Equal(["agent 'implementer' names {skill.release-notes} in its body (line 7): the body is the system prompt and is sent as written. Name the skill in a step's prompt"], problems);
    }

    /// <summary>Every problem of every prompt is reported together, each refusal one line of its own.</summary>
    private IReadOnlyList<string> Checked(string? prompt = null, string? resume = null, string? agent = null, AgentSkills? lookup = null)
    {
        var files = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["prompts/implement.md"] = prompt ?? "Do the work.\n",
        };

        if (resume is not null)
        {
            files["prompts/again.md"] = resume;
        }

        agent ??= """
            ---
            name: implementer
            description: does the work
            capabilities: [read]
            ---
            You do the work.
            """;

        files["agents/implementer.md"] = agent;

        // A step that resumes itself runs again - inside a repeat - for its resumePrompt is what it is asked with then.
        var text = resume is null
            ? "name: flow\nsteps:\n  - name: implement\n    type: reason\n    agent: implementer\n    prompt: prompts/implement.md\n    outputs: schemas/implement.json\n"
            : "name: flow\nsteps:\n  - name: planning\n    repeat:\n      until: implement.done\n      maxIterations: 3\n    steps:\n      - name: implement\n        type: reason\n        agent: implementer\n        prompt: prompts/implement.md\n        resumePrompt: prompts/again.md\n        resume: implement\n        outputs: schemas/implement.json\n";

        files["schemas/implement.json"] = """{ "type": "object", "additionalProperties": false, "properties": { "done": { "type": "boolean" } }, "required": ["done"] }""";

        return [.. WorkflowValidator.Validate(
            TestAdvice.Named(WorkflowFileParser.Parse("flow.yml", text)),
            hasCommitTemplate: false,
            (path, owner) => owner is null ? files.GetValueOrDefault(path) : null,
            skills: lookup ?? Skills())];
    }

    private AgentSkills Skills(IFileSystem? fileSystem = null)
        => new(fileSystem ?? new PhysicalFileSystem(FilePermissionsFactory.Create()), HostDoubles.Platform(home: Path.Combine(_temp.Path, "home")), _temp.Path, name => name == ClaudeTranscripts.ConfigDirectoryVariable ? Path.Combine(_temp.Path, "user", ".claude") : null);

    /// <summary>The real file system, counting how often a directory named <paramref name="named"/> is looked for.</summary>
    /// <param name="inner">The file system every member passes through to.</param>
    /// <param name="named">The directory's name.</param>
    private sealed class LookedForFileSystem(IFileSystem inner, string named) : PassThroughFileSystem(inner)
    {
        /// <summary>How often it was looked for.</summary>
        public int Times { get; set; }

        /// <inheritdoc/>
        public override bool DirectoryExists(string path)
        {
            Times += string.Equals(Path.GetFileName(path), named, StringComparison.Ordinal) ? 1 : 0;
            return base.DirectoryExists(path);
        }
    }

    private AgentSkillFound? Find(string name, string? user = null)
        => new AgentSkills(
            new PhysicalFileSystem(FilePermissionsFactory.Create()),
            HostDoubles.Platform(home: Path.Combine(_temp.Path, "home")),
            _temp.Path,
            variable => variable == ClaudeTranscripts.ConfigDirectoryVariable ? user ?? Path.Combine(_temp.Path, "user", ".claude") : null).Find(name);

    private AgentSkillFound Found(string folder)
    {
        var found = Find(Path.GetFileName(folder)!);
        Assert.NotNull(found);
        return found;
    }
}
