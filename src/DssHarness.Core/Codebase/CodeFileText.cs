using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using DssHarness.Core.FileSystem;

namespace DssHarness.Core.Codebase;

/// <summary>
/// The core's rules for a file's bytes, which hold before any implementation reads it: what is a Git LFS pointer, what
/// the graph calls a file it does not read - which encodings are read being <see cref="EncodedText"/>'s one rule - and
/// how a text is cut into the lines every span counts. The one place the cut is, so the graph, an answer that reads a body
/// fresh and an edit (<see cref="EditedText"/>) count a file's lines alike.
/// </summary>
public static class CodeFileText
{
    /// <summary>How a Git LFS pointer begins: a file of a few lines that stands for one git keeps elsewhere.</summary>
    private static readonly byte[] LfsPointer = "version https://git-lfs.github.com/spec/"u8.ToArray();

    /// <summary>
    /// What a Git LFS pointer is under, in bytes, by the Git LFS specification's own rule: a file that begins like one and
    /// holds this many bytes or more is a file of its own.
    /// </summary>
    internal const int LfsPointerUnder = 1024;

    /// <summary>The size of the file that <paramref name="bytes"/>, a file's whole content, stand for, as its own line of a Git LFS pointer names it; null where they are none.</summary>
    /// <param name="bytes">The file's bytes.</param>
    internal static long? SizeAPointerNames(ReadOnlySpan<byte> bytes)
    {
        if (!IsLfsPointer(bytes))
        {
            return null;
        }

        foreach (var line in bytes.Split((byte)'\n'))
        {
            if (bytes[line].StartsWith("size "u8) && long.TryParse(bytes[line]["size ".Length..], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var size))
            {
                return size;
            }
        }

        return null;
    }

    /// <summary>Whether <paramref name="bytes"/>, a file's whole content, are a Git LFS pointer.</summary>
    private static bool IsLfsPointer(ReadOnlySpan<byte> bytes) => bytes.StartsWith(LfsPointer) && bytes.Length < LfsPointerUnder;

    /// <summary>
    /// What <paramref name="bytes"/>, a file's whole content, are to the graph: a Git LFS pointer and a file with a NUL in
    /// its first <see cref="BinaryContent.Window"/> bytes are binary; UTF-16 is read by its mark, and UTF-8 with or without
    /// its mark; anything else is unreadable, with why.
    /// </summary>
    /// <param name="bytes">The file's bytes.</param>
    /// <param name="said">What the tree's builds say of the character set of a file that is neither (<see cref="CharacterSet"/>), asked of such a one alone; null where nothing says one.</param>
    public static CodeFileDecoding Decode(ReadOnlySpan<byte> bytes, Func<CharacterSet?>? said = null)
        => IsLfsPointer(bytes) ? LfsPointerDecoding : Of(EncodedText.Read(bytes, said));

