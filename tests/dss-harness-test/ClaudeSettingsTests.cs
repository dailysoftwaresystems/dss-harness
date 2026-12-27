using System.Text.Json.Nodes;
using DssHarness.Core.Agents;
using DssHarness.Core.Agents.Policy;
using DssHarness.Core.Repository;
using Xunit;

namespace DssHarness.Tests;

/// <summary>
/// The launch's settings file for Claude Code, rendered from the same policy the engine answers
/// with: an ask rule for every tool, the restriction rules as deny rules - absolute once for each
/// root in the POSIX form Claude Code matches, a write refused by an Edit rule, none where it would
/// cover a root the launch writes - the engine's env, and the user's hooks off.
/// </summary>
/// <remarks>
/// Every rule is asserted as Claude Code reads it, written out whole for a Windows root and a POSIX
/// root alike: what Claude Code matches is the string, so the string is what is pinned. The roots
/// are spelled as text and never touched, so both spellings are rendered on every system.
/// </remarks>
public sealed class ClaudeSettingsTests
{
    /// <summary>The ground of an agent with a worktree, on a Windows drive: a main checkout it reads, a worktree and a work directory it writes.</summary>
    private static readonly (string Main, string Worktree, string Work) Windows =
        (@"C:\Users\dev\repo", @"C:\Users\dev\worktrees\a1", @"C:\Users\dev\repo\.orchestrators\r1\work\a1");

    /// <summary>The same ground on a POSIX system.</summary>
    private static readonly (string Main, string Worktree, string Work) Posix =
        ("/home/dev/repo", "/home/dev/worktrees/a1", "/home/dev/repo/.orchestrators/r1/work/a1");

    private static (string Main, string Worktree, string Work) Ground(string system) => system == "windows" ? Windows : Posix;

    private static AgentPolicyGround SettingsGround((string Main, string Worktree, string Work) ground, IReadOnlyList<AgentRestriction> restrictions)
        => PolicyGrounds.Of(
            ground.Worktree,
            [ground.Main],
            [ground.Worktree, ground.Work],
            [],
            [],
            restrictions);

    /// <summary>The deny rules of a rendered settings file, in the order they are written.</summary>
    private static List<string> Deny(string rendered)
        => [.. JsonNode.Parse(rendered)!["permissions"]!["deny"]!.AsArray().Select(rule => (string)rule!)];

    /// <summary>
    /// The tools of a launch by Claude Code's own names: the engine's tool server's - none of Claude Code's own shell or
    /// file tools is ever given.
    /// </summary>
    private static readonly string[] Served = ["mcp__dssharness__view_file", "mcp__dssharness__measure"];

    /// <summary>
    /// The settings hold the engine's names and nothing else: no name of Claude Code's own shell - no launch is given it -
    /// and the tokens one answer of the engine's tool server may take, a page whole, written as Claude Code reads it.
    /// </summary>
    [Fact]
    public void TheSettingsHoldWhatTheEngineDecidesAndNothingElse()
    {
        var rendered = ClaudeSettings.Render(Served, SettingsGround(Windows, []), _ => StringComparison.OrdinalIgnoreCase);

        Assert.Equal(
            """
            {
              "disableAllHooks": true,
              "fallbackModel": [],
              "switchModelsOnFlag": false,
              "outputStyle": "default",
              "env": {
                "DISABLE_COMPACT": "1",
                "DISABLE_AUTOUPDATER": "1",
                "CLAUDE_CODE_SUBPROCESS_ENV_SCRUB": "1",
                "CLAUDE_CODE_RETRY_WATCHDOG": "0",
                "MAX_MCP_OUTPUT_TOKENS": "98304",
                "CLAUDE_CODE_MCP_AUTO_BACKGROUND_MS": "0",
                "CLAUDE_CODE_PROMPT_CACHE_TTL": "5m",
                "CLAUDE_CODE_SUBAGENT_PROMPT_CACHE_TTL": "5m",
                "FORCE_PROMPT_CACHING_5M": "0",
                "DISABLE_PROMPT_CACHING": "0",
                "DISABLE_PROMPT_CACHING_HAIKU": "0",
                "DISABLE_PROMPT_CACHING_SONNET": "0",
                "DISABLE_PROMPT_CACHING_OPUS": "0",
                "DISABLE_PROMPT_CACHING_FABLE": "0",
                "DISABLE_PROMPT_CACHING_MYTHOS": "0"
              },
              "permissions": {
                "ask": [
                  "mcp__dssharness__view_file",
                  "mcp__dssharness__measure"
                ],
                "deny": []
              }
            }
            """.ReplaceLineEndings().TrimEnd(),
            rendered.ReplaceLineEndings().TrimEnd());
    }

