using System.Runtime.CompilerServices;
using DssHarness.Core.Configuration;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Output;
using DssHarness.Core.Processes;

namespace DssHarness.Core.Results;

/// <summary>
/// The exceptions whose cause this build already has a name for, and what each means.
/// </summary>
/// <remarks>
/// One table for the two places that turn an exception into an outcome: the command runner, which
/// ends a whole command, and the leg executor, which records one leg and lets the others go on.
/// Each used to decide for itself, and they disagreed about the same exception: a program that would
/// not start was a missing tool to the one and a defect in the harness to the other. So cmake missing
/// from a host read as exit 14 when a command was typed there, and as a poisoned leg — exit 70, "the
/// harness broke" — when a run placed a leg there. A missing program on a host is that host's
/// problem, and a defect is this tool's; sending a reader after the wrong one costs the whole of
/// the time they spend looking.
/// <para>
/// Each reader says it in its own terms. A command ends with the exit code named here; a leg that
/// was already running when one of these stopped it has failed, for the cause named - see
/// <see cref="Names"/>.
/// </para>
/// </remarks>
public static class KnownCauses
{
    /// <summary>
    /// Whether <paramref name="exception"/> has a cause this build can name, rather than being a
    /// defect in it.
    /// </summary>
    /// <param name="exception">What was thrown.</param>
    public static bool Names(Exception exception) => ExitCodeFor(exception) is not null;

    /// <summary>
    /// The exit code <paramref name="exception"/> means, or <see langword="null"/> when its cause is
    /// not one this build can name.
    /// </summary>
    /// <param name="exception">What was thrown.</param>
    public static int? ExitCodeFor(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        return exception switch
        {
            // Missing, or there and unable to start: either way the instrument never ran.
            ProgramStartException => HarnessExit.ToolMissing,
            _ => null,
        };
    }

    /// <summary>What an exception that ended a command means, in the terms its front ends answer in.</summary>
    /// <param name="ExitCode">The code the command exits with.</param>
    /// <param name="Message">The line it ends on.</param>
    /// <param name="Defect">Whether this is a defect in this tool, rather than a failure of the thing asked about.</param>
    public sealed record MeaningOf(int ExitCode, string Message, bool Defect)
    {
        /// <summary>
        /// The place the walk could not see past the end names, where it names one (<see cref="HarnessException.Untold"/>):
        /// findable as a place however the end was worded - beside a second place, a cancellation or a refusal - never only
        /// in its words. <see langword="null"/> where it names none, a defect's among them.
        /// </summary>
        public UntoldPathException? Untold { get; init; }

        /// <summary>
        /// Whether the end is, or began as, a failure met at what every run decides by
        /// (<see cref="HarnessException.EndsEveryRun"/>): carried as the place is, however the end was worded or whatever was
        /// met beside it, so what was raised together keeps ending the run in its own code (<see cref="RefusalOfTheRun"/>).
        /// </summary>
        public bool EndsEveryRun { get; init; }
    }

    /// <summary>
    /// What <paramref name="exception"/>, raised by itself, means: the code it ends in, the line it says, and whether it is
    /// a defect in this tool - an end of this tool's raised in a defect's code (<see cref="HarnessExit.InternalError"/>) one,
    /// in its own words; a failure no place made in its own code (<see cref="UnplacedCode"/>), a file failure in its
    /// own words too, never a defect; nor an end the verdicts name by its type alone
    /// (<see cref="Execution.Verdicts.ByTheirType"/>), which means its verdict, in the code that verdict ends a run in and its
    /// own words - one table for both, so a leg's end and what it was met beside are read alike. What ends a command, which may be several things raised together, is read by the one
    /// reader of an end (<see cref="MeaningAmong"/>), which reads each part through this.
    /// </summary>
    /// <param name="exception">What was raised.</param>
    /// <remarks>
    /// The table of what one part means, which the one reader of an end reads each part by, alone or beside another
    /// (<see cref="MeaningAmong"/>, through the session's <c>CommandSession.FailAsync</c>), so a command a host serves for
    /// another machine, and a command a front end of any other kind runs, fail exactly as a command typed here does; and a
    /// reader that asks this of one part alone reads it as that reader does. <see cref="ExitCodeFor"/> is not widened for this:
    /// <see cref="DssHarness.Core.Execution.LegVerdict"/>'s reading of an exception relies on its narrow meaning through
    /// <see cref="Names"/>.
    /// </remarks>
    public static MeaningOf Meaning(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        // A cause both this and the leg executor know, read from the one table they share, so the
        // same missing program means the same thing whether it stopped a command or a leg.
        if (ExitCodeFor(exception) is { } known)
        {
            return new(known, exception.Message, Defect: false);
        }

        return exception switch
        {
            // The service already decided what this failure means - a defect's code (70) a defect wherever it is raised, in its
            // own words, so beside a place or any other end it stays the defect it is, never hidden behind a refusal (13): it
            // carries no place and ends no run as a refusal, whatever it was raised with (MeaningOf.Untold), so no reader finds a
            // place inside a defect (PlaceAmong) and one reads alike alone and beside another end.
            HarnessException harness when InADefectsCode(harness) => new(harness.ExitCode, harness.Message, Defect: true),
            HarnessException harness => new(harness.ExitCode, harness.Message, Defect: false) { Untold = harness.Untold, EndsEveryRun = harness.EndsEveryRun },
            ConfigException => new(HarnessExit.ConfigInvalid, exception.Message, Defect: false),

            // Where a path leads could not be told, which is not a defect, and never what was asked about failing: the
            // harness could not run past the place named.
            UntoldPathException untold => Meaning(Refusal(untold)),

            // An end the verdicts name by its type alone, read from their one table (Execution.Verdicts.ByTheirType) - a heavy
            // program given no slot, what a phase printed unread, inputs unwatched, a child whose output could be read no more,
            // to be run again - means its verdict, in the code that verdict ends a run in, in its own words: never a defect,
            // alone or beside another end, as a leg's line reads it (Execution.Verdicts.ForFailure).
            _ when Execution.Verdicts.OfItsType(exception) is { } named => new(Execution.Verdicts.ExitCodeFor(named), exception.Message, Defect: false),

            // Every file failure in the code its one owner gives it (UnplacedCode), asked of that owner alone, in its own words,
            // never a defect of this tool's - a full disk, a denied path, a pipe that closed, the system's abort of a call -
            // so it means one thing alone, in other words and beside another end, and no type of it is listed twice: a place
            // held made once that was removed as its writers worked - a run's ask or analysis, the run deleted - the work
            // refused; any other the harness's own failure to do its work here (HarnessExit.FileFailed).
            _ when FileFailure(exception) => new(UnplacedCode(exception), exception.Message, Defect: false),

            // Not CommandFailed: nothing ran to completion, and a caller reading a failure code
            // would report a red verdict for an interrupted run. A stop only: the system's abort of a call, raised as a
            // cancellation nobody gave, is a file failure (FileFailure), which the catch that met it answers; one that no
            // catch answered is no stop either, and is read above, as every file failure is, in the code its one owner gives
            // it (UnplacedCode, HarnessExit.FileFailed) in its own words - never as a defect. A stop that left something
            // behind, or undone, says what, after it.
            StoppedLeavingException leaving when Stop(leaving) => new(HarnessExit.Cancelled, StoppedLeavingException.Told(Interrupted, leaving), Defect: false),
            OperationCanceledException when Stop(exception) => new(HarnessExit.Cancelled, Interrupted, Defect: false),

            // Memory that ran out, whatever carried it here, is the machine's failure as a full disk is: the harness could not
            // do its work here, and nothing asked about failed - never a defect of this tool's.
            _ when OutOfMemory(exception) => new(HarnessExit.FileFailed, MemoryRanOut, Defect: false),

            // A defect in the harness, not a failure of the thing being asked about. Reported as a
            // message with a defined exit code rather than an unhandled exception, whose exit code
            // would collide with a command's own contract.
            _ => new(HarnessExit.InternalError, $"Unexpected {exception.GetType().Name}: {ReportText.Sentence(exception.Message)}", Defect: true),
        };
    }

    /// <summary>
    /// Whether <paramref name="exception"/> is a stop someone gave: an <see cref="OperationCanceledException"/> on a token
    /// that is cancelled - the one whose stop it is, as every stop raised is raised on the token that gave it. One on a
    /// token that stands, or on none, is no stop: the runtime raises the system's abort of a call so - Windows'
    /// ERROR_OPERATION_ABORTED and the other systems' ECANCELED, of any file call, a stream's read or write and a pipe's
    /// among them, which no token of a caller's caused - and it is a file failure (<see cref="FileFailure"/>), never read as
    /// interrupted.
    /// </summary>
    /// <param name="exception">What was caught.</param>
    /// <remarks>
    /// The one reading of a cancellation that has no token of its reader's to ask: what a command ends with
    /// (<see cref="Meaning"/>), and each catch that says a thing was stopped of what it caught. A catch that asks its own
    /// token whether it was cancelled asks the narrower question - whether the stop is its own - and agrees with it. A
    /// failed Windows file call of the tool's own is raised by the same rule (<c>Win32Files.Failed</c>): its abort a
    /// cancellation on its caller's token only where that token is cancelled, else a failure in Windows' words.
    /// </remarks>
    public static bool Stop(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        return exception is OperationCanceledException { CancellationToken.IsCancellationRequested: true };
    }

    /// <summary>
    /// Whether <paramref name="exception"/>, met as what is <paramref name="length"/> bytes long was worked on, is memory that ran
    /// out (<see cref="OutOfMemory(Exception)"/>) - never where that is past the longest string .NET makes
    /// (<see cref="Processes.ProcessRunner.LongestLine"/>): .NET says no more memory of one object too large to make too, whatever
    /// memory there is, so there it is what was worked on that failed, known by its length, and running again meets it again. What
    /// is no longer never makes one so large.
    /// </summary>
    /// <param name="exception">What was caught.</param>
    /// <param name="length">How many bytes what was worked on is; of several, the longest.</param>
    public static bool OutOfMemory(Exception exception, long length) => length <= Processes.ProcessRunner.LongestLine && OutOfMemory(exception);

    /// <summary>What <paramref name="exception"/> says of what is <paramref name="length"/> bytes long, met as it was worked on: its cause, or that it is too long where .NET said no more memory of it.</summary>
    /// <param name="exception">What was caught.</param>
    /// <param name="length">How many bytes it is; of several, the longest.</param>
    public static string OfItsLength(Exception exception, long length)
        => OutOfMemory(exception) && !OutOfMemory(exception, length)
            ? string.Create(System.Globalization.CultureInfo.InvariantCulture, $"it is {length:N0} bytes long, and what was made of it is past the largest object .NET makes")
            : HarnessException.CauseOf(exception).TrimEnd('.');

    /// <summary>What an end that is memory that ran out says (<see cref="OutOfMemory(Exception)"/>).</summary>
    internal const string MemoryRanOut = "the harness ran out of memory: this machine, or what this process may use of it, could not give what the work needed; free memory or allow the process more, then run again.";

    /// <summary>
    /// Whether <paramref name="exception"/> is, or was raised for, memory that ran out (<see cref="OutOfMemoryException"/>): the
    /// machine's failure, never one of what was worked on as it was met - a file read, a language's binding, a change compared. A
    /// catch that says a failure of one of those alone and goes on lets it through, so the work ends failed and what stood
    /// before it stands: never an answer in which each file is said to have failed, or no test is reached.
    /// </summary>
    /// <param name="exception">What was caught.</param>
    /// <remarks>Read of each end kept beside it (<see cref="KeptBeside"/>), and through each cause and each raised together, once.</remarks>
    public static bool OutOfMemory(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        var left = new Stack<Exception>([exception]);
        var met = new HashSet<Exception>(ReferenceEqualityComparer.Instance);

        while (left.TryPop(out var at))
        {
            if (at is OutOfMemoryException)
            {
                return true;
            }

            if (!met.Add(at))
            {
                continue;
            }

            if (KeptBeside(at) is { } kept)
            {
                left.Push(kept.Met);
                left.Push(kept.End);
            }

            foreach (var cause in at is AggregateException together ? together.InnerExceptions : at.InnerException is { } inner ? [inner] : (IEnumerable<Exception>)[])
            {
                left.Push(cause);
            }
        }

        return false;
    }

    /// <summary>
    /// Whether nothing goes on after <paramref name="raised"/>, and nothing written as it was met is trusted: a defect of this
    /// tool's, or memory that ran out (<see cref="OutOfMemory(Exception)"/>), alone or beside another end (<see cref="MeaningAmong"/>).
    /// </summary>
    /// <param name="raised">What was caught.</param>
    /// <remarks>
    /// Memory is no defect, and none of the kinds an end is split into - a failure no place made (<see cref="Unplaced"/>), a
    /// place, a stop - so what each caller asks of it is said here, once. Beside another end, it is kept with it
    /// (<see cref="BesideFailure"/>), never thrown over it: a catch of a close or a way out that says a failure no place made
    /// as a warning keeps everything else. Work never goes on after it - an advice, a graph, a reporter's words left out for it -
    /// save where what goes on only brings things down, which hold what others wait for, or where the work it ended is answered
    /// as ended by it, in its code: a step, a leg, an arm of a sweep, a model's call. And what was being written as it was met is
    /// left as a crash leaves it: no record is written after it that says more than the one it cut off
    /// (<c>FlowCoordinator.Write</c>). It ends the command in its own code, not a defect's (<see cref="Meaning"/>). The
    /// architecture tests read every catch of the tool for memory it takes, each listed with why.
    /// </remarks>
    public static bool EndsTheWork(Exception raised) => OutOfMemory(raised) || MeaningAmong(raised).Defect;

