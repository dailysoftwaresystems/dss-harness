using System.Text.Json;
using DssHarness.Core.Agents.Policy;
using DssHarness.Core.Build;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Results;
using DssHarness.Core.Runs;
using DssHarness.Core.Testing;
using DssHarness.Core.Testing.Shards;

namespace DssHarness.Core.Execution;

/// <summary>
/// Where a command starts, as what tells a heavy program reads it (<see cref="HeavyCommands"/>): the directory it starts in,
/// the tree it works in, the operating system, the files there and the environment it starts with.
/// </summary>
/// <param name="Start">Where it starts, whole.</param>
/// <param name="Tree">The tree it works in, whole: what a runner's files are read from through no link, where they are below it.</param>
/// <param name="Platform">The operating system it starts on, as a configuration names it.</param>
/// <param name="Files">The file system its files are on.</param>
/// <param name="Variable">What a variable of the environment it starts in holds; <see langword="null"/> where none sets it.</param>
public sealed record CommandPlace(string Start, string Tree, string Platform, IFileSystem Files, Func<string, string?> Variable);

/// <summary>What a command runs, as <see cref="HeavyCommands.Read"/> reads it.</summary>
/// <param name="Heavy">
/// The first heavy program it runs, as its unit is named (<see cref="HeavyCommands.Of"/>); <see langword="null"/> where it
/// runs none.
/// </param>
/// <param name="Tool">
/// This tool, as the command spells it, where it runs it - by its command or its package's name, run by a .NET tool
/// runner or not (<see cref="CommandAnalysis.NamesThisTool"/>); <see langword="null"/> where it does not.
/// </param>
public sealed record CommandsRun(string? Heavy, string? Tool)
{
    /// <summary>
    /// The heavy program the command holds one of its machine's process slots for, for exactly its run: the first it runs,
    /// where it runs no command of this tool's own, which takes its own slots and is never run in one; else
    /// <see langword="null"/>.
    /// </summary>
    public string? Slotted => Tool is null ? Heavy : null;

    /// <summary>
    /// Why the command is refused, where it runs this tool beside a heavy program - the one never run in a slot, the other
    /// run only in one - for the start of a sentence that names what it is ("the command ...", "step 'x' ..."); null
    /// where it does not.
    /// </summary>
    public string? Mixed => Tool is { } tool && Heavy is { } heavy
        ? $"runs '{tool}', which takes its own slots and is never run in one, beside '{heavy}', which runs in one of this machine's process slots"
        : null;
}

/// <summary>
/// Which programs are heavy - each holds one of its machine's process slots for its run (<see cref="DispatchClassName.Process"/>)
/// where what starts it is told it rather than knowing it: a command an agent runs, a runner's step, a set-up's line; a
/// leg's build phases and its tests are heavy by what they are - told by the two recognitions there are, and by nothing else:
/// a test runner one of the shard strategies knows (<see cref="ITestShardStrategy.Matches"/>), its unit named by that
/// runner, and else a build one of the build adapters knows (<see cref="IBuildAdapter.Builds"/>), named by its adapter's
/// type. The one owner of the question; no list of programs is kept here. A run that only asks a program what it is runs
/// nothing heavy, whichever program it is (<see cref="OnlyAsks"/>); and where the reading cannot tell what a program is
/// given - a command it cannot read, a word the shell fills in - the program is heavy by its name: a wait at most, the
/// safe side.
/// </summary>
public static class HeavyCommands
{
    /// <summary>How a program is asked its version or its help, by build tools and test runners alike.</summary>
    private static readonly HashSet<string> Questions = new(StringComparer.OrdinalIgnoreCase)
    {
        "--version", "-version", "/version", "-ver", "/ver", "--help", "-help", "/help", "-h", "/h", "-?", "/?",
    };

    /// <summary>Why a program whose run lowers its machine's load runs without a slot once its run is stopping (<see cref="FreeSlotAsync"/>).</summary>
    private const string Stopping = "its run is stopping, and nothing is asked once it is";

