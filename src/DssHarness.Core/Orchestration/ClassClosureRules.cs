using System.Globalization;
using System.Text.Json.Nodes;
using DssHarness.Core.Json;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Output;
using DssHarness.Core.Results;

namespace DssHarness.Core.Orchestration;

/// <summary>The exits a <c>class-closure</c> check fails with: its record's problems (1), and a home audit it requires (2).</summary>
public static class ClassClosureExit
{
    /// <summary>The record has problems: the repair is <c>close-class</c>, which goes on with the implementation.</summary>
    public const int Findings = 1;

    /// <summary>
    /// The record holds no home audit where one is required - the home was touched by other work: the repair is
    /// <c>home-audit</c>, not a closing of the record.
    /// </summary>
    public const int HomeAudit = 2;
}

/// <summary>
/// One class a plan declares an item decides, as the plan's own check reads it: its id, its invariant, its one home, its
/// sites, its searches and its universe - the shape <c>plan.schema.json</c> holds as <c>closureClass</c>.
/// </summary>
/// <param name="Id">Its id, unique in the plan.</param>
/// <param name="Invariant">What it decides, in one sentence.</param>
/// <param name="HomePath">The file its one home is declared in, from the tree's root, read as the plan check reads it: either separator, made forward (<see cref="ClassClosureReading.PathOf"/>).</param>
/// <param name="HomeSymbol">The symbol its one home is declared as.</param>
/// <param name="Sites">Each path it is decided at today, read as <paramref name="HomePath"/> is: the file, the symbol, and what the plan says of it after.</param>
/// <param name="Axes">The names of the axes its universe says apply (<see cref="ClassClosureReading.PlannedAxes"/>): those it ranges over.</param>
public sealed record PlannedClass(
    string Id,
    string Invariant,
    string HomePath,
    string HomeSymbol,
    IReadOnlyList<(string Path, string Symbol, string? Then)> Sites,
    IReadOnlyList<string> Axes)
{
    /// <summary>
    /// The class <paramref name="node"/> declares, or <see langword="null"/> where it is not an object: the plan's own
    /// check has held its shape, so this reads without judging it again.
    /// </summary>
    /// <param name="node">One entry of a plan item's <c>classes</c>.</param>
    public static PlannedClass? In(JsonNode? node)
        => node is JsonObject entry && Text(entry["id"]) is { } id && entry["home"] is JsonObject home
            ? new PlannedClass(
                id,
                Text(entry["invariant"]) ?? string.Empty,
                ClassClosureReading.PathOf(Text(home["path"])),
                Text(home["symbol"]) ?? string.Empty,
                ReadSites(entry["sites"] as JsonArray),
                ReadAxes(entry["universe"] as JsonObject))
            : null;

    private static IReadOnlyList<(string Path, string Symbol, string? Then)> ReadSites(JsonArray? sites)
    {
        var read = new List<(string, string, string?)>();

        foreach (var node in sites ?? [])
        {
            if (node is JsonObject site && Text(site["path"]) is { } path)
            {
                read.Add((ClassClosureReading.PathOf(path), Text(site["symbol"]) ?? string.Empty, Text(site["then"])));
            }
        }

        return read;
    }

    private static IReadOnlyList<string> ReadAxes(JsonObject? universe)
        => [.. ClassClosureReading.PlannedAxes(universe).Where(axis => axis.Applies).Select(axis => axis.Name)];

    private static string? Text(JsonNode? node) => ClassClosureReading.Text(node);
}

/// <summary>
/// One axis of a class's universe as a plan answers it (<see cref="ClassClosureReading.PlannedAxes"/>), in the one shape
/// <c>plan.schema.json</c>'s <c>axis</c> answers every axis in: its name, the values the repository declares for it, where
/// it declares them, and why the decision does not range over it.
/// </summary>
/// <param name="Name">The axis: the member of the universe that answers it, or a further axis's own name.</param>
/// <param name="Values">The values it ranges over; empty where the plan says it does not apply.</param>
/// <param name="DeclaredIn">Where the repository declares the values, as the plan says it; empty where it says nothing.</param>
/// <param name="Why">Why the decision does not range over it, as the plan says it; empty where it says nothing.</param>
public sealed record UniverseAxis(string Name, IReadOnlyList<string> Values, string DeclaredIn, string Why)
{
    /// <summary>Whether the decision ranges over it: exactly where the plan names its values.</summary>
    public bool Applies => Values.Count > 0;
}

/// <summary>What the closing models read of the JSON they are handed, written once.</summary>
internal static class ClassClosureReading
{
    /// <summary>The member of a plan's universe that holds the further axes its closure text names, each by its name.</summary>
    public const string Further = "further";

    /// <summary>
    /// The axes of a class's universe as a plan answers them - <c>plan.schema.json</c>'s <c>universe</c>, whose schema has
    /// it answer every axis the closure text lists, each by a member of its own in the one shape of an axis
    /// (<c>axis</c>: values, declaredIn, why): each member that holds an axis's answer - an object - by its name, in the
    /// order the plan writes them, then each further axis by its own name. An axis applies exactly where its answer names
    /// values (<see cref="UniverseAxis.Applies"/>); none where the universe holds no object.
    /// </summary>
    /// <param name="universe">The class's <c>universe</c>, as the plan holds it.</param>
    public static IReadOnlyList<UniverseAxis> PlannedAxes(JsonObject? universe)
    {
        var read = new List<UniverseAxis>();

        if (universe is null)
        {
            return read;
        }

        foreach (var (name, answer) in universe)
        {
            if (answer is JsonObject answered)
            {
                read.Add(AxisOf(name, answered));
            }
        }

        foreach (var node in universe[Further] as JsonArray ?? [])
        {
            if (node is JsonObject further && Text(further["name"]) is { } name && further["answer"] is JsonObject answered)
            {
                read.Add(AxisOf(name, answered));
            }
        }

        return read;

        static UniverseAxis AxisOf(string name, JsonObject answer)
            => new(
                name,
                answer["values"] is JsonArray values ? [.. values.Select(Text).OfType<string>()] : [],
                Text(answer["declaredIn"]) ?? string.Empty,
                Text(answer["why"]) ?? string.Empty);
    }

    /// <summary>
    /// The names of the axes a closing record says the work covered - <c>implement.schema.json</c>'s <c>universe.axes</c>,
    /// each by the name the class's universe gives it - or none where it holds no object.
    /// </summary>
    /// <param name="universe">The record's <c>universe</c>.</param>
    public static IReadOnlyList<string> RecordedAxes(JsonObject? universe)
    {
        var read = new List<string>();

        foreach (var node in universe?["axes"] as JsonArray ?? [])
        {
            if (Text(node?["name"]) is { } name)
            {
                read.Add(name);
            }
        }

        return read;
    }

    /// <summary>The text a node holds, or null where it holds none.</summary>
    public static string? Text(JsonNode? node)
        => node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    /// <summary>
    /// A class's path - a home's or a site's, of the plan or of the record - as the plan check reads it: either separator,
    /// made forward, read past at either end (<see cref="Repository.PathPatterns.Normalize"/>), so git's spelling of the
    /// file and the one the plan check took are one; empty where none is given.
    /// </summary>
    /// <param name="path">The path as it is written.</param>
    public static string PathOf(string? path) => Repository.PathPatterns.Normalize(path);
}

/// <summary>
/// How a count a closing record holds is read - a class's cells pinned as its record says them, a hotspot's touches and a
/// class's rounds reopened as a check's or a routing's output holds them: the one bound of each, wherever the record is
/// read. A count is a whole JSON number of none or more, none where the record holds no such member - a member that holds
/// null is no count, refused as a text is; a count of times
/// something happened that a record holds only where it happened - a hotspot's touches - is one of one or more, a
/// member that holds none refused, so no record names a hotspot touched never. A whole number is one as the schema's
/// <c>integer</c> reads it (<see cref="Schemas.JsonSchemaSubset.Integer"/>), <c>7.0</c> the count 7. An agent's answer is held
/// to it at the door - its schema gives each count a least of 0 and a most of what a count holds - so one below none, or
/// anything but a whole number - a text, a fraction, a number past what a count holds - is no count any step answers: a record that holds one -
/// a stored output changed by hand, a manual lane's <c>closure.json</c> - is refused where the check that judges it or a
/// fold reads it, in the same words whatever it holds, naming what holds it, the count as it stands and where, never read
/// as none or guessed at, as a record of the run whose counts are negative is, and so is a hotspot's touches or a class's
/// rounds, which the harness writes, wherever it is read. A fold, which says every problem it meets in one list, reads the
/// same refusal as one problem of it (<see cref="Read"/>); the run's report and its words, which make what they make all the
/// same, always say a class's cells pinned a check's output holds as no count uncounted, whoever wrote the output - an
/// earlier release, which no door held to its counts, or a hand that changed it, which no reader can tell from an earlier
/// release's - in a note of the same words (<see cref="ClosureCountUnread.Note"/>), never refused, for records an earlier
/// release wrote read forever.
/// </summary>
/// <param name="Held">What holds the record, as the refusal of a count it holds begins: <c>The output of '&lt;step&gt;'</c>.</param>
/// <param name="Making">
/// What is being made of the record, as that refusal says it is not - <c>the run's report</c>, <c>'{run.counts}'</c>, a
/// check's judgement, a fold: what the refusal leaves unmade, and only that, wherever it is met.
/// </param>
public sealed record ClosureCounts(string Held, string Making)
{
    /// <summary>
    /// The count <paramref name="holder"/> holds as <paramref name="member"/>; none where it holds no such member and none
    /// is a count it may hold.
    /// </summary>
    /// <param name="holder">The object that holds the count.</param>
    /// <param name="at">Where <paramref name="holder"/> stands in the document that holds it, as its reader walked to it.</param>
    /// <param name="member">The count's member.</param>
    /// <param name="least">The least it may be: 0 for a count, 1 for how many times what the record names happened.</param>
    /// <exception cref="HarnessException">The member holds no whole number of <paramref name="least"/> or more (<see cref="HarnessExit.Refused"/>).</exception>
    public int Of(JsonObject holder, JsonPlace at, string member, int least = 0)
    {
        var (count, unread) = Read(holder, at, member, least);

        return unread is null ? count : throw new HarnessException(HarnessExit.Refused, unread.Refusal);
    }

    /// <summary>
    /// The count <paramref name="holder"/> holds as <paramref name="member"/>, as <see cref="Of"/> reads it, or why it holds
    /// none - for a reader that says every problem it meets in one list, a fold, rather than refusing at the first. The
    /// count's place is its holder's, as its reader walked to it, and the member: spelt by the one owner of a document's
    /// places (<see cref="JsonPlace"/>), as a schema's problem of the same place is, and made in steps of the place's depth
    /// alone, never by a search of what holds it.
    /// </summary>
    /// <param name="holder">The object that holds the count.</param>
    /// <param name="at">Where <paramref name="holder"/> stands in the document that holds it, as its reader walked to it.</param>
    /// <param name="member">The count's member.</param>
    /// <param name="least">The least it may be: 0 for a count, 1 for how many times what the record names happened.</param>
    /// <returns>The count, and null; or 0 and why the member holds no count, where it holds none.</returns>
    public (int Count, ClosureCountUnread? Unread) Read(JsonObject holder, JsonPlace at, string member, int least = 0)
    {
        ArgumentNullException.ThrowIfNull(holder);
        ArgumentNullException.ThrowIfNull(at);
        ArgumentOutOfRangeException.ThrowIfNegative(least);

        // A member that holds null is there and holds no count, as a text does - only one the record does not hold is none.
        var there = holder.TryGetPropertyValue(member, out var held);

        switch (held)
        {
            case null when !there && least == 0:
                return (0, null);
            case JsonValue value when Schemas.JsonSchemaSubset.Integer(value) is { } count && count >= least:
                return (count, null);
            default:
                return (0, Unread(at.Member(member), there, held, least));
        }
    }

    /// <summary>
    /// The count <paramref name="entry"/> holds as <paramref name="member"/> of the object it holds as
    /// <paramref name="holder"/> - a class's cells pinned, of its record's <c>universe</c> - as <see cref="Read"/> reads it:
    /// a holder the entry does not hold holds no count, read as a member it does not hold is; one it holds that is no object -
    /// null, a text, a list - holds no count either, refused where it stands as a count that is no whole number is, never
    /// read as an empty holder whose count is none.
    /// </summary>
    /// <param name="entry">The object that holds the holder.</param>
    /// <param name="at">Where <paramref name="entry"/> stands in the document that holds it, as its reader walked to it.</param>
    /// <param name="holder">The holder's member.</param>
    /// <param name="member">The count's member, of the holder.</param>
    /// <param name="least">The least it may be: 0 for a count, 1 for how many times what the record names happened.</param>
    /// <returns>The count, and null; or 0 and why the holder or its member holds no count, where it holds none.</returns>
    public (int Count, ClosureCountUnread? Unread) ReadWithin(JsonObject entry, JsonPlace at, string holder, string member, int least = 0)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(at);

        var there = entry.TryGetPropertyValue(holder, out var held);

        return held switch
        {
            JsonObject within => Read(within, at.Member(holder), member, least),
            null when !there => Read([], at.Member(holder), member, least),
            _ => (0, Unread(at.Member(holder), there, held, least)),
        };
    }

    /// <summary>
    /// Why what stands at <paramref name="place"/> holds no count of <paramref name="least"/> or more, in the one set of words
    /// of every count a closing record holds: what holds the record, what stands there as JSON writes it - <c>null</c> for a
    /// member that holds null, <c>nothing</c> for one not there - and where, and what is not made of it.
    /// </summary>
    private ClosureCountUnread Unread(JsonPlace place, bool there, JsonNode? held, int least)
    {
        var said = $"{Held} counts {(there ? held?.ToText() ?? "null" : "nothing")} at '{place.Path()}', no whole number of "
            + $"{(least == 0 ? "none" : least == 1 ? "one" : least.ToString(CultureInfo.InvariantCulture))} or more, and a record is never guessed at";

        return new ClosureCountUnread(place, $"{said}: {Making} is not made of it.", $"{said}: {Making} leaves it out of its counts, saying it uncounted");
    }
}

