using DssHarness.Core.FileSystem;

namespace DssHarness.Core.Results;

/// <summary>
/// What a command decided. Commands return this rather than calling into the
/// console or Environment.Exit, so their behaviour is assertable in tests.
/// </summary>
/// <param name="ExitCode">Process exit code to report.</param>
/// <param name="Message">Single line summary, already phrased for a human.</param>
/// <param name="Details">Optional extra lines shown beneath the summary.</param>
public sealed record CommandOutcome(int ExitCode, string Message, IReadOnlyList<string>? Details = null)
{
    /// <summary>True when the command reported success.</summary>
    public bool Succeeded => ExitCode == HarnessExit.Success;

    /// <summary>
    /// The command's result, written to standard output unprefixed and before anything else: a
    /// listing, a detail block, a JSON document. Kept apart from <see cref="Details"/>, which are
    /// prefixed with the command's name, so another program can read a result without stripping it.
    /// </summary>
    public IReadOnlyList<string> Data { get; init; } = [];

    /// <summary>
    /// Whether a success leaves out its status line, because <see cref="Data"/> is the whole answer
    /// and one more line would be one more thing for a reader to strip. A failure is always reported.
    /// </summary>
    public bool Quiet { get; init; }

    /// <summary>
    /// What the outcome knows beyond its code and its lines, attached where it is composed from the same locals that
    /// build its text, so the two cannot drift: the typed answer of a command, read by a use case's caller through
    /// <c>UseCaseResult&lt;T&gt;.From</c> rather than off the text; <see langword="null"/> where the outcome carries none.
    /// </summary>
    /// <remarks>
    /// Held as <see cref="object"/> because one record serves each command that has one; the use case that attaches it
    /// is the one that reads it back, by its own type.
    /// </remarks>
    public object? Facts { get; init; }

    /// <summary>
    /// Why the outcome ended as it did, where its exit code and its lines cannot say: a refusal a caller waits on rather than
    /// puts right (<see cref="OutcomeCauses.IsWaited"/>) - a lock another run holds, or files another program holds open, and
    /// nothing else in the way - set by each place that refuses so, which each cause lists.
    /// </summary>
    public OutcomeCause Cause { get; init; }

    /// <summary>
    /// Whether a question the harness asked git for itself failed and made this answer, nothing else
    /// (<see cref="HarnessException.GitFailed"/>, for an answer that is not raised): carried on by each answer composed from
    /// it and by the refusal made of it (<see cref="KnownCauses.RefusalOf"/>), so work that can be tried again asks this,
    /// never the code - not where this tool would not run that git, which no other try changes
    /// (<see cref="HarnessException.GitNotAsked"/>). Set by the maker of git's failure (<see cref="Git.GitFailure.Answer"/>) and from an end that says it.
    /// </summary>
    public bool GitFailed { get; internal init; }

    /// <summary>
    /// Whose launch, of another process, a git the work needs was not run for (<see cref="HarnessException.GitHeldBy"/>), for
    /// an answer that is not raised: carried on as <see cref="GitFailed"/> is. Null where another process has no part in it.
    /// </summary>
    public Git.LaunchHold? GitHeldBy { get; internal init; }

    /// <summary>
    /// The stop part way this answer was made from, where a place the walk could not see past made it: its code - the
    /// answer's own, read off it (<see cref="ExitCode"/>), the one source of it, so an answer given another code after it
    /// was made carries its stop at that code, never the one it was made with - the words of the end that stopped the work
    /// (<see cref="KnownCauses.PartWayOf.Why"/>) and the place - set by the one maker of such an answer alone
    /// (<see cref="KnownCauses.PartWayOf.Outcome"/>), so work composed of the answer says the end's own words beside the
    /// place (<see cref="KnownCauses.PartWay(CommandOutcome, int)"/>), never the place's alone, which would say a stop of
    /// another code - an interruption beside the place, say - in words that are not its own - and what a stop beside the
    /// place left (<see cref="StopLeft"/>). <see langword="null"/> where no place stopped the work.
    /// </summary>
    /// <exception cref="ArgumentException">Set to a stop no place made.</exception>
    internal KnownCauses.PartWayOf? StoppedPartWay
    {
        get => _stopped is { } stop ? KnownCauses.PartWayOf.Carried(ExitCode, stop.Why, stop.Untold, stop.Left) : null;
        init => _stopped = value is null ? null : (value.Why, value.Untold ?? throw new ArgumentException("the stop part way an answer carries is one a place the walk could not see past made", nameof(value)), value.Left);
    }

