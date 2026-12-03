namespace DssHarness.Core.Agents.Policy;

public static partial class CommandAnalysis
{
    /// <summary>
    /// The command lines a program runs besides being run itself, each a script the shell reader reads: sed's <c>e</c>
    /// commands (<see cref="SedOf"/>), ssh's remote command - its words joined as the remote shell is handed them - and
    /// the commands its options run (<see cref="SshCommand"/>), wsl's and a distribution's own launcher's
    /// (<see cref="DistributionLauncher"/>), the job at and batch schedule, and the strings a program runs as a shell's
    /// script (<see cref="StringRunners"/>). Where it runs a command line this cannot read - sed running what it reads,
    /// ssh and wsl with no command reading one from their input, at's job read from a file or its input - it is refused,
    /// where <paramref name="program"/> says the words are a command's own.
    /// </summary>
    /// <param name="words">The program and its words.</param>
    /// <param name="quoted">How each word's characters stand to the shell, kept in step with <paramref name="words"/>.</param>
    /// <param name="redirects">The redirects the shell makes for the command the words stand in.</param>
    /// <param name="program">Whether the words are a command's own, its program first, rather than another program's arguments.</param>
    /// <param name="inputGiven">Whether the command's input is given by what stands around it (<see cref="AnalyzedCommand.InputGiven"/>).</param>
    private static IReadOnlyList<string> ScriptsItRuns(IReadOnlyList<string> words, IReadOnlyList<string> quoted, IReadOnlyList<ShellRedirect> redirects, bool program, bool inputGiven = true)
    {
        if (words.Count == 0)
        {
            return [];
        }

        var name = Name(words[0]);

        if (Is(name, "sed", "gsed"))
        {
            SedRead? read;

            try
            {
                read = SedOf(words, quoted);
            }
            catch (NotSupportedException) when (!program)
            {
                return [];
            }

            if (read is { ExecutesInput: true } && program)
            {
                throw new NotSupportedException($"'{string.Join(' ', words)}' runs as a command what it reads or what its substitution makes, which this does not read");
            }

            return read?.Executed ?? [];
        }

        if (Is(name, "ssh"))
        {
            return SshCommand(words, redirects, program, inputGiven);
        }

        if (Is(name, "wsl"))
        {
            return WslCommand(words, redirects, program, inputGiven);
        }

        if (DistributionLauncher.IsMatch(name))
        {
            return LauncherCommand(words, redirects, program, inputGiven);
        }

        if (StringsRun(words) is { Count: > 0 } strings)
        {
            return strings;
        }

        return Is(name, "at", "batch") ? AtJob(words, redirects, program) : [];
    }

    /// <summary>
    /// A program that runs a string it is given as a shell's script - <c>sh -c</c>'s, <c>cmd /c</c>'s on Windows - by an
    /// option or as each of its operands.
    /// </summary>
    /// <param name="Programs">Its names.</param>
    /// <param name="Subcommands">The subcommands that run the strings - its first word that is no option - or none where it runs them itself.</param>
    /// <param name="Letters">Its short options whose value is a script.</param>
    /// <param name="Names">Its long options whose value is a script.</param>
    /// <param name="Operands">Whether each word that is no option is a script.</param>
    /// <param name="OperandsBy">The short option that makes each word that is no option a script, where one does.</param>
    private sealed record StringRunner(string[] Programs, string[] Subcommands, string Letters, string[] Names, bool Operands, char? OperandsBy = null);

    /// <summary>
    /// The programs that run a string they are given as a shell's script, each read as the script it is: npx's and npm
    /// exec's <c>-c</c> and <c>--call</c>, each of concurrently's and hyperfine's commands - hyperfine's <c>--prepare</c>,
    /// <c>--setup</c>, <c>--cleanup</c> and <c>--conclude</c> among them - watchexec's command, nodemon's <c>--exec</c>,
    /// entr's utility with its <c>-s</c>, and cargo watch's <c>-s</c> and <c>--shell</c>.
    /// </summary>
    private static readonly StringRunner[] StringRunners =
    [
        new(["npx"], [], "c", ["call"], Operands: false),
        new(["npm"], ["exec", "x"], "c", ["call"], Operands: false),
        new(["concurrently"], [], string.Empty, ["teardown"], Operands: true),
        new(["hyperfine"], [], "psc", ["prepare", "setup", "cleanup", "conclude"], Operands: true),
        new(["watchexec"], [], string.Empty, [], Operands: true),
        new(["nodemon"], [], "x", ["exec"], Operands: false),
        new(["entr"], [], string.Empty, [], Operands: false, OperandsBy: 's'),
        new(["cargo"], ["watch"], "s", ["shell"], Operands: false),
    ];

