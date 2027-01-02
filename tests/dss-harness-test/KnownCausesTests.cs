using DssHarness.Core.Configuration;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;

namespace DssHarness.Tests;

/// <summary>
/// What an exception that ends a command means, in the one place that owns the answer - so every front end, the command
/// line today and a later one, ends the same failure the same way.
/// </summary>
public sealed class KnownCausesTests
{
    /// <summary>
    /// A failure the service already decided on means its own exit code, and is not a defect in this tool: the line it
    /// ends on is the service's own message.
    /// </summary>
    [Fact]
    public void AFailureTheServiceDecidedOn_MeansItsOwnExitCode()
        => AssertMeaning(new HarnessException(HarnessExit.Refused, "nothing was changed"), HarnessExit.Refused, "nothing was changed", defect: false);

    /// <summary>A configuration that cannot be read means the configuration's code, whatever was wrong with it.</summary>
    [Fact]
    public void AConfigurationThatCannotBeRead_MeansTheConfigurationCode()
        => AssertMeaning(new ConfigException("an unknown key"), HarnessExit.ConfigInvalid, "an unknown key", defect: false);

    /// <summary>
    /// A program that would not start means the tool is missing, by the cause the leg executor knows too: the same
    /// missing program means the same thing whether it stopped a command or a leg.
    /// </summary>
    [Fact]
    public void AProgramThatWouldNotStart_MeansTheToolIsMissing()
        => AssertMeaning(new ProgramStartException("cmake", "not found"), HarnessExit.ToolMissing, "not found", defect: false);

    /// <summary>
    /// An interruption means no failure code: nothing ran to completion, and a caller reading a failure code would
    /// report a red verdict for an interrupted run.
    /// </summary>
    [Fact]
    public void AnInterruption_MeansNoFailureCode()
        => AssertMeaning(Stopped(), HarnessExit.Cancelled, "Interrupted before completion.", defect: false);

    /// <summary>
    /// The system's abort of a call - raised by the runtime as a cancellation on no token, or on a token that stands, as it
    /// raises Windows' ERROR_OPERATION_ABORTED and the other systems' ECANCELED - is no stop anyone gave: it ends a command
    /// as any failure the tool did not answer does, its words said, and never as interrupted, which would tell a person
    /// they stopped what they never stopped.
    /// </summary>
    [Fact]
    public void TheSystemsAbortOfACall_RaisedOnATokenNotCancelled_IsNoInterruption_ButAFailureInItsWords()
    {
        using var standing = new CancellationTokenSource();

        var aborted = new OperationCanceledException();

        AssertMeaning(aborted, HarnessExit.FileFailed, aborted.Message, defect: false);
        AssertMeaning(new OperationCanceledException("the system ended the read", standing.Token), HarnessExit.FileFailed, "the system ended the read", defect: false);
    }

    /// <summary>
    /// A cancellation is a stop only where its own token is cancelled, which every stop raised carries - a run's stopped
    /// child and a count's step past its most among them - and the system's abort, on a token that stands or on none,
    /// never does; nothing but a cancellation is a stop.
    /// </summary>
    [Fact]
    public void ACancellation_IsAStop_OnlyWhereItsOwnTokenIsCancelled()
    {
        using var standing = new CancellationTokenSource();
        using var given = new CancellationTokenSource();
        given.Cancel();

        bool[] read =
            [
                KnownCauses.Stop(new OperationCanceledException(given.Token)),
                KnownCauses.Stop(new ProcessStoppedException("its container could not be ended", given.Token)),
                KnownCauses.Stop(new DssHarness.Core.WorkPastMostException(3)),
                KnownCauses.Stop(new OperationCanceledException()),
                KnownCauses.Stop(new TaskCanceledException("the system ended the write", null, standing.Token)),
                KnownCauses.Stop(new IOException("the system ended the read")),
                KnownCauses.Stop(new HarnessException(HarnessExit.Cancelled, "Interrupted before completion.")),
            ];

        Assert.Equal([true, true, true, false, false, false, false], read);
        Assert.Throws<ArgumentNullException>(() => KnownCauses.Stop(null!));
    }

    /// <summary>
    /// A stop that could not take away what it had made on its way out is the stop it is - a cancellation, of the caller's
    /// token, no file failure - and means the interruption, what it left said after it in the one sentence of an end and
    /// what was met beside it; nothing else of the stop says it. Red where the meaning drops what it left, or the stop
    /// is raised as anything but one (KnownCauses.Meaning, StoppedLeavingException).
    /// </summary>
    [Fact]
    public void AStopThatLeftSomethingBehind_MeansTheInterruption_AndSaysWhatItLeft()
    {
        using var stop = new CancellationTokenSource();
        stop.Cancel();
        var stopped = new OperationCanceledException(stop.Token);
        var leaving = new StoppedLeavingException("'x.tmp', the temporary copy made for 'x', could not be removed: it is held", stop.Token, stopped);

        AssertMeaning(
            leaving,
            HarnessExit.Cancelled,
            "Interrupted before completion. Then, met beside it: 'x.tmp', the temporary copy made for 'x', could not be removed: it is held.",
            defect: false);
        Assert.Equal(stop.Token, leaving.CancellationToken);
        Assert.Same(stopped, leaving.InnerException);
        Assert.Equal("The work was stopped, and 'x.tmp', the temporary copy made for 'x', could not be removed: it is held.", leaving.Message);
        Assert.False(KnownCauses.FileFailure(leaving));
        Assert.Throws<ArgumentException>(() => new StoppedLeavingException(" ", stop.Token));
    }

    /// <summary>
    /// A stop that came from another such stop keeps all it said: a put the stop left undone, and each thing a stop left
    /// on its way out - a whole write's inside another's - said after it, in order, by the one place an end becomes an exit
    /// code and by the stop's own words; what it left made (Left) is never mixed with what it left undone (Undone), which a
    /// reader of part-copies left would count. Red where a stop carried on drops the left or the undone of the one it came
    /// from, or the meaning says only what was left (StoppedLeavingException, KnownCauses.Meaning).
    /// </summary>
    [Fact]
    public void AStopCarriedOnFromAnother_KeepsEverythingItSaid_UndoneThenLeft()
    {
        using var stop = new CancellationTokenSource();
        stop.Cancel();
        var undone = StoppedLeavingException.LeftUndone("nothing was put at 'x', which stands as it stood: the stop came as the put waited to try again - another program holds 'x'", stop.Token);
        var inner = new StoppedLeavingException("'x.tmp-1', the temporary copy made for 'x', could not be removed: it is held", stop.Token, undone);
        var outer = new StoppedLeavingException("'y.tmp-2', the temporary copy made for 'y', could not be removed: it is held", stop.Token, inner);
        const string Said = "nothing was put at 'x', which stands as it stood: the stop came as the put waited to try again - another program holds 'x'; "
            + "and 'x.tmp-1', the temporary copy made for 'x', could not be removed: it is held; "
            + "and 'y.tmp-2', the temporary copy made for 'y', could not be removed: it is held";

        AssertMeaning(outer, HarnessExit.Cancelled, $"Interrupted before completion. Then, met beside it: {Said}.", defect: false);
        Assert.Equal(
            ((string?)null, "'x.tmp-1', the temporary copy made for 'x', could not be removed: it is held; and 'y.tmp-2', the temporary copy made for 'y', could not be removed: it is held", undone.Undone, Said, $"The work was stopped, and {Said}.", stop.Token),
            (undone.Left, outer.Left, outer.Undone, outer.Said, outer.Message, outer.CancellationToken));
        Assert.Equal(
            "The work was stopped, and nothing was put at 'x', which stands as it stood: the stop came as the put waited to try again - another program holds 'x'.",
            undone.Message);
        Assert.Throws<ArgumentException>(() => StoppedLeavingException.LeftUndone(" ", stop.Token));
    }

    /// <summary>
    /// What a stop left is read wherever it stands among what was raised - the stop itself, or one carried inside a refusal
    /// or a defect raised beside it as the work it ended met a failure or a place on its way out, each stop's once, the
    /// first's first - so an answer that says it after its own words never drops it for the shape it came in; a stop that
    /// left nothing, and an end that carries no stop, say nothing. Red where it reads only a stop raised alone
    /// (StoppedLeavingException.SaidOf, StoppedLeavingException.LeftAmong).
    /// </summary>
    [Fact]
    public void AStopCarriedInsideAnEndRaisedBesideIt_SaysWhatItLeft_AsAStopRaisedAloneDoes()
    {
        using var stop = new CancellationTokenSource();
        stop.Cancel();
        const string Left = "'x.tmp', the temporary copy made for 'x', could not be removed: it is held";
        const string Other = "'y.tmp', the temporary copy made for 'y', could not be removed: it is held";
        var leaving = new StoppedLeavingException(Left, stop.Token, new OperationCanceledException(stop.Token));
        var refused = new HarnessException(HarnessExit.CommandFailed, "the copy could not be taken away");
        var untold = new UntoldPathException("/tree/locked/x", "/tree/locked", "is a directory this process may not look in");

        Assert.Equal<string?>(
            [Left, Left, Left, Left, $"{Left}; and {Other}", null, null],
            new[]
            {
                leaving,
                KnownCauses.BesideFailure(leaving, refused),
                KnownCauses.BesideFailure(leaving, new InvalidOperationException("it broke")),
                KnownCauses.Beside(KnownCauses.BesideFailure(leaving, refused), untold),
                new AggregateException(leaving, new StoppedLeavingException(Other, stop.Token)),
                new OperationCanceledException(stop.Token),
                refused,
            }.Select(StoppedLeavingException.SaidOf));
        Assert.Equal($"the step was stopped. Then, met beside it: {Left}.", StoppedLeavingException.Told("the step was stopped", KnownCauses.BesideFailure(leaving, refused)));
    }

    /// <summary>
    /// What the stops raised together left is read in work linear in what it says, however many there are: their clauses
    /// joined once, each character of the text made counted as it is made. Red where the clauses are joined by a fold that
    /// makes the text again for each (StoppedLeavingException.LeftAmong, StoppedLeavingException.Joined).
    /// </summary>
    [Fact]
    public void WhatManyStopsRaisedTogetherLeft_IsReadInWorkLinearInWhatItSays()
    {
        const int Size = 16;
        using var stop = new CancellationTokenSource();
        stop.Cancel();
        static string Left(int at) => $"'c{at:D4}.part-1', the temporary copy made for 'c{at:D4}', could not be removed: it is held";
        var raised = new Dictionary<int, AggregateException>();

        foreach (var size in new[] { Size, 2 * Size, 3 * Size })
        {
            raised[size] = new AggregateException(Enumerable.Range(0, size).Select(at => new StoppedLeavingException(Left(at), stop.Token)));
        }

        LinearWork.Holds(
            size => () => Assert.Equal(string.Join("; and ", Enumerable.Range(0, size).Select(Left)), StoppedLeavingException.SaidOf(raised[size])),
            Size,
            "what many stops raised together left, read");
    }

    /// <summary>
    /// What many stops left, gathered one by one - as a chat gathers its turns' and launches', and a walk the launches' it
    /// went on past - is said in work linear in what it says, in the order it came, a stop that left nothing adding
    /// nothing: each clause kept as it came, the text made once as it is said. Red where the gathering makes the text
    /// again for each clause (StoppedLeavingException.Leftovers).
    /// </summary>
    [Fact]
    public void WhatManyStopsLeftGatheredOneByOne_IsSaidInWorkLinearInWhatItSays()
    {
        const int Size = 16;
        static string Left(int at) => $"'c{at:D4}.part-1', the temporary copy made for 'c{at:D4}', could not be removed: it is held";

        Assert.Null(new StoppedLeavingException.Leftovers().Said);
        LinearWork.Holds(
            size => () =>
            {
                var gathered = new StoppedLeavingException.Leftovers();

                for (var at = 0; at < size; at++)
                {
                    gathered.Add(Left(at));
                    gathered.Add(null);
                }

                Assert.Equal(string.Join("; and ", Enumerable.Range(0, size).Select(Left)), gathered.Said);
            },
            Size,
            "what many stops left, gathered one by one, said");
    }

    /// <summary>
    /// An end raised beside another - a failure, or a place the walk could not see past, met on the way out of work something
    /// else was ending - is read back to the two it was raised from, whichever type the two were raised together as: a
    /// defect's, a refusal's and a place's alike; an end raised alone is none, a place's refusal and three failures raised
    /// together among them. Red where an end raised beside another is not kept with what was met (KnownCauses.KeptBeside,
    /// KnownCauses.Beside, KnownCauses.BesideFailure).
    /// </summary>
    [Fact]
    public void AnEndRaisedBesideAnother_IsReadBackToTheTwo_AndAnEndRaisedAloneIsNot()
    {
        var stopped = new OperationCanceledException();
        var refused = new HarnessException(HarnessExit.CommandFailed, "the copy could not be taken away");
        var broke = new InvalidOperationException("it broke");
        var untold = new UntoldPathException("/tree/locked/x", "/tree/locked", "is a directory this process may not look in");

        Assert.Equal<KnownCauses.EndBeside?>(
            [
                new KnownCauses.EndBeside(stopped, refused),
                new KnownCauses.EndBeside(broke, refused),
                new KnownCauses.EndBeside(stopped, broke),
                new KnownCauses.EndBeside(stopped, untold),
                new KnownCauses.EndBeside(broke, untold),
                new KnownCauses.EndBeside(refused, untold),
                null,
                null,
                null,
                null,
            ],
            new Exception[]
            {
                KnownCauses.BesideFailure(stopped, refused),
                KnownCauses.BesideFailure(broke, refused),
                KnownCauses.BesideFailure(stopped, broke),
                KnownCauses.BesideFailure(stopped, untold),
                KnownCauses.Beside(broke, untold),
                KnownCauses.Beside(refused, untold),
                refused,
                stopped,
                KnownCauses.Refusal(untold),
                new AggregateException(stopped, refused, broke),
            }.Select(KnownCauses.KeptBeside));
    }

    /// <summary>
    /// One failure no place made met twice - the same code and words, as a look at a run meets the very failure its read
    /// raised, or a session's last record the full disk that ended it - is raised once, as it came first, a refusal and a
    /// file's failure alike; one of other words, or another code, is raised beside it, both said. Red where a
    /// failure met again is raised beside itself (KnownCauses.BesideFailure).
    /// </summary>
    [Fact]
    public void ARefusalMetAgain_IsRaisedOnce_AndAnotherBesideIt()
    {
        var first = new HarnessException(HarnessExit.Refused, "'agent.json' does not read. Nothing was changed.");
        var again = new HarnessException(HarnessExit.Refused, "'agent.json' does not read. Nothing was changed.");
        var other = new HarnessException(HarnessExit.FileFailed, "'agent.json' does not read. Nothing was changed.");

        var full = new IOException("There is not enough space on the disk.");

        Assert.Same(first, KnownCauses.BesideFailure(first, again));
        Assert.Same(full, KnownCauses.BesideFailure(full, new IOException(full.Message)));
        Assert.Equal(
            "There is not enough space on the disk. Then, met beside it: The pipe has been ended.",
            KnownCauses.BesideFailure(full, new IOException("The pipe has been ended."))!.Message);
        Assert.Equal(
            "'agent.json' does not read. Nothing was changed. Then, met beside it: 'agent.json' does not read. Nothing was changed.",
            KnownCauses.BesideFailure(first, other)!.Message);
    }

    /// <summary>
    /// What an end says apart from the stop it came with is what was met beside the stop on the way out - a refusal, a
    /// place's refusal, a defect, each in what it means, the first met first, never the stop's words again - nothing where it
    /// is the stop alone, and the whole of what it means where it carries no stop: an end that replaces stopped work's
    /// answer says it after its own words and says the stop once - a stop met beside it saying nothing more, and one met
    /// beside it with a failure of its own saying the failure; and an end that is no stop, raised with a stop met beside it,
    /// what it means, then what that stop says apart from itself. Red where the stop's own words, or what it left, are said
    /// again, or a failure met beside it is dropped (KnownCauses.ApartFromTheStop).
    /// </summary>
    [Fact]
    public void WhatAnEndSaysApartFromTheStopItCameWith_IsWhatWasMetBesideIt_NeverTheStopAgain()
    {
        using var stop = new CancellationTokenSource();
        stop.Cancel();
        var leaving = new StoppedLeavingException("'x.tmp', the temporary copy made for 'x', could not be removed: it is held", stop.Token, new OperationCanceledException(stop.Token));
        var refused = new HarnessException(HarnessExit.CommandFailed, "the copy could not be taken away");
        var later = new HarnessException(HarnessExit.CommandFailed, "the lock could not be let go");
        var untold = new UntoldPathException("/tree/locked/x", "/tree/locked", "is a directory this process may not look in");

        Assert.Equal<string?>(
            [
                null,
                null,
                "the copy could not be taken away",
                "the copy could not be taken away. Then, met beside it: the lock could not be let go.",
                MetBesideLocked[" Then, met beside it: ".Length..],
                "Unexpected InvalidOperationException: it broke.",
                null,
                "the lock could not be let go",
                "the copy could not be taken away",
                "the copy could not be taken away. Then, met beside it: the lock could not be let go.",
                "the copy could not be taken away",
                "the copy could not be taken away. Then, met beside it: the lock could not be let go.",
                "Unexpected InvalidOperationException: it broke.",
            ],
            new[]
            {
                new OperationCanceledException(stop.Token),
                leaving,
                KnownCauses.BesideFailure(leaving, refused),
                KnownCauses.BesideFailure(KnownCauses.BesideFailure(leaving, refused), later),
                KnownCauses.Beside(leaving, untold),
                KnownCauses.BesideFailure(leaving, new InvalidOperationException("it broke")),
                KnownCauses.BesideFailure(leaving, new OperationCanceledException(stop.Token)),
                KnownCauses.BesideFailure(leaving, KnownCauses.BesideFailure(new OperationCanceledException(stop.Token), later)),
                refused,
                KnownCauses.BesideFailure(refused, later),
                KnownCauses.BesideFailure(refused, leaving),
                KnownCauses.BesideFailure(refused, KnownCauses.BesideFailure(leaving, later)),
                KnownCauses.BesideFailure(new InvalidOperationException("it broke"), leaving),
            }.Select(KnownCauses.ApartFromTheStop));
    }

