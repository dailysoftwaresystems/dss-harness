using System.Text.Json.Nodes;
using DssHarness.Core.Agents.Runtime;
using DssHarness.Core.Execution;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Results;
using DssHarness.Core.Testing.Shards;

namespace DssHarness.Tests;

/// <summary>
/// The red entries a prompt names the logs of, said again as a step is told them: each log by what the step reads it by or by
/// nothing, wherever a value or a text names it, and a prompt filled again with the values so said.
/// </summary>
public sealed class RedLogsTests
{
    /// <summary>A leg not let start says in its ledger who held the machine; an agent told of the leg is told that others did, never another repository's tree or run. Red where the entry holds the ledger's words.</summary>
    [Fact]
    public void ALegNotLetStart_IsToldToAnAgent_NamingNoOtherTree()
    {
        var holder = Holder("/home/me/another").Describe();
        var slot = new ProcessSlotRefusedException("linux", "test", $"not admitted after 1m waiting for one of this machine's 4 process slot(s), held by {holder}; {holder}").Message;
        var line = new LedgerLine("linux", LegVerdict.NotAdmitted, TimeSpan.Zero, slot, false, [], TimeSpan.Zero, TimeSpan.Zero, null, [])
        {
            Admission = new AdmissionFact(true, 60),
            Shards = new LegShards(1, null, 1, [new LegShard(1, 1, 1, null, 0, "not-admitted", slot)], "l"),
        };

        const string Told = "its test phase was not let start: not admitted after 1m waiting for one of this machine's 4 process slot(s), held by another leg or run of this machine; another leg or run of this machine";
        var entry = LegRedEntry.Unpassed(line, logOf: null);

        Assert.Equal(Told, (string?)entry["detail"]);
        Assert.Equal(Told, (string?)entry["shards"]![0]!["detail"]);
        Assert.Contains(holder, line.Detail, StringComparison.Ordinal);
    }

    /// <summary>
    /// A holder is taken out of whatever words it stands in, in every form it is named in (<see cref="SlotEntry.Describe"/>), and nothing beside it: neither another path said
    /// before it, nor what holds the text together. Red where the one changes and the other does not.
    /// </summary>
    /// <param name="tree">The holder's tree.</param>
    [Theory]
    [InlineData("/home/me/another")]
    [InlineData("/home/me/it's on a disk/another")]
    [InlineData("C:\\src\\another repository")]
    [InlineData("~/another")]
    public void AHolderIsTakenOut_OfWhateverWordsItStandsIn(string tree)
    {
        var one = Holder(tree);
        var all = new[] { one, one with { Variant = "debug" }, one with { Host = "wsl Ubuntu-24.04", Leg = "linux/shard-2of4" }, one with { Host = "ssh builder", ProcessStamp = "s" } };

        foreach (var holder in all)
        {
            Assert.Equal(
                "leg 'linux' of '/repo': not admitted after 1m: it held a heavy-leg slot, and stood behind another leg or run of this machine, 12s; the machine's heavy legs are recorded in '/state/admission.json'",
                SlotEntry.Unnamed($"leg 'linux' of '/repo': not admitted after 1m: it held a heavy-leg slot, and stood behind {holder.Describe()}, 12s; the machine's heavy legs are recorded in '/state/admission.json'"));
        }
    }

    /// <summary>A leg of another repository's run, holding a slot of the machine.</summary>
    private static SlotEntry Holder(string tree) => new("m", 7, "R9", DateTimeOffset.UnixEpoch, "test", "linux", "local", tree, 4);

    /// <summary>What a step that may read no log is told one by.</summary>
    private static string? Nothing(string log, RedRead red) => null;

    /// <summary>What a step's records keep of each entry: one line and a root.</summary>
    private static RedKept Kept(RedRead red) => new(DigestFound.Unread("none is read"), new HandedToAModel(new JsonObject { ["errors"] = 1 }, [$"{red.Leg} ends"]));

