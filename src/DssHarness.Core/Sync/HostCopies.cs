using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Text;
using DssHarness.Core.Worktrees;

namespace DssHarness.Core.Sync;

/// <summary>
/// Which of a host's copies of the repository a tree is kept in: the main checkout's at the repositoryPath the
/// host declares, and each worktree's in a copy of its own beside it, so that trees do not share a copy, or the
/// lock on it. A worktree made elsewhere under the name of one that has a copy is refused that copy while the
/// other exists: see <see cref="HostCopyRecord.Claim"/>.
/// </summary>
/// <remarks>
/// <para>
/// One copy per host made every worktree whose legs reached a host wait for every other's: they were synced into
/// one directory, under one lock, and each sync replaced the tree the one before it had put there.
/// </para>
/// <para>
/// Beside the main checkout's copy rather than inside it: a copy inside another would be taken for part of it - by git
/// there, and so by the harness there, which finds its tree through git.
/// </para>
/// </remarks>
public static class HostCopies
{
    /// <summary>What a worktree's copy adds to the host's repositoryPath, before the worktree's name.</summary>
    public const string WorktreeSuffix = ".worktree-";

    /// <summary>
    /// What a line calls one copy a host keeps that lies in a tree of this machine's being removed, in the singular
    /// (<see cref="Worktrees.KeptCopyLine.Called"/>).
    /// </summary>
    public const string Member = "host copy";

    /// <summary>
    /// Whether <paramref name="name"/> is spelt as the name a tree's copies are kept under (<see cref="NameOf"/>):
    /// lower-case letters and digits, joined by hyphens. What follows <see cref="WorktreeSuffix"/> spelt any other way
    /// is no worktree's copy.
    /// </summary>
    /// <param name="name">What follows the suffix in a directory's name.</param>
    public static bool IsCopyName(string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        return CopyName.IsMatch(name);
    }

    /// <summary>
    /// Where <paramref name="host"/> keeps the copy of <paramref name="treeRoot"/>, a tree of <paramref name="context"/>'s
    /// repository, beside where it keeps the main checkout's for this machine (<see cref="RepositoryOf"/>).
    /// </summary>
    /// <param name="context">The repository, its configuration and what the hosts' items declare.</param>
    /// <param name="host">The host.</param>
    /// <param name="treeRoot">The tree: the main checkout, or one of its worktrees.</param>
    /// <param name="comparison">How this machine compares paths.</param>
    /// <exception cref="HarnessException">Where the host keeps its copies is not known: see <see cref="RepositoryOf"/>.</exception>
    public static string Of(HarnessContext context, HostId host, string treeRoot, StringComparison comparison)
        => HostCopyPlace.Of(context, host, treeRoot, comparison).Copy;

