using System.Diagnostics;
using DssHarness.Core.Anchors;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Mutations;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Sync;

namespace DssHarness.Core.Orchestration;

/// <summary>How a path both trees changed is resolved: the one decision, whichever command meets it.</summary>
internal enum TwoChangeRule
{
    /// <summary>As text, which nobody asked to have merged: what a merge gives is measured and said, and the path is refused.</summary>
    Refused,

    /// <summary>As text, named with <see cref="FoldAllowances.MergeOption"/>: a clean merge of it is taken.</summary>
    Text,

    /// <summary>The arm registry: merged by arm, unasked, and never by line.</summary>
    Arms,

    /// <summary>An anchor registry, which changes only through the rows an agent files: never merged.</summary>
    Never,
}

/// <summary>
/// What decides how a path both trees changed is resolved: the arm registry's path, the anchor registries', and the paths
/// named with <see cref="FoldAllowances.MergeOption"/>; and the configuration a merged arm registry is judged by.
/// </summary>
/// <param name="ArmRegistry">The configured arm registry, as git names it; null where the repository declares none.</param>
/// <param name="AnchorRegistries">The anchor registries, as git names them.</param>
/// <param name="Merge">The paths named with <see cref="FoldAllowances.MergeOption"/>, as git names them.</param>
/// <param name="Context">The repository and the configuration the command loaded.</param>
internal sealed record TwoChangePolicy(string? ArmRegistry, IReadOnlySet<string> AnchorRegistries, IReadOnlySet<string> Merge, HarnessContext Context)
{
    /// <summary>
    /// Whether a step of a run asks rather than a person: a change in a file git was told not to look at in the main tree,
    /// which is taken for a person's, is then neither merged nor handed, whatever the step names. Only a person gives it.
    /// </summary>
    public bool ByRun { get; init; }

    /// <summary>The policy of a command run in <paramref name="context"/> that was given <paramref name="merge"/>.</summary>
    /// <param name="context">The repository and its configuration.</param>
    /// <param name="merge">The paths named with <see cref="FoldAllowances.MergeOption"/>, as they were typed.</param>
    public static TwoChangePolicy Of(HarnessContext context, IEnumerable<string> merge)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(merge);

        return new TwoChangePolicy(
            context.Config.Mutations.Registry is { Length: > 0 } registry ? PathPatterns.Normalize(registry) : null,
            new[] { context.Config.Anchors.PendingAnchorsPath, context.Config.Anchors.DoneAnchorsPath }.Select(PathPatterns.Normalize).ToHashSet(StringComparer.Ordinal),
            merge.Select(PathPatterns.Normalize).ToHashSet(StringComparer.Ordinal),
            context);
    }

    /// <summary>
    /// This policy with each path named to be merged under the one name its file is weighed under, where two of them differ in
    /// case alone and are one file: either is taken.
    /// </summary>
    /// <param name="weighedAs">The name each such path is weighed under.</param>
    public TwoChangePolicy Under(IReadOnlyDictionary<string, string> weighedAs)
        => this with { Merge = Merge.Select(path => weighedAs.GetValueOrDefault(path, path)).ToHashSet(StringComparer.Ordinal) };

    /// <summary>How <paramref name="path"/> is resolved where both trees changed it.</summary>
    /// <param name="path">The path, as git names it.</param>
    public TwoChangeRule RuleFor(string path)
        => string.Equals(path, ArmRegistry, StringComparison.Ordinal) ? TwoChangeRule.Arms
            : AnchorRegistries.Contains(path) ? TwoChangeRule.Never
            : Merge.Contains(path) ? TwoChangeRule.Text
            : TwoChangeRule.Refused;

    /// <summary>
    /// Each path named with <see cref="FoldAllowances.MergeOption"/> that can never be merged by line, whatever the command weighs - an
    /// anchor registry, the arm registry - with why it is refused, in order.
    /// </summary>
    public IEnumerable<(string Path, string Why)> NamedNeverMerged()
        => Merge.Order(StringComparer.Ordinal).Select(path => (Path: path, Why: RuleFor(path) switch
        {
            TwoChangeRule.Never => $"{FoldAllowances.MergeOption} '{path}' names an anchor registry, which a fold changes only through the rows the agent files, never as a file",
            TwoChangeRule.Arms => $"{FoldAllowances.MergeOption} '{path}' names the arm registry, which is merged by arm without it and never by line: drop it",
            _ => null,
        })).Where(named => named.Why is not null).Select(named => (named.Path, named.Why!));

    /// <summary>The paths named with <see cref="FoldAllowances.MergeOption"/> that a merge by line could be taken for, in order.</summary>
    public IEnumerable<string> NamedAsText() => Merge.Where(path => RuleFor(path) == TwoChangeRule.Text).Order(StringComparer.Ordinal);
}

/// <summary>One side of a path: a blob git holds, a file on disk, or bytes in hand; whether it could be run; and whether it is a link.</summary>
/// <param name="Content">What it holds.</param>
/// <param name="Executable">Whether it could be run, where the platform keeps such a bit; never on one that keeps none.</param>
/// <param name="Link">
/// Whether it is a link, or is reached through one along its path: no file to merge - what it leads to is its content -
/// and one a merge written there would land outside its tree through.
/// </param>
internal sealed record TwoChangeSide(GitContent Content, bool Executable, bool Link);

/// <summary>What both trees held at a path, as far as the command that asks knows it: one of the two kinds below, and no other.</summary>
internal abstract record TwoChangeAncestor
{
    private TwoChangeAncestor(bool executable) => Executable = executable;

    /// <summary>Whether it could be run, where the platform keeps such a bit.</summary>
    public bool Executable { get; }

    /// <summary>What a commit holds at the path: the agent's base, for a path it shares nothing for.</summary>
    /// <param name="Blob">The blob the commit holds there.</param>
    /// <param name="Executable">Whether the commit's entry is one that can be run.</param>
    /// <param name="Link">Whether the commit's entry is a link, whose blob is where it leads and no file's content.</param>
    public sealed record Committed(string Blob, bool Executable, bool Link) : TwoChangeAncestor(Executable);

