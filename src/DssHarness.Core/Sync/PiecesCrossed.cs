using DssHarness.Core.FileSystem;
using DssHarness.Core.Output;

namespace DssHarness.Core.Sync;

/// <summary>
/// Says how much of a file, or of a pack of history, has crossed while a person waits for it: where it goes on from what an earlier
/// carrying left, at once, and then every <see cref="Every"/>. What crosses in less is said by its end alone.
/// </summary>
/// <param name="output">Where it is said.</param>
/// <param name="clock">Tells the time between two.</param>
/// <param name="command">The command it is said for.</param>
/// <param name="said">What crosses and where, as each line begins: <c>ssh mac: big.bin</c>.</param>
internal sealed class PiecesCrossed(IHarnessOutput output, TimeProvider clock, string command, string said)
{
    /// <summary>How long nothing is said while pieces cross.</summary>
    public static readonly TimeSpan Every = TimeSpan.FromSeconds(30);

    private long _said = clock.GetTimestamp();

    /// <summary>The carrying goes on after the first <paramref name="held"/> bytes, which are there already.</summary>
    public void GoesOnFrom(long held, long whole)
        => output.Info(command, $"{said}: {DiskSpace.Size(held)} of {DiskSpace.Size(whole)} are there from before, each piece as it was sent, and it goes on from them");

    /// <summary><paramref name="crossed"/> bytes of <paramref name="whole"/> are there now.</summary>
    public void Crossed(long crossed, long whole)
    {
        if (crossed >= whole || clock.GetElapsedTime(_said) < Every)
        {
            return;
        }

        _said = clock.GetTimestamp();
        output.Info(command, $"{said}: {DiskSpace.Size(crossed)} of {DiskSpace.Size(whole)} crossed");
    }
}
