using System.Text.Json.Nodes;
using DssHarness.Core.Codebase;
using DssHarness.Core.Codebase.Languages;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Repository;

namespace DssHarness.Tests;

/// <summary>
/// What a later round of a review reads: which aspects the harness asks, told from the findings of the round before and from
/// what changed since, and from which commit each reads.
/// </summary>
public sealed class ReviewDeltaTests : IDisposable
{
    private static readonly IReadOnlyList<string> Aspects = ["correctness", "errors", "tests", "types", "comments", "simplicity", "closure"];

    private static readonly CancellationToken Token = TestContext.Current.CancellationToken;

    private readonly TempDirectory _temp = new();

    /// <inheritdoc/>
    public void Dispose() => _temp.Dispose();

    private const string Shop = "namespace Shop;\n\npublic class Order\n{\n    // What it costs.\n    public int Total(int count) => count * 2;\n}\n";

    private const string ShopTests = "using Xunit;\n\nnamespace Shop.Tests;\n\npublic class OrderTests\n{\n    [Fact]\n    public void Totals() => Assert.Equal(4, new Order().Total(2));\n\n    private static int Two() => 2;\n}\n";

    private const string Bound = "using Rate = Shop.Net;\n// One rate.\npublic class Order\n{\n    public object Of() => new Rate();\n}\n";

    /// <summary>
    /// A change goes to the aspects it is of, by what the graph's comparison says changed and never by a file's name: a body
    /// to correctness alone, a header or a member that came to types too, a comment to comments alone, code and a comment to
    /// both, anything of a test's file to tests, a document to comments, a home of a class to closure as well. Blank lines are
    /// of none, and what no reader tells is said, a name bound otherwise and code no build meets among it, whatever comment
    /// changed beside it. Red where a file's name, or its whole file, chose the aspect.
    /// </summary>
    [Theory]
    [InlineData("src/Order.cs", Shop, "count * 2", "count * 3", "correctness")]
    [InlineData("src/Order.cs", Shop, "int Total(int count)", "long Total(int count)", "correctness, types")]
    [InlineData("src/Order.cs", Shop, "count * 2;\n", "count * 2;\n    public int None() => 0;\n", "correctness, types")]
    [InlineData("src/Order.cs", Shop, "public class Order", "public sealed class Order", "correctness, types")]
    [InlineData("src/Order.cs", Shop, "What it costs.", "What it costs, twice.", "comments")]
    [InlineData("src/Order.cs", Shop, "// What it costs.\n    public int Total(int count) => count * 2;", "// Three times.\n    public int Total(int count) => count * 3;", "comments, correctness")]
    [InlineData("src/Order.cs", Shop, "namespace Shop;\n", "namespace Shop;\n\n", "")]
    [InlineData("src/Home.cs", Shop, "count * 2", "count * 3", "closure, correctness")]
    [InlineData("src/OrderTests.cs", Shop, "count * 2", "count * 3", "correctness")]
    [InlineData("src/Checks.cs", ShopTests, "Equal(4", "Equal(5", "tests")]
    [InlineData("src/Checks.cs", ShopTests, "Two() => 2", "Two() => 3", "tests")]
    [InlineData("src/Order.cs", Bound, "Shop.Net", "Shop.Gross", "untold")]
    [InlineData("src/Order.cs", Bound, "Shop.Net;\n// One", "Shop.Gross;\n// Another", "comments, untold")]
    [InlineData("src/Checks.cs", ShopTests, "using Xunit;\n", "using Xunit;\nusing System.IO;\n// Read.\n", "comments, tests, untold")]
    [InlineData("src/Order.cs", "// One.\n#if NEVER\nclass Off { int A() => 1; }\n#endif\nclass On { }\n", "// One.\n#if NEVER\nclass Off { int A() => 1; }", "// Two.\n#if NEVER\nclass Off { int A() => 2; }", "comments, untold")]
    [InlineData("docs/guide.md", "# Orders\n\nHow they add up.\n", "add up", "are added", "comments")]
    [InlineData("rules.txt", "one\n", "one", "two", "correctness")]
    public async Task AChange_GoesToTheAspectsItIsOf(string path, string before, string from, string to, string expected)
    {
        Assert.Contains(from, before, StringComparison.Ordinal);
        using var tree = await CodebaseContextPackTests.TreeAsync((path, before.Replace(from, to, StringComparison.Ordinal)));
        var compared = await tree.Service.CompareAsync(
            tree.Request(),
            [new CodeFileSides(path, Side(before), Side(before.Replace(from, to, StringComparison.Ordinal)))],
            reach: true,
            Token);

        Assert.Null(compared.Unheld);
        var change = ReviewChange.Of(compared, new HashSet<string>(StringComparer.Ordinal) { "src/Home.cs" });

        Assert.Equal(expected, string.Join(", ", change.Concerns.Select(concern => concern.Aspect).Concat(change.Untold.Select(_ => "untold")).Order(StringComparer.Ordinal)));
    }

