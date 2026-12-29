using DssHarness.Core.Results;

namespace DssHarness.Core.FileSystem;

/// <summary>
/// The one rule of a file put in place from a temporary made beside it, as every whole write of the tool is - an atomic
/// write of the file system's (<see cref="PhysicalFileSystem"/>), a held directory's write (<see cref="HeldDirectory.Write"/>),
/// a verified copy (<see cref="VerifiedFileCopy"/>) and a file the tree mirror carries back (<see cref="TreeMirror"/>), its
/// temporary a file a held directory makes in place (<see cref="HeldDirectory.CopyAs"/>) where the system refuses a hard
/// link: the temporary's name, made (<see cref="For(string)"/>) and told (<see cref="Is"/>), and what a put that ended before it was in place leaves -
/// whatever ended it, the temporary taken back, and one that cannot be said beside why the put ended, never in its place
/// and never dropped: a stop's and a file failure's carried in what is raised, a refusal's and a defect's in the second
/// failure raised beside them, each joined to what the puts within it left - and the one reading of what such a put
/// raised (<see cref="Ending"/>, <see cref="Came"/>, <see cref="Left"/>, <see cref="Told"/>). Two puts named by their
/// owners keep the rest of the rule - taken back by it, what they leave said in its one sentence (<see cref="TakeBack"/>,
/// <see cref="Unremoved"/>): a directory put in place from a part made beside it, a commit's copy, its part named by
/// <see cref="Repository.CommittedHarness.PartMark"/>; and a copy of a moment's own made in the temporary directory and put
/// nowhere (<see cref="IFileSystem.CopyToTemporaryFile(Stream)"/>), named there by the file system. The file kept beside a
/// record that then could not be written, no temporary but made for that record alone, is taken back by the same rule and
/// said as what it is (<see cref="Execution.BesideRecord.TakeBack"/>).
/// </summary>
internal static class TemporaryBeside
{
    /// <summary>What follows the file's name in its temporary's, before the digits.</summary>
    private const string Suffix = ".tmp-";

    /// <summary>How many digits end a temporary's name: the first so many of a digest (<see cref="FileContentHash.SpellsPrefix"/>).</summary>
    private const int Digits = 8;

    /// <summary>
    /// A temporary's name beside <paramref name="path"/>: its name with <c>.tmp-</c> and eight digits after it, the first
    /// of the digest of a new GUID - a name no other put takes, in the one form of <see cref="For(string, ReadOnlySpan{byte})"/> -
    /// in its directory: on its volume, so it is renamed over the file in one step.
    /// </summary>
    /// <param name="path">The file the temporary is to be put in place at.</param>
    public static string For(string path) => For(path, Guid.NewGuid().ToByteArray());

    /// <summary>
    /// The temporary's name beside <paramref name="path"/> of a put made the same each time it is made again - the one name
    /// of <see cref="For(string)"/>, its eight digits the first of the digest of <paramref name="seed"/>, what the put is
    /// (<see cref="FileContentHash.Of(ReadOnlySpan{byte})"/>) - so the finish of a put a crash stopped between making its
    /// temporary and renaming it finds what it left by that name: a file the tree mirror carries back
    /// (<see cref="TreeMirror"/>).
    /// </summary>
    /// <param name="path">The file the temporary is to be put in place at.</param>
    /// <param name="seed">What the put is, whole: the same for each time it is made again, another for every other put.</param>
    public static string For(string path, ReadOnlySpan<byte> seed) => Named(path, FileContentHash.Of(seed)[..Digits]);

    /// <summary>
    /// The rule of a <c>.gitignore</c> that takes every temporary's name (<see cref="Is"/>), at any depth - where git folds
    /// case, one of capitals too, which this never makes: init's managed block holds it, so git lists none of a tree's while it
    /// is written - to a person, to a commit, or as the work an agent made then is handed. The readers of a tree's changes pass
    /// over one gone since git listed it besides (<see cref="Git.GitClient"/>), for a tree whose block has no such rule yet.
    /// </summary>
    public static string IgnoreRule { get; } = Named("?*", FileContentHash.NamePattern(Digits));