    /// <summary>
    /// Where a host whose main copy is at <paramref name="repositoryPath"/> keeps the copy of
    /// <paramref name="treeRoot"/>: that path for the main checkout, and <see cref="ForWorktree"/> for any other tree.
    /// </summary>
    /// <param name="repositoryPath">Where the host keeps the main checkout's copy.</param>
    /// <param name="layout">The repository the tree belongs to.</param>
    /// <param name="treeRoot">The tree: the main checkout, or one of its worktrees.</param>
    /// <param name="worktreesDirectory">The worktrees root.</param>
    /// <param name="comparison">How this machine compares paths.</param>
    public static string For(string repositoryPath, HarnessLayout layout, string treeRoot, string worktreesDirectory, StringComparison comparison)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repositoryPath);
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentException.ThrowIfNullOrWhiteSpace(treeRoot);

        return string.Equals(Whole(treeRoot), Whole(layout.MainCheckoutRoot), comparison)
            ? repositoryPath
            : ForWorktree(repositoryPath, NameOf(layout, worktreesDirectory, treeRoot, comparison));
    }

    /// <summary>The copy a worktree kept under <paramref name="name"/> has beside the main copy at <paramref name="repositoryPath"/>.</summary>
    /// <param name="repositoryPath">Where the host keeps the main checkout's copy.</param>
    /// <param name="name">The name the worktree's copies are kept under: see <see cref="NameOf"/>.</param>
    public static string ForWorktree(string repositoryPath, string name) => InFamily(repositoryPath, WorktreeSuffix, name);

    /// <summary>
    /// The copy of the <paramref name="family"/> kept under <paramref name="name"/> beside <paramref name="root"/>:
    /// <c>&lt;root&gt;&lt;family&gt;&lt;name&gt;</c>.
    /// </summary>
    /// <param name="root">What the copies are kept beside: the host's main copy.</param>
    /// <param name="family">The family's suffix: <see cref="WorktreeSuffix"/>.</param>
    /// <param name="name">The name the copy is kept under.</param>
    public static string InFamily(string root, string family, string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        ArgumentException.ThrowIfNullOrWhiteSpace(family);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        return root.TrimEnd('/', '\\') + family + name;
    }

    /// <summary>
    /// The name a tree's copies are kept under. A worktree under the root keeps its address's
    /// (<see cref="WorktreeAddress.CopyName"/>): its own name, or its orchestrator's and its own joined by two hyphens, so
    /// two orchestrators' agents of one name keep copies apart. A tree a run made in its own temp keeps the run's before its
    /// own (<see cref="InARunsTemp"/>). Any other tree keeps its directory's, spelt as a worktree's name is
    /// (<see cref="Spelt"/>).
    /// </summary>
    /// <param name="layout">The repository the tree belongs to.</param>
    /// <param name="worktreesDirectory">The worktrees root, as configured.</param>
    /// <param name="treeRoot">The tree, as written or with its links resolved, as git names one.</param>
    /// <param name="comparison">How this machine compares paths.</param>
    /// <remarks>
    /// A root reached through a link - itself one, or a directory above it - is tried where it leads too, with the tree
    /// where it leads: git names a tree by where it resolved, and a leg by the path it was configured with, and the two
    /// must name one copy alike.
    /// </remarks>
    public static string NameOf(HarnessLayout layout, string worktreesDirectory, string treeRoot, StringComparison comparison)
    {
        ArgumentNullException.ThrowIfNull(layout);

        if (AddressOf(worktreesDirectory, treeRoot, comparison) is { } address)
        {
            return address.CopyName;
        }

        return InARunsTemp(layout.OrchestratorsDirectory, treeRoot, comparison) ?? Spelt(Path.GetFileName(Path.TrimEndingDirectorySeparator(treeRoot)));
    }

    /// <summary>
    /// The name the copies of a tree a run made in its own temp are kept under - the copy its red tests are run again in, one
    /// a sweep runs on - or <see langword="null"/> where the tree is none: the run's, <c>temp</c> and the tree's own, joined
    /// by two hyphens. Every run names those trees alike, so named by the tree alone two runs under way would claim one copy
    /// on a host, and the second be refused it; and three names are no worktree's address, which holds two at most, so an
    /// agent's name never makes one its worktree's.
    /// </summary>
    /// <param name="runs">The directory the runs are kept in, which may be a link.</param>
    /// <param name="treeRoot">The tree, as written or with its links resolved, as git names one.</param>
    /// <param name="comparison">How this machine compares paths.</param>
    private static string? InARunsTemp(string runs, string treeRoot, StringComparison comparison)
    {
        var tree = Path.TrimEndingDirectorySeparator(treeRoot);

        if (Path.GetDirectoryName(tree) is not { } temp
            || !string.Equals(Path.GetFileName(temp), HarnessLayout.OrchestratorTempDirectoryName, comparison)
            || Path.GetDirectoryName(temp) is not { } run
            || Path.GetDirectoryName(run) is not { } above)
        {
            return null;
        }

        return string.Equals(Whole(above), Whole(runs), comparison) || LeadsTo(runs, above, comparison)
            ? string.Join(WorktreeAddress.CopySeparator, Spelt(Path.GetFileName(run)), HarnessLayout.OrchestratorTempDirectoryName, Spelt(Path.GetFileName(tree)))
            : null;
    }

    /// <summary>
    /// Whether <paramref name="directory"/> is where <paramref name="spelt"/> leads, every link along either followed; no
    /// where the links lead round to themselves - but never where either leads past a place the walk could not see past, which
    /// is raised, naming the place (<see cref="UntoldPathException"/>).
    /// </summary>
    private static bool LeadsTo(string spelt, string directory, StringComparison comparison)
    {
        try
        {
            return string.Equals(LinkPaths.Resolve(spelt), LinkPaths.Resolve(directory), comparison);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return false;
        }
    }

    /// <summary>A directory's name as a copy's name spells it: lower-case letters and digits, and a hyphen for each run of anything else.</summary>
    private static string Spelt(string directory)
    {
        var name = NotANameCharacter.Replace(directory.ToLowerInvariant(), "-").Trim('-');

        return name.Length > 0 ? name : "worktree";
    }

    /// <summary>
    /// The address of <paramref name="treeRoot"/> under <paramref name="worktreesDirectory"/>, or <see langword="null"/>
    /// where it is no worktree there.
    /// </summary>
    /// <param name="worktreesDirectory">The worktrees root, as configured.</param>
    /// <param name="treeRoot">The tree, as written or with its links resolved, as git names one.</param>
    /// <param name="comparison">How this machine compares paths.</param>
    /// <remarks>Tried, as <see cref="NameOf"/> is, as written and with every link along either followed.</remarks>
    public static WorktreeAddress? AddressOf(string worktreesDirectory, string treeRoot, StringComparison comparison)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(worktreesDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(treeRoot);

        return WorktreeAddress.OfTree(worktreesDirectory, treeRoot, comparison) ?? Resolved(worktreesDirectory, treeRoot, comparison);
    }

    /// <summary>
    /// The address of <paramref name="treeRoot"/> under <paramref name="worktreesDirectory"/> with every link along either
    /// followed; null where there is none, or the links lead round to themselves - but never where either leads past a place
    /// the walk could not see past - a link that could not be read or followed among them - which is raised, naming the place
    /// (<see cref="UntoldPathException"/>).
    /// </summary>
    private static WorktreeAddress? Resolved(string worktreesDirectory, string treeRoot, StringComparison comparison)
    {
        try
        {
            var root = LinkPaths.Resolve(worktreesDirectory);
            return WorktreeAddress.OfTree(root, treeRoot, comparison) ?? WorktreeAddress.OfTree(root, LinkPaths.Resolve(treeRoot), comparison);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return null;
        }
    }

    /// <summary>
    /// The host whose copy of the repository this machine's tree is, where it runs legs another machine sent it as a WSL
    /// distribution or an ssh host; <see langword="null"/> where its tree is the repository itself - a command typed here,
    /// or one told it runs here as this machine's own, <c>local</c>, which keeps no copy.
    /// </summary>
    /// <param name="here">The host this machine is to the machine that sent the legs here, or <see langword="null"/>.</param>
    public static HostId? KeptAs(HostId? here) => here is { Kind: not HostKind.Local } ? here : null;

    /// <summary>
    /// The host's copy of the main checkout that <paramref name="copy"/>, a copy a host keeps, is kept beside: for a
    /// worktree's copy (<c>repo.worktree-o1--xa</c>), the main checkout's copy beside it (<c>repo</c>); for any other, the
    /// copy itself.
    /// </summary>
    /// <param name="copy">The copy, as this machine spells it.</param>
    public static string MainCopyOf(string copy)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(copy);

        var name = Path.GetFileName(Path.TrimEndingDirectorySeparator(copy));
        var at = name.LastIndexOf(WorktreeSuffix, StringComparison.Ordinal);

        return at > 0 && IsCopyName(name[(at + WorktreeSuffix.Length)..]) && Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(copy)) is { } parent
            ? Path.Combine(parent, name[..at])
            : copy;
    }

    /// <summary>
    /// The host's copy of the main checkout that <paramref name="tree"/> - a tree a host was sent legs to run in: its copy
    /// of a tree, or a leg's own copy of one kept in that copy's .legs (<see cref="HolderOf"/>) - belongs to
    /// (<see cref="MainCopyOf"/>).
    /// </summary>
    /// <param name="tree">The tree, as the host spells it.</param>
    /// <param name="comparison">How the machine the tree is on compares paths.</param>
    public static string MainCopyOfTree(string tree, StringComparison comparison)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tree);

        return MainCopyOf(HolderOf(tree, comparison) ?? Path.TrimEndingDirectorySeparator(tree));
    }

    /// <summary>
    /// The tree whose <c>.legs</c> keeps <paramref name="tree"/> - a leg's own copy of it, <c>&lt;tree&gt;/.legs/&lt;key&gt;</c> -
    /// or <see langword="null"/> where no tree's .legs keeps it: the one rule by which a copy made for a leg is told from
    /// the tree it was made of, wherever a machine asks which repository a tree is of.
    /// </summary>
    /// <param name="tree">The tree, as the machine it is on spells it.</param>
    /// <param name="comparison">How that machine compares paths.</param>
    public static string? HolderOf(string tree, StringComparison comparison)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tree);

        return Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(tree)) is { } slot
            && string.Equals(Path.GetFileName(slot), HarnessLayout.LegsDirectoryName, comparison)
            && Path.GetDirectoryName(slot) is { Length: > 0 } holder
                ? holder
                : null;
    }

    /// <summary>Where a host keeps the main checkout's copy for this machine: see <see cref="RepositoryOf"/>.</summary>
    /// <param name="context">The repository, its configuration and what the hosts' items declare.</param>
    /// <param name="host">The host.</param>
    /// <exception cref="HarnessException">Where the host keeps its copies is not known: see <see cref="RepositoryOf"/>.</exception>
    public static string RepositoryPathOf(HarnessContext context, HostId host) => RepositoryOf(context, host).Path;

    /// <summary>
    /// Where a host keeps the main checkout's copy for this machine, and what says so: the <c>REPOSITORY_PATH</c> its item's
    /// .env sets, which is this machine's own; else the repositoryPath config.json declares, the default a fresh clone uses.
    /// The one answer every reader of a host's copies asks - a sync, a leg placed there, host-exec, a listing, a clean - so
    /// none of them reads config.json's past an item that sets its own.
    /// </summary>
    /// <remarks>
    /// Asked on the machine that reaches the host, which holds its item: a host's own copy holds none, and a DssHarness
    /// there finds its copies from the copy it was sent to run in (<see cref="MainCopyOfTree"/>), never from config.json.
    /// </remarks>
    /// <param name="context">The repository, its configuration and what the hosts' items declare.</param>
    /// <param name="host">The host.</param>
    /// <exception cref="HarnessException">
    /// The host's item this machine holds cannot be read (<see cref="HarnessExit.HostUnavailable"/>), so where it keeps its
    /// copies for this machine is not known; or neither the item nor config.json says (<see cref="HarnessExit.ConfigInvalid"/>).
    /// </exception>
    public static HostRepositoryPath RepositoryOf(HarnessContext context, HostId host)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(host);

        var item = context.HostItems.Of(host);

        // Never config.json's in its place: an item set by its user to keep the copy elsewhere would see a sync write, and
        // a clean or a removal delete, where that user keeps something else.
        if (item.Problem is { } problem)
        {
            throw new HarnessException(
                HarnessExit.HostUnavailable,
                $"Where host {host} keeps its copies for this machine is not known, since its item cannot be read: {problem}.");
        }

        if (item.RepositoryPath is { } set)
        {
            return new HostRepositoryPath(set, $"{Secrets.HostSecretsStore.RepositoryPathKey} in '{item.File}'");
        }

        return DeclaredFor(context.Config, host)?.RepositoryPath is { } declared
            ? new HostRepositoryPath(declared, $"repositoryPath in '{HarnessLayout.ConfigFileRelative}'")
            : throw new HarnessException(
                HarnessExit.ConfigInvalid,
                $"Host {host} declares no repositoryPath, so there is nowhere to keep its copy.");
    }

    /// <summary>What <paramref name="config"/> declares for <paramref name="host"/>, or <see langword="null"/> where it declares nothing.</summary>
    /// <param name="config">The configuration.</param>
    /// <param name="host">A WSL distribution or an ssh host.</param>
    public static RemoteHostConfig? DeclaredFor(HarnessConfig config, HostId host)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(host);

        return host.Kind switch
        {
            HostKind.Wsl => config.Hosts.Wsl.GetValueOrDefault(host.Name),
            HostKind.Ssh => config.Hosts.Ssh.GetValueOrDefault(host.Name),
            _ => null,
        };
    }

    private static string Whole(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

    /// <summary>A run of what no copy's name holds.</summary>
    private static readonly Regex NotANameCharacter = LinearRegex.Compile("[^a-z0-9]+");

    /// <summary>A copy's name: words of lower-case letters and digits, joined by hyphens.</summary>
    private static readonly Regex CopyName = LinearRegex.Compile(@"^[a-z0-9]+(-+[a-z0-9]+)*\z");
}

/// <summary>Where a host keeps the main checkout's copy for this machine, and what says so.</summary>
/// <param name="Path">The path, as it is written: <c>~/src/app</c> keeps the account out of it.</param>
/// <param name="From">
/// What set it, as a reader goes to change it: <c>REPOSITORY_PATH in '.harness-config/wslDistros/ubuntu/.env'</c>, or
/// <c>repositoryPath in '.harness-config/config.json'</c>.
/// </param>
public sealed record HostRepositoryPath(string Path, string From);

