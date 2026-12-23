using System.Globalization;
using System.Text.Json;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Output;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Waiting;

namespace DssHarness.Core.Agents;

/// <summary>
/// Where a run records what each key spent, for the next step's choice of one (<c>balanceKeyUsage</c>):
/// <c>.key-spend/&lt;week&gt;.jsonl</c> in the repository's records across runs, a file for each week, one line for a run's
/// every entry, however its launch ended - the time, the provider, the key's name (never its value), the model, the cost -
/// appended to the file of the week it was spent in. A key's last seven days are read for the balancing, of the files of
/// this week and the week before, and a week's file is dropped whole once its week ended seven days before an entry is
/// recorded, after that entry's line; what the same key spent in another repository, on another machine or in another tool is not seen.
/// </summary>
/// <remarks>
/// An earlier release kept the record whole in <c>key-spend.jsonl</c>, written again at each entry: that file is read with
/// the week's files while a line of it is within the week, and dropped whole by the first entry recorded once none is.
/// </remarks>
/// <param name="fileSystem">The file system the record is kept on.</param>
/// <param name="store">Runs the record's reads and writes in the repository's section across runs, so two engines never lose one a line.</param>
/// <param name="clock">Tells the time each line is written and the week it is read for.</param>
public sealed class AgentKeySpend(IFileSystem fileSystem, OrchestrationStore store, TimeProvider clock)
{
    /// <summary>
    /// The record's directory, in the repository's orchestrators directory: a name no orchestrator has, for none begins with
    /// a dot (<see cref="OrchestratorLayout.WebIndexesDirectoryName"/>).
    /// </summary>
    public const string DirectoryName = ".key-spend";

    /// <summary>What a week's file adds to the first day of its week, written <c>yyyy-MM-dd</c>.</summary>
    public const string FileExtension = ".jsonl";

    /// <summary>The record an earlier release kept whole, in the repository's orchestrators directory: read while a line of it is within the week.</summary>
    public const string EarlierFileName = "key-spend.jsonl";

    /// <summary>What the record is, as the refusal of a line of it that does not read names it.</summary>
    public const string RecordKind = "the record of what each key spent";

    /// <summary>How far back a key's spend is counted: seven days, for a provider's allowances are weekly.</summary>
    public static readonly TimeSpan Week = TimeSpan.FromDays(7);

    private readonly IFileSystem _fileSystem = fileSystem ?? throw new ArgumentNullException(nameof(fileSystem));
    private readonly OrchestrationStore _store = store ?? throw new ArgumentNullException(nameof(store));
    private readonly TimeProvider _clock = clock ?? throw new ArgumentNullException(nameof(clock));

    /// <summary>The record's directory, in the repository's orchestrators directory beside the section that guards it.</summary>
    /// <param name="layout">The repository.</param>
    public static string DirectoryOf(HarnessLayout layout)
    {
        ArgumentNullException.ThrowIfNull(layout);
        return Path.Combine(layout.OrchestratorsDirectory, DirectoryName);
    }

    /// <summary>The file of the week that holds <paramref name="at"/>, named by the first day of that week (<see cref="WeekOf"/>).</summary>
    /// <param name="layout">The repository.</param>
    /// <param name="at">A moment of the week.</param>
    public static string FileOf(HarnessLayout layout, DateTimeOffset at)
        => Path.Combine(DirectoryOf(layout), WeekOf(at).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + FileExtension);

    /// <summary>The record an earlier release kept whole, in the repository's orchestrators directory.</summary>
    /// <param name="layout">The repository.</param>
    public static string EarlierFileOf(HarnessLayout layout)
    {
        ArgumentNullException.ThrowIfNull(layout);
        return Path.Combine(layout.OrchestratorsDirectory, EarlierFileName);
    }

    /// <summary>
    /// The first moment of the week that holds <paramref name="at"/>: weeks of seven days counted from the Unix epoch, in
    /// UTC, so every engine on every machine names a moment's week alike.
    /// </summary>
    /// <param name="at">A moment.</param>
    public static DateTimeOffset WeekOf(DateTimeOffset at)
    {
        var since = at.UtcTicks - DateTimeOffset.UnixEpoch.UtcTicks;
        var into = ((since % Week.Ticks) + Week.Ticks) % Week.Ticks;

        return new DateTimeOffset(at.UtcTicks - into, TimeSpan.Zero);
    }

