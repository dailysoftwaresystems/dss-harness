using DssHarness.Core.FileSystem;
using DssHarness.Core.Results;
using DssHarness.Core.Testing.Shards;

namespace DssHarness.Tests;

/// <summary>How the source files of a leg's tests are named: alike, whoever names them and wherever.</summary>
public sealed class SourceFilesTests : IDisposable
{
    private readonly TempDirectory _temp = new();
    private readonly HarnessFactory _harness = new();

    /// <inheritdoc/>
    public void Dispose() => _temp.Dispose();

    /// <summary>A file is named alike by its path from where the tests start, its whole path, and that as a URI, its escapes read.</summary>
    [Fact]
    public void A_file_is_named_alike_however_its_runner_names_it()
    {
        var sources = new SourceFiles(_harness.FileSystem, _temp.Path);
        var whole = _temp.Combine("src", "a b.test.js");

        Assert.Equal("src/a b.test.js", sources.Name("src/a b.test.js"));
        Assert.Equal("src/a b.test.js", sources.Name("./src/../src/a b.test.js"));
        Assert.Equal("src/a b.test.js", sources.Name(whole));
        Assert.Equal("src/a b.test.js", sources.Name(whole.Replace(Path.DirectorySeparatorChar, '/')));
        Assert.Equal("src/a b.test.js", sources.Name(new Uri(whole).AbsoluteUri));
    }

    /// <summary>A file beside where the tests start, or above it, is named by the way there.</summary>
    [Fact]
    public void A_file_elsewhere_is_named_by_the_way_to_it()
    {
        var sources = new SourceFiles(_harness.FileSystem, _temp.Combine("web", "app"));

        Assert.Equal("../shared/a.test.js", sources.Name(_temp.Combine("web", "shared", "a.test.js")));
        Assert.Equal("../shared/a.test.js", sources.Name("../shared/a.test.js"));
    }

    /// <summary>
    /// Where a link is on the way to where the tests start, a runner that names its files where they really are names them
    /// alike all the same, and where that cannot be told they are named as they are written.
    /// </summary>
    [Fact]
    public void A_file_is_named_alike_where_the_tests_start_is_reached_by_a_link()
    {
        var real = _temp.Combine("real");
        var linked = new SourceFiles(new Leading(_harness.FileSystem, () => real), _temp.Combine("linked"));
        var unread = new SourceFiles(new Leading(_harness.FileSystem, () => throw new IOException("unread")), _temp.Combine("linked"));

        Assert.Equal("a.test.js", linked.Name(Path.Combine(real, "a.test.js")));
        Assert.Equal("a.test.js", linked.Name(_temp.Combine("linked", "a.test.js")));
        Assert.Equal("../real/a.test.js", unread.Name(Path.Combine(real, "a.test.js")));
    }

    /// <summary>
    /// Where the way to where the tests start cannot be told past a place the walk could not see past, a file named only
    /// by where it really is raises, naming that place - named as written from there, it would be another unit's - while one
    /// named from where the tests start, as written, is named so still.
    /// </summary>
    [Fact]
    public void A_file_named_where_it_really_is_raises_where_the_way_to_the_start_is_untold()
    {
        var untold = new UntoldPast(_harness.FileSystem, _temp.Combine("linked"));
        var sources = new SourceFiles(untold, _temp.Combine("linked"));

        Assert.Equal("a.test.js", sources.Name(_temp.Combine("linked", "a.test.js")));
        Assert.Equal(
            untold.Message(_temp.Combine("linked")),
            Assert.Throws<UntoldPathException>(() => sources.Name(_temp.Combine("real", "a.test.js"))).Message);
    }

    /// <summary>Each file is a unit once, by its name and its source, and given as its runner first wrote it.</summary>
    [Fact]
    public void Each_file_is_one_unit_given_as_it_was_written()
    {
        var units = new SourceFiles(_harness.FileSystem, _temp.Path).Units(["b.js", _temp.Combine("a.js"), "./b.js"]);

        Assert.Equal([("b.js", "b.js", "b.js"), ("a.js", "a.js", _temp.Combine("a.js"))], units.Select(unit => (unit.Name, unit.Source, unit.Given)));
        Assert.All(units, unit => Assert.Empty(unit.Tests));
        Assert.Equal([["b.js"], ["a.js"]], units.Select(unit => unit.Names));
    }

    /// <summary>A test was listed as the file it is in, and one whose report says none was listed as nothing.</summary>
    [Fact]
    public void A_test_was_listed_as_its_file()
    {
        Assert.Equal(["a.js"], SourceFiles.ListedAs(new ReportedTest("adds", null, 1) { Source = "a.js" }));
        Assert.Empty(SourceFiles.ListedAs(new ReportedTest("adds", null, 1)));
    }

    /// <summary>A file system on which every directory's links lead where it is told.</summary>
    private sealed class Leading(IFileSystem inner, Func<string> to) : PassThroughFileSystem(inner)
    {
        public override string ResolveLinks(string path) => to();
    }
}
