using DssHarness.Core.Mutations;

namespace DssHarness.Tests;

/// <summary>
/// The arms registry's grammar, golden: each shape it reads, read whole, and each it refuses, refused with its line and
/// a sentence saying why - every problem at once, since a registry is fixed by reading what is wrong with it.
/// </summary>
public sealed class MutationRegistryParserTests
{
    private const string TestRedArm = "A | charge | src/charge.cpp | texts/charge.before | texts/charge.after | TEST-RED | fixture | fixture | 5 | texts/charge.diag | the charge is what the count says";

    private const string BuildRedArm = "A | private-ctor | src/cost.hpp | texts/ctor.before | texts/ctor.after | BUILD-RED | fixture | - | 0 | PAIRED-CONTROL | only the mint builds one";

    /// <summary>
    /// A registry's text is its lines however each ends - a line feed, a carriage return and a line feed, or a carriage
    /// return alone - so a line number names the line an editor shows; the empty one after a last line ending is a
    /// blank line, read as nothing.
    /// </summary>
    [Fact]
    public void ARegistrysText_IsItsLines_HoweverEachEnds()
    {
        Assert.Equal(["# arms", TestRedArm, "C | charge | Fixture.Charge | reddens", ""], MutationRegistryParser.Lines($"# arms\r\n{TestRedArm}\rC | charge | Fixture.Charge | reddens\n"));

        var reading = MutationRegistryParser.Parse(MutationRegistryParser.Lines($"# arms\r{TestRedArm}\r\nC | charge | Fixture.Charge | reddens\n"), null);

        Assert.True(reading.Valid, string.Join("; ", reading.Problems));
        Assert.Equal(2, Assert.Single(reading.Registry.Arms).Line);
    }

    /// <summary>
    /// Every row it reads, in one registry: comments and blank lines passed over, each field trimmed, a why holding a
    /// '|' or a '#' kept whole, since the last field takes the rest of the line, and each arm's rows gathered under it,
    /// in the order they are declared.
    /// </summary>
    [Fact]
    public void EveryRowItReads_IsReadWhole_UnderItsArm()
    {
        var reading = Parse(
            "# the arms of a small library",
            "",
            "   " + TestRedArm + "   ",
            "C | charge | Fixture.TheChargeMatchesTheCount | the charge reddens | and says so",
            "C|charge|Fixture.TheChargeIsReadTwice|the second reader # not a comment",
            "G | charge | Neighbour.StaysGreen | untouched",
            "M | charge | src/charge.hpp | texts/charge-header.before | texts/charge-header.after | the declaration moves with it",
            "S | charge | linux-gcc, win-msvc gate | where the charge is built",
            BuildRedArm,
            "B | private-ctor | texts/ctor-control.before | texts/ctor-control.after | the public spelling builds");

        Assert.Empty(reading.Problems);
        Assert.True(reading.Valid);

        var charge = Assert.Single(reading.Registry.Arms, arm => arm.Id == "charge");

        Assert.Equal(3, charge.Line);
        Assert.Equal(new MutationSite("src/charge.cpp", "texts/charge.before", "texts/charge.after", 3), charge.Own);
        Assert.Equal(RedKind.TestRed, charge.Kind);
        Assert.Equal(("fixture", "fixture", 5, "texts/charge.diag"), (charge.Target, charge.Runner, charge.Cases, charge.Diagnostic));
        Assert.Equal("the charge is what the count says", charge.Why);
        Assert.Equal(["Fixture.TheChargeMatchesTheCount", "Fixture.TheChargeIsReadTwice"], charge.Reds);
        Assert.Equal(["Neighbour.StaysGreen"], charge.Greens);
        Assert.Equal([new MutationSite("src/charge.hpp", "texts/charge-header.before", "texts/charge-header.after", 7)], charge.Coupled);
        Assert.Equal(["src/charge.cpp", "src/charge.hpp"], charge.Sites.Select(site => site.Site));
        Assert.Equal(["linux-gcc", "win-msvc", "gate"], charge.Scope?.Legs);
        Assert.Equal(8, charge.Scope?.Line);
        Assert.Null(charge.Control);

        var ctor = Assert.Single(reading.Registry.Arms, arm => arm.Id == "private-ctor");

        Assert.Equal(RedKind.BuildRed, ctor.Kind);
        Assert.Equal((MutationRegistryParser.NoRunner, 0, MutationRegistryParser.PairedControlToken), (ctor.Runner, ctor.Cases, ctor.Diagnostic));
        Assert.Equal(new PairedControl("texts/ctor-control.before", "texts/ctor-control.after", 10), ctor.Control);
        Assert.Empty(ctor.Reds);
        Assert.Null(ctor.Scope);
        Assert.Equal(["charge", "private-ctor"], reading.Registry.Arms.Select(arm => arm.Id));
    }