    /// <summary>
    /// What the file at <paramref name="path"/>, of <paramref name="length"/> bytes as it stood, is to the graph, by the rules
    /// <see cref="Decode"/> holds a file's bytes to - whatever its size: a file as short as a Git LFS pointer is read whole,
    /// for what it begins with tells; any other is read through once, streamed, and its text opened over the file
    /// (<see cref="CodeText.OpenAsync(Func{Stream}, string, CancellationToken)"/>) - each block decoded again as an
    /// implementation reads it - so neither its bytes nor its text is ever held whole, and what reading it holds is what its
    /// implementation keeps. The text holds the file open until it is disposed; a block read again that no longer decodes as
    /// it did throws <see cref="CodeTextChangedException"/>, which the reader of the file answers as a file that changed
    /// while it was read.
    /// </summary>
    /// <param name="fileSystem">The file system the file is read through.</param>
    /// <param name="path">The file, absolute.</param>
    /// <param name="length">Its size, as it stood before it was read.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <param name="said">What the tree's builds say of the character set of a file that is neither UTF-8 nor UTF-16, as <see cref="Decode"/> asks it.</param>
    public static Task<CodeFileDecoding> DecodeAsync(IFileSystem fileSystem, string path, long length, CancellationToken cancellationToken, Func<CharacterSet?>? said = null)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        return DecodeAsync(() => fileSystem.OpenRead(path), path, length, cancellationToken, said);
    }

    /// <summary>
    /// What the file <paramref name="open"/> opens is to the graph, as <see cref="DecodeAsync(IFileSystem, string, long, CancellationToken, Func{CharacterSet?}?)"/>
    /// reads it: every read of its bytes - the read of a short one whole, the reading through, each block read again - through
    /// a stream <paramref name="open"/> opens, for a reader that opens a file only as it decided it may be read.
    /// </summary>
    /// <param name="open">Opens the file to read, each time it is read: what it throws, the read throws.</param>
    /// <param name="path">The file, absolute, as a refusal names it.</param>
    /// <param name="length">Its size, as it stood before it was read.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <param name="said">What the tree's builds say of the character set of a file that is neither UTF-8 nor UTF-16, as <see cref="Decode"/> asks it: read in one, it is held whole.</param>
    internal static async Task<CodeFileDecoding> DecodeAsync(Func<Stream> open, string path, long length, CancellationToken cancellationToken, Func<CharacterSet?>? said = null)
    {
        ArgumentNullException.ThrowIfNull(open);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        if (length < LfsPointerUnder)
        {
            return Decode(await WholeAsync().ConfigureAwait(false), said);
        }

        try
        {
            return CodeFileDecoding.Read(await CodeText.OpenAsync(open, path, cancellationToken).ConfigureAwait(false));
        }
        catch (InvalidDataException ex) when (Pages.TextPages.ReadingOf(ex) is { } reading)
        {
            return EncodedText.MayBeOfASet(reading) && said?.Invoke() is { } set ? Of(set.Read(await WholeAsync().ConfigureAwait(false), reading.Why!)) : Of(reading);
        }

        async Task<byte[]> WholeAsync()
        {
            var stream = open();

            await using (stream.ConfigureAwait(false))
            {
                using var copy = new MemoryStream();
                await stream.CopyToAsync(copy, cancellationToken).ConfigureAwait(false);
                return copy.ToArray();
            }
        }
    }

    /// <summary>What a Git LFS pointer is to the graph: binary, its file kept by git elsewhere.</summary>
    private static CodeFileDecoding LfsPointerDecoding { get; } = CodeFileDecoding.Refused(CodeFileStates.Binary, "a Git LFS pointer, whose file git keeps elsewhere");

    /// <summary>What a file's reading by the one rule of which encodings are read (<see cref="EncodedText"/>) is to the graph, its states named here.</summary>
    private static CodeFileDecoding Of(EncodedTextReading reading)
        => reading.IsRead
            ? CodeFileDecoding.Read(CodeText.Of(reading.Text.Text), reading.Text.Set)
            : CodeFileDecoding.Refused(reading.Binary ? CodeFileStates.Binary : CodeFileStates.Unreadable, reading.Why);

    /// <summary>
    /// <paramref name="text"/>'s lines, without their endings: cut at each CR LF, LF and CR, a final ending closing the
    /// last line rather than opening another. An empty text is one empty line, so every file has a line 1.
    /// </summary>
    /// <remarks>
    /// Deliberately not the output's set of line breaks (<see cref="Output.TextLines"/>, which also breaks at a form feed,
    /// NEL and the Unicode separators): a span here is a line number as an editor, git and a compiler's diagnostics count
    /// it, and those count CR, LF and CR LF alone - a form feed in a C file is whitespace on its line.
    /// </remarks>
    /// <param name="text">A file's text.</param>
    public static IReadOnlyList<string> Lines(string text)
        => [.. Spans(text).Select(line => text[line.Start..line.End])];

    /// <summary>
    /// Where each of <paramref name="text"/>'s lines begins, as <see cref="Lines"/> cuts them: an implementation that reads
    /// a parser's positions turns each into a line by it, so its spans count the lines the core counts - a parser's own
    /// lines also break where this does not, at NEL and the Unicode separators.
    /// </summary>
    /// <param name="text">A file's text.</param>
    public static CodeLineIndex LineIndex(string text) => CodeText.Of(text).LineIndex;

    /// <summary>
    /// Each line of <paramref name="text"/> as <see cref="Lines"/> cuts it - at each CR LF, LF and CR, a final ending
    /// closing the last line, an empty text one empty line, by the one rule of where a line ends
    /// (<see cref="Text.LineEnds"/>) - with where its text ends and where its ending does.
    /// </summary>
    /// <param name="text">A file's text.</param>
    public static IReadOnlyList<CodeLineSpan> Spans(string text)
        => Text.LineEnds.Spans(text, (start, end, next) => new CodeLineSpan(start, end, next));
}

