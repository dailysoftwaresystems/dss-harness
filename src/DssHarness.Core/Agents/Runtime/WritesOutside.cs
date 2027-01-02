using DssHarness.Core.Agents.Policy;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Output;
using DssHarness.Core.Results;

namespace DssHarness.Core.Agents.Runtime;

/// <summary>
/// What the programs of a step that writes named paths of its own worktree change there outside those paths, where no
/// isolation holds them to the paths (<see cref="AgentPrograms.WritesNamed"/>): looked at before each program and after it, and
/// put back. The agent may not write there, so what stayed changed would stop the step's fold for good.
/// </summary>
/// <remarks>
/// The look before is written into the step's directory before the program starts, with the bytes of each file that already
/// differed from the commit - what a catch-up brought - so what a program changed is put back though the engine was killed
/// between: as the step starts again (<see cref="AgainAsync"/>). A file another program holds is tried again a moment later,
/// before the step's next program and once more as the step ends. A submodule the step's work changes is looked at and put back
/// file by file as the worktree is (<see cref="TreeGit"/>). git's own compare tells what changed, so a file git ignores is not
/// seen, and nothing outside the worktree is looked at.
/// </remarks>
public sealed class WritesOutside
{
    private const string RecordName = "look.json";

    /// <summary>How long each further try waits for what another program holds.</summary>
    private static readonly IReadOnlyList<TimeSpan> Waits = [TimeSpan.FromMilliseconds(300), TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(3)];

    private readonly IFileSystem _fileSystem;
    private readonly TreeGit _git;
    private readonly TimeProvider _clock;
    private readonly string _tree;
    private readonly string _directory;
    private readonly Func<string, bool> _writes;
    private readonly AgentStepStart _start;
    private readonly string _replaced;

    /// <summary>The look at a step's worktree.</summary>
    /// <param name="fileSystem">Keeps the look, and puts back what it kept.</param>
    /// <param name="git">Says what differs from the commit, and puts back what the commit holds.</param>
    /// <param name="clock">Waits for a file another program holds.</param>
    /// <param name="stepDirectory">The step's own directory.</param>
    /// <param name="start">What the worktree held as the step began, which tells the step's own making apart.</param>
    /// <param name="policy">Says which paths the step writes.</param>
    public WritesOutside(IFileSystem fileSystem, IGitClient git, TimeProvider clock, string stepDirectory, AgentStepStart start, AgentPolicy policy)
    {
        ArgumentNullException.ThrowIfNull(start);
        ArgumentNullException.ThrowIfNull(policy);

        _fileSystem = fileSystem ?? throw new ArgumentNullException(nameof(fileSystem));
        _git = new TreeGit(git ?? throw new ArgumentNullException(nameof(git)), start.Mended);
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _tree = start.Worktree;
        _directory = Path.Combine(stepDirectory, OrchestratorLayout.StepOutsideDirectoryName);
        _replaced = Path.Combine(stepDirectory, OrchestratorLayout.StepReplacedDirectoryName);
        _writes = policy.StepWrites;
        _start = start;
    }

    private string Record => Path.Combine(_directory, RecordName);

    /// <summary>
    /// Looks at the worktree before a program starts, and keeps the look; first tries again what an earlier program's end left
    /// changed. A look whose program's end was never settled - git could not say what differs as that ended, or as the step
    /// started again - is put back by as the step's start is (<see cref="AgainAsync"/>), what stands at each file kept first, and
    /// what is answered says so, for a person; null where nothing is to be said.
    /// </summary>
    /// <param name="cancellationToken">Stops the look.</param>
    /// <exception cref="HarnessException">git could not say what differs, or the look could not be kept.</exception>
    public async Task<string?> LookAsync(CancellationToken cancellationToken)
    {
        // What stays changed of an earlier program is still owed as it was before that one, never as this one finds it.
        var earlier = _fileSystem.IsFileOrUnlooked(Record) ? Kept() : null;
        var unsettled = earlier is null ? null : UnsettledOf(earlier);
        var outcome = earlier is null ? new Outcome([], [], [], []) : await BackAsync(earlier, cancellationToken, unsettled).ConfigureAwait(false);
        var owed = outcome.Owed;
        var (files, head) = await OutsideAsync(cancellationToken).ConfigureAwait(false);
        var still = owed.Select(one => one.Name).ToHashSet(StringComparer.Ordinal);

        _fileSystem.CreateDirectory(_directory);
        var entries = files.Where(file => !still.Contains(file.Key)).Select(file => WithBytes(file.Value)).Concat(owed).ToList();
        JsonStateFile.Write(_fileSystem, Record, new Look(head, Ran: true, entries), cancellationToken);

        return unsettled is null ? null : SaidLate(outcome, unsettled);
    }

