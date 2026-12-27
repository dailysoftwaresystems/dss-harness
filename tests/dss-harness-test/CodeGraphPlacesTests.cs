using DssHarness.Core;
using DssHarness.Core.Codebase;

namespace DssHarness.Tests;

/// <summary>
/// What the places a language's tool answers with are of the graph (<see cref="CodeGraphPlaces"/>), and how a tool that counts
/// lines says them (<see cref="CodePositions"/>).
/// </summary>
public sealed class CodeGraphPlacesTests
{
    private const string Root = "/work/shop";

    private static readonly ExtractReference Call = new("toy:Caller", CodeEdgeKinds.Calls, "Square", 1);

    private static ExtractNode Node(string name, int? at) => new($"toy:{name}", CodeNodeKinds.Type, name, name, 1, 1, name) { At = at };

    /// <summary>The places of a tree of one file, whose class and its constructor stand at 6 and 20, the constructor's second part at 90.</summary>
    private static CodeGraphPlaces Places(Func<string, FileExtract?>? extractOf = null)
        => new(
            new CodeGraphTreeRoot(Root, () => StringComparer.Ordinal),
            new HashSet<string>(StringComparer.Ordinal) { "src/square.toy" },
            extractOf ?? (_ => new FileExtract([Node("Square", 6), Node("Square.new", 20), Node("Unsaid", null)]) { Surface = new ExtractSurface([], []) { Also = [new ExtractPlace("toy:Square.new", 90)] } }));

    /// <summary>
    /// A reference is bound to each declaration at the places its tool gives - two places of two declarations both, two of one
    /// declaration once, in no order of the tool's - and to what stands outside by its outside id.
    /// </summary>
    [Fact]
    public void AReference_IsBoundToEachDeclarationAtItsPlaces_Once_WhateverTheirOrder()
    {
        CodePlace[] places = [new("/elsewhere/lib.toy", 3), new($"{Root}/src/square.toy", 90), new($"{Root}/src/square.toy", 20), new($"{Root}/src/../src/square.toy", 6)];

        var (bound, unheld) = Places().Bound(Call, places, place => CodeGraphOutside.Of("lib", $"{place.At}"));
        var (again, _) = Places().Bound(Call, places.Reverse(), place => CodeGraphOutside.Of("lib", $"{place.At}"));

        Assert.Equal(["outside:lib:3", "toy:Square", "toy:Square.new"], bound.Targets!);
        Assert.Equal(bound.Targets!, again.Targets!);
        Assert.Empty(unheld);
    }

    /// <summary>
    /// A place of a linked file at which no declaration stands binds the reference to nothing and is handed back, whatever stands
    /// beside it: never the nearest, nor one of the reference's name.
    /// </summary>
    [Fact]
    public void APlaceAtWhichNoDeclarationStands_BindsNothing_AndIsHandedBack()
    {
        var place = new CodePlace($"{Root}/src/square.toy", 7);

        var (bound, unheld) = Places().Bound(Call, [place], _ => throw new InvalidOperationException("it stands in the tree"));

        Assert.Empty(bound.Targets!);
        Assert.Equal([place], unheld);
    }

    /// <summary>
    /// A file of the tree the graph does not link - one of a package installed in it - and one outside the tree whose path begins
    /// as the tree's does are no file of the graph's: named by what is outside, or by nothing.
    /// </summary>
    [Theory]
    [InlineData("/work/shop/node_modules/lib/square.toy")]
    [InlineData("/work/shop-old/src/square.toy")]
    [InlineData("/work/shop/../shop2/src/square.toy")]
    [InlineData("src/square.toy")]
    public void AFileTheGraphDoesNotLink_HoldsNoDeclarationOfIt(string file)
    {
        var (named, _) = Places().Bound(Call, [new CodePlace(file, 6)], _ => "outside:lib:Square");
        var (unnamed, unheld) = Places().Bound(Call, [new CodePlace(file, 6)], _ => null);

        Assert.Equal(["outside:lib:Square"], named.Targets!);
        Assert.Empty(unnamed.Targets!);
        Assert.Empty(unheld);
        Assert.Throws<ArgumentException>(() => Places().Bound(Call, [new CodePlace(file, 6)], _ => "toy:Square"));
    }

