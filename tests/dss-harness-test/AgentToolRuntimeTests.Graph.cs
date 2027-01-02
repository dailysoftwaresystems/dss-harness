using System.Globalization;
using DssHarness.Core.Agents;
using DssHarness.Core.Agents.Runtime;
using DssHarness.Core.Codebase;
using DssHarness.Core.Pages;

namespace DssHarness.Tests;

/// <summary>
/// The codebase graph inside the reads an agent already makes: a search's hits under the declarations they are in - a page
/// of the answer that begins among a declaration's hits headed by its line again - a range headed by the declarations it
/// meets - each as the file stands now - and the tools saying so in a graph step.
/// </summary>
public sealed partial class AgentToolRuntimeTests
{
    /// <summary>
    /// In a step that has a graph, each hit of a search inside a declaration of a file the graph parsed is given beneath that
    /// declaration's name and lines - the innermost that holds it - and beneath its file's path, both once; a hit outside
    /// every declaration, or in a file the graph does not parse, beneath the path alone. No signature, summary or hash is
    /// given with them: they are the graph's to give. The lines are the file's as it stands after an edit
    /// the view was never synced by - its declarations read again - and a step with no graph is given the same lines beneath
    /// the path.
    /// </summary>
    [Fact]
    public async Task ASearchInAGraphStep_GivesEachHitUnderItsDeclaration_AsTheFileStandsNow()
    {
        using var tree = await CodebaseGraphToolTests.TreeAsync(("src/notes.txt", "the sum of the shapes\n"));
        var stale = await CodebaseGraphToolTests.QueriesAsync(tree);
        var tool = CodebaseGraphToolTests.Tool(tree, stale);
        var graphed = Narrowing(tree, tool, []);
        var plain = OverTree(tree, graph: null);
        var geometry = Path.Combine(tree.Tree, "src", "Geometry.cs");
        var was = Declared(stale, "Demo.Geometry.Total");

        // An edit no sync followed: every line moved one down, and the body of Total changed.
        File.WriteAllText(geometry, "// formatted\n" + File.ReadAllText(geometry).Replace("var sum = 0.0;", "var sum = 0.5;", StringComparison.Ordinal));
        var text = File.ReadAllLines(geometry);
        string Hit(int line) => $" {line.ToString(CultureInfo.InvariantCulture)}: {text[line - 1]}";
        string Around(int line) => $" {line.ToString(CultureInfo.InvariantCulture)}- {text[line - 1]}";

        const string Sought = @"\bsum\b|namespace Demo;|return Total";
        var found = await Call(graphed, AgentTools.SearchFiles, ("pattern", Sought), ("path", "src"));
        var total = Declared(tool.Queries, "Demo.Geometry.Total");
        var twice = Declared(tool.Queries, "Demo.Geometry.Twice");

        // The declaration is named as the file stands now: by its new lines.
        Assert.NotSame(stale, tool.Queries);
        Assert.Equal((6, 15, CodeGraphIds.Digest(text, 6, 15)[..8]), (total.Start, total.End, total.Hash));
        Assert.NotEqual(was.Hash, total.Hash);
        Assert.True(found.Ok, found.Text);
        Assert.Equal(
            string.Join('\n', [
                "src/Geometry.cs", Hit(2),
                " Geometry.Total 6-15", " " + Hit(8), " " + Hit(11), " " + Hit(14),
                $" Geometry.Twice {twice.Start}-{twice.End}", " " + Hit(19),
                "src/Shapes.cs", " 1: namespace Demo;",
                "src/notes.txt", " 1: the sum of the shapes"]),
            found.Text);

        // With context, each hit's lines around it are its declaration's.
        var context = await Call(graphed, AgentTools.SearchFiles, ("pattern", "var sum|return sum|return Total"), ("glob", "src/Geometry.cs"), ("context", 1));

        Assert.Equal(
            string.Join('\n', [
                "src/Geometry.cs",
                " Geometry.Total 6-15", " " + Around(7), " " + Hit(8), " " + Around(9), " " + Around(13), " " + Hit(14), " " + Around(15),
                $" Geometry.Twice {twice.Start}-{twice.End}", " " + Around(18), " " + Hit(19), " " + Around(20)]),
            context.Text);

        // A step with no graph is given the same lines, beneath the path alone.
        Assert.Equal(
            string.Join('\n', ["src/Geometry.cs", Hit(2), Hit(8), Hit(11), Hit(14), Hit(19), "src/Shapes.cs", " 1: namespace Demo;", "src/notes.txt", " 1: the sum of the shapes"]),
            (await Call(plain, AgentTools.SearchFiles, ("pattern", Sought), ("path", "src"))).Text);
        Assert.Equal(
            string.Join('\n', ["src/Geometry.cs", Around(7), Hit(8), Around(9), Around(13), Hit(14), Around(15), Around(18), Hit(19), Around(20)]),
            (await Call(plain, AgentTools.SearchFiles, ("pattern", "var sum|return sum|return Total"), ("glob", "src/Geometry.cs"), ("context", 1))).Text);
    }

