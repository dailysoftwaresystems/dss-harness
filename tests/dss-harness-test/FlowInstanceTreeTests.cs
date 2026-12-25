using System.Text;
using DssHarness.Core;
using DssHarness.Core.Orchestration.Flow;

namespace DssHarness.Tests;

/// <summary>
/// A run's instances as one tree of links: a run this build begins names each instance by a key of one length however deep
/// it sits, made from its parent's key and its own mark, the same in every session; every question about an id's place
/// among the others is answered by the links, in work linear in the depth; a run an earlier release began is spelt as it
/// was, and both forms answer alike.
/// </summary>
public sealed class FlowInstanceTreeTests
{
    /// <summary>
    /// Every instance of a keyed tree is named by a key of one length, at any depth, and the same chain made again - a
    /// resume's, a rerun's - names every instance by the same key; its spelling, its declaration's path and its item are
    /// what its earlier-release spelling says, and that spelling read anew names the same key.
    /// </summary>
    [Fact]
    public void AKeyedTree_NamesEveryInstanceByAKeyOfOneLength_TheSameInEverySession_AnyDepth() => LinearWork.AtAnySize(depth =>
    {
        var tree = new FlowInstanceTree(keyed: true);
        var (ids, spelt, path, lastItem) = Chain(tree, depth);

        Assert.All(ids, id => Assert.True(FlowInstanceId.IsKey(id), id));
        Assert.All(ids, id => Assert.Equal(33, id.Length));
        Assert.Equal(spelt, tree.Spelt(ids[^1]));
        Assert.Equal(path, tree.PathOf(ids[^1]));
        Assert.Equal(lastItem, tree.ItemOrNone(ids[^1]));

        var again = new FlowInstanceTree(keyed: true);

        Assert.Equal(ids, Chain(again, depth).Ids);
        Assert.Equal(ids[^1], new FlowInstanceTree(keyed: true).Named(spelt));
    });

    /// <summary>
    /// What an instance's key is, held by the keys themselves: every run on a disk is read, listed and resumed by them, so
    /// the text one is made from - its parent's key, a slash and its own mark - is every release's. Red where a build makes
    /// any other, though it reads its own: it would refuse each run the release before it began.
    /// </summary>
    [Fact]
    public void AnInstancesKey_IsTheOneEveryReleaseMakes()
    {
        var tree = new FlowInstanceTree(keyed: true);
        var rounds = tree.Member(null, "rounds", 1);
        var first = tree.IterationAt(rounds, 1);

        Assert.Equal(
            [
                "_c4cdaa814816b5e06d78fcf682e86f79",
                "_2d435701e35f0e9888dbd24715c83d5d",
                "_eb370fce1585b13bcfb8745d566c956d",
                "_fa69fb08a6ca5d183b78ffbd1f2c74ea",
            ],
            [rounds, first, tree.ItemAt(tree.Member(first, "items", 1), 2), tree.Member(first, "fix", 2)]);
    }

    /// <summary>
    /// A tree that spells its instances, as an earlier release did, makes each the spelling a keyed tree says of its key, and
    /// answers every question of it as the keyed tree answers of the key: the one owner answers both forms by the same links.
    /// The spelt form grows with the depth by its nature, so it is asked where an earlier release's run could reach.
    /// </summary>
    /// <param name="depth">How many segments deep the chain goes.</param>
    [Theory]
    [InlineData(10)]
    [InlineData(1_000)]
    public void BothFormsOfATree_AnswerAlike_AtEveryInstance(int depth)
    {
        var keyed = new FlowInstanceTree(keyed: true);
        var spelling = new FlowInstanceTree(keyed: false);
        var keys = Chain(keyed, depth).Ids;
        var spelt = Chain(spelling, depth).Ids;

        Assert.Equal(keys.Select(keyed.Spelt), spelt);

        for (var at = 0; at < keys.Count; at++)
        {
            var (key, id) = (keys[at], spelt[at]);
            var (scope, name, visit) = keyed.MemberOf(key);

            Assert.Equal((scope.Length == 0 ? string.Empty : keyed.Spelt(scope), name, visit), spelling.MemberOf(id));
            Assert.Equal(spelling.VisitOf(id), keyed.VisitOf(key));
            Assert.Equal(spelling.PlaceOf(id), keyed.PlaceOf(key));
            Assert.Equal(spelling.IterationOf(id), keyed.IterationOf(key));
            Assert.Equal(spelling.LoopOf(id), keyed.LoopOf(key) is { } loop ? keyed.Spelt(loop) : null);
            Assert.Equal(spelling.ItemOrNone(id), keyed.ItemOrNone(key) is { } item ? keyed.Spelt(item) : null);
            Assert.Equal(spelling.PathOf(id), keyed.PathOf(key));
        }
    }