/// <summary>Where a host keeps the copy of one tree for this machine, and where it keeps the main checkout's beside it.</summary>
/// <param name="Copy">The tree's copy, as it is written.</param>
/// <param name="Repository">Where the main checkout's is, and what set it.</param>
public sealed record HostCopyPlace(string Copy, HostRepositoryPath Repository)
{
    /// <summary>
    /// Where <paramref name="host"/> keeps the copy of <paramref name="treeRoot"/>, a tree of <paramref name="context"/>'s
    /// repository, for this machine (<see cref="HostCopies.RepositoryOf"/>).
    /// </summary>
    /// <param name="context">The repository, its configuration and what the hosts' items declare.</param>
    /// <param name="host">A WSL distribution or an ssh host.</param>
    /// <param name="treeRoot">The tree.</param>
    /// <param name="comparison">How this machine compares paths.</param>
    /// <exception cref="HarnessException">Where the host keeps its copies is not known.</exception>
    public static HostCopyPlace Of(HarnessContext context, HostId host, string treeRoot, StringComparison comparison)
    {
        ArgumentNullException.ThrowIfNull(context);

        var repository = HostCopies.RepositoryOf(context, host);

        return new HostCopyPlace(
            HostCopies.For(repository.Path, context.Layout, treeRoot, context.Layout.WorktreesDirectoryUnder(context.Config.Worktrees.Root), comparison),
            repository);
    }

    /// <summary>
    /// The place as a line says it: <c>keeps this tree's copy at '~/src/app', as REPOSITORY_PATH in '...' sets</c>, with
    /// the main checkout's beside a worktree's - and, given the tree, <c>keeps the copy of '/work/app' at ...</c>, for a
    /// line among several trees' (<see cref="Runs.LegRunService"/> says each leg's before anything syncs).
    /// </summary>
    /// <param name="tree">The tree the copy is of, as this machine spells it; <see langword="null"/> for the tree the command was typed in.</param>
    public string Describe(string? tree = null)
        => (tree is null ? "keeps this tree's copy" : $"keeps the copy of '{tree}'") + $" at '{Copy}'"
            + (string.Equals(Copy, Repository.Path, StringComparison.Ordinal) ? string.Empty : $", beside '{Repository.Path}'")
            + $", as {Repository.From} sets";
}

/// <summary>One worktree's copy on one host.</summary>
/// <param name="Worktree">The name the worktree's copies are kept under.</param>
/// <param name="Host">The host, as <see cref="HostId.ToString"/> spells it.</param>
/// <param name="Path">Where the host keeps the copy.</param>
/// <param name="Tree">The worktree on this machine the copy is of, as a full path, as the system that synced it spells it.</param>
public sealed record HostCopyEntry(string Worktree, string Host, string Path, string Tree)
{
    /// <summary>
    /// The worktree as the Windows machine it lies on names it, where the system that synced it - a WSL distribution of that
    /// machine - spelt it through its mount of that machine's drive (<see cref="HostCopyRecord.IdentityOf"/>);
    /// <see langword="null"/> where it is that system's own spelling, as a tree Windows synced, or one on a distribution's own
    /// files, is. Kept beside the record, never in it (<see cref="BesideRecord"/>, <see cref="HostCopyRecord.PlacesKind"/>),
    /// which a build before this one reads strictly.
    /// </summary>
    [JsonIgnore]
    public string? Place { get; init; }

    /// <summary>
    /// Which tree the copy is of, whichever system synced it: its place on Windows where it has one, else its tree - as a
    /// host's copy's marker names it (<see cref="CopiedFrom.Identity"/>). A method, never a property, as the record is
    /// written as its fields alone.
    /// </summary>
    public string Identity() => Place ?? Tree;

    /// <summary>Whether <paramref name="other"/> records the same directory on the same host (<see cref="Copies"/>).</summary>
    /// <param name="other">Another entry.</param>
    public bool SameCopy(HostCopyEntry other)
    {
        ArgumentNullException.ThrowIfNull(other);

        return Copies.Equals(this, other);
    }

    /// <summary>
    /// The one rule of which entries record the same copy: the same directory - its path as written - on the same host, its
    /// name in any case. What <see cref="SameCopy"/> asks and what a record read once is indexed by (<see cref="RecordedCopies"/>).
    /// </summary>
    public static IEqualityComparer<HostCopyEntry> Copies { get; } = new CopyComparer();

    /// <summary>Tells entries apart by the copy each records (<see cref="Copies"/>).</summary>
    private sealed class CopyComparer : IEqualityComparer<HostCopyEntry>
    {
        public bool Equals(HostCopyEntry? x, HostCopyEntry? y)
            => ReferenceEquals(x, y)
                || (x is not null && y is not null
                    && string.Equals(x.Host, y.Host, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(x.Path, y.Path, StringComparison.Ordinal));

        public int GetHashCode(HostCopyEntry obj)
            => HashCode.Combine(StringComparer.OrdinalIgnoreCase.GetHashCode(obj.Host), StringComparer.Ordinal.GetHashCode(obj.Path));
    }

    /// <summary>
    /// The copy of the main checkout this entry's copy was kept beside - its path, as the host spells it, with
    /// <see cref="HostCopies.WorktreeSuffix"/> and its name taken off - or <see langword="null"/> where its path is not where
    /// a worktree's copy is kept. The one place a listing asks its host about it, whatever the host's item or config.json say
    /// of where the host keeps its copies now, as its removal and that removal's dry run act on its path: a copy recorded
    /// beside an earlier repositoryPath is still there, and still this machine's.
    /// </summary>
    /// <remarks>A method, never a property: the record is written as its fields, and a property would be written too.</remarks>
    public string? KeptBeside()
    {
        var path = Path.TrimEnd('/', '\\');
        var family = HostCopies.WorktreeSuffix + Worktree;

        return path.Length > family.Length && path.EndsWith(family, StringComparison.Ordinal) ? path[..^family.Length] : null;
    }

    /// <summary>
    /// A copy's path as a host's listing is matched by: as the host spells it, with no separator
    /// at its end - what a reader matching many listed copies to many entries looks each up by, ordinally.
    /// </summary>
    /// <param name="path">The copy's path on its host.</param>
    public static string Listed(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        return path.TrimEnd('/', '\\');
    }
}

/// <summary>Whether a tree this machine's record names is on this machine.</summary>
public enum TreePresence
{
    /// <summary>The tree is there.</summary>
    There,

    /// <summary>The tree is seen to be gone: the directory it was in can be looked in, and holds nothing where it was.</summary>
    Gone,

    /// <summary>Whether it is there or gone cannot be told, which is never read as gone.</summary>
    Untold,
}

/// <summary>What looking for a tree on this machine found, and, where it could not tell, why.</summary>
/// <param name="Presence">Whether it is there, gone, or neither told.</param>
/// <param name="Why">Why it could not be told, as a line says it after "cannot be told: "; empty where it was told.</param>
public sealed record TreeLook(TreePresence Presence, string Why)
{
    /// <summary>The tree is there.</summary>
    public static TreeLook There { get; } = new(TreePresence.There, string.Empty);

    /// <summary>The tree is seen to be gone.</summary>
    public static TreeLook Gone { get; } = new(TreePresence.Gone, string.Empty);

    /// <summary>Whether the tree is there cannot be told, for <paramref name="why"/>.</summary>
    /// <param name="why">Why, as a line says it after "cannot be told: ".</param>
    public static TreeLook Untold(string why)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(why);

        return new TreeLook(TreePresence.Untold, why);
    }

    /// <summary>
    /// Whether it could not be told because the record spells the tree as another system does - written by a sync run
    /// there, which recorded the copy last - so the tree it names may be the very tree asking, as that system spells it:
    /// one checkout used from Windows and from WSL. False for a tree spelt for this machine, absent or unreadable here.
    /// </summary>
    public bool SpeltForAnotherSystem { get; init; }

    /// <summary>
    /// Whether it could not be told because the tree is another machine's, as a host copy's marker names it
    /// (<see cref="HostCopyRecord.Marked"/>): one this machine cannot look for, and never reads as gone.
    /// </summary>
    public bool OfAnotherMachine { get; init; }

    /// <summary>
    /// Whether it is told another machine's because the machine the asking tree lies on could not be told
    /// (<see cref="Hosts.TreeOfMachine.MachineUntold"/>), so that tree was taken as this system's: that machine may be this
    /// one, and <see cref="TreeLook.Why"/> says why it cannot be told.
    /// </summary>
    public bool MachineUntold { get; init; }
}

/// <summary>Whose copy a host's copy is, as its marker says, to a sync about to write into it (<see cref="HostCopyRecord.Marked"/>).</summary>
public enum MarkedStanding
{
    /// <summary>The copy is the asking tree's own.</summary>
    Own,

    /// <summary>Its marker names no tree, as a release from before trees were recorded left it: the sync makes it its own.</summary>
    Unnamed,

    /// <summary>Its marker names a tree of this machine seen to be gone: the sync takes it over.</summary>
    TakenOver,

    /// <summary>Its marker names another tree, not seen to be gone: the sync is refused it.</summary>
    Held,
}

/// <summary>Whose copy a host's copy is, as its marker says, and the tree it names where that is another's.</summary>
/// <param name="Standing">Whose it is.</param>
/// <param name="Other">The other tree its marker names, and what looking for it found; none where it is the asking tree's or names none.</param>
public sealed record MarkedCopy(MarkedStanding Standing, RecordedHolder? Other);

