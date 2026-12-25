using DssHarness.Core.Output;

namespace DssHarness.Tests;

/// <summary>
/// Every line that counts something says the count through one method, so one wording reads true of one thing and
/// of many, whichever command writes it. These pin that wording.
/// </summary>
public sealed class ReportTextTests
{
    [Theory]
    [InlineData(0, "path", "0 path(s)")]
    [InlineData(1, "arm", "1 arm(s)")]
    [InlineData(3, "mutation worker", "3 mutation worker(s)")]
    [InlineData(2, "buildOutput", "2 buildOutput(s)")]
    public void ACount_IsItsNumberThenWhatIsCountedWithSInBrackets(int count, string noun, string said)
        => Assert.Equal(said, ReportText.Counted(count, noun));

    /// <summary>
    /// A count's word is said as the count reads: both and neither of two alone, all and no of more; once, twice, then the
    /// number of times - so no message says both of three or twice of four.
    /// </summary>
    [Theory]
    [InlineData(2, "both", "neither")]
    [InlineData(3, "all", "no")]
    [InlineData(4, "all", "no")]
    public void ACountsWord_IsBothAndNeitherOfTwoAlone(int count, string all, string none)
        => Assert.Equal((all, none), (ReportText.All(count), ReportText.None(count)));

    /// <summary>
    /// A count's word said in place of the things named before it is either and neither of two alone, any one of them and
    /// none of more - so no message says neither of three.
    /// </summary>
    [Theory]
    [InlineData(2, "either", "neither")]
    [InlineData(3, "any one of them", "none")]
    [InlineData(4, "any one of them", "none")]
    public void ACountsWordInPlaceOfTheThings_IsEitherAndNeitherOfTwoAlone(int count, string any, string none)
        => Assert.Equal((any, none), (ReportText.AnyOf(count), ReportText.NoneOf(count)));

    /// <summary>How many times something is given is said once, twice, then by its number in digits.</summary>
    [Theory]
    [InlineData(1, "once")]
    [InlineData(2, "twice")]
    [InlineData(3, "3 times")]
    [InlineData(12, "12 times")]
    public void HowManyTimes_IsOnceTwiceThenItsNumber(int count, string said)
        => Assert.Equal(said, ReportText.Times(count));

    /// <summary>
    /// Another's words a message ends with end it with exactly one full stop, whether they end with none, one or more, or
    /// with blanks after them.
    /// </summary>
    [Theory]
    [InlineData("which is no file to read", "which is no file to read.")]
    [InlineData("Access is denied.", "Access is denied.")]
    [InlineData("git said so..", "git said so.")]
    [InlineData("the disk is full.\r\n", "the disk is full.")]
    [InlineData("No such file or directory ", "No such file or directory.")]
    public void AnothersWordsEndingAMessage_EndItWithExactlyOneStop(string words, string said)
        => Assert.Equal(said, ReportText.Sentence(words));

    /// <summary>
    /// Words another ended with a full stop stand before a semicolon without it, whether joined by the semicolon alone or with
    /// and after it; the last keep the end they came with. Red where a message can say <c>.;</c>.
    /// </summary>
    [Fact]
    public void WordsAMessageGoesOnAfter_StandWithoutTheStopTheyEndedWith()
    {
        Assert.Equal("Access to the path is denied", ReportText.Clause("Access to the path is denied. "));
        Assert.Equal("the disk is full", ReportText.Clause("the disk is full"));
        Assert.Equal("it was cut ...; and then", $"{ReportText.Clause("it was cut ...")}; and then");
        Assert.Equal(string.Empty, ReportText.Clause(null));
        Assert.Equal(string.Empty, ReportText.Apart([]));
        Assert.Equal("one alone.", ReportText.Apart("one alone."));
        Assert.Equal("worker 1: it is denied; worker 2: it is full; 2 stopped.", ReportText.Apart("worker 1: it is denied.", "worker 2: it is full. ", "2 stopped."));
        Assert.Equal("it is denied; and its lock was left.", ReportText.ClauseAfter("it is denied.", "its lock was left."));
    }

