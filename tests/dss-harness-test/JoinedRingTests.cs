using System.Text.Json.Nodes;
using DssHarness.Core;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Schemas;
using DssHarness.Core.Walks;
using Place = DssHarness.Core.Orchestration.Flow.WorkflowValidator.AffectedPlace;
using Reading = DssHarness.Core.Schemas.JsonSchemaSubset.Reading;

namespace DssHarness.Tests;

/// <summary>
/// What keys that all ask for one another may be (<see cref="JoinedRing{TSelf, TAsked}"/>), read through the store the check
/// reads them by (<see cref="AskedOnce{TKey, TAnswer}"/>): a typing (<see cref="Reading"/>) and a place of the record of affected
/// tests (<see cref="Place"/>), each what any of the keys takes from outside the ring, whichever is asked first.
/// </summary>
public sealed class JoinedRingTests
{
    /// <summary>
    /// Each key of a ring may be what any of them takes from outside it - as it is, without a kind, a list of it, an item of it -
    /// and no more, whichever is asked first. Red where one asked before the others keeps less than they came to, or where a key
    /// whose reading is not told what another came to stays as it was read first.
    /// </summary>
    /// <param name="first">The key asked first.</param>
    [Theory]
    [InlineData("given")]
    [InlineData("told")]
    [InlineData("kept")]
    [InlineData("item")]
    [InlineData("beside")]
    public void EachOfARing_MayBeWhatAnyOfItTakesFromOutside_WhicheverIsAskedFirst(string first)
    {
        var read = Read(
            new(StringComparer.Ordinal)
            {
                // told -> given -> kept -> told, and a list made of told, an item of which told may be again.
                ["told"] = of => of("given"),
                ["given"] = of => of("kept").Without("null").Or(Reading.Of("string", "null")),
                ["kept"] = of => Reading.AnyOf([of("told"), of("item"), Reading.Of("boolean")])!,
                ["item"] = of => Reading.OrAnything(Reading.ListOf(of("told")).Items),
                ["beside"] = of => Reading.ListOf(of("told")),
            },
            first);

        Assert.Equal(["string", "boolean", "null"], read["told"].Kinds);
        Assert.Equal(["string", "boolean", "null"], read["given"].Kinds);
        Assert.Equal(["string", "boolean", "null"], read["kept"].Kinds);
        Assert.Equal(["string", "boolean", "null"], read["item"].Kinds);
        Assert.Equal(["array"], read["beside"].Kinds);
        Assert.Equal(["string", "boolean", "null"], read["beside"].Items!.Kinds);
    }

    /// <summary>
    /// A ring that takes nothing from outside may be anything, and so may what is asked of it - a member, an item, what it is
    /// where it is not null - and a key that reads what none of the ring can hold: never a kind nothing says. Red where a key
    /// closes as nothing, or as nothing but what is left of it.
    /// </summary>
    [Fact]
    public void ARingThatTakesNothingFromOutside_MayBeAnything()
    {
        var read = Read(
            new(StringComparer.Ordinal)
            {
                ["a"] = of => of("b"),
                ["b"] = of => Reading.OrAnything(of("a").Member("x")),
                ["c"] = of => of("d").Without("null"),
                ["d"] = of => of("c"),
                ["e"] = of => Reading.OrAnything(of("f").Member("x")),
                ["f"] = of => of("f").Or(of("e").Without("boolean")).Or(Reading.Of("boolean")),
            },
            "a", "c", "e");

        Assert.All(new[] { "a", "b", "c", "d" }, key => Assert.Null(read[key].Kinds));
        Assert.Null(read["e"].Kinds);

        // f may be what e is where that is no boolean, or a boolean of its own: anything.
        Assert.Equal(["object", "array", "string", "integer", "number", "boolean", "null"], read["f"].Kinds);
    }

