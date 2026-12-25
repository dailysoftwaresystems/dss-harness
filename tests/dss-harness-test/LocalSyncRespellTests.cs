using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Results;
using DssHarness.Core.Sync;

namespace DssHarness.Tests;

/// <summary>
/// How a copy renames a directory it spells otherwise than the tree in case alone (<see cref="LocalSyncTransport.RespellAsync"/>):
/// down the way held, each rename a write into the copy, and every failure of it the copy's one refusal of a write
/// (<see cref="SyncRefusals.Unwritten"/>).
/// </summary>
public sealed class LocalSyncRespellTests
{
    /// <summary>
    /// A copy whose root could not be held as the rename began - denied, gone since it was read - is the copy unwritten, as
    /// every other write into it is: unmeasured, naming the rename and the copy and why, and nothing renamed. Red where the
    /// root's hold stood outside the refusal's reach: the system's failure was raised raw, a defect of this tool here and a
    /// failed leg at a host.
    /// </summary>
    [Fact]
    public async Task ACopyWhoseRootCouldNotBeHeld_IsUnwritten_Unmeasured_NothingRenamed()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();

        Directory.CreateDirectory(temp.Combine("Src"));

        var transport = SyncKit.Transport(harness, new UnheldRoot(harness.FileSystem));
        var refused = await Assert.ThrowsAsync<HarnessException>(
            () => transport.RespellAsync(temp.Path, [new RespeltDirectory("Src", "src")], _ => { }, TestContext.Current.CancellationToken));

