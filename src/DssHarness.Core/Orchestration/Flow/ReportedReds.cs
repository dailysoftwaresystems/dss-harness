using System.Text.Json.Nodes;
using DssHarness.Core.Agents;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Output;
using DssHarness.Core.Results;
using DssHarness.Core.Runs;
using DssHarness.Core.Schemas;
using DssHarness.Core.Testing;
using DssHarness.Core.Testing.Affected;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>A test a call was red by that an agent cites for an issue it reports (<see cref="FlowPreExistingReport.Cited"/>).</summary>
/// <param name="Leg">The leg the call measured.</param>
/// <param name="Test">The test, as the call's ledger names it.</param>
public sealed record FlowCitedRed(string Leg, LegRedTest Test);

/// <summary>How one cited test came out on the run's base commit (<see cref="AgainOutcomes"/>, <see cref="FlowProofOutcomes"/>).</summary>
/// <param name="Leg">Its leg.</param>
/// <param name="Test">Its name.</param>
/// <param name="First">How it came out, its leg built there.</param>
/// <param name="Again">How it came out there once more.</param>
public sealed record FlowCitedCame(string Leg, string Test, string First, string Again)
{
    /// <summary>Whether it was red there, twice.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsRed => First == AgainOutcomes.Red && Again == AgainOutcomes.Red;

    /// <summary>Whether what is red of it is no older problem: it passed there twice, or is not there at all.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsNotOlder => First == AgainOutcomes.Absent || (First == AgainOutcomes.Passed && Again == AgainOutcomes.Passed);
}

/// <summary>
/// What the engine's own runs, which ask no model, found on the run's base commit of the red tests an agent's report of an older issue
/// cites: a triage's agent is asked only where they do not already say that the issue is none. Which tests those are is read of
/// the records of the calls the report cites, never of its words; a report that cites no red test is triaged as it stands.
/// </summary>
/// <param name="Commit">The base commit they ran on.</param>
/// <param name="Tests">How each came out.</param>
public sealed record ReportedReds(string Commit, IReadOnlyList<FlowCitedCame> Tests)
{
    /// <summary>The record's name in the triage's own directory, so a later attempt runs nothing again.</summary>
    public const string FileName = "reported-reds.json";

    /// <summary>The directory beside it that holds each run's ledger.</summary>
    public const string DirectoryName = "reported-reds";

    /// <summary>Whether the issue is none that was there before the run: not one of the tests that show it was red there.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool FallsAway => Tests.Count > 0 && Tests.All(test => test.IsNotOlder);

    /// <summary>The red tests the calls cited in <paramref name="evidence"/> ran, each leg's once, in the order cited.</summary>
    /// <param name="fileSystem">Reads each call's ledger.</param>
    /// <param name="evidence">An issue's evidence, its citations filled in.</param>
    /// <param name="calls">Answers a call by its number; null for none.</param>
    /// <param name="steps">The directory that holds each step of the agent's.</param>
    public static IReadOnlyList<FlowCitedRed> CitedIn(IFileSystem fileSystem, JsonNode? evidence, Func<int, AgentCitedCall?> calls, string steps)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentNullException.ThrowIfNull(calls);

        var cited = new List<FlowCitedRed>();
        var held = new HashSet<(string Leg, string Test)>();

        foreach (var number in NumbersIn(evidence))
        {
            if (calls(number) is not { Tool: AgentMeasureSupport.ToolName } call)
            {
                continue;
            }

            LedgerDocument? ledger;

            try
            {
                ledger = FlowStepLedgers.Read(fileSystem, AgentMeasureSupport.RecordsOf(Path.Combine(steps, call.Step), call.Id), step: null);
            }
            catch (Exception unread) when (KnownCauses.Answerable(unread) || KnownCauses.FileFailure(unread))
            {
                // What it showed cannot be told: the issue is triaged as one that cites no test.
                continue;
            }

            foreach (var leg in ledger?.Legs ?? [])
            {
                cited.AddRange((leg.Red?.Tests ?? []).Where(test => leg.Leg is not null && held.Add((leg.Leg, test.Name))).Select(test => new FlowCitedRed(leg.Leg!, test)));
            }
        }