    /// <summary>A row's last field takes the rest of its line, '|' and all.</summary>
    [Fact]
    public void TheLastField_TakesTheRestOfTheLine()
    {
        var reading = Parse(TestRedArm + " | and more | still the why", "C | charge | Fixture.A | why");

        Assert.Empty(reading.Problems);
        Assert.Equal("the charge is what the count says | and more | still the why", reading.Registry.Arms[0].Why);
    }

    /// <summary>
    /// Each way one row is wrong, refused with its line and why. The rows a mutation harness of a repository's own once
    /// needed and this derives are each refused naming what took their place.
    /// </summary>
    [Theory]
    [InlineData("Z | charge | x", "line 3: 'Z' is no row this registry reads, which are A, C, G, B, M and S")]
    [InlineData("R | . | . | arms | Release | texts | why", "line 3: an R row is not read: each leg is swept in copies of its own tree")]
    [InlineData("X | .git | why", "line 3: an X row is not read: a worker copy carries what sync carries")]
    [InlineData("I | CMAKE_BUILD_TYPE | build | why", "line 3: an I row is not read: a worker configures as its leg's variant does")]
    [InlineData("F | googletest | build/_deps | why", "line 3: an F row is not read: the dependency sources the leg's own build fetched are read from its CMake cache")]
    [InlineData("T | charge | charge.cpp | why", "line 3: a T row is not read: what must rebuild is read from ninja's records")]
    [InlineData("C | charge | Fixture.A", "line 3: a C row has 3 field(s), expected 4: C | arm | case | why")]
    [InlineData("C | charge |  | why", "line 3: a C row's case is empty")]
    [InlineData("C | nobody | Fixture.A | why", "line 3: a C row names arm 'nobody', which no A row above it declares")]
    [InlineData("C | charge | Fixture.Case\u0007 | why", "line 3: case 'Fixture.Case\u0007' holds a control character")]
    [InlineData("C | charge | Fixture.TheChargeMatchesTheCount | again", "line 3: arm 'charge' declares case 'Fixture.TheChargeMatchesTheCount' red twice")]
    [InlineData("G | charge | Fixture.TheChargeMatchesTheCount | why", "line 3: arm 'charge' declares case 'Fixture.TheChargeMatchesTheCount' both red and green")]
    [InlineData("B | charge | texts/b.before | texts/b.after | why", "line 3: arm 'charge' is TEST-RED and carries a B row: a paired positive control belongs to a BUILD-RED arm")]
    [InlineData("M | charge | /etc/passwd | texts/m.before | texts/m.after | why", "line 3: site '/etc/passwd' is absolute")]
    [InlineData("S | charge | , , | why", "line 3: the S row of arm 'charge' names no leg or leg set")]
    public void ARowThatCannotBeRead_IsRefusedWithItsLine(string row, string expected)
    {
        var reading = Parse(TestRedArm, "C | charge | Fixture.TheChargeMatchesTheCount | why", row);

        Assert.False(reading.Valid);
        Assert.Contains(reading.Problems, problem => problem.StartsWith(expected, StringComparison.Ordinal));
    }

