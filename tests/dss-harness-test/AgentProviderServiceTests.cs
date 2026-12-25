using System.Text.Json.Nodes;
using DssHarness.Core.Agents;
using DssHarness.Core.Results;
using DssHarness.Core.Secrets;
using Xunit;

namespace DssHarness.Tests;

public sealed class AgentProviderServiceTests
{
    [Fact]
    public async Task ListsTheProvidersKeysTiersAndClients_AsTheTableSaysThem()
    {
        using var repository = await RepositoryAsync();
        repository.Tree.WriteFile(".harness-config/workflows/.env/keys.env", "ZAI_API_KEY=one\n");
        var service = Service(repository.Harness);

        var outcome = await service.ListAsync(repository.Tree.Path, template: false, json: false, TestContext.Current.CancellationToken);

        Assert.Equal(0, outcome.ExitCode);
        Assert.Equal(
            [
                "provider   type       api                           client       keys, in order              models",
                "anthropic  anthropic  https://api.anthropic.com     claude-code  ANTHROPIC_API_KEY  missing  claude-fable-5-2, claude-opus-5-6, claude-sonnet-5-6, claude-haiku-5-5",
                "zai        zai        https://api.z.ai/api/paas/v4  glm          ZAI_API_KEY        present  glm-5.4, glm-5.3-flash",
                "balanceKeyUsage is off: a run's steps take each provider's keys in order",
                "prices of 'anthropic' (USD, read 2026-12-21): all 4 models priced",
                "prices of 'zai' (USD, read 2026-11-27): all 2 models priced",
                "tier best:      Claude Fable 5.2 (claude-fable-5-2), GLM 5.4 (glm-5.4)",
                "tier high:      Claude Opus 5.6 (claude-opus-5-6), GLM 5.4 (glm-5.4)",
                "tier balanced:  Claude Sonnet 5.6 (claude-sonnet-5-6), GLM 5.4 (glm-5.4)",
                "tier fast:      Claude Haiku 5.5 (claude-haiku-5-5), GLM 5.3 Flash (glm-5.3-flash)",
                "tier reporting: Claude Sonnet 5.6 (claude-sonnet-5-6), GLM 5.3 Flash (glm-5.3-flash)",
                "client 'claude-code' signs in with the machine's login and reads no key",
                "client 'claude-code' reads its settings where the slot holds them, none needed: CLAUDE_EXECUTABLE (executable), absent, CLAUDE_CONFIG_DIR (configDir), absent",
                "keys are read from .harness-config/workflows/.env/ (1 file) and from nowhere else",
            ],
            outcome.Details);
    }

    /// <summary>
    /// A provider's price line says each model it is asked of, priced or not, and is asked of one at least: a line of no model
    /// is a defect, refused naming the provider, never a sentence of an unknown cost naming nothing. The priced and the
    /// unpriced are each said as the tool says a list (<see cref="DssHarness.Core.Output.ReportText.Listed"/>). Red where a line of no model is
    /// said, or a list of the priced is joined another way.
    /// </summary>
    [Fact]
    public void APriceLine_SaysEachModelItIsAskedOf_AndIsNeverAskedOfNone()
    {
        Assert.Equal("prices of 'zai': none; the cost of glm-5.4 and glm-5.3 is unknown", AgentProviderReports.PriceLine("zai", null, null, [("glm-5.4", false), ("glm-5.3", false)], everyModel: true));
        Assert.Equal("prices of 'zai' (USD, read 2026-11-27): glm-5.4 priced; the cost of glm-5.3 is unknown", AgentProviderReports.PriceLine("zai", "USD", "2026-11-27", [("glm-5.4", true), ("glm-5.3", false)], everyModel: true));
        Assert.Equal(
            "prices of 'zai' (USD, read 2026-11-27): glm-5.4, glm-5.3 and glm-5.2 priced; the cost of glm-5.1 and glm-5.0 is unknown",
            AgentProviderReports.PriceLine("zai", "USD", "2026-11-27", [("glm-5.4", true), ("glm-5.3", true), ("glm-5.1", false), ("glm-5.2", true), ("glm-5.0", false)], everyModel: true));
        Assert.Equal(
            "prices of 'zai' (USD, read 2026-11-27): glm-5.4 and glm-5.3 priced",
            AgentProviderReports.PriceLine("zai", "USD", "2026-11-27", [("glm-5.4", true), ("glm-5.3", true)], everyModel: false));

        var refused = Assert.Throws<ArgumentException>(() => AgentProviderReports.PriceLine("zai", "USD", "2026-11-27", [], everyModel: true));

        Assert.Equal(("models", "the price line of 'zai' is asked of no model, and it says the price of one at least (Parameter 'models')"), (refused.ParamName, refused.Message));
    }

