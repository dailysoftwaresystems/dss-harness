using System.Text.Json.Nodes;
using DssHarness.Core.Json;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Results;
using DssHarness.Core.Schemas;

namespace DssHarness.Tests;

/// <summary>How a run's class-closure checks and routings are read back from their steps' outputs (<see cref="FlowClosureRecords"/>).</summary>
public sealed class FlowClosureRecordsTests
{
    /// <summary>
    /// The arms an item's sweep runs are those its newest check's record names, each once whatever its case; an entry that says
    /// why it has none gives none. Red where an older check's, or another item's, are run.
    /// </summary>
    [Fact]
    public void AnItemsArms_AreItsNewestChecksRecords()
    {
        static FlowClosureRecords.Step Check(string item, string output) => new("i", item, FlowClosureRecords.CheckType, true, JsonNode.Parse(output));
        FlowClosureRecords.Step[] steps =
        [
            Check("a", """{"record":[{"class":"c","arm":{"id":"old"}}]}"""),
            Check("a", """{"record":[{"class":"c","arm":{"id":"rate"}},{"class":"d","arm":{"why":"none"}},{"class":"e","arm":{"id":"RATE"}},{"class":"f","arm":{"id":"frame"}},7]}"""),
            Check("b", """{"record":[{"class":"c","arm":{"id":"other"}}]}"""),
        ];

        Assert.Equal(["rate", "frame"], FlowClosureRecords.ArmsOf(steps, "a"));
        Assert.Empty(FlowClosureRecords.ArmsOf(steps, "c"));
    }

    /// <summary>
    /// What could not be told of an item's searches is its newest check's word alone, as a review of it reads it; a check an
    /// earlier release stored says none. Red where another item's is given, or an older check's.
    /// </summary>
    [Fact]
    public void WhatCouldNotBeTold_IsTheItemsNewestChecksWord()
    {
        static FlowClosureRecords.Step Check(string instance, string item, string output) => new(instance, item, FlowClosureRecords.CheckType, true, JsonNode.Parse(output));
        FlowClosureRecords.Step[] steps = [Check("a.1", "a", """{"untold":["old"]}"""), Check("b.1", "b", """{"untold":["other"]}"""), Check("a.2", "a", """{"untold":["one","two"]}"""), Check("c.1", "c", """{"record":[]}""")];

        Assert.Equal(["one", "two"], FlowClosureRecords.UntoldOf(steps, "a"));
        Assert.Empty(FlowClosureRecords.UntoldOf(steps, "c"));
        Assert.Empty(FlowClosureRecords.UntoldOf(steps, "d"));
    }

    /// <summary>
    /// A count a step's output holds below none - a class's rounds reopened as a routing answered them, a hotspot's touches
    /// as a check named them, both of which the harness writes - is no count any step answers, so reading it refuses the
    /// record, naming the step's output, the count, where in the output it stands and the least it may be - one for a
    /// hotspot's touches - as a record of the run whose counts are negative is refused: never read as none, as a class
    /// reopened -1 rounds was said never sent back. Where it stands is its place in the output as written: an entry before
    /// it that is no object, which nothing reads, still holds its place. Red where a count below none is read as it is, its
    /// least is misnamed, or its place is counted among the objects alone.
    /// </summary>
    /// <param name="type">The step's type.</param>
    /// <param name="output">What the step answered.</param>
    /// <param name="count">The count it holds, as JSON writes it.</param>
    /// <param name="at">Where in the output the count stands.</param>
    /// <param name="least">The least the count may be, as the refusal says it: none for rounds, one for touches.</param>
    [Theory]
    [InlineData(FlowClosureRecords.RouteType, """{"reopened":[{"class":"c-rate","rounds":-1}]}""", "-1", "$.reopened[0].rounds", "none")]
    [InlineData(FlowClosureRecords.CheckType, """{"passed":true,"problems":[],"hotspots":[{"class":"c-rate","path":"src/Rates/Home.cs","touches":-2}],"touches":[],"record":[]}""", "-2", "$.hotspots[0].touches", "one")]
    [InlineData(FlowClosureRecords.RouteType, """{"reopened":[7,{"class":"c-rate","rounds":-1}]}""", "-1", "$.reopened[1].rounds", "none")]
    [InlineData(FlowClosureRecords.CheckType, """{"passed":true,"problems":[],"hotspots":["src/Rates/Home.cs",{"class":"c-rate","path":"src/Rates/Home.cs","touches":-2}],"touches":[],"record":[]}""", "-2", "$.hotspots[1].touches", "one")]
    public void ACountBelowNoneInAStepsOutput_IsRefused_NamingWhereItStands(string type, string output, string count, string at, string least)
    {
        FlowClosureRecords.Step[] steps = [new("items[0].close", "item-a", type, true, JsonNode.Parse(output))];

        var refused = Assert.Throws<HarnessException>(() =>
        {
            _ = FlowClosureRecords.ReopenedOf(steps, "the run's report");
            _ = FlowClosureRecords.HotspotsOf(steps, "the run's report");
            _ = FlowClosureRecords.ItemsOf(steps, "the run's report");
        });

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.Equal($"The output of 'items[0].close' counts {count} at '{at}', no whole number of {least} or more, and a record is never guessed at: the run's report is not made of it.", refused.Message);
    }