    /// <summary>Each way an A row is wrong, refused with its line and why.</summary>
    [Theory]
    [InlineData("A | x | src/a.cpp | t/a.b | t/a.a | TEST-RED | fx | fx | 1 | t/a.d", "line 1: an A row has 10 field(s), expected 11")]
    [InlineData("A | x | src/a.cpp | t/a.b | t/a.a | TEST-RED | fx | fx | 1 | t/a.d |  ", "line 1: an A row's why is empty")]
    [InlineData("A | x y | src/a.cpp | t/a.b | t/a.a | TEST-RED | fx | fx | 1 | t/a.d | why", "line 1: arm id 'x y' holds a character outside [A-Za-z0-9_-]")]
    [InlineData("A | x | src/a b.cpp | t/a.b | t/a.a | TEST-RED | fx | fx | 1 | t/a.d | why", "line 1: site 'src/a b.cpp' holds a character outside [A-Za-z0-9_./-]")]
    [InlineData("A | x | /src/a.cpp | t/a.b | t/a.a | TEST-RED | fx | fx | 1 | t/a.d | why", "line 1: site '/src/a.cpp' is absolute")]
    [InlineData("A | x | src/../a.cpp | t/a.b | t/a.a | TEST-RED | fx | fx | 1 | t/a.d | why", "line 1: site 'src/../a.cpp' climbs out with '..'")]
    [InlineData("A | x | src/ | t/a.b | t/a.a | TEST-RED | fx | fx | 1 | t/a.d | why", "line 1: site 'src/' ends in a slash")]
    [InlineData("A | x | src/./a.cpp | t/a.b | t/a.a | TEST-RED | fx | fx | 1 | t/a.d | why", "line 1: site 'src/./a.cpp' holds an empty or '.' segment")]
    [InlineData("A | x | src//a.cpp | t/a.b | t/a.a | TEST-RED | fx | fx | 1 | t/a.d | why", "line 1: site 'src//a.cpp' holds an empty or '.' segment")]
    [InlineData("A | x | src/a.cpp | ../a.b | t/a.a | TEST-RED | fx | fx | 1 | t/a.d | why", "line 1: before '../a.b' climbs out with '..'")]
    [InlineData("A | x | src/a.cpp | t/a.b | t/a.a | TEST-RED | fx | fx | 1 | t/a d | why", "line 1: diag 't/a d' holds a character")]
    [InlineData("A | x | src/a.cpp | t/a.b | t/a.a | test-red | fx | fx | 1 | t/a.d | why", "line 1: red kind 'test-red' is neither TEST-RED nor BUILD-RED")]
    [InlineData("A | x | src/a.cpp | t/a.b | t/a.a | TEST-RED | f x | fx | 1 | t/a.d | why", "line 1: target 'f x' holds a character a CMake target cannot")]
    [InlineData("A | x | src/a.cpp | t/a.b | t/a.a | TEST-RED | fx | f/x | 1 | t/a.d | why", "line 1: runner 'f/x' holds a character a CMake target cannot")]
    [InlineData("A | x | src/a.cpp | t/a.b | t/a.a | TEST-RED | fx | fx | -1 | t/a.d | why", "line 1: case count '-1' is not a whole number")]
    [InlineData("A | x | src/a.cpp | t/a.b | t/a.a | TEST-RED | fx | fx | 99999999999 | t/a.d | why", "line 1: case count '99999999999' is not a whole number")]
    [InlineData("A | x | src/a.cpp | t/a.b | t/a.a | TEST-RED | fx | fx | 1 | PAIRED-CONTROL | why", "line 1: arm 'x' is TEST-RED and its diag is PAIRED-CONTROL")]
    [InlineData("A | x | src/a.cpp | t/a.b | t/a.a | TEST-RED | fx | fx | 0 | t/a.d | why", "line 1: arm 'x' is TEST-RED and declares 0 cases")]
    [InlineData("A | x | src/a.cpp | t/a.b | t/a.a | TEST-RED | fx | - | 1 | t/a.d | why", "line 1: arm 'x' is TEST-RED and names no runner")]
    [InlineData("A | x | src/a.cpp | t/a.b | t/a.a | TEST-RED | fx | fx | 1 | t/a.d | why", "line 1: arm 'x' is TEST-RED and declares no C row")]
    [InlineData("A | x | src/a.cpp | t/a.b | t/a.a | BUILD-RED | fx | - | 0 | PAIRED-CONTROL | why", "line 1: arm 'x' is BUILD-RED and has no B row")]
    [InlineData("A | x | src/a.cpp | t/a.b | t/a.a | BUILD-RED | fx | - | 0 | t/a.d | why", "line 1: arm 'x' is BUILD-RED and its diag is not PAIRED-CONTROL")]
    [InlineData("A | x | src/a.cpp | t/a.b | t/a.a | BUILD-RED | fx | - | 3 | PAIRED-CONTROL | why", "line 1: arm 'x' is BUILD-RED and declares 3 case(s): nothing runs")]
    [InlineData("A | x | src/a.cpp | t/a.b | t/a.a | BUILD-RED | fx | fx | 0 | PAIRED-CONTROL | why", "line 1: arm 'x' is BUILD-RED and names runner 'fx': nothing runs, so its runner is '-'")]
    public void AnArmThatCannotBeRead_IsRefusedWithItsLine(string row, string expected)
    {
        var reading = Parse(row);

        Assert.False(reading.Valid);
        Assert.Contains(reading.Problems, problem => problem.StartsWith(expected, StringComparison.Ordinal));
    }

