using DssHarness.Core.FileSystem;

namespace DssHarness.Core.Waiting;

/// <summary>
/// Says, for a wait that looks again at a cadence of its own, each file another program holds that keeps a look from reading:
/// once as it is first met, once more each time <see cref="Waits.SaidEvery"/> has passed while the same file is held, and anew
/// for another - as <see cref="Waits.WhileHeldAsync"/> tells a holder. It waits for nothing itself, and bounds nothing.
/// </summary>
/// <param name="watch">What the wait is told as, and the clock it is measured on.</param>
internal sealed class HoldsSaid(WaitWatch watch)
{
    private readonly long _started = watch.Clock.GetTimestamp();
    private string? _told;
    private long _saidAt;

    /// <summary>Takes what a look met: the file that kept it from reading, said where it is due, or null where it read all it asked.</summary>
    /// <param name="held">The file another program holds; null where none kept the look from reading.</param>
    public void Looked(FileHeld? held)
    {
        if (held is null)
        {
            _told = null;
            return;
        }

        var now = watch.Clock.GetTimestamp();

        if (string.Equals(_told, held.Path, StringComparison.Ordinal) && watch.Clock.GetElapsedTime(_saidAt, now) < Waits.SaidEvery)
        {
            return;
        }

        watch.Tell(new WaitTold(watch.Subject, watch.Clock.GetElapsedTime(_started, now), held.Holder, null));
        (_told, _saidAt) = (held.Path, now);
    }
}
