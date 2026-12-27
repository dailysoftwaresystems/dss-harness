using System.Security;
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
    /// every letter past ASCII by its number -, as most write it - a quote, a backslash and a line's end alone -, and as PHP does, a <c>/</c> too; in
    /// XML; and inside a word quoted for a POSIX shell.
    /// </summary>
    /// <param name="secret">The secret.</param>
    public static IReadOnlyList<string> Of(string secret)
    {
        ArgumentNullException.ThrowIfNull(secret);

        var address = Uri.EscapeDataString(secret);

        return
        [
            .. new[]
            {
                secret,
                address,
                address.Replace("%2F", "/", StringComparison.Ordinal),
                InSmallHex(address),
                JavaScriptEncoder.Default.Encode(secret),
                JavaScriptEncoder.UnsafeRelaxedJsonEscaping.Encode(secret),
                secret.Replace("/", "\\/", StringComparison.Ordinal),
                SecurityElement.Escape(secret),
                PosixQuoting.Quoted(secret)[1..^1],
            }.Distinct(StringComparer.Ordinal),
        ];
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
