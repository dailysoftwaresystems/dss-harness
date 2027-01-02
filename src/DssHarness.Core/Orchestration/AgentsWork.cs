using System.Text.Json;
using DssHarness.Core.Agents.SideTasks;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Platform;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;

namespace DssHarness.Core.Orchestration;

/// <summary>One path of the main checkout that held a change before an agent worked there.</summary>
/// <param name="Path">The path, relative to the checkout, as git spells it.</param>
/// <param name="Digest">What it held; null where no file was there.</param>
public sealed record AgentsWorkFound(string Path, string? Digest);

/// <summary>
/// What one author of agents' work - a side-task, or a run that was deleted - may have left in the main checkout that no commit took, as its file in
/// <see cref="HarnessLayout.AgentsWorkDirectory"/> holds it.
/// </summary>
/// <param name="Format">The form it is written in (<see cref="Newest"/>).</param>
/// <param name="By">Who worked there, as a person reads it.</param>
/// <param name="Since">The commit the checkout stood at; null where it had none.</param>
/// <param name="Open">Whether it may be at work still: each path that holds a change now, and did not hold that very one before (<paramref name="Found"/>), is then its.</param>
/// <param name="Found">What was changed there before it began, a person's own.</param>
/// <param name="Left">The paths it left changed, once it ended.</param>
public sealed record AgentsWorkRecord(int Format, string By, string? Since, bool Open, IReadOnlyList<AgentsWorkFound> Found, IReadOnlyList<string> Left)
{
    /// <summary>The newest form this build reads. One of a newer is not read, and so counts as agents' work.</summary>
    public const int Newest = 1;

    /// <summary>Whether it reads as one.</summary>
    internal bool Reads => Format is > 0 and <= Newest && !string.IsNullOrWhiteSpace(By) && Found is not null && Left is not null
        && Found.All(found => found is { Path.Length: > 0 }) && Left.All(path => !string.IsNullOrEmpty(path));
}

/// <summary>That a run's ledger of its folds owed no commit anything as it stood: by its length and the digest of its last line, for it is only ever added to.</summary>
/// <param name="Format">The form it is written in (<see cref="AgentsWorkRecord.Newest"/>).</param>
/// <param name="Length">Its length in bytes.</param>
/// <param name="Last">The digest of its last line.</param>
public sealed record AgentsWorkSettled(int Format, long Length, string Last);

/// <summary>
/// Whether the main checkout may hold agents' work no commit took, told by the harness itself: the folds of its runs, by their ledgers
/// (<see cref="FoldLedger"/>), and the work of its side-tasks and of the runs deleted since, by a record each (<see cref="AgentsWorkRecord"/>). What an agent left counts until a
/// commit takes those very paths, or they are put back. A person's own change of a path an agent left, and of any while a side-task is open, is not told from the agent's, so it is taken
/// for it; and so is a record or a ledger that does not read. What git ignores no record tells.
/// </summary>
/// <remarks>
/// A file an author, written whole beside its place and moved there, so two processes write no one file at once; what one reads, judges and takes away it reads
/// again under that file's lock, so one written meanwhile stands.
/// </remarks>
/// <param name="fileSystem">Keeps the records.</param>
/// <param name="git">Says what of the checkout is not committed.</param>
/// <param name="store">Reads the runs, their ledgers and the side-tasks' owners.</param>
/// <param name="identity">Tells whether the process that holds a side-task open lives.</param>
public sealed class AgentsWork(IFileSystem fileSystem, IGitClient git, OrchestrationStore store, IProcessIdentity identity)
{
    private const string SideTask = "side-task-";
    private const string Run = "run-";
    private const string Ledger = "ledger-";
    private const string Ending = ".json";

    /// <summary>Whether a commit or a person has still to take any of it.</summary>
    /// <param name="layout">The repository.</param>
    /// <param name="cancellationToken">Stops the reads.</param>
    public async Task<bool> StandsAsync(HarnessLayout layout, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(layout);

        try
        {
            return await FoldedAsync(layout, cancellationToken).ConfigureAwait(false) || await LeftAsync(layout, cancellationToken).ConfigureAwait(false);
        }
        catch (HarnessException ex) when (KnownCauses.Answerable(ex))
        {
            return true;
        }
    }

