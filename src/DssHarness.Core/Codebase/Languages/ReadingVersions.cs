namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// The version (<see cref="ICodeGraphExtractor.Version"/>) of an implementation that reads code by other implementations'
/// readings and carries what each makes in its own extracts - Razor's views' C# by C#'s, a page's or a component's scripts
/// and styles by JavaScript's, TypeScript's and CSS's: its own reading's version and each of those readings', summed. Each
/// is only ever raised, so a raise of any raises the sum, and along one line of history no sum meets one an older set of
/// readings made: an extract a reading since raised made is read again as one of an older version, never kept as current.
/// The one owner of that rule; each reading's version is its implementation's own (<c>CSharpExtractor.Current</c>,
/// <see cref="JavaScriptExtractor.Current"/>, <see cref="TypeScriptExtractor.Current"/>, <see cref="CssExtractor.Current"/>).
/// </summary>
internal static class ReadingVersions
{
    /// <summary>The version of an implementation whose own reading is of version <paramref name="own"/> and which reads by the readings of the versions <paramref name="readings"/>: their sum.</summary>
    /// <param name="own">The version of its own reading, positive.</param>
    /// <param name="readings">The version of each other implementation's reading it reads code by, each positive.</param>
    public static int Holding(int own, params ReadOnlySpan<int> readings)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(own);
        var version = own;

        foreach (var reading in readings)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(reading);
            version += reading;
        }

        return version;
    }
}
