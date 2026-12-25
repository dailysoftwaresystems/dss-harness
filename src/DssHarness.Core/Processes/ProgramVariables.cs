using DssHarness.Core.Agents.Policy;
using DssHarness.Core.Platform;

namespace DssHarness.Core.Processes;

/// <summary>
/// The one table of the environment variables that choose what a program runs, beside the table of programs
/// (<see cref="ProgramTable"/>), each by the names its programs read it under and read as they read its value
/// (<see cref="VariableRole"/>): a command line or a program git, an editor's or a pager's caller, sudo, ssh or cargo runs
/// (<c>GIT_SSH_COMMAND</c>, <c>GIT_EXTERNAL_DIFF</c>, <c>EDITOR</c>, <c>RUSTC_WRAPPER</c>); settings git reads as its
/// <c>-c</c> (<c>GIT_CONFIG_KEY_0</c>); options a program reads as its own (<c>NODE_OPTIONS</c>, <c>MAKEFLAGS</c>,
/// <c>PERL5OPT</c>, <c>RUBYOPT</c>, <c>JAVA_TOOL_OPTIONS</c>, <c>TAR_OPTIONS</c>, <c>GOFLAGS</c>), read by that program's row;
/// settings some of which run code (<c>SHELLOPTS</c>' <c>xtrace</c>, <c>GIT_ALLOW_PROTOCOL</c>'s <c>ext</c>); text a shell
/// expands where it shows it (<c>PS4</c>, <c>PS1</c>);
/// the shell a program runs its own command lines through (<c>SHELL</c>, <c>COMSPEC</c>); and the files and directories a
/// program loads code from (<c>BASH_ENV</c>, <c>PYTHONPATH</c>, <c>PERL5LIB</c>, <c>LD_PRELOAD</c>,
/// <c>DYLD_INSERT_LIBRARIES</c>, <c>DOTNET_STARTUP_HOOKS</c>), places. A name is read in any case, as Windows reads one, and
/// a row's name holding a <c>*</c> stands for any text there (<c>GIT_CONFIG_KEY_*</c>, <c>BASH_FUNC_*</c>). A variable the
/// table does not hold chooses nothing that runs; <c>PATH</c> is its own owner's, where a program is found
/// (<see cref="Agents.Policy.ProgramFiles"/>). A command's own assignment of one - a set-up's or a step's env, env's or
/// sudo's <c>NAME=value</c>, make's - whose value hands code (<see cref="Hands(VariableRow, string?)"/>) counts as handing
/// the command code: heavy, refused in a set-up, and its places read as the command's words are.
/// </summary>
internal static class ProgramVariables
{
    /// <summary>
    /// The rows: each variable that chooses what a program runs, by the names its programs read it under (git(1), node's
    /// command-line options and environment, GNU make's <c>decode_env_switches</c>, perlrun(1), python(1)'s environment and
    /// its warnings module, ld.so(8), iconvconfig(8), locale(7), bash(1) and its manual's variables, shopt and set, zsh's
    /// parameters, less(1), ruby(1),
    /// java(1), .NET's startup hooks). A name stands in one row alone, and each row is written out again in its tests by its
    /// names and role, with a value read as code where its role makes one, so a row changed here is changed there too
    /// (<c>ProgramVariablesTests</c>).
    /// </summary>
    internal static readonly IReadOnlyList<VariableRow> Rows =
    [
        // git's own: the programs and command lines it runs, the settings it reads as its -c, where it finds its own.
        new(
            ["GIT_SSH_COMMAND", "GIT_EDITOR", "GIT_SEQUENCE_EDITOR", "GIT_PAGER", "GIT_ASKPASS", "GIT_EXTERNAL_DIFF", "GIT_PROXY_COMMAND"],
            VariableRole.Command,
            "git runs as a program or a command line of its own - its ssh, editor, pager, askpass, diff or proxy"),
        new(["GIT_SSH"], VariableRole.Program, "names the program git runs as its ssh"),
        new(
            ["GIT_CONFIG_COUNT", "GIT_CONFIG_KEY_*", "GIT_CONFIG_VALUE_*", "GIT_CONFIG_PARAMETERS"],
            VariableRole.Code,
            "git reads as settings of its own, as it reads its -c, any of which may name a command it runs"),
        new(
            ["GIT_EXEC_PATH", "GIT_TEMPLATE_DIR", "GIT_CONFIG_GLOBAL", "GIT_CONFIG_SYSTEM", "GIT_CONFIG", "GIT_DIR", "GIT_COMMON_DIR"],
            VariableRole.Files,
            "names where git finds its own programs, hooks or settings"),
        new(
            ["GIT_ALLOW_PROTOCOL"],
            new VariableSettings(setting => setting == "ext") { Parted = ':' },
            "git reads as the transports it allows, ext among them running the command an address names"),

        // The programs and command lines git, sudo, ssh, rsync, less and their kind run as an editor, a pager, an askpass.
        new(
            ["EDITOR", "VISUAL", "PAGER", "SUDO_EDITOR", "RSYNC_RSH"],
            VariableRole.Command,
            "git, sudo, rsync, less and other programs run as a program or a command line of their own"),
        new(["SSH_ASKPASS", "SUDO_ASKPASS"], VariableRole.Program, "names the program ssh or sudo runs to ask for a password"),
        new(["LESSOPEN", "LESSCLOSE", "RSYNC_CONNECT_PROG"], VariableRole.Code, "less or rsync runs as a command line, a file's or a host's name put in it"),

        // make's: options and variables it reads as its own, expanded first; makefiles it reads before its own.
        new(["MAKEFLAGS", "GNUMAKEFLAGS"], new VariableOptions("make") { Dashless = true }, "make reads as options and variables of its own, expanded first")
        {
            Expanded = true,
        },
        new(["MAKEFILES"], VariableRole.Files, "names makefiles make reads before its own, expanded first") { Expanded = true },

        // The shell a program runs its own command lines through.
        new(["SHELL", "COMSPEC", "MAKESHELL", "RUBYSHELL", "npm_config_script_shell"], VariableRole.Shell, "names the shell a program runs its own command lines through"),

        // The shells': a file run as one starts, expanded first; functions bash defines as it starts; zsh's startup files;
        // the options bash turns on as it starts; what bash or zsh expands where it shows it, or runs as a command of its own.
        new(["BASH_ENV", "ENV"], VariableRole.Files, "names a file a shell runs as it starts, expanded first") { Expanded = true },
        new(["BASH_FUNC_*"], VariableRole.Code, "bash defines as a function as it starts"),
        new(["ZDOTDIR"], VariableRole.Files, "names where zsh finds the files it runs as it starts"),
        new(["BASH_LOADABLES_PATH", "FPATH"], VariableRole.Files, "names where bash finds the builtins it loads, or zsh the functions it loads"),
        new(
            ["SHELLOPTS"],
            new VariableSettings(setting => setting is "keyword" or "xtrace") { Parted = ':' },
            "bash turns on as options of its own as it starts, keyword among them placing each assignment among a command's words in its environment and xtrace printing PS4 expanded"),
        new(
            ["BASHOPTS"],
            new VariableSettings(setting => setting == "extdebug") { Parted = ':' },
            "bash turns on as options of its own as it starts, extdebug among them running the debugger's profile"),
        new(
            ["PS0", "PS1", "PS2", "PS3", "PS4", "PROMPT", "PROMPT2", "PROMPT3", "PROMPT4", "RPS1", "RPS2", "RPROMPT", "RPROMPT2", "SPROMPT", "PROMPT_EOL_MARK", "MAILPATH"],
            VariableRole.Text,
            "a shell expands where it shows it - a prompt, the mark a trace prints, a mail message")
        {
            Escaped = true,
        },
        new(["PROMPT_COMMAND"], VariableRole.Code, "bash runs as a command line before each prompt it shows"),
        new(["FCEDIT", "NULLCMD", "READNULLCMD"], VariableRole.Command, "a shell runs as a command of its own - fc's editor, or what reads a redirection that names no command"),

        // node's and npm's.
        new(["NODE_OPTIONS", "npm_config_node_options"], new VariableOptions("node"), "node reads as options of its own"),
        new(
            ["NODE_PATH", "NODE_REPL_EXTERNAL_MODULE", "NODE_COMPILE_CACHE", "npm_config_userconfig", "npm_config_globalconfig"],
            VariableRole.Files,
            "names where node or npm finds modules, their compiled code or settings it reads"),
        new(["OPENSSL_CONF"], VariableRole.Files, "names a configuration node and other programs read as they start, which may load libraries"),

        // perl's.
        new(["PERL5OPT"], new VariableOptions("perl"), "perl reads as options of its own"),
        new(["PERL5LIB", "PERLLIB"], VariableRole.Files, "names where perl finds the modules it loads"),
        new(["PERL5DB"], VariableRole.Code, "perl runs as its debugger's code"),
        new(["PERL5SHELL"], VariableRole.Command, "perl runs as its shell, its words parted at blanks, each command line after them"),
        new(
            ["PERL_USE_UNSAFE_INC"],
            new VariableSettings(setting => setting == "1"),
            "perl reads as leave to load modules from the current directory, where it is 1"),

        // python's.
        new(
            ["PYTHONSTARTUP", "PYTHONPATH", "PYTHONHOME", "PYTHONUSERBASE", "PYTHONPYCACHEPREFIX", "PYTHONPLATLIBDIR"],
            VariableRole.Files,
            "names where python finds the modules it imports or their compiled code, or a file it runs as it starts"),
        new(["PYTHONBREAKPOINT", "PYTHON_PRESITE"], VariableRole.Code, "python imports and runs as code of its own"),
        new(
            ["PYTHONWARNINGS"],
            new VariableSettings(setting => setting.Split(':') is { Length: >= 3 } fields && fields[2].Contains('.', StringComparison.Ordinal)) { Parted = ',' },
            "python reads as its -W filters, one whose category a module's name holds importing that module"),

        // ruby's.
        new(["RUBYOPT"], new VariableOptions("ruby"), "ruby reads as options of its own"),
        new(["RUBYLIB", "RUBYPATH"], VariableRole.Files, "names where ruby finds the libraries it loads or the programs it runs"),
        new(
            ["RUBY_CRASH_REPORT"],
            new VariableSettings(setting => setting.StartsWith('|')),
            "ruby writes a crash report to, or runs as a command line where it begins with '|'"),

        // The dynamic linkers': libraries every program loads, and where it finds them.
        new(
            ["LD_PRELOAD", "LD_AUDIT", "LD_LIBRARY_PATH", "DYLD_INSERT_LIBRARIES", "DYLD_LIBRARY_PATH", "DYLD_FRAMEWORK_PATH", "DYLD_FALLBACK_LIBRARY_PATH",
             "DYLD_FALLBACK_FRAMEWORK_PATH"],
            VariableRole.Files,
            "names libraries every program loads, or where it finds them"),

        // glibc's: where its iconv finds the conversion modules it loads, libraries (iconvconfig(8)), and where it finds the
        // locale data a program reads as it sets its locale (locale(7)).
        new(["GCONV_PATH"], VariableRole.Files, "names where glibc's iconv finds the conversion modules it loads, libraries"),
        new(["LOCPATH"], VariableRole.Files, "names where glibc finds the locale data a program reads as it sets its locale"),

        // .NET's, PowerShell's, java's, tar's, go's, cargo's, rg's.
        new(["DOTNET_STARTUP_HOOKS", "DOTNET_ADDITIONAL_DEPS", "DOTNET_ROOT*", "CORECLR_PROFILER_PATH*"], VariableRole.Files, "names assemblies, libraries or a runtime a .NET program loads"),
        new(["PSModulePath"], VariableRole.Files, "names where PowerShell finds the modules it loads"),
        new(["JAVA_TOOL_OPTIONS", "JDK_JAVA_OPTIONS", "_JAVA_OPTIONS"], new VariableOptions("java"), "java reads as options of its own"),
        new(["TAR_OPTIONS"], new VariableOptions("tar"), "tar reads as options of its own"),
        new(["GOFLAGS"], new VariableOptions("go"), "go reads as options of its own"),
        new(
            ["RUSTC_WRAPPER", "RUSTC_WORKSPACE_WRAPPER", "RUSTC", "RUSTDOC", "CARGO_BUILD_RUSTC_WRAPPER", "CARGO_BUILD_RUSTC", "CARGO_TARGET_*_LINKER"],
            VariableRole.Program,
            "names a program cargo runs - a compiler, its wrapper or a linker"),
        new(["CARGO_TARGET_*_RUNNER"], VariableRole.Command, "cargo runs as the runner of what it builds, its words parted at blanks"),
        new(["RIPGREP_CONFIG_PATH"], VariableRole.Files, "names a file rg reads options of its own from"),

        // Windows': which files it runs as programs, by their ends.
        new(["PATHEXT"], VariableRole.Code, "chooses which files Windows runs as programs, by their ends"),
    ];