    /// <summary>
    /// A hit inside a lambda or a function a member holds is given beneath that member, whose name says what it is, once whatever
    /// stands between its hits; a line that holds several members is their type's; and a range says of such a
    /// member's part the member alone.
    /// </summary>
    [Fact]
    public async Task AHitInsideAFunctionOfAMember_IsGivenBeneathTheMember()
    {
        const string Inner = "namespace Demo;\n\npublic static class Inner\n{\n    public static int Run()\n    {\n        System.Func<int, int> seek =\n            one => one + 1;\n"
            + "        int Deep(int seek2)\n        {\n            return seek2;\n        }\n        return seek(Deep(1));\n    }\n    public static int Seek() => 1; public static int Seek3() => 2;\n}\n";
        using var tree = await CodebaseGraphToolTests.TreeAsync(("src/Inner.cs", Inner));
        var graphed = Narrowing(tree, CodebaseGraphToolTests.Tool(tree, await CodebaseGraphToolTests.QueriesAsync(tree)), []);

        Assert.Equal(
            "src/Inner.cs\n Inner.Run 5-14\n  7:         System.Func<int, int> seek =\n  8:             one => one + 1;\n  9:         int Deep(int seek2)\n  11:             return seek2;\n  13:         return seek(Deep(1));",
            (await Call(graphed, AgentTools.SearchFiles, ("pattern", "seek|one =>"), ("glob", "src/Inner.cs"))).Text);
        Assert.StartsWith("src/Inner.cs\n Inner 3-16\n  15: ", (await Call(graphed, AgentTools.SearchFiles, ("pattern", "Seek"), ("glob", "src/Inner.cs"))).Text, StringComparison.Ordinal);
        Assert.StartsWith("[part of Inner 3-16, Inner.Run 5-14]\n11\t", (await Call(graphed, AgentTools.ViewFile, ("path", "src/Inner.cs"), ("start_line", 11), ("end_line", 11))).Text, StringComparison.Ordinal);
    }

    /// <summary>
    /// A search whose hits fall in several files whose declarations moved since the view was read - edits no sync followed -
    /// has the graph check those files again in one check, never one a file, each of which would cost a whole view, and
    /// still gives every hit under its declaration as the files stand now, file by file in the listing's order, a file that
    /// did not move among them. Red with each moved file checked again at its first hit.
    /// </summary>
    [Fact]
    public async Task ASearchMeetingSeveralMovedFiles_ChecksThemAgainInOneCheck_AndGivesEachHitAsTheFilesStandNow()
    {
        using var tree = await CodebaseGraphToolTests.TreeAsync();
        var checks = new List<IReadOnlyList<string>>();
        var tool = CodebaseGraphToolTests.Tool(tree, await CodebaseGraphToolTests.QueriesAsync(tree), checks: checks);
        var graphed = Narrowing(tree, tool, []);

        foreach (var file in new[] { "Geometry.cs", "Shapes.cs" })
        {
            var full = Path.Combine(tree.Tree, "src", file);
            File.WriteAllText(full, "// formatted\n" + File.ReadAllText(full));
        }

        var found = await Call(graphed, AgentTools.SearchFiles, ("pattern", "return"), ("path", "src"));

        string Hit(string file, int line) => $"  {line.ToString(CultureInfo.InvariantCulture)}: {File.ReadAllLines(Path.Combine(tree.Tree, "src", file))[line - 1]}";
        string Head(string qualified) => " " + Named(tool.Queries, Declared(tool.Queries, qualified));

        Assert.Equal([["src/Geometry.cs", "src/Shapes.cs"]], checks);
        Assert.True(found.Ok, found.Text);
        Assert.Equal(
            string.Join('\n', [
                "src/Geometry.cs",
                Head("Demo.Geometry.Total"), Hit("Geometry.cs", 14),
                Head("Demo.Geometry.Twice"), Hit("Geometry.cs", 19),
                "src/Shapes.cs",
                Head("Demo.Circle.Area"), Hit("Shapes.cs", 15),
                Head("Demo.Circle.Diameter"), Hit("Shapes.cs", 20),
                "src/Shapes.g.cs",
                Head("Demo.Generated.Square.Area"), Hit("Shapes.g.cs", 8)]),
            found.Text);

        // The heads are the lines the files hold now: each declaration one line down.
        Assert.Equal((18, 21), (Declared(tool.Queries, "Demo.Circle.Diameter").Start, Declared(tool.Queries, "Demo.Circle.Diameter").End));
    }