    /// <summary>
    /// The end of the run <paramref name="exception"/> is, or <see langword="null"/> where it is none: a refusal a service
    /// raised with a code that refuses the run (<see cref="HarnessExit.RefusesTheRun"/>), as it was raised; a failure met at
    /// what every run decides by (<see cref="HarnessException.EndsEveryRun"/>, <see cref="InAFileEveryRunDecidesBy"/>), as it
    /// was raised, in its own code; and any other end what it means refuses the run (<see cref="Meaning"/>) - a path whose
    /// destination could not be told (<see cref="UntoldPathException"/>), in the words <see cref="Refusal"/> gives it and
    /// naming its place, a configuration that does not load (<see cref="ConfigException"/>,
    /// <see cref="HarnessExit.ConfigInvalid"/>), a place held made once that was removed (<see cref="PlaceRemovedException"/>,
    /// <see cref="HarnessExit.Refused"/>) - as the refusal it means, in that code and those words, the end kept as its cause:
    /// one reading of an end for the code a command ends in and for the run a leg's work ends, so a leg never says
    /// <c>poisoned</c> of what ends a command as a refusal.
    /// </summary>
    /// <param name="exception">What a leg, or a unit of a sweep, raised.</param>
    /// <remarks>
    /// The one rule of what ends the run, read wherever work that answers with a verdict decides whether what it raised
    /// ends the run instead: a path untold there is the harness unable to run, and a run lock or a log directory's owner the
    /// disk would not give or write stops every run alike - never the leg failing (20) nor this tool's defect (70), nor one
    /// verdict per leg for the one thing to put right. A removal asking what one copy alone is held by never reads its
    /// failure here: a mutation worker's claim, or the own lock of a leg copy or of a host's copy, the disk would not give
    /// leaves that copy alone, file-failed in 16, and the leg goes on (<see cref="Sync.WorkerLeft.Untold"/>); the repository's
    /// own lock file, read here, ends a clean where it is met.
    /// </remarks>
    public static HarnessException? RefusalOfTheRun(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        return exception switch
        {
            HarnessException harness => HarnessExit.RefusesTheRun(harness.ExitCode) || harness.EndsEveryRun ? harness : null,
            _ when Meaning(exception) is { Defect: false } meaning && HarnessExit.RefusesTheRun(meaning.ExitCode)
                => new HarnessException(meaning.ExitCode, meaning.Message, exception) { Untold = meaning.Untold },
            _ => null,
        };
    }

    /// <summary>
    /// The end a host's run ended on, read back from the code it exited with where its document names no verdict of its own
    /// - so something other than its legs ended it - or <see langword="null"/> where that code ends no run here: by the one
    /// rule the host's own run was ended by (<see cref="RefusalOfTheRun"/>). A run that kept its legs' lines ends in
    /// <see cref="HarnessExit.FileFailed"/> so only for a failure met at what every run decides by, so one that did carries
    /// that mark here as it did there (<see cref="HarnessException.EndsEveryRun"/>) - never for git not answering that host
    /// (<see cref="HarnessException.GitFailed"/>), the same code with no such mark: there it is the line of the leg that met
    /// it, unmeasured, and the run names its verdict. A stop (130) and a defect (70) of the
    /// host's are no refusal there nor here, and keep the readings they have: a defect's words are said on the leg's line.
    /// The end is said in its one sentence (<see cref="HostsEnd.Said"/>) and carried whole
    /// (<see cref="HarnessException.OfAHost"/>).
    /// </summary>
    /// <param name="end">The end, with the code the host's command exited with and what it said.</param>
    public static HarnessException? EndOfAHostsRun(HostsEnd end)
    {
        ArgumentNullException.ThrowIfNull(end);

        return RefusalOfTheRun(new HarnessException(end.ExitCode, end.Said) { EndsEveryRun = end.ExitCode == HarnessExit.FileFailed, OfAHost = end, Mend = end.Mend });
    }

    /// <summary>
    /// Whether <paramref name="exception"/> is a file failure: the system failed or refused a read, a write or a look
    /// (<see cref="IOException"/>, <see cref="UnauthorizedAccessException"/>), or aborted one - the system's abort of a call
    /// (Windows' ERROR_OPERATION_ABORTED, the other systems' ECANCELED, of a file call, a stream's read or write or a
    /// pipe's), which the runtime raises as an <see cref="OperationCanceledException"/> that is no stop (<see cref="Stop"/>).
    /// Never a stop, which belongs to whoever gave it and passes every such catch; nor a path whose destination could not be
    /// told (<see cref="UntoldPathException"/>), which is no failure of a file, nor of any of those types: the harness
    /// unable to run past the place named.
    /// </summary>
    /// <param name="exception">What was caught.</param>
    /// <remarks>
    /// The one rule every catch asks that takes a failed file call of the runtime's for an answer of its own - a file left
    /// unread, a record skipped, a warning, a fallback - so the system's abort of a call is answered as the failure it is, as the
    /// <see cref="IOException"/> in Windows' words that the tool's own Windows file calls raise for it
    /// (<c>Win32Files.Failed</c>), the path said where the catch knows it; a cancellation no catch answers ends the command
    /// as any failure the tool did not answer (<see cref="MeaningAmong"/>, in the code <see cref="UnplacedCode"/> gives it). A catch or a test of one of its types alone asks
    /// something narrower, and stands only in the architecture tests' list of those, with why it is right. And an untold
    /// place is never swallowed as such a failure, never read as a place that is not there or a file that could not be
    /// read: it passes the catch, and ends the command 13 naming the place
    /// (<see cref="MeaningAmong"/>), or is refused by whoever asked where the path leads. Every catch of the tool that can hold
    /// an untold place lets it through or hands it to the owner that says what it comes to, held by a row of the
    /// architecture tests that reads the sources; those that hand it on are listed there, each with its owner and why. A
    /// catch that takes the place with a file failure asks <see cref="FileFailureOrUntoldPlace"/>; the same row refuses
    /// either rule spelt out again, so neither can change in one place and not in the others.
    /// </remarks>
    public static bool FileFailure(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        return exception is IOException or UnauthorizedAccessException || (exception is OperationCanceledException && !Stop(exception));
    }

    /// <summary>
    /// Whether <paramref name="exception"/>, raised by a walk of a path's links, says the path leads nowhere, for this process
    /// as for any other: its links lead round to one still being followed - the walk's word (<see cref="LinkCycleException"/>),
    /// or the system's where it followed them itself (<see cref="HeldDirectory.LeadsRound"/>: ELOOP, Windows'
    /// ERROR_CANT_RESOLVE_FILENAME) - or its text, or
    /// a name in it, is one the system opens nothing by (<see cref="NoPathException"/>). Nothing else a walk raises does: what
    /// it could not open, read or follow the system may still, and where that leads cannot be told
    /// (<see cref="UntoldPathException"/>).
    /// </summary>
    /// <param name="exception">What was caught.</param>
    /// <remarks>
    /// The one rule of every catch that lets a path through as one that leads nowhere - a word of a set-up's command, its
    /// program, a directory of its PATH - and of the walk itself, which raises every other fault of a place it opens as
    /// untold: so no failure to read is ever taken for a place nothing reaches.
    /// </remarks>
    public static bool LeadsNowhere(Exception exception) => exception is NoPathException || HeldDirectory.LeadsRound(exception);

    /// <summary>
    /// A copy of <paramref name="failed"/> - its code, words, inner failure, the place it carries, what it carries and every
    /// mark - with the two marks only their makers give (<see cref="HarnessException.TheCachesLock"/>,
    /// <see cref="HarnessException.TheMarkerUnread"/>) as asked: so a mark is given at the making of the failure it marks,
    /// never set on one already raised; made here, where the place a raised end carries is set and nowhere else.
    /// </summary>
    /// <param name="failed">The failure already raised.</param>
    /// <param name="cachesLock">Whether the copy is the workflow cache's lock that could not be taken.</param>
    /// <param name="markerUnread">Whether the copy refuses a copy's removal because its marker cannot be read.</param>
    internal static HarnessException Remarked(HarnessException failed, bool cachesLock, bool markerUnread)
    {
        ArgumentNullException.ThrowIfNull(failed);

        var marked = new HarnessException(failed.ExitCode, failed.Message, failed.InnerException)
        {
            Untold = failed.Untold,
            Cause = failed.Cause,
            Unreadable = failed.Unreadable,
            NoFile = failed.NoFile,
            Changed = failed.Changed,
            ArrivedOtherwise = failed.ArrivedOtherwise,
            Unmeasured = failed.Unmeasured,
            GitFailed = failed.GitFailed,
            GitNotAsked = failed.GitNotAsked,
            GitHeldBy = failed.GitHeldBy,
            Mend = failed.Mend,
            NotAnswered = failed.NotAnswered,
            EndsEveryRun = failed.EndsEveryRun,
            CachesOwn = failed.CachesOwn,
            KeptBy = failed.KeptBy,
            OneDirectorys = failed.OneDirectorys,
            PathTooLong = failed.PathTooLong,
            OfAHost = failed.OfAHost,
            AnsweredByAHost = failed.AnsweredByAHost,
            CachesLock = cachesLock,
            MarkerUnread = markerUnread,
        };

        foreach (System.Collections.DictionaryEntry carried in failed.Data)
        {
            marked.Data[carried.Key] = carried.Value;
        }

        return marked;
    }

    /// <summary>
    /// Whether <paramref name="exception"/>, raised as a file was written or looked at, says the system takes no file of that
    /// name or at that path - too long, or a form it refuses - so another name is what mends it: the one rule of a refusal
    /// that advises one, and of a path that is the asker's for it (<see cref="Unwalked(Exception, int, Func{string, string})"/>). A full disk, a right this user lacks, a file another process holds and every other failure would meet another name
    /// alike, and is no such refusal. Asked of the file-system layer's one owner of a name no entry can have
    /// (<see cref="HeldDirectory.NoEntryNamed"/>).
    /// </summary>
    /// <param name="exception">What was caught.</param>
    public static bool NameRefused(Exception exception) => HeldDirectory.NoEntryNamed(exception);

    /// <summary>
    /// Whether <paramref name="exception"/> is a file failure (<see cref="FileFailure"/>) or a path whose destination could
    /// not be told (<see cref="UntoldPathException"/>): what this process could not read, look at or follow, as one.
    /// </summary>
    /// <param name="exception">What was caught.</param>
    /// <remarks>
    /// The one rule of every catch that takes the two alike - a question the whole file system answers rather than raises,
    /// a denial of what cannot be decided, a sweep's or a hand-over's part kept to be said by its owner, a look that only
    /// weighs work, taken toward more (<c>LookedFiles.MayBeADirectory</c>). Each such catch
    /// takes an untold place, so it stands in the architecture tests' table of the catches that do, with the owner it hands
    /// the place to and why.
    /// </remarks>
    public static bool FileFailureOrUntoldPlace(Exception exception) => FileFailure(exception) || exception is UntoldPathException;

    /// <summary>
    /// Whether <paramref name="exception"/> is a failure no place made: a file failure (<see cref="FileFailure"/>), or a
    /// refusal that carries no place the walk could not see past (<see cref="HarnessException.Untold"/>) - what this process
    /// could not read, write or do, which a catch takes for an answer of its own: said, read again, left for the next
    /// session. Never a place, nor a refusal that carries one, which pass the catch to be said as a place is, nor a defect -
    /// an end of this tool's raised in a defect's code among them, as the one reader of an end reads it (<see cref="Meaning"/>).
    /// </summary>
    /// <param name="exception">What was caught.</param>
    /// <remarks>
    /// The one rule of every catch that takes such a failure apart from a place - a read of what was asked of the engine, the
    /// inbox's emptying, a log's line, a record skipped - so none of them can read one end two ways; the architecture
    /// tests read a catch that asks it as one that lets every place through.
    /// </remarks>
    public static bool Unplaced(Exception exception)
        => FileFailure(exception) || exception is HarnessException { Untold: null } && !Meaning(exception).Defect;

    /// <summary>
    /// Whether <paramref name="exception"/> is what a read answered rather than raised takes: a failure no place made
    /// (<see cref="Unplaced"/>), or a place the walk could not see past - bare, or carried by a refusal
    /// (<see cref="Meaning"/>) - each for the answer to say as what it is. Nothing else is: a cancellation, a configuration's
    /// refusal, a program that would not start and a defect pass by, for the caller's caller to end the command on.
    /// </summary>
    /// <param name="exception">What was caught.</param>
    /// <remarks>
    /// The one rule of every catch that takes both for an answer of its own - a wait that could not read how the run stands,
    /// a record read for an answer that must not fail for it - so none of them can change in one place and not in the
    /// others; the architecture tests read a catch that asks it as one that takes every place. Several raised together are
    /// read by what each is (<see cref="MeaningAmong"/>), never by the type they were raised together as: failures no place
    /// made are taken together; a stop that ends them (<see cref="Stopped"/>) passes by, a place beside it among them, for
    /// the stop's own catch to answer - its code, its words, what was met beside it said after them; a defect among them
    /// passes by, raised as the defect it is; a failure no place made beside a place is taken as the place, refused (13) as
    /// the one reader says them together; a configuration's refusal beside a place is taken in its own code (12), and a
    /// program that would not start beside a place in its own (14), the place carried (<see cref="ExitCodeFor"/>); and a configuration's refusal or a program
    /// that would not start with no place beside it passes by, as it does alone.
    /// </remarks>
    public static bool UnplacedOrPlace(Exception exception)
        => MeaningAmong(exception) is { Defect: false } meaning
            && !Stopped(exception)
            && (meaning.Untold is not null || EachKept(exception).All(Unplaced));

    /// <summary>
    /// What <paramref name="met"/> says where the work that met it goes on without what it asked for: a file failure's own
    /// words (<see cref="FileFailure"/>) - a full disk is no defect of this tool's - and what any other means
    /// (<see cref="Meaning"/>); and of several raised together, each said so, the first first (<see cref="MeaningAmong"/>),
    /// never the words of the type they were raised together as.
    /// </summary>
    /// <param name="met">What the work met.</param>
    public static string Words(Exception met) => MeaningAmong(met).Message;

    /// <summary>
    /// The code a failure no place made (<see cref="Unplaced"/>) answers in: a refusal's own; <see cref="HarnessExit.Refused"/>
    /// for a place held made once that was removed (<see cref="PlaceRemovedException"/>); the code its verdict ends a run in
    /// for one the verdicts name by its type (<see cref="Execution.Verdicts.ByTheirType"/>) - a child whose output could be
    /// read no more, so it was stopped (<see cref="ChildOutputUnreadException"/>), <see cref="Execution.LegExit.InputsMoved"/>:
    /// unmeasured, to be run again, never a file's failure, though it is raised as one; or <see cref="HarnessExit.FileFailed"/> for any other file failure, which carries none - the harness could not do
    /// its work here, never the wrapped command failing (<see cref="HarnessExit.CommandFailed"/>) - the one rule of it, for
    /// every answer that says such a failure as its end: the one reader of an end, alone or beside another
    /// (<see cref="MeaningAmong"/>, through <see cref="Meaning"/>; a command's through the session's
    /// <c>CommandSession.FailAsync</c>), and one said in other words (<see cref="UnplacedInOtherWords"/>,
    /// <see cref="InOtherWords"/>) or raised beside another end (<see cref="BesideFailure"/>, <see cref="Together"/>,
    /// <see cref="PartWay(Exception)"/>), so the same failure ends in the same code however it is met - save a link met in
    /// a leg's own place, which the leg's own work put there and the one owner of a failure in a leg's place answers as the
    /// leg failing (<see cref="InALegsPlace"/>, <see cref="HarnessExit.CommandFailed"/>), by where it is met.
    /// </summary>
    /// <param name="unplaced">The failure.</param>
    /// <exception cref="ArgumentException"><paramref name="unplaced"/> is a place, a refusal carrying one, or a defect.</exception>
    public static int UnplacedCode(Exception unplaced)
    {
        ArgumentNullException.ThrowIfNull(unplaced);

        if (!Unplaced(unplaced))
        {
            throw new ArgumentException($"Only a failure no place made answers in its own code; this one is not: {unplaced.Message}", nameof(unplaced));
        }

        return unplaced switch
        {
            HarnessException refused => refused.ExitCode,
            PlaceRemovedException => HarnessExit.Refused,
            _ when Execution.Verdicts.OfItsType(unplaced) is { } named => Execution.Verdicts.ExitCodeFor(named),
            _ => HarnessExit.FileFailed,
        };
    }