    /// <summary>
    /// A typing may hold itself below a list: <c>told</c> a list of itself is a list whose items are lists at any step down, and one
    /// that may be a text too refuses a member of any item by the whole of what that item may be, whichever key was asked first. A
    /// walk down it ends where its steps do. Red where an item is read as nothing known for holding itself.
    /// </summary>
    /// <param name="first">The key asked first.</param>
    [Theory]
    [InlineData("told")]
    [InlineData("given")]
    [InlineData("mixed")]
    public void AListOfItself_IsAListAtEveryStepDown(string first)
    {
        var read = Read(
            new(StringComparer.Ordinal)
            {
                ["told"] = of => Reading.ListOf(of("given")),
                ["given"] = of => of("told"),
                ["mixed"] = of => Reading.ListOf(of("mixed")).Or(Reading.Of("string")),
            },
            first);

        var down = read["told"];
        var mixed = read["mixed"];

        for (var step = 0; step < 100; step++)
        {
            down = down.Items!;
            mixed = mixed.Items!;
            Assert.Equal(["array"], down.Kinds);
            Assert.Equal(["array", "string"], mixed.Kinds);
        }

        Assert.Null(FlowExpression.Walk(read["mixed"], "told", [new(null, 0), new(null, 1), new("x", null)], out var why));
        Assert.Equal("says 'told[0][1]' is a list or a text, which has no property 'x'", why);
        Assert.Null(FlowExpression.Walk(read["told"], "told", [new(null, 0), new("x", null)], out why));
        Assert.Equal("says 'told[0]' is a list, which has no property 'x'", why);
    }

    /// <summary>
    /// A member of itself, beside a value of a nested schema, may be that value or what the schema nests under the name, at every
    /// depth it nests it: a path the schema holds at one of them is read, and one it holds at none is refused, whichever key was asked
    /// first. Red where the member is asked of the schema's value alone, or where what it finds is not asked again.
    /// </summary>
    /// <param name="first">The key asked first.</param>
    [Theory]
    [InlineData("told")]
    [InlineData("given")]
    public void AMemberOfItself_IsWhatTheSchemaNestsAtAnyDepth(string first)
    {
        var read = Read(
            new(StringComparer.Ordinal)
            {
                ["told"] = of => of("given"),
                ["given"] = of => Reading.OrAnything(of("told").Member("a")).Or(Schema(Object("a", Object("a", Object("b", Text))))),
            },
            first);

        Assert.Equal(["object"], read["told"].Kinds);
        Assert.Equal(["string"], read["told"].Member("b")!.Kinds);
        Assert.Equal(["string"], read["told"].Member("a")!.Member("a")!.Member("b")!.Kinds);
        Assert.Null(read["told"].Member("c"));
        Assert.Null(read["told"].Member("a")!.Member("a")!.Member("a"));
    }

    /// <summary>
    /// A member of what a value is where it is no object, and an item of what it is where it is no list, are nothing, so may be anything;
    /// of what it is where it is not null they are the value's. Red where either is asked of the value as it was before.
    /// </summary>
    [Fact]
    public void AnItemOfWhatIsNoList_IsNone()
    {
        var read = Read(
            new(StringComparer.Ordinal)
            {
                ["list"] = of => of("item").Or(Reading.ListOf(Reading.Of("boolean"))),
                ["item"] = of => Reading.OrAnything(of("list").Without("array").Items),
                ["object"] = of => of("member").Or(Schema(Object("a", Text))),
                ["member"] = of => Reading.OrAnything(of("object").Without("object").Member("a")),
                ["held"] = of => of("given").Or(of("named")).Or(Reading.ListOf(Reading.Of("boolean"))).Or(Schema(Object("a", Text))).Or(Reading.Of("null")),
                ["given"] = of => Reading.OrAnything(of("held").Without("null").Items),
                ["named"] = of => Reading.OrAnything(of("held").Without("null").Member("a")),
            },
            "list", "object", "held");

        Assert.Null(read["item"].Kinds);
        Assert.Null(read["member"].Kinds);
        Assert.Equal(["boolean"], read["given"].Kinds);
        Assert.Equal(["string"], read["named"].Kinds);
    }

    /// <summary>
    /// A path walked from a key of a ring while the ring is read (<see cref="FlowExpression.Walk"/>) - <c>second</c> the member
    /// <c>name</c> of <c>first</c>, which is <c>second</c> or an object whose <c>name</c> is a text - goes through what the ring
    /// closes the key to, as a member asked of it does: <c>second</c> is a text, and <c>first</c> that or the object, whichever key
    /// was asked first. Red where a key still open reads as no kind at all, so the walk stops there and finds anything.
    /// </summary>
    /// <param name="first">The key asked first.</param>
    [Theory]
    [InlineData("first")]
    [InlineData("second")]
    public void APathWalkedFromAKeyOfARing_IsWhatTheRingClosesTheKeyTo(string first)
    {
        var read = Read(
            new(StringComparer.Ordinal)
            {
                ["first"] = of => of("second").Or(Schema(Object("name", Text))),
                ["second"] = of => Reading.OrAnything(FlowExpression.Walk(of("first"), "first", [new("name", null)], out _)),
            },
            first);

        Assert.Equal(["object", "string"], read["first"].Kinds);
        Assert.Equal(["string"], read["second"].Kinds);
    }