/// <summary>Another tree's entry that holds a copy a sync would claim, and what looking for that tree found.</summary>
/// <param name="Tree">The tree holding it, as the record names it.</param>
/// <param name="Look">Whether that tree is there, or cannot be told to be gone.</param>
public sealed record RecordedHolder(string Tree, TreeLook Look);

/// <summary>
/// The copies hosts keep that a worktree's removal deals with (<see cref="HostCopyRecord.RemovalCopiesOf"/>): each it removes,
/// and each whose tree cannot be told.
/// </summary>
/// <param name="Removed">Each copy the removal removes.</param>
/// <param name="Untold">Each copy whose tree cannot be told gone or there.</param>
public sealed record RemovalCopies(IReadOnlyList<HostCopyEntry> Removed, IReadOnlyList<UntoldCopy> Untold);

/// <summary>A copy whose tree cannot be told gone or there, and why.</summary>
/// <param name="Entry">The copy.</param>
/// <param name="Why">Why, in the words it was met in.</param>
/// <param name="Failure">The way the system failed to walk, where it did; null where the tree was looked at and cannot be told.</param>
public sealed record UntoldCopy(HostCopyEntry Entry, string Why, Exception? Failure);

/// <summary>
/// Which hosts hold a copy of which worktree, and of which tree on this machine, so that deleting a worktree removes
/// its copies from the hosts that hold one and asks no other - a host that is switched off is waited for only where
/// it holds something to remove - and so that no two worktrees are ever synced into one copy.
/// </summary>
/// <remarks>
/// <para>
/// Kept in <see cref="HarnessLayout.HostCopiesDirectory"/>, in the main checkout, which ignores itself.
/// </para>
/// <para>
/// A copy is named for its worktree's directory, and a worktree made by hand, or by another tool, outside the
/// worktrees root can be named as one inside it is. So each entry names the tree it is of: a copy is claimed for a
/// tree before a sync writes into it, and refused while another worktree holds it that is not seen to be gone; and
/// deleting a worktree removes the copies of that tree, and of any tree of its name seen to be gone, never those of one
/// that is there or that cannot be looked at (<see cref="Look(string, string)"/>).
/// </para>
/// </remarks>
/// <param name="fileSystem">Reads and writes the record, and looks for the trees it names.</param>
/// <param name="pathComparison">How this machine compares paths, for telling one tree from another.</param>
/// <param name="lettered">A place of a Windows machine, as Windows spells it, by what its drive letter stands for (<see cref="Hosts.TreeMachines.ByItsLetter"/>).</param>
public sealed class HostCopyRecord(IFileSystem fileSystem, StringComparison pathComparison, Func<string, string> lettered)
{
    /// <summary>
    /// A record that takes each drive letter as it is spelt: for a reader that lists its entries and tells no two trees one,
    /// and a machine whose every letter is a disk.
    /// </summary>
    /// <param name="fileSystem">Reads and writes the record, and looks for the trees it names.</param>
    /// <param name="pathComparison">How this machine compares paths, for telling one tree from another.</param>
    internal HostCopyRecord(IFileSystem fileSystem, StringComparison pathComparison)
        : this(fileSystem, pathComparison, static place => place)
    {
    }

    /// <summary>The record's file name, in <see cref="HarnessLayout.HostCopiesDirectory"/>.</summary>
    public const string FileName = "record.json";

    private static readonly JsonSerializerOptions Options = JsonStateFile.Options;

    private readonly IFileSystem _fileSystem = fileSystem;
    private readonly StringComparison _pathComparison = pathComparison;
    private readonly Func<string, string> _lettered = lettered ?? throw new ArgumentNullException(nameof(lettered));

    private Hosts.WindowsMountTable? _mounts;

    private bool _mountsRead;

    /// <summary>Where <paramref name="layout"/>'s record is kept.</summary>
    /// <param name="layout">The repository.</param>
    public static string PathOf(HarnessLayout layout)
    {
        ArgumentNullException.ThrowIfNull(layout);

        return System.IO.Path.Combine(layout.HostCopiesDirectory, FileName);
    }

    /// <summary>
    /// Whether the tree <paramref name="entry"/> is recorded of is on this machine (<see cref="Look(string, string)"/>), looked
    /// for where this system reaches it (<see cref="Reached"/>): a tree the other system of this machine synced - Windows, or
    /// its WSL - is looked for at its place, through this system's mount of it.
    /// </summary>
    /// <param name="entry">An entry of the record.</param>
    public TreeLook Look(HostCopyEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);

