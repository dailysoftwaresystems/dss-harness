using System.Globalization;
using System.Text.Json.Nodes;
using DssHarness.Core.Platform;
using DssHarness.Core.Waiting;

namespace DssHarness.Core.Orchestration;

/// <summary>
/// The lock that keeps the engine's writes to a repository's main tree and a side-task's writes and legs apart: one at a
/// time, whichever of the two is writing.
/// </summary>
/// <remarks>
/// <para>
/// Every write the engine makes in the main tree - a fold, a deletion that folds, a refresh, a rebase, a commit step - and
/// every hand-over of its uncommitted state to an agent - a making's, once its worktree is made, and a seed's - takes it, from the measure its write is weighed by to its last write, and so does every write tool of a side-task's
/// agent, for the duration of the one write, and each leg of a side-task's leg tool call that works in the main tree,
/// once its machine admits it, for its work - never while it waits for its slot, so a wait in the machine's queue never
/// holds the folds back (<see cref="Runs.LegRunRequest.TreeHold"/>). A fold never weighs or writes a file a running
/// write or leg is part way through, and a side-task's write waits while a fold applies; a long leg holds the folds back
/// for as long as it runs, and each side waits out the other rather than refusing, for neither can tell how
/// long the other's work is, and both end. The engine's wait ends with the command's or the step's own stop, nothing
/// weighed or written; once held, its work is never interrupted. A holder that ended holding it - a process killed part
/// way - leaves the tree as it stopped, and the next holder takes the lock all the same (<see cref="MachineWideMutex.Wait(Mutex, TimeSpan)"/>).
/// </para>
/// <para>
/// It is a <see cref="MachineWideMutex"/> named for the tree's path, so two processes of this tool contend for it
/// however their terminals were opened. The engine's other main-tree serialisation - the run lock - is among harness
/// engines alone and is refused rather than waited for; a side-task takes no part in it, which is the gap this lock
/// fills. Case is folded, whatever the filesystem says: two spellings of one tree must share a lock, and on a
/// case-sensitive filesystem the cost of folding is only a moment of waiting between trees that are none of each other.
/// A hold is a thread's own, so the engine takes it once for the whole of one write and hands that hold on: a second
/// take on another thread of the same process would wait on the first forever.
/// </para>
/// </remarks>
public static class MainTreeWriteLock
{
    /// <summary>The mutex's kind, so no other subject shares a name with it.</summary>
    public const string Prefix = "main-tree";

    /// <summary>What the engine's side of the lock names the other holder, as the step's record says it.</summary>
    public const string WaitedOutOn = "a side-task's write or leg, or another command's or step's work in it";

    /// <summary>What a side-task's side of the lock names the other holder, as its chat says it.</summary>
    public const string WaitedOutOnFromSideTask = "a run writing the main tree";

    /// <summary>The member of a step's output that says what its wait for the lock was.</summary>
    public const string WaitedMember = "waited";

    /// <summary>
    /// The rule a side-task's write or leg is refused by where the lock could not be taken for it (<see cref="Refusal"/>),
    /// on every client.
    /// </summary>
    public const string Rule = "the main tree's lock";

    /// <summary>
    /// What a side-task's write or leg is refused with where the lock could not be taken for it - the mutex not
    /// opened, as <see cref="MachineWideMutex.Open(string, string)"/> refuses: the lock's own words, so the agent reads
    /// why and its run goes on.
    /// </summary>
    /// <param name="fault">Why the lock could not be taken.</param>
    public static Agents.Policy.AgentPolicyAnswer.Denied Refusal(Exception fault)
    {
        ArgumentNullException.ThrowIfNull(fault);

        return new(
            Rule,
            Agents.Policy.AgentPolicySource.Builtin,
            $"the main tree's lock, which a side-task's write or leg holds for its duration, could not be taken: {fault.Message.TrimEnd('.')}");
    }

    /// <summary>One mutex per main tree, however its path is spelled.</summary>
    public static string NameFor(string mainCheckoutRoot)
        => MachineWideMutex.NameFor(Prefix, [mainCheckoutRoot], ignoreCase: true);

    /// <summary>
    /// Takes the tree's lock for one write or leg, waiting as long as <paramref name="cancellationToken"/> leaves it: a
    /// side-task's leg can run long, and the engine's fold waits it out, as the engine's fold can.
    /// </summary>
    /// <param name="mainCheckoutRoot">The tree the lock is named for.</param>
    /// <param name="cancellationToken">Ends the wait where the lock was not taken.</param>
    /// <returns>
    /// The hold, which says how long it waited; disposed, the write or leg is alone in the tree. Null where the
    /// token ended the wait: nothing else ends it.
    /// </returns>
    /// <exception cref="Results.HarnessException">The mutex could not be opened, as <see cref="MachineWideMutex.Open(string, string)"/> says.</exception>
    public static Task<MachineWideHold?> HoldAsync(string mainCheckoutRoot, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(mainCheckoutRoot);

        return ToldAsync(mainCheckoutRoot, WaitedOutOnFromSideTask, cancellationToken);
    }