/// <summary>
/// Why a closing record holds no count where it holds one (<see cref="ClosureCounts.Read"/>): the refusal
/// <see cref="ClosureCounts.Of"/> throws, and where the count stands.
/// </summary>
/// <param name="Place">Where the count stands in the document that holds it: the place a schema's problem of the same count is of (<see cref="Schemas.JsonSchemaProblem.At"/>), both spelt by <see cref="JsonPlace.Path"/>.</param>
/// <param name="Refusal">The refusal, whole: what holds the record, the count as JSON writes it and where, and what is not made of it.</param>
/// <param name="Note">
/// The same count said by a reader that makes what it makes all the same, the count left out - the run's report and its
/// words, of a check's output's cells pinned, whoever wrote the output - an earlier release or a hand that changed it
/// (<see cref="ClassClosureRecord.Read"/>): what holds the record, the count as JSON writes it and where, and that what is
/// made leaves it out of its counts, saying it uncounted.
/// </param>
public sealed record ClosureCountUnread(JsonPlace Place, string Refusal, string Note)
{
    /// <summary>
    /// The counts of <paramref name="unread"/> that no problem of <paramref name="said"/> already says - for a reader that
    /// says a record's schema problems and its counts in one list, a fold, so each count is said once: the same count is the
    /// same place in the record, never words alike. The places the problems are of are gathered once and each count looks
    /// its own up, so the work is linear in the problems and the counts, never the one times the other.
    /// </summary>
    /// <param name="said">The problems the record's schema said of it, each with its place.</param>
    /// <param name="unread">The counts of the record that do not read, each with its place, in the order they are to be said.</param>
    /// <returns>The counts no problem said, in their order.</returns>
    public static IReadOnlyList<ClosureCountUnread> Unsaid(IReadOnlyList<Schemas.JsonSchemaProblem> said, IReadOnlyList<ClosureCountUnread> unread)
    {
        ArgumentNullException.ThrowIfNull(said);
        ArgumentNullException.ThrowIfNull(unread);

        var placed = Work.Each(said).Select(problem => problem.At.Path()).ToHashSet(StringComparer.Ordinal);

        return [.. Work.Each(unread).Where(count => !placed.Contains(count.Place.Path()))];
    }
}

/// <summary>
/// One class's closing record, as the implement step's answer holds it: the shape <c>implement.schema.json</c> requires of
/// every entry of <c>closure</c>, read here as one model so the check that judges it and the fold that judges a manual
/// lane's <c>closure.json</c> read the same thing.
/// </summary>
/// <param name="Class">The class it closes, by the id the plan knows it by.</param>
/// <param name="Invariant">What the class decides, in one sentence.</param>
/// <param name="HomePath">The file its home is declared in, from the tree's root, read as a plan's is: either separator, made forward (<see cref="ClassClosureReading.PathOf"/>).</param>
/// <param name="HomeSymbol">The symbol its home is declared as.</param>
/// <param name="HomeMoved">Why the work moved the home off the one the plan named, where it says so; null where it says nothing.</param>
/// <param name="Sites">Each path it was decided at, read as <paramref name="HomePath"/> is: the file, the symbol, what decided there before, and what decides there after.</param>
/// <param name="Searches">
/// Each search the data was searched by: the call that made it - by its number, or by its id as a workflow of an earlier
/// release has it cited, or a manual lane's command line - and the data, where the record says it beside the call.
/// </param>
/// <param name="Axes">The names of the axes of the universe the record pins, as the class's universe names them (<see cref="ClassClosureReading.RecordedAxes"/>).</param>
/// <param name="CellsPinned">How many cells of the universe the pin covers, as the record says it; null where the count does not read (<see cref="Read"/>).</param>
/// <param name="PinTests">Each test the pin names.</param>
/// <param name="ArmId">The arm that proves the class closed, where one is named.</param>
/// <param name="ArmWhy">Why no arm is named, where none is.</param>
/// <param name="Neighbours">
/// Each neighbour (<see cref="ClassClosureNeighbour"/>).
/// </param>
/// <param name="Claim">The closing claim: the universe, never a case.</param>
/// <param name="HomeAudit">The home audit's record, where one was made.</param>
public sealed record ClassClosureRecord(
    string Class,
    string Invariant,
    string HomePath,
    string HomeSymbol,
    string? HomeMoved,
    IReadOnlyList<(string Path, string Symbol, string Before, string After)> Sites,
    IReadOnlyList<(string Data, string Call)> Searches,
    IReadOnlyList<string> Axes,
    int? CellsPinned,
    IReadOnlyList<string> PinTests,
    string? ArmId,
    string? ArmWhy,
    IReadOnlyList<ClassClosureNeighbour> Neighbours,
    string Claim,
    ClassHomeAudit? HomeAudit)
{
    /// <summary>What decides at a site after the work where the site is the home itself.</summary>
    public const string Home = "home";

    /// <summary>What decides at a site after the work where the site now reads its home: the decision consolidated there.</summary>
    public const string ReadsHome = "reads-home";

    /// <summary>What decides at a site after the work where the site is gone.</summary>
    public const string Deleted = "deleted";

    /// <summary>What a neighbour's measurement showed where none was made, with the reason.</summary>
    public const string Unmeasured = "unmeasured";

    /// <summary>How many of its sites now read their home: the decisions consolidated into it.</summary>
    public int SitesConsolidated => Sites.Count(site => site.After == ReadsHome);

    /// <summary>How many of its sites the work deleted.</summary>
    public int SitesDeleted => Sites.Count(site => site.After == Deleted);

    /// <summary>How many of its neighbours were measured: passed, or failed and fixed.</summary>
    public int NeighboursMeasured => Neighbours.Count - NeighboursUnmeasured;

    /// <summary>How many of its neighbours were not measured, each with its reason.</summary>
    public int NeighboursUnmeasured => Neighbours.Count(neighbour => neighbour.Result == Unmeasured);

    /// <summary>
    /// The record <paramref name="node"/> holds, and why a count it holds does not read where one does not: the one reading
    /// of a closing record, which every reader of one reads by. The schema the answer was held to has already judged its
    /// shape; its count of cells pinned is read by the one bound of every count a closing record holds
    /// (<see cref="ClosureCounts"/>), never read as none. What a count that does not read makes is its reader's: the check
    /// that judges the implement step's answer sends the builder back for it at the answer and refuses its own run naming it
    /// among every count of the record that does not read;
    /// a fold that judges a person's <c>closure.json</c> says it as one problem of the list it refuses with; and the run's
    /// report and its words say such cells pinned uncounted, whoever wrote the check's output - an earlier release, whose
    /// agent's answer no door held to its counts, or a hand that changed it. A record whose count does not read holds that
    /// count as none of its own (<see cref="CellsPinned"/> null), never as none counted: a check or a fold judges it no
    /// further, and the judgement refuses it (<see cref="ClassClosureRules.Judge"/>).
    /// </summary>
    /// <param name="node">One entry of the implement step's <c>closure</c>, or of a manual lane's <c>closure.json</c>.</param>
    /// <param name="at">Where <paramref name="node"/> stands in the document that holds it, as its reader walked to it.</param>
    /// <param name="counts">What holds the record, as a refusal of a count it holds names it.</param>
    /// <returns>The record, null where the node is no object or names no class; and why a count it holds does not read, null where every one reads.</returns>
    public static (ClassClosureRecord? Record, ClosureCountUnread? Unread) Read(JsonNode? node, JsonPlace at, ClosureCounts counts)
    {
        ArgumentNullException.ThrowIfNull(counts);

        if (node is not JsonObject entry || ClassOf(entry) is not { } declared)
        {
            return (null, null);
        }

        var (pinned, unread) = counts.ReadWithin(entry, at, "universe", "cellsPinned");

        return (new ClassClosureRecord(
                declared,
                Text(entry["invariant"]) ?? string.Empty,
                ClassClosureReading.PathOf(Text(entry["home"]?["path"])),
                Text(entry["home"]?["symbol"]) ?? string.Empty,
                Text(entry["homeMoved"]?["why"]),
                ReadSites(entry["sites"] as JsonArray),
                ReadSearches(entry["searches"] as JsonArray),
                ClassClosureReading.RecordedAxes(entry["universe"] as JsonObject),
                unread is null ? pinned : null,
                ReadTests((entry["pin"] as JsonObject)?["tests"] as JsonArray),
                Text(entry["arm"]?["id"]),
                Text(entry["arm"]?["why"]),
                ReadNeighbours(entry["neighbours"] as JsonArray),
                ClaimOf(entry),
                ClassHomeAudit.In(entry["homeAudit"])), unread);
    }

    /// <summary>
    /// The class the record <paramref name="node"/> holds closes, by the id the plan knows it by; null where it is no
    /// object or names none - read as <see cref="Read"/> reads it, and nothing else of the record.
    /// </summary>
    /// <param name="node">One entry of the implement step's <c>closure</c>, or of a manual lane's <c>closure.json</c>.</param>
    public static string? ClassOf(JsonNode? node) => node is JsonObject entry ? Text(entry["class"]) : null;

    /// <summary>
    /// The closing claim the record <paramref name="entry"/> holds, read as <see cref="Read"/> reads it: its text, empty
    /// where it holds none or one that is no text - the one reading of a record's claim, which the run's words and its
    /// report say each class's claim by (<see cref="FlowClosureRecords.ClaimsOf"/>), so the two never say one claim two ways.
    /// </summary>
    /// <param name="entry">One entry of the implement step's <c>closure</c>, or of a manual lane's <c>closure.json</c>.</param>
    public static string ClaimOf(JsonObject entry)
    {
        ArgumentNullException.ThrowIfNull(entry);

        return Text(entry["claim"]) ?? string.Empty;
    }

    private static IReadOnlyList<(string Path, string Symbol, string Before, string After)> ReadSites(JsonArray? sites)
    {
        var read = new List<(string, string, string, string)>();

        foreach (var node in sites ?? [])
        {
            if (node is JsonObject site && Text(site["path"]) is { } path)
            {
                read.Add((ClassClosureReading.PathOf(path), Text(site["symbol"]) ?? string.Empty, Text(site["before"]) ?? string.Empty, Text(site["after"]) ?? string.Empty));
            }
        }

        return read;
    }

    private static IReadOnlyList<(string Data, string Call)> ReadSearches(JsonArray? searches)
    {
        var read = new List<(string, string)>();

        foreach (var node in searches ?? [])
        {
            if (CitedIn(node) is { } cited)
            {
                read.Add((string.Empty, cited));
            }
            else if (node is JsonObject search && Text(search["data"]) is { } data)
            {
                read.Add((data, Text(search["call"]) ?? string.Empty));
            }
        }

        return read;
    }

    /// <summary>The number of the call <paramref name="node"/> cites, as text - alone, or in a citation filled in (<see cref="Agents.AgentCitations"/>); null where it cites none by a number.</summary>
    private static string? CitedIn(JsonNode? node)
        => Schemas.JsonSchemaSubset.Integer(node is JsonObject filled ? filled[Schemas.JsonSchemaSubset.CitedMembers.Call] : node) is { } call
            ? Agents.AgentCallLog.Number(call)
            : null;

    private static IReadOnlyList<string> ReadTests(JsonArray? tests)
    {
        var read = new List<string>();

        foreach (var node in tests ?? [])
        {
            if (Text(node) is { } test)
            {
                read.Add(test);
            }
        }

        return read;
    }

    private static IReadOnlyList<ClassClosureNeighbour> ReadNeighbours(JsonArray? neighbours)
    {
        var read = new List<ClassClosureNeighbour>();

        foreach (var node in neighbours ?? [])
        {
            if (node is not JsonObject neighbour || Text(neighbour["cell"]) is not { } cell)
            {
                continue;
            }

            if (Text(neighbour["leg"]) is { } leg)
            {
                read.Add(new(cell, string.Empty, string.Empty, string.Empty) { Leg = leg, Tests = ReadTests(neighbour["tests"] as JsonArray) });
            }
            else
            {
                // One that names no call and no result says why nothing measured it.
                read.Add(neighbour["result"] is null && neighbour["measuredBy"] is null ? new(cell, string.Empty, Unmeasured, Text(neighbour["reason"]) ?? string.Empty) : new(cell, Text(neighbour["measuredBy"]) ?? string.Empty, Text(neighbour["result"]) ?? string.Empty, Text(neighbour["reason"]) ?? string.Empty));
            }
        }

        return read;
    }

    private static string? Text(JsonNode? node) => ClassClosureReading.Text(node);
}

/// <summary>
/// One neighbour of a closing record: a cell, and what shows it. The record names the leg and the tests that show it and no
/// call, and the check finds their newest run itself (<see cref="ClassClosureRuns"/>); one an earlier release's schema shaped,
/// or a record written by hand, says what measured it and what that showed.
/// </summary>
/// <param name="Cell">The cell of the universe.</param>
/// <param name="MeasuredBy">The call or the command line that measured it, where the record says one; else empty.</param>
/// <param name="Result">What the record says the measurement showed; empty where it says none.</param>
/// <param name="Reason">Why nothing measured it; empty where something did.</param>
public sealed record ClassClosureNeighbour(string Cell, string MeasuredBy, string Result, string Reason)
{
    /// <summary>The leg whose run shows it; null where the record says what measured it, or that nothing did.</summary>
    public string? Leg { get; init; }

    /// <summary>The tests that show it; empty where they are the pin's own.</summary>
    public IReadOnlyList<string> Tests { get; init; } = [];
}

