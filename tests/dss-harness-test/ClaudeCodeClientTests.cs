using System.Text.Json;
using System.Text.Json.Nodes;
using DssHarness.Core.Agents;
using DssHarness.Core.Agents.ClaudeCode;
using DssHarness.Core.Agents.Policy;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;
using DssHarness.Core.Runners;

namespace DssHarness.Tests;

/// <summary>
/// The Claude Code client over the fake <c>claude</c> played from a script: every launch a new session streamed both
/// ways by the one argument list, the engine its host - the calls it asks answered from the agent's policy, an answer
/// that does not read sent back, a message given while it works, a handoff asked when the run pauses, every message held
/// to the model asked for, a key the launch reports invalid passed over, and a session file it left removed.
/// </summary>
public sealed class ClaudeCodeClientTests : IDisposable
{
    private const string Model = "claude-sonnet-5-5";

    private const string Schema = """{"type":"object","properties":{"answer":{"type":"string"}},"required":["answer"],"additionalProperties":false}""";

    /// <summary>
    /// How long a test's run may take: a client that never ends - or one that leaves a launch running that it should have
    /// ended - fails its test, and never holds the suite.
    /// </summary>
    private static readonly TestBound RunBound = TestBound.Hang;

    /// <summary>The stall bound of a row that holds the clock: as long as no machine takes, so nothing but the test passes it.</summary>
    private static readonly TimeSpan Stall = TimeSpan.FromHours(1);

    /// <summary>How far short of a bound's end a row that holds the clock stops: the least the clock tells.</summary>
    private static readonly TimeSpan JustShort = TimeSpan.FromTicks(1);

    /// <summary>The stall bound, in seconds, of a row no launch stalls in: only work gone wrong meets it, however busy the machine, for it counts from before the launch says what it runs as.</summary>
    private static readonly int StallHang = (int)TestBound.Hang.Span.TotalSeconds;

    private readonly CancellationTokenSource _bound = Bounded();

    private CancellationToken Token => _bound.Token;

    public void Dispose()
    {
        // A run the bound ended returns what it had found all the same: the bound reached is the failure.
        var reached = _bound.IsCancellationRequested && !TestContext.Current.CancellationToken.IsCancellationRequested;
        _bound.Dispose();

        if (reached)
        {
            throw new TimeoutException($"the test's run reached its {RunBound.Span.TotalSeconds:0} s bound: a launch was left running");
        }
    }

    private static CancellationTokenSource Bounded()
    {
        var bound = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        bound.CancelAfter(RunBound.Span);

        return bound;
    }

    /// <summary>
    /// A launch the engine made the session id of begins its session as that id - the one a skill's
    /// <c>${CLAUDE_SESSION_ID}</c> in its prompt was given - and says it as the session it began.
    /// </summary>
    [Fact]
    public async Task ALaunchTheEngineMadeTheSessionIdOf_BeginsItsSessionAsThatId()
    {
        using var kit = new Kit();
        kit.Script([new JsonObject()]);
        const string id = "3f2504e0-4f89-41d3-9a0c-0305e82c3301";

        var result = await kit.Client().RunAsync(kit.Run(new AgentOutput("o", Schema)) with { SessionId = id }, new Sink(), Token);

        Assert.Equal((id, id), (Value(Assert.Single(kit.Launches()).Arguments, "--session-id"), result.Session));
    }

    /// <summary>
    /// A launch is a new session, streamed both ways, by the whole argument list and nothing else: no <c>-p</c>, the prompt
    /// never an argument but the first message on its input after the <c>initialize</c> request, a session id the engine
    /// made and a new one for every launch, no session kept, no tool of Claude Code's own (<c>--tools ""</c>), every root
    /// but the working directory an <c>--add-dir</c>, the engine's tool server beside <c>--strict-mcp-config</c>, an ask
    /// rule for each of its tools; it runs in the agent's working directory, with the settings, the system prompt and the
    /// server it was given beside the stream.
    /// </summary>
    [Fact]
    public async Task ALaunch_IsANewSessionStreamedBothWays_ByTheOneArgumentList_InTheAgentsWorkingDirectory()
    {
        using var kit = new Kit();
        kit.Script([new JsonObject()]);

        var first = await kit.Client().RunAsync(kit.Run(new AgentOutput("o", Schema)), new Sink(), Token);
        var second = await kit.Client().RunAsync(kit.Run(new AgentOutput("o", Schema)), new Sink(), Token);

        Assert.Equal(AgentRunStatus.Completed, first.Status);
        Assert.Equal("""{"answer":"alpha"}""", first.StructuredOutput);

        var launches = kit.Launches();
        Assert.Equal(2, launches.Count);

        var argv = launches[0].Arguments;
        var session = Value(argv, "--session-id");
        Assert.True(Guid.TryParse(session, out _), session);
        Assert.NotEqual(session, Value(launches[1].Arguments, "--session-id"));
        Assert.Equal(first.Session, session);

        Assert.Equal(
            [
                "--input-format", "stream-json", "--output-format", "stream-json", "--verbose", "--include-partial-messages",
                "--replay-user-messages", "--session-id", session, "--no-session-persistence", "--model", Model,
                "--effort", "high", "--max-turns", "30", "--max-budget-usd", "2.5",
                "--permission-mode", "default", "--permission-prompt-tool", "stdio", "--permission-prompts", "host",
                "--tools", string.Empty, "--setting-sources", "user", "--strict-mcp-config",
                "--mcp-config", Path.Combine(kit.StepDirectory, ClaudeLaunch.McpFileName),
                "--settings", Path.Combine(kit.StepDirectory, ClaudeLaunch.SettingsFileName),
                "--append-system-prompt-file", Path.Combine(kit.StepDirectory, ClaudeLaunch.SystemFileName),
                "--exclude-dynamic-system-prompt-sections", "--include-hook-events",
                "--json-schema", AgentEnvelope.Schema(new AgentOutput("o", Schema)),
                "--add-dir", kit.WorkDirectory, "--add-dir", kit.Temp.Path,
            ],
            argv);
        Assert.DoesNotContain("-p", argv);
        Assert.DoesNotContain(argv, argument => argument is "--resume" or "--continue" or "--fallback-model" or "--print");
        Assert.DoesNotContain(argv, argument => argument.Contains("do the work", StringComparison.Ordinal));

        PathAssert.Same(kit.Worktree, launches[0].WorkingDirectory);
        Assert.Equal("be terse", File.ReadAllText(Path.Combine(kit.StepDirectory, ClaudeLaunch.SystemFileName)));

        var settings = JsonNode.Parse(File.ReadAllText(Path.Combine(kit.StepDirectory, ClaudeLaunch.SettingsFileName)))!;
        Assert.Equal(Given, settings["permissions"]!["ask"]!.AsArray().Select(rule => rule!.GetValue<string>()));
        Assert.Empty(settings["fallbackModel"]!.AsArray());
        Assert.Equal("""{"mcpServers":{"dssharness":{"type":"sdk","name":"dssharness","timeout":2147483647}}}""", File.ReadAllText(Path.Combine(kit.StepDirectory, ClaudeLaunch.McpFileName)));

        var read = launches[0].Read;
        Assert.Equal("initialize", read[0]["request"]?["subtype"]?.GetValue<string>());
        Assert.Equal("user", read[1]["type"]?.GetValue<string>());
        Assert.Equal("do the work", read[1]["message"]?["content"]?.GetValue<string>());
    }

    /// <summary>
    /// Two agents that share a task are appended one system prompt, byte for byte, which holds the task, and are sent what is
    /// their own in their first message alone; nothing Claude Code writes of its place comes before it, for its launch says so.
    /// </summary>
    [Fact]
    public async Task AgentsThatShareATask_AreAppendedItAlike_AndSentTheirOwnPartAsTheirMessage()
    {
        var sent = new List<(string System, string First)>();

        foreach (var definition in new[] { "you review errors", "you review tests" })
        {
            using var kit = new Kit();
            kit.Script([new JsonObject()]);
            var sink = new Sink();

            await kit.Client().RunAsync(kit.Run() with { SystemPrompt = definition, RunContext = "the facts", OwnFrom = kit.Run().UserPrompt.Length }, sink, Token);

            var launch = Assert.Single(kit.Launches());
            Assert.Contains("--exclude-dynamic-system-prompt-sections", launch.Arguments);
            sent.Add((File.ReadAllText(Path.Combine(kit.StepDirectory, ClaudeLaunch.SystemFileName)), launch.Read[1]["message"]!["content"]!.GetValue<string>()));
            Assert.Equal("do the work", AgentPromptParts.TaskOf(sink.Events.OfType<MessageSent>().First()));
        }

        Assert.Equal(sent[0].System, sent[1].System);
        Assert.Contains("do the work", sent[0].System, StringComparison.Ordinal);
        Assert.Contains("the facts", sent[0].System, StringComparison.Ordinal);
        Assert.DoesNotContain("the facts", sent[0].First, StringComparison.Ordinal);
        Assert.Equal(sent[0].First.Replace("errors", "tests", StringComparison.Ordinal), sent[1].First);
        Assert.Contains("you review errors", sent[0].First, StringComparison.Ordinal);
    }

    /// <summary>A root that is not there as the launch starts - the run's downloads before its first - is not named to Claude Code; one that is there is.</summary>
    [Fact]
    public async Task ARootThatIsNotThere_IsNotNamedToTheLaunch()
    {
        using var kit = new Kit();
        kit.Script([new JsonObject()]);
        var downloads = Path.Combine(kit.Temp.Path, ".downloads", "r1-20261225-123005");
        var run = kit.Run();
        run = run with { Ground = run.Ground! with { ReadRoots = [.. run.Ground.ReadRoots, downloads] } };

        await kit.Client().RunAsync(run, new Sink(), Token);
        Directory.CreateDirectory(downloads);
        await kit.Client().RunAsync(run, new Sink(), Token);

        Assert.Equal([false, true], kit.Launches().Select(launch => launch.Arguments.Contains(downloads)));
    }

    /// <summary>
    /// A launch's settings leave a deny rule out for a root only as names compare beneath that root on its own volume,
    /// whatever the machine's rule: a rule spelt in another case than the work directory it would cover is left out for
    /// the root above it where that root's volume finds a name in any case, and written where it tells cases apart, for
    /// there it names another place. The rule's pattern, anchored nowhere, is written beneath each root as it means there to
    /// the engine, its name at any depth (<c>**/</c>).
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ALaunchsDenyRules_AreLeftOutAsEachRootsVolumeComparesNames(bool folds)
    {
        using var kit = new Kit();
        kit.Script([new JsonObject()]);
        kit.FileSystem = new CaseOf(kit.Harness.FileSystem, kit.Temp.Path, folds);
        var run = kit.Run(new AgentOutput("o", Schema)) with { Ground = kit.Ground() with { Restrictions = [new("Write(WORK)", AgentPolicySource.Config)] } };

        var result = await kit.Client().RunAsync(run, new Sink(), Token);

        Assert.Equal(AgentRunStatus.Completed, result.Status);
        var settings = JsonNode.Parse(File.ReadAllText(Path.Combine(kit.StepDirectory, ClaudeLaunch.SettingsFileName)))!;
        Assert.Equal(
            new[] { kit.Worktree, kit.WorkDirectory }.Concat(folds ? [] : new[] { kit.Temp.Path }).Select(root => $"Edit({ClaudeForm(root)}/**/WORK)"),
            settings["permissions"]!["deny"]!.AsArray().Select(rule => rule!.GetValue<string>()));
    }

    /// <summary>A directory as Claude Code spells it in a rule: a Windows drive a lowercase segment of its own, its colon gone.</summary>
    private static string ClaudeForm(string directory)
        => directory.Length > 1 && directory[1] == ':' ? $"//{char.ToLowerInvariant(directory[0])}{directory[2..].Replace('\\', '/')}" : "/" + directory;

    /// <summary>
    /// How long a launch's requests are cached is its client's entry's <c>cacheTtl</c>, in the launch's settings' env and
    /// in its environment alike, and five minutes where the entry says none or the configuration declares no entry; a
    /// person's <c>ENABLE_PROMPT_CACHING_1H</c>, which the lifetimes outrank, changes nothing.
    /// </summary>
    [Fact]
    public async Task TheCacheTtl_IsTheClientsEntrys_InTheSettingsAndTheEnvironment_FiveMinutesWhereItSaysNone()
    {
        foreach (var (entry, expected) in new (AgentClientConfig? Entry, string Expected)[] { (new AgentClientConfig { CacheTtl = "1h" }, "1h"), (new AgentClientConfig(), "5m"), (null, "5m") })
        {
            using var kit = new Kit();
            kit.Script([new JsonObject()]);
            kit.Own["ENABLE_PROMPT_CACHING_1H"] = "1";
            var run = kit.Run() with
            {
                Entries = new AgentEntries(
                    new AgentProviderConfig { Name = "anthropic", Type = "anthropic", Api = "https://api.anthropic.com", Currency = "USD" },
                    new AgentModelConfig { Code = "claude-sonnet-5-5" },
                    entry),
            };

            Assert.Equal(AgentRunStatus.Completed, (await kit.Client().RunAsync(run, new Sink(), Token)).Status);

            var given = Assert.Single(kit.Runner.Requests).Environment;
            var env = JsonNode.Parse(File.ReadAllText(Path.Combine(kit.StepDirectory, ClaudeLaunch.SettingsFileName)))!["env"]!.AsObject();

            foreach (var name in ClaudeSettings.CacheTtlVariables)
            {
                Assert.Equal(expected, given[name]);
                Assert.Equal(expected, (string?)env[name]);
            }
        }
    }

    /// <summary>
    /// A launch's <c>cacheTtl</c> is the one say on how it caches: every other name Claude Code caches by is set off in
    /// the launch's settings' env and in its environment, so a person's <c>FORCE_PROMPT_CACHING_5M</c> - which outranks the
    /// lifetimes, and would cut the configured hour to five minutes - or a <c>DISABLE_PROMPT_CACHING</c> name - which would
    /// turn caching off for every model, or for one family's - never reaches Claude Code, and the hour reaches it as
    /// configured.
    /// </summary>
    [Fact]
    public async Task ThePersonsOwnCachingNames_NeverReachALaunch_ForItsCacheTtlIsTheOneSay()
    {
        using var kit = new Kit();
        kit.Script([new JsonObject()]);
        kit.Own["FORCE_PROMPT_CACHING_5M"] = "1";
        kit.Own["DISABLE_PROMPT_CACHING"] = "1";
        kit.Own["DISABLE_PROMPT_CACHING_SONNET"] = "true";
        var run = kit.Run() with
        {
            Entries = new AgentEntries(
                new AgentProviderConfig { Name = "anthropic", Type = "anthropic", Api = "https://api.anthropic.com", Currency = "USD" },
                new AgentModelConfig { Code = "claude-sonnet-5-5" },
                new AgentClientConfig { CacheTtl = "1h" }),
        };

        Assert.Equal(AgentRunStatus.Completed, (await kit.Client().RunAsync(run, new Sink(), Token)).Status);

        // What the launch was given, what its settings say, and what the program it started saw.
        var given = Assert.Single(kit.Runner.Requests).Environment;
        var env = JsonNode.Parse(File.ReadAllText(Path.Combine(kit.StepDirectory, ClaudeLaunch.SettingsFileName)))!["env"]!.AsObject();
        var seen = Assert.Single(kit.Launches()).Environment;

        foreach (var name in new[] { "FORCE_PROMPT_CACHING_5M", "DISABLE_PROMPT_CACHING", "DISABLE_PROMPT_CACHING_SONNET" })
        {
            Assert.Equal(("0", "0", "0"), (given[name], (string?)env[name], seen[name]));
        }

        foreach (var name in ClaudeSettings.CacheTtlVariables)
        {
            Assert.Equal(("1h", "1h", "1h"), (given[name], (string?)env[name], seen[name]));
        }
    }

    /// <summary>
    /// What a launch is given of the environment: nothing of a Claude Code session the engine was started in - the fake
    /// started as an engine started from the desktop app would hand it on, under <c>CLAUDE_CODE_ENTRYPOINT=claude-desktop</c>,
    /// sees none of it - no name that says who it is but what its way of signing in gives, no name the configuration
    /// appoints, the names the engine controls, and the Claude Code directory it reads - under a key, the entry's key and
    /// the provider's address. Every other name of the tool's own reaches it as it was.
    /// </summary>
    [Fact]
    public async Task TheEnvironment_HoldsWhatItsWayOfSigningInGives_AndNothingOfAHostSession()
    {
        using var kit = new Kit();
        kit.Script([new JsonObject()]);
        kit.Own["CLAUDE_CODE_ENTRYPOINT"] = "claude-desktop";
        kit.Own["CLAUDE_CODE_SSE_PORT"] = "51234";
        kit.Own["CLAUDECODE"] = "1";
        kit.Own["CLAUDE_PID"] = "4242";
        kit.Own["CLAUDE_EFFORT"] = "max";
        kit.Own["CLAUDE_AGENT_SDK_MCP_NO_PREFIX"] = "1";
        kit.Own["CLAUDE_PREVIEW_CLASSIFIER_FLOOR"] = "1";
        kit.Own["MCP_CONNECTION_NONBLOCKING"] = "true";
        kit.Own["claude_code_entrypoint_lower"] = "claude-desktop";
        kit.Own["ClaudeCode"] = "1";
        kit.Own["ZAI_API_KEY"] = "zk-ambient";
        kit.Own["DSSHARNESS_KEPT_NAME"] = "kept";
        var config = Directory.CreateDirectory(kit.Temp.Combine("claude-config")).FullName;
        var run = kit.Run(credential: new AgentCredential(AgentAuth.ApiKey, [new AgentKey("WORK_KEY", "sk-work")], "https://gateway.example", config)) with
        {
            Withheld = ["ZAI_API_KEY", "WORK_KEY"],
        };

        var result = await kit.Client().RunAsync(run, new Sink(), Token);

        Assert.Equal(AgentRunStatus.Completed, result.Status);

        var request = Assert.Single(kit.Runner.Requests);
        Assert.Equal((StreamKept.TailOfWholeLines, StreamKept.Tail, true), (request.OutputKept, request.ErrorKept, request.CutLine is not null));

        var given = request.Environment;
        Assert.Null(given["CLAUDE_CODE_ENTRYPOINT"]);
        Assert.Null(given["CLAUDE_CODE_SSE_PORT"]);
        Assert.Null(given["CLAUDECODE"]);

        // Its Agent SDK's, its previews' and MCP's too: a launch's MCP is the engine's server alone, connected before its init.
        Assert.Null(given["CLAUDE_PID"]);
        Assert.Null(given["CLAUDE_EFFORT"]);
        Assert.Null(given["CLAUDE_AGENT_SDK_MCP_NO_PREFIX"]);
        Assert.Null(given["CLAUDE_PREVIEW_CLASSIFIER_FLOOR"]);
        Assert.Null(given["MCP_CONNECTION_NONBLOCKING"]);

        // A host session's name in another case is the same variable on Windows, and is taken away in every spelling.
        Assert.Null(given["claude_code_entrypoint_lower"]);
        Assert.Null(given["ClaudeCode"]);
        Assert.Null(given["ZAI_API_KEY"]);
        Assert.False(given.ContainsKey("DSSHARNESS_KEPT_NAME"));
        Assert.Equal("sk-work", given["ANTHROPIC_API_KEY"]);
        Assert.Equal("https://gateway.example", given["ANTHROPIC_BASE_URL"]);
        Assert.Null(given["ANTHROPIC_AUTH_TOKEN"]);
        Assert.Null(given["CLAUDE_CODE_OAUTH_TOKEN"]);
        Assert.Equal(config, given["CLAUDE_CONFIG_DIR"]);

        foreach (var (name, value) in ClaudeSettings.LaunchedWith("5m"))
        {
            Assert.Equal(value, given[name]);
        }

        // The names the engine sets are its settings' env too, and none bounds a shell of Claude Code's own: it is given none.
        var env = JsonNode.Parse(File.ReadAllText(Path.Combine(kit.StepDirectory, ClaudeLaunch.SettingsFileName)))!["env"]!.AsObject();
        Assert.Equal(ClaudeSettings.LaunchedWith("5m").Select(name => name.Key), env.Select(name => name.Key));
        Assert.DoesNotContain(given.Keys.Concat(env.Select(name => name.Key)), name => name.StartsWith("BASH_", StringComparison.Ordinal) || name.StartsWith("CLAUDE_BASH_", StringComparison.Ordinal));

        var seen = Assert.Single(kit.Launches()).Environment;
        Assert.False(seen.ContainsKey("CLAUDE_CODE_ENTRYPOINT"), "a host session's name reached the launch");
        Assert.False(seen.ContainsKey("CLAUDE_CODE_SSE_PORT"), "a host session's name reached the launch");
        Assert.False(seen.ContainsKey("CLAUDECODE"), "a host session's name reached the launch");
        Assert.DoesNotContain(seen.Keys, name => name.Equals("claude_code_entrypoint_lower", StringComparison.OrdinalIgnoreCase) || name.Equals("ClaudeCode", StringComparison.OrdinalIgnoreCase));
        Assert.False(seen.ContainsKey("ZAI_API_KEY"), "a withheld name reached the launch");
        Assert.Equal("kept", seen["DSSHARNESS_KEPT_NAME"]);
        Assert.Equal("sk-work", seen["ANTHROPIC_API_KEY"]);
        Assert.Equal(config, seen[ClaudeTranscripts.ConfigDirectoryVariable]);

        foreach (var (name, value) in ClaudeSettings.LaunchedWith("5m"))
        {
            Assert.Equal(value, seen[name]);
        }
    }

    /// <summary>
    /// A launch that signs in with a token is given it under the name Claude Code reads that token from, whatever name the
    /// slot held it under, and no key beside it.
    /// </summary>
    [Theory]
    [InlineData(AgentAuth.OAuthToken, "CLAUDE_CODE_OAUTH_TOKEN")]
    [InlineData(AgentAuth.AuthToken, "ANTHROPIC_AUTH_TOKEN")]
    public async Task ALaunchSignedInWithAToken_IsGivenItUnderTheNameClaudeCodeReads(string auth, string read)
    {
        using var kit = new Kit();
        kit.Script([new JsonObject()]);
        kit.Own["ANTHROPIC_API_KEY"] = "sk-ambient";
        kit.Own[read] = "ambient";
        kit.Own["GATEWAY_TOKEN"] = "tok-1";

        var result = await kit.Client().RunAsync(kit.Run(credential: new AgentCredential(auth, [new AgentKey("GATEWAY_TOKEN", "tok-1")])) with { Withheld = ["GATEWAY_TOKEN"] }, new Sink(), Token);

        Assert.Equal(AgentRunStatus.Completed, result.Status);

        var seen = Assert.Single(kit.Launches()).Environment;
        Assert.Equal("tok-1", seen[read]);
        Assert.False(seen.ContainsKey("ANTHROPIC_API_KEY"), "an ambient key reached a launch that signs in with a token");
        Assert.False(seen.ContainsKey("GATEWAY_TOKEN"));
    }

    /// <summary>
    /// A launch loses what every child of an agent loses: a secret-shaped name the configuration never appointed, but one
    /// agentPolicy.keepEnvironment gives back - a host Claude Code session's among them, which it otherwise never
    /// inherits; a name of no secret's shape it keeps.
    /// </summary>
    [Fact]
    public async Task ALaunch_LosesWhatEveryChildOfAnAgentLoses()
    {
        using var kit = new Kit();
        kit.Script([new JsonObject()]);
        kit.Own["GITHUB_TOKEN"] = "ghp-1";
        kit.Own["NPM_TOKEN"] = "npm-1";
        kit.Own["PLAIN_NAME"] = "plain";
        kit.Own["MCP_GITHUB_TOKEN"] = "mcp-1";
        kit.Own["CLAUDE_CODE_MESSAGING_TOKEN"] = "session-1";

        var result = await kit.Client().RunAsync(kit.Run() with { Child = AgentChildSettings.Default with { KeepEnvironment = ["NPM_TOKEN", "MCP_GITHUB_TOKEN"] } }, new Sink(), Token);

        Assert.Equal(AgentRunStatus.Completed, result.Status);

        var seen = Assert.Single(kit.Launches()).Environment;
        Assert.False(seen.ContainsKey("GITHUB_TOKEN"), "a secret-shaped name reached a launch");
        Assert.Equal("npm-1", seen["NPM_TOKEN"]);
        Assert.Equal("plain", seen["PLAIN_NAME"]);
        Assert.Equal("mcp-1", seen["MCP_GITHUB_TOKEN"]);
        Assert.False(seen.ContainsKey("CLAUDE_CODE_MESSAGING_TOKEN"), "a host session's name no keep gives back reached a launch");
    }

    /// <summary>
    /// Under the machine's login a launch is given no key, whatever the tool's own environment holds: the identity names
    /// are taken from it, so an ambient key never bills in place of the login.
    /// </summary>
    [Fact]
    public async Task ALaunchUnderTheLogin_IsGivenNoKey()
    {
        using var kit = new Kit();
        kit.Script([new JsonObject()]);

        await kit.Client().RunAsync(kit.Run(), new Sink(), Token);

        var given = Assert.Single(kit.Runner.Requests).Environment;

        foreach (var name in ClaudeLaunch.IdentityNames)
        {
            Assert.Null(given[name]);
        }

        Assert.False(given.ContainsKey(ClaudeTranscripts.ConfigDirectoryVariable));
    }

    /// <summary>
    /// Every call the launch asks about is answered by the engine: a call of its tool server is allowed as asked, its input
    /// handed back whole, and run by the tool runtime - one the policy refuses there is denied with its rule's reason,
    /// which the model reads as the call's result, and is a denial in the events, in <c>denials.jsonl</c> and in the
    /// result; a tool the launch was not given - Claude Code's own shell among them - is refused by name.
    /// </summary>
    [Fact]
    public async Task ACallAllowed_RunsAsAsked_AndOneThePolicyRefuses_IsDeniedWithItsRuleAndReason()
    {
        using var kit = new Kit();
        var outside = kit.Temp.Combine("elsewhere", "x.txt");
        kit.Script(
        [
            new JsonObject
            {
                ["calls"] = new JsonArray(
                    new JsonObject { ["tool"] = ViewFile, ["input"] = new JsonObject { ["path"] = "a.txt" } },
                    new JsonObject { ["tool"] = "mcp__dssharness__create_file", ["input"] = new JsonObject { ["path"] = outside, ["content"] = "x" } },
                    new JsonObject { ["tool"] = "Bash", ["input"] = new JsonObject { ["command"] = "sudo rm -rf /" } },
                    new JsonObject { ["tool"] = "Agent", ["input"] = new JsonObject { ["prompt"] = "go" } }),
            },
        ]);
        var sink = new Sink();

        var result = await kit.Client().RunAsync(kit.Run(), sink, Token);

        Assert.Equal(AgentRunStatus.Completed, result.Status);
        Assert.Equal(4, result.ToolCalls);
        Assert.Equal(3, result.Denials);
        Assert.False(File.Exists(outside));

        var answers = Assert.Single(kit.Launches()).Read
            .Where(line => line["type"]?.GetValue<string>() == "control_response")
            .Select(line => line["response"]!["response"]!)
            .Where(answer => answer["mcp_response"] is null)
            .ToList();
        Assert.Equal(["allow", "allow", "deny", "deny"], answers.Select(answer => answer["behavior"]!.GetValue<string>()));
        Assert.Equal("a.txt", answers[0]["updatedInput"]!["path"]!.GetValue<string>());
        Assert.Equal(
            $"'Bash' is no tool this agent was given; it was given: {string.Join(", ", Given)}",
            answers[2]["message"]!.GetValue<string>());
        Assert.Equal(
            $"'Agent' is no tool this agent was given; it was given: {string.Join(", ", Given)}",
            answers[3]["message"]!.GetValue<string>());

        var denied = sink.Of<PermissionDenied>();
        Assert.Equal(["create_file", "Bash", "Agent"], denied.Select(denial => denial.Tool));
        Assert.Equal(denied.Skip(1).Select(denial => denial.Reason), answers.Skip(2).Select(answer => answer["message"]!.GetValue<string>()));

        var lines = File.ReadAllLines(Path.Combine(kit.StepDirectory, AgentCallRecords.DenialsFileName));
        Assert.Equal(3, lines.Length);
        Assert.Equal("Bash", JsonNode.Parse(lines[1])!["tool"]!.GetValue<string>());

        var finished = sink.Of<ToolCallFinished>();
        Assert.Equal([true, false, false, false], finished.Select(call => call.Ok));
        Assert.Contains("1\talpha", finished[0].Result, StringComparison.Ordinal);
        Assert.Contains(denied[0].Reason, finished[1].Result, StringComparison.Ordinal);
        Assert.Equal("""{"path":"a.txt"}""", finished[0].Input);
    }

    /// <summary>
    /// A write of a path Claude Code guards is refused on Claude Code's client by this tool's own policy, as on every other:
    /// the engine's tool server denies it by the rule that names it, and nothing is written.
    /// </summary>
    [Fact]
    public async Task AWriteOfAPathClaudeCodeGuards_IsRefusedByThePolicy()
    {
        using var kit = new Kit();
        kit.Script(
        [
            new JsonObject
            {
                ["calls"] = new JsonArray(
                    new JsonObject { ["tool"] = "mcp__dssharness__create_file", ["input"] = new JsonObject { ["path"] = "app/.envrc", ["content"] = "x" } }),
            },
        ]);
        var sink = new Sink();

        var result = await kit.Client().RunAsync(kit.Run(), sink, Token);

        Assert.Equal((AgentRunStatus.Completed, 1), (result.Status, result.Denials));
        Assert.Equal(("create_file", "Write(.envrc)"), sink.Of<PermissionDenied>().Select(denial => (denial.Tool, denial.Rule)).Single());
        Assert.False(Path.Exists(Path.Combine(kit.Worktree, "app")));
    }

    /// <summary>
    /// A Claude Code launch serves reads and writes through the harness, and no command: <c>--tools</c> names none of
    /// Claude Code's own - no <c>Bash</c>, <c>Read</c>, <c>Edit</c> or <c>Write</c> - and the launch is served the
    /// runtime's file tools, each with an ask rule, and no tool that runs a command; a served
    /// read and write go through the tool runtime. Red where a launch keeps Claude Code's own shell or file tools:
    /// <c>--tools</c> names them, or the init offers them.
    /// </summary>
    [Fact]
    public async Task AClaudeCodeLaunch_ServesReadsAndWritesThroughTheHarness_AndNoCommand()
    {
        using var kit = new Kit();
        kit.Script(
        [
            new JsonObject
            {
                ["calls"] = new JsonArray(
                    new JsonObject { ["tool"] = ViewFile, ["input"] = new JsonObject { ["path"] = "a.txt" } },
                    new JsonObject { ["tool"] = "mcp__dssharness__create_file", ["input"] = new JsonObject { ["path"] = "made.txt", ["content"] = "made\n" } }),
            },
        ]);
        var sink = new Sink();

        var result = await kit.Client().RunAsync(kit.Run(), sink, Token);

        Assert.True(result.Status == AgentRunStatus.Completed, $"{result.Status}: {result.Error}");

        // No tool of Claude Code's own: --tools is empty, and every tool the launch has is the engine's tool server's.
        Assert.Equal(string.Empty, Value(Assert.Single(kit.Launches()).Arguments, "--tools"));
        var settings = JsonNode.Parse(File.ReadAllText(Path.Combine(kit.StepDirectory, ClaudeLaunch.SettingsFileName)))!;
        Assert.Equal(Given, settings["permissions"]!["ask"]!.AsArray().Select(rule => rule!.GetValue<string>()));

        var offered = Assert.Single(sink.Of<SessionStarted>()).Tools;
        Assert.DoesNotContain("mcp__dssharness__run_command", offered);
        Assert.Contains(ViewFile, offered);
        Assert.Contains("mcp__dssharness__create_file", offered);
        Assert.DoesNotContain(offered, tool => tool is "Bash" or "Read" or "Edit" or "Write" or "Grep" or "Glob" or "NotebookEdit");

        // Each call ran through the runtime: the read its lines, the write its file - each named by the run's result, the
        // file read never among those written, as on an API client.
        Assert.Equal(0, result.Denials);
        Assert.Equal(1, result.FilesWritten);
        Assert.Equal(["a.txt", "made.txt"], result.Files.Select(Path.GetFileName));
        Assert.Equal(["made.txt"], result.Written.Select(Path.GetFileName));
        Assert.Equal("made\n", File.ReadAllText(Path.Combine(kit.Worktree, "made.txt")));

        var finished = sink.Of<ToolCallFinished>();
        Assert.Equal([true, true], finished.Select(call => call.Ok));
        Assert.All(finished, call => Assert.True(call.Ran));
        Assert.Contains("1\talpha", finished[0].Result, StringComparison.Ordinal);
    }

    /// <summary>
    /// A side-task's write on Claude Code holds the main tree's lock for its duration, where the tool runtime runs it: the
    /// write waits out whatever holds the tree, the chat saying so, and the hold goes with the write - the read beside it
    /// needs none.
    /// </summary>
    [Fact]
    public async Task ASideTasksWriteOnClaudeCode_TakesTheMainTreesLock_WaitingOutWhateverHoldsIt_AndLetsItGoAtItsEnd()
    {
        using var kit = new Kit();
        kit.Script(
        [
            new JsonObject
            {
                ["calls"] = new JsonArray(
                    new JsonObject { ["tool"] = "mcp__dssharness__create_file", ["input"] = new JsonObject { ["path"] = "w.txt", ["content"] = "written" } },
                    new JsonObject { ["tool"] = ViewFile, ["input"] = new JsonObject { ["path"] = "a.txt" } }),
            },
        ]);
        var sink = new Sink();
        var tree = DssHarness.Core.Orchestration.MainTreeWriteLock.NameFor(kit.Temp.Path);

        using var engine = DssHarness.Core.Platform.MachineWideMutex.TryHold(tree, "a test as the engine");

        Assert.NotNull(engine);

        var waits = DssHarness.Core.Platform.MachineWideHold.WaitBegins(tree);
        var running = Task.Run(() => kit.Client().RunAsync(kit.Run() with { Ground = kit.Ground() with { SideTask = true } }, sink, Token));

        // Let go only once the write's take of the lock waits - however long the suite's load holds the launch's call
        // back - so what it reports is a wait.
        await waits.WaitAsync(Token);
        Assert.False(running.IsCompleted, "the launch's write went on while the engine held the main tree's lock");
        Assert.False(File.Exists(Path.Combine(kit.Worktree, "w.txt")), "the write was made while the engine held the main tree's lock");
        Assert.Empty(sink.Of<PermissionDenied>());

        engine.Dispose();

        var result = await running;

        Assert.Equal(AgentRunStatus.Completed, result.Status);
        Assert.Empty(sink.Of<PermissionDenied>());
        Assert.Matches($@"^waited (a moment|\d+(\.\d)? s) for {System.Text.RegularExpressions.Regex.Escape(DssHarness.Core.Orchestration.MainTreeWriteLock.WaitedOutOnFromSideTask)} to end$", Assert.Single(sink.Of<Notice>()).Text);

        // The write's end let the hold go: the tree's lock is free again once the run has ended.
        Assert.Equal("written", File.ReadAllText(Path.Combine(kit.Worktree, "w.txt")));

        using var taken = DssHarness.Core.Platform.MachineWideMutex.TryHold(
            DssHarness.Core.Orchestration.MainTreeWriteLock.NameFor(kit.Temp.Path),
            "a test as the engine");

        Assert.NotNull(taken);
    }

    /// <summary>
    /// A side-task's edit of config.json on Claude Code, where a run is working over the tree, says in the chat where the
    /// edit reaches - the runtime's file tool making it, as on every client; a write of another file says nothing.
    /// </summary>
    [Fact]
    public async Task ASideTasksWriteOfTheConfiguration_OnClaudeCode_SaysInTheChatWhereItReaches_WhereARunIsLive()
    {
        using var kit = new Kit();
        var config = new DssHarness.Core.Repository.HarnessLayout(kit.Temp.Path, kit.Temp.Path).ConfigFile;
        kit.Script(
        [
            new JsonObject
            {
                ["calls"] = new JsonArray(
                    new JsonObject { ["tool"] = "mcp__dssharness__create_file", ["input"] = new JsonObject { ["path"] = config, ["content"] = "{}" } },
                    new JsonObject { ["tool"] = "mcp__dssharness__create_file", ["input"] = new JsonObject { ["path"] = "w.txt", ["content"] = "written" } }),
            },
        ]);
        var ground = PolicyGrounds.Of(kit.Worktree, [kit.Temp.Path], [kit.Temp.Path], [], [], []) with { SideTask = true, LiveRun = () => "r1", WorktreeRules = false, ProtectedPaths = false };
        var sink = new Sink();

        var result = await kit.Client().RunAsync(kit.Run() with { Ground = ground }, sink, Token);

        Assert.Equal(AgentRunStatus.Completed, result.Status);
        Assert.Empty(sink.Of<PermissionDenied>());
        Assert.Equal(
            "run 'r1' is working over this tree: the edit of config.json reaches its steps that start after it, and never one under way",
            Assert.Single(sink.Of<Notice>()).Text);
    }

    /// <summary>
    /// The stored stream is written as the launch runs, by the runner from the client's events: the launch's start, the
    /// prompt, the turn, the call and its result, the message, the turn's end, in that order, no delta among them; the
    /// control messages both ways are kept beside it.
    /// </summary>
    [Fact]
    public async Task TheStoredStream_IsWrittenAsTheLaunchRuns_AndTheControlMessagesBesideIt()
    {
        using var kit = new Kit();
        kit.Script([new JsonObject { ["calls"] = new JsonArray(new JsonObject { ["tool"] = ViewFile, ["input"] = new JsonObject { ["path"] = "a.txt" } }) }]);
        var result = await kit.StepRunner().RunAsync(kit.Step(), null, Token);

        Assert.Equal(AgentRunStatus.Completed, result.Status);

        var kinds = File.ReadAllLines(Path.Combine(kit.StepDirectory, "stream.jsonl"))
            .Select(line => JsonNode.Parse(line)!["kind"]!.GetValue<string>())
            .ToList();
        Assert.Equal(
            [
                "runStarted", "messageSent", "sessionStarted", "turnStarted", "toolCallStarted", "assistantMessage",
                "toolCallFinished", "assistantMessage", "turnFinished", "usageReported", "runFinished",
            ],
            kinds);

        // The engine's tool server's messages among them, each answered: its connection, before the launch's init, and the
        // call it runs once the engine allowed it.
        var control = File.ReadAllLines(Path.Combine(kit.StepDirectory, ClaudeLaunch.ControlFileName))
            .Select(line => JsonNode.Parse(line)!)
            .Select(line => (Kind: $"{line["type"]!.GetValue<string>()}:{(line["request"]?["subtype"] ?? line["response"]?["subtype"])!.GetValue<string>()}", Mcp: line["request"]?["message"]?["method"] ?? line["response"]?["response"]?["mcp_response"]?["result"]?["serverInfo"]?["name"]))
            .Select(line => line.Mcp is null ? line.Kind : $"{line.Kind}:{line.Mcp.GetValue<string>()}")
            .ToList();
        Assert.Equal(
            [
                "control_request:initialize",
                "control_request:mcp_message:initialize", "control_response:success:dssharness",
                "control_response:success",
                "control_request:mcp_message:notifications/initialized", "control_response:success",
                "control_request:mcp_message:tools/list", "control_response:success",
                "control_request:can_use_tool", "control_response:success",
                "control_request:mcp_message:tools/call", "control_response:success",
            ],
            control);
    }

    /// <summary>
    /// A launch of a step that has a codebase graph (<c>graph: tools</c>) is served the graph tool by the engine's own
    /// MCP server, from the same owner the API clients' tool comes from: the tool beside <c>--tools</c> with an ask rule
    /// in the launch's settings, taken by <c>system/init</c> (so its listing ends no launch), each call asked of the
    /// engine and answered by the tool runtime, its lines recorded where the run's graph lines are kept - a page past the
    /// first said in its call's end as the graph tool kept it, as on the API clients, so the run's account counts it.
    /// </summary>
    [Fact]
    public async Task AStepThatHasAGraph_IsServedItsToolByTheEngineServer_EachCallAskedAndRecorded()
    {
        using var kit = new Kit();
        var big = string.Join("\n", ["namespace Demo;", string.Empty, .. Enumerable.Range(1, 220).Select(at => $"// line {at} of the big file")]) + "\n";
        Directory.CreateDirectory(Path.Combine(kit.Worktree, "src"));
        File.WriteAllText(Path.Combine(kit.Worktree, "src", "Big.cs"), big);
        using var tree = await CodebaseGraphToolTests.TreeAsync(("src/Big.cs", big), ("src/Hub.cs", CodebaseGraphToolTests.HubFile(220, CodebaseGraphToolTests.Longer)));
        var tool = CodebaseGraphToolTests.Tool(tree, await CodebaseGraphToolTests.QueriesAsync(tree));
        var lines = new List<DssHarness.Core.Agents.Runtime.GraphStepLine>();
        kit.Script([new JsonObject { ["calls"] = new JsonArray(
            new JsonObject
            {
                ["tool"] = "mcp__dssharness__graph",
                ["input"] = new JsonObject { ["op"] = "outline", ["path"] = "src/Big.cs" },
            },
            new JsonObject
            {
                ["tool"] = "mcp__dssharness__graph",
                ["input"] = new JsonObject { ["op"] = "related", ["symbol"] = "Center", ["relation"] = "callers", ["depth"] = 2, ["page"] = 2 },
            }) }]);
        var sink = new Sink();

        var result = await kit.Client().RunAsync(kit.Run() with
        {
            Graph = new AgentGraphSupport(tool, line => lines.Add(line), Narrow: true)
            {
                Operations = DssHarness.Core.Agents.Runtime.CodebaseGraphTool.Operations(write: true, narrow: true),
            },
        }, sink, Token);

        Assert.Equal(AgentRunStatus.Completed, result.Status);

        // The ask rule beside the server's other tools, and the tool taken by the launch's init.
        var settings = JsonNode.Parse(File.ReadAllText(Path.Combine(kit.StepDirectory, ClaudeLaunch.SettingsFileName)))!;
        Assert.Contains(
            "mcp__dssharness__graph",
            settings["permissions"]!["ask"]!.AsArray().Select(rule => rule!.GetValue<string>()).ToArray());

        var started = Assert.Single(sink.Of<SessionStarted>());
        Assert.Contains("mcp__dssharness__graph", started.Tools);

        // Each call was asked of the engine and answered by the server, its line recorded; the page past the first is said
        // in its end as the graph tool kept it - the ask it resolved - and the first page says none.
        Assert.Equal(2, result.ToolCalls);
        Assert.DoesNotContain(sink.Of<PermissionDenied>(), denial => denial.Tool == "mcp__dssharness__graph");
        Assert.Equal(["outline", "related"], lines.OfType<DssHarness.Core.Agents.Runtime.GraphCallLine>().Select(call => call.Op));
        var center = Assert.IsType<DssHarness.Core.Codebase.GraphResolve.Found>(tool.Queries.Resolve("Center")).Card.Id;
        Assert.Equal(
            [null, new GraphPageAsk("related", DssHarness.Core.Codebase.GraphPageStore.KeyOf("related", new JsonObject { ["symbol"] = center, ["relation"] = "callers", ["depth"] = 2 }), 2)],
            sink.Of<ToolCallFinished>().Select(end => end.GraphPage));

        // The tool's answer reached the model: the outline of the file it asked for.
        var served = File.ReadAllLines(Path.Combine(kit.StepDirectory, ClaudeLaunch.ControlFileName))
            .Select(line => JsonNode.Parse(line)!)
            .Where(line => line["response"]?["response"]?["mcp_response"]?["result"]?["content"] is JsonArray)
            .SelectMany(line => line["response"]!["response"]!["mcp_response"]!["result"]!["content"]!.AsArray().Select(block => block!["text"]?.GetValue<string>() ?? ""))
            .ToList();
        Assert.Contains(served, text => text.Contains("Demo", StringComparison.Ordinal) && text.Contains("Big.cs", StringComparison.Ordinal));

        // The tool is served with every operation its step was given - its edit among them, as on the API clients: no
        // edit of Claude Code's own is given in its place.
        var schema = File.ReadAllLines(Path.Combine(kit.StepDirectory, ClaudeLaunch.ControlFileName))
            .Select(line => JsonNode.Parse(line)!)
            .Where(line => line["response"]?["response"]?["mcp_response"]?["result"]?["tools"] is JsonArray)
            .SelectMany(line => line["response"]!["response"]!["mcp_response"]!["result"]!["tools"]!.AsArray().OfType<JsonObject>())
            .Single(toolNamed => toolNamed["name"]?.GetValue<string>() == AgentGraphSupport.ToolName);

        Assert.Equal(
            DssHarness.Core.Agents.Runtime.CodebaseGraphTool.Read.Concat([DssHarness.Core.Agents.Runtime.GraphOp.Edit, DssHarness.Core.Agents.Runtime.GraphOp.WholeFile]).Select(DssHarness.Core.Agents.Runtime.CodebaseGraphTool.NameOf),
            [.. schema["inputSchema"]!.AsObject()["properties"]!.AsObject()["op"]!.AsObject()["enum"]!.AsArray().Select(one => one!.GetValue<string>())]);
    }

    /// <summary>
    /// A launch whose run is given the measure tool, on a ground that runs commands, is served it by the engine's own MCP
    /// server as the graph tool is: beside <c>--tools</c> with an ask rule, taken by <c>system/init</c>, each call asked of
    /// the engine and answered by the tool runtime - handed the id the launch's stream records the call by, and its records
    /// kept by that id in the step's directory, so a closure record's <c>measuredBy</c> finds it on this client as on the
    /// APIs. On a ground that runs no command - a read-only reviewer's - the same run is served no measure tool, and the
    /// launch runs: no client serves the tool its runtime does not offer, so no launch ends for a tool its server never
    /// listed.
    /// </summary>
    [Fact]
    public async Task ARunGivenTheMeasureTool_IsServedItWhereItsGroundRunsCommands_AndOnAReadOnlyGroundRunsWithout()
    {
        using var kit = new Kit();
        var asked = new List<AgentMeasureCall>();
        var measure = new AgentLegs
        {
            Measure = (call, _) =>
            {
                asked.Add(call);
                return Task.FromResult(new AgentMeasureAnswer(Measured: true, Passed: true, "passed", "the tests passed", Reason: null) { RunDirectory = "/runs/r1" });
            },
        };

        kit.Script([new JsonObject { ["calls"] = new JsonArray(new JsonObject
        {
            ["tool"] = "mcp__dssharness__measure",
            ["input"] = new JsonObject { ["leg"] = "windows", ["tests"] = new JsonArray("Shape"), ["cell"] = "windows / the plain form" },
        }) }]);
        var sink = new Sink();

        var result = await kit.Client().RunAsync(kit.Run() with
        {
            Ground = kit.Ground() with { Capabilities = [AgentCapability.Read, AgentCapability.Write, AgentCapability.Run] },
            Legs = measure,
        }, sink, Token);

        Assert.Equal(AgentRunStatus.Completed, result.Status);

        var settings = JsonNode.Parse(File.ReadAllText(Path.Combine(kit.StepDirectory, ClaudeLaunch.SettingsFileName)))!;
        Assert.Contains("mcp__dssharness__measure", settings["permissions"]!["ask"]!.AsArray().Select(rule => rule!.GetValue<string>()).ToArray());
        Assert.Contains("mcp__dssharness__measure", Assert.Single(sink.Of<SessionStarted>()).Tools);

        // The call answered by the runtime, handed the id its stream records it by, its records kept by that id.
        var started = Assert.Single(sink.Of<ToolCallStarted>());
        var call = Assert.Single(asked);

        Assert.Equal("mcp__dssharness__measure", started.Tool);
        Assert.Equal(started.Id, call.Id);
        Assert.Equal(("windows", "windows / the plain form"), (call.Leg, call.Cell));
        Assert.Equal(["Shape"], call.Tests);
        Assert.Equal(AgentMeasureSupport.RecordsOf(kit.StepDirectory, started.Id), call.Records);
        Assert.Equal("passed", AgentMeasureSupport.RecordOf(kit.Harness.FileSystem, kit.StepDirectory, started.Id)!["result"]!.GetValue<string>());
        Assert.True(Assert.Single(sink.Of<ToolCallFinished>(), finished => finished.Id == started.Id).Ok);

        // A read-only ground: no measure tool served, the launch runs, and nothing is asked of the measure.
        using var readOnly = new Kit();
        readOnly.Script([new JsonObject { ["text"] = "Nothing to measure." }]);
        var readOnlySink = new Sink();

        var reviewed = await readOnly.Client().RunAsync(readOnly.Run() with
        {
            Ground = readOnly.Ground() with { Capabilities = [AgentCapability.Read, AgentCapability.Web] },
            Legs = measure,
        }, readOnlySink, Token);

        Assert.Equal(AgentRunStatus.Completed, reviewed.Status);
        Assert.DoesNotContain("mcp__dssharness__measure", Assert.Single(readOnlySink.Of<SessionStarted>()).Tools);
        Assert.Single(asked);
    }

    /// <summary>
    /// Calls sent to the engine's server together run in the order they were sent: a measure sent right after an edit runs on
    /// the edited tree, and an edit sent after the measure lands once it ended. Red where a call takes its place as a thread
    /// begins it.
    /// </summary>
    [Fact]
    public async Task CallsSentTogether_RunInTheOrderTheyWereSent()
    {
        using var kit = new Kit();
        var seen = new List<string>();
        var legs = new AgentLegs
        {
            Measure = async (_, token) =>
            {
                seen.AddRange(Directory.EnumerateFiles(kit.Worktree, "*.made").Select(file => Path.GetFileName(file)).Order(StringComparer.Ordinal));
                await Task.Delay(50, token);
                seen.AddRange(Directory.EnumerateFiles(kit.Worktree, "*.made").Select(file => Path.GetFileName(file)).Order(StringComparer.Ordinal));
                return new AgentMeasureAnswer(Measured: true, Passed: true, "passed", null, Reason: null);
            },
        };

        static JsonObject Make(string path, bool more) => new() { ["tool"] = "mcp__dssharness__create_file", ["input"] = new JsonObject { ["path"] = path, ["content"] = "x\n" }, ["sentWithNext"] = more };

        kit.Script([new JsonObject { ["calls"] = new JsonArray(
            Make("a.made", more: true),
            new JsonObject { ["tool"] = "mcp__dssharness__measure", ["input"] = new JsonObject { ["leg"] = "windows", ["cell"] = "x" }, ["sentWithNext"] = true },
            Make("b.made", more: false)) }]);

        var result = await kit.Client().RunAsync(kit.Run() with
        {
            Ground = kit.Ground() with { Capabilities = [AgentCapability.Read, AgentCapability.Write, AgentCapability.Run] },
            Legs = legs,
        }, new Sink(), Token);

        Assert.Equal(AgentRunStatus.Completed, result.Status);
        Assert.Equal(["a.made", "a.made"], seen);
        Assert.True(File.Exists(Path.Combine(kit.Worktree, "b.made")));
    }

    /// <summary>
    /// A whole <c>view_file</c> of a file the graph holds parsed over the narrowing bound is answered with the file's
    /// outline on Claude Code as it is on the APIs (<c>graphReads: narrow</c>) - the tool runtime serving it narrows it,
    /// with the same words, recorded as a line of the step's graph and denied nothing; a ranged read of the same file
    /// passes, and a file the graph is not sure of passes whole, an escape <c>lowConfidence</c> recorded.
    /// </summary>
    [Fact]
    public async Task AWholeReadOfAParsedFileOverNarrowLines_IsAnsweredWithItsOutlineOnClaudeCode_AsViewFileIsOnTheAPIs()
    {
        using var kit = new Kit();
        var big = string.Join("\n", ["namespace Demo;", string.Empty, .. Enumerable.Range(1, 220).Select(at => $"// line {at} of the big file")]) + "\n";
        var generated = "// <auto-generated/>\n" + string.Join("\n", ["namespace Demo;", string.Empty, .. Enumerable.Range(1, 220).Select(at => $"// line {at} of the generated file")]) + "\n";
        // The agent works in the tree its graph's view is of, as every step with a tree of its own is served that tree's view.
        using var tree = await CodebaseGraphToolTests.TreeAsync(("src/Big.cs", big), ("src/Generated.g.cs", generated));
        var tool = CodebaseGraphToolTests.Tool(tree, await CodebaseGraphToolTests.QueriesAsync(tree));
        var lines = new List<DssHarness.Core.Agents.Runtime.GraphStepLine>();
        var bigPath = Path.Combine(tree.Tree, "src", "Big.cs");
        var generatedPath = Path.Combine(tree.Tree, "src", "Generated.g.cs");
        kit.Script([new JsonObject { ["calls"] = new JsonArray(
            new JsonObject { ["tool"] = ViewFile, ["input"] = new JsonObject { ["path"] = bigPath } },
            new JsonObject { ["tool"] = ViewFile, ["input"] = new JsonObject { ["path"] = bigPath, ["start_line"] = 3, ["end_line"] = 6 } },
            new JsonObject { ["tool"] = ViewFile, ["input"] = new JsonObject { ["path"] = generatedPath } }) }]);
        var sink = new Sink();

        var result = await kit.Client().RunAsync(kit.Run() with
        {
            Workspace = kit.Workspace() with { Worktree = tree.Tree, WorkingDirectory = tree.Tree },
            Ground = PolicyGrounds.Of(tree.Tree, [tree.Tree, kit.WorkDirectory], [tree.Tree, kit.WorkDirectory], [], [], []),
            Graph = new AgentGraphSupport(tool, line => lines.Add(line), Narrow: true)
            {
                Operations = DssHarness.Core.Agents.Runtime.CodebaseGraphTool.Operations(write: true, narrow: true),
            },
        }, sink, Token);

        Assert.Equal(AgentRunStatus.Completed, result.Status);

        // The whole read was answered with the file's outline, the same words as on the APIs, and recorded so - nothing
        // denied; the ranged read of the same file and the whole read of a file the graph is not sure of passed.
        Assert.Empty(sink.Of<PermissionDenied>());

        var outline = tool.Queries.OutlineFile("src/Big.cs")!;
        Assert.Equal(
            string.Join('\n', [
                "'src/Big.cs' is 222 lines and in the codebase graph, so its outline is given in place of the whole file: read the lines you need with start_line and end_line, or the file a page at a time with page, ask graph's body for a declaration by its name, or, if you need the file whole, say why with graph's wholeFile",
                $"outline of src/Big.cs ({DssHarness.Core.Output.ReportText.Counted(outline.Count, "declaration")}):",
                .. outline.Select(card => card.Start == card.End ? $" {card.Name} {card.Start}" : $" {card.Name} {card.Start}-{card.End}")]),
            sink.Of<ToolCallFinished>().First().Result);

        var outlinedLine = Assert.IsType<DssHarness.Core.Agents.Runtime.GraphOutlinedLine>(Assert.Single(lines.OfType<DssHarness.Core.Agents.Runtime.GraphOutlinedLine>()));
        Assert.Equal(("src/Big.cs", 222), (outlinedLine.Path, outlinedLine.Lines));

        var escaped = Assert.IsType<DssHarness.Core.Agents.Runtime.GraphEscapeLine>(Assert.Single(lines.OfType<DssHarness.Core.Agents.Runtime.GraphEscapeLine>()));
        Assert.Equal(("src/Generated.g.cs", DssHarness.Core.Agents.Runtime.GraphEscapeLine.LowConfidence), (escaped.Path, escaped.Escape));

        Assert.Equal([true, true, true], sink.Of<ToolCallFinished>().Select(call => call.Ok));
        Assert.Equal(3, result.ToolCalls);
    }

    /// <summary>
    /// An answer that does not read against its schema is sent back to the same launch with each problem by its path, as
    /// a repair message, and the answer that then reads completes the step.
    /// </summary>
    [Fact]
    public async Task AnAnswerThatDoesNotRead_IsSentBack_AndTheOneThatReadsCompletesTheStep()
    {
        using var kit = new Kit();
        kit.Script([new JsonObject { ["answer"] = Envelopes.Of(new JsonObject { ["answers"] = "a" }) }, new JsonObject { ["answer"] = Envelopes.Of(new JsonObject { ["answer"] = "b" }), ["text"] = "It is b." }]);
        var sink = new Sink();

        var result = await kit.Client().RunAsync(kit.Run(new AgentOutput("o", Schema)), sink, Token);

        Assert.Equal(AgentRunStatus.Completed, result.Status);
        Assert.Equal(("""{"answer":"b"}""", "It is b."), (result.StructuredOutput, result.FinalText));

        var repair = Assert.Single(sink.Of<OutputRepair>());
        Assert.Equal(1, repair.Attempt);
        Assert.Equal(["$.output: 'answer' is required and missing", "$.output.answers: is said by no property of the schema"], repair.Problems);

        var sent = sink.Of<MessageSent>();
        Assert.Equal([AgentMessageKind.FirstPrompt, AgentMessageKind.Repair], sent.Select(message => message.Which));
        Assert.Equal(
            "Your answer does not read against the schema it was asked for:\n"
                + "- $.output: 'answer' is required and missing\n"
                + "- $.output.answers: is said by no property of the schema\n"
                + "Answer again, as the schema says. Under output, give only the members that change, each whole: one you leave out keeps its last value.",
            sent[1].Text);

        // Each of the two exchanges is two of the model's answers - its text, then its answer's own block.
        Assert.Equal((4, 2), (result.Turns, sink.Of<TurnStarted>().Count));
    }

    /// <summary>An answer still wrong after its repairs ends the step <see cref="AgentRunStatus.InvalidOutput"/>.</summary>
    [Fact]
    public async Task AnAnswerStillWrongAfterItsRepairs_EndsInvalidOutput()
    {
        using var kit = new Kit();
        var wrong = new JsonObject { ["answer"] = Envelopes.Of(new JsonObject { ["answers"] = "a" }) };
        kit.Script([wrong.DeepClone().AsObject(), wrong.DeepClone().AsObject(), wrong.DeepClone().AsObject()]);
        var sink = new Sink();

        var result = await kit.Client().RunAsync(kit.Run(new AgentOutput("o", Schema)), sink, Token);

        Assert.Equal(AgentRunStatus.InvalidOutput, result.Status);
        Assert.Equal(2, sink.Of<OutputRepair>().Count);
        var problems = new StructuredOutputGate(new AgentOutput("o", Schema), new Masking()).Problems(wrong["answer"]);
        Assert.Equal($"the answer did not read against its schema after 2 repairs: {string.Join("; ", problems)}", result.Error);
    }

    /// <summary>
    /// A launch whose step may ask is held to the envelope that offers questions; an answer that asks ends the step Asked,
    /// with its questions, said by a PersonAsked.
    /// </summary>
    [Fact]
    public async Task AnAnswerThatAsks_EndsTheStepAsked()
    {
        using var kit = new Kit();
        kit.Script([new JsonObject { ["answer"] = Envelopes.Of(null, questions: [Envelopes.Question()]) }]);
        var sink = new Sink();
        var output = new AgentOutput("o", Schema, AskRounds: 2);

        var result = await kit.Client().RunAsync(kit.Run(output), sink, Token);

        Assert.Equal((AgentRunStatus.Asked, "Which cache is meant?", Envelopes.Notes), (result.Status, Assert.Single(result.Questions).Question, result.Notes));
        Assert.Equal(result.Questions, Assert.Single(sink.Of<PersonAsked>()).Questions);
        Assert.Equal(AgentEnvelope.Schema(output), Value(kit.Launches()[0].Arguments, "--json-schema"));
    }

    /// <summary>
    /// A launch whose own schema retries are spent ends <see cref="AgentRunStatus.InvalidOutput"/> with no further
    /// message: Claude Code has already asked as often as it will.
    /// </summary>
    [Fact]
    public async Task ALaunchWhoseOwnSchemaRetriesAreSpent_EndsInvalidOutput_WithNoFurtherMessage()
    {
        using var kit = new Kit();
        kit.Script([new JsonObject { ["subtype"] = "error_max_structured_output_retries" }]);
        var sink = new Sink();

        var result = await kit.Client().RunAsync(kit.Run(new AgentOutput("o", Schema)), sink, Token);

        Assert.Equal(AgentRunStatus.InvalidOutput, result.Status);
        Assert.Single(sink.Of<MessageSent>());
        Assert.Empty(sink.Of<OutputRepair>());
    }

    /// <summary>
    /// Each limit a launch ended on is the step's ending: its turns, its budget, its context, each by the status it is.
    /// </summary>
    [Theory]
    [InlineData("error_max_turns", null, AgentRunStatus.MaxTurns, "error_max_turns")]
    [InlineData("error_max_budget_usd", null, AgentRunStatus.BudgetSpent, "Claude Code ended the launch on its --max-budget-usd: error_max_budget_usd")]
    [InlineData(null, "prompt_too_long", AgentRunStatus.ContextExhausted, "done")]
    [InlineData("error_during_execution", null, AgentRunStatus.Failed, "error_during_execution")]
    public async Task ALimitALaunchEndedOn_IsTheStepsEnding(string? subtype, string? terminal, AgentRunStatus status, string error)
    {
        using var kit = new Kit();
        var turn = new JsonObject();

        if (subtype is not null)
        {
            turn["subtype"] = subtype;
        }

        if (terminal is not null)
        {
            turn["terminal"] = terminal;
        }

        kit.Script([turn]);

        var result = await kit.Client().RunAsync(kit.Run(), new Sink(), Token);

        // What the launch said of its end, as its result's errors or else its text, is what the step's error says.
        Assert.Equal((status, error), (result.Status, result.Error));
    }

    /// <summary>
    /// A hook Claude Code says it runs - an administrator's, which no setting of the launch's turns off - is told of the launch
    /// before its turn ends, and a launch that says none tells nothing.
    /// </summary>
    [Theory]
    [InlineData("hook_started")]
    [InlineData("hook_progress")]
    [InlineData("hook_response")]
    [InlineData(null)]
    public async Task AHookClaudeCodeSaysItRuns_IsToldOfTheLaunch(string? says)
    {
        using var kit = new Kit();
        kit.Script([says is null ? new JsonObject() : new JsonObject { ["hook"] = says }]);
        var told = 0;

        await kit.Client().RunAsync(kit.Run() with { RanAHook = () => told++ }, new Sink(), Token);

        Assert.Equal(says is null ? 0 : 1, told);
    }

    /// <summary>
    /// What the engine tells an agent at work is written to the same launch, a message of its own, and the result of the
    /// turn it came during is not the step's answer: the launch took the message after it, and the answer is the turn's
    /// that follows.
    /// </summary>
    [Fact]
    public async Task AMessageToTheAgentAtWork_IsGivenInTheSameLaunch_AndTheResultBeforeItIsNotTheAnswer()
    {
        using var kit = new Kit();
        kit.Script([new JsonObject { ["text"] = "before" }, new JsonObject { ["text"] = "after the update" }]);
        var run = kit.Run();
        run.Messages.Post("The plan this work follows was updated while you worked.");
        var sink = new Sink();

        var result = await kit.Client().RunAsync(run, sink, Token);

        Assert.Equal(AgentRunStatus.Completed, result.Status);
        Assert.Equal("after the update", result.FinalText);
        Assert.Equal([AgentMessageKind.FirstPrompt, AgentMessageKind.PlanUpdate], sink.Of<MessageSent>().Select(message => message.Which));
        Assert.Single(kit.Launches());
    }

    /// <summary>
    /// A handoff asked while the agent works interrupts its turn, asks it for the handoff in the same launch, and ends
    /// <see cref="AgentRunStatus.HandedOff"/> with its answer; a call it asks for in that turn is denied with the turn's
    /// own sentence.
    /// </summary>
    [Fact]
    public async Task AHandoffAsked_InterruptsTheTurn_AsksTheAgent_AndEndsHandedOffWithItsAnswer()
    {
        using var kit = new Kit();
        kit.Script(
        [
            new JsonObject { ["calls"] = new JsonArray(new JsonObject { ["tool"] = ViewFile, ["input"] = new JsonObject { ["path"] = "a.txt" } }), ["hang"] = true },
            new JsonObject { ["calls"] = new JsonArray(new JsonObject { ["tool"] = ViewFile, ["input"] = new JsonObject { ["path"] = "b.txt" } }), ["text"] = "Done: read a.txt." },
        ]);
        var run = kit.Run();
        var sink = new Sink(@event =>
        {
            if (@event is ToolCallFinished)
            {
                run.Handoff.Ask("the run is pausing", "The plan changed.");
            }
        });

        var result = await kit.Client().RunAsync(run, sink, Token);

        Assert.Equal(AgentRunStatus.HandedOff, result.Status);
        Assert.Equal("Done: read a.txt.", result.Handoff?.Answer);
        Assert.Single(sink.Of<HandoffAsked>());
        Assert.Equal(new HandoffAnswered(true, Answer: result.Handoff!.Answer), Assert.Single(sink.Of<HandoffAnswered>()));

        var question = sink.Of<MessageSent>().Single(message => message.Which == AgentMessageKind.HandoffQuestion);
        Assert.Equal($"The plan changed.\n\n{AgentHandoffSignal.Prompt}", question.Text);

        var read = Assert.Single(kit.Launches()).Read.ToList();
        Assert.Contains(read, line => line["request"]?["subtype"]?.GetValue<string>() == "interrupt" && line["request"]!["cancel_queued"]!.GetValue<bool>());

        var denial = Assert.Single(sink.Of<PermissionDenied>());
        Assert.Equal((AgentHandoffSignal.TurnRule, AgentHandoffSignal.ToolRefusal, """{"path":"b.txt"}"""), (denial.Rule, denial.Reason, denial.Subject));
    }

    /// <summary>
    /// A handoff turn that ends on an error - the conversation taking no more turns - ends the run
    /// <see cref="AgentRunStatus.HandedOff"/> at once, saying how it ended, and the agent is not asked again.
    /// </summary>
    [Fact]
    public async Task AHandoffTurnThatEndsOnAnError_HandsOffAtOnce_SayingHow()
    {
        using var kit = new Kit();
        kit.Script([new JsonObject { ["hang"] = true }, new JsonObject { ["terminal"] = "blocking_limit" }]);
        var run = kit.Run();
        var sink = new Sink(@event =>
        {
            if (@event is TurnStarted)
            {
                run.Handoff.Ask();
            }
        });

        var result = await kit.Client().RunAsync(run, sink, Token);

        Assert.Equal(AgentRunStatus.HandedOff, result.Status);
        Assert.Null(result.Handoff?.Answer);
        Assert.Equal("the handoff turn ended ContextExhausted: done", result.Handoff?.WhyNone);
        Assert.Single(sink.Of<MessageSent>(), message => message.Which == AgentMessageKind.HandoffQuestion);
        Assert.Equal(new HandoffAnswered(false, result.Handoff?.WhyNone), Assert.Single(sink.Of<HandoffAnswered>()));
    }

    /// <summary>
    /// A launch that never takes the interrupt is ended whole once its bound passes, and the run ends
    /// <see cref="AgentRunStatus.HandedOff"/> with why no agent answered: the handoff is the engine's to write.
    /// </summary>
    [Fact]
    public async Task AnInterruptNeverTaken_EndsTheLaunch_AndLeavesTheHandoffToTheEngine()
    {
        using var kit = new Kit();
        kit.Script([new JsonObject { ["hang"] = true, ["ignoreInterrupt"] = true }]);
        var run = kit.Run();
        var sink = new Sink(@event =>
        {
            if (@event is TurnStarted)
            {
                run.Handoff.Ask();
            }
        });

        var result = await kit.Client().RunAsync(run, sink, Token).WaitAsync(TestBound.Hang, Token);

        Assert.Equal(AgentRunStatus.HandedOff, result.Status);
        Assert.Null(result.Handoff?.Answer);
        Assert.Equal("the agent did not take the interrupt within 10 s", result.Handoff?.WhyNone);
        Assert.Equal(new HandoffAnswered(false, "the agent did not take the interrupt within 10 s"), Assert.Single(sink.Of<HandoffAnswered>()));
    }

    /// <summary>
    /// The interrupt's bound is for the interrupt alone: a launch that took it within the bound is waited on for the turn
    /// it cuts, however long that takes within the handoff's own bound, and the agent is asked.
    /// </summary>
    [Fact]
    public async Task AnInterruptTaken_IsWaitedOnForTheTurnItCuts_PastItsOwnBound()
    {
        using var kit = new Kit();
        kit.Script(
        [
            new JsonObject { ["hang"] = true, ["slowInterrupt"] = (int)(ClaudeCodeClient.InterruptBound.TotalMilliseconds + 2000) },
            new JsonObject { ["text"] = "Done: nothing yet." },
        ]);
        var run = kit.Run();
        var sink = new Sink(@event =>
        {
            if (@event is TurnStarted)
            {
                run.Handoff.Ask();
            }
        });

        var result = await kit.Client().RunAsync(run, sink, Token).WaitAsync(TestBound.Hang, Token);

        Assert.Equal(AgentRunStatus.HandedOff, result.Status);
        Assert.Equal("Done: nothing yet.", result.Handoff?.Answer);
    }

    /// <summary>
    /// A message written by a model the engine did not ask for ends the step <see cref="AgentRunStatus.WrongModel"/>,
    /// naming both - whether the launch says so as it starts or a later message does.
    /// </summary>
    [Theory]
    [InlineData("initModel", "its launch")]
    [InlineData("model", "its turn 1")]
    public async Task AMessageWrittenByAnotherModel_EndsTheStepWrongModel_NamingBoth(string member, string where)
    {
        using var kit = new Kit();
        kit.Script([new JsonObject { [member] = "claude-opus-5-5" }]);

        var result = await kit.Client().RunAsync(kit.Run(), new Sink(), Token);

        Assert.Equal(AgentRunStatus.WrongModel, result.Status);
        Assert.Equal(
            $"the step asked for '{Model}' and {where} was written by 'claude-opus-5-5'; a step's model is its configuration's and the engine's to choose, and neither chose this one",
            result.Error);
    }

    /// <summary>
    /// A launch that ends by itself before its turn's result fails the step saying so, at once: nothing it never reads is
    /// waited on.
    /// </summary>
    [Fact]
    public async Task ALaunchThatEndsByItself_FailsTheStep_AtOnce()
    {
        using var kit = new Kit();
        kit.Script([new JsonObject { ["exit"] = 3 }]);

        var result = await kit.Client().RunAsync(kit.Run(), new Sink(), Token).WaitAsync(TestBound.Hang, Token);

        Assert.Equal(AgentRunStatus.Failed, result.Status);
        Assert.StartsWith("Claude Code ended before its turn's result, exit 3", result.Error, StringComparison.Ordinal);
    }

    /// <summary>A launch that runs past the step's duration is ended whole, and the step ends <see cref="AgentRunStatus.TimedOut"/>.</summary>
    [Fact]
    public async Task ALaunchThatRunsPastItsDuration_EndsTimedOut()
    {
        using var kit = new Kit();
        kit.Script([new JsonObject { ["hang"] = true }]);
        var run = kit.Run() with { Limits = new AgentLimits(30, 2.5m, TimeSpan.FromSeconds(3), null) };

        var result = await kit.Client().RunAsync(run, new Sink(), Token).WaitAsync(TestBound.Hang, Token);

        // The words every client ends a step past its time in (AgentEndings.PastItsTime), as an answer past the time ends it.
        Assert.Equal(AgentRunStatus.TimedOut, result.Status);
        Assert.Equal("the step ran past its 00:00:03", result.Error);
    }

    /// <summary>
    /// A launch cut for a bound - an answer begun past the step's turns - whose process is ended at the step's time before
    /// the cut turn's result, Claude Code ignoring the interrupt, ends on the bound it was cut for, never on the time: one
    /// decision of what ends a launch cut for a bound. Red where the process's time ends it on its own words
    /// (ClaudeCodeClient's OnEnded, the bound kept over the time).
    /// </summary>
    [Fact]
    public async Task ALaunchCutForABound_WhoseProcessIsEndedAtTheStepsTimeBeforeTheResult_EndsOnTheBound()
    {
        using var kit = new Kit();
        kit.Script(
        [
            new JsonObject { ["text"] = "first" },
            new JsonObject
            {
                ["calls"] = new JsonArray(
                    new JsonObject { ["tool"] = ViewFile, ["input"] = new JsonObject { ["path"] = "a.txt" } },
                    new JsonObject { ["tool"] = ViewFile, ["input"] = new JsonObject { ["path"] = "a.txt" }, ["cutWhileAsked"] = true }),
                ["ignoreInterrupt"] = true,
            },
        ]);
        var run = kit.Run() with { Limits = new AgentLimits(2, 2.5m, TimeSpan.FromMinutes(10), null) };
        var sink = new Sink(@event =>
        {
            if (@event is TurnStarted { Turn: 1 })
            {
                run.Messages.Post("The plan changed.", "u1");
            }
        });

        // The second call's ask is the answer begun past the step's two turns: once it is read, the process ends at its time.
        var result = await kit.Client(new TimedOutAt(kit.Runner, "\"can_use_tool\"", 2)).RunAsync(run, sink, Token);

        Assert.Equal((AgentRunStatus.MaxTurns, "the step took the 2 turns it may", 2), (result.Status, result.Error, result.Turns));
    }

    /// <summary>A note posted to a Claude Code agent is kept in its stream as a note, under its id, for a crash to be judged by.</summary>
    [Fact]
    public async Task ANote_IsKeptInTheStreamUnderItsId()
    {
        using var kit = new Kit();
        kit.Script([new JsonObject { ["text"] = "first" }, new JsonObject { ["text"] = "second" }]);
        var run = kit.Run();
        var notes = new List<AgentEvent>();
        var sink = new Sink(@event =>
        {
            if (@event is TurnStarted { Turn: 1 })
            {
                run.Messages.Post("a hint", "n1", AgentMessageKind.Note);
            }
            else if (@event is MessageSent { Which: AgentMessageKind.Note } or MessageTaken)
            {
                notes.Add(@event);
            }
        });

        _ = await kit.Client().RunAsync(run, sink, Token);

        Assert.Equal([new MessageSent("a hint", AgentMessageKind.Note) { Id = "n1" }, new MessageTaken("n1")], notes);
    }

    /// <summary>
    /// An answer begun past the step's turns is held to the bound where it begins - its message_start - so no piece of it
    /// is told or counted: a call it makes is never started nor counted, its ask is denied with the bound's words and it
    /// never runs, and the launch ends on the bound at the cut turn's result. Red where the bound is asked only at the
    /// answer's first line, after its call's pieces were told (ClaudeCodeClient's OnPieceAsync), or where the cut answer's
    /// ask is decided as any other (OnControlRequestAsync's denial).
    /// </summary>
    [Fact]
    public async Task AnAnswerBegunPastTheStepsTurns_IsNeitherToldNorCounted_AndItsCallIsDeniedAndNeverRun()
    {
        using var kit = new Kit();
        kit.Script(
        [
            new JsonObject { ["text"] = "first" },
            new JsonObject
            {
                ["calls"] = new JsonArray(
                    new JsonObject { ["tool"] = ViewFile, ["input"] = new JsonObject { ["path"] = "a.txt" } },
                    new JsonObject { ["tool"] = "mcp__dssharness__create_file", ["input"] = new JsonObject { ["path"] = "w.txt", ["content"] = "written" }, ["cutWhileAsked"] = true }),
            },
        ]);
        var run = kit.Run() with { Limits = new AgentLimits(2, 2.5m, null, null) };
        var sink = new Sink(@event =>
        {
            if (@event is TurnStarted { Turn: 1 })
            {
                run.Messages.Post("The plan changed.", "u1");
            }
        });

        var result = await kit.Client().RunAsync(run, sink, Token);

        Assert.Equal((AgentRunStatus.MaxTurns, "the step took the 2 turns it may", 2, 1), (result.Status, result.Error, result.Turns, result.ToolCalls));
        Assert.Equal(ViewFile, Assert.Single(sink.Of<ToolCallStarted>()).Tool);
        Assert.False(File.Exists(Path.Combine(kit.Worktree, "w.txt")));

        // The cut answer's ask was denied with the bound's words.
        var denied = Assert.Single(kit.Launches()[0].Read, line => line["response"]?["response"]?["behavior"]?.GetValue<string>() == "deny");
        Assert.Equal("the step took the 2 turns it may", denied["response"]?["response"]?["message"]?.GetValue<string>());
    }

    /// <summary>
    /// An interrupt Claude Code refuses as it is asked to cut an answer begun past the step's turns ends the launch on that
    /// bound at once, for the turn it would have cut goes on and no result of a cut turn is to come: its process is
    /// killed, never left to end once its input closes. Red where the refused cut is waited past (ClaudeCodeClient's
    /// interrupt receipt, the bound's ending), where its launch is not killed (KillNow), or where the cut's interrupt is
    /// sent under no id the receipt is matched by (CutTheTurnAsync): the stall bound then ends the step.
    /// </summary>
    [Fact]
    public async Task AnInterruptRefusedAtTheStepsBound_EndsTheLaunchOnTheBoundAtOnce()
    {
        using var kit = new Kit();
        kit.Script(
        [
            new JsonObject { ["text"] = "first" },
            new JsonObject
            {
                ["calls"] = new JsonArray(
                    new JsonObject { ["tool"] = ViewFile, ["input"] = new JsonObject { ["path"] = "a.txt" } },
                    new JsonObject { ["tool"] = ViewFile, ["input"] = new JsonObject { ["path"] = "a.txt" }, ["cutWhileAsked"] = true }),
                ["refuseInterrupt"] = true,
            },
        ]);
        var run = kit.Run() with { Limits = new AgentLimits(2, 2.5m, null, StallHang) };
        var sink = new Sink(@event =>
        {
            if (@event is TurnStarted { Turn: 1 })
            {
                run.Messages.Post("The plan changed.", "u1");
            }
        });

        var processes = new KillSeen(kit.Runner);
        var result = await kit.Client(processes).RunAsync(run, sink, Token);

        Assert.Equal((AgentRunStatus.MaxTurns, "the step took the 2 turns it may", 2), (result.Status, result.Error, result.Turns));
        Assert.Contains(sink.Of<Notice>(), notice => notice.Text == "Claude Code refused the turn's interrupt: no interrupt is taken here");
        Assert.True(processes.Killed);
    }

    /// <summary>
    /// An answer a written message's turn follows is set aside until that turn answers: where the step's time ends the
    /// launch before then - the turn's first answer begun past it and cut, at the cut turn's result or at once where Claude
    /// Code refuses the cut, or the process ended at the step's time - the answer stands as the step's, as on the tool
    /// loop, and the message, echoed as its turn began though the answer never saw it, is reached no longer: given back,
    /// and untaken once the run's messages close. Red where the answer is never set aside (ClaudeCodeClient's
    /// OnTurnEndedAsync), where any of those ends is the bound over it, or where a standing answer leaves a message echoed
    /// after it reached (AgentAnswerAside.StandingAsync).
    /// </summary>
    /// <param name="ending">How the launch ends: at the cut turn's <c>result</c>, at a <c>refused</c> cut, or the <c>process</c> ended.</param>
    [Theory]
    [InlineData("result")]
    [InlineData("refused")]
    [InlineData("process")]
    public async Task AnAnswerAMessagesTurnFollows_StandsWhereTheStepsTimeEndsTheLaunchBeforeThatTurnAnswers(string ending)
    {
        using var kit = new Kit();
        var clock = new ManualClock();
        kit.Clock = clock;
        JsonObject second = ending switch
        {
            "refused" => new JsonObject
            {
                ["calls"] = new JsonArray(new JsonObject { ["tool"] = ViewFile, ["input"] = new JsonObject { ["path"] = "a.txt" }, ["cutWhileAsked"] = true }),
                ["refuseInterrupt"] = true,
            },
            "process" => new JsonObject { ["hang"] = true },
            _ => new JsonObject { ["text"] = "second" },
        };
        kit.Script([new JsonObject { ["text"] = "first" }, second]);
        var run = kit.Run() with { Limits = new AgentLimits(30, 2.5m, TimeSpan.FromHours(1), null) };
        var sink = new Sink(@event =>
        {
            if (@event is TurnStarted { Turn: 1 })
            {
                run.Messages.Post("Also say second.", "u1");
            }

            // The message's turn begins once the step's time has passed: its first answer begins past it - or, where the
            // process is ended at the step's time, ends with it.
            if (@event is TurnStarted { Turn: 2 } && ending != "process")
            {
                clock.Advance(TimeSpan.FromHours(2));
            }
        });

        // The process is ended at the step's time as the message's turn begins: at its echo, the step's prompt's the first.
        // Where Claude Code refuses the cut, the launch is killed at once.
        IProcessRunner? processes = ending switch
        {
            "process" => new TimedOutAt(kit.Runner, "\"isReplay\"", 2),
            "refused" => new KillSeen(kit.Runner),
            _ => null,
        };
        var result = await kit.Client(processes).RunAsync(run, sink, Token);
        Assert.Equal(ending == "refused", processes is KillSeen { Killed: true });

        Assert.True(result.Status == AgentRunStatus.Completed, $"{result.Status}: {result.Error}");
        Assert.Equal(("first", 1), (result.FinalText, result.Turns));
        Assert.Empty(result.Reached);
        run.Messages.Close();
        Assert.Equal([new AgentMessage("Also say second.", "u1")], run.Messages.Untaken);
    }

    /// <summary>
    /// A one shot's answer set aside for a message written and waiting stands where the person's interrupt then finds no turn
    /// under way: the interrupt drops the waiting message, nothing is left to come, and the launch ends on the answer set
    /// aside - never on the cut, which cut no turn. The interrupt is raised once the launch went on past the turn's end to
    /// watch the waiting message (its stall bound armed, after the answer was set aside), never by a wait on the clock.
    /// Red where the end of an interrupt that found no turn passes over the answer set aside (ClaudeCodeClient's interrupt
    /// receipt, its unturned end).
    /// </summary>
    [Fact]
    public async Task AnAnswerSetAside_StandsWhereThePersonsInterruptFindsNoTurn()
    {
        using var kit = new Kit();
        var stall = TimeSpan.FromHours(1);
        var watched = new StallWatched(stall);
        kit.Clock = watched;

        // The turn ends only once it has read the message, which it holds for a turn that never comes: the message is
        // written, and waits, as the turn's result is read.
        kit.Script([new JsonObject { ["slowUntilHeld"] = true, ["text"] = "first" }, new JsonObject { ["untaken"] = true }]);
        var run = kit.Run() with { Limits = new AgentLimits(30, 2.5m, null, StallSeconds: (int)stall.TotalSeconds), Interrupt = new AgentTurnInterrupt() };
        var sink = new Sink(@event =>
        {
            if (@event is TurnStarted { Turn: 1 })
            {
                run.Messages.Post("Also say second.", "u1");
            }

            // The turn has ended: the stall bound armed from here is the one armed as the answer is set aside.
            if (@event is TurnFinished)
            {
                watched.Watching = true;
            }
        });
        _ = watched.Armed.ContinueWith(_ => run.Interrupt!.Interrupt(), TaskScheduler.Default);

        var result = await kit.Client().RunAsync(run, sink, Token);

        Assert.True(result.Status == AgentRunStatus.Completed, $"{result.Status}: {result.Error}");
        Assert.Equal(("first", 1), (result.FinalText, result.Turns));
        Assert.Equal([(1, 0)], sink.Events.OfType<MessagesDropped>().Select(dropped => (dropped.Count, dropped.Waiting)));
        Assert.Equal([1], sink.Of<TurnStarted>().Select(started => started.Turn));
    }

    /// <summary>
    /// A handoff's asking is told on the thread that raises it, before the raising returns, so a client's loop has it before
    /// anything its launch says after; one who asks to be told once it was raised is told at once; the first asking stands and
    /// is told once; and one who let go is told nothing. Red where the telling is left to another thread
    /// (AgentHandoffSignal's OnAsked).
    /// </summary>
    [Fact]
    public void AHandoffsAsking_IsToldOnTheThreadThatRaisesIt_BeforeTheRaisingReturns()
    {
        var signal = new AgentHandoffSignal(TimeSpan.FromHours(1));
        var told = new List<(string Who, AgentHandoffAsked Asked, int Thread)>();
        var here = Environment.CurrentManagedThreadId;
        var first = new AgentHandoffAsked("the run is pausing", "the plan changed");
        using var before = signal.OnAsked(asked => told.Add(("before", asked, Environment.CurrentManagedThreadId)));
        signal.OnAsked(asked => told.Add(("let go", asked, Environment.CurrentManagedThreadId))).Dispose();

        signal.Ask(first.Why, first.Lead);
        Assert.Equal([("before", first, here)], told);

        signal.Ask("again");
        using var after = signal.OnAsked(asked => told.Add(("after", asked, Environment.CurrentManagedThreadId)));
        Assert.Equal([("before", first, here), ("after", first, here)], told);
    }

    /// <summary>
    /// A handoff asked between a bound's cut of an answer and the cut turn's result is answered there: what the bound cut
    /// ends at that result, and the handoff turn - the engine's own, never cut - has its answer told and counted, and ends
    /// the launch handed off with it, as the tool loop answers its pause before its bounds. Red where the bound's cut holds
    /// past the cut turn's result, swallowing the handoff's answer (ClaudeCodeClient's OnTurnEndedAsync).
    /// </summary>
    [Fact]
    public async Task AHandoffAskedBetweenABoundsCutAndItsResult_IsAnswered_ItsAnswerToldAndCounted()
    {
        using var kit = new Kit();
        kit.Script(
        [
            new JsonObject { ["text"] = "first" },
            new JsonObject
            {
                ["calls"] = new JsonArray(
                    new JsonObject { ["tool"] = ViewFile, ["input"] = new JsonObject { ["path"] = "a.txt" } },
                    new JsonObject { ["tool"] = ViewFile, ["input"] = new JsonObject { ["path"] = "a.txt" }, ["cutWhileAsked"] = true }),
            },
            new JsonObject { ["text"] = "Nothing done yet." },
        ]);
        var run = kit.Run() with { Limits = new AgentLimits(2, 2.5m, null, null) };
        var sink = new Sink(@event =>
        {
            if (@event is TurnStarted { Turn: 1 })
            {
                run.Messages.Post("The plan changed.", "u1");
            }

            // The handoff is asked as the bound cuts the answer, before the interrupt that cuts it is written, and reaches
            // the launch's loop as it is asked: the cut turn's result comes after it, whatever the machine does.
            if (@event is Notice { Text: var said } && said.StartsWith("the turn was cut where it stands", StringComparison.Ordinal))
            {
                run.Handoff.Ask();
            }
        });

        var result = await kit.Client().RunAsync(run, sink, Token);

        Assert.True(result.Status == AgentRunStatus.HandedOff, $"{result.Status}: {result.Error}");
        Assert.Equal(("Nothing done yet.", 3), (result.Handoff?.Answer, result.Turns));
        Assert.Equal("Nothing done yet.", sink.Of<AssistantMessage>().Last().Text);
    }

    /// <summary>
    /// The call an answer held to the schema arrives by is no call: it is neither counted nor told, and the answer is the
    /// result's.
    /// </summary>
    [Fact]
    public async Task TheCallAnAnswerArrivesBy_IsNoCall()
    {
        using var kit = new Kit();
        kit.Script([new JsonObject()]);
        var sink = new Sink();

        var result = await kit.Client().RunAsync(kit.Run(new AgentOutput("o", Schema)), sink, Token);

        Assert.Equal(AgentRunStatus.Completed, result.Status);
        Assert.Equal(0, result.ToolCalls);
        Assert.Empty(sink.Of<ToolCallStarted>());
        Assert.Empty(sink.Of<ToolCallFinished>());
        Assert.Empty(sink.Of<ToolCallInputDelta>());
        Assert.All(sink.Of<AssistantMessage>(), message => Assert.Empty(message.Calls));
    }

    /// <summary>
    /// A result of a call of Claude Code's own - a side-task's own web fetch - longer than a page is kept whole in a file
    /// beside the stream, and its event carries its first page as every call's long answer is given: a header that says how
    /// many pages it holds, how read_result gives the next and where the whole is, then the answer's first lines as they
    /// are, nothing of it cut between a head and a tail.
    /// </summary>
    [Fact]
    public async Task AResultLongerThanAPage_IsKeptWholeBesideTheStream_ItsEventCarryingPageOne()
    {
        using var kit = new Kit();
        var lines = Enumerable.Range(1, 20_000).Select(at => $"line {at.ToString("D6", System.Globalization.CultureInfo.InvariantCulture)} of the page").ToList();
        var whole = string.Join('\n', lines);
        kit.Script([new JsonObject { ["calls"] = new JsonArray(new JsonObject { ["tool"] = "WebFetch", ["input"] = new JsonObject { ["url"] = "https://example.com/page", ["prompt"] = "read it" }, ["result"] = whole }) }]);
        var sink = new Sink();

        var result = await kit.Client().RunAsync(kit.Run() with { Ground = kit.Ground() with { SideTask = true } }, sink, Token);

        Assert.Equal(AgentRunStatus.Completed, result.Status);

        var finished = Assert.Single(sink.Of<ToolCallFinished>());
        var file = AgentCallRecords.ResultFile(kit.StepDirectory, finished.Id);
        Assert.Equal(file, finished.ResultFile);
        Assert.Equal(whole, File.ReadAllText(file));

        var shown = finished.Result.Split('\n');
        Assert.StartsWith("page 1 of ", shown[0], StringComparison.Ordinal);
        Assert.EndsWith($" · 20000 results · ask read_result with id: '{finished.Id}', page: 2 for the next · the whole is '{file}'", shown[0], StringComparison.Ordinal);
        Assert.True(finished.Result.Length <= DssHarness.Core.Pages.PageRoom.ModelAnswer, $"page 1 is {finished.Result.Length} characters");

        var given = shown.Skip(1).ToList();
        Assert.NotEmpty(given);
        Assert.Equal(lines.Take(given.Count), given);
        Assert.DoesNotContain(lines[^1], given);
    }

    /// <summary>
    /// A launch that signs in with a key is given its entry's key; a key Claude Code reports invalid is passed over, said
    /// as a move to the next key, and the next key is given a new launch with the step's prompt.
    /// </summary>
    [Fact]
    public async Task AKeyReportedInvalid_IsPassedOver_AndTheNextKeyIsGivenANewLaunch()
    {
        using var kit = new Kit();
        kit.Script(new JsonObject
        {
            ["byKey"] = new JsonObject
            {
                ["sk-one"] = new JsonArray(new JsonObject { ["error"] = "authentication_failed" }),
                ["sk-two"] = new JsonArray(new JsonObject { ["text"] = "served" }),
            },
        });
        var sink = new Sink();
        var credential = new AgentCredential(AgentAuth.ApiKey, [new AgentKey("KEY_ONE", "sk-one"), new AgentKey("KEY_TWO", "sk-two")], "https://api.example");

        var result = await kit.Client().RunAsync(kit.Run(credential: credential), sink, Token);

        Assert.Equal(AgentRunStatus.Completed, result.Status);
        Assert.Equal("served", result.FinalText);
        Assert.Equal(["KEY_ONE"], result.KeysRefused);

        var launches = kit.Launches();
        Assert.Equal(2, launches.Count);
        Assert.Equal(["sk-one", "sk-two"], launches.Select(launch => launch.Environment["ANTHROPIC_API_KEY"]));
        Assert.NotEqual(Value(launches[0].Arguments, "--session-id"), Value(launches[1].Arguments, "--session-id"));
        Assert.Equal("do the work", launches[1].Read[1]["message"]?["content"]?.GetValue<string>());

        var moved = Assert.Single(sink.Of<FallbackStarted>());
        Assert.Equal(("KEY_ONE", "KEY_TWO"), (moved.FromKey, moved.ToKey));
        Assert.Equal(Model, moved.ToModel);

        // What each launch reported it cost is the part of the key it signed in with, and the run's the two together.
        Assert.Equal([("KEY_ONE", (decimal?)0.01m), ("KEY_TWO", 0.01m)], result.Usage!.PerModel.Select(part => (part.Key, part.Cost?.Reported)));
        Assert.Equal(0.02m, result.Usage.Cost!.Reported);
    }

    /// <summary>
    /// A chat's run is one launch: a key Claude Code reports invalid ends it, the key named refused, and no second launch
    /// of the run's begins - one would answer the chat's first message again on the channel the first had read lines
    /// from. The walk moves the chat on, and the chat goes on from the conversation so far.
    /// </summary>
    [Fact]
    public async Task AKeyReportedInvalidInAChat_EndsItsOneLaunch_NoSecondBegun()
    {
        using var kit = new Kit();
        kit.Script(new JsonObject
        {
            ["byKey"] = new JsonObject
            {
                ["sk-one"] = new JsonArray(new JsonObject { ["error"] = "authentication_failed" }),
                ["sk-two"] = new JsonArray(new JsonObject { ["text"] = "served" }),
            },
        });
        var sink = new Sink();
        var credential = new AgentCredential(AgentAuth.ApiKey, [new AgentKey("KEY_ONE", "sk-one"), new AgentKey("KEY_TWO", "sk-two")], "https://api.example");

        var result = await kit.Client().RunAsync(kit.Run(credential: credential) with { Chat = true }, sink, Token);

        Assert.Equal((AgentRunStatus.Failed, 0), (result.Status, result.MessagesAnswered));
        Assert.Equal(["KEY_ONE"], result.KeysRefused);
        Assert.Equal(["sk-one"], kit.Launches().Select(launch => launch.Environment["ANTHROPIC_API_KEY"]));
        Assert.Empty(sink.Of<FallbackStarted>());
    }

    /// <summary>Where every key is refused, the step fails naming them all, each passed over.</summary>
    [Fact]
    public async Task EveryKeyRefused_FailsTheStep_NamingEach()
    {
        using var kit = new Kit();
        kit.Script([new JsonObject { ["error"] = "authentication_failed" }]);
        var credential = new AgentCredential(AgentAuth.ApiKey, [new AgentKey("KEY_ONE", "sk-one"), new AgentKey("KEY_TWO", "sk-two")]);

        var sink = new Sink();

        var result = await kit.Client().RunAsync(kit.Run(credential: credential), sink, Token);

        Assert.Equal(AgentRunStatus.Failed, result.Status);
        Assert.Equal("Claude Code reported the key KEY_TWO invalid: Invalid API key · Fix external API key", result.Error);
        Assert.Equal(["KEY_ONE", "KEY_TWO"], result.KeysRefused);
        Assert.Equal(2, kit.Launches().Count);

        // One move, from the first key to the last: nothing is left to move to after it.
        var moved = Assert.Single(sink.Of<FallbackStarted>());
        Assert.Equal(("KEY_ONE", "KEY_TWO"), (moved.FromKey, moved.ToKey));
    }

    /// <summary>
    /// A key refused once the step has done work is passed over all the same, and no new launch is given the next one:
    /// the work goes on from what the engine stored, by its fallback.
    /// </summary>
    [Fact]
    public async Task AKeyRefusedAfterTheStepWorked_IsLeftToTheEnginesFallback()
    {
        using var kit = new Kit();
        kit.Script(new JsonObject
        {
            ["byKey"] = new JsonObject
            {
                ["sk-one"] = new JsonArray(
                    new JsonObject { ["text"] = "worked" },
                    new JsonObject { ["error"] = "authentication_failed" }),
            },
        });
        var credential = new AgentCredential(AgentAuth.ApiKey, [new AgentKey("KEY_ONE", "sk-one"), new AgentKey("KEY_TWO", "sk-two")]);
        var run = kit.Run(credential: credential);
        run.Messages.Post("go on");

        var result = await kit.Client().RunAsync(run, new Sink(), Token);

        Assert.Equal(AgentRunStatus.Failed, result.Status);
        Assert.Equal(["KEY_ONE"], result.KeysRefused);
        Assert.Single(kit.Launches());
    }

    /// <summary>
    /// A session file a launch left all the same, told to keep none, is removed - its own, by the session id the client
    /// chose, and nothing else - and said.
    /// </summary>
    [Fact]
    public async Task ASessionFileTheLaunchLeft_IsRemoved_AndNothingElse()
    {
        using var kit = new Kit();
        var config = kit.Temp.Combine("claude-config");
        var other = Path.Combine(config, "projects", "proj", "someone-else.jsonl");
        Directory.CreateDirectory(Path.GetDirectoryName(other)!);
        File.WriteAllText(other, "{}\n");
        kit.Script([new JsonObject { ["sessionFile"] = "proj" }]);
        var sink = new Sink();

        var result = await kit.Client().RunAsync(kit.Run(credential: new AgentCredential(AgentAuth.Login, [], ConfigDirectory: config)), sink, Token);

        var removed = Assert.Single(result.SessionFilesRemoved);
        Assert.Equal($"{result.Session}.jsonl", Path.GetFileName(removed));
        Assert.False(File.Exists(removed));
        Assert.True(File.Exists(other));
        Assert.Contains(sink.Of<Notice>(), notice => notice.Text.Contains(removed, StringComparison.Ordinal));
    }

    /// <summary>A launch whose program does not start never began: <see cref="AgentNotStartedBecause.ProgramMissing"/>.</summary>
    [Fact]
    public async Task ALaunchWhoseProgramDoesNotStart_NeverBegan()
    {
        using var kit = new Kit();
        kit.Script(new JsonArray());

        var missing = kit.Temp.Combine("no-claude.exe");

        var result = await kit.Client().RunAsync(kit.Run() with { Program = missing }, new Sink(), Token);

        Assert.Equal((AgentRunStatus.NotStarted, AgentNotStartedBecause.ProgramMissing), (result.Status, result.NotStartedBecause));
        Assert.Equal($"client 'claude-code' was not started: Executable '{missing}' does not exist.", result.Error);
        Assert.Equal(0, result.Turns);
    }

    /// <summary>
    /// The user's settings in the launch's Claude Code directory are read before any launch, and one that would give the
    /// launch a credential - an identity name in its <c>env</c>, in any case, or a key helper - refuses the run by the
    /// file and the setting, never started and nothing launched.
    /// </summary>
    [Theory]
    [InlineData("""{"env":{"ANTHROPIC_API_KEY":"sk-user"}}""", "ANTHROPIC_API_KEY in its env")]
    [InlineData("""{"env":{"ANTHROPIC_AUTH_TOKEN":"t"}}""", "ANTHROPIC_AUTH_TOKEN in its env")]
    [InlineData("""{"env":{"CLAUDE_CODE_OAUTH_TOKEN":"t"}}""", "CLAUDE_CODE_OAUTH_TOKEN in its env")]
    [InlineData("""{"env":{"ANTHROPIC_BASE_URL":"https://elsewhere.example"}}""", "ANTHROPIC_BASE_URL in its env")]
    [InlineData("""{"env":{"anthropic_api_key":"sk-user"}}""", "anthropic_api_key in its env")]
    [InlineData("""{"apiKeyHelper":"/usr/local/bin/key"}""", "apiKeyHelper")]
    public async Task TheUsersSettings_ThatWouldGiveTheLaunchACredential_RefuseTheRun_BeforeAnyLaunch(string settings, string said)
    {
        using var kit = new Kit();
        kit.Script([new JsonObject()]);
        var file = Path.Combine(kit.ClaudeDirectory, ClaudeUserSettings.FileName);
        File.WriteAllText(file, settings);

        var result = await kit.Client().RunAsync(kit.Run(), new Sink(), Token);

        // The program is there and would start: what is wrong is the configuration it would read.
        Assert.Equal((AgentRunStatus.NotStarted, AgentNotStartedBecause.ConfigurationWrong), (result.Status, result.NotStartedBecause));
        Assert.Equal(
            $"client 'claude-code' was not started: '{file}', the user's Claude Code settings this launch reads, sets {said}, and this client signs in with the machine's login; a credential is read from the slot alone. Take it out of that file, or give the client a directory of its own in the slot: CLAUDE_CONFIG_DIR, or the name agentClients.claude-code.configDir gives",
            result.Error);
        Assert.Empty(kit.Runner.Requests);
    }

    /// <summary>
    /// User settings that do not read, or hold no JSON object, refuse the run: what they would give a launch cannot be
    /// known.
    /// </summary>
    [Theory]
    [InlineData("""{"env": {""", "does not read as JSON (")]
    [InlineData("[]", "holds no JSON object;")]
    [InlineData("1", "holds no JSON object;")]
    [InlineData("null", "holds no JSON object;")]
    public async Task TheUsersSettings_ThatDoNotRead_RefuseTheRun(string settings, string said)
    {
        using var kit = new Kit();
        kit.Script([new JsonObject()]);
        var file = Path.Combine(kit.ClaudeDirectory, ClaudeUserSettings.FileName);
        File.WriteAllText(file, settings);

        var result = await kit.Client().RunAsync(kit.Run(), new Sink(), Token);

        Assert.Equal((AgentRunStatus.NotStarted, AgentNotStartedBecause.ConfigurationWrong), (result.Status, result.NotStartedBecause));
        Assert.StartsWith($"client 'claude-code' was not started: '{file}', the user's Claude Code settings this launch reads, {said}", result.Error, StringComparison.Ordinal);
        Assert.Empty(kit.Runner.Requests);
    }

    /// <summary>
    /// What reached the agent beside its prompt is known: the launch's start names the user's settings file it read and
    /// its SHA-256, and says the user's hooks are off - every launch's own settings turn them off - and a launch with no
    /// user's settings names none.
    /// </summary>
    [Fact]
    public async Task TheLaunchesStart_NamesTheUsersSettingsAndTheirDigest_AndSaysTheHooksAreOff()
    {
        using var kit = new Kit();
        kit.Script([new JsonObject(), new JsonObject()]);
        var file = Path.Combine(kit.ClaudeDirectory, ClaudeUserSettings.FileName);
        const string Settings = """{"env":{"EDITOR_THEME":"dark"},"hooks":{"PreToolUse":[{"matcher":"*","hooks":[{"type":"command","command":"echo hooked"}]}]}}""";
        File.WriteAllText(file, Settings);
        var sink = new Sink();

        var result = await kit.Client().RunAsync(kit.Run(), sink, Token);

        Assert.Equal(AgentRunStatus.Completed, result.Status);
        var started = Assert.Single(sink.Of<SessionStarted>());
        Assert.Equal(
            (file, Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(file))), "off"),
            (started.SettingsFile, started.SettingsDigest, started.Hooks));

        var own = JsonNode.Parse(File.ReadAllText(Path.Combine(kit.StepDirectory, ClaudeLaunch.SettingsFileName)))!;
        Assert.True(own["disableAllHooks"]!.GetValue<bool>());

        File.Delete(file);
        var none = new Sink();
        await kit.Client().RunAsync(kit.Run(), none, Token);

        var bare = Assert.Single(none.Of<SessionStarted>());
        Assert.Equal((null, null, "off"), (bare.SettingsFile, bare.SettingsDigest, bare.Hooks));
    }

    /// <summary>The settings read are the launch's Claude Code directory's: its credential's, where it names one, over the tool's own.</summary>
    [Fact]
    public async Task TheSettingsRead_AreTheCredentialsDirectorysWhereItNamesOne()
    {
        using var kit = new Kit();
        kit.Script([new JsonObject()]);
        var named = Directory.CreateDirectory(kit.Temp.Combine("login-b")).FullName;
        File.WriteAllText(Path.Combine(kit.ClaudeDirectory, ClaudeUserSettings.FileName), """{"apiKeyHelper":"/bin/key"}""");
        File.WriteAllText(Path.Combine(named, ClaudeUserSettings.FileName), "{}");

        var clean = await kit.Client().RunAsync(kit.Run(credential: new AgentCredential(AgentAuth.Login, [], ConfigDirectory: named)), new Sink(), Token);

        Assert.Equal(AgentRunStatus.Completed, clean.Status);

        File.WriteAllText(Path.Combine(named, ClaudeUserSettings.FileName), """{"env":{"ANTHROPIC_API_KEY":"sk"}}""");
        File.WriteAllText(Path.Combine(kit.ClaudeDirectory, ClaudeUserSettings.FileName), "{}");

        var refused = await kit.Client().RunAsync(kit.Run(credential: new AgentCredential(AgentAuth.Login, [], ConfigDirectory: named)), new Sink(), Token);

        Assert.Equal(AgentRunStatus.NotStarted, refused.Status);
        Assert.Contains($"'{Path.Combine(named, ClaudeUserSettings.FileName)}'", refused.Error, StringComparison.Ordinal);
    }

    /// <summary>
    /// A launch that never answers the host's <c>initialize</c> request is waited on - no time of the client's own ends it -
    /// until the step's own time does: it is ended whole there, one that would not end by itself included, and the step
    /// ends <see cref="AgentRunStatus.TimedOut"/>.
    /// </summary>
    [Fact]
    public async Task ALaunchThatNeverAnswersInitialize_IsEndedByTheStepsOwnTime()
    {
        using var kit = new Kit();
        kit.Script([new JsonObject { ["noInitialize"] = true, ["ignoreEof"] = true }]);
        var run = kit.Run() with { Limits = new AgentLimits(30, 2.5m, TimeSpan.FromSeconds(3), null) };

        var result = await kit.Client().RunAsync(run, new Sink(), Token).WaitAsync(TestBound.Hang, Token);

        Assert.Equal(AgentRunStatus.TimedOut, result.Status);
        Assert.Equal("the step ran past its 00:00:03", result.Error);
    }

    /// <summary>
    /// A launch silent for two minutes before it answers the host's <c>initialize</c> request - a first start filling
    /// Claude Code's own caches, a slow disk - is not ended: it is waited on, and once it has been silent past
    /// <see cref="DssHarness.Core.Waiting.Waits.SaidEvery"/> the step is told it still waits, as every wait of the harness
    /// tells, and the launch goes on to its end once it answers. The client's own clock moves only as the test moves it.
    /// Red with a bound of the client's own on the initialize answer (the 30 s that was): two minutes pass it, and the
    /// launch is ended never started before anything is told.
    /// </summary>
    [Fact]
    public async Task ALaunchSilentForTwoMinutes_IsToldNotEnded()
    {
        using var kit = new Kit();
        var answer = kit.Temp.Combine("answer-initialize");
        kit.Script([new JsonObject { ["initializeOnceFile"] = answer, ["text"] = "late but done" }]);
        var clock = new TimerClock();
        kit.Clock = clock;
        var told = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var sink = new Sink(@event =>
        {
            if (@event is Notice)
            {
                told.TrySetResult();
            }
        });

        var running = kit.Client().RunAsync(kit.Run(), sink, Token);

        // The wait on the initialize answer stands on the client's clock; two minutes of silence pass it by, and four more
        // reach the first time a wait is told.
        await clock.WaitingAsync().WaitAsync(Token);
        clock.Advance(TimeSpan.FromMinutes(2));
        clock.Advance(TimeSpan.FromMinutes(4));
        await Task.WhenAny(told.Task, running).WaitAsync(Token);

        Assert.True(told.Task.IsCompleted, "the launch was ended before it was told to wait");
        Assert.False(running.IsCompleted, "the launch was ended while it was silent");

        File.WriteAllText(answer, "go");
        var result = await running;

        Assert.True(result.Status == AgentRunStatus.Completed, $"{result.Status}: {result.Error}");
        Assert.Equal("late but done", result.FinalText);
        Assert.Equal("has waited 6m00s for claude to answer the host's initialize request", Assert.Single(sink.Of<Notice>()).Text);
    }

    /// <summary>A launch that refuses the host's <c>initialize</c> request never started, saying what it answered.</summary>
    [Fact]
    public async Task ALaunchThatRefusesInitialize_NeverStarted()
    {
        using var kit = new Kit();
        kit.Script([new JsonObject { ["initializeError"] = true }]);

        var result = await kit.Client().RunAsync(kit.Run(), new Sink(), Token);

        Assert.Equal(AgentRunStatus.NotStarted, result.Status);
        Assert.Equal(
            "client 'claude-code' was not started: claude refused the host's initialize request (no host is taken here): this tool runs Claude Code only as its host",
            result.Error);
    }

    /// <summary>
    /// A launch whose init offers a tool the launch was not given ends never started, naming the tool: one this tool never
    /// gives an agent as that, any other as one the launch was not given - Claude Code's own shell and file tools among
    /// them, and the answer's own tool where the step names no output.
    /// </summary>
    [Theory]
    [InlineData("Agent", "which this tool never gives an agent")]
    [InlineData("AskUserQuestion", "which this tool never gives an agent")]
    [InlineData("Bash", "which this launch was not given")]
    [InlineData("Read", "which this launch was not given")]
    [InlineData("WebSearch", "which this launch was not given")]
    [InlineData("StructuredOutput", "which this launch was not given")]
    public async Task AnInitOfferingAToolTheLaunchWasNotGiven_EndsItNeverStarted(string tool, string why)
    {
        using var kit = new Kit();
        kit.Script([new JsonObject { ["initTools"] = new JsonArray(ViewFile, tool) }]);

        var result = await kit.Client().RunAsync(kit.Run(), new Sink(), Token);

        Assert.Equal((AgentRunStatus.NotStarted, AgentNotStartedBecause.ProgramMissing), (result.Status, result.NotStartedBecause));
        Assert.Equal($"client 'claude-code' was not started: claude fake offered the tool '{tool}', {why}", result.Error);
    }

    /// <summary>
    /// The credential the init names is held to the launch's way of signing in, by what each gives there; another ends
    /// the launch never started, naming both.
    /// </summary>
    [Theory]
    [InlineData(AgentAuth.Login, "ANTHROPIC_API_KEY", "the machine's login, which Claude Code names 'none' or '/login managed key'")]
    [InlineData(AgentAuth.Login, "apiKeyHelper", "the machine's login, which Claude Code names 'none' or '/login managed key'")]
    [InlineData(AgentAuth.ApiKey, "none", "a key of its provider's apiKeyNames, which Claude Code names 'ANTHROPIC_API_KEY'")]
    [InlineData(AgentAuth.OAuthToken, "ANTHROPIC_API_KEY", "the token of auth: oauthToken, which Claude Code names 'none'")]
    [InlineData(AgentAuth.AuthToken, "/login managed key", "the token of auth: authToken, which Claude Code names 'none'")]
    public async Task AnInitWhoseCredentialIsNotTheLaunchs_EndsItNeverStarted_NamingBoth(string auth, string source, string given)
    {
        using var kit = new Kit();
        kit.Script([new JsonObject { ["apiKeySource"] = source }]);
        var credential = auth == AgentAuth.Login ? null : new AgentCredential(auth, [new AgentKey("GIVEN", "v-1")]);

        var result = await kit.Client().RunAsync(kit.Run(credential: credential), new Sink(), Token);

        Assert.Equal(AgentRunStatus.NotStarted, result.Status);
        Assert.Equal($"client 'claude-code' was not started: claude fake signed in by '{source}', and this launch signs in with {given}", result.Error);
    }

    /// <summary>Each way of signing in takes the credential Claude Code names for it.</summary>
    [Theory]
    [InlineData(AgentAuth.Login, "none")]
    [InlineData(AgentAuth.Login, "/login managed key")]
    [InlineData(AgentAuth.ApiKey, "ANTHROPIC_API_KEY")]
    [InlineData(AgentAuth.OAuthToken, "none")]
    public async Task AnInitWhoseCredentialIsTheLaunchs_Runs(string auth, string source)
    {
        using var kit = new Kit();
        kit.Script([new JsonObject { ["apiKeySource"] = source }]);
        var credential = auth == AgentAuth.Login ? null : new AgentCredential(auth, [new AgentKey("GIVEN", "v-1")]);

        var result = await kit.Client().RunAsync(kit.Run(credential: credential), new Sink(), Token);

        Assert.Equal(AgentRunStatus.Completed, result.Status);
    }

    /// <summary>
    /// A call the engine was never asked about that ran - whether it succeeded or failed - fails the step by the tool's
    /// name, its result told, and the launch is ended at once, one that would not end by itself included: a side-task's
    /// own web fetch, the one tool of Claude Code's own a launch is given.
    /// </summary>
    [Theory]
    [InlineData("unasked")]
    [InlineData("unaskedFailed")]
    [InlineData("unaskedFailedMarked")]
    [InlineData("unaskedFailedBare")]
    public async Task ACallRunUnasked_FailsTheStepByName_AndEndsTheLaunchAtOnce(string how)
    {
        using var kit = new Kit();
        kit.Script([new JsonObject { ["calls"] = new JsonArray(new JsonObject { ["tool"] = "WebFetch", ["input"] = new JsonObject { ["url"] = "https://example.com/page", ["prompt"] = "read it" }, [how] = true }), ["ignoreEof"] = true }]);
        var sink = new Sink();

        var result = await kit.Client().RunAsync(kit.Run() with { Ground = kit.Ground() with { SideTask = true } }, sink, Token);

        Assert.Equal(AgentRunStatus.Failed, result.Status);
        Assert.Equal("Claude Code ran 'WebFetch' without asking the engine (claude fake)", result.Error);
        Assert.Equal(how == "unaskedFailedMarked" ? "<tool_use_error>ran unasked</tool_use_error>" : "ran unasked", Assert.Single(sink.Of<ToolCallFinished>()).Result);
    }

    /// <summary>
    /// A call the handoff's interrupt cut while it was asked about - its ask withdrawn, its result Claude Code's own, stamped
    /// as not run - is no call run, though the engine refused it: the agent is asked for its handoff, and its answer is the
    /// run's.
    /// </summary>
    [Fact]
    public async Task ACallTheInterruptCutWhileItWasAsked_IsNoCallRun_AndTheHandoffIsAsked()
    {
        using var kit = new Kit();
        var outside = kit.Temp.Combine("elsewhere", "x.txt");
        kit.Script(
        [
            new JsonObject { ["calls"] = new JsonArray(new JsonObject { ["tool"] = "Write", ["input"] = new JsonObject { ["file_path"] = outside, ["content"] = "x" }, ["cutWhileAsked"] = true }) },
            new JsonObject { ["text"] = "Nothing done yet." },
        ]);
        var run = kit.Run();
        var sink = new Sink(@event =>
        {
            if (@event is ToolCallStarted)
            {
                run.Handoff.Ask();
            }
        });

        var result = await kit.Client().RunAsync(run, sink, Token);

        Assert.True(result.Status == AgentRunStatus.HandedOff, $"{result.Status}: {result.Error}");
        Assert.Equal("Nothing done yet.", result.Handoff?.Answer);
    }

    /// <summary>A call that failed on its input before anything was asked never ran: it is no call run unasked.</summary>
    [Fact]
    public async Task ACallThatFailedOnItsInput_BeforeAnythingWasAsked_IsNoCallRunUnasked()
    {
        using var kit = new Kit();
        kit.Script([new JsonObject { ["calls"] = new JsonArray(new JsonObject { ["tool"] = ViewFile, ["input"] = new JsonObject { ["file_path"] = "a.txt" }, ["invalidInput"] = true }) }]);

        var result = await kit.Client().RunAsync(kit.Run(), new Sink(), Token);

        Assert.Equal(AgentRunStatus.Completed, result.Status);
    }

    /// <summary>
    /// A request the engine answers no kind of - a hook's callback, which no launch of its asks for - is answered
    /// <c>error</c>, kept with the control messages, and the launch goes on to its end.
    /// </summary>
    [Fact]
    public async Task ARequestTheEngineAnswersNoKindOf_IsAnsweredAnError_AndTheLaunchGoesOn()
    {
        using var kit = new Kit();
        kit.Script(
        [
            new JsonObject
            {
                ["controlRequest"] = new JsonObject { ["subtype"] = "hook_callback", ["callback_id"] = "hook_0" },
                ["text"] = "done anyway",
            },
        ]);

        var result = await kit.Client().RunAsync(kit.Run(), new Sink(), Token);

        Assert.Equal((AgentRunStatus.Completed, "done anyway"), (result.Status, result.FinalText));

        var answers = Assert.Single(kit.Launches()).Read
            .Where(line => line["type"]?.GetValue<string>() == "control_response")
            .Select(line => line["response"]!)
            .Where(answer => answer["response"]?["mcp_response"] is null)
            .ToList();
        var answer = Assert.Single(answers);
        Assert.Equal(("error", "this host answers no 'hook_callback' request"), (answer["subtype"]!.GetValue<string>(), answer["error"]!.GetValue<string>()));
        Assert.Equal(1, File.ReadAllLines(Path.Combine(kit.StepDirectory, ClaudeLaunch.ControlFileName)).Count(line => line.Contains("\"subtype\":\"error\"", StringComparison.Ordinal)));
    }

    /// <summary>
    /// A call of the engine's tool server is asked of the engine first, then run by the tool runtime - the page fetched by
    /// the harness's own fetch, asked of the policy and recorded - its answer the server's reply and the call's result, the
    /// call told as the harness's; the web's requests are the result's.
    /// </summary>
    [Fact]
    public async Task ACallOfTheServer_IsAskedFirst_ThenRunByTheRuntime_AndToldAsTheHarnesss()
    {
        using var kit = new Kit();
        var endpoint = new WebEndpoint(_ => WebEndpoint.Page("the page's text", "text/plain"));
        kit.Endpoint = endpoint;
        kit.Script([new JsonObject { ["calls"] = new JsonArray(new JsonObject { ["tool"] = Served, ["input"] = new JsonObject { ["url"] = "https://example.test/page" } }) }]);
        var sink = new Sink();

        var result = await kit.Client().RunAsync(kit.Run(), sink, Token);

        Assert.Equal(AgentRunStatus.Completed, result.Status);
        Assert.Equal((1, 0, 1), (result.ToolCalls, result.Denials, result.WebRequests));
        Assert.Contains(Served, Assert.Single(sink.Of<SessionStarted>()).Tools);
        Assert.Equal(AgentToolRunner.Harness, Assert.Single(sink.Of<ToolCallStarted>()).Runner);

        var finished = Assert.Single(sink.Of<ToolCallFinished>());
        Assert.Equal((true, (bool?)true), (finished.Ok, finished.Ran));
        Assert.Contains("the page's text", finished.Result, StringComparison.Ordinal);
        Assert.Contains("<web-page", finished.Result, StringComparison.Ordinal);
        Assert.Equal("https://example.test/page", Assert.Single(endpoint.Asked).Address.ToString());

        var read = Assert.Single(kit.Launches()).Read.ToList();
        var asked = read.FindIndex(line => line["response"]?["response"]?["behavior"]?.GetValue<string>() == "allow");
        var served = read.FindIndex(line => line["response"]?["response"]?["mcp_response"]?["result"]?["content"] is not null);
        Assert.InRange(asked, 0, served - 1);
        Assert.False(read[served]["response"]!["response"]!["mcp_response"]!["result"]!["isError"]!.GetValue<bool>());

        var web = File.ReadAllLines(Path.Combine(kit.StepDirectory, AgentCallRecords.WebFileName)).Select(line => JsonNode.Parse(line)!).ToList();
        Assert.Equal(["decided", "answered"], web.Select(line => line["line"]!.GetValue<string>()));
        Assert.All(web, line => Assert.Equal(DssHarness.Core.Agents.Runtime.AgentTools.WebFetch, line["tool"]!.GetValue<string>()));
    }

    /// <summary>
    /// A call of the server's whose address the policy refuses is refused by its tool as it runs, nothing sent: the model
    /// reads the rule, and the denial is the step's - recorded, and counted in its result.
    /// </summary>
    [Fact]
    public async Task ACallOfTheServerWhoseAddressIsRefused_IsTheToolsDenial_CountedInTheResult()
    {
        using var kit = new Kit();
        var endpoint = new WebEndpoint(_ => WebEndpoint.Page("the page's text", "text/plain"));
        kit.Endpoint = endpoint;
        kit.Script([new JsonObject { ["calls"] = new JsonArray(new JsonObject { ["tool"] = Served, ["input"] = new JsonObject { ["url"] = "https://example.test/page" } }) }]);
        var sink = new Sink();

        var result = await kit.Client().RunAsync(kit.Run() with { Ground = kit.Ground() with { Restrictions = [new AgentRestriction("Web(example.test)", AgentPolicySource.Config)] } }, sink, Token);

        Assert.Equal(AgentRunStatus.Completed, result.Status);
        Assert.Equal((1, 1), (result.Denials, result.WebRequests));
        Assert.Empty(endpoint.Asked);

        // Claude Code gives the refusal back as any tool's error, which it says ran; the runtime that refused it says it
        // never did, and the stream holds the runtime's word.
        var finished = Assert.Single(sink.Of<ToolCallFinished>());
        Assert.Equal((false, (bool?)false), (finished.Ok, finished.Ran));
        Assert.Contains("Web(example.test)", finished.Result, StringComparison.Ordinal);

        var denied = Assert.Single(sink.Of<PermissionDenied>());
        Assert.Equal((DssHarness.Core.Agents.Runtime.AgentTools.WebFetch, "https://example.test/page"), (denied.Tool, denied.Subject));
        Assert.Single(File.ReadAllLines(Path.Combine(kit.StepDirectory, AgentCallRecords.DenialsFileName)));
    }

    /// <summary>
    /// A call of the server's the engine was not asked about and did not allow - sent with no ask, naming a call never
    /// made, naming an allowed call of another tool, or naming none - runs nothing: it is answered as refused, saying why,
    /// and the step fails, the launch ended at once.
    /// </summary>
    [Theory]
    [InlineData("calledUnasked")]
    [InlineData("otherCallId")]
    [InlineData("otherToolsCallId")]
    [InlineData("noCallId")]
    public async Task ACallOfTheServerTheEngineDidNotAllow_RunsNothing_AndFailsTheStep(string how)
    {
        using var kit = new Kit();
        var endpoint = new WebEndpoint(_ => WebEndpoint.Page("the page's text", "text/plain"));
        kit.Endpoint = endpoint;
        kit.Script([new JsonObject
        {
            ["calls"] = new JsonArray(
                new JsonObject { ["tool"] = ViewFile, ["input"] = new JsonObject { ["path"] = "a.txt" } },
                new JsonObject { ["tool"] = Served, ["input"] = new JsonObject { ["url"] = "https://example.test/page" }, [how] = true }),
            ["ignoreEof"] = true,
        }]);

        // A launch is waited on to end by itself for as long as it takes, and this one never ends by itself: one that came
        // back in a minute was ended at once.
        var result = await kit.Client().RunAsync(kit.Run(), new Sink(), Token).WaitAsync(TestBound.Hang, Token);

        Assert.Equal(AgentRunStatus.Failed, result.Status);
        Assert.Equal($"Claude Code called '{Served}' of the engine's tool server without asking the engine (claude fake)", result.Error);
        Assert.Empty(endpoint.Asked);
        Assert.Equal("this call was made without asking the engine, so it does not run", Refused(kit));
    }

    /// <summary>
    /// A call of the server's the engine refused - here every call of a handoff turn - sent to the server all the same runs
    /// nothing, and fails the step saying the engine refused it.
    /// </summary>
    [Fact]
    public async Task ACallOfTheServerTheEngineRefused_SentAllTheSame_RunsNothing_AndFailsTheStep()
    {
        using var kit = new Kit();
        var endpoint = new WebEndpoint(_ => WebEndpoint.Page("the page's text", "text/plain"));
        kit.Endpoint = endpoint;
        kit.Script(
        [
            new JsonObject { ["hang"] = true },
            new JsonObject { ["calls"] = new JsonArray(new JsonObject { ["tool"] = Served, ["input"] = new JsonObject { ["url"] = "https://example.test/page" }, ["calledThoughDenied"] = true }) },
        ]);
        var run = kit.Run();
        var sink = new Sink(@event =>
        {
            if (@event is TurnStarted)
            {
                run.Handoff.Ask();
            }
        });

        var result = await kit.Client().RunAsync(run, sink, Token);

        Assert.Equal(AgentRunStatus.Failed, result.Status);
        Assert.Equal($"Claude Code called '{Served}' of the engine's tool server though the engine refused it (claude fake)", result.Error);
        Assert.Empty(endpoint.Asked);
        Assert.Equal("this call was made though the engine refused it, so it does not run", Refused(kit));
    }

    /// <summary>A call of the server's sent twice runs once: the second is refused, and fails the step.</summary>
    [Fact]
    public async Task ACallOfTheServerSentTwice_RunsOnce_AndFailsTheStep()
    {
        using var kit = new Kit();
        var hanging = new HangingEndpoint();
        kit.Endpoint = hanging;
        kit.Script([new JsonObject { ["calls"] = new JsonArray(new JsonObject { ["tool"] = Served, ["input"] = new JsonObject { ["url"] = "https://example.test/page" }, ["calledTwice"] = true }), ["ignoreEof"] = true }]);

        var result = await kit.Client().RunAsync(kit.Run(), new Sink(), Token).WaitAsync(TestBound.Hang, Token);

        Assert.Equal(AgentRunStatus.Failed, result.Status);
        Assert.Equal($"Claude Code called '{Served}' of the engine's tool server a second time, though the engine allowed it once (claude fake)", result.Error);
        Assert.Equal("this call was made a second time, though the engine allowed it once, so it does not run", Refused(kit));
    }

    /// <summary>A message naming a server the launch was not given is answered as an error, and nothing of it runs.</summary>
    [Fact]
    public async Task AMessageOfAServerTheLaunchWasNotGiven_IsAnsweredAsAnError()
    {
        using var kit = new Kit();
        var endpoint = new WebEndpoint(_ => WebEndpoint.Page("the page's text", "text/plain"));
        kit.Endpoint = endpoint;
        kit.Script([new JsonObject { ["calls"] = new JsonArray(new JsonObject { ["tool"] = Served, ["input"] = new JsonObject { ["url"] = "https://example.test/page" }, ["otherServer"] = true }) }]);
        var sink = new Sink();

        var result = await kit.Client().RunAsync(kit.Run(), sink, Token);

        Assert.Equal(AgentRunStatus.Completed, result.Status);
        Assert.Empty(endpoint.Asked);
        Assert.Equal("this host serves no MCP server 'other' to this launch", Assert.Single(sink.Of<ToolCallFinished>()).Result);
    }

    /// <summary>The refusal a call of the server's was answered with - kept with the control messages, the launch ended at once whether it read the answer or not.</summary>
    private static string Refused(Kit kit)
    {
        // Every answer of the server's carries its isError member, a call that ran among them: the refusal is the one
        // that says it is an error.
        return Assert.Single(Control(kit), line => line["response"]?["response"]?["mcp_response"]?["result"]?["isError"]?.GetValue<bool>() is true)["response"]!["response"]!["mcp_response"]!["result"]!["content"]![0]!["text"]!.GetValue<string>();
    }

    /// <summary>A call of the server's its client cancels is cancelled where it runs, answered as cancelled, and the step goes on.</summary>
    [Fact]
    public async Task ACallOfTheServerItsClientCancels_IsCancelledWhereItRuns()
    {
        using var kit = new Kit();
        var hanging = new HangingEndpoint();
        kit.Endpoint = hanging;
        kit.Script([new JsonObject { ["calls"] = new JsonArray(new JsonObject { ["tool"] = Served, ["input"] = new JsonObject { ["url"] = "https://example.test/page" }, ["cancelCall"] = true }) }]);
        var sink = new Sink();

        var result = await kit.Client().RunAsync(kit.Run(), sink, Token);

        Assert.Equal(AgentRunStatus.Completed, result.Status);
        var finished = Assert.Single(sink.Of<ToolCallFinished>());
        Assert.False(finished.Ok);
        Assert.Equal("MCP error -32800: the call of 'web_fetch' was cancelled", finished.Result);

        // The cancellation's own request is answered at once, as every message of the server's is.
        var control = Control(kit);
        var cancelling = Assert.Single(control, line => line["request"]?["message"]?["method"]?.GetValue<string>() == "notifications/cancelled")["request_id"]!.GetValue<string>();
        Assert.Equal("""{"jsonrpc":"2.0","result":{}}""", Assert.Single(control, line => line["response"]?["request_id"]?.GetValue<string>() == cancelling)["response"]!["response"]!["mcp_response"]!.ToJsonString());
    }

    /// <summary>
    /// A call of the server's still running when the launch is stopped ends before the step does: what it asked of the web
    /// and its records are the run's, never left running past it.
    /// </summary>
    [Fact]
    public async Task ACallOfTheServerRunningWhenTheLaunchStops_EndsBeforeTheStepDoes()
    {
        using var kit = new Kit();
        var slow = new SlowToEndEndpoint();
        kit.Endpoint = slow;
        kit.Script([new JsonObject { ["calls"] = new JsonArray(new JsonObject { ["tool"] = Served, ["input"] = new JsonObject { ["url"] = "https://example.test/page" } }), ["ignoreEof"] = true }]);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        _ = slow.Asked.Task.ContinueWith(_ => stop.CancelAsync(), TaskScheduler.Default);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => kit.Client().RunAsync(kit.Run(), new Sink(), stop.Token).WaitAsync(TestBound.Hang, Token));

        Assert.True(slow.Ended.Task.IsCompleted, "the step ended while its call of the server still ran");
    }

    /// <summary>What a call of the server's left as its stop ended it, in these rows: a copy it made and could not take away.</summary>
    private const string CallLeft = "'page.part-1', the temporary copy made for 'page', could not be removed: it is held";

    /// <summary>
    /// A call of the server's the launch's hard stop ends, having left something on its way out, is said by the stop the
    /// client raises - the reply that said it read by nothing, for the loop that reads replies has ended - never dropped
    /// with the reply - and by it alone, the run's stream saying nothing of it beside the stop. Red where the client raises
    /// its stop as it came (ClaudeCodeClient.RunAsync's hard stop), where the runtime keeps nothing of a stopped call
    /// (AgentToolRuntime.ServeAsync), and where the stream says it too, the hard stop read as a fault of the loop.
    /// </summary>
    [Fact]
    public async Task ACallOfTheServerTheHardStopEndsHavingLeftSomething_IsSaidByTheClientsStop()
    {
        using var kit = new Kit();
        var leaving = new LeavingEndpoint(CallLeft);
        kit.Endpoint = leaving;
        kit.Script([new JsonObject { ["calls"] = new JsonArray(new JsonObject { ["tool"] = Served, ["input"] = new JsonObject { ["url"] = "https://example.test/page" } }), ["ignoreEof"] = true }]);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        _ = leaving.Asked.Task.ContinueWith(_ => stop.CancelAsync(), TaskScheduler.Default);
        var sink = new Sink();

        var raised = await Assert.ThrowsAsync<StoppedLeavingException>(() => kit.Client().RunAsync(kit.Run(), sink, stop.Token).WaitAsync(TestBound.Hang, Token));

        Assert.Equal((CallLeft, $"Interrupted before completion. Then, met beside it: {CallLeft}."), (raised.Left, KnownCauses.Meaning(raised).Message));
        Assert.DoesNotContain(sink.Of<Notice>(), notice => notice.Text.Contains(CallLeft, StringComparison.Ordinal));
    }

    /// <summary>
    /// A call of the server's its client cancels, the launch going on, whose stop left something is said in the run's
    /// stream - the reply that says it is one Claude Code ignores - once. The client cancels it only once the call asked
    /// the web (LeavingEndpoint.AskedFile, the fake's cancelOnceFile), so the stop meets the call where it leaves something,
    /// never before its first hop. Red where the client says nothing of a cancelled call's leftover
    /// (ClaudeCodeClient.OnServedAsync).
    /// </summary>
    [Fact]
    public async Task ACallOfTheServerItsClientCancelsHavingLeftSomething_IsSaidInTheStream()
    {
        using var kit = new Kit();
        var asked = kit.Temp.Combine("asked");
        kit.Endpoint = new LeavingEndpoint(CallLeft) { AskedFile = asked };
        kit.Script([new JsonObject { ["calls"] = new JsonArray(new JsonObject { ["tool"] = Served, ["input"] = new JsonObject { ["url"] = "https://example.test/page" }, ["cancelCall"] = true, ["cancelOnceFile"] = asked }) }]);
        var sink = new Sink();

        var result = await kit.Client().RunAsync(kit.Run(), sink, Token);

        Assert.Equal(AgentRunStatus.Completed, result.Status);
        var said = Assert.Single(sink.Of<Notice>(), notice => notice.Text.StartsWith("the call of ", StringComparison.Ordinal));
        Assert.Equal(($"the call of 'web_fetch' Claude Code cancelled was stopped, and {CallLeft}", true), (said.Text, said.SaysLeft));
    }

    /// <summary>What the launch says of the calls of the server's its own end stopped, in these rows, where they left <see cref="CallLeft"/>.</summary>
    private const string LeftByTheEnd = $"the launch's end stopped the calls of the engine's tool server still running, and {CallLeft}";

    /// <summary>
    /// A call of the server's still running when the launch ends by its own outcome - a one shot's turn its interrupt cut, a
    /// chat the person left - whose stop left something is said once with how the launch ended: after the error its ending
    /// says, and where it says none, the run completed, in the run's stream. Red where the client takes what the calls left
    /// only at its hard stop (ClaudeCodeClient's launch, its outcome returned before the calls' leftover is taken).
    /// </summary>
    /// <param name="chat">Whether the run is a chat the person leaves, which completes; else a one shot its interrupt cuts.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACallOfTheServerTheLaunchsOwnEndStopsHavingLeftSomething_IsSaidOnceWithHowTheLaunchEnded(bool chat)
    {
        using var kit = new Kit();
        var leaving = new LeavingEndpoint(CallLeft);
        kit.Endpoint = leaving;
        kit.Script([new JsonObject { ["calls"] = new JsonArray(new JsonObject { ["tool"] = Served, ["input"] = new JsonObject { ["url"] = "https://example.test/page" } }) }]);
        var run = kit.Run() with { Chat = chat, Interrupt = chat ? null : new AgentTurnInterrupt() };
        var sink = new Sink();

        // The launch ends once the call has reached its address, never before: a chat as the person leaves it, a one shot
        // as its interrupt cuts its turn - the call still running either way, stopped by the launch's own end.
        _ = leaving.Asked.Task.ContinueWith(
            _ =>
            {
                if (chat)
                {
                    run.Messages.Complete();
                }
                else
                {
                    run.Interrupt!.Interrupt();
                }
            },
            TaskScheduler.Default);

        var result = await kit.Client().RunAsync(run, sink, Token);

        var notices = sink.Of<Notice>().Where(notice => notice.Text.StartsWith("the launch's end ", StringComparison.Ordinal)).Select(notice => (notice.Text, notice.SaysLeft)).ToList();

        if (chat)
        {
            Assert.Equal((AgentRunStatus.Completed, (string?)null, (string?)null), (result.Status, result.Error, result.StopLeft));
            Assert.Equal([(LeftByTheEnd, true)], notices);
        }
        else
        {
            Assert.Equal((AgentRunStatus.Cancelled, $"{ClaudeCodeClient.TurnCut}. Then, met beside it: {LeftByTheEnd}.", LeftByTheEnd), (result.Status, result.Error, result.StopLeft));
            Assert.Empty(notices);
        }
    }

    /// <summary>
    /// A call of the server's still running when a fault of the launch's loop ends it, whose stop left something, is said
    /// once in the run's stream beside the fault, which goes on as it came. Red where the client takes what the calls left
    /// only at its hard stop (ClaudeCodeClient's launch, the fault raised through before the calls' leftover is taken).
    /// </summary>
    [Fact]
    public async Task ACallOfTheServerAFaultOfTheLaunchStopsHavingLeftSomething_IsSaidBesideTheFault()
    {
        using var kit = new Kit();
        var leaving = new LeavingEndpoint(CallLeft);
        kit.Endpoint = leaving;
        kit.Script([new JsonObject { ["calls"] = new JsonArray(new JsonObject { ["tool"] = Served, ["input"] = new JsonObject { ["url"] = "https://example.test/page" } }) }]);
        var run = kit.Run() with { Interrupt = new AgentTurnInterrupt() };
        var fault = new InvalidOperationException("the listener broke");

        // The cut turn's end is the first a listener is told of: it faults there, the call still running.
        var sink = new Sink(@event =>
        {
            if (@event is TurnFinished)
            {
                throw fault;
            }
        });
        _ = leaving.Asked.Task.ContinueWith(_ => run.Interrupt!.Interrupt(), TaskScheduler.Default);

        var raised = await Assert.ThrowsAsync<InvalidOperationException>(() => kit.Client().RunAsync(run, sink, Token));

        Assert.Same(fault, raised);
        Assert.Equal(
            [(LeftByTheEnd, true)],
            sink.Of<Notice>().Where(notice => notice.Text.StartsWith("the launch's end ", StringComparison.Ordinal)).Select(notice => (notice.Text, notice.SaysLeft)));
    }

    /// <summary>
    /// A run stopped as the notice that says what the calls its end stopped left waits for room in its record - a chat the
    /// person left, which says no error - raises a stop that carries what they left on, said where every stop's leftover is,
    /// never a bare stop that drops it with the notice it could not write. Red where the client raises the stop as it came
    /// (ClaudeCodeClient's SaidWithAsync).
    /// </summary>
    [Fact]
    public async Task ARunStoppedAsTheNoticeOfWhatItsEndLeftWaits_RaisesAStopCarryingIt()
    {
        using var kit = new Kit();
        var leaving = new LeavingEndpoint(CallLeft);
        kit.Endpoint = leaving;
        kit.Script([new JsonObject { ["calls"] = new JsonArray(new JsonObject { ["tool"] = Served, ["input"] = new JsonObject { ["url"] = "https://example.test/page" } }) }]);
        var run = kit.Run() with { Chat = true };
        using var full = new CancellationTokenSource();
        full.Cancel();

        // The record has no room left by the time the notice comes: writing it ends in the stop that waited for room.
        var sink = new Sink(@event =>
        {
            if (@event is Notice { Text: LeftByTheEnd })
            {
                throw new OperationCanceledException(full.Token);
            }
        });
        _ = leaving.Asked.Task.ContinueWith(_ => run.Messages.Complete(), TaskScheduler.Default);

        var raised = await Assert.ThrowsAsync<StoppedLeavingException>(() => kit.Client().RunAsync(run, sink, Token));

        Assert.Equal((LeftByTheEnd, full.Token), (raised.Said, raised.CancellationToken));
    }

    /// <summary>An address that answers nothing until its asker gives up, its stop leaving <paramref name="left"/> on its way out.</summary>
    private sealed class LeavingEndpoint(string left) : HttpMessageHandler
    {
        public TaskCompletionSource Asked { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>A file made once it is asked, for a launch's fake to read the call as reaching it; none where none is made.</summary>
        public string? AskedFile { get; init; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Asked.TrySetResult();

            if (AskedFile is { } file)
            {
                await File.WriteAllTextAsync(file, string.Empty, TestContext.Current.CancellationToken);
            }

            try
            {
                await Task.Delay(Timeout.Infinite, cancellationToken);
            }
            catch (OperationCanceledException stopped)
            {
                throw new StoppedLeavingException(left, cancellationToken, stopped);
            }

            throw new InvalidOperationException("an address that answers nothing answered");
        }
    }

    /// <summary>
    /// A call of the server's and one the engine refuses itself are denials of the one step: each a line of the one
    /// denials file the launch's records keep, the server's runtime writing to them rather than beside them.
    /// </summary>
    [Fact]
    public async Task ACallOfTheServerRefused_AndOneTheEngineRefused_AreLinesOfTheOneDenialsFile()
    {
        using var kit = new Kit();
        var endpoint = new WebEndpoint(_ => WebEndpoint.Page("the page's text", "text/plain"));
        kit.Endpoint = endpoint;
        kit.Script([new JsonObject
        {
            ["calls"] = new JsonArray(
                new JsonObject { ["tool"] = "Write", ["input"] = new JsonObject { ["file_path"] = kit.Temp.Combine("elsewhere", "x.txt"), ["content"] = "x" } },
                new JsonObject { ["tool"] = Served, ["input"] = new JsonObject { ["url"] = "https://example.test/page" } }),
        }]);

        var result = await kit.Client().RunAsync(kit.Run() with { Ground = kit.Ground() with { Restrictions = [new AgentRestriction("Web(example.test)", AgentPolicySource.Config)] } }, new Sink(), Token);

        Assert.Equal(AgentRunStatus.Completed, result.Status);
        Assert.Equal(2, result.Denials);
        Assert.Equal(
            ["Write", DssHarness.Core.Agents.Runtime.AgentTools.WebFetch],
            File.ReadAllLines(Path.Combine(kit.StepDirectory, AgentCallRecords.DenialsFileName)).Select(line => JsonNode.Parse(line)!["tool"]!.GetValue<string>()));
        Assert.Empty(endpoint.Asked);
    }

    /// <summary>
    /// A call of the server's the runtime fails on by a fault of the engine's own - no tool's failure, which is an answer -
    /// is answered as an error, and fails the step by it, as it fails on every client.
    /// </summary>
    [Fact]
    public async Task ACallOfTheServerTheEngineFaultsOn_FailsTheStep()
    {
        using var kit = new Kit();
        kit.Endpoint = new WebEndpoint(_ => throw new InvalidOperationException("the endpoint broke"));
        kit.Script([new JsonObject { ["calls"] = new JsonArray(new JsonObject { ["tool"] = Served, ["input"] = new JsonObject { ["url"] = "https://example.test/page" } }) }]);

        var result = await kit.Client().RunAsync(kit.Run(), new Sink(), Token);

        Assert.Equal(AgentRunStatus.Failed, result.Status);
        Assert.StartsWith($"the engine's tool server failed on '{Served}': ", result.Error, StringComparison.Ordinal);
        Assert.Contains("the endpoint broke", result.Error, StringComparison.Ordinal);
        Assert.Contains(
            Control(kit),
            line => line["response"]?["subtype"]?.GetValue<string>() == "error" && line["response"]!["error"]!.GetValue<string>().StartsWith("the engine's tool server failed on", StringComparison.Ordinal));
    }

    /// <summary>
    /// A served write whose graph sync meets a place the walk could not see past stands, its call answered as an error, and
    /// the place is raised past the launch - as on every client, the place named - never a failed run the step goes on past,
    /// what the launch did told before the raise goes on. Red where the client raises saying nothing of it
    /// (ClaudeCodeClient.RunAsync).
    /// </summary>
    [Fact]
    public async Task AServedWriteWhoseGraphSyncMeetsAnUntoldPlace_RaisesThePlace_TheWriteStanding()
    {
        using var kit = new Kit();
        var untold = new UntoldPathException(Path.Combine(kit.Worktree, "w.txt"), kit.Worktree, "is a directory this process may not look in");
        kit.Script([new JsonObject { ["calls"] = new JsonArray(new JsonObject { ["tool"] = "mcp__dssharness__create_file", ["input"] = new JsonObject { ["path"] = "w.txt", ["content"] = "written" } }) }]);

        AgentRunResult? told = null;
        using var behind = await AgentToolRuntimeTests.MetAsync(untold);

        var raised = await Assert.ThrowsAsync<UntoldPathException>(() => kit.Client().RunAsync(kit.Run() with { Graph = new AgentGraphSupport(null, Behind: behind), Raised = ended => told = ended }, new Sink(), Token));

        Assert.Same(untold, raised);
        Assert.Equal((AgentRunStatus.Failed, 1), (told!.Status, told.FilesWritten));
        Assert.Equal(["w.txt"], told.Written.Select(Path.GetFileName));
        Assert.Equal("written", File.ReadAllText(Path.Combine(kit.Worktree, "w.txt")));
        Assert.Equal(
            $"the engine's tool server failed on 'mcp__dssharness__create_file': {untold.Message.TrimEnd('.')}",
            Assert.Single(Control(kit), line => line["response"]?["subtype"]?.GetValue<string>() == "error")["response"]!["error"]!.GetValue<string>());
    }

    /// <summary>
    /// A served download the disk has no room for ends the run in the code of a file's failure, naming the directory, as on
    /// every client - never a failed run whose code says nothing of the machine.
    /// </summary>
    [Fact]
    public async Task AServedDownloadTheDiskHasNoRoomFor_IsRaisedInAFilesFailuresCode()
    {
        using var kit = new Kit();
        await kit.Harness.RunGitAsync(kit.Temp.Path, ["init", "-q"], Token);
        await File.WriteAllTextAsync(Path.Combine(kit.Temp.Path, ".gitignore"), "/.downloads/*\n", Token);
        kit.FileSystem = new AgentToolRuntimeTests.FullDownloads(kit.Harness.FileSystem);
        kit.Script([new JsonObject { ["calls"] = new JsonArray(new JsonObject { ["tool"] = "mcp__dssharness__web_download", ["input"] = new JsonObject { ["url"] = "https://example.test/a.zip" } }) }]);

        var raised = await Assert.ThrowsAsync<HarnessException>(() => kit.Client().RunAsync(kit.Run(), new Sink(), Token));

        Assert.Equal(
            (HarnessExit.FileFailed, $"'https://example.test/a.zip' was not downloaded, for the disk has no room for it in '{Path.Combine(kit.Temp.Path, ".downloads", "r1-20261225-123005")}': {AgentToolRuntimeTests.FullDownloads.Said}"),
            (raised.ExitCode, raised.Message));
    }

    /// <summary>
    /// A served call whose whole answer the runtime kept, for it is too large for its event, is told by that file: the
    /// result the model was given is the runtime's cut, and the file holds the whole.
    /// </summary>
    [Fact]
    public async Task ACallOfTheServerTooLargeForItsEvent_IsToldByTheFileTheRuntimeKept()
    {
        using var kit = new Kit();
        var page = string.Concat(Enumerable.Repeat("a line of the page's text\n", 2_000));
        kit.Endpoint = new WebEndpoint(_ => WebEndpoint.Page(page, "text/plain"));
        kit.Script([new JsonObject { ["calls"] = new JsonArray(new JsonObject { ["tool"] = Served, ["input"] = new JsonObject { ["url"] = "https://example.test/page" } }) }]);
        var sink = new Sink();

        var result = await kit.Client().RunAsync(kit.Run(), sink, Token);

        Assert.Equal(AgentRunStatus.Completed, result.Status);
        var finished = Assert.Single(sink.Of<ToolCallFinished>());
        var file = Assert.IsType<string>(finished.ResultFile);
        Assert.Contains(page.TrimEnd('\n'), File.ReadAllText(file), StringComparison.Ordinal);
        Assert.True(finished.Result.Length < page.Length);
        Assert.Contains(file, finished.Result, StringComparison.Ordinal);
    }

    /// <summary>
    /// A launch's init is held to the engine's tool server: one that does not show it connected, that took no tool of it,
    /// or that connects another server never started, naming what it showed.
    /// </summary>
    [Theory]
    [InlineData("""{ "mcpStatus": "failed" }""", "did not connect the engine's tool server (it says 'failed'), which serves this launch read_result, web_download, web_fetch, given to Claude Code through it alone")]
    [InlineData("""{ "initMcpServers": [] }""", "did not connect the engine's tool server (its init names none), which serves this launch read_result, web_download, web_fetch, given to Claude Code through it alone")]
    [InlineData("""{ "initTools": [] }""", "did not take 'mcp__dssharness__read_result' from the engine's tool server, which serves it this launch")]
    [InlineData("""{ "initMcpServers": [{ "name": "dssharness", "status": "connected" }, { "name": "other", "status": "connected" }] }""", "connected the MCP server 'other', which this launch was not given: --strict-mcp-config names none but the engine's own")]
    public async Task AnInitNotHoldingTheEnginesToolServer_EndsItNeverStarted(string turn, string why)
    {
        using var kit = new Kit();
        kit.Script([JsonNode.Parse(turn)!.AsObject()]);

        var result = await kit.Client().RunAsync(kit.Run() with { Ground = kit.Ground() with { Capabilities = [AgentCapability.Web] } }, new Sink(), Token);

        Assert.Equal((AgentRunStatus.NotStarted, AgentNotStartedBecause.ProgramMissing), (result.Status, result.NotStartedBecause));
        Assert.Equal($"client 'claude-code' was not started: claude fake {why}", result.Error);
    }

    /// <summary>
    /// A step given no capability takes the engine's tool server for read_result alone - every step reads its own
    /// conversation's records by their ids, a compaction's or a continuation's among them: no tool of Claude Code's own, the
    /// server named by <c>--mcp-config</c>, and a call of any other tool refused naming read_result as the one it was given.
    /// Red where read_result is offered by its capability, and the launch takes no server.
    /// </summary>
    [Fact]
    public async Task AStepGivenNoCapability_TakesTheEnginesServer_ForReadResultAlone()
    {
        using var kit = new Kit();
        kit.Script([new JsonObject { ["calls"] = new JsonArray(new JsonObject { ["tool"] = "Bash", ["input"] = new JsonObject { ["command"] = "echo hi" } }) }]);
        var step = kit.Step() with { Ground = kit.Ground() with { Capabilities = [] } };
        var sink = new Sink();

        var result = await kit.StepRunner().RunAsync(step, sink, Token);

        Assert.Equal(AgentRunStatus.Completed, result.Status);
        var launch = Assert.Single(kit.Launches());
        Assert.Equal(string.Empty, Value(launch.Arguments, "--tools"));
        Assert.Contains("--mcp-config", launch.Arguments);

        var denied = Assert.Single(sink.Of<PermissionDenied>());
        Assert.Equal(
            ("Bash", ClaudeToolDecider.ToolsRule, "'Bash' is no tool this agent was given; it was given: mcp__dssharness__read_result"),
            (denied.Tool, denied.Rule, denied.Reason));
    }

    /// <summary>
    /// A client given no tool runtime is refused as it is made - every launch is given read_result at the least, from the
    /// engine's tool server: nothing would serve its file tools, its read_result or its web, and no tool of Claude Code's
    /// own stands in for them, so no client without one is ever there to be asked for a launch.
    /// </summary>
    [Fact]
    public void AClientWithNoToolRuntime_IsRefusedAsItIsMade()
    {
        using var kit = new Kit();

        Assert.Equal(
            "tools",
            Assert.Throws<ArgumentNullException>(() => new ClaudeCodeClient(kit.Runner, kit.Harness.FileSystem, kit.Harness.Platform, kit.Harness.ChildSessions, kit.Clock, null!, () => kit.Own)).ParamName);
        Assert.Empty(kit.Launches());
    }

    /// <summary>A call that ran though the engine refused it fails the step by the tool's name.</summary>
    [Fact]
    public async Task ACallRunThoughTheEngineRefusedIt_FailsTheStep()
    {
        using var kit = new Kit();
        var outside = kit.Temp.Combine("elsewhere", "x.txt");
        kit.Script([new JsonObject { ["calls"] = new JsonArray(new JsonObject { ["tool"] = "Write", ["input"] = new JsonObject { ["file_path"] = outside, ["content"] = "x" }, ["ranThoughDenied"] = true }), ["ignoreEof"] = true }]);

        var result = await kit.Client().RunAsync(kit.Run(), new Sink(), Token);

        Assert.Equal(AgentRunStatus.Failed, result.Status);
        Assert.Equal("Claude Code ran 'Write' though the engine refused it (claude fake)", result.Error);
    }

    /// <summary>
    /// A call Claude Code refused by itself, unasked, that the engine allows was refused by a launch that does not ask its
    /// host - as one started without <c>--permission-prompt-tool stdio</c> - and ends the launch never started, nothing
    /// of it having run; one the engine refuses too is its own deny rules' second layer, a denial like any other.
    /// </summary>
    [Fact]
    public async Task ACallClaudeCodeRefusedByItself_ThatTheEngineAllows_EndsTheLaunch_AndOneItRefusesIsADenial()
    {
        using var kit = new Kit();
        kit.Script([new JsonObject { ["calls"] = new JsonArray(new JsonObject { ["tool"] = ViewFile, ["input"] = new JsonObject { ["path"] = "a.txt" }, ["refusedByClaude"] = true }) }]);

        var result = await kit.Client().RunAsync(kit.Run(), new Sink(), Token);

        Assert.Equal((AgentRunStatus.NotStarted, AgentNotStartedBecause.ProgramMissing), (result.Status, result.NotStartedBecause));
        Assert.Equal(
            $"client 'claude-code' was not started: Claude Code refused '{ViewFile}' without asking the engine, which allows it (claude fake): Claude requested permissions to use this tool, but you haven't granted it yet; this tool runs Claude Code only as its host",
            result.Error);

        var outside = kit.Temp.Combine("elsewhere", "x.txt");
        kit.Script([new JsonObject { ["calls"] = new JsonArray(new JsonObject { ["tool"] = "Write", ["input"] = new JsonObject { ["file_path"] = outside, ["content"] = "x" }, ["refusedByClaude"] = true }) }]);
        var sink = new Sink();

        var layered = await kit.Client().RunAsync(kit.Run(), sink, Token);

        Assert.Equal(AgentRunStatus.Completed, layered.Status);
        Assert.Equal(1, layered.Denials);
        Assert.Equal(AgentPermissionSource.ClaudeCode, Assert.Single(sink.Of<PermissionDenied>()).Source);

        // Each refusal of Claude Code's own is a line of the step's denials, as every denial is: one from each launch.
        Assert.Equal(
            ["ClaudeCode", "ClaudeCode"],
            File.ReadAllLines(Path.Combine(kit.StepDirectory, AgentCallRecords.DenialsFileName)).Select(line => JsonNode.Parse(line)!["source"]!.GetValue<string>()));
    }

    /// <summary>
    /// A call Claude Code's own deny rules refused - a file tool's, told by its result alone, or by a
    /// permission_denied line and its result both - is one refusal of Claude Code's: counted once, recorded once, and the
    /// step goes on where the engine refuses the call too.
    /// </summary>
    [Theory]
    [InlineData("deniedByRule")]
    [InlineData("deniedByRuleTold")]
    public async Task ACallClaudeCodesOwnDenyRulesRefused_IsOneDenialOfItsOwn_HoweverItIsTold(string how)
    {
        using var kit = new Kit();
        var outside = kit.Temp.Combine("elsewhere", "x.txt");
        kit.Script([new JsonObject { ["calls"] = new JsonArray(new JsonObject { ["tool"] = "Write", ["input"] = new JsonObject { ["file_path"] = outside, ["content"] = "x" }, [how] = true }) }]);
        var sink = new Sink();

        var result = await kit.Client().RunAsync(kit.Run(), sink, Token);

        Assert.Equal(AgentRunStatus.Completed, result.Status);
        Assert.Equal(1, result.Denials);
        Assert.Equal(AgentPermissionSource.ClaudeCode, Assert.Single(sink.Of<PermissionDenied>()).Source);
        Assert.False(Assert.Single(sink.Of<ToolCallFinished>()).Ok);
        Assert.Equal("ClaudeCode", JsonNode.Parse(Assert.Single(File.ReadAllLines(Path.Combine(kit.StepDirectory, AgentCallRecords.DenialsFileName))))!["source"]!.GetValue<string>());
    }

    /// <summary>
    /// A call Claude Code's own deny rules refused, told by its result alone, where the engine allows it was refused by a
    /// launch that did not ask its host, as one its permission_denied line tells: the launch ends.
    /// </summary>
    [Fact]
    public async Task ACallClaudeCodesOwnDenyRulesRefused_ThatTheEngineAllows_EndsTheLaunch()
    {
        using var kit = new Kit();
        kit.Script([new JsonObject { ["calls"] = new JsonArray(new JsonObject { ["tool"] = ViewFile, ["input"] = new JsonObject { ["path"] = "a.txt" }, ["deniedByRule"] = true }) }]);

        var result = await kit.Client().RunAsync(kit.Run(), new Sink(), Token);

        Assert.Equal((AgentRunStatus.NotStarted, AgentNotStartedBecause.ProgramMissing), (result.Status, result.NotStartedBecause));
        Assert.Equal(
            $"client 'claude-code' was not started: Claude Code refused '{ViewFile}' without asking the engine, which allows it (claude fake): {ClaudeLine.DeniedByRuleResult}; this tool runs Claude Code only as its host",
            result.Error);
    }

    /// <summary>
    /// A launch tells its sink the conversation began once, as something it did first stands - a call that ran, or a turn
    /// that ended - the moment it can no longer end never started; one that ends never started, though its session began,
    /// tells none.
    /// </summary>
    [Theory]
    [InlineData("aCallRan")]
    [InlineData("aTurnEnded")]
    [InlineData("neverStarted")]
    public async Task ALaunch_TellsTheConversationBegan_AsSomethingItDidFirstStands(string how)
    {
        using var kit = new Kit();
        var read = new JsonObject { ["tool"] = ViewFile, ["input"] = new JsonObject { ["path"] = "a.txt" } };
        kit.Script(how switch
        {
            "aCallRan" => [new JsonObject { ["calls"] = new JsonArray(read) }],
            "aTurnEnded" => [new JsonObject { ["answer"] = "done" }],
            _ => [new JsonObject { ["calls"] = new JsonArray(new JsonObject { ["tool"] = ViewFile, ["input"] = new JsonObject { ["path"] = "a.txt" }, ["refusedByClaude"] = true }) }],
        });
        var sink = new Sink();

        var result = await kit.Client().RunAsync(kit.Run(), sink, Token);

        Assert.Single(sink.Of<SessionStarted>());

        if (how == "neverStarted")
        {
            Assert.Equal((AgentRunStatus.NotStarted, 0), (result.Status, sink.BegunAt.Count));
            return;
        }

        Assert.Equal(AgentRunStatus.Completed, result.Status);
        var at = Assert.Single(sink.BegunAt);
        string[] before = how == "aCallRan"
            ? ["MessageSent", "SessionStarted", "TurnStarted", "ToolCallStarted", "ToolCallInputDelta", "AssistantMessage", "ToolCallFinished"]
            : ["MessageSent", "SessionStarted", "TurnStarted", "AssistantMessage"];
        string[] after = how == "aCallRan" ? ["AssistantMessage", "TurnFinished", "UsageReported"] : ["TurnFinished", "UsageReported"];

        Assert.Equal(before, sink.Events.Take(at).Select(one => one.GetType().Name));
        Assert.Equal(after, sink.Events.Skip(at).Select(one => one.GetType().Name));
    }

    /// <summary>
    /// A launch found not to be the engine's child once something it did stands - a call that ran, a turn that ended -
    /// fails the step rather than never starting it: what it did is there.
    /// </summary>
    [Theory]
    [InlineData("aCallRan")]
    [InlineData("aTurnEnded")]
    public async Task ALaunchFoundNotTheEnginesChild_OnceSomethingItDidStands_FailsTheStep(string after)
    {
        using var kit = new Kit();
        var refused = new JsonObject { ["tool"] = ViewFile, ["input"] = new JsonObject { ["path"] = "a.txt" }, ["refusedByClaude"] = true };
        kit.Script(after == "aCallRan"
            ? [new JsonObject { ["calls"] = new JsonArray(new JsonObject { ["tool"] = ViewFile, ["input"] = new JsonObject { ["path"] = "a.txt" } }, refused) }]
            : [new JsonObject { ["answer"] = Envelopes.Of(new JsonObject { ["answers"] = "a" }) }, new JsonObject { ["calls"] = new JsonArray(refused) }]);

        var result = await kit.Client().RunAsync(kit.Run(new AgentOutput("o", Schema)), new Sink(), Token);

        Assert.Equal(AgentRunStatus.Failed, result.Status);
        Assert.StartsWith($"Claude Code refused '{ViewFile}' without asking the engine, which allows it (claude fake)", result.Error, StringComparison.Ordinal);
    }

    /// <summary>
    /// A request the model declined ends the step <see cref="AgentRunStatus.Refused"/>, with what it was of where the
    /// provider names it - read wherever the launch says it: the stream's stop, the message, the turn's end.
    /// </summary>
    [Theory]
    [InlineData("cyber", null, "cyber")]
    [InlineData("", null, null)]
    [InlineData("cyber", "stream", "cyber")]
    [InlineData("cyber", "message", "cyber")]
    [InlineData("cyber", "result", null)]
    public async Task ADeclinedRequest_EndsTheStepRefused_WithWhatItWasOf(string category, string? by, string? declinedFor)
    {
        using var kit = new Kit();
        kit.Script([new JsonObject { ["declined"] = category, ["declinedBy"] = by }]);

        var result = await kit.Client().RunAsync(kit.Run(), new Sink(), Token);

        Assert.Equal(AgentRunStatus.Refused, result.Status);
        Assert.Equal(declinedFor, result.DeclinedFor);
        Assert.StartsWith(declinedFor is null ? "the model declined the request: " : $"the model declined the request ({declinedFor}): ", result.Error, StringComparison.Ordinal);
        Assert.Null(result.Limit);
    }

    /// <summary>
    /// A rate limit event that says <c>rejected</c> is the account at its limit and ends the step
    /// <see cref="AgentRunStatus.RateLimited"/> at once, with when the limit lifts; <c>credits_required</c> is its included
    /// usage spent. One that only warns ends nothing.
    /// </summary>
    [Theory]
    [InlineData(null, false)]
    [InlineData("credits_required", true)]
    public async Task ARejectedRateLimit_EndsTheStepRateLimited_AtOnce(string? code, bool spent)
    {
        using var kit = new Kit();
        var info = new JsonObject { ["status"] = "rejected", ["resetsAt"] = 1_790_000_000L, ["rateLimitType"] = "five_hour" };

        if (code is not null)
        {
            info["errorCode"] = code;
        }

        kit.Script([new JsonObject { ["rateLimit"] = info, ["hang"] = true }]);

        var result = await kit.Client().RunAsync(kit.Run(), new Sink(), Token);

        Assert.Equal(AgentRunStatus.RateLimited, result.Status);
        Assert.Equal(new AgentAccountLimit(spent, DateTimeOffset.FromUnixTimeSeconds(1_790_000_000)), result.Limit);
        Assert.Contains("five_hour", result.Error, StringComparison.Ordinal);

        // Rejected before any result line, the launch said no cost and used nothing: its usage holds no cost at all, never
        // an empty one a fold would read as unknown.
        Assert.Equal((AgentUsage.None, (AgentCost?)null), (result.Usage!.Total, result.Usage.Cost));

        kit.Script([new JsonObject { ["rateLimit"] = new JsonObject { ["status"] = "allowed_warning", ["rateLimitType"] = "seven_day" } }]);

        var warned = await kit.Client().RunAsync(kit.Run(), new Sink(), Token);

        Assert.Equal(AgentRunStatus.Completed, warned.Status);
        Assert.Null(warned.Limit);
    }

    /// <summary>
    /// A turn Claude Code ends on its account's limit after its own tries ends the step
    /// <see cref="AgentRunStatus.RateLimited"/>: a rate limit with when it lifts where an event said it, a billing error a
    /// spent balance. An overloaded service is no limit of the account's.
    /// </summary>
    [Theory]
    [InlineData("rate_limit", AgentRunStatus.RateLimited, false)]
    [InlineData("billing_error", AgentRunStatus.RateLimited, true)]
    [InlineData("overloaded", AgentRunStatus.Failed, null)]
    public async Task ATurnEndedOnTheAccountsLimit_EndsTheStepRateLimited(string error, AgentRunStatus status, bool? spent)
    {
        using var kit = new Kit();
        var lifts = DateTimeOffset.FromUnixTimeSeconds(1_790_000_000);
        kit.Script([new JsonObject { ["rateLimit"] = new JsonObject { ["status"] = "allowed_warning", ["resetsAt"] = lifts.ToUnixTimeSeconds() }, ["error"] = error, ["text"] = "API Error" }]);

        var result = await kit.Client().RunAsync(kit.Run(), new Sink(), Token);

        Assert.Equal(status, result.Status);
        Assert.Equal(spent is { } balance ? new AgentAccountLimit(balance, balance ? null : lifts) : null, result.Limit);
    }

    /// <summary>
    /// A message the launch never takes stalls the step once the stall bound passes, and the launch is ended at once; a
    /// step with no stall bound waits as long as its other bounds let it.
    /// </summary>
    [Fact]
    public async Task AMessageTheLaunchNeverTakes_StallsTheStep_AndTheLaunchIsEndedAtOnce()
    {
        using var kit = new Kit();
        kit.Script([new JsonObject { ["untaken"] = true, ["ignoreEof"] = true }]);
        var run = kit.Run() with { Limits = new AgentLimits(30, 2.5m, null, StallSeconds: 1) };

        var result = await kit.Client().RunAsync(run, new Sink(), Token);

        Assert.Equal(AgentRunStatus.Stalled, result.Status);
        Assert.Equal("Claude Code did not take the engine's message within 1 s (claude)", result.Error);
    }

    /// <summary>
    /// A launch whose every message is taken within the stall bound is never stalled, however long it runs: a bound passed
    /// for a message already taken ends nothing, and a message given while a turn runs is bounded from the turn's end -
    /// taken just short of that bound's end, it is in time. The test holds the clock, and moves it once what comes before is known.
    /// </summary>
    [Fact]
    public async Task ALaunchWhoseMessagesAreTakenInTime_StallsNothing_HoweverLongItRuns()
    {
        using var kit = new Kit();
        var (play, take, playNext) = (kit.Temp.Combine("play"), kit.Temp.Combine("take"), kit.Temp.Combine("play-next"));
        kit.Script([new JsonObject { ["playOnceFile"] = play, ["text"] = "first" }, new JsonObject { ["takeOnceFile"] = take, ["playOnceFile"] = playNext, ["text"] = "second" }]);
        var clock = new TimerClock([Stall]);
        kit.Clock = clock;
        var run = kit.Run() with { Limits = new AgentLimits(30, 2.5m, null, StallSeconds: (int)Stall.TotalSeconds) };
        var steps = new Reaching();
        var running = kit.Client().RunAsync(run, new Sink(steps.Told), Token);

        // The prompt was taken, and its turn runs on past the prompt's bound.
        await steps.UntilAsync(running, @event => @event is TurnStarted { Turn: 1 });
        await clock.AdvanceAsync(Stall * 2);
        run.Messages.Post("Also say second.");
        await steps.UntilAsync(running, @event => @event is MessageSent { Which: AgentMessageKind.PlanUpdate });
        await clock.AdvanceAsync(Stall * 2);
        File.WriteAllText(play, "go");

        // The turn ended, the message's bound begins, and it alone: the message is taken just short of its end.
        await steps.UntilAsync(running, @event => @event is TurnFinished);
        await Reaching.Before(running, clock.WaitingAsync());
        Assert.Equal(1, clock.Waiting);
        await clock.AdvanceAsync(Stall - JustShort);
        File.WriteAllText(take, "go");
        await steps.UntilAsync(running, @event => @event is TurnStarted { Turn: 2 });
        await clock.AdvanceAsync(Stall);
        File.WriteAllText(playNext, "go");

        var result = await running;

        Assert.True(result.Status == AgentRunStatus.Completed, $"{result.Status}: {result.Error}");
        Assert.Equal(("second", 2), (result.FinalText, result.Turns));
    }

    /// <summary>
    /// A bound started for a message the launch has since taken ends nothing, though another message waits when it passes:
    /// that message's bound is its own, from when it was written, and holds to just short of its end. The test holds the
    /// clock, and moves it once what comes before is known.
    /// </summary>
    [Fact]
    public async Task ABoundForAMessageTaken_EndsNothing_ThoughAnotherWaits()
    {
        using var kit = new Kit();
        var (play, take, playNext) = (kit.Temp.Combine("play"), kit.Temp.Combine("take"), kit.Temp.Combine("play-next"));
        kit.Script([new JsonObject { ["playOnceFile"] = play, ["answer"] = Envelopes.Of(new JsonObject { ["answers"] = "a" }) }, new JsonObject { ["takeOnceFile"] = take, ["playOnceFile"] = playNext }]);
        var clock = new TimerClock([Stall]);
        kit.Clock = clock;
        var run = kit.Run(new AgentOutput("o", Schema)) with { Limits = new AgentLimits(30, 2.5m, null, StallSeconds: (int)Stall.TotalSeconds) };
        var steps = new Reaching();
        var sink = new Sink(steps.Told);
        var running = kit.Client().RunAsync(run, sink, Token);

        // The prompt was taken, and its bound is just short of its end as its turn ends and the repair is written.
        await steps.UntilAsync(running, @event => @event is TurnStarted { Turn: 1 });
        await clock.AdvanceAsync(Stall - JustShort);
        File.WriteAllText(play, "go");
        await Reaching.Before(running, clock.WaitingAsync(2));

        // The prompt's bound passes as the repair waits; the repair is taken just short of its own.
        await clock.AdvanceAsync(JustShort);
        Assert.Equal(1, clock.Waiting);
        await clock.AdvanceAsync(Stall - (JustShort * 2));
        Assert.Equal(1, clock.Waiting);
        File.WriteAllText(take, "go");
        await steps.UntilAsync(running, @event => @event is TurnStarted { Turn: 2 });
        await clock.AdvanceAsync(Stall);
        File.WriteAllText(playNext, "go");

        var result = await running;

        Assert.True(result.Status == AgentRunStatus.Completed, $"{result.Status}: {result.Error}");

        // Both exchanges ran - the repair's taken late - each two of the model's answers: its text and its answer's block.
        Assert.Equal((4, 2), (result.Turns, sink.Of<TurnStarted>().Count));
    }

    /// <summary>
    /// A message written while a call is asked is taken into the turn under way, as Claude Code takes it: that turn's result
    /// answers both, and is the step's answer - however long the message waits for it, for the turn runs: no bound of its own
    /// begins. The test holds the clock, and moves it once the message is written.
    /// </summary>
    [Fact]
    public async Task AMessageTakenIntoTheTurnUnderWay_IsAnsweredByThatTurnsResult()
    {
        using var kit = new Kit();
        var take = kit.Temp.Combine("take");
        kit.Script([new JsonObject { ["calls"] = new JsonArray(new JsonObject { ["tool"] = ViewFile, ["input"] = new JsonObject { ["path"] = "a.txt" } }), ["waitForMessage"] = true, ["takeIntoOnceFile"] = take, ["text"] = "Read it, and second." }]);
        var clock = new TimerClock([Stall]);
        kit.Clock = clock;
        var run = kit.Run() with { Limits = new AgentLimits(30, 2.5m, null, StallSeconds: (int)Stall.TotalSeconds) };
        var steps = new Reaching();
        var sink = new Sink(steps.Told);
        var running = kit.Client().RunAsync(run, sink, Token);

        await steps.UntilAsync(running, @event => @event is ToolCallFinished);
        await clock.AdvanceAsync(Stall * 2);
        run.Messages.Post("Also say second.");
        await steps.UntilAsync(running, @event => @event is MessageSent { Which: AgentMessageKind.PlanUpdate });
        await clock.AdvanceAsync(Stall * 2);
        File.WriteAllText(take, "go");

        var result = await running;

        Assert.True(result.Status == AgentRunStatus.Completed, $"{result.Status}: {result.Error}");

        // One exchange of the engine's answered both messages, in two of the model's answers: the call, then the text.
        Assert.Equal(("Read it, and second.", 2), (result.FinalText, result.Turns));
        Assert.Equal([1], sink.Of<TurnStarted>().Select(started => started.Turn));
        Assert.Equal(0, clock.Waiting);
    }

    /// <summary>
    /// An agent whose conversation is nearly full is asked for its handoff in the turn under way, by a line Claude Code takes
    /// with its calls' answers, and nothing is interrupted: the answer after it may still call, each after that is denied by the
    /// handoff turn's rule, and that turn's result is the handoff. A turn that ends before it took the question gave the step's
    /// answer, and one its context ends before the handoff ends exhausted. Red where the question interrupts, where a turn is
    /// waited for it, and where the calls after are allowed. Three answers that call on after the one that may end the run there,
    /// with none, as on every client.
    /// </summary>
    /// <param name="how">Whether the question is <c>answered</c>, <c>untaken</c>, <c>filled</c> past, or its agent <c>calls</c> on.</param>
    [Theory]
    [InlineData("answered")]
    [InlineData("untaken")]
    [InlineData("filled")]
    [InlineData("calls")]
    public async Task AConversationNearlyFull_IsAskedForItsHandoff_InTheTurnUnderWay(string how)
    {
        using var kit = new Kit();
        JsonObject Reading(bool takes = false) => new() { ["tool"] = ViewFile, ["input"] = new JsonObject { ["path"] = "a.txt" }, ["thenTakes"] = takes };
        var turn = new JsonObject { ["saysUsage"] = true, ["calls"] = how == "untaken" ? new JsonArray(Reading()) : new JsonArray(Reading(takes: true), Reading(), Reading()), ["text"] = "done: a; left: b" };

        if (how == "calls")
        {
            turn["calls"] = new JsonArray([Reading(takes: true), .. Enumerable.Range(0, 6).Select(_ => Reading())]);
        }

        if (how == "filled")
        {
            turn["terminal"] = "prompt_too_long";
        }

        kit.Script([turn, new JsonObject { ["text"] = "never waited for" }]);

        // The call's answer leaves the conversation at 60 tokens, all its context holds.
        var fill = new AgentContextFill();
        _ = fill.Read(new UsageReported(new AgentUsage(10, 0, 0, 0, 0, 0), AgentUsage.None) { OfAnswer = true }, 60);
        var sink = new Sink(@event => _ = fill.Read(@event is SessionStarted ? new LaunchLeft() : @event, 60));

        var result = await kit.Client().RunAsync(kit.Run() with { Fill = fill }, sink, Token).WaitAsync(TestBound.Hang, Token);

        Assert.Equal(
            how switch
            {
                "answered" => (AgentRunStatus.ContextHandedOff, "done: a; left: b", null),
                "untaken" => (AgentRunStatus.Completed, null, "done: a; left: b"),
                "calls" => (AgentRunStatus.ContextHandedOff, null, null),
                _ => (AgentRunStatus.ContextExhausted, null, null),
            },
            (result.Status, result.Handoff?.Answer, result.FinalText));
        Assert.Equal([AgentHandoffSignal.FullPrompt], sink.Of<MessageSent>().Where(sent => sent.Which == AgentMessageKind.HandoffQuestion).Select(sent => sent.Text));
        Assert.Null(Assert.Single(sink.Of<HandoffAsked>()).Bound);
        Assert.Equal(how == "answered", Assert.Single(sink.Of<HandoffAnswered>()).Answered);

        if (how == "calls")
        {
            Assert.Equal("the agent gave no handoff in 3 answers", result.Handoff!.WhyNone);
            Assert.Equal(5, result.Turns);
            Assert.DoesNotContain("\"interrupt\"", File.ReadAllText(kit.RecordFile), StringComparison.Ordinal);
            return;
        }

        Assert.Equal(how == "untaken" ? [] : [AgentHandoffSignal.TurnRule], sink.Of<PermissionDenied>().Select(denied => denied.Rule));
        Assert.Single(sink.Of<TurnFinished>());
        Assert.DoesNotContain("\"interrupt\"", File.ReadAllText(kit.RecordFile), StringComparison.Ordinal);
    }

    /// <summary>
    /// A conversation with room after the agent's answer, and none for what its call was answered: the answer is held back, and the
    /// question written before what stands for it is given, so the turn under way takes both. Red where the look is taken
    /// after the agent's answers alone, and Claude Code sends the next request on past the context.
    /// </summary>
    [Fact]
    public async Task ACallsAnswerWithNoRoom_IsHeldBack_AndTheHandoffIsAskedWithIt()
    {
        using var kit = new Kit();
        File.WriteAllText(Path.Combine(kit.Worktree, "a.txt"), new string('a', 8000));
        kit.Script(
        [
            new JsonObject
            {
                ["saysUsage"] = true,
                ["calls"] = new JsonArray(new JsonObject { ["tool"] = ViewFile, ["input"] = new JsonObject { ["path"] = "a.txt" }, ["thenTakes"] = true }),
                ["text"] = "left: a.txt",
            },
        ]);
        var fill = new AgentContextFill();
        var sink = new Sink(@event => _ = fill.Read(@event, 3000));

        var result = await kit.Client().RunAsync(kit.Run() with { Fill = fill }, sink, Token).WaitAsync(TestBound.Hang, Token);

        Assert.Equal((AgentRunStatus.ContextHandedOff, "left: a.txt"), (result.Status, result.Handoff?.Answer));
        Assert.StartsWith("[held back unseen: view_file did what it was asked", Assert.Single(sink.Of<ToolCallFinished>()).Result, StringComparison.Ordinal);
        Assert.EndsWith(", with an answer held back that had no room", Assert.Single(sink.Of<HandoffAsked>()).Why, StringComparison.Ordinal);
        Assert.DoesNotContain(new string('a', 1000), File.ReadAllText(kit.RecordFile), StringComparison.Ordinal);
    }

    /// <summary>
    /// A handoff Claude Code refuses by the step's schema is taken from its notes, and no answer is paid for to write it again:
    /// what was refused is told in the stream, and the record says where the handoff was taken from. A refused answer of a
    /// conversation that was not asked, one that holds an output, and one whose notes say nothing, are told alone, and the agent answers again. Red
    /// where a refused handoff is asked for again, where an answer in part is taken for one, or where nothing says what was refused.
    /// </summary>
    /// <param name="how">Whether the handoff's <c>output</c> is left out or <c>null</c>, or the refused answer is <c>unasked</c>, a <c>part</c> of the step's, or <c>empty</c>.</param>
    /// <param name="refused">The answer refused.</param>
    [Theory]
    [InlineData("left out", """{"notes":"done: a; left: b","assumptions":[]}""")]
    [InlineData("null", """{"notes":"done: a; left: b","output":null,"assumptions":[]}""")]
    [InlineData("unasked", """{"notes":"done: a; left: b","assumptions":[]}""")]
    [InlineData("part", """{"notes":"done: a; left: b","output":{},"assumptions":[]}""")]
    [InlineData("empty", """{"notes":" ","assumptions":[]}""")]
    public async Task AHandoffTheSchemaRefuses_IsTakenFromItsNotes(string how, string refused)
    {
        var (asked, taken) = (how != "unasked", how is "left out" or "null");
        using var kit = new Kit();
        kit.Script(
        [
            new JsonObject
            {
                ["saysUsage"] = true,
                ["calls"] = new JsonArray(new JsonObject { ["tool"] = ViewFile, ["input"] = new JsonObject { ["path"] = "a.txt" }, ["thenTakes"] = asked }),
                ["refusedAnswers"] = new JsonArray(JsonNode.Parse(refused)),
                ["answer"] = JsonNode.Parse(asked ? """{"notes":"given again","output":null,"assumptions":[]}""" : """{"notes":"done","output":{"answer":"x"},"assumptions":[]}"""),
            },
        ]);
        var fill = new AgentContextFill();
        _ = fill.Read(new UsageReported(new AgentUsage(10, 0, 0, 0, 0, 0), AgentUsage.None) { OfAnswer = true }, 60);
        var sink = new Sink(@event => _ = fill.Read(@event is SessionStarted ? new LaunchLeft() : @event, asked ? 60 : 1_000_000));

        var result = await kit.Client().RunAsync(kit.Run(new AgentOutput("o", Schema)) with { Fill = fill }, sink, Token).WaitAsync(TestBound.Hang, Token);

        Assert.Equal(
            asked ? (AgentRunStatus.ContextHandedOff, taken ? "done: a; left: b" : "given again") : (AgentRunStatus.Completed, null),
            (result.Status, result.Handoff?.Answer));
        Assert.Equal(asked ? [taken] : [], sink.Of<HandoffAnswered>().Select(answered => answered.FromRefused));
        Assert.Contains(
            $"Claude Code did not take the answer given to the schema: Output does not match required schema: root: must have required property 'output'. It was: {refused}",
            sink.Of<Notice>().Select(notice => notice.Text));
    }

    /// <summary>
    /// The turn that takes the question of a nearly full conversation after the step's answer was sent back takes the repair
    /// too: an answer of it that reads is the step's, put right, and one that does not is the handoff. Red where the question
    /// alone says which it is, and the work done is done again.
    /// </summary>
    /// <param name="mended">Whether the answer after the repair reads.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnAnswerPutRight_InTheTurnThatTakesTheQuestionOfItsHandoff_IsTheSteps(bool mended)
    {
        using var kit = new Kit();
        kit.Script(
        [
            new JsonObject
            {
                ["saysUsage"] = true,
                ["calls"] = new JsonArray(new JsonObject { ["tool"] = ViewFile, ["input"] = new JsonObject { ["path"] = "a.txt" } }),
                ["answer"] = Envelopes.Of(new JsonObject { ["answers"] = "a" }),
            },
            new JsonObject { ["waitForMessage"] = true, ["answer"] = Envelopes.Of(new JsonObject { [mended ? "answer" : "left"] = "b" }) },
        ]);
        var fill = new AgentContextFill();
        _ = fill.Read(new UsageReported(new AgentUsage(10, 0, 0, 0, 0, 0), AgentUsage.None) { OfAnswer = true }, 60);
        var sink = new Sink(@event => _ = fill.Read(@event is SessionStarted ? new LaunchLeft() : @event, 60));

        var result = await kit.Client().RunAsync(kit.Run(new AgentOutput("o", Schema)) with { Fill = fill }, sink, Token).WaitAsync(TestBound.Hang, Token);

        Assert.Equal([AgentMessageKind.FirstPrompt, AgentMessageKind.HandoffQuestion, AgentMessageKind.Repair], sink.Of<MessageSent>().Select(sent => sent.Which));
        Assert.EndsWith(AgentHandoffSignal.HowHeld, sink.Of<MessageSent>().ElementAt(1).Text, StringComparison.Ordinal);
        Assert.Equal(
            mended ? (AgentRunStatus.Completed, """{"answer":"b"}""") : (AgentRunStatus.ContextHandedOff, null),
            (result.Status, result.StructuredOutput));
        Assert.Equal(!mended, Assert.Single(sink.Of<HandoffAnswered>()).Answered);
    }

    /// <summary>
    /// A message written before the launch took its prompt is a turn of its own: the prompt's result is not the step's
    /// answer, the message's is.
    /// </summary>
    [Fact]
    public async Task AMessageWrittenBeforeThePromptWasTaken_IsAnsweredByItsOwnTurn()
    {
        using var kit = new Kit();
        kit.Script([new JsonObject { ["text"] = "first" }, new JsonObject { ["text"] = "second" }]);
        var run = kit.Run();
        run.Messages.Post("Also say second.");

        var result = await kit.Client().RunAsync(run, new Sink(), Token);

        Assert.True(result.Status == AgentRunStatus.Completed, $"{result.Status}: {result.Error}");
        Assert.Equal(("second", 2), (result.FinalText, result.Turns));
    }

    /// <summary>
    /// A message posted as the launch's turn ends - after the turn took every message there was, before the launch decides
    /// its answer is the step's - is answered by a turn of its own: the run's messages end only where none waits, so the
    /// first answer is not the step's, and a message posted once the step's answer stands is refused, never taken by
    /// nobody; one the agent took is never given back. Red where the launch ends on the first answer, the message left
    /// untaken (ClaudeCodeClient's end through AgentMessages.EndUnlessWaiting), or gives back what its echo said taken.
    /// </summary>
    [Fact]
    public async Task AMessagePostedAsTheTurnEnds_IsAnsweredByItsOwnTurn()
    {
        using var kit = new Kit();
        kit.Script([new JsonObject { ["text"] = "first" }, new JsonObject { ["text"] = "second" }]);
        var run = kit.Run();
        var posted = new List<bool>();
        var sink = new Sink(@event =>
        {
            if (@event is TurnFinished && posted.Count == 0)
            {
                posted.Add(run.Messages.Post("Also say second."));
            }
        });

        var result = await kit.Client().RunAsync(run, sink, Token);

        Assert.True(result.Status == AgentRunStatus.Completed, $"{result.Status}: {result.Error}");
        Assert.Equal(("second", 2), (result.FinalText, result.Turns));
        Assert.Equal([true], posted);
        Assert.False(run.Messages.Post("too late"));

        // Each message reached the agent, its turn's echo said so: none is given back.
        Assert.Empty(run.Messages.Untaken);
    }

    /// <summary>
    /// A message posted as the turn ends where the launch may take no other turn - the step's turns answered, which the
    /// harness holds over every message for Claude Code counts its <c>--max-turns</c> afresh for each, or its
    /// <c>--max-budget-usd</c> reached - is never taken past the answer: the answer stands as the step's, and the message is
    /// handed back for the run's end to name, never a turn begun that the step's bound leaves no room for, the answer thrown away. Red where
    /// the launch goes on past its answer regardless of its bounds (ClaudeCodeClient's NoTurnLeft).
    /// </summary>
    /// <param name="byBudget">Whether the budget is the bound met; else the turns are.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AMessagePostedAsTheLastTurnEnds_LeavesTheAnswerStanding(bool byBudget)
    {
        using var kit = new Kit();
        kit.Script([new JsonObject { ["text"] = "first" }, new JsonObject { ["text"] = "second" }]);
        var run = kit.Run() with { Limits = byBudget ? new AgentLimits(30, 0.01m, null, null) : new AgentLimits(1, 2.5m, null, null) };
        var sink = new Sink(@event =>
        {
            if (@event is TurnFinished)
            {
                _ = run.Messages.Post("Also say second.");
            }
        });

        var result = await kit.Client().RunAsync(run, sink, Token);

        Assert.True(result.Status == AgentRunStatus.Completed, $"{result.Status}: {result.Error}");
        Assert.Equal(("first", 1), (result.FinalText, result.Turns));
        Assert.DoesNotContain(sink.Of<MessageSent>(), sent => sent.Which == AgentMessageKind.PlanUpdate);
        run.Messages.Close();
        Assert.Equal(["Also say second."], run.Messages.Untaken.Select(message => message.Text));
    }

    /// <summary>
    /// A message posted as the turn ends where the launch may take no other turn for the person's interrupt, raised with
    /// it, or for its duration, passed as the turn ended, is never taken past the answer: the answer stands as the step's
    /// and the message is handed back for the run's end to name - never a turn begun that the interrupt would cut or the
    /// duration end. Red where the launch's one owner of whether a turn may follow leaves out the interrupt or the duration
    /// (ClaudeCodeClient's NoTurnLeft).
    /// </summary>
    /// <param name="byInterrupt">Whether the person's interrupt is the bound met; else the launch's duration is.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AMessagePostedAsTheTurnEndsPastTheInterruptOrTheDuration_LeavesTheAnswerStanding(bool byInterrupt)
    {
        using var kit = new Kit();
        var clock = new ManualClock();
        kit.Clock = clock;
        kit.Script([new JsonObject { ["text"] = "first" }, new JsonObject { ["text"] = "second" }]);
        var run = kit.Run() with
        {
            Limits = new AgentLimits(30, 2.5m, byInterrupt ? null : TimeSpan.FromHours(1), null),
            Interrupt = byInterrupt ? new AgentTurnInterrupt() : null,
        };
        var sink = new Sink(@event =>
        {
            if (@event is TurnFinished)
            {
                _ = run.Messages.Post("Also say second.", "u1");

                if (byInterrupt)
                {
                    run.Interrupt!.Interrupt();
                }
                else
                {
                    clock.Advance(TimeSpan.FromHours(2));
                }
            }
        });

        var result = await kit.Client().RunAsync(run, sink, Token);

        Assert.True(result.Status == AgentRunStatus.Completed, $"{result.Status}: {result.Error}");
        Assert.Equal(("first", 1), (result.FinalText, result.Turns));
        Assert.DoesNotContain(sink.Of<MessageSent>(), sent => sent.Which == AgentMessageKind.PlanUpdate);
        run.Messages.Close();
        Assert.Equal([new AgentMessage("Also say second.", "u1")], run.Messages.Untaken);
    }

    /// <summary>
    /// A message the launch took and handed to its loop as the turn ended, which the loop has not read yet when the answer is
    /// checked, begins a turn of its own: the answer is not the step's, the message's turn's is - never the message taken
    /// by the launch and left with no turn. Deterministic: the turn's end waits until the launch took the message. Red where
    /// a message handed to the loop and unread is not counted as waiting (ClaudeCodeClient's GoesOnPastTheAnswer, its
    /// first branch).
    /// </summary>
    [Fact]
    public async Task AMessageHandedToTheLoopAndUnreadAsTheAnswerIsChecked_IsAnsweredByItsOwnTurn()
    {
        using var kit = new Kit();
        kit.Script([new JsonObject { ["text"] = "first" }, new JsonObject { ["text"] = "second" }]);
        var run = kit.Run();
        var posted = false;
        var sink = new Sink(@event =>
        {
            if (@event is TurnFinished && !posted)
            {
                posted = run.Messages.Post("Also say second.", "u1");

                // The launch takes what is posted as it is posted: once nothing waits, it took this message, and its loop -
                // which is here, telling this turn's end - has not read it.
                TestWaits.Until(() => run.Messages.WaitToReadAsync(Token) is { IsCompleted: false });
            }
        });

        var result = await kit.Client().RunAsync(run, sink, Token);

        Assert.True(result.Status == AgentRunStatus.Completed, $"{result.Status}: {result.Error}");
        Assert.Equal(("second", 2), (result.FinalText, result.Turns));
        Assert.True(posted);
        run.Messages.Close();
        Assert.Empty(run.Messages.Untaken);
    }

    /// <summary>
    /// A message posted as the turn runs that the launch has not taken when the answer is checked - its pump held from it -
    /// is taken there and begins a turn of its own: the answer is not the step's, the message's turn's is - never the
    /// launch ended on the answer with the message posted and no turn for it. Deterministic: the pump is held
    /// (<c>ClaudeCodeClient.PumpHeld</c>) until the message's turn begins. Red where a message taken as the answer is
    /// checked begins no turn (ClaudeCodeClient's GoesOnPastTheAnswer, its second branch).
    /// </summary>
    [Fact]
    public async Task AMessagePostedAndUntakenAsTheAnswerIsChecked_IsTakenThere_AndAnsweredByItsOwnTurn()
    {
        using var kit = new Kit();
        kit.Script([new JsonObject { ["text"] = "first" }, new JsonObject { ["text"] = "second" }]);
        var run = kit.Run();
        var held = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var sink = new Sink(@event =>
        {
            if (@event is TurnStarted { Turn: 1 })
            {
                Assert.True(run.Messages.Post("Also say second.", "u1"));
            }

            if (@event is TurnStarted { Turn: 2 })
            {
                held.TrySetResult();
            }
        });

        var result = await kit.Client(pumpHeld: () => held.Task).RunAsync(run, sink, Token);

        Assert.True(result.Status == AgentRunStatus.Completed, $"{result.Status}: {result.Error}");
        Assert.Equal(("second", 2), (result.FinalText, result.Turns));
        Assert.Equal([new AgentMessage("Also say second.", "u1")], result.Reached);
        run.Messages.Close();
        Assert.Empty(run.Messages.Untaken);
    }

    /// <summary>
    /// A message posted while the launch's last turn runs - written to Claude Code at once, and waiting for a turn of its own
    /// as that turn ends - leaves the turn's answer standing where the launch may take no other turn: the step's turns
    /// answered, which the harness holds over every message for Claude Code counts its <c>--max-turns</c> afresh for each,
    /// or its <c>--max-budget-usd</c> reached. The launch never waits for the turn Claude Code would begin for the message,
    /// which the step's bound leaves no room for, the answer thrown away; the message no turn took is given back for the
    /// run's end to name. Red where the
    /// launch waits for the written message's turn before it asks whether one may follow (ClaudeCodeClient's result, the
    /// stall bound then ending the step).
    /// </summary>
    /// <param name="byBudget">Whether the budget is the bound met; else the turns are.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AMessagePostedWhileTheLastTurnRuns_LeavesTheAnswerStanding_AndIsGivenBack(bool byBudget)
    {
        using var kit = new Kit();

        // The turn ends only once it has read the message, which it holds for a turn that never comes: the message is
        // written, and waits, as the turn's result is read.
        kit.Script([new JsonObject { ["slowUntilHeld"] = true, ["text"] = "first" }, new JsonObject { ["untaken"] = true }]);
        var run = kit.Run() with { Limits = byBudget ? new AgentLimits(30, 0.01m, null, StallHang) : new AgentLimits(1, 2.5m, null, StallHang) };
        var sink = new Sink(@event =>
        {
            if (@event is TurnStarted { Turn: 1 })
            {
                run.Messages.Post("Also say second.", "u1");
            }
        });

        var result = await kit.Client().RunAsync(run, sink, Token);

        Assert.True(result.Status == AgentRunStatus.Completed, $"{result.Status}: {result.Error}");
        Assert.Equal(("first", 1), (result.FinalText, result.Turns));

        // The message was written to the launch once: no turn took it, and none was begun for it.
        Assert.Single(sink.Of<MessageSent>(), sent => sent.Which == AgentMessageKind.PlanUpdate);
        Assert.Equal([1], sink.Of<TurnStarted>().Select(started => started.Turn));

        run.Messages.Close();
        Assert.Equal([new AgentMessage("Also say second.", "u1")], run.Messages.Untaken);
    }

    /// <summary>
    /// A launch whose answer stands at the step's last turn with a message written and waiting is ended at once: its
    /// process is killed while it still runs, never left to end by itself once its input is closed - the turn Claude Code
    /// would begin for the message never runs. Seen through the process runner, which says whether the launch's end was
    /// asked while the process ran; the fake ends by itself at its input's close, so no end waits on the row. Red where
    /// that answer's end leaves the process to end by itself (ClaudeCodeClient's result, KillNow).
    /// </summary>
    [Fact]
    public async Task AnAnswerStandingAtTheLastTurnWithAMessageWaiting_EndsTheLaunchAtOnce()
    {
        using var kit = new Kit();
        kit.Script([new JsonObject { ["slowUntilHeld"] = true, ["text"] = "first" }, new JsonObject { ["untaken"] = true }]);
        var run = kit.Run() with { Limits = new AgentLimits(1, 2.5m, null, null) };
        var sink = new Sink(@event =>
        {
            if (@event is TurnStarted { Turn: 1 })
            {
                run.Messages.Post("Also say second.", "u1");
            }
        });
        var processes = new KillSeen(kit.Runner);

        var result = await kit.Client(processes).RunAsync(run, sink, Token);

        Assert.True(result.Status == AgentRunStatus.Completed, $"{result.Status}: {result.Error}");
        Assert.Equal(("first", 1), (result.FinalText, result.Turns));
        Assert.True(processes.Killed);
        run.Messages.Close();
        Assert.Equal([new AgentMessage("Also say second.", "u1")], run.Messages.Untaken);
    }

    /// <summary>
    /// A step's turns are held over every message its launch takes: Claude Code counts its <c>--max-turns</c> afresh for
    /// each message, so a plan update's turn after a prompt that took 20 of the step's 30 would take 30 more of its own.
    /// The harness cuts the answer begun past the step's 30 where it stands, never counting it, and the step ends
    /// <see cref="AgentRunStatus.MaxTurns"/> at 30. Red where the launch's bounds are asked only at a turn's result
    /// (ClaudeCodeClient's OnAssistantAsync).
    /// </summary>
    [Fact]
    public async Task AStepsTurns_AreHeldOverEveryMessage_APlanUpdatesTurnEndingAtTheStepsBound()
    {
        using var kit = new Kit();
        static JsonArray Answers(string turn, int count) => [.. Enumerable.Range(1, count).Select(at => (JsonNode)$"{turn} {at}")];
        kit.Script([new JsonObject { ["answers"] = Answers("first", 19), ["text"] = "first" }, new JsonObject { ["answers"] = Answers("second", 29), ["text"] = "second" }]);
        var run = kit.Run() with { Limits = new AgentLimits(30, 2.5m, null, null) };
        var sink = new Sink(@event =>
        {
            if (@event is TurnStarted { Turn: 1 })
            {
                run.Messages.Post("The plan changed.", "u1");
            }
        });

        var result = await kit.Client().RunAsync(run, sink, Token);

        Assert.Equal((AgentRunStatus.MaxTurns, "the step took the 30 turns it may", 30), (result.Status, result.Error, result.Turns));
        Assert.Single(sink.Of<MessageSent>(), sent => sent.Which == AgentMessageKind.PlanUpdate);
        Assert.Equal([1, 2], sink.Of<TurnStarted>().Select(started => started.Turn));
        Assert.Equal("second 10", sink.Of<AssistantMessage>().Last().Text);
        run.Messages.Close();
        Assert.Empty(run.Messages.Untaken);
    }

    /// <summary>
    /// A chat's launch that raises in its second turn tells, as it raises, how many of the person's messages it answered: the
    /// first, never the one whose turn raised - so only that one is sent again to the launch the chat goes on with. Red
    /// where the raise tells no count of its own (ClaudeCodeClient.RunAsync, the totals' settled count).
    /// </summary>
    [Fact]
    public async Task AChatsLaunchThatRaisesInItsSecondTurn_TellsTheMessagesItAnswered()
    {
        using var kit = new Kit();
        var untold = new UntoldPathException(Path.Combine(kit.Worktree, "w.txt"), kit.Worktree, "is a directory this process may not look in");
        kit.Script([new JsonObject { ["text"] = "first said" }, new JsonObject { ["calls"] = new JsonArray(new JsonObject { ["tool"] = "mcp__dssharness__create_file", ["input"] = new JsonObject { ["path"] = "w.txt", ["content"] = "written" } }) }]);
        AgentRunResult? told = null;
        using var behind = await AgentToolRuntimeTests.MetAsync(untold);
        var run = kit.Run() with { Chat = true, Graph = new AgentGraphSupport(null, Behind: behind), Raised = ended => told = ended };
        var sink = new Sink(@event =>
        {
            if (@event is AssistantMessage { Text: "first said" })
            {
                run.Messages.Post("write it");
            }
        });

        var raised = await Assert.ThrowsAsync<UntoldPathException>(() => kit.Client().RunAsync(run, sink, Token));

        Assert.Same(untold, raised);
        Assert.Equal((AgentRunStatus.Failed, 1, 1), (told!.Status, told.MessagesAnswered, told.FilesWritten));
    }

    /// <summary>
    /// A side-task's chat holds its launch open between the person's messages: the first turn's end is not the run's -
    /// a message the engine posts after it is answered by the same launch - and the run ends, Completed with its last
    /// text, only when the chat's messages end, naming none of its lines as reached, for they are its own to count. Red
    /// where a chat's result hands on its lines as reached (ClaudeCodeClient's result, AgentRunResult.Reached).
    /// </summary>
    [Fact]
    public async Task AChatsLaunch_StaysOpenBetweenThePersonsMessages_AndEndsWithItsLastTextWhenTheyLeave()
    {
        using var kit = new Kit();
        kit.Script([new JsonObject { ["text"] = "first said" }, new JsonObject { ["text"] = "second said" }]);
        var run = kit.Run() with { Chat = true };
        var sink = new Sink(@event =>
        {
            if (@event is AssistantMessage { Text: "first said" })
            {
                run.Messages.Post("and now?");
            }
            else if (@event is TurnFinished { Turn: 2 })
            {
                run.Messages.Complete();
            }
        });

        var result = await kit.Client().RunAsync(run, sink, Token);

        Assert.True(result.Status == AgentRunStatus.Completed, $"{result.Status}: {result.Error}");
        Assert.Equal("second said", result.FinalText);
        Assert.Equal(2, result.Turns);
        Assert.Equal(2, result.MessagesAnswered);
        Assert.Empty(result.Reached);
        Assert.Single(kit.Launches());
    }

    /// <summary>
    /// The engine's interrupt of a chat cuts the agent's current turn alone: the interrupt control request is sent, the
    /// turn it cuts ends, and the launch stays open for the chat's next message - which the same launch answers.
    /// </summary>
    [Fact]
    public async Task TheEnginesInterrupt_CutsTheChatsCurrentTurn_TheLaunchLeftOpenForTheNextMessage()
    {
        using var kit = new Kit();
        kit.Script([new JsonObject { ["hang"] = true }, new JsonObject { ["text"] = "after the cut" }]);
        var run = kit.Run() with { Chat = true, Interrupt = new AgentTurnInterrupt() };
        var sink = new Sink(@event =>
        {
            if (@event is TurnStarted && run.Interrupt is { } interrupt)
            {
                interrupt.Interrupt();
            }
            else if (@event is Notice)
            {
                run.Messages.Post("go on");
            }
            else if (@event is TurnFinished { Turn: 2 })
            {
                run.Messages.Complete();
            }
        });

        var result = await kit.Client().RunAsync(run, sink, Token);

        Assert.True(result.Status == AgentRunStatus.Completed, $"{result.Status}: {result.Error}");
        Assert.Equal("after the cut", result.FinalText);
        Assert.Contains(sink.Events, @event => @event is Notice { Text: var text } && text.Contains("the turn was interrupted", StringComparison.Ordinal));
        Assert.Single(kit.Launches());
    }

    /// <summary>
    /// The turn a chat's interrupt cuts ends on an error of its own - <c>error_during_execution</c> - and with no message
    /// of the person's waiting that ending is still no failure of the launch's: it stays open, and the person's next
    /// message, posted only once the cut turn's result was read, is answered by the same launch and said as the chat's,
    /// never as a plan update.
    /// </summary>
    [Fact]
    public async Task TheTurnAChatsInterruptCuts_LeavesTheLaunchOpen_WithNoMessageWaiting()
    {
        using var kit = new Kit();
        kit.Script([new JsonObject { ["hang"] = true }, new JsonObject { ["text"] = "after the cut" }]);
        var run = kit.Run() with { Chat = true, Interrupt = new AgentTurnInterrupt() };
        var finished = 0;
        var sink = new Sink(@event =>
        {
            if (@event is TurnStarted && run.Interrupt is { } interrupt)
            {
                interrupt.Interrupt();
            }
            else if (@event is TurnFinished && ++finished == 1)
            {
                run.Messages.Post("go on");
            }
            else if (@event is TurnFinished { Turn: 2 })
            {
                run.Messages.Complete();
            }
        });

        var result = await kit.Client().RunAsync(run, sink, Token);

        Assert.True(result.Status == AgentRunStatus.Completed, $"{result.Status}: {result.Error}");
        Assert.Equal("after the cut", result.FinalText);
        Assert.Single(kit.Launches());

        // The message the cut turn took is settled by the cut, as the one after is by its answer.
        Assert.Equal(2, result.MessagesAnswered);
        Assert.Equal(
            [(AgentMessageKind.FirstPrompt, run.UserPrompt), (AgentMessageKind.ChatMessage, "go on")],
            sink.Events.OfType<MessageSent>().Select(sent => (sent.Which, sent.Text)));
    }

    /// <summary>
    /// A message the person typed ahead, which a chat's interrupt drops before any turn took it, is said to have been
    /// dropped - never lost unsaid.
    /// </summary>
    [Fact]
    public async Task AMessageAChatsInterruptDrops_IsSaidToHaveBeenDropped()
    {
        using var kit = new Kit();
        kit.Script([new JsonObject { ["hang"] = true }, new JsonObject { ["text"] = "after the cut" }]);
        var run = kit.Run() with { Chat = true, Interrupt = new AgentTurnInterrupt() };
        var finished = 0;
        var sink = new Sink(@event =>
        {
            if (@event is MessageSent { Text: "typed ahead" } && run.Interrupt is { } interrupt)
            {
                interrupt.Interrupt();
            }
            else if (@event is TurnStarted && finished == 0)
            {
                run.Messages.Post("typed ahead");
            }
            else if (@event is TurnFinished && ++finished == 1)
            {
                run.Messages.Post("go on");
            }
            else if (@event is TurnFinished { Turn: 2 })
            {
                run.Messages.Complete();
            }
        });

        var result = await kit.Client().RunAsync(run, sink, Token);

        Assert.True(result.Status == AgentRunStatus.Completed, $"{result.Status}: {result.Error}");
        Assert.Equal([(1, 0)], sink.Events.OfType<MessagesDropped>().Select(dropped => (dropped.Count, dropped.Waiting)));

        // Settled, in order: the first, cut; the one dropped, the person's to send again; and the one after, answered.
        Assert.Equal(3, result.MessagesAnswered);
    }

    /// <summary>
    /// A chat's message Claude Code had taken for its turn as the interrupt came - named in neither of the receipt's lists - begins a turn that is cut: the
    /// error it ends on is the cut's, and the launch stays open for the next message, whether no turn ran as the interrupt came or one did.
    /// </summary>
    /// <param name="ran">Whether a turn ran as the interrupt came, which it cut before the late one began.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AMessageTakenAsAChatsInterruptCame_BeginsATurnThatIsCut_AndTheLaunchStaysOpen(bool ran)
    {
        using var kit = new Kit();
        var late = new JsonObject { ["takenLate"] = true, ["initAhead"] = !ran };
        kit.Script(ran ? [new JsonObject { ["hang"] = true }, late, new JsonObject { ["text"] = "after the cut" }] : [late, new JsonObject { ["text"] = "after the cut" }]);
        var run = kit.Run() with { Chat = true, Interrupt = new AgentTurnInterrupt() };
        var cut = ran ? 2 : 1;
        var sink = new Sink(@event =>
        {
            if (ran && @event is TurnStarted { Turn: 1 })
            {
                run.Messages.Post("typed ahead");
            }
            else if (ran ? @event is MessageSent { Text: "typed ahead" } : @event is SessionStarted)
            {
                run.Interrupt!.Interrupt();
            }
            else if (@event is TurnFinished finished && finished.Turn == cut)
            {
                run.Messages.Post("go on");
            }
            else if (@event is TurnFinished { Turn: var turn } && turn == cut + 1)
            {
                run.Messages.Complete();
            }
        });

        var result = await kit.Client().RunAsync(run, sink, Token).WaitAsync(TestBound.Hang, Token);

        Assert.True(result.Status == AgentRunStatus.Completed, $"{result.Status}: {result.Error}");
        Assert.Equal("after the cut", result.FinalText);
        Assert.Single(kit.Launches());
        Assert.Empty(sink.Of<MessagesDropped>());

        // Each message a cut turn took is settled by the cut, and the one after by its answer.
        Assert.Equal(cut + 1, result.MessagesAnswered);
    }

    /// <summary>
    /// A chat's run counts the messages its turns answered from what each turn took, never from what was written: a
    /// message taken by a turn that ends without answering it - its context outgrown - is not among them, for the chat to
    /// send again; a run that is no chat's counts none.
    /// </summary>
    [Fact]
    public async Task AChatsRun_CountsTheMessagesItsTurnsAnswered_NeverOneTakenByATurnThatEndedWithout()
    {
        using var kit = new Kit();
        kit.Script([new JsonObject { ["text"] = "first said" }, new JsonObject { ["terminal"] = "prompt_too_long" }]);
        var run = kit.Run() with { Chat = true };
        var sink = new Sink(@event =>
        {
            if (@event is AssistantMessage { Text: "first said" })
            {
                run.Messages.Post("and now?");
            }
        });

        var result = await kit.Client().RunAsync(run, sink, Token);

        Assert.Equal((AgentRunStatus.ContextExhausted, 2, 1), (result.Status, result.Turns, result.MessagesAnswered));
        Assert.Equal(
            [(AgentMessageKind.FirstPrompt, run.UserPrompt), (AgentMessageKind.ChatMessage, "and now?")],
            sink.Events.OfType<MessageSent>().Select(sent => (sent.Which, sent.Text)));

        using var shot = new Kit();
        shot.Script([new JsonObject { ["text"] = "said once" }]);

        Assert.Null((await shot.Client().RunAsync(shot.Run(), new Sink(), Token)).MessagesAnswered);
    }

    /// <summary>
    /// The stall bound starts once the launch answered the initialize, and ends exactly its length after: a launch slow to
    /// start is not stalled for the time it took, a prompt taken just short of the bound's end is in time, and one not taken
    /// at its end stalls the step. The test holds the clock, and moves it once what comes before is known.
    /// </summary>
    /// <param name="taken">Whether the launch takes its prompt just short of the bound's end; else it never does.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheStallBound_StartsOnceTheLaunchAnsweredItsInitialize(bool taken)
    {
        using var kit = new Kit();
        var (answer, take, play) = (kit.Temp.Combine("answer-initialize"), kit.Temp.Combine("take"), kit.Temp.Combine("play"));
        kit.Script([new JsonObject { ["initializeOnceFile"] = answer, ["takeOnceFile"] = take, ["playOnceFile"] = play }]);
        var clock = new TimerClock([Stall]);
        kit.Clock = clock;
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var run = kit.Run() with { Limits = new AgentLimits(30, 2.5m, null, StallSeconds: (int)Stall.TotalSeconds), ProcessStarted = () => started.TrySetResult() };
        var steps = new Reaching();
        var running = kit.Client().RunAsync(run, new Sink(steps.Told), Token);

        // The prompt was written before the process started, which answers nothing: no bound of it stands, and time passes.
        await Reaching.Before(running, started.Task);
        Assert.Equal(0, clock.Waiting);
        await clock.AdvanceAsync(Stall * 2);
        File.WriteAllText(answer, "go");
        await Reaching.Before(running, clock.WaitingAsync());
        await clock.AdvanceAsync(Stall - JustShort);
        Assert.Equal(1, clock.Waiting);

        if (taken)
        {
            File.WriteAllText(take, "go");
            await steps.UntilAsync(running, @event => @event is TurnStarted { Turn: 1 });
        }

        await clock.AdvanceAsync(JustShort);
        File.WriteAllText(play, "go");

        var result = await running;

        Assert.True(result.Status == (taken ? AgentRunStatus.Completed : AgentRunStatus.Stalled), $"{result.Status}: {result.Error}");
    }

    /// <summary>
    /// A message given while a turn runs that the launch never takes stalls the step once the bound passes after that
    /// turn's end - not before it, however long the turn runs.
    /// </summary>
    [Fact]
    public async Task AMessageGivenWhileATurnRuns_ThatIsNeverTaken_StallsTheStepAfterTheTurnsEnd()
    {
        using var kit = new Kit();
        kit.Script([new JsonObject { ["slowUntilHeld"] = true }, new JsonObject { ["untaken"] = true, ["ignoreEof"] = true }]);
        var clock = new TimerClock([Stall]);
        kit.Clock = clock;
        var run = kit.Run() with { Limits = new AgentLimits(30, 2.5m, null, StallSeconds: (int)Stall.TotalSeconds) };
        var steps = new Reaching();
        var sink = new Sink(@event =>
        {
            steps.Told(@event);

            if (@event is TurnStarted { Turn: 1 })
            {
                run.Messages.Post("Also say second.");
            }
        });

        var running = kit.Client().RunAsync(run, sink, Token);

        // The prompt's bound, passed by for it was taken, and the message's, which starts as the turn ends.
        await steps.UntilAsync(running, @event => @event is TurnFinished);
        await Reaching.Before(running, clock.WaitingAsync(2));
        await clock.AdvanceAsync(Stall);
        var result = await running;

        Assert.Equal(AgentRunStatus.Stalled, result.Status);
        Assert.IsType<TurnFinished>(sink.Events.Last(@event => @event is TurnFinished or MessageSent));

        // The message was written and never taken: the launch gave it back as it ended, so the run's end names it untaken.
        run.Messages.Close();
        Assert.Equal(["Also say second."], run.Messages.Untaken.Select(message => message.Text));
    }

    /// <summary>
    /// A message of the engine's a launch took and wrote, still waiting for a turn when the launch ran past its duration, is
    /// given back to the run's messages as the launch ends: no turn took it, so the run's end names it untaken, never held.
    /// The launch's time is the test's own, and passes once the message is written and waits, however slow the machine.
    /// Red where the launch keeps what it took (ClaudeCodeClient's GiveBackUnsaid).
    /// </summary>
    [Fact]
    public async Task AMessageWrittenAndWaitingAsTheLaunchRunsPastItsDuration_IsGivenBack()
    {
        using var kit = new Kit();
        kit.Script([new JsonObject { ["hang"] = true }]);
        var clock = kit.HoldsALaunchsTime();
        var duration = TimeSpan.FromHours(1);
        var run = kit.Run() with { Limits = new AgentLimits(30, 2.5m, duration, null) };
        var sink = new Sink(@event =>
        {
            if (@event is TurnStarted { Turn: 1 })
            {
                run.Messages.Post("Also say second.");
            }
            else if (@event is MessageSent { Which: AgentMessageKind.PlanUpdate })
            {
                clock.Advance(duration);
            }
        });

        var result = await kit.Client().RunAsync(run, sink, Token);

        Assert.Equal(AgentRunStatus.TimedOut, result.Status);
        Assert.Equal(["Also say second."], sink.Of<MessageSent>().Where(sent => sent.Which == AgentMessageKind.PlanUpdate).Select(sent => sent.Text));
        run.Messages.Close();
        Assert.Equal(["Also say second."], run.Messages.Untaken.Select(message => message.Text));
    }

    /// <summary>
    /// A message of the engine's a launch took and wrote, still waiting for a turn as the run's stop is raised, is given
    /// back at once, on the thread that raises the stop: the engine's closing of the run's messages right after it names
    /// the message untaken, whether the launch ever ends or not. Red where the launch gives back only as it ends
    /// (ClaudeCodeClient's GiveBackUnsaid, registered on the run's stop).
    /// </summary>
    [Fact]
    public async Task AMessageWrittenAndWaitingAsTheRunIsStopped_IsGivenBackAtTheStop()
    {
        using var kit = new Kit();
        kit.Script([new JsonObject { ["hang"] = true, ["ignoreEof"] = true }]);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var run = kit.Run();
        IReadOnlyList<AgentMessage>? atTheStop = null;
        var sink = new Sink(@event =>
        {
            if (@event is TurnStarted { Turn: 1 })
            {
                run.Messages.Post("Also say second.", "u1");
            }
            else if (@event is MessageSent { Which: AgentMessageKind.PlanUpdate })
            {
                // Read on the launch's own reader, which waits for this sink: the launch's end cannot come between the
                // stop and the engine's close.
                stop.Cancel();
                run.Messages.Close();
                atTheStop = run.Messages.Untaken;
            }
        });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => kit.Client().RunAsync(run, sink, stop.Token).WaitAsync(TestBound.Hang, Token));

        Assert.Equal([new AgentMessage("Also say second.", "u1")], atTheStop);
        Assert.Equal([new AgentMessage("Also say second.", "u1")], run.Messages.Untaken);
    }

    /// <summary>
    /// A message of the engine's a launch took and never gave the agent because its handoff was asked is given back as the
    /// launch ends: one read while the agent was asked, never written, and one written and dropped by the interrupt's
    /// receipt. The handoff is the run's answer, and the run's end names the message untaken, so its poster records it as
    /// told in a later prompt. Red where the launch keeps what it took (ClaudeCodeClient's GiveBackUnsaid).
    /// </summary>
    /// <param name="writtenFirst">Whether the message was written before the handoff was asked, the interrupt then dropping it; else it is read once the agent is asked.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AMessageTheHandoffKeptFromTheAgent_IsGivenBack(bool writtenFirst)
    {
        using var kit = new Kit();
        kit.Script([new JsonObject { ["hang"] = true }, new JsonObject { ["text"] = "Nothing done yet." }]);
        var run = kit.Run();
        var sink = new Sink(@event =>
        {
            // Read once the agent is asked: posted as the handoff's ask is told, before the launch reads anything after it.
            if (@event is TurnStarted { Turn: 1 } && writtenFirst)
            {
                run.Messages.Post("Also say second.");
            }
            else if (@event is TurnStarted { Turn: 1 })
            {
                run.Handoff.Ask();
            }
            else if (!writtenFirst && @event is HandoffAsked)
            {
                run.Messages.Post("Also say second.");
            }
            else if (writtenFirst && @event is MessageSent { Which: AgentMessageKind.PlanUpdate })
            {
                run.Handoff.Ask();
            }
        });

        var result = await kit.Client().RunAsync(run, sink, Token);

        Assert.True(result.Status == AgentRunStatus.HandedOff, $"{result.Status}: {result.Error}");
        Assert.Equal("Nothing done yet.", result.Handoff?.Answer);
        string[] written = writtenFirst ? ["Also say second."] : [];
        Assert.Equal(written, sink.Of<MessageSent>().Where(sent => sent.Which == AgentMessageKind.PlanUpdate).Select(sent => sent.Text));
        run.Messages.Close();
        Assert.Equal(["Also say second."], run.Messages.Untaken.Select(message => message.Text));
    }

    /// <summary>
    /// A message posted as a launch's handoff is answered - after the launch had its outcome and gave back what it took,
    /// before its end - is never taken by that launch: it waits for the run's next launch, and the run's end names it
    /// untaken. Red where the launch takes past giving back (AgentMessageTaking.TryTake), the message passed by.
    /// </summary>
    [Fact]
    public async Task AMessagePostedAsTheHandoffIsAnswered_IsNeverTakenByTheEndedLaunch()
    {
        using var kit = new Kit();
        kit.Script([new JsonObject { ["hang"] = true }, new JsonObject { ["text"] = "Nothing done yet." }]);
        var run = kit.Run();
        var posted = new List<bool>();
        var sink = new Sink(@event =>
        {
            if (@event is TurnStarted { Turn: 1 })
            {
                run.Handoff.Ask();
            }
            else if (@event is HandoffAnswered)
            {
                posted.Add(run.Messages.Post("Also say second.", "u1"));
            }
        });

        var result = await kit.Client().RunAsync(run, sink, Token);

        Assert.True(result.Status == AgentRunStatus.HandedOff, $"{result.Status}: {result.Error}");
        Assert.Equal([true], posted);
        Assert.DoesNotContain(sink.Of<MessageSent>(), sent => sent.Which == AgentMessageKind.PlanUpdate);
        run.Messages.Close();
        Assert.Equal([new AgentMessage("Also say second.", "u1")], run.Messages.Untaken);
    }

    /// <summary>
    /// A message posted while a launch's turn runs on a key Claude Code then reports invalid - written at once, and waiting
    /// for a turn of its own as that turn's result is read - is never waited for in the refused launch: the key's refusal
    /// ends the launch at that result, and what it took is given back, so the next key's launch, begun again with the step's
    /// prompt, takes the message first and its own turn answers it - one the failing turn took into itself too, for nothing
    /// of that launch's conversation goes on. Red where the launch waits for the written message's turn before it reads the
    /// refusal (ClaudeCodeClient's result, the stall bound then ending the step), or the walk of the keys begins the next
    /// key's launch without giving back what reached the refused one's agent (AgentRunResult.Reached, given back through
    /// AgentMessages.GiveBack).
    /// </summary>
    /// <param name="takenIn">Whether the failing turn takes the message into itself; else it holds it for a turn that never comes.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AMessagePostedMidAFailingTurn_ReachesTheNextKeysLaunch(bool takenIn)
    {
        using var kit = new Kit();

        // The failing turn ends only once it has read the message: taken into it, or held for a turn that never comes, so
        // the message is written, and waits, as the refused key's result is read.
        var failing = takenIn
            ? new JsonArray(new JsonObject { ["waitForMessage"] = true, ["error"] = "authentication_failed" })
            : new JsonArray(new JsonObject { ["slowUntilHeld"] = true, ["error"] = "authentication_failed" }, new JsonObject { ["untaken"] = true });
        kit.Script(new JsonObject
        {
            ["byKey"] = new JsonObject
            {
                ["sk-one"] = failing,
                ["sk-two"] = new JsonArray(new JsonObject { ["text"] = "served" }, new JsonObject { ["text"] = "second" }),
            },
        });
        var credential = new AgentCredential(AgentAuth.ApiKey, [new AgentKey("KEY_ONE", "sk-one"), new AgentKey("KEY_TWO", "sk-two")], "https://api.example");
        var run = kit.Run(credential: credential) with { Limits = new AgentLimits(30, 2.5m, null, StallHang) };
        var posted = new List<bool>();
        var sink = new Sink(@event =>
        {
            if (@event is TurnStarted && posted.Count == 0)
            {
                posted.Add(run.Messages.Post("Also say second.", "u1"));
            }
        });

        var result = await kit.Client().RunAsync(run, sink, Token);

        Assert.True(result.Status == AgentRunStatus.Completed, $"{result.Status}: {result.Error}");
        Assert.Equal([true], posted);
        Assert.Equal(("second", "KEY_ONE"), (result.FinalText, Assert.Single(result.KeysRefused)));
        Assert.Equal("Also say second.", kit.Launches()[1].Read.Where(line => line["type"]!.GetValue<string>() == "user").ElementAt(1)["message"]?["content"]?.GetValue<string>());
        run.Messages.Close();
        Assert.Empty(run.Messages.Untaken);
    }

    /// <summary>
    /// A message that reached the agent of a launch whose key is then refused, after the launch did work, is neither given
    /// back by the launch nor named untaken: no launch of another key follows inside the client, so the run ends on the
    /// refused key and hands on, on its result, what reached its agent, for the runner's walk to give back as the next
    /// entry's new conversation begins. Red where the launch's result leaves out what reached its agent
    /// (ClaudeCodeClient's outcome, AgentRunResult.Reached from AgentMessageTaking.Reached).
    /// </summary>
    [Fact]
    public async Task AMessageThatReachedTheAgentOfALaunchWhoseKeyIsRefusedAfterWork_IsHandedOnByTheResult_NeverUntaken()
    {
        using var kit = new Kit();
        kit.Script(new JsonObject
        {
            ["byKey"] = new JsonObject
            {
                ["sk-one"] = new JsonArray(new JsonObject { ["text"] = "working" }, new JsonObject { ["error"] = "authentication_failed" }),
                ["sk-two"] = new JsonArray(new JsonObject { ["text"] = "served" }),
            },
        });
        var credential = new AgentCredential(AgentAuth.ApiKey, [new AgentKey("KEY_ONE", "sk-one"), new AgentKey("KEY_TWO", "sk-two")], "https://api.example");
        var run = kit.Run(credential: credential);
        var posted = new List<bool>();
        var sink = new Sink(@event =>
        {
            if (@event is TurnStarted && posted.Count == 0)
            {
                posted.Add(run.Messages.Post("Also say second.", "u1"));
            }
        });

        var result = await kit.Client().RunAsync(run, sink, Token);

        Assert.Equal(
            (AgentRunStatus.Failed, "Claude Code reported the key KEY_ONE invalid: Invalid API key · Fix external API key"),
            (result.Status, result.Error));
        Assert.Equal([true], posted);
        Assert.Equal("KEY_ONE", Assert.Single(result.KeysRefused));
        _ = Assert.Single(kit.Launches());
        Assert.Equal([new AgentMessage("Also say second.", "u1")], result.Reached);
        run.Messages.Close();
        Assert.Empty(run.Messages.Untaken);
    }

    /// <summary>
    /// A message posted as a launch's key is refused - after its turn's end was read - is never taken by that launch's end:
    /// the launch takes none once it has its outcome and gives back what it took unread, so the next key's launch takes it
    /// first and its own turn answers it. Red where the launch's pump goes on taking as it ends, the message passed by
    /// (ClaudeCodeClient's GiveBackUnsaid).
    /// </summary>
    [Fact]
    public async Task AMessagePostedAsALaunchsKeyIsRefused_IsTakenByTheNextKeysLaunch()
    {
        using var kit = new Kit();
        kit.Script(new JsonObject
        {
            ["byKey"] = new JsonObject
            {
                ["sk-one"] = new JsonArray(new JsonObject { ["error"] = "authentication_failed" }),
                ["sk-two"] = new JsonArray(new JsonObject { ["text"] = "served" }, new JsonObject { ["text"] = "second" }),
            },
        });
        var credential = new AgentCredential(AgentAuth.ApiKey, [new AgentKey("KEY_ONE", "sk-one"), new AgentKey("KEY_TWO", "sk-two")], "https://api.example");
        var run = kit.Run(credential: credential);
        var posted = new List<bool>();
        var sink = new Sink(@event =>
        {
            if (@event is UsageReported && posted.Count == 0)
            {
                posted.Add(run.Messages.Post("Also say second."));
            }
        });

        var result = await kit.Client().RunAsync(run, sink, Token);

        Assert.True(result.Status == AgentRunStatus.Completed, $"{result.Status}: {result.Error}");
        Assert.Equal([true], posted);
        Assert.Equal(("second", "KEY_ONE"), (result.FinalText, Assert.Single(result.KeysRefused)));
        Assert.Equal("Also say second.", kit.Launches()[1].Read.Where(line => line["type"]!.GetValue<string>() == "user").ElementAt(1)["message"]?["content"]?.GetValue<string>());
        run.Messages.Close();
        Assert.Empty(run.Messages.Untaken);
    }

    /// <summary>
    /// A handoff asked before the launch took its prompt asks the agent at once: the interrupt drops the prompt, no turn's
    /// end is waited for, and the agent's answer is the handoff.
    /// </summary>
    [Fact]
    public async Task AHandoffAskedBeforeTheLaunchTookItsPrompt_AsksTheAgentAtOnce()
    {
        using var kit = new Kit();
        kit.Script([new JsonObject { ["untaken"] = true, ["initAhead"] = true }, new JsonObject { ["text"] = "Nothing done yet." }]);
        var run = kit.Run();
        run.Handoff.Ask();
        var sink = new Sink();

        var result = await kit.Client().RunAsync(run, sink, Token);

        Assert.Equal(AgentRunStatus.HandedOff, result.Status);
        Assert.Equal("Nothing done yet.", result.Handoff?.Answer);
        Assert.Equal(1, result.Turns);
    }

    /// <summary>
    /// A message Claude Code had taken for its turn as the interrupt came - named in neither of the receipt's lists - is
    /// waited for: the agent is asked once that turn, cut, ends, and the answer is the question's turn, not the late one's.
    /// </summary>
    [Fact]
    public async Task AMessageTheInterruptDidNotDrop_IsWaitedFor_AndTheAnswerIsTheQuestions()
    {
        using var kit = new Kit();
        kit.Script([new JsonObject { ["takenLate"] = true, ["initAhead"] = true }, new JsonObject { ["text"] = "Nothing done yet." }]);
        var run = kit.Run();
        run.Handoff.Ask();
        var sink = new Sink();

        var result = await kit.Client().RunAsync(run, sink, Token);

        Assert.True(result.Status == AgentRunStatus.HandedOff, $"{result.Status}: {result.Error}");
        Assert.Equal("Nothing done yet.", result.Handoff?.Answer);

        // The late exchange ran, cut as it began with nothing answered: the one answer of the model's is the question's.
        Assert.Equal((1, 2), (result.Turns, sink.Of<TurnStarted>().Count));
    }

    /// <summary>
    /// A message taken late is waited for though the receipt came while a turn ran, and only the messages the receipt
    /// names are dropped - an id it names that the engine never gave is no message of the engine's: the turn the interrupt
    /// cut ends, the late turn begins and is cut, and only then is the agent asked.
    /// </summary>
    [Fact]
    public async Task AMessageTakenLate_IsWaitedFor_ThoughTheReceiptCameWhileATurnRan()
    {
        using var kit = new Kit();

        // The third message is dropped, so the question is the third entry's.
        kit.Script(
        [
            new JsonObject { ["hang"] = true, ["receiptAlsoNames"] = new JsonArray("a-message-no-host-wrote") },
            new JsonObject { ["takenLate"] = true },
            new JsonObject { ["text"] = "Nothing done yet." },
        ]);
        var run = kit.Run();
        var posted = 0;
        var sink = new Sink(@event =>
        {
            if (@event is TurnStarted { Turn: 1 })
            {
                run.Messages.Post("Also say second.");
                run.Messages.Post("Also say third.");
            }
            else if (@event is MessageSent { Which: AgentMessageKind.PlanUpdate } && ++posted == 2)
            {
                run.Handoff.Ask();
            }
        });

        var result = await kit.Client().RunAsync(run, sink, Token);

        Assert.True(result.Status == AgentRunStatus.HandedOff, $"{result.Status}: {result.Error}");
        Assert.Equal("Nothing done yet.", result.Handoff?.Answer);

        // Three exchanges ran - the cut one, the late one, the question - and the model answered the question alone.
        Assert.Equal((1, 3), (result.Turns, sink.Of<TurnStarted>().Count));
    }

    /// <summary>
    /// A handoff asked before the launch said what it runs as interrupts it once it has, bounded from then, and exactly its
    /// bound's length: a launch slow to start is not taken for one that does not take the interrupt; one that takes it just
    /// short of the bound's end is asked for its handoff, and one that has not taken it at its end ends the handoff there -
    /// not only when the handoff's own bound does. The test holds the clock, and moves it once what comes before is known.
    /// </summary>
    /// <param name="taken">Whether the launch takes the interrupt just short of the bound's end; else it never does.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnInterruptAskedBeforeTheInit_IsWrittenOnceItWasRead_AndBoundedFromThen(bool taken)
    {
        using var kit = new Kit();
        var (answer, take) = (kit.Temp.Combine("answer-initialize"), kit.Temp.Combine("take-the-interrupt"));
        kit.Script([new JsonObject { ["initializeOnceFile"] = answer, ["hang"] = true, ["interruptOnceFile"] = take }, new JsonObject { ["text"] = "Nothing done yet." }]);
        var clock = new TimerClock();
        kit.Clock = clock;
        var run = kit.Run() with { Handoff = new AgentHandoffSignal(TimeSpan.FromHours(1)) };
        run.Handoff.Ask();
        var steps = new Reaching();
        var running = kit.Client().RunAsync(run, new Sink(steps.Told), Token);

        // The launch answers nothing, and the wait for it is told: the loop, which tells it, was asked for the handoff before.
        // Time past the interrupt's bound ends nothing, for it was not written.
        await Reaching.Before(running, clock.WaitingAsync(2));
        await clock.AdvanceAsync(DssHarness.Core.Waiting.Waits.SaidEvery);
        await steps.UntilAsync(running, @event => @event is Notice);
        await clock.AdvanceAsync(ClaudeCodeClient.InterruptBound * 2);
        File.WriteAllText(answer, "go");
        await Reaching.Before(running, clock.WaitingAsync(ClaudeCodeClient.InterruptBound));
        await clock.AdvanceAsync(ClaudeCodeClient.InterruptBound - JustShort);
        await Reaching.Before(running, clock.WaitingAsync(ClaudeCodeClient.InterruptBound));

        if (taken)
        {
            File.WriteAllText(take, "go");
            await steps.UntilAsync(running, @event => @event is MessageSent { Which: AgentMessageKind.HandoffQuestion });
        }

        await clock.AdvanceAsync(JustShort);

        // The bound has passed where the launch had not taken it: that is what it is let to do now, to end by itself.
        File.WriteAllText(take, "go");
        var result = await running;

        Assert.True(result.Status == AgentRunStatus.HandedOff, $"{result.Status}: {result.Error}");
        Assert.Equal(
            taken ? ("Nothing done yet.", null) : (null, $"the agent did not take the interrupt within {ClaudeCodeClient.InterruptBound.TotalSeconds:0} s"),
            (result.Handoff?.Answer, result.Handoff?.WhyNone));
    }

    /// <summary>A handoff asked of a launch that never says what it runs as ends at the handoff's own bound, no interrupt written.</summary>
    [Fact]
    public async Task AHandoffAskedOfALaunchThatNeverSaysItsInit_EndsAtItsBound()
    {
        using var kit = new Kit();
        kit.Script([new JsonObject { ["untaken"] = true }]);
        var clock = new TimerClock();
        kit.Clock = clock;
        var bound = TimeSpan.FromHours(1);
        var run = kit.Run() with { Handoff = new AgentHandoffSignal(bound) };
        run.Handoff.Ask();
        var running = kit.Client().RunAsync(run, new Sink(), Token);

        await Reaching.Before(running, clock.WaitingAsync(bound));
        await clock.AdvanceAsync(bound);
        var result = await running;

        Assert.Equal((AgentRunStatus.HandedOff, AgentHandoffSignal.BoundPassed), (result.Status, result.Handoff?.WhyNone));
        Assert.DoesNotContain(Control(kit), line => line["request"]?["subtype"]?.GetValue<string>() == "interrupt");
    }

    /// <summary>A person's interrupt ends a one shot whose launch has not said what it runs as at once: nothing of it began, and it may never start.</summary>
    [Fact]
    public async Task AnInterruptOfAOneShotBeforeItsInit_EndsItAtOnce()
    {
        using var kit = new Kit();
        kit.Script([new JsonObject { ["untaken"] = true }]);
        kit.Clock = new TimerClock();
        var run = kit.Run() with { Interrupt = new AgentTurnInterrupt() };
        run.Interrupt.Interrupt();

        // The clock is the test's and never moves: no bound ends it.
        var result = await kit.Client().RunAsync(run, new Sink(), Token).WaitAsync(TestBound.Hang, Token);

        Assert.Equal((AgentRunStatus.Cancelled, ClaudeCodeClient.TurnCut), (result.Status, result.Error));
        Assert.DoesNotContain(Control(kit), line => line["request"]?["subtype"]?.GetValue<string>() == "interrupt");
    }

    /// <summary>
    /// A person's interrupt of a chat's launch that never says what it runs as ends that launch an interrupt's bound after it was asked, and not
    /// before: the messages it found are dropped and said so, and one typed since is not counted, so the chat sends it on.
    /// </summary>
    [Fact]
    public async Task AnInterruptOfAChatWhoseLaunchNeverSaysItsInit_EndsTheLaunchAtItsBound()
    {
        using var kit = new Kit();
        kit.Script([new JsonObject { ["untaken"] = true }]);
        var clock = new TimerClock();
        kit.Clock = clock;
        var run = kit.Run() with { Chat = true, Interrupt = new AgentTurnInterrupt() };
        var steps = new Reaching();
        var sink = new Sink(steps.Told);
        run.Messages.Post("typed ahead");
        var running = kit.Client().RunAsync(run, sink, Token);
        run.Interrupt.Interrupt();
        await steps.UntilAsync(running, @event => @event is Notice);
        await Reaching.Before(running, clock.WaitingAsync(ClaudeCodeClient.InterruptBound).WaitAsync(TestBound.Hang, Token));
        run.Messages.Post("typed since");
        await clock.AdvanceAsync(ClaudeCodeClient.InterruptBound - JustShort);
        Assert.False(running.IsCompleted);
        await clock.AdvanceAsync(JustShort);
        var result = await running.WaitAsync(TestBound.Hang, Token);

        Assert.Equal(AgentRunStatus.Cancelled, result.Status);
        Assert.Contains($"had not started within {ClaudeCodeClient.InterruptBound.TotalSeconds:0} s", result.Error, StringComparison.Ordinal);
        Assert.Equal((2, 2), (Assert.Single(sink.Of<MessagesDropped>()).Count, result.MessagesAnswered));
    }

    /// <summary>A name of Claude Code's that says only where a program is - Git's bash - reaches the launch from the tool's environment.</summary>
    [Fact]
    public async Task TheGitBashPath_ReachesTheLaunch()
    {
        using var kit = new Kit();
        kit.Script([new JsonObject()]);
        kit.Own["CLAUDE_CODE_GIT_BASH_PATH"] = @"C:\Program Files\Git\bin\bash.exe";
        kit.Own["CLAUDE_CODE_ENTRYPOINT"] = "claude-desktop";

        await kit.Client().RunAsync(kit.Run(), new Sink(), Token);

        var seen = Assert.Single(kit.Launches()).Environment;
        Assert.Equal(@"C:\Program Files\Git\bin\bash.exe", seen["CLAUDE_CODE_GIT_BASH_PATH"]);
        Assert.False(seen.ContainsKey("CLAUDE_CODE_ENTRYPOINT"));
    }

    /// <summary>A settings file an editor saved with a byte-order mark reads as its JSON: what it would give a launch is refused all the same.</summary>
    [Fact]
    public async Task TheUsersSettings_WithAByteOrderMark_ReadAsTheirJson()
    {
        using var kit = new Kit();
        kit.Script([new JsonObject()]);
        File.WriteAllText(Path.Combine(kit.ClaudeDirectory, ClaudeUserSettings.FileName), """{"env":{"ANTHROPIC_API_KEY":"sk"}}""", new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: true));

        var result = await kit.Client().RunAsync(kit.Run(), new Sink(), Token);

        Assert.Equal(AgentRunStatus.NotStarted, result.Status);
        Assert.Contains("sets ANTHROPIC_API_KEY in its env", result.Error, StringComparison.Ordinal);
    }

    /// <summary>
    /// What a turn the handoff cut said of itself - a decline - is that turn's: the handoff turn after it answers, and the
    /// run ends <see cref="AgentRunStatus.HandedOff"/> with the answer.
    /// </summary>
    [Fact]
    public async Task ADeclineInTheTurnAHandoffCut_IsThatTurns_AndTheHandoffTurnAnswers()
    {
        using var kit = new Kit();
        kit.Script([new JsonObject { ["declined"] = "cyber", ["hang"] = true }, new JsonObject { ["text"] = "Stopped before any change." }]);
        var run = kit.Run();
        var sink = new Sink(@event =>
        {
            if (@event is TurnStarted)
            {
                run.Handoff.Ask();
            }
        });

        var result = await kit.Client().RunAsync(run, sink, Token);

        Assert.Equal(AgentRunStatus.HandedOff, result.Status);
        Assert.Equal("Stopped before any change.", result.Handoff?.Answer);
    }

    /// <summary>
    /// A launch that does what nothing decided in the handoff turn fails the step, and the handoff it did not give is
    /// said: every route out of a handoff says whether an answer came.
    /// </summary>
    [Fact]
    public async Task ACallRunUnasked_InTheHandoffTurn_FailsTheStep_AndSaysNoHandoffCame()
    {
        using var kit = new Kit();
        kit.Script(
        [
            new JsonObject { ["hang"] = true },
            new JsonObject { ["calls"] = new JsonArray(new JsonObject { ["tool"] = ViewFile, ["input"] = new JsonObject { ["path"] = "a.txt" }, ["unasked"] = true }) },
        ]);
        var run = kit.Run();
        var sink = new Sink(@event =>
        {
            if (@event is TurnStarted)
            {
                run.Handoff.Ask();
            }
        });

        var result = await kit.Client().RunAsync(run, sink, Token);

        Assert.Equal(AgentRunStatus.Failed, result.Status);
        Assert.Equal(new HandoffAnswered(false, result.Error), Assert.Single(sink.Of<HandoffAnswered>()));
    }

    /// <summary>
    /// A hard stop while a turn runs ends the launch whole - one that would not end by itself included - and comes back as
    /// a stop at once: nothing of the launch is waited on.
    /// </summary>
    [Fact]
    public async Task AStopMidTurn_EndsTheLaunchWhole_AndComesBackAsAStop()
    {
        using var kit = new Kit();
        kit.Script([new JsonObject { ["hang"] = true, ["ignoreEof"] = true }]);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var sink = new Sink(@event =>
        {
            if (@event is TurnStarted)
            {
                _ = stop.CancelAsync();
            }
        });

        // A launch is waited on to end by itself for as long as it takes, and this one never ends by itself: one that came
        // back in a minute was ended whole.
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => kit.Client().RunAsync(kit.Run(), sink, stop.Token).WaitAsync(TestBound.Hang, Token));

        Assert.Single(sink.Of<TurnStarted>());
        Assert.Empty(sink.Of<TurnFinished>());
    }

    /// <summary>
    /// A hard stop while a turn runs, through the runner, is recorded as the run stopped: its stream's end and
    /// <c>result.json</c> say <see cref="AgentRunStatus.Cancelled"/> and <see cref="AgentRunner.StoppedError"/>, whatever
    /// the launch's own end raised.
    /// </summary>
    [Fact]
    public async Task AStopMidTurn_ThroughTheRunner_IsRecordedAsTheRunStopped()
    {
        using var kit = new Kit();
        kit.Script([new JsonObject { ["hang"] = true, ["ignoreEof"] = true }]);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var sink = new Sink(@event =>
        {
            if (@event is TurnStarted)
            {
                _ = stop.CancelAsync();
            }
        });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => kit.StepRunner().RunAsync(kit.Step(), sink, stop.Token).WaitAsync(TestBound.Hang, Token));

        var result = JsonSerializer.Deserialize<AgentRunResult>(File.ReadAllText(Path.Combine(kit.StepDirectory, AgentRunner.ResultFileName)), JsonStateFile.Options)!;
        Assert.Equal((AgentRunStatus.Cancelled, AgentRunner.StoppedError), (result.Status, result.Error));
        Assert.Null(result.Problem());
        Assert.Equal(new RunFinished(AgentRunStatus.Cancelled, AgentRunner.StoppedError) { At = sink.Events[^1].At, Seq = sink.Events[^1].Seq }, sink.Events[^1]);
    }

    /// <summary>
    /// A launch is contained and records its session under its step while it runs - on Linux and macOS, where a session
    /// would outlive the engine that started it - so a killed engine's launch is ended by the next command; the record is
    /// taken back once the launch has ended.
    /// </summary>
    [Fact]
    public async Task ALaunch_IsContained_AndRecordsItsSessionUnderItsStep()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "a contained child there is held in a job that ends with its starter and nothing is recorded, which ChildSessionsTests.AContainedChild_IsRecordedOnlyWhereItsSessionWouldOutliveItsStarter holds; that a launch asks to be contained with its record under its step, ALaunchsRequest_IsContained_WithItsSessionRecordedUnderItsStep holds everywhere.");

        using var kit = new Kit();
        kit.Script([new JsonObject { ["hang"] = true }, new JsonObject { ["text"] = "Nothing done yet." }]);
        var run = kit.Run();
        var children = OrchestratorLayout.ChildrenDirectory(kit.StepDirectory);
        string[] whileItRan = [];
        var recorded = string.Empty;
        var sink = new Sink(@event =>
        {
            if (@event is TurnStarted { Turn: 1 })
            {
                // Read while the launch runs: the record is taken back once it has ended.
                whileItRan = [.. Directory.GetFiles(children).Order(StringComparer.Ordinal)];
                recorded = whileItRan.Length > 0 ? File.ReadAllText(whileItRan[0]) : string.Empty;
                run.Handoff.Ask();
            }
        });

        var result = await kit.Client().RunAsync(run, sink, Token);

        Assert.Equal(AgentRunStatus.HandedOff, result.Status);
        Assert.NotEmpty(whileItRan);

        var record = JsonNode.Parse(recorded)!;
        var session = record["session"]!.GetValue<int>();

        // The record, and its owner's system in the file beside it.
        var placed = OrchestratorLayout.ChildFile(kit.StepDirectory, session);
        Assert.Equal([placed, DssHarness.Core.Execution.RecordedSystems.FileOf(placed)], whileItRan);
        Assert.Equal((TestHost.AssemblyProgram, Environment.ProcessId), (record["program"]!.GetValue<string>(), record["owner"]!["processId"]!.GetValue<int>()));
        Assert.Empty(Directory.GetFiles(children));
    }

    /// <summary>
    /// A launch whose run was given no isolation for Claude Code's own process - on a machine with none - starts that process
    /// with none, where it reads its login and key: no shell of Claude Code's own and no file tool is given
    /// (<c>--tools ""</c>), every file the agent reads or writes the runtime's, served by the engine's tool server, and no
    /// agent runs a command. Nothing hands a command over - no shell prefix, no isolation file, no receipts, no temporary
    /// directory of the launch's - the client says nothing, the launch's own notice said where it started, and Claude
    /// Code's own sandbox is left to the user's settings, for it has no shell to hold.
    /// </summary>
    [Fact]
    public async Task ALaunchGivenNoIsolation_StartsClaudeCodeWithNone_GivenNoShellOrFileOfItsOwn()
    {
        using var kit = new Kit();
        kit.Script([new JsonObject()]);
        var sink = new Sink();

        var result = await kit.Client().RunAsync(kit.Run() with { Isolation = new DssHarness.Core.Agents.Isolation.LaunchIsolation("required", null, "this machine has none", "install one").ForClaudeCode }, sink, Token);

        var request = Assert.Single(kit.Runner.Requests);
        var settings = JsonNode.Parse(File.ReadAllText(Path.Combine(kit.StepDirectory, ClaudeLaunch.SettingsFileName)))!;

        Assert.Equal(AgentRunStatus.Completed, result.Status);
        Assert.Null(request.Isolation);
        Assert.True(request.Contained);
        Assert.Equal(string.Empty, Value(request.Arguments, "--tools"));
        Assert.Equal(Given, settings["permissions"]!["ask"]!.AsArray().Select(rule => rule!.GetValue<string>()));

        foreach (var name in new[] { "CLAUDE_CODE_SHELL_PREFIX", "DSSHARNESS_ISOLATED_SHELL", "CLAUDE_CODE_SHELL", "CLAUDE_CODE_TMPDIR" })
        {
            Assert.False(request.Environment.ContainsKey(name), name);
            Assert.Null(settings["env"]![name]);
        }

        Assert.Null(settings["sandbox"]);
        Assert.False(File.Exists(Path.Combine(kit.StepDirectory, "claude-isolation.json")));
        Assert.False(Directory.Exists(Path.Combine(kit.StepDirectory, "claude-receipts")));
        Assert.False(Directory.Exists(Path.Combine(kit.StepDirectory, "claude-tmp")));
        Assert.Empty(sink.Of<Notice>());
        Assert.False(File.Exists(Path.Combine(kit.ClaudeDirectory, ".claude.json")), "a launch with no isolation makes nothing of Claude Code's own");
    }

    /// <summary>
    /// Under every mechanism - bubblewrap's layer, macOS's sandbox, and MXC's container, which gives the child a temporary
    /// directory of its own - a launch runs Claude Code's own process inside its one profile, its own sandbox off, saying
    /// nothing and handing it no command: no prefix, no isolation file, the files the agent reads and writes the runtime's
    /// as on every machine. Where Claude Code never ran, its own directory and the file it keeps its state in are made
    /// first - the file holding no state - and its own temporary directory, which the profile names in the run's temp,
    /// with them, for inside it could make none of them.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UnderEveryMechanism_ALaunchRunsClaudeCodeInsideItsProfile_MakingWhatItCannotMakeInside(bool ownTemp)
    {
        using var kit = new Kit();
        kit.Script([new JsonObject()]);
        var mechanism = new PassThroughMechanism { OwnTemp = ownTemp };
        var claudeTemp = Path.Combine(kit.Temp.Path, "the-run", DssHarness.Core.Repository.HarnessLayout.OrchestratorTempDirectoryName, "a1b2c3d4e5f6-" + DssHarness.Core.Agents.Isolation.AgentIsolation.ClaudeCodeTempDirectory);
        var profile = new DssHarness.Core.Processes.IsolationProfile([], [new DssHarness.Core.Processes.IsolatedWrite(kit.ClaudeDirectory, Directory: true, Writable: true)]) { Temp = claudeTemp };
        Directory.Delete(kit.ClaudeDirectory);
        var sink = new Sink();

        var result = await kit.Client().RunAsync(kit.Run() with { Isolation = new DssHarness.Core.Agents.Isolation.LaunchIsolation("required", mechanism, null, null) { ClaudeCode = profile }.ForClaudeCode }, sink, Token);

        var request = Assert.Single(kit.Runner.Requests);
        var settings = JsonNode.Parse(File.ReadAllText(Path.Combine(kit.StepDirectory, ClaudeLaunch.SettingsFileName)))!;

        Assert.Equal(AgentRunStatus.Completed, result.Status);
        Assert.Equal((mechanism, profile), (request.Isolation!.Mechanism, request.Isolation.Profile));
        Assert.Equal("""{"enabled":false}""", settings["sandbox"]!.ToJsonString());
        Assert.Equal(string.Empty, Value(request.Arguments, "--tools"));
        Assert.False(request.Environment.ContainsKey("CLAUDE_CODE_SHELL_PREFIX"));
        Assert.Null(settings["env"]!["CLAUDE_CODE_SHELL_PREFIX"]);
        Assert.False(File.Exists(Path.Combine(kit.StepDirectory, "claude-isolation.json")));
        Assert.Equal("{}\n", File.ReadAllText(Path.Combine(kit.ClaudeDirectory, ".claude.json")));
        Assert.True(Directory.Exists(claudeTemp), "Claude Code's own temporary directory is made where its profile names it, in the run's temp");
        Assert.False(Directory.Exists(Path.Combine(kit.StepDirectory, DssHarness.Core.Agents.Isolation.AgentIsolation.ClaudeCodeTempDirectory)), "nothing of a temporary directory is made in the launch's own records");
        Assert.Empty(sink.Of<Notice>());
    }

    /// <summary>
    /// A launch asks, on every system, to be contained with its session recorded under its own step: the record its request
    /// carries, once placed, is the step's own - its owner's system in the file beside it (RecordedSystems), never in it -
    /// and both are taken back at the launch's end. Where the runner writes one - Linux
    /// and macOS, not Windows - ALaunch_IsContained_AndRecordsItsSessionUnderItsStep holds it for a launch that runs.
    /// </summary>
    [Fact]
    public async Task ALaunchsRequest_IsContained_WithItsSessionRecordedUnderItsStep()
    {
        using var kit = new Kit();
        kit.Script([new JsonObject()]);

        await kit.Client().RunAsync(kit.Run(), new Sink(), Token);

        var request = Assert.Single(kit.Runner.Requests);
        Assert.True(request.Contained, "the launch was not asked to be contained");

        var children = OrchestratorLayout.ChildrenDirectory(kit.StepDirectory);
        var record = request.SessionRecord!;
        record.Placed(Environment.ProcessId, started: null, TestHost.AssemblyProgram, group: false);

        var placed = OrchestratorLayout.ChildFile(kit.StepDirectory, Environment.ProcessId);

        Assert.Equal([placed, DssHarness.Core.Execution.RecordedSystems.FileOf(placed)], Directory.GetFiles(children).Order(StringComparer.Ordinal));

        record.Ended();

        Assert.Empty(Directory.GetFiles(children));
    }

    /// <summary>
    /// A launch that does not end once its input is closed after its answer is waited on to its own end, however long that
    /// takes: no time of the client's own ends it, the step is told it still waits once the wait has lasted past
    /// <see cref="DssHarness.Core.Waiting.Waits.SaidEvery"/>, and the launch ends by itself, the step keeping its answer.
    /// The client's own clock moves only as the test moves it. Red with a bound of the client's own on a launch's end (the
    /// 5 s that was): six minutes pass it, and the launch is ended whole before anything is told.
    /// </summary>
    [Fact]
    public async Task ALaunchThatOutlivesItsAnswer_IsWaitedOnToItsOwnEnd_ToldWhileItLasts()
    {
        using var kit = new Kit();
        var release = kit.Temp.Combine("release-the-end");
        kit.Script([new JsonObject { ["exitOnceFile"] = release, ["text"] = "done" }]);
        var clock = new TimerClock();
        kit.Clock = clock;
        var answered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var told = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var sink = new Sink(@event =>
        {
            if (@event is TurnFinished)
            {
                answered.TrySetResult();
            }
            else if (@event is Notice)
            {
                told.TrySetResult();
            }
        });

        var running = kit.Client().RunAsync(kit.Run(), sink, Token);

        // The turn answered, the launch's input is closed and its end waited on, on the client's clock: six minutes of it
        // pass the first time a wait is told.
        await answered.Task.WaitAsync(Token);
        await clock.WaitingAsync().WaitAsync(Token);
        clock.Advance(TimeSpan.FromMinutes(6));
        await Task.WhenAny(told.Task, running).WaitAsync(Token);

        Assert.True(told.Task.IsCompleted, "the launch was ended before it was told to be waited on");
        Assert.False(running.IsCompleted, "the launch was ended while it was ending by itself");

        File.WriteAllText(release, "go");
        var result = await running;

        Assert.Equal((AgentRunStatus.Completed, "done"), (result.Status, result.FinalText));
        Assert.Equal("has waited 6m00s for claude fake to end once its input was closed", Assert.Single(sink.Of<Notice>()).Text);
    }

    /// <summary>
    /// The MCP setting holds one page: every launch is given a <c>MAX_MCP_OUTPUT_TOKENS</c> no smaller than a page of a
    /// tool's answer to a model - three times its characters, as JSON escapes and the answer's envelope may take them, a
    /// token never less than one character - in its environment and in its settings' env alike, so Claude Code never cuts
    /// an answer the engine paged. Red where the name is left to Claude Code's default, or set below one page.
    /// </summary>
    [Fact]
    public async Task TheMcpOutputSetting_HoldsOnePage()
    {
        using var kit = new Kit();
        kit.Script([new JsonObject()]);

        var result = await kit.Client().RunAsync(kit.Run(), new Sink(), Token);

        Assert.Equal(AgentRunStatus.Completed, result.Status);

        var env = JsonNode.Parse(File.ReadAllText(Path.Combine(kit.StepDirectory, ClaudeLaunch.SettingsFileName)))!["env"]!;
        var said = new[]
        {
            Assert.Single(kit.Runner.Requests).Environment.GetValueOrDefault("MAX_MCP_OUTPUT_TOKENS"),
            env["MAX_MCP_OUTPUT_TOKENS"]?.GetValue<string>(),
            Assert.Single(kit.Launches()).Environment.GetValueOrDefault("MAX_MCP_OUTPUT_TOKENS"),
        };

        foreach (var tokens in said)
        {
            Assert.True(int.TryParse(tokens, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var given), $"the launch was given no MAX_MCP_OUTPUT_TOKENS: '{tokens}'");
            Assert.True(given >= DssHarness.Core.Pages.PageRoom.ModelAnswer, $"{given} tokens hold less than one page of {DssHarness.Core.Pages.PageRoom.ModelAnswer} characters");
            Assert.Equal(3 * DssHarness.Core.Pages.PageRoom.ModelAnswer, given);
        }
    }

    /// <summary>
    /// The run's reporter is given the engine's tool server's tools that read inside its one root and no other, whatever
    /// capabilities its ground names, and none of Claude Code's own.
    /// </summary>
    [Fact]
    public async Task TheRunsReporter_IsGivenTheToolsThatReadAlone()
    {
        using var kit = new Kit();
        kit.Script([new JsonObject()]);
        var run = kit.Run() with { Ground = kit.Ground() with { Capabilities = AgentPolicyGround.EveryCapability, ReporterRoot = kit.WorkDirectory } };

        var result = await kit.Client().RunAsync(run, new Sink(), Token);

        Assert.Equal(AgentRunStatus.Completed, result.Status);
        Assert.Equal(string.Empty, Value(Assert.Single(kit.Launches()).Arguments, "--tools"));
        Assert.Equal(
            ["mcp__dssharness__find_files", "mcp__dssharness__read_result", "mcp__dssharness__search_files", ViewFile],
            JsonNode.Parse(File.ReadAllText(Path.Combine(kit.StepDirectory, ClaudeLaunch.SettingsFileName)))!["permissions"]!["ask"]!.AsArray().Select(rule => rule!.GetValue<string>()));
    }

    /// <summary>
    /// What the step says of what its agent may do and what it signs in with reaches the launch through the runner: the
    /// tools of its capabilities and no other - a call of another is denied by name - the key its credential gives under
    /// the name Claude Code reads, and none of the names it withholds, whatever the tool's own environment holds.
    /// </summary>
    [Fact]
    public async Task TheStepsCapabilitiesCredentialAndWithheldNames_ReachTheLaunch()
    {
        using var kit = new Kit();
        kit.Script([new JsonObject { ["calls"] = new JsonArray(new JsonObject { ["tool"] = "Bash", ["input"] = new JsonObject { ["command"] = "echo hi" } }) }]);
        kit.Own["ZAI_API_KEY"] = "zk-ambient";
        var step = kit.Step() with
        {
            Ground = kit.Ground() with { Capabilities = [AgentCapability.Read] },
            Credential = new AgentCredential(AgentAuth.ApiKey, [new AgentKey("WORK_KEY", "sk-work")]),
            Withheld = ["ZAI_API_KEY", "WORK_KEY"],
        };
        var sink = new Sink();

        var result = await kit.StepRunner().RunAsync(step, sink, Token);

        Assert.Equal(AgentRunStatus.Completed, result.Status);

        var launch = Assert.Single(kit.Launches());
        Assert.Equal(string.Empty, Value(launch.Arguments, "--tools"));

        var denied = Assert.Single(sink.Of<PermissionDenied>());
        Assert.Equal(
            ("Bash", ClaudeToolDecider.ToolsRule, $"'Bash' is no tool this agent was given; it was given: mcp__dssharness__find_files, mcp__dssharness__git_history, mcp__dssharness__harness_read, mcp__dssharness__read_result, mcp__dssharness__search_files, {ViewFile}"),
            (denied.Tool, denied.Rule, denied.Reason));

        Assert.Equal("sk-work", launch.Environment["ANTHROPIC_API_KEY"]);
        Assert.False(launch.Environment.ContainsKey("ZAI_API_KEY"), "a withheld name reached the launch");
        Assert.False(launch.Environment.ContainsKey("WORK_KEY"), "a withheld name reached the launch");
    }

    /// <summary>
    /// A key's value reaches no record of the step. With nothing to mask, the step's records name the key and never hold
    /// its value; with the step's mask, what the launch echoes of it - on its standard error, in a call's input, in its
    /// answer, and in the error its exit leaves - lands masked in every record: <c>claude-stderr.log</c>,
    /// <c>claude-control.jsonl</c>, <c>stream.jsonl</c> and the result - one JSON escapes, a '+', a quote and a backslash, and one of digits a call holds as a number, as any other.
    /// </summary>
    /// <param name="Key">The key's value.</param>
    [Theory]
    [InlineData("sk-ant-test-0123456789abcdef")]
    [InlineData("sk+ant&\"\\-0123456789abcdef")]
    [InlineData("4815162342108")]
    public async Task AKeysValue_ReachesNoRecordOfTheStep(string Key)
    {
        var credential = new AgentCredential(AgentAuth.ApiKey, [new AgentKey("WORK_KEY", Key)]);

        using (var bare = new Kit())
        {
            bare.Script([new JsonObject { ["calls"] = new JsonArray(new JsonObject { ["tool"] = ViewFile, ["input"] = new JsonObject { ["path"] = "a.txt" } }) }]);

            var result = await bare.StepRunner().RunAsync(bare.Step() with { Credential = credential, Withheld = ["WORK_KEY"] }, null, Token);

            Assert.Equal(AgentRunStatus.Completed, result.Status);
            Assert.Equal(Key, Assert.Single(bare.Launches()).Environment["ANTHROPIC_API_KEY"]);
            Assert.Contains("WORK_KEY", File.ReadAllText(Path.Combine(bare.StepDirectory, StoredStream.FileName)), StringComparison.Ordinal);
            Assert.Empty(Holding(bare.StepDirectory, Key));
        }

        using var kit = new Kit();
        kit.Script(
        [
            new JsonObject
            {
                ["stderr"] = $"warning: signing in with {Key}",
                ["calls"] = new JsonArray(new JsonObject { ["tool"] = ViewFile, ["input"] = new JsonObject { ["path"] = $"{Key}.txt", ["start_line"] = long.TryParse(Key, out var digits) ? digits : 1 } }),
                ["text"] = $"The key is {Key}.",
                ["exitAfter"] = 5,
            },
        ]);
        var mask = new ActionValues(new EnvironmentVariables(), new EnvironmentVariables { ["WORK_KEY"] = Key });

        var echoed = await kit.StepRunner().RunAsync(kit.Step() with { Mask = mask, Credential = credential, Withheld = ["WORK_KEY"] }, null, Token);

        Assert.Equal(AgentRunStatus.Failed, echoed.Status);
        Assert.Equal($"Claude Code ended before its turn's result, exit 5: warning: signing in with {ActionValues.Mask}", echoed.Error);

        foreach (var record in new[] { ClaudeLaunch.ErrorFileName, ClaudeLaunch.ControlFileName, StoredStream.FileName, AgentRunner.ResultFileName })
        {
            Assert.Contains(ActionValues.Mask, File.ReadAllText(Path.Combine(kit.StepDirectory, record)), StringComparison.Ordinal);
        }

        Assert.Contains($"The key is {ActionValues.Mask}.", File.ReadAllText(Path.Combine(kit.StepDirectory, StoredStream.FileName)), StringComparison.Ordinal);
        Assert.Contains($"{ActionValues.Mask}.txt", File.ReadAllText(Path.Combine(kit.StepDirectory, ClaudeLaunch.ControlFileName)), StringComparison.Ordinal);
        Assert.Empty(Holding(kit.StepDirectory, Key));
    }

    /// <summary>
    /// What a launch says on its standard error is kept a line to a line of <c>claude-stderr.log</c>, whatever the program
    /// wrote: a NUL in it, which no line of a log holds, is kept as a space, and a lone carriage return ends a line as a line
    /// feed does.
    /// </summary>
    [Theory]
    [InlineData("half a\0 line", "half a  line\n")]
    [InlineData("one\rtwo\0", "one\ntwo \n")]
    public async Task ANulOnALaunchsStandardError_IsKeptAsASpace(string said, string kept)
    {
        using var kit = new Kit();
        kit.Script([new JsonObject { ["stderr"] = said }]);

        var result = await kit.StepRunner().RunAsync(kit.Step(), null, Token);

        Assert.Equal(AgentRunStatus.Completed, result.Status);
        Assert.Equal(kept, File.ReadAllText(Path.Combine(kit.StepDirectory, ClaudeLaunch.ErrorFileName)));
    }

    /// <summary>
    /// Every message a launch is told is masked as its system prompt is - the step's prompt among them - so the agent is
    /// never told a secret of the run's, and what the launch began with says the digest of the system prompt it was sent.
    /// </summary>
    [Fact]
    public async Task WhatALaunchIsTold_IsMaskedAsItsSystemPromptIs()
    {
        using var kit = new Kit();
        kit.Script([new JsonObject()]);
        var sink = new Sink();

        var result = await kit.Client().RunAsync(kit.Run() with { Mask = new Masking("s3cret"), SystemPrompt = "be terse s3cret", UserPrompt = "do the work s3cret" }, sink, Token);

        Assert.Equal(AgentRunStatus.Completed, result.Status);
        var told = Assert.Single(kit.Launches()).Read.Where(line => line["type"]?.GetValue<string>() == "user").ToList();
        Assert.Equal(["do the work ***"], told.Select(line => line["message"]!["content"]!.GetValue<string>()));
        Assert.Equal("be terse ***", File.ReadAllText(Path.Combine(kit.StepDirectory, ClaudeLaunch.SystemFileName)));
        Assert.Equal(FileContentHash.Of(System.Text.Encoding.UTF8.GetBytes("be terse ***")), Assert.Single(sink.Of<SessionStarted>()).SystemPromptHash);
    }

    /// <summary>
    /// A handoff the agent never answers ends the run <see cref="AgentRunStatus.HandedOff"/> once the handoff's bound
    /// passes, saying so: a pause is never turned into a wait on an agent that does not answer. The bound is held on the
    /// test's clock, and passes once the agent was asked, however slow the machine.
    /// </summary>
    [Fact]
    public async Task AHandoffNeverAnswered_EndsHandedOffAtTheHandoffsBound()
    {
        using var kit = new Kit();
        kit.Script([new JsonObject { ["hang"] = true }, new JsonObject { ["hang"] = true }]);
        var bound = TimeSpan.FromHours(1);
        var clock = new TimerClock([bound]);
        kit.Clock = clock;
        var run = kit.Run() with { Handoff = new AgentHandoffSignal(bound) };
        var sink = new Sink(@event =>
        {
            if (@event is TurnStarted { Turn: 1 })
            {
                run.Handoff.Ask();
            }
            else if (@event is MessageSent { Which: AgentMessageKind.HandoffQuestion })
            {
                clock.Advance(bound);
            }
        });

        var result = await kit.Client().RunAsync(run, sink, Token);

        const string Why = "the bound passed before the agent answered";
        Assert.Equal((AgentRunStatus.HandedOff, new AgentHandoff(WhyNone: Why)), (result.Status, result.Handoff));
        Assert.Equal(new HandoffAnswered(false, Why), Assert.Single(sink.Of<HandoffAnswered>()));
        Assert.Single(sink.Of<MessageSent>(), message => message.Which == AgentMessageKind.HandoffQuestion);
    }

    /// <summary>
    /// An interrupt the launch refuses ends the run <see cref="AgentRunStatus.HandedOff"/> at once, saying what it
    /// answered: the agent is not asked in a turn that was never cut.
    /// </summary>
    [Fact]
    public async Task AnInterruptRefused_EndsHandedOff_SayingSo()
    {
        using var kit = new Kit();
        kit.Script([new JsonObject { ["hang"] = true, ["refuseInterrupt"] = true }]);
        var run = kit.Run();
        var sink = new Sink(@event =>
        {
            if (@event is TurnStarted)
            {
                run.Handoff.Ask();
            }
        });

        var result = await kit.Client().RunAsync(run, sink, Token).WaitAsync(TestBound.Hang, Token);

        const string Why = "Claude Code refused the interrupt: no interrupt is taken here";
        Assert.Equal((AgentRunStatus.HandedOff, new AgentHandoff(WhyNone: Why)), (result.Status, result.Handoff));
        Assert.Equal(new HandoffAnswered(false, Why), Assert.Single(sink.Of<HandoffAnswered>()));
        Assert.DoesNotContain(sink.Of<MessageSent>(), message => message.Which == AgentMessageKind.HandoffQuestion);
    }

    /// <summary>
    /// A handoff turn that answers nothing is asked again, up to the most answers one asking may take, and then the run
    /// ends <see cref="AgentRunStatus.HandedOff"/> without one, saying how many: a pause is never turned into a loop.
    /// </summary>
    [Fact]
    public async Task AHandoffAnsweredEmpty_IsAskedAgainUpToItsMostAnswers_AndEndsWithoutOne()
    {
        using var kit = new Kit();
        kit.Script([new JsonObject { ["hang"] = true }, new JsonObject { ["text"] = string.Empty }, new JsonObject { ["text"] = string.Empty }]);
        var run = kit.Run() with { Handoff = new AgentHandoffSignal(TimeSpan.FromSeconds(60), MaxAnswers: 2) };
        var sink = new Sink(@event =>
        {
            if (@event is TurnStarted { Turn: 1 })
            {
                run.Handoff.Ask();
            }
        });

        var result = await kit.Client().RunAsync(run, sink, Token).WaitAsync(TestBound.Hang, Token);

        const string Why = "the agent gave no handoff in 2 answers";

        // The cut exchange answered nothing; each of the two questions' was one empty answer of the model's.
        Assert.Equal((AgentRunStatus.HandedOff, new AgentHandoff(WhyNone: Why), 2, 3), (result.Status, result.Handoff, result.Turns, sink.Of<TurnStarted>().Count));
        Assert.Equal(2, sink.Of<MessageSent>().Count(message => message.Which == AgentMessageKind.HandoffQuestion));
        Assert.Equal(new HandoffAnswered(false, Why), Assert.Single(sink.Of<HandoffAnswered>()));
    }

    /// <summary>
    /// A launch that ends while it is asked for its handoff ends the run <see cref="AgentRunStatus.HandedOff"/> at once,
    /// with no answer and why: nothing waits on a launch that has gone.
    /// </summary>
    [Fact]
    public async Task ALaunchThatEndsWhileAskedForItsHandoff_EndsHandedOff_SayingItHadEnded()
    {
        using var kit = new Kit();
        kit.Script([new JsonObject { ["hang"] = true }, new JsonObject { ["exit"] = 3 }]);
        var run = kit.Run();
        var sink = new Sink(@event =>
        {
            if (@event is TurnStarted { Turn: 1 })
            {
                run.Handoff.Ask();
            }
        });

        var result = await kit.Client().RunAsync(run, sink, Token).WaitAsync(TestBound.Hang, Token);

        const string Why = "the client had already ended";
        Assert.Equal((AgentRunStatus.HandedOff, new AgentHandoff(WhyNone: Why)), (result.Status, result.Handoff));
        Assert.Equal(new HandoffAnswered(false, Why), Assert.Single(sink.Of<HandoffAnswered>()));
    }

    /// <summary>
    /// What a launch's turns cost is its last result's running total, never their sum: two turns of one launch, the
    /// second reporting the launch's total as the first and the second's together, cost that total.
    /// </summary>
    [Fact]
    public async Task TwoTurnsOfOneLaunch_CostWhatItsLastResultSays()
    {
        using var kit = new Kit();
        kit.Script([new JsonObject { ["text"] = "first" }, new JsonObject { ["text"] = "second" }]);
        var run = kit.Run();
        run.Messages.Post("Also say second.");

        var result = await kit.Client().RunAsync(run, new Sink(), Token);

        Assert.Equal((AgentRunStatus.Completed, 2), (result.Status, result.Turns));
        Assert.Equal(new AgentCost(Reported: 0.02m), result.Usage?.Cost);
    }

    /// <summary>
    /// A run's turns are the model's answers, one response each, as on the API clients - never the engine's messages to
    /// the launch: one exchange whose model wrote a response in two lines that share its id, another response, two lines
    /// that name no id - each an answer of its own - and its text, with a message Claude Code wrote itself among them, took
    /// five turns, while the exchange's events still number one turn, whose end says the five it held.
    /// </summary>
    [Fact]
    public async Task ARunsTurns_AreTheModelsAnswers_EachResponseOnce_NeverTheEnginesMessages()
    {
        using var kit = new Kit();
        kit.Script(
        [
            new JsonObject
            {
                ["answers"] = new JsonArray(
                    new JsonArray("Reading the task,", " then the plan."),
                    new JsonArray("A second response."),
                    "A line that names no response.",
                    new JsonObject { ["synthetic"] = "Claude Code's own line." },
                    "Another that names none."),
                ["text"] = "Done.",
            },
        ]);
        var sink = new Sink();

        var result = await kit.Client().RunAsync(kit.Run(), sink, Token);

        Assert.True(result.Status == AgentRunStatus.Completed, $"{result.Status}: {result.Error}");
        Assert.Equal(("Done.", 5), (result.FinalText, result.Turns));
        Assert.Equal([1], sink.Of<TurnStarted>().Select(started => started.Turn));
        Assert.Equal([(1, (int?)5)], sink.Of<TurnFinished>().Select(finished => (finished.Turn, finished.Answers)));

        // Every line was told as the message it is, Claude Code's own among them: what is counted is not what is said.
        Assert.Equal(
            ["Reading the task,", " then the plan.", "A second response.", "A line that names no response.", "Claude Code's own line.", "Another that names none.", "Done."],
            sink.Of<AssistantMessage>().Select(message => message.Text));
    }

    /// <summary>
    /// A launch cut before its turn's result still counts what its model answered, as each answer came - in the run's
    /// result, in the run's end the stored stream says, and so in the step's measure, which reads the run's own count
    /// where no turn's end says those answers.
    /// </summary>
    [Fact]
    public async Task ALaunchCutBeforeItsTurnsResult_StillCountsWhatItAnswered_InItsResultAndItsStepsMeasure()
    {
        using var kit = new Kit();
        kit.Script([new JsonObject { ["answers"] = new JsonArray(new JsonArray("Reading,", " then writing."), "A line that names no response."), ["text"] = "Written.", ["exitAfter"] = 3 }]);
        var (providers, problems) = AgentProviders.Resolve(new DssHarness.Core.Configuration.HarnessConfig());
        Assert.Empty(problems);
        var measure = new DssHarness.Core.Orchestration.Flow.AgentRunSpend(providers!, Model);

        var result = await kit.StepRunner().RunAsync(kit.Step(), measure, Token);

        Assert.Equal(AgentRunStatus.Failed, result.Status);
        Assert.StartsWith("Claude Code ended before its turn's result, exit 3", result.Error, StringComparison.Ordinal);
        Assert.Equal((3, (int?)3), (result.Turns, measure.Account().Turns));

        // No turn's end said them: the run's end alone does.
        var stream = File.ReadAllLines(Path.Combine(kit.StepDirectory, StoredStream.FileName)).Select(line => JsonNode.Parse(line)!).ToList();
        Assert.DoesNotContain(stream, line => line["kind"]!.GetValue<string>() == "turnFinished");
        Assert.Equal(("runFinished", 3), (stream[^1]["kind"]!.GetValue<string>(), stream[^1]["turns"]!.GetValue<int>()));
    }

    /// <summary>
    /// A run the client cannot launch never began, saying why, and nothing is started: no model to name, no program, no
    /// policy to decide its calls by, and no value for the key its way of signing in takes.
    /// </summary>
    [Theory]
    [InlineData("model", AgentNotStartedBecause.ConfigurationWrong, "the step names no model, and its client is told the model by its id")]
    [InlineData("program", AgentNotStartedBecause.ProgramMissing, "no Claude Code program was found ready for this launch")]
    [InlineData("ground", AgentNotStartedBecause.ConfigurationWrong, "the step was given no policy to decide its calls by, and no call runs undecided")]
    [InlineData("keys", AgentNotStartedBecause.KeyMissing, "the run signs in with auth: apiKey, and the slot holds no value for it")]
    public async Task ARunTheClientCannotLaunch_NeverBegan_SayingWhy(string missing, AgentNotStartedBecause because, string why)
    {
        using var kit = new Kit();
        kit.Script([new JsonObject()]);
        var run = missing switch
        {
            "model" => kit.Run() with { Model = null },
            "program" => kit.Run() with { Program = null },
            "ground" => kit.Run() with { Ground = null },
            _ => kit.Run(credential: new AgentCredential(AgentAuth.ApiKey, [])),
        };

        var result = await kit.Client().RunAsync(run, new Sink(), Token);

        Assert.Equal((AgentRunStatus.NotStarted, because, $"client 'claude-code' was not started: {why}"), (result.Status, result.NotStartedBecause, result.Error));
        Assert.Empty(kit.Runner.Requests);
    }

    /// <summary>
    /// A turn of a step held to a schema that gives no answer of it is sent back as any answer that does not read is, and
    /// ends <see cref="AgentRunStatus.InvalidOutput"/> once its repairs are spent, saying it gave none.
    /// </summary>
    [Fact]
    public async Task ATurnThatGivesNoAnswerToItsSchema_IsSentBack_AndEndsInvalidOutput()
    {
        using var kit = new Kit();
        kit.Script([new JsonObject { ["answer"] = null }, new JsonObject { ["answer"] = null }, new JsonObject { ["answer"] = null }]);
        var sink = new Sink();

        var result = await kit.Client().RunAsync(kit.Run(new AgentOutput("o", Schema)), sink, Token);

        Assert.Equal(
            (AgentRunStatus.InvalidOutput, $"the answer did not read against its schema after 2 repairs: {StructuredOutputGate.NoObject}"),
            (result.Status, result.Error));
        Assert.Null(result.StructuredOutput);
        Assert.Equal(2, sink.Of<OutputRepair>().Count);
    }

    /// <summary>
    /// A launch that works before its init says what it runs as never started, and is ended at once - one that would not
    /// end by itself included: its tools and its credential were never held to the launch's, so nothing it did is taken.
    /// Its process ran all the same, and the client tells that it started, once.
    /// </summary>
    [Fact]
    public async Task ALaunchThatWorksBeforeItsInit_NeverStarted_AndIsEndedAtOnce()
    {
        using var kit = new Kit();
        kit.Script([new JsonObject { ["noInit"] = true, ["ignoreEof"] = true }]);
        var sink = new Sink();
        var started = 0;
        var run = kit.Run();
        run.Messages.Post("a hint", "n1", AgentMessageKind.Note);

        var result = await kit.Client().RunAsync(run with { ProcessStarted = () => Interlocked.Increment(ref started) }, sink, Token).WaitAsync(TestBound.Hang, Token);

        Assert.Equal((AgentRunStatus.NotStarted, AgentNotStartedBecause.ProgramMissing), (result.Status, result.NotStartedBecause));
        Assert.Equal(
            "client 'claude-code' was not started: claude began its work before its init said what it runs as, with a line of type 'user', its echo of a message it was given (claude-control.jsonl keeps it), so its tools and its credential were never held to this launch's: this tool runs Claude Code only as its host",
            result.Error);
        Assert.Empty(sink.Of<SessionStarted>());
        Assert.Empty(sink.Of<TurnStarted>());
        Assert.Equal(1, Volatile.Read(ref started));

        // The line that came too early is kept whole, last; and the note that waited was never written, nor said to be, and is the run's again.
        var early = Control(kit)[^1];
        Assert.Equal(("user", true, run.UserPrompt), (early["type"]!.GetValue<string>(), early["isReplay"]!.GetValue<bool>(), early["message"]!["content"]!.GetValue<string>()));
        Assert.Equal([AgentMessageKind.FirstPrompt], sink.Of<MessageSent>().Select(sent => sent.Which));
        Assert.Empty(sink.Of<MessageTaken>());
        run.Messages.Close();
        Assert.Equal(["n1"], run.Messages.Untaken.Select(message => message.Id));
    }

    /// <summary>
    /// Notes that wait as a launch starts are written once its init was read, in the order they came, and each is said to be sent only then: a
    /// Claude Code given them beside its prompt takes them up before it says what it runs as, which is refused.
    /// </summary>
    [Fact]
    public async Task NotesThatWaitAsTheLaunchStarts_AreWrittenInOrderOnceItsInitWasRead()
    {
        using var kit = new Kit();
        kit.Script([new JsonObject { ["echoesWaitingFirst"] = true }, new JsonObject(), new JsonObject { ["text"] = "with both" }]);
        var run = kit.Run();
        run.Messages.Post("a hint", "n1", AgentMessageKind.Note);
        run.Messages.Post("another", "n2", AgentMessageKind.Note);
        var sink = new Sink();

        var result = await kit.Client().RunAsync(run, sink, Token);

        Assert.True(result.Status == AgentRunStatus.Completed, $"{result.Status}: {result.Error}");
        Assert.Equal("with both", result.FinalText);
        Assert.Equal(
            ["sent ", "started", "sent n1", "sent n2"],
            sink.Events.Select(@event => @event switch { MessageSent sent => $"sent {sent.Id}", SessionStarted => "started", _ => null }).OfType<string>());
        Assert.Equal(["n1", "n2"], sink.Of<MessageTaken>().Select(taken => taken.Id));
    }

    /// <summary>
    /// What a person types and their interrupt, both before a chat's launch said what it runs as, are written once it has, in the order they
    /// came: the line typed is dropped by the interrupt and said so, and the turn is cut.
    /// </summary>
    [Fact]
    public async Task ALineTypedAndAnInterruptBeforeTheInit_AreWrittenInOrderOnceItWasRead()
    {
        using var kit = new Kit();
        var answer = kit.Temp.Combine("answer-initialize");
        kit.Script([new JsonObject { ["initializeOnceFile"] = answer, ["echoesWaitingFirst"] = true, ["hang"] = true }]);
        var run = kit.Run() with { Chat = true, Interrupt = new AgentTurnInterrupt() };
        var steps = new Reaching();
        var sink = new Sink(@event =>
        {
            steps.Told(@event);

            if (@event is TurnFinished)
            {
                run.Messages.Complete();
            }
        });
        run.Messages.Post("typed ahead");
        var running = kit.Client().RunAsync(run, sink, Token);

        // The loop has the interrupt, which it says, while the launch still answers nothing.
        run.Interrupt.Interrupt();
        await steps.UntilAsync(running, @event => @event is Notice);
        Assert.Equal([AgentMessageKind.FirstPrompt], sink.Of<MessageSent>().Select(sent => sent.Which));
        File.WriteAllText(answer, "go");
        var result = await running;

        Assert.True(result.Status == AgentRunStatus.Completed, $"{result.Status}: {result.Error}");
        Assert.Equal(
            ["sent", "started", "sent", "dropped", "ended"],
            sink.Events.Select(@event => @event switch { MessageSent => "sent", SessionStarted => "started", MessagesDropped => "dropped", TurnFinished => "ended", _ => null }).OfType<string>());
        Assert.Equal("typed ahead", sink.Of<MessageSent>()[1].Text);
        Assert.Equal(2, result.MessagesAnswered);
    }

    /// <summary>
    /// A session file a launch kept is removed however the launch ended - a hard stop among the ends - and said, once the
    /// launch has gone.
    /// </summary>
    [Fact]
    public async Task ASessionFileTheLaunchLeft_IsRemovedThoughTheRunWasStopped()
    {
        using var kit = new Kit();
        var config = kit.Temp.Combine("claude-config");
        kit.Script([new JsonObject { ["sessionFile"] = "proj", ["calls"] = new JsonArray(new JsonObject { ["tool"] = ViewFile, ["input"] = new JsonObject { ["path"] = "a.txt" } }), ["hang"] = true }]);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var sink = new Sink(@event =>
        {
            if (@event is ToolCallFinished)
            {
                _ = stop.CancelAsync();
            }
        });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => kit.Client().RunAsync(kit.Run(credential: new AgentCredential(AgentAuth.Login, [], ConfigDirectory: config)), sink, stop.Token).WaitAsync(TestBound.Hang, Token));

        var session = Value(Assert.Single(kit.Launches()).Arguments, "--session-id");
        var file = Path.Combine(config, "projects", "proj", session + ".jsonl");
        Assert.False(File.Exists(file), "the session file the launch kept is still there");
        var said = Assert.Single(sink.Of<Notice>());
        Assert.Equal(($"Claude Code kept a session file though told to keep none, and it was removed: '{file}'", false), (said.Text, said.SaysLeft));
    }

    /// <summary>
    /// A session file a launch kept that cannot be removed is said so, as something the launch left
    /// (<see cref="Notice.SaysLeft"/>), the launch's work standing.
    /// </summary>
    [Fact]
    public async Task ASessionFileTheLaunchLeftThatCannotBeRemoved_IsSaidAsLeft()
    {
        using var kit = new Kit();
        var config = kit.Temp.Combine("claude-config");
        kit.Script([new JsonObject { ["sessionFile"] = "proj" }]);
        kit.FileSystem = new UnremovableUnder(kit.Harness.FileSystem, config);
        var sink = new Sink();

        var result = await kit.Client().RunAsync(kit.Run(credential: new AgentCredential(AgentAuth.Login, [], ConfigDirectory: config)), sink, Token);

        var file = Path.Combine(config, "projects", "proj", Value(Assert.Single(kit.Launches()).Arguments, "--session-id") + ".jsonl");
        var said = Assert.Single(sink.Of<Notice>());
        Assert.Equal(
            (AgentRunStatus.Completed, $"Claude Code kept a session file though told to keep none, and it could not be removed: '{file}': {UnremovableUnder.Held}", true),
            (result.Status, said.Text, said.SaysLeft));
        Assert.Empty(result.SessionFilesRemoved);
    }

    /// <summary>The real file system, except that no file under <paramref name="root"/> can be deleted, as while another program holds each open.</summary>
    private sealed class UnremovableUnder(DssHarness.Core.FileSystem.IFileSystem inner, string root) : PassThroughFileSystem(inner)
    {
        public const string Held = "another program holds it open";

        public override void DeleteFile(string path)
        {
            if (Path.GetFullPath(path).StartsWith(Path.GetFullPath(root) + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            {
                throw new IOException(Held);
            }

            base.DeleteFile(path);
        }
    }

    /// <summary>
    /// A directory a session file could not be looked for in is said, for a file the launch kept may be in it; the step's
    /// work stands.
    /// </summary>
    [Fact]
    public async Task ADirectoryASessionFileCouldNotBeLookedForIn_IsSaid()
    {
        using var kit = new Kit();
        kit.Script([new JsonObject()]);
        var projects = Directory.CreateDirectory(Path.Combine(kit.ClaudeDirectory, "projects")).FullName;
        kit.FileSystem = new UnlistableFileSystem(kit.Harness.FileSystem, projects);
        var sink = new Sink();

        var result = await kit.Client().RunAsync(kit.Run(), sink, Token);

        Assert.Equal(AgentRunStatus.Completed, result.Status);
        Assert.Equal(
            $"A session file Claude Code may have kept though told to keep none could not be looked for in '{projects}': Access to the path '{projects}' is denied",
            Assert.Single(sink.Of<Notice>()).Text);
    }

    /// <summary>
    /// What a launch's container could not reach when the launch ended is said - in the stream and in the result - for
    /// what the launch started may still run.
    /// </summary>
    [Fact]
    public async Task WhatALaunchsContainerCouldNotReach_IsSaid_AndKeptInTheResult()
    {
        using var kit = new Kit();
        kit.Script([new JsonObject()]);
        const string Unreached = "the process table could not be read to end its session (no table here): its group was ended, and what it started outside the group was not reached";
        var sink = new Sink();

        var result = await kit.Client(new Unreaching(kit.Runner, Unreached)).RunAsync(kit.Run(), sink, Token);

        const string Said = $"Claude Code's launch ended, and {Unreached}";
        var notice = Assert.Single(sink.Of<Notice>());
        Assert.Equal((AgentRunStatus.Completed, Said), (result.Status, Assert.Single(result.Uncontained)));
        Assert.Equal((Said, true), (notice.Text, notice.SaysLeft));
    }

    /// <summary>
    /// A launch whose process the system aborts - a cancellation nobody gave, raised on no token - is a launch that failed,
    /// said in its words, never the run stopped: only a stop on its own token, cancelled, is that.
    /// </summary>
    [Fact]
    public async Task ALaunchTheSystemAborts_IsALaunchThatFailed_NeverTheRunStopped()
    {
        using var kit = new Kit();
        kit.Script([new JsonObject()]);
        var sink = new Sink();

        var result = await kit.Client(new Aborting(kit.Runner)).RunAsync(kit.Run(), sink, Token);

        Assert.Equal((AgentRunStatus.Failed, "Claude Code could not be run: the system ended the read."), (result.Status, result.Error));
    }

    /// <summary>
    /// What the end of a verb's child could not reach, the verb run for a call of the engine's tool server, is said in the
    /// launch's stream as what it left and kept in its result, as on the clients whose loop the harness runs. Red where the
    /// client takes the runtime's counts without it (ClaudeCodeClient's launch, its tally read as it ends).
    /// </summary>
    [Fact]
    public async Task WhatAVerbOfTheServersLeftRunning_IsSaid_AndKeptInTheResult()
    {
        using var kit = new Kit { Verbs = UnreachingRunner.InResult() };
        kit.Script([new JsonObject { ["calls"] = new JsonArray(new JsonObject { ["tool"] = "mcp__dssharness__harness_read", ["input"] = new JsonObject { ["verb"] = "queue" } }) }]);
        var sink = new Sink();

        var result = await kit.Client().RunAsync(kit.Run(), sink, Token);

        const string Said = $"queue --json: {UnreachingRunner.Unreached}";
        Assert.Equal((AgentRunStatus.Completed, Said), (result.Status, Assert.Single(result.Uncontained)));
        Assert.Equal([(Said, true)], sink.Of<Notice>().Select(notice => (notice.Text, notice.SaysLeft)));
    }

    /// <summary>
    /// What a stopped launch's container could not reach is said too: the stop leaves what the launch started as running
    /// as an end does.
    /// </summary>
    [Fact]
    public async Task WhatAStoppedLaunchsContainerCouldNotReach_IsSaid()
    {
        using var kit = new Kit();
        kit.Script([new JsonObject { ["hang"] = true, ["ignoreEof"] = true }]);
        const string Unreached = "the process table could not be read to end its session (no table here): its group was ended, and what it started outside the group was not reached";
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var sink = new Sink(@event =>
        {
            if (@event is TurnStarted)
            {
                _ = stop.CancelAsync();
            }
        });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => kit.Client(new StoppedUnreaching(kit.Runner, Unreached)).RunAsync(kit.Run(), sink, stop.Token).WaitAsync(TestBound.Hang, Token));

        Assert.Equal($"Claude Code's launch ended, and {Unreached}", Assert.Single(sink.Of<Notice>()).Text);
    }

    /// <summary>
    /// A launch whose process was stopped beside a place this tool could not look past - a line handler's, raised together
    /// with the stop - ends as the stop it began as, never as a launch that could not be run, and the place is said after
    /// the stop in the step's stream, never dropped with it. Red where the launch's end reads the stop by the type it was
    /// raised together as (Launch.OnEnded), or where its way out takes the stop and passes the place by (Launch.EndedAsync).
    /// </summary>
    [Fact]
    public async Task ALaunchStoppedBesideAPlace_EndsAsTheStop_AndSaysThePlace()
    {
        using var kit = new Kit();
        kit.Script([new JsonObject()]);
        var place = new UntoldPathException(Path.Combine(kit.Worktree, "w.txt"), kit.Worktree, "is a directory this process may not look in");
        var sink = new Sink();

        var stopped = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => kit.Client(new StoppedBesideAPlace(kit.Runner, place)).RunAsync(kit.Run(), sink, Token));

        Assert.Equal(AgentRunner.StoppedError, stopped.Message);
        Assert.Equal(
            [$"Claude Code's launch was stopped. Then, met beside it: {KnownCauses.Refusal(place).Message}"],
            sink.Of<Notice>().Select(notice => notice.Text));
    }

    /// <summary>
    /// A launch whose stop was raised beside a defect of this tool's ends as the defect, raised as it came - read by the one
    /// reader of what was raised together as the defect it is (70) - never as the stop, nor as a launch that could not be
    /// run with the defect in its words, nor said after a stop in the step's stream. Red where the launch's end reads a stop
    /// beside a defect as the stop or as a failure of the launch (ClaudeCodeClient's OnEnded and EndedAsync).
    /// </summary>
    [Fact]
    public async Task ALaunchStoppedBesideADefect_EndsAsTheDefect()
    {
        using var kit = new Kit();
        kit.Script([new JsonObject()]);
        var defect = new InvalidOperationException("the runner said something no one expected.");
        var sink = new Sink();

        var raised = await Assert.ThrowsAnyAsync<Exception>(() => kit.Client(new StoppedBeside(kit.Runner, defect)).RunAsync(kit.Run(), sink, Token));

        Assert.Equal((true, HarnessExit.InternalError), (KnownCauses.MeaningAmong(raised).Defect, KnownCauses.MeaningAmong(raised).ExitCode));
        Assert.Same(defect, KnownCauses.EachKept(raised).Last());
        Assert.Empty(sink.Of<Notice>());
    }

    /// <summary>The files under <paramref name="directory"/> that hold <paramref name="text"/>, read beside any writer.</summary>
    /// <remarks>However JSON wrote it (<see cref="WrittenInJson"/>).</remarks>
    private static List<string> Holding(string directory, string text)
        => [.. Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories).Where(file =>
        {
            using var beside = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reading = new StreamReader(beside);
            return WrittenInJson.Holds(reading.ReadToEnd(), text);
        })];

    /// <summary>The value after <paramref name="name"/> in an argument list.</summary>
    private static string Value(IReadOnlyList<string> argv, string name)
        => argv[argv.ToList().IndexOf(name) + 1];

    /// <summary>One launch as the fake recorded it: its start, and every line it read.</summary>
    private sealed record Recorded(IReadOnlyList<string> Arguments, string WorkingDirectory, IReadOnlyDictionary<string, string?> Environment, IReadOnlyList<JsonObject> Read);

    /// <summary>
    /// The person leaving a chat - its messages ended - while a turn runs never drops that turn: the launch interrupts it
    /// - by its own interrupt, or the person's still unanswered - drops what waits, reads on to the cut turn's result and
    /// ends there, so the turn is finished, counted as answered, and what it used and cost is the run's; the launch ends
    /// at its last turn's own end.
    /// </summary>
    [Theory]
    [InlineData(false, "chat-leave")]
    [InlineData(true, "chat-interrupt")]
    public async Task ThePersonLeavingWhileATurnRuns_CutsIt_AndReadsOnToItsResult(bool pressedFirst, string interrupt)
    {
        using var kit = new Kit();
        kit.Script([new JsonObject { ["text"] = "first said" }, new JsonObject { ["hang"] = true, ["slowInterrupt"] = 1000 }]);
        var run = kit.Run() with { Chat = true, Interrupt = new AgentTurnInterrupt() };
        var sink = new Sink(@event =>
        {
            if (@event is AssistantMessage { Text: "first said" })
            {
                run.Messages.Post("and now?");
            }
            else if (@event is TurnStarted { Turn: 2 })
            {
                // The second turn under way, the person leaves - or presses Ctrl+C first, and leaves once it is sent.
                if (pressedFirst)
                {
                    run.Interrupt!.Interrupt();
                }
                else
                {
                    run.Messages.Complete();
                }
            }
            else if (@event is Notice { Text: "the turn was interrupted where it stands; the conversation keeps what was said" })
            {
                run.Messages.Complete();
            }
        });

        var result = await kit.Client().RunAsync(run, sink, Token).WaitAsync(TestBound.Hang, Token);

        // Two exchanges, the second cut before the model answered anything: one answer of the model's in all.
        Assert.Equal(
            (AgentRunStatus.Completed, 1, (int?)2, true, (decimal?)0.02m),
            (result.Status, result.Turns, result.MessagesAnswered, result.EndedWithItsLastTurn, result.Usage?.Cost?.Usd));
        Assert.Equal([1, 2], sink.Of<TurnFinished>().Select(finished => finished.Turn));
        Assert.Equal(
            [interrupt],
            Control(kit)
                .Where(line => line["type"]?.GetValue<string>() == "control_request" && line["request"]?["subtype"]?.GetValue<string>() == "interrupt")
                .Select(line => line["request_id"]!.GetValue<string>()));
    }

    /// <summary>
    /// The person leaving once their own interrupt was answered - the cut turn's result still to come - asks no second
    /// interrupt: the turn is cut already, and the launch reads on to its result and ends at it. Told the message waiting
    /// behind the turn was dropped, which the interrupt's answer says, the person leaves inside that very window.
    /// </summary>
    [Fact]
    public async Task ThePersonLeavingOnceTheirInterruptWasAnswered_AsksNoSecondInterrupt()
    {
        using var kit = new Kit();
        kit.Script([new JsonObject { ["text"] = "first said" }, new JsonObject { ["hang"] = true, ["slowInterrupt"] = 1000 }]);
        var run = kit.Run() with { Chat = true, Interrupt = new AgentTurnInterrupt() };
        var sink = new Sink(@event =>
        {
            if (@event is AssistantMessage { Text: "first said" })
            {
                run.Messages.Post("and now?");
            }
            else if (@event is TurnStarted { Turn: 2 })
            {
                // A message waits behind the turn under way, and the person presses Ctrl+C.
                run.Messages.Post("and then?");
                run.Interrupt!.Interrupt();
            }
            else if (@event is MessagesDropped)
            {
                run.Messages.Complete();
            }
        });

        var result = await kit.Client().RunAsync(run, sink, Token).WaitAsync(TestBound.Hang, Token);

        Assert.Equal((AgentRunStatus.Completed, true), (result.Status, result.EndedWithItsLastTurn));
        Assert.Single(sink.Of<MessagesDropped>());
        Assert.Equal(
            ["chat-interrupt"],
            Control(kit)
                .Where(line => line["type"]?.GetValue<string>() == "control_request" && line["request"]?["subtype"]?.GetValue<string>() == "interrupt")
                .Select(line => line["request_id"]!.GetValue<string>()));
    }

    /// <summary>
    /// A turn begun once the person had left settles nothing. A line they typed once their interrupt was answered is
    /// written after it, so it dropped nothing, and waits behind the cut turn; leaving then - by <c>/model</c> or
    /// <c>/effort</c> as by <c>/exit</c> - asks no interrupt of its own, for the turn is cut already; Claude Code takes the
    /// line once the cut turn's result is in, and the launch cuts that turn at once. No turn answered the line, so the run
    /// never counts it among the messages it settled, and a chat that goes on gives it to its next launch.
    /// </summary>
    [Fact]
    public async Task ATurnBegunOnceThePersonLeft_SettlesNothing()
    {
        using var kit = new Kit();
        kit.Script([new JsonObject { ["text"] = "first said" }, new JsonObject { ["hang"] = true, ["slowInterrupt"] = 1000 }, new JsonObject { ["hang"] = true }]);
        var run = kit.Run() with { Chat = true, Interrupt = new AgentTurnInterrupt() };
        var sink = new Sink(@event =>
        {
            if (@event is AssistantMessage { Text: "first said" })
            {
                run.Messages.Post("and now?");
            }
            else if (@event is TurnStarted { Turn: 2 })
            {
                // A message waits behind the turn under way, and the person presses Ctrl+C.
                run.Messages.Post("and then?");
                run.Interrupt!.Interrupt();
            }
            else if (@event is MessagesDropped)
            {
                // Their interrupt answered, the cut turn's result still to come, the person types a line and leaves.
                run.Messages.Post("typed once the interrupt was answered");
                run.Messages.Complete();
            }
        });

        var result = await kit.Client().RunAsync(run, sink, Token).WaitAsync(TestBound.Hang, Token);

        // Settled, in order: the prompt, the line the cut turn took, and the one the interrupt dropped - never the line
        // the turn begun once the person left took.
        Assert.Equal((AgentRunStatus.Completed, (int?)3, true), (result.Status, result.MessagesAnswered, result.EndedWithItsLastTurn));
        Assert.Equal([1, 2, 3], sink.Of<TurnStarted>().Select(started => started.Turn));
        Assert.Single(sink.Of<MessagesDropped>());
        Assert.Equal(
            ["chat-interrupt", "chat-leave"],
            Control(kit)
                .Where(line => line["type"]?.GetValue<string>() == "control_request" && line["request"]?["subtype"]?.GetValue<string>() == "interrupt")
                .Select(line => line["request_id"]!.GetValue<string>()));
    }

    /// <summary>
    /// A launch whose program is gone in the middle of a turn ended anywhere but at its last turn's own end: the turn
    /// before it, which ended at its own result, keeps its own ending.
    /// </summary>
    [Fact]
    public async Task ALaunchGoneInsideATurn_EndsNotWithItsLastTurn()
    {
        using var kit = new Kit();
        kit.Script([new JsonObject { ["text"] = "first said" }, new JsonObject { ["exit"] = 3 }]);
        var run = kit.Run() with { Chat = true, Interrupt = new AgentTurnInterrupt() };
        var sink = new Sink(@event =>
        {
            if (@event is AssistantMessage { Text: "first said" })
            {
                run.Messages.Post("and now?");
            }
        });

        var result = await kit.Client().RunAsync(run, sink, Token).WaitAsync(TestBound.Hang, Token);

        Assert.Equal((AgentRunStatus.Failed, false), (result.Status, result.EndedWithItsLastTurn));
        Assert.Equal([1], sink.Of<TurnFinished>().Select(finished => finished.Turn));
    }

    /// <summary>
    /// A one shot's interrupt cuts its launch's turn and never kills the launch: it ends at the cut turn's result,
    /// <see cref="AgentRunStatus.Cancelled"/>, with what the turn used and cost - so what the key spent is counted.
    /// </summary>
    [Fact]
    public async Task AOneShotsInterrupt_EndsItsLaunchAtTheCutTurnsResult_WhatItUsedKept()
    {
        using var kit = new Kit();
        kit.Script([new JsonObject { ["hang"] = true }]);
        var run = kit.Run() with { Interrupt = new AgentTurnInterrupt() };
        var sink = new Sink(@event =>
        {
            if (@event is TurnStarted)
            {
                run.Interrupt!.Interrupt();
            }
        });

        var result = await kit.Client().RunAsync(run, sink, Token).WaitAsync(TestBound.Hang, Token);

        // The exchange was cut before the model answered anything: no turn of the model's, and the exchange's end says so.
        Assert.Equal(
            (AgentRunStatus.Cancelled, ClaudeCodeClient.TurnCut, 0, true, (decimal?)0.01m),
            (result.Status, result.Error, result.Turns, result.EndedWithItsLastTurn, result.Usage?.Cost?.Usd));
        Assert.Equal((int?)0, Assert.Single(sink.Of<TurnFinished>()).Answers);
    }

    /// <summary>
    /// A one shot whose prompt Claude Code had taken for its turn as the interrupt came, that turn not told yet, ends as any the person cut does, never as one
    /// that failed.
    /// </summary>
    [Fact]
    public async Task AOneShotsInterruptWrittenBeforeItsTurnIsTold_EndsItCancelled()
    {
        using var kit = new Kit();
        kit.Script([new JsonObject { ["takenLate"] = true, ["initAhead"] = true }]);
        var run = kit.Run() with { Interrupt = new AgentTurnInterrupt() };
        var sink = new Sink(@event =>
        {
            if (@event is SessionStarted)
            {
                run.Interrupt!.Interrupt();
            }
        });

        var result = await kit.Client().RunAsync(run, sink, Token).WaitAsync(TestBound.Hang, Token);

        Assert.Equal((AgentRunStatus.Cancelled, ClaudeCodeClient.TurnCut), (result.Status, result.Error));
        Assert.Single(sink.Of<TurnFinished>());
    }

    /// <summary>
    /// What each answer of the model's used is told as it stops, one request a report, and a launch stopped in the middle of its
    /// turn keeps it: an answer cut then is told as far as it said, with more used than that, and so is a request nothing came
    /// of; a stop while a call of the agent's works leaves nothing unknown, for no request is at work. Red where usage is read of
    /// the turn's result alone, which a launch that is stopped never writes: the run's total then says nothing of what is missing.
    /// </summary>
    /// <param name="cut">Where it is stopped: in the <c>answer</c> after the call's, or in the <c>call</c>.</param>
    [Theory]
    [InlineData("answer")]
    [InlineData("call")]
    public async Task ALaunchStoppedInsideItsTurn_KeepsWhatItsAnswersUsed_AndSaysWhereMoreWas(string cut)
    {
        using var kit = new Kit();
        kit.Script([new JsonObject { ["saysUsage"] = true, ["calls"] = new JsonArray(new JsonObject { ["tool"] = ViewFile, ["input"] = new JsonObject { ["path"] = "a.txt" } }), ["hang"] = true }]);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var sink = new Sink(@event =>
        {
            if (cut == "answer" ? @event is TextDelta { Text: "half" } : @event is UsageReported)
            {
                stop.Cancel();
            }
        });

        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await kit.Client().RunAsync(kit.Run(), sink, stop.Token).WaitAsync(TestBound.Hang, Token));

        var call = new AgentUsage(2, 15, 40, 0, 3, 0);
        var begun = new AgentUsage(2, 1, 40, 0, 3, 0);
        List<UsageReported> told = [new(call, call), .. cut == "answer" ? [new UsageReported(begun, call.Plus(begun), "an answer of 'claude-sonnet-5-5' was cut before Claude Code said all it used")] : Array.Empty<UsageReported>()];
        Assert.Equal(told, sink.Of<UsageReported>().Select(one => new UsageReported(one.Turn, one.Cumulative, one.Unsaid)));
    }

    /// <summary>
    /// A turn's result, which sums its answers, is told past what they told: nothing twice, and nothing of it lost. One cut on its
    /// budget says it used nothing, and what its answers told stands. Red where the result is told whole beside them, or alone; and
    /// where an answer's cache writes, whose lifetimes its beginning alone says, are read of its stop.
    /// </summary>
    /// <param name="budget">Whether the turn ends on its budget.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ATurnsResult_IsToldPastWhatItsAnswersTold(bool budget)
    {
        using var kit = new Kit();
        var turn = new JsonObject { ["saysUsage"] = true, ["calls"] = new JsonArray(new JsonObject { ["tool"] = ViewFile, ["input"] = new JsonObject { ["path"] = "a.txt" } }) };

        if (budget)
        {
            turn["subtype"] = "error_max_budget_usd";
        }

        kit.Script([turn]);
        var sink = new Sink();

        var result = await kit.Client().RunAsync(kit.Run(), sink, Token).WaitAsync(TestBound.Hang, Token);

        var call = new AgentUsage(2, 15, 40, 0, 3, 0);
        var whole = budget ? call : new AgentUsage(6, 40, 100, 0, 3, 0);
        List<UsageReported> told = [new(call, call), .. budget ? Array.Empty<UsageReported>() : [new UsageReported(new AgentUsage(4, 25, 60, 0, 0, 0), whole)]];
        Assert.Equal(budget ? AgentRunStatus.BudgetSpent : AgentRunStatus.Completed, result.Status);
        Assert.Equal(told, sink.Of<UsageReported>().Select(one => new UsageReported(one.Turn, one.Cumulative, one.Unsaid)));

        // What an answer of the conversation told is marked as that; what the result says past the answers is a sum, and is not.
        Assert.Equal(budget ? [true] : [true, false], sink.Of<UsageReported>().Select(one => one.OfAnswer));
        Assert.Equal((whole, whole), (result.Usage!.Total, Assert.Single(sink.Of<TurnFinished>()).Usage));
    }

    /// <summary>
    /// A turn a handoff cuts in the middle of an answer, or before one begins, ends at a result that says it used nothing: what the
    /// answer used is read of Claude Code's own account of the model, past what was told; where it gives none, the answer is told as
    /// far as its beginning said, and that more was used than that. Red where the cut turn is told as if all of it were known.
    /// </summary>
    /// <param name="begun">Whether the answer had begun.</param>
    /// <param name="accounted">Whether the cut turn's end gives that account.</param>
    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task AnAnswerAHandoffCuts_IsCountedByTheModelsAccount_ElseSaidToBeMore(bool begun, bool accounted)
    {
        static JsonObject Account(int input, int output, int read, int written)
            => new() { ["claude-sonnet-5-5"] = new JsonObject { ["inputTokens"] = input, ["outputTokens"] = output, ["cacheReadInputTokens"] = read, ["cacheCreationInputTokens"] = written, ["webSearchRequests"] = 0, ["costUSD"] = 0.01 } };
        using var kit = new Kit();
        var cut = new JsonObject { ["saysUsage"] = true, ["beginsNone"] = !begun, ["calls"] = new JsonArray(new JsonObject { ["tool"] = ViewFile, ["input"] = new JsonObject { ["path"] = "a.txt" } }), ["hang"] = true };
        var answers = new JsonObject { ["text"] = "Done: read a.txt." };

        if (accounted)
        {
            cut["modelUsage"] = Account(4, 846, 80, 6);
            answers["modelUsage"] = Account(10, 886, 180, 6);
        }

        kit.Script([cut, answers]);
        var run = kit.Run();
        var sink = new Sink(@event =>
        {
            if (begun ? @event is TextDelta { Text: "half" } : @event is ToolCallFinished)
            {
                run.Handoff.Ask("the run is pausing", "The plan changed.");
            }
        });

        var result = await kit.Client().RunAsync(run, sink, Token).WaitAsync(TestBound.Hang, Token);

        const string Unsaid = "an answer of 'claude-sonnet-5-5' was cut before Claude Code said all it used";
        var call = new AgentUsage(2, 15, 40, 0, 3, 0);
        var cutAnswer = accounted ? new AgentUsage(2, 831, 40, 0, 3, 0) : begun ? new AgentUsage(2, 1, 40, 0, 3, 0) : AgentUsage.None;
        var answer = new AgentUsage(6, 40, 100, 0, 0, 0);
        var atTheCut = call.Plus(cutAnswer);
        Assert.Equal(AgentRunStatus.HandedOff, result.Status);
        Assert.Equal(
            [new(call, call), new(cutAnswer, atTheCut, accounted ? null : Unsaid), new(answer, atTheCut.Plus(answer))],
            sink.Of<UsageReported>().Select(one => new UsageReported(one.Turn, one.Cumulative, one.Unsaid, one.Model)));
        Assert.Equal(atTheCut.Plus(answer), result.Usage!.Total);
    }

    /// <summary>
    /// What Claude Code asked of another model beside its agent is told as that model's, once, its cost its own, and that model is
    /// none that served the run. Red where it is told as nobody's, or again at each turn's end.
    /// </summary>
    [Fact]
    public async Task WhatClaudeCodeAskedBesideItsAgent_IsToldAsThatModels_Once()
    {
        static JsonObject Account(int turns)
            => new()
            {
                ["claude-sonnet-5-5"] = new JsonObject { ["inputTokens"] = 6 * turns, ["outputTokens"] = 40 * turns, ["cacheReadInputTokens"] = 100 * turns, ["cacheCreationInputTokens"] = 0, ["webSearchRequests"] = 0, ["costUSD"] = 0.008 * turns },
                ["claude-haiku-5-5"] = new JsonObject { ["inputTokens"] = 1234, ["outputTokens"] = 25, ["cacheReadInputTokens"] = 0, ["cacheCreationInputTokens"] = 0, ["webSearchRequests"] = 0, ["costUSD"] = 0.002 },
            };
        using var kit = new Kit();
        kit.Script([new JsonObject { ["text"] = "first said", ["modelUsage"] = Account(1) }, new JsonObject { ["text"] = "then said", ["modelUsage"] = Account(2) }]);
        var run = kit.Run() with { Chat = true, Interrupt = new AgentTurnInterrupt() };
        var sink = new Sink(@event =>
        {
            if (@event is AssistantMessage { Text: "first said" })
            {
                run.Messages.Post("and now?");
            }
            else if (@event is TurnFinished { Turn: 2 })
            {
                run.Messages.Close();
            }
        });

        var result = await kit.Client().RunAsync(run, sink, Token).WaitAsync(TestBound.Hang, Token);

        var turn = new AgentUsage(6, 40, 100, 0, 0, 0);
        var beside = new AgentUsage(1234, 25, 0, 0, 0, 0);
        Assert.Equal(
            [new(turn, turn), new(beside, turn.Plus(beside), Model: "claude-haiku-5-5"), new(turn, turn.Plus(beside).Plus(turn))],
            sink.Of<UsageReported>().Select(one => new UsageReported(one.Turn, one.Cumulative, one.Unsaid, one.Model)));
        Assert.Equal(["claude-sonnet-5-5"], result.Served.Select(served => served.Model));
        Assert.Equal(
            [("claude-sonnet-5-5", turn.Plus(turn), 0.018m), ("claude-haiku-5-5", beside, 0.002m)],
            result.Usage!.PerModel.Select(part => (part.Model, part.Usage, part.Cost!.Reported!.Value)));
    }

    /// <summary>
    /// A sink that keeps every event a launch emitted, in the order taken, from any number of writers - a call of the
    /// engine's tool server's among them - and hands each to a test's own reaction as it comes.
    /// </summary>
    private sealed class Sink(Action<AgentEvent>? reaction = null) : IAgentEventSink
    {
        private readonly Lock _gate = new();

        public List<AgentEvent> Events { get; } = [];

        /// <summary>Where among the events the sink was told the conversation began, each time it was.</summary>
        public List<int> BegunAt { get; } = [];

        public ValueTask EmitAsync(AgentEvent @event)
        {
            lock (_gate)
            {
                Events.Add(@event);
            }

            reaction?.Invoke(@event);
            return ValueTask.CompletedTask;
        }

        public ValueTask ConversationBegunAsync()
        {
            lock (_gate)
            {
                BegunAt.Add(Events.Count);
            }

            return ValueTask.CompletedTask;
        }

        public List<T> Of<T>() where T : AgentEvent
        {
            lock (_gate)
            {
                return [.. Events.OfType<T>()];
            }
        }
    }

    /// <summary>The control messages both ways the kit's step kept beside its stream.</summary>
    private static List<JsonNode> Control(Kit kit)
        => [.. File.ReadAllLines(Path.Combine(kit.StepDirectory, ClaudeLaunch.ControlFileName)).Select(line => JsonNode.Parse(line)!)];

    /// <summary>The tool of the engine's tool server a launch with the web takes, as Claude Code names it.</summary>
    private const string Served = "mcp__dssharness__web_fetch";

    /// <summary>The engine's tool server's file reader, as Claude Code names it.</summary>
    private const string ViewFile = "mcp__dssharness__view_file";

    /// <summary>
    /// Every tool a launch of the kit's ground is given - every capability, no source to search - as Claude Code names
    /// them, in the order the runtime offers them: each the engine's tool server's, none of Claude Code's own.
    /// </summary>
    private static readonly string[] Given =
    [
        .. new[]
        {
            "create_directory", "create_file", "delete_directory", "delete_file", "find_files", "git_history", "harness_read", "insert_in_file",
            "move_path", "read_result", "replace_in_file", "search_files", "view_file", "web_download", "web_fetch",
        }.Select(tool => "mcp__dssharness__" + tool),
    ];

    /// <summary>An address that answers nothing, and once its request is cancelled takes a moment to end, as a connection's close does.</summary>
    private sealed class SlowToEndEndpoint : HttpMessageHandler
    {
        public TaskCompletionSource Asked { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource Ended { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Asked.TrySetResult();

            try
            {
                await Task.Delay(Timeout.Infinite, cancellationToken);
            }
            finally
            {
                await Task.Delay(TimeSpan.FromMilliseconds(500), CancellationToken.None);
                Ended.TrySetResult();
            }

            throw new InvalidOperationException("an address that answers nothing answered");
        }
    }

    /// <summary>An address that answers nothing until its asker gives up.</summary>
    private sealed class HangingEndpoint : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
            throw new InvalidOperationException("an address that answers nothing answered");
        }
    }

    /// <summary>
    /// The process runner, telling the child it starts to play the fake <c>claude</c> from the kit's script and record
    /// itself, and keeping every request it was given. The child inherits the kit's own environment - the tool's, as the
    /// client is told it - under the request's, as a child inherits its parent's: a name the request takes away is gone.
    /// </summary>
    private sealed class FakeRunner(Kit kit) : IProcessRunner
    {
        private readonly ProcessRunner _inner = new(new HostPlatform(), FilePermissionsFactory.Create(), CliRunner.CliProgram);

        /// <summary>The runner the launches run on: the machine's, unless a test holds a launch's time (<see cref="Kit.HoldsALaunchsTime"/>).</summary>
        private ProcessRunner Launching => kit.LaunchClock is { } clock ? new(new HostPlatform(), FilePermissionsFactory.Create(), CliRunner.CliProgram) { Clock = clock } : _inner;

        public List<ProcessRequest> Requests { get; } = [];

        public Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
        {
            Requests.Add(request);

            var environment = new Dictionary<string, string?>(request.Environment, StringComparer.Ordinal)
            {
                [TestHost.ChildModeVariable] = "claude-code",
                [FakeClaude.ScriptVariable] = kit.ScriptFile,
                [FakeClaude.RecordVariable] = kit.RecordFile,
            };

            foreach (var (name, value) in kit.Own)
            {
                environment.TryAdd(name, value);
            }

            return Launching.RunAsync(request with { Environment = environment }, cancellationToken);
        }

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command) => _inner.Locate(command);

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command, string startsIn) => _inner.Locate(command, startsIn);
    }

    /// <summary>
    /// The kit's runner, but a launch's process is ended as past its time - as the runner ends one at its request's timeout,
    /// its result saying it timed out - once the child has written the <paramref name="count"/>th line holding
    /// <paramref name="marker"/>: each line it wrote is handed on first, so the client reads them before the end, and no
    /// test waits the machine's time for it.
    /// </summary>
    /// <param name="inner">The runner the launch runs on until then.</param>
    /// <param name="marker">What the line that ends it holds.</param>
    /// <param name="count">Which such line ends it.</param>
    private sealed class TimedOutAt(IProcessRunner inner, string marker, int count) : IProcessRunner
    {
        public async Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
        {
            var seen = 0;
            var past = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            using var ending = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            var running = inner.RunAsync(
                request with
                {
                    OnOutputLine = line =>
                    {
                        request.OnOutputLine?.Invoke(line);

                        if (line.Contains(marker, StringComparison.Ordinal) && Interlocked.Increment(ref seen) == count)
                        {
                            past.TrySetResult();
                        }
                    },
                },
                ending.Token);

            if (await Task.WhenAny(running, past.Task) == running)
            {
                return await running;
            }

            await ending.CancelAsync();

            try
            {
                _ = await running;
            }
            catch (OperationCanceledException)
            {
                // Ended here, as the runner ends a process at its timeout: what it answered on the way is no answer.
            }

            return new ProcessResult(-1, string.Empty, string.Empty, TimeSpan.Zero, TimedOut: true);
        }

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command) => inner.Locate(command);

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command, string startsIn) => inner.Locate(command, startsIn);
    }

    /// <summary>
    /// The client, but for each result it answers, which is held together (<see cref="AgentRunResult.Problem"/>) before a
    /// test reads it: no ending of the client's is one the runner would refuse to write.
    /// </summary>
    private sealed class HeldTogether(IAgentClient inner) : IAgentClient
    {
        public string Name => inner.Name;

        public AgentClientCapabilities Capabilities => inner.Capabilities;

        public async Task<AgentRunResult> RunAsync(AgentRun run, IAgentEventSink events, CancellationToken cancellationToken)
        {
            var result = await inner.RunAsync(run, events, cancellationToken);

            Assert.Null(result.Problem());

            return result;
        }
    }

    /// <summary>
    /// The kit's process runner, but for a launch stopped while its container could not reach all it held: the stop says
    /// so, and what, as the process runner's own stop does.
    /// </summary>
    private sealed class StoppedUnreaching(IProcessRunner inner, string unreached) : IProcessRunner
    {
        public async Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
        {
            try
            {
                return await inner.RunAsync(request, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                throw new ProcessStoppedException(unreached, cancellationToken);
            }
        }

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command) => inner.Locate(command);

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command, string startsIn) => inner.Locate(command, startsIn);
    }

    /// <summary>
    /// A process runner whose launch is stopped on a token of its own, cancelled, before anything is read of it, with a
    /// place this tool could not look past raised beside the stop, as the process runner raises a line handler's failure
    /// beside its stop.
    /// </summary>
    private sealed class StoppedBesideAPlace(IProcessRunner inner, UntoldPathException place) : IProcessRunner
    {
        public async Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
        {
            await Task.Yield();
            using var own = new CancellationTokenSource();
            await own.CancelAsync();

            throw KnownCauses.Beside(new ProcessStoppedException(own.Token), place);
        }

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command) => inner.Locate(command);

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command, string startsIn) => inner.Locate(command, startsIn);
    }

    /// <summary>The kit's process runner, but for a launch stopped as it starts with <paramref name="met"/> raised beside the stop.</summary>
    private sealed class StoppedBeside(IProcessRunner inner, Exception met) : IProcessRunner
    {
        public async Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
        {
            await Task.Yield();
            using var own = new CancellationTokenSource();
            await own.CancelAsync();

            throw KnownCauses.BesideFailure(new ProcessStoppedException(own.Token), met)!;
        }

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command) => inner.Locate(command);

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command, string startsIn) => inner.Locate(command, startsIn);
    }

    /// <summary>
    /// The kit's process runner, but for a launch the system aborts as it starts: its run ends cancelled, on no token, as
    /// the runtime raises the system's abort of a call.
    /// </summary>
    private sealed class Aborting(IProcessRunner inner) : IProcessRunner
    {
        public async Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
        {
            await Task.Yield();

            throw new OperationCanceledException("the system ended the read.");
        }

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command) => inner.Locate(command);

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command, string startsIn) => inner.Locate(command, startsIn);
    }

    /// <summary>
    /// The kit's process runner, but for a launch whose container could not reach all it held when the launch ended, as a
    /// session ended on Linux or macOS without its process table is: its result says so, and what.
    /// </summary>
    private sealed class Unreaching(IProcessRunner inner, string unreached) : IProcessRunner
    {
        public async Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
            => await inner.RunAsync(request, cancellationToken) with { Uncontained = unreached };

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command) => inner.Locate(command);

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command, string startsIn) => inner.Locate(command, startsIn);
    }

    /// <summary>
    /// What a launch under way has told, for a test that acts once a thing before is known: each step it waits for is
    /// reached, or the launch ended without it, which fails the test - never a wait on a clock.
    /// </summary>
    private sealed class Reaching
    {
        private readonly Lock _gate = new();
        private readonly List<AgentEvent> _told = [];
        private readonly List<(Func<AgentEvent, bool> Of, TaskCompletionSource Reached)> _waits = [];

        /// <summary>Takes one event, as the launch's sink is told it.</summary>
        /// <param name="event">The event.</param>
        public void Told(AgentEvent @event)
        {
            lock (_gate)
            {
                _told.Add(@event);
                _waits.Where(wait => wait.Of(@event)).ToList().ForEach(wait => wait.Reached.TrySetResult());
            }
        }

        /// <summary>Completes once the launch told an event <paramref name="of"/> chooses, whenever it did.</summary>
        /// <param name="running">The launch.</param>
        /// <param name="of">Chooses the event.</param>
        /// <param name="said">What is waited for, as the test wrote it.</param>
        public Task UntilAsync(Task<AgentRunResult> running, Func<AgentEvent, bool> of, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(of))] string said = "")
        {
            var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

            lock (_gate)
            {
                if (_told.Any(of))
                {
                    reached.SetResult();
                }

                _waits.Add((of, reached));
            }

            return Before(running, reached.Task, said);
        }

        /// <summary>Completes once <paramref name="step"/> does, and fails where <paramref name="running"/> ends without it.</summary>
        /// <param name="running">The launch.</param>
        /// <param name="step">What is waited for.</param>
        /// <param name="said">It, as the test wrote it.</param>
        public static async Task Before(Task<AgentRunResult> running, Task step, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(step))] string said = "")
        {
            if (await Task.WhenAny(step, running) != step && !step.IsCompleted)
            {
                var ended = await running;
                Assert.Fail($"the launch ended {ended.Status} ({ended.Error}) before {said}");
            }
        }
    }

    /// <summary>
    /// The machine's clock, but a wait of the stall bound given is armed and never fires: <see cref="Armed"/> completes as it
    /// is first armed once <see cref="Watching"/> is set, so a test acts once the launch went on to watch a message waiting,
    /// with no wait on the clock.
    /// </summary>
    private sealed class StallWatched(TimeSpan stall) : TimeProvider
    {
        private readonly TaskCompletionSource _armed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private volatile bool _watching;

        /// <summary>Completes once the stall bound was first armed after <see cref="Watching"/> was set.</summary>
        public Task Armed => _armed.Task;

        /// <summary>Whether the stall bound armed from now on completes <see cref="Armed"/>.</summary>
        public bool Watching
        {
            get => _watching;
            set => _watching = value;
        }

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            if (dueTime != stall)
            {
                return TimeProvider.System.CreateTimer(callback, state, dueTime, period);
            }

            if (_watching)
            {
                _armed.TrySetResult();
            }

            return TimeProvider.System.CreateTimer(callback, state, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        }
    }

    /// <summary>
    /// The kit's process runner, saying whether a launch's end was asked while its process still ran - the process killed
    /// - rather than after it ended by itself.
    /// </summary>
    private sealed class KillSeen(IProcessRunner inner) : IProcessRunner
    {
        private int _killed;

        /// <summary>Whether a process's end was asked while it ran.</summary>
        public bool Killed => Volatile.Read(ref _killed) == 1;

        public async Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
        {
            var running = inner.RunAsync(request, cancellationToken);

            using (cancellationToken.Register(() =>
            {
                if (!running.IsCompleted)
                {
                    Volatile.Write(ref _killed, 1);
                }
            }))
            {
                return await running;
            }
        }

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command) => inner.Locate(command);

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command, string startsIn) => inner.Locate(command, startsIn);
    }

    /// <summary>A mask that masks nothing.</summary>
    private sealed class NoMask : ILineMask
    {
        public string Redact(string? text) => text ?? string.Empty;

        public int Cut(string text) => text.Length;
    }

    /// <summary>A run's places, its script and its record, and the client under test.</summary>
    private sealed class Kit : IDisposable
    {
        public Kit()
        {
            Worktree = Directory.CreateDirectory(Temp.Combine("tree")).FullName;
            WorkDirectory = Directory.CreateDirectory(Temp.Combine("work")).FullName;
            StepDirectory = OrchestratorLayout.Of(new DssHarness.Core.Repository.HarnessLayout(Temp.Path, Temp.Path), "r1").AgentStepDirectory("a1", "s1");
            ScriptFile = Temp.Combine("script.json");
            RecordFile = Temp.Combine("record.jsonl");
            File.WriteAllText(Path.Combine(Worktree, "a.txt"), "alpha\n");
            ClaudeDirectory = Directory.CreateDirectory(Temp.Combine("claude-home")).FullName;
            Own = new(StringComparer.Ordinal) { [ClaudeTranscripts.ConfigDirectoryVariable] = ClaudeDirectory };
            Runner = new FakeRunner(this);
        }

        public TempDirectory Temp { get; } = new();

        /// <summary>The Claude Code directory the tool's own environment names, so no test reads the person's own.</summary>
        public string ClaudeDirectory { get; }

        /// <summary>The tool's own environment, as the client is told it and the child inherits it.</summary>
        public Dictionary<string, string> Own { get; }

        /// <summary>
        /// The clock the client is given: the machine's, unless a test gives another. A launch is waited on to end by itself
        /// for as long as it takes, so one the client should end at once and does not holds its test until the test's own
        /// bound, which fails it.
        /// </summary>
        public TimeProvider Clock { get; set; } = TimeProvider.System;

        /// <summary>The clock a launch's own time runs on, where a test holds it (<see cref="HoldsALaunchsTime"/>); null for the machine's.</summary>
        public TimerClock? LaunchClock { get; private set; }

        /// <summary>
        /// Has the test hold the time a launch may take, for the client and for the runner that ends the launch past it: it
        /// passes only as the test moves the clock answered. The runner arms that time alone on a wait with no end yet, which
        /// is what the clock holds; every other wait runs on the machine's.
        /// </summary>
        public TimerClock HoldsALaunchsTime()
        {
            LaunchClock = new TimerClock([Timeout.InfiniteTimeSpan]);
            Clock = LaunchClock;
            return LaunchClock;
        }

        /// <summary>The file system the client runs on: the machine's, unless a test gives it one that fails.</summary>
        public DssHarness.Core.FileSystem.IFileSystem? FileSystem { get; set; }

        public HarnessFactory Harness { get; } = new();

        public string Worktree { get; }

        public string WorkDirectory { get; }

        /// <summary>Where the records of the step are kept, as the one owner of a step's place names it: where a run made with no directory of its own keeps them too.</summary>
        public string StepDirectory { get; }

        public string ScriptFile { get; }

        public string RecordFile { get; }

        public FakeRunner Runner { get; }

        public void Script(JsonNode script) => File.WriteAllText(ScriptFile, script.ToJsonString());

        public void Script(JsonObject[] turns) => Script(new JsonArray([.. turns]));

        /// <summary>
        /// The client under test, starting its launches through <paramref name="processes"/> - the kit's own runner where
        /// none is given - and every result it answers held together as the runner holds it.
        /// </summary>
        public IAgentClient Client(IProcessRunner? processes = null, Func<Task>? pumpHeld = null)
            => new HeldTogether(new ClaudeCodeClient(processes ?? Runner, FileSystem ?? Harness.FileSystem, Harness.Platform, Harness.ChildSessions, Clock, Tools(), () => Own) { PumpHeld = pumpHeld });

        /// <summary>What the web answers the harness's own fetch with: one page of text, unless a test gives another.</summary>
        public HttpMessageHandler Endpoint { get; set; } = new WebEndpoint(_ => WebEndpoint.Page("the page's text", "text/plain"));

        /// <summary>What runs the verbs of the server's <c>harness_read</c>: the machine's own processes, unless a test gives another.</summary>
        public IProcessRunner? Verbs { get; init; }

        /// <summary>The host of the tool runtime the engine's tool server answers from, its fetch the kit's endpoint.</summary>
        public DssHarness.Core.Agents.Runtime.AgentToolHost Tools()
        {
            var fetch = new DssHarness.Core.Web.HarnessFetch(new RunningToolDouble("1.2.3"), WebNamesDouble.AllPublic, Endpoint);
            _opened.Add(fetch);

            var files = FileSystem ?? Harness.FileSystem;

            return new(files, Harness.Platform, Harness.GitClient, new PhaseRunner(Verbs ?? Harness.ProcessRunner, files, Harness.Output), Harness.ChildSessions, fetch, new RunningToolDouble("1.2.3"), TimeProvider.System)
            {
                Self = () => ("dssharness", []),
            };
        }

        private readonly List<IDisposable> _opened = [];

        /// <summary>The agent runner over the kit's client, its records on the machine's disk, run as a user's process.</summary>
        public AgentRunner StepRunner() => new([Client()], Harness.FileSystem, Elevation.User, TimeProvider.System);

        public AgentPolicyGround Ground()
            => PolicyGrounds.Of(Worktree, [Worktree, WorkDirectory, Temp.Path], [Worktree, WorkDirectory], [], [], []);

        public AgentWorkspace Workspace()
            => new(Worktree, WorkDirectory, Temp.Path, [], Worktree, Path.Combine(Temp.Path, ".orchestrators", "r1"))
            {
                Downloads = DssHarness.Core.Repository.RunDownloads.OfRun(Temp.Path, "r1", new DateTimeOffset(2026, 12, 25, 12, 30, 5, TimeSpan.Zero)),
            };

        public AgentRun Run(AgentOutput? output = null, AgentCredential? credential = null)
            => new(
                "be terse",
                "do the work",
                Workspace(),
                output,
                null,
                new AgentLimits(30, 2.5m, null, null),
                "anthropic",
                Model,
                "high",
                [],
                [],
                [],
                new NoMask(),
                StepDirectory,
                new AgentHandoffSignal(TimeSpan.FromSeconds(60)),
                new AgentMessages())
            {
                Ground = Ground(),
                Credential = credential,
                Program = TestHost.AssemblyProgram,
            };

        public AgentStepRequest Step()
            => new(
                "r1",
                "a1",
                "s1",
                1,
                null,
                "anthropic",
                ClaudeCodeClient.ClientName,
                null,
                Model,
                "high",
                null,
                "be terse",
                "do the work",
                null,
                Workspace(),
                null,
                null,
                new AgentLimits(30, 2.5m, null, null),
                null)
            {
                Ground = Ground(),
                Program = TestHost.AssemblyProgram,
            };

        public List<Recorded> Launches()
        {
            var launches = new List<Recorded>();

            foreach (var line in File.Exists(RecordFile) ? File.ReadAllLines(RecordFile) : [])
            {
                var node = JsonNode.Parse(line)!.AsObject();

                if (node["argv"] is JsonArray argv)
                {
                    launches.Add(new Recorded(
                        [.. argv.Select(argument => argument!.GetValue<string>())],
                        node["cwd"]!.GetValue<string>(),
                        node["env"]!.AsObject().ToDictionary(entry => entry.Key, entry => entry.Value?.GetValue<string>(), StringComparer.Ordinal),
                        new List<JsonObject>()));
                }
                else if (node["in"] is { } read)
                {
                    ((List<JsonObject>)launches[^1].Read).Add(JsonNode.Parse(read.GetValue<string>())!.AsObject());
                }
            }

            return launches;
        }

        public void Dispose()
        {
            foreach (var opened in _opened)
            {
                opened.Dispose();
            }

            Temp.Dispose();
        }
    }
}