    /// <summary>
    /// In a step that has a graph, a range of a file the graph parsed says first which declarations it is a part of - each that
    /// begins before it or goes on after it, by its name and its lines - before the lines a step with no graph is given; one
    /// that is whole within the range is there to read, and is not said. A range that is a part of none, and a range of a file
    /// the graph does not parse, is given as it is.
    /// </summary>
    [Fact]
    public async Task ARangeViewInAGraphStep_SaysTheDeclarationsItIsAPartOf()
    {
        using var tree = await CodebaseGraphToolTests.TreeAsync();
        var queries = await CodebaseGraphToolTests.QueriesAsync(tree);
        var graphed = Narrowing(tree, CodebaseGraphToolTests.Tool(tree, queries), []);
        var plain = OverTree(tree, graph: null);

        async Task<(string Graphed, string Plain)> RangeAsync(string path, int start, int end)
        {
            var asked = new (string, object?)[] { ("path", path), ("start_line", start), ("end_line", end) };
            return ((await Call(graphed, AgentTools.ViewFile, asked)).Text, (await Call(plain, AgentTools.ViewFile, asked)).Text);
        }

        var (headed, lines) = await RangeAsync("src/Geometry.cs", 15, 19);

        var (type, twice) = (Declared(queries, "Demo.Geometry"), Declared(queries, "Demo.Geometry.Twice"));

        // Twice begins and ends within the range, and its type goes on around it.
        Assert.Equal((16, 19), (twice.Start, twice.End));
        Assert.Equal($"[part of Geometry {type.Start}-{type.End}]\n{lines}", headed);

        // One that goes on after the range, and one that begins before it.
        foreach (var (start, end) in new[] { (15, 18), (17, 19), (17, 18) })
        {
            var (part, given) = await RangeAsync("src/Geometry.cs", start, end);
            Assert.Equal($"[part of Geometry {type.Start}-{type.End}, Geometry.Twice 16-19]\n{given}", part);
        }

        Assert.StartsWith("15\t\n16\t    public static double Twice(IShape shape)\n", lines, StringComparison.Ordinal);

        // The namespace a file declares is no declaration a range is said to be a part of, and a text file the graph reads none of.
        var (outside, outsidePlain) = await RangeAsync("src/Geometry.cs", 1, 2);
        var (zoo, zooPlain) = await RangeAsync("docs/zoo.txt", 1, 1);

        Assert.Equal(outsidePlain, outside);
        Assert.Equal(zooPlain, zoo);
    }

    /// <summary>
    /// A read is matched to the graph's view by the tree that view is of, never by the tree the run works in: a run working
    /// in another tree - a copy of the view's, as a reader's own tree is of the main checkout - is given no declarations for
    /// its own copy of a file the view holds, whose lines the view says nothing of, and is given them for the view's tree's
    /// file it reads beside it. Red with a read matched to the tree the run works in.
    /// </summary>
    [Fact]
    public async Task ARead_IsMatchedToTheGraphsView_ByTheTreeTheViewIsOf_NeverTheTreeTheRunWorksIn()
    {
        using var tree = await CodebaseGraphToolTests.TreeAsync();
        using var other = new TempDirectory();
        var queries = await CodebaseGraphToolTests.QueriesAsync(tree);
        var tool = CodebaseGraphToolTests.Tool(tree, queries);
        var geometry = Path.Combine(tree.Tree, "src", "Geometry.cs");
        other.WriteFile(Path.Combine("src", "Geometry.cs"), File.ReadAllText(geometry));
        var graphed = OverTree(tree, new AgentGraphSupport(tool, _ => { }, Operations: CodebaseGraphTool.Operations(write: true, narrow: true), Narrow: true), workingIn: other.Path);

        var own = await Call(graphed, AgentTools.ViewFile, ("path", "src/Geometry.cs"), ("start_line", 15), ("end_line", 19));
        var beside = await Call(graphed, AgentTools.ViewFile, ("path", geometry), ("start_line", 15), ("end_line", 19));

        Assert.Equal(("src/Geometry.cs", (string?)null), (tool.PathOf(geometry), tool.PathOf(other.Combine("src", "Geometry.cs"))));
        Assert.True(own.Ok, own.Text);
        Assert.StartsWith("15\t\n16\t    public static double Twice(IShape shape)\n", own.Text, StringComparison.Ordinal);
        Assert.Equal($"{AgentToolRuntime.PartOf([Named(queries, Declared(queries, "Demo.Geometry"))])}\n{own.Text}", beside.Text);
    }