    /// <summary>
    /// A count a step's output holds that is no whole number - a text, a fraction, one past what a count holds, a truth
    /// value, null - is no count any step answers either, so reading it refuses the record in the words a count below none
    /// is refused in, naming the count as JSON writes it and where it stands: never read as none, as a class reopened "2"
    /// rounds, or null rounds, was said never sent back - only a member the output does not hold is none, and never for a
    /// hotspot's touches, whose least is one. Red where a count of the wrong kind is read as none, or its least is misnamed.
    /// </summary>
    /// <param name="type">The step's type.</param>
    /// <param name="output">What the step answered.</param>
    /// <param name="count">The count it holds, as JSON writes it.</param>
    /// <param name="at">Where in the output the count stands.</param>
    /// <param name="least">The least the count may be, as the refusal says it: none for rounds, one for touches.</param>
    [Theory]
    [InlineData(FlowClosureRecords.RouteType, """{"reopened":[{"class":"c-rate","rounds":"2"}]}""", "\"2\"", "$.reopened[0].rounds", "none")]
    [InlineData(FlowClosureRecords.RouteType, """{"reopened":[{"class":"c-rate","rounds":2.5}]}""", "2.5", "$.reopened[0].rounds", "none")]
    [InlineData(FlowClosureRecords.RouteType, """{"reopened":[{"class":"c-rate","rounds":null}]}""", "null", "$.reopened[0].rounds", "none")]
    [InlineData(FlowClosureRecords.CheckType, """{"passed":true,"problems":[],"hotspots":[{"class":"c-rate","path":"src/Rates/Home.cs","touches":3000000000}],"touches":[],"record":[]}""", "3000000000", "$.hotspots[0].touches", "one")]
    [InlineData(FlowClosureRecords.CheckType, """{"passed":true,"problems":[],"hotspots":[{"class":"c-rate","path":"src/Rates/Home.cs","touches":null}],"touches":[],"record":[]}""", "null", "$.hotspots[0].touches", "one")]
    public void ACountOfTheWrongKindInAStepsOutput_IsRefused_AsOneBelowNoneIs(string type, string output, string count, string at, string least)
    {
        FlowClosureRecords.Step[] steps = [new("items[0].close", "item-a", type, true, JsonNode.Parse(output))];

        var refused = Assert.Throws<HarnessException>(() =>
        {
            _ = FlowClosureRecords.ReopenedOf(steps, "the run's report");
            _ = FlowClosureRecords.HotspotsOf(steps, "the run's report");
            _ = FlowClosureRecords.ItemsOf(steps, "the run's report");
        });

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.Equal($"The output of 'items[0].close' counts {count} at '{at}', no whole number of {least} or more, and a record is never guessed at: the run's report is not made of it.", refused.Message);
    }

