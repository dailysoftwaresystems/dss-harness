using DssHarness.Core.FileSystem;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;

namespace DssHarness.Core.Git;

/// <summary>
/// The programs a commit or a push of git's own starts, its hooks and its filters off - what signs, what reaches the remote,
/// what hands it a credential - weighed for one thing: whether each is told to stand outside what agents write. The settings
/// are the person's, but one may be read from a file of the work tree by an include and may name a program there, and a fold
/// puts agents' work in the work tree. git that works outside the isolation may start none of that, so whatever is not told
/// to be outside is refused: what is let through is listed here, never what is not.
/// </summary>
/// <param name="top">The top of the work tree git works in, where it starts what it starts.</param>
/// <param name="variable">Reads a variable of the environment git inherits.</param>
/// <param name="home">The user's home.</param>
/// <param name="written">The directories agents' work reaches: the main checkout, the tree, where worktrees are kept.</param>
/// <param name="placeOf">Where a path really leads, told each link followed on the way and where it leads (<see cref="IFileSystem.ResolveLinks(string, Action{string, string})"/>); raises where that cannot be told.</param>
/// <param name="opens">Whether the system opens a file or a directory for this user at a path, whose git opens no more there.</param>
/// <param name="opened">Where git opens a repository it reaches as a path (<see cref="GitLocalPlace.Of"/>).</param>
/// <param name="windows">Whether git runs on Windows.</param>
internal sealed class GitStartedPrograms(string top, Func<string, string?> variable, string home, IReadOnlyList<string> written, Func<string, Action<string, string>, string> placeOf, Func<string, bool> opens, Func<string, GitPlaced> opened, bool windows)
{
    private const string OfTheTree = "names a place in the work tree, or in a tree of the agents', or one told only from there";
    private const string OfAnUntoldPlace = "names a place of which it cannot be told where it leads";
    private const string OfAShell = "names a command only a shell completes, so what it starts cannot be told";
    private const string OfWords = "hands its program words that may lead it to what agents wrote";

    /// <summary>The options of ssh's that take no word and name nothing.</summary>
    private static readonly HashSet<string> SshFlags = new(StringComparer.Ordinal) { "-4", "-6", "-a", "-C", "-q", "-T", "-v", "-x" };

    /// <summary>The settings of ssh's that name no command.</summary>
    private static readonly HashSet<string> SshSettings = new(StringComparer.OrdinalIgnoreCase)
    {
        "AddKeysToAgent", "BatchMode", "ConnectTimeout", "IdentitiesOnly", "IdentityAgent", "IdentityFile", "LogLevel", "Port",
        "PreferredAuthentications", "ServerAliveCountMax", "ServerAliveInterval", "StrictHostKeyChecking", "User", "UserKnownHostsFile",
    };

    private readonly IReadOnlyList<string> _places = [.. written.SelectMany(place => new[] { place, placeOf(place, (_, _) => { }) }).Distinct(PathCase.Comparer)];

    /// <summary>The first hook the configuration <paramref name="answered"/> names (<c>hook.&lt;name&gt;.command</c>), by its setting; null where none.</summary>
    /// <param name="answered">What <c>git config --list --show-origin --includes -z</c> answered.</param>
    public static string? ConfiguredHook(string answered)
        => Settings(answered).Select(setting => setting.Key)
            .FirstOrDefault(key => key.StartsWith("hook.", StringComparison.Ordinal) && key.EndsWith(".command", StringComparison.Ordinal));

