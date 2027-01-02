using DssHarness.Core.FileSystem;
using DssHarness.Core.Processes;
using DssHarness.Core.Repository;

namespace DssHarness.Core.Agents.Policy;

/// <summary>What a program may do with the words that name what was fetched from the web.</summary>
/// <param name="Refusal">Why it is not run with them, as a sentence's end after its name; null where it is.</param>
/// <param name="Unheld">Why it is run inside the isolation alone; null where it is not.</param>
internal sealed record ProgramFetched(string? Refusal, string? Unheld = null)
{
    /// <summary>Nothing fetched is named, or it is data.</summary>
    public static readonly ProgramFetched Allowed = new((string?)null);
}

/// <summary>
/// What an agent's program may be given of what was fetched from the web: nothing, but where this table says it is data -
/// the arguments of the agent's own program, or of its own script where the table says that word of an interpreter's is one,
/// and the operands of a few programs that only read (<see cref="Readers"/>). What a program's first words mean is told by
/// the table alone, never by what stands on the disk; and no program lists or unpacks an archive fetched. A program or an option the table does not hold is refused, so none is let through by being forgotten.
/// </summary>
internal static class AgentProgramData
{
    /// <summary>
    /// A program that reads what it is given and writes only what it prints, but by the options refused with it: letters, in
    /// a bundle too, and long ones in any shortening. <paramref name="Texts"/>: its words are texts it looks for, so a place
    /// may stand anywhere in one. <paramref name="Held"/>: its own script may write a file, so it is run isolated alone.
    /// </summary>
    private sealed record Reader(string Letters = "", IReadOnlyList<string>? Options = null, bool Texts = false, bool Held = false);

    private static readonly Reader Plain = new();
    private static readonly Reader Awk = new("fEil", ["--file", "--exec", "--include", "--load"], Held: true);

    private static readonly IReadOnlyDictionary<string, Reader> Readers = new Dictionary<string, Reader>(StringComparer.OrdinalIgnoreCase)
    {
        ["cat"] = Plain, ["head"] = Plain, ["tail"] = Plain, ["wc"] = Plain, ["ls"] = Plain, ["diff"] = Plain,
        ["grep"] = new(Texts: true), ["rg"] = new(Options: ["--pre", "--hostname-bin"], Texts: true),
        ["find"] = new(Options: ["-delete", "-fprint", "-fls", "-exec", "-ok"]), ["fd"] = new("xX", ["--exec"]),
        ["sort"] = new("oT", ["--output", "--temporary-directory", "--compress-program"]), ["jq"] = new("fL", ["--from-file", "--library-path"]),
        ["sed"] = new("f", ["--file"], Held: true), ["awk"] = Awk, ["gawk"] = Awk, ["mawk"] = Awk, ["nawk"] = Awk,
    };

    /// <summary>The programs that copy, pack or send a directory whole: one that holds the downloads is refused to them.</summary>
    private static readonly IReadOnlyList<string> Copiers =
        ["cp", "mv", "ln", "install", "rsync", "scp", "zip", "7z", "7za", "7zz", "7zr", "robocopy", "xcopy", "ditto", "cpio", "pax", "ar"];

    private static readonly IReadOnlyList<string> Tars = ["tar", "gtar", "bsdtar"];

    /// <summary>The programs that pack a directory whole where they are given none: 7-Zip's names.</summary>
    private static readonly IReadOnlyList<string> PackHere = ["7z", "7za", "7zz", "7zr"];

    /// <summary>The directories a package manager keeps the packages it installed in, beside an environment's (<see cref="IsInstalled"/>): none is the agent's own work.</summary>
    private static readonly IReadOnlySet<string> Installed = new HashSet<string>(["site-packages", "node_modules", "vendor", ".bundle", ".yarn", ".pnpm", ".pixi"], StringComparer.OrdinalIgnoreCase);

    /// <summary>What stands at the root of a Python environment, and of conda's, and says that one is there whatever its directory's name.</summary>
    private static readonly IReadOnlyList<string> EnvironmentsMarks = ["pyvenv.cfg", "conda-meta"];