/// <summary>
/// The home audit a closing record carries where one was required: what the audit consolidated, the invariants the home
/// should uphold, and what is now structural - one decision, one place.
/// </summary>
/// <param name="Consolidated">What was consolidated.</param>
/// <param name="Invariants">The invariants the home should uphold, and those it upheld only by coincidence.</param>
/// <param name="Structural">What is now structural: one decision, one place.</param>
public sealed record ClassHomeAudit(IReadOnlyList<string> Consolidated, IReadOnlyList<string> Invariants, IReadOnlyList<string> Structural)
{
    /// <summary>The audit <paramref name="node"/> holds, or <see langword="null"/> where the record carries none.</summary>
    /// <param name="node">The record's <c>homeAudit</c> member.</param>
    public static ClassHomeAudit? In(JsonNode? node)
        => node is JsonObject audit
            ? new ClassHomeAudit(
                [.. Lines(audit["consolidated"])],
                [.. Lines(audit["invariants"])],
                [.. Lines(audit["structural"])])
            : null;

    private static IEnumerable<string> Lines(JsonNode? node)
        => (node as JsonArray ?? []).Select(line => line is JsonValue value && value.TryGetValue<string>(out var text) ? text : null).OfType<string>();
}

/// <summary>
/// What one measure call of an item's stored streams measured, as the call's own record keeps it
/// (<see cref="Agents.AgentMeasureSupport.RecordOf"/>) - the record the tool runtime writes as it answers the call, read
/// from the directory of the step whose stream holds the call; never the stream's capped text of the answer, nor what the
/// closing record says of it.
/// </summary>
/// <param name="Record">Where the call's record is (<see cref="Agents.AgentMeasureSupport.RecordFileOf"/>), as a problem names it where it cannot be read.</param>
/// <param name="Measured">What the call measured and answered, as its record says it, and when the record was written; null where the record cannot be read.</param>
public sealed record ClassClosureMeasure(string Record, ClassClosureMeasured? Measured)
{
    /// <summary>
    /// What the measure call <paramref name="callId"/>, held by the stream of the step kept at
    /// <paramref name="stepDirectory"/>, measured, as its record says it, and when the record was written
    /// (<see cref="FileSystem.IFileSystem.LastWriteTimeUtc"/>): unread, and named by its path, where no record that reads
    /// as one is there - one that names no leg, tests or cell, or no result a measure call answers.
    /// </summary>
    /// <param name="fileSystem">The file system the step's records are read on.</param>
    /// <param name="stepDirectory">The directory of the step whose stored stream holds the call.</param>
    /// <param name="callId">The call's id, as the stream holds it.</param>
    public static ClassClosureMeasure Of(FileSystem.IFileSystem fileSystem, string stepDirectory, string callId)
    {
        var record = Agents.AgentMeasureSupport.RecordFileOf(stepDirectory, callId);
        var said = Agents.AgentMeasureSupport.RecordOf(fileSystem, stepDirectory, callId);

        return new(
            record,
            said is not null
                && ClassClosureReading.Text(said["leg"]) is { } leg
                && said["tests"] is JsonArray named
                && named.Select(ClassClosureReading.Text).ToList() is var tests && tests.All(test => test is not null)
                && ClassClosureReading.Text(said["cell"]) is { } cell
                && ClassClosureReading.Text(said["result"]) is { } result
                    ? new ClassClosureMeasured(leg, [.. tests.OfType<string>()], cell, result, fileSystem.LastWriteTimeUtc(record))
                    {
                        Reported = ReportedOf(fileSystem, Agents.AgentMeasureSupport.RecordsOf(stepDirectory, callId), measured: result is "passed" or "failed"),
                    }
                    : null);
    }

    /// <summary>What the leg's run of a call says of each test, by the ledger beside its record.</summary>
    private static ClassClosureReported ReportedOf(FileSystem.IFileSystem fileSystem, string records, bool measured)
    {
        try
        {
            return Flow.FlowStepLedgers.Read(fileSystem, records, step: null) is { } ledger
                ? ClassClosureReported.Of(ledger.Legs is [var line, ..] ? line : null, measured)
                : ClassClosureReported.NotTold("it kept no ledger");
        }
        catch (HarnessException unread) when (KnownCauses.Answerable(unread))
        {
            return ClassClosureReported.NotTold(unread.Message);
        }
    }
}

/// <summary>
/// One measurement, whichever call made it: a leg and the tests named, in any order and each once. Two are one where both are the
/// same, each letter for letter. The cell a call was given is no part of it: it is the builder's own label, and the same tests
/// of the same leg show the same thing of every cell they cover, whichever the call was given.
/// </summary>
/// <param name="leg">The leg.</param>
/// <param name="tests">The tests named.</param>
internal sealed class ClassClosureMeasurement(string leg, IEnumerable<string> tests) : IEquatable<ClassClosureMeasurement>
{
    private readonly string _leg = leg;
    private readonly HashSet<string> _tests = tests.ToHashSet(StringComparer.Ordinal);
    private int? _hash;

    /// <inheritdoc/>
    public bool Equals(ClassClosureMeasurement? other)
        => other is not null
            && string.Equals(_leg, other._leg, StringComparison.Ordinal)
            && _tests.SetEquals(other._tests);

    /// <inheritdoc/>
    public override bool Equals(object? obj) => Equals(obj as ClassClosureMeasurement);

    /// <inheritdoc/>
    public override int GetHashCode()
    {
        // The tests' own hashes added up, so their order says nothing.
        return _hash ??= HashCode.Combine(_leg, _tests.Aggregate(0, (sum, test) => unchecked(sum + test.GetHashCode(StringComparison.Ordinal))));
    }
}

/// <summary>
/// What one measure call measured and answered, as its own record says it (<see cref="Agents.AgentMeasureSupport.Said"/>):
/// the leg the call ran, the tests it named, the cell it named, its result, and when its record was written. What was measured is
/// the tests named run on that leg, built as its configuration declares: the cell is the builder's own label.
/// </summary>
/// <param name="Leg">The leg the call measured on, as the call gave it.</param>
/// <param name="Tests">The tests it named, each as the leg's listing names it; none where it ran every test of the leg.</param>
/// <param name="Cell">The cell of the universe it named, as the call gave it.</param>
/// <param name="Result">What it answered: passed, failed or unmeasured.</param>
/// <param name="Written">
/// When its record was written, which the tool runtime does as it answers the call: what orders one call of a measurement
/// after another.
/// </param>
public sealed record ClassClosureMeasured(string Leg, IReadOnlyList<string> Tests, string Cell, string Result, DateTime Written)
{
    /// <summary>What made it, as a problem names it, where no call of the agent's did: a test step of the run; null for a call.</summary>
    public string? By { get; init; }

    /// <summary>What its run's reports say of each test, which is all it shows a cell by.</summary>
    public ClassClosureReported Reported { get; init; } = ClassClosureReported.NotTold("it kept nothing of which tests it ran");

    /// <summary>Why it is no run of the tree as it is, as a clause a problem ends on; null where it is one.</summary>
    public string? Old { get; init; }

    /// <summary>Whether <see cref="Old"/> says only that nothing of the tree it ran on was kept, as an earlier release kept none.</summary>
    public bool TreeUnkept { get; init; }

    /// <summary>
    /// This run with whether the tree is as it ran on it (<see cref="Flow.LegTreeStand.MovedSinceAsync"/>): the files changed
    /// since it, or that nothing tells.
    /// </summary>
    /// <param name="stood">What it ran on, as it was kept; null where nothing was, as an earlier release kept none.</param>
    /// <param name="moved">The files changed since; null where that cannot be told.</param>
    public ClassClosureMeasured On(Flow.LegTreeStand? stood, Flow.LegTreeMoved? moved)
        => stood is not null && moved is { Count: 0 } ? this
            : this with
            {
                TreeUnkept = stood is null,
                Old = stood is null ? "nothing it kept says which tree it ran on"
                    : stood.Untold is { } why ? $"it ran on no one tree: {why}"
                    : moved is null ? "the tree it ran on can no longer be compared with the one that is there"
                    : $"it ran before {(moved.Count == 1 ? $"'{moved.First}' was" : $"'{moved.First}' and {ReportText.Counted(moved.Count - 1, "other file")} were")} changed",
            };

    /// <summary>
    /// The measurement this call made, one with that of every call that made the same: the same leg, as the calls gave
    /// it - the measure tool takes it as it is spelt - and the same tests, in any order, for the tests named run the units
    /// that hold them whatever the order they were named in. Its tests are read once, as it is made.
    /// </summary>
    internal ClassClosureMeasurement Measurement() => new(Leg, Tests);

    /// <summary>Whether it ran every test of the leg: it named none, and no filter chose among them.</summary>
    public bool Whole => Tests.Count == 0 && !Reported.Filtered;

    /// <summary>The tests it named, as a problem says them: each quoted, or every test of the leg where it named none and no filter chose them.</summary>
    public string TestsSaid => Tests.Count == 0 ? Whole ? "every test of the leg" : "the tests its filter chose" : $"the tests {string.Join(", ", Tests.Select(test => $"'{test}'"))}";
}

/// <summary>
/// Whether a site's file still declares a symbol, as the check of a deleted site reads it: gone (<see cref="No"/>), still there
/// (<see cref="Still"/>), or untold (<see cref="NotTold"/>) - made as one of the three alone, so what is untold is never gone.
/// </summary>
public sealed record ClassClosureDeclares
{
    private ClassClosureDeclares(bool gone, string? untold)
    {
        Gone = gone;
        Untold = untold;
    }

    /// <summary>Whether it was told that the file declares it no longer.</summary>
    public bool Gone { get; }

    /// <summary>Why neither can be told, a clause; null where it is told.</summary>
    public string? Untold { get; }

    /// <summary>The file declares it no longer, or is gone.</summary>
    public static ClassClosureDeclares No { get; } = new(gone: true, untold: null);

    /// <summary>The file still declares it.</summary>
    public static ClassClosureDeclares Still { get; } = new(gone: false, untold: null);

    /// <summary>Whether the file still declares it cannot be told.</summary>
    /// <param name="why">Why, a clause.</param>
    public static ClassClosureDeclares NotTold(string why)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(why);
        return new(gone: false, why);
    }
}

/// <summary>
/// What a deleted site's symbol names, by the one reading of it (<see cref="ClassClosureRules.SiteSymbolOf"/>), each kind made
/// alone and the check of a deleted site switching on it: the site's whole file, a literal, something that holds no name a
/// source writes, or a name.
/// </summary>
public abstract record ClassClosureSiteSymbol
{
    private ClassClosureSiteSymbol()
    {
    }

    /// <summary>The site's whole file, no symbol of it: only the file's absence tells it gone.</summary>
    public sealed record WholeFile : ClassClosureSiteSymbol;

    /// <summary>A literal, which no declaration the graph holds is: its file's text alone tells it gone.</summary>
    /// <param name="Value">Its value, as a source writes it (<see cref="Codebase.CodebaseGraphQueries.LiteralValue"/>).</param>
    public sealed record Literal(string Value) : ClassClosureSiteSymbol;

    /// <summary>Something that holds no name a source writes, or may be no name: only the file's absence tells it gone.</summary>
    /// <param name="Why">What it is, a clause the untold answer ends with.</param>
    public sealed record Nameless(string Why) : ClassClosureSiteSymbol;

    /// <summary>A name: the graph's declarations, then the file's text, are asked of it.</summary>
    /// <param name="Placed">Whether the part of the name before a colon names a file, so the name is that file's line and no key path.</param>
    public sealed record Name(Func<string, bool> Placed) : ClassClosureSiteSymbol;
}