    /// <summary>The output of a step whose <paramref name="count"/> legs are red, each with a log handed whole and a shard's.</summary>
    private static JsonObject Output(int count)
        => new()
        {
            ["red"] = new JsonArray(
            [
                .. Enumerable.Range(1, count).Select(leg => new JsonObject
                {
                    ["leg"] = $"l{leg}",
                    ["tail"] = new JsonArray($"l{leg} \"begins\"", $"l{leg} ends"),
                    ["digest"] = null,
                    ["log"] = $"C:\\logs\\l{leg}.log",
                    ["shards"] = new JsonArray(new JsonObject { ["shard"] = "a", ["log"] = $"C:\\logs\\l{leg}.a.log" }),
                }),
            ]),
        };

    /// <summary>An entry of <see cref="Output"/> as a step its logs are kept from is told it.</summary>
    private static string Told(int leg)
        => $$"""{"leg":"l{{leg}}","tail":["l{{leg}} ends"],"digest":{"errors":1},"log":null,"shards":[{"shard":"a","log":null}],"read":"{{KeptResults.EntryId("build", $"l{leg}")}}"}""";

    /// <summary>
    /// An entry whose whole log was handed is told to a step its logs are kept from with its last lines, its root and the id
    /// its items are read by, its shard's log named by nothing too - as a value, and as the log's path alone - and a text that
    /// names no log the run knows, or holds one's path among other words, stays as it is: what a text was made of says that, never
    /// the text (FlowOrigin). Red where one of the ways is passed over (RedLogs.Say), or an unknown name is taken for one.
    /// </summary>
    [Fact]
    public void AnEntry_IsToldAgain_WhereverAValueHoldsIt()
    {
        var output = Output(2);
        var logs = new RedLogs(LegRedEntry.ReadsIn(output, "build", worksIn: null));
        FlowValue[] values =
        [
            FlowValue.Of(output["red"]),
            FlowValue.Of(output["red"]![1]!["log"]),
            FlowValue.Of(JsonValue.Create("Its log is C:\\logs\\l1.log.")),
            FlowValue.Of(JsonValue.Create("other.log")),
        ];
        var told = new RedLogs(logs.In(values));

        Assert.Equal(["l1", "l2"], logs.In(values).Select(red => red.Leg).Order(StringComparer.Ordinal));
        Assert.Equal(
            [$"[{Told(1)},{Told(2)}]", "null", "Its log is C:\\logs\\l1.log.", "other.log"],
            values.Select(value => told.Said(value, Nothing, Kept).AsTemplateText()));
        Assert.Empty(logs.In(values[2..]));

        // Named by the entry's own id, the entry says that once and its lines stand.
        Assert.Equal(
            $$"""{"leg":"l1","tail":["l1 \"begins\"","l1 ends"],"digest":null,"log":"{{KeptResults.EntryId("build", "l1")}}","shards":[{"shard":"a","log":"by id"}]}""",
            told.Said(FlowValue.Of(output["red"]![0]), (log, red) => log == red.Log ? red.Id : "by id", Kept).AsTemplateText());
    }

    /// <summary>
    /// An entry that names no log of its own and hands no root, one shard's log alone, is taken for that log, which is named
    /// by nothing to a step it is kept from. Red where an entry is taken for its own log or its root alone (LegRedEntry.ReadsIn).
    /// </summary>
    [Fact]
    public void AnEntryThatNamesAShardsLogAlone_IsTakenForIt()
    {
        var output = new JsonObject { ["red"] = new JsonArray(new JsonObject { ["leg"] = "l1", ["tail"] = new JsonArray("ends"), ["digest"] = null, ["log"] = null, ["shards"] = new JsonArray(new JsonObject { ["shard"] = "b", ["log"] = "b.log" }) }) };
        var red = Assert.Single(LegRedEntry.ReadsIn(output, "build", worksIn: null));

        Assert.Equal((KeptResults.EntryId("build", "l1"), (string?)null, false), (red.Id, red.Log, red.Rooted));
        Assert.Equal(["b.log"], red.Beside);
        Assert.Equal(
            """[{"leg":"l1","tail":["ends"],"digest":null,"log":null,"shards":[{"shard":"b","log":null}]}]""",
            new RedLogs([red]).Said(FlowValue.Of(output["red"]), Nothing, Kept).AsTemplateText());
    }