        return Look(entry.Tree, entry.Place, entry.Worktree);
    }

    /// <summary>
    /// Whether the tree a record or a copy's marker names as <paramref name="tree"/>, with its place on Windows
    /// <paramref name="place"/> where it records one, is on this machine (<see cref="Look(string, string)"/>), looked for where
    /// this system reaches it (<see cref="Reached"/>): the one look at a tree either system of this machine recorded - an
    /// entry's, and a host's listing of a copy no entry holds (<see cref="HostCopyFound.Place"/>) alike.
    /// </summary>
    /// <param name="tree">The tree, as the system that recorded it spells it.</param>
    /// <param name="place">Its place on the Windows machine it lies on, where one is recorded.</param>
    /// <param name="name">The name its copies are kept under.</param>
    public TreeLook Look(string tree, string? place, string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tree);

        return Look(Reached(tree, place), name);
    }

    /// <summary>
    /// Which tree <paramref name="tree"/>, a whole path of this system, is, whichever system of this machine names it: its
    /// place on the Windows machine where this system reaches that machine's drive through a mount - a WSL distribution's
    /// <c>/mnt/d/work/repo</c> is <c>D:\work\repo</c> (<see cref="Hosts.WindowsMountTable.PlaceOf"/>), and so is
    /// <c>/home/u/repo</c> where it is a link to it: the place is told of where the tree leads, every link on its way followed
    /// first - else the tree as spelt. The one spelling a tree is compared by in the record, as a host's copy's marker is
    /// (<see cref="CopiedFrom.Identity"/>, <see cref="WindowsPlaceOf"/>). A tree whose way leads nowhere, or past a place
    /// that cannot be seen past, is told by its spelling (<see cref="PathContainment.PlaceOrSpelling"/>), as one gone is.
    /// </summary>
    /// <param name="tree">The tree, as this system spells it.</param>
    /// <exception cref="IOException">Its way could not be walked for a reason that says nothing of where it leads.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not walk its way.</exception>
    public string IdentityOf(string tree)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tree);

        return tree.StartsWith('/') && WindowsPlaceOf(_fileSystem, Mounts(), tree) is { } place ? place : tree;
    }

    /// <summary>
    /// The place on the Windows machine <paramref name="tree"/>, a whole path of this system from <c>/</c>, lies on, through
    /// <paramref name="mounts"/>, this system's mounts of that machine's drives: told of where the tree leads, every link on
    /// its way followed, or of its spelling where that cannot be told (<see cref="PathContainment.PlaceOrSpelling"/>) - a WSL
    /// distribution's <c>/home/u/repo</c> leading to <c>/mnt/d/work/repo</c> is <c>D:\work\repo</c>
    /// (<see cref="Hosts.WindowsMountTable.PlaceOf"/>). <see langword="null"/> where no mount of that machine holds it, or
    /// this system keeps none. The one rule of a tree's place the record (<see cref="IdentityOf"/>) and a host's copy's
    /// marker (<see cref="Hosts.TreeMachines.OfAsync"/>) both take, so the two never tell one tree two ways.
    /// </summary>
    /// <param name="fileSystem">Follows the links on the tree's way.</param>
    /// <param name="mounts">This system's table of mounts of the Windows machine's drives, where it keeps one.</param>
    /// <param name="tree">The tree, whole, as this system spells it.</param>
    /// <exception cref="IOException">Its way could not be walked for a reason that says nothing of where it leads.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not walk its way.</exception>
    public static string? WindowsPlaceOf(IFileSystem fileSystem, Hosts.WindowsMountTable? mounts, string tree)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentException.ThrowIfNullOrWhiteSpace(tree);

        // Walked only where this system mounts some place of the Windows machine: elsewhere no tree has a place there.
        return tree.StartsWith('/') && mounts is { Mounts.Count: > 0 }
            ? mounts.PlaceOf(PathContainment.PlaceOrSpelling(fileSystem, tree).Text)
            : null;
    }

    /// <summary>
    /// <paramref name="entry"/> with its tree's place on Windows (<see cref="IdentityOf"/>) where its tree, as this system
    /// spells it, has one: what <see cref="Claim"/> records and every decision of the record compares.
    /// </summary>
    /// <param name="entry">An entry this system makes, its tree spelt as this system spells it.</param>
    public HostCopyEntry Placed(HostCopyEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);

        return entry.Place is null && IdentityOf(entry.Tree) is var identity && !string.Equals(identity, entry.Tree, StringComparison.Ordinal)
            ? entry with { Place = identity }
            : entry;
    }

    /// <summary>
    /// Where this system looks for a tree recorded as <paramref name="tree"/>, with its place on Windows
    /// <paramref name="place"/> where it has one: at whichever of the two is a whole path here, else through this system's
    /// mount of that place (<see cref="Hosts.WindowsMountTable.PathOf"/>), else as spelt - for another system, which
    /// <see cref="Look(string, string)"/> says it cannot tell.
    /// </summary>
    private string Reached(string tree, string? place)
        => new[] { place, tree }.FirstOrDefault(spelt => spelt is not null && System.IO.Path.IsPathFullyQualified(spelt))
            ?? (PlatformPaths.IsWindowsAbsolute(place ?? tree) ? Mounts()?.PathOf(place ?? tree) : null)
            ?? tree;

    /// <summary>
    /// This system's table of mounts of the Windows machine's files, read once for the record where a tree needs it, or
    /// <see langword="null"/> where this system keeps none (<see cref="Hosts.WindowsDriveMounts.Table"/>).
    /// </summary>
    private Hosts.WindowsMountTable? Mounts()
    {
        if (!_mountsRead)
        {
            _mounts = Hosts.WindowsDriveMounts.Table(_fileSystem);
            _mountsRead = true;
        }

        return _mounts;
    }

    /// <summary>
    /// Whether <paramref name="tree"/>, a tree whose copies are kept under <paramref name="name"/>, is on this machine: the
    /// one answer every decision of what a copy is - removed, measured, listed, claimed - is made by. Gone only where that is
    /// seen: its path is whole on this machine, nothing is at it, and the directory it was made in is there to look in - its
    /// parent, or, for an orchestrator's agent's tree (a name of two joined by <see cref="WorktreeAddress.CopySeparator"/>),
    /// its parent's parent where its orchestrator's directory, which goes once its agents are gone, is gone too. Anything
    /// else that is no tree there cannot be told - a path spelt for another system, a directory it was in that is not there
    /// (a volume or a share that is not mounted), one this process may not look in, a file at it, a link at it leading
    /// nowhere that can be looked at - and is never read as gone: a copy is removed for a tree that is gone, and a tree that
    /// only cannot be seen may still be there, using it.
    /// </summary>
    /// <param name="tree">A tree an entry names, as the record spells it.</param>
    /// <param name="name">The name its copies are kept under.</param>
    public TreeLook Look(string tree, string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tree);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        if (!System.IO.Path.IsPathFullyQualified(tree))
        {
            return TreeLook.Untold($"'{tree}' is no whole path on this machine, so it may be another system's spelling of a tree") with { SpeltForAnotherSystem = true };
        }

        var at = System.IO.Path.TrimEndingDirectorySeparator(tree);

        try
        {
            switch (_fileSystem.KindOf(at))
            {
                case PathKind.Directory:
                    return TreeLook.There;

                case PathKind.Link:
                    return _fileSystem.DirectoryExists(at)
                        ? TreeLook.There
                        : TreeLook.Untold($"'{at}' is a link that leads nowhere this machine can look");

                case PathKind.File:
                    return TreeLook.Untold($"a file stands at '{at}', where the tree was");
            }

            // The directories it may have been made in, nearest first: its own parent, then an agent's orchestrator's parent.
            var levels = name.Contains(WorktreeAddress.CopySeparator, StringComparison.Ordinal) ? 2 : 1;
            var holder = at;

            for (var level = 1; level <= levels; level++)
            {
                if (System.IO.Path.GetDirectoryName(holder) is not { Length: > 0 } above)
                {
                    return TreeLook.Untold($"nothing is at '{holder}', and no directory above it can be looked in");
                }

                holder = above;

                var kind = _fileSystem.KindOf(holder);

                if (kind == PathKind.Directory || (kind == PathKind.Link && _fileSystem.DirectoryExists(holder)))
                {
                    return TreeLook.Gone;
                }

                if (kind != PathKind.None)
                {
                    return TreeLook.Untold($"'{holder}', which it was in, is no directory this machine can look in");
                }
            }

            return TreeLook.Untold($"'{holder}', which it was in, is not there either: a volume or a share it was on may not be mounted");
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return TreeLook.Untold($"'{at}' cannot be looked at: {ex.Message.TrimEnd('.')}");
        }
    }

    /// <summary>
    /// Whether two trees are one tree, by which tree each is (<see cref="KeyOf"/>), never by its spelling: one checkout a WSL
    /// distribution spells <c>/mnt/d/work/repo</c> and Windows <c>D:\work\repo</c> is one (<see cref="TreeKeys.Same"/>). A tree
    /// is given as this system spells it, or as <see cref="HostCopyEntry.Identity"/> or <see cref="CopiedFrom.Identity"/> names it.
    /// </summary>
    /// <param name="first">One tree.</param>
    /// <param name="second">The other.</param>
    /// <exception cref="IOException">The way of either could not be walked for a reason that says nothing of where it leads.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not walk the way of either.</exception>
    public bool SameTree(string first, string second)
        => TreeKeys.Same(KeyOf(first), KeyOf(second));

    /// <summary>
    /// Which tree <paramref name="tree"/> is, as a key two trees share exactly where <see cref="SameTree"/> tells them one:
    /// what a reader matching many trees against many looks each up by, each told once, so the match is linear in how many
    /// there are (<see cref="TreeKeys"/>). <see langword="null"/> for a tree nothing here tells one with any. The one rule two
    /// trees are told one by: a whole path of this system - and on a WSL distribution a place of the Windows machine, reached
    /// through this system's mount of it (<see cref="Hosts.WindowsMountTable.PathOf"/>), so Windows' <c>D:\work\link</c> and the
    /// distribution's <c>/mnt/d/work/link</c> are keyed alike - by where it leads, every link on its way followed once, a
    /// Windows junction among them (<see cref="PathContainment.PlaceOrSpelling"/>), and where that lies on a mount of the
    /// Windows machine's drive by that place (<see cref="WindowsPlaceOf"/>), as Windows compares places, whatever the letter
    /// case and either separator; a place of the Windows machine no mount here reaches, by its spelling, as Windows compares
    /// it. A place by a drive letter that stands for another is that other's, on either system
    /// (<see cref="Hosts.TreeMachines.ByItsLetter"/>), so one checkout spelt <c>S:\repo</c> and <c>D:\work\repo</c> is one tree;
    /// it is read so here alone, never recorded so, for the release before this one compares what is recorded as spelt. A whole path whose way leads nowhere, or past a place on it that cannot be seen past (a share or a drive that does
    /// not answer) - what the walk alone says - is keyed as spelt, apart from every walked one, carrying why
    /// (<see cref="TreeKey.Unwalkable"/>): one with only the same spelling, as the one rule tells two spelt alike one. Never
    /// raised for it: what each caller does with such a tree is look at it next, and that look says why it cannot be told
    /// (<see cref="Look(string, string)"/>) - the record's own reads (<c>Marked</c>, <c>HolderAmong</c>) and a removal's
    /// choice of copies leave it, the listing lists it untold, and a removal's read again under the lock says the walk
    /// failure and leaves the copy, refused - never that another worktree claimed it since.
    /// </summary>
    /// <param name="tree">The tree, as this system spells it, or as an entry names it (<see cref="HostCopyEntry.Identity"/>).</param>
    /// <exception cref="IOException">Its way could not be walked for a reason that says nothing of where it leads.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not walk its way.</exception>
    public TreeKey? KeyOf(string tree)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tree);

        var windows = PlatformPaths.IsWindowsAbsolute(tree) && !System.IO.Path.IsPathFullyQualified(tree);

        // A place of the Windows machine, read here through this system's mount of it where one reaches it.
        if ((windows ? Mounts()?.PathOf(tree) : System.IO.Path.IsPathFullyQualified(tree) ? tree : null) is not { } path)
        {
            return windows ? OnWindows(tree) : null;
        }

        var led = PathContainment.PlaceOrSpelling(_fileSystem, path);

        if (led.Why is { } why)
        {
            return new TreeKey(TreeKey.Unwalked + led.Text, _pathComparison) { Unwalkable = why };
        }

        return led.Text.StartsWith('/') && Mounts() is { } mounts && mounts.PlaceOf(led.Text) is { } place
            ? OnWindows(place)
            : new TreeKey(TreeKey.Walked + _lettered(led.Text), _pathComparison);

        TreeKey OnWindows(string place)
            => new(TreeKey.OfWindows + PlatformPaths.WindowsPlaceBelow(_lettered(place), []), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>A reader's keys of trees, each tree told once however often it is asked (<see cref="KeyOf"/>).</summary>
    public TreeKeys Keys() => new(this);

    /// <summary>
    /// The copies recorded under the name <paramref name="worktree"/> that the removal of the worktree at
    /// <paramref name="tree"/> deals with, by its one reading of whose a copy is (<see cref="TreeKeys.Spared"/>), the record
    /// read through <paramref name="records"/>: each it removes - its own tree's, or another's seen to be gone - and each
    /// whose tree cannot be told gone or there, looked at and untold or a way the system fails to walk, with what was met;
    /// another tree's that is there is neither. The one reading of them, for the removal's locks
    /// (<see cref="HostCopyRemover.RemovalLocks"/>) and for what a deletion says is left of them; tree keys told once each,
    /// linear in the entries, the worktree's own tree only where a copy under its name is recorded (<see cref="TreeKeys.OwnOf"/>).
    /// </summary>
    /// <param name="layout">The repository.</param>
    /// <param name="worktree">The name the copies are kept under.</param>
    /// <param name="tree">The worktree's own tree.</param>
    /// <param name="records">What the deletion has read already.</param>
    /// <exception cref="HarnessException">The record cannot be read, as <see cref="Holdings"/> says it.</exception>
    /// <exception cref="IOException">The way to the worktree's own tree cannot be walked, as met (<see cref="KnownCauses.FileFailure"/>).</exception>
    public RemovalCopies RemovalCopiesOf(HarnessLayout layout, string worktree, string tree, RemovalRecords records)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(worktree);
        ArgumentException.ThrowIfNullOrWhiteSpace(tree);
        ArgumentNullException.ThrowIfNull(records);

        var keys = Keys();
        var recorded = records.CopiesOf(this, layout).Under(worktree);
        var own = keys.OwnOf(tree, recorded);
        var removed = new List<HostCopyEntry>();
        var untold = new List<UntoldCopy>();

        foreach (var entry in recorded)
        {
            // One whose tree's way cannot be walked keeps no other from being told.
            try
            {
                switch (keys.Spared(own, entry))
                {
                    case null:
                        removed.Add(entry);
                        break;

                    case { Presence: TreePresence.Untold } look:
                        untold.Add(new UntoldCopy(entry, look.Why, Failure: null));
                        break;
                }
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                untold.Add(new UntoldCopy(entry, ex.Message, ex));
            }
        }

        return new RemovalCopies(removed, untold);
    }

    /// <summary>
    /// Records <paramref name="entry"/>'s copy as its tree's, before a sync writes into it - unless another worktree
    /// that still exists holds it, or one that cannot be told to be gone (<see cref="Look(string, string)"/>), which is said
    /// instead, and nothing recorded. An entry of a tree that is seen to be gone is taken over.
    /// </summary>
    /// <param name="layout">The repository.</param>
    /// <param name="entry">The copy a sync is about to make, or bring in step.</param>
    /// <returns>The worktree that holds the copy, and what looking for it found; or <see langword="null"/> once it is recorded.</returns>
    /// <exception cref="HarnessException">
    /// The record cannot be read or written, a file failure the harness met (<see cref="HarnessExit.FileFailed"/>); or it
    /// does not read as this build's JSON, a damaged record: refused (<see cref="HarnessExit.Refused"/>) - another process's
    /// update of it is waited for as long as that process holds it (<see cref="MachineWideFile.Window"/>), never refused.
    /// </exception>
    public RecordedHolder? Claim(HarnessLayout layout, HostCopyEntry entry)
    {
        entry = Placed(entry);

        RecordedHolder? holder = null;

        Change(layout, entries =>
        {
            holder = HolderAmong(entries, entry);

            if (holder is not null || (entries.Contains(entry) && entries.Count(kept => kept.SameCopy(entry)) == 1))
            {
                return entries;
            }

            return [.. entries.Where(kept => !kept.SameCopy(entry)), entry];
        });

        return holder;
    }

    /// <summary>
    /// The worktree that holds <paramref name="entry"/>'s copy, which <see cref="Claim"/> would refuse it for, or
    /// <see langword="null"/> where it would record it - read, and nothing recorded: what a dry run of a sync asks, so it is
    /// refused where the sync would be.
    /// </summary>
    /// <param name="layout">The repository.</param>
    /// <param name="entry">The copy a sync would make, or bring in step.</param>
    /// <exception cref="HarnessException">
    /// The record cannot be read, a file failure the harness met (<see cref="HarnessExit.FileFailed"/>); or it does not read
    /// as this build's JSON, a damaged record: refused (<see cref="HarnessExit.Refused"/>) - another process's update of it is
    /// waited for as long as that process holds it (<see cref="MachineWideFile.Window"/>), never refused.
    /// </exception>
    public RecordedHolder? Holder(HarnessLayout layout, HostCopyEntry entry)
        => HolderAmong(All(layout), Placed(entry));

    /// <summary>
    /// Of <paramref name="entries"/>, another worktree that holds <paramref name="entry"/>'s copy and is not seen to be gone -
    /// there still, or not to be told - with what looking for it found: the one rule <see cref="Claim"/> records by and
    /// <see cref="Holder"/> reads by. Trees are compared by which each is (<see cref="HostCopyEntry.Identity"/>), as a host's
    /// copy's marker is: a worktree's checkout synced from Windows and from its WSL is one tree, whichever recorded it last.
    /// </summary>
    private RecordedHolder? HolderAmong(IReadOnlyList<HostCopyEntry> entries, HostCopyEntry entry)
    {
        foreach (var kept in entries.Where(kept => kept.SameCopy(entry) && !SameTree(kept.Identity(), entry.Identity())))
        {
            if (Look(kept) is { Presence: not TreePresence.Gone } look)
            {
                return new RecordedHolder(kept.Tree, look);
            }
        }

        return null;
    }

    /// <summary>
    /// Whose copy a host's copy is, as its own marker says (<paramref name="marked"/>), to a sync about to write into it
    /// from <paramref name="asking"/>: that tree's own; one whose marker names no tree - a release from before trees were
    /// recorded wrote it - which the first sync makes its own; one of a tree of this machine seen to be gone, taken over; or
    /// another tree's that is not seen to be gone, with what looking for it found, which the sync is refused. The rule
    /// <see cref="Claim"/> records by, read from the copy itself: a tree whose record is not this one's - a separate clone of
    /// the repository, its own main checkout, naming the same copy - is told by it too, and so is another machine's tree,
    /// which this machine cannot look for and never reads as gone.
    /// </summary>
    /// <param name="marked">What the copy's marker says it is a copy of, or <see langword="null"/> where it says nothing.</param>
    /// <param name="asking">
    /// The tree a sync is about to write into the copy from, and the machine it lies on (<see cref="Hosts.TreeMachines.OfAsync"/>).
    /// </param>
    /// <param name="machineUntold">
    /// Why the machine <paramref name="asking"/>'s tree lies on could not be told, so that it is recorded as this system's
    /// (<see cref="Hosts.TreeOfMachine.MachineUntold"/>); said for a copy another machine marked.
    /// </param>
    /// <remarks>
    /// A tree is compared by which tree it is (<see cref="CopiedFrom.Identity"/>), never by its spelling, and a machine by what
    /// tells it from every other (<see cref="Hosts.TreeMachines"/>), never by its name: one checkout synced from Windows, as
    /// <c>D:\work\repo</c>, and from its WSL, as <c>/mnt/d/work/repo</c>, is one tree of one machine, whatever WSL's
    /// configuration names it.
    /// </remarks>
    public MarkedCopy Marked(CopiedFrom? marked, CopiedFrom asking, string? machineUntold = null)
    {
        ArgumentNullException.ThrowIfNull(asking);

        if (marked is null)
        {
            return new MarkedCopy(MarkedStanding.Unnamed, null);
        }

        // A machine is told by its identifier, in either case; a marker naming none was written by a release that recorded
        // the tree alone, and is read as this machine's.
        var here = marked.Machine is null || asking.Machine is null || string.Equals(marked.Machine, asking.Machine, StringComparison.OrdinalIgnoreCase);

        if (here && SameTree(marked.Identity, asking.Identity))
        {
            return new MarkedCopy(MarkedStanding.Own, null);
        }

        if (!here)
        {
            return new MarkedCopy(
                MarkedStanding.Held,
                new RecordedHolder(
                    marked.Tree,
                    TreeLook.Untold(machineUntold is null
                        ? "it is another machine's, which this machine cannot look for"
                        : $"which machine this tree lies on cannot be told here: {machineUntold}") with { OfAnotherMachine = true, MachineUntold = machineUntold is not null }));
        }

        // Looked for as this system reaches it: by its place on Windows, or as spelt, where either is whole here, and else
        // through this system's mount of that place; spelt for another system where none reaches it.
        var at = Reached(marked.Tree, marked.Place);
        var look = Look(at, System.IO.Path.GetFileName(System.IO.Path.TrimEndingDirectorySeparator(at)) is { Length: > 0 } leaf ? leaf : at);

        return new MarkedCopy(look.Presence == TreePresence.Gone ? MarkedStanding.TakenOver : MarkedStanding.Held, new RecordedHolder(marked.Tree, look));
    }

    /// <summary>
    /// Stops recording each of <paramref name="entries"/>, once its copy is gone or is not the harness's to remove: in one
    /// write, however many there are, each looked up - so a removal of many copies changes the record once, linear in its
    /// entries, never once a copy.
    /// </summary>
    /// <param name="layout">The repository.</param>
    /// <param name="entries">The copies.</param>
    /// <exception cref="HarnessException">
    /// The record cannot be read or written, a file failure the harness met (<see cref="HarnessExit.FileFailed"/>); or it
    /// does not read as this build's JSON, a damaged record: refused (<see cref="HarnessExit.Refused"/>) - another process's
    /// update of it is waited for as long as that process holds it (<see cref="MachineWideFile.Window"/>), never refused.
    /// </exception>
    public void Forget(HarnessLayout layout, IReadOnlyCollection<HostCopyEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);

        if (entries.Count == 0)
        {
            return;
        }

        var gone = entries.ToHashSet();

        Change(layout, kept => [.. kept.Where(entry => !gone.Contains(entry))]);
    }

    /// <summary>
    /// Every copy recorded now, read once and indexed by the copy each is - the same directory on the same host
    /// (<see cref="HostCopyEntry.SameCopy"/>) - and by the name it is kept under, so a reader asking after many copies, or many
    /// worktrees, looks each up: what a removal reads again once it holds every copy it removes, and what a deletion of many
    /// trees reads once for all of them (<see cref="Worktrees.RemovalRecords"/>), linear in the entries however many it removes.
    /// </summary>
    /// <param name="layout">The repository.</param>
    /// <exception cref="HarnessException">
    /// The record cannot be read, a file failure the harness met (<see cref="HarnessExit.FileFailed"/>); or it does not read
    /// as this build's JSON, a damaged record: refused (<see cref="HarnessExit.Refused"/>) - another process's update of it is
    /// waited for as long as that process holds it (<see cref="MachineWideFile.Window"/>), never refused.
    /// </exception>
    public RecordedCopies Holdings(HarnessLayout layout) => new(All(layout));

    /// <summary>Every copy recorded under the name <paramref name="worktree"/>, of whichever tree.</summary>
    /// <param name="layout">The repository.</param>
    /// <param name="worktree">The name the copies are kept under.</param>
    /// <exception cref="HarnessException">
    /// The record cannot be read, a file failure the harness met (<see cref="HarnessExit.FileFailed"/>); or it does not read
    /// as this build's JSON, a damaged record: refused (<see cref="HarnessExit.Refused"/>) - another process's update of it is
    /// waited for as long as that process holds it (<see cref="MachineWideFile.Window"/>), never refused.
    /// </exception>
    public IReadOnlyList<HostCopyEntry> Of(HarnessLayout layout, string worktree)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(worktree);

        return Holdings(layout).Under(worktree);
    }

    /// <summary>
    /// Every copy recorded, of whichever worktree, in the order they were recorded: read under the record's mutex, so no
    /// change of it is under way. Where no record stands there is none, and no mutex is asked for - which is named by where the
    /// record's directory leads (<see cref="RecordMutex.NamesOf"/>) - so a question of a repository no sync recorded a copy
    /// in walks no way: one being made this moment is answered as a moment before.
    /// </summary>
    /// <param name="layout">The repository.</param>
    /// <exception cref="HarnessException">
    /// The record cannot be read, a file failure the harness met (<see cref="HarnessExit.FileFailed"/>); or it does not read
    /// as this build's JSON, a damaged record: refused (<see cref="HarnessExit.Refused"/>) - another process's update of it is
    /// waited for as long as that process holds it (<see cref="MachineWideFile.Window"/>), never refused.
    /// </exception>
    public IReadOnlyList<HostCopyEntry> All(HarnessLayout layout)
    {
        var path = PathOf(layout);

        return NoneStands(path) ? [] : MachineWideFile.Update(_fileSystem, System.IO.Path.GetFullPath(path), MachineWideFile.Window, () => Read(path));
    }

    /// <summary>
    /// Every copy recorded of a tree at <paramref name="directory"/>, or inside it: as it is spelt, or where it leads, for a
    /// tree is recorded as git names it, its links resolved, and a directory on the way may be a link.
    /// </summary>
    /// <param name="layout">The repository.</param>
    /// <param name="directory">The directory, a whole path of this machine, whether or not it is there still.</param>
    /// <param name="records">What the deletion this is asked for has read already.</param>
    /// <exception cref="HarnessException">As <see cref="All"/> says.</exception>
    /// <exception cref="UntoldPathException">Where the directory leads cannot be told past a place.</exception>
    public IReadOnlyList<HostCopyEntry> Under(HarnessLayout layout, string directory, RemovalRecords records)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        ArgumentNullException.ThrowIfNull(records);

        var all = records.CopiesOf(this, layout).All;

        if (all.Count == 0)
        {
            return all;
        }

        var leadsTo = _fileSystem.ResolveLinks(directory);

        return [.. all.Where(entry => PathContainment.IsInsideOrSame(directory, entry.Tree, _pathComparison) || PathContainment.IsInsideOrSame(leadsTo, entry.Tree, _pathComparison))];
    }

    /// <summary>
    /// How the record's file stands now, or <see langword="null"/> where none does or it cannot be looked at: what a reader that
    /// keeps what it read asks before it takes the record for what it was (<see cref="Worktrees.RemovalRecords"/>). Every change
    /// of the record writes its file anew, one of an entry's place beside it among them.
    /// </summary>
    /// <param name="layout">The repository.</param>
    public FileStanding? Standing(HarnessLayout layout)
    {
        try
        {
            return _fileSystem.StandingOf(PathOf(layout));
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return null;
        }
    }

    /// <summary>Whether nothing is at <paramref name="path"/>, as seen; one that cannot be looked at is read, and what refuses it said by that.</summary>
    private bool NoneStands(string path)
    {
        try
        {
            return _fileSystem.KindOf(path) == PathKind.None;
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return false;
        }
    }

    private void Change(HarnessLayout layout, Func<IReadOnlyList<HostCopyEntry>, IReadOnlyList<HostCopyEntry>> change)
    {
        var path = PathOf(layout);

        MachineWideFile.Update(_fileSystem, System.IO.Path.GetFullPath(path), MachineWideFile.Window, () =>
        {
            var before = Read(path);
            var after = change(before);

            if (after.SequenceEqual(before))
            {
                return 0;
            }

            MachineWideFile.Written(
                $"The record of which hosts hold a copy of which worktree, '{path}',",
                "Until it can be, no worktree is synced to a host, nor has its copies there removed.",
                () =>
                {
                    _fileSystem.CreateDirectory(layout.HostCopiesDirectory);

                    if (!_fileSystem.FileExists(layout.HostCopiesIgnoreFile))
                    {
                        _fileSystem.WriteAllTextAtomic(layout.HostCopiesIgnoreFile, HarnessLayout.SelfIgnoreRule, CancellationToken.None);
                    }

                    // Each entry's place beside the record first, never in it: a build before this one reads the record strictly.
                    BesideRecord.Write(
                        _fileSystem,
                        path,
                        PlacesKind,
                        [.. after.Where(entry => entry.Place is not null).Select(entry => new PlaceOfCopy(entry.Worktree, entry.Host, entry.Path, entry.Tree, entry.Place!))],
                        () => JsonStateFile.Write(_fileSystem, path, new Document(after), CancellationToken.None, Options),
                        CancellationToken.None);
                });

            return 0;
        });
    }

    /// <summary>
    /// Every copy the record at <paramref name="path"/> holds. Never read as empty where it cannot be read, as the run lock
    /// never is: an empty record forgets every copy it held, and a worktree deleted then leaves its copies on the hosts with
    /// nothing left that knows where they are.
    /// </summary>
    /// <exception cref="HarnessException">
    /// The record is there and the disk would not give it, a file failure the harness met (<see cref="HarnessExit.FileFailed"/>);
    /// or it does not read as this build's JSON (<see cref="HarnessExit.Refused"/>).
    /// </exception>
    private IReadOnlyList<HostCopyEntry> Read(string path)
    {
        var entries = MachineWideFile.Read<Document>(_fileSystem, path, Unreadable(path), Unparsed)?.Copies ?? [];

        if (entries.Count == 0)
        {
            return entries;
        }

        // Indexed once as read, each entry's place looked up: linear in how many there are.
        var places = BesideRecord.Indexed<PlaceOfCopy, (string, string, string, string)>(
            _fileSystem,
            path,
            PlacesKind,
            place => (place.Worktree, place.Host, place.Path, place.Tree),
            PlacesUnreadable(path));

        return [.. entries.Select(entry => places.Of(PlaceKey(entry)) is { } place ? entry with { Place = place.Place } : entry)];
    }

    /// <summary>The refusal of <paramref name="file"/> - the record or the one beside it - where it cannot be read.</summary>
    private static Func<Exception, string> Unreadable(string file)
        => ex => $"'{file}' records which hosts hold a copy of which worktree, and it cannot be read: {ReportText.Sentence(ex.Message)} "
            + "No worktree is synced to a host, nor has its copies there removed, until it can.";

    /// <summary>
    /// The refusal of the file beside the record at <paramref name="record"/> keeping its copies' places, where it cannot be
    /// read: named as that file, never as the record, whose remedy is not its own (<see cref="BesideRecord.Removing"/>).
    /// </summary>
    private static Func<Exception, string> PlacesUnreadable(string record)
        => ex => $"'{BesideRecord.FileOf(record, PlacesKind)}' keeps the places on Windows of the copies '{record}' records, and it cannot be read: "
            + $"{ReportText.Sentence(ex.Message)} No worktree is synced to a host, nor has its copies there removed, until it can.";

    /// <summary>What to do about the record where it does not read as this build's JSON - and only there.</summary>
    private const string Unparsed = "Delete it to forget the copies it records, each of which then stays on its host for you to remove.";

    /// <summary>What the file beside the record holds, as its name says it (<see cref="BesideRecord.FileOf"/>): each entry's place (<see cref="HostCopyEntry.Place"/>).</summary>
    public const string PlacesKind = "places";

    private static string Whole(string path) => System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetFullPath(path));

    /// <summary>The record as it is written.</summary>
    /// <param name="Copies">Every copy recorded.</param>
    private sealed record Document(IReadOnlyList<HostCopyEntry> Copies);

    /// <summary>The entry a place beside the record names, by its four members, each as written: what the places are indexed by as read.</summary>
    private static (string Worktree, string Host, string Path, string Tree) PlaceKey(HostCopyEntry entry) => (entry.Worktree, entry.Host, entry.Path, entry.Tree);

    /// <summary>One entry's place, as the file beside the record keeps it (<see cref="HostCopyEntry.Place"/>), naming the entry by its four members.</summary>
    /// <param name="Worktree">The entry's worktree name.</param>
    /// <param name="Host">The entry's host.</param>
    /// <param name="Path">The entry's copy on that host.</param>
    /// <param name="Tree">The entry's tree, as the system that synced it spells it.</param>
    /// <param name="Place">The tree as the Windows machine it lies on names it.</param>
    private sealed record PlaceOfCopy(string Worktree, string Host, string Path, string Tree, string Place);
}