    /// <summary>
    /// Each relative of an instance a keyed tree names - its scope, a sibling, a later visit, another iteration of its loop,
    /// the loop that opened it - is the key its spelling's relative reads.
    /// </summary>
    [Fact]
    public void AKeyedTree_NamesEachRelativeOfAnInstance_AsItsSpellingWould()
    {
        var tree = new FlowInstanceTree(keyed: true);
        var fix = tree.Named("rounds+2#3.items[1].fix+2");

        Assert.Equal((tree.Named("rounds+2#3.items[1]"), "fix", 2), tree.MemberOf(fix));
        Assert.Equal("rounds+2#3.items[1].gate", tree.Spelt(tree.SiblingOf(fix, "gate")));
        Assert.Equal("rounds+2#3.items[1].fix+3", tree.Spelt(tree.OfVisit(tree.Named("rounds+2#3.items[1].fix"), 3)));
        Assert.Equal("rounds+2#3.items[1].fix", tree.Spelt(tree.OfVisit(tree.Named("rounds+2#3.items[1].fix"), 1)));
        Assert.Equal("rounds+2#1", tree.Spelt(tree.WithIteration(tree.Named("rounds+2#3"), 1)));
        Assert.Equal("rounds+2", tree.Spelt(tree.LoopOf(tree.Named("rounds+2#3"))!));
        Assert.Equal("rounds+2#3.items[1]", tree.Spelt(tree.ItemAt(tree.Named("rounds+2#3.items"), 1)));
        Assert.Equal("rounds+2#4", tree.Spelt(tree.IterationAt(tree.Named("rounds+2"), 4)));
        Assert.Equal(3, tree.IterationOf(tree.Named("rounds+2#3")));
        Assert.Equal(2, tree.VisitOf(tree.Named("rounds+2#3")));
        Assert.Null(tree.LoopOf(fix));
    }

    /// <summary>
    /// Two instances are visits of one step of one work item where they stand in the same item, or in none, and are held
    /// under the same names below it: each visit and each iteration below the item set aside, never one outside it.
    /// </summary>
    /// <param name="one">An instance's spelling.</param>
    /// <param name="other">Another's.</param>
    /// <param name="same">Whether they are visits of one step.</param>
    [Theory]
    [InlineData("rounds#1.items[0].fix#2.revise.rework", "rounds#1.items[0].fix#1.revise.rework", true)]
    [InlineData("rounds#2.items[0].fix#1.revise.rework", "rounds#1.items[0].fix#1.revise.rework", false)]
    [InlineData("rounds#1.items[0].fix", "rounds#1.items[1].fix", false)]
    [InlineData("rounds#1.items+2[0].fix", "rounds#1.items[0].fix", false)]
    [InlineData("fix+2", "fix", true)]
    [InlineData("review+2.check+3", "review.check", true)]
    [InlineData("review.check", "review.gate", false)]
    [InlineData("items[0]", "items[0]", true)]
    [InlineData("items[0]", "items", false)]
    public void TwoInstances_AreOneStep_WhereTheyDifferOnlyInVisitsAndIterationsBelowTheirItem(string one, string other, bool same)
    {
        Assert.Equal(same, OrchestrationKit.Spelt.SameStep(one, other));

        var keyed = new FlowInstanceTree(keyed: true);

        Assert.Equal(same, keyed.SameStep(keyed.Named(one), keyed.Named(other)));
    }

