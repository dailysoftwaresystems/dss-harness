using DssHarness.Core.Codebase;
using DssHarness.Core.Codebase.Languages;

namespace DssHarness.Tests;

/// <summary>Which fixture each name asked for is, of what pytest gave the tests (<see cref="PythonFixtures"/>).</summary>
public sealed class PythonFixturesTests
{
    /// <summary>
    /// A test's names are what pytest gave it; a class's what its tests were given, and a fixture's what the tests given it were - two
    /// where two tests' differ; one asked for in the place of itself is told nothing of, and one nothing asks for is used for its test.
    /// </summary>
    [Fact]
    public void AName_IsTheFixtureTheTestsWereGiven()
    {
        var asks = new Dictionary<string, (IReadOnlyList<string>, string?)>(StringComparer.Ordinal)
        {
            ["a.C.test"] = (["full"], "a.C"), ["a.C"] = (["marked"], "a"), ["a"] = ([], null), ["b.test"] = (["full"], null), ["full"] = (["cart"], null), ["deep.cart"] = (["cart"], null),
        };
        var fixtures = new PythonFixtures(
            [
                Use("a.C.test", ("full", "full"), ("cart", "deep.cart"), ("marked", "top.marked"), ("always", "top.always"), ("tmp_path", "outside:_pytest:tmp_path")),
                Use("b.test", ("full", "full"), ("cart", "top.cart")),
            ],
            id => asks.TryGetValue(id, out var found) ? found : null);

        Assert.Equal(["full"], fixtures.Of("a.C.test", "full"));
        Assert.Equal(["top.marked"], fixtures.Of("a.C", "marked"));
        Assert.Equal(["deep.cart", "top.cart"], fixtures.Of("full", "cart"));
        Assert.Empty(fixtures.Of("deep.cart", "cart"));
        Assert.Empty(fixtures.Of("b.test", "marked"));
        Assert.Equal(["top.always"], fixtures.UsedFor("a.C.test"));
        Assert.Empty(fixtures.UsedFor("b.test"));
    }

    /// <summary>What pytest's answer of a file is made of moves with the file, each conftest.py above it and what either imports, and with no other file.</summary>
    [Fact]
    public void AnAnswersKey_MovesWithWhatItIsMadeOf()
    {
        var blobs = new Dictionary<string, string>(StringComparer.Ordinal) { ["a/b/test_x.py"] = "1", ["a/conftest.py"] = "2", ["conftest.py"] = "3", ["a/plugin.py"] = "4", ["c/conftest.py"] = "5" };
        string Key(string by = "pytest") => PythonFixtures.KeysOf(["a/b/test_x.py"], path => blobs.GetValueOrDefault(path), path => path == "a/conftest.py" ? ["a/plugin.py"] : [], _ => null, by)["a/b/test_x.py"];
        var key = Key();

        blobs["c/conftest.py"] = "moved";
        Assert.Equal(key, Key());
        Assert.NotEqual(key, Key("another"));

        foreach (var path in new[] { "a/b/test_x.py", "a/conftest.py", "conftest.py", "a/plugin.py", "a/b/conftest.py" })
        {
            var held = blobs.GetValueOrDefault(path);
            blobs[path] = "moved";
            Assert.NotEqual(key, Key());

            if (held is null)
            {
                blobs.Remove(path);
            }
            else
            {
                blobs[path] = held;
            }
        }

        Assert.Equal(key, Key());
    }

    /// <summary>
    /// A fixture comes to a test by whatever import of an import: the key moves with a file that makes one however far, in a round of
    /// imports too, with what a file between imports, and with no other edit of code a test calls; and the keys of many tests that reach
    /// one long line of files are told in steps linear in the files.
    /// </summary>
    [Fact]
    public void AnAnswersKey_MovesWithAFixtureHoweverFar_AndWithNoCodeItCalls()
    {
        var blobs = new[] { "test_x.py", "conftest.py", "fixtures/__init__.py", "fixtures/db.py", "app.py" }.ToDictionary(path => path, _ => "1", StringComparer.Ordinal);
        var show = "db";
        string[] Imports(string path) => path switch { "conftest.py" => ["fixtures/__init__.py"], "fixtures/__init__.py" => ["fixtures/db.py"], "fixtures/db.py" => ["fixtures/__init__.py"], "test_x.py" => ["app.py"], _ => [] };
        PythonFileFacts Facts(string path) => new() { Imports = path switch { "fixtures/db.py" => [new(CodeImportForms.Rooted, "pytest.py", 1)], "fixtures/__init__.py" => [new(CodeImportForms.Relative, "db.py", 1) { Show = [show] }], _ => [] } };
        string Key() => PythonFixtures.KeysOf(["test_x.py"], blobs.GetValueOrDefault, Imports, Facts, "pytest")["test_x.py"];
        var key = Key();

        blobs["app.py"] = "2";
        blobs["fixtures/__init__.py"] = "2";
        Assert.Equal(key, Key());

        show = "other";
        Assert.NotEqual(key, Key());
        show = "db";
        blobs["fixtures/db.py"] = "2";
        Assert.NotEqual(key, Key());

        LinearWork.HoldsAtAnySize(size =>
        {
            var tests = Enumerable.Range(0, size).Select(at => $"tests/test_{at}.py").ToList();
            string[] Next(string path) => path.StartsWith('m') ? int.Parse(path[1..^3], System.Globalization.CultureInfo.InvariantCulture) is var at && at + 1 < size ? [$"m{at + 1}.py"] : [] : ["m0.py"];
            return () => Assert.Equal(size, PythonFixtures.KeysOf(tests, path => path, Next, _ => null, "pytest").Values.Distinct().Count());
        });
    }