    /// <summary>The one form of a temporary's name: <paramref name="path"/>, <c>.tmp-</c>, then <paramref name="digits"/>.</summary>
    private static string Named(string path, string digits) => path + Suffix + digits;

    /// <summary>
    /// Whether <paramref name="path"/> ends as a temporary's name does (<see cref="For(string)"/>), so one a stopped process
    /// left is told by whoever lists the directory it was left in.
    /// </summary>
    /// <param name="path">A path or a file's name.</param>
    public static bool Is(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        return path.Length > Suffix.Length + Digits
            && path.AsSpan(path.Length - Digits - Suffix.Length, Suffix.Length).SequenceEqual(Suffix)
            && FileContentHash.SpellsPrefix(path.AsSpan(path.Length - Digits));
    }

    /// <summary>
    /// What is said of <paramref name="temporary"/>, made to be put in place at <paramref name="destination"/>, that
    /// <paramref name="left"/> kept from being removed: the one sentence of a temporary left, for a put that ended
    /// (<see cref="TakeBack"/>) and for one a crash left that a finish could not remove (the tree mirror's).
    /// </summary>
    /// <param name="temporary">The temporary, as it is said.</param>
    /// <param name="destination">Where it was to be put, as it is said; null for a copy put nowhere.</param>
    /// <param name="left">What its removal met.</param>
    public static string Unremoved(string temporary, string? destination, Exception left)
    {
        ArgumentNullException.ThrowIfNull(left);

        var made = destination is null ? "the part copied of a copy made in the temporary directory" : $"the temporary copy made for '{destination}'";

        return UnremovedAs(temporary, made, left);
    }

    /// <summary>
    /// The one shape of what is said of a file made for a write that ended, which <paramref name="left"/> kept from being
    /// removed: which file, what it was made for, and why.
    /// </summary>
    /// <param name="file">The file, as it is said.</param>
    /// <param name="made">What it was made for, as it is said of it: <c>the temporary copy made for '...'</c>.</param>
    /// <param name="left">What its removal met.</param>
    internal static string UnremovedAs(string file, string made, Exception left) => $"'{file}', {made}, could not be removed: {left.Message.TrimEnd('.')}";

    /// <summary>
    /// Takes back <paramref name="temporary"/>, made to be put in place at <paramref name="destination"/>, once
    /// <paramref name="ended"/> - anything at all: a file failure, a stop, a refusal, what a writer or a check raised of its
    /// own, a defect - ended the put before it was in place, by <paramref name="remove"/>: where it is gone, nothing, for the
    /// caller to raise <paramref name="ended"/> as it came; where it cannot be removed, raises what says so beside the
    /// ending, the ending kept whole within it - a stop (<see cref="KnownCauses.Stop"/>) as the stop it is, carrying what it left
    /// (<see cref="StoppedLeavingException"/>), so no catch of a file failure takes it for an answer of its own and goes on
    /// past the stop; a file failure as a file failure (<see cref="TemporaryLeftException"/>), so whoever answers one still
    /// does, and whoever answers the ending by its type reads it through <see cref="Ending"/>; anything else as a second
    /// failure beside the first is (<see cref="KnownCauses.BesideFailure"/>) - a refusal keeping its code and its words
    /// first, a defect staying a defect - the temporary left carried there as what it is
    /// (<see cref="TemporaryUnremovedException"/>). Whatever a put within this one left - a whole write inside another's - is
    /// carried on before what this one left, so <see cref="Left"/> names every temporary on every ending.
    /// </summary>
    /// <param name="ended">What ended the put.</param>
    /// <param name="temporary">The temporary, as it is said.</param>
    /// <param name="destination">Where it was to be put, as it is said; null for a copy put nowhere.</param>
    /// <param name="remove">Removes the temporary, nothing where nothing is there; raises a file failure where it cannot.</param>
    /// <exception cref="StoppedLeavingException">The temporary could not be removed after a stop.</exception>
    /// <exception cref="TemporaryLeftException">The temporary could not be removed after a file failure.</exception>
    /// <exception cref="HarnessException">The temporary could not be removed after a refusal: the refusal's code, its words, then what was left.</exception>
    /// <exception cref="AggregateException">The temporary could not be removed after a defect: the defect, and what was left.</exception>
    public static void TakeBack(Exception ended, string temporary, string? destination, Action remove)
        => TakeBackMade(ended, left => Unremoved(temporary, destination, left), remove);

