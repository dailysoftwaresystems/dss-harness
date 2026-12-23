using DssHarness.Core.FileSystem;
using DssHarness.Core.Results;

namespace DssHarness.Tests;

/// <summary>What a failure of a file call is read as by the number the system gave it (<see cref="FileHolds"/>).</summary>
public sealed class FileHoldsTests
{
    /// <summary>
    /// A write there was no room for - the disk full, or this user's share of it - is told from every other failure, by the
    /// system's number alone, as it was raised and as an answer says it in words of its own; the same words without the number,
    /// a denial, and another open's hold are no want of room. Red where one of the numbers goes unread, where what carries the
    /// failure is not read through, or where any file failure is taken for one.
    /// </summary>
    [Fact]
    public void AWriteThereWasNoRoomFor_IsToldFromEveryOtherFailure()
    {
        int[] numbers = OperatingSystem.IsWindows()
            ? [unchecked((int)0x80070027), FullDisks.Number, unchecked((int)0x8007050F)]
            : [FullDisks.Number, OperatingSystem.IsMacOS() ? 69 : 122];

        Assert.All(numbers, number =>
        {
            var met = new IOException("what the system said", number);

            Assert.True(FileHolds.NoRoom(met));
            Assert.True(FileHolds.NoRoom(KnownCauses.InAFileEveryRunDecidesBy(met, why => $"The run lock could not be written: {why}")));
        });
        Assert.False(FileHolds.NoRoom(new IOException(FullDisks.Why)));
        Assert.False(FileHolds.NoRoom(HeldRefusals.Of(FullDisks.Why)));
        Assert.False(FileHolds.NoRoom(new UnauthorizedAccessException(FullDisks.Why)));
        Assert.False(FileHolds.NoRoom(new HarnessException(HarnessExit.FileFailed, FullDisks.Why)));
    }
}