        return cited;
    }

    /// <summary>
    /// Whether an issue's evidence is nothing but calls of the leg tools that ended by what no change of the code mends - this tool refused, or the machine did not
    /// let them run (<see cref="AgentLegCalls.ShowsNothingOfTheCode"/>): it shows no problem of the code, and no triage is begun for it. False where one
    /// other call is cited beside them, and where none is.
    /// </summary>
    /// <param name="fileSystem">Reads each call's record.</param>
    /// <param name="evidence">An issue's evidence, its citations filled in.</param>
    /// <param name="calls">Answers a call by its number; null for none.</param>
    /// <param name="steps">The directory that holds each step of the agent's.</param>
    public static bool RestsOnARefusal(IFileSystem fileSystem, JsonNode? evidence, Func<int, AgentCitedCall?> calls, string steps)
    {
        ArgumentNullException.ThrowIfNull(calls);

        var cited = NumbersIn(evidence).ToList();

        return cited.Count > 0 && cited.All(number => calls(number) is { } call && AgentLegCalls.ShowsNothingOfTheCode(fileSystem, steps, call));
    }

    /// <summary>The numbers of the calls <paramref name="evidence"/> cites, each once.</summary>
    private static IEnumerable<int> NumbersIn(JsonNode? evidence)
        => (evidence as JsonArray ?? []).OfType<JsonObject>().Select(item => JsonSchemaSubset.Integer(item[JsonSchemaSubset.CitedMembers.Call])).OfType<int>().Distinct();

    /// <summary>
    /// Runs <paramref name="cited"/> twice in the triage's tree, which stands on <paramref name="commit"/>: each leg built there first,
    /// then once more on that build - or what an attempt before this one found of the same tests there.
    /// </summary>
    /// <param name="fileSystem">Keeps the record.</param>
    /// <param name="directory">The triage's own directory.</param>
    /// <param name="commit">The run's base commit.</param>
    /// <param name="cited">The tests.</param>
    /// <param name="run">Runs the legs' tests given their records' place, building first or not; null where nothing ran.</param>
    /// <param name="cancellationToken">Stops the runs.</param>
    public static async Task<ReportedReds> FindAsync(
        IFileSystem fileSystem,
        string directory,
        string commit,
        IReadOnlyList<FlowCitedRed> cited,
        Func<string, IReadOnlyDictionary<string, AgainAsk>, bool, CancellationToken, Task<LegRunResult?>> run,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentNullException.ThrowIfNull(cited);
        ArgumentNullException.ThrowIfNull(run);

        var file = Path.Combine(directory, FileName);

        if (Kept(fileSystem, file) is { } kept && kept.Commit == commit && kept.Tests.Select(test => (test.Leg, test.Test)).SequenceEqual(cited.Select(each => (each.Leg, each.Test.Name))))
        {
            return kept;
        }

        var asks = cited.GroupBy(each => each.Leg, StringComparer.Ordinal).ToDictionary(leg => leg.Key, leg => new AgainAsk([.. leg.Select(each => each.Test)]), StringComparer.Ordinal);
        var first = await CameAsync(1).ConfigureAwait(false);
        var again = await CameAsync(2).ConfigureAwait(false);
        var found = new ReportedReds(commit, [.. cited.Select((each, at) => new FlowCitedCame(each.Leg, each.Test.Name, first[at], again[at]))]);

        JsonStateFile.Write(fileSystem, file, found, cancellationToken);

        return found;

        async Task<IReadOnlyList<string>> CameAsync(int which)
        {
            Dictionary<string, LedgerLine> lines;

            try
            {
                var ran = await run(Path.Combine(directory, DirectoryName, which.ToString(System.Globalization.CultureInfo.InvariantCulture)), asks, which > 1, cancellationToken).ConfigureAwait(false);
                lines = (ran?.Report.Lines ?? []).GroupBy(line => line.Leg, StringComparer.Ordinal).ToDictionary(leg => leg.Key, leg => leg.First(), StringComparer.Ordinal);
            }
            catch (HarnessException refused) when (KnownCauses.Answerable(refused))
            {
                // Nothing is told of them, so nothing falls away: the agent is asked.
                lines = [];
            }

            return [.. cited.Select(each => RedProof.Came(lines.GetValueOrDefault(each.Leg), each.Test.Name, whole: false, build: false))];
        }
    }

    /// <summary>What an attempt before kept; null where there is none, or it does not read.</summary>
    private static ReportedReds? Kept(IFileSystem fileSystem, string file)
    {
        try
        {
            return fileSystem.IsFileOrUnlooked(file) ? JsonStateFile.Read<ReportedReds>(fileSystem, file) : null;
        }
        catch (Exception unread) when (KnownCauses.Answerable(unread) || KnownCauses.FileFailure(unread) || unread is System.Text.Json.JsonException)
        {
            return null;
        }
    }

    /// <summary>What was found, for the triage's agent, where the issue does not fall away.</summary>
    public string Said()
        => $"The engine ran the red tests this issue's evidence cites on the base commit, which your tree is, twice; you need not run them again. {Told()}"
            + (Tests.Any(test => test.IsRed) ? string.Empty : " None was red there both times, so this does not prove the issue.");

    private string Told() => string.Join(" ", Tests.Select(test => $"'{test.Test}' on leg '{test.Leg}': {(test.First == test.Again ? $"{test.First} both times" : $"{test.First}, then {test.Again}")}."));

    /// <summary>
    /// The triage's answer where the issue falls away (<see cref="FallsAway"/>), as its agent would give it: the course <c>unproven</c>, with what the runs showed.
    /// </summary>
    /// <param name="issue">The issue.</param>
    public JsonObject Answer(FlowPreExistingReport issue)
    {
        ArgumentNullException.ThrowIfNull(issue);

        const string Why = "The engine ran the red tests its report cites on the base commit, and none was red there: what is red is of this run's own changes, and no older issue.";

        return new JsonObject
        {
            ["course"] = "unproven",
            ["title"] = issue.Title,
            ["description"] = issue.Description,
            ["where"] = new JsonArray(issue.Where),
            ["proof"] = new JsonObject { ["shows"] = Told() },
            ["kind"] = new JsonObject { ["says"] = string.Empty, ["sites"] = new JsonArray(), ["searches"] = new JsonArray(), ["others"] = new JsonArray() },
            ["solution"] = string.Empty,
            ["other"] = string.Empty,
            ["days"] = 0,
            ["size"] = new JsonObject { ["judged"] = OlderIssueSize.Small, ["why"] = Why, ["files"] = new JsonArray(), ["build"] = string.Empty, ["measureFirst"] = new JsonArray() },
            ["workaround"] = new JsonObject { ["does"] = string.Empty, ["days"] = 0, ["leaves"] = string.Empty },
            ["priority"] = string.Empty,
            ["blocks"] = false,
            ["critical"] = false,
            ["why"] = Why,
            ["duplicates"] = string.Empty,
            ["joins"] = string.Empty,
        };
    }
}