    /// <summary>
    /// <see cref="TakeBack"/> of any file made for a write that <paramref name="ended"/>
    /// ended, said as <paramref name="unremoved"/> says it where it could not be removed: a temporary's, and a file kept
    /// beside a record that could not be written. What else <paramref name="remove"/> met - a place the harness cannot look
    /// into, a defect - is raised beside the ending too (<see cref="KnownCauses.BesideFailure"/>), its place carried on,
    /// never in the ending's place.
    /// </summary>
    /// <param name="ended">What ended the write.</param>
    /// <param name="unremoved">What is said of the file, from what its removal met, as a clause.</param>
    /// <param name="remove">Removes the file, nothing where nothing is there; raises a file failure where it cannot.</param>
    internal static void TakeBackMade(Exception ended, Func<Exception, string> unremoved, Action remove)
    {
        ArgumentNullException.ThrowIfNull(ended);
        ArgumentNullException.ThrowIfNull(unremoved);
        ArgumentNullException.ThrowIfNull(remove);

        try
        {
            remove();
        }
        catch (Exception left) when (KnownCauses.FileFailure(left))
        {
            var said = unremoved(left);

            throw ended switch
            {
                OperationCanceledException stopped when KnownCauses.Stop(stopped) => new StoppedLeavingException(said, stopped.CancellationToken, stopped),
                _ when KnownCauses.FileFailure(ended) => new TemporaryLeftException(ended, said, left),
                _ => KnownCauses.BesideFailure(ended, KnownCauses.UnplacedInOtherWords(new TemporaryUnremovedException(said, left), _ => said)),
            };
        }
        catch (Exception met)
        {
            throw KnownCauses.BesideFailure(ended, met);
        }
    }

    /// <summary>
    /// Closes <paramref name="closing"/>, what a write that ended was writing through - a put's temporary before it is taken
    /// back, a file made in place, a writer over either: a close that fails - its last bytes or characters flushed to a full
    /// disk - is no end of its own, for the write had already ended and what it could not flush was of what it was writing,
    /// which a put takes back; the runtime lets the file go whatever the flush met, so a removal is tried all the same, and
    /// what ended the write is what is raised. The one rule of a close after an ending, for every write the file system
    /// makes through a stream: a whole write's temporary (<see cref="HeldDirectory.Write"/>, <see cref="PhysicalFileSystem"/>'s
    /// atomic write), and each write run through <see cref="Written"/> - a copy's, a file a held directory makes in place
    /// (<see cref="HeldDirectory.CopyAs"/>), a writer of text's, an archive's and its entries'; a close once the writing
    /// returned is the write's own, its failure the write's.
    /// </summary>
    /// <param name="closing">The stream, or the writer over one, closed or not.</param>
    public static void Closed(IDisposable closing)
    {
        ArgumentNullException.ThrowIfNull(closing);

        try
        {
            closing.Dispose();
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            // What the close met is no end of its own: the put already ended, and its temporary is removed after this.
        }
    }

