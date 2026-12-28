namespace DssHarness.Tests;

public sealed partial class HelpTests
{
    /// <summary>
    /// The affected topic, by either of its names, says what is compared, how a leg chooses, what a leg that chooses nothing or
    /// everything comes to, what is refused beside it and where what was chosen is read; and the README says the same command.
    /// </summary>
    [Theory]
    [InlineData("affected")]
    [InlineData("affected-tests")]
    public void AffectedTopic_SaysWhatIsCompared_WhatRuns_AndWhereTheChoiceIsRead(string topic)
    {
        var text = Prose.Words(HelpText.Of(topic).StandardOutput);

        foreach (var said in (string[])
        [
            "dssharness test --affected HEAD what is not committed",
            "--affected [ref] compares the checkout, committed or not, with the commit where its history left the ref's: what the other branch did since is none of your changes.",
            "here, in WSL and on an ssh host alike: a host is sent the answer made here and never asks its copy.",
            "A test is chosen only by references known to be of one declaration, member by member - in C# as the compiler bound them, in any other language as its code's own names and imports lead to it: one that reads a changed file, or finds what it runs by a name, is not - but one of ctest's whose command names the changed file by its path.",
            "In C#, a type a library is given is taken as made where the library's signature says it makes one, as a container's registration and a deserializer do, and where the library is known to make one, as a test framework does a fixture; what else a library makes by reflection chooses no test.",
            "A leg whose changes reach no test ends skipped-not-selected, unbuilt where none of the changes reaches any, and does not fail the command; one whose tests are a program's own that CMake builds is built only where its last build does not say that no command of it takes a changed file in, its line saying why where none of its tests runs then; and one of ctest's is built whatever changed, for its build alone says what its tests run.",
            "A test of ctest's may be a program of its own, with a main and no framework. It runs where that main comes to what changed: CMake says which files each program is compiled from and which libraries it links, one of which may hold its main, and ctest which program each test starts.",
            "A leg nothing can choose on runs whole, its line saying why: its runner is one no shard way serves ('help shards'), as cargo's and go's, it could not list its tests",
            "--filter beside it is refused (10), for nothing says whether it adds tests or takes them away, and so are --prove-shards and --use-staged.",
            "dssharness read-run-state <run> --raw affected [--legs a,b] [--lines 50] [--from <next>] It gives each test chosen, the changed member that brought it and each step between, and says where the next page begins",
            "affected-ask.json holds each test reached with the path from the change to it, and each change that reaches none; <leg>/affected.json what the leg chose, unit by unit, each with the changes that chose it, and for a leg another machine ran <leg>/host-ledger.json.",
        ])
        {
            Assert.Contains(said, text, StringComparison.Ordinal);
        }

        Assert.Contains("dssharness test --affected # since your branch left the default branch", Prose.Document("README.md"), StringComparison.Ordinal);
        Assert.Contains("those the changes reach by references known to be of one declaration - in C# as the compiler bound them, in any other language as its code's own names and imports lead to it:", Prose.Document("README.md"), StringComparison.Ordinal);
    }
}
