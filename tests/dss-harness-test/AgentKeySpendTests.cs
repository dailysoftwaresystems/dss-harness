using System.Globalization;
using DssHarness.Core.Agents;
using DssHarness.Core.Configuration;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Secrets;

namespace DssHarness.Tests;

/// <summary>
/// What each key spent, for the next step's choice of one (<c>balanceKeyUsage</c>): the record across runs written by
/// the key's name and never its value, a line appended to the file of its week, its week read, a week's file dropped whole
/// once its week ended seven days before an entry - and the order the keys run in, the least spent first, a tie in the
/// list's order.
/// </summary>
public sealed class AgentKeySpendTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>The spend record over a repository of a temporary directory, on the clock a test advances.</summary>
    private static (AgentKeySpend Spend, TempDirectory Temp, ManualClock Clock) Record()
    {
        var temp = new TempDirectory();
        var clock = new ManualClock();
        var harness = new HarnessFactory();
        var spend = new AgentKeySpend(harness.FileSystem, new OrchestrationStore(harness.FileSystem, harness.Output), clock);

        return (spend, temp, clock);
    }

    /// <summary>What a key spent is recorded by its name and never its value, and read back as the key's week.</summary>
    [Fact]
    public void WhatAKeySpent_IsRecordedByName_NeverByValue_AndReadAsItsWeek()
    {
        var (spend, temp, clock) = Record();
        using var owned = temp;
        var layout = new HarnessLayout(temp.Path, temp.Path);
        var sink = spend.RecordingIn(layout);

        sink.Record("anthropic", "ANTHROPIC_SPARE", "claude-opus-5-5", 0.03m);
        sink.Record("anthropic", "ANTHROPIC_KEY", "claude-fable-5-1", 0.01m);
        sink.Record("anthropic", "ANTHROPIC_SPARE", "claude-fable-5-1", 0.02m);
        sink.Record("anthropic", key: null, "claude-opus-5-5", 0.05m);

        var spent = spend.Spent(layout);

        Assert.Equal(0.05m, spent[("anthropic", "ANTHROPIC_SPARE")]);
        Assert.Equal(0.01m, spent[("anthropic", "ANTHROPIC_KEY")]);
        Assert.Equal(2, spent.Count);

        var written = File.ReadAllText(AgentKeySpend.FileOf(layout, clock.GetUtcNow()));

        Assert.DoesNotContain("sk-", written, StringComparison.Ordinal);
        Assert.Contains("\"key\":\"ANTHROPIC_SPARE\"", written, StringComparison.Ordinal);
        Assert.Equal(3, written.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Length);
    }

    /// <summary>
    /// A key's spend line whose wait to enter the repository's section across runs another engine holds as the command's
    /// interrupt comes is kept: the wait stands whatever stop came, as the line's put does - the line written once the holder
    /// lets go - for a record of what was spent is never lost to a stop, and the week's balancing counts it. Red where the
    /// wait ends at the work's stop, the line lost and the stop raised.
    /// </summary>
    [Fact]
    public void AKeysSpendLineWhoseSectionAnotherEngineHoldsAsTheStopComes_IsKept()
    {
        using var temp = new TempDirectory();
        using var interrupted = new CancellationTokenSource();
        var harness = new HarnessFactory();
        var layout = new HarnessLayout(temp.Path, temp.Path);
        var sections = new HeldTillItsStop(harness.Output) { Held = OrchestrationStore.RunsSectionFile(layout) };
        var spend = new AgentKeySpend(harness.FileSystem, new OrchestrationStore(harness.FileSystem, harness.Output, sections), new ManualClock());
        interrupted.Cancel();

        using (FileHolds.StoppedBy(interrupted.Token))
        {
            spend.RecordingIn(layout).Record("anthropic", "ANTHROPIC_KEY", "claude-opus-5-5", 0.03m);
        }

        Assert.False(Assert.Single(sections.Given).CanBeCanceled);
        Assert.Equal(0.03m, spend.Spent(layout)[("anthropic", "ANTHROPIC_KEY")]);
    }

    /// <summary>
    /// The record an earlier release kept whole is read with the week's files while a line of it is within the week, its
    /// older lines not counted, and is dropped whole by the first entry recorded once none is: what it held of the week
    /// counted till then, and never read again. Red where the earlier file is not read, or never dropped.
    /// </summary>
    [Fact]
    public void AnEarlierReleasesRecord_IsReadWhileALineOfItIsWithinTheWeek_ThenDroppedWhole()
    {
        var (spend, temp, clock) = Record();
        using var owned = temp;
        var layout = new HarnessLayout(temp.Path, temp.Path);
        var earlier = AgentKeySpend.EarlierFileOf(layout);
        Directory.CreateDirectory(layout.OrchestratorsDirectory);

        // The lines as an earlier release wrote them: whole, each ended by the system's line end.
        File.WriteAllText(
            earlier,
            $"{{\"time\":\"{(clock.GetUtcNow() - AgentKeySpend.Week - TimeSpan.FromDays(1)).ToString("O", CultureInfo.InvariantCulture)}\",\"provider\":\"anthropic\",\"key\":\"ANTHROPIC_OLD\",\"model\":\"m\",\"cost\":9}}{Environment.NewLine}"
            + $"{{\"time\":\"{clock.GetUtcNow().ToString("O", CultureInfo.InvariantCulture)}\",\"provider\":\"anthropic\",\"key\":\"ANTHROPIC_KEY\",\"model\":\"m\",\"cost\":1}}{Environment.NewLine}");

        spend.RecordingIn(layout).Record("anthropic", "ANTHROPIC_SPARE", "m", 0.01m);

        Assert.True(File.Exists(earlier));
        Assert.Equal(
            new Dictionary<(string Provider, string Key), decimal> { [("anthropic", "ANTHROPIC_KEY")] = 1m, [("anthropic", "ANTHROPIC_SPARE")] = 0.01m },
            spend.Spent(layout));

        // Past the week of every line of it: the next entry drops it, and what it held is counted no more.
        clock.Advance(AgentKeySpend.Week + TimeSpan.FromHours(1));
        spend.RecordingIn(layout).Record("anthropic", "ANTHROPIC_SPARE", "m", 0.02m);

        Assert.False(File.Exists(earlier));
        Assert.Equal(
            new Dictionary<(string Provider, string Key), decimal> { [("anthropic", "ANTHROPIC_SPARE")] = 0.02m },
            spend.Spent(layout));
    }

    /// <summary>
    /// A week's file is kept while a line of it can be within the week of an entry, and dropped whole, with its writer's
    /// claim, by the first entry recorded once its week ended seven days before - to the moment; a file of the directory
    /// that is no week's is left as it is. Red where the old weeks' files are never dropped, or dropped a moment early.
    /// </summary>
    [Fact]
    public void AWeeksFile_IsDroppedWhole_ByTheFirstEntryOnceItsWeekEndedSevenDaysBefore()
    {
        var (spend, temp, clock) = Record();
        using var owned = temp;
        var layout = new HarnessLayout(temp.Path, temp.Path);
        var sink = spend.RecordingIn(layout);
        var first = clock.GetUtcNow();
        var week = AgentKeySpend.WeekOf(first);
        var directory = AgentKeySpend.DirectoryOf(layout);
        string[] Files() => [.. Directory.GetFiles(directory).Select(file => Path.GetFileName(file)).Order(StringComparer.Ordinal)];
        string Name(DateTimeOffset at) => Path.GetFileName(AgentKeySpend.FileOf(layout, at));

        sink.Record("anthropic", "ANTHROPIC_KEY", "m", 1m);
        File.WriteAllText(Path.Combine(directory, "notes.txt"), "a person's own");

        // A moment before the first week ended seven days before: its file stays, and the week's sum counts nothing of it.
        clock.Advance(week + AgentKeySpend.Week + AgentKeySpend.Week - TimeSpan.FromSeconds(1) - first);
        var second = clock.GetUtcNow();
        sink.Record("anthropic", "ANTHROPIC_KEY", "m", 2m);

        Assert.Equal([Name(first), $"{Name(first)}.lock", Name(second), $"{Name(second)}.lock", "notes.txt"], Files());

        clock.Advance(TimeSpan.FromSeconds(1));
        var third = clock.GetUtcNow();
        sink.Record("anthropic", "ANTHROPIC_KEY", "m", 4m);

        Assert.Equal([Name(second), $"{Name(second)}.lock", Name(third), $"{Name(third)}.lock", "notes.txt"], Files());
        Assert.Equal(6m, spend.Spent(layout)[("anthropic", "ANTHROPIC_KEY")]);
    }

    /// <summary>
    /// Each entry recorded writes its own line alone, however many came before it in the week: the bytes the record's
    /// writes take grow with the entries, never with the entries times the record. Red where an entry writes the record
    /// whole again.
    /// </summary>
    [Fact]
    public void AnEntryRecorded_WritesItsLineAlone_HoweverManyCameBefore()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var files = new CountedFiles(harness.FileSystem);

        // A clock that stands still: every line is the same, so the bytes one adds are the same at any length.
        var spend = new AgentKeySpend(files, new OrchestrationStore(harness.FileSystem, harness.Output), new ManualClock());
        var layout = new HarnessLayout(temp.Path, temp.Path);
        var sink = spend.RecordingIn(layout);
        var recorded = 0;

        _ = LinearWork.Grows(
            entries =>
            {
                for (; recorded < entries; recorded++)
                {
                    sink.Record("anthropic", "ANTHROPIC_KEY", "m", 0.5m);
                }

                return files.Writes.Values.Sum();
            },
            10,
            "the bytes the record's writes take");

        Assert.Equal(15m, spend.Spent(layout)[("anthropic", "ANTHROPIC_KEY")]);
    }

    /// <summary>
    /// What a killed append left after a week's file's last whole line is set aside by a read and cut by the next entry,
    /// whose line follows the whole ones; a whole line that is no line of the record is refused, naming the file and the
    /// line - never skipped as if the key had spent nothing there. Red where a torn tail refuses the record, or a line
    /// that does not read is passed over.
    /// </summary>
    [Fact]
    public void AWeeksFileWhoseLastAppendWasCutOff_IsReadToItsLastWholeLine_AndALineThatDoesNotReadIsRefused()
    {
        var (spend, temp, clock) = Record();
        using var owned = temp;
        var layout = new HarnessLayout(temp.Path, temp.Path);
        var sink = spend.RecordingIn(layout);
        var file = AgentKeySpend.FileOf(layout, clock.GetUtcNow());

        sink.Record("anthropic", "ANTHROPIC_KEY", "m", 1m);
        File.AppendAllText(file, "{\"time\":\"2026-");

        Assert.Equal(1m, spend.Spent(layout)[("anthropic", "ANTHROPIC_KEY")]);

        sink.Record("anthropic", "ANTHROPIC_KEY", "m", 2m);

        Assert.Equal(3m, spend.Spent(layout)[("anthropic", "ANTHROPIC_KEY")]);
        Assert.Equal(2, File.ReadAllText(file).Count(character => character == '\n'));

        File.AppendAllText(file, "null\n");

        var refused = Assert.Throws<HarnessException>(() => spend.Spent(layout));

        Assert.Equal(
            (HarnessExit.Refused, true, $"'{file}' is {AgentKeySpend.RecordKind}, and does not read as one: line 3: it holds null. Nothing was changed: a record is never guessed at; remove line 3 of it, or the file, and what it held is no longer counted for the balancing of keys."),
            (refused.ExitCode, refused.Unreadable, refused.Message));
    }

    /// <summary>
    /// An entry appends its line first, and only then drops what the record no longer reads: an old week's file another
    /// program holds - a reader, a virus scanner - is waited for until it lets go, and then dropped with its claim, the
    /// entry's line already on the disk and nothing answered apart from it. Red where the drop comes before the line, or a
    /// held file is refused at once and said as the record's upkeep that failed.
    /// </summary>
    /// <remarks>
    /// The wait for the holder is timed on the record's own clock, as every wait between two tries is: the clock here passes
    /// each wait at once and moves on by it (<see cref="JumpingClock"/>), so the row ends on every system and waits none of
    /// the machine's time - a clock that never moves would leave the wait for the holder unending.
    /// </remarks>
    [Fact]
    public void AnOldWeeksFileAnotherProgramHolds_IsWaitedFor_AfterTheEntrysLineIsAppended()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var clock = new JumpingClock();
        var layout = new HarnessLayout(temp.Path, temp.Path);
        var old = AgentKeySpend.FileOf(layout, clock.GetUtcNow());
        var files = new HeldOnce(harness.FileSystem, old);
        var spend = new AgentKeySpend(files, new OrchestrationStore(harness.FileSystem, harness.Output), clock);
        var sink = spend.RecordingIn(layout);

        Assert.Null(sink.Record("anthropic", "ANTHROPIC_KEY", "m", 1m));

        clock.Advance(AgentKeySpend.Week + AgentKeySpend.Week + AgentKeySpend.Week);
        var now = AgentKeySpend.FileOf(layout, clock.GetUtcNow());
        files.Acts.Clear();
        files.Refusals = 1;

        Assert.Null(sink.Record("anthropic", "ANTHROPIC_KEY", "m", 2m));

        // The line first; then the old file's claim, and the file itself refused once by its holder and removed once free.
        Assert.Equal([$"open {now}", $"remove {old}.lock", $"remove {old}", $"remove {old}"], files.Acts);

        // The one refusal was waited out once, for the first wait a holder is given, before the removal was made again.
        Assert.Equal([FileHolds.FirstWait], clock.Waits);
        Assert.Equal([Path.GetFileName(now), $"{Path.GetFileName(now)}.lock"], Directory.GetFiles(AgentKeySpend.DirectoryOf(layout)).Select(file => Path.GetFileName(file)).Order(StringComparer.Ordinal));
        Assert.Equal(2m, spend.Spent(layout)[("anthropic", "ANTHROPIC_KEY")]);
    }

    /// <summary>
    /// A line of the earlier release's record that does not read never costs an entry its own line: the line is appended,
    /// and the earlier file left as it is is answered apart from it, as the record's upkeep that failed, in the refusal's
    /// words, which name the remedy - the line, or the file, removed - as the week's read does. Red where the drop is made
    /// before the line, its failure takes the line's place, or the refusal names no remedy.
    /// </summary>
    [Fact]
    public void AnEarlierReleasesLineThatDoesNotRead_IsAnsweredWithItsRemedy_AndTheEntrysLineStillAppended()
    {
        var (spend, temp, clock) = Record();
        using var owned = temp;
        var layout = new HarnessLayout(temp.Path, temp.Path);
        var earlier = AgentKeySpend.EarlierFileOf(layout);
        Directory.CreateDirectory(layout.OrchestratorsDirectory);
        File.WriteAllText(earlier, "null\n");
        var refusal = $"'{earlier}' is {AgentKeySpend.RecordKind}, and does not read as one: line 1: it holds null. Nothing was changed: a record is never guessed at; remove line 1 of it, or the file, and what it held is no longer counted for the balancing of keys.";

        Assert.Equal(refusal, spend.RecordingIn(layout).Record("anthropic", "ANTHROPIC_KEY", "m", 1m));

        Assert.Equal("null\n", File.ReadAllText(earlier));
        Assert.Single(File.ReadAllLines(AgentKeySpend.FileOf(layout, clock.GetUtcNow())));
        Assert.Equal(refusal, Assert.Throws<HarnessException>(() => spend.Spent(layout)).Message);
    }

    /// <summary>The keys of one model run in the order of least spent, a tie in the list's order; the models' order is untouched.</summary>
    [Fact]
    public void TheKeysOfOneModel_RunInOrderOfLeastSpent_ATieInTheListsOrder_TheModelsUntouched()
    {
        var (providers, layout, keys, temp) = Order.Ready(["ANTHROPIC_KEY=sk-first", "ANTHROPIC_SPARE=sk-second", "ANTHROPIC_THIRD=sk-third", "CLAUDE_API_KEY=sk-api"]);
        using var owned = temp;
        var spent = new Dictionary<(string Provider, string Key), decimal>
        {
            [("anthropic", "ANTHROPIC_SPARE")] = 3,
            [("anthropic", "ANTHROPIC_KEY")] = 1,
        };

        var order = AgentStepOrder.Of(
            providers,
            new AgentResolution(
                new AgentModelEntry("claude-opus-5-5", "anthropic", "claude-api", "ANTHROPIC_KEY", null),
                [
                    new AgentModelEntry("claude-opus-5-5", "anthropic", "claude-api", "ANTHROPIC_SPARE", null),
                    new AgentModelEntry("claude-opus-5-5", "anthropic", "claude-api", "ANTHROPIC_THIRD", null),
                    new AgentModelEntry("claude-haiku-5-3", "anthropic-api", "claude-api", "CLAUDE_API_KEY", null),
                ],
                Tier: "best"),
            layout,
            keys,
            toolConfigDirectory: null,
            spent);

        // The third key spent nothing - the least - and the spare the most; a tie (the haiku's only key, its own
        // provider) keeps the list's order, and the models' order is untouched.
        Assert.Equal(
            ["ANTHROPIC_THIRD", "ANTHROPIC_KEY", "ANTHROPIC_SPARE", "CLAUDE_API_KEY"],
            order.Select(entry => entry.Key));
    }
}

