using DssHarness.Core.Git;
using DssHarness.Core.Text;

namespace DssHarness.Core.Agents.Policy;

/// <summary>
/// Reads a command whole: a runner's step or a set-up's line, an argument list, is flattened into the commands it runs,
/// each a list of words, however the command hides its program - and what it cannot read whole it refuses to read, so the
/// heavy check takes it as heavy by its program's name (<see cref="Execution.HeavyCommands"/>) and a set-up's confinement
/// refuses it (<see cref="SetUps.SetUpConfinement"/>).
/// </summary>
/// <remarks>
/// <para>
/// A shell string is split as the system's own shell splits it: on <c>;</c>, <c>&amp;&amp;</c>,
/// <c>||</c>, <c>|</c>, <c>&amp;</c>, line ends and a closing parenthesis nothing opened (a
/// <c>case</c> pattern's); the body of a command substitution (<c>$(...)</c>, backticks) and of a
/// subshell is read as commands of their own, and the shell's structural words - <c>if</c>,
/// <c>then</c>, <c>do</c>, <c>done</c> and the rest - never join a command; a line a backslash
/// continues is one line, <c>$'...'</c> is read with its escapes decoded, and a redirect's file is
/// a word with its operator before it (<c>&gt;out.txt</c>). The <c>NAME=value</c> words before a
/// program stay the command's own, its environment, and <c>env</c>'s, <c>cross-env</c>'s and <c>cmake -E env</c>'s pairs
/// become them; wrappers (<c>env</c>, <c>cross-env</c>, <c>nohup</c>, <c>time</c>, <c>timeout</c>, <c>nice</c>,
/// <c>xargs</c>, <c>command</c>, <c>builtin</c>, <c>exec</c>, <c>busybox</c> and <c>cmake -E</c>) are stripped with their own
/// options, each read by its own grammar - an option a whole grammar does not name refused, never read as the program, and a
/// word cross-env rewrites before it runs it refused - <c>cross-env-shell</c>'s words are the one command line it hands a
/// shell, read as a script is; a directory one starts its command in - <c>env -C</c>, as pwsh's
/// <c>-WorkingDirectory</c> - read as the <c>cd</c> before the command it is; <c>eval</c>'s words
/// are joined into the one script it runs, read as a script is; it goes into
/// <c>sh</c>/<c>bash</c>/<c>zsh -c</c> - and reads the words after the script as scripts too, for
/// the script may run them - into <c>cmd /c</c> and <c>/k</c> by cmd's own quoting, and into
/// <c>powershell</c>/<c>pwsh</c>'s <c>-Command</c> and a decoded <c>-EncodedCommand</c>, each by
/// any prefix PowerShell takes, by PowerShell's quoting; and a shell another program runs with
/// its script among its words (<c>find -exec sh -c ...</c>) is gone into as well.
/// </para>
/// <para>
/// What it cannot read whole it refuses, by a <see cref="NotSupportedException"/> naming why: a shell that reads its
/// script from its input, a program named by an expansion - a variable, a substitution, a pattern, a brace - and an
/// <c>xargs</c> that hands a shell its script from its input. What it does not see is said in help, not guessed at: the
/// inside of a script file a command runs, and a program another program runs from words that do not name it.
/// </para>
/// <para>
/// A program is matched by its name as this reads it - its last segment, a Windows program's end
/// (<c>.exe</c>, <c>.com</c>, <c>.cmd</c>, <c>.bat</c>, <c>.ps1</c>) folded away - without regard
/// to case, so a wrapper or a shell named in either case is read as one: what this reads as a
/// command that is not one can only make a command heavier, or a set-up's line refused, never the other way.
/// </para>
/// </remarks>
public static partial class CommandAnalysis
{
    /// <summary>
    /// The commands an argument list runs: the list as it is, and a script one of its words names
    /// gone into, its environment first where it carries one.
    /// </summary>
    /// <param name="argv">The command: a program and its arguments, never a shell string.</param>
    /// <param name="splitByItsProgram">
    /// Whether the program is handed its words as one command line that it splits itself, as every program on Windows
    /// is: a Cygwin or MSYS program, and one a C runtime's wildcard expansion is linked into, expands the patterns and
    /// the braces among its words as a shell would, so their characters are read as open ones. Elsewhere a program is
    /// handed its words as they are, and nothing expands them.
    /// </param>
    /// <param name="inputGiven">
    /// Whether the program is given an input this does not see, which a program that reads its script from its input would
    /// run (<see cref="AnalyzedCommand.InputGiven"/>).
    /// </param>
    /// <exception cref="NotSupportedException">The command holds what this does not read, named.</exception>
    public static IReadOnlyList<AnalyzedCommand> Commands(IReadOnlyList<string> argv, bool splitByItsProgram = false, bool inputGiven = true)
    {
        ArgumentNullException.ThrowIfNull(argv);

        return Uncut([.. Flattened(FromArgv(argv, splitByItsProgram, inputGiven)).Where(command => command.Whole.Count > 0)]);
    }

    /// <summary>
    /// The commands an argument list runs (<see cref="Commands(IReadOnlyList{string}, bool, bool)"/>), each program it names
    /// by a Windows short name read as the long name <paramref name="longNames"/> gives it (<see cref="LongNamed"/>).
    /// </summary>
    /// <param name="argv">The command: a program and its arguments, never a shell string.</param>
    /// <param name="splitByItsProgram">Whether the program is handed its words as one command line that it splits itself.</param>
    /// <param name="inputGiven">Whether the program is given an input this does not see.</param>
    /// <param name="longNames">
    /// The word a program named by a short name is read as, as the machine the command runs on names that program - the
    /// word itself where that machine gives no short names - or null where it names none it can find.
    /// </param>
    /// <exception cref="NotSupportedException">The command holds what this does not read, named.</exception>
    public static IReadOnlyList<AnalyzedCommand> Commands(IReadOnlyList<string> argv, bool splitByItsProgram, bool inputGiven, Func<string, string?> longNames)
    {
        ArgumentNullException.ThrowIfNull(longNames);

        var outer = LongNames.Value;
        LongNames.Value = longNames;

        try
        {
            return Commands(argv, splitByItsProgram, inputGiven);
        }
        finally
        {
            LongNames.Value = outer;
        }
    }

    /// <summary>
    /// What a command being flattened reads a program named by a Windows short name as (<see cref="LongNamed"/>): the reader
    /// <see cref="Commands(IReadOnlyList{string}, bool, bool, Func{string, string})"/> was given, for the flattening it makes;
    /// null where none was given, and then every program so named is refused.
    /// </summary>
    private static readonly AsyncLocal<Func<string, string?>?> LongNames = new();

    /// <summary>
    /// Whether <paramref name="word"/> names a program by a Windows short name (<see cref="WindowsNames.IsShortName"/>): its
    /// last segment, read as Windows reads a name (<see cref="WindowsNames.Trimmed"/>), a stem, a <c>~</c> and its number.
    /// </summary>
    private static bool ShortNamed(string word)
        => word.Contains('~', StringComparison.Ordinal) && WindowsNames.IsShortName(WindowsNames.Trimmed(LastSegment(word)));

    /// <summary>
    /// <paramref name="word"/>, a program a command runs, as the machine the command runs on names it: a Windows short name
    /// (<c>TERRAF~1</c>, <c>POWERS~1.EXE</c>) given as the long one it stands for, through the reader the flattening was given
    /// (<see cref="LongNames"/>), so every reading of a program - the heavy program it is, the shell it is, the wrapper it
    /// is - reads what runs; every other word as it is.
    /// </summary>
    /// <exception cref="NotSupportedException">The program is named by a short name whose long name is not found where it runs - or no reader was given - which this does not read.</exception>
    private static string LongNamed(string word)
    {
        if (!ShortNamed(word))
        {
            return word;
        }

        return LongNames.Value?.Invoke(word)
            ?? throw new NotSupportedException($"'{word}' names the program it runs by a Windows short name, whose long name is not found where the command runs, which this does not read");
    }

    /// <summary>
    /// Everything <paramref name="argv"/> hands on to run where a value would be read as what runs rather than as a value,
    /// as the reading of <see cref="Commands(IReadOnlyList{string}, bool, bool)"/> goes into it - read as a runner's step and
    /// a set-up's line are, given no input - each as it stood when it was handed on, in the order the reading meets it: every
    /// script it hands a shell to read, before any script that one runs in turn - <c>sh -c</c>'s and the words after it,
    /// which the script may run; <c>cmd /c</c>'s, <c>pwsh -Command</c>'s, <c>eval</c>'s; the command line ssh hands the
    /// remote shell, a git setting git runs, a variable naming a program another runs; and each script one of them runs in
    /// turn - and each script file a shell runs by its name (<c>bash x.sh</c>, <c>source x.sh</c>), and each script a shell
    /// whose grammar this does not read is handed, and its script file (<c>fish -c</c>, <c>csh x.csh</c>), which the reading
    /// of what runs refuses; each variable a command is given, by its name and, where the name chooses what runs, its value
    /// (<see cref="VariablesHanded"/>); then, for each command read, each word that may be the program it runs
    /// (<see cref="ProgramsAt"/>), with the words after it, and what each interpreter and package runner it runs is handed,
    /// by the one table of them (<see cref="InterpreterReadings"/>): the code it runs (<c>python -c</c>'s, <c>node -e</c>'s),
    /// and the script, module, package, command or program it runs, installs or loads, or where it takes that from
    /// (<c>node x.js</c>, <c>python -m x</c>, <c>node -r x</c>, <c>npm install x</c>, <c>php -c x</c>, <c>npx x</c>), and
    /// what a program one of them runs by its name runs in turn (<c>npx env FOO=1 node x</c>). What stands in one is what
    /// runs, whatever it holds.
    /// </summary>
    /// <param name="argv">The command: a program and its arguments, never a shell string.</param>
    /// <exception cref="NotSupportedException">
    /// The command holds what this does not read, named: a wrapper's, a runner's or an interpreter's option its grammar does
    /// not name among it, or a command of a closed one's it does not name.
    /// </exception>
    public static IReadOnlyList<HandedRun> Handed(IReadOnlyList<string> argv)
    {
        ArgumentNullException.ThrowIfNull(argv);

        var handed = new List<HandedRun>();

        foreach (var command in Flattened(FromArgv(argv, splitByItsProgram: false, inputGiven: false), handed.Add))
        {
            Uncut(command.Whole);
            handed.AddRange(ProgramsHanded(command.Words, command.Quoted));
            handed.AddRange(Interpreted(command));
        }

        return handed;
    }

    /// <summary>
    /// The reading of <paramref name="argv"/>, an argument list, as its steps: each word spelled as it stands - an argument
    /// list crosses no shell, so a variable, a substitution and a cmd percent in one are what they spell - but where its
    /// program splits its own command line (<paramref name="splitByItsProgram"/>), which may still expand a pattern or a
    /// brace in it, read as open.
    /// </summary>
    /// <exception cref="NotSupportedException">A word holds a NUL.</exception>
    private static IEnumerable<Step> FromArgv(IReadOnlyList<string> argv, bool splitByItsProgram, bool inputGiven)
    {
        Uncut(argv);

        IReadOnlyList<string> spelled = [.. argv.Select(word => string.Concat(word.Select(character
            => splitByItsProgram && ExpandedByItsProgram.Contains(character) ? WordQuoting.Open : WordQuoting.Literal)))];

        return FromWords(argv, spelled, [], [], inputGiven: inputGiven);
    }

    /// <summary>
    /// The characters a program that splits its own command line expands, as Cygwin's and MSYS's runtimes do and a C
    /// runtime's wildcard expansion: a pattern's - <c>*</c>, <c>?</c>, a bracket - and a brace's with its commas.
    /// </summary>
    private const string ExpandedByItsProgram = "*?[]{},";

    /// <summary>
    /// The characters that name a program by a pattern however they are quoted: PowerShell's call operator finds the
    /// program a quoted path names by its wildcards (<c>&amp; 'C:\Git\cmd\gi?.exe'</c> runs git), and no program's own
    /// name holds one.
    /// </summary>
    private const string ProgramPatterns = "*?[]";

    /// <summary>
    /// The commands a shell string runs, however it hides them: the reading a script a shell runs is given
    /// (<see cref="FromScript"/>), whole. No command of the tool's is a shell string; this reads one alone, as the
    /// reader's own rows ask it.
    /// </summary>
    /// <param name="shell">One string the system's own shell would run.</param>
    /// <exception cref="NotSupportedException">The command holds what this does not read, named.</exception>
    internal static IReadOnlyList<AnalyzedCommand> Commands(string shell)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(shell);
        Uncut([shell]);