    /// <summary>
    /// Why git may not make the commit, or the push to <paramref name="addresses"/>, by itself, as a clause; null where all it
    /// starts is told to be outside. A setting is named and never its value, which may hold a secret.
    /// </summary>
    /// <param name="answered">What <c>git config --list --show-origin --includes -z</c> answered.</param>
    /// <param name="includes">Every file the configuration names to include, whether its condition holds now or not.</param>
    /// <param name="addresses">Where a push goes, as git reaches it; null for a commit.</param>
    public string? NotTold(string answered, IReadOnlyList<string> includes, IReadOnlyList<string>? addresses)
    {
        ArgumentNullException.ThrowIfNull(answered);
        ArgumentNullException.ThrowIfNull(includes);

        var settings = Settings(answered).ToList();

        // The commit's own step may put HEAD on another branch after this is asked.
        if (settings.Find(setting => setting.Key.StartsWith("includeif.onbranch:", StringComparison.OrdinalIgnoreCase)).Key is { } byBranch)
        {
            return $"the configuration's {byBranch} has it read other settings on another branch";
        }

        if (settings.Where(setting => setting.File is not null).Select(setting => Whole(setting.File!)).Concat(includes)
            .FirstOrDefault(file => Within(file) && !Path.GetFullPath(file).Split(Path.DirectorySeparatorChar).Contains(".git", PathCase.Comparer)) is { } read)
        {
            return $"git reads its configuration, or may, from '{read}', {(IsUntold(read) ? "and where that leads cannot be told" : "which agents write")}";
        }

        // What is found by its name on the PATH: git itself and the shell, which most helpers start, and what is met below.
        var bare = false;
        var names = new HashSet<string>(["git", "sh", "ssh", "ssh-keygen", "gpg", "gpgsm"], StringComparer.OrdinalIgnoreCase);
        var signs = On(addresses is null ? "commit.gpgsign" : "push.gpgsign");
        var transports = (addresses ?? []).Select(address => (Address: address, By: GitTransport.Of(address, windows))).ToList();

        if (addresses is { Count: 0 })
        {
            return "git names no address the push goes to";
        }

        if (addresses is not null
            && settings.Find(setting => setting.Key is "push.recursesubmodules" or "submodule.recurse" && setting.Value is not ("no" or "false" or "check" or "off" or "0" or "")).Key is { } recurses)
        {
            return $"the configuration's {recurses} has it push submodules too, each by its own settings";
        }

        foreach (var (address, by) in transports)
        {
            if (by == "file" ? !IsOutside(address) : by is not ("http" or "https" or "ssh"))
            {
                return $"it pushes to {(by == "file" ? "a repository that is, or may be, in the work tree or in a tree of the agents', whose hooks agents may have written" : $"an address git reaches by '{by}'")}";
            }
        }

        var http = transports.Exists(one => one.By is "http" or "https");
        var ssh = transports.Exists(one => one.By == "ssh");

        foreach (var (key, value, _) in settings)
        {
            var last = key[(key.LastIndexOf('.') + 1)..];
            var why = key switch
            {
                "gc.recentobjectshook" or "core.alternaterefscommand" => Command(value),
                "core.sshcommand" when ssh => Command(value),
                "core.askpass" when http || ssh => Program(value),
                "gpg.ssh.defaultkeycommand" when signs => Command(value),
                _ when signs && last == "program" && key.StartsWith("gpg.", StringComparison.Ordinal) => Program(value),
                _ when http && last == "helper" && key.StartsWith("credential.", StringComparison.Ordinal) => Helper(value, settings),
                _ when addresses is not null && last == "receivepack" && key.StartsWith("remote.", StringComparison.Ordinal) => Command(value),
                _ when addresses is not null && last == "vcs" && key.StartsWith("remote.", StringComparison.Ordinal) => OfWords,
                _ => null,
            };

            if (why is not null)
            {
                return $"the configuration's {key} {why}";
            }
        }

        foreach (var (name, asked, command) in new[]
        {
            ("GIT_EXEC_PATH", true, false), ("GIT_SSH_COMMAND", ssh, true), ("GIT_SSH", ssh, false),
            ("GIT_ASKPASS", http || ssh, false), ("SSH_ASKPASS", http || ssh, false),
        })
        {
            if (asked && variable(name) is { Length: > 0 } value && (command ? Command(value) : Program(value)) is { } why)
            {
                return $"the variable {name} {why}";
            }
        }

        // What signs, ssh and a helper are found by their names where nothing says another.
        return bare || signs || http || ssh ? OnThePath(names) : null;

        bool On(string key) => settings.FindLast(setting => setting.Key == key) is { Key: not null } said && said.Value?.ToLowerInvariant() is not ("false" or "no" or "off" or "0" or "");

        string? Program(string? word)
        {
            if (string.IsNullOrEmpty(word))
            {
                return null;
            }

            if (word.AsSpan().IndexOfAny('/', '\\', ':') < 0)
            {
                bare = true;
                names.Add(word);
                return word[0] == '~' ? OfTheTree : null;
            }

            return IsWhole(word) ? OfAPlace(Whole(word)) : OfTheTree;
        }

        string? Command(string? text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return null;
            }

            return Words(text) is not { Count: > 0 } words ? OfAShell
                : Program(words[0]) ?? (words.Count == 1 || Known(words) ? null : OfWords);
        }

