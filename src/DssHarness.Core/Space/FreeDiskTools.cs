using System.Text.Json;
using System.Text.Json.Nodes;
using DssHarness.Core.Agents;
using DssHarness.Core.Agents.Runtime;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Json;
using DssHarness.Core.Output;
using DssHarness.Core.Results;

namespace DssHarness.Core.Space;

/// <summary>
/// <c>free-disk</c> to a person's own agent, by the server they registered: a list the agent may read, and a deletion only the
/// person decides, item by item, in a form their client shows them. The agent names ids of a listing and nothing else; what the
/// person leaves unticked stays, and a client that cannot ask deletes nothing.
/// </summary>
/// <param name="service">Finds and deletes.</param>
/// <param name="ancestry">Tells a server started under an agent of a run, which is given neither tool.</param>
/// <param name="environment">Reads this process's environment, where an agent's mark is looked for.</param>
public sealed class FreeDiskTools(FreeDiskService service, AgentAncestry ancestry, Func<string, string?> environment)
{
    /// <summary>The tool that lists.</summary>
    public const string ListTool = "free_disk_list";

    /// <summary>The tool that deletes what the person ticks.</summary>
    public const string DeleteTool = "free_disk_delete";

    /// <summary>The two tools, as a client is told them.</summary>
    internal static IReadOnlyList<AgentToolDefinition> Definitions { get; } =
    [
        new(
            ListTool,
            AgentCapability.Read,
            Barrier: false,
            "Lists what the repositories of the person's machine hold that can go - records of runs that are over, builds, copies, worktrees, ended orchestrators, caches - "
                + "each with its id, size, last use, whether it is recommended and why. Deletes nothing. 'undecided' names repositories the person has not said they keep or not: "
                + "tell them so first; nothing of those is recommended until they say it themselves in a terminal. The largest are given each by itself and the smaller of a kind as one count: "
                + "with that 'listing', a 'kind' and 'from', it gives the items of that kind, the largest first, a page a call, and looks at nothing anew.",
            """{"type":"object","properties":{"machines":{"type":"array","items":{"type":"string"},"description":"Other machines beside this one: 'all', or names as 'ssh vps' and 'wsl Ubuntu'. None for this machine alone."},"older_than_days":{"type":"integer","minimum":0,"description":"Recommend only what was not used for this many days; 14 where it is not given."},"listing":{"type":"string","description":"With kind: the listing whose items to give, as the list named it."},"kind":{"type":"string","description":"The kind of items to give, as the list names it."},"from":{"type":"integer","minimum":1,"description":"The first item of the page, as the last page named the next; 1 where it is not given."}},"additionalProperties":false}"""),
        new(
            DeleteTool,
            AgentCapability.Run,
            Barrier: true,
            $"Asks the person, in a form their client shows, which of the items named may be deleted, and deletes only those they tick, each looked at again first. "
                + $"Takes the 'listing' a {ListTool} answer named less than a day before, and ids of its items; no paths and no patterns.",
            """{"type":"object","properties":{"listing":{"type":"string","description":"The listing, as the list named it."},"ids":{"type":"array","items":{"type":"string"},"minItems":1,"description":"The items to ask the person about, by their ids in it."}},"required":["listing","ids"],"additionalProperties":false}"""),
    ];

    /// <summary>The tools for the client whose person is <paramref name="person"/>; <see langword="null"/> where the server runs under an agent of a run.</summary>
    /// <param name="person">The person.</param>
    /// <param name="version">This tool's version.</param>
    /// <param name="cancellationToken">Stops the asking of whom the server runs under.</param>
    internal async Task<IServedTools?> ForAsync(McpPerson person, string version, CancellationToken cancellationToken)
        => (await ancestry.UnderAnAgentAsync(environment, cancellationToken).ConfigureAwait(false)).TakenForAnAgents ? null : new Served(service, person, version);

    /// <summary>The two tools over one client.</summary>
    private sealed class Served(FreeDiskService service, McpPerson person, string version) : IServedTools
    {
        public IReadOnlyList<AgentToolDefinition> Tools => Definitions;

        public string ToolVersion => version;

        public async Task<AgentToolCallResult> ServeAsync(AgentToolCallRequest call, CancellationToken cancellationToken)
        {
            try
            {
                var input = (JsonObject)JsonDepth.ParseNode(call.Input)!;
                var (ok, text) = call.Name == ListTool ? await ListedAsync(input, cancellationToken).ConfigureAwait(false) : await DeletedAsync(input, cancellationToken).ConfigureAwait(false);

                return new AgentToolCallResult(call.Id, ok, text, File: null, Ran: ok);
            }
            catch (Exception ex) when (!KnownCauses.Stop(ex))
            {
                // What a call met is its answer, and the server stands for the next.
                return new AgentToolCallResult(call.Id, Ok: false, $"{call.Name} failed: {KnownCauses.Words(ex)}", File: null, Ran: false);
            }
        }

