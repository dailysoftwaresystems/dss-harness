namespace DssHarness.Core.Testing.Shards;

/// <summary>
/// What a word names to npm as its command, as each version of npm whose list of commands is read here resolves it: the
/// one owner of npm's commands by their names and of npm's abbreviations of a name (<see cref="Of"/>,
/// <see cref="Abbreviated"/>), which the start of a runner (<see cref="RunnerStart"/>) and the scripts npm runs
/// (<see cref="RunnerStart.ScriptsRun"/>) read npm's words by.
/// </summary>
internal static class NpmCommandNames
{
    /// <summary>npm's commands, by their own names, as npm 10.9's list of them holds them (lib/utils/cmd-list.js).</summary>
    private static readonly string[] Commands =
    [
        "access", "adduser", "audit", "bugs", "cache", "ci", "completion", "config", "dedupe", "deprecate", "diff", "dist-tag", "docs",
        "doctor", "edit", "exec", "explain", "explore", "find-dupes", "fund", "get", "help", "help-search", "hook", "init", "install",
        "install-ci-test", "install-test", "link", "ll", "login", "logout", "ls", "org", "outdated", "owner", "pack", "ping", "pkg", "prefix",
        "profile", "prune", "publish", "query", "rebuild", "repo", "restart", "root", "run-script", "sbom", "search", "set", "shrinkwrap",
        "star", "stars", "start", "stop", "team", "test", "token", "uninstall", "unpublish", "unstar", "update", "version", "view", "whoami",
    ];

    /// <summary>npm's other names for its commands, each with the command it names, as npm 10.9's list of them holds them.</summary>
    private static readonly Dictionary<string, string> Aliases = new(StringComparer.Ordinal)
    {
        ["author"] = "owner", ["home"] = "docs", ["issues"] = "bugs", ["info"] = "view", ["show"] = "view", ["find"] = "search",
        ["add"] = "install", ["unlink"] = "uninstall", ["remove"] = "uninstall", ["rm"] = "uninstall", ["r"] = "uninstall",
        ["un"] = "uninstall", ["rb"] = "rebuild", ["list"] = "ls", ["ln"] = "link", ["create"] = "init", ["i"] = "install",
        ["it"] = "install-test", ["cit"] = "install-ci-test", ["up"] = "update", ["c"] = "config", ["s"] = "search", ["se"] = "search",
        ["tst"] = "test", ["t"] = "test", ["ddp"] = "dedupe", ["v"] = "view", ["run"] = "run-script", ["clean-install"] = "ci",
        ["clean-install-test"] = "install-ci-test", ["x"] = "exec", ["why"] = "explain", ["la"] = "ll", ["verison"] = "version",
        ["ic"] = "ci", ["innit"] = "init", ["in"] = "install", ["ins"] = "install", ["inst"] = "install", ["insta"] = "install",
        ["instal"] = "install", ["isnt"] = "install", ["isnta"] = "install", ["isntal"] = "install", ["isntall"] = "install",
        ["install-clean"] = "ci", ["isntall-clean"] = "ci", ["hlep"] = "help", ["dist-tags"] = "dist-tag", ["upgrade"] = "update",
        ["udpate"] = "update", ["rum"] = "run-script", ["sit"] = "install-ci-test", ["urn"] = "run-script", ["ogr"] = "org",
        ["add-user"] = "adduser",
    };

    /// <summary>
    /// The lists of npm's commands, one for each version whose list is read here, each read as that version resolves a word
    /// (<see cref="NpmCommands.Resolve"/>): npm 9.2 - 10.9's commands but <c>help-search</c>, a command it resolves only
    /// spelled whole, and <c>sbom</c>; its <c>clean-install-test</c> and <c>sit</c> naming <c>cit</c>, which names
    /// <c>install-ci-test</c> - npm 10.9, and npm 11.0, 10.9's but <c>hook</c> (lib/utils/cmd-list.js of each, and npm 9.2's
    /// lib/npm.js).
    /// </summary>
    private static readonly NpmCommands[] Lists =
    [
        new(
            [.. Commands.Where(command => command is not ("help-search" or "sbom"))],
            new Dictionary<string, string>(Aliases, StringComparer.Ordinal) { ["clean-install-test"] = "cit", ["sit"] = "cit" },
            ["help-search"]),
        new(Commands, Aliases, []),
        new([.. Commands.Where(command => command != "hook")], Aliases, []),
    ];

    /// <summary>
    /// The command <paramref name="word"/> names to npm, as each version of npm whose list of commands is read here resolves
    /// it (<see cref="Lists"/>): its capitals as a dash and the letter, then a command of that name, the command an alias
    /// names, or the one a start of a command's or an alias's name alone names - the command any of them reads it as, never
    /// one version's list alone, so a start of a name one version reads alone and another does not is read as the command
    /// it names; null where none reads it as one, or two read it as different commands, so which runs cannot be told.
    /// </summary>
    /// <param name="word">The word npm is given as its command.</param>
    internal static string? Of(string word)
    {
        ArgumentNullException.ThrowIfNull(word);

        var command = string.Concat(word.Select(letter => char.IsAsciiLetterUpper(letter) ? $"-{char.ToLowerInvariant(letter)}" : letter.ToString()));
        string? found = null;

        foreach (var list in Lists)
        {
            if (list.Resolve(command) is not { } resolved)
            {
                continue;
            }

            if (found is not null && found != resolved)
            {
                return null;
            }

            found = resolved;
        }

        return found;
    }

    /// <summary>
    /// The name among <paramref name="names"/> <paramref name="word"/> names, as npm's abbreviations do: the one it spells, or
    /// the one it is the start of alone; null where none is.
    /// </summary>
    /// <param name="word">The word.</param>
    /// <param name="names">The names it may name.</param>
    internal static string? Abbreviated(string word, IEnumerable<string> names)
    {
        ArgumentNullException.ThrowIfNull(word);
        ArgumentNullException.ThrowIfNull(names);

        if (word.Length == 0)
        {
            return null;
        }

        string? only = null;
        var count = 0;

        foreach (var name in names)
        {
            if (name == word)
            {
                return name;
            }

            if (name.StartsWith(word, StringComparison.Ordinal))
            {
                only = name;
                count++;
            }
        }

        return count == 1 ? only : null;
    }

    /// <summary>One version's list of npm's commands (<see cref="Lists"/>).</summary>
    /// <param name="Names">Its commands, by their own names.</param>
    /// <param name="Others">Its other names for them, each with the name it stands for.</param>
    /// <param name="Plumbing">Its commands that resolve only spelled whole, no start of their names, nor an alias.</param>
    private sealed record NpmCommands(string[] Names, IReadOnlyDictionary<string, string> Others, string[] Plumbing)
    {
        /// <summary>
        /// The command <paramref name="command"/> - its capitals already a dash and the letter - names to this version, as it
        /// resolves it: a command or a plumbing one it spells whole; else an alias it spells whole, or the one command or
        /// alias it is the start of alone; each alias then followed to the command it names; null where none is.
        /// </summary>
        public string? Resolve(string command)
        {
            if (Names.Contains(command, StringComparer.Ordinal) || Plumbing.Contains(command, StringComparer.Ordinal))
            {
                return command;
            }

            var found = Others.ContainsKey(command) ? command : Abbreviated(command, Names.Concat(Others.Keys));

            while (found is not null && Others.TryGetValue(found, out var target))
            {
                found = target;
            }

            return found;
        }
    }
}
