using DssHarness.Core.Execution;
using DssHarness.Core.Runs;

namespace DssHarness.Core.Codebase;

/// <summary>
/// How what a resolver starts that is heavy - it makes something of a project's that takes much of the machine - is let run, and what is said of it while a person waits. It asks for one of the machine's process slots as a program whose run waits for none does
/// (<see cref="UnansweredSlots.FreeSlotAsync"/>), the one owner of that: a graph is held while its files are bound, so a wait here for a slot, whose holder may wait for that graph, would end for neither.
/// </summary>
/// <param name="admit">Asks the machine to take a unit of the work of the tree at a path.</param>
/// <param name="say">Says a line.</param>
public sealed class CodeGraphHeavyWork(Func<string, UnitAdmission, CancellationToken, Task<Admission?>> admit, Action<string> say)
{
    /// <summary>What runs where nothing admits: each piece of work as if a slot were free, and nothing said.</summary>
    public static CodeGraphHeavyWork Unheld { get; } = new((_, _, _) => Task.FromResult<Admission?>(null), _ => { });

    /// <summary>Says <paramref name="line"/>, a sentence with no full stop, where a person waits.</summary>
    internal void Say(string line) => say(line);

    /// <summary>The slot, held until it is let go of, where one is free now, or none where this process runs in one already; or why there is none, where the work goes on without.</summary>
    /// <param name="tree">The root of the tree it is for.</param>
    /// <param name="unit">What the work is called among the machine's.</param>
    /// <param name="why">Why it is heavy.</param>
    /// <param name="cancellationToken">Stops the ask.</param>
    internal async Task<(IDisposable? Slot, string? Without)> TakeAsync(string tree, string unit, string why, CancellationToken cancellationToken)
    {
        string? without = null;
        var slot = await new UnansweredSlots((asked, token) => admit(tree, asked, token)).FreeSlotAsync(unit, why, said => without = said, cancellationToken).ConfigureAwait(false);

        if (cancellationToken.IsCancellationRequested)
        {
            slot?.Dispose();
            cancellationToken.ThrowIfCancellationRequested();
        }

        return (slot, without);
    }
}