    /// <summary>
    /// The scripts a program of <see cref="StringRunners"/> runs, each read as a POSIX shell's and as cmd's, which runs it
    /// on Windows: an option's value glued after it or the next word, and its operands where they are scripts - every
    /// word that is no option, an unknown option's value among them, for a word read as a script that runs none runs
    /// nothing more. None past a <c>--</c>, whose words are a command's own, and none for any other program.
    /// </summary>
    private static List<string> StringsRun(IReadOnlyList<string> words)
    {
        var name = Name(words[0]);

        if (StringRunners.FirstOrDefault(runner => Is(name, runner.Programs)) is not { } runner)
        {
            return [];
        }

        var at = 1;

        if (runner.Subcommands.Length > 0)
        {
            while (at < words.Count && words[at].StartsWith('-'))
            {
                at++;
            }

            if (at >= words.Count || !runner.Subcommands.Contains(words[at], StringComparer.Ordinal))
            {
                return [];
            }

            at++;
        }

        var scripts = new List<string>();
        var operands = new List<string>();
        var operandsRun = runner.Operands;

        for (; at < words.Count; at++)
        {
            var word = words[at];

            if (word == "--")
            {
                break;
            }

            if (word.StartsWith("--", StringComparison.Ordinal))
            {
                var equals = word.IndexOf('=', StringComparison.Ordinal);

                if (runner.Names.Contains(equals < 0 ? word[2..] : word[2..equals], StringComparer.Ordinal))
                {
                    if (equals >= 0)
                    {
                        scripts.Add(word[(equals + 1)..]);
                    }
                    else if (at + 1 < words.Count)
                    {
                        scripts.Add(words[++at]);
                    }
                }

                continue;
            }

            if (word.Length > 1 && word[0] == '-')
            {
                for (var letter = 1; letter < word.Length; letter++)
                {
                    operandsRun |= word[letter] == runner.OperandsBy;

                    if (runner.Letters.Contains(word[letter], StringComparison.Ordinal))
                    {
                        if (letter + 1 < word.Length)
                        {
                            scripts.Add(word[(letter + 1)..]);
                        }
                        else if (at + 1 < words.Count)
                        {
                            scripts.Add(words[++at]);
                        }

                        break;
                    }
                }

                continue;
            }

            operands.Add(word);
        }

        if (operandsRun)
        {
            scripts.AddRange(operands);
        }

        return [.. scripts.SelectMany(script => new[] { script, CmdAsPosix(script) }).Distinct(StringComparer.Ordinal)];
    }