    /// <summary>
    /// Runs <paramref name="write"/> through <paramref name="through"/> - the stream a file is written through, or a writer
    /// over one - and closes it by the one rule of a close after an ending: where the writing ended, whatever ended it, its
    /// close is no end of its own (<see cref="Closed"/>) and what ended it is raised as it came; where it returned, the close
    /// is the write's own - its last bytes flushed - and its failure the write's. The one frame of a write through what it
    /// closes: a copy (<see cref="IFileSystem.CopyFile(Stream, string, bool)"/>), which a copy made in the temporary
    /// directory and a verified copy write their temporary through; a file a held directory makes in place
    /// (<see cref="HeldDirectory.CopyAs"/>); a writer of text over a whole write's stream - a text written whole
    /// (<see cref="WholeFiles.WriteAllTextAtomic"/>), a tree mirror's journal, an answer's file written again
    /// (<see cref="Agents.ResultLines.RewriteAsync"/>); and an archive over one, and each entry written into it - a command's
    /// output logs (<see cref="Orchestration.Flow.FlowOutputLogs.WriteAsync(string, Orchestration.Flow.OutputLogsEnd, CancellationToken)"/>).
    /// </summary>
    /// <typeparam name="T">What is written through.</typeparam>
    /// <param name="through">What is written through, closed here either way.</param>
    /// <param name="write">Writes through it.</param>
    public static void Written<T>(T through, Action<T> write)
        where T : IDisposable
    {
        ArgumentNullException.ThrowIfNull(through);
        ArgumentNullException.ThrowIfNull(write);

        try
        {
            write(through);
        }
        catch
        {
            Closed(through);
            throw;
        }

        // Closed once the writing returned, its last bytes flushed: a close that fails here is the write's own failure.
        through.Dispose();
    }

    /// <summary>
    /// What ended a put that <paramref name="raised"/> came from, where a file failure ended it and its temporary was left:
    /// that ending (<see cref="TemporaryLeftException.Ended"/>), as it came - the innermost put's, where a put within it ended
    /// it so; else <paramref name="raised"/> itself - a stop
    /// the stop it is (<see cref="StoppedLeavingException"/>), and a refusal or a defect whose temporary was left the
    /// second failure beside it (<see cref="KnownCauses.BesideFailure"/>), which holds that ending first. The one reading a
    /// catch that answers a file failure's ending by its type asks, so a temporary left beside it never turns its answer
    /// into another.
    /// </summary>
    /// <param name="raised">What the put raised.</param>
    public static Exception Ending(Exception raised)
    {
        ArgumentNullException.ThrowIfNull(raised);

        return raised is TemporaryLeftException left ? left.Ended : raised;
    }

    /// <summary>
    /// What ended a put that raised <paramref name="raised"/>, as it came: a file failure's ending, apart from every
    /// temporary left beside it (<see cref="TemporaryLeftException.Ended"/>); a refusal's or a defect's, the first of the
    /// two failures <see cref="TakeBack"/> raised beside each other where it could not remove its temporary
    /// (<see cref="KnownCauses.BesideFailure"/>, the second carrying <see cref="TemporaryUnremovedException"/>) - the
    /// innermost put's, where a put within it ended it so; anything else itself - an ending whose temporary went, and a
    /// stop. The words of each but a stop and <see cref="Left"/> together say the whole of what the put raised, each once.
    /// A stop's own words already say what it left (<see cref="StoppedLeavingException.Said"/>): it is said by them alone,
    /// or by <see cref="Left"/> alone, as an abandoned answer says it (<see cref="Agents.ResultLines"/>) - never both.
    /// </summary>
    /// <param name="raised">What the put raised.</param>
    public static Exception Came(Exception raised)
    {
        ArgumentNullException.ThrowIfNull(raised);

        var came = raised;

        // A refusal's or a defect's ending is read back as the one maker of an end raised beside another kept it
        // (KnownCauses.KeptBeside); what is this rule's own is only the leftover it put there.
        while (came switch
        {
            TemporaryLeftException put => put.Ended,
            _ when KnownCauses.KeptBeside(came) is { Met: HarnessException { InnerException: TemporaryUnremovedException } } kept => kept.End,
            _ => null,
        } is { } before)
        {
            came = before;
        }

        return came;
    }

    /// <summary>
    /// What a put that raised <paramref name="raised"/> left, as a clause: every temporary it, and every put within it, could
    /// not take back, whatever ended each - a file failure's and a stop's (<see cref="TemporaryLeftException.Left"/>,
    /// <see cref="StoppedLeavingException.Left"/>, each holding what the puts within it left first), and a refusal's and a
    /// defect's, carried in the second failure raised beside them (<see cref="TemporaryUnremovedException"/>) - read among
    /// what <paramref name="raised"/> came from by the one reading of a leftover in a cause tree
    /// (<see cref="StoppedLeavingException.LeftAmong"/>), the innermost put's first; null where nothing was left.
    /// </summary>
    /// <param name="raised">What the put raised.</param>
    public static string? Left(Exception raised)
    {
        ArgumentNullException.ThrowIfNull(raised);

        // One that says what was left says it of every put within it too, so nothing below it is read again.
        return StoppedLeavingException.LeftAmong(raised, one => one switch
        {
            TemporaryLeftException put => (true, put.Left),
            StoppedLeavingException stop => (true, stop.Left),
            TemporaryUnremovedException unremoved => (true, unremoved.Left),
            _ => (false, null),
        });
    }

