using System.Text.Json.Serialization;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Output;
using DssHarness.Core.Results;

namespace DssHarness.Core.Git;

/// <summary>
/// Why a git of the tool's was refused where this process's own launches would not have it refused: the work of another
/// process's launch, which still runs, writes there (<see cref="GitDirectoryPins.HeldByOthers"/>). It ends by itself, as that
/// process does, so a step of a run waits for it, and a command typed by hand is told whose it is. Carried on the refusal
/// (<see cref="HarnessException.GitHeldBy"/>, <see cref="CommandOutcome.GitHeldBy"/>), never told from its words.
/// </summary>
public sealed class LaunchHold
{
    private readonly Func<bool> _lives;
    private readonly Func<bool, string?> _waits;

    /// <summary>A hold of <paramref name="said"/>.</summary>
    /// <param name="said">Who holds it and since when, each by its run or command and its process.</param>
    /// <param name="lives">Whether any of them still runs.</param>
    /// <param name="waits">Told that this process waits for them, or waits no more: answers why it cannot wait, where it cannot.</param>
    internal LaunchHold(string said, Func<bool> lives, Func<bool, string?> waits) => (Said, _lives, _waits) = (said, lives, waits);

    /// <summary>Who holds the place and since when: <c>run r1 (pid 12), since 2026-09-30 16:32:14Z</c>, each of several so.</summary>
    public string Said { get; }

    /// <summary>Whether any of those that hold it still runs.</summary>
    public bool Lives => _lives();

    /// <summary>
    /// Records for every process of the account that this one waits for those that hold the place. Null where it may wait; why
    /// it may not where one of them waits for this process in its turn, for neither would ever end.
    /// </summary>
    public string? Wait() => _waits(true);

    /// <summary>Takes back what <see cref="Wait"/> recorded.</summary>
    public void WaitsNoMore() => _ = _waits(false);

    /// <summary>What a refusal adds for the place's holders.</summary>
    internal string Beside => $" - so while the work of {Said} may write there, and no longer than it runs";

    /// <summary>The hold <paramref name="raised"/> or what caused it carries; null where none does.</summary>
    /// <param name="raised">What was raised.</param>
    public static LaunchHold? Of(Exception? raised)
    {
        for (var at = raised; at is not null; at = at.InnerException)
        {
            if (KnownCauses.Answerable(at) && at is HarnessException { GitHeldBy: { } held })
            {
                return held;
            }
        }

        return null;
    }
}

public sealed partial class GitWorkRecords
{
    /// <summary>The holds this process waits on now, each as often as it does.</summary>
    private readonly List<IReadOnlyList<GitWorkRecord>> _waiting = [];

    /// <summary>What this process does, as the lines of others name it: its run, once one said so (<see cref="Works"/>), else its command.</summary>
    private volatile string? _does;

    /// <summary>Whether only this process's own record is read (<see cref="OfThisProcess"/>).</summary>
    private bool Alone { get; init; }

    /// <summary>These records as they would stand were no other process's launch alive.</summary>
    internal GitWorkRecords OfThisProcess() => new(fileSystem, identity, file, _inAnothers, account, clock) { Alone = true, Native = Native };

    /// <summary>Whether <paramref name="record"/> counts: its process still runs, and is this one where only its own record is read.</summary>
    private bool Live(GitWorkRecord record) => Alone ? Mine(record) : identity.Stands(record);

