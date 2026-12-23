using System.Runtime.CompilerServices;
using DssHarness.Core.Results;

namespace DssHarness.Core.Output;

/// <summary>
/// What work said beside what it does that could not be told - a line of a child's output echoed, a warning, what giving
/// its process slot back said - each kept with what it was, none raised while the work runs, and raised together once it
/// has ended (<see cref="Met"/>), each carried with what it was (<see cref="Of"/>) so whoever says them says each by what it
/// was, never one as another. The one keeper of it, for a phase (<see cref="Execution.PhaseRunner"/>) and a typed
/// set-up's <c>up</c> command (<see cref="SetUps.SetUpService"/>, its keeper of the command's lines,
/// <see cref="ICommandLines"/>) alike, each echo ended stream by stream at its first line that cannot be told
/// (<see cref="Echoes"/>). Called from any thread: a child's two streams are read by one each.
/// </summary>
public sealed class UntoldLines : ICommandLines
{
    /// <summary>
    /// An up command's slot given back is kept only once it exited, or an end but a stop ended it - a stop raised together
    /// with a defect is none (<see cref="KnownCauses.StoppedWithoutDefect"/>); given back beside a stop alone, what that meets
    /// is raised beside the stop.
    /// </summary>
    bool ICommandLines.KeepsEveryGivingBack => false;

    /// <summary>What each raise <see cref="Met"/> made carried, by what was raised, held as long as that is (<see cref="Of"/>).</summary>
    private static readonly ConditionalWeakTable<Exception, IReadOnlyList<UntoldLine>> Raised = new();

    private readonly Lock _gate = new();
    private readonly List<(Func<string> Said, Exception Why, bool Slot)> _unsaid = [];
    private readonly Echoes _echoes = new();

    /// <summary>
    /// Each line <paramref name="raised"/> - what <see cref="Met"/> made - says could not be told, by what it was, in the
    /// order raised: a place the walk could not see past first; none where it carries none, as anything other work raised.
    /// The one reading of what such a raise was, for whoever says each part by what it was - a line, a warning, what giving
    /// a process slot back met (<see cref="SetUps.SetUpCauses.AfterItEnded"/>) - never by the type it was raised together as,
    /// nor all of it as one of them.
    /// </summary>
    /// <param name="raised">What work raised.</param>
    public static IReadOnlyList<UntoldLine> Of(Exception raised)
    {
        ArgumentNullException.ThrowIfNull(raised);

        return Raised.TryGetValue(raised, out var lines) ? lines : [];
    }

    /// <summary>
    /// Says what <paramref name="said"/> names by <paramref name="say"/>, keeping what that raises - where
    /// <paramref name="slot"/>, as what giving a process slot back met; whether it was said.
    /// </summary>
    /// <param name="said">What it was, in the words it is said by once it could not be told.</param>
    /// <param name="say">Says it.</param>
    /// <param name="slot">Whether it is giving a process slot back.</param>
    public bool Say(Func<string> said, Action say, bool slot = false)
    {
        ArgumentNullException.ThrowIfNull(said);
        ArgumentNullException.ThrowIfNull(say);

        try
        {
            say();

            return true;
        }
        catch (Exception ex)
        {
            Keep(said, ex, slot);

            return false;
        }
    }

    /// <summary>
    /// Echoes a line of a child's error output where <paramref name="error"/>, else of its output, by <paramref name="echo"/>:
    /// one that cannot be ends that stream's echo (<see cref="Echoes"/>), its failure kept as what <paramref name="said"/>
    /// names.
    /// </summary>
    /// <param name="error">Whether the line is of the child's error output.</param>
    /// <param name="said">What the line was, in the words it is said by once it could not be told.</param>
    /// <param name="echo">Says the line again.</param>
    public void Echo(bool error, Func<string> said, Action echo)
    {
        ArgumentNullException.ThrowIfNull(said);

        _echoes.Echo(error, echo, ex => Keep(said, ex, slot: false));
    }

    /// <summary>
    /// What was kept, each by what it was in its own words and what telling it raised, in the order kept: for work that hands
    /// them on rather than raising them.
    /// </summary>
    public IReadOnlyList<(string Said, Exception Why)> Taken()
    {
        lock (_gate)
        {
            return [.. _unsaid.Select(each => (each.Said(), each.Why))];
        }
    }

    /// <summary>
    /// Everything kept, raised together once the work has ended - each place the walk could not see past above every other
    /// failure, each in the order kept - beside <paramref name="ending"/> where that ended the work, made in one step
    /// (<see cref="KnownCauses.Together"/>), so none is dropped for another and a place is read as the end it is
    /// (<see cref="KnownCauses.PlaceAmong"/>); each carried with what it was (<see cref="Of"/>). <see langword="null"/> where
    /// nothing was kept.
    /// </summary>
    /// <param name="ending">What ended the work, where something did.</param>
    public Exception? Met(Exception? ending)
    {
        List<(Func<string> Said, Exception Why, bool Slot)> unsaid;

        lock (_gate)
        {
            unsaid = [.. _unsaid];
        }

        if (unsaid.Count == 0)
        {
            return null;
        }

        var raised = unsaid.Where(Placed).Concat(unsaid.Where(each => !Placed(each))).ToList();
        var met = KnownCauses.Together([.. ending is null ? [] : new[] { ending }, .. raised.Select(each => each.Why)]);

        Raised.AddOrUpdate(met, [.. raised.Select(each => new UntoldLine(each.Said(), each.Why, each.Slot))]);
        return met;

        static bool Placed((Func<string> Said, Exception Why, bool Slot) each) => KnownCauses.PlaceAmong(each.Why) is not null;
    }

    private void Keep(Func<string> said, Exception why, bool slot)
    {
        lock (_gate)
        {
            _unsaid.Add((said, why, slot));
        }
    }
}

/// <summary>
/// One thing work said beside what it does that could not be told, as it was raised once the work had ended
/// (<see cref="UntoldLines.Of"/>).
/// </summary>
/// <param name="Said">
/// What it was: a line of a child's echoed, by its place in the output; a warning, by its words; what giving a process
/// slot back said.
/// </param>
/// <param name="Why">What telling it, or giving the slot back, raised.</param>
/// <param name="Slot">Whether it is what giving a process slot back met.</param>
public sealed record UntoldLine(string Said, Exception Why, bool Slot);
