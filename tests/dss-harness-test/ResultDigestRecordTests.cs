using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;

namespace DssHarness.Tests;

/// <summary>
/// The digest as a record: made in one place, a finding at a time, folding a repeat where it stands so the first error is
/// the first the tool met; holding every diagnostic, every failure and every unparsed line, each counted over the
/// whole output; keeping every frame of every stack and every cause of every chain, each cause a row with its
/// level; saying a finding it cannot hold rather than dropping it; reading every place against the tree once; masking every
/// text it holds; and rendering for a model the first problem once with its causes, a row for every other item, and the raw lines
/// only where it holds no problem or the phase's log is not one read away.
/// </summary>
public sealed class ResultDigestRecordTests
{
    /// <summary>
    /// A log on this machine far longer than anything a digest's root costs: what goes beside it is never the whole log, which
    /// is never read - its lines refuse to be.
    /// </summary>
    internal static readonly WholeLog LongLog = new(long.MaxValue, () => throw new InvalidOperationException("the log's lines were read"), static () => { });

    /// <summary>
    /// A diagnostic printed again is folded into the one held where it stands, its count grown by the printings it
    /// carries: the first error is the first the tool met, never one printed after it, and a digest gathered from digests
    /// already folded counts every printing.
    /// </summary>
    [Fact]
    public void ARepeatIsFoldedWhereItStands_SoTheFirstErrorIsTheFirstMet()
    {
        var header = new Diagnostic("gcc", "error", null, "unknown type name 'u32'", "h.h", 3, 5);
        var digest = ResultDigest.Of(
            [header, new Diagnostic("gcc", "error", null, "'x' undeclared", "a.c", 10, 3), header with { Count = 2 }],
            [],
            []);

        Assert.Equal([("h.h", 3), ("a.c", 1)], digest.Diagnostics.Select(diagnostic => (diagnostic.File!, diagnostic.Count)));
        Assert.Same(digest.Diagnostics[0], digest.First);
        Assert.Equal("gcc h.h(3,5): unknown type name 'u32' (printed 3 times)", digest.FirstSaid());
        Assert.Equal(2, digest.Errors);
    }

    /// <summary>
    /// Every diagnostic of every severity is held, so no number of warnings displaces an error: sixty warnings then one
    /// error hold all sixty-one, the first error is the one met, and the counts by severity, code and file are over all
    /// sixty-one - none left out, and the document says no left out.
    /// </summary>
    [Fact]
    public void AnErrorIsNeverDisplacedByWarnings_AndEveryDiagnosticIsHeldAndCounted()
    {
        var warnings = Enumerable.Range(1, 60).Select(at => new Diagnostic("msbuild", "warning", "CS8618", $"field {at} is null", $"src/W{at % 3}.cs", at));
        var error = new Diagnostic("msbuild", "error", "CS0103", "The name 'x' does not exist", "src/E.cs", 4);

        var digest = ResultDigest.Of([.. warnings, error], [], []);

        Assert.Equal(61, digest.Diagnostics.Count);
        Assert.Equal(60, digest.Diagnostics.Count(diagnostic => diagnostic.Severity == "warning"));
        Assert.Same(digest.Diagnostics[^1], digest.First);
        Assert.Equal((1, 60, 0), (digest.Errors, digest.Warnings, digest.Notes));
        Assert.Equal([new Counted("CS8618", 60), new Counted("CS0103", 1)], digest.ByCode);
        Assert.Equal([new Counted("src/W1.cs", 20), new Counted("src/W2.cs", 20), new Counted("src/W0.cs", 20), new Counted("src/E.cs", 1)], digest.ByFile);
        Assert.Null(digest.Problem());

        var document = digest.Document();

        Assert.Equal("msbuild CS0103 src/E.cs(4): The name 'x' does not exist", document["first"]!.GetValue<string>());
        Assert.False(document.ContainsKey("leftOut"));
        Assert.Equal(61, document["diagnostics"]!.AsArray().Count);
        Assert.Equal(60, document["byCode"]![0]!["count"]!.GetValue<int>());
    }