    /// <summary>
    /// Each reader tells what a file says beside its code, and that alone where that alone changed: its code is alike on both
    /// sides. Red where a reader's comments are left among its code, or are told of nowhere.
    /// </summary>
    [Theory]
    [InlineData("a.c", "int f(void) { return 1; } /* one */\n")]
    [InlineData("a.c", "#define A 1 /* one */\nint f(void) { return A; }\n")]
    [InlineData("a.cpp", "int f() { return 1; } // one\n")]
    [InlineData("a.js", "// one\nfunction f() { return 1; }\n")]
    [InlineData("a.ts", "function f(): number { return 1; /* one */ }\n")]
    [InlineData("a.py", "def f():\n    return 1  # one\n")]
    [InlineData("a.py", "def f():\n    \"\"\"one\"\"\"\n    return 1\n")]
    [InlineData("a.php", "<?php\nfunction f() { return 1; } # one\n")]
    [InlineData("a.dart", "/// one\nint f() => 1;\n")]
    [InlineData("a.css", ".a { color: red; } /* one */\n")]
    [InlineData("a.json", "{ \"a\": 1 } // one\n")]
    [InlineData("a.yml", "a: 1 # one\n")]
    [InlineData("a.html", "<p>text</p><!-- one -->\n")]
    [InlineData("a.cs", "class A { int F() => 1; /* one */ }\n")]
    public void WhatAFileSaysBesideItsCode_IsToldApartFromIt(string path, string text)
    {
        var (was, made) = (Read(path, text), Read(path, text.Replace("one", "another", StringComparison.Ordinal)));

        Assert.NotNull(was.BesideCode);
        Assert.NotEqual(was.BesideCode, made.BesideCode);
        Assert.Equal(was.Codes!.OrderBy(code => code.Key.Whole(), StringComparer.Ordinal).Select(code => code.Value), made.Codes!.OrderBy(code => code.Key.Whole(), StringComparer.Ordinal).Select(code => code.Value));
        Assert.Equal((was.CodeWhole, was.CodeOutside, was.CodeWritten), (made.CodeWhole, made.CodeOutside, made.CodeWritten));
    }

    /// <summary>
    /// After a rework, an aspect is asked where it reported something or where the change is of it, and no other: each asked
    /// says why, from which commit it reads, and its own findings alone; each left out says why too. A class reopened asks
    /// closure, whoever reported it. Red where a round asks every aspect again.
    /// </summary>
    [Fact]
    public void ALaterRound_AsksTheAspectsThatReported_AndThoseTheChangeIsOf()
    {
        var told = ReviewDelta.Of(
            first: false,
            "head",
            Aspects,
            classed: true,
            [Finding("errors", "a failure is dropped"), Finding("tests", "no test pins it", reopens: "c-rate")],
            new ReviewChange([("comments", "src/a.c")], [("build.cmake", "it declares nothing")]),
            Aspects.ToDictionary(aspect => aspect, aspect => $"commit-{aspect}", StringComparer.Ordinal),
            new HashSet<string>(StringComparer.Ordinal));

        Assert.Equal(["correctness", "errors", "tests", "comments", "closure"], Texts(told["aspects"]));
        Assert.Equal(["types", "simplicity"], told["left"]!.AsArray().Select(left => left!["aspect"]!.GetValue<string>()));
        Assert.Equal(["'build.cmake': it declares nothing"], Texts(told["untold"]));

        var asks = told["asks"]!.AsArray().ToDictionary(ask => ask!["aspect"]!.GetValue<string>(), ask => ask!);
        Assert.Equal(["nothing tells which aspect a change is of: 'build.cmake'"], Texts(asks["correctness"]["why"]));
        Assert.Equal(["it reported what the work since answers"], Texts(asks["errors"]["why"]));
        Assert.Equal(["what changed is of it: 'src/a.c'"], Texts(asks["comments"]["why"]));
        Assert.Equal(["a class of the work was reopened"], Texts(asks["closure"]["why"]));
        Assert.All(asks, ask => Assert.Equal($"commit-{ask.Key}", ask.Value["since"]!.GetValue<string>()));
        Assert.Equal("a failure is dropped", Assert.Single(asks["errors"]["findings"]!.AsArray())!["text"]!.GetValue<string>());
        Assert.Empty(asks["comments"]["findings"]!.AsArray());

        var said = ReviewDelta.Said(told, "errors");
        Assert.Contains("the commit whose `id` is `commit-errors` to the `ref` `HEAD`", said, StringComparison.Ordinal);
        Assert.Contains("a failure is dropped", said, StringComparison.Ordinal);
        Assert.DoesNotContain("no test pins it", said, StringComparison.Ordinal);
    }