    /// <summary>Says what this process does, for the lines of others that wait for it or are refused over it.</summary>
    /// <param name="what">Its run, or its command, as a line names it.</param>
    public void Works(string what)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(what);
        _does = what;
    }

    /// <summary>
    /// The hold on <paramref name="places"/> of the other processes whose launches' work may write one of them, or whose
    /// launches pinned a tree that holds one; of every other launch's where none is told so. Null where no other launch runs.
    /// </summary>
    /// <param name="places">Each place, whole.</param>
    internal LaunchHold? HoldOf(IReadOnlyList<string> places)
    {
        List<GitWorkRecord> others = [.. (Read()?.Records ?? []).Where(record => !Mine(record) && identity.Stands(record))];

        if (others.Count == 0)
        {
            return null;
        }

        List<string> whole = [.. places.Select(Whole)];
        List<GitWorkRecord> there = [.. others.Where(record => record.Writes is null || whole.Any(place => WritesIt(record, place) || (record.Pins ?? []).Any(pin => Within(pin.Tree, place) || Within(pin.CommonDirectory, place))))];
        IReadOnlyList<GitWorkRecord> holders = there.Count > 0 ? there : others;

        var launches = Launches(path => MachineWideFile.Update(fileSystem, path, MachineWideFile.Window, () => ReadLaunches(path)));

        return new(ReportText.Listed(holders.Select(record => Named(record, launches.Find(launch => IsOf(launch, record)))), "and"), () => holders.Any(identity.Stands), waits => Waits(holders, waits));
    }

    /// <summary>The file's name, beside <see cref="FileName"/>: what is told of each process that launches work or waits (<see cref="GitLaunch"/>).</summary>
    public const string LaunchesName = "git-launches.json";

    /// <summary>What to do about <see cref="LaunchesName"/> where it does not read.</summary>
    public const string RemoveLaunches = $"Remove it once no {ToolPackage.Command} runs on this machine.";

    private static string LaunchesBeside(string path) => Path.Combine(Path.GetDirectoryName(path)!, LaunchesName);

    /// <summary>What <paramref name="read"/> finds told of the launches; nothing where no file can be named, or it does not read: it tells whose a launch is and since when, and no guard rests on it.</summary>
    private List<GitLaunch> Launches(Func<string, (List<GitLaunch> Launches, HarnessException? Unread)> read) => file is { } path ? read(path).Launches : [];

    /// <summary>What stands in <see cref="LaunchesName"/> beside <paramref name="path"/>, and why it could not be read where it could not; under the one lock both files are changed under.</summary>
    private (List<GitLaunch> Launches, HarnessException? Unread) ReadLaunches(string path)
    {
        var beside = LaunchesBeside(path);
        var unread = MachineWideFile.RefusedHolds<GitLaunchFile>(
            fileSystem,
            beside,
            ex => $"The record of what each process that launches work does and waits for '{beside}' could not be read: {ReportText.Sentence(ex.Message)}",
            RemoveLaunches,
            out var held);

        return ([.. held?.Launches ?? []], unread);
    }

    private void WriteLaunches(string path, List<GitLaunch> launches, string unwritten)
        => MachineWideFile.Written(
            $"The record of what each process that launches work does and waits for '{LaunchesBeside(path)}'",
            unwritten,
            () => JsonStateFile.Write(fileSystem, LaunchesBeside(path), new GitLaunchFile(launches), CancellationToken.None));

    /// <summary>
    /// Tells of this process, as its launch is recorded at <paramref name="path"/>, what it does and since when, and takes out what is told of
    /// processes that have ended. A file that does not read is left as it is: another process's wait may stand in it.
    /// </summary>
    private void Began(string path)
    {
        var (launches, unread) = ReadLaunches(path);

        if (unread is not null)
        {
            return;
        }

        var mine = launches.Find(identity.IsThisProcess) ?? GitLaunch.Of(identity);
        WriteLaunches(path, [.. launches.Where(launch => !identity.IsThisProcess(launch) && identity.Stands(launch)), mine with { Since = mine.Since ?? (clock ?? TimeProvider.System).GetUtcNow(), Does = _does }], Unwritten);
    }

    /// <summary>Takes out what is told of this process, which ends, and of those that have ended; a file that does not read is left as it is.</summary>
    private void Left(string path)
    {
        var (launches, unread) = ReadLaunches(path);
        List<GitLaunch> kept = [.. launches.Where(launch => !identity.IsThisProcess(launch) && identity.Stands(launch))];

        if (unread is null && kept.Count < launches.Count)
        {
            WriteLaunches(path, kept, "It stays as it is.");
        }
    }

    private static bool IsOf(IRecordedProcess told, IRecordedProcess process) => GitWorkWaited.Of(told) == GitWorkWaited.Of(process);

    private string Named(IRecordedProcess process, GitLaunch? told)
        => $"{told?.Does ?? "a dssharness command"} ({identity.Name(process.Machine, process.ProcessId, process.System)}){(told?.Since is { } since ? string.Create(System.Globalization.CultureInfo.InvariantCulture, $", since {since:u}") : string.Empty)}";

    /// <summary>
    /// Records that this process waits for <paramref name="holders"/>, or waits for them no more. Where one of them, or one it
    /// waits for in its turn, waits for this process, nothing is recorded, and that is answered: each reads the others' waits
    /// under the one lock the record is written under, so of two that would wait for each other the second is told. A process of a
    /// version that tells no wait waits for none. Where what others wait for cannot be read, it is answered that too, and nothing waits.
    /// </summary>
    private string? Waits(IReadOnlyList<GitWorkRecord> holders, bool waits)
    {
        if (file is not { } path)
        {
            return null;
        }

        lock (_waiting)
        {
            if (!waits)
            {
                _ = _waiting.Remove(holders);
            }

            return MachineWideFile.Update(fileSystem, path, MachineWideFile.Window, () =>
            {
                var (launches, unread) = ReadLaunches(path);

                if (unread is not null)
                {
                    return $"whether one of them waits for this one cannot be told. {unread.Message}";
                }

                List<GitLaunch> live = [.. launches.Where(launch => identity.IsThisProcess(launch) || identity.Stands(launch))];

                if (waits)
                {
                    if (Round(live, holders) is { } round)
                    {
                        return $"{Named(round, round)} waits in its turn for this one to end, so neither would ever go on";
                    }

                    _waiting.Add(holders);
                }

                Recorded[this] = true;
                var mine = live.Find(identity.IsThisProcess) ?? GitLaunch.Of(identity) with { Does = _does };
                List<GitWorkWaited> waited = [.. _waiting.SelectMany(static holders => holders).Select(GitWorkWaited.Of).Distinct()];
                WriteLaunches(path, [.. live.Where(launch => !identity.IsThisProcess(launch)), mine with { WaitsFor = waited.Count == 0 ? null : waited }], "It waits for no other process until it can be.");

                return null;
            });
        }
    }

    /// <summary>The one of <paramref name="live"/> that <paramref name="holders"/> lead to by what each waits for, and that waits for this process; null where none does.</summary>
    private GitLaunch? Round(IReadOnlyList<GitLaunch> live, IReadOnlyList<GitWorkRecord> holders)
    {
        var byProcess = new Dictionary<GitWorkWaited, GitLaunch>();

        foreach (var launch in live)
        {
            byProcess[GitWorkWaited.Of(launch)] = launch;
        }

        var seen = new HashSet<GitWorkWaited>();
        var next = new Queue<GitWorkWaited>(holders.Select(GitWorkWaited.Of));

        while (next.TryDequeue(out var at))
        {
            if (!seen.Add(at) || !byProcess.TryGetValue(at, out var launch))
            {
                continue;
            }

            foreach (var waited in launch.WaitsFor ?? [])
            {
                if (identity.IsThisProcess(waited))
                {
                    return launch;
                }

                next.Enqueue(waited);
            }
        }

        return null;
    }
}

