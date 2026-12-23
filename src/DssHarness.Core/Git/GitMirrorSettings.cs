using System.Text;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Output;

namespace DssHarness.Core.Git;

/// <summary>
/// The configuration a mirror gives a git directory the work could write (<see cref="FileSystem.TreeMirror"/>), in place of
/// the one the work wrote, which git over the mirror never reads as it stands: made by the tool from what the work's file
/// says, read as git reads it (<see cref="GitConfigText.Read"/>), and from each file it includes by <c>include.path</c> - the
/// keys alone that say how the repository is kept and how its files read, and that run nothing and name no other place
/// (<see cref="Taken"/>), and the repository's remotes as data (<see cref="RemoteKeys"/>, <see cref="BranchKeys"/>), each
/// address judged by the transport git would reach it by (<see cref="GitTransport.Refused"/>). A filter, a program - an ssh
/// command, a credential helper, a rewrite of an address, a remote's upload or receive program - a hook's place, a path a
/// setting names and every other key is left out, so git over the mirror runs nothing the work configured and opens nothing
/// a setting names: what runs is the user's own, from their global and system configuration, as for any git the tool
/// starts. What it does not carry that a reader of the repository would miss - a remote whose address is refused, a
/// conditional include - is said (<see cref="GitMadeConfiguration.NotCarried"/>). And the configuration of a git directory the
/// isolation seals from the work, the person's own, made whole where git over the mirror would read it otherwise (<see cref="Whole"/>).
/// </summary>
internal static class GitMirrorSettings
{
    /// <summary>
    /// The keys taken, by their whole lowercased names, or by a section's name and a dot for every key of a section: how
    /// the repository is kept (its format and every extension, its index), how its files read (letter case, links, modes,
    /// line endings, the sparse checkout) and who writes its commits - each a word, a number or a name, never a program or a
    /// place. No housekeeping is taken: every git over a mirror is kept from it whatever a configuration says
    /// (<see cref="GitOwnSettings.NoHousekeeping"/>). Nor is a setting that guards the git that reads it - the names git
    /// refuses to write or open as the file systems of Windows and macOS would read them otherwise (<c>core.protectNTFS</c>,
    /// <c>core.protectHFS</c>): a guard of the tool's git is the person's, from their own configuration or git's default,
    /// never one the work lowered.
    /// </summary>
    internal static IReadOnlyList<string> Taken { get; } =
    [
        "core.repositoryformatversion", "core.bare", "core.filemode", "core.symlinks", "core.ignorecase",
        "core.precomposeunicode", "core.autocrlf", "core.eol", "core.safecrlf", "core.quotepath", "core.logallrefupdates",
        "core.sparsecheckout", "core.sparsecheckoutcone", "core.checkstat", "core.trustctime", "extensions.", "index.",
        "user.name", "user.email",
    ];

    /// <summary>
    /// The keys of a remote taken, by their lowercased names in its subsection (<c>remote.&lt;name&gt;.*</c>): where it is fetched
    /// from and pushed to - each address judged (<see cref="GitTransport.Refused"/>) - and the refspecs of each, which name
    /// refs alone. A remote's other keys - its upload and receive programs, a proxy, the helper its <c>vcs</c> names - are
    /// left out.
    /// </summary>
    internal static IReadOnlyList<string> RemoteKeys { get; } = ["url", "pushurl", "fetch", "push"];

    /// <summary>
    /// The keys of a branch taken, by their lowercased names in its subsection (<c>branch.&lt;name&gt;.*</c>): the remote it
    /// tracks and pushes to, by name - or by address, judged as a remote's - and the branch there it merges.
    /// </summary>
    internal static IReadOnlyList<string> BranchKeys { get; } = ["remote", "pushremote", "merge"];

    /// <summary>Why a filter's or a driver's key is not carried, as the made configuration says it.</summary>
    private const string DriverNotCarried = "a filter's or a driver's, a program git runs to read, compare or join a file, which runs nothing over the mirror: an answer there reads such a file as it is stored";

    /// <summary>Why the repository's attributes file is not carried, as the made configuration says it.</summary>
    private const string AttributesNotCarried = "an attributes file, a place, which git over the mirror is given none of: an answer there reads no attribute it sets";

    /// <summary>The remote a push goes to by default, by name or by address (<c>remote.pushdefault</c>), judged as a branch's.</summary>
    internal const string PushDefault = "remote.pushdefault";

