using System.Text;
using DssHarness.Core.Application.Hosting;
using DssHarness.Core.Agents.Isolation;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Sync;
using NSubstitute;

namespace DssHarness.Tests;

/// <summary>
/// The use case behind the hidden sync-serve command, as the machine asking reaches it: each operation served
/// in-process over the transport this machine uses for a copy of its own, its answers read back exactly as the
/// asking side reads them off the wire.
/// </summary>
public sealed class SyncServeHandlerTests
{
    /// <summary>
    /// A rename request whose way is no one way spelt otherwise in case alone, each of its names one name - a NUL in a name,
    /// '.', '..', an empty name, a separator inside one where the system has one besides the request's own '/', as many
    /// names on neither side, names that differ beyond case - is refused as another build's request before anything is
    /// renamed: read by the way's own test (RespeltDirectory.Respells), which asks the held directory's one test of a name
    /// (HeldDirectory.IsOneName). Red where the parser kept a reading of its own: a NUL passed it and reached the rename as
    /// a defect of this tool. A '/' is no separator inside a name but the one between two (the next row).
    /// </summary>
    [Fact]
    public async Task ARenameWhoseWayIsNoOneWaySpeltInCaseAlone_IsRefusedAsAnotherBuilds_NothingRenamed()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var root = temp.Combine("copy");
        var handler = Handler();

        Directory.CreateDirectory(Path.Combine(root, "a"));

        foreach (var (path, to) in new[]
        {
            ("a\0b", "A\0B"),
            ("..", ".."),
            (".", "."),
            (string.Empty, string.Empty),
            ("a//b", "A//B"),
            ("a/b", "A"),
            ("a", "b"),
        }.Concat(PathContainment.Separators.Where(separator => separator != '/').Select(separator => ($"a{separator}b", $"A{separator}B"))))
        {
            var refused = await Assert.ThrowsAsync<HarnessException>(() => handler.ServeAsync(SyncServe.Respell, [root, path, to], token));

            Assert.Equal(
                (HarnessExit.HostUnavailable, $"sync operation '{SyncServe.Respell}' was given the directories it renames in a shape this build cannot read: "
                    + "2 argument(s) after the copy's root, where each is a way as the copy spells it then the same names in another spelling. "
                    + "The two ends are different builds."),
                (refused.ExitCode, refused.Message));
            Assert.Throws<ArgumentException>("to", () => new RespeltDirectory(path, to));
        }

