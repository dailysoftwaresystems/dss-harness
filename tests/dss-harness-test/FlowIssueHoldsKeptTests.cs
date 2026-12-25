using System.Text.Json.Nodes;
using DssHarness.Core.Orchestration.Flow;

namespace DssHarness.Tests;

/// <summary>
/// What the issues being fixed hold, kept: each issue's part made again alone as what it read turns
/// (<see cref="FlowReadsKept{TAnswer}"/>), and the work items each hold meets kept both ways, found through an index of the
/// names their paths begin with and of the ids they name (<see cref="FlowItemHolds{TItem}"/>) - so a change of one issue
/// costs that issue and the items its hold meets, never every issue or every item.
/// </summary>
public sealed class FlowIssueHoldsKeptTests
{
    /// <summary>A path the run's start tree names a directory of: none here.</summary>
    private static readonly Func<string, bool> NoDirectories = _ => false;

    /// <summary>
    /// An answer is made again only where what it read turned, or it turned itself: of 1,000 entries, each reading a thing of
    /// its own and the first a shared one besides, a turn of one entry's thing makes that entry again alone; a turn of the
    /// shared thing makes the first again; a thing no answer read makes none; an entry told turned is made again; and an
    /// answer made again reads anew, so a thing it no longer reads makes it again no more. Each is made with what it is
    /// asked, in the order of the places.
    /// </summary>
    [Fact]
    public void AnAnswerKept_IsMadeAgainAloneAsWhatItReadTurns()
    {
        var made = new List<int>();
        var reads = new Dictionary<int, string>();
        FlowReadsKept<string>? kept = null;
        kept = new FlowReadsKept<string>(entry =>
        {
            made.Add(entry);
            kept!.Read(reads.GetValueOrDefault(entry, $"thing{entry}"));

            if (entry == 0)
            {
                kept.Read("shared");
            }

            return $"answer{entry}-{made.Count}";
        });

        for (var entry = 0; entry < 1_000; entry++)
        {
            kept.Turned(entry);
        }

        Assert.Equal(1_000, kept.Refresh().Count);
        Assert.Equal([.. Enumerable.Range(0, 1_000)], made);
        made.Clear();

        kept.Turned("thing500");
        Assert.Equal(["500: answer500-501 -> answer500-1"], Said(kept.Refresh()));
        Assert.Equal([500], made);

        kept.Turned("shared");
        kept.Turned("nothing read it");
        kept.Turned(7);
        Assert.Equal(["0: answer0-1 -> answer0-2", "7: answer7-8 -> answer7-3"], Said(kept.Refresh()));
        Assert.Equal([500, 0, 7], made);
        Assert.Equal("answer7-3", kept[7]);

        // Made again, the answer reads what it reads now: the thing it read before makes it again no more.
        reads[500] = "another";
        kept.Turned(500);
        _ = kept.Refresh();
        made.Clear();
        kept.Turned("thing500");
        Assert.Empty(kept.Refresh());
        kept.Turned("another");
        Assert.Single(kept.Refresh());
        Assert.Equal([500], made);
    }

    /// <summary>
    /// A look at what turned costs the entries that read it, never every entry kept: one thing turned among 10 and among
    /// 10,000 entries, each reading a thing of its own, is the same steps (<see cref="DssHarness.Core.Work.Step"/>), counted
    /// never by a clock.
    /// </summary>
    [Fact]
    public void ALookAtWhatTurned_CostsTheEntriesThatReadIt_NeverEveryEntry()
    {
        Assert.Equal(StepsOfOneTurn(10), StepsOfOneTurn(10_000));
    }

    /// <summary>
    /// Which paths a hold holds that an item owns is found in work linear in the paths of both: the item's paths weighed
    /// against every held path at once, by the tree of their names (<see cref="DssHarness.Core.Repository.GlobMeetings"/>)
    /// - 20, 40 and 60 held files and as many owned directories, one owned file among them held. Red where each held path is
    /// matched against every path the item owns, a look through every pair.
    /// </summary>
    [Fact]
    public void WhatAHoldHoldsThatAnItemOwns_IsFoundInWorkLinearInThePathsOfBoth()
        => LinearWork.Holds(
            size =>
            {
                var hold = FlowIssueHold.Of("triage", "the issue", "recover", new JsonArray([.. Enumerable.Range(0, size).Select(at => (JsonNode?)$"lib/held{at}.c")]), [], NoDirectories);
                var item = new JsonObject
                {
                    ["name"] = "item",
                    ["ownedPaths"] = new JsonArray([.. Enumerable.Range(0, size).Select(at => (JsonNode?)$"src/owned{at}/**"), "LIB/held3.c"]),
                };

                return () => Assert.Equal(["lib/held3.c"], hold.Meeting(item));
            },
            20,
            "the paths a hold and an item hold");