    /// <summary>Whether the key <paramref name="entry"/> sets is one taken (<see cref="Taken"/>).</summary>
    /// <param name="entry">A key a configuration file sets.</param>
    internal static bool Takes(GitConfigEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);

        var name = entry.Name;

        return Taken.Any(taken => taken.EndsWith('.') ? entry.Subsection is null && name.StartsWith(taken, StringComparison.Ordinal) : string.Equals(name, taken, StringComparison.Ordinal));
    }

    /// <summary>
    /// The configuration made of <paramref name="entries"/>, the keys a file and what it includes set, in order: each one
    /// taken, written as git reads it back (<see cref="GitConfigText.Section"/>), a key with no value as <c>true</c>; each key
    /// of a remote or a branch taken where it holds a value of no control character, an address among them where git may
    /// reach it (<see cref="OfARemote"/>) - a remote whole or not at all, as one carried in part would be reached elsewhere, a
    /// push at its <c>url</c> where its <c>pushurl</c> is refused; and what is not carried said - such a remote, by each
    /// key that refuses it, such a key of a branch's, each conditional include (<c>includeIf.&lt;condition&gt;.path</c>),
    /// which the tool follows none of, and each key of a filter, a diff or a merge driver and the repository's attributes
    /// file, which change how a file reads - in the order of the keys, a remote at its first; and each include of
    /// <paramref name="carried"/> written as it is, in its place among the keys: the tool's copy of a configuration the
    /// isolation seals, the person's own, carried whole (<see cref="FileSystem.TreeMirror"/>).
    /// </summary>
    /// <param name="entries">Every key set, in the order git reads them.</param>
    /// <param name="windows">Whether git runs on Windows, where an address that starts with a drive's name is a path (<see cref="GitTransport.Of"/>).</param>
    /// <param name="carried">The includes among <paramref name="entries"/> carried whole; none where null.</param>
    internal static GitMadeConfiguration Made(IEnumerable<GitConfigEntry> entries, bool windows, IReadOnlySet<GitConfigEntry>? carried = null)
    {
        ArgumentNullException.ThrowIfNull(entries);

        var text = new StringBuilder();
        var notCarried = new List<string>();
        List<GitConfigEntry> all = [.. entries];

        // Each remote a key of which is not carried, with each such key and why: carried not at all.
        var refused = new Dictionary<string, List<string>>(StringComparer.Ordinal);

        foreach (var entry in all)
        {
            if (entry is { Section: "remote", Subsection: { } remote } && OfARemote(entry, windows, out var why) && why is not null)
            {
                if (!refused.TryGetValue(remote, out var whys))
                {
                    refused[remote] = whys = [];
                }

                whys.Add(entry.Value is null ? $"{entry.Key}: {why}" : $"{entry.Key} '{entry.Value}': {why}");
            }
        }

        var told = new HashSet<string>(StringComparer.Ordinal);

        foreach (var entry in all)
        {
            if (carried?.Contains(entry) is true)
            {
                text.Append(GitConfigText.Section(entry.Section, [(entry.Key, entry.Value!)]));
                continue;
            }

            if (Takes(entry))
            {
                text.Append(GitConfigText.Section(entry.Section, [(entry.Key, entry.Value ?? "true")]));
                continue;
            }

            if (entry is { Section: "includeif", Subsection: { } condition, Key: "path" })
            {
                notCarried.Add($"includeIf.{condition}.path '{entry.Value}' (a conditional include, which the tool follows none of)");
                continue;
            }

            // What changes how a file reads, which an answer over the mirror then reads otherwise than the repository would.
            if (entry is { Section: "filter" or "diff" or "merge", Subsection: not null } || string.Equals(entry.Name, "core.attributesfile", StringComparison.Ordinal))
            {
                var what = entry.Section == "core" ? AttributesNotCarried : DriverNotCarried;
                notCarried.Add(entry.Value is null ? $"{entry.Name} ({what})" : $"{entry.Name} '{entry.Value}' ({what})");
                continue;
            }

            if (!OfARemote(entry, windows, out var why))
            {
                continue;
            }

            if (entry is { Section: "remote", Subsection: { } remote } && refused.TryGetValue(remote, out var whys))
            {
                if (told.Add(remote))
                {
                    notCarried.Add($"remote '{remote}' ({ReportText.Apart(whys)})");
                }

                continue;
            }

            if (why is not null)
            {
                notCarried.Add(entry.Value is null ? $"{entry.Name} ({why})" : $"{entry.Name} '{entry.Value}' ({why})");
                continue;
            }

            text.Append(entry.Subsection is { } subsection
                ? GitConfigText.Subsection(entry.Section, subsection, [(entry.Key, entry.Value!)])
                : GitConfigText.Section(entry.Section, [(entry.Key, entry.Value!)]));
        }

        return new GitMadeConfiguration(text.ToString(), notCarried);
    }

    /// <summary>Why a conditional include on the git directory the tool cannot weigh as git does is said.</summary>
    private const string NotWeighed = "a conditional include on the git directory from another user's home, git's own prefix or a home whose real path the tool cannot tell, which the tool cannot weigh as git does, and git over the mirror weighs against the mirror of the git directory";

    /// <summary>Why an include the tool cannot follow as git does is said.</summary>
    private const string NotFollowed = "an include from another user's home or git's own prefix, which the tool cannot follow as git does, so cannot weigh what that file includes: left out, never handed to git over the mirror as it stands";

    /// <summary>
    /// The person's own configuration of a git directory the isolation seals from the work - or a file it includes - made
    /// whole for git over the mirror where git would read it otherwise there (<see cref="FileSystem.TreeMirror"/>): each
    /// conditional include on the git directory (<c>gitdir:</c>, <c>gitdir/i:</c>) - which git over the mirror would weigh
    /// against the mirror of the git directory - weighed as git weighs it against the git directory itself
    /// (<see cref="GitDirectoryMatches"/>): one that matches kept as an include of its own, with no condition, and one that
    /// does not left out, as git there reads nothing of it; each file an include names - <c>include.path</c>, one a
    /// condition lets in, and one on any other condition - found as git finds it, whole from the root, from the home
    /// directory after <c>~/</c> or else from the directory of <paramref name="file"/>, and named as <paramref name="included"/> answers
    /// for it - the tool's copy of it, made whole the same way, or the file itself - or left out where that answers none, as
    /// git passes an include of nothing in silence; and every other key as it is, in order, each written as git reads it back
    /// (<see cref="GitConfigText.Entry"/>). A condition on the remotes (<c>hasconfig:remote.*.url:</c>) in a configuration a
    /// made one carries (<see cref="GitDirectoryNames.RemoteAddresses"/> given) is weighed as git weighs it against every
    /// address the repository's configuration sets, which the made one does not all carry: one an address matches kept with
    /// no condition - its file, and each that one includes, read as git reads a file it includes so, one that sets a
    /// remote's address refused as git refuses it (<paramref name="included"/> told so, <see cref="GitRemoteAddressRefusedException"/>) -
    /// any other kept as it is, as git over the mirror weighs it against the rest of git's configuration, which
    /// it reads as where it stands. Any other condition is kept, as git over the mirror weighs it as it does where it
    /// stands: <c>onbranch:</c> against the same <c>HEAD</c>, <c>hasconfig:remote.*.url:</c> where no made one carries the file against the same configuration.
    /// One on the git directory the tool cannot weigh as git does is kept and said, the file it names copied as every
    /// included file is; an include the tool cannot follow as git does - from another user's home, from git's own prefix -
    /// is left out and said, never kept as written, since what that file includes the tool could not weigh. Null where none
    /// of these is there: the file is the person's as it stands.
    /// </summary>
    /// <param name="entries">Every key the file sets, in the order git reads them; what it includes not read.</param>
    /// <param name="file">The file, as git names it: a path of an include is read from its directory.</param>
    /// <param name="gitDirectory">The git directory the configuration is read for, as git weighs a condition on it, from the directory of this file.</param>
    /// <param name="included">
    /// What an include of the file given - found as git finds it, whole - names in the file made: the tool's copy of it, or
    /// the file itself; null where git reads nothing of it, as nothing is there. Told whether git reads that file as one a
    /// condition on the remotes includes, in which no remote's address is set.
    /// </param>
    /// <param name="forbidsRemoteAddresses">
    /// Whether git reads this file as one a condition on the remotes includes, directly or through other includes: where it
    /// sets a remote's address, git refuses the configuration whole.
    /// </param>
    /// <exception cref="GitRemoteAddressRefusedException">It sets a remote's address, and <paramref name="forbidsRemoteAddresses"/>.</exception>
    /// <exception cref="FormatException">
    /// It includes or weighs a condition, and a key stands before any section, which the tool writes none of: what it
    /// includes cannot be named as git would read it.
    /// </exception>
    internal static GitMadeConfiguration? Whole(IEnumerable<GitConfigEntry> entries, string file, GitDirectoryNames gitDirectory, Func<string, bool, string?> included, bool forbidsRemoteAddresses = false)
    {
        ArgumentNullException.ThrowIfNull(entries);
        ArgumentException.ThrowIfNullOrWhiteSpace(file);
        ArgumentNullException.ThrowIfNull(gitDirectory);
        ArgumentNullException.ThrowIfNull(included);

        List<GitConfigEntry> all = [.. entries];

        // As git reads a file a condition on the remotes includes (its forbid_remote_url): a remote's address there refuses all.
        if (forbidsRemoteAddresses && all.FirstOrDefault(entry => entry is { Section: "remote", Subsection: not null, Key: "url" }) is { } address)
        {
            throw new GitRemoteAddressRefusedException(address.Name, file);
        }

        var directory = Path.GetDirectoryName(file)!;

        var notCarried = new List<string>();
        var kept = new List<GitConfigEntry>(all.Count);
        var made = false;

        foreach (var entry in all)
        {
            var include = entry;

            // Whether git reads the file this includes as one a condition on the remotes includes.
            var forbids = forbidsRemoteAddresses;

            if (entry is { Section: "includeif", Subsection: { } condition, Key: "path" } && OnTheGitDirectory(condition) is (var pattern, var caseFold))
            {
                made = true;

                switch (GitDirectoryMatches(pattern, caseFold, gitDirectory))
                {
                    case false:
                        continue;

                    case true:
                        include = entry with { Section = "include", Subsection = null };
                        break;

                    case null:
                        notCarried.Add($"includeIf.{condition}.path '{entry.Value}' ({NotWeighed})");
                        break;
                }
            }
            else if (entry is { Section: "includeif", Subsection: { } onRemotes, Key: "path" } && gitDirectory.RemoteAddresses is { } addresses
                && onRemotes.StartsWith(OnTheRemotes, StringComparison.Ordinal)
                && Encoding.UTF8.GetBytes(onRemotes[OnTheRemotes.Length..]) is var glob
                && addresses.Any(address => GitWildmatch.Matches(glob, Encoding.UTF8.GetBytes(address), caseFold: false)))
            {
                include = entry with { Section = "include", Subsection = null };
                forbids = true;
            }

            if (!GitConfigText.Includes(include) || include.Value is not { Length: > 0 } path)
            {
                kept.Add(include);
                continue;
            }

            made = true;

            if (path.StartsWith("~/", StringComparison.Ordinal) && gitDirectory.Home is null)
            {
                // From a home where none is set: git refuses the configuration whole, over the mirror as where it stands.
                kept.Add(include);
                continue;
            }

            if (Found(path) is not { } whole)
            {
                notCarried.Add($"{entry.Name} '{path}' ({NotFollowed})");
                continue;
            }

            if (included(whole, forbids) is { } named)
            {
                kept.Add(include with { Value = named });
            }
        }

        if (!made)
        {
            return null;
        }

        if (all.Any(entry => entry.Section.Length == 0))
        {
            throw new FormatException("a key stands before any section, which the tool writes none of, so it cannot name what the file includes as git would read it");
        }

        var text = new StringBuilder();

        foreach (var entry in kept)
        {
            text.Append(GitConfigText.Entry(entry));
        }

        return new GitMadeConfiguration(text.ToString(), notCarried);

        // As git finds an include's file (its interpolate_path, then the including file's directory): whole from the root, from
        // the home directory after a ~/, else from the file's own directory; null where it starts at another user's home or
        // at git's own prefix.
        string? Found(string path)
            => path.StartsWith('/') ? path
                : path.StartsWith("~/", StringComparison.Ordinal) ? gitDirectory.Home + path[1..]
                : path.StartsWith('~') || path.StartsWith("%(prefix)/", StringComparison.Ordinal) ? null
                : Path.GetFullPath(path, directory);
    }

    /// <summary>The pattern of a condition on the git directory, and whether it is folded; null where <paramref name="condition"/> is of another kind.</summary>
    private static (string Pattern, bool CaseFold)? OnTheGitDirectory(string condition)
        => condition.StartsWith("gitdir:", StringComparison.Ordinal) ? (condition["gitdir:".Length..], false)
            : condition.StartsWith("gitdir/i:", StringComparison.Ordinal) ? (condition["gitdir/i:".Length..], true)
            : null;

    /// <summary>What a condition on the remotes' addresses starts with, the pattern after it weighed as git's <c>include_by_remote_url</c> weighs it.</summary>
    private const string OnTheRemotes = "hasconfig:remote.*.url:";

    /// <summary>
    /// Whether the conditional include on the git directory whose pattern is <paramref name="pattern"/> includes, as git
    /// weighs it (its <c>include_by_gitdir</c>): every name with <c>/</c> between its parts, as git for Windows names them; a
    /// <c>~</c> before a <c>/</c>, or alone, the home directory where one is set; a <c>.</c> before a separator the directory
    /// of the configuration, whole, which the git directory must start with, byte for byte - folded where
    /// <paramref name="caseFold"/> - before the rest is weighed, the separator kept as written; any other pattern not from the
    /// root - the system's root, a drive's on Windows - weighed after <c>**/</c>; one that ends in a separator weighed with
    /// <c>**</c> after it - against the git directory as the system names it whole, then, where that fails past the start,
    /// as it is named (<see cref="GitWildmatch"/>). Null where git would weigh it from what the tool cannot read as git does:
    /// another user's home (<c>~name</c>), git's own prefix (<c>%(prefix)/</c>).
    /// </summary>
    /// <param name="pattern">The pattern, after <c>gitdir:</c> or <c>gitdir/i:</c>.</param>
    /// <param name="caseFold">Whether it is weighed folded, as <c>gitdir/i:</c> is.</param>
    /// <param name="gitDirectory">The git directory, and what it is weighed from.</param>
    internal static bool? GitDirectoryMatches(string pattern, bool caseFold, GitDirectoryNames gitDirectory)
    {
        ArgumentNullException.ThrowIfNull(pattern);
        ArgumentNullException.ThrowIfNull(gitDirectory);

        if (pattern.StartsWith("%(prefix)/", StringComparison.Ordinal) || (pattern.StartsWith('~') && pattern.Length > 1 && pattern[1] != '/'))
        {
            return null;
        }

        // As git weighs it: from the home's real path, each link followed (interpolate_path with the real home); where the tool
        // cannot tell that, no such condition is weighed: git over the mirror weighs it, reading the same home, and it is said.
        if (pattern.StartsWith('~') && gitDirectory.Home is { } home)
        {
            if (gitDirectory.RealHome is "")
            {
                return null;
            }

            pattern = Slashed(gitDirectory.RealHome ?? home) + pattern[1..];
        }

        var prefix = 0;

        if (pattern.Length > 1 && pattern[0] == '.' && IsSeparator(pattern[1]))
        {
            var directory = Slashed(gitDirectory.ConfigurationDirectory);
            pattern = directory + pattern[1..];
            prefix = Encoding.UTF8.GetByteCount(directory) + 1;
        }
        else if (!Path.IsPathRooted(pattern))
        {
            pattern = "**/" + pattern;
        }

        if (pattern.Length > 0 && IsSeparator(pattern[^1]))
        {
            pattern += "**";
        }

        var weighed = Encoding.UTF8.GetBytes(pattern);

        // As git: the whole name first; where its start fails, no more; where the rest does, the name as it is named.
        return Matched(gitDirectory.Whole) ?? Matched(gitDirectory.Named) ?? false;

        // Null where the start matched and the rest did not: git weighs the next name then.
        bool? Matched(string named)
        {
            var text = Encoding.UTF8.GetBytes(Slashed(named));

            if (text.Length < prefix || !Same(weighed.AsSpan(0, prefix), text.AsSpan(0, prefix)))
            {
                return false;
            }

            return GitWildmatch.Matches(weighed.AsSpan(prefix), text.AsSpan(prefix), caseFold) ? true : null;
        }

        // A separator as git reads one in a path: '/', and the system's own.
        static bool IsSeparator(char letter) => letter == '/' || letter == Path.DirectorySeparatorChar;

        // A name as git for Windows names it, its parts parted by '/'; as it is where '/' is the system's separator.
        static string Slashed(string name) => PathContainment.Forward(name);

        bool Same(ReadOnlySpan<byte> left, ReadOnlySpan<byte> right)
        {
            for (var at = 0; at < left.Length; at++)
            {
                if (caseFold ? Folded(left[at]) != Folded(right[at]) : left[at] != right[at])
                {
                    return false;
                }
            }

            return true;
        }

        static byte Folded(byte value) => value is >= (byte)'A' and <= (byte)'Z' ? (byte)(value + 32) : value;
    }

    /// <summary>
    /// Whether <paramref name="entry"/> is a key of a remote or a branch taken (<see cref="RemoteKeys"/>,
    /// <see cref="BranchKeys"/>, <see cref="PushDefault"/>), and, where it is, why it is not carried
    /// (<paramref name="why"/>, null where it is): a key with no value, which git refuses; one with a control character
    /// in its subsection or its value, which no remote's name, address or ref holds; and an address git may not reach
    /// (<see cref="GitTransport.Refused"/>) - a remote's <c>url</c> or <c>pushurl</c>, and a branch's remote or the default
    /// push remote where it is no remote's name but an address, holding a <c>/</c> or a <c>:</c>.
    /// </summary>
    private static bool OfARemote(GitConfigEntry entry, bool windows, out string? why)
    {
        why = null;
        bool address;

        if (entry is { Section: "remote", Subsection: not null } && RemoteKeys.Contains(entry.Key, StringComparer.Ordinal))
        {
            address = entry.Key is "url" or "pushurl";
        }
        else if (entry is { Section: "branch", Subsection: not null } && BranchKeys.Contains(entry.Key, StringComparer.Ordinal))
        {
            address = entry.Key is "remote" or "pushremote";
        }
        else if (string.Equals(entry.Name, PushDefault, StringComparison.Ordinal))
        {
            address = true;
        }
        else
        {
            return false;
        }

        if (entry.Value is not { } value)
        {
            why = "it has no value, which git refuses for it";
        }
        else if (value.Any(char.IsControl) || (entry.Subsection?.Any(char.IsControl) ?? false))
        {
            why = "it holds a control character, which no remote's name, address or ref holds";
        }
        else if (address && (entry.Key is "url" or "pushurl" || value.Contains('/', StringComparison.Ordinal) || value.Contains(':', StringComparison.Ordinal)))
        {
            why = GitTransport.Refused(value, windows);
        }

        return true;
    }
}