    /// <summary>
    /// Takes the tree's lock, a wait for it told as it begins and every so often while it lasts (<see cref="Waits"/>), naming
    /// what holds it by its kind: the mutex says no more of its holder, and a write that waits under it for a file another
    /// program holds holds every other back until that program lets go or the holder is stopped.
    /// </summary>
    /// <param name="mainCheckoutRoot">The tree the lock is named for.</param>
    /// <param name="holder">What holds it, as the line names it.</param>
    /// <param name="cancellationToken">Ends the wait where the lock was not taken.</param>
    private static async Task<MachineWideHold?> ToldAsync(string mainCheckoutRoot, string holder, CancellationToken cancellationToken)
    {
        var name = NameFor(mainCheckoutRoot);
        var subject = $"the main tree '{mainCheckoutRoot}'";

        if (!cancellationToken.IsCancellationRequested && MachineWideMutex.TryHold(name, subject) is { } free)
        {
            return free;
        }

        var watch = new WaitWatch($"{subject}, held by {holder}", Waits.Told, Bound: null, TimeProvider.System);

        if (!cancellationToken.IsCancellationRequested)
        {
            watch.Tell(new WaitTold(watch.Subject, TimeSpan.Zero, Holder: null, Progress: null));
        }

        return (await Waits.ForAsync(stop => MachineWideMutex.HoldAsync(name, subject, System.Threading.Timeout.InfiniteTimeSpan, stop), watch, cancellationToken).ConfigureAwait(false)).Value;
    }

    /// <summary>
    /// Takes the tree's lock for the engine's work - a fold, a commit, the making or the taking away of a copy of a commit -
    /// waiting as long as <paramref name="cancellationToken"/>, the command's or the step's own stop, leaves it, and ending
    /// with that stop where it ends the wait: nothing weighed, written or taken away. Once held, the work it guards is never
    /// interrupted by it. The one owner of the engine's wait, so no wait of the engine's outlasts its stop.
    /// </summary>
    /// <param name="mainCheckoutRoot">The tree the lock is named for.</param>
    /// <param name="cancellationToken">The command's or the step's stop, which ends the wait where the lock was not taken.</param>
    /// <returns>The hold, which says how long it waited; disposed, the engine's work is alone in the tree.</returns>
    /// <exception cref="OperationCanceledException">The stop ended the wait.</exception>
    /// <exception cref="Results.HarnessException">The mutex could not be opened, as <see cref="MachineWideMutex.Open(string, string)"/> says.</exception>
    public static async Task<MachineWideHold> TakeAsync(string mainCheckoutRoot, CancellationToken cancellationToken)
        => await ToldAsync(mainCheckoutRoot, WaitedOutOn, cancellationToken).ConfigureAwait(false) ?? throw new OperationCanceledException(cancellationToken);

    /// <summary>
    /// Takes the tree's lock where nobody holds it, for work the engine would rather leave undone than wait with: the taking away of a copy that another run of it, or the
    /// run's deletion, takes away as well.
    /// </summary>
    /// <param name="mainCheckoutRoot">The tree the lock is named for.</param>
    /// <returns>The hold; null at once where another holds it.</returns>
    /// <exception cref="Results.HarnessException">The mutex could not be opened, as <see cref="MachineWideMutex.Open(string, string)"/> says.</exception>
    public static MachineWideHold? TakeIfFree(string mainCheckoutRoot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(mainCheckoutRoot);

        return MachineWideMutex.TryHold(NameFor(mainCheckoutRoot), $"the main tree '{mainCheckoutRoot}'");
    }

    /// <summary>
    /// What a side-task's chat says of its write's or leg's wait for the lock, where it waited - the one form of it on
    /// every client: the seconds to a tenth, in the invariant culture, or "a moment" for a wait shorter than a tenth would
    /// show; null where it did not wait.
    /// </summary>
    /// <param name="waited">How long the take waited; zero where nobody held the lock.</param>
    public static string? WaitedNotice(TimeSpan waited)
    {
        if (waited <= TimeSpan.Zero)
        {
            return null;
        }

        var seconds = Math.Round(waited.TotalSeconds, 1);
        var said = seconds == 0 ? "a moment" : string.Create(CultureInfo.InvariantCulture, $"{seconds:0.#} s");

        return $"waited {said} for {WaitedOutOnFromSideTask} to end";
    }

    /// <summary>
    /// What a step's output says of its wait for the lock, where it waited: the seconds, and what it waited out - the
    /// one form of it, whichever step waited. The output it is given gains the member alone; with none given, one is
    /// made for it. Nothing is said where it did not wait.
    /// </summary>
    /// <param name="waited">How long the step waited; zero where it did not.</param>
    /// <param name="output">The output the step built; null where it built none.</param>
    /// <returns>The output with the wait said; <paramref name="output"/> as it was where the step did not wait.</returns>
    public static JsonObject? WaitedFor(TimeSpan waited, JsonObject? output)
    {
        if (waited <= TimeSpan.Zero)
        {
            return output;
        }

        (output ??= new JsonObject())[WaitedMember] = new JsonObject
        {
            ["seconds"] = Math.Round(waited.TotalSeconds, 1),
            ["for"] = WaitedOutOn,
        };

        return output;
    }
}
