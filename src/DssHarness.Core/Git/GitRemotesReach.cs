using System.Globalization;
using System.Text;

namespace DssHarness.Core.Git;

/// <summary>How git looks up a word of a command line that names a repository (<see cref="GitRepositoryWords.Lookup"/>).</summary>
public enum GitWordLookup
{
    /// <summary>
    /// A remote's name where git has a remote by it - one its configuration gives an address to fetch from, or, for a name
    /// it reads a legacy file by (<see cref="GitRemotes.IsNick"/>), one a legacy file gives one - and the address it spells
    /// where git has none: git's <c>remote_get</c>.
    /// </summary>
    Remote,

    /// <summary>
    /// A group of remotes where git's configuration lists one by it (<c>remotes.&lt;group&gt;</c>), each of its remotes
    /// looked up so in turn, and the word as <see cref="Remote"/> reads it besides: a fetch of one word, which fetches a group
    /// of more than one remote and reads a group of one as the word itself, and a push, which a newer git makes to each
    /// remote of a group.
    /// </summary>
    RemoteOrGroup,

    /// <summary>
    /// A group of remotes, its remotes looked up as <see cref="RemoteOrGroup"/> reads them, or else a remote git has by it,
    /// alone: any other word git refuses, so it reaches nothing - a fetch's <c>--multiple</c>, a <c>remote update</c>.
    /// </summary>
    Configured,

    /// <summary>An address alone, as given, git's rewrites made of it - the one a <c>remote add</c> adds.</summary>
    Address,
}

/// <summary>What git reaches where no word of a command line names a repository (<see cref="GitRepositoryWords.Unnamed"/>).</summary>
public enum GitRemoteDefault
{
    /// <summary>Nothing.</summary>
    None,

    /// <summary>
    /// The remote the branch HEAD names tracks (<c>branch.&lt;name&gt;.remote</c>), else the sole remote where git's
    /// configuration gives exactly one, as a newer git picks it, and <c>origin</c> where git has a remote by it, as an older
    /// git picks it, both weighed - git's <c>remote_get</c> of none - and, for a verb that reaches every remote by an option,
    /// every remote where <c>fetch.all</c> is set.
    /// </summary>
    Fetch,

    /// <summary>
    /// The remote the branch HEAD names pushes to (<c>branch.&lt;name&gt;.pushRemote</c>), else <c>remote.pushDefault</c>,
    /// else the one it tracks, else the sole remote and <c>origin</c>, as <see cref="Fetch"/> weighs them - git's
    /// <c>pushremote_get</c> of none.
    /// </summary>
    Push,

    /// <summary>
    /// The group <c>default</c> where git's configuration sets one, else every remote its skip settings leave - and so for a
    /// last word <c>default</c> where none is set: <c>remote update</c>'s.
    /// </summary>
    Update,
}

/// <summary>One word of a command line that names a repository (<see cref="GitMirrors.RemotesAsked"/>).</summary>
/// <param name="Option">The option that names it; null for an operand.</param>
/// <param name="Word">The word.</param>
/// <param name="Lookup">How git looks it up.</param>
internal readonly record struct GitRemoteWord(string? Option, string Word, GitWordLookup Lookup);

/// <summary>What a command line asks of git's remotes (<see cref="GitMirrors.RemotesAsked"/>).</summary>
/// <param name="Global">
/// Git's own options before the verb - a setting a <c>-c</c> gives among them, which makes a remote or rewrites an address
/// as the configuration's do - each question of git asked with them, as the command is.
/// </param>
/// <param name="Words">Each word that names a repository, in order.</param>
/// <param name="Unnamed">
/// What git reaches as no word names one - and for <see cref="GitRemoteDefault.Update"/>, where the last word is
/// <c>default</c> too, which git reads so; <see cref="GitRemoteDefault.None"/> where a word names one.
/// </param>
/// <param name="All">The option given with which git reaches every remote its skip settings leave; null where none is.</param>
/// <param name="ByDefault">Whether the verb reaches every remote by an option, so git's <c>fetch.all</c> makes no word reach them too.</param>
/// <param name="Push">Whether it reaches the addresses a remote pushes to, weighed beside the one it fetches from.</param>
internal sealed record GitRemoteAsk(IReadOnlyList<string> Global, IReadOnlyList<GitRemoteWord> Words, GitRemoteDefault Unnamed, string? All, bool ByDefault, bool Push);

