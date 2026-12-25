using DssHarness.Core;

namespace DssHarness.Tests;

/// <summary>
/// Pins an algorithm's work linear by the steps it counts (<see cref="Work"/>), never by a clock - and what it makes, by
/// what that writes.
/// </summary>
internal static class LinearWork
{
    /// <summary>
    /// Asserts that what <paramref name="of"/> makes for a size takes some steps at <paramref name="size"/>, and as many more
    /// from it to twice it as from twice it to three times it: work linear in the size, which any faster growth fails,
    /// however small the size. What it makes is made before it is counted. Answers the steps at each of the three sizes.
    /// </summary>
    /// <param name="of">What is counted at a size, made for it.</param>
    /// <param name="size">The first size.</param>
    /// <param name="what">What is counted, named in what is said where it fails; none where it is the test alone.</param>
    /// <param name="most">
    /// The most steps what is counted may take at a size, so work that would never end fails at the step past them
    /// (<see cref="Work.Counted"/>); none where the test bounds none.
    /// </param>
    /// <param name="operations">
    /// Whether each operation of an ordered set is one step, its steps down none (<see cref="Work.Operation"/>): for a row
    /// that claims a count of operations, which its own text then says.
    /// </param>
    /// <param name="copies">Whether each node of a value copied whole is one step (<see cref="Work.CountsCopies"/>): for a row that claims a walk copies nothing it passes.</param>
    /// <param name="json">Whether each token of a JSON text read and each place of a JSON value walked is one step (<see cref="Work.Json"/>).</param>
    public static long[] Holds(Func<int, Action> of, int size, string? what = null, Func<int, long>? most = null, bool operations = false, bool copies = false, bool json = false)
    {
        ArgumentNullException.ThrowIfNull(of);
        return Grows(each => Work.Counted(of(each), most?.Invoke(each), operations, copies, json), size, what);
    }

    /// <summary>
    /// Asserts that what <paramref name="of"/> makes takes work linear in the size (<see cref="Holds"/>) at 10, then at 1,000,
    /// then once at 100,000, where it takes exactly the steps the line through the counts at 1,000, 2,000 and 3,000 gives: each
    /// begun only once the one before it held. So work that grows faster than its size fails at the first, which it ends in no
    /// time; work that bends only past 3,000 fails at the last, at its first step past the line, so it always ends; and what
    /// only a deep input shows - a stack spent, a text made for each level - is met there, by work that held at the others.
    /// Twice and three times 100,000 would tell nothing the line does not, at five times the cost of it.
    /// </summary>
    /// <param name="of">What is counted at a size, made for it.</param>
    /// <param name="what">What is counted, named in what is said where it fails; none where it is the test alone.</param>
    /// <param name="operations">Whether each operation of an ordered set is one step, its steps down none (<see cref="Holds"/>).</param>
    /// <param name="json">Whether each token of a JSON text read and each place of a JSON value walked is one step (<see cref="Holds"/>).</param>
    public static void HoldsAtAnySize(Func<int, Action> of, string? what = null, bool operations = false, bool json = false)
    {
        const int Size = 1_000;
        const int Deep = 100_000;

        _ = Holds(of, 10, what, operations: operations, json: json);
        var steps = Holds(of, Size, what, operations: operations, json: json);
        var line = steps[0] + ((steps[1] - steps[0]) * ((Deep / Size) - 1));
        long deep;

        try
        {
            deep = Work.Counted(of(Deep), line, operations, json: json);
        }
        catch (WorkPastMostException)
        {
            deep = line + 1;
        }

        Assert.True(
            deep == line,
            Said(what, $"what is measured at size {Deep} takes {(deep > line ? "more" : "fewer")} than the {line} the counts at {Size}, {2 * Size} and {3 * Size} lead to: {string.Join(", ", steps)}"));
    }

    /// <summary>
    /// Asserts that what <paramref name="of"/> makes takes work linear in the size (<see cref="Holds"/>) at 10, then at 1,000,
    /// and no further: for an input that is wide and never deep - no level in another, no step waiting for the one before it -
    /// whose count at the two already tells linear from any faster growth, and which has nothing a deep input shows
    /// (<see cref="HoldsAtAnySize"/>), so a larger size would say the same again.
    /// </summary>
    /// <param name="of">What is counted at a size, made for it.</param>
    /// <param name="what">What is counted, named in what is said where it fails; none where it is the test alone.</param>
    public static void HoldsAtAnyWidth(Func<int, Action> of, string? what = null)
    {
        Holds(of, 10, what);
        Holds(of, 1_000, what);
    }

