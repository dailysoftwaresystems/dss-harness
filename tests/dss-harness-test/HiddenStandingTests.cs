using DssHarness.Core.Agents.Isolation;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Processes;

namespace DssHarness.Tests;

/// <summary>What it costs to tell where every hidden place is for each command line (<see cref="HiddenStanding"/>).</summary>
public sealed class HiddenStandingTests
{
    /// <summary>
    /// A command looks at each name, and at each directory on the way to one, once, however many places and credentials share it, and
    /// follows no path that has no link: a look at a Windows drive waits on that machine. The next command looks again. Red where
    /// each place walked its own way, or every credential's for the files read again in it.
    /// </summary>
    [Fact]
    public void ACommand_LooksOnceAtEachNameOnTheWay_WhateverTheCountOfPlaces()
    {
        const int Count = 300;

        var files = new Counted();
        var credentials = Enumerable.Range(0, Count).Select(at => new HiddenPlace($"/home/me/dots/place{at}", Directory: true) { Readable = [$"/home/me/dots/place{at}/config"] }).ToList();
        var standing = new HiddenStanding(files, new Bubblewrap("bwrap", "0.8.0", []), new HashSet<string>(), new HashSet<string>(), [], [], () => WindowsNow.None, credentials, _ => false);

        for (var command = 1; command <= 2; command++)
        {
            files.Looks.Clear();
            var look = standing.OnACommand();

            foreach (var credential in credentials)
            {
                var rule = Assert.Single(look(new IsolatedPath(credential.Path, Directory: true)).Rules);

                Assert.Equal(credential.Readable.Select(file => Path.GetFileName(file)), rule.Reopened.Select(file => Path.GetFileName(file)));
            }

            Assert.Equal(Count + 3, files.Looks.Count);
            Assert.All(files.Looks, name => Assert.Equal(1, name.Value));
        }

        Assert.Equal(0, files.Followed);
    }

    /// <summary>Where every name is a directory, each look counted.</summary>
    private sealed class Counted() : PassThroughFileSystem(new HarnessFactory().FileSystem)
    {
        public Dictionary<string, int> Looks { get; } = new(StringComparer.Ordinal);

        public int Followed { get; private set; }

        public override PathKind KindOf(string path)
        {
            Looks[path] = Looks.GetValueOrDefault(path) + 1;

            return PathKind.Directory;
        }

        public override string ResolveLinks(string path)
        {
            Followed++;

            return path;
        }
    }
}
