using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Json;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;

namespace DssHarness.Core.Testing.Shards;

/// <summary>
/// What the settings files a package manager reads of its project say of where it runs its command, beside its words and the
/// variables of its environment (<see cref="DirectoryMoves.Settings"/>): the one reading of them, for the heavy reading of a
/// command and a set-up's confinement alike (<see cref="Execution.CommandPlace.Configured"/>). The account's own and the
/// machine's - npm's user and global file, yarn's in the home but where the command starts below it and what its
/// YARN_CONFIG names, pnpm's global <c>config.yaml</c> - are not read: what they set holds for every project of the machine, and no project says it.
/// </summary>
internal static class ManagerSettings
{
    /// <summary>The file npm reads its project's settings from.</summary>
    private const string Npmrc = ".npmrc";

    /// <summary>The file yarn 1 reads settings from in each directory from where it starts up.</summary>
    private const string Yarnrc = ".yarnrc";

    /// <summary>The option by which yarn 1 runs its command in another directory.</summary>
    private const string YarnsMove = "--cwd";

    /// <summary>What npm and pnpm fill from a variable, where a key or a value holds it (npm's <c>env-replace.js</c>).</summary>
    private const string Filled = "${";

    /// <summary>
    /// The settings of those files that run the command of <paramref name="row"/>'s program elsewhere, or may, in the order the
    /// manager takes them: the first of each option alone, for what stands over one stands over every later one of it, and
    /// none past one that names no option, which nothing stands over (<see cref="Firsts"/>) - so a fixed count, which
    /// <see cref="Execution.CommandPlace.Configured"/> asks a fixed number of things of; none where none does. Read once for a
    /// line, each file once by its path however many directories its manager starts in below it
    /// (<see cref="ProjectScripts.Says"/>), npm's root found once for a command (<see cref="NpmWorkspaces.RootOf"/>), yarn's
    /// once from each directory it reads its words in (<see cref="ProjectScripts.Moves"/>), and its way up from
    /// each directory once, kept by that directory (<see cref="ProjectScripts.WayUp"/>) - but which workspace pnpm finds,
    /// which a variable its words change may name, asked at each command, its file read once
    /// (<see cref="ProjectScripts.Settled"/>).
    /// </summary>
    /// <param name="row">The manager's row.</param>
    /// <param name="tree">Where it reads its words, and its files.</param>
    /// <exception cref="UntoldPathException">
    /// Where the way to the project, or to the workspace, cannot be told past a place, as <see cref="RunnerTree.Project"/> and
    /// <see cref="RunnerTree.Workspace"/> raise it.
    /// </exception>
    internal static IReadOnlyList<MovingSetting> Moving(ProgramRow row, RunnerTree tree)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(tree);

