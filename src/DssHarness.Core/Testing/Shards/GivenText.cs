using DssHarness.Core.Processes;
using DssHarness.Core.Results;

namespace DssHarness.Core.Testing.Shards;

/// <summary>
/// How a choice of tests that is given on a command line is divided over as many runs as hold it, where a runner reads no
/// file of them: every part given once, in order, and never one cut in two.
/// </summary>
internal static class GivenText
{
    /// <summary>
    /// The most characters of a command line one run's choice of tests takes. Windows starts no command line longer than
    /// 32,767 characters, and <c>dotnet test</c> starts another that holds its filter again beside every assembly's path;
    /// the rest is room for what stands beside the choice there. Measured with the .NET SDK 10.0.115, a filter of about
    /// 32,300 characters was read whole, and with ctest 3.29.2 and 4.3.2 a pattern of about 30,000.
    /// </summary>
    public const int Longest = 24_000;

    /// <summary>
    /// The most where cmd.exe reads the line, as it does for a batch file and for what npm, pnpm and yarn start on Windows:
    /// its documentation gives a line of at most 8,191 characters, of which the rest is room as above. Not measured.
    /// </summary>
    public const int LongestForAShell = 6_000;

    /// <summary>What npm puts a <c>^</c> before for cmd.exe, and another before each of the two for a batch file: three more characters for each.</summary>
    private const string EscapedForAShell = " !%^&()<>|\"";

    /// <summary>How much of a command line a choice of tests may take.</summary>
    /// <param name="command">The command that takes it.</param>
    /// <param name="shell">Whether what it starts may start its runner through a shell.</param>
    public static int RoomOf(TestCommand command, bool shell = false)
    {
        ArgumentNullException.ThrowIfNull(command);

        return shell || BatchFiles.Is(command.Program) ? LongestForAShell : Longest;
    }

    /// <summary>How much of a line <paramref name="argument"/> takes, with the blank before it and its quotes, as a shell may be given it.</summary>
    /// <param name="argument">The argument.</param>
    public static int LengthOf(string argument)
    {
        ArgumentNullException.ThrowIfNull(argument);

        return LengthWithin(argument) + 11;
    }

    /// <summary>
    /// How much of a line <paramref name="part"/> takes where it is part of an argument - one test of several a filter joins -
    /// as a shell may be given it: each character npm escapes for cmd.exe three more (<see cref="LengthOf"/>, which adds an
    /// argument's own blank and quotes to it).
    /// </summary>
    /// <param name="part">The part, with what joins it to the next.</param>
    public static int LengthWithin(string part)
    {
        ArgumentNullException.ThrowIfNull(part);

        return part.Length + (3 * part.Count(character => EscapedForAShell.Contains(character, StringComparison.Ordinal)));
    }

    /// <summary><paramref name="units"/> in parts that each must be whole in one run: those that run together, and every other alone.</summary>
    /// <param name="units">The units.</param>
    public static IEnumerable<IReadOnlyList<TestUnit>> Whole(IEnumerable<TestUnit> units)
        => units.GroupBy(unit => (Together: unit.Together is not null, Name: unit.Together ?? unit.Name)).Select(group => (IReadOnlyList<TestUnit>)[.. group]);

    /// <summary>
    /// The runs that give their runner <paramref name="units"/> on its command line, as many as hold them all; or the
    /// refusal of those no line holds.
    /// </summary>
    /// <param name="runner">The runner, as a refusal names it.</param>
    /// <param name="units">The units, at least one.</param>
    /// <param name="given">What gives each.</param>
    /// <param name="room">How much of a line they may take.</param>
    /// <param name="run">Makes the run that is given what gives some of them.</param>
    /// <param name="joined">
    /// Where they are joined in one argument: that argument with none of them in it - what stands around them there, counted
    /// once a run with the argument's own blank and quotes (<see cref="LengthOf"/>) - and how much of a line one takes with
    /// what joins it to the next (<see cref="LengthWithin"/>), so no run's argument is longer than <paramref name="room"/>;
    /// each an argument of its own (<see cref="LengthOf"/>), where left out.
    /// </param>
    /// <exception cref="HarnessException">No command line holds one of them, or those that must run together.</exception>
    public static IReadOnlyList<ShardRun> Runs(
        string runner,
        IReadOnlyList<TestUnit> units,
        Func<TestUnit, string> given,
        int room,
        Func<IReadOnlyList<string>, ShardRun> run,
        (string Around, Func<string, int> Length)? joined = null)
        => Runs(runner, units, given, text => text, room, run, joined);

