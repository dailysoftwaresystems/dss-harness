using DssHarness.Core.Processes;

namespace DssHarness.Core.Agents.Policy;

/// <summary>
/// The words of a call that are themselves a command: a value a build tool pastes into a line of its shell, an option or a
/// setting that names a program the tool starts. One reader per kind of program, each of which answers the word, or null
/// where there is none, for the table of what starts another program (<see cref="AgentProgramStarts"/>). What a file of
/// the project says is the project's own; what the call says is read here. Each is one pass over the words.
/// </summary>
internal static class AgentCommandWords
{
    /// <summary>The letters sh reads in a line: by which it holds more than one program, or by which a program's name is written another way.</summary>
    private const string ShLetters = ";&|<>`\r\n'\"()$\\*?[{~#!";

    /// <summary>The letters cmd.exe reads in a line, and nmake's own of a value: a backslash is a path's there.</summary>
    private const string CmdLetters = ";&|<>`\r\n'\"()$^%";

    /// <summary>The options of a C compiler's that name a directory or a file of its own to look in, which other programs take for something else (cmake -B, configure --prefix): given in a value of make's.</summary>
    private static readonly IReadOnlyList<string> OwnFiles = ["-B", "--prefix", "--config"];

    /// <summary>What a shell itself does by its first word: it runs the text or the file that follows.</summary>
    private static readonly HashSet<string> ShellVerbs = new(["eval", "source", "trap"], StringComparer.Ordinal);

    /// <summary>The compiler's caches and spreaders, which start the program after them and are no row of a table.</summary>
    private static readonly HashSet<string> Caches = new(["ccache", "sccache", "distcc", "icecc", "buildcache"], StringComparer.OrdinalIgnoreCase);

    /// <summary>The spellings of MSBuild's option that sets a property, its dashes or its slash off.</summary>
    private static readonly HashSet<string> PropertyOptions = new(["p", "property", "rp", "restoreProperty"], StringComparer.OrdinalIgnoreCase);

    /// <summary>How the names of the properties end that MSBuild's own targets run as a command, or start as a program.</summary>
    private static readonly IReadOnlyList<string> CommandProperties = ["BuildEvent", "LinkEvent", "Command", "ToolExe", "ToolPath", "HostPath", "StartProgram", "CppLinker", "CppCompilerAndLinker"];

    /// <summary>How the names of CMake's variables end that hold a program it starts.</summary>
    private static readonly IReadOnlyList<string> ProgramVariables = ["_LAUNCHER", "_COMPILER", "_MAKE_PROGRAM"];

    /// <summary>How the names of CMake's variables end that hold a program with words of its own, a list.</summary>
    private static readonly IReadOnlyList<string> ListVariables = ["_CLANG_TIDY", "_CPPCHECK", "_CPPLINT", "_INCLUDE_WHAT_YOU_USE", "_ICSTAT", "_PVS_STUDIO", "_CROSSCOMPILING_EMULATOR"];

    /// <summary>How the names of CMake's variables end that hold a whole line of the build's shell.</summary>
    private static readonly IReadOnlyList<string> LineVariables =
    [
        "_COMPILE_OBJECT", "_LINK_EXECUTABLE", "_CREATE_SHARED_LIBRARY", "_CREATE_SHARED_MODULE", "_CREATE_STATIC_LIBRARY", "_ARCHIVE_CREATE", "_ARCHIVE_APPEND",
        "_ARCHIVE_FINISH", "_CREATE_PREPROCESSED_SOURCE", "_CREATE_ASSEMBLY_SOURCE",
    ];

    /// <summary>CMake's variables whose value is a generator expression of its own, one of a list it checks, and stands in no line.</summary>
    private static readonly HashSet<string> Expressions = new(["CMAKE_MSVC_RUNTIME_LIBRARY", "CMAKE_MSVC_DEBUG_INFORMATION_FORMAT"], StringComparer.OrdinalIgnoreCase);