        return row.Moves?.Settings switch
        {
            SettingsFiles.Npm => OfNpm(row, tree),
            SettingsFiles.Yarn => tree.Scripts is { } scripts ? scripts.Moves(SettingsFiles.Yarn, tree.Start, () => OfYarn(tree)) : OfYarn(tree),
            SettingsFiles.Pnpm => OfPnpm(row, tree),
            _ => [],
        };
    }

    /// <summary>
    /// npm's: the <c>.npmrc</c> of the project it runs in (npm 11.6.2's workspaces/config/lib/index.js, loadProjectConfig:
    /// <c>resolve(this.localPrefix, '.npmrc')</c>) - the root npm takes, by the one reading of it
    /// (<see cref="NpmWorkspaces.RootOf"/>: the directory its <c>--prefix</c> names; else the first project above the
    /// nearest whose <c>workspaces</c> hold that one, whose file npm reads in the place of that one's, or that one itself).
    /// Where projects above may be the root - each whose packages cannot be told, up to the first told to name the project -
    /// the file of each is read after the project's, from the nearest out, the cautious side (<see cref="NpmRoot.Unsure"/>,
    /// <see cref="NpmRoot.Namer"/>), their way out kept as yarn's way up is (<see cref="WayUp"/>). None where the way to the project cannot be read, which leaves the manager's scripts unread
    /// (<see cref="ProjectFile.Unread"/>).
    /// </summary>
    private static IReadOnlyList<MovingSetting> OfNpm(ProgramRow row, RunnerTree tree)
    {
        var root = NpmWorkspaces.RootOf(tree);

        if (root.Untold is not null)
        {
            return [];
        }

        if (root.Unsure is not { } nearest)
        {
            return OwnFile(root.Root);
        }

        var untold = WayUp(tree, SettingsFiles.Npm, nearest, root.Namer, OwnFile, at => NpmWorkspaces.UntoldAbove(tree, at, root.Namer));

        return Firsts(OwnFile(root.Root), root.Namer is { } namer ? Firsts(untold, OwnFile(namer)) : untold);

        // What the .npmrc of a directory says, read once by its path.
        IReadOnlyList<MovingSetting> OwnFile(string directory)
        {
            var path = Path.Combine(directory, Npmrc);

            return Says(tree, path, () => OfNpmrc(row, tree.Files, path));
        }
    }

    /// <summary>
    /// What the way up from <paramref name="from"/>, each directory on it told by the one before (<paramref name="next"/>),
    /// gives of <paramref name="files"/>' settings (<see cref="Firsts"/>): each directory's own (<paramref name="own"/>)
    /// before those above it, none at <paramref name="end"/> or past it. Kept by each directory it went through for the
    /// check, with the last it went to (<see cref="ProjectScripts.WayUp"/>), so a way that meets one walked before takes what
    /// that one found and goes on from where it ended, shared and never copied where a directory gives none of its own; and
    /// ended before its end only at a directory whose own give a setting that names no option, which nothing stands over, so
    /// nothing above is taken - never at one whose own give every option, each of which a word or a variable may stand over,
    /// so a setting above may still be the one taken. Each directory looked at once for a check, however many ways start
    /// below it, and however many ends they have.
    /// </summary>
    /// <param name="tree">Where the manager reads its words, its files and what the check keeps.</param>
    /// <param name="files">The manager's settings files.</param>
    /// <param name="from">The directory the way starts at; none where there is none.</param>
    /// <param name="end">The directory above that ends it, itself not read; none where it goes as far as <paramref name="next"/> tells.</param>
    /// <param name="own">What a directory's own file gives.</param>
    /// <param name="next">The directory on the way after one, above it; none where it ends there.</param>
    private static IReadOnlyList<MovingSetting> WayUp(
        RunnerTree tree,
        SettingsFiles files,
        string? from,
        string? end,
        Func<string, IReadOnlyList<MovingSetting>> own,
        Func<string, string?> next)
    {
        var walked = new List<(string Directory, SettingsFound Held)>();

        for (var at = from; at is not null;)
        {
            Work.Step();

            var held = tree.Scripts?.WayUp(files, at) ?? new SettingsFound(own(at), at);

            walked.Add((at, held));

            if (held.Settings.Any(setting => setting.Option is null) || held.Last.Length <= end?.Length)
            {
                break;
            }

            at = next(held.Last);
        }

        IReadOnlyList<MovingSetting> found = [];

        for (var index = walked.Count - 1; index >= 0; index--)
        {
            found = Firsts(walked[index].Held.Settings, found);
            tree.Scripts?.WentUp(files, walked[index].Directory, new SettingsFound(found, walked[^1].Held.Last));
        }

        // What was kept may go farther than the end asked now: each nearer stands before those, so none of it is missed.
        return end is null ? found : [.. found.Where(setting => Path.GetDirectoryName(setting.File)?.Length > end.Length)];
    }

    /// <summary>
    /// The settings a manager takes from <paramref name="near"/> and then <paramref name="above"/>, as
    /// <see cref="Execution.CommandPlace.Configured"/> asks them - the first that nothing stands over moves it, and whether
    /// anything does is asked by its option alone: the first of each option, in their order, up to the first that names no
    /// option, which nothing stands over. So a fixed count, however many files the way up holds. The one of them that gives
    /// some itself, shared, where the other gives none.
    /// </summary>
    /// <param name="near">The settings taken first, the first of each option already.</param>
    /// <param name="above">Those taken after them, the first of each option already.</param>
    private static IReadOnlyList<MovingSetting> Firsts(IReadOnlyList<MovingSetting> near, IReadOnlyList<MovingSetting> above)
    {
        if (near.Count == 0 || above.Count == 0)
        {
            return near.Count == 0 ? above : near;
        }

        var firsts = new List<MovingSetting>();

        foreach (var setting in near.Concat(above))
        {
            Work.Step();

            if (setting.Option is null || !firsts.Exists(first => first.Option == setting.Option))
            {
                firsts.Add(setting);

                if (setting.Option is null)
                {
                    break;
                }
            }
        }

        return firsts;
    }

    /// <summary>
    /// The settings of the <c>.npmrc</c> at <paramref name="path"/> that run npm's command elsewhere: a key at its top that is
    /// the name of an option a variable gives npm too (<see cref="DirectoryMoves.Variables"/>), given what that option would
    /// move it by (<see cref="DirectoryMoves.MovedBy"/>), read as npm reads the file - by its <c>ini</c> (npm's ini 5.0.0,
    /// lib/ini.js decode: a line of <c>;</c> or <c>#</c> passed over, a key after a <c>[section]</c> the section's and no
    /// setting, the last of two of one key standing, each <c>key[]</c> one more of a list, a key alone true, each side quoted
    /// or ended by a <c>;</c> or a <c>#</c> no backslash stands before, <see cref="Decoded"/>), then parse-field.js, by which
    /// a value given none is true for a flag and a list of one empty name for a list - the values of those that choose the
    /// packages of npm's workspace (<c>workspace</c>, each of its list in order, and <c>workspaces</c>) kept as written,
    /// with the file, for the one reading of what chooses them (<see cref="MovingSetting.Values"/>), each added to the list
    /// in place, so a list of any length costs a step a line. A key or a value npm fills from a
    /// variable (env-replace.js) is told by no reading: one that may be such a setting may move it, saying so - never the
    /// key, which may name what a registry is sent. A file that is there and cannot be read is passed over by npm and may hold
    /// anything, so it may too, saying what its read said. Each line looked at once.
    /// </summary>
    private static List<MovingSetting> OfNpmrc(ProgramRow row, IFileSystem files, string path)
    {
        if (Lines(files, path, out var unread) is not { } lines)
        {
            return unread is null ? [] : [unread];
        }

        var moves = row.Moves!;
        var options = moves.Variables.Select(variable => variable.Option[2..]).ToList();
        var given = new Dictionary<string, (MovingSetting? Moving, bool Listed)>(StringComparer.Ordinal);
        var choosing = moves.Selecting is { } selecting ? new[] { selecting.Named, selecting.All } : [];
        MovingSetting? filled = null;
        var top = true;

        foreach (var line in lines)
        {
            Work.Step();

            if (line.AsSpan().TrimStart() is [] or [';' or '#', ..])
            {
                continue;
            }

            if (line[0] == '[' && line.AsSpan().TrimEnd() is [_, .. var section, ']'] && !section.Contains(']'))
            {
                top = false;

                // A section named as an option, or as a part of one, is that option's value, an object, which npm reads as set -
                // and over which a variable that gives the option stands, as over any value of it.
                if (Decoded(section.ToString()) is var named && named.Split('.', 2)[0] is var option && options.Contains(option, StringComparer.Ordinal))
                {
                    given[option] = (new MovingSetting("--" + option, $"{moves.Untold?.Said}, given its section '[{named}]' in '{path}'", path), false);
                }

                continue;
            }

            var equals = line.IndexOf('=', StringComparison.Ordinal);

            if (!top || equals == 0)
            {
                continue;
            }

            var key = Decoded(equals < 0 ? line : line[..equals]);
            var listed = key.Length > 2 && key.EndsWith("[]", StringComparison.Ordinal);
            key = listed ? key[..^2] : key;

            if (key.IndexOf(Filled, StringComparison.Ordinal) is >= 0 and var from)
            {
                var until = key.LastIndexOf('}') + 1;

                if (until > from && options.Any(option => option.StartsWith(key[..from], StringComparison.Ordinal) && option.EndsWith(key[until..], StringComparison.Ordinal)))
                {
                    filled ??= new MovingSetting(null, $"where '{path}' may say, a key of which npm fills from a variable", path);
                }

                continue;
            }

            if (!options.Contains(key, StringComparer.Ordinal))
            {
                continue;
            }

            var value = equals < 0 ? "true" : Decoded(line[(equals + 1)..]);
            var keyed = "--" + key;
            var moving = value.Contains(Filled, StringComparison.Ordinal)
                ? new MovingSetting(keyed, $"where '{path}' may say, whose {key} is '{value}', which npm fills from a variable", path)
                : moves.MovedBy(keyed, value, row.Flags.Contains(keyed, StringComparer.Ordinal))
                    ? new MovingSetting(keyed, $"{moves.Untold?.Said}, given '{key}={value}' in '{path}'", path)
                    {
                        Values = choosing.Contains(keyed, StringComparer.Ordinal) ? new List<string> { value } : null,
                    }
                    : null;

            // One more of a list joins those before it - its value after theirs, the first one's words said, one whose
            // value is untold leaving the list's untold; any other stands in their place.
            given[key] = given.TryGetValue(key, out var before) && (listed || before.Listed)
                ? (Joined(before.Moving, moving), true)
                : (moving, listed);
        }

        return [.. options.Select(option => given.GetValueOrDefault(option).Moving).Append(filled).OfType<MovingSetting>()];

        // A list's settings so far, and one more of it: its value added to the list this file's reading made, in place.
        static MovingSetting? Joined(MovingSetting? before, MovingSetting? more)
        {
            if (before is null || more is null)
            {
                return before ?? more;
            }

            if (before.Values is List<string> values && more.Values is [var added])
            {
                values.Add(added);
                return before;
            }

            return before with { Values = null };
        }
    }

    /// <summary>
    /// A key or a value of npm's <c>.npmrc</c> as its <c>ini</c> takes it (lib/ini.js unsafe): the blanks at its ends cut;
    /// one between quotes the JSON text it is - a single quote's the text inside, read as JSON where it is some - and as it
    /// stands where it is none; else up to the first <c>;</c> or <c>#</c> with no backslash before it, a backslash before one
    /// of these or itself taken off. A JSON value that is no text is its own text: <c>true</c>, a list.
    /// </summary>
    private static string Decoded(string text)
    {
        var value = text.Trim();

        if (value is ['"', .., '"'] or ['\'', .., '\''] or ['"'] or ['\''])
        {
            value = value[0] == '\'' ? value.Length < 2 ? string.Empty : value[1..^1] : value;

            try
            {
                return JsonDepth.ParseNode(value, JsonDepth.LastStands) switch
                {
                    null => "null",
                    JsonValue held when held.TryGetValue<string>(out var said) => said,
                    var node => node.ToText(),
                };
            }
            catch (JsonException)
            {
                return value;
            }
        }

        var read = new StringBuilder(value.Length);
        var escaped = false;

        foreach (var letter in value)
        {
            if (escaped)
            {
                read.Append(letter is '\\' or ';' or '#' ? string.Empty : "\\").Append(letter);
                escaped = false;
            }
            else if (letter is ';' or '#')
            {
                break;
            }
            else if (letter == '\\')
            {
                escaped = true;
            }
            else
            {
                read.Append(letter);
            }
        }

        return (escaped ? read.Append('\\') : read).ToString().Trim();
    }

    /// <summary>
    /// yarn 1's: the options a <c>.yarnrc</c> gives it before its words, in each directory from where it starts up to the root
    /// of the file system, the nearest's standing (yarn 1.22.22's src/rc.js, getRcArgs; util/rc.js, getRcPaths) - its
    /// <c>--cwd</c>, or one command's (<c>--run.cwd</c>), by which it runs its command in the directory that names, read from
    /// the file's, standing before the words' own, so a word's stands over it; whichever command it is for, the cautious side. Its <c>.yarnrc.yml</c> gives it no option but which yarn
    /// runs, and yarn 4, which reads that alone, takes its <c>--cwd</c> from its words. One that cannot be read ends yarn, and
    /// may name one, saying what its read said. Every word of a line is asked, for a file may give several options one value
    /// (src/lockfile/parse.js). Each directory, each file and each line looked at once for a check, however many directories
    /// yarn starts in: what a file says kept by its path (<see cref="ProjectScripts.Says"/>), and what the way up from a
    /// directory found by that directory (<see cref="WayUp"/>), so a way up that meets one walked before ends there, else at
    /// the root, the nearest file's <c>--cwd</c> standing (<see cref="Firsts"/>).
    /// </summary>
    private static IReadOnlyList<MovingSetting> OfYarn(RunnerTree tree)
        => WayUp(
            tree,
            SettingsFiles.Yarn,
            tree.Project?.Invoke(ProjectWalk.Yarn).From,
            end: null,
            at =>
            {
                var path = Path.Combine(at, Yarnrc);

                return Says(tree, path, () => OfYarnrc(tree.Files, path));
            },
            PlatformPaths.DirectoryAbove);

    /// <summary>
    /// What the <c>.yarnrc</c> at <paramref name="path"/> says of where yarn runs its command (<see cref="OfYarn"/>): its
    /// first word that names its <c>--cwd</c>, or, where it is there and cannot be read, that it may; none where it is not
    /// there or names none, so yarn's way up goes on. Each line looked at once.
    /// </summary>
    private static IReadOnlyList<MovingSetting> OfYarnrc(IFileSystem files, string path)
    {
        if (Lines(files, path, out var unread) is not { } lines)
        {
            return unread is null ? [] : [unread with { Option = YarnsMove }];
        }

        foreach (var line in lines)
        {
            Work.Step();

            if (Words(line).FirstOrDefault(NamesCwd) is { } option)
            {
                return [new MovingSetting(YarnsMove, $"in the directory the '{option}' of '{path}' names", path)];
            }
        }

        return [];
    }

    /// <summary>
    /// What the settings file at <paramref name="path"/> says, as <paramref name="read"/> reads it: once for the check
    /// <paramref name="tree"/> is read for, by its path (<see cref="ProjectScripts.Says"/>), else anew.
    /// </summary>
    private static IReadOnlyList<MovingSetting> Says(RunnerTree tree, string path, Func<IReadOnlyList<MovingSetting>> read)
        => tree.Scripts is { } scripts ? scripts.Says(path, read) : read();

    /// <summary>Whether <paramref name="word"/> of a <c>.yarnrc</c> is yarn's <c>--cwd</c>, for every command or for one (<c>--install.cwd</c>), its value after an <c>=</c> or not.</summary>
    private static bool NamesCwd(string word)
    {
        return word.StartsWith("--", StringComparison.Ordinal)
            && (Cwd(word.AsSpan(2)) || (word.IndexOf('.', StringComparison.Ordinal) is >= 0 and var dot && Cwd(word.AsSpan(dot + 1))));

        static bool Cwd(ReadOnlySpan<char> name) => name is "cwd" || name.StartsWith("cwd=", StringComparison.Ordinal);
    }

    /// <summary>The words of a line of a <c>.yarnrc</c>, up to its comment: each between quotes as the JSON text it is, any other up to a blank, a <c>:</c> or a <c>,</c> (yarn 1.22.22's src/lockfile/parse.js, tokenise).</summary>
    private static IEnumerable<string> Words(string line)
    {
        for (var at = 0; at < line.Length; at++)
        {
            if (line[at] is ' ' or '\t' or ':' or ',')
            {
                continue;
            }

            if (line[at] == '#')
            {
                yield break;
            }

            var from = at;

            if (line[at] == '"')
            {
                for (at++; at < line.Length && line[at] != '"'; at++)
                {
                    at += line[at] == '\\' ? 1 : 0;
                }

                yield return Decoded(line[from..Math.Min(at + 1, line.Length)]);
                continue;
            }

            while (at < line.Length && line[at] is not (' ' or '\t' or ':' or ','))
            {
                at++;
            }

            yield return line[from..at];
        }
    }

    /// <summary>
    /// pnpm's: the <c>global</c> of the <c>pnpm-workspace.yaml</c> it finds, which it applies as any setting of a camelCase
    /// name there (pnpm 11.29.0's config/reader, addSettingsFromWorkspaceManifestToConfig) - its <c>dir</c> and
    /// <c>workspaceDir</c> it takes from no file (skippedKeys.ts, CURRENT_RUN_LOCATION_KEYS), and from a <c>.npmrc</c> nothing
    /// but what names a registry, a credential or a network (loadNpmrcFiles.ts) - read as it is written, before what keys
    /// the file gives untold may give, whose global it may be, said so (<see cref="PnpmSettings.Untold"/>: a key pnpm fills
    /// from a variable, one it reads otherwise than written) - its global, for pnpm takes nothing else from the file, so a
    /// variable that gives pnpm its global stands over it as over one written. None where its words run it outside any workspace, where it
    /// finds none or where it looks cannot be told, and for a file pnpm cannot read - there and unread, one that does not
    /// parse, or a tag or merge its reading fails on - with which pnpm ends; what that one may have its check install is said
    /// where the check is read (<see cref="RunnerStart.PnpmChecked"/>).
    /// </summary>
    private static IReadOnlyList<MovingSetting> OfPnpm(ProgramRow row, RunnerTree tree)
    {
        if (tree.Alone || row.Moves is not { Workspace: { } recursion } moves || tree.Workspace?.Invoke(recursion).Path is not { } directory)
        {
            return [];
        }

        var file = Path.Combine(directory, recursion.File);

        var read = RunnerStart.PnpmSettingsAt(tree, file);

        return read.Global is { } value
            ? [new MovingSetting("--global", value.Contains(Filled, StringComparison.Ordinal)
                ? $"where '{file}' may say, whose global is '{value}', which pnpm fills from a variable"
                : $"{moves.Untold?.Said}, given 'global: {value}' in '{file}'", file)]
            : read.Untold is { } why ? [new MovingSetting("--global", $"where '{file}' may say, which {why}", file)]
            : [];
    }

    /// <summary>
    /// The lines of the settings file at <paramref name="path"/>; none where it is not there, or, with the setting that stands
    /// for it (<paramref name="unread"/>), where it is there and cannot be read.
    /// </summary>
    private static string[]? Lines(IFileSystem files, string path, out MovingSetting? unread)
    {
        unread = null;

        try
        {
            return files.IsFileOrUnlooked(path) ? files.ReadAllText(path).Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries) : null;
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            unread = new MovingSetting(null, $"where '{path}' may say, which is there but does not read: {ex.Message.TrimEnd('.')}", path);
            return null;
        }
    }
}

