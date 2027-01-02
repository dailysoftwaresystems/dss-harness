using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Processes;
using DssHarness.Core.Repository;

namespace DssHarness.Core.Results;

/// <summary>Who can mend what ended some work, so that the same work goes through once it is asked for again (<see cref="EndMends"/>).</summary>
public enum EndMendedBy
{
    /// <summary>A change of the code: what the work found is a fault of what it worked on.</summary>
    Code,

    /// <summary>A person: this tool refused, or the machine or the configuration did not let the work be done, and no change of the code alters that.</summary>
    Person,

    /// <summary>Nobody: what stood in the way goes by itself - another run's lock, a launch of another process, files another program holds - and the work is asked for again then.</summary>
    ItsOwnTime,
}

/// <summary>
/// The typed mark of an end whose verdict or code alone does not say who can mend it, or says it otherwise: made where the end is met and
/// carried from there - on the exception, the verdict, the leg's line, a host's answer - to the step of a run that ends on it.
/// </summary>
/// <param name="By">Who can mend it.</param>
public sealed record EndMend(EndMendedBy By)
{
    /// <summary>
    /// The file of the tree that was refused, below the tree's root with forward separators, where one caused it: a person's to mend, but
    /// the code's where the work item itself changed it. Null where no file did.
    /// </summary>
    public string? File { get; init; }

    /// <summary>The mark of a refusal the file at <paramref name="path"/> caused, a person's where the work item did not change it: one of the harness's own directory of a tree - an action - by its place there, wherever a copy of that tree lies; any other by its name from the tree's root.</summary>
    /// <param name="path">The file, whole, or below the tree's root.</param>
    public static EndMend OfFile(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        var said = PathContainment.Forward(path);
        var at = said.LastIndexOf(HarnessLayout.DirectoryName + "/", StringComparison.Ordinal);

        return new(EndMendedBy.Person) { File = at > 0 ? said[at..] : said };
    }

    /// <summary>What it waits for, where that is another process's launch on this machine: known in this process alone, never written.</summary>
    public LaunchHold? Hold { get; init; }
}

/// <summary>
/// Who can mend an ending: the one owner of it. A run asks its recovery, where an agent mends the code, for what the code mends and for
/// nothing else; what is a person's it asks a person, and what goes by itself it waits for and tries again. Every verdict of a leg and every code
/// of this tool's has its answer here, and an end whose verdict or code does not tell carries a mark that does (<see cref="EndMend"/>); no text is read for it.
/// </summary>
public static class EndMends
{
    /// <summary>Each verdict's answer, where the line carries no mark; null for one nothing is to be mended of.</summary>
    private static readonly IReadOnlyDictionary<LegVerdict, EndMendedBy?> Verdicted = new Dictionary<LegVerdict, EndMendedBy?>
    {
        [LegVerdict.Passed] = null,
        [LegVerdict.SkippedNotSelected] = null,
        [LegVerdict.Failed] = EndMendedBy.Code,
        [LegVerdict.Violated] = EndMendedBy.Code,
        [LegVerdict.Survived] = EndMendedBy.Code,
        [LegVerdict.Unattributed] = EndMendedBy.Code,
        [LegVerdict.Unwitnessed] = EndMendedBy.Code,
        [LegVerdict.InputsMoved] = EndMendedBy.Code,
        [LegVerdict.Unmeasured] = EndMendedBy.Person,
        [LegVerdict.FileFailed] = EndMendedBy.Person,
        [LegVerdict.Poisoned] = EndMendedBy.Person,

        // Its work had begun, so each new try is the whole of it again: the run tries once more by itself (FlowRetry), and what stops that too is a person's.
        [LegVerdict.Stopped] = EndMendedBy.Person,
        [LegVerdict.SkippedUnavailable] = EndMendedBy.Person,
        [LegVerdict.SkippedToolMissing] = EndMendedBy.Person,
        [LegVerdict.Contended] = EndMendedBy.ItsOwnTime,
        [LegVerdict.LogHeld] = EndMendedBy.ItsOwnTime,
        [LegVerdict.RefusedLocked] = EndMendedBy.ItsOwnTime,
        [LegVerdict.NotAdmitted] = EndMendedBy.ItsOwnTime,
    };