    /// <summary>
    /// The names the slot holds that nothing appoints are listed, where a misspelt one shows - and a name the tool reads
    /// itself, the program the claude-code client starts in place of npm's (CLAUDE_EXECUTABLE), is appointed by that
    /// client and never listed among them.
    /// </summary>
    [Fact]
    public async Task NamesTheNamesTheSlotHoldsThatNothingAppoints()
    {
        using var repository = await RepositoryAsync();
        repository.Tree.WriteFile(".harness-config/workflows/.env/keys.env", "ZAI_API_KEY=one\nZAI_APIKEY=two\nCLAUDE_EXECUTABLE=/opt/claude/bin/claude\n");
        var service = Service(repository.Harness);

        var outcome = await service.ListAsync(repository.Tree.Path, template: false, json: false, TestContext.Current.CancellationToken);

        Assert.Equal(0, outcome.ExitCode);
        Assert.Equal(
            ["declared in the slot and appointed by nothing: ZAI_APIKEY"],
            outcome.Details!.Where(line => line.StartsWith("declared in the slot", StringComparison.Ordinal)));
    }

    /// <summary>
    /// A web-search source's key of the slot is listed with its source, present or absent - none is needed - and never
    /// among the names the slot holds that nothing appoints.
    /// </summary>
    [Fact]
    public async Task AWebSearchSourcesKey_IsListedWithItsSource()
    {
        using var repository = await RepositoryAsync();
        var file = Path.Combine(repository.Tree.Path, ".harness-config", "config.json");
        var config = JsonNode.Parse(File.ReadAllText(file))!.AsObject();
        config["agentWebSearch"]!["sources"]!["stackoverflow"]!["credential"] = JsonNode.Parse("""{ "from": "env", "name": "STACKEXCHANGE_KEY", "query": "key" }""");
        config["agentWebSearch"]!["sources"]!["npm"]!["credential"] = JsonNode.Parse("""{ "from": "env", "name": "NPM_SEARCH_KEY", "header": "X-Key" }""");
        File.WriteAllText(file, config.ToJsonString(DssHarness.Core.Output.ReportJson.Options));
        repository.Tree.WriteFile(".harness-config/workflows/.env/keys.env", "STACKEXCHANGE_KEY=one\n");
        var service = Service(repository.Harness);

        var text = await service.ListAsync(repository.Tree.Path, template: false, json: false, TestContext.Current.CancellationToken);
        var json = await service.ListAsync(repository.Tree.Path, template: false, json: true, TestContext.Current.CancellationToken);

        Assert.Equal((0, 0), (text.ExitCode, json.ExitCode));
        Assert.Equal(
            [
                "web-search source 'stackoverflow' is sent its key where the slot holds it, none needed: STACKEXCHANGE_KEY, present",
                "web-search source 'npm' is sent its key where the slot holds it, none needed: NPM_SEARCH_KEY, absent",
            ],
            text.Details!.Where(line => line.StartsWith("web-search source", StringComparison.Ordinal)));
        Assert.DoesNotContain(text.Details!, line => line.StartsWith("declared in the slot", StringComparison.Ordinal));
        Assert.Equal(
            ["stackoverflow STACKEXCHANGE_KEY true", "npm NPM_SEARCH_KEY false"],
            JsonNode.Parse(Assert.Single(json.Data!))!["sources"]!.AsArray().Select(source => $"{source!["source"]} {source["name"]} {source["held"]}"));
    }