    /// <summary>
    /// An arm prove-affected-tests alone reads leaves out its target, runner, cases and diag, each '-': it is read whole,
    /// its C and G rows by test, nothing of the four kept but the mark, and its diag cited by no row - so a text directory
    /// holding no diag of it is whole.
    /// </summary>
    [Fact]
    public void AnArmThatLeavesOutItsTargetRunnerCasesAndDiag_IsOneTheProofAloneReads()
    {
        var reading = MutationRegistryParser.Parse(
            [
                "A | report-total | src/report.cs | texts/total.before | texts/total.after | TEST-RED | - | - | - | - | the total is the sum",
                "C | report-total | Shop.Tests.ReportTests.TheTotal_IsTheSum | reddens",
                "G | report-total | Shop.Tests.PriceTests.APrice_IsItsOwn | stays green",
            ],
            new TextDirectoryListing("texts", ["total.after", "total.before"]));

        Assert.Empty(reading.Problems);

        var arm = Assert.Single(reading.Registry.Arms);

        Assert.True(arm.OnlyProved);
        Assert.Equal(RedKind.TestRed, arm.Kind);
        Assert.Equal(("-", "-", 0, "-"), (arm.Target, arm.Runner, arm.Cases, arm.Diagnostic));
        Assert.Equal(["Shop.Tests.ReportTests.TheTotal_IsTheSum"], arm.Reds);
        Assert.Equal(["Shop.Tests.PriceTests.APrice_IsItsOwn"], arm.Greens);
        Assert.False(Parse(TestRedArm, "C | charge | Fixture.Charge | reddens").Registry.Arms[0].OnlyProved);
    }

    /// <summary>
    /// An arm that leaves out some of the four is its line's problem, and so is a BUILD-RED arm that leaves out all of them:
    /// the proof judges the tests an arm reddens.
    /// </summary>
    [Theory]
    [InlineData(
        "A | x | src/a.cs | t/a.b | t/a.a | TEST-RED | - | - | - | t/a.d | why",
        "line 1: arm 'x' leaves out some of its target, runner, cases and diag: an arm prove-affected-tests alone reads gives '-' for "
        + "all four, and one check-mutations sweeps for none of target, cases and diag")]
    [InlineData(
        "A | x | src/a.cs | t/a.b | t/a.a | TEST-RED | fx | fx | - | t/a.d | why",
        "line 1: arm 'x' leaves out some of its target, runner, cases and diag: an arm prove-affected-tests alone reads gives '-' for "
        + "all four, and one check-mutations sweeps for none of target, cases and diag")]
    [InlineData(
        "A | x | src/a.cs | t/a.b | t/a.a | TEST-RED | - | fx | - | - | why",
        "line 1: arm 'x' leaves out some of its target, runner, cases and diag: an arm prove-affected-tests alone reads gives '-' for "
        + "all four, and one check-mutations sweeps for none of target, cases and diag")]
    [InlineData(
        "A | x | src/a.cs | t/a.b | t/a.a | BUILD-RED | - | - | - | - | why",
        "line 1: arm 'x' is BUILD-RED and leaves out its target, runner, cases and diag: prove-affected-tests judges the tests an arm "
        + "reddens, so an arm it alone reads is TEST-RED")]
    public void AnArmThatLeavesOutSomeOfTheFour_OrIsBuildRed_IsRefusedAtItsLine(string row, string expected)
    {
        var reading = Parse(row, "C | x | Fixture.A | why");

        Assert.Contains(expected, reading.Problems);
    }

