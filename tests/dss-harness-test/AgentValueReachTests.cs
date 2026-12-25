using DssHarness.Core.Agents.Policy;
using DssHarness.Core.Agents.Runtime;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;

namespace DssHarness.Tests;

/// <summary>Whether a file a value an agent produced names stands, looked at where its place is decided (<see cref="AgentValueReach.Standing"/>).</summary>
public sealed class AgentValueReachTests : IDisposable
{
    private static readonly IFileSystem Disk = new PhysicalFileSystem(FilePermissionsFactory.Create());

    private readonly TempDirectory _temp = new();

    public void Dispose() => _temp.Dispose();

    /// <summary>
    /// A file is there by its length, reached through a directory's link in the tree alike; nothing, a directory, the root
    /// itself, a link to a directory and one to nothing hold none, none of them refused.
    /// </summary>
    [Fact]
    public void AFile_StandsByItsLength_AndWhatIsNoFileHoldsNone()
    {
        _temp.WriteFile("docs/v2/page.md", "page\n");
        Directory.CreateDirectory(_temp.Combine("docs", "gone"));
        TestLinks.DirectoryLink(_temp.Combine("docs", "latest"), _temp.Combine("docs", "v2"));
        TestLinks.DirectoryLink(_temp.Combine("docs", "dangling"), _temp.Combine("docs", "gone"));
        Directory.Delete(_temp.Combine("docs", "gone"));
        var reach = Reach(Disk);

        Assert.Equal(
            [("docs/v2/page.md", 5L, null), ("docs/latest/page.md", 5L, null), ("docs/v2/none.md", null, null), ("docs/v2", null, null), (".", null, null), ("docs/latest", null, null), ("docs/dangling", null, null)],
            new[] { "docs/v2/page.md", "docs/latest/page.md", "docs/v2/none.md", "docs/v2", ".", "docs/latest", "docs/dangling" }
                .Select(path => (path, reach.Standing(_temp.Combine(path)).Length, reach.Standing(_temp.Combine(path)).Denied?.Reason)));
    }

    /// <summary>
    /// The policy is asked of the place the path's links led as it was held to the roots, not of the path alone, which it
    /// follows again by itself: a link that led to a refused file then, and to none by the time the policy followed it, tells
    /// nothing of that file. Red where the path alone is asked: the refused file is said to stand, by its length.
    /// </summary>
    [Fact]
    public void AFileWhoseLinkMovedBetweenTheRootsAndThePolicy_IsRefusedByThePlaceItLedTo()
    {
        _temp.WriteFile("secret/key.txt", "key\n");
        _temp.WriteFile("notes/key.txt", "nothing\n");
        var asked = _temp.Combine("notes", "key.txt");
        var led = Disk.ResolveLinks(_temp.Combine("secret", "key.txt"));

        var standing = Reach(new LedOnce(Disk, asked, led)).Standing(asked);

        Assert.Null(standing.Length);
        Assert.Equal($"'{led}' is denied by Read(secret/**), a restriction of agentPolicy.restrictions", standing.Denied?.Reason);
    }

    /// <summary>
    /// A link met on the way of a place decided to have none refuses the look, naming the link, where the place decided again is
    /// one the policy allows all the same: nothing is told of what the link leads to.
    /// </summary>
    [Fact]
    public void ALinkMetOnTheWayOfADecidedPlace_RefusesTheLook_NamingIt()
    {
        _temp.WriteFile("docs/v2/page.md", "page\n");
        var link = Path.Combine(Disk.ResolveLinks(_temp.Path), "docs", "latest");
        TestLinks.DirectoryLink(link, _temp.Combine("docs", "v2"));
        var asked = Path.Combine(link, "page.md");

        var standing = Reach(new LedOnce(Disk, asked, asked, always: true)).Standing(asked);

        Assert.Null(standing.Length);
        Assert.Equal(ConfinedPaths.LinksRule, standing.Denied?.Rule);
        Assert.Equal($"'{asked}' was not looked at: the link '{link}' was put on its way after it was decided", standing.Denied?.Reason);
    }

    /// <summary>
    /// A link put at the file's own name since its place was decided refuses the look as one above it does, naming it: it is
    /// neither the file nor none. Red where the walk's links alone refuse: the link is read as a directory, which is no file,
    /// or as a file of its own length.
    /// </summary>
    [Fact]
    public void ALinkPutAtTheFilesOwnName_RefusesTheLook_NamingIt()
    {
        _temp.WriteFile("docs/v2/page.md", "page\n");
        var link = Path.Combine(Disk.ResolveLinks(_temp.Path), "docs", "latest");
        TestLinks.DirectoryLink(link, _temp.Combine("docs", "v2"));

        var standing = Reach(new LedOnce(Disk, link, link, always: true)).Standing(link);

        Assert.Null(standing.Length);
        Assert.Equal($"'{link}' was not looked at: the link '{link}' was put on its way after it was decided", standing.Denied?.Reason);
    }

    /// <summary>The reach of a value over the temporary tree, whose <c>secret/</c> no agent reads.</summary>
    private AgentValueReach Reach(IFileSystem files)
        => AgentValuePlaces.Of(files, new HostPlatform(), () => PolicyGrounds.Of(_temp.Path, [_temp.Path], [_temp.Path], [], [], [new AgentRestriction("Read(secret/**)", AgentPolicySource.Config)]));

    /// <summary>The real file system, but that one path's links lead to <paramref name="led"/>, as they did before they were moved: the first time they are followed, or each time where <paramref name="always"/>.</summary>
    private sealed class LedOnce(IFileSystem inner, string asked, string led, bool always = false) : PassThroughFileSystem(inner)
    {
        private bool _followed;

        public override string ResolveLinks(string path)
        {
            if ((always || !_followed) && Path.GetFullPath(path) == Path.GetFullPath(asked))
            {
                _followed = true;
                return led;
            }

            return base.ResolveLinks(path);
        }
    }
}
