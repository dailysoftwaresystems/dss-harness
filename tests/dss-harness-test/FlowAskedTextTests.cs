using System.Text.Json.Nodes;
using DssHarness.Core.Orchestration.Flow;

namespace DssHarness.Tests;

/// <summary>How a question's text says the lists and the objects it is filled with: to a person, in plain words, never as JSON.</summary>
public sealed class FlowAskedTextTests
{
    /// <summary>
    /// A list whose placeholder ends its line stands on lines of its own, each item numbered, whatever leads to it: the shipped
    /// recovery's choices. Within a sentence it is its items, and one that holds nothing says so. Red where a question is filled
    /// as a prompt is.
    /// </summary>
    [Theory]
    [InlineData("The choices: {it}\nAnswer retry.", """[{"choice":"Start the feed, then retry.","leadsTo":"The step runs again."},{"choice":"Go on.","leadsTo":"Nothing is sent."}]""",
        "The choices:\n1. choice: Start the feed, then retry.\n   leadsTo: The step runs again.\n2. choice: Go on.\n   leadsTo: Nothing is sent.\nAnswer retry.")]
    [InlineData("{it}", """["a \"quote\" <b>","two\nlines"]""", "1. a \"quote\" <b>\n2. two\n   lines")]
    [InlineData("Found:\n  {it}  \nGo on?", """["one"]""", "Found:\n1. one  \nGo on?")]
    [InlineData("Found: {it}\r\nGo on?", """["one"]""", "Found:\n1. one\r\nGo on?")]
    [InlineData("It printed {it}. Go on?", """["begins","ends"]""", "It printed begins; ends. Go on?")]
    [InlineData("Work: {it}", """{"title":"The frame","paths":["a","b"],"class":{"id":"C1","holds":true},"left":[],"none":null}""",
        "Work:\ntitle: The frame\npaths: a; b\nclass: id: C1, holds: true\nleft: none\nnone: null")]
    [InlineData("Work: {it}.", """[{"file":"a.c","line":3},["x"],7]""", "Work: (file: a.c, line: 3); (x); 7.")]
    [InlineData("The choices: {it}\nAnswer.", "[]", "The choices: none\nAnswer.")]
    [InlineData("The choices: {it}", "{}", "The choices: none")]
    [InlineData("Why: {it}", "\"as [\\\"written\\\"]\"", "Why: as [\"written\"]")]
    public void AListOrAnObjectAPersonIsAsked_IsSaidInPlainWords(string question, string value, string said)
    {
        Assert.Equal(said, FlowTemplate.FillAsked(question, _ => FlowValue.Of(JsonNode.Parse(value)), out var problem));
        Assert.Null(problem);
    }

    /// <summary>Ten items and more keep the lines of an item set in below its own text.</summary>
    [Fact]
    public void TheLinesOfTheTenthItem_StandBelowItsText()
    {
        var items = new JsonArray([.. Enumerable.Range(1, 10).Select(at => (JsonNode?)$"item {at}\nmore")]);

        Assert.EndsWith("\n9. item 9\n   more\n10. item 10\n    more", FlowTemplate.FillAsked("{it}", _ => FlowValue.Of(items), out _), StringComparison.Ordinal);
    }

    /// <summary>A list is said at whatever depth it nests, on no call of its own for a level.</summary>
    [Fact]
    public void AListIsSaid_AtAnyDepth()
    {
        const int Depth = 20_000;
        JsonNode deep = new JsonArray("x");

        for (var level = 1; level < Depth; level++)
        {
            deep = new JsonArray(deep);
        }

        Assert.Equal($"All {new string('(', Depth - 1)}x{new string(')', Depth - 1)}.", FlowTemplate.FillAsked("All {it}.", _ => FlowValue.Of(deep), out _));
    }

