using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using DssHarness.Core.Text;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// The character sets a build says its sources are written in (<c>/source-charset:.1252</c>, <c>-finput-charset=SHIFT_JIS</c>): clang reads UTF-8 alone, so what it reads of such a unit is turned
/// into that first.
/// </summary>
internal static class ClangCharsets
{
    /// <summary>A code page by its number, as cl (<c>.932</c>) and iconv (<c>CP932</c>, <c>WINDOWS-1252</c>, <c>IBM850</c>) name one.</summary>
    private static readonly Regex Page = LinearRegex.Compile(@"^(\.|cp|windows-|ibm|ms)([0-9]{3,5})$", RegexOptions.IgnoreCase);

    /// <summary>A set of ISO 8859 as iconv may name it, with no hyphen after its first letters.</summary>
    private static readonly Regex Iso = LinearRegex.Compile("^iso_?8859-([0-9]{1,2})$", RegexOptions.IgnoreCase);

    /// <summary>The character set <paramref name="name"/> names, as cl or gcc is told it; null of one this tool does not know.</summary>
    internal static Encoding? Of(string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        try
        {
            return Page.Match(name) is { Success: true } page ? int.Parse(page.Groups[2].Value, CultureInfo.InvariantCulture) is var number && CodePagesEncodingProvider.Instance.GetEncoding(number) is { } paged ? paged : Encoding.GetEncoding(number)
                : (Iso.Match(name) is { Success: true } iso ? $"iso-8859-{iso.Groups[1].Value}" : name.Equals("SJIS", StringComparison.OrdinalIgnoreCase) ? "shift_jis" : name) is var known
                    && CodePagesEncodingProvider.Instance.GetEncoding(known) is { } named ? named : Encoding.GetEncoding(known);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>What <paramref name="bytes"/>, a file's, say in <paramref name="charset"/>; null where they say the same in UTF-8, or begin with the mark of a Unicode form, which is then what they are in.</summary>
    internal static string? Turned(byte[] bytes, Encoding charset)
        => Ascii.IsValid(bytes) || bytes is [0xEF, 0xBB, 0xBF, ..] or [0xFF, 0xFE, ..] or [0xFE, 0xFF, ..] ? null : charset.GetString(bytes);
}