    /// <summary>Each file's extract is asked and put by its places once, however many references name what it declares.</summary>
    [Fact]
    public void EachFilesNodes_AreReadOnce_HoweverManyReferencesNameThem()
    {
        var asked = 0;
        var places = Places(_ =>
        {
            asked++;
            return new FileExtract([Node("Square", 6)]);
        });

        for (var time = 0; time < 100; time++)
        {
            Assert.Equal(["toy:Square"], places.Bound(Call, [new CodePlace($"{Root}/src/square.toy", 6)], _ => null).Reference.Targets!);
        }

        Assert.Equal(1, asked);
    }

    /// <summary>
    /// A line and a character are the place they are in the text, each line end of either kind one, a character past the
    /// basic plane two; and the place is that line and character again.
    /// </summary>
    [Theory]
    [InlineData(0, 0, 0)]
    [InlineData(0, 3, 3)]
    [InlineData(1, 0, 4)]
    [InlineData(1, 2, 6)]
    [InlineData(2, 1, 9)]
    [InlineData(3, 1, 11)]
    public void ALineAndACharacter_AreTheirPlaceInTheText(int line, int character, int at)
    {
        var positions = new CodePositions(_ => "a\u00e9b\n\ud83d\ude00\r\nx\ry\n");

        Assert.Equal(at, positions.At("a", line, character));
        Assert.Equal((line, character), positions.LineOf("a", at));
    }

    /// <summary>
    /// A tool that counts bytes of UTF-8, or whole characters, is read by them, a line's and the whole text's: past a letter of two
    /// bytes, one of three and one of four that is two characters of the graph's; and a place inside a letter is none.
    /// </summary>
    [Theory]
    [InlineData(CodeUnits.Utf16, 5, 9)]
    [InlineData(CodeUnits.Utf8, 10, 14)]
    [InlineData(CodeUnits.CodePoints, 4, 8)]
    public void ATool_IsReadInWhatItCountsCharactersIn(CodeUnits units, int character, int offset)
    {
        // The name 'x' stands at 9 on the second line, after one letter of each length.
        var positions = new CodePositions(_ => "abc\n\u00e9\u732b\ud83d\ude00 x\n", units: units);

        Assert.Equal((9, 9), (positions.At("a", 1, character), positions.At("a", offset)));
        Assert.Equal(((1, character), offset), (positions.LineOf("a", 9), positions.OffsetOf("a", 9)));
        Assert.Equal((10, null), (positions.At("a", 1, character + 1), positions.At("a", 1, character + 3)));

        if (units == CodeUnits.Utf8)
        {
            Assert.Equal([null, null, null], new[] { positions.At("a", 1, 1), positions.At("a", 1, 3), positions.At("a", 1, 7) });
        }
    }

    /// <summary>Reading places of a text is a step a character once, never one a place: a line of a thousand names costs what one name of it does.</summary>
    [Fact]
    public async Task ManyPlacesOfOneLine_CostWhatOneDoes()
    {
        async Task<long> Steps(int asked) => await Work.CountedAsync(() =>
        {
            var positions = new CodePositions(_ => new string('\u00e9', 1000), units: CodeUnits.Utf8);
            Assert.All(Enumerable.Range(0, asked), at => Assert.Equal(at, positions.At("a", 0, 2 * at)));
            return Task.CompletedTask;
        });

        Assert.Equal(await Steps(1), await Steps(1000));
    }

    /// <summary>A line or a character the text does not hold is no place, and the end of a text past its last line's end is one.</summary>
    [Fact]
    public void APlaceTheTextDoesNotHold_IsNone()
    {
        var positions = new CodePositions(_ => "ab\ncd\n");

        Assert.Equal([null, null, null, 6, null], new[] { positions.At("a", 0, 3), positions.At("a", 3, 0), positions.At("a", -1, 0), positions.At("a", 2, 0), positions.At("a", 2, 1) });

        // A text whose last line does not end holds none after it.
        Assert.Null(new CodePositions(_ => "ab").At("a", 1, 0));
        Assert.Null(new CodePositions(_ => string.Empty).At("a", 1, 0));
    }

    /// <summary>A tool that begins its lines otherwise says so once, and a file's text is asked once.</summary>
    [Fact]
    public void AToolsOwnLines_AreTheOnesRead_AndEachTextIsAskedOnce()
    {
        var asked = 0;
        var positions = new CodePositions(
            _ =>
            {
                asked++;
                return "ab\u2028cd";
            },
            _ => new CodeLineIndex([0L, 3L]));

        Assert.Equal((4, (1, 1)), (positions.At("a", 1, 1), positions.LineOf("a", 4)));
        Assert.Equal(1, asked);
    }
}