/// <summary>A setting of a package manager's settings files that runs its command elsewhere, or may (<see cref="ManagerSettings"/>).</summary>
/// <param name="Option">The option it is, as the manager's move names it, over which a variable that gives it stands; none where which it is cannot be told, or no variable gives it.</param>
/// <param name="Said">Where the command runs by it, as <see cref="DirectoryMoved.Untold"/> says it, naming the file.</param>
/// <param name="File">The file that gives it, whole as the manager reads it: whether it lies in the tree tells whether a commit holds its <see cref="Values"/>.</param>
internal sealed record MovingSetting(string? Option, string Said, string File)
{
    /// <summary>
    /// What the file gives an option that chooses the packages of the manager's workspace
    /// (<see cref="DirectoryMoves.Selecting"/>: npm's <c>workspace</c>, each value of its list in order, and
    /// <c>workspaces</c>), as written, for the one reading of what chooses them (<see cref="Execution.CommandPlace.Configured"/>);
    /// none for any other option, and where what it gives cannot be told (a value the manager fills from a variable, a section).
    /// </summary>
    public IReadOnlyList<string>? Values { get; init; }

    /// <summary>Whether <paramref name="other"/> is the same setting: the same option, said alike, the same values from the same file.</summary>
    /// <param name="other">The other setting.</param>
    public bool Equals(MovingSetting? other)
        => other is not null && Option == other.Option && Said == other.Said && File == other.File
            && (Values is null ? other.Values is null : other.Values is not null && Values.SequenceEqual(other.Values, StringComparer.Ordinal));

    /// <inheritdoc/>
    public override int GetHashCode() => HashCode.Combine(Option, Said, File, Values?.Count);
}

/// <summary>What a way up through a manager's settings files found from a directory (<see cref="ProjectScripts.WayUp"/>).</summary>
/// <param name="Settings">The first setting of each option, up to one that names none, in the order the manager takes them.</param>
/// <param name="Last">The last directory it went through, from which one that goes farther goes on.</param>
internal sealed record SettingsFound(IReadOnlyList<MovingSetting> Settings, string Last);