    /// <summary>npm's options that name a program it starts, or a line it hands a shell.</summary>
    private static readonly IReadOnlyList<string> NpmPrograms = ["--browser", "--git", "--script-shell", "--viewer", "--editor", "--shell"];

    /// <summary>The verbs of npm's kind after which a program stands with words of its own.</summary>
    private static readonly HashSet<string> NpmStarts = new(["exec", "x", "dlx"], StringComparer.Ordinal);

    /// <summary>make's: a variable the words set, which its rules - its built-in ones too, with no makefile - paste into a line of its shell.</summary>
    /// <param name="words">The program and its words.</param>
    /// <param name="windows">Whether it is started on Windows.</param>
    public static string? OfMake(IReadOnlyList<string> words, bool windows) => OfValues(words, ShLetters, windows);

    /// <summary>nmake's: as make's, a line of cmd.exe's.</summary>
    /// <param name="words">The program and its words.</param>
    /// <param name="windows">Whether it is started on Windows.</param>
    public static string? OfNmake(IReadOnlyList<string> words, bool windows) => OfValues(words, CmdLetters, windows);

    /// <summary>ninja's: the tools of its own that start a program, <c>msvc</c> whatever follows it and <c>browse</c> python.</summary>
    /// <param name="words">The program and its words.</param>
    public static string? OfNinja(IReadOnlyList<string> words)
    {
        for (var at = 1; at < words.Count && words[at] != "--"; at++)
        {
            if (words[at] is not ['-', not '-', ..] || words[at].AsSpan(1).IndexOfAny("dfjklwCt") is not (var takes and >= 0))
            {
                continue;
            }

            // The first letter of a bundle that takes a value has the rest of the word for it, or the next word.
            var option = words[at];
            var value = takes + 2 < option.Length ? option[(takes + 2)..] : at + 1 < words.Count ? words[++at] : string.Empty;

            if (option[takes + 1] == 't')
            {
                // What follows a tool's name is that tool's.
                return value is "msvc" or "browse" ? value : null;
            }
        }

        return null;
    }

    /// <summary>MSBuild's, and the verbs of dotnet that hand it their words: a property its targets run as a command or start as a program, and a value that holds more than one.</summary>
    /// <param name="words">The program and its words.</param>
    public static string? OfMsBuild(IReadOnlyList<string> words)
    {
        for (var at = 1; at < words.Count; at++)
        {
            var word = words[at];

            if (word is not ['-' or '/', ..])
            {
                continue;
            }

            var bare = word.TrimStart('-', '/');
            var cut = bare.AsSpan().IndexOfAny(":=");

            if (PropertyOptions.Contains(cut < 0 ? bare : bare[..cut]) && (cut >= 0 ? bare[(cut + 1)..] : at + 1 < words.Count ? words[at + 1] : string.Empty) is var given
                && given.Split([';', ',']).Any(IsCommandProperty))
            {
                return cut >= 0 ? word : given;
            }
        }

        return null;
    }

    /// <summary>dotnet's: MSBuild's, up to the words of the program <c>run</c> and <c>test</c> start; none after a verb that starts a tool, whose own they are.</summary>
    /// <param name="words">The program and its words.</param>
    public static string? OfDotnet(IReadOnlyList<string> words)
        => words.Count < 2 || words[1] is "dnx" or "tool" ? null
            : OfMsBuild(words[1] is "run" or "test" ? [.. words.TakeWhile(word => word != "--")] : words);

