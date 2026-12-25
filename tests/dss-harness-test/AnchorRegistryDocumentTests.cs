using System.Text.RegularExpressions;
using DssHarness.Core.Anchors;
using DssHarness.Core.Configuration;
using DssHarness.Core.Results;

namespace DssHarness.Tests;

public sealed class AnchorRegistryDocumentTests
{
    private const string OpenRow = "| `D-AREA-TOPIC-ONE` | P1 | 🟠 OPEN | first | work | refs |";
    private const string ClosedRow = "| `D-AREA-TOPIC-TWO` | P2 | ✅ CLOSED | second | - | refs |";
    private const string NewRow = "| `D-AREA-TOPIC-NEW` | P3 | ⏳ GATED | third | - | - |";

    private static readonly AnchorIdRules Rules = new("D", 3);

    [Fact]
    public void Parse_ReadsEveryRowOfTheAnchorTable()
    {
        var document = Parse(Registry(OpenRow, ClosedRow));

        Assert.Empty(document.Findings);
        document.EnsureSound("registry.md");
        Assert.Equal(["D-AREA-TOPIC-ONE", "D-AREA-TOPIC-TWO"], document.Rows.Select(row => row.Id));

        var open = document.Rows[0];
        Assert.Equal(7, open.LineNumber);
        Assert.Equal(6, open.CellCount);
        Assert.Equal("P1", open.Priority);
        Assert.Equal("🟠 OPEN", open.Status);
        Assert.Equal("first", open.Trigger);
        Assert.False(open.IsClosed);
        Assert.True(document.Rows[1].IsClosed);
    }