/// <summary>
/// What git reaches by a command line's remotes (<see cref="GitRemotes.Reached"/>): each address, as git reaches it - its
/// rewrites made - with what leads there, said; and why that is not known, null where it is.
/// </summary>
/// <param name="Addresses">Each address with what leads there, in order.</param>
/// <param name="Unknown">Why what git reaches is not known; null where it is.</param>
internal sealed record GitRemoteReach(IReadOnlyList<(string Address, string Said)> Addresses, string? Unknown)
{
    /// <summary>What git reaches is not known, for <paramref name="why"/>.</summary>
    /// <param name="why">Why, to end a clause.</param>
    public static GitRemoteReach NotKnown(string why) => new([], why);
}

/// <summary>A remote as git's legacy files keep it (<see cref="GitRemotes.Legacy"/>).</summary>
/// <param name="Kept">Whether a file keeps it, which makes it a remote git has though it gives it no address.</param>
/// <param name="Addresses">The addresses the files give it, in order.</param>
internal sealed record GitLegacyRemote(bool Kept, IReadOnlyList<string> Addresses);

/// <summary>
/// One address git's rewrites are asked of (<see cref="GitRemotes.Chosen"/>): what leads to it, said - the word, the
/// option, a group or a default on the way, ending in the remote's name or the word; the address as a configuration, a
/// legacy file or the command line gives it; whether it is a remote's; and whether the addresses git pushes to by it are
/// weighed beside the one it fetches from.
/// </summary>
internal readonly record struct GitRemoteSource(string Lead, string Raw, bool Remote, bool Pushed);

/// <summary>
/// The remotes git's configuration names and the addresses chosen of them for a command line (<see cref="GitRemotes.Chosen"/>),
/// each given git as a remote of the tool's own - <see cref="Prefix"/> and its place among them - so git's own list of its
/// remotes (<see cref="GitRemotes.AddressesAsked"/>) says each as git reaches it; and why what git reaches is not known,
/// null where it is.
/// </summary>
internal sealed record GitRemoteChoice(IReadOnlyList<GitRemoteSource> Sources, IReadOnlyList<string> Raws, string Prefix, string? Unknown)
{
    /// <summary>The settings that give git each address as a remote of the tool's own, by its place among them.</summary>
    public IReadOnlyList<(string Name, string Value)> Settings => [.. Raws.Select((raw, at) => (FormattableString.Invariant($"remote.{Prefix}{at}.url"), raw))];
}

/// <summary>
/// What git's configuration says of its remotes, read from git's own list of it (<see cref="GitRemotes.ConfigurationAsked"/>):
/// every level git reads - the system's, the user's, the repository's and the worktree's, each include git follows and the
/// command line's settings - in git's order, each name as git spells it (its section and key lowered, a subsection as
/// written). Read as git's <c>remote.c</c> and fetch read it: a remote by every <c>remote.&lt;name&gt;</c> setting whose
/// name does not start with <c>/</c> - one of an empty name (<c>[remote ""]</c>) a remote all the same, named as git's
/// <c>make_remote</c> names it, by the rest of the setting's name: <c>remote..url</c> a remote <c>.url</c>, each key its
/// own remote; each address it fetches from - an empty one, which a newer git takes as clearing
/// those before it, cleared so, each before it still kept, as an older git keeps them - and each it pushes to; whether its
/// skip settings leave it out of a fetch of every remote; the groups (<c>remotes.&lt;group&gt;</c>), each value parted at
/// whitespace; each branch's remote and push remote and <c>remote.pushDefault</c>, the last one set winning, an empty one
/// among them; whether a
/// group <c>default</c> is set; and <c>fetch.all</c>.
/// </summary>
internal sealed class GitRemoteSettings
{
    private readonly Dictionary<string, Remote> _remotes = new(StringComparer.Ordinal);
    private readonly List<string> _names = [];
    private readonly Dictionary<string, List<string>> _groups = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _tracked = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _pushedTo = new(StringComparer.Ordinal);

