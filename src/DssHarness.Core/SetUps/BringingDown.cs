using DssHarness.Core.Output;
using DssHarness.Core.Results;
using DssHarness.Core.Waiting;

namespace DssHarness.Core.SetUps;

/// <summary>
/// What bringing set-ups down met, kept as it is met and answered once every down command it runs has run: every one of it
/// raised together, each place the walk could not see past first (<see cref="Met"/>) - and the one way a line said meanwhile is told
/// (<see cref="Tell"/>): one that cannot be, its output failing, is met and never raised, for it is no reason to leave a
/// set-up up, and so is a process slot a down command held that could not be given back, and the line of a wait deep below
/// them (<see cref="TellingWaits"/>). The one keeper of it, for a leg letting its set-ups go (<see cref="LegSetUps"/>) and
/// for a typed <c>down</c> (<see cref="SetUpService"/>) alike, a typed down's each command's lines kept through a keeper of
/// that command's (<see cref="Command"/>) - its echo ended stream by stream - into this one. A typed <c>up</c>'s command's
/// lines are none of it: kept by the keeper of a command's lines that raises them once the command has ended
/// (<see cref="UntoldLines"/>). Called from any thread: a command's two streams are read by one each, and the wait for a
/// leg's set-ups is told beside their commands.
/// </summary>
internal sealed class BringingDown
{
    private readonly Lock _gate = new();
    private readonly List<Exception> _untold = [];
    private readonly List<Exception> _failed = [];

    /// <summary>
    /// Everything met, raised together in one step (<see cref="KnownCauses.Together"/>): each that refuses the run - a place
    /// among it - first, then each failure, each in the order met, so none is dropped for another and a place is read as the
    /// end it is (<see cref="KnownCauses.MeaningAmong"/>); one met alone as it was met; <see langword="null"/> where nothing
    /// was met.
    /// </summary>
    public Exception? Met
    {
        get
        {
            lock (_gate)
            {
                return _untold.Count + _failed.Count == 0 ? null : KnownCauses.Together([.. _untold, .. _failed]);
            }
        }
    }

    /// <summary>
    /// Keeps <paramref name="met"/>, after every one before it: among those that refuse the run - a place among it
    /// (<see cref="KnownCauses.RefusalAmong"/>) - where it does, else among the failures.
    /// </summary>
    /// <param name="met">What was met.</param>
    public void Keep(Exception met)
    {
        ArgumentNullException.ThrowIfNull(met);

        lock (_gate)
        {
            (KnownCauses.RefusalAmong(met) is not null ? _untold : _failed).Add(met);
        }
    }

    /// <summary>
    /// Makes this keeper tell every wait deep below what brings set-ups down - for a child's output to end, for what a stop
    /// ended to go, for another process's change of a machine-wide record - in place of the operation's own teller
    /// (<see cref="Waits.Told"/>), until the answer is disposed: each wait's line said by <paramref name="say"/> through
    /// <see cref="Tell"/>, so one that cannot be told is kept and never raised, and no down command is left unrun for it. The
    /// one place a leg letting its set-ups go and a typed <c>down</c> open it, held from before their first down command
    /// until the last has ended and its slot is given back.
    /// </summary>
    /// <param name="say">Says a wait's line where the set-ups' lines are said.</param>
    /// <param name="unsaid">Given the line and why it could not be told, for whoever says it elsewhere; none where nobody does.</param>
    public IDisposable TellingWaits(Action<string> say, Action<string, Exception>? unsaid = null)
    {
        ArgumentNullException.ThrowIfNull(say);

        return Waits.TellingTo(told =>
        {
            var line = told.Line();

            Tell(() => say(line), unsaid is null ? null : why => unsaid(line, why));
        });
    }

    /// <summary>
    /// The keeper of one typed down command's lines (<see cref="ICommandLines"/>): each told through this keeper
    /// (<see cref="Tell"/>), its output's echo ended stream by stream at its first line that cannot be told
    /// (<see cref="Echoes"/>), and what giving its slot back meets kept whatever ended the command - nothing kept for the
    /// command alone, all of it answered once the last down command has run (<see cref="Met"/>).
    /// </summary>
    public ICommandLines Command() => new CommandLines(this);

    /// <summary>
    /// Tells a line by <paramref name="tell"/>, or gives back what a down command held: what either raises is kept
    /// (<see cref="Keep"/>), never raised.
    /// </summary>
    /// <param name="tell">Tells the line, or gives back.</param>
    /// <param name="unsaid">Given why it could not be told, for whoever says the line elsewhere; none where nobody does.</param>
    public void Tell(Action tell, Action<Exception>? unsaid = null)
    {
        ArgumentNullException.ThrowIfNull(tell);

        try
        {
            tell();
        }
        catch (Exception ex)
        {
            Keep(ex);
            unsaid?.Invoke(ex);
        }
    }

    /// <summary>One typed down command's lines, kept into <paramref name="down"/> (<see cref="Command"/>).</summary>
    /// <param name="down">What bringing the set-up down met.</param>
    private sealed class CommandLines(BringingDown down) : ICommandLines
    {
        private readonly Echoes _echoes = new();

        public bool KeepsEveryGivingBack => true;

        public void Echo(bool error, Func<string> said, Action echo) => _echoes.Echo(error, echo, down.Keep);

        public bool Say(Func<string> said, Action say, bool slot = false)
        {
            var told = true;

            down.Tell(say, _ => told = false);
            return told;
        }

        public Exception? Met(Exception? ending) => null;
    }
}
