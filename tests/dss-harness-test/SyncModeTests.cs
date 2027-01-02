using DssHarness.Core.Configuration;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;
using DssHarness.Core.Sync;

namespace DssHarness.Tests;

/// <summary>
/// Whether a file can be run, from a tree into its copies: a script a set-up, a runner or a build starts by its path starts in
/// a copy as it does in the tree, and git shows none changed there. Windows keeps no such thing with a file, so what a copy
/// that keeps it is given is told there by a double of one (<see cref="RecordingTransport.Running"/>), and by real files on
/// Linux and macOS.
/// </summary>
public sealed class SyncModeTests
{
    private const string Script = "scripts/x.sh";
    private const string Plain = "src/a.c";

    /// <summary>The bytes of a piece where a row has a file cross in pieces: more than any file a tree here is seeded with holds, so that file alone does.</summary>
    private const int Piece = 256 * 1024;

    private const UnixFileMode OwnersAlone = UnixFileMode.UserRead | UnixFileMode.UserWrite;

    /// <summary>
    /// A script the tree's index records as one that can be run lands in a copy as one, where git goes by that record - a tree
    /// on Windows - whatever the disk says; a second sync writes nothing; and a file whose bit alone differs, changed in the
    /// tree either way or in the copy, is written again, it alone, as nothing overwritten. Red where a sync wrote every file
    /// with no mode, and planned by content alone.
    /// </summary>
    [Fact]
    public async Task AScriptTheIndexRecordsAsOneToRun_LandsAsOne_AndTheBitAloneIsAChange()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, token);
        var copy = SyncKit.CopyPath(temp);
        var running = new Dictionary<string, bool>(StringComparer.Ordinal);

        await GitAsync(harness, temp.Path, token, "config", "core.filemode", "false");
        await GitAsync(harness, temp.Path, token, "update-index", "--chmod=+x", Script);

        try
        {
            var first = await SyncAsync();

            Assert.Contains((Script, true), first.Transport.WrittenRunning);
            Assert.Contains((Plain, false), first.Transport.WrittenRunning);
            Assert.Equal([Script], first.Transport.IndexedRunning.Single());
            Assert.Equal((true, false), (running[Script], running[Plain]));

            Assert.True((await SyncAsync()).Result.Plan.IsUpToDate);

            // The copy's changed there, then the tree's, each the only file written.
            running[Script] = false;
            await AloneAsync(true);

            await GitAsync(harness, temp.Path, token, "update-index", "--chmod=-x", Script);
            await AloneAsync(false);

            await GitAsync(harness, temp.Path, token, "update-index", "--chmod=+x", Script);
            await AloneAsync(true);
            Assert.True((await SyncAsync()).Result.Plan.IsUpToDate);
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }

        async Task<(SyncResult Result, RecordingTransport Transport)> SyncAsync()
        {
            var transport = new RecordingTransport(SyncKit.Transport(harness)) { Running = running };

            return (await service.SyncAsync(temp.Path, transport, copy, new SyncOptions(), token), transport);
        }

        async Task AloneAsync(bool runs)
        {
            var (result, transport) = await SyncAsync();

            Assert.Equal([Script], result.Plan.Writes.Select(entry => entry.Path));
            Assert.Equal([Script], result.Plan.RunningAlone);
            Assert.Empty(result.Plan.Overwrites);
            Assert.Equal((Script, runs), Assert.Single(transport.WrittenRunning, file => file.Path == Script));
            Assert.Equal(runs, running[Script]);
        }
    }

    /// <summary>
    /// A copy on a file system that keeps no such thing - git found so as it made the repository there - is never found changed
    /// for it, whatever its files answer; and its index records each file as the tree holds it, so git shows nothing changed
    /// there. Through a host's agent as here. Red where the copy's index recorded every file as one that cannot be run.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACopyThatKeepsNoBit_IsNeverChangedForIt_AndGitShowsNothingChangedThere(bool throughAnAgent)
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, token);
        var copy = SyncKit.CopyPath(temp);

        await RunsAsync(harness, temp, Script, true, token);
        await harness.CommitAllAsync(temp.Path, "a script to run", token);

        await using ISyncTransport reached = throughAnAgent ? SyncKit.AgentHere(harness) : SyncKit.Transport(harness);

        ISyncTransport Transport() => reached;

        try
        {
            await service.SyncAsync(temp.Path, Transport(), copy, new SyncOptions(), token);
            await GitAsync(harness, copy, token, "config", "core.filemode", "false");

            // As such a file system answers for every file, whatever it is told.
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(Path.Combine(copy, Script), OwnersAlone);
                File.SetUnixFileMode(Path.Combine(copy, Plain), OwnersAlone | UnixFileMode.UserExecute);
            }

            var again = await service.SyncAsync(temp.Path, Transport(), copy, new SyncOptions(), token);

            Assert.True(again.Plan.IsUpToDate);
            Assert.Equal("100755", await RecordedAsync(harness, copy, Script, token));
            Assert.Equal("100644", await RecordedAsync(harness, copy, Plain, token));
            Assert.Equal(string.Empty, await ChangedAsync(harness, copy, token));
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }
    }

    /// <summary>
    /// Real files: a script the tree's disk keeps as one to run starts by its path in the copy, written whole or a piece at a
    /// time, here or by a host's agent; a second sync changes nothing; a copy made before, its script one nothing may start,
    /// is mended by the next, and one that lost the bit in the tree loses it there; and git shows nothing changed.
    /// </summary>
    [Theory]
    [InlineData(false, null)]
    [InlineData(true, null)]
    [InlineData(true, Piece)]
    public async Task AScriptOnADiskThatKeepsTheBit_StartsByItsPathInTheCopy(bool throughAnAgent, int? pieceBytes)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows keeps no execute bit with a file.");

        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, token);
        var copy = SyncKit.CopyPath(temp);
        var script = Path.Combine(copy, Script);
        var sent = new List<(string Path, long Offset, int Bytes)>();

        // The one file of the tree larger than a piece, and of two pieces: each piece starts an agent of its own.
        if (pieceBytes is { } piece)
        {
            temp.WriteFile(Script, "#!/bin/sh\necho ran\n#".PadRight(piece + 1, '-') + "\n");
        }

        await RunsAsync(harness, temp, Script, true, token);
        await harness.CommitAllAsync(temp.Path, "a script to run", token);

        try
        {
            Assert.False((await SyncAsync()).Plan.IsUpToDate);
            Assert.Equal(pieceBytes is null ? [] : [(Script, 0L, Piece), (Script, Piece, 2)], sent);

            var started = await harness.ProcessRunner.RunAsync(new ProcessRequest { FileName = script, WorkingDirectory = copy }, token);

            Assert.Equal((0, string.Empty), (started.ExitCode, started.StandardError));
            Assert.Equal("ran", started.StandardOutput.Trim());
            Assert.False(Runs(Path.Combine(copy, Plain)));
            Assert.Equal(string.Empty, await ChangedAsync(harness, copy, token));
            Assert.True((await SyncAsync()).Plan.IsUpToDate);

            // As a release before this one left it.
            KeptToItsOwner(script);
            Assert.Equal([Script], (await SyncAsync()).Plan.RunningAlone);
            Assert.True(Runs(script));

            // Kept to its owner alone there, it stays so, and only its owner may run it.
            Assert.True(ItsOwnersAloneToRun(script));

            await RunsAsync(harness, temp, Script, false, token);
            await harness.CommitAllAsync(temp.Path, "no script to run", token);
            Assert.Equal([Script], (await SyncAsync()).Plan.RunningAlone);
            Assert.False(Runs(script));
            Assert.Equal(string.Empty, await ChangedAsync(harness, copy, token));
        }
        finally
        {
            SyncKit.DeleteIfPresent(copy);
        }

        async Task<SyncResult> SyncAsync()
        {
            await using var transport = new RecordingTransport(throughAnAgent ? SyncKit.AgentHere(harness, pieceBytes) : SyncKit.Transport(harness));
            var result = await service.SyncAsync(temp.Path, transport, copy, new SyncOptions(), token);

            sent.AddRange(transport.PiecesSent);
            return result;
        }
    }

    /// <summary>
    /// Where git goes by its indexes, a script of a submodule, and of another repository in the tree, is told by that one's own
    /// index, and one in conflict by its own side's entry. Red where the tree's own index alone was read, at no conflict.
    /// </summary>
    [Fact]
    public async Task AScriptOfARepositoryInTheTree_AndOneInConflict_AreToldByTheEntriesGitGoesBy()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, token);

        await GitAsync(harness, temp.Path, token, "config", "core.filemode", "false");

        foreach (var repository in new[] { "module", "beside" })
        {
            Directory.CreateDirectory(temp.Combine(repository));
            await harness.InitializeGitRepositoryAsync(temp.Combine(repository), token);
            temp.WriteFile($"{repository}/build.sh", "#!/bin/sh\n");
            temp.WriteFile($"{repository}/note.txt", "note\n");
            await GitAsync(harness, temp.Combine(repository), token, "config", "core.filemode", "false");
            await GitAsync(harness, temp.Combine(repository), token, "add", "-A");
            await GitAsync(harness, temp.Combine(repository), token, "update-index", "--chmod=+x", "build.sh");
        }

        await harness.CommitAllAsync(temp.Combine("module"), "a module", token);
        await GitAsync(harness, temp.Path, token, "add", "module");
        Assert.Equal("160000", await RecordedAsync(harness, temp.Path, "module", token));

        // This side's entry can be run and the other's cannot, and what both came from cannot; and the other way about.
        var blob = (await GitAsync(harness, temp.Path, token, "hash-object", "-w", Plain)).Trim();
        temp.WriteFile("ours.sh", "a\n");
        temp.WriteFile("theirs.sh", "a\n");
        temp.WriteFile("base.sh", "a\n");
        await IndexedAsync(
            $"100644 {blob} 1\tours.sh\n100755 {blob} 2\tours.sh\n100644 {blob} 3\tours.sh\n"
            + $"100755 {blob} 1\ttheirs.sh\n100644 {blob} 2\ttheirs.sh\n100755 {blob} 3\ttheirs.sh\n"
            + $"100755 {blob} 1\tbase.sh\n100644 {blob} 3\tbase.sh\n");

        using var reading = await service.ReadSourceAsync(temp.Path, token);

        Assert.Equal(
            [("base.sh", true), ("beside/build.sh", true), ("beside/note.txt", false), ("module/build.sh", true), ("module/note.txt", false), ("ours.sh", true), ("theirs.sh", false)],
            reading.Files.Entries.Values
                .Where(entry => entry.Path.EndsWith("build.sh", StringComparison.Ordinal) || entry.Path.EndsWith("note.txt", StringComparison.Ordinal)
                    || entry.Path is "ours.sh" or "theirs.sh" or "base.sh")
                .OrderBy(entry => entry.Path, StringComparer.Ordinal)
                .Select(entry => (entry.Path, entry.Executable!.Value)));

        async Task IndexedAsync(string entries)
        {
            var written = await harness.ProcessRunner.RunAsync(
                new ProcessRequest { FileName = "git", Arguments = ["update-index", "--index-info"], WorkingDirectory = temp.Path, StandardInput = ChildInput.Of(entries) },
                token);

            Assert.Equal((0, string.Empty), (written.ExitCode, written.StandardError));
        }
    }

    /// <summary>
    /// A file the index spells in another case is told by that entry on a tree that finds names in any case, the spelling the
    /// disk has asked first; one no index holds cannot be run; and of one below a repository whose index could not be listed
    /// nothing is said, so what its copy holds stays.
    /// </summary>
    [Fact]
    public void AFileIsToldByTheEntryItsTreeFinds_AndNothingIsSaidBelowAnIndexThatCouldNotBeListed()
    {
        var recorded = new RecordedExecutable(
            new Dictionary<string, bool>(StringComparer.Ordinal) { ["Scripts/x.sh"] = true, ["a.sh"] = false, ["A.sh"] = true },
            new HashSet<string>(StringComparer.Ordinal) { "vendor/x" });

        Assert.Equal((true, false), (recorded.Runs("scripts/x.sh", ignoreCase: true), recorded.Runs("scripts/x.sh", ignoreCase: false)));
        Assert.Equal((false, true), (recorded.Runs("a.sh", ignoreCase: true), recorded.Runs("A.sh", ignoreCase: true)));
        Assert.Equal((null, false), (recorded.Runs("vendor/x/deep/build.sh", ignoreCase: true), recorded.Runs("vendor/xy/build.sh", ignoreCase: true)));
    }

    /// <summary>A script whose directory was renamed in case alone on a disk that finds it still is one that can be run, as git shows no change of it.</summary>
    [Fact]
    public async Task AScriptWhoseDirectoryIsInAnotherCaseOnDisk_IsStillOneThatCanBeRun()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, token);

        await GitAsync(harness, temp.Path, token, "config", "core.filemode", "false");
        await GitAsync(harness, temp.Path, token, "update-index", "--chmod=+x", Script);
        Directory.Move(temp.Combine("scripts"), temp.Combine("aside"));
        Directory.Move(temp.Combine("aside"), temp.Combine("Scripts"));
        Assert.SkipUnless(Directory.Exists(temp.Combine("scripts")), "This disk holds the two spellings apart.");

        using var reading = await service.ReadSourceAsync(temp.Path, token);

        Assert.True(reading.Files.Entries["Scripts/x.sh"].Executable);
    }

    /// <summary>
    /// A directory that is no tree of its own, made in a worker's copy, lands with whether its files can be run, on either
    /// road, and what a copy holds is answered with it; and where the repository that holds it keeps no such thing - a mount
    /// that shows every file as one that can be run - it is never found changed for it. Red where a directory with no
    /// repository of its own was believed whatever its file system keeps: every file of it then differed for good.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ADirectoryMadeInACopy_KeepsWhatCanBeRun_AndIsNeverChangedWhereItsRepositoryKeepsNone(bool throughAnAgent)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows keeps no execute bit with a file.");

        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var harness = new HarnessFactory();
        var service = SyncKit.Service(harness);
        await using ISyncTransport transport = throughAnAgent ? SyncKit.AgentHere(harness) : SyncKit.Transport(harness);
        var made = temp.Combine("worker", "deps", "x");

        ItsOwnersToRun(temp.WriteFile("there/bin/tool", "#!/bin/sh\n"));
        temp.WriteFile("there/note.txt", "note\n");
        Directory.CreateDirectory(temp.Combine("worker"));
        await GitAsync(harness, temp.Combine("worker"), token, "init", "--quiet", ".");

        var read = await service.ReadDirectoryAsync(temp.Combine("there"), token);

        await service.SyncDirectoryAsync(read, transport, made, token);
        Assert.Equal((true, false), (Runs(Path.Combine(made, "bin", "tool")), Runs(Path.Combine(made, "note.txt"))));
        Assert.Equal([("bin/tool", true), ("note.txt", false)], await HeldAsync());

        await GitAsync(harness, temp.Combine("worker"), token, "config", "core.filemode", "false");
        ItsOwnersToRun(Path.Combine(made, "note.txt"));
        await service.SyncDirectoryAsync(read, transport, made, token);
        Assert.True(Runs(Path.Combine(made, "note.txt")));
        Assert.Equal([("bin/tool", null), ("note.txt", null)], await HeldAsync());

        async Task<IEnumerable<(string, bool?)>> HeldAsync()
            => (await transport.ReadHeldAsync(made, ["bin/tool", "note.txt"], token)).Select(entry => (entry.Path, entry.Executable));
    }

    /// <summary>
    /// A file its owner may not run and others may is one git records as no file to run, so it is none here; while a program
    /// is still one that would run where anyone may run it. Red where any execute bit made it one.
    /// </summary>
    [Fact]
    public async Task AFileOthersAloneMayRun_IsNoneGitRecordsAsOneToRun()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows keeps no execute bit with a file.");

        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var (harness, service) = await PrepareAsync(temp, token);

        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(temp.Combine(Plain), OwnersAlone | UnixFileMode.GroupRead | UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
        }

        using var reading = await service.ReadSourceAsync(temp.Path, token);

        Assert.False(reading.Files.Entries[Plain].Executable);
        Assert.Equal((true, false), (harness.FilePermissions.IsExecutable(temp.Combine(Plain)), harness.FilePermissions.IsRecordedExecutable(temp.Combine(Plain))));
        Assert.Equal(string.Empty, await ChangedAsync(harness, temp.Path, token));
    }

    /// <summary>
    /// A file kept to its owner alone is replaced by one that is its owner's alone from before its first byte, on both roads
    /// a file is written whole by. Red where the file made beside it stood open to everyone until it was renamed.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheFileMadeBesideOneKeptToItsOwner_IsNeverOpenToOthers(bool held)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows keeps no mode with a file.");

        using var temp = new TempDirectory();
        var files = new HarnessFactory().FileSystem;
        var path = temp.WriteFile("secret.txt", "before");
        var seen = new List<UnixFileMode>();

        KeptToItsOwner(path);

        if (held)
        {
            UnfollowedFiles.Write(files, temp.Path, path, Written);
        }
        else
        {
            files.WriteAtomic(path, Written, TestContext.Current.CancellationToken);
        }

        Assert.Equal([OwnersAlone], seen);
        Assert.Equal("after", File.ReadAllText(path));

        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(OwnersAlone, File.GetUnixFileMode(path));
        }

        void Written(Stream made)
        {
            if (!OperatingSystem.IsWindows())
            {
                seen.Add(File.GetUnixFileMode(((FileStream)made).SafeFileHandle));
            }

            made.Write("after"u8);
        }
    }

    /// <summary>Two sides differ in whether a file can be run only where both say: a side that keeps none differs from no other.</summary>
    [Theory]
    [InlineData(true, false, true)]
    [InlineData(false, true, true)]
    [InlineData(true, true, false)]
    [InlineData(true, null, false)]
    [InlineData(null, true, false)]
    [InlineData(null, null, false)]
    public void OnlyTwoSidesThatBothSay_Differ(bool? one, bool? other, bool differs)
        => Assert.Equal(differs, SyncEntry.RunsOtherwise(one, other));

    /// <summary>
    /// A request that says whether a file can be run in no word this build knows, or not at all, is another build's: refused
    /// before anything is written, in every shape that carries it.
    /// </summary>
    [Theory]
    [InlineData(SyncServe.Write, "a.txt", "HASH", "perhaps", "CONTENT")]
    [InlineData(SyncServe.Write, "a.txt", "HASH", "CONTENT")]
    [InlineData(SyncServe.WriteMany, "a.txt", "HASH", "perhaps", "CONTENT")]
    [InlineData(SyncServe.WriteMany, "a.txt", "HASH", "CONTENT")]
    [InlineData(SyncServe.PlacePieces, "a.txt", "2", "HASH", "perhaps")]
    [InlineData(SyncServe.PlacePieces, "a.txt", "2", "HASH")]
    [InlineData(SyncServe.Index, "perhaps", "a.txt")]
    [InlineData(SyncServe.Index, "a.txt")]
    public async Task ARequestSayingItOtherwise_IsAnotherBuilds(string operation, params string[] words)
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var handler = SyncKit.Handler(SyncKit.Transport(new HarnessFactory()));
        string[] arguments =
        [
            temp.Path,
            .. words.Select(word => word switch
            {
                "HASH" => FileContentHash.Of("a\n"u8),
                "CONTENT" => Convert.ToBase64String("a\n"u8),
                _ => word,
            }),
        ];

        var refused = await Assert.ThrowsAsync<HarnessException>(() => handler.ServeAsync(operation, arguments, token));

        Assert.Equal(HarnessExit.HostUnavailable, refused.ExitCode);
        Assert.Contains("can be run", refused.Message, StringComparison.Ordinal);
        Assert.EndsWith("The two ends are different builds.", refused.Message, StringComparison.Ordinal);
        Assert.False(File.Exists(temp.Combine("a.txt")));
    }

    private static bool Runs(string path)
        => !OperatingSystem.IsWindows() && (File.GetUnixFileMode(path) & UnixFileMode.UserExecute) != 0;

    private static bool ItsOwnersAloneToRun(string path)
        => !OperatingSystem.IsWindows() && File.GetUnixFileMode(path) == (OwnersAlone | UnixFileMode.UserExecute);

    private static void ItsOwnersToRun(string path)
    {
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(path, OwnersAlone | UnixFileMode.UserExecute);
        }
    }

    private static void KeptToItsOwner(string path)
    {
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(path, OwnersAlone);
        }
    }

    /// <summary>Makes <paramref name="path"/> one that can be run, or one that cannot, on a disk that keeps it and in the index.</summary>
    private static async Task RunsAsync(HarnessFactory harness, TempDirectory temp, string path, bool runs, CancellationToken token)
    {
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(temp.Combine(path), runs ? OwnersAlone | UnixFileMode.UserExecute : OwnersAlone);
        }

        await GitAsync(harness, temp.Path, token, "update-index", runs ? "--chmod=+x" : "--chmod=-x", path);
    }

    private static async Task<string> GitAsync(HarnessFactory harness, string directory, CancellationToken token, params string[] arguments)
    {
        var result = await harness.GitClient.RunAsync(directory, arguments, cancellationToken: token);

        Assert.True(result.Succeeded, result.FailureMessage);

        return result.StandardOutput;
    }

    private static async Task<string> RecordedAsync(HarnessFactory harness, string directory, string path, CancellationToken token)
        => Assert.Single(await harness.GitClient.ListIndexAsync(directory, token), entry => entry.Path == path).Mode;

    /// <summary>What git shows changed of the two files these rows are about.</summary>
    private static Task<string> ChangedAsync(HarnessFactory harness, string directory, CancellationToken token)
        => GitAsync(harness, directory, token, "status", "--porcelain", "--", Script, Plain);

    private static async Task<(HarnessFactory Harness, ISyncService Service)> PrepareAsync(TempDirectory temp, CancellationToken token)
    {
        var harness = new HarnessFactory();

        temp.WriteFile(Script, "#!/bin/sh\necho ran\n");
        temp.WriteFile(Plain, "a\n");
        temp.WriteFile(".gitattributes", "* -text\n");
        await harness.InitializeHarnessAsync(temp.Path, token, new HarnessConfig());
        await harness.CommitAllAsync(temp.Path, "initial", token);

        return (harness, SyncKit.Service(harness));
    }
}
