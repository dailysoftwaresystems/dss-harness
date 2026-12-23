using System.Text.Json;
using DssHarness.Core.Runners;
using DssHarness.Core.Hosts;

namespace DssHarness.Core.Configuration;

/// <summary>
/// Keys <c>config.json</c> refuses where they are written, each said with where what it means is read
/// instead: a key this tool once read and no longer does, one it took and never read, and a key only a
/// step of an action file takes, written on a runner's phase.
/// </summary>
/// <remarks>
/// Each is refused like any unknown key, because a key that loads is a key that is read. The refusal
/// says where the key belongs: told only that it is unknown, a reader deletes the line and loses what
/// it was there for - a compiler cache's store, or a check of what a step makes.
/// <para>
/// Looked for in the file itself, before the serializer reads it. The serializer does refuse the
/// key, but inside a map of named entries - the hosts under <c>wsl</c> and <c>ssh</c>, the runners
/// under <c>predefinedRunners</c> - it no longer knows which entry it was reading, and could not say
/// whose key it was.
/// </para>
/// </remarks>
internal static class MisplacedKeys
{
    private const string CompilerCacheDirectory = "compilerCacheDirectory";

    /// <summary>
    /// Each misplaced key <paramref name="json"/> holds, said with where it belongs: empty when it
    /// holds none, or is not JSON at all, which the serializer then reports as it reports any file it
    /// cannot read.
    /// </summary>
    /// <param name="json">The configuration file's text.</param>
    public static IReadOnlyList<string> In(string json)
    {
        ArgumentNullException.ThrowIfNull(json);

        JsonDocument document;

        try
        {
            // Read as the serializer reads it - at any depth, its comments and trailing commas let by - so a file it
            // accepts is one this can look through.
            document = Json.JsonDepth.ParseDocument(json, Json.JsonDepth.Document with { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        }
        catch (JsonException)
        {
            return [];
        }

        using (document)
        {
            List<string> keys = [.. RetiredAgentSections(document.RootElement)];

            keys.AddRange(Retired(document.RootElement));
            keys.AddRange(Web.Search.WebSearchSources.Retired(document.RootElement));
            keys.AddRange(RetiredProviderKeys(document.RootElement));
            keys.AddRange(RetiredClientKeys(document.RootElement));
            keys.AddRange(RetiredAgentBounds(document.RootElement));
            keys.AddRange(StepKeysOnPhases(document.RootElement));
            keys.AddRange(SetUpStrings(document.RootElement));
            return keys;
        }
    }

    /// <summary>The time a call of a command could name at most, a key of the plan before 2026-11-19 under <c>agentPolicy</c>.</summary>
    internal const string MaxCommandTimeoutSeconds = "maxCommandTimeoutSeconds";

    /// <summary>
    /// The time a command an agent ran took where its call named none, a key of <c>agentPolicy</c> up to 0.7.2: no agent
    /// runs a command since.
    /// </summary>
    internal const string CommandTimeoutSeconds = "commandTimeoutSeconds";

    /// <summary>What a retired key of a command's time is refused with, after its name: no agent runs a command, and what bounds a leg tool's run.</summary>
    internal const string NoCommandRuns =
        "is no longer read: no agent runs a command. A leg tool's run is bounded as a leg step's is - its legs' own bounds, "
        + "the step's stallSeconds, timeoutMinutes and budget";

    /// <summary>The continuation record's bounds, a section of the plan before 2026-11-19 under <c>agentContext</c>.</summary>
    internal const string Continuation = "continuation";

    /// <summary>
    /// The bounds of an agent's work that bounded nothing the work asked: each refused naming what bounds it now, so a
    /// reader moves what it was there for instead of deleting its line.
    /// </summary>
    private static IEnumerable<string> RetiredAgentBounds(JsonElement root)
    {
        // A command's times, each said: one never hides the other.
        if (Property(root, "agentPolicy") is { ValueKind: JsonValueKind.Object } policy)
        {
            foreach (var key in new[] { CommandTimeoutSeconds, MaxCommandTimeoutSeconds }.Where(key => Property(policy, key) is not null))
            {
                yield return $"agentPolicy.{key} {NoCommandRuns}";
            }
        }

        if (Property(root, "agentContext") is { ValueKind: JsonValueKind.Object } context && Property(context, Continuation) is not null)
        {
            yield return $"agentContext.{Continuation} is no longer read: the continuation record holds every step, every changed "
                + "path and every iteration of the work it goes on with, the last iterations first, nothing of it cut - its first "
                + $"page in the step's first message and every page of it by {Agents.Runtime.AgentTools.ReadResult} with id "
                + $"'{Agents.Runtime.KeptResults.ContinuationId}'";
        }
    }

    /// <summary>
    /// The agent sections of the plan before 2026-10-19: each is refused naming the section that replaced it, so a
    /// reader moves its meaning instead of deleting its lines.
    /// </summary>
    private const string AgentProviders = "agentProviders";

    /// <summary>As <see cref="AgentProviders"/>, for the tiers.</summary>
    private const string AgentTiers = "agentTiers";

    /// <summary>Each retired agent section the file holds, each said: one never hides the other.</summary>
    private static IEnumerable<string> RetiredAgentSections(JsonElement root)
    {
        if (Property(root, AgentProviders) is not null)
        {
            yield return $"{AgentProviders} is no longer read: a provider and its models are declared under providers, and a step names none of it - a model's code is listed by one provider, which it names";
        }

        if (Property(root, AgentTiers) is not null)
        {
            yield return $"{AgentTiers} is no longer read: which models a tier runs on, in the order they are tried, is declared under tierConfig";
        }
    }

    /// <summary>
    /// A client's sizes, keys of a client of the plan before 2026-10-19, each with what it says now and where: no key of a
    /// client holds a size, which is its model's, on the model's entry under its provider.
    /// </summary>
    private static readonly (string Key, string Now)[] RetiredClientSizes =
    [
        ("contextTokens", "what a model's context holds is its own entry's contextTokens, under its provider"),
        ("maxOutputTokens", "the most a model's reply holds is its own entry's maxOutputTokens, under its provider"),
    ];

    /// <summary>Every client entry that still holds a size, each key said with the model's key that took its place.</summary>
    private static IEnumerable<string> RetiredClientKeys(JsonElement root)
    {
        if (Property(root, "agentClients") is not { ValueKind: JsonValueKind.Object } clients)
        {
            yield break;
        }

        foreach (var client in clients.EnumerateObject())
        {
            foreach (var (key, now) in RetiredClientSizes.Where(size => Property(client.Value, size.Key) is not null))
            {
                yield return $"agentClients '{client.Name}': '{key}' is no key of a client: {now}";
            }
        }
    }

    private static IEnumerable<string> Retired(JsonElement root)
        => (Property(root, Exec) is null
                ? []
                : new[]
                {
                    $"{Exec} is no longer read, and no command ever ran what it named. Declare each named command "
                    + "under setUp - \"setUp\": { \"<name>\": { \"up\": [\"<program>\", \"<argument>\"], \"down\": [\"<program>\", \"<argument>\"] } } - "
                    + $"and run it with '{ToolPackage.Command} up <name>' and '{ToolPackage.Command} down <name>'.",
                })
            .Concat(HostSections(root)
            .Where(section => Property(section.Settings, CompilerCacheDirectory) is not null)
            .Select(section => $"{section.Name} {CompilerCacheDirectory} is no longer read. A compiler "
                + "cache's store is that cache's own variable: declare it under the host's env - "
                + "\"env\": { \"CCACHE_DIR\": \"...\" } for ccache - where every process a leg "
                + "starts on that host sees it, and a build keys the cache against the leg's own tree.")
            .Concat(TestSections(root)
                .Where(section => Property(section.Test, TestConfigs) is not null)
                .Select(section => $"{section.Name} test {TestConfigs} is not read, and never was: nothing built or "
                    + "tested the configs it named. Each leg builds and tests the one build config its 'config' names; "
                    + "declare a leg for each config to test, and delete the key.")));

    /// <summary>
    /// Every set-up command written as one string, the form read up to 0.7.2 - for every platform, or a platform's entry
    /// of a map - each refused naming the list of words it was read as (<see cref="Processes.CommandLineText.Retired"/>):
    /// looked for here, before the serializer, so the refusal names the set-up and the way it runs, which the serializer's
    /// reader of the value cannot see.
    /// </summary>
    private static IEnumerable<string> SetUpStrings(JsonElement root)
    {
        if (Property(root, "setUp") is not { ValueKind: JsonValueKind.Object } setUps)
        {
            yield break;
        }

        foreach (var setUp in setUps.EnumerateObject().Where(entry => entry.Value.ValueKind == JsonValueKind.Object))
        {
            foreach (var key in new[] { SetUpConfig.UpKey, SetUpConfig.DownKey })
            {
                var subject = $"setUp '{setUp.Name}' {key}";

                if (Property(setUp.Value, key) is { ValueKind: JsonValueKind.String } written)
                {
                    yield return Processes.CommandLineText.Retired(subject, written.GetString()!, lines: false);
                }
                else if (Property(setUp.Value, key) is { ValueKind: JsonValueKind.Object } map)
                {
                    foreach (var platform in map.EnumerateObject().Where(entry => entry.Value.ValueKind == JsonValueKind.String))
                    {
                        yield return Processes.CommandLineText.Retired($"{subject} for '{platform.Name}'", platform.Value.GetString()!, lines: false);
                    }
                }
            }
        }
    }

    /// <summary>
    /// A section of named commands that no command ever ran: refused even given empty, since a file that still says it
    /// is a file whose reader takes it for something the tool does.
    /// </summary>
    private const string Exec = "exec";

    /// <summary>
    /// A test section's list of build configs to test: written by <c>init</c> and checked against
    /// <c>buildConfigs</c>, and read by nothing, so a file naming <c>release</c> there tested only the config each leg names.
    /// </summary>
    private const string TestConfigs = "configs";

    /// <summary>
    /// The one-name form of a provider's keys, of the plan before 2026-10-20: each provider entry holding it is refused
    /// naming the list that replaced it, so a reader moves the key's name into the list instead of deleting its line.
    /// </summary>
    private const string ApiKeyName = "apiKeyName";

    /// <summary>Every provider entry that still holds the one-name form of its keys.</summary>
    private static IEnumerable<string> RetiredProviderKeys(JsonElement root)
    {
        if (Property(root, "providers") is not { ValueKind: JsonValueKind.Array } providers)
        {
            yield break;
        }

        var position = 0;

        foreach (var provider in providers.EnumerateArray())
        {
            position++;

            if (Property(provider, ApiKeyName) is not null)
            {
                yield return $"providers {NameOrPlace(provider, position)}: '{ApiKeyName}' is no key of a provider: list its keys "
                    + "under apiKeyNames, in the order they are tried";
            }
        }
    }

    /// <summary>Every test section the file declares - a project's and a leg's - named as a refusal names it.</summary>
    private static IEnumerable<(string Name, JsonElement Test)> TestSections(JsonElement root)
    {
        if (Property(root, "projects") is { ValueKind: JsonValueKind.Array } projects)
        {
            var position = 0;

            foreach (var project in projects.EnumerateArray())
            {
                position++;

                if (Property(project, "test") is { ValueKind: JsonValueKind.Object } test)
                {
                    var name = NameOrPlace(project, position);

                    yield return ($"project {name}", test);
                }
            }
        }

        if (Property(root, "legs") is { ValueKind: JsonValueKind.Object } legs)
        {
            foreach (var leg in legs.EnumerateObject())
            {
                if (Property(leg.Value, "test") is { ValueKind: JsonValueKind.Object } test)
                {
                    yield return ($"leg '{leg.Name}'", test);
                }
            }
        }
    }

    /// <summary>
    /// Every phase that declares a key only a step of an action file takes, said with the keys a phase
    /// does take.
    /// </summary>
    /// <remarks>
    /// Which keys those are is read from the two lists that decide it - what a step takes and what a
    /// phase does - so a key a step gains later is refused on a phase in the same words.
    /// </remarks>
    private static IEnumerable<string> StepKeysOnPhases(JsonElement root)
    {
        if (Property(root, "predefinedRunners") is not { ValueKind: JsonValueKind.Object } runners)
        {
            yield break;
        }

        var phaseKeys = KeyDescription.Names(ConfigKeys.Of<RunnerPhase>());
        var stepOnly = KeyDescription.Names(ActionFileKeys.Step).Except(phaseKeys, StringComparer.OrdinalIgnoreCase).ToList();

        foreach (var runner in runners.EnumerateObject())
        {
            if (Property(runner.Value, "phases") is not { ValueKind: JsonValueKind.Array } phases)
            {
                continue;
            }

            var position = 0;

            foreach (var phase in phases.EnumerateArray())
            {
                position++;

                var declared = stepOnly.Where(key => Property(phase, key) is not null).ToList();

                if (declared.Count == 0)
                {
                    continue;
                }

                var name = NameOrPlace(phase, position);
                var them = declared.Count == 1 ? "it" : "them";

                // Whether a runner of phases is heavy is said on the runner, which takes the key itself.
                var heavy = declared.Contains("heavy", StringComparer.OrdinalIgnoreCase)
                    ? " Whether a runner's legs are heavy is said on the runner itself, as \"heavy\": true beside its phases."
                    : string.Empty;

                yield return $"predefined runner '{runner.Name}' phase {name} declares {Quoted(declared)}, which only a step "
                    + $"of an action file takes; nothing reads {them} on a phase. Declare the work as a step of an action "
                    + $"file to use {them}, or remove {them}. A phase takes {Quoted(phaseKeys)}.{heavy}";
            }
        }
    }

    private static string Quoted(IEnumerable<string> keys) => $"'{string.Join("', '", keys)}'";

    /// <summary>Every host section the file declares, named as a refusal names it.</summary>
    private static IEnumerable<(string Name, JsonElement Settings)> HostSections(JsonElement root)
    {
        if (Property(root, "hosts") is not { ValueKind: JsonValueKind.Object } hosts)
        {
            yield break;
        }

        if (Property(hosts, "local") is { ValueKind: JsonValueKind.Object } local)
        {
            yield return ("hosts.local", local);
        }

        foreach (var kind in new[] { "wsl", "ssh" })
        {
            if (Property(hosts, kind) is not { ValueKind: JsonValueKind.Object } declared)
            {
                continue;
            }

            foreach (var host in declared.EnumerateObject().Where(host => host.Value.ValueKind == JsonValueKind.Object))
            {
                yield return ($"hosts.{kind} '{host.Name}'", host.Value);
            }
        }
    }

    /// <summary>The property <paramref name="name"/> names, found ignoring case as the serializer finds it.</summary>
    private static JsonElement? Property(JsonElement element, string name)
        => element.ValueKind == JsonValueKind.Object
            ? element.EnumerateObject()
                .Where(property => string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
                .Select(property => (JsonElement?)property.Value)
                .FirstOrDefault()
            : null;

    /// <summary>An entry of a list as a message names it: by its name where it has one, else by its place, from 1.</summary>
    /// <param name="entry">The entry.</param>
    /// <param name="position">Its place in the list, from 1.</param>
    private static string NameOrPlace(JsonElement entry, int position)
        => Property(entry, "name") is { ValueKind: JsonValueKind.String } named ? $"'{named.GetString()}'" : $"#{position}";
}