    /// <summary>
    /// What the agent's seed records as shared at the path: the digest of the bytes both trees held, which are kept beside
    /// the seed, or looked for in the main tree's history where a build that kept none recorded them.
    /// </summary>
    /// <param name="Digest">The SHA-256 the seed records.</param>
    /// <param name="Executable">Whether the seed records the file as one that can be run.</param>
    public sealed record Shared(string Digest, bool Executable) : TwoChangeAncestor(Executable);
}

/// <summary>A path both trees changed, with its three versions, asked what a merge of them gives.</summary>
/// <param name="Path">The path, as git names it.</param>
/// <param name="Ancestor">What both held; null where neither held a file there.</param>
/// <param name="Ours">The side the merge is made into: the main tree's.</param>
/// <param name="Theirs">The side merged in: the agent's.</param>
/// <param name="Tree">The work tree whose attributes and configuration say how the path is stored and checked out: the one the merge is written into.</param>
internal sealed record TwoChangeAsk(string Path, TwoChangeAncestor? Ancestor, TwoChangeSide Ours, TwoChangeSide Theirs, string Tree);

/// <summary>
/// Why no three-way merge of a path is offered: a closed list, each reason one member with its sentence, so every command
/// that meets such a path words it alike.
/// </summary>
internal sealed record NoMerge
{
    private NoMerge(string said) => Said = said;

    /// <summary>The reason, to end the sentence "no three-way merge is offered: ".</summary>
    public string Said { get; }

    /// <summary>Neither tree held a file at the path before: there is nothing to merge from.</summary>
    public static NoMerge BothMade { get; } = new("both trees made it, and neither held a file there before");

    /// <summary>
    /// Both trees made a path merged with nothing both held - the arm registry - one so that it can be run and one not:
    /// with nothing before, neither bit is a change, and nothing says which is meant.
    /// </summary>
    public static NoMerge BitBothMade { get; } = new("both trees made it, one so that it can be run and one not, and nothing either held before says which is meant");

    /// <summary>
    /// The seed records bytes no copy was kept of, and no version of the path the main tree's history held is those
    /// bytes: the whole history read, and each version compared once. The digest is said whole, as it is recorded.
    /// </summary>
    /// <param name="digest">The SHA-256 the seed records.</param>
    /// <param name="versions">How many versions of the path that history held, each counted once.</param>
    /// <param name="unread">How many of them git could not check out to compare, and why the first could not; null where none.</param>
    public static NoMerge NotInHistory(string digest, int versions, (int Count, string Why)? unread = null)
        => new($"the bytes both trees shared (SHA-256 {digest}) were recorded by a build that kept no copy of them, and none of the "
            + $"{ReportText.Counted(versions, "version")} of the path in the main tree's history is those bytes"
            + (unread is var (count, why) ? $" - {count} of them could not be checked out to compare: {why.TrimEnd('.')}" : string.Empty));

    /// <summary>The copy kept of what both trees held no longer hashes to its name.</summary>
    /// <param name="file">The kept copy.</param>
    /// <param name="digest">The SHA-256 the seed records, said whole.</param>
    public static NoMerge KeptCopyChanged(string file, string digest)
        => new($"its kept copy '{file}' no longer holds the bytes recorded for it (SHA-256 {digest})");

    /// <summary>The path's <c>merge</c> attribute asks for another merge than git's own of text.</summary>
    /// <param name="value">What git's attributes declare for it.</param>
    public static NoMerge Attribute(string value)
        => new($"its merge attribute is {(value == GitAttributes.Unset ? "unset" : $"'{value}'")}, and only git's own merge of text is offered here");

    /// <summary>git could not bring a version to the form it stores: a filter that failed, for one.</summary>
    /// <param name="why">git's words.</param>
    public static NoMerge NotStored(string why) => new($"git could not read it as it would store it - {why.TrimEnd('.')}");

    /// <summary>git would not merge the three: a binary file, for one.</summary>
    /// <param name="why">git's words.</param>
    public static NoMerge NotMerged(string why) => new($"git would not merge it - {why.TrimEnd('.')}");

    /// <summary>
    /// One of its versions is a link, or is reached through one along its path: no file to merge, since what it leads to is
    /// its content, and a merge written there would land outside its tree.
    /// </summary>
    public static NoMerge Link { get; } = new("one of its versions is a link, or is reached through one, and only files are merged");

    /// <summary>git could not bring the merged bytes to the form a checkout writes.</summary>
    /// <param name="why">git's words.</param>
    public static NoMerge NotCheckedOut(string why) => new($"git could not write the merge as it would check it out - {why.TrimEnd('.')}");

    /// <summary>
    /// git could not bring a version a commit holds to the form a checkout writes, which a merge by arm reads it in: a
    /// filter that failed on it, for one.
    /// </summary>
    /// <param name="why">git's words.</param>
    public static NoMerge VersionNotCheckedOut(string why) => new($"git could not read the new base's version as a checkout would write it - {why.TrimEnd('.')}");
}

/// <summary>
/// The bytes a clean merge gives, as the trees it is written into hold them, and what they are: a blob the repository's
/// objects hold, checked out into <paramref name="Tree"/> each time it is read or written - a merge of text, of any size,
/// which never passes through this process's memory - or bytes in hand: the arm registry merged by arm.
/// </summary>
/// <param name="Content">A <see cref="GitContent.Blob"/> or <see cref="GitContent.Bytes"/>.</param>
/// <param name="Tree">The work tree whose attributes and configuration say how a blob is checked out.</param>
/// <param name="Digest">The SHA-256 of the bytes as they are written.</param>
public sealed record MergedFile(GitContent Content, string Tree, string Digest);