        string? Helper(string? text, List<(string Key, string? Value, string? File)> all)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return null;
            }

            if (text[0] == '!')
            {
                return Command(text[1..]);
            }

            if (Words(text) is not { Count: > 0 } words)
            {
                return OfAShell;
            }

            if (IsWhole(words[0]))
            {
                return Command(text);
            }

            // git credential-<name>: a program made for this, whose words name what it keeps.
            bare = true;
            names.Add($"git-credential-{words[0]}");

            return words[0].AsSpan().IndexOfAny('/', '\\', ':') >= 0 || words.Skip(1).Any(word => Within(Whole(word)) && word.AsSpan().IndexOfAny('/', '\\') >= 0) ? OfTheTree
                : all.Exists(setting => setting.Key == $"alias.credential-{words[0].ToLowerInvariant()}") ? OfWords
                : null;
        }
    }

    /// <summary>Whether <paramref name="words"/> are of a program this reads, none of them a command or a place agents write.</summary>
    private bool Known(IReadOnlyList<string> words)
    {
        var name = ProgramTable.LastSegment(words[0]);

        if (ProgramTable.IsNamed(name, "gh") || ProgramTable.IsNamed(name, "glab"))
        {
            return words.Skip(1).SequenceEqual(["auth", "git-credential"], StringComparer.Ordinal);
        }

        if (ProgramTable.IsNamed(name, "ssh-add"))
        {
            return words.Skip(1).SequenceEqual(["-L"], StringComparer.Ordinal);
        }

        if (!ProgramTable.IsNamed(name, "ssh"))
        {
            return false;
        }

        for (var at = 1; at < words.Count; at++)
        {
            if (SshFlags.Contains(words[at]))
            {
                continue;
            }

            var told = at + 1 < words.Count && words[at] switch
            {
                "-p" or "-l" => true,
                "-i" or "-F" => Outside(words[at + 1]),
                "-o" => words[at + 1].Split('=', 2) is [var setting, var value]
                    && SshSettings.Contains(setting)
                    && (value.AsSpan().IndexOfAny('/', '\\') < 0 || Outside(value)),
                _ => false,
            };

            if (!told)
            {
                return false;
            }

            at++;
        }

        return true;

        bool Outside(string place) => IsWhole(place) && !Within(Whole(place));
    }

    /// <summary>
    /// The words a shell reads <paramref name="text"/> as, where it is words and quotes alone; null where the shell would do
    /// anything more to it than part it.
    /// </summary>
    internal static List<string>? Words(string text)
    {
        var words = new List<string>();
        var word = new System.Text.StringBuilder();
        var (quote, begun) = ('\0', false);

        foreach (var letter in text)
        {
            if (quote != '\0')
            {
                if (letter == quote)
                {
                    quote = '\0';
                }
                else if (quote == '"' && letter is '$' or '`')
                {
                    return null;
                }
                else
                {
                    word.Append(letter);
                }
            }
            else if (letter is '"' or '\'')
            {
                (quote, begun) = (letter, true);
            }
            else if (letter is ' ' or '\t')
            {
                if (begun)
                {
                    words.Add(word.ToString());
                    word.Clear();
                    begun = false;
                }
            }
            else if (char.IsAsciiLetterOrDigit(letter) || letter is '/' or '.' or '-' or '_' or ':' or ',' or '+' or '@' or '%' or '=' or '~')
            {
                word.Append(letter);
                begun = true;
            }
            else
            {
                return null;
            }
        }

        if (quote != '\0')
        {
            return null;
        }

        if (begun)
        {
            words.Add(word.ToString());
        }

        // A shell reads a first word with '=' as a variable for the command after it.
        return words.Count > 0 && words[0].Contains('=', StringComparison.Ordinal) ? null : words;
    }

    /// <summary>Each setting <c>git config --list --show-origin -z</c> answered, its value null where it is named alone, with the file it was read from.</summary>
    private static IEnumerable<(string Key, string? Value, string? File)> Settings(string answered)
    {
        var fields = answered.Split('\0');

        for (var at = 0; at + 1 < fields.Length; at += 2)
        {
            var (origin, entry) = (fields[at], fields[at + 1]);
            var split = entry.IndexOf('\n', StringComparison.Ordinal);

            yield return (split < 0 ? entry : entry[..split], split < 0 ? null : entry[(split + 1)..], origin.StartsWith("file:", StringComparison.Ordinal) ? origin["file:".Length..] : null);
        }
    }

    /// <summary>
    /// Why a program found by one of <paramref name="names"/> may be the agents': a directory of the PATH is theirs, or is one
    /// told only from the work tree, which git looks in from where it stands; or one of which it cannot be told where it leads
    /// holds a program of such a name, looked for by its whole path, as a directory this user may not open may still hold one
    /// they may start. One that holds none gives git no program and is passed over.
    /// </summary>
    private string? OnThePath(IReadOnlyCollection<string> names)
    {
        foreach (var entry in (variable("PATH") ?? string.Empty).Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries).Select(entry => entry.Trim().Trim('"')).Where(entry => entry.Length > 0))
        {
            var place = Whole(entry);

            switch (OfAPlace(place))
            {
                case OfTheTree when Path.IsPathFullyQualified(entry) || opens(place):
                    return $"the PATH names '{entry}', which agents write, so a program found by its name may be theirs";

                case not OfTheTree when LeadsTo(place).Real is null && names.SelectMany(name => Extensions.Select(extension => name + extension)).FirstOrDefault(name => opens(Path.Combine(place, name))) is { } found:
                    return $"the PATH names '{entry}', of which it cannot be told where it leads, and '{found}' there may be the agents'";
            }
        }

        return null;
    }

    /// <summary>What a program's file may end in, found by its name.</summary>
    private static readonly string[] Extensions = ["", ".exe", ".com", ".bat", ".cmd"];

    /// <summary>Whether <paramref name="word"/> names a place by itself, whatever directory it is read in.</summary>
    private bool IsWhole(string word) => word.StartsWith("~/", StringComparison.Ordinal) || word.StartsWith('/') || (Path.IsPathFullyQualified(word) && word.IndexOf('\0', StringComparison.Ordinal) < 0);

    /// <summary>
    /// Whether every place git may open for <paramref name="address"/>, a path or a <c>file://</c> address, and every directory
    /// on the way to one, is outside what agents write; not where any cannot be worked out.
    /// </summary>
    private bool IsOutside(string address)
    {
        try
        {
            var placed = opened(address);

            return placed.Unplaced is null && placed.Places.Count > 0
                && !placed.Places.Concat(placed.Ways.Select(way => way.ToString())).Any(place => Within(Path.GetFullPath(place)));
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return false;
        }
    }

    private string Whole(string word)
    {
        var named = word == "~" || word.StartsWith("~/", StringComparison.Ordinal) ? home + word[1..] : word;

        // Git for Windows' own spelling of a drive, /d/tree.
        if (windows && named is ['/', var drive, '/', ..] && char.IsAsciiLetter(drive))
        {
            named = $"{drive}:{named[2..]}";
        }

        return Path.GetFullPath(named, top);
    }

    /// <summary>Whether agents write <paramref name="place"/>, by its text or where it leads, or may for all that can be told.</summary>
    private bool Within(string place) => OfAPlace(place) is not null;

    /// <summary>
    /// Why a program, or a file, at <paramref name="place"/> may be the agents': it is below a tree of theirs, by its text or
    /// where it leads, or a link on the way stands below one, or the way ends there, where agents' work may lead it elsewhere, or hold it shut and open it again;
    /// or where it leads cannot be told.
    /// One at which nothing opens for this user, whose git opens nothing there either, is nobody's: a directory of another
    /// account's, a drive or a share that is not there.
    /// </summary>
    private string? OfAPlace(string place)
    {
        if (OfTheirs(place))
        {
            return OfTheTree;
        }

        var (real, ways) = LeadsTo(place);

        return ways.Any(OfTheirs) ? OfTheTree : real is null && opens(place) ? OfAnUntoldPlace : null;
    }

    /// <summary>Whether <paramref name="place"/> is a tree of the agents', or below one, by its text.</summary>
    private bool OfTheirs(string place) => _places.Any(tree => Below(tree, place));

    /// <summary>Whether something is at <paramref name="place"/>, outside every tree of the agents' by its text, of which it cannot be told where it leads.</summary>
    private bool IsUntold(string place) => OfAPlace(place) == OfAnUntoldPlace;

    /// <summary>
    /// Where <paramref name="place"/> really leads - null where that cannot be told, or it leads nowhere - and what says so: that
    /// place, or the one the walk ended at, and every link followed on the way, for whoever writes one leads it elsewhere.
    /// </summary>
    private (string? Real, IReadOnlyList<string> Ways) LeadsTo(string place)
    {
        var ways = new List<string>();

        try
        {
            var real = placeOf(place, (link, _) => ways.Add(link));
            return (real, [real, .. ways]);
        }
        catch (Exception ex) when (KnownCauses.FileFailureOrUntoldPlace(ex))
        {
            return (null, [.. ways, .. EndedAt(ex)]);
        }
    }

    /// <summary>Where the walk that raised <paramref name="ended"/> ended, and each link it was following; none where it names no place.</summary>
    private static IEnumerable<string> EndedAt(Exception ended) => ended switch
    {
        UntoldPathException untold => [untold.Place, .. untold.Following],
        LinkCycleException round => [round.Step, .. round.Following],
        _ => [],
    };

    private static bool Below(string tree, string place)
    {
        var root = Path.TrimEndingDirectorySeparator(tree);
        var start = Path.EndsInDirectorySeparator(root) ? root : root + Path.DirectorySeparatorChar;

        return PathCase.Comparer.Equals(root, Path.TrimEndingDirectorySeparator(place))
            || (place.Length > start.Length && PathCase.Comparer.Equals(place[..start.Length], start));
    }
}
