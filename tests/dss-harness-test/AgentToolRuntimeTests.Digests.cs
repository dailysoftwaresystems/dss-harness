using System.Globalization;
using System.Text.Json.Nodes;
using DssHarness.Core.Agents;
using DssHarness.Core.Agents.Runtime;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Pages;
using DssHarness.Core.Results;

namespace DssHarness.Tests;

/// <summary><c>read_result</c>'s <c>item</c> as an agent meets it: a red entry's root, then an item of it, then the log's lines it was read from.</summary>
public sealed partial class AgentToolRuntimeTests
{
    /// <summary>
    /// A model reads a red leg's digest root -> item -> log span: by the id a red entry's read gives (the log handed, its
    /// digest kept whole for it), read_result with an item gives that item whole on one line - every frame of its stack -
    /// and then the lines of the log it was read from, numbered as the log numbers them; with no item, the log itself; and
    /// an answer longer than a page is kept and paged by the call's own id. Red where read_result takes no item
    /// (AgentToolRuntime's ItemAsync), or keeps no digest for the id (KeptResults.HandDigest).
    /// </summary>
    [Fact]
    public async Task ReadResult_GivesAnItemOfAHandedDigest_AndTheLogLinesItWasReadFrom()
    {
        var log = Path.Combine(_extra, "broken.build.log");
        File.WriteAllText(log, string.Join('\n', Enumerable.Range(1, 9).Select(at => $"line {at.ToString(CultureInfo.InvariantCulture)}")) + "\n");
        var digest = ResultDigest.Of(
            [
                new Diagnostic("msbuild", "error", "CS0103", "The name 'x' does not exist", "src/Program.cs", 12, Log: (3, 4)),
                new Diagnostic("msbuild", "error", "CS1002", "; expected", "src/Other.cs", 40, Log: (7, 7)),
            ],
            [],
            ["a stray line"]);
        var runtime = Open();
        var id = KeptResults.HandDigest(_harness.FileSystem, _step, log, digest);

        var item = await Call(runtime, AgentTools.ReadResult, "item_1", ("id", id), ("item", "d1"));

        Assert.True(item.Ok, item.Text);
        Assert.Equal(
            [
                digest.Item("d1")!.ToJsonString(AgentEnvelope.Written),
                TextPages.Numbered(3, "line 3"),
                TextPages.Numbered(4, "line 4"),
            ],
            item.Text.Split('\n'));
        Assert.Equal(TextPages.Numbered(7, "line 7"), (await Call(runtime, AgentTools.ReadResult, "item_2", ("id", id), ("item", "d2"))).Text.Split('\n')[1]);
        Assert.Equal(["{\"item\":\"u1\",\"kind\":\"unparsed\",\"line\":\"a stray line\"}"], (await Call(runtime, AgentTools.ReadResult, "item_3", ("id", id), ("item", "u1"))).Text.Split('\n'));

        // With no item the id gives the log itself.
        Assert.Contains("line 1\nline 2\n", (await Call(runtime, AgentTools.ReadResult, "whole", ("id", id))).Text, StringComparison.Ordinal);
    }

    /// <summary>
    /// A digest handed with no log - its policy keeps the step from the log, or none is here - is kept under an id of its
    /// own, one id however often it is handed: read_result with an item gives that item whole, a test failure a results
    /// file said with every frame of its stack, and no log's lines; with no item, the digest's own document. An item that
    /// names the lines of the log it was read from says in one line, naming no place, that no log was handed with it. Red
    /// where a digest handed alone keeps no id (KeptResults.HandDigest), an item by it reads a log's lines
    /// (KeptResults.DigestOf), or the lines it names are left out in silence (AgentToolRuntime's ItemAsync).
    /// </summary>
    [Fact]
    public async Task ReadResult_GivesAnItemOfADigestHandedWithNoLog_ItsStackWhole()
    {
        var stack = Enumerable.Range(1, 40).Select(at => new StackFrame($"at Suite.Step{at.ToString(CultureInfo.InvariantCulture)}()", "src/Suite.cs", at, InTree: true)).ToList();
        var digest = ResultDigest.Of([new Diagnostic("gcc", "error", null, "boom", "a.c", 1, Log: (401, 402))], [new TestFailure("trx", "Suite.Fails", Message: "expected 1, got 2", Stack: stack)], []);
        var runtime = Open();
        var id = KeptResults.HandDigest(_harness.FileSystem, _step, null, digest);

        var item = await Call(runtime, AgentTools.ReadResult, "alone", ("id", id), ("item", "f1"));
        var whole = await Call(runtime, AgentTools.ReadResult, "whole", ("id", id));
        var ranged = await Call(runtime, AgentTools.ReadResult, "ranged", ("id", id), ("item", "d1"));

        Assert.Equal((true, $"{digest.Item("d1")!.ToJsonString(AgentEnvelope.Written)}\nnot every line it was read from is given: its log was not handed with it"), (ranged.Ok, ranged.Text));
        Assert.Equal(id, KeptResults.HandDigest(_harness.FileSystem, _step, null, digest));
        Assert.True(item.Ok, item.Text);
        Assert.Equal([digest.Item("f1")!.ToJsonString(AgentEnvelope.Written)], item.Text.Split('\n'));
        Assert.Contains("at Suite.Step40()", item.Text, StringComparison.Ordinal);
        Assert.True(whole.Ok, whole.Text);
        Assert.Contains("\"Suite.Fails\"", whole.Text, StringComparison.Ordinal);
    }

