using DssHarness.Core.Codebase;

namespace DssHarness.Tests;

/// <summary>
/// What each file of a tree is read with of the settings its configurations give (<see cref="CodeGraphSettings"/>): every
/// configuration a run may take for it, each whole, for a tool takes the first it finds from where a run starts and nothing
/// says where that is - and none, the tool's defaults, where no configuration stands at the tree's root - made once a
/// directory, never by a walk up for each file.
/// </summary>
public sealed class CodeGraphSettingsTests
{
    private static readonly string[] Pytest = ["pytest"];

    /// <summary>
    /// A file is read with each configuration above it a run may take, the outermost first, each whole: of a directory, the
    /// lowest rank alone; one that sets nothing a run of the tool's defaults; and first a run that finds none where no
    /// configuration stands at the root - a run that finds none alone where none stands above the file. A file of a tree no
    /// configuration of whose sets anything is read with none, and so is one of a kind none gives. Two files of one directory
    /// are read alike, at one digest; a file of another directory whose runs differ, at another - even where the tree holds the
    /// same configurations, two of them swapped.
    /// </summary>
    [Fact]
    public void AFile_IsReadWithEveryConfigurationARunMayTake_EachWhole()
    {
        var settings = CodeGraphSettings.Of(
        [
            ("pytest.ini", Gives(2, ("python_files", ["check_*.py"]))),
            ("shop/pytest.ini", Gives(2)),
            ("shop/deep/tox.ini", Gives(5, ("python_functions", ["spec"]))),
            ("shop/deep/pytest.ini", Gives(2, ("python_classes", ["Check"]))),
            ("shop/deep/a.py", null),
        ]);

        Assert.Equal(["python_files:check_*.py"], Said(settings.For("a.py", Pytest)));
        Assert.Equal(["python_files:check_*.py", "-"], Said(settings.For("shop/b.py", Pytest)));
        Assert.Equal(["python_files:check_*.py", "-", "python_classes:Check"], Said(settings.For("shop/deep/a.py", Pytest)));
        Assert.Same(settings.For("shop/deep/a.py", Pytest), settings.For("shop/deep/b.py", Pytest));
        Assert.Equal(3, new[] { "a.py", "shop/b.py", "shop/deep/a.py" }.Select(path => settings.For(path, Pytest).Digest).Distinct().Count());
        Assert.Same(GivenSettings.None, settings.For("a.py", ["other"]));
        Assert.Same(GivenSettings.None, settings.For("a.py", []));

        // None at the root: a run started there finds none, and reads the tool's defaults - the only run of a file no
        // configuration stands above.
        var open = CodeGraphSettings.Of([("lib/pytest.ini", Gives(2, ("python_files", ["check_*.py"]))), ("lib/x.py", null)]);
        Assert.Equal(["-", "python_files:check_*.py"], Said(open.For("lib/x.py", Pytest)));
        Assert.Equal(["-"], Said(open.For("other/x.py", Pytest)));
        Assert.NotEqual(open.For("lib/x.py", Pytest).Digest, open.For("other/x.py", Pytest).Digest);
        Assert.NotEqual(open.For("lib/x.py", Pytest).Digest, CodeGraphSettings.Of([("lib/pytest.ini", Gives(2, ("python_files", ["check_*.py"]))), ("pytest.ini", Gives(2))]).For("lib/x.py", Pytest).Digest);

        // Two configurations swapped: the tree holds the same ones, and a file below one of them takes other runs, at another digest.
        var first = CodeGraphSettings.Of(
        [
            ("a/pytest.ini", Gives(2, ("python_files", ["check_*.py"]))),
            ("b/pytest.ini", Gives(2, ("python_classes", ["Check"]))),
            ("a/s/pytest.ini", Gives(2, ("python_functions", ["spec"]))),
            ("a/s/x.py", null),
        ]);
        var swapped = CodeGraphSettings.Of(
        [
            ("a/pytest.ini", Gives(2, ("python_classes", ["Check"]))),
            ("b/pytest.ini", Gives(2, ("python_files", ["check_*.py"]))),
            ("a/s/pytest.ini", Gives(2, ("python_functions", ["spec"]))),
            ("a/s/x.py", null),
        ]);
        Assert.Equal(["-", "python_files:check_*.py", "python_functions:spec"], Said(first.For("a/s/x.py", Pytest)));
        Assert.Equal(["-", "python_classes:Check", "python_functions:spec"], Said(swapped.For("a/s/x.py", Pytest)));
        Assert.Equal(Anywhere(first.For("a/s/x.py", Pytest)), Anywhere(swapped.For("a/s/x.py", Pytest)));
        Assert.NotEqual(first.For("a/s/x.py", Pytest).Digest, swapped.For("a/s/x.py", Pytest).Digest);

        // Configurations that set nothing: the tool's defaults, read as with none and named as with none. An empty list sets one.
        Assert.Same(GivenSettings.None, CodeGraphSettings.Of([("pytest.ini", Gives(2)), ("sub/pytest.ini", Gives(2))]).For("sub/x.py", Pytest));
        Assert.Equal(["python_files:"], Said(CodeGraphSettings.Of([("pytest.ini", Gives(2, ("python_files", [])))]).For("x.py", Pytest)));
    }