    /// <summary>The characters a variable's name is spelt with where a word of a wrapper's whose words the table does not read may assign one (<see cref="AssignedIn"/>).</summary>
    private static readonly System.Buffers.SearchValues<char> NameCharacters = System.Buffers.SearchValues.Create(
        "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789_%()");

    /// <summary>The row of the variable <paramref name="name"/>, in any case; none where the table holds none.</summary>
    /// <param name="name">The variable's name.</param>
    internal static VariableRow? RowOf(string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        return name.Length == 0 ? null : Rows.FirstOrDefault(row => row.Names.Any(each => Matches(each, name)));
    }

    /// <summary>
    /// Whether <paramref name="value"/>, given the variable <paramref name="row"/> holds, hands what reads it code, as its
    /// program reads it, said as what follows the row's <see cref="VariableRow.Said"/>: empty, or why. None where it hands
    /// none - an empty value, which sets nothing that runs, among them:
    /// <list type="bullet">
    /// <item>a value its program expands first (<see cref="VariableRow.Expanded"/>: make's, bash's) holding a <c>$</c> or a
    /// backquote - or a backslash, where it decodes escapes first (<see cref="VariableRow.Escaped"/>: a prompt's
    /// <c>\nnn</c>) - whose expansion runs what it names;</item>
    /// <item><see cref="VariableRole.Code"/>: any;</item>
    /// <item><see cref="VariableRole.Text"/>: none past its expansion;</item>
    /// <item><see cref="VariableRole.Settings"/>: the first of its settings - each part between its
    /// <see cref="VariableSettings.Parted"/> character, white space around it taken off, or the value whole - that runs code
    /// (<see cref="VariableSettings.RunsCode"/>: bash's <c>xtrace</c>, git's <c>ext</c>), named;</item>
    /// <item><see cref="VariableRole.Command"/>: one a shell may read otherwise than written (<see cref="PlainWords.Of"/>),
    /// or a command line of plain words whose program the table of programs holds as a wrapper, or one a word of which hands
    /// it code (<see cref="ProgramTable.HandsCode"/>);</item>
    /// <item><see cref="VariableRole.Program"/>: the value whole a program whose row of the table of programs is a wrapper's,
    /// or one its name alone hands code (ssh, vim);</item>
    /// <item><see cref="VariableRole.Shell"/>: any but one word - no blank, no quote - the shell's name or path;</item>
    /// <item><see cref="VariableRole.Options"/>: one holding a quote or a backslash, whose quoting is not read here, or
    /// whose words - make's first word given its <c>-</c> where it has none (<see cref="VariableOptions.Dashless"/>) - hand its
    /// program code by that program's row (<see cref="VariableOptions.Program"/>);</item>
    /// <item><see cref="VariableRole.Files"/>: none - it names places, which are read as places.</item>
    /// </list>
    /// An assignment read inside the value, as make's <c>--</c> definitions or env's pairs are, hands code where it assigns
    /// any variable this table holds: one level of reading, so linear in the value.
    /// </summary>
    /// <param name="row">The variable's row.</param>
    /// <param name="value">What it is given; none where it is unset.</param>
    internal static string? Hands(VariableRow row, string? value)
    {
        ArgumentNullException.ThrowIfNull(row);

        if (string.IsNullOrEmpty(value))
        {
            return null;
        }

        if (row.Expanded && (row.Escaped ? value.AsSpan().IndexOfAny('$', '`', '\\') : value.AsSpan().IndexOfAny('$', '`')) >= 0)
        {
            return ", which it expands";
        }

        switch (row)
        {
            case { Role: VariableRole.Code }:
                return string.Empty;

            case { Role: VariableRole.Files or VariableRole.Text }:
                return null;

            case { Settings: { } settings }:
                foreach (var setting in settings.Parted is { } parted ? value.Split(parted) : [value])
                {
                    Work.Step();

                    if (setting.Trim() is { Length: > 0 } read && settings.RunsCode(read))
                    {
                        return $", setting '{read}'";
                    }
                }

                return null;

            case { Role: VariableRole.Shell }:
                return value.AsSpan().IndexOfAny(" \t\n\r\"'") < 0 ? null : string.Empty;

            case { Role: VariableRole.Program }:
                return ProgramTable.RowOf(value) is { } named && (named.Role == ProgramRole.Wrapper || Read(named, [value]))
                    ? $", naming {ProgramTable.Name(value)}"
                    : null;

            case { Options: { } given }:
                if (value.AsSpan().IndexOfAny('"', '\'', '\\') >= 0)
                {
                    return ", whose quoting this does not read";
                }

                var options = value.Split([' ', '\t', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries);

                if (options.Length == 0)
                {
                    return null;
                }

                if (given.Dashless && !options[0].StartsWith('-') && !options[0].Contains('=', StringComparison.Ordinal))
                {
                    options[0] = "-" + options[0];
                }

                return ProgramTable.RowOf(given.Program) is { } reader && Read(reader, [given.Program, .. options])
                    ? $", one of whose options hands {given.Program} code"
                    : null;

            // A command line: the one role left.
            default:
                if (PlainWords.Of(value) is not { } words)
                {
                    return ", whose quoting this does not read";
                }

                return ProgramTable.RowOf(words[0]) is not { } program ? null
                    : program.Role == ProgramRole.Wrapper || Read(program, words) ? $", a command line {ProgramTable.Name(words[0])} reads"
                    : null;
        }
    }

    /// <summary>
    /// Whether the variable <paramref name="name"/>, given <paramref name="value"/> by a command's own words - env's or
    /// sudo's <c>NAME=value</c>, make's assignment - hands what reads it code (<see cref="Hands(VariableRow, string?)"/>);
    /// by its name alone where <paramref name="byName"/> says so - any variable this table holds - as the words of a
    /// variable's own value are read (<see cref="Read"/>), one level deep.
    /// </summary>
    /// <param name="name">The variable's name.</param>
    /// <param name="value">What it is given.</param>
    /// <param name="byName">Whether it hands code by its name alone, its value unread.</param>
    internal static bool Assigned(string name, string value, bool byName)
        => RowOf(name) is { } row && (byName || Hands(row, value) is not null);

    /// <summary>
    /// The first of <paramref name="assigned"/> - a command's own variables, by name - whose value hands what reads it code
    /// (<see cref="Hands(VariableRow, string?)"/>), in the order of their names, with its row and why; none where none does.
    /// </summary>
    /// <param name="assigned">The variables a command's own configuration gives it.</param>
    internal static (string Name, VariableRow Row, string Why)? Handing(IEnumerable<KeyValuePair<string, string?>> assigned)
    {
        ArgumentNullException.ThrowIfNull(assigned);

        foreach (var (name, value) in assigned.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            Work.Step();

            if (RowOf(name) is { } row && Hands(row, value) is { } why)
            {
                return (name, row, why);
            }
        }

        return null;
    }

    /// <summary>
    /// The variable a wrapper whose own words the table of programs does not read may give its command by
    /// <paramref name="word"/> - read in any of its places, as that wrapper's words are - with its row: a variable's name
    /// and an <c>=</c>, at the start of the word or after an option's own <c>=</c> (<c>NAME=value</c>,
    /// <c>--setenv=NAME=value</c>), the name read as the end of the text before that <c>=</c> (<c>-eNAME=value</c>), whose
    /// value, the rest of the word, hands what reads it code (<see cref="Hands(VariableRow, string?)"/>); or the word a
    /// variable's name whole and <paramref name="next"/>, the word after it, its value (<c>--setenv NAME value</c>). None
    /// where none does. A word assigns one variable at most, at one of those places, each read against the table's fixed
    /// count of names: linear in the word.
    /// </summary>
    /// <param name="word">The wrapper's word.</param>
    /// <param name="next">The word after it; none past the last.</param>
    internal static (string Name, VariableRow Row)? AssignedIn(string word, string? next)
    {
        ArgumentNullException.ThrowIfNull(word);

        if (next is not null && RowOf(word) is { } named && Hands(named, next) is not null)
        {
            return (word, named);
        }

        foreach (var (before, value) in Assignments(word))
        {
            var text = before[(before.AsSpan().LastIndexOfAnyExcept(NameCharacters) + 1)..];

            foreach (var row in Rows)
            {
                foreach (var name in row.Names)
                {
                    Work.Step();

                    if (Ends(name, text) is { } assigned && Hands(row, value) is not null)
                    {
                        return (assigned, row);
                    }
                }
            }
        }

        return null;
    }

    /// <summary>
    /// Whether a wrapper whose own words the table of programs does not read may give its command a PATH of its own by
    /// <paramref name="word"/>, in any of the places one assigns a variable in (<see cref="AssignedIn"/>): the PATH's name and
    /// an <c>=</c> at the start of the word, after an option's own <c>=</c> or glued to a short option (<c>PATH=value</c>,
    /// <c>--setenv=PATH=value</c>, <c>-ePATH=value</c>); or the word that name whole and <paramref name="next"/> its value
    /// (<c>--setenv PATH value</c>) - never an option of its own by that name (<c>--path=value</c>), nor a variable whose
    /// name only ends so (<c>GOPATH</c>). Its name compared as <paramref name="names"/> compares one: linear in the word.
    /// </summary>
    /// <param name="word">The wrapper's word.</param>
    /// <param name="next">The word after it; none past the last.</param>
    /// <param name="names">How the command's system compares a variable's name (<see cref="EnvironmentVariables.NamesOn(PlatformId)"/>).</param>
    internal static bool GivesPath(string word, string? next, StringComparison names)
    {
        ArgumentNullException.ThrowIfNull(word);

        if (next is not null && word.Equals(ProcessRunner.PathVariable, names))
        {
            return true;
        }

        return Assignments(word).Any(each => each.Before.Equals(ProcessRunner.PathVariable, names)
            || (each.Before.Length == ProcessRunner.PathVariable.Length + 2 && each.Before[0] == '-' && each.Before[1] != '-' && each.Before.EndsWith(ProcessRunner.PathVariable, names)));
    }

    /// <summary>
    /// Each place a wrapper's word whose words the table of programs does not read may assign a variable in: what stands
    /// before its first <c>=</c>, and between it and the next - after an option's own - each with the rest of the word, the
    /// value it would give. The one reading of those places (<see cref="AssignedIn"/>, <see cref="GivesPath"/>): at most two,
    /// linear in the word.
    /// </summary>
    private static IEnumerable<(string Before, string Value)> Assignments(string word)
    {
        var from = 0;
        var equals = word.IndexOf('=', StringComparison.Ordinal);

        for (var place = 0; place < 2 && equals >= 0; place++, from = equals + 1, equals = word.IndexOf('=', from))
        {
            yield return (word[from..equals], word[(equals + 1)..]);
        }
    }

    /// <summary>
    /// The words <paramref name="words"/> - a program's name and its words, given in a variable's value - read by its row,
    /// an assignment among them by its name alone (<see cref="ProgramTable.HandsCodeByName"/>, <see cref="Assigned"/>), so a
    /// value is read one level deep: whether one hands it code.
    /// </summary>
    private static bool Read(ProgramRow row, IReadOnlyList<string> words) => ProgramTable.HandsCodeByName(row, words) is not null;

    /// <summary>Whether <paramref name="name"/> is the row's name <paramref name="spelt"/>, in any case, a <c>*</c> in it standing for any text there.</summary>
    private static bool Matches(string spelt, string name)
    {
        var star = spelt.IndexOf('*', StringComparison.Ordinal);

        return star < 0
            ? name.Equals(spelt, EnvironmentVariables.ConfiguredComparison)
            : name.Length >= spelt.Length - 1
                && name.StartsWith(spelt.AsSpan(0, star), EnvironmentVariables.ConfiguredComparison)
                && name.EndsWith(spelt.AsSpan(star + 1), EnvironmentVariables.ConfiguredComparison);
    }

    /// <summary>
    /// The variable <paramref name="spelt"/>, a row's name, names at the end of <paramref name="text"/>, as an unread
    /// wrapper's word may hold it after an option glued before it: its name, in any case, ending the text, a <c>*</c> in it
    /// standing for any text there; none where it does not end it.
    /// </summary>
    private static string? Ends(string spelt, string text)
    {
        var star = spelt.IndexOf('*', StringComparison.Ordinal);

        if (star < 0)
        {
            return text.EndsWith(spelt, EnvironmentVariables.ConfiguredComparison) ? text[^spelt.Length..] : null;
        }

        var head = spelt.AsSpan(0, star);
        var tail = spelt.AsSpan(star + 1);

        if (!text.AsSpan().EndsWith(tail, EnvironmentVariables.ConfiguredComparison))
        {
            return null;
        }

        var at = text.AsSpan(0, text.Length - tail.Length).IndexOf(head, EnvironmentVariables.ConfiguredComparison);

        return at < 0 ? null : text[at..];
    }
}

/// <summary>How the program that reads a variable of the table of variables that choose what runs reads its value (<see cref="ProgramVariables"/>).</summary>
internal enum VariableRole
{
    /// <summary>As code, or settings of its own any of which may run a command: git's <c>GIT_CONFIG_KEY_0</c>, bash's <c>BASH_FUNC_*</c>, <c>PROMPT_COMMAND</c>.</summary>
    Code,

