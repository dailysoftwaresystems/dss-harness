using DssHarness.Core.Codebase;
using DssHarness.Core.Orchestration.Flow;

namespace DssHarness.Tests;

/// <summary>
/// What a work item changed itself, in the codebase graph's words (<see cref="ItemAffected.Affecting"/>): each kind of its
/// changes on purpose, a doubt never taken for nothing, and what each part of it changed was before that part.
/// </summary>
public sealed class ItemAffectedTests
{
    private const string Cart = CodebaseAffectedDoubtTests.Cart;
    private const string Shop = CodebaseAffectedDoubtTests.Shop;

    private static readonly AffectedTree Tree = AffectedTree.Of([.. CodebaseAffectedDoubtTests.Projects, (Cart, "public class Cart { public void Add() { } }\nnamespace Boxes { public class Box { } }\n")]);

    /// <summary>
    /// Each declaration the item changed is a change of it, by its id, as often as its parts changed it - folded or not,
    /// its owner known or not, its fold cut off or not: each counts for what is tested.
    /// </summary>
    [Fact]
    public void EachDeclaration_IsAChangeOfIt_AsOftenAsItsPartsChangedIt()
    {
        var own = Own(
            declarations:
            [
                new ItemDeclaration("csharp:Cart.Add()", CodeNodeKinds.Member, "Cart.Add", CodeChanges.Changed, Cart, "csharp:Cart", "builder", "1", Partly: true, OwnerKnown: true),
                new ItemDeclaration("csharp:Cart.Add()", CodeNodeKinds.Member, "Cart.Add", CodeChanges.Changed, Cart, "csharp:Cart", "builder", null, Partly: false, OwnerKnown: false),
            ]);

        var (changes, before, untold) = ItemAffected.Affecting(own, Tree.Queries);

        Assert.Equal([new GraphAffecting(Cart) { Id = "csharp:Cart.Add()" }, new GraphAffecting(Cart) { Id = "csharp:Cart.Add()" }], changes);
        Assert.Empty(before);
        Assert.Empty(untold);
    }

    /// <summary>
    /// Each file the item changed that no declaration tells is a change of the file, whatever of it changed - lines outside
    /// every declaration, a file that declares nothing, a binary one, one no graph lists, its layout alone, its mode, an
    /// anchor registry's rows: what imports or takes it in is reached by that, and nothing of it is left out.
    /// </summary>
    [Fact]
    public void EachFile_IsAChangeOfTheFile_WhateverOfItChanged()
    {
        var own = Own(files: [.. FlowOwnFile.Kinds.Select((kind, at) => new ItemFile($"f{at}.txt", CodeChanges.Changed, kind, "it is so", at % 2 == 0 ? "1" : null, at % 3 == 0, at % 2 == 1))]);

        var (changes, before, untold) = ItemAffected.Affecting(own, Tree.Queries);

        Assert.Equal([.. FlowOwnFile.Kinds.Select((_, at) => new GraphAffecting($"f{at}.txt"))], changes);
        Assert.Empty(before);
        Assert.Empty(untold);
    }

    /// <summary>
    /// Of a part whose code the graph compared, what changed is what that says alone: a declaration only a comment of whose
    /// changed is none, and a file no graph lists is still a change of the file.
    /// </summary>
    [Fact]
    public void WhatTheGraphComparedOfAPart_IsWhatChanged_AndNotItsLines()
    {
        var add = new GraphAffecting(Cart) { Id = "csharp:Cart.Add()", Part = GraphAffecting.Own };
        var own = Own(
            declarations:
            [
                new ItemDeclaration("csharp:Cart", CodeNodeKinds.Type, "Cart", CodeChanges.Changed, Cart, null, "builder", "1", Partly: false, OwnerKnown: true) { Compared = true },
                new ItemDeclaration("csharp:Boxes.Box", CodeNodeKinds.Type, "Boxes.Box", CodeChanges.Changed, Cart, null, "builder", "2", Partly: false, OwnerKnown: true),
            ],
            files:
            [
                new ItemFile(Cart, CodeChanges.Changed, CodeFileChanges.Outside, "it is so", "1", Partly: false, OwnerKnown: true) { Compared = true },
                new ItemFile("notes.txt", CodeChanges.Changed, CodeFileChanges.Unlisted, "it is so", "1", Partly: false, OwnerKnown: true) { Compared = true },
            ],
            before: [new ItemBefore(Tree.Before(Tree, add), null, "1")]);

        Assert.Equal([add, new GraphAffecting(Cart) { Id = "csharp:Boxes.Box" }, new GraphAffecting("notes.txt")], ItemAffected.Affecting(own, Tree.Queries).Changes);
    }

