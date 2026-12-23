using DssHarness.Core.Agents.Isolation;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Processes;

namespace DssHarness.Tests;

/// <summary>
/// The table of how the places the isolation hides on the Windows machine's files are held in a WSL distribution
/// (<see cref="HollowedMounts"/>): which mounts open one, told by what each letter stands for there, and which path alone is
/// given up - over a distribution's paths kept in a directory of the test's own, on every system.
/// </summary>
public sealed class HollowedMountsTests : IDisposable
{
    private const string Ssh = "/mnt/c/Users/u/.ssh";

    private readonly TempDirectory _root = new();

    public void Dispose() => _root.Dispose();

    /// <summary>
    /// A mount opens a place where it mounts what the place is in, by a second mount of the drive too, and where its letter is
    /// put over the place or a folder in it, hidden whole at its point; never where a path on it only ends as the place's does.
    /// Red where a mount was told by the end of a path: an SDK's gcloud was hidden, and the letter over the place was not.
    /// </summary>
    /// <param name="over">What <c>S:</c> stands for.</param>
    /// <param name="opened">What of it opens a place.</param>
    [Theory]
    [InlineData(@"C:\Users\u\.ssh", "/mnt/s")]
    [InlineData(@"C:\Users\u\.ssh\old", "/mnt/s")]
    [InlineData(@"C:\Users\u", "/mnt/s/.ssh")]
    [InlineData(@"C:\tools", null)]
    public void AMount_OpensAPlace_ByWhatItsLetterStandsFor_NeverByTheEndOfAPath(string over, string? opened)
    {
        Make($"{Ssh}/id", "/mnt/c/gcloud/sdk", "/mnt/d/gcloud/sdk", "/mnt/d/.ssh/id", "/mnt/c/Users/u/AppData/Roaming/gcloud/key", "/mnt/s/.ssh/id", "/home/me/win/.ssh/id");

        var made = Of([Ssh, "/mnt/c/Users/u/AppData/Roaming/gcloud"], [("/mnt/c", @"C:\"), ("/mnt/d", @"D:\"), ("/mnt/s", @"S:\"), ("/home/me/win", @"C:\Users\u")], over);

        Assert.Empty(made.Untold);
        Assert.Equal(
            new[] { Ssh, "/mnt/c/Users/u/AppData/Roaming/gcloud", "/home/me/win/.ssh", opened }.OfType<string>().Order(StringComparer.Ordinal),
            made.Openings.Where(opening => opening.Why is null).Select(opening => opening.Path).Order(StringComparer.Ordinal));
        Assert.Equal(opened == "/mnt/s" ? ["/mnt/s"] : [], made.Openings.Where(opening => opening.Whole).Select(opening => opening.Path));
        Assert.Contains(new HollowedEntry("/mnt/c/gcloud", HollowedAs.Read, null), Assert.Single(made.Mounts, mount => mount.Point == "/mnt/c").Entries);
    }

    /// <summary>
    /// What a mount opens that nothing tells is said, never guessed: a letter where that machine told none, and a share whose
    /// machine is not told - and what stands on it at the end of a place's path is hidden all the same, as no better word is
    /// there; the place's own drive, whose letter is one with the place's, is told. Red where such a path was read.
    /// </summary>
    [Fact]
    public void AMountNothingTells_IsSaid_AndThePlacesOwnDriveIsHeld()
    {
        Make($"{Ssh}/id", "/mnt/s/id", "/mnt/n/.ssh/id", "/mnt/n/doc");

        var made = Of([Ssh], [("/mnt/c", @"C:\"), ("/mnt/s", @"S:\"), ("/mnt/n", @"\\nas\home")], over: null);

        Assert.Equal([new(Ssh, Ssh, Whole: false), new HollowedOpening(Ssh, "/mnt/n/.ssh", Whole: false)], made.Openings);
        Assert.Equal(["'/mnt/n' mounts '", "'/mnt/s' mounts '"], made.Untold.Select(why => why[..17]).Order(StringComparer.Ordinal));
        Assert.Contains("told no letters", made.Untold[0], StringComparison.Ordinal);
    }

    /// <summary>
    /// A place that is not there is held by what is listed on the way to it, whichever name of the way is the first not there,
    /// and nothing stands in the mount for it; one whose way is spelt by a short name, which stands, is given up with why.
    /// Red where a place that is not there was passed over: what comes to be there while the work runs was read.
    /// </summary>
    [Fact]
    public void APlaceThatIsNotThere_IsHeldByWhatIsListedOnItsWay()
    {
        Make("/mnt/c/Users/u/doc", "/mnt/c/Users/longname/doc");

        var files = new Distribution(_root.Path) { Short = ("/mnt/c/Users/LONGNA~1", "/mnt/c/Users/longname") };
        var made = Of([Ssh, "/mnt/c/gone/deep/keys", "/mnt/c/Users/LONGNA~1/.aws"], [("/mnt/c", @"C:\")], over: null, files: files);
        var mount = Assert.Single(made.Mounts);

        Assert.Equal([Ssh, "/mnt/c/gone/deep/keys"], made.Openings.Where(opening => opening is { Why: null, Absent: true }).Select(opening => opening.Path));
        Assert.Contains("may be a short name", Assert.Single(made.Openings, opening => opening.Why is not null).Why, StringComparison.Ordinal);
        Assert.Contains(new HollowedEntry("/mnt/c/Users/u/doc", HollowedAs.Read, null), mount.Entries);
        Assert.Contains(new HollowedEntry("/mnt/c/Users/u", HollowedAs.Way, null), mount.Entries);
        Assert.DoesNotContain(mount.Entries, entry => entry.Path.Contains("gone", StringComparison.Ordinal) || entry.Path.Contains(".ssh", StringComparison.Ordinal));
    }

    /// <summary>
    /// A path that cannot be held gives up itself alone, saying why: what the work needs is on its mount, or its mount is inside
    /// what the work writes, which is then not made anew; a name of it is a short one; or a directory on its way cannot be listed.
    /// </summary>
    [Fact]
    public void APathThatCannotBeHeld_GivesUpItselfAlone_SayingWhy()
    {
        Make($"{Ssh}/id", "/mnt/c/Users/v/.ssh/id", "/mnt/c/Users/longname/.aws/key", "/home/me/repo/win/.ssh/id", "/mnt/w/Users/u/.ssh/id", "/mnt/w/tree/file");

        var files = new Distribution(_root.Path) { Unlisted = "/mnt/c/Users/v", Short = ("/mnt/c/Users/LONGNA~1", "/mnt/c/Users/longname") };
        var made = Of(
            [Ssh, "/mnt/c/Users/v/.ssh", "/mnt/c/Users/LONGNA~1/.aws"],
            [("/mnt/c", @"C:\"), ("/home/me/repo/win", @"C:\Users\u"), ("/mnt/w", @"C:\")],
            over: null,
            files,
            stands: ["/mnt/w/tree"],
            written: ["/home/me/repo"]);

        Assert.Equal(
            [
                (Ssh, null),
                ("/mnt/c/Users/LONGNA~1/.aws", "'/mnt/c/Users' lists no 'LONGNA~1', which may be a short name"),
                ("/mnt/c/Users/v/.ssh", "'/mnt/c/Users/v', on the way to them, could not be listed: Access to the path is denied"),
                ("/home/me/repo/win/.ssh", "'/home/me/repo/win', a mount that reaches them, is inside '/home/me/repo', which the work writes"),
                ("/mnt/w/Users/u/.ssh", "the work writes '/mnt/w/tree', on a mount that reaches them"),
            ],
            made.Openings.Select(opening => (opening.Path, opening.Why)).Where(opening => !opening.Path.StartsWith("/mnt/w/Users/", StringComparison.Ordinal) || opening.Path == "/mnt/w/Users/u/.ssh").OrderBy(opening => opening.Path == Ssh ? 0 : opening.Path.StartsWith("/mnt/c", StringComparison.Ordinal) ? 1 : 2).ThenBy(opening => opening.Path, StringComparer.Ordinal).ToList());

        var mount = Assert.Single(made.Mounts);

        Assert.Equal(("/mnt/c", $"{Ssh} /mnt/c/Users/LONGNA~1/.aws"), (mount.Point, string.Join(' ', mount.LeftOut.Order(StringComparer.Ordinal).Reverse())));
        Assert.Contains(new HollowedEntry("/mnt/c/Users/v", HollowedAs.Read, null), mount.Entries);
    }

    /// <summary>
    /// An entry on the way that this process may not look at, as C:\'s own pagefile.sys, or a link it may not read, is left out
    /// alone. Red where one kept every place from being hidden.
    /// </summary>
    /// <param name="unread">What may not be read.</param>
    [Theory]
    [InlineData("/mnt/c/pagefile.sys")]
    [InlineData("/mnt/c/Documents and Settings")]
    public void AnEntryThatMayNotBeRead_IsLeftOutAlone(string unread)
    {
        Make($"{Ssh}/id", "/mnt/c/sdk/sdk.h", "/mnt/c/pagefile.sys");
        TestLinks.DirectoryLink(_root.Path + "/mnt/c/Documents and Settings", _root.Path + "/mnt/c/Users");

        var made = Of([Ssh], [("/mnt/c", @"C:\")], over: null, new Distribution(_root.Path) { Unread = unread });
        var entries = Assert.Single(made.Mounts).Entries.Select(entry => entry.Path).ToList();

        Assert.Equal([new HollowedOpening(Ssh, Ssh, Whole: false)], made.Openings);
        Assert.Equal((true, true, false), (entries.Contains("/mnt/c/sdk"), entries.Contains("/mnt/c/Users/u"), entries.Contains(unread)));
    }

    /// <summary>
    /// A hidden place on a mount made anew that was not left out of it is hidden by its own rule, laid after the mount; one left
    /// out, or below it, is named by none, for it is not there. Red where a mount made anew took every rule on it away.
    /// </summary>
    [Fact]
    public void AHiddenPlaceOnAMountMadeAnew_KeepsItsOwnRule_UnlessItWasLeftOut()
    {
        var profile = new IsolationProfile([new(Ssh, Directory: true), new($"{Ssh}/old", Directory: true), new("/mnt/c/keys/2024", Directory: true)], [])
        {
            Hollowed = [new HollowedMount("/mnt/c", [new("/mnt/c/keys", HollowedAs.Read, null)]) { LeftOut = [Ssh] }],
        };
        var line = string.Join(' ', new Bubblewrap("bwrap", "0.8.0", []).Command(profile, "program", []).Arguments);

        Assert.Contains("--remount-ro /mnt/c --tmpfs /mnt/c/keys/2024 --remount-ro /mnt/c/keys/2024", line, StringComparison.Ordinal);
        Assert.DoesNotContain(Ssh, line, StringComparison.Ordinal);
    }

    /// <summary>
    /// A command line over what the mechanism takes on one, the program's own arguments counted, gives up the largest mount made
    /// anew that may be, says it once, and starts; one whose arguments fit gives up none; and one no giving up makes fit starts
    /// nothing. A listing of 300 names is 900 arguments. Red where the program's arguments were not counted.
    /// </summary>
    [Fact]
    public void ACommandLineWithTheProgramsArguments_ThatDoesNotFit_GivesUpTheLargestMount_AndSaysIt()
    {
        HollowedMount Mount(string point, int names) => new(point, [.. Enumerable.Range(0, names).Select(at => new HollowedEntry($"{point}/{at}", HollowedAs.Read, null))])
        {
            LeftOut = [$"{point}/.ssh"],
            Less = new HollowedLess(null, [$"{point}/.ssh"], [$"read at {point}"]),
        };

        var said = new List<string>();
        var profile = new IsolationProfile([new("/mnt/c/.ssh", Directory: true), new("/mnt/d/.ssh", Directory: true)], []) { Hollowed = [Mount("/mnt/d", 10), Mount("/mnt/c", 300)] };
        var isolation = new ProcessIsolation(new Bubblewrap("bwrap", "0.8.0", []), profile) { Says = said.Add };
        var none = isolation.Command("program", []).Arguments.Count;

        Assert.Equal(900 + 30 + (2 * 4), none - isolation.Mechanism.Command(IsolationProfile.Nothing, "program", []).Arguments.Count);
        Assert.Equal(9000, isolation.Command("program", [.. Enumerable.Repeat("a", 9000 - none)]).Arguments.Count);
        Assert.Empty(said);

        var line = isolation.Command("program", [.. Enumerable.Repeat("a", 9001 - none)]).Arguments;

        Assert.Equal((9001 - 904, 1), (line.Count, said.Count));
        Assert.Equal(("read at /mnt/c", true, false), (said[0], line.Contains("/mnt/d/9"), line.Any(argument => argument.StartsWith("/mnt/c", StringComparison.Ordinal))));
        Assert.Contains("more than the 9000 bubblewrap takes on one", Assert.Throws<ProgramStartException>(() => isolation.Command("program", [.. Enumerable.Repeat("a", 9000)])).Message, StringComparison.Ordinal);
    }

    private HollowedMounts Of(
        IReadOnlyList<string> places,
        (string Point, string Place)[] mounts,
        string? over,
        Distribution? files = null,
        IReadOnlyList<string>? stands = null,
        IReadOnlyList<string>? written = null)
    {
        files ??= new Distribution(_root.Path);

        var table = WindowsMountTable.Read("25 1 8:32 / / rw,relatime - ext4 /dev/sdc rw\n"
            + string.Concat(mounts.Select((mount, at) => $"{50 + at} 25 0:{50 + at} / {mount.Point} rw,noatime - 9p {mount.Place.Replace(@"\", @"\134", StringComparison.Ordinal)} rw,aname=drvfs;path={mount.Place}\n")));
        var letters = WindowsDouble.Disks();

        if (over is not null)
        {
            letters.Devices["S:"] = $@"\??\{over}";
        }

        var told = new WindowsHostTold("windows", null, null) { Letters = over is null ? null : letters, LettersWhy = over is null ? "that machine told no letters" : null };

        // The one rule walks the way to what a letter stands for, which this system can only where whole paths begin with '/'.
        string? OnWindows(string path) => OperatingSystem.IsWindows() && over is not null && table.PlaceOf(path) is { } there
            ? SpeltPath.FromWhatItsLetterStandsFor(there, letters) ?? there
            : TreeMachines.PlaceOnWindows(files, table, path, () => told);

        return HollowedMounts.Of(files, table, places, OnWindows, stands ?? [], written ?? [], unseen: _ => false);
    }

    private void Make(params string[] paths)
    {
        foreach (var file in paths)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_root.Path + file)!);
            File.WriteAllText(_root.Path + file, "text");
        }
    }

    /// <summary>A distribution's files, each whole path of it kept below <paramref name="root"/>.</summary>
    private sealed class Distribution(string root) : PassThroughFileSystem(new HarnessFactory().FileSystem)
    {
        /// <summary>An entry this process may not look at, nor read as a link.</summary>
        public string? Unread { get; init; }

        /// <summary>A directory this process may not list.</summary>
        public string? Unlisted { get; init; }

        /// <summary>A directory's short name, which nothing lists, and its long one.</summary>
        public (string Name, string Long) Short { get; init; } = ("/none", "/none");

        public override string ResolveLinks(string path) => path;

        public override PathKind KindOf(string path) => path == Unread && !base.IsLink(At(path)) ? throw Denied() : base.KindOf(At(path));

        public override bool DirectoryExists(string path) => base.DirectoryExists(At(path));

        public override bool FileExists(string path) => base.FileExists(At(path));

        public override string? SymbolicLinkTarget(string path) => path == Unread ? throw Denied() : base.SymbolicLinkTarget(At(path));

        public override IEnumerable<string> EnumerateFiles(string path, bool recursive) => Named(path, base.EnumerateFiles(At(path), recursive));

        public override IEnumerable<string> EnumerateDirectories(string path) => Named(path, base.EnumerateDirectories(At(path)));

        private IEnumerable<string> Named(string path, IEnumerable<string> entries)
            => path == Unlisted ? throw Denied() : entries.Select(entry => $"{path}/{Path.GetFileName(entry)}");

        private string At(string path) => root + (path.StartsWith(Short.Name, StringComparison.Ordinal) ? Short.Long + path[Short.Name.Length..] : path);

        private static UnauthorizedAccessException Denied() => new("Access to the path is denied.");
    }
}