/// <summary>
/// The copies a record holds, as one read of it gave them, each looked up by the copy it is - the same directory on the same
/// host (<see cref="HostCopyEntry.SameCopy"/>), the first recorded where two are one (<see cref="HostCopyRecord.Holdings"/>) -
/// or by the name it is kept under, each as recorded.
/// </summary>
public sealed class RecordedCopies
{
    // Keyed by the one rule of which entries record the same copy, so this index and SameCopy can never tell copies apart differently.
    private readonly Dictionary<HostCopyEntry, HostCopyEntry> _byCopy = new(HostCopyEntry.Copies);
    private readonly ILookup<string, HostCopyEntry> _byName;

    /// <summary>Indexes <paramref name="entries"/> once.</summary>
    /// <param name="entries">The record's entries, in the order they were recorded.</param>
    public RecordedCopies(IReadOnlyList<HostCopyEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        All = entries;

        foreach (var entry in entries)
        {
            _byCopy.TryAdd(entry, entry);
        }

        _byName = entries.ToLookup(entry => entry.Worktree, StringComparer.Ordinal);
    }

    /// <summary>Every copy recorded, in the order they were recorded.</summary>
    public IReadOnlyList<HostCopyEntry> All { get; }

    /// <summary>Every copy recorded under the name <paramref name="worktree"/>, of whichever tree, in the order they were recorded.</summary>
    /// <param name="worktree">The name the copies are kept under.</param>
    public IReadOnlyList<HostCopyEntry> Under(string worktree)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(worktree);