    /// <summary>
    /// <paramref name="units"/> given to their runner as what it is told to test in place of its command's own, each placed
    /// as it reads it (<see cref="PlacedTarget"/>), as many in each run as fit on a command line by the text each is given
    /// as, in the order the units are; the ways of one file together, as a runner given names unplaced has them.
    /// </summary>
    /// <param name="runner">The runner, as a refusal names it.</param>
    /// <param name="units">The units, each a file or a test.</param>
    /// <param name="placed">What the runner is given for a unit, placed (<see cref="RunnerOptions.Placed(string)"/>).</param>
    /// <param name="room">How much of the line a run's targets may take.</param>
    /// <param name="run">The run that is given them.</param>
    /// <exception cref="HarnessException">No command line holds one of them, or those that must run together.</exception>
    internal static IReadOnlyList<ShardRun> Runs(
        string runner,
        IReadOnlyList<TestUnit> units,
        Func<TestUnit, PlacedTarget> placed,
        int room,
        Func<IReadOnlyList<PlacedTarget>, ShardRun> run)
        => Runs(runner, units, placed, target => target.Text, room, run, joined: null);

    /// <summary>The one dividing of what a runner is given into runs, each measured by its text.</summary>
    private static IReadOnlyList<ShardRun> Runs<T>(
        string runner,
        IReadOnlyList<TestUnit> units,
        Func<TestUnit, T> given,
        Func<T, string> text,
        int room,
        Func<IReadOnlyList<T>, ShardRun> run,
        (string Around, Func<string, int> Length)? joined)
    {
        ArgumentNullException.ThrowIfNull(run);

        var runs = Divide(
            Whole(units).Select(part => part.Select(given).ToList()),
            part => part.Sum(each => (joined?.Length ?? LengthOf)(text(each))),
            around: joined is { } argument ? LengthOf(argument.Around) : 0,
            out var tooLong,
            room);

        return runs is null
            ? throw new HarnessException(
                HarnessExit.CommandFailed,
                $"{runner} is told on its command line what to test, and "
                + (tooLong!.Count == 1 ? $"'{text(tooLong[0])}' is" : $"{tooLong.Count} of the files it is to test, which it can be given only together, are")
                + " longer than one command line holds. Nothing of them was run.")
            : [.. runs.Select(parts => run([.. parts.SelectMany(part => part)]))];
    }

    /// <summary>
    /// <paramref name="parts"/> in their order, as many in each run as fit; or <see langword="null"/>, with the first that
    /// fits in none, where one does not.
    /// </summary>
    /// <param name="parts">What is given, each whole in one run.</param>
    /// <param name="length">How long each is, with what joins it to the next.</param>
    /// <param name="around">How long what stands around a run's parts is.</param>
    /// <param name="tooLong">The first part that fits in no run.</param>
    /// <param name="room">How much a run's parts, and what stands around them, may take.</param>
    public static IReadOnlyList<IReadOnlyList<T>>? Divide<T>(IEnumerable<T> parts, Func<T, int> length, int around, out T? tooLong, int room = Longest)
    {
        ArgumentNullException.ThrowIfNull(parts);
        ArgumentNullException.ThrowIfNull(length);

        var runs = new List<IReadOnlyList<T>>();
        var run = new List<T>();
        var held = around;
        tooLong = default;

        foreach (var part in parts)
        {
            var takes = length(part);

            if (around + takes > room)
            {
                tooLong = part;
                return null;
            }

            if (held + takes > room)
            {
                runs.Add(run);
                (run, held) = ([], around);
            }

            run.Add(part);
            held += takes;
        }

        if (run.Count > 0)
        {
            runs.Add(run);
        }

        return runs;
    }
}
