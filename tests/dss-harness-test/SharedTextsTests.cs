namespace DssHarness.Tests;

using DssHarness.Core.Codebase;

/// <summary>The texts of the extracts a graph holds together, each held once (<see cref="SharedTexts"/>).</summary>
public sealed class SharedTextsTests
{
    /// <summary>
    /// Two files that say the same names, each with copies of its own, hold one of each once both are held - a reference's name, what it
    /// is bound to, its qualifier, an edge's ends, a node's name - and each extract is the object it was and equals what it was. Red where
    /// a name every file calls is held once for each call of it.
    /// </summary>
    [Fact]
    public void ExtractsHeldTogether_HoldEachTextOnce_AndAreWhatTheyWere()
    {
        var kept = new CodeGraphKeptExtracts((_, _) => Saying());
        var given = Saying();
        var one = kept.Of("one.t", "1", given).Value;
        var two = kept.Of("two.t", "2").Value;

        Assert.Same(given, one);
        Assert.Equal(Written(Saying()), Written(one));
        Assert.Equal(Written(Saying()), Written(two));

        Assert.Same(one.Nodes[0].Name, two.Nodes[0].Name);
        Assert.Same(one.Edges![0].To, two.Edges![0].To);
        Assert.Same(one.Edges[0].To, one.References[0].Targets![0]);
        Assert.Same(one.References[0].Name, two.References[0].Name);
        Assert.Same(one.References[0].Targets, two.References[0].Targets);
        Assert.Same(one.References[0].Qualifier, two.References[0].Qualifier);
        Assert.Equal(["outside:M:Other", "outside:M:System.Where"], one.References[1].Targets!);
        Assert.Same(one.References[1].Targets![1], two.References[1].Targets![1]);

        // One list in two places stays one: its record holds it once.
        Assert.Same(one.References[1].Targets, one.References[1].Perhaps);
    }

    /// <summary>What was held goes with the extracts: nothing of one sync's texts is another's. Red where the texts are the process's for ever.</summary>
    [Fact]
    public void ExtractsLetGo_LeaveNoTextHeld()
    {
        var kept = new CodeGraphKeptExtracts((_, _) => Saying());
        var before = kept.Of("one.t", "1").Value.References[0];

        kept.LetGo();

        var after = kept.Of("two.t", "2").Value.References[0];
        Assert.Equal(before.Name, after.Name);
        Assert.NotSame(before.Name, after.Name);
        Assert.NotSame(before.Targets, after.Targets);
        Assert.NotSame(before.Qualifier, after.Qualifier);
    }

    private static string Written(FileExtract extract) => System.Text.Json.JsonSerializer.Serialize(extract);

    /// <summary>An extract every text of which is a copy of its own.</summary>
    private static FileExtract Saying()
    {
        IReadOnlyList<string> several = [Copy("outside:M:Other"), Copy("outside:M:System.Where")];

        return new([new ExtractNode(Copy("t:Go"), CodeNodeKinds.Member, Copy("Go"), Copy("Go"), 1, 1, string.Empty)])
        {
            Bound = true,
            References =
            [
                new(Copy("t:Go"), CodeEdgeKinds.Calls, Copy("Where"), 1) { Targets = [Copy("outside:M:System.Where")], Qualifier = new(CodeQualifierKinds.Type, Copy("System")) },
                new(Copy("t:Go"), CodeEdgeKinds.Calls, Copy("Where"), 1) { Targets = several, Perhaps = several },
            ],
            Edges = [new(Copy("t:Go"), Copy("outside:M:System.Where"), CodeEdgeKinds.Calls, 1)],
        };

        static string Copy(string text) => new(text.AsSpan());
    }
}