        Assert.Equal(
            (LegExit.InputsMoved, true, $"'Src/' could not be renamed 'src/', as the tree spells it, in '{temp.Path}': Access to the path is denied. Run again once it can be written."),
            (refused.ExitCode, refused.Unmeasured, refused.Message));
        Assert.Equal(LegVerdict.Unmeasured, Verdicts.ForFailure(refused)?.Verdict);
        Assert.Equal(["Src"], Directory.GetDirectories(temp.Path).Select(Path.GetFileName));
    }

    /// <summary>
    /// A rename the system refuses - the device not ready - is the copy unwritten: unmeasured, naming the way, the copy and
    /// why, and every rename made before it that nothing said - where nothing says each way as it is made, as a host's agent
    /// does not (unsaid), a whole way earlier in the request, and the part of its own way renamed above it; where each way is
    /// said as it is made (said), that part alone, the earlier way said once already - so the copy never changes with no line
    /// saying how, nor says one twice; what was renamed stays renamed. Red where the renames made before it went unsaid, where
    /// a way said as it was made was said again in the refusal, or where the catch was dropped and the system's failure
    /// escaped raw.
    /// </summary>
    /// <param name="given">Whether each way is said as it is made.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ARenameTheSystemRefuses_IsUnwritten_NamingTheRenamesMadeBeforeIt(bool given)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var said = new List<RespeltDirectory>();

        Directory.CreateDirectory(temp.Combine("docs", "api"));
        Directory.CreateDirectory(temp.Combine("Src", "Lib"));

        var transport = SyncKit.Transport(harness, new HeldThrough(harness.FileSystem, new UnrenamedNative("Lib")));
        var refused = await Assert.ThrowsAsync<HarnessException>(
            () => transport.RespellAsync(temp.Path, [new RespeltDirectory("docs/api", "Docs/Api"), new RespeltDirectory("Src/Lib", "src/lib")], given ? said.Add : (Action<RespeltDirectory>?)null, TestContext.Current.CancellationToken));
        var before = given ? "'Src/' to 'src/'" : "'docs/api/' to 'Docs/Api/', 'Src/' to 'src/'";

        Assert.Equal(
            (LegExit.InputsMoved, true, $"'Src/Lib/' could not be renamed 'src/lib/', as the tree spells it, in '{temp.Path}': The device is not ready. "
                + $"Renamed before it, as the tree spells them: {before}. Run again once it can be written."),
            (refused.ExitCode, refused.Unmeasured, refused.Message));
        List<RespeltDirectory> sayingAsItWent = given ? [new RespeltDirectory("docs/api", "Docs/Api")] : [];

        Assert.Equal(sayingAsItWent, said);
        Assert.Equal(["Docs", "src"], Directory.GetDirectories(temp.Path).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        Assert.Equal(["Api"], Directory.GetDirectories(temp.Combine("Docs")).Select(Path.GetFileName));
        Assert.Equal(["Lib"], Directory.GetDirectories(temp.Combine("src")).Select(Path.GetFileName));
    }

    /// <summary>
    /// Every way of a respelling is asked inside the copy - each spelling joined to its root as every path a sync acts on is -
    /// before the first is renamed: on Windows a later way naming 'Dir ', which it would take for 'Dir', is refused naming it
    /// with nothing renamed, the earlier way 'Alpha' kept as it was - where nothing says each way as it is made, as a host's
    /// agent does not, a rename made before the refusal would go unsaid. Red where each way was asked only as its turn came:
    /// 'Alpha' was renamed first.
    /// </summary>
    [Fact]
    public async Task AWayTheCopysMachineRefuses_IsRefusedBeforeAnyWayIsRenamed()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows takes a name ending in a space for another.");

        using var temp = new TempDirectory();

        Directory.CreateDirectory(temp.Combine("Alpha"));

        var refused = await Assert.ThrowsAsync<HarnessException>(
            () => SyncKit.Transport(new HarnessFactory()).RespellAsync(
                temp.Path,
                [new RespeltDirectory("Alpha", "alpha"), new RespeltDirectory("Dir ", "dir ")],
                said: null,
                TestContext.Current.CancellationToken));

        Assert.Equal(
            (HarnessExit.Refused, "'Dir ' names 'Dir ', which this machine would take for another name - Windows drops the spaces and dots a "
                + "name ends with, takes a device's name for the device, reads a '\\' in a name as a separator and a ':' as a drive or a "
                + "stream, and holds no '*', '?', '\"', '<', '>', '|' or control character in a name - so a sync will not touch it."),
            (refused.ExitCode, refused.Message));
        Assert.Equal(["Alpha"], Directory.GetDirectories(temp.Path).Select(Path.GetFileName));
    }

    /// <summary>
    /// Each way renamed is said as it is made, before a stop is asked again: a stop that comes after the first of two ways
    /// leaves that one said and the second not begun, so the copy never changes with no line saying how. Red where the ways
    /// were said only once all of them were renamed: the stop left the first renamed with nothing said.
    /// </summary>
    [Fact]
    public async Task AStopAfterTheFirstOfTwoWays_LeavesTheFirstSaid_AndTheSecondNotBegun()
    {
        using var temp = new TempDirectory();
        Directory.CreateDirectory(temp.Combine("Docs"));
        Directory.CreateDirectory(temp.Combine("Src"));
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var said = new List<RespeltDirectory>();

        await Assert.ThrowsAsync<OperationCanceledException>(
            () => SyncKit.Transport(new HarnessFactory()).RespellAsync(
                temp.Path,
                [new RespeltDirectory("Docs", "docs"), new RespeltDirectory("Src", "src")],
                way =>
                {
                    said.Add(way);
                    stop.Cancel();
                },
                stop.Token));

        Assert.Equal([new RespeltDirectory("Docs", "docs")], said);
        Assert.Equal(["Src", "docs"], Directory.GetDirectories(temp.Path).Select(Path.GetFileName).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// A link put at a place a way renames since the copy was read - where the way goes on below it, or where it ends - is
    /// held as itself before anything is done to it, and refused naming it: the copy is refused (13), a refusal of the run,
    /// the link is never renamed, and
    /// nothing is renamed where it leads, outside the copy. Red where the walk renamed what stood at the place before it held
    /// it - the link renamed, and at the way's end never refused - or went through it by its path: the directory outside was
    /// renamed.
    /// </summary>
    /// <param name="way">The way renamed, as the copy spells it; the link is its first directory.</param>
    [Theory]
    [InlineData("Src/Inner")]
    [InlineData("Src")]
    public async Task ALinkAtAPlaceAWayRenames_IsRefused_NothingRenamed(string way)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var copy = temp.Combine("copy");
        var outside = temp.Combine("outside");
        var to = way.ToLowerInvariant();

        Directory.CreateDirectory(Path.Combine(outside, "Inner"));
        Directory.CreateDirectory(copy);
        TestLinks.DirectoryLink(Path.Combine(copy, "Src"), outside);

        var refused = await Assert.ThrowsAsync<HarnessException>(
            () => SyncKit.Transport(harness).RespellAsync(copy, [new RespeltDirectory(way, to)], _ => { }, TestContext.Current.CancellationToken));

        Assert.Equal(
            (HarnessExit.Refused, false, $"'{way}/' could not be renamed '{to}/', as the tree spells it, in '{copy}': "
                + $"'{Path.Combine([copy, .. to.Split('/')])}' is reached through the link '{Path.Combine(copy, "Src")}', which the tool never "
                + "follows in a place an isolated process writes."),
            (refused.ExitCode, refused.Unmeasured, refused.Message));
        Assert.Equal(["Src"], Directory.GetFileSystemEntries(copy).Select(Path.GetFileName));
        Assert.Equal(["Inner"], Directory.GetDirectories(outside).Select(Path.GetFileName));
        Assert.Same(refused, KnownCauses.RefusalOfTheRun(refused));
    }

    /// <summary>
    /// A link below a directory a way renamed is refused naming it as the copy now spells the way to it - the directory
    /// above held by its new name - and the rename made above it is said. Red where the directory renamed was still named
    /// by its old spelling.
    /// </summary>
    [Fact]
    public async Task ALinkBelowARenamedDirectory_IsNamedByTheNewSpelling()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var copy = temp.Combine("copy");
        var outside = temp.Combine("outside");

        Directory.CreateDirectory(outside);
        Directory.CreateDirectory(Path.Combine(copy, "Src"));
        TestLinks.DirectoryLink(Path.Combine(copy, "Src", "Inner"), outside);

        var refused = await Assert.ThrowsAsync<HarnessException>(
            () => SyncKit.Transport(harness).RespellAsync(copy, [new RespeltDirectory("Src/Inner", "src/inner")], _ => { }, TestContext.Current.CancellationToken));

        Assert.Equal(
            (HarnessExit.Refused, $"'Src/Inner/' could not be renamed 'src/inner/', as the tree spells it, in '{copy}': "
                + $"'{Path.Combine(copy, "src", "inner")}' is reached through the link '{Path.Combine(copy, "src", "Inner")}', which the tool never "
                + "follows in a place an isolated process writes. Renamed before it, as the tree spells them: 'Src/' to 'src/'."),
            (refused.ExitCode, refused.Message));
        Assert.Equal(["Inner"], Directory.GetFileSystemEntries(Path.Combine(copy, "src")).Select(Path.GetFileName));
    }

    /// <summary>
    /// Something put at a directory's name between its hold and its rename, which Linux and macOS rename by that name in the
    /// directory's place, is what the same run meets again - a leg's work in its own copy - so the rename is refused naming
    /// both and the copy refused (13), as for the same link met at the hold: a link as one on the way, a directory as not the
    /// directory held, with the remedy of removing it. Red where the refusal was the system's plain failure, which the
    /// sync read as the machine's: the legs unmeasured, run again to meet it again.
    /// </summary>
    /// <param name="link">Whether a link is put at the name; a directory otherwise.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SomethingPutAtADirectorysNameAsItIsRenamed_RefusesTheCopy_NamingBoth(bool link)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows renames the directory held by its handle, never what is at its name: HeldDirectoryTests.ADirectoryRenamedAsItIsHeld_IsTheOneRenamed_ALinkPutAtItsNameNeverRenamedUnsaid holds it there.");

        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var copy = temp.Combine("copy");
        var outside = temp.Combine("outside");

        Directory.CreateDirectory(outside);
        Directory.CreateDirectory(Path.Combine(copy, "Src"));

        var transport = SyncKit.Transport(harness, new HeldThrough(harness.FileSystem, new HeldDirectoryTests.PutAtRename(copy, "Src", "moved", link ? outside : null)));
        var refused = await Assert.ThrowsAsync<HarnessException>(
            () => transport.RespellAsync(copy, [new RespeltDirectory("Src", "src")], _ => { }, TestContext.Current.CancellationToken));
        var (renamedTo, heldAt) = (Path.Combine(copy, "src"), Path.Combine(copy, "Src"));
        var why = link
            ? $"'{renamedTo}' is a link put at '{heldAt}' since the directory there was held, and was renamed in its place: the tool never follows a link in a place an isolated process writes."
            : $"'{renamedTo}' is not the directory '{heldAt}' held before it was renamed: what stood at '{heldAt}' was put there since, and was renamed in its place. Remove what is there, then run again.";

        Assert.Equal(
            (HarnessExit.Refused, false, $"'Src/' could not be renamed 'src/', as the tree spells it, in '{copy}': {why}"),
            (refused.ExitCode, refused.Unmeasured, refused.Message));
        Assert.Same(refused, KnownCauses.RefusalOfTheRun(refused));
    }

    /// <summary>A system on which the entry <paramref name="refused"/> cannot be renamed, by its name or as it is held: the device is not ready.</summary>
    internal sealed class UnrenamedNative(string refused) : PassThroughNative
    {
        public override void RenameHeld(Microsoft.Win32.SafeHandles.SafeFileHandle parent, string name, Microsoft.Win32.SafeHandles.SafeFileHandle held, string newName, bool replace, WalkedPath from, WalkedPath to)
        {
            if (string.Equals(name, refused, StringComparison.Ordinal))
            {
                throw new IOException("The device is not ready.");
            }

            base.RenameHeld(parent, name, held, newName, replace, from, to);
        }

        public override void Rename(Microsoft.Win32.SafeHandles.SafeFileHandle fromParent, string fromName, Microsoft.Win32.SafeHandles.SafeFileHandle toParent, string toName, bool replace, string from, string to)
        {
            if (string.Equals(fromName, refused, StringComparison.Ordinal))
            {
                throw new IOException("The device is not ready.");
            }

            base.Rename(fromParent, fromName, toParent, toName, replace, from, to);
        }
    }

    /// <summary>A file system on which no directory can be held: each hold is denied.</summary>
    private sealed class UnheldRoot(IFileSystem inner) : PassThroughFileSystem(inner)
    {
        public override HeldDirectory Hold(string anchor, string directory, bool make, string? asked = null)
            => throw new UnauthorizedAccessException("Access to the path is denied.");
    }
}
