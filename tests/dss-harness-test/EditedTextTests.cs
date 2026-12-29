using System.Text;
using DssHarness.Core.Codebase;
using DssHarness.Core.FileSystem;

namespace DssHarness.Tests;

/// <summary>
/// A text file read in the encoding it was found in and written back in it, and an edit that changes the lines it is
/// asked to and nothing else of the file: its encoding and mark, its line endings, and whether it ends with a newline.
/// </summary>
public sealed class EditedTextTests
{
    /// <summary>Each encoding a text file is read in is the one it is written back in, its mark kept or left out as found.</summary>
    [Fact]
    public void EachEncoding_IsWrittenBackAsItWasFound()
    {
        foreach (var (bytes, encoding) in new (byte[], TextEncoding)[]
        {
            (Encoding.UTF8.GetBytes("café\n"), TextEncoding.Utf8),
            ([0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes("café\n")], TextEncoding.Utf8WithMark),
            ([0xFF, 0xFE, .. Encoding.Unicode.GetBytes("café\n")], TextEncoding.Utf16Little),
            ([0xFE, 0xFF, .. Encoding.BigEndianUnicode.GetBytes("café\n")], TextEncoding.Utf16Big),
        })
        {
            var reading = EncodedText.Read(bytes);

            Assert.True(reading.IsRead);
            Assert.Equal(encoding, reading.Text.Encoding);
            Assert.Equal("café\n", reading.Text.Text);
            Assert.Equal(bytes, reading.Text.Encode(reading.Text.Text));
            Assert.Equal(bytes, Written(EditedText.Of(reading.Text)));
        }
    }

    /// <summary>
    /// A file of another character set is written back in it, each line not changed in the bytes it had: a letter the set has two codes of keeps the one it was found as, where the whole text encoded again takes the
    /// other, and one whose second byte is a backslash is a letter.
    /// </summary>
    [Fact]
    public void AnotherCharacterSet_IsWrittenBackInIt_TheLinesNotChangedAsTheyWere()
    {
        byte[] bytes = [0xED, 0x40, 0x0D, 0x0A, 0x61, 0x0D, 0x0A, 0x95, 0x5C];
        var edited = EditedText.Of(Of("shift_jis", bytes));
        Assert.Equal("\u7E8A\r\na\r\n\u8868", edited.Text);
        Assert.NotEqual(bytes.AsSpan(0, 2).ToArray(), CodePagesEncodingProvider.Instance.GetEncoding(932)!.GetBytes("\u7E8A"));
        Assert.Equal(bytes, Written(edited));

        edited.ReplaceLines(2, 2, "b\u8868\nc");
        Assert.Equal([0xED, 0x40, 0x0D, 0x0A, 0x62, 0x95, 0x5C, 0x0D, 0x0A, 0x63, 0x0D, 0x0A, 0x95, 0x5C], Written(edited));

        edited.ReplaceLines(1, 4, string.Empty);
        Assert.Equal([], Written(edited));
    }

    /// <summary>What the set does not hold is not written, naming the letter, its line and the set; nor a file whose bytes would then be read as UTF-8.</summary>
    [Theory]
    [InlineData("shift_jis", "one \u20AC", "line 2 holds '\u20AC' (U+20AC), which 'shift_jis', the character set the tree's builds name, does not hold")]
    [InlineData("windows-1252", "x\n\U0001F600", "line 3 holds '\U0001F600' (U+1F600), which 'windows-1252', the character set the tree's builds name, does not hold")]
    [InlineData("windows-1252", "e", "with this change its bytes would read as UTF-8, and not as 'windows-1252', the character set the tree's builds name")]
    public void WhatAnotherCharacterSetDoesNotHold_IsNotWritten(string set, string line, string why)
    {
        var edited = EditedText.Of(Of(set, set == "shift_jis" ? [0x95, 0x5C, 0x0A, 0x61, 0x0A] : [0xC3, 0xA9, 0x0A, 0xE9, 0x0A]));
        edited.ReplaceLines(2, 2, line);

        Assert.Equal((null, why), edited.Written());
    }

    /// <summary>Bytes that are no character of the set are not read, though .NET would give a character in their place.</summary>
    [Theory]
    [InlineData("shift_jis", new byte[] { 0x61, 0x81, 0xAD })]
    [InlineData("shift_jis", new byte[] { 0x61, 0x95 })]
    [InlineData("euc-jp", new byte[] { 0x61, 0x81, 0x40 })]
    [InlineData("gb2312", new byte[] { 0x61, 0x81, 0x7F })]
    public void BytesOfNoCharacterOfTheSet_AreNotRead(string set, byte[] bytes)
        => Assert.EndsWith($"; nor is it '{set}', the character set the tree's builds name", EncodedText.Read(bytes, () => CharacterSet.Of(set)).Why, StringComparison.Ordinal);