    /// <summary>
    /// Five hundred failures and seventy unparsed lines are all held, every one counted by its outcome, in the order met;
    /// the document holds every one and says nothing left out; and a model is handed the root - the first said whole as f1,
    /// and one short row for every other item, its id by its kind and place (f2 to f500, u1 to u70), its kind and its one
    /// line - none left out, and nothing said left out.
    /// </summary>
    [Fact]
    public void FiveHundredFailures_AreAllHeld_AndAModelIsHandedARowForEach()
    {
        var failures = Enumerable.Range(1, 500).Select(at => new TestFailure("trx", $"T{at}", Outcome: at % 2 == 0 ? "failed" : "errored")).ToList();
        var unparsed = Enumerable.Range(1, 70).Select(at => $"error line {at}").ToList();

        var digest = ResultDigest.Of([], failures, unparsed);

        Assert.Equal(failures.Select(failure => failure.Id), digest.Failures.Select(failure => failure.Id));
        Assert.Equal(unparsed, digest.Unparsed);
        Assert.Equal((250, 250, 70), (digest.Failed, digest.Errored, digest.UnparsedCount));
        Assert.Equal((500, 70), (digest.Document()["failures"]!.AsArray().Count, digest.Document()["unparsed"]!.AsArray().Count));
        Assert.False(digest.Document().ContainsKey("leftOut"));

        var model = ResultDigest.Handed(digest, [], PhaseParsers.AsRead, LongLog).Digest!;

        Assert.Equal(
            [
                .. failures.Skip(1).Select((failure, at) => $"f{(at + 2).ToString(CultureInfo.InvariantCulture)} {failure.Outcome} trx {failure.Id}"),
                .. unparsed.Select((line, at) => $"u{(at + 1).ToString(CultureInfo.InvariantCulture)} unparsed {line}"),
            ],
            model["items"]!.AsArray().Select(row => $"{row!["id"]!.GetValue<string>()} {row["kind"]!.GetValue<string>()} {row["said"]!.GetValue<string>()}"));
        Assert.Equal(("f1", "T1"), (model["first"]!["item"]!.GetValue<string>(), model["first"]!["id"]!.GetValue<string>()));
        Assert.False(model.ContainsKey("leftOut"));
        Assert.Equal(["errored", "failed", "first", "items"], model.Select(member => member.Key).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// The root a model is handed is made in work linear in the items the digest holds: one row each, however many
    /// failures and unparsed lines it holds - never a walk of the items before each one - and weighed against a whole log
    /// that costs less, which then goes alone, in work linear in it too.
    /// </summary>
    [Fact]
    public void TheRootsWork_IsLinearInTheItems()
        => LinearWork.Holds(
            count =>
            {
                var digest = ResultDigest.Of(
                    [.. Enumerable.Range(1, count).Select(at => new Diagnostic("gcc", "error", null, $"error {at.ToString(CultureInfo.InvariantCulture)}", "a.c", at))],
                    [.. Enumerable.Range(1, count).Select(at => new TestFailure("trx", $"T{at.ToString(CultureInfo.InvariantCulture)}"))],
                    [.. Enumerable.Range(1, count).Select(at => $"line {at.ToString(CultureInfo.InvariantCulture)}")]);
                var tail = Enumerable.Range(1, count).Select(at => $"line {at.ToString(CultureInfo.InvariantCulture)}").ToList();
                var shortLog = WholeLog.OfText(string.Join("\n", tail), (_, line) => line);

                return () =>
                {
                    _ = ResultDigest.Handed(digest, [], PhaseParsers.AsRead, LongLog);
                    _ = ResultDigest.Handed(digest, tail, PhaseParsers.AsRead, log: null);
                    _ = ResultDigest.Handed(digest, tail, PhaseParsers.AsRead, shortLog);
                };
            },
            100);

    /// <summary>
    /// The first failure is the first the runner met whatever its outcome: a digest whose only failure timed out says it
    /// first - on the ledger's line and to a model - and a model is handed it once, never again among the failures after it.
    /// </summary>
    [Fact]
    public void TheFirstFailure_IsTheFirstMet_WhateverItsOutcome_AndSaidOnce()
    {
        var digest = ResultDigest.Of(
            [],
            [
                new TestFailure("ctest", "store_times_out", Message: "Test timeout", Outcome: "timedOut"),
                new TestFailure("ctest", "demo_test", Message: "exit 1"),
            ],
            []);

        Assert.Equal("ctest store_times_out timedOut: Test timeout", digest.FirstSaid());

        var model = ResultDigest.Handed(digest, [], PhaseParsers.AsRead, LongLog).Digest!;

        Assert.Equal(("store_times_out", "timedOut", "Test timeout"), (model["first"]!["id"]!.GetValue<string>(), model["first"]!["outcome"]!.GetValue<string>(), model["first"]!["message"]!.GetValue<string>()));
        Assert.Equal(["f2 ctest demo_test: exit 1"], model["items"]!.AsArray().Select(row => $"{row!["id"]!.GetValue<string>()} {row["said"]!.GetValue<string>()}"));
        Assert.Equal("f1", model["first"]!["item"]!.GetValue<string>());
    }

    /// <summary>
    /// A root says each fact once, in one member: a row whose kind is how its test failed says it in its line nowhere
    /// again, and the first problem's facts are each a member of their own, its message alone its line - never a line that
    /// says them all beside them. Red where a timed-out test's row said "timedOut" twice, or the first said its tool, code
    /// and place in its members and again in a line.
    /// </summary>
    [Fact]
    public void ARootSaysEachFactOnce_ItsRowsKindNeverAgainInItsLine()
    {
        var digest = ResultDigest.Of(
            [new Diagnostic("msbuild", "error", "CS1", "one\nmore", "a.cs", 1, Count: 2)],
            [new TestFailure("ctest", "slow", Message: "Test timeout", Outcome: "timedOut"), new TestFailure("ctest", "crash", Outcome: "crashed")],
            []);

        var model = ResultDigest.Handed(digest, [], PhaseParsers.AsRead, LongLog).Digest!;

        Assert.Equal(
            """{"kind":"diagnostic","tool":"msbuild","code":"CS1","severity":"error","file":"a.cs","line":1,"count":2,"message":"one","item":"d1"}""",
            model["first"]!.ToJsonString());
        Assert.Equal(
            ["""{"id":"f1","kind":"timedOut","said":"ctest slow: Test timeout"}""", """{"id":"f2","kind":"crashed","said":"ctest crash"}"""],
            model["items"]!.AsArray().Select(row => row!.ToJsonString()));
        Assert.Equal("msbuild CS1 a.cs(1): one (printed twice)", digest.FirstSaid());
    }

    /// <summary>
    /// A thrown error a stack parser names by its type and message is said once: its message is the failure's own where
    /// the failure holds none, and where the test's name is already that message it is not said again after it.
    /// </summary>
    [Fact]
    public void AThrownErrorNamedByItsMessage_IsSaidOnce()
    {
        var thrown = new ExceptionRecord("System.ArgumentException", "An item with the same key has already been added.", [], []);
        var named = ResultDigest.Of([], [new TestFailure("dotnet", "System.ArgumentException: An item with the same key has already been added.", Exception: thrown, Outcome: "errored")], []);
        var test = ResultDigest.Of([], [new TestFailure("trx", "Demo.Loads", Exception: thrown)], []);

        Assert.Equal("dotnet System.ArgumentException: An item with the same key has already been added. errored", named.FirstSaid());
        Assert.Equal("trx Demo.Loads: System.ArgumentException: An item with the same key has already been added.", test.FirstSaid());
    }

    /// <summary>
    /// A stack of any length is kept whole, every frame of it, where every record of the digest is kept - a diagnostic's
    /// chain, an exception's - in the record, in the document and read back from it, and said to a model frame by frame;
    /// no cut is made and none is said, as the log the stack came from holds every frame.
    /// </summary>
    [Fact]
    public void AStackOfAnyLength_IsKeptWhole_InTheRecordTheDocumentAndToAModel()
    {
        IReadOnlyList<StackFrame> frames = [.. Enumerable.Range(0, 200).Select(at => new StackFrame($"at Frame{at.ToString(CultureInfo.InvariantCulture)}()", InTree: true))];
        var digest = ResultDigest.Of(
            [new Diagnostic("gcc", "error", null, "deep", Stack: frames)],
            [new TestFailure("dotnet", "Thrown", Exception: new ExceptionRecord("System.Exception", "boom", frames, []))],
            []);
        var document = digest.Document();
        var read = ResultDigest.Read(document)!;

        Assert.Equal(frames, digest.First!.Stack);
        Assert.Equal(frames, digest.Failures[0].Exception!.Stack);
        Assert.Equal((200, 200), (document["diagnostics"]![0]!["stack"]!.AsArray().Count, document["failures"]![0]!["exception"]!["stack"]!.AsArray().Count));
        Assert.Equal((false, false), (document["diagnostics"]![0]!.AsObject().ContainsKey("stackCut"), document["failures"]![0]!["exception"]!.AsObject().ContainsKey("stackCut")));
        Assert.Equal(frames.Select(frame => frame.Text), read.Diagnostics[0].Stack.Select(frame => frame.Text));
        Assert.Equal(frames.Select(frame => frame.Text), read.Failures[0].Exception!.Stack.Select(frame => frame.Text));

        var rendered = ResultDigest.Handed(digest, [], PhaseParsers.AsRead, LongLog).Digest!["first"]!["stack"]!.AsArray().Select(line => line!.GetValue<string>());

        Assert.Equal(frames.Select(frame => frame.Text), rendered);
    }

    /// <summary>
    /// A cause chain of any depth is kept as level rows: the error itself level 0, each cause a flat row after the one it
    /// caused, carrying its level, its type, its message and its own frames - fifty causes are fifty rows, written so in the
    /// document with no row holding another, so the document is no deeper for fifty causes than for one, read back whole,
    /// and each said to a model under its error.
    /// </summary>
    [Fact]
    public void ACauseChainOfAnyDepth_IsKeptAsLevelRows_WrittenFlatAndReadBackWhole()
    {
        var chain = Chain(50);
        var digest = ResultDigest.Of([], [new TestFailure("jvm", "Chained", Exception: chain)], []);
        var held = digest.Failures[0].Exception!;

        Assert.Equal(
            Enumerable.Range(1, 50).Select(level => (level, $"Cause{level.ToString(CultureInfo.InvariantCulture)}", $"at C{level.ToString(CultureInfo.InvariantCulture)}()")),
            held.Causes.Select(cause => (cause.Level, cause.Type, cause.Stack.Single().Text)));
        Assert.Null(held.Problem());

        var document = digest.Document();
        var rows = document["failures"]![0]!["exception"]!["causes"]!.AsArray();

        Assert.Equal(
            Enumerable.Range(1, 50).Select(level => $"{level.ToString(CultureInfo.InvariantCulture)} Cause{level.ToString(CultureInfo.InvariantCulture)} cause {level.ToString(CultureInfo.InvariantCulture)} 1"),
            rows.Select(row => $"{row!["level"]!.GetValue<int>().ToString(CultureInfo.InvariantCulture)} {row["type"]!.GetValue<string>()} {row["message"]!.GetValue<string>()} {row["stack"]!.AsArray().Count.ToString(CultureInfo.InvariantCulture)}"));

        // No row holds another: the document's depth is the same for one cause as for fifty.
        Assert.All(rows, row => Assert.Equal(["level", "type", "message", "stack"], row!.AsObject().Select(member => member.Key)));
        Assert.Equal(DepthOf(ResultDigest.Of([], [new TestFailure("jvm", "Chained", Exception: Chain(1))], []).Document()), DepthOf(document));

        var read = ResultDigest.Read(document)!.Failures[0].Exception!;

        Assert.Equal(
            held.Levels().Select(level => (level.Type, level.Message, level.Stack.Single().Text)),
            read.Levels().Select(level => (level.Type, level.Message, level.Stack.Single().Text)));
        Assert.Equal(Enumerable.Range(1, 50), read.Causes.Select(cause => cause.Level));
        Assert.Equal(document.ToJsonString(), ResultDigest.Read(document)!.Document().ToJsonString());

        var rendered = ResultDigest.Handed(digest, [], PhaseParsers.AsRead, LongLog).Digest!["first"]!["stack"]!.AsArray().Select(line => line!.GetValue<string>());

        Assert.Equal(
            ["at C0()", .. Enumerable.Range(1, 50).SelectMany(level => new[] { $"caused by Cause{level.ToString(CultureInfo.InvariantCulture)}: cause {level.ToString(CultureInfo.InvariantCulture)}", $"at C{level.ToString(CultureInfo.InvariantCulture)}()" })],
            rendered);
    }

    /// <summary>
    /// An item's detail, asked by the id its root's row gave, is the item whole as the digest's document holds it - a
    /// failure's thrown error of fifty causes every level row and every frame, a diagnostic's every member, a line no
    /// parser held its line - its id and kind first; an id the digest holds no item of, or no item's id at all, is none.
    /// </summary>
    [Fact]
    public void AnItemsDetail_IsTheItemWhole_AChainOfFiftyEveryRow()
    {
        var digest = ResultDigest.Of(
            [new Diagnostic("gcc", "warning", "-Wunused", "unused x", "a.c", 3)],
            [new TestFailure("trx", "Ok"), new TestFailure("jvm", "Chained", Exception: Chain(50), Outcome: "errored")],
            ["error: stray"]);
        var document = digest.Document();

        var chained = digest.Item("f2")!;

        Assert.Equal(["item", "kind"], chained.Select(member => member.Key).Take(2));
        Assert.Equal(("f2", "errored", "Chained"), (chained["item"]!.GetValue<string>(), chained["kind"]!.GetValue<string>(), chained["id"]!.GetValue<string>()));
        Assert.Equal(Enumerable.Range(1, 50), chained["exception"]!["causes"]!.AsArray().Select(row => row!["level"]!.GetValue<int>()));
        chained.Remove("item");
        chained.Remove("kind");
        Assert.Equal(document["failures"]![1]!.ToJsonString(), chained.ToJsonString());

        var warning = digest.Item("d1")!;

        warning.Remove("item");
        warning.Remove("kind");
        Assert.Equal(document["diagnostics"]![0]!.ToJsonString(), warning.ToJsonString());
        Assert.Equal("""{"item":"u1","kind":"unparsed","line":"error: stray"}""", digest.Item("u1")!.ToJsonString());

        foreach (var none in new[] { "f3", "d2", "u2", "f0", "f01", "x1", "f", "F1", "f1 ", "f99999999999" })
        {
            Assert.Null(digest.Item(none));
        }
    }

    /// <summary>
    /// A thrown error is written by one writer wherever a record keeps it: a step attempt's exception, written as the
    /// engine's records are, is the digest's own shape - "causes" only where there are any, none at all for an error that
    /// names none, each cause a level row where it names some - and is read back whole, a record whose levels tell no chain
    /// refused as it is read.
    /// </summary>
    [Fact]
    public void AStepAttemptsException_IsWrittenByTheDigestsOneWriter_ItsCausesOnlyWhereAny()
    {
        var alone = new ExceptionRecord("InvalidOperationException", "the node has a parent", [new StackFrame("at Rows.Keep()", File: "src/Rows.cs", Line: 12)], []);
        var written = JsonSerializer.SerializeToNode(new FlowStepAttempt(1, Exception: alone), JsonStateFile.Options)!["exception"]!;

        Assert.Equal(
            """{"type":"InvalidOperationException","message":"the node has a parent","stack":[{"text":"at Rows.Keep()","file":"src/Rows.cs","line":12,"column":null,"module":null,"symbol":null,"kind":"call","inTree":false}]}""",
            written.ToJsonString());

        var chained = Chain(2);
        var attempt = JsonSerializer.SerializeToNode(new FlowStepAttempt(1, Exception: chained), JsonStateFile.Options)!;
        var digest = ResultDigest.Of([], [new TestFailure("jvm", "Chained", Exception: chained)], []).Document()["failures"]![0]!["exception"]!;

        Assert.Equal(digest.ToJsonString(), attempt["exception"]!.ToJsonString());
        Assert.Equal([1, 2], attempt["exception"]!["causes"]!.AsArray().Select(row => row!["level"]!.GetValue<int>()));

        var read = JsonSerializer.Deserialize<FlowStepAttempt>(attempt.ToJsonString(), JsonStateFile.Options)!.Exception!;

        Assert.Equal(
            chained.Levels().Select(level => (level.Type, level.Message, level.Stack.Single().Text)),
            read.Levels().Select(level => (level.Type, level.Message, level.Stack.Single().Text)));
        Assert.Equal([1, 2], read.Causes.Select(cause => cause.Level));

        // Read as a digest reads it: a record whose levels tell no chain is refused as it is read.
        var skipping = """{"n":1,"exception":{"type":"T","message":"m","stack":[],"causes":[{"level":2,"type":"T","message":"m","stack":[]}]}}""";

        Assert.Equal(
            "a cause at level 2 follows a row at level 0, where a cause stands at level 1 or more and at most one below the row before it",
            Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<FlowStepAttempt>(skipping, JsonStateFile.Options)).Message);
    }

    /// <summary>
    /// A cause chain's work is linear in its depth: kept by the digest, checked, written as rows and read back, each cause
    /// a constant number of steps however deep the chain goes - never a walk of the causes below each one.
    /// </summary>
    [Fact]
    public void ACauseChainsWork_IsLinearInItsDepth()
        => LinearWork.Holds(
            depth =>
            {
                var chain = Chain(depth);

                return () =>
                {
                    var digest = ResultDigest.Of([], [new TestFailure("jvm", "Chained", Exception: chain)], []);
                    var read = ResultDigest.Read(digest.Document())!;

                    Assert.Equal(depth, read.Failures[0].Exception!.Causes.Count);
                };
            },
            50,
            "steps to keep, check, write and read a cause chain");

    /// <summary>
    /// A record's levels tell a chain: an aggregate's many causes side by side at one level, and a cause a level below the
    /// one before it, are; a cause at level 0, or one that skips a level, is not, and says so - a cause's level checked
    /// against the row before it, never a count of rows.
    /// </summary>
    [Fact]
    public void ARecordsCauseLevels_TellAChain_ACauseThatSkipsALevelSaysItsProblem()
    {
        var siblings = new ExceptionRecord("System.AggregateException", "many", [], [.. Enumerable.Range(0, 20).Select(at => new ExceptionCause(1, "Inner", $"inner {at.ToString(CultureInfo.InvariantCulture)}", []))]);
        var stepping = new ExceptionRecord("Outer", "outer", [], [new ExceptionCause(1, "A", "a", []), new ExceptionCause(2, "B", "b", []), new ExceptionCause(1, "C", "c", []), new ExceptionCause(2, "D", "d", [])]);

        Assert.Null(siblings.Problem());
        Assert.Null(stepping.Problem());
        Assert.Equal(
            "a cause at level 3 follows a row at level 1, where a cause stands at level 1 or more and at most one below the row before it",
            (stepping with { Causes = [new ExceptionCause(1, "A", "a", []), new ExceptionCause(3, "B", "b", [])] }).Problem());
        Assert.Equal(
            "a cause at level 0 follows a row at level 0, where a cause stands at level 1 or more and at most one below the row before it",
            (stepping with { Causes = [new ExceptionCause(0, "A", "a", [])] }).Problem());
        Assert.Equal("an exception names no type", (stepping with { Causes = [new ExceptionCause(1, " ", "a", [])] }).Problem());
    }

    /// <summary>
    /// The engine's own error is kept as the runtime gave it, as level rows: each inner exception a row after the one it
    /// caused, an aggregate's every one side by side at one level, a chain fifty deep as fifty rows; the stack's frames with
    /// the file and line the runtime printed.
    /// </summary>
    [Fact]
    public void TheEnginesOwnError_IsKeptAsLevelRows_ItsFramesPlaced()
    {
        Exception thrown;

        try
        {
            Throws();
            return;
        }
        catch (InvalidOperationException ex)
        {
            thrown = ex;
        }

        var record = ExceptionRecord.Of(thrown);

        Assert.Equal(("System.InvalidOperationException", "outer"), (record.Type, record.Message));
        Assert.Equal(
            [(1, "System.AggregateException"), (2, "System.ArgumentException"), (2, "System.FormatException")],
            record.Causes.Select(cause => (cause.Level, cause.Type)));
        Assert.Contains(record.Stack, frame => frame.Symbol is { } symbol && symbol.Contains(nameof(Throws), StringComparison.Ordinal));
        Assert.All(record.Stack.Where(frame => frame.File is not null), frame => Assert.NotNull(frame.Line));

        Exception deep = new FormatException("cause 50");

        for (var level = 49; level >= 0; level--)
        {
            deep = new InvalidOperationException(level == 0 ? "the error" : $"cause {level.ToString(CultureInfo.InvariantCulture)}", deep);
        }

        var deepRecord = ExceptionRecord.Of(deep);

        Assert.Equal(
            Enumerable.Range(1, 50).Select(level => (level, $"cause {level.ToString(CultureInfo.InvariantCulture)}")),
            deepRecord.Causes.Select(cause => (cause.Level, cause.Message)));
        Assert.Null(deepRecord.Problem());
    }

    /// <summary>A chain of <paramref name="depth"/> causes below its error, each a level below the one before it, each with a frame of its own.</summary>
    private static ExceptionRecord Chain(int depth)
        => ExceptionRecord.Chained([("Error", "the error", [new StackFrame("at C0()")]), .. Enumerable.Range(1, depth).Select(level => ($"Cause{level.ToString(CultureInfo.InvariantCulture)}", $"cause {level.ToString(CultureInfo.InvariantCulture)}", (IReadOnlyList<StackFrame>)new[] { new StackFrame($"at C{level.ToString(CultureInfo.InvariantCulture)}()") }))]);

    /// <summary>How deep <paramref name="node"/> nests: 1 for a value, one more for each object or list around it - counted on a stack of its own.</summary>
    private static int DepthOf(JsonNode? node)
    {
        var deepest = 0;
        var waiting = new Stack<(JsonNode? Node, int Depth)>([(node, 1)]);

        while (waiting.TryPop(out var next))
        {
            deepest = Math.Max(deepest, next.Depth);

            IEnumerable<JsonNode?> inner = next.Node switch
            {
                JsonObject members => members.Select(member => member.Value),
                JsonArray items => items,
                _ => [],
            };

            foreach (var child in inner)
            {
                waiting.Push((child, next.Depth + 1));
            }
        }

        return deepest;
    }

    /// <summary>Throws an error wrapping an aggregate of two, as an engine's step might.</summary>
    private static void Throws()
    {
        try
        {
            throw new AggregateException("both", new ArgumentException("one"), new FormatException("two"));
        }
        catch (AggregateException inner)
        {
            throw new InvalidOperationException("outer", inner);
        }
    }

    /// <summary>
    /// A finding that is not one a digest holds - a severity, an outcome or a line no tool means - is said among the
    /// unparsed lines with why, never held as typed and never dropped unsaid.
    /// </summary>
    [Fact]
    public void AFindingNoDigestHolds_IsSaidWithWhy_NeverHeldNorDropped()
    {
        var digest = ResultDigest.Of(
            [new Diagnostic("mytool", "ERROR", null, "it broke"), new Diagnostic("gcc", "error", null, "at a timestamp", "12", 0)],
            [new TestFailure("ctest", "lost", Outcome: "vanished")],
            []);

        Assert.False(digest.HoldsAFinding);
        Assert.Equal(
            [
                "mytool: it broke - not held, for 'ERROR' is not a severity a diagnostic has",
                "gcc: at a timestamp - not held, for a diagnostic names line 0",
                "ctest lost: not held, for 'vanished' is not an outcome a failure has",
            ],
            digest.Unparsed);
    }

    /// <summary>
    /// Every place is read against the tree once - a diagnostic's file and its project's, each frame's, a failure's: a file
    /// the tree holds is in it, named relative to its root - a rooted one
    /// in either slash and any case of the root's own form, a relative one read from where the tool ran, a file URI -
    /// while a bare name the tree has no file of, a frame naming no file, a runtime's own module and a path elsewhere are
    /// in no tree and stay as written; a failure's place is then the top frame the tree holds, and the counts by file are
    /// the tree's. Read by the paths' own text and the file system's answer, so it holds the same on every machine.
    /// </summary>
    [Fact]
    public void EveryPlace_IsReadAgainstTheTreeOnce_InTheTreeWhereTheTreeHoldsItsFile()
    {
        const string Root = @"D:\work\tree";
        var files = new Holding(Path.Combine(Root, "src/a.cs"), Path.Combine(Root, "src/Engine.cs"), Path.Combine(Root, "include/h.h"), Path.Combine(Root, "src/App.csproj"));
        var stack = new List<StackFrame>
        {
            new("at System.Collections.Generic.Dictionary.Insert()"),
            new("at Thread.run(Thread.java:829)", "Thread.java", 829),
            new("at node:internal/process/task_queues:95", "node:internal/process/task_queues", 95),
            new("at App.Engine.Run() in d:/WORK/Tree/src/Engine.cs:line 42", "d:/WORK/Tree/src/Engine.cs", 42),
            new("at App.Tests.Run() in D:\\elsewhere\\Tests.cs:line 7", @"D:\elsewhere\Tests.cs", 7),
        };
        var digest = ResultDigest.Of(
            [
                new Diagnostic("gcc", "error", null, "jammed", "../../include/h.h", 3, Project: @"D:\work\tree\src\App.csproj", Stack: [new StackFrame("In file included from file:///D:/work/tree/src/a.cs:2", "file:///D:/work/tree/src/a.cs", 2, Kind: "include")]),
            ],
            [new TestFailure("dotnet", "Engine", Exception: new ExceptionRecord("System.Exception", "boom", stack, []), File: "D:/elsewhere/Tests.cs", Line: 1)],
            []);

        var marked = digest.WithInTree(new DigestTree(Root, @"D:\work\tree\build\x64", files));

        var diagnostic = marked.Diagnostics[0];

        Assert.Equal(("include/h.h", "src/App.csproj", "src/a.cs", true), (diagnostic.File, diagnostic.Project, diagnostic.Stack[0].File, diagnostic.Stack[0].InTree));
        Assert.Equal(
            [
                ((string?)null, false),
                ("Thread.java", false),
                ("node:internal/process/task_queues", false),
                ("src/Engine.cs", true),
                (@"D:\elsewhere\Tests.cs", false),
            ],
            marked.Failures[0].Exception!.Stack.Select(frame => (frame.File, frame.InTree)));
        Assert.Equal(("src/Engine.cs", (int?)42), (marked.Failures[0].File, marked.Failures[0].Line));
        Assert.Equal([new Counted("include/h.h", 1)], marked.ByFile);
    }

    /// <summary>A failure whose stack the tree holds no frame of keeps the place its runner named apart, read against the tree as every place is.</summary>
    [Fact]
    public void AFailureWithNoFrameInTheTree_KeepsThePlaceItsRunnerNamed()
    {
        const string Root = "/home/u/tree";
        var marked = ResultDigest.Of(
            [],
            [new TestFailure("dart", "charge test", File: "file:///home/u/tree/test/charge_test.dart", Line: 7, Stack: [new StackFrame("#0 expect (package:test_api/expect.dart:3)", "package:test_api/expect.dart", 3)])],
            [])
            .WithInTree(new DigestTree(Root, null, new Holding(Path.Combine(Root, "test/charge_test.dart"))));

        Assert.Equal(("test/charge_test.dart", (int?)7), (marked.Failures[0].File, marked.Failures[0].Line));
    }

    /// <summary>
    /// What is gathered through a mask - a results file's text, which no log's mask saw - is masked as it is gathered:
    /// each message, expected and actual, each test's id, each frame's line, each exception's message down its causes,
    /// each unparsed line - by the one rule, whichever reader made it - and gathered into the gathering the view is of.
    /// </summary>
    [Fact]
    public void WhatIsGatheredThroughAMask_IsMaskedAsItIsGathered_EveryTextItHolds()
    {
        const string Secret = "sk-secret-one";
        var frame = new StackFrame($"at Login({Secret})");
        var gathering = new ResultDigest.Gathering();
        var masking = gathering.Through(new Masking(Secret));

        masking.Add(new Diagnostic("csc", "error", "CS1", $"key {Secret} leaked", Stack: [frame]));
        masking.Add(new TestFailure("trx", $"Login({Secret})", Message: $"saw {Secret}", Expected: Secret, Actual: Secret, Stack: [frame]));
        masking.Add(new TestFailure("dotnet", "Thrown", Exception: new ExceptionRecord("E", $"outer {Secret}", [frame], [new ExceptionCause(1, "I", $"inner {Secret}", [frame])])));
        masking.Unparsed($"line {Secret}");

        var masked = gathering.Digest().Document().ToJsonString();

        Assert.Same(gathering, gathering.Through(null));
        Assert.DoesNotContain(Secret, masked, StringComparison.Ordinal);
        Assert.Equal(13, masked.Split("***").Length - 1);
        Assert.Equal(masked, masking.Digest().Document().ToJsonString());
    }

    /// <summary>
    /// What a red entry hands a model says every line once: where the digest holds an error or a failure and the log is
    /// one read away, it says the lines no parser held and no raw line goes beside it; where it holds warnings alone, the
    /// phase's tail goes whole - the line saying why the phase failed is in no warning - and the digest says those lines no
    /// parser held the tail does not, each tail line read as the digest's were answering for one; where there is no
    /// digest, the tail alone.
    /// </summary>
    [Fact]
    public void WhatARedEntryHandsAModel_SaysEveryLineOnce()
    {
        IReadOnlyList<string> tail = ["warning: unused x", "\u001b[31merror: odd\u001b[0m", "Killed"];
        var warnings = ResultDigest.Of([new Diagnostic("gcc", "warning", null, "unused x")], [], ["error: early", "error: odd"]);
        var errors = ResultDigest.Of([new Diagnostic("gcc", "error", null, "x undeclared")], [], ["error: odd"]);
        var failed = ResultDigest.Of([], [new TestFailure("ctest", "t")], ["error: odd"]);

        var beside = ResultDigest.Handed(warnings, tail, PhaseParsers.AsRead, LongLog);

        Assert.Same(tail, beside.Lines);
        Assert.Equal(["u1 error: early"], Unparsed(beside.Digest!));

        foreach (var holding in new[] { errors, failed })
        {
            var handed = ResultDigest.Handed(holding, tail, PhaseParsers.AsRead, LongLog);

            Assert.Empty(handed.Lines);
            Assert.Equal(["u1 error: odd"], Unparsed(handed.Digest!));
        }

        var none = ResultDigest.Handed(null, tail, PhaseParsers.AsRead, LongLog);

        Assert.Null(none.Digest);
        Assert.Same(tail, none.Lines);
    }

    /// <summary>The root's rows of lines no parser held, each as its id and its line.</summary>
    private static IEnumerable<string> Unparsed(System.Text.Json.Nodes.JsonObject root)
        => root["items"]!.AsArray()
            .Where(row => row!["kind"]!.GetValue<string>() == ResultDigest.ItemIds.UnparsedKind)
            .Select(row => $"{row!["id"]!.GetValue<string>()} {row["said"]!.GetValue<string>()}");

    /// <summary>
    /// Where no log of the phase is on this machine to read - a host's that could not be brought back - nothing the phase
    /// printed is out of a model's reach: a digest holding an error or a failure goes with the phase's tail whole beside
    /// it, as one holding warnings alone does, and says only those lines no parser held the tail does not - every line
    /// once still. Handed the digest alone, the line that said why the test failed, which no parser typed, was in nothing
    /// a model could read.
    /// </summary>
    [Fact]
    public void WhereNoLogIsHere_ARedEntryHandsTheTailBesideADigestHoldingAProblem()
    {
        IReadOnlyList<string> tail = ["Start 3: folds_duplicates", "check.c:9: expected 2 records, found 3", "\u001b[31merror: odd\u001b[0m"];
        var failed = ResultDigest.Of([], [new TestFailure("ctest", "folds_duplicates")], ["error: early", "error: odd"]);

        var handed = ResultDigest.Handed(failed, tail, PhaseParsers.AsRead, log: null);

        Assert.Same(tail, handed.Lines);
        Assert.Equal(["u1 error: early"], Unparsed(handed.Digest!));
        Assert.Equal(["kind", "framework", "id", "outcome", "count", "item"], handed.Digest!["first"]!.AsObject().Select(member => member.Key));
    }

    /// <summary>
    /// What a red entry hands a model never costs more than the log it stands for: where the root beside the tail - or the
    /// root alone - would cost more than the whole log said line by line, the whole log goes alone, every line of it once,
    /// and no digest; where the log costs more, its lines are never read and the root goes as it would. Red where the root
    /// went beside a short log's whole tail, a model paying for each warning twice and the counts on top.
    /// </summary>
    [Fact]
    public void ARedEntry_HandsTheWholeLogAlone_WhereTheRootWouldCostMore()
    {
        IReadOnlyList<string> tail = ["warning: unused x", "warning: unused y", "make: *** [all] Error 1"];
        var warnings = ResultDigest.Of([new Diagnostic("gcc", "warning", null, "unused x") { Log = (1, 1) }, new Diagnostic("gcc", "warning", null, "unused y") { Log = (2, 2) }], [], []);
        var errors = ResultDigest.Of([new Diagnostic("gcc", "error", null, "x undeclared") { Log = (1, 1) }], [], []);
        var shortLog = WholeLog.OfText(string.Join("\n", tail), (_, line) => line);
        var oneLine = WholeLog.OfText("x.c:1: error: x undeclared", (_, line) => line);

        var whole = ResultDigest.Handed(warnings, tail, PhaseParsers.AsRead, shortLog);
        var alone = ResultDigest.Handed(errors, [], PhaseParsers.AsRead, oneLine);
        var beside = ResultDigest.Handed(warnings, tail, PhaseParsers.AsRead, LongLog);

        Assert.Null(whole.Digest);
        Assert.Equal(tail, whole.Lines);
        Assert.Null(alone.Digest);
        Assert.Equal(["x.c:1: error: x undeclared"], alone.Lines);
        Assert.Same(tail, beside.Lines);
        Assert.Equal(2, beside.Digest!["warnings"]!.GetValue<int>());
    }

    /// <summary>
    /// A log whose lines do not read as they are weighed against the root is as one not here: the root goes with the tail whole
    /// beside it, as it would of a phase whose log could not be brought back, and nothing is raised - a log that does not read
    /// is no failure of whatever hands the entry. Red where the read's failure ends the entry's making (ResultDigest.Handed).
    /// </summary>
    [Fact]
    public void ALogWhoseLinesDoNotRead_IsHandedAsOneNotHere_TheRootBesideTheTail()
    {
        IReadOnlyList<string> tail = ["x.c:1: error: x undeclared"];
        var errors = ResultDigest.Of([new Diagnostic("gcc", "error", null, "x undeclared") { Log = (1, 1) }], [], []);
        var denied = new WholeLog(1, () => throw new UnauthorizedAccessException("Access to the path 'x.build.log' is denied."), static () => { });

        var handed = ResultDigest.Handed(errors, tail, PhaseParsers.AsRead, denied);

        Assert.Same(tail, handed.Lines);
        Assert.Equal(ResultDigest.Handed(errors, tail, PhaseParsers.AsRead, log: null).Digest!.ToJsonString(), handed.Digest!.ToJsonString());

        // A log that cannot even be looked at is none at hand, never a failure raised to whoever names it.
        using var temp = new TempDirectory();
        var log = temp.WriteFile("x.build.log", "x.c:1: error: x undeclared\n");

        Assert.Null(WholeLog.Of(new UnlookedAt(new PhysicalFileSystem(FilePermissionsFactory.Create()), log), log));
        Assert.Equal(27, WholeLog.Of(new PhysicalFileSystem(FilePermissionsFactory.Create()), log)!.Bytes);
    }

    /// <summary>
    /// A log that is there but does not open - this user may not read it - is a log at hand all the same, its size told, so
    /// whatever names it names it; where the root would go alone, the rest of the log's lines read from it, the log is opened
    /// first and read nothing of, and one that does not open is handed as one not here: the root with the last lines beside it,
    /// as a log whose lines do not read is, never the root alone beside a log no reader can open - of a digest that holds an
    /// item of another source too, whose root goes whatever the log costs. A log that opens has the root go alone. Red where a
    /// log that does not open is taken as none at hand (WholeLog.Of), or the root goes alone beside it unopened
    /// (ResultDigest.Handed).
    /// </summary>
    [Fact]
    public void ALogSeenThatDoesNotOpen_IsAtHandAllTheSame_AndHandedAsOneNotHere_WhereTheRootWouldGoAlone()
    {
        using var temp = new TempDirectory();
        var log = temp.WriteFile("x.build.log", new string('x', 4096) + "\nx.c:1: error: x undeclared\n");
        IReadOnlyList<string> tail = ["x.c:1: error: x undeclared"];
        var errors = ResultDigest.Of([new Diagnostic("gcc", "error", null, "x undeclared") { Log = (2, 2) }], [], []);
        var filed = PhaseDigest.Of(PhaseOutput.Of("x.c:1: error: x undeclared"), 1, PhaseParsers.ForRun(new HarnessConfig(), new RunnerConfig()), new DigestTree(Path.GetFullPath("tree"), null, new Holding()), gathering =>
        {
            gathering.Add(new TestFailure("junit", "parses_input", Message: "expected 1"));
            return true;
        })!;
        var whole = WholeLog.Of(new Held(new PhysicalFileSystem(FilePermissionsFactory.Create()), log, denied: true), log)!;

        Assert.Equal(new FileInfo(log).Length, whole.Bytes);
        Assert.True(filed.BeyondItsLog);

        foreach (var digest in (ResultDigest[])[errors, filed])
        {
            var handed = ResultDigest.Handed(digest, tail, PhaseParsers.AsRead, whole);

            Assert.Same(tail, handed.Lines);
            Assert.Equal(ResultDigest.Handed(digest, tail, PhaseParsers.AsRead, log: null).Digest!.ToJsonString(), handed.Digest!.ToJsonString());
        }

        Assert.Empty(ResultDigest.Handed(errors, tail, PhaseParsers.AsRead, WholeLog.Of(new PhysicalFileSystem(FilePermissionsFactory.Create()), log)).Lines);
    }

    /// <summary>
    /// A digest says how far of its log it says: to the last line anything it holds was printed on, an error a build prints again
    /// as it ends among them, though the error is one and stands where it was met first. A host's is read back with it.
    /// </summary>
    [Fact]
    public void ADigest_SaysTheLastLineOfItsLogItSays_AThingPrintedAgainAmongThem()
    {
        var output = PhaseOutput.Of("building\nx.c:1: error: x undeclared\nfailed\nx.c:1: error: x undeclared\n1 error\n");
        var digest = PhaseDigest.Of(output, 1, [ResultParsers.Of("gcc")!], new DigestTree(Path.GetFullPath("tree"), null, new Holding()), _ => false)!;

        Assert.Equal((2, 2), Assert.Single(digest.Diagnostics).Log);
        Assert.Equal((4, 4), (digest.SaidTo, ResultDigest.Read(digest.Document())!.SaidTo));
    }

    /// <summary>
    /// A failure a runner prints once more in its summary, which its reading says once, is said as far as there: what a leg's
    /// text shows after it is no line of it. MSBuild's summary is held by its stored output (<see cref="ResultFixturesTests"/>).
    /// </summary>
    [Fact]
    public void AFailureItsRunnersSummarySaysAgain_IsSaidAsFarAsThere()
    {
        const string failed = "FAIL src/store.test.js\n  \u25cf Store \u203a loads\n\n    Expected: 1\n    Received: 2\n\n";
        var output = PhaseOutput.Of($"{failed}Summary of all failing tests\n{failed}Tests:       1 failed, 1 total\n");
        var digest = PhaseDigest.Of(output, 1, [ResultParsers.Of("jest")!], new DigestTree(Path.GetFullPath("tree"), null, new Holding()), _ => false)!;

        Assert.Equal((2, 5), Assert.Single(digest.Failures).Log);
        Assert.Equal(12, digest.SaidTo);
    }

    /// <summary>A failure the log alone says, of a test a results file that names others does not, is held nowhere: the digest says no line of it, in no printing.</summary>
    [Fact]
    public void AFailureOfTheLogTheResultsFileDoesNotName_IsNoLineTheDigestSays()
    {
        var log = new PhaseFindings([], [new TestFailure("xunit", "held", Log: (2, 3)), new TestFailure("xunit", "dropped", Log: (8, 9))]) { Again = [new PrintedAgain(5, "held"), new PrintedAgain(12, "dropped")] };

        Assert.Equal(5, Digest(filed: true).SaidTo);
        Assert.Equal(12, Digest(filed: false).SaidTo);

        ResultDigest Digest(bool filed)
        {
            var gathering = new ResultDigest.Gathering();

            if (filed)
            {
                gathering.Add(new TestFailure("junit", "held"));
            }

            gathering.Beside(log, file => file);

            return gathering.Digest();
        }
    }

    /// <summary>
    /// A digest that holds what a results file gave is handed as its root whatever the log beside it costs, for the log holds
    /// no line of that item; it says so in its document, which a host's is read back from, so a leg a host ran is handed as
    /// one this machine ran; and one its log alone gave says nothing of it. Red where the log's cost alone decided
    /// (ResultDigest.Handed), where the files' findings were not marked (PhaseDigest) or where the mark was not read back.
    /// </summary>
    [Fact]
    public void ADigestHoldingWhatItsLogDoesNot_IsHandedAsItsRoot_HoweverShortTheLog()
    {
        var output = PhaseOutput.Of("x.c:1: error: x undeclared");
        var tree = new DigestTree(Path.GetFullPath("tree"), null, new Holding());
        var parsers = PhaseParsers.ForRun(new HarnessConfig(), new RunnerConfig());
        var shortLog = WholeLog.OfText("x.c:1: error: x undeclared", (_, line) => line);

        var filed = PhaseDigest.Of(output, 1, parsers, tree, gathering =>
        {
            gathering.Add(new TestFailure("junit", "parses_input", Message: "expected 1"));
            return true;
        })!;
        var unfiled = PhaseDigest.Of(output, 1, parsers, tree, _ => false)!;
        var read = ResultDigest.Read(filed.Document())!;

        Assert.Equal((true, true, false), (filed.BeyondItsLog, read.BeyondItsLog, unfiled.BeyondItsLog));
        Assert.False(unfiled.Document().ContainsKey("beyondItsLog"));

        foreach (var digest in (ResultDigest[])[filed, read])
        {
            var handed = ResultDigest.Handed(digest, [], PhaseParsers.AsRead, shortLog);

            Assert.Empty(handed.Lines);
            Assert.Equal(1, handed.Digest!["failed"]!.GetValue<int>());
        }
    }

    /// <summary>
    /// A log in hand is said line by line as its reader is given each line, by its number from 1 and its text; its bytes are
    /// the text's, so what is said of a log needs none of its lines read.
    /// </summary>
    [Fact]
    public void ALogInHand_IsSaidLineByLine_AndItsSizeIsItsTexts()
    {
        var log = WholeLog.OfText("a\r\nbé\nc", (number, line) => $"{number.ToString(CultureInfo.InvariantCulture)}:{line}");

        Assert.Equal(8, log.Bytes);
        Assert.Equal(["1:a", "2:bé", "3:c"], log.Lines());
    }

    /// <summary>
    /// A phase's log is gathered beside what its results files gave, each finding once: a diagnostic the files hold - the
    /// same code at the same place, however each form wrote the path - is not said again, one they lack is; a failure of a
    /// test the files name is no second failure and gives the file's what it lacks, its range in the log among it; a
    /// failure of a test no file names that crashed - the test host's - is said, and one that merely failed is the files'
    /// test in the console's own words, said once; where the files name no failure, the log's every failure is said; and
    /// the log's unparsed lines are gathered after what the files said.
    /// </summary>
    [Fact]
    public void ALogsFindings_AreGatheredBesideTheFiles_EachOnce_WhatTheFilesLackAdded()
    {
        var gathering = new ResultDigest.Gathering();

        gathering.Add(new Diagnostic("Microsoft Visual C# Compiler", "error", "CS0103", "The name 'x' does not exist in the current context.", "d:/src/Program.cs", 12, 35));
        gathering.Add(new TestFailure("junit", "parses_input", Message: "SEGFAULT", Outcome: "crashed"));
        gathering.Add(new TestFailure("trx", "Demo.Tests.One", Message: "Assert.Equal() Failure", Log: null));
        gathering.Unparsed("results: 'b.xml' named no file");
        gathering.Unparsed("error: lost");

        gathering.Beside(
            new PhaseFindings(
                [
                    new Diagnostic("msbuild", "error", "CS0103", "The name 'x' does not exist in the current context", @"d:\src\Program.cs", 12, 35, Log: (3, 3)),
                    new Diagnostic("msbuild", "warning", "CS0219", "The variable 'y' is assigned but its value is never used", @"d:\src\Program.cs", 20, 13, Log: (4, 4)),
                ],
                [
                    new TestFailure("ctest", "parses_input", Message: "Exception: SegFault", File: "src/parse.c", Line: 9, Outcome: "crashed", Log: (7, 7)),
                    new TestFailure("dotnet", "test run", Message: "Test host process crashed : Stack overflow", Outcome: "crashed", Log: (9, 9)),
                    new TestFailure("dotnet", "Demo Tests One", Message: "Assert.Equal() Failure", Log: (11, 11)),
                ]),
            file => file.Replace('\\', '/'));

        var digest = gathering.Digest();

        Assert.Equal([("error", "Microsoft Visual C# Compiler"), ("warning", "msbuild")], digest.Diagnostics.Select(diagnostic => (diagnostic.Severity, diagnostic.Tool)));
        Assert.Equal((1, 1), (digest.Errors, digest.Warnings));
        Assert.Equal(
            [("parses_input", "SEGFAULT", "src/parse.c", (int?)9, ((int, int)?)(7, 7)), ("Demo.Tests.One", "Assert.Equal() Failure", null, null, null), ("test run", "Test host process crashed : Stack overflow", null, null, (9, 9))],
            digest.Failures.Select(failure => (failure.Id, failure.Message!, failure.File, failure.Line, failure.Log)));
        Assert.Equal((1, 2), (digest.Failed, digest.Crashed));
        Assert.Equal(["results: 'b.xml' named no file", "error: lost"], digest.Unparsed);
        Assert.Throws<InvalidOperationException>(() => gathering.Through(new Masking("x")).Beside(new PhaseFindings([], []), file => file));

        var unfiled = new ResultDigest.Gathering();

        unfiled.Unparsed("results: 'junit.xml' named no file");
        unfiled.Beside(new PhaseFindings([], [new TestFailure("ctest", "folds_duplicates", Log: (5, 5))]), file => file);

        Assert.Equal(["folds_duplicates"], unfiled.Digest().Failures.Select(failure => failure.Id));
    }

    /// <summary>
    /// A test a results file's case was said through - the first failure its own output printed, whose message and place
    /// the case took - is one the files named: the log's printing of that failure is no second failure, and gives the
    /// case its range in the log, so the lines the console printed of it are one read away. Two cases said through
    /// failures that print alike are each given the printing the log holds under their own test's output, whatever order
    /// the log printed them in; where the log says no test's output either lies in, neither is given a range, for nothing
    /// says whose each is - and neither is a second failure.
    /// </summary>
    [Fact]
    public void ATestACaseWasSaidThrough_IsOneTheFilesNamed_GivenItsPrintingsRangeInTheLog()
    {
        var printed = new TestFailure("gtest", "StoreTest.Loads", Message: "Expected equality", File: "test/store_test.cc", Line: 12);
        var log = new PhaseFindings([], [printed with { Log = (40, 46) }, printed with { Log = (60, 66) }]);

        IReadOnlyList<(string, (int, int)?)> Gathered(PhaseFindings beside)
        {
            var gathering = new ResultDigest.Gathering();

            gathering.Add(new TestFailure("junit", "unit_tests", Message: "Expected equality", File: "test/store_test.cc", Line: 12), printed);
            gathering.Add(new TestFailure("junit", "more_unit_tests", Message: "Expected equality", File: "test/store_test.cc", Line: 12), printed);
            gathering.Beside(beside, file => file);

            return [.. gathering.Digest().Failures.Select(failure => (failure.Id, failure.Log))];
        }

        // The log printed the second case's test first.
        Assert.Equal(
            [("unit_tests", (60, 66)), ("more_unit_tests", ((int, int)?)(40, 46))],
            Gathered(log with { Tests = [new PrintedTest("more_unit_tests", 39, 50), new PrintedTest("unit_tests", 59, 70)] }));
        Assert.Equal([("unit_tests", null), ("more_unit_tests", ((int, int)?)null)], Gathered(log));
    }

    /// <summary>
    /// A printing the log holds under the output of a test whose own output printed none of the failures a case read is no
    /// printing of theirs, however alike it prints: the case read from another test's output is given nothing of it, and
    /// it is matched as any other failure of the log is - to the file's failure of its own id, where a file names one.
    /// </summary>
    [Fact]
    public void APrintingUnderAnotherTestsOutput_IsNoPrintingOfTheFailuresACaseRead()
    {
        var gathering = new ResultDigest.Gathering();
        var printed = new TestFailure("gtest", "StoreTest.Loads", Message: "Expected equality", File: "test/store_test.cc", Line: 12);

        gathering.Add(new TestFailure("junit", "store_sqlite", Message: "Expected equality", File: "test/store_test.cc", Line: 12), printed);
        gathering.Add(new TestFailure("junit", "StoreTest.Loads", Message: "Expected equality"));
        gathering.Beside(new PhaseFindings([], [printed with { Log = (8, 11) }]) { Tests = [new PrintedTest("store_pg", 5, 24)] }, file => file);

        Assert.Equal(
            [("store_sqlite", null), ("StoreTest.Loads", ((int, int)?)(8, 11))],
            gathering.Digest().Failures.Select(failure => (failure.Id, failure.Log)));
    }

    /// <summary>
    /// A case said through none of its test's own output reads what the log printed under that test's output as that
    /// output: where it printed no failure, the first error there gives the case its place, never its message or a range;
    /// a failure there it is not said through is matched to a file's failure of its own id where a file names one plainly,
    /// and is never a second failure of that test; and where two such cases name one test, nothing says which of them the
    /// output is - neither is said through it, and every failure printed there is its own.
    /// </summary>
    [Fact]
    public void ACaseSaidThroughNone_ReadsWhatTheLogPrintedUnderItsTest_AsItsOutput()
    {
        var placed = new ResultDigest.Gathering();

        placed.Add(new TestFailure("junit", "builds_fixture", Message: "Failed"), null, saysOnlyHowItEnded: true);
        placed.Beside(
            new PhaseFindings([new Diagnostic("gcc", "error", null, "expected ';' before '}' token", "src/fixture.c", 3, 5, Log: (6, 6))], []) { Tests = [new PrintedTest("builds_fixture", 5, 9)] },
            file => file);

        var digest = placed.Digest();
        var one = Assert.Single(digest.Failures);
        var error = Assert.Single(digest.Diagnostics);

        Assert.Equal(("builds_fixture", "Failed", "src/fixture.c", (int?)3, ((int, int)?)null), (one.Id, one.Message, one.File, one.Line, one.Log));
        Assert.Equal(("src/fixture.c", (int?)3, ((int, int)?)(6, 6)), (error.File, error.Line, error.Log));

        var loads = new TestFailure("gtest", "StoreTest.Loads", Message: "connection refused", File: "test/store_test.cc", Line: 12, Log: (8, 11));
        var saves = new TestFailure("gtest", "StoreTest.Saves", Message: "connection reset", File: "test/store_test.cc", Line: 20, Log: (12, 15));
        var named = new ResultDigest.Gathering();

        named.Add(new TestFailure("junit", "store_pg", Message: "Failed"), null, saysOnlyHowItEnded: true);
        named.Add(new TestFailure("gtest-xml", "StoreTest.Saves", Message: "connection reset"));
        named.Beside(new PhaseFindings([], [loads, saves]) { Tests = [new PrintedTest("store_pg", 5, 24)] }, file => file);

        Assert.Equal(
            [("store_pg", "connection refused", ((int, int)?)(8, 11)), ("StoreTest.Saves", "connection reset", (12, 15))],
            named.Digest().Failures.Select(failure => (failure.Id, failure.Message!, failure.Log)));

        var twice = new ResultDigest.Gathering();

        twice.Add(new TestFailure("junit", "store_pg", Message: "Failed"), null, saysOnlyHowItEnded: true);
        twice.Add(new TestFailure("junit", "store_pg", Message: "Failed"), null, saysOnlyHowItEnded: true);
        twice.Beside(new PhaseFindings([], [loads]) { Tests = [new PrintedTest("store_pg", 5, 24)] }, file => file);

        Assert.Equal(
            [("store_pg", "Failed", null), ("store_pg", "Failed", null), ("StoreTest.Loads", "connection refused", ((int, int)?)(8, 11))],
            twice.Digest().Failures.Select(failure => (failure.Id, failure.Message!, failure.Log)));
    }

    /// <summary>
    /// The failure a results file's case is said through, of the failures its test printed: where the case says its
    /// program died in the test - it crashed or timed out - the last crash printed, the test its program died in; else, and
    /// where nothing printed crashed, the first; none where nothing was printed.
    /// </summary>
    [Fact]
    public void TheFailureACaseIsSaidThrough_IsTheCrashItsProgramDiedOf_WhereItCrashedOrTimedOut_ElseTheFirst()
    {
        var first = new TestFailure("gtest", "StoreTest.Loads", Outcome: "crashed");
        var failed = new TestFailure("gtest", "StoreTest.Saves");
        var last = new TestFailure("gtest", "StoreTest.Frees", Outcome: "crashed");
        IReadOnlyList<TestFailure> printed = [first, failed, last];

        Assert.Same(last, ResultDigest.Gathering.SaidThroughOf(printed, "crashed"));
        Assert.Same(last, ResultDigest.Gathering.SaidThroughOf(printed, "timedOut"));
        Assert.Same(first, ResultDigest.Gathering.SaidThroughOf(printed, "failed"));
        Assert.Same(failed, ResultDigest.Gathering.SaidThroughOf([failed], "crashed"));
        Assert.Null(ResultDigest.Gathering.SaidThroughOf([], "crashed"));
    }

    /// <summary>
    /// A file's failure the log printed again is given what the log's printing of it holds and the file's lacks - what was
    /// expected and what there was among it, as its place and its range - and keeps what the file said of it.
    /// </summary>
    [Fact]
    public void AFilesFailure_IsGivenWhatItExpectedAndHad_FromTheLogsPrintingOfIt()
    {
        var gathering = new ResultDigest.Gathering();

        gathering.Add(new TestFailure("trx", "Demo.Tests.One", Message: "Assert.Equal() Failure: Values differ"));
        gathering.Beside(
            new PhaseFindings([], [new TestFailure("dotnet", "Demo.Tests.One", Message: "Values differ", Expected: "3", Actual: "4", File: "tests/Demo.cs", Line: 12, Log: (5, 9))]),
            file => file);

        var one = Assert.Single(gathering.Digest().Failures);

        Assert.Equal(
            ("trx", "Assert.Equal() Failure: Values differ", "3", "4", "tests/Demo.cs", (int?)12, ((int, int)?)(5, 9)),
            (one.Framework, one.Message, one.Expected, one.Actual, one.File, one.Line, one.Log));
    }

    /// <summary>
    /// A thrown error a results file's case was said through names no test: the log's printing of that same error is the
    /// case's, given to it and never a second failure, but a process that died of an error with the same type and message -
    /// the JVM's own "Exception in thread" - is a crash no results file is written for, and is said beside the case.
    /// </summary>
    [Fact]
    public void AThrownErrorACaseWasSaidThrough_NamesNoTest_AndAProcessThatDiedOfItIsSaid()
    {
        var gathering = new ResultDigest.Gathering();
        var thrown = new ExceptionRecord("java.lang.IllegalStateException", "no record", [new StackFrame("at app.Store.load(Store.java:14)", "Store.java", 14)], []);
        var printed = new TestFailure("jvm", "java.lang.IllegalStateException: no record", Message: "no record", Exception: thrown, Outcome: "errored");

        gathering.Add(new TestFailure("junit", "app.StoreTest.loads", Name: "loads", Class: "app.StoreTest", Message: "no record", Exception: thrown), printed);
        gathering.Beside(
            new PhaseFindings(
                [],
                [
                    printed with { Log = (12, 14) },
                    printed with { Outcome = "crashed", Log = (30, 32) },
                ]),
            file => file);

        var digest = gathering.Digest();

        Assert.Equal(
            [("app.StoreTest.loads", "failed", ((int, int)?)(12, 14)), ("java.lang.IllegalStateException: no record", "crashed", (30, 32))],
            digest.Failures.Select(failure => (failure.Id, failure.Outcome, failure.Log)));
        Assert.Equal((1, 1), (digest.Failed, digest.Crashed));
    }

    /// <summary>
    /// What a model is handed says each thing once and nothing that says nothing: the first error whole with its message
    /// said once, in its saying, named by its id; every other item as its row, in the digest's order, a warning's among
    /// them; no count by code or by file, which the rows already say; and no count of none, no empty list and no null at
    /// any depth. The record keeps everything, its counts by code and by file over the whole output.
    /// </summary>
    [Fact]
    public void WhatAModelIsHanded_SaysEachThingOnce_EveryItemARow_AndNothingThatSaysNothing()
    {
        var digest = ResultDigest.Of(
            [
                new Diagnostic("msbuild", "error", "CS1", "one", "a.cs", 1),
                new Diagnostic("msbuild", "error", "CS1", "two", "a.cs", 2),
                new Diagnostic("msbuild", "error", "CS2", "three", "b.cs", 3),
                new Diagnostic("msbuild", "warning", "CS9", "unused", "c.cs", 1),
                new Diagnostic("msbuild", "error", "CS2", "four", "b.cs", 4),
                new Diagnostic("msbuild", "error", "CS3", "five", "b.cs", 5),
            ],
            [],
            []);

        var model = ResultDigest.Handed(digest, [], PhaseParsers.AsRead, LongLog).Digest!;

        Assert.Equal(["errors", "warnings", "first", "items"], model.Select(member => member.Key));
        Assert.Equal(["kind", "tool", "code", "severity", "file", "line", "count", "message", "item"], model["first"]!.AsObject().Select(member => member.Key));
        Assert.Equal("one", model["first"]!["message"]!.GetValue<string>());
        Assert.Equal(
            ["d2 error msbuild CS1 a.cs(2): two", "d3 error msbuild CS2 b.cs(3): three", "d4 warning msbuild CS9 c.cs(1): unused", "d5 error msbuild CS2 b.cs(4): four", "d6 error msbuild CS3 b.cs(5): five"],
            model["items"]!.AsArray().Select(row => $"{row!["id"]!.GetValue<string>()} {row["kind"]!.GetValue<string>()} {row["said"]!.GetValue<string>()}"));
        Assert.All(model["items"]!.AsArray(), row => Assert.Equal(["id", "kind", "said"], row!.AsObject().Select(member => member.Key)));
        Assert.Equal([("CS1", 2), ("CS2", 2), ("CS9", 1), ("CS3", 1)], Counts(digest.Document()["byCode"]!));
        Assert.Equal(0, digest.Document()["notes"]!.GetValue<int>());

        static IEnumerable<(string, int)> Counts(System.Text.Json.Nodes.JsonNode counts)
            => counts.AsArray().Select(entry => (entry!["of"]!.GetValue<string>(), entry["count"]!.GetValue<int>()));
    }

    /// <summary>The real file system, but holding exactly the files named.</summary>
    private sealed class Holding(params string[] files) : PassThroughFileSystem(new PhysicalFileSystem(FilePermissionsFactory.Create()))
    {
        public override bool FileExists(string path) => files.Contains(path, StringComparer.Ordinal);
    }
}
