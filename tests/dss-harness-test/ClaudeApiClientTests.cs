using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using DssHarness.Core.Agents;
using DssHarness.Core.Agents.ClaudeApi;
using DssHarness.Core.Agents.Http;
using DssHarness.Core.Agents.Loop;
using DssHarness.Core.Agents.Runtime;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Web;
using DssHarness.Core.Web.Search;

namespace DssHarness.Tests;

/// <summary>
/// The claude-api client over replayed answers: a step worked through the API by the loop the API clients share, its
/// calls run by the harness's own tools, its conversation stored and sent back byte for byte - in a step that goes on
/// in it too - each request's terms its entries', and nothing of the API's own fallback ever asked.
/// </summary>
public sealed class ClaudeApiClientTests : IDisposable
{
    private const string Model = "claude-opus-5-5";

    private readonly TempDirectory _temp = new();
    private readonly HarnessFactory _harness = new();
    private readonly RecordedEvents _events = new();
    private readonly ApiEndpoint _endpoint = new();
    private readonly List<IDisposable> _opened = [];
    private readonly List<TimeSpan> _waits = [];
    private readonly string _worktree;
    private readonly string _step;
    private readonly string _sessions;

    public ClaudeApiClientTests()
    {
        string Real(string name) => _harness.FileSystem.ResolveLinks(Directory.CreateDirectory(_temp.Combine(name)).FullName);

        _worktree = Real("worktree");
        var agent = Path.Combine(Real("run"), "agents", "a1");
        _step = Path.Combine(agent, "steps", "s1");
        _sessions = Path.Combine(agent, "sessions");
        File.WriteAllText(Path.Combine(_worktree, "a.txt"), "alpha");
    }

    public void Dispose()
    {
        foreach (var opened in _opened)
        {
            opened.Dispose();
        }

        _temp.Dispose();
    }

    /// <summary>
    /// A step is worked through the API: its call run by the harness's tools, its answer the step's, and every request
    /// after the first sending the earlier ones' system prompt, tools and messages as they were sent, byte for byte -
    /// the API's own check of a conversation - the call's result in the API's own form.
    /// </summary>
    [Fact]
    public async Task AStep_IsWorkedThroughTheApi_ItsHistorySentBackByteForByte()
    {
        _endpoint.Then(ApiReply.Fixture("tool-use.sse", chunk: 3)).Then(ApiReply.Fixture("answer.sse", chunk: 3));

        var result = await Ran(Run());

        Assert.Equal((AgentRunStatus.Completed, "Café crème: done.", 2, 1), (result.Status, result.FinalText, result.Turns, result.ToolCalls));
        Assert.Equal(new AgentUsage(2100, 103, 3000, 3000, 0, 0), result.Usage!.Total);
        AssertTheConversationHolds(_endpoint.Asked);

        var second = Messages(_endpoint.Asked[1]);
        var answered = JsonNode.Parse(second[2])!;
        var called = Assert.Single(answered["content"]!.AsArray())!;

        Assert.Equal(3, second.Count);
        Assert.Equal(("user", "tool_result", "toolu_000000000000000000000001", null), (answered["role"]!.GetValue<string>(), called["type"]!.GetValue<string>(), called["tool_use_id"]!.GetValue<string>(), called["is_error"]));
        Assert.Contains("alpha", called["content"]!.GetValue<string>(), StringComparison.Ordinal);

        var stored = File.ReadAllLines(Path.Combine(_sessions, result.Session!, StoredConversation.ConversationFileName));
        var answer = Assert.Single(JsonNode.Parse(stored[1])!.AsArray())!;

        Assert.Equal(2, stored.Length);
        Assert.Equal($"[{string.Join(",", second)}]", stored[0]);
        Assert.Equal("assistant", answer["role"]!.GetValue<string>());
        Assert.Equal(["thinking", "text"], answer["content"]!.AsArray().Select(block => block!["type"]!.GetValue<string>()));
    }