    /// <summary>
    /// Clauses of one sentence are said one after another, each after the first behind a comma and the word given, so a
    /// clause's own commas and lists never run into the next as a list's items would; one alone as it is, and none as nothing.
    /// </summary>
    [Fact]
    public void Clauses_AreEachAfterTheFirstBehindACommaAndTheirWord_NeverSaidAsAList()
    {
        Assert.Equal(string.Empty, ReportText.Clauses([], "and"));
        Assert.Equal("it took 'a', 'b' and 'c' besides", ReportText.Clauses(["it took 'a', 'b' and 'c' besides"], "and"));
        Assert.Equal("it took 'a' and 'b' besides, and it left 'c' out, and it stands on d", ReportText.Clauses(["it took 'a' and 'b' besides", "it left 'c' out", "it stands on d"], "and"));
        Assert.Equal("give it a, b and c first, or start it with d, or set e", ReportText.Clauses(["give it a, b and c first", "start it with d", "set e"], "or"));
    }

    /// <summary>
    /// Clauses that may hold clauses of their own are said one after another behind a semicolon and and, the separator the
    /// owner's own, so no clause's commas or semicolons run into the next; one alone as it is, and none as nothing.
    /// </summary>
    [Fact]
    public void ClausesHoldingClauses_AreEachAfterTheFirstBehindASemicolonAndAnd()
    {
        Assert.Equal(string.Empty, ReportText.Clauses([]));
        Assert.Equal("it left 'a', and it left 'b'", ReportText.Clauses(["it left 'a', and it left 'b'"]));
        Assert.Equal("it left 'a', and it left 'b'; and it ran c; and it stands on d", ReportText.Clauses(["it left 'a', and it left 'b'", "it ran c", "it stands on d"]));
    }

    /// <summary>
    /// A clause said after words only where there is one stands behind the owner's own separator, and the words are said
    /// alone where there is none - never words handed on beginning with the separator for another to put after its own.
    /// </summary>
    [Fact]
    public void AClauseAfterWords_StandsBehindASemicolonAndAnd_OnlyWhereThereIsOne()
    {
        Assert.Equal("it was removed", ReportText.ClauseAfter("it was removed", null));
        Assert.Equal("it was removed; and its lock 'a.lock' was left, and said", ReportText.ClauseAfter("it was removed", "its lock 'a.lock' was left, and said"));
    }

    /// <summary>
    /// A type union is said as a schema spells it, its members joined by or, so a member that is a union itself never runs into
    /// the outer one as a list's commas would; one member alone as it is.
    /// </summary>
    [Fact]
    public void AUnion_IsItsMembersJoinedByOr_NeverSaidAsAList()
    {
        Assert.Equal("string", ReportText.Union(["string"]));
        Assert.Equal("string or integer or null", ReportText.Union(["string", "integer", "null"]));
    }

    [Theory]
    [InlineData(2, "copy", "2 copy(ies)")]
    [InlineData(1, "leg copy", "1 leg copy(ies)")]
    [InlineData(4, "directory", "4 directory(ies)")]
    public void ACountOfWhatEndsInAConsonantAndY_SaysIesInBrackets(int count, string noun, string said)
        => Assert.Equal(said, ReportText.Counted(count, noun));

    /// <summary>A vowel before the <c>y</c> leaves the word whole in its plural, and so does a <c>y</c> with nothing before it.</summary>
    [Theory]
    [InlineData(2, "key", "2 key(s)")]
    [InlineData(5, "day", "5 day(s)")]
    [InlineData(1, "y", "1 y(s)")]
    public void ACountOfWhatEndsInYAfterNoConsonant_SaysSInBrackets(int count, string noun, string said)
        => Assert.Equal(said, ReportText.Counted(count, noun));