    /// <summary>
    /// A set that shifts from one table to another writes every character in bytes of ASCII, by which its file is read as UTF-8: none is written, and one whose line ends within another table is not
    /// read. One of a set whose line feed is another byte is read, and not written, for its lines cannot be told apart.
    /// </summary>
    [Fact]
    public void ASetOfShifts_OrOfAnotherLineFeed_IsNotWritten()
    {
        byte[] two = [0x1B, 0x24, 0x42, 0x4A, 0x38, 0x1B, 0x28, 0x42];
        var edited = EditedText.Of(Shifting([.. two, 0x0A, 0x61, 0x0A, .. two, 0x0A]));
        Assert.Equal("\u6587\na\n\u6587\n", edited.Text);
        edited.ReplaceLines(2, 2, "b\u6587");
        Assert.Equal((null, "with this change its bytes would read as UTF-8, and not as 'iso-2022-jp', the character set the tree's builds name"), edited.Written());

        Assert.False(CharacterSet.Of("iso-2022-jp").Read([0x1B, 0x24, 0x42, 0x4A, 0x38, 0x0A, 0x4A, 0x38, 0x1B, 0x28, 0x42, 0x0A], "it is not UTF-8").IsRead);

        var other = EditedText.Of(Of("IBM037", [0x51, 0x25, 0x81, 0x25, 0x51, 0x25]));
        Assert.Equal("\u00e9\na\n\u00e9\n", other.Text);
        other.ReplaceLines(2, 2, "b");
        Assert.Equal((null, "where its lines end cannot be told from its bytes in 'IBM037', the character set the tree's builds name, so those not changed would not be kept as they are"), other.Written());
    }

    private static EncodedText Shifting(byte[] bytes) => CharacterSet.Of("iso-2022-jp").Read(bytes, "it is not UTF-8").Text!;

    private static byte[] Written(EditedText edited)
    {
        var (bytes, why) = edited.Written();
        Assert.Null(why);
        return Assert.IsType<byte[]>(bytes);
    }

    private static EncodedText Of(string set, byte[] bytes)
    {
        var reading = EncodedText.Read(bytes, () => CharacterSet.Of(set));
        Assert.True(reading.IsRead, reading.Why);
        Assert.Equal((TextEncoding.Other, set), (reading.Text.Encoding, reading.Text.Set));
        return reading.Text;
    }

    /// <summary>A NUL among the first bytes is binary; bytes that form no UTF-8 are not read, and say why; a UTF-32 mark is no UTF-16.</summary>
    [Fact]
    public void BinaryAndUndecodable_AreNotRead_AndSayWhy()
    {
        var binary = EncodedText.Read([0x61, 0x00, 0x62]);
        Assert.False(binary.IsRead);
        Assert.True(binary.Binary);
        Assert.Equal(EncodedText.BinaryWhy, binary.Why);

        var latin = EncodedText.Read([0x63, 0x61, 0x66, 0xE9]);
        Assert.False(latin.IsRead);
        Assert.False(latin.Binary);
        Assert.Equal("it is not UTF-8: the byte at offset 3 (0xE9) does not form a UTF-8 character, and is not UTF-16 by its mark either", latin.Why);

        var broken = EncodedText.Read([0xFF, 0xFE, 0x00, 0xD8]);
        Assert.Equal(EncodedText.NotUtf16Why, broken.Why);

        Assert.True(EncodedText.Read([0xFF, 0xFE, 0x00, 0x00, 0x61, 0x00, 0x00, 0x00]).Binary);
    }

    /// <summary>The graph reads a file by the same rule, its states named its own way.</summary>
    [Fact]
    public void TheGraph_ReadsByTheSameRule()
    {
        Assert.Equal(CodeFileStates.Binary, CodeFileText.Decode([0x61, 0x00]).State);
        Assert.Equal(CodeFileStates.Unreadable, CodeFileText.Decode([0xE9]).State);
        var text = CodeFileText.Decode([0xFF, 0xFE, 0x78, 0x00]).Text!;
        Assert.Equal("x", text.Slice(0, text.Length));
    }

