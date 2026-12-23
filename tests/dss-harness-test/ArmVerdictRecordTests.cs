using System.Text.Json;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Mutations;
using DssHarness.Core.Repository;
using DssHarness.Core.Sync;
using DssHarness.Core.Waiting;
using DssHarness.Core.Worktrees;

namespace DssHarness.Tests;

/// <summary>
/// The record of verdicts: one file to a leg in the main checkout, an arm's entries one to a key and at most eight, the
/// tables they name written with the first and removed with the last, merged under the file's mutex so two sweeps lose
/// nothing, and a record that cannot be read never written.
/// </summary>
public sealed class ArmVerdictRecordTests : IDisposable
{
    private const string Leg = "native";

    private static readonly DateTimeOffset Noon = new(2026, 10, 12, 12, 0, 0, TimeSpan.Zero);

    private readonly TempDirectory _temp = new();
    private readonly HarnessFactory _harness = new();

    public ArmVerdictRecordTests()
    {
        Layout = new HarnessLayout(_temp.Combine("main"), _temp.Combine("main"));
        Record = new ArmVerdictRecord(_harness.FileSystem, Layout);
    }

    private HarnessLayout Layout { get; }

    private ArmVerdictRecord Record { get; }

    public void Dispose() => _temp.Dispose();

    /// <summary>
    /// A record that cannot be written stops the sweep's recording: one warning naming the file and why, once on the
    /// leg's line, and nothing retried - the arm's verdict stands as it was reached, and nothing of the record is the
    /// arm's.
    /// </summary>
    [Fact]
    public void ARecordThatCannotBeWritten_StopsRecording_SaidOnce()
    {
        var sink = new RecordSink(Record, Leg, _harness.Output, MutationService.CommandName);
        var table = Table("fixture_tests", "src/fixture.cpp");
        var file = Record.FileOf(Leg);

        // A file where the record's directory would be: nothing of it can be made.
        Directory.CreateDirectory(Path.GetDirectoryName(Layout.MutationRecordDirectory)!);
        File.WriteAllText(Layout.MutationRecordDirectory, "in the way");

        sink.Judged("charge", Verdict("passed", "k1", Noon, table), [table]);
        sink.Judged("floor", Verdict("passed", "k2", Noon, table), [table]);

        Assert.Single(_harness.StandardError.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries));
        Assert.StartsWith(
            $"check-mutations: WARN - '{file}' could not be written, so this sweep records no verdict of '{Leg}' from arm 'charge' on:",
            _harness.StandardError.ToString().TrimEnd('\r', '\n'),
            StringComparison.Ordinal);
        Assert.StartsWith(
            $"its verdicts from arm 'charge' on were not recorded: '{file}' could not be written:",
            sink.Unrecorded,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A later verdict on a key replaces the arm's entry on that key, whatever either verdict was - a passed followed by
    /// anything else on the same key is no longer a passed - and stands as the newest.
    /// </summary>
    [Fact]
    public void ALaterVerdictOnTheSameKey_ReplacesAPassed()
    {
        Assert.Null(Record.Merge(Leg, "charge", Verdict("passed", "k1", Noon), []));
        Assert.Null(Record.Merge(Leg, "charge", Verdict("passed", "k2", Noon.AddMinutes(1)), []));
        Assert.Null(Record.Merge(Leg, "charge", Verdict("violated", "k1", Noon.AddMinutes(2)), []));

        Assert.Equal([("passed", "k2"), ("violated", "k1")], Entries("charge"));

        Assert.Null(Record.Merge(Leg, "charge", Verdict("passed", "k1", Noon.AddMinutes(3)), []));

        Assert.Equal([("passed", "k2"), ("passed", "k1")], Entries("charge"));
    }

    /// <summary>
    /// A verdict on another key is kept beside the arm's others, in their order in the log - never by when it was reached,
    /// which a host whose clock steps may say out of order. A verdict with no key replaces the arm's entry with no key, as
    /// one on a key replaces that key's.
    /// </summary>
    [Fact]
    public void AVerdictOnAnotherKey_IsKeptBesideIt_InTheLogsOrder()
    {
        for (var index = 1; index <= 9; index++)
        {
            // Each reached earlier than the one before, by the clock.
            Assert.Null(Record.Merge(Leg, "charge", Verdict("passed", $"k{index}", Noon.AddHours(-index)), []));
        }

        Assert.Equal([.. Enumerable.Range(1, 9).Select(index => ("passed", $"k{index}"))], Entries("charge"));

        Assert.Null(Record.Merge(Leg, "floor", Verdict("failed", null, Noon), []));
        Assert.Null(Record.Merge(Leg, "floor", Verdict("passed", "k1", Noon), []));
        Assert.Null(Record.Merge(Leg, "floor", Verdict("poisoned", null, Noon), []));

        Assert.Equal([("passed", "k1"), ("poisoned", null)], Entries("floor"));
        Assert.Equal("a file it reads is gone", Record.Read(Leg).Arms["floor"][^1].KeyUnread);
    }

    /// <summary>
    /// Every verdict entry is kept: a year of daily sweeps, each judging an arm on a key of its own, leaves all 365 of its
    /// entries in the record, oldest first, each a line of the log - none dropped to a count of the code's own, and none of
    /// them rewritten to add the next. Red with the eight kept per arm put back.
    /// </summary>
    [Fact]
    public void AYearOfVerdicts_IsKept()
    {
        var day = new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);

        for (var index = 0; index < 365; index++)
        {
            Assert.Null(Record.Merge(Leg, "charge", Verdict(index % 7 == 0 ? "violated" : "passed", $"day{index}", day.AddDays(index)), []));
        }

        var kept = Record.Read(Leg).Arms["charge"];

        Assert.Equal(365, kept.Count);
        Assert.Equal([.. Enumerable.Range(0, 365).Select(index => $"day{index}")], kept.Select(entry => entry.Key));
        Assert.Equal([.. Enumerable.Range(0, 365).Select(index => day.AddDays(index))], kept.Select(entry => entry.At));

        // The header and one line to each verdict: every change appended its own, and nothing else was written.
        Assert.Equal(366, File.ReadAllLines(Record.FileOf(Leg)).Length);
    }