    /// <summary>
    /// Entries are found and said again in one pass over what a prompt reads, however many of them it holds. Red where each is
    /// looked for over the whole again.
    /// </summary>
    [Fact]
    public void EntriesAreSaidAgain_InOnePass_HoweverMany()
        => LinearWork.Holds(
            count =>
            {
                var output = Output(count);
                var logs = new RedLogs(LegRedEntry.ReadsIn(output, "build", worksIn: null));
                FlowValue[] values = [FlowValue.Of(output["red"])];

                return () =>
                {
                    var told = new RedLogs(logs.In(values));

                    foreach (var value in values)
                    {
                        _ = told.Said(value, Nothing, Kept);
                    }
                };
            },
            20);

    /// <summary>
    /// A prompt filled again reads each name as the run held it when it was first filled, and the run no more: a side of
    /// <c>??</c> the first fill passed over is read before the run goes on, the value said again takes the other side, a name
    /// that read something and reads nothing of what is said now is null but for an id, and each name is read of the run once.
    /// Red where a later read asks the run (FlowPromptFill.Close), or a name with nothing to read is spelt as it stands.
    /// </summary>
    [Fact]
    public void APromptFilledAgain_ReadsWhatTheRunHeld_AndAsksItNothing()
    {
        var id = KeptResults.EntryId("build", "l1");
        var held = new Dictionary<string, JsonNode?>(StringComparer.Ordinal)
        {
            ["a"] = new JsonObject { ["log"] = "x.log", ["read"] = id, ["more"] = "y" },
            ["b"] = "the other",
        };
        var asked = new List<string>();
        var fill = new FlowPromptFill(
            "{a.log ?? b} {a.log} {a.read} {a.more}",
            path =>
            {
                asked.Add(path.Whole);
                var value = FlowValue.Of(held[path.Root]);

                foreach (var member in path.Steps)
                {
                    value = FlowValue.Of((value.ToNode() as JsonObject)?[member.Key!]);
                }

                return new(value, path.Steps.Count);
            },
            _ => null);
        var values = new List<string>();

        Assert.Equal($"x.log x.log {id} y", FlowTemplate.Joined(fill.Fill(values, out var problem)!));
        Assert.Null(problem);

        var closed = fill.Close([]);
        held.Clear();

        var (pieces, again, untold) = closed.Over(value => value.AsTemplateText() is "x.log" or "y" ? FlowValue.Of(null) : value);

        // A name that reads nothing now is spelt, and no value of the run's is handed for it.
        Assert.Equal($"the other null {id} null", FlowTemplate.Joined(pieces));
        Assert.Equal(["the other", id], again);
        Assert.Empty(untold);
        Assert.Contains("b", asked);
        Assert.Equal(asked.Distinct(StringComparer.Ordinal), asked);
    }