    /// <summary>
    /// <paramref name="words"/>, an answer made of what ended a put (<see cref="Ending"/>), with every temporary
    /// <paramref name="raised"/> says was left (<see cref="Left"/>) after them, as every end and what was met beside it are
    /// said (<see cref="KnownCauses.Then"/>); the words as they are where nothing was left.
    /// </summary>
    /// <param name="words">The answer's words.</param>
    /// <param name="raised">What the put raised.</param>
    public static string Told(string words, Exception raised)
    {
        ArgumentNullException.ThrowIfNull(words);
        ArgumentNullException.ThrowIfNull(raised);

        return Left(raised) is { } left ? KnownCauses.Then(words, left) : words;
    }
}

/// <summary>
/// A put ended by a file failure (<see cref="Ended"/>) whose temporary could not be taken back (<see cref="Left"/>) - or a
/// record's write whose file beside it could not be (<see cref="Execution.BesideRecord.TakeBack"/>): a file failure itself,
/// so whoever answers one answers it, in the ending's words then what was left (<see cref="KnownCauses.Then"/>); the ending kept as it came, for whoever answers it by its type
/// (<see cref="TemporaryBeside.Ending"/>). A put within it that this ending came from - a whole write inside another's -
/// is carried on: what it left said first, and its ending the one kept, as a stop carries the one it came from
/// (<see cref="StoppedLeavingException"/>).
/// </summary>
internal sealed class TemporaryLeftException : IOException
{
    /// <summary>The ending <paramref name="left"/> is said beside, after what the puts it came from left.</summary>
    /// <param name="ended">What ended the put: a file failure.</param>
    /// <param name="left">What was left and why, a clause of its own.</param>
    /// <param name="removal">What the temporary's removal met.</param>
    public TemporaryLeftException(Exception ended, string left, Exception removal)
        : this(TemporaryBeside.Ending(ended), StoppedLeavingException.Joined(TemporaryBeside.Left(ended), left)!, new AggregateException(ended, removal))
    {
    }

    /// <summary>A put ended by <paramref name="ended"/>, the first ending, that left <paramref name="left"/>, every put's.</summary>
    private TemporaryLeftException(Exception ended, string left, AggregateException cause)
        : base(KnownCauses.Then(ended.Message, left), cause)
    {
        Ended = ended;
        Left = left;
    }

    /// <summary>What ended the put, as it came: the innermost put's ending, where a put within it ended it.</summary>
    public Exception Ended { get; }

    /// <summary>
    /// The temporaries left, where each was to be put and why it was left, as a clause of its own: what the puts it came
    /// from left first, then its own.
    /// </summary>
    public string Left { get; }
}

/// <summary>
/// A put's temporary that could not be taken back after a refusal or a defect ended the put (<see cref="TemporaryBeside.TakeBack"/>):
/// what its removal met, said as what was left (<see cref="Left"/>) - a file failure, as the removal's was, so the second
/// failure raised beside the ending says it in a file failure's code (<see cref="KnownCauses.BesideFailure"/>) - and read
/// there as what was left (<see cref="TemporaryBeside.Left"/>), never only in the words.
/// </summary>
/// <param name="left">What was left and why, a clause of its own.</param>
/// <param name="removal">What the temporary's removal met.</param>
internal sealed class TemporaryUnremovedException(string left, Exception removal) : IOException(left, removal)
{
    /// <summary>The temporary left, where it was to be put and why it was left, as a clause of its own.</summary>
    public string Left { get; } = left;
}