    /// <summary>What a BUILD-RED arm cannot carry - a C, G, M or second B row - is refused at the row, with its line.</summary>
    [Theory]
    [InlineData("C | private-ctor | Fixture.A | why", "line 3: arm 'private-ctor' is BUILD-RED and carries a C row: nothing runs, so no case can redden")]
    [InlineData("G | private-ctor | Fixture.A | why", "line 3: arm 'private-ctor' is BUILD-RED and carries a G row: nothing runs, so no case can stay green")]
    [InlineData(
        "M | private-ctor | src/other.hpp | t/m.before | t/m.after | why",
        "line 3: arm 'private-ctor' is BUILD-RED and carries an M row for a file that is not its own: its paired control is its own site with "
        + "one text replaced, so an edit of another file, which the control does not undo, would make the control's build prove nothing")]
    [InlineData("B | private-ctor | t/c2.before | t/c2.after | why", "line 3: arm 'private-ctor' has a second B row, the first at line 2")]
    public void WhatABuildRedArmCannotCarry_IsRefusedAtTheRow(string row, string expected)
    {
        var reading = Parse(BuildRedArm, "B | private-ctor | t/c.before | t/c.after | why", row);

        Assert.Contains(reading.Problems, problem => problem.StartsWith(expected, StringComparison.Ordinal));
    }

    /// <summary>
    /// An M row naming a file its arm already mutates - its own, or another M row's - is a further text of that file, kept
    /// under the row that first names it in the order declared, and no site of its own: a mutant that is several places
    /// of one file is one edit of it. A BUILD-RED arm carries one for its own file, which its paired control rewrites whole.
    /// </summary>
    [Fact]
    public void AnMRowNamingAFileItsArmAlreadyMutates_IsAFurtherTextOfThatFile()
    {
        var reading = Parse(
            TestRedArm,
            "C | charge | Fixture.A | why",
            "M | charge | src/charge.cpp | t/second.before | t/second.after | the second site of the same file",
            "M | charge | src/other.cpp | t/other.before | t/other.after | another file",
            "M | charge | src/charge.cpp | t/third.before | t/third.after | the third site of the arm's own file",
            "M | charge | src/other.cpp | t/other2.before | t/other2.after | the second site of the other file",
            BuildRedArm,
            "B | private-ctor | t/c.before | t/c.after | why",
            "M | private-ctor | src/cost.hpp | t/ctor2.before | t/ctor2.after | the second site of its own file");

        Assert.Empty(reading.Problems);

        var charge = reading.Registry.Arms[0];

        Assert.Equal(["src/charge.cpp", "src/other.cpp"], charge.Sites.Select(site => site.Site));
        Assert.Equal(
            [new SiteText("texts/charge.before", "texts/charge.after", 1), new SiteText("t/second.before", "t/second.after", 3), new SiteText("t/third.before", "t/third.after", 5)],
            charge.Own.Texts);
        Assert.Equal(
            [new SiteText("t/other.before", "t/other.after", 4), new SiteText("t/other2.before", "t/other2.after", 6)],
            Assert.Single(charge.Coupled).Texts);
        Assert.Equal(
            [new SiteText("texts/ctor.before", "texts/ctor.after", 7), new SiteText("t/ctor2.before", "t/ctor2.after", 9)],
            reading.Registry.Arms[1].Own.Texts);
        Assert.Empty(reading.Registry.Arms[1].Coupled);
    }