    /// <summary>
    /// A setting the claude-code client reads under the name its entry gives is appointed by that name, and the client's
    /// own name for it, which it then does not read, is one the slot holds that nothing appoints.
    /// </summary>
    [Fact]
    public async Task ASettingRenamedByItsEntry_IsAppointedByThatName_AndItsOwnNameNoMore()
    {
        using var repository = await RepositoryAsync();
        var file = Path.Combine(repository.Tree.Path, ".harness-config", "config.json");
        var config = JsonNode.Parse(File.ReadAllText(file))!.AsObject();
        config["agentClients"] = new JsonObject { ["claude-code"] = new JsonObject { ["configDir"] = "WORK_CLAUDE_DIR" } };
        File.WriteAllText(file, config.ToJsonString(DssHarness.Core.Output.ReportJson.Options));
        repository.Tree.WriteFile(".harness-config/workflows/.env/keys.env", "WORK_CLAUDE_DIR=/home/dev/.claude-work\nCLAUDE_CONFIG_DIR=/home/dev/.claude\nCLAUDE_EXECUTABLE=/opt/claude/bin/claude\n");
        var service = Service(repository.Harness);

        var outcome = await service.ListAsync(repository.Tree.Path, template: false, json: false, TestContext.Current.CancellationToken);

        Assert.Equal(0, outcome.ExitCode);
        Assert.Equal(
            ["declared in the slot and appointed by nothing: CLAUDE_CONFIG_DIR"],
            outcome.Details!.Where(line => line.StartsWith("declared in the slot", StringComparison.Ordinal)));
        Assert.Contains(
            "client 'claude-code' reads its settings where the slot holds them, none needed: CLAUDE_EXECUTABLE (executable), present, WORK_CLAUDE_DIR (configDir), present",
            outcome.Details!);
    }

    /// <summary>
    /// A provider with two keys lists both in the order they are tried, each present or missing as the slot holds it -
    /// and balanceKeyUsage on is said as what a run's steps do: take the key that spent least.
    /// </summary>
    [Fact]
    public async Task AProvidersTwoKeys_AreListedInOrder_EachPresentOrMissing()
    {
        using var repository = await RepositoryAsync();
        var file = Path.Combine(repository.Tree.Path, ".harness-config", "config.json");
        var config = JsonNode.Parse(File.ReadAllText(file))!.AsObject();
        config["providers"]![1]!["apiKeyNames"] = new JsonArray("ZAI_API_KEY", "ZAI_API_KEY_TWO");
        config["balanceKeyUsage"] = true;
        File.WriteAllText(file, config.ToJsonString(DssHarness.Core.Output.ReportJson.Options));
        repository.Tree.WriteFile(".harness-config/workflows/.env/keys.env", "ZAI_API_KEY_TWO=two\n");
        var service = Service(repository.Harness);

        var outcome = await service.ListAsync(repository.Tree.Path, template: false, json: false, TestContext.Current.CancellationToken);

        Assert.Equal(0, outcome.ExitCode);
        Assert.Equal(
            [
                "zai        zai        https://api.z.ai/api/paas/v4  glm          ZAI_API_KEY        missing, ZAI_API_KEY_TWO    present  glm-5.4, glm-5.3-flash",
                "balanceKeyUsage is on: a run's steps take the key that spent least",
            ],
            outcome.Details!.Where(line => line.StartsWith("zai ", StringComparison.Ordinal) || line.StartsWith("balanceKeyUsage", StringComparison.Ordinal)));
    }