    [Theory]
    [InlineData(3, "process", "3 process(es)")]
    [InlineData(2, "suffix", "2 suffix(es)")]
    [InlineData(2, "buzz", "2 buzz(es)")]
    [InlineData(2, "branch", "2 branch(es)")]
    [InlineData(2, "stash", "2 stash(es)")]
    public void ACountOfWhatEndsInAHiss_SaysEsInBrackets(int count, string noun, string said)
        => Assert.Equal(said, ReportText.Counted(count, noun));

    /// <summary>A number a reader may paste into a search or a script has no separator in it, however large it is.</summary>
    [Fact]
    public void ACount_IsWrittenInDigitsAloneHoweverLargeItIs()
    {
        Assert.Equal("1234567 file(s)", ReportText.Counted(1234567, "file"));
        Assert.Equal("5000000000 byte(s)", ReportText.Counted(5_000_000_000, "byte"));
    }

    /// <summary>Nothing failed: no line.</summary>
    [Fact]
    public void NothingFailed_IsSaidInNoLine()
        => Assert.Empty(ReportText.FailedInOneLine([], "path", (_, _) => "one", (_, _, _) => "many"));

    /// <summary>One item that failed is said as the line for one says it, given the item and why.</summary>
    [Fact]
    public void OneItemThatFailed_IsSaidAsTheLineForOneSaysIt()
        => Assert.Equal(
            ["'a.txt' failed: full"],
            ReportText.FailedInOneLine([("a.txt", "full")], "path", (item, why) => $"'{item}' failed: {why}", (_, _, _) => "many"));

    /// <summary>
    /// Many items that failed for one reason, where the line is the one place the list is kept, are said in one line: how
    /// many, every one of them - never three and a count of the rest, which nothing else would name - and that reason alone.
    /// </summary>
    [Fact]
    public void ManyItemsThatFailedForOneReason_AreSaidInOneLine_EveryOneNamed_WithThatReason()
        => Assert.Equal(
            ["5 path(s) failed - a, b, c, d, e: full"],
            ReportText.FailedInOneLine(
                [("a", "full"), ("b", "full"), ("c", "full"), ("d", "full"), ("e", "full")],
                "path",
                (_, _) => "one",
                (counted, items, why) => $"{counted} failed - {items}: {why}"));

    /// <summary>Many items that failed for different reasons say the first, and how many other reasons there were.</summary>
    [Fact]
    public void ManyItemsThatFailedForDifferentReasons_SayTheFirst_AndHowManyOthers()
        => Assert.Equal(
            ["3 kept copy(ies) failed - a, b, c: full; and 1 other reason(s)"],
            ReportText.FailedInOneLine(
                [("a", "full"), ("b", "held"), ("c", "full")],
                "kept copy",
                (_, _) => "one",
                (counted, items, why) => $"{counted} failed - {items}: {why}"));

    /// <summary>
    /// Many items that failed, said in one line that points at where the whole list is: every item that fits the line is
    /// named, never three and a count, and the rest are counted with where all of them are - here a hundred, which three
    /// names and a count of 97 would have stood for.
    /// </summary>
    [Fact]
    public void ManyItemsThatFailed_AreNamedWhereTheyFit_AndTheLineSaysWhereTheWholeIs()
    {
        var failed = Enumerable.Range(0, 100).Select(index => ($"f{index:00}", "full")).ToList();

        var said = Assert.Single(ReportText.FailedInOneLine(
            failed,
            "path",
            (_, _) => "one",
            (counted, items, why) => $"{counted} failed - {items}: {why}",
            "the record 'r.json'"));

        Assert.Equal($"100 path(s) failed - {string.Join(", ", failed.Select(item => item.Item1))}: full", said);
        Assert.Equal(
            ["2 path(s) failed - a and 1 more (all in the record 'r.json'): full"],
            ReportText.FailedInOneLine(
                [("a", "full"), (new string('b', PageRoomLine), "full")],
                "path",
                (_, _) => "one",
                (counted, items, why) => $"{counted} failed - {items}: {why}",
                "the record 'r.json'"));
    }