    /// <summary>
    /// A hold put meets the work items that own a path it holds - case folded, a directory at a time - and those that name it
    /// among the issues whose fix they need, and no other: it answers each item whose words may have turned, and each item
    /// gives the holds that meet it in their order. Put again saying the same, it answers none; put elsewhere, both the items
    /// it met and those it meets now; taken away, those it met.
    /// </summary>
    [Fact]
    public void AHoldPut_MeetsTheItemsThatOwnAPathItHoldsOrNameIt_AndNoOther()
    {
        var holds = new FlowItemHolds<string>(NoDirectories);
        _ = holds.PutItem("parser", Item("src/parser/**"));
        _ = holds.PutItem("lexer", Item("src/lexer/**"));
        _ = holds.PutItem("every-c-file", Item("**/*.c"));
        _ = holds.PutItem("docs", Item("docs/guide.md"));
        _ = holds.PutItem("needer", Item("tools/**", "triage+2"));
        var parser = Hold("triage", "SRC/Parser/Read.c");

        Assert.Equal(["every-c-file", "parser"], holds.Put(1, parser, 1).Order(StringComparer.Ordinal));
        Assert.Equal([parser], HoldsOf(holds, "parser"));
        Assert.Equal([("SRC/Parser/Read.c", false)], holds.Of("parser").Select(held => (string.Join(", ", held.Met.Paths), held.Met.Needed)));
        Assert.Empty(HoldsOf(holds, "lexer"));
        Assert.Empty(holds.Put(1, Hold("triage", "SRC/Parser/Read.c"), 1));

        var needed = Hold("triage+2", "docs/guide.md");
        Assert.Equal(["docs", "needer"], holds.Put(2, needed, 0).Order(StringComparer.Ordinal));

        // A hold put first among them is given first, whatever its key.
        _ = holds.PutItem("parser", Item("src/parser/**", "triage+2"));
        Assert.Equal([needed, parser], HoldsOf(holds, "parser"));
        Assert.Equal([(string.Empty, true), ("SRC/Parser/Read.c", false)], holds.Of("parser").Select(held => (string.Join(", ", held.Met.Paths), held.Met.Needed)));

        Assert.Equal(["every-c-file", "lexer", "parser"], holds.Put(1, Hold("triage", "src/lexer/Lex.c"), 1).Order(StringComparer.Ordinal));
        Assert.Equal([needed], HoldsOf(holds, "parser"));
        Assert.Equal(["docs", "needer", "parser"], holds.Put(2, null, 0).Order(StringComparer.Ordinal));
        Assert.Empty(HoldsOf(holds, "needer"));
    }

    /// <summary>
    /// A hold put costs the items it may meet, never every item: among 10 and among 10,000 items, each owning a directory of
    /// its own, a hold on a file of one of them takes the same steps (<see cref="DssHarness.Core.Work.Step"/>), counted never
    /// by a clock, and meets that one alone.
    /// </summary>
    [Fact]
    public void AHoldPut_CostsTheItemsItMayMeet_NeverEveryItem()
    {
        Assert.Equal(StepsToPutAHold(10), StepsToPutAHold(10_000));
    }

    /// <summary>
    /// An item put finds the holds it meets through the same index, turned round, and costs the holds it may meet, never
    /// every hold: among 10 and among 1,000 holds, each on a file of its own, an item that owns one of them takes the same
    /// steps and is met by that one alone; one that owns none is met by none.
    /// </summary>
    [Fact]
    public void AnItemPut_FindsTheHoldsItMeets_AndCostsThoseItMayMeet()
    {
        Assert.Equal(StepsToPutAnItem(10), StepsToPutAnItem(1_000));
    }