        Assert.Equal(["a"], Directory.GetDirectories(root).Select(Path.GetFileName));
    }

    /// <summary>
    /// A rename request's way of two names, `a/b` to `A/B`, is one reading on every system: the request's '/' parts the
    /// names, whatever the system's own separator, so it is a way of two names, each renamed in turn, never a name holding a
    /// separator. Red where a way of more than one name was refused, or its names not each renamed.
    /// </summary>
    [Fact]
    public async Task ARenameOfTwoNamesPartedByTheRequestsSlash_IsOneReadingOnEverySystem_EachNameRenamed()
    {
        using var temp = new TempDirectory();
        var root = temp.Combine("copy");
        Directory.CreateDirectory(Path.Combine(root, "a", "b"));

        Assert.True(RespeltDirectory.Respells("a/b", "A/B"));
        Assert.Null((await Handler().ServeAsync(SyncServe.Respell, [root, "a/b", "A/B"], TestContext.Current.CancellationToken)).Line);

        Assert.Equal(["A"], Directory.GetDirectories(root).Select(Path.GetFileName));
        Assert.Equal(["B"], Directory.GetDirectories(Path.Combine(root, "A")).Select(Path.GetFileName));
    }

    /// <summary>
    /// A host's refused rename names every way it renamed before it: its agent says no way as it is made - it answers once
    /// all are renamed - so the handler hands the copy nothing to say them with, and the refusal lists each earlier way whole
    /// and the part of its own way renamed above it. Red where the handler handed a callback that said nothing: the earlier
    /// way was renamed on the host and said nowhere.
    /// </summary>
    [Fact]
    public async Task AHostsRefusedRename_NamesEveryWayItRenamedBeforeIt()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var root = temp.Combine("copy");

        Directory.CreateDirectory(Path.Combine(root, "docs", "api"));
        Directory.CreateDirectory(Path.Combine(root, "Src", "Lib"));

        var handler = SyncKit.Handler(
            SyncKit.Transport(harness, new HeldThrough(harness.FileSystem, new LocalSyncRespellTests.UnrenamedNative("Lib"))),
            new TestIsolation());
        var refused = await Assert.ThrowsAsync<HarnessException>(
            () => handler.ServeAsync(SyncServe.Respell, [root, "docs/api", "Docs/Api", "Src/Lib", "src/lib"], TestContext.Current.CancellationToken));

        Assert.Equal(
            (LegExit.InputsMoved, true, $"'Src/Lib/' could not be renamed 'src/lib/', as the tree spells it, in '{root}': The device is not ready. "
                + "Renamed before it, as the tree spells them: 'docs/api/' to 'Docs/Api/', 'Src/' to 'src/'. Run again once it can be written."),
            (refused.ExitCode, refused.Unmeasured, refused.Message));
    }

    /// <summary>
    /// A host's refused removal names every directory it removed before it: its agent says no walk as it is made - it answers
    /// once all are walked - so the handler hands the copy nothing to say them with, and the refusal lists each earlier walk's
    /// chain, every one with its word. Red where the handler handed a callback that said nothing: the earlier walk's
    /// directories were removed on the host and said nowhere.
    /// </summary>
    [Fact]
    public async Task AHostsRefusedRemoval_NamesEveryDirectoryItRemovedBeforeIt()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var root = temp.Combine("copy");

        Directory.CreateDirectory(Path.Combine(root, "a", "x"));
        Directory.CreateDirectory(Path.Combine(root, "b", "y"));

        var handler = SyncKit.Handler(
            SyncKit.Transport(harness, new HeldThrough(harness.FileSystem, new SyncServiceTests.UnremovingOne("y", new UnauthorizedAccessException("Access to the path is denied.")))),
            new TestIsolation());
        var refused = await Assert.ThrowsAsync<HarnessException>(
            () => handler.ServeAsync(SyncServe.Prune, [root, SyncServe.PruneEmptied, "a/x", SyncServe.PruneHollow, "b/y"], TestContext.Current.CancellationToken));

        Assert.Equal(
            (LegExit.InputsMoved, true, $"'b/y', which held nothing, could not be removed from '{root}': Access to the path is denied. "
                + "Removed before it: 'a/x', which the deletion emptied; 'a', which the deletion emptied. Run again once it can be removed."),
            (refused.ExitCode, refused.Unmeasured, refused.Message));
        Assert.Equal(["b"], Directory.GetDirectories(root).Select(Path.GetFileName));
    }

    /// <summary>
    /// On Linux and macOS a removal asked for <c>p/a\b</c> walks the one directory <c>a\b</c> in <c>p</c>, as their file
    /// systems read it, and answers its own chain - that directory, then <c>p</c>, which it emptied - cut from the names its
    /// walk read (ManifestBuilder.Relative), never <c>p/a/b</c> and <c>p/a</c>, neither of which was there, with <c>p</c>'s
    /// removal unsaid. Red where the answer's path was the request's with every backslash turned to '/'. Windows reads a
    /// backslash as a separator, so the request names three directories there.
    /// </summary>
    [Fact]
    public async Task ARemovalOfADirectoryNamedWithABackslash_AnswersItsOwnChain()
    {
        Assert.SkipWhen(PathContainment.IsSeparator('\\'), "Only a system whose separator is '/' alone holds a backslash in a name.");

        using var temp = new TempDirectory();
        var root = temp.Combine("copy");

        Directory.CreateDirectory(Path.Combine(root, "p", "a\\b"));

        var pruned = SyncServe.ReadAnswer<SyncPruneAnswer>(
            (await Handler().ServeAsync(SyncServe.Prune, [root, SyncServe.PruneEmptied, "p/a\\b"], TestContext.Current.CancellationToken)).Line!)!;

        Assert.Equal<(string Path, bool Hollow)>([("p/a\\b", false), ("p", false)], Assert.Single(pruned.Directories).Chain());
        Assert.Empty(Directory.EnumerateFileSystemEntries(root));
    }

    /// <summary>
    /// A copy made and a file written answer nothing - the wire must stay silent rather than say a status line the
    /// machine did not ask for - and what the asking side then reads back, through the same readers it reads the
    /// wire with, is what was written and where.
    /// </summary>
    [Fact]
    public async Task WhatTheHandlerServes_TheMachineAskingReadsBack()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var root = temp.Combine("copy");
        var handler = Handler();

        // The copy is made, and a file written to it: both answer nothing.
        Assert.Null((await handler.ServeAsync(SyncServe.Create, [root], token)).Line);
        Assert.Null((await handler.ServeAsync(
            SyncServe.Write,
            [root, "src/a.txt", FileContentHash.Of("a\n"u8), SyncServe.Nothing, Convert.ToBase64String("a\n"u8)],
            token)).Line);

        Assert.Equal("a\n", await File.ReadAllTextAsync(Path.Combine(root, "src", "a.txt"), token));

        // The listing answers, as one line the asking side reads back with its own reader.
        var listed = await handler.ServeAsync(SyncServe.List, [root, "src"], token);

        Assert.NotNull(listed.Line);
        Assert.Empty(listed.Following);

        var listing = SyncServe.ReadAnswer<SyncDirectoryListing>(listed.Line!);

        Assert.NotNull(listing);
        Assert.Equal(["src/a.txt"], [.. listing!.Files.Select(file => file.Path)]);

        // The read answers what it carries - how many bytes the file holds, the hash of all of it and of the piece - and
        // the piece's bytes follow it, a line at a time, decoding back to what was written.
        var read = await handler.ServeAsync(SyncServe.Read, [root, "src/a.txt", "0", "8192"], token);

        Assert.NotNull(read.Line);

        var file = SyncServe.ReadAnswer<SyncFileAnswer>(read.Line!);
        var carried = new MemoryStream();
        var piece = new byte[8192];

        foreach (var line in read.Following)
        {
            carried.Write(piece, 0, SyncServe.ReadContentLine(line, piece, "src/a.txt"));
        }

        Assert.Equal("a\n"u8.ToArray(), carried.ToArray());
        Assert.Equal(new SyncFileAnswer("a\n"u8.Length, FileContentHash.Of("a\n"u8), FileContentHash.Of("a\n"u8), SyncKit.RunsNotHere), file);

        // A way the copy spells otherwise is renamed to the tree's spelling, down from the root, and answers nothing; a way
        // that is not the same names in another case is refused as another build's.
        Directory.CreateDirectory(temp.Combine("copy", "Old", "Inner"));

        Assert.Null((await handler.ServeAsync(SyncServe.Respell, [root, "Old/Inner", "old/inner"], token)).Line);
        Assert.Equal(["old"], Directory.GetDirectories(root, "*", SearchOption.TopDirectoryOnly).Select(Path.GetFileName).Where(name => name is "old" or "Old"));
        Assert.Equal(["inner"], Directory.GetDirectories(Path.Combine(root, "old")).Select(Path.GetFileName));

        var unrespelt = await Assert.ThrowsAsync<HarnessException>(() => handler.ServeAsync(SyncServe.Respell, [root, "old", "new"], token));

        Assert.Equal(
            (HarnessExit.HostUnavailable, $"sync operation '{SyncServe.Respell}' was given the directories it renames in a shape this build cannot read: "
                + "2 argument(s) after the copy's root, where each is a way as the copy spells it then the same names in another spelling. "
                + "The two ends are different builds."),
            (unrespelt.ExitCode, unrespelt.Message));

        Directory.Delete(Path.Combine(root, "old"), recursive: true);

        // A directory to remove whose path is not each name one name - a '..' in it, an empty name between two separators or
        // at its end - is refused as another build's, nothing removed: the request's spelling, which the answer's chain is
        // cut from, and the path the removal walks are then one reading.
        Directory.CreateDirectory(temp.Combine("copy", "a", "b"));

        foreach (var path in new[] { "a/x/../b", "a//b", "a/b/" })
        {
            var unpruned = await Assert.ThrowsAsync<HarnessException>(() => handler.ServeAsync(SyncServe.Prune, [root, SyncServe.PruneEmptied, path], token));

            Assert.Equal(
                (HarnessExit.HostUnavailable, $"sync operation '{SyncServe.Prune}' was given the directories it removes in a shape this build cannot read: "
                    + $"2 argument(s) after the copy's root, where each is '{SyncServe.PruneEmptied}' or '{SyncServe.PruneHollow}' then its path, "
                    + "each of its names one name. The two ends are different builds."),
                (unpruned.ExitCode, unpruned.Message));

            // Read by the directory's own test, as a plan's are made: no second reading at the door.
            Assert.Equal($"'{path}' is no way of names below a copy's root.", Assert.Throws<ArgumentException>(() => new PrunedDirectory(path, Hollow: false)).Message);
        }

        Assert.True(Directory.Exists(temp.Combine("copy", "a", "b")));
        Directory.Delete(temp.Combine("copy", "a"), recursive: true);

        // A directory a deletion emptied is taken away, and the prune says so - one whose removal left the directory above it
        // empty with that one's word carried across (protocol 27), read back as the same chain; a copy removed says what it was.
        Directory.CreateDirectory(temp.Combine("copy", "gone"));
        Directory.CreateDirectory(temp.Combine("copy", "deep", "gone"));

        var pruned = SyncServe.ReadAnswer<SyncPruneAnswer>(
            (await handler.ServeAsync(SyncServe.Prune, [root, SyncServe.PruneEmptied, "gone", SyncServe.PruneEmptied, "src", SyncServe.PruneEmptied, "deep/gone"], token)).Line!)!;
        var deep = Assert.Single(pruned.Directories, entry => entry.Path == "deep/gone");

        Assert.True(Assert.Single(pruned.Directories, entry => entry.Path == "gone").Removed);
        Assert.False(Assert.Single(pruned.Directories, entry => entry.Path == "src").Removed);
        Assert.False(Directory.Exists(temp.Combine("copy", "gone")));
        Assert.True(deep.Removed);
        Assert.Equal<bool>([false], deep.Above);
        Assert.Equal<(string Path, bool Hollow)>([("deep/gone", false), ("deep", false)], deep.Chain());
        Assert.False(Directory.Exists(temp.Combine("copy", "deep")));

        Assert.Equal(
            CopyRemoval.Removed,
            SyncServe.ReadAnswer<SyncRemoveAnswer>(
                (await handler.ServeAsync(SyncServe.RemoveCopy, [root], token)).Line!)!.Removal);
    }

    /// <summary>
    /// A piece of a file read from a copy holds what the file has from where it starts, up to as many bytes as were asked
    /// for, each piece answered with its own hash: only the one that starts the file says what all of it holds, which the
    /// rest are held to. Asked for none, the first answers that alone - what a file landed reads back as, no byte of it
    /// carried back.
    /// </summary>
    [Fact]
    public async Task APieceRead_HoldsWhatTheFileHasFromWhereItStarts_AndOnlyTheFirstSaysWhatAllOfItHolds()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var root = temp.Combine("copy");
        var handler = Handler();

        await handler.ServeAsync(SyncServe.Create, [root], token);
        await File.WriteAllTextAsync(Path.Combine(root, "big.bin"), "abcdefghij", token);

        Assert.Equal(
            (new SyncFileAnswer(10, FileContentHash.Of("abcdefghij"u8), FileContentHash.Of("abcd"u8), SyncKit.RunsNotHere), "abcd"),
            await PieceAsync(handler, root, "0", "4", token));
        Assert.Equal(
            (new SyncFileAnswer(10, null, FileContentHash.Of("efgh"u8)), "efgh"),
            await PieceAsync(handler, root, "4", "4", token));
        Assert.Equal(
            (new SyncFileAnswer(10, null, FileContentHash.Of("ij"u8)), "ij"),
            await PieceAsync(handler, root, "8", "4", token));
        Assert.Equal(
            (new SyncFileAnswer(10, FileContentHash.Of("abcdefghij"u8), FileContentHash.Of(ReadOnlySpan<byte>.Empty), SyncKit.RunsNotHere), string.Empty),
            await PieceAsync(handler, root, "0", "0", token));
    }

    /// <summary>
    /// A piece of a file sent to a copy whose bytes hash otherwise than its sender said is refused naming the piece - the
    /// file, where it starts, how many bytes, both hashes - and nothing of it is kept: the piece before it stays aside, the
    /// file is not put in place, and the next piece sent at the same place is taken. Kept unchecked, a piece damaged on the
    /// way would be found only once the whole file failed its hash, naming none of it. Answered as what arrived otherwise
    /// than it was sent (SyncServe.ArrivedOtherwiseLine), the connection's, never failed as a command (20). Red where it failed.
    /// </summary>
    [Fact]
    public async Task APieceWhoseHashIsWrong_IsRefusedNamingThePiece_AndNothingOfItIsKept()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var root = temp.Combine("copy");
        var handler = Handler();
        var kept = Path.Combine(root, LocalSyncTransport.PiecesDirectory, FileContentHash.Of("big.bin"u8), FileContentHash.Of("abcdefgh"u8));

        await handler.ServeAsync(SyncServe.Create, [root], token);
        await handler.ServeAsync(SyncServe.WritePiece, Piece(root, 0, "abcd"u8.ToArray(), FileContentHash.Of("abcd"u8), "abcdefgh"), token);

        var refusal = await handler.ServeAsync(SyncServe.WritePiece, Piece(root, 4, "efgh"u8.ToArray(), FileContentHash.Of("efgX"u8), "abcdefgh"), token);

        Assert.Equal(
            (SyncServe.ArrivedOtherwiseLine(
                $"'big.bin' changed between the machine that sent it and this host: its piece of 4 byte(s) at byte 4 was read as "
                + $"{FileContentHash.Of("efgX"u8)} and arrived as {FileContentHash.Of("efgh"u8)}. Nothing of it was kept."), 0),
            (refusal.Line, refusal.Following.Count));
        Assert.Equal(["0000000000000000004"], Directory.GetFiles(kept).Select(Path.GetFileName));
        Assert.False(File.Exists(Path.Combine(root, "big.bin")), "a file was put in place before all of it had arrived");

        // Sent again as it was read, the piece is taken where the damaged one was refused, and the file placed whole.
        await handler.ServeAsync(SyncServe.WritePiece, Piece(root, 4, "efgh"u8.ToArray(), FileContentHash.Of("efgh"u8), "abcdefgh"), token);
        var placed = await handler.ServeAsync(SyncServe.PlacePieces, [root, "big.bin", "8", FileContentHash.Of("abcdefgh"u8), SyncServe.Nothing], token);

        Assert.Equal((SyncServe.Answer(new PiecesPlaced(LeftAside: null)), 0), (placed.Line, placed.Following.Count));
        Assert.Equal("abcdefgh", await File.ReadAllTextAsync(Path.Combine(root, "big.bin"), token));
        Assert.False(Directory.Exists(Path.Combine(root, LocalSyncTransport.PiecesDirectory)), "the pieces outlived the file they made");
    }

    /// <summary>
    /// The pieces of a file follow one another exactly, and the file is put in place only whole and as it was read: a piece
    /// out of its turn is refused, keeping nothing; a file whose pieces hold fewer bytes than it is said to, or other bytes,
    /// is not put in place, what was at its path staying as it was; a first piece begins the file again; and pieces dropped
    /// leave nothing aside. Placed from pieces that did not follow, or that held something else, the copy would hold a file
    /// nobody sent under the name of one somebody did. Each is answered as what arrived otherwise than it was sent
    /// (SyncServe.ArrivedOtherwiseLine), the connection's, never failed as a command (20). Red where any failed.
    /// </summary>
    [Fact]
    public async Task PiecesFollowExactly_AndAFileIsPutInPlaceOnlyWholeAndAsItWasRead()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var root = temp.Combine("copy");
        var handler = Handler();
        var kept = Path.Combine(root, LocalSyncTransport.PiecesDirectory, FileContentHash.Of("big.bin"u8), FileContentHash.Of("abcdefgh"u8));

        await handler.ServeAsync(SyncServe.Create, [root], token);
        await File.WriteAllTextAsync(Path.Combine(root, "big.bin"), "old", token);
        await handler.ServeAsync(SyncServe.WritePiece, Piece(root, 0, "abcd"u8.ToArray(), FileContentHash.Of("abcd"u8), "abcdefgh"), token);

        var outOfTurn = await handler.ServeAsync(SyncServe.WritePiece, Piece(root, 8, "ijkl"u8.ToArray(), FileContentHash.Of("ijkl"u8), "abcdefgh"), token);

        Assert.Equal(
            SyncServe.ArrivedOtherwiseLine($"A piece of 'big.bin' sent to '{root}' did not follow what arrived before it: it starts at byte 8, and 4 byte(s) had arrived. Nothing of it was kept."),
            outOfTurn.Line);

        var short_ = await handler.ServeAsync(SyncServe.PlacePieces, [root, "big.bin", "8", FileContentHash.Of("abcdefgh"u8), SyncServe.Nothing], token);

        Assert.Equal(
            SyncServe.ArrivedOtherwiseLine($"'big.bin' did not arrive whole in '{root}': 4 byte(s) of its 8 did. Nothing was put in its place."),
            short_.Line);

        // Asked after as another content, none of these pieces is any of it: each content's are kept apart.
        var unsent = await handler.ServeAsync(SyncServe.PlacePieces, [root, "big.bin", "4", FileContentHash.Of("abcX"u8), SyncServe.Nothing], token);

        Assert.Equal(
            SyncServe.ArrivedOtherwiseLine($"'big.bin' did not arrive whole in '{root}': 0 byte(s) of its 4 did. Nothing was put in its place."),
            unsent.Line);

        await handler.ServeAsync(SyncServe.WritePiece, Piece(root, 0, "abcd"u8.ToArray(), FileContentHash.Of("abcd"u8), "abcX"), token);

        var other = await handler.ServeAsync(SyncServe.PlacePieces, [root, "big.bin", "4", FileContentHash.Of("abcX"u8), SyncServe.Nothing], token);

        Assert.Equal(
            SyncServe.ArrivedOtherwiseLine(
                $"'big.bin' did not land in '{root}' as it was sent: it was sent as {FileContentHash.Of("abcX"u8)}, 4 byte(s), and reads "
                + $"back as {FileContentHash.Of("abcd"u8)}, 4 byte(s). Nothing was put in its place."),
            other.Line);
        Assert.Equal("old", await File.ReadAllTextAsync(Path.Combine(root, "big.bin"), token));

        // A first piece begins the file again, whatever was kept of it before.
        await handler.ServeAsync(SyncServe.WritePiece, Piece(root, 0, "wxyz"u8.ToArray(), FileContentHash.Of("wxyz"u8), "abcdefgh"), token);

        Assert.Equal(["0000000000000000004"], Directory.GetFiles(kept).Select(Path.GetFileName));
        Assert.Equal("wxyz", await File.ReadAllTextAsync(Path.Combine(kept, "0000000000000000004"), token));

        await handler.ServeAsync(SyncServe.DropPieces, [root, "big.bin"], token);

        Assert.False(Directory.Exists(Path.Combine(root, LocalSyncTransport.PiecesDirectory)), "dropped pieces were left aside");
        Assert.Equal("old", await File.ReadAllTextAsync(Path.Combine(root, "big.bin"), token));
    }

    /// <summary>
    /// A file written whole - alone or in a batch - whose bytes hash otherwise than its sender said is refused naming the file,
    /// how many bytes arrived and both hashes, as a piece is, and nothing of it is written: in a batch, not the files before it
    /// either, for every file of a batch is checked before any is written. Answered as what arrived otherwise than it was sent
    /// (SyncServe.ArrivedOtherwiseLine), the connection's, tried again as a host lost is - never failed as a command (20), as
    /// a file that did not land as it was read was. Red where a file written whole was written unchecked
    /// (SyncServe.WrittenIn, SyncServe.CarriedFiles).
    /// </summary>
    [Fact]
    public async Task AWholeFileWhoseHashIsWrong_IsRefusedNamingIt_AndNothingOfTheRequestIsWritten()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var root = temp.Combine("copy");
        var handler = Handler();
        var said = SyncServe.ArrivedOtherwiseLine(
            $"'b.txt' changed between the machine that sent it and this host: its 2 byte(s) were read as {FileContentHash.Of("bX"u8)} "
            + $"and arrived as {FileContentHash.Of("b\n"u8)}. Nothing of it was kept.");

        await handler.ServeAsync(SyncServe.Create, [root], token);

        var alone = await handler.ServeAsync(SyncServe.Write, [root, "b.txt", FileContentHash.Of("bX"u8), SyncServe.Nothing, Convert.ToBase64String("b\n"u8)], token);
        var batched = await handler.ServeAsync(
            SyncServe.WriteMany,
            [root, "a.txt", FileContentHash.Of("a\n"u8), SyncServe.Nothing, Convert.ToBase64String("a\n"u8), "b.txt", FileContentHash.Of("bX"u8), SyncServe.Nothing, Convert.ToBase64String("b\n"u8)],
            token);

        Assert.Equal((said, 0, said, 0), (alone.Line, alone.Following.Count, batched.Line, batched.Following.Count));
        Assert.False(File.Exists(Path.Combine(root, "a.txt")), "a file of a batch was written before every file of it had been checked");
        Assert.False(File.Exists(Path.Combine(root, "b.txt")), "a file that arrived otherwise than it was sent was written");
    }

    /// <summary>
    /// A piece of a pack of history whose bytes hash otherwise than its sender said is refused naming the pack and the piece,
    /// as a piece of a file is, and nothing of it is kept: the piece sent again in its place is taken. Answered as what
    /// arrived otherwise than it was sent (SyncServe.ArrivedOtherwiseLine), the connection's. Red where a piece of history
    /// was decoded and kept unchecked, a damaged one found only once git refused the pack it made, naming none of it
    /// (SyncServe.HistoryPieceIn).
    /// </summary>
    [Fact]
    public async Task APieceOfHistoryWhoseHashIsWrong_IsRefusedNamingThePackAndThePiece_AndNothingOfItIsKept()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var root = temp.Combine("copy");
        var handler = Handler();
        var pack = new string('a', 40);
        var incoming = Path.Combine(root, ".git", "dssharness-incoming");

        string[] Sent(string hash) => [root, pack, "0", hash, Convert.ToBase64String("abcd"u8)];

        await handler.ServeAsync(SyncServe.Create, [root], token);
        await handler.ServeAsync(SyncServe.InitRepository, [root], token);

        var refusal = await handler.ServeAsync(SyncServe.HistoryPiece, Sent(FileContentHash.Of("abcX"u8)), token);

        Assert.Equal(
            (SyncServe.ArrivedOtherwiseLine(
                $"'{pack}' changed between the machine that sent it and this host: its piece of 4 byte(s) at byte 0 was read as "
                + $"{FileContentHash.Of("abcX"u8)} and arrived as {FileContentHash.Of("abcd"u8)}. Nothing of it was kept."), 0),
            (refusal.Line, refusal.Following.Count));
        Assert.False(Directory.Exists(incoming), "a piece that arrived otherwise than it was sent was kept");

        Assert.Null((await handler.ServeAsync(SyncServe.HistoryPiece, Sent(FileContentHash.Of("abcd"u8)), token)).Line);
        Assert.Equal("abcd", await File.ReadAllTextAsync(Assert.Single(Directory.GetFiles(incoming, "*", SearchOption.AllDirectories)), token));
    }

    /// <summary>
    /// What arrived otherwise than it was sent is answered so, to be tried again as a host lost is, only where nothing beside
    /// it has an end of its own: beside a file made and left - a file failure - it is, in the words of both; beside a file
    /// of the copy that could not be written, a refusal, a place the walk could not see past or a defect, the request ends as
    /// that means, in its code, though what arrived otherwise was met first - each said, the first two before it. Red where
    /// any of them was answered as the connection's, the request tried again over it, or ended in the code of what arrived
    /// otherwise, this host's own file failure (SyncServeHandler.ArrivedOtherwise).
    /// </summary>
    /// <param name="beside">What was met beside it.</param>
    /// <param name="code">The code the request ends in; null where it is answered as what arrived otherwise.</param>
    [Theory]
    [InlineData("nothing", null)]
    [InlineData("left", null)]
    [InlineData("unwritten", LegExit.InputsMoved)]
    [InlineData("refused", HarnessExit.Refused)]
    [InlineData("untold", HarnessExit.Refused)]
    [InlineData("defect", HarnessExit.InternalError)]
    public async Task WhatArrivedOtherwise_IsAnsweredSo_OnlyWhereNothingBesideItHasAnEndOfItsOwn(string beside, int? code)
    {
        var token = TestContext.Current.CancellationToken;
        var arrived = SyncServe.ArrivedOtherwise("'big.bin' did not arrive whole: 4 byte(s) of its 8 did.");
        Exception? met = beside switch
        {
            "left" => new IOException("'big.bin.tmp-1' could not be removed: it is held."),
            "unwritten" => SyncRefusals.Unwritten("'big.bin' could not be written to '/copy'", new IOException("There is not enough space on the disk.")),
            "refused" => SyncRefusals.Unmade("'/copy/a' is a link, which a sync never goes through."),
            "untold" => new UntoldPathException("/tree/x", "/tree", "is shut"),
            "defect" => new InvalidOperationException("a defect"),
            _ => null,
        };
        var raised = met is null ? arrived : KnownCauses.Together([arrived, met]);
        var transport = Substitute.For<ISyncTransport>();

        transport.PlacePiecesAsync("/copy", "big.bin", Arg.Any<FileContent>(), token).Returns(Task.FromException<PiecesPlaced>(raised));

        Task<SyncServeAnswer> Served() => SyncKit.Handler(transport, new TestIsolation())
            .ServeAsync(SyncServe.PlacePieces, ["/copy", "big.bin", "8", FileContentHash.Of("abcdefgh"u8), SyncServe.Nothing], token);

        if (code is null)
        {
            Assert.Equal((SyncServe.ArrivedOtherwiseLine(raised.Message), 0), await Served() is var answer ? (answer.Line, answer.Following.Count) : default);
        }
        else
        {
            var ended = KnownCauses.MeaningAmong(await Assert.ThrowsAnyAsync<Exception>(Served));

            Assert.Equal(code, ended.ExitCode);
            Assert.Contains(arrived.Message.TrimEnd('.'), ended.Message, StringComparison.Ordinal);

            if (code != HarnessExit.InternalError && ended.Untold is null)
            {
                Assert.StartsWith(met!.Message.TrimEnd('.'), ended.Message, StringComparison.Ordinal);
            }
        }
    }

    /// <summary>
    /// What a copy holds at the files asked after is answered by content, each in the order asked: one a file is at, and none
    /// of those where nothing is or a directory is; a file not asked after is never named. Red where one that is not there
    /// ended the question, or the copy's other files were answered with them.
    /// </summary>
    [Fact]
    public async Task WhatACopyHoldsAtTheFilesAskedAfter_IsAnsweredByContent_AndNoOther()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var root = temp.Combine("copy");

        Directory.CreateDirectory(Path.Combine(root, "out", "deep"));
        await File.WriteAllTextAsync(Path.Combine(root, "out", "b.bin"), "bb", token);
        await File.WriteAllTextAsync(Path.Combine(root, "out", "a.bin"), string.Empty, token);
        await File.WriteAllTextAsync(Path.Combine(root, "out", "other.bin"), "o", token);

        var answer = await SyncKit.Handler(SyncKit.Transport(new HarnessFactory()), new TestIsolation())
            .ServeAsync(SyncServe.Held, [root, "out/b.bin", "out/gone.bin", "out/deep", "none/x.bin", "out/a.bin"], token);

        Assert.Equal(
            [new SyncEntry("out/b.bin", 2, FileContentHash.Of("bb"u8), SyncKit.RunsNotHere), new SyncEntry("out/a.bin", 0, FileContentHash.Of(""u8), SyncKit.RunsNotHere)],
            SyncServe.ReadAnswer<SyncManifestAnswer>(answer.Line!)!.Entries);
    }

    /// <summary>
    /// A link at a path asked after, or on the way to one, is answered as no file there, though it leads to one: the copy holds
    /// no file of its own at it, and a write replaces a link at the file's own place, and is refused where one is on the way to
    /// it. Red where the link was followed, the file it leads to answered as the copy's, or where it ended the question.
    /// </summary>
    [Fact]
    public async Task ALinkAtAFileAskedAfterOrOnItsWay_IsAnsweredAsNoFileThere()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var root = temp.Combine("copy");

        Directory.CreateDirectory(Path.Combine(root, "out"));
        await File.WriteAllTextAsync(Path.Combine(root, "out", "b.bin"), "bb", token);
        // A symbolic link, never TestLinks.FileLink's hard one, which is the copy's own file under another name.
        TestLinks.OrSkip(() => File.CreateSymbolicLink(Path.Combine(root, "out", "linked.bin"), Path.Combine(root, "out", "b.bin")));
        TestLinks.DirectoryLink(Path.Combine(root, "by"), Path.Combine(root, "out"));

        var answer = await SyncKit.Handler(SyncKit.Transport(new HarnessFactory()), new TestIsolation())
            .ServeAsync(SyncServe.Held, [root, "out/linked.bin", "by/b.bin", "out/b.bin"], token);

        Assert.Equal([new SyncEntry("out/b.bin", 2, FileContentHash.Of("bb"u8), SyncKit.RunsNotHere)], SyncServe.ReadAnswer<SyncManifestAnswer>(answer.Line!)!.Entries);
    }

    /// <summary>A write-piece request's arguments for 'big.bin': the piece at <paramref name="offset"/>, sent saying <paramref name="hash"/>.</summary>
    private static string[] Piece(string root, long offset, byte[] bytes, string hash, string whole)
        => [root, "big.bin", offset.ToString(System.Globalization.CultureInfo.InvariantCulture), hash, Convert.ToBase64String(bytes), FileContentHash.Of(Encoding.UTF8.GetBytes(whole))];

    /// <summary>The answer to a read of 'big.bin' at <paramref name="offset"/>, and the text its piece decodes to.</summary>
    private static async Task<(SyncFileAnswer Answer, string Text)> PieceAsync(SyncServeHandler handler, string root, string offset, string count, CancellationToken token)
    {
        var read = await handler.ServeAsync(SyncServe.Read, [root, "big.bin", offset, count], token);
        var carried = new MemoryStream();
        var piece = new byte[8192];

        foreach (var line in read.Following)
        {
            carried.Write(piece, 0, SyncServe.ReadContentLine(line, piece, "big.bin"));
        }

        return (SyncServe.ReadAnswer<SyncFileAnswer>(read.Line!)!, System.Text.Encoding.UTF8.GetString(carried.ToArray()));
    }

    /// <summary>
    /// An operation given fewer arguments than it takes is refused naming how many it needs, and one this build
    /// does not know is refused by name - never answered as though nothing happened, which would hide that the two
    /// ends are different builds.
    /// </summary>
    [Fact]
    public async Task AnOperationShortOfAnArgumentOrUnknownToThisBuild_IsRefused()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var handler = Handler();
        var root = temp.Combine("copy");

        var short_ = await Assert.ThrowsAsync<HarnessException>(
            () => handler.ServeAsync(SyncServe.Read, [root], token));

        Assert.Equal(
            (HarnessExit.HostUnavailable, $"sync operation '{SyncServe.Read}' needs 2 argument(s); it was given 1. The two ends are different builds."),
            (short_.ExitCode, short_.Message));

        var unknown = await Assert.ThrowsAsync<HarnessException>(
            () => handler.ServeAsync("everything", [root], token));

        Assert.Equal(
            (HarnessExit.HostUnavailable, "'everything' is not a sync operation this build serves. The two ends are different builds."),
            (unknown.ExitCode, unknown.Message));
    }

    /// <summary>
    /// An empty operation is one this build does not serve, refused by name as a usage error - the two ends are
    /// different builds - and never taken for a defect of this tool.
    /// </summary>
    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    public async Task AnEmptyOperation_IsRefusedByName(string operation)
    {
        using var temp = new TempDirectory();

        var refusal = await Assert.ThrowsAsync<HarnessException>(
            () => Handler().ServeAsync(operation, [temp.Combine("copy")], TestContext.Current.CancellationToken));

        Assert.Equal(
            (HarnessExit.HostUnavailable, $"'{operation}' is not a sync operation this build serves. The two ends are different builds."),
            (refusal.ExitCode, refusal.Message));
    }

    /// <summary>
    /// An answer line holding the literal <c>null</c> is one no build writes: refused as an answer this build cannot read
    /// (15), naming the answer, never read as a line that is no answer and said as a question the far side did not answer.
    /// Red where none was handed back as no answer at all.
    /// </summary>
    [Fact]
    public void AnAnswerOfNone_IsUnreadable_NamingTheAnswer()
    {
        var refusal = Assert.Throws<HarnessException>(() => SyncServe.ReadAnswer<SyncHiddenAnswer>(SyncServe.AnswerPrefix + "null"));

        Assert.Equal(
            (HarnessExit.HostUnavailable, "The far side answered in a shape this build cannot read: its answer of a SyncHiddenAnswer was none, which no build of this tool gives."),
            (refusal.ExitCode, refusal.Message));
    }

    /// <summary>
    /// A request the host's side cannot read and an answer the machine's side cannot read are one case - the two ends are
    /// different builds - and end in one code, a host this build cannot work with (15): never a usage error (10) one way and
    /// the wrapped command failing (20) the other. The exit table's 15, in the help and the architecture, names that case.
    /// </summary>
    [Fact]
    public async Task ARequestAndAnAnswerThisBuildCannotRead_EndInOneCode_AHostThisBuildCannotWorkWith()
    {
        using var temp = new TempDirectory();

        var request = await Assert.ThrowsAsync<HarnessException>(
            () => Handler().ServeAsync("everything", [temp.Combine("copy")], TestContext.Current.CancellationToken));
        var answer = Assert.Throws<HarnessException>(() => SyncServe.ReadAnswer<SyncPruneAnswer>(SyncServe.AnswerPrefix + "{"));

        Assert.Equal((HarnessExit.HostUnavailable, HarnessExit.HostUnavailable), (request.ExitCode, answer.ExitCode));
        Assert.Contains(
            "A host could not be reached, DssHarness could not be brought to run there, a command run there never reported how it finished, or a request or an answer passed between it and this machine is in a shape the other end cannot read (the two ends are different builds); no verdict of the work is read from it. A DssHarness there that failed as a defect is 70, but where the leg it ran has its line: that leg keeps its verdict, the defect said on its line.",
            Prose.Words(DssHarness.Core.Help.HelpTopics.Render(HelpTopicNames.ExitCodes)),
            StringComparison.Ordinal);
        Assert.Contains(
            "| 15 | A host could not be reached, DssHarness could not be brought to run there, a command run there never reported how "
                + "it finished, or a request or an answer passed between it and this machine is in a shape the other end cannot read - "
                + "the two ends are different builds (`SyncServe.DifferentBuilds`); no verdict of the work is read from it; "
                + "a DssHarness there that failed as a defect is 70, and a leg it left with no line `poisoned`, one with its line keeping its verdict with the defect said on it |",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// An operation given no copy to act on, and a history taken with no commit to take, are each refused naming what is
    /// missing: the two ends are different builds.
    /// </summary>
    [Fact]
    public async Task AnOperationGivenNoCopy_OrAHistoryTakenWithNoCommit_IsRefused()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var handler = Handler();

        var copyless = await Assert.ThrowsAsync<HarnessException>(() => handler.ServeAsync(SyncServe.Read, [], token));

        Assert.Equal(
            (HarnessExit.HostUnavailable, $"sync operation '{SyncServe.Read}' was given no copy to act on. The two ends are different builds."),
            (copyless.ExitCode, copyless.Message));

        var commitless = await Assert.ThrowsAsync<HarnessException>(
            () => handler.ServeAsync(SyncServe.TakeHistory, [temp.Combine("copy"), SyncServe.Nothing, SyncServe.Nothing], token));

        Assert.Equal(
            (HarnessExit.HostUnavailable, $"sync operation '{SyncServe.TakeHistory}' was given no commit to take. The two ends are different builds."),
            (commitless.ExitCode, commitless.Message));
    }

    /// <summary>
    /// What the isolation hides on this host no pull out of the copy reaches, as the host serves it: answered once for the
    /// pull, and carried by each of its reads, a file a link in the copy leads into a hidden place is refused naming that
    /// place, and so is a listing of a directory the link leads into - a credential slot or a Claude Code directory is never
    /// carried back through a link a leg's work left.
    /// </summary>
    [Fact]
    public async Task APullOrAListingALinkLeadsIntoAHiddenPlace_IsRefused()
    {
        using var temp = new TempDirectory();
        using var hidden = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var place = hidden.Path;
        var root = temp.Combine("copy");
        var handler = SyncKit.Handler(
            SyncKit.Transport(new HarnessFactory()),
            new TestIsolation { HiddenPlaces = [new IsolatedPath(place, Directory: true)] });

        await File.WriteAllTextAsync(Path.Combine(place, "key.txt"), "secret", token);
        await handler.ServeAsync(SyncServe.Create, [root], token);
        TestLinks.DirectoryLink(Path.Combine(root, "out"), place);

        var answered = SyncServe.ReadAnswer<SyncHiddenAnswer>((await handler.ServeAsync(SyncServe.Hidden, [root], token)).Line!)!.Places;

        Assert.Equal([new IsolatedPath(place, Directory: true)], answered);

        var pulled = await Assert.ThrowsAsync<HarnessException>(() => handler.ServeAsync(SyncServe.Pull, [root, "out/key.txt", "0", "8192", .. SyncServe.Hiding(answered)], token));

        Assert.Equal(
            (HarnessExit.Refused, $"'out/key.txt' leads to '{Path.Combine(place, "key.txt")}' from '{root}', inside '{place}', which the isolation hides from every command and no pull reaches; nothing was read from it."),
            (pulled.ExitCode, pulled.Message));

        var listed = await Assert.ThrowsAsync<HarnessException>(() => handler.ServeAsync(SyncServe.List, [root, "out", .. SyncServe.Hiding(answered)], token));

        Assert.Equal(
            (HarnessExit.Refused, $"'out/' leads to '{place}' from '{root}', inside '{place}', which the isolation hides from every command and no pull reaches; nothing was read from it."),
            (listed.ExitCode, listed.Message));
    }

    /// <summary>
    /// A place the host's user keeps credentials in that no reader can tell - a variable naming no whole path - refuses
    /// every pull as it asks what is hidden, before anything is read, in the isolation's words: no read could be kept from
    /// that place. That is asked once for a pull: a piece or a listing hides what its request carries and reads the host's
    /// places no more.
    /// </summary>
    [Fact]
    public async Task APlaceNoReaderCanTellOnTheHost_RefusesThePullAsItAsksWhatIsHidden_WhichNoPieceAsksAgain()
    {
        using var temp = new TempDirectory();
        using var home = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var root = temp.Combine("copy");
        var harness = new HarnessFactory();
        var isolation = IsolationOver.Environment(
            new FixedIsolationPlatform(IsolationAvailability.Of(new PassThroughMechanism())),
            harness.GitClient,
            harness.FileSystem,
            new HomedPlatform(home.Path),
            name => name == "GNUPGHOME" ? "gnupg" : null);
        var handler = SyncKit.Handler(SyncKit.Transport(harness), isolation);
        var said = "Nothing is read out of what isolated work wrote: GNUPGHOME names 'gnupg', which is no whole path, read from wherever each program "
            + "reading it starts, so GnuPG's private keys there cannot be hidden, and no read may reach a place the isolation hides; set GNUPGHOME to "
            + $"{(OperatingSystem.IsWindows() ? "a whole path on a drive or a share whose names Windows keeps as they are spelt" : "a whole path")} before this tool starts, or unset it.";

        await handler.ServeAsync(SyncServe.Create, [root], token);
        Directory.CreateDirectory(Path.Combine(root, "out"));
        await File.WriteAllTextAsync(Path.Combine(root, "out", "a.txt"), "made", token);

        var asked = await Assert.ThrowsAsync<HarnessException>(() => handler.ServeAsync(SyncServe.Hidden, [root], token));

        Assert.Equal((HarnessExit.Refused, said), (asked.ExitCode, asked.Message));

        var piece = await handler.ServeAsync(SyncServe.Pull, [root, "out/a.txt", "0", "8192", .. SyncServe.Hiding([])], token);
        var listing = await handler.ServeAsync(SyncServe.List, [root, "out", .. SyncServe.Hiding([])], token);

        Assert.Equal(4L, SyncServe.ReadAnswer<SyncFileAnswer>(piece.Line!)!.Length);
        Assert.Equal([new SyncListedFile("out/a.txt", 4)], SyncServe.ReadAnswer<SyncDirectoryListing>(listing.Line!)!.Files);
    }

    /// <summary>
    /// Every operation reads a copy named from the home directory - <c>~/work/copy</c>, as host configuration writes it and the
    /// machine asking sends it - at one place, below the host's home: what one makes the next reads there, and the places
    /// hidden from a pull are answered whole, the copy's own slots among them, by the isolation a host really asks, so the
    /// pull that asked goes on to read. Red where the isolation was handed the root as it was sent, which it refuses as no
    /// whole path: every pull from a host whose copy is named so ended there.
    /// </summary>
    [Fact]
    public async Task ACopyNamedFromTheHomeDirectory_IsOnePlaceForEveryOperation_ItsHiddenPlacesAmongThem()
    {
        using var home = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        const string Root = "~/work/copy";
        var harness = new HarnessFactory();
        var platform = new HomedPlatform(home.Path);
        var isolation = IsolationOver.Environment(
            new FixedIsolationPlatform(IsolationAvailability.Of(new PassThroughMechanism())),
            harness.GitClient,
            harness.FileSystem,
            platform,
            _ => null);
        var handler = SyncKit.Handler(SyncKit.Transport(harness, platform: platform), isolation, platform, harness.Output);
        var copy = Path.Combine(home.Path, "work", "copy");
        var a = FileContentHash.Of("a\n"u8);

        Assert.Equal((false, CopyMark.None), await InspectedAsync());
        Assert.Null((await ServedAsync(SyncServe.Create)).Line);
        Assert.True(File.Exists(HarnessLayout.SyncedCopyMarkerIn(copy)));
        Assert.Equal((true, CopyMark.Complete), await InspectedAsync());
        Assert.Equal(CopyOrigin.Made, SyncServe.ReadAnswer<CopyMarkerRead>((await ServedAsync(SyncServe.ReadMarker)).Line!)!.Origin);

        Assert.Null((await ServedAsync(SyncServe.InitRepository)).Line);
        Assert.True(Directory.Exists(Path.Combine(copy, ".git")));

        Assert.Null((await ServedAsync(SyncServe.Write, "out/a.txt", a, SyncServe.Nothing, Convert.ToBase64String("a\n"u8))).Line);
        Assert.Equal("a\n", await File.ReadAllTextAsync(Path.Combine(copy, "out", "a.txt"), token));

        // What the pull asks first, and each read it then makes with what was answered.
        var hidden = SyncServe.ReadAnswer<SyncHiddenAnswer>((await ServedAsync(SyncServe.Hidden)).Line!)!.Places;

        Assert.All(hidden, place => Assert.True(Path.IsPathFullyQualified(place.Path), place.Path));
        Assert.Superset(HarnessLayout.SecretSlotDirectoriesUnder(copy).ToHashSet(PathCase.Comparer), hidden.Select(place => place.Path).ToHashSet(PathCase.Comparer));

        var listed = SyncServe.ReadAnswer<SyncDirectoryListing>((await ServedAsync(SyncServe.List, ["out", .. SyncServe.Hiding(hidden)])).Line!)!;
        var pulled = await ServedAsync(SyncServe.Pull, ["out/a.txt", "0", "8192", .. SyncServe.Hiding(hidden)]);
        var read = await ServedAsync(SyncServe.Read, "out/a.txt", "0", "8192");

        Assert.Equal([new SyncListedFile("out/a.txt", 2)], listed.Files);
        Assert.Equal(new SyncFileAnswer(2, a, a, SyncKit.RunsNotHere), SyncServe.ReadAnswer<SyncFileAnswer>(pulled.Line!));
        Assert.Equal(new SyncFileAnswer(2, a, a, SyncKit.RunsNotHere), SyncServe.ReadAnswer<SyncFileAnswer>(read.Line!));

        // Said as it is made, on a line of its own, and so not in the answer.
        Assert.Null((await ServedAsync(SyncServe.Delete, "out/a.txt")).Line);
        Assert.Equal([new SyncDeletedAnswer("out/a.txt")], harness.StandardOutput.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => SyncServe.ReadAnswer<SyncDeletedAnswer>(line.TrimEnd('\r'))));
        Assert.True(Assert.Single(SyncServe.ReadAnswer<SyncPruneAnswer>((await ServedAsync(SyncServe.Prune, SyncServe.PruneEmptied, "out")).Line!)!.Directories).Removed);
        Assert.False(Directory.Exists(Path.Combine(copy, "out")));

        Assert.Equal(CopyRemoval.Removed, SyncServe.ReadAnswer<SyncRemoveAnswer>((await ServedAsync(SyncServe.RemoveCopy)).Line!)!.Removal);
        Assert.Empty(Directory.EnumerateFileSystemEntries(Path.Combine(home.Path, "work")));

        // Never a directory named '~' beside wherever the tool runs.
        Assert.False(Directory.Exists("~"));

        Task<SyncServeAnswer> ServedAsync(string operation, params string[] arguments) => handler.ServeAsync(operation, [Root, .. arguments], token);

        async Task<(bool Exists, CopyMark Mark)> InspectedAsync()
        {
            var answer = SyncServe.ReadAnswer<SyncInspectAnswer>((await ServedAsync(SyncServe.Inspect)).Line!)!;

            return (answer.Exists, answer.Mark);
        }
    }

    /// <summary>
    /// A pull's piece carries the places it hides, and words for them in no shape the request writes - none at all, a kind
    /// that is neither a directory nor a file, a kind with no path - are refused as the two ends being different builds,
    /// nothing read.
    /// </summary>
    [Fact]
    public async Task APullsPieceCarryingNoPlacesItHidesOrThemInNoShape_IsRefusedAsAnotherBuilds()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var root = temp.Combine("copy");
        var handler = Handler();

        await handler.ServeAsync(SyncServe.Create, [root], token);
        await File.WriteAllTextAsync(Path.Combine(root, "a.txt"), "made", token);

        var none = await Assert.ThrowsAsync<HarnessException>(() => handler.ServeAsync(SyncServe.Pull, [root, "a.txt", "0", "8192"], token));
        var kind = await Assert.ThrowsAsync<HarnessException>(() => handler.ServeAsync(SyncServe.Pull, [root, "a.txt", "0", "8192", SyncServe.HidingFollows, "link", "/x"], token));
        var pathless = await Assert.ThrowsAsync<HarnessException>(() => handler.ServeAsync(SyncServe.List, [root, ".", SyncServe.HidingFollows, SyncServe.HiddenFile], token));

        Assert.Equal(
            (HarnessExit.HostUnavailable, $"sync operation '{SyncServe.Pull}' was given no places it hides, which every pull's piece carries. The two ends are different builds."),
            (none.ExitCode, none.Message));
        Assert.Equal(
            (HarnessExit.HostUnavailable, $"sync operation '{SyncServe.Pull}' was given the places it hides in a shape this build cannot read: 3 argument(s) after what it acts on, where 'hiding' starts them and each is 'directory' or 'file' then its path. The two ends are different builds."),
            (kind.ExitCode, kind.Message));
        Assert.Equal(
            (HarnessExit.HostUnavailable, $"sync operation '{SyncServe.List}' was given the places it hides in a shape this build cannot read: 2 argument(s) after what it acts on, where 'hiding' starts them and each is 'directory' or 'file' then its path. The two ends are different builds."),
            (pathless.ExitCode, pathless.Message));
    }

    /// <summary>
    /// A host that reaches the asking machine's files - a WSL distribution - answers what is mounted where its copy is read,
    /// as it lists it for the process serving the copy, or why it cannot; that machine judges where each mount reaches its
    /// places (<see cref="DssHarness.Core.Hosts.WindowsMountReach"/>) and hands them in this host's spelling, which the
    /// host keeps beside its own as they are, so a link in the copy into one is refused (13), naming it. A place handed that
    /// is no whole path here is refused: the two ends are different builds.
    /// </summary>
    [Fact]
    public async Task AHostReachingTheAskingMachine_AnswersItsMounts_AndKeepsEachPlaceHandedAsItIsSpelt_SoALinkIntoOneIsRefused()
    {
        using var temp = new TempDirectory();
        using var drive = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var root = temp.Combine("copy");
        var harness = new HarnessFactory();
        const string Mounts = "50 25 0:50 / /mnt/c rw,noatime - 9p C:\\134 rw,aname=drvfs;path=C:\\;uid=1000\n";
        var handler = SyncKit.Handler(SyncKit.Transport(harness, new WindowsDriveMountsTests.Listing(harness.FileSystem, () => Mounts)), new TestIsolation());
        var blind = SyncKit.Handler(
            SyncKit.Transport(harness, new WindowsDriveMountsTests.Listing(harness.FileSystem, () => throw new UnauthorizedAccessException("Access to the path is denied."))),
            new TestIsolation());
        var keys = new IsolatedPath(Path.Combine(drive.Path, "Users", "u", ".ssh"), Directory: true);

        Assert.Equal(
            new SyncMountsAnswer(Mounts, null),
            SyncServe.ReadAnswer<SyncMountsAnswer>((await handler.ServeAsync(SyncServe.Mounts, [root], token)).Line!));
        Assert.Equal(
            new SyncMountsAnswer(null, "what is mounted here could not be read from '/proc/self/mountinfo': Access to the path is denied"),
            SyncServe.ReadAnswer<SyncMountsAnswer>((await blind.ServeAsync(SyncServe.Mounts, [root], token)).Line!));

        var answered = SyncServe.ReadAnswer<SyncHiddenAnswer>((await handler.ServeAsync(SyncServe.Hidden, [root, .. SyncServe.Hiding([keys])], token)).Line!)!.Places;

        Assert.Equal([keys], answered);

        await handler.ServeAsync(SyncServe.Create, [root], token);
        Directory.CreateDirectory(keys.Path);
        await File.WriteAllTextAsync(Path.Combine(keys.Path, "id_ed25519"), "secret", token);
        TestLinks.DirectoryLink(Path.Combine(root, "out"), keys.Path);

        var pulled = await Assert.ThrowsAsync<HarnessException>(() => handler.ServeAsync(SyncServe.Pull, [root, "out/id_ed25519", "0", "8192", .. SyncServe.Hiding(answered)], token));
        var unwhole = await Assert.ThrowsAsync<HarnessException>(() => handler.ServeAsync(SyncServe.Hidden, [root, .. SyncServe.Hiding([new IsolatedPath("Users/u/.ssh", Directory: true)])], token));

        Assert.Equal(
            (HarnessExit.Refused, $"'out/id_ed25519' leads to '{Path.Combine(keys.Path, "id_ed25519")}' from '{root}', inside '{keys.Path}', which the isolation hides from every command and no pull reaches; nothing was read from it."),
            (pulled.ExitCode, pulled.Message));
        Assert.Equal(
            (HarnessExit.HostUnavailable, $"The places no pull out of '{root}' reaches were handed 'Users/u/.ssh', which is no whole path here, where every one is handed as this side names it. The two ends are different builds."),
            (unwhole.ExitCode, unwhole.Message));
    }

    /// <summary>
    /// A copy's reading says whether the file system it is on finds names in any case, asked there as the copy is read
    /// (<see cref="SyncManifest.NamesIgnoreCase"/>), and its answer carries it to the asking machine, whose plan compares the
    /// copy's names so. Red where the reading, or the answer, leaves it out.
    /// </summary>
    /// <param name="folds">Whether the copy's file system finds names in any case.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ACopysReading_SaysHowItsFileSystemFindsNames_AndItsAnswerCarriesIt(bool folds)
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var harness = new HarnessFactory();
        temp.WriteFile("Readme.md", "r\n");
        var handler = SyncKit.Handler(SyncKit.Transport(harness, new CaseOf(harness.FileSystem, temp.Path, folds)), new TestIsolation());

        var answer = SyncServe.ReadAnswer<SyncManifestAnswer>((await handler.ServeAsync(SyncServe.Manifest, [temp.Path], token)).Line!)!;

        Assert.Equal(folds, answer.NamesIgnoreCase);
        Assert.Equal(["Readme.md"], answer.Entries.Select(entry => entry.Path));
    }

    /// <summary>
    /// The side that holds a copy says which names its file system takes for one by making those very names there - macOS'
    /// the two Unicode forms of a name, Windows' none of them, each as this machine's own file system answers a file of the
    /// one form looked up by the other - through this build's own agent as here, for a copy that is there and for one to be
    /// made, of which nothing is made: the look leaves nothing behind. Red where the answer is told by the system's name or by
    /// Unicode's rule, or the names do not reach the copy's side.
    /// </summary>
    /// <param name="there">Whether the copy is there.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WhichNamesACopysFileSystemTakesForOne_IsLookedAtThere_LeavingNothing(bool there)
    {
        using var temp = new TempDirectory();
        using var beside = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var harness = new HarnessFactory();
        var root = there ? temp.Path : temp.Combine(Path.Combine("repos", "copy"));

        await File.WriteAllTextAsync(beside.Combine(FormsOf.Composed), "c", token);

        var one = File.Exists(beside.Combine(FormsOf.Decomposed));
        string[] names = [FormsOf.Composed, "x.txt", FormsOf.Decomposed, "y.txt"];
        int[] expected = [0, 1, one ? 0 : 2, 3];

        Assert.True(one || !OperatingSystem.IsMacOS(), "macOS' own file system finds a name in either form.");
        Assert.False(one && OperatingSystem.IsWindows(), "Windows' keeps the two forms apart.");
        Assert.Equal(expected, await SyncKit.Transport(harness).TakenForOneAsync(root, names, token));
        await using var agent = SyncKit.AgentHere(harness);
        Assert.Equal(expected, await agent.TakenForOneAsync(root, names, token));
        Assert.Empty(Directory.GetFileSystemEntries(temp.Path));
    }

    /// <summary>
    /// A look at which names a file system takes for one that cannot be made, or whose directory cannot be removed after it,
    /// is refused as the machine's failure (3) - never answered as names kept apart, nor as a look that left nothing: what
    /// could not be looked at and why, or what is left where, and both where both failed, the first cause first. Red where
    /// either failure was passed over.
    /// </summary>
    /// <param name="made">Whether a name of the look's can be made there.</param>
    /// <param name="removed">Whether the look's directory can be removed.</param>
    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(false, false)]
    public async Task ALookAtWhichNamesAreTakenForOne_ThatFailsOrLeavesWhatItMade_IsRefusedSayingWhich(bool made, bool removed)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var files = new LookRefused(harness.FileSystem, made, removed);

        var refused = await Assert.ThrowsAsync<HarnessException>(
            () => SyncKit.Transport(harness, files).TakenForOneAsync(temp.Path, [FormsOf.Composed, FormsOf.Decomposed], TestContext.Current.CancellationToken));

        var unlooked = $"which names the file system of '{temp.Path}' takes for one could not be looked at: the disk refuses it. Run again once it can be written.";
        var stays = $"'{files.Look}' could not be removed: it is held there.";

        Assert.Equal(
            (LegExit.InputsMoved,
                (made, removed) switch
                {
                    (false, true) => unlooked,
                    (true, _) => $"what was made in '{temp.Path}' to look at which names its file system takes for one is left there: {stays} Run again once it can be removed.",
                    _ => $"{unlooked} Then, met beside it: {stays}",
                }),
            (refused.ExitCode, refused.Message));
        Assert.Equal(made, Directory.Exists(files.Look));
    }

    /// <summary>
    /// A place a look at which names a file system takes for one cannot see past is raised as it came, and where the look's
    /// directory stays too, beside that, refused naming the place (13) - never said as a disk that refused the look. Red where
    /// the place was taken for a file failure, or what was left there hid it.
    /// </summary>
    /// <param name="removed">Whether the look's directory can be removed.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ALookAtWhichNamesAreTakenForOne_ThatMeetsAnUntoldPlace_RaisesItAsItCame_OrBesideWhatItLeft(bool removed)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var untold = new UntoldPathException("/tree/x", "/tree", "is shut");
        var files = new LookRefused(harness.FileSystem, made: false, removed, untold);

        var met = await Assert.ThrowsAnyAsync<Exception>(
            () => SyncKit.Transport(harness, files).TakenForOneAsync(temp.Path, [FormsOf.Composed, FormsOf.Decomposed], TestContext.Current.CancellationToken));

        if (removed)
        {
            Assert.Same(untold, met);
            return;
        }

        var refused = Assert.IsType<HarnessException>(met);

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.Same(untold, refused.Untold);
        Assert.Contains(untold.Past, refused.Message, StringComparison.Ordinal);
        Assert.Contains($"'{files.Look}' could not be removed: it is held there.", refused.Message, StringComparison.Ordinal);
    }

    /// <summary>The real file system, save that a look's own directory is made nothing in, or is not removed, where said.</summary>
    /// <param name="inner">The file system every other member passes through to.</param>
    /// <param name="made">Whether a name can be made in it.</param>
    /// <param name="removed">Whether it can be removed.</param>
    /// <param name="met">What making one raises where none can be; null for a disk that refuses it.</param>
    private sealed class LookRefused(IFileSystem inner, bool made, bool removed, Exception? met = null) : PassThroughFileSystem(inner)
    {
        /// <summary>The look's own directory, as it was asked removed.</summary>
        public string? Look { get; private set; }

        public override void CreateDirectory(string path)
        {
            if (!made && Looks(path))
            {
                throw met ?? new IOException("the disk refuses it");
            }

            base.CreateDirectory(path);
        }

        public override void DeleteDirectory(string path)
        {
            if (Looks(path))
            {
                Look = path;

                if (!removed)
                {
                    throw new IOException("it is held there");
                }
            }

            base.DeleteDirectory(path);
        }

        private static bool Looks(string path) => path.Contains(ScratchDirectory.Prefix + "names-", StringComparison.Ordinal);
    }

    /// <summary>
    /// A host's answer of which names it takes for one that names one after it, one that is no first, or not each name asked
    /// after, is one no build of this tool gives: refused as another build's, saying what is wrong with it. Red where it was
    /// read, and ended as a defect.
    /// </summary>
    /// <param name="takenAs">What the host answers, for three names.</param>
    /// <param name="said">What the refusal says of it.</param>
    [Theory]
    [InlineData("[0, 2, 2]", "The far side answered in a shape this build cannot read: Name 1 was answered taken for name 2, which is no first of them.")]
    [InlineData("[0, 0, 1]", "The far side answered in a shape this build cannot read: Name 2 was answered taken for name 1, which is no first of them.")]
    [InlineData("[0, -1, 2]", "The far side answered in a shape this build cannot read: Name 1 was answered taken for name -1, which is no first of them.")]
    [InlineData("[0, 1]", "answered 2 of the 3 names asked after '/home/dev/repo'. The two ends are different builds.")]
    [InlineData("null", "The far side answered in a shape this build cannot read: Which names are taken for one was answered with its 'takenAs' as none.")]
    public async Task AnAnswerOfWhichNamesAreTakenForOne_NoBuildGives_IsRefusedAsAnotherBuilds(string takenAs, string said)
    {
        var scripted = new RemoteSyncTransport(
            HostId.Ssh("vps"),
            new HostSession(new HostConnection { Host = HostId.Ssh("vps") }, "dssharness"),
            new ScriptedHostCommands((_, command) =>
            {
                command.OnOutputLine?.Invoke(SyncServe.AnswerPrefix + $$"""{"takenAs":{{takenAs}}}""");
                return HostResults.Finished(command, HarnessExit.Success);
            }),
            new ConsoleHarnessOutput(new StringWriter(), new StringWriter(), verbose: false));

        var refused = await Assert.ThrowsAsync<HarnessException>(
            () => scripted.TakenForOneAsync("/home/dev/repo", ["a", "b", "c"], TestContext.Current.CancellationToken));

        Assert.Equal(HarnessExit.HostUnavailable, refused.ExitCode);
        Assert.Contains(said, refused.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A copy's reading names each directory holding only what it withholds (<see cref="SyncManifest.Withholding"/>), and its
    /// answer carries it to the asking machine, which reads it - through this build's own agent - so a plan made there knows
    /// how the copy spells it. Red where the answer, or its reading, leaves it out.
    /// </summary>
    [Fact]
    public async Task ACopysReading_NamesADirectoryHoldingOnlyWhatItWithholds_AndItsAnswerCarriesIt()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var harness = new HarnessFactory();
        temp.WriteFile("Readme.md", "r\n");
        temp.WriteFile(Path.Combine("Src", "cache.pyc"), "c");
        var handler = SyncKit.Handler(SyncKit.Transport(harness), new TestIsolation());

        var answer = SyncServe.ReadAnswer<SyncManifestAnswer>((await handler.ServeAsync(SyncServe.Manifest, [temp.Path, "Src/cache.pyc"], token)).Line!)!;
        await using var agent = SyncKit.AgentHere(harness);
        var there = await agent.ReadManifestAsync(temp.Path, ["Src/cache.pyc"], token);

        Assert.Equal(["Src"], answer.Withholding);
        Assert.Equal(["Readme.md"], answer.Entries.Select(entry => entry.Path));
        Assert.Equal(["Src"], there.Withholding);
    }

    /// <summary>
    /// A host's answer is read with how its copy's file system finds names, as that host's reading said it: the plan made
    /// here compares the copy's names so - whichever way this machine's own finds them, an answer saying the host's finds
    /// names in any case is read so, and one saying it does not is read so too, through this build's own agent as through
    /// a scripted one. Red where the answer is read without it, on every machine.
    /// </summary>
    /// <param name="folds">Whether the host's answer says its copy's file system finds names in any case.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AHostsAnswer_IsReadWithHowItsCopysFileSystemFindsNames(bool folds)
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var harness = new HarnessFactory();
        temp.WriteFile("Readme.md", "r\n");

        var here = await SyncKit.Transport(harness).ReadManifestAsync(temp.Path, [], token);
        await using var agent = SyncKit.AgentHere(harness);
        var there = await agent.ReadManifestAsync(temp.Path, [], token);

        Assert.Equal(here.NamesIgnoreCase, there.NamesIgnoreCase);
        Assert.Equal(["Readme.md"], there.Paths);

        var scripted = new RemoteSyncTransport(
            HostId.Ssh("vps"),
            new HostSession(new HostConnection { Host = HostId.Ssh("vps") }, "dssharness"),
            new ScriptedHostCommands((_, command) =>
            {
                command.OnOutputLine?.Invoke(SyncServe.Answer(new SyncManifestAnswer([new SyncEntry("Readme.md", 2, FileContentHash.OfText("r\n"))]) { NamesIgnoreCase = folds }));
                return HostResults.Finished(command, HarnessExit.Success);
            }),
            new ConsoleHarnessOutput(new StringWriter(), new StringWriter(), verbose: false));
        var read = await scripted.ReadManifestAsync("/home/dev/repo", [], token);

        Assert.Equal(folds, read.NamesIgnoreCase);
        Assert.Equal(["Readme.md"], read.Paths);
    }

    /// <summary>
    /// A host's manifest answer naming a path below the copy's root that is no way of names - a directory holding nothing
    /// as 'a/./b', one holding only what is withheld as nothing at all, an entry climbing out by '..', a link as 'a//l' or
    /// none - or an entry twice, or holding fewer bytes than none, or a list answered as none, its entries left out
    /// among them (which every build sends, where
    /// a list of links or of directories left out is an earlier build's, read as empty), is one no build of this tool gives:
    /// refused as it is read, as every answer this build cannot read is, before any plan is made of it, so nothing is
    /// deleted or removed for it. Red
    /// where the answer was taken: the plan asked a removal of a path it cannot carry, or read a link or a list of none, and
    /// the sync ended as a defect after its deletions were made.
    /// </summary>
    /// <param name="json">What the host answers.</param>
    /// <param name="why">Why it is refused.</param>
    [Theory]
    [InlineData("""{"entries":[],"hollow":["a/./b"]}""", "'a/./b' is no way of names below a copy's root.")]
    [InlineData("""{"entries":[],"withholding":[""]}""", "'' is no way of names below a copy's root.")]
    [InlineData("""{"entries":[{"path":"a/../f.c","size":1,"contentHash":"0"}]}""", "'a/../f.c' is no way of names below a copy's root.")]
    [InlineData("""{"entries":[{"path":null,"size":1,"contentHash":"0"}]}""", "A path below a copy's root was answered as none.")]
    [InlineData("""{"entries":[{"path":"f.c","size":-1,"contentHash":"0"}]}""", "A file was answered holding -1 bytes, which no file does.")]
    [InlineData("""{"entries":[{"path":"f.c","size":1,"contentHash":"0"},{"path":"f.c","size":1,"contentHash":"0"}]}""", "'f.c' was answered as two entries.")]
    [InlineData("""{"entries":[],"links":["a//l"]}""", "'a//l' is no way of names below a copy's root.")]
    [InlineData("""{"entries":[],"links":[null]}""", "A manifest was answered with one of its 'links' as none.")]
    [InlineData("""{"entries":[],"links":null}""", "A manifest was answered with its 'links' as none.")]
    [InlineData("""{"entries":[],"hollow":null}""", "A manifest was answered with its 'hollow' as none.")]
    [InlineData("""{"entries":[],"withholding":null}""", "A manifest was answered with its 'withholding' as none.")]
    [InlineData("""{"entries":null}""", "A manifest was answered with its 'entries' as none.")]
    [InlineData("""{"links":[]}""", "A manifest was answered with its 'entries' as none.")]
    public async Task AHostsManifestAnswerNamingAPathThatIsNoWayOfNames_IsRefusedAsItIsRead(string json, string why)
    {
        var token = TestContext.Current.CancellationToken;
        var garbled = Assert.Throws<HarnessException>(() => SyncServe.ReadAnswer<SyncManifestAnswer>(SyncServe.AnswerPrefix + "{"));
        var scripted = new RemoteSyncTransport(
            HostId.Ssh("vps"),
            new HostSession(new HostConnection { Host = HostId.Ssh("vps") }, "dssharness"),
            new ScriptedHostCommands((_, command) =>
            {
                command.OnOutputLine?.Invoke(SyncServe.AnswerPrefix + json);
                return HostResults.Finished(command, HarnessExit.Success);
            }),
            new ConsoleHarnessOutput(new StringWriter(), new StringWriter(), verbose: false));

        var unread = await Assert.ThrowsAsync<HarnessException>(() => scripted.ReadManifestAsync("/home/dev/repo", [], token));

        Assert.Equal((garbled.ExitCode, $"The far side answered in a shape this build cannot read: {why}"), (unread.ExitCode, unread.Message));
    }

    /// <summary>
    /// A host's listing of a directory a pull names whose files or links are answered as none - its files left out too,
    /// which every build sends, where its links left out are an earlier build's, read as empty - or a file or a link of none
    /// or by no way of names, or a file holding fewer bytes than none, is one no build of this tool gives: refused as it is
    /// read, as every answer this build cannot read is, before any file of it is asked for. Red where the answer was taken: a
    /// list of none ended the pull as a defect (70), a path of none or climbing out was asked of the host, and a length below
    /// none was weighed as room.
    /// </summary>
    /// <param name="json">What the host answers.</param>
    /// <param name="why">Why it is refused.</param>
    [Theory]
    [InlineData("""{"files":null}""", "A directory's listing was answered with its 'files' as none.")]
    [InlineData("""{"files":[],"links":null}""", "A directory's listing was answered with its 'links' as none.")]
    [InlineData("""{"links":[]}""", "A directory's listing was answered with its 'files' as none.")]
    [InlineData("""{"files":[null]}""", "A directory's listing was answered with one of its 'files' as none.")]
    [InlineData("""{"files":[{"path":null,"length":1}]}""", "A path below a copy's root was answered as none.")]
    [InlineData("""{"files":[{"path":"out/../../x","length":1}]}""", "'out/../../x' is no way of names below a copy's root.")]
    [InlineData("""{"files":[],"links":[null]}""", "A directory's listing was answered with one of its 'links' as none.")]
    [InlineData("""{"files":[],"links":["out//l/"]}""", "'out//l' is no way of names below a copy's root.")]
    [InlineData("""{"files":[{"path":"out/a.bin","length":-1}]}""", "A file was answered holding -1 bytes, which no file does.")]
    public async Task AHostsListingAnswerOfNoneOrNoWayOfNames_IsRefusedAsItIsRead(string json, string why)
    {
        var token = TestContext.Current.CancellationToken;
        var garbled = Assert.Throws<HarnessException>(() => SyncServe.ReadAnswer<SyncDirectoryListing>(SyncServe.AnswerPrefix + "{"));
        var scripted = new RemoteSyncTransport(
            HostId.Ssh("vps"),
            new HostSession(new HostConnection { Host = HostId.Ssh("vps") }, "dssharness"),
            new ScriptedHostCommands((_, command) =>
            {
                command.OnOutputLine?.Invoke(SyncServe.AnswerPrefix + json);
                return HostResults.Finished(command, HarnessExit.Success);
            }),
            new ConsoleHarnessOutput(new StringWriter(), new StringWriter(), verbose: false));

        var unread = await Assert.ThrowsAsync<HarnessException>(() => scripted.ListFilesAsync("/home/dev/repo", "out", null, token));

        Assert.Equal((garbled.ExitCode, $"The far side answered in a shape this build cannot read: {why}"), (unread.ExitCode, unread.Message));
    }

    /// <summary>
    /// A host's answer of what it did with the directories a deletion emptied whose list is answered as none - or left out,
    /// which every build sends - or that holds a directory of none, or one whose path is no way of names below the copy's
    /// root ('../x', 'a/../b'), is one no build of this tool gives: refused as it is read, as every answer this build cannot
    /// read is, before any of it is said. Red where the answer was taken: its list or its directory of none ended the sync
    /// as a defect (70), after its deletions were made, and a directory climbing out was said as one the host removed.
    /// </summary>
    /// <param name="json">What the host answers.</param>
    /// <param name="why">Why it is refused.</param>
    [Theory]
    [InlineData("{}", "A pruning of directories was answered with its 'directories' as none.")]
    [InlineData("""{"directories":null}""", "A pruning of directories was answered with its 'directories' as none.")]
    [InlineData("""{"directories":[null]}""", "A pruning of directories was answered with one of its 'directories' as none.")]
    [InlineData("""{"directories":[{"path":"../x","removed":true,"hollow":true}]}""", "'../x' is no way of names below a copy's root.")]
    [InlineData("""{"directories":[{"path":"a/../b","removed":true,"hollow":true}]}""", "'a/../b' is no way of names below a copy's root.")]
    public async Task AHostsPruningAnswerOfNone_IsRefusedAsItIsRead(string json, string why)
    {
        var token = TestContext.Current.CancellationToken;
        var said = new List<EmptiedDirectory>();
        var scripted = new RemoteSyncTransport(
            HostId.Ssh("vps"),
            new HostSession(new HostConnection { Host = HostId.Ssh("vps") }, "dssharness"),
            new ScriptedHostCommands((_, command) =>
            {
                command.OnOutputLine?.Invoke(SyncServe.AnswerPrefix + json);
                return HostResults.Finished(command, HarnessExit.Success);
            }),
            new ConsoleHarnessOutput(new StringWriter(), new StringWriter(), verbose: false));

        var unread = await Assert.ThrowsAsync<HarnessException>(
            () => scripted.RemoveEmptyDirectoriesAsync("/home/dev/repo", [new PrunedDirectory("out", Hollow: true)], said.Add, token));

        Assert.Equal(
            (HarnessExit.HostUnavailable, $"The far side answered in a shape this build cannot read: {why}"),
            (unread.ExitCode, unread.Message));
        Assert.Empty(said);
    }

    /// <summary>
    /// The removal of a copy whose marker does not hold what the harness writes there is answered as that - the code and the
    /// words of why its marker could not be read (protocol 29) - the copy left where it is, never ended as the agent's failure
    /// in a code other refusals share, which could not tell the machine asking why the copy was left. An answer giving a
    /// removal with why, neither, a code without its words or success is one no build gives. Red where the handler lets the
    /// refusal end the request.
    /// </summary>
    [Fact]
    public async Task ARemovalOfACopyWhoseMarkerDoesNotRead_IsAnsweredWithWhy_TheCopyLeft()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var root = temp.Combine("copy");
        var marker = Path.Combine(root, Core.Repository.HarnessLayout.DirectoryName, LocalSyncTransport.MarkerFileName);

        Directory.CreateDirectory(Path.GetDirectoryName(marker)!);
        File.WriteAllText(marker, "not json");

        var answer = SyncServe.ReadAnswer<SyncRemoveAnswer>((await Handler().ServeAsync(SyncServe.RemoveCopy, [root], token)).Line!)!;

        Assert.Equal(((CopyRemoval?)null, (int?)HarnessExit.Refused), (answer.Removal, answer.ProblemCode));
        Assert.StartsWith($"'{marker}' records how '{root}' came to be, and this build cannot read it: ", answer.Problem, StringComparison.Ordinal);
        Assert.True(File.Exists(marker));

        Assert.Throws<ArgumentException>(() => new SyncRemoveAnswer(CopyRemoval.Removed, HarnessExit.Refused, "it is damaged"));
        Assert.Throws<ArgumentException>(() => new SyncRemoveAnswer(Removal: null));
        Assert.Throws<ArgumentException>(() => new SyncRemoveAnswer(Removal: null, HarnessExit.Success, "it is damaged"));
        Assert.Throws<ArgumentException>(() => new SyncRemoveAnswer(Removal: null, HarnessExit.Refused, " "));
    }

    /// <summary>
    /// A copy a run holds by the time it goes is answered with what keeps it (protocol 29), the copy left whole: the copy, how
    /// the run is said to hold it, and what it was left as - and an answer giving that beside a removal, or beside a marker
    /// that could not be read, is one no build gives. Red where the handler answers it as a failure of its own.
    /// </summary>
    [Fact]
    public async Task ARemovalOfACopyARunHolds_IsAnsweredWithWhatKeepsIt_TheCopyLeft()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var root = temp.Combine("copy");
        var harness = new HarnessFactory();

        await harness.LocalTransport.CreateRootAsync(root, CopyMark.Complete, token);

        var runLock = harness.RunLock;

        await using var run = await runLock.AcquireAsync(new Core.Repository.HarnessLayout(root, root), Core.Legs.LegCopies.Whole(root, "build"), token);

        var answer = SyncServe.ReadAnswer<SyncRemoveAnswer>((await Handler().ServeAsync(SyncServe.RemoveCopy, [root], token)).Line!)!;
        var kept = new WorkerLeft(root, Core.Legs.LegCopies.SaidHeld(Core.Legs.LegCopies.HeldInIt(runLock, root)!), WorkerLeftAs.Held) { Copy = KeptCopy.Tree };

        Assert.Equal(((CopyRemoval?)null, (int?)null, kept), (answer.Removal, answer.ProblemCode, answer.Kept));
        Assert.True(Directory.Exists(root));
        Assert.Throws<ArgumentException>(() => new SyncRemoveAnswer(CopyRemoval.Removed, Kept: kept));
        Assert.Throws<ArgumentException>(() => new SyncRemoveAnswer(Removal: null, HarnessExit.Refused, "it is damaged", kept));
    }

    /// <summary>
    /// One copy's marker is answered as the copy's host reads it (protocol 29): how the copy came to be; the code and the
    /// words of why its marker cannot be read - the words a listing finds the copy with, so a removal and its dry run say it
    /// alike; and none where nothing is at the copy's root - nothing weighed unless that is asked, then what the copy holds.
    /// An answer giving why beside a marker that reads,
    /// or a marker that does not read with no code, success or no words, is one no build gives. Red where the handler does not
    /// serve the asking, or answers in other words than the listing's.
    /// </summary>
    [Fact]
    public async Task AMarkerAsked_IsAnsweredAsAListingFindsIt_NothingWeighed()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var root = temp.Combine("repo.worktree-alpha");
        var marker = Path.Combine(root, Core.Repository.HarnessLayout.DirectoryName, LocalSyncTransport.MarkerFileName);
        var handler = Handler();

        Assert.Equal(new CopyMarkerRead(Origin: null), await ReadAsync(root));

        await SyncKit.Transport(new HarnessFactory()).CreateRootAsync(root, CopyMark.Complete, token);
        Assert.Equal(new CopyMarkerRead(CopyOrigin.Made), await ReadAsync(root));

        // Asked to weigh it, what it holds is answered with it.
        File.WriteAllText(Path.Combine(root, "main.c"), "int main;");
        Assert.Equal(
            new CopyMarkerRead(CopyOrigin.Made) { Holds = new CopyHolding(Bytes: new HarnessFactory().FileSystem.DirectorySize(root)) },
            SyncServe.ReadAnswer<CopyMarkerRead>((await handler.ServeAsync(SyncServe.ReadMarker, [root, SyncServe.Weigh], token)).Line!)!);

        File.WriteAllText(marker, "not json");
        var read = await ReadAsync(root);
        var listed = Assert.Single(SyncServe.ReadAnswer<SyncCopiesAnswer>((await handler.ServeAsync(SyncServe.ListCopies, [temp.Combine("repo")], token)).Line!)!.Copies);

        Assert.Equal((CopyOrigin.Unreadable, (int?)HarnessExit.Refused), (read.Origin, read.ProblemCode));
        Assert.Equal((listed.ProblemCode, listed.Problem), (read.ProblemCode, read.Problem));
        Assert.StartsWith($"'{marker}' records how '{root}' came to be, and this build cannot read it: ", read.Problem, StringComparison.Ordinal);

        // Asked to weigh it, one whose marker does not read is left for that.
        Assert.Equal(read, SyncServe.ReadAnswer<CopyMarkerRead>((await handler.ServeAsync(SyncServe.ReadMarker, [root, SyncServe.Weigh], token)).Line!)!);
        var refused = await Assert.ThrowsAsync<HarnessException>(() => handler.ServeAsync(SyncServe.ReadMarker, [root, "everything"], token));
        Assert.Equal(
            (HarnessExit.HostUnavailable,
                $"sync operation '{SyncServe.ReadMarker}' takes '{SyncServe.Weigh}' after its root, or nothing; it was given 'everything'. The two ends are different builds."),
            (refused.ExitCode, refused.Message));

        Assert.Throws<ArgumentException>(() => new CopyMarkerRead(CopyOrigin.Made, HarnessExit.Refused, "it is damaged"));
        Assert.Throws<ArgumentException>(() => new CopyMarkerRead(Origin: null, HarnessExit.Refused, "it is damaged"));
        Assert.Throws<ArgumentException>(() => new CopyMarkerRead(CopyOrigin.Unreadable));
        Assert.Throws<ArgumentException>(() => new CopyMarkerRead(CopyOrigin.Unreadable, HarnessExit.Success, "it is damaged"));
        Assert.Throws<ArgumentException>(() => new CopyMarkerRead(CopyOrigin.Unreadable, HarnessExit.Refused, " "));

        // What looking in a copy came to is one answer, and whether it holds anything at all is told only of one no marker is in.
        var why = new CopyUnmeasured(HarnessExit.FileFailed, "the disk would not say.");
        var nothing = new CopyHolding(Nothing: true);

        Assert.Throws<ArgumentException>(() => new CopyHolding());
        Assert.Throws<ArgumentException>(() => new CopyHolding(Bytes: 42, Unmeasured: why));
        Assert.Throws<ArgumentException>(() => new CopyHolding(Unmeasured: why, Unlooked: why));
        Assert.Throws<ArgumentException>(() => new CopyHolding(Bytes: 0, Nothing: true));
        Assert.Throws<ArgumentException>(() => new CopyHolding(Bytes: -1));
        Assert.Throws<ArgumentException>(() => new CopyMarkerRead(CopyOrigin.TakenOver) { Holds = nothing });
        Assert.Throws<ArgumentException>(() => new CopyMarkerRead(CopyOrigin.Made) { Holds = new CopyHolding(Unlooked: why) });
        Assert.Throws<ArgumentException>(() => new CopyMarkerRead(Origin: null) { Holds = new CopyHolding(Bytes: 42) });
        Assert.Throws<ArgumentException>(() => new CopyAside("/aside", new CopyMarkerRead(Origin: null)));
        Assert.Throws<ArgumentException>(() => new CopyAside("/aside", new CopyMarkerRead(CopyOrigin.Made) { Aside = new CopyAside("/another", new CopyMarkerRead(CopyOrigin.Made)) }));
        Assert.Throws<HarnessException>(() => SyncServe.ReadAnswer<CopyMarkerRead>(
            SyncServe.Answer(new CopyMarkerRead(CopyOrigin.Unmarked) { Holds = nothing }).Replace("\"unmarked\"", "\"takenOver\"", StringComparison.OrdinalIgnoreCase)));

        async Task<CopyMarkerRead> ReadAsync(string copy)
            => SyncServe.ReadAnswer<CopyMarkerRead>((await handler.ServeAsync(SyncServe.ReadMarker, [copy], token)).Line!)!;
    }

    /// <summary>
    /// The handler serves through the transport this machine reads its own copies through, with no place hidden -
    /// as the host of a copy serves it, where nothing of a user's sits beside the copy.
    /// </summary>
    private static SyncServeHandler Handler()
        => SyncKit.Handler(SyncKit.Transport(new HarnessFactory()));
}