    /// <summary>
    /// claude-code's sign-in is listed as its entry's auth says: a token by the name the slot holds it under, present or
    /// missing and appointed by the client, so the slot's name is never listed as appointed by nothing; a key by its
    /// provider's names, in order.
    /// </summary>
    [Fact]
    public async Task ClaudeCodesSignIn_IsListedAsItsEntrysAuthSaysIt()
    {
        using var repository = await RepositoryAsync();
        var file = Path.Combine(repository.Tree.Path, ".harness-config", "config.json");
        var config = JsonNode.Parse(File.ReadAllText(file))!.AsObject();
        config["agentClients"] = new JsonObject { ["claude-code"] = new JsonObject { ["auth"] = "oauthToken" } };
        File.WriteAllText(file, config.ToJsonString(DssHarness.Core.Output.ReportJson.Options));
        repository.Tree.WriteFile(".harness-config/workflows/.env/keys.env", "CLAUDE_CODE_OAUTH_TOKEN=one\n");
        var service = Service(repository.Harness);

        var token = await service.ListAsync(repository.Tree.Path, template: false, json: false, TestContext.Current.CancellationToken);

        Assert.Equal(0, token.ExitCode);
        Assert.Contains("client 'claude-code' signs in with the token of auth: oauthToken (CLAUDE_CODE_OAUTH_TOKEN, present)", token.Details!);
        Assert.DoesNotContain(token.Details!, line => line.StartsWith("declared in the slot", StringComparison.Ordinal));

        config["agentClients"] = new JsonObject { ["claude-code"] = new JsonObject { ["auth"] = "apiKey" } };
        File.WriteAllText(file, config.ToJsonString(DssHarness.Core.Output.ReportJson.Options));

        var key = await service.ListAsync(repository.Tree.Path, template: false, json: false, TestContext.Current.CancellationToken);

        Assert.Equal(0, key.ExitCode);
        Assert.Contains("client 'claude-code' signs in with the key of provider 'anthropic' (ANTHROPIC_API_KEY, missing)", key.Details!);
        Assert.Contains("declared in the slot and appointed by nothing: CLAUDE_CODE_OAUTH_TOKEN", key.Details!);
    }

    /// <summary>
    /// An API client - claude-api, glm - is listed as no client: it signs each request with its provider's key, which the
    /// provider's own row says, and appoints no name of its own.
    /// </summary>
    [Fact]
    public async Task AnApiClient_IsListedAsNoClient()
    {
        using var repository = await RepositoryAsync();
        var file = Path.Combine(repository.Tree.Path, ".harness-config", "config.json");
        var config = JsonNode.Parse(File.ReadAllText(file))!.AsObject();
        config["providers"]![0]!["client"] = "claude-api";
        File.WriteAllText(file, config.ToJsonString(DssHarness.Core.Output.ReportJson.Options));

        var outcome = await Service(repository.Harness).ListAsync(repository.Tree.Path, template: false, json: true, TestContext.Current.CancellationToken);

        Assert.Equal(0, outcome.ExitCode);
        Assert.Equal(["anthropic", "zai"], JsonNode.Parse(Assert.Single(outcome.Data!))!["providers"]!.AsArray().Select(provider => (string?)provider!["name"]));
        Assert.Empty(JsonNode.Parse(Assert.Single(outcome.Data!))!["clients"]!.AsArray());
    }