    /// <summary>
    /// The code work ends in where <paramref name="stopped"/> stopped it before it was done, and its answer says so rather
    /// than raising it: a stop someone gave (<see cref="Stopped"/>) interrupted (<see cref="HarnessExit.Cancelled"/>),
    /// whatever was met beside it; a place the walk could not see past, bare or carried (<see cref="PlaceAmong"/>), in the
    /// code the one reader of what was met gives it (<see cref="MeaningAmong"/>, refused 13 naming the place, a refusal of
    /// the run kept), never work that failed (20); any other end that is no defect of this tool's in the code that same one reader
    /// gives it (<see cref="MeaningAmong"/>, the table every reader of an end goes by) - a refusal or a failure raised in a code of
    /// its own (<see cref="HarnessException"/>: a run its caller stopped whose handlers failed, a file failure said in other words,
    /// a refusal naming a place) kept, any other failure no place made in the code its one owner gives it
    /// (<see cref="UnplacedCode"/>, a file failure the harness met <see cref="HarnessExit.FileFailed"/>), a configuration that no
    /// longer loads (<see cref="ConfigException"/>) <see cref="HarnessExit.ConfigInvalid"/>, a program that would not start
    /// <see cref="HarnessExit.ToolMissing"/>, an end the verdicts name by its type in the code of that verdict; an end of this
    /// tool's raised in a defect's code (<see cref="HarnessExit.InternalError"/>) among what stopped it in that code, kept as
    /// every code raised is - the defect it is, never mixed with work that failed; and any other that reader reads as a
    /// defect - a record that does not read - as work that failed (<see cref="HarnessExit.CommandFailed"/>).
    /// </summary>
    /// <param name="stopped">What stopped the work.</param>
    /// <remarks>
    /// The one rule of every answer that says work stopped in such a code - an agent's deletion that nothing went in from,
    /// the copies a worktree's deletion could not look for, an agent's repository whose making was taken back - so none of
    /// them answers a stop, a raised code, a file failure or a configuration as git's failing (20). A place it could not see past is said
    /// by the one owner of a stop part way (<see cref="PartWay(Exception, int)"/>) wherever the answer is made by it.
    /// </remarks>
    public static int CodeOfWhatStopped(Exception stopped)
    {
        ArgumentNullException.ThrowIfNull(stopped);

        return Stopped(stopped) ? HarnessExit.Cancelled
            : PlaceAmong(stopped) is not null ? MeaningAmong(stopped).ExitCode
            : MeaningAmong(stopped) is { Defect: false } meaning ? meaning.ExitCode
            : EachKept(stopped).Any(InADefectsCode) ? HarnessExit.InternalError
            : HarnessExit.CommandFailed;
    }

    /// <summary>
    /// Whether <paramref name="exception"/> is an end of this tool's raised in a defect's code
    /// (<see cref="HarnessExit.InternalError"/>): the defect that code says, wherever it is raised - the one test of it, for
    /// the one reader of an end (<see cref="Meaning"/>), the code what stopped work ends in (<see cref="CodeOfWhatStopped(Exception)"/>)
    /// and the end a catch may answer as its own (<see cref="Answerable"/>). A code a host's agent answered is that host's end,
    /// never a defect of this process's: one so marked (<see cref="HarnessException.AnsweredByAHost"/>), or one that carries
    /// such an answer in its own code as what it says in other words, is none.
    /// </summary>
    /// <param name="exception">What was raised.</param>
    private static bool InADefectsCode(Exception exception)
        => exception is HarnessException { ExitCode: HarnessExit.InternalError } own && !OfAHostsAnswer(own);