    /// <summary>
    /// Asks <paramref name="asked"/> at 10, then at 1,000, then at 100,000, each begun only once the one before it held: what a
    /// row asks at any size or depth that is no count of steps (<see cref="HoldsAtAnySize"/>, for those), so that text or work growing faster than
    /// its input fails at the first two and is never made at the last, which the machine's memory might not hold.
    /// </summary>
    /// <param name="asked">What is asked at a size.</param>
    public static void AtAnySize(Action<int> asked)
    {
        ArgumentNullException.ThrowIfNull(asked);

        foreach (var size in new[] { 10, 1_000, 100_000 })
        {
            asked(size);
        }
    }

    /// <summary>
    /// Asserts that what <paramref name="of"/> measures at a size - the steps an algorithm takes, the characters what it
    /// makes writes - is some at <paramref name="size"/>, and as much more from it to twice it as from twice it to three
    /// times it: linear in the size, which any faster growth fails, however small the size. Answers the measure at each of
    /// the three sizes.
    /// </summary>
    /// <param name="of">What is measured at a size.</param>
    /// <param name="size">The first size.</param>
    /// <param name="what">What is measured, named in what is said where it fails; none where it is the test alone.</param>
    public static long[] Grows(Func<int, long> of, int size, string? what = null)
    {
        ArgumentNullException.ThrowIfNull(of);
        return Even([.. new[] { size, 2 * size, 3 * size }.Select(of)], size, what);
    }

    /// <summary>
    /// Asserts that what <paramref name="of"/> makes for a size takes work n log n in it, every step down counted
    /// (<see cref="Work.Down"/>): at <paramref name="size"/> and four doublings of it, how much more each takes than twice the
    /// one before it, then how much more each of those is than twice the one before it, grows by as much each time - exactly
    /// what <c>a n log n + b n + d log n + c</c> makes, of whatever a, b, d and c: n operations each as deep as the logarithm
    /// of the size, and each ask too; linear work too. Work growing faster fails, however small the size. For the step the
    /// owner let be n log n (<c>SpansAcross</c>, 2026-12-21). Answers the steps at each of the five sizes.
    /// </summary>
    /// <param name="of">What is counted at a size, made for it.</param>
    /// <param name="size">The first size.</param>
    /// <param name="what">What is counted, named in what is said where it fails; none where it is the test alone.</param>
    public static long[] HoldsLogLinear(Func<int, Action> of, int size, string? what = null)
    {
        ArgumentNullException.ThrowIfNull(of);

        long[] steps = [.. Enumerable.Range(0, 5).Select(doubled => Work.Counted(of(size << doubled), null, operations: false, copies: false))];
        long[] past = [.. steps.Skip(1).Select((step, at) => step - 2 * steps[at])];
        long[] again = [.. past.Skip(1).Select((more, at) => more - 2 * past[at])];

        Assert.True(steps[0] > 0, Said(what, $"nothing was measured at size {size}"));
        Assert.True(again[1] - again[0] == again[2] - again[1], Said(what, $"what is measured at size {size} and four doublings of it grows past n log n: {string.Join(", ", steps)}"));
        return steps;
    }

    /// <summary>
    /// Asserts that what <paramref name="of"/> makes for a size takes work as its cube, no more: at <paramref name="size"/> and
    /// every multiple of it up to six times, exactly what <c>a n n n + b n n + c n + d</c> makes, of whatever a, b, c and d. Work
    /// growing faster fails, however small the size. For the one search the owner let be so, of paths whose length together is
    /// as the square of the size (a file at every level of one chain of directories, <c>PartsOfPaths</c>, 2026-12-21). Answers
    /// the steps at each of the six sizes.
    /// </summary>
    /// <param name="of">What is counted at a size, made for it.</param>
    /// <param name="size">The first size.</param>
    /// <param name="what">What is counted, named in what is said where it fails; none where it is the test alone.</param>
    public static long[] HoldsCube(Func<int, Action> of, int size, string? what = null)
    {
        ArgumentNullException.ThrowIfNull(of);

        static long[] More(long[] grown) => [.. grown.Skip(1).Zip(grown, (after, before) => after - before)];

        long[] steps = [.. Enumerable.Range(1, 6).Select(times => Work.Counted(of(times * size), null, operations: false, copies: false))];

        Assert.True(steps[0] > 0, Said(what, $"nothing was measured at size {size}"));
        Assert.True(More(More(More(steps))).Distinct().Count() == 1, Said(what, $"what is measured at size {size} and its multiples up to six times grows past its cube: {string.Join(", ", steps)}"));
        return steps;
    }

