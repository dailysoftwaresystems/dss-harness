using System.Text;
using DssHarness.Core.Anchors;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Platform;

namespace DssHarness.Tests;

/// <summary>
/// Taking a work item's change of one file out of a tree, by the rule its sides were kept for, each row of it over a real
/// repository whose attributes convert nothing: what the item made put back as it was, what was before it left, what
/// others did as well merged and kept, and each change that cannot be taken out without theirs said so.
/// </summary>
public sealed class OwnTakeOutTests
{
    private const string Item = "item-1";

    private const string Named = "a.txt";

    /// <summary>The file before the item's change.</summary>
    private const string Lines = "1\n2\n3\n4\n5\n6\n7\n";

    /// <summary>The file as the item's change left it: its second line.</summary>
    private const string Its = "1\ntwo\n3\n4\n5\n6\n7\n";

    /// <summary>The file with others' change on top of the item's: their sixth line.</summary>
    private const string Theirs = "1\ntwo\n3\n4\n5\nsix\n7\n";

    /// <summary>Theirs, the item's change taken out.</summary>
    private const string TheirsAlone = "1\n2\n3\n4\n5\nsix\n7\n";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// An anchor registry the item's rows changed is taken out by row, never merged as text: another item's row filed
    /// beside the item's - which a merge of the text finds in conflict, its line touching the item's - is left, and the
    /// item's taken out; a registry that holds none of the item's rows takes nothing out, and holds what it held.
    /// </summary>
    /// <param name="holdsTheItems">Whether the registry holds the item's row.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ARegistrysRows_AreTakenOutByRow_LeavingAnotherItemsFiledBesideThem(bool holdsTheItems)
    {
        const string One = "| `D-AREA-TOPIC-ONE` | P1 | OPEN | first | work | refs |";
        const string Items = "| `D-AREA-TOPIC-ITEM` | P2 | OPEN | the item's | work | refs |";
        const string Others = "| `D-AREA-TOPIC-OTHER` | P2 | OPEN | another's | work | refs |";
        static string Registry(params string[] rows) => string.Join("\n", ["# Registry", string.Empty, AnchorRegistryDocument.TableHeader, AnchorRegistryDocument.SeparatorRow, .. rows, string.Empty, "Footer."]) + "\n";
        using var kit = await Kit.MakeAsync();

        var taken = await kit.TakeOutAsync(kit.Held(holdsTheItems ? Registry(One, Items, Others) : Registry(One, Others)), kit.Sides(Registry(One), Registry(One, Items), rows: true));

        Assert.Equal((holdsTheItems, (string?)null, Registry(One, Others)), (taken.Taken, taken.Untaken, Kit.Read(taken.Holds)));
    }

    /// <summary>A tree holding what the item made is to hold what was before it; one holding what was before needs nothing.</summary>
    [Fact]
    public async Task ATreeHoldingWhatTheItemMade_IsToHoldWhatWasBefore_AndOneHoldingWhatWasBeforeNeedsNothing()
    {
        using var kit = await Kit.MakeAsync();
        var sides = kit.Sides(Lines, Its);

        var taken = await kit.TakeOutAsync(kit.Held(Its), sides);
        var already = await kit.TakeOutAsync(kit.Held(Lines), sides);

        Assert.Null(taken.Untaken);
        Assert.True(taken.Taken);
        Assert.Equal(Lines, Kit.Read(taken.Holds));
        Assert.Null(already.Untaken);
        Assert.False(already.Taken);
        Assert.Equal(Lines, Kit.Read(already.Holds));
    }

    /// <summary>
    /// Where others changed the file too, it is merged: the item's line taken out, theirs kept - and their bit, where the
    /// platform keeps one, for the item changed none.
    /// </summary>
    [Fact]
    public async Task ATreeOthersChangedToo_IsMerged_KeepingTheirLines_AndTheirBit()
    {
        using var kit = await Kit.MakeAsync();

        var taken = await kit.TakeOutAsync(kit.Held(Theirs, executable: true), kit.Sides(Lines, Its));

        Assert.Null(taken.Untaken);
        Assert.True(taken.Taken);
        Assert.Equal(TheirsAlone, Kit.Read(taken.Holds));
        Assert.Equal(kit.Permissions.KeepsExecutable, taken.Holds!.Executable);
        Assert.Equal(FileContentHash.Of(Encoding.UTF8.GetBytes(TheirsAlone)), taken.Holds.Digest);
    }

    /// <summary>The bit the item gave the file goes out with its lines, and what others did stays.</summary>
    [Fact]
    public async Task TheItemsBit_IsTakenOutWithItsLines()
    {
        using var kit = await Kit.MakeAsync();

        var taken = await kit.TakeOutAsync(kit.Held(Theirs, executable: true), kit.Sides(Lines, Its, madeExecutable: true));

        Assert.Null(taken.Untaken);
        Assert.Equal(TheirsAlone, Kit.Read(taken.Holds));
        Assert.False(taken.Holds!.Executable);
    }

    /// <summary>
    /// A merge that conflicts is untaken, saying in how many places, and so is a path whose merge attribute asks for another
    /// merge than git's own of text: neither is ever half taken out.
    /// </summary>
    [Fact]
    public async Task AConflict_OrAnotherMergeAsked_IsUntaken_SayingWhy()
    {
        using var kit = await Kit.MakeAsync();

        var conflict = await kit.TakeOutAsync(kit.Held("1\nTWO\n3\n4\n5\n6\n7\n"), kit.Sides(Lines, Its));

        Assert.Equal($"taking out {Item}'s change of '{Named}' conflicts with what else changed it, in 1 place(s)", conflict.Untaken);
        Assert.Null(conflict.Holds);

        File.WriteAllText(kit.Combine(".gitattributes"), $"* -text\n{Named} merge=binary\n");
        var binary = await kit.TakeOutAsync(kit.Held(Theirs), kit.Sides(Lines, Its));

        Assert.Equal($"{Item}'s change of '{Named}' cannot be taken out: its merge attribute is 'binary', and only git's own merge of text is offered here", binary.Untaken);
        Assert.Null(binary.Holds);
    }