    /// <summary>Text a model gives with LF is written in a CR LF file's endings, the file's final newline kept.</summary>
    [Fact]
    public void AReplace_WritesInTheFilesEndings()
    {
        var edited = Edited("one\r\ntwo\r\nthree\r\n");

        Assert.Equal("\r\n", edited.Ending);
        Assert.Equal(1, edited.Count("one\ntwo"));

        edited.Replace("one\ntwo", "uno\ndos\ntres");

        Assert.Equal("uno\r\ndos\r\ntres\r\nthree\r\n", edited.Text);
    }

    /// <summary>A replacement with no line break of the text it replaces is still written in the file's endings.</summary>
    [Fact]
    public void AReplacementOfOneWord_WithLines_IsInTheFilesEndings()
    {
        var edited = Edited("a\r\nb\r\n");

        edited.Replace("b", "b\nc");

        Assert.Equal("a\r\nb\r\nc\r\n", edited.Text);
    }

    /// <summary>A file that mixes endings is matched and written as given.</summary>
    [Fact]
    public void AFileOfMixedEndings_IsEditedAsGiven()
    {
        var edited = Edited("a\r\nb\nc");

        Assert.Null(edited.Ending);
        Assert.Equal(0, edited.Count("a\nb"));
        Assert.Equal(1, edited.Count("a\r\nb"));

        edited.Replace("a\r\nb", "x\ny");

        Assert.Equal("x\ny\nc", edited.Text);
    }

    /// <summary>Text given in CR LF is matched in an LF file's endings, and its replacement written in them.</summary>
    [Fact]
    public void TextGivenInOtherEndings_IsMatchedInTheFiles()
    {
        var edited = Edited("a\nb\n");

        Assert.Equal(1, edited.Count("a\r\nb"));

        edited.Replace("a\r\nb", "x\r\ny");

        Assert.Equal("x\ny\n", edited.Text);
    }

    /// <summary>Lines inserted before a line end as the file's do; appended, the file ends with a newline or not as it did.</summary>
    [Fact]
    public void Inserting_KeepsTheFilesEndingsAndItsFinalNewline()
    {
        var before = Edited("a\r\nb\r\n");
        before.Insert(2, "x\ny");
        Assert.Equal("a\r\nx\r\ny\r\nb\r\n", before.Text);

        var appended = Edited("a\nb\n");
        appended.Insert(3, "c");
        Assert.Equal("a\nb\nc\n", appended.Text);

        var open = Edited("a\nb");
        open.Insert(3, "c");
        Assert.Equal("a\nb\nc", open.Text);

        var first = Edited("a\n");
        first.Insert(1, "z");
        Assert.Equal("z\na\n", first.Text);

        var empty = Edited(string.Empty);
        empty.Insert(1, "only");
        Assert.Equal("only", empty.Text);

        var emptyEnded = Edited(string.Empty);
        emptyEnded.Insert(1, "only\n");
        Assert.Equal("only\n", emptyEnded.Text);
    }

    /// <summary>A line past one after the last is refused.</summary>
    [Fact]
    public void ALinePastTheEnd_IsRefused()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Edited("a\n").Insert(3, "x"));
        Assert.Throws<ArgumentOutOfRangeException>(() => Edited("a\n").Insert(0, "x"));
    }

    /// <summary>A range of lines replaced: the last line given ends as the last replaced did, so a final newline, or none, stays.</summary>
    [Fact]
    public void ARangeReplaced_EndsAsTheLastLineReplacedDid()
    {
        var middle = Edited("a\nb\nc\nd\n");
        middle.ReplaceLines(2, 3, "X\nY\nZ");
        Assert.Equal("a\nX\nY\nZ\nd\n", middle.Text);

        var last = Edited("a\nb");
        last.ReplaceLines(2, 2, "c\n");
        Assert.Equal("a\nc", last.Text);

        var taken = Edited("a\nb\nc");
        taken.ReplaceLines(2, 3, string.Empty);
        Assert.Equal("a", taken.Text);

        var takenEnded = Edited("a\nb\nc\n");
        takenEnded.ReplaceLines(3, 3, string.Empty);
        Assert.Equal("a\nb\n", takenEnded.Text);
    }

    /// <summary>A line number here is the one the graph and a view count: CR LF, LF and a lone CR each end a line.</summary>
    [Fact]
    public void LinesAreCounted_AsTheGraphCountsThem()
    {
        foreach (var text in new[] { "a\nb", "a\r\nb\r\n", "a\rb\r", "a\n\nb\n", "x" })
        {
            Assert.Equal(CodeFileText.Lines(text).Count, Edited(text).LineCount);
        }
    }

    private static EditedText Edited(string text) => EditedText.Of(new EncodedText(text, TextEncoding.Utf8));
}