        private async Task<(bool Ok, string Text)> ListedAsync(JsonObject input, CancellationToken cancellationToken)
        {
            if (Unknown(input, "machines", "older_than_days", "listing", "kind", "from") is { } unknown)
            {
                return (false, unknown);
            }

            if (input["listing"] is not null || input["kind"] is not null || input["from"] is not null)
            {
                return Paged(input);
            }

            var days = FreeDiskService.DefaultUnusedDays;

            if (input["older_than_days"] is { } given && (given is not JsonValue value || !value.TryGetValue(out days) || days < 0))
            {
                return (false, "older_than_days is a number of days, 0 or more");
            }

            if (Texts(input, "machines") is not { } machines)
            {
                return (false, "machines is a list of names");
            }

            var listing = await service.ListAsync([], days, cancellationToken, [.. machines.Where(name => name != SpaceMachines.Here)]).ConfigureAwait(false);

            return (true, FreeDiskReports.Digest(listing, service.BytesOf));
        }

        /// <summary>A page of the items of one kind, of a listing that stands.</summary>
        private (bool Ok, string Text) Paged(JsonObject input)
        {
            var from = 1;

            return input["listing"] is not JsonValue named || !named.TryGetValue<string>(out var token) || token.Length == 0
                || input["kind"] is not JsonValue told || !told.TryGetValue<string>(out var word) || !Enum.GetNames<SpaceKind>().Contains(word, StringComparer.Ordinal)
                || (input["from"] is { } first && (first is not JsonValue number || !number.TryGetValue(out from) || from < 1))
                ? (false, $"a page is asked by the listing's name, a kind - {ReportText.Listed(Enum.GetNames<SpaceKind>(), "or")} - and from, a number from 1")
                : (true, FreeDiskReports.Page(service.Standing(token), Enum.Parse<SpaceKind>(word), from));
        }

        private async Task<(bool Ok, string Text)> DeletedAsync(JsonObject input, CancellationToken cancellationToken)
        {
            if (Unknown(input, "listing", "ids") is { } unknown)
            {
                return (false, unknown);
            }

            if (input["listing"] is not JsonValue named || !named.TryGetValue<string>(out var token) || token.Length == 0 || Texts(input, "ids") is not { Count: > 0 } ids)
            {
                return (false, "listing is the listing's name and ids a list of its items' ids, one or more");
            }

            var (_, chosen) = service.Chosen(token, ids);

            if (!person.CanBeAsked)
            {
                return (false, $"Nothing was deleted: this client cannot ask its person, who alone decides. They can type: {ToolPackage.Command} {FreeDiskService.CommandName} --listing {token} --delete {string.Join(',', chosen.Select(choice => choice.Id))}");
            }

            var answer = await person.AskAsync(
                $"Delete from your disk? Tick each item to delete: {ReportText.Counted(chosen.Count, "item")}, {DiskSpace.Size(service.BytesOf(chosen))} together. This cannot be undone.",
                Form(chosen),
                cancellationToken).ConfigureAwait(false);
            IReadOnlyList<string> ticked = answer is null ? [] : [.. chosen.Select(choice => choice.Id).Where(id => answer[id] is JsonValue tick && tick.GetValueKind() == JsonValueKind.True)];

            if (ticked.Count == 0)
            {
                return (true, "Nothing was deleted: the person chose nothing.");
            }

            var removed = await service.RemoveAsync(token, ticked, cancellationToken).ConfigureAwait(false);

            return (true, FreeDiskReports.Render(removed, removed.Of!, json: true).Data[0]);
        }

        /// <summary>One tick an item, none set: members of MCP's plainest kind, which every client that asks can show.</summary>
        private static JsonObject Form(IReadOnlyList<SpaceChoice> chosen)
            => new()
            {
                ["type"] = "object",
                ["properties"] = new JsonObject(chosen.Select(choice => KeyValuePair.Create(choice.Id, (JsonNode?)new JsonObject
                {
                    ["type"] = "boolean",
                    ["title"] = $"{(choice.Item.Bytes is { } bytes ? DiskSpace.Size(bytes) : "size not known")}: {choice.Item.What}",
                    ["description"] = $"{FreeDiskReports.Placed(choice.Host, choice.Item.Path)} - {choice.Item.Why}",
                    ["default"] = false,
                }))),
            };

        private static string? Unknown(JsonObject input, params string[] members)
            => input.Select(member => member.Key).FirstOrDefault(member => !members.Contains(member, StringComparer.Ordinal)) is { } other
                ? $"there is no '{other}' here: {ReportText.Listed(members.Select(member => $"'{member}'"), "and")} are what it takes"
                : null;

        /// <summary>The texts of a member that is a list of them, none where it is not given; <see langword="null"/> where it is anything else.</summary>
        private static IReadOnlyList<string>? Texts(JsonObject input, string member)
        {
            if (input[member] is not { } given)
            {
                return [];
            }

            var texts = new List<string>();

            foreach (var one in given as JsonArray ?? [null])
            {
                if (one is not JsonValue value || !value.TryGetValue<string>(out var text))
                {
                    return null;
                }

                texts.Add(text);
            }

            return texts;
        }
    }
}