    /// <summary>
    /// The work of an instance is its own, then that of each instance around it out to the run's top - a block's visit, a
    /// loop's iteration or item, and the loop's own visit that holds them - at any depth, never that of another visit of its
    /// loop, in either form.
    /// </summary>
    /// <param name="id">An instance's spelling.</param>
    /// <param name="work">The spellings of its work, the innermost first.</param>
    [Theory]
    [InlineData("rounds#2.items[0].fix", new[] { "rounds#2.items[0].fix", "rounds#2.items[0]", "rounds#2.items", "rounds#2", "rounds" })]
    [InlineData("rounds#2.items+2[0].fix", new[] { "rounds#2.items+2[0].fix", "rounds#2.items+2[0]", "rounds#2.items+2", "rounds#2", "rounds" })]
    [InlineData("rounds+2#1.fix", new[] { "rounds+2#1.fix", "rounds+2#1", "rounds+2" })]
    [InlineData("rounds#2", new[] { "rounds#2", "rounds" })]
    [InlineData("review.check", new[] { "review.check", "review" })]
    public void TheWorkOfAnInstance_IsItsOwn_AndThatOfEachAroundIt_ItsLoopsOwnVisitAmongThem(string id, string[] work)
    {
        var spelling = new FlowInstanceTree(keyed: false);

        Assert.Equal(work, spelling.WorkIdsOf(id));

        var keyed = new FlowInstanceTree(keyed: true);

        Assert.Equal(work.Select(keyed.Named), keyed.WorkIdsOf(keyed.Named(id)));
    }

    /// <summary>
    /// The link each record of a keyed run keeps - the key of the instance it stands in and its own mark - holds the run's
    /// instances again in another tree from those links alone, read in any order, at any depth: each key read names the
    /// instance it named, with its spelling, its declaration's path and its item.
    /// </summary>
    [Fact]
    public void AKeyedRunsLinks_HoldItsInstancesAgain_FromTheRecordsAlone_InAnyOrder_AnyDepth() => LinearWork.AtAnySize(depth =>
    {
        var tree = new FlowInstanceTree(keyed: true);
        var (ids, spelt, path, lastItem) = Chain(tree, depth);
        var links = LinksUp(tree, ids[^1]);
        var read = new FlowInstanceTree(keyed: true);

        // Deepest first: each record's link read before the one it stands in.
        Assert.Null(read.Hold(links));
        Assert.All(links, link => Assert.True(read.Reads(link.Id), link.Id));
        Assert.Equal(spelt, read.Spelt(ids[^1]));
        Assert.Equal(path, read.PathOf(ids[^1]));
        Assert.Equal(lastItem, read.ItemOrNone(ids[^1]));
        Assert.Equal(tree.MemberOf(ids[^1]), read.MemberOf(ids[^1]));
        Assert.Equal(ids[^1], read.Find(spelt));
    });

