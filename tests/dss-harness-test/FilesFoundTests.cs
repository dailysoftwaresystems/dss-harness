using DssHarness.Core.Build;

namespace DssHarness.Tests;

/// <summary>What a build found in its directory, as it is kept for the one after it.</summary>
public sealed class FilesFoundTests
{
    /// <summary>
    /// It comes back whole as it was kept, to the last tick of each date and whatever its names hold, with how long each
    /// file was and what one that a step reads held; the next takes its place, and once forgotten there is none. Nothing is
    /// read or written through a link, and what says something else is not read as it: what an earlier build kept, which
    /// says neither how long each was nor what it held, is not, as nothing could then tell one written again with its date.
    /// </summary>
    [Fact]
    public void WhatABuildFound_IsReadBackAsKept_UntilForgotten()
    {
        using var temp = new TempDirectory();
        var fileSystem = new HarnessFactory().FileSystem;
        var build = temp.Combine("build", "v");
        var found = new FilesFound(
            new Dictionary<string, DateTime>
            {
                [Path.Combine(build, "gen", "a b.h")] = new(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc),
                [Path.Combine(build, "gen", "a\nb\"\u00e9.h")] = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc).AddTicks(1),
            },
            new Dictionary<string, string> { [Path.Combine(build, "link")] = temp.Path },
            [Path.Combine(build, "app")],
            new Dictionary<string, long> { [Path.Combine(build, "gen", "a b.h")] = 7, [Path.Combine(build, "gen", "a\nb\"\u00e9.h")] = 0 },
            new Dictionary<string, string> { [Path.Combine(build, "gen", "a b.h")] = "abc" });

        Directory.CreateDirectory(build);
        Assert.Null(FilesFound.In(fileSystem, temp.Path, build));

        FilesFound.Forget(fileSystem, temp.Path, build);
        found.Keep(fileSystem, temp.Path, build);

        var read = FilesFound.In(fileSystem, temp.Path, build)!;
        var file = Assert.Single(Directory.GetFiles(build, "*", SearchOption.AllDirectories));

        Assert.True(BuildRecord.Holds(Path.GetRelativePath(build, file)));
        Assert.Equal(found.Files, read.Files);
        Assert.Equal(found.Links, read.Links);
        Assert.Equal(found.Made, read.Made);
        Assert.Equal(found.Lengths, read.Lengths);
        Assert.Equal(found.Held, read.Held);

        FilesFound.Nothing.Keep(fileSystem, temp.Path, build);
        Assert.Empty(FilesFound.In(fileSystem, temp.Path, build)!.Files);

        foreach (var says in new[] { "null", "{}", "{\"files\":{}", string.Empty, "{\"files\":{},\"links\":{},\"made\":[]}" })
        {
            File.WriteAllText(file, says);
            Assert.Throws<IOException>(() => FilesFound.In(fileSystem, temp.Path, build));
        }

        FilesFound.Forget(fileSystem, temp.Path, build);
        Assert.Null(FilesFound.In(fileSystem, temp.Path, build));

        var users = temp.WriteFile("users.txt", "theirs");

        TestLinks.OrSkip(() => File.CreateSymbolicLink(file, users));
        Assert.ThrowsAny<IOException>(() => FilesFound.In(fileSystem, temp.Path, build));
        found.Keep(fileSystem, temp.Path, build);
        Assert.Equal("theirs", File.ReadAllText(users));
        Assert.Equal(2, FilesFound.In(fileSystem, temp.Path, build)!.Files.Count);
    }

    /// <summary>
    /// A file is as it was only where it is there in both, with the same date and the same length, and with what it held the
    /// same where both say: one of another date, earlier or later, is not; nor is one written again with the date it had,
    /// where it is another length, or held other. Of one dated earlier the date says so by itself only where what it held is
    /// not known, as what differs and is held is told apart by the hash, whatever the date.
    /// </summary>
    [Fact]
    public void AFile_IsAsItWas_OnlyWhereItsDateItsLengthAndWhatItHeldAreTheSame()
    {
        const string Name = "gen/a.h";
        var date = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        var then = Of(date, 7, "abc");

        Assert.Equal(
            (true, true, true, false, false, false, false, false, false, false),
            (Of(date, 7, "abc").IsAsIn(then, Name),
                Of(date, 7, null).IsAsIn(then, Name),
                then.IsAsIn(Of(date, 7, null), Name),
                Of(date, 7, "abd").IsAsIn(then, Name),
                Of(date, 8, "abc").IsAsIn(then, Name),
                Of(date.AddTicks(1), 7, "abc").IsAsIn(then, Name),
                Of(date.AddTicks(-1), 7, "abc").IsAsIn(then, Name),
                Of(date.AddTicks(-1), 7, null).IsAsIn(then, Name),
                FilesFound.Nothing.IsAsIn(then, Name),
                then.IsAsIn(FilesFound.Nothing, Name)));

        static FilesFound Of(DateTime written, long length, string? hash)
            => new(
                new Dictionary<string, DateTime> { [Name] = written },
                new Dictionary<string, string>(),
                [],
                new Dictionary<string, long> { [Name] = length },
                hash is null ? new Dictionary<string, string>() : new Dictionary<string, string> { [Name] = hash });
    }
}
