using DssHarness.Core.Anchors;
using DssHarness.Core.Configuration;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Results;

namespace DssHarness.Tests;

public sealed class AnchorRegistryServiceTests
{
    private const string One = "D-AREA-TOPIC-ONE";
    private const string Two = "D-AREA-TOPIC-TWO";
    private const string Three = "D-AREA-TOPIC-THREE";

    [Fact]
    public async Task WriteAsync_AppendsAnOpenAnchorToThePendingRegistry()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);

        var first = await harness.AnchorRegistryService.WriteAsync(temp.Path, Anchor(One), dryRun: false, cancellationToken);
        await harness.AnchorRegistryService.WriteAsync(temp.Path, Anchor(Two), dryRun: false, cancellationToken);

        Assert.True(first.IsNew);
        Assert.True(first.Written);
        Assert.Equal(AnchorRegistryKind.Pending, first.To.Kind);

        var text = File.ReadAllText(PendingPath(temp));
        Assert.EndsWith(
            $"| `{One}` | P1 | 🟠 OPEN | trigger for {One} | work | refs |\n| `{Two}` | P1 | 🟠 OPEN | trigger for {Two} | work | refs |\n",
            text,
            StringComparison.Ordinal);
        Assert.Empty(Rows(harness, DonePath(temp)));
    }

    [Fact]
    public async Task WriteAsync_FilesAClosedAnchorStraightIntoTheDoneRegistry()
    {
        using var temp = new TempDirectory();
        var harness = await PrepareAsync(temp);

        var change = await harness.AnchorRegistryService.WriteAsync(
            temp.Path, Anchor(One, "closed"), dryRun: false, TestContext.Current.CancellationToken);

        Assert.Equal(AnchorRegistryKind.Done, change.To.Kind);
        Assert.Equal([One], Rows(harness, DonePath(temp)).Select(row => row.Id));
        Assert.Empty(Rows(harness, PendingPath(temp)));
    }

    [Fact]
    public async Task WriteAsync_RefusesAnIdThatAlreadyHasARow_InEitherRegistry()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        await harness.AnchorRegistryService.WriteAsync(temp.Path, Anchor(One), dryRun: false, cancellationToken);
        await harness.AnchorRegistryService.WriteAsync(temp.Path, Anchor(Two, "closed"), dryRun: false, cancellationToken);

        var again = await Assert.ThrowsAsync<HarnessException>(() =>
            harness.AnchorRegistryService.WriteAsync(temp.Path, Anchor(One), dryRun: false, cancellationToken));
        var reopened = await Assert.ThrowsAsync<HarnessException>(() =>
            harness.AnchorRegistryService.WriteAsync(temp.Path, Anchor(Two), dryRun: false, cancellationToken));

        Assert.Equal(HarnessExit.Refused, again.ExitCode);
        Assert.Equal(HarnessExit.Refused, reopened.ExitCode);
        Assert.Contains("set-anchor", again.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("D-TWO-SEGMENTS", "P1", "open", "t")]
    [InlineData(One, "P9", "open", "t")]
    [InlineData(One, "P1", "done", "t")]
    [InlineData(One, "P1", "open", "  ")]
    [InlineData(One, "P1", "open", "\u001c")]
    [InlineData(One, "P1", "open", "\u001e\n")]
    [InlineData(One, "P1", "open", @"already \| escaped")]
    public async Task WriteAsync_RefusesAnInvalidValue_AndChangesNothing(string id, string priority, string status, string trigger)
    {
        using var temp = new TempDirectory();
        var harness = await PrepareAsync(temp);
        var before = File.ReadAllText(PendingPath(temp));

        var exception = await Assert.ThrowsAsync<HarnessException>(() => harness.AnchorRegistryService.WriteAsync(
            temp.Path,
            new AnchorWriteRequest(id, priority, trigger) { Status = status },
            dryRun: false,
            TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.UsageError, exception.ExitCode);
        Assert.Equal(before, File.ReadAllText(PendingPath(temp)));
    }

    /// <summary>
    /// A Trigger is judged as it will be written: one of nothing but line breaks - a file, group or record separator
    /// among them, which .NET does not count as whitespace - would be written as an empty cell, so set-anchor
    /// refuses it as write-anchor does.
    /// </summary>
    [Theory]
    [InlineData("\u001c")]
    [InlineData("\u001e\n")]
    [InlineData(" \u2028 ")]
    public async Task SetAsync_RefusesATriggerThatWouldBeWrittenEmpty(string trigger)
    {
        using var temp = new TempDirectory();
        var harness = await PrepareAsync(temp);
        var cancellationToken = TestContext.Current.CancellationToken;
        await harness.AnchorRegistryService.WriteAsync(temp.Path, Anchor(One), dryRun: false, cancellationToken);
        var before = File.ReadAllText(PendingPath(temp));

        var exception = await Assert.ThrowsAsync<HarnessException>(() => harness.AnchorRegistryService.SetAsync(
            temp.Path, new AnchorSetRequest(One) { Trigger = trigger }, dryRun: false, cancellationToken));

        Assert.Equal(HarnessExit.UsageError, exception.ExitCode);
        Assert.Equal(before, File.ReadAllText(PendingPath(temp)));
    }

    /// <summary>
    /// A set that changes nothing is refused naming every cell it could change, as one list with or before the last
    /// (<see cref="DssHarness.Core.Output.ReportText.Listed"/>), and writes nothing.
    /// </summary>
    [Fact]
    public async Task SetAsync_ThatChangesNothing_IsRefused_NamingEveryCellItCouldChange()
    {
        using var temp = new TempDirectory();
        var harness = await PrepareAsync(temp);
        var cancellationToken = TestContext.Current.CancellationToken;
        await harness.AnchorRegistryService.WriteAsync(temp.Path, Anchor(One), dryRun: false, cancellationToken);
        var before = File.ReadAllText(PendingPath(temp));

        var exception = await Assert.ThrowsAsync<HarnessException>(() => harness.AnchorRegistryService.SetAsync(
            temp.Path, new AnchorSetRequest(One), dryRun: false, cancellationToken));

        Assert.Equal(HarnessExit.UsageError, exception.ExitCode);
        Assert.Equal("Nothing to change. Give at least one of --priority, --status, --trigger, --closing or --cross-refs.", exception.Message);
        Assert.Equal(before, File.ReadAllText(PendingPath(temp)));
    }

    [Fact]
    public async Task WriteAsync_WithADryRun_ReportsTheChange_AndWritesNothing()
    {
        using var temp = new TempDirectory();
        var harness = await PrepareAsync(temp);
        var before = File.ReadAllText(PendingPath(temp));

        var change = await harness.AnchorRegistryService.WriteAsync(
            temp.Path, Anchor(One), dryRun: true, TestContext.Current.CancellationToken);

        Assert.False(change.Written);
        Assert.Equal(before, File.ReadAllText(PendingPath(temp)));
    }

    [Fact]
    public async Task SetAsync_RebuildsOnlyTheCellsGiven_AndKeepsTheRestByteForByte()
    {
        using var temp = new TempDirectory();
        var harness = await PrepareAsync(temp);
        File.AppendAllText(PendingPath(temp), $"| `{One}` |  P1  | 🟠 OPEN | spaced  out \\| text |  work | refs |\n");

        var change = await harness.AnchorRegistryService.SetAsync(
            temp.Path, new AnchorSetRequest(One) { Priority = "p0" }, dryRun: false, TestContext.Current.CancellationToken);

        Assert.EndsWith(
            $"| `{One}` | P0 | 🟠 OPEN | spaced  out \\| text |  work | refs |\n",
            File.ReadAllText(PendingPath(temp)),
            StringComparison.Ordinal);

        var field = Assert.Single(change.Fields);
        Assert.Equal(("priority", "P1", "P0"), (field.Field, field.Before, field.After));
        Assert.False(change.Moved);
    }

    [Fact]
    public async Task SetAsync_Closing_MovesTheRowToTheEndOfTheDoneRegistry()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        await harness.AnchorRegistryService.WriteAsync(temp.Path, Anchor(Three, "closed"), dryRun: false, cancellationToken);
        await harness.AnchorRegistryService.WriteAsync(temp.Path, Anchor(One), dryRun: false, cancellationToken);
        await harness.AnchorRegistryService.WriteAsync(temp.Path, Anchor(Two), dryRun: false, cancellationToken);

        var change = await harness.AnchorRegistryService.SetAsync(
            temp.Path, new AnchorSetRequest(One) { Status = "closed", ClosingWork = "fixed" }, dryRun: false, cancellationToken);

        Assert.True(change.Moved);
        Assert.Equal((AnchorRegistryKind.Pending, AnchorRegistryKind.Done), (change.From!.Kind, change.To.Kind));
        Assert.Equal([Two], Rows(harness, PendingPath(temp)).Select(row => row.Id));

        var done = Rows(harness, DonePath(temp));
        Assert.Equal([Three, One], done.Select(row => row.Id));
        Assert.Equal(("✅ CLOSED", "fixed", $"trigger for {One}"), (done[1].Status, done[1].ClosingWork, done[1].Trigger));
    }

    [Fact]
    public async Task SetAsync_Reopening_MovesTheRowBackToPending()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        await harness.AnchorRegistryService.WriteAsync(temp.Path, Anchor(One, "closed"), dryRun: false, cancellationToken);

        var change = await harness.AnchorRegistryService.SetAsync(
            temp.Path, new AnchorSetRequest(One) { Status = "open" }, dryRun: false, cancellationToken);

        Assert.True(change.Moved);
        Assert.Equal([One], Rows(harness, PendingPath(temp)).Select(row => row.Id));
        Assert.Empty(Rows(harness, DonePath(temp)));
    }

    [Theory]
    [InlineData("gated", "⏳ GATED")]
    [InlineData("disclosed", "🔵 DISCLOSED")]
    public async Task SetAsync_EveryLiveStatus_StaysInPending(string status, string cell)
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        await harness.AnchorRegistryService.WriteAsync(temp.Path, Anchor(One), dryRun: false, cancellationToken);

        var change = await harness.AnchorRegistryService.SetAsync(
            temp.Path, new AnchorSetRequest(One) { Status = status }, dryRun: false, cancellationToken);

        Assert.False(change.Moved);
        Assert.Equal(cell, Assert.Single(Rows(harness, PendingPath(temp))).Status);
    }

    [Fact]
    public async Task SetAsync_RefusesAnIdWithNoRow_WhereItWasToldToLook()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        await harness.AnchorRegistryService.WriteAsync(temp.Path, Anchor(One), dryRun: false, cancellationToken);

        var missing = await Assert.ThrowsAsync<HarnessException>(() => harness.AnchorRegistryService.SetAsync(
            temp.Path, new AnchorSetRequest(Two) { Priority = "P2" }, dryRun: false, cancellationToken));
        var wrongRegistry = await Assert.ThrowsAsync<HarnessException>(() => harness.AnchorRegistryService.SetAsync(
            temp.Path, new AnchorSetRequest(One) { Scope = AnchorScope.Done, Priority = "P2" }, dryRun: false, cancellationToken));

        Assert.Equal(HarnessExit.Refused, missing.ExitCode);
        Assert.Contains("write-anchor", missing.Message, StringComparison.Ordinal);
        Assert.Contains("the done registry", wrongRegistry.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SetAsync_RefusesAnIdWithTwoRows()
    {
        // Which of two rows is the real one is for a person to decide.
        using var temp = new TempDirectory();
        var harness = await PrepareAsync(temp);
        File.AppendAllText(PendingPath(temp), $"| `{One}` | P1 | 🟠 OPEN | one | - | - |\n");
        File.AppendAllText(DonePath(temp), $"| `{One}` | P1 | ✅ CLOSED | other | - | - |\n");

        var exception = await Assert.ThrowsAsync<HarnessException>(() => harness.AnchorRegistryService.SetAsync(
            temp.Path, new AnchorSetRequest(One) { Priority = "P2" }, dryRun: false, TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.Refused, exception.ExitCode);
        Assert.Contains("2 rows", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SetAsync_RefusesARowWhoseCellsCannotBeTold_Apart()
    {
        using var temp = new TempDirectory();
        var harness = await PrepareAsync(temp);
        File.AppendAllText(PendingPath(temp), $"| `{One}` | P1 | 🟠 OPEN |\n");

        var exception = await Assert.ThrowsAsync<HarnessException>(() => harness.AnchorRegistryService.SetAsync(
            temp.Path, new AnchorSetRequest(One) { Priority = "P2" }, dryRun: false, TestContext.Current.CancellationToken));

        Assert.Contains("3 cells", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SetAsync_WithNothingToChange_IsAUsageError()
    {
        using var temp = new TempDirectory();
        var harness = await PrepareAsync(temp);

        var exception = await Assert.ThrowsAsync<HarnessException>(() => harness.AnchorRegistryService.SetAsync(
            temp.Path, new AnchorSetRequest(One), dryRun: false, TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.UsageError, exception.ExitCode);
    }

    [Fact]
    public async Task AnInterruptedMove_LeavesTheRowInTheDestination_NeverInNeither()
    {
        // A move is two writes. A row lost between them would read, to every count, exactly like
        // an anchor that was closed; a row left in both is refused loudly on the next change.
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        await harness.AnchorRegistryService.WriteAsync(temp.Path, Anchor(One), dryRun: false, cancellationToken);

        var crashing = new AnchorRegistryService(
            harness.ContextLoader,
            harness.AnchorRegistryLocator,
            harness.AnchorRegistryLock,
            new FailingWriteFileSystem(harness.FileSystem, failOnWrite: 2));

        await Assert.ThrowsAsync<IOException>(() => crashing.SetAsync(
            temp.Path, new AnchorSetRequest(One) { Status = "closed" }, dryRun: false, cancellationToken));

        Assert.Equal([One], Rows(harness, DonePath(temp)).Select(row => row.Id));
        Assert.Equal([One], Rows(harness, PendingPath(temp)).Select(row => row.Id));

        var next = await Assert.ThrowsAsync<HarnessException>(() => harness.AnchorRegistryService.SetAsync(
            temp.Path, new AnchorSetRequest(One) { Priority = "P0" }, dryRun: false, cancellationToken));
        Assert.Contains("2 rows", next.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// The registry lock waits while its holder lives: a change that finds another holding the registries says so as it
    /// begins - naming what holds them - and waits on past the ten seconds it once refused at, writing the moment the
    /// holder lets go; and a change interrupted while it waits ends, nothing written. Red with the ten seconds put back.
    /// </summary>
    [Fact]
    public async Task TheRegistryLock_WaitsWhileTheHolderLives()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var context = await harness.ContextLoader.LoadAsync(temp.Path, cancellationToken);
        var registries = await harness.AnchorRegistryLocator.LocateAsync(context, cancellationToken);
        var before = File.ReadAllText(PendingPath(temp));
        var patient = new AnchorRegistryService(harness.ContextLoader, harness.AnchorRegistryLocator, harness.AnchorRegistryLock, harness.FileSystem);
        var waiting = $"anchors: waits for the anchor registries, held by another {ToolPackage.Id} process";

        var holder = RegistryLockHolder.Take(harness.AnchorRegistryLock, registries, cancellationToken);
        Task<AnchorChange> write;

        try
        {
            using var interruption = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            var interrupted = patient.WriteAsync(temp.Path, Anchor(Two), dryRun: false, interruption.Token);

            await UntilSaidAsync(harness, waiting, cancellationToken);
            await interruption.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => interrupted);

            write = patient.WriteAsync(temp.Path, Anchor(One), dryRun: false, cancellationToken);

            await Task.Delay(TimeSpan.FromSeconds(11), cancellationToken);

            Assert.False(write.IsCompleted, "the change stopped waiting while the holder lived");
            Assert.Equal(before, File.ReadAllText(PendingPath(temp)));
        }
        finally
        {
            holder.Dispose();
        }

        await write;

        Assert.Equal([One], Rows(harness, PendingPath(temp)).Select(row => row.Id));
    }

    /// <summary>Waits until <paramref name="harness"/>'s output holds <paramref name="line"/>.</summary>
    private static Task UntilSaidAsync(HarnessFactory harness, string line, CancellationToken cancellationToken)
        => TestWaits.UntilAsync(
            () => (harness.StandardOutput.ToString() + harness.StandardError.ToString()).Contains(line, StringComparison.Ordinal),
            cancellationToken,
            seen: () => $"'{line}' was never said");

    [Fact]
    public async Task AChange_RefusesWhenAnotherHoldsTheLockTooLong_AndWritesNothing()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var context = await harness.ContextLoader.LoadAsync(temp.Path, cancellationToken);
        var registries = await harness.AnchorRegistryLocator.LocateAsync(context, cancellationToken);
        var before = File.ReadAllText(PendingPath(temp));

        using (RegistryLockHolder.Take(harness.AnchorRegistryLock, registries, cancellationToken))
        {
            var impatient = new AnchorRegistryService(
                harness.ContextLoader,
                harness.AnchorRegistryLocator,
                new NamedMutexAnchorRegistryLock(harness.Platform, TimeSpan.FromMilliseconds(200)),
                harness.FileSystem);

            var exception = await Assert.ThrowsAsync<HarnessException>(() =>
                impatient.WriteAsync(temp.Path, Anchor(One), dryRun: false, cancellationToken));

            Assert.Equal(HarnessExit.Refused, exception.ExitCode);
            Assert.Contains("has held the anchor registries", exception.Message, StringComparison.Ordinal);
            Assert.Equal(before, File.ReadAllText(PendingPath(temp)));
        }
    }

    /// <summary>
    /// A read takes the lock too, while it reads both registries: a change moves a row by writing one and then the other,
    /// so the two read apart could hold it in neither - an id not found - or in both, a duplicate the lint reports.
    /// Held too long, every read refuses as a change does.
    /// </summary>
    [Fact]
    public async Task AReadOfBothRegistries_TakesTheLock()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        await harness.AnchorRegistryService.WriteAsync(temp.Path, Anchor(One), dryRun: false, cancellationToken);
        var context = await harness.ContextLoader.LoadAsync(temp.Path, cancellationToken);
        var registries = await harness.AnchorRegistryLocator.LocateAsync(context, cancellationToken);
        var impatient = new AnchorRegistryService(
            harness.ContextLoader,
            harness.AnchorRegistryLocator,
            new NamedMutexAnchorRegistryLock(harness.Platform, TimeSpan.FromMilliseconds(200)),
            harness.FileSystem);

        using (RegistryLockHolder.Take(harness.AnchorRegistryLock, registries, cancellationToken))
        {
            Func<Task>[] reads =
            [
                () => impatient.LintAsync(temp.Path, cancellationToken),
                () => impatient.ListAsync(temp.Path, new AnchorListFilter(), cancellationToken),
                () => impatient.ReadAsync(temp.Path, [One], AnchorScope.All, cancellationToken),
            ];

            foreach (var read in reads)
            {
                var refusal = await Assert.ThrowsAsync<HarnessException>(read);

                Assert.Equal(HarnessExit.Refused, refusal.ExitCode);
                Assert.Contains("has held the anchor registries", refusal.Message, StringComparison.Ordinal);
            }
        }

        Assert.Empty(await impatient.LintAsync(temp.Path, cancellationToken));
        Assert.Equal([One], (await impatient.ListAsync(temp.Path, new AnchorListFilter(), cancellationToken)).Select(entry => entry.Row.Id));
    }

    /// <summary>
    /// Every read of the registries reads both files under one hold of the lock: held once per file, a row a change moved
    /// between the two holds would be read in neither, or in both.
    /// </summary>
    [Fact]
    public async Task EveryRead_TakesTheLockOnce_ForBothRegistries()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        await harness.AnchorRegistryService.WriteAsync(temp.Path, Anchor(One), dryRun: false, cancellationToken);
        var counting = new CountingLock(harness.AnchorRegistryLock);
        var service = new AnchorRegistryService(harness.ContextLoader, harness.AnchorRegistryLocator, counting, harness.FileSystem);
        var balance = new AnchorBalanceService(harness.ContextLoader, harness.AnchorRegistryLocator, counting, harness.GitClient, harness.FileSystem);

        Func<Task>[] reads =
        [
            () => service.LintAsync(temp.Path, cancellationToken),
            () => service.ListAsync(temp.Path, new AnchorListFilter(), cancellationToken),
            () => service.ReadAsync(temp.Path, [One], AnchorScope.All, cancellationToken),
            () => balance.CheckAsync(temp.Path, null, cancellationToken),
        ];

        foreach (var read in reads)
        {
            var before = counting.Taken;
            await read();
            Assert.Equal(before + 1, counting.Taken);
        }
    }

    /// <summary>
    /// A directory where a registry's file belongs is refused, naming it, by every reader and by init. Taken for no
    /// registry, it sent the reader to init, which then failed to write over it with an internal error.
    /// </summary>
    [Fact]
    public async Task ARegistryPathHoldingADirectory_IsRefused_NotReadAsMissing()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        File.Delete(DonePath(temp));
        Directory.CreateDirectory(DonePath(temp));

        Func<Task>[] reads =
        [
            () => harness.AnchorRegistryService.LintAsync(temp.Path, cancellationToken),
            () => harness.AnchorRegistryService.ListAsync(temp.Path, new AnchorListFilter(), cancellationToken),
            () => harness.AnchorBalanceService.CheckAsync(temp.Path, null, cancellationToken),
            () => harness.InitService.InitializeAsync(temp.Path, cancellationToken),
        ];

        foreach (var read in reads)
        {
            var refusal = await Assert.ThrowsAsync<HarnessException>(read);

            Assert.Equal(HarnessExit.CommandFailed, refusal.ExitCode);
            Assert.StartsWith($"'{AnchorSettings.DefaultDoneAnchorsPath}', where anchors.doneAnchorsPath puts the done registry, is a directory", refusal.Message, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// The lint notes a closed row whose Trigger opens with the bookkeeping pair that is not read as one, and still passes:
    /// the row is sound as it stands, and only its writer can say what they meant.
    /// </summary>
    [Fact]
    public async Task TheLint_NotesAnUnreadBookkeepingPair_AndStillPasses()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        await harness.AnchorRegistryService.WriteAsync(
            temp.Path, new AnchorWriteRequest(One, "P1", "✅🧾 **CLOSED**, mark repaired") { Status = "closed" }, dryRun: false, cancellationToken);

        var findings = await harness.AnchorRegistryService.LintAsync(temp.Path, cancellationToken);

        var note = Assert.Single(findings);
        Assert.Equal((AnchorSettings.DefaultDoneAnchorsPath, AnchorFindingSeverity.Note), (note.File, note.Severity));
        Assert.Contains("anchors.triggerCarriesVerdict is not set", note.Message, StringComparison.Ordinal);

        var outcome = AnchorReports.Lint(findings, json: false);
        Assert.Equal(0, outcome.ExitCode);
        Assert.Contains($"{note.File}:{note.LineNumber}   note: {note.Message}", outcome.Data);
    }

    [Fact]
    public async Task ConcurrentChanges_LoseNoAnchor()
    {
        // Without the lock, each writer reads the registry before the others write, and the last
        // write silently discards every other anchor.
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var ids = Enumerable.Range(1, 8).Select(index => $"D-AREA-CONCURRENT-WRITER{index}").ToList();

        await Task.WhenAll(ids.Select(id => Task.Run(
            () => harness.AnchorRegistryService.WriteAsync(temp.Path, Anchor(id), dryRun: false, cancellationToken),
            cancellationToken)));

        Assert.Equal(ids.Order(StringComparer.Ordinal), Rows(harness, PendingPath(temp)).Select(row => row.Id).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task ReadAsync_AnswersEveryId_InTheOrderAsked()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        await harness.AnchorRegistryService.WriteAsync(temp.Path, Anchor(One), dryRun: false, cancellationToken);
        await harness.AnchorRegistryService.WriteAsync(temp.Path, Anchor(Two, "closed"), dryRun: false, cancellationToken);

        var lookup = await harness.AnchorRegistryService.ReadAsync(temp.Path, [Two, One], AnchorScope.All, cancellationToken);

        Assert.Equal([Two, One], lookup.Results.Select(result => result.Id));
        Assert.Empty(lookup.Missing);
        Assert.Equal(AnchorRegistryKind.Done, Assert.Single(lookup.Results[0].Matches).Registry.Kind);
        Assert.Equal(AnchorRegistryKind.Pending, Assert.Single(lookup.Results[1].Matches).Registry.Kind);
    }

    [Fact]
    public async Task ReadAsync_MatchesExactly_AndListsWhatIsMissing_WithIdsBeginningTheSameWay()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        await harness.AnchorRegistryService.WriteAsync(temp.Path, Anchor(One), dryRun: false, cancellationToken);

        var lookup = await harness.AnchorRegistryService.ReadAsync(
            temp.Path, [One.ToLowerInvariant(), "D-AREA-OTHER-THING", "D-NOWHERE-AT-ALL"], AnchorScope.All, cancellationToken);

        Assert.Equal(3, lookup.Missing.Count);
        Assert.Equal([One], lookup.Missing[1].SameNamespace);
        Assert.Empty(lookup.Missing[2].SameNamespace);
    }

    /// <summary>
    /// Every id of a missing id's namespace is suggested, never the first eight: with twelve rows beginning the same way,
    /// the lookup holds all twelve, in order, and the refusal names every one. Red with the eight put back.
    /// </summary>
    [Fact]
    public async Task EverySameNamespaceId_IsSuggested()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var ids = Enumerable.Range(10, 12).Select(index => $"D-AREA-TOPIC-N{index}").ToList();

        foreach (var id in ids)
        {
            await harness.AnchorRegistryService.WriteAsync(temp.Path, Anchor(id), dryRun: false, cancellationToken);
        }

        var lookup = await harness.AnchorRegistryService.ReadAsync(temp.Path, ["D-AREA-ELSEWHERE"], AnchorScope.All, cancellationToken);
        var outcome = AnchorReports.Lookup(lookup, json: false);

        Assert.Equal(ids, Assert.Single(lookup.Missing).SameNamespace);
        Assert.Contains($"D-AREA-ELSEWHERE: ids beginning the same way: {string.Join(", ", ids)}", outcome.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ReadAsync_ShowsEveryRowOfADuplicatedId()
    {
        using var temp = new TempDirectory();
        var harness = await PrepareAsync(temp);
        File.AppendAllText(PendingPath(temp), $"| `{One}` | P1 | 🟠 OPEN | one | - | - |\n| `{One}` | P2 | 🟠 OPEN | two | - | - |\n");

        var lookup = await harness.AnchorRegistryService.ReadAsync(temp.Path, [One], AnchorScope.All, TestContext.Current.CancellationToken);

        Assert.Equal(2, Assert.Single(lookup.Results).Matches.Count);
    }

    [Fact]
    public async Task ListAsync_FiltersByRegistry_Priority_AndStatus()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        await harness.AnchorRegistryService.WriteAsync(temp.Path, Anchor(One), dryRun: false, cancellationToken);
        await harness.AnchorRegistryService.WriteAsync(temp.Path, new AnchorWriteRequest(Two, "P3", "t"), dryRun: false, cancellationToken);
        await harness.AnchorRegistryService.WriteAsync(temp.Path, Anchor(Three, "closed"), dryRun: false, cancellationToken);

        async Task<IEnumerable<string>> ListAsync(AnchorListFilter filter)
            => (await harness.AnchorRegistryService.ListAsync(temp.Path, filter, cancellationToken)).Select(entry => entry.Row.Id);

        Assert.Equal([One, Two, Three], await ListAsync(new AnchorListFilter()));
        Assert.Equal([Three], await ListAsync(new AnchorListFilter { Scope = AnchorScope.Done }));
        Assert.Equal([Two], await ListAsync(new AnchorListFilter { Bands = ["p3"] }));
        Assert.Equal([One, Two], await ListAsync(new AnchorListFilter { OnlyOpen = true }));
        Assert.Equal([Three], await ListAsync(new AnchorListFilter { OnlyClosed = true }));

        var both = await Assert.ThrowsAsync<HarnessException>(() => ListAsync(new AnchorListFilter { OnlyOpen = true, OnlyClosed = true }));
        Assert.Equal(HarnessExit.UsageError, both.ExitCode);
    }

    [Fact]
    public async Task LintAsync_IsClean_ForRegistriesTheCommandsWrote()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        await harness.AnchorRegistryService.WriteAsync(temp.Path, Anchor(One), dryRun: false, cancellationToken);
        await harness.AnchorRegistryService.WriteAsync(temp.Path, Anchor(Two, "closed"), dryRun: false, cancellationToken);
        await harness.AnchorRegistryService.SetAsync(temp.Path, new AnchorSetRequest(One) { Status = "gated" }, dryRun: false, cancellationToken);

        Assert.Empty(await harness.AnchorRegistryService.LintAsync(temp.Path, cancellationToken));
    }

    [Fact]
    public async Task LintAsync_ReportsEveryKindOfProblem()
    {
        using var temp = new TempDirectory();
        var harness = await PrepareAsync(temp);
        File.AppendAllText(PendingPath(temp), string.Join("\n",
            "| `D-LINT-CLOSED-HERE` | P1 | ✅ CLOSED | closed in pending | - | - |",
            "| `D-LINT-BAD-PRIORITY` | P9 | 🟠 OPEN | t | - | - |",
            "| `D-LINT-BAD-STATUS` | P1 | ORANGE | t | - | - |",
            "| `D-LINT-EMPTY-TRIGGER` | P1 | 🟠 OPEN |  | - | - |",
            "| `D-LINT-SHORT-ROW` | P1 |",
            "| D-LINT-NO-BACKTICKS | P1 | 🟠 OPEN | t | - | - |",
            "| `D-LINT-TWICE-OVER` | P1 | 🟠 OPEN | t | - | - |") + "\n");
        File.AppendAllText(DonePath(temp), string.Join("\n",
            "| `D-LINT-OPEN-HERE` | P1 | 🟠 OPEN | open in done | - | - |",
            "| `D-LINT-TWICE-OVER` | P1 | ✅ CLOSED | t | - | - |") + "\n");

        var findings = await harness.AnchorRegistryService.LintAsync(temp.Path, TestContext.Current.CancellationToken);

        string[] expected =
        [
            "closed anchor 'D-LINT-CLOSED-HERE' is in the pending registry",
            "priority 'P9'",
            "status 'ORANGE'",
            "Trigger cell is empty",
            "2 cells, not 6",
            "not one id in backticks",
            "'D-LINT-TWICE-OVER' has 2 rows",
            "live anchor 'D-LINT-OPEN-HERE' is in the done registry",
        ];

        foreach (var text in expected)
        {
            Assert.Contains(findings, finding => finding.Message.Contains(text, StringComparison.Ordinal));
        }
    }

    [Fact]
    public async Task ATrackedRegistry_IsChangedInTheWorktreeTheCommandRunsIn()
    {
        using var repository = new TempDirectory();
        using var elsewhere = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(repository);
        await harness.CommitAllAsync(repository.Path, "harness", cancellationToken);

        var worktree = elsewhere.Combine("wt");
        await harness.RunGitAsync(repository.Path, ["worktree", "add", "--detach", worktree], cancellationToken);

        await harness.AnchorRegistryService.WriteAsync(worktree, Anchor(One), dryRun: false, cancellationToken);

        Assert.Contains(One, File.ReadAllText(Path.Combine(worktree, ".plans", "_deferred-anchor-registry.md")), StringComparison.Ordinal);
        Assert.DoesNotContain(One, File.ReadAllText(PendingPath(repository)), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnIgnoredRegistry_IsChangedInTheMainCheckout_FromAWorktree()
    {
        using var repository = new TempDirectory();
        using var elsewhere = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = new HarnessFactory();
        await harness.InitializeGitRepositoryAsync(repository.Path, cancellationToken);

        repository.WriteFile(".gitignore", "local/\n");
        harness.WriteConfig(repository.Path, new HarnessConfig
        {
            Anchors = new AnchorSettings { PendingAnchorsPath = "local/pending.md", DoneAnchorsPath = "local/done.md" },
        });

        await harness.InitService.InitializeAsync(repository.Path, cancellationToken);
        await harness.CommitAllAsync(repository.Path, "harness", cancellationToken);

        var worktree = elsewhere.Combine("wt");
        await harness.RunGitAsync(repository.Path, ["worktree", "add", "--detach", worktree], cancellationToken);

        var change = await harness.AnchorRegistryService.WriteAsync(worktree, Anchor(One), dryRun: false, cancellationToken);

        Assert.True(change.To.IsIgnored);
        Assert.Contains(One, File.ReadAllText(repository.Combine("local", "pending.md")), StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(worktree, "local", "pending.md")));
    }

    [Fact]
    public async Task AMissingRegistry_IsReportedAsNotInitialised()
    {
        using var temp = new TempDirectory();
        var harness = await PrepareAsync(temp);
        File.Delete(DonePath(temp));

        var exception = await Assert.ThrowsAsync<HarnessException>(() =>
            harness.AnchorRegistryService.ListAsync(temp.Path, new AnchorListFilter(), TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.NotInitialized, exception.ExitCode);
        Assert.Contains("dssharness init", exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("no anchor table")]
    [InlineData("a second anchor table")]
    [InlineData("a row outside the table")]
    [InlineData("a row in another table")]
    public async Task AMalformedRegistry_IsNeitherReadNorWritten(string problem)
    {
        // Read around the problem, a registry could miscount an anchor or give it a second row, and
        // nobody would be told. Reporting it is --lint's job.
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        await harness.AnchorRegistryService.WriteAsync(temp.Path, Anchor(One), dryRun: false, cancellationToken);

        var registry = File.ReadAllText(PendingPath(temp));
        var malformed = problem switch
        {
            "no anchor table" => "# Someone removed the table\n",
            "a second anchor table" => registry
                + $"\nMore anchors:\n\n{AnchorRegistryDocument.TableHeader}\n{AnchorRegistryDocument.SeparatorRow}\n| `{Two}` | P1 | 🟠 OPEN | t | - | - |\n",
            "a row outside the table" => registry + $"\nA paragraph.\n\n| `{Two}` | P1 | 🟠 OPEN | stray | - | - |\n",
            _ => registry + $"\n| Id | Note |\n|---|---|\n| `{Two}` | kept elsewhere |\n",
        };

        File.WriteAllText(PendingPath(temp), malformed);

        Func<Task>[] commands =
        [
            () => harness.AnchorRegistryService.ReadAsync(temp.Path, [One], AnchorScope.All, cancellationToken),
            () => harness.AnchorRegistryService.ListAsync(temp.Path, new AnchorListFilter(), cancellationToken),
            () => harness.AnchorRegistryService.WriteAsync(temp.Path, Anchor(Two), dryRun: false, cancellationToken),
            () => harness.AnchorRegistryService.SetAsync(temp.Path, new AnchorSetRequest(One) { Priority = "P0" }, dryRun: false, cancellationToken),
        ];

        foreach (var command in commands)
        {
            var exception = await Assert.ThrowsAsync<HarnessException>(command);

            Assert.Equal(HarnessExit.CommandFailed, exception.ExitCode);
            Assert.Contains("read-anchors --lint", exception.Message, StringComparison.Ordinal);
        }

        Assert.Equal(malformed, File.ReadAllText(PendingPath(temp)));
    }

    [Fact]
    public async Task SetAsync_ChangesAnExistingIdTheMintingRuleWouldRefuse()
    {
        // Ids already in a registry are never re-checked against the minting rule: a row nobody could
        // maintain is worse than an old spelling, and renaming an id orphans every citation of it.
        using var temp = new TempDirectory();
        var harness = await PrepareAsync(temp);
        File.AppendAllText(PendingPath(temp), "| `D-OLD-NAME` | P1 | 🟠 OPEN | an id from before the rule | - | - |\n");

        var change = await harness.AnchorRegistryService.SetAsync(
            temp.Path, new AnchorSetRequest("D-OLD-NAME") { Status = "closed" }, dryRun: false, TestContext.Current.CancellationToken);

        Assert.True(change.Moved);
        Assert.Empty(Rows(harness, PendingPath(temp)));

        var row = Assert.Single(Rows(harness, DonePath(temp)));
        Assert.Equal(("D-OLD-NAME", "✅ CLOSED"), (row.Id, row.Status));
    }

    /// <summary>
    /// Where a repository holds a Trigger to its row's verdict, a row whose two cells disagree is refused
    /// as written - by write-anchor either way, and by set-anchor closing a row whose Trigger does not say
    /// so - and nothing is written; one that agrees is written as ever.
    /// </summary>
    [Fact]
    public async Task WhereATriggerCarriesTheVerdict_ARowStatingTwo_IsRefused()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp, triggerCarriesVerdict: true);
        var service = harness.AnchorRegistryService;

        var openButClosed = await Assert.ThrowsAsync<HarnessException>(() => service.WriteAsync(
            temp.Path, new AnchorWriteRequest(One, "P1", "✅ **CLOSED** - fixed"), dryRun: false, cancellationToken));
        var closedButOpen = await Assert.ThrowsAsync<HarnessException>(() => service.WriteAsync(
            temp.Path, new AnchorWriteRequest(One, "P1", "tokens expire mid-request") { Status = "closed" }, dryRun: false, cancellationToken));

        Assert.Equal(HarnessExit.UsageError, openButClosed.ExitCode);
        Assert.Contains("the Trigger opens with the closed mark", openButClosed.Message, StringComparison.Ordinal);
        Assert.Contains("the Status reads closed", closedButOpen.Message, StringComparison.Ordinal);
        Assert.Empty(Rows(harness, PendingPath(temp)));
        Assert.Empty(Rows(harness, DonePath(temp)));

        await service.WriteAsync(temp.Path, new AnchorWriteRequest(One, "P1", "tokens expire mid-request"), dryRun: false, cancellationToken);

        var closing = await Assert.ThrowsAsync<HarnessException>(() => service.SetAsync(
            temp.Path, new AnchorSetRequest(One) { Status = "closed" }, dryRun: false, cancellationToken));

        Assert.Contains("the Status reads closed", closing.Message, StringComparison.Ordinal);
        Assert.Equal("🟠 OPEN", Assert.Single(Rows(harness, PendingPath(temp))).Status);

        await service.SetAsync(
            temp.Path, new AnchorSetRequest(One) { Status = "closed", Trigger = "✅ **CLOSED 2026-09-23** - refreshed before expiry" }, dryRun: false, cancellationToken);

        Assert.Equal("✅ CLOSED", Assert.Single(Rows(harness, DonePath(temp))).Status);
        Assert.Empty(await service.LintAsync(temp.Path, cancellationToken));
    }

    /// <summary>
    /// By default the Status cell is the only verdict: a Trigger opening with the closed mark is prose, and
    /// written as given. Held to the verdict, the same row written by hand is a finding of the lint.
    /// </summary>
    [Fact]
    public async Task ByDefault_OnlyTheStatusIsAVerdict_AndHeldToIt_TheLintReportsATriggerThatDisagrees()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var loose = await PrepareAsync(temp);

        await loose.AnchorRegistryService.WriteAsync(
            temp.Path, new AnchorWriteRequest(One, "P1", "✅ **CLOSED** - fixed"), dryRun: false, cancellationToken);

        Assert.Empty(await loose.AnchorRegistryService.LintAsync(temp.Path, cancellationToken));

        using var held = new TempDirectory();
        var strict = await PrepareAsync(held, triggerCarriesVerdict: true);
        File.AppendAllText(PendingPath(held), $"| `{One}` | P1 | 🟠 OPEN | ✅ **CLOSED** - fixed | work | refs |\n");

        var finding = Assert.Single(await strict.AnchorRegistryService.LintAsync(held.Path, cancellationToken));
        Assert.Contains("the Trigger opens with the closed mark", finding.Message, StringComparison.Ordinal);
        Assert.Contains("anchors.triggerCarriesVerdict", finding.Message, StringComparison.Ordinal);
    }

    /// <summary>A cell's runs and tabs are written as given, and read back as given.</summary>
    [Fact]
    public async Task ACellsRuns_AreWrittenAndReadBackAsGiven()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);

        await harness.AnchorRegistryService.WriteAsync(
            temp.Path, new AnchorWriteRequest(One, "P1", "inputs  : held still\t4  +  38"), dryRun: false, cancellationToken);

        Assert.Contains("| inputs  : held still\t4  +  38 |", File.ReadAllText(PendingPath(temp)), StringComparison.Ordinal);
        Assert.Equal("inputs  : held still\t4  +  38", Assert.Single(Rows(harness, PendingPath(temp))).Trigger);
    }

    /// <summary>
    /// A batch writes a new row named new, changes an existing row in the cells that differ only - a cell already as declared
    /// keeps its stored bytes, runs of spaces and all - and leaves a row already as declared alone.
    /// </summary>
    [Fact]
    public async Task ApplyAsync_WritesNewRows_ChangesOnlyWhatDiffers_AndLeavesRowsAlreadyAsDeclared()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        await harness.AnchorRegistryService.WriteAsync(temp.Path, Anchor(One), dryRun: false, cancellationToken);
        await harness.AnchorRegistryService.WriteAsync(temp.Path, Anchor(Two) with { ClosingWork = "keep  these   runs" }, dryRun: false, cancellationToken);

        var batch = await harness.AnchorRegistryService.ApplyAsync(
            temp.Path,
            new AnchorBatchRequest(
            [
                Declared(One, "open", "work"),
                Declared(Two, "gated", "keep  these   runs"),
                Declared(Three, "open", "new work") with { Priority = "P2" },
            ])
            { New = [Three] },
            AnchorBatchMode.Apply,
            cancellationToken);

        Assert.True(batch.Succeeded, string.Join("; ", batch.Problems));
        Assert.Equal([AnchorRowAction.AlreadyIn, AnchorRowAction.Changed, AnchorRowAction.New], batch.Rows.Select(row => row.Action));
        Assert.Equal(["status"], batch.Rows[1].Change!.Fields.Select(field => field.Field));

        var rows = Rows(harness, PendingPath(temp));
        Assert.Equal([One, Two, Three], rows.Select(row => row.Id));
        Assert.Contains($"| `{Two}` | P1 | {AnchorStatus.Render(AnchorState.Gated)} | trigger for {Two} | keep  these   runs | refs |", File.ReadAllText(PendingPath(temp)), StringComparison.Ordinal);
        Assert.Equal("P2", rows[2].Priority);
    }

    /// <summary>A declared row whose status now belongs in the other registry is moved there, as set-anchor moves one.</summary>
    [Fact]
    public async Task ApplyAsync_MovesARowWhoseStatusBelongsInTheOtherRegistry()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        await harness.AnchorRegistryService.WriteAsync(temp.Path, Anchor(One), dryRun: false, cancellationToken);

        var batch = await harness.AnchorRegistryService.ApplyAsync(temp.Path, new AnchorBatchRequest([Declared(One, "closed", "work")]), AnchorBatchMode.Apply, cancellationToken);

        Assert.True(batch.Succeeded, string.Join("; ", batch.Problems));
        Assert.True(batch.Rows[0].Change!.Moved);
        Assert.Empty(Rows(harness, PendingPath(temp)));
        Assert.Equal([One], Rows(harness, DonePath(temp)).Select(row => row.Id));
    }

    /// <summary>
    /// Each write of a registry is told before it is made, with what the file then holds: rows that move both ways write the
    /// done registry twice, and tell it twice. A telling that fails writes nothing of what it told and fails the batch, both
    /// registries as they were. Red where a write is told once it is made, or told as another than is written.
    /// </summary>
    [Fact]
    public async Task ApplyAsync_TellsEachWriteOfARegistry_BeforeItIsMade()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        await harness.AnchorRegistryService.WriteAsync(temp.Path, Anchor(One), dryRun: false, cancellationToken);
        await harness.AnchorRegistryService.WriteAsync(temp.Path, Anchor(Two) with { Status = "closed" }, dryRun: false, cancellationToken);
        var (pending, done) = (Held(PendingPath(temp)), Held(DonePath(temp)));
        var both = new AnchorBatchRequest([Declared(One, "closed", "work"), Declared(Two, "open", "work")]);

        var failed = await harness.AnchorRegistryService.ApplyAsync(temp.Path, both with { Writing = (_, _) => throw new IOException("no room to tell it") }, AnchorBatchMode.Apply, cancellationToken);

        Assert.Equal("writing the rows failed: no room to tell it", failed.Failure);
        Assert.Equal((pending, done), (Held(PendingPath(temp)), Held(DonePath(temp))));

        var told = new List<(string Path, string Digest)>();
        var stood = new List<(string Pending, string Done)>();
        var batch = await harness.AnchorRegistryService.ApplyAsync(
            temp.Path,
            both with
            {
                Writing = (path, digest) =>
                {
                    told.Add((path, digest));
                    stood.Add((Held(PendingPath(temp)), Held(DonePath(temp))));
                },
            },
            AnchorBatchMode.Apply,
            cancellationToken);
        stood.Add((Held(PendingPath(temp)), Held(DonePath(temp))));

        Assert.True(batch.Succeeded, batch.Failure ?? string.Join("; ", batch.Problems));
        Assert.Equal([".plans/_deferred-anchor-registry-done.md", ".plans/_deferred-anchor-registry.md", ".plans/_deferred-anchor-registry-done.md"], told.Select(write => write.Path));
        Assert.Equal([(pending, done), (pending, told[0].Digest), (told[1].Digest, told[0].Digest), (told[1].Digest, told[2].Digest)], stood);

        static string Held(string file) => FileContentHash.Of(File.ReadAllBytes(file));
    }

    /// <summary>
    /// Every row is checked before any is written, and every one refused is named: one bad row writes none of them, and a
    /// plan writes nothing at all.
    /// </summary>
    [Fact]
    public async Task ApplyAsync_ChecksEveryRowFirst_AndWritesNoneWhenOneIsRefused()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        await harness.AnchorRegistryService.WriteAsync(temp.Path, Anchor(One), dryRun: false, cancellationToken);
        var pending = File.ReadAllBytes(PendingPath(temp));
        var done = File.ReadAllBytes(DonePath(temp));

        var refused = await harness.AnchorRegistryService.ApplyAsync(
            temp.Path,
            new AnchorBatchRequest([Declared(Three, "open", "work") with { Priority = "P2" }, Declared(One, "bogus", "work"), Declared("D-AREA-TOPIC-FOUR", "open", "work")])
            {
                New = [Three, "D-AREA-TOPIC-FOUR"],
            },
            AnchorBatchMode.Apply,
            cancellationToken);
        var dry = await harness.AnchorRegistryService.ApplyAsync(
            temp.Path, new AnchorBatchRequest([Declared(Three, "open", "work") with { Priority = "P2" }]) { New = [Three] }, AnchorBatchMode.Plan, cancellationToken);

        Assert.False(refused.Succeeded);
        Assert.Collection(
            refused.Problems,
            problem => Assert.StartsWith($"{One}: 'bogus' is not a status.", problem),
            problem => Assert.StartsWith("D-AREA-TOPIC-FOUR: 'D-AREA-TOPIC-FOUR' has no row yet, and a new anchor needs a priority", problem));
        Assert.True(dry.Succeeded);
        Assert.Equal(pending, File.ReadAllBytes(PendingPath(temp)));
        Assert.Equal(done, File.ReadAllBytes(DonePath(temp)));
    }

    /// <summary>
    /// A batch says each registry its rows change, as its file holds it and as they leave it: planned and checked as it is
    /// written, byte for byte, a byte order mark no write of the tool's keeps among what was there. A row already as
    /// declared changes none, and neither does one refused.
    /// </summary>
    [Fact]
    public async Task ApplyAsync_SaysEachRegistryItsRowsChange_PlannedAndCheckedAsItIsWritten()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        await harness.AnchorRegistryService.WriteAsync(temp.Path, Anchor(One), dryRun: false, cancellationToken);
        await harness.AnchorRegistryService.WriteAsync(temp.Path, Anchor(Two), dryRun: false, cancellationToken);
        File.WriteAllBytes(PendingPath(temp), [.. System.Text.Encoding.UTF8.Preamble, .. File.ReadAllBytes(PendingPath(temp))]);
        string[] files = [DonePath(temp), PendingPath(temp)];
        var before = files.Select(file => FileContentHash.Of(File.ReadAllBytes(file))).ToList();
        var rows = new AnchorBatchRequest([Declared(One, "closed", "work"), Declared(Two, "open", "work")]);

        var planned = await harness.AnchorRegistryService.ApplyAsync(temp.Path, rows, AnchorBatchMode.Plan, cancellationToken);
        var checkedBatch = await harness.AnchorRegistryService.ApplyAsync(temp.Path, rows, AnchorBatchMode.Check, cancellationToken);
        var refused = await harness.AnchorRegistryService.ApplyAsync(temp.Path, new AnchorBatchRequest([Declared(Two, "bogus", "work")]), AnchorBatchMode.Plan, cancellationToken);
        Assert.Equal(before, files.Select(file => FileContentHash.Of(File.ReadAllBytes(file))));

        var applied = await harness.AnchorRegistryService.ApplyAsync(temp.Path, rows, AnchorBatchMode.Apply, cancellationToken);
        var again = await harness.AnchorRegistryService.ApplyAsync(temp.Path, rows, AnchorBatchMode.Apply, cancellationToken);

        Assert.True(applied.Succeeded, string.Join("; ", applied.Problems));
        Assert.Equal([AnchorRegistryKind.Done, AnchorRegistryKind.Pending], planned.Registries.Select(change => change.Registry.Kind));
        Assert.Equal(before, planned.Registries.Select(change => change.Before));
        Assert.Equal(planned.Registries, checkedBatch.Registries);
        Assert.Equal(planned.Registries, applied.Registries);
        Assert.Equal(files.Select(file => File.ReadAllBytes(file)), applied.Registries.Select(change => WholeFiles.BytesOf(change.After)));
        Assert.Empty(again.Registries);
        Assert.Empty(refused.Registries);
    }

    /// <summary>
    /// A write that fails once rows are being written puts both registries back byte for byte - a byte order mark no write
    /// of the tool's would keep among them - and says so, so rows are never left half applied.
    /// </summary>
    [Fact]
    public async Task ApplyAsync_PutsBothRegistriesBackByteForByte_WhenAWriteFails()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        await harness.AnchorRegistryService.WriteAsync(temp.Path, Anchor(One), dryRun: false, cancellationToken);
        await harness.AnchorRegistryService.WriteAsync(temp.Path, Anchor(Two) with { Status = "closed" }, dryRun: false, cancellationToken);
        File.WriteAllBytes(PendingPath(temp), [.. System.Text.Encoding.UTF8.Preamble, .. File.ReadAllBytes(PendingPath(temp))]);
        var pending = File.ReadAllBytes(PendingPath(temp));
        var done = File.ReadAllBytes(DonePath(temp));

        var crashing = new AnchorRegistryService(
            harness.ContextLoader,
            harness.AnchorRegistryLocator,
            harness.AnchorRegistryLock,
            new FailingWriteFileSystem(harness.FileSystem, failOnWrite: 3));

        // One row closed and one reopened: the done registry is written with both, the pending one, and the done one again.
        var batch = await crashing.ApplyAsync(
            temp.Path,
            new AnchorBatchRequest([Declared(Three, "open", "work") with { Priority = "P2" }, Declared(One, "closed", "work"), Declared(Two, "open", "work")]) { New = [Three] },
            AnchorBatchMode.Apply,
            cancellationToken);

        Assert.False(batch.Succeeded);
        Assert.StartsWith("writing the rows failed:", batch.Failure);
        Assert.Equal([".plans/_deferred-anchor-registry.md", ".plans/_deferred-anchor-registry-done.md"], batch.Restored.Order(StringComparer.Ordinal).Reverse());
        Assert.Empty(batch.RestoreFailed);
        Assert.Empty(batch.Registries);
        Assert.Equal(pending, File.ReadAllBytes(PendingPath(temp)));
        Assert.Equal(done, File.ReadAllBytes(DonePath(temp)));
    }

    /// <summary>
    /// A batch reads and writes each registry a set number of times however many rows it holds, and passes over the rows they
    /// hold once: each row is weighed against what was read, the rows before it placed there, never against files parsed
    /// again. Rows that move both ways stand in both registries after every write but the last, never in neither. Red where
    /// a row costs a parse or a write of the registries (AnchorRegistryService.ApplyAsync).
    /// </summary>
    [Fact]
    public async Task ApplyAsync_ReadsAndWritesEachRegistryOnce_HoweverManyRowsItHolds()
    {
        var cancellationToken = TestContext.Current.CancellationToken;

        async Task<(long Read, long Written, long Held)> CostAsync(int size)
        {
            using var temp = new TempDirectory();
            var harness = await PrepareAsync(temp);
            string Id(int n) => $"D-AREA-ROW-{(1000 + n).ToString(System.Globalization.CultureInfo.InvariantCulture)}";
            var made = await harness.AnchorRegistryService.ApplyAsync(
                temp.Path,
                new AnchorBatchRequest([.. Enumerable.Range(0, size).Select(n => Declared(Id(n), n % 2 == 0 ? "open" : "closed", "work") with { Priority = "P2" })]) { New = [.. Enumerable.Range(0, size).Select(Id)] },
                AnchorBatchMode.Apply,
                cancellationToken);
            Assert.True(made.Succeeded, string.Join("; ", made.Problems));

            var files = new CountedFiles(harness.FileSystem);
            var service = new AnchorRegistryService(harness.ContextLoader, harness.AnchorRegistryLocator, harness.AnchorRegistryLock, files);
            var turned = await service.ApplyAsync(
                temp.Path,
                new AnchorBatchRequest([.. Enumerable.Range(0, size).Select(n => Declared(Id(n), n % 2 == 0 ? "closed" : "open", "work"))]),
                AnchorBatchMode.Apply,
                cancellationToken);

            Assert.True(turned.Succeeded, turned.Failure ?? string.Join("; ", turned.Problems));
            Assert.Equal(size / 2, Rows(harness, PendingPath(temp)).Count);
            Assert.Equal(size / 2, Rows(harness, DonePath(temp)).Count);
            string[] names = [Path.GetFileName(PendingPath(temp)), Path.GetFileName(DonePath(temp))];
            var bytes = File.ReadAllBytes(PendingPath(temp)).Length + File.ReadAllBytes(DonePath(temp)).Length;

            return (names.Sum(files.ReadFrom), names.Sum(files.WrittenTo), bytes);
        }

        foreach (var size in new[] { 10, 60 })
        {
            var (read, written, held) = await CostAsync(size);

            // Read to weigh, to say each change, to keep what was there and to check the rows; written done, pending, done.
            Assert.InRange(read, 1, 5 * held);
            Assert.InRange(written, 1, 3 * held);
        }
    }

    /// <summary>
    /// A row whose cells hold a pipe is written, reads back as declared, and is already in when applied again: stored
    /// cells are compared as they read, pipes plain, never as they are written, escaped.
    /// </summary>
    [Fact]
    public async Task ApplyAsync_ARowWithAPipeInItsCells_ReadsBackAsDeclared_AndIsAlreadyInWhenAppliedAgain()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var rows = new AnchorBatchRequest([new(Three, "open", "a | b", "x || y", "z|w") { Priority = "P2" }]) { New = [Three] };

        var first = await harness.AnchorRegistryService.ApplyAsync(temp.Path, rows, AnchorBatchMode.Apply, cancellationToken);
        var again = await harness.AnchorRegistryService.ApplyAsync(temp.Path, rows, AnchorBatchMode.Apply, cancellationToken);

        Assert.True(first.Succeeded, first.Failure ?? string.Join("; ", first.Problems));
        Assert.Equal("a | b", Assert.Single(Rows(harness, PendingPath(temp))).Trigger);
        Assert.True(again.Succeeded, again.Failure ?? string.Join("; ", again.Problems));
        Assert.Equal(AnchorRowAction.AlreadyIn, Assert.Single(again.Rows).Action);
    }

    /// <summary>
    /// write-anchor and set-anchor refuse a cell they would store cut - an id broken at a line, a path broken after its
    /// '/' - and write nothing: the cut is the door's own rule, so the door is where it is seen.
    /// </summary>
    [Fact]
    public async Task EveryWrite_RefusesACellItWouldStoreCut_AndWritesNothing()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        await harness.AnchorRegistryService.WriteAsync(temp.Path, Anchor(One), dryRun: false, cancellationToken);
        var before = File.ReadAllText(PendingPath(temp));

        var written = await Assert.ThrowsAsync<HarnessException>(() => harness.AnchorRegistryService.WriteAsync(
            temp.Path, new AnchorWriteRequest(Two, "P1", "cites D-AREA-\nTOPIC-ONE across a line"), dryRun: false, cancellationToken));
        var set = await Assert.ThrowsAsync<HarnessException>(() => harness.AnchorRegistryService.SetAsync(
            temp.Path, new AnchorSetRequest(One) { ClosingWork = "see src/hir/\ntest_x.cpp for the case" }, dryRun: false, cancellationToken));

        Assert.Equal(HarnessExit.UsageError, written.ExitCode);
        Assert.StartsWith("The Trigger holds an anchor id cut where a line ends ('D-AREA-')", written.Message);
        Assert.Equal(HarnessExit.UsageError, set.ExitCode);
        Assert.StartsWith(@"The Closing work holds a path broken across a line after a '/' ('src/hir/\ntest_x.cpp')", set.Message);
        Assert.Equal(before, File.ReadAllText(PendingPath(temp)));
    }

    /// <summary>
    /// A write that newly cites an id no row holds is refused, naming it; a row it cites that is there, and a family of ids,
    /// pass. A citation the stored cell already made is history, and is not judged again when the cell is rewritten.
    /// </summary>
    [Fact]
    public async Task EveryWrite_RefusesANewCitationOfNoRow_ButNeverJudgesOneAlreadyStored()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        await harness.AnchorRegistryService.WriteAsync(temp.Path, Anchor(One), dryRun: false, cancellationToken);
        await harness.AnchorRegistryService.WriteAsync(
            temp.Path, Anchor(Two) with { CrossRefs = $"after {One}, and the D-AREA-TOPIC-SUB-* family" }, dryRun: false, cancellationToken);
        File.WriteAllText(PendingPath(temp), File.ReadAllText(PendingPath(temp)).Replace($"| after {One},", "| after D-RETIRED-HARNESS-ROW,", StringComparison.Ordinal));

        var refused = await Assert.ThrowsAsync<HarnessException>(() => harness.AnchorRegistryService.WriteAsync(
            temp.Path, Anchor(Three) with { CrossRefs = "[[D-PROBE-NO-SUCH-ROW-ANYWHERE]]" }, dryRun: false, cancellationToken));
        await harness.AnchorRegistryService.SetAsync(
            temp.Path, new AnchorSetRequest(Two) { CrossRefs = "after D-RETIRED-HARNESS-ROW, and now more" }, dryRun: false, cancellationToken);
        var added = await Assert.ThrowsAsync<HarnessException>(() => harness.AnchorRegistryService.SetAsync(
            temp.Path, new AnchorSetRequest(Two) { CrossRefs = "after D-RETIRED-HARNESS-ROW and D-AREA-TOPIC-NOWHERE" }, dryRun: false, cancellationToken));

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.StartsWith($"'{Three}' cites D-PROBE-NO-SUCH-ROW-ANYWHERE in its Cross-refs, which no row of either registry holds: write the row it names first", refused.Message);
        Assert.Equal(HarnessExit.Refused, added.ExitCode);
        Assert.StartsWith($"'{Two}' cites D-AREA-TOPIC-NOWHERE in its Cross-refs, which no row", added.Message);
        Assert.Equal("after D-RETIRED-HARNESS-ROW, and now more", Rows(harness, PendingPath(temp)).Single(row => row.Id == Two).CrossRefs);
    }

    /// <summary>
    /// A batch makes only the rows named new: an id no registry holds that nobody named - here a typo of an existing row's
    /// id, closing it - is refused with the rows that begin the same way, and nothing is written. Named new, it is made.
    /// </summary>
    [Fact]
    public async Task ApplyAsync_MakesOnlyTheRowsNamedNew_RefusingATypoOfAnExistingId()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        await harness.AnchorRegistryService.WriteAsync(temp.Path, Anchor(One), dryRun: false, cancellationToken);
        var typo = new AnchorBatchRequest([Declared("D-AREA-TOPIC-ONR", "closed", "work") with { Priority = "P2" }]);
        var done = File.ReadAllText(DonePath(temp));

        var refused = await harness.AnchorRegistryService.ApplyAsync(temp.Path, typo, AnchorBatchMode.Apply, cancellationToken);

        Assert.Equal(
            "D-AREA-TOPIC-ONR: 'D-AREA-TOPIC-ONR' has no row in either registry, and it was not named new: a typo in an existing row's id would make "
            + $"it a second row. If it is a new row, pass --new D-AREA-TOPIC-ONR; rows that begin the same way: {One}.",
            Assert.Single(refused.Problems));
        Assert.Equal(done, File.ReadAllText(DonePath(temp)));

        var made = await harness.AnchorRegistryService.ApplyAsync(temp.Path, typo with { New = ["D-AREA-TOPIC-ONR"] }, AnchorBatchMode.Apply, cancellationToken);

        Assert.True(made.Succeeded, string.Join("; ", made.Problems));
        Assert.Equal(["D-AREA-TOPIC-ONR"], Rows(harness, DonePath(temp)).Select(row => row.Id));
    }

    /// <summary>
    /// A row not named new is refused for everything else wrong with it beside that, so one run shows what there is to
    /// correct rather than one thing at a time.
    /// </summary>
    [Fact]
    public async Task ApplyAsync_NamesEveryRefusalOfARowNotNamedNew_AtOnce()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);

        var refused = await harness.AnchorRegistryService.ApplyAsync(
            temp.Path, new AnchorBatchRequest([new(Three, "open", "cites D-AREA-\nTOPIC-ONE", "work", "refs")]), AnchorBatchMode.Plan, cancellationToken);

        Assert.Collection(
            refused.Problems,
            problem => Assert.StartsWith($"{Three}: '{Three}' has no row in either registry, and it was not named new", problem),
            problem => Assert.StartsWith($"{Three}: '{Three}' has no row yet, and a new anchor needs a priority", problem),
            problem => Assert.StartsWith($"{Three}: The Trigger holds an anchor id cut where a line ends ('D-AREA-')", problem));
    }

    /// <summary>
    /// A row named new that a registry holds other than as declared is refused; one standing exactly as declared - the
    /// batch's own, made before - is already in. A name, or an acceptance of a loss, that matches nothing is refused.
    /// </summary>
    [Fact]
    public async Task ApplyAsync_RefusesANameThatDoesNotFit_AndOneThatMatchesNothing()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        await harness.AnchorRegistryService.WriteAsync(temp.Path, Anchor(One), dryRun: false, cancellationToken);

        var differs = await harness.AnchorRegistryService.ApplyAsync(
            temp.Path, new AnchorBatchRequest([Declared(One, "gated", "work")]) { New = [One] }, AnchorBatchMode.Plan, cancellationToken);
        var madeBefore = await harness.AnchorRegistryService.ApplyAsync(
            temp.Path, new AnchorBatchRequest([Declared(One, "open", "work")]) { New = [One], AcceptLost = [new(One, "closing")] }, AnchorBatchMode.Apply, cancellationToken);
        var stale = await harness.AnchorRegistryService.ApplyAsync(
            temp.Path,
            new AnchorBatchRequest([Declared(One, "open", "work and more")]) { New = ["D-AREA-TOPIC-NINE"], AcceptLost = [new(One, "closing")] },
            AnchorBatchMode.Plan,
            cancellationToken);

        Assert.StartsWith($"{One}: '{One}' was named new, but .plans/_deferred-anchor-registry.md:", Assert.Single(differs.Problems));
        Assert.True(madeBefore.Succeeded, string.Join("; ", madeBefore.Problems));
        Assert.Equal(AnchorRowAction.AlreadyIn, Assert.Single(madeBefore.Rows).Action);
        Assert.Equal(
            [
                "--new D-AREA-TOPIC-NINE names no row of the batch: drop it, or correct the id.",
                $"--accept-lost {One}:closing names a cell that keeps its stored text here: drop it, or correct it.",
            ],
            stale.Problems);
    }

    /// <summary>
    /// A cell whose stored text would not survive is shown with its word diff when a batch is planned, refused when it is
    /// checked or applied, and written once accepted; an addendum that keeps the stored text needs no acceptance. A plan
    /// still succeeds with such a cell: what a dry run exits with is the command's rule, not the anchors' service's.
    /// </summary>
    [Fact]
    public async Task ApplyAsync_ShowsALosingCellWhenPlanned_RefusesItUntilAccepted_AndLetsAnAddendumThrough()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        await harness.AnchorRegistryService.WriteAsync(temp.Path, Anchor(One), dryRun: false, cancellationToken);
        await harness.AnchorRegistryService.WriteAsync(temp.Path, Anchor(Two), dryRun: false, cancellationToken);
        var losing = new AnchorBatchRequest([Declared(One, "open", "a different plan"), Declared(Two, "open", "work and the test that proves it")]);
        var before = File.ReadAllText(PendingPath(temp));

        var planned = await harness.AnchorRegistryService.ApplyAsync(temp.Path, losing, AnchorBatchMode.Plan, cancellationToken);
        var checkedBatch = await harness.AnchorRegistryService.ApplyAsync(temp.Path, losing, AnchorBatchMode.Check, cancellationToken);
        var refused = await harness.AnchorRegistryService.ApplyAsync(temp.Path, losing, AnchorBatchMode.Apply, cancellationToken);

        Assert.True(planned.Succeeded, string.Join("; ", planned.Problems));
        Assert.Equal(new AnchorLostCell(new AnchorRowCell(One, "closing"), "[-work-] {+a different plan+}", Accepted: false), Assert.Single(planned.Rows[0].Lost));
        Assert.Empty(planned.Rows[1].Lost);
        Assert.Equal(
            $"{One}: its closing does not keep its stored text word for word - [-work-] {{+a different plan+}} - so it is written only with --accept-lost {One}:closing.",
            Assert.Single(checkedBatch.Problems));
        Assert.Equal(checkedBatch.Problems, refused.Problems);
        Assert.Equal(before, File.ReadAllText(PendingPath(temp)));

        var accepted = await harness.AnchorRegistryService.ApplyAsync(temp.Path, losing with { AcceptLost = [new(One, "closing")] }, AnchorBatchMode.Apply, cancellationToken);

        Assert.True(accepted.Succeeded, string.Join("; ", accepted.Problems));
        Assert.True(Assert.Single(accepted.Rows[0].Lost).Accepted);
        Assert.Equal(["a different plan", "work and the test that proves it"], Rows(harness, PendingPath(temp)).Select(row => row.ClosingWork));
    }

    /// <summary>
    /// Rows applied together may cite one another, new rows among them; a citation of a row neither the registries nor the
    /// batch holds is refused.
    /// </summary>
    [Fact]
    public async Task ApplyAsync_LetsRowsOfOneBatchCiteOneAnother_AndRefusesACitationOfNoRow()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        const string Four = "D-AREA-TOPIC-FOUR";
        AnchorRowDeclaration[] rows =
        [
            new(Three, "open", $"waits on {Four}", "work", "refs") { Priority = "P2" },
            new(Four, "open", "found first", "work", $"[[{Three}]]") { Priority = "P2" },
        ];

        var together = await harness.AnchorRegistryService.ApplyAsync(temp.Path, new AnchorBatchRequest(rows) { New = [Three, Four] }, AnchorBatchMode.Plan, cancellationToken);
        var nowhere = await harness.AnchorRegistryService.ApplyAsync(
            temp.Path,
            new AnchorBatchRequest([rows[0] with { Trigger = "waits on D-AREA-TOPIC-NOWHERE" }]) { New = [Three] },
            AnchorBatchMode.Plan,
            cancellationToken);

        Assert.True(together.Succeeded, string.Join("; ", together.Problems));
        Assert.StartsWith(
            $"{Three}: '{Three}' cites D-AREA-TOPIC-NOWHERE in its Trigger, which no row of either registry holds, nor any row of the batch",
            Assert.Single(nowhere.Problems));
    }

    /// <summary>
    /// A write reads what a cell cites as check-anchor-citations reads it: an id of two segments after the prefix is a
    /// citation, as is one written straight after an escape such as <c>\n</c>, and each is refused where no row holds it.
    /// </summary>
    [Fact]
    public async Task EveryWrite_ReadsACitationAsCheckAnchorCitationsReadsOne()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);

        var shortOne = await Assert.ThrowsAsync<HarnessException>(() => harness.AnchorRegistryService.WriteAsync(
            temp.Path, Anchor(One) with { CrossRefs = "see D-HIR-LOWERNIG" }, dryRun: true, cancellationToken));
        var escaped = await Assert.ThrowsAsync<HarnessException>(() => harness.AnchorRegistryService.WriteAsync(
            temp.Path, Anchor(One) with { ClosingWork = "prints << \"\\nD-AREA-TOPIC-NOWHERE: failed\"" }, dryRun: true, cancellationToken));

        Assert.StartsWith($"'{One}' cites D-HIR-LOWERNIG in its Cross-refs, which no row", shortOne.Message);
        Assert.StartsWith($"'{One}' cites D-AREA-TOPIC-NOWHERE in its Closing work, which no row", escaped.Message);
    }

    /// <summary>
    /// A path with a space after a '/' is a cut where it starts at a directory the tree has at its top, read as the write
    /// runs: before the tree has 'src', the same text passes.
    /// </summary>
    [Fact]
    public async Task EveryWrite_RefusesAPathSpacedAfterATopDirectory_OnlyWhereTheTreeHasOne()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var request = new AnchorWriteRequest(One, "P1", "see src/ main_x.c for the case");

        var passed = await harness.AnchorRegistryService.WriteAsync(temp.Path, request, dryRun: true, cancellationToken);
        Directory.CreateDirectory(temp.Combine("src"));
        var refused = await Assert.ThrowsAsync<HarnessException>(() => harness.AnchorRegistryService.WriteAsync(temp.Path, request, dryRun: true, cancellationToken));

        Assert.True(passed.IsNew);
        Assert.Equal(HarnessExit.UsageError, refused.ExitCode);
        Assert.StartsWith("The Trigger holds a path with a space after a '/' ('src/ main_x.c', as it would be stored)", refused.Message);
    }

    /// <summary>
    /// set-anchor judges each prose cell it rewrites: a Cross-refs cut, and a new citation of no row in its Trigger or its
    /// Closing work, are each refused naming the cell. A row of the done registry resolves a citation as a row of the
    /// pending one does.
    /// </summary>
    [Fact]
    public async Task SetAnchor_JudgesEveryProseCellItRewrites_AndARowOfEitherRegistryResolves()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        await harness.AnchorRegistryService.WriteAsync(temp.Path, Anchor(One), dryRun: false, cancellationToken);
        await harness.AnchorRegistryService.WriteAsync(temp.Path, Anchor(Three, "closed"), dryRun: false, cancellationToken);

        Task<HarnessException> Refused(AnchorSetRequest request) => Assert.ThrowsAsync<HarnessException>(() => harness.AnchorRegistryService.SetAsync(temp.Path, request, dryRun: true, cancellationToken));

        var cut = await Refused(new AnchorSetRequest(One) { CrossRefs = "see tests/hir/\ntest_x.cpp" });
        var trigger = await Refused(new AnchorSetRequest(One) { Trigger = "waits on D-AREA-TOPIC-NOWHERE" });
        var closing = await Refused(new AnchorSetRequest(One) { ClosingWork = "after D-AREA-TOPIC-NOWHERE" });
        var resolved = await harness.AnchorRegistryService.SetAsync(temp.Path, new AnchorSetRequest(One) { CrossRefs = $"closed by {Three}" }, dryRun: true, cancellationToken);

        Assert.StartsWith("The Cross-refs holds a path broken across a line after a '/'", cut.Message);
        Assert.StartsWith($"'{One}' cites D-AREA-TOPIC-NOWHERE in its Trigger, which no row", trigger.Message);
        Assert.StartsWith($"'{One}' cites D-AREA-TOPIC-NOWHERE in its Closing work, which no row", closing.Message);
        Assert.Equal(["cross-refs"], resolved.Fields.Select(field => field.Field));
    }

    /// <summary>
    /// Every refusal of a changed row is named at once - a cut, a citation of no row, and the loss of stored text a check
    /// refuses - and an acceptance of a loss is not called stale for a row refused before its loss could be judged.
    /// </summary>
    [Fact]
    public async Task ApplyAsync_NamesEveryRefusalOfAChangedRowAtOnce_AndNeverCallsAnUnjudgedAcceptanceStale()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        await harness.AnchorRegistryService.WriteAsync(temp.Path, Anchor(One), dryRun: false, cancellationToken);

        var everything = await harness.AnchorRegistryService.ApplyAsync(
            temp.Path,
            new AnchorBatchRequest([new(One, "open", $"trigger for {One}", "a different plan, see D-AREA-\nTOPIC-TWO", "refs [[D-AREA-TOPIC-NOWHERE]]")]),
            AnchorBatchMode.Check,
            cancellationToken);
        var unread = await harness.AnchorRegistryService.ApplyAsync(
            temp.Path,
            new AnchorBatchRequest([Declared(One, "bogus", "a different plan")]) { AcceptLost = [new(One, "closing")] },
            AnchorBatchMode.Check,
            cancellationToken);

        Assert.Collection(
            everything.Problems,
            problem => Assert.StartsWith($"{One}: The Closing work holds an anchor id cut where a line ends ('D-AREA-')", problem),
            problem => Assert.StartsWith($"{One}: '{One}' cites D-AREA-TOPIC-NOWHERE in its Cross-refs", problem),
            problem => Assert.StartsWith($"{One}: its closing does not keep its stored text word for word - [-work-] {{+a different plan, see D-AREA- TOPIC-TWO+}}", problem));
        Assert.Equal([$"{One}: 'bogus' is not a status. Use one of {string.Join(", ", AnchorStatus.Words)}."], unread.Problems);
    }

    /// <summary>
    /// A cell filled where it was empty, or respaced with its words kept, needs no acceptance; one emptied loses what it
    /// held, shown as removed, and is written only once accepted. Each lost cell of a row needs its own acceptance.
    /// </summary>
    [Fact]
    public async Task ApplyAsync_LetsAFillOrARespacingThrough_AndHoldsEveryLostCellToItsOwnAcceptance()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        await harness.AnchorRegistryService.WriteAsync(temp.Path, Anchor(One) with { ClosingWork = null }, dryRun: false, cancellationToken);
        await harness.AnchorRegistryService.WriteAsync(temp.Path, Anchor(Two) with { ClosingWork = "keep  these   runs" }, dryRun: false, cancellationToken);
        await harness.AnchorRegistryService.WriteAsync(temp.Path, Anchor(Three), dryRun: false, cancellationToken);
        var rows = new AnchorBatchRequest(
        [
            Declared(One, "open", "the fix"),
            Declared(Two, "open", "keep these runs"),
            new(Three, "open", "another trigger", string.Empty, "refs"),
        ]);

        var checkedBatch = await harness.AnchorRegistryService.ApplyAsync(temp.Path, rows, AnchorBatchMode.Check, cancellationToken);
        var half = await harness.AnchorRegistryService.ApplyAsync(temp.Path, rows with { AcceptLost = [new(Three, "closing")] }, AnchorBatchMode.Check, cancellationToken);
        var accepted = await harness.AnchorRegistryService.ApplyAsync(temp.Path, rows with { AcceptLost = [new(Three, "closing"), new(Three, "trigger")] }, AnchorBatchMode.Apply, cancellationToken);

        Assert.Collection(
            checkedBatch.Problems,
            problem => Assert.StartsWith($"{Three}: its trigger does not keep its stored text word for word", problem),
            problem => Assert.StartsWith($"{Three}: its closing does not keep its stored text word for word - [-work-] - so", problem));
        Assert.StartsWith($"{Three}: its trigger does not keep", Assert.Single(half.Problems));
        Assert.True(accepted.Succeeded, string.Join("; ", accepted.Problems));
        Assert.Equal([string.Empty, string.Empty], accepted.Rows.Take(2).Select(row => string.Concat(row.Lost.Select(cell => cell.Diff))));
        Assert.Equal(["the fix", "keep these runs", string.Empty], Rows(harness, PendingPath(temp)).Select(row => row.ClosingWork));
    }

    /// <summary>An acceptance of a loss in a batch of no rows is refused as the typo it is, never dropped unseen.</summary>
    [Fact]
    public async Task ApplyAsync_OfNoRows_StillRefusesAnAcceptanceOfNothing()
    {
        using var temp = new TempDirectory();
        var harness = await PrepareAsync(temp);

        var batch = await harness.AnchorRegistryService.ApplyAsync(
            temp.Path, new AnchorBatchRequest([]) { AcceptLost = [new(One, "closing")] }, AnchorBatchMode.Plan, TestContext.Current.CancellationToken);

        Assert.Equal([$"--accept-lost {One}:closing names a cell that keeps its stored text here: drop it, or correct it."], batch.Problems);
    }

    /// <summary>
    /// A row with a record of what an earlier fold of the agent applied is weighed cell by cell against what the
    /// registries took since, from that record as the ancestor: a cell only they changed is kept, with no consent and said
    /// in the outcome, and the row the registries are to hold takes the agent's change of a cell only it changed. What is
    /// written reads back as what they are to hold, not as what was declared.
    /// </summary>
    [Fact]
    public async Task ApplyAsync_KeepsACellOnlyTheRegistriesChangedSinceTheEarlierFold_AndWritesOneOnlyTheAgentChanged()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        await harness.AnchorRegistryService.WriteAsync(temp.Path, Anchor(One), dryRun: false, cancellationToken);
        await harness.AnchorRegistryService.SetAsync(temp.Path, new AnchorSetRequest(One) { Status = "gated" }, dryRun: false, cancellationToken);
        var weighed = new AnchorBatchRequest([Declared(One, "open", "work and a test")])
        {
            Earlier = new Dictionary<string, AnchorRowDeclaration>(AnchorIdMatch.Comparer) { [One] = Declared(One, "open", "work") },
        };

        var planned = await harness.AnchorRegistryService.ApplyAsync(temp.Path, weighed, AnchorBatchMode.Plan, cancellationToken);
        var applied = await harness.AnchorRegistryService.ApplyAsync(temp.Path, weighed, AnchorBatchMode.Apply, cancellationToken);

        Assert.True(planned.Succeeded, string.Join("; ", planned.Problems));
        var kept = Assert.Single(planned.Rows[0].Kept);
        Assert.Equal(AnchorCellNames.Status, kept.Cell);
        Assert.Equal(AnchorStatus.Render(AnchorState.Open), kept.Agent);
        Assert.Equal(AnchorStatus.Render(AnchorState.Gated), kept.Registries);
        Assert.True(applied.Succeeded, string.Join("; ", applied.Problems));
        Assert.Equal(AnchorRowAction.Changed, applied.Rows[0].Action);
        var row = Assert.Single(Rows(harness, PendingPath(temp)));
        Assert.Equal(AnchorStatus.Render(AnchorState.Gated), row.Status);
        Assert.Equal("work and a test", row.ClosingWork);
    }

    /// <summary>
    /// A cell the registries and the agent both changed since the earlier fold, to the same text, is left as it is: no
    /// consent, nothing said, nothing written.
    /// </summary>
    [Fact]
    public async Task ApplyAsync_LeavesACellTheRegistriesAndTheAgentBothChangedToTheSameText()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        await harness.AnchorRegistryService.WriteAsync(temp.Path, Anchor(One), dryRun: false, cancellationToken);
        await harness.AnchorRegistryService.SetAsync(temp.Path, new AnchorSetRequest(One) { ClosingWork = "work and a test" }, dryRun: false, cancellationToken);

        var applied = await harness.AnchorRegistryService.ApplyAsync(
            temp.Path,
            new AnchorBatchRequest([Declared(One, "open", "work and a test")])
            {
                Earlier = new Dictionary<string, AnchorRowDeclaration>(AnchorIdMatch.Comparer) { [One] = Declared(One, "open", "work") },
            },
            AnchorBatchMode.Apply,
            cancellationToken);

        Assert.True(applied.Succeeded, string.Join("; ", applied.Problems));
        Assert.Equal(AnchorRowAction.AlreadyIn, Assert.Single(applied.Rows).Action);
        Assert.Empty(applied.Rows[0].Kept);
        Assert.Empty(applied.Rows[0].Over);
        Assert.Equal("work and a test", Assert.Single(Rows(harness, PendingPath(temp))).ClosingWork);
    }

    /// <summary>
    /// A status the registries and the agent both changed since the earlier fold, each otherwise, is shown with its three
    /// values and refuses the batch until --accept-over names it; named, the agent's is written - a cell that holds no
    /// prose asks for no --accept-lost.
    /// </summary>
    [Fact]
    public async Task ApplyAsync_WritesAStatusBothChanged_OnlyWhereAcceptOverNamesIt()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        await harness.AnchorRegistryService.WriteAsync(temp.Path, Anchor(One), dryRun: false, cancellationToken);
        await harness.AnchorRegistryService.SetAsync(temp.Path, new AnchorSetRequest(One) { Status = "gated" }, dryRun: false, cancellationToken);
        var weighed = new AnchorBatchRequest([Declared(One, "closed", "work")])
        {
            Earlier = new Dictionary<string, AnchorRowDeclaration>(AnchorIdMatch.Comparer) { [One] = Declared(One, "open", "work") },
        };

        var planned = await harness.AnchorRegistryService.ApplyAsync(temp.Path, weighed, AnchorBatchMode.Plan, cancellationToken);
        var refused = await harness.AnchorRegistryService.ApplyAsync(temp.Path, weighed, AnchorBatchMode.Apply, cancellationToken);
        var applied = await harness.AnchorRegistryService.ApplyAsync(temp.Path, weighed with { AcceptOver = [new(One, "status")] }, AnchorBatchMode.Apply, cancellationToken);

        Assert.True(planned.Succeeded, string.Join("; ", planned.Problems));
        Assert.Equal([new AnchorRowCell(One, "status")], planned.UnacceptedOver);
        Assert.Equal(
            $"{One}: its status was changed by the registries and by the agent since an earlier fold of this agent applied it, so the agent's text is written over "
            + $"the registries' only with {AnchorBatchRequest.AcceptOverOption} {One}:status; the dry run shows the three texts.",
            Assert.Single(refused.Problems));
        Assert.True(applied.Succeeded, string.Join("; ", applied.Problems));
        Assert.True(Assert.Single(applied.Rows[0].Over).Accepted);
        Assert.Equal(AnchorStatus.Render(AnchorState.Closed), Assert.Single(Rows(harness, DonePath(temp))).Status);
    }

    /// <summary>
    /// An --accept-over naming a cell the registries and the agent did not both change is refused as the typo it is, and
    /// one naming a row declared as its earlier fold recorded it is let stand: the command line of the fold that ran with
    /// it runs again.
    /// </summary>
    [Fact]
    public async Task ApplyAsync_RefusesAnAcceptOverOfACellNotBothChanged_AndLetsOneOfARowDeclaredAsRecordedStand()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        await harness.AnchorRegistryService.WriteAsync(temp.Path, Anchor(One), dryRun: false, cancellationToken);
        await harness.AnchorRegistryService.SetAsync(temp.Path, new AnchorSetRequest(One) { Status = "gated" }, dryRun: false, cancellationToken);
        var earlier = Declared(One, "open", "work");

        var stray = await harness.AnchorRegistryService.ApplyAsync(
            temp.Path,
            new AnchorBatchRequest([Declared(One, "open", "work and a test")])
            {
                Earlier = new Dictionary<string, AnchorRowDeclaration>(AnchorIdMatch.Comparer) { [One] = earlier },
                AcceptOver = [new(One, "closing")],
            },
            AnchorBatchMode.Plan,
            cancellationToken);
        var stood = await harness.AnchorRegistryService.ApplyAsync(
            temp.Path,
            new AnchorBatchRequest([earlier]) { Earlier = new Dictionary<string, AnchorRowDeclaration>(AnchorIdMatch.Comparer) { [One] = earlier }, AcceptOver = [new(One, "status")] },
            AnchorBatchMode.Plan,
            cancellationToken);

        Assert.Equal([$"{AnchorBatchRequest.AcceptOverOption} {One}:closing names a cell the registries and the agent did not both change since its earlier fold: drop it, or correct it."], stray.Problems);
        Assert.True(stood.Succeeded, string.Join("; ", stood.Problems));
        Assert.Equal(AnchorRowAction.Untouched, Assert.Single(stood.Rows).Action);
    }

    /// <summary>
    /// The verdict is one decision. Where a Trigger carries its row's verdict, a row the registries reopened since the
    /// earlier fold - its status and its trigger - that the agent closes again with its trigger, its status declared closed
    /// as it was then, would state two verdicts taken a cell from each side: its status is weighed as both changed beside its
    /// trigger, refused until --accept-over names each, saying why, with nothing written - its status named alone is no
    /// decision - and named, the agent's two are written together, the row moved to the done registry as set-anchor moves it.
    /// </summary>
    [Fact]
    public async Task ApplyAsync_WeighsTheStatusAndTheTriggerAsOneVerdict_WhereTheRegistriesReopenedARowTheAgentClosesAgain()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp, triggerCarriesVerdict: true);
        var earlier = new AnchorRowDeclaration(One, "closed", $"{AnchorStatus.ClosedMark} closed by the lane", "work", "refs");
        await harness.AnchorRegistryService.WriteAsync(temp.Path, new AnchorWriteRequest(One, "P1", earlier.Trigger) { Status = "closed", ClosingWork = "work", CrossRefs = "refs" }, dryRun: false, cancellationToken);
        await harness.AnchorRegistryService.SetAsync(temp.Path, new AnchorSetRequest(One) { Status = "open", Trigger = "reopened: the fix did not hold" }, dryRun: false, cancellationToken);
        var weighed = new AnchorBatchRequest([earlier with { Trigger = $"{AnchorStatus.ClosedMark} closed again by the lane" }])
        {
            Earlier = new Dictionary<string, AnchorRowDeclaration>(AnchorIdMatch.Comparer) { [One] = earlier },
        };
        var (pending, done) = (File.ReadAllBytes(PendingPath(temp)), File.ReadAllBytes(DonePath(temp)));

        var planned = await harness.AnchorRegistryService.ApplyAsync(temp.Path, weighed, AnchorBatchMode.Plan, cancellationToken);
        var refused = await harness.AnchorRegistryService.ApplyAsync(temp.Path, weighed, AnchorBatchMode.Apply, cancellationToken);
        var statusAlone = await harness.AnchorRegistryService.ApplyAsync(temp.Path, weighed with { AcceptOver = [new(One, "status")] }, AnchorBatchMode.Apply, cancellationToken);

        const string Split = $"the Trigger opens with the closed mark, {AnchorStatus.ClosedMark}, and the Status does not read closed";
        var trigger = $"{One}: its trigger was changed by the registries and by the agent since an earlier fold of this agent applied it, so the agent's text is written "
            + $"over the registries' only with {AnchorBatchRequest.AcceptOverOption} {One}:trigger; the dry run shows the three texts.";
        Assert.True(planned.Succeeded, string.Join("; ", planned.Problems));
        Assert.Equal([new AnchorRowCell(One, "status"), new AnchorRowCell(One, "trigger")], planned.UnacceptedOver);
        Assert.Empty(planned.Rows[0].Kept);

        // The status is both changed for the verdict it carries, the trigger in its own right: each line says which.
        Assert.Equal([Split, null], planned.Rows[0].Over.Select(cell => cell.Verdict));
        Assert.Equal(
            [
                $"{One}: its status carries the row's one verdict with its trigger, and the registries changed one of the two since an earlier fold of this agent applied it "
                    + $"and the agent the other, so that, taken one from each, the row would state two verdicts ({Split}): it is weighed as both changed, and the agent's "
                    + $"text is written over the registries' only with {AnchorBatchRequest.AcceptOverOption} {One}:status; the dry run shows the three texts.",
                trigger,
            ],
            refused.Problems);
        Assert.Equal([trigger], statusAlone.Problems);
        Assert.Equal(pending, File.ReadAllBytes(PendingPath(temp)));
        Assert.Equal(done, File.ReadAllBytes(DonePath(temp)));

        var applied = await harness.AnchorRegistryService.ApplyAsync(
            temp.Path, weighed with { AcceptOver = [new(One, "status"), new(One, "trigger")] }, AnchorBatchMode.Apply, cancellationToken);

        Assert.True(applied.Succeeded, string.Join("; ", applied.Problems));
        Assert.Empty(Rows(harness, PendingPath(temp)));
        var row = Assert.Single(Rows(harness, DonePath(temp)));
        Assert.Equal(AnchorStatus.Render(AnchorState.Closed), row.Status);
        Assert.Equal($"{AnchorStatus.ClosedMark} closed again by the lane", row.Trigger);
    }

    /// <summary>
    /// The mirror: a row the registries closed since the earlier fold - its status and its trigger - whose trigger the agent
    /// restated without the closed mark, its status declared open as it was then, is one verdict too, refused until both are
    /// named; named, the agent's open row is written and moved back to the pending registry.
    /// </summary>
    [Fact]
    public async Task ApplyAsync_WeighsTheStatusAndTheTriggerAsOneVerdict_WhereTheRegistriesClosedARowTheAgentKeepsOpen()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp, triggerCarriesVerdict: true);
        await harness.AnchorRegistryService.WriteAsync(temp.Path, Anchor(One), dryRun: false, cancellationToken);
        await harness.AnchorRegistryService.SetAsync(temp.Path, new AnchorSetRequest(One) { Status = "closed", Trigger = $"{AnchorStatus.ClosedMark} closed by hand" }, dryRun: false, cancellationToken);
        var earlier = Declared(One, "open", "work");
        var weighed = new AnchorBatchRequest([earlier with { Trigger = "the lane found more to do" }])
        {
            Earlier = new Dictionary<string, AnchorRowDeclaration>(AnchorIdMatch.Comparer) { [One] = earlier },
        };

        var refused = await harness.AnchorRegistryService.ApplyAsync(temp.Path, weighed, AnchorBatchMode.Apply, cancellationToken);
        var applied = await harness.AnchorRegistryService.ApplyAsync(
            temp.Path, weighed with { AcceptOver = [new(One, "status"), new(One, "trigger")] }, AnchorBatchMode.Apply, cancellationToken);

        Assert.Equal(
            [
                $"{One}: its status carries the row's one verdict with its trigger, and the registries changed one of the two since an earlier fold of this agent applied it "
                    + "and the agent the other, so that, taken one from each, the row would state two verdicts (the Status reads closed, and the Trigger does not open with "
                    + $"the closed mark, {AnchorStatus.ClosedMark}): it is weighed as both changed, and the agent's text is written over the registries' only with "
                    + $"{AnchorBatchRequest.AcceptOverOption} {One}:status; the dry run shows the three texts.",
                $"{One}: its trigger was changed by the registries and by the agent since an earlier fold of this agent applied it, so the agent's text is written "
                    + $"over the registries' only with {AnchorBatchRequest.AcceptOverOption} {One}:trigger; the dry run shows the three texts.",
            ],
            refused.Problems);
        Assert.True(applied.Succeeded, string.Join("; ", applied.Problems));
        Assert.Empty(Rows(harness, DonePath(temp)));
        var row = Assert.Single(Rows(harness, PendingPath(temp)));
        Assert.Equal(AnchorStatus.Render(AnchorState.Open), row.Status);
        Assert.Equal("the lane found more to do", row.Trigger);
    }

    /// <summary>
    /// A trigger only the agent changed carries the verdict too. An earlier fold recorded a closed row whose trigger stated
    /// no verdict - applied before the repository held a Trigger to one - the registries reopened it, and the agent, its
    /// status declared closed as it was then, opened its trigger with the closed mark: taken a cell from each side the row
    /// would state two verdicts, so its status and its trigger are both weighed as both changed for the verdict, and named,
    /// the agent's closed row is written.
    /// </summary>
    [Fact]
    public async Task ApplyAsync_WeighsATriggerOnlyTheAgentChanged_AsBothChanged_WhereBesideTheStatusTheRegistriesTookItWouldStateTwoVerdicts()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp, triggerCarriesVerdict: true);
        await harness.AnchorRegistryService.WriteAsync(temp.Path, Anchor(One), dryRun: false, cancellationToken);
        var earlier = Declared(One, "closed", "work");
        var weighed = new AnchorBatchRequest([earlier with { Trigger = $"{AnchorStatus.ClosedMark} trigger for {One}" }])
        {
            Earlier = new Dictionary<string, AnchorRowDeclaration>(AnchorIdMatch.Comparer) { [One] = earlier },
        };

        var planned = await harness.AnchorRegistryService.ApplyAsync(temp.Path, weighed, AnchorBatchMode.Plan, cancellationToken);
        var applied = await harness.AnchorRegistryService.ApplyAsync(
            temp.Path, weighed with { AcceptOver = [new(One, "status"), new(One, "trigger")] }, AnchorBatchMode.Apply, cancellationToken);

        const string Split = $"the Trigger opens with the closed mark, {AnchorStatus.ClosedMark}, and the Status does not read closed";
        Assert.True(planned.Succeeded, string.Join("; ", planned.Problems));
        Assert.Equal([new AnchorRowCell(One, "status"), new AnchorRowCell(One, "trigger")], planned.UnacceptedOver);
        Assert.Equal([Split, Split], planned.Rows[0].Over.Select(cell => cell.Verdict));
        Assert.True(applied.Succeeded, string.Join("; ", applied.Problems));
        var row = Assert.Single(Rows(harness, DonePath(temp)));
        Assert.Equal(AnchorStatus.Render(AnchorState.Closed), row.Status);
        Assert.Equal($"{AnchorStatus.ClosedMark} trigger for {One}", row.Trigger);
    }

    /// <summary>
    /// The verdict is weighed as one only where taking a cell from each side would have the row state two: a status the
    /// registries changed since the earlier fold that agrees with the trigger the agent restated is kept, as any cell only
    /// they changed is, and the trigger written, with no consent asked.
    /// </summary>
    [Fact]
    public async Task ApplyAsync_KeepsAStatusTheRegistriesChanged_WhereTheTriggerTheAgentRestatedStatesTheSameVerdict()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp, triggerCarriesVerdict: true);
        await harness.AnchorRegistryService.WriteAsync(temp.Path, Anchor(One), dryRun: false, cancellationToken);
        await harness.AnchorRegistryService.SetAsync(temp.Path, new AnchorSetRequest(One) { Status = "gated" }, dryRun: false, cancellationToken);
        var earlier = Declared(One, "open", "work");

        var applied = await harness.AnchorRegistryService.ApplyAsync(
            temp.Path,
            new AnchorBatchRequest([earlier with { Trigger = $"trigger for {One} as the lane restated it" }])
            {
                Earlier = new Dictionary<string, AnchorRowDeclaration>(AnchorIdMatch.Comparer) { [One] = earlier },
            },
            AnchorBatchMode.Apply,
            cancellationToken);

        Assert.True(applied.Succeeded, string.Join("; ", applied.Problems));
        Assert.Equal(AnchorCellNames.Status, Assert.Single(applied.Rows[0].Kept).Cell);
        Assert.Empty(applied.Rows[0].Over);
        var row = Assert.Single(Rows(harness, PendingPath(temp)));
        Assert.Equal(AnchorStatus.Render(AnchorState.Gated), row.Status);
        Assert.Equal($"trigger for {One} as the lane restated it", row.Trigger);
    }

    /// <summary>
    /// A declaration that states two verdicts itself is no one decision to take: the row is refused for the two verdicts
    /// before any cell of it is weighed, with no consent asked that could not mend it.
    /// </summary>
    [Fact]
    public async Task ApplyAsync_RefusesADeclarationThatStatesTwoVerdictsItself_AskingNoConsent()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp, triggerCarriesVerdict: true);
        await harness.AnchorRegistryService.WriteAsync(temp.Path, Anchor(One), dryRun: false, cancellationToken);
        await harness.AnchorRegistryService.SetAsync(temp.Path, new AnchorSetRequest(One) { Status = "gated" }, dryRun: false, cancellationToken);
        var earlier = Declared(One, "open", "work");

        var checkedOnly = await harness.AnchorRegistryService.ApplyAsync(
            temp.Path,
            new AnchorBatchRequest([earlier with { Trigger = $"{AnchorStatus.ClosedMark} trigger for {One}" }])
            {
                Earlier = new Dictionary<string, AnchorRowDeclaration>(AnchorIdMatch.Comparer) { [One] = earlier },
            },
            AnchorBatchMode.Check,
            cancellationToken);

        Assert.Equal([DeclaresTwo], checkedOnly.Problems);
    }

    /// <summary>
    /// A declaration that states two verdicts is refused whatever the row taken one from each side would state: here the
    /// registries closed the row since the earlier fold and the agent, its status still declared open, opened its trigger
    /// with the closed mark - weighed cell by cell, the status kept and the trigger the agent's, the row would state one
    /// verdict by chance, and a consent of its trigger would have written it. Refused alike, the consent named for it no
    /// typo, and nothing is written.
    /// </summary>
    [Fact]
    public async Task ApplyAsync_RefusesADeclarationThatStatesTwoVerdicts_ThoughTheRowTakenOneFromEachWouldStateOne()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp, triggerCarriesVerdict: true);
        await harness.AnchorRegistryService.WriteAsync(temp.Path, Anchor(One), dryRun: false, cancellationToken);
        await harness.AnchorRegistryService.SetAsync(temp.Path, new AnchorSetRequest(One) { Status = "closed", Trigger = $"{AnchorStatus.ClosedMark} closed by hand" }, dryRun: false, cancellationToken);
        var earlier = Declared(One, "open", "work");
        var declared = new AnchorBatchRequest([earlier with { Trigger = $"{AnchorStatus.ClosedMark} fixed by the lane" }])
        {
            Earlier = new Dictionary<string, AnchorRowDeclaration>(AnchorIdMatch.Comparer) { [One] = earlier },
        };
        var (pending, done) = (File.ReadAllBytes(PendingPath(temp)), File.ReadAllBytes(DonePath(temp)));

        var planned = await harness.AnchorRegistryService.ApplyAsync(temp.Path, declared, AnchorBatchMode.Plan, cancellationToken);
        var consented = await harness.AnchorRegistryService.ApplyAsync(temp.Path, declared with { AcceptOver = [new(One, "trigger")] }, AnchorBatchMode.Apply, cancellationToken);

        Assert.Equal([DeclaresTwo], planned.Problems);
        Assert.Empty(planned.UnacceptedOver);
        Assert.Equal([DeclaresTwo], consented.Problems);
        Assert.Equal(pending, File.ReadAllBytes(PendingPath(temp)));
        Assert.Equal(done, File.ReadAllBytes(DonePath(temp)));
    }

    /// <summary>The refusal of a declaration of row One that states two verdicts: its trigger closed, its status not.</summary>
    private static readonly string DeclaresTwo =
        $"{One}: The agent declares two verdicts: the Trigger opens with the closed mark, {AnchorStatus.ClosedMark}, and the Status does not read closed. "
            + $"anchors.triggerCarriesVerdict holds a row's Trigger to the verdict its Status states: open a closed row's Trigger with {AnchorStatus.ClosedMark}, "
            + "and no other row's, or set the status the Trigger means.";

    /// <summary>
    /// Where a Trigger carries no verdict, the status alone states it and is weighed as any cell: a status the agent's file
    /// still declares as it did at its earlier fold is no decision of the agent's, so the registries' reopening of the row is
    /// kept, whatever the agent's trigger says, and an --accept-over naming that status is refused as naming a cell not both
    /// changed.
    /// </summary>
    [Fact]
    public async Task ApplyAsync_WhereATriggerCarriesNoVerdict_KeepsAStatusTheRegistriesReopened_WhateverTheAgentsTriggerSays()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = await PrepareAsync(temp);
        var earlier = new AnchorRowDeclaration(One, "closed", $"{AnchorStatus.ClosedMark} closed by the lane", "work", "refs");
        await harness.AnchorRegistryService.WriteAsync(temp.Path, new AnchorWriteRequest(One, "P1", earlier.Trigger) { Status = "closed", ClosingWork = "work", CrossRefs = "refs" }, dryRun: false, cancellationToken);
        await harness.AnchorRegistryService.SetAsync(temp.Path, new AnchorSetRequest(One) { Status = "open", Trigger = "reopened: the fix did not hold" }, dryRun: false, cancellationToken);
        var weighed = new AnchorBatchRequest([earlier with { Trigger = $"{AnchorStatus.ClosedMark} closed again by the lane" }])
        {
            Earlier = new Dictionary<string, AnchorRowDeclaration>(AnchorIdMatch.Comparer) { [One] = earlier },
        };

        var stray = await harness.AnchorRegistryService.ApplyAsync(
            temp.Path, weighed with { AcceptOver = [new(One, "status"), new(One, "trigger")] }, AnchorBatchMode.Plan, cancellationToken);
        var applied = await harness.AnchorRegistryService.ApplyAsync(temp.Path, weighed with { AcceptOver = [new(One, "trigger")] }, AnchorBatchMode.Apply, cancellationToken);

        Assert.Equal([$"{AnchorBatchRequest.AcceptOverOption} {One}:status names a cell the registries and the agent did not both change since its earlier fold: drop it, or correct it."], stray.Problems);
        Assert.True(applied.Succeeded, string.Join("; ", applied.Problems));
        Assert.Equal(AnchorCellNames.Status, Assert.Single(applied.Rows[0].Kept).Cell);
        Assert.Null(Assert.Single(applied.Rows[0].Over).Verdict);
        var row = Assert.Single(Rows(harness, PendingPath(temp)));
        Assert.Equal(AnchorStatus.Render(AnchorState.Open), row.Status);
        Assert.Equal($"{AnchorStatus.ClosedMark} closed again by the lane", row.Trigger);
    }

    private static AnchorRowDeclaration Declared(string id, string status, string closing)
        => new(id, status, $"trigger for {id}", closing, "refs");

    private static async Task<HarnessFactory> PrepareAsync(TempDirectory temp, bool triggerCarriesVerdict = false)
    {
        var harness = new HarnessFactory();
        await harness.InitializeHarnessAsync(
            temp.Path,
            TestContext.Current.CancellationToken,
            triggerCarriesVerdict ? HarnessFactory.TriggerCarriesVerdict() : null);
        return harness;
    }

    private static AnchorWriteRequest Anchor(string id, string status = "open")
        => new(id, "P1", $"trigger for {id}") { Status = status, ClosingWork = "work", CrossRefs = "refs" };

    private static string PendingPath(TempDirectory temp) => temp.Combine(".plans", "_deferred-anchor-registry.md");

    private static string DonePath(TempDirectory temp) => temp.Combine(".plans", "_deferred-anchor-registry-done.md");

    private static IReadOnlyList<AnchorRow> Rows(HarnessFactory harness, string path)
        => AnchorRegistryDocument.Parse(File.ReadAllText(path), new AnchorIdRules("D", 3)).Rows;

    /// <summary>The registry lock, counting how often it is taken.</summary>
    private sealed class CountingLock(IAnchorRegistryLock inner) : IAnchorRegistryLock
    {
        public int Taken { get; private set; }

        public Task<T> RunExclusiveAsync<T>(AnchorRegistries registries, Func<T> work, CancellationToken cancellationToken)
        {
            Taken++;
            return inner.RunExclusiveAsync(registries, work, cancellationToken);
        }
    }

    /// <summary>A file system that fails one atomic write, as a crash between the two writes of a move would.</summary>
    private sealed class FailingWriteFileSystem(IFileSystem inner, int failOnWrite) : PassThroughFileSystem(inner)
    {
        private int _writes;

        public override void WriteAtomic(string path, Action<Stream> write, CancellationToken cancellationToken)
        {
            if (Interlocked.Increment(ref _writes) == failOnWrite)
            {
                throw new IOException("Simulated failure on the second write of a move.");
            }

            base.WriteAtomic(path, write, cancellationToken);
        }
    }
}