/// <summary>One line of a text, as <see cref="CodeFileText.Spans"/> cuts it.</summary>
/// <param name="Start">Where the line begins.</param>
/// <param name="End">Where its text ends, before its ending.</param>
/// <param name="Next">Where its ending ends: where the next line begins, or the text's end.</param>
public readonly record struct CodeLineSpan(int Start, int End, int Next);

/// <summary>
/// What a file's bytes are to the graph: its text, or the state it is listed with and why - one or the other, as
/// <see cref="Read"/> and <see cref="Refused"/> alone make it. Disposing it lets go of the file its text reads.
/// </summary>
public sealed record CodeFileDecoding : IDisposable
{
    private CodeFileDecoding(CodeText? text, string? state, string? why)
    {
        Text = text;
        State = state;
        Why = why;
    }

    /// <summary>The decoded text, read by position (<see cref="CodeText"/>); <see langword="null"/> where it is not read.</summary>
    public CodeText? Text { get; }

    /// <summary>The state it is listed with where it is not read (<see cref="CodeFileStates"/>); <see langword="null"/> where it is.</summary>
    public string? State { get; }

    /// <summary>Why it is not read; <see langword="null"/> where it is.</summary>
    public string? Why { get; }

    /// <summary>The character set it was read in, by its name, where its tree's builds name one and it is neither UTF-8 nor UTF-16; <see langword="null"/> of every other.</summary>
    public string? Charset { get; private init; }

    /// <summary>Whether the file was read as text: its text there, else its state and why.</summary>
    [MemberNotNullWhen(true, nameof(Text))]
    [MemberNotNullWhen(false, nameof(State), nameof(Why))]
    public bool IsRead
    {
        get
        {
            if (Text is not null)
            {
                return true;
            }

            // Made by Read or Refused alone, so a file not read has its state and why.
            return State is null || Why is null ? throw new UnreachableException("a decoding holds neither a text nor a state") : false;
        }
    }

    /// <summary>A file read as <paramref name="text"/>.</summary>
    /// <param name="text">The text.</param>
    /// <param name="charset">The character set it was read in (<see cref="Charset"/>).</param>
    internal static CodeFileDecoding Read(CodeText text, string? charset = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        return new(text, null, null) { Charset = charset };
    }

    /// <summary>A file not read, listed as <paramref name="state"/> for <paramref name="why"/>.</summary>
    internal static CodeFileDecoding Refused(string state, string why)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(state);
        ArgumentException.ThrowIfNullOrWhiteSpace(why);
        return new(null, state, why);
    }

    /// <summary>
    /// Whether the file was found to have changed while it was read - a block of its text read again no longer decoding as
    /// its reading through found it (<see cref="CodeTextChangedException"/>) - and nothing is made of what was read.
    /// </summary>
    public bool Changed { get; private init; }

    /// <summary>A file found to have changed while it was read: unreadable, as one that changed while it was read is.</summary>
    internal static CodeFileDecoding ChangedWhileRead { get; } = new(null, CodeFileStates.Unreadable, "it changed while it was read") { Changed = true };

    /// <inheritdoc/>
    public void Dispose() => Text?.Dispose();
}