    /// <summary>
    /// A launch run inside this tool's isolation turns Claude Code's own sandbox off, written after the output style and
    /// before the environment, so the user's own settings cannot start one that nothing inside could run in; its
    /// environment is every launch's, and no other.
    /// </summary>
    [Fact]
    public void AnIsolatedLaunch_TurnsClaudeCodesOwnSandboxOff()
    {
        var rendered = ClaudeSettings.Render(Served, SettingsGround(Posix, []), _ => StringComparison.Ordinal, isolated: true);
        var whole = JsonNode.Parse(rendered)!;

        Assert.False(whole["sandbox"]!["enabled"]!.GetValue<bool>());
        Assert.Equal(ClaudeSettings.LaunchedWith("5m").Select(variable => variable.Key), whole["env"]!.AsObject().Select(variable => variable.Key));
        Assert.Equal(["disableAllHooks", "fallbackModel", "switchModelsOnFlag", "outputStyle", "sandbox", "env", "permissions"], whole.AsObject().Select(entry => entry.Key));
    }

    [Theory]
    [InlineData("windows", "Read(//c/Users/dev/repo/.harness-config/workflows/.env/**)", "Read(//c/Users/dev/claude/**)")]
    [InlineData("posix", "Read(//home/dev/repo/.harness-config/workflows/.env/**)", "Read(//home/dev/claude/**)")]
    public void EachCredentialSlotAndClaudeCodeDirectory_IsAReadDenyRule_ThatClaudeCodeAppliesToItsSearches(string system, string slotRule, string claudeRule)
    {
        var (main, worktree, work) = Ground(system);
        var separator = system == "windows" ? @"\" : "/";
        var slot = string.Join(separator, main, ".harness-config", "workflows", ".env");
        var claude = string.Join(separator, main[..main.LastIndexOf(separator, StringComparison.Ordinal)], "claude");

        var rendered = ClaudeSettings.Render(
            Served,
            PolicyGrounds.Of(worktree, [main], [worktree, work], [slot], [claude], []),
            _ => StringComparison.OrdinalIgnoreCase);

        Assert.Equal([slotRule, claudeRule], Deny(rendered));
    }

    /// <summary>
    /// Each place the user keeps credentials in is a read deny rule after the slots' and the Claude Code directories': a
    /// directory for all it holds, a file for itself.
    /// </summary>
    [Theory]
    [InlineData("windows", @"C:\Users\dev", "Read(//c/Users/dev/.ssh/**)", "Read(//c/Users/dev/.netrc)")]
    [InlineData("posix", "/home/dev", "Read(//home/dev/.ssh/**)", "Read(//home/dev/.netrc)")]
    public void EachPlaceTheUserKeepsCredentialsIn_IsAReadDenyRule_ADirectoryForAllItHolds(string system, string home, string directoryRule, string fileRule)
    {
        var (main, worktree, work) = Ground(system);
        var separator = system == "windows" ? @"\" : "/";

        var rendered = ClaudeSettings.Render(
            Served,
            PolicyGrounds.Of(worktree, [main], [worktree, work], [], [], [], credentialPlaces: [new DssHarness.Core.Agents.Isolation.HiddenPlace(home + separator + ".ssh", Directory: true), new DssHarness.Core.Agents.Isolation.HiddenPlace(home + separator + ".netrc", Directory: false)]),
            _ => StringComparison.OrdinalIgnoreCase);

        Assert.Equal([directoryRule, fileRule], Deny(rendered));
    }

