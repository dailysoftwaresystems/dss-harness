using System.Reflection;
using DssHarness.Core.Hosts;

namespace DssHarness.Core.Results;

/// <summary>
/// Exit codes shared by every command. Codes 1-9 are reserved for per command
/// meanings (see <see cref="Git.VerifyGitStatus"/>), so a command specific contract
/// never collides with a cross cutting one - all but 3, unmeasured
/// (<see cref="Execution.LegExit.InputsMoved"/>), which every command shares and none gives another meaning: the machine
/// could not give it what it needed, and nothing says the work is wrong. It is listed among them (<see cref="All"/>) from
/// its one constant.
/// </summary>
/// <remarks>
/// Two rules hold everywhere: zero always means success, and "the thing you asked
/// about failed" never shares a code with "the harness itself could not run",
/// because the two call for different responses.
/// </remarks>
public static class HarnessExit
{
    /// <summary>The command did what was asked.</summary>
    public const int Success = 0;

    /// <summary>Arguments were missing, unknown, or mutually exclusive.</summary>
    public const int UsageError = 10;

    /// <summary>No harness configuration was found. Run <c>DssHarness init</c>.</summary>
    public const int NotInitialized = 11;

    /// <summary>config.json is missing, unparseable, or failed validation.</summary>
    public const int ConfigInvalid = 12;

    /// <summary>A precondition refused the request: dirty tree, name taken, lock held.</summary>
    public const int Refused = 13;

    /// <summary>A required external tool is not installed, or could not be started.</summary>
    public const int ToolMissing = 14;

    /// <summary>
    /// A host the command was pointed at could not be used: it could not be reached, it has no
    /// .NET SDK, DssHarness could not be brought to this machine's version there, its copy of
    /// the repository does not exist, a command run there never reported how it finished, or it and
    /// this machine passed a request or an answer the other end cannot read - the two ends are
    /// different builds (<see cref="Sync.SyncServe.DifferentBuilds"/>). Distinct from
    /// <see cref="CommandFailed"/>: no verdict of the wrapped command is read from it. Distinct from
    /// <see cref="InternalError"/> too: a DssHarness there that failed as a defect is the harness failing, and a leg it left
    /// with no line is <c>poisoned</c>, never skipped as a host not reached; one with its line keeps its verdict, the defect
    /// said on it.
    /// </summary>
    public const int HostUnavailable = 15;

    /// <summary>
    /// The harness could not do its work on this machine: a failure of a file it met itself that no catch answered - a full
    /// disk, a denied path, a pipe that closed, the system's abort of a call - said in its own words
    /// (<see cref="KnownCauses.UnplacedCode"/>); a question it asked git for itself that git did not answer, or answered so
    /// that it does not read (<see cref="Git.GitFailure"/>); or its own memory that ran out (<see cref="KnownCauses.OutOfMemory(Exception)"/>), read
    /// alone or beside another end by <see cref="KnownCauses.MeaningAmong"/>. Distinct from <see cref="CommandFailed"/>, for
    /// nothing asked about failed - a program the harness ran that ran out of memory itself among them, which is that - and from
    /// <see cref="InternalError"/>, for the machine refused a file or memory, which is no defect of this tool's.
    /// </summary>
    public const int FileFailed = 16;

    /// <summary>
    /// The wrapped command ran and reported failure: the build, the tests or the program a person asked for - git and gh
    /// among them only where theirs is the work asked for, a commit, a push, a pull request, a fetch of a workflow. git
    /// failing as the harness asks it something is <see cref="FileFailed"/> (<see cref="Git.GitFailure.Exit"/>).
    /// </summary>
    public const int CommandFailed = 20;

    /// <summary>
    /// The work ran and nothing failed, but not every unit of it reached a verdict; or a change was begun and not
    /// finished - a set-up a leg brought up was not brought down, or a deletion, a fold, a hand-over, a move of an
    /// agent's base or an update of a program stopped part way - and running the command again, once what it names is
    /// dealt with, finishes it.
    /// </summary>
    /// <remarks>
    /// Distinct from <see cref="Success"/> because a leg that never ran is not a leg that passed,
    /// and distinct from <see cref="CommandFailed"/> because nothing reported failure. A gate
    /// comparing runs needs to tell "the tests passed" from "the tests never ran", and a single
    /// zero for both is how a switched-off machine reads as a green build. An agent closed whose
    /// worktree's removal stopped part way is the same answer: its deletion is not done, and
    /// delete-agent run again finishes it without folding anything. So is an update of a program -
    /// DssHarness by update-tool, Claude Code by npm - not finished within its bound, or whose download
    /// was not reached: both updaters answer it with this one code (<see cref="ProgramUpdate.FailedExit"/>). So is a
    /// remote workflow's fetch not finished within its bound, and the workflow cache that could not be named, or whose own
    /// record does not read as it writes it (<see cref="Orchestration.Flow.WorkflowCache.FailedExit"/>):
    /// the definition was never wrong, its check is only not done. A file of the cache the disk would not give or write is
    /// <see cref="FileFailed"/>, as a file failure the harness met is wherever it is met. An agent's verb or a deletion stopped part way by a place the harness cannot look into is
    /// <see cref="Refused"/> instead, naming the place beside what it wrote (<see cref="KnownCauses.PartWay(Exception, int)"/>).
    /// </remarks>
    public const int Incomplete = 21;

    /// <summary>
    /// The harness itself failed unexpectedly. Distinct from every other code
    /// because it means the tool has a defect, not that the request was wrong.
    /// </summary>
    public const int InternalError = 70;

    /// <summary>
    /// The run was interrupted before it finished, so it reached no verdict, and a caller
    /// must not read this as a red one. A command stops having done nothing, except a
    /// deletion already past the point where it can be undone, which says what it left
    /// behind. The value follows the shell convention for an interrupted process.
    /// </summary>
    public const int Cancelled = 130;