    /// <summary>
    /// An item's detail longer than a page is kept whole and given a page at a time by the call's own id, nothing of it cut:
    /// a diagnostic read from a log span of more lines than a page holds. Red where the item's answer is not the call's
    /// result kept as every long answer is (AgentToolRuntime's ItemAsync, EndedAsync).
    /// </summary>
    [Fact]
    public async Task ReadResult_AnItemLongerThanAPage_IsKeptAndPagedByTheCallsId()
    {
        var lines = (KeptResults.Room / 20) + 50;
        var log = Path.Combine(_extra, "long.test.log");
        File.WriteAllText(log, string.Join('\n', Enumerable.Range(1, lines).Select(at => $"a long line {at.ToString(CultureInfo.InvariantCulture)}")));
        var digest = ResultDigest.Of([new Diagnostic("gcc", "error", null, "boom", "a.c", 1, Log: (1, lines))], [], []);
        var runtime = Open();
        var id = KeptResults.HandDigest(_harness.FileSystem, _step, log, digest);

        var item = await Call(runtime, AgentTools.ReadResult, "long", ("id", id), ("item", "d1"));

        Assert.True(item.Ok, item.Text);
        Assert.Equal(AgentCallRecords.ResultFile(_step, "long"), item.File);
        Assert.Equal(
            [digest.Item("d1")!.ToJsonString(AgentEnvelope.Written), .. Enumerable.Range(1, lines).Select(at => TextPages.Numbered(at, $"a long line {at.ToString(CultureInfo.InvariantCulture)}"))],
            File.ReadAllText(item.File!).Split('\n'));
    }

    /// <summary>
    /// A log is read by an item as it is read by its pages: a lone carriage return ends a line for both, so a line an item
    /// gives is numbered as the log's page numbers it, one longer than a block of the file whole; and a log holding a byte
    /// that is no text is refused its lines in the words its page is refused in, the item given all the same - never a line
    /// with the byte replaced. Red where the item's lines are read by another reader (DigestKept.SpanAsync).
    /// </summary>
    [Fact]
    public async Task AnItemsLogLines_AreReadAsTheLogsPagesAre()
    {
        var text = Path.Combine(_extra, "cr.build.log");
        var damaged = Path.Combine(_extra, "damaged.build.log");
        var wide = new string('w', (2 * TextPages.TextSource.Block) + 3);
        File.WriteAllText(text, $"one\rtwo\r\n{wide}\nfour\rfive\n");
        File.WriteAllBytes(damaged, [.. "one\rtwo "u8, 0xFF, .. "\nthree\n"u8]);
        var digest = ResultDigest.Of([new Diagnostic("gcc", "error", null, "boom", "a.c", 1, Log: (2, 4))], [], []);
        var runtime = Open();
        var id = KeptResults.HandDigest(_harness.FileSystem, _step, text, digest);
        var unread = KeptResults.HandDigest(_harness.FileSystem, _step, damaged, digest);

        var item = await Call(runtime, AgentTools.ReadResult, "cr_item", ("id", id), ("item", "d1"));
        var refused = await Call(runtime, AgentTools.ReadResult, "damaged_item", ("id", unread), ("item", "d1"));
        var page = await Call(runtime, AgentTools.ReadResult, "damaged_page", ("id", unread));

        Assert.True(item.Ok, item.Text);
        Assert.Equal(
            [digest.Item("d1")!.ToJsonString(AgentEnvelope.Written), TextPages.Numbered(2, "two"), TextPages.Numbered(3, wide), TextPages.Numbered(4, "four")],
            File.ReadAllText(item.File!).Split('\n'));

        var opens = $"the result of '{unread}' does not read: ";

        Assert.False(page.Ok);
        Assert.StartsWith(opens, page.Text, StringComparison.Ordinal);
        Assert.True(refused.Ok, refused.Text);
        Assert.Equal([digest.Item("d1")!.ToJsonString(AgentEnvelope.Written), $"not every line it was read from is given: {page.Text[opens.Length..]}"], refused.Text.Split('\n'));
    }

