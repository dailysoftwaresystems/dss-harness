using System.Globalization;
using System.Runtime.CompilerServices;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;

namespace DssHarness.Core.Agents.SideTasks;

/// <summary>
/// A side-task's live owner, <c>.side-tasks/&lt;task&gt;.owner.json</c>: the process whose chat or one shot holds the
/// side-task open, by the one rule of a live owner (<see cref="ProcessOwner"/>) - a live owner refuses another
/// <c>run-side-task</c> of it (13), a dead one is reclaimed and said, and the owner is read strictly. Every claim and
/// release of the repository's side-tasks is taken under one machine-wide lock (<see cref="ClaimsLock"/>), for no section
/// of the repository guards a side-task as the repository's one section guards a run: inside it a new side-task's name is
/// found free, claimed and given its record in one step, and a side-task opened again is claimed with its record read.
/// </summary>
/// <param name="fileSystem">Makes the side-task's directory.</param>
/// <param name="store">Reads and writes the owner file, strictly.</param>
/// <param name="identity">This process, and how another's liveness is told.</param>
/// <param name="clock">When the side-task was taken.</param>
public sealed class SideTaskOwner(IFileSystem fileSystem, OrchestrationStore store, IProcessIdentity identity, TimeProvider? clock = null)
{
    /// <summary>What a side-task's owner file is, as a refusal names it.</summary>
    public const string OwnerKind = "a side-task's owner";

    /// <summary>
    /// The name, in <c>.side-tasks/</c>, of the path every claim and release of a repository's side-tasks is taken under:
    /// it names the machine-wide lock, and nothing is written there.
    /// </summary>
    public const string ClaimsLockName = ".claims.lock";

    private readonly IFileSystem _fileSystem = fileSystem ?? throw new ArgumentNullException(nameof(fileSystem));
    private readonly SideTaskStore _records = new(fileSystem, clock);
    private readonly ProcessOwner _owner = new(store, identity, clock);