    /// <summary>
    /// What the files of a directory are read with is made once, of its parent's and its own configuration's, and asked of a
    /// file at a step: a tree as deep as it has files, a configuration at its root and another halfway down, costs steps
    /// linear in its depth - a walk up for each file would cost its square.
    /// </summary>
    [Fact]
    public void WhatAFileIsReadWith_IsMadeOnceADirectory_LinearInTheTree()
    {
        LinearWork.Holds(
            depth =>
            {
                var paths = Enumerable.Range(1, depth).Select(level => string.Join('/', Enumerable.Range(1, level).Select(at => $"d{at}")) + "/x.py").ToList();
                List<(string Path, FileExtract? Extract)> files = [("pytest.ini", Gives(2, ("python_files", ["check_*.py"]))), .. paths.Select(path => (path, (FileExtract?)null))];

                return () =>
                {
                    var settings = CodeGraphSettings.Of(files);
                    Assert.All(paths, path => Assert.NotNull(settings.For(path, Pytest).Digest));
                };
            },
            100);
    }

    /// <summary>
    /// Every file is read with every configuration any run of the tree may take besides its own (<see cref="FileSettings.Anywhere"/>):
    /// each directory's - the one of the lowest rank there - once however many directories write one alike, and a run that finds
    /// none where none stands at the root; one list every file shares. A change of a configuration that no run above a file
    /// takes changes what that file is read with too; one that writes the same settings another way does not. A tree whose
    /// configurations set nothing reads every file with none.
    /// </summary>
    [Fact]
    public void EveryConfigurationOfTheTree_IsGivenEachFile_EachOnce()
    {
        List<(string Path, FileExtract? Extract)> files =
        [
            ("pytest.ini", Gives(2, ("python_files", ["check_*.py"]))),
            ("shop/pytest.ini", Gives(2)),
            ("shop/deep/tox.ini", Gives(5, ("python_functions", ["spec"]))),
            ("shop/deep/pytest.ini", Gives(2, ("python_classes", ["Check"]))),
            ("web/pytest.ini", Gives(2, ("python_classes", ["Check"]))),
            ("api/pytest.ini", Gives(2, ("python_classes", ["Check"]))),
        ];
        var settings = CodeGraphSettings.Of(files);
        string[] all = ["-", "python_files:check_*.py", "python_classes:Check"];

        Assert.Equal(all, Anywhere(settings.For("a.py", Pytest)));
        Assert.Equal(all, Anywhere(settings.For("shop/deep/a.py", Pytest)));
        Assert.Same(Single(settings.For("a.py", Pytest)).Anywhere, Single(settings.For("web/a.py", Pytest)).Anywhere);

        // None at the root: a run that finds none is one of the tree's.
        var open = CodeGraphSettings.Of([.. files.Skip(1)]);
        Assert.Equal(["-", "-", "python_classes:Check"], Anywhere(open.For("other/a.py", Pytest)));

        // A configuration no run above the file takes changes what it is read with; the same settings written another way do not.
        var before = settings.For("a.py", Pytest).Digest;
        Assert.NotEqual(before, CodeGraphSettings.Of([.. files, ("lab/pytest.ini", Gives(2, ("python_functions", ["check"])))]).For("a.py", Pytest).Digest);
        Assert.Equal(before, CodeGraphSettings.Of([.. files, ("lab/pytest.ini", Gives(2, ("python_classes", ["Check"])))]).For("a.py", Pytest).Digest);
        Assert.Same(GivenSettings.None, CodeGraphSettings.Of([("pytest.ini", Gives(2)), ("sub/pytest.ini", Gives(2))]).For("x.py", Pytest));
    }

    /// <summary>
    /// Every configuration of the tree is made once, a step a directory's and one a word of it, however many directories write
    /// one alike: a tree of as many configurations as it has directories costs steps linear in them.
    /// </summary>
    [Fact]
    public void EveryConfigurationOfTheTree_IsMadeOnce_LinearInTheTree()
    {
        LinearWork.Holds(
            count =>
            {
                List<(string Path, FileExtract? Extract)> files = [.. Enumerable.Range(1, count).Select(at => ($"d{at}/pytest.ini", (FileExtract?)Gives(2, ("python_functions", [at % 2 == 0 ? "check" : "spec"])))), .. Enumerable.Range(1, count).Select(at => ($"d{at}/x.py", (FileExtract?)null))];

                return () =>
                {
                    var settings = CodeGraphSettings.Of(files);
                    Assert.All(Enumerable.Range(1, count), at => Assert.Equal(3, Single(settings.For($"d{at}/x.py", Pytest)).Anywhere.Count));
                };
            },
            100);
    }

    /// <summary>An extract that gives settings of pytest's at <paramref name="rank"/>, each of <paramref name="values"/> set.</summary>
    private static FileExtract Gives(int rank, params (string Name, string[] Words)[] values)
        => new([]) { Gives = new ExtractSettings("pytest", rank, values.ToDictionary(value => value.Name, value => (IReadOnlyList<string>)value.Words, StringComparer.Ordinal)) };

    /// <summary>Each run <paramref name="given"/> holds of pytest's kind, the outermost first: what it sets, or <c>-</c> where it sets nothing.</summary>
    private static List<string> Said(GivenSettings given) => Written(Single(given).Runs);

    /// <summary>Each configuration of pytest's kind any run of the tree may take that <paramref name="given"/> holds: what it sets, or <c>-</c> where it sets nothing.</summary>
    private static List<string> Anywhere(GivenSettings given) => Written(Single(given).Anywhere);

    /// <summary>The one kind's settings <paramref name="given"/> holds.</summary>
    private static FileSettings Single(GivenSettings given) => Assert.Single(given.Settings);

    /// <summary>What each of <paramref name="runs"/> sets, or <c>-</c> where it sets nothing.</summary>
    private static List<string> Written(IReadOnlyList<IReadOnlyDictionary<string, IReadOnlyList<string>>> runs)
        => [.. runs.Select(run => run.Count == 0 ? "-" : string.Join(' ', run.OrderBy(value => value.Key, StringComparer.Ordinal).Select(value => $"{value.Key}:{string.Join(',', value.Value)}")))];
}