    [Fact]
    public async Task AnswersOneJsonDocument_WithNoMemberForAValue()
    {
        using var repository = await RepositoryAsync();
        repository.Tree.WriteFile(".harness-config/workflows/.env/keys.env", "ZAI_API_KEY=one\n");
        var service = Service(repository.Harness);

        var outcome = await service.ListAsync(repository.Tree.Path, template: false, json: true, TestContext.Current.CancellationToken);

        Assert.Equal(0, outcome.ExitCode);
        var document = JsonNode.Parse(Assert.Single(outcome.Data!))!;

        Assert.Equal(".harness-config/workflows/.env/", (string?)document["slot"]);
        Assert.Equal(1, (int?)document["files"]);
        Assert.Equal(false, (bool?)document["balanceKeyUsage"]);
        Assert.Equal(["anthropic", "zai"], document["providers"]!.AsArray().Select(provider => (string?)provider!["name"]));
        Assert.Equal("https://api.anthropic.com", (string?)document["providers"]![0]!["api"]);
        Assert.Equal([false, true], document["providers"]!.AsArray().Select(provider => (bool?)provider!["keys"]![0]!["held"]));
        Assert.Equal(["glm-5.4", "glm-5.3-flash"], document["providers"]![1]!["models"]!.AsArray().Select(model => (string?)model!["code"]));
        Assert.Equal(1000000, (int?)document["providers"]![1]!["models"]![0]!["contextTokens"]);
        Assert.Equal(["best", "high", "balanced", "fast", "reporting"], document["tiers"]!.AsArray().Select(tier => (string?)tier!["name"]));
        Assert.Equal("claude-code", (string?)document["clients"]![0]!["name"]);
        Assert.Equal("the machine's login", (string?)document["clients"]![0]!["signIn"]);
        Assert.Equal(
            ["claude-code executable CLAUDE_EXECUTABLE false", "claude-code configDir CLAUDE_CONFIG_DIR false"],
            document["settings"]!.AsArray().Select(setting => $"{setting!["client"]} {setting["key"]} {setting["name"]} {setting["held"]}"));

        // The record the document answers for holds names and whether the slot holds them - never a value, so no
        // member anywhere in it could carry one.
        Assert.False(document.ToJsonString().Contains("value", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ListsAConfigurationWithNoProviders_ByNamingTheCommandThatPrintsThem()
    {
        using var repository = await RepositoryAsync(stripAgentSections: true);
        var service = Service(repository.Harness);

        var outcome = await service.ListAsync(repository.Tree.Path, template: false, json: false, TestContext.Current.CancellationToken);

        Assert.Equal(0, outcome.ExitCode);
        Assert.Equal(
            [
                "no providers are declared; dssharness list-agent-providers --template prints them as init writes them into a new config, to paste",
                "keys are read from .harness-config/workflows/.env/ (no file) and from nowhere else",
            ],
            outcome.Details);
    }

    [Fact]
    public async Task TheTemplate_IsTheAgentSectionsAsInitWroteThem()
    {
        using var repository = await RepositoryAsync();
        var service = Service(repository.Harness);

        var outcome = await service.ListAsync(repository.Tree.Path, template: true, json: false, TestContext.Current.CancellationToken);

        Assert.Equal(0, outcome.ExitCode);

        // The sections the template holds, serialized by the writer that writes a config: the same values the
        // config init wrote in this very repository holds, key for key and value for value.
        var printed = JsonNode.Parse(Assert.Single(outcome.Details!))!;
        var written = JsonNode.Parse(File.ReadAllText(Path.Combine(repository.Tree.Path, ".harness-config", "config.json")))!;

        Assert.Equal(written!["defaults"]!["agentTier"]!.ToJsonString(), printed["defaults"]!["agentTier"]!.ToJsonString());
        Assert.Equal(written!["providers"]!.ToJsonString(), printed["providers"]!.ToJsonString());
        Assert.Equal(written!["tierConfig"]!.ToJsonString(), printed["tierConfig"]!.ToJsonString());
        Assert.Equal(["defaults", "providers", "tierConfig"], ((JsonObject)printed).Select(pair => pair.Key));

        // What the person pastes names each provider's keys as a list of names, the date its numbers were read and
        // Anthropic's price of a thousand searches.
        Assert.Equal(["ANTHROPIC_API_KEY"], printed["providers"]![0]!["apiKeyNames"]!.AsArray().Select(name => (string?)name));
        Assert.Equal(["ZAI_API_KEY"], printed["providers"]![1]!["apiKeyNames"]!.AsArray().Select(name => (string?)name));
        Assert.Equal(["2026-12-21", "2026-11-27"], printed["providers"]!.AsArray().Select(provider => (string?)provider!["readOn"]));
        Assert.Equal(10, (int?)printed["providers"]![0]!["pricePerThousandSearches"]);
    }

    /// <summary>
    /// The template is the sections as init writes them, and needs no repository to say so: it is answered outside one,
    /// and where the repository's own configuration does not load - the very configuration it is printed to repair.
    /// </summary>
    [Fact]
    public async Task TheTemplate_IsAnsweredOutsideARepository_AndWhereTheConfigurationDoesNotLoad()
    {
        using var outside = new TempDirectory();
        var harness = new HarnessFactory();

        var nowhere = await Service(harness).ListAsync(outside.Path, template: true, json: true, TestContext.Current.CancellationToken);

        Assert.Equal(HarnessExit.Success, nowhere.ExitCode);
        var document = JsonNode.Parse(Assert.Single(nowhere.Data!))!.AsObject();

        Assert.Equal(["template"], document.Select(member => member.Key));
        Assert.Equal(["defaults", "providers", "tierConfig"], JsonNode.Parse((string)document["template"]!)!.AsObject().Select(member => member.Key));

        using var repository = await RepositoryAsync();
        var file = Path.Combine(repository.Tree.Path, ".harness-config", "config.json");
        var config = JsonNode.Parse(File.ReadAllText(file))!.AsObject();
        config["providers"]![0]!["api"] = "api.anthropic.com";
        File.WriteAllText(file, config.ToJsonString(DssHarness.Core.Output.ReportJson.Options));

        var broken = await Service(repository.Harness).ListAsync(repository.Tree.Path, template: true, json: false, TestContext.Current.CancellationToken);

        Assert.Equal(HarnessExit.Success, broken.ExitCode);
        Assert.Equal(["defaults", "providers", "tierConfig"], JsonNode.Parse(Assert.Single(broken.Details!))!.AsObject().Select(member => member.Key));
    }

    /// <summary>
    /// --template asked for --json answers in its own document's shape on every exit, stopped ones included - a
    /// --directory that is not there, a command line the parser refuses - never in the listing's.
    /// </summary>
    [Fact]
    public async Task TheTemplateStopped_AnswersInItsOwnDocumentsShape()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;

        var missing = await CliRunner.RunAsync(["list-agent-providers", "--template", "--json", "--directory", temp.Combine("does-not-exist")], cancellationToken);
        var refused = await CliRunner.RunAsync(["list-agent-providers", "--template", "--json", "--no-such-option"], cancellationToken, workingDirectory: temp.Path);

        foreach (var result in new[] { missing, refused })
        {
            Assert.Equal(HarnessExit.UsageError, result.ExitCode);

            var document = JsonNode.Parse(result.StandardOutput.TrimEnd())!.AsObject();

            Assert.Equal(["exitCode", "summary", "template"], document.Select(member => member.Key));
            Assert.Equal(HarnessExit.UsageError, (int)document["exitCode"]!);
            Assert.Null(document["template"]);
        }
    }

    [Fact]
    public async Task ANameDeclaredTwice_RefusesTheListing()
    {
        using var repository = await RepositoryAsync();
        repository.Tree.WriteFile(".harness-config/workflows/.env/keys.env", "ZAI_API_KEY=one\n");
        repository.Tree.WriteFile(".harness-config/workflows/.env/work.env", "ZAI_API_KEY=two\n");
        var service = Service(repository.Harness);

        var outcome = await service.ListAsync(repository.Tree.Path, template: false, json: false, TestContext.Current.CancellationToken);

        Assert.Equal(HarnessExit.ConfigInvalid, outcome.ExitCode);
        var keys = Path.Combine(repository.Tree.Path, ".harness-config", "workflows", ".env", "keys.env");
        var work = Path.Combine(repository.Tree.Path, ".harness-config", "workflows", ".env", "work.env");
        Assert.Equal([$"'ZAI_API_KEY' is declared in '{keys}' and in '{work}': a name is declared once"], outcome.Details);
    }

    /// <summary>
    /// A key of a file other users can read is present and not usable, with why and what mends it, in the lines, in the line
    /// it ends on and in the document - as a run is refused it - and never a value. Red where it is called present alone.
    /// </summary>
    [Fact]
    public async Task AKeyOthersCanRead_IsPresentAndNotUsable_WithWhatMendsIt()
    {
        using var repository = await RepositoryAsync();
        repository.Tree.WriteFile(".harness-config/workflows/.env/keys.env", "ZAI_API_KEY=the-value\n");
        var file = Path.Combine(repository.Tree.Path, ".harness-config", "workflows", ".env", "keys.env");
        var why = $"other users can read '{file}', and it holds ZAI_API_KEY; {ItemEnvironment.HowToProtect(repository.Harness.Platform, file)}";
        var service = Service(repository.Harness, isPrivate: false);

        var said = await service.ListAsync(repository.Tree.Path, template: false, json: false, TestContext.Current.CancellationToken);

        Assert.Equal(0, said.ExitCode);
        Assert.EndsWith("the slot holds 1 of 2 appointed name(s), 1 of them not usable", said.Message, StringComparison.Ordinal);
        Assert.Contains(said.Details!, line => line.Contains("ZAI_API_KEY        present, not usable  glm-5.4", StringComparison.Ordinal));
        Assert.Single(said.Details!, line => line == $"'ZAI_API_KEY' cannot be used: {why}");
        Assert.DoesNotContain(said.Details!, line => line.Contains("the-value", StringComparison.Ordinal));

        var document = JsonNode.Parse(Assert.Single((await service.ListAsync(repository.Tree.Path, template: false, json: true, TestContext.Current.CancellationToken)).Data!))!;

        // Beside each held, always there: null where it can be used, and where it is not held.
        Assert.Equal(
            [("ANTHROPIC_API_KEY", false, null), ("ZAI_API_KEY", true, why)],
            document["providers"]!.AsArray().Select(provider => provider!["keys"]![0]!.AsObject()).Select(key => ((string?)key["name"], (bool)key["held"]!, key.ContainsKey("unusable") ? (string?)key["unusable"] : "left out")));
        Assert.All(document["settings"]!.AsArray(), setting => Assert.True(setting!.AsObject().ContainsKey("unusable")));
        Assert.DoesNotContain("the-value", document.ToJsonString(), StringComparison.Ordinal);
    }

    private static AgentProvidersService Service(HarnessFactory harness, bool isPrivate = true)
        => new(
            harness.ContextLoader,
            harness.Platform,
            new AgentKeyStore(harness.FileSystem, new AgentKeyStoreTests.FixedPermissions(isPrivate, writableByOthers: false), harness.Platform));

    /// <summary>
    /// A repository whose configuration is the one init writes, with the slot's files the test's to add; where the
    /// agent sections are stripped, a configuration that declares no providers.
    /// </summary>
    private static async Task<Repository> RepositoryAsync(bool stripAgentSections = false)
    {
        var harness = new HarnessFactory();
        var temp = new TempDirectory();
        await harness.InitializeHarnessAsync(temp.Path, TestContext.Current.CancellationToken);

        if (stripAgentSections)
        {
            var file = Path.Combine(temp.Path, ".harness-config", "config.json");
            var config = JsonNode.Parse(File.ReadAllText(file))!.AsObject();
            Assert.True(config.Remove("providers") && config.Remove("tierConfig"));
            File.WriteAllText(file, config.ToJsonString(DssHarness.Core.Output.ReportJson.Options));
        }

        return new Repository(harness, temp);
    }

    /// <summary>The repository a listing ran in, disposable with its tree.</summary>
    private sealed record Repository(HarnessFactory Harness, TempDirectory Tree) : IDisposable
    {
        public void Dispose() => Tree.Dispose();
    }
}