    /// <summary>Each remote's name its configuration gives it, in the order git first meets it.</summary>
    public IReadOnlyList<string> Names => _names;

    /// <summary><c>remote.pushDefault</c>; null where it is not set.</summary>
    public string? PushDefault { get; private set; }

    /// <summary>Whether a group <c>default</c> is set, however it is: <c>remote update</c> then reaches it.</summary>
    public bool DefaultGroup { get; private set; }

    /// <summary>
    /// Whether <c>fetch.all</c> is set, as git reads a boolean: a value git reads as none, which a git that knows it refuses
    /// to run by, weighed as set.
    /// </summary>
    public bool FetchAll { get; private set; }

    /// <summary>Whether a branch's remote is set - or, for <paramref name="push"/>, a branch's push remote - so the branch HEAD names chooses what git reaches by default.</summary>
    /// <param name="push">Whether a push's default is asked.</param>
    public bool NamesBranches(bool push) => _tracked.Count > 0 || (push && _pushedTo.Count > 0);

    /// <summary>Reads git's list of its configuration, each entry its name, a line feed and its value - none for a name alone - parted by NULs.</summary>
    /// <param name="listed">What git answered <see cref="GitRemotes.ConfigurationAsked"/>.</param>
    public static GitRemoteSettings Of(string listed)
    {
        ArgumentNullException.ThrowIfNull(listed);

        var settings = new GitRemoteSettings();

        foreach (var entry in listed.Split('\0'))
        {
            var feed = entry.IndexOf('\n', StringComparison.Ordinal);
            var name = feed < 0 ? entry : entry[..feed];
            var value = feed < 0 ? null : entry[(feed + 1)..];
            var first = name.IndexOf('.', StringComparison.Ordinal);
            var last = name.LastIndexOf('.');

            if (first <= 0 || last == name.Length - 1)
            {
                continue;
            }

            var section = name[..first];
            var key = name[(last + 1)..];
            var subsection = last > first ? name[(first + 1)..last] : null;

            switch (section)
            {
                case "remote" when subsection is { Length: > 0 } remote && remote[0] != '/':
                    settings.Remoted(remote, key, value);
                    break;
                case "remote" when subsection is { Length: 0 }:
                    // git's make_remote takes a name of no length to its end: the key, and the dot before it.
                    settings.Remoted(name[(first + 1)..], key, value);
                    break;
                case "remote" when subsection is null && key == "pushdefault" && value is not null:
                    settings.PushDefault = value;
                    break;
                case "remotes":
                    settings.Grouped(name[(first + 1)..], value);
                    break;
                case "branch" when subsection is { Length: > 0 } branch && value is not null && key is "remote" or "pushremote":
                    (key == "remote" ? settings._tracked : settings._pushedTo)[branch] = value;
                    break;
                case "fetch" when subsection is null && key == "all":
                    settings.FetchAll = Truth(value) ?? true;
                    break;
            }
        }

        return settings;
    }

    /// <summary>Whether git has a remote of <paramref name="name"/> by its configuration, an address or none.</summary>
    /// <param name="name">The remote's name.</param>
    public bool Configures(string name) => _remotes.ContainsKey(name);

    /// <summary>Each address the configuration gives the remote <paramref name="name"/> to fetch from, as any git keeps one, in order; none where it gives none.</summary>
    /// <param name="name">The remote's name.</param>
    public IReadOnlyList<string> Fetches(string name) => _remotes.TryGetValue(name, out var remote) ? remote.Urls : [];

    /// <summary>Whether an address to fetch from is left the remote <paramref name="name"/> where an empty one clears those before it, as a newer git takes it.</summary>
    /// <param name="name">The remote's name.</param>
    public bool FetchesLeft(string name) => _remotes.TryGetValue(name, out var remote) && remote.Left;