    /// <summary>
    /// A placeholder whose operator is given a value it does not take once the value is finished is filled as null, why said
    /// once however often the name stands, and one the fill passed over is read of what the run held. Red where the refusal is
    /// raised, or a side the fill passed over is not read as the prompt is closed (FlowReads.Close).
    /// </summary>
    [Fact]
    public void APlaceholderAnOperatorRefusesOfAFinishedValue_IsFilledAsNull_WithWhyOnce()
    {
        var fill = new FlowPromptFill(
            "{any(a.rows, it == 'x')} {any(a.rows, it == 'x')} {a.log ?? a.more}",
            path => path.Root == "it" ? throw new InvalidOperationException("'it' is the list's") : new(FlowValue.Of(new JsonObject { ["log"] = "x.log", ["rows"] = new JsonArray("x"), ["more"] = "y" }[path.Steps[0].Key!]), 1),
            _ => null);

        Assert.Equal("true true x.log", FlowTemplate.Joined(fill.Fill([], out _)!));

        var (pieces, values, untold) = fill.Close([]).Over(value => value.AsTemplateText() == "x.log" || value.ToNode() is JsonArray ? FlowValue.Null : value);

        Assert.Equal("null null y", FlowTemplate.Joined(pieces));
        Assert.Equal(["y"], values);
        Assert.Equal(["'{any(a.rows, it == 'x')}' is told as null, for this step is not told all it reads: 'a.rows' is null, and any looks into a list."], untold);
    }

    /// <summary>
    /// A value carried from one used workflow into the next is told again from what the first of them read, each step of the
    /// way once, however many there are. Red where each value is made again from the first for every one after it
    /// (FlowOriginsTold), or what was read of one is gone over again for another (FlowReadsKept.Values).
    /// </summary>
    [Fact]
    public void AValueCarriedOn_IsToldAgain_OnceAUse_HoweverDeep()
        => LinearWork.Holds(
            count =>
            {
                var origin = Carried("red.tail", path => new(FlowValue.Of(new JsonObject { ["log"] = "x.log", ["tail"] = "its text" }), 0));

                for (var use = 1; use < count; use++)
                {
                    var from = origin;
                    origin = Carried("input.said ?? input.said", _ => new(FlowValue.Of(new JsonObject { ["said"] = "its text" }), 0) { From = new Dictionary<string, FlowOrigin>(StringComparer.Ordinal) { ["said"] = from } });
                }

                return () =>
                {
                    var fill = new FlowPromptFill("{input.said}", _ => new(FlowValue.Of(new JsonObject { ["said"] = "its text" }), 0) { From = new Dictionary<string, FlowOrigin>(StringComparer.Ordinal) { ["said"] = origin } }, _ => null);

                    Assert.Equal("its text", FlowTemplate.Joined(fill.Fill([], out _)!));
                    Assert.Equal(count + 1, fill.Values.Count());
                    Assert.Equal("withheld", FlowTemplate.Joined(fill.Close([]).Over(value => value.ToNode() is JsonObject entry && entry.ContainsKey("log") ? FlowValue.Of(new JsonObject { ["tail"] = "withheld" }) : value).Pieces));
                };
            },
            20);

    /// <summary>
    /// The logs a list of as many lines as the run has red legs was read of are one origin, whatever it has of either: each item
    /// names it, the log's lines are gone over once, and what the run's step log says of them all is the items and that one. Red
    /// where each item keeps the logs of its own (FlowItemLogs.LogsOf).
    /// </summary>
    [Fact]
    public void TheLogsItemsWereReadOf_AreOneOrigin_HoweverManyItemsAndLegs()
        => LinearWork.Holds(
            count =>
            {
                var red = Output(count)["red"]!.AsArray();
                red[0]!["tail"] = new JsonArray([.. Enumerable.Range(0, count).Select(at => (JsonNode?)$"line {at}")]);
                var logs = new RedLogs(Enumerable.Range(1, count).Select(leg => new RedRead(KeptResults.EntryId("build", $"l{leg}"), "build", null, $"l{leg}", $"C:\\logs\\l{leg}.log")));
                var list = Carried("red[0].tail", _ => new(FlowValue.Of(red), 0));

                return () =>
                {
                    var number = 1L;
                    var items = new FlowItemLogs(list, logs, () => ++number);
                    var parts = Enumerable.Range(0, count).Select(at => FlowOrigin.PartOf(FlowValue.Of($"line {at}"), items.Of(at)!, ++number)).ToList();
                    var said = FlowOrigin.Said(parts, new HashSet<long>());

                    Assert.Equal(count + 1, said.Count);
                    Assert.Equal("""["C:\\logs\\l1.log"]""", Assert.Single(said, origin => origin.Kind == "Logs").Reads[0].Value!.ToJsonString());
                };
            },
            20);