    /// <summary>
    /// What a range says of the declarations it is a part of is charged to the page with its lines: a range longer than a page
    /// gives its lines as far as the two fit, and says where to ask again - naming exactly the declarations the lines given
    /// are a part of, whatever the range asked - so no answer passes a page.
    /// </summary>
    [Fact]
    public async Task ARangeThatSaysItsDeclarations_IsHeldWithinAPage_TheRestAskedForAgain()
    {
        using var tree = await CodebaseGraphToolTests.TreeAsync(("src/Many.cs", ManyMembers(800)));
        var queries = await CodebaseGraphToolTests.QueriesAsync(tree);
        var graphed = Narrowing(tree, CodebaseGraphToolTests.Tool(tree, queries), []);
        var plain = OverTree(tree, graph: null);

        var headed = (await Call(graphed, AgentTools.ViewFile, ("path", "src/Many.cs"), ("start_line", 1))).Text;
        var rest = headed.Split('\n')[^1];
        var match = System.Text.RegularExpressions.Regex.Match(rest, @"^\[lines 1-(?<last>\d+) of 805; ask again with start_line (?<next>\d+)\]$");

        Assert.True(match.Success, rest);

        var last = int.Parse(match.Groups["last"].Value, CultureInfo.InvariantCulture);
        var given = (await Call(plain, AgentTools.ViewFile, ("path", "src/Many.cs"), ("start_line", 1), ("end_line", last))).Text;

        Assert.Equal(last + 1, int.Parse(match.Groups["next"].Value, CultureInfo.InvariantCulture));
        Assert.InRange(last, 2, 804);
        Assert.InRange(headed.Length, 1, PageRoom.ModelAnswer);
        Assert.Equal(string.Join('\n', [AgentToolRuntime.PartOf([Named(queries, Declared(queries, "Demo.Many"))]), given, rest]), headed);
    }

    /// <summary>
    /// A range whose first line, with the declarations it is a part of said before it, passes a page is never sent over it: the
    /// two are the call's answer, kept whole and given a page at a time by read_result, each page within a page's room, and
    /// the pages together hold the line whole. Red with the first line given whatever is said before it.
    /// </summary>
    [Fact]
    public async Task ARangeWhoseFirstLineAndDeclarationsPassAPage_IsPagedByReadResult_NeverSentOverTheRoom()
    {
        const string Start = "    // ";
        var wide = Start + new string('w', KeptResults.Room - "5\t".Length - 1 - Start.Length);
        using var tree = await CodebaseGraphToolTests.TreeAsync(("src/Wide.cs", $"namespace Demo;\n\npublic static class Wide\n{{\n{wide}\n    public static int One() => 1;\n}}\n"));
        var queries = await CodebaseGraphToolTests.QueriesAsync(tree);
        var graphed = Narrowing(tree, CodebaseGraphToolTests.Tool(tree, queries), []);
        var plain = OverTree(tree, graph: null);

        // The line alone is a page, given whole.
        Assert.Equal($"5\t{wide}", (await Call(plain, AgentTools.ViewFile, ("path", "src/Wide.cs"), ("start_line", 5), ("end_line", 5))).Text);

        var found = await Call(graphed, AgentTools.ViewFile, "wide", ("path", "src/Wide.cs"), ("start_line", 5), ("end_line", 5));
        var said = $"[part of Wide 3-7]\n5\t{wide}";

        Assert.True(found.Ok, found.Text);
        Assert.Equal(AgentCallRecords.ResultFile(_step, "wide"), found.File);
        Assert.Equal(said, File.ReadAllText(found.File!));
        Assert.InRange(found.Text.Length, 1, PageRoom.ModelAnswer);
        Assert.StartsWith("page 1 of 2 · 2 results · ask read_result with id: 'wide', page: 2 for the next", found.Text, StringComparison.Ordinal);

        var second = (await Call(graphed, AgentTools.ReadResult, "wide_2", ("id", "wide"), ("page", 2))).Text;

        Assert.InRange(second.Length, 1, PageRoom.ModelAnswer);
        Assert.Equal(wide.Count(letter => letter == 'w'), (found.Text + second).Split('\n').Where(line => !line.StartsWith("page ", StringComparison.Ordinal)).Sum(line => line.Count(letter => letter == 'w')));
    }

