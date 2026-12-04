namespace DssHarness.Core.Agents.Policy;

public static partial class CommandAnalysis
{
    /// <summary>
    /// A shell's own grammar of the words before its script, as its manual and its source read them: which of its letters
    /// take no value, which take one, and its long options - so no option is read as the script, nor the script as an
    /// option's value. An option the grammar does not hold is never guessed at (<see cref="ShellOptionsRead"/>).
    /// </summary>
    /// <param name="Flags">The letters of its short options that take no value, given after '-' or '+', alone or in a cluster.</param>
    /// <param name="Valued">
    /// The letters of its short options that take a value: the next word, each such letter of a cluster in its turn - or,
    /// where <paramref name="Glued"/> says so, the rest of its word where any follows it.
    /// </param>
    /// <param name="Long">Its long options that take no value, each after <c>--</c> - and after one '-' too where <paramref name="SingleDash"/> says so.</param>
    /// <param name="LongValued">Its long options that take the next word as their value.</param>
    /// <param name="LongFiles">Which of <paramref name="LongValued"/> name a script file the shell runs as it starts.</param>
    /// <param name="Glued">Whether a valued letter takes the rest of its word as its value, as getopt reads it (zsh, the ksh family, yash).</param>
    /// <param name="SingleDash">Whether a long option may be given after one '-' before any short option, as bash reads it (<c>-login</c>, <c>-init-file x</c>).</param>
    /// <param name="AnyLong">
    /// Whether every other long option names an option of the shell's own that takes no value - one it does not know stopping
    /// it before it runs anything - as zsh reads <c>--name</c> and <c>+-name</c>.
    /// </param>
    /// <param name="Ending">A letter that ends the options after its own word (csh's <c>-b</c>), or none.</param>
    /// <param name="History">Whether the shell, interactive, replaces a word that begins with '!' by one of an earlier command's before it runs it.</param>
    /// <param name="ChangesWhatRuns">The letters that turn on its options that change what a command's words run (<see cref="OptionsChangingWhatRuns"/>).</param>
    /// <param name="Informing">Its long options that print what it is and run nothing (a help, a version); <c>--help</c> and <c>--version</c> where none are given.</param>
    /// <param name="Posix">Whether its scripts are written in a POSIX shell's grammar, which this reads; csh's are not.</param>
    private sealed record ShellGrammar(
        string Flags,
        string Valued,
        string[] Long,
        string[] LongValued,
        string[]? LongFiles = null,
        bool Glued = false,
        bool SingleDash = false,
        bool AnyLong = false,
        char Ending = '\0',
        bool History = false,
        string ChangesWhatRuns = "",
        string[]? Informing = null,
        bool Posix = true);

    /// <summary>
    /// bash's grammar (bash 5.3's manual, INVOCATION, and its <c>shell.c</c>): <c>set</c>'s letters with <c>-i</c>,
    /// <c>-l</c>, <c>-r</c>, <c>-s</c> and <c>-D</c>; <c>-o</c> and <c>-O</c> each take the next word, the letters after
    /// them in a cluster read on as letters; its long options matched whole, with <c>--</c> or one '-', before its short ones.
    /// </summary>
    private static readonly ShellGrammar BashGrammar = new(
        "abefhkmnptuvxBCDEHPTilrs",
        "oO",
        ["debug", "debugger", "dump-po-strings", "dump-strings", "login", "noediting", "noprofile", "norc", "posix", "pretty-print", "restricted", "verbose"],
        ["init-file", "rcfile"],
        LongFiles: ["init-file", "rcfile"],
        SingleDash: true,
        History: true,
        ChangesWhatRuns: "kH");

    /// <summary>
    /// dash's grammar (dash(1), and <c>options.c</c>): its letters, <c>-l</c> among them; <c>-o</c> takes the next word; no
    /// long option.
    /// </summary>
    private static readonly ShellGrammar DashGrammar = new("abCefnuvxIimVEpls", "o", [], []);

    /// <summary>
    /// The ksh family's (ksh93's ksh(1); mksh's mksh(1), whose <c>-T</c> names a terminal; pdksh's, OpenBSD ksh's and
    /// posh's): getopt's reading, a valued letter's value glued or the next word; ksh93's <c>-R</c> names a file it
    /// writes. A long option, which ksh93 alone reads, is refused, but its help.
    /// </summary>
    private static readonly ShellGrammar KshGrammar = new(
        "abCefGhkmnprstuvxBHDEilP", "oR", [], [], Glued: true, ChangesWhatRuns: "kH", Informing: ["help", "version", "man"]);