    /// <summary>
    /// What one change of a leg's record reads and writes of its log is the same however much the log holds, to the byte: the
    /// lines it adds, and the one line that says the log is still the one it was read of.
    /// </summary>
    [Fact]
    public void WhatAChangeOfTheRecordCosts_IsTheSame_HoweverMuchItHolds()
    {
        var costs = new List<(long Read, long Written)>();

        foreach (var held in new[] { 10, 1_000, 10_000 })
        {
            var leg = $"leg{held:D5}";
            var files = new CountedFiles(_harness.FileSystem);
            var record = new ArmVerdictRecord(files, Layout);
            var log = Path.GetFileName(record.FileOf(leg));

            Holding(record, leg, held);
            Assert.Null(record.Merge(leg, "charge", Verdict("passed", "a", Noon), []));
            files.Forget();

            Assert.Null(record.Merge(leg, "charge", Verdict("passed", "b", Noon), []));

            costs.Add((files.ReadFrom(log), files.WrittenTo(log)));
            Assert.Equal(new FileInfo(record.FileOf(leg)).Length, File.ReadAllLines(record.FileOf(leg)).Sum(line => line.Length + 1L));
            Assert.Equal(File.ReadAllLines(record.FileOf(leg))[^1].Length + 1, costs[^1].Written);
            Assert.Equal(held + 2, record.Read(leg).Arms["charge"].Count);
        }

        Assert.Single(costs.Distinct());
    }

    /// <summary>
    /// An arm's entries are read back in work linear in the lines that made them - each recorded twice on its key, then marked
    /// as verified - one to a key, in the order of the later of the two.
    /// </summary>
    [Fact]
    public void AnArmsEntries_AreReadInWorkLinearInItsLines()
        => LinearWork.Holds(
            size =>
            {
                var leg = $"leg{size}";
                var by = new RecordedRun("20261013-090000-0c11aa02", Noon.AddHours(1));

                Holding(Record, leg, size);
                Holding(Record, leg, size);
                Assert.Null(Record.Verified(leg, Enumerable.Range(0, 1).ToDictionary(_ => "charge", _ => "k0"), by));

                var lines = File.ReadAllLines(Record.FileOf(leg));

                File.AppendAllText(
                    Record.FileOf(leg),
                    string.Concat(Enumerable.Range(1, size - 1).Select(n => lines[^1].Replace("\"k0\"", $"\"k{n}\"", StringComparison.Ordinal) + "\n")));

                return () =>
                {
                    var entries = Record.Read(leg).Arms["charge"];

                    Assert.Equal(Enumerable.Range(0, size).Select(n => $"k{n}"), entries.Select(entry => entry.Key));
                    Assert.All(entries, entry => Assert.Equal(by, entry.Verified));
                };
            },
            200);

    /// <summary>
    /// What a writer that stopped part way left at the log's end - a line half written, or what a power loss left of the
    /// lines a change put on the disk together, which begins at the first NUL though whole lines follow it - is set aside by a
    /// record that read the log before and by one that did not, which change nothing of it, and cut by the next change: the
    /// leg's verdicts before it all stand, and the record is never unreadable for it.
    /// </summary>
    [Theory]
    [InlineData("{\"arm\":\"floor\",\"entry\":{")]
    [InlineData("{\"arm\":\"floor\",\"en\0\0\0\0\0\0")]
    [InlineData("\0\0\0\0\n{\"arm\":\"charge\",\"key\":\"k1\",\"verified\":{\"run\":\"r\",\"at\":\"2026-10-12T12:00:00+00:00\"}}\n")]
    public void WhatAStoppedWriterLeft_IsSetAside_AndCutByTheNextChange(string left)
    {
        Assert.Null(Record.Merge(Leg, "charge", Verdict("passed", "k1", Noon), []));

        var file = Record.FileOf(Leg);
        var whole = File.ReadAllText(file);
        var another = new ArmVerdictRecord(_harness.FileSystem, Layout);

        File.AppendAllText(file, left);

        Assert.All(new[] { Record, another }, record => Assert.Null(Assert.Single(record.Read(Leg).Arms["charge"]).Verified));
        Assert.Equal(whole + left, File.ReadAllText(file));

        Assert.Null(Record.Merge(Leg, "charge", Verdict("violated", "k2", Noon), []));
        Assert.Null(another.Merge(Leg, "charge", Verdict("passed", "k3", Noon), []));

        Assert.StartsWith(whole + "{\"arm\":\"charge\",\"entry\":{\"verdict\":\"violated\"", File.ReadAllText(file), StringComparison.Ordinal);
        Assert.Equal(4, File.ReadAllLines(file).Length);
        Assert.Equal([("passed", "k1"), ("violated", "k2"), ("passed", "k3")], Entries("charge"));
    }