    /// <summary>
    /// A search whose grouped answer passes a page is kept whole and given a page at a time by read_result, as every search
    /// is: each page begins with 'page k of n', each holds whole lines, every page after the first begins with the file's path
    /// again, said as going on, and one that begins at a hit beneath a declaration with the declaration's line again after
    /// it - and the pages together hold every declaration's line and every hit beneath it once and in order, nothing
    /// dropped.
    /// </summary>
    [Fact]
    public async Task AGroupedSearchLongerThanAPage_IsGivenWholeByPage_EveryHeaderAndHitOnce()
    {
        using var tree = await CodebaseGraphToolTests.TreeAsync(("src/Many.cs", ManyMembers(1600, varied: true)));
        var queries = await CodebaseGraphToolTests.QueriesAsync(tree);
        var graphed = Narrowing(tree, CodebaseGraphToolTests.Tool(tree, queries), []);
        var text = File.ReadAllLines(Path.Combine(tree.Tree, "src", "Many.cs"));
        var members = queries.OutlineFile("src/Many.cs")!.Where(card => card.Kind == CodeNodeKinds.Member).ToList();
        List<string> expected = ["src/Many.cs", .. members.SelectMany(card => new[] { " " + Named(queries, card), $"  {card.Start.ToString(CultureInfo.InvariantCulture)}: {text[card.Start - 1]}" })];

        var found = await Call(graphed, AgentTools.SearchFiles, "grouped", ("pattern", "=> "), ("glob", "src/Many.cs"));

        Assert.Equal(1600, members.Count);
        Assert.Equal(AgentCallRecords.ResultFile(_step, "grouped"), found.File);
        Assert.Equal(string.Join('\n', expected), File.ReadAllText(found.File!));

        var header = found.Text.Split('\n')[0];
        var pages = int.Parse(header.Split(' ')[3], CultureInfo.InvariantCulture);
        var given = found.Text.Split('\n').Skip(1).ToList();
        var inside = new List<bool>();

        Assert.Equal($"page 1 of {pages.ToString(CultureInfo.InvariantCulture)} · {expected.Count.ToString(CultureInfo.InvariantCulture)} results · ask read_result with id: 'grouped', page: 2 for the next · the whole is '{found.File}'", header);
        Assert.InRange(pages, 2, int.MaxValue);

        for (var page = 2; page <= pages; page++)
        {
            var next = (await Call(graphed, AgentTools.ReadResult, $"read_{page.ToString(CultureInfo.InvariantCulture)}", ("id", "grouped"), ("page", page))).Text.Split('\n');
            var lines = next.Skip(1).ToList();

            Assert.Equal("src/Many.cs … goes on", lines[0]);
            lines.RemoveAt(0);

            // Each declaration holds one hit: a page that begins at a hit begins inside the group the page before ended with
            // the line of, and gives that line again first.
            inside.Add(expected[given.Count].StartsWith("  ", StringComparison.Ordinal));

            if (inside[^1])
            {
                Assert.Equal($"{expected[given.Count - 1]} … goes on", lines[0]);
                lines.RemoveAt(0);
            }

            Assert.StartsWith($"page {page.ToString(CultureInfo.InvariantCulture)} of {pages.ToString(CultureInfo.InvariantCulture)} · ", next[0], StringComparison.Ordinal);
            Assert.InRange(next.Sum(line => line.Length + 1) - 1, 1, PageRoom.ModelAnswer);
            given.AddRange(lines);
        }

        Assert.Equal(expected, given);

        // Pages begin both ways: at a hit beneath a declaration, and at a declaration's line.
        Assert.Contains(true, inside);
        Assert.Contains(false, inside);
    }

