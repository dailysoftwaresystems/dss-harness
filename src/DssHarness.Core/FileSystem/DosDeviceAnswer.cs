namespace DssHarness.Core.FileSystem;

/// <summary>
/// What <c>QueryDosDeviceW</c> stores for a device it is asked of, read as its documentation lays the buffer out: one or
/// more strings, each ended by a null, the last followed by one null more - all of them counted in the number the call
/// answers with - of which the first is the device's current mapping and each other a prior mapping no one deleted. The one
/// reader of that answer, which a test reads on every system.
/// </summary>
internal static class DosDeviceAnswer
{
    /// <summary>
    /// The current mapping <paramref name="stored"/> says: its first string, up to the null that ends it. Null where it says
    /// none - an empty first string, or no null at all, which is not the answer's shape.
    /// </summary>
    /// <param name="stored">What the call stored, as many characters as it answered it stored.</param>
    public static string? Mapping(ReadOnlySpan<char> stored)
    {
        var end = stored.IndexOf('\0');

        return end > 0 ? new string(stored[..end]) : null;
    }
}
