using DssHarness.Core.Codebase.Lexing;

namespace DssHarness.Core.Codebase.Languages.Scanning;

/// <summary>
/// Whether code gives a name it writes a value, and how, by the signs around it: told by the text the signs spell together,
/// however the language's lexer cuts them into tokens.
/// </summary>
internal static class ScanGiven
{
    /// <summary>The signs that give a value from the one there was, the longer before one it begins with.</summary>
    private static readonly string[] Compounds = [">>>=", "**=", "??=", "&&=", "||=", "<<=", ">>=", "//=", "~/=", "++", "--", "+=", "-=", "*=", "/=", "%=", "&=", "|=", "^=", ".=", "@="];

    /// <summary>The most tokens a sign of <see cref="Compounds"/> is cut into.</summary>
    private const int Longest = 4;

    /// <summary>
    /// How what stands before <paramref name="past"/> - a name with the members and the elements it is given by - is given a
    /// value there: whatever it had (<see langword="true"/>), from what it had (<see langword="false"/>), or not at all.
    /// </summary>
    /// <param name="scan">The text.</param>
    /// <param name="past">The token after it.</param>
    public static bool? After(ScannedText scan, int past)
    {
        var sign = From(scan, past);

        return sign.StartsWith(":=", StringComparison.Ordinal) ? true
            : sign.StartsWith('=') ? sign is ['=', '=' or '>', ..] ? null : true
            : Compounds.Any(compound => sign.StartsWith(compound, StringComparison.Ordinal)) ? false : null;
    }

    /// <summary>Where a <c>++</c> or a <c>--</c> written before the name at <paramref name="at"/> begins; -1 where none is.</summary>
    /// <param name="scan">The text.</param>
    /// <param name="at">The name.</param>
    public static int Before(ScannedText scan, int at)
    {
        var last = scan.Previous(at);

        return last < 0 || scan[last].End != scan[at].Start ? -1
            : scan.Is(last, "++") || scan.Is(last, "--") ? last
            : last > 0 && (scan.Is(last, "+") || scan.Is(last, "-")) && scan.Is(last - 1, scan.Text(last)) && scan[last - 1].End == scan[last].Start ? last - 1
            : -1;
    }

    /// <summary>The text of the signs from <paramref name="at"/> on that stand one against another.</summary>
    private static string From(ScannedText scan, int at)
    {
        var sign = string.Empty;

        for (var index = at; index >= 0 && index < scan.Count && index - at < Longest && scan[index].Kind == ScanTokenKind.Punctuation && (index == at || scan[index - 1].End == scan[index].Start); index++)
        {
            sign += scan.Text(index);
        }

        return sign;
    }
}