    /// <summary>
    /// The ids a group of joins also names a hold by name the hold the group is on, and move with it: an id added asks the
    /// items that name it, met from then; the group put on a hold asks every item that names one of its ids, and moved to
    /// another hold both, the first meeting them no more; an id taken asks the items that name it, met no more where nothing
    /// else meets them; a hold put again under the group's key is named by its ids still. An item that began leaves the
    /// index: no hold is asked of it, and a change of the group asks it no more.
    /// </summary>
    [Fact]
    public void TheIdsOfAGroupOfJoins_NameTheHoldTheGroupIsOn_AndMoveWithIt()
    {
        var holds = new FlowItemHolds<string>(NoDirectories);
        _ = holds.PutItem("needs-a", Item("x/**", "join-a"));
        _ = holds.PutItem("needs-b", Item("y/**", "join-b"));
        _ = holds.PutItem("other", Item("z/**"));
        var triage = new object();

        Assert.Empty(holds.Put(1, Hold("triage", "q/one.c"), 1));
        Assert.Empty(holds.Name(triage, "join-a", named: true));
        Assert.Equal(["needs-a"], holds.NameOn(triage, 1));
        Assert.Equal([("triage", "join-a")], HoldsOf(holds, "needs-a").Select(hold => (hold.Issue, string.Join(", ", hold.Also))));
        Assert.Equal(["needs-b"], holds.Name(triage, "join-b", named: true));
        Assert.Equal(["join-a", "join-b"], HoldsOf(holds, "needs-b").Single().Also);

        Assert.Empty(holds.Put(2, Hold("triage+2", "q/two.c"), 2));
        Assert.Equal(["needs-a", "needs-b"], holds.NameOn(triage, 2).Order(StringComparer.Ordinal));
        Assert.Equal([("triage+2", "join-a, join-b")], HoldsOf(holds, "needs-a").Select(hold => (hold.Issue, string.Join(", ", hold.Also))));

        // The first hold, which the ids named before, is met by none of them now, and says none.
        Assert.Empty(holds.Put(1, null, 0));
        Assert.Empty(holds.Put(1, Hold("triage", "q/one.c"), 1));
        Assert.Empty(HoldsOf(holds, "other"));

        Assert.Equal(["needs-a"], holds.Name(triage, "join-a", named: false));
        Assert.Empty(HoldsOf(holds, "needs-a"));
        Assert.Equal(["needs-b"], holds.Put(2, Hold("triage+2", "q/two.c"), 3));
        Assert.Equal([("triage+2", "join-b")], HoldsOf(holds, "needs-b").Select(hold => (hold.Issue, string.Join(", ", hold.Also))));

        Assert.True(holds.TakeItem("needs-b"));
        Assert.Empty(HoldsOf(holds, "needs-b"));
        Assert.Empty(holds.Name(triage, "join-b", named: false));
        Assert.False(holds.TakeItem("needs-b"));
        Assert.Empty(holds.Put(2, null, 0));
    }

    /// <summary>
    /// A join followed to a triage costs the items that name it, never the joins followed there before: its id added to a
    /// group of 10 and of 10,000 ids, with an item naming each, takes the same steps (<see cref="DssHarness.Core.Work.Step"/>),
    /// counted never by a clock, and asks the one item that names it.
    /// </summary>
    [Fact]
    public void AJoinFollowedToATriage_CostsTheItemsThatNameIt_NeverTheJoinsBefore()
    {
        Assert.Equal(StepsToNameOneMore(10), StepsToNameOneMore(10_000));
    }

    /// <summary>The steps one id added takes to a group of <paramref name="size"/> ids on one hold, an item naming each.</summary>
    private static long StepsToNameOneMore(int size)
    {
        var holds = new FlowItemHolds<string>(NoDirectories);
        var triage = new object();
        _ = holds.Put(1, Hold("triage", "q/one.c"), 1);
        _ = holds.NameOn(triage, 1);

        for (var join = 0; join < size; join++)
        {
            _ = holds.PutItem($"item{join}", Item($"src/item{join}/**", $"join{join}"));
            _ = holds.Name(triage, $"join{join}", named: true);
        }

        _ = holds.PutItem("last", Item("src/last/**", "join-last"));
        IReadOnlyCollection<string> met = [];
        var steps = DssHarness.Core.Work.Counted(() => met = holds.Name(triage, "join-last", named: true));

        Assert.Equal(["last"], met);
        Assert.Equal(size + 1, HoldsOf(holds, "last").Single().Also.Count);
        return steps;
    }

    /// <summary>
    /// The index forgets what was taken from it: holds put on 10 and on 10,000 files beneath one directory and each taken
    /// away again leave nothing an item put later pays for - it takes the same steps (<see cref="DssHarness.Core.Work.Step"/>),
    /// counted never by a clock, and is met by none.
    /// </summary>
    [Fact]
    public void HoldsTakenAway_LeaveNothingAnItemPutLaterPaysFor()
    {
        Assert.Equal(StepsToPutAnItemAfterHoldsTaken(10), StepsToPutAnItemAfterHoldsTaken(10_000));
    }