    /// <summary>
    /// How an interpreter's words lead to its script for certain: the words that may stand first, and the options that take
    /// nothing, as letters in a bundle or whole. Any other option leaves the script untold. <paramref name="Files"/>: the program has
    /// verbs of its own, so a word is a script only by one of these ends, never by a file of that name.
    /// </summary>
    private sealed record Reading(string Letters = "", IReadOnlyList<string>? Flags = null, IReadOnlyList<string>? First = null, IReadOnlyList<string>? Files = null);

    /// <summary>The ends of a source file a JavaScript runtime runs.</summary>
    private static readonly IReadOnlyList<string> Sources = [".js", ".mjs", ".cjs", ".jsx", ".ts", ".mts", ".cts", ".tsx"];

    private static readonly IReadOnlyDictionary<string, Reading> Readings = new Dictionary<string, Reading>(StringComparer.Ordinal)
    {
        ["python"] = new("BEIOPRSbdqsuvx"), ["py"] = new("BEIOPRSbdqsuvx"),
        ["node"] = new(Flags: ["--no-warnings", "--trace-warnings", "--trace-uncaught", "--enable-source-maps", "--strip-types", "--no-strip-types", "--experimental-strip-types", "--no-experimental-strip-types"], Files: Sources),
        ["deno"] = new("Aq", ["--allow-all", "--allow-read", "--allow-write", "--allow-net", "--allow-env", "--quiet", "--no-prompt"], ["run"], Sources), ["bun"] = new(Files: Sources),
        ["ruby"] = new("w"), ["perl"] = new("w"), ["php"] = new(), ["lua"] = new(), ["julia"] = new(), ["java"] = new(First: ["-jar"], Files: [".jar", ".java"]), ["dotnet"] = new(First: ["exec"], Files: [".dll", ".exe"]),
    };