    /// <summary>
    /// A search whose hits beneath one declaration pass a page gives each page after the first the file's path and the
    /// declaration's line again, exactly, said as going on before the hits it goes on with - counted as no result, each page
    /// within a page of an answer - and every hit once and in order across the pages; the same search in a step with no graph
    /// gives its hits page by page beneath the path alone.
    /// </summary>
    [Fact]
    public async Task AGroupedSearchWhoseHitsPassAPage_GivesTheirDeclarationsLineAgainOnEveryLaterPage()
    {
        using var tree = await CodebaseGraphToolTests.TreeAsync(("src/Long.cs", LongMember(1500)));
        var queries = await CodebaseGraphToolTests.QueriesAsync(tree);
        var graphed = Narrowing(tree, CodebaseGraphToolTests.Tool(tree, queries), []);
        var plain = OverTree(tree, graph: null);
        var text = File.ReadAllLines(Path.Combine(tree.Tree, "src", "Long.cs"));
        var sum = Declared(queries, "Demo.Long.Sum");
        var hits = Enumerable.Range(0, text.Length).Where(at => text[at].Contains("// tally", StringComparison.Ordinal)).Select(at => $" {(at + 1).ToString(CultureInfo.InvariantCulture)}: {text[at]}").ToList();

        async Task<List<string[]>> PagesAsync(AgentToolRuntime runtime, string id)
        {
            var first = await Call(runtime, AgentTools.SearchFiles, id, ("pattern", "tally"), ("glob", "src/Long.cs"));
            var pages = new List<string[]> { first.Text.Split('\n') };
            var count = int.Parse(pages[0][0].Split(' ')[3], CultureInfo.InvariantCulture);

            Assert.Equal(AgentCallRecords.ResultFile(_step, id), first.File);

            for (var page = 2; page <= count; page++)
            {
                pages.Add((await Call(runtime, AgentTools.ReadResult, $"{id}_{page.ToString(CultureInfo.InvariantCulture)}", ("id", id), ("page", page))).Text.Split('\n'));
            }

            return pages;
        }

        var grouped = await PagesAsync(graphed, "long");
        var named = " " + Named(queries, sum);

        Assert.Equal(1500, hits.Count);
        Assert.InRange(grouped.Count, 3, int.MaxValue);
        Assert.StartsWith($"page 1 of {grouped.Count.ToString(CultureInfo.InvariantCulture)} · 1502 results · ", grouped[0][0], StringComparison.Ordinal);
        Assert.Equal(["src/Long.cs", named], grouped[0][1..3]);
        Assert.All(grouped.Skip(1), page => Assert.Equal(["src/Long.cs … goes on", $"{named} … goes on"], page[1..3]));
        Assert.All(grouped, page => Assert.InRange(page.Sum(line => line.Length + 1) - 1, 1, PageRoom.ModelAnswer));
        Assert.Equal(hits.Select(hit => " " + hit), grouped.SelectMany(page => page.Skip(3)));
        Assert.True(File.Exists(TextBlocks.FileOf(AgentCallRecords.ResultFile(_step, "long"))));

        var ungrouped = await PagesAsync(plain, "long_plain");

        Assert.StartsWith($"page 1 of {ungrouped.Count.ToString(CultureInfo.InvariantCulture)} · 1501 results · ", ungrouped[0][0], StringComparison.Ordinal);
        Assert.Equal(hits, ungrouped.SelectMany(page => page.Skip(2)));
        Assert.Equal(["src/Long.cs", .. Enumerable.Repeat("src/Long.cs … goes on", ungrouped.Count - 1)], ungrouped.Select(page => page[1]));
    }

    /// <summary>
    /// A file viewed is laid as its lines alone, whatever blocks are kept beside it: a view's page that begins among lines
    /// a blocks file names as a block's gives no head again - the rule is a call's result's, never a file's.
    /// </summary>
    [Fact]
    public async Task AViewOfAFile_GivesNoHeadAgain_WhateverBlocksAreKeptBesideIt()
    {
        var lines = Enumerable.Range(1, 1000).Select(at => $"  indented line {at.ToString("D4", CultureInfo.InvariantCulture)} " + new string('i', 30)).ToList();
        Write("notes/indented.txt", string.Empty);
        TextPagesTests.WriteBlocked(Path.Combine(_worktree, "notes", "indented.txt"), [("the head", 'h'), .. lines.Select(line => (line, 'b'))]);

        var runtime = Open();
        var first = (await Call(runtime, AgentTools.ViewFile, ("path", "notes/indented.txt"))).Text.Split('\n');
        var second = (await Call(runtime, AgentTools.ViewFile, ("path", "notes/indented.txt"), ("page", 2))).Text.Split('\n');
        var shown = first.Length - 1;

        Assert.Equal("page 2 of 2 · the last", second[0]);
        Assert.Equal($"{(shown + 1).ToString(CultureInfo.InvariantCulture)}\t{lines[shown - 1]}", second[1]);
        Assert.Equal(1001, shown + second.Length - 1);
    }