/// <summary>The configuration a mirror makes of a git directory's (<see cref="GitMirrorSettings.Made"/>).</summary>
/// <param name="Text">The file, as git reads it.</param>
/// <param name="NotCarried">Each key of the work's it does not carry that a reader of the repository would miss, by its name and value, and why.</param>
internal sealed record GitMadeConfiguration(string Text, IReadOnlyList<string> NotCarried);

/// <summary>
/// A remote's address set in a file a condition on the remotes includes - directly, or through the files it includes - which
/// git refuses, and the configuration whole with it (its <c>forbid_remote_url</c>): a made configuration that carries such an
/// include as one of no condition refuses it the same (<see cref="GitMirrorSettings.Whole"/>).
/// </summary>
/// <param name="name">The key that sets the address.</param>
/// <param name="file">The file that sets it.</param>
internal sealed class GitRemoteAddressRefusedException(string name, string file)
    : FormatException($"'{name}' is set in '{file}', which includeIf.hasconfig:remote.*.url includes, directly or through other includes, which git refuses: no remote's address is set in a file included so");

/// <summary>A git directory as git weighs a conditional include on it (<see cref="GitMirrorSettings.GitDirectoryMatches"/>).</summary>
/// <param name="Named">The git directory as git names it, whole.</param>
/// <param name="Whole">The same as the system names it, each link on the way followed.</param>
/// <param name="ConfigurationDirectory">The directory of the configuration the condition is in, each link on the way followed: what <c>./</c> stands for.</param>
/// <param name="Home">The home directory git reads an include's <c>~</c> as; null where none is set.</param>
internal sealed record GitDirectoryNames(string Named, string Whole, string ConfigurationDirectory, string? Home)
{
    /// <summary>
    /// The home's real path, each link on the way followed, which git weighs a condition's <c>~</c> as; empty where the tool
    /// cannot tell it, and weighs no such condition; the home as named where not given.
    /// </summary>
    public string? RealHome { get; init; }

    /// <summary>
    /// Every remote's address the repository's configuration sets, as git weighs a condition on them, where the file is
    /// carried in a configuration the tool made, which does not carry them all (<see cref="GitMirrorSettings.Whole"/>); null
    /// where git over the mirror reads the same addresses as where it stands.
    /// </summary>
    public IReadOnlyList<string>? RemoteAddresses { get; init; }
}