    /// <inheritdoc cref="KshGrammar"/>
    private static readonly ShellGrammar MkshGrammar = new("abCefhiklmnprsuvxXU", "oT", [], [], Glued: true, ChangesWhatRuns: "k");

    /// <inheritdoc cref="KshGrammar"/>
    private static readonly ShellGrammar PdkshGrammar = new("abCefhiklmnprsuvxX", "o", [], [], Glued: true, ChangesWhatRuns: "k");

    /// <summary>
    /// zsh's grammar (zsh(1), INVOCATION; zshoptions(1), SINGLE LETTER OPTIONS; and <c>init.c</c>'s <c>parseopts</c>): the
    /// digits and the letters of its default set; <c>-o</c> takes the rest of its word or the next; <c>--emulate</c> the
    /// next word; every other <c>--name</c> or <c>+-name</c> an option's name, which takes none. Its <c>-b</c>, which ends
    /// the options in zsh's own letters and is NOTIFY in sh's and ksh's (<c>--emulate sh</c>), is read as a letter that
    /// takes nothing, so the words after it are read as options either way.
    /// </summary>
    private static readonly ShellGrammar ZshGrammar = new(
        "0123456789BCDEFGHIJKLMNOPQRSTUVWXYZabdefghiklmnprstuvwxy",
        "o",
        [],
        ["emulate"],
        Glued: true,
        AnyLong: true,
        History: true);

    /// <summary>
    /// yash's grammar (yash(1), Invocation): getopt's reading of its letters; its rc and profile files by their long options.
    /// </summary>
    private static readonly ShellGrammar YashGrammar = new(
        "abCefhilmnsuvx",
        "o",
        ["interactive", "login", "noprofile", "norcfile", "posixly-correct", "verbose", "xtrace"],
        ["profile", "rcfile"],
        LongFiles: ["profile", "rcfile"],
        Glued: true);

    /// <summary>
    /// csh's and tcsh's grammar (csh(1), tcsh(1)): their letters, read so a help, a version or a csh that runs no script is
    /// told; <c>-b</c> ends the options; tcsh's <c>-D</c>, which sets a variable, is refused. Their scripts are no POSIX
    /// shell's - csh's own quoting, its <c>!</c> history read in a script too, its <c>if (...) then</c>, <c>foreach</c>,
    /// <c>setenv</c> and aliases - and are never read as one: a csh that runs a script is refused (<see cref="ShellScripts"/>).
    /// </summary>
    private static readonly ShellGrammar CshGrammar = new(
        "bdefFilmnqstvVxX", string.Empty, [], [], Ending: 'b', History: true, Posix: false);

    /// <summary>
    /// The grammar of the options each of <see cref="Shells"/> reads. <c>sh</c> is read as each of the shells it is where the
    /// harness runs - bash, dash and busybox's ash - at once: the letters any of them reads, the values each takes, bash's
    /// long options and ash's <c>--login</c>; a letter one of them does not know stops that one before it runs anything.
    /// </summary>
    private static readonly Dictionary<string, ShellGrammar> ShellGrammars = new(StringComparer.OrdinalIgnoreCase)
    {
        ["bash"] = BashGrammar,
        ["rbash"] = BashGrammar,
        ["bash-static"] = BashGrammar,
        ["sh"] = BashGrammar with { Flags = BashGrammar.Flags + "IV" },
        ["dash"] = DashGrammar,
        ["ash"] = DashGrammar with { Long = ["login"] },
        ["hush"] = DashGrammar,
        ["ksh"] = KshGrammar,
        ["ksh93"] = KshGrammar,
        ["rksh"] = KshGrammar,
        ["mksh"] = MkshGrammar,
        ["lksh"] = MkshGrammar,
        ["mksh-static"] = MkshGrammar,
        ["pdksh"] = PdkshGrammar,
        ["oksh"] = PdkshGrammar,
        ["posh"] = PdkshGrammar,
        ["zsh"] = ZshGrammar,
        ["rzsh"] = ZshGrammar,
        ["zsh-static"] = ZshGrammar,
        ["yash"] = YashGrammar,
        ["csh"] = CshGrammar,
        ["tcsh"] = CshGrammar,
    };