    /// <summary>
    /// What each of the keys spent in the last seven days, counted back from now: by provider and the key's name,
    /// whatever tier, model, step, run or side-task spent it. Read in the repository's section across runs, so a line
    /// another engine is writing is never half-read: the files of this week and the week before, the only two that can hold
    /// a line within the seven days, and the earlier release's file while it stands - each a line at a time, what a killed
    /// append left after the last whole line set aside, and a whole line that does not read refused by its file and number.
    /// </summary>
    /// <param name="layout">The repository whose record is read.</param>
    /// <exception cref="Results.HarnessException">A whole line of the record does not read as one (<see cref="OrchestrationStore.Unreadable(string, string, string)"/>).</exception>
    public IReadOnlyDictionary<(string Provider, string Key), decimal> Spent(HarnessLayout layout)
    {
        ArgumentNullException.ThrowIfNull(layout);

        var now = _clock.GetUtcNow();

        return _store.AcrossRuns(layout, () =>
        {
            var spent = new Dictionary<(string Provider, string Key), decimal>();

            foreach (var path in new[] { FileOf(layout, now - Week), FileOf(layout, now), EarlierFileOf(layout) })
            {
                foreach (var line in LinesOf(_fileSystem, path))
                {
                    if (now - line.Time <= Week)
                    {
                        var by = (line.Provider, line.Key);
                        spent[by] = spent.GetValueOrDefault(by) + line.Cost;
                    }
                }
            }

            return spent;
        });
    }

    /// <summary>
    /// The recorder a run hands its step's request: one line for the run's every entry, appended to the file of its week in
    /// the repository's section across runs, and only then the files of weeks that ended seven days before dropped: what
    /// could not be dropped answered apart from the line, which stands.
    /// </summary>
    /// <param name="layout">The repository whose record is written.</param>
    public IAgentSpendSink RecordingIn(HarnessLayout layout)
    {
        ArgumentNullException.ThrowIfNull(layout);
        return new Recorder(this, layout);
    }

    /// <summary>
    /// The whole lines of the record's file at <paramref name="path"/>, one at a time (<see cref="JsonStateFile.EachOfLog"/>):
    /// none where it is not there, what is not whole at its end set aside, and a whole line that is no line of it refused
    /// naming its remedy - the line, or the file, removed: the record is the balancing's alone, and what a removal takes is
    /// only no longer counted.
    /// </summary>
    private static IEnumerable<KeySpendLine> LinesOf(IFileSystem fileSystem, string path)
        => JsonStateFile.EachOfLog<KeySpendLine>(
                fileSystem,
                path,
                (number, why) => OrchestrationStore.Unreadable(
                    string.Create(CultureInfo.InvariantCulture, $"'{path}' is {RecordKind}, and does not read as one: line {number}: {why}."),
                    string.Create(CultureInfo.InvariantCulture, $" Nothing was changed: a record is never guessed at; remove line {number} of it, or the file, and what it held is no longer counted for the balancing of keys."),
                    met: null))
            .Where(read => read.Torn is null)
            .Select(read => read.Record!);

    /// <summary>
    /// Drops what holds no line within the week of <paramref name="now"/>: each week's file of the record's directory whose
    /// week ended seven days before it or earlier, with its writer's claim - any other file there left as it is - and the
    /// earlier release's file, read whole, where no line of it is within the week; each removal waits for a program that
    /// holds the file whatever stop came, as the line's opening does (<see cref="AppendLog.Remove"/>). An entry leaves the
    /// directory holding the files of its own week and the week before, with whatever a person put there, so a drop at each
    /// entry reads a few names.
    /// </summary>
    /// <exception cref="HarnessException">A whole line of the earlier release's file does not read as one, and nothing was dropped of it.</exception>
    /// <exception cref="IOException">A file could not be listed, read or removed; what was not removed stands.</exception>
    private void Drop(HarnessLayout layout, DateTimeOffset now)
    {
        var directory = DirectoryOf(layout);

        if (_fileSystem.IsDirectoryOrUnlooked(directory))
        {
            foreach (var file in _fileSystem.EnumerateFiles(directory, recursive: false).ToArray())
            {
                if (WeekNamed(Path.GetFileName(file)) is { } week && week + Week <= now - Week)
                {
                    AppendLog.Remove(_fileSystem, file, Waits.Told, _clock, CancellationToken.None, GivenNone.Stands);
                }
            }
        }

        var earlier = EarlierFileOf(layout);

        if (_fileSystem.IsFileOrUnlooked(earlier) && !LinesOf(_fileSystem, earlier).Any(line => now - line.Time <= Week))
        {
            AppendLog.Remove(_fileSystem, earlier, Waits.Told, _clock, CancellationToken.None, GivenNone.Stands);
        }
    }