    /// <summary>As a command line it runs, through a shell or parted at blanks: <c>GIT_SSH_COMMAND</c>, <c>EDITOR</c>, <c>PERL5SHELL</c>.</summary>
    Command,

    /// <summary>As the path of a program it runs, whole, with no shell: <c>GIT_SSH</c>, <c>SSH_ASKPASS</c>, <c>RUSTC_WRAPPER</c>.</summary>
    Program,

    /// <summary>As the shell it runs its own command lines through: <c>SHELL</c>, <c>COMSPEC</c>.</summary>
    Shell,

    /// <summary>As options of its own, read by its program's row (<see cref="VariableOptions.Program"/>): <c>NODE_OPTIONS</c>, <c>MAKEFLAGS</c>.</summary>
    Options,

    /// <summary>As files or directories it loads code from - places: <c>PYTHONPATH</c>, <c>LD_PRELOAD</c>, <c>BASH_ENV</c>.</summary>
    Files,

    /// <summary>As text it expands where it shows it, code only where its expansion runs what it names (<see cref="VariableRow.Expanded"/>): a shell's <c>PS4</c>, <c>PS1</c>.</summary>
    Text,

    /// <summary>
    /// As settings of its own, some of which run code (<see cref="VariableSettings.RunsCode"/>), parted by one character
    /// where it holds several (<see cref="VariableSettings.Parted"/>): bash's <c>SHELLOPTS</c>, git's <c>GIT_ALLOW_PROTOCOL</c>,
    /// python's <c>PYTHONWARNINGS</c>.
    /// </summary>
    Settings,
}

/// <summary>
/// A row of the table of variables that choose what runs (<see cref="ProgramVariables"/>): a role that asks nothing more of
/// it, or one whose reading needs what it holds - the program whose options it is (<see cref="VariableOptions"/>), which of
/// its settings run code (<see cref="VariableSettings"/>) - each built by its own constructor, so no row holds a role
/// without what its reading needs.
/// </summary>
internal sealed record VariableRow
{
    /// <summary>A row its program reads by <paramref name="role"/>, which asks nothing more of it.</summary>
    /// <param name="names">The names its programs read it under, in any case; a <c>*</c> stands for any text there.</param>
    /// <param name="role">
    /// How its program reads its value: never <see cref="VariableRole.Options"/> or <see cref="VariableRole.Settings"/>, whose
    /// rows hold what their reading needs (the constructors taking it).
    /// </param>
    /// <param name="said">What its program does with its value, as a refusal says it after "which".</param>
    public VariableRow(IReadOnlyList<string> names, VariableRole role, string said)
    {
        if (role is VariableRole.Options or VariableRole.Settings)
        {
            throw new ArgumentOutOfRangeException(nameof(role), role, "a row of options names their program, and one of settings tells which of them run code: each by its own constructor");
        }

        (Names, Role, Said) = (names, role, said);
    }