    /// <summary>
    /// What heavy program <paramref name="command"/> - a program and its arguments - is: none where it only asks the program
    /// what it is (<see cref="OnlyAsks"/>); else the runner of the first shard strategy that would split its tests, else the
    /// type of the build adapter whose build it is; <see langword="null"/> where it is neither. Where a strategy cannot read
    /// what tells how the program starts its runner - a project's <c>package.json</c>, the <c>global.json</c> above it - the
    /// program is heavy by its own name: a wait at most, the safe side.
    /// </summary>
    /// <param name="command">The program, then its arguments.</param>
    /// <param name="place">Where it starts.</param>
    public static string? Of(IReadOnlyList<string> command, CommandPlace place)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(place);

        if (command.Count == 0 || string.IsNullOrWhiteSpace(command[0]))
        {
            return null;
        }

        var program = command[0];
        IReadOnlyList<string> arguments = CommandWords.From(command, 1);

        if (OnlyAsks(arguments))
        {
            return null;
        }

        var name = CommandAnalysis.Name(program);

        try
        {
            var tests = TestsOf(program, arguments, place);

            foreach (var strategy in TestShardStrategies.All)
            {
                if (strategy.Matches(tests))
                {
                    return strategy.Runner;
                }
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException or HarnessException
            or NotSupportedException or InvalidDataException or ArgumentException)
        {
            return name;
        }

        return BuildAdapters.All.FirstOrDefault(adapter => adapter.Builds(name, arguments))?.Type;
    }

    /// <summary>
    /// Whether <paramref name="arguments"/> only ask a program what it is - its version or its help, CMake's <c>--help-*</c>
    /// among them - and so run nothing of it: at least one such question, and every option among them one, whatever words
    /// name what the program is asked of (<c>dotnet build --help</c>, <c>dart compile --help</c>,
    /// <c>cmake --help-command add_library</c>). Any other option - a setting, a <c>--</c> before the words a program it runs
    /// is given - and it may run all it would: none of them is read as one.
    /// </summary>
    /// <param name="arguments">The program's arguments.</param>
    internal static bool OnlyAsks(IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);

        var asked = false;

        foreach (var argument in arguments)
        {
            if (Questions.Contains(argument) || argument.StartsWith("--help-", StringComparison.Ordinal))
            {
                asked = true;
            }
            else if (argument.StartsWith('-') || argument.StartsWith('/'))
            {
                return false;
            }
        }