    /// <summary>
    /// What several raised together say says each once: a failure met again on the way out - the same exception kept beside
    /// a second end, or another of the same words, as a full disk meets every write after the first - and a place met again
    /// in the same words are said where each was first met alone, never again; two failures in two words, and two places
    /// that are two, are each said. Red where the one reader of several raised together reads a part as often as it was
    /// kept, or a failure as often as it was raised (KnownCauses.EachKept).
    /// </summary>
    [Fact]
    public void WhatSeveralRaisedTogetherSay_SaysEachFailureOnce()
    {
        const string Full = "There is not enough space on the disk.";
        const string Held = "The process cannot access the file because it is being used by another process.";
        var full = new IOException(Full);
        var held = new IOException(Held);
        var untold = new UntoldPathException("/tree/locked/x", "/tree/locked", "is a directory this process may not look in");
        var again = new UntoldPathException("/tree/locked/x", "/tree/locked", "is a directory this process may not look in");
        var other = new UntoldPathException("/tree/locked/y", "/tree/locked", "is a directory this process may not look in");

        Assert.Equal(
            [
                $"{Full} Then, met beside it: {Held}",
                $"{Full} Then, met beside it: {Held}",
                $"{Full} Then, met beside it: {Held} Then, met beside it: the agent's key was refused.",
                $"{Full} Then, met beside it: {KnownCauses.Refusal(untold).Message}",
                $"{Full} Then, met beside it: {KnownCauses.Refusal(untold).Message} Then, met beside it: {KnownCauses.Refusal(other).Message}",
            ],
            new[]
            {
                KnownCauses.BesideFailure(KnownCauses.BesideFailure(full, held), held),
                KnownCauses.BesideFailure(KnownCauses.BesideFailure(full, held), new IOException(Held)),
                KnownCauses.BesideFailure(KnownCauses.BesideFailure(KnownCauses.BesideFailure(full, held), new IOException(Held)), new HarnessException(HarnessExit.Refused, "the agent's key was refused")),
                KnownCauses.BesideFailure(KnownCauses.BesideFailure(full, untold), again),
                KnownCauses.BesideFailure(KnownCauses.BesideFailure(full, untold), other),
            }.Select(raised => KnownCauses.MeaningAmong(raised).Message));

        // A defect kept beside a second end is read once, as the same exception.
        var broke = new InvalidOperationException("it broke");
        Assert.Equal<Exception>([full, broke], KnownCauses.EachKept(KnownCauses.BesideFailure(KnownCauses.BesideFailure(full, broke), broke)));
    }

    /// <summary>
    /// A stop's words are said with what was met beside the stop after them - a full disk's failure in its own words, never a
    /// defect's - and as they are where the stop met nothing; what the stop left is none of them, for its one saying says it
    /// after; and no end that is no stop is said in a stop's words. Red where a failure met beside a stop is dropped, or the
    /// stop's leftover said in its words (KnownCauses.StopWords).
    /// </summary>
    [Fact]
    public void AStopsWords_SayWhatWasMetBesideTheStop_AfterThem_AndNothingWhereItMetNothing()
    {
        using var stop = new CancellationTokenSource();
        stop.Cancel();
        const string Left = "'x.tmp', the temporary copy made for 'x', could not be removed: it is held";
        var stopped = new OperationCanceledException(stop.Token);
        var leaving = new StoppedLeavingException(Left, stop.Token, new OperationCanceledException(stop.Token));
        var full = new IOException("There is not enough space on the disk.");

        Assert.Equal(
            [
                "the command was stopped",
                "the command was stopped",
                "the command was stopped. Then, met beside it: There is not enough space on the disk.",
                "the command was stopped. Then, met beside it: There is not enough space on the disk.",
            ],
            new Exception[] { stopped, leaving, KnownCauses.BesideFailure(stopped, full), KnownCauses.BesideFailure(leaving, full) }
                .Select(each => KnownCauses.StopWords("the command was stopped", each)));
        Assert.Equal(
            $"the command was stopped. Then, met beside it: There is not enough space on the disk. Then, met beside it: {Left}.",
            StoppedLeavingException.Told(KnownCauses.StopWords("the command was stopped", KnownCauses.BesideFailure(leaving, full)), KnownCauses.BesideFailure(leaving, full)));
        Assert.Equal(
            "Only a stop is said in a stop's words; this is none: There is not enough space on the disk. (Parameter 'stopped')",
            Assert.Throws<ArgumentException>(() => KnownCauses.StopWords("the command was stopped", full)).Message);
    }

    /// <summary>
    /// A stop said in other words - the words of the work it ended, made of what it means - is read through them as the
    /// stop it is: what it says apart from the stop is what was met beside it said in those words, nothing where it is the
    /// stop alone, and what it left is read once, by the one walk, never again in the words made of its meaning; one beside
    /// a stop of its own is read so too, a refusal said in other words is what it means, whole, and a stop raised beside a
    /// failure no place made, said in other words as such a failure, is read through them as a stop. Red where a stop said in
    /// other words is read as a refusal of its own, its own words and what it left said again (KnownCauses.ApartFromTheStop,
    /// KnownCauses.InOtherWords, KnownCauses.UnplacedInOtherWords).
    /// </summary>
    [Fact]
    public void AStopSaidInOtherWords_IsReadThroughThem_WhatItLeftSaidOnce()
    {
        using var stop = new CancellationTokenSource();
        stop.Cancel();
        const string Left = "'x.tmp', the temporary copy made for 'x', could not be removed: it is held";
        var leaving = new StoppedLeavingException(Left, stop.Token, new OperationCanceledException(stop.Token));
        var refused = new HarnessException(HarnessExit.CommandFailed, "the copy could not be taken away");
        var untold = new UntoldPathException("/tree/locked/x", "/tree/locked", "is a directory this process may not look in");
        Func<string, string> words = static meant => $"the legs could not finish: {meant}";
        var placed = KnownCauses.InOtherWords(KnownCauses.Beside(leaving, untold), words);

        Assert.Equal<string?>(
            [
                words(MetBesideLocked[" Then, met beside it: ".Length..]),
                null,
                $"the copy could not be taken away. Then, met beside it: {words(MetBesideLocked[" Then, met beside it: ".Length..])}",
                words("the copy could not be taken away"),
                words("the copy could not be taken away."),
            ],
            new[]
            {
                placed,
                KnownCauses.InOtherWords(leaving, words),
                KnownCauses.BesideFailure(KnownCauses.BesideFailure(leaving, refused), placed),
                KnownCauses.InOtherWords(refused, words),
                KnownCauses.UnplacedInOtherWords(KnownCauses.BesideFailure(leaving, refused), words),
            }.Select(KnownCauses.ApartFromTheStop));

        Assert.Equal(Left, StoppedLeavingException.SaidOf(placed));
    }

    /// <summary>
    /// Whether an end is a stop is answered once, by the end it began as, whatever shape it was raised in: a stop raised,
    /// kept beside a failure, kept again beside a place letting more go met, and that said in other words are each a stop;
    /// a failure, one kept beside a stop met on its way out, and one said in other words are none. And what a stop so kept
    /// and so said says apart from itself is read through that one answer: what was met beside it, in the order met, said
    /// in those words. Red where a reader asks it its own way, past no words an end was said in (KnownCauses.Stopped,
    /// KnownCauses.FirstEnd, KnownCauses.ApartFromTheStop).
    /// </summary>
    [Fact]
    public void WhetherAnEndIsAStop_IsOneAnswer_WhateverShapeItWasRaisedIn()
    {
        using var stop = new CancellationTokenSource();
        stop.Cancel();
        var stopped = new OperationCanceledException(stop.Token);
        var refused = new HarnessException(HarnessExit.CommandFailed, "the copy could not be taken away");
        var untold = new UntoldPathException("/tree/locked/x", "/tree/locked", "is a directory this process may not look in");
        Func<string, string> words = static meant => $"the legs could not finish: {meant}";
        var keptTwice = KnownCauses.BesideFailure(KnownCauses.BesideFailure(stopped, refused), untold);
        var worded = KnownCauses.InOtherWords(keptTwice, words);

        Assert.Equal(
            [true, true, true, true, false, false, false],
            new[]
            {
                stopped,
                KnownCauses.BesideFailure(stopped, refused),
                keptTwice,
                worded,
                refused,
                KnownCauses.BesideFailure(refused, stopped),
                KnownCauses.InOtherWords(refused, words),
            }.Select(KnownCauses.Stopped));
        Assert.Equal(words($"the copy could not be taken away.{MetBesideLocked}"), KnownCauses.ApartFromTheStop(worded));
    }

    /// <summary>
    /// Anything else is a defect in this tool, not a failure of the thing asked about, said with the tool's own code so
    /// it never collides with a command's contract.
    /// </summary>
    [Fact]
    public void AnythingElse_IsADefectOfThisTool()
        => AssertMeaning(new InvalidOperationException("boom"), HarnessExit.InternalError, "Unexpected InvalidOperationException: boom.", defect: true);

    /// <summary>
    /// A path whose destination the walk could not tell, past a place it could not see past, refuses the command naming
    /// that place - the harness could not run there, which is neither what was asked about failing nor a defect - and
    /// says that nothing was done through it.
    /// </summary>
    [Fact]
    public void APathWhoseDestinationCannotBeTold_RefusesNamingThePlace_NeverADefect()
        => AssertMeaning(
            new UntoldPathException("/tree/locked/x", "/tree/locked", "is a directory this process may not look in"),
            HarnessExit.Refused,
            "Where '/tree/locked/x' leads cannot be told past '/tree/locked', which is a directory this process may not look in: a name past "
                + "it may be a link that leads anywhere, so nothing was done through that path; let this user look there, or use a path "
                + "that does not pass it.",
            defect: false);

    /// <summary>
    /// What ends the run where work that answers with a verdict raised it: a refusal whose code refuses the run, as it was
    /// raised; a path whose destination could not be told, as the refusal it comes to, keeping it as its cause; any other
    /// end what it means refuses the run - a configuration that does not load (12), a place held made once that was removed
    /// (13) - as that refusal, in its own words, keeping it as its cause; and nothing else - a failure, a refusal of one leg,
    /// a program that would not start, any other read that failed.
    /// </summary>
    [Fact]
    public void TheRefusalOfTheRun_IsARefusalOfIt_OrAnUntoldPath_OrWhatMeansOne_AndNothingElse()
    {
        var refusal = new HarnessException(HarnessExit.UsageError, "no such leg");
        var untold = new UntoldPathException("/tree/locked/x", "/tree/locked", "is a link this process may not read");

        Assert.Same(refusal, KnownCauses.RefusalOfTheRun(refusal));

        var raised = KnownCauses.RefusalOfTheRun(untold);

        Assert.NotNull(raised);
        Assert.Equal(HarnessExit.Refused, raised.ExitCode);
        Assert.Equal(KnownCauses.Refusal(untold).Message, raised.Message);
        Assert.Same(untold, raised.InnerException);
        Assert.Same(untold, raised.Untold);

        var config = new ConfigException("an unknown key");
        var removed = new PlaceRemovedException("/runs/r1/asks/s1", "/runs/r1/asks/s1/work", new DirectoryNotFoundException("gone"));
        Exception[] meaningOne = [config, removed];

        Assert.Equal(
            [(HarnessExit.ConfigInvalid, "an unknown key", (Exception?)config), (HarnessExit.Refused, removed.Message, removed)],
            meaningOne.Select(KnownCauses.RefusalOfTheRun).Select(refusal => (refusal!.ExitCode, refusal.Message, refusal.InnerException)));

        Assert.Null(KnownCauses.RefusalOfTheRun(new HarnessException(HarnessExit.CommandFailed, "it failed")));
        Assert.Null(KnownCauses.RefusalOfTheRun(new HarnessException(HarnessExit.HostUnavailable, "switched off")));
        Assert.Null(KnownCauses.RefusalOfTheRun(new ProgramStartException("cmake", "not found")));
        Assert.Null(KnownCauses.RefusalOfTheRun(new IOException("the disk would not say.")));
    }

    /// <summary>
    /// The refusal of the run an end a unit of work raised ends the run with is decided by the end it began as, never by the
    /// type it was raised together as with what was met (KnownCauses.RefusalBegun): a refusal kept beside a place is the
    /// whole, in the refusal's own code, each said; a bare place its refusal; a failure kept beside a place, and a refusal
    /// beside a defect, none. And the refusal among them (KnownCauses.RefusalAmong) is each part that refuses the run, read
    /// by what it is: the place's own refusal beside a failure - never the failure said again - and every place, in order,
    /// beside more than one. Red where either is read from the type the parts were raised together as.
    /// </summary>
    [Fact]
    public void TheRefusalAnEndBeganAs_EndsTheRunWhole_AndTheRefusalAmongIt_IsEachPartThatRefuses()
    {
        var untold = new UntoldPathException("/state/slots.json", "/state", "is a directory this process may not look in");
        var other = new UntoldPathException("/state/holds.json", "/state/holds", "is a link this process may not read");
        var config = new HarnessException(HarnessExit.ConfigInvalid, "the leg's runner names no program.");
        var failed = new HarnessException(HarnessExit.CommandFailed, "the leg's own end.");
        var refused = KnownCauses.BesideFailure(config, untold);

        Assert.Same(refused, KnownCauses.RefusalBegun(refused));
        Assert.Equal(KnownCauses.Refusal(untold).Message, KnownCauses.RefusalBegun(untold)!.Message);
        Assert.Null(KnownCauses.RefusalBegun(KnownCauses.BesideFailure(failed, untold)));
        Assert.Null(KnownCauses.RefusalBegun(KnownCauses.BesideFailure(config, new InvalidOperationException("the holds' record was disposed."))));

        var placed = KnownCauses.RefusalAmong(KnownCauses.BesideFailure(failed, untold));
        var both = KnownCauses.RefusalAmong(KnownCauses.Together([failed, untold, other]));

        Assert.Equal((HarnessExit.Refused, KnownCauses.Refusal(untold).Message), (placed!.ExitCode, placed.Message));
        Assert.Same(untold, placed.Untold);
        Assert.Equal(
            (HarnessExit.Refused, KnownCauses.Then(KnownCauses.Refusal(untold).Message, KnownCauses.Refusal(other).Message).TrimEnd('.') + "."),
            (both!.ExitCode, both.Message));
        Assert.Same(untold, both.Untold);
    }

    /// <summary>
    /// A failure met at what every run decides by - the run lock, a log directory's owner, through their one maker - ends
    /// the run as it was raised, in its own code, a file failure the harness met (16): the same failure said in other words
    /// anywhere else is no end of the run, and a leg that met it is the leg's to answer.
    /// </summary>
    [Fact]
    public void AFailureAtWhatEveryRunDecidesBy_EndsTheRunInItsOwnCode_WhereTheSameFailureElsewhereDoesNot()
    {
        var full = new IOException("There is not enough space on the disk.");
        var everyRun = KnownCauses.InAFileEveryRunDecidesBy(full, why => $"The run lock 'lock.json' could not be written: {why} Until it can be, one run cannot be told from another.");
        var elsewhere = KnownCauses.UnplacedInOtherWords(full, why => $"The run lock 'lock.json' could not be written: {why} Until it can be, one run cannot be told from another.");

        Assert.Same(everyRun, KnownCauses.RefusalOfTheRun(everyRun));
        Assert.Equal(
            (HarnessExit.FileFailed, "The run lock 'lock.json' could not be written: There is not enough space on the disk. Until it can be, one run cannot be told from another.", true),
            (everyRun.ExitCode, everyRun.Message, everyRun.EndsEveryRun));
        Assert.Same(full, everyRun.InnerException);
        Assert.Equal((HarnessExit.FileFailed, false), (elsewhere.ExitCode, elsewhere.EndsEveryRun));
        Assert.Null(KnownCauses.RefusalOfTheRun(elsewhere));
        Assert.Null(KnownCauses.RefusalOfTheRun(new HarnessException(HarnessExit.FileFailed, "a file failure said by hand")));
    }