    /// <summary>
    /// What names an aspect that does not run is correctness' to check: closure where the work declares no class, and an aspect
    /// the review does not have. Red where such a finding is left to a step that is skipped.
    /// </summary>
    [Fact]
    public void AFindingOfAnAspectThatDoesNotRun_IsCheckedByCorrectness()
    {
        var told = ReviewDelta.Of(
            first: false,
            "head",
            Aspects,
            classed: false,
            [Finding("closure", "it could be plainer"), Finding("speed", "it is slow")],
            new ReviewChange([], []),
            new Dictionary<string, string>(StringComparer.Ordinal),
            new HashSet<string>(StringComparer.Ordinal));

        Assert.Equal(["correctness"], Texts(told["aspects"]));
        Assert.Equal(["it could be plainer", "it is slow"], told["asks"]![0]!["findings"]!.AsArray().Select(finding => finding!["text"]!.GetValue<string>()));
        Assert.Contains(told["left"]!.AsArray(), left => left!["aspect"]!.GetValue<string>() == "closure" && left["why"]!.GetValue<string>() == "the work declares no class");
    }

    /// <summary>A statement that only binds names is what the file writes, and no declaration's code nor a comment, in every language that has one.</summary>
    [Theory]
    [InlineData("a.c", "#include <one.h>\nint f(void) { return 1; }\n")]
    [InlineData("a.cpp", "using namespace one;\nint f() { return 1; }\n")]
    [InlineData("a.js", "import { one } from './x.js';\nfunction f() { return 1; }\n")]
    [InlineData("a.py", "import one\ndef f():\n    return 1\n")]
    [InlineData("a.php", "<?php\nuse one\\Thing;\nfunction f() { return 1; }\n")]
    [InlineData("a.dart", "import 'one.dart';\nint f() => 1;\n")]
    [InlineData("a.cs", "using one;\nclass A { int F() => 1; }\n")]
    public void AStatementThatOnlyBindsNames_IsWrittenByTheFile_AndSaidBesideNothing(string path, string text)
    {
        var (was, made) = (Read(path, text), Read(path, text.Replace("one", "another", StringComparison.Ordinal)));

        Assert.NotEqual(was.CodeWritten, made.CodeWritten);
        Assert.Equal((was.BesideCode, was.CodeWhole, was.CodeOutside), (made.BesideCode, made.CodeWhole, made.CodeOutside));
    }