    /// <summary>Whether <paramref name="place"/>, whole, was put there by a package manager: below a directory it keeps packages in, or an environment's, below <paramref name="tree"/>.</summary>
    /// <param name="files">Says whether an environment's mark stands.</param>
    /// <param name="tree">The tree.</param>
    /// <param name="place">The file, as its links lead.</param>
    public static bool IsInstalled(IFileSystem files, string tree, string place)
    {
        for (var directory = Path.GetDirectoryName(place); directory is not null && PathContainment.IsInsideOrSame(tree, directory, PathCase.Compared); directory = Path.GetDirectoryName(directory))
        {
            if ((Installed.Contains(Path.GetFileName(directory)) && !PathContainment.AreSame(tree, directory, PathCase.Compared)) || EnvironmentsMarks.Any(mark => files.KindOf(Path.Combine(directory, mark)) != PathKind.None))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Whether <paramref name="name"/> copies, packs or sends directories whole.</summary>
    /// <param name="name">The program.</param>
    private static bool IsCopier(string name) => Copiers.Any(each => ProgramTable.IsNamed(name, each));

    /// <summary>What <paramref name="name"/> may do with <paramref name="words"/>. Linear in the words.</summary>
    /// <param name="name">The program, by the name its words are read by.</param>
    /// <param name="own">Whether it is the agent's own program or script, whose words are all its data.</param>
    /// <param name="words">Its name and its words, up to a program they have it start.</param>
    /// <param name="starts">Whether it starts another, which the words after these are judged as.</param>
    /// <param name="ground">Where it starts.</param>
    public static ProgramFetched Of(string name, bool own, IReadOnlyList<string> words, bool starts, ProgramGround ground)
    {
        if (own || ground.Places is not { } places)
        {
            return ProgramFetched.Allowed;
        }

        name = AgentProgramStarts.Plain(name);
        var tar = Tars.Any(each => ProgramTable.IsNamed(name, each));

        if (tar && words.Skip(1).FirstOrDefault(word => NamesAHost(word, ground.Windows)) is { } host)
        {
            return new($"is given '{host}', which tar reads as a file of another machine and starts a program to reach it: name the file without ':'");
        }

        if (IsCopier(name) || (tar && words.Skip(1).Any(Packs)))
        {
            if (words.Skip(1).FirstOrDefault(places.Above) is { } above)
            {
                return new($"is given '{above}', which holds {HarnessLayout.DownloadsDirectoryName}, and {CopiedNowhere}");
            }

            // Given no place, or names it looks for in every directory below, it packs from where it starts.
            if (places.Above(".") && (words.Skip(1).Any(word => Recurses(name, word)) || (!tar && Operands(name, words) < (IsPackHere(name) ? 3 : 2))))
            {
                return new($"copies or packs from where it starts, '{ground.Directory}', which holds {HarnessLayout.DownloadsDirectoryName}, and {CopiedNowhere}");
            }
        }

        var data = starts ? words.Count : DataFrom(name, words, ground);
        var named = words.Take(data).Skip(1).Where(places.Named).ToList();

        if (named.Count == 0)
        {
            return ProgramFetched.Allowed;
        }

        if (!starts && Readers.GetValueOrDefault(ProgramTable.Name(name)) is { } reader)
        {
            return words.Skip(1).FirstOrDefault(word => IsRefused(word, reader)) is { } writes ? new($"is given '{writes}' beside '{named[0]}', and what was fetched from the web is only read: {What}")
                : !reader.Texts && named.Find(word => !places.Leads(word) && !(word.StartsWith('-') && word.IndexOf('=', StringComparison.Ordinal) is var equals and > 0 && places.Leads(word[(equals + 1)..]))) is { } within ? Refused(name, within)
                : ground.Out is { } output && !places.Leads(output) ? new($"is given '{named[0]}' with out '{output}', and what was fetched from the web is copied nowhere: leave out away and read its answer")
                : reader.Held ? new(null, Unheld: $"it is given '{named[0]}', which was fetched from the web, and its own script may write it anywhere")
                : ProgramFetched.Allowed;
        }

        return Refused(name, named[0]);
    }

    private const string What =
        "a program that only reads takes it (cat, grep, rg, jq, sort, diff), and so does a script or a program of your own, named by its path, as its arguments";

    /// <summary>What a refusal of <paramref name="word"/> says, with the way that works for the program.</summary>
    private static ProgramFetched Refused(string name, string word)
        => new($"is given '{word}', which was fetched from the web and is data, never run, built, loaded, installed or copied: {What}"
            + (Tars.Append("unzip").Concat(PackHere).Any(each => ProgramTable.IsNamed(name, each)) ? $"; no program lists or unpacks an archive that was fetched: {Runtime.AgentTools.WebDownload} unpacks it, by path with unpack: true, a {Runtime.ArchiveUnpacking.KindsSaid}, into a folder beside it"
                : IsCopier(name) ? "; to have such a file in your tree, write it yourself"
                : ProgramTable.KindOf(name) is "python" or "py" ? "; a module's script is named by its path too, not by -m"
                : string.Empty));

    /// <summary>Whether <paramref name="word"/> gives an option <paramref name="reader"/> is refused with.</summary>
    private static bool IsRefused(string word, Reader reader)
        => (reader.Options ?? []).Any(option => AgentProgramStarts.Gives(word, option))
            || (word is ['-', not '-', ..] && word.AsSpan(1).ContainsAny(reader.Letters));

    private const string CopiedNowhere = "what was fetched from the web is copied nowhere: name the directories below it that you need";

    /// <summary>Whether <paramref name="name"/> is 7-Zip, whose first word is a verb and whose second is the archive.</summary>
    private static bool IsPackHere(string name) => PackHere.Any(each => ProgramTable.IsNamed(name, each));

    /// <summary>The letters of zip's options that take no value, alone or in a bundle.</summary>
    private const string ZipAlone = "0123456789rqvjmufyXDolgAeT";

    /// <summary>
    /// How many words of <paramref name="words"/> are names for certain. zip's own options may take the next word, and
    /// <c>-x</c> and <c>-i</c> each up to the next option or a lone <c>@</c>, so there a word counts only where no such one stands open.
    /// </summary>
    private static int Operands(string name, IReadOnlyList<string> words)
    {
        var zip = ProgramTable.IsNamed(name, "zip");
        var open = false;
        var count = 0;

        foreach (var word in words.Skip(1))
        {
            if (word.StartsWith('-'))
            {
                open = zip && !(word is [_, not '-', ..] && !word.AsSpan(1).ContainsAnyExcept(ZipAlone));
            }
            else if (zip && word == "@")
            {
                open = false;
            }
            else
            {
                count += open ? 0 : 1;
            }
        }

        return count;
    }

    /// <summary>Whether <paramref name="word"/> has <paramref name="name"/> look for the names it is given in every directory below where it starts: zip's <c>-R</c>, 7-Zip's <c>-r</c>.</summary>
    private static bool Recurses(string name, string word)
        => IsPackHere(name) ? word.StartsWith("-r", StringComparison.OrdinalIgnoreCase) && word != "-r-"
            : ProgramTable.IsNamed(name, "zip") && ((word is ['-', not '-', ..] && word.Contains('R', StringComparison.Ordinal)) || AgentProgramStarts.Gives(word, "--recurse-patterns"));

    /// <summary>Whether <paramref name="word"/> has tar pack: by a letter of a bundle, dashed or the first word's, or a long option.</summary>
    private static bool Packs(string word)
        => word.StartsWith("--", StringComparison.Ordinal)
            ? new[] { "--create", "--append", "--update", "--concatenate", "--catenate" }.Any(option => AgentProgramStarts.Gives(word, option))
            : (word.StartsWith('-') || word.All(char.IsAsciiLetter)) && word.AsSpan().ContainsAny("cruA");

    /// <summary>Whether <paramref name="word"/> holds a <c>:</c> before any separator, by which GNU's tar reads a host's name; a drive's letter on Windows is none.</summary>
    private static bool NamesAHost(string word, bool windows)
    {
        var colon = word.IndexOf(':', StringComparison.Ordinal);

        return colon > 0 && !word.AsSpan(0, colon).ContainsAny('/', '\\')
            && !(windows && char.IsAsciiLetter(word[colon - 1]) && colon + 1 < word.Length && word[colon + 1] is '/' or '\\');
    }

    /// <summary>
    /// Where the words begin that are the data of the agent's own script or program: after a script of its tree that an
    /// interpreter's words tell for certain, or after the <c>--</c> of a run of its tree's project. The count of the words where none are.
    /// </summary>
    private static int DataFrom(string name, IReadOnlyList<string> words, ProgramGround ground)
    {
        // cargo runs the tree's project and hands it what follows --; so does dotnet where the project is named, for with none
        // named it takes a source file after -- as the program it runs.
        if (words.Count > 1 && words[1] == "run" && (ProgramTable.IsNamed(name, "dotnet") || ProgramTable.IsNamed(name, "cargo")))
        {
            return IndexOf(words, "--") is var parted and > 0
                && (ProgramTable.IsNamed(name, "cargo") || words.Take(parted).Any(word => word == "--project" || word.StartsWith("--project=", StringComparison.Ordinal)))
                    ? parted
                    : words.Count;
        }

        if (ProgramTable.KindOf(name) is not { } kind || Readings.GetValueOrDefault(kind) is not { } reading)
        {
            return words.Count;
        }

        var at = 1;

        if (reading.First is { } first && at < words.Count && first.Contains(words[at]))
        {
            at++;
        }

        for (; at < words.Count && words[at] is ['-', ..] option; at++)
        {
            if (!(reading.Flags ?? []).Contains(option) && !(option is [_, not '-', ..] && !option.AsSpan(1).ContainsAnyExcept(reading.Letters)))
            {
                return words.Count;
            }
        }

        // The script itself is among the words judged: it is the agent's own, so it lies nowhere below the downloads.
        return at < words.Count && (reading.Files is null || reading.Files.Any(end => words[at].EndsWith(end, StringComparison.OrdinalIgnoreCase))) && ground.IsOwn(words[at]) ? at + 1 : words.Count;
    }

    private static int IndexOf(IReadOnlyList<string> words, string word)
    {
        for (var at = 0; at < words.Count; at++)
        {
            if (words[at] == word)
            {
                return at;
            }
        }

        return -1;
    }
}