    /// <summary>
    /// Whether <paramref name="end"/>, in a defect's code, is a host's answer: marked so where it was made, or carrying one in
    /// the same code that is - as the end it says in other words, or as the end that several raised together began as
    /// (<see cref="Together"/>, <see cref="FirstEnd"/>), among which no defect is - each end read once, down what it carries.
    /// </summary>
    /// <param name="end">An end in a defect's code.</param>
    private static bool OfAHostsAnswer(HarnessException end)
    {
        for (HarnessException? at = end; at is { ExitCode: HarnessExit.InternalError }; at = (KeptBeside(at) is null ? at.InnerException : FirstEnd(at)) as HarnessException)
        {
            if (at.AnsweredByAHost)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Whether <paramref name="exception"/> is an end of this tool's (<see cref="HarnessException"/>) that a catch may take
    /// and answer in its code and words as its own: any but one raised in a defect's code (70), which the one reader of an
    /// end reads as the defect it is wherever it is raised (<see cref="Meaning"/>), so every catch that takes an end of this
    /// tool's lets it pass as it came, for its record to be kept as every defect's is. A host's answer in that code is that
    /// host's end and taken (<see cref="HarnessException.AnsweredByAHost"/>): kept in its code as that host's, every other
    /// host still asked.
    /// </summary>
    /// <param name="exception">What was caught.</param>
    /// <remarks>
    /// The one rule of every catch that takes an end of this tool's by its type - a catch of <see cref="HarnessException"/>,
    /// or a filter that tests for one - so none of them answers a defect as a refusal or a failure of its own, its words
    /// said as a line, its code handed on as a refusal's; the architecture tests hold every such catch to asking it (or a
    /// rule of this class that lets a defect pass, or a test of the code it was raised in that names no defect's), or to
    /// raising what it caught as it came.
    /// </remarks>
    public static bool Answerable(Exception exception) => exception is HarnessException harness && !InADefectsCode(harness);

    /// <summary>
    /// The code work ends in where a step of it answered <paramref name="stopped"/> rather than finishing: the answer's own,
    /// kept, as <see cref="CodeOfWhatStopped(Exception)"/> keeps a code raised - a stop interrupted, a file failure 16, a
    /// refusal its own - never turned into git's failing (20).
    /// </summary>
    /// <param name="stopped">What the step answered: an answer that did not succeed, and no other.</param>
    /// <exception cref="ArgumentException"><paramref name="stopped"/> succeeded.</exception>
    public static int CodeOfWhatStopped(CommandOutcome stopped)
    {
        ArgumentNullException.ThrowIfNull(stopped);

        return stopped.Succeeded
            ? throw new ArgumentException("Only an answer that did not succeed stopped work; this one succeeded.", nameof(stopped))
            : stopped.ExitCode;
    }

    /// <summary>
    /// A failure no place made (<see cref="Unplaced"/>) said in words of its own: its code (<see cref="UnplacedCode"/>), and
    /// <paramref name="words"/> made of its own words as a sentence (<see cref="ReportText.Sentence"/>), the failure kept as
    /// the cause - the shape of an answer that says such a failure in other words and keeps its code. One whose rule refuses
    /// whatever the failure's code - a claim refused over a request it could not take, <see cref="HarnessExit.Refused"/> -
    /// raises its own refusal instead, the failure kept as its cause; and one that meets a place as well as such a failure
    /// says either in the code it means (<see cref="InOtherWords"/>). An answer that says such a failure in a line of its
    /// own, beside what it answers, says it there in the failure's own words, as it came.
    /// </summary>
    /// <param name="unplaced">The failure.</param>
    /// <param name="words">The answer's words, given the failure's own.</param>
    /// <exception cref="ArgumentException"><paramref name="unplaced"/> is a place, a refusal carrying one, or a defect.</exception>
    public static HarnessException UnplacedInOtherWords(Exception unplaced, Func<string, string> words) => SaidUnplaced(unplaced, words, endsEveryRun: false);

    /// <summary>
    /// A failure no place made (<see cref="Unplaced"/>) met at what every run decides by - a file every run reads and writes
    /// to decide (<see cref="Execution.MachineWideFile"/>), or the key the run lock tells a tree by - said in words of its own,
    /// as <see cref="UnplacedInOtherWords"/> says it, in the same code (a file failure the harness met,
    /// <see cref="HarnessExit.FileFailed"/>), and marked as the end of every run (<see cref="HarnessException.EndsEveryRun"/>):
    /// the one maker of that mark where the failure is met, so a leg that meets it ends the run
    /// (<see cref="RefusalOfTheRun"/>), never failed; a host's end read back carries it too (<see cref="EndOfAHostsRun"/>).
    /// </summary>
    /// <param name="unplaced">The failure.</param>
    /// <param name="words">The answer's words, given the failure's own.</param>
    /// <exception cref="ArgumentException"><paramref name="unplaced"/> is a place, a refusal carrying one, or a defect.</exception>
    public static HarnessException InAFileEveryRunDecidesBy(Exception unplaced, Func<string, string> words) => SaidUnplaced(unplaced, words, endsEveryRun: true);

    /// <summary>
    /// A failure no place made (<see cref="Unplaced"/>) met at one directory, or at what it holds or names, said in words of its
    /// own as <see cref="UnplacedInOtherWords"/> says it, and marked as that directory's alone
    /// (<see cref="HarnessException.OneDirectorys"/>), so a listing of several says it of that one and lists the rest.
    /// </summary>
    /// <param name="unplaced">The failure.</param>
    /// <param name="words">The answer's words, given the failure's own.</param>
    /// <exception cref="ArgumentException"><paramref name="unplaced"/> is a place, a refusal carrying one, or a defect.</exception>
    public static HarnessException OfADirectory(Exception unplaced, Func<string, string> words) => SaidUnplaced(unplaced, words, endsEveryRun: false, oneDirectorys: true);

    /// <summary>
    /// A read of the file <paramref name="held"/> names, which another program holds, said in words of its own as
    /// <see cref="UnplacedInOtherWords"/> says it, and marked as that hold (<see cref="HarnessException.Held"/>), so a wait
    /// that looks again anyway looks again past it.
    /// </summary>
    /// <param name="unplaced">What the read raised.</param>
    /// <param name="words">The answer's words, given the failure's own.</param>
    /// <param name="held">The file held.</param>
    internal static HarnessException HeldInOtherWords(Exception unplaced, Func<string, string> words, FileHeld held) => SaidUnplaced(unplaced, words, endsEveryRun: false, held: held);

    /// <summary>
    /// A failure no place made said in words of its own, in its own code, marked as the end of every run where
    /// <paramref name="endsEveryRun"/> says so, or as one directory's own where <paramref name="oneDirectorys"/> does: the one
    /// shape of <see cref="UnplacedInOtherWords"/>, <see cref="InAFileEveryRunDecidesBy"/> and <see cref="OfADirectory"/>.
    /// </summary>
    private static HarnessException SaidUnplaced(Exception unplaced, Func<string, string> words, bool endsEveryRun, bool oneDirectorys = false, FileHeld? held = null)
    {
        ArgumentNullException.ThrowIfNull(words);

        return Worded(
            new HarnessException(UnplacedCode(unplaced), words(ReportText.Sentence(unplaced.Message)), unplaced) { EndsEveryRun = endsEveryRun, OneDirectorys = oneDirectorys, Held = held ?? (unplaced as HarnessException)?.Held },
            unplaced,
            said => words(ReportText.Sentence(said)));
    }

    /// <summary>
    /// A failure no place made (<see cref="Unplaced"/>) met in a place a leg's own work writes - its copy, its tree, what its
    /// steps and its tests read and write there - said in words of its own: the one rule of what such a failure comes to
    /// there. A link at the file or on its way (<see cref="LinkOnTheWayException"/>), which the harness never follows in such
    /// a place, is the leg's own work - its work put it there, and the same run meets it again - so the leg failed
    /// (<see cref="HarnessExit.CommandFailed"/>), in <paramref name="words"/> made of the link's own: a refusal of its own in
    /// that code, the link its cause and never an end it says in other words, so it means that code alone and among several
    /// read together (<see cref="Meaning"/>, <see cref="MeaningAmong"/>), and a leg's line reads it so
    /// (<see cref="Execution.Verdicts.ForFailure"/>) - never read back to the file failure a link's type is raised as; any other - another
    /// program's hold, a right this account lacks, a full disk - is a file failure the harness met there, in the code its one
    /// owner gives it (<see cref="UnplacedInOtherWords"/>, <see cref="HarnessExit.FileFailed"/>). A link met on the way to a
    /// place of the harness's own - a worktree, what the inspector reads, a removal of its own copies - is no leg's work, and
    /// is said through <see cref="UnplacedInOtherWords"/> alone; and a link met as a copy is made - on the way to a file of it
    /// or at its '.git', or at or on the way to the tree's configuration - is no command's failure at all: the copy is refused
    /// by its own owner (<c>SyncRefusals.Unmade</c>), a refusal of the run, and so is one a read or a listing out of a copy
    /// meets - a pull's, a log brought back.
    /// </summary>
    /// <param name="unplaced">The failure: a link the walk met, or any other no place made.</param>
    /// <param name="words">The answer's words, given the failure's own.</param>
    /// <exception cref="ArgumentException"><paramref name="unplaced"/> is a place, a refusal carrying one, or a defect.</exception>
    public static HarnessException InALegsPlace(Exception unplaced, Func<string, string> words)
    {
        ArgumentNullException.ThrowIfNull(unplaced);
        ArgumentNullException.ThrowIfNull(words);

        return unplaced is LinkOnTheWayException
            ? new HarnessException(HarnessExit.CommandFailed, words(ReportText.Sentence(unplaced.Message)), unplaced)
            : UnplacedInOtherWords(unplaced, words);
    }

    /// <summary>
    /// What a failure met walking a path's links, or looking at what is at a path, comes to for whoever asked: a path that
    /// leads nowhere (<see cref="LeadsNowhere"/>), one this platform cannot express (<see cref="ArgumentException"/>) or one
    /// naming what the system takes no file by (<see cref="NameRefused"/>: a name too long, a character Windows refuses) is
    /// what the asker was given - a definition's, a configuration's, a request's - and ends in the asker's own code for its
    /// content, <paramref name="contentCode"/>, in <paramref name="words"/> made of its own, the failure kept as the cause;
    /// any other is a file failure the harness met, said through its one owner (<see cref="UnplacedInOtherWords"/>, 16) -
    /// never the content's fault. The one rule of every such answer, so a walk and a look that failed are answered alike
    /// wherever they are met (<see cref="UnwalkedProblem"/> for a check that lists the content's problems).
    /// </summary>
    /// <param name="met">What the walk or the look raised: a file failure, or a path the platform cannot express.</param>
    /// <param name="contentCode">The asker's code for what it was given: <see cref="HarnessExit.ConfigInvalid"/>, <see cref="HarnessExit.Refused"/>.</param>
    /// <param name="words">The answer's words, given the failure's own.</param>
    /// <exception cref="ArgumentException"><paramref name="met"/> is neither a file failure nor a path the platform cannot express.</exception>
    public static HarnessException Unwalked(Exception met, int contentCode, Func<string, string> words) => Unwalked(met, contentCode, words, UnplacedInOtherWords);

    /// <summary>
    /// What a failure met walking a path's links, or looking at what is at a path, comes to, as
    /// <see cref="Unwalked(Exception, int, Func{string, string})"/> says it, with any failure but the asker's own said by
    /// <paramref name="unplaced"/>: the owner of a failure at what every run decides by (<see cref="InAFileEveryRunDecidesBy"/>)
    /// where the walk is the run lock's.
    /// </summary>
    /// <param name="met">What the walk or the look raised: a file failure, or a path the platform cannot express.</param>
    /// <param name="contentCode">The asker's code for what it was given.</param>
    /// <param name="words">The answer's words, given the failure's own.</param>
    /// <param name="unplaced">The one owner that says any other failure: <see cref="UnplacedInOtherWords"/> or <see cref="InAFileEveryRunDecidesBy"/>.</param>
    /// <exception cref="ArgumentException"><paramref name="met"/> is neither a file failure nor a path the platform cannot express.</exception>
    public static HarnessException Unwalked(Exception met, int contentCode, Func<string, string> words, Func<Exception, Func<string, string>, HarnessException> unplaced)
    {
        ArgumentNullException.ThrowIfNull(met);
        ArgumentNullException.ThrowIfNull(words);
        ArgumentNullException.ThrowIfNull(unplaced);

        return TheAskersPath(met) ? new HarnessException(contentCode, words(ReportText.Sentence(met.Message)), met) : unplaced(met, words);
    }

    /// <summary>
    /// What a failure met walking a path's links, or looking at what is at a path, comes to for a check that lists what is
    /// wrong with what it was given (<see cref="Unwalked(Exception, int, Func{string, string})"/>'s rule): the words of the
    /// content's problem, <paramref name="words"/> made of the failure's own, where the path leads nowhere, is one the
    /// platform cannot express or names what the system takes no file by; any other is raised, a file failure the harness
    /// met (<see cref="UnplacedInOtherWords"/>, 16),
    /// never listed among the content's problems.
    /// </summary>
    /// <param name="met">What the walk or the look raised: a file failure, or a path the platform cannot express.</param>
    /// <param name="words">The problem's words, given the failure's own.</param>
    /// <exception cref="HarnessException">The failure is no fault of what was given: in its own code, said in <paramref name="words"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="met"/> is neither a file failure nor a path the platform cannot express.</exception>
    public static string UnwalkedProblem(Exception met, Func<string, string> words)
    {
        ArgumentNullException.ThrowIfNull(met);
        ArgumentNullException.ThrowIfNull(words);

        return TheAskersPath(met) ? words(ReportText.Sentence(met.Message)) : throw UnplacedInOtherWords(met, words);
    }

    /// <summary>
    /// Whether a failed walk or look says the path itself is the asker's to put right: it leads nowhere
    /// (<see cref="LeadsNowhere"/>), the platform takes no such path (<see cref="ArgumentException"/>), or the system takes
    /// no file by a name in it (<see cref="NameRefused"/>) - another name is what mends each, never a freer disk. The one
    /// rule of it: what a look that failed comes to for its asker (<see cref="Unwalked(Exception, int, Func{string, string})"/>,
    /// <see cref="UnwalkedProblem"/>), and whether a directory whose look failed is one to list
    /// (<see cref="LookedFiles.IsDirectoryOrUnlooked"/>): none is at such a path, for any process alike.
    /// </summary>
    /// <param name="met">What the walk or the look raised.</param>
    public static bool TheAskersPath(Exception met)
    {
        ArgumentNullException.ThrowIfNull(met);

        return LeadsNowhere(met) || met is ArgumentException || NameRefused(met);
    }

    /// <summary>What a step that stopped part way, after it wrote, ends with.</summary>
    /// <param name="ExitCode">The code the command exits with.</param>
    /// <param name="Why">Why the step stopped, in the words its report gives before what was written and how to finish it.</param>
    public sealed record PartWayOf(int ExitCode, string Why)
    {
        /// <summary>
        /// The place the walk could not see past that stopped the step, where one did: set by <see cref="PartWay(Exception, int)"/>
        /// alone, as it makes the code the end that names that place ends with, and carried on the outcome
        /// <see cref="Outcome"/> builds, so the code and the place can never disagree. <see langword="null"/> where the step
        /// stopped otherwise.
        /// </summary>
        public UntoldPathException? Untold { get; internal init; }

        /// <summary>
        /// What a stop among what stopped the step said it left, where a place stopped it beside the stop - of the work's own
        /// making and not taken away, or undone (<see cref="StoppedLeavingException.Said"/>), read by the one walk that reads it
        /// wherever it stands among what was raised (<see cref="StoppedLeavingException.SaidOf"/>): set by
        /// <see cref="PartWay(Exception, int)"/> alone, beside the place, and carried on the outcome <see cref="Outcome"/>
        /// builds (<see cref="CommandOutcome.StopLeft"/>), so an end that replaces the answer's words - a stop that drains the
        /// step, its time limit - says it after its own, never only inside <see cref="Why"/>. <see langword="null"/> where no
        /// place stopped the step, or no stop beside it left anything; a step that stopped otherwise says what its stop left in
        /// its own words, with its own code.
        /// </summary>
        public string? Left { get; internal init; }

        /// <summary>
        /// Why what stopped the step ended as it did, carried on the outcome <see cref="Outcome"/> builds
        /// (<see cref="CommandOutcome.Cause"/>): a held lock where that alone refused it, so whoever can wait for it still can.
        /// </summary>
        public OutcomeCause Cause { get; internal init; }

        /// <summary>
        /// Whether what stopped the step is that the machine did not answer what the harness asked it for itself
        /// (<see cref="Unanswered"/>), carried on the outcome <see cref="Outcome"/> builds (<see cref="CommandOutcome.GitFailed"/>),
        /// so whoever can try the step again does: its code, part way, says only that it is to be finished.
        /// </summary>
        public bool GitFailed { get; internal init; }

        /// <summary>Whose launch, of another process, stopped the step (<see cref="Git.LaunchHold"/>), carried on as <see cref="GitFailed"/> is; null where none did.</summary>
        public Git.LaunchHold? GitHeldBy { get; internal init; }

        /// <summary>
        /// The answer of the step that stopped so: <see cref="ExitCode"/>, the report's <paramref name="message"/> and
        /// <paramref name="details"/>, and - where a place stopped it - this stop carried on, its words, the place and what a
        /// stop beside it left (<see cref="CommandOutcome.StoppedPartWay"/>, <see cref="CommandOutcome.Untold"/>,
        /// <see cref="CommandOutcome.StopLeft"/>), for whoever composes the step into work of its own - the one maker of an
        /// outcome an untold place ended part way.
        /// </summary>
        /// <param name="message">The report's line: why the step stopped, what is in, and how to finish or undo it.</param>
        /// <param name="details">The lines beneath it.</param>
        public CommandOutcome Outcome(string message, IReadOnlyList<string>? details = null)
            => CommandOutcome.Failed(ExitCode, message, details) with { StoppedPartWay = Untold is null ? null : this, Cause = Cause, GitFailed = GitFailed, GitHeldBy = GitHeldBy };

        /// <summary>
        /// The stop an answer carries, at the answer's own code (<see cref="CommandOutcome.StoppedPartWay"/>): the words, the
        /// place and what a stop beside it left that the answer keeps of it, with <paramref name="code"/>.
        /// </summary>
        /// <param name="code">The answer's code.</param>
        /// <param name="why">The words of the end that stopped the work.</param>
        /// <param name="untold">The place that stopped it.</param>
        /// <param name="left">What a stop beside the place left; <see langword="null"/> for nothing.</param>
        internal static PartWayOf Carried(int code, string why, UntoldPathException untold, string? left) => new(code, why) { Untold = untold, Left = left };
    }

    /// <summary>
    /// What a step that stopped part way, after it wrote, ends with where <paramref name="stopped"/> stopped it:
    /// <paramref name="code"/> and the failure's own words - save an end that names a place the walk could not see past,
    /// read by the one reader of what was raised, by itself or together with more (<see cref="MeaningAmong"/>): the place
    /// itself (<see cref="UntoldPathException"/>), which ends it refused (<see cref="HarnessExit.Refused"/>) in
    /// <see cref="Refusal"/>'s words; an end raised carrying one (<see cref="HarnessException.Untold"/>) - a refusal of the
    /// place - which keeps its own code and words; and a place raised beside more - a failure, a file's among them, which
    /// ends it refused too, or a stop or a program that could not start, which keep their code - each said in its own words;
    /// any of them carries the place on, and what a stop among what was raised left (<see cref="PartWayOf.Left"/>). A defect
    /// beside a place is none of these: the step ends with <paramref name="code"/>. Either way its report goes on to say what
    /// was written and how to finish or undo it.
    /// </summary>
    /// <param name="stopped">What stopped the step.</param>
    /// <param name="code">The code the step's own failure ends with where it names no untold place.</param>
    /// <remarks>
    /// The one owner of an untold place in a report of work stopped part way. Let through as it came, the place would end
    /// the command 13 with none of the lines that say what is in and how to finish it; taken for the step's own failure,
    /// "it failed" would be mixed with "the harness could not tell".
    /// </remarks>
    public static PartWayOf PartWay(Exception stopped, int code)
    {
        ArgumentNullException.ThrowIfNull(stopped);

        return MeaningAmong(stopped) is { Defect: false, Untold: { } untold } meaning
            ? new(meaning.ExitCode, meaning.Message) { Untold = untold, Left = StoppedLeavingException.SaidOf(stopped) }
            : new(code, stopped.Message) { GitFailed = Unanswered.Ending(stopped) is not null, GitHeldBy = Git.LaunchHold.Of(stopped) };
    }

    /// <summary>
    /// What work ends with where it answers what stopped it part way rather than raising it - what such an answer takes
    /// (<see cref="UnplacedOrPlace"/>): a place the walk could not see past as <see cref="PartWay(Exception, int)"/> says it,
    /// in the code and words its end means, the place carried on; a failure no place made in its own code
    /// (<see cref="UnplacedCode"/>) and its own words - a refusal as it was raised, and a full disk or a file another program
    /// holds failed (<see cref="HarnessExit.FileFailed"/>), never a defect of this tool's.
    /// </summary>
    /// <param name="stopped">What stopped the work.</param>
    /// <remarks>
    /// The one answer of every end a side-task takes for a refusal of its own - its one shot, a chat's turn, a launch held
    /// open, its setting up, its claim - each catch asking the one rule of what it takes (<see cref="UnplacedOrPlace"/>),
    /// so none can take an end the others pass by, or answer one in another code. Several raised together answer in the code
    /// they mean together (<see cref="MeaningAmong"/>), never the type they were raised together as: a failure beside a
    /// place refused (13) as the place, and a configuration's refusal beside a place in its own code (12), the place carried
    /// on; a stop that ends them, a place beside it among
    /// them, and a defect among them are none of its, the stop's own catch answering the one and the other raised as the
    /// defect it is.
    /// </remarks>
    /// <exception cref="ArgumentException"><paramref name="stopped"/> is a stop - by itself, or ending several raised together - a defect, or anything else such an answer does not take.</exception>
    public static PartWayOf PartWay(Exception stopped)
    {
        ArgumentNullException.ThrowIfNull(stopped);

        if (!UnplacedOrPlace(stopped))
        {
            throw new ArgumentException($"Only a failure no place made, or a place, is answered as what stopped work part way; this one is not: {stopped.Message}", nameof(stopped));
        }

        return PartWay(stopped, MeaningAmong(stopped).ExitCode);
    }

    /// <summary>
    /// <paramref name="answer"/>, whose code and words are its own - a run's whose ledger is its answer - carrying the place
    /// the walk could not see past that <paramref name="ended"/> names, read as <see cref="PartWay(Exception, int)"/> reads it
    /// at the answer's code; <paramref name="answer"/> itself where it names none.
    /// </summary>
    /// <param name="answer">The answer of work that ended so.</param>
    /// <param name="ended">What the work ended on.</param>
    public static CommandOutcome Carrying(CommandOutcome answer, Exception ended)
    {
        ArgumentNullException.ThrowIfNull(answer);

        return PartWay(ended, answer.ExitCode) is { Untold: not null } stop ? answer with { StoppedPartWay = stop } : answer;
    }

    /// <summary>
    /// What work that stopped part way ends with where a step of it answered <paramref name="stopped"/>: where a place the
    /// walk could not see past stopped the step, the stop its answer was made from (<see cref="CommandOutcome.StoppedPartWay"/>)
    /// - the words of the end that stopped it, as <see cref="PartWay(Exception, int)"/> said them, the place and what a stop
    /// beside it left carried on -
    /// with the answer's own code, the code its one maker gave it with the place (<see cref="PartWayOf.Outcome"/>) or one an
    /// owner of a place beside an end gave it after; and otherwise <paramref name="code"/> and the answer's own words, with
    /// whether git did not answer it, and why the step ended as it did (<see cref="CommandOutcome.Cause"/>) where that is for a
    /// person to put right, as a path too long is: whoever words the stop anew keeps what somebody further out decides by. A
    /// cause that ends by itself (<see cref="OutcomeCauses.IsWaited"/>) is not carried: it says that the same request goes through
    /// once asked again, and of work stopped part way only its owner can say so.
    /// </summary>
    /// <param name="stopped">What the step that stopped the work answered.</param>
    /// <param name="code">The code the work ends with where no untold place stopped the step.</param>
    /// <remarks>
    /// The one reader of a carried place for work composed of a step: none spells "the carried place decides the code, else
    /// mine" again, so a removal's place ends every command that composes it alike - in the words of what stopped it, an
    /// interruption beside the place among them, never the place's alone beside another end's code.
    /// </remarks>
    public static PartWayOf PartWay(CommandOutcome stopped, int code)
    {
        ArgumentNullException.ThrowIfNull(stopped);

        return stopped.StoppedPartWay ?? new(code, stopped.Message) { Cause = stopped.Cause.IsWaited() ? OutcomeCause.None : stopped.Cause, GitFailed = stopped.GitFailed, GitHeldBy = stopped.GitHeldBy };
    }

    /// <summary>
    /// What work done whole ends with where a place the walk could not see past was met after it, in what tidies up once the
    /// work is done: <paramref name="done"/>'s lines and facts kept, for the work stands, with what it did said first and
    /// what was met after it beside it - the place in <see cref="Refusal"/>'s words, or an end that names one in its own
    /// (<see cref="Meaning"/>) - ending it refused (<see cref="HarnessExit.Refused"/>).
    /// </summary>
    /// <param name="done">What the work answered, whole: an outcome that succeeded, and no other.</param>
    /// <param name="met">
    /// What the walk raised after it: the place (<see cref="UntoldPathException"/>), or an end raised that names one - a
    /// refusal of the work it ended, with words of its own - which are kept.
    /// </param>
    /// <remarks>
    /// The one owner of an untold place met once the work is whole. Let through as it came, the place would end the command
    /// 13 with none of what was done said, as if nothing was; passed over, the place would be lost; kept without the words
    /// of the end that carried it, what that end refused would be. Work that did not end whole is no work this says: an
    /// end in order of another code is said beside the place by <see cref="AfterTheEnd"/>, and an end that is raised is
    /// raised together with the place (<see cref="Beside"/>, <see cref="BesideFailure"/>, made by <see cref="Together"/>).
    /// </remarks>
    /// <exception cref="ArgumentException">
    /// <paramref name="done"/> did not succeed, or <paramref name="met"/> names no place or is a defect.
    /// </exception>
    public static CommandOutcome AfterWhole(CommandOutcome done, Exception met)
    {
        ArgumentNullException.ThrowIfNull(done);
        ArgumentNullException.ThrowIfNull(met);

        if (!done.Succeeded)
        {
            throw new ArgumentException($"Only work done whole is said beside a place met after it; this work ended {done.ExitCode}.", nameof(done));
        }

        return Kept(done, HarnessExit.Refused, met);
    }

    /// <summary>
    /// What an end in order - work that stands, its records written and its answer composed, whatever its code - ends with
    /// where a place the walk could not see past was met on its way out: an end that succeeded is work done whole
    /// (<see cref="AfterWhole"/>, 13); an end the place itself brought about (<paramref name="byThePlace"/>) ends refused
    /// (<see cref="HarnessExit.Refused"/>), naming it; any other end - a pause on a question, a stop, a failure - keeps its
    /// own code. Either way <paramref name="ended"/>'s lines and facts are kept, its words said first and what was met after
    /// them: the place in <see cref="Refusal"/>'s words, or an end that names one in its own.
    /// </summary>
    /// <param name="ended">What the work answered as it ended in order.</param>
    /// <param name="met">
    /// The first place met on its way out: the place (<see cref="UntoldPathException"/>), or an end raised that names one
    /// (<see cref="Meaning"/>) - a read-only agent's deletion's refusal, in its own words - which are kept.
    /// </param>
    /// <param name="byThePlace">
    /// Whether the place ended the work where it ended: the work would have gone on, or ended otherwise, had it not been met -
    /// a run paused because its poller met it, never 130, which says a pause or a stop was asked of the run: a person's, or
    /// the pause a reason step asks where its every account is at its limit or its provider's service failed.
    /// </param>
    /// <remarks>
    /// The one owner of an untold place met beside an end in order, whatever its code: 13 says the harness could not run
    /// past the place, so it is the end's code only where the place made the end - put over a failure (20, 21), a question's
    /// pause (1) or a pause or a stop asked of the run (130), it would hide what the work came to. A defect is never an end
    /// in order: it is raised, and what was met goes beside it (<see cref="BesideFailure"/>).
    /// </remarks>
    /// <exception cref="ArgumentException"><paramref name="met"/> names no place or is a defect.</exception>
    public static CommandOutcome AfterTheEnd(CommandOutcome ended, Exception met, bool byThePlace)
    {
        ArgumentNullException.ThrowIfNull(ended);
        ArgumentNullException.ThrowIfNull(met);

        return ended.Succeeded ? AfterWhole(ended, met) : Kept(ended, byThePlace ? HarnessExit.Refused : ended.ExitCode, met);
    }

    /// <summary>
    /// What an end in order - an answer composed, whatever its code - ends with where what was met on its way out, a failure
    /// no place made or a place the walk could not see past (<see cref="UnplacedOrPlace"/>), is said beside it rather than
    /// raised: a place as <see cref="AfterTheEnd"/> says it, the place no maker of the end; a failure no place made after the
    /// end's words, in the one sentence of an end and what was met beside it (<see cref="Then"/>) - the end's own code where
    /// it did not succeed, a stop's 130 and a failure's among them, and the failure's own (<see cref="UnplacedCode"/>, read
    /// by <see cref="MeaningAmong"/>) where it did, for work whose record could not be written did not end whole. Either way
    /// <paramref name="ended"/>'s lines and facts are kept.
    /// </summary>
    /// <param name="ended">What the work answered.</param>
    /// <param name="met">What was met on its way out: a failure no place made, or a place, by itself or several together.</param>
    /// <remarks>
    /// The one owner of a record that cannot be kept as work's answer is given - a side-task's one shot, its chat's ending -
    /// and of a way out that fails after it - a side-task's owner given back - so the failure never replaces what the work
    /// came to, nor is dropped for it.
    /// </remarks>
    /// <exception cref="ArgumentException"><paramref name="met"/> is a stop, a defect, or anything else such an answer does not take.</exception>
    public static CommandOutcome MetOnTheWayOut(CommandOutcome ended, Exception met)
    {
        ArgumentNullException.ThrowIfNull(ended);
        ArgumentNullException.ThrowIfNull(met);

        if (!UnplacedOrPlace(met))
        {
            throw new ArgumentException($"Only a failure no place made, or a place, is said beside an end in order; this one is not: {met.Message}", nameof(met));
        }

        var meaning = MeaningAmong(met);

        return meaning.Untold is not null
            ? AfterTheEnd(ended, met, byThePlace: false)
            : ended with { ExitCode = ended.Succeeded ? meaning.ExitCode : ended.ExitCode, Message = Then(ended.Message, meaning.Message) };
    }

    /// <summary>
    /// What work ends with where a place the walk could not see past was met on its way out while <paramref name="ending"/>
    /// was already ending it: the two raised together, that end first, by the one maker of several raised together
    /// (<see cref="Together"/>) - neither hides the other, the end is kept as it was raised (<see cref="KeptBeside"/>), and
    /// what they come to is read by the one reader of several things met together (<see cref="MeaningAmong"/>): a defect stays
    /// one, raised together with the place (<see cref="AggregateException"/>) and read as the defect it is, saying both; any
    /// other end - a failure of a file's among them, which is never a defect (<see cref="Meaning"/>) - comes to the code the
    /// two mean together - a stop's, a program's that could not start, or a refusal's of the run, kept; any other ending
    /// refused (<see cref="HarnessExit.Refused"/>), as the place makes it - each said in its own words, the end's first and the place
    /// after them in <see cref="Refusal"/>'s, a place said once however often it was met, and carries the first place met
    /// (<see cref="HarnessException.Untold"/>): one the ending carried already, else this one.
    /// </summary>
    /// <param name="ending">What was already ending the work.</param>
    /// <param name="untold">What the walk raised on the way out.</param>
    /// <remarks>
    /// An untold place met beside another end, made as every other thing met beside an end is (<see cref="Together"/>, which
    /// <see cref="BesideFailure"/> raises through too). Raised in its place, the place would hide a defect behind 13, or a
    /// refusal or an interruption behind words of its own; passed over, it would be lost.
    /// </remarks>
    public static Exception Beside(Exception ending, UntoldPathException untold)
    {
        ArgumentNullException.ThrowIfNull(ending);
        ArgumentNullException.ThrowIfNull(untold);

        return Together([ending, untold]);
    }

    /// <summary>
    /// An end kept beside what was met on the way out of the work it ended (<see cref="Beside"/>,
    /// <see cref="BesideFailure"/>): the end as it was raised, its type kept, and what was met.
    /// </summary>
    /// <param name="End">What was already ending the work, as it was raised.</param>
    /// <param name="Met">What was met on the way out.</param>
    public sealed record EndBeside(Exception End, Exception Met);

    /// <summary>
    /// The end <paramref name="raised"/> keeps and what was met beside it, where <see cref="Beside"/>,
    /// <see cref="BesideFailure"/> or <see cref="Together"/> raised the two together - the end, of more than two, those before the last; <see langword="null"/> where it keeps none. Whoever reads a
    /// verdict from a raised end by its type reads the end so (<see cref="Execution.Verdicts.ForFailure"/>, and
    /// <see cref="Execution.Verdicts.Unnamed"/> where nobody named it; <see cref="FirstEnd"/>, <see cref="RefusalAmong"/>):
    /// the one way to the end, which the type the two were raised together as - a
    /// refusal with the end's code, or a defect - never is. The one reading of the two back, beside their one maker, so no
    /// reader spells their shape again: what ended a put whose temporary was left beside it
    /// (<see cref="FileSystem.TemporaryBeside.Came"/>), and what an end that replaces a stopped step's answer says of it
    /// (<see cref="ApartFromTheStop"/>) read them so too.
    /// </summary>
    /// <param name="raised">What work raised.</param>
    public static EndBeside? KeptBeside(Exception raised)
    {
        ArgumentNullException.ThrowIfNull(raised);

        return Ends.TryGetValue(raised, out var kept) ? kept : null;
    }

    /// <summary>
    /// Each of what <paramref name="raised"/> was raised together as (<see cref="KeptBeside"/>), by itself and as it was
    /// raised, in the order met: the end kept, then what was met beside it, each read so in turn; <paramref name="raised"/>
    /// alone where it keeps none. Each once: one met again - the same exception, kept beside more than one end on the way
    /// out, a place said in the same words as one met before it, or a failure no place made (<see cref="Unplaced"/>) said in
    /// the same code and words as one met before it, as a disk that is full meets every write after the first - is read where it was
    /// first met alone, so no reader says one failure twice (<see cref="Said"/>). For whoever does one thing with each by what it is - a place, a failure, a
    /// stop. Work linear in what was raised: each part read once, each kept in a set as it is met, a step each
    /// (<see cref="Work.Step"/>).
    /// </summary>
    /// <param name="raised">What work raised.</param>
    internal static IEnumerable<Exception> EachKept(Exception raised) => new KeptWalk().Each(raised);

    /// <summary>
    /// What of <paramref name="met"/> was not said already, where <paramref name="said"/> was, made one to be said beside an
    /// end in order (<see cref="Together"/>, said by <see cref="MetOnTheWayOut"/>): one walk of <see cref="EachKept"/>'s over
    /// what was said, then over what was met, so a part is said already as <see cref="EachKept"/> reads one met again -
    /// the same exception, a place in the same words, a failure no place made in the same code and words, as a refusal met
    /// again is one (<see cref="BesideFailure"/>): one of other words, or another code, is another. Each of
    /// <paramref name="met"/> nothing of which was said is kept as it came; of one something of which was said, each part
    /// not said, in the order met - a failure no place made beside a place said, in its own words, never dropped with the
    /// place - but where a part of it not said is neither a place nor a failure no place made (a configuration's refusal
    /// beside a place, say), which no such answer takes alone, it is kept whole, said as the place it names. The one owner
    /// of what an answer says of what it met beyond what it said, so no reader tells what was said apart by a rule of its
    /// own.
    /// </summary>
    /// <param name="said">What was said already, in the order said.</param>
    /// <param name="met">What was met, in the order met: each what <see cref="MetOnTheWayOut"/> takes.</param>
    /// <returns>What is left to say, made one; null where nothing is.</returns>
    /// <remarks>Linear in the parts said and met: each read once, kept in the walk's sets as it is met.</remarks>
    public static Exception? Unsaid(IEnumerable<Exception> said, IEnumerable<Exception> met)
        => EachUnsaid(said, met) is [_, ..] left ? Together(left) : null;

    /// <summary>
    /// Each of <paramref name="met"/> that <paramref name="said"/> did not say, by the rule of <see cref="Unsaid"/>, in the order
    /// met, for whoever raises them beside more: an engine session's end, beside what its way out met
    /// (<see cref="Orchestration.Flow.FlowCoordinator"/>).
    /// </summary>
    /// <param name="said">What was said already, in the order said.</param>
    /// <param name="met">What was met, in the order met.</param>
    internal static IReadOnlyList<Exception> EachUnsaid(IEnumerable<Exception> said, IEnumerable<Exception> met)
    {
        ArgumentNullException.ThrowIfNull(said);
        ArgumentNullException.ThrowIfNull(met);

        var walk = new KeptWalk();

        foreach (var one in said)
        {
            _ = walk.Each(one).Count();
        }

        List<Exception> left = [];

        foreach (var each in met)
        {
            var passedBefore = walk.Passed;
            List<Exception> parts = [.. walk.Each(each)];

            if (walk.Passed == passedBefore || parts.Exists(part => Meaning(part).Untold is null && !Unplaced(part)))
            {
                left.Add(each);
            }
            else
            {
                left.AddRange(parts);
            }
        }

        return left;
    }

    /// <summary>
    /// Every end the legs of a command ended its run with, made one (<see cref="Together"/>), each said once in the order the
    /// legs were selected (<see cref="Unsaid"/>): and the end several legs of one host met alike - the same host, command,
    /// code and words, whichever leg each was run for (<see cref="HarnessException.OfAHost"/>) - one, said where the first of
    /// them met it, with the legs named together (<see cref="HostsEnd.Said"/>), and what the starts before it said of each leg
    /// beside it (<see cref="HostsEnd.Retried"/>). One leg's end is raised as it came. Where the
    /// run was stopped, the stop is the end they begin as, whichever leg met its own first: the run ends as a stop does,
    /// every refusal said beside it, and the stop itself is said once, however many legs it ended.
    /// </summary>
    /// <param name="raised">What each leg that ended the run raised, in the order the legs were selected.</param>
    /// <param name="stop">The run's own stop, where it was stopped by the time its legs had ended; <see langword="null"/> where it was not.</param>
    /// <returns>The end to raise; <see langword="null"/> where no leg ended the run, stopped or not.</returns>
    /// <remarks>Linear in what was raised: each part read once, each host's end found by its cause, each stop by its words.</remarks>
    public static Exception? EndsOfTheRun(IEnumerable<Exception> raised, OperationCanceledException? stop = null)
    {
        ArgumentNullException.ThrowIfNull(raised);

        List<Exception> ends = [.. raised];

        if (stop is not null && ends.Count > 0)
        {
            var stopped = ends.FindAll(Stopped);

            ends = [.. stopped.Count > 0 ? stopped : [stop], .. ends.Where(end => !Stopped(end))];
        }

        List<Exception> parts = [];
        Dictionary<(string Host, string Command, int ExitCode, string? Words, bool Stopped), (int At, List<string> Legs, List<(string Leg, IReadOnlyList<string> Said)> Retried)> hosts = [];
        HashSet<string> stops = new(StringComparer.Ordinal);
        var walk = new KeptWalk();
        var alike = false;

        foreach (var part in ends.SelectMany(walk.Each))
        {
            if (Stop(part) && !stops.Add(Meaning(part).Message))
            {
                alike = true;
                continue;
            }

            if ((part as HarnessException)?.OfAHost is { } end)
            {
                if (hosts.TryGetValue(end.Cause, out var met))
                {
                    met.Legs.AddRange(end.Legs);
                    met.Retried.AddRange(end.Retried);
                    continue;
                }

                hosts.Add(end.Cause, (parts.Count, [.. end.Legs], [.. end.Retried]));
            }

            parts.Add(part);
        }

        foreach (var (at, legs, retried) in hosts.Values)
        {
            var first = ((HarnessException)parts[at]).OfAHost!;

            if (legs.Count > first.Legs.Count)
            {
                parts[at] = EndOfAHostsRun(first with { Legs = legs, Retried = retried })!;
                alike = true;
            }
        }

        return alike ? Together(parts) : Unsaid([], ends);
    }

    /// <summary>
    /// One walk of what was raised together, each part read alone (<see cref="KeptBeside"/>) and once however often it is
    /// met (<see cref="EachKept"/>'s rule), over as many raised as it is given in turn: what an earlier one held is met
    /// again in a later one, so the walk tells what is said already apart from what is not (<see cref="Unsaid"/>).
    /// </summary>
    private sealed class KeptWalk
    {
        private readonly HashSet<Exception> _met = new(ReferenceEqualityComparer.Instance);
        private readonly HashSet<string> _places = new(StringComparer.Ordinal);
        private readonly HashSet<string> _failures = new(StringComparer.Ordinal);

        /// <summary>A failure no place made as the walk tells it from another: by its code and its words together.</summary>
        /// <param name="meaning">What it means.</param>
        private static string Said(MeaningOf meaning) => $"{meaning.ExitCode.ToString(System.Globalization.CultureInfo.InvariantCulture)} {meaning.Message}";

        /// <summary>How many parts the walk met again and passed by, as it read them.</summary>
        public int Passed { get; private set; }

        /// <summary>Each part of <paramref name="raised"/> the walk had not met yet, in the order met.</summary>
        /// <param name="raised">What work raised.</param>
        public IEnumerable<Exception> Each(Exception raised)
        {
            var left = new Stack<Exception>([raised]);

            while (left.TryPop(out var next))
            {
                Work.Step();

                if (KeptBeside(next) is { } kept)
                {
                    left.Push(kept.Met);
                    left.Push(kept.End);
                }
                else if (_met.Add(next) && (Meaning(next) is { Untold: not null } place ? _places.Add(place.Message) : !Unplaced(next) || _failures.Add(Said(Meaning(next)))))
                {
                    yield return next;
                }
                else
                {
                    Passed++;
                }
            }
        }
    }

    /// <summary>
    /// The end <paramref name="raised"/> began as: itself where it keeps none (<see cref="KeptBeside"/>) and says none in
    /// other words (<see cref="InOtherWords"/>, <see cref="Otherwise"/>), else the end it keeps or says, read so in turn - an
    /// end kept beside what was met, then kept again beside what letting more go met, then said in the words of the work it
    /// ended - a host's restarts said on it among them - read back to the first. Whoever asks whether work was stopped reads
    /// this (<see cref="Stopped"/>), so a stop kept beside more than one thing met, or said in other words, is a stop.
    /// </summary>
    /// <param name="raised">What work raised.</param>
    public static Exception FirstEnd(Exception raised) => WayBack(raised).First;

    /// <summary>
    /// The end <paramref name="raised"/> began as (<see cref="FirstEnd"/>), and whether an end on the way back to it is a
    /// failure met at what every run decides by (<see cref="HarnessException.EndsEveryRun"/>) - the mark carried as the place
    /// is, however the end was worded, so an end said in other words that began as a file failure keeps it, read in one walk.
    /// </summary>
    /// <param name="raised">What work raised.</param>
    private static (Exception First, bool EndsEveryRun) WayBack(Exception raised)
    {
        ArgumentNullException.ThrowIfNull(raised);

        var first = raised;
        var endsEveryRun = false;

        while (true)
        {
            endsEveryRun |= first is HarnessException { EndsEveryRun: true };

            if (KeptBeside(first) is { } kept)
            {
                first = kept.End;
            }
            else if (Otherwise.TryGetValue(first, out var worded))
            {
                first = worded.End;
            }
            else
            {
                return (first, endsEveryRun);
            }
        }
    }

    /// <summary>
    /// Whether <paramref name="raised"/> is a stop: whether the end it began as (<see cref="FirstEnd"/>) is one - a stop
    /// raised, kept beside what was met on the way out however many times, or said in other words. The one answer to whether
    /// work was stopped, for every reader of a raised end - an agent's (<see cref="Agents.AgentRunner"/>) and what an end says
    /// apart from the stop (<see cref="ApartFromTheStop"/>) among them; a catch that answers a stop in a stop's code and words
    /// asks it through <see cref="StoppedWithoutDefect"/> - a leg's end (<see cref="Execution.LegExecutor"/>) and an agent
    /// run's status among them - for a stop raised together with a defect is no such stop.
    /// </summary>
    /// <param name="raised">What work raised.</param>
    public static bool Stopped(Exception raised) => Stop(FirstEnd(raised));

    /// <summary>
    /// Whether <paramref name="raised"/> is a stop that is no defect: a stop (<see cref="Stopped"/>), by itself or with what
    /// was met beside it on its way out, none of which is a defect (<see cref="MeaningAmong"/>). The one rule of every catch
    /// that answers a stop in a stop's code and words: a stop raised together with a defect passes it by, raised as the
    /// defect it is - it ends 70, the stop said beside it - for a defect is never hidden behind a stop. It decides nothing of
    /// a place met beside the stop: a catch that answers such a stop as the stop says what was met after its words, and one
    /// that lets a place pass to its caller asks <see cref="StoppedWithNothingToSay"/> instead. Read by a side-task's every
    /// stop (<see cref="Agents.SideTasks.SideTaskService"/>, its turns' <c>Working</c>), a session's end
    /// (<see cref="Orchestration.Flow.FlowService"/>), an agent run's status (<see cref="Agents.AgentRunner"/>), an asking of
    /// the advisor's stop, by the advisor and by the engine (<see cref="Orchestration.Flow.AdvisorRunner"/>,
    /// <see cref="Orchestration.Flow.FlowCoordinator"/>), a leg's stop (<see cref="Execution.LegExecutor"/>), a build floor's
    /// (<see cref="Build.BuildService"/>), an arm's bound's (<see cref="Mutations.ArmTestRunner"/>), a typed <c>up</c>'s or
    /// <c>down</c>'s command stopped (<see cref="SetUps.SetUpService"/>), a leg's set-up command stopped
    /// (<see cref="SetUps.LegSetUps"/>) and a phase its silence bound stopped (<see cref="Execution.PhaseRunner"/>). Work
    /// linear in what was raised: each part read once.
    /// </summary>
    /// <param name="raised">What work raised.</param>
    public static bool StoppedWithoutDefect(Exception raised) => Stopped(raised) && !MeaningAmong(raised).Defect;

    /// <summary>
    /// Whether <paramref name="raised"/> holds neither a defect nor a place the walk could not see past among what was raised
    /// with it (<see cref="MeaningAmong"/>, which reads both at once): a stop or a failure no place made, by itself or beside
    /// more of them - nothing a catch that answers it must pass to its caller, a place to be said as a place is, a defect to
    /// be raised as it is. The one rule of it, for a stop (<see cref="StoppedWithNothingToSay"/>) and for any other end
    /// alike - a program's free slot's ask (<see cref="Execution.UnansweredSlots.FreeSlotAsync"/>), which runs the program
    /// over either. Work linear in what was raised: each part read once.
    /// </summary>
    /// <param name="raised">What work raised.</param>
    public static bool NothingToSay(Exception raised) => MeaningAmong(raised) is { Defect: false, Untold: null };

    /// <summary>
    /// Whether <paramref name="raised"/> is a stop with nothing to say beside it (<see cref="NothingToSay"/>): a stop by
    /// itself, or beside failures no place made. The one rule of a catch that answers a stop as its own but lets a place pass
    /// to its caller, to be said as a place is, and a defect, raised as it is - a program's free slot's ask stopped
    /// (<see cref="Execution.UnansweredSlots.FreeSlotAsync"/>) and an orchestrator's log line whose wait a stop ended
    /// (<see cref="Orchestration.OrchestrationLog"/>). Work linear in what was raised: each part read once.
    /// </summary>
    /// <param name="raised">What work raised.</param>
    public static bool StoppedWithNothingToSay(Exception raised) => Stopped(raised) && NothingToSay(raised);

    /// <summary>
    /// The refusal of the run among what <paramref name="raised"/> was raised together as (<see cref="EachKept"/>): each part
    /// read by what it is (<see cref="RefusalOfTheRun"/>) - never the type they were raised together as, which beside a place
    /// is a refusal in the words of every part, a failure's among them - one alone as it is, more raised together
    /// (<see cref="Together"/>), each said in the order met; <see langword="null"/> where none is. Read where a line is kept and
    /// the run refused after it (<see cref="RefusalAfterTheLine"/>), which asks first whether a defect is among
    /// them (<see cref="MeaningAmong"/>) - a defect is never hidden behind a place - so a failure said on the line is never said
    /// again in the refusal raised after it; and where what was met is ordered, each that refuses the run first
    /// (<see cref="SetUps.BringingDown.Keep"/>): two raised together as a defect (<see cref="AggregateException"/>) still carry
    /// the refusal either of them is. Work linear in what was raised: each part read once.
    /// </summary>
    /// <param name="raised">What work raised, or letting it go met.</param>
    public static HarnessException? RefusalAmong(Exception raised)
    {
        ArgumentNullException.ThrowIfNull(raised);

        var each = EachKept(raised).Select(RefusalOfTheRun).OfType<HarnessException>().ToList();

        return each switch
        {
            [] => null,
            [var one] => one,
            _ => (HarnessException)Together(each),
        };
    }

    /// <summary>
    /// The refusal of the run <paramref name="raised"/> ends the run with as it was raised, where the end it began as - the
    /// first of what it was raised together as (<see cref="EachKept"/>; an end said in other words read as it was said) - is a
    /// refusal of the run (<see cref="RefusalOfTheRun"/>) and no defect is among it (<see cref="MeaningAmong"/>): the whole,
    /// as <see cref="RefusalOfTheRun"/> reads it - a refusal raised beside what was met in the refusal's own code, each said;
    /// a bare place the refusal it comes to (<see cref="Refusal"/>). <see langword="null"/> where it began as anything else - a
    /// failure, a not-admitted, an unmeasured, a program that would not start - however many places were met beside it, and
    /// where a defect is among it: never read by the type they were raised together as, which beside a place is a refusal.
    /// The one rule of a catch that lets a refusal of the run a unit of work raised end the run unrecorded, and records a line
    /// for every other end - a leg's (<see cref="Execution.LegExecutor"/>), and a sweep's arm's, worker's, control's and whole
    /// line's (<see cref="Mutations.MutationLegRunner"/>): an end kept beside a place is that end's line, the place
    /// refusing the run once the line is recorded (<see cref="RefusalAfterTheLine"/>) - a failed ask of a
    /// dispatched leg's process kept beside a place nobody heard among them (<see cref="Runs.DispatchedShards"/>). Work linear
    /// in what was raised.
    /// </summary>
    /// <param name="raised">What a unit of work raised.</param>
    public static HarnessException? RefusalBegun(Exception raised)
    {
        ArgumentNullException.ThrowIfNull(raised);

        return RefusalOfTheRun(EachKept(raised).First()) is not null && !MeaningAmong(raised).Defect ? RefusalOfTheRun(raised) : null;
    }

    /// <summary>
    /// The refusal of the run a line read from <paramref name="met"/> ends the run with once it is kept: each refusal of the
    /// run among what was met (<see cref="RefusalAmong"/>) - a place the walk could not see past among them - after
    /// <paramref name="ending"/>, the refusal the line ends the run with already, said beside it (<see cref="BesideFailure"/>);
    /// <paramref name="ending"/> as it is where <paramref name="met"/> holds none, and where a defect of this tool's is among it
    /// (<see cref="MeaningAmong"/>): a defect is never hidden behind a place, so no refusal among them ends the run - the line
    /// read from them is <c>poisoned</c>, each said on it (<see cref="Execution.Verdicts.ForFailure"/>). The one rule of a line
    /// kept beside a refusal of the run, for every unit of work whose end did not begin as one (<see cref="RefusalBegun"/>): a
    /// leg's (<see cref="Execution.LegEntry.WithRefusalMet"/>), and a sweep's arm's, worker's, control's and whole line's
    /// (<see cref="Mutations.MutationLegRunner"/>). Work linear in what was met: each part read once.
    /// </summary>
    /// <param name="ending">The refusal the line ends the run with already; none where it ends it with none.</param>
    /// <param name="met">What the unit of work raised, or what letting it go met beside the line it came to.</param>
    public static HarnessException? RefusalAfterTheLine(HarnessException? ending, Exception met)
    {
        ArgumentNullException.ThrowIfNull(met);

        if (MeaningAmong(met).Defect || RefusalAmong(met) is not { } refusal)
        {
            return ending;
        }

        return ending is { } own && BesideFailure(own, refusal) is HarnessException both ? both : refusal;
    }

    /// <summary>
    /// The first place the walk could not see past among what <paramref name="raised"/> was raised together as
    /// (<see cref="EachKept"/>), each read by the one reader of the place an end carries (<see cref="Meaning"/>);
    /// <see langword="null"/> where none names one - a refusal of the run that is no place's among them. Read by whoever does
    /// something for a place, whatever it was met beside: a place beside a place, beside a failure or beside a stop is
    /// raised as a refusal, or as a defect, never as the place itself.
    /// </summary>
    /// <param name="raised">What work raised, or a way out of it met.</param>
    public static UntoldPathException? PlaceAmong(Exception raised)
    {
        ArgumentNullException.ThrowIfNull(raised);

        return EachKept(raised).Select(each => Meaning(each).Untold).FirstOrDefault(place => place is not null);
    }

    /// <summary>
    /// What <paramref name="raised"/> says, each of what it was raised together as (<see cref="EachKept"/>) in the words
    /// <paramref name="words"/> gives it, the first first and each after it as what was met beside it (<see cref="ThenMet"/>) -
    /// never the words of the type they were raised as (<see cref="Together"/>) - a refusal of this tool's in the words they
    /// come to together, or, a defect among them, .NET's aggregate of them. One alone is said as it is given, whatever it
    /// ends with; more end as a clause, for the line that goes on after them.
    /// </summary>
    /// <param name="raised">What was raised.</param>
    /// <param name="words">The words of one of them.</param>
    internal static string EachSaid(Exception raised, Func<Exception, string> words) => Said([.. EachKept(raised)], words);

    /// <summary>What <paramref name="each"/> says, in turn, each in the words <paramref name="words"/> gives it (<see cref="EachSaid"/>).</summary>
    private static string Said(IReadOnlyList<Exception> each, Func<Exception, string> words)
    {
        var said = each.Select(words).ToList();

        return said is [var only] ? only : ThenEach(said[0], said.Skip(1)).TrimEnd('.');
    }

    /// <summary>
    /// <paramref name="words"/>, the words an end a stop brought is said in, with what was met beside the stop on its way out
    /// after them - a failure of a file's, a refusal, a place's - as what <paramref name="stopped"/> says apart from the stop
    /// (<see cref="ApartFromTheStop"/>), in the one sentence of an end and what was met beside it (<see cref="Then"/>); the
    /// words as they are where nothing was met beside it. What the stop left is none of it: said after these words, as every
    /// stop's is (<see cref="StoppedLeavingException.Told(string, Exception)"/>). The one saying of a stop together with what
    /// was met beside it, for an agent's run its stop ended and every stop of a side-task's alike, so what was met beside a
    /// stop is never dropped with it, nor the stop read by the type the two were raised together as.
    /// </summary>
    /// <param name="words">The end's own words.</param>
    /// <param name="stopped">The stop, as it was caught: one <see cref="Stopped"/> answers is a stop.</param>
    /// <exception cref="ArgumentException"><paramref name="stopped"/> is no stop.</exception>
    public static string StopWords(string words, Exception stopped)
    {
        ArgumentNullException.ThrowIfNull(words);
        ArgumentNullException.ThrowIfNull(stopped);

        if (!Stopped(stopped))
        {
            throw new ArgumentException($"Only a stop is said in a stop's words; this is none: {stopped.Message}", nameof(stopped));
        }

        return ApartFromTheStop(stopped) is { } met ? Then(words, met) : words;
    }

    /// <summary>
    /// <paramref name="first"/>, then each of <paramref name="met"/> as what was met beside it (<see cref="ThenMet"/>), in
    /// order - the one sentence of an end and everything met beside it (<see cref="Then"/>), made once in work linear in what
    /// it says; <paramref name="first"/> as it is where nothing was met.
    /// </summary>
    /// <param name="first">The end's own words.</param>
    /// <param name="met">What was met beside it, each in its own words, in the order met.</param>
    internal static string ThenEach(string first, IEnumerable<string> met)
        => string.Concat(met.Select(ThenMet)) is { Length: > 0 } then ? ReportText.Sentence(first) + then : first;

    /// <summary>
    /// What <paramref name="raised"/> means to work that answers a failure no place made as its own (<see cref="Unplaced"/>):
    /// each of what it was raised together as (<see cref="EachKept"/>) read by what it is, never by the type they were raised
    /// together as (<see cref="Together"/>) - a refusal of this tool's, or, a defect among them, .NET's aggregate of them,
    /// whose type alone reads as a defect. Its words say each, the first first, in its
    /// own: what each means (<see cref="Meaning"/>), a file failure in its own words. One raised by itself means what
    /// it means (<see cref="Meaning"/>), a failure of a file in its own code and words (<see cref="UnplacedCode"/>). Of several: a
    /// defect among them makes them a defect, each said and no place carried, for a defect is never hidden behind a place;
    /// else the end they began as (<see cref="FirstEnd"/>) keeps its code where it is a stop (<see cref="Stopped"/>), what
    /// a command came to, a program that could not start (<see cref="ExitCodeFor"/>), or a refusal of the run
    /// (<see cref="HarnessExit.RefusesTheRun"/>, or a failure at what every run decides by,
    /// <see cref="MeaningOf.EndsEveryRun"/>, which they then carry on) - a configuration's refused in its own code, the
    /// places beside it said; else
    /// the first place among them (<see cref="PlaceAmong"/>) ends them refused (<see cref="HarnessExit.Refused"/>), whatever
    /// failure it was met beside; else they keep the code of the end they began as. Whatever they are, but a defect, they carry the first place among them.
    /// </summary>
    /// <param name="raised">What work raised, or a way out of it met.</param>
    /// <remarks>
    /// The one reading of what several things met together mean, for every answer that says them: what a word of a failure
    /// says (<see cref="Words"/>), a step stopped part way (<see cref="PartWay(Exception, int)"/>), an end said beside the
    /// place it met on its way out (<see cref="AfterTheEnd"/>), an end raised beside a failure or a place met on its way out
    /// (<see cref="BesideFailure"/>, <see cref="Beside"/>), what a flow step's runner raised
    /// (<see cref="Orchestration.Flow.FlowStepResult.Raised"/>), a typed <c>up</c>'s or <c>down</c>'s answer
    /// (<see cref="SetUps.SetUpService"/>, <see cref="SetUps.SetUpReports"/>), and a leg's end and the refusal of the run it
    /// may carry (<see cref="Execution.Verdicts.ForFailure"/>, <see cref="Execution.LegEntry.WithRefusalMet"/>). Each part is read by the one reading of one
    /// part (<see cref="Meaning"/>), alone or among several. Work linear in what was raised: each part read once.
    /// </remarks>
    public static MeaningOf MeaningAmong(Exception raised)
    {
        ArgumentNullException.ThrowIfNull(raised);

        var each = EachKept(raised).ToList();
        var said = Said(each, one => Meaning(one).Message);

        if (each is [var only])
        {
            return Meaning(only) with { Message = said };
        }

        var meanings = each.Select(Meaning).ToList();

        if (meanings.Any(meaning => meaning.Defect))
        {
            return new(HarnessExit.InternalError, ReportText.Sentence(said), Defect: true);
        }

        var first = FirstEnd(raised);
        var began = Meaning(first) with { EndsEveryRun = WayBack(raised).EndsEveryRun };
        var own = began.ExitCode;
        var place = meanings.Select(meaning => meaning.Untold).FirstOrDefault(untold => untold is not null);
        var code = place is null || Stopped(raised) || ExitCodeFor(first) is not null || HarnessExit.RefusesTheRun(own) || began.EndsEveryRun ? own : HarnessExit.Refused;

        return new(code, ReportText.Sentence(said), Defect: false) { Untold = place, EndsEveryRun = began.EndsEveryRun };
    }

    /// <summary>
    /// Whether every one of what <paramref name="raised"/> was raised together as (<see cref="EachKept"/>) is a failure
    /// <paramref name="kind"/> takes - <paramref name="raised"/> itself where it keeps none - never the type they were raised
    /// together as (<see cref="Together"/>), which for two failures of a file is a refusal of this tool's
    /// (<see cref="HarnessException"/>), no file failure, and with a defect among them .NET's aggregate of them. Several
    /// where any one is not of the kind are none of it, for that one is said as what it is.
    /// </summary>
    /// <param name="raised">What work raised.</param>
    /// <param name="kind">Whether one of them is of the kind a catch takes: a file failure (<see cref="FileFailure"/>), say.</param>
    /// <remarks>
    /// The one rule by which a catch that takes a failure of one kind takes several of it raised together as it takes one -
    /// above all the lines a phase could not tell, raised together beside what ended it once it has ended
    /// (<see cref="Execution.PhaseRunner"/>): a build's under its floor (<see cref="Build.BuildService"/>), a set-up's command
    /// (<see cref="SetUps.SetUpCauses.Reads"/>) and an agent's tool call (<see cref="Agents.Runtime.AgentToolRuntime"/>) read them so. Work linear
    /// in what was raised: each part read once.
    /// </remarks>
    public static bool EachIs(Exception raised, Func<Exception, bool> kind)
    {
        ArgumentNullException.ThrowIfNull(raised);
        ArgumentNullException.ThrowIfNull(kind);

        return EachKept(raised).All(kind);
    }

    /// <summary>
    /// The ends <see cref="Together"/> kept - for <see cref="Beside"/> and <see cref="BesideFailure"/> too - by what it raised
    /// each together with what was met as, held as long as that is: so its end is read as it was raised
    /// (<see cref="KeptBeside"/>), while the type the two were raised together as stays what every other reader reads.
    /// </summary>
    private static readonly ConditionalWeakTable<Exception, EndBeside> Ends = new();

    /// <summary><paramref name="raised"/>, kept as what <paramref name="end"/> and <paramref name="met"/> were raised together as.</summary>
    private static Exception Keeping(Exception raised, Exception end, Exception met)
    {
        Ends.AddOrUpdate(raised, new EndBeside(end, met));
        return raised;
    }

    /// <summary>
    /// What <paramref name="raised"/> says apart from a stop it carries: null where it is a stop - its words are the stop's,
    /// and what it left is read as every stop's is (<see cref="StoppedLeavingException.SaidOf"/>); where it was raised beside
    /// a stop (<see cref="KeptBeside"/>, the stop the end it keeps), what each failure met beside it on the way out says read
    /// so in turn, the first met first, in the one sentence of an end and what was met beside it (<see cref="Then"/>) - a
    /// refusal of a place among them, never a stop's words again; where it says a stop in other words
    /// (<see cref="InOtherWords"/>), the stop read through them - what it left read once, by the one walk that reads it
    /// wherever it stands among what was raised (<see cref="StoppedLeavingException.LeftAmong"/>), never again in the words
    /// made of its meaning - and what the stop says apart from itself said in those words, nothing where it says nothing;
    /// where an end that is no stop was raised beside a stop met on the way out, what the end means, then what that stop says
    /// apart from itself - what it left read once by the same walk, never again in the words of the two raised together;
    /// and anything else, what it means (<see cref="Meaning"/>) - a failure of a file's in its own words, never a defect's -
    /// whole. The one reading of an end apart from the stop it came
    /// with, for an end that replaces what stopped work answered - a step a stop drained, or its time limit stopped - and says
    /// that answer after its own words.
    /// </summary>
    /// <param name="raised">What was raised.</param>
    public static string? ApartFromTheStop(Exception raised)
    {
        ArgumentNullException.ThrowIfNull(raised);

        return Apart(raised, Stopped(raised));
    }

    /// <summary>
    /// What <paramref name="raised"/> says apart from the stop it is, where <paramref name="stopped"/> - it is a stop, as
    /// <see cref="Stopped"/> answers - and what it means, whole, where it is none (<see cref="ApartFromTheStop"/>). Whether an
    /// end is a stop is the same for it and the end it keeps or says (<see cref="FirstEnd"/>), so it is handed down that way,
    /// and asked of <see cref="Stopped"/> once more only for what was met beside an end: each end read once, the whole read
    /// in work linear in what was raised.
    /// </summary>
    /// <param name="raised">What was raised.</param>
    /// <param name="stopped">Whether <paramref name="raised"/> is a stop (<see cref="Stopped"/>).</param>
    private static string? Apart(Exception raised, bool stopped)
    {
        if (KeptBeside(raised) is { } kept)
        {
            var met = Stopped(kept.Met);

            if (!stopped)
            {
                // An end that is no stop says what it means; a stop met beside it on the way out is read as every stop is -
                // what it left read once, by the one walk that reads it (StoppedLeavingException.LeftAmong), its words never
                // said again - and what it says apart from itself said after the end's. An end kept so is said by what each
                // part of it is (Words), never in the words of the type it was raised together as, which those kept on the
                // way to the last part raised together are made without (Together).
                return !met ? Words(raised)
                    : Apart(kept.Met, met) is { } apart ? Then(Apart(kept.End, stopped)!, apart)
                    : Apart(kept.End, stopped);
            }

            // What was met is read as the whole is: a stop met on the way out says nothing more - what it left is read as
            // every stop's is - and one raised beside a stop of its own says what was met beside that.
            var end = Apart(kept.End, stopped);

            return Apart(kept.Met, met) is { } said ? end is null ? said : Then(end, said) : end;
        }

        if (Otherwise.TryGetValue(raised, out var worded))
        {
            return !stopped ? Meaning(raised).Message : Apart(worded.End, stopped) is { } said ? worded.Words(said) : null;
        }

        // A stop's words are the stop's, and what it left is read as every stop's is: nothing apart from it.
        return stopped ? null : Meaning(raised).Message;
    }

    /// <summary>
    /// What an end in order ends with where a failure no place made (<see cref="Unplaced"/>) kept a record its answer reads
    /// unread - a record there, unread, never one that is not: <paramref name="ended"/>'s code, lines and facts kept, its
    /// words said first and the failure's after them, in the one sentence of an end and what was met beside it
    /// (<see cref="Then"/>), so whoever reads the answer's line alone - a command's <c>--json</c> summary - is told it too.
    /// </summary>
    /// <param name="ended">What the work answered as it ended in order.</param>
    /// <param name="unread">The failure's own words, naming the record.</param>
    /// <remarks>
    /// The failure's code is never the end's: what the work came to stands, as a line the log could not take leaves it; a
    /// place met so is said by <see cref="AfterTheEnd"/>, which may.
    /// </remarks>
    public static CommandOutcome Unread(CommandOutcome ended, string unread)
    {
        ArgumentNullException.ThrowIfNull(ended);
        ArgumentException.ThrowIfNullOrWhiteSpace(unread);

        return ended with { Message = Then(ended.Message, unread) };
    }

    /// <summary>
    /// <paramref name="ended"/> with <paramref name="code"/>, its lines and facts kept, its words said first and what
    /// <paramref name="met"/> means after them (<see cref="MeaningAmong"/>) - the refusal a bare place comes to
    /// (<see cref="Refusal"/>), the words of an end that names one, or each of a place and what it was raised together with,
    /// a failure of a file among them - in the one sentence of an end and what was met beside it (<see cref="Then"/>), which
    /// what is raised together is said in too (<see cref="Together"/>, by <see cref="ThenEach"/>): the one shape of an end
    /// beside a place, for an outcome and a raised end alike.
    /// </summary>
    /// <exception cref="ArgumentException"><paramref name="met"/> names no place or is a defect.</exception>
    private static CommandOutcome Kept(CommandOutcome ended, int code, Exception met)
    {
        var meaning = MeaningAmong(met);

        if (meaning is not { Defect: false, Untold: not null })
        {
            throw new ArgumentException($"Only an end that names a place is said beside another end as a place is; this one does not: {meaning.Message}", nameof(met));
        }

        return ended with { ExitCode = code, Message = Then(ended.Message, meaning.Message) };
    }

    /// <summary>
    /// A failure met on the way out of work something else was already ending, raised beside that end - the two raised
    /// together, that end first, by the one maker of several raised together (<see cref="Together"/>), as an untold place met
    /// so is (<see cref="Beside"/>): read together by the one reader of several things met together
    /// (<see cref="MeaningAmong"/>), never each by its type alone - a failure of a file's is never a defect. A defect among them
    /// is raised together with the other (<see cref="AggregateException"/>, read as the defect it is); otherwise in the code
    /// they come to - a stop's, a program's that could not start, or a refusal's of the run, kept; a place either carries,
    /// or a bare place met, ending them refused (<see cref="HarnessExit.Refused"/>); else the end's own, a file's failure its own
    /// (<see cref="UnplacedCode"/>) - the end's words first and the failure's after them, each its own, both kept as the
    /// cause, the first place either carries carried on - neither hiding the other. Either way the end is kept as it was
    /// raised, its type with it (<see cref="KeptBeside"/>), for whoever reads a verdict from it. Where either may be none,
    /// the one there is raised as it came, and none where neither is: the one owner of an end and what was met beside it,
    /// for every caller that holds either part only where it came. One failure no place made met twice - the same code
    /// and words, as a look at a run meets the very failure the read it was made for raised (the run's record that does
    /// not read beside the mark of a deletion begun, <see cref="Orchestration.OrchestrationStore.ReadOrchestrator"/>), or a
    /// session's last record the full disk that ended the session - is raised once, as it came first. Three or more are raised together by <see cref="Together"/>.
    /// </summary>
    /// <param name="ending">What was ending the work; none where nothing was.</param>
    /// <param name="failed">What failed on the way out; none where nothing did.</param>
    [return: System.Diagnostics.CodeAnalysis.NotNullIfNotNull(nameof(ending))]
    [return: System.Diagnostics.CodeAnalysis.NotNullIfNotNull(nameof(failed))]
    public static Exception? BesideFailure(Exception? ending, Exception? failed)
        => ending is null ? failed : failed is null || MetAgain(ending, failed) ? ending : Together([ending, failed]);

    /// <summary>Whether <paramref name="again"/> is <paramref name="first"/> met again: a failure no place made (<see cref="Unplaced"/>) of the same code and words, as every reading of several raised together tells one (<see cref="EachKept"/>).</summary>
    private static bool MetAgain(Exception first, Exception again)
        => Unplaced(first) && Unplaced(again)
            && UnplacedCode(first) == UnplacedCode(again) && string.Equals(first.Message, again.Message, StringComparison.Ordinal);

    /// <summary>
    /// Each of <paramref name="raised"/>, raised together in the order given, each beside every one before it by the rule
    /// two are (<see cref="BesideFailure"/>), made in one step - never two at a time, each step reading again all before it:
    /// each kept beside those before it as it was raised (<see cref="KeptBeside"/>), so every reader of what was raised
    /// together finds each part as it was (<see cref="EachKept"/>, <see cref="FirstEnd"/>), and what they come to read once
    /// over them all (<see cref="MeaningAmong"/>). A defect among them is raised together with the rest
    /// (<see cref="AggregateException"/>, read as the defect it is); otherwise in the code they come to, each said in its own
    /// words, the first place among them carried on - the code, the words and the place all read by the one reader of what
    /// was raised together, wherever a place stands among them. One alone is raised as it came. The one maker of several
    /// raised together, for whatever keeps what it meets and raises it once it has ended - the lines a phase could not tell (<see cref="Execution.PhaseRunner"/>), what bringing set-ups down met
    /// (<see cref="SetUps.BringingDown.Met"/>), the parts of a way out (<see cref="EachPart.Met"/>), what a leg's
    /// dispatch met for its process's asks (<see cref="Runs.DispatchedShards"/>), what a command that holds a run met beside
    /// what letting the run go met (<see cref="Orchestration.Flow.FlowRunLeaving"/>), what a search's defect met holding
    /// and recording its answer (<see cref="Web.Search.HarnessWebSearch"/>), what ended an engine session beside what its way
    /// out met - a deletion's defect, an advisor's the session's end took (<see cref="Orchestration.Flow.FlowCoordinator"/>) -
    /// and what a side-task's turn raised beside what its tries' keepings met (<c>Working.EndedBeside</c>) among them, each
    /// gathered first and made once.
    /// </summary>
    /// <param name="raised">What was raised, in the order met: at least one.</param>
    /// <remarks>Work linear in what was raised: each part kept once, and what they come to read over them once.</remarks>
    /// <exception cref="ArgumentException"><paramref name="raised"/> holds nothing.</exception>
    public static Exception Together(IReadOnlyList<Exception> raised)
    {
        ArgumentNullException.ThrowIfNull(raised);

        if (raised.Count == 0)
        {
            throw new ArgumentException("Nothing was raised to raise together.", nameof(raised));
        }

        if (raised.Count == 1)
        {
            return raised[0];
        }

        // Each kept beside those before it, the end read back to the first.
        var before = raised[0];

        for (var at = 1; at < raised.Count - 1; at++)
        {
            before = Keeping(new AggregateException(before, raised[at]), before, raised[at]);
        }

        var last = raised[^1];
        var together = Keeping(new AggregateException(before, last), before, last);
        var meaning = MeaningAmong(together);

        if (meaning.Defect)
        {
            return together;
        }

        return Keeping(new HarnessException(meaning.ExitCode, Work.Text(meaning.Message), together) { Untold = meaning.Untold, EndsEveryRun = meaning.EndsEveryRun }, before, last);
    }

    /// <summary>
    /// The one sentence of an end and what was met beside it: <paramref name="first"/>, the end's own words, as a sentence
    /// of its own, its first letter its own; then <paramref name="met"/>, what was met beside it in its own words - the
    /// refusal of a place (<see cref="Refusal"/>), an end that names one, a failure - after <c>Then, met beside it:</c>,
    /// which whatever letter those words begin with follows as it is: one sentence however they begin, and no letter of
    /// either recased to fit the other. Its one writer, for an end in order (<see cref="Kept"/>, <see cref="AfterTheEnd"/>,
    /// <see cref="AfterWhole"/>, <see cref="Unread"/>) and a raised end (<see cref="Together"/>, by <see cref="ThenEach"/>) alike,
    /// for a temporary a put left beside the file failure that ended it (<see cref="FileSystem.TemporaryLeftException"/>), and
    /// for what a stop left beside the end it brought (<see cref="StoppedLeavingException.Told(string, string?)"/>).
    /// </summary>
    /// <param name="first">The end's own words.</param>
    /// <param name="met">What was met beside it, in its own words.</param>
    internal static string Then(string first, string met)
        => $"{ReportText.Sentence(first)}{ThenMet(met)}";

    /// <summary>What <see cref="Then"/> says after the first words: <paramref name="met"/>, met beside them.</summary>
    /// <param name="met">The words met beside them.</param>
    internal static string ThenMet(string met) => $" Then, met beside it: {ReportText.Sentence(met)}";

    /// <summary>What a stop of the work ends on, the end every stop is said as.</summary>
    private const string Interrupted = "Interrupted before completion.";

    /// <summary>What every refusal of a place says after naming it: that nothing was done through the path, and what to do.</summary>
    private const string NothingThrough = "a name past it may be a link that leads anywhere, so nothing was done through that path; let this user look there, or use a path that does not pass it.";

    /// <summary>
    /// The refusal a path whose destination could not be told comes to wherever nothing nearer said what it means: the
    /// harness could not run past the place the walk could not see past (<see cref="HarnessExit.Refused"/>), that place
    /// named, and nothing acted on through the path - the place carried on it (<see cref="HarnessException.Untold"/>).
    /// </summary>
    /// <param name="untold">What the walk raised.</param>
    public static HarnessException Refusal(UntoldPathException untold)
    {
        ArgumentNullException.ThrowIfNull(untold);

        return new(
            HarnessExit.Refused,
            $"Where {untold.Leads}: {NothingThrough}",
            untold)
        {
            Untold = untold,
        };
    }

    /// <summary>
    /// The refusal work raises where a step it composes answered <paramref name="stopped"/> and the work cannot answer it in
    /// an answer of its own: the answer's code, in <paramref name="message"/>, and the place the answer carries
    /// (<see cref="CommandOutcome.Untold"/>), where it carries one, carried on (<see cref="HarnessException.Untold"/>) and
    /// kept as its cause - so whoever reads the refusal by its meaning (<see cref="Meaning"/>) finds the place, and the
    /// code and the place never disagree - and whether git did not answer it (<see cref="CommandOutcome.GitFailed"/>).
    /// </summary>
    /// <param name="stopped">What the step that stopped the work answered.</param>
    /// <param name="message">The work's own words for it.</param>
    public static HarnessException RefusalOf(CommandOutcome stopped, string message)
    {
        ArgumentNullException.ThrowIfNull(stopped);

        return new(stopped.ExitCode, message, stopped.Untold) { Untold = stopped.Untold, GitFailed = stopped.GitFailed, GitHeldBy = stopped.GitHeldBy };
    }

    /// <summary>
    /// <paramref name="ending"/> said in the words of the work it ended: the code it means (<see cref="Meaning"/>), the words
    /// <paramref name="words"/> makes of the line it means - a place's refusal (<see cref="Refusal"/>) for a place the walk
    /// could not see past, never the place's bare message - the place it carries carried on
    /// (<see cref="HarnessException.Untold"/>) and itself kept as the cause: the one way work that adds its own words to
    /// what ended it - where what it fetched is kept, what earlier starts said - re-raises it without losing the place.
    /// </summary>
    /// <param name="ending">
    /// What ended the work: no defect, which is raised as it came. A file failure (<see cref="FileFailure"/>) - a read or a
    /// write this process could not make - is no defect either: said in its own words in the code it means
    /// (<see cref="UnplacedInOtherWords"/>), so no catch that takes one apart from a place ever makes it a defect.
    /// </param>
    /// <param name="words">The work's words, made of the line <paramref name="ending"/> means.</param>
    /// <exception cref="ArgumentException"><paramref name="ending"/> is a defect.</exception>
    public static HarnessException InOtherWords(Exception ending, Func<string, string> words)
    {
        ArgumentNullException.ThrowIfNull(ending);
        ArgumentNullException.ThrowIfNull(words);

        if (FileFailure(ending))
        {
            return UnplacedInOtherWords(ending, words);
        }

        var meaning = Meaning(ending);

        if (meaning.Defect)
        {
            throw new ArgumentException($"A defect is raised as it came, never said in other words: {meaning.Message}", nameof(ending));
        }

        return Worded(new(meaning.ExitCode, words(meaning.Message), ending) { Untold = meaning.Untold, EndsEveryRun = meaning.EndsEveryRun, Held = (ending as HarnessException)?.Held }, ending, words);
    }

    /// <summary>
    /// An end said in other words (<see cref="InOtherWords"/>, <see cref="UnplacedInOtherWords"/>): the end as it came, its
    /// type kept, and the words the work said it in, made of what it means.
    /// </summary>
    /// <param name="End">The end as it came.</param>
    /// <param name="Words">The work's words, made of the line the end means.</param>
    private sealed record SaidOtherwise(Exception End, Func<string, string> Words);

    /// <summary>
    /// The ends <see cref="InOtherWords"/> and <see cref="UnplacedInOtherWords"/> said in other words, by what they raised -
    /// held as long as that is: so a stop said so is read as the stop it is where what it says apart from the stop is read
    /// (<see cref="ApartFromTheStop"/>), as an end raised beside what was met is (<see cref="Ends"/>), while the refusal it
    /// was raised as stays what every other reader reads.
    /// </summary>
    private static readonly ConditionalWeakTable<Exception, SaidOtherwise> Otherwise = new();

    /// <summary>
    /// <paramref name="raised"/>, kept as <paramref name="end"/> said in <paramref name="words"/>: only in the code
    /// <paramref name="end"/> means (<see cref="Meaning"/>), for every reader of several ends reads each back to the end it
    /// says (<see cref="FirstEnd"/>, <see cref="MeaningAmong"/>), so an end said in a code of its own would come to one code
    /// alone and another among several. Work that answers an end in another code raises a refusal of its own, the end its
    /// cause (<see cref="InALegsPlace"/>'s link).
    /// </summary>
    /// <exception cref="ArgumentException"><paramref name="raised"/>'s code is not the one <paramref name="end"/> means.</exception>
    private static HarnessException Worded(HarnessException raised, Exception end, Func<string, string> words)
    {
        if (Meaning(end).ExitCode is var meant && meant != raised.ExitCode)
        {
            throw new ArgumentException($"An end is said in other words only in the code it means, {meant}, never {raised.ExitCode}: {end.Message}", nameof(raised));
        }

        Otherwise.AddOrUpdate(raised, new SaidOtherwise(end, words));
        return raised;
    }
}
