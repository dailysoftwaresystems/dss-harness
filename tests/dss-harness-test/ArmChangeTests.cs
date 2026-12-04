using System.Text;
using DssHarness.Core.Mutations;

namespace DssHarness.Tests;

/// <summary>
/// An arm's change, as the proof of affected tests and the record of this repository's arms make it: every text of a file
/// replaced where it stands exactly once, and otherwise not made, saying why - nothing written either way.
/// </summary>
public sealed class ArmChangeTests
{
    /// <summary>
    /// A text that stands once is replaced, the tree's bytes kept beside what the arm makes of them; one that stands twice,
    /// one that replaces itself and a site that is not there each leave the arm unmade, saying which and why, and the tree
    /// as it was.
    /// </summary>
    [Fact]
    public void AnArmsChange_IsMadeWhereEachTextStandsOnce_AndOtherwiseSaysWhyNot()
    {
        using var tree = new TempDirectory();

        tree.WriteFile("src/a.txt", "one\ntwo\none\n");
        tree.WriteFile("src/b.txt", "alpha\nbeta\n");
        tree.WriteFile("texts/once.before", "beta\n");
        tree.WriteFile("texts/once.after", "gamma\n");
        tree.WriteFile("texts/twice.before", "one\n");
        tree.WriteFile("texts/twice.after", "three\n");
        tree.WriteFile("texts/same.before", "alpha\n");
        tree.WriteFile("texts/same.after", "alpha\n");

        var fileSystem = new HarnessFactory().FileSystem;
        var reading = MutationRegistryParser.Parse(
            [
                "A | once | src/b.txt | texts/once.before | texts/once.after | TEST-RED | - | - | - | - | stands once",
                "C | once | Tests.B.Reads | reddens",
                "A | twice | src/a.txt | texts/twice.before | texts/twice.after | TEST-RED | - | - | - | - | stands twice",
                "C | twice | Tests.A.Reads | reddens",
                "A | same | src/b.txt | texts/same.before | texts/same.after | TEST-RED | - | - | - | - | replaces itself",
                "C | same | Tests.B.Reads | reddens",
                "A | gone | src/c.txt | texts/once.before | texts/once.after | TEST-RED | - | - | - | - | no such site",
                "C | gone | Tests.C.Reads | reddens",
            ],
            new TextDirectoryListing("texts", ["once.after", "once.before", "same.after", "same.before", "twice.after", "twice.before"]));

        Assert.Empty(reading.Problems);

        var arms = reading.Registry.Arms.ToDictionary(arm => arm.Id, StringComparer.Ordinal);
        var (made, why) = ArmChange.Made(fileSystem, tree.Path, arms["once"]);
        var file = Assert.Single(made);

        Assert.Null(why);
        Assert.Equal(("src/b.txt", "alpha\nbeta\n", "alpha\ngamma\n"), (file.Site, Encoding.UTF8.GetString(file.Pristine), Encoding.UTF8.GetString(file.Edited)));

        foreach (var (arm, said) in new[]
        {
            ("twice", "the text in 'texts/twice.before' stands 2 times in 'src/a.txt', not once"),
            ("same", "the text in 'texts/same.before' is what replaces it"),
            ("gone", "its site 'src/c.txt' is no file there"),
        })
        {
            var unmade = ArmChange.Made(fileSystem, tree.Path, arms[arm]);

            Assert.Empty(unmade.Files);
            Assert.Equal(said, unmade.Why);
        }

        Assert.Equal("one\ntwo\none\n", File.ReadAllText(Path.Combine(tree.Path, "src", "a.txt")));
        Assert.Equal("alpha\nbeta\n", File.ReadAllText(Path.Combine(tree.Path, "src", "b.txt")));
    }
}