    /// <summary>
    /// The answer for a shell whose grammar is no POSIX shell's - csh's and tcsh's, fish's - that runs a script: a command
    /// line, a file, its input. Refused where the words are a command's own, each place its words hand it a script named
    /// with the refusal (<see cref="GrammarUnreadException"/>), so what a command hands on is told even where what the script
    /// runs is not; none read where they are another program's data. One answer for both readers
    /// (<see cref="ShellScripts"/>, <see cref="FishScripts"/>): a reading of part of such a grammar is a way past it, so none
    /// is made.
    /// </summary>
    /// <param name="name">The shell's name, as <see cref="Name"/> reads it.</param>
    /// <param name="grammar">The grammar it runs its script by, as the refusal names it.</param>
    /// <param name="program">Whether the words are a command's own, its program first.</param>
    /// <param name="places">
    /// Each word that hands it its script: a command line and the words after it, which the script may run, each a script;
    /// a script file, named so.
    /// </param>
    /// <exception cref="NotSupportedException">The words are a command's own.</exception>
    private static IReadOnlyList<string>? UnreadGrammar(string name, string grammar, bool program, IReadOnlyList<HandedRun> places)
        => program
            ? throw new GrammarUnreadException($"'{name}' runs its script by {grammar}'s own grammar, which is no POSIX shell's and which this does not read", places)
            : null;

    /// <summary>
    /// A shell runs a script by a grammar this does not read (<see cref="UnreadGrammar"/>): refused for what the command
    /// runs, and read for what it hands on - each word that hands the shell its script, a place a value would be read as
    /// what runs (<see cref="Handed"/>).
    /// </summary>
    /// <param name="message">The refusal.</param>
    /// <param name="places">Each word that hands the shell its script.</param>
    private sealed class GrammarUnreadException(string message, IReadOnlyList<HandedRun> places) : NotSupportedException(message)
    {
        /// <summary>Each word that hands the shell its script: a command line and the words after it, or a script file.</summary>
        public IReadOnlyList<HandedRun> Places { get; } = places;
    }

    /// <summary>
    /// What a shell's words before its script say, read by its grammar (<see cref="ShellGrammars"/>).
    /// </summary>
    /// <param name="At">The word its script starts at: the command line where <paramref name="Command"/> says so, else its script file - none where it is past the words.</param>
    /// <param name="Command">Whether the shell runs a command line given as a word (<c>-c</c>).</param>
    /// <param name="Input">Whether it reads its script from its input (<c>-s</c>, csh's <c>-t</c>), whatever words follow.</param>
    /// <param name="Interactive">Whether it is made interactive (<c>-i</c>).</param>
    /// <param name="Files">The script files its options name, which it runs as it starts (bash's <c>--rcfile</c>).</param>
    internal sealed record ShellOptionsRead(int At, bool Command, bool Input, bool Interactive, IReadOnlyList<string> Files);

