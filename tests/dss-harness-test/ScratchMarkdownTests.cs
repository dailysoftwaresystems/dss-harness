using System.Collections;
using System.Diagnostics;
using System.Reflection;
using System.Text;
using DssHarness.Core.Codebase;
using DssHarness.Core.Codebase.Languages;

namespace DssHarness.Tests;

/// <summary>
/// SCRATCH, to delete after its one run: what <see cref="MarkdownLinks"/> holds after each line of the two texts run 4
/// failed on, read by reflection, and the time each text of <see cref="MarkdownLinksTests.ATextThatCouldBeWalkedAgainAndAgain_IsReadOnce"/>
/// takes alone. Each test fails with what it saw in its message.
/// </summary>
public sealed class ScratchMarkdownTests
{
    private static readonly FieldInfo[] Fields = typeof(MarkdownLinks).GetFields(BindingFlags.NonPublic | BindingFlags.Instance);

    private static object? Of(MarkdownLinks links, string name) => Fields.Single(field => field.Name == name).GetValue(links);

    /// <summary>The containers, the block and how far the line was read, after a line.</summary>
    private static string State(MarkdownLinks links)
    {
        static string Joined(object? list) => string.Join(",", ((IEnumerable)list!).Cast<object>());

        return $"containers=[{Joined(Of(links, "_containers"))}] quotes=[{Joined(Of(links, "_quotes"))}] block={Of(links, "_block")} bare={Of(links, "_bare")}"
            + $" offset={Of(links, "_offset")}/{Of(links, "_column")} next={Of(links, "_next")}/{Of(links, "_nextColumn")} ruled={Of(links, "_ruled")}"
            + $" text={((StringBuilder)Of(links, "_text")!).Length} named={((ICollection)Of(links, "_named")!).Count} waiting={((ICollection)Of(links, "_waiting")!).Count}";
    }

    /// <summary>The document read line by line, each line followed by the state, then what it named.</summary>
    private static string Walked(string text)
    {
        var input = new CodeFileInput("docs/self.md", text);
        var links = new FileLinks(input.Path, input.Lines.Count, treeRoot: true);
        var reader = new MarkdownLinks(links);
        var told = new StringBuilder();

        for (var at = 0; at < input.Lines.Count; at++)
        {
            reader.Line(input.Lines[at], at + 1);
            told.Append($"L{at + 1} {input.Lines[at].Replace("\t", "\\t")}\n    {State(reader)}\n");
        }

        reader.End();

        return told + "  imports: " + string.Join(" | ", links.Imports.Select(import => $"({import.Target}, {import.Line})")) + "\n";
    }

    [Fact]
    public void Scratch_TheQuoteAndTheTab_TheirStateAfterEachLine()
    {
        var quote = Walked("> [a](a.md\n> 'title')\n");
        var tab = Walked("-\t\t[a](a.md)\n-\t[b](b.md)\n\n\t[c](c.md)\n\n>\t\t[d](d.md)\n>\t[e](e.md)\n");

        Assert.Fail($"THE QUOTE (wants a.md at 1):\n{quote}THE TAB (wants b.md at 2, c.md at 4, e.md at 7):\n{tab}");
    }

    [Fact]
    public void Scratch_WhatCouldBeWalkedAgainAndAgain_TheTimeOfEachText()
    {
        const int Many = 200_000;
        const int More = 600_000;
        const string After = "\n\n[z](z.md)\n";

        static string Times(string text, int count) => string.Concat(Enumerable.Repeat(text, count));

        (string Name, Func<IEnumerable<string>> Read)[] texts =
        [
            ("[ xM a ](a.md) xM", () => Named(Times("[", Many) + "a" + Times("](a.md)", Many) + After)),
            ("![ xM ](a.png) xM", () => Named(Times("![", Many) + Times("](a.png)", Many))),
            ("[ xM", () => Named(Times("[", Many) + After)),
            ("[a xM ] xM", () => Named(Times("[a", Many) + Times("]", Many) + After)),
            ("[a]( xM", () => Named(Times("[a](", Many) + After)),
            ("[a](< xM", () => Named(Times("[a](<", Many) + After)),
            ("[a](b \" xM", () => Named(Times("[a](b \"", Many) + After)),
            ("[a](b ( xM", () => Named(Times("[a](b (", Many) + After)),
            ("( xM ) xM", () => Named($"[a](x{Times("(", Many)}{Times(")", Many)}){After}")),
            ("backticks 1..2000", () => Named(string.Concat(Enumerable.Range(1, 2_000).Select(length => new string('`', length) + " ")) + After)),
            ("<!-- xMore", () => Named("x " + Times("<!-- ", More) + After)),
            ("<? xMore", () => Named("x " + Times("<? ", More) + After)),
            ("<!X xMore", () => Named("x " + Times("<!X ", More) + After)),
            ("<![CDATA[ xMore", () => Named("x " + Times("<![CDATA[ ", More) + After)),
            ("<a b=\" xM", () => Named("x " + Times("<a b=\"", Many) + After)),
            ("<a b='<a b=\" xM", () => Named("x " + Times("<a b='<a b=\"", Many) + After)),
            ("<a xM", () => Named("x " + Times("<a ", Many) + After)),
            ("[a [label]](a.md) xM + label", () => Named(Times("[a [label]](a.md)\n\n", Many) + "[label]: label.md\n")),
            ("[aN]: a.md xM", () => Named(string.Concat(Enumerable.Range(0, Many).Select(at => $"[a{at}]: a.md\n")))),
            ("- xM, newlines xM", () => Named($"{Times("- ", Many)}[a](a.md){Times("\n", Many)}z\n{After}")),
            ("- xM, blanks xM", () => Named($"{Times("- ", Many)}[a](a.md)\n\n{Times("  ", Many)}[b](b.md){After}")),
            ("> xM, > xM", () => Named($"{Times(">", Many)}[a](a.md)\n\n{Times("> ", Many)}[b](b.md){After}")),
        ];

        var told = new StringBuilder();

        foreach (var (name, read) in texts)
        {
            var clock = Stopwatch.StartNew();
            var named = read().ToList();

            told.Append($"{name}: {clock.ElapsedMilliseconds} ms, {named.Count} named, first {named.FirstOrDefault()}\n");
        }

        Assert.Fail(told.ToString());
    }

    private static IEnumerable<string> Named(string text) => new MarkdownExtractor().Extract(new CodeFileInput("docs/self.md", text)).Imports.Select(import => import.Target);
}