    /// <summary>The path naming the lock every claim and release of the side-tasks under <paramref name="root"/> is taken under.</summary>
    /// <param name="root">The repository's <c>.side-tasks/</c> directory.</param>
    public static string ClaimsLock(string root)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        return Path.Combine(root, ClaimsLockName);
    }

    /// <summary>
    /// Claims a side-task to open it again: its record read inside the claim, refused (13) where it holds none or a live
    /// owner holds it - a chat open in another process - and a dead owner reclaimed and said. Nothing is swept here: a
    /// side-task opened again is set up from the record read here, and swept once that set-up has passed
    /// (<c>SideTaskService.AgainAsync</c>).
    /// </summary>
    /// <param name="layout">The side-task's layout.</param>
    /// <returns>The side-task's record, and what is said of a dead owner's record reclaimed; null where none was recorded.</returns>
    /// <exception cref="HarnessException">
    /// The side-task holds no record, or a live owner holds it (<see cref="HarnessExit.Refused"/>),
    /// its owner or record does not read as one, or its owner could not be written (<see cref="ProcessOwner.NotWritten"/>).
    /// </exception>
    public (SideTaskRecord Record, string? Reclaimed) ClaimAgain(SideTaskLayout layout)
    {
        ArgumentNullException.ThrowIfNull(layout);

        _fileSystem.CreateDirectory(layout.Root);

        return MachineWideFile.Update(_fileSystem, ClaimsLock(layout.Root), MachineWideFile.Window, () =>
        {
            var record = _records.Read(layout)
                ?? throw new HarnessException(HarnessExit.Refused, $"side-task '{layout.Name}' names no side-task of this repository: list-side-tasks lists them. Nothing was changed.");

            return (record, Claim(layout));
        });
    }

    /// <summary>
    /// Claims a new side-task and writes its first record inside the claim, so no side-task is ever left without one: the
    /// name the person gave, refused (13) where a side-task holds it; or the name derived from when it began, given the
    /// smallest free suffix (<c>-2</c>, <c>-3</c>, ...) where others began in the same second, however many did. A name
    /// the file system refuses as one - its length among why - (<see cref="KnownCauses.NameRefused"/>)
    /// is refused (13) saying so and that another name mends it, nothing written, and no path is held to a length of this
    /// tool's: it reaches its records past Windows' 260 characters as any other, and so does Claude Code what it is launched with; an owner that cannot be written for any
    /// other failure refuses the claim as every claim's does, in the failure's code (<see cref="ProcessOwner.NotWritten"/>).
    /// Where its directory or its first record cannot be made once the owner is written - a full disk, a file standing where
    /// its directory would be - the claim gives the owner back and raises what it met as it came: no side-task is ever left
    /// claimed by this process with no record. Whatever of these it raises once its name is chosen - a refusal, a failure
    /// no place made, a place - is raised with what the claim came to (<see cref="CameTo"/>): the layout it chose, a derived
    /// name's suffix and all, and whether it made the side-task's directory.
    /// </summary>
    /// <param name="root">The repository's <c>.side-tasks/</c> directory.</param>
    /// <param name="name">The name asked for.</param>
    /// <param name="derived">Whether the name was derived rather than given, so a suffix may free it.</param>
    /// <param name="record">The side-task's first record, from the name it takes.</param>
    /// <param name="taking">
    /// What is decided at the claim itself, given the layout chosen, once every refusal of the claim has passed and before its
    /// owner is written - a refusal it throws the claim's, nothing written; null where nothing is.
    /// </param>
    /// <returns>The side-task's layout and first record, and what is said of a dead owner's record reclaimed; null where none was recorded.</returns>
    /// <exception cref="HarnessException">
    /// The name is taken, or the file system refuses it
    /// (<see cref="HarnessExit.Refused"/>); or its owner could not be written (<see cref="ProcessOwner.NotWritten"/>).
    /// A failure of a file's, or a place the walk could not see past, met reading the name's record or making its directory
    /// or its first record, is raised as it came.
    /// </exception>
    public (SideTaskLayout Layout, SideTaskRecord Record, string? Reclaimed) ClaimNew(string root, string name, bool derived, Func<string, SideTaskRecord> record, Action<SideTaskLayout>? taking = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(record);

        _fileSystem.CreateDirectory(root);

        return MachineWideFile.Update(_fileSystem, ClaimsLock(root), MachineWideFile.Window, () =>
        {
            var layout = derived ? Free(root, name) : new SideTaskLayout(root, name);
            var made = false;

            try
            {
                return Claimed(layout, record, () => made = true, taking);
            }
            catch (Exception raised) when (KnownCauses.UnplacedOrPlace(raised))
            {
                // What the claim came to goes with what it raised, as it came: the layout it chose and whether it made the
                // side-task's directory, for its caller to name the records there are.
                Came.AddOrUpdate(raised, new ClaimCameTo(layout, made));
                throw;
            }
        });
    }

    /// <summary>
    /// What a new side-task's claim came to where it raised <paramref name="raised"/> once its name was chosen
    /// (<see cref="ClaimNew"/>): the layout it chose, and whether it made the side-task's directory; null where the claim
    /// raised it before it chose one - its root unmade, the root's listing unread, the claims' lock not taken - or did not
    /// raise it.
    /// </summary>
    /// <param name="raised">What was raised.</param>
    public static ClaimCameTo? CameTo(Exception raised)
    {
        ArgumentNullException.ThrowIfNull(raised);
        return Came.TryGetValue(raised, out var came) ? came : null;
    }

    /// <summary>What a new side-task's claim came to, kept with what it raised (<see cref="CameTo"/>).</summary>
    private static readonly ConditionalWeakTable<Exception, ClaimCameTo> Came = new();

    /// <summary>What a new side-task's claim came to where it raised once its name was chosen (<see cref="CameTo"/>).</summary>
    /// <param name="Layout">The layout it chose: the name asked, or a derived name with its suffix.</param>
    /// <param name="Made">Whether it made the side-task's directory before it raised.</param>
    public sealed record ClaimCameTo(SideTaskLayout Layout, bool Made);

    /// <summary>
    /// Claims <paramref name="layout"/>, chosen for a new side-task, inside the claims' lock: refused where a side-task holds
    /// it, its owner written, then its directory and its first record made -
    /// <paramref name="made"/> told once its directory is made, and <paramref name="taking"/> asked once every refusal of the
    /// claim has passed, before its owner is written.
    /// </summary>
    private (SideTaskLayout Layout, SideTaskRecord Record, string? Reclaimed) Claimed(SideTaskLayout layout, Func<string, SideTaskRecord> record, Action made, Action<SideTaskLayout>? taking)
    {
        if (_records.Read(layout) is not null)
        {
            throw new HarnessException(HarnessExit.Refused, $"side-task '{layout.Name}' is taken: --resume {layout.Name} opens it again, or --name gives a new one another name. Nothing was changed.");
        }

        // The file system's own limit on a name - its length among them - is its own to say: the owner file, the longest
        // name the side-task's records take, is the first it refuses, and nothing was written before it. Another name is
        // advised for that alone: what else keeps the file from being written would keep another name's.
        var reclaimed = Claim(
            layout,
            failed => KnownCauses.NameRefused(failed)
                ? new HarnessException(
                    HarnessExit.Refused,
                    $"side-task '{layout.Name}' cannot keep its records on this machine: its owner file '{layout.OwnerFile}' could not be written ({failed.Message.TrimEnd('.')}); --name gives it another name. Nothing was changed.",
                    failed)
                : null,
            taking is null ? null : () => taking(layout));

        try
        {
            var first = record(layout.Name);

            _fileSystem.CreateDirectory(layout.Directory);
            made();

            return (layout, _records.Write(layout, first, from: 0), reclaimed);
        }
        catch (Exception failed)
        {
            // The owner just written is given back, inside the claim, where what follows it fails: a side-task no record
            // holds is never left claimed by this process until it ends. What giving it back meets is raised beside
            // the failure, never in its place.
            try
            {
                _owner.Release(layout.OwnerFile, OwnerKind);
            }
            catch (Exception unreleased)
            {
                throw KnownCauses.BesideFailure(failed, unreleased);
            }

            throw;
        }
    }

    /// <summary>
    /// Writes the side-task's record under the claims' lock, where this process holds the side-task: what each turn and
    /// its end leave is never written over a claim another process took after this one was taken for gone.
    /// </summary>
    /// <param name="layout">The side-task's layout.</param>
    /// <param name="record">The record, whole, as it was last kept or read with what changed since.</param>
    /// <param name="from">The index of the first turn written or written over since (<see cref="SideTaskStore.Write"/>).</param>
    /// <param name="logged">Told where the log of turns ends once its turns are appended, before the record is written (<see cref="SideTaskStore.Write"/>); null where nothing asks.</param>
    /// <param name="lookedFrom">The first turn not looked at yet, whatever earlier writes met (<see cref="SideTaskStore.Write"/>); <paramref name="from"/> where null.</param>
    /// <param name="looked">Told once every turn was looked at, before anything is written (<see cref="SideTaskStore.Write"/>); null where nothing asks.</param>
    /// <returns>The record as written, naming how far its turns' log reads; null where the side-task is another process's now.</returns>
    public SideTaskRecord? Keep(SideTaskLayout layout, SideTaskRecord record, int from, Action<SideTaskTurnsKept>? logged = null, int? lookedFrom = null, Action? looked = null)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(record);

        return MachineWideFile.Update(_fileSystem, ClaimsLock(layout.Root), MachineWideFile.Window, () =>
            _owner.Holds(layout.OwnerFile, OwnerKind) ? _records.Write(layout, record, from, logged, lookedFrom, looked) : null);
    }

    /// <summary>
    /// Releases the side-task where this process holds it - read again inside the claims' lock, so an owner another
    /// process took after this one was taken for gone is left as it is - its owner removed, so the next chat claims it
    /// afresh.
    /// </summary>
    /// <param name="layout">The side-task's layout.</param>
    public void Release(SideTaskLayout layout)
    {
        ArgumentNullException.ThrowIfNull(layout);

        MachineWideFile.Update(_fileSystem, ClaimsLock(layout.Root), MachineWideFile.Window, () =>
        {
            _owner.Release(layout.OwnerFile, OwnerKind);
            return true;
        });
    }

    /// <summary>Whether a live owner holds the side-task: an open chat, this process's or another's.</summary>
    /// <param name="layout">The side-task's layout.</param>
    /// <exception cref="HarnessException">The owner does not read as one (<see cref="HarnessExit.Refused"/>).</exception>
    public bool Open(SideTaskLayout layout)
    {
        ArgumentNullException.ThrowIfNull(layout);
        return _owner.Live(layout.OwnerFile, OwnerKind) is not null;
    }

    /// <summary>
    /// Claims <paramref name="layout"/>'s owner for this process, inside the claims' lock: where it could not be written,
    /// refused as <paramref name="unwritten"/> says, else - where it is null or answers null - in the one wording of it
    /// (<see cref="ProcessOwner.NotWritten"/>); <paramref name="taking"/> asked once no live owner holds it, before the owner
    /// is written.
    /// </summary>
    private string? Claim(SideTaskLayout layout, Func<Exception, HarnessException?>? unwritten = null, Action? taking = null)
        => _owner.Claim(
            layout.OwnerFile,
            OwnerKind,
            $"side-task '{layout.Name}'",
            held => $"side-task '{layout.Name}' is open in another process ({held}); end its chat there, or wait for it to leave. Nothing was changed.",
            taking is null ? null : _ => taking(),
            unwritten);

    /// <summary>
    /// The first of <paramref name="name"/>, <c>name-2</c>, <c>name-3</c>, ... no entry of <paramref name="root"/> holds in
    /// any way - no directory, file or link of that name, no owner file beside it - found from one listing of the
    /// directory: the names it holds are a set, and the first name past them is free, however many there are. Names are
    /// told apart in any case, so on a file system that folds case a new side-task is never given the directory of one
    /// named in another.
    /// </summary>
    private SideTaskLayout Free(string root, string name)
    {
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var entry in _fileSystem.EnumerateDirectories(root).Concat(_fileSystem.EnumerateFiles(root, recursive: false)))
        {
            var held = Path.GetFileName(entry);
            taken.Add(held);

            if (held.EndsWith(SideTaskLayout.OwnerSuffix, StringComparison.OrdinalIgnoreCase))
            {
                taken.Add(held[..^SideTaskLayout.OwnerSuffix.Length]);
            }
        }

        for (var suffix = 1L; ; suffix++)
        {
            var candidate = suffix == 1 ? name : $"{name}-{suffix.ToString(CultureInfo.InvariantCulture)}";

            if (!taken.Contains(candidate))
            {
                return new SideTaskLayout(root, candidate);
            }
        }
    }
}