    /// <summary>
    /// What leads many files pytest cannot collect to every fixture each may be given takes a step a file, an import and a fixture, however many of them load the
    /// same: twice the files and twice the fixtures, twice the steps. Red where each file is led to each fixture, or walks what it loads by itself.
    /// </summary>
    [Fact]
    public void ManyFilesNotCollected_AreLedToTheFixturesOfWhatTheyLoad_InStepsLinearInBoth()
        => LinearWork.HoldsAtAnySize(size =>
        {
            var tests = Enumerable.Range(0, size).Select(at => $"tests/in/test_{at}.py").ToList();
            string[] Next(string path) => path.StartsWith('m') ? int.Parse(path[1..^3], System.Globalization.CultureInfo.InvariantCulture) is var at && at + 1 < size ? [$"m{at + 1}.py"] : [] : path == "tests/conftest.py" ? ["m0.py"] : [];
            PythonFileFacts Of(string path) => new() { Asks = [new() { Id = $"python:{path[..^3]}.made", Fixture = path.StartsWith('m') }] };
            return () =>
            {
                var leads = PythonFixtures.Reaching(tests, path => path is "conftest.py" or "tests/in/conftest.py" ? null : path, Next, Of);
                Assert.Equal((size, (3 * size) + 1), (leads.Count, leads.Values.Sum(edges => edges.Count)));
            };
        });

    /// <summary>The fixtures of many tests, each given one of its own and one all are, are told in steps as many as the names given.</summary>
    [Fact]
    public void ManyTests_AreToldInAStepForEachNameGiven()
        => LinearWork.HoldsAtAnyWidth(size =>
        {
            var uses = Enumerable.Range(0, size).Select(at => Use($"t{at}", ("shared", "shared"), ($"own{at}", $"own{at}"))).ToList();
            (IReadOnlyList<string>, string?)? Asks(string id) => id.StartsWith('t') ? (["shared", $"own{id[1..]}"], null) : ([], null);
            return () => Assert.Equal(["shared"], new PythonFixtures(uses, Asks).Of($"t{size - 1}", "shared"));
        });

    /// <summary>
    /// The fixture each of many of one file stands before is told in steps linear in them and in what the file and the conftest.py above it load: what a file declares, and what it loads, is gone over once and not once a name.
    /// </summary>
    [Fact]
    public void ManyFixturesOfTheirOwnNames_AreToldWhatTheyStandBefore_InLinearSteps()
        => LinearWork.HoldsAtAnyWidth(size =>
        {
            var facts = Enumerable.Range(0, size).ToDictionary(at => $"m{at}.py", at => Of($"m{at}", $"card{at}"));
            facts["tests/test_x.py"] = Of("test_x", [.. Enumerable.Range(0, size).Select(at => $"card{at}")]);
            IEnumerable<string> Next(string path) => path == "conftest.py" ? ["m0.py"] : path.StartsWith('m') && facts.ContainsKey($"m{Number(path) + 1}.py") ? [$"m{Number(path) + 1}.py"] : [];
            return () =>
            {
                var levels = new PythonFixtureLevels(facts.Keys, facts.GetValueOrDefault, path => path == "conftest.py", Next, []);
                Assert.All(Enumerable.Range(0, size), at => Assert.Equal([$"python:m{at}.card{at}"], levels.Before($"python:test_x.card{at}", $"card{at}")));
            };

            static int Number(string path) => int.Parse(path[1..^3], System.Globalization.CultureInfo.InvariantCulture);
            static PythonFileFacts Of(string module, params string[] fixtures)
                => new() { Asks = [new() { Id = $"python:{module}" }, .. fixtures.Select(name => new PythonAsker { Id = $"python:{module}.{name}", Holder = $"python:{module}", Fixture = true, Names = [name] })] };
        });

    private static PythonTestUse Use(string test, params (string Name, string Id)[] fixtures) => new() { Test = test, Fixtures = fixtures.ToDictionary(fixture => fixture.Name, fixture => fixture.Id, StringComparer.Ordinal) };
}