        return Uncut([.. Flattened(FromScript(shell, [])).Where(command => command.Whole.Count > 0)]);
    }

    /// <summary>
    /// Refuses <paramref name="words"/> where one holds a NUL: the system hands a program its name and its arguments cut
    /// at the first, so the command that would run is not the one read here.
    /// </summary>
    /// <exception cref="NotSupportedException">A word holds a NUL.</exception>
    private static void Uncut(IEnumerable<string> words)
    {
        if (words.Any(word => word.Contains('\0', StringComparison.Ordinal)))
        {
            throw new NotSupportedException("it holds a NUL, where the system cuts what a program is handed, which this does not read");
        }
    }

    /// <summary>
    /// <paramref name="commands"/>, refused where a word of one holds a NUL: a word as given holds none, but one a
    /// script decodes may - <c>$'push\x00'</c> is <c>push</c> to the shell that runs it.
    /// </summary>
    /// <exception cref="NotSupportedException">A word holds a NUL.</exception>
    private static IReadOnlyList<AnalyzedCommand> Uncut(IReadOnlyList<AnalyzedCommand> commands)
    {
        Uncut(commands.SelectMany(command => command.Whole));
        return commands;
    }

    /// <summary>
    /// Whether <paramref name="word"/> is an assignment the shell reads before a command -
    /// <c>NAME=value</c> or <c>NAME+=value</c>, which adds to the name's value, a name of letters,
    /// digits and underscores that begins with no digit - which gives the command its environment.
    /// </summary>
    public static bool IsAssignment(string word)
    {
        ArgumentNullException.ThrowIfNull(word);

        var name = word.Contains('=', StringComparison.Ordinal) ? AssignedName(word) : string.Empty;

        return name.Length > 0
            && (char.IsAsciiLetter(name[0]) || name[0] == '_')
            && name.All(character => char.IsAsciiLetterOrDigit(character) || character == '_');
    }

    /// <summary>The name an assignment sets: before its <c>=</c>, a <c>+=</c>'s <c>+</c> no part of it.</summary>
    internal static string AssignedName(string assignment)
    {
        var name = assignment.Split('=', 2)[0];

        return name.EndsWith('+') ? name[..^1] : name;
    }

    /// <summary>
    /// The assignments a command makes for what runs with it and after it, each as <c>NAME=value</c>: its own
    /// environment's, and what its program declares - an export or a declaration of its kind, cmd's <c>set</c> (its
    /// value the rest of its line), fish's <c>set</c>, csh's <c>setenv</c> and <c>setx</c> (a name, then its value),
    /// PowerShell's <c>Set-Item</c>, <c>New-Item</c>, <c>Set-Content</c> and <c>Add-Content</c> of an <c>env:</c>
    /// item, and its <c>Copy-Item</c>, <c>Move-Item</c> and <c>Rename-Item</c> onto one (<see cref="ItemMovers"/>),
    /// whose value this cannot see.
    /// </summary>
    internal static IReadOnlyList<string> Declarations(IReadOnlyList<string> words, IReadOnlyList<string>? quoted = null)
    {
        quoted ??= [];
        var environment = EnvironmentOf(words);
        var declared = words.Take(environment).ToList();

        if (environment == words.Count)
        {
            return declared;
        }

        var program = Name(words[environment]);

        // Each program's naming words only: an export's and its kind's assignments, a set's one name (its '--' ends the
        // search, for what follows is a positional, not a name), and an item cmdlet's env: references (never a -Value or
        // a path that names no env: item). The expansion is read where the shell would make it: a name in quotes is a
        // name, not one a variable gave - each word's quoting taken by where it stands, before any word is passed over.
        // The words past the program are read only where a program's own naming could be among them: no other program's
        // words are copied for a question none of them answers.
        var naming = Is(program, "export", "declare", "typeset", "local", "readonly");
        var setting = Is(program, "set", "setenv", "setx");
        var items = Is(program, ["Set-Item", "si", "New-Item", "ni", "Set-Content", "sc", "Add-Content", "ac", .. ItemMovers]);
        List<string> rest = naming || setting || items ? [.. words.Skip(environment + 1)] : [];

        if (naming || setting || items)
        {
            var placed = rest.Select((word, index) => (Word: word, Quoted: At(quoted, environment + 1 + index))).ToList();
            var named = naming
                ? placed.Where(each => DeclaredName(each.Word) is { } name && Expansion(name, Within(each.Word, each.Quoted, name)) is not null)
                : setting
                    ? placed.TakeWhile(each => each.Word != "--").Where(each => !each.Word.StartsWith('-') && !each.Word.StartsWith('/')).Take(1)
                        .Where(each => Expansion(AssignedName(each.Word), Within(each.Word, each.Quoted, AssignedName(each.Word))) is not null)
                : items
                    ? placed.Where(each => EnvironmentReference.Match(each.Word) is { Success: true } reference
                        && Expansion(reference.Groups["name"].Value, Within(each.Word, each.Quoted, reference.Groups["name"].Value)) is not null)
                : [];

            if (named.Select(each => each.Word).FirstOrDefault() is { } unread)
            {
                var name = setting ? AssignedName(unread)
                    : EnvironmentReference.Match(unread) is { Success: true } reference ? reference.Groups["name"].Value
                    : DeclaredName(unread)!;

                throw new NotSupportedException($"'{unread}' declares a name {Expansion(name)} gives, which this does not read");
            }
        }

        if (naming)
        {
            declared.AddRange(words.Skip(environment + 1).Where(IsAssignment));
        }
        else if (setting && words.Skip(environment + 1).TakeWhile(word => word != "--").ToList() is var named
            && named.FindIndex(word => !word.StartsWith('-') && !word.StartsWith('/')) is var at and >= 0)
        {
            declared.Add(named[at].Contains('=', StringComparison.Ordinal)
                ? string.Join(' ', named.Skip(at))
                : $"{named[at]}={string.Join(' ', named.Skip(at + 1))}");
        }
        else if (Is(program, [.. ItemMovers]))
        {
            // An item copied, moved or renamed onto the env: drive takes a value this cannot see.
            for (var index = 0; index < rest.Count; index++)
            {
                if (EnvironmentItem.Match(rest[index]) is { Success: true } moved)
                {
                    declared.Add($"{moved.Groups["name"].Value}=${{PSVALUE}}");

                    if (Is(program, "Rename-Item", "rni", "ren") && rest.Skip(index + 1).FirstOrDefault(word => !word.StartsWith('-')) is { } renamed)
                    {
                        declared.Add($"{renamed}=${{PSVALUE}}");
                    }
                }
            }
        }
        else if (Is(program, "Set-Item", "si", "New-Item", "ni", "Set-Content", "sc", "Add-Content", "ac")
            && rest.FindIndex(word => EnvironmentItem.IsMatch(word)) is var item and >= 0)
        {
            // Its value is -Value's (any prefix of it PowerShell takes, glued after a ':' too), else the next word given.
            var valued = rest.FindIndex(word => word.Length > 2 && word.Split(':', 2)[0] is var parameter
                && "-value".StartsWith(parameter, StringComparison.OrdinalIgnoreCase) && parameter.Length > 2);
            var value = valued < 0 ? rest.Skip(item + 1).FirstOrDefault(word => !word.StartsWith('-'))
                : rest[valued].Contains(':', StringComparison.Ordinal) ? rest[valued].Split(':', 2)[1]
                : valued + 1 < rest.Count ? rest[valued + 1]
                : null;

            declared.Add($"{EnvironmentItem.Match(rest[item]).Groups["name"].Value}={value}");
        }

        return declared;
    }

    /// <summary>Windows PowerShell's parameters that take a value, but its command's, its file's and its version's, which are read apart.</summary>
    private static readonly string[] WindowsPowerShellValued =
        ["psconsolefile", "inputformat", "outputformat", "windowstyle", "configurationname", "executionpolicy", "ep", "encodedarguments", "ea"];

    /// <summary>Windows PowerShell's switches.</summary>
    private static readonly string[] WindowsPowerShellSwitches = ["nologo", "noexit", "sta", "mta", "noprofile", "noninteractive"];

    /// <summary>
    /// pwsh's parameters that take a value, by any prefix of them - but its command's, its file's, its version's and its
    /// working directory's, which are read apart - each with the short names pwsh gives it.
    /// </summary>
    private static readonly string[] PwshValued =
        ["configurationname", "configurationfile", "custompipename", "executionpolicy", "ep", "inputformat", "if", "outputformat", "of",
         "settingsfile", "windowstyle", "encodedarguments", "ea"];

    /// <summary>Whether <paramref name="parameter"/>, as <see cref="PowerShellParameter"/> reads it, is pwsh's <c>-WorkingDirectory</c>: <c>wd</c>, or a prefix of it from <c>wo</c>.</summary>
    private static bool IsWorkingDirectory(string parameter)
        => parameter == "wd" || (parameter.Length >= 2 && "workingdirectory".StartsWith(parameter, StringComparison.Ordinal));

    /// <summary>
    /// The name of the PowerShell parameter <paramref name="word"/> gives, in lower case, as powershell and pwsh read one:
    /// after its <c>-</c>, its <c>/</c> or its <c>--</c>; null where the word is no parameter.
    /// </summary>
    private static string? PowerShellParameter(string word)
        => word.StartsWith("--", StringComparison.Ordinal) ? word[2..].ToLowerInvariant()
            : word.StartsWith('-') || word.StartsWith('/') ? word[1..].ToLowerInvariant()
            : null;

    /// <summary>
    /// The directories powershell's or pwsh's <c>-WorkingDirectory</c> names among <paramref name="words"/> (<c>-wd</c>, any
    /// prefix of it from <c>-wo</c>, its value the next word or glued after a <c>:</c>): sought among every word, past where
    /// its command begins too, so a place it may start in is never missed.
    /// </summary>
    private static List<(string Directory, int Word)> PowerShellDirectories(IReadOnlyList<string> words)
    {
        var directories = new List<(string Directory, int Word)>();

        for (var at = 1; at < words.Count; at++)
        {
            if (PowerShellParameter(words[at]) is not { } parameter)
            {
                continue;
            }

            var named = parameter.Split(':', 2);

            if (IsWorkingDirectory(named[0]))
            {
                if ((named.Length == 2 ? words[at].Split(':', 2)[1] : words.ElementAtOrDefault(at + 1)) is { } directory)
                {
                    directories.Add((directory, named.Length == 2 ? at : at + 1));
                }
            }
        }

        return directories;
    }

    /// <summary>PowerShell's cmdlets that copy, move or rename an item, with their aliases.</summary>
    private static readonly string[] ItemMovers = ["Copy-Item", "cpi", "copy", "Move-Item", "mi", "move", "Rename-Item", "rni", "ren"];

    /// <summary>The name a declaring command's word may set: before its <c>=</c>, or the word itself where it is no option.</summary>
    private static string? DeclaredName(string word)
        => word.Contains('=', StringComparison.Ordinal) ? AssignedName(word)
            : word.StartsWith('-') || word.StartsWith('/') ? null
            : word;

    /// <summary>
    /// An item of PowerShell's <c>env:</c> drive - <c>env:NAME</c>, <c>Env:\NAME</c>, by its provider's name
    /// (<c>Environment::NAME</c>, <c>Microsoft.PowerShell.Core\Environment::NAME</c>) - a parameter's name glued before it too.
    /// </summary>
    private static readonly System.Text.RegularExpressions.Regex EnvironmentItem = LinearRegex.Compile(@"^(?:-[A-Za-z]+:)?(?:env:|(?:Microsoft\.PowerShell\.Core\\)?Environment::)[\\/]?(?<name>[A-Za-z_][A-Za-z0-9_]*)$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    /// <summary>
    /// A word that references PowerShell's <c>env:</c> drive, by the drive or its provider's name, its <c>name</c>
    /// whatever follows - a wildcard or an expansion among it, where an item cmdlet names an env: item by one this
    /// cannot see.
    /// </summary>
    private static readonly System.Text.RegularExpressions.Regex EnvironmentReference = LinearRegex.Compile(@"^(?:-[A-Za-z]+:)?(?:env:|(?:Microsoft\.PowerShell\.Core\\)?Environment::)[\\/]?(?<name>.+)$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    /// <summary>How many of a command's first words are its environment: the assignments before its program.</summary>
    /// <param name="words">One command's words, as <see cref="AnalyzedCommand.Words"/> holds them.</param>
    public static int EnvironmentOf(IReadOnlyList<string> words)
    {
        ArgumentNullException.ThrowIfNull(words);

        var at = 0;

        while (at < words.Count && IsAssignment(words[at]))
        {
            at++;
        }

        return at;
    }

    /// <summary>
    /// Each <c>key=value</c> clone's own <c>-c</c> or <c>--config</c> sets, in every form git takes
    /// (the value glued or the next word): the configuration clone writes into the new repository,
    /// read as a global <c>-c</c>'s is. None where <paramref name="subcommand"/> is not a clone.
    /// </summary>
    /// <param name="words">A git command's words, its program first.</param>
    /// <param name="subcommand">Where the subcommand stands among the words.</param>
    private static IEnumerable<string> CloneKeyValues(IReadOnlyList<string> words, int subcommand)
    {
        if (subcommand >= words.Count || !Is(Name(words[subcommand]), "clone"))
        {
            yield break;
        }

        for (var at = subcommand + 1; at < words.Count; at++)
        {
            if (GitOptionValue(words, at, ["config"], "c", gluedOnly: false) is { } found)
            {
                yield return found.Value;
                at = found.Next - 1;
            }
        }
    }

    /// <summary>The ends of a Windows program's name that are folded away: what Windows finds a command by.</summary>
    internal static readonly IReadOnlyList<string> ProgramEnds = [".exe", ".com", ".cmd", ".bat", ".ps1", ".dll"];

    /// <summary>
    /// The word as a program's name, as Windows reaches a program by it: its last segment read as Windows reads a name
    /// along a path - its trailing dots and spaces and an NTFS stream's suffix gone (<see cref="WindowsNames.Trimmed"/>), so
    /// <c>git.exe.</c> and <c>"git.exe "</c> are the git they run - with a Windows program's end folded away. Read so on
    /// every system, as both separators are: a Windows spelling is read on Linux too, and a name read as one it is not can
    /// only make it heavier or refused. A short name Windows gives a program (<c>TERRAF~1</c>) is read where the
    /// command is flattened, as the long name the machine it runs on gives it (<see cref="LongNamed"/>).
    /// </summary>
    internal static string Name(string word)
    {
        if (string.IsNullOrWhiteSpace(word))
        {
            return word;
        }

        var name = WindowsNames.Trimmed(LastSegment(word));

        return ProgramEnds.FirstOrDefault(end => name.Length > end.Length && name.EndsWith(end, StringComparison.OrdinalIgnoreCase)) is { } folded
            ? name[..^folded.Length]
            : name;
    }

    /// <summary>
    /// The last segment of <paramref name="word"/>, as a program's name is read from it (<see cref="Name"/>): either separator
    /// ends a directory, whichever system this runs on - a Windows path is read on Linux too - and an '@' before it only keeps
    /// cmd from echoing the command - wherever cmd reads one, after an if's condition too - and is no part of the name.
    /// </summary>
    private static string LastSegment(string word) => word.TrimStart('@').TrimEnd('/', '\\').Replace('\\', '/').Split('/')[^1];

    /// <summary>
    /// The words <paramref name="word"/> stands for once the shell expands its braces - <c>{a,b}c</c>
    /// is <c>ac</c> and <c>bc</c> - so a path spelled in braces is each path it spells; the word alone
    /// where it holds none. Every word it spells, however many, given one at a time: a caller that stops at the first it
    /// refuses spells no more, and nothing is held but the words still waiting to be spelled. A question every spelling
    /// answers alike is asked of the word's pattern instead (<see cref="WordPattern.Braces"/>).
    /// </summary>
    internal static IEnumerable<string> BraceExpansions(string word)
    {
        ArgumentNullException.ThrowIfNull(word);

        var pending = new Stack<string>([word]);

        while (pending.TryPop(out var current))
        {
            if (BraceGroup(current) is not { } group)
            {
                yield return current;
                continue;
            }

            foreach (var alternative in group.Alternatives)
            {
                pending.Push(current[..group.Open] + alternative + current[(group.Close + 1)..]);
            }
        }
    }

    /// <summary>
    /// The first brace group of a word that holds a comma at its own level, and its alternatives;
    /// null where it holds none. Read in one pass, every brace matched by a stack, so no word's
    /// length makes it slow.
    /// </summary>
    internal static (int Open, int Close, IReadOnlyList<string> Alternatives)? BraceGroup(string word)
    {
        var open = new Stack<(int At, List<int> Commas)>();
        (int Open, int Close, List<int> Commas)? first = null;

        for (var at = 0; at < word.Length; at++)
        {
            if (word[at] == '{')
            {
                open.Push((at, []));
            }
            else if (word[at] == ',' && open.Count > 0)
            {
                open.Peek().Commas.Add(at);
            }
            else if (word[at] == '}' && open.Count > 0)
            {
                var (opened, commas) = open.Pop();

                if (commas.Count > 0 && (first is null || opened < first.Value.Open))
                {
                    first = (opened, at, commas);
                }
            }
        }

        if (first is not { } group)
        {
            return null;
        }

        var alternatives = new List<string>();
        var start = group.Open + 1;

        foreach (var comma in group.Commas)
        {
            alternatives.Add(word[start..comma]);
            start = comma + 1;
        }

        alternatives.Add(word[start..group.Close]);
        return (group.Open, group.Close, alternatives);
    }

    /// <summary>
    /// The commands the words run, the words' own command among them: its environment kept before
    /// it, wrappers stripped, a script one of the words names gone into - at the program, and at a
    /// shell another program runs - an <c>eval</c> read as the script it is, and the value of a
    /// variable that names a program another runs (<c>GIT_PAGER</c>, <c>EDITOR</c>) read as the
    /// script it is. The redirects the shell makes for the words stay with the command they are made for, or a command
    /// of their own where the words' own is gone into, so the files they name are decided. A script the words' program
    /// runs reads the input the program does: the one around it (<paramref name="inputGiven"/>), or its own redirect's.
    /// </summary>
    private static IEnumerable<Step> FromWords(IReadOnlyList<string> words, IReadOnlyList<string> quoted, IReadOnlyList<ShellRedirect> redirects, IReadOnlyList<string> environment, bool inputGiven = true)
    {
        // What a script the program runs reads as its input: what the program is given around it, or by its own redirect.
        var scriptsInput = inputGiven || redirects.Any(redirect => redirect.Descriptor == 0);

        // Each word with how its characters stand to the shell, kept in step: a word whose spelling was not kept - a
        // mask short of it - reads as wholly open, refused as an expansion rather than quietly passed.
        IReadOnlyList<string> masks = quoted;

        if (masks.Count < words.Count)
        {
            masks = [.. masks, .. Enumerable.Repeat(string.Empty, words.Count - masks.Count)];
        }

        // The words and their masks from here on are views over the command's own, each wrapper stripped by moving where
        // they begin, never by a copy: so stripping is linear in the words, however many wrappers stand in them.
        words = CommandWords.From(words, 0);
        masks = CommandWords.From(masks, 0);

        // Each program the words run - their own, each wrapper's and each runner's, every word past one whose own words this
        // cannot read (ProgramsAt) - is read as the machine it runs on names it, a Windows short name as its long one, and
        // none of them may be named by what the shell expands: the reading of a program holds at every one of them, never at
        // the command's own alone (setsid $(echo git) push).
        (words, masks) = ProgramsRead(words, masks);

        // The assignments this level gives, whose program-valued names run their values.
        var given = new List<string>();

        // The command's environment, added to in place as each level gives it more.
        var assignments = new List<string>(environment);
        environment = assignments;

        // Whether the words a cross-env runs were read for what it rewrites: each wrapper after it runs a part of them.
        var rewritesRead = false;

        // Each wrapper is stripped in turn, here rather than by going into it, so no length of wrappers overflows the
        // stack, however many there are.
        while (true)
        {
            // The assignments before the program are the command's environment, carried to what it runs.
            var assigned = EnvironmentOf(words);

            if (assigned > 0)
            {
                for (var at = 0; at < assigned; at++)
                {
                    given.Add(words[at]);
                    assignments.Add(words[at]);
                }

                words = CommandWords.From(words, assigned);
                masks = CommandWords.From(masks, assigned);
            }

            if (words.Count == 0)
            {
                // Assignments alone run nothing; they stay a command of their own, with the redirects the
                // shell makes for them, so the places they name are read, and a program one names is read.
                if (environment.Count > 0 || redirects.Count > 0)
                {
                    yield return Step.Of(new AnalyzedCommand(environment, redirects) { InputGiven = inputGiven });
                }

                yield return Step.Into(ProgramsNamed(given, environment));
                yield break;
            }

            var name = Name(words[0]);

            // A program that starts what it runs in another directory - env -C, pwsh -WorkingDirectory - moves it there
            // first, as a cd before it would.
            foreach (var directory in MovesOf(words))
            {
                yield return Step.Of(Moved(directory));
            }

            // cross-env-shell's pairs are the environment of the command line it hands a shell, as env's are its command's.
            if (Is(name, "cross-env-shell"))
            {
                foreach (var pair in CrossEnvSetters(words).Pairs)
                {
                    given.Add(pair);
                    assignments.Add(pair);
                }
            }

            // cross-env rewrites the words of the command it runs (CrossEnvRewrites), which this does not read: a word it would
            // rewrite is refused - read once for every cross-env the command stands in, the words after the first one's a
            // part of those it read.
            if (!rewritesRead && Is(name, "cross-env"))
            {
                if (LastCrossEnvRewrites(words, CrossEnvSetters(words).At) is { } rewritten)
                {
                    throw new NotSupportedException($"cross-env rewrites '{words[rewritten]}' before it runs it - a quote or a backslash taken away, a variable's value put in place - which this does not read");
                }

                rewritesRead = true;
            }

            // A script the command names, gone into: sh -c 'a && b' and the words after its script, a
            // here-string or here-document a shell reads, cmd /c a & b, powershell -Command and a
            // decoded -EncodedCommand, trap's, watch's, script's and flock's command line, and cross-env-shell's.
            var files = new List<string>();
            IReadOnlyList<string>? scripts;
            GrammarUnreadException? unread = null;

            try
            {
                scripts = Into(name, words, masks, redirects, program: true, inputGiven: inputGiven, files);
            }
            catch (GrammarUnreadException caught)
            {
                scripts = null;
                unread = caught;
            }

            // A shell whose grammar this does not read (fish, csh): refused for what runs, each place its words hand it its
            // script named for what a command hands on.
            if (unread is not null)
            {
                yield return Step.Refusing(unread.Message, unread.Places);
                yield return Step.Into(ProgramsNamed(given, environment));
                yield break;
            }

            // A script file it runs by its name, unseen here: the word names what runs.
            foreach (var file in files)
            {
                yield return Step.Naming(new HandedRun(file, name, $"the script '{name}' runs"));
            }

            if (scripts is not null)
            {
                if (redirects.Count > 0)
                {
                    yield return Step.Of(new AnalyzedCommand([], redirects));
                }

                yield return Step.Into(GoneInto(scripts, environment, scriptsInput));
                yield return Step.Into(ProgramsNamed(given, environment));
                yield break;
            }

            // env -S takes a command line of its own, which it splits into the words of the command it
            // runs, the words after it among them - its own options among them, read as env reads them.
            if (Is(name, "env") && SplitString(words) is { } split)
            {
                yield return Step.Into(FromWords(SplitInto(split), [], redirects, environment, inputGiven), WordsKey(words));
                yield break;
            }

            // eval joins its arguments into one script and runs that (PowerShell's Invoke-Expression is its reader's own).
            if (Is(name, "eval"))
            {
                if (redirects.Count > 0)
                {
                    yield return Step.Of(new AnalyzedCommand([], redirects));
                }

                // eval's script runs in the shell that reads it.
                if (words.Count > 1)
                {
                    yield return Step.Into(GoneInto([string.Join(' ', words.Skip(1))], environment, scriptsInput));
                }

                yield break;
            }

            // Wrappers, with their own options and values, stripped until a command is left; env's
            // pairs become the command's environment.
            if (Stripped(name, words, masks) is not { } stripped)
            {
                break;
            }

            // A pair whose name no shell's assignment spells (env's BASH_FUNC_x%%=...) is read for what its value runs, as
            // every pair is, but stands among no command's assignments, which the shell's own grammar spells.
            given.AddRange(stripped.Pairs);
            assignments.AddRange(stripped.Pairs.Where(IsAssignment));
            (words, masks) = (stripped.Words, stripped.Quoted);
        }

        // The program the stripped wrappers leave, as each program the words run was read (ProgramsRead): what xargs fills in
        // from its input stands there as an expansion too.
        if (Expansion(words[0], Opened(words[0], masks.Count > 0 ? masks[0] : null, ProgramPatterns)) is { } expansion)
        {
            throw new NotSupportedException($"'{words[0]}' names the program it runs by {expansion}, which this does not read");
        }

        // An alias gives a name a command line run in its place, which a later command names by the alias alone.
        if ((Is(Name(words[0]), "alias") && words.Skip(1).Any(word => word.Contains('=', StringComparison.Ordinal)))
            || (Is(Name(words[0]), "Set-Alias", "New-Alias", "sal", "nal") && words.Count > 1))
        {
            throw new NotSupportedException($"'{string.Join(' ', words)}' gives a name a command run in its place, which this does not read");
        }

        // set, or shopt -o, turning on an option that changes what the words of the commands after it run; and a library
        // enable -f loads a builtin from, named by what the shell expands.
        TurnsOnWhatRuns(words);
        BuiltinLibraries(words, masks);

        // A program a program that runs its words starts in another directory - stdbuf's env -C, setsid's tar -C - moves the
        // command's paths there, before the command is read.
        for (var at = 1; at < words.Count && RunsAt(words, at); at++)
        {
            if (MayMove(words[at]))
            {
                foreach (var directory in MovesOf(CommandWords.From(words, at)))
                {
                    yield return Step.Of(Moved(directory));
                }
            }
        }

        yield return Step.Of(new AnalyzedCommand(
            environment.Count == 0 ? words : [.. environment, .. words],
            redirects,
            environment.Count == 0 ? masks : [.. environment.Select(_ => string.Empty), .. masks])
        {
            InputGiven = inputGiven,
        });

        // A program another runs by a variable: the environment's own, and what the command
        // declares (Declarations).
        yield return Step.Into(ProgramsNamed([.. given, .. Declarations(words, masks)], environment));

        // A program git's own settings name, which git runs through the shell: core.pager, core.sshCommand, an
        // alias's '!' line, as the variables above are read.
        if (GitWords(words) is { } git && GitSettingScripts(git, environment) is { Count: > 0 } settings)
        {
            yield return Step.Into(GoneInto(settings, environment));
        }

        // The command line gh alias set gives a name, which a later command calls by that name alone.
        if (GhAliasScript(words) is { } aliased)
        {
            yield return Step.Into(GoneInto([aliased], environment));
        }

        // A command the program runs with words it fills in as it runs it - find -exec, fd -x, rg
        // --pre, parallel - is a command of its own, those words expansions, reading the program's input.
        foreach (var executed in Executed(words))
        {
            yield return Step.Into(FromWords(executed, [], redirects, environment, inputGiven), WordsKey(executed));
        }

        // The command lines the program runs besides being run itself - sed's e, ssh's remote command, wsl's, at's job -
        // each a script of its own.
        foreach (var script in ScriptsItRuns(words, masks, redirects, program: true, inputGiven))
        {
            yield return Step.Into(GoneInto([script], environment, scriptsInput));
        }

        // The last word a cross-env a runner starts would rewrite, read once for every such cross-env (CrossEnvRewrites).
        int? rewrittenAt = null;

        // A shell another program runs with its script among the command's words - find -exec,
        // ssh, watch - is gone into too: what it runs is a command of its own. The words from each
        // word on are a view over the command's own, never a copy: a command of many words is read
        // at each of them without a list as long as the command made for each.
        for (var at = 1; at < words.Count; at++)
        {
            var rest = CommandWords.From(words, at);
            var restMasks = CommandWords.From(masks, at);

            // A cross-env a program that runs its words starts rewrites the words of its command as the command's own does.
            if (RunsAt(words, at) && Is(Name(words[at]), "cross-env"))
            {
                rewrittenAt ??= LastCrossEnvRewrites(words, 1) ?? -1;

                if (rewrittenAt > at)
                {
                    throw new NotSupportedException($"cross-env rewrites '{words[rewrittenAt.Value]}' before it runs it - a quote or a backslash taken away, a variable's value put in place - which this does not read");
                }
            }

            // A program a program that runs its words starts runs its command lines as well (setsid ssh host 'x').
            if (RunsAt(words, at))
            {
                foreach (var script in ScriptsItRuns(rest, restMasks, redirects, program: true, inputGiven))
                {
                    yield return Step.Into(GoneInto([script], environment, scriptsInput));
                }
            }

            // A shell a program that runs its words starts is a command's own (setsid sh, wsl -e sh): one that reads its
            // script from its input is refused as the command's own is, and each script file it runs by its name names what
            // runs, as the command's own does (setsid bash x.sh).
            var runs = RunsAt(words, at);
            var innerFiles = runs ? new List<string>() : null;
            IReadOnlyList<string>? innerScripts;
            GrammarUnreadException? innerUnread = null;

            try
            {
                innerScripts = Into(Name(words[at]), rest, restMasks, redirects, program: runs, inputGiven: inputGiven, innerFiles);
            }
            catch (GrammarUnreadException caught)
            {
                innerScripts = null;
                innerUnread = caught;
            }

            foreach (var file in innerFiles ?? [])
            {
                yield return Step.Naming(new HandedRun(file, Name(words[at]), $"the script '{Name(words[at])}' runs"));
            }

            if (innerUnread is not null)
            {
                yield return Step.Refusing(innerUnread.Message, innerUnread.Places);
            }
            else if (innerScripts is not null)
            {
                yield return Step.Into(GoneInto(innerScripts, environment, scriptsInput));
            }
            else if (Is(Name(words[at]), "env") && SplitString(rest) is { } innerSplit)
            {
                yield return Step.Into(FromWords(SplitInto(innerSplit), [], redirects, environment, inputGiven), WordsKey(rest));
            }
        }
    }

    /// <summary>
    /// <paramref name="words"/> and their masks with each program they run (<see cref="ProgramsAt"/>) read as a program is
    /// read: named by a Windows short name, as the long name the machine it runs on gives it (<see cref="LongNamed"/>) - read
    /// so as the walk of the programs reaches it, so a wrapper or a runner named so is walked through as what it is - and
    /// refused where the shell expands what names it - a variable, a substitution, a brace - or a pattern's characters do,
    /// whatever quotes stand around them (<see cref="ProgramPatterns"/>). The one reading of what names a program, held at each
    /// program the words run: the command's own, each wrapper's and each runner's, and every word past one whose own words
    /// this cannot read. The words as they were where no program is named by a short name; else one copy of them, each
    /// such program's word its long name, its characters literal.
    /// </summary>
    /// <exception cref="NotSupportedException">A program is named by what this does not read, named.</exception>
    private static (IReadOnlyList<string> Words, IReadOnlyList<string> Quoted) ProgramsRead(IReadOnlyList<string> words, IReadOnlyList<string> masks)
    {
        Dictionary<int, string>? renamed = null;

        string Renamed(int at, string word)
        {
            var named = LongNamed(word);

            if (!ReferenceEquals(named, word))
            {
                (renamed ??= [])[at] = named;
            }

            return named;
        }

        foreach (var at in ProgramsAt(words, masks, Renamed).Order())
        {
            // A word past one whose own words this cannot read was never walked through: it is read here.
            if ((renamed is not null && renamed.ContainsKey(at)) || !ReferenceEquals(Renamed(at, words[at]), words[at]))
            {
                continue;
            }

            if (Expansion(words[at], Opened(words[at], masks[at], ProgramPatterns)) is { } expansion)
            {
                throw new NotSupportedException($"'{words[at]}' names the program it runs by {expansion}, which this does not read");
            }
        }

        if (renamed is not { } names)
        {
            return (words, masks);
        }

        return (
            [.. words.Select((word, at) => names.TryGetValue(at, out var named) ? named : word)],
            [.. masks.Select((mask, at) => names.TryGetValue(at, out var named) ? new string(WordQuoting.Literal, named.Length) : mask)]);
    }

    /// <summary>
    /// The names whose value is a program another runs through the shell - git's pager, editor,
    /// ssh, askpass and proxy, its external diff, gh's editor, pager and browser, the pager,
    /// editor and browser any program runs, and the command bash runs before each prompt: set for
    /// a command, each runs a command of the setter's choosing, read as the script it is.
    /// </summary>
    private static readonly string[] ProgramValued =
    [
        "GIT_PAGER", "GIT_EDITOR", "GIT_SEQUENCE_EDITOR", "GIT_SSH", "GIT_SSH_COMMAND", "GIT_ASKPASS", "GIT_PROXY_COMMAND",
        "GIT_EXTERNAL_DIFF", "GH_EDITOR", "GH_PAGER", "GH_BROWSER", "PAGER", "EDITOR", "VISUAL", "BROWSER", "SSH_ASKPASS", "MANPAGER",
        "PROMPT_COMMAND",
    ];

    /// <summary>
    /// The texts a shell expands as a double quote's - its substitutions run - each read as that text: bash's prompts
    /// (<c>PS0</c>, <c>PS1</c>, <c>PS2</c>, and <c>PS4</c>, which it expands before each command it traces under xtrace, which
    /// <c>-x</c> or <c>SHELLOPTS</c> turns on), as bash 5.3's manual says under PROMPTING and Shell Variables; <c>PS3</c>, the
    /// prompt of <c>select</c>, and zsh's own names of its prompts (<c>PROMPT</c> to <c>PROMPT4</c>, <c>RPROMPT</c>,
    /// <c>RPROMPT2</c>, <c>RPS1</c>, <c>RPS2</c>, <c>SPROMPT</c>), which zsh's PROMPT_SUBST expands so, as zsh's zshparam(1)
    /// and zshmisc(1) EXPANSION OF PROMPT SEQUENCES say; and <c>MAILPATH</c>'s messages, which bash and ksh expand as they
    /// tell of new mail. Set for a command, each is read as that text.
    /// </summary>
    private static readonly string[] PromptValued =
        ["PS0", "PS1", "PS2", "PS3", "PS4", "PROMPT", "PROMPT2", "PROMPT3", "PROMPT4", "RPROMPT", "RPROMPT2", "RPS1", "RPS2", "SPROMPT", "MAILPATH"];

    /// <summary>
    /// The names whose value is a file a shell runs as it starts, before any command it is given - bash's <c>BASH_ENV</c>,
    /// which a bash started with no terminal runs (bash 5.3's manual, INVOCATION), and <c>ENV</c>, which an interactive sh,
    /// dash, ksh, mksh and bash in its POSIX mode run (their manuals; dash(1) and ksh(1), Invocation) - each value expanded
    /// first as a double quote's text, its substitutions run: refused where what names the file is expanded
    /// (<see cref="ProgramsNamed"/>), for the file it then names is unknown.
    /// </summary>
    private static readonly string[] StartupValued = ["BASH_ENV", "ENV"];

    /// <summary>
    /// zsh's directory of its startup files - <c>.zshenv</c>, which every zsh runs, <c>.zprofile</c>, <c>.zshrc</c>,
    /// <c>.zlogin</c> and <c>.zlogout</c> - in place of <c>HOME</c> (zsh(1), STARTUP/SHUTDOWN FILES): refused where what
    /// names it is expanded (<see cref="ProgramsNamed"/>).
    /// </summary>
    private const string ZshDirectory = "ZDOTDIR";

    /// <summary>
    /// The directories a shell loads a function's file from, by the function's name, where no other command of that name
    /// is found: ksh93's and mksh's <c>FPATH</c> (ksh(1), mksh(1)), which zsh's autoload reads too (zshmisc(1), AUTOLOADING
    /// FUNCTIONS) - each a file a program named there runs: refused where what names one is expanded
    /// (<see cref="ProgramsNamed"/>).
    /// </summary>
    private const string FunctionPath = "FPATH";

    /// <summary>
    /// The names whose value is a library every program the command starts loads before its own code: glibc's and musl's
    /// <c>LD_PRELOAD</c> and <c>LD_AUDIT</c> (ld.so(8)) and macOS' <c>DYLD_INSERT_LIBRARIES</c> (dyld(1)) - code of a file:
    /// refused where what names one is expanded (<see cref="ProgramsNamed"/>).
    /// </summary>
    private static readonly string[] LibraryValued = ["LD_PRELOAD", "LD_AUDIT", "DYLD_INSERT_LIBRARIES"];

    /// <summary>
    /// The prefix of the names bash imports a function from (bash 5.3's manual, Shell Functions; the form since 2014):
    /// <c>BASH_FUNC_name%%</c>, whose value <c>() { ...; }</c> is the function's body, which a command of that name runs.
    /// </summary>
    private const string ExportedFunction = "BASH_FUNC_";

    /// <summary>
    /// The prefixes of the names git reads its settings from through the environment (git-config(1), ENVIRONMENT):
    /// <c>GIT_CONFIG_KEY_n</c> and <c>GIT_CONFIG_VALUE_n</c>, as many as <c>GIT_CONFIG_COUNT</c> says, and
    /// <c>GIT_CONFIG_PARAMETERS</c>, each a setting git may run (<see cref="ProgramsNamed"/>).
    /// </summary>
    private static readonly string[] GitSettingsValued = ["GIT_CONFIG_KEY_", "GIT_CONFIG_VALUE_", "GIT_CONFIG_COUNT", "GIT_CONFIG_PARAMETERS"];

    /// <summary>
    /// What the variable <paramref name="name"/> chooses of what runs, by the shell's own tables of the names whose value
    /// runs (<see cref="ProgramsNamed"/>), as a refusal says it: a program another runs (<see cref="ProgramValued"/>), a
    /// prompt's text a shell expands (<see cref="PromptValued"/>), a file a shell runs as it starts
    /// (<see cref="StartupValued"/>, <see cref="ZshDirectory"/>), the directories a shell loads a function from
    /// (<see cref="FunctionPath"/>), a library every program loads (<see cref="LibraryValued"/>), bash's options
    /// (<c>SHELLOPTS</c>), a function bash imports (<see cref="ExportedFunction"/>), and git's settings through the
    /// environment (<see cref="GitSettingsValued"/>); null for any other name. The one owner of what each of those names
    /// chooses, which every variable a command is given is read by first (<see cref="VariablesHanded"/>); read in any case,
    /// as Windows reads a variable's name.
    /// </summary>
    private static string? ShellVariableChooses(string name)
        => ProgramValued.Contains(name, StringComparer.OrdinalIgnoreCase) ? "the program another runs"
            : PromptValued.Contains(name, StringComparer.OrdinalIgnoreCase) ? "the text a shell expands as a prompt, whose substitutions run"
            : StartupValued.Contains(name, StringComparer.OrdinalIgnoreCase) || name.Equals(ZshDirectory, StringComparison.OrdinalIgnoreCase) ? "the file a shell runs as it starts"
            : name.Equals(FunctionPath, StringComparison.OrdinalIgnoreCase) ? "where a shell loads a function's file from"
            : LibraryValued.Contains(name, StringComparer.OrdinalIgnoreCase) ? "a library every program the command starts loads"
            : name.Equals("SHELLOPTS", StringComparison.OrdinalIgnoreCase) ? "the options bash starts with"
            : name.StartsWith(ExportedFunction, StringComparison.OrdinalIgnoreCase) ? "a function bash imports"
            : GitSettingsValued.Any(prefix => name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) ? "a setting git runs by"
            : null;

    /// <summary>The names whose value the shell's own tables say chooses what runs (<see cref="ShellVariableChooses"/>), as help lists them.</summary>
    private static string ShellVariablesSaid
    {
        get
        {
            string[] names =
            [
                .. ProgramValued, .. PromptValued, .. StartupValued, ZshDirectory, FunctionPath, .. LibraryValued, "SHELLOPTS", ExportedFunction + "*",
                .. GitSettingsValued.Select(prefix => prefix.EndsWith('_') ? prefix + "*" : prefix),
            ];

            return string.Join(", ", names);
        }
    }

    /// <summary>
    /// bash's and ksh's options that change what a command's words run, which this does not read: <c>keyword</c>
    /// (<c>-k</c>), with which an assignment anywhere among a command's words is its environment - a pager's or an editor's
    /// among them - and <c>histexpand</c> (<c>-H</c>) and <c>history</c>, with which a <c>!</c> word is replaced by one of an
    /// earlier command's before it runs. Turned on by a shell's own options (<see cref="ShellGrammars"/>), by <c>set</c>
    /// (<see cref="TurnsOnWhatRuns"/>), and by <c>SHELLOPTS</c>, which bash reads as it starts.
    /// </summary>
    private static readonly string[] OptionsChangingWhatRuns = ["keyword", "histexpand", "history"];

    /// <summary>What each of <see cref="OptionsChangingWhatRuns"/> makes a command's words run, as a refusal says it.</summary>
    private static string WhatTheOptionRuns(string option)
        => option == "keyword"
            ? "an assignment anywhere among a command's words is that command's environment"
            : "a word that begins with '!' is replaced by one of an earlier command's before it runs";

    /// <summary>
    /// Why <paramref name="value"/>, a file a shell or a loader runs as it starts, is no file this can name: the shell that
    /// reads it expands it - a variable, a substitution, a backtick's - or an open descriptor names it, as a script file's
    /// name is refused (<see cref="ScriptFile"/>); null where it names a file plainly.
    /// </summary>
    private static string? StartupUnread(string value)
        => value.Contains('`', StringComparison.Ordinal) ? "a substitution" : Unread(value);

    /// <summary>
    /// Refuses a library bash's <c>enable -f</c> loads a builtin from among <paramref name="words"/> (bash 5.3's manual, Bash
    /// Builtins) named by what the shell expands - code no reading sees, as a library a loader loads
    /// (<see cref="LibraryValued"/>) is: each <c>-f</c>'s file, given in its word or the next, a cluster's <c>-f</c> too, up
    /// to the first word that is no option or a <c>--</c>. Nothing where the words are no <c>enable</c>.
    /// </summary>
    /// <param name="words">The program and its words.</param>
    /// <param name="quoted">How each word's characters stand to the shell, in step with the words.</param>
    /// <exception cref="NotSupportedException">A library is named by what the shell expands, which this does not read.</exception>
    private static void BuiltinLibraries(IReadOnlyList<string> words, IReadOnlyList<string> quoted)
    {
        if (words.Count < 2 || !Is(Name(words[0]), "enable"))
        {
            return;
        }

        for (var at = 1; at < words.Count && words[at].Length > 1 && words[at][0] == '-' && words[at] != "--"; at++)
        {
            var word = words[at];
            var letter = word.IndexOf('f', 1);

            if (letter < 0)
            {
                continue;
            }

            string library;
            string? mask;
            string spelled;

            // The file glued after the f, else the next word.
            if (letter + 1 < word.Length)
            {
                (library, mask, spelled) = (word[(letter + 1)..], At(quoted, at) is { } glued && glued.Length == word.Length ? glued[(letter + 1)..] : null, $"{words[0]} {word}");
            }
            else if (at + 1 < words.Count)
            {
                (library, mask, spelled) = (words[at + 1], At(quoted, at + 1), $"{words[0]} {word} {words[at + 1]}");
                at++;
            }
            else
            {
                break;
            }

            if (Expansion(library, mask) is { } expansion)
            {
                throw new NotSupportedException($"'{spelled}' names a library bash loads a builtin from by {expansion}, which this does not read");
            }
        }
    }

    /// <summary>The libraries a loader's list names (<see cref="LibraryValued"/>): its entries, apart at colons and blanks, as ld.so(8) reads <c>LD_PRELOAD</c>.</summary>
    private static IEnumerable<string> Libraries(string value) => value.Split([':', ' ', '\t'], StringSplitOptions.RemoveEmptyEntries);

    /// <summary>
    /// The commands the program-valued names among <paramref name="assignments"/> run, each value read as a script, and
    /// the substitutions each prompt's (<see cref="PromptValued"/>) runs; the body of each function bash imports
    /// (<see cref="ExportedFunction"/>), read as the script it is; what git's configuration through the
    /// environment sets, which git may run so too: each <c>GIT_CONFIG_VALUE_n</c> of a key git runs as a command line
    /// (<see cref="RunsProgram"/>) or of none named, and each such setting <c>GIT_CONFIG_PARAMETERS</c> holds - and the files
    /// a shell or a loader runs as it starts (<see cref="StartupValued"/>, <see cref="ZshDirectory"/>,
    /// <see cref="FunctionPath"/>, <see cref="LibraryValued"/>), each refused where what names it is what the shell that
    /// reads it expands, or an open descriptor: what the expansion runs, and the file it then names, are both unknown.
    /// </summary>
    /// <exception cref="NotSupportedException">
    /// An assignment makes what runs what this does not read: a file run as a shell starts, a library, zsh's startup
    /// directory or the directories a function's file is loaded from named by what is expanded, or bash's options that change what a command's words run turned on
    /// (<see cref="OptionsChangingWhatRuns"/>).
    /// </exception>
    private static IEnumerable<Step> ProgramsNamed(IReadOnlyList<string> assignments, IReadOnlyList<string> environment)
    {
        var pairs = assignments
            .Select(assignment => new[] { AssignedName(assignment), assignment.Split('=', 2)[1] })
            .Where(pair => pair[1].Trim().Length > 0)
            .ToList();
        var values = new List<string>();

        // A += adds to a value set where this does not see it: the command line it makes is unread.
        if (assignments.FirstOrDefault(assignment => assignment.Split('=', 2)[0].EndsWith('+') && ProgramValued.Contains(AssignedName(assignment), StringComparer.OrdinalIgnoreCase)) is { } added)
        {
            throw new NotSupportedException($"'{added}' adds to the command line of a program another runs, which this does not read");
        }

        foreach (var pair in pairs)
        {
            if (ProgramValued.Contains(pair[0], StringComparer.OrdinalIgnoreCase))
            {
                values.Add(pair[1]);
            }
            else if (PromptValued.Contains(pair[0], StringComparer.Ordinal) || StartupValued.Contains(pair[0], StringComparer.Ordinal))
            {
                // A prompt's text, or a startup file's name, in a double quote, its backslashes and quotes its own: what it
                // substitutes runs.
                values.Add($": \"{pair[1].Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal)}\"");

                // The file a startup file's name names once it is expanded is the one the shell runs: one an expansion
                // gives is no file this can name.
                if (StartupValued.Contains(pair[0], StringComparer.Ordinal) && StartupUnread(pair[1]) is { } unread)
                {
                    throw new NotSupportedException($"'{pair[0]}={pair[1]}' names the file a shell runs as it starts by {unread}, which this does not read");
                }
            }
            else if (pair[0] == ZshDirectory && StartupUnread(pair[1]) is { } directory)
            {
                throw new NotSupportedException($"'{pair[0]}={pair[1]}' names the directory zsh runs its startup files from by {directory}, which this does not read");
            }
            else if (pair[0] == FunctionPath && pair[1].Split(':').Select(StartupUnread).OfType<string>().FirstOrDefault() is { } functions)
            {
                throw new NotSupportedException($"'{pair[0]}={pair[1]}' names the directories a shell loads a function's file from by {functions}, which this does not read");
            }
            else if (LibraryValued.Contains(pair[0], StringComparer.Ordinal)
                && Libraries(pair[1]).Select(library => StartupUnread(library)).OfType<string>().FirstOrDefault() is { } library)
            {
                throw new NotSupportedException($"'{pair[0]}={pair[1]}' names a library every program it starts loads by {library}, which this does not read");
            }
            else if (pair[0] == "SHELLOPTS" && pair[1].Split(':').FirstOrDefault(option => OptionsChangingWhatRuns.Contains(option, StringComparer.Ordinal)) is { } option)
            {
                throw new NotSupportedException($"'{pair[0]}={pair[1]}' turns on bash's {option}, with which {WhatTheOptionRuns(option)}, which this does not read");
            }
            else if (pair[0].StartsWith(ExportedFunction, StringComparison.Ordinal))
            {
                // The function's body, the '()' before it the form's own: what a command of its name runs.
                var body = pair[1].TrimStart();

                values.Add(body.StartsWith("()", StringComparison.Ordinal) ? body[2..] : body);
            }
            else if (pair[0].StartsWith("GIT_CONFIG_VALUE_", StringComparison.OrdinalIgnoreCase))
            {
                var key = pairs.LastOrDefault(other => other[0].Equals("GIT_CONFIG_KEY_" + pair[0]["GIT_CONFIG_VALUE_".Length..], StringComparison.OrdinalIgnoreCase));

                if (key is null || RunsProgram(key[1]))
                {
                    values.Add(SettingScript(key?[1] ?? string.Empty, pair[1]));
                }
            }
            else if (pair[0].Equals("GIT_CONFIG_PARAMETERS", StringComparison.OrdinalIgnoreCase))
            {
                values.AddRange(Script(pair[1], 0)
                    .SelectMany(command => command.Whole)
                    .Where(setting => setting.Contains('=', StringComparison.Ordinal) && RunsProgram(setting.Split('=', 2)[0]))
                    .Select(setting => SettingScript(setting.Split('=', 2)[0], setting.Split('=', 2)[1])));
            }
        }

        // Each variable the command is given, named by what it chooses, as the reading meets it (VariablesHanded).
        var named = VariablesHanded(assignments).Select(Step.Naming);

        return values.Count == 0 ? named : named.Concat(GoneInto(values, environment));
    }

    /// <summary>
    /// The scripts a git command's own settings run: the value of each <c>-c</c> before its subcommand, and of each
    /// <c>--config-env</c>'s variable, of a key git runs as a command line (<see cref="RunsProgram"/>) - every other
    /// value is data git reads, never a command.
    /// </summary>
    /// <exception cref="NotSupportedException">
    /// A <c>--config-env</c> of such a key names a variable the command does not set: what it runs is a value set
    /// elsewhere - an export before it - which this does not read.
    /// </exception>
    private static List<string> GitSettingScripts(IReadOnlyList<string> words, IReadOnlyList<string> environment)
    {
        var scripts = new List<string>();

        var at = 1;

        while (at < words.Count && words[at].StartsWith('-'))
        {
            var option = words[at];
            var fromEnvironment = option.StartsWith("--config-env", StringComparison.Ordinal);
            string? setting = null;

            if (option is "-c" or "--config-env")
            {
                setting = at + 1 < words.Count ? words[++at] : null;
            }
            else if (option.StartsWith("--config-env=", StringComparison.Ordinal))
            {
                setting = option["--config-env=".Length..];
            }
            else if (option.StartsWith("-c", StringComparison.Ordinal) && option.Length > 2)
            {
                setting = option[2..];
            }
            else if (GitGlobalOptions.TakesNextWord(option))
            {
                at++;
            }

            if (setting is not null && setting.Contains('=', StringComparison.Ordinal) && RunsProgram(setting.Split('=', 2)[0]))
            {
                var (key, value) = (setting.Split('=', 2)[0], setting.Split('=', 2)[1]);

                if (!fromEnvironment)
                {
                    scripts.Add(SettingScript(key, value));
                }
                else if (environment.Select(assignment => assignment.Split('=', 2)).LastOrDefault(pair => pair[0] == value) is { Length: 2 } named)
                {
                    scripts.Add(SettingScript(key, named[1]));
                }
                else
                {
                    throw new NotSupportedException($"'{option}' runs what the variable {value} holds, which the command does not set, and this does not read");
                }
            }

            at++;
        }

        // clone's own -c/--config run git's programs inside the new repository, as a global -c does: core.sshCommand on its
        // fetch, a hook core.hooksPath names on its checkout. Its keys stand after the subcommand, where the scan above ends.
        foreach (var setting in CloneKeyValues(words, at)
            .Where(setting => setting.Contains('=', StringComparison.Ordinal) && RunsProgram(setting.Split('=', 2)[0])))
        {
            scripts.Add(SettingScript(setting.Split('=', 2)[0], setting.Split('=', 2)[1]));
        }

        // git config's own setting of such a key runs later, wherever git reads it - an alias a later command calls by a
        // name that says nothing of it (git config alias.cf 'credential fill', then git cf) - so it is read where it is set. A key
        // the shell expands may be any, an alias among them: its value is read both ways.
        if (at < words.Count && words[at].Equals("config", StringComparison.OrdinalIgnoreCase) && ConfigSetting(words, at + 1) is (var configKey, var setValue))
        {
            if (RunsProgram(configKey))
            {
                scripts.Add(SettingScript(configKey, setValue));
            }
            else if (Expansion(configKey) is not null)
            {
                scripts.AddRange([SettingScript("alias.x", setValue), SettingScript("core.pager", setValue)]);
            }
        }

        return scripts;
    }

    /// <summary>
    /// The key and the value <c>git config</c> sets with its words from <paramref name="from"/> on: its first two words
    /// that are no option and no option's value, after a <c>set</c> where it names one - none where it reads, unsets,
    /// renames, removes, lists or edits rather than setting, or names no value.
    /// </summary>
    /// <param name="words">A git command's words, its program first.</param>
    /// <param name="from">Where the words after <c>config</c> begin.</param>
    private static (string Key, string Value)? ConfigSetting(IReadOnlyList<string> words, int from)
    {
        var (options, positional) = ConfigWords(words, from);

        if (options.Any(option => GitConfigReads.Contains(option, StringComparer.Ordinal)))
        {
            return null;
        }

        // git config's own verbs: only set sets.
        if (positional.Count > 0 && GitConfigVerbs.Contains(positional[0], StringComparer.Ordinal))
        {
            if (positional[0] != "set")
            {
                return null;
            }

            positional.RemoveAt(0);
        }

        return positional.Count >= 2 ? (positional[0], positional[1]) : null;
    }

    /// <summary>
    /// The words of <c>git config</c> from <paramref name="from"/> on: each option's name - its word to an <c>=</c> - and
    /// every word that is no option and no option's value, in order; every word after a <c>--</c> one of them.
    /// </summary>
    /// <param name="words">A git command's words, its program first.</param>
    /// <param name="from">Where the words after <c>config</c> begin.</param>
    private static (List<string> Options, List<string> Positional) ConfigWords(IReadOnlyList<string> words, int from)
    {
        var (options, positional) = (new List<string>(), new List<string>());

        for (var at = from; at < words.Count; at++)
        {
            var word = words[at];

            if (word == "--")
            {
                positional.AddRange(words.Skip(at + 1));
                break;
            }

            if (word.Length > 1 && word[0] == '-')
            {
                var name = word.Split('=', 2)[0];

                options.Add(name);
                at += GitConfigValued.Contains(name, StringComparer.Ordinal) && !word.Contains('=', StringComparison.Ordinal) ? 1 : 0;
                continue;
            }

            positional.Add(word);
        }

        return (options, positional);
    }

    /// <summary>git config's options that take their value as the next word.</summary>
    private static readonly string[] GitConfigValued = ["-f", "--file", "--blob", "-t", "--type", "--default", "--comment", "--value", "--url"];

    /// <summary>
    /// git config's options that only read - a value got, every value listed - each an action git refuses beside any
    /// other.
    /// </summary>
    private static readonly string[] GitConfigGets = ["--get", "--get-all", "--get-regexp", "--get-urlmatch", "--get-color", "--get-colorbool", "-l", "--list"];

    /// <summary>git config's options that unset, rename, remove or edit.</summary>
    private static readonly string[] GitConfigUnsets = ["--unset", "--unset-all", "--rename-section", "--remove-section", "-e", "--edit"];

    /// <summary>git config's options that read, unset, rename, remove, list or edit rather than setting a value.</summary>
    private static readonly string[] GitConfigReads = [.. GitConfigGets, .. GitConfigUnsets];

    /// <summary>git config's verbs, of which <c>set</c> alone sets.</summary>
    private static readonly string[] GitConfigVerbs = ["list", "get", "set", "unset", "rename-section", "remove-section", "edit"];

    /// <summary>
    /// The command line <c>gh alias set</c> gives a name, read where it is given, for a later command calls it by a name
    /// that says nothing of it (<c>gh alias set tk 'auth token'</c>, then <c>gh tk</c>): its expansion as the gh command it is, or,
    /// marked <c>!</c> or given <c>--shell</c>, as the shell script gh runs. Null where the words are no <c>gh alias set</c>.
    /// </summary>
    /// <param name="words">One command's words, its program first.</param>
    /// <exception cref="NotSupportedException">
    /// The words give names commands this does not read: an expansion read from the input, or <c>gh alias import</c>'s
    /// file of them.
    /// </exception>
    private static string? GhAliasScript(IReadOnlyList<string> words)
    {
        if (words.Count < 3 || !Is(Name(words[0]), "gh") || !words[1].Equals("alias", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        if (words[2].Equals("import", StringComparison.OrdinalIgnoreCase))
        {
            throw new NotSupportedException($"'{string.Join(' ', words)}' gives names commands from a file this does not read");
        }

        if (!words[2].Equals("set", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var shell = words.Skip(3).Any(word => word is "-s" or "--shell");
        var positional = words.Skip(3).Where(word => !word.StartsWith('-') || word == "-").ToList();

        if (positional.Count < 2)
        {
            return null;
        }

        if (positional[1] == "-")
        {
            throw new NotSupportedException($"'{string.Join(' ', words)}' gives a name a command read from its input, which this does not read");
        }

        return shell || positional[1].StartsWith('!') ? positional[1].TrimStart('!') : "gh " + positional[1];
    }

    /// <summary>
    /// The command line a git setting's value is: a value with <c>!</c> before it - an alias's, a submodule's update -
    /// without it, for git runs what follows through the shell, and any other alias the git command it names.
    /// </summary>
    private static string SettingScript(string key, string value)
        => value.StartsWith('!') ? value[1..]
            : key.StartsWith("alias.", StringComparison.OrdinalIgnoreCase) ? "git " + value
            : value;

    /// <summary>
    /// Whether git runs the value of <paramref name="key"/> as a command line or a program: its pager, editors, ssh,
    /// askpass, monitor, proxy and credential helpers, an external diff and a diff driver's, a merge driver, a filter's
    /// clean, smudge and process, a tool's, a browser's or a trailer's command and a tool's path, a signing program and
    /// the command that gives its key, a mailer, a remote's upload and receive packs, a submodule's update, and an alias -
    /// keys compared in any case, as git compares them.
    /// </summary>
    private static bool RunsProgram(string key)
    {
        var named = key.ToLowerInvariant();

        return ProgramKeys.Contains(named)
            || named.StartsWith("pager.", StringComparison.Ordinal)
            || named.StartsWith("alias.", StringComparison.Ordinal)
            || (named.Count(character => character == '.') >= 2 && ProgramKeyEnds.Any(end => named.EndsWith(end, StringComparison.Ordinal)));
    }

    /// <summary>The keys of git's configuration, in its lower case, whose value it runs as a command line.</summary>
    private static readonly HashSet<string> ProgramKeys =
    [
        "core.pager", "core.editor", "core.sshcommand", "core.askpass", "core.fsmonitor", "core.gitproxy",
        "core.alternaterefscommand", "sequence.editor", "credential.helper", "diff.external", "gpg.program",
        "interactive.difffilter", "uploadpack.packobjectshook", "sendemail.sendmailcmd", "sendemail.smtpserver",
        "gpg.ssh.defaultkeycommand",
    ];

    /// <summary>
    /// The ends of git's keys of a section and a subsection (<c>diff.&lt;driver&gt;.textconv</c>) whose value it runs as a
    /// command line.
    /// </summary>
    private static readonly string[] ProgramKeyEnds =
        [".textconv", ".command", ".driver", ".clean", ".smudge", ".process", ".cmd", ".path", ".helper", ".program",
         ".sendmailcmd", ".smtpserver", ".uploadpack", ".receivepack", ".update"];

    /// <summary>
    /// The commands each script runs, one level further in, however deep: each gone into as a step of its own
    /// (<see cref="Flattened"/>), known by its text, so a script met again while it is still being read - one that runs
    /// itself - ends there, every command it holds read by the reading that met it first. Each reads the input
    /// <paramref name="inputGiven"/> says the script is given - one it is given where nothing says it is not.
    /// </summary>
    private static IEnumerable<Step> GoneInto(IReadOnlyList<string> scripts, IReadOnlyList<string> environment, bool inputGiven = true)
    {
        // A script that is a word another program fills in as it runs - a file's name find puts in sh -c's place, what
        // xargs reads - is text this cannot read.
        if (scripts.Contains(InputWord))
        {
            throw new NotSupportedException("it runs a script another program fills in as it runs - a file's name, what it reads - which this does not read");
        }

        foreach (var script in scripts)
        {
            yield return Step.Into(FromScript(script, environment, inputGiven), ScriptKey(script));
        }
    }

    /// <summary>
    /// What the shell expands in <paramref name="word"/>, as a refusal names it - a substitution, a variable, a
    /// pattern or a brace - or <see langword="null"/> where it expands nothing: each character asked where it stands
    /// to the shell by <paramref name="quoted"/> (<see cref="WordQuoting"/>), so a quoted character is never read as
    /// an expansion the shell would not make. A word whose spelling was not kept - <see langword="null"/>, or a mask
    /// short of the word - reads as wholly open: refused as an expansion rather than quietly passed. A cmd percent is
    /// live inside double quotes as out of them, for the shell never expands one and cmd reads the word past every
    /// quote the shell read; what cmd reads again of a batch argument is <see cref="Processes.BatchFiles"/>' own rule.
    /// A tilde the shell takes from a variable's value at a word's start - <c>~+</c> PWD's, <c>~-</c> OLDPWD's, and
    /// <c>~N</c>, <c>~+N</c> and <c>~-N</c> the directory stack's, every character of it unquoted and nothing but a
    /// separator after it - is a variable, as <c>$PWD</c> is: the string may set the variable to any word at all. A home
    /// (<c>~</c>, <c>~name</c>) is none, read where a path is.
    /// </summary>
    /// <param name="word">The word, its quotes read as the shell reads them.</param>
    /// <param name="quoted">How each of its characters stands to the shell, or null where its spelling was not kept.</param>
    internal static string? Expansion(string word, string? quoted = null)
    {
        // A word another program fills in as it runs its command stands as an expansion, whatever the quoting around
        // it says: what fills it in is not the shell, and may give any word at all.
        if (word.Contains(InputWord, StringComparison.Ordinal))
        {
            return "a substitution";
        }

        if (VariableTilde(word, quoted) > 0)
        {
            return "a variable";
        }

        var classes = ClassesOf(word, quoted);

        for (var at = 0; at < word.Length; at++)
        {
            // A dollar that still expands - in the open or inside double quotes - runs what follows it as a
            // substitution; the process substitutions run only in the open, for inside double quotes they are text.
            if (word[at] == '$' && classes[at] != WordQuoting.Literal && at + 1 < word.Length && word[at + 1] == '(')
            {
                return "a substitution";
            }

            if (word[at] is '<' or '>' && classes[at] == WordQuoting.Open
                && at + 1 < word.Length && word[at + 1] == '(' && classes[at + 1] == WordQuoting.Open)
            {
                return "a substitution";
            }

            // A dollar expands wherever it stands but inside single quotes or an escape; a cmd percent there too, for
            // cmd reads the word past every quote the shell read.
            if ((word[at] == '$' || word[at] == '%') && classes[at] != WordQuoting.Literal)
            {
                return "a variable";
            }

            // A glob and a bracket class expand only in the open: inside quotes of any kind the shell hands them on.
            if (word[at] is '*' or '?' && classes[at] == WordQuoting.Open)
            {
                return "a pattern";
            }

            if (word[at] == '[' && classes[at] == WordQuoting.Open
                && word.IndexOf(']', Math.Min(at + 2, word.Length)) is var close && close > at + 1 && classes[close] == WordQuoting.Open)
            {
                return "a pattern";
            }

            // A brace expands only in the open, and only with a comma or a range in it that is open with it.
            if (word[at] == '{' && classes[at] == WordQuoting.Open)
            {
                for (var rest = at + 1; rest < word.Length; rest++)
                {
                    if (word[rest] == ',' && classes[rest] == WordQuoting.Open)
                    {
                        return "a brace";
                    }

                    if (word[rest] == '.' && rest + 1 < word.Length && word[rest + 1] == '.' && classes[rest] == WordQuoting.Open && classes[rest + 1] == WordQuoting.Open)
                    {
                        return "a brace";
                    }
                }
            }
        }

        return DelayedVariable.IsMatch(BlankLiterals(word, classes)) ? "a variable" : null;
    }

    /// <summary><paramref name="word"/> with its literal characters blanked, so a pattern reads only what still expands.</summary>
    private static string BlankLiterals(string word, string classes)
        => string.Create(word.Length, (word, classes), (span, state) =>
        {
            for (var at = 0; at < span.Length; at++)
            {
                span[at] = state.classes[at] == WordQuoting.Literal ? '\u0001' : state.word[at];
            }
        });

    /// <summary>
    /// How each of <paramref name="word"/>'s characters stands to the shell: <paramref name="quoted"/>'s own class per
    /// character, and <see cref="WordQuoting.Open"/> wherever the word's spelling was not kept - a mask short of the
    /// word, or none at all - so a word read without its spelling is refused as an expansion exactly as it was before
    /// any of this was read.
    /// </summary>
    internal static string ClassesOf(string word, string? quoted)
    {
        if (quoted is null || quoted.Length < word.Length)
        {
            return new(string.Empty.PadLeft(word.Length, WordQuoting.Open));
        }

        return quoted;
    }

    /// <summary>
    /// How <paramref name="word"/>'s characters stand to the shell (<see cref="ClassesOf"/>), each of
    /// <paramref name="characters"/> among them standing open whatever quotes were around it: where what reads the word
    /// expands those characters past every quote the shell read.
    /// </summary>
    private static string Opened(string word, string? quoted, string characters)
        => string.Create(word.Length, (word, classes: ClassesOf(word, quoted), characters), (span, state) =>
        {
            for (var at = 0; at < span.Length; at++)
            {
                span[at] = state.characters.Contains(state.word[at], StringComparison.Ordinal) ? WordQuoting.Open : state.classes[at];
            }
        });

    /// <summary>
    /// The commands <paramref name="words"/>' program runs with words it fills in as it runs them: find's <c>-exec</c>,
    /// <c>-execdir</c>, <c>-ok</c> and <c>-okdir</c> to their <c>;</c> (or the <c>+</c> after a <c>{}</c>), fd's
    /// <c>-x</c> and <c>-X</c> to theirs, rg's <c>--pre</c>, and parallel's command before its <c>:::</c> - each word it
    /// fills in (find's <c>{}</c>; fd's and parallel's <c>{}</c>, <c>{/}</c>, <c>{.}</c> and their kind) read as
    /// <see cref="InputWord"/>, and the one fd, rg and parallel add after the words where they name none - and the program
    /// rg's <c>--hostname-bin</c> names, which it runs with no word of its own.
    /// </summary>
    private static IEnumerable<IReadOnlyList<string>> Executed(IReadOnlyList<string> words)
    {
        var program = Name(words[0]);

        if (Is(program, "find", "fd", "fdfind"))
        {
            var find = Is(program, "find");

            for (var at = 1; at < words.Count; at++)
            {
                if (!(find ? words[at] is "-exec" or "-execdir" or "-ok" or "-okdir" : words[at] is "-x" or "--exec" or "-X" or "--exec-batch"))
                {
                    continue;
                }

                var executed = new List<string>();

                for (at++; at < words.Count && words[at] != ";" && !(find && words[at] == "+" && executed.Count > 0 && executed[^1] == "{}"); at++)
                {
                    executed.Add(words[at]);
                }

                yield return find ? Filled(executed, word => word.Contains("{}", StringComparison.Ordinal), adds: false) : Filled(executed, Placeholder.IsMatch, adds: true);
            }
        }
        else if (Is(program, "rg"))
        {
            for (var at = 1; at < words.Count; at++)
            {
                var pre = words[at] == "--pre" && at + 1 < words.Count ? words[++at]
                    : words[at].StartsWith("--pre=", StringComparison.Ordinal) ? words[at]["--pre=".Length..]
                    : null;

                if (pre is { Length: > 0 })
                {
                    yield return [pre, InputWord];
                }

                // --hostname-bin names the program it runs, with no word of its own, for the host its links name.
                var hostname = words[at] == "--hostname-bin" && at + 1 < words.Count ? words[++at]
                    : words[at].StartsWith("--hostname-bin=", StringComparison.Ordinal) ? words[at]["--hostname-bin=".Length..]
                    : null;

                if (hostname is { Length: > 0 })
                {
                    yield return [hostname];
                }
            }
        }
        else if (Is(program, "parallel"))
        {
            // It joins its command's words and runs them through the shell, each word it fills in quoted - so a stand-in
            // quoted is read as one word, never a substitution. Its options before its command, those valued among
            // them, are read as words of the script: each is tried as the program of the words after it all the same.
            var command = words.Skip(1).TakeWhile(word => !word.StartsWith(":::", StringComparison.Ordinal)).ToList();
            var quoted = $"'{InputWord}'";
            var script = string.Join(' ', command.Select(word => Placeholder.Replace(word, quoted)));

            yield return ["sh", "-c", command.Any(Placeholder.IsMatch) ? script : $"{script} {quoted}"];
        }
        else if (GitWords(words) is { } git)
        {
            foreach (var executed in GitExecuted(git))
            {
                yield return executed;
            }
        }
        else if (Is(program, "tar", "gtar", "bsdtar"))
        {
            // The programs tar runs through the shell: a filter for what it extracts, a compressor, a checkpoint's action,
            // a remote shell and the scripts it runs between volumes.
            foreach (var option in Getopt(TarStyled(words).Words, TarOptions).Options.Where(option => option.Value is { Length: > 0 }))
            {
                if (option.Option is "to-command" or "use-compress-program" or "I" or "rsh-command" or "info-script" or "new-volume-script" or "F")
                {
                    yield return ["sh", "-c", option.Value!];
                }
                else if (option.Option == "checkpoint-action" && option.Value!.StartsWith("exec=", StringComparison.Ordinal))
                {
                    yield return ["sh", "-c", option.Value!["exec=".Length..]];
                }
            }
        }
        else if (Is(program, "rsync"))
        {
            // The remote shell rsync connects by, its words split as rsync splits them, the host and rsync's own server after.
            foreach (var option in Getopt(words, RsyncOptions).Options.Where(option => option.Option is "e" or "rsh" && option.Value is { Length: > 0 }))
            {
                yield return [.. SplitWords(option.Value!), InputWord, "rsync", "--server"];
            }
        }
        else if (Is(program, "install"))
        {
            // The program install strips what it installs with, the file it installs after it.
            foreach (var option in Getopt(words, InstallOptions).Options.Where(option => option.Option == "strip-program" && option.Value is { Length: > 0 }))
            {
                yield return [option.Value!, InputWord];
            }
        }
    }

    /// <summary>
    /// The commands a git subcommand's own options run, each read as the command it is, as what
    /// <c>find -exec</c> runs is: the pack program a
    /// transport runs through the shell (<c>--upload-pack</c> of a fetch, pull, clone, ls-remote or
    /// fetch-pack, <c>--receive-pack</c> of a push or send-pack, their <c>--exec</c> synonyms and
    /// clone's <c>-u</c>, archive's <c>--exec</c> with <c>--remote</c>), difftool's <c>--extcmd</c>
    /// (<c>-x</c>) and grep's <c>--open-files-in-pager</c> (<c>-O</c>, its value glued as git takes
    /// an optional one) - each with the words git appends as <see cref="InputWord"/> - and the value
    /// run alone or with a patch's path appended of rebase's <c>--exec</c> (<c>-x</c>),
    /// filter-branch's filters, send-email's <c>--to-cmd</c>, <c>--cc-cmd</c>, <c>--header-cmd</c>,
    /// <c>--sendmail-cmd</c> and a <c>--smtp-server</c> that names a path. <c>bisect run</c>'s words
    /// git runs as the program and arguments they are; <c>submodule foreach</c>'s as the one script
    /// the shell evaluates. Each a shell-run value is <c>sh -c &lt;value&gt;</c>, read as the script
    /// it is - so a value an expansion gives is refused as any such script is. git's global options
    /// before the subcommand are passed over by their one grammar (<see cref="GitGlobalOptions.SubcommandAt"/>).
    /// </summary>
    /// <param name="words">A git command's words, git its program (<see cref="GitWords"/>).</param>
    private static IEnumerable<IReadOnlyList<string>> GitExecuted(IReadOnlyList<string> words)
    {
        var subcommandAt = GitGlobalOptions.SubcommandAt(words, from: 1);

        if (subcommandAt < 0)
        {
            yield break;
        }

        IReadOnlyList<string> command = ["git", .. words.Skip(subcommandAt)];

        var subcommand = Name(command[1]).ToLowerInvariant();

        // bisect run names its command as the words after 'run', which git runs as the program and arguments they are.
        if (subcommand == "bisect" && command.ElementAtOrDefault(2) is "run" && command.Count > 3)
        {
            yield return [.. command.Skip(3)];
            yield break;
        }

        // submodule foreach evaluates the words after it as one shell script in each submodule, its --recursive and -q its own.
        if (subcommand == "submodule" && Foreach(command) is { } foreachScript)
        {
            yield return ["sh", "-c", foreachScript];
            yield break;
        }

        // archive runs its --exec only when it fetches from a --remote; without one git ignores it.
        var specs = subcommand == "archive"
                && !Enumerable.Range(2, command.Count - 2).Any(at => GitOptionValue(command, at, ["remote"], string.Empty, gluedOnly: false) is not null)
            ? []
            : GitExecutedOptions(subcommand);

        for (var at = 2; at < command.Count; at++)
        {
            foreach (var spec in specs)
            {
                if (GitOptionValue(GetoptLong(command, at, subcommand), at, spec.Long, spec.Short, spec.GluedOnly, GitOptionsOfTheirOwn(subcommand)) is { } found
                    && (!spec.PathOnly || NamesAPath(found.Value)))
                {
                    // The value's word is read again as an option of its own: where git would not take it as this one's
                    // value - Getopt::Long passing over a prefix it finds ambiguous - it is the option it names.
                    yield return spec.Appends ? ["sh", "-c", found.Value, InputWord] : ["sh", "-c", found.Value];
                    break;
                }
            }
        }
    }

    /// <summary>
    /// A git command's words with git its program: as they stand where it is git, and a dashed command - git-ls-remote, as
    /// git's own directory holds each of its commands - as the <c>git ls-remote</c> it is; null where the program is no git.
    /// </summary>
    private static IReadOnlyList<string>? GitWords(IReadOnlyList<string> words)
        => words.Count == 0 ? null
            : Is(Name(words[0]), "git") ? words
            : Name(words[0]) is { Length: > 4 } dashed && dashed.StartsWith("git-", StringComparison.OrdinalIgnoreCase) ? ["git", dashed[4..], .. words.Skip(1)]
            : null;

    /// <summary>
    /// A git subcommand's options whose value git runs: each its long names (given without the
    /// <c>--</c>) and the short letters it also goes by, whether only a glued value is read (git's
    /// rule for an option whose argument is optional, as grep's pager is), whether git appends words
    /// of its own to it (<see cref="InputWord"/>), and whether only a value naming a path is a
    /// command (a <c>--smtp-server</c>'s). None where the subcommand runs no option's value.
    /// </summary>
    private static IReadOnlyList<(IReadOnlyList<string> Long, string Short, bool GluedOnly, bool Appends, bool PathOnly)> GitExecutedOptions(string subcommand)
        => subcommand switch
        {
            "ls-remote" or "fetch-pack" => [(["upload-pack", "exec"], "", false, true, false)],
            "fetch" or "pull" => [(["upload-pack"], "", false, true, false)],
            "clone" => [(["upload-pack"], "u", false, true, false)],
            "push" or "send-pack" => [(["receive-pack", "exec"], "", false, true, false)],
            "archive" => [(["exec"], "", false, true, false)],
            "difftool" => [(["extcmd"], "x", false, true, false)],
            "grep" => [(["open-files-in-pager"], "O", true, true, false)],
            "rebase" => [(["exec"], "x", false, false, false)],
            "filter-branch" => [(["setup", "env-filter", "tree-filter", "index-filter", "parent-filter", "msg-filter", "commit-filter", "tag-name-filter"], "", false, false, false)],
            "send-email" => [(["to-cmd", "cc-cmd", "header-cmd"], "", false, true, false), (["sendmail-cmd"], "", false, false, false), (["smtp-server"], "", false, true, true)],
            _ => [],
        };

    /// <summary>
    /// A git subcommand's options whose names begin a name of <see cref="GitExecutedOptions"/>: each an option of its own,
    /// which git reads by its exact name before any abbreviation - send-email's <c>--to</c> and <c>--cc</c>, never its
    /// <c>--to-cmd</c> and <c>--cc-cmd</c>.
    /// </summary>
    private static IReadOnlyList<string> GitOptionsOfTheirOwn(string subcommand)
        => subcommand == "send-email" ? ["to", "cc"] : [];

    /// <summary>
    /// The words as git's option reader would have them where the subcommand reads its options by Perl's Getopt::Long, as
    /// send-email does: a long option written after <c>--</c>, <c>-</c> or <c>+</c> - Getopt::Long's prefixes - and in any
    /// case (<c>+TO-CMD=x</c>) is the <c>--to-cmd=x</c> it is, its value as written - the word at <paramref name="at"/> so
    /// respelled, one prefix taken off as Getopt::Long takes it; every other subcommand's words as they stand.
    /// </summary>
    private static IReadOnlyList<string> GetoptLong(IReadOnlyList<string> command, int at, string subcommand)
    {
        var word = command[at];

        if (subcommand != "send-email" || word.Length < 2 || word[0] is not ('-' or '+') || word == "--")
        {
            return command;
        }

        var named = word[(word.StartsWith("--", StringComparison.Ordinal) ? 2 : 1)..].Split('=', 2);
        var respelled = "--" + named[0].ToLowerInvariant() + (named.Length == 2 ? "=" + named[1] : string.Empty);

        return [.. command.Take(at), respelled, .. command.Skip(at + 1)];
    }

    /// <summary>
    /// The command <c>git submodule foreach</c> evaluates, the words after <c>foreach</c> joined -
    /// its <c>--recursive</c> and <c>-q</c> no part of it; null where the submodule command is not a
    /// <c>foreach</c>, or names no command.
    /// </summary>
    private static string? Foreach(IReadOnlyList<string> command)
    {
        for (var at = 2; at < command.Count; at++)
        {
            if (command[at] == "foreach")
            {
                var script = command.Skip(at + 1).Where(word => word is not ("--recursive" or "-q" or "--quiet" or "--")).ToList();

                return script.Count > 0 ? string.Join(' ', script) : null;
            }

            if (!command[at].StartsWith('-'))
            {
                return null;
            }
        }

        return null;
    }

    /// <summary>
    /// Whether a <c>--smtp-server</c>'s value may name a path, which git runs as the mailer: one written whole from a root
    /// (<c>/</c>, a drive's <c>C:\</c>), one the shell makes so (<c>~/bin/m</c>), and one an expansion gives.
    /// </summary>
    private static bool NamesAPath(string value)
        => value.StartsWith('/') || value.StartsWith('~') || Expansion(value) is not null
            || (value.Length > 2 && char.IsAsciiLetter(value[0]) && value[1] == ':' && value[2] is '\\' or '/');

    /// <summary>
    /// The value a git option carries at <paramref name="at"/>, as git's parse-options reads it: <c>--name value</c> or
    /// <c>--name=value</c> by any prefix of its name, which git takes for the whole where it is no other option's; a short
    /// <c>-x value</c> or <c>-xvalue</c>, and the letter at the end of a cluster or inside one (<c>-dx value</c>,
    /// <c>-dxvalue</c>), the letters before it ones that take no value. Where <paramref name="gluedOnly"/>, only the glued
    /// forms (<c>--name=value</c>, <c>-xvalue</c>), as git reads an option whose argument is optional. Read so where a
    /// prefix or a letter may be another option's too - a value misread is a command refused, never one let through - but
    /// for an option of the subcommand's own that a prefix would reach (<paramref name="theirOwn"/>), which git reads by its
    /// exact name first. Null where the word names none of <paramref name="longNames"/> or <paramref name="shortLetters"/>,
    /// or names one with no value to read.
    /// </summary>
    private static (string Value, int Next)? GitOptionValue(IReadOnlyList<string> words, int at, IReadOnlyList<string> longNames, string shortLetters, bool gluedOnly, IReadOnlyList<string>? theirOwn = null)
    {
        var word = words[at];

        if (word.StartsWith("--", StringComparison.Ordinal) && word.Length > 2)
        {
            var named = word[2..].Split('=', 2);

            if ((theirOwn ?? []).Contains(named[0], StringComparer.Ordinal) || !longNames.Any(name => name.StartsWith(named[0], StringComparison.Ordinal)))
            {
                return null;
            }

            return named.Length == 2 ? (named[1], at + 1)
                : !gluedOnly && at + 1 < words.Count ? (words[at + 1], at + 2)
                : null;
        }

        if (word.Length < 2 || word[0] != '-' || word[1] == '-')
        {
            return null;
        }

        for (var letter = 1; letter < word.Length; letter++)
        {
            if (shortLetters.IndexOf(word[letter]) >= 0)
            {
                return letter + 1 < word.Length ? (word[(letter + 1)..], at + 1)
                    : !gluedOnly && at + 1 < words.Count ? (words[at + 1], at + 2)
                    : null;
            }
        }

        return null;
    }

    /// <summary>
    /// The words a program runs, each it fills in an <see cref="InputWord"/> whole - a word with a name put inside it is
    /// that name's, whatever it holds - and one after them where <paramref name="adds"/> and it names none.
    /// </summary>
    private static List<string> Filled(IReadOnlyList<string> executed, Func<string, bool> fills, bool adds)
    {
        var filled = executed.Select(word => fills(word) ? InputWord : word).ToList();

        if (adds && !executed.Any(fills))
        {
            filled.Add(InputWord);
        }

        return filled;
    }

    /// <summary>A word fd or parallel fills in: <c>{}</c>, <c>{/}</c>, <c>{//}</c>, <c>{.}</c>, <c>{/.}</c>, <c>{1}</c>, <c>{#}</c> and their kind.</summary>
    private static readonly System.Text.RegularExpressions.Regex Placeholder = LinearRegex.Compile(@"\{[^{},\s]*\}");

    /// <summary>
    /// The words <c>env -S</c> splits its string into, by env's own rules, not the shell's: apart at
    /// whitespace alone - a ';', a '|' or a '&lt;' a character like any - a single or a double
    /// quote's text kept as it stands, a '#' where a word begins ending the string, and a
    /// <c>${NAME}</c> kept as the expansion it is. A backslash, whose escapes env reads by rules of its own (<c>\c</c> ends
    /// the string, <c>\_</c> parts words), a quote that does not close and a comment a line end
    /// follows are refused.
    /// </summary>
    /// <exception cref="NotSupportedException">The string holds what this does not read, named.</exception>
    private static List<string> SplitWords(string text)
    {
        var words = new List<string>();
        var word = new System.Text.StringBuilder();
        var inWord = false;

        for (var at = 0; at < text.Length; at++)
        {
            var character = text[at];

            if (character == '\\')
            {
                throw new NotSupportedException($"env -S '{text}' holds a backslash, whose escapes env reads by rules of its own, which this does not read");
            }

            if (character is ' ' or '\t' or '\n' or '\r' or '\f' or '\v')
            {
                if (inWord)
                {
                    words.Add(word.ToString());
                    word.Clear();
                    inWord = false;
                }

                continue;
            }

            if (character == '#' && !inWord)
            {
                return text.IndexOfAny(['\n', '\r'], at) < 0
                    ? words
                    : throw new NotSupportedException($"env -S '{text}' holds a comment a line end follows, which this does not read");
            }

            if (character is '\'' or '"')
            {
                var close = text.IndexOf(character, at + 1);

                if (close < 0)
                {
                    throw new NotSupportedException($"env -S '{text}' holds a quote that does not close, which this does not read");
                }

                word.Append(text, at + 1, close - at - 1);
                at = close;
                inWord = true;
                continue;
            }

            word.Append(character);
            inWord = true;
        }

        if (inWord)
        {
            words.Add(word.ToString());
        }

        return words;
    }

    /// <summary>
    /// A variable cmd expands as it runs a line, where its delayed expansion is on: <c>!NAME!</c>, with its modifiers
    /// (<c>!P:~0!</c>, <c>!P:a=b!</c>) and whatever its name holds.
    /// </summary>
    private static readonly System.Text.RegularExpressions.Regex DelayedVariable = LinearRegex.Compile(@"![^!\r\n]+!");

    /// <summary>
    /// A tilde the shell takes from a variable at a word's start, before a separator or the word's end: <c>~+</c> and
    /// <c>~-</c>, and the directory stack's <c>~N</c>, <c>~+N</c> and <c>~-N</c> - the tilde in its group, the separator
    /// after it, where one stands, matched too.
    /// </summary>
    private static readonly System.Text.RegularExpressions.Regex TildeVariable = LinearRegex.Compile(@"^(?<tilde>~(?:[+-]?[0-9]+|[+-]))(?:$|[/\\])");

    /// <summary>
    /// How long the tilde at <paramref name="word"/>'s start is that the shell takes from a variable's value
    /// (<see cref="TildeVariable"/>), every character of it unquoted by <paramref name="quoted"/>; 0 where the word begins
    /// with none: the one reading of where such a tilde ends, for <see cref="Expansion"/> and for whatever reads past it.
    /// </summary>
    /// <param name="word">The word, its quotes read as the shell reads them.</param>
    /// <param name="quoted">How each of its characters stands to the shell, or null where its spelling was not kept.</param>
    internal static int VariableTilde(string word, string? quoted)
        => TildeVariable.Match(word) is { Success: true } match && match.Groups["tilde"] is var tilde
            && ClassesOf(word, quoted)[..tilde.Length].All(character => character == WordQuoting.Open)
            ? tilde.Length
            : 0;

    /// <summary>
    /// The command line <c>env -S</c> (<c>--split-string</c>) takes, the pairs before it and the
    /// words that follow it: null where the words name none. Read before any word of the command
    /// proper, as env reads it (<see cref="EnvWords"/>).
    /// </summary>
    private static (IReadOnlyList<string> Pairs, string Script, IReadOnlyList<string> Tail)? SplitString(IReadOnlyList<string> words)
        => EnvWords(words) is { Split: { } split } read ? (read.Pairs, split, [.. words.Skip(read.At)]) : null;

    /// <summary>
    /// The words env runs once it splits <c>-S</c>'s string: env again, the pairs before the string, the string's own
    /// words and the words after it - for env reads its options on into the words it split, as a <c>-C</c> or an
    /// <c>-i</c> a string holds is env's own (<c>#!/usr/bin/env -S -i bash</c>).
    /// </summary>
    private static IReadOnlyList<string> SplitInto((IReadOnlyList<string> Pairs, string Script, IReadOnlyList<string> Tail) split)
        => ["env", .. split.Pairs, .. SplitWords(split.Script), .. split.Tail];

    /// <summary>
    /// GNU env's options: <c>-u</c> and <c>--unset</c> take a name away, <c>-C</c> and <c>--chdir</c> move where its
    /// command starts, <c>-a</c> and <c>--argv0</c> name it, <c>-S</c> and <c>--split-string</c> give its command line;
    /// the signal ones take their signals after an <c>=</c> alone.
    /// </summary>
    private static readonly OptionTable EnvOptions = new(
        "aCSu",
        string.Empty,
        ["argv0", "chdir", "split-string", "unset"],
        ["block-signal", "default-signal", "ignore-signal"],
        ["debug", "help", "ignore-environment", "list-signal-handling", "null", "version"]);

    /// <summary>The short options of env's that take no value: <c>-i</c> starts its command with no environment.</summary>
    private const string EnvFlags = "i0v";

    /// <summary>
    /// env's own words before its command, as GNU env reads them (<see cref="EnvRead"/>): its NAME=value pairs; its options
    /// (<see cref="EnvOptions"/>), a long one named by its whole name or by any prefix that begins it alone, as getopt_long
    /// names it (<see cref="LongOption"/>), each that takes a value taking it glued or the next word's, in a short cluster
    /// too; and <c>-S</c>'s command line, the split string. Its help and its version run nothing, and nor does an option
    /// missing its value, or given one it takes none of, for env refuses it.
    /// </summary>
    /// <exception cref="NotSupportedException">env is given an option it does not name alone - none of its own, or a prefix of more than one - which env refuses where it is GNU's and another env may take as an option of its own.</exception>
    private static EnvRead EnvWords(IReadOnlyList<string> words)
    {
        var pairs = new List<string>();
        var directories = new List<(string Directory, int Word)>();

        EnvRead Read(int at, string? split) => new(pairs, at, split, directories);

        for (var at = 1; at < words.Count; at++)
        {
            var option = words[at];

            // GNU env sets every word with an '=' before its command, whatever its name: BASH_FUNC_x%%=..., which no shell's
            // assignment spells, among them.
            if (IsEnvPair(option))
            {
                pairs.Add(option);
                continue;
            }

            if (option == "--")
            {
                return Read(at + 1, null);
            }

            // A '-' starts its command with no environment, as -i does: a word of env's own.
            if (option == "-")
            {
                continue;
            }

            if (option.Length < 2 || option[0] != '-')
            {
                return Read(at, null);
            }

            // The option's name - a long one's as getopt_long names it - with its value glued to it, or null.
            var equals = option.IndexOf('=', StringComparison.Ordinal);
            var (name, glued) = option[1] == '-'
                ? (LongOption(equals < 0 ? option[2..] : option[2..equals], EnvOptions).Name, equals < 0 ? null : option[(equals + 1)..])
                : (option[1].ToString(), option.Length > 2 ? option[2..] : null);

            if (option[1] != '-' && EnvFlags.Contains(name, StringComparison.Ordinal))
            {
                // A cluster of flags, a valued letter ending it with its value glued: each read in turn.
                for (var letter = 1; letter < option.Length; letter++)
                {
                    if (EnvFlags.Contains(option[letter], StringComparison.Ordinal))
                    {
                        continue;
                    }

                    (name, glued) = (option[letter].ToString(), letter + 1 < option.Length ? option[(letter + 1)..] : null);
                    break;
                }

                if (EnvFlags.Contains(name, StringComparison.Ordinal))
                {
                    continue;
                }
            }

            var valued = name.Length == 1 ? EnvOptions.ShortValued.Contains(name, StringComparison.Ordinal) : EnvOptions.LongValued.Contains(name, StringComparer.Ordinal);

            if (!valued && !EnvOptions.LongOptional.Contains(name, StringComparer.Ordinal) && !EnvOptions.LongFlags.Contains(name, StringComparer.Ordinal))
            {
                throw new NotSupportedException($"'{option}' names no option of env's alone - none of them, or the start of more than one - which GNU env refuses and another env may take as one of its own, which this does not read");
            }

            if (name is "help" or "version" || (!valued && glued is not null && option[1] == '-' && EnvOptions.LongFlags.Contains(name, StringComparer.Ordinal)))
            {
                // Its help, its version and a flag given a value run nothing.
                return Read(words.Count, null);
            }

            if (!valued)
            {
                continue;
            }

            // A value glued to its option, or the next word; none runs nothing, for env refuses its option.
            var (value, word) = glued is not null ? (glued, at) : at + 1 < words.Count ? (words[at + 1], at + 1) : ((string?)null, at);

            if (value is null)
            {
                return Read(words.Count, null);
            }

            if (name is "S" or "split-string")
            {
                return Read(word + 1, value);
            }

            if (name is "C" or "chdir")
            {
                directories.Add((value, word));
            }

            at = word;
        }

        return Read(words.Count, null);
    }

    /// <summary>
    /// Whether <paramref name="word"/> is a pair GNU env sets before its command: any word with an <c>=</c> that is no
    /// option of its own, whatever its name holds - env sets <c>BASH_FUNC_x%%=() { ...; }</c>, which bash imports as a
    /// function, as surely as a name a shell's assignment spells (<see cref="IsAssignment"/>).
    /// </summary>
    private static bool IsEnvPair(string word) => word.Length > 0 && word[0] != '-' && word.Contains('=', StringComparison.Ordinal);

    /// <summary>
    /// env's own words, as <see cref="EnvWords"/> reads them.
    /// </summary>
    /// <param name="Pairs">Its NAME=value pairs.</param>
    /// <param name="At">Where its command begins: after the split string where one is given, or past every word where a help or a version runs nothing.</param>
    /// <param name="Split">The split string <c>-S</c> gives, or null.</param>
    /// <param name="Directories">The directories <c>-C</c> and <c>--chdir</c> start its command in, each with the word that names it, in the order given.</param>
    private sealed record EnvRead(List<string> Pairs, int At, string? Split, List<(string Directory, int Word)> Directories);

    /// <summary>
    /// The commands that move the commands after them to another directory, by their names in any case: the shell's
    /// <c>cd</c>, <c>pushd</c> and <c>chdir</c>, and PowerShell's <c>Set-Location</c> and <c>Push-Location</c> with their
    /// aliases - <c>sl</c>, and the shell's three names, which PowerShell gives them too. A program that starts what it
    /// runs elsewhere - env's <c>-C</c>, pwsh's <c>-WorkingDirectory</c> - is read as a <c>cd</c> before it
    /// (<see cref="MovesOf"/>), so this is the one list of every move, which the heavy check and a set-up's confinement read.
    /// </summary>
    internal static IReadOnlyList<string> Movers { get; } = ["cd", "pushd", "chdir", "Set-Location", "sl", "Push-Location"];

    /// <summary>
    /// The directories the program <paramref name="words"/> begin with starts what it runs in, or works in - env's
    /// <c>-C</c> and <c>--chdir</c>, cmake's <c>-E chdir</c>, PowerShell's <c>-WorkingDirectory</c>, tar's, make's,
    /// ninja's and git's <c>-C</c>, patch's <c>-d</c> (<see cref="OwnDirectories"/>) - each a move read as a <c>cd</c>
    /// is (<see cref="Moved"/>); none where the program moves nothing.
    /// </summary>
    private static IReadOnlyList<string> MovesOf(IReadOnlyList<string> words)
        => [.. MoveWordsOf(words).Select(move => move.Directory)];

    /// <summary>The moves of <see cref="MovesOf"/>, each with the word of <paramref name="words"/> that names its directory.</summary>
    private static IReadOnlyList<(string Directory, int Word)> MoveWordsOf(IReadOnlyList<string> words)
        => words.Count == 0 ? []
            : Is(Name(words[0]), "env") ? EnvWords(words).Directories
            : Is(Name(words[0]), "cmake") ? (CMakeRuns(words)?.Moved is { } moved ? [moved] : [])
            : Is(Name(words[0]), "powershell", "pwsh") ? PowerShellDirectories(words)
            : OwnDirectories(words);

    /// <summary>
    /// Whether the word of <paramref name="command"/> at <paramref name="at"/> may be a program that runs: the command's own
    /// program, past its environment, or any word after a program that runs the words after it (<see cref="CommandRunners"/>),
    /// whose options and their values this does not read. A word of any other program's is that program's data.
    /// </summary>
    /// <param name="command">A command's words, its environment before them.</param>
    /// <param name="at">Which word.</param>
    public static bool RunsAt(IReadOnlyList<string> command, int at)
    {
        ArgumentNullException.ThrowIfNull(command);

        var environment = EnvironmentOf(command);

        return at == environment || (at > environment && environment < command.Count && RunsItsWords(command[environment]));
    }

    /// <summary>
    /// Whether <paramref name="word"/> names a program that may start what it runs in another directory, or work in one
    /// (<see cref="MovesOf"/>): asked before the words after it are copied for that question, so a long command is not copied
    /// at each of its words.
    /// </summary>
    private static bool MayMove(string word)
        => Is(Name(word), "env", "cmake", "powershell", "pwsh", "tar", "gtar", "bsdtar", "make", "gmake", "bmake", "ninja", "git", "patch");

    /// <summary>
    /// A move to <paramref name="directory"/>, as the command it is - <c>cd -- directory</c>, before the command it starts
    /// there - so every path after it is read where it lands, as after the shell's own cd, by the one reader of moves.
    /// </summary>
    private static AnalyzedCommand Moved(string directory) => new(["cd", "--", directory], []);

    /// <summary>
    /// The scripts <paramref name="name"/> would run with <paramref name="words"/>, each ready for
    /// the shell reader, where it names one; null where it names none. Where it runs a script this
    /// cannot read - a shell that reads its script from what an earlier command printed, a script
    /// file named by an expansion - it is refused, where <paramref name="program"/> says the words
    /// are a command's own; a word another program takes as its argument (<c>which bash</c>) is
    /// never refused so.
    /// </summary>
    /// <param name="name">The program's name, as <see cref="Name"/> reads it.</param>
    /// <param name="words">The program and its words.</param>
    /// <param name="quoted">How each word's characters stand to the shell, kept in step with <paramref name="words"/>.</param>
    /// <param name="redirects">The redirects the shell makes for the command the words stand in.</param>
    /// <param name="program">Whether the words are a command's own, its program first, rather than another program's arguments.</param>
    /// <param name="inputGiven">Whether the command's input is given by what stands around it (<see cref="AnalyzedCommand.InputGiven"/>).</param>
    /// <param name="files">Where each script file it runs by its name is added, unseen here (<see cref="ScriptFile"/>); none where null.</param>
    private static IReadOnlyList<string>? Into(string name, IReadOnlyList<string> words, IReadOnlyList<string> quoted, IReadOnlyList<ShellRedirect> redirects, bool program, bool inputGiven = true, List<string>? files = null)
    {
        if (Is(name, "fish"))
        {
            return FishScripts(name, words, redirects, program, inputGiven);
        }

        // cross-env-shell hands the words after its pairs (CrossEnvSetters) to a shell as one command line: each rewritten as
        // cross-env rewrites its command's words (CrossEnvRewritten), joined with spaces as node joins what it hands a shell,
        // read as a POSIX shell's and as cmd's, which runs it on Windows.
        if (Is(name, "cross-env-shell"))
        {
            var command = CrossEnvSetters(words).At;

            if (command >= words.Count)
            {
                return null;
            }

            var line = string.Join(' ', CommandWords.From(words, command).Select(CrossEnvRewritten));

            return [.. new[] { line, CmdAsPosix(line) }.Distinct(StringComparer.Ordinal)];
        }

        // A shell's words before its script are read by its own grammar (ShellGrammars), a help or a version running nothing.
        if (Is(name, Shells))
        {
            return ShellScripts(name, words, quoted, redirects, program, inputGiven, files);
        }

        if (Is(name, "source", "."))
        {
            return words.Count > 1 ? ScriptFile(words[1], name, redirects, program, quoted: At(quoted, 1), inputGiven: inputGiven, files: files) : null;
        }

        if (Is(name, "cmd"))
        {
            for (var at = 1; at < words.Count; at++)
            {
                if (words[at] == "/?")
                {
                    return null;
                }

                // /k runs what it is given as /c does, and stays open after: what it runs is read
                // as /c's is. cmd takes the command glued to either too.
                if (words[at].StartsWith("/c", StringComparison.OrdinalIgnoreCase) || words[at].StartsWith("/k", StringComparison.OrdinalIgnoreCase))
                {
                    var glued = words[at][2..];
                    var script = string.Join(' ', (glued.Length > 0 ? [glued] : Array.Empty<string>()).Concat(words.Skip(at + 1)));

                    return script.Length > 0 ? [CmdAsPosix(script)] : null;
                }
            }

            return Input(name, redirects, program, CmdAsPosix, inputGiven: inputGiven);
        }

        if (Is(name, "powershell", "pwsh"))
        {
            // Windows PowerShell's command begins at its first word that is neither a parameter nor a
            // parameter's value, its parameters read by their own table; pwsh takes a script file so.
            string? file = null;

            for (var at = 1; at < words.Count; at++)
            {
                var option = words[at];

                if (option == "-")
                {
                    return Input(name, redirects, program, PowerShellAsPosix, inputGiven: inputGiven);
                }

                if (PowerShellParameter(option) is not { } parameter)
                {
                    if (Is(name, "powershell"))
                    {
                        return [PowerShellAsPosix(string.Join(' ', words.Skip(at)))];
                    }

                    file ??= option;
                    continue;
                }

                if (parameter.Length == 0)
                {
                    continue;
                }

                // Help, and pwsh's version, run nothing; Windows PowerShell's -Version names the engine it runs, by its value.
                if (parameter == "?" || "help".StartsWith(parameter, StringComparison.Ordinal)
                    || (Is(name, "pwsh") && "version".StartsWith(parameter, StringComparison.Ordinal)))
                {
                    return null;
                }

                if ("version".StartsWith(parameter, StringComparison.Ordinal))
                {
                    at++;
                    continue;
                }

                if (parameter == "ec" || "encodedcommand".StartsWith(parameter, StringComparison.Ordinal))
                {
                    return at + 1 < words.Count ? [PowerShellAsPosix(Decode(words[at + 1]))] : null;
                }

                // A '-' as the command or the file is the input, as a '-' alone is.
                if (parameter is "cwa" or "commandwithargs" || "command".StartsWith(parameter, StringComparison.Ordinal))
                {
                    return at + 1 >= words.Count ? null
                        : words[at + 1] != "-" ? [PowerShellAsPosix(string.Join(' ', words.Skip(at + 1)))]
                        : Input(name, redirects, program, PowerShellAsPosix, inputGiven: inputGiven);
                }

                if ("file".StartsWith(parameter, StringComparison.Ordinal))
                {
                    return at + 1 >= words.Count ? null
                        : words[at + 1] == "-" ? Input(name, redirects, program, PowerShellAsPosix, inputGiven: inputGiven)
                        : ScriptFile(words[at + 1], name, redirects, program, PowerShellAsPosix, inputGiven: inputGiven, files: files);
                }

                // Windows PowerShell's other parameters: a valued one's value passed, a switch alone; one it does not
                // know may take the word after it, where its command would begin.
                if (Is(name, "powershell"))
                {
                    if (WindowsPowerShellValued.Any(valued => valued.StartsWith(parameter, StringComparison.Ordinal)))
                    {
                        at++;
                    }
                    else if (!WindowsPowerShellSwitches.Any(known => known.StartsWith(parameter, StringComparison.Ordinal)))
                    {
                        return program
                            ? throw new NotSupportedException($"'{option}' is an option of Windows PowerShell's own this does not know, which may take the word after it as its value")
                            : null;
                    }
                }
                else if ((IsWorkingDirectory(parameter) || PwshValued.Any(valued => valued.StartsWith(parameter, StringComparison.Ordinal)))
                    && at + 1 < words.Count && PowerShellParameter(words[at + 1]) is null)
                {
                    // pwsh's valued parameters - its working directory, its execution policy - pass their value, which is no
                    // script file: taken for one, the script pwsh reads from its input would go unread. A word that is
                    // itself a parameter is read as one, never passed as a value, so the command it may begin is read.
                    at++;
                }
            }

            return file is not null ? ScriptFile(file, name, redirects, program, PowerShellAsPosix, inputGiven: inputGiven, files: files)
                : Input(name, redirects, program, PowerShellAsPosix, inputGiven: inputGiven);
        }

        // trap's first word is the command it runs at a signal; script's and flock's -c, and the
        // words watch runs through the shell, are command lines of their own.
        if (Is(name, "trap"))
        {
            var first = words.Skip(1).SkipWhile(word => word == "--").FirstOrDefault();

            return first is null or "-" or "-p" or "-l" or "-P" ? null : [first];
        }

        if (Is(name, "script", "flock"))
        {
            if (words.Skip(1).Any(word => word is "--help" or "-h" or "--version" or "-V"))
            {
                return null;
            }

            for (var at = 1; at < words.Count; at++)
            {
                if (words[at] is "-c" or "--command" && at + 1 < words.Count)
                {
                    return [words[at + 1]];
                }

                if (words[at].StartsWith("--command=", StringComparison.Ordinal))
                {
                    return [words[at]["--command=".Length..]];
                }
            }

            return null;
        }

        // -x runs the words as they are, each read as its own program's. A word its grammar does not name refuses
        // the command only where the words are a command's own: as another program's argument (cargo watch -s, grep watch
        // -i) watch runs nothing.
        if (Is(name, "watch"))
        {
            (int At, bool Exec)? watched;

            try
            {
                watched = WatchCommandAt(words);
            }
            catch (NotSupportedException) when (!program)
            {
                return null;
            }

            return watched is { Exec: false, At: var at } && at < words.Count ? [string.Join(' ', words.Skip(at))] : null;
        }

        return null;
    }

    /// <summary>
    /// A script file a shell is handed: unseen, as help says, where a word names it; the input itself
    /// where it names the input (<c>/dev/stdin</c>, <c>/dev/fd/0</c>), read as <see cref="Input"/>
    /// reads it - and refused where an expansion names it (<c>bash &lt;(curl ...)</c>,
    /// <c>source $F</c>) or another open descriptor does (<c>/dev/fd/3</c>), where the words are a
    /// command's own, for what it runs is what another command printed. The expansion is read where
    /// the shell would make it: a file named in quotes is a file of that name, not one a variable
    /// gave. A file named plainly is added to <paramref name="files"/>, where its word names what runs.
    /// </summary>
    private static IReadOnlyList<string>? ScriptFile(string file, string name, IReadOnlyList<ShellRedirect> redirects, bool program, Func<string, string>? spelled = null, string? quoted = null, bool inputGiven = true, List<string>? files = null)
    {
        // A word whose braces spell several files names each of them: none an expansion names is a script this reads,
        // and none of what they spell either.
        if (WordPattern.Braces(file, quoted) is { } braced)
        {
            foreach (var (word, mask) in braced.Spellings())
            {
                if (Unread(word, mask) is { } each)
                {
                    throw new NotSupportedException($"'{word}' names the script it runs by {each}, which this does not read");
                }
            }

            files?.Add(file);
            return null;
        }

        if (Folded(file) is "/dev/stdin" or "/dev/fd/0" or "/proc/self/fd/0")
        {
            return Input(name, redirects, program, spelled, inputGiven);
        }

        if (program && Unread(file, quoted) is { } unread)
        {
            throw new NotSupportedException($"'{file}' names the script it runs by {unread}, which this does not read");
        }

        // A file named plainly: what runs is what it holds, unseen here, which the word names.
        files?.Add(file);
        return null;
    }

    /// <summary>
    /// What names a script file by what this does not read - an expansion, or an open descriptor's own name however its
    /// path is spelled (<c>/dev//stdin</c>, <c>/dev/../dev/fd/3</c>), or relative to where the command may stand
    /// (<c>stdin</c>, <c>fd/3</c>) - or null.
    /// </summary>
    private static string? Unread(string file, string? quoted = null)
        => Expansion(file, quoted) ?? (OpenDescriptor.IsMatch(Folded(file)) ? "an open descriptor" : null);

    /// <summary>A POSIX path with its doubled slashes, its '.' and its '..' folded away, as the system walks it.</summary>
    private static string Folded(string path)
    {
        var parts = new List<string>();

        foreach (var part in path.Split('/'))
        {
            if (part is "" or ".")
            {
                continue;
            }

            if (part == ".." && parts.Count > 0 && parts[^1] != "..")
            {
                parts.RemoveAt(parts.Count - 1);
            }
            else if (part != ".." || !path.StartsWith('/'))
            {
                parts.Add(part);
            }
        }

        return (path.StartsWith('/') ? "/" : string.Empty) + string.Join('/', parts);
    }

    /// <summary>An open descriptor's own name: <c>stdin</c> and its kind, <c>fd/N</c>, under any directory - <c>/dev</c>, <c>/proc/&lt;process&gt;</c> - or none.</summary>
    private static readonly System.Text.RegularExpressions.Regex OpenDescriptor = LinearRegex.Compile(@"(^|/)(stdin|stdout|stderr|fd/\d+)$");

    /// <summary>
    /// The script a program that reads one from its input is given: a here-string's or a
    /// here-document's text, spelled for the shell reader; null where a file is its input - a
    /// script file, unseen as any is. A program given no input of its own reads the one around it
    /// (<paramref name="inputGiven"/>): what an earlier command printed, or a text the command's starter
    /// writes to it, refused where the words are a command's own; or, where nothing gives it one -
    /// a set-up's line or a runner's step, given no input - no script at all, null.
    /// </summary>
    private static IReadOnlyList<string>? Input(string name, IReadOnlyList<ShellRedirect> redirects, bool program, Func<string, string>? spelled = null, bool inputGiven = true)
    {
        // The shell reads what the last redirect of its descriptor 0 gives it: a text, or a file
        // unseen as any script file is; one duplicated from another descriptor, or named by one,
        // is what an earlier command printed.
        switch (redirects.LastOrDefault(redirect => redirect.Descriptor == 0))
        {
            case { Operator: "<<<" } text:
                return [spelled is null ? text.Target : spelled(text.Target)];
            case { Operator: not "<&" } file when Unread(file.Target) is not { } || !program:
                return null;
            case { } other when program:
                throw new NotSupportedException($"'{name}' reads the script it runs from '{other}', which this does not read");
        }

        return program && inputGiven
            ? throw new NotSupportedException($"'{name}' reads the script it runs from its input, which this does not read")
            : null;
    }

    /// <summary>
    /// The programs that run the words after their own options as a command, which this does not strip - their options
    /// are theirs to read - each program each runs past its own options read as a program (<see cref="ProgramsAt"/>):
    /// named by an expansion, refused as the command's own is; heavy by its name; and among any other program's words read
    /// as that program's data (<see cref="CommandAt"/>).
    /// </summary>
    public static IReadOnlyList<string> CommandRunners { get; } =
        ["setsid", "stdbuf", "ionice", "chrt", "taskset", "unshare", "nsenter", "prlimit", "numactl", "cpulimit", "firejail", "flock",
         "torsocks", "proxychains", "proxychains4", "faketime", "strace", "ltrace", "valgrind", "caffeinate", "chroot", "runuser",
         "watch", "ssh", "wsl", "start", "call", "dtach", "abduco", "daemonize"];

    /// <summary>Whether <paramref name="program"/> runs the words after its own options (<see cref="CommandRunners"/>), by its name in any case.</summary>
    public static bool RunsItsWords(string program) => CommandRunners.Contains(Name(program), StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// What fish runs, its options read as fish reads them, getopt's way - a short option's value glued after it or the
    /// next word, a long option's after an '=' or the next word, and a long option named by any prefix that begins it
    /// alone. Its version, or an option missing its value, runs nothing. Any script it runs - a <c>-c</c>'s, a <c>-C</c>'s
    /// (<c>--init-command</c>), its script file, its input - is run by fish's own grammar, whose quotes, escapes and
    /// commands are no POSIX shell's (<c>'a\''</c> is one quoted word to fish, and <c>not</c> runs the command after it):
    /// never read as a POSIX shell's script (<see cref="UnreadGrammar"/>).
    /// </summary>
    /// <exception cref="NotSupportedException">
    /// Where the words are a command's own: an option this does not know, which may take a value; and a script it runs.
    /// </exception>
    private static IReadOnlyList<string>? FishScripts(string name, IReadOnlyList<string> words, IReadOnlyList<ShellRedirect> redirects, bool program, bool inputGiven = true)
    {
        var scripts = new List<string>();
        var commanded = false;
        var at = 1;

        for (; at < words.Count && words[at].Length > 1 && words[at][0] == '-'; at++)
        {
            var word = words[at];

            if (word == "--")
            {
                at++;
                break;
            }

            // Each option the word gives, with the value of one that takes a value.
            var given = new List<(char Letter, string? Value)>();

            if (word.StartsWith("--", StringComparison.Ordinal))
            {
                var equals = word.IndexOf('=', StringComparison.Ordinal);
                var spelled = equals < 0 ? word[2..] : word[2..equals];
                var named = FishLongOptions.Where(option => option.Name.StartsWith(spelled, StringComparison.Ordinal)).ToList();
                var letter = named.FirstOrDefault(option => option.Name == spelled) is { Name: not null } exact ? exact.Letter
                    : named.Count == 1 ? named[0].Letter
                    : '\0';

                if (letter == '\0')
                {
                    return program
                        ? throw new NotSupportedException($"'{word}' is an option of fish's own this does not read, which may take the word after it as its value")
                        : null;
                }

                given.Add((letter, !FishValued.Contains(letter) ? null
                    : equals >= 0 ? word[(equals + 1)..]
                    : at + 1 < words.Count ? words[++at]
                    : null));
            }
            else
            {
                for (var index = 1; index < word.Length; index++)
                {
                    var letter = word[index];

                    if (FishValued.Contains(letter))
                    {
                        given.Add((letter, index + 1 < word.Length ? word[(index + 1)..] : at + 1 < words.Count ? words[++at] : null));
                        break;
                    }

                    if (!FishFlags.Contains(letter))
                    {
                        return program
                            ? throw new NotSupportedException($"'{word}' gives an option of fish's own this does not read, which may take the word after it as its value")
                            : null;
                    }

                    given.Add((letter, null));
                }
            }

            foreach (var (letter, value) in given)
            {
                if (letter == 'v' || (FishValued.Contains(letter) && value is null))
                {
                    return null;
                }

                if (letter is 'c' or 'C')
                {
                    scripts.Add(value!);
                    commanded |= letter == 'c';
                }
            }
        }

        // fish's grammar is no POSIX shell's: a script it runs - a -c's or a -C's, a file, its input - is never read as one.
        var fromFile = !commanded && at < words.Count;
        var fromInput = !commanded && !fromFile && (inputGiven || redirects.Any(redirect => redirect.Descriptor == 0));

        if (scripts.Count == 0 && !fromFile && !fromInput)
        {
            return null;
        }

        // What hands it its script: each -c's and -C's, and the words after them, which the script may run; or its file.
        List<HandedRun> places = [.. scripts.Select(script => new HandedRun(script))];

        if (commanded)
        {
            places.AddRange(words.Skip(at).Select(word => new HandedRun(word)));
        }
        else if (fromFile)
        {
            places.Add(new HandedRun(words[at], name, $"the script '{name}' runs"));
        }

        return UnreadGrammar(name, "fish", program, places);
    }

    /// <summary>fish's long options, each with the short option it stands for; one with no short option a letter fish has none of.</summary>
    private static readonly (string Name, char Letter)[] FishLongOptions =
    [
        ("command", 'c'), ("init-command", 'C'), ("features", 'f'), ("debug", 'd'), ("debug-output", 'o'),
        ("debug-stack-frames", 'D'), ("interactive", 'i'), ("login", 'l'), ("no-execute", 'n'), ("print-rusage-self", '1'),
        ("print-debug-categories", '2'), ("profile", 'p'), ("profile-startup", '3'), ("private", 'P'), ("help", 'h'),
        ("version", 'v'), ("no-config", 'N'),
    ];

    /// <summary>fish's options that take a value, as their short letters - and profile-startup's, which has none.</summary>
    private const string FishValued = "cCpdfDo3";

    /// <summary>fish's short options that take no value.</summary>
    private const string FishFlags = "hPilNnv";

    /// <summary>
    /// A shell's script and the words after it - its own $0, $1 and on, which the script may run: read as scripts too, but
    /// a word another program fills in, which the script's own reading decides where it runs it.
    /// </summary>
    private static IReadOnlyList<string> ScriptAndArguments(string script, IEnumerable<string> after)
        => [script, .. after.Where(word => word != InputWord)];

    /// <summary>
    /// The shells whose <c>-c</c> takes a script, each's options read by its own grammar (<see cref="ShellGrammars"/>), by the
    /// names their packages install them under - fish's read on their own (<see cref="FishScripts"/>); a csh's script, and a
    /// fish's, never read (<see cref="UnreadGrammar"/>).
    /// </summary>
    private static readonly string[] Shells =
    [
        "sh", "bash", "rbash", "bash-static", "zsh", "rzsh", "zsh-static", "dash", "ash", "hush", "ksh", "ksh93", "rksh", "mksh", "lksh",
        "mksh-static", "pdksh", "oksh", "posh", "yash", "csh", "tcsh",
    ];

    /// <summary>A decoded <c>-EncodedCommand</c>: base64 of the script as PowerShell writes it, UTF-16LE.</summary>
    private static string Decode(string encoded)
    {
        try
        {
            return System.Text.Encoding.Unicode.GetString(Convert.FromBase64String(encoded));
        }
        catch (FormatException)
        {
            // Not base64: read it as the script it would have been, a word at a time.
            return encoded;
        }
    }

    /// <summary>
    /// A cmd script spelled for the shell reader: cmd quotes with double quotes alone and escapes
    /// with a caret, while a backslash, a single quote, a dollar and a backtick are its ordinary
    /// characters - each escaped here - and its lone '&amp;' runs the next command once the one
    /// before it ends, spelled ';' - so the reader splits the script where cmd does, and runs
    /// nothing of it in the background.
    /// </summary>
    private static string CmdAsPosix(string script)
    {
        var builder = new System.Text.StringBuilder(script.Length);
        var quoted = false;

        for (var at = 0; at < script.Length; at++)
        {
            var character = script[at];

            if (character == '"')
            {
                quoted = !quoted;
                builder.Append(character);
            }
            else if (!quoted && character == '^' && at + 1 < script.Length)
            {
                builder.Append('\\').Append(script[++at]);
            }
            else if (character is '\\' or '$' or '`' || (!quoted && character == '\''))
            {
                builder.Append('\\').Append(character);
            }
            else if (!quoted && character == '&' && at + 1 < script.Length && script[at + 1] == '&')
            {
                builder.Append("&&");
                at++;
            }
            else if (!quoted && character == '&' && (at == 0 || script[at - 1] is not ('>' or '<')))
            {
                // cmd's lone '&' runs the next command once the one before it ends, as a ';' does - never in the
                // background; a redirect's ('2>&1', '>&2') stays one.
                builder.Append(';');
            }
            else
            {
                builder.Append(character);
            }
        }

        return builder.ToString();
    }

    /// <summary>
    /// The command with its wrapper stripped - <paramref name="name"/> and its own options and
    /// values gone, so <c>nohup dotnet build</c> is the <c>dotnet build</c> it runs,
    /// and <c>env A=1 git push</c> the <c>A=1 git push</c> it is, as <c>cmake -E env A=1 git push</c> is
    /// (<see cref="CMakeRuns"/>) - or null where <paramref name="name"/> wraps nothing. What <c>xargs</c> hands its command from its input
    /// stands as <see cref="InputWord"/>, an expansion: at its replace string, else after the
    /// command's words, so what its words would run is not decided without it. How each word
    /// stands to the shell is stripped with them, in step. env's, cross-env's and cmake <c>-E env</c>'s pairs are handed back
    /// apart, the environment the command is given, and the words left are a view over the wrapper's own from where its
    /// command begins (<see cref="CommandWords"/>), nothing copied - xargs' too, which reads what it fills in among them as
    /// such (<see cref="CommandWords.Filled"/>).
    /// </summary>
    private static (IReadOnlyList<string> Pairs, IReadOnlyList<string> Words, IReadOnlyList<string> Quoted)? Stripped(string name, IReadOnlyList<string> words, IReadOnlyList<string> quoted)
    {
        if (!Is(name, "env", "cross-env", "nohup", "time", "timeout", "nice", "xargs", "command", "builtin", "exec", "busybox", "cmake"))
        {
            return null;
        }

        // The wrapper's own spelling from here on: its options are read in the one case each of its
        // kinds writes them.
        name = name.ToLowerInvariant();

        if (name == "cross-env")
        {
            // Its pairs, the command's environment as env's are - spelled as cross-env sets them, made here, so their spelling
            // is not kept - then the command: it takes no option of its own.
            var (pairs, command) = CrossEnvSetters(words);

            return (pairs, CommandWords.From(words, command), CommandWords.From(quoted, command));
        }

        if (name == "env")
        {
            // Its pairs, the command's environment - spelled as env reads them, made here, so their spelling is not kept -
            // then the command; -S's command line is read by the flattener above this.
            var read = EnvWords(words);

            return (read.Pairs, CommandWords.From(words, read.At), CommandWords.From(quoted, read.At));
        }

        if (name == "cmake")
        {
            // A wrapper only where one of its commands runs another (-E env, time, chdir), env's pairs then the command's
            // environment as env's are; where it starts in another directory, the move was followed before this.
            if (CMakeRuns(words) is not { } cmake)
            {
                return null;
            }

            return (cmake.Pairs, CommandWords.From(words, cmake.At), CommandWords.From(quoted, cmake.At));
        }

        if (name == "xargs")
        {
            // A replace string - -I's, -i's or --replace's - is where the input goes; without one the input follows the
            // command's words. With no command of its own it echoes what it is handed.
            if (XargsOptions(words) is not { } xargs)
            {
                return null;
            }

            var (start, replace) = xargs;

            // What xargs fills from its input is an expansion, wherever it stands among these words: a view over them that
            // reads each such word as one, nothing copied, so an xargs within xargs is read in the same pass. They are
            // made as it runs, not read from the command line, so their spelling is not kept.
            var filled = start < words.Count ? CommandWords.Filled(words, start, replace) : CommandWords.Filled(["echo"], 0, replace);

            return ([], filled, CommandWords.Blank(filled));
        }

        // A word xargs fills from its input is an expansion wherever the shell would leave it alone, so the words a
        // wrapper leaves keep the spelling it read them with. command -v and -V say what a name is and run nothing: no
        // wrapper, its words each tried as a program still.
        return CommandAt(name, words) is { } at ? ([], CommandWords.From(words, at), CommandWords.From(quoted, at)) : null;
    }

    /// <summary>
    /// xargs' own options, read by its grammar in the one table of them (<see cref="WrapperReadings"/>): where its command
    /// begins - the first word that is none, or past a <c>--</c> - and the replace string its <c>-I</c>, <c>-i</c> or
    /// <c>--replace</c> gives, where one does; null where it runs none, its help or its version asked.
    /// </summary>
    /// <exception cref="NotSupportedException">A word names no option of xargs' alone.</exception>
    private static (int At, string? Replace)? XargsOptions(IReadOnlyList<string> words)
    {
        var read = WrapperReadings["xargs"].Read(words);
        var (at, given) = (read.At, read.Given);
        string? replace = null;

        foreach (var (option, value) in given)
        {
            replace = option switch
            {
                "I" => value,
                "i" or "--replace" => value ?? "{}",
                _ => replace,
            };
        }

        return at is { } command ? (command, replace) : null;
    }

    /// <summary>
    /// Where the command a wrapper (<see cref="Stripped"/>) or a runner (<see cref="CommandRunners"/>) runs begins among
    /// <paramref name="words"/>, its own name first: past its own options, each with the value it takes, and the words it
    /// reads before the command - timeout's duration whatever its form, taskset's mask, chrt's priority, chroot's root,
    /// flock's lock, faketime's time, abduco's session - each as its own grammar reads them, by the one table of them
    /// (<see cref="WrapperReadings"/>), nice's <c>-n10</c>, <c>--adjustment=5</c> and <c>-5</c>, exec's <c>-a</c> and GNU
    /// time's <c>-f</c> and <c>-o</c> among them - the tool a .NET tool runner runs
    /// (<see cref="ToolAt"/>), cross-env's command past its pairs (<see cref="CrossEnvSetters"/>), and the command cmake's
    /// <c>-E env</c>, <c>-E time</c> and <c>-E chdir</c> run (<see cref="CMakeRuns"/>). Null where it runs no command of those
    /// words on this machine - ssh's runs on its host; wsl's without <c>-e</c> and watch's without <c>-x</c> are command
    /// lines read as scripts of their own (<see cref="ScriptsItRuns"/>, <see cref="Into"/>), and flock's <c>-c</c> and
    /// runuser's without <c>-u</c> run a shell's - where it runs none (<c>command -v</c>, a process's settings by its id),
    /// and where the program is neither. The one reading of a wrapper's and a runner's own options: the wrapper stripped,
    /// and the program a runner runs (<see cref="ProgramsAt"/>), alike. Read only as far as where the command begins, so a
    /// walk of the programs a command's wrappers run reads each word once.
    /// </summary>
    /// <param name="name">The program's name, as <see cref="Name"/> reads it.</param>
    /// <param name="words">The program and its words.</param>
    /// <exception cref="NotSupportedException">
    /// env is given an option it does not name alone (<see cref="EnvWords"/>), a wrapper or a runner whose grammar the table
    /// holds whole an option none of it names (<see cref="WrapperReadings"/>), or cmake's <c>-E env</c> a change of the
    /// environment this does not read (<see cref="CMakeRuns"/>).
    /// </exception>
    private static int? CommandAt(string name, IReadOnlyList<string> words)
    {
        if (Is(name, "env"))
        {
            return EnvWords(words) is { Split: null } read ? read.At : null;
        }

        if (Is(name, "watch"))
        {
            return WatchCommandAt(words) is { Exec: true, At: var watched } ? watched : null;
        }

        if (Is(name, "wsl"))
        {
            return WslCommandAt(words) is { Exec: true, At: var run } ? run : null;
        }

        if (Is(name, "dotnet", "dnx"))
        {
            return ToolAt(name, words);
        }

        if (Is(name, "cmake"))
        {
            return CMakeRuns(words)?.At;
        }

        if (Is(name, "cross-env"))
        {
            return CrossEnvSetters(words).At;
        }

        return WrapperReadings.TryGetValue(Name(name), out var reading) ? reading.Read(words).At : null;
    }

    /// <summary>
    /// Where the tool a .NET tool runner runs begins among <paramref name="words"/>, its own name first: <c>dotnet tool run</c>'s
    /// command, <c>dotnet tool exec</c>'s and <c>dnx</c>'s package past their own options, and this tool by the name dotnet runs
    /// a local tool by (<c>dotnet dssharness</c>, <see cref="NamesThisTool"/>). Null for any other of dotnet's commands, whose
    /// words it runs none of.
    /// </summary>
    private static int? ToolAt(string name, IReadOnlyList<string> words)
    {
        var at = 1;

        if (Is(name, "dotnet"))
        {
            if (at < words.Count && NamesThisTool(words[at]))
            {
                return at;
            }

            if (at + 2 >= words.Count || words[at] != "tool" || words[at + 1] is not ("run" or "exec"))
            {
                return null;
            }

            if (words[at + 1] == "run")
            {
                return at + 2;
            }

            at += 2;
        }

        while (at < words.Count && words[at].StartsWith('-'))
        {
            at += ToolRunnerValued.Contains(words[at], StringComparer.Ordinal) ? 2 : 1;
        }

        return at < words.Count ? at : null;
    }

    /// <summary>
    /// Whether <paramref name="word"/>, read as a program's name (<see cref="Name"/>), is this tool: its command - which its
    /// package's name, as a .NET tool runner is told it, is but for case (<see cref="Hosts.ToolPackage"/>) - in any case, by
    /// any path, and with the version a runner is told after an <c>@</c> (<c>dnx DssHarness@0.7.2</c>).
    /// </summary>
    /// <param name="word">The word.</param>
    internal static bool NamesThisTool(string word)
    {
        var name = Name(word);
        var version = name.IndexOf('@', StringComparison.Ordinal);
        var named = version > 0 ? name[..version] : name;

        return named.Equals(Hosts.ToolPackage.Command, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The words of <paramref name="command"/> that may be a program it runs on this machine: its own, past its environment,
    /// and the one each wrapper or runner among them runs, past that one's own options (<see cref="CommandAt"/>) - for cmd's
    /// start, by cmd's own syntax (<see cref="StartPrograms"/>) - and every word after one whose own words this cannot read.
    /// Any other word a runner is given - an option's value, a remote command, a command line of its own, an argument of the
    /// program it runs - is none.
    /// </summary>
    /// <param name="command">A command's words, its environment before them.</param>
    /// <param name="quoted">How each word's characters stand to the shell, in step with the words; null where that was not kept.</param>
    /// <param name="named">The word each program the walk reaches is read as, by where it stands (<see cref="ProgramsRead"/>); each as it is where null.</param>
    internal static IReadOnlySet<int> ProgramsAt(IReadOnlyList<string> command, IReadOnlyList<string>? quoted = null, Func<int, string, string>? named = null)
        => Programs(command, quoted, named).At;

    /// <summary>
    /// The words of <paramref name="command"/> that may be the program it runs in the end (<see cref="ProgramsAt"/>), in the
    /// order they stand: the one its last wrapper or runner runs - its own, where it has none - each that cmd's start may run
    /// where cmd's syntax leaves it open; and the first word, if any, whose own words this cannot read - a wrapper's or a
    /// runner's option its grammar does not name (<see cref="WrapperReadings"/>), a switch cmd's start names none of
    /// (<see cref="StartOptionsEnd"/>) - past which any word may be the program.
    /// Each program of <see cref="ProgramsAt"/> runs one of these, or is one.
    /// </summary>
    /// <param name="command">A command's words, its environment before them.</param>
    /// <param name="quoted">How each word's characters stand to the shell, in step with the words; null where that was not kept.</param>
    internal static (IReadOnlyList<int> Run, int? Unread) ProgramsRun(IReadOnlyList<string> command, IReadOnlyList<string>? quoted = null)
        => Programs(command, quoted) is var programs ? (programs.Run, programs.Unread) : default;

    /// <summary>
    /// The programs of <paramref name="command"/> (<see cref="ProgramsAt"/>), those it runs in the end and the first word
    /// whose own words this cannot read (<see cref="ProgramsRun"/>): each wrapper's or runner's own words read where it
    /// stands (<see cref="CommandAt"/>) through a view of the words from it on (<see cref="CommandWords"/>), nothing copied;
    /// each word walked from once, however many readings of cmd's start reach it - so the walk is linear in the words,
    /// however many wrappers stand in it. A runner whose word it reads before its command may itself be the command, as a
    /// newer version reads it (<see cref="WrapperReading.BeforeMayRun"/>: chrt's priority), is walked on both ways. Why
    /// that first word's own words cannot be read is said as its reading says it, where one cannot.
    /// </summary>
    /// <param name="command">A command's words, its environment before them.</param>
    /// <param name="quoted">How each word's characters stand to the shell, in step with the words; null where that was not kept.</param>
    /// <param name="named">The word each program the walk reaches is read as, by where it stands; each as it is where null.</param>
    private static (IReadOnlySet<int> At, IReadOnlyList<int> Run, int? Unread, string? Why) Programs(IReadOnlyList<string> command, IReadOnlyList<string>? quoted, Func<int, string, string>? named = null)
    {
        ArgumentNullException.ThrowIfNull(command);

        var programs = new HashSet<int>();
        var run = new List<int>();
        var walks = new Stack<int>();
        int? unread = null;
        string? why = null;

        walks.Push(EnvironmentOf(command));

        while (walks.TryPop(out var at))
        {
            // A walk that reaches a word walked from before goes on as that walk did.
            for (; at < command.Count && programs.Add(at);)
            {
                var name = Name(named is null ? command[at] : named(at, command[at]));
                var words = CommandWords.From(command, at);
                List<int>? started = null;
                int? next = null;
                int? also = null;

                try
                {
                    // cmd's start runs the program its own syntax names, walked on through it: one reading, or two where the
                    // words no longer say whether one was its window's title.
                    if (Is(name, "start"))
                    {
                        started = [.. StartPrograms(command, quoted, at)];
                    }
                    else
                    {
                        next = CommandAt(name, words);
                        also = next is null ? null : AlsoAt(name, words);
                    }
                }
                catch (NotSupportedException exception)
                {
                    // Its own words this cannot read: any word after it may be the program it runs - the first such word's
                    // reading saying why.
                    if (unread is null || at < unread)
                    {
                        why = exception.Message;
                    }

                    unread = Math.Min(unread ?? at, at);

                    for (var after = at + 1; after < command.Count; after++)
                    {
                        programs.Add(after);
                    }

                    run.Add(at);
                    break;
                }

                if (started is not null)
                {
                    foreach (var program in started)
                    {
                        walks.Push(program);
                    }

                    break;
                }

                if (next is not { } runs)
                {
                    run.Add(at);
                    break;
                }

                // The word it reads first, which another version runs as the command: walked from as well.
                if (also is { } other)
                {
                    walks.Push(at + other);
                }

                at += runs;
            }
        }

        run.Sort();
        return (programs, run, unread, why);
    }

    /// <summary>
    /// Where among <paramref name="words"/>, a runner's own words its name first, a word it reads before its command stands
    /// that a newer version of it may run as the command instead (<see cref="WrapperReading.BeforeMayRun"/>); null where its
    /// grammar has none, or no such word stands there.
    /// </summary>
    /// <param name="name">The runner's name, as <see cref="Name"/> reads it.</param>
    /// <param name="words">The runner and its words.</param>
    private static int? AlsoAt(string name, IReadOnlyList<string> words)
        => WrapperReadings.TryGetValue(Name(name), out var reading) && reading.BeforeMayRun ? reading.Read(words).Also : null;

    /// <summary>
    /// The words of <paramref name="command"/> cmd's start at <paramref name="at"/> may run, by cmd's own syntax: its first
    /// word, where it stood in double quotes, is its window's title; then its own options (<see cref="StartOptionsEnd"/>);
    /// then the program. A word quoted so after its options, or one whose quoting was not kept, may be the title or the
    /// program, and both readings are taken; a word that is empty was quoted.
    /// </summary>
    private static IEnumerable<int> StartPrograms(IReadOnlyList<string> command, IReadOnlyList<string>? quoted, int at)
    {
        var next = at + StartOptionsEnd(CommandWords.From(command, at), 1);
        var titled = false;

        while (next < command.Count)
        {
            var word = command[next];
            var mask = quoted is not null && next < quoted.Count && quoted[next].Length == word.Length ? quoted[next] : null;

            // Whether the word is the title: surely, maybe, or surely not.
            bool? title = titled ? false
                : word.Length == 0 ? true
                : mask is null ? (bool?)null
                : mask[0] != WordQuoting.DoubleQuoted ? false
                : next == at + 1 ? true
                : (bool?)null;

            if (title != true)
            {
                yield return next;
            }

            if (title == false)
            {
                yield break;
            }

            titled = true;
            next = at + StartOptionsEnd(CommandWords.From(command, at), next - at + 1);
        }
    }

    /// <summary>cmd's start's own switches that take the next word, as Windows' <c>start /?</c> names them: <c>/D</c>'s may be glued to it too.</summary>
    private static readonly string[] StartValued = ["/d", "/node", "/affinity", "/machine"];

    /// <summary>cmd's start's own switches that take no value, as Windows' <c>start /?</c> names them.</summary>
    private static readonly string[] StartSwitches =
        ["/i", "/min", "/max", "/separate", "/shared", "/low", "/normal", "/high", "/realtime", "/abovenormal", "/belownormal", "/wait", "/b"];

    /// <summary>
    /// Where cmd's start's own options end, from <paramref name="at"/> on, as Windows' <c>start /?</c> names them, in any
    /// case: each a word that begins with <c>/</c> - <c>/D</c>'s, <c>/NODE</c>'s, <c>/AFFINITY</c>'s and <c>/MACHINE</c>'s with
    /// the word each takes, <c>/D</c>'s glued to it alike.
    /// </summary>
    /// <exception cref="NotSupportedException">A word with a <c>/</c> names none of start's switches.</exception>
    private static int StartOptionsEnd(IReadOnlyList<string> words, int at)
    {
        while (at < words.Count && words[at].StartsWith('/'))
        {
            var word = words[at].ToLowerInvariant();

            if (StartValued.Contains(word, StringComparer.Ordinal))
            {
                at += at + 1 < words.Count ? 2 : 1;
            }
            else if (StartSwitches.Contains(word, StringComparer.Ordinal) || word.StartsWith("/d", StringComparison.Ordinal))
            {
                at++;
            }
            else
            {
                throw new NotSupportedException($"'{words[at]}' names none of cmd's start's switches, which start refuses or a later start may read as one of its own, which this does not read");
            }
        }

        return at;
    }

    /// <summary>
    /// Where the command watch runs begins among its words - past its own options, each with the value it takes, by its
    /// grammar in the one table of them (<see cref="WrapperReadings"/>) - and whether its <c>-x</c> runs those words as they
    /// are rather than as a shell's command line; null where it runs none, its help or its version asked.
    /// </summary>
    /// <exception cref="NotSupportedException">A word names no option of watch's alone.</exception>
    private static (int At, bool Exec)? WatchCommandAt(IReadOnlyList<string> words)
        => WrapperReadings["watch"].Read(words) is { At: { } at, Given: var given } ? (at, given.Any(option => option.Option is "x" or "--exec")) : null;

    /// <summary>Whether <paramref name="name"/> is one of <paramref name="programs"/>, without regard to case, as a program's name is read here.</summary>
    private static bool Is(string name, params string[] programs)
        => programs.Any(program => name.Equals(program, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// How the word at <paramref name="at"/> stands to the shell, from <paramref name="quoted"/>, or null where the
    /// word's spelling was not kept: a mask to hand <see cref="Expansion"/> with the word itself.
    /// </summary>
    private static string? At(IReadOnlyList<string> quoted, int at)
        => at >= 0 && at < quoted.Count && quoted[at].Length > 0 ? quoted[at] : null;

    /// <summary>
    /// <paramref name="part"/> as it stands in <paramref name="word"/>: how the shell reads it there, cut from
    /// <paramref name="quoted"/> at the place it is found, or null where it is not found or its spelling was not kept -
    /// and a word a caller holds without its place reads as wholly open.
    /// </summary>
    private static string? Within(string word, string? quoted, string part)
    {
        if (quoted is null)
        {
            return null;
        }

        var at = word.IndexOf(part, StringComparison.Ordinal);

        return at >= 0 && at + part.Length <= quoted.Length ? quoted[at..(at + part.Length)] : null;
    }

    /// <summary>
    /// The commands a script runs, read as the system's own shell reads it: split on its
    /// separators, its command substitutions and subshells read as commands of their own, each
    /// command then flattened again - its own words may name a script or carry a wrapper. Each reads the input the
    /// script is given (<paramref name="inputGiven"/>), or the one what stands around it in the script gives it.
    /// </summary>
    private static IEnumerable<Step> FromScript(string script, IReadOnlyList<string> environment, bool inputGiven = false)
    {
        foreach (var command in Script(script, 0))
        {
            // What a command in the background runs - its own words, a script they name - runs in the background with it.
            yield return Step.Into(
                FromWords(command.Words, [.. command.Quoted ?? command.Words.Select(_ => string.Empty)], command.Redirects, environment, inputGiven || command.InputGiven),
                background: command.Background);
        }
    }

    /// <summary>
    /// One step of reading what a command runs: a command read (<see cref="Command"/>), or what a script or a program
    /// another runs holds, read next as steps of its own (<see cref="Inner"/>) - known by its text where it is a script
    /// (<see cref="Script"/>), and run in the background where the command that runs it is (<see cref="Background"/>) - or
    /// a word that names what runs, unseen here (<see cref="Named"/>): a script file a shell runs by its name, a variable;
    /// or what this does not read (<see cref="Refused"/>), with the places its words hand on (<see cref="Places"/>).
    /// </summary>
    private readonly record struct Step(
        AnalyzedCommand? Command,
        IEnumerable<Step>? Inner,
        string? Script,
        bool Background,
        HandedRun? Named = null,
        string? Refused = null,
        IReadOnlyList<HandedRun>? Places = null)
    {
        /// <summary>A command read.</summary>
        public static Step Of(AnalyzedCommand command) => new(command, null, null, false);

        /// <summary>What a script or a program another runs holds, read next.</summary>
        public static Step Into(IEnumerable<Step> inner, string? script = null, bool background = false) => new(null, inner, script, background);

        /// <summary>A word that names what runs, unseen here.</summary>
        public static Step Naming(HandedRun named) => new(null, null, null, false, named);

        /// <summary>
        /// What this does not read, refused for what runs (<see cref="Flattened"/>), with each place its words hand on,
        /// which what a command hands on is read for: a shell's script whose grammar is no POSIX shell's.
        /// </summary>
        public static Step Refusing(string why, IReadOnlyList<HandedRun> places) => new(null, null, null, false, Refused: why, Places: places);
    }

    /// <summary>What a script gone into is known by while it is read (<see cref="Flattened"/>): its text, apart from every words' key.</summary>
    private static string ScriptKey(string script) => ScriptKeyStart + script;

    /// <summary>What every script's key (<see cref="ScriptKey"/>) begins with, and no words' key (<see cref="WordsKey"/>).</summary>
    private const string ScriptKeyStart = "script\n";

    /// <summary>
    /// What the words of a command line another program splits or fills in are known by while they are read
    /// (<see cref="Flattened"/>): each word's length and its text, so no two lists of words share one, and none a script's.
    /// </summary>
    private static string WordsKey(IReadOnlyList<string> words)
        => "words\n" + string.Concat(words.Select(word => $"{word.Length.ToString(System.Globalization.CultureInfo.InvariantCulture)}:{word}"));

    /// <summary>
    /// The commands <paramref name="steps"/> read, in the order a recursive reading would meet them, read on a stack of
    /// its own: each script or program another runs gone into as its step comes, however deep they nest, so no depth of
    /// going into overflows the stack or is refused. A script whose text is met again while it is still being read - one
    /// that runs itself - is not gone into again: the reading in progress reads every command it holds, and what it would
    /// add is that reading's again. What a command in the background runs is in the background with it. Each script gone
    /// into is told to <paramref name="handed"/> as it is, before a command of it is read, and each word a step names what
    /// runs by (<see cref="Step.Named"/>) as the reading meets it; a step this does not read (<see cref="Step.Refused"/>) is
    /// refused where none is given, and where one is, each place it names is told to it.
    /// </summary>
    /// <exception cref="NotSupportedException">A step this does not read, where <paramref name="handed"/> is null.</exception>
    private static IEnumerable<AnalyzedCommand> Flattened(IEnumerable<Step> steps, Action<HandedRun>? handed = null)
    {
        var reading = new Stack<(IEnumerator<Step> Steps, string? Script, bool Background)>();
        var inProgress = new HashSet<string>(StringComparer.Ordinal);

        reading.Push((steps.GetEnumerator(), null, false));

        try
        {
            while (reading.Count > 0)
            {
                var (current, script, background) = reading.Peek();

                if (!current.MoveNext())
                {
                    reading.Pop();
                    current.Dispose();

                    if (script is not null)
                    {
                        inProgress.Remove(script);
                    }

                    continue;
                }

                var step = current.Current;

                if (step.Command is { } command)
                {
                    yield return background && !command.Background ? command with { Background = true } : command;
                    continue;
                }

                if (step.Named is { } named)
                {
                    handed?.Invoke(named);
                    continue;
                }

                // What this does not read: refused where what runs is read; where what a command hands on is, each place its
                // words hand on is told, as each word a step names what runs by is.
                if (step.Refused is { } refused)
                {
                    if (handed is null)
                    {
                        throw new NotSupportedException(refused);
                    }

                    foreach (var place in step.Places ?? [])
                    {
                        handed(place);
                    }

                    continue;
                }

                if (step.Inner is not { } inner || (step.Script is { } text && !inProgress.Add(text)))
                {
                    continue;
                }

                if (handed is not null && step.Script is { } key && key.StartsWith(ScriptKeyStart, StringComparison.Ordinal))
                {
                    handed(new HandedRun(key[ScriptKeyStart.Length..]));
                }

                reading.Push((inner.GetEnumerator(), step.Script, background || step.Background));
            }
        }
        finally
        {
            while (reading.TryPop(out var left))
            {
                left.Steps.Dispose();
            }
        }
    }
}
