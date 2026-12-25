using DssHarness.Core.Output;

namespace DssHarness.Core.Results;

/// <summary>
/// A stop that says what it left: what the work had made and could not take away on its way out - the temporary copy a
/// file was to be put in place from, the copy of the index a commit staged into (<see cref="Left"/>) - and what it left
/// undone where the stop came as the work waited to make it - a file's put in place waiting on another program's hold
/// (<see cref="Undone"/>). Raised as the stop it is: an <see cref="OperationCanceledException"/> with the caller's token,
/// so every catch of one holds and none reads it as a file failure, said once, after the interruption it is, by the one
/// reader of an end (<see cref="KnownCauses.MeaningAmong"/>, a command's through the session's
/// <c>CommandSession.FailAsync</c>, each part by <see cref="KnownCauses.Meaning"/>'s table, through <see cref="Said"/>); never a failure of
/// the clean-up raised in the stop's place, nor the stop in place of what it left.
/// </summary>
/// <remarks>
/// A stop that came from another such stop - a whole write's inside another's, a put whose wait the stop ended and whose
/// temporary then could not be taken back - keeps everything the one it came from said, before its own: nothing a stop said
/// is lost by the stop that carries it on.
/// </remarks>
public sealed class StoppedLeavingException : OperationCanceledException
{
    /// <summary>
    /// A stop that left <paramref name="left"/> behind, after whatever <paramref name="stop"/> said it left, where it was
    /// such a stop itself.
    /// </summary>
    /// <param name="left">What the stop left, and why it could not be taken away, as a clause: <c>'x', the temporary copy made for 'y', could not be removed: it is held</c>.</param>
    /// <param name="token">The caller's token that stopped the work.</param>
    /// <param name="stop">The stop as it came, where one was caught.</param>
    public StoppedLeavingException(string left, CancellationToken token, Exception? stop = null)
        : this(Joined((stop as StoppedLeavingException)?.Left, Required(left)), (stop as StoppedLeavingException)?.Undone, token, stop)
    {
    }

    /// <summary>A stop that left <paramref name="left"/> and <paramref name="undone"/>, at least one of the two said.</summary>
    private StoppedLeavingException(string? left, string? undone, CancellationToken token, Exception? stop)
        : base($"The work was stopped, and {ReportText.Sentence(Joined(undone, left)!)}", stop, token)
    {
        Left = left;
        Undone = undone;
    }

    /// <summary>
    /// What the stop left of the work's own making and could not take away, and why, as a clause - every such thing the stop
    /// it came from carried first; <see langword="null"/> where it left nothing made, only something undone.
    /// </summary>
    public string? Left { get; }

    /// <summary>
    /// What the stop left undone where it came as the work waited to make it, as a clause - a file left as it was, nothing
    /// put in its place, and what the work waited on; <see langword="null"/> where it left nothing undone so.
    /// </summary>
    public string? Undone { get; }

    /// <summary>Everything the stop says it left: what it left undone, then what it left made, as one clause.</summary>
    public string Said => Joined(Undone, Left)!;

    /// <summary>
    /// A stop that came as a put waited to try again, so left it undone - <paramref name="undone"/>, saying where and what it
    /// waited on - having made nothing it could not take away.
    /// </summary>
    /// <param name="undone">What was left undone, where, and why, as a clause.</param>
    /// <param name="token">The caller's token that stopped the wait.</param>
    public static StoppedLeavingException LeftUndone(string undone, CancellationToken token)
        => new(left: null, Required(undone), token, stop: null);

    /// <summary>
    /// What the stops among what <paramref name="raised"/> came from left (<see cref="LeftAmong"/>), each part apart: what
    /// they left made (<see cref="Left"/>) and what they left undone (<see cref="Undone"/>), each joined; null where none
    /// said one - so an answer that carries them on apart from the stop raises them again as they were
    /// (<see cref="Raised"/>), an undone one never taken for something made.
    /// </summary>
    /// <param name="raised">The stop, or the end raised with one inside it, as it was caught.</param>
    public static (string? Left, string? Undone) PartsOf(Exception raised)
    {
        ArgumentNullException.ThrowIfNull(raised);

        return (
            LeftAmong(raised, one => one is StoppedLeavingException stop ? (true, stop.Left) : (false, null)),
            LeftAmong(raised, one => one is StoppedLeavingException stop ? (true, stop.Undone) : (false, null)));
    }

