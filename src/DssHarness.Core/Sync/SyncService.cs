using System.Collections.Concurrent;
using System.Globalization;
using System.Runtime.ExceptionServices;
using DssHarness.Core.Application;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Hosts;
using DssHarness.Core.Output;
using DssHarness.Core.Processes;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Walks;

namespace DssHarness.Core.Sync;

/// <summary>How one sync should behave.</summary>
/// <param name="DryRun">List what would be written and deleted, and each directory that would be renamed to the tree's spelling, and change nothing.</param>
/// <param name="Adopt">
/// The hosts whose copy may be taken over although the harness did not create it. Named rather than
/// a plain yes, because one sync reaches every host at once: a run that takes over the directory
/// somebody meant on one machine would otherwise also take over whatever unexpected thing is found
/// at another's repositoryPath, including a mistyped one, without being asked again.
/// </param>
/// <param name="Withheld">
/// Paths this one sync withholds - never transfers, never deletes - in addition to the
/// configuration's: what the sync's own caller keeps in the copy it is syncing, as a sweep keeps the
/// directory its build writes in its own worker. Withheld from the reading too: a file the tree holds
/// under one is not carried, so the copy is planned, staged and verified on one set of files. The
/// configuration's own statements are untouched, and the delete bound still judges everything that
/// mirrors the source.
/// </param>
/// <param name="Reader">
/// Whose refusal a sync over the delete bound is, which says what its reader can be told to do; the
/// sync command's own reader by default.
/// </param>
public sealed record SyncOptions(
    bool DryRun = false,
    IReadOnlyList<string>? Adopt = null,
    IReadOnlyList<string>? Withheld = null,
    SyncBoundReader Reader = SyncBoundReader.Sync)
{
    /// <summary>
    /// The run the copy is made for, which its marker records with the reading as the sync finishes it; <see langword="null"/>
    /// for a sync that keeps no run - the sync command, a mutation worker's.
    /// </summary>
    /// <remarks>
    /// So a leg that takes the copy once its run has synced it can tell its own run's reading from another's: a sync of
    /// the same copy by another command, in the moments between, makes it that command's tree.
    /// </remarks>
    public RunId? Run { get; init; }

    /// <summary>
    /// Whether a directory at the copy's path that this tool did not make can be taken over: a host's copy can, with
    /// <c>--adopt</c>; a leg's own, kept on this machine, cannot - no command that reaches one takes an adopt list for
    /// it - and its refusal names what a person can do instead.
    /// </summary>
    public bool Adoptable { get; init; } = true;

    /// <summary>
    /// The host's copy of the tree the copy is kept in, in its .legs, where it is one a leg works in of its own there;
    /// <see langword="null"/> for any other. The worktree's copy recorded is that one, which the copy kept in it goes
    /// with; the run syncs the tree to it first where it is not there yet.
    /// </summary>
    public string? KeptIn { get; init; }

    /// <summary>
    /// The run whose artifacts to carry to each host instead of syncing the tree, or
    /// <see langword="null"/> for an ordinary sync.
    /// </summary>
    /// <remarks>
    /// A run's artifacts are gitignored, so an ordinary sync withholds them — deliberately, because
    /// the withheld list is what stops a host's own state being written over. This carries exactly
    /// one run's, by name, and nothing else: the narrowest thing that makes a round trip possible
    /// without putting a hole in that rule.
    /// </remarks>
    public string? Artifact { get; init; }

    /// <summary>
    /// Whether a pull lands each host's files under the host's kind and name in the tree - <c>&lt;kind&gt;/&lt;name&gt;/&lt;path&gt;</c>,
    /// <c>wsl/pi/out/x.bin</c> or <c>ssh/pi/out/x.bin</c>, the name the configuration gives the host, which is one host's
    /// alone within its kind in any case - rather than at the path itself (<c>--pull-by-host</c>): two hosts' files of one
    /// path then land apart, a wsl and an ssh host of one name too, where without it they are refused as landing on one place.
    /// </summary>
    public bool PullByHost { get; init; }

    /// <summary>Refuses <c>--artifact</c> given without a run to carry.</summary>
    /// <exception cref="HarnessException">The option was given and names nothing.</exception>
    /// <remarks>
    /// An empty value is the option asked for, not the option absent, and the difference is the
    /// whole command: read as absent this would fall through to an ordinary sync, which deletes
    /// whatever the host has that this tree does not. A script whose run id variable is unset is
    /// the ordinary way an empty value arrives, and it asked to carry one run's files.
    /// </remarks>
    public void RefuseWhenCarryingAnUnnamedRun()
    {
        if (Artifact is null || !string.IsNullOrWhiteSpace(Artifact))
        {
            return;
        }

        throw new HarnessException(
            HarnessExit.UsageError,
            "--artifact names the run whose artifacts to carry and was given an empty name, so "
            + "there is no run to carry. It is the directory under an action's "
            + $"'{HarnessLayout.ActionArtifactsDirectoryName}', as "
            + "--artifact 20260917-100000-0a1b2c3d. Nothing was changed.");
    }

    /// <summary>Refuses asking for two directions at once.</summary>
    /// <param name="pull">The paths <c>--pull</c> named.</param>
    /// <exception cref="HarnessException">Both directions were asked for.</exception>
    public void RefuseWhenPullingAndCarrying(IReadOnlyList<string> pull)
    {
        ArgumentNullException.ThrowIfNull(pull);

        if (Artifact is not null && pull.Count > 0)
        {
            throw new HarnessException(
                HarnessExit.UsageError,
                "--artifact carries a run's artifacts to each host and --pull brings named files "
                + "back from them, so asking for both leaves which direction this runs in undecided. "
                + "Run one, then the other.");
        }

        if (PullByHost && pull.Count == 0)
        {
            throw new HarnessException(
                HarnessExit.UsageError,
                "--pull-by-host says where a pull's files land, and nothing is pulled: name the paths with --pull, or leave it out.");
        }
    }

    /// <summary>Whether <paramref name="host"/> was named as one to take over.</summary>
    /// <param name="host">The host whose copy is being synced.</param>
    /// <remarks>
    /// A whole spelling — <c>--adopt "ssh vps"</c> — names one host and nothing else. A bare name is
    /// allowed too, and is checked against every declared host before anything runs, because
    /// <c>hosts.wsl</c> and <c>hosts.ssh</c> are separate and nothing stops the same key appearing
    /// in both: a bare name answering to two machines would take over both when somebody meant one,
    /// which is the blanket permission naming hosts exists to end.
    /// </remarks>
    public bool Adopts(HostId host)
    {
        ArgumentNullException.ThrowIfNull(host);

        return (Adopt ?? []).Any(named =>
            string.Equals(named, host.ToString(), StringComparison.OrdinalIgnoreCase)
            || Named(named, host));
    }

    /// <summary>
    /// Refuses a name no declared host answers to, and a bare name more than one answers to. Called
    /// once, before any host is reached, so a typo is learned before a directory is taken over
    /// rather than never.
    /// </summary>
    /// <param name="declared">Every host this run would reach.</param>
    /// <exception cref="HarnessException">A name matches nothing, or matches more than one host.</exception>
    public void RefuseWhenNamingNoOneHost(IReadOnlyList<HostId> declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        var spelled = string.Join(", ", declared.Select(host => $"'{host}'"));

        foreach (var named in Adopt ?? [])
        {
            if (declared.Any(host => string.Equals(named, host.ToString(), StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            var answering = declared.Where(host => Named(named, host)).ToList();

            if (answering.Count == 0)
            {
                // A host is two words, and --adopt takes more than one name, so 'ssh vps' typed
                // without quotes arrives as 'ssh' and 'vps'. Said here because this is where that
                // mistake lands, and 'no host is called ssh' does not point at it.
                var unquoted = string.Equals(named, "ssh", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(named, "wsl", StringComparison.OrdinalIgnoreCase)
                    ? " A host's full name is two words and --adopt takes several names, so quote it: "
                        + $"--adopt \"{named} <name>\"."
                    : string.Empty;

                throw new HarnessException(
                    HarnessExit.UsageError,
                    $"--adopt names '{named}', and no host this run reaches is called that. "
                    + $"The hosts are {spelled}.{unquoted} Nothing was changed.");
            }

            if (answering.Count > 1)
            {
                throw new HarnessException(
                    HarnessExit.UsageError,
                    $"--adopt names '{named}', and {answering.Count} hosts are called that: "
                    + $"{string.Join(", ", answering.Select(host => $"'{host}'"))}. Taking over the wrong "
                    + "one deletes what it holds, so name the one you mean in full. Nothing was changed.");
            }
        }
    }

    private static bool Named(string named, HostId host)
        => host.Name is { Length: > 0 } name && string.Equals(named, name, StringComparison.OrdinalIgnoreCase);
}

/// <summary>What was found where a host's copy should be.</summary>
internal enum CopyState
{
    /// <summary>This sync made it, so there was nothing in it to lose.</summary>
    Created,

    /// <summary>The harness made it on some earlier run, and its marker says complete.</summary>
    Harness,

    /// <summary>It exists, the harness did not make it, and what it holds is nobody here's to assume about.</summary>
    Unclaimed,

    /// <summary>
    /// A takeover of it began and did not finish. Still nobody's to assume about, and worse than
    /// untouched: part of what was there has already gone, so a plan built now reports less than the
    /// first one did because it can only see what survived.
    /// </summary>
    Interrupted,

    /// <summary>
    /// The harness made or took it over, and a sync of it began and has not finished: its own, which
    /// this sync puts right, and nothing a carry writes into until one has.
    /// </summary>
    Unfinished,
}

/// <summary>What one sync did.</summary>
/// <param name="Host">The host whose copy was written.</param>
/// <param name="Root">The copy's root on that host.</param>
/// <param name="Plan">What the sync decided to do.</param>
/// <param name="Verified">
/// Whether the copy was confirmed, afterwards, to hold what the tree's reading does. True for every
/// sync that returns at all, and false only for a dry run, which changes nothing and so confirms
/// nothing: a copy that does not match raises rather than returning, as does one whose tree moved
/// before it was carried, because a leg must not be run against either and there is nothing a caller
/// could usefully do with a result that says so.
/// </param>
/// <param name="Created">Whether this sync created the copy.</param>
/// <param name="RequiresAdoption">
/// Whether a real run would refuse this copy for want of <c>--adopt</c>. Only a dry run answers
/// yes: a real one raises instead.
/// </param>
public sealed record SyncResult(
    string Host,
    string Root,
    SyncPlan Plan,
    bool Verified,
    bool Created,
    bool RequiresAdoption = false)
{
    /// <summary>
    /// Why a real run would refuse the plan for deleting more of the copy than <c>sync.maxDeleteFraction</c> allows, in
    /// the refusal's own words; <see langword="null"/> where it would not. Only a dry run answers it: a real one raises.
    /// </summary>
    public string? OverTheBound { get; init; }
}

/// <summary>
/// A tree as a sync carries it, read at one moment: what it is configured to be, what it withholds, every file a
/// sync carries, and the configuration a copy is given - so every copy made from it is that tree, or the sync making
/// it stops.
/// </summary>
/// <remarks>
/// Made only by <see cref="ISyncService.ReadSourceAsync"/>. A sync made from it decides everything by it - what is
/// withheld, what it may delete, what configuration it places - and reads the tree again only for the bytes of the
/// files it carries, each checked against it as it is read. The files are held by size and hash, not by their
/// bytes, so a file still edited when its turn comes cannot be carried as it was read, and the sync stops instead.
/// </remarks>
public sealed class SyncSource : IDisposable
{
    internal SyncSource(
        HarnessContext context,
        SyncExclusions exclusions,
        SyncManifest files,
        byte[] configuration,
        Git.GitHistoryWanted? history,
        HistoryPacks? packs = null,
        int uncommittedChanges = 0,
        bool? configurationExecutable = null,
        TreeSubmodules? submodules = null)
    {
        if (history?.Commit is not null && packs is null)
        {
            throw new ArgumentException("A reading that names a commit says where the packs of it are made.", nameof(packs));
        }

        Context = context;
        Exclusions = exclusions;
        Files = files;
        Configuration = configuration;
        ConfigurationExecutable = configurationExecutable;
        History = history;
        Packs = packs;
        Submodules = submodules ?? new TreeSubmodules([], [.. files.Paths]);
        Read = new TreeReading(context.Layout.RepositoryRoot, history?.Commit, uncommittedChanges);
    }

    /// <summary>
    /// What this reading read: the tree, the commit its HEAD named, and how many of the paths a sync of it carries git
    /// called changed - what every copy made from it records, and what a leg on one says it tested.
    /// </summary>
    public TreeReading Read { get; }

    /// <summary>
    /// The packs of that history made for the copies synced from this reading, each once; <see langword="null"/> where
    /// it names no commit.
    /// </summary>
    internal HistoryPacks? Packs { get; }

    /// <summary>
    /// How many bytes of git's a copy made new from this reading is sent, and keeps in its repository: the pack of the
    /// commit, and of every commit behind it where they are asked for, and as much of each submodule. Nothing where the
    /// reading names no commit.
    /// </summary>
    /// <param name="cancellationToken">Stops the packing it is counted by.</param>
    internal async Task<long> NewCopyHistoryBytesAsync(CancellationToken cancellationToken)
    {
        var bytes = 0L;

        foreach (var packs in EachPacks)
        {
            bytes += (await packs.ForAsync(leftOut: null, cancellationToken).ConfigureAwait(false)).Bytes;
        }

        return bytes;
    }

    /// <summary>The packs of the tree's own history and of each submodule's, where they name a commit.</summary>
    private IEnumerable<HistoryPacks> EachPacks => Submodules.All.Select(submodule => submodule.Packs).Prepend(Packs).OfType<HistoryPacks>();

    /// <summary>The submodules a copy is given as repositories of their own, and the files that are in none.</summary>
    internal TreeSubmodules Submodules { get; }

    /// <summary>Whether the reading was let go, and what was packed for its copies with it.</summary>
    internal bool Disposed { get; private set; }

    /// <summary>Removes what was packed for the copies synced from this reading.</summary>
    public void Dispose()
    {
        Disposed = true;

        foreach (var packs in EachPacks)
        {
            packs.Dispose();
        }
    }

    /// <summary>
    /// The commit the tree's HEAD named when it was read - none, where it named none yet - and how much behind it a copy
    /// is given; <see langword="null"/> where what was read is no repository's tree.
    /// </summary>
    internal Git.GitHistoryWanted? History { get; }

    /// <summary>Every file a sync carries, by size and hash.</summary>
    internal SyncManifest Files { get; }

    /// <summary>The tree as it was configured: what a sync decides by.</summary>
    internal HarnessContext Context { get; }

    /// <summary>What the tree withheld from transfer, and protected from deletion, when it was read.</summary>
    internal SyncExclusions Exclusions { get; }

    /// <summary>The bytes of the configuration a copy is given: the tree's own, or the main checkout's fallback.</summary>
    internal byte[] Configuration { get; }

    /// <summary>Whether that configuration is a file that can be run, as the tree holds it; <see langword="null"/> where nothing says.</summary>
    internal bool? ConfigurationExecutable { get; }

    /// <summary>
    /// Every file a copy is given that can be run, as the tree holds it, the configuration among them: what the copy's index
    /// records so where its file system keeps no such thing.
    /// </summary>
    internal IReadOnlySet<string> Executable
        => Files.Entries.Values.Where(entry => entry.Executable is true).Select(entry => entry.Path)
            .Concat(ConfigurationExecutable is true ? [HarnessLayout.ConfigFileRelative] : [])
            .ToHashSet(StringComparer.Ordinal);
}

/// <summary>Putting a host's copy of a tree in step with it.</summary>
public interface ISyncService : IUseCase
{
    /// <summary>
    /// Syncs every host the selected legs need, and reports what each one did.
    /// </summary>
    /// <param name="directory">The directory the command was invoked in.</param>
    /// <param name="legNames">The legs named with <c>--legs</c>, or null for every declared leg.</param>
    /// <param name="options">How each sync should behave.</param>
    /// <param name="pull">Paths to bring back from each copy instead of syncing to it.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <remarks>
    /// One entry per host, not per leg: the command syncs the tree it runs in, into that tree's copy on
    /// each host, which its legs there share, and syncing it once per leg would have them racing over the
    /// same files.
    /// </remarks>
    Task<CommandOutcome> SyncHostsAsync(
        string directory,
        IReadOnlyList<string>? legNames,
        SyncOptions options,
        IReadOnlyList<string> pull,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// What a sync of <paramref name="context"/>'s tree withholds from every copy of it: what its configuration names
    /// under <c>sync.neverTransfer</c> and <c>sync.exclude</c>, its worktrees root, and what git ignores there - which
    /// only the tree itself says, so this asks git.
    /// </summary>
    /// <param name="context">The tree, and the configuration a sync of it decides by.</param>
    /// <param name="cancellationToken">Stops the asking.</param>
    /// <exception cref="HarnessException">git could not be asked what it ignores there.</exception>
    Task<SyncExclusions> ExclusionsAsync(HarnessContext context, CancellationToken cancellationToken = default);

    /// <summary>
    /// Reads the tree at <paramref name="sourceRoot"/> as a sync carries it, once, for every copy to be made of it.
    /// </summary>
    /// <param name="sourceRoot">The tree.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    /// <exception cref="HarnessException">
    /// Something listed in the tree was gone when it was opened, or a file was written, appeared or went before the reading's
    /// second look reached it: the tree changed while it was read (<see cref="LegExit.InputsMoved"/>). Or something in it is
    /// there and could not be read, named with why (<see cref="HarnessException.Unmeasured"/>).
    /// </exception>
    /// <remarks>
    /// A run reads each tree its hosts' copies are made of as it begins, before any leg's work, and the sync command
    /// reads its tree once for every host. Each copy made from the tree as its own sync came round held whatever was
    /// in the tree at that moment: a file edited for seconds mid-run, and put back before the run ended, was built and
    /// tested on a host while every reading the run took saw the tree it began with.
    /// </remarks>
    Task<SyncSource> ReadSourceAsync(string sourceRoot, CancellationToken cancellationToken = default);

    /// <summary>
    /// Reads the tree at <paramref name="sourceRoot"/> as <see cref="ReadSourceAsync"/> does, but its
    /// <see cref="HarnessLayout.DirectoryName"/> as <paramref name="committed"/> holds it - the commit the tree's HEAD named as a leg tool's call began, before its check,
    /// as its copy in the run's own place holds it: the configuration each copy is given, and every file of the directory a copy is carried,
    /// read from there, the rest of the tree as it is, what is carried of it decided by that commit's sync keys - so a copy
    /// runs, and holds, what that commit says, never a write of the tree after the check.
    /// </summary>
    /// <param name="sourceRoot">The tree.</param>
    /// <param name="committed">The commit's directory, as its copy in the run's own place holds it.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    /// <exception cref="HarnessException">
    /// The tree changed while it was read, or something in it could not be read, as <see cref="ReadSourceAsync"/> says each.
    /// </exception>
    Task<SyncSource> ReadCommittedSourceAsync(string sourceRoot, CommittedHarness committed, CancellationToken cancellationToken = default);

    /// <summary>Makes the copy reached through <paramref name="transport"/> the tree <paramref name="source"/> read.</summary>
    /// <param name="source">The tree, as <see cref="ReadSourceAsync"/> read it.</param>
    /// <param name="transport">How the copy is reached.</param>
    /// <param name="destinationRoot">Where the copy lives on the far side.</param>
    /// <param name="options">How this sync should behave.</param>
    /// <param name="cancellationToken">Stops the sync.</param>
    /// <returns>What the sync did: a copy confirmed to hold what <paramref name="source"/> read, or a dry run's plan.</returns>
    /// <exception cref="HarnessException">
    /// The copy could not be made. Among the reasons, a file to be carried no longer holds what
    /// <paramref name="source"/> read of it - changed, or removed, since the tree was read - so the copy cannot be that
    /// tree (<see cref="LegExit.InputsMoved"/>) - or a file, of the tree or of the copy, is there and could not be read
    /// (<see cref="HarnessException.Unmeasured"/>). It is left part made, and marked unfinished, so a run on what is staged
    /// and a carry refuse it until a sync finishes it. Raised with its own code because it is about this tree at this
    /// moment: a run gives it to that copy's legs alone, as their verdict.
    /// </exception>
    Task<SyncResult> SyncAsync(
        SyncSource source,
        ISyncTransport transport,
        string destinationRoot,
        SyncOptions options,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Reads the directory at <paramref name="root"/>, which is no tree of its own, as a sync carries one: every file
    /// by size and hash, but for a repository's own <c>.git</c> and the harness's own state - once, for every copy to
    /// be made of it.
    /// </summary>
    /// <param name="root">The directory.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    /// <exception cref="HarnessException">
    /// It is not there, or something listed in it was gone when it was opened: it changed while it was read
    /// (<see cref="LegExit.InputsMoved"/>). Or something in it is there and could not be read
    /// (<see cref="HarnessException.Unmeasured"/>).
    /// </exception>
    Task<SyncManifest> ReadDirectoryAsync(string root, CancellationToken cancellationToken = default);

    /// <summary>
    /// Makes the directory reached through <paramref name="transport"/> hold what <paramref name="source"/> read, and
    /// nothing else: each file that differs carried, checked against the reading as it is read, each the reading has
    /// none of deleted, and the whole confirmed by content.
    /// </summary>
    /// <param name="source">The directory, as <see cref="ReadDirectoryAsync"/> read it.</param>
    /// <param name="transport">How the copy is reached.</param>
    /// <param name="destinationRoot">Where the copy is kept.</param>
    /// <param name="cancellationToken">Stops the sync.</param>
    /// <exception cref="HarnessException">
    /// A file to be carried no longer holds what <paramref name="source"/> read of it
    /// (<see cref="LegExit.InputsMoved"/>), or a file of either could not be read (<see cref="HarnessException.Unmeasured"/>):
    /// the copy is left part made, until it is synced again. Or something stood in the way of the copy - a link or something
    /// of the other kind in the copy, the copy does not hold what was read once the sync has written it - which refuses it
    /// (<see cref="SyncRefusals.Unmade"/>, <see cref="HarnessExit.Refused"/>).
    /// </exception>
    /// <remarks>
    /// No marker says whose the copy is, and no index is staged in it: it is kept inside a copy that has both, by
    /// whatever made that copy, where no sync of a tree carries or deletes it.
    /// </remarks>
    Task SyncDirectoryAsync(SyncManifest source, ISyncTransport transport, string destinationRoot, CancellationToken cancellationToken = default);

    /// <summary>
    /// Brings files back from a copy into this tree, each checked against the hash the far side took of it and again
    /// where it lands: each file named, and every file below each directory named - a path ending with a separator -
    /// which the side holding it lists, every file of it, before any file crosses.
    /// </summary>
    /// <param name="transport">How the copy is reached.</param>
    /// <param name="sourceRoot">The copy's root on the far side.</param>
    /// <param name="destinationRoot">Where the files land here.</param>
    /// <param name="paths">The paths to bring back, relative to the copy's root.</param>
    /// <param name="hidden">
    /// The places no read of the pull reaches, as the side holding the copy names them (<see cref="ISyncTransport.HiddenAsync"/>):
    /// each path named is reached as it is spelt, a link along it followed, and never into one of them.
    /// </param>
    /// <param name="cancellationToken">Stops the transfer.</param>
    /// <returns>
    /// Each file brought back, and each link below a directory named, which was not. Where a file could not be brought -
    /// it is not there, arrived or landed otherwise than it was sent, the host stopped answering, the pull was interrupted - the pull stops there
    /// and says so (<see cref="SyncPull.Stopped"/>), with what had crossed by then and what had not: files already
    /// written stay written, and a failure that named only the file it stopped at left the rest for whoever read it to
    /// work out from the tree.
    /// </returns>
    /// <exception cref="HarnessException">
    /// A path names the whole copy, or holds a '.' or a '..' name (<see cref="HarnessExit.UsageError"/>,
    /// <see cref="SyncPull.RefuseUnplain"/>); or a directory named is not one, stands in a hidden place, or holds no file,
    /// refused as what stands in the pull's way (<see cref="SyncRefusals.Unmade"/>, <see cref="HarnessExit.Refused"/>) -
    /// every directory before any file has crossed.
    /// </exception>
    Task<SyncPull> PullAsync(
        ISyncTransport transport,
        string sourceRoot,
        string destinationRoot,
        IReadOnlyList<string> paths,
        IReadOnlyList<IsolatedPath> hidden,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Brings one file of a copy back to this machine, to <paramref name="destination"/>: read through no link the copy
    /// holds, a piece at a time, each checked as it arrives, and put in place only once what landed reads back as what was
    /// read - as a pull brings each of its files back - so no side holds it whole, and the file at
    /// <paramref name="destination"/> is either the whole of it or as it was. A leg's log another machine wrote, kept in
    /// this machine's records of the run that asked for the leg.
    /// </summary>
    /// <param name="transport">How the copy is reached.</param>
    /// <param name="sourceRoot">The copy's root on the far side.</param>
    /// <param name="sourcePath">The file, relative to the copy's root, with forward separators.</param>
    /// <param name="destination">Where it lands here, its directory made where it is not there.</param>
    /// <param name="cancellationToken">Stops the transfer between pieces.</param>
    /// <exception cref="HarnessException">
    /// No file is at the path, refused as what stands in the way (<see cref="SyncRefusals.Unmade"/>,
    /// <see cref="HarnessExit.Refused"/>); it arrived or landed otherwise than it was sent (<see cref="SyncServe.ArrivedOtherwise"/>),
    /// the connection's where it crossed from a host; it changed while it was read, refused as what stands in the way too
    /// (<see cref="SyncRefusals.ChangedAsRead"/>); or the host stopped answering, as the transport says it.
    /// </exception>
    Task BringBackAsync(ISyncTransport transport, string sourceRoot, string sourcePath, string destination, CancellationToken cancellationToken = default);
}

/// <inheritdoc cref="ISyncService"/>
public sealed partial class SyncService(
    IHarnessContextLoader contextLoader,
    IManifestBuilder manifestBuilder,
    ISyncTransport localTransport,
    ISyncTransportFactory transportFactory,
    Legs.LegsService legsService,
    Git.IGitClient gitClient,
    IFileSystem fileSystem,
    Platform.IHostPlatform platform,
    Execution.IProcessIdentity identity,
    IHarnessOutput output,
    Agents.Isolation.IAgentIsolation isolation,
    Platform.IWindowsPlaces windows,
    RunLock runLock,
    Hosts.TreeMachines machines,
    TimeProvider? clock = null) : ISyncService
{
    /// <summary>The command this service reports under.</summary>
    public const string CommandName = "sync";

    private readonly IHarnessContextLoader _contextLoader = contextLoader;
    private readonly IManifestBuilder _manifestBuilder = manifestBuilder;
    private readonly ISyncTransport _localTransport = localTransport;
    private readonly IFileSystem _fileSystem = fileSystem;
    private readonly ISyncTransportFactory _transportFactory = transportFactory;
    private readonly Legs.LegsService _legsService = legsService;
    private readonly Git.IGitClient _gitClient = gitClient;
    private readonly Platform.IHostPlatform _platform = platform;
    private readonly Execution.IProcessIdentity _identity = identity;
    private readonly IHarnessOutput _output = output;
    private readonly Agents.Isolation.IAgentIsolation _isolation = isolation ?? throw new ArgumentNullException(nameof(isolation));
    private readonly Platform.IWindowsPlaces _windows = windows ?? throw new ArgumentNullException(nameof(windows));
    private readonly RunLock _runLock = runLock ?? throw new ArgumentNullException(nameof(runLock));
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly Hosts.TreeMachines _machines = machines ?? throw new ArgumentNullException(nameof(machines));

    /// <summary>The one reading a command's hosts are synced from: made by the first that needs it, and let go with the command.</summary>
    private sealed class OneReading : IDisposable
    {
        public SyncSource? Source { get; set; }

        public void Dispose() => Source?.Dispose();
    }

    /// <inheritdoc/>
    public async Task<CommandOutcome> SyncHostsAsync(
        string directory,
        IReadOnlyList<string>? legNames,
        SyncOptions options,
        IReadOnlyList<string> pull,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(pull);

        // The holds it takes on hosts' copies, each given back together as the command ends.
        var holds = new List<RunLockHandle>();

        return await RunLockHandle.WhileHeldAsync(holds, () => SyncHeldHostsAsync(directory, legNames, options, pull, holds, cancellationToken)).ConfigureAwait(false);
    }

    /// <summary>What <see cref="SyncHostsAsync"/> does, each hold it takes on a host's copy added to <paramref name="holds"/>.</summary>
    private async Task<CommandOutcome> SyncHeldHostsAsync(
        string directory,
        IReadOnlyList<string>? legNames,
        SyncOptions options,
        IReadOnlyList<string> pull,
        List<RunLockHandle> holds,
        CancellationToken cancellationToken)
    {
        // Before the hosts are measured, and before the early return below. Asked for two directions
        // at once, or for a run that kept nothing, this is wrong whether or not any host needs a
        // copy — and answering OK because there happened to be no host is how a mistyped run id
        // reads as a transfer that had nothing to do.
        options.RefuseWhenCarryingAnUnnamedRun();
        options.RefuseWhenPullingAndCarrying(pull);
        var plain = SyncPull.RefuseUnplain(pull);

        var context = await _contextLoader.LoadAsync(directory, cancellationToken).ConfigureAwait(false);

        IReadOnlyList<string> carrying;

        try
        {
            carrying = options.Artifact is { } runId ? ArtifactsOf(context.Layout, runId) : [];
        }
        catch (HarnessException unread) when (KnownCauses.Answerable(unread) && unread.Unmeasured)
        {
            // A directory of what the run kept that this machine cannot list ends the command as a kept file it cannot read
            // does, and as a directory of the tree a sync cannot list: by the one reading of such an end (EndOf).
            var ended = EndOf(unread);

            return ended.Outcome(ended.Why, []);
        }

        if (options.Artifact is { } named && carrying.Count == 0)
        {
            return CommandOutcome.Failed(
                HarnessExit.UsageError,
                $"no run '{named}' has kept anything: nothing under "
                + $"'{HarnessLayout.RunnerActionsDirectoryRelative}' holds artifacts for it. A step keeps "
                + "what it declares under 'outputs' and asks for with 'persist', and only when it "
                + "passes.");
        }

        // A copy starts no program on a host, so a host is given one whatever it has installed: a host
        // without cmake is still where a runner that builds nothing runs, and where its artifacts go.
        // A sync reaches hosts only: this run's own legs work where they always do.
        var report = await _legsService
            .CheckAsync(directory, legNames, Legs.LegWorkload.Copy, here: null, local: Legs.LocalTrees.InPlace, placing: new Legs.LegPlacing(CommandName, carrying.Count > 0 || pull.Count > 0 ? Legs.LegUses.Tree : Legs.LegUses.Refreshes), cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        var hosts = report.Placements
            .Where(placement => placement is { Runnable: true, Host: not null })
            .Select(placement => placement.Host!)
            .Where(host => host.Host.Kind != Hosts.HostKind.Local)
            .DistinctBy(host => host.Host)
            .ToList();

        if (hosts.Count == 0)
        {
            // A host is measured only for a leg this machine cannot take, so one measured and unreachable is
            // a copy some leg needed and nothing made. Counting the runnable hosts alone read that as no
            // host needing one: inside a host's own copy - which reaches no other machine - every leg
            // warned it could not run, and the sync still concluded OK.
            var unreached = report.Hosts
                .Where(host => host.Host.Kind != Hosts.HostKind.Local && !host.Available)
                .Select(host => host.Host.ToString())
                .ToList();

            if (unreached.Count == 0)
            {
                return FailedCheck(report, "no host was reached", context, [])
                    ?? CommandOutcome.Ok("no host needs a copy: every runnable leg runs on this machine");
            }

            // Each host's own reason was warned with the legs it stopped, so it is named here and not said
            // again; in a copy, where that reason is the same for every host, the command ends saying it once.
            return CommandOutcome.Failed(
                HarnessExit.HostUnavailable,
                $"no host a leg is placed on could be reached, so nothing was copied: {string.Join(", ", unreached)}");
        }

        var details = new List<string>();
        var needAdopting = new List<string>();
        var overTheBound = new List<string>();

        // Before any host is reached, so a name that answers to nothing — or to two machines — is
        // refused while nothing has been deleted anywhere.
        options.RefuseWhenNamingNoOneHost([.. hosts.Select(host => host.Host)]);

        using var reading = new OneReading();
        var pulled = 0;

        // One for each host, for all this command asks of it: its places, its listing, its files, its copy.
        await using var transports = new CommandTransports(_transportFactory);

        // What a carry asks each copy before it writes there, and which it asked that have not said what they hold of the run.
        var questions = new CarryQuestions(carrying, options.DryRun);

        // Everything asked of a host is asked below, before its work as in it, so one failure ends the command the same
        // whichever request met it (EndOf).
        try
        {
            // Same reason, for the same kind of mistake: a carry writes into a copy and never makes or
            // takes over one, so a host that has no copy is answered for here rather than after the
            // files have gone to the hosts listed before it.
            var (unreachable, carriedInto) = carrying.Count > 0
                ? await CopiesToCarryIntoAsync(hosts, transports, context, questions, cancellationToken).ConfigureAwait(false)
                : ([], []);

            if (unreachable.Count > 0)
            {
                return CommandOutcome.Failed(
                    HarnessExit.Refused,
                    $"{unreachable.Count} of {ReportText.Counted(hosts.Count, "host")} hold no finished copy this harness made, so "
                    + $"run '{options.Artifact}' was carried nowhere. A carry writes an existing copy's "
                    + "own files and nothing else: it creates no directory, takes none over and finishes none a "
                    + "sync left part made, because a repositoryPath that is a typo would otherwise be filled in "
                    + $"rather than noticed. Run '{ToolPackage.Command} sync' first, adding '--adopt \"<host>\"' only "
                    + "where a directory the harness did not make is already there. Nothing was changed.",
                    unreachable);
            }

            // What a pull reads on a host follows the links along each path named, and never reaches a place the isolation hides
            // there: the host's own, and this machine's where the host reaches this machine's files - a WSL distribution, through
            // its mounts of the drives - handed where this machine judges its mounts reach them. Each host's asked once, and this
            // machine's read once, before any host's copy is written or read, so a place no reader can tell, here or on a host,
            // refuses the whole pull, every host's, while nothing has crossed either way; this machine's is read only where a
            // host pulled from reaches it, for no read on any other host could reach a place of it. A directory named is listed
            // by the host that holds it, on a dry run too - what it would bring back is what the host holds there now - but a
            // dry run naming only files reads nothing on any host, so nothing is asked and no place this machine's isolation
            // hides is read: no places, and each host says what it would bring back.
            var expands = pull.Any(SyncPull.NamesADirectory);
            var hiddenOn = pull.Count > 0 && (!options.DryRun || expands)
                ? await HiddenOnAsync(hosts, transports, context, cancellationToken).ConfigureAwait(false)
                : null;

            // Every host's pull is listed - one listing a host, each directory named listed by the host that holds it - before
            // any host's file crosses, and what they hold together weighed against the room where they all land: a pull from
            // several hosts this machine has no room for is refused while nothing has crossed from any of them, so a refusal's
            // "nothing was brought back" is true of the command, never of the last host alone. A dry run brings nothing, so
            // weighs nothing; one naming only files asks no host, as nothing is listed - and its files are admitted where they
            // land and walked over the landing as the pull's are, so it refuses what the pull would.
            // Each host pulled from as the pull reaches it - its copy, the places hidden there, and what its files land under, decided
            // here once - so the listing, the walk over the landing, the write and the report read one landing.
            var sources = pull.Count == 0
                ? null
                : hosts.ToDictionary(
                    host => host.Host,
                    host => new PullFrom(transports.For(host), CopyOf(context, host), hiddenOn?[host.Host].Places ?? [])
                    {
                        SaysWhatRuns = hiddenOn?[host.Host].KeepsExecutable is true,
                        Under = options.PullByHost ? $"{host.Host.KindName}/{host.Host.Name}" : null,
                    });

            var listings = sources is null
                ? null
                : hosts.Zip(await ListedForPullsAsync(
                            [.. hosts.Select(host => sources[host.Host])],
                            plain,
                            context.Layout.RepositoryRoot,
                            options.DryRun,
                            cancellationToken)
                        .ConfigureAwait(false))
                    .ToDictionary(pair => pair.First.Host, pair => pair.Second);

            // Every copy this command writes is held as a run's legs hold it while they sync it - the copy taken whole, in the one
            // record of holds on hosts' copies every tree on this machine reads - before any host is written, and kept until the
            // command ends: a run building in a copy, or another sync writing it, is never written under. Held, it is refused as a
            // run's leg is - at once, naming the holder - every host's before any is written, so nothing was changed; a dry run
            // asks, takes nothing, and exits as the sync would. A pull reads a copy and holds none.
            if (pull.Count == 0
                && await HoldCopiesAsync(context, hosts, options.DryRun, holds, cancellationToken).ConfigureAwait(false) is { Held.Count: > 0 } refusing)
            {
                var refused = CommandOutcome.Failed(
                    HarnessExit.Refused,
                    "A sync writes a host's copy only while no run works in it and no other sync writes it: " + string.Join(" ", refusing.Held) + " Nothing was changed.",
                    details);

                return refusing.Met is { } left ? KnownCauses.MetOnTheWayOut(refused, left) : refused;
            }

            // Once every copy is held, for the look at which names a copy takes for one makes and removes a directory in it.
            await AdmitCarriedAsync(carriedInto, carrying, questions, cancellationToken).ConfigureAwait(false);

            foreach (var host in hosts)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var destination = CopyOf(context, host);
                var transport = transports.For(host);

                if (carrying.Count > 0)
                {
                    if (options.DryRun)
                    {
                        details.Add(
                            $"{host.Host}: would carry {ReportText.Counted(carrying.Count, "artifact file")} of run "
                            + $"'{options.Artifact}' into '{destination}'");
                        continue;
                    }

                    var already = await CarryAsync(
                            transport, context.Layout.RepositoryRoot, destination, carrying, questions, cancellationToken)
                        .ConfigureAwait(false);

                    details.Add(
                        $"{host.Host}: carried {ReportText.Counted(carrying.Count, "artifact file")} of run '{options.Artifact}'"
                        + (already > 0 ? $", {already} of them there already, holding the same" : string.Empty));
                    continue;
                }

                if (pull.Count > 0)
                {
                    // Every host pulled from was listed (ListedForPullsAsync) - its room weighed with every other host's, but on a
                    // dry run, which brings nothing - and, where anything is read from it, asked (HiddenOnAsync), so its listing
                    // and its places are there.
                    var listing = listings![host.Host];
                    var source = sources![host.Host];

                    if (hiddenOn is null)
                    {
                        details.Add($"{host.Host}: would bring back {ReportText.Counted(listing.Listed.Files.Count, "named file")} from '{destination}'");

                        if (source.Under is not null)
                        {
                            details.AddRange(listing.Listed.Files.Select(file => $"  {source.Landed(file)}"));
                        }

                        continue;
                    }

                    var brought = options.DryRun
                        ? listing.Listed with { Files = [.. listing.Listed.Files.Select(source.Landed)] }
                        : await BringBackListedAsync(source, context.Layout.RepositoryRoot, listing, cancellationToken).ConfigureAwait(false);

                    pulled += brought.Files.Count;

                    if (brought.Stopped is { } stopped)
                    {
                        var asked = brought.Files.Count + brought.Left.Count;

                        // Each by name, on both sides of where it stopped: what crossed stays where it was written, and a
                        // directory here holding part of what was kept there reads as one that kept less.
                        if (asked > 1)
                        {
                            details.Add(
                                $"{host.Host}: brought back {brought.Files.Count} of {ReportText.Counted(asked, "file")} before the pull stopped"
                                + (brought.Files.Count > 0 ? ", each left where it was written:" : string.Empty));
                            details.AddRange(brought.Files.Select(file => $"  {file}"));
                            details.Add($"{host.Host}: not brought back:");
                            details.AddRange(brought.Left.Select(file => $"  {file}"));
                        }

                        return stopped.Outcome(
                            brought.Files.Count > 0 ? $"the pull from {host.Host} stopped part way: {stopped.Why}" : stopped.Why,
                            details);
                    }

                    details.Add(options.DryRun
                        ? $"{host.Host}: would bring back {ReportText.Counted(brought.Files.Count, "file")} from '{destination}'"
                        : $"{host.Host}: brought back {ReportText.Counted(brought.Files.Count, "file")}");

                    if (expands || source.Under is not null)
                    {
                        // Each by name: what a directory held is what nobody named, and the path a later command takes - where
                        // each host's land under its kind and name, the path each landed at.
                        details.AddRange(brought.Files.Select(file => $"  {file}"));
                        details.AddRange(brought.Links.Select(link => $"{host.Host}: '{link}' is a link, never followed, so nothing was brought back for it"));
                    }

                    continue;
                }

                // Read once, for every host: each read as its own sync came round, two hosts' copies could be two
                // moments of a tree that moved in between.
                reading.Source ??= await ReadSourceAsync(context.Layout.RepositoryRoot, cancellationToken).ConfigureAwait(false);

                var result = await AgainWhereLostAsync(
                        HostOutageStage.Sync,
                        host.Host,
                        $"the sync of '{destination}' to {host.Host}",
                        token => SyncAsync(reading.Source, transport, destination, options, token),
                        cancellationToken)
                    .ConfigureAwait(false);

                if (result.RequiresAdoption)
                {
                    needAdopting.Add(host.Host.ToString());
                }

                if (result.OverTheBound is { } bound)
                {
                    overTheBound.Add($"{host.Host}: {bound}");
                }

                if (!options.DryRun)
                {
                    LeftOn(context, report, host.Host);
                }

                details.Add($"{host.Host}: {destination}");
                details.AddRange(result.Plan.Describe(options.DryRun ? SyncVerb.Planned : SyncVerb.Done));
            }
        }
        catch (Exception ex)
        {
            // The one end of any host's work - its sync, its carry, its pull, and what each asks of it first - that stopped the command: after what it did for
            // the hosts before, each of their lines kept, so what was written where is said, and the hosts after this one
            // left as they are rather than each given another moment of a tree still moving, or of one not to be read whole.
            // A carry's copies asked and not yet told what they hold of the run are named here, whatever ended it, a defect
            // too; a defect of this tool's is then raised as it is.
            SayUntold(questions, ex);

            if (KnownCauses.MeaningAmong(ex) is not { Defect: false })
            {
                throw;
            }

            var ended = EndOf(ex);

            // A dry run goes on past a host the sync would refuse, and the sync ends at that host: so the answer is that
            // refusal's, with what ended the dry run at a later host said after it, never in its place.
            return DryRunRefusal(needAdopting, overTheBound) is { } refused
                ? (ended with { ExitCode = HarnessExit.Refused }).Outcome($"{refused} Then the dry run went no further: {ended.Why}", details)
                : ended.Outcome(ended.Why, details);
        }

        // A dry run exits as the run it previews would. Showing the cost and exiting zero makes
        // 'this checkout needs taking over' indistinguishable from 'everything is in step' to
        // anything reading the code, which is what a dry run is for reading. Both halves matter:
        // the list is printed, which is what the refusal sends a reader here for, AND the code says
        // what a real run would answer. A plan over the delete bound is the same: its refusal sends
        // the reader here for the list, and the list is printed with the code the run would exit with.
        if (DryRunRefusal(needAdopting, overTheBound) is { } refusal)
        {
            return CommandOutcome.Failed(HarnessExit.Refused, refusal, details);
        }

        // Reaching here means every copy was confirmed: a copy that still differed was refused by the verification inside
        // the sync (13), naming the files, and answered above with the lines of the hosts before it, as every end of a host's
        // work is.
        //
        // Said as the direction that ran, because "in step" is a claim about the whole tree that
        // only the tree sync makes good on. A carry writes one run's artifacts and a pull reads a
        // handful of named files; either reported as "in step" tells somebody their host matches
        // this tree, which is the one thing neither of them did.
        return FailedCheck(report, Summary(options, hosts.Count, pull, pulled), context, details)
            ?? CommandOutcome.Ok(Summary(options, hosts.Count, pull, pulled), details);
    }

    /// <summary>Keeps that the legs of <paramref name="report"/> placed on <paramref name="host"/> that name none have their tree there, for a run on what is staged.</summary>
    private void LeftOn(HarnessContext context, Legs.LegsReport report, Hosts.HostId host)
    {
        foreach (var leg in report.Placements.Where(placement => placement.Host?.Host == host && Legs.LegPlacement.Named(context.Config, placement.Leg.Leg) is null).Select(placement => placement.Leg.Leg))
        {
            _legsService.Machines?.Left(Legs.LegTrees.Here(context, leg, here: null), Build.VariantKey.For(context.Config, leg, leg.Os).DirectoryName, host.ToString(), builds: false);
        }
    }

    /// <summary>
    /// What the sync a dry run previews would refuse, every host's, as the dry run says it however it ends - at its last host,
    /// or stopped at one: the hosts it would have to take over first, then each over the delete bound;
    /// <see langword="null"/> where it would refuse none.
    /// </summary>
    /// <param name="needAdopting">The hosts holding a directory the harness did not create.</param>
    /// <param name="overTheBound">Each host's refusal of more deletions than the bound allows, the host first.</param>
    private static string? DryRunRefusal(IReadOnlyList<string> needAdopting, IReadOnlyList<string> overTheBound)
    {
        if (needAdopting.Count == 0 && overTheBound.Count == 0)
        {
            return null;
        }

        // Each refusal closes with the clause itself: one over the bound already holds it, and a second would
        // follow it word for word.
        IReadOnlyList<string> adopting = needAdopting.Count == 0 ? [] :
        [
            $"{ReportText.Counted(needAdopting.Count, "host")} hold a directory the harness did not create, so a run "
                + $"would refuse them: {string.Join(", ", needAdopting)}. What taking each over would "
                + "cost is listed above. Nothing was changed.",
        ];

        return string.Join(" ", [.. adopting, .. overTheBound]);
    }

    /// <summary>
    /// The sync's conclusion where the check <c>legs</c> makes fails - a leg named with <c>--legs</c> that
    /// no host could take, no selected leg any host could take, or a leg turned away through a defect of
    /// this tool - after whatever the sync could do; <see langword="null"/> where the check passes.
    /// </summary>
    /// <param name="report">Where each selected leg was placed, or why it could not be.</param>
    /// <param name="done">What the sync did, as its conclusion would otherwise have said.</param>
    /// <param name="context">The tree the sync was typed in.</param>
    /// <param name="details">What it did, host by host.</param>
    /// <remarks>
    /// Failed as <c>legs</c> fails (<see cref="Legs.LegsReport.FailedExitCode"/>), and for its reason: a leg asked for by name is a copy the command was
    /// asked to make, and a host put in step does not answer for one nothing could reach. Such a sync said
    /// how many hosts it had put in step, and exited 0, with the leg's warning the only word of what it
    /// did not do. A leg merely declared on a machine that is switched off is normal, and fails nothing.
    /// </remarks>
    private static CommandOutcome? FailedCheck(
        Legs.LegsReport report,
        string done,
        HarnessContext context,
        IReadOnlyList<string> details)
    {
        var unplaced = report.Placements.Where(placement => !placement.Runnable).Select(placement => placement.Leg.Name).ToList();

        // A tree that declares no leg has nothing to copy, and is done: the check fails a survey that found
        // no leg to run, and a sync with no leg to place has placed everything it was given.
        if (report.Passed || unplaced.Count == 0)
        {
            return null;
        }
        return CommandOutcome.Failed(
            report.FailedExitCode,
            $"{done}; {ReportText.Counted(unplaced.Count, "leg")} could not be placed on any host, so no copy was made for "
                + $"them: {string.Join(", ", unplaced)}",
            details);
    }

    /// <summary>What this run did, in one line, as the direction it ran in.</summary>
    /// <param name="options">What was asked for.</param>
    /// <param name="hosts">How many hosts were reached.</param>
    /// <param name="pull">The paths <c>--pull</c> named.</param>
    /// <param name="pulled">How many files were brought back, over every host: what crossed, each file once, never the paths named.</param>
    private static string Summary(SyncOptions options, int hosts, IReadOnlyList<string> pull, int pulled)
    {
        var reached = ReportText.Counted(hosts, "host");

        if (options.DryRun)
        {
            return $"{reached} inspected; nothing was changed";
        }

        if (options.Artifact is { } runId)
        {
            return $"run '{runId}' carried to {reached}";
        }

        if (pull.Count == 0)
        {
            return $"{reached} in step";
        }

        // What crossed, each file once: a file named twice - 'out/x.bin' given twice, or on Windows once with each
        // separator - is one file brought back. A directory named brings back what it held, which nobody named one by one.
        return $"{ReportText.Counted(pulled, pull.Any(SyncPull.NamesADirectory) ? "file" : "named file")} brought back from {reached}";
    }

    /// <summary>Where <paramref name="host"/> keeps the copy of the tree the command runs in: see <see cref="HostCopies"/>.</summary>
    /// <param name="context">The tree, and the configuration that declares the host.</param>
    /// <param name="host">The host.</param>
    /// <exception cref="HarnessException">Where the host keeps its copies is not known (<see cref="HostCopies.RepositoryOf"/>).</exception>
    private string CopyOf(HarnessContext context, Hosts.HostReport host)
        => HostCopies.Of(context, host.Host, context.Layout.RepositoryRoot, _platform.PathComparison);

    /// <summary>
    /// Holds each host's copy of <paramref name="context"/>'s tree in <paramref name="holds"/> as a run's legs hold one while
    /// they sync it (<see cref="Legs.LegCopies.Whole"/>, under this command), or, for a dry run, only asks who holds it -
    /// every one in one change, or one reading, of each lock file however many the hosts are, so what one host's copy is
    /// refused for is never lost to what taking another's meets.
    /// </summary>
    /// <returns>
    /// Each copy held by another, as the run lock says its holder - none where every one was free - and what letting the lock
    /// files go met beside them (<see cref="LockAttempts.Met"/>).
    /// </returns>
    /// <exception cref="HarnessException">The run lock could not be read or written.</exception>
    private async Task<(IReadOnlyList<string> Held, Exception? Met)> HoldCopiesAsync(
        HarnessContext context,
        IReadOnlyList<Hosts.HostReport> hosts,
        bool dryRun,
        List<RunLockHandle> holds,
        CancellationToken cancellationToken)
    {
        var runId = RunId.New();
        IReadOnlyList<LockRequest> requests = [.. hosts.Select(host => Legs.LegCopies.Whole(CopyOf(context, host), CommandName, host.Host) with { RunId = runId })];

        if (dryRun)
        {
            return ([.. _runLock.HeldByEach(context.Layout, requests).OfType<string>()], null);
        }

        var (attempts, met) = await _runLock.TryAcquireEachAsync(context.Layout, requests, LockForcing.Unoffered, cancellationToken).ConfigureAwait(false);

        holds.AddRange(attempts.Select(attempt => attempt.Handle).OfType<RunLockHandle>());

        return ([.. attempts.Select(attempt => attempt.HeldBy).OfType<string>()], met);
    }

    /// <inheritdoc/>
    public async Task<SyncResult> SyncAsync(
        SyncSource source,
        ISyncTransport transport,
        string destinationRoot,
        SyncOptions options,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(transport);
        ArgumentNullException.ThrowIfNull(options);

        // Everything this sync decides, it decides by the reading: read again here, a configuration or an ignore rule
        // edited since would decide what the copy withholds and what may be deleted from it, and those deletions would
        // be made before anything noticed the tree had moved.
        var context = source.Context;

        // What this one sync's own caller keeps in the copy, over the configuration's statements: a sweep keeps the
        // directory its build writes in its own worker, which no spelling of a configuration should have to name for a
        // sweep to work - and which the delete bound has no business judging, since the source never carried it.
        // And what the reading holds there is not carried either: read with the configuration's statements alone, a file
        // the tree tracks there was written into the copy, then never seen by the verification, which reads the copy
        // without walking what is withheld - and every such sync failed, the copy matching the tree.
        var exclusions = options.Withheld is { Count: > 0 }
            ? source.Exclusions.With(options.Withheld)
            : source.Exclusions;
        var files = ReferenceEquals(exclusions, source.Exclusions)
            ? source.Files
            : source.Files.Without(exclusions.IsWithheldFromTransfer);

        // A worktree's copy is claimed for it before anything is written to it: recorded, so that deleting the
        // worktree asks this host to remove it and asks no host that holds none; and refused while another worktree
        // kept under the same name, which still exists, holds it, as the two would be syncing over each other.
        // Before, not after: a first sync that stops part way has already made a copy, and one recorded only once
        // finished would be one nothing removes. A copy recorded that was never made is found not there when the
        // worktree is deleted, and forgotten.
        // A dry run asks who holds the copy without recording it: it exits as the sync would, and changes nothing.
        if (context.Layout.IsWorktree(_platform) && transport.Host.Kind != Hosts.HostKind.Local)
        {
            var name = HostCopies.NameOf(
                context.Layout,
                context.Layout.WorktreesDirectoryUnder(context.Config.Worktrees.Root),
                context.Layout.RepositoryRoot,
                _platform.PathComparison);
            // A leg's own copy kept in the worktree's copy on the host goes with that copy: the copy is the one recorded.
            var claim = new HostCopyEntry(name, transport.Host.ToString(), options.KeptIn ?? destinationRoot, Path.GetFullPath(context.Layout.RepositoryRoot));
            await _machines.AskedAsync(null, cancellationToken).ConfigureAwait(false);

            var record = new HostCopyRecord(_fileSystem, _platform.PathComparison, _machines.ByItsLetter);

            if ((options.DryRun ? record.Holder(context.Layout, claim) : record.Claim(context.Layout, claim)) is { } holder)
            {
                var opening = $"{transport.Host}: '{options.KeptIn ?? destinationRoot}' is the copy of the worktree at '{holder.Tree}', which is kept "
                    + $"under the same name, '{name}', and ";
                const string Taken = "A copy is taken over only from a tree seen to be gone: synced by both, each would replace the tree the other "
                    + "put there.";

                // The remedy as the cause allows it: a tree spelt for another system may be this very worktree, as that system
                // spells it - deleting "the other" there would delete the worktree being synced.
                throw new HarnessException(
                    HarnessExit.Refused,
                    holder.Look switch
                    {
                        { Presence: TreePresence.There } => $"{opening}still exists: synced by both, each would replace the tree the other "
                            + "put there. Rename one of them, or delete the other. Nothing was changed.",
                        { SpeltForAnotherSystem: true } => $"{opening}whether it is gone cannot be told: {ReportText.Sentence(holder.Look.Why)} The copy was "
                            + "last synced from that system, and the tree it names there may be this same worktree, as that system spells it - "
                            + $"one checkout used from Windows and from WSL. {Taken} Sync this worktree from that system, or, once the tree it "
                            + $"names is really gone, run '{ToolPackage.Command} {Runs.CleanService.CommandName} {Runs.CleanService.GoneCopiesOption}' "
                            + "there, which removes that copy and its entry. Nothing was changed.",
                        _ => $"{opening}whether it is gone cannot be told: {ReportText.Sentence(holder.Look.Why)} {Taken} Rename this worktree, or "
                            + "delete the other where it can be looked at. Nothing was changed.",
                    });
            }
        }

        var (state, placedConfiguration, repository, held, namesIgnoreCase, from) = await PrepareCopyAsync(transport, destinationRoot, source.History, cancellationToken)
            .ConfigureAwait(false);

        // Whose copy a host's copy is, by its own marker, before anything is planned against it: a separate clone of the
        // repository is its own main checkout, and names the copy the real main checkout syncs into - whose record of copies
        // it does not keep - so the record's claim above cannot tell it. Another tree's copy, not seen to be gone, is refused,
        // naming that tree; one naming no tree, as a release before trees were recorded left it, becomes this tree's, said.
        // A tree is told by which it is, not by its spelling, and its machine by what tells that machine from every other,
        // not by its name: one spelt from '/' is read through this system's mounts of the Windows machine's drives where it
        // keeps them - WSL's - so the checkout synced from Windows and from its WSL is one tree of one machine.
        var hostCopy = transport.Host.Kind != Hosts.HostKind.Local;
        var tree = await _machines.OfAsync(source.Read.Tree, cancellationToken).ConfigureAwait(false);
        var asking = tree.Tree;
        var marked = hostCopy
            ? new HostCopyRecord(_fileSystem, _platform.PathComparison, _machines.ByItsLetter).Marked(from, asking, tree.MachineUntold)
            : new MarkedCopy(MarkedStanding.Own, null);

        if (state is CopyState.Harness or CopyState.Unfinished)
        {
            SayWhoseCopy(context, transport, destinationRoot, marked, asking, options.DryRun);
        }

        // What the copy's git repository is to be given, weighed before anything is written.
        var history = HistoryToCarry.Of(source.History, repository);

        var created = state == CopyState.Created;

        // A copy to be made is planned against how names compare where it is to be made, as its reading would say.
        var destination = created
            ? SyncManifest.Uncreated(destinationRoot, namesIgnoreCase)
            : await transport
                .ReadManifestAsync(destinationRoot, Withheld(exclusions), cancellationToken)
                .ConfigureAwait(false);

        // Whose directory this is comes first. Told that a sync would remove all of a directory, the
        // reader goes looking for a mistake in the source, when what is actually true is that this is
        // not a copy of the source at all.
        var mine = state is CopyState.Created or CopyState.Harness or CopyState.Unfinished;
        var adopting = !mine && options.Adopts(transport.Host);

        // What the repositories of the tree's submodules there are to be given, and which stand where the tree has none now -
        // one that holds nothing the sync carries is a directory holding nothing, once its repository is gone.
        // Asked only of a copy that is this harness's to write, or is being taken over: any other is refused as what it is.
        var submodules = mine || adopting
            ? await WeighSubmodulesAsync(source, destination, transport, destinationRoot, created, cancellationToken).ConfigureAwait(false)
            : new SubmodulesToCarry([], []);
        var emptied = submodules.Gone.ToHashSet(StringComparer.Ordinal);

        emptied.IntersectWith(destination.Withholding);
        destination = destination with { Hollow = [.. destination.Hollow.Concat(emptied).Order(StringComparer.Ordinal)] };

        // Planned by which names the copy takes for one, looked at there - never in a directory that is not this harness's to
        // write, which the sync refuses whatever the plan is.
        if (mine || adopting)
        {
            destination = await TakingAsync(files, destination, transport, destinationRoot, cancellationToken).ConfigureAwait(false);
        }

        var plan = SyncPlan.Between(files, destination, exclusions);

        if (!mine && !adopting && !options.DryRun)
        {
            throw new HarnessException(HarnessExit.Refused, Unclaimed(transport, destinationRoot, plan, state, destination.Links, source.History, options));
        }

        // Before anything is written there - a copy to be made before it is made - and a dry run as the run it previews: the
        // gate every plan carried passes, asked here before the copy is marked, made or given a history.
        var admitted = await AdmittedPlan.OfAsync(plan, transport, destinationRoot, cancellationToken).ConfigureAwait(false);

        submodules = await PackedAsync(source, submodules, cancellationToken).ConfigureAwait(false);

        // Made once nothing refuses it, marked as a sync that has begun, and as finished once the copy is verified: a first
        // sync that stops part way leaves a copy no run began with. Said here alone, a dry run as the run it previews: a copy
        // the gate refuses is said made by neither.
        if (created)
        {
            _output.Info(CommandName, options.DryRun ? $"{transport.Host}: would create '{destinationRoot}'" : $"{transport.Host}: creating '{destinationRoot}'");

            if (!options.DryRun)
            {
                await transport.CreateRootAsync(destinationRoot, CopyMark.Unfinished, cancellationToken).ConfigureAwait(false);
            }
        }

        // Before a file is written or deleted there: a repository naming its objects another way can hold no commit of
        // this tree's, so git there would go on answering about HEAD for another tree whatever this sync carried.
        if (history.Mismatch is { } mismatch)
        {
            throw NamesObjectsOtherwise(transport, destinationRoot, mismatch);
        }

        foreach (var (submodule, there, _) in submodules.Placed)
        {
            if (there.Mismatch is { } otherwise)
            {
                throw NamesObjectsOtherwise(transport, $"{destinationRoot}/{submodule.Path}", otherwise);
            }
        }

        // Nothing to give the copy; said where the two then differ, since nothing else would say it.
        if (history.OnlyTheirs is { } only)
        {
            _output.Warn(
                CommandName,
                $"{transport.Host}: this tree's HEAD names no commit yet, and the HEAD of '{destinationRoot}' names "
                + $"{ReportText.Commit(only)}: what a step asks git about HEAD there is answered for that commit.");
        }

        // Said on every sync, not only on a takeover. A copy this tool made can gain a link
        // afterwards — a build script pointing a directory at scratch space is the ordinary way, and a
        // leg's work may put one there to lead anywhere — and no write of a sync goes through it
        // (UnfollowedFiles): the first that would is refused, naming it. The takeover list covers the
        // first sync into somebody else's directory; this covers all the rest.
        foreach (var link in plan.WritesThrough())
        {
            _output.Warn(
                CommandName,
                $"{transport.Host}: '{link}' is a link, which a sync never writes through: what it points at is "
                + $"outside '{destinationRoot}' and is not in any list this command can build.");
        }

        // Asked on a dry run too, which answers it rather than raising it: the bound's own message says to run with
        // --dry-run to see the list, so the dry run shows the list, and exits as the sync would.
        //
        // It does still bound an adoption. A directory that exists and carries no marker is exactly
        // what a mistyped repositoryPath produces, which is the case this bound was written for: the
        // path that was meant to be a checkout is a home directory, and every other project under it
        // is what the source does not have. Two gates for that is the point of having one.
        // A dry run of a directory nobody has taken over yet is told what to check as a takeover is: it is one.
        string? overTheBound = null;

        if (options.DryRun)
        {
            overTheBound = plan.OverTheBound(destination, context.Config.Sync.MaxDeleteFraction, adopting: !mine, options.Reader);
        }
        else
        {
            plan.RefuseWhenDeletingTooMuch(destination, context.Config.Sync.MaxDeleteFraction, adopting, options.Reader);
        }

        if (options.DryRun)
        {
            // The same words the refusal uses, because this is where the refusal sends the reader
            // for the whole of it. A stopped takeover told apart from an untouched directory
            // matters most here: the plan below is built from what survived, and a dry run that
            // called it an untouched directory would present that plan as the whole cost.
            if (!mine && !adopting)
            {
                _output.Info(
                    CommandName,
                    Unclaimed(transport, destinationRoot, plan, state, destination.Links, source.History, options));
            }

            // What it would do to the copy's repository, as its plan says what it would do to the files.
            if (history.Asked is { } wouldCarry)
            {
                _output.Info(
                    CommandName,
                    $"{transport.Host}: would make the HEAD of '{destinationRoot}' name this tree's commit, "
                    + ReportText.Commit(wouldCarry.Commit!)
                    + (history.Held.Head is { } now && !string.Equals(now, wouldCarry.Commit, StringComparison.Ordinal)
                        ? $", where it names {ReportText.Commit(now)}{(history.Held.Branch is { } on ? $" on the branch '{on}'" : string.Empty)}"
                        : string.Empty)
                    + (history.Held.Holds ? string.Empty : ", sending what it lacks of it"));
            }

            foreach (var gone in submodules.Gone)
            {
                _output.Info(CommandName, $"{transport.Host}: would remove '{gone}/.git', {RepositoryOfNone}");
            }

            foreach (var (submodule, given, _) in submodules.Placed.Where(each => each.History.Moves is not null))
            {
                _output.Info(CommandName, $"{transport.Host}: would make the HEAD of '{destinationRoot}/{submodule.Path}' name this tree's commit there, {ReportText.Commit(given.Moves!)}");
            }

            return new SyncResult(
                transport.Host.ToString(),
                destinationRoot,
                plan,
                Verified: false,
                created,
                RequiresAdoption: !mine && !adopting && options.Adoptable)
            {
                OverTheBound = overTheBound,
            };
        }

        // Said before it happens, and said whether or not a refusal ever ran. Somebody who reads
        // --adopt in the help and types it on the first run never sees the refusal, and everything
        // that names what taking a directory over costs was inside it.
        if (adopting)
        {
            _output.Warn(CommandName, $"{transport.Host}: adopting '{destinationRoot}', which this harness did not create.");

            foreach (var line in plan.DescribeLoss("these warnings", int.MaxValue, destination.Links))
            {
                _output.Warn(CommandName, $"{transport.Host}:   {line}");
            }

            _output.Warn(CommandName, $"{transport.Host}:   replace  {HarnessLayout.ConfigFileRelative}, with this tree's");
            _output.Warn(CommandName, $"{transport.Host}:   mirror   {HarnessLayout.RunnerActionsDirectoryRelative}, to this tree's actions");

            if (history.Moves is { } moving)
            {
                _output.Warn(
                    CommandName,
                    $"{transport.Host}:   move     its git HEAD, detached, to this tree's commit {ReportText.Commit(moving)}; its branches, tags and commits stay"
                    + (history.MayCutShort ? CutsShort : string.Empty));
            }

            foreach (var (submodule, given, there) in submodules.Placed)
            {
                if (there && given.Moves is { } commit)
                {
                    _output.Warn(
                        CommandName,
                        $"{transport.Host}:   move     the git HEAD of {submodule.Path}, detached, to this tree's commit there {ReportText.Commit(commit)}; its branches, tags and commits stay"
                        + (given.MayCutShort ? CutsShort : string.Empty));
                }
            }

            // Marked as begun before anything is deleted, and marked as finished only once the copy
            // is one. A takeover that stops part way is neither the checkout somebody had nor a copy
            // of this tree, and both of the obvious markings are wrong about it: unmarked, the next
            // run refuses and reports a smaller loss than this one did, because what has gone no
            // longer shows up in a plan; marked complete, the next ordinary build or test — which
            // never carries an adopt list — would quietly delete the rest with nobody asked at all.
            await transport
                .CreateRootAsync(destinationRoot, CopyMark.AdoptionStopped, cancellationToken)
                .ConfigureAwait(false);
        }

        // Marked as begun before the first write or deletion, and as finished only once the copy is verified, as a takeover
        // is: a sync that stops part way - a tree that moved, a connection that dropped - leaves part of one tree and part
        // of another, which a run on what is staged, or a carry, would otherwise take for a copy this tool finished. A copy
        // this sync created was marked so as it was created, one an earlier sync left unfinished still is, and an adoption
        // is marked as one.
        var unfinished = state is CopyState.Created or CopyState.Unfinished;

        // Changed by anything this sync writes into it: a file the plan carries or deletes, a configuration other than
        // the one it holds, which is placed beside the files and is as much the tree, or a HEAD to move or a history to
        // send - a copy whose HEAD names another commit than its files' is no tree a run began with either.
        var changes = !plan.IsUpToDate || placedConfiguration != FileContent.Of(source.Configuration).Content || history.Asked is not null || submodules.Changes;

        if (!adopting && !unfinished && changes)
        {
            await transport.CreateRootAsync(destinationRoot, CopyMark.Unfinished, cancellationToken).ConfigureAwait(false);
            unfinished = true;
        }

        // A tree that moved raises from in here, at the first file found to have moved, and nothing more is deleted than
        // what stood where the tree has the other kind of thing (SyncPlan.Displaced): no index, no verification, no adoption
        // marked finished. What was carried or removed by then stays, and the next sync, planning from what the copy holds -
        // the directories holding nothing among it, a removal cut off left among them (SyncManifest.Hollow) - puts it right, an
        // adoption still asking for --adopt.
        // Before them all go the repositories of submodules the tree no longer has: left, each would keep its directory there,
        // and stand in the way of a file the tree has in its place.
        if (submodules.Gone.Count > 0)
        {
            await transport.RemoveSubmodulesAsync(destinationRoot, submodules.Gone, cancellationToken).ConfigureAwait(false);

            foreach (var gone in submodules.Gone)
            {
                _output.Info(CommandName, $"{transport.Host}: removed {gone}/.git, {RepositoryOfNone}");
            }
        }

        await ApplyAsync(files, admitted, Carrying.Tree, cancellationToken).ConfigureAwait(false);

        // The copy is a git repository because the harness there finds everything through git, and its HEAD names the
        // commit this tree's did, so git answers there as it does here. Done after the transfer, so a copy that failed
        // part way is not left looking complete - and no copy is marked complete before it is verified, below.
        await transport.InitialiseRepositoryAsync(destinationRoot, source.History?.ObjectFormat, cancellationToken).ConfigureAwait(false);

        if (history.Asked is { } asked)
        {
            await CarryHistoryAsync(source, asked, history.Held, transport, destinationRoot, cancellationToken).ConfigureAwait(false);
        }

        // Each a repository of its own there, as here, before the index that records them.
        await CarrySubmodulesAsync(source, submodules, plan, transport, destinationRoot, cancellationToken).ConfigureAwait(false);

        await PlaceConfigurationAsync(source, transport, destinationRoot, cancellationToken).ConfigureAwait(false);

        // The copy's own record of which files are its own: every file this sync carried, and the
        // configuration it placed. Written without staging one, a copy's index named nothing, so a build
        // there fingerprinted no inputs and started every build after the first from clean, and every
        // guard watching the inputs watched nothing. On every sync, so a copy made before this is put
        // right by the next, whatever that one carries. A file written through a link in the copy is
        // outside it, where git cannot hold it; that write was warned of above, and the verification
        // below says the copy does not hold it. A submodule is recorded by its commit, its files by its own index.
        await transport
            .IndexAsync(
                destinationRoot,
                [
                    .. source.Submodules.Own.Where(path => !plan.IsBeyondALink(path)),
                    HarnessLayout.ConfigFileRelative,
                ],
                source.Executable,
                cancellationToken,
                source.Submodules.RecordedIn(string.Empty))
            .ConfigureAwait(false);

        // Throws when the copy does not match, so reaching the next line is what verified means. A copy whose files, read
        // above under the lock this sync holds, are the tree's already was shown to match by that reading: nothing was
        // carried into it since, and every file of it is not read a second time to say so again.
        if (created || !plan.IsUpToDate || submodules.Changes)
        {
            await VerifyAsync(transport, destinationRoot, files, exclusions, Carrying.Tree, cancellationToken)
                .ConfigureAwait(false);
        }

        // Marked finished only once the copy has been shown to be one, which is why this sits after
        // the verification and not before it. A takeover whose verification failed never reaches
        // here, so the mark still says it stopped part way and the next run asks again rather than
        // treating a directory whose content nobody could confirm as this tool's own.
        //
        // Marked with the reading it now holds, and the run that read it - also where nothing else of the copy changed,
        // since what it holds is then this run's reading: a leg that takes the copy afterwards finds there whether another
        // command's sync made it that command's tree in between.
        var reading = source.Read.By(options.Run);

        if (adopting)
        {
            await transport.MarkFinishedAsync(destinationRoot, reading, asking, cancellationToken).ConfigureAwait(false);

            _output.Info(CommandName, $"{transport.Host}: adopted '{destinationRoot}'");
        }
        else if (unfinished || held != reading || from != asking)
        {
            // Marked whenever the tree it is of is to be recorded too: one it took from a tree gone, one naming none, one naming
            // its tree with no machine, as a release before machines were recorded left it, and one the same tree last synced
            // by its other spelling - from Windows, and now from its WSL - so the marker names the system that synced it last.
            await transport.MarkFinishedAsync(destinationRoot, reading, asking, cancellationToken).ConfigureAwait(false);
        }

        return new SyncResult(transport.Host.ToString(), destinationRoot, plan, Verified: true, created);
    }

    /// <summary>
    /// What a sync is to do for the git repository of a copy, weighed from what the tree asks and what the copy's
    /// repository answered, before anything is written there.
    /// </summary>
    /// <param name="Asked">
    /// The history to give the copy - its HEAD to move, objects to send, or both - or <see langword="null"/> where there
    /// is nothing to do: the tree has no commit, or the copy's HEAD names it and holds what is asked.
    /// </param>
    /// <param name="Held">What the copy's repository holds: nothing, where one is yet to be made for it.</param>
    /// <param name="Mismatch">How each repository names its objects, where the two differ and a commit was to be given.</param>
    /// <param name="OnlyTheirs">The commit the copy's HEAD names, where the tree's names none.</param>
    private sealed record HistoryToCarry(
        Git.GitHistoryWanted? Asked,
        Git.GitHistoryHeld Held,
        (string Mine, string Theirs)? Mismatch,
        string? OnlyTheirs)
    {
        /// <summary>The commit the copy's HEAD will be moved to, where it names another or none; nothing where it stays.</summary>
        public string? Moves => Asked is { Commit: { } commit } && !string.Equals(Held.Head, commit, StringComparison.Ordinal) ? commit : null;

        /// <summary>Whether the copy is given a commit it lacks without those behind it, which can leave a whole repository a shallow one.</summary>
        public bool MayCutShort => Asked is { Whole: false } && !Held.Holds;

        public static HistoryToCarry Of(Git.GitHistoryWanted? wanted, Git.GitHistoryHeld? repository)
        {
            var held = repository ?? Git.GitHistoryHeld.Nothing(wanted?.ObjectFormat ?? Git.GitHistoryWanted.DefaultObjectFormat);

            if (wanted?.Commit is not { } commit)
            {
                return new(null, held, null, wanted is null ? null : held.Head);
            }

            if (!string.Equals(held.ObjectFormat, wanted.ObjectFormat, StringComparison.Ordinal))
            {
                return new(null, held, (wanted.ObjectFormat, held.ObjectFormat), null);
            }

            return new(held is { Holds: true, TagsStand: true } && string.Equals(held.Head, commit, StringComparison.Ordinal) ? null : wanted, held, null, null);
        }
    }

    /// <summary>
    /// Makes the HEAD of the copy's repository name the commit the tree's did: sends what the copy lacks of that
    /// commit - and of every commit behind it, where the tree's configuration asks for them - as one pack of git's own,
    /// a piece to a request, and has the copy take it and move its HEAD.
    /// </summary>
    /// <remarks>
    /// A copy's files were always the tree's, and its HEAD never was: one this tool made named no commit, and a clone it
    /// took over named whichever its owner left it at. A step that asked git about HEAD - which commit, what a file held
    /// there - was answered on a host leg for a tree other than the one it was handed, and nothing said so: a consumer's
    /// two legs of one run disagreed over files that were byte for byte the same.
    /// </remarks>
    private async Task CarryHistoryAsync(
        SyncSource source,
        Git.GitHistoryWanted wanted,
        Git.GitHistoryHeld held,
        ISyncTransport transport,
        string destinationRoot,
        CancellationToken cancellationToken)
    {
        Git.GitHistoryPack? pack = null;
        string? leftOut = null;

        if (!held.Holds)
        {
            (pack, leftOut) = await PackLackedAsync(source.Packs!, source.Context.Layout.RepositoryRoot, held, cancellationToken).ConfigureAwait(false);

            await InPiecesAsync(
                    transport,
                    destinationRoot,
                    pack,
                    () => transport.BeginHistoryAsync(destinationRoot, submodule: null, pack.Name, pack.Bytes, (int)SyncServe.LargestBatch, cancellationToken),
                    (offset, piece) => transport.SendHistoryAsync(destinationRoot, pack.Name, offset, piece, cancellationToken),
                    cancellationToken)
                .ConfigureAwait(false);
        }

        var moved = await transport
            .TakeHistoryAsync(destinationRoot, new Git.GitHistoryTaken(wanted, pack?.Name, leftOut), cancellationToken)
            .ConfigureAwait(false);

        SayHeadMoved(transport, destinationRoot, wanted, pack, moved);
    }

    /// <summary>Says what taking a history came to for the repository at <paramref name="destinationRoot"/>: the copy's, or a submodule's in it.</summary>
    private void SayHeadMoved(ISyncTransport transport, string destinationRoot, Git.GitHistoryWanted taken, Git.GitHistoryPack? pack, Git.GitHeadMoved moved)
    {
        var commit = ReportText.Commit(taken.Commit!);
        var held = taken is { Whole: true, OfASubmodule: true, Boundary.Count: > 0 } ? ", all that the clone here holds, which is shallow" : string.Empty;
        var sent = pack is null ? string.Empty : $" ({ReportText.Counted(pack.Bytes, "byte")} of history sent{held})";

        _output.Info(
            CommandName,
            moved.Moved
                ? $"{transport.Host}: the HEAD of '{destinationRoot}' is this tree's, {commit}{sent}"
                : $"{transport.Host}: the HEAD of '{destinationRoot}' was this tree's already, {commit}, and it now holds what is asked behind it{sent}");

        // Said the once it happens: from then on its HEAD is detached, and moving it moves nothing of anybody's.
        if (moved is { Moved: true, From: { } from, Branch: { } branch })
        {
            _output.Warn(
                CommandName,
                $"{transport.Host}: the HEAD of '{destinationRoot}' was on the branch '{branch}', at {ReportText.Commit(from)}, "
                + $"and is now detached at {commit}. The branch, and every commit and tag of that repository, are as they "
                + $"were: 'git checkout {branch}' there goes back to it, and the next sync moves HEAD again.");
        }

        // And the once that happens: a repository that held every commit behind its own is a shallow one from here on.
        if (moved.CutShort is { } cut)
        {
            _output.Warn(CommandName, $"{transport.Host}: {cut}");
        }

        if (taken.Filtered)
        {
            _output.Info(
                CommandName,
                $"{transport.Host}: '{destinationRoot}' has that commit alone, and no history or tag: the clone here was made with a filter and lacks "
                + "objects its history names. 'git fetch --refetch --no-filter' in it here, or a clone without a filter, gives the next sync all of it.");
        }

        if (moved.TagsLeftOut.Count > 0)
        {
            _output.Warn(
                CommandName,
                $"{transport.Host}: '{destinationRoot}' has not the {ReportText.Counted(moved.TagsLeftOut.Count, "tag")} it cannot hold beside the others: {ReportText.Printable(string.Join(", ", moved.TagsLeftOut))}");
        }

        if (moved.LeftAside is { } aside)
        {
            _output.Warn(CommandName, $"{transport.Host}: {aside}");
        }
    }

    /// <summary>What a takeover says of a repository given a commit without those behind it, after what it leaves alone.</summary>
    private const string CutsShort =
        ", and where it lacks the commit before that one, git reads it as a shallow repository from then on, which "
        + "'git fetch --unshallow' there undoes";

    /// <summary>What a repository a sync removes from a copy is, said after its place.</summary>
    private const string RepositoryOfNone = "the repository a sync made there, where this tree has none now";

    /// <summary>
    /// <paramref name="work"/> at <paramref name="host"/>, made again on the one schedule of a host lost under it
    /// (<see cref="HostOutages.StageAsync{T}"/>), as a run's own sync is: what a lost connection had carried is there, and it goes on
    /// from that. Each wait is said; a file the connection was lost within is asked after by its pieces' hashes.
    /// </summary>
    private Task<T> AgainWhereLostAsync<T>(HostOutageStage stage, HostId host, string subject, Func<CancellationToken, Task<T>> work, CancellationToken cancellationToken)
        => HostOutages.StageAsync(
            new HostStage(stage, host, new HostWork(subject), line => _output.Warn(CommandName, $"{host}: {line}"), _ => { })
            {
                MadeAgain = "goes on, once the request lost before has ended on the host",
            },
            work,
            _clock,
            cancellationToken);

    /// <summary>
    /// What a pull or a carry asks a host's copy before a file crosses - its places, its listing, what it holds - asked again where
    /// the host was lost under it, as the files that follow are (<see cref="AgainWhereLostAsync"/>).
    /// </summary>
    private Task<T> QuestionAsync<T>(ISyncTransport transport, Func<CancellationToken, Task<T>> asked, CancellationToken cancellationToken)
        => AgainWhereLostAsync(HostOutageStage.Ask, transport.Host, $"what {transport.Host} says of its copy", asked, cancellationToken);

    /// <summary>What says how much of <paramref name="what"/> has crossed to or from <paramref name="host"/>, while it does.</summary>
    private PiecesCrossed CrossingOf(HostId host, string what) => new(_output, _clock, CommandName, $"{host}: {what}");

    /// <summary>
    /// Reads <paramref name="pack"/> back a piece at a time, each no larger than a batch of files is and given to <paramref name="send"/>
    /// with where it starts - but for the first ones of a pack larger than a piece that <paramref name="begin"/> says are held
    /// there already, each by its hash, since a carrying that lost its connection sent them.
    /// </summary>
    private async Task InPiecesAsync(ISyncTransport transport, string destinationRoot, Git.GitHistoryPack pack, Func<Task<PiecesHeld>> begin, Func<long, byte[], Task> send, CancellationToken cancellationToken)
    {
        try
        {
            using var reading = _fileSystem.OpenRead(pack.File);

            var crossing = CrossingOf(transport.Host, $"the history of '{destinationRoot}'");
            var held = pack.Bytes > SyncServe.LargestBatch ? (await begin().ConfigureAwait(false)).Hashes : [];
            var at = 0;

            // The first piece is what clears whatever an earlier pack left aside; a pack is never empty, holding its
            // header and its checksum where it holds nothing else.
            for (long sent = 0; sent < pack.Bytes;)
            {
                var piece = new byte[(int)Math.Min(SyncServe.LargestBatch, pack.Bytes - sent)];

                await reading.ReadExactlyAsync(piece, cancellationToken).ConfigureAwait(false);

                // The first that is not held as it is begins what is sent: every piece after it follows it.
                if (at < held.Count && string.Equals(held[at], FileContentHash.Of(piece), StringComparison.Ordinal))
                {
                    at++;
                }
                else
                {
                    held = [];
                    await send(sent, piece).ConfigureAwait(false);
                }

                sent += piece.Length;
                crossing.Crossed(sent, pack.Bytes);
            }
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            throw SyncRefusals.Unread($"{transport.Host}: the history packed for '{destinationRoot}' could not be read back from '{pack.File}'", ex);
        }
    }

    /// <inheritdoc/>
    public async Task<SyncExclusions> ExclusionsAsync(HarnessContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);

        return new SyncExclusions(
            context.Config.Sync,
            context.Config.Worktrees.Root,
            await IgnoredPathsAsync(context.Layout.RepositoryRoot, cancellationToken).ConfigureAwait(false));
    }

    /// <inheritdoc/>
    public Task<SyncSource> ReadSourceAsync(string sourceRoot, CancellationToken cancellationToken = default)
        => ReadAsync(sourceRoot, committed: null, cancellationToken);

    /// <inheritdoc/>
    public Task<SyncSource> ReadCommittedSourceAsync(string sourceRoot, CommittedHarness committed, CancellationToken cancellationToken = default)
        => ReadAsync(sourceRoot, committed ?? throw new ArgumentNullException(nameof(committed)), cancellationToken);

    /// <summary>Which of the directories of a tree that hold a <c>.git</c> of their own are no repository a copy is given.</summary>
    /// <param name="Ours">Linked worktrees of the tree's own repository.</param>
    /// <param name="Others">Checkouts of other repositories (<see cref="OtherCheckouts"/>).</param>
    /// <param name="Files">
    /// Those whose <c>.git</c> file no git of the tool's is led by, as isolated work may have written it: their files are the tree's, and
    /// cross as files. Refused instead, one would hold every copy of the tree for as long as it stands there.
    /// </param>
    private sealed record TreesInside(IReadOnlyList<string> Ours, IReadOnlyList<string> Others, IReadOnlyList<string> Files);

    /// <summary>
    /// What each of <paramref name="repositories"/>, directories of the tree at <paramref name="root"/> that hold a <c>.git</c>, is
    /// that a copy is given no repository for. One in which the tree's index tracks a file is carried as ever, and so is one of
    /// another repository that the index records itself, a submodule, or that stands in a repository inside the tree, whose index may.
    /// </summary>
    private Task<TreesInside> TreesInsideAsync(string root, IReadOnlyList<string> repositories, CancellationToken cancellationToken)
        => SyncRefusals.AskedOfTheTreeAsync(
            root,
            async () =>
            {
                var (ours, others, files) = (new List<string>(), new List<string>(), new List<string>());

                if (repositories.Count == 0)
                {
                    return new TreesInside(ours, others, files);
                }

                var pins = _gitClient.Pins;

                // Those no git of the tool's is led by: what each is taken for otherwise is weighed first.
                var refused = new HashSet<string>(StringComparer.Ordinal);

                try
                {
                    var common = NestedRepository.SharedBy((await NestedRepository.AtAsync(_fileSystem, root, cancellationToken).ConfigureAwait(false)).GitDirectory);

                    foreach (var path in repositories)
                    {
                        var whole = Path.Combine(root, path);
                        var nested = await NestedRepository.AtAsync(_fileSystem, whole, cancellationToken).ConfigureAwait(false);

                        if (nested.IsLinkedWorktreeOf(_fileSystem, pins, common))
                        {
                            ours.Add(path);
                            continue;
                        }

                        if (_fileSystem.KindOf(Path.Combine(whole, GitFile.Name)) != PathKind.File)
                        {
                            continue;
                        }

                        if (pins?.Above(whole, _fileSystem).Refused is not null)
                        {
                            refused.Add(path);
                        }

                        if (OtherCheckouts.Is(_fileSystem, pins, root, common, nested))
                        {
                            others.Add(path);
                        }
                        else if (refused.Contains(path))
                        {
                            files.Add(path);
                        }
                    }
                }
                catch (Exception ex) when (KnownCauses.FileFailure(ex))
                {
                    throw SyncRefusals.Unread("which repositories in the tree are worktrees of its own could not be looked at", ex);
                }

                if (ours.Count == 0 && others.Count == 0)
                {
                    return new TreesInside(ours, others, files);
                }

                // An entry at the directory itself is a submodule's; a file below it is this tree's own, whatever stands there.
                // Every entry, in any case: the index may spell the directory otherwise than the disk does.
                var holding = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var recorded = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                foreach (var entry in await _gitClient.ListIndexAsync(root, cancellationToken).ConfigureAwait(false))
                {
                    recorded.Add(entry.Path);

                    for (var at = entry.Path.LastIndexOf('/'); at > 0 && holding.Add(entry.Path[..at]); at = entry.Path.LastIndexOf('/', at - 1))
                    {
                        // Each directory above it once: one already held has those above it held too.
                    }
                }

                var standing = repositories.Except(others).ToHashSet(StringComparer.Ordinal);
                var left = others.Where(path => !holding.Contains(path) && !recorded.Contains(path) && !StandsInOne(path)).ToList();

                files.AddRange(others.Except(left).Where(refused.Contains));

                return new TreesInside([.. ours.Where(path => !holding.Contains(path))], left, files);

                bool StandsInOne(string path)
                {
                    for (var at = path.LastIndexOf('/'); at > 0; at = path.LastIndexOf('/', at - 1))
                    {
                        if (standing.Contains(path[..at]))
                        {
                            return true;
                        }
                    }

                    return false;
                }
            });

    /// <summary>The one reading of a tree a sync carries: its own <see cref="HarnessLayout.DirectoryName"/>, or <paramref name="committed"/>'s where one is given.</summary>
    private async Task<SyncSource> ReadAsync(string sourceRoot, CommittedHarness? committed, CancellationToken cancellationToken)
    {
        // Every sync key - what is excluded, what is never carried, the history, how much a sync may delete - the commit's
        // where one is given, never what the tree's config.json holds by the time the leg starts.
        var context = await _contextLoader.LoadAtAsync(sourceRoot, committed, cancellationToken).ConfigureAwait(false);
        var root = context.Layout.RepositoryRoot;

        // The tree's own configuration, or the main checkout's fallback: both '<root>/.harness-config/config.json' - or the
        // commit's the tree's HEAD named as a leg tool's call began, its copy in the run's own place. Its bytes, read as soon as it is parsed, so the copy
        // is given the configuration the sync decides by, whatever the file holds by the time the copy is made.
        var configuration = await ReadConfigurationAsync(Path.GetDirectoryName(Path.GetDirectoryName(context.ConfigFile))!, cancellationToken).ConfigureAwait(false);

        // Git asked in the tree as it is read for its copies, through the one owner of that ask: git that could not answer is
        // what is in the way of every copy (SyncRefusals.AskedOfTheTreeAsync), never a failure of the command the copy was for.
        var (exclusions, history, changed) = await SyncRefusals.AskedOfTheTreeAsync(
                root,
                async () =>
                {
                    var excluded = await ExclusionsAsync(context, cancellationToken).ConfigureAwait(false);

                    // With the files, so each copy's HEAD is the commit these files were read at, whatever is committed while
                    // the copies are made; and, of the same git, how many of the paths the copies are given it calls changed since.
                    var (status, head) = await _gitClient.ReadStatusAtHeadAsync(root, cancellationToken).ConfigureAwait(false);

                    // Before the tree is read, because it is about this tree and costs nothing.
                    await excluded.RefuseWhenNoLongerIgnoredAsync(_gitClient, root, status, cancellationToken).ConfigureAwait(false);

                    return (
                        excluded,
                        await _gitClient.DescribeHistoryAsync(root, head, context.Config.Sync.WholeHistory, cancellationToken).ConfigureAwait(false),
                        status);
                })
            .ConfigureAwait(false);

        // A rule somebody believes is protecting something, doubted before a deletion rests on it: looked for as the tree
        // is read, so the tree is read once for both. A rooted entry that matches nothing here while the name exists
        // deeper reads, to any reader, as evidence that name is protected.
        var rooted = exclusions.SearchRootedEntries(_fileSystem, root);
        var files = await _manifestBuilder.BuildSettledAsync(root, exclusions.IsWithheldFromTransfer, rooted, cancellationToken).ConfigureAwait(false);

        // Another worktree of this repository inside the tree is a tree of its own, as a build's inputs have it, and so is the
        // checkout of a repository that stands elsewhere: left behind, said, and left alone in a copy that has one of an earlier sync.
        var inside = await TreesInsideAsync(root, files.Repositories, cancellationToken).ConfigureAwait(false);

        if (inside.Ours is [_, ..] linked)
        {
            _output.Info(
                CommandName,
                $"{Named(linked)} left behind: {(linked.Count == 1 ? "a worktree" : "worktrees")} of this repository of "
                + "its own, no part of this tree, and no copy is given another tree of it");
        }

        if (inside.Others is [_, ..] others)
        {
            _output.Info(
                CommandName,
                $"{Named(others)} left behind: {(others.Count == 1 ? "the checkout of a repository that stands" : "checkouts of repositories that stand")} elsewhere, no part of this tree");
        }

        if (inside.Files is [_, ..] plain)
        {
            _output.Warn(
                CommandName,
                $"{Named(plain)} {(plain.Count == 1 ? "crosses" : "cross")} as plain files, without history: the .git file there names a git directory that isolated work of a "
                + "command that still runs may have chosen, so no git is led by it");
            files = files with { Repositories = [.. files.Repositories.Except(plain)] };
        }

        if (inside.Ours.Count + inside.Others.Count > 0)
        {
            exclusions = exclusions.With([.. inside.Ours, .. inside.Others]);
            files = files.Without(exclusions.IsWithheldFromTransfer) with { Repositories = [.. files.Repositories.Where(path => !exclusions.IsWithheldFromTransfer(path))] };
        }

        static string Named(IReadOnlyList<string> paths) => Names.All([.. paths.Select(path => $"'{ReportText.Printable(path)}'")]);

        var repositories = files.Repositories;

        // Listed once, for what it says of each file and of each submodule.
        var index = await SyncRefusals.AskedOfTheTreeAsync(root, () => _gitClient.ListIndexAsync(root, cancellationToken)).ConfigureAwait(false);

        // Whether each file can be run as git itself says it here: by the file's own bit where git trusts it, and by the index
        // where it does not - a tree on Windows, whose script would otherwise reach a Linux host as one nothing there may start -
        // a submodule's by its own.
        var recorded = await SyncRefusals.AskedOfTheTreeAsync(
            root, () => _gitClient.RecordedExecutableAsync(root, index, files.Repositories, cancellationToken)).ConfigureAwait(false);
        var configurationExecutable = recorded is null ? configuration.Executable : recorded.Runs(HarnessLayout.ConfigFileRelative, files.NamesIgnoreCase);

        if (recorded is not null)
        {
            var ignoreCase = files.NamesIgnoreCase;

            files = files.Running(entry => recorded.Runs(entry.Path, ignoreCase));
        }

        // A leg tool's run's copies carry the .harness-config of the commit its call's HEAD named - every file of it a sync carries,
        // an action and each file beside it - read from its copy in the run's own place, by the same rules: each file the
        // commit wrote there and no other (CommittedHarness.WrittenFiles), as the call's own copy is made, never what that
        // copy holds besides by then.
        if (committed is not null)
        {
            var runs = committed.ExecutableFiles;

            files = files.Overlaid((await _manifestBuilder.BuildListedAsync(
                committed.Root,
                committed.WrittenFiles,
                exclusions.IsWithheldFromTransfer,
                cancellationToken).ConfigureAwait(false)).Running(entry => runs.Contains(entry.Path)));
            configurationExecutable = runs.Contains(HarnessLayout.ConfigFileRelative);
        }

        // Each submodule with the files, as the tree's own history is: its HEAD, and what of its files its index holds.
        var submodules = await TreeSubmodules
            .ReadAsync(
                _gitClient,
                _fileSystem,
                _identity,
                root,
                index,
                files,
                repositories,
                exclusions,
                context.Config.Sync.WholeHistory,
                why => _output.Warn(CommandName, why),
                cancellationToken)
            .ConfigureAwait(false);

        files = files with { Kept = [.. submodules.All.Select(submodule => submodule.Path)] };

        foreach (var name in rooted.Report().MatchingNothing)
        {
            _output.Warn(
                CommandName,
                $"sync.neverTransfer names '{name}', which is not in this tree's root though the name "
                + $"does exist deeper in it, so this entry protects nothing. Write "
                + $"'{PathPatterns.AnyDepth}{name}' to cover that name wherever it appears.");
        }

        // Nothing is packed for a tree with no commit; and for one with, only once a copy lacks something of it.
        var packs = history.Commit is null
            ? null
            : new HistoryPacks(_gitClient, _fileSystem, _identity, root, history, why => _output.Warn(CommandName, why));

        return new SyncSource(
            context,
            exclusions,
            files,
            configuration.Contents,
            history,
            packs,
            changed.Count(entry => !exclusions.IsWithheldFromTransfer(entry.Path.Text)),
            configurationExecutable,
            submodules);
    }

    /// <summary>
    /// <paramref name="root"/>'s configuration, its bytes and whether it can be run, which the tree's loading has just parsed: one that went - nothing
    /// there, or a directory in its place - or was written, between the two is a tree that moved while it was read, and one
    /// that is there and could not be read is said with why, as any file of the tree is by its own reading
    /// (<see cref="IManifestBuilder.BuildSettledAsync"/>) - a link at it or on its way, which the loading followed and the
    /// sync never reads through, refuses the copy naming the link, as running again meets it again
    /// (<see cref="SyncRefusals.Unread"/>, <see cref="SyncRefusals.Unmade"/>).
    /// </summary>
    private async Task<SyncFileContent> ReadConfigurationAsync(string root, CancellationToken cancellationToken)
    {
        try
        {
            return await SyncPieces.ReadWholeAsync(_localTransport, root, HarnessLayout.ConfigFileRelative, cancellationToken).ConfigureAwait(false);
        }
        catch (HarnessException ex) when (KnownCauses.Answerable(ex) && (ex.NoFile is NoFileReason.Nothing or NoFileReason.Directory || ex.Changed))
        {
            throw SyncRefusals.MovedAsRead(root, HarnessLayout.ConfigFileRelative, ex.Changed ? "was written" : "went", ex);
        }
        catch (HarnessException ex) when (HarnessExit.Failed(ex.ExitCode))
        {
            throw SyncRefusals.Unread($"'{HarnessLayout.ConfigFileRelative}' could not be read in '{root}'", ex);
        }
    }

    /// <summary>
    /// What a directory that is no tree of its own is carried by: the floor every sync withholds - a repository's own
    /// <c>.git</c>, the harness's own state - and nothing a tree's configuration adds, so a directory named
    /// <c>build</c> in it is carried as any other is.
    /// </summary>
    private static readonly SyncExclusions PlainDirectory = new(new SyncConfig { NeverTransfer = [] }, string.Empty);

    /// <inheritdoc/>
    public async Task<SyncManifest> ReadDirectoryAsync(string root, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);

        // Gone is no empty directory: read as one, every copy made of it would be emptied to match.
        if (!_fileSystem.IsDirectoryOrUnlooked(root))
        {
            throw SyncRefusals.Gone(root);
        }

        var files = await _manifestBuilder.BuildSettledAsync(root, PlainDirectory.IsWithheldFromTransfer, cancellationToken: cancellationToken).ConfigureAwait(false);

        // Git is asked once whether what the files say of it means anything, and only where one says anything.
        return files.Entries.Values.All(entry => entry.Executable is null)
            || await SyncRefusals.AskedOfTheTreeAsync(root, () => _gitClient.TrustsExecutableAsync(root, cancellationToken)).ConfigureAwait(false)
                ? files
                : files.Running(_ => null);
    }

    /// <inheritdoc/>
    public async Task SyncDirectoryAsync(SyncManifest source, ISyncTransport transport, string destinationRoot, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(transport);

        var destination = await transport.ReadManifestAsync(destinationRoot, Withheld(PlainDirectory), cancellationToken).ConfigureAwait(false);
        var plan = SyncPlan.Between(
            source, await TakingAsync(source, destination, transport, destinationRoot, cancellationToken).ConfigureAwait(false), PlainDirectory);

        var carrying = Carrying.Directory(source.Root);

        await ApplyAsync(source, await AdmittedPlan.OfAsync(plan, transport, destinationRoot, cancellationToken).ConfigureAwait(false), carrying, cancellationToken).ConfigureAwait(false);
        await VerifyAsync(transport, destinationRoot, source, PlainDirectory, carrying, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The top of everything git ignores in <paramref name="root"/>, as paths relative to it.
    /// </summary>
    /// <param name="root">The source tree.</param>
    /// <param name="cancellationToken">Stops the listing.</param>
    /// <exception cref="HarnessException">
    /// git could not be asked what it ignores. A refusal rather than an empty list: an empty list
    /// reads as "this repository ignores nothing", and the sync that follows would copy every
    /// ignored file in the tree to the host.
    /// </exception>
    /// <remarks>
    /// <c>--directory</c> so an ignored directory is named once rather than file by file, which is
    /// what keeps this cheap on a tree holding a build directory or a package cache.
    /// </remarks>
    private async Task<IReadOnlyList<string>> IgnoredPathsAsync(string root, CancellationToken cancellationToken)
    {
        var result = await _gitClient
            .RunAsync(
                root,
                ["ls-files", "--others", "--ignored", "--exclude-standard", "--directory", "-z"],
                cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        if (!result.Succeeded)
        {
            throw GitFailure.Of(
                $"What git ignores in '{root}' could not be listed, so a sync cannot tell which files are "
                + $"local to this machine: {result.FailureSentence}", met: result);
        }

        // Each name as git gives it, less the slash that marks a directory. Trimmed as well, a name
        // beginning or ending with a space became one no file has, and the ignored file under it was
        // copied to the host.
        return [.. result.StandardOutput
            .Split('\0', StringSplitOptions.RemoveEmptyEntries)
            .Select(path => path.TrimEnd('/'))
            .Where(path => path.Length > 0)];
    }

    /// <summary>
    /// Puts the <c>config.json</c> the tree was read with into the copy.
    /// </summary>
    /// <remarks>
    /// A leg placed on a host runs DssHarness there, and DssHarness in a directory holding no
    /// <c>.harness-config/config.json</c> refuses as not initialised — so without this the copy is a
    /// tree no leg can run in, and the failure arrives as "the host could not be reached" about a
    /// host that answered. The file is the one the tree was configured from: the synced tree's
    /// own, which for a worktree is that worktree's. Read from the main checkout instead, as it was,
    /// a worktree's remote legs ran with a configuration the worktree did not have. Its bytes as the
    /// tree was read, which the sync decided by: the file as it stands by now could be an edit made
    /// since, half saved.
    /// Written after the transfer and the git initialisation, so a copy that failed part way is
    /// never left looking like one a leg could run in. The rest of the harness's directory crosses
    /// only as far as <see cref="HarnessDirectorySync"/> lets it.
    /// </remarks>
    private static Task PlaceConfigurationAsync(
        SyncSource source,
        ISyncTransport transport,
        string destinationRoot,
        CancellationToken cancellationToken)
        => transport.WriteFileAsync(destinationRoot, HarnessLayout.ConfigFileRelative, source.Configuration, source.ConfigurationExecutable, cancellationToken);

    /// <summary>
    /// The places no read of a pull reaches on each of <paramref name="hosts"/>, as it names them, with whether what its copy's
    /// files say of whether they can be run means anything (<see cref="ISyncTransport.HiddenAsync"/>): its own isolation's, and this machine's
    /// (<see cref="Agents.Isolation.IAgentIsolation.HiddenAsync"/>) where it reaches this machine's files - each by the spellings
    /// the isolation judged it by, read as the place the system opens (<see cref="Agents.Isolation.PlaceSpellings"/>), told
    /// there once for the pull and never spelt again here - handed as the host's kind says (<see cref="HostKinds.HandedTo"/>):
    /// to one that reaches them through its mounts, where each of its mounts reaches them, judged here against those
    /// spellings by the place each mount really opens (<see cref="WindowsMountReach"/>), its mount table asked of it - read
    /// once, and only where one does. Every host is in the answer.
    /// </summary>
    /// <exception cref="HarnessException">
    /// A place this machine's isolation would hide, where a host reaches it, or a host's, is one no reader can tell, or where
    /// a host's mounts reach this machine's places cannot be told (<see cref="HarnessExit.Refused"/>) - this machine's said
    /// with the hosts that reach it; or a host could not answer.
    /// </exception>
    private async Task<IReadOnlyDictionary<HostId, SyncHiddenAnswer>> HiddenOnAsync(IReadOnlyList<HostReport> hosts, CommandTransports transports, HarnessContext context, CancellationToken cancellationToken)
    {
        var reaching = hosts.Select(host => host.Host).Where(host => host.Kind.ReachesThisMachinesFiles()).ToList();
        var here = reaching.Count > 0 ? await HiddenHereAsync(reaching, context, cancellationToken).ConfigureAwait(false) : null;
        var hidden = new Dictionary<HostId, SyncHiddenAnswer>();

        foreach (var host in hosts)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var transport = transports.For(host);
            var copy = CopyOf(context, host);
            IReadOnlyList<IsolatedPath> mounted = [];

            if (here is { Places.Count: > 0 } && host.Host.Kind.ReachesThroughItsMounts())
            {
                var mounts = await QuestionAsync(transport, token => transport.MountsAsync(copy, token), cancellationToken).ConfigureAwait(false);

                mounted = WindowsMountReach.Of(host.Host.ToString(), mounts, here.WholeByShortNames, _fileSystem, _windows);
            }

            hidden[host.Host] = await QuestionAsync(transport, token => transport.HiddenAsync(copy, host.Host.HandedTo(here?.Places ?? [], mounted), token), cancellationToken)
                .ConfigureAwait(false);
        }

        return hidden;
    }

    /// <summary>
    /// The places this machine's isolation hides, by the spellings it judged them by
    /// (<see cref="Agents.Isolation.IAgentIsolation.HiddenAsync"/>), read for the pull from <paramref name="reaching"/>, the hosts
    /// it names that reach this machine's files.
    /// </summary>
    /// <exception cref="HarnessException">
    /// A place among them is one no reader can tell, or one whose spellings cannot all be told
    /// (<see cref="HarnessExit.Refused"/>): no host is pulled from, said with
    /// the hosts whose pull reads this machine's places and why, then the isolation's own words.
    /// </exception>
    private async Task<Agents.Isolation.HiddenSpelt> HiddenHereAsync(IReadOnlyList<HostId> reaching, HarnessContext context, CancellationToken cancellationToken)
    {
        try
        {
            return await _isolation.HiddenAsync(context.Config, context.Layout.MainCheckoutRoot, cancellationToken).ConfigureAwait(false);
        }
        catch (HarnessException ex) when (ex.ExitCode == HarnessExit.Refused)
        {
            var named = string.Join(", ", reaching.Select(host => host.Kind == HostKind.Wsl ? $"{host} (through its mounts of the drives)" : $"{host} (this machine itself)"));

            throw new HarnessException(
                ex.ExitCode,
                $"No host is pulled from: {named} {(reaching.Count == 1 ? "reaches" : "reach")} this machine's files, so this pull reads the places this machine's isolation hides. {ReportText.Sentence(ex.Message)}",
                ex);
        }
    }

    /// <inheritdoc/>
    public async Task<SyncPull> PullAsync(
        ISyncTransport transport,
        string sourceRoot,
        string destinationRoot,
        IReadOnlyList<string> paths,
        IReadOnlyList<IsolatedPath> hidden,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(transport);
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(hidden);
        var plain = SyncPull.RefuseUnplain(paths);

        // The one composition of a pull, from one copy as from every host's (SyncHostsAsync): listed and weighed before any
        // file crosses, then brought back.
        var source = new PullFrom(transport, sourceRoot, hidden);
        var listing = (await ListedForPullsAsync([source], plain, destinationRoot, dryRun: false, cancellationToken).ConfigureAwait(false))[0];

        return await BringBackListedAsync(source, destinationRoot, listing, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>A copy a pull brings files back from: how it is reached, its root there, and the places no read of it reaches.</summary>
    /// <param name="Transport">How the copy is reached.</param>
    /// <param name="SourceRoot">The copy's root on the far side.</param>
    /// <param name="Hidden">The places the isolation hides where the copy is, which no directory named stands in.</param>
    private sealed record PullFrom(ISyncTransport Transport, string SourceRoot, IReadOnlyList<IsolatedPath> Hidden)
    {
        /// <summary>
        /// Whether what the copy's files say of whether they can be run means anything, as the host answered once for the pull:
        /// where not - a mount that shows every file as one that can - each lands as what stands there is, or as a new file is.
        /// </summary>
        public bool SaysWhatRuns { get; init; }

        /// <summary>
        /// What its files land under where they land (<see cref="SyncOptions.PullByHost"/>): the host's kind and name,
        /// <c>ssh/pi</c>, as the configuration names it; <see langword="null"/> where they land at their own paths.
        /// </summary>
        public string? Under { get; init; }

        /// <summary>
        /// Where <paramref name="path"/>, a file of this copy a pull brings back, lands below the root it lands in: under
        /// <see cref="Under"/>, where each host's land apart (<see cref="SyncOptions.PullByHost"/>), else at its own path - the
        /// one owner of a pulled file's landing, which its admission, the walk over where every host's land, its write and the
        /// report all read, each with the one <see cref="Under"/> the pull decided for the host. Nothing reads it back: a
        /// host's own walk, and a refusal of its own files, keep the paths as the host spells them.
        /// </summary>
        /// <param name="path">The file, as the copy lists it or the user named it.</param>
        public string Landed(string path) => Under is null ? path : $"{Under}/{path}";
    }

    /// <summary>
    /// A pull of <paramref name="paths"/> from each of <paramref name="sources"/>, nothing brought yet: one listing a copy,
    /// each directory named listed by the side that holds it, before any file crosses - each file a copy lists admitted
    /// where it lands as the copy names it, a way of names (<see cref="ISyncTransport.AdmitAsync"/>), never as a path a user
    /// wrote, and each file named admitted in its own reading, as written, its names parted as this machine parts a path -
    /// so a name this machine holds in no name is refused before any file crosses, typed or listed - and the files walked as
    /// the file system where they land finds names (<see cref="SyncPlan.SpeltPlaces"/>): each copy's own first, every copy's
    /// before any two copies' together, so two of one copy's own that land as one are said as that copy's, then every
    /// copy's in one walk over where they land - then what they hold together, however many files and however much they
    /// hold, weighed against the room where they land - so a directory one copy does not hold, a file it lists that would
    /// land at another name here, two files of the pull - one copy's or two copies' - that would land as one, a file where a
    /// directory of the pull is, or more than the room there holds together, stops the whole pull while nothing has crossed
    /// from any copy, never part way through filling the disk. The one composition of a pull: from every host a sync pulls
    /// from (<see cref="SyncHostsAsync"/>), and from one copy (<see cref="PullAsync"/>), its one-copy case.
    /// </summary>
    /// <param name="sources">The copies pulled from.</param>
    /// <param name="paths">The paths a pull names, relative to each copy's root, each spelt plainly (<see cref="SyncPull.RefuseUnplain"/>).</param>
    /// <param name="destinationRoot">Where the files land here.</param>
    /// <param name="dryRun">Whether the pull is a dry run, which brings nothing, so weighs no room.</param>
    /// <param name="cancellationToken">Stops the listings.</param>
    /// <returns>Each copy's listing, in the order of <paramref name="sources"/>.</returns>
    /// <exception cref="HarnessException">
    /// A directory named on a copy is not one a pull brings back (<see cref="ListedForPullAsync"/>); a file a copy lists names
    /// a name this machine would take for another, or leaves the tree, where it lands (<see cref="ISyncTransport.AdmitAsync"/>);
    /// two of the files land on one place - one copy's own (<see cref="OneCopysTwice"/>), or two copies'
    /// (<see cref="TwoCopiesTwice"/>); or what they hold together is more than the room free where they land
    /// (<see cref="RefuseWithoutRoomFor"/>).
    /// </exception>
    /// <exception cref="UntoldPathException">Where they land cannot be told past a place (<see cref="RefuseWithoutRoomFor"/>).</exception>
    private async Task<IReadOnlyList<(SyncPull Listed, long Bytes)>> ListedForPullsAsync(
        IReadOnlyList<PullFrom> sources,
        PlainPullPaths paths,
        string destinationRoot,
        bool dryRun,
        CancellationToken cancellationToken)
    {
        var listings = new List<(SyncPull Listed, long Bytes)>(sources.Count);
        var names = PathCase.Nearest(_fileSystem, destinationRoot);

        // Where each copy's files land, listed then named, walked together below once every copy's own walk passed.
        var landed = new List<IReadOnlyList<string>>(sources.Count);

        // The directories --pull names, as each is asked for: a refusal's way out never names one of them again.
        var directoriesNamed = paths.Paths.Where(SyncPull.NamesADirectory).Select(SyncPull.DirectoryNamed).ToHashSet(StringComparer.Ordinal);

        for (var from = 0; from < sources.Count; from++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var source = sources[from];
            var (listed, bytes, named, typed) = await ListedForPullAsync(source.Transport, source.SourceRoot, paths, source.Hidden, cancellationToken).ConfigureAwait(false);

            // Where each host's land under its kind and name, each is one the landing must hold as one name, asked first: on
            // Windows a host 'pi.' would land in 'ssh/pi', so it is refused naming it, before any file crosses.
            if (source.Under is { } under)
            {
                await _localTransport.AdmitAsync(destinationRoot, [under], cancellationToken).ConfigureAwait(false);
            }

            // The names a copy lists are its own, a way of names as a tree's are, so they land read as one: on Windows a Linux
            // host's 'out/a\b.bin' is refused naming 'a\b.bin', never landed over 'out/a/b.bin'.
            var landedNamed = named.Select(source.Landed).ToList();

            await _localTransport.AdmitAsync(destinationRoot, landedNamed, cancellationToken).ConfigureAwait(false);

            // A file the user named lands as written, its names parted as this machine parts a path (PathContainment.Forward:
            // on Windows at either separator), and is admitted so here, before any file crosses: on Windows 'out/a:b.bin' or
            // 'out/a?.bin' is refused naming the name, never left to fail as it is written, after the files before it crossed.
            var landedTyped = typed.Select(source.Landed).ToList();

            await _localTransport.AdmitAsync(destinationRoot, landedTyped, cancellationToken).ConfigureAwait(false);

            // The copy's own files first, as it spells them - listed, then named - so two of its own that land as one are said
            // as its own, whoever else's are walked with them: a host's two spellings of a name, or a path --pull names where
            // the host lists another spelling of it, or a directory below it. Each path --pull names is walked for every copy,
            // so a clash of one with what a copy lists is that copy's own, found here. Each file lands on its own, so a
            // directory on the way to two may be spelt two ways: both land in the one there, as a run's carried do.
            var own = new SyncPlan.SpeltPlaces(await LandingAsync([.. named, .. typed]).ConfigureAwait(false), filesAlone: true);

            foreach (var file in named)
            {
                own.Walk(file, from);
            }

            foreach (var file in typed)
            {
                own.Walk(file, from);
            }

            if (own.Twice is { } ownTwice)
            {
                // Named by --pull where the copy lists none so: who spelt each of its two.
                var listedHere = named.ToHashSet(StringComparer.Ordinal);

                throw OneCopysTwice(
                    source.Transport.Host, destinationRoot, ownTwice, typed.Where(file => !listedHere.Contains(file)).ToHashSet(StringComparer.Ordinal), directoriesNamed);
            }

            landed.Add([.. landedNamed, .. landedTyped]);
            listings.Add((listed, bytes));
        }

        // Every file of the pull lands where names compare as the landing's file system finds them, every copy's in one walk:
        // two hosts' 'out/x.bin' are one file on every system, one brought back over the other, a Linux host's 'out/A.bin' and
        // another's 'out/a.bin' one file on Windows and macOS, and one host's 'out/a' a file where another's 'out/a/b.bin'
        // needs a directory - so such a pull is refused, naming the place and the hosts.
        var landing = new SyncPlan.SpeltPlaces(await LandingAsync([.. landed.SelectMany(files => files)]).ConfigureAwait(false), filesAlone: true);

        for (var from = 0; from < sources.Count; from++)
        {
            foreach (var file in landed[from])
            {
                landing.Walk(file, from);
            }

            if (landing.Twice is { } twice)
            {
                throw TwoCopiesTwice(sources, destinationRoot, twice);
            }
        }

        if (!dryRun && SyncServe.Together(listings.Select(listing => listing.Bytes), PulledFiles) is > 0 and var together)
        {
            RefuseWithoutRoomFor(together, destinationRoot);
        }

        return listings;

        // How the names of some of the pull's files compare where they land: in any case as its file system finds them, and those
        // it takes for one though they differ otherwise, looked at there.
        async Task<StringComparer> LandingAsync(IReadOnlyCollection<string> files)
            => NamesTaken.Comparer(names, await TakenAmongAsync(_localTransport, destinationRoot, files, cancellationToken).ConfigureAwait(false));
    }

    /// <summary>What a refusal of two files landing on one place says of what it changed, the way out after it.</summary>
    private const string NothingBrought = "nothing was brought back, and nothing there was changed; ";

    /// <summary>The tree two spellings of one place would each land in as their own, as the way out said last names it.</summary>
    /// <param name="first">The place, as the one said first spells it.</param>
    /// <param name="second">The place, as the other spells it.</param>
    private static string Apart(string first, string second)
        => "into a tree whose file system " + (NamesTaken.CaseAlone(first, second) ? "heeds case." : "keeps the two apart.");

    /// <summary>
    /// What two spellings of one name are, where they land at <paramref name="destinationRoot"/> as one - in case alone, or
    /// otherwise, by the characters they differ in - and what would come of them: one file over the other, or, where one is a
    /// directory's, two that can never both land (<see cref="NeverBoth(string)"/>). The way out to follow.
    /// </summary>
    /// <param name="destinationRoot">Where the files land.</param>
    /// <param name="first">The place, as the one said first spells it.</param>
    /// <param name="second">The place, as the other spells it.</param>
    /// <param name="fileByDirectory">The place as the file spells it, where the other passes it as a directory (<see cref="SyncPlan.LandingTwice.TwoSpellings.FileByDirectory"/>).</param>
    private static string AsOne(string destinationRoot, string first, string second, string? fileByDirectory)
        => (NamesTaken.CaseAlone(first, second)
                ? $"one name spelt two ways in case alone, and the file system of '{destinationRoot}' finds names in any case, "
                : $"one name spelt two ways - {NamesTaken.Apart(first, second)} - and the file system of '{destinationRoot}' takes the two for one, ")
            + (fileByDirectory is { } file ? NeverBoth(file) : $"so the two would land as one, one over the other: {NothingBrought}");

    /// <summary>What a file where a directory is would be, the way out to follow.</summary>
    private static string NeverBoth(SyncPlan.LandingTwice.InTheWay twice) => NeverBoth(twice.File);

    /// <summary>What <paramref name="file"/>, a file's place that is a directory's too, would be, the way out to follow.</summary>
    private static string NeverBoth(string file)
        => $"so '{file}' would be a file of one and a directory of the other, which can never both land: {NothingBrought}";

    /// <summary>
    /// The refusal of a pull two of whose files from one copy land on one place, as that copy's own walk found them
    /// (<see cref="SyncPlan.SpeltPlaces"/>): two spellings of a name the file system they land on
    /// finds as one - both would land at one place, one over the other - or a file where the other's way has a
    /// directory, which can never both land. Refused before any file of any copy crosses, each of the two said by whoever
    /// spelt it - the copy, which lists it, or <c>--pull</c>, naming it where the copy lists none so, its words first where
    /// the other is the copy's - as its own path, so
    /// the way out names what to change: one spelling kept on the host, the path named as the host spells it or one way, or
    /// a directory named as one - and, beside what may have been done already, where the two are two spellings the copy may
    /// hold both of, one of the two named alone, for <c>--pull</c> may name what the copy holds and no listing asked of it
    /// showed. A file beside a directory in two spellings of one name
    /// is both: said as the spellings they
    /// are, the directory's ending in <c>/</c>, after the whole path <c>--pull</c> names below it, and as two that can never
    /// both land, by that one's way out - a file named as the host spells a directory would be refused again.
    /// </summary>
    /// <param name="host">The host whose copy it is.</param>
    /// <param name="destinationRoot">Where the files land.</param>
    /// <param name="twice">The place, and the copy's two paths on it.</param>
    /// <param name="typedAlone">The paths walked for the copy by the words of <c>--pull</c> alone: named where the copy lists none so.</param>
    /// <param name="directoriesNamed">The directories <c>--pull</c> names (<see cref="SyncPull.DirectoryNamed"/>): a directory named as the host spells it is never the way out.</param>
    private static HarnessException OneCopysTwice(
        HostId host, string destinationRoot, SyncPlan.LandingTwice twice, IReadOnlySet<string> typedAlone, IReadOnlySet<string> directoriesNamed)
    {
        bool Typed(string path) => typedAlone.Contains(path);

        switch (twice)
        {
            case SyncPlan.LandingTwice.TwoSpellings found:
                // The order the two are said in, decided here once, as for a file where a directory is: for who spelt each, and
                // for the characters that tell them apart. What was found keeps the order the two were walked in.
                var walked = (Path: found.FirstPath, Way: found.First, Said: found.FirstSaid, Ends: found.FirstEnds);
                var after = (Path: found.SecondPath, Way: found.Second, Said: found.SecondSaid, Ends: found.SecondEnds);
                var (one, other) = PullSecond(walked.Path, after.Path) ? (after, walked) : (walked, after);
                var apart = Apart(one.Way, other.Way);

                return Refused(
                    $"{Named((one.Path, one.Said), (other.Path, other.Said))}, {AsOne(destinationRoot, one.Way, other.Way, found.FileByDirectory)}"
                    + (found.FileByDirectory is null ? OneWay(one.Path, other.Path, apart)
                        : one.Ends ? OneOfThem(one.Path, other.Path, other.Way, apart)
                        : OneOfThem(other.Path, one.Path, one.Way, apart)));

            case SyncPlan.LandingTwice.InTheWay way:
                var (first, second) = PullSecond(way.File, way.Below) ? (way.Below, way.File) : (way.File, way.Below);

                return Refused($"{Named((first, first), (second, second))}, {NeverBoth(way)}{OneOfThem(way.File, way.Below, way.File, apart: null)}");

            default:
                // One copy's file reached twice - named, and below a directory named - is one file, never two on one place.
                throw new System.Diagnostics.UnreachableException($"One copy's own walk found {twice}, which only two copies' files make.");
        }

        static HarnessException Refused(string said) => new(HarnessExit.Refused, said);

        // Whether the second alone is --pull's own: said first then, as whatever --pull names is.
        bool PullSecond(string firstPath, string secondPath) => !Typed(firstPath) && Typed(secondPath);

        // Who spelt each of the two, --pull's own first.
        string Named((string Path, string Way) one, (string Path, string Way) other)
            => !Typed(one.Path) ? $"{host} gives '{one.Way}' and '{other.Way}'"
                : Typed(other.Path) ? $"--pull names {Whole(one, goesOn: true)} and {Whole(other, goesOn: false)}"
                : $"--pull names {Whole(one, goesOn: true)} where {host} lists '{other.Way}'";

        // What --pull names, whole, then the place where that passes it as a directory.
        static string Whole((string Path, string Way) named, bool goesOn)
            => named.Path == named.Way ? $"'{named.Path}'" : $"'{named.Path}', below '{named.Way}'{(goesOn ? "," : string.Empty)}";

        // What to change where both are files', each spelling a name of one file, the one said first given first.
        string OneWay(string firstPath, string secondPath, string apart)
            => (!Typed(firstPath) ? $"keep one spelling of it on {host}"
                : Typed(secondPath) ? "name it one way"
                : $"name it as {host} spells it, or one of them alone") + $", or pull {apart}";

        // What to change where one is a file and the other passes its place as a directory, in one spelling of it or two:
        // beside what is told of each, the tree that keeps the two apart, where one does - and one of them alone only then, as
        // the host may hold both of two spellings, never both of one: named alone, the one --pull names is refused again. The
        // directory as the host spells it, where --pull names it so already, is no way out: what else the host holds is.
        string OneOfThem(string file, string below, string directory, string? apart)
            => (Typed(file), Typed(below)) switch
            {
                (true, true) => "name one of them",
                (true, false) when directoriesNamed.Contains(directory) => apart is null ? $"name only what {host} holds" : "name one of them alone",
                (true, false) => $"name the directory as {host} spells it, with a '/' at its end{Alone(apart)}",
                (false, true) => $"name only what {host} holds{Alone(apart)}",
                _ => $"keep one of them on {host}",
            }
            + (apart is null ? "." : $", or pull {apart}");

        // One of two spellings named alone, where they are two.
        static string Alone(string? apart) => apart is null ? string.Empty : ", or one of them alone";
    }

    /// <summary>
    /// The refusal of a pull two copies' files of which land on one place, every copy's own walk having passed
    /// (<see cref="OneCopysTwice"/>): alike, or spelt two ways the file system they land on finds
    /// as one - both would land at one place, one over the other - or one copy's file where another's way has a directory, in
    /// one spelling or two,
    /// which can never both land. Refused before any file of any copy crosses, naming the place and the hosts, each path as
    /// the host that gives it spells it, the way out each host's files landing apart (<see cref="ByHost"/>): every path
    /// <c>--pull</c> names was walked for every copy in its own walk first, so what two copies clash on is what they list, or
    /// one file both are asked for alike.
    /// </summary>
    /// <param name="sources">The copies pulled from, as the walk numbers them.</param>
    /// <param name="destinationRoot">Where the files land.</param>
    /// <param name="twice">The place, and the copies whose files land on it.</param>
    private static HarnessException TwoCopiesTwice(IReadOnlyList<PullFrom> sources, string destinationRoot, SyncPlan.LandingTwice twice)
    {
        HostId Host(int from) => sources[from].Transport.Host;

        return new(HarnessExit.Refused, twice switch
        {
            SyncPlan.LandingTwice.Alike alike
                => $"{Host(alike.FirstFrom)} and {Host(alike.SecondFrom)} each give '{alike.Place}', so the two would land as one, one over the other: {NothingBrought}{ByHost}.",
            SyncPlan.LandingTwice.TwoSpellings spelt
                => $"{Host(spelt.FirstFrom)} gives '{spelt.FirstSaid}' and {Host(spelt.SecondFrom)} '{spelt.SecondSaid}', {AsOne(destinationRoot, spelt.First, spelt.Second, spelt.FileByDirectory)}{ByHost}, "
                    + $"or {Apart(spelt.First, spelt.Second)}",
            SyncPlan.LandingTwice.InTheWay way when way.FileFirst
                => $"{Host(way.FileFrom)} gives '{way.File}' and {Host(way.BelowFrom)} '{way.Below}', {NeverBoth(way)}{ByHost}.",
            SyncPlan.LandingTwice.InTheWay way
                => $"{Host(way.BelowFrom)} gives '{way.Below}' and {Host(way.FileFrom)} '{way.File}', {NeverBoth(way)}{ByHost}.",
            _ => throw new System.Diagnostics.UnreachableException($"A landing found {twice}, which is none of its three cases."),
        });
    }

    /// <summary>
    /// The way out of two hosts' files landing on one place: each host's under its kind and name
    /// (<see cref="SyncOptions.PullByHost"/>) - said only where it was not given, for with it no two hosts' files land on one
    /// place: each host's land under its own kind and name, which no other host shares in any case (<see cref="HostId"/>
    /// equality, a configuration's keys refused twice in any case), each admitted as a name the landing holds as written.
    /// </summary>
    private const string ByHost = "pull with --pull-by-host, which lands each host's files under its kind and name";

    /// <summary>
    /// Brings back what a pull listed (<see cref="ListedForPullAsync"/>), whose room was weighed already: each file in turn,
    /// checked as it arrives and again once written, and stopping at the first that does not cross, with what had crossed.
    /// </summary>
    /// <param name="source">The copy: how it is reached, its root there, the places no read of it reaches, and where its files land (<see cref="PullFrom.Landed"/>).</param>
    /// <param name="destinationRoot">The root the files land in.</param>
    /// <param name="listing">What the pull listed, and what it holds.</param>
    /// <param name="cancellationToken">Stops the pull.</param>
    /// <returns>What crossed, and what was left, each by where it lands.</returns>
    private async Task<SyncPull> BringBackListedAsync(
        PullFrom source,
        string destinationRoot,
        (SyncPull Listed, long Bytes) listing,
        CancellationToken cancellationToken)
    {
        var (transport, sourceRoot, hidden) = source;
        var (listed, bytes) = listing;
        var brought = new List<string>();

        if (bytes > 0)
        {
            _output.Info(CommandName, $"{transport.Host}: bringing back {ReportText.Counted(listed.Files.Count, "file")}, {DiskSpace.Size(bytes)} listed, into '{destinationRoot}'");
        }

        // The files read ahead of where they go: as many small ones as a piece holds come with one answer.
        var ahead = new Queue<SyncFilePiece>();

        foreach (var path in listed.Files)
        {
            try
            {
                cancellationToken.ThrowIfCancellationRequested();

                // Checked against the hash the far side took before sending, inside the read, and again once it is written here.
                // Read again where the host was lost under it; a large one goes on from the pieces that lie here already.
                await AgainWhereLostAsync(
                        HostOutageStage.BringBack,
                        transport.Host,
                        $"the read of '{path}' from {transport.Host}",
                        async token =>
                        {
                            if (ahead.Count == 0)
                            {
                                string[] asked = [.. listed.Files.Skip(brought.Count).Take(SyncServe.MostFilesInABatch)];

                                ahead = new(await ToCopyAsync(transport, path, _localTransport, () => transport.PullFilesAsync(sourceRoot, asked, transport.PieceBytes, hidden, token)).ConfigureAwait(false));
                            }

                            await CopyVerifiedAsync(
                                    transport, sourceRoot, path, hidden, _localTransport, destinationRoot, source.Landed(path), transport.PieceBytes, source.SaysWhatRuns, placing: null, token, ahead.Peek())
                                .ConfigureAwait(false);

                            return ahead.Dequeue();
                        },
                        cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (Exception ex) when (StopOf(ex, brought.Count, cancellationToken) is { } stop)
            {
                return new SyncPull(brought, listed.Links) { Stopped = stop, Left = [.. listed.Files.Skip(brought.Count).Select(source.Landed)] };
            }

            brought.Add(source.Landed(path));
        }

        return new SyncPull(brought, listed.Links);
    }

    /// <inheritdoc/>
    public Task BringBackAsync(ISyncTransport transport, string sourceRoot, string sourcePath, string destination, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(transport);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(destination);

        return CopyVerifiedAsync(
            transport,
            sourceRoot,
            sourcePath,
            hidden: null,
            _localTransport,
            Path.GetDirectoryName(destination) ?? throw new ArgumentException($"'{destination}' names no file in a directory.", nameof(destination)),
            Path.GetFileName(destination),
            transport.PieceBytes,
            saysWhatRuns: false,
            placing: null,
            cancellationToken);
    }

    /// <summary>
    /// Refuses a pull of <paramref name="bytes"/> where the file system <paramref name="destinationRoot"/> is on has less
    /// room free, before any file crosses; one whose room cannot be read is let go on, as a write that finds no room
    /// fails by name, and said.
    /// </summary>
    /// <exception cref="HarnessException">
    /// The files listed hold more than the room free there: refused (<see cref="HarnessExit.Refused"/>) before anything is
    /// written, naming both, that nothing was brought back and nothing there changed, and what to do.
    /// </exception>
    /// <exception cref="UntoldPathException">Where the destination leads cannot be told past a place, which is named: never weighed as room that could not be read.</exception>
    private void RefuseWithoutRoomFor(long bytes, string destinationRoot)
    {
        DiskSpace room;

        try
        {
            room = _fileSystem.SpaceAt(destinationRoot);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            _output.Warn(CommandName, $"the room free under '{destinationRoot}' could not be read, so the pull goes on without it weighed: {ex.Message.TrimEnd('.')}");
            return;
        }

        if (bytes > room.FreeBytes)
        {
            // Weighed before anything is written: a refusal of the pull, never a failure of what it wrote.
            throw new HarnessException(
                HarnessExit.Refused,
                $"the files a pull names hold {DiskSpace.Size(bytes)}, and '{destinationRoot}' has {room.Describe()}: nothing was brought back, and "
                + "nothing there was changed; make room there, or name less.");
        }
    }

    /// <summary>
    /// How a pull that stopped for <paramref name="failure"/> says so, or <see langword="null"/> for anything else: an
    /// interruption before anything crossed, which leaves nothing to account for, a defect of this tool, and a place the
    /// harness cannot look into, which ends the command 13 naming the place. A file a transport could not read it answers in
    /// the code the read gives it (nothing there, a directory, a link on the way or a hidden place refused as what stands in
    /// the pull's way, <see cref="SyncRefusals.Unmade"/>, and so is one that changed while it was read,
    /// <see cref="SyncRefusals.ChangedAsRead"/>), and one that is there and could not be read, written or removed is the
    /// machine's failure (<see cref="HarnessException.Unmeasured"/>), here and on every host, ended in its code
    /// (<see cref="EndOf"/>, 3) as it is wherever else a command meets one: each arrives as a
    /// <see cref="HarnessException"/>, so nothing else is a file's.
    /// </summary>
    private static KnownCauses.PartWayOf? StopOf(Exception failure, int brought, CancellationToken cancellationToken)
        => failure switch
        {
            HarnessException refused when KnownCauses.Answerable(refused) => EndOf(refused),
            OperationCanceledException when cancellationToken.IsCancellationRequested && brought > 0
                => new KnownCauses.PartWayOf(HarnessExit.Cancelled, "it was interrupted."),
            _ => null,
        };

    /// <summary>
    /// What a command that writes or reads hosts' copies ends with where <paramref name="raised"/> ended a host's work - its
    /// sync, its carry, its pull, and what each asks of every host before the first is written or read: the one reading of it,
    /// whichever the work was and whichever request met it. Its code and words are what it means
    /// (<see cref="KnownCauses.MeaningAmong"/>) - a host lost, unavailable (15) or its work begun and not finished (21), a
    /// refusal of what stood in the copy's way (13), a stop (130), a file of the harness's own (16), each in its own - and a
    /// place the walk could not see past among it is carried on the answer (<see cref="KnownCauses.PartWayOf.Outcome"/>).
    /// Two ends mean something else to a command than to a run's leg. The machine's failure
    /// (<see cref="HarnessException.Unmeasured"/>) - a file of the tree or of a copy that could not be read, written or
    /// removed, here or at a host's agent, whose 16 is that failure as its 3 is (<see cref="LegExit.UnmeasuredAtAHost"/>) -
    /// ends it in that failure's own code (3): read as a command that failed, nothing told it from a sync that could never
    /// work. And a tree that moved while it was read (<see cref="SyncRefusals.MovedAsRead"/>), which no command failing
    /// made, refuses the copy (13), naming where it moved: a run's leg on it says its own verdict, <c>inputs-moved</c> (3),
    /// which is the leg's to tell and never this command's.
    /// </summary>
    /// <param name="raised">What ended the host's work: no defect of this tool's.</param>
    private static KnownCauses.PartWayOf EndOf(Exception raised)
    {
        var meaning = KnownCauses.MeaningAmong(raised);

        return KnownCauses.PartWay(raised, KnownCauses.FirstEnd(raised) switch
        {
            HarnessException { Unmeasured: true } => LegExit.InputsMoved,
            HarnessException { ExitCode: LegExit.InputsMoved } => HarnessExit.Refused,
            _ => meaning.ExitCode,
        }) with { Why = meaning.Message };
    }

    /// <summary>
    /// What a pull of <paramref name="paths"/> brings back, nothing brought yet: each file named, its names parted as this
    /// machine parts a path, and every file
    /// below each directory named, as the side that holds it lists them - each once, in the order asked for.
    /// </summary>
    /// <param name="transport">How the copy is reached.</param>
    /// <param name="sourceRoot">The copy's root on the far side.</param>
    /// <param name="paths">The paths a pull names, relative to the copy's root, each spelt plainly (<see cref="SyncPull.RefuseUnplain"/>).</param>
    /// <param name="hidden">The places the isolation hides, which no directory named stands in.</param>
    /// <param name="cancellationToken">Stops the listing.</param>
    /// <returns>
    /// What it brings back; how many bytes the files of the directories named hold together, each file once; those files,
    /// as the copy listed them - its own names, never a path the pull was given; and the files named, their names parted as
    /// this machine parts a path (<see cref="PathContainment.Forward"/>), each once.
    /// </returns>
    /// <exception cref="HarnessException">
    /// A directory named is not a directory, stands in a hidden place, or holds no file: refused as what stands in the pull's
    /// way (<see cref="SyncRefusals.Unmade"/>).
    /// </exception>
    private async Task<(SyncPull Listed, long Bytes, IReadOnlyList<string> Named, IReadOnlyList<string> Typed)> ListedForPullAsync(
        ISyncTransport transport,
        string sourceRoot,
        PlainPullPaths paths,
        IReadOnlyList<IsolatedPath> hidden,
        CancellationToken cancellationToken)
    {
        var files = new List<string>();
        var named = new List<string>();
        var typed = new List<string>();
        var links = new List<string>();
        var sizes = new Dictionary<string, long>(StringComparer.Ordinal);

        foreach (var path in paths.Paths)
        {
            // A file named is asked for, and lands, by its names parted as this machine parts a path
            // (PathContainment.Forward): on Windows 'out\x.bin' is 'out/x.bin', one file however it was named, brought back
            // once.
            if (!SyncPull.NamesADirectory(path))
            {
                var file = PathContainment.Forward(path);

                files.Add(file);
                typed.Add(file);
                continue;
            }

            // Either of this machine's separators, the whole way along (PathContainment.Forward): a shell on Windows
            // completes every part of a path with a backslash, and a host that is not Windows read 'out\deep' as one name,
            // of a directory that is not there; on Linux and macOS a '\' is a character of a name, as their shells spell it.
            // Never the whole copy, nor a '.', '..' or empty name: every path was spelt plainly before any copy was asked
            // (SyncPull.RefuseUnplain, whose PlainPullPaths alone this takes).
            var directory = SyncPull.DirectoryNamed(path);

            cancellationToken.ThrowIfCancellationRequested();

            var listing = await QuestionAsync(transport, token => transport.ListFilesAsync(sourceRoot, directory, hidden, token), cancellationToken).ConfigureAwait(false);

            // Said, and refused as what stands in the pull's way (SyncRefusals.Unmade): a directory of kept outputs that holds
            // none is not what whoever named it expects, and a pull that brought nothing and passed would say it had.
            if (listing.Files.Count == 0)
            {
                throw SyncRefusals.Unmade(
                    $"'{directory}/' holds no file in '{sourceRoot}' on {transport.Host}"
                    + (listing.Links.Count > 0 ? $", only {ReportText.Counted(listing.Links.Count, "link")}, which are never followed" : string.Empty)
                    + ": nothing to bring back from it.");
            }

            files.AddRange(listing.Files.Select(file => file.Path));
            named.AddRange(listing.Files.Select(file => file.Path));
            links.AddRange(listing.Links);

            foreach (var file in listing.Files)
            {
                sizes[file.Path] = file.Length;
            }
        }

        return (
            new SyncPull([.. files.Distinct(StringComparer.Ordinal)], [.. links.Distinct(StringComparer.Ordinal)]),
            SyncServe.Together(sizes.Values, PulledFiles),
            [.. named.Distinct(StringComparer.Ordinal)],
            [.. typed.Distinct(StringComparer.Ordinal)]);
    }

    /// <summary>What the bytes a pull lists are, as a refusal of their sum names them (<see cref="SyncServe.Together"/>).</summary>
    private const string PulledFiles = "the files a pull names";

    /// <summary>
    /// Every file one run kept, relative to the tree root, across every action and every leg.
    /// </summary>
    /// <param name="layout">Resolved paths for this repository.</param>
    /// <param name="runId">The run whose artifacts to find.</param>
    /// <remarks>
    /// Found by walking the actions directory for an <c>artifacts/&lt;run id&gt;</c>, at whatever depth the author
    /// grouped the action to, each directory once (<see cref="Walk.Visit"/>), on a stack of the walk's own: no depth of
    /// grouping is too deep. Links are not followed: one leaving the tree would carry files the tree does not contain to
    /// another machine, and with none followed no walk of a tree goes round.
    /// </remarks>
    /// <exception cref="HarnessException">
    /// A directory on the way, or one holding what the run kept, could not be listed here: named, the machine's failure
    /// (<see cref="SyncRefusals.Unread"/>), as a kept file that could not be read is.
    /// </exception>
    private IReadOnlyList<string> ArtifactsOf(HarnessLayout layout, string runId)
    {
        var actions = layout.RunnerActionsDirectory;

        // The directory being listed, which a failure names.
        var at = actions;
        var found = new List<string>();

        try
        {
            // An actions directory that could not be looked at is walked, and raises what kept it: a run's artifacts are never
            // said to be none where they may be there.
            if (!_fileSystem.IsDirectoryOrUnlooked(actions))
            {
                return [];
            }

            foreach (var action in Walk.Visit(Groups(actions), directory => directory, Groups, comparer: StringComparer.Ordinal))
            {
                at = Path.Combine(action, HarnessLayout.ActionArtifactsDirectoryName, runId);
                found.AddRange(Runners.KeptOutputs.Under(_fileSystem, layout.RepositoryRoot, at));
            }
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            throw SyncRefusals.Unread(
                $"'{ReportText.Printable(ManifestBuilder.Relative(layout.RepositoryRoot, at))}' could not be listed for what run '{runId}' kept", ex);
        }

        return [.. found.Order(StringComparer.Ordinal)];

        // The directories below one that may be actions or hold them. Neither of the two directories an action owns holds
        // actions, and no action may be called either name. The artifacts one holds runs, and walking it would treat each
        // run directory as an action; the build one holds the working space of runs in flight and of any that was killed
        // before it could clear its own, which is a whole build tree to enumerate for something that cannot be in it.
        List<string> Groups(string directory)
        {
            at = directory;

            return [.. _fileSystem
                .EnumerateDirectories(directory)
                .Where(child => !LinkPaths.IsLink(_fileSystem, child, _platform.PathComparison) && !Runners.ActionPath.Reserved(Path.GetFileName(child)))];
        }
    }

    /// <summary>
    /// Writes each of <paramref name="paths"/> into the copy at the same relative place, verified
    /// where it lands before it is put in place.
    /// </summary>
    /// <param name="transport">How the copy is reached.</param>
    /// <param name="sourceRoot">This tree's root.</param>
    /// <param name="destinationRoot">The copy's root on the far side.</param>
    /// <param name="paths">What to carry, relative to the tree root.</param>
    /// <param name="asked">What the carry asked of the copies, which this copy's answer of what it holds is told to.</param>
    /// <param name="cancellationToken">Stops the transfer.</param>
    /// <returns>How many of them were there already, holding the same, so were left as they are; every other landed.</returns>
    /// <remarks>
    /// <para>
    /// What the copy holds of them is asked once, before anything is written: a file an earlier carry of the run left there
    /// holding the same is left, neither sent nor counted as this carry's, so a later carry stopped part way takes back only
    /// what it wrote (<see cref="TakeBackAsync"/>) and never a file that stood there before it. Which of them hold what the run
    /// kept is told by content, each kept file that has one there hashed here before anything is written, so a carry that
    /// stops says of each what was told of it - alike, holding something else, or never compared, where the carry ended first
    /// or the kept file could not be read here - never by how many of the run's names stand there. One that ends before the
    /// copy has said what it holds leaves it untold, and the command's end names every file of the run there (<see cref="SayUntold"/>).
    /// </para>
    /// <para>
    /// While it is under way the command's hard stop is told what the copy may hold of this carry's (<see cref="LeftByAHardStop"/>):
    /// each file from the request that can put it in place until it is seen removed, or that request is proved to have put
    /// nothing there - and, beside any such file, each file of the run that stood there and was not written over, with what
    /// was told of it. A second interrupt ends the process with nothing more taken back, the removals among what it ends, and
    /// what it leaves is said first.
    /// </para>
    /// The same relative place, which is what makes a consuming step's path work unchanged on the
    /// far side: the run and the leg that produced it are already in it. Verified as a pull is
    /// (<see cref="CopyVerifiedAsync"/>) — an artefact carried host to host is evidence that something built
    /// there runs here, and evidence nobody checked is not evidence.
    /// </remarks>
    private async Task<int> CarryAsync(
        ISyncTransport transport,
        string sourceRoot,
        string destinationRoot,
        IReadOnlyList<string> paths,
        CarryQuestions asked,
        CancellationToken cancellationToken)
    {
        var held = await asked.HeldAsync(transport.Host, () => QuestionAsync(transport, token => transport.ReadHeldAsync(destinationRoot, paths, token), cancellationToken)).ConfigureAwait(false);

        var stood = held.ToDictionary(entry => entry.Path, StringComparer.Ordinal);

        // Asked once of the tree carried from, as a tree is and never as a copy: a linked worktree's '.git' is a file, which the
        // door to a copy's git refuses, and what its files say means as much as its repository's say of a main checkout.
        var saysWhatRuns = await SyncRefusals.AskedOfTheTreeAsync(
            sourceRoot, () => _gitClient.TrustsExecutableAsync(sourceRoot, cancellationToken)).ConfigureAwait(false);
        var landed = new List<string>();
        ExceptionDispatchInfo? unread = null;
        string? placing = null;

        // Whether a try of the file being placed ended with nothing told of whether it was: no later try's end takes that back.
        var untold = false;

        // Read from the thread that ends the process too: what was told of each file that stood there, and each place this
        // carry's files went to - whether one may be there just now, or was seen removed.
        var told = new ConcurrentDictionary<string, StoodAs>(StringComparer.Ordinal);
        var there = new ConcurrentDictionary<string, bool>(StringComparer.Ordinal);
        using var left = LeftByAHardStop.Told(() => PartLeft(transport.Host, destinationRoot, Standing()));

        try
        {
            // Past one that cannot be read here every other is still told; a stop ends the telling, and leaves the rest untold.
            foreach (var path in paths.Where(stood.ContainsKey))
            {
                cancellationToken.ThrowIfCancellationRequested();

                try
                {
                    // A piece of no bytes, whose whole file is hashed as it is read through and never held.
                    var kept = await ReadToCopyAsync(_localTransport, sourceRoot, path, 0, 0, hidden: null, transport, cancellationToken).ConfigureAwait(false);

                    told[path] = kept.Whole != stood[path].Identity ? StoodAs.Altered
                        : SyncEntry.RunsOtherwise(saysWhatRuns ? kept.Executable : null, stood[path].Executable) ? StoodAs.RunsOtherwise
                        : StoodAs.Kept;
                }
                catch (HarnessException ex) when (KnownCauses.Answerable(ex))
                {
                    unread ??= ExceptionDispatchInfo.Capture(ex);
                }
            }

            unread?.Throw();

            foreach (var path in paths.Where(path => Told(path) != StoodAs.Kept))
            {
                cancellationToken.ThrowIfCancellationRequested();

                // Counted as one that may be there before the one request that can put it in place: an answer that never came
                // leaves untold whether it did, and what has to be taken back is all the copy may hold.
                await AgainWhereLostAsync(
                        HostOutageStage.Sync,
                        transport.Host,
                        $"the carrying of '{path}' to {transport.Host}",
                        async token =>
                        {
                            try
                            {
                                await CopyVerifiedAsync(
                                        _localTransport, sourceRoot, path, hidden: null, transport, destinationRoot, path, transport.PieceBytes, saysWhatRuns, () => there[placing = path] = true, token)
                                    .ConfigureAwait(false);
                            }
                            catch (Exception ended)
                            {
                                untold |= placing is not null && !SyncPieces.PutNothing(ended);
                                throw;
                            }

                            return true;
                        },
                        cancellationToken)
                    .ConfigureAwait(false);
                landed.Add(path);
                placing = null;
                untold = false;
            }
        }
        catch (Exception raised)
        {
            if (placing is not null && !untold && SyncPieces.PutNothing(raised))
            {
                there.TryRemove(placing, out _);
                placing = null;
            }

            await TakeBackAsync(
                    transport,
                    destinationRoot,
                    landed,
                    placing,
                    placing is not null && stood.ContainsKey(placing),
                    Standing().Others,
                    paths.Count,
                    path => there[path] = false,
                    cancellationToken)
                .ConfigureAwait(false);
            throw;
        }

        return told.Values.Count(stoodAs => stoodAs == StoodAs.Kept);

        StoodAs Told(string path) => told.GetValueOrDefault(path, StoodAs.NotCompared);

        // What is there of the run just now, in the run's order: each file of this carry's that may be there, and each that
        // stood there before it and it did not write over, with what was told of what it holds - nothing, where the carry
        // ended before it was compared, or the kept file could not be read here. Asked from any thread: each place is read once.
        (IReadOnlyList<string> Mine, IReadOnlyList<(string Path, StoodAs Told)> Others) Standing()
        {
            var mine = new List<string>();
            var others = new List<(string Path, StoodAs Told)>();

            foreach (var path in paths)
            {
                if (there.TryGetValue(path, out var maybe))
                {
                    if (maybe)
                    {
                        mine.Add(path);
                    }
                }
                else if (stood.ContainsKey(path))
                {
                    others.Add((path, Told(path)));
                }
            }

            return (mine, others);
        }
    }

    /// <summary>
    /// The questions a carry asks each host's copy before it writes any file of the run there - whether it is one to carry
    /// into, which names it takes for one, whether it can hold each, what it holds of them - and which copies it asked
    /// anything that have not yet said what they hold of the run: the one record the command's end names them by
    /// (<see cref="SayUntold"/>).
    /// </summary>
    /// <param name="paths">The run's files, relative to the tree root; none where the command carries nothing.</param>
    /// <param name="dryRun">Whether nothing would be carried.</param>
    private sealed class CarryQuestions(IReadOnlyList<string> paths, bool dryRun)
    {
        private readonly List<HostId> _asked = [];
        private readonly HashSet<HostId> _seen = [];
        private readonly HashSet<HostId> _told = [];

        /// <summary>The run's files, relative to the tree root.</summary>
        public IReadOnlyList<string> Paths => paths;

        /// <summary>Whether nothing would be carried.</summary>
        public bool DryRun => dryRun;

        /// <summary>Each copy asked anything that has not said what it holds of the run, in the order each was first asked.</summary>
        public IEnumerable<HostId> Untold => _asked.Where(host => !_told.Contains(host));

        /// <summary>What <paramref name="ask"/> answers, a question asked of <paramref name="host"/>'s copy, counted as asked before it is.</summary>
        /// <typeparam name="T">What the question answers.</typeparam>
        /// <param name="host">The host asked.</param>
        /// <param name="ask">Asks it.</param>
        public Task<T> AskAsync<T>(HostId host, Func<Task<T>> ask)
        {
            if (_seen.Add(host))
            {
                _asked.Add(host);
            }

            return ask();
        }

        /// <summary>
        /// What <paramref name="host"/>'s copy is, as <paramref name="ask"/> looks at it: one its host answered is not there
        /// holds nothing of the run, so it is told, and never named as one whose files of it are untold.
        /// </summary>
        /// <param name="host">The host asked.</param>
        /// <param name="ask">Looks at its copy.</param>
        public async Task<SyncInspectAnswer> LookedAtAsync(HostId host, Func<Task<SyncInspectAnswer>> ask)
        {
            var found = await AskAsync(host, ask).ConfigureAwait(false);

            if (!found.Exists)
            {
                _told.Add(host);
            }

            return found;
        }

        /// <summary>What <paramref name="host"/>'s copy holds of the run, as <paramref name="ask"/> answers it: once answered, the copy is told.</summary>
        /// <typeparam name="T">What the question answers.</typeparam>
        /// <param name="host">The host asked.</param>
        /// <param name="ask">Asks it.</param>
        public async Task<T> HeldAsync<T>(HostId host, Func<Task<T>> ask)
        {
            var held = await AskAsync(host, ask).ConfigureAwait(false);

            _told.Add(host);

            return held;
        }
    }

    /// <summary>
    /// Names, at the one end of the command, every file of the run at each copy the carry asked anything that had not yet said
    /// what it holds of them (<see cref="CarryQuestions.Untold"/>), once each, in the order the copies were first asked:
    /// whichever question ended the carry, that copy's or another's, or whatever came between them - the holds on the copies, a
    /// stop before a copy's files were written - an earlier carry's files may stand there, altered since or not. A refusal,
    /// which says itself that nothing was changed, and a dry run, which carries nothing, name none.
    /// </summary>
    /// <param name="asked">What the carry asked of the copies; nothing where the command carries nothing.</param>
    /// <param name="ended">What ended the command.</param>
    private void SayUntold(CarryQuestions asked, Exception ended)
    {
        if (asked.DryRun || !(KnownCauses.MeaningAmong(ended).Defect || EndOf(ended).ExitCode != HarnessExit.Refused))
        {
            return;
        }

        foreach (var host in asked.Untold)
        {
            _output.Warn(
                CommandName,
                $"{host}: the carry stopped before it had written a file, and before the copy had said what it holds of that run's "
                + $"{ReportText.Counted(asked.Paths.Count, "file")}, so what stands there of them is untold and a step reading them may measure something else "
                + $"than was kept. {WayOut}: {string.Join(", ", asked.Paths)}");
        }
    }

    /// <summary>What to do about a run's files on a copy a carry stopped at, as a sentence the files follow.</summary>
    private const string WayOut = "Carry the run again, or remove them before running anything that reads them";

    /// <summary>
    /// What a carry ended where it stands leaves on a copy (<see cref="LeftByAHardStop"/>): a clause naming each of
    /// its own it may have put there, and beside them each file of the run that stood there before it, with the way out;
    /// nothing where none of its own is.
    /// </summary>
    private static IEnumerable<string> PartLeft(
        HostId host, string destinationRoot, (IReadOnlyList<string> Mine, IReadOnlyList<(string Path, StoodAs Told)> Others) standing)
        => standing.Mine.Count == 0
            ? []
            : [$"{host} may hold in '{destinationRoot}' part of the run's artifacts, which a step reading them would measure less by - carry the run again, "
                + $"or remove them before running anything that reads them: {string.Join(", ", standing.Mine)}{BesideThem(standing.Others)}"];

    /// <summary>
    /// The files of a run that stood on a copy before a carry of it and were left, each with what was told of it: one that was
    /// told to hold something else than the run kept said so, and one never compared said so, never left to read as alike.
    /// </summary>
    private static string Left(IReadOnlyList<(string Path, StoodAs Told)> stood)
        => string.Join(", ", stood.Select(file => file.Told switch
        {
            StoodAs.Altered => $"{file.Path} (holding something else than the run kept)",
            StoodAs.RunsOtherwise => $"{file.Path} (holding what the run kept, and otherwise in whether it can be run)",
            StoodAs.NotCompared => $"{file.Path} (not compared with what the run kept)",
            _ => file.Path,
        }));

    /// <summary>Those files (<see cref="Left"/>) as they follow a list of a carry's own; nothing where none stood there.</summary>
    private static string BesideThem(IReadOnlyList<(string Path, StoodAs Told)> stood)
        => stood.Count == 0 ? string.Empty : $" - and, standing there before this carry and left: {Left(stood)}";

    /// <summary>What was told, by content, of a file of a run that stood on a copy before a carry of that run.</summary>
    private enum StoodAs
    {
        /// <summary>It was never compared with the file the run kept: the carry ended first, or the kept file could not be read here.</summary>
        NotCompared,

        /// <summary>It holds what the run kept.</summary>
        Kept,

        /// <summary>It holds something else than the run kept.</summary>
        Altered,

        /// <summary>It holds what the run kept, and one of the two can be run and the other cannot (<see cref="SyncEntry.RunsOtherwise"/>).</summary>
        RunsOtherwise,
    }

    /// <summary>
    /// Copies <paramref name="path"/> from one tree to another through their transports, read back where it lands before it
    /// is put in place: the one way a file goes between two trees reached through transports, whichever way it goes - a copy
    /// between two trees on this machine is <see cref="VerifiedFileCopy"/>'s, which proves its copy before putting it in
    /// place. A file that arrived intact and landed truncated is still not the artefact somebody is about to run - an
    /// artefact taken host to host is evidence that something built there runs here, and evidence nobody checked is not
    /// evidence.
    /// </summary>
    /// <param name="from">How the tree it is read from is reached.</param>
    /// <param name="fromRoot">That tree's root.</param>
    /// <param name="fromPath">The file, relative to that root.</param>
    /// <param name="hidden">The places a pull's read never reaches, or null for a read that follows no link.</param>
    /// <param name="to">How the tree it is written to is reached.</param>
    /// <param name="toRoot">That tree's root.</param>
    /// <param name="path">Where it lands, relative to that root: where a sync or a pull carries it, the path it had.</param>
    /// <param name="pieceBytes">The most bytes of it held at once: the far side's piece (<see cref="ISyncTransport.PieceBytes"/>).</param>
    /// <param name="saysWhatRuns">
    /// Whether what it says of whether it can be run where it is read means anything (<see cref="SyncHiddenAnswer.KeepsExecutable"/>),
    /// so it lands so; where not, nothing is said of it - as of a log brought back, which nothing runs.
    /// </param>
    /// <param name="placing">
    /// Told just before the one request that can put it in place - the whole write, or the placing of its pieces; null where
    /// nobody counts it. Whether a request that ended otherwise than well put it there is <see cref="SyncPieces.PutNothing"/>'s.
    /// </param>
    /// <param name="cancellationToken">Stops the copy.</param>
    /// <param name="read">Its first piece, where it was read already; null where it is read here.</param>
    /// <exception cref="HarnessException">
    /// It changed while it was read, refused (<see cref="SyncRefusals.ChangedAsRead"/>); or it is there and could not be read,
    /// the machine's failure (<see cref="SyncRefusals.Unread"/>, 3); or it arrived or landed otherwise than
    /// it was sent (<see cref="SyncServe.ArrivedOtherwise"/>), the connection's where a host's agent met it; or a host
    /// answered it in a shape this build cannot read (<see cref="SyncServe.DifferentBuilds"/>) - never a command's failure.
    /// </exception>
    /// <remarks>
    /// A file of any size: one a piece holds crosses whole in one request, carrying the hash taken of it, which the side it
    /// lands on checks it against as it arrives and again as it reads back where it landed, before it is put in place
    /// (<see cref="ISyncTransport.WriteFileAsync"/>), no byte of it carried back; one larger crosses a piece at a time
    /// (<see cref="SyncPieces.SendAsync"/>) and is put in place only once what landed reads back, there, as what was read -
    /// so no side ever holds it whole.
    /// </remarks>
    private async Task CopyVerifiedAsync(
        ISyncTransport from,
        string fromRoot,
        string fromPath,
        IReadOnlyList<IsolatedPath>? hidden,
        ISyncTransport to,
        string toRoot,
        string path,
        int pieceBytes,
        bool saysWhatRuns,
        Action? placing,
        CancellationToken cancellationToken,
        SyncFilePiece? read = null)
    {
        var first = read ?? await ReadAsync(0, cancellationToken).ConfigureAwait(false);
        var expected = first.Whole;
        var executable = saysWhatRuns ? first.Executable : null;

        if (!first.IsWholeFile)
        {
            await SyncPieces.SendAsync(
                    first,
                    ReadAsync,
                    (count, token) => ToCopyAsync(from, fromPath, to, () => from.HashPiecesAsync(fromRoot, fromPath, pieceBytes, count, hidden, token)),
                    to,
                    toRoot,
                    path,
                    changed: () => SyncRefusals.ChangedAsRead(
                        $"'{fromPath}' changed on {from.Host} while it was read a piece at a time to be copied to {to.Host}: it was "
                        + $"{expected.Content}, {ReportText.Counted(expected.Length, "byte")}, as its first piece was read. Nothing "
                        + "was put in its place."),
                    warn: message => _output.Warn(CommandName, message),
                    executable,
                    placing,
                    cancellationToken,
                    CrossingOf(from.Host == HostId.Local ? to.Host : from.Host, path))
                .ConfigureAwait(false);

            return;
        }

        // Proved where it lands, as it arrives and as it reads back there, before it is put in place (WriteFileAsync): a file
        // that did not land as it was sent is what arrived otherwise, never a command's failure.
        placing?.Invoke();
        await to.WriteFileAsync(toRoot, path, first.Bytes, executable, cancellationToken).ConfigureAwait(false);

        Task<SyncFilePiece> ReadAsync(long offset, CancellationToken token)
            => ReadToCopyAsync(from, fromRoot, fromPath, offset, pieceBytes, hidden, to, token);
    }

    /// <summary>
    /// A piece of a file read to be copied to <paramref name="to"/> (<see cref="SyncPieces.ReadAsync"/>). One that is there and
    /// cannot be read on its side is the machine's failure (<see cref="SyncRefusals.Unread"/>), as a file of the tree a sync
    /// carries is (<see cref="CarriedAsync"/>); a host's agent that met one answers so already (<see cref="RemoteSyncTransport"/>).
    /// </summary>
    private static Task<SyncFilePiece> ReadToCopyAsync(
        ISyncTransport from,
        string fromRoot,
        string fromPath,
        long offset,
        int count,
        IReadOnlyList<IsolatedPath>? hidden,
        ISyncTransport to,
        CancellationToken cancellationToken)
        => ToCopyAsync(from, fromPath, to, () => SyncPieces.ReadAsync(from, fromRoot, fromPath, offset, count, hidden, cancellationToken));

    /// <summary>What <paramref name="read"/> reads of <paramref name="from"/> to be copied to <paramref name="to"/>, its failures said as <see cref="ReadToCopyAsync"/> says.</summary>
    private static async Task<T> ToCopyAsync<T>(ISyncTransport from, string fromPath, ISyncTransport to, Func<Task<T>> read)
    {
        try
        {
            return await read().ConfigureAwait(false);
        }
        catch (HarnessException ex) when (HarnessExit.Failed(ex.ExitCode) && !ex.Unmeasured)
        {
            throw SyncRefusals.Unread($"'{ReportText.Printable(fromPath)}' could not be read on {from.Host} to be copied to {to.Host}", ex);
        }
    }

    /// <summary>
    /// Removes what a carry had already written, and what it may have, after that carry stopped part way, and says what of the
    /// run is there then: nothing, only where nothing is.
    /// </summary>
    /// <param name="transport">How the copy is reached.</param>
    /// <param name="destinationRoot">The copy's root on the far side.</param>
    /// <param name="landed">What was put in place there, relative to the tree root.</param>
    /// <param name="placing">
    /// The file that was being put in place as the carry stopped, where nothing says whether it was: asked removed with the
    /// rest - a file that is not there is nothing to remove - and named as one that may be there where its removal failed;
    /// null where none was.
    /// </param>
    /// <param name="replacing">
    /// Whether a file of the run stood where <paramref name="placing"/> goes before the carry: one is there then, whether or
    /// not this carry's took its place, so where its removal was not served it is named as there, which of the two it holds untold.
    /// </param>
    /// <param name="stood">
    /// What stood there of the run before the carry, and it did not write over: left, and named - one that was told to hold
    /// something else than the run kept said so, and one that was never compared said so too, never left to read as one told
    /// alike: a run none of whose names is gone may not be there as kept.
    /// </param>
    /// <param name="all">How many files the run kept.</param>
    /// <param name="removed">Told each file seen removed, as it is.</param>
    /// <param name="cancellationToken">The command's stop, under the one rule of a clean-up after a stop (<see cref="SyncPieces.CleanUpUnder"/>).</param>
    /// <remarks>
    /// A run's artifacts are read by naming a path, and a directory holding two thirds of what the
    /// producer kept is the same path holding fewer files: the step that reads it measures less
    /// than was built and passes, and nothing anywhere says which of the two happened. The carry
    /// therefore lands whole or not at all. It stops loudly on this side either way; taking the
    /// part back is what stops it being quiet on the other.
    /// <para>
    /// Never stopped by the stop that ended the carry. The removal exists because the transfer stopped,
    /// and stopping it by the same Ctrl-C is exactly the case that would leave the partial set in place.
    /// They are asked in as few requests as their paths fill (<see cref="SyncServe.DeletedTogether"/>).
    /// A stop that comes while it waits for the host ends the wait, as a host that did not answer a
    /// removal ends the removals: each next one would wait for the host again, so every file of that request it had not
    /// answered and every one after it are named as stayed - a host lost under the carry is waited for once,
    /// never once a file (<see cref="SyncPieces.Unanswered"/>). A file is said to be there only where its removal was not asked,
    /// or what it ended with proves it was not made (<see cref="SyncPieces.RemovedNothing"/>); one whose removal may have been
    /// made - its answer lost, or read here no more - is said to be one that may have been removed.
    /// </para>
    /// </remarks>
    private async Task TakeBackAsync(
        ISyncTransport transport,
        string destinationRoot,
        IReadOnlyList<string> landed,
        string? placing,
        bool replacing,
        IReadOnlyList<(string Path, StoodAs Told)> stood,
        int all,
        Action<string> removed,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<string> written = placing is null ? landed : [.. landed, placing];

        var altered = stood.Any(file => file.Told is StoodAs.Altered or StoodAs.RunsOtherwise);

        // Nothing of this carry's to take back, and either nothing of the run is there or every file of it is, each told to
        // hold what was kept.
        if (written.Count == 0 && (stood.Count == 0 || (stood.Count == all && stood.All(file => file.Told == StoodAs.Kept))))
        {
            return;
        }

        var stop = SyncPieces.CleanUpUnder(cancellationToken);
        var stayed = new List<string>();
        string? unasked = null;

        // The files whose removal the host may have made, nothing heard here telling whether it did.
        var maybeRemoved = new HashSet<string>(StringComparer.Ordinal);

        // How many files a request asks at most: every one, until a request ends at one of them; then as many as it had served,
        // twice that after each served whole. So a host that ends at file after file is asked for each once more at most,
        // never for all that are left each time.
        var most = int.MaxValue;

        for (var asked = 0; asked < written.Count;)
        {
            var files = SyncServe.DeletedTogether(written, asked, transport.PieceBytes, most);
            var told = 0;

            try
            {
                await transport.DeleteFilesAsync(destinationRoot, files, Answered, stop).ConfigureAwait(false);
                asked += files.Count;
                most = most > int.MaxValue / 2 ? int.MaxValue : most * 2;
            }
            catch (Exception exception) when (SyncPieces.Unanswered(exception, stop) is { } why)
            {
                var untold = asked + told;

                Untold(exception, files.Skip(told));
                stayed.AddRange(written.Skip(untold));

                // A clause inside the line: the host's words in it end with no stop of their own.
                var ended = why.TrimEnd().TrimEnd('.');

                unasked = (files.Count - told) switch
                {
                    // Every file of the request was answered, so what its end says is only of those after it, where there are any.
                    0 when untold == written.Count => null,
                    0 => $" (the end of the request for the files before '{written[untold]}' {ended}, so neither it nor any after it was asked)",
                    1 => $" (the removal of '{files[told]}' {ended}, so none after it was asked)",
                    var rest => $" (the removal of '{files[told]}' and the {ReportText.Counted(rest - 1, "file")} after it {ended}, so none after them was asked)",
                };
                break;
            }
            catch (Exception exception) when (KnownCauses.FileFailure(exception) || KnownCauses.Answerable(exception))
            {
                Untold(exception, files.Skip(told));

                if (told == files.Count || SyncPieces.RemovedNothing(exception))
                {
                    // Every one was answered before it ended; or it was refused whole, the copy's place held by its removal:
                    // none of the rest was made, and none of it is asked again.
                    stayed.AddRange(files.Skip(told));
                    asked += files.Count;
                }
                else
                {
                    // Ended at one file, by a defect there or an answer read no more: that one stays untold, and each after it
                    // is asked again, a file already gone being nothing to remove.
                    stayed.Add(files[told]);
                    asked += told + 1;
                    most = Math.Max(1, told);
                }
            }

            void Answered(FileDeletion file)
            {
                told++;
                maybeRemoved.Remove(file.Path);

                if (file.Refused is null)
                {
                    removed(file.Path);
                }
                else
                {
                    stayed.Add(file.Path);
                }
            }
        }

        if (stayed.Count == 0)
        {
            var takenBack = $"the {ReportText.Counted(landed.Count, "file")} it had already written were taken back";
            var maybe = $"'{placing}', which may have been put in place before it stopped, was";

            _output.Warn(
                CommandName,
                $"{transport.Host}: the carry stopped "
                + (written.Count == 0 ? "before it had written a file"
                    : "part way, so " + (placing is null ? takenBack : landed.Count == 0 ? $"{maybe} taken back" : $"{takenBack}, and {maybe} too"))
                + (stood.Count == 0 ? ". That run has nothing there."
                    : $". {stood.Count} of that run's {ReportText.Counted(all, "file")} stood there before this carry and were left, so its artifacts are "
                        + (altered ? "not there as they were kept and a step reading them would measure something else"
                            : stood.Count == all ? "not told to be there as they were kept and a step reading them may measure something else"
                            : "there in part and a step reading them would measure less than was kept")
                        + $". {WayOut}: {Left(stood)}"));

            return;
        }

        // Said, not swallowed. This is the one outcome where a later step can read a run's
        // artifacts and be measuring less than the producer kept, so the files are named.
        _output.Warn(
            CommandName,
            $"{transport.Host}: the carry stopped part way and {stayed.Count} of the "
            + $"{ReportText.Counted(written.Count, "file")} it had written{(placing is null ? string.Empty : ", or may have,")} "
            + $"{(maybeRemoved.Count == 0 ? "could not be" : "may not have been")} taken back{unasked}, so that run's "
            + $"artifacts {(stayed.Any(IsThere) ? "are" : "may be")} there in part and a step reading them would measure less than was "
            + $"kept. Remove them before running anything that reads them: {string.Join(", ", stayed.Select(Stayed))}{BesideThem(stood)}");

        void Untold(Exception ended, IEnumerable<string> paths)
        {
            if (!SyncPieces.RemovedNothing(ended))
            {
                maybeRemoved.UnionWith(paths);
            }
        }

        // Whether a file not seen removed certainly stands there: it was put there, or one stood in its place, and no removal
        // of it may have been made.
        bool IsThere(string path) => !maybeRemoved.Contains(path) && (path != placing || replacing);

        // A file not seen removed, with what is not known of the one that was being put in place and of each whose removal may
        // have been made.
        string Stayed(string path) => (path == placing, maybeRemoved.Contains(path)) switch
        {
            (true, _) when !replacing => $"{path} (which may not be there)",
            (true, true) => $"{path} (which may have been removed, and else holds what stood there before or what was carried)",
            (true, false) => $"{path} (which is there, holding what stood there before or what was carried)",
            (false, true) => $"{path} (which may have been removed)",
            _ => path,
        };
    }

    /// <summary>
    /// The hosts among <paramref name="hosts"/> that hold no copy this harness made, each with why, and the copy each holds,
    /// as it was looked at; nothing is written.
    /// </summary>
    /// <param name="hosts">Every host this run would reach.</param>
    /// <param name="transports">The command's transports.</param>
    /// <param name="context">The tree carried from, and the configuration, for where each host keeps its copy of that tree.</param>
    /// <param name="asked">What the carry asks of the copies, and what is to be carried, relative to the tree root.</param>
    /// <param name="cancellationToken">Stops the questions.</param>
    /// <remarks>
    /// The same gate an ordinary sync passes through, asked for a carry as well. Without it a carry
    /// is the one write to a host that skips it: it would create the whole path under a mistyped
    /// repositoryPath and report success, and it would leave the directory it made unmarked, so the
    /// next ordinary sync refuses as "a directory the harness did not create" a directory this tool
    /// made itself minutes earlier.
    /// </remarks>
    private async Task<(IReadOnlyList<string> Refused, IReadOnlyList<CarriedInto> Copies)> CopiesToCarryIntoAsync(
        IReadOnlyList<Hosts.HostReport> hosts,
        CommandTransports transports,
        HarnessContext context,
        CarryQuestions asked,
        CancellationToken cancellationToken)
    {
        var refused = new List<string>();
        var copies = new List<CarriedInto>(hosts.Count);

        foreach (var host in hosts)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var destination = CopyOf(context, host);

            var transport = transports.For(host);
            var found = await asked.LookedAtAsync(host.Host, () => QuestionAsync(transport, token => transport.InspectAsync(destination, cancellationToken: token), cancellationToken)).ConfigureAwait(false);

            copies.Add(new(transport, destination, found.NamesIgnoreCase));

            var why = !found.Exists
                ? "is not there"
                : PartMade(found.Mark) is { } partMade
                    ? found.Mark == CopyMark.Unfinished ? $"{partMade}: sync it, then carry" : partMade
                    : StateOf(found.Mark) == CopyState.Harness ? null : "exists and the harness did not create it";

            if (why is not null)
            {
                refused.Add($"{host.Host}: '{destination}' {why}");
            }
        }

        return (refused, copies);
    }

    /// <summary>A host's copy a run's artifacts are carried into, as it was looked at.</summary>
    /// <param name="Transport">How it is reached.</param>
    /// <param name="Destination">Its root there.</param>
    /// <param name="NamesIgnoreCase">Whether it finds names in any case (<see cref="SyncInspectAnswer.NamesIgnoreCase"/>).</param>
    private sealed record CarriedInto(ISyncTransport Transport, string Destination, bool NamesIgnoreCase);

    /// <summary>
    /// Asks each of <paramref name="copies"/> whether it can hold every path of <paramref name="carrying"/> as the run kept it,
    /// before anything of the run is written on any host. Asked of copies this command holds, or a dry run found free: the
    /// look at which names a copy takes for one (<see cref="ISyncTransport.TakenForOneAsync"/>) makes a directory in it, and
    /// removes it, which no run working there is to meet.
    /// </summary>
    /// <param name="copies">Every host's copy (<see cref="CopiesToCarryIntoAsync"/>).</param>
    /// <param name="carrying">What is to be carried, relative to the tree root.</param>
    /// <param name="asked">What the carry asks of the copies.</param>
    /// <param name="cancellationToken">Stops the questions.</param>
    /// <exception cref="HarnessException">
    /// <paramref name="carrying"/> spells one place two ways one copy finds as one - in case alone
    /// where it finds names in any case (<see cref="SyncInspectAnswer.NamesIgnoreCase"/>), or otherwise where it takes the two
    /// names for one (<see cref="ISyncTransport.TakenForOneAsync"/>): refused as a tree that does is
    /// (<see cref="SpeltTwice"/>), by the one rule of paths landing on one place (<see cref="SyncPlan.SpeltPlaces"/>) -
    /// two files, where one would land over the other and the copy hold fewer files than the
    /// run kept, or a file and a directory, which can never both be there. Two spellings of a directory on the way to files that
    /// are each a place of their own are no such place: every file is carried, and found there by the name the run kept it under.
    /// Or the machine of one refuses a path of <paramref name="carrying"/> where it would land
    /// (<see cref="ISyncTransport.AdmitAsync"/>): a name it takes for another - on Windows a Linux tree's <c>a\b.txt</c>, which
    /// would land over <c>a/b.txt</c>, or climb by its <c>..</c> parts to a file of the copy's own - refused naming it.
    /// </exception>
    private async Task AdmitCarriedAsync(
        IReadOnlyList<CarriedInto> copies, IReadOnlyList<string> carrying, CarryQuestions asked, CancellationToken cancellationToken)
    {
        // Each host's copy by how its own file system compares the names, as a sync's plan is made.
        foreach (var (transport, destination, ignoresCase) in copies)
        {
            var copy = SyncManifest.Uncreated(destination, ignoresCase) with
            {
                Taken = await asked.AskAsync(transport.Host, () => TakenAmongAsync(transport, destination, carrying, cancellationToken)).ConfigureAwait(false),
            };

            var places = new SyncPlan.SpeltPlaces(copy.Names, filesAlone: true);

            foreach (var path in carrying)
            {
                places.Walk(path);
            }

            if (places.SpeltTwice is { } twice)
            {
                throw SpeltTwice(transport, destination, twice, kept: true);
            }
        }

        // One request a host, whatever the run kept: the names are this tree's, and each host's machine says whether it holds each
        // as itself, as a sync's plan and a pull's files are asked.
        foreach (var (transport, destination, _) in copies)
        {
            await asked.AskAsync(
                    transport.Host,
                    async () =>
                    {
                        await transport.AdmitAsync(destination, carrying, cancellationToken).ConfigureAwait(false);
                        return true;
                    })
                .ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Looks at the copy to write into: whether it is there and one the harness made - one that is not there is made by the
    /// sync once its plan passes the gate every plan carried passes (<see cref="AdmittedPlan.OfAsync"/>), never before, and said made -
    /// or, by a dry run, that it would be - there alone.
    /// </summary>
    /// <returns>What was found there; for a copy not there, how names compare where it is to be made.</returns>
    private async Task<(CopyState State, string? Configuration, Git.GitHistoryHeld? Repository, CopyReading? Reading, bool NamesIgnoreCase, CopiedFrom? From)> PrepareCopyAsync(
        ISyncTransport transport,
        string destinationRoot,
        Git.GitHistoryWanted? wanted,
        CancellationToken cancellationToken)
    {
        // Both halves in one question. Asked separately they are two round trips over ssh for
        // something the far side answers in one, and the directory can change between them — so the
        // mark that decides whether this may delete could be describing a directory other than the
        // one that was found to exist.
        var found = await transport.InspectAsync(destinationRoot, wanted, cancellationToken).ConfigureAwait(false);

        if (!found.Exists)
        {
            return (CopyState.Created, null, null, null, found.NamesIgnoreCase, null);
        }

        return (StateOf(found.Mark), found.Configuration, found.Repository, found.Reading, false, found.From);
    }

    /// <summary>
    /// Refuses a sync into another tree's copy, as its marker says (<see cref="HostCopyRecord.Marked"/>), naming that tree and
    /// the setting that keeps this tree a copy of its own; and says where the copy becomes this tree's - one naming no tree,
    /// or one of a tree seen to be gone - or, on a dry run, would.
    /// </summary>
    /// <exception cref="HarnessException">The copy is another tree's that is not seen to be gone: refused, nothing changed.</exception>
    private void SayWhoseCopy(HarnessContext context, ISyncTransport transport, string destinationRoot, MarkedCopy marked, CopiedFrom asking, bool dryRun)
    {
        var becomes = dryRun ? "would make" : "makes";

        switch (marked)
        {
            case { Standing: MarkedStanding.Unnamed }:
                _output.Info(
                    CommandName,
                    $"{transport.Host}: '{destinationRoot}' names no tree it is a copy of, as a release before trees were recorded "
                    + $"left it, so this sync {becomes} it the copy of '{asking.Tree}'");
                return;

            case { Standing: MarkedStanding.TakenOver, Other: { } gone }:
                _output.Info(
                    CommandName,
                    $"{transport.Host}: '{destinationRoot}' is the copy of the tree at '{gone.Tree}', which is gone, so this sync "
                    + $"{becomes} it the copy of '{asking.Tree}'");
                return;

            case { Standing: MarkedStanding.Held, Other: { } other }:
                var why = other.Look switch
                {
                    { MachineUntold: true } => $"{ReportText.Sentence(other.Look.Why)} So that tree is not told to be this one, and synced from "
                        + "both, each would replace the tree the other put there.",
                    { OfAnotherMachine: true } or { Presence: TreePresence.There } => "synced from both, each would replace the tree the other put there.",
                    { SpeltForAnotherSystem: true } => "that tree is spelt for another system, and no mount of this one's tells which tree it "
                        + "is here - a checkout used from Windows and from its WSL is told by WSL's mount of its drive - so it is not told to be "
                        + "this one, and synced from both, each would replace the tree the other put there.",
                    _ => $"whether that tree is gone cannot be told: {ReportText.Sentence(other.Look.Why)} A copy is taken over only from a "
                        + "tree seen to be gone.",
                };

                throw new HarnessException(
                    HarnessExit.Refused,
                    $"{transport.Host}: '{destinationRoot}' is the copy of the tree at '{other.Tree}'"
                    + (other.Look is { OfAnotherMachine: true, MachineUntold: false } ? " on another machine" : string.Empty)
                    + $", as its marker says, and this sync is of '{asking.Tree}': {why} {Secrets.HostSecretsStore.RepositoryPathKey} "
                    + $"in this tree's item for {transport.Host}"
                    + (context.HostItems.Of(transport.Host).File is { } item ? $", '{item}'," : string.Empty)
                    + " keeps a copy of its own for it. Nothing was changed.");
        }
    }

    /// <summary>
    /// Why a copy whose marker says <paramref name="mark"/> holds no tree a run began with - a takeover or a sync of it began
    /// and did not finish - or <see langword="null"/> where it may hold one. One answer for a carry, which writes into no
    /// such copy, and for a run on what is staged, which tests none.
    /// </summary>
    /// <param name="mark">What the copy's marker says.</param>
    internal static string? PartMade(CopyMark mark) => mark switch
    {
        CopyMark.AdoptionStopped => "was being taken over and the run stopped before it finished, so it is neither the "
            + "checkout it was nor a copy of this tree",
        CopyMark.Unfinished => "is a copy whose sync began and did not finish, so it holds part of one tree and part of another",
        _ => null,
    };

    /// <summary>What a copy's marker says about whose directory it is.</summary>
    /// <param name="mark">What the far side recorded there.</param>
    private static CopyState StateOf(CopyMark mark) => mark switch
    {
        CopyMark.Complete => CopyState.Harness,
        CopyMark.AdoptionStopped => CopyState.Interrupted,
        CopyMark.Unfinished => CopyState.Unfinished,
        _ => CopyState.Unclaimed,
    };

    /// <summary>
    /// Why a directory the harness did not make is refused, and what taking it over would cost.
    /// </summary>
    /// <remarks>
    /// A sync deletes whatever the source does not have, so a checkout somebody made by hand may hold
    /// work nothing here knows about. What survives is named exactly, and it is narrower than it
    /// looks: <c>.git</c> and so every commit, branch and tag there - though its HEAD is moved to this tree's commit,
    /// which is said with what else is replaced - this tool's own state in its directory — though
    /// the <c>config.json</c> there is replaced with this tree's and its actions are made to match
    /// this tree's, keeping each action's own build and artifacts — the worktrees root, and
    /// whatever <c>sync.neverTransfer</c> names. What git ignores is read from <em>this</em>
    /// tree, by listing the ignored files that exist here — so a build directory that exists only on
    /// the host is ignored by nothing this side can see, and is counted among the deletions like any
    /// other file. It appears in the list below, which is why the list is the thing to read.
    /// </remarks>
    private static string Unclaimed(
        ISyncTransport transport,
        string destinationRoot,
        SyncPlan plan,
        CopyState state,
        IReadOnlyList<string> links,
        Git.GitHistoryWanted? history,
        SyncOptions options)
    {
        // An interrupted takeover is worse than an untouched directory, and the difference has to be
        // said: the list below is built from what is there now, and what an earlier run already
        // removed is not in it and cannot be.
        var opening = state == CopyState.Interrupted
            ? $"'{destinationRoot}' on {transport.Host} was being taken over and the run stopped before "
                + "it finished, so it is neither the checkout it was nor a copy of this tree. What that "
                + "run had already removed is gone and is not in the list below."
            : $"'{destinationRoot}' on {transport.Host} exists and the harness did not create it, "
                + "so sync will not write into it on its own.";

        var take = $"'--adopt \"{transport.Host}\"'";

        var configuration = $"Taking it over also replaces {HarnessLayout.ConfigFileRelative} "
            + $"there with this tree's, and makes {HarnessLayout.RunnerActionsDirectoryRelative} there match this tree's, action by action."
            + (history is { Commit: { } mine }
                ? $" Where it is a git repository, its HEAD is moved, detached, to this tree's commit, {ReportText.Commit(mine)}, "
                    + "so that git answers about HEAD there as it does here; no branch, tag or commit of it is changed"
                    + (history.Whole ? "." : CutsShort + ".")
                : string.Empty);

        var survives = $"Its .git and every commit, branch and tag in it, the harness's own state in {HarnessLayout.DirectoryName} "
            + "- connection data, secrets, runner values, locks, runs, and each action's own build and "
            + "artifacts - the worktrees root and whatever sync.neverTransfer names are left alone. Nothing else "
            + "is: a directory that only that host has, a build tree among them, is ignored by nothing "
            + "this tree can see and is deleted like any other file. A link there is never followed "
            + "and never deleted, so nothing behind one is in this list — but a file this tree has "
            + "under a linked directory is written where that link points, outside the directory "
            + "named here. Name anything that should stay in sync.neverTransfer first.";

        // Which verb is true depends on whether a takeover was ever begun, exactly as the opening
        // does. Told that finishing is all that is left, somebody looking for a checkout nothing has
        // touched goes hunting for the run that started on it.
        var (verb, cost) = state == CopyState.Interrupted
            ? ("Finishing it", "would remove nothing further")
            : ("Taking it over", "would remove nothing that is there");

        // A copy that cannot be adopted - a leg's own, on this machine or kept in a host's copy - says what a person can do
        // instead: on this machine, move it or run the leg without a copy of its own; on a host, where a sweep always works
        // in one, move it.
        if (!options.Adoptable)
        {
            var remedy = transport.Host.Kind == Hosts.HostKind.Local
                ? "It is a directory on this machine: move it away, or run the leg with --in-place. Nothing was changed."
                : $"It is where a leg's own copy is kept on {transport.Host}: move it away there. Nothing was changed.";

            return plan.Overwrites.Count == 0 && plan.Deletes.Count == 0 && links.Count == 0
                ? $"{opening} {remedy}"
                : $"{opening} {remedy} It holds:\n  "
                    + string.Join("\n  ", plan.DescribeLoss($"'{destinationRoot}' on {transport.Host}", links: links));
        }

        if (plan.Overwrites.Count == 0 && plan.Deletes.Count == 0 && links.Count == 0)
        {
            return $"{opening} {verb} is {take}, and {cost}. "
                + $"{configuration} Nothing has been changed by this run.";
        }

        var counted = $"{ReportText.Counted(plan.Overwrites.Count, "file")} would be "
            + $"overwritten and {plan.Deletes.Count.ToString(CultureInfo.InvariantCulture)} deleted there";

        return $"{opening} {verb} is {take}, and {counted}:\n  "
            + string.Join("\n  ", plan.DescribeLoss(SyncPlan.DryRunList, links: links))
            + $"\n{configuration} {survives} Run with '--dry-run' to see all of it. Nothing has been "
            + "changed by this run.";
    }

    /// <summary>
    /// How a sync speaks of what it carries, where a file of it moved since it was read or its copy does not hold it
    /// once written: a tree into its copy, or a directory that is no tree of its own.
    /// </summary>
    /// <param name="Read">What was read, as the middle of a sentence names it.</param>
    /// <param name="Made">What the copy can no longer be made.</param>
    /// <param name="PartMade">What becomes of the copy left part made.</param>
    /// <param name="Settle">What to let settle before running again.</param>
    /// <param name="Matched">What the copy is to match once the sync has written it.</param>
    private sealed record Carrying(string Read, string Made, string PartMade, string Settle, string Matched)
    {
        /// <summary>A tree, whose copy is marked unfinished until a sync finishes it.</summary>
        public static Carrying Tree { get; } = new(
            "the tree",
            "the tree that was read",
            "It is left part made, and marked so: nothing runs against it until a sync finishes it.",
            "the tree",
            "this tree");

        /// <summary>The directory at <paramref name="root"/>, whose copy carries no mark of its own.</summary>
        public static Carrying Directory(string root)
            => new($"'{root}'", "what was read", "It is left part made, until it is synced again.", "it", $"what was read of '{root}'");
    }

    /// <summary>
    /// Carries <paramref name="admitted"/>'s plan, which has passed the gate every plan carried passes - the one way to an
    /// admitted plan (<see cref="AdmittedPlan.OfAsync"/>) - into the copy it was admitted for, through the transport that
    /// admitted it: the directories the copy spells otherwise than the tree, the two found there as one, renamed to the tree's spelling
    /// first (<see cref="SyncPlan.Respelt"/>, each said), then what stands where the tree has the other kind of thing
    /// (<see cref="SyncPlan.Displaced"/>, <see cref="SyncPlan.Cleared"/>), then its writes, in batches, then the rest of its
    /// deletions (<see cref="SyncPlan.DeletedAfterTheWrites"/>) - the order the plan names its paths in
    /// (<see cref="SyncPlan.Named"/>).
    /// </summary>
    /// <exception cref="HarnessException">
    /// A file to write no longer holds what the plan was made from (<see cref="LegExit.InputsMoved"/>): nothing more is
    /// written once it is found, the batch then being gathered is dropped, and nothing more is deleted.
    /// </exception>
    private async Task ApplyAsync(
        SyncManifest source,
        AdmittedPlan admitted,
        Carrying carrying,
        CancellationToken cancellationToken)
    {
        var (plan, transport, destinationRoot) = (admitted.Plan, admitted.Transport, admitted.Root);

        // A write that replaces something is as unrecoverable as a deletion, and running the command
        // again does not bring back an edit nobody committed either. Reported like one rather than
        // only under --verbose, where a write that costs nothing belongs.
        var overwritten = new HashSet<string>(plan.Overwrites, StringComparer.Ordinal);
        var runningAlone = new HashSet<string>(plan.RunningAlone, StringComparer.Ordinal);

        // Carried in batches, because over a connection one exchange is one session, and a session costs
        // what opening one costs rather than what its bytes cost. A file at a time, a consumer's first
        // sync of a worktree's copy opened a session per file and outlasted the host's wake.
        var batch = new List<SyncFileContent>();
        var held = 0L;
        var pieceBytes = transport.PieceBytes;

        // What the copy's own manifest names where the tree now has the other kind of thing goes first - a file where the
        // tree has a directory, the files in a directory where it has a file, then the directories that leaves holding
        // nothing, and those the copy's reading found holding nothing there, left by an earlier removal refused or cut off or
        // made and left empty by anything else (SyncManifest.Hollow) - since the tree's file or directory written there would
        // meet it, and the same run would meet it again.
        // Each is the sync's own to remove, as it would once the writes were done; what no manifest names stays there, and
        // the write that meets it is refused naming it, with its remedy.
        // Before anything is removed or written: every path the plan names below a directory the copy spelt otherwise is in
        // the tree's spelling, and a write there would land under the copy's (SyncPlan.Respelt).
        // Each said as it is made, so a stop between two leaves no rename made with no line.
        if (plan.Respelt.Count > 0)
        {
            await transport
                .RespellAsync(
                    destinationRoot,
                    plan.Respelt,
                    directory => _output.Info(CommandName, $"{transport.Host}: renamed {directory.Path}/ to {directory.To}/, as this tree spells it"),
                    cancellationToken)
                .ConfigureAwait(false);
        }

        await DeleteAsync(plan.Displaced).ConfigureAwait(false);

        if (plan.Cleared.Count > 0)
        {
            await RemoveEmptiedAsync(plan.Pruned(plan.Cleared), warn: false).ConfigureAwait(false);
        }

        foreach (var entry in plan.Writes)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var sourceRoot = source.RootOf(entry.Path);
            var first = await CarriedAsync(transport, sourceRoot, destinationRoot, entry, 0, pieceBytes, carrying, cancellationToken)
                .ConfigureAwait(false);

            // Larger than a piece: carried on its own, a piece at a time, once the files gathered before it have crossed, so
            // the copy is written in the order the plan holds - and never held whole, on either side, however large it is.
            if (!first.IsWholeFile)
            {
                await CarryBatchAsync().ConfigureAwait(false);
                await SyncPieces.SendAsync(
                        first,
                        (offset, token) => CarriedAsync(transport, sourceRoot, destinationRoot, entry, offset, pieceBytes, carrying, token),
                        (count, token) => _localTransport.HashPiecesAsync(sourceRoot, entry.Path, pieceBytes, count, hidden: null, token),
                        transport,
                        destinationRoot,
                        entry.Path,
                        changed: () => Moved(transport, destinationRoot, entry, carrying, "changed", cause: null),
                        warn: message => _output.Warn(CommandName, message),
                        entry.Executable,
                        placing: null,
                        cancellationToken,
                        CrossingOf(transport.Host, entry.Path))
                    .ConfigureAwait(false);

                Wrote(entry.Path);
                continue;
            }

            // Sent before this file joins it, so a batch never holds more than the budget: a file no larger than a piece
            // and larger than what the budget has left then crosses in the batch that follows.
            if (batch.Count > 0
                && (held + first.Bytes.LongLength > SyncServe.LargestBatch || batch.Count >= SyncServe.MostFilesInABatch))
            {
                await CarryBatchAsync().ConfigureAwait(false);
            }

            batch.Add(new SyncFileContent(entry.Path, first.Bytes, entry.Executable));
            held += first.Bytes.LongLength;
        }

        await CarryBatchAsync().ConfigureAwait(false);

        // Said once the files are there, and in the order they were carried: a line saying a file was
        // written before the write is answered for would outlive a batch that failed part way.
        async Task CarryBatchAsync()
        {
            if (batch.Count == 0)
            {
                return;
            }

            await transport.WriteFilesAsync(destinationRoot, batch, cancellationToken).ConfigureAwait(false);

            foreach (var file in batch)
            {
                Wrote(file.Path);
            }

            batch.Clear();
            held = 0;
        }

        void Wrote(string path)
        {
            if (overwritten.Contains(path))
            {
                _output.Info(CommandName, $"{transport.Host}: overwrote {path}");
            }
            else if (runningAlone.Contains(path))
            {
                _output.Detail(
                    CommandName,
                    $"{transport.Host}: wrote {path}, the same, as a file that {(source.Entries[path].Executable is true ? "can" : "cannot")} be run");
            }
            else
            {
                _output.Detail(CommandName, $"{transport.Host}: wrote {path}");
            }
        }

        await DeleteAsync(plan.DeletedAfterTheWrites).ConfigureAwait(false);

        // A manifest holds files, so deleting every file a directory had leaves the directory. It
        // cannot be seen here: git rm takes a directory with its last file, so the tree this side
        // looks right and only the host keeps the husk. Measured on a consumer's host after a wave
        // of twenty deletions: ten directories left, eight of them holding nothing at all, and the
        // checks that read that tree refused it for having a directory nothing in it answers to.
        await RemoveEmptiedAsync(plan.Pruned(plan.Emptied), warn: true).ConfigureAwait(false);

        // In as few requests as their paths' bytes fill, each said as the copy's machine answers it: a request to a host costs
        // a connection and a start there. Every file is asked, one refused or not, and the first refusal then ends the sync,
        // each other said here: the same run again meets only those.
        async Task DeleteAsync(IReadOnlyList<string> paths)
        {
            HarnessException? refused = null;

            for (var asked = 0; asked < paths.Count;)
            {
                var files = SyncServe.DeletedTogether(paths, asked, transport.PieceBytes);
                var told = 0;

                try
                {
                    await transport.DeleteFilesAsync(destinationRoot, files, Answered, cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    // Said here, as what ended the request is raised in its place.
                    if (refused is not null)
                    {
                        _output.Warn(CommandName, refused.Message);
                    }

                    // A deletion made here is said before anything can end the next; a host may have made one it was not
                    // heard to answer.
                    if (transport.Host != HostId.Local && told < files.Count && !SyncPieces.RemovedNothing(ex))
                    {
                        _output.Warn(
                            CommandName,
                            $"{transport.Host}: {ReportText.Counted(files.Count - told, "file")} asked deleted may or may not be there still, as the request "
                            + $"ended before the host answered for them; the next sync deletes what is left: {string.Join(", ", files.Skip(told))}");
                    }

                    throw;
                }

                asked += files.Count;

                void Answered(FileDeletion file)
                {
                    told++;

                    if (file.Refused is null)
                    {
                        // Reported at the level a reader sees by default, not behind --verbose: a deletion on
                        // another machine is the one thing running the command again cannot undo.
                        _output.Info(CommandName, $"{transport.Host}: deleted {file.Path}");
                    }
                    else if (refused is null)
                    {
                        refused = file.Refused;
                    }
                    else
                    {
                        _output.Warn(CommandName, file.Refused.Message);
                    }
                }
            }

            if (refused is not null)
            {
                throw refused;
            }
        }

        // A directory that stayed holding what the sync does not manage is warned of where nothing else says it; before a
        // write, the write that meets it is refused naming it.
        //
        // Each said as the transport hands it on - here, each walk's chain as it is removed - so a stop between two walks
        // never leaves a directory removed with no line saying it.
        async Task RemoveEmptiedAsync(IReadOnlyList<PrunedDirectory> directories, bool warn)
        {
            await transport
                .RemoveEmptyDirectoriesAsync(destinationRoot, directories, Said, cancellationToken)
                .ConfigureAwait(false);

            void Said(EmptiedDirectory directory)
            {
                if (directory.Removed)
                {
                    // Each directory of the chain the removal took, its path made as it is said.
                    foreach (var (path, hollow) in directory.Chain())
                    {
                        _output.Info(CommandName, $"{transport.Host}: removed {path}/, {EmptiedDirectory.Why(hollow)}");
                    }

                    return;
                }

                if (!warn)
                {
                    return;
                }

                // Warned, not passed over. The copy no longer matches this tree, and the only other way
                // anybody learns is a check failing on that host later with nothing naming the cause.
                _output.Warn(
                    CommandName,
                    $"{transport.Host}: {directory.Path}/ held only files this sync does not manage, so it "
                    + EmptiedDirectory.Why(directory.Hollow, stayed: true)
                    + $": {Names.Line(directory.Held, $"'{directory.Path}/' there")}. "
                    + "The copy there differs from this tree until somebody removes it.");
            }
        }
    }

    /// <summary>
    /// The piece of the file <paramref name="entry"/> names that starts after <paramref name="offset"/> bytes, read for
    /// carrying: the whole file where a piece holds it, and its first piece, saying what all of it holds, where it starts it.
    /// </summary>
    /// <exception cref="HarnessException">
    /// It no longer holds what <paramref name="entry"/> records - changed, or removed, since the tree was read - so the
    /// copy cannot be made that tree (<see cref="LegExit.InputsMoved"/>); or it is there and could not be read, said with why
    /// (<see cref="HarnessException.Unmeasured"/>), for nothing says then that the tree moved.
    /// </exception>
    /// <remarks>
    /// Checked as it is read: carried unchecked, a file edited since would reach the copy as content no reading of the
    /// tree recorded, and a leg there would test it under the tree's name. Raised at the first, without reading on to
    /// name the rest: every further read would hold the copy for nothing, and one that failed would take the answer
    /// with it. A later piece is held to the first by the carrying of the pieces (<see cref="SyncPieces.SendAsync"/>).
    /// </remarks>
    private async Task<SyncFilePiece> CarriedAsync(
        ISyncTransport transport,
        string sourceRoot,
        string destinationRoot,
        SyncEntry entry,
        long offset,
        int pieceBytes,
        Carrying carrying,
        CancellationToken cancellationToken)
    {
        SyncFilePiece piece;

        try
        {
            piece = await _localTransport.ReadFileAsync(sourceRoot, entry.Path, offset, pieceBytes, cancellationToken).ConfigureAwait(false);
        }
        catch (HarnessException ex) when (KnownCauses.Answerable(ex) && ex.NoFile is not NoFileReason.None)
        {
            // Removed since, or a directory or a link put in its place: the tree's reading recorded a file there, which it
            // reads through no link.
            throw Moved(transport, destinationRoot, entry, carrying, "was removed", ex);
        }
        catch (HarnessException ex) when (KnownCauses.Answerable(ex) && ex.Changed)
        {
            // Cut short as it was read: written since, as one whose bytes no longer hash as the tree's reading says is.
            throw Moved(transport, destinationRoot, entry, carrying, "changed", ex);
        }
        catch (HarnessException ex) when (HarnessExit.Failed(ex.ExitCode))
        {
            // There still, and not to be read: what keeps it from being read is said, never a tree that moved.
            throw SyncRefusals.Unread(
                $"{transport.Host}: '{ReportText.Printable(entry.Path)}' could not be read to be carried to '{destinationRoot}', so that copy cannot be made {carrying.Made}",
                ex,
                carrying.PartMade);
        }

        return offset > 0 || piece.Whole == entry.Identity ? piece : throw Moved(transport, destinationRoot, entry, carrying, "changed", cause: null);
    }

    /// <summary>
    /// What a sync raises where the file <paramref name="entry"/> names <paramref name="what"/> after the tree was read, before
    /// it was carried to <paramref name="destinationRoot"/>.
    /// </summary>
    private static HarnessException Moved(ISyncTransport transport, string destinationRoot, SyncEntry entry, Carrying carrying, string what, Exception? cause) => new(
        LegExit.InputsMoved,
        $"{transport.Host}: '{ReportText.Printable(entry.Path)}' {what} after {carrying.Read} was read for this command, before it "
        + $"was carried to '{destinationRoot}', so that copy cannot be made {carrying.Made}. {carrying.PartMade} "
        + $"Let {carrying.Settle} settle, then run again.",
        cause);

    /// <summary>
    /// <paramref name="copy"/> with the names its file system takes for one though they differ in more than case
    /// (<see cref="SyncManifest.Taken"/>), asked of it among the names of <paramref name="tree"/> and its own - where two of
    /// them could be one (<see cref="NamesTaken.ToAsk"/>); as it is, nothing asked, where none could.
    /// </summary>
    /// <param name="tree">The tree planned from.</param>
    /// <param name="copy">The copy's reading.</param>
    /// <param name="transport">Reaches the copy.</param>
    /// <param name="root">The copy's root.</param>
    /// <param name="cancellationToken">Stops the asking.</param>
    private static async Task<SyncManifest> TakingAsync(
        SyncManifest tree, SyncManifest copy, ISyncTransport transport, string root, CancellationToken cancellationToken)
        => copy with
        {
            Taken = await TakenAmongAsync(
                    transport, root, [.. tree.Paths, .. tree.Links, .. copy.Paths, .. copy.Links, .. copy.Hollow, .. copy.Withholding], cancellationToken)
                .ConfigureAwait(false),
        };

    /// <summary>
    /// The names of <paramref name="paths"/> the file system at <paramref name="root"/> takes for another though the two differ
    /// in more than case (<see cref="ISyncTransport.TakenForOneAsync"/>), each with that other: the one asking of it, for a
    /// sync's plan, a carry's files and a pull's landing. Nothing asked where none could be one.
    /// </summary>
    private static async Task<IReadOnlyDictionary<string, string>> TakenAmongAsync(
        ISyncTransport transport, string root, IReadOnlyCollection<string> paths, CancellationToken cancellationToken)
    {
        var asked = NamesTaken.ToAsk(paths);

        return asked.Count == 0
            ? NamesTaken.None
            : NamesTaken.Of(asked, await transport.TakenForOneAsync(root, asked, cancellationToken).ConfigureAwait(false));
    }

    /// <summary>
    /// Confirms the copy now holds exactly what the tree's reading does.
    /// </summary>
    /// <exception cref="HarnessException">
    /// The copy does not match, which refuses it (<see cref="SyncRefusals.Unmade"/>). Raised rather than answered, so returning at all is what being
    /// verified means: there is nothing a caller could usefully do with a copy a leg must not run
    /// against, and everything that happens after this point is allowed to assume it matched.
    /// </exception>
    /// <remarks>
    /// A remote tree's identity is its content manifest. Without this the leg that runs next reports
    /// on a tree nobody established, and a transfer that dropped a file would be indistinguishable
    /// from a source that never had it.
    /// </remarks>
    private async Task VerifyAsync(
        ISyncTransport transport,
        string destinationRoot,
        SyncManifest source,
        SyncExclusions exclusions,
        Carrying carrying,
        CancellationToken cancellationToken)
    {
        var after = await transport
            .ReadManifestAsync(destinationRoot, Withheld(exclusions), cancellationToken)
            .ConfigureAwait(false);

        var differences = SyncPlan.Between(
            source, await TakingAsync(source, after, transport, destinationRoot, cancellationToken).ConfigureAwait(false), exclusions);

        // A guard behind the gate: every reading the plan is made from says how names compare where the copy is, so the gate
        // before the writes refuses a tree spelt twice there. Left only a copy whose names compare otherwise by the time it
        // is read back - its directory re-flagged or another volume mounted at it meanwhile - which holds one place for two
        // spellings the tree has, the cause of whatever then differs, said as the gate says it, after the writes.
        if (differences.SpeltTwice is { } twice)
        {
            throw SpeltTwice(transport, destinationRoot, twice);
        }

        if (differences.IsUpToDate)
        {
            return;
        }

        List<string> differing = [.. differences.Writes.Select(entry => entry.Path), .. differences.Deletes];

        // What still differs, each kind named where there is any: the files, and the directories the copy still spells
        // otherwise than the tree, the two found there as one - never a count of nothing naming nothing.
        List<string> said = [];

        if (differing.Count > 0)
        {
            said.Add($"{ReportText.Counted(differing.Count, "file")} still differ: {Names.Line(differing, SyncPlan.DryRunList)}");
        }

        if (differences.Respelt.Count > 0)
        {
            said.Add(
                $"{ReportText.Counted(differences.Respelt.Count, "directory")} still spelt otherwise than the tree: "
                + Names.Line([.. differences.Respelt.Select(directory => $"{directory.Path}/ as {directory.To}/")], SyncPlan.DryRunList));
        }

        // What was in the way of the copy, as every cause of a copy that could not be made is said (SyncRefusals.Unmade): no
        // command the copy was for failed.
        throw SyncRefusals.Unmade(
            $"The copy at '{destinationRoot}' on {transport.Host} does not match {carrying.Matched} after the "
            + $"sync: {string.Join("; ", said)}. Nothing should be run against it.");
    }

    /// <summary>
    /// A plan that has passed the one gate every plan about to be carried passes, with the copy it was admitted for and the
    /// transport that admitted it: the only form <see cref="ApplyAsync"/> carries, made by <see cref="OfAsync"/> alone, so
    /// no plan reaches the carrying unadmitted, and none is carried into another copy than the one that admitted it.
    /// </summary>
    private sealed class AdmittedPlan
    {
        private AdmittedPlan(SyncPlan plan, ISyncTransport transport, string root)
        {
            Plan = plan;
            Transport = transport;
            Root = root;
        }

        /// <summary>The plan.</summary>
        public SyncPlan Plan { get; }

        /// <summary>The transport that admitted it, which carries it.</summary>
        public ISyncTransport Transport { get; }

        /// <summary>The copy's root it was admitted for.</summary>
        public string Root { get; }

        /// <summary>
        /// The one gate every plan about to be carried passes - a tree's into its copy, one the sync is to make among them,
        /// and a fetched directory's into a worker's, each before <see cref="ApplyAsync"/>, and a dry run's, which exits as
        /// the run it previews - before anything of it is written, deleted or renamed: a plan whose tree spells one place - a
        /// directory, a file, a link - two ways the copy finds as one (<see cref="SyncPlan.SpeltTwice"/>) is refused
        /// (<see cref="HarnessExit.Refused"/>) naming both spellings, which refuses the run (<see cref="SpeltTwice"/>); and the copy's machine admits every path the
        /// plan acts on (<see cref="SyncPlan.Named"/>, <see cref="ISyncTransport.AdmitAsync"/>, one request where the copy is a
        /// host's and the plan names any), so a path it would refuse - one naming a name it takes for another - is refused
        /// naming it with the copy as it was. The one way to an admitted plan.
        /// </summary>
        /// <param name="plan">The plan.</param>
        /// <param name="transport">Reaches the copy.</param>
        /// <param name="root">The copy's root.</param>
        /// <param name="cancellationToken">Stops the asking.</param>
        /// <exception cref="HarnessException">
        /// The plan's tree spells one place two ways for such a copy; or the copy's machine refuses a path of it.
        /// </exception>
        public static async Task<AdmittedPlan> OfAsync(SyncPlan plan, ISyncTransport transport, string root, CancellationToken cancellationToken)
        {
            if (plan.SpeltTwice is { } twice)
            {
                throw SpeltTwice(transport, root, twice);
            }

            await transport.AdmitAsync(root, plan.Named, cancellationToken).ConfigureAwait(false);

            return new AdmittedPlan(plan, transport, root);
        }
    }

    /// <summary>
    /// The refusal of a tree, or of what a run of it kept, that spells one place two ways the copy's file system finds as one
    /// (<see cref="SyncPlan.SpeltTwice"/>, <see cref="AdmitCarriedAsync"/>) - a directory,
    /// two files, or a file's name and a directory's, in case alone where it finds names in any case, or otherwise where it
    /// takes the two names for one, said then by the characters they differ in: such a copy
    /// holds the two as one and can never read back as the tree, which running again meets again - so the copy is refused
    /// (<see cref="SyncRefusals.Unmade"/>, <see cref="HarnessExit.Refused"/>) - by the gate before anything is written there,
    /// and by the guard after the writes where the copy's file system came to find the two as one only by the time it was
    /// read back - a refusal of the run, never a leg's failure, naming both spellings, a directory's ending in <c>/</c>, and
    /// the remedy, in the words of what was to be sent.
    /// </summary>
    /// <param name="transport">Reaches the copy.</param>
    /// <param name="destinationRoot">The copy's root.</param>
    /// <param name="twice">The two spellings.</param>
    /// <param name="kept">Whether they are of what a run kept, which is changed where the run keeps it, never in the tree.</param>
    private static HarnessException SpeltTwice(ISyncTransport transport, string destinationRoot, SyncPlan.LandingTwice.TwoSpellings twice, bool kept = false)
        => SyncRefusals.Unmade(
            $"{transport.Host}: {(kept ? "what that run kept" : "this tree")} spells one {(twice.Directory ? "directory" : "name")} two ways, '{twice.FirstSaid}' and '{twice.SecondSaid}'"
            + (NamesTaken.CaseAlone(twice.First, twice.Second)
                ? $", and the file system of '{destinationRoot}' finds names in any case"
                : $" - {NamesTaken.Apart(twice.First, twice.Second)} - and the file system of '{destinationRoot}' takes the two for one")
            + $", so the copy holds them as one{(twice.Directory ? " directory" : string.Empty)} "
            + (kept
                ? "and would hold less than the run kept; nothing was carried. Keep one of the two names in what the run keeps, then run it and carry that run."
                : "and can never read back as the tree. Keep one spelling of it in the tree, then run again."));

    /// <summary>
    /// What the far side must not walk. The withheld list only: an excluded path is still deleted
    /// from a copy, so the copy's manifest has to report it.
    /// </summary>
    private static IReadOnlyList<string> Withheld(SyncExclusions exclusions) => exclusions.Withheld;
}