    /// <summary>
    /// A side that is a link is never merged, and a change whose side is missing where others changed the file since is
    /// untaken: the file the item made and others changed, the one it took away and others made again, and the one it changed
    /// that others took away.
    /// </summary>
    [Fact]
    public async Task ALink_OrASideMissingUnderOthersWork_IsUntaken()
    {
        using var kit = await Kit.MakeAsync();
        var linked = kit.Sides(Lines, Its);

        var link = await kit.TakeOutAsync(kit.Held(Theirs), linked with { After = linked.After! with { Link = true } });
        var made = await kit.TakeOutAsync(kit.Held(Theirs), kit.Sides(null, Its));
        var tookAway = await kit.TakeOutAsync(kit.Held(Theirs), kit.Sides(Lines, null));
        var gone = await kit.TakeOutAsync(null, kit.Sides(Lines, Its));

        Assert.Equal($"{Item}'s change of '{Named}' cannot be taken out: one of its versions is a link, or is reached through one, and only files are merged", link.Untaken);
        Assert.Equal($"taking out {Item}'s change of '{Named}' conflicts with what else changed it: {Item} made the file, and others changed it since, so taking it away would take theirs too", made.Untaken);
        Assert.Equal($"taking out {Item}'s change of '{Named}' conflicts with what else changed it: {Item} took the file away, and others made one there since, so nothing both held is there to merge from", tookAway.Untaken);
        Assert.Equal($"taking out {Item}'s change of '{Named}' conflicts with what else changed it: the tree holds no file there, which others took away since", gone.Untaken);
        Assert.All(new[] { link, made, tookAway, gone }, untaken => Assert.Null(untaken.Holds));
    }

    /// <summary>A file the item took away comes back, and one it made goes.</summary>
    [Fact]
    public async Task AFileTheItemTookAway_ComesBack_AndOneItMade_Goes()
    {
        using var kit = await Kit.MakeAsync();

        var back = await kit.TakeOutAsync(null, kit.Sides(Lines, null));
        var goes = await kit.TakeOutAsync(kit.Held(Its), kit.Sides(null, Its));

        Assert.Null(back.Untaken);
        Assert.True(back.Taken);
        Assert.Equal(Lines, Kit.Read(back.Holds));
        Assert.Null(goes.Untaken);
        Assert.True(goes.Taken);
        Assert.Null(goes.Holds);
    }

    /// <summary>Two changes of one file are taken out newest first, each over what taking out the one after it left.</summary>
    [Fact]
    public async Task TwoChangesOfAFile_AreTakenOutNewestFirst()
    {
        using var kit = await Kit.MakeAsync();

        var taken = await kit.TakeOutAsync(kit.Held("c\n"), kit.Sides("b\n", "c\n"), kit.Sides("a\n", "b\n"));

        Assert.Null(taken.Untaken);
        Assert.Equal("a\n", Kit.Read(taken.Holds));
    }

    /// <summary>A repository whose attributes convert nothing, and the run's own files each side and each tree's file is kept in.</summary>
    private sealed class Kit : IDisposable
    {
        private readonly TempDirectory _tree = new();

        private readonly TempDirectory _own = new();

        private Kit()
        {
        }

        public HarnessFactory Harness { get; } = new();

        public IFilePermissions Permissions => Harness.FilePermissions;

        public static async Task<Kit> MakeAsync()
        {
            var kit = new Kit();
            await kit.Harness.InitializeGitRepositoryAsync(kit._tree.Path, Token);
            File.WriteAllText(kit.Combine(".gitattributes"), "* -text\n");
            return kit;
        }

        public string Combine(string name) => Path.Combine(_tree.Path, name);

        /// <summary>The item's sides of the file, as a fold of it kept them: what was before and what it made, null for none.</summary>
        public ItemFileSides Sides(string? before, string? after, bool madeExecutable = false, bool rows = false)
            => new(Named, Side(before, executable: false), Side(after, madeExecutable), "a1", Fold: "f1", Partly: false, OwnerKnown: true, rows);

        /// <summary>What the tree holds, kept as a file of the run's own; null for no file.</summary>
        public ViewFile? Held(string? text, bool executable = false)
            => text is null ? null : new ViewFile(Kept(text), Digest(text), executable && Permissions.KeepsExecutable);

        public Task<TakenOut> TakeOutAsync(ViewFile? held, params ItemFileSides[] newestFirst)
            => new OwnTakeOut(Harness.GitClient, Harness.FileSystem, Harness.FilePermissions)
                .OfAsync(_tree.Path, Item, Named, held, newestFirst, new AnchorIdRules("D", 3), Directory.CreateDirectory(Path.Combine(_own.Path, "scratch")).FullName, Token);

        public static string? Read(ViewFile? file) => file is null ? null : File.ReadAllText(file.File);

        public void Dispose()
        {
            _tree.Dispose();
            _own.Dispose();
        }

        private ItemSide? Side(string? text, bool executable) => text is null ? null : new ItemSide(Kept(text), Digest(text), executable, Link: false);

        private static string Digest(string text) => FileContentHash.Of(Encoding.UTF8.GetBytes(text));

        private string Kept(string text)
        {
            var file = Path.Combine(_own.Path, Guid.NewGuid().ToString("N"));
            File.WriteAllBytes(file, Encoding.UTF8.GetBytes(text));
            return file;
        }
    }
}