    /// <summary>
    /// Each restriction is written once for each root, absolute in the POSIX form Claude Code matches every path in - a
    /// Windows drive a lowercase segment of its own, its colon gone - and a write refused by an Edit rule, which Claude
    /// Code holds its Write, Edit and NotebookEdit tools to: it matches a file tool's path against Read and Edit rules
    /// alone, and a Write rule never.
    /// </summary>
    [Theory]
    [InlineData(
        "windows",
        "Edit(//c/Users/dev/worktrees/a1/.github/**)",
        "Edit(//c/Users/dev/repo/.github/**)",
        "Edit(//c/Users/dev/repo/.orchestrators/r1/work/a1/.github/**)",
        "Read(//c/Users/dev/worktrees/a1/secrets/**)",
        "Read(//c/Users/dev/repo/secrets/**)",
        "Read(//c/Users/dev/repo/.orchestrators/r1/work/a1/secrets/**)")]
    [InlineData(
        "posix",
        "Edit(//home/dev/worktrees/a1/.github/**)",
        "Edit(//home/dev/repo/.github/**)",
        "Edit(//home/dev/repo/.orchestrators/r1/work/a1/.github/**)",
        "Read(//home/dev/worktrees/a1/secrets/**)",
        "Read(//home/dev/repo/secrets/**)",
        "Read(//home/dev/repo/.orchestrators/r1/work/a1/secrets/**)")]
    public void TheRestrictionsAreDenyRules_AbsoluteOnceForEachRoot(
        string system,
        string worktreeEdit,
        string mainEdit,
        string workEdit,
        string worktreeRead,
        string mainRead,
        string workRead)
    {
        var rendered = ClaudeSettings.Render(
            Served,
            SettingsGround(
                Ground(system),
                [
                    new("Write(.github/**)", AgentPolicySource.Config),
                    new("Read(secrets/**)", AgentPolicySource.Agent),
                ]),
            _ => StringComparison.OrdinalIgnoreCase);

        // The working directory first, then the main checkout, then the work directory: the one list of roots, in its
        // order.
        Assert.Equal([worktreeEdit, mainEdit, workEdit, worktreeRead, mainRead, workRead], Deny(rendered));
    }

    /// <summary>
    /// Each name is written as the name it is in the gitignore patterns Claude Code reads its path rules as: a character
    /// gitignore gives a meaning - a wildcard, a bracket, the backslash, a negation's or a comment's mark - and the white
    /// space a name ends with after a backslash, which gitignore reads as the character after it; a line break, which no
    /// gitignore pattern holds, as <c>?</c>, a broader deny on the safe side; a POSIX root's backslash a character of a
    /// name, a Windows root's a separator. A rule's pattern means there what it means to the engine: its literal text
    /// escaped and its wildcards kept, one not anchored led by <c>**/</c>, which keeps it matching at any depth, one naming
    /// a directory ended by <c>/**</c>, which keeps it matching what is beneath one alone; a class, and a choice, the
    /// wildcard that takes no less.
    /// </summary>
    [Fact]
    public void EachNameIsWrittenAsTheNameItIs_AndEachPatternAsItMeans_InClaudeCodesGitignorePatterns()
    {
        const string Worktree = @"/home/dev/a\b";
        const string Main = "/home/dev/[re]*?!#po ";

        var posix = ClaudeSettings.Render(
            Served,
            PolicyGrounds.Of(
                Worktree,
                [Main],
                [Worktree],
                [],
                [],
                [new("Read(*.env)", AgentPolicySource.Config), new("Write(build/)", AgentPolicySource.Config), new(@"Read(docs\[x]#1!/**)", AgentPolicySource.Config)],
                credentialPlaces: [new DssHarness.Core.Agents.Isolation.HiddenPlace("/home/dev/.netrc ", Directory: false), new DssHarness.Core.Agents.Isolation.HiddenPlace("/home/dev/line\nbreak", Directory: true)]),
            _ => StringComparison.Ordinal);

        Assert.Equal(
            [
                @"Read(//home/dev/.netrc\ )",
                "Read(//home/dev/line?break/**)",
                @"Read(//home/dev/a\\b/**/*.env)",
                @"Read(//home/dev/\[re\]\*\?\!\#po\ /**/*.env)",
                @"Edit(//home/dev/a\\b/**/build/**)",
                @"Edit(//home/dev/\[re\]\*\?\!\#po\ /**/build/**)",
                @"Read(//home/dev/a\\b/docs/*\#1\!/**)",
                @"Read(//home/dev/\[re\]\*\?\!\#po\ /docs/*\#1\!/**)",
            ],
            Deny(posix));

        var windows = ClaudeSettings.Render(
            Served,
            PolicyGrounds.Of(@"C:\Users\dev\[w] #1!", [@"C:\Users\dev\repo"], [@"C:\Users\dev\[w] #1!"], [], [], [new("Write(.github/**)", AgentPolicySource.Config)]),
            _ => StringComparison.OrdinalIgnoreCase);

        Assert.Equal([@"Edit(//c/Users/dev/\[w\] \#1\!/.github/**)", "Edit(//c/Users/dev/repo/.github/**)"], Deny(windows));
    }