    /// <summary>
    /// The logs each item of a list was read of are found by going down what the list was read of once for the list, however long
    /// the entry it is of and however many uses carried it on: each use looked at once, the entry walked as the run holds it and
    /// copied for no item, each item one step. Red where each item goes down from the top again (as many uses as items, each), or
    /// copies the entry it passes (as many lines as items, each), or the list it takes an item of (as many entries as items, each):
    /// each grows as the square of the size (FlowItemLogs).
    /// </summary>
    [Fact]
    public void TheLogsOfEachItem_AreFoundOnceForTheList_HoweverLongTheEntryAndDeepTheCarry()
        => LinearWork.Holds(
            count =>
            {
                var red = Output(count)["red"]!.AsArray();
                var logs = new RedLogs(Enumerable.Range(1, count).Select(leg => new RedRead(KeptResults.EntryId("build", $"l{leg}"), "build", null, $"l{leg}", $"C:\\logs\\l{leg}.log")));
                var entries = Carried("red", _ => new(FlowValue.Of(red), 0));
                red[0]!["tail"] = new JsonArray([.. Enumerable.Range(0, count).Select(at => (JsonNode?)$"line {at}")]);
                var list = Carried("red[0].tail", _ => new(FlowValue.Of(red), 0));

                for (var use = 1; use < count; use++)
                {
                    var from = list;
                    list = Carried("input.list", _ => new(FlowValue.Of(new JsonObject { ["list"] = new JsonArray() }), 0) { From = new Dictionary<string, FlowOrigin>(StringComparer.Ordinal) { ["list"] = from } }, use + 1);
                }

                return () =>
                {
                    var number = (long)count;
                    var items = new FlowItemLogs(list, logs, () => ++number);
                    var first = items.Of(0);

                    for (var at = 1; at < count; at++)
                    {
                        Assert.Same(first, items.Of(at));
                    }

                    Assert.Equal("""["C:\\logs\\l1.log"]""", first!.Reads.ByPath[FlowOrigin.PartLogs].Value.ToNode()!.ToJsonString());

                    // Each entry of a list of them is an item that names its own log alone.
                    var each = new FlowItemLogs(entries, logs, () => ++number);

                    for (var at = 0; at < count; at++)
                    {
                        Assert.Equal($"""["C:\\logs\\l{at + 1}.log"]""", each.Of(at)!.Reads.ByPath[FlowOrigin.PartLogs].Value.ToNode()!.ToJsonString());
                    }
                };
            },
            20,
            copies: true);

    /// <summary>
    /// The one walk down a value gives what it came to whatever it began at: where it went down nothing, the value it began at
    /// as it was given - a scalar the run holds as no node among them, and Missing - and where it went down a step, what is
    /// there. Red where the value is made of the node the walk holds alone (FlowDown.Value), which a scalar it began at is none
    /// of, so a read whose root reader walked every step of its path - {run.name} - would be filled as null.
    /// </summary>
    [Fact]
    public void TheWalkDownAValue_GivesTheValueItBeganAt_WhereItWentDownNothing()
    {
        var map = FlowValue.Of(new JsonObject { ["x"] = 1 });
        FlowExpression.Segment[] path = [new("x", null)];

        Assert.Equal(
            ("\"name\"", "1.5", "true", "null", true, """{"x":1}""", "1"),
            (FlowDown.Of(FlowValue.Of("name"), null, path, 1).Value.ToNode()!.ToJsonString(),
                FlowDown.Of(FlowValue.Of(1.5), null, [], 0).Value.ToNode()!.ToJsonString(),
                FlowDown.Of(FlowValue.Of(true), null, path, 1).Value.ToNode()!.ToJsonString(),
                FlowDown.Of(FlowValue.Null, null, [], 0).Value.ToNode()?.ToJsonString() ?? "null",
                FlowDown.Of(FlowValue.Missing, null, path, 1).Value.IsMissing,
                FlowDown.Of(map, null, path, 1).Value.ToNode()!.ToJsonString(),
                FlowDown.Of(map, null, path, 0).Value.ToNode()!.ToJsonString()));
        Assert.Null(FlowDown.Of(FlowValue.Of("name"), null, path, 1).Node);
    }