    /// <summary>
    /// A link that makes another key than its record names - a mark of another visit, a mark spelt otherwise, an iteration
    /// under what is no loop's visit, another instance it stands in, one no record links - and a record that keeps no mark,
    /// hold nothing: neither the instance it names nor the one its link would make, nor any that stands in it, while every
    /// other is held. The first that holds nothing is answered by its key, with what is wrong with it: the cause, never one
    /// that stands in it - where the record keeps no mark, and so links nothing, the one that stands in it. Two records
    /// linked to each other hold nothing, and are read once.
    /// </summary>
    /// <param name="wrong">Which link is damaged.</param>
    /// <param name="said">What is said of it, the key it stands in as <c>{parent}</c>.</param>
    [Theory]
    [InlineData("another visit", "its parent and its mark make another key")]
    [InlineData("spelt otherwise", "'fix+02' is not an instance's own mark")]
    [InlineData("iteration of no loop", "'#2' is an iteration's or an item's, and it stands in no loop's visit")]
    [InlineData("another parent", "its parent and its mark make another key")]
    [InlineData("parent unlinked", "it stands in '{parent}', which no link holds")]
    [InlineData("no mark", "it stands in '{parent}', which no link holds")]
    [InlineData("iteration damaged", "its parent and its mark make another key")]
    public void ALinkThatMakesAnotherKey_OrStandsInNothingHeld_HoldsNothing(string wrong, string said)
    {
        var tree = new FlowInstanceTree(keyed: true);
        var rounds = tree.Member(null, "rounds", 1);
        var first = tree.IterationAt(rounds, 1);
        var fix = tree.Member(first, "fix", 2);
        var under = tree.Member(fix, "check", 1);
        (string Id, string? Parent, string? Mark) damaged = wrong switch
        {
            "another visit" => (fix, first, "fix"),
            "spelt otherwise" => (fix, first, "fix+02"),
            "iteration of no loop" => (fix, first, "#2"),
            "another parent" => (fix, rounds, "fix+2"),
            "parent unlinked" => (fix, "_0123456789abcdef0123456789abcdef", "fix+2"),
            "no mark" => (fix, first, null),
            "iteration damaged" => (first, rounds, "#2"),
            _ => throw new ArgumentOutOfRangeException(nameof(wrong), wrong, "no such case"),
        };
        var links = LinksUp(tree, under).Select(link => link.Id == damaged.Id ? damaged : link).ToList();
        var read = new FlowInstanceTree(keyed: true);

        var unheld = read.Hold(links);

        Assert.Equal(
            wrong == "no mark" ? (under, said.Replace("{parent}", fix, StringComparison.Ordinal)) : (damaged.Id, said.Replace("{parent}", damaged.Parent, StringComparison.Ordinal)),
            unheld);
        Assert.True(read.Reads(rounds));
        Assert.Equal(wrong != "iteration damaged", read.Reads(first));
        Assert.False(read.Reads(fix));
        Assert.False(read.Reads(under));
        Assert.False(read.Reads(tree.Member(first, "fix", 1)));
        Assert.False(read.Reads(tree.IterationAt(rounds, 2)));

        var looped = new FlowInstanceTree(keyed: true);
        Assert.Equal((under, $"it stands in '{fix}', which no link holds"), looped.Hold([(fix, under, "fix+2"), (under, fix, "check")]));
        Assert.False(looped.Reads(fix));
        Assert.False(looped.Reads(under));
    }

    /// <summary>A keyed run's links are held again in steps linear in the run's depth, however they are ordered.</summary>
    [Fact]
    public void AKeyedRunsLinks_AreHeldAgain_InWorkLinearInItsDepth()
        => LinearWork.Holds(size =>
        {
            var tree = new FlowInstanceTree(keyed: true);
            var ids = Chain(tree, size).Ids;
            var links = LinksUp(tree, ids[^1]);

            return () =>
            {
                var read = new FlowInstanceTree(keyed: true);
                read.Hold(links);
                _ = read.MemberOf(ids[^1]);
            };
        }, 300, "a keyed run's links held again");

    /// <summary>The link of <paramref name="id"/> and of each instance it stands in, up to the run's top, as their records keep them: the deepest first.</summary>
    private static List<(string Id, string? Parent, string? Mark)> LinksUp(FlowInstanceTree tree, string id)
    {
        var links = new List<(string Id, string? Parent, string? Mark)>();

        for (string? at = id; at is not null;)
        {
            var (parent, mark) = tree.LinkOf(at);
            links.Add((at, parent, mark));
            at = parent;
        }

        return links;
    }

    /// <summary>
    /// A spelling is refused by a keyed tree, a key by a tree that spells, and a key a keyed tree neither made nor read, each
    /// saying why: no id is read as the other form, and no question is answered of an instance the run does not hold.
    /// </summary>
    [Fact]
    public void AnIdOfTheOtherForm_OrAKeyNeverMade_IsRefused()
    {
        var keyed = new FlowInstanceTree(keyed: true);
        var key = keyed.Named("rounds#2.fix");
        var never = "_" + new string('0', 32);

        Assert.Equal("'fix' is not named as this run names its instances: by keys.", Assert.Throws<InvalidOperationException>(() => keyed.VisitOf("fix")).Message);
        Assert.Equal($"'{key}' is not named as this run names its instances: spelt.", Assert.Throws<InvalidOperationException>(() => new FlowInstanceTree(keyed: false).VisitOf(key)).Message);
        Assert.Equal($"'{never}' names no instance this run holds.", Assert.Throws<InvalidOperationException>(() => keyed.VisitOf(never)).Message);
    }