    /// <summary>
    /// A step that has a graph is told, in view_file's and search_files' own descriptions, how the graph is in their
    /// answers - a range said to be a part of its declarations, a search's hits under theirs, and where its reads are narrowed a whole
    /// read answered with the file's outline - and a step with no graph, or whose graph was never built, is told nothing of it.
    /// </summary>
    [Fact]
    public async Task TheReadsOfAGraphStep_SayHowTheGraphIsInTheirAnswers()
    {
        using var tree = await CodebaseGraphToolTests.TreeAsync();
        var tool = CodebaseGraphToolTests.Tool(tree, await CodebaseGraphToolTests.QueriesAsync(tree));
        var table = AgentTools.Registry.Where(definition => !definition.OfTheRun).ToDictionary(definition => definition.Name, definition => definition.Description, StringComparer.Ordinal);

        string Said(AgentToolRuntime runtime, string name) => runtime.Tools.Single(definition => definition.Name == name).Description;

        var narrowed = Narrowing(tree, tool, []);
        var unnarrowed = OverTree(tree, new AgentGraphSupport(tool));
        var unbuilt = OverTree(tree, new AgentGraphSupport(null));
        var plain = OverTree(tree, graph: null);

        Assert.Equal(
            $"{table[AgentTools.ViewFile]} {AgentTools.ViewFileInAGraphStep} {AgentTools.ViewFileNarrowed}",
            Said(narrowed, AgentTools.ViewFile));
        Assert.Equal($"{table[AgentTools.ViewFile]} {AgentTools.ViewFileInAGraphStep}", Said(unnarrowed, AgentTools.ViewFile));
        Assert.Equal($"{table[AgentTools.SearchFiles]} {AgentTools.SearchFilesInAGraphStep}", Said(narrowed, AgentTools.SearchFiles));
        Assert.Equal($"{table[AgentTools.SearchFiles]} {AgentTools.SearchFilesInAGraphStep}", Said(unnarrowed, AgentTools.SearchFiles));

        foreach (var runtime in new[] { unbuilt, plain })
        {
            Assert.All(runtime.Tools.Where(definition => table.ContainsKey(definition.Name)), definition => Assert.Equal(table[definition.Name], definition.Description));
        }

        Assert.All(
            narrowed.Tools.Where(definition => definition.Name is not (AgentTools.ViewFile or AgentTools.SearchFiles) && table.ContainsKey(definition.Name)),
            definition => Assert.Equal(table[definition.Name], definition.Description));
    }