    /// <summary>
    /// The working directory is a root of the launch's though no list of roots names it: a rule is written for it as for
    /// each root the policy decides over, from the one list of them.
    /// </summary>
    [Theory]
    [InlineData("windows", "Read(//c/Users/dev/worktrees/a1/secrets/**)", "Read(//c/Users/dev/repo/secrets/**)")]
    [InlineData("posix", "Read(//home/dev/worktrees/a1/secrets/**)", "Read(//home/dev/repo/secrets/**)")]
    public void TheWorkingDirectory_IsARootTheRulesAreWrittenFor_ThoughNoListNamesIt(string system, string worktreeRead, string mainRead)
    {
        var (main, worktree, _) = Ground(system);
        var rendered = ClaudeSettings.Render(
            Served,
            PolicyGrounds.Of(worktree, [main], [], [], [], [new("Read(secrets/**)", AgentPolicySource.Config)]),
            _ => StringComparison.OrdinalIgnoreCase);

        Assert.Equal([worktreeRead, mainRead], Deny(rendered));
    }

    /// <summary>
    /// The main checkout's .orchestrators/** holds the agent's own work directory: Claude Code's deny rules know no
    /// exception, so the engine holds that rule alone - not written for the main checkout, written for the worktree and the
    /// work directory, where nothing of it is written.
    /// </summary>
    [Theory]
    [InlineData("windows", "Edit(//c/Users/dev/worktrees/a1/.orchestrators/**)", "Edit(//c/Users/dev/repo/.orchestrators/r1/work/a1/.orchestrators/**)")]
    [InlineData("posix", "Edit(//home/dev/worktrees/a1/.orchestrators/**)", "Edit(//home/dev/repo/.orchestrators/r1/work/a1/.orchestrators/**)")]
    public void ARuleThatWouldCoverARootTheLaunchWrites_IsNotWrittenAsADenyRule(string system, string worktreeEdit, string workEdit)
    {
        var rendered = ClaudeSettings.Render(
            Served,
            SettingsGround(Ground(system), [new("Write(.orchestrators/**)", AgentPolicySource.Config)]),
            _ => StringComparison.OrdinalIgnoreCase);

        Assert.Equal([worktreeEdit, workEdit], Deny(rendered));
    }

    /// <summary>
    /// Each place denied is denied by each spelling it is given - a root, a credential slot, a place the user keeps
    /// credentials in - however names compare beneath it: on a volume that tells cases apart two spellings are two places,
    /// and a deny left out for either would let a tool of Claude Code's reach it.
    /// </summary>
    [Fact]
    public void EachPlaceDenied_IsDeniedByEachSpellingItIsGiven()
    {
        var (main, worktree, work) = Posix;
        const string Other = "/home/dev/Repo";

        var rendered = ClaudeSettings.Render(
            Served,
            PolicyGrounds.Of(
                worktree,
                [main, Other],
                [worktree, work],
                [main + "/.harness-config/workflows/.env", Other + "/.harness-config/workflows/.env"],
                [],
                [new("Read(secrets/**)", AgentPolicySource.Config)],
                credentialPlaces: [new DssHarness.Core.Agents.Isolation.HiddenPlace("/home/dev/.ssh", Directory: true), new DssHarness.Core.Agents.Isolation.HiddenPlace("/home/dev/.SSH", Directory: true)]),
            _ => StringComparison.OrdinalIgnoreCase);

        Assert.Equal(
            [
                "Read(//home/dev/repo/.harness-config/workflows/.env/**)",
                "Read(//home/dev/Repo/.harness-config/workflows/.env/**)",
                "Read(//home/dev/.ssh/**)",
                "Read(//home/dev/.SSH/**)",
                "Read(//home/dev/worktrees/a1/secrets/**)",
                "Read(//home/dev/repo/secrets/**)",
                "Read(//home/dev/Repo/secrets/**)",
                "Read(//home/dev/repo/.orchestrators/r1/work/a1/secrets/**)",
            ],
            Deny(rendered));
    }

    /// <summary>What the Windows machine's user keeps credentials in, which a WSL distribution reaches, is denied beside this user's.</summary>
    [Fact]
    public void APlaceTheWindowsMachinesUserKeepsCredentialsIn_IsDeniedBesideThisUsers()
    {
        var (_, worktree, work) = Posix;
        var ground = PolicyGrounds.Of(worktree, [], [worktree, work], [], [], [], credentialPlaces: [new DssHarness.Core.Agents.Isolation.HiddenPlace("/home/dev/.aws", Directory: true)]);
        var windowsUser = new DssHarness.Core.Agents.Isolation.WindowsUserGround(
            [new("/mnt/c/Users/dev/.aws", Directory: true), new("/mnt/c/Users/dev/.claude.json", Directory: false)],
            null);

        Assert.Equal(
            ["Read(//home/dev/.aws/**)", "Read(//mnt/c/Users/dev/.aws/**)", "Read(//mnt/c/Users/dev/.claude.json)"],
            Deny(ClaudeSettings.Render(Served, ground with { Hidden = ground.Hidden with { WindowsUser = windowsUser } }, _ => StringComparison.Ordinal)));
    }

