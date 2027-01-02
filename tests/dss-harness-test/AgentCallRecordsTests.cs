using System.Text;
using System.Text.Json.Nodes;
using DssHarness.Core.Agents;
using DssHarness.Core.Agents.Policy;
using DssHarness.Core.Agents.Runtime;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;

namespace DssHarness.Tests;

/// <summary>
/// What a step's calls leave beside its stored stream, on every client: a denial's line and event, a request of the web's
/// lines and event, a result longer than a page kept whole and given as its first page, and the blocks its lines headed kept beside it.
/// </summary>
public sealed class AgentCallRecordsTests : IDisposable
{
    private readonly TempDirectory _temp = new();

    public void Dispose() => _temp.Dispose();

    /// <summary>
    /// A result that is one page is carried whole and kept in no file; a longer one is kept whole in its call's file and
    /// carried as its first page, whose header says how many pages it holds, how read_result gives the next and where the
    /// whole is - and read_result's pages after it go on where it ends, every line of the result given once.
    /// </summary>
    [Fact]
    public async Task AnAnswerLongerThanAPage_GivesPageOne_TheWholeKept()
    {
        using var records = Records(out var events, out var run);

        var small = new string('s', KeptResults.Room - 1);
        Assert.Equal((small, (string?)null), records.Kept("call-1", small));

        var lines = Enumerable.Range(1, 20_000).Select(at => $"line {at.ToString("D6", System.Globalization.CultureInfo.InvariantCulture)} of the answer").ToList();
        var whole = string.Join('\n', lines);
        var (shown, file) = records.Kept("call-2", whole);

        Assert.Equal(AgentCallRecords.ResultFile(run.StepDirectory, "call-2"), file);
        Assert.Equal(whole, File.ReadAllText(file!));

        var header = shown.Split('\n')[0];
        var pages = int.Parse(header.Split(' ')[3], System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal($"page 1 of {pages} · 20000 results · ask read_result with id: 'call-2', page: 2 for the next · the whole is '{file}'", header);
        Assert.True(pages > 1);
        Assert.True(shown.Length <= DssHarness.Core.Pages.PageRoom.ModelAnswer, $"page 1 is {shown.Length} characters");

        var given = shown.Split('\n').Skip(1).ToList();
        var results = KeptResults.Of(new PhysicalFileSystem(FilePermissionsFactory.Create()), run.StepDirectory);

        for (var page = 2; page <= pages; page++)
        {
            var answer = await results.ReadAsync("call-2", page, TestContext.Current.CancellationToken);
            given.AddRange(answer!.Text.Split('\n').Skip(1));
        }

        Assert.Equal(lines, given);
        Assert.Empty(events.All);
    }

    /// <summary>
    /// A step not given read is given the first page of an answer longer than a page with no path of the file the whole is
    /// kept in - a path it cannot open - its header naming the id read_result gives the next page by alone, and every page
    /// after it read by that id. Red where the header names the file whatever the step reads (KeptPlaces.WholeIn,
    /// KeptResults.FirstPageOf).
    /// </summary>
    [Fact]
    public async Task AStepNotGivenRead_IsGivenAnAnswersFirstPage_NamingTheIdItReadsTheRestBy_NeverItsFile()
    {
        using var records = Records(out _, out var run, capabilities: [AgentCapability.Write, AgentCapability.Run, AgentCapability.Web]);
        var lines = Enumerable.Range(1, 20_000).Select(at => $"line {at.ToString("D6", System.Globalization.CultureInfo.InvariantCulture)} of the answer").ToList();

        var (shown, file) = records.Kept("call-2", string.Join('\n', lines));

        var header = shown.Split('\n')[0];
        var pages = int.Parse(header.Split(' ')[3], System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal($"page 1 of {pages} · 20000 results · ask read_result with id: 'call-2', page: 2 for the next", header);
        Assert.DoesNotContain(file!, shown, StringComparison.Ordinal);

        var given = shown.Split('\n').Skip(1).ToList();
        var results = KeptResults.Of(new PhysicalFileSystem(FilePermissionsFactory.Create()), run.StepDirectory);

        for (var page = 2; page <= pages; page++)
        {
            given.AddRange((await results.ReadAsync("call-2", page, TestContext.Current.CancellationToken))!.Text.Split('\n').Skip(1));
        }

        Assert.Equal(lines, given);
    }

    /// <summary>
    /// Every page of a result is laid by one path, over the file its id resolves to: the first page a call's answer gives
    /// and the page read_result gives after it - of a call's result by its id, and of a file the engine handed the
    /// conversation by its handed id - are one laying, so page 2 goes on where page 1 ended, giving the head of the block it
    /// begins inside again first, as the blocks kept beside the file say. Red where read_result lays a result's pages
    /// apart from the answer's first page, or without its blocks (KeptResults.ResultLaidAsync, KeptResults.ReadAsync).
    /// </summary>
    [Fact]
    public async Task ReadResultsSecondPage_GoesOnWhereTheAnswersFirstPageEnded_ForACallAndAHandedFile()
    {
        var head = "decl one " + new string('h', 31);
        (string Text, char Role)[] lines = [(head, 'h'), .. Enumerable.Range(1, 2_000).Select(at => ($"  hit {at.ToString("D6", System.Globalization.CultureInfo.InvariantCulture)} " + new string('b', 40), 'b'))];
        var handed = _temp.Combine("handed", "kept.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(handed)!);
        TextPagesTests.WriteBlocked(handed, lines);
        var disk = new PhysicalFileSystem(FilePermissionsFactory.Create());
        var places = KeptPlaces.OfCalls(PolicyGrounds.Of(_temp.Path, [_temp.Path], [_temp.Path], [], [], []));

        // Two conversations alike, each laying the pages it gives itself: the first page from one, page 2 from the other.
        string Step(string name)
        {
            var step = Directory.CreateDirectory(_temp.Combine(name)).FullName;
            var call = AgentCallRecords.ResultFile(step, "call-b");
            Directory.CreateDirectory(Path.GetDirectoryName(call)!);
            TextPagesTests.WriteBlocked(call, lines);
            return step;
        }

        var answered = Step("answered");
        var read = Step("read");

        foreach (var (asked, readBy) in new[] { ("call-b", "call-b"), (KeptResults.Hand(disk, answered, handed), KeptResults.Hand(disk, read, handed)) })
        {
            var first = (await KeptResults.Of(disk, answered).FirstPageAsync(asked, places, TestContext.Current.CancellationToken)).Split('\n');
            var second = (await KeptResults.Of(disk, read).ReadAsync(readBy, 2, TestContext.Current.CancellationToken))!.Text.Split('\n');
            var ended = Array.FindIndex(lines, line => line.Text == first[^1]);

            Assert.Equal(head, first[1]);
            Assert.True(ended > 0);
            Assert.Equal(head + " … goes on", second[1]);
            Assert.Equal(lines[ended + 1].Text, second[2]);
        }
    }

    /// <summary>
    /// A file of the conversation's that does not read is said as the step is told where a file is, the line it stopped at
    /// and why after it: by its path to a step that opens it, by the id it was asked by to one that may not open it - its stored
    /// stream, which no id gives, as that -
    /// and by no place at all where the step's policy keeps it from the file - one under a Read restriction - never by its
    /// path or an id that would hand it the file. Red where the policy's file is named (HandedPlaces.Unread).
    /// </summary>
    [Fact]
    public void AFileThatDoesNotRead_IsNamedAsTheStepIsToldWhereAFileIs_AndByNoPlaceWhereItsPolicyKeepsItFromIt()
    {
        var ground = PolicyGrounds.Of(_temp.Path, [_temp.Path], [_temp.Path], [], [], [new AgentRestriction("Read(private/**)", AgentPolicySource.Config)]);
        var step = _temp.Combine("step");
        var handed = HandedPlaces.Of(ground, new PhysicalFileSystem(FilePermissionsFactory.Create()), step);
        var file = _temp.Combine(Path.Combine("private", "log.txt"));
        var lined = new DssHarness.Core.Pages.TextUnread(file, 4, "is no event");
        var whole = new DssHarness.Core.Pages.TextUnread(file, Line: null, "is binary");

        string[] told =
        [
            $"{HandedPlaces.UnreadUnnamed} line 4 is no event",
            $"{HandedPlaces.UnreadUnnamed} is binary",
            "'asked' line 4 is no event",
            $"'{file}' is binary",
            $"{HandedPlaces.UnreadStream} line 4 is no event",
        ];

        Assert.Equal(
            told,
            new[]
            {
                handed.Unread(lined, FileReach.Denied, "asked"),
                handed.Unread(whole, FileReach.Denied, "asked"),
                handed.Unread(lined, FileReach.Kept, "asked"),
                handed.Unread(whole, FileReach.Opened, "asked"),
                handed.Unread(lined with { File = Path.Combine(step, StoredStream.FileName) }, FileReach.Kept, "asked"),
            });
    }

    /// <summary>
    /// The places of a conversation's own calls name a call's whole result alone and hold no directory to keep a handed
    /// file's id in, so no record made without its conversation's directory can name a handed file; a handed file's places
    /// are made only of that directory and of the calls' places, whose one reading of whether the step is told paths they
    /// give. Red where one type names both, its handed places failing only as they are asked (KeptPlaces, HandedPlaces.Of).
    /// </summary>
    [Fact]
    public void ACallsPlacesNameItsResultAlone_AndAHandedFilesPlacesAreMadeOnlyOfItsConversationsDirectory()
    {
        const System.Reflection.BindingFlags Declared = System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic
            | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.DeclaredOnly;
        var ground = PolicyGrounds.Of(_temp.Path, [_temp.Path], [_temp.Path], [], [], []);
        var handed = HandedPlaces.Of(ground, new PhysicalFileSystem(FilePermissionsFactory.Create()), _temp.Combine("step"));

        Assert.Equal(
            ["OfCall", "OfCalls", "WholeIn", "get_Paths"],
            typeof(KeptPlaces).GetMethods(Declared).Where(method => method.IsPublic).Select(method => method.Name).Order(StringComparer.Ordinal));
        Assert.DoesNotContain(typeof(KeptPlaces).GetFields(Declared), field => field.FieldType == typeof(IFileSystem) || field.FieldType == typeof(string));
        Assert.All(typeof(HandedPlaces).GetConstructors(Declared), made => Assert.True(made.IsPrivate, made.ToString()));
        Assert.Equal(
            [nameof(HandedPlaces.Beside), nameof(HandedPlaces.Entry), nameof(HandedPlaces.Handed), nameof(HandedPlaces.Named), nameof(HandedPlaces.Paged), nameof(HandedPlaces.Replayed), nameof(HandedPlaces.Standing), nameof(HandedPlaces.Unread)],
            typeof(HandedPlaces).GetMethods(Declared).Where(method => method.IsPublic && !method.IsStatic && !method.IsSpecialName).Select(method => method.Name).Order(StringComparer.Ordinal));
        Assert.Equal((true, true), (handed.Paths, handed.Calls.Paths));
    }

    /// <summary>A result is masked before it is carried or kept.</summary>
    [Fact]
    public void AResult_IsMaskedBeforeItIsCarriedOrKept()
    {
        using var records = Records(out _, out var run, new Masking("hunter2", "***"));

        var (shown, _) = records.Kept("c", "the key is hunter2");
        Assert.Equal("the key is ***", shown);

        var (first, file) = records.Kept("d", "hunter2\n" + string.Join('\n', Enumerable.Repeat(new string('x', 100), KeptResults.Room / 50)));
        Assert.Contains("\n***\n", first, StringComparison.Ordinal);
        Assert.DoesNotContain("hunter2", first, StringComparison.Ordinal);
        Assert.DoesNotContain("hunter2", File.ReadAllText(file!), StringComparison.Ordinal);
    }

    /// <summary>
    /// A call's result file is named by the full digest of its id (PageKey.OfCall), so two ids that share their first 96
    /// characters - once the whole of a name - keep two results; an id of no character is an id as any other.
    /// </summary>
    [Fact]
    public void TwoCallIdsSharingNinetySixCharacters_KeepTwoResults()
    {
        Assert.Equal(Path.Combine("s", "tool-results", DssHarness.Core.Pages.PageKey.OfCall("call_01-x") + ".txt"), AgentCallRecords.ResultFile("s", "call_01-x"));
        Assert.Equal(Path.Combine("s", "tool-results", DssHarness.Core.Pages.PageKey.OfCall("../:\\.x") + ".txt"), AgentCallRecords.ResultFile("s", "../:\\.x"));
        Assert.Equal(Path.Combine("s", "tool-results", DssHarness.Core.Pages.PageKey.OfCall(string.Empty) + ".txt"), AgentCallRecords.ResultFile("s", string.Empty));

        var shared = new string('a', 96);
        Assert.NotEqual(AgentCallRecords.ResultFile("s", shared + "1"), AgentCallRecords.ResultFile("s", shared + "2"));

        using var records = Records(out _, out var run);
        var one = string.Join('\n', Enumerable.Repeat("one", KeptResults.Room));
        var two = string.Join('\n', Enumerable.Repeat("two", KeptResults.Room));
        var (_, first) = records.Kept(shared + "1", one);
        var (_, second) = records.Kept(shared + "2", two);

        Assert.NotEqual(first, second);
        Assert.Equal((one, two), (File.ReadAllText(first!), File.ReadAllText(second!)));

        // What the step keeps of a call apart from its result is named by its id itself where it reads as itself, else by its digest.
        Assert.Equal("toolu_01-x", AgentCallRecords.NameOf("toolu_01-x"));
        Assert.Equal(DssHarness.Core.Pages.PageKey.OfCall(shared + "1"), AgentCallRecords.NameOf(shared + "1"));
        Assert.NotEqual(AgentCallRecords.NameOf(shared + "1"), AgentCallRecords.NameOf(shared + "2"));
        Assert.Equal("call", AgentCallRecords.NameOf(string.Empty));
    }

    /// <summary>
    /// An answer written a line at a time is held while it is one page, and from the line that passes it written on into
    /// its call's file whole, each line masked, what was held first: the same file a whole answer's keeping writes.
    /// </summary>
    [Fact]
    public async Task AnAnswerWrittenALineAtATime_IsHeldToAPage_TheRestWrittenOn()
    {
        using var records = Records(out _, out var run, new Masking("hunter2", "***"));
        var token = TestContext.Current.CancellationToken;

        await using (var short_ = records.Lines("short"))
        {
            await short_.LineAsync("a", token);
            await short_.LineAsync("b hunter2", token);
            await short_.EndAsync();
            Assert.Equal(("a\nb ***", (string?)null, 2L), (short_.Text, short_.File, short_.Count));
        }

        var lines = Enumerable.Range(0, 5_000).Select(at => $"hit {at} hunter2").ToList();

        await using (var long_ = records.Lines("long"))
        {
            foreach (var line in lines)
            {
                await long_.LineAsync(line, token);
            }

            await long_.EndAsync();
            Assert.Null(long_.Text);
            Assert.Equal(AgentCallRecords.ResultFile(run.StepDirectory, "long"), long_.File);
            Assert.Equal(string.Join('\n', lines.Select(line => line.Replace("hunter2", "***", StringComparison.Ordinal))), File.ReadAllText(long_.File!));

            // Its lines headed no block, so none is kept beside it.
            Assert.False(File.Exists(DssHarness.Core.Pages.TextBlocks.FileOf(long_.File!)));
        }

        // One abandoned before its end leaves no file.
        await using (var abandoned = records.Lines("abandoned"))
        {
            foreach (var line in lines)
            {
                await abandoned.LineAsync(line, token);
            }
        }

        Assert.False(File.Exists(AgentCallRecords.ResultFile(run.StepDirectory, "abandoned")));

        // What ends its writer is a stop, on the token that gave it, and reads as one to whoever still hands it a line.
        var late = records.Lines("late");

        foreach (var line in lines)
        {
            await late.LineAsync(line, token);
        }

        await late.DisposeAsync();

        Assert.True(KnownCauses.Stop(await Assert.ThrowsAnyAsync<OperationCanceledException>(() => late.LineAsync("one more", token).AsTask())), "an answer abandoned ended its writer by no stop");
        await late.DisposeAsync();
    }

    /// <summary>
    /// An answer whose lines head blocks keeps them beside its file once it passes a page: each block whose head a line of it
    /// followed, where the file holds its head, the line after its head and the line after its last - the answer's end for
    /// the last block - counted in the masked lines' bytes, then the digest of the file's bytes; a head no line of its block
    /// followed is no block. One that fits a page keeps no file and no blocks, one abandoned leaves neither, and a line of a
    /// block with no head before it is refused.
    /// </summary>
    [Fact]
    public async Task AnAnswerWhoseLinesHeadBlocks_KeepsThemBesideItsFile_WhereTheFileHoldsEach()
    {
        using var records = Records(out _, out var run, new Masking("hunter2", "***"));
        var token = TestContext.Current.CancellationToken;
        var many = Enumerable.Range(0, 3_000).Select(at => $"  hit {at} hunter2 é").ToList();
        List<(string Text, char Role)> lines =
        [
            ("before the blocks", 'n'),
            ("décl one 😀", 'h'),
            .. many.Select(line => (line, 'b')),
            ("outside", 'n'),
            ("decl two", 'h'),
            ("  two's line", 'b'),
            ("decl alone", 'h'),
            ("decl three", 'h'),
            ("  three's last line", 'b'),
        ];

        async Task WriteAsync(ResultLines into, IEnumerable<(string Text, char Role)> written)
        {
            foreach (var (text, role) in written)
            {
                await (role switch { 'h' => into.HeadAsync(text, token), 'b' => into.BlockLineAsync(text, token), _ => into.LineAsync(text, token) });
            }
        }

        await using (var blocked = records.Lines("blocked"))
        {
            await WriteAsync(blocked, lines);
            await blocked.EndAsync();

            var masked = lines.Select(line => line.Text.Replace("hunter2", "***", StringComparison.Ordinal)).ToList();
            var starts = new List<long> { 0 };

            foreach (var line in masked)
            {
                starts.Add(starts[^1] + Encoding.UTF8.GetByteCount(line) + 1);
            }

            var length = starts[^1] - 1;
            int At(string text) => lines.FindIndex(line => line.Text == text);

            Assert.Equal(string.Join('\n', masked), File.ReadAllText(blocked.File!));
            Assert.Equal(
                [
                    "{\"schema\":2}",
                    $"{{\"head\":{starts[1]},\"body\":{starts[2]},\"next\":{starts[At("outside")]}}}",
                    $"{{\"head\":{starts[At("decl two")]},\"body\":{starts[At("decl two") + 1]},\"next\":{starts[At("decl alone")]}}}",
                    $"{{\"head\":{starts[At("decl three")]},\"body\":{starts[At("decl three") + 1]},\"next\":{length}}}",
                    $"{{\"digest\":\"{FileContentHash.Of(File.ReadAllBytes(blocked.File!))}\"}}",
                ],
                File.ReadAllLines(DssHarness.Core.Pages.TextBlocks.FileOf(blocked.File!)));
        }

        // A block inside another: the outer's lines before each inner one, its head among them, and those after it are blocks
        // of the outer's head, and the inner's lines name both - so a page that begins anywhere knows what it is in.
        var wide = new string('w', KeptResults.Room);

        await using (var nested = records.Lines("nested"))
        {
            await nested.HeadAsync("file", token);
            await nested.OuterLineAsync(" out", token);
            await nested.InnerHeadAsync(" one", token);
            await nested.BlockLineAsync("  in", token);
            await nested.InnerHeadAsync(" two", token);
            await nested.BlockLineAsync("  in", token);
            await nested.OuterLineAsync(" out", token);
            await nested.OuterLineAsync(" out", token);
            await nested.HeadAsync("next", token);
            await nested.InnerHeadAsync(" one", token);
            await nested.BlockLineAsync(wide, token);
            await nested.EndAsync();

            Assert.Equal(
                [
                    "{\"schema\":2}",
                    "{\"head\":0,\"body\":5,\"next\":15}",
                    "{\"head\":10,\"body\":15,\"next\":20,\"over\":0}",
                    "{\"head\":0,\"body\":20,\"next\":25}",
                    "{\"head\":20,\"body\":25,\"next\":30,\"over\":0}",
                    "{\"head\":0,\"body\":30,\"next\":40}",
                    "{\"head\":40,\"body\":45,\"next\":50}",
                    $"{{\"head\":45,\"body\":50,\"next\":{50 + wide.Length},\"over\":40}}",
                ],
                File.ReadAllLines(DssHarness.Core.Pages.TextBlocks.FileOf(nested.File!))[..^1]);
        }

        // One that fits a page is given whole: no file, and no blocks beside one.
        await using (var short_ = records.Lines("short"))
        {
            await WriteAsync(short_, [("decl", 'h'), ("  its line", 'b')]);
            await short_.EndAsync();

            Assert.Equal(("decl\n  its line", (string?)null), (short_.Text, short_.File));
            Assert.False(File.Exists(DssHarness.Core.Pages.TextBlocks.FileOf(AgentCallRecords.ResultFile(run.StepDirectory, "short"))));
        }

        // One abandoned before its end leaves neither its file nor its blocks.
        await using (var abandoned = records.Lines("abandoned"))
        {
            await WriteAsync(abandoned, lines);
        }

        Assert.False(File.Exists(AgentCallRecords.ResultFile(run.StepDirectory, "abandoned")));
        Assert.False(File.Exists(DssHarness.Core.Pages.TextBlocks.FileOf(AgentCallRecords.ResultFile(run.StepDirectory, "abandoned"))));

        await using var headless = records.Lines("headless");
        await headless.LineAsync("of no block", token);
        var refused = await Assert.ThrowsAsync<InvalidOperationException>(async () => await headless.BlockLineAsync("  of a block", token));

        Assert.Equal("A line of a block follows its head, and no block is open: the line written last is of none.", refused.Message);
    }

    /// <summary>A denial is a line of denials.jsonl and an event, masked, its source as the event names it.</summary>
    [Fact]
    public async Task ADenial_IsALineAndAnEvent_Masked()
    {
        var records = Records(out var events, out var run, new Masking("hunter2", "***"));

        using (records)
        {
            await records.DeniedAsync("view_file", "secrets/hunter2", new AgentPolicyAnswer.Denied("Read(secrets/**)", AgentPolicySource.Config, "'secrets/hunter2' is denied"));
        }

        var denied = Assert.IsType<PermissionDenied>(Assert.Single(events.All));
        Assert.Equal(new PermissionDenied("view_file", "secrets/***", "Read(secrets/**)", AgentPermissionSource.Config, "'secrets/***' is denied") { At = denied.At, Seq = denied.Seq }, denied);

        // Read once the records are closed: a log held open for its lines is not shared on Windows.
        var line = JsonNode.Parse(Assert.Single(File.ReadAllLines(Path.Combine(run.StepDirectory, AgentCallRecords.DenialsFileName))))!;
        Assert.Equal("secrets/***", line["subject"]!.GetValue<string>());
        Assert.Equal("Config", line["source"]!.GetValue<string>());
        Assert.Equal("'secrets/***' is denied", line["reason"]!.GetValue<string>());
    }

    /// <summary>A request of the web is a line when it is decided and one when it is answered; a refused one is said by its event at once.</summary>
    [Fact]
    public async Task ARequestOfTheWeb_IsALineDecided_AndOneAnswered()
    {
        var records = Records(out var events, out var run);

        using (records)
        {
            await records.WebDecidedAsync("web_fetch", "fetch", "https://example.com/", AgentPolicyAnswer.Allow);
            await records.WebAnsweredAsync("web_fetch", "fetch", "https://example.com/", 200, "text/html", 1234, failed: null);
            await records.WebDecidedAsync("web_fetch", "fetch", "https://pastebin.com/", new AgentPolicyAnswer.Denied("Web(pastebin.com)", AgentPolicySource.Config, "refused"));
        }

        var lines = File.ReadAllLines(Path.Combine(run.StepDirectory, AgentCallRecords.WebFileName)).Select(line => JsonNode.Parse(line)!).ToList();
        Assert.Equal(["decided", "answered", "decided"], lines.Select(line => line["line"]!.GetValue<string>()));
        Assert.True(lines[0]["allowed"]!.GetValue<bool>());
        Assert.Equal((200, "fetch"), (lines[1]["status"]!.GetValue<int>(), lines[1]["by"]!.GetValue<string>()));
        Assert.False(lines[2]["allowed"]!.GetValue<bool>());
        Assert.Equal("Web(pastebin.com)", lines[2]["rule"]!.GetValue<string>());

        Assert.Equal(
            [new WebRequested("https://example.com/", AgentToolRunner.Harness, true, 200, 1234), new WebRequested("https://pastebin.com/", AgentToolRunner.Harness, false)],
            events.All.Cast<WebRequested>().Select(@event => @event with { At = default, Seq = 0 }));
    }

    /// <summary>
    /// A request of the web decided by an answer that neither allows nor denies is recorded refused, as an undecided denial
    /// and its event: a record never says allowed of what the policy did not allow.
    /// </summary>
    [Fact]
    public async Task ARequestDecidedByNoAnswerThePolicyHas_IsRecordedRefused()
    {
        var records = Records(out var events, out var run);

        using (records)
        {
            await records.WebDecidedAsync("web_fetch", "fetch", "https://example.com/", ThirdAnswer.Made());
        }

        var line = JsonNode.Parse(Assert.Single(File.ReadAllLines(Path.Combine(run.StepDirectory, AgentCallRecords.WebFileName))))!;
        Assert.False(line["allowed"]!.GetValue<bool>());
        Assert.Equal(AgentPolicy.UndecidedRule, line["rule"]!.GetValue<string>());
        Assert.Equal("this tool answered 'ThirdAnswer', which neither allows nor denies: it denies what it cannot read", line["reason"]!.GetValue<string>());
        Assert.Equal(
            [new WebRequested("https://example.com/", AgentToolRunner.Harness, false)],
            events.All.Cast<WebRequested>().Select(@event => @event with { At = default, Seq = 0 }));
    }

    /// <summary>
    /// An address that holds a secret behind its escapes - carried in another address's parameter, escaped once more - is
    /// recorded masked at the reading that undoes them, decided, answered or refused; one that holds none as it was asked.
    /// </summary>
    [Fact]
    public async Task AnAddressHoldingASecretBehindItsEscapes_IsRecordedMasked()
    {
        const string Secret = "s3/cr+et";
        var carried = "https://sso.example.test/login?return_to=" + Uri.EscapeDataString("https://api.example.test/?key=" + Uri.EscapeDataString(Secret));
        const string Masked = "https://sso.example.test/login?return_to=https://api.example.test/?key=***";
        var records = Records(out var events, out var run, new Masking(Secret, "***"));

        using (records)
        {
            await records.WebDecidedAsync("web_search", "beta", carried, Core.Agents.Runtime.AgentToolRuntime.SecretAddress);
            await records.WebAnsweredAsync("web_search", "beta", carried, 302, null, null, failed: null);
            await records.WebAnsweredAsync("web_search", "beta", "https://api.example.test/", 302, null, null, failed: $"a redirect (302) to '{carried}', which reads as no address");
            await records.DeniedAsync("web_search", carried, Core.Agents.Runtime.AgentToolRuntime.SecretAddress);
            await records.WebDecidedAsync("web_search", "beta", "https://api.example.test/?q=a%2Fb", AgentPolicyAnswer.Allow);
        }

        var lines = File.ReadAllLines(Path.Combine(run.StepDirectory, AgentCallRecords.WebFileName)).Select(line => JsonNode.Parse(line)!).ToList();
        var denial = JsonNode.Parse(Assert.Single(File.ReadAllLines(Path.Combine(run.StepDirectory, AgentCallRecords.DenialsFileName))))!;

        Assert.Equal([Masked, Masked, "https://api.example.test/", "https://api.example.test/?q=a%2Fb"], lines.Select(line => line["address"]!.GetValue<string>()));
        Assert.Equal($"a redirect (302) to '{Masked}', which reads as no address", lines[2]["failed"]!.GetValue<string>());
        Assert.Equal(Masked, denial["subject"]!.GetValue<string>());
        Assert.Equal([Masked, Masked, "https://api.example.test/"], events.All.OfType<WebRequested>().Select(requested => requested.QueryOrAddress));
    }

    /// <summary>
    /// A source's part of a search is a line of its own - its kind, outcome, results and why, the query and every word
    /// masked - and an event; an answer the kind could not read is a notice too, naming the source and the kind's version.
    /// </summary>
    [Fact]
    public async Task ASourcesPart_IsALineAndAnEvent_AChangeANotice()
    {
        var records = Records(out var events, out var run, new Masking("s3cret"));
        var found = DssHarness.Core.Web.Search.WebSearchAnswer.Read([new("T", "https://t.example.test/", string.Empty)]);

        using (records)
        {
            await records.WebSearchedAsync(new("alpha", "json-api", 1, "group by", found, Withheld: 2, Cached: true, KeyMissing: "ALPHA_KEY s3cret is not in the slot"));
            await records.WebSearchedAsync(new("beta", "feed", 1, "q s3cret", DssHarness.Core.Web.Search.WebSearchAnswer.Changed("its answer is no feed: s3cret"), 0, false, null));
            await records.WebSearchedAsync(new("gamma", "feed", 1, "q", DssHarness.Core.Web.Search.WebSearchAnswer.Refused("past the step's bound"), 0, false, null));
        }

        var text = File.ReadAllText(Path.Combine(run.StepDirectory, AgentCallRecords.WebFileName));
        var lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => JsonNode.Parse(line)!).ToList();

        Assert.DoesNotContain("s3cret", text, StringComparison.Ordinal);
        Assert.All(lines, line => Assert.Equal(("searched", "web_search"), (line["line"]!.GetValue<string>(), line["tool"]!.GetValue<string>())));
        Assert.Equal(["alpha", "beta", "gamma"], lines.Select(line => line["by"]!.GetValue<string>()));
        Assert.Equal(("json-api", 1, "group by", "Ok", 1, 2, true), (lines[0]["kind"]!.GetValue<string>(), lines[0]["version"]!.GetValue<int>(), lines[0]["query"]!.GetValue<string>(), lines[0]["outcome"]!.GetValue<string>(), lines[0]["results"]!.GetValue<int>(), lines[0]["withheld"]!.GetValue<int>(), lines[0]["cached"]!.GetValue<bool>()));
        Assert.Equal("ALPHA_KEY *** is not in the slot", lines[0]["keyMissing"]!.GetValue<string>());
        Assert.Equal(("Changed", "its answer is no feed: ***"), (lines[1]["outcome"]!.GetValue<string>(), lines[1]["why"]!.GetValue<string>()));

        Assert.Equal(
            [new WebRequested("group by", AgentToolRunner.Harness, true), new WebRequested("q ***", AgentToolRunner.Harness, true), new WebRequested("q", AgentToolRunner.Harness, false)],
            events.All.OfType<WebRequested>().Select(@event => @event with { At = default, Seq = 0 }));
        Assert.Equal(
            "web-search source 'beta' answered what its kind 'feed' (version 1) could not read: its answer is no feed: ***",
            Assert.Single(events.All.OfType<Notice>()).Text);
    }

    /// <summary>A record opens its file at its first line: a step that refused nothing and asked no page has neither file.</summary>
    [Fact]
    public void ARecordsFiles_AreOpenedAtTheirFirstLine()
    {
        using (Records(out _, out var run))
        {
            Assert.False(File.Exists(Path.Combine(run.StepDirectory, AgentCallRecords.DenialsFileName)));
            Assert.False(File.Exists(Path.Combine(run.StepDirectory, AgentCallRecords.WebFileName)));
        }
    }

    /// <summary>
    /// An answer past a page whose lines head a block, abandoned before its end while neither its file begun nor its
    /// blocks' can be removed - each held, as on Windows - says both left, the blocks' then the file's, as an event of the
    /// call's marked as saying what was left (<see cref="Notice.SaysLeft"/>), for a one shot's person is told no other: never
    /// dropped with the answer, nor the blocks' lost from what the file's stop says beside its own. Red where an abandoned answer's writer is let go without a word (ResultLines.DisposeAsync), or a stop
    /// met beside another's keeps only its own leftover (StoppedLeavingException).
    /// </summary>
    [Fact]
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public async Task AnAbandonedAnswerWhoseFilesBegunAreHeld_SaysBothLeft_TheBlocksThenTheFile()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows refuses to remove a file held without its deletion shared.");

        var events = new RecordedEvents();
        var run = AgentRuns.Of(_temp.Combine("step"), _temp.Path);
        var held = new BegunHeld(new PhysicalFileSystem(FilePermissionsFactory.Create()));
        using var records = new AgentCallRecords(held, run, TimeProvider.System, events);
        var token = TestContext.Current.CancellationToken;

        try
        {
            await using (var abandoned = records.Lines("abandoned"))
            {
                await PastAPageAsync(abandoned, token);
            }

            var file = AgentCallRecords.ResultFile(run.StepDirectory, "abandoned");
            string Left(string begun, string of) => $"'{begun}', the temporary copy made for '{of}', could not be removed: The process cannot access the file '{begun}' because it is being used by another process";

            Assert.Equal(2, held.Begun.Count);
            Assert.Equal(
                [new Notice($"the answer written into '{file}' was abandoned before its end, and {Left(held.Begun[1], DssHarness.Core.Pages.TextBlocks.FileOf(file))}; and {Left(held.Begun[0], file)}") { SaysLeft = true }],
                events.All.OfType<Notice>());
        }
        finally
        {
            held.Release();
        }
    }

    /// <summary>
    /// An answer past a page whose lines head a block, abandoned before its end, whose writer ends of its own as the
    /// abandoning reaches it - a file failure, a refusal or a defect - while neither its file begun nor its blocks' can be
    /// removed, says that ending in its own words and both left after it, the blocks' then the file's, as an event of the
    /// call's (<see cref="Notice"/>), whatever ended it: never dropped with the answer, nor the blocks' lost from what the
    /// file's ending says beside its own. Red where a file failure met beside another keeps only its own leftover
    /// (TemporaryLeftException), a refusal's or a defect's leftover is read nowhere but in its words (TemporaryBeside.Left),
    /// or the writer's own ending is left unsaid (ResultLines.DisposeAsync).
    /// </summary>
    [Theory]
    [InlineData("file failure")]
    [InlineData("refusal")]
    [InlineData("defect")]
    public async Task AnAbandonedAnswerWhoseWriterEndsOfItsOwn_ItsFilesBegunHeld_SaysBothLeft_TheBlocksThenTheFile(string ending)
    {
        var events = new RecordedEvents();
        var run = AgentRuns.Of(_temp.Combine("step"), _temp.Path);
        var held = new EndingHeld(new PhysicalFileSystem(FilePermissionsFactory.Create()), () => WritersEnding(ending));
        using var records = new AgentCallRecords(held, run, TimeProvider.System, events);
        var token = TestContext.Current.CancellationToken;

        await using (var abandoned = records.Lines("abandoned"))
        {
            await PastAPageAsync(abandoned, token);
        }

        var file = AgentCallRecords.ResultFile(run.StepDirectory, "abandoned");
        string Left(string begun, string of) => $"'{begun}', the temporary copy made for '{of}', could not be removed: it is held";

        Assert.Equal(2, held.Begun.Count);
        Assert.Equal(
            [new Notice($"the answer written into '{file}' was abandoned before its end, its writer having ended of its own: {WritersWords(ending)}. Then, met beside it: {Left(held.Begun[1], DssHarness.Core.Pages.TextBlocks.FileOf(file))}; and {Left(held.Begun[0], file)}.") { SaysLeft = true }],
            events.All.OfType<Notice>());
    }

    /// <summary>
    /// An answer past a page whose lines head a block, abandoned before its end, whose writer ends of its own as the
    /// abandoning reaches it - a file failure, a refusal or a defect - its files begun all taken back, says that ending in
    /// its own words as an event of the call's (<see cref="Notice"/>), saying nothing left: a writer's ending nothing raised is said here or
    /// nowhere, whether or not it left anything. Red where an abandoned answer says its writer's ending only where it left
    /// something (ResultLines.DisposeAsync).
    /// </summary>
    [Theory]
    [InlineData("file failure")]
    [InlineData("refusal")]
    [InlineData("defect")]
    public async Task AnAbandonedAnswerWhoseWriterEndsOfItsOwn_ItsFilesTakenBack_SaysThatEnding(string ending)
    {
        var events = new RecordedEvents();
        var run = AgentRuns.Of(_temp.Combine("step"), _temp.Path);
        var taken = new EndingHeld(new PhysicalFileSystem(FilePermissionsFactory.Create()), () => WritersEnding(ending), held: false);
        using var records = new AgentCallRecords(taken, run, TimeProvider.System, events);
        var token = TestContext.Current.CancellationToken;

        await using (var abandoned = records.Lines("abandoned"))
        {
            await PastAPageAsync(abandoned, token);
        }

        Assert.Equal(
            [new Notice($"the answer written into '{AgentCallRecords.ResultFile(run.StepDirectory, "abandoned")}' was abandoned before its end, its writer having ended of its own: {WritersWords(ending)}.")],
            events.All.OfType<Notice>());
    }

    /// <summary>
    /// Writes into <paramref name="abandoned"/> a head and the lines of its block, past a page, then a head after it: a block
    /// ends where the next head begins and is handed to the file's writer then, so the writer begins the blocks' file beside
    /// the answer's. A block still open as its answer is abandoned is of no file.
    /// </summary>
    private static async Task PastAPageAsync(ResultLines abandoned, CancellationToken token)
    {
        await abandoned.HeadAsync("decl", token);

        foreach (var at in Enumerable.Range(0, (KeptResults.Room / 30) + 2))
        {
            await abandoned.BlockLineAsync($"  hit {at:D8} of the abandoned answer", token);
        }

        await abandoned.HeadAsync("another", token);
    }

    /// <summary>What a writer that ends of its own as its answer is abandoned ends by: a file failure, a refusal or a defect.</summary>
    private static Exception WritersEnding(string ending) => ending switch
    {
        "file failure" => new IOException("There is not enough space on the disk."),
        "refusal" => new DssHarness.Core.Results.HarnessException(DssHarness.Core.Results.HarnessExit.CommandFailed, "the answer is refused."),
        _ => new InvalidOperationException("a defect of the writer"),
    };

    /// <summary>The words of <see cref="WritersEnding"/>'s ending, without the full stop an abandoned answer's notice ends them with.</summary>
    private static string WritersWords(string ending) => ending switch
    {
        "file failure" => "There is not enough space on the disk",
        "refusal" => "the answer is refused",
        _ => "a defect of the writer",
    };

    /// <summary>
    /// An answer's file written again whose writing ends of its own - a page laid wrong - with characters still held by its
    /// writer, on a disk now full, raises that ending as it came: the writer's close after it, flushing them to the full
    /// disk, is no end of its own (TemporaryBeside.Written). Red where the writer is closed around the writing, its flush's
    /// failure raised in the ending's place (ResultLines.RewriteAsync).
    /// </summary>
    [Fact]
    public async Task ARewriteThatEndsOfItsOwn_RaisesWhatEndedIt_NeverItsWritersClose()
    {
        var run = AgentRuns.Of(_temp.Combine("step"), _temp.Path);
        var full = new FullAsItWritesFileSystem(new PhysicalFileSystem(FilePermissionsFactory.Create()));
        using var records = new AgentCallRecords(full, run, TimeProvider.System, new RecordedEvents());
        var token = TestContext.Current.CancellationToken;
        var ended = new InvalidOperationException("the page was laid wrong");

        await using var answer = records.Lines("long");

        // Lines all as long as the first, more of them than a page holds (KeptResults.Room): the answer passes a page, and
        // its file is what is written again.
        foreach (var at in Enumerable.Range(0, (KeptResults.Room / Hit(0).Length) + 2))
        {
            await answer.LineAsync(Hit(at), token);
        }

        await answer.EndAsync();
        Assert.NotNull(answer.File);
        full.Full = true;

        var raised = await Assert.ThrowsAsync<InvalidOperationException>(() => answer.RewriteAsync((_, into) =>
        {
            into.Write("a page begun");
            throw ended;
        }));

        Assert.Same(ended, raised);

        static string Hit(int at) => $"  hit {at:D8} of the answer";
    }

    /// <summary>
    /// An answer's file written again that the file system fails raises that failure as the call is told it: what failed
    /// keeping the answer, naming no path. Red where a rewrite's failure is raised in the
    /// system's words (ResultLines.RewriteAsync).
    /// </summary>
    [Fact]
    public async Task ARewriteTheFileSystemFails_IsRaisedAsTheAnswersOwnWriteIs_NeverInTheSystemsWords()
    {
        var events = new RecordedEvents();
        var run = AgentRuns.Of(_temp.Combine("step"), _temp.Path);
        var disk = new DeniedOnce(new PhysicalFileSystem(FilePermissionsFactory.Create()));
        using var records = new AgentCallRecords(disk, run, TimeProvider.System, events);
        var token = TestContext.Current.CancellationToken;

        await using var answer = records.Lines("long");

        foreach (var at in Enumerable.Range(0, (KeptResults.Room / 30) + 2))
        {
            await answer.LineAsync($"  hit {at:D8} of the long answer", token);
        }

        await answer.EndAsync();
        Assert.NotNull(answer.File);
        disk.Denied = true;

        var raised = await Assert.ThrowsAsync<DssHarness.Core.Pages.StoreWriteFailure>(() => answer.RewriteAsync((_, into) => into.Write("a page")));

        Assert.Equal("the system denied keeping its answer", raised.Message);
        Assert.Empty(events.All.OfType<Notice>());
    }

    /// <summary>A file system that denies every whole write once told to, the system's words naming its path.</summary>
    private sealed class DeniedOnce(IFileSystem inner) : PassThroughFileSystem(inner)
    {
        /// <summary>Whether a write is denied.</summary>
        public bool Denied { get; set; }

        public override void WriteAtomic(string path, Action<Stream> write, CancellationToken cancellationToken)
        {
            if (Denied)
            {
                throw new UnauthorizedAccessException($"Access to the path '{path}' is denied.");
            }

            base.WriteAtomic(path, write, cancellationToken);
        }
    }

    /// <summary>
    /// An answer whose writer failed - a full disk, its file begun held so it cannot be removed - raises that failure to the
    /// line handed after it, as the call is told it: what failed keeping the answer, naming no path; the file begun is named
    /// once, for a person (<see cref="Notice"/>), and, abandoned then, the answer says nothing more. Red where an abandoned
    /// answer says its writer's leftover whether or not a line raised it already (ResultLines.DisposeAsync), where the
    /// failure is raised in the system's words, or where what it left is dropped (ResultLines.UnkeptAsync).
    /// </summary>
    [Fact]
    public async Task AnAnswerWhoseWritersFailureALineRaised_SaysNothingMoreWhenAbandoned()
    {
        var events = new RecordedEvents();
        var run = AgentRuns.Of(_temp.Combine("step"), _temp.Path);
        var failing = new FailingHeld(new PhysicalFileSystem(FilePermissionsFactory.Create()));
        using var records = new AgentCallRecords(failing, run, TimeProvider.System, events);
        var token = TestContext.Current.CancellationToken;
        var file = AgentCallRecords.ResultFile(run.StepDirectory, "abandoned");

        await using (var abandoned = records.Lines("abandoned"))
        {
            // Past a page, and past every piece the writer's queue holds: a line handed once the writer failed raises it.
            var raised = await Assert.ThrowsAsync<DssHarness.Core.Pages.StoreWriteFailure>(async () =>
            {
                foreach (var at in Enumerable.Range(0, (KeptResults.Room / 30) + 2 + 512))
                {
                    await abandoned.LineAsync($"  hit {at:D8} of the abandoned answer", token);
                }
            });

            Assert.Equal($"the file system failed keeping its answer (code 0x{new IOException().HResult:X8})", raised.Message);
        }

        Assert.Equal(
            [new Notice($"the answer written into '{file}' could not be kept, and '{failing.Begun}', the temporary copy made for '{file}', could not be removed: it is held") { SaysLeft = true }],
            events.All.OfType<Notice>());
    }

    /// <summary>
    /// A file system whose every whole write runs its writer on a stream of its own and, where the writer ends as the answer
    /// is abandoned, ends by what <paramref name="ending"/> makes in its place - an ending of the write's own - and
    /// otherwise by what the writer raised; and whose temporary cannot be removed, as a holder keeps one, where
    /// <paramref name="held"/> says so, and is taken back otherwise: each named in the order begun.
    /// </summary>
    private sealed class EndingHeld(IFileSystem inner, Func<Exception> ending, bool held = true) : PassThroughFileSystem(inner)
    {
        /// <summary>Each temporary begun, in the order begun.</summary>
        public List<string> Begun { get; } = [];

        public override void WriteAtomic(string path, Action<Stream> write, CancellationToken cancellationToken)
        {
            var temporary = TemporaryBeside.For(path);
            Exception ended;

            Begun.Add(temporary);

            try
            {
                using var stream = new MemoryStream();
                write(stream);
                ended = new InvalidOperationException("the answer was to be abandoned, and its writer returned");
            }
            catch (OperationCanceledException abandoned) when (abandoned is not DssHarness.Core.Results.StoppedLeavingException)
            {
                ended = ending();
            }
            catch (Exception raised)
            {
                ended = raised;
            }

            TemporaryBeside.TakeBack(ended, temporary, path, () =>
            {
                if (held)
                {
                    throw new IOException("it is held");
                }
            });

            // Reached where the temporary was taken back: what ended the write is raised as it came.
            throw ended;
        }
    }

    /// <summary>
    /// A file system whose every whole write fails at once with a full disk, its temporary begun held so it cannot be
    /// removed (<see cref="Begun"/>).
    /// </summary>
    private sealed class FailingHeld(IFileSystem inner) : PassThroughFileSystem(inner)
    {
        /// <summary>The temporary begun last.</summary>
        public string? Begun { get; private set; }

        public override void WriteAtomic(string path, Action<Stream> write, CancellationToken cancellationToken)
        {
            var full = new IOException("There is not enough space on the disk.");

            Begun = TemporaryBeside.For(path);
            TemporaryBeside.TakeBack(full, Begun, path, () => throw new IOException("it is held"));

            // Never reached: the temporary is held, so its take-back raises.
            throw full;
        }
    }

    /// <summary>
    /// A file system whose every whole write holds its file begun open as it is begun, as another program would on Windows,
    /// so it cannot be removed: each named in the order begun.
    /// </summary>
    private sealed class BegunHeld(IFileSystem inner) : PassThroughFileSystem(inner)
    {
        private readonly List<FileStream> _holders = [];

        /// <summary>Each file begun, in the order begun.</summary>
        public List<string> Begun { get; } = [];

        public override void WriteAtomic(string path, Action<Stream> write, CancellationToken cancellationToken)
            => base.WriteAtomic(path, written =>
            {
                var begun = ((FileStream)written).Name;

                Begun.Add(begun);
                _holders.Add(new FileStream(begun, FileMode.Open, FileAccess.Read, FileShare.ReadWrite));
                write(written);
            }, cancellationToken);

        /// <summary>Lets every file begun go.</summary>
        public void Release()
        {
            foreach (var holder in _holders)
            {
                holder.Dispose();
            }
        }
    }

    private AgentCallRecords Records(out RecordedEvents events, out AgentRun run, ILineMask? mask = null, IReadOnlyList<AgentCapability>? capabilities = null)
    {
        events = new RecordedEvents();
        run = AgentRuns.Of(_temp.Combine("step"), _temp.Path, mask: mask, ground: PolicyGrounds.Of(_temp.Path, [_temp.Path], [_temp.Path], [], [], [], capabilities: capabilities));
        return new AgentCallRecords(new PhysicalFileSystem(FilePermissionsFactory.Create()), run, TimeProvider.System, events);
    }
}