/// <summary>
/// A file system that says each opening for appending and each removal it is asked for, in order, and refuses the removal of
/// <paramref name="held"/> as another program's hold <see cref="Refusals"/> times.
/// </summary>
file sealed class HeldOnce(IFileSystem inner, string held) : PassThroughFileSystem(inner)
{
    /// <summary>How many removals of the held file are refused yet.</summary>
    public int Refusals { get; set; }

    /// <summary>Each opening for appending and each removal, in order: <c>open &lt;path&gt;</c>, <c>remove &lt;path&gt;</c>.</summary>
    public List<string> Acts { get; } = [];

    public override IAppendFile OpenForAppend(string path)
    {
        Acts.Add($"open {path}");
        return base.OpenForAppend(path);
    }

    public override void DeleteFile(string path)
    {
        Acts.Add($"remove {path}");

        if (path == held && Refusals-- > 0)
        {
            throw HeldRefusals.Of($"'{path}' is held by another program.");
        }

        base.DeleteFile(path);
    }
}

/// <summary>The configuration and slot the balance's order is built over.</summary>
file static class Order
{
    public static (AgentProviders Providers, HarnessLayout Layout, AgentKeyStore Keys, TempDirectory Temp) Ready(string[] slot)
    {
        var temp = new TempDirectory();
        var platform = HostDoubles.Platform(home: temp.Path);
        var layout = new HarnessLayout(temp.Path, temp.Path);
        var permissions = FilePermissionsFactory.Create();

        foreach (var line in slot)
        {
            var file = Path.Combine(temp.Path, ".harness-config", "workflows", ".env", $"{line[..line.IndexOf('=')]}.env");
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, line + Environment.NewLine);
            permissions.ProtectSecret(file);
        }

        var config = new HarnessConfig
        {
            TierConfig = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase) { ["best"] = ["claude-opus-5-5", "claude-haiku-5-3"] },
            Providers =
            [
                new AgentProviderConfig
                {
                    Name = "anthropic",
                    Type = "anthropic",
                    Api = "https://api.anthropic.com",
                    ApiKeyNames = ["ANTHROPIC_KEY", "ANTHROPIC_SPARE", "ANTHROPIC_THIRD"],
                    Client = "claude-api",
                    Models = [new AgentModelConfig { Code = "claude-opus-5-5", Name = "Opus", Tiers = ["best"], Efforts = ["high"], ContextTokens = 200000, MaxOutputTokens = 32000 }],
                },
                new AgentProviderConfig
                {
                    Name = "anthropic-api",
                    Type = "anthropic",
                    Api = "https://api.anthropic.com",
                    ApiKeyNames = ["CLAUDE_API_KEY"],
                    Client = "claude-api",
                    Models = [new AgentModelConfig { Code = "claude-haiku-5-3", Name = "Haiku", Tiers = ["best"], Efforts = ["high"], ContextTokens = 200000, MaxOutputTokens = 32000 }],
                },
            ],
        };

        var (providers, problems) = AgentProviders.Resolve(config);

        Assert.Empty(string.Join("; ", problems));
        Assert.NotNull(providers);

        return (providers!, layout, new AgentKeyStore(new PhysicalFileSystem(permissions), permissions, platform), temp);
    }
}