        return [.. _byName[worktree]];
    }

    /// <summary>
    /// The entry recorded for <paramref name="entry"/>'s copy - the same directory on the same host - of whichever tree, or
    /// <see langword="null"/> where none is.
    /// </summary>
    /// <param name="entry">An entry read before.</param>
    public HostCopyEntry? Holding(HostCopyEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);

        return _byCopy.GetValueOrDefault(entry);
    }
}

/// <summary>
/// Which tree a tree is, as <see cref="HostCopyRecord.KeyOf"/> tells it: two keys are equal exactly where
/// <see cref="HostCopyRecord.SameTree"/> tells their trees one, so a reader matching many trees looks each up.
/// </summary>
public sealed class TreeKey : IEquatable<TreeKey>
{
    /// <summary>What begins the key of a whole path of this system, by where it leads.</summary>
    internal const string Walked = "p:";

    /// <summary>What begins the key of a whole path of this system whose way could not be walked, by its spelling.</summary>
    internal const string Unwalked = "s:";

    /// <summary>What begins the key of a place of the Windows machine this system cannot reach as a path.</summary>
    internal const string OfWindows = "w:";

    private readonly string _text;
    private readonly StringComparison _comparison;

    internal TreeKey(string text, StringComparison comparison)
    {
        _text = text;
        _comparison = comparison;
    }