    /// <summary>
    /// The walk down a value and the whole log a red entry's lines are the end of are made by their makers, each setting all it
    /// holds at once: the walk by its one maker alone, its constructor private, so it is never made without where it began
    /// (FlowDown.Value would give nothing for a scalar); the log by a constructor none outside the tool reaches, how it opens
    /// among what it takes, so a log of a file never opens as one in hand; and nothing of either set after. Red where the walk
    /// is made by a constructor another type reaches, or by default as a value is, the log by a public one, or a part of either
    /// is set after it is made.
    /// </summary>
    [Fact]
    public void TheWalkDownAValueAndAWholeLog_AreMadeByTheirMakersAlone()
    {
        const System.Reflection.BindingFlags Made = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;

        Assert.False(typeof(FlowDown).IsValueType, "FlowDown is a value, made by default with nothing set");
        Assert.All(typeof(FlowDown).GetConstructors(Made), made => Assert.True(made.IsPrivate, $"FlowDown({made.GetParameters().Length} parts) is not private"));
        Assert.All(typeof(WholeLog).GetConstructors(Made), made => Assert.False(made.IsPublic || made.IsFamily || made.IsFamilyOrAssembly, $"WholeLog({made.GetParameters().Length} parts) is reached from outside the tool"));
        Assert.Equal(3, Assert.Single(typeof(WholeLog).GetConstructors(Made), made => made.GetParameters() is not [{ ParameterType: var copied }] || copied != typeof(WholeLog)).GetParameters().Length);

        foreach (var type in new[] { typeof(FlowDown), typeof(WholeLog) })
        {
            Assert.All(type.GetProperties(Made), property => Assert.Null(property.SetMethod));
        }
    }

    /// <summary>
    /// A kept read is narrowed down its path - by its keys and its indexes alike - looking at each value it passes as the run
    /// holds it, and copies the value it ends at alone, however deep the path: a count for each step, the end's nodes copied
    /// once. Red where each step copies what is left below it (FlowReads.Narrowed through FlowValue.Member and At), which
    /// grows as the square of the depth, or where what it ends at is not what the path names.
    /// </summary>
    [Fact]
    public void AKeptRead_IsNarrowedDownItsPath_CopyingOnlyTheValueItEndsAt()
        => LinearWork.Holds(
            count =>
            {
                JsonNode deepest = new JsonObject { ["end"] = "reached" };

                for (var level = 0; level < count; level++)
                {
                    deepest = new JsonObject { ["down"] = new JsonArray(deepest), ["beside"] = level };
                }

                var value = FlowValue.Of(deepest);
                var path = (FlowExpression.Path)FlowExpression.Parse("v" + string.Concat(Enumerable.Repeat(".down[0]", count)));

                return () =>
                {
                    var reads = new FlowReads(_ => new(value, 0));

                    Assert.Equal("""{"end":"reached"}""", reads.Read(path).Value.ToNode()!.ToJsonString());
                };
            },
            20,
            copies: true);

    /// <summary>What <paramref name="written"/> came to, as the run carries it on.</summary>
    private static FlowOrigin Carried(string written, Func<FlowExpression.Path, FlowExpression.PathRead> read, long number = 1)
    {
        var reads = new FlowReads(read);
        _ = FlowExpression.Parse(written).Evaluate(reads.Read);

        return new FlowOrigin(FlowOriginKind.Value, written, number) { Reads = reads.Close([written]) };
    }
}