    /// <summary>A key is the mark and 32 lower-case hexadecimal digits, and nothing else is one: no spelling ever reads as a key.</summary>
    /// <param name="id">An id.</param>
    /// <param name="key">Whether it is a key.</param>
    [Theory]
    [InlineData("_0123456789abcdef0123456789abcdef", true)]
    [InlineData("_0123456789abcdef0123456789abcdeF", false)]
    [InlineData("_0123456789abcdef0123456789abcde", false)]
    [InlineData("_0123456789abcdef0123456789abcdef0", false)]
    [InlineData("a0123456789abcdef0123456789abcdef", false)]
    [InlineData("rounds#2.fix", false)]
    public void AKey_IsTheMarkAndItsDigits_AndNoSpellingIsOne(string id, bool key)
        => Assert.Equal(key, FlowInstanceId.IsKey(id));

    /// <summary>
    /// A spelling given back - by a person, a caller or an agent that was shown it - reads to the id the tree holds by it,
    /// at any depth, through the instances held alone: a keyed tree's key, a spelling tree's spelling itself. A key, an
    /// ill-formed spelling and, in a keyed tree, one it holds no instance by read as none, and nothing is made of them.
    /// </summary>
    [Fact]
    public void ASpellingGivenBack_ReadsToTheIdTheTreeHoldsByIt_AnyDepth_AndMakesNothing() => LinearWork.AtAnySize(depth =>
    {
        var keyed = new FlowInstanceTree(keyed: true);
        var (ids, spelt, _, _) = Chain(keyed, depth);

        Assert.Equal(ids[^1], keyed.Find(spelt));
        Assert.Equal(ids[0], keyed.Find(keyed.Spelt(ids[0])));
        Assert.Null(keyed.Find(ids[^1]));
        Assert.Null(keyed.Find($"{spelt}..never"));
        Assert.Null(keyed.Find($"{spelt}.never"));
        Assert.Null(keyed.Find("never"));

        // What a spelling it holds no instance by would name, made in a tree of its own: the keyed tree never made it.
        var made = new FlowInstanceTree(keyed: true);
        Assert.Equal(ids, Chain(made, depth).Ids);
        Assert.False(keyed.Reads(made.Member(ids[^1], "never", 1)));
        Assert.False(keyed.Reads(made.Member(null, "never", 1)));

        var spelling = new FlowInstanceTree(keyed: false);
        Assert.Equal(spelt, spelling.Find(spelt));
        Assert.Null(spelling.Find(ids[^1]));
        Assert.Null(spelling.Find($"{spelt}..never"));
    });

    /// <summary>
    /// A spelling reads to the id its instance is named by whether the tree holds it yet or not - what the tree finds it by
    /// once it does, so a reader that keeps a spelling by it reads it the same however the run grows - and makes nothing;
    /// the work of an instance is its own id and each id of an instance around it, out to the top, a loop's own visit among
    /// them: the ids a spelling that names its work reads to. Both forms of a tree alike.
    /// </summary>
    /// <param name="depth">How many segments deep the chain goes.</param>
    [Theory]
    [InlineData(10)]
    [InlineData(1_000)]
    public void ASpelling_ReadsToTheIdOfItsInstance_HeldOrNot_AndAnInstancesWork_IsItAndEachScopeAroundIt(int depth)
    {
        foreach (var keyed in new[] { true, false })
        {
            var tree = new FlowInstanceTree(keyed);
            var (ids, spelt, _, _) = Chain(tree, depth);
            Assert.Equal(ids[^1], tree.IdFor(spelt));
            Assert.Equal(tree.Find(spelt), tree.IdFor(spelt));
            Assert.Equal([.. Enumerable.Reverse(ids)], tree.WorkIdsOf(ids[^1]));
            Assert.Null(tree.IdFor($"{spelt}..never"));
            Assert.Null(tree.IdFor(ids[^1] == spelt ? "Never" : ids[^1]));

            var empty = new FlowInstanceTree(keyed);
            Assert.Equal(ids[^1], empty.IdFor(spelt));
            Assert.Equal(keyed ? null : spelt, empty.Find(spelt));
        }
    }