    [Fact]
    public void Parse_ReportsAMissingTable_AndTheFileIsRefused()
    {
        var document = Parse("# A registry with no table\n\nJust prose.\n");

        Assert.Contains(document.Findings, finding =>
            finding.Severity == AnchorFindingSeverity.Fatal && finding.Message.Contains("no anchor table", StringComparison.Ordinal));

        var exception = Assert.Throws<HarnessException>(() => document.EnsureSound("registry.md"));
        Assert.Equal(HarnessExit.CommandFailed, exception.ExitCode);
        Assert.Contains("line 1: no anchor table", exception.Message, StringComparison.Ordinal);
        Assert.Contains("read-anchors --lint", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Parse_ReportsASecondAnchorTable_AndTheFileIsRefused()
    {
        // With two tables, where a new row belongs would be a guess nobody reading the file could see.
        var text = Registry(OpenRow) + "\n" + AnchorRegistryDocument.TableHeader + "\n" + AnchorRegistryDocument.SeparatorRow + "\n" + ClosedRow + "\n";

        var document = Parse(text);

        Assert.Equal(2, document.Rows.Count);
        Assert.Contains(document.Findings, finding => finding.Message.Contains("2 anchor tables", StringComparison.Ordinal));
        Assert.Throws<HarnessException>(() => document.EnsureSound("registry.md"));
    }

    [Fact]
    public void Parse_ReportsAnAnchorRowOutsideAnyTable_AndTheFileIsRefused()
    {
        var document = Parse(Registry(OpenRow) + "\nA paragraph.\n\n" + ClosedRow + "\n");

        var finding = Assert.Single(document.Findings);
        Assert.Equal(AnchorFindingSeverity.Fatal, finding.Severity);
        Assert.Contains("outside any table", finding.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(document.Rows, row => row.Id == "D-AREA-TOPIC-TWO");
        Assert.Throws<HarnessException>(() => document.EnsureSound("registry.md"));
    }

    [Fact]
    public void Parse_ReportsAnchorRowsHeldByAnotherTable_AndTheFileIsRefused()
    {
        var document = Parse(Registry(OpenRow) + "\n| Name | Value |\n|---|---|\n| `D-OTHER-TABLE-ROW` | v |\n");

        var finding = Assert.Single(document.Findings);
        Assert.Contains("not the anchor table", finding.Message, StringComparison.Ordinal);
        Assert.Throws<HarnessException>(() => document.EnsureSound("registry.md"));
    }

    [Fact]
    public void Parse_IgnoresATableThatHoldsNoAnchors()
    {
        var document = Parse("| Name | Value |\n|---|---|\n| colour | blue |\n\n" + Registry(OpenRow));

        Assert.Empty(document.Findings);
        Assert.Single(document.Rows);
        document.EnsureSound("registry.md");
    }

    [Fact]
    public void Parse_ReadsRowsPastAnHtmlComment_AndWarns_WithoutRefusingTheFile()
    {
        // A renderer ends the table at the comment; the rows below it are still anchors.
        var document = Parse(Registry(OpenRow, "<!-- reviewed -->", ClosedRow));

        Assert.Equal(2, document.Rows.Count);
        var finding = Assert.Single(document.Findings);
        Assert.Equal(AnchorFindingSeverity.Warning, finding.Severity);
        document.EnsureSound("registry.md");
    }

    [Fact]
    public void Parse_ReadsARowWithTheWrongNumberOfCells()
    {
        var row = Assert.Single(Parse(Registry("| `D-AREA-TOPIC-SHORT` | P1 |")).Rows);

        Assert.Equal("D-AREA-TOPIC-SHORT", row.Id);
        Assert.Equal(2, row.CellCount);
        Assert.Equal(string.Empty, row.Status);
    }

    [Fact]
    public void Parse_IgnoresAByteOrderMark()
    {
        Assert.Single(Parse("﻿" + Registry(OpenRow)).Rows);
    }

    [Fact]
    public void AppendRow_AddsAtTheEndOfTheTable_BeforeTheProseThatFollows()
    {
        var document = Parse(Registry(OpenRow, ClosedRow));

        document.AppendRow(NewRow);

        Assert.Contains(ClosedRow + "\n" + NewRow + "\n\nFooter prose.", document.ToText(), StringComparison.Ordinal);
    }

    [Fact]
    public void ReplaceRow_AndRemoveRow_TouchOnlyThatLine()
    {
        var replaced = Parse(Registry(OpenRow, ClosedRow));
        replaced.ReplaceRow(replaced.Rows[0], NewRow);

        var removed = Parse(Registry(OpenRow, ClosedRow));
        removed.RemoveRow(removed.Rows[0]);

        Assert.Equal(Registry(NewRow, ClosedRow), replaced.ToText());
        Assert.Equal(Registry(ClosedRow), removed.ToText());
    }

    [Fact]
    public void Changes_KeepTheFilesOwnLineEndings()
    {
        var crlf = Registry(OpenRow, ClosedRow).Replace("\n", "\r\n", StringComparison.Ordinal);

        var appended = Parse(crlf);
        appended.AppendRow(NewRow);

        var replaced = Parse(crlf);
        replaced.ReplaceRow(replaced.Rows[1], NewRow);

        foreach (var text in new[] { appended.ToText(), replaced.ToText() })
        {
            Assert.Contains(NewRow + "\r\n", text, StringComparison.Ordinal);
            Assert.DoesNotMatch(new Regex("(?<!\r)\n"), text);
        }
    }

    /// <summary>
    /// A document takes any changes one after another, each on the row as the changes before it left it - one added among
    /// them - and holds what parsing its text anew after each would come to. Red where a change lands on a line another moved.
    /// </summary>
    [Fact]
    public void ADocument_TakesEveryChange_OnTheRowsAsTheOnesBeforeLeftThem()
    {
        var document = Parse(Registry(OpenRow, ClosedRow));

        document.RemoveRow(document.Rows[0]);
        var added = document.AppendRow(NewRow);
        var replaced = document.ReplaceRow(document.Rows[1], OpenRow);
        document.RemoveRow(document.AppendRow(ClosedRow));
        var last = document.ReplaceRow(added, ClosedRow);

        Assert.Equal(Registry(OpenRow, ClosedRow), document.ToText());
        Assert.Equal([replaced.Id, last.Id], Parse(document.ToText()).Rows.Select(row => row.Id));
        Assert.Equal(Registry(OpenRow, OpenRow, ClosedRow), document.ToText(withTakenOut: true));
    }

    [Theory]
    [InlineData(AnchorRegistryKind.Pending, "# Deferred-Anchor Registry\n")]
    [InlineData(AnchorRegistryKind.Done, "# Deferred-Anchor Registry — Done\n")]
    public void TheSkeleton_IsAnEmptyRegistry_ThatParsesCleanly(AnchorRegistryKind kind, string title)
    {
        var settings = new AnchorSettings();
        var skeleton = AnchorRegistrySkeleton.Render(kind, settings);
        var document = Parse(skeleton);

        Assert.StartsWith(title, skeleton, StringComparison.Ordinal);
        Assert.Empty(document.Rows);
        Assert.Empty(document.Findings);
        document.EnsureSound("registry.md");
        Assert.DoesNotContain("\r", skeleton, StringComparison.Ordinal);
        Assert.DoesNotContain("{{", skeleton, StringComparison.Ordinal);
        Assert.EndsWith(AnchorRegistryDocument.SeparatorRow + "\n", skeleton, StringComparison.Ordinal);
    }

    [Fact]
    public void TheSkeleton_SpellsItsExampleWithTheConfiguredRule()
    {
        var skeleton = AnchorRegistrySkeleton.Render(
            AnchorRegistryKind.Pending,
            new AnchorSettings { IdPrefix = "TASK", MinimumIdSegments = 4 });

        Assert.Contains("`TASK-AREA-TOPIC-DETAIL-PART4`", skeleton, StringComparison.Ordinal);
    }

    /// <summary>
    /// Two rows whose Anchor cells hold no id are told apart by the whole of each cell's text, never by its first eighty
    /// characters: two that share those eighty and differ after them stay two rows, each identified by its whole text.
    /// Red with the eighty-character identity put back.
    /// </summary>
    [Fact]
    public void TwoIdlessRowsSharingEightyCharacters_StayTwo()
    {
        var shared = new string('x', 80);
        var first = $"{shared} the first";
        var second = $"{shared} the second";
        var document = Parse(Registry($"| {first} | P1 | 🟠 OPEN | first | work | refs |", $"| ~~{second}~~ | P2 | 🟠 OPEN | second | work | refs |"));

        Assert.Equal([first, second], document.Rows.Select(row => row.Id));
        Assert.NotEqual(Rules.Identify(first), Rules.Identify(second));
        Assert.Equal(second, Rules.Identify($"~~{second}~~"));
    }

    /// <summary>
    /// A change of a registry's rows is taken out by row, each by its id: a row the change added is taken away, one it
    /// changed goes back to what it was, and one it took away is put back at the table's end - every other row left as it
    /// is, another's filed beside the change's among them, and nothing taken where none of the change's rows is in; a row
    /// another changed since, or one held twice, cannot be taken out without theirs, and nothing is - an id held twice
    /// before and after the change is weighed by all its rows, so a change of one of them is never read as none, while one
    /// the change left as it was is no change.
    /// </summary>
    /// <param name="before">The rows before the change, by a <c>|</c> of their names.</param>
    /// <param name="after">The rows the change left.</param>
    /// <param name="held">The rows the registry holds now.</param>
    /// <param name="left">The rows it is to hold once the change is taken out; none where nothing is taken out.</param>
    /// <param name="untaken">Why it cannot be; none where it can.</param>
    [Theory]
    [InlineData("open", "open|new", "open|new|other", "open|other", null)]
    [InlineData("open", "open|new", "open|other", null, null)]
    [InlineData("open|closed", "shut|closed", "shut|other|closed", "open|other|closed", null)]
    [InlineData("open|closed", "open", "open|other", "open|other|closed", null)]
    [InlineData("open", "shut", "reopened", null, "the row of 'D-AREA-TOPIC-ONE' was changed by another since the change was made, so it cannot be put back without theirs")]
    [InlineData("open", "open|new", "open|new|new", null, "a registry holds the row of 'D-AREA-TOPIC-NEW' twice, so which is the change's is not known")]
    [InlineData("open|open", "open|shut", "open|shut", null, "a registry holds the row of 'D-AREA-TOPIC-ONE' twice, so which is the change's is not known")]
    [InlineData("open|open", "open|open|new", "open|open|new", "open|open", null)]
    public void TakeOut_TakesAChangeOfTheRowsOutByRow_LeavingEveryOtherRow(string before, string after, string held, string? left, string? untaken)
    {
        static string Rows(string names) => Registry([.. names.Split('|').Select(name => name switch
        {
            "open" => OpenRow,
            "shut" => OpenRow.Replace("🟠 OPEN", "✅ CLOSED", StringComparison.Ordinal),
            "reopened" => OpenRow.Replace("first", "first, again", StringComparison.Ordinal),
            "closed" => ClosedRow,
            "new" => NewRow,
            _ => "| `D-AREA-TOPIC-OTHER` | P3 | ⏳ GATED | another's | - | - |",
        })]);

        var taken = AnchorRegistryDocument.TakeOut(Rows(held), Rows(before), Rows(after), Rules);

        Assert.Equal((left is null ? null : Rows(left), untaken), (taken.Text, taken.Untaken));
    }

    private static AnchorRegistryDocument Parse(string text) => AnchorRegistryDocument.Parse(text, Rules);

    private static string Registry(params string[] rows)
        => string.Join(
            "\n",
            ["# Registry", string.Empty, "Some prose.", string.Empty, AnchorRegistryDocument.TableHeader, AnchorRegistryDocument.SeparatorRow, .. rows, string.Empty, "Footer prose."])
            + "\n";
}