    /// <summary>
    /// Puts back what the program that ran since the look changed, and says it to the agent; null where it changed nothing
    /// outside the step's paths. Takes no token: a program that was stopped is put right as one that ended is.
    /// </summary>
    public async Task<string?> PutBackAsync()
    {
        try
        {
            return Said(await SettledAsync(CancellationToken.None).ConfigureAwait(false));
        }
        catch (HarnessException untold) when (KnownCauses.Answerable(untold))
        {
            return $"what it changed outside the paths your step writes could not be told now, and is looked at again before your next program and as your step ends: {untold.Message.TrimEnd('.')}";
        }
    }

    /// <summary>
    /// Puts back what a look still kept says as the step ends, when the look goes whatever is left. What is left changed is
    /// said, and what was put back that no program's end settled, with where what stood there is kept; null where nothing is.
    /// </summary>
    public async Task<string?> EndAsync()
    {
        // The bytes are kept between the programs of one attempt, beside no record where all is as it was.
        string? said = null;

        if (_fileSystem.IsFileOrUnlooked(Record))
        {
            // One no program's end settled may hold what a person changed since: kept first, as a start again keeps it.
            var unsettled = UnsettledOf(Kept());
            var outcome = await SettledAsync(CancellationToken.None, unsettled).ConfigureAwait(false);
            said = unsettled is not null ? SaidLate(outcome, unsettled) : outcome.Left.Count == 0 ? null : string.Join("; ", LeftSaid(outcome.Left));
        }

        if (_fileSystem.StandsAtNameOrUnlooked(_directory))
        {
            _fileSystem.DeleteDirectory(_directory);
        }

        return said;
    }

    /// <summary>
    /// Puts back, as the step starts again, what a look still kept says: of a program a kill of the engine cut off from its
    /// putting back, or of a file that was held. What came to differ since by a person's hand is told from the program's change
    /// by nothing, so what stands at each file is first kept in the step's directory, and what is answered names each and where.
    /// A file that holds what the agent shares with the main tree is left: a verb of this tool's brought it. Null where nothing
    /// is to be said.
    /// </summary>
    /// <param name="shared">What the agent shares with the main tree; null where nothing.</param>
    public async Task<string?> AgainAsync(SeedRecord? shared)
    {
        var outcome = new Outcome([], [], [], []);

        if (_fileSystem.IsFileOrUnlooked(Record))
        {
            // Beside the look first: where git cannot say now what differs, the step's next program or its end puts back by it, keeps what stands there, and leaves what is shared too.
            JsonStateFile.Write(_fileSystem, Record, Kept() with { Again = true, Shared = shared }, CancellationToken.None);

            outcome = await SettledAsync(CancellationToken.None, new Replaced(shared)).ConfigureAwait(false);
        }

        return SaidSince(outcome, "a program the engine's end cut off", []);
    }

    /// <summary>What a putting back by <paramref name="look"/> keeps first: what stands at each file, where no end of its program settled it; null where all that differs is the program's.</summary>
    private static Replaced? UnsettledOf(Look look) => look.Ran || look.Again ? new Replaced(look.Shared) : null;

    /// <summary>What a putting back says that no program's end and no start of the step had done (<see cref="SaidSince"/>).</summary>
    /// <param name="outcome">What it did.</param>
    /// <param name="replaced">What it kept first: of a file it then could not put back, which stands as it was, the copy is no news.</param>
    private string? SaidLate(Outcome outcome, Replaced replaced)
        => SaidSince(outcome, "an earlier program, which could not be done as that ended", replaced.Directory is { } own ? [.. _saidKept, own] : _saidKept);