    /// <summary>Each code's answer, of work with no legs and no typed cause; null for one nothing is to be mended of: done, and the run's own stop.</summary>
    private static readonly IReadOnlyDictionary<int, EndMendedBy?> Coded = new Dictionary<int, EndMendedBy?>
    {
        [HarnessExit.Success] = null,
        [HarnessExit.Cancelled] = null,
        [LegExit.Violated] = EndMendedBy.Code,
        [LegExit.Survived] = EndMendedBy.Code,
        [LegExit.Unwitnessed] = EndMendedBy.Code,
        [LegExit.Unattributed] = EndMendedBy.Code,
        [HarnessExit.CommandFailed] = EndMendedBy.Code,
        [LegExit.Contended] = EndMendedBy.ItsOwnTime,
        [LegExit.LogHeld] = EndMendedBy.ItsOwnTime,
        [LegExit.NotAdmitted] = EndMendedBy.ItsOwnTime,
        [LegExit.InputsMoved] = EndMendedBy.Person,
        [HarnessExit.UsageError] = EndMendedBy.Person,
        [HarnessExit.NotInitialized] = EndMendedBy.Person,
        [HarnessExit.ConfigInvalid] = EndMendedBy.Person,
        [HarnessExit.Refused] = EndMendedBy.Person,
        [HarnessExit.ToolMissing] = EndMendedBy.Person,
        [HarnessExit.HostUnavailable] = EndMendedBy.Person,
        [HarnessExit.FileFailed] = EndMendedBy.Person,
        [HarnessExit.Incomplete] = EndMendedBy.Person,
        [HarnessExit.InternalError] = EndMendedBy.Person,
    };

    /// <summary>Every verdict with its answer, for the row that holds each to one.</summary>
    internal static IEnumerable<LegVerdict> AnsweredVerdicts => Verdicted.Keys;

    /// <summary>Every code with its answer, for the row that holds each to one.</summary>
    internal static IEnumerable<int> AnsweredCodes => Coded.Keys;

    /// <summary>
    /// Who can mend work that ended with <paramref name="exit"/> for <paramref name="cause"/>: the cause's answer where it gives one, else the
    /// code's. A code that is a command's own, and none of this tool's, tells what the command found: the code mends it. Null where nothing is to be mended.
    /// </summary>
    /// <param name="exit">The code.</param>
    /// <param name="cause">Why it ended so, where the code alone cannot say.</param>
    public static EndMendedBy? Of(int exit, OutcomeCause cause)
        => cause switch
        {
            OutcomeCause.Configuration or OutcomeCause.PathTooLong or OutcomeCause.APersons => EndMendedBy.Person,
            OutcomeCause.OfTheWork => EndMendedBy.Code,
            _ when cause.IsWaited() => EndMendedBy.ItsOwnTime,
            _ => Coded.TryGetValue(exit, out var by) ? by : EndMendedBy.Code,
        };

    /// <summary>Who can mend a leg that ended <paramref name="verdict"/>: what its line's mark says, else what its build lacks, else the verdict. Null where nothing is to be mended.</summary>
    /// <param name="verdict">The leg's verdict.</param>
    /// <param name="said">The mark its line carries; null where it carries none.</param>
    /// <param name="lacks">What its build lacks, where it is unwitnessed for it.</param>
    /// <param name="otherCompiler">Whether it is red for another compiler than its toolchain declares, and built nothing.</param>
    public static EndMendedBy? Of(LegVerdict verdict, EndMend? said = null, BuildLacks? lacks = null, bool otherCompiler = false)
        => Verdicted[verdict] is not { } by ? null
            : LacksConfiguration(verdict, lacks, otherCompiler) ? EndMendedBy.Person
            : said?.By ?? by;

    /// <summary>Whether what a leg failed for is the configuration's alone to say (<see cref="OutcomeCause.Configuration"/>).</summary>
    /// <param name="verdict">The leg's verdict.</param>
    /// <param name="lacks">What its build lacks, where it is unwitnessed for it.</param>
    /// <param name="otherCompiler">Whether it is red for another compiler than its toolchain declares, and built nothing.</param>
    public static bool LacksConfiguration(LegVerdict verdict, BuildLacks? lacks, bool otherCompiler)
        => otherCompiler || (verdict == LegVerdict.Unwitnessed && lacks is BuildLacks.Undeclared or BuildLacks.Compiler);