    /// <summary>CMake's: a variable that holds a program it starts or a line of the build's shell, a value that holds more than one program, and the words <c>--build</c> hands the build's own program.</summary>
    /// <param name="words">The program and its words.</param>
    /// <param name="windows">Whether it is started on Windows.</param>
    public static string? OfCmake(IReadOnlyList<string> words, bool windows)
    {
        // Its -E is a verb with words of its own.
        if (words.Count > 1 && words[1] == "-E")
        {
            return null;
        }

        var builds = false;

        for (var at = 1; at < words.Count; at++)
        {
            if (words[at] == "--" && builds)
            {
                var handed = AgentProgramStarts.Rest(words, at);

                // Which program builds is told by the build's own files, so the words are read as each one's; make's as a call of make is.
                return (ProgramTable.RowOf("make") is { } make ? ProgramTable.HandsCode(make, handed) : null) ?? OfMake(handed, windows) ?? OfNinja(handed) ?? OfMsBuild(handed);
            }

            builds |= words[at] == "--build";

            if (!words[at].StartsWith("-D", StringComparison.Ordinal))
            {
                continue;
            }

            var given = words[at].Length > 2 ? words[at][2..] : at + 1 < words.Count ? words[++at] : string.Empty;

            if (given.IndexOf('=', StringComparison.Ordinal) is var equals and > 0 && IsCommandVariable(given[..equals].Split(':')[0].Trim(), given[(equals + 1)..], windows))
            {
                return words[at];
            }
        }

        return null;
    }

    /// <summary>rustc's: an option it hands the compiler it links with, by which that one starts another.</summary>
    /// <param name="words">The program and its words.</param>
    public static string? OfRustc(IReadOnlyList<string> words)
        => words.Skip(1).FirstOrDefault(word => word.IndexOf("link-arg", StringComparison.Ordinal) is var link and >= 0 && word.IndexOf('=', link) is var equals and > 0
            && word[(equals + 1)..].Split(' ').Any(IsCompilersStart));

    /// <summary>cargo's: the words <c>rustc</c>, <c>rustdoc</c> and <c>clippy</c> hand the compiler, read as its own.</summary>
    /// <param name="words">The program and its words.</param>
    public static string? OfCargo(IReadOnlyList<string> words)
    {
        var handed = words.TakeWhile(word => word != "--").Count();

        return handed < words.Count && words.Take(handed).Any(word => word is "rustc" or "rustdoc" or "clippy") && AgentProgramStarts.Rest(words, handed) is var given
            ? given.Skip(1).FirstOrDefault(word => AgentProgramStarts.RustcOptions.Any(option => AgentProgramStarts.Gives(word, option))) ?? OfRustc(given)
            : null;
    }

    /// <summary>go's: the program its linker is told to link with, and an option it hands that one by which it starts another.</summary>
    /// <param name="words">The program and its words.</param>
    public static string? OfGo(IReadOnlyList<string> words)
        => words.Skip(1).FirstOrDefault(word => word.Contains("-extld", StringComparison.Ordinal)
            && (word.Split([' ', '\t', '\'', '"', '=']).Any(part => part is "-extld" or "--extld")
                || (word.Contains("-extldflags", StringComparison.Ordinal) && word.Split([' ', '\t', '\'', '"']).Any(part => IsCompilersStart(part[(part.IndexOf("-extldflags=", StringComparison.Ordinal) is var flags and >= 0 ? flags + "-extldflags=".Length : 0)..])))));

    /// <summary>Maven's: a property that names the program its tests or its compiler run with, or has Java load or start another.</summary>
    /// <param name="words">The program and its words.</param>
    public static string? OfMaven(IReadOnlyList<string> words)
    {
        for (var at = 1; at < words.Count; at++)
        {
            var word = words[at];
            var given = word is "-D" or "--define" ? at + 1 < words.Count ? words[at + 1] : string.Empty
                : word.StartsWith("--define=", StringComparison.Ordinal) ? word["--define=".Length..]
                : word.StartsWith("-D", StringComparison.Ordinal) ? word[2..] : string.Empty;

            if (given.IndexOf('=', StringComparison.Ordinal) is var equals and > 0 && given[..equals].Trim() is var name && given[(equals + 1)..] is var value
                && (name == "jvm" || name.EndsWith("executable", StringComparison.OrdinalIgnoreCase) || NamesAShell(value)
                    || value.Contains("-XX:On", StringComparison.Ordinal) || value.Contains("-javaagent", StringComparison.Ordinal) || value.Contains("-agent", StringComparison.Ordinal)))
            {
                return given;
            }
        }

        return null;
    }