    /// <summary>
    /// The architecture says where the graph is in the reads by the owners that put it there - the tool's declarations of a
    /// file, the search and the range that use them, the outline a narrowed read is answered with and the line that records
    /// it - so a rename of any of them breaks this.
    /// </summary>
    [Fact]
    public void TheArchitecture_SaysWhereTheGraphIsInTheReads()
    {
        var architecture = Prose.Document("docs", "architecture.md");

        Assert.Contains(
            $"The tool owns what those reads are told of a file, `{nameof(CodebaseGraphTool)}.{nameof(CodebaseGraphTool.DeclarationsAsync)}`: the file's declarations (`{nameof(GraphFileDeclarations)}`) where the view holds it as parsed and the step's reads reach it",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            $"the innermost a type, a member or a section that holds the hit's line (`{nameof(GraphFileDeclarations)}.{nameof(GraphFileDeclarations.Holding)}`, by `{nameof(CodebaseGraphQueries)}.{nameof(CodebaseGraphQueries.AtLine)}`; a namespace or a project heads no hit)",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            $"A range of `view_file` (`{nameof(AgentToolRuntime)}.RangeAsync`) says first (`{nameof(AgentToolRuntime)}.{nameof(AgentToolRuntime.PartOf)}`) which declarations the lines it gives are a part of (`{nameof(GraphFileDeclarations)}.{nameof(GraphFileDeclarations.Meeting)}`)",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            $"declarations at its first hit, as its lines confirm them alone (`{nameof(CodebaseGraphTool)}.{nameof(CodebaseGraphTool.ConfirmedDeclarationsAsync)}`) - hits come file by file, each file's in order - and where a file's moved, writes nothing more and only finds the rest: every moved file of the call is checked again in one check (`{nameof(CodebaseGraphTool)}.{nameof(CodebaseGraphTool.ReadAgainAsync)}`)",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains($"`{nameof(AgentTools)}.{nameof(AgentTools.InAGraphStep)}` says so in the two tools' own descriptions where the step's graph was built.", architecture, StringComparison.Ordinal);
        Assert.Contains(
            $"over `{nameof(CodebaseGraphTool)}.{nameof(CodebaseGraphTool.NarrowLines)}` lines with the file's outline in its place (`{nameof(CodebaseGraphTool)}.{nameof(CodebaseGraphTool.WholeReadAsync)}`)",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            $"each whole read the narrowing answered with the file's outline (`{nameof(GraphEscapeLine)}`, `{nameof(GraphOutlinedLine)}`: the file, its lines, what reading it whole would have cost and what the outline cost) - a line an earlier build wrote of a read the narrowing refused (`{nameof(GraphDeniedLine)}`) still read, and counted in no figure",
            architecture,
            StringComparison.Ordinal);
        Assert.Contains("the outlined reads (`outlinedReads`: how many, `tokens` what reading them whole would have cost, `outlineTokens` what the outlines given in their place cost)", architecture, StringComparison.Ordinal);
    }

    /// <summary>The node the view holds by <paramref name="qualified"/>, its one declaration.</summary>
    private static GraphCard Declared(CodebaseGraphQueries view, string qualified) => Assert.IsType<GraphResolve.Found>(view.Resolve(qualified)).Card;

    /// <summary>A C# class whose one member, Sum, holds <paramref name="count"/> lines that each say 'tally': a declaration of many hits.</summary>
    private static string LongMember(int count)
        => "namespace Demo;\n\npublic static class Long\n{\n    public static int Sum()\n    {\n        var total = 0;\n"
            + string.Concat(Enumerable.Range(1, count).Select(at => $"        total += 1; // tally {at.ToString("D4", CultureInfo.InvariantCulture)}\n"))
            + "        return total;\n    }\n}\n";

    /// <summary>What an answer names <paramref name="card"/>'s declaration by beside its file: its name after its type's, and its lines.</summary>
    private static string Named(CodebaseGraphQueries view, GraphCard card)
        => $"{view.NameInType(card)} {card.Start.ToString(CultureInfo.InvariantCulture)}{(card.End > card.Start ? $"-{card.End.ToString(CultureInfo.InvariantCulture)}" : string.Empty)}";

    /// <summary>
    /// Every read of a graph's view a tool call makes waits on that call's stop - the hard stop, with the turn's cut where the
    /// turn has one - never the stop of the call the view was made under, which has ended by then: the call names it for
    /// every read it makes (<see cref="CodebaseGraphRead.AskedBy"/>), and a take-out's move a read of it makes waits on it.
    /// Red where a call names no stop of its own, and a read of a view a call before it made waits on that call's.
    /// </summary>
    [Fact]
    public async Task EveryReadOfAGraphsViewAToolCallMakes_WaitsOnThatCallsStop()
    {
        using var tree = await CodebaseGraphToolTests.TreeAsync();
        var named = new List<CancellationToken?>();
        var tool = CodebaseGraphToolTests.Tool(
            tree,
            await CodebaseGraphToolTests.QueriesAsync(tree),
            mayRead: _ =>
            {
                lock (named)
                {
                    named.Add(CodebaseGraphRead.Asking);
                }

                return true;
            },
            sync: false);
        var runtime = OverTree(tree, new AgentGraphSupport(tool));

        var found = await Call(runtime, AgentGraphSupport.ToolName, ("op", "find"), ("query", "Total"));

        Assert.True(found.Ok, found.Text);
        Assert.NotEmpty(named);
        Assert.All(named, stop => Assert.Equal(Token, stop));

        // Outside every call no stop is named: a read there waits on the stop its view was made under.
        Assert.Null(CodebaseGraphRead.Asking);
    }

    /// <summary>
    /// A C# class of <paramref name="count"/> one-line members, each its own line: a file of many declarations,
    /// <paramref name="count"/> and five lines - their names, where <paramref name="varied"/>, of lengths that vary, so the
    /// pages of a search of them end after either line of a member's.
    /// </summary>
    private static string ManyMembers(int count, bool varied = false)
        => "namespace Demo;\n\npublic static class Many\n{\n"
            + string.Concat(Enumerable.Range(0, count).Select(at => $"    public static int M{at.ToString("D3", CultureInfo.InvariantCulture)}{(varied ? new string('v', at % 13) : string.Empty)}() => {at.ToString(CultureInfo.InvariantCulture)};\n"))
            + "}\n";
}