    /// <summary>
    /// The stop part way (<see cref="StoppedPartWay"/>) as the answer keeps it: its words, its place and what a stop beside
    /// the place left, never the code its maker gave it, which is the answer's own - so two answers of one code carrying one
    /// stop are equal, however each came by its code, and two whose stops left different things are not.
    /// </summary>
    private readonly (string Why, UntoldPathException Untold, string? Left)? _stopped;

    /// <summary>
    /// What a stop beside the place that stopped the work part way left (<see cref="KnownCauses.PartWayOf.Left"/>), carried
    /// on with the place by each answer composed from one, as a typed part beside it and never only in the answer's words:
    /// so an end that replaces those words - an engine's step a stop drained, or its time limit stopped, that answered in
    /// the stop's own code (<see cref="HarnessExit.Cancelled"/>) - says it after its own (<c>FlowStepResult.StopLeft</c>);
    /// an answer in words of its own, whatever its code, says it in them, once, for the stop's words its maker gave it say
    /// it. <see langword="null"/> where no place stopped the work, or no stop beside it left anything.
    /// </summary>
    public string? StopLeft => _stopped?.Left;

    /// <summary>
    /// The place the walk could not see past (<see cref="UntoldPathException"/>) that stopped the work part way, where one
    /// did - a worktree's removal, an agent's deletion, any step that ends 13 for it: the place of the stop the answer was
    /// made from (<see cref="StoppedPartWay"/>), which the one maker of such an answer sets from the stop that made its code
    /// - an untold place, or an end raised that names one (<see cref="HarnessException.Untold"/>), read by
    /// <see cref="KnownCauses.Meaning"/> - so the code and the place never disagree, and carried on by each answer composed
    /// from one, so whoever composes the work into work of its own hands the place to the owner its rule names -
    /// <see cref="KnownCauses.PartWay(CommandOutcome, int)"/> for work stopped part way, <see cref="KnownCauses.AfterTheEnd"/>
    /// for work that ended first, raised in the answer's own words where nothing answers (<see cref="RaiseUntold"/>) - never reading the message alone,
    /// whose code a caller that composes it would lose. <see langword="null"/> where none was met.
    /// </summary>
    public UntoldPathException? Untold => _stopped?.Untold;

    /// <summary>
    /// Raises this answer where a place the walk could not see past stopped the work it answers (<see cref="Untold"/>), for
    /// work that composes it and cannot answer it in an answer of its own: in its own words - what the work did not do, the
    /// place, and how to finish it - its code and its place carried on (<see cref="KnownCauses.RefusalOf"/>), never the bare
    /// place. Nothing where no place stopped it.
    /// </summary>
    /// <exception cref="HarnessException">A place stopped the work: this answer, its place carried on.</exception>
    public void RaiseUntold()
    {
        if (Untold is not null)
        {
            throw KnownCauses.RefusalOf(this, Message);
        }
    }

    /// <summary>A successful outcome.</summary>
    public static CommandOutcome Ok(string message, IReadOnlyList<string>? details = null)
        => new(HarnessExit.Success, message, details);

    /// <summary>A usage error: the arguments do not make a request that can be done, and nothing was looked at.</summary>
    public static CommandOutcome Usage(string message, IReadOnlyList<string>? details = null)
        => new(HarnessExit.UsageError, message, details);

    /// <summary>A refusal: a precondition was not met, nothing was changed.</summary>
    public static CommandOutcome Refused(string message, IReadOnlyList<string>? details = null)
        => new(HarnessExit.Refused, message, details);

    /// <summary>A failure with an explicit exit code.</summary>
    public static CommandOutcome Failed(int exitCode, string message, IReadOnlyList<string>? details = null)
        => new(exitCode, message, details);
}