    /// <summary>
    /// The stop <paramref name="token"/> made, raised again with what the work left made (<paramref name="left"/>) and
    /// undone (<paramref name="undone"/>), each as it was read (<see cref="PartsOf"/>); a bare one where it left neither.
    /// </summary>
    /// <param name="left">What the work left made, as a clause; none where null.</param>
    /// <param name="undone">What the work left undone, as a clause; none where null.</param>
    /// <param name="token">The caller's token that stopped the work.</param>
    public static OperationCanceledException Raised(string? left, string? undone, CancellationToken token)
        => left is null && undone is null ? new OperationCanceledException(token) : new StoppedLeavingException(left, undone, token, stop: null);

    /// <summary>
    /// <paramref name="words"/>, the words an end that <paramref name="stop"/> brought is said in - a command's, a run's, a
    /// turn's, a call's - with what the stop left after them where it says it left something (<see cref="Said"/>), as every
    /// end and what was met beside it are said (<see cref="KnownCauses.Then"/>); the words as they are where it is a stop
    /// that left nothing. The one saying of what a stop left, for the one reader of an end (<see cref="KnownCauses.MeaningAmong"/>,
    /// a command's through the session's <c>CommandSession.FailAsync</c>) and for every answer of a stop in words of its own - a side-task's turn, an agent's
    /// run, a tool's call, an engine's step - so what a stop left is never dropped with the stop.
    /// </summary>
    /// <param name="words">The end's own words.</param>
    /// <param name="stop">The stop, as it was caught.</param>
    public static string Told(string words, Exception stop) => Told(words, SaidOf(stop));

    /// <summary>
    /// What a stop that left something says it left (<see cref="Said"/>), read among what <paramref name="raised"/> came
    /// from (<see cref="LeftAmong"/>): <paramref name="raised"/> itself where it is such a stop, and one carried inside a
    /// refusal or a defect raised beside it - a failure met on the way out of the work the stop ended
    /// (<see cref="KnownCauses.BesideFailure"/>, <see cref="KnownCauses.Beside"/>) - each such stop's, joined; null where
    /// none left anything: the one reading of it for an answer that carries it on apart from the stop
    /// (<see cref="Told(string, string?)"/>).
    /// </summary>
    /// <param name="raised">The stop, or the end raised with one inside it, as it was caught.</param>
    public static string? SaidOf(Exception raised)
    {
        ArgumentNullException.ThrowIfNull(raised);

        return LeftAmong(raised, one => one is StoppedLeavingException stop ? (true, stop.Said) : (false, null));
    }

    /// <summary>
    /// What work that raised <paramref name="raised"/> left, as one clause, read among what it came from: each failure's
    /// causes in the order it holds them - an ending before what was met beside it, so the innermost's is said first - each
    /// once; of each that <paramref name="said"/> answers says what was left, its clause (none where it left nothing), kept
    /// in that order and joined once (<see cref="Leftovers"/>), nothing below it read, for it says it of all
    /// within it. Null where none says anything was left. The one reading of a leftover in a cause tree: what a stop left
    /// (<see cref="SaidOf"/>), and every temporary a put left (<see cref="FileSystem.TemporaryBeside.Left"/>).
    /// </summary>
    /// <param name="raised">What the work raised.</param>
    /// <param name="said">Whether one failure says what was left, and what, as a clause.</param>
    internal static string? LeftAmong(Exception raised, Func<Exception, (bool Says, string? Clause)> said)
    {
        ArgumentNullException.ThrowIfNull(raised);
        ArgumentNullException.ThrowIfNull(said);

        var left = new Leftovers();
        var met = new HashSet<Exception>(ReferenceEqualityComparer.Instance);
        var waiting = new Stack<Exception>();
        waiting.Push(raised);

        while (waiting.TryPop(out var one))
        {
            if (!met.Add(one))
            {
                continue;
            }

            if (said(one) is (true, var clause))
            {
                left.Add(clause);
                continue;
            }

            if (one is AggregateException several)
            {
                for (var at = several.InnerExceptions.Count - 1; at >= 0; at--)
                {
                    waiting.Push(several.InnerExceptions[at]);
                }
            }
            else if (one.InnerException is { } inner)
            {
                waiting.Push(inner);
            }
        }

        return left.Said;
    }