    /// <summary>
    /// A failure at what every run decides by keeps ending the run in its own code however it is raised on: beside a place
    /// - the whole in 16, never refused 13 - beside another failure, and in other words, the mark carried as the place is;
    /// one met after a place is that place's refusal of the run, said beside it, and carries no mark. Red where the mark is
    /// lost on the way (KnownCauses.MeaningOf.EndsEveryRun, KnownCauses.Together, KnownCauses.InOtherWords).
    /// </summary>
    [Fact]
    public void AFailureAtWhatEveryRunDecidesBy_RaisedBesideAPlaceOrInOtherWords_StillEndsTheRunInItsOwnCode()
    {
        var everyRun = KnownCauses.InAFileEveryRunDecidesBy(new IOException("There is not enough space on the disk."), why => $"The run lock could not be written: {why}");
        var untold = new UntoldPathException("/state/slots.json", "/state", "is a directory this process may not look in");

        var placed = KnownCauses.BesideFailure(everyRun, untold)!;
        var failed = KnownCauses.BesideFailure(everyRun, new IOException("the log could not be written."))!;
        var worded = KnownCauses.InOtherWords(everyRun, said => $"The leg could not start: {said}");
        var after = KnownCauses.BesideFailure(untold, everyRun)!;

        Assert.Equal((HarnessExit.FileFailed, true), (KnownCauses.MeaningAmong(placed).ExitCode, KnownCauses.MeaningAmong(placed).EndsEveryRun));
        Assert.Same(untold, KnownCauses.MeaningAmong(placed).Untold);
        Assert.Same(placed, KnownCauses.RefusalBegun(placed));
        Assert.Equal(HarnessExit.FileFailed, KnownCauses.RefusalOfTheRun(placed)!.ExitCode);
        Assert.Same(failed, KnownCauses.RefusalOfTheRun(failed));
        Assert.Equal((HarnessExit.FileFailed, true), (worded.ExitCode, worded.EndsEveryRun));
        Assert.Equal((HarnessExit.Refused, false), (KnownCauses.MeaningAmong(after).ExitCode, KnownCauses.MeaningAmong(after).EndsEveryRun));
    }

    /// <summary>
    /// What a walk or a look that failed comes to has one owner: links that lead nowhere, a path the platform cannot
    /// express, or a name the system takes no file by (<see cref="KnownCauses.NameRefused"/>) are the asker's content - in
    /// the asker's own code, or listed among its problems - and any other failure is a file failure the harness met (16),
    /// raised, never the content's fault; where the walk is the run lock's, the end of every run. Red where a name the
    /// system refuses is taken for a file failure the harness met, as a look at a Windows name holding '*' once was.
    /// </summary>
    [Fact]
    public void AWalkOrALookThatFailed_IsTheAskersContentOnlyWhereThePathLeadsNowhere()
    {
        var round = new LinkCycleException("/tree/a", "/tree/a");
        var noPath = new ArgumentException("the path is empty.");
        var denied = new UnauthorizedAccessException("access to the path is denied.");
        var tooLong = new PathTooLongException("the path is too long.");
        static string Words(string why) => $"'a' could not be resolved: {why}";

        var content = KnownCauses.Unwalked(round, HarnessExit.ConfigInvalid, Words);
        var platform = KnownCauses.Unwalked(noPath, HarnessExit.Refused, Words);
        var failure = KnownCauses.Unwalked(denied, HarnessExit.ConfigInvalid, Words);
        var everyRun = KnownCauses.Unwalked(denied, HarnessExit.Refused, Words, KnownCauses.InAFileEveryRunDecidesBy);

        Assert.Equal((HarnessExit.ConfigInvalid, $"'a' could not be resolved: {round.Message}", false), (content.ExitCode, content.Message, content.EndsEveryRun));
        Assert.Same(round, content.InnerException);
        Assert.Equal((HarnessExit.Refused, "'a' could not be resolved: the path is empty."), (platform.ExitCode, platform.Message));
        Assert.Equal((HarnessExit.FileFailed, "'a' could not be resolved: access to the path is denied.", false), (failure.ExitCode, failure.Message, failure.EndsEveryRun));
        Assert.Equal((HarnessExit.FileFailed, true), (everyRun.ExitCode, everyRun.EndsEveryRun));

        var named = KnownCauses.Unwalked(tooLong, HarnessExit.UsageError, Words);
        Assert.Equal((HarnessExit.UsageError, "'a' could not be resolved: the path is too long.", false), (named.ExitCode, named.Message, named.EndsEveryRun));
        Assert.Same(tooLong, named.InnerException);
        Assert.Equal("'a' could not be resolved: the path is too long.", KnownCauses.UnwalkedProblem(tooLong, Words));

        Assert.Equal($"'a' could not be resolved: {round.Message}", KnownCauses.UnwalkedProblem(round, Words));
        var raised = Assert.Throws<HarnessException>(() => KnownCauses.UnwalkedProblem(denied, Words));
        Assert.Equal((HarnessExit.FileFailed, "'a' could not be resolved: access to the path is denied."), (raised.ExitCode, raised.Message));
    }

    /// <summary>
    /// A file failure is what the system failed or refused - a read, a write, a look, of any kind of file - and never a
    /// path whose destination could not be told: the one rule every catch that takes a file failure for an answer asks, so
    /// none of them swallows an untold place.
    /// </summary>
    [Fact]
    public void AFileFailure_IsWhatTheSystemFailedOrRefused_NeverAnUntoldPlace()
    {
        Assert.True(KnownCauses.FileFailure(new IOException("the disk would not say.")));
        Assert.True(KnownCauses.FileFailure(new FileNotFoundException("no such file.")));
        Assert.True(KnownCauses.FileFailure(new DirectoryNotFoundException("no such directory.")));
        Assert.True(KnownCauses.FileFailure(new UnauthorizedAccessException("not this user's.")));

        Assert.False(KnownCauses.FileFailure(new UntoldPathException("/tree/locked/x", "/tree/locked", "is a directory this process may not look in")));
        Assert.False(KnownCauses.FileFailure(new HarnessException(HarnessExit.Refused, "nothing was changed")));
        Assert.False(KnownCauses.FileFailure(new InvalidOperationException("boom")));
        Assert.Throws<ArgumentNullException>(() => KnownCauses.FileFailure(null!));
    }

    /// <summary>
    /// The system's abort of a call - a cancellation on no token, or on one that stands, as the runtime raises Windows'
    /// ERROR_OPERATION_ABORTED and the other systems' ECANCELED - is a file failure, which every catch that takes one
    /// answers as the failure it is, as it answers the words Windows' own file calls raise for it; a stop - a cancellation
    /// on its own token, cancelled, a count's step past its most among them - is none, and passes each such catch, as an
    /// untold place does.
    /// </summary>
    [Fact]
    public void TheSystemsAbortOfACall_IsAFileFailure_AndAStopIsNone()
    {
        using var standing = new CancellationTokenSource();
        using var given = new CancellationTokenSource();
        given.Cancel();

        bool[] read =
            [
                KnownCauses.FileFailure(new OperationCanceledException()),
                KnownCauses.FileFailure(new TaskCanceledException("the system ended the write", null, standing.Token)),
                KnownCauses.FileFailureOrUntoldPlace(new OperationCanceledException("the system ended the read")),
                KnownCauses.FileFailure(new OperationCanceledException(given.Token)),
                KnownCauses.FileFailure(new ProcessStoppedException("its container could not be ended", given.Token)),
                KnownCauses.FileFailure(new DssHarness.Core.WorkPastMostException(3)),
                KnownCauses.FileFailureOrUntoldPlace(new OperationCanceledException(given.Token)),
            ];

        Assert.Equal([true, true, true, false, false, false, false], read);
    }

    /// <summary>
    /// What a catch that takes a file failure and an untold place alike asks is one rule beside the file failure's: each
    /// file failure, and a path whose destination could not be told - nothing else - so none of those catches takes more or
    /// less than the others.
    /// </summary>
    [Fact]
    public void AFileFailureOrAnUntoldPlace_IsEachFileFailure_AndAnUntoldPlace_NothingElse()
    {
        Assert.True(KnownCauses.FileFailureOrUntoldPlace(new IOException("the disk would not say.")));
        Assert.True(KnownCauses.FileFailureOrUntoldPlace(new FileNotFoundException("no such file.")));
        Assert.True(KnownCauses.FileFailureOrUntoldPlace(new UnauthorizedAccessException("not this user's.")));
        Assert.True(KnownCauses.FileFailureOrUntoldPlace(new UntoldPathException("/tree/locked/x", "/tree/locked", "is a directory this process may not look in")));

        Assert.False(KnownCauses.FileFailureOrUntoldPlace(new HarnessException(HarnessExit.Refused, "nothing was changed")));
        Assert.False(KnownCauses.FileFailureOrUntoldPlace(new AggregateException(new IOException("carried, not itself one."))));
        Assert.False(KnownCauses.FileFailureOrUntoldPlace(new InvalidOperationException("boom")));
        Assert.Throws<ArgumentNullException>(() => KnownCauses.FileFailureOrUntoldPlace(null!));
    }

    /// <summary>
    /// A path whose destination could not be told is a type of its own, never a file failure's: no catch of an
    /// <see cref="IOException"/> takes it by its type, so the rule that it is never swallowed as one is held where the
    /// place is raised, not left to each catch to restore - and what the place says is spelt once, the clause every
    /// refusal naming it reads.
    /// </summary>
    [Fact]
    public void AnUntoldPlace_IsNoFileFailureByItsType_SoNoCatchOfOneTakesIt()
    {
        var untold = new UntoldPathException("/tree/locked/x", "/tree/locked", "is a directory this process may not look in");

        Assert.False(typeof(IOException).IsAssignableFrom(typeof(UntoldPathException)));
        Assert.Same(untold, Record.Exception(() =>
        {
            try
            {
                throw untold;
            }
            catch (IOException)
            {
                // A file failure's catch: the untold place is no file failure, so it never comes here.
            }
        }));
        Assert.Equal("cannot be told past '/tree/locked', which is a directory this process may not look in", untold.Past);
        Assert.Equal("Where '/tree/locked/x' leads cannot be told past '/tree/locked', which is a directory this process may not look in.", untold.Message);
    }

    /// <summary>
    /// A step that stopped part way after it wrote ends with its own code and the failure's words - save an untold place,
    /// which ends it refused in the words every untold place ends a command in, naming the place: "it failed" is never
    /// mixed with "the harness could not tell", and the step's report still says what it wrote.
    /// </summary>
    [Fact]
    public void AStepStoppedPartWay_EndsWithItsOwnCode_SaveAtAnUntoldPlace_WhichIsRefusedNamingIt()
    {
        var untold = new UntoldPathException("/tree/locked/x", "/tree/locked", "is a directory this process may not look in");

        Assert.Equal(new KnownCauses.PartWayOf(HarnessExit.Refused, KnownCauses.Refusal(untold).Message) { Untold = untold }, KnownCauses.PartWay(untold, HarnessExit.Incomplete));
        Assert.Equal(new KnownCauses.PartWayOf(HarnessExit.Refused, KnownCauses.Refusal(untold).Message) { Untold = untold }, KnownCauses.PartWay(untold, HarnessExit.CommandFailed));
        Assert.Equal(new KnownCauses.PartWayOf(HarnessExit.Incomplete, "the disk would not say."), KnownCauses.PartWay(new IOException("the disk would not say."), HarnessExit.Incomplete));
        Assert.Equal(new KnownCauses.PartWayOf(HarnessExit.CommandFailed, "not this user's."), KnownCauses.PartWay(new UnauthorizedAccessException("not this user's."), HarnessExit.CommandFailed));
        Assert.Equal(new KnownCauses.PartWayOf(HarnessExit.Incomplete, "git said no"), KnownCauses.PartWay(new HarnessException(HarnessExit.CommandFailed, "git said no"), HarnessExit.Incomplete));
        Assert.Throws<ArgumentNullException>(() => KnownCauses.PartWay((Exception)null!, HarnessExit.Incomplete));
    }

    /// <summary>
    /// What a stop part way ends with keeps the place it was read from, and the answer built from it carries that place
    /// beside its code - the one maker of such an answer, so a 13 for a place never goes out without it - while a stop of
    /// any other kind carries none. Work composed of a step's answer ends as the place that answer carries says, else with
    /// its own code and the answer's words.
    /// </summary>
    [Fact]
    public void AStopPartWayKeepsItsPlace_AndTheAnswerBuiltFromItCarriesIt_AsWorkComposedOfThatAnswerEnds()
    {
        var untold = new UntoldPathException("/tree/locked/x", "/tree/locked", "is a directory this process may not look in");
        var refused = KnownCauses.PartWay(untold, HarnessExit.Incomplete);
        var failed = KnownCauses.PartWay(new IOException("the disk would not say."), HarnessExit.Incomplete);

        Assert.Same(untold, refused.Untold);
        Assert.Null(failed.Untold);

        var answered = refused.Outcome("stopped so", ["a line"]);

        Assert.Equal(HarnessExit.Refused, answered.ExitCode);
        Assert.Equal("stopped so", answered.Message);
        Assert.Equal(["a line"], answered.Details);
        Assert.Same(untold, answered.Untold);
        Assert.Null(failed.Outcome("stopped so").Untold);
        Assert.Equal(HarnessExit.Incomplete, failed.Outcome("stopped so").ExitCode);

        Assert.Equal(new KnownCauses.PartWayOf(HarnessExit.Refused, KnownCauses.Refusal(untold).Message) { Untold = untold }, KnownCauses.PartWay(answered, HarnessExit.CommandFailed));
        Assert.Equal(new KnownCauses.PartWayOf(HarnessExit.CommandFailed, "the removal stopped"), KnownCauses.PartWay(failed.Outcome("the removal stopped"), HarnessExit.CommandFailed));
        Assert.Throws<ArgumentNullException>(() => KnownCauses.PartWay((CommandOutcome)null!, HarnessExit.Incomplete));
    }

    /// <summary>
    /// Work stopped part way by a step that answered a refusal keeps why, in whatever words it says it, where a person is to put
    /// that right; a cause that ends by itself stays the step's own, for only the work's owner can say that asking again goes on.
    /// Red where the cause is dropped: a run then fails a step it has to ask its person about.
    /// </summary>
    [Fact]
    public void WorkStoppedPartWayByARefusal_KeepsACauseAPersonPutsRight_AndNoneThatEndsByItself()
    {
        foreach (var cause in Enum.GetValues<OutcomeCause>())
        {
            var answer = KnownCauses.PartWay(CommandOutcome.Refused("the step was refused") with { Cause = cause }, HarnessExit.Incomplete).Outcome("the work's own words");

            Assert.Equal((HarnessExit.Incomplete, cause.IsWaited() ? OutcomeCause.None : cause), (answer.ExitCode, answer.Cause));
        }
    }

    /// <summary>
    /// A file failure a catch hands to the one owner of saying an end in other words (<see cref="KnownCauses.InOtherWords"/>)
    /// - an ask's write that failed, a read that could not be made - is said in those words in its own code,
    /// <see cref="HarnessExit.FileFailed"/>, the failure kept as the cause: never taken for a defect, which alone is
    /// refused there.
    /// </summary>
    [Fact]
    public void AFileFailureSaidInOtherWords_KeepsItsOwnCode_NeverADefect()
    {
        var file = new IOException("There is not enough space on the disk");
        var said = KnownCauses.InOtherWords(file, why => $"nothing was asked: {why}");

        Assert.Equal(
            (HarnessExit.FileFailed, "nothing was asked: There is not enough space on the disk.", (Exception)file),
            (said.ExitCode, said.Message, said.InnerException!));
        _ = Assert.Throws<ArgumentException>(() => KnownCauses.InOtherWords(new InvalidOperationException("a defect."), why => why));
    }

    /// <summary>
    /// A failure no place made - a file failure, or a refusal that carries no place - answers in one code and one shape of
    /// words wherever it is said (<see cref="KnownCauses.UnplacedInOtherWords"/>): its own code, a refusal's, or a file
    /// failure's <see cref="HarnessExit.FileFailed"/>, its own words as a sentence after the answer's, the failure kept as
    /// the cause - and a place, a refusal carrying one or a defect is never answered so, for each is said as what it is.
    /// </summary>
    [Fact]
    public void AFailureNoPlaceMade_AnswersInOneCodeAndOneShapeOfWords_WhereverItIsSaid()
    {
        var file = new IOException("The process cannot access the file 'x' because it is being used by another process");
        var refused = new HarnessException(HarnessExit.Refused, "'x' does not read as one.");
        var untold = new UntoldPathException("/tree/locked/x", "/tree/locked", "is a directory this process may not look in");

        Assert.Equal((HarnessExit.FileFailed, HarnessExit.Refused), (KnownCauses.UnplacedCode(file), KnownCauses.UnplacedCode(refused)));

        var said = KnownCauses.UnplacedInOtherWords(file, why => $"the line was not taken: {why}");

        Assert.Equal(
            (HarnessExit.FileFailed, "the line was not taken: The process cannot access the file 'x' because it is being used by another process.", (Exception)file),
            (said.ExitCode, said.Message, said.InnerException!));
        Assert.Equal("the line was not taken: 'x' does not read as one.", KnownCauses.UnplacedInOtherWords(refused, why => $"the line was not taken: {why}").Message);

        foreach (var notSo in new Exception[] { untold, KnownCauses.Refusal(untold), new InvalidOperationException("a defect.") })
        {
            _ = Assert.Throws<ArgumentException>(() => KnownCauses.UnplacedCode(notSo));
        }
    }