    /// <summary>
    /// Records that the agent of the side-task <paramref name="task"/> may write the checkout from now on, before it is first launched and before anything of the tree is asked for it: what is
    /// changed there now, but for what the side-task itself left when it was open before, is a person's.
    /// </summary>
    /// <param name="layout">The repository.</param>
    /// <param name="task">The side-task's name.</param>
    /// <param name="cancellationToken">Stops the reads and the write.</param>
    /// <exception cref="HarnessException">What is changed there could not be read, or the record not written.</exception>
    public async Task BeginAsync(HarnessLayout layout, string task, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(layout);

        var file = FileOf(layout, SideTask, task);
        var (entries, since) = await git.ReadStatusAtHeadAsync(layout.MainCheckoutRoot, cancellationToken).ConfigureAwait(false);
        var held = await HeldAsync(layout, Changed(entries), cancellationToken).ConfigureAwait(false);
        var before = fileSystem.IsFileOrUnlooked(file) ? Read(file) ?? Nothing : null;
        var its = before is null ? [] : Its(before, held);

        Write(layout, file, new AgentsWorkRecord(AgentsWorkRecord.Newest, $"side-task '{task}'", since, Open: true, [.. held.Where(one => !its.Contains(one.Key)).Select(one => new AgentsWorkFound(one.Key, one.Value))], []), cancellationToken);
    }

    /// <summary>Records what the side-task <paramref name="task"/> left there as it ended; takes its record away where that is nothing.</summary>
    /// <param name="layout">The repository.</param>
    /// <param name="task">The side-task's name.</param>
    /// <param name="cancellationToken">Stops the reads and the write.</param>
    public async Task EndAsync(HarnessLayout layout, string task, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(layout);

        var file = FileOf(layout, SideTask, task);

        if (fileSystem.IsFileOrUnlooked(file) && Read(file) is { } record)
        {
            Closed(layout, file, record, Its(record, await HeldAsync(layout, await ChangedAsync(layout, cancellationToken).ConfigureAwait(false), cancellationToken).ConfigureAwait(false)), cancellationToken);
        }
    }

    /// <summary>
    /// Keeps what the folds of the run <paramref name="run"/> owe a commit past its deletion, which takes its ledger away: each path they left, or, where the ledger does not read
    /// or a fold's write was never settled, whatever stands changed in the checkout.
    /// </summary>
    /// <param name="layout">The repository.</param>
    /// <param name="run">The run.</param>
    /// <param name="cancellationToken">Stops the write.</param>
    public void Keep(HarnessLayout layout, OrchestratorLayout run, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(run);

        FlowFoldLedgerFile? ledger;
        var whole = false;

        try
        {
            ledger = store.ReadFolds(run);
            whole = ledger?.Folds.Any(entry => entry.Unsettled) == true;
        }
        catch (HarnessException ex) when (KnownCauses.Answerable(ex))
        {
            (ledger, whole) = (null, true);
        }

        var file = FileOf(layout, Run, run.Name);
        var owed = FoldLedger.OwedPaths(ledger);

        // One a run of the same name left before it is kept with its.
        var before = fileSystem.IsFileOrUnlooked(file) ? Read(file) ?? Nothing : null;

        if (whole || owed.Count > 0)
        {
            Write(layout, file, new AgentsWorkRecord(AgentsWorkRecord.Newest, $"run '{run.Name}'", null, whole || before?.Open == true, [], [.. owed.Union(before?.Left ?? [], StringComparer.Ordinal)]), cancellationToken);
        }

        if (FileOf(layout, Ledger, run.Name) is var noted && fileSystem.StandsAtNameOrUnlooked(noted))
        {
            fileSystem.DeleteFile(noted);
        }
    }

    /// <summary>What a record that does not read is taken for: whatever stands changed is the agents'.</summary>
    private static readonly AgentsWorkRecord Nothing = new(AgentsWorkRecord.Newest, "unread", null, Open: true, [], []);

    /// <summary>Whether a fold of a run whose ledger stands holds what no commit took. A ledger found to owe nothing is noted, and not read again until it is added to.</summary>
    private async Task<bool> FoldedAsync(HarnessLayout layout, CancellationToken cancellationToken)
    {
        var owing = new List<(OrchestratorLayout Run, IReadOnlyList<string> Owed)>();

        foreach (var run in store.Orchestrators(layout))
        {
            Work.Step();

            if (!fileSystem.IsFileOrUnlooked(run.FoldsFile) || Noted(layout, run))
            {
                continue;
            }

            var ledger = store.ReadFolds(run);

            if (ledger?.Folds.Any(entry => entry.Unsettled) == true)
            {
                return true;
            }

            owing.Add((run, FoldLedger.OwedPaths(ledger)));
        }

        var standing = await FoldLedger.StandingAsync(git, fileSystem, layout.MainCheckoutRoot, owing.SelectMany(run => run.Owed), cancellationToken).ConfigureAwait(false);

        foreach (var (run, _) in owing.Where(run => !run.Owed.Any(standing.Contains)))
        {
            Note(layout, run, cancellationToken);
        }

        return standing.Count > 0;
    }