    /// <summary>
    /// Asserts that what <paramref name="of"/> makes for a count of directories and a count of starts one below another on one
    /// path takes work as the directories times the starts, no more: at <paramref name="directories"/>, twice and three times
    /// it, each at <paramref name="nested"/> and two, three and four times it, exactly what <c>a d k + b d + c k k + e k + f</c>
    /// makes, of whatever a, b, c, e and f - the path of the starts among the directories, so <c>k k</c> is of them too: work
    /// linear in the directories at each count of starts, that growth linear in the starts, and at the fewest directories
    /// growing evenly more with each start. Work growing faster in either fails, however small the sizes. For the walk
    /// the owner let be so (npm's starts one below another, <c>NpmRoots.Reading</c>, 2026-12-21). Answers the steps, by the
    /// count of starts, then the directories.
    /// </summary>
    /// <param name="of">What is counted at a count of directories and of starts, made for them.</param>
    /// <param name="directories">The first count of directories.</param>
    /// <param name="nested">The first count of starts one below another.</param>
    /// <param name="what">What is counted, named in what is said where it fails; none where it is the test alone.</param>
    public static long[][] HoldsTimesNested(Func<int, int, Action> of, int directories, int nested, string? what = null)
    {
        ArgumentNullException.ThrowIfNull(of);

        var steps = Grid(of, directories, nested, 4);
        long[] more = [.. steps.Select(row => row[1] - row[0])];
        long[] fewest = [.. steps.Select(row => row[0])];
        var said = string.Join("; ", steps.Select(row => string.Join(", ", row)));

        Assert.True(steps[0][0] > 0, Said(what, $"nothing was measured at {directories} directories and {nested} starts"));
        Assert.True(steps.All(row => row[1] - row[0] == row[2] - row[1]), Said(what, $"what is measured grows unevenly in the directories at some count of starts: {said}"));
        Assert.True(more[1] - more[0] == more[2] - more[1] && more[2] - more[1] == more[3] - more[2], Said(what, $"what is measured grows in the directories past linear in the starts: {said}"));
        Assert.True(fewest[2] - 2 * fewest[1] + fewest[0] == fewest[3] - 2 * fewest[2] + fewest[1], Said(what, $"what is measured at the fewest directories grows past the square of the starts: {said}"));
        return steps;
    }

    /// <summary>
    /// Asserts that what <paramref name="of"/> makes for two counts takes work as the one times the other, no more: at
    /// <paramref name="first"/>, twice and three times it, each at <paramref name="second"/>, twice and three times it,
    /// exactly what <c>a x y + b x + c y + d</c> makes, of whatever a, b, c and d - work linear in each count at every count of
    /// the other, which on three of each holds that form and no other. Work growing faster in either fails, however small the
    /// counts. For the sweep the owner let be so (npm's starts side by side or one below another that each meet a directory
    /// that cannot be listed, or a link, asking the projects above, <c>NpmRoots.Reading</c>, 2026-12-21). Answers the steps, by the second count, then the first.
    /// </summary>
    /// <param name="of">What is counted at the two counts, made for them.</param>
    /// <param name="first">The first of the first count.</param>
    /// <param name="second">The first of the second count.</param>
    /// <param name="what">What is counted, named in what is said where it fails; none where it is the test alone.</param>
    public static long[][] HoldsTimes(Func<int, int, Action> of, int first, int second, string? what = null)
    {
        ArgumentNullException.ThrowIfNull(of);

        var steps = Grid(of, first, second, 3);
        var said = string.Join("; ", steps.Select(row => string.Join(", ", row)));

        Assert.True(steps[0][0] > 0, Said(what, $"nothing was measured at {first} and {second}"));
        Assert.True(steps.All(row => row[1] - row[0] == row[2] - row[1]), Said(what, $"what is measured grows unevenly in the first count at some of the second: {said}"));
        Assert.True(
            Enumerable.Range(0, 3).All(at => steps[1][at] - steps[0][at] == steps[2][at] - steps[1][at]),
            Said(what, $"what is measured grows unevenly in the second count at some of the first: {said}"));
        return steps;
    }