    /// <summary>
    /// A ring that takes in a typing another ring closed, which holds itself below a list, closes too: what is asked of it is
    /// asked of each thing it may be once, never of one made anew at each turn. Red where what one that may be any of several
    /// answers is made again for each ring step.
    /// </summary>
    [Fact]
    public void ARingThatTakesInWhatHoldsItself_Closes()
    {
        var before = Read(new(StringComparer.Ordinal) { ["told"] = of => Reading.ListOf(of("told")) }, "told")["told"];
        var read = Read(
            new(StringComparer.Ordinal)
            {
                ["told"] = of => Reading.OrAnything(of("told").Items).Or(before.Or(Reading.ListOf(Reading.Of("string")))),
            },
            "told");

        Assert.Equal(["array", "string"], read["told"].Kinds);
        Assert.Equal(["array", "string"], read["told"].Items!.Kinds);
    }

    /// <summary>
    /// Three keys, each what is asked of any of the three - a member, an item, what it is without a kind - or something of its own,
    /// close to that and what it holds there, though what a ring that asks itself may be asked has no end. Red, at the most
    /// steps its count allows, where a link is asked what it holds nothing to answer, or where what a list of the ring, one closed
    /// before that may hold itself, or a question that goes no step down answered is asked on by a link each time.
    /// </summary>
    /// <param name="asked">What each asks of the three.</param>
    /// <param name="kinds">What each may be.</param>
    [Theory]
    [InlineData("member", "object, string")]
    [InlineData("item", "array, string")]
    [InlineData("item of one closed before", "array, string, boolean")]
    [InlineData("without a kind", "string")]
    public void KeysThatAskOneAnotherWithoutEnd_Close(string asked, string kinds)
    {
        var before = Read(new(StringComparer.Ordinal) { ["told"] = of => Reading.ListOf(of("told")).Or(Reading.Of("string")) }, "told")["told"];
        string[] names = ["one", "two", "three"];
        var keys = names.ToDictionary(name => name, Func<Func<string, Reading>, Reading> (name) => of => Reading.AnyOf([.. names.SelectMany(each => Of(of(each))), .. Own(of(name))])!, StringComparer.Ordinal);
        Dictionary<string, Reading> read = [];

        _ = Work.Counted(() => read = Read(keys, "one"), most: 10_000);

        Assert.All(names, name => Assert.Equal(kinds.Split(", "), read[name].Kinds));

        IEnumerable<Reading> Of(Reading each) => asked switch
        {
            "member" => [Reading.OrAnything(each.Member("a"))],
            "without a kind" => [each.Without("null"), each.Without("boolean")],
            _ => [Reading.OrAnything(each.Items)],
        };

        IEnumerable<Reading> Own(Reading self) => asked switch
        {
            "member" => [Schema(Object("a", Text))],
            "item" => [Reading.ListOf(self), Reading.Of("string")],
            "item of one closed before" => [before.Or(Reading.Of("boolean"))],
            _ => [Reading.Of("string")],
        };
    }

    /// <summary>
    /// A list of keys of a ring reached through many others is closed in work linear in those, where each key asks an item of each: what
    /// comes round is known of every link made of one that does as soon as it is known of that one. Red where such a link is asked on
    /// by one more link until its own list reaches it.
    /// </summary>
    [Fact]
    public void AListOfTheRingFoundThroughManyKeys_IsClosedInWorkLinearInThem()
        => LinearWork.Holds(
            size => () =>
            {
                var store = new AskedOnce<int, Reading>(Reading.Anything, Reading.Ring);

                Assert.Equal(["array", "string"], Of(1).Kinds);

                // One to three ask an item of each of the three; each below zero is the next, the last a list of the first.
                Reading Of(int key) => store.Of(key, () => key < 0
                    ? key == -size ? Reading.ListOf(Of(1)) : Of(key - 1)
                    : Reading.AnyOf([Reading.ListOf(Reading.Of("string")), .. Enumerable.Range(1, 3).Select(each => Reading.OrAnything(Of(each).Items)), Of(-1)])!);
            },
            20,
            "the keys a list of the ring is found through");