/// <summary>
/// What a merge of one path gives: one of six outcomes, each made by its own factory - clean, with the merged file as the
/// tree would hold it and whether it can be run; merged by arm, the same with the text a validation reads; conflicting,
/// with what to show; none, with why; a merge by arm that is not taken, with what to show; or not measured, for a path
/// never merged - so no offer holds two of them.
/// </summary>
internal sealed record TwoChangeOffer
{
    private TwoChangeOffer(
        string path,
        TwoChangeRule rule,
        MergedFile? merged,
        bool executable,
        string gives,
        string said,
        string listed,
        IReadOnlyList<string> shown,
        NoMerge? none,
        RegistryMerge.Merged? registry = null)
    {
        Path = path;
        Rule = rule;
        Merged = merged;
        Executable = executable;
        Gives = gives;
        Said = said;
        Listed = listed;
        Shown = shown;
        None = none;
        Registry = registry;
        Conflicts = false;
    }

    /// <summary>The path.</summary>
    public string Path { get; }

    /// <summary>How the path is resolved.</summary>
    public TwoChangeRule Rule { get; }

    /// <summary>
    /// Whether the three met and conflicted: the one refusal a merge cannot answer, told apart from a clean merge nobody
    /// asked for and from a merge never offered, so a reader of the plan need not read a line to know it.
    /// </summary>
    public bool Conflicts { get; private set; }

    /// <summary>The merged file as the tree would hold it, where the merge is clean; null otherwise.</summary>
    public MergedFile? Merged { get; }

    /// <summary>The SHA-256 of the merged file, where the merge is clean.</summary>
    public string? Digest => Merged?.Digest;

    /// <summary>Whether the merged file can be run, where the merge is clean.</summary>
    public bool Executable { get; }

    /// <summary>
    /// What the merge gives, as a clause, and nothing of what to do about it: what a command with ways out of its own says
    /// beside a path it refuses. Empty where nothing is said of one.
    /// </summary>
    public string Gives { get; }

    /// <summary>
    /// What the merge gives, as a clause to end the line that refuses the path, with the way on that a fold and a move of
    /// an agent's base offer; empty where nothing is said of one.
    /// </summary>
    public string Said { get; }

    /// <summary>The clause after the path in the list of merged paths, where the merge is clean.</summary>
    public string Listed { get; }

    /// <summary>The conflicts, as a block printed under the refusals, every one of them whole; empty where there are none.</summary>
    public IReadOnlyList<string> Shown { get; }

    /// <summary>Why no merge is offered; null where one is, or where the rule never asks for one.</summary>
    public NoMerge? None { get; }

    /// <summary>
    /// The arm registry merged by arm, clean and not yet judged as a registry of the tree it is written into; null for
    /// every other offer, and for one already judged.
    /// </summary>
    public RegistryMerge.Merged? Registry { get; }

    /// <summary>Whether the three merged with no conflict.</summary>
    public bool IsClean => Merged is not null;

    /// <summary>A path never merged: nothing is measured, and nothing said of a merge.</summary>
    /// <param name="path">The path.</param>
    /// <param name="rule">How it is resolved: an anchor registry's rule.</param>
    public static TwoChangeOffer Unmeasured(string path, TwoChangeRule rule) => new(path, rule, null, false, string.Empty, string.Empty, string.Empty, [], null);

    /// <summary>A path no merge is offered for, with why.</summary>
    /// <param name="path">The path.</param>
    /// <param name="rule">How it is resolved.</param>
    /// <param name="none">Why.</param>
    public static TwoChangeOffer Unoffered(string path, TwoChangeRule rule, NoMerge none)
    {
        ArgumentNullException.ThrowIfNull(none);

        var said = $"no three-way merge is offered: {none.Said}";

        return new(path, rule, null, false, said, said, string.Empty, [], none);
    }

    /// <summary>A merge that conflicts, with what to show of it.</summary>
    /// <param name="path">The path.</param>
    /// <param name="rule">How it is resolved.</param>
    /// <param name="gives">What the merge gives, as a clause.</param>
    /// <param name="said">The same, with the way on, to end the line that refuses the path.</param>
    /// <param name="shown">The conflicts, as a block printed under the refusals.</param>
    public static TwoChangeOffer Conflicting(string path, TwoChangeRule rule, string gives, string said, IReadOnlyList<string> shown)
    {
        var offered = new TwoChangeOffer(path, rule, null, false, gives, said, string.Empty, shown, null);
        offered.Conflicts = true;
        return offered;
    }

    /// <summary>A clean merge.</summary>
    /// <param name="path">The path.</param>
    /// <param name="rule">How it is resolved.</param>
    /// <param name="merged">The merged file as the tree would hold it.</param>
    /// <param name="executable">Whether the merged file can be run.</param>
    /// <param name="gives">What the merge gives, as a clause.</param>
    /// <param name="said">The same, with the option that takes it, to end the line that refuses the path where it is not taken.</param>
    /// <param name="listed">The clause after the path in the list of merged paths.</param>
    public static TwoChangeOffer Clean(string path, TwoChangeRule rule, MergedFile merged, bool executable, string gives, string said, string listed)
    {
        ArgumentNullException.ThrowIfNull(merged);

        return new(path, rule, merged, executable, gives, said, listed, [], null);
    }

    /// <summary>
    /// The arm registry merged by arm, clean: taken unasked once its text reads as a registry of the tree it is written
    /// into (<see cref="Judged"/>).
    /// </summary>
    /// <param name="path">The path.</param>
    /// <param name="merged">The merge, with the bytes to write and the text a validation reads.</param>
    /// <param name="tree">The tree it is written into.</param>
    /// <param name="executable">Whether the merged file can be run.</param>
    /// <param name="said">What the merge gives, as a clause.</param>
    /// <param name="listed">The clause after the path in the list of merged paths, once it reads as a registry.</param>
    public static TwoChangeOffer ByArm(string path, RegistryMerge.Merged merged, string tree, bool executable, string said, string listed)
    {
        ArgumentNullException.ThrowIfNull(merged);

        return new(path, TwoChangeRule.Arms, new MergedFile(new GitContent.Bytes(merged.Bytes), tree, FileContentHash.Of(merged.Bytes)), executable, said, said, listed, [], null, merged);
    }