    /// <summary>
    /// An item taken out of the index - it began, ended or was taken back - is never asked again: a hold put on a path it
    /// owns, or one that names an id it needs, answers none, and it is met by none; put again, it is met again.
    /// </summary>
    [Fact]
    public void AnItemTakenOut_IsNeverAskedAgain_TillItIsPutAgain()
    {
        var holds = new FlowItemHolds<string>(NoDirectories);
        _ = holds.PutItem("withdrawn", Item("src/a/**", "triage+2"));
        Assert.True(holds.Holds("withdrawn"));

        Assert.False(holds.TakeItem("withdrawn"));
        Assert.False(holds.Holds("withdrawn"));
        Assert.Empty(holds.Put(1, Hold("triage", "src/a/main.c"), 1));
        Assert.Empty(holds.Put(2, Hold("triage+2", "docs/guide.md"), 2));
        Assert.Empty(HoldsOf(holds, "withdrawn"));

        Assert.True(holds.PutItem("withdrawn", Item("src/a/**", "triage+2")));
        Assert.Equal(["triage", "triage+2"], HoldsOf(holds, "withdrawn").Select(hold => hold.Issue));
    }

    /// <summary>The steps one item put over <paramref name="size"/> holds put beneath its directory and taken away again takes.</summary>
    private static long StepsToPutAnItemAfterHoldsTaken(int size)
    {
        var holds = new FlowItemHolds<string>(NoDirectories);

        for (var hold = 0; hold < size; hold++)
        {
            _ = holds.Put(hold, Hold($"triage+{hold}", $"src/part{hold}/main.c"), hold);
            _ = holds.Put(hold, null, 0);
        }

        var met = true;
        var steps = DssHarness.Core.Work.Counted(() => met = holds.PutItem("item", Item("src/**")));

        Assert.False(met);
        return steps;
    }

    /// <summary>The steps a look takes after one thing turned among <paramref name="size"/> entries, each reading a thing of its own.</summary>
    private static long StepsOfOneTurn(int size)
    {
        FlowReadsKept<string>? kept = null;
        kept = new FlowReadsKept<string>(entry =>
        {
            kept!.Read($"thing{entry}");
            return $"answer{entry}";
        });

        for (var entry = 0; entry < size; entry++)
        {
            kept.Turned(entry);
        }

        _ = kept.Refresh();
        List<(int Entry, string? Was, string? Now)> made = [];
        var steps = DssHarness.Core.Work.Counted(() =>
        {
            kept.Turned("thing3");
            made = kept.Refresh();
        });

        Assert.Equal(["3: answer3 -> answer3"], Said(made));
        return steps;
    }

    /// <summary>The steps one hold put takes among <paramref name="size"/> items, each owning a directory of its own.</summary>
    private static long StepsToPutAHold(int size)
    {
        var holds = new FlowItemHolds<string>(NoDirectories);

        for (var item = 0; item < size; item++)
        {
            _ = holds.PutItem($"item{item}", Item($"src/item{item}/**"));
        }

        IReadOnlyCollection<string> met = [];
        var steps = DssHarness.Core.Work.Counted(() => met = holds.Put(1, Hold("triage", "src/item3/main.c"), 1));

        Assert.Equal(["item3"], met);
        return steps;
    }

    /// <summary>The steps one item put takes among <paramref name="size"/> holds, each on a file of its own.</summary>
    private static long StepsToPutAnItem(int size)
    {
        var holds = new FlowItemHolds<string>(NoDirectories);
        var each = new List<FlowIssueHold>();

        for (var hold = 0; hold < size; hold++)
        {
            each.Add(Hold($"triage+{hold}", $"lib/part{hold}/main.c"));
            _ = holds.Put(hold, each[^1], hold);
        }

        var met = false;
        var steps = DssHarness.Core.Work.Counted(() => met = holds.PutItem("item", Item("lib/part7/**")));

        Assert.True(met);
        Assert.Equal([each[7]], HoldsOf(holds, "item"));
        Assert.False(holds.PutItem("other", Item("bin/**")));
        return steps;
    }

    /// <summary>The holds that meet <paramref name="item"/>, in their order.</summary>
    private static List<FlowIssueHold> HoldsOf(FlowItemHolds<string> holds, string item)
        => [.. holds.Of(item).Select(held => held.Hold)];

    /// <summary>Each answer made again, as the entry's place, the answer it had and the one it has now.</summary>
    private static List<string> Said(List<(int Entry, string? Was, string? Now)> made)
        => [.. made.Select(again => $"{again.Entry}: {again.Was} -> {again.Now}")];

    /// <summary>A hold of the issue <paramref name="issue"/>, holding the one file <paramref name="where"/>.</summary>
    private static FlowIssueHold Hold(string issue, string where)
        => FlowIssueHold.Of(issue, $"the issue {issue}", "recover", new JsonArray(where), [], NoDirectories);

    /// <summary>A work item owning <paramref name="owned"/>, and needing the fix of <paramref name="needs"/> where it is given.</summary>
    private static JsonObject Item(string owned, string? needs = null)
    {
        var item = new JsonObject { ["name"] = "item", ["ownedPaths"] = new JsonArray(owned) };

        if (needs is not null)
        {
            item["needs"] = new JsonArray(needs);
        }

        return item;
    }
}
