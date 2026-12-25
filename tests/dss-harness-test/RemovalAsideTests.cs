using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Runs;

namespace DssHarness.Tests;

/// <summary>Where a directory is renamed to while it is removed, and which names are such a directory's.</summary>
public sealed class RemovalAsideTests
{
    /// <summary>A directory's aside is beside it, hidden, under its own name; a trailing separator names the same one.</summary>
    [Fact]
    public void ADirectorysAside_IsBesideIt_HiddenUnderItsOwnName()
    {
        using var temp = new TempDirectory();
        var directory = temp.Combine("repo", ".m", "357e24cw-1");
        var aside = temp.Combine("repo", ".m", ".357e24cw-1.removing");

        Assert.Equal(aside, RemovalAside.Of(directory));
        Assert.Equal(aside, RemovalAside.Of(directory + Path.DirectorySeparatorChar));
        Assert.Equal(Path.GetFileName(directory), RemovalAside.Was(Path.GetFileName(aside)));
    }

    /// <summary>
    /// Only a name that starts with a dot and ends as an aside does, with a directory's name between them, is an
    /// aside's: any other is no aside, whatever else it resembles.
    /// </summary>
    [Theory]
    [InlineData(".build.removing", "build")]
    [InlineData(".a.removing", "a")]
    [InlineData("..removing.removing", ".removing")]
    [InlineData(".removing", null)]
    [InlineData("..removing", null)]
    [InlineData("build.removing", null)]
    [InlineData(".build.removed", null)]
    [InlineData(".build.removing.old", null)]
    [InlineData(".build.REMOVING", null)]
    [InlineData("", null)]
    [InlineData(".build.removing-12", "build")]
    [InlineData(".build.removing-12.removing", "build.removing-12")]
    [InlineData(".build.removing-", null)]
    [InlineData(".build.removing-x", null)]
    [InlineData(".build.removing-012", null)]
    [InlineData(".build.removing-0", null)]
    [InlineData(".build.removing--1", null)]
    public void OnlyANameSpeltAsAnAsides_IsOne(string name, string? was)
        => Assert.Equal(was, RemovalAside.Was(name));

    /// <summary>
    /// A build directory's removal names its aside by the process removing it - its id, and the stamp that tells it from a
    /// later holder of that id, each letter, digit and dash as it is and every other character by its code - beside the
    /// directory and hidden as any aside is, so that process alone deletes it; an aside says which process moved it there,
    /// stamp and all, one named by an id alone, as builds before this one wrote, says the id, and one named by none - which
    /// builds before this one wrote, and other removals still write - says none.
    /// </summary>
    [Fact]
    public void ARemovalsOwnAside_IsNamedByItsProcessAndItsStamp_AndSaysWhich()
    {
        using var temp = new TempDirectory();
        var directory = temp.Combine("repo", "build", "x86_64-gcc-debug");
        const string Stamp = "6f1c0d1e-90ab-4cde-8f01-23456789abcd:4182";
        var aside = temp.Combine("repo", "build", ".x86_64-gcc-debug.removing-4242-6f1c0d1e-90ab-4cde-8f01-23456789abcd_003A4182");

        Assert.Equal(aside, RemovalAside.Of(directory, 4242, Stamp));
        Assert.Equal("x86_64-gcc-debug", RemovalAside.Was(Path.GetFileName(aside)));
        Assert.Equal(new AsideRemover(4242, Stamp), RemovalAside.By(Path.GetFileName(aside)));
        Assert.Equal(temp.Combine("repo", "build", ".x86_64-gcc-debug.removing-4242"), RemovalAside.Of(directory, 4242, stamp: null));
        Assert.Equal(new AsideRemover(4242, null), RemovalAside.By(".x86_64-gcc-debug.removing-4242"));
        Assert.Equal(new AsideRemover(12, "638123456789012345"), RemovalAside.By(Path.GetFileName(RemovalAside.Of(directory, 12, "638123456789012345"))));
        Assert.Null(RemovalAside.By(".x86_64-gcc-debug.removing"));
        Assert.Equal(
            temp.Combine("repo", "build", ".x86_64-gcc-debug.on-0f1e2d3c4b5a_002FUbuntu.removing-4242-6f1c0d1e-90ab-4cde-8f01-23456789abcd_003A4182"),
            RemovalAside.Of(directory, 4242, Stamp, "0f1e2d3c4b5a/Ubuntu"));
        Assert.Equal(new AsideRemover(4242, Stamp, "0f1e2d3c4b5a/Ubuntu"), RemovalAside.By(Path.GetFileName(RemovalAside.Of(directory, 4242, Stamp, "0f1e2d3c4b5a/Ubuntu"))));
        Assert.Equal("x86_64-gcc-debug", RemovalAside.Was(Path.GetFileName(RemovalAside.Of(directory, 4242, Stamp, "0f1e2d3c4b5a/Ubuntu"))));
        Assert.Equal(new AsideRemover(4242, null, "0f1e2d3c4b5a"), RemovalAside.By(".x86_64-gcc-debug.on-0f1e2d3c4b5a.removing-4242"));
        Assert.Null(RemovalAside.By("x86_64-gcc-debug"));
        Assert.Throws<ArgumentOutOfRangeException>(() => RemovalAside.Of(directory, 0, Stamp));
    }