    /// <summary>A row of options of <paramref name="options"/>' program's own (<see cref="VariableRole.Options"/>).</summary>
    /// <param name="names">The names its programs read it under, in any case; a <c>*</c> stands for any text there.</param>
    /// <param name="options">The program whose options it is, and how it reads them.</param>
    /// <param name="said">What its program does with its value, as a refusal says it after "which".</param>
    public VariableRow(IReadOnlyList<string> names, VariableOptions options, string said)
        => (Names, Role, Options, Said) = (names, VariableRole.Options, options, said);

    /// <summary>A row of settings of its program's own, some of which run code (<see cref="VariableRole.Settings"/>).</summary>
    /// <param name="names">The names its programs read it under, in any case; a <c>*</c> stands for any text there.</param>
    /// <param name="settings">Which of its settings run code, and what parts them.</param>
    /// <param name="said">What its program does with its value, as a refusal says it after "which".</param>
    public VariableRow(IReadOnlyList<string> names, VariableSettings settings, string said)
        => (Names, Role, Settings, Said) = (names, VariableRole.Settings, settings, said);

    /// <summary>The names its programs read it under, in any case; a <c>*</c> stands for any text there.</summary>
    public IReadOnlyList<string> Names { get; }

    /// <summary>How its program reads its value.</summary>
    public VariableRole Role { get; }