    /// <summary>
    /// A class's cells pinned that a check's output holds as no count - an earlier release stored its agent's answer as
    /// given, below none, with a fraction or past what a count holds, for no door held it then, or a hand changed the stored
    /// output, which no reader can tell from it - never refuses what reads
    /// the run: the class is kept among its item's counts with its cells pinned left out, said uncounted, and a note names
    /// the step, the count and where it stands and what leaves it out - its place in the record as written, an entry before it
    /// that is no object holding its place. Records an earlier release wrote read forever. Red where such a count refuses the
    /// run's report or its words, is read as none, or its place is counted among the record's objects alone.
    /// </summary>
    /// <param name="count">The count the stored record holds, as JSON writes it.</param>
    [Theory]
    [InlineData("-1")]
    [InlineData("7.5")]
    [InlineData("3000000000")]
    [InlineData("true")]
    public void ACheckOutputAnEarlierReleaseStoredCountingItsCellsPinnedAsNoCount_IsSaidUncounted_NeverRefused(string count)
    {
        FlowClosureRecords.Step[] steps = [new("items[0].close", "item-a", FlowClosureRecords.CheckType, true, JsonNode.Parse($$$"""{"passed":true,"problems":[],"hotspots":[],"touches":[],"record":[{"class":"c-rate","universe":{"axes":[],"cellsPinned":{{{count}}},"cellsArmed":0}},{"class":"c-fee","universe":{"axes":[],"cellsPinned":2,"cellsArmed":0}}]}"""))];

        var (items, uncounted) = FlowClosureRecords.ItemsOf(steps, "the run's report");

        Assert.Equal(
            [("item-a", "c-rate", (int?)null), ("item-a", "c-fee", 2)],
            items.SelectMany(item => item.Classes.Select(@class => (item.Item, @class.Class, @class.CellsPinned))));
        Assert.Equal(
            "'item-a': 0 review round(s), 0 home audit(s), classes 'c-rate' (0 site(s) consolidated, 0 deleted, cells pinned uncounted, 0 neighbour(s) measured, 0 unmeasured, never sent back), "
                + "'c-fee' (0 site(s) consolidated, 0 deleted, 2 cell(s) pinned, 0 neighbour(s) measured, 0 unmeasured, never sent back)",
            Assert.Single(items).Said());
        Assert.Equal(
            [$"The output of 'items[0].close' counts {count} at '$.record[0].universe.cellsPinned', no whole number of none or more, and a record is never guessed at: the run's report leaves it out of its counts, saying it uncounted"],
            uncounted);

        // The report's document leaves the count out, and reads back as it was said.
        var row = Assert.Single(items).ToJson();

        Assert.False(row["classes"]![0]!.AsObject().ContainsKey("cellsPinned"));
        Assert.Equal(items[0].Said(), FlowClosureItem.In(row).Said());

        // An entry before the count that is no object, which nothing reads, still holds its place in the record.
        FlowClosureRecords.Step[] placed = [new("items[0].close", "item-a", FlowClosureRecords.CheckType, true, JsonNode.Parse($$$"""{"passed":true,"problems":[],"hotspots":[],"touches":[],"record":[7,{"class":"c-rate","universe":{"axes":[],"cellsPinned":{{{count}}},"cellsArmed":0}}]}"""))];

        Assert.Equal(
            [$"The output of 'items[0].close' counts {count} at '$.record[1].universe.cellsPinned', no whole number of none or more, and a record is never guessed at: the run's report leaves it out of its counts, saying it uncounted"],
            FlowClosureRecords.ItemsOf(placed, "the run's report").Uncounted);
    }

    /// <summary>
    /// A count a record's schema already said is said once, by the place it stands at - never by words alike, so a count is
    /// never taken for another whose words begin the same: the count at <c>$[1]</c> is not the one at <c>$[10]</c> - and the
    /// work is linear in the problems and the counts, the places gathered once and each count looking its own up, never a
    /// search of every problem for each count. Red where a count the schema said is said again, where one it did not say is
    /// left unsaid, and where the work grows as the problems times the counts.
    /// </summary>
    [Fact]
    public void ACountTheSchemaAlreadySaid_IsToldByItsPlace_InWorkLinearInTheProblemsAndTheCounts()
    {
        static JsonPlace At(int index) => JsonPlace.Root.Item(index).Member("universe").Member("cellsPinned");
        static (IReadOnlyList<JsonSchemaProblem> Said, IReadOnlyList<ClosureCountUnread> Unread) Record(int classes)
            => ([.. Enumerable.Range(0, classes).Where(index => index % 2 == 0).Select(index => new JsonSchemaProblem(At(index), $"{At(index).Path()}: -1 is less than 0, the least it may be"))],
                [.. Enumerable.Range(0, classes).Select(index => new ClosureCountUnread(At(index), $"refused {index}", $"noted {index}"))]);

        var (said, unread) = Record(12);

        Assert.Equal(
            ["refused 1", "refused 3", "refused 5", "refused 7", "refused 9", "refused 11"],
            ClosureCountUnread.Unsaid(said, unread).Select(count => count.Refusal));

        long StepsOf(int classes)
        {
            var (manySaid, manyUnread) = Record(classes);
            IReadOnlyList<ClosureCountUnread> unsaid = [];
            var steps = DssHarness.Core.Work.Counted(() => unsaid = ClosureCountUnread.Unsaid(DssHarness.Core.Work.Looked(manySaid), DssHarness.Core.Work.Looked(manyUnread)));

            Assert.Equal(classes / 2, unsaid.Count);
            return steps;
        }

        var small = StepsOf(1000);

        Assert.Equal((2 * small, 4 * small), (StepsOf(2000), StepsOf(4000)));
    }