    /// <summary>
    /// <see cref="Told(string, Exception)"/> of what a stop said it left (<see cref="Said"/>), kept apart from the stop - a
    /// step's answer that carries it to where the step's end is said; the words as they are where <paramref name="said"/> is
    /// <see langword="null"/>.
    /// </summary>
    /// <param name="words">The end's own words.</param>
    /// <param name="said">What the stop said it left; <see langword="null"/> where it left nothing.</param>
    public static string Told(string words, string? said)
    {
        ArgumentNullException.ThrowIfNull(words);

        return said is null ? words : KnownCauses.Then(words, said);
    }

    /// <summary>
    /// Whether <paramref name="words"/> say <paramref name="said"/>, what a stop left, after their own as
    /// <see cref="Told(string, string?)"/> says it - the one reading of whether an end's words carry what a stop left.
    /// </summary>
    /// <param name="words">The end's words; <see langword="null"/> where it says none, which says nothing.</param>
    /// <param name="said">What the stop said it left.</param>
    public static bool Tells(string? words, string said)
    {
        ArgumentNullException.ThrowIfNull(said);

        return words?.EndsWith(KnownCauses.ThenMet(said), StringComparison.Ordinal) == true;
    }

    /// <summary>
    /// <paramref name="words"/> without <paramref name="said"/>, what a stop left, which they say after their own as
    /// <see cref="Told(string, string?)"/> says it: the end's own words alone, as the sentence they were said in. The words
    /// as they are where the stop left nothing, or they say it not (<see cref="Tells"/>). The one taking apart of the two,
    /// for an end said again once its leftover was said already.
    /// </summary>
    /// <param name="words">The end's words.</param>
    /// <param name="said">What the stop said it left; <see langword="null"/> where it left nothing.</param>
    public static string Apart(string words, string? said)
    {
        ArgumentNullException.ThrowIfNull(words);

        return said is not null && Tells(words, said) ? words[..^KnownCauses.ThenMet(said).Length] : words;
    }

    /// <summary><paramref name="clause"/>, required to say something.</summary>
    private static string Required(string clause)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clause);

        return clause;
    }

    /// <summary>
    /// The two clauses as one, in order, either left out where it is <see langword="null"/>; null where both are: the one
    /// joining of what work left - for a stop, for a put a file failure ended, and for what the puts a refusal or a defect
    /// ended left, read off what each raised (<see cref="FileSystem.TemporaryBeside.Left"/>) - the temporary of a whole
    /// write, a file a held directory makes in place, a commit's copy's part, each where it could not be taken back.
    /// </summary>
    /// <remarks>The text it makes is counted (<see cref="Work.Text"/>), so a fold of many through it shows as the work it is.</remarks>
    internal static string? Joined(string? first, string? then)
        => first is null ? then : then is null ? first : Work.Text(ReportText.Clauses([first, then]));

    /// <summary>
    /// The clauses as one, in order, as <see cref="Joined(string?, string?)"/> joins two; null where there are none: made
    /// once, in work linear in what it says, however many are joined - the text made counted (<see cref="Work.Text"/>), so
    /// a join made again for each clause, a fold, shows as the work it is.
    /// </summary>
    /// <param name="clauses">The clauses, in order.</param>
    internal static string? Joined(IReadOnlyCollection<string> clauses)
    {
        ArgumentNullException.ThrowIfNull(clauses);

        return clauses.Count == 0 ? null : Work.Text(ReportText.Clauses(clauses));
    }

    /// <summary>
    /// What several stops left, gathered as each came, to be said as one clause (<see cref="Said"/>): the one keeping of
    /// leftovers that gather - a cause tree's (<see cref="LeftAmong"/>), a walk's past the launches it went on from, a
    /// chat's turns and launches - each clause kept as it comes and joined once as it is said
    /// (<see cref="Joined(IReadOnlyCollection{string})"/>), in work linear in what is said however many gather, never a
    /// fold that makes the text again for each.
    /// </summary>
    internal sealed class Leftovers
    {
        private readonly List<string> _clauses = [];

        /// <summary>What was gathered, as one clause, in the order it came; null where nothing was.</summary>
        public string? Said => Joined(_clauses);

        /// <summary>Keeps <paramref name="clause"/> after those kept before it; nothing where it is null, a stop that left nothing.</summary>
        /// <param name="clause">What one stop left, as a clause.</param>
        public void Add(string? clause)
        {
            if (clause is not null)
            {
                _clauses.Add(clause);
            }
        }
    }
}