    /// <summary>bundler's: the editor <c>gem</c> opens what it makes in, by a line of a shell's; its short option alone or in a bundle.</summary>
    /// <param name="words">The program and its words.</param>
    public static string? OfBundle(IReadOnlyList<string> words)
        => AgentProgramStarts.VerbsAt(words).Any(at => words[at] == "gem")
            ? words.Skip(1).FirstOrDefault(word => (word is ['-', not '-', ..] && word.Contains('e', StringComparison.Ordinal)) || AgentProgramStarts.Gives(word, "--edit"))
            : null;

    /// <summary>
    /// npm's, and those of its kind: an option that names a program it starts, up to the program a verb of its starts, whose own the rest are - but npm's own
    /// <c>exec</c>, which takes its options from behind that program too (<see cref="OfNpm"/>).
    /// </summary>
    /// <param name="words">The program and its words.</param>
    public static string? OfNpmKind(IReadOnlyList<string> words)
    {
        var verb = AgentProgramStarts.VerbsAt(words).Where(at => NpmStarts.Contains(words[at])).Cast<int?>().FirstOrDefault();

        return verb is { } from ? OfNpm(words, 1, from + AgentProgramStarts.VerbsAt(AgentProgramStarts.Rest(words, from)).LastOrDefault(words.Count - from)).Word : OfNpm(words, 1, words.Count).Word;
    }

    /// <summary>npx's: as npm's (<see cref="OfNpmKind"/>), up to the program it starts.</summary>
    /// <param name="words">The program and its words.</param>
    public static string? OfNpx(IReadOnlyList<string> words) => OfNpm(words, 1, AgentProgramStarts.VerbsAt(words).LastOrDefault(words.Count)).Word;

    /// <summary>The option among <paramref name="words"/> from <paramref name="from"/> that names a program npm starts, up to a <c>--</c> or <paramref name="to"/>, and where the look ended.</summary>
    /// <param name="words">npm and its words.</param>
    /// <param name="from">The first word looked at.</param>
    /// <param name="to">The first that is not.</param>
    public static (string? Word, int End) OfNpm(IReadOnlyList<string> words, int from, int to)
    {
        var at = from;

        // npm reads an option by any beginning that names one alone, and by one dash as by two; pnpm reads any setting after a --config. too.
        for (; at < to && words[at] != "--"; at++)
        {
            if (words[at] is ['-', _, _, ..] word && word.TrimStart('-') is var bare && "--" + (bare.StartsWith("config.", StringComparison.Ordinal) ? bare["config.".Length..] : bare) is var given && NpmPrograms.Any(option => AgentProgramStarts.Gives(given, option)))
            {
                return (word, at);
            }
        }

        return (null, at);
    }

    /// <summary>Whether <paramref name="text"/>, one property of MSBuild's option, is a command or holds more than a program, its escaped letters read.</summary>
    private static bool IsCommandProperty(string text)
    {
        if (text.IndexOf('=', StringComparison.Ordinal) is not (var equals and > 0))
        {
            return false;
        }

        var name = text[..equals].Trim().Trim('"').Trim();
        var value = Uri.UnescapeDataString(text[(equals + 1)..]);

        return CommandProperties.Any(end => name.EndsWith(end, StringComparison.OrdinalIgnoreCase)) || value.AsSpan().ContainsAny("&|<>`\r\n") || NamesAShell(value);
    }