    /// <summary>Whether a side-task, or a run since deleted, left there what no commit took. A record nothing stands of any more is taken away, and one whose side-task's process went is ended as it stands.</summary>
    private async Task<bool> LeftAsync(HarnessLayout layout, CancellationToken cancellationToken)
    {
        List<string> files = fileSystem.IsDirectoryOrUnlooked(layout.AgentsWorkDirectory)
            ? [.. fileSystem.EnumerateFiles(layout.AgentsWorkDirectory, recursive: false).Where(file => Path.GetFileName(file) is var name && name.EndsWith(Ending, StringComparison.Ordinal)
                && (name.StartsWith(SideTask, StringComparison.Ordinal) || name.StartsWith(Run, StringComparison.Ordinal)))]
            : [];
        var unrecorded = AtWorkUnrecorded(layout);

        if (files.Count == 0 && !unrecorded)
        {
            return false;
        }

        var changed = await ChangedAsync(layout, cancellationToken).ConfigureAwait(false);

        if (unrecorded && changed.Count > 0)
        {
            return true;
        }

        IReadOnlyDictionary<string, string?>? held = null;
        var stands = false;

        foreach (var file in files)
        {
            Work.Step();

            if (Read(file) is not { } record)
            {
                // Gone since it was listed; else there, and it does not read.
                stands |= fileSystem.IsFileOrUnlooked(file);
                continue;
            }

            var its = Its(record, held ??= await HeldAsync(layout, changed, cancellationToken).ConfigureAwait(false));
            stands |= its.Count > 0;

            if (record.Open ? !Lives(layout, file) : its.Count == 0)
            {
                Closed(layout, file, record, its, cancellationToken);
            }
        }

        return stands;
    }

    /// <summary>Whether a side-task whose own record says it is open has no record here: one began by a build that kept none, or whose record was taken away.</summary>
    private bool AtWorkUnrecorded(HarnessLayout layout)
        => fileSystem.IsDirectoryOrUnlooked(layout.SideTasksDirectory)
            && fileSystem.EnumerateDirectories(layout.SideTasksDirectory)
                .Select(directory => SideTaskLayout.Of(layout, Path.GetFileName(Path.TrimEndingDirectorySeparator(directory))))
                .Any(task => !fileSystem.IsFileOrUnlooked(FileOf(layout, SideTask, task.Name)) && fileSystem.IsFileOrUnlooked(task.TaskFile) && IsOpen(task));

    private bool IsOpen(SideTaskLayout task)
    {
        try
        {
            return JsonStateFile.Read<SideTaskRecord>(fileSystem, task.TaskFile) is not { Status: SideTaskStatus.Ended };
        }
        catch (Exception ex) when (ex is JsonException || KnownCauses.FileFailure(ex))
        {
            return true;
        }
    }

    /// <summary>Whether what wrote the open record at <paramref name="file"/> may be at work still: a side-task a live process holds. A run that was deleted is none.</summary>
    private bool Lives(HarnessLayout layout, string file)
        => Path.GetFileName(file) is var name && name.StartsWith(SideTask, StringComparison.Ordinal)
            && new SideTaskOwner(fileSystem, store, identity).Open(SideTaskLayout.Of(layout, name[SideTask.Length..^Ending.Length]));

    /// <summary>The paths of <paramref name="held"/>, what stands changed in the checkout, that are the record's.</summary>
    private static HashSet<string> Its(AgentsWorkRecord record, IReadOnlyDictionary<string, string?> held)
    {
        var its = record.Left.Where(held.ContainsKey).ToHashSet(StringComparer.Ordinal);

        if (record.Open)
        {
            var found = record.Found.ToDictionary(one => one.Path, one => one.Digest, StringComparer.Ordinal);
            its.UnionWith(held.Where(one => !found.TryGetValue(one.Key, out var digest) || digest != one.Value).Select(one => one.Key));
        }

        return its;
    }

    /// <summary>Each path the checkout holds otherwise than its last commit, as git spells it: both of a rename's, and one whose name is no UTF-8 as git quotes it.</summary>
    private async Task<IReadOnlyList<string>> ChangedAsync(HarnessLayout layout, CancellationToken cancellationToken)
        => Changed(await git.ReadStatusAsync(layout.MainCheckoutRoot, cancellationToken).ConfigureAwait(false));

    private static IReadOnlyList<string> Changed(IReadOnlyList<GitStatusEntry> entries)
        => [.. entries.SelectMany(entry => entry.Paths).Select(name => name.IsUtf8 ? name.Text : name.Quoted).Distinct(StringComparer.Ordinal)];