    /// <summary>
    /// What a putting back as before <paramref name="program"/> says, which kept first what stood at each file: what it put back, or, where it found all of it put back by an earlier one that failed
    /// before it said so, where what stood there is kept all the same; and what it left. Null where nothing is to be said.
    /// </summary>
    /// <param name="outcome">What it did.</param>
    /// <param name="program">The program.</param>
    /// <param name="saidBefore">The directories not named again where it put nothing back.</param>
    private string? SaidSince(Outcome outcome, string program, HashSet<string> saidBefore)
    {
        var named = KeptAside().Where(directory => outcome.Back.Count > 0 || !saidBefore.Contains(directory)).ToList();
        var kept = string.Join(", ", named.Select(directory => $"'{directory}'"));
        _saidKept.UnionWith(named);
        List<string> said =
        [
            .. outcome.Back.Count == 0 ? Array.Empty<string>() : [SaidBack(outcome.Back, program, kept)],
            .. outcome.Back.Count > 0 || kept.Length == 0 ? Array.Empty<string>()
                : [$"what stood where a start of it put files back outside the paths it writes is kept in {kept}"],
            .. LeftSaid(outcome.Left),
        ];

        return said.Count == 0 ? null : string.Join("; ", said);
    }

    private static string SaidBack(IReadOnlyList<string> back, string program, string kept)
        => $"{Named(back)}, outside the paths it writes, {(back.Count == 1 ? "is" : "are")} put back as before {program}, whoever changed {(back.Count == 1 ? "it" : "them")} since"
            + (kept.Length == 0 ? string.Empty : $": what stood there is kept in {kept}");

    /// <summary>Each directory that keeps what stood where something was put back, every one that stands: an earlier start a kill cut off may have said nothing of its own.</summary>
    private IReadOnlyList<string> KeptAside()
        => _fileSystem.IsDirectoryOrUnlooked(_replaced)
            ? [.. _fileSystem.EnumerateDirectories(_replaced).OrderBy(directory => directory.Length).ThenBy(directory => directory, StringComparer.Ordinal)]
            : [];

    /// <summary>The directories of what is kept that were named here: a start names each again, as an earlier one may have been cut off before anyone read it, and a later look or the end none twice.</summary>
    private readonly HashSet<string> _saidKept = new(StringComparer.Ordinal);

    /// <summary>What the look kept says, put back, and the look narrowed to what is still owed, or let go.</summary>
    private async Task<Outcome> SettledAsync(CancellationToken cancellationToken, Replaced? replaced = null)
    {
        var look = Kept();
        var outcome = await BackAsync(look, cancellationToken, replaced).ConfigureAwait(false);

        if (outcome.Owed.Count > 0)
        {
            JsonStateFile.Write(_fileSystem, Record, look with { Ran = false, Again = false, Files = outcome.Owed, Shared = null }, cancellationToken);
        }
        else
        {
            _fileSystem.DeleteFile(Record);
        }

        return outcome;
    }