    /// <summary>
    /// What is asked of a link that comes round comes round as soon as that is known, so nothing more is asked of it by links of its
    /// own: a ring of lists of its own keys closes in 938 steps. Red, past the most its count allows, where only the link itself is
    /// known to, which takes 1,089.
    /// </summary>
    [Fact]
    public void WhatIsAskedOfALinkThatComesRound_ComesRoundToo()
    {
        var tests = Place.AffectedTests;
        Dictionary<string, Place?> read = [];

        _ = Work.Counted(
            () => read = Placed(
                new(StringComparer.Ordinal)
                {
                    ["zero"] = of => Place.Together([Place.Together([of("zero"), Place.ListOf(Place.Of([("a", tests)]))]), of("three")])?.Items,
                    ["one"] = of => Place.Together([Place.ListOf(Place.ListOf(tests)), Place.Together([of("three"), of("zero")])?.Items]),
                    ["two"] = of => Place.Of([("a", Place.ListOf(of("three"))), ("b", Place.Of([("a", of("two")), ("b", of("zero"))]))])?.Member("a"),
                    ["three"] = of => Place.Together([tests, Place.Together([Place.Together([of("two"), of("one")]), Place.Together([of("zero"), of("one")])])]),
                },
                "zero"),
            most: 1_000);

        Assert.True(read["zero"]!.Unit);
        Assert.True(read["three"]!.Items!.Items!.Unit);
        Assert.Same(tests, read["zero"]!.Member("a"));
    }

    /// <summary>
    /// Keys each a member of the one before it, down a schema nested as deep, the first given back the last, close in work linear in
    /// them. Red where what one key alone asks of a link is asked by a link of its own at every depth.
    /// </summary>
    [Fact]
    public void AMemberOfTheOneBeforeDownASchema_IsClosedInWorkLinearInItsDepth()
        => LinearWork.Holds(
            size =>
            {
                var outside = Schema(string.Concat(Enumerable.Repeat("""{"type":"object","additionalProperties":false,"properties":{"a":""", size)) + Text + string.Concat(Enumerable.Repeat("}}", size)));

                return () =>
                {
                    var store = new AskedOnce<int, Reading>(Reading.Anything, Reading.Ring);

                    Assert.Equal(["string"], Of(size).Kinds);
                    Assert.Equal(["object", "string"], Of(0).Kinds);

                    Reading Of(int key) => store.Of(key, () => key == 0 ? outside.Or(Of(size)) : Reading.OrAnything(Of(key - 1).Member("a")));
                };
            },
            10,
            "keys each a member of the one before");

    /// <summary>
    /// A place may hold itself below a member: a use given its own output read whole holds the record under its output at any step
    /// down, and a member nothing holds holds none at any. Where nothing from outside reaches the ring, it holds nothing. Red where
    /// one is taken for holding nothing because it holds itself, or for holding something because only it does.
    /// </summary>
    /// <param name="first">The key asked first.</param>
    [Theory]
    [InlineData("whole")]
    [InlineData("given")]
    public void AnObjectOfItself_HoldsTheRecordAtEveryStepDown(string first)
    {
        var read = Placed(
            new(StringComparer.Ordinal)
            {
                ["whole"] = of => Place.Of([("told", of("given")), ("other", null)]),
                ["given"] = of => Place.Together([of("whole"), Place.AffectedTests]),
                ["idle"] = of => Place.Of([("told", of("still"))]),
                ["still"] = of => Place.Together([of("idle"), Place.ListOf(of("idle"))]),
            },
            first, "idle");

        var down = read["whole"]!;

        for (var step = 0; step < 100; step++)
        {
            Assert.False(down.Unit);
            Assert.Null(down.Member("other"));
            down = down.Member("told")!;
            Assert.True(down.Items!.Unit);
        }

        Assert.Null(read["idle"]);
        Assert.Null(read["still"]);
    }