    private async Task<IReadOnlyDictionary<string, string?>> HeldAsync(HarnessLayout layout, IReadOnlyList<string> paths, CancellationToken cancellationToken)
    {
        var held = new Dictionary<string, string?>(StringComparer.Ordinal);

        foreach (var path in paths)
        {
            Work.Step();
            var file = Path.Combine(layout.MainCheckoutRoot, path);
            held[path] = !UnfollowedFiles.IsBelowLink(fileSystem, layout.MainCheckoutRoot, path) && fileSystem.KindOf(file) == PathKind.File ? await FileContentHash.OfFileAsync(fileSystem, file, cancellationToken).ConfigureAwait(false) : null;
        }

        return held;
    }

    /// <summary>Ends <paramref name="record"/> with what it left, or takes it away where that is nothing - but where another process wrote it since it was read.</summary>
    private void Closed(HarnessLayout layout, string file, AgentsWorkRecord record, IReadOnlyCollection<string> left, CancellationToken cancellationToken)
        => Locked(file, () =>
        {
            if (Read(file) is not { } now || JsonSerializer.Serialize(now, JsonStateFile.LineOptions) != JsonSerializer.Serialize(record, JsonStateFile.LineOptions))
            {
                return;
            }

            if (left.Count == 0)
            {
                fileSystem.DeleteFile(file);
            }
            else
            {
                Put(layout, file, record with { Open = false, Found = [], Left = [.. left.Order(StringComparer.Ordinal)] }, cancellationToken);
            }
        });

    private void Write(HarnessLayout layout, string file, AgentsWorkRecord record, CancellationToken cancellationToken) => Locked(file, () => Put(layout, file, record, cancellationToken));

    private void Locked(string file, Action work)
        => MachineWideFile.Update(fileSystem, file, MachineWideFile.Window, () =>
        {
            work();
            return true;
        });

    private void Put<T>(HarnessLayout layout, string file, T record, CancellationToken cancellationToken)
    {
        fileSystem.CreateDirectory(layout.AgentsWorkDirectory);

        if (!fileSystem.FileExists(layout.AgentsWorkIgnoreFile))
        {
            fileSystem.WriteAllTextAtomic(layout.AgentsWorkIgnoreFile, HarnessLayout.SelfIgnoreRule, cancellationToken);
        }

        JsonStateFile.Write(fileSystem, file, record, cancellationToken);
    }

    /// <summary>The record at <paramref name="file"/>; null where none is there, or it does not read as one of a form this build knows.</summary>
    private AgentsWorkRecord? Read(string file) => ReadAs<AgentsWorkRecord>(file) is { Reads: true } record ? record : null;

    private T? ReadAs<T>(string file)
        where T : class
    {
        try
        {
            return JsonStateFile.Read<T>(fileSystem, file);
        }
        catch (Exception ex) when (ex is JsonException || KnownCauses.FileFailure(ex))
        {
            return null;
        }
    }

    private bool Noted(HarnessLayout layout, OrchestratorLayout run)
        => FileOf(layout, Ledger, run.Name) is var file && fileSystem.IsFileOrUnlooked(file) && ReadAs<AgentsWorkSettled>(file) is { Format: AgentsWorkRecord.Newest } noted && noted == Standing(run);

    /// <summary>Notes that the ledger owes nothing as it stands. One that cannot be noted is read again the next time.</summary>
    private void Note(HarnessLayout layout, OrchestratorLayout run, CancellationToken cancellationToken)
    {
        try
        {
            if (Standing(run) is { } standing)
            {
                Put(layout, FileOf(layout, Ledger, run.Name), standing, cancellationToken);
            }
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
        }
    }

    /// <summary>What tells the ledger from itself added to: its length, and its last line, read from its end alone.</summary>
    private AgentsWorkSettled? Standing(OrchestratorLayout run)
    {
        using var ledger = fileSystem.OpenRead(run.FoldsFile);
        var length = ledger.Length;

        for (var size = 4096L; ; size *= 2)
        {
            var read = new byte[Math.Min(size, length)];
            ledger.Position = length - read.Length;
            ledger.ReadExactly(read);

            // The line before the last line's own end.
            var begins = read.AsSpan().TrimEnd("\r\n"u8).LastIndexOf((byte)'\n');

            if (begins >= 0 || read.Length == length)
            {
                return new AgentsWorkSettled(AgentsWorkRecord.Newest, length, FileContentHash.Of(read.AsSpan(begins + 1)));
            }
        }
    }

    private static string FileOf(HarnessLayout layout, string kind, string name) => Path.Combine(layout.AgentsWorkDirectory, kind + name + Ending);
}