    /// <summary>
    /// A call whose input writes a name twice is never run and fails no step: the model is told a failed call that names it, and
    /// the conversation goes on. An answer that writes one twice is sent back saying which, and the next is the step's. Red
    /// where either is met as an answer that came broken, or ends the run.
    /// </summary>
    [Fact]
    public async Task ANameWrittenTwice_InACallOrAnAnswer_IsToldToTheModel()
    {
        _endpoint.Then(ApiReply.Stream(ClaudeApiFixtures.Events(
            [
                ClaudeApiFixtures.Start(),
                ("content_block_start", """{"type":"content_block_start","index":0,"content_block":{"type":"tool_use","id":"toolu_1","name":"view_file","input":{}}}"""),
                ("content_block_delta", """{"type":"content_block_delta","index":0,"delta":{"type":"input_json_delta","partial_json":"{\"path\":\"a.txt\",\"path\":\"b.txt\"}"}}"""),
                ("content_block_stop", """{"type":"content_block_stop","index":0}"""),
                .. ClaudeApiFixtures.End("tool_use"),
            ])))
            .Then(ClaudeApiFixtures.Answer("""{"notes":"done","output":{"a":1,"a":2},"assumptions":[]}"""))
            .Then(ClaudeApiFixtures.Answer("""{"notes":"done","output":{"a":2},"assumptions":[]}"""));

        var result = await Ran(Run() with
        {
            Output = new AgentOutput("result", """{ "type": "object", "additionalProperties": false, "required": ["a"], "properties": { "a": { "type": "integer" } } }"""),
        });
        var called = Assert.Single(JsonNode.Parse(Messages(_endpoint.Asked[1])[2])!["content"]!.AsArray(), block => (string?)block!["type"] == "tool_result")!;

        Assert.Equal((AgentRunStatus.Completed, """{"a":2}"""), (result.Status, result.StructuredOutput));
        Assert.True(called["is_error"]!.GetValue<bool>());
        Assert.StartsWith("view_file's input does not read as JSON ('path' is written twice; write it once); ", called["content"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Contains("$: 'a' is written twice; write it once", JsonNode.Parse(Messages(_endpoint.Asked[2])[^1])!.ToJsonString(new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }), StringComparison.Ordinal);
    }

    /// <summary>
    /// A step that goes on in a stored conversation sends what it began with - its system prompt and tools as stored,
    /// every earlier message as it was sent - and the step's new message after them: the earlier requests a byte prefix.
    /// </summary>
    [Fact]
    public async Task AStepThatGoesOn_SendsWhatTheConversationBeganWith_ByteForByte()
    {
        _endpoint.Then(ApiReply.Fixture("tool-use.sse")).Then(ApiReply.Fixture("answer.sse")).Then(ApiReply.Fixture("answer.sse"));

        var first = await Ran(Run());
        var goingOn = await Ran(Run() with
        {
            SystemPrompt = "a system prompt the step composes now",
            UserPrompt = "go on",
            Conversation = new AgentSessionRef(ClaudeApiClient.ClientName, "anthropic", first.Session!),
        });

        Assert.Equal((AgentRunStatus.Completed, first.Session), (goingOn.Status, goingOn.Session));
        AssertTheConversationHolds(_endpoint.Asked);
        Assert.Equal(5, Messages(_endpoint.Asked[2]).Count);
        Assert.Contains(_events.All.OfType<Notice>(), notice => notice.Text.Contains("goes on with the system prompt it began with", StringComparison.Ordinal));
    }

    /// <summary>
    /// A step that goes on in a stored conversation is told what changed of the codebase - the <c>&lt;codebase-changes&gt;</c>
    /// part of its one new user message, never a map or a pack again whole - and no earlier message, tool result, map or
    /// pack is ever sent changed: the earlier requests a byte prefix, and the stored conversation's earlier lines the
    /// same.
    /// </summary>
    [Fact]
    public async Task AStepThatGoesOn_IsToldWhatChangedOfTheCodebase_InItsOneNewUserMessage()
    {
        _endpoint.Then(ApiReply.Fixture("tool-use.sse")).Then(ApiReply.Fixture("answer.sse")).Then(ApiReply.Fixture("answer.sse"));

        var first = await Ran(Run() with { Map = "the run's repository map", Codebase = "the pack the conversation began with" });
        var stored = File.ReadAllText(Path.Combine(_sessions, first.Session!, StoredConversation.ConversationFileName));

        const string Changes = "1 declarations the conversation held: 1 moved or changed, 0 removed; 0 nodes of this step's pack added";
        var goingOn = await Ran(Run() with
        {
            UserPrompt = "go on",
            Map = "the run's repository map",
            Codebase = "a whole pack again, never sent",
            CodebaseChanges = Changes,
            Conversation = new AgentSessionRef(ClaudeApiClient.ClientName, "anthropic", first.Session!),
        });

        Assert.Equal(AgentRunStatus.Completed, goingOn.Status);
        AssertTheConversationHolds(_endpoint.Asked);

        // The conversation's earlier lines are the same, whole: the file grew and nothing in it changed.
        Assert.StartsWith(stored, File.ReadAllText(Path.Combine(_sessions, first.Session!, StoredConversation.ConversationFileName)), StringComparison.Ordinal);

        // The one new user message: the changes in the place of a map and a pack, then the task.
        var sent = Messages(_endpoint.Asked[2]);
        var last = sent[^1];
        var text = string.Join(string.Empty, JsonNode.Parse(last)!["content"]!.AsArray().Select(block => block!["text"]!.GetValue<string>()));
        var nl = Environment.NewLine;

        Assert.Equal("user", JsonNode.Parse(last)!["role"]!.GetValue<string>());
        Assert.Equal($"<codebase-changes>{nl}{Changes}{nl}</codebase-changes>{nl}{nl}<task>{nl}go on{nl}</task>", text);
        Assert.DoesNotContain(sent, message => message.Contains("a whole pack again", StringComparison.Ordinal));
    }

    /// <summary>
    /// An answer outside a bound the copy the API is sent leaves out - two options at least, moved into words - is sent
    /// back by the gate, which holds the answer to the definition's whole schema; the answer that then reads completes the
    /// step. Every request carries the envelope as its format, and the first message says nothing of it.
    /// </summary>
    [Fact]
    public async Task AnAnswerOutsideABoundTheApiWasNotSent_IsRepairedByTheGate()
    {
        var output = new AgentOutput("o", """{"type":"object","additionalProperties":false,"required":["options"],"properties":{"options":{"type":"array","minItems":2,"items":{"type":"string"}}}}""");
        _endpoint
            .Then(ClaudeApiFixtures.Answer(Envelopes.Of(JsonNode.Parse("""{"options":["only"]}""")).ToJsonString()))
            .Then(ClaudeApiFixtures.Answer(Envelopes.Of(JsonNode.Parse("""{"options":["one","two"]}""")).ToJsonString()));

        var result = await Ran(Run() with { Output = output });

        Assert.Equal((AgentRunStatus.Completed, """{"options":["one","two"]}""", Envelopes.Notes), (result.Status, result.StructuredOutput, result.Notes));
        Assert.Equal(["$.output.options: holds 1 item and at least 2 are asked"], Assert.Single(_events.All.OfType<OutputRepair>()).Problems);
        Assert.Equal(2, _endpoint.Asked.Count);
        Assert.All(_endpoint.Asked, asked => Assert.Equal(
            ClaudeApiRequest.Sent(AgentEnvelope.Schema(output)).ToJsonString(),
            JsonNode.Parse(asked.Body)!["output_config"]!["format"]!["schema"]!.ToJsonString()));
        Assert.DoesNotContain("reads against this JSON schema", _endpoint.Asked[0].Body, StringComparison.Ordinal);
    }

    /// <summary>
    /// A format the API cannot compile is said in words in a message of the conversation, never in its system prompt: every
    /// request of the run and of a step that goes on in the conversation sends the system prompt its thinking was made
    /// under, and the earlier requests' messages as a byte prefix - an answer that does not read still repaired - and every
    /// request after the refusal sends no format.
    /// </summary>
    [Fact]
    public async Task AFormatTheApiCannotCompile_IsSaidInWordsInTheConversation_ItsSystemPromptUntouched()
    {
        var output = new AgentOutput("o", """{"type":"object","additionalProperties":false,"required":["a"],"properties":{"a":{"type":"string"}}}""");
        _endpoint
            .Then(ApiReply.Error(400, "invalid_request_error", "The compiled grammar is too large, which would cause performance issues."))
            .Then(ClaudeApiFixtures.Answer("not json"))
            .Then(ClaudeApiFixtures.Answer(Envelopes.Text("""{ "a": "x" }""")))
            .Then(ClaudeApiFixtures.Answer(Envelopes.Text("""{ "a": "y" }""")));

        var first = await Ran(Run() with { Output = output });
        var goingOn = await Ran(Run() with { Output = output, UserPrompt = "go on", Conversation = new AgentSessionRef(ClaudeApiClient.ClientName, "anthropic", first.Session!) });

        Assert.Equal((AgentRunStatus.Completed, """{"a":"x"}""", 0), (first.Status, first.StructuredOutput, first.Retries));
        Assert.Equal((AgentRunStatus.Completed, """{"a":"y"}"""), (goingOn.Status, goingOn.StructuredOutput));
        Assert.Single(_events.All.OfType<OutputRepair>());
        AssertTheConversationHolds(_endpoint.Asked);
        Assert.Equal([true, false, false, true], _endpoint.Asked.Select(asked => JsonNode.Parse(asked.Body)!["output_config"] is not null));
        Assert.Equal(
            AgentEnvelope.InWords(AgentEnvelope.Schema(output)),
            JsonNode.Parse(Messages(_endpoint.Asked[1])[1])!["content"]![0]!["text"]!.GetValue<string>());
        Assert.Equal(2, Messages(_endpoint.Asked[1]).Count);
        Assert.Equal(
            ToolLoop.SchemaSaidInWords("the API answered 400 invalid_request_error: The compiled grammar is too large, which would cause performance issues. (request req_000000000000000000000009)"),
            Assert.Single(_events.All.OfType<Notice>(), notice => notice.Text.StartsWith("The provider refused", StringComparison.Ordinal)).Text);
    }

    /// <summary>A step on this client is worked by the terms of its entries: the client's tries and its longest wait.</summary>
    [Fact]
    public async Task AStep_IsWorkedByItsEntriesTerms()
    {
        _endpoint.Then(ApiReply.Error(529, "overloaded_error", "Overloaded")).Then(ApiReply.Error(529, "overloaded_error", "Overloaded"));

        var tried = await Ran(Run(new AgentClientConfig { MaxRetries = 1 }));

        Assert.Equal(AgentRunStatus.Failed, tried.Status);
        Assert.Equal(2, _endpoint.Asked.Count);

        _endpoint.Then(ApiReply.Error(429, "rate_limit_error", "slow down", TimeSpan.FromSeconds(30)));

        var limited = await Ran(Run(new AgentClientConfig { MaxRetryWaitSeconds = 10 }));

        Assert.Equal(AgentRunStatus.RateLimited, limited.Status);
        Assert.Equal(("WORK_KEY", Model, false), (limited.Limit!.Key, limited.Limit.Model, limited.Limit.BalanceSpent));
        Assert.Equal(3, _endpoint.Asked.Count);
    }

    /// <summary>A key the API refuses is passed over for the run's next, the same request signed with it; a spent balance is the key's limit.</summary>
    [Fact]
    public async Task ARefusedKey_IsPassedOver_AndASpentBalanceIsTheKeysLimit()
    {
        _endpoint
            .Then(ApiReply.Error(401, "authentication_error", "invalid x-api-key"))
            .Then(ApiReply.Error(402, "billing_error", "credit balance too low"));

        var result = await Ran(Run() with { Credential = new AgentCredential(AgentAuth.ApiKey, [new AgentKey("WORK_KEY", "sk-1"), new AgentKey("SPARE_KEY", "sk-2")]) });

        Assert.Equal(["sk-1", "sk-2"], _endpoint.Asked.Select(sent => sent.Headers["x-api-key"]));
        Assert.Equal(_endpoint.Asked[0].Body, _endpoint.Asked[1].Body);
        Assert.Equal((AgentRunStatus.RateLimited, true, "SPARE_KEY", null), (result.Status, result.Limit!.BalanceSpent, result.Limit.Key, result.Limit.Model));
        Assert.Equal(["WORK_KEY"], result.KeysRefused);
        Assert.Equal(("WORK_KEY", "SPARE_KEY"), (Assert.Single(_events.All.OfType<FallbackStarted>()).FromKey, _events.All.OfType<FallbackStarted>().Single().ToKey));
    }

    /// <summary>
    /// A first request the API refuses as a model the key's organization is not given means the step never began, saying
    /// what to do; a declined request moves the step to its next model of the same provider and client - the same
    /// request sent again with the model changed and the credit the decline left sent back - and where the step names
    /// no later model the ending stands with the category and the credit.
    /// </summary>
    [Fact]
    public async Task AModelTheOrganizationIsNotGiven_NeverBegins_AndADeclineMovesToItsNextModel()
    {
        _endpoint
            .Then(ApiReply.Error(400, "invalid_request_error", "In order to access this model, your organization must have data retention enabled."))
            .Then(ApiReply.Fixture("refusal.sse"))
            .Then(ApiReply.Stream(ClaudeApiFixtures.Read("answer.sse").Replace("claude-opus-5-5", "claude-opus-5", StringComparison.Ordinal)));

        var unserved = await Ran(Run());
        var moved = await Ran(Run() with { Fallback = [Entry("claude-opus-5", "anthropic", ClaudeApiClient.ClientName)] });

        Assert.Equal((AgentRunStatus.NotStarted, AgentNotStartedBecause.ConfigurationWrong), (unserved.Status, unserved.NotStartedBecause));
        Assert.Contains("is not given 'claude-opus-5-5'", unserved.Error, StringComparison.Ordinal);

        // The retry is the declined request with the model changed and nothing else, the credit sent back with it, and
        // the decline's turn thrown away: none of it in the messages the retry sends.
        Assert.Equal(AgentRunStatus.Completed, moved.Status);
        Assert.Equal(["claude-opus-5-5", "claude-opus-5"], _endpoint.Asked.Skip(1).Select(sent => JsonNode.Parse(sent.Body)!["model"]!.GetValue<string>()));

        var movedOn = Assert.Single(_events.All.OfType<FallbackStarted>());

        Assert.Equal(("claude-opus-5-5", "claude-opus-5", "declined (cyber)", "the request sent again", true), (movedOn.FromModel, movedOn.ToModel, movedOn.Why, movedOn.How, movedOn.CreditAsked));

        var (declined, retry) = (JsonNode.Parse(_endpoint.Asked[1].Body)!.AsObject(), JsonNode.Parse(_endpoint.Asked[2].Body)!.AsObject());

        Assert.Null(declined["fallback_credit_token"]);
        Assert.Equal("fct_000000000000000000000001", retry["fallback_credit_token"]!.GetValue<string>());
        retry.Remove("fallback_credit_token");
        retry["model"] = declined["model"]!.DeepClone();
        Assert.Equal(declined.ToJsonString(), retry.ToJsonString());
        Assert.Equal("context-management-2025-06-27,fallback-credit-2026-07-01", _endpoint.Asked[2].Headers["anthropic-beta"]);
        Assert.Equal(["claude-opus-5-5", "claude-opus-5"], moved.Served.Select(served => served.Model));

        var alone = new ApiEndpoint().Then(ApiReply.Fixture("refusal.sse"));
        var ended = await Client(alone).RunAsync(Run() with { Fallback = [] }, _events, TestContext.Current.CancellationToken);

        Assert.Equal((AgentRunStatus.Refused, "cyber", new AgentFallbackCredit("fct_000000000000000000000001", false)), (ended.Status, ended.DeclinedFor, ended.Credit));
    }

    /// <summary>
    /// A credit the API refuses on a conversation's first request leaves the model that took over standing: the same request is
    /// sent again without the credit, and nothing else of it changed.
    /// </summary>
    [Fact]
    public async Task ACreditTheApiRefuses_LeavesTheModelStanding_AskedTheSameWithoutIt()
    {
        _endpoint
            .Then(ApiReply.Fixture("refusal.sse"))
            .Then(ApiReply.Error(400, "invalid_request_error", "fallback_credit_token: does not belong to this organization"))
            .Then(ApiReply.Stream(ClaudeApiFixtures.Read("answer.sse").Replace("claude-opus-5-5", "claude-opus-5", StringComparison.Ordinal)));

        var result = await Ran(Run() with { Fallback = [Entry("claude-opus-5", "anthropic", ClaudeApiClient.ClientName)] });
        var (carrying, without) = (JsonNode.Parse(_endpoint.Asked[1].Body)!.AsObject(), JsonNode.Parse(_endpoint.Asked[2].Body)!.AsObject());

        Assert.Equal((AgentRunStatus.Completed, 3), (result.Status, _endpoint.Asked.Count));
        Assert.True(carrying.Remove("fallback_credit_token"));
        Assert.Equal(carrying.ToJsonString(), without.ToJsonString());
        Assert.Empty(_events.All.OfType<FallbackPassedOver>());
    }

    /// <summary>
    /// A move to a model the step gives another effort is told on the wire as the API takes it: the change appended to
    /// the conversation under the mid-conversation beta, the request's top-level effort staying the conversation's
    /// first, and no credit token.
    /// </summary>
    [Fact]
    public async Task AMoveToAnotherEffort_IsToldInTheConversation_AndTheTopEffortStaysTheFirsts()
    {
        _endpoint
            .Then(ApiReply.Fixture("refusal.sse"))
            .Then(ApiReply.Stream(ClaudeApiFixtures.Read("answer.sse").Replace("claude-opus-5-5", "claude-opus-5", StringComparison.Ordinal)));

        var run = Run() with
        {
            Effort = "low",
            Fallback = [Entry("claude-opus-5", "anthropic", ClaudeApiClient.ClientName, effort: "high")],
        };

        var result = await Ran(run);

        Assert.Equal(AgentRunStatus.Completed, result.Status);

        var (declined, retry) = (JsonNode.Parse(_endpoint.Asked[0].Body)!, JsonNode.Parse(_endpoint.Asked[1].Body)!);

        Assert.Equal("low", declined["output_config"]!["effort"]!.GetValue<string>());
        Assert.Equal("low", retry["output_config"]!["effort"]!.GetValue<string>());
        Assert.Null(retry["fallback_credit_token"]);

        Assert.Equal("context-management-2025-06-27,fallback-credit-2026-07-01,mid-conversation-output-config-2026-07-01", _endpoint.Asked[1].Headers["anthropic-beta"]);
        Assert.Contains(Messages(_endpoint.Asked[1]), message => JsonNode.Parse(message) is { } told && told["role"]!.GetValue<string>() == "system" && told["output_config"]!["effort"]!.GetValue<string>() == "high");
    }

    /// <summary>A step with no entries, or entries of another provider's type, never begins: every request is built from them.</summary>
    [Fact]
    public async Task AStepWithoutItsEntries_NeverBegins()
    {
        var none = await Client().RunAsync(Run() with { Entries = null }, _events, TestContext.Current.CancellationToken);
        var other = await Client().RunAsync(Run() with { Entries = Entries() with { Provider = new AgentProviderConfig { Name = "zai", Type = "zai", Api = "https://api.z.ai" } }, Provider = "zai" }, _events, TestContext.Current.CancellationToken);

        Assert.Equal(
            (AgentRunStatus.NotStarted, "client 'claude-api' was not started: the run was given no entries of its provider, model and client, which every request is built from"),
            (none.Status, none.Error));
        Assert.Equal("client 'claude-api' was not started: the run's provider 'zai' is of type 'zai', and claude-api reaches 'anthropic' alone", other.Error);

        var named = await Client().RunAsync(Run() with { Provider = "work" }, _events, TestContext.Current.CancellationToken);
        var relative = await Client().RunAsync(Run() with { Entries = Entries() with { Provider = new AgentProviderConfig { Name = "anthropic", Type = "anthropic", Api = "api.anthropic.com" } } }, _events, TestContext.Current.CancellationToken);

        Assert.Equal("client 'claude-api' was not started: the run is of provider 'work', and the entries it was given are provider 'anthropic''s", named.Error);
        Assert.Equal("client 'claude-api' was not started: provider 'anthropic' api 'api.anthropic.com' is no absolute address", relative.Error);
        Assert.Empty(_endpoint.Asked);
    }

    /// <summary>
    /// What a step's client entry says of its requests reaches every one of them - the cache's lifetime, the fields merged
    /// in, the betas - and a budget on an hour-long cache needs the model's price of that cache's writes.
    /// </summary>
    [Fact]
    public async Task TheEntrysCacheExtrasAndBetas_ReachEveryRequest()
    {
        using var extras = JsonDocument.Parse("""{"metadata":{"user_id":"u1"}}""");
        var entry = new AgentClientConfig { CacheTtl = "1h", RequestExtras = extras.RootElement.Clone(), Betas = ["b-2026-01-01"] };
        _endpoint.Then(ApiReply.Fixture("answer.sse"));

        await Ran(Run(entry));

        var body = JsonNode.Parse(_endpoint.Asked[0].Body)!;

        Assert.Equal(
            ("1h", "1h", "u1"),
            (body["cache_control"]!["ttl"]!.GetValue<string>(), body["system"]![0]!["cache_control"]!["ttl"]!.GetValue<string>(), body["metadata"]!["user_id"]!.GetValue<string>()));
        Assert.Equal("context-management-2025-06-27,b-2026-01-01", _endpoint.Asked[0].Headers["anthropic-beta"]);

        // What the client is billed by on an hour-long cache is that cache's writes: the runner's one rule asks their
        // price of a step budgeted in dollars before any client is taken.
        var entries = Run(entry).Entries!;

        Assert.Equal(
            "no price for 'claude-opus-5-5' (providers 'anthropic', model 'claude-opus-5-5': priceCacheWrite1h), and a budget is charged with the cost counted from them",
            AgentPrices.BudgetRefusal(entries.Provider, entries.Model, ((IAgentClient)Client()).BilledBy(entries)));
        Assert.Single(_endpoint.Asked);
    }

    /// <summary>The client says what it can do: streamed, thinking shown, written to while it works, the stored conversation handed, the harness's tools.</summary>
    [Fact]
    public void TheClient_SaysWhatItCanDo()
    {
        var client = Client();
        var can = client.Capabilities;

        Assert.Equal(ClaudeApiClient.ClientName, client.Name);
        Assert.Equal(
            (true, true, true, AgentConversationHandling.Handed, true, AgentToolsOwner.Harness, AgentToolsOwner.Harness, false, "anthropic", "the request's model"),
            (can.Streaming, can.Thinking, can.WritableWhileWorking, can.GoesOnWith, can.SchemaEnforcedOutput, can.FileAndCommandTools, can.Web, can.ReportsCost, can.ProviderType, can.ToldModelBy));
        Assert.Equal(["low", "medium", "high", "xhigh", "max"], can.EffortLevels);
    }

    /// <summary>Every request a run sent kept the conversation whole: each after the first sent the earlier one's system prompt and tools, and its messages as a byte prefix.</summary>
    private static void AssertTheConversationHolds(IReadOnlyList<ApiSent> sent)
    {
        Assert.DoesNotContain(sent, request => JsonNode.Parse(request.Body)!.AsObject().ContainsKey("fallbacks"));
        Assert.DoesNotContain(sent, request => request.Headers["anthropic-beta"].Contains(ClaudeApiRequest.ServerSideFallbackPrefix, StringComparison.Ordinal));

        foreach (var (earlier, later) in sent.Zip(sent.Skip(1)))
        {
            var (before, after) = (JsonNode.Parse(earlier.Body)!, JsonNode.Parse(later.Body)!);

            Assert.Equal(before["system"]!.ToJsonString(), after["system"]!.ToJsonString());
            Assert.Equal(before["tools"]?.ToJsonString(), after["tools"]?.ToJsonString());

            var (prefix, whole) = (string.Join(",", Messages(earlier)), string.Join(",", Messages(later)));

            Assert.StartsWith(prefix, whole, StringComparison.Ordinal);
        }
    }

    /// <summary>The messages a request sent, each as its body holds it: byte for byte.</summary>
    private static List<string> Messages(ApiSent sent) => Messages(sent.Body);

    /// <summary>The messages <paramref name="body"/> holds, each as it holds it: byte for byte.</summary>
    internal static List<string> Messages(string body)
    {
        var start = body.IndexOf("\"messages\":[", StringComparison.Ordinal) + "\"messages\":[".Length;
        var messages = new List<string>();

        for (var at = start; body[at] != ']';)
        {
            var end = At(body, at);
            messages.Add(body[at..end]);
            at = body[end] == ',' ? end + 1 : end;
        }

        return messages;

        // The end of the JSON value that begins at <paramref name="at"/>, read by its brackets outside its strings.
        static int At(string text, int at)
        {
            var (depth, quoted, escaped) = (0, false, false);

            for (var index = at; ; index++)
            {
                var character = text[index];

                if (quoted)
                {
                    (escaped, quoted) = (!escaped && character == '\\', escaped || character != '"');
                    continue;
                }

                depth += character switch { '{' or '[' => 1, '}' or ']' => -1, _ => 0 };
                quoted = character == '"';

                if (depth == 0)
                {
                    return index + 1;
                }
            }
        }
    }

    private ClaudeApiClient Client(ApiEndpoint? endpoint = null)
    {
        var fetch = new HarnessFetch(new RunningToolDouble("1.2.3"), WebNamesDouble.AllPublic, new WebEndpoint(_ => WebEndpoint.Page("page", "text/plain")));
        var connection = new ApiConnection(TimeProvider.System, endpoint ?? _endpoint);
        var host = new AgentToolHost(_harness.FileSystem, _harness.Platform, _harness.GitClient, new PhaseRunner(_harness.ProcessRunner, _harness.FileSystem, _harness.Output), _harness.ChildSessions, fetch, new RunningToolDouble("1.2.3"), TimeProvider.System);
        _opened.Add(fetch);

        return new ClaudeApiClient(
            _harness.FileSystem,
            host,
            TimeProvider.System,
            connection,
            (delay, _) =>
            {
                lock (_waits)
                {
                    _waits.Add(delay);
                }

                return Task.CompletedTask;
            },
            () => 0);
    }

    /// <summary>
    /// A side-task's native search is one request of the harness's own: the provider's web search server tool declared
    /// alone, the request signed with the side-task's key, its results read from the answer's
    /// <c>web_search_tool_result</c> blocks and all it used - its tokens, the results billed as input among them, and its
    /// searches - from the answer's usage, for the run to price - and no conversation of the run's touched.
    /// </summary>
    [Fact]
    public async Task ANativeSearch_AsksTheProvidersOwn_ReadingItsResultsAndAllItUsed()
    {
        _endpoint.Then(ApiReply.Stream(
            "event: message_start\n"
            + "data: {\"type\":\"message_start\",\"message\":{\"usage\":{\"input_tokens\":1200,\"output_tokens\":1}}}\n\n"
            + "event: content_block_start\n"
            + "data: {\"type\":\"content_block_start\",\"index\":0,\"content_block\":{\"type\":\"web_search_tool_result\",\"content\":"
            + "[{\"type\":\"web_search_result\",\"title\":\"One\",\"url\":\"https://example.org/1\"},"
            + "{\"type\":\"web_search_result\",\"title\":\"Two\",\"url\":\"https://example.org/2\"}]}}\n\n"
            + "event: message_delta\n"
            + "data: {\"type\":\"message_delta\",\"delta\":{},\"usage\":{\"input_tokens\":3400,\"output_tokens\":30,\"server_tool_use\":{\"web_search_requests\":2}}}\n\n"
            + "event: message_stop\n"
            + "data: {\"type\":\"message_stop\"}\n\n"));

        var connection = new ApiConnection(TimeProvider.System, _endpoint);
        _opened.Add(connection);
        var search = new ClaudeApiNativeSearch(connection, "https://api.anthropic.com", records: null, new Dictionary<string, long> { ["claude-sonnet-5-5"] = 64_000 });

        var (part, used, failure) = await search.SearchAsync("polymorphism in System.Text.Json", "claude-sonnet-5-5", new AgentKey("SPARE_KEY", "sk-2"), TestContext.Current.CancellationToken);

        Assert.Equal((new AgentUsage(3400, 30, 0, 0, 0, 2), (ChatFailure?)null), (used, failure));
        Assert.Equal("native", part.Source);
        Assert.Equal(WebSearchOutcome.Ok, part.Answer.Outcome);
        Assert.Equal(["One", "Two"], part.Answer.Results.Select(result => result.Title));
        Assert.All(part.Answer.Results, result => Assert.StartsWith("https://example.org/", result.Link, StringComparison.Ordinal));

        // Asked of the model and signed with the key it was given: the ones serving the run when the agent asked.
        var asked = _endpoint.Asked.Single();
        var body = JsonNode.Parse(asked.Body!)!;

        Assert.Equal([ClaudeApiNativeSearch.ToolType], body["tools"]!.AsArray().Select(tool => tool!["type"]!.GetValue<string>()));
        Assert.Equal(("claude-sonnet-5-5", "sk-2"), (body["model"]!.GetValue<string>(), asked.Headers.Single(header => header.Key == "x-api-key").Value));
        Assert.Equal(DssHarness.Core.Codebase.EstimatedTokens.Of(asked.Body!), search.InputTokens("polymorphism in System.Text.Json", "claude-sonnet-5-5"));
    }

    /// <summary>
    /// A native search asks as much of an answer as the loop's own first request does - a quarter of the most a reply of
    /// the model holds - and names no number of searches; an answer cut off before its search returned anything is asked
    /// again with twice as much, up to the most, what every request used counted; one cut off at the most is a failed part
    /// saying so. Red where the request asks 64 tokens and one search (max_uses 1).
    /// </summary>
    [Fact]
    public async Task TheNativeSearchRequest_AsksTheModelsRuleAndNoMaxUses()
    {
        static string CutOff(int input, int output)
            => "event: message_start\n"
                + $"data: {{\"type\":\"message_start\",\"message\":{{\"usage\":{{\"input_tokens\":{input},\"output_tokens\":1}}}}}}\n\n"
                + "event: message_delta\n"
                + $"data: {{\"type\":\"message_delta\",\"delta\":{{\"stop_reason\":\"max_tokens\"}},\"usage\":{{\"output_tokens\":{output}}}}}\n\n"
                + "event: message_stop\ndata: {\"type\":\"message_stop\"}\n\n";

        _endpoint
            .Then(ApiReply.Stream(CutOff(100, 1_000)))
            .Then(ApiReply.Stream(
                "event: message_start\n"
                + "data: {\"type\":\"message_start\",\"message\":{\"usage\":{\"input_tokens\":100,\"output_tokens\":1}}}\n\n"
                + "event: content_block_start\n"
                + "data: {\"type\":\"content_block_start\",\"index\":0,\"content_block\":{\"type\":\"web_search_tool_result\",\"content\":"
                + "[{\"type\":\"web_search_result\",\"title\":\"One\",\"url\":\"https://example.org/1\"}]}}\n\n"
                + "event: message_delta\n"
                + "data: {\"type\":\"message_delta\",\"delta\":{\"stop_reason\":\"end_turn\"},\"usage\":{\"input_tokens\":2100,\"output_tokens\":40,\"server_tool_use\":{\"web_search_requests\":3}}}\n\n"
                + "event: message_stop\ndata: {\"type\":\"message_stop\"}\n\n"))
            .Then(ApiReply.Stream(CutOff(100, 500)))
            .Then(ApiReply.Stream(CutOff(100, 1_000)))
            .Then(ApiReply.Stream(CutOff(100, 2_000)));

        var connection = new ApiConnection(TimeProvider.System, _endpoint);
        _opened.Add(connection);
        var search = new ClaudeApiNativeSearch(connection, "https://api.anthropic.com", records: null, new Dictionary<string, long> { [Model] = 4_000, ["claude-haiku-5"] = 2_000 });

        var (found, used, failure) = await search.SearchAsync("anything", Model, new AgentKey("WORK_KEY", "sk-1"), TestContext.Current.CancellationToken);
        var (unfound, spent, _) = await search.SearchAsync("anything", "claude-haiku-5", new AgentKey("WORK_KEY", "sk-1"), TestContext.Current.CancellationToken);
        var bodies = _endpoint.Asked.Select(asked => JsonNode.Parse(asked.Body!)!).ToList();

        Assert.Equal([1_000L, 2_000L, 500L, 1_000L, 2_000L], bodies.Select(body => body["max_tokens"]!.GetValue<long>()));
        Assert.All(bodies, body => Assert.Equal(["type", "name"], body["tools"]![0]!.AsObject().Select(member => member.Key)));
        Assert.Equal(["One"], found.Answer.Results.Select(result => result.Title));
        Assert.Equal((new AgentUsage(2200, 1040, 0, 0, 0, 3), (ChatFailure?)null), (used, failure));
        Assert.Equal(
            (WebSearchOutcome.Failed, "the provider's own search was not made: the answer was cut off at 2,000 tokens before its search returned anything, the most a reply of 'claude-haiku-5' holds", new AgentUsage(300, 3500, 0, 0, 0, 0)),
            (unfound.Answer.Outcome, unfound.Answer.Why, spent));
    }

    /// <summary>
    /// A native search the provider fails is a part that says so, never one with no results: an error the stream sends,
    /// a request the API refuses, one that never reaches it, a stream cut short, and a search the tool itself says
    /// failed - each a failed part saying why, the configured sources' answers standing beside it.
    /// </summary>
    [Fact]
    public async Task ANativeSearchTheProviderFails_IsAFailedPartSayingWhy_NeverOneWithNoResults()
    {
        var replies = new (ApiReply Reply, string Why)[]
        {
            (ApiReply.Stream("event: error\ndata: {\"type\":\"error\",\"error\":{\"type\":\"overloaded_error\",\"message\":\"Overloaded\"}}\n\n"), "the API's stream failed: overloaded_error: Overloaded"),
            (
                ApiReply.Error(400, "invalid_request_error", "web search is not enabled for this organization"),
                $"the API answered 400 invalid_request_error: web search is not enabled for this organization (request req_000000000000000000000009); if the request itself is not at fault, the organization this key belongs to is not given '{Model}', and another model can be put first under its tier in tierConfig, or named on the step"),
            (ApiReply.Unreachable("no route to host"), "the API could not be reached: no route to host"),
            (ApiReply.Cut("event: message_start\ndata: {\"type\":\"message_start\",\"message\":{\"usage\":{\"input_tokens\":5}}}\n\n"), "the answer's stream was cut: the connection was reset"),
            (ApiReply.Stream(
                "event: content_block_start\n"
                + "data: {\"type\":\"content_block_start\",\"index\":0,\"content_block\":{\"type\":\"web_search_tool_result\",\"content\":{\"type\":\"web_search_tool_result_error\",\"error_code\":\"max_uses_exceeded\"}}}\n\n"
                + "event: message_stop\ndata: {\"type\":\"message_stop\"}\n\n"), "the provider's own search failed: max_uses_exceeded"),
        };

        var said = new List<string?>();

        foreach (var (reply, _) in replies)
        {
            var endpoint = new ApiEndpoint();
            endpoint.Then(reply);
            var connection = new ApiConnection(TimeProvider.System, endpoint);
            _opened.Add(connection);
            var search = new ClaudeApiNativeSearch(connection, "https://api.anthropic.com", records: null, new Dictionary<string, long> { [Model] = 64_000 });

            var (part, _, _) = await search.SearchAsync("anything", Model, new AgentKey("WORK_KEY", "sk-1"), TestContext.Current.CancellationToken);

            Assert.Equal(("native", WebSearchOutcome.Failed), (part.Source, part.Answer.Outcome));
            Assert.Empty(part.Answer.Results);
            said.Add(part.Answer.Why);
        }

        Assert.Equal(replies.Select(reply => reply.Why), said);
    }

    /// <summary>
    /// A side-task's run is handed the provider's own search and a step's is not; a 429 the search meets is given back
    /// as the failure it is, read as every failure of the API's, for the gate of the loop that asked it to hold the lane
    /// by.
    /// </summary>
    [Fact]
    public async Task ANativeSearch_IsASideTasksAlone_AndGivesBackThe429ItMet()
    {
        _endpoint.Then(ApiReply.Error(429, "rate_limit_error", "slow down", TimeSpan.FromSeconds(30)));
        var connection = new ApiConnection(TimeProvider.System, _endpoint);
        _opened.Add(connection);
        var step = Run() with { WebSearch = new AgentWebSearch([], 4, new Dictionary<string, WebSearchKey>()) };
        var sideTask = step with { Ground = step.Ground! with { SideTask = true } };

        Assert.Null(ClaudeApiClient.WithNativeSearch(connection, step, step.Entries!, records: null).NativeSearch);

        var search = ClaudeApiClient.WithNativeSearch(connection, sideTask, sideTask.Entries!, records: null).NativeSearch!;
        var (part, _, failure) = await search.SearchAsync("anything", Model, new AgentKey("WORK_KEY", "sk-1"), TestContext.Current.CancellationToken);

        Assert.Equal(WebSearchOutcome.Failed, part.Answer.Outcome);
        Assert.Equal((ChatFailureKind.RateLimited, TimeSpan.FromSeconds(30)), (failure!.Kind, failure.RetryAfter));
    }

    /// <summary>
    /// An answer its schema holds is the step's however deep it nests: one of 1,001 levels, one past the most .NET writes
    /// left to itself, and one of 20,000, answered through the API, read by the gate and kept in the step's stream. Done in
    /// a child, so a reading or a writing that went one call per level would end that child, never this run.
    /// </summary>
    [Fact]
    public async Task AnAnswerItsSchemaHolds_IsTheSteps_HoweverDeepItNests()
    {
        var answer = await ChildRun.MethodAsync(typeof(ClaudeApiClientTests), nameof(AnswerDeep), TestContext.Current.CancellationToken);

        Assert.Equal(new ChildRunAnswer(0, "1001: Completed, the answer whole\n20000: Completed, the answer whole\n", string.Empty), answer);
    }

    /// <summary><see cref="AnAnswerItsSchemaHolds_IsTheSteps_HoweverDeepItNests"/>'s child.</summary>
    private static async Task<string> AnswerDeep()
    {
        var said = new StringBuilder();

        foreach (var deep in new[] { 1_001, 20_000 })
        {
            using var rows = new ClaudeApiClientTests();
            var tree = $"{{\"tree\":{new string('[', deep)}{new string(']', deep)}}}";
            rows._endpoint.Then(ClaudeApiFixtures.Answer($"{{\"notes\":\"done\",\"output\":{tree},\"assumptions\":[]}}"));
            var result = await rows.Client().RunAsync(
                rows.Run() with
                {
                    Output = new AgentOutput(
                        "result",
                        """{ "type": "object", "additionalProperties": false, "required": ["tree"], "properties": { "tree": { "type": "array" } } }"""),
                },
                rows._events,
                TestContext.Current.CancellationToken);

            said.Append(System.Globalization.CultureInfo.InvariantCulture, $"{deep}: {result.Status}, {(result.StructuredOutput == tree ? "the answer whole" : $"{result.Error} {result.StructuredOutput}")}\n");
        }

        return said.ToString();
    }

    private async Task<AgentRunResult> Ran(AgentRun run)
    {
        var result = await Client().RunAsync(run, _events, TestContext.Current.CancellationToken);

        Assert.Null(result.Problem());
        return result;
    }

    private static AgentEntries Entries(AgentClientConfig? client = null)
        => new(
            new AgentProviderConfig { Name = "anthropic", Type = "anthropic", Api = "https://api.anthropic.com", Currency = "USD" },
            new AgentModelConfig { Code = Model, MaxOutputTokens = 64000, ContextTokens = 1000000, PriceInputMiss = 4, PriceInputHit = 0.2, PriceOutput = 20, PriceCacheWrite = 5 },
            client);

    /// <summary>One entry of the run's order, of this client's provider, for a fallback a test names.</summary>
    private static AgentRunEntry Entry(string model, string provider = "anthropic", string? client = null, string? effort = null, bool usable = true)
        => new(
            model,
            provider,
            client ?? ClaudeApiClient.ClientName,
            "WORK_KEY",
            effort,
            usable,
            usable ? null : "no file under '.harness-config/workflows/.env/' declares 'WORK_KEY'")
        {
            Entries = usable
                ? new AgentEntries(
                    Entries().Provider,
                    new AgentModelConfig { Code = model, MaxOutputTokens = 64000, ContextTokens = 1000000, PriceInputMiss = 4, PriceInputHit = 0.2, PriceOutput = 20, PriceCacheWrite = 5 },
                    Entries().Client)
                : null,
        };

    private AgentRun Run(AgentClientConfig? client = null)
        => AgentRuns.Of(_step, _worktree, null, PolicyGrounds.Of(_worktree, [_worktree], [_worktree], [], [], [], null)) with
        {
            Model = Model,
            Handoff = new AgentHandoffSignal(TimeSpan.FromSeconds(30)),
            SessionsDirectory = _sessions,
            Credential = new AgentCredential(AgentAuth.ApiKey, [new AgentKey("WORK_KEY", "sk-1")]),
            Entries = Entries(client),
        };
}