    /// <summary>
    /// A merge by arm that is not taken: the two changed an arm differently, a version cannot be read as a registry, or
    /// the merged text does not read as one in the tree it would be written into.
    /// </summary>
    /// <param name="path">The path.</param>
    /// <param name="gives">Why, as a clause.</param>
    /// <param name="said">The same, with the way on, to end the line that refuses the path.</param>
    /// <param name="shown">What to show of it under the refusals; empty where the line says it all.</param>
    public static TwoChangeOffer NotTaken(string path, string gives, string said, IReadOnlyList<string> shown)
        => new(path, TwoChangeRule.Arms, null, false, gives, said, string.Empty, shown, null);

    /// <summary>
    /// This offer, judged by <paramref name="validation"/>: as it is, no longer waiting to be judged, where the merged text
    /// reads as a registry; otherwise not taken, its line saying how many problems it has, and every problem shown as
    /// check-mutations words them.
    /// </summary>
    /// <param name="validation">The merged text, validated against the tree it would be written into.</param>
    /// <param name="registry">The registry's path, as the configuration names it.</param>
    /// <param name="subject">Whose text it is, in the command's words: <c>as the fold would write it</c>.</param>
    public TwoChangeOffer Judged(RegistryValidation validation, string registry, string subject)
    {
        ArgumentNullException.ThrowIfNull(validation);

        var problems = $"merged by arm, it does not read as a registry - {ReportText.Counted(validation.Problems.Count, "problem")}, listed below";

        return validation.Valid
            ? new(Path, Rule, Merged, Executable, Gives, Said, Listed, Shown, None)
            : NotTaken(Path, problems, problems, validation.Refusal(registry, subject));
    }

    /// <summary>The line that refuses the path, ended with what a merge of it gives.</summary>
    /// <param name="reason">The line as it reads without a word of a merge.</param>
    public string After(string reason) => Said.Length == 0 ? reason : $"{ReportText.Clause(reason)}; {Said}";

    /// <summary>This clean merge as a plan holds it until it is written over <paramref name="into"/>.</summary>
    /// <param name="into">The copies it is written over, in the order they are written.</param>
    public MergedPath Into(IReadOnlyList<MergeTarget> into)
        => new(Path, Merged ?? throw new InvalidOperationException($"'{Path}' did not merge cleanly, so nothing is written of it."), Executable, Listed, into);
}

/// <summary>What a file is: its content, and whether it can be run, where the platform keeps such a bit.</summary>
/// <param name="Digest">The SHA-256 of its content.</param>
/// <param name="Executable">Whether it can be run; never on a platform that keeps no such bit.</param>
public readonly record struct FileIdentity(string Digest, bool Executable)
{
    /// <summary>
    /// What the file at <paramref name="path"/> is, its content and whether it can be run, both of the one file opened: from
    /// its directory held from <paramref name="root"/>, its tree's, with no link on the way (<see cref="UnfollowedFiles"/>),
    /// so a link put there since the path was looked at leads nothing of another's here. The one reading of a file's
    /// identity in a place an isolated process writes: a fold's of either tree, and a view's of a tree and of the copy a red
    /// test is run again in (<see cref="Flow.RerunTree"/>).
    /// </summary>
    /// <param name="fileSystem">Holds the file's directory.</param>
    /// <param name="root">The tree's root.</param>
    /// <param name="path">The file.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <exception cref="LinkOnTheWayException">A link stands on the way, or at the file.</exception>
    /// <exception cref="IOException">No file is there, it is no regular file, or it could not be read.</exception>
    public static async Task<FileIdentity> OfUnfollowedAsync(IFileSystem fileSystem, string root, string path, CancellationToken cancellationToken)
    {
        var read = UnfollowedFiles.OpenRead(fileSystem, root, path);

        await using (read.ConfigureAwait(false))
        {
            return new FileIdentity(await FileContentHash.OfStreamAsync(read, cancellationToken).ConfigureAwait(false), UnfollowedFiles.IsExecutable(read));
        }
    }
}

/// <summary>A copy a merge is written over: the file, the tree it is in, and what it was when it was weighed.</summary>
/// <param name="File">The file.</param>
/// <param name="Tree">The tree it is in, as a stop names it.</param>
/// <param name="Weighed">What it was when it was weighed: what the merge may be written over, and nothing else.</param>
/// <param name="Root">The tree's root, the merge written relative to the file's directory held from it with no link on the way.</param>
public sealed record MergeTarget(string File, string Tree, FileIdentity Weighed, string Root);

/// <summary>A path merged three ways, as a plan holds it until it is written.</summary>
/// <param name="Path">The path.</param>
/// <param name="Merged">The merged file, as the trees it is written into hold it.</param>
/// <param name="Executable">Whether the merged file can be run.</param>
/// <param name="Listed">The clause after the path in the list of merged paths.</param>
/// <param name="Into">
/// The copies the merge is written over, in the order they are written: the main tree's and then the agent's for a fold,
/// the agent's alone for a move of its base.
/// </param>
public sealed record MergedPath(string Path, MergedFile Merged, bool Executable, string Listed, IReadOnlyList<MergeTarget> Into)
{
    /// <summary>The SHA-256 of the merged file.</summary>
    public string Digest => Merged.Digest;
}

