using System.Text.Json;
using DssHarness.Core.Codebase;
using DssHarness.Core.Codebase.Languages;
using DssHarness.Core.FileSystem;

namespace DssHarness.Tests;

/// <summary>
/// The names a test is listed by (<see cref="CodeTestNames{T}"/>) - its groups, its tags: read as the list of them, and
/// held once however many groups and tests share them; what a titled group says of its tests (<see cref="TitledGroup"/>),
/// and the tags each test in it carries (<see cref="CarriedTags"/>).
/// </summary>
public sealed class CodeTestNamesTests
{
    /// <summary>Names are the list of them, in order, one code makes among them; and none is no list.</summary>
    [Fact]
    public void Names_AreTheListOfThem_InOrder()
    {
        var groups = CodeTestNames<string?>.Of(["a", null, "c"])!;

        Assert.Equal((3, "c"), (groups.Count, groups.Name));
        Assert.Equal((2, (string?)null), (groups.Before!.Count, groups.Before.Name));
        Assert.Null(groups.Before.Before!.Before);
        Assert.Equal(["a", null, "c"], groups.Select(name => name));
        Assert.Equal(("a", null, "c"), (groups[0], groups[1], groups[2]));
        Assert.Throws<ArgumentOutOfRangeException>(() => groups[3]);
        Assert.Throws<ArgumentOutOfRangeException>(() => groups[-1]);

        Assert.Null(CodeTestNames<string?>.Of(null));
        Assert.Null(CodeTestNames<string?>.Of([]));
        Assert.Null((new ExtractTest([]) { Groups = [] }).Groups);
        Assert.Null((new ExtractTest([]) { Tags = [] }).Tags);

        // What is held so already is what a test holds, and not a copy.
        Assert.Same(groups, CodeTestNames<string?>.Of(groups));
        Assert.Same(groups, (new ExtractTest([]) { Groups = groups }).Groups);

        var tags = CodeTestNames<string>.Of(["slow", "web"])!;

        Assert.Same(tags, (new ExtractTest([]) { Tags = tags }).Tags);
    }

    /// <summary>Two are equal where their names are, in order, whichever they share.</summary>
    [Fact]
    public void TwoLists_AreEqualWhereTheirNamesAre()
    {
        var around = CodeTestNames<string?>.Of(["a", null])!;
        var groups = CodeTestNames<string?>.After(around, "c");

        Assert.True(groups.Equals(CodeTestNames<string?>.Of(["a", null, "c"])));
        Assert.True(groups.Equals(CodeTestNames<string?>.After(around, "c")));
        Assert.Equal(groups.GetHashCode(), CodeTestNames<string?>.Of(["a", null, "c"])!.GetHashCode());

        IReadOnlyList<string> frameworks = [];
        Assert.Equal(new ExtractTest(frameworks) { Groups = ["a", null, "c"] }, new ExtractTest(frameworks) { Groups = groups });

        Assert.All(
            new IReadOnlyList<string?>[] { ["a", null, "d"], ["a", "b", "c"], ["b", null, "c"], ["a", null, null], ["c"], ["a", null], ["x", "a", null, "c"] },
            other => Assert.False(groups.Equals(CodeTestNames<string?>.Of(other)), string.Join(' ', other)));
        Assert.False(groups.Equals(null));
    }

    /// <summary>Each list's names are told once, those before a name first, however many lists begin with them.</summary>
    [Fact]
    public void EachName_IsToldOnce_AfterThoseBeforeIt()
    {
        var shared = CodeTestNames<string>.Of(["a", "b"])!;
        var longer = CodeTestNames<string>.After(shared, "c");
        var apart = CodeTestNames<string>.Of(["a"])!;

        List<CodeTestNames<string>> told = [.. CodeTestNames<string>.Each([shared, null, longer, shared, apart])];

        Assert.Equal(4, told.Count);
        Assert.Same(shared.Before, told[0]);
        Assert.Same(shared, told[1]);
        Assert.Same(longer, told[2]);
        Assert.Same(apart, told[3]);
    }

    /// <summary>
    /// Groups nested deep - ten thousand, twenty and thirty - each with a tag and a test of its own, are made, compared, written
    /// and read in work linear in their number: each name is a counted step (<see cref="DssHarness.Core.Work"/>), and as many steps are taken
    /// from ten thousand to twenty as from twenty to thirty (<see cref="LinearWork.Holds"/>), never a clock.
    /// </summary>
    [Fact]
    public void GroupsNestedTenThousandDeep_CostWhatEachAdds()
    {
        LinearWork.Holds(depth => () => Nested(depth), 10_000);
    }