    /// <summary>
    /// An item whose log does not give every line it was read from says why after what it gives, naming the log as the step
    /// is told where a file is: one gone since, one ending before the item's last line - the lines it holds given first -
    /// and one the system denies, which a page of it is refused in the same words for; a step told ids is told no path in
    /// any of them. Red where the lines are left out in silence (AgentToolRuntime's LogLinesAsync), or the failure is said in
    /// the system's words, which name the log's path (DigestKept.SpanAsync, KeptResults.ReadAsync).
    /// </summary>
    [Fact]
    public async Task AnItemWhoseLogDoesNotGiveEveryLine_SaysWhy_NeverByAPathTheStepIsNotTold()
    {
        var log = Path.Combine(_extra, "changed.build.log");
        File.WriteAllText(log, "one\ntwo\nthree\nfour\n");
        var digest = ResultDigest.Of([new Diagnostic("gcc", "error", null, "boom", "a.c", 1, Log: (2, 4))], [], []);
        var id = KeptResults.HandDigest(_harness.FileSystem, _step, log, digest);
        var detail = digest.Item("d1")!.ToJsonString(AgentEnvelope.Written);
        var runtime = Open(capabilities: [AgentCapability.Web]);
        var denied = Open(capabilities: [AgentCapability.Web], fileSystem: new DeniedRead(_harness.FileSystem, log));

        var kept = await Call(denied, AgentTools.ReadResult, "denied_item", ("id", id), ("item", "d1"));
        var page = await Call(denied, AgentTools.ReadResult, "denied_page", ("id", id));
        File.WriteAllText(log, "one\ntwo\n");
        var cut = await Call(runtime, AgentTools.ReadResult, "cut_item", ("id", id), ("item", "d1"));
        File.Delete(log);
        var gone = await Call(runtime, AgentTools.ReadResult, "gone_item", ("id", id), ("item", "d1"));

        Assert.Equal((true, $"{detail}\nnot every line it was read from is given: '{id}' does not read: the system denied reading it"), (kept.Ok, kept.Text));
        Assert.Equal((false, $"the result of '{id}' does not read: '{id}' does not read: the system denied reading it"), (page.Ok, page.Text));
        Assert.Equal((true, $"{detail}\n{TextPages.Numbered(2, "two")}\nnot every line it was read from is given: '{id}' ends at line 2, before line 4"), (cut.Ok, cut.Text));
        Assert.Equal((true, $"{detail}\nnot every line it was read from is given: '{id}' is there no more"), (gone.Ok, gone.Text));
    }

    /// <summary>
    /// What a conversation keeps of an id that does not read is refused by its own reason: a digest whose document is no
    /// digest's, by what is wrong in it; one the system denies, and the path kept for a handed id, by what failed it - never
    /// in the system's words, which name the records' path. Red where the digest's reason is left out (AgentToolRuntime's
    /// ItemAsync), or the failure goes to the one answer of every tool's fault, in the system's words (ReadResultAsync).
    /// </summary>
    [Fact]
    public async Task WhatIsKeptOfAnId_ThatDoesNotRead_IsRefusedByItsOwnReason()
    {
        var log = Path.Combine(_extra, "kept.build.log");
        File.WriteAllText(log, "one\n");
        var id = KeptResults.HandDigest(_harness.FileSystem, _step, log, ResultDigest.Of([new Diagnostic("gcc", "error", null, "boom", "a.c", 1, Log: (1, 1))], [], []));
        var document = Assert.Single(Directory.GetFiles(Path.Combine(_step, AgentCallRecords.ToolResultsDirectoryName), "*" + DigestKept.Extension));
        var pointer = document[..^DigestKept.Extension.Length];
        var unread = Open(capabilities: [AgentCapability.Web], fileSystem: new DeniedRead(_harness.FileSystem, document));
        var unnamed = Open(capabilities: [AgentCapability.Web], fileSystem: new DeniedRead(_harness.FileSystem, pointer));

        var denied = await Call(unread, AgentTools.ReadResult, "denied_digest", ("id", id), ("item", "d1"));
        var unpointed = await Call(unnamed, AgentTools.ReadResult, "denied_pointer", ("id", id));
        File.WriteAllText(document, "{\"diagnostics\":7}");
        var corrupt = await Call(Open(), AgentTools.ReadResult, "corrupt", ("id", id), ("item", "d1"));

        Assert.Equal((false, $"the digest kept for '{id}' does not read: the system denied reading it"), (denied.Ok, denied.Text));
        Assert.Equal((false, $"the result of '{id}' does not read: the system denied reading what is kept of it"), (unpointed.Ok, unpointed.Text));
        Assert.Equal((false, $"the digest kept for '{id}' does not read: 'diagnostics' is no list"), (corrupt.Ok, corrupt.Text));
    }