    /// <summary>
    /// The whole document an earlier build kept a leg's verdicts in is carried into the log by the leg's first change, and
    /// left as it was: the log is on the disk, every byte of it, before it stands, for from then on the document is not read.
    /// </summary>
    [Fact]
    public void TheWholeDocumentAnEarlierBuildKept_IsCarriedIntoTheLog_OnTheDiskBeforeItStands()
    {
        const string held = """{ "format": 1, "leg": "native", "arms": { "charge": [ { "verdict": "passed", "run": "r1", "at": "2026-10-12T14:58:11Z", "sweptIn": "the main checkout" } ] }, "tables": {} }""";
        var document = Record.DocumentOf(Leg);
        var files = new PutsSeen(_harness.FileSystem);

        Directory.CreateDirectory(Path.GetDirectoryName(document)!);
        File.WriteAllText(document, held);

        Assert.Null(new ArmVerdictRecord(files, Layout).Merge(Leg, "floor", Verdict("passed", "k1", Noon), []));

        var lines = File.ReadAllLines(Record.FileOf(Leg));
        var made = System.Text.Encoding.UTF8.GetByteCount($"{lines[0]}\n{lines[1]}\n");
        var name = Path.GetFileName(Record.FileOf(Leg));

        Assert.Equal(3, lines.Length);
        Assert.Equal([$"{name} on the disk, {made} bytes", $"{name} put"], files.Done.Where(done => done.StartsWith(Leg, StringComparison.Ordinal)));
        Assert.Equal(held, File.ReadAllText(document));
        Assert.Equal(["charge", "floor"], Record.Read(Leg).Arms.Keys.Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// A record deleted and begun again by another process while a sweep of the leg goes on is read anew, though the new log
    /// is longer than what was read of the first and a line of it ends at the same byte: so the sweep's next entry brings the
    /// index of the table it names, which the first log held and the second does not.
    /// </summary>
    [Fact]
    public void ARecordBegunAgainByAnother_IsReadAnew_HoweverAlikeTheTwoLogsAre()
    {
        var (table, other) = (Table("fixture_tests", "src/fixture.cpp"), Table("fixture_cases", "src/fixture.cpp"));
        var another = new ArmVerdictRecord(_harness.FileSystem, Layout);
        var file = Record.FileOf(Leg);

        Assert.Null(Record.Merge(Leg, "charge", Verdict("passed", "k1", Noon, table), [table]));
        var first = new FileInfo(file).Length;

        File.Delete(file);
        Assert.Null(another.Merge(Leg, "charge", Verdict("passed", "k1", Noon, other), [other]));
        Assert.Equal(first, new FileInfo(file).Length);
        Assert.Null(another.Merge(Leg, "depth", Verdict("passed", "k2", Noon, other), [other]));

        Assert.Null(Record.Merge(Leg, "floor", Verdict("passed", "k3", Noon, table), [table]));

        var read = Record.Read(Leg);

        Assert.Equal(["charge", "depth", "floor"], read.Arms.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(new[] { table.Digest(), other.Digest() }.Order(StringComparer.Ordinal), read.Tables.Keys.Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// A log another program holds as a verdict is recorded - one that looks at it, and shares no writing of it - is waited
    /// for, each wait told to the running operation's teller, and no verdict of the sweep is lost to it.
    /// </summary>
    [Fact]
    public void ALogAnotherProgramHolds_IsWaitedFor_AndTheVerdictIsRecorded()
    {
        var files = new EntryLogTests.HeldLog(_harness.FileSystem, () => new AppendFileHeldException("another writer holds its claim.", new IOException("held"))) { Refusals = 2 };
        var sink = new RecordSink(new ArmVerdictRecord(files, Layout), Leg, _harness.Output, MutationService.CommandName);
        var told = new List<string>();

        using (Waits.TellingTo(wait => told.Add(wait.Line())))
        {
            sink.Judged("charge", Verdict("passed", "k1", Noon), []);
        }

        Assert.Null(sink.Unrecorded);
        Assert.Empty(_harness.StandardError.ToString());
        Assert.Equal((3, 2), (files.Openings, told.Count));
        Assert.StartsWith($"waits for '{Record.FileOf(Leg)}' to be opened for writing: another program holds it (another writer holds its claim)", told[0], StringComparison.Ordinal);
        Assert.Equal([("passed", "k1")], Entries("charge"));
    }

    /// <summary>
    /// A log another program holds as a verdict is recorded is waited for whatever stop came, as the record's whole writes
    /// stand: a sweep interrupted while it waits keeps the verdict it judged, recorded once the holder lets go - never one
    /// lost to the stop of its work, unsaid.
    /// </summary>
    [Fact]
    public void ALogHeldAsAnInterruptedSweepRecordsAVerdict_IsWaitedFor_AndTheVerdictIsKept()
    {
        using var interrupted = new CancellationTokenSource();
        var files = new EntryLogTests.HeldLog(_harness.FileSystem, () => new AppendFileHeldException("another writer holds its claim.", new IOException("held"))) { Refusals = 2 };
        var sink = new RecordSink(new ArmVerdictRecord(files, Layout), Leg, _harness.Output, MutationService.CommandName);

        interrupted.Cancel();

        using (FileHolds.StoppedBy(interrupted.Token))
        {
            sink.Judged("charge", Verdict("passed", "k1", Noon), []);
        }

        Assert.Null(sink.Unrecorded);
        Assert.Equal(3, files.Openings);
        Assert.Equal([("passed", "k1")], Entries("charge"));
    }

    /// <summary>
    /// A verdict is said to be recorded only once its line is on the disk: where the disk fails at that, the sweep says from
    /// which arm on its verdicts were not recorded.
    /// </summary>
    [Fact]
    public void AVerdictTheDiskFailedAt_IsNotSaidToBeRecorded()
    {
        var files = new FailingFlushes(_harness.FileSystem) { Failing = true };
        var sink = new RecordSink(new ArmVerdictRecord(files, Layout), Leg, _harness.Output, MutationService.CommandName);

        sink.Judged("charge", Verdict("passed", "k1", Noon), []);

        Assert.StartsWith(
            $"its verdicts from arm 'charge' on were not recorded: '{Record.FileOf(Leg)}' could not be written: {FailingFlushes.Why}",
            sink.Unrecorded,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// An arm is one arm however its id's letters are cased, and its entries are kept under the spelling it was last
    /// recorded by.
    /// </summary>
    [Fact]
    public void AnArmsEntries_AreKeptUnderItsLastSpelling_HoweverItsIdIsCased()
    {
        Assert.Null(Record.Merge(Leg, "charge", Verdict("passed", "k1", Noon), []));
        Assert.Null(Record.Merge(Leg, "Charge", Verdict("passed", "k2", Noon), []));

        var read = Record.Read(Leg);

        Assert.Equal(["Charge"], read.Arms.Keys);
        Assert.Equal(2, read.Arms["charge"].Count);
    }

    /// <summary>
    /// What an entry is written as reads back as it was: its key the digest of what it was judged on, a kind of row the
    /// arm has none of and a developer environment its toolchain names none of left out, and read as nothing.
    /// </summary>
    [Fact]
    public void AnEntry_ReadsBackAsItWasWritten_ItsKeyItsPartsAndItsCauses()
    {
        var table = Table("fixture_tests", "src/fixture.cpp");
        var written = Verdict("passed", null, Noon, table) with { Verified = new RecordedRun("20261012-171455-0c11aa02", Noon.AddHours(5)) };

        written = written with { Key = written.JudgedOn!.Key(), KeyUnread = null };

        Assert.Null(Record.Merge(Leg, "charge", written, [table]));

        var read = Assert.Single(Record.Read(Leg).Arms["charge"]);

        Assert.Equal(written.JudgedOn!.Key(), read.JudgedOn!.Key());
        Assert.Equal(written.Key, read.Key);
        Assert.Equal(JsonSerializer.Serialize(written, JsonStateFile.Options), JsonSerializer.Serialize(read, JsonStateFile.Options));
        Assert.Null(read.JudgedOn.Rows.C);
        Assert.Null(read.JudgedOn.DeveloperEnvironment);
        var index = table.Index();

        Assert.Equal(index, Record.Read(Leg).Tables[table.Digest()] with { Fetched = index.Fetched });
    }

    /// <summary>
    /// Two sweeps recording at once - of one leg, from two trees, each its own process's worth of merges, interleaved - lose
    /// no verdict: each change is one read, merge and write under the file's mutex, entries merged by arm and key.
    /// </summary>
    [Fact]
    public async Task TwoSweepsRecordingAtOnce_LoseNoVerdict()
    {
        var sweeps = new[] { new ArmVerdictRecord(_harness.FileSystem, Layout), new ArmVerdictRecord(_harness.FileSystem, Layout) };
        var table = Table("fixture_tests", "src/fixture.cpp");

        await Task.WhenAll(Enumerable.Range(0, 40).Select(index => Task.Run(
            () => Assert.Null(sweeps[index % 2].Merge(Leg, $"arm-{index / 2}", Verdict("passed", $"tree-{index % 2}", Noon, table), [table])),
            TestContext.Current.CancellationToken)));

        var read = Record.Read(Leg);

        Assert.Equal(20, read.Arms.Count);
        Assert.All(read.Arms.Values, entries => Assert.Equal(["tree-0", "tree-1"], entries.Select(entry => entry.Key).Order(StringComparer.Ordinal)));
        Assert.True(File.Exists(Record.TableFile(Leg, table.Digest())));
    }

    /// <summary>
    /// A table is written with the first entry that names it - never one no entry names - indexed beside the entries by the
    /// digests of its parts, and kept: written once under its digest, it stays though no live entry names it any more.
    /// </summary>
    [Fact]
    public void ATable_IsWrittenWithTheFirstEntryThatNamesIt_AndKept()
    {
        var shared = Table("fixture", "src/fixture.cpp");
        var other = Table("fixture_tests", "src/tests.cpp");
        var unnamed = Table("unnamed", "src/unnamed.cpp");

        Assert.Null(Record.Merge(Leg, "charge", Verdict("passed", "k1", Noon, shared), [shared, unnamed]));

        Assert.Equal(JsonSerializer.Serialize(shared, JsonStateFile.Options) + "\n", File.ReadAllText(Record.TableFile(Leg, shared.Digest())));
        Assert.False(File.Exists(Record.TableFile(Leg, unnamed.Digest())));
        Assert.Equal([shared.Digest()], Record.Read(Leg).Tables.Keys);

        Assert.Null(Record.Merge(Leg, "floor", Verdict("passed", "k1", Noon, shared), [shared]));
        Assert.Null(Record.Merge(Leg, "charge", Verdict("violated", "k1", Noon, other), [other]));

        // The floor's entry still names it.
        Assert.True(File.Exists(Record.TableFile(Leg, shared.Digest())));

        Assert.Null(Record.Merge(Leg, "floor", Verdict("passed", "k1", Noon, other), [other]));

        // A table is written once and kept: the entries that once named it are gone, and the table stays for the record's
        // life - its history's to read, not the newest entry's alone.
        Assert.True(File.Exists(Record.TableFile(Leg, shared.Digest())));
        Assert.True(File.Exists(Record.TableFile(Leg, other.Digest())));
        Assert.Equal([shared.Digest(), other.Digest()], Record.Read(Leg).Tables.Keys);
        var index = other.Index();

        Assert.Equal(index, Record.Read(Leg).Tables[other.Digest()] with { Fetched = index.Fetched });
    }

    /// <summary>
    /// A table is read back by the digest an entry names it by, as it was recorded; one that is gone, cannot be read, or
    /// holds a table of another digest is no table, and says which.
    /// </summary>
    [Fact]
    public void ATable_IsReadBackByItsDigest_AndOneGoneUnreadableOrOfAnotherDigestSaysSo()
    {
        var table = Table("fixture", "src/fixture.cpp");
        var other = Table("fixture_tests", "src/tests.cpp");
        var file = Record.TableFile(Leg, table.Digest());

        Assert.Null(Record.Merge(Leg, "charge", Verdict("passed", "k1", Noon, table), [table]));

        var read = Record.Table(Leg, table.Digest());

        Assert.Null(read.Unread);
        Assert.Equal(table.Digest(), read.Table!.Digest());

        File.WriteAllText(file, JsonSerializer.Serialize(other, JsonStateFile.Options));

        Assert.Equal(
            (null, $"'{file}' holds a table of another digest, {other.Digest()}"),
            (Record.Table(Leg, table.Digest()).Table, Record.Table(Leg, table.Digest()).Unread));

        File.WriteAllText(file, "{ \"target\":");

        Assert.StartsWith($"'{file}' cannot be read: ", Record.Table(Leg, table.Digest()).Unread, StringComparison.Ordinal);

        File.Delete(file);

        Assert.Equal(
            (null, $"'{file}', which an entry names, is gone"),
            (Record.Table(Leg, table.Digest()).Table, Record.Table(Leg, table.Digest()).Unread));
    }

    /// <summary>
    /// A record that cannot be read - a log line that is not JSON, one holding a member this build does not know, the
    /// retired whole document so held where no log is there yet - or a log a newer build wrote is never written: a sweep
    /// handing it verdicts says so once, as a warning naming the file it read and what to do, and once more on the leg's
    /// line, and records none.
    /// </summary>
    [Theory]
    [InlineData("{ \"format\": 2, \"leg\": \"native\", \"arms\":\n", false, null)]
    [InlineData("{ \"format\": 2, \"leg\": \"native\", \"shards\": [] }\n", false, null)]
    [InlineData("{ \"format\": 3, \"leg\": \"native\", \"shards\": [] }\n", false, 3)]
    [InlineData("{ \"format\": 1, \"leg\": \"native\", \"arms\":", true, null)]
    [InlineData("{ \"format\": 1, \"leg\": \"native\", \"arms\": {}, \"tables\": {}, \"shards\": [] }", true, null)]
    public void ARecordThatCannotBeRead_OrOfANewerFormat_IsNeverWritten_AndSaysSoOnce(string held, bool document, int? newer)
    {
        var file = document ? Record.DocumentOf(Leg) : Record.FileOf(Leg);
        var table = Table("fixture_tests", "src/fixture.cpp");

        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, held);

        var sink = new RecordSink(Record, Leg, _harness.Output, MutationService.CommandName);

        sink.Judged("charge", Verdict("passed", "k1", Noon, table), [table]);
        sink.Judged("floor", Verdict("passed", "k2", Noon, table), [table]);

        Assert.Equal(held, File.ReadAllText(file));
        Assert.Equal(document, !File.Exists(Record.FileOf(Leg)));
        Assert.False(Directory.Exists(Record.TablesOf(Leg)));

        var warnings = _harness.StandardError.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries);
        var warning = Assert.Single(warnings);

        if (newer is { } format)
        {
            Assert.Equal(format, Record.Read(Leg).Unread?.Format);
            Assert.Equal(
                $"check-mutations: WARN - '{file}' was written by a newer {ToolPackage.Id} (format 3; this one reads 2), so every arm of "
                + $"'native' is pending and this sweep records none. Update the tool (update-tool).",
                warning.TrimEnd('\r'));
            Assert.Equal($"none of its verdicts was recorded: '{file}' was written by a newer {ToolPackage.Id}", sink.Unrecorded);
        }
        else
        {
            var why = Record.Read(Leg).Unread?.Why;

            Assert.Equal($"it holds what no build of {ToolPackage.Id} writes - another build wrote it, or a hand changed it", why);
            Assert.Equal(
                $"check-mutations: WARN - '{file}' cannot be read, so every arm of 'native' is pending and this sweep records none: {why}. "
                + "Delete it to start that leg's record again.",
                warning.TrimEnd('\r'));
            Assert.Equal($"none of its verdicts was recorded: '{file}' cannot be read", sink.Unrecorded);
        }
    }

    /// <summary>
    /// A record a hand damaged - an arm's entries or a table's index turned to null, a null inside an arm's entries, an
    /// entry given a key and nothing it was judged on, a null inside what it was judged on where no null goes - is refused
    /// as unreadable, naming the file and what to do, never reaching a comparison of it as a crash: the retired whole
    /// document, read where no log is there yet, as surely as the log.
    /// </summary>
    [Theory]
    [InlineData("""{ "format": 1, "leg": "native", "arms": { "charge": null }, "tables": {} }""", "it holds no list of entries for arm 'charge'")]
    [InlineData("""{ "format": 1, "leg": "native", "arms": { "charge": [null] }, "tables": {} }""", "it holds what no build of DssHarness writes - another build wrote it, or a hand changed it")]
    [InlineData("""{ "format": 1, "leg": "native", "arms": {}, "tables": { "77a0": null } }""", "it holds no table index for '77a0'")]
    [InlineData("""{ "format": 1, "leg": "native", "arms": { "charge": [ { "verdict": "passed", "run": "r1", "at": "2026-10-12T14:58:11Z", "sweptIn": "the main checkout", "key": "k1" } ] }, "tables": {} }""", "it holds an entry of arm 'charge' with the key 'k1' and nothing it was judged on")]
    [InlineData(DamagedBuilt, "it holds an entry of arm 'charge' whose target 'lib_tests' is named by no digest")]
    [InlineData(DamagedRunRead, "it holds an entry of arm 'charge' whose run-time read 'data/golden.txt' is named by no hash")]
    [InlineData(DamagedCompiler, "it holds what no build of DssHarness writes - another build wrote it, or a hand changed it")]
    [InlineData(DamagedRows, "it holds what no build of DssHarness writes - another build wrote it, or a hand changed it")]
    [InlineData(DamagedHost, "it holds what no build of DssHarness writes - another build wrote it, or a hand changed it")]
    [InlineData(DamagedSettings, "it holds what no build of DssHarness writes - another build wrote it, or a hand changed it")]
    public void ARecordAHandDamaged_IsRefusedAsUnreadable_NamingWhatIsWrong(string held, string why)
    {
        var file = Record.DocumentOf(Leg);

        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, held);

        var unread = Record.Read(Leg).Unread;

        Assert.NotNull(unread);
        Assert.Null(unread.Format);
        Assert.Equal(why, unread.Why);
        Assert.StartsWith($"'{file}' cannot be read, so every arm of 'native' is pending", unread.Warning(file, Leg, sweep: false), StringComparison.Ordinal);
        Assert.EndsWith("Delete it to start that leg's record again.", unread.Warning(file, Leg, sweep: false), StringComparison.Ordinal);

        // And it never reaches a comparison: a sweep under --pending weighing the arm is told the record cannot be read.
        var weighed = Record.ArmsOf(Leg, ["charge"]);

        Assert.Equal(why, weighed.Unread?.Why);
        Assert.Empty(weighed.Arms);
    }

    /// <summary>The entry every damaged judgement is written around: a verdict with a key, judged on a whole <c>judgedOn</c>.</summary>
    private const string EntryHead =
        """{ "format": 1, "leg": "native", "arms": { "charge": [ { "verdict": "passed", "run": "r1", "at": "2026-10-12T14:58:11Z", "sweptIn": "the main checkout", "key": "k1", "judgedOn": """;

    /// <summary>The record's tail after the judgement: the entry's list, the arm's, the tables and the document's.</summary>
    private const string EntryTail = """ } ] }, "tables": {} }""";

    /// <summary>An entry whose target's table is named by no digest: <c>"built": {"lib_tests": null}</c>.</summary>
    private const string DamagedBuilt = EntryHead
        + """{ "judge": 2, "rows": { "a": "rows" }, "texts": {}, "sites": {}, "built": { "lib_tests": null }, "compilers": [], "developerEnvironment": null, "settings": { "build": "b", "run": "r", "judge": "j" }, "runReads": {}, "host": "local" }"""
        + EntryTail;

    /// <summary>An entry whose run-time read is named by no hash: <c>"runReads": {"data/golden.txt": null}</c>.</summary>
    private const string DamagedRunRead = EntryHead
        + """{ "judge": 2, "rows": { "a": "rows" }, "texts": {}, "sites": {}, "built": {}, "compilers": [], "developerEnvironment": null, "settings": { "build": "b", "run": "r", "judge": "j" }, "runReads": { "data/golden.txt": null }, "host": "local" }"""
        + EntryTail;

    /// <summary>An entry with a null where one of its members goes: <c>"host": null</c> - refused as what no build writes, its own reader letting no null into a member.</summary>
    private const string DamagedHost = EntryHead
        + """{ "judge": 2, "rows": { "a": "rows" }, "texts": {}, "sites": {}, "built": {}, "compilers": [], "developerEnvironment": null, "settings": { "build": "b", "run": "r", "judge": "j" }, "runReads": {}, "host": null }"""
        + EntryTail;

    /// <summary>An entry with a null where one of its members goes: <c>"settings": null</c> - refused as what no build writes, its own reader letting no null into a member.</summary>
    private const string DamagedSettings = EntryHead
        + """{ "judge": 2, "rows": { "a": "rows" }, "texts": {}, "sites": {}, "built": {}, "compilers": [], "developerEnvironment": null, "settings": null, "runReads": {}, "host": "local" }"""
        + EntryTail;

    /// <summary>An entry with a compiler that is no compiler: <c>"compilers": [null]</c> - refused as what no build writes, its own reader letting no null into a list.</summary>
    private const string DamagedCompiler = EntryHead
        + """{ "judge": 2, "rows": { "a": "rows" }, "texts": {}, "sites": {}, "built": {}, "compilers": [null], "developerEnvironment": null, "settings": { "build": "b", "run": "r", "judge": "j" }, "runReads": {}, "host": "local" }"""
        + EntryTail;

    /// <summary>An entry with a null where one of its members goes: <c>"rows": null</c> - refused as what no build writes, its own reader letting no null into a member.</summary>
    private const string DamagedRows = EntryHead
        + """{ "judge": 2, "rows": null, "texts": {}, "sites": {}, "built": {}, "compilers": [], "developerEnvironment": null, "settings": { "build": "b", "run": "r", "judge": "j" }, "runReads": {}, "host": "local" }"""
        + EntryTail;

    /// <summary>
    /// What the record holds of the arms a sweep under --pending weighs is every entry of each, under any spelling of its
    /// id, and each table the newest of them names - one it cannot read said why - and nothing of an arm it does not
    /// weigh. A record that cannot be read gives nothing but why.
    /// </summary>
    [Fact]
    public void WhatTheRecordHoldsOfALegsArms_IsEveryEntryOfEach_AndTheTablesTheNewestNames()
    {
        var older = Table("fixture_tests", "src/old.cpp");
        var newer = Table("fixture_tests", "src/fixture.cpp");
        var gone = Table("fixture", "src/gone.cpp");

        Assert.Null(Record.Merge(Leg, "charge", Verdict("passed", "k1", Noon, older), [older]));
        Assert.Null(Record.Merge(Leg, "charge", Verdict("violated", "k2", Noon, newer, gone), [newer, gone]));
        Assert.Null(Record.Merge(Leg, "floor", Verdict("passed", "k3", Noon, older), [older]));
        File.Delete(Record.TableFile(Leg, gone.Digest()));

        var recorded = Record.ArmsOf(Leg, ["CHARGE", "depth"]);

        Assert.Null(recorded.Unread);
        Assert.Equal(["CHARGE"], recorded.Arms.Keys);
        Assert.Equal([("passed", "k1"), ("violated", "k2")], recorded.Arms["Charge"].Select(entry => (entry.Verdict, entry.Key)));
        Assert.Equal([newer.Digest()], recorded.Tables.Keys);
        Assert.Equal([gone.Digest()], recorded.TablesUnread.Keys);
        Assert.Equal($"'{Record.TableFile(Leg, gone.Digest())}', which an entry names, is gone", recorded.TablesUnread[gone.Digest()]);

        File.WriteAllText(Record.FileOf(Leg), "{");

        var unread = Record.ArmsOf(Leg, ["charge"]);

        Assert.NotNull(unread.Unread);
        Assert.Empty(unread.Arms);
    }

    /// <summary>
    /// What a dispatch carries of a record that cannot be read - one that cannot be, or one a newer build wrote - reads
    /// back on the host as it was, so every arm of the leg is pending there for it; the words it is said in are made where
    /// they are said, and never cross. A record said unreadable for neither reason, or for both, is no such record: refused.
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData(2)]
    public void ARecordThatCannotBeRead_CrossesToTheHostAsItIs(int? newer)
    {
        var unread = newer is { } format ? RecordUnread.Newer(format) : RecordUnread.Because("it is not JSON.");
        var carried = RecordedArms.Unreadable(unread).Carried();
        var read = RecordedArms.OfCarried(carried);

        Assert.Equal((unread.Why, unread.Format, unread.Said), (read.Unread?.Why, read.Unread?.Format, read.Unread?.Said));
        Assert.Empty(read.Arms);
        Assert.DoesNotContain("\"said\"", System.Text.Encoding.UTF8.GetString(carried), StringComparison.Ordinal);

        foreach (var neitherOrBoth in new[] { """{"unread":{}}""", """{"unread":{"why":"it is not JSON","format":2}}""" })
        {
            Assert.Throws<ArgumentException>(() => RecordedArms.OfCarried(System.Text.Encoding.UTF8.GetBytes(neitherOrBoth)));
        }
    }

    /// <summary>
    /// What a sweep under --pending found holding is kept in one change of the record: each arm's entry on the key that
    /// held is marked with the run that verified it, every other entry left as it was, an entry no longer there passed
    /// over - and where the record cannot be read nothing is written, said once as a warning and on the leg's line.
    /// </summary>
    [Fact]
    public void WhatHeld_IsMarkedVerifiedByItsRun_InOneChange_AndAnUnreadRecordIsNeverWritten()
    {
        Assert.Null(Record.Merge(Leg, "charge", Verdict("passed", "k1", Noon), []));
        Assert.Null(Record.Merge(Leg, "charge", Verdict("passed", "k2", Noon), []));
        Assert.Null(Record.Merge(Leg, "floor", Verdict("passed", "k3", Noon), []));

        var by = new RecordedRun("20261013-090000-0c11aa02", Noon.AddHours(1));
        var sink = new RecordSink(Record, Leg, _harness.Output, MutationService.CommandName);

        sink.Verified(new Dictionary<string, string>(StringComparer.Ordinal) { ["CHARGE"] = "k1", ["floor"] = "k9", ["depth"] = "k4" }, by);

        var read = Record.Read(Leg);

        Assert.Equal([("k1", by), ("k2", null)], read.Arms["charge"].Select(entry => (entry.Key, entry.Verified)));
        Assert.Null(Assert.Single(read.Arms["floor"]).Verified);
        Assert.Null(sink.Unrecorded);

        var file = Record.FileOf(Leg);

        File.WriteAllText(file, "{");
        sink.Verified(new Dictionary<string, string>(StringComparer.Ordinal) { ["charge"] = "k2" }, by);
        sink.Verified(new Dictionary<string, string>(StringComparer.Ordinal) { ["charge"] = "k2" }, by);

        Assert.Equal("{", File.ReadAllText(file));
        Assert.Single(_harness.StandardError.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries));
        Assert.Equal($"none of its verdicts was recorded: '{file}' cannot be read", sink.Unrecorded);
    }

    /// <summary>
    /// The record is the run state of the machine that keeps it: no sync carries it to a copy, nor deletes a copy's own,
    /// and it is no place a misplaced name is looked for.
    /// </summary>
    [Fact]
    public void TheRecord_IsCarriedByNoSync_AndDeletedByNone()
    {
        var kept = $"{HarnessLayout.MutationRecordDirectoryRelative}/{Leg}.jsonl";
        var retired = $"{HarnessLayout.MutationRecordDirectoryRelative}/{Leg}.json";
        var table = $"{HarnessLayout.MutationRecordDirectoryRelative}/{ArmVerdictRecord.TablesDirectoryName}/{Leg}/abc.json";
        var exclusions = new SyncExclusions(new SyncConfig(), ".worktrees");

        Assert.Equal(Path.Combine(Layout.MainCheckoutRoot, HarnessLayout.DirectoryName, HarnessLayout.MutationRecordDirectoryName), Layout.MutationRecordDirectory);
        Assert.Equal(Path.Combine(Layout.MutationRecordDirectory, $"{Leg}.jsonl"), Record.FileOf(Leg));
        Assert.Equal(Path.Combine(Layout.MutationRecordDirectory, $"{Leg}.json"), Record.DocumentOf(Leg));

        foreach (var path in new[] { HarnessLayout.MutationRecordDirectoryRelative, kept, retired, table })
        {
            Assert.True(HarnessDirectorySync.IsRunState(path), path);
            Assert.True(exclusions.IsWithheldFromTransfer(path), path);
            Assert.True(exclusions.IsProtectedFromDeletion(path), path);
        }

        Assert.False(HarnessDirectorySync.IsRunState($"{HarnessLayout.MutationRecordDirectoryRelative}-other/{Leg}.json"));
    }

    /// <summary>The record ignores itself, as the runs directory does, so git never sees it whatever the tree's own rules say.</summary>
    [Fact]
    public void TheRecord_IgnoresItself()
    {
        Assert.Null(Record.Merge(Leg, "charge", Verdict("passed", "k1", Noon), []));

        Assert.Equal(HarnessLayout.SelfIgnoreRule, File.ReadAllText(Layout.MutationRecordIgnoreFile));
        Assert.Equal(Path.Combine(Layout.MutationRecordDirectory, ".gitignore"), Layout.MutationRecordIgnoreFile);
    }

    /// <summary>
    /// A record of one verdict, with the table it names, kept in <paramref name="layout"/>'s main checkout, as
    /// <see cref="Snapshot"/> reads it back.
    /// </summary>
    internal static IReadOnlyDictionary<string, string> Recorded(IFileSystem fileSystem, HarnessLayout layout)
    {
        var table = Table("fixture_tests", "src/fixture.cpp");

        Assert.Null(new ArmVerdictRecord(fileSystem, layout).Merge(Leg, "charge", Verdict("passed", "k1", Noon, table), [table]));

        return Snapshot(layout);
    }

    /// <summary>Every file of <paramref name="layout"/>'s record of verdicts, by its path, with what it holds.</summary>
    internal static IReadOnlyDictionary<string, string> Snapshot(HarnessLayout layout)
        => Directory.Exists(layout.MutationRecordDirectory)
            ? Directory.EnumerateFiles(layout.MutationRecordDirectory, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal).ToDictionary(path => path, File.ReadAllText)
            : new Dictionary<string, string>();

    /// <summary>
    /// Has <paramref name="leg"/>'s log in <paramref name="record"/> hold <paramref name="entries"/> more entries of one arm,
    /// on the keys <c>k0</c> and on: the first recorded, and each other the same line on its own key.
    /// </summary>
    private static void Holding(ArmVerdictRecord record, string leg, int entries)
    {
        Assert.Null(record.Merge(leg, "charge", Verdict("passed", "k0", Noon), []));

        var line = File.ReadAllLines(record.FileOf(leg))[^1];

        File.AppendAllText(
            record.FileOf(leg),
            string.Concat(Enumerable.Range(1, entries - 1).Select(n => line.Replace("\"k0\"", $"\"k{n}\"", StringComparison.Ordinal) + "\n")));
    }

    /// <summary>Each of the arm's entries, oldest first, as its verdict and its key.</summary>
    private IReadOnlyList<(string Verdict, string? Key)> Entries(string arm)
        => [.. Record.Read(Leg).Arms[arm].Select(entry => (entry.Verdict, entry.Key))];

    /// <summary>A table of <paramref name="target"/>, reading <paramref name="file"/> of the tree and nothing else.</summary>
    private static BuiltFromTable Table(string target, string file) => new()
    {
        Target = target,
        Lines = FileContentHash.Of(System.Text.Encoding.UTF8.GetBytes($"the lines of {target}")),
        Files = new Dictionary<string, string>(StringComparer.Ordinal) { [file] = FileContentHash.Of(System.Text.Encoding.UTF8.GetBytes(file)) },
        Fetched = new Dictionary<string, string>(StringComparer.Ordinal),
        Made = new Dictionary<string, FilesIn>(StringComparer.Ordinal) { ["{build}"] = new FilesIn(1, "made") },
        Outside = new Dictionary<string, FilesIn>(StringComparer.Ordinal),
    };

    /// <summary>
    /// A verdict reached in the main checkout at <paramref name="at"/>, judged on <paramref name="tables"/>, with
    /// <paramref name="key"/> - or with none, and why.
    /// </summary>
    private static RecordedVerdict Verdict(string verdict, string? key, DateTimeOffset at, params BuiltFromTable[] tables) => new()
    {
        Verdict = verdict,
        Detail = $"it was {verdict}",
        Run = "20261012-145059-ba433418",
        At = at,
        SweptIn = RepositoryTree.MainCheckout,
        Key = key,
        KeyUnread = key is null ? "a file it reads is gone" : null,
        JudgedOn = new JudgedOn
        {
            Judge = ArmJudge.Revision,
            Rows = new RowDigests(FileContentHash.Of([1]), null, null, null, null),
            Texts = new Dictionary<string, string?>(StringComparer.Ordinal) { ["texts/charge.before"] = FileContentHash.Of([2]) },
            Sites = new Dictionary<string, string?>(StringComparer.Ordinal) { ["src/fixture.cpp"] = null },
            Built = tables.ToDictionary(table => table.Target, table => table.Digest(), StringComparer.Ordinal),
            Compilers = [new JudgedCompiler("CXX", "GNU", "13.3.0", "/usr/bin/c++", [])],
            Settings = new SweepSettings("build", "run", "judge"),
            RunReads = new Dictionary<string, string>(StringComparer.Ordinal) { ["tests/data/golden.txt"] = FileContentHash.Of([4]) },
            Host = "local",
        },
        Causes = new JudgedCauses(new Dictionary<string, string>(StringComparer.Ordinal) { ["CMakeLists.txt"] = FileContentHash.Of([3]) }, "generation"),
    };
}
