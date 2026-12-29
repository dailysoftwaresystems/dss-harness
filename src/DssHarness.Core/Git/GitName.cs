using System.Buffers;
using System.Text;
using System.Text.Unicode;
using DssHarness.Core.Results;

namespace DssHarness.Core.Git;

/// <summary>A name git holds - a path, from the repository's root - as git listed it.</summary>
/// <param name="Text">
/// The name as text: exactly the name, where it is UTF-8. git holds a name as bytes and nothing makes
/// them UTF-8, so a byte that begins no UTF-8 character is read as U+FFFD, as .NET reads the same name
/// from a directory: a character nothing takes for a separator, so a root or a pattern matched against
/// the text finds the name where it lies. Such a text names no file.
/// </param>
/// <param name="IsUtf8">
/// Whether the name is UTF-8 throughout, so that <paramref name="Text"/> is the name itself: one a
/// file can be opened by, and git asked about.
/// </param>
public sealed record GitName(string Text, bool IsUtf8)
{
    /// <summary>
    /// The name for a person, as git's quoting writes it: a byte that begins no UTF-8 character as its
    /// octal escape (<c>\351</c>), and a backslash doubled, so no escape reads two ways. The text itself
    /// where the name is UTF-8.
    /// </summary>
    /// <remarks>
    /// For saying which file is meant, never for matching: read as a path, the escape's backslash is a
    /// separator, and it moved a name into a root or an exclusion it is not in.
    /// </remarks>
    public string Quoted { get; init; } = Text;

    /// <summary>
    /// The paths <paramref name="names"/> name, as a set to ask of a path: a name that is not UTF-8 names no file this tool
    /// can ask about, and is not in it.
    /// </summary>
    /// <param name="names">The names, as git listed them.</param>
    public static IReadOnlySet<string> PathsOf(IEnumerable<GitName> names)
        => names.Where(name => name.IsUtf8).Select(name => name.Text).ToHashSet(StringComparer.Ordinal);

    /// <summary>The bytes git holds the name in.</summary>
    internal byte[] ToBytes() => IsUtf8 ? Encoding.UTF8.GetBytes(Text) : Unquoted(Encoding.UTF8.GetBytes($"\"{Quoted.Replace("\"", "\\\"", StringComparison.Ordinal)}\""), out _)!;

    /// <summary>The name whose bytes <paramref name="bytes"/> carries, one to a character.</summary>
    /// <param name="bytes">What git printed for the name, read as Latin-1.</param>
    internal static GitName FromBytes(string bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);

        var raw = Encoding.Latin1.GetBytes(bytes);
        var text = Encoding.UTF8.GetString(raw);

        return Utf8.IsValid(raw)
            ? new GitName(text, IsUtf8: true)
            : new GitName(text, IsUtf8: false) { Quoted = Quote(raw) };
    }

    /// <summary>
    /// The refusal for a file a command must read whose name is not UTF-8. No file opens by such a
    /// name here, on disk or in a commit, and skipped, the file passed a check that read nothing in it.
    /// </summary>
    /// <param name="consequence">What cannot be done with the file, to end a sentence.</param>
    public HarnessException Unreadable(string consequence)
        => new(
            HarnessExit.Refused,
            $"'{Quoted}' is not named in UTF-8: each \\ooo in it is a byte of the name that is not, as git quotes it. "
            + $"This tool opens a file only by a UTF-8 name, so {consequence}. Rename it in UTF-8.");

    /// <summary>
    /// The bytes of a name git quoted in double quotes (its <c>quote_c_style</c>), read back as git reads one
    /// (<c>unquote_c_style</c>), from the double quote <paramref name="text"/> begins with to the one that closes it: each
    /// escape git writes - <c>\a</c>, <c>\b</c>, <c>\f</c>, <c>\n</c>, <c>\r</c>, <c>\t</c>, <c>\v</c>, <c>\\</c>,
    /// <c>\"</c>, and a byte's three octal digits, the first 0 to 3 - the byte it stands for, and every other byte itself,
    /// a line feed among them, as git reads past one; null where it begins with no double quote, never closes, or holds an
    /// escape git does not write, where git then reads the text as it stands. The one reader of git's quoting: a name in a
    /// diff's header, a path <c>count-objects</c> printed, an object directory an <c>objects/info/alternates</c> names. Read
    /// once, in time linear in it.
    /// </summary>
    /// <param name="text">The text, from its opening double quote.</param>
    /// <param name="end">Where the text goes on past the closing double quote; 0 where null is answered.</param>
    internal static byte[]? Unquoted(ReadOnlySpan<byte> text, out int end)
    {
        end = 0;

        if (text.IsEmpty || text[0] != (byte)'"')
        {
            return null;
        }

        // Grown as the name is read, never sized to the text after it: a file of many quoted lines read in time linear in it.
        var bytes = new List<byte>();

        for (var at = 1; at < text.Length; at++)
        {
            if (text[at] == (byte)'"')
            {
                end = at + 1;
                return [.. bytes];
            }

            if (text[at] != (byte)'\\')
            {
                bytes.Add(text[at]);
                continue;
            }

            if (++at == text.Length)
            {
                return null;
            }

            if (Escaped(text[at]) is { } letter)
            {
                bytes.Add(letter);
            }
            else if (text[at] is >= (byte)'0' and <= (byte)'3' && at + 2 < text.Length && text[at + 1] is >= (byte)'0' and <= (byte)'7' && text[at + 2] is >= (byte)'0' and <= (byte)'7')
            {
                bytes.Add((byte)(((text[at] - '0') << 6) | ((text[at + 1] - '0') << 3) | (text[at + 2] - '0')));
                at += 2;
            }
            else
            {
                return null;
            }
        }

        return null;
    }

    /// <summary>The byte git writes as a backslash and <paramref name="letter"/>; null where it writes none so.</summary>
    private static byte? Escaped(byte letter) => letter switch
    {
        (byte)'a' => (byte)'\a',
        (byte)'b' => (byte)'\b',
        (byte)'f' => (byte)'\f',
        (byte)'n' => (byte)'\n',
        (byte)'r' => (byte)'\r',
        (byte)'t' => (byte)'\t',
        (byte)'v' => (byte)'\v',
        (byte)'\\' or (byte)'"' => letter,
        _ => null,
    };

    /// <summary>A name that is not UTF-8, as git's quoting writes it.</summary>
    private static string Quote(ReadOnlySpan<byte> raw)
    {
        var quoted = new StringBuilder();

        while (!raw.IsEmpty)
        {
            if (Rune.DecodeFromUtf8(raw, out var character, out var consumed) == OperationStatus.Done)
            {
                quoted.Append(character.Value == '\\' ? @"\\" : character.ToString());
            }
            else
            {
                foreach (var stray in raw[..consumed])
                {
                    quoted.Append('\\').Append(Convert.ToString(stray, 8).PadLeft(3, '0'));
                }
            }

            raw = raw[consumed..];
        }

        return quoted.ToString();
    }
}