/// <summary>
/// What a closing record is judged against, beside itself: the paths the agent changed, the calls its stored streams hold
/// and what each of their measure calls measured, what its worktree still declares, the arms its worktree's registry
/// declares, and how often each home was touched in this run. A manual lane - a lane folded by hand, whose closing record
/// is its <c>closure.json</c> - has no stored streams and no run, and says so by what it leaves null: what it leaves null is
/// read as given, never taken for none.
/// </summary>
/// <param name="Changed">
/// The paths the agent changed: what its fold would write, remove or merge, and what the run's earlier folds of it changed.
/// Null for a manual lane, whose sites that read their home are read as given.
/// </param>
/// <param name="Calls">
/// Every tool call of the item's stored streams that was answered, by the id a record cites, each with whether its tool
/// ran - empty where they hold none, so a call cited is never read as made. Null for a manual lane, whose searches are read
/// as given, their command lines.
/// </param>
/// <param name="Measures">
/// Every measure call of the item's stored streams, by the id a record's <c>measuredBy</c> cites - answered passed, failed
/// or unmeasured alike, each with what its own record says it measured - its leg, tests and cell - and when that
/// record was written - empty where they
/// hold none, so a measurement cited is never read as made. Null for a manual lane, whose measurements are read as given,
/// their command lines.
/// </param>
/// <param name="Declares">
/// Whether a file of the agent's worktree still declares a symbol, by the graph's view of its tree; or why that cannot be
/// told (<see cref="ClassClosureDeclares.Untold"/>), where the run has no graph or it does not answer what the file declares
/// (<see cref="Codebase.CodebaseGraphQueries.DeclarationsUntold"/>), and its text does not tell that it is gone. Asked of no
/// symbol, an empty one, it is asked of the whole file: gone where no file is there, and else untold. Null for a record judged
/// by hand (<see cref="Manual"/>); where the agent has no worktree to read, it answers untold, saying so.
/// </param>
/// <param name="TestDeclared">Whether a test the pin names is declared in the worktree - the graph's tests edges, or text. Null as <paramref name="Declares"/> is.</param>
/// <param name="Arms">
/// Each arm the registry of the agent's worktree declares, with the file its own site mutates - the registry the fold
/// merges in, so an arm the work adds is among them; null where that tree's configuration declares no arms registry.
/// </param>
/// <param name="TouchesByOthers">How often each home path was touched in this run by work other than this item's own commits.</param>
/// <param name="TouchesAll">How often each home path was touched in this run, this item's own commits among them.</param>
/// <param name="TouchesRequired">How many touches by others require a home audit; 0 where none is required.</param>
/// <param name="HotspotAt">How many touches name a home a hotspot; never reached, nothing is listed.</param>
/// <param name="ReopenedTwice">
/// The classes the item's ledger says the run's reviews reopened a second time, by id - what <c>route-findings</c> keeps
/// and this check asks for; null where none is read, as a manual lane's fold holds no ledger.
/// </param>
/// <param name="PathComparison">How this machine compares paths (<see cref="Platform.IHostPlatform.PathComparison"/>), as the plan check compares a class's.</param>
public sealed record ClassClosureProof(
    IReadOnlyList<string>? Changed,
    IReadOnlyDictionary<string, Agents.AgentStreamCall>? Calls,
    IReadOnlyDictionary<string, ClassClosureMeasure>? Measures,
    Func<string, string, ClassClosureDeclares>? Declares,
    Func<string, bool>? TestDeclared,
    IReadOnlyList<(string Id, string Site)>? Arms,
    IReadOnlyDictionary<string, int> TouchesByOthers,
    IReadOnlyDictionary<string, int> TouchesAll,
    int TouchesRequired,
    int HotspotAt,
    IReadOnlySet<string>? ReopenedTwice,
    StringComparison PathComparison)
{
    /// <summary>Whether the record is a manual lane's, judged by hand: no stored stream holds its calls.</summary>
    public bool ByHand => Calls is null;

    /// <summary>
    /// The arms the item's own sweep runs, as the builder's answer lists them beside its record, by id; null where nothing
    /// lists them - a manual lane, or a check that reads no list. Held to the arms the record names, each once.
    /// </summary>
    public IReadOnlyList<string>? ListedArms { get; init; }

    /// <summary>What the run's own test steps ran in the item's tree, each leg of each by an id of its own: a green one shows a cell as a measure call does.</summary>
    public IReadOnlyList<(string Id, ClassClosureMeasured Ran)> StepRuns { get; init; } = [];

    /// <summary>
    /// Whether the run's own tests are still to run on the tree as it is - the record is judged at the answer, before them - so a
    /// cell nothing ran yet, and a pin's test nothing told, wait on them, and the check judges each at its own moment.
    /// </summary>
    public bool TestsToCome { get; init; }

    /// <summary>The legs the configuration declares; null where that is not read.</summary>
    public IReadOnlyCollection<string>? Legs { get; init; }

    private readonly Dictionary<int, string> _ids = [];
    private readonly Dictionary<string, int> _numbers = new(StringComparer.Ordinal);

    /// <summary>The calls the agent's work may cite by the numbers their answers gave them (<see cref="Agents.AgentCallLog"/>); empty where its calls carry none.</summary>
    public IReadOnlyList<Agents.AgentCitedCall> Numbered
    {
        init
        {
            ArgumentNullException.ThrowIfNull(value);
            _ids = [];
            _numbers = new(StringComparer.Ordinal);

            foreach (var call in value)
            {
                _ids[call.Call] = call.Id;
                _numbers[call.Id] = call.Call;
            }
        }
    }

    /// <summary>
    /// Whether what a citation by a number alone gets wrong - it names no call, or one of another kind - was said already, where
    /// the answer was read (<see cref="Agents.AgentCitations"/>): the judgement at the answer says it no second time.
    /// </summary>
    public bool NumbersSaid { get; init; }

    /// <summary>The id of the call <paramref name="cited"/> names: its number's, else what is cited, an id as it is.</summary>
    /// <param name="cited">What the record cites.</param>
    public string IdOf(string cited) => Agents.AgentCallLog.NumberIn(cited) is { } number && _ids.TryGetValue(number, out var id) ? id : cited;

    /// <summary>The call <paramref name="id"/> as a problem names it: by its number where its answer gave it one, else by its id.</summary>
    /// <param name="id">The call's id.</param>
    public string Said(string id) => _numbers.TryGetValue(id, out var number) ? $"call {Agents.AgentCallLog.Number(number)}" : $"the call '{id}'";

    /// <summary>
    /// Whether <paramref name="path"/> and <paramref name="other"/> name one file of the tree, as the plan check that held
    /// the class's paths reads them: either separator (<see cref="ClassClosureReading.PathOf"/>), compared as this machine
    /// compares paths. The one comparison of a class's paths - its home's and its sites', in the plan and in the record,
    /// the paths the agent changed, an arm's site and a home's touches - so a path the plan check took is never another
    /// file here for its spelling.
    /// </summary>
    /// <param name="path">A path from the tree's root.</param>
    /// <param name="other">Another.</param>
    public bool SamePath(string path, string other) => ClassClosureRules.SamePath(path, other, PathComparison);

    /// <summary>
    /// The path of the file the run's graph names a written symbol by - its file node's handle or id
    /// (<see cref="Codebase.CodebaseGraphQueries.FileNamed"/>) - or null where it names none so; null where there is no graph.
    /// </summary>
    public Func<string, string?>? FileNamed { get; init; }

    /// <summary>
    /// Why the agent's own file tools may not read a path of its tree, as a record names it - the place tables a path an
    /// agent's value names is held to (<see cref="Agents.Runtime.AgentValuePlaces"/>: its links followed and held to the
    /// tree, its spelling, and every read the agent's policy refuses); null where they may. Null where nothing of the tree is
    /// read - a record judged by hand, or an agent with no worktree - and only a path's form is judged
    /// (<see cref="ClassClosureRules.OutOfReach"/>).
    /// </summary>
    public Func<string, string?>? Unreachable { get; init; }

    /// <summary>
    /// The files a pin's test's name was sought in whose text was not read, each with why - refused, as it is looked at or as it
    /// is opened, a link put on its way since its judgement, changed while it was read, or no text the graph reads - in the order
    /// they were sought in, then each path the agent changed that its own file tools may not read, never sought in: where one is,
    /// a test no file read writes, nor the bytes of one that is no text, cannot be told undeclared (<see cref="TestDeclared"/>).
    /// Empty where every file the agent changed may be read and every file sought in was, or none was sought in.
    /// </summary>
    public IReadOnlyList<(string Path, string Why)> TestsUnread { get; init; } = [];

    /// <summary>
    /// Whether <paramref name="symbol"/>, a site's, names the site's whole file at <paramref name="path"/>, no symbol of it: the one
    /// reading of a whole-file site, in every road its deletion is judged by - empty or white space, the file's own path in any
    /// spelling <see cref="SamePath"/> takes (<c>src/Old.cs</c>, <c>./src/Old.cs</c>, <c>src\Old.cs</c>), the id of its file
    /// node (<c>file:src/Old.cs</c>), or the handle the graph names it by (<see cref="FileNamed"/>).
    /// </summary>
    /// <param name="path">The site's path.</param>
    /// <param name="symbol">The site's symbol, as the record writes it.</param>
    public bool NamesTheFile(string path, string? symbol)
    {
        if (string.IsNullOrWhiteSpace(symbol))
        {
            return true;
        }

        var written = symbol.Trim();

        return SamePath(written, path) || (Codebase.CodeGraphIds.PathOf(written) ?? FileNamed?.Invoke(written)) is { } file && SamePath(file, path);
    }

    /// <summary><paramref name="paths"/> as a set that holds a path by the same reading (<see cref="SamePath"/>), each asked of it as <see cref="ClassClosureReading.PathOf"/> reads it.</summary>
    /// <param name="paths">Paths from the tree's root.</param>
    internal IReadOnlySet<string> PathSet(IEnumerable<string> paths)
        => paths.Select(ClassClosureReading.PathOf).ToHashSet(StringComparer.FromComparison(PathComparison));

    /// <summary>
    /// A proof that reads nothing but the record itself and the registry: a manual lane's, judged by hand, its sites that
    /// read their home, its searches and its measurements read as given.
    /// </summary>
    /// <param name="arms">Each arm the registry of the lane's worktree declares, with its own site; null where it declares none.</param>
    /// <param name="pathComparison">How this machine compares paths, an arm's site against a home.</param>
    public static ClassClosureProof Manual(IReadOnlyList<(string Id, string Site)>? arms, StringComparison pathComparison)
        => new(
            Changed: null,
            Calls: null,
            Measures: null,
            Declares: null,
            TestDeclared: null,
            arms,
            new Dictionary<string, int>(),
            new Dictionary<string, int>(),
            TouchesRequired: 0,
            HotspotAt: int.MaxValue,
            ReopenedTwice: null,
            pathComparison);
}

/// <summary>One home the run touched often enough to name: the path, the class whose home it is, and how often.</summary>
/// <param name="Class">The class whose home it is.</param>
/// <param name="Path">The home's path.</param>
/// <param name="Touches">How often the run touched it.</param>
public sealed record ClassClosureHotspot(string Class, string Path, int Touches);

/// <summary>One home's touches, as the check's output states them.</summary>
/// <param name="Class">The class whose home it is.</param>
/// <param name="Path">The home's path.</param>
/// <param name="ByOthers">How often work other than this item's own commits touched it in this run.</param>
/// <param name="All">How often the run touched it, this item's own commits among them.</param>
public sealed record ClassClosureTouch(string Class, string Path, int ByOthers, int All);

/// <summary>What judging the record answered: the problems of the record, the audits it requires, and each home's touches.</summary>
/// <param name="Problems">Each problem of the record, as a sentence that names the class.</param>
/// <param name="Audits">Each home audit the record requires and does not carry, with the reason.</param>
/// <param name="Hotspots">Each home touched often enough to name.</param>
/// <param name="Touches">Each home's touches.</param>
public sealed record ClassClosureJudged(
    IReadOnlyList<string> Problems,
    IReadOnlyList<string> Audits,
    IReadOnlyList<ClassClosureHotspot> Hotspots,
    IReadOnlyList<ClassClosureTouch> Touches)
{
    /// <summary>
    /// Each class whose searches could not be told to have looked for it, as a sentence that names the class and the calls:
    /// never a problem, and shown to whoever reviews the record.
    /// </summary>
    public IReadOnlyList<string> Untold { get; init; } = [];

    /// <summary>Each test the change took out, had skipped or took an assertion of, with its builder's reason (<see cref="TestsKept.Shown"/>).</summary>
    public IReadOnlyList<string> TestsChanged { get; init; } = [];

    /// <summary>Whether the record closed every class: no problem, and no audit it lacks.</summary>
    public bool Passed => Problems.Count == 0 && Audits.Count == 0;
}

/// <summary>
/// The rules a closing record is judged by, with no model - the one owner of the judgement, read by the
/// <c>class-closure</c> step before every fold and by a manual lane's fold under <c>anchors.closure</c>: every planned
/// class has an entry, and a manual lane's record names one at least; a planned class's home is the plan's, or the record
/// says why it moved; every planned site is accounted for, a deleted site no longer declaring its symbol in the worktree
/// and a site that reads its home among the paths the agent changed; every search was made - it cites the call that made
/// it, by the number its answer gave it, a tool call of the item's stored streams whose tool ran, however it ended - and one
/// of a class's searches is of the class: it asked for a name of the class, or found one; where each found something and
/// none did, the class was not searched, and where the rest cannot tell, that is said (<see cref="ClassClosureJudged.Untold"/>) - and every neighbour was measured - its measurement a <c>measure</c> call of the same streams whose own record
/// says it answered the neighbour's result (failed for failed-fixed) - or a run of the tests and the leg it names, which the
/// check finds itself whatever cell the call was given (<see cref="ClassClosureRuns"/>) - one call showing every cell whose tests it ran, and the
/// newest call of that measurement - the same leg and tests - to measure anything answered passed: the call cited or a later
/// one for passed, a call whose record was written after the failing call's for failed-fixed - or reasoned where it says
/// it was not;
/// every test of the pin is declared in the worktree; where the worktree's configuration declares an arms registry, the
/// arm is one of its arms and mutates the home's own file, or the record says why the class has none; the universe holds
/// every axis the plan's universe says applies, and the claim names every axis of it, each by its whole word; and where the home was touched by other work, or the
/// item's ledger says the run's reviews reopened the class a second time, the record carries a home audit. A class's
/// paths - in the plan and in the record, the paths changed, an arm's site and the
/// touches - are read as the plan check reads them, either separator, and compared as this machine compares paths
/// (<see cref="ClassClosureProof.SamePath"/>).
/// </summary>
public static class ClassClosureRules
{
    /// <summary>
    /// The schema a closing record is read against, wherever one is judged: the shipped implement schema's own
    /// <c>closure</c> member - the one owner of the record's shape, which the run's implement answer and a manual lane's
    /// <c>closure.json</c> are both held to. Null where this build holds no shipped schema, which never is.
    /// </summary>
    /// <remarks>
    /// A manual lane's record writes its searches and measurements in a form of its own (<see cref="ManualCitations"/>): no
    /// stream holds its calls, so it gives each as it was made where a run's cites a number. And it says its class whole,
    /// where a run's leaves out what its plan says (<see cref="Completed"/>).
    /// </remarks>
    public static JsonNode? RecordSchema()
    {
        if (JsonDepth.ParseNode(Flow.WorkflowTemplates.TextOf("item-pipeline/schemas/implement.schema.json") ?? "{}")?["properties"]?["closure"] is not { } schema)
        {
            return null;
        }

        var members = schema["items"]!["properties"]!.AsObject();

        // No plan stands beside it to take the class's invariant, home and sites from, and its arm says its own site as it did.
        foreach (var name in new[] { "invariant", "home", "sites" })
        {
            schema["items"]!["required"]!.AsArray().Add((JsonNode?)name);
        }

        members["arm"]!["anyOf"]![0]!["properties"]!["site"] = new JsonObject { ["type"] = "string" };

        foreach (var (name, items) in JsonDepth.ParseNode(ManualCitations)!.AsObject())
        {
            members[name]!["items"] = items!.Copy();
        }

        return schema;
    }