    /// <summary>
    /// Every shared code with its explanation, read from the constants themselves - and the one shared code in 1-9,
    /// unmeasured, from its own (<see cref="Execution.LegExit.InputsMoved"/>) - so
    /// that <c>DssHarness help exit-codes</c> cannot drift away from the values commands
    /// actually return. The table in docs/architecture.md is maintained by hand and is
    /// not covered by this.
    /// </summary>
    public static IReadOnlyList<ExitCodeDescription> All { get; } = BuildDescriptions();

    /// <summary>
    /// Whether <paramref name="exitCode"/> refuses a whole run rather than describing one leg: a
    /// configuration, a command line or a policy, each the same fact for every leg, so the reader has
    /// one thing to change rather than one verdict per leg to read.
    /// </summary>
    /// <param name="exitCode">The code a refusal carries.</param>
    public static bool RefusesTheRun(int exitCode) => exitCode is ConfigInvalid or UsageError or Refused;

    /// <summary>
    /// Whether <paramref name="exitCode"/> says work failed as it was done: a program the harness ran reported failure
    /// (<see cref="CommandFailed"/>), or the harness could not do its own on this machine, a file it met failing, git not answering it or its memory running out (<see cref="FileFailed"/>) - never a
    /// refusal, a stop or a defect. The one rule of every reader that takes a failure to answer as an answer of its own -
    /// a deletion that could not check what a worktree holds, a look git or the disk could not give - so either
    /// is taken there alike, and keeps its code in the answer.
    /// </summary>
    /// <param name="exitCode">The code what was caught carries, as <see cref="HarnessException.ExitCode"/> reports it.</param>
    public static bool Failed(int exitCode) => exitCode is CommandFailed or FileFailed;

    /// <summary>What the one shared code in 1-9, unmeasured (<see cref="Execution.LegExit.InputsMoved"/>), means to every command.</summary>
    private const string UnmeasuredExplained = "Unmeasured: the machine could not give a command what it needed - a file of the tree or of a copy could not be read, written or removed, here or at a host, a program's output could not be read, or, in a leg or a step of a run, git did not answer or the system had no room to start a program - or the files a leg read moved while it ran (a leg's inputs-moved or unmeasured); it says nothing of the work: let the tree settle, or free or raise what the reason names - or restore the tree a watch was to be put on - then run again ('help verdicts').";

    /// <summary>Describes one shared exit code, or <see langword="null"/> if it is command specific.</summary>
    public static ExitCodeDescription? Describe(int exitCode)
        => All.FirstOrDefault(description => description.Code == exitCode);

    private static IReadOnlyList<ExitCodeDescription> BuildDescriptions()
    {
        var explanations = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [nameof(Success)] = "The command did what was asked.",
            [nameof(UsageError)] = "Arguments were missing, unknown, or mutually exclusive.",
            [nameof(NotInitialized)] = $"No harness configuration found; run '{ToolPackage.Command} init'.",
            [nameof(ConfigInvalid)] = "config.json is missing, unparseable, or failed validation.",
            [nameof(Refused)] = "A precondition refused the request (dirty tree, name taken, lock held).",
            [nameof(ToolMissing)] = "A required external tool is not installed, or could not be started.",
            [nameof(HostUnavailable)] = "A host could not be reached, DssHarness could not be brought to run there, a command run there never reported how it finished, or a request or an answer passed between it and this machine is in a shape the other end cannot read (the two ends are different builds); no verdict of the work is read from it. A DssHarness there that failed as a defect is 70, but where the leg it ran has its line: that leg keeps its verdict, the defect said on its line.",
            [nameof(FileFailed)] = "The harness could not do its work on this machine: a file it met itself failed (a full disk, a denied path, a pipe that closed, the system's abort of a call), said in its own words, git did not answer what the harness asked it for itself, or its own memory ran out; nothing asked about failed: free, allow or repair what it names, then run again.",
            [nameof(CommandFailed)] = "The wrapped command ran and reported failure - git or gh only where a commit, a push, a pull request or a workflow's fetch was the work asked for.",
            [nameof(Incomplete)] = "Ran with nothing failing, but a leg reached no verdict or left a set-up it brought up running, or a deletion, a fold, a hand-over, a move of an agent's base or an update of a program stopped part way (not finished within its bound, or its download not reached), or a remote workflow's fetch was not finished within its bound, or the workflow cache could not be named or a record of its own does not read as it writes it (a file of it the disk would not give or write is 16); it is not a pass, and running it again, once what it names is dealt with, finishes it. An agent's verb or a deletion stopped part way by a place the harness cannot look into is 13 instead, naming the place beside what it wrote.",
            [nameof(InternalError)] = "The harness itself failed unexpectedly; this is a defect in the tool.",
            [nameof(Cancelled)] = "The run was interrupted before it finished; what it had already done is still reported.",
        };

        return [.. typeof(HarnessExit)
            .GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(field => field.IsLiteral && field.FieldType == typeof(int))
            .Select(field => new ExitCodeDescription(
                (int)field.GetRawConstantValue()!,
                field.Name,
                explanations.TryGetValue(field.Name, out var text) ? text : string.Empty))
            .Append(new ExitCodeDescription(Execution.LegExit.InputsMoved, nameof(Execution.LegExit.InputsMoved), UnmeasuredExplained))
            .OrderBy(description => description.Code)];
    }
}

/// <summary>One documented exit code.</summary>
/// <param name="Code">The numeric value a command returns.</param>
/// <param name="Name">The constant's name.</param>
/// <param name="Explanation">What it means for the caller.</param>
public sealed record ExitCodeDescription(int Code, string Name, string Explanation);
