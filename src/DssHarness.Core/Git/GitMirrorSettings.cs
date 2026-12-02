using System.Text;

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
/// conditional include - is said (<see cref="GitMadeConfiguration.NotCarried"/>).
/// </summary>
internal static class GitMirrorSettings
{
    /// <summary>
    /// The keys taken, by their whole lowercased names, or by a section's name and a dot for every key of a section: how
    /// the repository is kept (its format and every extension, its index), how its files read (letter case, links, modes,
    /// line endings, the sparse checkout) and who writes its commits - each a word, a number or a name, never a program or a
    /// place. No housekeeping is taken: every git over a mirror is kept from it whatever a configuration says
    /// (<see cref="GitOwnSettings.NoHousekeeping"/>).
    /// </summary>
    internal static IReadOnlyList<string> Taken { get; } =
    [
        "core.repositoryformatversion", "core.bare", "core.filemode", "core.symlinks", "core.ignorecase",
        "core.precomposeunicode", "core.autocrlf", "core.eol", "core.safecrlf", "core.quotepath", "core.logallrefupdates",
        "core.sparsecheckout", "core.sparsecheckoutcone", "core.checkstat", "core.trustctime", "core.protecthfs",
        "core.protectntfs", "extensions.", "index.", "user.name", "user.email",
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
    /// file, which change how a file reads - in the order of the keys, a remote at its first.
    /// </summary>
    /// <param name="entries">Every key set, in the order git reads them.</param>
    internal static GitMadeConfiguration Made(IEnumerable<GitConfigEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);

        var text = new StringBuilder();
        var notCarried = new List<string>();
        List<GitConfigEntry> all = [.. entries];

        // Each remote a key of which is not carried, with each such key and why: carried not at all.
        var refused = new Dictionary<string, List<string>>(StringComparer.Ordinal);

        foreach (var entry in all)
        {
            if (entry is { Section: "remote", Subsection: { } remote } && OfARemote(entry, out var why) && why is not null)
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

            if (!OfARemote(entry, out var why))
            {
                continue;
            }

            if (entry is { Section: "remote", Subsection: { } remote } && refused.TryGetValue(remote, out var whys))
            {
                if (told.Add(remote))
                {
                    notCarried.Add($"remote '{remote}' ({string.Join("; ", whys)})");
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

    /// <summary>
    /// Whether <paramref name="entry"/> is a key of a remote or a branch taken (<see cref="RemoteKeys"/>,
    /// <see cref="BranchKeys"/>, <see cref="PushDefault"/>), and, where it is, why it is not carried
    /// (<paramref name="why"/>, null where it is): a key with no value, which git refuses; one with a control character
    /// in its subsection or its value, which no remote's name, address or ref holds; and an address git may not reach
    /// (<see cref="GitTransport.Refused"/>) - a remote's <c>url</c> or <c>pushurl</c>, and a branch's remote or the default
    /// push remote where it is no remote's name but an address, holding a <c>/</c> or a <c>:</c>.
    /// </summary>
    private static bool OfARemote(GitConfigEntry entry, out string? why)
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
            why = GitTransport.Refused(value);
        }

        return true;
    }
}

/// <summary>The configuration a mirror makes of a git directory's (<see cref="GitMirrorSettings.Made"/>).</summary>
/// <param name="Text">The file, as git reads it.</param>
/// <param name="NotCarried">Each key of the work's it does not carry that a reader of the repository would miss, by its name and value, and why.</param>
internal sealed record GitMadeConfiguration(string Text, IReadOnlyList<string> NotCarried);