    /// <summary>
    /// Many keys through which one ring goes back - <c>a</c> any of <c>b1</c> to <c>bk</c>, <c>b1</c> what <c>a</c> is or something from
    /// outside, each other what the one before it is - are each read twice and closed in work linear in them, 10, 1,000 and
    /// 100,000 - where parts of each are taken, which make many more for each, 10 and 1,000 - in whichever order the hub names them: for a typing, a place, and a yes or no. Red where a key is read again each
    /// time one it asks for turns, what one holds is told to the hub again for each that brings it, what is not null is asked
    /// that again through every key before it, or a member of each is asked through every key before it.
    /// </summary>
    /// <param name="what">What is read: <c>typing</c>, <c>place</c> or <c>holds</c>; <c>given</c>, a typing whose hub takes each key where it is not
    /// null; <c>member</c>, <c>item</c> and <c>nested</c>, one whose hub takes a member, an item and a member of a member of each so; <c>defaults</c>, as
    /// <c>member</c>, each key what the one before it is where that is not null, or an object of its own.</param>
    /// <param name="backwards">Whether the hub names the last first.</param>
    [Theory]
    [InlineData("typing", false)]
    [InlineData("typing", true)]
    [InlineData("given", false)]
    [InlineData("given", true)]
    [InlineData("member", false)]
    [InlineData("member", true)]
    [InlineData("item", false)]
    [InlineData("item", true)]
    [InlineData("nested", false)]
    [InlineData("nested", true)]
    [InlineData("defaults", false)]
    [InlineData("defaults", true)]
    [InlineData("place", false)]
    [InlineData("place", true)]
    [InlineData("holds", false)]
    [InlineData("holds", true)]
    public void AHubManyKeysGoBackThrough_IsClosedInWorkLinearInThem(string what, bool backwards)
    {
        var said = $"a hub many keys go back through, for a {what}{(backwards ? ", the last named first" : "")}";

        if (what is "member" or "item" or "nested" or "defaults")
        {
            LinearWork.Holds(Closed, 10, said);
            LinearWork.Holds(Closed, 1_000, said);
            return;
        }

        LinearWork.HoldsAtAnySize(Closed, said);

        Action Closed(int size)
            => () =>
            {
                var terms = Enumerable.Range(1, size).Select(at => backwards ? size + 1 - at : at).ToList();
                var readings = 0;

                switch (what)
                {
                    case "typing" or "given":
                        var typings = new AskedOnce<int, Reading>(Reading.Anything, Reading.Ring);
                        Reading Typed(int key) => typings.Of(key, () =>
                        {
                            readings++;
                            return key == 0 ? Reading.AnyOf(terms.Select(term => what is "given" ? Typed(term).Without("null") : Typed(term)))! : key == 1 ? Typed(0).Without("null").Or(Reading.Of("string", "null")) : Typed(key - 1);
                        });

                        Assert.Equal(what is "given" ? ["string"] : ["string", "null"], Typed(0).Kinds);
                        Assert.Equal(["string", "null"], Typed(size).Kinds);
                        Assert.Equal(["string"], Typed(size).Without("null").Kinds);
                        break;

                    case "member" or "item" or "nested" or "defaults":
                        var members = new AskedOnce<int, Reading>(Reading.Anything, Reading.Ring);
                        Reading Given() => what switch
                        {
                            "item" => Reading.ListOf(Reading.Of("string")),
                            "nested" => Schema(Object("a", Object("b", Text))),
                            _ => Schema(Object("a", Text)),
                        };
                        Reading Part(Reading of) => Reading.OrAnything(what is "item" ? of.Items : what is "nested" ? of.Member("a")?.Member("b") : of.Member("a")).Without("null");
                        Reading Held(int key) => members.Of(key, () =>
                        {
                            readings++;
                            return key == 0 ? Reading.AnyOf(terms.Select(term => Part(Held(term))))! : key == 1 || what is "defaults" ? Held(key - 1).Without("null").Or(Given()) : Held(key - 1);
                        });

                        Assert.Equal(["string"], Held(0).Kinds);
                        Assert.Equal([what is "item" ? "array" : "object", "string"], Held(size).Kinds);
                        break;

                    case "place":
                        var places = new AskedOnce<int, Place?>(null, Place.Ring);
                        Place? Sits(int key) => places.Of(key, () =>
                        {
                            readings++;
                            return key == 0 ? Place.Together(terms.Select(Sits)) : key == 1 ? Place.Together([Sits(0), Place.AffectedTests]) : Sits(key - 1);
                        });

                        Assert.Same(Place.AffectedTests, Sits(0));
                        Assert.Same(Place.AffectedTests, Sits(size));
                        break;

                    default:
                        var holds = new AskedOnce<int, bool>(false, static () => new AnyHolds());
                        bool Holds(int key) => holds.Of(key, () =>
                        {
                            readings++;
                            return key == 0 ? Work.Each(terms).Any(Holds) : key == 1 ? Holds(0) || size > 0 : Holds(key - 1);
                        });

                        Assert.True(Holds(0));
                        Assert.True(Holds(size));
                        break;
                }

                Assert.Equal(2 * (size + 1), readings);
            };
    }