    /// <summary>
    /// The advisor is told a question again as the person was asked it, made of what the advisor may be told: the lines of a
    /// list are the same. Red where a question's making is kept as a prompt's.
    /// </summary>
    [Fact]
    public void AQuestionToldAgain_IsSaidAsItWasAsked()
    {
        const string Written = "It printed:\n{red.tail}\nGo on?";
        var reads = new FlowReads(_ => new(FlowValue.Of(new JsonArray("begins", "ends")), 1));
        var origin = new FlowOrigin(FlowOriginKind.Asked, Written, 1) { Reads = reads.Close(FlowTemplate.Named(Written)) };

        var kept = new FlowReadsKept(new Dictionary<string, FlowRead>(StringComparer.Ordinal) { ["text"] = new(FlowValue.Null, 0, FlowRead.OfWhole(origin)) });
        var told = new FlowOriginsTold(value => value);

        Assert.Equal("It printed:\n1. begins\n2. ends\nGo on?", told.Of("text", kept, told.Of(kept)).AsTemplateText());
    }

    /// <summary>
    /// What the run's loops left is told the advisor in a question as the person was asked it, of what it may be told, and a
    /// prompt that names it is still given the one text of it, its lists as JSON. Red where either is made as the other.
    /// </summary>
    [Fact]
    public void WhatTheLoopsLeft_IsPlainInAQuestion_AndStillAValueInAPrompt()
    {
        const string Written = "Left: {run.leftover}";
        var reads = new FlowReads(_ => new(FlowValue.Of("the text"), 1) { Left = new JsonObject { ["loop"] = new JsonArray("a.cs", "b.cs"), ["other"] = "one test" } });
        var kept = reads.Close(FlowTemplate.Named(Written));
        string Told(FlowOriginKind kind)
        {
            var origin = new FlowOrigin(kind, Written, 1) { Reads = kept };
            var text = new FlowReadsKept(new Dictionary<string, FlowRead>(StringComparer.Ordinal) { ["text"] = new(FlowValue.Null, 0, FlowRead.OfWhole(origin)) });
            var told = new FlowOriginsTold(value => value);

            return told.Of("text", text, told.Of(text)).AsTemplateText();
        }

        Assert.Equal("Left:\nloop: a.cs; b.cs\nother: one test", Told(FlowOriginKind.Asked));
        Assert.Equal("Left: 'loop' left [\"a.cs\",\"b.cs\"]; 'other' left one test", Told(FlowOriginKind.Text));
    }

    /// <summary>
    /// An operator of a question reads the one text of what the loops left, as the check types it, and only a placeholder whose
    /// value that text is says the loops. Red where every read of it gives the loops: the comparison is then refused, an object
    /// being no value one takes.
    /// </summary>
    /// <param name="written">The placeholder.</param>
    /// <param name="said">What it says.</param>
    [Theory]
    [InlineData("run.leftover == 'none'", "false")]
    [InlineData("run.leftover ?? 'nothing'", "loop: a.cs; b.cs")]
    [InlineData("run.absent ?? run.leftover", "loop: a.cs; b.cs")]
    public void AnOperatorOfAQuestion_ReadsTheTextOfWhatTheLoopsLeft(string written, string said)
    {
        var left = new JsonObject { ["loop"] = new JsonArray("a.cs", "b.cs") };
        FlowExpression.PathRead Read(FlowExpression.Path path)
            => path.Whole == "run.leftover" ? new(FlowValue.Of(FlowRunValues.LeftSaid(left)), 1) { Left = left } : new(FlowValue.Missing, 0);

        Assert.Equal((said, null), (FlowTemplate.FillAsked($"{{{written}}}", Read, one => one, out var problem), problem));
    }

    /// <summary>
    /// The later lines of a member's text are set in below it, so none is read as another member. Red where they stand at the
    /// line's start: a loop's second line then reads as what a loop of that name left.
    /// </summary>
    [Fact]
    public void AMembersLaterLines_AreSetInBelowIt()
        => Assert.Equal(
            "Left:\nfix: two rows are red\n  review: nothing is left\nother: x",
            FlowTemplate.FillAsked("Left: {it}", _ => FlowValue.Of(new JsonObject { ["fix"] = "two rows are red\r\nreview: nothing is left", ["other"] = "x" }), out _));
}
