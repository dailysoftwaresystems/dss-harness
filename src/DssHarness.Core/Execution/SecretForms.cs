using System.Security;
using System.Text;
using System.Text.Encodings.Web;
using DssHarness.Core.Text;

namespace DssHarness.Core.Execution;

/// <summary>
/// The texts a secret stands as once something wrote it: itself, and as each encoding this tool, a program it runs or an answer it reads writes a text
/// in escapes it. The one owner of them, which every mask holds beside the secret (<see cref="Runners.ActionValues"/>): a text already written - a
/// record's JSON, a call's input, an address, a command line - is masked of the secret as it stands there, and still reads as what it is.
/// </summary>
internal static class SecretForms
{
    /// <summary>
    /// Every form of <paramref name="secret"/>, itself first, each once: escaped for an address, a <c>/</c> kept too as Python
    /// does, and in small hex; in JSON, as .NET writes it - a <c>+</c>, a quote and
    /// every letter past ASCII by its number -, as most write it - a quote, a backslash and a line's end alone -, as Go does - <c>&amp;</c>, <c>&lt;</c>
    /// and <c>&gt;</c> by their numbers too, and no <c>+</c> -, as Python does - every letter past ASCII by its number, in small hex - and as PHP does, a
    /// <c>/</c> escaped too; in XML; inside a word quoted for a POSIX shell; and in Base64, wherever the secret stands in what was written so
    /// (<see cref="InBase64"/>).
    /// </summary>
    /// <param name="secret">The secret.</param>
    public static IReadOnlyList<string> Of(string secret)
    {
        ArgumentNullException.ThrowIfNull(secret);

        var address = Uri.EscapeDataString(secret);

        string[] forms =
        [
            secret,
            address,
            address.Replace("%2F", "/", StringComparison.Ordinal),
            InSmallHex(address),
            JavaScriptEncoder.Default.Encode(secret),
            JavaScriptEncoder.UnsafeRelaxedJsonEscaping.Encode(secret),
            InJson(secret, letter => letter is '&' or '<' or '>' or '\u2028' or '\u2029'),
            InJson(secret, letter => letter > '~'),
            InJson(secret, letter => letter > '\u007F').Replace("/", "\\/", StringComparison.Ordinal),
            secret.Replace("/", "\\/", StringComparison.Ordinal),
            SecurityElement.Escape(secret),
            PosixQuoting.Quoted(secret)[1..^1],
            .. InBase64(secret),
        ];

        return [.. forms.Distinct(StringComparer.Ordinal)];
    }

    /// <summary>
    /// <paramref name="secret"/> inside a text of JSON, as an encoder writes it that gives a letter's number in small hex: a quote, a backslash and what
    /// has a short escape of its own by that, every other control letter by its number, and each letter <paramref name="numbered"/> names by its number too.
    /// </summary>
    private static string InJson(string secret, Func<char, bool> numbered)
        => string.Concat(secret.Select(letter => letter switch
        {
            '"' => "\\\"",
            '\\' => "\\\\",
            '\b' => "\\b",
            '\f' => "\\f",
            '\n' => "\\n",
            '\r' => "\\r",
            '\t' => "\\t",
            _ when letter < ' ' || numbered(letter) => $"\\u{(int)letter:x4}",
            _ => letter.ToString(),
        }));

    /// <summary>
    /// What <paramref name="secret"/>'s UTF-8 bytes stand as in a longer text written in Base64, as <c>user:secret</c> is in an <c>Authorization: Basic</c>
    /// header, and each once more in the alphabet of an address, as a token is: three texts, for a letter of Base64 holds six bits, so what they are hangs on where in a group of three bytes the secret begins. Each
    /// holds the letters the secret alone decides; one at either end that its neighbour has a part in, which gives four bits of the secret at most, is
    /// no part of it. A secret of fewer than four bytes has none: a text of three letters stands in many a word, which would be masked for nothing.
    /// </summary>
    private static IEnumerable<string> InBase64(string secret)
    {
        var bytes = Encoding.UTF8.GetBytes(secret);

        if (bytes.Length < 4)
        {
            return [];
        }

        return Enumerable.Range(0, 3).Select(before =>
        {
            var held = before + bytes.Length;

            // The bits before the secret's first are 8 for each byte ahead of it: the letters they reach into are not its own.
            return Convert.ToBase64String([.. new byte[before], .. bytes])[((before * 8 + 5) / 6)..(held * 8 / 6)];
        }).SelectMany(text => new[] { text, text.Replace('+', '-').Replace('/', '_') });
    }

    /// <summary>
    /// <paramref name="address"/> with the two letters after each <c>%</c> small: every <c>%</c> of an escaped text begins an escape, for one of the
    /// secret's own is escaped too.
    /// </summary>
    private static string InSmallHex(string address)
    {
        var letters = address.ToCharArray();

        for (var at = 0; at < letters.Length; at++)
        {
            if (letters[at] == '%')
            {
                letters[at + 1] = char.ToLowerInvariant(letters[at + 1]);
                letters[at + 2] = char.ToLowerInvariant(letters[at + 2]);
                at += 2;
            }
        }

        return new string(letters);
    }
}