    /// <summary>How a manual lane's record writes each search and each measurement, by the member that lists them: the command line that made it, for no stream holds its calls.</summary>
    private const string ManualCitations = """
        {
          "searches": {
            "type": "object",
            "additionalProperties": false,
            "required": ["data", "via", "query", "call"],
            "properties": {
              "data": { "type": "string", "description": "The data the search searched: the kind, the key, the diagnostic or the literal." },
              "via": { "type": "string", "description": "What made the search." },
              "query": { "type": "string", "description": "What the search asked, word for word." },
              "call": { "type": "string", "description": "The command line that made it." }
            }
          },
          "neighbours": {
            "type": "object",
            "additionalProperties": false,
            "required": ["cell", "direction", "form", "reference", "measuredBy", "result", "reason"],
            "properties": {
              "cell": { "type": "string", "description": "The cell of the universe measured." },
              "direction": { "type": "string", "description": "The direction measured: the same, or the opposite." },
              "form": { "type": "string", "description": "The form measured: the same source, or its optimised form as closure.md names it." },
              "reference": { "type": "string", "description": "What it was measured on." },
              "measuredBy": { "type": "string", "description": "The command line that measured it; empty where it is unmeasured." },
              "result": { "type": "string", "enum": ["passed", "failed-fixed", "unmeasured"], "description": "What the measurement showed." },
              "reason": { "type": "string", "description": "Where it is unmeasured, why; empty where it measured." }
            }
          }
        }
        """;

    /// <summary>
    /// Judges <paramref name="record"/> against the classes <paramref name="planned"/> declares and the proof
    /// <paramref name="proof"/> gathered. A record with no entry for a planned class is a problem, with what the tree says of the
    /// class's planned home and sites beside it (<see cref="Unrecorded"/>); an entry no plan
    /// declares - a class the builder added - is judged like the rest, for its sites, its searches, its neighbours and its
    /// claim are the record's own. An entry whose count of cells pinned did not read (<see cref="ClassClosureRecord.CellsPinned"/>
    /// null, <see cref="ClassClosureRecord.Read"/>) is judged by nothing: its caller says the count's refusal instead, so
    /// one handed here is a caller's fault, refused before anything is judged rather than judged as if it counted none.
    /// </summary>
    /// <param name="planned">The classes the plan declares this item decides; empty where it decides none, or a manual lane holds no plan.</param>
    /// <param name="record">The record, one entry per class; empty where the builder answered none.</param>
    /// <param name="proof">What the record is judged against, beside itself.</param>
    /// <exception cref="ArgumentException">An entry of <paramref name="record"/> holds its cells pinned as no count.</exception>
    public static ClassClosureJudged Judge(IReadOnlyList<PlannedClass> planned, IReadOnlyList<ClassClosureRecord> record, ClassClosureProof proof)
    {
        ArgumentNullException.ThrowIfNull(planned);
        ArgumentNullException.ThrowIfNull(record);
        ArgumentNullException.ThrowIfNull(proof);

        if (record.FirstOrDefault(entry => entry.CellsPinned is null) is { } uncounted)
        {
            throw new ArgumentException($"The record of class '{uncounted.Class}' holds its cells pinned as no count, and a record whose count does not read is never judged.", nameof(record));
        }

        List<string> problems = [];
        List<string> audits = [];
        List<ClassClosureHotspot> hotspots = [];
        List<ClassClosureTouch> touches = [];
        List<string> untold = [];

        // The paths the agent changed, read and compared as every path of a class is, once for the whole record.
        var changed = proof.Changed is { } paths ? proof.PathSet(paths) : null;

        // The pin's test the files whose text was not read were first named with, once that is said: each later test names it.
        (string Class, string Test)? unreadSaid = null;

        // What each entry is looked up in, made once for the whole record: the plan's classes by their ids and the registry's arms
        // by theirs, the first of each; the newest call that made each call's measurement after it; and how often each path was touched.
        var plannedById = FirstOf(planned.Select(plannedClass => (plannedClass.Id, plannedClass)), StringComparer.Ordinal);
        var lookups = new Lookups(
            FirstOf((proof.Arms ?? []).Select(arm => (arm.Id, arm)), StringComparer.OrdinalIgnoreCase),
            NewestAfter(proof.Measures),
            new ClassClosureRuns(proof.Measures, proof.StepRuns),
            TouchesOf(proof, proof.TouchesByOthers),
            TouchesOf(proof, proof.TouchesAll),
            Searched(record, plannedById, proof));

        foreach (var entry in record)
        {
            problems.AddRange(EntryProblems(entry, plannedById.GetValueOrDefault(entry.Class), proof, changed, lookups, ref unreadSaid));

            var (unsearched, unsure) = LookedFor(entry, plannedById.GetValueOrDefault(entry.Class), proof, lookups);

            if (unsearched is not null)
            {
                problems.Add(unsearched);
            }

            if (unsure is not null)
            {
                untold.Add(unsure);
            }

            AuditsAndTouches(entry, proof, lookups, audits, hotspots, touches);
        }

        foreach (var missing in Unrecorded(planned, record))
        {
            problems.Add($"class '{missing.Class}' has no entry in the record");

            if (HomeGone(missing, plannedById[missing.Class], proof) is { } gone)
            {
                problems.Add(gone);
            }

            problems.AddRange(missing.Sites.SelectMany(site => SiteProblems(missing, site, proof, changed)));
        }

        // A manual lane's record is what closes its row, with no plan beside it to say which classes it decides: one that
        // names no class closes none, and an empty file would close the row with nothing judged.
        if (proof.ByHand && record.Count == 0)
        {
            problems.Add("the record names no class: a row closes by the record of each class it closes, and an empty one closes none");
        }

        if (proof.ListedArms is { } listed && ArmsProblem(record, listed) is { } arms)
        {
            problems.Add(arms);
        }

        return new ClassClosureJudged(problems, audits, hotspots, touches) { Untold = untold };
    }

    /// <summary>
    /// <paramref name="record"/> with what each entry leaves out of its class taken from the plan's: the invariant, the home, and
    /// each planned site it does not name, as the plan has it end - the plan's word that the judgement then holds to the tree,
    /// as it holds the builder's: a site said deleted declares its symbol no more, one that reads its home was changed. A site
    /// is named where the entry gives its path with its symbol: another symbol of the same file is another site. A site
    /// planned as the home is not taken where the entry names another home: what became of it is asked. What an entry does say stands, and one of a class the plan lacks stands alone. Linear in the plan and the record.
    /// </summary>
    /// <param name="planned">The classes the plan declares.</param>
    /// <param name="record">The record, as the builder answered it; it is not changed.</param>
    /// <param name="comparison">How this machine compares paths.</param>
    public static JsonArray Completed(JsonArray planned, JsonArray record, StringComparison comparison)
    {
        ArgumentNullException.ThrowIfNull(planned);
        ArgumentNullException.ThrowIfNull(record);

        var classes = FirstOf(planned.OfType<JsonObject>().Select(entry => (Said(entry["id"]), entry)), StringComparer.Ordinal);
        var completed = new JsonArray();

        foreach (var node in record)
        {
            var copy = node?.Copy();
            completed.Add(copy);

            if (copy is not JsonObject entry || !classes.TryGetValue(Said(entry["class"]), out var from))
            {
                continue;
            }

            entry["invariant"] ??= from["invariant"]?.Copy();
            // A home the work moved leaves the planned one to be accounted for: what became of it is the builder's to say.
            var moved = entry["home"] is JsonObject at && from["home"] is JsonObject was && PlaceOf(at) != PlaceOf(was);

            entry["home"] ??= from["home"] is JsonObject home ? new JsonObject { ["path"] = home["path"]?.Copy(), ["symbol"] = home["symbol"]?.Copy() } : null;

            var sites = entry["sites"] as JsonArray ?? [];
            var plannedSites = (from["sites"] as JsonArray ?? []).OfType<JsonObject>().ToList();
            var said = sites.OfType<JsonObject>().Select(PlaceOf).ToHashSet();

            foreach (var site in plannedSites)
            {
                Work.Step();

                if (!said.Contains(PlaceOf(site)) && Said(site["then"]) is { Length: > 0 } then && !(moved && then == ClassClosureRecord.Home))
                {
                    sites.Add(new JsonObject { ["path"] = site["path"]?.Copy(), ["symbol"] = site["symbol"]?.Copy(), ["before"] = site["decides"]?.Copy(), ["after"] = site["then"]?.Copy() });
                }
            }

            if (sites.Parent is null)
            {
                entry["sites"] = sites;
            }
        }

        return completed;

        static string Said(JsonNode? node) => node is JsonValue value && value.TryGetValue<string>(out var text) ? text : string.Empty;

        // A path as every path of a class is read, folded where this machine folds a path's case.
        (string Path, string Symbol) PlaceOf(JsonObject site)
        {
            var path = ClassClosureReading.PathOf(Said(site["path"]));

            return (comparison is StringComparison.OrdinalIgnoreCase ? path.ToUpperInvariant() : path, Said(site["symbol"]).Trim());
        }
    }

    /// <summary>What a judgement looks its entries' names up in, each made once for the whole record.</summary>
    /// <param name="Arms">The registry's arms by their ids, however the case is written.</param>
    /// <param name="NewestAfter">Of each measure call, by its id, the newest call that made its measurement after it (<see cref="ClassClosureRules.NewestAfter"/>).</param>
    /// <param name="Runs">What the item's measure calls ran, found by a leg and a test.</param>
    /// <param name="ByOthers">How often each path was touched by others, by the path as a class's are read.</param>
    /// <param name="All">How often each path was touched at all, by the same.</param>
    /// <param name="Searched">Of each call a search of the record cites, the classes it is of and whether it found a place (<see cref="ClassClosureRules.Searched"/>).</param>
    private sealed record Lookups(
        IReadOnlyDictionary<string, (string Id, string Site)> Arms,
        IReadOnlyDictionary<string, (string Call, ClassClosureMeasured Measured)> NewestAfter,
        ClassClosureRuns Runs,
        IReadOnlyDictionary<string, int> ByOthers,
        IReadOnlyDictionary<string, int> All,
        IReadOnlyDictionary<string, (IReadOnlySet<string> Classes, bool Placed)> Searched);

    /// <summary>
    /// What each call a search of <paramref name="record"/> cites that ran has to do with the record's classes: the classes in
    /// one of whose files, its home's or a site's, its answer holds a place, and those one of whose names is, whole, what it
    /// looked for (<see cref="Agents.AgentCallLog.LookedFor"/>) - its home's symbol or a site's, in the plan and in the record,
    /// with its scopes or without, or a file's path where a site is the whole file. A name met in a longer text, asked or
    /// answered, tells nothing: any source may hold it. And whether what it found stands somewhere, a place of a file. Every
    /// file of the record is sought at once, and each call's texts are read once however many searches cite it, so the work is
    /// linear in the record, the plan and the calls it cites.
    /// </summary>
    /// <param name="record">The record.</param>
    /// <param name="planned">The plan's classes, by their ids.</param>
    /// <param name="proof">What the record is judged against.</param>
    private static Dictionary<string, (IReadOnlySet<string> Classes, bool Placed)> Searched(IReadOnlyList<ClassClosureRecord> record, IReadOnlyDictionary<string, PlannedClass> planned, ClassClosureProof proof)
    {
        var searched = new Dictionary<string, (IReadOnlySet<string> Classes, bool Placed)>(StringComparer.Ordinal);

        if (proof.Calls is not { } calls)
        {
            return searched;
        }

        var classes = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var files = new Dictionary<string, List<string>>(StringComparer.Ordinal);

        foreach (var entry in record)
        {
            var of = PlacesOf(entry, planned.GetValueOrDefault(entry.Class));

            foreach (var path in of.Select(place => ClassClosureReading.PathOf(place.Path)).Where(path => path.Length > 0).ToHashSet(StringComparer.Ordinal))
            {
                Add(files, Standing(path + ":0"), entry.Class);
            }

            foreach (var name in of.SelectMany(place => NamesAt(place, proof)).ToHashSet(StringComparer.Ordinal))
            {
                Add(classes, name, entry.Class);
            }
        }

        var places = new ClassClosureStepRunner.WrittenNames([.. files.Keys]);

        foreach (var id in record.SelectMany(entry => entry.Searches).Select(search => proof.IdOf(search.Call)).Distinct(StringComparer.Ordinal))
        {
            if (!calls.TryGetValue(id, out var cited) || !cited.Ran)
            {
                continue;
            }

            var of = new HashSet<string>(StringComparer.Ordinal);

            foreach (var asked in Agents.AgentCallLog.LookedFor(cited))
            {
                Work.Step();
                of.UnionWith(classes.GetValueOrDefault(asked) ?? []);
            }

            using (var answer = Codebase.CodeText.Of(Standing(cited.Result)))
            {
                of.UnionWith(places.InText(answer).SelectMany(place => files[place]));
            }

            // An answer given in part tells nothing of what the rest of it holds.
            searched[id] = (of, Placed.IsMatch(cited.Result) && !InPart.IsMatch(cited.Result));
        }

        return searched;

        // A text with what parts its words one mark and the line of each place another, so a path is found in it only where it
        // stands whole and a line of it follows.
        string Standing(string text)
        {
            var marked = "\u0002" + Lined.Replace(Parting.Replace(text, "\u0002"), "\u0001");

            return proof.PathComparison is StringComparison.OrdinalIgnoreCase ? marked.ToUpperInvariant() : marked;
        }

        static void Add(Dictionary<string, List<string>> by, string key, string id) => (by.TryGetValue(key, out var sharing) ? sharing : by[key] = []).Add(id);
    }

    /// <summary>What a place of a file stands after in an answer, and what may part a path's own name.</summary>
    private static readonly System.Text.RegularExpressions.Regex Parting = Text.LinearRegex.Compile("""[\s'"`(\[<]""");

    /// <summary>The line of a place.</summary>
    private static readonly System.Text.RegularExpressions.Regex Lined = Text.LinearRegex.Compile(":[0-9]");

    /// <summary>A place of a file as every search answers one: a path, a colon and a line.</summary>
    private static readonly System.Text.RegularExpressions.Regex Placed = Text.LinearRegex.Compile(@"[^\s:]:[0-9]");

    /// <summary>The heading of a page of an answer given in pages (<c>page 1 of 3</c>).</summary>
    private static readonly System.Text.RegularExpressions.Regex InPart = Text.LinearRegex.Compile(@"^(call [0-9]+\n)?page [0-9]+ of [0-9]+ ");