    /// <summary>Each address the configuration gives the remote <paramref name="name"/> to push to, in order.</summary>
    /// <param name="name">The remote's name.</param>
    public IReadOnlyList<string> Pushes(string name) => _remotes.TryGetValue(name, out var remote) ? remote.PushUrls : [];

    /// <summary>
    /// Whether every git leaves the remote <paramref name="name"/> out of a fetch of every remote: the last of
    /// <c>skipFetchAll</c> and <c>skipDefaultUpdate</c> set, as a newer git reads them, and the last <c>skipDefaultUpdate</c>,
    /// as an older git reads it alone, both true.
    /// </summary>
    /// <param name="name">The remote's name.</param>
    public bool Skipped(string name) => _remotes.TryGetValue(name, out var remote) && remote.Skip is true && remote.SkipOlder is true;

    /// <summary>The remotes and groups the group <paramref name="name"/> lists, in order; none where it lists none.</summary>
    /// <param name="name">The group's name, as git matches it against the rest of a <c>remotes.</c> setting's name.</param>
    public IReadOnlyList<string> Group(string name) => _groups.TryGetValue(name, out var members) ? members : [];

    /// <summary>The remote the branch <paramref name="branch"/> tracks; null where none is set.</summary>
    /// <param name="branch">The branch's name.</param>
    public string? Tracked(string branch) => _tracked.GetValueOrDefault(branch);

    /// <summary>The remote the branch <paramref name="branch"/> pushes to; null where none is set.</summary>
    /// <param name="branch">The branch's name.</param>
    public string? PushedTo(string branch) => _pushedTo.GetValueOrDefault(branch);

    /// <summary>A setting of the remote <paramref name="name"/>, which makes it git's remote whatever its key.</summary>
    private void Remoted(string name, string key, string? value)
    {
        if (!_remotes.TryGetValue(name, out var remote))
        {
            remote = new Remote();
            _remotes[name] = remote;
            _names.Add(name);
        }

        switch (key)
        {
            case "url" when value is { Length: > 0 }:
                remote.Urls.Add(value);
                remote.Left = true;
                break;
            case "url" when value is not null:
                remote.Left = false;
                break;
            case "pushurl" when value is { Length: > 0 }:
                remote.PushUrls.Add(value);
                break;
            case "skipfetchall":
                remote.Skip = Truth(value);
                break;
            case "skipdefaultupdate":
                remote.Skip = Truth(value);
                remote.SkipOlder = remote.Skip;
                break;
        }
    }

    /// <summary>A setting of the group <paramref name="name"/>: its value's words, parted at a space, a tab or a line feed, as git parts them.</summary>
    private void Grouped(string name, string? value)
    {
        DefaultGroup |= name == "default";

        if (!_groups.TryGetValue(name, out var members))
        {
            members = [];
            _groups[name] = members;
        }

        members.AddRange((value ?? string.Empty).Split([' ', '\t', '\n'], StringSplitOptions.RemoveEmptyEntries));
    }