    /// <summary>
    /// A failure met in a place a leg's own work writes answers by one rule (<see cref="KnownCauses.InALegsPlace"/>): a link
    /// on the way, which the leg's work put there and the same run meets again, is the leg's own work - it fails
    /// (<see cref="HarnessExit.CommandFailed"/>), in words made of the link's own, the link kept as the cause; any other is a
    /// file failure the harness met, said as <see cref="KnownCauses.UnplacedInOtherWords"/> says it (16); and a place or a
    /// defect is never answered so. The link's answer is a refusal of its own in that code, the link its cause, never an
    /// end said in other words: it means 20 alone and among several, and a leg's line reads it failed - never read back to
    /// the file failure a bare link means where the harness meets it on the way to a place of its own (16). Red where the
    /// link is answered as any file failure, or any file failure as the leg's failing, or where the link's answer is read
    /// back to the link it says.
    /// </summary>
    [Fact]
    public void AFailureInALegsPlace_IsTheLegsOwnWorkForALink_AndAFileFailureOtherwise()
    {
        var link = new LinkOnTheWayException("/copy/out", "/copy/out/log.txt");
        var held = new IOException("The process cannot access the file 'x' because it is being used by another process");
        var untold = new UntoldPathException("/tree/locked/x", "/tree/locked", "is a directory this process may not look in");

        var linked = KnownCauses.InALegsPlace(link, why => $"the log was not read: {why}");
        var unread = KnownCauses.InALegsPlace(held, why => $"the log was not read: {why}");

        Assert.Equal(
            (HarnessExit.CommandFailed, "the log was not read: '/copy/out/log.txt' is reached through the link '/copy/out', which the tool never follows in a place an isolated process writes.", (Exception)link),
            (linked.ExitCode, linked.Message, linked.InnerException!));
        Assert.Equal(
            (HarnessExit.FileFailed, "the log was not read: The process cannot access the file 'x' because it is being used by another process.", (Exception)held),
            (unread.ExitCode, unread.Message, unread.InnerException!));
        Assert.Same(linked, KnownCauses.FirstEnd(linked));
        Assert.Equal(
            (HarnessExit.CommandFailed, HarnessExit.CommandFailed, DssHarness.Core.Execution.LegVerdict.Failed, HarnessExit.FileFailed),
            (KnownCauses.Meaning(linked).ExitCode, KnownCauses.MeaningAmong(linked).ExitCode, DssHarness.Core.Execution.Verdicts.ForFailure(linked)!.Verdict, KnownCauses.Meaning(link).ExitCode));

        foreach (var notSo in new Exception[] { untold, KnownCauses.Refusal(untold), new InvalidOperationException("a defect.") })
        {
            _ = Assert.Throws<ArgumentException>(() => KnownCauses.InALegsPlace(notSo, why => why));
        }

        // The architecture says it where a failure's code is told and where a test application's configuration is read; a link
        // in a sync's copy is the copy's refusal, said by its own row (SyncServiceTests.ALinkACopyHolds_...).
        var architecture = Prose.Document("docs", "architecture.md");

        Assert.Contains(
            Prose.Words(
                "A link a leg's place met is the leg's own refusal in that `20`, the link only its cause, never said in other words, so "
                + "it means `20` alone and among several read together, as a leg's line reads it; and an end said in other words is "
                + $"said only in the code it means (`{nameof(KnownCauses)}.{nameof(KnownCauses.Meaning)}`), so none comes to one code "
                + "alone and another among several."),
            architecture,
            StringComparison.Ordinal);
        Assert.Contains(
            Prose.Words(
                "through no link: one reached through a link, which the leg's own work put there, fails the leg and one the disk "
                + "would not give is a file failure the harness met, each in the code the one owner of a failure in a leg's place gives "
                + $"it (`{nameof(KnownCauses)}.{nameof(KnownCauses.InALegsPlace)}`)"),
            architecture,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// Several failures met in a leg's place and read together come to the code the one reader of several gives them
    /// (<see cref="KnownCauses.MeaningAmong"/>, <see cref="KnownCauses.Together"/>), each part read by what it means alone: two
    /// links the work put on the way are the work's failing (20, failed), never a file failure the harness met; a link first
    /// beside a file another program holds keeps the code of the end the read began as (20, failed), and the held file first
    /// keeps its own (16, file-failed) - with no stop, place or refusal of the run among them, the first decides - each said
    /// either way, and a leg's line reads them as the code does, and architecture says so. Red where a link said in a leg's
    /// place is read back to a code other than the one it was raised in, or architecture says another ranking.
    /// </summary>
    [Fact]
    public void SeveralFailuresInALegsPlace_ComeToTheCodeOfTheFirst_ALinkTheWorksFailingAmongThemAsAlone()
    {
        HarnessException Linked(string name) => KnownCauses.InALegsPlace(new LinkOnTheWayException($"/copy/{name}", $"/copy/{name}/rules.ninja"), why => $"'{name}' could not be read: {why}");
        HarnessException Held(string name) => KnownCauses.InALegsPlace(new IOException("it is held by another process"), why => $"'{name}' could not be read: {why}");

        var links = KnownCauses.Together([Linked("a"), Linked("b")]);
        var linkFirst = KnownCauses.Together([Linked("a"), Held("b")]);
        var heldFirst = KnownCauses.Together([Held("a"), Linked("b")]);

        Assert.Equal(
            [HarnessExit.CommandFailed, HarnessExit.CommandFailed, HarnessExit.FileFailed],
            new[] { links, linkFirst, heldFirst }.Select(together => KnownCauses.MeaningAmong(together).ExitCode));
        Assert.Equal(
            [HarnessExit.CommandFailed, HarnessExit.CommandFailed, HarnessExit.FileFailed],
            new[] { links, linkFirst, heldFirst }.Select(together => Assert.IsType<HarnessException>(together).ExitCode));
        Assert.Equal(
            [DssHarness.Core.Execution.LegVerdict.Failed, DssHarness.Core.Execution.LegVerdict.Failed, DssHarness.Core.Execution.LegVerdict.FileFailed],
            new[] { links, linkFirst, heldFirst }.Select(together => DssHarness.Core.Execution.Verdicts.ForFailure(together)!.Verdict));
        Assert.Equal(
            "'a' could not be read: '/copy/a/rules.ninja' is reached through the link '/copy/a', which the tool never follows in a place an isolated process writes. "
                + "Then, met beside it: 'b' could not be read: it is held by another process.",
            KnownCauses.MeaningAmong(linkFirst).Message);
        Assert.Contains(
            Prose.Words(
                "each said, in the code of the first - the end the read began as, as for any ends with no stop, place or refusal of "
                + "the run among them - so links alone end it `20` and `failed`, a link first beside a file held `20`, a file held "
                + "first beside a link `16` and `file-failed`;"),
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// What a read answered rather than raised takes is one rule: a failure no place made and a place - bare, or carried by a
    /// refusal - each for the answer to say; never a defect, which is raised.
    /// </summary>
    [Fact]
    public void WhatAReadAnswersRatherThanRaises_IsAFailureNoPlaceMadeOrAPlace_NeverADefect()
    {
        var untold = new UntoldPathException("/tree/locked/x", "/tree/locked", "is a directory this process may not look in");

        Assert.Equal(
            [true, true, true, true, false],
            new Exception[] { new IOException("held."), new HarnessException(HarnessExit.Refused, "no."), untold, KnownCauses.Refusal(untold), new InvalidOperationException("a defect.") }
                .Select(KnownCauses.UnplacedOrPlace));
    }

    /// <summary>
    /// An end raised that carries a place the walk could not see past stops a step part way as the one reader of the place
    /// an exception carries reads it: a refusal of the place ends it as the place itself does, and an interruption beside
    /// one keeps its 130 and its words, the place carried on either way - into the answer built from it, and through work
    /// composed of that answer, which keeps the answer's code and says the interruption's own words beside the place, never
    /// the place's alone beside a code they do not say - never taken for the step's own failure, the place lost. Where an
    /// owner of a place beside an end gave the answer another code after it was made, the work keeps that code.
    /// </summary>
    [Fact]
    public void AnEndCarryingAPlace_StopsAStepPartWay_AsItsMeaningSays_ThePlaceCarriedOn()
    {
        var untold = new UntoldPathException("/tree/locked/x", "/tree/locked", "is a directory this process may not look in");
        var interrupted = KnownCauses.Beside(Stopped(), untold);

        Assert.Equal(KnownCauses.PartWay(untold, HarnessExit.Incomplete), KnownCauses.PartWay(KnownCauses.Refusal(untold), HarnessExit.Incomplete));
        Assert.Equal(new KnownCauses.PartWayOf(HarnessExit.Cancelled, interrupted.Message) { Untold = untold }, KnownCauses.PartWay(interrupted, HarnessExit.Incomplete));

        var answered = KnownCauses.PartWay(interrupted, HarnessExit.Incomplete).Outcome("stopped so");

        Assert.Equal((HarnessExit.Cancelled, untold), (answered.ExitCode, answered.Untold));
        Assert.Equal(new KnownCauses.PartWayOf(HarnessExit.Cancelled, interrupted.Message) { Untold = untold }, KnownCauses.PartWay(answered, HarnessExit.CommandFailed));

        var other = new UntoldPathException("/tree/other/y", "/tree/other", "is a directory this process may not look in");
        var recoded = KnownCauses.AfterTheEnd(answered, other, byThePlace: true);

        Assert.Equal(new KnownCauses.PartWayOf(HarnessExit.Refused, interrupted.Message) { Untold = untold }, KnownCauses.PartWay(recoded, HarnessExit.CommandFailed));
    }

    /// <summary>
    /// The stop part way an answer carries has one code, the answer's own: an answer given another code after it was made
    /// carries its stop at that code, never the one it was made with, for whoever reads the stop to find - and is the very
    /// answer one made at that code from the same stop is, equal to it, for the answer keeps of its stop the words and the
    /// place alone.
    /// </summary>
    [Fact]
    public void TheStopAnAnswerCarries_HasTheAnswersOwnCode_AfterItIsRecoded()
    {
        var untold = new UntoldPathException("/tree/locked/x", "/tree/locked", "is a directory this process may not look in");
        var made = KnownCauses.PartWay(untold, HarnessExit.Incomplete).Outcome("stopped so");
        var recoded = made with { ExitCode = HarnessExit.Cancelled };
        var madeAtThatCode = (made.StoppedPartWay! with { ExitCode = HarnessExit.Cancelled }).Outcome("stopped so");

        Assert.Equal((HarnessExit.Refused, HarnessExit.Cancelled), (made.StoppedPartWay!.ExitCode, recoded.StoppedPartWay!.ExitCode));
        Assert.Same(untold, recoded.Untold);
        Assert.Equal(madeAtThatCode, recoded);
    }

    /// <summary>
    /// What a stop beside the place that stopped a step part way left is kept beside the place, a part of its own and never
    /// only in the words: by the stop part way, on the answer built from it, through work composed of that answer and
    /// through an answer given another code after it was made - and two answers alike but for what their stops left are not
    /// equal. A step that stopped otherwise keeps none apart: its own words, with its own code, say it.
    /// </summary>
    [Fact]
    public void WhatAStopBesideThePlaceLeft_IsCarriedBesideThePlace_AndTellsTwoAnswersApart()
    {
        const string left = "'c.part-1', the temporary copy made for 'c', could not be removed: it is held";
        var untold = new UntoldPathException("/tree/locked/x", "/tree/locked", "is a directory this process may not look in");
        var leaving = KnownCauses.Beside(new StoppedLeavingException(left, new CancellationToken(canceled: true)), untold);
        var stopped = KnownCauses.PartWay(leaving, HarnessExit.Incomplete);

        Assert.Equal(new KnownCauses.PartWayOf(HarnessExit.Cancelled, leaving.Message) { Untold = untold, Left = left }, stopped);

        var answered = stopped.Outcome("stopped so");

        Assert.Equal((HarnessExit.Cancelled, left), (answered.ExitCode, answered.StopLeft));
        Assert.Equal(stopped, KnownCauses.PartWay(answered, HarnessExit.CommandFailed));
        Assert.NotEqual(answered, (stopped with { Left = null }).Outcome("stopped so"));
        Assert.NotEqual(answered, (stopped with { Left = "'d.part-1', the temporary copy made for 'd', could not be removed: it is held" }).Outcome("stopped so"));

        var recoded = KnownCauses.AfterTheEnd(answered, new UntoldPathException("/tree/other/y", "/tree/other", "is a directory this process may not look in"), byThePlace: true);

        Assert.Equal((HarnessExit.Refused, left), (recoded.ExitCode, recoded.StopLeft));
        Assert.Equal(stopped with { ExitCode = HarnessExit.Refused }, KnownCauses.PartWay(recoded, HarnessExit.CommandFailed));

        var unplaced = new StoppedLeavingException(left, CancellationToken.None);

        Assert.Equal(new KnownCauses.PartWayOf(HarnessExit.Incomplete, unplaced.Message), KnownCauses.PartWay(unplaced, HarnessExit.Incomplete));
        Assert.Null(KnownCauses.PartWay(KnownCauses.Beside(Stopped(), untold), HarnessExit.Incomplete).Outcome("stopped so").StopLeft);
    }

    /// <summary>
    /// An answer a place stopped part way, raised by work that composes it and cannot answer it, is raised in its own words
    /// at its own code, the place carried on and kept as the cause - never the bare place; an answer no place stopped raises
    /// nothing, a failure among them.
    /// </summary>
    [Fact]
    public void AnAnswerAPlaceStopped_IsRaisedInItsOwnWords_ThePlaceCarriedOn_AndOneNoPlaceStoppedIsNot()
    {
        var untold = new UntoldPathException("/tree/locked/x", "/tree/locked", "is a directory this process may not look in");
        var stopped = KnownCauses.PartWay(untold, HarnessExit.Incomplete).Outcome("stopped so") with { ExitCode = HarnessExit.Cancelled };

        var raised = Assert.Throws<HarnessException>(stopped.RaiseUntold);

        Assert.Equal((HarnessExit.Cancelled, "stopped so"), (raised.ExitCode, raised.Message));
        Assert.Same(untold, raised.Untold);
        Assert.Same(untold, raised.InnerException);
        CommandOutcome.Failed(HarnessExit.CommandFailed, "it failed").RaiseUntold();
    }

    /// <summary>
    /// An untold place met on the way out of work something else was already ending is raised beside it, neither hiding the
    /// other: a defect together with the place, read as the defect it is (70) saying both; any other end in its own words
    /// first and the place after them as every untold place is refused, in the code the two mean together
    /// (KnownCauses.MeaningAmong) - a stop keeping its own, a refusal of the run its own too (a configuration's 12, an
    /// argument's 2), and a failure ending refused (13) as the place makes it. Red where a refusal of the run beside a place
    /// comes to 13, losing its own code.
    /// </summary>
    [Fact]
    public void AnUntoldPlaceMetBesideAnotherEnd_IsRaisedWithIt_TheEndKeepingItsCode()
    {
        var untold = new UntoldPathException("/tree/locked/x", "/tree/locked", "is a directory this process may not look in");
        const string After = MetBesideLocked;
        var broke = new InvalidOperationException("it broke");

        var defect = Assert.IsType<AggregateException>(KnownCauses.Beside(broke, untold));
        Assert.Equal<Exception>([broke, untold], defect.InnerExceptions);
        Assert.Equal((HarnessExit.InternalError, true), (KnownCauses.Meaning(defect).ExitCode, KnownCauses.Meaning(defect).Defect));

        var refused = new HarnessException(HarnessExit.ConfigInvalid, "the definition changed");
        var said = Assert.IsType<HarnessException>(KnownCauses.Beside(refused, untold));
        Assert.Equal((HarnessExit.ConfigInvalid, "the definition changed." + After), (said.ExitCode, said.Message));
        Assert.Same(untold, said.Untold);
        Assert.Equal<Exception>([refused, untold], Assert.IsType<AggregateException>(said.InnerException).InnerExceptions);

        var usage = Assert.IsType<HarnessException>(KnownCauses.Beside(new HarnessException(HarnessExit.UsageError, "no such leg"), untold));
        Assert.Equal((HarnessExit.UsageError, "no such leg." + After), (usage.ExitCode, usage.Message));

        var failed = Assert.IsType<HarnessException>(KnownCauses.Beside(new HarnessException(HarnessExit.CommandFailed, "it failed"), untold));
        Assert.Equal((HarnessExit.Refused, "it failed." + After), (failed.ExitCode, failed.Message));
        Assert.Equal((HarnessExit.Refused, false), (KnownCauses.Meaning(untold).ExitCode, KnownCauses.Meaning(untold).Defect));

        var interrupted = Assert.IsType<HarnessException>(KnownCauses.Beside(Stopped(), untold));
        Assert.Equal((HarnessExit.Cancelled, "Interrupted before completion." + After), (interrupted.ExitCode, interrupted.Message));

        Assert.Throws<ArgumentNullException>(() => KnownCauses.Beside(null!, untold));
    }

    /// <summary>
    /// A place met again in the same words beside an end, or beside itself, is said once, whichever way the two are raised
    /// together - a place beside an end (KnownCauses.Beside), a failure beside an end (KnownCauses.BesideFailure), several
    /// together (KnownCauses.Together) - for there is one maker of what is raised together, which reads each part once
    /// (KnownCauses.EachKept), and its words agree with its parts. Red where a place beside an end is made by a rule of its
    /// own, saying the place twice.
    /// </summary>
    [Fact]
    public void APlaceMetAgainBesideAnEnd_IsSaidOnce_HoweverTheTwoAreRaisedTogether()
    {
        var first = new UntoldPathException("/tree/locked/x", "/tree/locked", "is a directory this process may not look in");
        var again = new UntoldPathException("/tree/locked/x", "/tree/locked", "is a directory this process may not look in");
        var refusal = KnownCauses.Refusal(first).Message;

        foreach (var raised in new[] { KnownCauses.Beside(first, again), KnownCauses.BesideFailure(first, again), KnownCauses.Together([first, again]) })
        {
            var meaning = KnownCauses.Meaning(raised);

            Assert.Equal((HarnessExit.Refused, refusal, (UntoldPathException?)first), (meaning.ExitCode, meaning.Message, meaning.Untold));
            Assert.Equal<Exception>([first], KnownCauses.EachKept(raised));
        }

        var stopped = KnownCauses.Beside(KnownCauses.Beside(Stopped(), first), again);

        Assert.Equal((HarnessExit.Cancelled, $"Interrupted before completion. Then, met beside it: {refusal}"), (KnownCauses.Meaning(stopped).ExitCode, KnownCauses.Meaning(stopped).Message));
    }

    /// <summary>
    /// A failure met on the way out of work something else was already ending is raised beside it, neither hiding the
    /// other: a defect among the two with the other, read as the defect it is; otherwise the end's code and words first and
    /// the failure's after them, both kept as the cause; and a place met so as every place beside an end is.
    /// </summary>
    [Fact]
    public void AFailureMetBesideAnotherEnd_IsRaisedWithIt_TheEndKeepingItsCode()
    {
        var failed = new HarnessException(HarnessExit.CommandFailed, "the copy could not be taken away");
        var broke = new InvalidOperationException("it broke");
        var stopped = Stopped();
        var untold = new UntoldPathException("/tree/locked/x", "/tree/locked", "is a directory this process may not look in");

        var defect = Assert.IsType<AggregateException>(KnownCauses.BesideFailure(broke, failed));
        Assert.Equal<Exception>([broke, failed], defect.InnerExceptions);
        Assert.Equal<Exception>([stopped, broke], Assert.IsType<AggregateException>(KnownCauses.BesideFailure(stopped, broke)).InnerExceptions);

        var said = Assert.IsType<HarnessException>(KnownCauses.BesideFailure(stopped, failed));
        Assert.Equal((HarnessExit.Cancelled, "Interrupted before completion. Then, met beside it: the copy could not be taken away."), (said.ExitCode, said.Message));
        Assert.Equal<Exception>([stopped, failed], Assert.IsType<AggregateException>(said.InnerException).InnerExceptions);
        Assert.Null(said.Untold);

        var placed = Assert.IsType<HarnessException>(KnownCauses.BesideFailure(stopped, untold));
        Assert.Equal((HarnessExit.Cancelled, "Interrupted before completion." + MetBesideLocked), (placed.ExitCode, placed.Message));
        Assert.Same(untold, placed.Untold);
        Assert.Same(untold, Assert.IsType<HarnessException>(KnownCauses.BesideFailure(KnownCauses.Refusal(untold), failed)).Untold);

        // Either alone where the other is none, as it came; none where neither is.
        Assert.Same(failed, KnownCauses.BesideFailure(null, failed));
        Assert.Same(stopped, KnownCauses.BesideFailure(stopped, null));
        Assert.Null(KnownCauses.BesideFailure(null, null));
    }

    /// <summary>
    /// A failure of a file's met beside another end, or the end itself with a failure met beside it, is never a defect: the
    /// two are read together by the one reader of several things met together (KnownCauses.MeaningAmong) - a stop beside one
    /// keeps its code, and what it says apart from the stop is the file's own words; a refusal beside one, or one beside a
    /// refusal, keeps the end's own code, a file's its own; one ending work beside a place ends it refused (13), as any
    /// place among what was raised together does, the place carried; a defect beside one, or one beside a defect, stays the
    /// defect. Red where BesideFailure reads each by its
    /// type alone (KnownCauses.Meaning), a file's failure a defect's, where Beside reads the end it keeps so, or where what
    /// an end says apart from its stop is a defect's words (KnownCauses.ApartFromTheStop).
    /// </summary>
    [Fact]
    public void AFileFailureMetBesideAnotherEnd_IsNeverADefect_TheTwoReadTogether()
    {
        var full = new IOException("There is not enough space on the disk.");
        var refused = new HarnessException(HarnessExit.Refused, "the agent's key was refused");
        var broke = new InvalidOperationException("it broke");
        var stopped = Stopped();
        var untold = new UntoldPathException("/tree/locked/x", "/tree/locked", "is a directory this process may not look in");

        var stop = Assert.IsType<HarnessException>(KnownCauses.BesideFailure(stopped, full));
        Assert.Equal((HarnessExit.Cancelled, "Interrupted before completion. Then, met beside it: There is not enough space on the disk."), (stop.ExitCode, stop.Message));
        Assert.Equal((true, "There is not enough space on the disk."), (KnownCauses.Stopped(stop), KnownCauses.ApartFromTheStop(stop)));

        var beside = Assert.IsType<HarnessException>(KnownCauses.BesideFailure(refused, full));
        Assert.Equal((HarnessExit.Refused, "the agent's key was refused. Then, met beside it: There is not enough space on the disk."), (beside.ExitCode, beside.Message));
        Assert.Equal<Exception>([refused, full], Assert.IsType<AggregateException>(beside.InnerException).InnerExceptions);

        var first = Assert.IsType<HarnessException>(KnownCauses.BesideFailure(full, refused));
        Assert.Equal((HarnessExit.FileFailed, "There is not enough space on the disk. Then, met beside it: the agent's key was refused."), (first.ExitCode, first.Message));

        var placed = Assert.IsType<HarnessException>(KnownCauses.BesideFailure(full, untold));
        Assert.Equal((HarnessExit.Refused, "There is not enough space on the disk." + MetBesideLocked, untold), (placed.ExitCode, placed.Message, placed.Untold));

        var defect = Assert.IsType<AggregateException>(KnownCauses.BesideFailure(broke, full));
        Assert.Equal<Exception>([broke, full], defect.InnerExceptions);
        Assert.True(KnownCauses.Meaning(defect).Defect);
        Assert.Equal<Exception>([full, broke], Assert.IsType<AggregateException>(KnownCauses.BesideFailure(full, broke)).InnerExceptions);
    }

    /// <summary>
    /// What was met on the way out of an end in order is said beside it, never in its place (KnownCauses.MetOnTheWayOut): a
    /// failure no place made ends an answer in the failure's own code (16) and keeps any other end's - a stop's 130, a
    /// refusal's 13 - the end's words first and the failure's after them; a place ends an answer refused (13), the end's
    /// code kept otherwise; the end's lines and facts kept either way; a stop or a defect is no such failure. Red where the
    /// failure replaces the end, or an answer keeps its 0 (KnownCauses.MetOnTheWayOut).
    /// </summary>
    [Fact]
    public void WhatWasMetOnTheWayOut_IsSaidBesideTheEnd_NeverInItsPlace()
    {
        var full = new IOException("There is not enough space on the disk.");
        var untold = new UntoldPathException("/tree/locked/x", "/tree/locked", "is a directory this process may not look in");
        var answered = new CommandOutcome(HarnessExit.Success, "it answered", ["Records: here"]);
        var stopped = new CommandOutcome(HarnessExit.Cancelled, "it was stopped", ["Records: here"]);
        var refused = new CommandOutcome(HarnessExit.Refused, "its key was refused", ["Records: here"]);

        Assert.Equal(answered with { ExitCode = HarnessExit.FileFailed, Message = $"it answered. Then, met beside it: {full.Message}" }, KnownCauses.MetOnTheWayOut(answered, full));
        Assert.Equal(stopped with { Message = $"it was stopped. Then, met beside it: {full.Message}" }, KnownCauses.MetOnTheWayOut(stopped, full));
        Assert.Equal(refused with { Message = $"its key was refused. Then, met beside it: {full.Message}" }, KnownCauses.MetOnTheWayOut(refused, full));
        Assert.Equal(KnownCauses.AfterTheEnd(answered, untold, byThePlace: false), KnownCauses.MetOnTheWayOut(answered, untold));
        Assert.Equal(KnownCauses.AfterTheEnd(stopped, untold, byThePlace: false), KnownCauses.MetOnTheWayOut(stopped, untold));
        Assert.Equal(HarnessExit.Refused, KnownCauses.MetOnTheWayOut(answered, KnownCauses.BesideFailure(full, untold)).ExitCode);

        Assert.Throws<ArgumentException>(() => KnownCauses.MetOnTheWayOut(answered, Stopped()));
        Assert.Throws<ArgumentException>(() => KnownCauses.MetOnTheWayOut(answered, new InvalidOperationException("it broke")));
    }

    /// <summary>
    /// A failure of a file's and a place the walk could not see past, raised together on the way out of work, come to what
    /// the one reader of several things met together says of them (KnownCauses.MeaningAmong), whichever was met first:
    /// refused (13), the place carried, the first's words first and the other's after them - so a flow step that reads the
    /// raised end's code, a command that reads its meaning and a side-task that reads it among others answer alike. Red where
    /// Beside takes its code from the end it keeps alone, the file's failure met first then ending 16 (KnownCauses.Beside).
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AFileFailureAndAPlaceRaisedTogether_EndRefused_WhicheverWasMetFirst(bool fileFirst)
    {
        var full = new IOException("There is not enough space on the disk.");
        var untold = new UntoldPathException("/tree/locked/x", "/tree/locked", "is a directory this process may not look in");
        var refusal = KnownCauses.Refusal(untold).Message;
        var words = fileFirst ? $"{full.Message} Then, met beside it: {refusal}" : $"{refusal} Then, met beside it: {full.Message}";

        var raised = Assert.IsType<HarnessException>(fileFirst ? KnownCauses.BesideFailure(full, untold) : KnownCauses.BesideFailure(untold, full));
        var meaning = KnownCauses.MeaningAmong(raised);

        Assert.Equal((HarnessExit.Refused, words, untold), (raised.ExitCode, raised.Message, raised.Untold));
        Assert.Equal((HarnessExit.Refused, words, false, untold), (meaning.ExitCode, meaning.Message, meaning.Defect, meaning.Untold));
        Assert.Equal((HarnessExit.Refused, words, false), (KnownCauses.Meaning(raised).ExitCode, KnownCauses.Meaning(raised).Message, KnownCauses.Meaning(raised).Defect));
        Assert.Equal(new KnownCauses.PartWayOf(HarnessExit.Refused, words) { Untold = untold }, KnownCauses.PartWay(raised));
    }

    /// <summary>
    /// What a side-task's end takes for an answer of its own (KnownCauses.UnplacedOrPlace), and the answer it gives it
    /// (KnownCauses.PartWay), read several things raised together by what each is (KnownCauses.MeaningAmong), never by the
    /// type they were raised together as: failures no place made, together, are taken in the first's code, each said; a
    /// failure of a file's beside a place is taken as the place, refused (13) with the place carried; a configuration's
    /// refusal beside a place in its own code (12), and a program that would not start beside a place in its own (14), the
    /// place carried; a stop that
    /// ends them - a place beside it among them - a defect among them, or a configuration's refusal with no place beside it
    /// passes by, and is no answer's, the stop's for its own catch to answer. Red where either reads the
    /// raised type (UnplacedOrPlace, PartWay), or a stop beside a place is taken as the place (UnplacedOrPlace).
    /// </summary>
    [Fact]
    public void WhatASideTaskTakesOfSeveralRaisedTogether_IsReadByWhatEachIs()
    {
        var full = new IOException("There is not enough space on the disk.");
        var held = new IOException("The process cannot access the file because it is being used by another process.");
        var refused = new HarnessException(HarnessExit.Refused, "the agent's key was refused");
        var untold = new UntoldPathException("/tree/locked/x", "/tree/locked", "is a directory this process may not look in");
        var refusal = KnownCauses.Refusal(untold).Message;

        Assert.Equal(
            (HarnessExit.FileFailed, $"{full.Message} Then, met beside it: {held.Message}", (UntoldPathException?)null),
            Taken(KnownCauses.BesideFailure(full, held)));
        Assert.Equal(
            (HarnessExit.Refused, $"the agent's key was refused. Then, met beside it: {full.Message}", (UntoldPathException?)null),
            Taken(KnownCauses.BesideFailure(refused, full)));
        Assert.Equal((HarnessExit.Refused, $"{full.Message} Then, met beside it: {refusal}", untold), Taken(KnownCauses.BesideFailure(full, untold)));
        Assert.Equal((HarnessExit.ConfigInvalid, $"an unknown key. Then, met beside it: {refusal}", untold), Taken(KnownCauses.BesideFailure(new ConfigException("an unknown key"), untold)));
        Assert.Equal(
            (HarnessExit.ToolMissing, $"the program 'claude' could not be started. Then, met beside it: {refusal}", untold),
            Taken(KnownCauses.BesideFailure(new ProgramStartException("claude", "the program 'claude' could not be started"), untold)));

        Exception[] passing =
        [
            KnownCauses.BesideFailure(Stopped(), full),
            KnownCauses.BesideFailure(new ConfigException("an unknown key"), full),
            KnownCauses.BesideFailure(new InvalidOperationException("it broke"), full),
            KnownCauses.BesideFailure(Stopped(), untold),
            KnownCauses.BesideFailure(KnownCauses.BesideFailure(Stopped(), full), untold),
            KnownCauses.BesideFailure(new InvalidOperationException("it broke"), untold),
        ];

        Assert.Equal([false, false, false, false, false, false], passing.Select(KnownCauses.UnplacedOrPlace));
        Assert.All(passing, raised => Assert.Throws<ArgumentException>(() => KnownCauses.PartWay(raised)));

        static (int, string, UntoldPathException?) Taken(Exception raised)
        {
            Assert.True(KnownCauses.UnplacedOrPlace(raised));
            var answered = KnownCauses.PartWay(raised);
            return (answered.ExitCode, answered.Why, answered.Untold);
        }
    }

    /// <summary>
    /// What several things met together mean is read by what each is, never by the type they were raised together as - a
    /// defect's, where a failure of a file is among them: each said, the first first; a place among them ends them refused,
    /// whatever failure it was met beside, carried on, while a stop and a program that could not start keep their code with
    /// the place carried; failures alone keep the first's code, a file's its own, whatever came after it; a true defect stays
    /// one, first or after a file's failure, the place said beside it and never carried. One raised alone means what it means, a file's failure its own code and words. The one
    /// reader that a word of a failure, a step stopped part way and an end beside a place ask. Red where any of them reads
    /// the type (KnownCauses.MeaningAmong, Words, PartWay, AfterTheEnd).
    /// </summary>
    [Fact]
    public void WhatSeveralThingsMetTogetherMean_IsReadByWhatEachIs_NeverByTheTypeTheyWereRaisedAs()
    {
        using var stop = new CancellationTokenSource();
        stop.Cancel();
        var untold = new UntoldPathException("/tree/locked/x", "/tree/locked", "is a directory this process may not look in");
        var refusal = KnownCauses.Refusal(untold).Message;
        var full = new IOException("There is not enough space on the disk.");
        var gone = new IOException("the console has gone");

        Assert.Equal((HarnessExit.FileFailed, "There is not enough space on the disk. Then, met beside it: the console has gone.", false, (UntoldPathException?)null), Read(KnownCauses.BesideFailure(full, gone)));
        Assert.Equal((HarnessExit.Refused, $"There is not enough space on the disk. Then, met beside it: {refusal}", false, untold), Read(KnownCauses.BesideFailure(full, untold)));
        Assert.Equal((HarnessExit.Refused, $"the copy could not be taken away. Then, met beside it: {refusal}", false, untold), Read(KnownCauses.BesideFailure(new HarnessException(HarnessExit.CommandFailed, "the copy could not be taken away"), untold)));
        Assert.Equal((HarnessExit.ToolMissing, $"'dotnet' was not found. Then, met beside it: {refusal}", false, untold), Read(KnownCauses.Beside(new ProgramStartException("dotnet", "'dotnet' was not found."), untold)));
        Assert.Equal((HarnessExit.Cancelled, $"Interrupted before completion. Then, met beside it: {refusal}", false, untold), Read(KnownCauses.Beside(new OperationCanceledException(stop.Token), untold)));
        Assert.Equal((HarnessExit.InternalError, $"Unexpected InvalidOperationException: it broke. Then, met beside it: {refusal}", true, (UntoldPathException?)null), Read(KnownCauses.Beside(new InvalidOperationException("it broke"), untold)));
        Assert.Equal(
            (HarnessExit.InternalError, "There is not enough space on the disk. Then, met beside it: Unexpected InvalidOperationException: it broke.", true, (UntoldPathException?)null),
            Read(KnownCauses.BesideFailure(full, new InvalidOperationException("it broke"))));
        Assert.Equal(
            (HarnessExit.Incomplete, "the host was lost. Then, met beside it: There is not enough space on the disk.", false, (UntoldPathException?)null),
            Read(KnownCauses.BesideFailure(new HarnessException(HarnessExit.Incomplete, "the host was lost"), full)));
        Assert.Equal((HarnessExit.FileFailed, "the console has gone", false, (UntoldPathException?)null), Read(gone));
        Assert.Equal((HarnessExit.Refused, refusal, false, untold), Read(untold));

        var placed = KnownCauses.BesideFailure(full, untold);

        Assert.Equal("There is not enough space on the disk. Then, met beside it: the console has gone.", KnownCauses.Words(KnownCauses.BesideFailure(full, gone)));
        Assert.Equal(new KnownCauses.PartWayOf(HarnessExit.Refused, $"There is not enough space on the disk. Then, met beside it: {refusal}") { Untold = untold }, KnownCauses.PartWay(placed, HarnessExit.Incomplete));
        var after = KnownCauses.AfterTheEnd(CommandOutcome.Ok("done"), placed, byThePlace: false);

        Assert.Equal((HarnessExit.Refused, $"done. Then, met beside it: There is not enough space on the disk. Then, met beside it: {refusal}"), (after.ExitCode, after.Message));

        static (int, string, bool, UntoldPathException?) Read(Exception raised)
        {
            var meaning = KnownCauses.MeaningAmong(raised);

            return (meaning.ExitCode, meaning.Message, meaning.Defect, meaning.Untold);
        }
    }

    /// <summary>
    /// An end of this tool's raised in a defect's code (70) is the defect that code says, wherever it is raised, read so by the
    /// one reader of an end (KnownCauses.Meaning) in its own words: alone a defect in 70; raised beside a place the walk could
    /// not see past, or beside a failure of a file, it ends them 70 as the defect it is, both said, the place never carried -
    /// never refused (13) with the defect hidden behind the place; raised together with either it is .NET's aggregate of them,
    /// as every defect beside another end is (KnownCauses.Together); and no catch that takes a failure no place made for an
    /// answer of its own takes it (KnownCauses.Unplaced, UnplacedOrPlace). Red where a defect's code is read as none.
    /// </summary>
    [Fact]
    public void AnEndInADefectsCode_IsADefectWhereverItIsRaised_BesideAPlaceEndingAsItWithBothSaid()
    {
        var untold = new UntoldPathException("/tree/locked/x", "/tree/locked", "is a directory this process may not look in");
        var full = new IOException("There is not enough space on the disk.");
        var defect = new HarnessException(HarnessExit.InternalError, "the run's ledger holds no fold 'f1' to settle");

        Assert.Equal((HarnessExit.InternalError, "the run's ledger holds no fold 'f1' to settle", true), (KnownCauses.Meaning(defect).ExitCode, KnownCauses.Meaning(defect).Message, KnownCauses.Meaning(defect).Defect));

        var placed = KnownCauses.BesideFailure(defect, untold);
        Assert.Equal(
            (HarnessExit.InternalError, "the run's ledger holds no fold 'f1' to settle." + MetBesideLocked, true, (UntoldPathException?)null),
            (KnownCauses.MeaningAmong(placed).ExitCode, KnownCauses.MeaningAmong(placed).Message, KnownCauses.MeaningAmong(placed).Defect, KnownCauses.MeaningAmong(placed).Untold));
        Assert.Equal<Exception>([defect, untold], Assert.IsType<AggregateException>(placed).InnerExceptions);

        var first = KnownCauses.BesideFailure(full, defect);
        Assert.Equal(
            (HarnessExit.InternalError, "There is not enough space on the disk. Then, met beside it: the run's ledger holds no fold 'f1' to settle.", true),
            (KnownCauses.MeaningAmong(first).ExitCode, KnownCauses.MeaningAmong(first).Message, KnownCauses.MeaningAmong(first).Defect));
        Assert.Equal<Exception>([full, defect], Assert.IsType<AggregateException>(first).InnerExceptions);

        Assert.Equal((false, false), (KnownCauses.Unplaced(defect), KnownCauses.UnplacedOrPlace(placed)));
        Assert.True(KnownCauses.Unplaced(new HarnessException(HarnessExit.CommandFailed, "the copy could not be taken away")));
    }

    /// <summary>
    /// An end of this tool's raised in a defect's code (70) carries no place and ends no run as a refusal, whatever it was
    /// raised with: the one reader of an end reads it as the defect it is (KnownCauses.Meaning), a defect's meaning names no
    /// place (MeaningOf.Untold), and no reader finds a place inside it (KnownCauses.PlaceAmong) - so it reads alike alone and
    /// beside another end. Red where the defect's meaning keeps the place or the refusal of the run it was raised with.
    /// </summary>
    [Fact]
    public void AnEndInADefectsCode_CarriesNoPlace_NorEndsEveryRun_WhateverItWasRaisedWith()
    {
        var untold = new UntoldPathException("/tree/locked/x", "/tree/locked", "is a directory this process may not look in");
        var defect = new HarnessException(HarnessExit.InternalError, "the run's ledger holds no fold 'f1' to settle") { Untold = untold, EndsEveryRun = true };
        var meaning = KnownCauses.Meaning(defect);

        Assert.Equal(
            (HarnessExit.InternalError, "the run's ledger holds no fold 'f1' to settle", true, (UntoldPathException?)null, false),
            (meaning.ExitCode, meaning.Message, meaning.Defect, meaning.Untold, meaning.EndsEveryRun));
        Assert.Null(KnownCauses.PlaceAmong(defect));
    }

    /// <summary>
    /// The one rule of the end a catch may answer as its own (KnownCauses.Answerable): an end of this tool's in any code but a
    /// defect's - a refusal, a failure, one that carries a place - and never one raised in a defect's code (70), which every
    /// catch that takes an end of this tool's by its type lets pass as it came; nor anything that is no end of this tool's - a
    /// file failure, a bare place, several raised together. Red where the rule takes a 70.
    /// </summary>
    [Fact]
    public void TheEndACatchMayAnswerAsItsOwn_IsAnyEndOfThisToolsButADefects()
    {
        var place = new UntoldPathException("/tree/locked/x", "/tree/locked", "is a directory this process may not look in");

        Assert.Equal(
            (true, true, true, false, false, false, false),
            (KnownCauses.Answerable(new HarnessException(HarnessExit.Refused, "the copy is held")),
                KnownCauses.Answerable(new HarnessException(HarnessExit.CommandFailed, "git could not hash the file")),
                KnownCauses.Answerable(new HarnessException(HarnessExit.Refused, "the copy is held") { Untold = place }),
                KnownCauses.Answerable(new HarnessException(HarnessExit.InternalError, "the fold went through and recorded no write")),
                KnownCauses.Answerable(new IOException("the disk is full")),
                KnownCauses.Answerable(place),
                KnownCauses.Answerable(new AggregateException(new HarnessException(HarnessExit.Refused, "the copy is held")))));
    }

    /// <summary>
    /// A code a host's agent answered is that host's end, never a defect of this process's, whatever its code: a host's answer
    /// in a defect's code (70) is taken by the one rule of the end a catch may answer as its own (KnownCauses.Answerable), read
    /// by the one reader of an end in that code and as no defect (KnownCauses.Meaning), and so are a copy of it and an end
    /// that says it in other words; an end of this process's own in that code is still none to take. Red where the rule reads
    /// the code alone, so one host's defect would end every other host's answer.
    /// </summary>
    [Fact]
    public void AHostsAnswerInADefectsCode_IsThatHostsEnd_TakenAndKeptInItsCode()
    {
        var answered = new HarnessException(HarnessExit.InternalError, "ssh pi: 'list-copies' exited 70: the agent met a defect") { AnsweredByAHost = true };
        var said = KnownCauses.InOtherWords(answered, why => $"its copies could not be listed: {why}");
        var copied = KnownCauses.Remarked(answered, cachesLock: false, markerUnread: false);
        var meaning = KnownCauses.Meaning(answered);

        Assert.Equal(
            (true, true, true, false),
            (KnownCauses.Answerable(answered), KnownCauses.Answerable(said), KnownCauses.Answerable(copied),
                KnownCauses.Answerable(new HarnessException(HarnessExit.InternalError, "the fold went through and recorded no write"))));
        Assert.Equal((HarnessExit.InternalError, false), (meaning.ExitCode, meaning.Defect));
        Assert.Equal(HarnessExit.InternalError, said.ExitCode);
    }

    /// <summary>
    /// A host's answer in a defect's code (70) raised together with what was met on the way out is that host's end still:
    /// taken by the one rule of the end a catch may answer as its own (KnownCauses.Answerable), and no defect, read as one end
    /// (KnownCauses.Meaning) as it is read part by part (KnownCauses.MeaningAmong) - in its own code beside a file the disk
    /// refused, and refused (13) beside a place, as any end that refuses no run is. One of this process's own beside the same
    /// is the defect it is. Red where the end the two are raised as is read apart from what it began as: the reader of its
    /// parts says no defect, the reader of the whole says one, and a full disk beside one host's 70 ends every other host's
    /// answer.
    /// </summary>
    [Fact]
    public void AHostsAnswerInADefectsCode_MetBesideAFailureOrAPlace_IsThatHostsEndStill()
    {
        var answered = new HarnessException(HarnessExit.InternalError, "ssh pi: 'list-copies' exited 70: the agent met a defect") { AnsweredByAHost = true };
        var full = new IOException("There is not enough space on the disk.");
        var untold = new UntoldPathException("/repo/.harness-config/locks.json", "/repo", UntoldPast.Why);
        var own = new HarnessException(HarnessExit.InternalError, "the fold went through and recorded no write");

        static (bool, int, bool, int, bool) Read(Exception together)
        {
            var (whole, parts) = (KnownCauses.Meaning(together), KnownCauses.MeaningAmong(together));
            return (KnownCauses.Answerable(together), whole.ExitCode, whole.Defect, parts.ExitCode, parts.Defect);
        }

        Assert.Equal((true, HarnessExit.InternalError, false, HarnessExit.InternalError, false), Read(KnownCauses.BesideFailure(answered, full)));
        Assert.Equal(
            (true, HarnessExit.InternalError, false, HarnessExit.InternalError, false),
            Read(KnownCauses.BesideFailure(KnownCauses.InOtherWords(answered, why => $"not listed: {why}"), full)));
        Assert.Equal((true, HarnessExit.Refused, false, HarnessExit.Refused, false), Read(KnownCauses.Together([answered, full, untold])));
        Assert.Equal(
            (false, true),
            (KnownCauses.Answerable(KnownCauses.BesideFailure(own, full)), KnownCauses.MeaningAmong(KnownCauses.BesideFailure(own, full)).Defect));
    }

    /// <summary>
    /// An end of this tool's raised in a defect's code (70) is raised as it came by every reader that says an end in words of
    /// its own, never handed to the owner of other words, which refuses a defect: a leg's restarts on its host say a refusal
    /// in theirs and pass the defect (DssHarness.Core.Runs.HostRestarts.On), and a fetch's 70 is no fetch that could not run
    /// (WorkflowResolution.CouldNotRun) - each asking the one reader of an end (KnownCauses.Meaning). Red where either reads a
    /// HarnessException by its type alone.
    /// </summary>
    [Fact]
    public void AnEndInADefectsCode_IsRaisedAsItCame_ByEachReaderThatSaysAnEndInItsOwnWords()
    {
        var restarts = DssHarness.Core.Runs.HostRestarts.None.Then("the host's DssHarness failed as a defect");
        var defect = new HarnessException(HarnessExit.InternalError, "the fold went through and recorded no write");
        var refused = new HarnessException(HarnessExit.CommandFailed, "the fetch could not run");

        Assert.Null(restarts.On(defect));
        Assert.Equal(
            (HarnessExit.CommandFailed, "the fetch could not run (retried once: the host's DssHarness failed as a defect)"),
            (restarts.On(refused)!.ExitCode, restarts.On(refused)!.Message));
        Assert.Equal(
            (false, true),
            (DssHarness.Core.Orchestration.Flow.WorkflowResolution.CouldNotRun(defect), DssHarness.Core.Orchestration.Flow.WorkflowResolution.CouldNotRun(refused)));
    }

    /// <summary>
    /// Whether several raised together are of a kind is read part by part, never by the type they were raised together as:
    /// two failures of a file raised together - by its type a refusal of this tool's (HarnessException), no file failure -
    /// are a file failure, as one alone is, however deep they
    /// were kept; a defect or a place among them makes them none. Red where it reads the type they were raised as, or the
    /// first part alone.
    /// </summary>
    [Fact]
    public void WhetherSeveralRaisedTogetherAreOfAKind_IsReadByEachOfThem()
    {
        var full = new IOException("There is not enough space on the disk.");
        var gone = new IOException("the console has gone");
        var untold = new UntoldPathException("/tree/locked/x", "/tree/locked", "is a directory this process may not look in");
        var together = KnownCauses.BesideFailure(full, gone);

        Assert.IsType<HarnessException>(together);
        Assert.False(KnownCauses.FileFailure(together));
        Assert.True(KnownCauses.EachIs(together, KnownCauses.FileFailure));
        Assert.True(KnownCauses.EachIs(KnownCauses.BesideFailure(together, new UnauthorizedAccessException("denied")), KnownCauses.FileFailure));
        Assert.True(KnownCauses.EachIs(full, KnownCauses.FileFailure));
        Assert.False(KnownCauses.EachIs(new InvalidOperationException("it broke"), KnownCauses.FileFailure));
        Assert.False(KnownCauses.EachIs(KnownCauses.BesideFailure(full, new InvalidOperationException("it broke")), KnownCauses.FileFailure));
        Assert.False(KnownCauses.EachIs(KnownCauses.BesideFailure(new InvalidOperationException("it broke"), full), KnownCauses.FileFailure));
        Assert.False(KnownCauses.EachIs(KnownCauses.BesideFailure(full, untold), KnownCauses.FileFailure));
        Assert.True(KnownCauses.EachIs(KnownCauses.BesideFailure(full, untold), static part => part is IOException or UntoldPathException));
    }

    /// <summary>
    /// Any number of things raised together are made in one step, in work linear in how many there are - each kept once
    /// beside those before it, and what they come to read once over them all (KnownCauses.Together) - and so are what the
    /// parts of a way out raise (EachPart.Met): each found as it was raised, in order, the first the end they began as, and
    /// read together by the one reader of it (KnownCauses.MeaningAmong) - failures of a file failed, each in its own words;
    /// a place among them, before or after them, refusing them. One alone is raised as it came. Red where
    /// they are raised two at a time, each step reading again all before it: the steps, and the words made at each, grow
    /// with the square of how many there are.
    /// </summary>
    [Fact]
    public void ThingsRaisedTogether_AreMadeInOneStep_InWorkLinearInHowManyThereAre()
    {
        static List<Exception> Failures(int size) => [.. Enumerable.Range(0, size).Select(index => new IOException($"line {index} could not be told"))];

        LinearWork.Holds(
            size =>
            {
                var failures = Failures(size);

                return () => KnownCauses.Together(failures);
            },
            100,
            "raised together");
        LinearWork.Holds(
            size =>
            {
                var parts = Failures(size).Select(failure => (Action)(() => throw failure)).ToList();

                return () => EachPart.Met(null, parts);
            },
            100,
            "the parts of a way out");

        var three = Failures(3);
        var untold = new UntoldPathException("/tree/locked/x", "/tree/locked", "is a directory this process may not look in");
        var together = KnownCauses.Together(three);
        var meaning = KnownCauses.MeaningAmong(together);

        Assert.Equal(three, KnownCauses.EachKept(together));
        Assert.Same(three[0], KnownCauses.FirstEnd(together));
        Assert.Equal(
            (HarnessExit.FileFailed, "line 0 could not be told. Then, met beside it: line 1 could not be told. Then, met beside it: line 2 could not be told.", false),
            (meaning.ExitCode, meaning.Message, meaning.Defect));
        Assert.Equal((HarnessExit.FileFailed, meaning.Message), (Assert.IsType<HarnessException>(together).ExitCode, together.Message));
        Assert.Same(three[0], KnownCauses.Together([three[0]]));
        Assert.Same(three[0], EachPart.Met(three[0], () => { }));
        Assert.Equal(
            (HarnessExit.Refused, untold),
            (Assert.IsType<HarnessException>(KnownCauses.Together([three[0], three[1], untold])).ExitCode, KnownCauses.PlaceAmong(KnownCauses.Together([three[0], three[1], untold]))));
        Assert.Equal(HarnessExit.Refused, Assert.IsType<HarnessException>(KnownCauses.Together([untold, three[0], three[1]])).ExitCode);

        // What those before a stop met last come to is said by what each is, never in the words of the type they were kept as.
        Assert.Equal(
            "line 0 could not be told. Then, met beside it: line 1 could not be told.",
            KnownCauses.ApartFromTheStop(KnownCauses.Together([three[0], three[1], new OperationCanceledException(new CancellationToken(canceled: true))])));
    }

    /// <summary>
    /// A raised end carries the place it names, findable through its meaning however it is worded: the refusal of a place
    /// carries that place; an end raised beside a place carries it - the first met, where the end carried one already - and
    /// a refusal that names none, or a defect, carries none.
    /// </summary>
    [Fact]
    public void ARaisedEndCarriesThePlaceItNames_FindableThroughItsMeaning_TheFirstMetKept()
    {
        var untold = new UntoldPathException("/tree/locked/x", "/tree/locked", "is a directory this process may not look in");
        var later = new UntoldPathException("/tree/other/y", "/tree/other", "is a directory this process may not look in");

        Assert.Same(untold, KnownCauses.Refusal(untold).Untold);
        Assert.Same(untold, KnownCauses.Meaning(untold).Untold);
        Assert.Same(untold, KnownCauses.Meaning(KnownCauses.Beside(Stopped(), untold)).Untold);
        Assert.Same(untold, KnownCauses.Meaning(KnownCauses.Beside(KnownCauses.Refusal(untold), later)).Untold);
        Assert.Same(untold, KnownCauses.Meaning(KnownCauses.Beside(KnownCauses.Beside(Stopped(), untold), later)).Untold);
        Assert.Null(KnownCauses.Meaning(new HarnessException(HarnessExit.ConfigInvalid, "the definition changed")).Untold);
        Assert.Null(KnownCauses.Meaning(KnownCauses.Beside(new InvalidOperationException("it broke"), untold)).Untold);
        Assert.Null(KnownCauses.Meaning(Stopped()).Untold);
    }

    /// <summary>
    /// Work done whole before an untold place was met tidying after it is said, its lines and facts kept, the place beside
    /// it in the words every untold place is refused in, ending it refused (13); work that did not succeed is no work done
    /// whole, and is refused - and a place is asked for before anything is read of the work.
    /// </summary>
    [Fact]
    public void WorkDoneWholeBeforeAnUntoldPlace_IsSaidAndKept_EndingRefused_AndNoOtherWorkIs()
    {
        var untold = new UntoldPathException("/tree/locked/x", "/tree/locked", "is a directory this process may not look in");
        var facts = new object();
        var done = CommandOutcome.Ok("deleted orchestrator 'o'", ["removed /o"]) with { Facts = facts };

        var said = KnownCauses.AfterWhole(done, untold);

        Assert.Equal(
            (HarnessExit.Refused, "deleted orchestrator 'o'." + MetBesideLocked),
            (said.ExitCode, said.Message));
        Assert.Equal(["removed /o"], said.Details!);
        Assert.Same(facts, said.Facts);

        Assert.Equal("done", Assert.Throws<ArgumentException>(() => KnownCauses.AfterWhole(CommandOutcome.Refused("no"), untold)).ParamName);
        Assert.Equal("done", Assert.Throws<ArgumentException>(() => KnownCauses.AfterWhole(CommandOutcome.Failed(HarnessExit.CommandFailed, "it failed"), untold)).ParamName);
        Assert.Equal("met", Assert.Throws<ArgumentNullException>(() => KnownCauses.AfterWhole(CommandOutcome.Refused("no"), null!)).ParamName);
        Assert.Equal("done", Assert.Throws<ArgumentNullException>(() => KnownCauses.AfterWhole(null!, untold)).ParamName);
    }

    /// <summary>
    /// An end in order that met an untold place on its way out stands, its lines and facts kept and its words said before
    /// the place: refused (13) where it succeeded - work done whole, as <c>AfterWhole</c> says it - or where the place
    /// itself brought the end about; with its own code otherwise - a question's pause, a stop, a failure - which 13 would
    /// hide behind "the harness could not tell".
    /// </summary>
    [Fact]
    public void AnEndInOrderBesideAnUntoldPlace_KeepsItsOwnCode_SaveDoneOrEndedByThePlace_WhichAreRefused()
    {
        var untold = new UntoldPathException("/tree/locked/x", "/tree/locked", "is a directory this process may not look in");
        var facts = new object();
        var done = CommandOutcome.Ok("done", ["d"]) with { Facts = facts };

        Assert.Equal(KnownCauses.AfterWhole(done, untold), KnownCauses.AfterTheEnd(done, untold, byThePlace: false));
        Assert.Equal(KnownCauses.AfterWhole(done, untold), KnownCauses.AfterTheEnd(done, untold, byThePlace: true));

        foreach (var code in (int[])[DssHarness.Core.Orchestration.Flow.FlowExit.Paused, HarnessExit.Cancelled, HarnessExit.CommandFailed, HarnessExit.Incomplete])
        {
            var ended = CommandOutcome.Failed(code, "it ended so", ["kept"]) with { Facts = facts };
            const string Said = "it ended so." + MetBesideLocked;

            Assert.Equal(ended with { Message = Said }, KnownCauses.AfterTheEnd(ended, untold, byThePlace: false));
            Assert.Equal(ended with { ExitCode = HarnessExit.Refused, Message = Said }, KnownCauses.AfterTheEnd(ended, untold, byThePlace: true));
        }

        Assert.Equal("ended", Assert.Throws<ArgumentNullException>(() => KnownCauses.AfterTheEnd(null!, untold, byThePlace: false)).ParamName);
        Assert.Equal("met", Assert.Throws<ArgumentNullException>(() => KnownCauses.AfterTheEnd(done, null!, byThePlace: false)).ParamName);
    }

    /// <summary>
    /// An end in order that met, on its way out, a refusal in words of its own carrying an untold place - a read-only agent's
    /// deletion's - says that refusal whole after its own words, as a failure met beside an end is said: what the refusal
    /// said is never cut down to the bare place. The code is the one an end beside the place keeps. An end that names no
    /// place, or a defect, is no place met, and is refused.
    /// </summary>
    [Fact]
    public void AnEndInOrderBesideARefusalCarryingAPlace_SaysTheRefusalsOwnWords_ByTheRuleOfAPlace()
    {
        var untold = new UntoldPathException("/tree/locked/x", "/tree/locked", "is a directory this process may not look in");
        var refused = KnownCauses.RefusalOf(KnownCauses.PartWay(untold, HarnessExit.Incomplete).Outcome("stopped"), "agent 'a1' was not deleted: its tree could not be looked into");
        var facts = new object();
        var done = CommandOutcome.Ok("done", ["d"]) with { Facts = facts };
        var paused = CommandOutcome.Failed(DssHarness.Core.Orchestration.Flow.FlowExit.Paused, "paused on q1", ["kept"]) with { Facts = facts };
        const string Then = " Then, met beside it: agent 'a1' was not deleted: its tree could not be looked into.";

        Assert.Equal(done with { ExitCode = HarnessExit.Refused, Message = "done." + Then }, KnownCauses.AfterTheEnd(done, refused, byThePlace: false));
        Assert.Equal(paused with { Message = "paused on q1." + Then }, KnownCauses.AfterTheEnd(paused, refused, byThePlace: false));
        Assert.Equal(paused with { ExitCode = HarnessExit.Refused, Message = "paused on q1." + Then }, KnownCauses.AfterTheEnd(paused, refused, byThePlace: true));
        Assert.Equal("met", Assert.Throws<ArgumentException>(() => KnownCauses.AfterTheEnd(done, new HarnessException(HarnessExit.Refused, "no place here"), byThePlace: false)).ParamName);
        Assert.Equal("met", Assert.Throws<ArgumentException>(() => KnownCauses.AfterTheEnd(paused, new InvalidOperationException("a defect"), byThePlace: false)).ParamName);
    }

    /// <summary>
    /// An end and what was met beside it are said in one sentence, by one writer, whatever letter what was met begins
    /// with: a refusal in words of its own that begins with a capital - a read-only agent's deletion's - and the refusal of
    /// a bare place read the same after an end in order (AfterTheEnd) and after an end raised (BesideFailure), each first
    /// letter as it is, never spliced in mid-sentence as "Then Agent" or "Then Where".
    /// </summary>
    [Fact]
    public void AnEndAndWhatWasMetBesideIt_AreOneSentence_WhateverLetterWhatWasMetBeginsWith()
    {
        var untold = new UntoldPathException("/tree/locked/x", "/tree/locked", "is a directory this process may not look in");
        var refused = KnownCauses.RefusalOf(KnownCauses.PartWay(untold, HarnessExit.Incomplete).Outcome("stopped"), "Agent 'a1' of 'r1' is not deleted yet: its tree could not be looked into");
        var paused = CommandOutcome.Failed(DssHarness.Core.Orchestration.Flow.FlowExit.Paused, "paused on q1");
        const string Met = " Then, met beside it: Agent 'a1' of 'r1' is not deleted yet: its tree could not be looked into.";

        Assert.Equal("paused on q1." + Met, KnownCauses.AfterTheEnd(paused, refused, byThePlace: false).Message);
        Assert.Equal("Interrupted before completion." + Met, KnownCauses.BesideFailure(Stopped(), refused).Message);
        Assert.Equal("paused on q1." + MetBesideLocked, KnownCauses.AfterTheEnd(paused, KnownCauses.Refusal(untold), byThePlace: false).Message);
        Assert.Equal("paused on q1." + MetBesideLocked, KnownCauses.AfterTheEnd(paused, untold, byThePlace: false).Message);
        Assert.Equal("Interrupted before completion." + MetBesideLocked, KnownCauses.BesideFailure(Stopped(), untold).Message);
    }

    /// <summary>
    /// The place the rows here meet, said after an end's own words, as every end beside it says it: the refusal's words
    /// after "Then, met beside it:", their capital as it is, none recased - and the end's words keep their own first letter.
    /// </summary>
    private const string MetBesideLocked = " Then, met beside it: Where '/tree/locked/x' leads cannot be told past '/tree/locked', which is a directory this process may not look in: "
        + "a name past it may be a link that leads anywhere, so nothing was done through that path; let this user look there, or use a path that does not pass it.";

    /// <summary>A stop someone gave, as every stop is raised: on the token that gave it, which is cancelled.</summary>
    private static OperationCanceledException Stopped() => new(new CancellationToken(canceled: true));

    private static void AssertMeaning(Exception exception, int exitCode, string message, bool defect)
    {
        var meaning = KnownCauses.Meaning(exception);

        Assert.Equal(exitCode, meaning.ExitCode);
        Assert.Equal(message, meaning.Message);
        Assert.Equal(defect, meaning.Defect);
    }

    /// <summary>
    /// A failure to write a file is the name's where the system takes no file so named - too long, or a form it refuses, on
    /// Windows told by its error alone - and no other is: a full disk, a right this user lacks, links that lead round and a
    /// refusal of the tool's own would meet another name alike.
    /// </summary>
    [Fact]
    public void NameRefused_IsOfTheNameAlone()
    {
        Assert.True(KnownCauses.NameRefused(new PathTooLongException("too long")));
        Assert.True(KnownCauses.NameRefused(new NoPathException("no path")));
        Assert.Equal(OperatingSystem.IsWindows(), KnownCauses.NameRefused(new IOException("no file can be named so", unchecked((int)0x8007007B))));
        Assert.Equal(OperatingSystem.IsWindows(), KnownCauses.NameRefused(new IOException("no path", unchecked((int)0x800700A1))));
        Assert.False(KnownCauses.NameRefused(new IOException("the disk is full", unchecked((int)0x80070070))));
        Assert.False(KnownCauses.NameRefused(new UnauthorizedAccessException("denied")));
        Assert.False(KnownCauses.NameRefused(new LinkCycleException("round", "step")));
        Assert.False(KnownCauses.NameRefused(new HarnessException(HarnessExit.Refused, "refused")));
    }

    /// <summary>
    /// The HRESULT .NET gives a Windows error and the error read back from it have one owner each, side by side: every
    /// error the name test reads comes back whole, an HRESULT already one comes back as no error, and a failure of another
    /// facility, or one not marked a failure, carries none. Red where the reading back keeps a rule of its own that the
    /// conversion does not share (WindowsHolds.ErrorOf).
    /// </summary>
    [Fact]
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public void AWindowsErrorReadBackFromItsHResult_IsTheErrorItWas()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows' file calls raise a system error as an HRESULT the tool reads back.");

        Assert.Equal(
            ((int?)123, (int?)161, (int?)112, (int?)0x7FFF),
            (WindowsHolds.ErrorOf(WindowsHolds.HResultOf(123)), WindowsHolds.ErrorOf(WindowsHolds.HResultOf(161)), WindowsHolds.ErrorOf(WindowsHolds.HResultOf(112)), WindowsHolds.ErrorOf(WindowsHolds.HResultOf(0x7FFF))));
        Assert.Equal(
            ((int?)null, (int?)null, (int?)null),
            (WindowsHolds.ErrorOf(unchecked((int)0x80131620)), WindowsHolds.ErrorOf(0x0007007B), WindowsHolds.ErrorOf(123)));
    }

    /// <summary>
    /// A name no entry can have is told by one owner in the file-system layer, whichever reading met it: what a held walk
    /// raises for it and what .NET raises writing a file by it are both answered so (<see cref="HeldDirectory.NoEntryNamed"/>),
    /// and the catch that advises another name asks that owner. Red where either reading tells the name by codes or types of
    /// its own that the other does not share.
    /// </summary>
    [Fact]
    public void ANameNoEntryCanHave_IsToldByTheFileSystemsOneOwner_WhicheverReadingMetIt()
    {
        using var temp = new TempDirectory();
        var named = Path.Join(temp.Path, OperatingSystem.IsWindows() ? "a*b" : new string('n', 300));

        var walked = Assert.Throws<NoPathException>(() => LinkPaths.Resolve(named));
        var written = Assert.ThrowsAny<IOException>(() => File.WriteAllText(named, "x"));

        Assert.Equal((true, true), (HeldDirectory.NoEntryNamed(walked), HeldDirectory.NoEntryNamed(written)));
        Assert.Equal((true, true), (KnownCauses.NameRefused(walked), KnownCauses.NameRefused(written)));
        Assert.False(HeldDirectory.NoEntryNamed(new IOException("the disk is full", unchecked((int)0x80070070))));
    }

    /// <summary>
    /// A place held made once that was removed (<see cref="PlaceRemovedException"/>) means one thing however it is read: the
    /// work refused (13) in the removal's own words, never a defect - by itself (<see cref="KnownCauses.Meaning"/>), by the
    /// one reader of what was raised (<see cref="KnownCauses.MeaningAmong"/>), and in the code a failure no place made
    /// answers in (<see cref="KnownCauses.UnplacedCode"/>); a file failure beside it keeps its own code. Red where any reading
    /// takes it for a defect, or for a file failure of the write's own (16).
    /// </summary>
    [Fact]
    public void APlaceHeldMadeOnceRemoved_MeansOneThing_HoweverItIsRead()
    {
        var removed = new PlaceRemovedException("/runs/r1/asks/s1", "/runs/r1/asks/s1/work", new DirectoryNotFoundException("gone"));
        var said = "'/runs/r1/asks/s1' was removed, and is not made again, so '/runs/r1/asks/s1/work' at or beneath it was not made";

        Assert.Equal(new KnownCauses.MeaningOf(HarnessExit.Refused, said, Defect: false), KnownCauses.Meaning(removed));
        Assert.Equal(new KnownCauses.MeaningOf(HarnessExit.Refused, said, Defect: false), KnownCauses.MeaningAmong(removed));
        Assert.Equal((HarnessExit.Refused, HarnessExit.FileFailed), (KnownCauses.UnplacedCode(removed), KnownCauses.UnplacedCode(new IOException("the disk is full"))));
    }

    /// <summary>
    /// A child whose output could be read no more, so it was stopped (<see cref="ChildOutputUnreadException"/>), ends in one
    /// code however it is met - by itself (<see cref="KnownCauses.Meaning"/>), by the one reader of what was raised
    /// (<see cref="KnownCauses.MeaningAmong"/>), said in other words (<see cref="KnownCauses.InOtherWords"/>), raised beside
    /// another end or together with more (<see cref="KnownCauses.BesideFailure"/>, <see cref="KnownCauses.Together"/>), and as
    /// what stopped work part way (<see cref="KnownCauses.PartWay(Exception)"/>): 3, unmeasured, to be run again - never a file
    /// failure's 16, though it is raised as one - while an end it is met beside keeps that end's code. Red where the one owner
    /// of the code of a failure no place made (<see cref="KnownCauses.UnplacedCode"/>) reads it as any other file failure.
    /// </summary>
    [Fact]
    public void AChildWhoseOutputCouldBeReadNoMore_EndsInOneCode_HoweverItIsMet()
    {
        var unread = new ChildOutputUnreadException("dotnet", new IOException("the pipe is broken"), uncontained: null);
        var full = new IOException("the disk is full");
        var said = "what 'dotnet' wrote could be read no more, so it was stopped: the pipe is broken";
        var inputsMoved = DssHarness.Core.Execution.LegExit.InputsMoved;
        var worded = KnownCauses.InOtherWords(unread, why => $"the step ended: {why}");
        var beside = KnownCauses.MeaningAmong(KnownCauses.BesideFailure(unread, full));

        Assert.Equal(new KnownCauses.MeaningOf(inputsMoved, said, Defect: false), KnownCauses.Meaning(unread));
        Assert.Equal(new KnownCauses.MeaningOf(inputsMoved, said, Defect: false), KnownCauses.MeaningAmong(unread));
        Assert.Equal(inputsMoved, KnownCauses.UnplacedCode(unread));
        Assert.Equal((inputsMoved, $"the step ended: {said}."), (worded.ExitCode, worded.Message));
        Assert.Equal((inputsMoved, $"{said}. Then, met beside it: the disk is full."), (beside.ExitCode, beside.Message));
        Assert.Equal(inputsMoved, KnownCauses.Meaning(KnownCauses.Together([unread, full, new IOException("the console has gone")])).ExitCode);
        Assert.Equal(new KnownCauses.PartWayOf(inputsMoved, said), KnownCauses.PartWay(unread));
        Assert.Equal(HarnessExit.FileFailed, KnownCauses.Meaning(KnownCauses.BesideFailure(full, unread)).ExitCode);
    }

    /// <summary>
    /// Every kind of failure no place made that the one owner of its code names (<see cref="KnownCauses.UnplacedCode"/>) - a
    /// refusal of this tool's, a place held made once that was removed, a child whose output could be read no more, and any
    /// other file failure: a full disk, a denied path, the system's abort of a call - ends in that code, never a defect, read
    /// by itself by the per-part table (<see cref="KnownCauses.Meaning"/>) exactly as by the one reader of an end
    /// (<see cref="KnownCauses.MeaningAmong"/>), so no reader that asks the table of one part alone can read a full disk as
    /// this tool's defect; and the table asks that owner alone, listing none of their types a second time. Red where
    /// Meaning reads any file failure apart from UnplacedCode, or names a type of its own beside it.
    /// </summary>
    [Fact]
    public void EveryFailureNoPlaceMade_EndsInTheCodeItsOneOwnerGives_ReadAloneOrAmongMore()
    {
        Exception[] each =
        [
            new HarnessException(HarnessExit.ToolMissing, "dotnet is missing."),
            new PlaceRemovedException("/runs/r1/asks/s1", "/runs/r1/asks/s1/work", new DirectoryNotFoundException("gone")),
            new ChildOutputUnreadException("dotnet", new IOException("the pipe is broken"), uncontained: null),
            new IOException("the disk is full"),
            new UnauthorizedAccessException("Access to the path is denied."),
            new OperationCanceledException("the system ended the read"),
        ];

        foreach (var unplaced in each)
        {
            Assert.Equal(KnownCauses.MeaningAmong(unplaced), KnownCauses.Meaning(unplaced));
            Assert.Equal((KnownCauses.UnplacedCode(unplaced), false), (KnownCauses.Meaning(unplaced).ExitCode, KnownCauses.Meaning(unplaced).Defect));
        }

        Assert.Equal(
            [HarnessExit.ToolMissing, HarnessExit.Refused, DssHarness.Core.Execution.LegExit.InputsMoved, HarnessExit.FileFailed, HarnessExit.FileFailed, HarnessExit.FileFailed],
            each.Select(unplaced => KnownCauses.Meaning(unplaced).ExitCode));

        var source = Prose.Raw("src", "DssHarness.Core", "Results", "KnownCauses.cs");
        var start = source.IndexOf("    public static MeaningOf Meaning(Exception exception)", StringComparison.Ordinal);
        var meaning = source[start..source.IndexOf("    /// <summary>", start, StringComparison.Ordinal)];

        Assert.DoesNotContain("ChildOutputUnreadException", meaning, StringComparison.Ordinal);
        Assert.DoesNotContain("PlaceRemovedException", meaning, StringComparison.Ordinal);
    }

    /// <summary>
    /// What stopped work ends it in one code, by the one owner of it (<see cref="KnownCauses.CodeOfWhatStopped(Exception)"/>):
    /// a stop interrupted, alone or with failures of its run's handlers raised together after it; a code raised kept - a
    /// file failure said in other words, a refusal naming a place; any other file failure 16, a place held made once that
    /// was removed 13; a configuration that no longer loads 12; a program that would not start 14 - each the code the one reader
    /// of an end gives it (KnownCauses.MeaningAmong); an end of this tool's raised in a defect's code 70, alone or beside a
    /// failure of a file, kept as the defect it is, never git's failing; and any other defect by that reader git's failing
    /// (20). An answer that did not succeed ends it in its own code, kept, and one that succeeded stopped nothing. Red where any
    /// of them but the last kind reads as git's failing, or the code is spelled again beside that reader's table rather than
    /// read from it.
    /// </summary>
    [Fact]
    public void WhatStoppedWork_EndsItInItsOwnCode_ByTheOneOwnerOfIt()
    {
        static OperationCanceledException Stop() => new(new CancellationToken(canceled: true));
        var place = new UntoldPathException("/locked/x", "/locked", "is a directory this process may not look in");
        (Exception Stopped, int Code)[] each =
        [
            (Stop(), HarnessExit.Cancelled),
            (KnownCauses.Together([Stop(), new IOException("the handler's file could not be written")]), HarnessExit.Cancelled),
            (new HarnessException(HarnessExit.FileFailed, "The disk is full."), HarnessExit.FileFailed),
            (KnownCauses.Refusal(place), HarnessExit.Refused),
            (new IOException("the disk is full"), HarnessExit.FileFailed),
            (new PlaceRemovedException("/runs/r1/asks/s1", "/runs/r1/asks/s1/work", new DirectoryNotFoundException("gone")), HarnessExit.Refused),
            (new ConfigException("config.json does not load"), HarnessExit.ConfigInvalid),
            (new ProgramStartException("git", "git would not start."), HarnessExit.ToolMissing),
            (new HarnessException(HarnessExit.InternalError, "the run's ledger holds no fold 'f1' to settle"), HarnessExit.InternalError),
            (KnownCauses.Together([new IOException("the disk is full"), new HarnessException(HarnessExit.InternalError, "the fold went through and recorded no write")]), HarnessExit.InternalError),
            (new System.Text.Json.JsonException("a record that does not read"), HarnessExit.CommandFailed),
        ];

        Assert.Equal(each.Select(one => one.Code), each.Select(one => KnownCauses.CodeOfWhatStopped(one.Stopped)));
        Assert.Equal(
            [HarnessExit.Cancelled, HarnessExit.Refused, HarnessExit.FileFailed],
            new[] { HarnessExit.Cancelled, HarnessExit.Refused, HarnessExit.FileFailed }.Select(code => KnownCauses.CodeOfWhatStopped(CommandOutcome.Failed(code, "Stopped."))));
        Assert.Equal(
            "Only an answer that did not succeed stopped work; this one succeeded. (Parameter 'stopped')",
            Assert.Throws<ArgumentException>(() => KnownCauses.CodeOfWhatStopped(CommandOutcome.Ok("Done."))).Message);
    }

    /// <summary>
    /// A stop that is no defect is a stop by itself, or with a failure no place made or a place met beside it; a stop raised
    /// together with a defect is none, nor is a defect with a stop met beside it, nor anything that is no stop: the one rule
    /// every stop catch reads, so a defect is never hidden behind a stop. Red where a stop beside a defect reads as a stop
    /// (KnownCauses.StoppedWithoutDefect).
    /// </summary>
    [Fact]
    public void AStopThatIsNoDefect_IsAStopWithNoDefectAmongWhatWasRaisedTogether()
    {
        OperationCanceledException Stop() => new(new CancellationToken(canceled: true));
        var place = new UntoldPathException("/locked/x", "/locked", "is a directory this process may not look in");

        Assert.Equal<bool>(
            [true, true, true, false, false, false],
            new Exception[]
            {
                Stop(),
                KnownCauses.BesideFailure(Stop(), new IOException("the disk is full")),
                KnownCauses.BesideFailure(Stop(), place),
                KnownCauses.BesideFailure(Stop(), new InvalidOperationException("broke")),
                KnownCauses.BesideFailure(new InvalidOperationException("broke"), Stop()),
                new IOException("the disk is full"),
            }.Select(KnownCauses.StoppedWithoutDefect));
    }

    /// <summary>
    /// A stop with nothing to say beside it is a stop by itself, or with a failure no place made met beside it; a stop raised
    /// together with a place - bare or carried by a refusal - is none, nor one raised together with a defect, nor anything
    /// that is no stop: the one rule of a catch that answers a stop as its own and lets a place pass to its caller. Red where
    /// a stop beside a place reads as one with nothing to say (KnownCauses.StoppedWithNothingToSay).
    /// </summary>
    [Fact]
    public void AStopWithNothingToSay_IsAStopWithNeitherADefectNorAPlaceAmongWhatWasRaisedTogether()
    {
        OperationCanceledException Stop() => new(new CancellationToken(canceled: true));
        var place = new UntoldPathException("/locked/x", "/locked", "is a directory this process may not look in");

        Assert.Equal<bool>(
            [true, true, false, false, false, false, false],
            new Exception[]
            {
                Stop(),
                KnownCauses.BesideFailure(Stop(), new IOException("the disk is full")),
                KnownCauses.BesideFailure(Stop(), place),
                KnownCauses.BesideFailure(Stop(), KnownCauses.Refusal(place)),
                KnownCauses.BesideFailure(Stop(), new InvalidOperationException("broke")),
                KnownCauses.BesideFailure(new InvalidOperationException("broke"), Stop()),
                new IOException("the disk is full"),
            }.Select(KnownCauses.StoppedWithNothingToSay));
    }

    /// <summary>
    /// Nothing to say beside an end is neither a defect nor a place among what was raised together - a stop or a failure no
    /// place made, by itself or beside more of them - whatever the end is, a stop or none: and a stop with nothing to say is
    /// exactly a stop that has nothing to say, one rule for both. Red where a place, bare or carried by a refusal, or a
    /// defect reads as nothing to say, or the stop's rule drifts from it (KnownCauses.NothingToSay,
    /// KnownCauses.StoppedWithNothingToSay).
    /// </summary>
    [Fact]
    public void NothingToSay_IsNeitherADefectNorAPlace_AndAStopWithNothingToSayIsAStopThatHasNothingToSay()
    {
        OperationCanceledException Stop() => new(new CancellationToken(canceled: true));
        var place = new UntoldPathException("/locked/x", "/locked", "is a directory this process may not look in");
        Exception[] raised =
        [
            Stop(),
            KnownCauses.BesideFailure(Stop(), new IOException("the disk is full")),
            KnownCauses.BesideFailure(Stop(), place),
            KnownCauses.BesideFailure(Stop(), new InvalidOperationException("broke")),
            new IOException("the disk is full"),
            KnownCauses.BesideFailure(new IOException("the disk is full"), new HarnessException(HarnessExit.Refused, "refused")),
            place,
            KnownCauses.Refusal(place),
            KnownCauses.BesideFailure(new IOException("the disk is full"), place),
            new InvalidOperationException("broke"),
        ];

        Assert.Equal<bool>([true, true, false, false, true, true, false, false, false, false], raised.Select(KnownCauses.NothingToSay));
        Assert.Equal(
            raised.Select(end => KnownCauses.Stopped(end) && KnownCauses.NothingToSay(end)),
            raised.Select(KnownCauses.StoppedWithNothingToSay));
    }

    /// <summary>
    /// What an answer says beyond what it said is read by one walk over what was said, then what was met
    /// (<see cref="KnownCauses.Unsaid"/>): a place and a failure no place made met again in the same words are said already,
    /// so nothing is left; a failure no place made beside a place said is kept in its own words; one met nothing of which
    /// was said is kept as it came; and one holding what no answer in order takes alone - a configuration's refusal beside
    /// a place said - is kept whole, which <see cref="KnownCauses.MetOnTheWayOut"/> takes, never the refusal alone. Red
    /// where a failure is told apart by its reference alone, or a part no such answer takes is left by itself.
    /// </summary>
    [Fact]
    public void WhatWasMetBeyondWhatWasSaid_IsTheOneWalksOverBoth_ARefusalBesideAPlaceKeptWhole()
    {
        const string Full = "There is not enough space on the disk.";
        static UntoldPathException Place() => new("/tree/locked/x", "/tree/locked", "is a directory this process may not look in");
        var said = KnownCauses.Together([Place(), new IOException(Full)]);
        var fullAgain = new IOException(Full);
        var refusedBeside = KnownCauses.Together([new ConfigException("the configuration names no such leg."), Place()]);
        var another = new UntoldPathException("/tree/other/y", "/tree/other", "is a directory this process may not look in");

        Assert.Null(KnownCauses.Unsaid([said], [KnownCauses.Together([Place(), fullAgain])]));
        Assert.Null(KnownCauses.Unsaid([said], [said]));
        Assert.Equal([fullAgain, another], KnownCauses.EachUnsaid([], [fullAgain, new IOException(Full), another]));
        Assert.Same(fullAgain, KnownCauses.Unsaid([Place()], [KnownCauses.Together([Place(), fullAgain])]));
        Assert.Same(another, KnownCauses.Unsaid([said], [another]));
        Assert.Same(refusedBeside, KnownCauses.Unsaid([said], [refusedBeside]));
        Assert.Equal(
            KnownCauses.AfterTheEnd(CommandOutcome.Refused("ended"), refusedBeside, byThePlace: false).Message,
            KnownCauses.MetOnTheWayOut(CommandOutcome.Refused("ended"), KnownCauses.Unsaid([said], [refusedBeside])!).Message);
    }

    /// <summary>
    /// The two marks given to a failure already raised - the workflow cache's lock that could not be taken, and a copy's
    /// removal refused because its marker cannot be read - are each given by its one maker alone
    /// (<see cref="HarnessException.TheCachesLock"/>, <see cref="HarnessException.TheMarkerUnread"/>), raised in the
    /// failure's place: its code, words, what it carries and every other mark kept, the failure it was made from never
    /// changed - and neither mark can be set once a failure is made, each taking a value only as one is made.
    /// </summary>
    [Fact]
    public void AMarkOfAFailureAlreadyRaised_IsMadeByItsOneMaker_EveryOtherMarkKept()
    {
        var untold = new UntoldPathException("/cache/entries", "/cache", "the disk would not say");
        var inner = new IOException("the system refused it");
        var failed = new HarnessException(HarnessExit.FileFailed, "the lock could not be opened.", inner)
        {
            Untold = untold,
            Cause = "the system refused it",
            Unreadable = true,
            NoFile = NoFileReason.Nothing,
            Changed = true,
            Unmeasured = true,
            EndsEveryRun = true,
            CachesOwn = true,
            KeptBy = new Core.Sync.WorkerLeft("/copy", "a run holds it", Core.Sync.WorkerLeftAs.Held),
        };
        failed.Data["carried"] = "kept";

        var locked = failed.TheCachesLock();
        var unread = failed.TheMarkerUnread();
        var both = locked.TheMarkerUnread();

        foreach (var (marked, cachesLock, markerUnread) in new[] { (locked, true, false), (unread, false, true), (both, true, true) })
        {
            Assert.Same(failed.KeptBy, marked.KeptBy);
            Assert.Equal(
                (HarnessExit.FileFailed, "the lock could not be opened.", (Exception)inner, untold, "the system refused it", true, NoFileReason.Nothing, true, true, true, true, cachesLock, markerUnread, (object?)"kept"),
                (marked.ExitCode, marked.Message, marked.InnerException!, marked.Untold!, marked.Cause, marked.Unreadable, marked.NoFile, marked.Changed, marked.Unmeasured, marked.EndsEveryRun, marked.CachesOwn, marked.CachesLock, marked.MarkerUnread, marked.Data["carried"]));
        }

        Assert.Equal((false, false), (failed.CachesLock, failed.MarkerUnread));

        foreach (var mark in new[] { nameof(HarnessException.CachesLock), nameof(HarnessException.MarkerUnread) })
        {
            var setter = typeof(HarnessException).GetProperty(mark)!.SetMethod!;

            Assert.Equal(
                (mark, true, true),
                (mark, setter.IsAssembly, setter.ReturnParameter.GetRequiredCustomModifiers().Contains(typeof(System.Runtime.CompilerServices.IsExternalInit))));
        }
    }

    /// <summary>
    /// No more memory, said of work over what is longer than any string .NET makes, is of that, not of the machine: it says so by its
    /// length, and any other failure keeps its own words. One byte less, it is the machine's.
    /// </summary>
    [Fact]
    public void NoMoreMemory_OfWhatIsLongerThanAnyObject_IsNotTheMachines()
    {
        const long Longest = DssHarness.Core.Processes.ProcessRunner.LongestLine;
        var memory = new OutOfMemoryException();

        Assert.Equal((true, false), (KnownCauses.OutOfMemory(memory, Longest), KnownCauses.OutOfMemory(memory, Longest + 1)));
        Assert.Equal("it is 1,073,741,792 bytes long, and what was made of it is past the largest object .NET makes", KnownCauses.OfItsLength(memory, Longest + 1));
        Assert.Equal("a table is broken", KnownCauses.OfItsLength(new InvalidOperationException("a table is broken."), Longest + 1));
    }

    /// <summary>Memory that ran out is told through whatever carries it: raised for it, among those raised together, or kept beside an end; no other failure is it.</summary>
    [Fact]
    public void MemoryThatRanOut_IsToldThroughWhateverCarriesIt()
    {
        var memory = new OutOfMemoryException();
        var file = new IOException("a file");

        Assert.All(
            new Exception[]
            {
                memory,
                new InsufficientMemoryException(),
                new TypeInitializationException("T", memory),
                new AggregateException(file, new InvalidOperationException("a task", memory)),
                KnownCauses.Together([new HarnessException(HarnessExit.Refused, "refused"), memory]),
            },
            each => Assert.True(KnownCauses.OutOfMemory(each)));
        Assert.All(new Exception[] { file, new AggregateException(file, file), new InvalidOperationException("no", file) }, each => Assert.False(KnownCauses.OutOfMemory(each)));
    }
}