    /// <summary>
    /// What a search asks for that looks for <paramref name="place"/>: its symbol as it is written, its last name alone, or the
    /// path of a place that is a whole file.
    /// </summary>
    private static IEnumerable<string> NamesAt((string Path, string Symbol) place, ClassClosureProof proof)
        => (proof.NamesTheFile(place.Path, place.Symbol) ? [ClassClosureReading.PathOf(place.Path)] : new[] { place.Symbol.Trim(), LastNameOf(place.Symbol) }).Where(name => name.Length > 0);

    /// <summary>The places of a class: its home and its sites, in the record and in the plan.</summary>
    private static List<(string Path, string Symbol)> PlacesOf(ClassClosureRecord entry, PlannedClass? planned)
    {
        List<(string Path, string Symbol)> places = [(entry.HomePath, entry.HomeSymbol), .. entry.Sites.Select(site => (site.Path, site.Symbol))];

        if (planned is not null)
        {
            places.AddRange(planned.Sites.Select(site => (site.Path, site.Symbol)));
            places.Add((planned.HomePath, planned.HomeSymbol));
        }

        return places;
    }

    /// <summary>The last name of <paramref name="symbol"/>, without its scopes; a literal's value, whole.</summary>
    private static string LastNameOf(string symbol)
    {
        var written = symbol.Trim();

        if (Codebase.CodebaseGraphQueries.LiteralValue(written) is { } value)
        {
            return value;
        }

        // A signature's parameters are no part of the name, and neither is what scopes it.
        var name = written.Split('(', 2)[0].TrimEnd();

        return name[(name.LastIndexOfAny(['.', ':', '#', '/', ' ']) + 1)..];
    }

    /// <summary>
    /// What the searches of <paramref name="entry"/> say of whether its class was looked for: nothing to say where one is of it;
    /// a problem where each found something and none is; and untold where one that is not may be all the same - one that found
    /// nothing, asked in words the class's names do not hold. A class whose searches are wrong already is not judged again.
    /// </summary>
    private static (string? Problem, string? Untold) LookedFor(ClassClosureRecord entry, PlannedClass? planned, ClassClosureProof proof, Lookups lookups)
    {
        var cited = entry.Searches.Select(search => search.Call).Where(call => call.Length > 0).Distinct(StringComparer.Ordinal)
            .Select(call => (Call: call, Found: lookups.Searched.TryGetValue(proof.IdOf(call), out var found) ? found : default))
            .ToList();

        if (cited.Count == 0 || cited.Any(search => search.Found.Classes is null || search.Found.Classes.Contains(entry.Class)))
        {
            return (null, null);
        }

        List<string> named = [.. PlacesOf(entry, planned).Select(place => NamesAt(place, proof).LastOrDefault()).OfType<string>().Distinct(StringComparer.Ordinal).Select(name => $"'{name}'")];
        var names = named.Count > 0 ? ReportText.Listed(named, "or") : "a name of the class";
        var calls = ReportText.Listed([.. cited.Select(search => CallSaid(search.Call))], "and");

        return cited.All(search => search.Found.Placed)
            ? ($"class '{entry.Class}': none of the searches it cites is of the class: {calls} neither looked for {names} by that name alone nor found a place in its files - cite the search that looked for the class's sites", null)
            : (null, $"class '{entry.Class}': whether its searches looked for it could not be told: {calls} neither looked for {names} by that name alone nor found a place in its files, and one that asked in other words, found nothing or was read in part may have looked for it all the same");
    }

    /// <summary>A cited call as a problem names it: by its number, as its answer said it, else by its id.</summary>
    private static string CallSaid(string call) => Agents.AgentCallLog.NumberIn(call) is { } number ? $"call {Agents.AgentCallLog.Number(number)}" : $"the call '{call}'";

    /// <summary>Each of <paramref name="named"/> by its name, the first where several share one, compared by <paramref name="names"/>.</summary>
    private static Dictionary<string, T> FirstOf<T>(IEnumerable<(string Name, T Item)> named, StringComparer names)
    {
        var first = new Dictionary<string, T>(names);

        foreach (var (name, item) in named)
        {
            first.TryAdd(name, item);
        }

        return first;
    }

    /// <summary>How often each path was touched, by the path as a class's paths are read and compared (<see cref="ClassClosureProof.SamePath"/>).</summary>
    private static Dictionary<string, int> TouchesOf(ClassClosureProof proof, IReadOnlyDictionary<string, int> touched)
    {
        var by = new Dictionary<string, int>(StringComparer.FromComparison(proof.PathComparison));

        foreach (var (path, times) in touched)
        {
            var read = ClassClosureReading.PathOf(path);
            by[read] = by.GetValueOrDefault(read) + times;
        }

        return by;
    }

    /// <summary>
    /// Each file and symbol a judgement of <paramref name="record"/> asks <paramref name="proof"/>'s
    /// <see cref="ClassClosureProof.Declares"/> of by name - each home's, and each deleted site's that names a path, by the symbol
    /// it is asked of first (<see cref="SymbolAsked"/>), each once: what a checker that reads a file's text before the judgement reads it
    /// for, so the judgement asks nothing it did not read. A whole file is asked of no symbol besides, which its presence alone
    /// answers.
    /// </summary>
    /// <param name="record">The record judged.</param>
    /// <param name="proof">What it is judged against.</param>
    public static IReadOnlyList<(string Path, string Symbol)> DeclarationsAsked(IReadOnlyList<ClassClosureRecord> record, ClassClosureProof proof)
    {
        ArgumentNullException.ThrowIfNull(record);
        ArgumentNullException.ThrowIfNull(proof);

        return
        [
            .. record
                .SelectMany(entry => entry.Sites
                    .Where(site => site.After == ClassClosureRecord.Deleted && Reads(site.Path, proof.Unreachable))
                    .Select(site => (site.Path, Symbol: SymbolAsked(entry, site, proof)))
                    .Concat(Reads(entry.HomePath, proof.Unreachable) && !proof.NamesTheFile(entry.HomePath, entry.HomeSymbol) ? [(entry.HomePath, entry.HomeSymbol)] : []))
                .Where(asked => !string.IsNullOrWhiteSpace(asked.Symbol))
                .Distinct(),
        ];
    }

    /// <summary>
    /// Whether <paramref name="path"/>, a site's or a home's as a record names it, or a path the agent changed, is read: some
    /// path no reach of the record refuses (<see cref="OutOfReach"/>). The one rule of which of a record's paths a file system
    /// is asked of: one it refuses is refused at the record's door (<see cref="Judge"/>), and never looked at or read, by the
    /// check's questions or its search for a pin's tests, for the record is an agent's.
    /// </summary>
    /// <param name="path">The path, as the record holds it (<see cref="ClassClosureReading.PathOf"/>).</param>
    /// <param name="unreachable">Why the agent's own file tools may not read a path (<see cref="ClassClosureProof.Unreachable"/>); null where nothing is read.</param>
    public static bool Reads(string path, Func<string, string?>? unreachable) => !string.IsNullOrWhiteSpace(path) && OutOfReach(path, unreachable) is null;

    /// <summary>
    /// Why <paramref name="path"/>, a site's or a home's as a record names it, is no file of the tree the check may read,
    /// said after the path: absolute on some platform (<see cref="Platform.PlatformPaths.IsRootedOnAnyPlatform"/>), or climbing
    /// out of the tree with a <c>..</c> part (<see cref="Platform.PlatformPaths.ClimbsOut"/>) - the form the implement schema
    /// gives a record's path - or a place the agent's own file tools may not read, by the place tables an agent's value is
    /// held to (<paramref name="unreachable"/>: a link out of the tree, a spelling no file system reads one way, a read the
    /// agent's policy refuses); null where it is none of these.
    /// </summary>
    /// <param name="path">The path, as the record holds it; not empty.</param>
    /// <param name="unreachable">Why the agent's own file tools may not read a path (<see cref="ClassClosureProof.Unreachable"/>); null where nothing is read.</param>
    public static string? OutOfReach(string path, Func<string, string?>? unreachable)
        => Platform.PlatformPaths.IsRootedOnAnyPlatform(path) ? "is absolute"
            : Platform.PlatformPaths.ClimbsOut(path) ? "climbs out of the tree with '..'"
            : unreachable?.Invoke(path) is { } why ? $"is no place the agent's own file tools may read ({why})"
            : null;

    /// <summary>
    /// Whether <paramref name="path"/> and <paramref name="other"/> name one file of the tree, either separator
    /// (<see cref="ClassClosureReading.PathOf"/>), compared as <paramref name="comparison"/> says: the one comparison of a
    /// class's paths (<see cref="ClassClosureProof.SamePath"/>).
    /// </summary>
    /// <param name="path">A path from the tree's root.</param>
    /// <param name="other">Another.</param>
    /// <param name="comparison">How this machine compares paths.</param>
    public static bool SamePath(string path, string other, StringComparison comparison)
        => string.Equals(ClassClosureReading.PathOf(path), ClassClosureReading.PathOf(other), comparison);

    /// <summary>
    /// What the symbol a deleted site at <paramref name="path"/> names is - the one reading of it, literal first, so a quoted
    /// value that holds a colon and digits (<c>"localhost:5432"</c>) is a literal and never a file's line: the whole file, where
    /// it names no symbol; a literal, in its quotes or a number (<see cref="Codebase.CodebaseGraphQueries.LiteralValue"/>); a
    /// file's line, where the part before its last colon is a file (<see cref="Codebase.CodebaseGraphQueries.FilePart"/>): one a
    /// path separator parts, the site's own file - its path or its file's name - or a file the graph's view holds; one that may
    /// be a file's line or a key path, where no view says whether a file of that name, no separator parting it, is there; something that holds no name a source writes, a separator alone; and else a name, a key path a colon parts
    /// (<c>Servers:0</c>, <c>AllowedHosts:1</c>) among them.
    /// </summary>
    /// <param name="path">The site's path, as the record holds it.</param>
    /// <param name="symbol">The symbol asked, as the record writes it; empty or white space for the whole file.</param>
    /// <param name="comparison">How this machine compares paths.</param>
    /// <param name="held">Whether the graph's view holds a file at a path; null where there is no view.</param>
    public static ClassClosureSiteSymbol SiteSymbolOf(string path, string? symbol, StringComparison comparison, Func<string, bool>? held)
    {
        ArgumentNullException.ThrowIfNull(path);

        if (string.IsNullOrWhiteSpace(symbol))
        {
            return new ClassClosureSiteSymbol.WholeFile();
        }

        if (Codebase.CodebaseGraphQueries.LiteralValue(symbol) is { } value)
        {
            return new ClassClosureSiteSymbol.Literal(value);
        }

        var own = ClassClosureReading.PathOf(path);
        var name = own[(own.LastIndexOf('/') + 1)..];

        bool Placed(string file) => Codebase.CodebaseGraphQueries.FilePart(file, part => SamePath(part, own, comparison) || SamePath(part, name, comparison) || held?.Invoke(part) == true);

        var written = symbol.Trim();

        if (Codebase.CodebaseGraphQueries.FileLine(written) is { } line)
        {
            if (Placed(line.File))
            {
                return new ClassClosureSiteSymbol.Nameless(LineSaid);
            }

            if (held is null)
            {
                return new ClassClosureSiteSymbol.Nameless(
                    "the symbol may be a file's line or a key path, and no codebase graph of the worktree says whether a file of that name is there");
            }
        }

        return Codebase.CodebaseGraphQueries.HoldsNoName(written, Placed)
            ? new ClassClosureSiteSymbol.Nameless("the symbol is no name a source writes")
            : new ClassClosureSiteSymbol.Name(Placed);
    }

    /// <summary>What a symbol that is a file's line is, as an untold answer says it.</summary>
    private const string LineSaid = "the symbol is a file's line, which says where a declaration stood and never what stands there now";

    /// <summary>
    /// The symbol a deleted <paramref name="site"/> of <paramref name="entry"/> is asked of first: its own; or, where it names its
    /// whole file (<see cref="ClassClosureProof.NamesTheFile"/>), its class's home's, which may prove the class still there.
    /// </summary>
    private static string SymbolAsked(ClassClosureRecord entry, (string Path, string Symbol, string Before, string After) site, ClassClosureProof proof)
        => proof.NamesTheFile(site.Path, site.Symbol) ? entry.HomeSymbol : site.Symbol;

    /// <summary>
    /// Why the arms an item's own sweep runs - <paramref name="listed"/>, as the builder's answer lists them - are not the
    /// arms its <paramref name="record"/> names, each class's own; null where they are the same, whatever their order: an
    /// arm the record names and the list leaves out would never be swept, and one the list names that no class arms would
    /// be swept for nothing the record claims. An id is one arm however its case is written, as the registry keeps its
    /// ids unique and a sweep selects them (<see cref="DssHarness.Core.Mutations.MutationRegistry.Find"/>).
    /// </summary>
    /// <param name="record">The record.</param>
    /// <param name="listed">The arms the answer lists beside it.</param>
    private static string? ArmsProblem(IReadOnlyList<ClassClosureRecord> record, IReadOnlyList<string> listed)
    {
        List<string> armed = [.. record.Select(entry => entry.ArmId).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase)];
        List<string> unarmed = [.. listed.Except(armed, StringComparer.OrdinalIgnoreCase)];
        List<string> unlisted = [.. armed.Except(listed, StringComparer.OrdinalIgnoreCase)];

        if (unarmed.Count == 0 && unlisted.Count == 0)
        {
            return null;
        }

        List<string> said =
        [
            .. unlisted.Count == 0 ? [] : new[] { $"{Quoted(unlisted)} armed by the record and not listed" },
            .. unarmed.Count == 0 ? [] : new[] { $"{Quoted(unarmed)} listed and armed by no class of the record" },
        ];

        return $"the arms the answer lists for the item's own sweep are not those its record names: {string.Join("; ", said)} - list each arm the record names, and no other";