    /// <summary>
    /// The mark of the end <paramref name="raised"/> is, read off the typed marks it and what caused it carry; null where none does, and its code or its
    /// verdict tells - save a tree that moved as its copy was made, where nothing ran and the next copy is of what it holds then, and a configuration refused (11, 12), which
    /// its own file caused where no other is named. What was met beside an end on the way out of the work marks nothing: the end alone does.
    /// </summary>
    /// <param name="raised">What the work raised.</param>
    public static EndMend? Of(Exception raised)
    {
        ArgumentNullException.ThrowIfNull(raised);

        if (KnownCauses.Stopped(raised) || KnownCauses.MeaningAmong(raised).Defect)
        {
            return null;
        }

        for (var end = KnownCauses.FirstEnd(raised); end is not null; end = end.InnerException)
        {
            if (end is ProgramStartException { NoRoom: true })
            {
                return new(EndMendedBy.ItsOwnTime);
            }

            if (end is not HarnessException harness)
            {
                continue;
            }

            if (harness.Mend is { } said)
            {
                return said;
            }

            if (harness.GitHeldBy is { } hold)
            {
                return new(EndMendedBy.ItsOwnTime) { Hold = hold };
            }

            if (harness.GitNotAsked || harness.PathTooLong)
            {
                return new(EndMendedBy.Person);
            }

            if (harness.Held is not null || harness.NotAnswered || Unanswered.Is(harness) || harness is { ExitCode: LegExit.InputsMoved, Unmeasured: false })
            {
                return new(EndMendedBy.ItsOwnTime);
            }

            if (harness.ExitCode is HarnessExit.ConfigInvalid or HarnessExit.NotInitialized)
            {
                return EndMend.OfFile(HarnessLayout.ConfigFileRelative);
            }
        }

        return null;
    }

    /// <summary>The cause a step ends for whose end carries <paramref name="said"/>, as its record keeps it; none where it carries none.</summary>
    /// <param name="said">The mark.</param>
    public static OutcomeCause CauseOf(EndMend? said)
        => said?.By switch
        {
            null => OutcomeCause.None,
            EndMendedBy.Code => OutcomeCause.OfTheWork,
            EndMendedBy.ItsOwnTime => OutcomeCause.Passes,
            _ => OutcomeCause.APersons,
        };

    /// <summary>
    /// Who mends work that several ends stopped: the code where it mends any of them, for what it mends is then put right first; else a person where
    /// one is theirs; else its own time. Null where none is to be mended.
    /// </summary>
    /// <param name="each">Each end's own answer.</param>
    public static EndMendedBy? OfSeveral(IEnumerable<EndMendedBy?> each)
        => each.OfType<EndMendedBy>().Order().Select(static by => (EndMendedBy?)by).FirstOrDefault();

    /// <summary>The word a line or a document carries for <paramref name="by"/>.</summary>
    /// <param name="by">Who can mend it.</param>
    public static string Word(EndMendedBy by) => by switch
    {
        EndMendedBy.Code => "code",
        EndMendedBy.Person => "person",
        EndMendedBy.ItsOwnTime => "time",
        _ => throw new ArgumentOutOfRangeException(nameof(by), by, "nobody who can mend an end"),
    };

    /// <summary>Who <paramref name="word"/> says; a person where it is none of the words, as a later build may write one: nothing is paid for what this one does not know.</summary>
    /// <param name="word">The word a line holds.</param>
    public static EndMendedBy Read(string? word)
        => Enum.GetValues<EndMendedBy>().Cast<EndMendedBy?>().FirstOrDefault(by => string.Equals(Word(by!.Value), word, StringComparison.Ordinal)) ?? EndMendedBy.Person;
}

/// <summary>An <see cref="EndMend"/> as a ledger's document writes it, of a leg or of the end of the whole run.</summary>
/// <param name="By">Who can mend it, by its word (<see cref="EndMends.Word"/>).</param>
/// <param name="File">The file that was refused, below the root of the tree; left out where none was.</param>
public sealed record LedgerMend(string? By, string? File = null)
{
    /// <summary><paramref name="mend"/> as it is written; null where there is none.</summary>
    /// <param name="mend">The mark.</param>
    public static LedgerMend? Of(EndMend? mend) => mend is null ? null : new(EndMends.Word(mend.By), mend.File);

    /// <summary>The mark it was written from.</summary>
    public EndMend Read() => new(EndMends.Read(By)) { File = File };
}