/// <summary>
/// The one place a path both trees changed is resolved, for every command that meets one: what a three-way merge of its
/// versions gives, measured in full before anything is written, and said whether or not anybody asked for it. Asking -
/// <see cref="FoldAllowances.MergeOption"/> - changes one thing: whether a clean merge is taken or refused.
/// </summary>
/// <remarks>
/// <para>
/// git merges text; nothing here compares lines. The three versions are brought to the form git stores, merged there as
/// files on disk, and the merged text kept as a blob in the repository's objects, which reaches a tree only as a checkout
/// of it writes it - so a file one tree holds with other line endings merges as git itself would merge it, and a file of
/// any size is merged without passing through this process's memory. Whether the file can be run is merged with its
/// content (<see cref="MergedBit"/>). Never merged, whatever is named: a path neither tree held a file at before, one git
/// reads as binary or will not merge, and one whose <c>merge</c> attribute asks for another merge.
/// </para>
/// <para>
/// The arm registry is merged by arm, unasked, and never by line (<see cref="MutationRegistryMerge"/>): each version as
/// its tree holds it, from nothing where neither tree held a registry before, and taken only once its text reads as a
/// registry of the tree the command leaves (<see cref="JudgedAsync"/>).
/// </para>
/// </remarks>
/// <param name="git">Stores, merges and checks out.</param>
/// <param name="files">Hashes a merged file as a checkout writes it, and reads the files a merge by arm reads.</param>
/// <param name="sync">Says what a sync of the tree a merged arm registry is written into withholds from every copy of it.</param>
/// <param name="kept">The bytes the agent shares, kept beside its seed: what both trees held at a shared path.</param>
/// <param name="main">The main checkout's root, whose history is read where no copy was kept.</param>
/// <param name="keeping">Whether bytes found in that history are kept, so they are looked for once: true of a command that writes.</param>
/// <param name="charsetOf">What says the character set of a file, by its path, where its bytes do not: the lines of a conflict are shown in it.</param>
/// <param name="mended">The submodules whose files the agent may change (<see cref="AgentRecord.Mends"/>); none where null.</param>
internal sealed class TwoChanges(IGitClient git, IFileSystem files, ISyncService sync, SharedCopies kept, string main, bool keeping, Func<string, Func<CharacterSet?>?> charsetOf, IReadOnlyList<string>? mended = null)
{
    /// <summary>Which repository git is asked of for a path.</summary>
    private readonly TreeGit _tree = new(git, mended ?? []);

    /// <summary>What the main tree's side is called, in a conflict's markers and in a sentence.</summary>
    public const string Ours = "the main tree";

    /// <summary>What the agent's side is called.</summary>
    public const string Theirs = "the agent";

    /// <summary>What both held is called, in a conflict's markers.</summary>
    public const string Ancestor = "what both held";

    /// <summary>The attribute that says how a path is merged.</summary>
    private const string MergeAttribute = "merge";

    private static readonly GitMergeNames Names = new(Ours, Ancestor, Theirs);

    /// <summary>The same three names, as a merge by arm says them: one set of words for both rules.</summary>
    private static readonly MergeSides Sides = new(Names.Ancestor, Names.Ours, Names.Theirs);

    /// <summary>
    /// Whether a file can be run once two changes of it are merged: the bit that differs from what both held, where either
    /// side's does. A bit has two values, so two sides that both changed it changed it alike, and it never conflicts -
    /// where something was held before; a registry both trees made whose bits differ is merged by no rule
    /// (<see cref="NoMerge.BitBothMade"/>).
    /// </summary>
    /// <param name="ancestor">Whether what both held could be run.</param>
    /// <param name="ours">Whether ours can.</param>
    /// <param name="theirs">Whether theirs can.</param>
    public static bool MergedBit(bool ancestor, bool ours, bool theirs) => ours != ancestor ? ours : theirs;

    /// <summary>
    /// What the <c>merge</c> attribute of <paramref name="path"/> in the work tree at <paramref name="tree"/> declares, where
    /// it asks for another merge than git's own of text, which nothing here makes; null where it asks for that one -
    /// unspecified, set or <c>text</c>. The one reading of it, for every merge of text a command makes: two changes of a
    /// path, and an item's change taken out of a tree (<see cref="Flow.OwnTakeOut"/>).
    /// </summary>
    /// <param name="git">Reads the attribute.</param>
    /// <param name="tree">The work tree whose attributes are read.</param>
    /// <param name="path">The path, relative to its root with forward separators.</param>
    /// <param name="cancellationToken">Cancels the git process.</param>
    /// <exception cref="HarnessException">git could not read the attribute.</exception>
    public static async Task<string?> OtherMergeAsync(IGitClient git, string tree, string path, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(git);

        var declared = await git.ReadAttributesAsync(tree, [MergeAttribute], [path], cancellationToken: cancellationToken).ConfigureAwait(false);
        var attribute = declared.GetValueOrDefault(path)?.GetValueOrDefault(MergeAttribute) ?? GitAttributes.Unspecified;

        // Unspecified, set and "text" are all git's own merge of text; anything else asks for another, which is not made here.
        return attribute is GitAttributes.Unspecified or GitAttributes.Set or "text" ? null : attribute;
    }

    /// <summary>
    /// Whether <paramref name="offer"/> is written: a clean merge of a path the policy lets be merged - one named to be, or
    /// the arm registry, which a command judges (<see cref="JudgedAsync"/>) before it takes it.
    /// </summary>
    /// <param name="policy">What decides it.</param>
    /// <param name="offer">What a merge of the path gives.</param>
    public static bool Taken(TwoChangePolicy policy, TwoChangeOffer offer)
    {
        ArgumentNullException.ThrowIfNull(policy);
        ArgumentNullException.ThrowIfNull(offer);

        return offer.IsClean && policy.RuleFor(offer.Path) is TwoChangeRule.Text or TwoChangeRule.Arms;
    }