    /// <summary>
    /// An id is unique ignoring case, since an arm's records are kept under it and two ids one file system reads as one
    /// would write each other's; a second S row and a row above its arm's are refused too.
    /// </summary>
    [Fact]
    public void AnIdDeclaredTwice_IgnoringCase_AndRowsThatRepeatOrPrecede_AreRefused()
    {
        var reading = Parse(
            "C | charge | Fixture.Early | above its arm",
            TestRedArm,
            "C | charge | Fixture.A | why",
            "S | charge | linux-gcc | why",
            "S | charge | win-msvc | why",
            TestRedArm.Replace("A | charge", "A | CHARGE", StringComparison.Ordinal));

        Assert.Equal(
            [
                "line 1: a C row names arm 'charge', which no A row above it declares: a row for an arm nobody declared is refused, never passed over",
                "line 5: arm 'charge' has a second S row, the first at line 4: one row names every leg it runs on",
                "line 6: arm 'CHARGE' is declared twice, first at line 2 as 'charge'",
            ],
            reading.Problems);
    }

    /// <summary>
    /// An M row's site is compared with the files its arm already mutates as the tree's own file system compares names: one
    /// differing only in the case of its letters is the same file where that folds case - and refused, naming the spelling
    /// the arm already mutates it under and its line, since a further site of a file is spelt as its first row spells it,
    /// the one spelling held to the tree's - and another file where it does not.
    /// </summary>
    [Fact]
    public void AnMRowsSite_IsComparedAsTheTreesFileSystemComparesNames()
    {
        string[] rows =
        [
            TestRedArm,
            "C | charge | Fixture.A | why",
            "M | charge | SRC/Charge.cpp | t/m.before | t/m.after | why",
            "M | charge | src/other.cpp | t/m2.before | t/m2.after | why",
            "M | charge | src/Other.cpp | t/m3.before | t/m3.after | why",
        ];

        var folding = MutationRegistryParser.Parse(rows, texts: null, StringComparer.OrdinalIgnoreCase);
        var exact = MutationRegistryParser.Parse(rows, texts: null, StringComparer.Ordinal);

        Assert.Equal(
            [
                "line 3: arm 'charge' names 'SRC/Charge.cpp', the file it already mutates as 'src/charge.cpp' at line 1: a further site of a file is spelt as the arm's first row for it spells it",
                "line 5: arm 'charge' names 'src/Other.cpp', the file it already mutates as 'src/other.cpp' at line 4: a further site of a file is spelt as the arm's first row for it spells it",
            ],
            folding.Problems);
        Assert.Equal(["src/charge.cpp", "src/other.cpp"], folding.Registry.Arms[0].Sites.Select(site => site.Site));
        Assert.Empty(exact.Problems);
        Assert.Equal(["src/charge.cpp", "SRC/Charge.cpp", "src/other.cpp", "src/Other.cpp"], exact.Registry.Arms[0].Sites.Select(site => site.Site));
        Assert.Empty(MutationRegistryParser.Parse(rows, texts: null).Problems);
    }

    /// <summary>
    /// The rows of an arm whose A row was refused are passed over, not refused again for naming no arm: one mistake is
    /// one problem.
    /// </summary>
    [Fact]
    public void TheRowsOfARefusedArm_AreNotRefusedAgain()
    {
        var reading = Parse(
            "A | bad id | src/a.cpp | t/a.b | t/a.a | TEST-RED | fx | fx | 1 | t/a.d | why",
            "C | bad id | Fixture.A | why",
            "A | blank | src/a.cpp | t/a.b | t/a.a | TEST-RED | fx | fx | 1 | t/a.d | ",
            "C | blank | Fixture.A | why");

        Assert.Equal(
            ["line 1: arm id 'bad id' holds a character outside [A-Za-z0-9_-]", "line 3: an A row's why is empty"],
            reading.Problems);
    }

    /// <summary>A registry declaring no arm is refused: an empty one would report every arm behaving as declared while holding none.</summary>
    [Fact]
    public void ARegistryOfNoArm_IsRefused()
    {
        var reading = Parse("# nothing yet", "");

        Assert.Equal(
            ["the registry declares no A row: an empty one would report every arm behaving as declared while holding none"],
            reading.Problems);
    }