    /// <summary>
    /// What is asked of what a read in the ring found - <c>previous.x.told.a.b</c> - is asked of each value the first read may
    /// be, for each such read: linear in the values for as many reads, and linear in the reads for as many values, at two sizes
    /// of each. Red where it is asked of what it was already asked of again, which grows faster than either.
    /// </summary>
    [Fact]
    public void AMemberOfAMember_IsAskedOfEachValueTheFirstMayBe_ForEachRead()
    {
        LinearWork.Holds(values => () => Asked(values, 20), 10, "the values the first read may be, for 20 reads");
        LinearWork.Holds(values => () => Asked(values, 60), 100, "the values the first read may be, for 60 reads");
        LinearWork.Holds(reads => () => Asked(20, reads), 10, "the reads, of 20 values");
        LinearWork.Holds(reads => () => Asked(60, reads), 100, "the reads, of 60 values");

        static void Asked(int values, int reads)
        {
            var store = new AskedOnce<string, Reading>(Reading.Anything, Reading.Ring);
            var outside = Enumerable.Range(0, values).Select(_ => Schema(Object("a", Object("b", Text)))).ToList();

            Assert.Equal(["object"], Of("hub").Kinds);
            Assert.All(Enumerable.Range(0, reads), at => Assert.Equal(["string"], Of($"read{at}").Kinds));

            // Each read is asked for by the hub and goes into nothing of it, as one an empty(...) holds.
            Reading Of(string key) => store.Of(key, () =>
            {
                if (key == "hub")
                {
                    foreach (var at in Enumerable.Range(0, reads))
                    {
                        _ = Of($"read{at}");
                    }

                    return Reading.AnyOf([.. outside, Of("back")])!;
                }

                return key == "back" ? Of("hub") : Reading.OrAnything(Of("hub").Or(Of("back")).Member("a")!.Member("b"));
            });
        }
    }

    /// <summary>
    /// One made of what two rings hold open is refused, never closed with one of them half known: it takes a reading that asks, as
    /// it is answered, for a key it did not ask for before. Red where what another ring holds open is taken as it stands.
    /// </summary>
    [Fact]
    public void OneMadeOfWhatTwoRingsHoldOpen_IsRefused()
    {
        var one = Reading.Ring().Begin();
        var other = Reading.Ring().Begin();

        Assert.Equal(
            "a reading asked for a key its first reading did not, and another set of keys that ask for one another holds it open",
            Assert.Throws<InvalidOperationException>(() => one.Or(other)).Message);
    }

    /// <summary>Each of <paramref name="keys"/> typed, those of <paramref name="first"/> asked first, then every one in its order.</summary>
    private static Dictionary<string, Reading> Read(Dictionary<string, Func<Func<string, Reading>, Reading>> keys, params string[] first)
    {
        var store = new AskedOnce<string, Reading>(Reading.Anything, Reading.Ring, StringComparer.Ordinal);

        return first.Concat(keys.Keys).Distinct(StringComparer.Ordinal).ToDictionary(key => key, Of, StringComparer.Ordinal);

        Reading Of(string key) => store.Of(key, () => keys[key](Of));
    }

    /// <summary>The place of each of <paramref name="keys"/>, those of <paramref name="first"/> asked first, then every one in its order.</summary>
    private static Dictionary<string, Place?> Placed(Dictionary<string, Func<Func<string, Place?>, Place?>> keys, params string[] first)
    {
        var store = new AskedOnce<string, Place?>(null, Place.Ring, StringComparer.Ordinal);

        return first.Concat(keys.Keys).Distinct(StringComparer.Ordinal).ToDictionary(key => key, Of, StringComparer.Ordinal);

        Place? Of(string key) => store.Of(key, () => keys[key](Of));
    }

    /// <summary>A text, as a schema says it.</summary>
    private const string Text = """{"type":"string"}""";

    /// <summary>An object of one member <paramref name="name"/>, whose schema is <paramref name="held"/>.</summary>
    private static string Object(string name, string held) => $$$"""{"type":"object","additionalProperties":false,"properties":{"{{{name}}}":{{{held}}}}}""";

    /// <summary>What <paramref name="schema"/> says of its document.</summary>
    private static Reading Schema(string schema) => JsonSchemaSubset.Read(JsonNode.Parse(schema)!);
}