    /// <summary>
    /// The words before <paramref name="name"/>'s script read by its grammar (<see cref="ShellGrammars"/>), up to the
    /// first word that is no option, or past a <c>-</c> or <c>--</c>: null where they run nothing - a help, a version - or,
    /// where they are another program's arguments (<paramref name="program"/>), hold what the grammar does not.
    /// </summary>
    /// <exception cref="NotSupportedException">
    /// Where the words are a command's own: an option the shell's grammar does not hold, which may take the word after it
    /// as its value - so the word its script is, unknown; a value that may itself be an option, which the shells differ on
    /// taking; or an option that changes what a command's words run (<see cref="OptionsChangingWhatRuns"/>) turned on.
    /// </exception>
    internal static ShellOptionsRead? ShellOptions(string name, IReadOnlyList<string> words, bool program)
    {
        ArgumentNullException.ThrowIfNull(words);

        if (!ShellGrammars.TryGetValue(name, out var grammar))
        {
            return null;
        }

        var (command, input, interactive, letters) = (false, false, false, false);
        var files = new List<string>();
        var at = 1;

        // An option the grammar does not hold: refused where the words are a command's own, else the words read as no shell's.
        ShellOptionsRead? Unknown(string why) => program ? throw new NotSupportedException(why) : null;

        for (; at < words.Count; at++)
        {
            var word = words[at];

            if (word is "-" or "--" || (grammar.AnyLong && word == "+"))
            {
                at++;
                break;
            }

            if (word.Length < 2 || word[0] is not ('-' or '+'))
            {
                break;
            }

            // A help or a version runs nothing (ksh93's --man among them), after '--' - or after bash's one '-' while no
            // short option is read.
            var informing = grammar.Informing ?? ["help", "version"];

            if ((word.StartsWith("--", StringComparison.Ordinal) && informing.Contains(word[2..], StringComparer.Ordinal))
                || (grammar.SingleDash && !letters && word[0] == '-' && informing.Contains(word[1..], StringComparer.Ordinal)))
            {
                return null;
            }

            // A long option: after '--', after zsh's '+-', or after bash's one '-' while no short option is read - where it
            // names one of the shell's own long options whole; else, after one '-', the letters it is.
            var longName = word.StartsWith("--", StringComparison.Ordinal) || (grammar.AnyLong && word.StartsWith("+-", StringComparison.Ordinal)) ? word[2..]
                : grammar.SingleDash && !letters && word[0] == '-' && (grammar.Long.Contains(word[1..], StringComparer.Ordinal) || grammar.LongValued.Contains(word[1..], StringComparer.Ordinal)) ? word[1..]
                : null;

            if (longName is not null)
            {
                var (option, glued) = longName.Split('=', 2) is [var named, var given] && grammar.Glued ? (named, given) : (longName, (string?)null);

                if (grammar.LongValued.Contains(option, StringComparer.Ordinal))
                {
                    var value = glued ?? (at + 1 < words.Count ? words[++at] : null);

                    if (value is not null && (grammar.LongFiles?.Contains(option, StringComparer.Ordinal) ?? false))
                    {
                        files.Add(value);
                    }

                    continue;
                }

                if (glued is null && (grammar.Long.Contains(option, StringComparer.Ordinal) || (grammar.AnyLong && option.Length > 0 && option.All(each => char.IsAsciiLetterOrDigit(each) || each is '-' or '_'))))
                {
                    interactive |= option == "interactive";
                    continue;
                }

                return Unknown($"'{word}' is an option of {name}'s own this does not know, which may take the word after it as its value");
            }

            letters = true;
            var on = word[0] == '-';
            var ends = false;

            for (var letter = 1; letter < word.Length; letter++)
            {
                var each = word[letter];

                if (each == 'c')
                {
                    command = true;
                    continue;
                }

                if (grammar.Valued.Contains(each, StringComparison.Ordinal))
                {
                    string? value = null;

                    if (grammar.Glued && letter + 1 < word.Length)
                    {
                        value = word[(letter + 1)..];
                        letter = word.Length;
                    }
                    else if (at + 1 < words.Count)
                    {
                        value = words[++at];

                        // A value that is itself an option's spelling is one shells differ on taking as the value.
                        if (value.Length > 1 && value[0] is '-' or '+')
                        {
                            return Unknown($"'{word} {value}' gives {name}'s -{each} a value spelled as an option, which shells differ on taking as its value");
                        }
                    }

                    if (on && each == 'o' && value is not null && OptionsChangingWhatRuns.Contains(value, StringComparer.Ordinal))
                    {
                        return program
                            ? throw new NotSupportedException($"'{word} {value}' turns on {name}'s {value}, with which {WhatTheOptionRuns(value)}, which this does not read")
                            : null;
                    }

                    continue;
                }

                if (on && grammar.ChangesWhatRuns.Contains(each, StringComparison.Ordinal))
                {
                    var option = each == 'k' ? "keyword" : "histexpand";

                    return program
                        ? throw new NotSupportedException($"'{word}' turns on {name}'s {option}, with which {WhatTheOptionRuns(option)}, which this does not read")
                        : null;
                }

                if (!grammar.Flags.Contains(each, StringComparison.Ordinal))
                {
                    return Unknown($"'{word}' holds -{each}, an option of {name}'s own this does not know, which may take the word after it as its value");
                }

                interactive |= on && each == 'i';
                input |= on && each == 's';
                ends |= each == grammar.Ending;
            }

            if (ends)
            {
                at++;
                break;
            }
        }

        return new ShellOptionsRead(at, command, input && !command, interactive, files);
    }