    /// <summary>
    /// Asserts that what <paramref name="of"/> makes for two counts takes work as the one times the square of the other, no
    /// more: at <paramref name="first"/>, twice and three times it, each at <paramref name="second"/> and two, three and four
    /// times it, exactly what <c>(a x + b) y y + (c x + d) y + e x + f</c> makes, of whatever a to f - work linear in the first
    /// count at every count of the second, and in the second, at each of the first, growing by as much more each time. Work
    /// growing faster in either fails, however small the counts. For the one settling the owner let be so (lists of paths
    /// that name the same files, <see cref="DssHarness.Core.Repository.GlobMeetings"/>, 2026-12-21). Answers the steps, by the
    /// second count, then the first.
    /// </summary>
    /// <param name="of">What is counted at the two counts, made for them.</param>
    /// <param name="first">The first of the first count.</param>
    /// <param name="second">The first of the second count.</param>
    /// <param name="what">What is counted, named in what is said where it fails; none where it is the test alone.</param>
    public static long[][] HoldsTimesSquare(Func<int, int, Action> of, int first, int second, string? what = null)
    {
        ArgumentNullException.ThrowIfNull(of);

        var steps = Grid(of, first, second, 4);
        var said = string.Join("; ", steps.Select(row => string.Join(", ", row)));

        Assert.True(steps[0][0] > 0, Said(what, $"nothing was measured at {first} and {second}"));
        Assert.True(steps.All(row => row[1] - row[0] == row[2] - row[1]), Said(what, $"what is measured grows unevenly in the first count at some of the second: {said}"));
        Assert.True(
            Enumerable.Range(0, 3).All(at => steps[2][at] - 2 * steps[1][at] + steps[0][at] == steps[3][at] - 2 * steps[2][at] + steps[1][at]),
            Said(what, $"what is measured grows past the square of the second count at some of the first: {said}"));
        return steps;
    }

    /// <summary>
    /// The steps what <paramref name="of"/> makes takes at <paramref name="first"/>, twice and three times it, in a row for each
    /// of <paramref name="rows"/> multiples of <paramref name="second"/>, from once it up.
    /// </summary>
    /// <param name="of">What is counted at the two counts, made for them.</param>
    /// <param name="first">The first of the first count.</param>
    /// <param name="second">The first of the second count.</param>
    /// <param name="rows">How many multiples of the second count.</param>
    private static long[][] Grid(Func<int, int, Action> of, int first, int second, int rows)
        => [.. Enumerable.Range(1, rows).Select(times => (long[])[.. Enumerable.Range(1, 3).Select(each => Work.Counted(of(each * first, times * second), null, operations: false, copies: false))])];

    /// <summary>As <see cref="Holds"/>, of what is awaited.</summary>
    /// <param name="of">What is counted at a size, made for it.</param>
    /// <param name="size">The first size.</param>
    /// <param name="operations">
    /// Whether each operation of an ordered set is counted as one step, never its steps down (<see cref="Work.Operation"/>): for
    /// a run that goes through admission's queues or walks its own, whose ordered sets deepen with what they hold, which an
    /// even count of steps down could never show.
    /// </param>
    public static Task<long[]> HoldsAsync(Func<int, Func<Task>> of, int size, bool operations = false)
    {
        ArgumentNullException.ThrowIfNull(of);
        return HoldsMadeAsync(each => Task.FromResult(of(each)), size, operations);
    }

    /// <summary>
    /// As <see cref="HoldsAsync(Func{int, Func{Task}}, int, bool)"/>, what is counted at a size made by what is awaited first,
    /// uncounted: where each size is to begin from one state, whatever the size counted before it left - a tree written back
    /// to where it stood - so what is counted is of its size alone.
    /// </summary>
    /// <param name="made">What is counted at a size, made for it by what is awaited and not counted.</param>
    /// <param name="size">The first size.</param>
    /// <param name="operations">Whether each operation of an ordered set is counted as one step (<see cref="Work.Operation"/>).</param>
    public static async Task<long[]> HoldsMadeAsync(Func<int, Task<Func<Task>>> made, int size, bool operations = false)
    {
        ArgumentNullException.ThrowIfNull(made);

        var steps = new long[3];

        for (var at = 0; at < 3; at++)
        {
            var counted = await made((at + 1) * size);
            steps[at] = await Work.CountedAsync(counted, operations);
        }

        return Even(steps, size, null);
    }

    /// <summary>
    /// Asserts that <paramref name="measured"/>, at <paramref name="size"/>, twice it and three times it, is some at the
    /// first, and grows as much from the first to the second as from the second to the third; answers it.
    /// </summary>
    /// <param name="measured">What was measured at each of the three sizes.</param>
    /// <param name="size">The first size.</param>
    /// <param name="what">What is measured, or none.</param>
    private static long[] Even(long[] measured, int size, string? what)
    {
        Assert.True(measured[0] > 0, Said(what, $"nothing was measured at size {size}"));
        Assert.True(measured[1] - measured[0] == measured[2] - measured[1], Said(what, $"what is measured at sizes {size}, {2 * size} and {3 * size} grows unevenly: {string.Join(", ", measured)}"));
        return measured;
    }

    /// <summary><paramref name="said"/>, with what is measured named before it where it is.</summary>
    /// <param name="what">What is measured, or none.</param>
    /// <param name="said">What is said.</param>
    private static string Said(string? what, string said) => what is null ? said : $"{what}: {said}";
}