    /// <summary>
    /// A first round asks every aspect for the whole; so does an aspect that never read the work, and one whose commit is
    /// gone, which is said; and where the commit the last round was told at is gone, every aspect is asked, for what changed is
    /// not known.
    /// </summary>
    [Fact]
    public void WhatNothingWasReadOf_OrWhoseCommitIsGone_IsReadWhole()
    {
        var none = new Dictionary<string, string>(StringComparer.Ordinal);
        var held = new HashSet<string>(StringComparer.Ordinal);
        var first = ReviewDelta.Of(first: true, "head", Aspects, classed: true, [], change: null, none, held);

        Assert.Equal(Aspects, Texts(first["aspects"]));
        Assert.Equal(ReviewDelta.Whole, ReviewDelta.Said(first, "types"));
        Assert.Equal(ReviewDelta.Whole, ReviewDelta.Said(null, "types"));

        var later = ReviewDelta.Of(
            first: false,
            "head",
            Aspects,
            classed: true,
            [],
            new ReviewChange([("types", "src/a.c"), ("comments", "src/a.c")], []),
            new Dictionary<string, string>(StringComparer.Ordinal) { ["comments"] = "gone" },
            new HashSet<string>(StringComparer.Ordinal) { "gone" });

        Assert.Equal(["types", "comments"], Texts(later["aspects"]));
        Assert.All(later["asks"]!.AsArray(), ask => Assert.Null(ask!["since"]));
        Assert.Contains("the commit it last read, gone, is gone, so it reads the whole", Texts(later["asks"]!.AsArray()[1]!["why"]));
        Assert.StartsWith(ReviewDelta.Whole, ReviewDelta.Said(later, "comments"), StringComparison.Ordinal);

        Assert.Equal(Aspects, Texts(ReviewDelta.Of(first: false, "head", Aspects, classed: true, [], change: null, none, held)["aspects"]));
    }

    /// <summary>
    /// The step over a repository: the round after a rework of one file under the work's paths asks what that file's change is
    /// of, whatever changed outside them; each aspect reads from the commit its own agent read, an aspect that sat a round out
    /// from the one it read before that; and an aspect whose commit the repository holds no more reads the whole.
    /// </summary>
    [Fact]
    public async Task TheStep_TellsEachAspectWhereItReadsFrom_ByWhatItsAgentLastRead()
    {
        var kit = await OrchestrationKit.PrepareAsync(_temp);
        OrchestrationKit.Write(kit.Main, "src/guide.md", "# One\n\nfirst\n");
        OrchestrationKit.Write(kit.Main, "other/notes.md", "# Other\n\nfirst\n");
        await kit.Harness.CommitAllAsync(kit.Main, "the work", Token);
        var one = (await kit.Harness.GitClient.ResolveCommitAsync(kit.Main, "HEAD", Token))!;
        await kit.CreateReadingAgentAsync("reader");
        kit.Harness.OrchestrationStore.UpdateAgent(kit.Layout, "reader", record => record with { Base = one });
        OrchestrationKit.Write(kit.Main, "other/notes.md", "# Other\n\nsecond\n");
        await kit.Harness.CommitAllAsync(kit.Main, "beside it", Token);
        var beside = (await kit.Harness.GitClient.ResolveCommitAsync(kit.Main, "HEAD", Token))!;

        // Nothing under the work's paths changed: nobody is asked.
        var quiet = await RunAsync(one, [("comments", "reader"), ("types", null)]);
        Assert.Equal((beside, 0), (quiet["commit"]!.GetValue<string>(), quiet["aspects"]!.AsArray().Count));
        Assert.Equal(["comments", "types"], quiet["read"]!.AsArray().Select(read => read!["aspect"]!.GetValue<string>()));

        OrchestrationKit.Write(kit.Main, "src/guide.md", "# One\n\nsecond\n");
        await kit.Harness.CommitAllAsync(kit.Main, "the rework", Token);

        var asked = await RunAsync(beside, [("comments", "reader"), ("types", null)], Finding("types", "a header lies"));
        Assert.Equal(["comments", "types"], Texts(asked["aspects"]));
        Assert.Equal(one, asked["asks"]!.AsArray()[0]!["since"]!.GetValue<string>());
        Assert.Null(asked["asks"]!.AsArray()[1]!["since"]);

        async Task<JsonObject> RunAsync(string last, IReadOnlyList<(string Aspect, string? Agent)> aspects, params JsonObject[] findings)
        {
            var told = new JsonObject
            {
                ["commit"] = last,
                ["read"] = new JsonArray(new JsonObject { ["aspect"] = "types", ["commit"] = new string('1', 40) }),
            };
            var definition = WorkflowFileParser.Parse("workflows/flow/flow.yml", "name: flow\nsteps:\n  - name: orient\n    type: orient\n");
            var place = new FlowRunPlace(kit.Main, OrchestrationKit.Orchestrator, null, definition);
            var step = new WorkflowStep { Name = "review-delta", Type = ReviewDeltaStepRunner.StepType, Review = "review", Within = new FlowList(["src/**"], null) };
            var run = new FlowStepRun(step, step.Name, 1, FlowValue.Missing, null, null, [], FlowRunEvents.None, Place: place, Read: new Dictionary<string, FlowValue>(StringComparer.Ordinal)
            {
                ["findings"] = FlowValue.Of(new JsonArray([.. findings])),
                ["classes"] = FlowValue.Of(new JsonArray()),
            })
            {
                Held = SpeltRun.HeldOf(place),
                ReviewBefore = new FlowReviewBefore(aspects, told),
            };
            var result = await new ReviewDeltaStepRunner(kit.Harness.ContextLoader, kit.Harness.Platform, kit.Harness.OrchestrationStore, kit.Harness.GitClient, kit.Harness.CodebaseGraph).RunAsync(run, Token);

            Assert.True(result.Passed, result.Error);
            return result.Output!.AsObject();
        }
    }