    /// <summary>Whether CMake's variable <paramref name="name"/>, set to <paramref name="value"/>, is a command, or a value that holds more than one program where it is pasted into a line.</summary>
    private static bool IsCommandVariable(string name, string value, bool windows)
        => LineVariables.Any(end => name.EndsWith(end, StringComparison.OrdinalIgnoreCase))
            || NamesAShell(value)
            || (ProgramVariables.Concat(ListVariables).Any(end => name.EndsWith(end, StringComparison.OrdinalIgnoreCase)) && StartsWhatIsRefused(value.Split(';'), windows))
            || (name.Contains("FLAGS", StringComparison.OrdinalIgnoreCase) && (HoldsARefused(value, windows) || value.Split([' ', '\t']).Any(IsCompilersStart)))
            || (value.Contains(';', StringComparison.Ordinal) && (name.Contains("FLAGS", StringComparison.OrdinalIgnoreCase) || ProgramVariables.Any(end => name.EndsWith(end, StringComparison.OrdinalIgnoreCase))))
            || (!Expressions.Contains(name) && (value.AsSpan().ContainsAny("&|<>`\r\n") || value.Contains("$(", StringComparison.Ordinal)));

    /// <summary>The word that sets a variable to a value a shell reads as more than a program's words by one of <paramref name="letters"/>, or whose program an agent may not run; null where none does.</summary>
    private static string? OfValues(IReadOnlyList<string> words, string letters, bool windows)
        => words.Skip(1).FirstOrDefault(word => word is [not '-', ..] && word.IndexOf('=', StringComparison.Ordinal) is var equals and > 0 && word[(equals + 1)..] is var value
            && (value.AsSpan().ContainsAny(letters) || NamesAShell(value) || StartsWhatIsRefused(OfLine(value), windows) || HoldsARefused(value, windows)
                || value.Split([' ', '\t']).Any(part => !OwnFiles.Any(option => AgentProgramStarts.Gives(part, option)) && IsCompilersStart(part))));

    /// <summary>Whether a word of <paramref name="value"/> names a program refused as the call's own: a rule pastes values one after another, so any may stand where a program does. An option's is none.</summary>
    private static bool HoldsARefused(string value, bool windows)
        => value.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries).Any(word => word[0] != '-' && !word.Contains('=', StringComparison.Ordinal) && AgentProgramRule.IsRefusedByName([word], windows));

    /// <summary>The words of a line whose letters are all plain, from the program on: make's marks before a line and the variables set for it are passed.</summary>
    private static string[] OfLine(string line)
    {
        var bare = line.TrimStart([' ', '\t', '@', '-', '+']);
        string[] all = [.. bare.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries).SkipWhile(word => word.Contains('=', StringComparison.Ordinal))];

        // A letter glued to a path after a dash is an option (-I/usr/include/git): make's mark before a program leaves a name or a whole path.
        return line.TrimStart().StartsWith('-') && all is [var first, ..] && first.Contains('/', StringComparison.Ordinal) && first[0] is not ('/' or '.') && !first.Contains(':', StringComparison.Ordinal) ? [] : all;
    }

    /// <summary>Whether <paramref name="line"/>, a program and its words, starts one that is refused as the call's own.</summary>
    private static bool StartsWhatIsRefused(string[] line, bool windows)
        => line.SkipWhile(word => Caches.Contains(ProgramTable.Name(word))).ToArray() is [var first, ..] all && first.Length > 0
            && (ShellVerbs.Contains(first) || (first == "." && all.Length > 1) || AgentProgramRule.IsRefusedByName(all, windows));

    /// <summary>Whether <paramref name="value"/> is a shell, or one of the words it holds is.</summary>
    private static bool NamesAShell(string value)
        => AgentProgramRule.IsShell(value) || value.Split([' ', '\t', ';', ',', '"', '\'']).Any(AgentProgramRule.IsShell);

    /// <summary>Whether <paramref name="word"/> is an option by which a C compiler starts another program.</summary>
    private static bool IsCompilersStart(string word) => word.Length > 0 && AgentProgramStarts.CompilerOptions.Any(option => AgentProgramStarts.Gives(word, option));
}