    /// <summary>
    /// The scripts a shell runs with <paramref name="words"/> (<see cref="Into"/>): the command line <c>-c</c> gives it and the
    /// words after it, its script file, or its input - and each script file its options name, which it runs as it starts
    /// (<see cref="ShellOptionsRead.Files"/>), read as its script file is. Null where it runs nothing this reads. Each script
    /// file named plainly is added to <paramref name="files"/>, unseen here.
    /// </summary>
    /// <exception cref="NotSupportedException">
    /// Where the words are a command's own: what <see cref="ShellOptions"/> refuses; a csh or tcsh that runs a script, whose
    /// grammar is no POSIX shell's (<see cref="ShellGrammar.Posix"/>, <see cref="UnreadGrammar"/>); and an interactive shell whose script is a
    /// file or its input, where it replaces a word that begins with '!' by one of an earlier command's before it runs it - a
    /// command line given by <c>-c</c> is run with none so replaced.
    /// </exception>
    private static IReadOnlyList<string>? ShellScripts(string name, IReadOnlyList<string> words, IReadOnlyList<string> quoted, IReadOnlyList<ShellRedirect> redirects, bool program, bool inputGiven, List<string>? files = null)
    {
        if (ShellOptions(name, words, program) is not { } read)
        {
            return null;
        }

        // A script it reads from a file or its input - one the command is given, or a redirect gives it; with none it reads
        // nothing, and ends.
        var fromFile = !read.Command && !read.Input && read.At < words.Count;
        var fromInput = !read.Command && !fromFile && (inputGiven || redirects.Any(redirect => redirect.Descriptor == 0));

        // csh's grammar is no POSIX shell's: a script it runs - a command line, a file, its input - is never read as one.
        if ((read.Command || fromFile || fromInput) && !ShellGrammars[name].Posix)
        {
            return UnreadGrammar(
                name,
                "csh",
                program,
                read.Command ? [.. words.Skip(read.At).Select(word => new HandedRun(word))]
                    : fromFile ? [new HandedRun(words[read.At], name, $"the script '{name}' runs")]
                    : []);
        }

        if (program && read.Interactive && (fromFile || fromInput) && ShellGrammars[name].History)
        {
            throw new NotSupportedException($"'{name}' is made interactive with its script a file or its input, where it replaces a word that begins with '!' by one of an earlier command's before it runs it, which this does not read");
        }

        var started = new List<string>();

        foreach (var file in read.Files)
        {
            started.AddRange(ScriptFile(file, name, redirects, program, inputGiven: inputGiven, files: files) ?? []);
        }

        var scripts = read.Command ? (read.At < words.Count ? ScriptAndArguments(words[read.At], words.Skip(read.At + 1)) : null)
            : fromFile ? ScriptFile(words[read.At], name, redirects, program, quoted: At(quoted, read.At), inputGiven: inputGiven, files: files)
            : Input(name, redirects, program, inputGiven: inputGiven);

        return started.Count > 0 ? [.. started, .. scripts ?? []] : scripts;
    }

    /// <summary>
    /// Refuses <c>set</c> and <c>shopt -o</c> turning on an option that changes what a command's words run
    /// (<see cref="OptionsChangingWhatRuns"/>): bash's and ksh's <c>-k</c>, <c>-H</c> and <c>-o</c> with such an option's
    /// name, which the commands after it are run under, whose words this reads as the shell does without them.
    /// </summary>
    /// <exception cref="NotSupportedException">The command turns such an option on.</exception>
    private static void TurnsOnWhatRuns(IReadOnlyList<string> words)
    {
        if (words.Count < 2)
        {
            return;
        }

        var name = Name(words[0]);

        if (Is(name, "shopt"))
        {
            // shopt -o sets set's own options: -s turns each named on.
            var options = words.Skip(1).TakeWhile(word => word.StartsWith('-')).SelectMany(word => word.Skip(1)).ToHashSet();

            if (options.Contains('o') && options.Contains('s')
                && words.Skip(1).SkipWhile(word => word.StartsWith('-')).FirstOrDefault(word => OptionsChangingWhatRuns.Contains(word, StringComparer.Ordinal)) is { } turned)
            {
                throw new NotSupportedException($"'{string.Join(' ', words)}' turns on {turned}, with which {WhatTheOptionRuns(turned)}, which this does not read");
            }

            return;
        }

        if (!Is(name, "set"))
        {
            return;
        }

        // Each word of its options, '-' turning one on and '+' off, up to its first operand or a '--'.
        for (var at = 1; at < words.Count && words[at].Length > 1 && words[at][0] is '-' or '+' && words[at] != "--"; at++)
        {
            var word = words[at];

            for (var letter = 1; letter < word.Length; letter++)
            {
                var option = word[letter] switch
                {
                    'k' => "keyword",
                    'H' => "histexpand",
                    'o' when at + 1 < words.Count && OptionsChangingWhatRuns.Contains(words[at + 1], StringComparer.Ordinal) => words[at + 1],
                    _ => null,
                };

                if (option is not null && word[0] == '-')
                {
                    throw new NotSupportedException($"'{string.Join(' ', words)}' turns on {option}, with which {WhatTheOptionRuns(option)}, which this does not read");
                }

                if (word[letter] == 'o')
                {
                    at++;
                }
            }
        }
    }
}