    /// <summary>
    /// A place the user keeps credentials in that no reader can tell - a variable naming it on a device that is no drive and
    /// no share - is no deny rule's, for none could match it: a launch whose ground holds one is never begun. Those a reader
    /// can tell beside it are denied as ever.
    /// </summary>
    [Fact]
    public void APlaceNoReaderCanTell_IsNoDenyRules()
    {
        var (_, worktree, work) = Posix;

        var rendered = ClaudeSettings.Render(
            Served,
            PolicyGrounds.Of(
                worktree,
                [],
                [worktree, work],
                [],
                [],
                [],
                credentialPlaces:
                [
                    new DssHarness.Core.Agents.Isolation.UnplacedPlace(@"\\?\Volume{00000000-0000-0000-0000-000000000000}\gnupg\secring.gpg", "GNUPGHOME names a device", "set GNUPGHOME to a whole path on a drive or a share whose names Windows keeps as they are spelt before this tool starts, or unset it"),
                    new DssHarness.Core.Agents.Isolation.HiddenPlace("/home/dev/.ssh", Directory: true),
                ]),
            _ => StringComparison.Ordinal);

        Assert.Equal(["Read(//home/dev/.ssh/**)"], Deny(rendered));
    }

    /// <summary>
    /// Whether a rule would cover a root the launch writes is asked as names compare beneath each root, on its own volume:
    /// a rule spelt in another case than the work directory it would cover is left out for the main checkout where its
    /// volume finds a name in any case, and written for it where that volume tells cases apart, for there it names another
    /// place - whatever the other roots' volumes do.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ARuleIsLeftOutForARoot_OnlyAsNamesCompareBeneathThatRoot(bool mainFolds)
    {
        var main = Posix.Main;
        string[] expected = mainFolds
            ? ["Edit(//home/dev/worktrees/a1/.ORCHESTRATORS/**)", "Edit(//home/dev/repo/.orchestrators/r1/work/a1/.ORCHESTRATORS/**)"]
            : ["Edit(//home/dev/worktrees/a1/.ORCHESTRATORS/**)", "Edit(//home/dev/repo/.ORCHESTRATORS/**)", "Edit(//home/dev/repo/.orchestrators/r1/work/a1/.ORCHESTRATORS/**)"];

        var rendered = ClaudeSettings.Render(
            Served,
            SettingsGround(Posix, [new("Write(.ORCHESTRATORS/**)", AgentPolicySource.Config)]),
            root => root == main && mainFolds ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

        Assert.Equal(expected, Deny(rendered));
    }

    /// <summary>
    /// A root the launch writes beneath another by a path no pattern reads - a name of white space alone in it - is not known
    /// covered by a rule there, so the rule is written for that other root as for every root: the engine, which cannot
    /// decide a write beneath it, denies one too. Never a failure of the launch.
    /// </summary>
    [Fact]
    public void ARootWrittenBeneathAnotherByAPathNoPatternReads_IsNotKnownCovered_SoTheRuleIsWritten()
    {
        var rendered = ClaudeSettings.Render(
            Served,
            SettingsGround(("/home/dev/repo", "/home/dev/worktrees/a1", "/home/dev/repo/\u00A0/w"), [new("Write(.ORCHESTRATORS/**)", AgentPolicySource.Config)]),
            _ => StringComparison.Ordinal);

        Assert.Equal(
            ["Edit(//home/dev/worktrees/a1/.ORCHESTRATORS/**)", "Edit(//home/dev/repo/.ORCHESTRATORS/**)", "Edit(//home/dev/repo/\\\u00A0/w/.ORCHESTRATORS/**)"],
            Deny(rendered));
    }

    [Fact]
    public void WebRulesAreWebFetchDomainRules_AndTheWebWholeWebSearchBesideIt()
    {
        var domain = ClaudeSettings.Render(["WebFetch", "WebSearch"], SettingsGround(Posix, [new("Web(pastebin.com)", AgentPolicySource.Config)]), _ => StringComparison.Ordinal);
        var whole = ClaudeSettings.Render(["WebFetch", "WebSearch"], SettingsGround(Posix, [new("Web(*)", AgentPolicySource.Config)]), _ => StringComparison.Ordinal);

        Assert.Equal(["WebFetch(domain:pastebin.com)"], Deny(domain));
        Assert.Equal(["WebFetch", "WebSearch"], Deny(whole));
    }
}