    /// <summary>
    /// A keyed tree makes a chain of any depth, and answers every question of each of its instances - its visit, scope,
    /// loop, iteration, item, its lineage - in one step each, and the spelling, the declaration's path, the order of the
    /// deepest beside the top, whether it stands in one beside it, the id its spelling reads to and the ids of its work once each, in steps and text linear in the depth: no question walks the chain again for each
    /// instance, and no key is made from more than its parent's.
    /// </summary>
    [Fact]
    public void ATreeAnyDepth_IsMadeAndAsked_InWorkAndTextLinearInItsDepth()
        => LinearWork.Holds(size => () =>
        {
            var tree = new FlowInstanceTree(keyed: true);
            var ids = Chain(tree, size).Ids;

            foreach (var id in ids)
            {
                _ = tree.VisitOf(id);
                _ = tree.MemberOf(id);
                _ = tree.LoopOf(id);
                _ = tree.IterationOf(id);
                _ = tree.ItemOrNone(id);
                _ = tree.SameStep(id, ids[0]);
            }

            _ = tree.Find(tree.Spelt(ids[^1]));
            _ = tree.IdFor(tree.Spelt(ids[^1]));
            _ = tree.WorkIdsOf(ids[^1]);
            _ = tree.PathOf(ids[^1]);
            _ = tree.Precedes(ids[^1], tree.OfVisit(tree.Member(null, "rounds", 1), 3));
        }, 300, "a chain of instances made and asked");

    /// <summary>
    /// What each instance around some holds of them is read up from each to the first one read before, at any depth: of a
    /// chain, each instance once, under the one it stands in, the top's under no name - in steps as many as the chain's links,
    /// whichever of them is asked first. Red where each is read up to the top again.
    /// </summary>
    /// <param name="deepestFirst">Whether the deepest of the chain is the first given.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WhatEachInstanceAroundSomeHolds_IsReadOnceALink_AnyDepth(bool deepestFirst)
        => LinearWork.HoldsAtAnySize(
            size =>
            {
                var tree = new FlowInstanceTree(keyed: true);
                var ids = Chain(tree, 3 * size).Ids;
                var asked = deepestFirst ? [.. ids.AsEnumerable().Reverse()] : ids;

                return () =>
                {
                    var held = tree.HeldAround(asked);

                    Assert.Equal([ids[0]], held[string.Empty]);
                    Assert.Equal(ids.Count, held.Count);
                    Assert.All(ids.Zip(ids.Skip(1)), link => Assert.Equal([link.Second], held[link.First]));
                    Assert.Empty(held[ids[^1]]);
                };
            },
            "what each instance of a chain holds");

    /// <summary>
    /// A chain of <paramref name="depth"/> segments made in <paramref name="tree"/>, the same at every depth's start: a
    /// repeat's visit and one of its iterations, a forEach's visit and one of its items, a block's visit, in turn - every
    /// instance's id in the order made, with the deepest's whole spelling, its declaration's path and its item.
    /// </summary>
    private static (List<string> Ids, string Spelt, string Path, string? LastItem) Chain(FlowInstanceTree tree, int depth)
    {
        var ids = new List<string>();
        var spelt = new StringBuilder();
        var path = new StringBuilder();
        string? scope = null;
        string? lastItem = null;

        for (var at = 0; at < depth; at++)
        {
            var (name, visit) = (at % 3) switch
            {
                0 => ("rounds", 1 + (at % 2)),
                1 => ("items", 1),
                _ => ("review", 1 + (at / 3 % 2)),
            };

            var member = tree.Member(scope, name, visit);
            ids.Add(member);
            _ = spelt.Append(at == 0 ? string.Empty : ".").Append(name).Append(visit > 1 ? $"+{visit}" : string.Empty);
            _ = path.Append(at == 0 ? string.Empty : ".").Append(name);
            scope = member;

            if (at % 3 == 0)
            {
                scope = tree.IterationAt(member, 1 + (at % 4));
                _ = spelt.Append('#').Append(1 + (at % 4));
                ids.Add(scope);
            }
            else if (at % 3 == 1)
            {
                scope = lastItem = tree.ItemAt(member, at % 4);
                _ = spelt.Append('[').Append(at % 4).Append(']');
                ids.Add(scope);
            }
        }

        return (ids, spelt.ToString(), path.ToString(), lastItem);
    }
}