    /// <summary>
    /// What a three-way merge of <paramref name="ask"/> gives; nothing is written to either tree, and nothing to the
    /// repository but the merged text's blob, which git's own objects keep as they keep any other.
    /// </summary>
    /// <param name="policy">How its path is resolved.</param>
    /// <param name="ask">The path and its three versions.</param>
    /// <param name="cancellationToken">Stops the measuring.</param>
    /// <exception cref="HarnessException">git could not be asked.</exception>
    /// <exception cref="IOException">A side's file, or a kept copy, could not be read.</exception>
    public async Task<TwoChangeOffer> OfferAsync(TwoChangePolicy policy, TwoChangeAsk ask, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(policy);
        ArgumentNullException.ThrowIfNull(ask);

        var rule = policy.RuleFor(ask.Path);

        // An anchor registry is never merged, so nothing is measured, and nothing said of a merge: the path is refused as
        // it is without one.
        if (rule == TwoChangeRule.Never)
        {
            return TwoChangeOffer.Unmeasured(ask.Path, rule);
        }

        // A link among the versions, or one along a version's path, is never merged, whatever is named: nothing is read
        // through it, and nothing would be written through it.
        if (ask.Ancestor is TwoChangeAncestor.Committed { Link: true } || ask.Ours.Link || ask.Theirs.Link)
        {
            return TwoChangeOffer.Unoffered(ask.Path, rule, NoMerge.Link);
        }

        if (rule == TwoChangeRule.Arms)
        {
            return await ByArmAsync(ask, cancellationToken).ConfigureAwait(false);
        }

        var (merge, none) = await MergeAsync(ask, cancellationToken).ConfigureAwait(false);

        if (none is not null)
        {
            return TwoChangeOffer.Unoffered(ask.Path, rule, none);
        }

        var path = OrchestrationReports.Argument(ask.Path);

        if (!merge!.IsClean)
        {
            var conflicts = $"a three-way merge of the two conflicts in {merge.ConflictsSaid}, shown below";

            return TwoChangeOffer.Conflicting(
                ask.Path,
                rule,
                conflicts,
                $"{conflicts}: reconcile it by hand, then {FoldAllowances.SettledOption} {path}",
                [
                    $"conflicts of '{ask.Path}', {merge.ConflictsSaid} - as {Ours} holds it, as both trees held it, as {Theirs} holds it:",
                    .. merge.Shown.Select(line => $"  {line}"),
                ]);
        }

        var executable = MergedBit(ask.Ancestor!.Executable, ask.Ours.Executable, ask.Theirs.Executable);
        string digest;

        try
        {
            // Measured as a checkout into the tree writes it, a block at a time: what is written is this, and nothing else.
            digest = await _tree.CheckedOutAsync(ask.Tree, ask.Path, merge.Blob!, executable, async file => (await FileContentHash.OfAsync(files, file, cancellationToken).ConfigureAwait(false)).Content, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (HarnessException ex) when (HarnessExit.Failed(ex.ExitCode))
        {
            return TwoChangeOffer.Unoffered(ask.Path, rule, NoMerge.NotCheckedOut(ex.Message));
        }

        var hunks = $"{ReportText.Counted(merge.TheirsHunks, "hunk")} from {Theirs}, {merge.OursHunks} from {Ours}";
        var clean = $"a three-way merge of the two is clean - {hunks}";

        return TwoChangeOffer.Clean(
            ask.Path,
            rule,
            new MergedFile(new GitContent.Blob(merge.Blob!), ask.Tree, digest),
            executable,
            clean,
            $"{clean} - and {FoldAllowances.MergeOption} {path} writes it",
            $"({FoldAllowances.MergeOption}: {hunks}{BitSaid(ask, executable)})");
    }

    /// <summary>
    /// <paramref name="offer"/> judged, where it is the arm registry merged by arm and not yet judged: its text read as a
    /// registry of <paramref name="tree"/> as the command leaves it - <paramref name="changed"/> applied, each path read only
    /// where the validation asks for it - by the configuration the command loaded, as check-mutations reads one. Any other
    /// offer is as it was. Nothing is written.
    /// </summary>
    /// <param name="policy">The configuration the command loaded, among the rest.</param>
    /// <param name="offer">What a merge of the path gives.</param>
    /// <param name="tree">The tree the merged registry is written into.</param>
    /// <param name="writer">What writes it, as the refusal names it: <c>the fold</c>.</param>
    /// <param name="changed">Each path the command writes into that tree, the registry among them, and each it removes (<see cref="TreeAfter"/>).</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    /// <exception cref="HarnessException">git could not be asked what it ignores in the tree.</exception>
    public async Task<TwoChangeOffer> JudgedAsync(
        TwoChangePolicy policy,
        TwoChangeOffer offer,
        string tree,
        string writer,
        IEnumerable<(string Path, Func<CancellationToken, Task<byte[]>>? Read)> changed,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(policy);
        ArgumentNullException.ThrowIfNull(offer);

        if (offer.Registry is not { } merged)
        {
            return offer;
        }

        var config = policy.Context.Config;
        var after = await TreeAfter.OfAsync(sync, files, policy.Context, tree, changed, cancellationToken).ConfigureAwait(false);
        var validation = await MutationRegistryValidation.ValidateAsync(merged.Text, after, config.Mutations, config, cancellationToken).ConfigureAwait(false);

        return offer.Judged(validation, config.Mutations.Registry!, $"as {writer} would write it");
    }

    /// <summary>
    /// Reads the bytes of <paramref name="offer"/>'s clean merge as the tree they are written into holds them, only when
    /// asked: a merge of text as a checkout of its blob writes it, a merge by arm as it is in hand. What a validation of the
    /// tree the merge leaves reads a merged path by (<see cref="JudgedAsync"/>).
    /// </summary>
    /// <param name="offer">A clean merge.</param>
    public Func<CancellationToken, Task<byte[]>> Reader(TwoChangeOffer offer)
    {
        ArgumentNullException.ThrowIfNull(offer);

        var merged = offer.Merged ?? throw new InvalidOperationException($"'{offer.Path}' did not merge cleanly, so nothing of it is read.");

        return merged.Content switch
        {
            GitContent.Bytes bytes => _ => Task.FromResult(bytes.Content),
            GitContent.Blob blob => token => _tree.CheckedOutAsync(merged.Tree, offer.Path, blob.Id, offer.Executable, file => files.ReadAllBytesAsync(file, token), token),
            var other => throw new UnreachableException($"A merge is held as a blob or as bytes, and {other.GetType().Name} is neither."),
        };
    }

    /// <summary>
    /// The arm registry's three versions merged by arm, each as its tree holds it - nothing staged, and git merges nothing -
    /// or why that merge is not offered or not taken. With nothing both held - neither tree held a registry there - it is
    /// merged from nothing; with something recorded whose bytes are not found it is not merged at all, since a merge with
    /// nothing to start from takes an arm one side removed for the other side's addition, and brings it back unsaid.
    /// </summary>
    private async Task<TwoChangeOffer> ByArmAsync(TwoChangeAsk ask, CancellationToken cancellationToken)
    {
        // Both made it with nothing before, one so that it can be run and one not: neither bit is a change, and taking
        // either would be a guess. Never on a platform that keeps no such bit, where both read as not runnable.
        if (ask.Ancestor is null && ask.Ours.Executable != ask.Theirs.Executable)
        {
            return TwoChangeOffer.Unoffered(ask.Path, TwoChangeRule.Arms, NoMerge.BitBothMade);
        }

        byte[]? held = null;

        if (ask.Ancestor is { } ancestor)
        {
            var (content, lost) = await AncestorAsync(ask.Path, ancestor, cancellationToken).ConfigureAwait(false);

            if (lost is not null)
            {
                return TwoChangeOffer.Unoffered(ask.Path, TwoChangeRule.Arms, lost);
            }

            held = await BytesAsync(ask.Tree, ask.Path, content!, cancellationToken).ConfigureAwait(false);
        }

        byte[] ours;

        try
        {
            // A commit's version as a checkout into the tree writes it: the merge ends its lines as this side does.
            ours = ask.Ours.Content is GitContent.Blob blob
                ? await CommittedBytes.CheckedOutAsync(git, ask.Tree, ask.Path, blob.Id, cancellationToken).ConfigureAwait(false)
                : await BytesAsync(ask.Tree, ask.Path, ask.Ours.Content, cancellationToken).ConfigureAwait(false);
        }
        catch (HarnessException ex) when (HarnessExit.Failed(ex.ExitCode))
        {
            return TwoChangeOffer.Unoffered(ask.Path, TwoChangeRule.Arms, NoMerge.VersionNotCheckedOut(ex.Message));
        }

        var theirs = await BytesAsync(ask.Tree, ask.Path, ask.Theirs.Content, cancellationToken).ConfigureAwait(false);
        var path = OrchestrationReports.Argument(ask.Path);
        var settle = $"reconcile it by hand, then {FoldAllowances.SettledOption} {path}";

        switch (MutationRegistryMerge.Merge(held, ours, theirs))
        {
            case RegistryMerge.Merged merged:
            {
                var executable = MergedBit(ask.Ancestor?.Executable ?? false, ask.Ours.Executable, ask.Theirs.Executable);
                var said = merged.Said(Sides);

                return TwoChangeOffer.ByArm(ask.Path, merged, ask.Tree, executable, said, $"({said}{BitSaid(ask, executable)}; it reads as a registry)");
            }

            case RegistryMerge.Conflicted conflicted:
            {
                var places = ReportText.Counted(conflicted.Conflicts.Count, "place");
                var conflicts = $"merged by arm, it conflicts in {places}, shown below";

                return TwoChangeOffer.NotTaken(
                    ask.Path,
                    conflicts,
                    $"{conflicts}: {settle}",
                    [
                        $"conflicts of '{ask.Path}' merged by arm, {places}:",
                        .. conflicted.Conflicts.SelectMany(conflict => conflict.Said(Sides)).Select(line => $"  {line}"),
                    ]);
            }

            case RegistryMerge.Unreadable unreadable:
            {
                var unread = $"merged by arm and never by line, and it cannot be read as a registry - {string.Join("; ", unreadable.Said(Sides))}";

                return TwoChangeOffer.NotTaken(ask.Path, unread, $"{unread}: {settle}", []);
            }

            case var other:
                throw new UnreachableException($"A merge by arm comes to one of three answers, and {other.GetType().Name} is none of them.");
        }
    }

    /// <summary>
    /// Whether the merged file can be run, as the clause after the path says it: only where the two copies differ in it,
    /// the bit then being the side's that changed it.
    /// </summary>
    private static string BitSaid(TwoChangeAsk ask, bool executable)
        => ask.Ours.Executable == ask.Theirs.Executable
            ? string.Empty
            : $"; it can {(executable ? string.Empty : "no longer ")}be run, as {(executable == ask.Theirs.Executable ? Theirs : Ours)} made it";

    /// <summary>
    /// The bytes <paramref name="content"/> holds as a work tree holds them, for a merge by arm, which reads a registry
    /// whole: a file's, a blob's as git stores it, those in hand, or a blob's as the work tree it was found in held it.
    /// </summary>
    /// <exception cref="HarnessException">git holds no such blob, or could not be asked.</exception>
    /// <exception cref="IOException">The file could not be read.</exception>
    private async Task<byte[]> BytesAsync(string tree, string path, GitContent content, CancellationToken cancellationToken)
        => content switch
        {
            GitContent.File file => await files.ReadAllBytesAsync(file.Path, cancellationToken).ConfigureAwait(false),
            GitContent.Blob blob => await CommittedBytes.StoredAsync(git, tree, blob.Id, cancellationToken).ConfigureAwait(false),
            GitContent.Bytes bytes => bytes.Content,
            GitContent.BlobAsFile { CheckedOutIn: null } raw => await CommittedBytes.StoredAsync(git, tree, raw.Id, cancellationToken).ConfigureAwait(false),
            GitContent.BlobAsFile checkedOut => await git.CheckedOutAsync(checkedOut.CheckedOutIn!, path, checkedOut.Id, executable: false, file => files.ReadAllBytesAsync(file, cancellationToken), cancellationToken)
                .ConfigureAwait(false),
            _ => throw new UnreachableException($"Content is one of four kinds, and {content.GetType().Name} is none of them."),
        };

    /// <summary>The three versions merged as git merges them, or why no merge of them is offered.</summary>
    private async Task<(GitTextMerge? Merge, NoMerge? None)> MergeAsync(TwoChangeAsk ask, CancellationToken cancellationToken)
    {
        if (ask.Ancestor is not { } both)
        {
            return (null, NoMerge.BothMade);
        }

        var place = _tree.PlaceOf(ask.Tree, ask.Path);

        if (await OtherMergeAsync(git, place.Directory, place.Path, cancellationToken).ConfigureAwait(false) is { } attribute)
        {
            return (null, NoMerge.Attribute(attribute));
        }

        var (ancestor, lost) = await AncestorAsync(ask.Path, both, cancellationToken).ConfigureAwait(false);

        if (lost is not null)
        {
            return (null, lost);
        }

        // Each as git stores it, merged as files on disk: what is merged, of whatever size.
        var merge = await git.MergeAsync(place.Directory, place.Path, [ancestor!, ask.Ours.Content, ask.Theirs.Content], Names, cancellationToken, charsetOf(ask.Path)).ConfigureAwait(false);

        return merge switch
        {
            { NotStored: { } unstored } => (null, NoMerge.NotStored(unstored)),
            { NotMerged: { } why } => (null, NoMerge.NotMerged(why)),
            _ => (merge, null),
        };
    }

    /// <summary>
    /// The bytes both trees held at <paramref name="path"/>, as something git can read: a commit's blob as it is; for what
    /// a seed records, the copy kept under its digest where it still hashes to it, or else a version the main tree's
    /// history held, proved by hashing it to that digest - never a guess.
    /// </summary>
    private Task<(GitContent? Content, NoMerge? None)> AncestorAsync(string path, TwoChangeAncestor ancestor, CancellationToken cancellationToken)
        => ancestor switch
        {
            TwoChangeAncestor.Committed committed => Task.FromResult<(GitContent?, NoMerge?)>((new GitContent.Blob(committed.Blob), null)),
            TwoChangeAncestor.Shared shared => SharedAncestorAsync(path, shared.Digest, cancellationToken),
            _ => throw new UnreachableException($"What both trees held is one of two kinds, and {ancestor.GetType().Name} is neither."),
        };

    /// <summary>
    /// The bytes a seed records both trees held at <paramref name="path"/>: the copy kept under <paramref name="digest"/>
    /// where it still hashes to it, or else a version the main tree's history held, proved by hashing it to that digest.
    /// The whole history is read, by git's own walk, and each blob it held there compared once, however many commits hold
    /// it: first as git stores it, a batch at a time (<see cref="GitClient.SizeBatches"/>), then - where none is those
    /// bytes - as a checkout writes it, hashed from a file a block at a time; so the history's size costs no more memory
    /// than a batch. A version git cannot check out - a filter that fails on it - is not one, and is said with the rest.
    /// </summary>
    private async Task<(GitContent? Content, NoMerge? None)> SharedAncestorAsync(string path, string digest, CancellationToken cancellationToken)
    {
        if (await kept.FindAsync(digest, cancellationToken).ConfigureAwait(false) is { } copy)
        {
            return copy.Holds ? (new GitContent.File(copy.File), null) : (null, NoMerge.KeptCopyChanged(copy.File, digest));
        }

        // A seed written by a build that kept no copies: the main tree's history is where a file both trees held most
        // likely still is, as a commit holds it or as that commit is checked out.
        var history = await _tree.ListHeldInHistoryAsync(main, "HEAD", [path], cancellationToken).ConfigureAwait(false);
        var place = _tree.PlaceOf(main, path);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var blobs = history.Held.GetValueOrDefault(path, []).Select(version => version.Blob).Where(seen.Add).ToList();

        // As git stores each: read a batch at a time by one git process, and one too large for a batch from a file.
        var sizes = await git.ReadBlobSizesAsync(place.Directory, blobs, cancellationToken).ConfigureAwait(false);

        foreach (var batch in GitClient.SizeBatches(sizes))
        {
            string? stored = null;

            if (batch is [var alone] && sizes[alone] > GitClient.ReadTogether)
            {
                stored = await git.UnpackedAsync(place.Directory, blobs[alone], async file => (await FileContentHash.OfAsync(files, file, cancellationToken).ConfigureAwait(false)).Content == digest, cancellationToken)
                    .ConfigureAwait(false) ? blobs[alone] : null;
            }
            else
            {
                var read = await git.ReadBlobsAsync(place.Directory, [.. batch.Select(at => blobs[at])], cancellationToken).ConfigureAwait(false);
                stored = batch.Where((at, index) => read[index] is { } bytes && FileContentHash.Of(bytes) == digest).Select(at => blobs[at]).FirstOrDefault();
            }

            if (stored is not null)
            {
                if (keeping)
                {
                    // Kept so the search is made once; where it cannot be, it is made again, and nothing is lost.
                    await git.UnpackedAsync(place.Directory, stored, file => kept.KeepAsync(digest, root: null, file, cancellationToken), cancellationToken).ConfigureAwait(false);
                }

                return (new GitContent.BlobAsFile(stored, CheckedOutIn: null), null);
            }
        }

        // Checked out only where no version is those bytes as git stores it: each costs git processes of its own.
        var unread = 0;
        string? why = null;

        foreach (var blob in blobs)
        {
            try
            {
                if (await git.CheckedOutAsync(place.Directory, place.Path, blob, executable: false, file => FoundAsync(file), cancellationToken).ConfigureAwait(false))
                {
                    return (new GitContent.BlobAsFile(blob, CheckedOutIn: place.Directory), null);
                }
            }
            catch (HarnessException ex) when (HarnessExit.Failed(ex.ExitCode))
            {
                unread++;
                why ??= ex.Message;
            }
        }

        return (null, NoMerge.NotInHistory(digest, blobs.Count, why is null ? null : (unread, why)));

        // Whether the file is those bytes; where it is and the command writes, it is kept, so the search is made once -
        // and where it cannot be, it is made again, and nothing is lost.
        async Task<bool> FoundAsync(string file)
        {
            if ((await FileContentHash.OfAsync(files, file, cancellationToken).ConfigureAwait(false)).Content != digest)
            {
                return false;
            }

            if (keeping)
            {
                await kept.KeepAsync(digest, root: null, file, cancellationToken).ConfigureAwait(false);
            }

            return true;
        }
    }
}