    /// <summary>
    /// A hotspot is a home touched often enough to name, so a check's output naming one touched fewer than once - none, or
    /// no count at all - names no hotspot any check named: reading it refuses the record, naming where the count stands,
    /// never said touched as none is, which no count of times can say (<c>ReportText.Times</c>), and never
    /// a failure of the harness's own where the run's words or its report say the hotspot. Red where a touches of none is
    /// read as it stands.
    /// </summary>
    /// <param name="hotspot">The hotspot the check's output names.</param>
    /// <param name="count">The count it holds, as JSON writes it; nothing where it holds none.</param>
    [Theory]
    [InlineData("""{"class":"c-rate","path":"src/Rates/Home.cs","touches":0}""", "0")]
    [InlineData("""{"class":"c-rate","path":"src/Rates/Home.cs"}""", "nothing")]
    public void AHotspotTouchedFewerThanOnce_IsRefused_NeverSaidTouched(string hotspot, string count)
    {
        FlowClosureRecords.Step[] steps = [new("items[0].close", "item-a", FlowClosureRecords.CheckType, true, JsonNode.Parse($$"""{"passed":true,"problems":[],"hotspots":[{{hotspot}}],"touches":[],"record":[]}"""))];

        var refused = Assert.Throws<HarnessException>(() => FlowClosureRecords.HotspotsOf(steps, "'{run.hotspots}'"));

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.Equal($"The output of 'items[0].close' counts {count} at '$.hotspots[0].touches', no whole number of one or more, and a record is never guessed at: '{{run.hotspots}}' is not made of it.", refused.Message);
        Assert.Equal(
            [("item-a", new ClassClosureHotspot("c-rate", "src/Rates/Home.cs", 1))],
            FlowClosureRecords.HotspotsOf([steps[0] with { Output = JsonNode.Parse("""{"passed":true,"problems":[],"hotspots":[{"class":"c-rate","path":"src/Rates/Home.cs","touches":1}],"touches":[],"record":[]}""") }], "'{run.hotspots}'"));
    }

    /// <summary>
    /// A record a person wrote - a manual lane's <c>closure.json</c> - that counts its cells pinned below none is read by the
    /// one bound of every count a closing record holds as holding no count of its own, with the refusal its reader refuses
    /// by - naming what holds it and where the count stands, as a step's output is: the record's one reading
    /// (<see cref="ClassClosureRecord.Read"/>), which the check and the fold read by, is the bounded one, never a second
    /// reading of its own that takes the count as it stands. Red where the record reads the count past its bound.
    /// </summary>
    [Fact]
    public void ARecordWhoseCellsPinnedAreBelowNone_IsRefusedWhereItIsRead_NamingWhatHoldsIt()
    {
        var record = JsonNode.Parse("""[{"class":"c-rate","universe":{"axes":[],"cellsPinned":-3,"cellsArmed":0}}]""")!;
        var counts = new ClosureCounts("The closure.json of 'A-1'", "the fold");

        var (read, unread) = ClassClosureRecord.Read(record[0], JsonPlace.Root.Item(0), counts);

        Assert.Null(Assert.IsType<ClassClosureRecord>(read).CellsPinned);
        Assert.Equal("The closure.json of 'A-1' counts -3 at '$[0].universe.cellsPinned', no whole number of none or more, and a record is never guessed at: the fold is not made of it.", Assert.IsType<ClosureCountUnread>(unread).Refusal);

        var (counted, none) = ClassClosureRecord.Read(JsonNode.Parse("""{"class":"c-rate","universe":{"axes":[],"cellsPinned":3,"cellsArmed":0}}"""), JsonPlace.Root, counts);

        Assert.Null(none);
        Assert.Equal(3, Assert.IsType<ClassClosureRecord>(counted).CellsPinned);
    }

