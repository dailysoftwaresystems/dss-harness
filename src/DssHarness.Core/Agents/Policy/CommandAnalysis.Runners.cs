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

    /// <summary>ssh's short options that take none, as OpenSSH 10.6p1's usage names them.</summary>
    private const string SshFlags = "46AaCfGgKkMNnqsTtVvXxYyZ";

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
    /// input reaches no shell: <c>-n</c> and <c>-f</c> read it from nothing, and <c>-W</c> hands it to a port. ssh reads its
    /// options before its destination and, unless a <c>--</c> ended them there, again after it, up to its command - its
    /// getopt started again past the destination, as OpenSSH 10.6p1 reads them - each alike; a letter that names none of its
    /// options it refuses, refused here where the words are a command's own.
    /// </summary>
    private static IReadOnlyList<string> SshCommand(IReadOnlyList<string> words, IReadOnlyList<ShellRedirect> redirects, bool program, bool inputGiven)
    {
        // -n and -f give ssh no input, and -W hands its input to a port rather than a shell.
        var noShellInput = false;
        var noCommand = false;
        var settings = new List<string>();

        // Where ssh's options read from at end - the first word that is none, or past a "--" - and whether a "--" ended them;
        // null where one makes it connect nowhere.
        int? Options(int at, out bool ended)
        {
            ended = false;

            for (; at < words.Count; at++)
            {
                var word = words[at];

                if (word == "--")
                {
                    ended = true;
                    return at + 1;
                }

                if (word.Length < 2 || word[0] != '-')
                {
                    return at;
                }

                for (var letter = 1; letter < word.Length; letter++)
                {
                    if (word[letter] is 'G' or 'V' or 'Q' or 'O')
                    {
                        return null;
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

                    if (program && !SshFlags.Contains(word[letter], StringComparison.Ordinal))
                    {
                        throw new NotSupportedException($"'{word}' gives ssh '-{word[letter]}', no option of its own, which ssh refuses or a later ssh may take as one of its own, which this does not read");
                    }
                }
            }

            return at;
        }

        if (Options(1, out var ended) is not { } destination)
        {
            return [];
        }

        if (destination >= words.Count)
        {
            return settings;
        }

        var command = destination + 1;

        if (!ended && command < words.Count)
        {
            if (Options(command, out _) is not { } after)
            {
                return [];
            }

            command = after;
        }

        if (noCommand)
        {
            return settings;
        }

        if (command < words.Count)
        {
            return [.. settings, string.Join(' ', words.Skip(command))];
        }

        return noShellInput ? settings : [.. settings, .. Input("ssh", redirects, program, inputGiven: inputGiven) ?? []];
    }

    /// <summary>
    /// The command wsl has its distribution's shell run: its words after its own options, joined with spaces as wsl joins
    /// them, or after its <c>--</c>; read from its input where it gives none, as a shell started with no script reads one
    /// (<see cref="Input"/>).
    /// None where its <c>-e</c> runs the words after it as they are - each tried as a program as every word is - or where
    /// it manages its distributions (<c>--list</c>, <c>--shutdown</c> and their kind) and runs no command.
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
    /// wsl's and start's, each read on its own (<see cref="SshCommand"/>, <see cref="WslCommandAt"/>,
    /// <see cref="StartPrograms"/>); env, by GNU env's own table (<see cref="EnvWords"/>), cross-env, by its own pattern
    /// (<see cref="CrossEnvSetters"/>), and cmake's <c>-E</c>, by its commands (<see cref="CMakeRuns"/>), have readings of
    /// their own. Every grammar here is whole: a word that names none of a program's options alone is refused, never read as
    /// one that takes no value, nor as the program.
    /// </summary>
    /// <remarks>
    /// Each grammar is read from the tool itself where it is at hand - its help, and how it takes a value where its help
    /// leaves that open - and from its manual or its source where it is not:
    /// <list type="bullet">
    /// <item>GNU coreutils 8.32's nice, nohup, timeout, stdbuf and chroot, and GNU findutils 4.11.0's xargs, from their help
    /// and as they run on Git for Windows, and again coreutils 9.4's and findutils 4.9.0's on Ubuntu 24.04, alike: xargs'
    /// <c>--eof</c>, <c>--replace</c> and <c>--max-lines</c> take a value after an <c>=</c> alone, and nice's
    /// <c>--adjustment</c>, timeout's <c>--signal</c> and stdbuf's <c>--output</c> the next word. timeout's <c>-f</c> and
    /// <c>-p</c>, which 8.32 and 9.4 refuse, are read as the short <c>--foreground</c> and <c>--preserve-status</c> other
    /// coreutils give: no value either way.</item>
    /// <item>bash 5.3.15's exec, command and builtin, from its help: each takes <c>--help</c> and a <c>--</c>.</item>
    /// <item>util-linux 2.39.3's setsid, ionice, chrt, taskset, unshare, nsenter, prlimit, flock and runuser, procps-ng
    /// 4.0.4's watch, GNU time 1.9's and strace 6.8's, from their help on Ubuntu 24.04 and, where it leaves open how an
    /// option takes its value, from how each takes one: runuser reads its options among its command's words; nsenter's
    /// <c>-W</c> and <c>--wdns</c> take one glued or after an <c>=</c> alone though its help names one, so a later nsenter
    /// may take the next word; GNU time refuses the <c>-h</c> its help names. None of them is at hand on Windows - Git for
    /// Windows' strace is another tool of that name, and its time is bash's own word. A newer one's option an older one
    /// refuses - chrt's <c>--ext</c>, unshare's <c>--load-interp</c> - is read as the newer one reads it. chrt's priority,
    /// which 2.39.3 requires and a newer one leaves out for a policy that takes none, is read both ways: the word where it
    /// stands is a program too (<see cref="WrapperReading.BeforeMayRun"/>).</item>
    /// <item>BusyBox, numactl, cpulimit, firejail, torsocks, proxychains-ng, libfaketime's faketime, ltrace, valgrind, macOS'
    /// caffeinate, dtach, abduco and daemonize, from their manuals and their sources: none of them is at hand on either
    /// machine this was read on. firejail and valgrind read each of their options as one word, a value after an <c>=</c>
    /// alone, and refuse any they do not name; torsocks, proxychains-ng, faketime, BusyBox, dtach and abduco read theirs by
    /// their exact spelling, word by word.</item>
    /// <item>cmd's call, which reads no option of its own.</item>
    /// </list>
    /// </remarks>
    private static readonly Dictionary<string, WrapperReading> WrapperReadings = new(StringComparer.OrdinalIgnoreCase)
    {
        ["nohup"] = new(string.Empty, [], string.Empty, [], LongWithout: ["--help", "--version"]),
        ["nice"] = new("n", ["--adjustment"], string.Empty, [], LongWithout: ["--help", "--version"], Numbers: true),
        ["time"] = new("fo", ["--format", "--output"], "apqv", ["--append", "--portability", "--quiet", "--verbose"], Without: "V", LongWithout: ["--help", "--version"]),
        ["timeout"] = new("ks", ["--kill-after", "--signal"], "fpv", ["--foreground", "--preserve-status", "--verbose"], Before: 1, LongWithout: ["--help", "--version"]),
        ["exec"] = new("a", [], "cl", [], LongWithout: ["--help"]),
        ["command"] = new(string.Empty, [], "p", [], Without: "vV", LongWithout: ["--help"]),
        ["builtin"] = new(string.Empty, [], string.Empty, [], LongWithout: ["--help"]),
        ["busybox"] = new(string.Empty, [], string.Empty, [], LongWithout: ["--list", "--list-full", "--install", "--show", "--help"], Exact: true, DoubleDash: false),
        ["xargs"] = new("adEILnPs", ["--arg-file", "--delimiter", "--max-args", "--max-procs", "--max-chars", "--process-slot-var"], "0oprtx", ["--null", "--open-tty", "--interactive", "--no-run-if-empty", "--verbose", "--exit", "--show-limits"], LongWithout: ["--help", "--version"], Optional: "eil", LongOptional: ["--eof", "--replace", "--max-lines"]),
        ["setsid"] = new(string.Empty, [], "cfw", ["--ctty", "--fork", "--wait"], Without: "hV", LongWithout: ["--help", "--version"]),
        ["stdbuf"] = new("ioe", ["--input", "--output", "--error"], string.Empty, [], LongWithout: ["--help", "--version"]),
        ["ionice"] = new("cnpPu", ["--class", "--classdata", "--pid", "--pgid", "--uid"], "t", ["--ignore"], Without: "pPuhV", LongWithout: ["--pid", "--pgid", "--uid", "--help", "--version"]),
        ["chrt"] = new("TPD", ["--sched-runtime", "--sched-period", "--sched-deadline"], "abdefioRrv", ["--all-tasks", "--batch", "--deadline", "--ext", "--fifo", "--idle", "--other", "--reset-on-fork", "--rr", "--verbose"], Before: 1, Without: "pmhV", LongWithout: ["--pid", "--max", "--help", "--version"], BeforeMayRun: true),
        ["taskset"] = new(string.Empty, [], "ac", ["--all-tasks", "--cpu-list"], Before: 1, Without: "phV", LongWithout: ["--pid", "--help", "--version"]),
        ["unshare"] = new("RwSGl", ["--map-user", "--map-users", "--map-group", "--map-groups", "--owner", "--propagation", "--setgroups", "--setuid", "--setgid", "--root", "--wd", "--monotonic", "--boottime", "--load-interp"], "fmuinpCTUrc", ["--fork", "--map-root-user", "--map-current-user", "--map-auto", "--keep-caps"], Without: "hV", LongWithout: ["--help", "--version"], LongOptional: ["--mount", "--uts", "--ipc", "--net", "--pid", "--user", "--cgroup", "--time", "--kill-child", "--mount-proc", "--mount-binfmt"]),
        ["nsenter"] = new("tSG", ["--target", "--setuid", "--setgid"], "aeFZ", ["--all", "--user-parent", "--preserve-credentials", "--keep-caps", "--env", "--no-fork", "--follow-context"], Without: "hV", LongWithout: ["--help", "--version"], Optional: "muinpCUTrw", LongOptional: ["--mount", "--uts", "--ipc", "--net", "--pid", "--cgroup", "--user", "--time", "--root", "--wd"], Either: "W", LongEither: ["--wdns"]),
        ["prlimit"] = new("po", ["--pid", "--output"], string.Empty, ["--noheadings", "--raw", "--verbose"], Without: "phV", LongWithout: ["--pid", "--help", "--version"], Optional: "cdefilmnqrstuvxy", LongOptional: ["--core", "--data", "--nice", "--fsize", "--sigpending", "--memlock", "--rss", "--nofile", "--msgqueue", "--rtprio", "--stack", "--cpu", "--nproc", "--as", "--locks", "--rttime"]),
        ["numactl"] = new("ipmNCPwSfoLMIc", ["--interleave", "--preferred", "--membind", "--cpunodebind", "--physcpubind", "--preferred-many", "--weighted-interleave", "--shm", "--file", "--offset", "--length", "--shmmode", "--shmid", "--cpubind"], "altuTbdD", ["--all", "--localalloc", "--strict", "--huge", "--touch", "--balancing", "--dump", "--dump-nodes"], Without: "sH", LongWithout: ["--show", "--hardware"]),
        ["cpulimit"] = new("lpePcs", ["--limit", "--pid", "--exe", "--path", "--cpu", "--signal"], "vzi", ["--verbose", "--lazy", "--include-children"], Without: "pePh", LongWithout: ["--pid", "--exe", "--path", "--help"]),
        ["firejail"] = new(string.Empty, [], string.Empty, [], Without: "?", LongWithout: ["--help", "--version", "--list", "--tree", "--top"], OneWord: true),
        ["flock"] = new("wE", ["--timeout", "--wait", "--conflict-exit-code"], "sexnoFu", ["--shared", "--exclusive", "--unlock", "--nonblock", "--nb", "--close", "--no-fork", "--verbose"], Before: 1, Without: "chV", LongWithout: ["--command", "--help", "--version"]),
        ["torsocks"] = new("upaP", ["--user", "--pass", "--address", "--port"], "di", ["--debug", "--isolate"], Without: "h", LongWithout: ["--help", "--shell", "--version"], Exact: true),
        ["proxychains"] = new("f", [], "q", [], Exact: true, DoubleDash: false),
        ["proxychains4"] = new("f", [], "q", [], Exact: true, DoubleDash: false),
        ["faketime"] = new(string.Empty, ["--date-prog"], "mf", ["--exclude-monotonic", "--disable-shm"], Before: 1, Without: "hv?", LongWithout: ["--help", "--version"], Exact: true, DoubleDash: false),
        ["strace"] = new("abeEIoOpPsSuUX", ["--attach", "--output", "--trace", "--trace-path", "--string-limit", "--summary-sort-by", "--user", "--signal", "--signals", "--status", "--inject", "--fault", "--columns", "--env", "--interruptible", "--argv0", "--detach-on", "--trace-fds", "--abbrev", "--verbose", "--raw", "--read", "--write", "--kvm", "--decode-pids", "--stack-trace-frame-limit", "--const-print-style", "--summary-syscall-overhead", "--summary-columns", "--syscall-limit"], "ACcdDfFiknqrtTvwxyYzZ", ["--follow-forks", "--output-separately", "--summary-only", "--summary", "--no-abbrev", "--seccomp-bpf", "--summary-wall-clock", "--kill-on-exit", "--successful-only", "--failed-only", "--failing-only", "--instruction-pointer", "--syscall-number", "--output-append-mode", "--debug"], Without: "hV", LongWithout: ["--help", "--version"], LongOptional: ["--daemonize", "--quiet", "--silent", "--silence", "--decode-fds", "--stack-trace", "--relative-timestamps", "--absolute-timestamps", "--timestamps", "--syscall-times", "--strings-in-hex", "--tips"]),
        ["ltrace"] = new("aADeFlnopsuwx", ["--align", "--config", "--debug", "--library", "--output", "--indent", "--where"], "bcCfiLrStT", ["--demangle", "--no-signals"], Without: "hV", LongWithout: ["--help", "--version"]),
        ["valgrind"] = new(string.Empty, [], string.Empty, [], Without: "h", LongWithout: ["--help", "--help-debug", "--help-dyn-options", "--version"], OneWord: true),
        ["caffeinate"] = new("tw", [], "disum", []),
        ["chroot"] = new(string.Empty, ["--userspec", "--groups"], string.Empty, ["--skip-chdir"], Before: 1, LongWithout: ["--help", "--version"]),
        ["runuser"] = new("cgGsuw", ["--command", "--session-command", "--shell", "--group", "--supp-group", "--user", "--whitelist-environment"], "flmpP", ["--fast", "--login", "--preserve-environment", "--pty"], Without: "chV", LongWithout: ["--command", "--session-command", "--help", "--version"], Needs: 'u', LongNeeds: "--user", Permutes: true),
        ["call"] = new(string.Empty, [], string.Empty, [], Exact: true, DoubleDash: false),
        ["dtach"] = new("AcnNer", [], "Ez", [], Without: "ap?", LongWithout: ["--help", "--version"], Exact: true),
        ["abduco"] = new("e", [], "aAcnfpqrl", [], Before: 1, Without: "v", Exact: true, DoubleDash: false),
        ["daemonize"] = new("ceEoplu", [], "av", []),
        ["watch"] = new("nq", ["--interval", "--equexit"], "bcCegprtwx", ["--beep", "--color", "--no-color", "--errexit", "--chgexit", "--precise", "--no-rerun", "--no-title", "--no-wrap", "--exec"], Without: "hv", LongWithout: ["--help", "--version"], Optional: "d", LongOptional: ["--differences"]),
    };

    /// <summary>
    /// How a wrapper or a runner reads its own words before the command it runs - and an interpreter or a package runner its
    /// own before what it runs, the code and the names of what it runs, installs or loads they may give it among them
    /// (<see cref="InterpreterReadings"/>). Most read them as getopt_long does, up to
    /// the first word that is no option of their own, or past a <c>--</c>: short options clustered in a word, one that takes
    /// a value taking the rest of its word or the next, one that takes one glued alone the rest of its word (xargs'
    /// <c>-i</c>), and long options named by their whole name or by any start of it that names one alone, taking the next
    /// word where no <c>=</c> gives them a value, or a value after an <c>=</c> alone (xargs' <c>--replace</c>). Others read
    /// each option as one word (<paramref name="OneWord"/>), or by its exact spelling alone (<paramref name="Exact"/>) - as Go's
    /// flag package does, with one dash or two (<paramref name="OneDash"/>), or with MSBuild's value after a <c>:</c>
    /// (<paramref name="ColonValue"/>); and
    /// some, as GNU getopt does unless told otherwise, read their options among the command's words too
    /// (<paramref name="Permutes"/>). Then the words it reads past its options before the command; the options with which it
    /// runs none of them - a process's settings by its id, a shell's command line, its help - and the option it runs a
    /// command of them only with; and nice's own number, a dash and digits with a sign or none (<c>-10</c>, <c>--5</c>,
    /// <c>-+5</c>). Every grammar is whole: a word that names none of its options alone is refused, and so is an option whose
    /// value its versions take differently (<paramref name="Either"/>) given none in its own word.
    /// </summary>
    /// <param name="Valued">Its short options that take a value.</param>
    /// <param name="LongValued">Its long options that take one.</param>
    /// <param name="Flags">Its short options that take no value.</param>
    /// <param name="LongFlags">Its long options that take no value.</param>
    /// <param name="Before">How many words it reads past its options before the command.</param>
    /// <param name="Without">Its short options with which it runs none of its words.</param>
    /// <param name="LongWithout">Its long options with which it runs none of them.</param>
    /// <param name="Needs">The short option it runs a command of them only with, where one is needed.</param>
    /// <param name="LongNeeds">That option's long name.</param>
    /// <param name="Numbers">Whether a dash and digits, with a sign or none, is an option of its own: nice's niceness.</param>
    /// <param name="Optional">Its short options that take a value glued to them alone.</param>
    /// <param name="LongOptional">Its long options that take one after an <c>=</c> alone.</param>
    /// <param name="OneWord">
    /// Whether each of its options is one word, a value after an <c>=</c> alone - firejail's and valgrind's, which refuse any
    /// they do not name themselves - so every word that begins with a dash before its command is one of them.
    /// </param>
    /// <param name="Exact">
    /// Whether it reads each option by its exact spelling alone, a whole word - no letters clustered, no value glued, no long
    /// name shortened - one that takes a value taking the next word.
    /// </param>
    /// <param name="DoubleDash">Whether a <c>--</c> ends its options; where it does not, a <c>--</c> is refused as any word it does not name.</param>
    /// <param name="Permutes">
    /// Whether it reads its options among the command's words too, as GNU getopt does unless told otherwise, up to a
    /// <c>--</c>: a word that begins with a dash after the first that is none, with no <c>--</c> before them, is refused.
    /// </param>
    /// <param name="Either">
    /// Its short options whose value one of its versions takes glued alone and another from the next word too (nsenter's
    /// <c>-W</c>): read with one glued, refused with none, for which of them runs is not known.
    /// </param>
    /// <param name="LongEither">Its long options so: read with a value after an <c>=</c>, refused without one.</param>
    /// <param name="BeforeMayRun">
    /// Whether the first word it reads past its options before its command may be that command itself, as a newer version
    /// reads it - chrt's priority, which util-linux 2.39.3 requires, and a newer one may leave out for a policy that takes
    /// none - so a word that may be either is read both ways (<see cref="WrapperRead.Also"/>): as what it reads first, and
    /// as the program it runs.
    /// </param>
    /// <param name="Digits">
    /// Its short options whose value is the digits right after them in their cluster - octal, a <c>0</c>'s also an <c>x</c>
    /// and hex digits - the cluster read on after them: Perl's <c>-l</c> and <c>-0</c>, Ruby's <c>-0</c>.
    /// </param>
    /// <param name="Ends">
    /// Its short options after whose value it reads no option of its own, the words after them those that value is handed:
    /// Python's <c>-c</c> and <c>-m</c>.
    /// </param>
    /// <param name="EqualsValue">
    /// Whether, reading each option by its exact spelling (<paramref name="Exact"/>), it takes a long one's value after an
    /// <c>=</c> in its word too: Node's, Deno's and Bun's.
    /// </param>
    /// <param name="OneDash">
    /// Whether, reading each option by its exact spelling (<paramref name="Exact"/>), it reads each as Go's flag package
    /// does: a long one spelled with one dash or two, and any one's value after an <c>=</c> in its word or the next word's.
    /// </param>
    /// <param name="ColonValue">
    /// Whether, reading each option by its exact spelling (<paramref name="Exact"/>), it takes an option's value after a
    /// <c>:</c> in its word too, as MSBuild's switches take theirs (<c>-p:Name=Value</c>): dotnet's.
    /// </param>
    private sealed record WrapperReading(
        string Valued,
        string[] LongValued,
        string Flags,
        string[] LongFlags,
        int Before = 0,
        string Without = "",
        string[]? LongWithout = null,
        char? Needs = null,
        string? LongNeeds = null,
        bool Numbers = false,
        string Optional = "",
        string[]? LongOptional = null,
        bool OneWord = false,
        bool Exact = false,
        bool DoubleDash = true,
        bool Permutes = false,
        string Either = "",
        string[]? LongEither = null,
        bool BeforeMayRun = false,
        string Digits = "",
        string Ends = "",
        bool EqualsValue = false,
        bool OneDash = false,
        bool ColonValue = false)
    {
        /// <summary>
        /// Where the command begins among <paramref name="words"/>, the program's name first - their count where they end
        /// before one - and the options it was given, each its letter or its long name with the value it was given, or none:
        /// the command null where it runs none of them, by an option or without the option it needs.
        /// </summary>
        /// <param name="words">The program and its words.</param>
        /// <param name="named">
        /// What a refusal calls the program, where the first word is not its name - a subcommand's, or a word its options
        /// stand after (<c>npm install</c>); the first word's program where null.
        /// </param>
        /// <exception cref="NotSupportedException">
        /// A word names no option of it alone - none of them, or the start of more than one - which the program refuses, or
        /// another of its name may take as one of its own; one that begins with a dash stands where it runs its command past
        /// the words it reads first, or among the command's words of one that reads its options there too.
        /// </exception>
        public WrapperRead Read(IReadOnlyList<string> words, string? named = null)
        {
            var given = new List<(string Option, string? Value)>();
            var needed = Needs is null;
            var ended = false;
            var at = 1;
            var name = named ?? Name(words[0]);

            for (; at < words.Count; at++)
            {
                var word = words[at];

                if (word == "--" && DoubleDash)
                {
                    at++;
                    ended = true;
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

                if (OneWord)
                {
                    // Every word with a dash is one of its options, whole: it takes no value of the next word.
                    var equals = word.IndexOf('=', StringComparison.Ordinal);
                    var option = equals < 0 ? word : word[..equals];

                    if (LongWithout?.Contains(option, StringComparer.Ordinal) == true || (option.Length == 2 && Without.Contains(option[1], StringComparison.Ordinal)))
                    {
                        return new WrapperRead(null, given, null);
                    }

                    given.Add((option, equals < 0 ? null : word[(equals + 1)..]));
                    continue;
                }

                if (Exact)
                {
                    // Go's flag package reads '--name' as '-name'.
                    var written = OneDash && word.StartsWith("--", StringComparison.Ordinal) ? word[1..] : word;

                    // A long option's value after an '=' in its word, where it takes one so - any option's, as Go's flag package
                    // reads them - or after a ':', as MSBuild's switches take theirs, whichever comes first; else the word is the
                    // option whole.
                    var equals = (EqualsValue && written.StartsWith("--", StringComparison.Ordinal)) || OneDash ? written.IndexOf('=', StringComparison.Ordinal) : -1;
                    var colon = ColonValue ? written.IndexOf(':', StringComparison.Ordinal) : -1;

                    if (colon > 0 && (equals < 0 || colon < equals))
                    {
                        equals = colon;
                    }

                    var spelled = equals < 0 ? written : written[..equals];
                    var letter = spelled.Length == 2 && spelled[1] != '-' ? spelled[1] : (char?)null;

                    if (LongWithout?.Contains(spelled, StringComparer.Ordinal) == true || (letter is { } without && Without.Contains(without, StringComparison.Ordinal)))
                    {
                        return new WrapperRead(null, given, null);
                    }

                    var valued = letter is { } short1 ? Valued.Contains(short1, StringComparison.Ordinal) : LongValued.Contains(spelled, StringComparer.Ordinal);

                    if (!valued && !(letter is { } short2 ? Flags.Contains(short2, StringComparison.Ordinal) : LongFlags.Contains(spelled, StringComparer.Ordinal)))
                    {
                        throw new NotSupportedException($"'{word}' is no option {name} reads, which reads each of its own by its exact spelling, a whole word: {name} refuses it or runs it, or another of its name may take it as one of its own, which this does not read");
                    }

                    var next = valued && equals < 0;

                    needed |= letter == Needs || spelled == LongNeeds;
                    given.Add((letter?.ToString() ?? spelled, equals >= 0 ? written[(equals + 1)..] : next && at + 1 < words.Count ? words[at + 1] : null));
                    at += next ? 1 : 0;
                    continue;
                }

                if (word.StartsWith("--", StringComparison.Ordinal))
                {
                    var equals = word.IndexOf('=', StringComparison.Ordinal);
                    var option = Long(name, word, equals < 0 ? word : word[..equals]);

                    if (LongWithout?.Contains(option, StringComparer.Ordinal) == true)
                    {
                        return new WrapperRead(null, given, null);
                    }

                    needed |= option == LongNeeds;

                    if (equals < 0 && LongEither?.Contains(option, StringComparer.Ordinal) == true)
                    {
                        throw new NotSupportedException($"'{word}' gives {name} '{option}' with no value after an '=', which one {name} takes from the next word and another does not, which this does not read");
                    }

                    var takes = equals < 0 && LongValued.Contains(option, StringComparer.Ordinal);

                    given.Add((option, equals >= 0 ? word[(equals + 1)..] : takes && at + 1 < words.Count ? words[at + 1] : null));
                    at += takes ? 1 : 0;
                    continue;
                }

                for (var letter = 1; letter < word.Length; letter++)
                {
                    if (Without.Contains(word[letter], StringComparison.Ordinal))
                    {
                        return new WrapperRead(null, given, null);
                    }

                    needed |= word[letter] == Needs;

                    if (Either.Contains(word[letter], StringComparison.Ordinal))
                    {
                        if (letter + 1 == word.Length)
                        {
                            throw new NotSupportedException($"'{word}' gives {name} '-{word[letter]}' with no value in its own word, which one {name} takes from the next word and another does not, which this does not read");
                        }

                        given.Add((word[letter].ToString(), word[(letter + 1)..]));
                        break;
                    }

                    if (Valued.Contains(word[letter], StringComparison.Ordinal) || Optional.Contains(word[letter], StringComparison.Ordinal))
                    {
                        var glued = letter + 1 < word.Length;
                        var next = !glued && Valued.Contains(word[letter], StringComparison.Ordinal);

                        given.Add((word[letter].ToString(), glued ? word[(letter + 1)..] : next && at + 1 < words.Count ? words[at + 1] : null));
                        at += next ? 1 : 0;
                        ended = Ends.Contains(word[letter], StringComparison.Ordinal);
                        break;
                    }

                    if (Digits.Contains(word[letter], StringComparison.Ordinal))
                    {
                        var digits = DigitsAfter(word, letter + 1, hex: word[letter] == '0');

                        given.Add((word[letter].ToString(), word.Substring(letter + 1, digits)));
                        letter += digits;
                        continue;
                    }

                    if (!Flags.Contains(word[letter], StringComparison.Ordinal))
                    {
                        throw new NotSupportedException($"'{word}' gives {name} '-{word[letter]}', no option of its own this reads, which {name} refuses or another of its name may take as one of its own, which this does not read");
                    }

                    given.Add((word[letter].ToString(), null));
                }

                // An option after whose value it reads none of its own (Python's -c): the words after it are that value's.
                if (ended)
                {
                    at++;
                    break;
                }
            }

            if (Permutes && !ended)
            {
                // GNU getopt, told nothing else, reads the program's options among its command's words too. Each such reading
                // ends at the first word with a dash it meets, and such a program runs a command only by an option of its own
                // it needs - a word with a dash - so the readings of the wrappers a command stands in read each word once.
                for (var later = at; later < words.Count; later++)
                {
                    if (words[later].Length > 1 && words[later][0] == '-')
                    {
                        throw new NotSupportedException($"'{words[later]}' stands among the words of the command {name} runs, where {name} reads it as an option of its own - as it reads its options among them up to a '--' - which this does not read");
                    }
                }
            }

            // The first word it reads before its command, which a newer version may run as the command itself.
            int? also = BeforeMayRun && Before > 0 && at < words.Count && !(words[at].Length > 1 && words[at][0] == '-') ? at : null;

            at = Math.Min(at + Before, words.Count);

            if (Before > 0 && at < words.Count && words[at].Length > 1 && words[at][0] == '-' && !RunsNone(words[at]))
            {
                throw new NotSupportedException($"'{words[at]}' stands where {name} runs its command, past the words it reads first, and begins with a dash: another of its name may read it as an option of its own, which this does not read");
            }

            // An option after the words it reads first may still take its command line (flock's lock, then -c); where its
            // words end, it runs nothing more than an empty command.
            return new WrapperRead(needed && (at == words.Count || !RunsNone(words[at])) ? at : null, given, needed ? also : null);
        }

        /// <summary>
        /// The long option <paramref name="spelled"/> - a word's name, before any <c>=</c> - names: its whole name, or the one
        /// name it begins alone, as getopt_long reads it.
        /// </summary>
        /// <exception cref="NotSupportedException">The word names no option of it alone.</exception>
        private string Long(string name, string word, string spelled)
        {
            string[] all = [.. LongValued, .. LongFlags, .. LongWithout ?? [], .. LongOptional ?? [], .. LongEither ?? []];

            if (all.Contains(spelled, StringComparer.Ordinal))
            {
                return spelled;
            }

            var named = all.Where(option => option.StartsWith(spelled, StringComparison.Ordinal)).Distinct(StringComparer.Ordinal).ToList();

            return named.Count == 1 ? named[0]
                : throw new NotSupportedException($"'{word}' names no option of {name}'s alone - none of them, or the start of more than one - which {name} refuses or another of its name may take as one of its own, which this does not read");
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

                if (Valued.Contains(word[letter], StringComparison.Ordinal) || Either.Contains(word[letter], StringComparison.Ordinal))
                {
                    return false;
                }
            }

            return false;
        }

        /// <summary>
        /// How many characters of <paramref name="word"/> from <paramref name="start"/> are a digits option's value
        /// (<see cref="Digits"/>): its octal digits, or where <paramref name="hex"/> an <c>x</c> and the hex digits after it.
        /// </summary>
        private static int DigitsAfter(string word, int start, bool hex)
        {
            var at = start;

            if (hex && at < word.Length && word[at] is 'x' or 'X')
            {
                at++;

                while (at < word.Length && char.IsAsciiHexDigit(word[at]))
                {
                    at++;
                }

                return at - start;
            }

            while (at < word.Length && word[at] is >= '0' and <= '7')
            {
                at++;
            }

            return at - start;
        }
    }

    /// <summary>A wrapper's or a runner's own words, as its grammar reads them (<see cref="WrapperReading.Read"/>).</summary>
    /// <param name="At">Where its command begins among its words - their count where they end before one - or null where it runs none of them, by an option or without the option it needs.</param>
    /// <param name="Given">The options it was given, each its letter or its long name with the value it was given, or none.</param>
    /// <param name="Also">
    /// Where the first word it reads before its command stands, where a newer version of it may run that word as the command
    /// (<see cref="WrapperReading.BeforeMayRun"/>); null for every other.
    /// </param>
    private sealed record WrapperRead(int? At, IReadOnlyList<(string Option, string? Value)> Given, int? Also);

    /// <summary>
    /// What cmake runs of its words, as CMake reads them, where <paramref name="words"/> (its name first) give it one of its
    /// own commands that runs another - <c>-E env</c>, past its <c>NAME=VALUE</c> pairs, each <c>--unset=NAME</c> and a
    /// <c>--</c>; <c>-E time</c>; <c>-E chdir</c>, past the directory it starts it in - and null where they give none: any
    /// other of its commands, its builds and configures, a command missing what it runs, and an option <c>-E env</c> does
    /// not know, which CMake refuses, running nothing. The one reading of those words: the program a wrapper runs
    /// (<see cref="CommandAt"/>), stripped (<see cref="Stripped"/>), with where it moves to (<see cref="MovesOf"/>).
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
                return new CMakeRun(3, [], null);

            case "chdir":
                return words.Count > 4 ? new CMakeRun(4, [], (words[3], 3)) : null;

            case not "env":
                return null;
        }

        var pairs = new List<string>();

        for (var at = 3; at < words.Count; at++)
        {
            var word = words[at];

            if (word == "--")
            {
                return at + 1 < words.Count ? new CMakeRun(at + 1, pairs, null) : null;
            }

            // A name --unset= takes away from its command's environment: a word of its own.
            if (word.StartsWith("--unset=", StringComparison.Ordinal))
            {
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
                return new CMakeRun(at, pairs, null);
            }

            if (!IsAssignment(word))
            {
                throw new NotSupportedException($"cmake -E env's '{word}' sets a variable whose name no shell's assignment spells, which this does not read");
            }

            pairs.Add(word);
        }

        return null;
    }

    /// <summary>
    /// cross-env's pairs and where the command it runs begins among <paramref name="words"/>, its name first, as cross-env 7
    /// reads them - cross-env-shell's alike: each word in which a name of word characters stands before an <c>=</c>, anywhere
    /// in it, as its pattern <c>(\w+)=('(.*)'|"(.*)"|(.*))</c> finds one, sets that name to what follows in its first line,
    /// the quotes around it taken away (<see cref="CrossEnvPair"/>); the first word in which none does begins the command. It
    /// takes no option of its own. Each pair is spelled <c>NAME=value</c>, as cross-env sets it.
    /// </summary>
    /// <param name="words">The program and its words.</param>
    internal static (IReadOnlyList<string> Pairs, int At) CrossEnvSetters(IReadOnlyList<string> words)
    {
        var pairs = new List<string>();
        var at = 1;

        for (; at < words.Count && CrossEnvPair(words[at]) is { } pair; at++)
        {
            pairs.Add(pair);
        }

        return (pairs, at);
    }

    /// <summary>
    /// The pair <paramref name="word"/> sets as cross-env reads it (<see cref="CrossEnvSetters"/>), <c>NAME=value</c>: the
    /// first <c>=</c> that word characters stand before - a name of them, as JavaScript's <c>\w</c> reads them, all of them
    /// right before it - and the first line of what follows, a quote that opens and closes it taken away; null where no
    /// <c>=</c> has one before it.
    /// </summary>
    private static string? CrossEnvPair(string word)
    {
        for (var equals = word.IndexOf('=', StringComparison.Ordinal); equals >= 0; equals = word.IndexOf('=', equals + 1))
        {
            var start = equals;

            while (start > 0 && IsJavaScriptWordCharacter(word[start - 1]))
            {
                start--;
            }

            if (start == equals)
            {
                continue;
            }

            // JavaScript's '.' meets no line's end: the value is the first line of what follows, and a quote around it is
            // taken away where the line ends with the quote it opens with.
            var value = word[(equals + 1)..];
            var end = value.IndexOfAny(['\n', '\r', '\u2028', '\u2029']);

            value = end < 0 ? value : value[..end];

            if (value.Length > 1 && value[0] is '\'' or '"' && value.LastIndexOf(value[0]) is var close && close > 0)
            {
                value = value[1..close];
            }

            return $"{word[start..equals]}={value}";
        }

        return null;
    }

    /// <summary>Whether <paramref name="character"/> is a word character as JavaScript's <c>\w</c> reads one: an ASCII letter or digit, or an underscore.</summary>
    private static bool IsJavaScriptWordCharacter(char character) => char.IsAsciiLetterOrDigit(character) || character == '_';

    /// <summary>
    /// Whether cross-env rewrites <paramref name="word"/>, one of the command's words it runs, before it runs it, as cross-env 7
    /// does: a single quote it takes away, and a backslash before a <c>\</c> or a <c>'</c>, or before a <c>$</c> or a
    /// <c>"</c> (<see cref="CrossEnvRewritten"/>) - and, on Windows, a <c>$NAME</c> or <c>${NAME}</c> it puts the variable's
    /// value or nothing in place of.
    /// </summary>
    private static bool CrossEnvRewrites(string word)
    {
        for (var at = 0; at < word.Length; at++)
        {
            var next = at + 1 < word.Length ? word[at + 1] : '\0';

            if (word[at] == '\'' || (word[at] == '\\' && next is '\\' or '\'' or '$' or '"') || (word[at] == '$' && (next == '{' || IsJavaScriptWordCharacter(next))))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// <paramref name="word"/> as cross-env 7 rewrites each of the command's words before it runs it, by its pattern
    /// <c>\\\\|(\\)?'|([\\])(?=[$"\\])</c>: <c>\\</c> a backslash, <c>\'</c> a quote, a lone quote nothing, and a backslash
    /// before a <c>$</c> or a <c>"</c> nothing. A <c>$NAME</c> it rewrites on Windows stays, the variable it is to a shell.
    /// </summary>
    private static string CrossEnvRewritten(string word)
    {
        var rewritten = new System.Text.StringBuilder(word.Length);

        for (var at = 0; at < word.Length; at++)
        {
            var next = at + 1 < word.Length ? word[at + 1] : '\0';

            if (word[at] == '\\' && next is '\\' or '\'')
            {
                rewritten.Append(next);
                at++;
            }
            else if (!(word[at] == '\\' && next is '$' or '"') && word[at] != '\'')
            {
                rewritten.Append(word[at]);
            }
        }

        return rewritten.ToString();
    }

    /// <summary>
    /// The last of <paramref name="words"/> from <paramref name="from"/> on that cross-env rewrites before it runs it
    /// (<see cref="CrossEnvRewrites"/>), read from their end; null where it rewrites none.
    /// </summary>
    private static int? LastCrossEnvRewrites(IReadOnlyList<string> words, int from)
    {
        for (var at = words.Count - 1; at >= from; at--)
        {
            if (CrossEnvRewrites(words[at]))
            {
                return at;
            }
        }

        return null;
    }

    /// <summary>What cmake runs of its words (<see cref="CMakeRuns"/>).</summary>
    /// <param name="At">Where the command it runs begins among its words.</param>
    /// <param name="Pairs">The <c>NAME=VALUE</c> pairs <c>-E env</c> gives that command's environment.</param>
    /// <param name="Moved">The directory <c>-E chdir</c> starts it in, with the word that names it; null for the others.</param>
    private sealed record CMakeRun(int At, List<string> Pairs, (string Directory, int Word)? Moved);

    /// <summary>wsl's own options that take a value - the next word, or after an <c>=</c> - as WSL 2.7.14.0's help names them.</summary>
    private static readonly string[] WslValued = ["-d", "--distribution", "-u", "--user", "--cd", "--shell-type", "--distribution-id"];

    /// <summary>
    /// wsl's own options that manage its distributions or itself and run no command, as WSL 2.7.14.0's help names them:
    /// whatever words follow are theirs.
    /// </summary>
    private static readonly string[] WslManaging =
        ["--help", "--debug-shell", "--install", "--manage", "--mount", "--unmount", "--set-default-version", "--shutdown", "--status",
         "--uninstall", "--update", "--version", "-v", "--export", "--import", "--import-in-place", "--list", "-l", "--set-default", "-s",
         "--set-version", "--terminate", "-t", "--unregister"];

    /// <summary>
    /// Where the command wsl runs begins among its words, past its own options and each value they take, and whether its
    /// <c>-e</c> runs those words as they are rather than as its distribution's shell's command line; null where it runs no
    /// command - a distribution managed (<see cref="WslManaging"/>) - whichever user it starts the command as. The one reading of
    /// wsl's own options, each read by its whole spelling as WSL 2.7.14.0's help names it.
    /// </summary>
    /// <exception cref="NotSupportedException">A word with a dash names none of wsl's options, which wsl refuses or a later wsl may read as one of its own.</exception>
    private static (int At, bool Exec)? WslCommandAt(IReadOnlyList<string> words)
    {
        for (var at = 1; at < words.Count; at++)
        {
            var word = words[at];

            // -e runs its words as they are.
            if (word is "-e" or "--exec")
            {
                return (at + 1, true);
            }

            if (word == "--")
            {
                return (at + 1, false);
            }

            var equals = word.StartsWith("--", StringComparison.Ordinal) ? word.IndexOf('=', StringComparison.Ordinal) : -1;

            if (WslValued.Contains(equals < 0 ? word : word[..equals], StringComparer.Ordinal))
            {
                at += equals < 0 ? 1 : 0;
                continue;
            }

            if (word is "~" or "--system")
            {
                continue;
            }

            if (WslManaging.Contains(word, StringComparer.Ordinal))
            {
                return null;
            }

            if (word.StartsWith('-'))
            {
                throw new NotSupportedException($"'{word}' names no option of wsl's, which wsl refuses or a later wsl may read as one of its own, which this does not read");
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
}