    /// <summary>
    /// An aside this build names by a system is still an aside to a build of 0.7.2, read by that build's own rule - the
    /// directory it was, and the process that moved it, before and after its last <c>.removing</c> - and the directory it
    /// reads it was is none of the build's: so that build never takes it for a build directory of its own to reclaim, and
    /// never finishes it as a removal of that directory. A system named after the stamp, as this build first wrote it, was no
    /// aside to that build, which then took one the other system was still removing for an idle build directory.
    /// </summary>
    [Fact]
    public void AnAsideNamingItsSystem_IsAnAsideOfNoBuildDirectory_ToABuildOf072()
    {
        var aside = Path.GetFileName(RemovalAside.Of(Path.Combine("repo", "build", "x86_64-gcc-debug"), 4242, "6f1c:4182", "0f1e2d3c4b5a/Ubuntu"));

        Assert.Equal<(string, int?, string?)?>(("x86_64-gcc-debug.on-0f1e2d3c4b5a_002FUbuntu", 4242, "6f1c:4182"), Released072.Read(aside));
    }

    /// <summary>How a build of 0.7.2 reads an aside's name (its <c>RemovalAside.Read</c>, as released): the directory it was, and the process.</summary>
    private static class Released072
    {
        public static (string Was, int? Process, string? Stamp)? Read(string name)
        {
            var at = name.LastIndexOf(".removing", StringComparison.Ordinal);

            if (name.Length < 2 || name[0] != '.' || at <= 1)
            {
                return null;
            }

            var after = name[(at + ".removing".Length)..];

            if (after.Length == 0)
            {
                return (name[1..at], null, null);
            }

            if (after[0] != '-')
            {
                return null;
            }

            var parts = after[1..].Split('-', 2);
            var stamp = parts.Length == 2 ? Unspelt(parts[1]) : null;

            return int.TryParse(parts[0], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var process)
                && process > 0
                && string.Equals(parts[0], process.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal)
                && (parts.Length == 1 || stamp is not null)
                    ? (name[1..at], process, stamp)
                    : null;
        }

        private static string? Unspelt(string spelt)
        {
            if (spelt.Length == 0)
            {
                return null;
            }

            var stamp = new System.Text.StringBuilder(spelt.Length);

            for (var index = 0; index < spelt.Length; index++)
            {
                var character = spelt[index];

                if (char.IsAsciiLetterOrDigit(character) || character == '-')
                {
                    stamp.Append(character);
                    continue;
                }

                if (character != '_'
                    || index + 4 >= spelt.Length
                    || !ushort.TryParse(spelt.AsSpan(index + 1, 4), System.Globalization.NumberStyles.AllowHexSpecifier, System.Globalization.CultureInfo.InvariantCulture, out var code)
                    || char.IsAsciiLetterOrDigit((char)code) || (char)code == '-'
                    || !string.Equals(spelt.Substring(index + 1, 4), code.ToString("X4", System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal))
                {
                    return null;
                }

                stamp.Append((char)code);
                index += 4;
            }

            return stamp.ToString();
        }
    }