    /// <summary>
    /// Why the tree's way could not be walked, where it could not, so it is keyed as spelt; <see langword="null"/> where it was,
    /// or is no path of this system. Never part of the key: two keys are equal by what they key.
    /// </summary>
    public string? Unwalkable { get; internal init; }

    public bool Equals(TreeKey? other)
        => other is not null && other._comparison == _comparison && string.Equals(_text, other._text, _comparison);

    public override bool Equals(object? obj) => Equals(obj as TreeKey);

    public override int GetHashCode() => HashCode.Combine(_comparison, StringComparer.FromComparison(_comparison).GetHashCode(_text));
}

/// <summary>
/// A reader's keys of trees (<see cref="HostCopyRecord.KeyOf"/>), each tree told once - its way walked once - however often
/// it is asked: for one listing or one removal, never kept past it, as a tree may be moved between two.
/// </summary>
/// <param name="record">Tells each tree.</param>
public sealed class TreeKeys(HostCopyRecord record)
{
    private readonly Dictionary<string, TreeKey?> _told = new(StringComparer.Ordinal);

    /// <summary>
    /// Whether <paramref name="first"/> and <paramref name="second"/>, two trees' keys, are one tree: the one reading of two
    /// keys, every reader of them taking it - a tree nothing here tells one with any (<see langword="null"/>) is one with none,
    /// not even another such.
    /// </summary>
    /// <param name="first">One tree's key.</param>
    /// <param name="second">The other's.</param>
    public static bool Same(TreeKey? first, TreeKey? second) => first is not null && first.Equals(second);

    /// <summary>The key of <paramref name="tree"/>, told the first time it is asked.</summary>
    /// <param name="tree">The tree, as this system spells it, or as an entry names it.</param>
    /// <exception cref="IOException">Its way could not be walked for a reason that says nothing of where it leads.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not walk its way.</exception>
    public TreeKey? Of(string tree)
    {
        if (!_told.TryGetValue(tree, out var key))
        {
            key = record.KeyOf(tree);
            _told[tree] = key;
        }

        return key;
    }

    /// <summary>
    /// The key of a worktree's own tree, <paramref name="tree"/>, beside <paramref name="recorded"/>, the copies recorded
    /// under its name: told only where one is - what a copy is told its own or another's by - so a deletion with none walks
    /// nothing of it, and a way the system fails to walk never ends one that has no copy to tell; <see langword="null"/>
    /// there, or where there is no tree. The one rule of every reader that deals with a deletion's copies, its locks
    /// (<see cref="Worktrees.IHostCopyRemover.RemovalLocks"/>), its removal and what a deletion says is left
    /// (<see cref="Spared"/>).
    /// </summary>
    /// <param name="tree">The worktree's own tree, as this system spells it; <see langword="null"/> where there is none to tell.</param>
    /// <param name="recorded">The copies recorded under the worktree's name.</param>
    /// <exception cref="IOException">Its way could not be walked for a reason that says nothing of where it leads.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not walk its way.</exception>
    public TreeKey? OwnOf(string? tree, IReadOnlyCollection<HostCopyEntry> recorded)
    {
        ArgumentNullException.ThrowIfNull(recorded);

        return tree is null || recorded.Count == 0 ? null : Of(tree);
    }

    /// <summary>
    /// What spares <paramref name="entry"/>, a copy recorded under a deleted worktree's name, from that deletion - the one
    /// reading of whose such a copy is: <see langword="null"/> where it is the deletion's to remove, the copy of the
    /// worktree's own tree (<paramref name="own"/>), or of another tree kept under the same name that is seen to be gone,
    /// as the last thing that knows its copies are there; else what looking at that other tree found - there, its copy left
    /// for it, or not to be told, which keeps the copy recorded and refuses its removal, for a tree that cannot be seen may
    /// still be there, using it. Read by the deletion's locks (<see cref="Worktrees.IHostCopyRemover.RemovalLocks"/>), its
    /// removal - as it first looks at each copy and again once it holds them - and by what a deletion of an agent says is
    /// left of a tree, its dry run's among them.
    /// </summary>
    /// <param name="own">The key of the deleted worktree's own tree (<see cref="OwnOf"/>).</param>
    /// <param name="entry">A copy recorded under the worktree's name.</param>
    /// <exception cref="IOException">The way of the tree the entry names could not be walked for a reason that says nothing of where it leads.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not walk that way.</exception>
    public TreeLook? Spared(TreeKey? own, HostCopyEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);

        if (Same(own, Of(entry.Identity())))
        {
            return null;
        }

        var look = record.Look(entry);

        return look.Presence == TreePresence.Gone ? null : look;
    }
}