    /// <summary>A file system that denies every read of one file, the system's words naming its path.</summary>
    private sealed class DeniedRead(IFileSystem inner, string denied) : PassThroughFileSystem(inner)
    {
        public override Stream OpenRead(string path)
            => string.Equals(Path.GetFullPath(path), Path.GetFullPath(denied), StringComparison.Ordinal)
                ? throw new UnauthorizedAccessException($"Access to the path '{denied}' is denied.")
                : base.OpenRead(path);
    }

    /// <summary>
    /// The lines of an item's range are read in work linear in the lines up to its last, never the whole log: an item that
    /// ends half way through a log of any size reads half of it. Red where the span reads the log whole, or reads it again
    /// for each line (DigestKept.SpanAsync).
    /// </summary>
    [Fact]
    public void AnItemsLogSpan_IsReadInWorkLinearInTheLinesUpToItsLast()
    {
        var steps = LinearWork.Holds(
            size =>
            {
                var log = Path.Combine(_extra, $"span-{size.ToString(CultureInfo.InvariantCulture)}.log");
                File.WriteAllText(log, string.Join('\n', Enumerable.Range(1, size * 2).Select(at => $"l{at.ToString(CultureInfo.InvariantCulture)}")));

                return () => DigestKept.SpanAsync(_harness.FileSystem, log, size / 2, size, (_, _) => default, Token).GetAwaiter().GetResult();
            },
            100);

        Assert.Equal([100L, 200L, 300L], steps);
    }

    /// <summary>
    /// An item read_result cannot give is refused, each with what would be read: an item that is no item's id, at the door
    /// before anything is read, as a page asked with an item is; an item by an id that keeps no digest, saying the id a red entry gives is the one;
    /// an item the digest does not hold, naming the ids it holds. Red where any of them is answered, or the refusal names
    /// nothing to read instead (AgentToolRuntime's OwnRefusal and ItemAsync, ResultDigest.Held).
    /// </summary>
    [Fact]
    public async Task ReadResult_RefusesAnItemItCannotGive_NamingWhatItHolds()
    {
        var log = Path.Combine(_extra, "red.build.log");
        File.WriteAllText(log, "one\ntwo\n");
        var digest = ResultDigest.Of(
            [.. Enumerable.Range(1, 12).Select(at => new Diagnostic("gcc", "error", null, $"e{at.ToString(CultureInfo.InvariantCulture)}", "a.c", at))],
            [new TestFailure("trx", "T1"), new TestFailure("trx", "T2")],
            ["u"]);
        var runtime = Open();
        var id = KeptResults.HandDigest(_harness.FileSystem, _step, log, digest);
        var bare = KeptResults.Hand(_harness.FileSystem, _step, Path.Combine(_extra, "other.log"));

        var malformed = await Call(runtime, AgentTools.ReadResult, "bad", ("id", id), ("item", "x1"));
        var paged = await Call(runtime, AgentTools.ReadResult, "paged", ("id", id), ("item", "d1"), ("page", 2));
        var held = await Call(runtime, AgentTools.ReadResult, "none", ("id", id), ("item", "d13"));
        var undigested = await Call(runtime, AgentTools.ReadResult, "bare", ("id", bare), ("item", "d1"));

        Assert.Equal((false, "item 'x1' is no item's id: d, f or u and a whole number from 1, as a root's row gives it; read_result takes id (string), page? (integer), item? (string)"), (malformed.Ok, malformed.Text));
        Assert.Equal((false, "page is not taken with item: an item's answer is given from its first page, and each page after it by this call's own id; read_result takes id (string), page? (integer), item? (string)"), (paged.Ok, paged.Text));
        Assert.Equal((false, $"the digest of '{id}' holds no item 'd13': it holds d1 to d12, f1 to f2 and u1"), (held.Ok, held.Text));
        Assert.Equal((false, $"'{bare}' keeps no digest in this conversation: an item is read by the id a red entry gives, its read, or its log where that is an id"), (undigested.Ok, undigested.Text));
    }
}