    /// <summary>Groups nested <paramref name="depth"/> deep are made, compared, written and read back: each name once, the record within its bound for each.</summary>
    private static void Nested(int depth)
    {
        TitledGroup? group = null;
        CodeTestNames<string?>? other = null;
        var nodes = new List<ExtractNode>();

        for (var at = 0; at < depth; at++)
        {
            group = new TitledGroup(group, "in", cases: false, [$"t{at}"]);
            other = CodeTestNames<string?>.After(other, "in");
            nodes.Add(new ExtractNode($"toy:t{at}", CodeNodeKinds.Member, "t", $"t{at}", 1, 1, "t") { Test = true, Listed = TitledGroup.Test([], group, "t", cases: false, []) });
        }

        var extract = new FileExtract(nodes);
        var deepest = nodes[^1].Listed!;

        Assert.True(other!.Equals(deepest.Groups as CodeTestNames<string?>));
        Assert.Equal((depth, "t0", $"t{depth - 1}"), (deepest.Tags!.Count, deepest.Tags[0], deepest.Tags[depth - 1]));
        Assert.Equal((depth, depth), (extract.GroupsOfTests().Count(), extract.TagsOfTests().Count()));
        Assert.Null(extract.Problem("toy", 1));

        var text = JsonSerializer.Serialize(extract, JsonStateFile.LineOptions);
        var back = JsonSerializer.Deserialize<FileExtract>(text, JsonStateFile.LineOptions)!.Nodes[^1].Listed!;

        Assert.True(other.Equals(back.Groups as CodeTestNames<string?>));
        Assert.Equal(deepest.Tags, back.Tags);
        Assert.InRange(text.Length, depth, depth * 600L);
    }

    /// <summary>
    /// A test in titled groups is listed by their titles and its own, once its name is one, with several cases where one of
    /// them has or it has itself, and with each tag once, the outermost group's first; a group that adds no tag holds those
    /// of the one around it.
    /// </summary>
    [Fact]
    public void ATestInTitledGroups_IsListedByWhatTheyAllSay()
    {
        var outer = new TitledGroup(around: null, "outer", cases: false, ["slow", ""]);
        var middle = new TitledGroup(outer, string.Empty, cases: true, ["web", "slow"]);
        var inner = new TitledGroup(middle, "inner", cases: false, ["slow"]);

        var listed = TitledGroup.Test([CodeTestFrameworks.Dart], inner, "adds", cases: false, ["fast", "web"]);

        Assert.Equal([CodeTestFrameworks.Dart], listed.Frameworks);
        Assert.Equal(["outer", null, "inner"], listed.Groups!);
        Assert.Equal(("adds", true), (listed.Name, listed.Cases));
        Assert.Equal(["slow", "web", "fast"], listed.Tags!);
        Assert.Same(TitledGroup.Test([], middle, "a", cases: false, []).Tags, TitledGroup.Test([], inner, "b", cases: false, ["web"]).Tags);

        var alone = TitledGroup.Test([], group: null, string.Empty, cases: false, []);

        Assert.Equal([null], TitledGroup.Test([], new TitledGroup(around: null, title: null, cases: false, []), "a", cases: false, []).Groups!);
        Assert.Null(alone.Groups);
        Assert.Null(alone.Name);
        Assert.Null(alone.Tags);
        Assert.False(alone.Cases);
        Assert.False(TitledGroup.Test([], outer, "a", cases: false, []).Cases);
        Assert.True(TitledGroup.Test([], outer, "a", cases: true, []).Cases);
    }

    /// <summary>What a whole file's tests are in gives each its tags, in whatever group it is too, and no name.</summary>
    [Fact]
    public void ATestOfAFile_CarriesTheFilesTags_AndIsInNoGroupOfIts()
    {
        var file = TitledGroup.OfFile(["db", "slow"]);

        var alone = TitledGroup.Test([], file, "a", cases: false, ["db", "own"]);
        var inner = TitledGroup.Test([], new TitledGroup(file, "in", cases: false, ["web"]), "b", cases: false, []);

        Assert.Null(alone.Groups);
        Assert.False(alone.Cases);
        Assert.Equal(["db", "slow", "own"], alone.Tags!);
        Assert.Equal(["in"], inner.Groups!);
        Assert.Equal(["db", "slow", "web"], inner.Tags!);
    }
}