    /// <summary>
    /// The system a removal's own aside names is this process's, written by the one owner of a build directory's removal
    /// (<see cref="BuildDirectoryRemoval.AsideOf"/>), so the other system in a checkout both reach never judges a live
    /// removal by its own process table.
    /// </summary>
    [Fact]
    public void ARemovalsOwnAside_NamesThisProcessesSystem()
    {
        var harness = new HarnessFactory();
        var removal = new BuildDirectoryRemoval(new RunLock(harness.FileSystem, harness.Output, harness.Identity, harness.HostCopyRecord), harness.FileSystem);
        var aside = removal.AsideOf(Path.Combine(Path.GetTempPath(), "repo", "build", "x86_64-gcc-debug"));

        Assert.Equal(new AsideRemover(harness.Identity.CurrentId, harness.Identity.Current, harness.Identity.CurrentSystem), RemovalAside.By(Path.GetFileName(aside)));
    }

    /// <summary>
    /// What a removal finishes of what others left aside is judged as every other holder is, by the system its aside names:
    /// an ended process's of this system is taken up, and so is one naming no system, as builds before this one judged it;
    /// one the other system's process named - Windows or its WSL, in a checkout both reach - stands, whatever this
    /// system's process table says of its id.
    /// </summary>
    [Fact]
    public void AnAsideTheOtherSystemNamed_IsNeverTakenUp_ByThisSystemsTable()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var removal = new BuildDirectoryRemoval(new RunLock(harness.FileSystem, harness.Output, harness.Identity, harness.HostCopyRecord), harness.FileSystem);
        var directory = temp.Combine("repo", "build", "x86_64-gcc-debug");
        const int Ended = int.MaxValue - 11;
        var ours = RemovalAside.Of(directory, Ended, "never-started", harness.Identity.CurrentSystem);
        var unnamed = RemovalAside.Of(directory, Ended, "never-started");
        var theirs = RemovalAside.Of(directory, Ended, "never-started", "another-system");

        foreach (var aside in new[] { ours, unnamed, theirs })
        {
            Directory.CreateDirectory(aside);
        }

        Assert.Equal(new[] { ours, unnamed }.Order(StringComparer.Ordinal), removal.LeftAside(directory));
    }

    /// <summary>
    /// A stamp in an aside's name is read only as this class spells it: a name that holds one any other way - empty, a
    /// character it would have escaped, an escape of a character it writes as it is, or one not four upper-case hex
    /// digits - is no aside's, and never read as one naming some other process.
    /// </summary>
    [Theory]
    [InlineData(".build.removing-12-a_003A1", "build")]
    [InlineData(".build.removing-12--a", "build")]
    [InlineData(".build.removing-12-", null)]
    [InlineData(".build.removing-12-a.b.c", null)]
    [InlineData(".build.removing-12-a.", null)]
    [InlineData(".build.on-x.removing-12-a", "build")]
    [InlineData(".build.on-x_002Fy.removing-12", "build")]
    [InlineData(".build.on-.removing-12", "build.on-")]
    [InlineData(".build.on-x:y.removing-12", "build.on-x:y")]
    [InlineData(".build.on-x.removing", "build.on-x")]
    [InlineData(".build.removing-12-a.b:c", null)]
    [InlineData(".build.removing-12-a_003a1", null)]
    [InlineData(".build.removing-12-_0041", null)]
    [InlineData(".build.removing-12-a_003", null)]
    [InlineData(".build.removing-12-a_", null)]
    [InlineData(".build.removing-12-a:1", null)]
    public void OnlyAStampSpeltAsAnAsideSpellsIt_IsOne(string name, string? was)
        => Assert.Equal(was, RemovalAside.Was(name));
}