    /// <summary>
    /// A doubt of a file never means nothing changed there: it is a change of the file and of all the view says it declares -
    /// but a namespace, which holds what other files declare too - and is said, every test of what builds it and of what is built on that chosen.
    /// </summary>
    [Fact]
    public void ADoubtOfAFile_IsAChangeOfAllItDeclares_AndRunsEveryTestOfItsProjects()
    {
        var own = Own(doubts: [new ItemDoubt(Cart, "its side could not be kept", "2", "a1")]);

        var (changes, before, untold) = ItemAffected.Affecting(own, Tree.Queries);

        Assert.Equal(new GraphAffecting(Cart), changes[0]);
        Assert.All(changes, change => Assert.Equal(Cart, change.Path));
        Assert.Equal(["csharp:Boxes.Box", "csharp:Cart", "csharp:Cart.Add()"], changes.Skip(1).Select(change => change.Id!).Order(StringComparer.Ordinal));
        Assert.Empty(before);
        Assert.Equal([(GraphAffectedDoubts.Untold, Cart, "its side could not be kept")], untold.Select(doubt => (doubt.Kind, doubt.Path, doubt.Why)));

        var affected = CodebaseAffected.Of(Tree.Queries, changes, [Tree.Before(Tree, [.. changes])], untold);

        Assert.Equal(["csharp:ShopTests.Shops()"], AffectedTree.Named(affected.Tests));
        Assert.Contains(affected.Doubts, doubt => doubt.Path == Cart && doubt.Kind == GraphAffectedDoubts.Untold);
        Assert.Empty(affected.Unbounded);
    }

    /// <summary>
    /// A link the item took away inside a project runs every test of what builds it, as an ask over a checkout does: no view holds it any more, and its name says no language. Red where the item's doubt does not say that what
    /// went stood for what was below it.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ALinkTheItemTookAway_RunsTheTestsOfTheProjectItStoodIn(bool below)
    {
        var gone = CodeGraphIds.In(CodeGraphIds.DirectoryOf(Cart), "Linked");
        var own = Own(doubts: [new ItemDoubt(gone, "the agent's base holds a symbolic link there", null, "a1") { Below = below }]);

        var (changes, _, untold) = ItemAffected.Affecting(own, Tree.Queries);
        var affected = CodebaseAffected.Of(Tree.Queries, changes, [Tree.Before(Tree, [.. changes])], untold);

        Assert.Equal(below ? ["csharp:ShopTests.Shops()"] : [], AffectedTree.Named(affected.Tests));
        Assert.Contains(affected.Doubts, doubt => doubt.Path == gone && doubt.Kind == GraphAffectedDoubts.Untold);
    }

    /// <summary>A doubt of no one file - any may have changed - is one no project bounds: every test is in doubt.</summary>
    [Fact]
    public void ADoubtOfNoFile_IsOneNoProjectBounds()
    {
        var own = Own(doubts: [new ItemDoubt(null, "the agent could not be weighed", null, "a1")]);

        var (changes, before, untold) = ItemAffected.Affecting(own, Tree.Queries);

        Assert.Empty(changes);
        Assert.Empty(before);
        Assert.Equal([(GraphAffectedDoubts.Untold, string.Empty, "the agent could not be weighed")], untold.Select(doubt => (doubt.Kind, doubt.Path, doubt.Why)));
        Assert.Equal([(GraphAffectedDoubts.Untold, string.Empty)], CodebaseAffected.Of(Tree.Queries, changes, before, untold).Unbounded.Select(doubt => (doubt.Kind, doubt.Path)));
    }

    /// <summary>
    /// What each part changed was before it is given where it was told, in the parts' order; a part it could not be told
    /// of gives none, so the graph holds each of its changes in doubt itself.
    /// </summary>
    [Fact]
    public void WhatEachPartChangedWasBefore_IsGivenWhereItWasTold()
    {
        var first = Tree.Before(Tree, new GraphAffecting(Cart));
        var last = Tree.Before(Tree, new GraphAffecting(Cart) { Id = "csharp:Cart.Add()" });
        var own = Own(before: [new ItemBefore(first, null, "1"), new ItemBefore(null, "a record of another build", "2"), new ItemBefore(last, null, null)]);

        var (_, before, _) = ItemAffected.Affecting(own, Tree.Queries);

        Assert.Equal(2, before.Count);
        Assert.Same(first, before[0]);
        Assert.Same(last, before[1]);
    }

    /// <summary>An item's changes of the given kinds alone.</summary>
    private static ItemOwnChanges Own(
        IReadOnlyList<ItemDeclaration>? declarations = null,
        IReadOnlyList<ItemFile>? files = null,
        IReadOnlyList<ItemBefore>? before = null,
        IReadOnlyList<ItemDoubt>? doubts = null)
        => new("item", declarations ?? [], files ?? [], [], before ?? [], doubts ?? []);
}