    /// <summary>
    /// An agent's answer is held to its counts at the door: the schema the implement step's answer and a manual lane's
    /// <c>closure.json</c> are both held to gives a class's cells pinned and cells armed a least of 0, so an answer counting
    /// one below none is refused like any answer its schema refuses - the agent sent back - and never reaches a check or the
    /// run's report. Red where the schema leaves the count unbounded.
    /// </summary>
    /// <param name="member">The count of the record's universe.</param>
    [Theory]
    [InlineData("cellsPinned")]
    [InlineData("cellsArmed")]
    public void AnAnswerCountingItsCellsBelowNone_IsRefusedByItsSchema(string member)
    {
        var schema = ClassClosureRules.RecordSchema()!;
        JsonNode Record(int count)
        {
            var universe = new JsonObject { ["axes"] = new JsonArray(), ["cellsPinned"] = 0, ["cellsArmed"] = 0 };
            universe[member] = count;
            return new JsonArray(new JsonObject { ["class"] = "c-rate", ["universe"] = universe });
        }

        var bounded = JsonSchemaSubset.Problems(schema, Record(0));
        var below = JsonSchemaSubset.Problems(schema, Record(-1));

        Assert.Equal([$"$[0].universe.{member}: -1 is less than 0, the least it may be"], below.Except(bounded, StringComparer.Ordinal));
        Assert.Equal(bounded.Count + 1, below.Count);
    }

    /// <summary>
    /// A count written as a whole number with a point or an exponent - <c>7.0</c>, <c>1.5e1</c> - is the whole number it
    /// writes, read as the schema at the door reads an integer, so a record the door took is never refused where it is
    /// read as no whole number: one rule of a whole number for the door and every reader of a count. Red where a count is
    /// read by a rule of its own that takes digits alone.
    /// </summary>
    /// <param name="written">The count, as JSON writes it.</param>
    /// <param name="count">The count it writes.</param>
    [Theory]
    [InlineData("7.0", 7)]
    [InlineData("1.5e1", 15)]
    [InlineData("2147483647", int.MaxValue)]
    public void ACountWrittenWithAPointOrAnExponent_IsTheWholeNumberItWrites(string written, int count)
    {
        var schema = ClassClosureRules.RecordSchema()!;
        var record = JsonNode.Parse($$$"""[{"class":"c-rate","universe":{"axes":[],"cellsPinned":{{{written}}},"cellsArmed":0}}]""")!;
        FlowClosureRecords.Step[] steps = [new("items[0].route", "item-a", FlowClosureRecords.RouteType, true, JsonNode.Parse($$$"""{"reopened":[{"class":"c-rate","rounds":{{{written}}}}]}"""))];

        var (read, unread) = ClassClosureRecord.Read(record[0], JsonPlace.Root.Item(0), new ClosureCounts("The closure.json of 'A-1'", "the fold"));

        Assert.Null(unread);
        Assert.Equal(count, Assert.IsType<ClassClosureRecord>(read).CellsPinned);
        Assert.Equal([("c-rate", count)], FlowClosureRecords.ReopenedOf(steps, "the run's report"));
        Assert.DoesNotContain(JsonSchemaSubset.Problems(schema, record), problem => problem.StartsWith("$[0].universe.cellsPinned", StringComparison.Ordinal));
    }

    /// <summary>
    /// The schema an agent's record is held to at the door gives a class's cells pinned and cells armed a most of what a
    /// count holds, so an answer counting past it is refused like any answer its schema refuses - the agent sent back -
    /// never taken at the door and then refused by the reader of the count, where the agent can no longer put it right.
    /// Red where the schema leaves the count with no most.
    /// </summary>
    /// <param name="member">The count of the record's universe.</param>
    [Theory]
    [InlineData("cellsPinned")]
    [InlineData("cellsArmed")]
    public void AnAnswerCountingItsCellsPastWhatACountHolds_IsRefusedByItsSchema(string member)
    {
        var schema = ClassClosureRules.RecordSchema()!;
        JsonNode Record(string count)
        {
            var universe = new JsonObject { ["axes"] = new JsonArray(), ["cellsPinned"] = 0, ["cellsArmed"] = 0 };
            universe[member] = JsonNode.Parse(count);
            return new JsonArray(new JsonObject { ["class"] = "c-rate", ["universe"] = universe });
        }

        var bounded = JsonSchemaSubset.Problems(schema, Record("2147483647"));
        var past = JsonSchemaSubset.Problems(schema, Record("3000000000"));

        Assert.Equal([$"$[0].universe.{member}: 3000000000 is more than 2147483647, the most it may be"], past.Except(bounded, StringComparer.Ordinal));
        Assert.Equal(bounded.Count + 1, past.Count);
    }

