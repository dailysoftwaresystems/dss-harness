using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;

namespace DssHarness.Core.Platform;

/// <summary>
/// The system's ANSI code page (<see cref="IHostPlatform.AnsiCodePage"/>): the bytes a program taking a text through it
/// holds - a variable through the C runtime's narrow environment, a registry value through the registry's ANSI functions -
/// by the system's own conversion, and how the system reads bytes as UTF-8, as a program naming its files by UTF-8 text
/// reads them.
/// </summary>
public abstract class AnsiCodePage
{
    /// <summary>
    /// A code page that is UTF-8: every text held as its UTF-8 bytes, kept whole but where it holds a lone surrogate, and
    /// read back as it was. What a machine with no ANSI code page of its own stands for - off Windows, where a place is
    /// read as Windows reads it only by a test.
    /// </summary>
    public static AnsiCodePage Utf8 { get; } = new Utf8CodePage();

    /// <summary>
    /// The bytes <paramref name="text"/> is held as through this code page, by the system's own conversion - a character
    /// it lacks its best fit, else its default - and whether that kept every character: read back through the code page,
    /// the bytes are the text.
    /// </summary>
    /// <param name="text">The text.</param>
    public abstract AnsiBytes Held(string text);

    /// <summary>
    /// <paramref name="bytes"/> read as UTF-8 as the system reads them for a program naming its files by UTF-8 text: a
    /// sequence that is no UTF-8 read as the replacement character, as the system replaces it.
    /// </summary>
    /// <param name="bytes">The bytes.</param>
    public abstract string ReadAsUtf8(byte[] bytes);

    /// <summary>The code page that is UTF-8 (<see cref="Utf8"/>).</summary>
    private sealed class Utf8CodePage : AnsiCodePage
    {
        /// <inheritdoc/>
        public override AnsiBytes Held(string text)
        {
            var bytes = Encoding.UTF8.GetBytes(text);

            return new(bytes, string.Equals(Encoding.UTF8.GetString(bytes), text, StringComparison.Ordinal));
        }

        /// <inheritdoc/>
        public override string ReadAsUtf8(byte[] bytes) => Encoding.UTF8.GetString(bytes);
    }
}

/// <summary>A text as a program taking it through the system's ANSI code page holds it (<see cref="AnsiCodePage.Held"/>).</summary>
/// <param name="Bytes">The bytes it is held as.</param>
/// <param name="Kept">Whether the conversion kept every character: no best fit and no default stands in for one.</param>
public sealed record AnsiBytes(byte[] Bytes, bool Kept);

/// <summary>
/// Windows' ANSI code page, by the system's own conversions (<see cref="HostPlatform.AnsiCodePage"/>): to it as the C
/// runtime and the registry's ANSI functions convert, best fit and default as they use them, and from UTF-8 as a
/// program naming its files by UTF-8 text converts, a sequence that is no UTF-8 replaced.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class WindowsAnsiCodePage : AnsiCodePage
{
    /// <summary>The one instance: the system has one ANSI code page.</summary>
    public static WindowsAnsiCodePage Instance { get; } = new();

    /// <summary><c>CP_ACP</c>: the system's ANSI code page.</summary>
    private const uint Ansi = 0;

    /// <summary><c>CP_UTF8</c>.</summary>
    private const uint Utf8Page = 65001;

    private WindowsAnsiCodePage()
    {
    }

    /// <inheritdoc/>
    public override AnsiBytes Held(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        var bytes = ToBytes(text);

        return new(bytes, string.Equals(FromBytes(Ansi, bytes), text, StringComparison.Ordinal));
    }

    /// <inheritdoc/>
    public override string ReadAsUtf8(byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);

        return FromBytes(Utf8Page, bytes);
    }

    /// <summary><paramref name="text"/> converted to the ANSI code page as the system converts it with no flags.</summary>
    private static byte[] ToBytes(string text)
    {
        if (text.Length == 0)
        {
            return [];
        }

        var size = WideCharToMultiByte(Ansi, 0, text, text.Length, null, 0, IntPtr.Zero, IntPtr.Zero);
        var bytes = new byte[size];

        return WideCharToMultiByte(Ansi, 0, text, text.Length, bytes, size, IntPtr.Zero, IntPtr.Zero) == size
            ? bytes
            : throw new InvalidOperationException($"Windows did not convert a text of {text.Length} characters to its ANSI code page (error {Marshal.GetLastPInvokeError()}).");
    }

    /// <summary><paramref name="bytes"/> converted from <paramref name="codePage"/> as the system converts them with no flags.</summary>
    private static string FromBytes(uint codePage, byte[] bytes)
    {
        if (bytes.Length == 0)
        {
            return string.Empty;
        }

        var size = MultiByteToWideChar(codePage, 0, bytes, bytes.Length, null, 0);
        var text = new char[size];

        return MultiByteToWideChar(codePage, 0, bytes, bytes.Length, text, size) == size
            ? new string(text)
            : throw new InvalidOperationException($"Windows did not convert {bytes.Length} bytes from code page {codePage} (error {Marshal.GetLastPInvokeError()}).");
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int WideCharToMultiByte(uint codePage, uint flags, [MarshalAs(UnmanagedType.LPWStr)] string text, int length, byte[]? bytes, int size, IntPtr defaultChar, IntPtr usedDefaultChar);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int MultiByteToWideChar(uint codePage, uint flags, byte[] bytes, int length, [Out] char[]? text, int size);
}
