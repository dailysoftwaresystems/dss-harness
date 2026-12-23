using DssHarness.Core.Platform;

namespace DssHarness.Core.Agents.Isolation;

/// <summary>
/// How GnuPG on Windows reads a place value - <c>GNUPGHOME</c>, which it reads through the C runtime's narrow environment
/// (homedir.c, <c>default_homedir</c>: <c>dir = getenv ("GNUPGHOME");</c>), and the registry value <c>HomeDir</c>, which
/// it reads through the registry's ANSI functions (<c>read_w32_registry_string</c>, libgpg-error's w32-reg.c): the one
/// owner of it (<see cref="UserCredentials.GnuPGReadsOnWindows"/>). Both reach it as bytes in the system's ANSI code page;
/// it fixes those bytes up as homedir.c does (<see cref="FixedUp"/>) and opens the files they name as UTF-8 text
/// (libgpg-error's <c>_gpgrt_fname_to_wchar</c>, every name through <c>MultiByteToWideChar (CP_UTF8, 0, ...)</c>), so the
/// place it opens is the value taken through that code page, fixed up and read back as UTF-8 - another place than the
/// one spelt wherever the code page is not UTF-8 and the value is not ASCII, and a whole one for a drive's letter and
/// colon with no separator after them, <c>C:x</c>, which a reader taking the value as it is spelt reads from the drive's
/// current directory. Where the code page cannot hold the value - a best fit or its default stands in for a character -
/// no reader can tell the place.
/// </summary>
public static class GnuPGOnWindows
{
    /// <summary>
    /// The place GnuPG on Windows opens for <paramref name="value"/>, a value of <c>GNUPGHOME</c> or of <c>HomeDir</c>:
    /// held through <paramref name="codePage"/> as a C string - up to its first NUL - a registry value's trailing
    /// backslashes stripped, fixed up as homedir.c does, and read back as UTF-8; null where the code page cannot hold it.
    /// </summary>
    /// <param name="value">The value, as this process reads it.</param>
    /// <param name="registry">Whether it is a registry value's, <c>HomeDir</c>; else a variable's, <c>GNUPGHOME</c>.</param>
    /// <param name="codePage">The system's ANSI code page (<see cref="IHostPlatform.AnsiCodePage"/>).</param>
    public static string? Read(string value, bool registry, AnsiCodePage codePage)
    {
        ArgumentNullException.ThrowIfNull(value);
        ArgumentNullException.ThrowIfNull(codePage);

        var held = codePage.Held(value);

        if (!held.Kept)
        {
            return null;
        }

        var bytes = held.Bytes.AsSpan();
        var end = bytes.IndexOf((byte)0);
        byte[] dir = [.. end < 0 ? bytes : bytes[..end]];

        return codePage.ReadAsUtf8(FixedUp(registry ? Stripped(dir) : dir));
    }

    /// <summary>
    /// A registry value's bytes with its trailing backslashes stripped, its first byte kept, as homedir.c's
    /// <c>default_homedir</c> strips them before anything else reads them: <c>while (p &gt; tmp &amp;&amp; *p == '\\')</c>.
    /// </summary>
    /// <param name="value">The value's bytes.</param>
    private static byte[] Stripped(byte[] value)
    {
        var end = value.Length;

        while (end - 1 > 0 && value[end - 1] == Backslash)
        {
            end--;
        }

        return value[..end];
    }

    /// <summary>
    /// <paramref name="dir"/> as homedir.c's <c>copy_dir_with_fixup</c> leaves it on Windows, byte for byte: a drive's
    /// letter and colon with no separator after them given a backslash -
    /// <c>if (newdir[0] &amp;&amp; newdir[1] == ':' &amp;&amp; !(newdir[2] == '/' || newdir[2] == '\\'))</c> - and its
    /// trailing separators stripped past it; else its trailing separators stripped but where one follows a colon
    /// (<c>c:/</c> kept); then, unless it begins with two backslashes and no third (a share's), every run of backslashes
    /// folded into one (<c>else if (strstr (s, "\\\\"))</c>).
    /// </summary>
    /// <param name="dir">The bytes, a C string's: no NUL among them.</param>
    internal static byte[] FixedUp(byte[] dir)
    {
        ArgumentNullException.ThrowIfNull(dir);

        if (dir.Length == 0)
        {
            return dir;
        }

        var result = dir;

        if (dir.Length >= 2 && dir[1] == Colon && !(dir.Length > 2 && IsSeparator(dir[2])))
        {
            // Drive letter with missing leading slash: the drive, a backslash, the rest; trailing separators stripped
            // past the backslash.
            byte[] given = [dir[0], dir[1], Backslash, .. dir.AsSpan(2)];
            var end = given.Length;

            while (end - 1 > 2 && IsSeparator(given[end - 1]))
            {
                end--;
            }

            result = given[..end];
        }
        else if (IsSeparator(dir[^1]))
        {
            // Trailing separators stripped, but one after a colon: "c:/" is kept.
            var end = dir.Length;

            while (end - 1 > 0 && IsSeparator(dir[end - 1]) && end - 2 > 0 && dir[end - 2] != Colon)
            {
                end--;
            }

            result = dir[..end];
        }

        // Every run of backslashes folded into one, unless the value begins as a share - two backslashes and no third,
        // \\server or \\?\ - which is left as it is, folded nowhere: homedir.c's first branch, empty, before the folding
        // loop of its else.
        if (At(result, 0) == Backslash && At(result, 1) == Backslash && At(result, 2) != Backslash)
        {
            return result;
        }

        var folded = new List<byte>(result.Length);

        foreach (var each in result)
        {
            if (each != Backslash || folded.Count == 0 || folded[^1] != Backslash)
            {
                folded.Add(each);
            }
        }

        return [.. folded];
    }

    /// <summary>The backslash.</summary>
    private const byte Backslash = (byte)'\\';

    /// <summary>The colon after a drive's letter.</summary>
    private const byte Colon = (byte)':';

    /// <summary>Whether <paramref name="each"/> is a separator homedir.c strips: a slash or a backslash.</summary>
    private static bool IsSeparator(byte each) => each is (byte)'/' or Backslash;

    /// <summary>The byte of <paramref name="text"/> at <paramref name="index"/>, the NUL that ends a C string past its end.</summary>
    private static byte At(byte[] text, int index) => index < text.Length ? text[index] : (byte)0;
}