    /// <summary>
    /// An item whose record names no class - no entry of it naming one by the record's one class reader - is no item the
    /// run's closure records hold: its record is not given whole, no claim of it is said, and its counts leave it out, one
    /// rule of the three. A record that names one is given as written, every entry whole - one naming no class and one that
    /// is no object among them, in their places - as the check judged it. Red where the record whole keeps an item its counts
    /// leave out, or leaves out an entry of a record it gives.
    /// </summary>
    [Fact]
    public void AnItemWhoseRecordNamesNoClass_IsLeftOutOfTheRecordsWhole_AsItsClaimsAndCountsLeaveIt()
    {
        FlowClosureRecords.Step[] steps =
        [
            new("items[0].close", "item-a", FlowClosureRecords.CheckType, true, JsonNode.Parse("""{"passed":true,"problems":[],"hotspots":[],"touches":[],"record":[{"claim":"it names no class"},{"class":7,"claim":"its class is no text"}]}""")),
            new("items[1].close", "item-b", FlowClosureRecords.CheckType, true, JsonNode.Parse("""{"passed":true,"problems":[],"hotspots":[],"touches":[],"record":[7,{"class":"c-rate","claim":"the rate holds"},{"claim":"it names no class"},null]}""")),
        ];

        Assert.Equal(
            [("item-b", """[7,{"class":"c-rate","claim":"the rate holds"},{"claim":"it names no class"},null]""")],
            FlowClosureRecords.RecordsOf(steps).Select(record => (record.Item, new JsonArray([.. record.Record.Select(entry => entry?.DeepClone())]).ToJsonString())));
        Assert.Equal([("item-b", "c-rate", "the rate holds")], FlowClosureRecords.ClaimsOf(steps));
        Assert.Equal(["item-b"], FlowClosureRecords.ItemsOf(steps, "the run's report").Items.Select(item => item.Item));
    }

    /// <summary>
    /// A class's universe that a check's output holds as no object - null, a text, a list - holds no count of cells pinned,
    /// as a count that is no whole number holds none: said uncounted where it stands, at the universe's place, by what reads
    /// the run, and refused by what judges it - never read as an empty universe whose cells pinned are none. Only a
    /// universe the record does not hold counts none. Red where such a universe is read as an empty one.
    /// </summary>
    /// <param name="universe">The universe the stored record holds, as JSON writes it.</param>
    [Theory]
    [InlineData("null")]
    [InlineData("\"all\"")]
    [InlineData("[]")]
    public void AUniverseThatIsNoObject_HoldsNoCountOfCellsPinned_SaidWhereItStands(string universe)
    {
        FlowClosureRecords.Step[] steps = [new("items[0].close", "item-a", FlowClosureRecords.CheckType, true, JsonNode.Parse($$$"""{"passed":true,"problems":[],"hotspots":[],"touches":[],"record":[{"class":"c-rate","universe":{{{universe}}}},{"class":"c-fee"}]}"""))];

        var (items, uncounted) = FlowClosureRecords.ItemsOf(steps, "the run's report");

        Assert.Equal([("c-rate", (int?)null), ("c-fee", 0)], Assert.Single(items).Classes.Select(@class => (@class.Class, @class.CellsPinned)));
        Assert.Equal(
            [$"The output of 'items[0].close' counts {universe} at '$.record[0].universe', no whole number of none or more, and a record is never guessed at: the run's report leaves it out of its counts, saying it uncounted"],
            uncounted);

        var (judged, unread) = ClassClosureRecord.Read(JsonNode.Parse($$$"""{"class":"c-rate","universe":{{{universe}}}}"""), JsonPlace.Root, new ClosureCounts("The record a row reads", "the row's judgement"));

        Assert.Null(Assert.IsType<ClassClosureRecord>(judged).CellsPinned);
        Assert.Equal($"The record a row reads counts {universe} at '$.universe', no whole number of none or more, and a record is never guessed at: the row's judgement is not made of it.", Assert.IsType<ClosureCountUnread>(unread).Refusal);
    }
}
