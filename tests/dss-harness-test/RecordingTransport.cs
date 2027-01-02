using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Hosts;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;
using DssHarness.Core.Sync;

namespace DssHarness.Tests;

/// <summary>
/// Everything the transport it wraps does, counting what it was asked and holding what it was
/// given. A real transport does the work - a <see cref="LocalSyncTransport"/> against a directory
/// here, or one reaching this build's own agent - so what a test asserts about a host's copy is what
/// a copy actually became rather than what a stand-in was told to say.
/// </summary>
/// <param name="inner">The transport that does the work.</param>
/// <param name="losesAFileWhenVerifying">
/// Whether to drop a file from the verification's manifest, which is what a copy that did not land
/// intact looks like from here.
/// </param>
/// <param name="reports">
/// The host to answer as, since the local transport is always <c>local</c> and the one thing
/// <c>--adopt</c> decides is which host a directory belongs to.
/// </param>
internal sealed class RecordingTransport(
    ISyncTransport inner,
    bool losesAFileWhenVerifying = false,
    HostId? reports = null) : ISyncTransport
{
    /// <summary>Ends what the transport recorded opened.</summary>
    public ValueTask DisposeAsync() => inner.DisposeAsync();

    private int _manifests;
    private int _writes;

    /// <summary>Whether a batch is being carried, so a file of it is not counted as a write of its own.</summary>
    private bool _batching;

    /// <summary>How many times the copy's files were read, every byte of each.</summary>
    public int ManifestsRead => _manifests;

    /// <summary>How many times both halves were asked together.</summary>
    public int Inspections { get; private set; }

    /// <summary>How many times existence was asked on its own.</summary>
    public int RootExistsAsked { get; private set; }

    /// <summary>How many times the mark was asked on its own.</summary>
    public int MarksAsked { get; private set; }

    /// <summary>Every path written, in order, whether or not the write was then undone.</summary>
    public List<string> Written { get; } = [];

    /// <summary>Each reading a finished copy was marked as holding, in order.</summary>
    public List<CopyReading> Readings { get; } = [];

    /// <summary>The tree each finished copy was marked as made from, in order, beside <see cref="Readings"/>.</summary>
    public List<string?> Trees { get; } = [];

    /// <summary>Every path deleted, in order.</summary>
    public List<string> Deleted { get; } = [];

    /// <summary>Every path asked to be deleted, whatever came of it, in order, with the stop it was asked under.</summary>
    public List<(string Path, bool Stoppable)> DeleteAsked { get; } = [];

    /// <summary>How many files each request for deletions named, in order.</summary>
    public List<int> DeletionRequests { get; } = [];

    /// <summary>
    /// What to answer about the copy instead of looking, or <see langword="null"/> to look. A host
    /// whose copy is missing or is a directory the harness never made is a state a test cannot
    /// reach by writing files, because the answer is about a marker that is not there.
    /// </summary>
    public SyncInspectAnswer? Answers { get; init; }

    /// <summary>
    /// Which write to fail, counting from one, or zero to fail none. What a link that dropped part
    /// way through a transfer looks like from here.
    /// </summary>
    public int FailsWrite { get; init; }

    /// <summary>What happens once the workers in a copy were removed there, before the host's answer is in.</summary>
    public Action? OnceWorkersWent { get; init; }

    /// <summary>What happens as each deletion is asked, before it is made.</summary>
    public Action? WhileDeleting { get; init; }

    /// <summary>Whether the host answers no deletion, for the cleanup whose host was lost under it.</summary>
    public bool AnswersNoDeletion { get; init; }

    /// <summary>Whether a deletion the host does not answer (<see cref="AnswersNoDeletion"/>) never reached it.</summary>
    public bool UnreachedByDeletion { get; init; }

    /// <summary>Whether a deletion the host does not answer (<see cref="AnswersNoDeletion"/>) was made there before its answer was lost.</summary>
    public bool LosesAnswerOfDeletion { get; init; }

    /// <summary>
    /// What a deletion ends with once it was made there, given which deletion it is, counting from one, where it is given and
    /// answers one: what this machine could not read of the host's answer.
    /// </summary>
    public Func<int, Exception?>? EndsDeletion { get; init; }

    /// <summary>What each request for deletions ends with once every file of it was answered, where given.</summary>
    public Exception? EndsDeletionRequest { get; init; }

    /// <summary>
    /// Which deletions the host refuses as it answers each, counting from one: a file it cannot remove,
    /// whose next it may still remove.
    /// </summary>
    public IReadOnlyCollection<int> RefusesDeletion { get; init; } = [];

    /// <summary>
    /// The directories here a host of another system stands for, each by the name that host gives it: a WSL distribution
    /// names its files as Linux does, and the transport here reads none of those names whole on Windows. Each path the host
    /// is handed - a root, a place it is to keep a pull from - is read at the directory here below the longest of these that
    /// holds it, <c>/</c> standing for the rest of the host's own files, and each path here the host answers with or says in
    /// a failure is said back as the host names it. None where the host names the directories here as they are spelt, as a
    /// host over ssh in these tests does.
    /// </summary>
    public IReadOnlyList<(string Spelt, string Here)> Spelling { get; init; } = [];

    /// <summary>Each list of places handed, as it is read here: one list for each handed, as a pull hands each of its reads one.</summary>
    private readonly ConditionalWeakTable<IReadOnlyList<IsolatedPath>, IReadOnlyList<IsolatedPath>> _placesHere = [];

    /// <summary>
    /// Where <paramref name="path"/>, as the host names it, is here: below the longest of <see cref="Spelling"/> that holds
    /// it, or as it is where none does.
    /// </summary>
    /// <param name="path">A path as the host names it.</param>
    public string Here(string path)
    {
        foreach (var (spelt, here) in Spelling.OrderByDescending(name => name.Spelt.Length))
        {
            var below = spelt == "/" ? (path.StartsWith('/') ? path[1..] : null)
                : path == spelt ? string.Empty
                : path.StartsWith(spelt + "/", StringComparison.Ordinal) ? path[(spelt.Length + 1)..]
                : null;

            if (below is not null)
            {
                return below.Length == 0 ? here : Path.Combine(here, below.Replace('/', Path.DirectorySeparatorChar));
            }
        }

        return path;
    }

    /// <summary><paramref name="places"/>, as the host names them, read here: the same list for the same list handed.</summary>
    private IReadOnlyList<IsolatedPath> Here(IReadOnlyList<IsolatedPath> places)
        => Spelling.Count == 0 ? places : _placesHere.GetValue(places, handed => [.. handed.Select(place => place with { Path = Here(place.Path) })]);

    /// <summary>
    /// <paramref name="text"/> as the host says it: each path here below one of <see cref="Spelling"/> - up to a quote, a
    /// space or the end, as a path of these tests, which holds neither, is said - named as the host names it.
    /// </summary>
    /// <param name="text">A path, or what a failure says.</param>
    private string Said(string text)
    {
        foreach (var (spelt, here) in Spelling.OrderByDescending(name => name.Here.Length))
        {
            text = Regex.Replace(
                text,
                Regex.Escape(here) + @"(?<below>(?:[\\/][^\\/'\s]*)*)(?![^\\/'\s])",
                match => match.Groups["below"].Value is { Length: > 0 } below
                    ? spelt.TrimEnd('/') + below.Replace('\\', '/')
                    : spelt);
        }

        return text;
    }

    /// <summary>What the workers' removal answers, each worker named as the host names it.</summary>
    private WorkersRemoval Said(WorkersRemoval removal)
        => Spelling.Count == 0
            ? removal
            : removal with
            {
                Removed = [.. removal.Removed.Select(worker => worker with { Path = Said(worker.Path) })],
                Left = [.. removal.Left.Select(worker => worker with { Path = Said(worker.Path), Why = Said(worker.Why) })],
                Untold = removal.Untold is { } place ? place with { Path = Said(place.Path), Place = Said(place.Place) } : null,
            };

    /// <summary>What the transport here answers, a failure of it said as the host says it.</summary>
    private async Task<T> Spoken<T>(Func<Task<T>> asked)
    {
        try
        {
            return await asked().ConfigureAwait(false);
        }
        catch (HarnessException failure) when (Spelling.Count > 0)
        {
            throw new HarnessException(failure.ExitCode, Said(failure.Message), failure.InnerException)
            {
                Cause = Said(failure.Cause),
                MarkerUnread = failure.MarkerUnread,
                KeptBy = failure.KeptBy is { } kept ? kept with { Path = Said(kept.Path), Why = Said(kept.Why) } : null,
            };
        }
    }

    /// <summary>What the transport here does, a failure of it said as the host says it.</summary>
    private async Task Spoken(Func<Task> asked)
    {
        try
        {
            await asked().ConfigureAwait(false);
        }
        catch (HarnessException failure) when (Spelling.Count > 0)
        {
            throw new HarnessException(failure.ExitCode, Said(failure.Message), failure.InnerException)
            {
                Cause = Said(failure.Cause),
                MarkerUnread = failure.MarkerUnread,
            };
        }
    }

    public HostId Host => reports ?? inner.Host;

    public int PieceBytes => Pieces ?? inner.PieceBytes;

    /// <summary>The most bytes a piece of a file holds over this connection, where a test sets it: a file of a few bytes then crosses in pieces.</summary>
    public int? Pieces { get; init; }

    /// <summary>
    /// Which write - a whole file's, or a file's put in place from its pieces - is made and its answer then lost, counting from
    /// one, and every one after it, however often it is made again; or zero for none: the host put the file in place, and the connection ended before it said so.
    /// </summary>
    public int LosesAnswerOfWrite { get; init; }

    /// <summary>What the request whose answer was lost ends with, where this write is the one (<see cref="LosesAnswerOfWrite"/>).</summary>
    private void Answered()
    {
        if (LosesAnswerOfWrite > 0 && _writes >= LosesAnswerOfWrite)
        {
            throw HostOutages.Unreported("ssh vps: the connection ended before it answered.", HostAgentProtocol.NewNonce(), new HostCallEnd.Lost("the connection ended", Unreached: false));
        }
    }

    public Task<bool> RootExistsAsync(string root, CancellationToken cancellationToken = default)
    {
        RootExistsAsked++;
        return Answers is { } answer ? Task.FromResult(answer.Exists) : Spoken(() => inner.RootExistsAsync(Here(root), cancellationToken));
    }

    /// <summary>What the host's look at its copy ends with, where it fails: a host's agent ending as the machine's failure there.</summary>
    public HarnessException? FailsInspecting { get; init; }

    /// <summary>
    /// What a question the host is asked before anything of its copy is written ends with, given the name of the method that
    /// asks it, where it answers one: its look at the copy, at which names it takes for one, at whether it holds each, at what
    /// it holds.
    /// </summary>
    public Func<string, Exception?>? EndsQuestion { get; set; }

    public Task<SyncInspectAnswer> InspectAsync(string root, GitHistoryWanted? wanted = null, CancellationToken cancellationToken = default)
    {
        Inspections++;

        if (EndsQuestion?.Invoke(nameof(InspectAsync)) is { } ended)
        {
            return Task.FromException<SyncInspectAnswer>(ended);
        }

        if (FailsInspecting is { } failing)
        {
            throw failing;
        }

        return Answers is { } answer ? Task.FromResult(answer) : LookedAsync();

        async Task<SyncInspectAnswer> LookedAsync()
        {
            var looked = await Spoken(() => inner.InspectAsync(Here(root), wanted, cancellationToken)).ConfigureAwait(false);

            return InspectedAs is { } inspected ? inspected(looked) : looked;
        }
    }

    /// <summary>What a look at the copy comes back as, where given: a copy on another file system than this machine's.</summary>
    public Func<SyncInspectAnswer, SyncInspectAnswer>? InspectedAs { get; init; }

    public Task<CopyMark> ReadMarkAsync(string root, CancellationToken cancellationToken = default)
    {
        MarksAsked++;
        return Answers is { } answer ? Task.FromResult(answer.Mark) : Spoken(() => inner.ReadMarkAsync(Here(root), cancellationToken));
    }

    /// <summary>Every mark the copy was given, in order.</summary>
    public List<CopyMark> Marked { get; } = [];

    public Task CreateRootAsync(string root, CopyMark mark = CopyMark.Complete, CancellationToken cancellationToken = default)
    {
        Marked.Add(mark);
        return Spoken(() => inner.CreateRootAsync(Here(root), mark, cancellationToken));
    }

    public Task MarkFinishedAsync(string root, CopyReading reading, CopiedFrom? from, CancellationToken cancellationToken = default)
    {
        Marked.Add(CopyMark.Complete);
        Readings.Add(reading);
        Trees.Add(from?.Tree);
        return Spoken(() => inner.MarkFinishedAsync(Here(root), reading, from, cancellationToken));
    }

    public Task InitialiseRepositoryAsync(string root, string? objectFormat = null, CancellationToken cancellationToken = default)
        => Spoken(() => inner.InitialiseRepositoryAsync(Here(root), objectFormat, cancellationToken));

    /// <summary>Every piece of a pack the copy was sent: the pack's name, where the piece starts, and how many bytes it is.</summary>
    public List<(string Pack, long Offset, int Bytes)> HistorySent { get; } = [];

    /// <summary>
    /// Which piece of a pack to fail, counting from one over every pack sent, or zero to fail none: what a link that
    /// dropped part way through a pack looks like from here.
    /// </summary>
    public int FailsPiece { get; set; }

    public Task SendHistoryAsync(string root, string pack, long offset, byte[] piece, CancellationToken cancellationToken = default)
    {
        HistorySent.Add((pack, offset, piece.Length));

        return HistorySent.Count == FailsPiece
            ? throw new HarnessException(HarnessExit.HostUnavailable, $"the link dropped sending the piece at {offset}")
            : Spoken(() => inner.SendHistoryAsync(Here(root), pack, offset, piece, cancellationToken));
    }

    /// <summary>Every history the copy was asked to take, in order.</summary>
    public List<GitHistoryTaken> HistoryTaken { get; } = [];

    public Task<GitHeadMoved> TakeHistoryAsync(string root, GitHistoryTaken taken, CancellationToken cancellationToken = default)
    {
        HistoryTaken.Add(taken);
        return Spoken(() => inner.TakeHistoryAsync(Here(root), taken, cancellationToken));
    }

    /// <summary>Every set of paths the copy's index was made to hold, in the order asked.</summary>
    public List<IReadOnlyList<string>> Indexed { get; } = [];

    /// <summary>The files of each of <see cref="Indexed"/> the copy's index was to record as ones that can be run, in the order asked.</summary>
    public List<IReadOnlySet<string>> IndexedRunning { get; } = [];

    /// <summary>
    /// Whether each file of the copy can be run, by its path, where given: a copy whose file system keeps that, whatever this
    /// machine's does. What each write says of a file is kept here, a file none said anything of being one that cannot, and
    /// every reading of the copy answers it - and is null, as the disk is asked, where none is given.
    /// </summary>
    public Dictionary<string, bool>? Running { get; init; }

    /// <summary>What each file written was said to be, in order: one that can be run, one that cannot, or null where nothing said.</summary>
    public List<(string Path, bool? Executable)> WrittenRunning { get; } = [];

    private void Lands(string relativePath, bool? executable)
    {
        WrittenRunning.Add((relativePath, executable));

        if (Running is { } running && (executable is not null || !running.ContainsKey(relativePath)))
        {
            running[relativePath] = executable is true;
        }
    }

    public Task IndexAsync(string root, IReadOnlyList<string> paths, IReadOnlySet<string> executable, CancellationToken cancellationToken = default, IReadOnlyDictionary<string, string>? submodules = null)
    {
        Indexed.Add(paths);
        IndexedRunning.Add(executable);
        return Spoken(() => inner.IndexAsync(Here(root), paths, executable, cancellationToken, submodules));
    }

    /// <summary>Every request about the copy's submodules, in order: what was asked, and of which.</summary>
    public List<(string Asked, IReadOnlyList<string> Of)> Submodules { get; } = [];

    /// <summary>What a request about the copy's submodules ends with instead of being made, given its name, where it answers one.</summary>
    public Func<string, Exception?>? EndsSubmodules { get; set; }

    private Task<T> OfSubmodules<T>(string asked, IEnumerable<string> of, Func<Task<T>> made)
    {
        Submodules.Add((asked, [.. of]));

        return EndsSubmodules?.Invoke(asked) is { } ended ? Task.FromException<T>(ended) : Spoken(made);
    }

    public Task<IReadOnlyList<SubmoduleHeld>> InspectSubmodulesAsync(string root, IReadOnlyList<SubmoduleAsked> asked, CancellationToken cancellationToken = default)
        => OfSubmodules("inspect", asked.Select(each => each.Path), () => inner.InspectSubmodulesAsync(Here(root), asked, cancellationToken));

    public Task SendSubmoduleHistoryAsync(string root, IReadOnlyList<SubmodulePiece> pieces, CancellationToken cancellationToken = default)
        => OfSubmodules(
            "history",
            pieces.Select(piece => piece.Path),
            async () =>
            {
                await inner.SendSubmoduleHistoryAsync(Here(root), pieces, cancellationToken);
                return true;
            });

    public Task<IReadOnlyList<GitHeadMoved?>> PlaceSubmodulesAsync(string root, IReadOnlyList<SubmodulePlaced> submodules, CancellationToken cancellationToken = default)
        => OfSubmodules("place", submodules.Select(each => each.Path), () => inner.PlaceSubmodulesAsync(Here(root), submodules, cancellationToken));

    public Task RemoveSubmodulesAsync(string root, IReadOnlyList<string> paths, CancellationToken cancellationToken = default)
        => OfSubmodules(
            "remove",
            paths,
            async () =>
            {
                await inner.RemoveSubmodulesAsync(Here(root), paths, cancellationToken);
                return true;
            });

    /// <summary>Every set of paths a plan was admitted by, in the order asked.</summary>
    public List<IReadOnlyList<string>> Admitted { get; } = [];

    /// <summary>What happens as each set of paths is asked to be admitted, before it is: the host refusing one, say.</summary>
    public Func<Task>? WhileAdmitting { get; init; }

    public async Task AdmitAsync(string root, IReadOnlyList<string> paths, CancellationToken cancellationToken = default)
    {
        Admitted.Add(paths);

        if (EndsQuestion?.Invoke(nameof(AdmitAsync)) is { } ended)
        {
            throw ended;
        }

        if (WhileAdmitting is { } whileAdmitting)
        {
            await whileAdmitting().ConfigureAwait(false);
        }

        await Spoken(() => inner.AdmitAsync(Here(root), paths, cancellationToken)).ConfigureAwait(false);

        AfterAdmitted?.Invoke();
    }

    /// <summary>What happens once each set of paths was admitted, the host's answer come: the command stopped, say.</summary>
    public Action? AfterAdmitted { get; set; }

    /// <summary>Each list of names the host was asked which of it takes for one, in order.</summary>
    public List<IReadOnlyList<string>> NamesAsked { get; } = [];

    public Task<IReadOnlyList<int>> TakenForOneAsync(string root, IReadOnlyList<string> names, CancellationToken cancellationToken = default)
    {
        NamesAsked.Add(names);

        if (EndsQuestion?.Invoke(nameof(TakenForOneAsync)) is { } ended)
        {
            return Task.FromException<IReadOnlyList<int>>(ended);
        }

        return Spoken(() => inner.TakenForOneAsync(Here(root), names, cancellationToken));
    }

    /// <summary>Each list of files the host was asked what it holds at, in order.</summary>
    public List<IReadOnlyList<string>> HeldAsked { get; } = [];

    /// <summary>What asking what the copy holds ends with, made as it is asked; <see langword="null"/> to look.</summary>
    public Func<Exception>? FailsHeld { get; set; }

    public Task<IReadOnlyList<SyncEntry>> ReadHeldAsync(string root, IReadOnlyList<string> paths, CancellationToken cancellationToken = default)
    {
        HeldAsked.Add(paths);

        if (EndsQuestion?.Invoke(nameof(ReadHeldAsync)) is { } ended)
        {
            return Task.FromException<IReadOnlyList<SyncEntry>>(ended);
        }

        if (FailsHeld is { } failing)
        {
            return Task.FromException<IReadOnlyList<SyncEntry>>(failing());
        }

        return Spoken(async () =>
        {
            var held = await inner.ReadHeldAsync(Here(root), paths, cancellationToken).ConfigureAwait(false);

            return Running is { } running ? [.. held.Select(entry => entry with { Executable = running.GetValueOrDefault(entry.Path) })] : held;
        });
    }

    public async Task<SyncManifest> ReadManifestAsync(
        string root,
        IReadOnlyList<string> withheld,
        CancellationToken cancellationToken = default)
    {
        var read = await Spoken(() => inner.ReadManifestAsync(Here(root), withheld, cancellationToken)).ConfigureAwait(false);
        var manifest = read with { Root = Said(read.Root) };

        if (Running is { } running)
        {
            manifest = manifest.Running(entry => running.GetValueOrDefault(entry.Path));
        }

        // The first read builds the plan; the second is the verification.
        var verifying = ++_manifests >= 2;

        if (verifying && VerifiedAs is { } reading)
        {
            return reading(manifest);
        }

        if (!verifying && PlannedFrom is { } planned)
        {
            return planned(manifest);
        }

        if (!losesAFileWhenVerifying || !verifying || manifest.Entries.Count == 0)
        {
            return manifest;
        }

        var short_ = manifest.Entries
            .Where(entry => entry.Key != manifest.Paths.First())
            .ToDictionary(entry => entry.Key, entry => entry.Value, StringComparer.Ordinal);

        return new SyncManifest(root, short_) { Links = manifest.Links };
    }

    /// <summary>What happens as each file is about to be written: another command started while this sync writes, say.</summary>
    public Func<Task>? WhileWriting { get; init; }

    public async Task WriteFileAsync(string root, string relativePath, byte[] contents, bool? executable, CancellationToken cancellationToken = default)
    {
        if (WhileWriting is { } whileWriting)
        {
            await whileWriting().ConfigureAwait(false);
        }

        if (!_batching)
        {
            SingleWrites++;
        }

        if (++_writes == FailsWrite)
        {
            throw new HarnessException(HarnessExit.HostUnavailable, $"the link dropped writing '{relativePath}'");
        }

        await Spoken(() => inner.WriteFileAsync(Here(root), relativePath, contents, executable, cancellationToken)).ConfigureAwait(false);
        Written.Add(relativePath);
        Lands(relativePath, executable);
        Answered();
    }

    /// <summary>
    /// How many batched writes were asked for. Over a connection one of these is one session, so it is what
    /// a sync's cost in sessions is counted by.
    /// </summary>
    public int Batches { get; private set; }

    /// <summary>How many files were written one at a time, outside any batch: what batching exists to avoid.</summary>
    public int SingleWrites { get; private set; }

    public async Task WriteFilesAsync(string root, IReadOnlyList<SyncFileContent> files, CancellationToken cancellationToken = default)
    {
        Batches++;
        _batching = true;

        // Through the same write as a file of its own, so a batch counts each file it carries and
        // FailsWrite still names the file to fail rather than the batch.
        try
        {
            foreach (var file in files)
            {
                await WriteFileAsync(root, file.Path, file.Contents, file.Executable, cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            _batching = false;
        }
    }

    public async Task DeleteFilesAsync(string root, IReadOnlyList<string> relativePaths, Action<FileDeletion> answered, CancellationToken cancellationToken = default)
    {
        DeletionRequests.Add(relativePaths.Count);

        // A file at a time below, so what a test ends, refuses or loses is a file's of the request rather than the request.
        foreach (var relativePath in relativePaths)
        {
            answered(await DeletedAsync(root, relativePath, cancellationToken).ConfigureAwait(false));
        }

        if (EndsDeletionRequest is { } ends)
        {
            throw ends;
        }
    }

    /// <summary>What becomes of one file asked deleted, as the host answers it.</summary>
    private async Task<FileDeletion> DeletedAsync(string root, string relativePath, CancellationToken cancellationToken)
    {
        DeleteAsked.Add((relativePath, cancellationToken.CanBeCanceled));
        WhileDeleting?.Invoke();

        if (AnswersNoDeletion)
        {
            if (LosesAnswerOfDeletion)
            {
                await Spoken(() => inner.DeleteFileAsync(Here(root), relativePath, cancellationToken)).ConfigureAwait(false);
            }

            var unanswered = HostOutages.Unreported(
                $"'{relativePath}' could not be removed: the host did not answer.",
                HostAgentProtocol.NewNonce(),
                new HostCallEnd.Lost("the connection ended", Unreached: UnreachedByDeletion));

            // Marked by the one that asked, as the transport to a host marks it.
            if (UnreachedByDeletion)
            {
                HostOutages.MarkNeverServed(unanswered);
            }

            throw unanswered;
        }

        if (RefusesDeletion.Contains(DeleteAsked.Count))
        {
            return new FileDeletion(relativePath, SyncRefusals.Unremoved($"'{relativePath}' could not be removed", new IOException("it is in use there")));
        }

        await Spoken(() => inner.DeleteFileAsync(Here(root), relativePath, cancellationToken)).ConfigureAwait(false);

        if (EndsDeletion?.Invoke(DeleteAsked.Count) is { } ends)
        {
            throw ends;
        }

        Deleted.Add(relativePath);

        return new FileDeletion(relativePath, Refused: null);
    }

    /// <summary>
    /// What the verification's reading - each read after the first - comes back as, where given: a copy that did not land as
    /// the plan made it, as the verification sees it.
    /// </summary>
    public Func<SyncManifest, SyncManifest>? VerifiedAs { get; init; }

    /// <summary>
    /// What the first reading - the one the plan is made from - comes back as, where given: a copy holding what no file
    /// system here can, as a copy on another system may, staged as that reading.
    /// </summary>
    public Func<SyncManifest, SyncManifest>? PlannedFrom { get; init; }

    /// <summary>Every directory renamed to the tree's spelling, in order.</summary>
    public List<RespeltDirectory> Respelt { get; } = [];

    public async Task RespellAsync(string root, IReadOnlyList<RespeltDirectory> directories, Action<RespeltDirectory>? said, CancellationToken cancellationToken = default)
    {
        await Spoken(() => inner.RespellAsync(
            Here(root),
            directories,
            said is null && AfterSaid is null
                ? null
                : (RespeltDirectory way) =>
                {
                    said?.Invoke(way);
                    AfterSaid?.Invoke(way);
                },
            cancellationToken)).ConfigureAwait(false);
        Respelt.AddRange(directories);
    }

    /// <summary>Done after each way renamed is handed to what says it: what a stop that comes then does.</summary>
    public Action<RespeltDirectory>? AfterSaid { get; init; }

    public Task<IReadOnlyList<EmptiedDirectory>> RemoveEmptyDirectoriesAsync(
        string root,
        IReadOnlyList<PrunedDirectory> directories,
        Action<EmptiedDirectory>? answered,
        CancellationToken cancellationToken = default)
    {
        BeforeRemovingEmptied?.Invoke();

        return Spoken(() => inner.RemoveEmptyDirectoriesAsync(
            Here(root),
            directories,
            answered is null && AfterAnswered is null
                ? null
                : (EmptiedDirectory directory) =>
                {
                    answered?.Invoke(directory);
                    AfterAnswered?.Invoke(directory);
                },
            cancellationToken));
    }

    /// <summary>Done after each directory answered for is handed to what says it: what a stop that comes then does.</summary>
    public Action<EmptiedDirectory>? AfterAnswered { get; init; }

    /// <summary>
    /// Done each time directories are asked to be removed, before they are: what a leg's work, or anything else on the
    /// host, does to the copy between its reading and the removal.
    /// </summary>
    public Action? BeforeRemovingEmptied { get; init; }

    /// <summary>Every piece of a file sent to be kept aside until the whole of it arrives: the file, where the piece starts, and how many bytes it is.</summary>
    public List<(string Path, long Offset, int Bytes)> PiecesSent { get; } = [];

    /// <summary>Every file put in place from its pieces, in order.</summary>
    public List<string> Placed { get; } = [];

    /// <summary>Every file whose pieces were removed, its carrying having stopped, in order.</summary>
    public List<string> Dropped { get; } = [];

    /// <summary>
    /// Told each piece once it is sent, with its file and where it starts: what a tree that moves while a file of it crosses
    /// a piece at a time looks like from here.
    /// </summary>
    public Action<string, long>? AfterPiece { get; set; }

    /// <summary>Told each piece a pull asks for before it is read, with its file and where it starts, which may lose the host there.</summary>
    public Action<string, long>? PullingAt { get; init; }

    /// <summary>Each file begun a piece at a time, and how many pieces of it were held already, in order.</summary>
    public List<(string Path, int Held)> Begun { get; } = [];

    public async Task<PiecesHeld> BeginPiecesAsync(string root, string relativePath, FileContent whole, int pieceBytes, CancellationToken cancellationToken = default)
    {
        var held = await Spoken(() => inner.BeginPiecesAsync(Here(root), relativePath, whole, pieceBytes, cancellationToken)).ConfigureAwait(false);

        Begun.Add((relativePath, held.Hashes.Count));
        return held;
    }

    public Task<PiecesHeld> HashPiecesAsync(string root, string relativePath, int pieceBytes, int count, IReadOnlyList<IsolatedPath>? hidden, CancellationToken cancellationToken = default)
        => Spoken(() => inner.HashPiecesAsync(Here(root), relativePath, pieceBytes, count, hidden is null ? null : Here(hidden), cancellationToken));

    /// <summary>How many times the host was asked which pieces of a pack it holds.</summary>
    public int HistoryBegun { get; private set; }

    public Task<PiecesHeld> BeginHistoryAsync(string root, string? submodule, string pack, long bytes, int pieceBytes, CancellationToken cancellationToken = default)
    {
        HistoryBegun++;
        return Spoken(() => inner.BeginHistoryAsync(Here(root), submodule, pack, bytes, pieceBytes, cancellationToken));
    }

    /// <summary>One file an answer, so each of a pull is read, recorded and failed here as it is asked for alone.</summary>
    public async Task<IReadOnlyList<SyncFilePiece>> PullFilesAsync(string root, IReadOnlyList<string> relativePaths, int pieceBytes, IReadOnlyList<IsolatedPath> hidden, CancellationToken cancellationToken = default)
        => [await PullFileAsync(root, relativePaths[0], 0, pieceBytes, hidden, cancellationToken).ConfigureAwait(false)];

    public async Task WritePieceAsync(string root, string relativePath, string content, long offset, ReadOnlyMemory<byte> piece, CancellationToken cancellationToken = default)
    {
        PiecesSent.Add((relativePath, offset, piece.Length));
        await Spoken(() => inner.WritePieceAsync(Here(root), relativePath, content, offset, piece, cancellationToken)).ConfigureAwait(false);
        AfterPiece?.Invoke(relativePath, offset);
    }

    /// <summary>
    /// A file put in place from its pieces is written as a whole file is: counted among the writes, and failed where
    /// <see cref="FailsWrite"/> names it.
    /// </summary>
    public async Task<PiecesPlaced> PlacePiecesAsync(string root, string relativePath, FileContent whole, bool? executable, CancellationToken cancellationToken = default)
    {
        if (++_writes == FailsWrite)
        {
            throw new HarnessException(HarnessExit.HostUnavailable, $"the link dropped putting '{relativePath}' in place");
        }

        var placed = await Spoken(() => inner.PlacePiecesAsync(Here(root), relativePath, whole, executable, cancellationToken)).ConfigureAwait(false);
        Placed.Add(relativePath);
        Written.Add(relativePath);
        Lands(relativePath, executable);
        Answered();

        return placed;
    }

    /// <summary>
    /// A stop that comes while the pieces' removal waits for the host: stopped as the removal is asked, which then ends as a
    /// stop ends it where it was asked under that stop, and goes on where it was not.
    /// </summary>
    public CancellationTokenSource? StopsDropping { get; init; }

    /// <summary>What the host's removal of a stopped carrying's pieces ends with, where it fails: unanswered, or refused.</summary>
    public HarnessException? FailsDropping { get; init; }

    public Task DropPiecesAsync(string root, string relativePath, CancellationToken cancellationToken = default)
    {
        Dropped.Add(relativePath);

        if (FailsDropping is { } failing)
        {
            throw failing;
        }

        if (StopsDropping is { } stopping)
        {
            stopping.Cancel();
            cancellationToken.ThrowIfCancellationRequested();
        }

        return Spoken(() => inner.DropPiecesAsync(Here(root), relativePath, cancellationToken));
    }

    /// <summary>
    /// Which read to fail, counting from one, or zero to fail none: what a link that dropped part way through a pull
    /// looks like from here. Each piece read is a read of its own.
    /// </summary>
    public int FailsRead { get; init; }

    private int _reads;

    public Task<SyncFilePiece> ReadFileAsync(string root, string relativePath, long offset, int count, CancellationToken cancellationToken = default)
        => ++_reads == FailsRead
            ? throw new HarnessException(HarnessExit.HostUnavailable, $"the link dropped reading '{relativePath}'")
            : Spoken(async () => Runs(relativePath, await inner.ReadFileAsync(Here(root), relativePath, offset, count, cancellationToken).ConfigureAwait(false)));

    /// <summary>A piece read as <see cref="Running"/> says of its file, where that is given.</summary>
    private SyncFilePiece Runs(string relativePath, SyncFilePiece piece)
        => Running is { } running && piece.Content is not null
            ? SyncFilePiece.Starting(piece.Whole, piece.Bytes, running.GetValueOrDefault(relativePath))
            : piece;

    /// <summary>The places the host's own isolation hides, which it answers before those it was handed.</summary>
    public IReadOnlyList<IsolatedPath> HostHidden { get; init; } = [];

    /// <summary>The places of this machine each pull handed the host, in order: one for each pull of it.</summary>
    public List<IReadOnlyList<IsolatedPath>> AskedHidden { get; } = [];

    /// <summary>
    /// Whether the host keeps each place handed as it is spelt, as a host of another system - a WSL distribution's Linux -
    /// does, rather than read through the transport here, which on Windows names no Linux path whole.
    /// </summary>
    public bool KeepsHandedAsSpelt { get; init; }

    /// <summary>Whether what <see cref="Running"/> says means nothing, as the host answers a pull: a mount that shows every file as one that can be run.</summary>
    public bool RunningMeansNothing { get; init; }

    public async Task<SyncHiddenAnswer> HiddenAsync(string root, IReadOnlyList<IsolatedPath> reachable, CancellationToken cancellationToken = default)
    {
        AskedHidden.Add(reachable);

        var answered = KeepsHandedAsSpelt
            ? new SyncHiddenAnswer(reachable, KeepsExecutable: false)
            : await Spoken(() => inner.HiddenAsync(Here(root), Here(reachable), cancellationToken));

        return new SyncHiddenAnswer(
            [.. HostHidden, .. KeepsHandedAsSpelt ? reachable : answered.Places.Select(place => place with { Path = Said(place.Path) })],
            Running is null ? answered.KeepsExecutable : !RunningMeansNothing);
    }

    /// <summary>What the host's mount table holds, as a test sets it; the inner transport's answer where none is set.</summary>
    public string? MountTable { get; init; }

    /// <summary>How many times the host was asked what is mounted.</summary>
    public int AskedMounts { get; private set; }

    public async Task<SyncMountsAnswer> MountsAsync(string root, CancellationToken cancellationToken = default)
    {
        AskedMounts++;
        return MountTable is { } table ? new SyncMountsAnswer(table, null) : await Spoken(() => inner.MountsAsync(Here(root), cancellationToken));
    }

    /// <summary>The hidden places each pull's read was given, in order: one for each piece read.</summary>
    public List<IReadOnlyList<IsolatedPath>> PulledHidden { get; } = [];

    public Task<SyncFilePiece> PullFileAsync(string root, string relativePath, long offset, int count, IReadOnlyList<IsolatedPath> hidden, CancellationToken cancellationToken = default)
    {
        PulledHidden.Add(hidden);
        BeforePulling?.Invoke();
        PullingAt?.Invoke(relativePath, offset);
        RefuseUnread("pull", relativePath);
        return ++_reads == FailsRead
            ? throw new HarnessException(HarnessExit.HostUnavailable, $"the link dropped reading '{relativePath}'")
            : Spoken(async () => Runs(relativePath, await inner.PullFileAsync(Here(root), relativePath, offset, count, Here(hidden), cancellationToken).ConfigureAwait(false)));
    }

    /// <summary>
    /// The file or the directory, as a pull names it - a directory with a '/' at its end, which its listing is asked without -
    /// the host's agent meets a failure of its disk reading or listing: its request ends so there, in the agent's code for a
    /// file it met (16), marked as the transport over a connection marks it.
    /// </summary>
    public string? Unread { get; init; }

    /// <summary>Ends <paramref name="operation"/> of <paramref name="path"/> as a host's agent that could not read it does (<see cref="Unread"/>).</summary>
    private void RefuseUnread(string operation, string path)
    {
        if (path == Unread?.TrimEnd('/'))
        {
            throw new HarnessException(HarnessExit.FileFailed, $"{Host}: '{operation}' exited {HarnessExit.FileFailed}: '{Unread}' could not be read: it is held.") { Unmeasured = true };
        }
    }

    /// <summary>Every directory the copy was asked to list, as it was asked.</summary>
    public List<string> Listed { get; } = [];

    /// <summary>
    /// What a listing comes back as, where given: a copy holding names no file system here can - a Linux host's 'a\b.bin', a
    /// '\' a character of its name there - staged as that listing.
    /// </summary>
    public Func<SyncDirectoryListing, SyncDirectoryListing>? ListedAs { get; init; }

    /// <summary>What is done as a file of the copy is about to be read for a pull, or nothing.</summary>
    public Action? BeforePulling { get; init; }

    public async Task<SyncDirectoryListing> ListFilesAsync(string root, string relativeDirectory, IReadOnlyList<IsolatedPath>? hidden, CancellationToken cancellationToken = default)
    {
        Listed.Add(relativeDirectory);
        RefuseUnread("list", relativeDirectory);
        var listing = await Spoken(() => inner.ListFilesAsync(Here(root), relativeDirectory, hidden is null ? null : Here(hidden), cancellationToken)).ConfigureAwait(false);

        return ListedAs is { } listedAs ? listedAs(listing) : listing;
    }

    public Task<CopyRemoved> RemoveCopyAsync(string root, CancellationToken cancellationToken = default)
        => Spoken(() => inner.RemoveCopyAsync(Here(root), cancellationToken));

    public async Task<IReadOnlyList<HostCopyFound>> ListCopiesAsync(string repositoryPath, CancellationToken cancellationToken = default)
        => [.. (await Spoken(() => inner.ListCopiesAsync(Here(repositoryPath), cancellationToken))).Select(copy => copy with { Path = Said(copy.Path), Read = copy.Read is { } read ? Said(read) : null })];

    /// <inheritdoc/>
    public async Task<CopyMarkerRead> ReadMarkerAsync(string root, bool weigh = false, CancellationToken cancellationToken = default)
        => Said(await Spoken(() => inner.ReadMarkerAsync(Here(root), weigh, cancellationToken)));

    /// <summary>What was read of a copy, where what is aside of it is as the host spells it.</summary>
    private CopyMarkerRead Said(CopyMarkerRead read)
        => read.Aside is { } aside ? read with { Aside = new CopyAside(Said(aside.Path), aside.Read) } : read;

    public async Task<WorkersRemoval> RemoveWorkersAsync(string root, bool measureOnly = false, CancellationToken cancellationToken = default)
    {
        var removal = Said(await Spoken(() => inner.RemoveWorkersAsync(Here(root), measureOnly, cancellationToken)));

        if (!measureOnly)
        {
            OnceWorkersWent?.Invoke();
        }

        return removal;
    }
}