    /// <summary>The first moment of the week a file of the record is named for; null for a name no week's file has.</summary>
    private static DateTimeOffset? WeekNamed(string name)
        => name.EndsWith(FileExtension, StringComparison.Ordinal)
            && DateTime.TryParseExact(name[..^FileExtension.Length], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var day)
                ? new DateTimeOffset(day, TimeSpan.Zero)
                : null;

    /// <summary>
    /// One run's recorder: each line appended to the file of its week in the section across runs, and only then what holds
    /// no line within the week dropped (<see cref="Drop"/>) - so a line writes what it adds, and the record holds no more
    /// than two weeks. The line is appended whatever stop came, in the section, whose wait to enter stands as the append's
    /// wait for a program holding the file does (<see cref="GivenNone.Stands"/>): a record of what was spent, never lost to
    /// an interrupt that comes while another engine holds the section. The drop is the record's upkeep, never the line's
    /// price: what it could not drop is answered apart from the line, which stands, and dropped by a later entry.
    /// </summary>
    private sealed class Recorder(AgentKeySpend spend, HarnessLayout layout) : IAgentSpendSink
    {
        private readonly AgentKeySpend _spend = spend;
        private readonly HarnessLayout _layout = layout;

        public string? Record(string provider, string? key, string model, decimal cost)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(provider);
            ArgumentException.ThrowIfNullOrWhiteSpace(model);
            ArgumentOutOfRangeException.ThrowIfNegative(cost);

            if (key is not { Length: > 0 })
            {
                // A client that signs in with the machine's login reads no key, and nothing of the login is counted.
                return null;
            }

            var now = _spend._clock.GetUtcNow();

            return _spend._store.AcrossRuns(_layout, () =>
            {
                _spend._fileSystem.CreateDirectory(DirectoryOf(_layout));

                using (var log = AppendLog.OpenOnceFree(_spend._fileSystem, FileOf(_layout, now), Waits.Told, _spend._clock, CancellationToken.None, GivenNone.Stands))
                {
                    log.Append(JsonSerializer.Serialize(new KeySpendLine(now, provider, key, model, cost), JsonStateFile.LineOptions));
                }

                try
                {
                    _spend.Drop(_layout, now);
                    return null;
                }
                catch (Exception ex) when (KnownCauses.FileFailure(ex) || KnownCauses.Answerable(ex))
                {
                    return ReportText.Sentence(ex.Message);
                }
            }, CancellationToken.None, GivenNone.Stands);
        }
    }
}

/// <summary>One line of the record of what each key spent: one entry's spend, by the key's name and never its value.</summary>
/// <param name="Time">When it was recorded.</param>
/// <param name="Provider">The provider the key is of.</param>
/// <param name="Key">The key's name.</param>
/// <param name="Model">The model the entry ran on.</param>
/// <param name="Cost">What it cost.</param>
internal sealed record KeySpendLine(DateTimeOffset Time, string Provider, string Key, string Model, decimal Cost);

/// <summary>Where a run's step says each key a provider refuses it, the moment it does, for the steps that start later to pass it over.</summary>
public interface IAgentRefusedKeySink
{
    /// <summary>Records that the key of this name was refused.</summary>
    /// <param name="key">The key's name, never its value.</param>
    /// <exception cref="IOException">It could not be recorded.</exception>
    void Refused(string key);
}

/// <summary>Where a run's step records what each key spent: one line for the run's every entry, by the key's name and never its value.</summary>
public interface IAgentSpendSink
{
    /// <summary>Records one entry's cost, spent by the key's name on the model.</summary>
    /// <param name="provider">The provider the key is of.</param>
    /// <param name="key">The key's name; null for the machine's login, which nothing is counted of.</param>
    /// <param name="model">The model the entry ran on.</param>
    /// <param name="cost">What it cost - what the client reported, where it does, else what the engine counted.</param>
    /// <returns>
    /// Why the record's upkeep after the line - dropping what no week reads any more - could not be done, as a sentence, the
    /// line recorded all the same; null where nothing of it failed.
    /// </returns>
    /// <exception cref="IOException">The line could not be recorded.</exception>
    string? Record(string provider, string? key, string model, decimal cost);
}