    /// <summary>What its program does with its value, as a refusal says it after "which".</summary>
    public string Said { get; }

    /// <summary>The program whose options an <see cref="VariableRole.Options"/> row's value is, and how it reads them; none for any other.</summary>
    public VariableOptions? Options { get; }

    /// <summary>Which settings of a <see cref="VariableRole.Settings"/> row's value run code; none for any other.</summary>
    public VariableSettings? Settings { get; }

    /// <summary>
    /// Whether its program expands its value before it reads it - make's variables and functions, bash's parameters and
    /// command substitution - so a <c>$</c> or a backquote in it runs what it names; so does every program that decodes
    /// its value's escapes (<see cref="Escaped"/>), which it decodes only to expand it.
    /// </summary>
    public bool Expanded { get => field || Escaped; init; }

    /// <summary>
    /// Whether its program decodes backslash escapes in its value before it expands it - a prompt's <c>\nnn</c>, any
    /// character - so a backslash may make a <c>$</c> or a backquote too; a value so decoded is expanded
    /// (<see cref="Expanded"/>).
    /// </summary>
    public bool Escaped { get; init; }
}

/// <summary>The program whose options a <see cref="VariableRole.Options"/> row's value is (<see cref="VariableRow.Options"/>).</summary>
/// <param name="Program">The program, read by its row of the table of programs (<see cref="ProgramTable.RowOf"/>).</param>
internal sealed record VariableOptions(string Program)
{
    /// <summary>Whether its program reads its first word as options where no <c>-</c> begins it and it holds no <c>=</c>: make's <c>MAKEFLAGS=e</c> as <c>-e</c>.</summary>
    public bool Dashless { get; init; }
}

/// <summary>Which settings of a <see cref="VariableRole.Settings"/> row's value run code (<see cref="VariableRow.Settings"/>).</summary>
/// <param name="RunsCode">Whether a setting, white space around it taken off, runs code, by its program's docs.</param>
internal sealed record VariableSettings(Func<string, bool> RunsCode)
{
    /// <summary>The character its value is parted into settings by (bash's <c>:</c>, python's <c>,</c>); none where the value whole is one setting.</summary>
    public char? Parted { get; init; }
}