    /// <summary>
    /// A value as git reads a boolean (<c>git_parse_maybe_bool</c>): a name alone true, an empty value false, true, yes and
    /// on, false, no and off in any case, a whole number by whether it is not zero; null where it is none of these.
    /// </summary>
    private static bool? Truth(string? value)
    {
        if (value is null)
        {
            return true;
        }

        if (value.Length == 0 || value.Equals("false", StringComparison.OrdinalIgnoreCase) || value.Equals("no", StringComparison.OrdinalIgnoreCase) || value.Equals("off", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (value.Equals("true", StringComparison.OrdinalIgnoreCase) || value.Equals("yes", StringComparison.OrdinalIgnoreCase) || value.Equals("on", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return long.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number) ? number != 0 : null;
    }

    /// <summary>One remote's settings, as git keeps them.</summary>
    private sealed class Remote
    {
        public List<string> Urls { get; } = [];

        public bool Left { get; set; }

        public List<string> PushUrls { get; } = [];

        public bool? Skip { get; set; }

        public bool? SkipOlder { get; set; }
    }
}

/// <summary>
/// Which addresses a git command reaches by its remotes, by git's own resolution: the one owner of the answer. What the
/// command line asks (<see cref="GitMirrors.RemotesAsked"/>) is resolved over git's own list of its configuration - every
/// level and include git reads, and the settings the command line's own <c>-c</c> gives (<see cref="ConfigurationAsked"/>)
/// - and, where a default is asked and a branch's remote is set, the branch HEAD names (<see cref="BranchAsked"/>): each
/// word a remote's name where git has a remote by it - any name its configuration gives a setting that does not start
/// with <c>/</c>, or a legacy file does for a name git reads one by (<see cref="IsNick"/>) - a group's remotes where it
/// names a group, and the address it spells otherwise; no word the remote git defaults to; an option of every remote
/// each one its skip settings leave (<see cref="Chosen"/>). The addresses chosen are then given git as remotes of the
/// tool's own, and git's own list of its remotes says each as git reaches it, its <c>insteadOf</c> and
/// <c>pushInsteadOf</c> rewrites made (<see cref="AddressesAsked"/>, <see cref="Reached"/>): three questions of git at
/// most, however many words, remotes and groups, each asked where and as the command runs - over a mirror, of the
/// configuration git there reads. Where git's versions part - an empty address that clears those before it, the newer
    /// <c>skipFetchAll</c>, <c>fetch.all</c>, a push to a group and the remote no word names where git's configuration gives
/// one alone - what any reaches is weighed.
/// </summary>
public static partial class GitRemotes
{
    /// <summary>
    /// What git is asked for its configuration: its whole list, every level it reads and each include it follows, each entry
    /// ended by a NUL.
    /// </summary>
    internal static IReadOnlyList<string> ConfigurationAsked { get; } = ["config", "-z", "--list", "--includes"];

    /// <summary>What git is asked for the branch HEAD names: its 1 says HEAD names none.</summary>
    internal static IReadOnlyList<string> BranchAsked { get; } = ["symbolic-ref", "-q", "HEAD"];

    /// <summary>
    /// What git is asked for the addresses it reaches: its own list of its remotes, each with the address it fetches from
    /// and those it pushes to, as it reaches them - its rewrites made.
    /// </summary>
    internal static IReadOnlyList<string> AddressesAsked { get; } = ["remote", "-v"];

    /// <summary>The start of the name of every remote the tool gives git for one address (<see cref="GitRemoteChoice"/>), lengthened past every remote of git's that starts so.</summary>
    private const string Ours = "dssharness-reach-";

    /// <summary>
    /// Whether what <paramref name="asked"/> asks needs the branch HEAD names: a default of a fetch or a push, where git's
    /// configuration <paramref name="settings"/> sets a branch's remote - else the branch chooses nothing.
    /// </summary>
    /// <param name="asked">What the command line asks.</param>
    /// <param name="settings">Git's configuration, as git lists it.</param>
    internal static bool AsksBranch(GitRemoteAsk asked, GitRemoteSettings settings)
    {
        ArgumentNullException.ThrowIfNull(asked);
        ArgumentNullException.ThrowIfNull(settings);

        return asked.Unnamed is GitRemoteDefault.Fetch or GitRemoteDefault.Push && settings.NamesBranches(asked.Unnamed is GitRemoteDefault.Push);
    }

    /// <summary>The branch git's answer to <see cref="BranchAsked"/> names - the name below <c>refs/heads/</c>; null where it names no branch.</summary>
    /// <param name="answered">What git answered.</param>
    internal static string? BranchOf(string answered)
    {
        ArgumentNullException.ThrowIfNull(answered);

        const string Heads = "refs/heads/";
        var named = answered.TrimEnd('\n', '\r');

        return named.StartsWith(Heads, StringComparison.Ordinal) && named.Length > Heads.Length ? named[Heads.Length..] : null;
    }

    /// <summary>
    /// The remote git's legacy files keep by a name, read as git reads them (<c>read_remotes_file</c>,
    /// <c>read_branches_file</c>): <c>remotes/&lt;name&gt;</c> first - each line's end trimmed, each address after a
    /// <c>URL:</c> and the spaces after it - and only where it gives none <c>branches/&lt;name&gt;</c>, its first line trimmed,
    /// what stands before a <c>#</c> its address. Git lists neither anywhere, so they are read so.
    /// </summary>
    /// <param name="read">Reads a file of that name in the common directory's <c>remotes</c> or <c>branches</c>; null where none is there.</param>
    internal static GitLegacyRemote Legacy(Func<string, byte[]?> read)
    {
        ArgumentNullException.ThrowIfNull(read);

        char[] spaces = [' ', '\t', '\n', '\r'];
        var addresses = new List<string>();
        var remotes = read("remotes");

        if (remotes is not null)
        {
            foreach (var line in Encoding.UTF8.GetString(remotes).Split('\n'))
            {
                var text = line.TrimEnd(spaces);

                if (text.StartsWith("URL:", StringComparison.Ordinal) && text[4..].TrimStart(spaces) is { Length: > 0 } address)
                {
                    addresses.Add(address);
                }
            }

            if (addresses.Count > 0)
            {
                return new GitLegacyRemote(true, addresses);
            }
        }

        if (read("branches") is { } branches && Encoding.UTF8.GetString(branches).Split('\n')[0].Trim(spaces) is { Length: > 0 } first)
        {
            var address = first.Split('#', 2)[0];

            return new GitLegacyRemote(true, address.Length > 0 ? [address] : []);
        }

        return new GitLegacyRemote(remotes is not null, []);
    }

    /// <summary>
    /// The addresses <paramref name="asked"/> reaches by git's configuration <paramref name="settings"/>, chosen as git chooses
    /// them, each with what leads there: each word as its lookup reads it (<see cref="GitWordLookup"/>) - a group's remotes
    /// each in turn, every group once however many name it; every remote the skip settings leave for an option of every
    /// remote; and where no word names one, the default (<see cref="GitRemoteDefault"/>), by the branch HEAD names,
    /// <paramref name="branch"/> - a push's weighed as a word naming it is, a group's remotes among them, as a newer git
    /// pushes to a group's. A name of no length - a word, a branch's remote or push remote, <c>remote.pushDefault</c> - is
    /// given all the same, as git's <c>remote.c</c> takes one (<c>git_config_string</c> refuses no value alone): no remote's,
    /// it is the address it spells, which git reaches only by a rewrite of its own (<c>insteadOf</c>), weighed as any address
    /// is. A remote's addresses are those its configuration gives it to fetch from, every one any git keeps,
    /// and for a push those it pushes to; and where no address to fetch from is left it - none given, or an empty one that
    /// clears those before it, as a newer git takes it - those a legacy file gives it, else, where the name was given, the
    /// address it spells. Linear in the words, the remotes and the groups' lists.
    /// </summary>
    /// <param name="asked">What the command line asks.</param>
    /// <param name="settings">Git's configuration, as git lists it.</param>
    /// <param name="branch">The branch HEAD names; null where it names none.</param>
    /// <param name="legacy">The remote git's legacy files keep by a name (<see cref="Legacy"/>); null where a file is there and could not be read.</param>
    internal static GitRemoteChoice Chosen(GitRemoteAsk asked, GitRemoteSettings settings, string? branch, Func<string, GitLegacyRemote?> legacy)
    {
        ArgumentNullException.ThrowIfNull(asked);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(legacy);

        var sources = new List<GitRemoteSource>();
        var raws = new List<string>();
        var placed = new Dictionary<string, int>(StringComparer.Ordinal);
        var grouped = new HashSet<string>(StringComparer.Ordinal);
        var kept = new Dictionary<string, GitLegacyRemote?>(StringComparer.Ordinal);
        string? unknown = null;

        foreach (var word in asked.Words)
        {
            Word(word.Option is null ? $"it names '{word.Word}'" : $"its option '{word.Option}' names '{word.Word}'", word.Word, word.Lookup);
        }

        if (asked.All is { } every)
        {
            All($"its option '{every}' reaches");
        }

        switch (asked.Unnamed)
        {
            case GitRemoteDefault.Fetch:
                if (branch is not null && settings.Tracked(branch) is { } tracked)
                {
                    Remote($"it names no repository, and git reaches '{tracked}'", tracked, given: true);
                }
                else
                {
                    Defaulted("reaches");
                }

                if (asked.ByDefault && settings.FetchAll)
                {
                    All("it names no repository, and git's fetch.all reaches");
                }

                break;
            case GitRemoteDefault.Push:
                var pushedTo = (branch is null ? null : settings.PushedTo(branch)) ?? settings.PushDefault ?? (branch is null ? null : settings.Tracked(branch));

                if (pushedTo is not null)
                {
                    Word($"it names no repository, and git pushes to '{pushedTo}'", pushedTo, GitWordLookup.RemoteOrGroup);
                }
                else
                {
                    Defaulted("pushes to");
                }

                break;
            // No word, or a last one of default, is the group default where one is set, else every remote: git's own
            // reading of a remote update.
            case GitRemoteDefault.Update when asked.Words.Count == 0 && settings.DefaultGroup:
                Word("it names no remote, and git reaches 'default'", "default", GitWordLookup.Configured);
                break;
            case GitRemoteDefault.Update when asked.Words.Count == 0:
                All("it names no remote, and git reaches");
                break;
            case GitRemoteDefault.Update when asked.Words[asked.Words.Count - 1].Word == "default" && !settings.DefaultGroup:
                All("it names 'default', which no group is, and git reaches");
                break;
        }

        // Longer than every name of git's that starts so, so none of git's starts with it.
        var longest = settings.Names.Where(name => name.StartsWith(Ours, StringComparison.Ordinal)).Select(name => name.Length - Ours.Length + 1).DefaultIfEmpty(0).Max();

        return new GitRemoteChoice(sources, raws, Ours + new string('-', longest), unknown);

        // No remote the branch names: git's remote.c (remotes_remote_for_branch) takes the sole remote its configuration
        // gives where it gives exactly one, a git before that rule (2.30 among them) origin - each weighed.
        void Defaulted(string goes)
        {
            if (settings.Names is [var sole] && sole != ConventionalRemote)
            {
                Remote($"it names no repository, and git {goes} '{sole}', its one remote", sole, given: false);
            }

            Remote($"it names no repository, and git {goes} '{ConventionalRemote}'", ConventionalRemote, given: false);
        }

        void Word(string lead, string word, GitWordLookup lookup)
        {
            switch (lookup)
            {
                case GitWordLookup.Address:
                    Add(lead, word, remote: false);
                    break;
                case GitWordLookup.Remote:
                    Remote(lead, word, given: true);
                    break;
                case GitWordLookup.RemoteOrGroup:
                    Group(lead, word);
                    Remote(lead, word, given: true);
                    break;
                case GitWordLookup.Configured:
                    if (!Group(lead, word) && (settings.Configures(word) || (GitRemotes.IsNick(word) && Kept(word) is { Kept: true })))
                    {
                        Remote(lead, word, given: true);
                    }

                    break;
            }
        }

        // A group's remotes, each looked up as a fetch of one word looks it up - every group once.
        bool Group(string lead, string word)
        {
            var members = settings.Group(word);

            if (members.Count == 0)
            {
                return false;
            }

            if (grouped.Add(word))
            {
                foreach (var member in members)
                {
                    Word($"{lead}, a group that holds '{member}'", member, GitWordLookup.RemoteOrGroup);
                }
            }

            return true;
        }

        void Remote(string lead, string name, bool given)
        {
            foreach (var url in settings.Fetches(name))
            {
                Add(lead, url, remote: true);
            }

            foreach (var url in asked.Push ? settings.Pushes(name) : [])
            {
                Add(lead, url, remote: true);
            }

            if (settings.FetchesLeft(name))
            {
                return;
            }

            if (GitRemotes.IsNick(name) && Kept(name) is { Addresses.Count: > 0 } file)
            {
                foreach (var address in file.Addresses)
                {
                    Add(lead, address, remote: true);
                }

                return;
            }

            if (given)
            {
                Add(lead, name, remote: false);
            }
        }

        void All(string lead)
        {
            foreach (var name in settings.Names.Where(name => !settings.Skipped(name)))
            {
                Word($"{lead} '{name}'", name, GitWordLookup.RemoteOrGroup);
            }
        }

        GitLegacyRemote? Kept(string name)
        {
            if (!kept.TryGetValue(name, out var file))
            {
                file = legacy(name);
                kept[name] = file;
                unknown ??= file is null ? $"a legacy file git keeps the remote '{name}' in could not be read" : null;
            }

            return file;
        }

        void Add(string lead, string raw, bool remote)
        {
            if (!placed.ContainsKey(raw))
            {
                placed[raw] = raws.Count;
                raws.Add(raw);
            }

            sources.Add(new GitRemoteSource(lead, raw, remote, asked.Push));
        }
    }

    /// <summary>
    /// What git reaches by <paramref name="choice"/>, read from git's own list of its remotes (<see cref="AddressesAsked"/>)
    /// given the addresses chosen as remotes of the tool's own (<see cref="GitRemoteChoice.Settings"/>): each address as git
    /// reaches it - the one it fetches from, and for a push those it pushes to too - with what leads there; not known where
    /// the choice is not (<see cref="GitRemoteChoice.Unknown"/>), or git's list says one of the tool's own otherwise than
    /// once, with an address it fetches from; nothing where none is chosen, which git is not asked.
    /// </summary>
    /// <param name="choice">The addresses chosen.</param>
    /// <param name="answered">What git answered; unread where the choice is not known or chooses none.</param>
    internal static GitRemoteReach Reached(GitRemoteChoice choice, string answered)
    {
        ArgumentNullException.ThrowIfNull(choice);
        ArgumentNullException.ThrowIfNull(answered);

        if (choice.Unknown is { } unknown)
        {
            return GitRemoteReach.NotKnown(unknown);
        }

        if (choice.Raws.Count == 0)
        {
            return new GitRemoteReach([], null);
        }

        const string Fetched = " (fetch)";
        const string Pushed = " (push)";
        var fetches = new string?[choice.Raws.Count];
        var pushes = choice.Raws.Select(_ => new List<string>()).ToArray();

        foreach (var text in GitLines.Of(answered))
        {

            if (!text.StartsWith(choice.Prefix, StringComparison.Ordinal))
            {
                continue;
            }

            var tab = text.IndexOf('\t', StringComparison.Ordinal);

            if (tab < 0
                || !int.TryParse(text.AsSpan(choice.Prefix.Length, tab - choice.Prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out var at)
                || at >= fetches.Length)
            {
                return GitRemoteReach.NotKnown($"git's list of its remotes says '{text}', which is none it was given");
            }

            var rest = text[(tab + 1)..];

            if (rest.EndsWith(Fetched, StringComparison.Ordinal) && fetches[at] is null)
            {
                fetches[at] = rest[..^Fetched.Length];
            }
            else if (rest.EndsWith(Pushed, StringComparison.Ordinal))
            {
                pushes[at].Add(rest[..^Pushed.Length]);
            }
            else
            {
                return GitRemoteReach.NotKnown($"git's list of its remotes says '{text}', which is none it was given");
            }
        }

        if (Array.IndexOf(fetches, null) is var missing and >= 0)
        {
            return GitRemoteReach.NotKnown($"git's list of its remotes says no address it reaches for '{choice.Raws[missing]}'");
        }

        var places = choice.Raws.Select((raw, at) => (raw, at)).ToDictionary(one => one.raw, one => one.at, StringComparer.Ordinal);

        return new GitRemoteReach(
            [.. choice.Sources.SelectMany(source =>
            {
                var at = places[source.Raw];
                string[] addresses = source.Pushed ? [fetches[at]!, .. pushes[at]] : [fetches[at]!];

                return addresses.Distinct(StringComparer.Ordinal).Select(address => (address, Said(source, address)));
            })],
            null);

        static string Said(GitRemoteSource source, string address)
            => source.Remote ? $"{source.Lead}, a remote whose address is '{address}'"
                : string.Equals(address, source.Raw, StringComparison.Ordinal) ? source.Lead
                : $"{source.Lead}, which git reaches at '{address}'";
    }
}
