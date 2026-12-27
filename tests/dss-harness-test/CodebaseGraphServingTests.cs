using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using DssHarness.Core.Agents.Policy;
using DssHarness.Core.Agents.Runtime;
using DssHarness.Core.Build;
using DssHarness.Core.Codebase;
using DssHarness.Core.Codebase.Languages;

namespace DssHarness.Tests;

/// <summary>
/// The mechanism of the saving, in the suite, with no model: over nine
/// fixture repositories kept with the tests - one C#, one C, one Dart, and one each of HTML, CSS and TypeScript, of Vue, of
/// Angular, of Razor and Blazor, of JSON, YAML and XML read by C#, of Python - a list of tasks each names the declarations its reference
/// answer needs, and a list of site tasks each the data a reference answer decides by and every place that decides it; for each
/// task the step's context pack is made from the task's text and the <c>graph</c> tool is driven the way the pack and the tool's
/// description lead an agent - the cards, the bodies needed - and for each site task the tool's <c>sites</c> is read page by
/// page to its last; the bytes served, pack included, are compared with the bytes of the whole files that hold those
/// declarations and places, and every place is checked to be in the answer as the task says it decides - the card of the node
/// at its line saying so, or the line of a literal or a text hit. The test pins, for each task and site task, the ratio and
/// that the recall is whole, so a change that makes answers larger, packs less of what a task needs, loses a declaration from
/// them, or drops a place from a sites answer - a use, a literal's place, a key's join, a selector's reach, an override - goes
/// red, saying every share as it is now and what each that moved was served (<see cref="AssertPinned"/>).
/// </summary>
public sealed partial class CodebaseGraphServingTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>One task of a fixture repository: its text, and the declarations its reference answer needs.</summary>
    private sealed record FixtureTask(string Task, string[] Needs);

    /// <summary>
    /// One site task of a fixture repository: the data a reference answer decides by, and every place that decides it, each the
    /// file and the line the decision stands on - a declaration, a call, a read, a literal, a key, a line of markup - with how it
    /// decides.
    /// </summary>
    private sealed record FixtureSite(string Data, FixturePlace[] Sites);

    /// <summary>
    /// One place a site task names: <c>path:line</c>, and how the answer is to say it decides there (<see cref="GraphSiteHows"/>) -
    /// a way of a node, said by the card of the node at the line; a literal, said by its line; a line of text, said as a hit.
    /// </summary>
    private sealed record FixturePlace(string Place, string How);

    /// <summary>
    /// For every task of the fixture repository of C#: the pack made from the task's text holds every declaration the
    /// task needs, the bodies of those declarations cost under half the bytes of the whole files that hold them, the pack
    /// stays within its cap, and the bytes the pack and the bodies serve together are a pinned share of the whole files'.
    /// </summary>
    [Fact]
    public async Task EveryTaskOfTheFixtureRepositoryOfCSharp_IsServedItsDeclarationsForAPinnedShareOfTheWholeFiles()
    {
        var ratios = await TasksServedAsync(["csharp"]);

        // A type's line says how many reach it since a type is reached by what makes it and what calls its members (15 bytes a type): the shares
        // that rose rose by it, each by less than two in a hundred of what it was.
        AssertPinned(
            [
                ("csharp", "Sum the areas of every shape in an order and report the largest of them", 146.1),
                ("csharp", "Describe each shape for the report table", 159.2),
            ],
            ratios);
    }

    /// <summary>
    /// The fixture repositories of TypeScript - a page and its scripts, and an Angular component's - are served as the others are, bound by a
    /// real compiler; skipped where the machine names none. An answer's line names the kinds its files show a sign of, what a framework's
    /// and a runner's own packages declare, not installed here, among them, which leaves a file unsure and so searched by text too.
    /// </summary>
    [Fact]
    public async Task TypeScriptsFixtureRepositories_AreServedAsTheOthersAre_ForPinnedShares()
    {
        AssertPinned(
            [
                ("web", "Print a cart's receipt with its total in money", 133.2),
                ("web", "Add lines to a cart and count them", 275.1),
                ("angular", "Show a cart's lines with a button that adds one and its total", 206.6),
                ("angular", "Change what a line of the cart shows", 650.1),
            ],
            await TasksServedAsync(Scripts));

        AssertPinned(
            [
                ("web", "money", 27.5),
                ("web", "total", 26.5),
                ("web", ".btn-primary", 28.3),
                ("web", "\"Your receipt\"", 14.6),
                ("angular", "total", 49.4),
                ("angular", "app-line", 39.8),
                ("angular", ".btn-primary", 74.5),
                ("angular", "lineText", 36.8),
            ],
            await SitesServedAsync(Scripts));
    }

    /// <summary>The fixture repository of Vue is served as the others are, its components bound by Vue's own tools; skipped where the machine names none.</summary>
    [Fact]
    public async Task VuesFixtureRepository_IsServedAsTheOthersAre_ForPinnedShares()
    {
        AssertPinned(
            [
                ("vue", "Show a cart's lines with a button that adds one and its total", 153.6),
                ("vue", "Change what a line of the cart shows", 775.5),
            ],
            await TasksServedAsync(["vue"]));
        AssertPinned(
            [
                ("vue", "total", 28.9),
                ("vue", "add", 54.9),
                ("vue", ".btn-primary", 57.1),
                ("vue", "lineText", 33.9),
            ],
            await SitesServedAsync(["vue"]));
    }

    /// <summary>
    /// The fixture repository of C, whose sources a build compiles, is bound by the real clang and served as the others are: the pack and the bodies hold what each task needs,
    /// and the sites answer every place that decides, a call as a call; skipped where the machine has no libclang.
    /// </summary>
    [Fact]
    public async Task CsFixtureRepository_IsServedAsTheOthersAre_ForPinnedShares()
    {
        AssertPinned(
            [
                ("c", "Compute the total and the largest of the shapes' areas", 153.6),
                ("c", "Describe each circle for the report table", 129.7),
            ],
            await TasksServedAsync(["c"]));

        var sites = await SitesServedAsync(["c"]);

        Assert.All(sites, site => Assert.DoesNotContain("c unbound-files (", site.Served, StringComparison.Ordinal));
        AssertPinned([("c", "largest_area", 8.4), ("c", "area_circle", 25.0)], sites);
    }

    /// <summary>
    /// The same repository on a machine with no clang, where nothing says what its code calls: each task is served what it needs still, and every place a call stands at is answered,
    /// by its line and as no more than a line that holds the name, with the files left unbound said.
    /// </summary>
    [Fact]
    public async Task CsFixtureRepositoryBoundByNothing_IsAnsweredWithEveryPlaceByItsLine_AndSaysItIsUnbound()
    {
        AssertPinned(
            [
                (UnboundC, "Compute the total and the largest of the shapes' areas", 141.8),
                (UnboundC, "Describe each circle for the report table", 118.1),
            ],
            await TasksServedAsync([UnboundC]));

        var sites = await SitesServedAsync([UnboundC]);

        Assert.All(sites, site => Assert.Contains("c unbound-files (", site.Served, StringComparison.Ordinal));
        Assert.All(sites, site => Assert.DoesNotContain($"| {GraphSiteHows.Calls}", site.Served, StringComparison.Ordinal));
        AssertPinned([(UnboundC, "largest_area", 15.1), (UnboundC, "area_circle", 35.8)], sites);
    }

    /// <summary>
    /// For every task and site task of Dart's fixture repository, bound by the analyzer of this machine's own SDK, what the rows
    /// of the other languages hold: the pack and the bodies hold what each task needs, the sites answer every place that decides, each
    /// for its pinned share of the whole files'.
    /// </summary>
    [Fact]
    public async Task DartsFixtureRepository_IsServedAsTheOthersAre_ForPinnedShares()
    {
        AssertPinned(
            [
                ("dart", "Find the largest of the shapes by its area", 204.5),
                ("dart", "Build the report table of the shapes with each described", 260.1),
            ],
            await TasksServedAsync(["dart"]));
        AssertPinned([("dart", "largest", 15.3), ("dart", "describe", 14.6)], await SitesServedAsync(["dart"]));
    }

    /// <summary>
    /// For every task and site task of Python's fixture repository, bound by the real mypy, what the rows of the other languages
    /// hold: the pack and the bodies hold what each task needs, the sites answer every place that decides, each for its pinned
    /// share of the whole files'.
    /// </summary>
    [Fact]
    public async Task PythonsFixtureRepository_IsServedAsTheOthersAre_ForPinnedShares()
    {
        AssertPinned(
            [
                ("python", "Find the largest of the shapes by its area", 179.0),
                ("python", "Build the report table of the shapes with each described", 261.3),
            ],
            await TasksServedAsync(["python"]));
        AssertPinned([("python", "largest", 20.7), ("python", "describe", 16.1), ("python", "Shape.name", 20.5)], await SitesServedAsync(["python"]));
    }

    /// <summary>
    /// For every task of the markup and data fixture repositories - one of Razor and Blazor, one of JSON, YAML and XML read by C#: the pack made from the task's text
    /// holds every declaration the task needs, the bodies of those declarations cost under half the bytes of the whole files that
    /// hold them, the pack stays within its cap, and the bytes the pack and the bodies serve together are a pinned share of the
    /// whole files'.
    /// </summary>
    [Fact]
    public async Task EveryTaskOfTheMarkupAndDataFixtureRepositories_IsServedItsDeclarationsForAPinnedShareOfTheWholeFiles()
    {
        var ratios = await TasksServedAsync(MarkupAndData);

        // A type's line says how many reach it since a type is reached by what makes it and what calls its members (15 bytes a type): the shares
        // that rose rose by it, each by less than two in a hundred of what it was.
        AssertPinned(
            [
                // C#, and Razor's views and components with it, is bound by its compiler: a card counts the callers it binds, a
                // component's markup and its code-behind among them, and each _Imports.razor that reaches a component is packed with it.
                ("razor-blazor", "Add a Line from a Blazor cart's button", 181.5),
                ("razor-blazor", "Render a cart's receipt total", 231.6),
                ("config", "Read the payment timeout and the retries from the configuration", 125.2),
                ("config", "Find the most items an order may hold", 133.8),
                ("config", "Tell whether shipping is free for a cart", 162.5),
            ],
            ratios);
    }

    /// <summary>
    /// For every site task of the fixture repositories of C#, of markup and of data: the <c>sites</c> answer, read page by page to its last, holds every place
    /// the task says decides its datum, as the task says it decides - recall of 100%, a declaration, a call, a read, an
    /// instantiation, an override, a literal, a key and a line of markup alike, across every language the fixture holds, each
    /// place held by the card of the node at its line saying that way, or by its literal's or its hit's line, never by a card
    /// that only spans it - and the bytes it serves are a pinned share of the whole files those places stand in. A change that
    /// drops a use, a literal's place, a key's join, a selector's reach or an override from the answer turns it red. The share is
    /// of the whole answer, the lines that end it among them: every limit of each language a file the answer shows a place in
    /// was read by, those a file it shows the sign of in full with how many, every other by its short name on one line a
    /// language, and no other language's - the README every fixture tree holds, which no answer shows a place in, among them:
    /// each section's kind that a language reads is said once, in order, and nothing else is.
    /// </summary>
    [Fact]
    public async Task EverySiteTask_IsAnsweredWithEveryPlaceThatDecides_AtFullRecall_ForAPinnedShareOfTheWholeFiles()
    {
        var ratios = await SitesServedAsync(["csharp", .. MarkupAndData]);

        // Measured on the run this change was built for. Of C# and C the answers are shorter by the README's line, which no
        // answer shows a place in (170 bytes a fixture tree's markdown adds), and 'Items' also by the two limits said in full
        // for a file it does not show (410) and their two names (36); of the other languages the limits each names changed in
        // the same change - Python's grew by 129 bytes of names and lost the README's 105 - and a limit is said in full of the
        // files shown alone. Then the limits each language's line names grew again: the scripts' runner-loads, JSON's and
        // YAML's unread data, Python's bound-tests; and again by the scripts' computed-reads and XML's unseen-usings. And C#'s
        // answers say two limits in full that a candidate's sign shows, for what their files' calls on a value of a type no
        // file declares now reach - an override, an extension of object - is candidates. Then no name alone is a link: what a
        // value of no type its reader can tell is called on is a doubt, and a key no read binds to a type is joined to none -
        // C#'s Describe is served without the declarations of its name such a value reached, the config's threshold without
        // the property its name alone was joined to. Then C#'s line names one limit more: the values the graph does not follow.
        // Then the scripts' lines name one more, the conditions of a package (30 bytes an answer, in each repository of scripts),
        // and C# is bound by its compiler: its line names what that leaves unread - files unbound, bound in part, in error, and
        // declarations with no place (88 bytes) - and says no limit in full where nothing it bound shows one, so Largest is
        // served at half; and what a type's initializers and its members' bodies use is the type's and theirs, so an answer
        // holds a type that uses the datum (Items, TimeoutSeconds, Retries) and each card its callers' true count.
        // Then the limits are one line of their names, their words said by the help alone: every share fell.
        // Then the harness's own files are passed over with no line of it, and every share fell again.
        AssertPinned(
            [
                ("csharp", "Largest", 14.8),
                ("csharp", "Describe", 16.4),
                ("csharp", "Items", 15.5),
                ("razor-blazor", "Total", 62.5),
                ("razor-blazor", "AddTea", 50.8),
                ("razor-blazor", "Add", 77.0),
                ("razor-blazor", ".btn-primary", 59.3),
                ("config", "TimeoutSeconds", 51.7),
                ("config", "Retries", 46.6),
                ("config", "MaxItems", 31.6),
                ("config", "freeOverCents", 33.9),
                ("config", "rules", 29.0),
            ],
            ratios);
    }

    /// <summary>The share each task of the fixture repositories of <paramref name="languages"/> is served, held to what its answer must hold.</summary>
    private static async Task<IReadOnlyList<Share>> TasksServedAsync(IReadOnlyList<string> languages)
    {
        var ratios = new List<Share>();

        foreach (var language in languages)
        {
            var (queries, tool, tasks, files, _) = await RepositoryAsync(language);

            foreach (var task in tasks)
            {
                var pack = CodebaseContextPack.Make(queries, new ContextPackRequest(task.Task, _ => true) { Tokens = CodebaseContextPack.DefaultTokens });
                var needed = task.Needs.Select(name => queries.Resolve(name) is GraphResolve.Found found ? found.Card : null).OfType<GraphCard>().ToList();

                Assert.True(needed.Count == task.Needs.Length, $"{language}: a task names a declaration the view does not hold: {string.Join(", ", task.Needs)}");

                // The pack holds every declaration the task needs.
                var missed = needed.Where(card => !pack.Nodes.Contains(card.Id, StringComparer.Ordinal)).Select(card => card.Id).ToList();

                Assert.True(missed.Count == 0, $"{language} '{task.Task}': the pack held {needed.Count - missed.Count} of {needed.Count} needed declarations ({string.Join(", ", missed)})");

                // The bytes served: the pack, then the bodies of the needed declarations, as the tool's description leads
                // an agent to read them. Bytes are counted as the text reads on either platform, its line endings
                // normalized, so a checkout's own way of writing them moves no pin.
                var served = Bytes(pack.Text);
                var text = new StringBuilder(pack.Text);

                foreach (var card in needed)
                {
                    var answer = await tool.RunAsync(
                        new JsonObject { ["op"] = "body", ["symbols"] = new JsonArray([card.Handle]) },
                        CodebaseGraphTool.Operations(write: false, narrow: false),
                        Token);
                    served += Bytes(answer.Text);
                    text.Append('\n').Append(answer.Text);
                }

                // The bytes of the whole files that hold what the task needs.
                var whole = needed.Select(card => card.Path).Distinct(StringComparer.Ordinal).Sum(path => Bytes(files[path]));

                // What the graph saves is the files: the bodies a task needs cost under half the bytes of the files that
                // hold them. The pack is what orientation costs, held to its cap whatever the fixture's size - so a line
                // more in its header moves the pinned share below, never these bounds.
                var bodies = served - Bytes(pack.Text);

                Assert.True(bodies * 2 < whole, $"{language} '{task.Task}': the bodies served {bodies} of {whole} whole bytes");
                Assert.True(EstimatedTokens.Of(pack.Text) <= CodebaseContextPack.DefaultTokens, $"{language} '{task.Task}': the pack is {EstimatedTokens.Of(pack.Text)} estimated tokens, past its cap of {CodebaseContextPack.DefaultTokens}");
                ratios.Add(new Share(language, task.Task, Math.Round(served * 100.0 / whole, 1), text.ToString()));
            }
        }

        return ratios;
    }

    /// <summary>The share each site task of the fixture repositories of <paramref name="languages"/> is served, held to every place it names.</summary>
    private static async Task<IReadOnlyList<Share>> SitesServedAsync(IReadOnlyList<string> languages)
    {
        var ratios = new List<Share>();

        foreach (var language in languages)
        {
            var (queries, tool, _, files, sites) = await RepositoryAsync(language);
            var whole = sites.SelectMany(site => site.Sites).Select(site => site.Place[..site.Place.LastIndexOf(':')]).Distinct(StringComparer.Ordinal).Sum(path => Bytes(files[path]));

            foreach (var site in sites)
            {
                var answer = new StringBuilder();
                var pages = 1;

                for (var page = 1; page <= pages; page++)
                {
                    var given = await tool.RunAsync(new JsonObject { ["op"] = "sites", ["data"] = site.Data, ["page"] = page }, CodebaseGraphTool.Operations(write: false, narrow: false), Token);

                    Assert.Equal(GraphToolOutcome.Answered, given.Outcome);
                    answer.Append(given.Text).Append('\n');
                    pages = given.Paging!.Pages;
                }

                var lines = answer.ToString().Split('\n');
                var missed = site.Sites.Select(place => language == UnboundC && place.How == GraphSiteHows.Calls ? place with { How = GraphSiteHows.Text } : place).Where(place => !Covers(lines, queries, place)).Select(place => $"{place.Place} {place.How}").ToList();

                Assert.True(missed.Count == 0, $"{language} '{site.Data}': the sites answer held {site.Sites.Length - missed.Count} of {site.Sites.Length} places ({string.Join(", ", missed)}):\n{answer}");

                // The limits the answer ends with are the languages its places stand in, each once in order, and no other's.
                var shown = lines.Where(line => SectionOf().Match(line) is { Success: true }).Select(line => SectionOf().Match(line).Groups["kind"].Value);
                var said = lines.Where(line => line.StartsWith(CodebaseGraphTool.Limits, StringComparison.Ordinal)).SelectMany(line => line[CodebaseGraphTool.Limits.Length..].Split("; ")).Select(one => one[..one.IndexOf(' ', StringComparison.Ordinal)]);

                Assert.Equal(shown.Where(kind => CodeGraphExtractors.OfThisBuild.Find(kind) is not null).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal), said.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal));
                ratios.Add(new Share(language, site.Data, Math.Round(Bytes(answer.ToString()) * 100.0 / whole, 1), answer.ToString()));
            }
        }

        return ratios;
    }

    /// <summary>A sites answer's section header: the kind of file its places stand in, and the directory, the count of places in brackets.</summary>
    [GeneratedRegex(@"^(?<kind>\S+) in .+ \(\d+\):$")]
    private static partial Regex SectionOf();

    /// <summary>One share a task or a site task is served: its fixture's language, the task, its ratio, and the text served.</summary>
    private sealed record Share(string Language, string Task, double Ratio, string Served);

    /// <summary>
    /// Asserts the shares <paramref name="served"/> are the <paramref name="pinned"/> ones, in order. Where any moved, the
    /// message says every share as it is now, written as the pins are, and the text served for each that moved, so the
    /// move is judged by what was served - more found, or something served that should not be - before the pins are
    /// written again.
    /// </summary>
    private static void AssertPinned(IReadOnlyList<(string Language, string Task, double Ratio)> pinned, IReadOnlyList<Share> served)
    {
        if (served.Select(share => (share.Language, share.Task, share.Ratio)).SequenceEqual(pinned))
        {
            return;
        }

        var message = new StringBuilder("the shares served moved; every share as it is now:\n");

        foreach (var share in served)
        {
            message.Append(CultureInfo.InvariantCulture, $"(\"{Escaped(share.Language)}\", \"{Escaped(share.Task)}\", {share.Ratio}),\n");
        }

        for (var at = 0; at < served.Count; at++)
        {
            var share = served[at];
            var was = at < pinned.Count && pinned[at].Language == share.Language && pinned[at].Task == share.Task ? pinned[at].Ratio.ToString(CultureInfo.InvariantCulture) : "no pin";

            if (at >= pinned.Count || (share.Language, share.Task, share.Ratio) != pinned[at])
            {
                message.Append(CultureInfo.InvariantCulture, $"\n{share.Language} '{share.Task}' moved from {was} to {share.Ratio}; served:\n{share.Served}\n");
            }
        }

        Assert.Fail(message.ToString());

        static string Escaped(string text) => text.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal);
    }

    /// <summary>The fixture repositories of Razor and configuration files, beside those of C#, C, Dart, Python and TypeScript.</summary>
    private static readonly string[] MarkupAndData = ["razor-blazor", "config"];

    /// <summary>The fixture repository of C on a machine that has no clang to bind it.</summary>
    private const string UnboundC = "c, bound by nothing";

    /// <summary>The repositories that hold TypeScript, bound by the one the machine names (<see cref="TypeScriptTrees.InstallIn"/>).</summary>
    private static readonly string[] Scripts = ["web", "angular"];

    /// <summary>
    /// Whether the answer's <paramref name="lines"/> hold <paramref name="site"/> as it decides: a literal by the line the
    /// answer writes it on (<c>path:line holds the literal '...'</c>, beneath its node's card or alone); a line of text by its
    /// hit's line (<c>path:line text</c>); and a way of a node by the card of the node at the line, as the
    /// view reads it (<see cref="CodebaseGraphQueries.AtLine"/>), told by its handle - whose ways, after its last
    /// <c> | </c>, hold that way, how sure it is said or not. A card that only spans the line - its type's, its file's - is
    /// never the place.
    /// </summary>
    private static bool Covers(IReadOnlyList<string> lines, CodebaseGraphQueries queries, FixturePlace site)
    {
        var colon = site.Place.LastIndexOf(':');
        var path = site.Place[..colon];
        var line = int.Parse(site.Place[(colon + 1)..], System.Globalization.CultureInfo.InvariantCulture);
        var at = $"{path}:{line.ToString(System.Globalization.CultureInfo.InvariantCulture)} ";
        var literal = $"{at}holds the literal '";

        if (site.How == GraphSiteHows.HoldsTheLiteral)
        {
            return lines.Any(text => text.TrimStart().StartsWith(literal, StringComparison.Ordinal));
        }

        if (site.How == GraphSiteHows.Text)
        {
            return lines.Any(text => text.TrimStart() is var trimmed && trimmed.StartsWith(at, StringComparison.Ordinal) && !trimmed.StartsWith(literal, StringComparison.Ordinal));
        }

        Assert.Contains(site.How, GraphSiteHows.All);

        if (queries.AtLine(path, line) is not { } card)
        {
            return false;
        }

        return lines.Any(text => text.StartsWith($"  {card.Handle} ", StringComparison.Ordinal)
            && text[(text.LastIndexOf(" | ", StringComparison.Ordinal) + 3)..].Split(", ").Any(how => how == site.How || how.StartsWith(site.How + " (", StringComparison.Ordinal)));
    }

    /// <summary>
    /// One fixture repository, synced as the run's graph is: its files written into a git tree, the graph synced by the
    /// service over every implementation of this build, its tasks and its site tasks read, and the tool over the view the
    /// step is served.
    /// </summary>
    private static async Task<(CodebaseGraphQueries Queries, CodebaseGraphTool Tool, IReadOnlyList<FixtureTask> Tasks, IReadOnlyDictionary<string, string> Files, IReadOnlyList<FixtureSite> Sites)> RepositoryAsync(string language)
    {
        var root = Path.Combine(Prose.RepositoryRoot(), "tests", "dss-harness-test", "fixtures", "codebase-graph", "serving", language == UnboundC ? "c" : language);
        var tree = await CodebaseGraphTree.CreateAsync();
        tree.Over([.. CodeGraphExtractors.OfThisBuild.All]);

        Dictionary<string, string> files = [];
        string tasks = string.Empty;
        string sites = string.Empty;

        foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
        {
            var text = await File.ReadAllTextAsync(file, Token);
            var relative = Path.GetRelativePath(root, file).Replace('\\', '/');

            if (relative == "tasks.json")
            {
                tasks = text;
                continue;
            }

            if (relative == "sites.json")
            {
                sites = text;
                continue;
            }

            files[relative] = text;
            tree.Write(relative, text);
        }

        // C#, and Razor beside it, is compiled by the project a repository's is (CodebaseGraphTree.RepositoryAsync), whatever
        // stands beside it: no build compiles a file of none, which the graph then links nothing of.
        if (files.Keys.Any(path => path.EndsWith(".cs", StringComparison.Ordinal)))
        {
            tree.Project(CodebaseGraphTree.RepositoryProject, CodebaseGraphTree.RepositoryBuildOf(files.Keys));
        }

        // Dart is bound by this machine's own SDK, over its package as pub would have resolved it.
        if (language == "dart")
        {
            tree.WithDart("serving");
        }

        // Python is bound by the real mypy of the environment the tests are given.
        if (language == "python")
        {
            tree.Resolving(new PythonTools.Machine(await PythonTools.WithAsync("mypy"), null).Resolver(tree));
        }

        // C is bound by the real clang, as the list a build writes of its compiles says.
        if (language is "c" or UnboundC)
        {
            // What is missing is said in one system's words, so that an answer that says it is as long on every machine.
            tree.Resolving(language == UnboundC ? ClangTrees.Resolver(null, system: DssHarness.Core.Platform.PlatformId.Linux) : ClangTrees.Resolver(await ClangReadersTests.ClangAsync()));
            tree.Exclude($"{VariantKey.BuildRootName}/");
            tree.Write($"{ClangTrees.Build}/{ClangCompiles.FileName}", ClangTrees.CompilesOf(tree.Tree, files.Keys.Where(ClangTrees.IsCompiled).Order(StringComparer.Ordinal).Select(file => (file, (string[])["-I", tree.Tree]))));
        }

        await tree.CommitAsync();
        // A project's packages are installed beside its sources and are none of them, as its .gitignore says.
        if (Scripts.Contains(language))
        {
            tree.Exclude("node_modules/");
            TypeScriptTrees.InstallIn(tree.Tree, "7");
        }

        if (language == "vue")
        {
            tree.Exclude("node_modules/");
            TypeScriptTrees.InstallVueIn(tree.Tree);
        }

        await tree.SyncAsync();

        var queries = new CodebaseGraphQueries((await tree.CheckAsync(null, null)).Read);
        var read = JsonSerializer.Deserialize<List<FixtureTask>>(tasks, Json) ?? [];
        IReadOnlyList<FixtureSite> placed = sites.Length == 0 ? [] : JsonSerializer.Deserialize<List<FixtureSite>>(sites, Json) ?? [];
        return (queries, CodebaseGraphToolTests.Tool(tree, queries, sync: false), read, files, placed);
    }

    /// <summary>The UTF-8 bytes of <paramref name="text"/> as it reads on either platform, its line endings normalized.</summary>
    /// <param name="text">A text the graph serves or a file holds.</param>
    private static int Bytes(string text) => Encoding.UTF8.GetByteCount(text.Replace("\r\n", "\n"));

    /// <summary>The tasks are read as they are written, their names never renamed.</summary>
    private static JsonSerializerOptions Json { get; } = new() { PropertyNameCaseInsensitive = true };
}