    /// <summary>
    /// Every file in the text directory must be cited by some row - before, after, a diag or a control's texts - and one
    /// that is not is named: a mutation text nobody drives. A text directory that is not there, or holds nothing, is
    /// refused too; with none configured, nothing is checked.
    /// </summary>
    [Fact]
    public void EveryFileInTheTextDirectory_MustBeCited()
    {
        string[] rows =
        [
            "A | charge | src/charge.cpp | texts/charge.before | texts/charge.after | TEST-RED | fixture | fixture | 5 | texts/charge.diag | why",
            "C | charge | Fixture.A | why",
            BuildRedArm,
            "B | private-ctor | texts/control.before | texts/control.after | why",
        ];

        var cited = MutationRegistryParser.Parse(
            rows,
            new TextDirectoryListing("texts", ["charge.before", "charge.after", "charge.diag", "ctor.before", "ctor.after", "control.before", "control.after"]));
        var uncited = MutationRegistryParser.Parse(rows, new TextDirectoryListing("texts", ["charge.before", "orphan.after", "Charge.diag"]));

        Assert.Empty(cited.Problems);
        Assert.Equal(
            [
                "'texts/Charge.diag' is in the text directory and no row cites it: a mutation text nobody drives",
                "'texts/orphan.after' is in the text directory and no row cites it: a mutation text nobody drives",
            ],
            uncited.Problems);
        Assert.Equal(
            ["the text directory 'texts' is not a directory, so whether every text in it is cited cannot be read"],
            MutationRegistryParser.Parse(rows, new TextDirectoryListing("texts", null)).Problems);
        Assert.Equal(["the text directory 'texts' holds no file"], MutationRegistryParser.Parse(rows, new TextDirectoryListing("texts", [])).Problems);

        // One a sync withholds is no text: a directory of them alone is said as that, and beside texts it is passed over.
        Assert.Equal(
            ["the text directory 'texts' holds no file a copy of the tree would: a sync withholds each of the 2 in it"],
            MutationRegistryParser.Parse(rows, new TextDirectoryListing("texts", []) { Withheld = 2 }).Problems);
        Assert.Empty(MutationRegistryParser.Parse(
            rows,
            new TextDirectoryListing("texts", ["charge.before", "charge.after", "charge.diag", "ctor.before", "ctor.after", "control.before", "control.after"]) { Withheld = 1 }).Problems);
        Assert.Empty(MutationRegistryParser.Parse(rows, null).Problems);
    }

    /// <summary>Every problem is reported at once, in the order a reader meets them, each with its line.</summary>
    [Fact]
    public void EveryProblem_IsReportedAtOnce()
    {
        var reading = Parse(
            "A | x | /a.cpp | t/a.b | t/a.a | TEST-RED | fx | fx | many | t/a.d | why",
            "Q | x",
            "C | y | Fixture.A | why");

        Assert.Equal(
            [
                "line 1: site '/a.cpp' is absolute: a row names a path relative to the repository root",
                "line 1: case count 'many' is not a whole number",
                "line 2: 'Q' is no row this registry reads, which are A, C, G, B, M and S",
                "line 3: a C row names arm 'y', which no A row above it declares: a row for an arm nobody declared is refused, never passed over",
                "line 1: arm 'x' is TEST-RED and declares no C row: an arm names the cases its mutation must redden",
            ],
            reading.Problems);
    }

    /// <summary>A path a row names is a file relative to the repository root, spelled one way everywhere.</summary>
    [Theory]
    [InlineData("src/a.cpp", null)]
    [InlineData(".harness-config/runner/actions/m/texts/a.before", null)]
    [InlineData("a", null)]
    [InlineData("src\\a.cpp", "holds a character outside [A-Za-z0-9_./-]")]
    [InlineData("C:/a.cpp", "holds a character outside [A-Za-z0-9_./-]")]
    [InlineData("/a.cpp", "is absolute: a row names a path relative to the repository root")]
    [InlineData("src/", "ends in a slash: a row names a file, never a directory")]
    [InlineData("..", "climbs out with '..': a row never names anything outside the repository")]
    [InlineData("./a.cpp", "holds an empty or '.' segment: a row spells each file one way, as the text directory's listing does")]
    public void PathProblem_SaysWhatIsWrongWithAPath(string path, string? expected)
        => Assert.Equal(expected, MutationRegistryParser.PathProblem(path));

    private static MutationRegistryReading Parse(params string[] lines) => MutationRegistryParser.Parse(lines, texts: null);
}