    /// <summary>
    /// A quoted text is read back as the text it quotes, and nothing else is: the form <see cref="ReportText.Quoted"/> writes
    /// is the only one read - each escape the rule writes, and none it never does, as a <c>\u</c> of a character written as
    /// it is, a quote left unescaped or an escape of no rule. What a line prints is read back as before, through that one
    /// reader.
    /// </summary>
    [Fact]
    public void AQuotedText_IsReadBackAsTheTextItQuotes_AndNothingElseIs()
    {
        foreach (var text in new[] { "Microsoft.AspNetCore", "say \"hi\" \\ there", "a\nb\r\tc", "\u0001\u001f", string.Empty, "Ünïcode.ключ" })
        {
            Assert.Equal(text, ReportText.Unquoted(ReportText.Quoted(text)));
        }

        Assert.Null(ReportText.Unquoted("plain"));
        Assert.Null(ReportText.Unquoted("\"a\"b\""));
        Assert.Null(ReportText.Unquoted("\"a\\qb\""));
        Assert.Null(ReportText.Unquoted("\"\\u0041\""));
        Assert.Null(ReportText.Unquoted("\"a\\\""));

        Assert.Equal("a\nb", ReportText.Unprinted("\"a\\nb\""));
        Assert.Equal("\"plain\"", ReportText.Unprinted("\"plain\""));
        Assert.Equal("\"it's \\\"x\\\"\"", ReportText.Quoted("it's \"x\""));
    }

    /// <summary>
    /// A text in single quotes is read back by the same rule, with the single quote as its mark: its own mark and a
    /// backslash escaped, the line breaks as the double-quoted rule writes them. It is never the form a line prints, so
    /// what is printed is not read back from it.
    /// </summary>
    [Fact]
    public void ASingleQuotedText_IsReadBackAsTheSameRuleWritesItWithThatMark()
    {
        Assert.Equal("it's \"x\".y", ReportText.Unquoted("'it\\'s \"x\".y'"));
        Assert.Equal(@"a\b", ReportText.Unquoted(@"'a\\b'"));
        Assert.Equal("a\nb", ReportText.Unquoted("'a\\nb'"));
        Assert.Equal("\u0001", ReportText.Unquoted("'\\u0001'"));
        Assert.Equal(string.Empty, ReportText.Unquoted("''"));
        Assert.Equal("A", ReportText.Unquoted("'A'"));

        Assert.Null(ReportText.Unquoted("'a\""));
        Assert.Null(ReportText.Unquoted("'a\\\"b'"));
        Assert.Null(ReportText.Unquoted("'a'b'"));
        Assert.Null(ReportText.Unquoted("'\\u0041'"));

        Assert.Equal("'a\\nb'", ReportText.Unprinted("'a\\nb'"));
    }

    /// <summary>
    /// Text shown as it reads keeps its lines and its tabs, and every other control character of it - a carriage return that
    /// ends no line among them - is its escape; text that holds none is itself.
    /// </summary>
    [Fact]
    public void TextShownAsItReads_HandsTheTerminalNoControlCharacter()
    {
        Assert.Equal("a\tb\r\nc\\d \"e\"\n", ReportText.Visible("a\tb\r\nc\\d \"e\"\n"));
        Assert.Equal("\\u001b]52;c;x\\u0007\\rover\\u007f\\u009b2J\\r", ReportText.Visible("\u001b]52;c;x\u0007\rover\u007f\u009b2J\r"));
        Assert.Equal(string.Empty, ReportText.Visible(string.Empty));
    }

    /// <summary>The room of a line's list, past which an item is counted rather than named.</summary>
    private const int PageRoomLine = DssHarness.Core.Pages.PageRoom.Line;

    [Fact]
    public void ACountOfNothingNamed_IsRefused()
    {
        Assert.Throws<ArgumentNullException>(() => ReportText.Counted(1, null!));
        Assert.Throws<ArgumentException>(() => ReportText.Counted(1, string.Empty));
    }
}
