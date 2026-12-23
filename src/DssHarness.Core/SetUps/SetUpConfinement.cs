using DssHarness.Core.Agents.Policy;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;
using DssHarness.Core.Testing.Shards;

namespace DssHarness.Core.SetUps;

/// <summary>
/// What a set-up's commands may read where the leg's work is held inside the operating system's isolation under
/// <c>required</c>: none of the trees the agents wrote. A set-up's commands run outside the isolation - what an up command
/// brings up outlives every isolation, and a container engine's socket is hidden inside one - so a command that read such a
/// tree - a compose file, a package's scripts, a script - would run what the agents wrote outside it.
/// </summary>
/// <remarks>
/// <para>
/// Each command runs from <see cref="Directory"/>, an empty directory with no tree above it, so a program that finds its
/// project where it runs or above it - Compose's file, npm's package, make's makefile, git's repository - finds none of
/// the agents', and a path a command names relatively is read there.
/// </para>
/// <para>
/// Each command is a program and its words, handed to it as written with no shell between, and is read before any set-up
/// of the leg is held or comes up by the tables alone, never by a grammar. It is refused - its leg failed - where a value
/// its own env or the leg's environment gives it names a place in one of the trees - a value naming the files a program
/// loads code from, or one of a program's options read word by word, a directory that holds one too (<see cref="Placed"/>),
/// but its PATH, which the walk of a PATH reads alone (<see cref="ProcessRunner.NamesPath"/>, <see cref="OnPath"/>)
/// - or where its working directory or any of its words names a place in one of the trees, or a directory that holds one,
/// which a program handed it may walk - each path a word names read whole, as an
/// option's value after its <c>=</c> or <c>:</c>, and as each part of a <c>source:target</c> or a search path
/// (<see cref="WordPaths.Of"/>) - but a word its program reads as a place on another machine by its host, scp's, sftp's,
/// rsync's and git's (<see cref="HostedOperands"/>), which names none here, and one whose host is this machine -
/// <c>localhost</c> or a name under it, or one of the names and addresses its system reports for itself, no lookup of it
/// asked (<see cref="MachineNames.Tell(string)"/>), untold, saying why, where only a reading that could not be read could
/// name it - read as the place its path names here (<see cref="Local"/>) - a home at the start of a value the environment
/// gives read as the home that environment gives (<see cref="Homed"/>); where a program's words move it, or the command it
/// runs, to another directory (<see cref="ProgramTable.DirectoryOf"/>) - <c>env -C</c>, <c>git -C</c>, <c>tar -C</c>,
/// <c>npm --prefix</c>, each value read as its working directory is, from the directory before it, the words after it read
/// there - a wrapper's command there alone where its row reads where that begins, any other's words there and where it
/// starts - that directory names a place in one of the trees or one that holds one, or is no path at
/// all, or it runs its command where none of its words names - <c>pkexec</c>'s in its user's home, find's
/// <c>-execdir</c>, under another root - or in one a word names that the table does not read (cmake's <c>-E chdir</c>),
/// or that the tree alone tells, its packages not read here (npm's <c>-w</c>), which cannot be told (<see cref="Moved"/>), or in each package of a workspace it finds above where it
/// reads its words, none of them naming it - <c>pnpm install</c> - which only a <c>pnpm-workspace.yaml</c> in the tree
/// the leg works in tells, none of the places it reads them in lying there, unless its <c>--ignore-workspace</c> runs it
/// in its own project alone (<see cref="Sought"/>); where pnpm's check of the project's dependencies before its run's or its
/// exec's command may install them first - its setting read from the environment the command really starts with, this
/// process's own with the leg's and the command's over it (<see cref="ProcessRunner.Sees"/>), past each wrapper as that
/// wrapper hands it on (<see cref="CommandPlace.Past"/>), and from the workspace it finds - and that install, given pnpm's
/// words before its command, seeks a workspace so, or which of its words is its command cannot be told
/// (<see cref="CheckInstall"/>); where the PATH it finds programs on by their names - read directory by directory as the
/// walk of a PATH reads them (<see cref="ProcessRunner.WholeDirectories"/>), the host's program directories around it -
/// holds a directory that is no whole path, which the command reads where it starts and each program it starts where that
/// one stands, so where it leads cannot be told before it runs - or one in a tree, where any program found there is the
/// agents'; where
/// its program, the file of its name the command's start takes on that PATH (<see cref="Own"/>), leads into a tree, or
/// the program a wrapper runs, or a word of one whose words the table does not read that may be one it runs, does on the
/// PATH that wrapper hands it, or is named by its name where that PATH cannot be told (<see cref="Reached"/>);
/// where a word of it names a place by a home or a
/// variable a program may expand - a word starting with <c>~</c>, or its value after its <c>=</c>, or a word holding
/// <c>$</c> or a <c>%NAME%</c> - which cannot be told before it runs (<see cref="Unexpanded"/>); where its program, or the
/// command a wrapper the table reads runs, runs code its words hand it - a shell's <c>-c</c>, an interpreter's
/// <c>-e</c>, awk's program, PowerShell, cmd - or a wrapper whose words the table does not read may run such a program,
/// for what that code reads cannot be told before it runs (<see cref="Code"/>); where a wrapper runs its command on a
/// WSL distribution, which reaches this machine's drives under names of its own, so what its words name there cannot be
/// told (<see cref="ProgramRow.Elsewhere"/>); and where the way to a place it names -
/// a directory of that PATH and its program found there among them - cannot be told past a directory this process could
/// not hold or may not look in, a place that failed to open, a link it may not read, whose target could not be read or
/// that cannot be followed, or a junction to a volume it could not hold (<see cref="UntoldPathException"/>), naming that
/// place - but on Linux and macOS a directory of that PATH past one this process may not search, which the system's own search for a program passes over, is passed over, unless a start
/// would take a program it runs there (<see cref="PassedOver"/>), and on Windows, which passes a folder this process may not
/// open on the way to a place it may, such a directory, and its program the start takes past one, are read where the
/// system opens them by their own paths (<see cref="Bypassed"/>), a directory this process is itself denied there passed
/// over too (<see cref="OpenedDirectory"/>). A script of the user's outside
/// every tree - a shell's or an
/// interpreter's file, a batch file - runs as the command's program or its interpreter's script: the user's program,
/// as npm is.
/// </para>
/// </remarks>
/// <param name="trees">The trees the agents wrote, as this machine spells them: the one the leg works in, the run's, and the main checkout.</param>
/// <param name="directory">The empty directory each command runs from, outside every tree.</param>
/// <param name="fileSystem">Follows the links along a place a command names, as the system would.</param>
/// <param name="platform">This machine: its home, and whether its programs are found by Windows' rules.</param>
/// <param name="permissions">
/// Whether a file is one a command's start would run (<see cref="IFilePermissions.IsExecutable"/>): the predicate the start
/// takes its program on the PATH by (<see cref="Taken"/>).
/// </param>
/// <param name="sees">
/// The environment a process started with the given one over this process's own has, as the runner its commands start by
/// reads it (<see cref="LegSetUps.Sees"/>, which a run hands it); where none is given, the process start's own reading
/// (<see cref="ProcessRunner.Sees"/>), the one a runner reads by default (<see cref="IProcessRunner.Sees"/>).
/// </param>
public sealed class SetUpConfinement(
    IReadOnlyList<string> trees,
    string directory,
    IFileSystem fileSystem,
    IHostPlatform platform,
    IFilePermissions permissions,
    Func<IReadOnlyDictionary<string, string?>, IReadOnlyDictionary<string, string?>>? sees = null)
{
    /// <summary>The environment a process started with the given one has (<see cref="ProcessRunner.Sees"/>).</summary>
    private readonly Func<IReadOnlyDictionary<string, string?>, IReadOnlyDictionary<string, string?>> _sees
        = sees ?? (environment => ProcessRunner.Sees(environment).AsReadOnly());

    /// <summary>The trees the agents wrote, none of which a command reads.</summary>
    public IReadOnlyList<string> Trees { get; } = trees ?? throw new ArgumentNullException(nameof(trees));

    /// <summary>The empty directory each command runs from, with no tree above it, where it names no working directory of its own.</summary>
    public string Directory { get; } = !string.IsNullOrWhiteSpace(directory) ? directory : throw new ArgumentException("A confinement runs its commands from a directory.", nameof(directory));

    /// <summary>
    /// Why <paramref name="line"/>, given <paramref name="environment"/> and its own variables over it, may not run outside
    /// the isolation - as a sentence's middle, after the command - or null where it reads none of the trees.
    /// </summary>
    /// <param name="line">The command, its inputs filled in.</param>
    /// <param name="environment">The values the leg's environment gives every command it runs.</param>
    /// <param name="programDirectories">What the PATH of each command the leg runs is given around its own; none where left out.</param>
    /// <exception cref="UntoldPathException">
    /// Where the file of a program named by a Windows short name leads cannot be told past a place
    /// (<see cref="ProgramFiles.LongName"/>): raised as it came, never read as a long name not found, so the one owner of
    /// an untold place (<see cref="KnownCauses.RefusalOfTheRun"/>, <see cref="KnownCauses.Meaning"/>) ends the run
    /// refused, naming the place - never a defect.
    /// </exception>
    public string? Refusal(SetUpCommandLine line, EnvironmentVariables environment, ProgramDirectories? programDirectories = null)
    {
        ArgumentNullException.ThrowIfNull(line);
        ArgumentNullException.ThrowIfNull(environment);

        // Where it runs from first: a directory inside a tree would hand it the tree, whatever its words say.
        try
        {
            if (TreeHolding(Directory) is { } holding)
            {
                return $"would run from '{Directory}', which lies in '{holding}', which the agents wrote";
            }
        }
        catch (UntoldPathException ex)
        {
            return $"would run from '{Directory}', where its links lead {ex.Past}";
        }

        // A working directory of its own is where it runs, and is read as a word naming a place, from where it would run
        // otherwise: a place in a tree, or one holding one, hands it the tree.
        var start = line.Directory ?? Directory;
        var given = line.Env.Count == 0 ? environment : new EnvironmentVariables([.. environment, .. line.Env]);
        IReadOnlyList<string> words = [line.FileName, .. line.Arguments];
        var homes = Homes(given, line, words);

        if (line.Directory is { } directory && Named(directory, Directory, holds: true, homes) is { } runsIn)
        {
            return $"runs in its workingDirectory, which {runsIn}";
        }

        // Each value as the program that reads it reads it (ProgramVariables): its own assignment of a variable that chooses
        // what runs and hands code hands the command code; then the places each value names.
        foreach (var (name, value) in given.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            // The PATH, in any spelling the start gives it in, is read by the walk of a PATH alone (OnPath), never as a value
            // too: read here, a directory of it the system's own search passes over would refuse the command all the same.
            if (ProcessRunner.NamesPath(name))
            {
                continue;
            }

            var row = ProgramVariables.RowOf(name);

            if (row is not null && line.Env.ContainsKey(name) && ProgramVariables.Hands(row, value) is { } why)
            {
                return $"is given {name} by its own env, which {row.Said}{why}, so what it runs cannot be told before it runs - "
                    + "run a script of your own outside every tree that sets it, in its place";
            }

            if (Placed(value, row, start, homes) is { } named)
            {
                return $"is given {name} by {Giver(line, name)}, which {named}";
            }
        }

        // The environment its process really starts with - this one's own, the leg's and its own over it, as its start layers
        // them (LegSetUps.Start), the host's program directories around its PATH as the start puts them - whose PATH finds its
        // program, every program it starts by its name and every one a wrapper it hands that environment runs. Each PATH read
        // once, whatever the count of the programs asked of it.
        var started = ProcessRunner.Around(_sees(PhaseEnvironment.Layered(environment, line.Env)), programDirectories ?? ProgramDirectories.None);
        var path = started.TryGetValue(ProcessRunner.PathVariable, out var set) ? set : null;
        var paths = new Dictionary<string, PathRead>(StringComparer.Ordinal);

        if (Own(line.FileName, start, path, paths) is { } own)
        {
            return own;
        }

        // Where it starts, as the one reading of a configured command's place reads it in the tree the leg works in: what tells
        // the workspace a program runs its command in each package of (CommandPlace.Sought), and the environment each wrapper
        // hands on.
        var place = Trees is [var tree, ..] ? Place(start, tree, started) : null;
        var reached = new List<ReachedProgram>();

        if (Code(words, start, homes, place, reached, out var hosted, out var directories) is { } code)
        {
            return code;
        }

        // Each word as its program is handed it - the program among them: one its program reads as a place on another
        // machine names none here; one on this machine by its host, the place its path names here (Local), and one whose host
        // cannot be told from this machine, where a reading of its own that could name it could not be read, is refused; any other, a home or a
        // variable a program may expand first, then every path it names. This machine's names are asked once, at the first.
        MachineNames? names = null;

        for (var at = 0; at < words.Count; at++)
        {
            var word = words[at];

            foreach (var from in directories.Of(at))
            {
                var why = !hosted.TryGetValue(at, out var operand) ? Unexpanded(word) ?? Named(word, from, holds: true, homes)
                    : (names ??= platform.OwnNames).Tell(operand.Host) switch
                    {
                        { Is: ServerIs.ThisMachine } => Local(word, operand, from, homes),
                        { Is: ServerIs.Untold, Why: var untold } => $"reads '{word}' on the machine '{operand.Host}' names, which cannot be told from this one before it runs, for {untold}",
                        _ => null,
                    };

                if (why is not null)
                {
                    return why;
                }
            }
        }

        // Last, each program a wrapper runs, or may: the file its name finds on the PATH the wrapper hands it.
        return reached.Select(program => Reached(program, paths)).FirstOrDefault(why => why is not null);
    }

    /// <summary>
    /// Why <paramref name="word"/>, which its program reads as a place on this machine by its host
    /// (<see cref="MachineNames.Tell(string)"/>: <c>localhost:x</c>, <c>127.0.0.1:x</c>, <c>[::1]:x</c>, this machine's own
    /// name or the address of one of its interfaces), may not be read
    /// outside the isolation - read where the program it logs in to as the account this runs as reads it: its path a local
    /// place, one that is no whole path, and a <c>~</c> or <c>~/</c> at its start, under that account's home as the system
    /// keeps it (<see cref="IHostPlatform.AccountHome"/>), as a word naming a place is read (<see cref="Named"/>); on
    /// Windows a <c>/</c> before a drive (<c>/C:/x</c>) its drive's. What cannot be told before it runs is why: a place a
    /// server there serves - an rsync daemon's module, a repository git's daemon or a web server serves - whose directory
    /// the server's configuration gives (<see cref="HostedWord.Served"/>); a path under another account's home - a user
    /// named before the host, or <c>~user</c>; a variable or a home the shell or the program there may expand
    /// (<see cref="Unexpanded"/>); a pattern it may expand; and a home the system keeps none of. Null where it names no tree.
    /// </summary>
    private string? Local(string word, HostedWord operand, string start, LineHomes homes)
    {
        var here = $"reads '{word}' on this machine, which '{operand.Host}' names, and";

        if (operand.Served is { } served)
        {
            return $"{here} names {served}, so where it reads cannot be told before it runs";
        }

        var path = operand.Path;

        if (path.StartsWith('~'))
        {
            if (path.Length > 1 && path[1] != '/')
            {
                return $"{here} names a place in another account's home, which cannot be told before it runs";
            }

            path = path.Length > 2 ? path[2..] : string.Empty;
        }

        if (Unexpanded(path) is { } unexpanded)
        {
            return $"{here} {unexpanded}";
        }

        if (path.AsSpan().IndexOfAny('*', '?', '[') >= 0)
        {
            return $"{here} names places by a pattern in '{path}', which the program there may expand, so where it reads cannot be told before it runs";
        }

        if (platform.Current == PlatformId.Windows && path.Length > 2 && path[0] == '/' && path[2] == ':')
        {
            path = path[1..];
        }

        if (!Path.IsPathRooted(path))
        {
            if (operand.User is { } user)
            {
                return $"{here} names a place in the home of '{user}' there, which cannot be told before it runs";
            }

            if (platform.AccountHome is not { } home)
            {
                return $"{here} names a place in this account's home, which the system keeps none of, so where it reads cannot be told before it runs";
            }

            path = Path.Join(home, path);
        }

        return Named(path, start, holds: true, homes) is { } why ? $"{here} {why}" : null;
    }

    /// <summary>Where a command starts, <paramref name="start"/>, in <paramref name="tree"/>, with the environment it <paramref name="sees"/>.</summary>
    /// <param name="start">Where it starts.</param>
    /// <param name="tree">The tree the leg works in.</param>
    /// <param name="sees">Every variable of the environment it starts with.</param>
    private CommandPlace Place(string start, string tree, IReadOnlyDictionary<string, string?> sees)
        => new(start, tree, platform.PlatformKey, fileSystem, name => sees.TryGetValue(name, out var value) ? value : null, () => sees)
        {
            AccountHome = platform.AccountHome,
            Scripts = new ProjectScripts(),
        };

    /// <summary>
    /// Why the program <paramref name="words"/> runs - read through each wrapper whose row reads where its command begins
    /// (<see cref="ProgramTable.DirectoryOf"/>, its <c>begins</c>), to the command it runs, given the words its row gives it in
    /// the place of its own where it does (<see cref="CommandStart.Line"/>: corepack's use runs the manager's install) - runs code or a command its words hand it, which no
    /// grammar here reads, so what that code reads cannot be told before it runs: a program the table holds as one that takes
    /// code, or that runs code or a command only by its options, or a wrapper, where a word of it hands it one
    /// (<see cref="ProgramTable.HandsCode"/>) - any word, for one whose code may stand anywhere among its words; and past a
    /// wrapper whose own words the table does not read, any word or piece of one naming a program that takes code, which it
    /// may run, or that hands one a program named before it may run code or a command by, read in any of its places
    /// (<see cref="ProgramTable.HandsAnywhere"/>). A wrapper that runs a command, or may, on another system that reaches this
    /// machine's files under names of its own (<see cref="ProgramRow.Elsewhere"/>: wsl's <c>-e</c>, its distribution's
    /// <c>/mnt</c>) runs one whose words name no place this reading tells. A batch file is no such program here: a script of the user's, its words
    /// handed to it as the one quoting of them says (<see cref="BatchFiles"/>). A program named by a Windows short name is
    /// read as its long name, or cannot be told (<see cref="Program"/>). Each program on the way read with the directory its words move it to
    /// (<see cref="Moved"/>, the workspace it seeks among them, <see cref="Sought"/>) and the install pnpm's check of the
    /// project's dependencies may run before its command (<see cref="CheckInstall"/>), past each wrapper in the environment
    /// that wrapper hands its command (<see cref="CommandPlace.Past"/>); and a wrapper of commands of its own
    /// (<see cref="WrappedStart.Instead"/>, <see cref="WrappedStart.Unnamed"/>: corepack's) whose start is unread is refused,
    /// for which of them it runs cannot be told - never read as one that runs only programs its words name
    /// (<see cref="MayRun"/>). Null where it runs no such code. Each word looked at a fixed number of times: linear in the
    /// words.
    /// </summary>
    /// <param name="words">The program and its words.</param>
    /// <param name="start">Where it starts.</param>
    /// <param name="homes">The homes its values may name, for a directory a program's words move it to, read as its workingDirectory is.</param>
    /// <param name="place">Where it starts, in the tree the leg works in (<see cref="CommandPlace.Sought"/>); none where there is no tree.</param>
    /// <param name="reached">
    /// Given each program a wrapper on the way runs, and each word of one whose words the table does not read that may be one
    /// it runs, for where its name leads to be read (<see cref="Reached"/>) - but a program the wrapper runs that is its own
    /// (<see cref="ProgramRow.RunsItsOwn"/>).
    /// </param>
    /// <param name="hosted">
    /// The words the program it runs - past each wrapper the table reads - reads as a place on a machine by its host, by their
    /// index among <paramref name="words"/> (<see cref="HostedOperands.Of"/>); none where it runs none such, or what it runs
    /// cannot be told.
    /// </param>
    /// <param name="directories">The directories each of <paramref name="words"/> is read from (<see cref="WordDirectories"/>).</param>
    private string? Code(
        IReadOnlyList<string> words,
        string start,
        LineHomes homes,
        CommandPlace? place,
        List<ReachedProgram> reached,
        out IReadOnlyDictionary<int, HostedWord> hosted,
        out WordDirectories directories)
    {
        var at = 0;
        (string Name, ProgramRow Row)? by = null;

        // The PATH the program being read is given, and the last one a wrapper's own words tell.
        string? told = null;

        // Whether the words of the program it stands at are its wrapper's, none of the line's (corepack's use).
        var worded = false;

        hosted = new Dictionary<int, HostedWord>();
        directories = new WordDirectories([start]);

        while (at < words.Count)
        {
            Work.Step();

            var here = directories.Last;

            if (Program(words[at], here[^1], place, out var program) is { } unnamed)
            {
                return unnamed;
            }

            if (place is { Unheard: null })
            {
                told = place.Variable(ProcessRunner.PathVariable);
            }

            if (by is { Row.RunsItsOwn: false } wrapper && place is not null)
            {
                reached.Add(new ReachedProgram(words[at], wrapper.Name, Word: null, place.Unheard is null ? told : null, place.Searched, place.Unheard, here));
            }

            // Its program as its long name, so a wrapper's row reads its own words.
            var command = new WordsFrom(words, at, program);
            var row = ProgramTable.RowOf(program);

            if (row is null || ReferenceEquals(row, ProgramTable.BatchFile))
            {
                return null;
            }

            if (ProgramTable.HandsCode(row, command) is { } handing)
            {
                return $"runs '{ProgramTable.Name(program)}', which {row.Said}{(handing == command[0] ? string.Empty : $", given '{handing}'")}, {CodeUntold}";
            }

            // The directory it runs its command in, or reads its words from, where its words move it - and its manager's
            // settings, read where it finds them (CommandPlace.Configured): a place the walk there cannot see past is refused
            // naming it, never raised out of the confinement nor read as no setting that moves it.
            var placed = ProgramTable.DirectoryOf(row, command, out var begins);
            DirectoryMoved move;

            try
            {
                move = CommandPlace.PlacedFrom(place, row, placed, here);
            }
            catch (UntoldPathException ex)
            {
                return $"runs '{ProgramTable.Name(program)}', whose settings files may move it, read where it finds them from '{here[^1]}', where its links lead {ex.Past}";
            }

            if (Moved(move, program, at, here, homes, place, directories, remedied: !worded) is { } moved)
            {
                return moved;
            }

            // The install pnpm's check of the project's dependencies may run before its command - its run's, its exec's - read
            // as that command of pnpm's own is, from where it starts.
            if (place is not null && CheckInstall(command, row, move.Alone, here, directories.Last, homes, place) is { } installs)
            {
                return installs;
            }

            if (row.Role != ProgramRole.Wrapper)
            {
                var from = at;
                hosted = HostedOperands.Of(row, command, platform.Current == PlatformId.Windows).ToDictionary(word => from + word.Index);
                return null;
            }

            if (begins is { Read: true, Index: null })
            {
                return null;
            }

            // A command run on another system that reaches this machine's files under names of its own: what its words name
            // there is no place this reading tells.
            if (row.Elsewhere is { } elsewhere)
            {
                return $"runs '{ProgramTable.Name(program)}', whose command runs {elsewhere}, so what its words name cannot be told before it runs - "
                    + "bring what it serves up by hand";
            }

            if (begins.Index is { } next)
            {
                // Its command given words in the place of those after its first (corepack's use: the manager's install),
                // read in their place; each word of the line is still read as a place where it is handed one.
                words = begins.Line(words, at);
                worded |= begins.Worded;
                at += next;
                by = (ProgramTable.Name(program), row);
                place = place?.Past(ProgramTable.Name(program), row, begins);
                continue;
            }

            // A wrapper of commands of its own (corepack's use, up) whose start is unread may run any of them.
            if (row.Start is { Instead.Count: > 0 } or { Unnamed.Count: > 0 })
            {
                return $"runs '{ProgramTable.Name(program)}', which runs commands of its own, and which of its words is one cannot be told, so what it runs "
                    + "cannot be told before it runs";
            }

            return MayRun(command, directories.Last, homes, place?.Past(ProgramTable.Name(program), row, begins), told, reached);
        }

        return null;
    }

    /// <summary>
    /// Why the install pnpm's check of the project's dependencies runs before <paramref name="command"/>'s own
    /// (<see cref="RunnerStart.PnpmCheckInstall"/>: before its run's handler's words and its exec, and a command of its own
    /// the project overrides with a script) may not run outside the
    /// isolation, where the check may install - its setting read where pnpm reads it from any directory it reads its words
    /// in, <paramref name="reads"/> - the one its <c>--dir</c> moves it to alone, where it moves itself first
    /// (<see cref="DirectoryMoves.Itself"/>) - (<see cref="RunnerStart.PnpmChecked"/>, the workspace it finds from there told by
    /// <paramref name="place"/>): that install read as the command of pnpm's own it is, given pnpm's words before its command
    /// as pnpm gives them, its move judged as the command's own is (<see cref="Moved"/>) from the directories it starts in,
    /// <paramref name="here"/> - the workspace it runs in each package of sought as each install's is; where which of its
    /// words is its command cannot be told and one that may be is such a command, that it may install, so what its words
    /// name cannot be told; and where the way to the workspace its setting is read from cannot be told past a place, naming
    /// it. Null where no such install runs, or it may run. Each refusal of an install says what has the check read as
    /// installing (<see cref="PnpmCheck.By"/>), and each ends saying what lifts it for this command, where anything here does:
    /// pnpm's <c>--ignore-workspace</c> before its command, which that install is given too, and the check's variables set
    /// where pnpm starts to a value under which it installs nothing (<see cref="RunnerStart.PnpmCheckQuieting"/>) - each tried
    /// by reading the check again as the command so changed makes it, and said only where it is let run then, so no refusal
    /// says to do what the command does already, nor what changes nothing: a variable past a wrapper whose environment no
    /// reading tells, or beside a pnpmfile's hooks, an option where which word is pnpm's command cannot be told - never the
    /// remedy of the install's own seek, which given after the command leaves the check's install as it is. Read a fixed
    /// count of times, in each each directory asked once and the install read once, each settings file read once for the
    /// whole line however many runs of pnpm it holds (<see cref="CommandPlace.Scripts"/>): linear in the words.
    /// </summary>
    /// <param name="command">The program and its words.</param>
    /// <param name="row">The program's row.</param>
    /// <param name="alone">Whether its words run it outside any workspace (<see cref="DirectoryMoved.Alone"/>).</param>
    /// <param name="here">The directories it starts in.</param>
    /// <param name="reads">The directories it reads its words in.</param>
    /// <param name="homes">The homes its values may name.</param>
    /// <param name="place">Where the line starts, in the tree the leg works in.</param>
    private string? CheckInstall(IReadOnlyList<string> command, ProgramRow row, bool alone, IReadOnlyList<string> here, IReadOnlyList<string> reads, LineHomes homes, CommandPlace place)
    {
        var name = ProgramTable.Name(command[0]);
        var checking = place with { Start = here[^1] };

        if (Refused(alone, []) is not { } refused)
        {
            return null;
        }

        var lifts = new List<string>();

        if (row.Moves?.Workspace?.Ignoring is [var ignoring, ..] && Refused(true, []) is null)
        {
            lifts.Add($"give {name} {ignoring} before its command");
        }

        if (RunnerStart.PnpmCheckQuieting.FirstOrDefault(names => Refused(alone, names) is null) is { } quieting)
        {
            lifts.Add($"start it with {RunnerStart.PnpmCheckQuiet(quieting)}");
        }

        return lifts.Count == 0 ? refused : $"{refused} - {ReportText.Clauses(lifts, "or")}";

        // Why the command may not run, given pnpm's --ignore-workspace before its command or not, its check's variables
        // `quieted` set to a value under which it installs nothing.
        string? Refused(bool apart, IReadOnlyList<string> quieted)
        {
            if (RunnerStart.PnpmCheckInstall(command[0], new WordsFrom(command, 1, null), apart) is not { } install)
            {
                return null;
            }

            foreach (var each in reads)
            {
                PnpmCheck check;

                try
                {
                    check = RunnerStart.PnpmChecked(RunnerStart.PnpmQuieted(checking.Runner(each, apart), quieted), install.Overriding);
                }
                catch (UntoldPathException ex)
                {
                    return $"runs '{name}', whose check of the project's dependencies before '{install.Before}' reads its setting from the workspace it finds "
                        + $"from '{each}', where its links lead {ex.Past}";
                }

                if (!check.Installs)
                {
                    continue;
                }

                var first = $"runs '{name}', whose check of the project's dependencies before '{install.Before}' may install them first ({check.By})";

                if (install.Arguments is not { } arguments)
                {
                    return $"{first}, and which of its words is its command cannot be told, so what its words name cannot be told before it runs";
                }

                IReadOnlyList<string> line = [command[0], .. arguments];

                return Moved(CommandPlace.PlacedFrom(place, row, ProgramTable.DirectoryOf(row, line, out _), here), command[0], 0, here, homes, place, new WordDirectories(here), remedied: false) is { } why
                    ? $"{first}, as a command that {why}"
                    : null;
            }

            return null;
        }
    }

    /// <summary>
    /// Why the program <paramref name="program"/>, at <paramref name="at"/> among a command's words, may not run outside the
    /// isolation for the directory its words move it to, <paramref name="moved"/>, from the directories it starts in,
    /// <paramref name="here"/>: one none of its words names, which cannot be told; and each value naming one read as a
    /// workingDirectory is, from the directory before it (<see cref="Named"/>). Else that directory - where the system finds
    /// it, as a change of directory reads it (<see cref="Found"/>) - is where the words after it are read from in
    /// <paramref name="directories"/>, its command's alone where its row reads where that begins, every word after its name
    /// alone where it moves itself there first (<see cref="DirectoryMoves.Itself"/>: pnpm's <c>--dir</c>, git's <c>-C</c>), else every word of
    /// it there and where it starts, each value's own from the directory before it. A home it gives its command
    /// (<see cref="DirectoryMoved.Home"/>: firejail's <c>--private=dir</c>) is a place the command writes, read as a
    /// workingDirectory is from where it starts, and where it may run it: its words read there too. The home of the account
    /// that starts it, where it runs its command there (<see cref="DirectoryMoved.AccountHome"/>: run0's <c>--empower</c>),
    /// is read so, as the system keeps it - none kept is why. One that may name a file in the directory
    /// (<see cref="DirectoryMoved.ByFile"/>: mvn's <c>-f</c>) moves it to that file's, or to itself where a directory stands
    /// there, and where neither stands there yet its words are read in both. A value the system takes
    /// for no path at all (<see cref="NoPath"/>), which no directory is changed to, is why; and so is the workspace it runs
    /// its command in each package of, where its words make it seek one (<see cref="DirectoryMoved.Workspace"/>), sought
    /// from each directory it reads its words in by <paramref name="place"/> (<see cref="Sought"/>), saying to give it the
    /// option that runs it alone where it is <paramref name="remedied"/> - not for words its wrapper gives it in the place of
    /// the line's (<see cref="CommandStart.Worded"/>: corepack's use), which no option of the line reaches. Null where it may
    /// run.
    /// </summary>
    private string? Moved(DirectoryMoved moved, string program, int at, IReadOnlyList<string> here, LineHomes homes, CommandPlace? place, WordDirectories directories, bool remedied = true)
    {
        if (!moved.Moves)
        {
            return null;
        }

        if (moved.Untold is { } untold)
        {
            return $"runs '{ProgramTable.Name(program)}', which runs its command {untold}, so what its words name cannot be told before it runs";
        }

        var before = here;

        // The home of the account that starts it, as the system keeps it (run0's --empower, --area=): read as a value naming
        // the directory is, the words after it read there and where it starts.
        if (moved.AccountHome)
        {
            if (platform.AccountHome is not { } account)
            {
                return $"runs '{ProgramTable.Name(program)}' in the home of the account that starts it, which the system keeps none of";
            }

            if (Named(account, account, holds: true, homes) is { } why)
            {
                return $"runs '{ProgramTable.Name(program)}' in '{account}', the home of the account that starts it, which {why}";
            }

            before = [account];
        }

        for (var each = 0; each < moved.Values.Count; each++)
        {
            var value = moved.Values[each];

            if (Judged(value, at + moved.Words[each], before, homes, directories, out before) is { } why)
            {
                return $"runs '{ProgramTable.Name(program)}' in '{value}', which {why}";
            }
        }

        // A file in the directory in its place (mvn's -f): its directory, read as a value naming it is.
        if (moved.ByFile)
        {
            List<string> theirs = [.. before.Where(named => !fileSystem.DirectoryExists(named)).Select(Path.GetDirectoryName).OfType<string>()];

            foreach (var its in theirs)
            {
                if (Named(its, its, holds: true, homes) is { } why)
                {
                    return $"runs '{ProgramTable.Name(program)}' in '{its}', which {why}";
                }
            }

            before = [.. before.Where(named => !fileSystem.FileExists(named)).Union(theirs, StringComparer.Ordinal)];
        }

        // The workspace it runs its command in each package of, from each directory it reads its words in (pnpm's install):
        // told only by the tree the leg works in, which none of them lies in.
        if (place is not null && Sought(moved, program, here[^1], before, homes, place, remedied) is { } unsought)
        {
            return unsought;
        }

        // A home it gives its command, read from where it starts whatever else moves it: a place the command writes, and
        // runs in where its start lies under the home that one hides - its words read there too.
        IReadOnlyList<string> home = [];

        if (moved.Home is { } given && Judged(given.Value, at + given.At, here, homes, directories, out home) is { } unhomed)
        {
            return $"runs '{ProgramTable.Name(program)}' giving its command the home '{given.Value}', which {unhomed}";
        }

        directories.From(
            moved.Command is { } command ? at + command : at + 1,
            moved.Command is null ? [.. here.Union(before, StringComparer.Ordinal).Union(home, StringComparer.Ordinal)] : [.. before.Union(home, StringComparer.Ordinal)]);

        return null;
    }

    /// <summary>
    /// Why the program <paramref name="program"/>, whose words make it run its command in each package of a workspace it
    /// finds above where it reads them (<see cref="DirectoryMoved.Workspace"/>: pnpm's install), may not run outside the
    /// isolation, sought from each directory it reads its words in, <paramref name="reads"/>, by the one reading of a
    /// configured command's place (<see cref="CommandPlace.Sought"/>) started in <paramref name="start"/>: where that
    /// cannot be told - none of those directories lies in the tree the leg works in, so what the program finds above them
    /// no commit holds, or a variable names one outside it - saying to give it the option that runs it in its own project
    /// alone (<see cref="WorkspaceRecursion.Ignoring"/>), where it is <paramref name="remedied"/>; a workspace found in the tree, read as a value naming a directory
    /// is (<see cref="Named"/>); and a way there that cannot be told past a place, naming it. Null where it runs in its own
    /// project alone.
    /// </summary>
    private string? Sought(DirectoryMoved moved, string program, string start, IReadOnlyList<string> reads, LineHomes homes, CommandPlace place, bool remedied)
    {
        if (moved.Workspace is not { } wanted)
        {
            return null;
        }

        var name = ProgramTable.Name(program);
        var seeking = place with { Start = start };

        foreach (var each in reads)
        {
            DirectoryMoved sought;

            try
            {
                sought = seeking.Sought(moved, each);
            }
            catch (UntoldPathException ex)
            {
                return $"runs '{name}', which runs its command {wanted.Recursion.Said}, given '{wanted.Command}', and seeks it from '{each}', where its links lead {ex.Past}";
            }

            if (sought.Untold is { } untold)
            {
                return $"runs '{name}', which runs its command {untold}, so what its words name cannot be told before it runs"
                    + (remedied && wanted.Recursion.Ignoring is [var alone, ..] ? $" - give it {alone} to run it in its own project alone" : string.Empty);
            }

            if (sought.Workspace?.Found is { } workspace && Named(workspace, each, holds: true, homes) is { } why)
            {
                return $"runs '{name}' in each package of the workspace '{workspace}', which {why}";
            }
        }

        return null;
    }

    /// <summary>
    /// Why <paramref name="value"/> - a value of a program's word, at <paramref name="word"/>, naming a directory, read from
    /// each of <paramref name="from"/> - may not be read so, or null with the directories it names
    /// (<paramref name="found"/>): read as a workingDirectory is (<see cref="Unexpanded"/>, <see cref="Named"/>) from each,
    /// then where the system finds it, as a change of directory reads it (<see cref="Found"/>) - a value the system takes for
    /// no path at all (<see cref="NoPath"/>), which no directory is changed to, is why. The one judging of such a value, a
    /// move's and a home's alike (<see cref="Moved"/>), each wording its refusal.
    /// </summary>
    /// <param name="value">The value.</param>
    /// <param name="word">Its word's place among the command's words.</param>
    /// <param name="from">The directories it is read from.</param>
    /// <param name="homes">The homes its line gives.</param>
    /// <param name="directories">The directories each word is read from, told where this word is read.</param>
    /// <param name="found">The directories it names, where the system finds them; <paramref name="from"/> where it is refused.</param>
    private string? Judged(string value, int word, IReadOnlyList<string> from, LineHomes homes, WordDirectories directories, out IReadOnlyList<string> found)
    {
        found = from;
        directories.Value(word, from);

        foreach (var directory in from)
        {
            if ((Unexpanded(value) ?? Named(value, directory, holds: true, homes)) is { } why)
            {
                return why;
            }
        }

        try
        {
            found = [.. from.Select(directory => Found(value, directory)).Distinct(StringComparer.Ordinal)];
        }
        catch (Exception ex) when (NoPath(ex))
        {
            return "is no path";
        }

        return null;
    }

    /// <summary>
    /// The directories each word of a command is read from (<see cref="Code"/>): where it starts, and after a program its
    /// words move (<see cref="Moved"/>) the directory they move it to - where it starts too, where its row does not read
    /// which of its words are its own nor has it move itself there first - each word holding a value naming one read from the directories before it. Asked of
    /// the words in their order: linear in the words.
    /// </summary>
    /// <param name="start">The directories the command starts in.</param>
    private sealed class WordDirectories(IReadOnlyList<string> start)
    {
        private readonly List<(int From, IReadOnlyList<string> Directories)> _parts = [(0, start)];
        private readonly Dictionary<int, IReadOnlyList<string>> _values = [];
        private int _part;

        /// <summary>The directories the words after the last program read are read from.</summary>
        public IReadOnlyList<string> Last => _parts[^1].Directories;

        /// <summary>The words from <paramref name="at"/> on are read from <paramref name="directories"/>.</summary>
        public void From(int at, IReadOnlyList<string> directories) => _parts.Add((at, directories));

        /// <summary>The word at <paramref name="at"/> holds a value naming a directory, read from <paramref name="directories"/>.</summary>
        public void Value(int at, IReadOnlyList<string> directories) => _values.TryAdd(at, directories);

        /// <summary>The directories the word at <paramref name="at"/> is read from, asked in the words' order.</summary>
        public IReadOnlyList<string> Of(int at)
        {
            if (_values.TryGetValue(at, out var own))
            {
                return own;
            }

            while (_part + 1 < _parts.Count && _parts[_part + 1].From <= at)
            {
                _part++;
            }

            return _parts[_part].Directories;
        }
    }

    /// <summary>
    /// Why <paramref name="command"/> - a wrapper whose own words the table does not read, and its words - may run code its
    /// words hand a program, which it may run with any of them: a word that may give its command a variable that chooses
    /// what runs and hands code (<see cref="ProgramVariables.AssignedIn"/>); a word of it, or a piece of one a blank ends, naming a program
    /// the table holds as one that takes code (but a batch file); or handing code or a command to a program named before it
    /// that runs one by its options alone (<see cref="ProgramRole.OptionCode"/>, a wrapper's own besides) - one of its code
    /// options in any of its places (<see cref="ProgramTable.HandsAnywhere"/>), or, right after its name, a first word it
    /// reads as a cluster of them (<see cref="ProgramTable.Bundles"/>). And a piece naming a program whose row moves its
    /// command (<see cref="ProgramRow.Moves"/>: pnpm, run by pnpm's exec or by npx) is a command it may run, read by that
    /// row from there to the next piece naming a program of the same row - each such run read as the program reads its
    /// own words, the cautious side, for which of them starts one cannot be told - its move judged as one of the command's
    /// own is (<see cref="Moved"/>), from the directories the wrapper starts in, <paramref name="here"/>, and the install
    /// pnpm's check of the project's dependencies may run before its command read as the command's own is
    /// (<see cref="CheckInstall"/>): <c>pnpm exec pnpm -r test</c> runs its test in each workspace package, which cannot be
    /// told, and <c>npx pnpm test</c> may install first. And a word that may give its command a PATH of its own
    /// (<see cref="ProgramVariables.GivesPath"/>) - or, after a program that may look its command up on one its words name, or
    /// after the command's own name where it is one, such a word of that program's (<see cref="ProgramTable.SearchingAt"/>:
    /// the BSD env's <c>-P</c>), read to the next piece naming a program of the same row - on which what it runs by its name
    /// cannot be told; each other piece, given
    /// to <paramref name="reached"/>, may be a program it finds by that name on the PATH it is given itself,
    /// <paramref name="told"/>. A piece that names a program by a Windows short name is read as one it may run by that name,
    /// and refused where that program cannot be told (<see cref="Program"/>), as the line's own is - a commit named so
    /// (<c>HEAD~1</c>) among them, which nothing tells from one, so the refusal says what lifts it for a word that names no
    /// program too: another way to write it. Null where none does. Each piece read once
    /// against each such program named, which the table holds a fixed count of, and once by each moving row it may follow:
    /// linear in the words.
    /// </summary>
    private string? MayRun(
        IReadOnlyList<string> command,
        IReadOnlyList<string> here,
        LineHomes homes,
        CommandPlace? place,
        string? told,
        List<ReachedProgram> reached)
    {
        var start = here[^1];
        var pieces = new List<(string Piece, string Word)>();

        for (var at = 1; at < command.Count; at++)
        {
            // A word that may give its command a variable that chooses what runs and hands code (env's NAME=value,
            // --setenv=NAME=value, --setenv NAME value).
            if (ProgramVariables.AssignedIn(command[at], at + 1 < command.Count ? command[at + 1] : null) is ({ } variable, { } row))
            {
                return $"runs '{ProgramTable.Name(command[0])}', whose words the table of programs does not read, given '{command[at]}': it may give its "
                    + $"command {variable}, which {row.Said}, {CodeUntold}";
            }

            if (ProgramVariables.GivesPath(command[at], at + 1 < command.Count ? command[at + 1] : null, EnvironmentVariables.NamesOn(platform.Current)))
            {
                return GivesPath(command[at]);
            }

            foreach (var piece in command[at].Split([' ', '\t', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries))
            {
                Work.Step();
                pieces.Add((piece, command[at]));

                if (place is not null)
                {
                    reached.Add(new ReachedProgram(piece, ProgramTable.Name(command[0]), command[at], told, Searched: null, Unheard: null, here));
                }
            }
        }

        var named = new List<(ProgramRow Row, string Program)>();
        var programs = new string[pieces.Count];
        var untold = new string?[pieces.Count];
        var rows = new ProgramRow?[pieces.Count];
        var until = new int[pieces.Count];
        var after = new Dictionary<ProgramRow, int>(ReferenceEqualityComparer.Instance);

        // Each piece's program and row, and where the next piece naming a program of the same row stands: the end of the
        // words a run of it may read as its own.
        for (var at = pieces.Count - 1; at >= 0; at--)
        {
            Work.Step();

            untold[at] = Program(pieces[at].Piece, start, place, out programs[at]);
            rows[at] = ProgramTable.RowOf(programs[at]) is { } held && !ReferenceEquals(held, ProgramTable.BatchFile) ? held : null;
            until[at] = rows[at] is { } row && after.TryGetValue(row, out var next) ? next : pieces.Count;

            if (rows[at] is { } seen)
            {
                after[seen] = at;
            }
        }

        if (ProgramTable.RowOf(command[0]) is { } wrapper && Searched(wrapper, command[0], 0, after.GetValueOrDefault(wrapper, pieces.Count)) is { } own)
        {
            return own;
        }

        for (var at = 0; at < pieces.Count; at++)
        {
            Work.Step();

            var (piece, word) = pieces[at];
            var next = at + 1 < pieces.Count ? pieces[at + 1] : default;
            var program = programs[at];

            if (untold[at] is { } unnamed)
            {
                return $"runs '{ProgramTable.Name(command[0])}', whose words the table of programs does not read, given '{word}': it may run them as a "
                    + $"command that {unnamed}, or, where '{piece}' names no program, write it another way, as a commit by its hash, or HEAD~1 as HEAD^";
            }

            if (rows[at] is { } row)
            {
                if (row.Role == ProgramRole.InlineCode)
                {
                    return $"runs '{ProgramTable.Name(command[0])}', whose words the table of programs does not read, given '{word}': it may "
                        + $"run '{ProgramTable.Name(program)}', which {row.Said}, {CodeUntold}";
                }

                if (Searched(row, program, at + 1, until[at]) is { } searched)
                {
                    return searched;
                }

                // A program that moves its command, its words read by its row to the next naming one of its row: a run of it
                // the wrapper may start, judged as the command's own move is, from where the wrapper starts.
                if (row.Moves is not null)
                {
                    IReadOnlyList<string> run = [program, .. pieces.GetRange(at + 1, until[at] - at - 1).Select(each => each.Piece)];
                    var moved = CommandPlace.PlacedFrom(place, row, ProgramTable.DirectoryOf(row, run, out _), here);

                    // And the install pnpm's check of the project's dependencies may run before that run's command.
                    var reads = new WordDirectories(here);

                    if ((Moved(moved, program, 0, here, homes, place, reads)
                        ?? (place is null ? null : CheckInstall(run, row, moved.Alone, here, reads.Last, homes, place))) is { } runs)
                    {
                        return $"runs '{ProgramTable.Name(command[0])}', whose words the table of programs does not read, given '{word}': it may run "
                            + $"them as a command that {runs}";
                    }
                }

                if (row.Coded && !named.Exists(each => ReferenceEquals(each.Row, row)))
                {
                    named.Add((row, ProgramTable.Name(program)));
                }

                if (next.Piece is { } first && ProgramTable.Bundles(row, first))
                {
                    return MayHand(command, next.Word, ProgramTable.Name(program), row);
                }
            }

            foreach (var (coded, name) in named)
            {
                if (ProgramTable.HandsAnywhere(coded, piece, next.Piece))
                {
                    return MayHand(command, word, name, coded);
                }
            }
        }

        return null;

        // Why the program `row` holds, named `program` and given the pieces from `from` up to `end`, may run what it finds on a
        // PATH one of them names: none where no word of it may.
        string? Searched(ProgramRow row, string program, int from, int end)
            => row.HandsOn is { Searching.Count: > 0 } && ProgramTable.SearchingAt(row, [program, .. pieces.GetRange(from, end - from).Select(each => each.Piece)]) is { } found
                ? GivesPath(pieces[from + found - 1].Word)
                : null;

        string GivesPath(string word)
            => $"runs '{ProgramTable.Name(command[0])}', whose words the table of programs does not read, given '{word}': it may give its command a PATH of "
                + "its own, so what it finds by its name there, and runs, cannot be told before it runs - give the PATH by the command's own env, or run a "
                + "script of your own outside every tree that sets it";
    }

    /// <summary>Why a wrapper whose own words the table does not read, given <paramref name="word"/>, may hand the program named <paramref name="program"/>, which <paramref name="row"/> holds, code or a command.</summary>
    private static string MayHand(IReadOnlyList<string> command, string word, string program, ProgramRow row)
        => $"runs '{ProgramTable.Name(command[0])}', whose words the table of programs does not read, given '{word}': it may run '{program}', "
            + $"which {row.Said}, {CodeUntold}";

    /// <summary>
    /// What a command that runs code its words hand a program is refused for, after what runs it, and what puts it right: a
    /// shell's line given as the set-up's own commands - its moves as their workingDirectory, its variables as their env -
    /// or a script of the user's outside every tree, which runs as their program, as npm does.
    /// </summary>
    private const string CodeUntold = "so what that code reads cannot be told before it runs - give each command it runs as one of the set-up's own, "
        + "its cd as their workingDirectory and its variables as their env, or run a script of your own outside every tree in its place";

    /// <summary>
    /// Why the program <paramref name="word"/> names cannot be told before it runs, as a sentence's middle, after the
    /// command: one named by a Windows short name (<see cref="ProgramTable.ShortNamed"/>) whose long name is not found where
    /// it runs, on the PATH the wrappers before it hand it, or past one that hands it an environment no reading tells - by the
    /// one reading of it (<see cref="CommandPlace.LongName"/>), which the heavy reading asks too. The one rule of it, for the
    /// program of a line or of a wrapper the table reads (<see cref="Code"/>) and for one a wrapper whose words it does not
    /// read may run (<see cref="MayRun"/>). Null where it can.
    /// </summary>
    /// <param name="word">The word that names it.</param>
    /// <param name="start">The directory it is started in, which its path is read from.</param>
    /// <param name="place">The place its command starts in, past the wrappers before it; none where there is no tree.</param>
    /// <param name="program">The program: its long name where a short one names it, else the word itself.</param>
    private static string? Program(string word, string start, CommandPlace? place, out string program)
    {
        var name = place is null ? word : (place with { Start = start }).LongName(word);

        program = name ?? word;

        return name is not null ? null
            : $"names its program by a Windows short name, '{word}', whose long name is "
                + (place?.Unheard is { } unheard ? $"found on a PATH '{unheard}' may hand it in place of its own" : "not found where it runs")
                + ", so what it runs cannot be told before it runs - name that program by its long name";
    }

    /// <summary>
    /// Why <paramref name="word"/> names a place by what a program it is handed to may expand, which cannot be told before it
    /// runs - no shell stands between to expand it, and whether the program does is its own: a home, where the word or its
    /// value after its first <c>=</c> starts with <c>~</c>; a variable, where it holds a <c>$</c> or a <c>%NAME%</c>. Null
    /// where it names none.
    /// </summary>
    /// <param name="word">The word.</param>
    private static string? Unexpanded(string word)
    {
        var equals = word.IndexOf('=', StringComparison.Ordinal);

        if (word.StartsWith('~') || (equals >= 0 && word.AsSpan(equals + 1).StartsWith("~", StringComparison.Ordinal)))
        {
            return $"names a place by a home in '{word}', which a program may expand, so where it reads cannot be told before it runs";
        }

        return word.Contains('$', StringComparison.Ordinal) || HoldsPercentName(word)
            ? $"names a place by a variable in '{word}', which a program may expand, so where it reads cannot be told before it runs"
            : null;
    }

    /// <summary>
    /// Whether <paramref name="word"/> holds a <c>%NAME%</c> - a <c>%</c>, a letter or an <c>_</c>, any characters but
    /// <c>%</c>, a blank and a line's end, then a <c>%</c> - as cmd and a program that expands its own words name a variable.
    /// Each character looked at once.
    /// </summary>
    private static bool HoldsPercentName(string word)
    {
        var open = -1;

        for (var at = 0; at < word.Length; at++)
        {
            var character = word[at];

            if (character == '%')
            {
                if (open >= 0 && at > open + 1)
                {
                    return true;
                }

                open = at + 1 < word.Length && (char.IsAsciiLetter(word[at + 1]) || word[at + 1] == '_') ? at : -1;
            }
            else if (char.IsWhiteSpace(character))
            {
                open = -1;
            }
        }

        return false;
    }

    /// <summary>
    /// Why <paramref name="value"/>, a variable's value the command is given, may not be read outside the isolation, read as
    /// the program that reads it reads it (<see cref="ProgramVariables"/>, <paramref name="row"/>): one naming files or
    /// directories a program loads code from - a search path among them - as a word of the command is read, a directory that
    /// holds a tree read too, for what that program loads may lie anywhere below it; one of a program's options word by word,
    /// each as a word of the command; any other as a value that names a place, which no program walks (<see cref="Named"/>).
    /// </summary>
    private string? Placed(string value, VariableRow? row, string start, LineHomes homes)
    {
        if (row?.Role == VariableRole.Options)
        {
            foreach (var word in value.Split([' ', '\t', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries))
            {
                if (Named(word, start, holds: true, homes) is { } why)
                {
                    return why;
                }
            }

            return null;
        }

        return Named(value, start, holds: row?.Role == VariableRole.Files, homes);
    }

    /// <summary>
    /// Why <paramref name="word"/> may not be read outside the isolation: a path it names (<see cref="WordPaths.Of"/>), read
    /// at <paramref name="place"/>, lies in a tree or - where <paramref name="holds"/> and the word gives it whole - holds
    /// one; or where the links along it lead cannot be told past a place the walk of them cannot see past
    /// (<see cref="UntoldPathException"/>), naming that place, as a name past it may be a link into a tree. Null where it
    /// names neither. A home at its start is read both as the one its environment gives (<see cref="Homed"/>), for its
    /// program may expand it, and as spelt, for it may not; one that cannot be told is why.
    /// </summary>
    private string? Named(string word, string place, bool holds, LineHomes homes)
    {
        foreach (var named in WordPaths.Of(word))
        {
            var (expanded, untold) = Homed(named.Path, homes);

            if (untold is not null)
            {
                return $"names a place by a home in '{word}', and {untold}";
            }

            if ((Read(expanded, named.Whole) ?? (string.Equals(expanded, named.Path, StringComparison.Ordinal) ? null : Read(named.Path, named.Whole))) is { } why)
            {
                return why;
            }
        }

        return null;

        string? Read(string path, bool whole)
        {
            IReadOnlyList<string> places;

            try
            {
                places = Places(path, place);
            }
            catch (UntoldPathException ex)
            {
                return $"names '{path}', where its links lead {ex.Past}";
            }
            catch (Exception ex) when (NoPath(ex))
            {
                // A word that is no path at all ('--detach') names no place.
                return null;
            }

            foreach (var full in places)
            {
                try
                {
                    if (TreeHolding(full) is { } tree)
                    {
                        return $"names '{full}', a place in '{tree}', which the agents wrote";
                    }

                    if (holds && whole && TreeHeldBy(full) is { } held)
                    {
                        return $"names '{full}', which holds '{held}', which the agents wrote - a program handed it may walk it";
                    }
                }
                catch (UntoldPathException ex)
                {
                    return $"names '{full}', where its links lead {ex.Past}";
                }
            }

            return null;
        }
    }

    /// <summary>
    /// The homes a value the command is given may name (<see cref="Homes"/>): the value the command's environment - the leg's,
    /// its own env over it - gives for each variable a home is read from (<see cref="HomeVariables"/>), which
    /// gives it, and which of them a word of the command gives a value of its own.
    /// </summary>
    /// <param name="Values">Each home variable's value the environment gives, by its name; null where it gives none.</param>
    /// <param name="Given">The home variables a word of the command gives a value of its own.</param>
    /// <param name="By">What gives each home variable its value, by its name, as a refusal names it (<see cref="Giver"/>).</param>
    private sealed record LineHomes(IReadOnlyDictionary<string, string?> Values, IReadOnlySet<string> Given, IReadOnlyDictionary<string, string> By);

    /// <summary>
    /// What gives the variable <paramref name="name"/> to <paramref name="line"/>, as a refusal names it: its own env, which
    /// stands over the leg's environment, where it names the variable in any case, as a configuration's environment names
    /// one (<see cref="EnvironmentVariables"/>), or else the leg's environment.
    /// </summary>
    private static string Giver(SetUpCommandLine line, string name) => line.Env.ContainsKey(name) ? "its own env" : "the leg's environment";

    /// <summary>
    /// The homes the command's values may name: the value <paramref name="environment"/> - the leg's, the own env of
    /// <paramref name="line"/> over it - gives for each variable a home is read from (<see cref="HomeVariables"/>),
    /// which of the two gives it (<see cref="Giver"/>), and which of them a word of <paramref name="words"/> gives a value of
    /// its own - one naming it whole (<c>-u HOME</c>), or by a value after its name and an <c>=</c>, itself or after an
    /// option's <c>=</c> (<c>HOME=/x</c>, <c>--setenv=HOME=/x</c>) - as a wrapper hands its command, whose program reads
    /// the values it is given with it: so a home of a variable the command gives is read nowhere (<see cref="Homed"/>).
    /// A word names a variable as this machine does, whose system starts the program with what the word gives
    /// (<see cref="EnvironmentVariables.NamesOn"/>); the environment names one in any case, as a configuration's
    /// environment does on every system (<see cref="EnvironmentVariables"/>). Each word looked at once for each variable.
    /// </summary>
    private LineHomes Homes(EnvironmentVariables environment, SetUpCommandLine line, IReadOnlyList<string> words)
    {
        var variables = HomeVariables;
        var given = new HashSet<string>(StringComparer.Ordinal);
        var names = EnvironmentVariables.NamesOn(platform.Current);

        bool Gives(string word, string variable)
            => word.Equals(variable, names) || (word.Length > variable.Length && word.StartsWith(variable, names) && word[variable.Length] == '=');

        foreach (var word in words)
        {
            Work.Step();

            var equals = word.IndexOf('=', StringComparison.Ordinal);

            foreach (var variable in variables)
            {
                if (Gives(word, variable) || (equals >= 0 && Gives(word[(equals + 1)..], variable)))
                {
                    given.Add(variable);
                }
            }
        }

        return new LineHomes(
            variables.ToDictionary(variable => variable, variable => environment.GetValueOrDefault(variable), StringComparer.Ordinal),
            given,
            variables.ToDictionary(variable => variable, variable => Giver(line, variable), StringComparer.Ordinal));
    }

    /// <summary>
    /// <paramref name="path"/> with the home it names at its start - as this machine's programs name one, a tilde or a home's
    /// variable (<see cref="HomeNamed"/>) - read as that home, and why it cannot be told where it cannot; the
    /// path as spelt where it names none, a shell's other tildes among them, for no shell stands between. A tilde is HOME's;
    /// each home variable is what the command's environment gives it - the leg's, its own env over it - or else the
    /// platform's home. One a word of the command gives a value of its own (<see cref="Homes"/>), and one that is no whole
    /// path, cannot be told, naming what gave it (<see cref="LineHomes.By"/>).
    /// </summary>
    private (string Path, string? Untold) Homed(string path, LineHomes homes)
    {
        if (HomeNamed(path, platform.Current) is not { } named)
        {
            return (path, null);
        }

        var variable = named.Variable == "~" ? "HOME" : named.Variable;

        if (homes.Given.Contains(variable))
        {
            return (path, $"the command gives {variable} a value of its own, which this does not follow");
        }

        var value = homes.Values[variable] ?? platform.HomeDirectory;

        return Path.IsPathFullyQualified(value)
            ? (value + path[named.Length..], null)
            : (path, $"{homes.By[variable]} gives {variable} '{value}', which is no whole path");
    }

    /// <summary>
    /// The user's home <paramref name="path"/> names at its start, as this machine's programs name one - <c>~</c> for a
    /// tilde's, or the variable a spelling of the table names (<see cref="HomeSpellings"/>), named as
    /// <paramref name="platform"/> names a variable (<see cref="EnvironmentVariables.NamesOn"/>) - and how long its spelling
    /// is: the one table of them, read where a program a set-up starts expands a home (<see cref="Homed"/>, for a path a word
    /// of its command or a value its environment gives), its one reader. A path an agent's policy decides names none: no
    /// shell stands between an agent's file tool and the system (<see cref="AgentPolicy"/> reads it as spelt). Null where it
    /// names none - another user's home (<c>~name</c>) and the shell's other tildes among them, and another variable.
    /// </summary>
    /// <param name="path">The path, as a word or a value spells it.</param>
    /// <param name="platform">The platform the path is read on.</param>
    internal static (string Variable, int Length)? HomeNamed(string path, PlatformId platform)
    {
        ArgumentNullException.ThrowIfNull(path);

        if (path == "~" || path.StartsWith("~/", StringComparison.Ordinal) || path.StartsWith(@"~\", StringComparison.Ordinal))
        {
            return ("~", 1);
        }

        var names = EnvironmentVariables.NamesOn(platform);

        foreach (var (opens, variable, closes) in HomeSpellings)
        {
            var length = opens.Length + variable.Length + closes.Length;

            if (path.AsSpan().StartsWith(opens, names)
                && path.AsSpan(opens.Length).StartsWith(variable, names)
                && path.AsSpan(opens.Length + variable.Length).StartsWith(closes, StringComparison.Ordinal)
                && (path.Length == length || path[length] is '/' or '\\'))
            {
                return (variable, length);
            }
        }

        return null;
    }

    /// <summary>Each spelling of a home's variable at a path's start a program may expand: what stands before its name, its name, and what stands after it.</summary>
    private static readonly (string Opens, string Variable, string Closes)[] HomeSpellings =
    [
        ("${", "HOME", "}"),
        ("$", "HOME", string.Empty),
        ("$env:", "HOME", string.Empty),
        ("${", "USERPROFILE", "}"),
        ("$", "USERPROFILE", string.Empty),
        ("$env:", "USERPROFILE", string.Empty),
        ("%", "USERPROFILE", "%"),
    ];

    /// <summary>
    /// The variables a home is read from (<see cref="HomeSpellings"/>), each once: what this confinement reads the leg's
    /// environment and the command for (<see cref="Homes"/>).
    /// </summary>
    internal static IReadOnlyList<string> HomeVariables { get; } = [.. HomeSpellings.Select(spelling => spelling.Variable).Distinct(StringComparer.Ordinal)];

    /// <summary>
    /// A program a wrapper of the line runs, or may, named as its words name it: what the name leads to is read once the rest
    /// of the line is (<see cref="Reached"/>).
    /// </summary>
    /// <param name="Name">The word, or the piece of one, that names it.</param>
    /// <param name="Wrapper">The wrapper, by its name.</param>
    /// <param name="Word">The word that may name it, where the table does not read the wrapper's words; none where it names the program the wrapper runs.</param>
    /// <param name="Path">The PATH the wrapper hands it, or, where its words are unread, the last told before it: the one it is looked up on, and what it starts by a name; none where none is set, or none is told.</param>
    /// <param name="Searched">The PATH it is looked up on by its name in the place of that one, where a word of the wrapper's names one (<see cref="CommandPlace.Searched"/>: env's <c>-P</c>); none where none does.</param>
    /// <param name="Unheard">The wrapper that hands it an environment no reading tells (<see cref="CommandPlace.Unheard"/>); none where its PATH is told.</param>
    /// <param name="From">The directories it starts in, which its path is read from.</param>
    private sealed record ReachedProgram(string Name, string Wrapper, string? Word, string? Path, string? Searched, string? Unheard, IReadOnlyList<string> From);

    /// <summary>A directory a PATH lists, as a program is taken from it.</summary>
    /// <param name="Whole">The directory, whole.</param>
    /// <param name="Named">As a reason names its entry (<see cref="ProcessRunner.EntrySaid"/>).</param>
    /// <param name="Passed">The place its links lead past, where it is passed over but for a program taken from it (<see cref="PassedOver"/>); none where it is read.</param>
    private sealed record PathDirectory(string Whole, string Named, UntoldPathException? Passed);

    /// <summary>
    /// A PATH walked once (<see cref="OnPath"/>), for every program asked of it: why no program may be found by its name on it,
    /// or the directories it lists, in turn, and why each name asked of it already may not be run.
    /// </summary>
    private sealed record PathRead(string? Why, IReadOnlyList<PathDirectory> Directories)
    {
        /// <summary>Why each program asked of it, by its name, may not be run; null where it may.</summary>
        public Dictionary<string, string?> Asked { get; } = new(StringComparer.Ordinal);
    }

    /// <summary>
    /// Why the programs a line finds by their names on <paramref name="path"/>, the PATH it starts with, may be what the agents
    /// wrote (<see cref="OnPath"/>), or its own program, <paramref name="program"/>, the file its start takes: by its name the
    /// first of that PATH this tool's start would run (<see cref="Taken"/>), by its path the file that path names with the
    /// <c>.exe</c> the start adds it on Windows (<see cref="ProcessRunner.WithWindowsExtension"/>), read where it leads
    /// (<see cref="Leads"/>). This tool starts a set-up's command itself, finding its program by its own walk of the PATH it is
    /// given, and hands the system its whole path, never a name the system's own search would find: so the file read is the one
    /// that walk takes. Null where none may.
    /// </summary>
    private string? Own(string program, string start, string? path, Dictionary<string, PathRead> paths)
    {
        IReadOnlyList<string> started = [platform.Current == PlatformId.Windows ? ProcessRunner.WithWindowsExtension(program) : program];

        return (path is null ? null : Walked(path, paths)) switch
        {
            { Why: { } why } => why,
            _ when ProcessRunner.IsPath(program) => AtPath(program, started, [start]),
            { } walked => Taken(program, started, walked),
            _ => null,
        };
    }

    /// <summary>
    /// Why <paramref name="program"/>, which a wrapper runs or may run, may be what the agents wrote - as a sentence's middle,
    /// after the command - read as the line's own program is (<see cref="Own"/>), on the PATH the wrapper hands it
    /// (<see cref="CommandPlace.Past"/>): the directories of that PATH, which serve what it starts by a name
    /// (<see cref="OnPath"/>), then the file its name finds there (<see cref="Taken"/>), or its path names
    /// (<see cref="AtPath"/>), under each name a start of it may ask for (<see cref="ProgramFiles.StartedAs"/>), for which
    /// way the wrapper starts one is its own. Where a word of the wrapper's names the PATH it looks it up on by its name
    /// (<see cref="CommandPlace.Searched"/>: env's <c>-P</c>), the directories of that one are read too, and the file found
    /// there; and on Windows, whose own start of a name looks in the directory the wrapper starts in before its PATH, as cmd
    /// does, the file of that name there before either (<see cref="Looked"/>). Named by its name where the PATH it is looked up on cannot be told - past a wrapper that hands an environment no reading tells, or one that hands it none, where the
    /// system looks in directories of its own - which file runs cannot be told, so it is refused, saying to name it by its
    /// whole path; but a word a wrapper whose words the table does not read may run is refused only where it names such a file:
    /// most of them name no program. Null where it may not.
    /// </summary>
    private string? Reached(ReachedProgram program, Dictionary<string, PathRead> paths)
    {
        // A program named by its path is looked up on none.
        var searched = ProcessRunner.IsPath(program.Name) ? null : program.Searched;
        var handed = program.Path is { } path ? Walked(path, paths) : null;
        var walked = searched is null ? handed : Walked(searched, paths);
        var why = walked?.Why ?? handed?.Why ?? Looked(program, walked);

        return why is null ? null
            : program.Word is { } word ? $"runs '{program.Wrapper}', whose words the table of programs does not read, given '{word}': it may run them as a command that {why}"
            : $"runs '{program.Wrapper}', whose command {why}";
    }

    /// <summary>
    /// Why the file <paramref name="program"/> names may be what the agents wrote: by its path, the file that names
    /// (<see cref="AtPath"/>); by its name, the one found on <paramref name="walked"/>, the PATH it is looked up on, whose
    /// directories serve none of theirs - none where it cannot be told (<see cref="Reached"/>) - and on Windows one of that
    /// name in the directory the wrapper starts in, read as well, for how a wrapper starts a name is its own: by
    /// CreateProcess or cmd, which look there first, or by a walk of the PATH alone, as this tool starts a line's own
    /// program (<see cref="Own"/>), which never looks there.
    /// </summary>
    private string? Looked(ReachedProgram program, PathRead? walked)
    {
        var windows = platform.Current == PlatformId.Windows;
        var path = ProcessRunner.IsPath(program.Name);
        var names = ProgramFiles.StartedAs(program.Name, windows);

        if ((path || windows) && AtPath(program.Name, names, program.From) is { } beside)
        {
            return beside;
        }

        if (path)
        {
            return null;
        }

        if (walked is null)
        {
            return program.Word is not null ? null
                : $"finds its program '{program.Name}' {(program.Unheard is { } unheard ? $"on a PATH '{unheard}' may hand it in place of its own" : "with no PATH, in directories its system chooses")}, "
                    + "so what it runs cannot be told before it runs - name that program by its whole path";
        }

        // What a PATH holds of a name is the same wherever it starts: each name asked of one once for the line.
        if (!walked.Asked.TryGetValue(program.Name, out var why))
        {
            walked.Asked[program.Name] = why = Taken(program.Name, names, walked);
        }

        return why;
    }

    /// <summary><paramref name="path"/>, a PATH, walked (<see cref="OnPath"/>), once for a line whatever the count of its programs.</summary>
    private PathRead Walked(string path, Dictionary<string, PathRead> paths)
    {
        if (!paths.TryGetValue(path, out var walked))
        {
            var directories = new List<PathDirectory>();

            walked = paths[path] = new PathRead(OnPath(path, directories), directories);
        }

        return walked;
    }

    /// <summary>
    /// Why the programs found by their names on <paramref name="path"/>, a PATH, may be what the agents wrote, or null where
    /// none may, <paramref name="directories"/> given each directory it lists, in turn. Read entry by entry as
    /// the walk of a PATH reads where each leads (<see cref="ProcessRunner.WholeDirectories"/>), each named as the PATH
    /// holds it (<see cref="ProcessRunner.EntrySaid"/>). An entry that is no whole path is read where the command
    /// starts - as this tool finds its program (<see cref="ProcessRunner.ProgramsOnPath"/>) - and by each program it
    /// starts where that one stands, so where it leads cannot be told: the walk, told no such place, passes it by. One
    /// in a tree - spelt in one, asked of every tree before any is walked (<see cref="TreeHolding"/>), or leading into
    /// one - serves what the agents wrote to the command and to every program it starts by its name, whenever they
    /// write it. Where the links of a directory lead cannot be told past a
    /// place (<see cref="UntoldPathException"/>), it is refused naming that place, never read as spelt - but a directory
    /// the system's own search for a program passes over (<see cref="PassedOver"/>) is refused only where a program is taken
    /// from it (<see cref="Taken"/>); and on Windows, which passes a folder this process may not open on the
    /// way to a place it may, a directory past one is read where the system
    /// opens it (<see cref="Bypassed"/>), one it is itself denied passed over (<see cref="OpenedDirectory"/>). A step for each
    /// directory.
    /// </summary>
    private string? OnPath(string path, List<PathDirectory> directories)
    {
        foreach (var entry in ProcessRunner.WholeDirectories(path, startsIn: null))
        {
            Work.Step();

            var named = ProcessRunner.EntrySaid(entry.Entry);

            if (entry.PassedBy)
            {
                return $"finds programs by their names on a PATH that names {named}, which is no whole path - read where the command "
                    + "starts and by each program it starts where that one stands, so where it leads cannot be told before it runs";
            }

            // An entry that is no path at all holds nothing.
            if (entry.Whole is not { } directory)
            {
                continue;
            }

            UntoldPathException? passed = null;

            try
            {
                if (TreeHolding(directory) is { } tree)
                {
                    return $"finds programs by their names on a PATH that names {named}, a place in '{tree}', which the agents wrote";
                }
            }
            catch (UntoldPathException ex)
            {
                if (PassedOver(ex, directory))
                {
                    passed = ex;
                }
                else if (!Bypassed(ex, directory) || OpenedDirectory(directory, named) is not { } read)
                {
                    return DirectoryUntold(named, ex);
                }
                else if (read.Why is not null)
                {
                    return read.Why;
                }
            }

            directories.Add(new PathDirectory(directory, named, passed));
        }

        return null;
    }

    /// <summary>Why a directory of a PATH, <paramref name="named"/> as its entry is, whose links lead past the place <paramref name="untold"/> names, serves programs that cannot be told.</summary>
    private static string DirectoryUntold(string named, UntoldPathException untold)
        => $"finds programs by their names on a PATH that names {named}, where its links lead {untold.Past}";

    /// <summary>
    /// Why <paramref name="program"/>, named by its name, found on <paramref name="path"/> as a file of one of
    /// <paramref name="names"/>, may be what the agents wrote, or null where none is found or it may not: for each of those
    /// names the first file of it, in the directories in turn, a start would run - never one it passes over
    /// (<see cref="ProcessRunner.ProgramInDirectory"/>, <see cref="IFilePermissions.IsExecutable"/>: on Windows a file that is
    /// there, on Linux and macOS one with an execute bit) - read where it leads, through the links that lead there
    /// (<see cref="Leads"/>); one found in a directory the walk could not see into, which the system passes over but where it
    /// finds nothing (<see cref="PassedOver"/>), for that directory's place. A step for each directory asked for each name.
    /// </summary>
    private string? Taken(string program, IReadOnlyList<string> names, PathRead path)
    {
        foreach (var name in names)
        {
            // A word of blanks alone names no program.
            if (string.IsNullOrWhiteSpace(name))
            {
                continue;
            }

            foreach (var directory in path.Directories)
            {
                Work.Step();

                if (ProcessRunner.ProgramInDirectory(name, directory.Whole, windows: false, permissions.IsExecutable) is not { } file)
                {
                    continue;
                }

                if ((directory.Passed is { } passed ? DirectoryUntold(directory.Named, passed) : Leads(program, file)) is { } why)
                {
                    return why;
                }

                break;
            }
        }

        return null;
    }

    /// <summary>
    /// Why <paramref name="program"/>, named by its path, or by a name looked for where it starts (<see cref="Looked"/>), may be
    /// what the agents wrote where a start of it on Windows runs another file than the one its word names - the word with the
    /// end the start adds it, one of <paramref name="names"/> - read from each of <paramref name="from"/> where it leads
    /// (<see cref="Leads"/>); null where it may not. The file its word names itself is read as every word is
    /// (<see cref="Named"/>).
    /// </summary>
    private string? AtPath(string program, IReadOnlyList<string> names, IReadOnlyList<string> from)
    {
        foreach (var name in names.Where(name => !string.Equals(name, program, StringComparison.Ordinal)))
        {
            foreach (var directory in from)
            {
                Work.Step();

                string file;

                try
                {
                    file = Path.GetFullPath(name, directory);
                }
                catch (Exception ex) when (NoPath(ex))
                {
                    continue;
                }

                if (Leads(program, file) is { } why)
                {
                    return why;
                }
            }
        }

        return null;
    }

    /// <summary>
    /// Why <paramref name="file"/>, which a start takes for <paramref name="program"/>, is what the agents wrote, or may be:
    /// where its links lead into a tree, or cannot be told past a place (<see cref="UntoldPathException"/>), naming it - read
    /// where the system opens it where it passes that place (<see cref="Bypassed"/>). Null where it is not.
    /// </summary>
    private string? Leads(string program, string file)
    {
        try
        {
            return TreeHolding(file) is { } holding
                ? $"finds its program '{program}' as '{file}', which leads into '{holding}', which the agents wrote"
                : null;
        }
        catch (UntoldPathException ex)
        {
            return Bypassed(ex, file) && OpenedProgram(program, file) is { } read
                ? read.Why
                : $"finds its program '{program}' as '{file}', where its links lead {ex.Past}";
        }
    }

    /// <summary>
    /// Whether <paramref name="place"/> - a directory of a command's PATH, or its program found there - whose walk of links
    /// could not see past a place (<paramref name="untold"/>), is read where the system opens it instead
    /// (<see cref="IFileSystem.OpensAt"/>): on Windows, where the system denied this process a folder on the place's own way
    /// (<see cref="UntoldPathException.Denied"/>), a folder it may not open, which the system passes on the way to a place it
    /// may - Bypass traverse checking, which every account holds by default - so a program may still be started from past
    /// it, the one a start takes there (<see cref="Taken"/>). Not on Linux and macOS, whose own search passes such a
    /// directory over (<see cref="PassedOver"/>); nor past a place the walk could not see past for another reason, where
    /// the system may still pass; nor where the place was met on a tree's way, not its own.
    /// </summary>
    private bool Bypassed(UntoldPathException untold, string place)
        => platform.Current == PlatformId.Windows
            && untold.Denied
            && string.Equals(untold.Path, place, StringComparison.Ordinal);

    /// <summary>
    /// What a directory of a command's PATH, named <paramref name="named"/>, whose walk of links could not see past a folder
    /// the system passes (<see cref="Bypassed"/>), serves the command, read where the system opens it
    /// (<see cref="IFileSystem.OpensAt"/>): why, where it opens into a tree, whatever the agents put there serving the command
    /// and every program it starts by its name; nothing where it opens anywhere else, where nothing is there to open, or where
    /// the system denies this process the directory itself (<see cref="DirectoryOpensAt"/>). In each of those a program a start
    /// takes there is read by its own path, which the start hands the system, past the folder as the system passes it
    /// (<see cref="Taken"/>, <see cref="Leads"/>) - so one the system denies this process is refused there
    /// (<see cref="OpenedProgram"/>). Null where what the system says of it, or of a tree, cannot be read otherwise
    /// (<see cref="KnownCauses.FileFailure"/>): the walk's place refuses it then, never read as nothing there.
    /// </summary>
    private Opened? OpenedDirectory(string directory, string named)
    {
        try
        {
            return new Opened(
                DirectoryOpensAt(directory) is { } at && OpenedTree(at) is { } tree
                    ? $"finds programs by their names on a PATH that names {named}, which opens in '{tree}', which the agents wrote"
                    : null);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return null;
        }
    }

    /// <summary>
    /// Where the system opens <paramref name="directory"/>, a directory of a command's PATH past a folder the system passes
    /// (<see cref="IFileSystem.OpensAt"/>); null where nothing is there to open, and where the system denies this process the
    /// directory itself, as another account's folder on a machine's PATH, passed over as Linux and macOS pass one over
    /// (<see cref="PassedOver"/>). Such a denial hides no tree: a place is opened by where it leads, past every folder and link
    /// on its way, and each tree is this user's own, which it opens. Any other failure to open it is raised, for where it
    /// opens cannot be told; nor is a denial of a tree one of the directory's: that one is raised too
    /// (<see cref="OpenedTree"/>).
    /// </summary>
    /// <exception cref="IOException">It is there and could not be opened, or the system would not name it.</exception>
    private string? DirectoryOpensAt(string directory)
    {
        try
        {
            return fileSystem.OpensAt(directory);
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// <paramref name="file"/>, which a start takes for <paramref name="program"/>, whose
    /// walk of links could not see past a folder the system passes (<see cref="Bypassed"/>), read where the system opens it
    /// by its own path (<see cref="IFileSystem.OpensAt"/>): why, where it opens into a tree; nothing where it opens anywhere
    /// else, or where nothing is there to open, which the system starts nothing from. Null where what the system says of it
    /// cannot be read (<see cref="KnownCauses.FileFailure"/>) - one this process may not open among them, which the system may
    /// start all the same: the walk's place refuses it then.
    /// </summary>
    private Opened? OpenedProgram(string program, string file)
    {
        try
        {
            return new Opened(
                fileSystem.OpensAt(file) is { } at && OpenedTree(at) is { } tree
                    ? $"finds its program '{program}' as '{file}', which opens in '{tree}', which the agents wrote"
                    : null);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return null;
        }
    }

    /// <summary>
    /// The tree <paramref name="opened"/> - a place as the system names what it opened (<see cref="IFileSystem.OpensAt"/>) -
    /// lies in, each tree read the same way, as spelt too; null where none. Ignoring letter case, as every refusal of this
    /// confinement's does. The place as spelt was asked of every tree before any walk (<see cref="FirstTree"/>), so only
    /// where it opens is read here.
    /// </summary>
    /// <exception cref="IOException">What the system says of a tree could not be read.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not open a tree.</exception>
    private string? OpenedTree(string opened)
        => Trees.FirstOrDefault(tree => PathContainment.IsInsideOrSame(tree, opened, StringComparison.OrdinalIgnoreCase)
            || (fileSystem.OpensAt(tree) is { } at && PathContainment.IsInsideOrSame(at, opened, StringComparison.OrdinalIgnoreCase)));

    /// <summary>
    /// What a place read where the system opens it (<see cref="OpenedDirectory"/>, <see cref="OpenedProgram"/>) says: why
    /// the command may not run outside the isolation, as a sentence's middle; none where it serves nothing of a tree's.
    /// </summary>
    private sealed record Opened(string? Why);

    /// <summary>
    /// Whether <paramref name="directory"/>, a directory of a command's PATH the walk of whose links could not see past a
    /// place (<paramref name="untold"/>), is one the system's own search for a program passes over, as no program the
    /// command starts by its name can be started from it: on Linux and macOS, where the system denied this process a name
    /// on the directory's own way (<see cref="UntoldPathException.Denied"/>) - a directory it may not search - as it
    /// denies a program of the command's, which runs as this process does, every file past it: exec answers EACCES
    /// ("Search permission is denied for a directory listed in the new process image file's path prefix", POSIX's exec),
    /// and the search goes on to the next directory (glibc's <c>__execvpe_common</c> takes its EACCES as its ENOENT and
    /// ENOTDIR; macOS's <c>execvPe</c> asks the candidate's stat, which fails there, and goes on) - but where a start takes
    /// a program there, named by its name, it is refused for that place (<see cref="Taken"/>): a program is read by its path, never
    /// by a listing, as the start and the system read one, so a directory this process may search and not list is walked
    /// through and never passed over. Never on Windows, where the system passes a folder this process may not open on the
    /// way to a file it may (Bypass traverse checking, which every account holds by default), so a program may still
    /// start from past it: there the directory and its program are read where the system opens them (<see cref="Bypassed"/>),
    /// and a directory this process is itself denied is passed over by that reading (<see cref="OpenedDirectory"/>);
    /// nor past a place the walk could not see past for another reason, where the system may still pass; nor where the
    /// place was met on a tree's way, not the directory's.
    /// </summary>
    private bool PassedOver(UntoldPathException untold, string directory)
        => platform.Current != PlatformId.Windows
            && untold.Denied
            && string.Equals(untold.Path, directory, StringComparison.Ordinal);

    /// <summary>
    /// Every place <paramref name="path"/>, read from <paramref name="place"/>, may lead a program to, each once: its text
    /// made whole - from the place as spelt, and for a relative path from where the place leads too - as a program that
    /// cleans its path before the system sees it reads a <c>..</c> (Go's <c>filepath.Clean</c>, docker compose's
    /// <c>-f</c> among them, .NET's <c>Path.GetFullPath</c>, Node's <c>path.resolve</c>, PowerShell's provider paths), and
    /// where the system itself finds it (<see cref="Found"/>). The readings differ only off Windows, where a link stands
    /// before a <c>..</c>: one path read in each way, each checked, so a place either way leads into is read
    /// (<see cref="Named"/>, for the command's workingDirectory, each value its environment gives and each of its
    /// words). On Windows, and for a path holding no <c>..</c>, its text made whole, whose links are followed where it is
    /// asked about (<see cref="TreeHolding"/>).
    /// </summary>
    /// <exception cref="UntoldPathException">The walk of a reading's links met a place it could not see past.</exception>
    private IReadOnlyList<string> Places(string path, string place)
    {
        var text = Path.GetFullPath(path, place);

        if (platform.Current == PlatformId.Windows || !HasAbove(path))
        {
            return [text];
        }

        var places = new List<string>(3) { text };

        void Add(string reading)
        {
            if (!places.Contains(reading, StringComparer.Ordinal))
            {
                places.Add(reading);
            }
        }

        if (!Path.IsPathFullyQualified(path))
        {
            Add(Path.GetFullPath(path, Followed(Path.GetFullPath(place))));
        }

        Add(Found(path, place));

        return places;
    }

    /// <summary>
    /// Where <paramref name="path"/>, read from <paramref name="place"/>, leads as the system finds it. Windows makes a path
    /// whole by its text before anything is asked - a <c>..</c> takes the name before it off, a relative path is read from
    /// the place as spelt - so there it is its text made whole. Linux and macOS read a relative path from where the
    /// directory the command starts in - <paramref name="place"/>: its workingDirectory, or else the directory it runs
    /// from - leads, its links followed, not from that directory's name as spelt, and take each <c>..</c> from where the
    /// names before it lead, through every link among them (path_resolution(7)): a path holding a <c>..</c> is walked once
    /// by the file system, a name at a time from the root or from where the place leads, each asked of the directory the
    /// names before it reached (<see cref="IFileSystem.Opened"/>) - never the names before each <c>..</c> asked again, so
    /// its work grows as its names do however deep its <c>..</c> climb. One holding no <c>..</c> is its text made whole,
    /// whose links are followed where it is asked about (<see cref="TreeHolding"/>); so is one that leads nowhere
    /// (<see cref="KnownCauses.LeadsNowhere"/>), which the system cannot open either.
    /// </summary>
    /// <exception cref="UntoldPathException">The walk met a place it could not see past, which the command is refused for.</exception>
    private string Found(string path, string place)
    {
        if (platform.Current == PlatformId.Windows || !HasAbove(path))
        {
            return Path.GetFullPath(path, place);
        }

        try
        {
            return fileSystem.Opened(path, place).Path;
        }
        catch (IOException ex) when (KnownCauses.LeadsNowhere(ex))
        {
            return Path.GetFullPath(path, place);
        }
    }

    /// <summary>
    /// Whether <paramref name="ex"/>, raised as a path is made whole, says the text is no path the system takes at all - a
    /// NUL in it, a form or a length it refuses: the one reading of it, for a word that names no place as for a value a
    /// program would change its directory to, which no directory is.
    /// </summary>
    private static bool NoPath(Exception ex) => ex is ArgumentException or NotSupportedException or PathTooLongException;

    /// <summary>Whether <paramref name="path"/> holds a <c>..</c> among its names.</summary>
    private static bool HasAbove(string path)
    {
        foreach (var range in path.AsSpan().Split('/'))
        {
            if (path.AsSpan()[range] is "..")
            {
                return true;
            }
        }

        return false;
    }

    /// <summary><paramref name="place"/> as its links lead, or as spelt where they lead nowhere (<see cref="KnownCauses.LeadsNowhere"/>).</summary>
    /// <exception cref="UntoldPathException">The walk met a place it could not see past, which the command is refused for.</exception>
    private string Followed(string place)
    {
        try
        {
            return fileSystem.ResolveLinks(place);
        }
        catch (IOException ex) when (KnownCauses.LeadsNowhere(ex))
        {
            return place;
        }
    }

    /// <summary>The tree <paramref name="place"/> lies in, as spelt or as its links lead; null where none (<see cref="FirstTree"/>).</summary>
    /// <exception cref="UntoldPathException">Where its links lead, or a tree's, cannot be told, and it lies in none as spelt.</exception>
    private string? TreeHolding(string place) => FirstTree(place, held: false);

    /// <summary>
    /// The tree <paramref name="place"/> holds - one that is it or lies beneath it - as spelt or as their links lead; null
    /// where none (<see cref="FirstTree"/>).
    /// </summary>
    /// <exception cref="UntoldPathException">Where its links lead, or a tree's, cannot be told, and it holds none as spelt.</exception>
    private string? TreeHeldBy(string place) => FirstTree(place, held: true);

    /// <summary>
    /// The first tree <paramref name="place"/> lies in - or, where <paramref name="held"/>, that lies in it - as either is
    /// spelt or as their links lead: every tree asked as spelt before any is walked (<see cref="Led"/>), so a walk that
    /// cannot see past a place - the place's own, or a tree's - never leaves a tree it is in as spelt unasked, whatever
    /// the order of the trees: one reading of it. Ignoring letter case, as every refusal of this confinement's does, for
    /// a tree may stand on a file system that finds a name in any case.
    /// </summary>
    /// <exception cref="UntoldPathException">Where the links of the place, or of a tree, lead cannot be told.</exception>
    private string? FirstTree(string place, bool held)
    {
        bool Asked(string tree, Func<string, string, bool> inside) => held ? inside(place, tree) : inside(tree, place);

        return Trees.FirstOrDefault(tree => Asked(tree, static (root, under) => PathContainment.IsInsideOrSame(root, under, StringComparison.OrdinalIgnoreCase)))
            ?? Trees.FirstOrDefault(tree => Asked(tree, Led));
    }

    /// <summary>
    /// Whether <paramref name="place"/> is <paramref name="root"/> or lies beneath it as their links lead, ignoring letter
    /// case (<see cref="FirstTree"/>). Links that lead round to themselves, and a text that is no path the system takes, lead
    /// nowhere a program reaches either (<see cref="KnownCauses.LeadsNowhere"/>). Nothing else the walk of them meets does - a
    /// directory this process could not hold or may not look in, a fault of the system's, a link it may not read or cannot
    /// follow, as one whose bytes are no UTF-8: past it a name may be a link into a tree, which a program another
    /// way may follow, so it is raised, never read as leading nowhere.
    /// </summary>
    /// <exception cref="UntoldPathException">Where the links of either lead cannot be told.</exception>
    private bool Led(string root, string place)
    {
        try
        {
            return PathContainment.IsInsideOrSame(fileSystem.ResolveLinks(root), fileSystem.ResolveLinks(place), StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (KnownCauses.LeadsNowhere(ex) || NoPath(ex))
        {
            return false;
        }
    }
}