    /// <summary>
    /// Puts back what differs from <paramref name="look"/>, trying again what could not be. A look whose program's end was
    /// settled names only what is owed, and nothing else is looked at.
    /// </summary>
    /// <param name="look">The look.</param>
    /// <param name="cancellationToken">Stops it.</param>
    /// <param name="replaced">Keeps what stands at each file before it is put back; null where all that differs is a program's.</param>
    private async Task<Outcome> BackAsync(Look look, CancellationToken cancellationToken, Replaced? replaced = null)
    {
        var known = look.Files.ToDictionary(file => file.Name, StringComparer.Ordinal);
        var changed = new Dictionary<string, OutsideFile>(StringComparer.Ordinal);
        var made = new List<GitName>();
        var never = new Dictionary<string, string>(StringComparer.Ordinal);
        string? why = null;

        for (var attempt = 0; ; attempt++)
        {
            var (now, head) = await OutsideAsync(cancellationToken).ConfigureAwait(false);

            // The commit moved: what the worktree holds is brought there by a verb of this tool's since, and none of the look's.
            if (look.Head is null || head != look.Head)
            {
                return new Outcome([], [], [], []);
            }

            List<OutsideFile> owed =
            [
                .. look.Files.Where(file => !file.Own && !Stands(file, now.GetValueOrDefault(file.Name))),
                .. look.Ran ? now.Values.Where(file => !known.ContainsKey(file.Name) && !file.Untracked).Select(file => new OutsideFile(file.Name, file.Quoted) { AsCommitted = true }) : [],
            ];
            made = look.Ran ? [.. now.Values.Where(file => file.Untracked && !known.ContainsKey(file.Name)).Select(file => file.Git!)] : [];

            if (replaced is not null)
            {
                await KeptAsideAsync(replaced, owed, never).ConfigureAwait(false);
            }

            foreach (var file in owed)
            {
                changed.TryAdd(file.Name, file);
            }

            owed.RemoveAll(file => never.ContainsKey(file.Name));

            if (owed.Count == 0 || attempt > Waits.Count)
            {
                var stays = owed.Select(file => (file.Quoted, Why: why ?? "another program holds it", Again: true))
                    .Concat(never.Select(file => (changed[file.Key].Quoted, Why: file.Value, Again: false))).ToList();
                var gone = stays.Select(one => one.Item1).ToHashSet(StringComparer.Ordinal);

                return new Outcome(
                    [.. changed.Values.Select(file => file.Quoted).Where(name => !gone.Contains(name))],
                    made.Count == 0 ? [] : await MadeAsync(made, cancellationToken).ConfigureAwait(false),
                    stays,
                    owed);
            }

            if (attempt > 0)
            {
                await Task.Delay(Waits[attempt - 1], _clock, cancellationToken).ConfigureAwait(false);
            }

            why = await RestoredAsync(look.Head, owed, now, changed, never, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Keeps what stands at each of <paramref name="owed"/> now, once each, and takes out of them each that holds what the agent
    /// shares with the main tree. One whose bytes cannot be kept - a link, or a file no reader is let read - is never put back,
    /// and <paramref name="never"/> says why.
    /// </summary>
    private async Task KeptAsideAsync(Replaced replaced, List<OutsideFile> owed, Dictionary<string, string> never)
    {
        foreach (var file in owed.Where(file => !never.ContainsKey(file.Name) && !replaced.Seen.ContainsKey(file.Name)).ToList())
        {
            var place = Path.Combine(_tree, file.Name.Replace('/', Path.DirectorySeparatorChar));

            try
            {
                var kind = UnfollowedFiles.LinkOnTheWay(_fileSystem, _tree, place, itself: true) is null ? _fileSystem.KindOf(place) : PathKind.Link;

                if (kind == PathKind.Link)
                {
                    never[file.Name] = "a link stands there now, or on the way to it, which no copy keeps";
                }
                else if (kind == PathKind.Directory)
                {
                    never[file.Name] = "a folder stands there now, which putting it back would delete with all it holds";
                }
                else if (kind == PathKind.None && FileAbove(place) is { } above)
                {
                    never[file.Name] = $"a file stands now where its folder was, '{above}', which putting it back would delete";
                }
                else if (replaced.Shared is { } seed && (kind == PathKind.None ? seed.Absent?.Contains(file.Name) == true
                    : kind == PathKind.File && seed.Paths.TryGetValue(file.Name, out var digest) && digest == await FileContentHash.OfFileAsync(_fileSystem, place).ConfigureAwait(false)))
                {
                    replaced.Seen[file.Name] = true;
                }
                else
                {
                    if (kind == PathKind.File)
                    {
                        replaced.Directory ??= Free();
                        var aside = Path.Combine(replaced.Directory, file.Name.Replace('/', Path.DirectorySeparatorChar));
                        _fileSystem.CreateDirectory(Path.GetDirectoryName(aside)!);
                        _fileSystem.CopyFile(place, aside, overwrite: true);
                    }

                    replaced.Seen[file.Name] = false;
                }
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                never[file.Name] = $"what stands there could not be kept: {ex.Message.TrimEnd('.')}";
            }
        }

        owed.RemoveAll(file => replaced.Seen.GetValueOrDefault(file.Name));

        // The file that stands where a folder above place was; null where none does.
        string? FileAbove(string place)
        {
            for (var at = Path.GetDirectoryName(place); at is not null && at.Length > _tree.Length; at = Path.GetDirectoryName(at))
            {
                Work.Step();

                if (_fileSystem.KindOf(at) is var stands and not PathKind.None)
                {
                    return stands == PathKind.Directory ? null : at;
                }
            }

            return null;
        }

        // One directory for each start that put something back: what an earlier one kept is never written over.
        string Free()
        {
            for (var at = 1; ; at++)
            {
                var directory = Path.Combine(_replaced, at.ToString(System.Globalization.CultureInfo.InvariantCulture));

                if (_fileSystem.KindOf(directory) == PathKind.None)
                {
                    return directory;
                }
            }
        }
    }

    /// <summary>
    /// Puts each of <paramref name="owed"/> back once, saying in <paramref name="never"/> why one never can be; answers why the
    /// last that could not be now was not. A file the program made and staged is the program's making: it is taken out of the
    /// index and out of <paramref name="changed"/>, and stays.
    /// </summary>
    private async Task<string?> RestoredAsync(
        string commit, IReadOnlyList<OutsideFile> owed, Dictionary<string, OutsideFile> now, Dictionary<string, OutsideFile> changed, Dictionary<string, string> never, CancellationToken cancellationToken)
    {
        string? why = null;

        foreach (var file in owed.Where(file => file.Name.Contains('\uFFFD', StringComparison.Ordinal)))
        {
            never[file.Name] = "its name is not UTF-8";
        }

        var committed = owed.Where(file => file.AsCommitted && !never.ContainsKey(file.Name)).Select(file => file.Name).ToList();
        var held = committed.Count == 0 ? new Dictionary<string, GitHeld>() : await _git.HeldAtAsync(_tree, commit, committed, cancellationToken).ConfigureAwait(false);

        foreach (var name in committed.Where(name => held[name].Commit is not null))
        {
            never[name] = "it is a submodule, whose own commit the program moved or whose files it changed";
        }

        try
        {
            if (committed.Where(name => held[name] is { Blob: null, Commit: null }).ToList() is { Count: > 0 } staged)
            {
                await _git.ResetAsync(_tree, commit, staged, cancellationToken).ConfigureAwait(false);

                foreach (var name in staged)
                {
                    _ = changed.Remove(name);
                }
            }

            await _git.CheckOutAtAsync(_tree, commit, [.. committed.Where(name => held[name].Blob is not null)], cancellationToken).ConfigureAwait(false);
        }
        catch (HarnessException unheld) when (KnownCauses.Answerable(unheld))
        {
            why = unheld.Message.TrimEnd('.');
        }

        foreach (var file in owed.Where(file => !file.AsCommitted && !never.ContainsKey(file.Name)))
        {
            if (file.Bytes is null && !file.Gone)
            {
                never[file.Name] = "it was changed there before the program ran, and is no file whose bytes could be kept";
                continue;
            }

            try
            {
                Written(file);
            }
            catch (LinkOnTheWayException link)
            {
                never[file.Name] = $"a link stands on the way to it: {link.Message.TrimEnd('.')}";
            }
            catch (Exception unwritten) when (KnownCauses.FileFailure(unwritten))
            {
                why = unwritten.Message.TrimEnd('.');
            }
        }

        return why;
    }

    /// <summary>Writes the bytes the look kept of <paramref name="file"/> back, or takes away one that was gone; through no link on the way.</summary>
    private void Written(OutsideFile file)
    {
        var place = Path.Combine(_tree, file.Name.Replace('/', Path.DirectorySeparatorChar));

        if (file.Gone)
        {
            UnfollowedFiles.Delete(_fileSystem, _tree, place);
            return;
        }

        // Written anew and put in its place, never over it: a program that runs may have the file that stands there mapped, and would end where it is cut. A copy takes the file's mode and its time along, as the one that kept it did; one a
        // program holds is not waited for: it is said, and put back before the next program.
        var kept = Path.Combine(_directory, file.Bytes!);
        using var read = UnfollowedFiles.OpenRead(_fileSystem, _directory, kept);
        UnfollowedFiles.Written(_fileSystem, _tree, place, read.CopyTo, UnfollowedFiles.ModeOf(read), written: _fileSystem.LastWriteTimeUtc(kept), waits: false);
    }

    /// <summary><paramref name="file"/> with its bytes kept in the look's directory, by its object and mode, so a file no program changes is kept once for the step.</summary>
    private OutsideFile WithBytes(OutsideFile file)
    {
        var place = Path.Combine(_tree, file.Name.Replace('/', Path.DirectorySeparatorChar));

        if (file.Id is null || file.Gone || file.Own || _fileSystem.IsLink(place))
        {
            return file;
        }

        var bytes = file.Mode is { } mode ? $"{file.Id}-{mode}" : file.Id;
        var kept = Path.Combine(_directory, bytes);

        if (!_fileSystem.IsFileOrUnlooked(kept))
        {
            // Under another name until it is whole: a copy a kill cut short is never taken for the bytes.
            _fileSystem.CopyFile(place, kept + ".part", overwrite: true);
            _fileSystem.CopyFile(kept + ".part", kept, overwrite: true);
            _fileSystem.DeleteFile(kept + ".part");
        }

        return file with { Bytes = bytes };
    }

    /// <summary>What the worktree holds outside the step's paths that is not as the commit has it, by name, and the commit.</summary>
    private async Task<(Dictionary<string, OutsideFile> Files, string? Head)> OutsideAsync(CancellationToken cancellationToken)
    {
        var (listed, head) = await _git.ListWorkingFilesAtHeadAsync(_tree, cancellationToken).ConfigureAwait(false);
        var outside = listed.Where(file => !_writes(file.Name.Text)).ToList();

        // A directory - another repository's - has no object of its own: that it is there is all that is held of it.
        var hashed = outside.Where(file => !file.Gone && file.Name.IsUtf8 && _fileSystem.KindOf(Path.Combine(_tree, file.Name.Text)) != PathKind.Directory).Select(file => file.Name.Text).ToList();
        var ids = hashed.Zip(await _git.HashWorkingFilesAsync(_tree, hashed, cancellationToken).ConfigureAwait(false)).ToDictionary(pair => pair.First, pair => pair.Second, StringComparer.Ordinal);

        return (
            outside.ToDictionary(
                file => file.Name.Text,
                file => new OutsideFile(file.Name.Text, file.Name.Quoted)
                {
                    Untracked = file.Untracked,
                    Own = file.Untracked && !_start.Holds(file.Name.Text),
                    Gone = file.Gone,
                    Mode = file.Mode,
                    Id = ids.GetValueOrDefault(file.Name.Text),
                    Git = file.Name,
                },
                StringComparer.Ordinal),
            head);
    }

    private static bool Stands(OutsideFile file, OutsideFile? now)
        => file.AsCommitted ? now is null
            : now is null ? false
            : (file.Gone, file.Mode, file.Id) == (now.Gone, now.Mode, now.Id);

    private Look Kept()
        => JsonStateFile.Read<Look>(_fileSystem, Record) ?? throw new HarnessException(HarnessExit.Refused, $"'{Record}', what the step's worktree held before its last program, holds nothing");

    /// <summary>
    /// What was <paramref name="made"/>, as few names as say it: a directory git holds nothing of, by its own name where all git
    /// lists in it was made since; every other file by its own.
    /// </summary>
    private async Task<IReadOnlyList<string>> MadeAsync(IReadOnlyList<GitName> made, CancellationToken cancellationToken)
    {
        var whole = (await _git.GetStatusAsync(_tree, cancellationToken).ConfigureAwait(false))
            .Where(entry => entry.WorkTree == '?' && entry.Path.Text.EndsWith('/'))
            .ToDictionary(entry => entry.Path.Text, entry => entry.Path, StringComparer.Ordinal);
        var since = made.Select(name => name.Text).ToHashSet(StringComparer.Ordinal);

        // Each file git lists there that was not made since - the step's own, or there before - keeps its directory from being named for all of it.
        foreach (var other in (await _git.ListWorkingFilesAsync(_tree, cancellationToken).ConfigureAwait(false)).Where(file => file.Untracked && !since.Contains(file.Name.Text)))
        {
            if (Within(other.Name.Text) is { } directory)
            {
                _ = whole.Remove(directory);
            }
        }

        return [.. made.Select(name => Within(name.Text) is { } directory ? whole[directory].Quoted : name.Quoted).Distinct(StringComparer.Ordinal)];

        string? Within(string path)
        {
            for (var slash = path.IndexOf('/', StringComparison.Ordinal); slash >= 0; slash = path.IndexOf('/', slash + 1))
            {
                Work.Step();

                if (whole.ContainsKey(path[..(slash + 1)]))
                {
                    return path[..(slash + 1)];
                }
            }

            return null;
        }
    }

    private static string? Said(Outcome outcome)
    {
        List<string> said =
        [
            .. outcome.Back.Count == 0 ? Array.Empty<string>()
                : [$"outside the paths your step writes it changed {Named(outcome.Back)}, which {(outcome.Back.Count == 1 ? "is" : "are")} put back as before and no part of your work"],
            .. outcome.Made.Count == 0 ? Array.Empty<string>()
                : [$"outside the paths your step writes it made {Named(outcome.Made)}, which no fold takes: "
                    + $"take back with {AgentTools.DeleteFile} or {AgentTools.DeleteDirectory} what you need no more, all of it before your step ends"],
            .. LeftSaid(outcome.Left),
        ];

        return said.Count == 0 ? null : string.Join("; ", said);
    }

    private static IEnumerable<string> LeftSaid(IReadOnlyList<(string Quoted, string Why, bool Again)> left)
        => left.Select(one => $"outside the paths your step writes '{one.Quoted}' stays as it left it, for {one.Why}: "
            + (one.Again ? "it is put back before your next program or as your step ends, once it can be" : "no fold takes that, so say it in your answer"));

    private static string Named(IEnumerable<string> names) => string.Join(", ", names.Order(StringComparer.Ordinal).Select(name => $"'{name}'"));

    /// <summary>What a start again keeps of what stood where it puts back.</summary>
    private sealed class Replaced(SeedRecord? shared)
    {
        /// <summary>What the agent shares with the main tree.</summary>
        public SeedRecord? Shared => shared;

        /// <summary>Each file looked at, and whether it holds what is shared, so it is left.</summary>
        public Dictionary<string, bool> Seen { get; } = new(StringComparer.Ordinal);

        /// <summary>Where what stood there is kept; null where nothing was.</summary>
        public string? Directory { get; set; }
    }

    /// <summary>What the worktree held outside the step's paths.</summary>
    /// <param name="Head">The commit it stood on.</param>
    /// <param name="Ran">Whether a program ran since, or may have: all that differs is looked for then, and else what the files name alone.</param>
    /// <param name="Files">Each file that was not as the commit has it, or is owed to be as it was.</param>
    private sealed record Look(string? Head, bool Ran, IReadOnlyList<OutsideFile> Files)
    {
        /// <summary>Whether the step started again since, and that start may not have settled the look: what differs may be a person's change then, of a file still owed too.</summary>
        public bool Again { get; init; }

        /// <summary>What the agent shares with the main tree, as a start of the step that may not have settled the look was told it.</summary>
        public SeedRecord? Shared { get; init; }
    }

    /// <summary>One file outside the step's paths.</summary>
    /// <param name="Name">Its path from the worktree's root, as git names it.</param>
    /// <param name="Quoted">The same as a person reads it.</param>
    private sealed record OutsideFile(string Name, string Quoted)
    {
        /// <summary>Whether it stood as the commit has it, and is owed to.</summary>
        public bool AsCommitted { get; init; }

        /// <summary>Whether git does not track it.</summary>
        public bool Untracked { get; init; }

        /// <summary>Whether the step made it itself, so what becomes of it is the step's.</summary>
        public bool Own { get; init; }

        /// <summary>Whether it was gone.</summary>
        public bool Gone { get; init; }

        /// <summary>Its mode, where git says it.</summary>
        public string? Mode { get; init; }

        /// <summary>The object git would store it as; null for a directory, and for one that is gone.</summary>
        public string? Id { get; init; }

        /// <summary>The name of the file in the look's directory that holds its bytes; null where none does.</summary>
        public string? Bytes { get; init; }

        /// <summary>Its name as git gave it; of a file just listed alone.</summary>
        [System.Text.Json.Serialization.JsonIgnore]
        public GitName? Git { get; init; }
    }

    /// <summary>What was put back, what the program made, what stays changed and why, and what of that is still owed.</summary>
    private sealed record Outcome(IReadOnlyList<string> Back, IReadOnlyList<string> Made, IReadOnlyList<(string Quoted, string Why, bool Again)> Left, IReadOnlyList<OutsideFile> Owed);
}