    /// <summary>
    /// A WSL distribution's own launcher - <c>ubuntu</c>, <c>ubuntu2204.exe</c>, <c>debian</c>, <c>kali</c>,
    /// <c>opensuse-*</c>, <c>sles-*</c> and their kind - which starts the distribution's shell as wsl does.
    /// </summary>
    private static readonly System.Text.RegularExpressions.Regex DistributionLauncher = Text.LinearRegex.Compile(@"^(?:ubuntu[0-9.]*|debian|kali(?:-linux)?|opensuse[\w.-]*|sles[\w.-]*|oraclelinux[\w.]*|fedoraremix|almalinux[\w.-]*|pengwin)$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    /// <summary>
    /// The command a distribution's own launcher (<see cref="DistributionLauncher"/>) has its shell run, read as wsl's:
    /// the words after its <c>run</c> or its <c>-c</c>, joined with spaces; given none, the script its shell reads from its
    /// input, as wsl's alone (<see cref="Input"/>). None where it installs, configures or helps.
    /// </summary>
    private static IReadOnlyList<string> LauncherCommand(IReadOnlyList<string> words, IReadOnlyList<ShellRedirect> redirects, bool program, bool inputGiven)
        => words.Count == 1 || (words[1] is "run" or "-c" && words.Count == 2) ? Input("wsl", redirects, program, inputGiven: inputGiven) ?? []
            : words[1] is "run" or "-c" ? [string.Join(' ', words.Skip(2))]
            : [];

    /// <summary>ssh's short options that take a value: the rest of their cluster, or the next word.</summary>
    private const string SshValued = "BbcDEeFIiJLlmOoPpQRSWw";

    /// <summary>The settings ssh runs a command by, given by its <c>-o</c>: each run by the local shell, the remote command on the host.</summary>
    private static readonly string[] SshCommandSettings = ["ProxyCommand", "LocalCommand", "KnownHostsCommand", "RemoteCommand"];

    /// <summary>
    /// The commands ssh runs: those its <c>-o</c> settings name (<see cref="SshCommandSettings"/>) - <c>Name=value</c> or
    /// <c>Name value</c>, in any case; a configuration file its <c>-F</c> names, other than none, refused where the words
    /// are a command's own - and the command it has the remote shell run: its words after its options and its
    /// destination, joined with spaces as ssh joins them; where it gives none, the script the remote login shell reads
    /// from ssh's input, read as a shell's is (<see cref="Input"/>). None where it connects nowhere - its configuration
    /// printed (<c>-G</c>), a query (<c>-Q</c>), a control command (<c>-O</c>), its version - and no remote command where
    /// it runs none - <c>-N</c>, a subsystem (<c>-s</c>) - or names no destination; and with no command, none where its
    /// input reaches no shell: <c>-n</c> and <c>-f</c> read it from nothing, and <c>-W</c> hands it to a port.
    /// </summary>
    private static IReadOnlyList<string> SshCommand(IReadOnlyList<string> words, IReadOnlyList<ShellRedirect> redirects, bool program, bool inputGiven)
    {
        var at = 1;

        // -n and -f give ssh no input, and -W hands its input to a port rather than a shell.
        var noShellInput = false;
        var noCommand = false;
        var settings = new List<string>();

        for (; at < words.Count; at++)
        {
            var word = words[at];

            if (word == "--")
            {
                at++;
                break;
            }

            if (word.Length < 2 || word[0] != '-')
            {
                break;
            }

            for (var letter = 1; letter < word.Length; letter++)
            {
                if (word[letter] is 'G' or 'V' or 'Q' or 'O')
                {
                    return [];
                }

                noCommand |= word[letter] is 'N' or 's';
                noShellInput |= word[letter] is 'n' or 'f' or 'W';

                if (SshValued.Contains(word[letter], StringComparison.Ordinal))
                {
                    var value = letter + 1 < word.Length ? word[(letter + 1)..] : words.ElementAtOrDefault(at + 1);

                    // A configuration file names the commands it runs as -o does, which this does not read: none but
                    // the empty one is read.
                    if (word[letter] == 'F' && program && value is not ("/dev/null" or "none" or "NUL"))
                    {
                        throw new NotSupportedException($"'{string.Join(' ', words)}' reads its settings from '{value}', whose ProxyCommand, LocalCommand and their kind run commands, which this does not read");
                    }

                    if (word[letter] == 'o' && value is not null
                        && SshCommandSettings.FirstOrDefault(setting => value.TrimStart().StartsWith(setting, StringComparison.OrdinalIgnoreCase)) is { } setting
                        && value.TrimStart()[setting.Length..] is var rest && rest.Length > 0 && (rest[0] == '=' || char.IsWhiteSpace(rest[0])))
                    {
                        settings.Add(rest.TrimStart().TrimStart('=').TrimStart());
                    }

                    at += letter + 1 < word.Length ? 0 : 1;
                    break;
                }
            }
        }

        if (at >= words.Count || noCommand)
        {
            return settings;
        }

        if (at + 1 < words.Count)
        {
            return [.. settings, string.Join(' ', words.Skip(at + 1))];
        }

        return noShellInput ? settings : [.. settings, .. Input("ssh", redirects, program, inputGiven: inputGiven) ?? []];
    }

    /// <summary>
    /// The command wsl has its distribution's shell run: its words after its own options, joined with spaces as wsl joins
    /// them, or after its <c>--</c>; read from its input where it gives none, as a shell started with no script reads one
    /// (<see cref="Input"/>).
    /// None where its <c>-e</c> runs the words after it as they are - each tried as a program as every word is - where it
    /// starts the root user, refused as a root action, or where it manages its distributions (<c>--list</c>,
    /// <c>--shutdown</c> and their kind) and runs no command.
    /// </summary>
    private static IReadOnlyList<string> WslCommand(IReadOnlyList<string> words, IReadOnlyList<ShellRedirect> redirects, bool program, bool inputGiven)
        => WslCommandAt(words) switch
        {
            null or { Exec: true } => [],
            { At: var at } when at < words.Count => [string.Join(' ', words.Skip(at))],
            _ => Input("wsl", redirects, program, inputGiven: inputGiven) ?? [],
        };

    /// <summary>
    /// The one table of the own words of each program that runs a command after them (<see cref="CommandAt"/>), by its name
    /// in any case: each wrapper the reading strips whose words it reads by their grammar (<see cref="Stripped"/>) - nohup,
    /// nice, time, timeout, exec, command, builtin, busybox, xargs - and each runner (<see cref="CommandRunners"/>) but ssh's,
    /// wsl's, watch's and start's, each read on its own; env, by GNU env's own table (<see cref="EnvWords"/>), and cmake's
    /// <c>-E</c>, by its commands (<see cref="CMakeRuns"/>), have readings of their own. Read from each tool's own
    /// documentation: GNU coreutils' nohup, nice, timeout and stdbuf, GNU time's, GNU findutils' xargs, bash's exec, command
    /// and builtin, BusyBox's, util-linux's setsid, ionice, chrt and taskset. Every wrapper's grammar and those runners' is whole, so an
    /// option none of them names is refused rather than read as the program; any other runner's is its options that take a
    /// value, and the rules try each of its words as a program anyway (<see cref="RunsAt"/>).
    /// </summary>
    private static readonly Dictionary<string, WrapperReading> WrapperReadings = new(StringComparer.OrdinalIgnoreCase)
    {
        ["nohup"] = new(string.Empty, [], LongWithout: ["--help", "--version"], Flags: string.Empty, LongFlags: []),
        ["nice"] = new("n", ["--adjustment"], LongWithout: ["--help", "--version"], Flags: string.Empty, LongFlags: [], Numbers: true),
        ["time"] = new("fo", ["--format", "--output"], Without: "V", LongWithout: ["--help", "--version"], Flags: "apqv", LongFlags: ["--append", "--portability", "--quiet", "--verbose"]),
        ["timeout"] = new("ks", ["--kill-after", "--signal"], Before: 1, LongWithout: ["--help", "--version"], Flags: "fpv", LongFlags: ["--foreground", "--preserve-status", "--verbose"]),
        ["exec"] = new("a", [], Flags: "cl", LongFlags: []),
        ["command"] = new(string.Empty, [], Without: "vV", Flags: "p", LongFlags: []),
        ["builtin"] = new(string.Empty, [], Flags: string.Empty, LongFlags: []),
        ["busybox"] = new(string.Empty, [], LongWithout: ["--list", "--list-full", "--install", "--help"], Flags: string.Empty, LongFlags: []),
        ["xargs"] = new("adEILnPs", ["--arg-file", "--delimiter", "--max-args", "--max-procs", "--max-chars", "--process-slot-var"], LongWithout: ["--help", "--version"], Flags: "0oprtx", LongFlags: ["--null", "--open-tty", "--interactive", "--no-run-if-empty", "--verbose", "--exit", "--show-limits"], Optional: "eil", LongOptional: ["--eof", "--replace", "--max-lines"]),
        ["setsid"] = new(string.Empty, [], Without: "hV", LongWithout: ["--help", "--version"], Flags: "cfw", LongFlags: ["--ctty", "--fork", "--wait"]),
        ["stdbuf"] = new("ioe", ["--input", "--output", "--error"], LongWithout: ["--help", "--version"], Flags: string.Empty, LongFlags: []),
        ["ionice"] = new("cnpPu", ["--class", "--classdata", "--pid", "--pgid", "--uid"], Without: "pPuhV", LongWithout: ["--pid", "--pgid", "--uid", "--help", "--version"], Flags: "t", LongFlags: ["--ignore"]),
        ["chrt"] = new("TPD", ["--sched-runtime", "--sched-period", "--sched-deadline"], Before: 1, Without: "pmhV", LongWithout: ["--pid", "--max", "--help", "--version"], Flags: "abdefioRrv", LongFlags: ["--all-tasks", "--batch", "--deadline", "--ext", "--fifo", "--idle", "--other", "--reset-on-fork", "--rr", "--verbose"]),
        ["taskset"] = new(string.Empty, [], Before: 1, Without: "phV", LongWithout: ["--pid", "--help", "--version"], Flags: "ac", LongFlags: ["--all-tasks", "--cpu-list"]),
        ["unshare"] = new("SGRw", ["--setuid", "--setgid", "--root", "--wd", "--propagation", "--setgroups", "--map-user", "--map-group", "--map-users", "--map-groups"]),
        ["nsenter"] = new("tSG", ["--target", "--setuid", "--setgid"]),
        ["prlimit"] = new("po", ["--pid", "--output"], Without: "p", LongWithout: ["--pid"]),
        ["numactl"] = new("ipmNCPwSfMIL", ["--interleave", "--preferred", "--membind", "--cpunodebind", "--physcpubind", "--preferred-many", "--weighted-interleave", "--shm", "--file", "--shmmode", "--shmid", "--length", "--offset"], Without: "sH", LongWithout: ["--show", "--hardware"]),
        ["cpulimit"] = new("lpePcs", ["--limit", "--pid", "--exe", "--path", "--cpu", "--signal"], Without: "peP", LongWithout: ["--pid", "--exe", "--path"]),
        ["firejail"] = new(string.Empty, []),
        ["flock"] = new("wE", ["--timeout", "--conflict-exit-code"], Before: 1, Without: "c", LongWithout: ["--command"]),
        ["torsocks"] = new("upaP", ["--user", "--pass", "--address", "--port"]),
        ["proxychains"] = new("f", []),
        ["proxychains4"] = new("f", []),
        ["faketime"] = new(string.Empty, ["--date-prog"], Before: 1),
        ["strace"] = new("abeEIoOpPsSuUX", ["--attach", "--output", "--trace", "--trace-path", "--string-limit", "--summary-sort-by", "--user", "--signal", "--status", "--inject", "--fault", "--columns", "--env", "--interruptible", "--argv0"]),
        ["ltrace"] = new("aADeFlnopsuwx", ["--align", "--config", "--library", "--output", "--indent", "--user"]),
        ["valgrind"] = new(string.Empty, []),
        ["caffeinate"] = new("tw", []),
        ["chroot"] = new(string.Empty, ["--userspec", "--groups"], Before: 1),
        ["runuser"] = new("ugGsw", ["--user", "--group", "--supp-group", "--shell", "--whitelist-environment"], Without: "c", LongWithout: ["--command", "--session-command"], Needs: 'u', LongNeeds: "--user"),
        ["call"] = new(string.Empty, []),
        ["dtach"] = new("AacnNer", []),
        ["abduco"] = new("e", [], Before: 1),
        ["daemonize"] = new("ceEoplu", []),
    };

    /// <summary>
    /// How a wrapper or a runner reads its own words before the command it runs, as getopt_long reads them up to the first
    /// word that is no option of its own, or past a <c>--</c>: its short options that take a value - the rest of their word,
    /// or the next - its long options that take the next word where no <c>=</c> gives them one, each named by its whole
    /// name or by any start of it that names it alone; the words it reads past its options before the command; the options
    /// with which it runs none of them - a process's settings by its id, a shell's command line, its help - and the option it
    /// runs a command of them only with; its options that take no value, where its grammar is whole; those that take one
    /// glued alone - the rest of their word, or after an <c>=</c> - which never take the next word (xargs' <c>-i</c>,
    /// <c>--replace</c>); and nice's own number, a dash and digits with a sign or none (<c>-10</c>, <c>--5</c>, <c>-+5</c>).
    /// </summary>
    /// <param name="Valued">Its short options that take a value.</param>
    /// <param name="LongValued">Its long options that take one.</param>
    /// <param name="Before">How many words it reads past its options before the command.</param>
    /// <param name="Without">Its short options with which it runs none of its words.</param>
    /// <param name="LongWithout">Its long options with which it runs none of them.</param>
    /// <param name="Needs">The short option it runs a command of them only with, where one is needed.</param>
    /// <param name="LongNeeds">That option's long name.</param>
    /// <param name="Flags">
    /// Its short options that take no value, where its grammar is whole: any other refused. Null where this reads its options
    /// in part, any other read as one that takes none.
    /// </param>
    /// <param name="LongFlags">Its long options that take no value, alike.</param>
    /// <param name="Numbers">Whether a dash and digits, with a sign or none, is an option of its own: nice's niceness.</param>
    /// <param name="Optional">Its short options that take a value glued to them alone.</param>
    /// <param name="LongOptional">Its long options that take one after an <c>=</c> alone.</param>
    private sealed record WrapperReading(
        string Valued,
        string[] LongValued,
        int Before = 0,
        string Without = "",
        string[]? LongWithout = null,
        char? Needs = null,
        string? LongNeeds = null,
        string? Flags = null,
        string[]? LongFlags = null,
        bool Numbers = false,
        string Optional = "",
        string[]? LongOptional = null)
    {
        /// <summary>
        /// Where the command begins among <paramref name="words"/>, the program's name first - their count where they end
        /// before one - and the options it was given, each its letter or its long name with the value it was given, or none:
        /// the command null where it runs none of them, by an option or without the option it needs.
        /// </summary>
        /// <param name="words">The program and its words.</param>
        /// <exception cref="NotSupportedException">
        /// Its grammar is whole and a word names no option of it alone - none of them, or the start of more than one - which
        /// the program refuses, or another of its name may take as one of its own.
        /// </exception>
        public (int? At, IReadOnlyList<(string Option, string? Value)> Given) Read(IReadOnlyList<string> words)
        {
            var given = new List<(string Option, string? Value)>();
            var needed = Needs is null;
            var at = 1;

            for (; at < words.Count; at++)
            {
                var word = words[at];

                if (word == "--")
                {
                    at++;
                    break;
                }

                if (word.Length < 2 || word[0] != '-')
                {
                    break;
                }

                if (Numbers && (char.IsAsciiDigit(word[1]) || (word.Length > 2 && word[1] is '-' or '+' && char.IsAsciiDigit(word[2]))))
                {
                    given.Add((word, null));
                    continue;
                }

                if (word.StartsWith("--", StringComparison.Ordinal))
                {
                    var equals = word.IndexOf('=', StringComparison.Ordinal);
                    var option = Long(words[0], word, equals < 0 ? word : word[..equals]);

                    if (LongWithout?.Contains(option, StringComparer.Ordinal) == true)
                    {
                        return (null, given);
                    }

                    needed |= option == LongNeeds;

                    var takes = equals < 0 && LongValued.Contains(option, StringComparer.Ordinal);

                    given.Add((option, equals >= 0 ? word[(equals + 1)..] : takes && at + 1 < words.Count ? words[at + 1] : null));
                    at += takes ? 1 : 0;
                    continue;
                }

                for (var letter = 1; letter < word.Length; letter++)
                {
                    if (Without.Contains(word[letter], StringComparison.Ordinal))
                    {
                        return (null, given);
                    }

                    needed |= word[letter] == Needs;

                    if (Valued.Contains(word[letter], StringComparison.Ordinal) || Optional.Contains(word[letter], StringComparison.Ordinal))
                    {
                        var glued = letter + 1 < word.Length;
                        var next = !glued && Valued.Contains(word[letter], StringComparison.Ordinal);

                        given.Add((word[letter].ToString(), glued ? word[(letter + 1)..] : next && at + 1 < words.Count ? words[at + 1] : null));
                        at += next ? 1 : 0;
                        break;
                    }

                    given.Add((word[letter].ToString(), null));

                    if (Flags?.Contains(word[letter], StringComparison.Ordinal) == false)
                    {
                        throw new NotSupportedException($"'{word}' gives {Name(words[0])} '-{word[letter]}', no option of its own this reads, which {Name(words[0])} refuses or another of its name may take as one of its own, which this does not read");
                    }
                }
            }

            at = Math.Min(at + Before, words.Count);

            // An option after the words it reads first may still take its command line (flock's lock, then -c); where its
            // words end, it runs nothing more than an empty command.
            return (needed && (at == words.Count || !RunsNone(words[at])) ? at : null, given);
        }

        /// <summary>
        /// The long option <paramref name="spelled"/> - a word's name, before any <c>=</c> - names: its whole name, or the one
        /// name it begins alone, as getopt_long reads it; itself where it names none and the grammar is read in part.
        /// </summary>
        /// <exception cref="NotSupportedException">The grammar is whole and the word names no option of it alone.</exception>
        private string Long(string program, string word, string spelled)
        {
            string[] all = [.. LongValued, .. LongFlags ?? [], .. LongWithout ?? [], .. LongOptional ?? []];

            if (all.Contains(spelled, StringComparer.Ordinal))
            {
                return spelled;
            }

            var named = all.Where(option => option.StartsWith(spelled, StringComparison.Ordinal)).Distinct(StringComparer.Ordinal).ToList();

            return named.Count == 1 ? named[0]
                : LongFlags is null ? spelled
                : throw new NotSupportedException($"'{word}' names no option of {Name(program)}'s alone - none of them, or the start of more than one - which {Name(program)} refuses or another of its name may take as one of its own, which this does not read");
        }

        /// <summary>
        /// Whether <paramref name="word"/> is an option with which the program runs none of its words: a long one by its
        /// whole name, a short one among its cluster's letters before one that takes a value.
        /// </summary>
        private bool RunsNone(string word)
        {
            if (word.StartsWith("--", StringComparison.Ordinal))
            {
                return LongWithout?.Contains(word.Split('=', 2)[0], StringComparer.Ordinal) == true;
            }

            for (var letter = 1; letter < word.Length && word[0] == '-'; letter++)
            {
                if (Without.Contains(word[letter], StringComparison.Ordinal))
                {
                    return true;
                }

                if (Valued.Contains(word[letter], StringComparison.Ordinal))
                {
                    return false;
                }
            }

            return false;
        }
    }

    /// <summary>
    /// The options the wrapper or runner <paramref name="words"/> begin with was given before the command it runs, as its
    /// own grammar reads them (<see cref="WrapperReadings"/>): each its letter, its long name, or nice's number, with the value
    /// it was given or none; none where it has no grammar there.
    /// </summary>
    /// <param name="words">The program and its words.</param>
    /// <exception cref="NotSupportedException">Its grammar is whole and a word names no option of it alone.</exception>
    internal static IReadOnlyList<(string Option, string? Value)> WrapperOptions(IReadOnlyList<string> words)
        => words.Count > 0 && WrapperReadings.TryGetValue(Name(words[0]), out var reading) ? reading.Read(words).Given : [];

    /// <summary>
    /// What cmake runs of its words, as CMake reads them, where <paramref name="words"/> (its name first) give it one of its
    /// own commands that runs another - <c>-E env</c>, past its <c>NAME=VALUE</c> pairs, each <c>--unset=NAME</c> and a
    /// <c>--</c>; <c>-E time</c>; <c>-E chdir</c>, past the directory it starts it in - and null where they give none: any
    /// other of its commands, its builds and configures, a command missing what it runs, and an option <c>-E env</c> does
    /// not know, which CMake refuses, running nothing. The one reading of those words: the program a wrapper runs
    /// (<see cref="CommandAt"/>), stripped (<see cref="Stripped"/>), with what it takes away of the environment
    /// (<see cref="EnvironmentTakenAway"/>) and where it moves to (<see cref="MovesOf"/>).
    /// </summary>
    /// <param name="words">The program and its words.</param>
    /// <exception cref="NotSupportedException">
    /// <c>-E env</c> is given a change of the environment this does not read: a <c>--modify</c>, which changes a variable by
    /// an operation of its own, or a pair whose name no shell's assignment spells.
    /// </exception>
    private static CMakeRun? CMakeRuns(IReadOnlyList<string> words)
    {
        if (words.Count < 4 || !Is(Name(words[0]), "cmake") || words[1] != "-E")
        {
            return null;
        }

        switch (words[2])
        {
            case "time":
                return new CMakeRun(3, [], [], null);

            case "chdir":
                return words.Count > 4 ? new CMakeRun(4, [], [], (words[3], 3)) : null;

            case not "env":
                return null;
        }

        var pairs = new List<string>();
        var unsets = new List<(string Name, int Word)>();

        for (var at = 3; at < words.Count; at++)
        {
            var word = words[at];

            if (word == "--")
            {
                return at + 1 < words.Count ? new CMakeRun(at + 1, pairs, unsets, null) : null;
            }

            if (word.StartsWith("--unset=", StringComparison.Ordinal))
            {
                unsets.Add((word["--unset=".Length..], at));
                continue;
            }

            if (word == "--modify" || word.StartsWith("--modify=", StringComparison.Ordinal))
            {
                throw new NotSupportedException($"cmake -E env's '{word}' changes its command's environment by an operation of CMake's own, which this does not read");
            }

            if (word.StartsWith('-'))
            {
                return null;
            }

            if (!word.Contains('=', StringComparison.Ordinal))
            {
                return new CMakeRun(at, pairs, unsets, null);
            }

            if (!IsAssignment(word))
            {
                throw new NotSupportedException($"cmake -E env's '{word}' sets a variable whose name no shell's assignment spells, which this does not read");
            }

            pairs.Add(word);
        }

        return null;
    }

    /// <summary>What cmake runs of its words (<see cref="CMakeRuns"/>).</summary>
    /// <param name="At">Where the command it runs begins among its words.</param>
    /// <param name="Pairs">The <c>NAME=VALUE</c> pairs <c>-E env</c> gives that command's environment.</param>
    /// <param name="Unsets">The names <c>-E env</c>'s <c>--unset=</c> takes away from it, each with the word that names it.</param>
    /// <param name="Moved">The directory <c>-E chdir</c> starts it in, with the word that names it; null for the others.</param>
    private sealed record CMakeRun(int At, List<string> Pairs, List<(string Name, int Word)> Unsets, (string Directory, int Word)? Moved);

    /// <summary>
    /// Where the command wsl runs begins among its words, past its own options and each value they take, and whether its
    /// <c>-e</c> runs those words as they are rather than as its distribution's shell's command line; null where it runs no
    /// command an agent may - the root user started, a distribution managed (<c>--list</c>, <c>--shutdown</c>). The one
    /// reading of wsl's own options.
    /// </summary>
    private static (int At, bool Exec)? WslCommandAt(IReadOnlyList<string> words)
    {
        for (var at = 1; at < words.Count; at++)
        {
            var word = words[at];

            // -e runs its words as they are; and a wsl that starts the root user runs nothing an agent may, refused as a
            // root action before what it runs is read.
            if (word is "-e" or "--exec")
            {
                return (at + 1, true);
            }

            if ((word is "-u" or "--user" && at + 1 < words.Count && words[at + 1].Equals("root", StringComparison.OrdinalIgnoreCase))
                || word.Equals("--user=root", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            if (word.StartsWith("--", StringComparison.Ordinal) && word.Contains('=', StringComparison.Ordinal))
            {
                continue;
            }

            if (word == "--")
            {
                return (at + 1, false);
            }

            if (word is "-d" or "--distribution" or "-u" or "--user" or "--cd" or "--shell-type" or "--distribution-id")
            {
                at++;
                continue;
            }

            if (word is "~" or "--system")
            {
                continue;
            }

            if (word.StartsWith('-'))
            {
                return null;
            }

            return (at, false);
        }

        return (words.Count, false);
    }

    /// <summary>
    /// The job at and batch schedule: the text a here-document or a here-string gives them. None where they schedule
    /// nothing - a job listed, removed or printed, help, a version.
    /// </summary>
    /// <exception cref="NotSupportedException">
    /// The command's own at reads its job from a file (<c>-f</c>, a redirect) or from what an earlier command printed,
    /// which this does not read.
    /// </exception>
    private static IReadOnlyList<string> AtJob(IReadOnlyList<string> words, IReadOnlyList<ShellRedirect> redirects, bool program)
    {
        for (var at = 1; at < words.Count; at++)
        {
            var word = words[at];

            if (word.Length < 2 || word[0] != '-' || word.StartsWith("--", StringComparison.Ordinal))
            {
                continue;
            }

            for (var letter = 1; letter < word.Length; letter++)
            {
                if (word[letter] is 'l' or 'r' or 'd' or 'c' or 'V' or 'h')
                {
                    return [];
                }

                if (word[letter] == 'f')
                {
                    return program ? throw new NotSupportedException($"'{string.Join(' ', words)}' schedules the job a file holds, which this does not read") : [];
                }

                if (word[letter] is 'q' or 't')
                {
                    at += letter + 1 < word.Length ? 0 : 1;
                    break;
                }
            }
        }

        return redirects.LastOrDefault(redirect => redirect.Descriptor == 0) switch
        {
            { Operator: "<<<" } text => [text.Target],
            _ when program => throw new NotSupportedException($"'{string.Join(' ', words)}' schedules a job it reads from a file or from what an earlier command printed, which this does not read"),
            _ => [],
        };
    }

    /// <summary>
    /// The terminal sessions' programs, which run what they are given in a session that lives apart from the agent - its
    /// own process tree, its own environment - and type into one already running, whose place and state this cannot tell.
    /// </summary>
    private static readonly string[] SessionPrograms = ["tmux", "byobu", "byobu-tmux", "byobu-screen", "screen", "zellij"];

    /// <summary>tmux's commands that start, run and type nothing: its listings, its queries, its kills.</summary>
    private static readonly string[] SessionQueries =
    [
        "ls", "list-sessions", "list-windows", "lsw", "list-panes", "lsp", "list-clients", "lsc", "list-buffers", "lsb",
        "list-commands", "lscm", "list-keys", "lsk", "has-session", "has", "kill-session", "kill-server", "kill-window", "killw",
        "kill-pane", "killp", "capture-pane", "capturep", "show-options", "show", "show-buffer", "showb", "info", "server-info",
    ];

    /// <summary>
    /// Whether a terminal session's program (<see cref="SessionPrograms"/>) is given what starts, runs or types nothing: its
    /// help or its version, screen's and zellij's listings, tmux's listings, queries and kills (<see cref="SessionQueries"/>)
    /// - none with a word that holds a format's <c>#(...)</c>, which tmux runs, or a configuration file it reads.
    /// </summary>
    private static bool AsksASessionNothing(string program, IReadOnlyList<string> rest)
    {
        if (rest.Any(word => word.Contains("#(", StringComparison.Ordinal) || word == ";" || word.EndsWith(';')))
        {
            return false;
        }

        if (rest.Any(word => word is "--help" or "-h" or "-V" or "--version" or "-v" or "-version"))
        {
            return true;
        }

        if (Is(program, "screen", "byobu-screen"))
        {
            return rest.Any(word => word is "-ls" or "-list") && !rest.Any(word => word.StartsWith("-X", StringComparison.Ordinal));
        }

        if (Is(program, "zellij"))
        {
            return rest.FirstOrDefault(word => !word.StartsWith('-')) is "list-sessions" or "ls" or "kill-session" or "k" or "kill-all-sessions" or "ka" or "delete-session" or "d" or "delete-all-sessions" or "da";
        }

        for (var at = 0; at < rest.Count; at++)
        {
            if (rest[at] is "-L" or "-S" or "-T")
            {
                at++;
                continue;
            }

            if (rest[at].StartsWith('-'))
            {
                // -f reads a configuration file, which runs what it holds; -c runs a shell command.
                if (rest[at].IndexOfAny(['f', 'c']) > 0)
                {
                    return false;
                }

                continue;
            }

            return SessionQueries.Contains(rest[at], StringComparer.Ordinal);
        }

        return false;
    }
}