/// <summary>The file of what is told of each process that launches work or waits (<see cref="GitWorkRecords.LaunchesName"/>).</summary>
/// <param name="Launches">One entry for each process.</param>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Skip)]
public sealed record GitLaunchFile(IReadOnlyList<GitLaunch> Launches);

/// <summary>
/// What is told of one process that launches work, or waits for another's: beside its <see cref="GitWorkRecord"/>, never in it, for a version that
/// does not know these keys reads that one. No git is refused, and none let run, by what stands here, so a key a later version adds is passed
/// over by this one: whoever adds a key that a git is decided by has to find it another way to the versions beside it.
/// </summary>
/// <param name="Machine">The machine it runs on.</param>
/// <param name="ProcessId">Its id.</param>
/// <param name="ProcessStamp">What tells it from a later process given its id; null where the system would not say.</param>
/// <param name="System">The system it runs on.</param>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Skip)]
public sealed record GitLaunch(string Machine, int ProcessId, string? ProcessStamp, string? System = null) : IRecordedProcess
{
    /// <summary>When its first launch was recorded; left out where it waits and launched nothing.</summary>
    public DateTimeOffset? Since { get; init; }

    /// <summary>What the process does, as a line names it - its run, or its command; left out where nothing said so.</summary>
    public string? Does { get; init; }

    /// <summary>The processes whose end it waits for, for their launches' work may write where it was to run git (<see cref="LaunchHold.Wait"/>); left out where none.</summary>
    public IReadOnlyList<GitWorkWaited>? WaitsFor { get; init; }

    /// <summary>This process's, nothing told yet.</summary>
    internal static GitLaunch Of(IProcessIdentity identity) => new(identity.CurrentMachine, identity.CurrentId, identity.Current, identity.CurrentSystem);
}

/// <summary>A process another waits for the end of (<see cref="GitLaunch.WaitsFor"/>).</summary>
/// <param name="Machine">The machine it runs on.</param>
/// <param name="ProcessId">Its id.</param>
/// <param name="ProcessStamp">What tells it from a later process given its id; null where the system would not say.</param>
/// <param name="System">The system it runs on.</param>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Skip)]
public sealed record GitWorkWaited(string Machine, int ProcessId, string? ProcessStamp, string? System = null) : IRecordedProcess
{
    /// <summary>The process of <paramref name="record"/>.</summary>
    internal static GitWorkWaited Of(IRecordedProcess record) => new(record.Machine, record.ProcessId, record.ProcessStamp, record.System);
}
