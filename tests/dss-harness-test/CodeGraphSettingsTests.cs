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
    /// configuration stands at the root. A file no configuration sets anything for is read with none, and so is one of a kind
    /// no configuration above it gives. Two files of one directory are read alike, at one digest; a file of another directory
    /// whose runs differ, at another.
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

        // None at the root: a run started there finds none, and reads the tool's defaults.
        var open = CodeGraphSettings.Of([("lib/pytest.ini", Gives(2, ("python_files", ["check_*.py"]))), ("lib/x.py", null)]);
        Assert.Equal(["-", "python_files:check_*.py"], Said(open.For("lib/x.py", Pytest)));
        Assert.Same(GivenSettings.None, open.For("other/x.py", Pytest));
        Assert.NotEqual(open.For("lib/x.py", Pytest).Digest, CodeGraphSettings.Of([("lib/pytest.ini", Gives(2, ("python_files", ["check_*.py"]))), ("pytest.ini", Gives(2))]).For("lib/x.py", Pytest).Digest);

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

    /// <summary>An extract that gives settings of pytest's at <paramref name="rank"/>, each of <paramref name="values"/> set.</summary>
    private static FileExtract Gives(int rank, params (string Name, string[] Words)[] values)
        => new([]) { Gives = new ExtractSettings("pytest", rank, values.ToDictionary(value => value.Name, value => (IReadOnlyList<string>)value.Words, StringComparer.Ordinal)) };

    /// <summary>Each run <paramref name="given"/> holds of pytest's kind, the outermost first: what it sets, or <c>-</c> where it sets nothing.</summary>
    private static List<string> Said(GivenSettings given)
        => [.. Assert.Single(given.Settings).Runs.Select(run => run.Count == 0 ? "-" : string.Join(' ', run.OrderBy(value => value.Key, StringComparer.Ordinal).Select(value => $"{value.Key}:{string.Join(',', value.Value)}")))];
}