        static string Quoted(IEnumerable<string> arms) => string.Join(", ", arms.Select(arm => $"'{arm}'"));
    }

    /// <summary>That the home of <paramref name="entry"/> is not where it names it, as the tree stands; null where it is, or where that is not told. A home is where the decision stands: one the tree does not declare closes nothing, whoever named it.</summary>
    private static string? HomeGone(ClassClosureRecord entry, PlannedClass? planned, ClassClosureProof proof)
    {
        if (proof.Declares is not { } holds || !Reads(entry.HomePath, proof.Unreachable) || !holds(entry.HomePath, proof.NamesTheFile(entry.HomePath, entry.HomeSymbol) ? string.Empty : entry.HomeSymbol).Gone)
        {
            return null;
        }

        return planned is not null && proof.SamePath(entry.HomePath, planned.HomePath) && string.Equals(entry.HomeSymbol, planned.HomeSymbol, StringComparison.Ordinal)
            ? $"class '{entry.Class}': the planned home '{entry.HomeSymbol}' in '{entry.HomePath}' is not there: name the home as the tree declares it (home) and why it moved (homeMoved)"
                + (entry.Sites.Any(site => site.After == ClassClosureRecord.Home && proof.SamePath(site.Path, planned.HomePath) && string.Equals(site.Symbol.Trim(), planned.HomeSymbol.Trim(), StringComparison.Ordinal))
                    ? $", and under sites what became of '{entry.HomeSymbol}' in '{entry.HomePath}' - {ClassClosureRecord.Deleted}, where nothing of that name is left there"
                    : string.Empty)
            : $"class '{entry.Class}': the home '{entry.HomeSymbol}' in '{entry.HomePath}' is not there: name the home as the tree declares it";
    }

    /// <summary>What is wrong with one <paramref name="site"/> of <paramref name="entry"/>, held to the tree as it stands and to the paths the agent changed.</summary>
    private static IEnumerable<string> SiteProblems(ClassClosureRecord entry, (string Path, string Symbol, string Before, string After) site, ClassClosureProof proof, IReadOnlySet<string>? changed)
    {
        // A site is a file of the tree: one that names none is refused at the record's door, never asked of a file system,
        // which would look at the tree's root; and one outside the tree, or one the agent's own file tools may not read, is
        // refused alike, never looked at or read.
        if (string.IsNullOrWhiteSpace(site.Path))
        {
            yield return $"class '{entry.Class}': a site names no path: a site is a file of the tree, named by its path from the repository's root";
            yield break;
        }

        if (OutOfReach(site.Path, proof.Unreachable) is { } outside)
        {
            yield return $"class '{entry.Class}': the site '{site.Path}' {outside}: a site is a file of the tree, named by its path from the repository's root, and nothing of it was read";
            yield break;
        }

        if (site.After == ClassClosureRecord.Deleted && proof.Declares is { } declares)
        {
            // A site that is a whole file names no symbol of its own. Its home's name may prove the class still there,
            // and proves nothing by its absence, for the file may have written the class by another name: the file
            // itself is asked for then, gone or not.
            var whole = proof.NamesTheFile(site.Path, site.Symbol);
            var symbol = SymbolAsked(entry, site, proof);
            var named = string.IsNullOrWhiteSpace(symbol) ? null : declares(site.Path, symbol);
            var standing = whole && named != ClassClosureDeclares.Still ? declares(site.Path, string.Empty) : named!;

            // What cannot be told is never passed as deleted, and never said to be there: it is a problem of its own.
            if (!standing.Gone)
            {
                var said = string.IsNullOrWhiteSpace(symbol) ? "the class" : $"'{symbol}'";

                yield return standing.Untold is { } why
                    ? $"class '{entry.Class}': the site '{site.Path}' is deleted, but whether it still declares {said} cannot be told: {why}"
                    : $"class '{entry.Class}': the site '{site.Path}' is deleted, but it still declares {said}";
            }
        }

        if (site.After == ClassClosureRecord.ReadsHome && changed is not null && !changed.Contains(ClassClosureReading.PathOf(site.Path)))
        {
            yield return $"class '{entry.Class}': the site '{site.Path}' reads its home, but the agent changed nothing at it";
        }
    }

    /// <summary>
    /// Each class of <paramref name="planned"/> that <paramref name="record"/> has no entry for, as the plan has it end: its home, and each
    /// site the plan says the end of. What the tree says of those is told beside the entry's lack, so one answer puts both right.
    /// </summary>
    /// <param name="planned">The classes the plan declares.</param>
    /// <param name="record">The record.</param>
    public static IReadOnlyList<ClassClosureRecord> Unrecorded(IReadOnlyList<PlannedClass> planned, IReadOnlyList<ClassClosureRecord> record)
    {
        ArgumentNullException.ThrowIfNull(planned);
        ArgumentNullException.ThrowIfNull(record);

        var recorded = record.Select(entry => entry.Class).ToHashSet(StringComparer.Ordinal);

        return
        [
            .. planned.Where(declared => !recorded.Contains(declared.Id)).Select(declared => new ClassClosureRecord(
                declared.Id,
                declared.Invariant,
                declared.HomePath,
                declared.HomeSymbol,
                HomeMoved: null,
                [.. declared.Sites.Where(site => site.Then is { Length: > 0 }).Select(site => (site.Path, site.Symbol, string.Empty, site.Then!))],
                Searches: [],
                Axes: [],
                CellsPinned: 0,
                PinTests: [],
                ArmId: null,
                ArmWhy: null,
                Neighbours: [],
                Claim: string.Empty,
                HomeAudit: null)),
        ];
    }

    /// <summary>
    /// The problems of one entry of the record, judged against its class's plan and the proof, whose changed paths are
    /// <paramref name="changed"/>; the files whose text a test's name was sought in and not read named with the first test of
    /// a pin they leave untold, which <paramref name="unreadSaid"/> keeps for each later one to name.
    /// </summary>
    private static IReadOnlyList<string> EntryProblems(ClassClosureRecord entry, PlannedClass? planned, ClassClosureProof proof, IReadOnlySet<string>? changed, Lookups lookups, ref (string Class, string Test)? unreadSaid)
    {
        List<string> problems = [];

        // The plan named the class's one home: a record that names another moved it, and says why or is refused. Its path is
        // another only as the plan check reads paths (SamePath): the plan's spelling of the file, which that check took, and
        // git's in the record are one file.
        if (planned is not null
            && (!proof.SamePath(entry.HomePath, planned.HomePath) || !string.Equals(entry.HomeSymbol, planned.HomeSymbol, StringComparison.Ordinal))
            && string.IsNullOrWhiteSpace(entry.HomeMoved))
        {
            problems.Add($"class '{entry.Class}': the home is '{entry.HomeSymbol}' in '{entry.HomePath}', not the planned '{planned.HomeSymbol}' in '{planned.HomePath}', and the record says not why it moved (homeMoved)");
        }

        var recorded = entry.Sites.Select(site => (Path: PathKey(site.Path), Symbol: site.Symbol.Trim())).ToHashSet();

        foreach (var (path, symbol, _) in planned?.Sites ?? [])
        {
            if (!recorded.Contains((PathKey(path), symbol.Trim())))
            {
                problems.Add($"class '{entry.Class}': the site '{path}'{(string.IsNullOrWhiteSpace(symbol) ? string.Empty : $" '{symbol}'")} has no after in the record");
            }
        }

        // A path as every path of a class is read, folded where this machine folds a path's case.
        string PathKey(string path) => proof.PathComparison is StringComparison.OrdinalIgnoreCase ? ClassClosureReading.PathOf(path).ToUpperInvariant() : ClassClosureReading.PathOf(path);

        var homeGone = HomeGone(entry, planned, proof);

        if (homeGone is not null)
        {
            problems.Add(homeGone);
        }

        // A home is a file of the tree as a site is: one outside it, or one the agent's own file tools may not read, is refused
        // at the record's door, and its file never read.
        if (planned is null && proof.Calls is not null && string.IsNullOrWhiteSpace(entry.HomePath))
        {
            problems.Add($"class '{entry.Class}' is none of the plan's, and its record names no home: a class the plan lacked is recorded whole, its invariant, its home and its sites");
        }

        if (!string.IsNullOrWhiteSpace(entry.HomePath) && OutOfReach(entry.HomePath, proof.Unreachable) is { } homeOutside)
        {
            problems.Add($"class '{entry.Class}': the home '{entry.HomePath}' {homeOutside}: a home is a file of the tree, named by its path from the repository's root, and nothing of it was read");
        }

        foreach (var site in entry.Sites)
        {
            problems.AddRange(SiteProblems(entry, site, proof, changed));
        }

        foreach (var (data, call) in entry.Searches)
        {
            var search = data.Length == 0 ? "a search" : $"the search for '{data}'";

            if (call.Length == 0)
            {
                problems.Add($"class '{entry.Class}': {search} cites no call: a search that was not made does not count");
                continue;
            }

            if (proof.Calls is not { } calls)
            {
                // A manual lane, judged by hand: the call is read as given, its command line, for no stream holds it.
                continue;
            }

            if (!calls.TryGetValue(proof.IdOf(call), out var cited))
            {
                // A number the answer's own door found no call for was said there, with the calls it may cite.
                if (!proof.NumbersSaid || data.Length > 0)
                {
                    problems.Add($"class '{entry.Class}': {search} cites {CallSaid(call)}, which is not a tool call of this item's stored streams");
                }

                continue;
            }

            // A search is made by a call whose tool ran, however it ended: a search that found nothing is the evidence a
            // class of one site rests on. A call refused, or whose input did not read, searched nothing.
            if (!cited.Ran)
            {
                problems.Add($"class '{entry.Class}': {search} cites {CallSaid(call)}, which never ran: a call refused, or whose input did not read, searched nothing");
            }
            else if (data.Length == 0 && !proof.NumbersSaid && !Agents.AgentCallLog.Answers(Agents.AgentCallLog.Search, cited.Tool))
            {
                problems.Add($"class '{entry.Class}': {search} cites {CallSaid(call)}, a call of {cited.Tool}, which searches nothing");
            }
        }

        foreach (var neighbour in entry.Neighbours)
        {
            var (cell, measuredBy, result, reason) = neighbour;

            if (result == ClassClosureRecord.Unmeasured)
            {
                if (reason.Length == 0)
                {
                    problems.Add($"class '{entry.Class}': the neighbour '{cell}' is unmeasured with no reason");
                }

                continue;
            }

            if (neighbour.Leg is { } leg)
            {
                if (proof.Measures is not null)
                {
                    problems.AddRange(UnshownBy(entry, neighbour, leg, proof, lookups.Runs));
                }

                continue;
            }

            if (measuredBy.Length == 0)
            {
                problems.Add($"class '{entry.Class}': the neighbour '{cell}' is measured by no call");
                continue;
            }

            if (proof.Measures is not { } measures)
            {
                // A manual lane: the measurement is read as given, its command line.
                continue;
            }

            var named = $"the neighbour '{cell}'";
            var id = proof.IdOf(measuredBy);

            // The streams' measure calls alone, by the runtime's name whichever client called them (AgentStreamCalls.ToolOf),
            // whatever they answered.
            if (!measures.TryGetValue(id, out var cited))
            {
                problems.Add($"class '{entry.Class}': {named} is measured by {CallSaid(measuredBy)}, which is not a measure call of this item's stored streams");
                continue;
            }

            // What the call measured is its own record's, never the builder's word for it: one that answered otherwise than the
            // record says did not show what it claims. The cell it was given is a label: one measurement shows every cell
            // whose tests it ran, and which tests they were stands beside the cell for the review to judge.
            if (cited.Measured is not { } measured)
            {
                problems.Add($"class '{entry.Class}': {named} is measured by {CallSaid(measuredBy)}, whose record '{cited.Record}' cannot be read");
                continue;
            }

            if (!string.Equals(measured.Result, AnswerOf(result), StringComparison.Ordinal))
            {
                problems.Add($"class '{entry.Class}': the neighbour '{cell}' is '{result}' in the record, but {CallSaid(measuredBy)} that measured it answered '{measured.Result}'");
                continue;
            }

            if (measured.Result == ClassClosureRecord.Unmeasured)
            {
                problems.Add($"class '{entry.Class}': the neighbour '{cell}' is measured by {CallSaid(measuredBy)}, which measured nothing: name the cell unmeasured, with the reason");
                continue;
            }

            // The newest run of its tests in the tree as it is shows it, whichever run the record cites.
            if (lookups.Runs.Shows(measured.Leg, measured.Tests))
            {
                continue;
            }

            // What holds of a measurement is its newest word: a pass a later call of the same measurement failed no longer
            // shows the cell passing, and the failing call shows the failure, never the fix - a fix is shown by the same
            // tests measured again after it, the newest of them passing. The builder's word that it fixed the cell is not
            // one, nor a pass of other tests or on another leg that it named by the cell.
            (string Call, ClassClosureMeasured Measured)? newest = lookups.NewestAfter.TryGetValue(id, out var later) ? later : null;
            if (result == "passed" && newest is { Measured.Result: "failed" } broken)
            {
                problems.Add($"class '{entry.Class}': the neighbour '{cell}' is 'passed' in the record, but {proof.Said(broken.Call)}, the newest to measure it after {CallSaid(measuredBy)}, answered 'failed'");
            }
            else if (result == "failed-fixed" && newest is null)
            {
                problems.Add($"class '{entry.Class}': the neighbour '{cell}' is 'failed-fixed', and no measure call of this item's stored streams measured it passing - on the leg '{measured.Leg}', {measured.TestsSaid} - after {CallSaid(measuredBy)} answered 'failed'");
            }
            else if (result == "failed-fixed" && newest is { Measured.Result: "failed" } still)
            {
                problems.Add($"class '{entry.Class}': the neighbour '{cell}' is 'failed-fixed', but {proof.Said(still.Call)}, the newest to measure it after {CallSaid(measuredBy)}, answered 'failed'");
            }
            else if (!proof.TestsToCome && (newest ?? (id, measured)) is { Measured: { Old: { } old, TreeUnkept: false } } shown)
            {
                problems.Add($"class '{entry.Class}': the neighbour '{cell}' is shown by no run of the tree as it is: {SaidOf(proof, shown)} is too old, for {old}; run its tests once more");
            }
        }

        // What ran of the tree as it is says what is there, by the lookup a cell is read by; only then the graph and the files. While
        // tests are to come, a name nothing told yet waits on them, as a cell does.
        if (proof.TestDeclared is { } declared && !proof.TestsToCome)
        {
            // A test no file read writes is undeclared only where every file its name was sought in was read, and every file the
            // agent changed may be: one whose text was not read - refused, as it is looked at or as it is opened, changed while it
            // was read, or no text the graph reads - may write it, so the test cannot be told, naming those files and why once,
            // with the first such test, and that test with each later one.
            foreach (var test in entry.PinTests.Where(test => !lookups.Runs.Told(test) && !declared(test)))
            {
                if (proof.TestsUnread.Count == 0)
                {
                    var whole = lookups.Runs.EndingSo(test);

                    problems.Add($"class '{entry.Class}': the test '{test}' of the pin is told by no run of the tree as it is, and neither the codebase graph nor a file read holds its name: "
                        + (whole.Count > 0
                            ? $"the newest runs ran {ReportText.Listed([.. whole.Select(name => $"'{name}'")], "and")}, which {(whole.Count == 1 ? "ends" : "end")} so: write the one you mean, whole"
                            : UntoldPin(test, proof, lookups.Runs)));
                }
                else if (unreadSaid is { } said)
                {
                    problems.Add($"class '{entry.Class}': whether the test '{test}' of the pin is declared in the worktree cannot be told: no run of the tree as it is told it, no file read writes it, and the files whose text was not read are named with the test '{said.Test}' of class '{said.Class}'");
                }
                else
                {
                    problems.Add($"class '{entry.Class}': whether the test '{test}' of the pin is declared in the worktree cannot be told: no run of the tree as it is told it, no file read writes it, and {string.Join("; ", proof.TestsUnread.Select(file => $"the text of '{file.Path}' was not read: {file.Why}"))}");
                    unreadSaid = (entry.Class, test);
                }
            }
        }

        // Where the worktree keeps arms, a class is armed by one of them, or says why it has nothing to mutate - the arm's
        // other form, as the record's schema holds it; one that names neither is refused.
        if (proof.Arms is not null)
        {
            if (entry.ArmId is { } armId)
            {
                if (!lookups.Arms.TryGetValue(armId, out var named))
                {
                    problems.Add($"class '{entry.Class}': the arm '{armId}' is not an arm of the registry its worktree holds");
                }
                else if (homeGone is null && !proof.SamePath(named.Site, entry.HomePath))
                {
                    // Held to a home that is there alone: where the work moved it and the record does not say so, the arm may be right.
                    problems.Add($"class '{entry.Class}': the arm '{armId}' mutates '{named.Site}', not the home '{entry.HomePath}'");
                }
            }
            else if (string.IsNullOrWhiteSpace(entry.ArmWhy))
            {
                problems.Add($"class '{entry.Class}': arms nothing and says not why, but this repository declares an arms registry");
            }
        }

        // The axes the plan's universe says apply are the least the record covers: an axis it leaves out is one the claim
        // never ranges over. One the plan says does not apply has no cell to cover.
        List<string> axes = [.. entry.Axes];
        var covered = entry.Axes.ToHashSet(StringComparer.Ordinal);

        foreach (var axis in (planned?.Axes ?? []).Where(axis => !covered.Contains(axis)))
        {
            problems.Add($"class '{entry.Class}': the universe leaves out the planned axis '{axis}'");
            axes.Add(axis);
        }

        // The claim names an axis by its whole word, as the graph's searches hold one (GraphWord.HeldBy): forms is no word of
        // "platforms", nor region of "regions", so a claim never names an axis by a longer word that holds it. It is read once for
        // every axis.
        if (entry.Claim.Length == 0)
        {
            problems.Add($"class '{entry.Class}': the claim is empty");
        }
        else
        {
            List<string> named = [.. axes.Where(axis => axis.Length > 0)];

            foreach (var (axis, held) in named.Zip(Codebase.GraphWord.HeldBy(named, entry.Claim)))
            {
                if (held)
                {
                    continue;
                }

                problems.Add($"class '{entry.Class}': the claim does not name the axis '{axis}'");
            }
        }

        return problems;
    }

    /// <summary>
    /// Every reason <paramref name="neighbour"/>, which names the leg and the tests that show it, is not shown: a test of them nothing
    /// ran on that leg in the tree as it is - no measure call, no test step of the run - naming the newest run that was too old
    /// where there is one, or one whose newest run there failed; none where the newest run of each passed, whatever cell its call
    /// was given, and where a test nothing ran waits on the run's own tests (<see cref="ClassClosureProof.TestsToCome"/>).
    /// </summary>
    private static List<string> UnshownBy(ClassClosureRecord entry, ClassClosureNeighbour neighbour, string leg, ClassClosureProof proof, ClassClosureRuns runs)
    {
        var said = $"class '{entry.Class}': the neighbour '{neighbour.Cell}'";
        var tests = neighbour.Tests.Count > 0 ? neighbour.Tests : entry.PinTests;
        List<string> problems = [];

        // On a leg that is none, no test runs: nothing is asked of them there.
        if (proof.Legs is { } declared && !declared.Contains(leg, StringComparer.Ordinal))
        {
            problems.Add($"{said} names '{leg}', no leg this run's configuration declares: a cell on another reference is named unmeasured, with the reason");
            return problems;
        }

        if (tests.Count == 0)
        {
            problems.Add($"{said} names no tests that show it, and its class pins none");
        }

        List<string> unrun = [];
        List<(string Test, (string Call, ClassClosureMeasured Measured) Run)> old = [];

        foreach (var test in tests)
        {
            var read = runs.Read(leg, test);

            switch (read.Told)
            {
                case ClassClosureTold.Passed:
                    break;

                case ClassClosureTold.Failed:
                    problems.Add($"{said} is not shown: {SaidOf(proof, read.Run!.Value)}, the newest to run '{test}' on the leg '{leg}', answered 'failed'");
                    break;

                case ClassClosureTold.Untold:
                    problems.Add($"{said} is not shown: whether '{test}' passes on the leg '{leg}' cannot be told, for {SaidOf(proof, read.Run!.Value)} failed after the run that passed it, and {read.Run.Value.Measured.Reported.Untold}: run it there once more");
                    break;

                case ClassClosureTold.Skipped:
                    problems.Add($"{said} is not shown: {SaidOf(proof, read.Run!.Value)} skipped '{test}' on the leg '{leg}', and what did not run shows nothing: name a test that runs there, or name the cell unmeasured, with the reason");
                    break;

                default:
                    if (runs.OldOf(leg, test) is { } before)
                    {
                        old.Add((test, before));
                    }
                    else
                    {
                        unrun.Add(test);
                    }

                    break;
            }
        }

        // What nothing ran yet on the tree as it is, the run's own tests may still run: the check says at its own moment what they left.
        if (proof.TestsToCome)
        {
            return problems;
        }

        foreach (var stale in old.GroupBy(test => test.Run.Call, StringComparer.Ordinal))
        {
            var run = stale.First().Run;

            problems.Add($"{said} is not shown: {SaidOf(proof, run)}, the newest to run {ReportText.Listed([.. stale.Select(test => $"'{test.Test}'")], "and")} on the leg '{leg}', is too old, for {run.Measured.Old}; run it there once more");
        }

        if (unrun.Count == 0)
        {
            return problems;
        }

        // The whole names the newest run there gave that end as one written in part does: said, and none of them taken.
        IReadOnlyList<string> whole = runs.UntoldOn(leg) is null ? [.. unrun.SelectMany(test => runs.EndingSo(leg, test)).Distinct(StringComparer.Ordinal)] : [];

        problems.Add(runs.UntoldOn(leg) is { } untold
            ? $"{said} is not shown: whether {SaidOf(proof, untold)} ran {ReportText.Listed([.. unrun.Select(test => $"'{test}'")], "or")} on the leg '{leg}' cannot be told, for {untold.Measured.Reported.Untold} - a report of each test would tell; without one, name the cell unmeasured, with the reason"
            : $"{said} is not shown: nothing ran {ReportText.Listed([.. unrun.Select(test => $"'{test}'")], "or")}, by that whole name, on the leg '{leg}' in the tree as it is - "
                + (runs.NewestOn(leg) is { } newest
                    ? whole.Count > 0
                        ? $"{SaidOf(proof, newest)}, the newest there, ran {ReportText.Listed([.. whole.Select(name => $"'{name}'")], "and")}, which {(whole.Count == 1 ? "ends" : "end")} so: name under tests the one you mean, whole"
                        : $"{SaidOf(proof, newest)}, the newest there, ran {newest.Measured.TestsSaid}: where those show it, name them under tests; else run them once"
                    : "run them there once, for every cell they show"));

        return problems;
    }

    /// <summary>
    /// What to do of a pin's <paramref name="test"/> no run of the tree as it is told, by what the runs say of it, as
    /// <see cref="UnshownBy"/> asks them of a cell's: run again where one of a tree edited since told it; named as its source
    /// writes it where a run does not say which tests it ran, for no run there would tell a whole name; else written whole and run once.
    /// </summary>
    private static string UntoldPin(string test, ClassClosureProof proof, ClassClosureRuns runs)
        => runs.OldOf(test) is { } old
            ? $"{SaidOf(proof, old)}, the newest to tell it, on the leg '{old.Measured.Leg}', is too old, for {old.Measured.Old}: run it there once more"
            : runs.UntoldOnAny is { } untold
            ? $"whether {SaidOf(proof, untold)} ran it on the leg '{untold.Measured.Leg}' cannot be told, for {untold.Measured.Reported.Untold}: write the test's name as its source writes it"
            : "write it whole, as the leg's reports or list_tests give it, and run it once with measure on the tree as it is";

    /// <summary>A run as a problem names it: the step that made it, else the call.</summary>
    private static string SaidOf(ClassClosureProof proof, (string Call, ClassClosureMeasured Measured) run) => run.Measured.By ?? proof.Said(run.Call);

    /// <summary>
    /// What the measure call a neighbour cites answered, where the neighbour's result is true: <c>failed</c> for
    /// <c>failed-fixed</c> - the measurement showed the failure, and the fix is the item's, after it, shown by the newest
    /// later call of the same measurement answering passed (<see cref="NewestAfter"/>) - and every other result as it is
    /// spelt, <c>passed</c> a call that answered passed.
    /// </summary>
    /// <param name="result">The neighbour's result, as the record spells it.</param>
    private static string AnswerOf(string result) => result == "failed-fixed" ? "failed" : result;

    /// <summary>
    /// Of each measure call of <paramref name="measures"/> whose record says what it measured, by its id, the newest call that made
    /// the same measurement (<see cref="ClassClosureMeasured.Measurement"/>) after it - its record written later - and measured
    /// something: answered passed or failed, for a call answered unmeasured measured nothing of the cell. Of calls whose
    /// records were written at the same moment a failure is the newest, so a pass beside it never speaks for it. A call no
    /// later one measured again has none. Each call's tests read once, for them all.
    /// </summary>
    /// <param name="measures">Every measure call of the item's stored streams, by its id; null where none are read.</param>
    private static Dictionary<string, (string Call, ClassClosureMeasured Measured)> NewestAfter(IReadOnlyDictionary<string, ClassClosureMeasure>? measures)
    {
        List<(string Call, ClassClosureMeasured Measured, ClassClosureMeasurement Made)> calls =
        [
            .. (measures ?? new Dictionary<string, ClassClosureMeasure>())
                .Where(call => call.Value.Measured is not null)
                .Select(call => (call.Key, call.Value.Measured!, call.Value.Measured!.Measurement())),
        ];
        var newest = new Dictionary<ClassClosureMeasurement, (string Call, ClassClosureMeasured Measured)>();

        foreach (var (call, measured, made) in calls)
        {
            if (measured.Result is "passed" or "failed")
            {
                newest[made] = ClassClosureRuns.Later(newest.TryGetValue(made, out var last) ? last : null, (call, measured))!.Value;
            }
        }

        var after = new Dictionary<string, (string Call, ClassClosureMeasured Measured)>(StringComparer.Ordinal);

        foreach (var (call, measured, made) in calls)
        {
            if (newest.TryGetValue(made, out var last) && last.Measured.Written > measured.Written)
            {
                after[call] = last;
            }
        }

        return after;
    }

    /// <summary>
    /// The audits one entry requires, and its home's touches and hotspots: the touches of every path that is its home's as
    /// the class's paths are compared (<see cref="ClassClosureProof.SamePath"/>), git's spelling of the file among them.
    /// </summary>
    private static void AuditsAndTouches(ClassClosureRecord entry, ClassClosureProof proof, Lookups lookups, List<string> audits, List<ClassClosureHotspot> hotspots, List<ClassClosureTouch> touches)
    {
        var home = ClassClosureReading.PathOf(entry.HomePath);
        var byOthers = lookups.ByOthers.GetValueOrDefault(home);
        var all = lookups.All.GetValueOrDefault(home);
        touches.Add(new ClassClosureTouch(entry.Class, entry.HomePath, byOthers, all));

        if (all >= proof.HotspotAt)
        {
            hotspots.Add(new ClassClosureHotspot(entry.Class, entry.HomePath, all));
        }

        if (entry.HomeAudit is not null)
        {
            return;
        }

        if (proof.TouchesRequired > 0 && byOthers >= proof.TouchesRequired)
        {
            audits.Add($"class '{entry.Class}': home touched {ReportText.Times(byOthers)} in this run by other work");
        }
        else if (proof.ReopenedTwice?.Contains(entry.Class) == true)
        {
            audits.Add($"class '{entry.Class}' reopened twice");
        }
    }
}
