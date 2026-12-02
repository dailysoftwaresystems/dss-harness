using System.Text;
using DssHarness.Core.Codebase.Languages.Scanning;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// The text a scanned file's code gives where the code is strings alone - a test's title, a tag - as an extract keeps a
/// literal's: its line endings one newline, whatever the file's are, and whole UTF-16.
/// </summary>
internal static class WrittenStrings
{
    /// <summary>
    /// The text the tokens from <paramref name="start"/> to <paramref name="end"/> are: one string, or several side by side
    /// where the language joins them, none of which holds code; <see langword="null"/> where code makes it, or there are none.
    /// </summary>
    /// <param name="scan">The text.</param>
    /// <param name="start">The index of the first token.</param>
    /// <param name="end">The index past the last.</param>
    public static string? Of(ScannedText scan, int start, int end)
    {
        StringBuilder? written = null;

        foreach (var at in scan.Code(start, end))
        {
            if (scan.Value(at) is not { } value)
            {
                return null;
            }

            (written ??= new StringBuilder()).Append(value);
        }

        return written is null ? null : Kept(written.ToString());
    }

    /// <summary><paramref name="value"/> as an extract keeps it.</summary>
    /// <param name="value">A text the file's code or its comments give.</param>
    public static string Kept(string value) => ExtractText.Whole(value.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n'));
}