    /// <summary>A review-delta step names a group beside it of reason steps alone, which waits for it: each other way of writing it is refused.</summary>
    [Theory]
    [InlineData("reviews", "reason", "[delta]", "step 'delta': review names 'reviews', which is no group declared beside it")]
    [InlineData("review", "orient", "[delta]", "step 'delta': review names 'review', whose step 'errors' is a orient step; each step of the review is one aspect, a reason step")]
    [InlineData("review", "reason", "[first]", "step 'delta': review names 'review', which waits for it neither directly nor through the steps it depends on; an aspect would start before this step says what it is to read")]
    [InlineData("review", "reason", "[delta]", null)]
    public void TheReviewItNames_IsAGroupOfReasonStepsThatWaitsForIt(string named, string type, string waits, string? problem)
    {
        var definition = WorkflowFileParser.Parse(
            "workflows/flow/flow.yml",
            $$"""
            name: flow
            steps:
              - {name: first, type: validate-plan, items: 'input.items'}
              - {name: delta, type: review-delta, review: {{named}}, within: [src/**], findings: 'first.items', classes: 'first.items', record: 'first.items', dependsOn: [first]}
              - name: review
                dependsOn: {{waits}}
                gather: [findings]
                steps:
                  - {name: errors, type: {{type}}{{(type == "reason" ? ", agent: errors, prompt: p.md, outputs: o.json" : "")}}}
            """);
        var said = WorkflowValidator.Validate(definition, hasCommitTemplate: false).Where(found => found.Contains("review names", StringComparison.Ordinal)).ToList();

        Assert.Equal(problem is null ? [] : [problem], said);
    }

    private static IReadOnlyList<string> Texts(JsonNode? list) => [.. list!.AsArray().Select(text => text!.GetValue<string>())];

    private static JsonObject Finding(string aspect, string text, string? reopens = null)
        => new() { ["aspect"] = aspect, ["path"] = "src/a.c:1", ["text"] = text, ["severity"] = "low", ["class"] = reopens is null ? "introduced" : "reopened", ["reopens"] = reopens ?? string.Empty };

    private static FileExtract Read(string path, string text)
    {
        var reader = CodeGraphExtractors.OfThisBuild.All.Single(extractor => extractor.Claims.Extensions.Any(claim => claim.Value == Path.GetExtension(path)) && extractor.Language is not ("npm" or "composer" or "tsconfig" or "pubspec"));
        var input = new CodeFileInput(path, CodeText.Of(text)) { Compared = true };
        var extract = reader.Extract(input);
        return extract.Codes is null ? CodeOwnCode.Told(extract, reader.TokensOf(input) ?? CodeTokens.Lines(input.Text)) : extract;
    }

    private CodeFileSide Side(string text)
    {
        var file = Path.Combine(_temp.Path, Guid.NewGuid().ToString("N"));
        File.WriteAllText(file, text);
        return new CodeFileSide.Bytes(file, FileContentHash.Of(File.ReadAllBytes(file)));
    }
}