        return asked;
    }

    /// <summary>
    /// What <paramref name="argv"/> - a command an agent runs, a program and its arguments - runs, read as the agent policy
    /// reads it (<see cref="CommandAnalysis.Commands(IReadOnlyList{string}, bool, bool)"/>): through the shells, the
    /// wrappers and the scripts it goes into, at each program each command runs in the end on this machine
    /// (<see cref="CommandAnalysis.ProgramsRun"/>) - every program before it only runs it - so <c>sh -c</c>, <c>pwsh -c</c>,
    /// <c>cmd /c</c>, <c>env</c>, <c>cmake -E env</c> or a runner hides no heavy program. This tool
    /// (<see cref="CommandAnalysis.NamesThisTool"/>) - its command or its package's name, in any case, by any path, run by a
    /// .NET tool runner (<c>dotnet tool run</c>, <c>dotnet tool exec</c>, <c>dnx</c>) or as dotnet runs a local tool
    /// (<c>dotnet dssharness</c>) - is never heavy. What the reading cannot tell is heavy by its program's name, a wait at
    /// most: a command it cannot read at all - a script it cannot parse, a program named by what the shell fills in - and a
    /// program the recognitions read the words of, given a word the shell fills in (<c>sh -c 'dotnet $VERB'</c>). Each
    /// command's words are walked once, through a view of them (<see cref="CommandWords"/>), and each program it runs in the
    /// end is asked of the recognitions once: linear in the words. A runner's step and a set-up's line are read alike: a
    /// program and its arguments.
    /// </summary>
    /// <param name="argv">The command: a program and its arguments, never a shell string.</param>
    /// <param name="place">Where it starts.</param>
    public static CommandsRun Read(IReadOnlyList<string> argv, CommandPlace place)
    {
        ArgumentNullException.ThrowIfNull(argv);
        ArgumentNullException.ThrowIfNull(place);

        if (argv.Count == 0 || string.IsNullOrWhiteSpace(argv[0]))
        {
            return new CommandsRun(null, null);
        }

        IReadOnlyList<AnalyzedCommand> commands;

        try
        {
            commands = CommandAnalysis.Commands(argv, splitByItsProgram: false, inputGiven: false);
        }
        catch (NotSupportedException)
        {
            // What the reading cannot read may run any program at all: heavy by the name of the one it starts, but this
            // tool's, which is never run in a slot.
            return CommandAnalysis.NamesThisTool(argv[0]) ? new CommandsRun(null, argv[0]) : new CommandsRun(CommandAnalysis.Name(argv[0]), null);
        }

        string? heavy = null;
        string? tool = null;

        foreach (var command in commands)
        {
            var words = CommandWords.From(command.Words, 0);

            foreach (var at in CommandAnalysis.ProgramsRun(words))
            {
                if (CommandAnalysis.NamesThisTool(words[at]))
                {
                    tool ??= words[at];
                }
                else
                {
                    heavy ??= Of(CommandWords.From(words, at), place) ?? Unread(command, words, at);
                }
            }
        }

        return new CommandsRun(heavy, tool);
    }

    /// <summary>
    /// What takes the process slot <paramref name="argv"/> holds for its run, as the phase runner asks for it
    /// (<see cref="PhaseRequest.ProcessSlot"/>): the unit <paramref name="unit"/> of the work that runs it, asked of
    /// <paramref name="admit"/> (<see cref="LegWork.AdmitUnit"/>), where its program is heavy and it runs no command of
    /// this tool's own (<see cref="CommandsRun.Slotted"/>); <see langword="null"/> where it holds none. A runner's step and
    /// a set-up's up line ask by this.
    /// </summary>
    /// <param name="argv">The program and its arguments, as it starts.</param>
    /// <param name="place">Where it starts.</param>
    /// <param name="unit">The unit it asks under: its phase, as the leg's records name it.</param>
    /// <param name="admit">Asks the work's machine to take a unit of the work.</param>
    public static Func<CancellationToken, Task<Admission?>>? SlotOf(
        IReadOnlyList<string> argv,
        CommandPlace place,
        string unit,
        Func<UnitAdmission, CancellationToken, Task<Admission?>> admit)
    {
        ArgumentNullException.ThrowIfNull(admit);

        return Read(argv, place).Slotted is null ? null : token => admit(UnitAdmission.HeavyProgram(unit), token);
    }

    /// <summary>
    /// What takes the process slot <paramref name="argv"/> holds for its run where that run lowers its machine's load - a
    /// set-up's down line, which ends what its up line brought up: as <see cref="SlotOf"/> takes one where it is heavy, but
    /// never waited for and never refused (<see cref="FreeSlotAsync"/>), asked until <paramref name="asking"/> stops.
    /// </summary>
    /// <param name="argv">The program and its arguments, as it starts.</param>
    /// <param name="place">Where it starts.</param>
    /// <param name="unit">The unit it asks under: its phase, as the leg's records name it.</param>
    /// <param name="admit">Asks the work's machine to take a unit of the work.</param>
    /// <param name="without">Told why the program runs without a slot, where it does.</param>
    /// <param name="asking">The stop of the run the program is of: nothing is asked once it has come.</param>
    public static Func<CancellationToken, Task<Admission?>>? FreeSlotOf(
        IReadOnlyList<string> argv,
        CommandPlace place,
        string unit,
        Func<UnitAdmission, CancellationToken, Task<Admission?>> admit,
        Action<string> without,
        CancellationToken asking)
    {
        ArgumentNullException.ThrowIfNull(admit);
        ArgumentNullException.ThrowIfNull(without);

        return Read(argv, place).Slotted is null
            ? null
            : _ => FreeSlotAsync(token => admit(UnitAdmission.HeavyProgram(unit, waits: false), token), without, asking);
    }

    /// <summary>
    /// Takes a process slot for a program whose run lowers its machine's load - a set-up's down line, which ends what its up
    /// line brought up, past its run's point of no return - by <paramref name="ask"/>, which asks without a wait: the slot
    /// where one is free at once, else none, the program run without one and <paramref name="without"/> told why. Never
    /// waited for and never refused, for nothing a slot holds back is worth what the program would leave running; and
    /// nothing is asked once <paramref name="asking"/>, its run's own stop, has come, for what its slot would be asked of
    /// may have gone with it - a WSL leg's dispatcher - and answer nobody.
    /// </summary>
    /// <param name="ask">Asks for a slot, without a wait.</param>
    /// <param name="without">Told why the program runs without a slot, where it does.</param>
    /// <param name="asking">The stop of the run the program is of.</param>
    public static async Task<Admission?> FreeSlotAsync(Func<CancellationToken, Task<Admission?>> ask, Action<string> without, CancellationToken asking)
    {
        ArgumentNullException.ThrowIfNull(ask);
        ArgumentNullException.ThrowIfNull(without);

        if (asking.IsCancellationRequested)
        {
            without(Stopping);
            return null;
        }

        Admission? taken;

        try
        {
            taken = await ask(asking).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (asking.IsCancellationRequested)
        {
            without(Stopping);
            return null;
        }
        catch (Exception ex) when (ex is HarnessException or IOException or UnauthorizedAccessException)
        {
            without(ex.Message.TrimEnd('.'));
            return null;
        }

        if (taken?.Refusal is { } refusal)
        {
            taken.Dispose();
            without(refusal.TrimEnd('.'));
            return null;
        }

        return taken;
    }

    /// <summary>
    /// The name the program <paramref name="command"/> runs in the end at <paramref name="at"/> is heavy by where the reading
    /// cannot tell what it is given: a word of it is one the shell fills in as it runs - a variable, a substitution, a
    /// pattern (<see cref="CommandAnalysis.Expansion"/>) - which may be any words at all, so any of its commands, and it is a
    /// program the recognitions read the words of (<see cref="Reads"/>); or its own word is one, naming any program at all.
    /// Null where every word is as written, or it is a program none of them reads. One look at each word.
    /// </summary>
    private static string? Unread(AnalyzedCommand command, IReadOnlyList<string> words, int at)
    {
        var name = CommandAnalysis.Name(words[at]);
        var end = Reads(name) ? words.Count : at + 1;

        for (var word = at; word < end; word++)
        {
            if (CommandAnalysis.Expansion(words[word], command.QuotedWord(word)) is not null)
            {
                return name;
            }
        }

        return null;
    }

    /// <summary>
    /// Whether the recognitions read the words of <paramref name="program"/>, by its name, to tell whether it is heavy: a
    /// shard strategy's (<see cref="ITestShardStrategy.Reads"/>), or a build adapter's (<see cref="IBuildAdapter.Reads"/>).
    /// </summary>
    private static bool Reads(string program)
        => TestShardStrategies.All.Any(strategy => strategy.Reads(program)) || BuildAdapters.All.Any(adapter => adapter.Reads(program));

    /// <summary>A program's words as a leg's tests would be: what each strategy is asked whether it serves.</summary>
    private static SplitTests TestsOf(string program, IReadOnlyList<string> arguments, CommandPlace place)
    {
        var none = new Dictionary<string, string>(StringComparer.Ordinal);

        return new SplitTests
        {
            Invocation = new ResolvedTestInvocation(program, arguments, null, null, null, null, null, [], [], none, string.Empty, null, place.Start),
            Command = new TestCommand(program, arguments, none, place.Start),
            Results = place.Start,
            Start = place.Start,
            ApplicationsStart = place.Start,
            Tree = place.Tree,
            Platform = place.Platform,
            Files = place.Files,
            Variable = place.Variable,
        };
    }
}
