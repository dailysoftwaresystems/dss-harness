using System.Runtime.Versioning;
using System.Text;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;
using DssHarness.Core.Waiting;
using Microsoft.Win32.SafeHandles;

namespace DssHarness.Tests;

/// <summary>
/// A directory held by its handle is listed and emptied by the system's own calls, on every system - the listing that every
/// walk of a tree stands on, so that a call the runtime does not export is found by one short test rather than by every
/// test's clean-up. Nothing of <c>UnixHeld</c> and <c>UnixFiles</c> had run before the first WSL run found such a call in the
/// listing (release/10.0 exports <c>SystemNative_ReadDir</c>, not <c>ReadDirR</c>).
/// </summary>
public sealed class HeldDirectoryTests
{
    private const string Why = "Only Linux and macOS list through the runtime's System.Native; on Windows the listing is Win32's own, and AHeldDirectory_IsListedAndEmptied_ByTheSystemsOwnCalls runs there.";

    /// <summary>
    /// A name holds the very file an open is on (HeldDirectory.StillHolds) until that file leaves it: neither once nothing is
    /// there, nor once another is put there, of the same bytes - what a removal by name asks of the file it holds, a claim's
    /// and a mirror's lock alike. Red where a name that holds a file is read as holding any.
    /// </summary>
    [Fact]
    public void AName_HoldsTheVeryFileOpened_UntilItLeavesIt_WhateverIsPutThereSince()
    {
        using var temp = new TempDirectory();
        var path = temp.Combine("held.lock");
        File.WriteAllText(path, "held");
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var directory = HeldDirectory.Hold(temp.Path, temp.Path, make: false);

        var first = directory.StillHolds("held.lock", file.SafeFileHandle);
        File.Move(path, temp.Combine("moved.lock"));
        var gone = directory.StillHolds("held.lock", file.SafeFileHandle);
        File.WriteAllText(path, "held");
        var another = directory.StillHolds("held.lock", file.SafeFileHandle);

        Assert.Equal((true, false, false, true), (first, gone, another, directory.StillHolds("moved.lock", file.SafeFileHandle)));
    }

    /// <summary>
    /// A place that keeps no access lists, as a distribution's files read from Windows, has none to keep: the runtime raises it as an answer it did not expect, or as not supported, and the file is written as ever. Red where either ends the write.
    /// </summary>
    [Fact]
    [SupportedOSPlatform("windows")]
    public void APlaceThatKeepsNoAccessLists_HasNoneToKeep()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Linux and macOS keep a file's mode, which other rows are of.");

        Assert.Null(WindowsHeld.OwnAccess(() => throw new InvalidOperationException("Method failed with unexpected error code 1.")));
        Assert.Null(WindowsHeld.OwnAccess(() => throw new NotSupportedException()));
        Assert.Throws<UnauthorizedAccessException>(() => WindowsHeld.OwnAccess(() => throw new UnauthorizedAccessException()));
    }

    /// <summary>
    /// Where a folder lets nobody, a file's owner either, give its files' access lists, as a container may, a file written over one that had a list of its own is written as ever and takes what its folder gives. Red where the refusal ends the write.
    /// </summary>
    [Fact]
    [SupportedOSPlatform("windows")]
    public void AWholeWrite_WhereNoAccessListMayBeGiven_IsWrittenAllTheSame()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Linux and macOS keep a file's mode, which other rows are of.");

        using var temp = new TempDirectory();
        var file = new FileInfo(temp.WriteFile("notes.txt", "before"));
        var user = System.Security.Principal.WindowsIdentity.GetCurrent().User!;
        var own = file.GetAccessControl();
        own.AddAccessRule(new(user, System.Security.AccessControl.FileSystemRights.Read, System.Security.AccessControl.AccessControlType.Allow));
        file.SetAccessControl(own);

        // Of the files in it alone: the folder itself stays this user's. An entry of the owner's takes away what an owner may do without one.
        var folder = new DirectoryInfo(temp.Path);
        var rules = folder.GetAccessControl();
        rules.AddAccessRule(OfItsFiles(new System.Security.Principal.SecurityIdentifier("S-1-3-4"), System.Security.AccessControl.FileSystemRights.Modify, System.Security.AccessControl.AccessControlType.Allow));
        rules.AddAccessRule(OfItsFiles(user, System.Security.AccessControl.FileSystemRights.ChangePermissions, System.Security.AccessControl.AccessControlType.Deny));
        folder.SetAccessControl(rules);

        // Asked as a file is opened, and never by its name, which one that may restore any file, as an administrator over ssh, is let change.
        Assert.Throws<UnauthorizedAccessException>(() => file.Create(FileMode.Open, System.Security.AccessControl.FileSystemRights.Read | System.Security.AccessControl.FileSystemRights.ChangePermissions, FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.None, null).Dispose());
        using var directory = HeldDirectory.Hold(temp.Path, temp.Path, make: false);

        directory.Write("notes.txt", stream => stream.Write("after"u8));

        Assert.Equal("after", File.ReadAllText(file.FullName));

        static System.Security.AccessControl.FileSystemAccessRule OfItsFiles(System.Security.Principal.SecurityIdentifier who, System.Security.AccessControl.FileSystemRights rights, System.Security.AccessControl.AccessControlType kind)
            => new(who, rights, System.Security.AccessControl.InheritanceFlags.ObjectInherit, System.Security.AccessControl.PropagationFlags.InheritOnly, kind);
    }

    /// <summary>
    /// On Windows, a file written in another's place has the access that one had of its own - a person's, kept to themselves among it - and, where it had none, what its directory gives, as ever. Red where each takes its directory's alone.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    [SupportedOSPlatform("windows")]
    public void AWholeWrite_KeepsTheAccessTheFileHadOfItsOwn(bool own)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Linux and macOS keep a file's mode, which other rows are of.");

        using var temp = new TempDirectory();
        var path = temp.WriteFile("notes.txt", "before");

        if (own)
        {
            new WindowsFilePermissions().ProtectSecret(path);
        }

        const System.Security.AccessControl.AccessControlSections Access = System.Security.AccessControl.AccessControlSections.Access;
        var had = new FileInfo(path).GetAccessControl().GetSecurityDescriptorSddlForm(Access);
        using var directory = HeldDirectory.Hold(temp.Path, temp.Path, make: false);

        directory.Write("notes.txt", stream => stream.Write("after"u8));

        Assert.Equal("after", File.ReadAllText(path));
        Assert.Equal(had, new FileInfo(path).GetAccessControl().GetSecurityDescriptorSddlForm(Access));
        Assert.Equal(own, new FileInfo(path).GetAccessControl().AreAccessRulesProtected);
    }

    /// <summary>
    /// On Windows, a whole write into a held directory waits for another program that holds the file there, or deletes it, the
    /// wait told, and lands once it is let go - as a whole write by a path does. Red where the rename is tried once
    /// (HeldDirectory.Write).
    /// </summary>
    /// <param name="deleting">Whether the other program deletes the file, rather than reads it.</param>
    /// <param name="modify">Whether the folder lets this user modify what is in it and remove nothing by the folder's own right.</param>
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [SupportedOSPlatform("windows")]
    public void AWholeWrite_OverAFileAnotherProgramHoldsOrDeletes_WaitsForIt_AndLands(bool deleting, bool modify)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows refuses a rename over a file for what another program does with it.");

        using var temp = new TempDirectory();
        var path = temp.Combine("record.json");
        File.WriteAllText(path, "old");
        using var rights = modify ? PhysicalFileSystemTests.RemovingNothing(temp.Path) : null;
        using IDisposable holder = deleting ? PhysicalFileSystemTests.DeletedOnceClosed(path) : new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var directory = HeldDirectory.Hold(temp.Path, temp.Path, make: false);
        var told = new List<string>();

        using (Waits.TellingTo(wait =>
        {
            // Told as it begins, the rename refused once: let go then, for the next line is due only five seconds on.
            told.Add(wait.Line());
            holder.Dispose();
        }))
        {
            directory.Write("record.json", stream => stream.Write("new"u8));
        }

        Assert.Contains($"the rename over '{path}': another program {(deleting ? "runs, deletes or held" : "holds")} '{path}'", Assert.Single(told), StringComparison.Ordinal);
        Assert.Equal("new", File.ReadAllText(path));
        Assert.Equal([path], Directory.GetFileSystemEntries(temp.Path));
    }

    /// <summary>
    /// On Windows, a whole write into a held directory over a read-only file is refused at once, no wait told, the file as it
    /// was and the one begun gone. Red where a right this user lacks is waited for.
    /// </summary>
    [Fact]
    [SupportedOSPlatform("windows")]
    public void AWholeWrite_OverAReadOnlyFile_IsRefusedAtOnce()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows refuses a rename over a read-only file.");

        using var temp = new TempDirectory();
        var path = temp.Combine("record.json");
        File.WriteAllText(path, "old");
        using var directory = HeldDirectory.Hold(temp.Path, temp.Path, make: false);
        var told = new List<string>();
        Exception? raised;
        File.SetAttributes(path, FileAttributes.ReadOnly);

        try
        {
            using (Waits.TellingTo(wait => told.Add(wait.Line())))
            {
                raised = Record.Exception(() => directory.Write("record.json", stream => stream.Write("new"u8)));
            }
        }
        finally
        {
            File.SetAttributes(path, FileAttributes.Normal);
        }

        Assert.IsType<UnauthorizedAccessException>(raised);
        Assert.Empty(told);
        Assert.Equal("old", File.ReadAllText(path));
        Assert.Equal([path], Directory.GetFileSystemEntries(temp.Path));
    }

    /// <summary>
    /// On Windows, a whole write into a directory that was removed since it was held is refused at once, no wait told: Windows
    /// denies it for as long as the write's own handle is open, so a wait would never end. Red where the denial is read of
    /// the path the directory was reached by.
    /// </summary>
    [Fact]
    [SupportedOSPlatform("windows")]
    public void AWholeWrite_IntoADirectoryRemovedSinceItWasHeld_IsRefusedAtOnce()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows denies a rename into a directory removed for as long as it is held.");

        using var temp = new TempDirectory();
        var path = temp.Combine("gone");
        Directory.CreateDirectory(path);
        using var directory = HeldDirectory.Hold(temp.Path, path, make: false);
        var told = new List<string>();
        Exception? raised;

        using (Waits.TellingTo(wait =>
        {
            told.Add(wait.Line());

            // A wait begun ends, so this row never waits for ever.
            Assert.True(told.Count < 3, "the write waits for a directory it holds itself");
        }))
        {
            raised = Record.Exception(() => directory.Write("record.json", stream =>
            {
                stream.Write("new"u8);
                var begun = Assert.Single(Directory.GetFiles(path));
                File.Move(begun, temp.Combine("taken"));
                Directory.Delete(path);
            }));
        }

        Assert.True(KnownCauses.FileFailure(raised!), raised?.ToString());
        Assert.Empty(told);
    }

    /// <summary>
    /// On Windows, a stop ends a whole write's wait for the file there, which stands as it was, the one begun gone: raised as
    /// the stop where the caller gave it, and as what the file met where the caller has none to give and the work's stop
    /// ended it - a fold's copy, whose record of how far it came is made of a file's failure. Red where the stop does not
    /// reach the wait, or where the work's stop passes a caller that gave none.
    /// </summary>
    /// <param name="given">Whether the caller gives the stop.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    [SupportedOSPlatform("windows")]
    public async Task AWholeWritesWait_EndsWithTheStop_TheFileAsItWas(bool given)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows refuses a rename over a file another program holds.");

        using var temp = new TempDirectory();
        var path = temp.Combine("record.json");
        File.WriteAllText(path, "old");
        using var holder = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var stop = new CancellationTokenSource();
        var told = 0;
        Exception? raised;

        using (FileHolds.StoppedBy(given ? CancellationToken.None : stop.Token))
        using (Waits.TellingTo(_ =>
        {
            if (++told == 2)
            {
                stop.Cancel();
            }
            else if (told == 6)
            {
                // A stop that never reaches the wait ends in a write that lands, never in a row that waits for ever.
                holder.Dispose();
            }
        }))
        {
            raised = await Record.ExceptionAsync(() => VerifiedFileCopy.WriteUnfollowedAsync(
                new HarnessFactory().FileSystem, "new"u8.ToArray(), temp.Path, path, HeldBaseline.AsFound, executable: false, given ? stop.Token : CancellationToken.None));
        }

        if (given)
        {
            Assert.Contains($"the wait for the rename over '{path}' was stopped, so it was not done: ", Assert.IsType<StoppedLeavingException>(raised).Message, StringComparison.Ordinal);
        }
        else
        {
            Assert.True(FileHolds.HeldElsewhere(Assert.IsType<IOException>(raised)));
        }

        Assert.Equal("old", File.ReadAllText(path));
        Assert.Equal([path], Directory.GetFileSystemEntries(temp.Path));
    }

    /// <summary>
    /// On Windows, a whole write decided on what was read of the file leaves one that is that no longer once the write had to
    /// wait: changed before its first try or while it waited, or deleted while it waited; one that is that still is written
    /// over, though the holder kept it from being read meanwhile, or only its time moved. A write decided on nothing there goes
    /// over whatever stands. Red where the baseline is taken once the first try was refused, where a file that is gone is taken
    /// for one that is as it was, or where what could not be read is taken for changed.
    /// </summary>
    /// <param name="met">What becomes of the file.</param>
    /// <param name="over">What the write was decided on.</param>
    /// <param name="left">What stands there after; null for nothing.</param>
    [Theory]
    [InlineData("written before the first try", "read", "another's")]
    [InlineData("written before the first try", "found", "another's")]
    [InlineData("written before the first try", "nothing", "another's")]
    [InlineData("written before the first try", null, "new")]
    [InlineData("written during the wait", "read", "another's")]
    [InlineData("written during the wait", "found", "another's")]
    [InlineData("written during the wait", null, "new")]
    [InlineData("deleted during the wait", "read", null)]
    [InlineData("deleted during the wait", "found", null)]
    [InlineData("deleted during the wait", null, "new")]
    [InlineData("kept from being read", "read", "new")]
    [InlineData("touched", "read", "new")]
    [SupportedOSPlatform("windows")]
    public void AWholeWrite_LeavesAFileThatIsNoLongerWhatItWasDecidedOn_OnceItWaited(string met, string? over, string? left)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows refuses a rename over a file another program holds.");

        using var temp = new TempDirectory();
        var path = temp.Combine("record.json");
        File.WriteAllText(path, "old");
        using var holder = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, met == "kept from being read" ? FileShare.None : FileShare.ReadWrite);
        using var directory = HeldDirectory.Hold(temp.Path, temp.Path, make: false);
        var baseline = over switch
        {
            "read" => HeldBaseline.Of(FileContentHash.Of("old"u8)),
            "found" => HeldBaseline.AsFound,
            "nothing" => HeldBaseline.Of(digest: null),
            _ => null,
        };
        var told = 0;
        Exception? raised;

        using (Waits.TellingTo(_ =>
        {
            if (++told != 3)
            {
                return;
            }

            if (met == "written during the wait")
            {
                holder.Write("another's"u8);
            }

            holder.Dispose();

            if (met == "deleted during the wait")
            {
                File.Delete(path);
            }
            else if (met == "touched")
            {
                File.SetLastWriteTimeUtc(path, new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc));
            }
        }))
        {
            raised = Record.Exception(() => directory.Write(
                "record.json",
                stream =>
                {
                    stream.Write("new"u8);

                    if (met == "written before the first try")
                    {
                        holder.Write("another's"u8);
                        holder.Flush();
                    }
                },
                over: baseline));
        }

        holder.Dispose();
        Assert.Equal(left == "new" ? null : $"'{path}' changed after this write was decided, while another program held it, and it is left as it stands", raised?.Message);
        Assert.Equal(left, File.Exists(path) ? File.ReadAllText(path) : null);
        Assert.Equal(left is null ? [] : [path], Directory.GetFileSystemEntries(temp.Path));
    }

    /// <summary>
    /// On Windows, a file another program writes while it is read again to be told from what the write was decided on - in a
    /// part read already - and lets go before that read is answered is left as it stands: what was read is no longer what it
    /// holds. Red where how it stands is not asked again after its bytes.
    /// </summary>
    [Fact]
    [SupportedOSPlatform("windows")]
    public void AWholeWrite_LeavesAFileWrittenWhileItWasReadAgain()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows refuses a rename over a file another program holds.");

        using var temp = new TempDirectory();
        var path = temp.Combine("record.json");
        File.WriteAllText(path, "old");
        using var holder = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);
        var native = new WrittenOnceRead(() =>
        {
            holder.Write("another's"u8);
            holder.Dispose();
        });
        using var directory = HeldDirectory.Hold(native, temp.Path, temp.Path, make: false);

        var raised = Record.Exception(() => directory.Write("record.json", stream => stream.Write("new"u8), over: HeldBaseline.Of(FileContentHash.Of("old"u8))));

        Assert.True(native.Written);
        Assert.Equal($"'{path}' changed after this write was decided, while another program held it, and it is left as it stands", Assert.IsType<HeldChangedException>(raised).Message);
        Assert.Equal("another's", File.ReadAllText(path));
        Assert.Equal([path], Directory.GetFileSystemEntries(temp.Path));
    }

    /// <summary>This system's way of acting on held directories, <paramref name="written"/> called once a file opened to be read has been: at whatever is asked next after the look taken before its bytes.</summary>
    private sealed class WrittenOnceRead(Action written) : PassThroughNative
    {
        private int _looks = -1;

        /// <summary>Whether it was called.</summary>
        public bool Written { get; private set; }

        public override SafeFileHandle OpenFile(SafeFileHandle parent, string name, string path)
        {
            _looks = 0;
            return base.OpenFile(parent, name, path);
        }

        public override HeldStanding StandingOf(SafeFileHandle handle, string path)
        {
            if (_looks == 0)
            {
                _looks = 1;
            }
            else
            {
                Read();
            }

            return base.StandingOf(handle, path);
        }

        public override void Replace(SafeFileHandle parent, string temporary, SafeFileHandle begun, string name, string path)
        {
            Read();
            base.Replace(parent, temporary, begun, name, path);
        }

        private void Read()
        {
            if (_looks == 1 && !Written)
            {
                Written = true;
                written();
            }
        }
    }

    /// <summary>
    /// A file made below a directory held has the mode asked for, less the umask, from the moment it is made
    /// (UnixHeld.MadeAt), each of several modes in turn, so none of them is had by chance: a file of its owner's alone is
    /// never another's to open, and a lock's file never one its owner may not. Red where the mode is passed to openat where
    /// Apple's arm64 does not read it: the file has then whatever bits stood there, until something sets them.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void AFileMadeBelowADirectoryHeld_HasTheModeAskedFor_FromItsMaking()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Only Linux and macOS give a file a mode.");

        using var temp = new TempDirectory();
        using var directory = new UnixHeld().OpenAnchor(temp.Path);
        File.WriteAllText(temp.Combine("runtimes"), string.Empty);
        var most = (int)File.GetUnixFileMode(temp.Combine("runtimes"));
        int[] asked = [0x180, 0x100, 0x1A4, 0x1B6, 0x1A0, 0x180];

        var had = asked.Select((mode, at) =>
        {
            // 1: O_WRONLY.
            var descriptor = UnixHeld.MadeAt(directory, $"made{at}", 1, mode);
            Assert.True(descriptor >= 0, $"openat failed: {System.Runtime.InteropServices.Marshal.GetLastPInvokeErrorMessage()}");
            using var file = new SafeFileHandle(descriptor, ownsHandle: true);
            return (int)File.GetUnixFileMode(file);
        }).ToArray();

        Assert.Equal(asked.Select(mode => mode & most), had);
    }

    /// <summary>
    /// "Below the root" is the hold's own reading (HeldDirectory.IsBelow): never the root itself, nor a directory beside it
    /// whose name starts with the root's, nor one above it; any spelling of a path below it is below it. The walk that
    /// removes directories a deletion emptied asks it, so what it asks before it holds is what the hold reads: it takes
    /// each directory below the root that is left holding nothing, and stops at the root, never removing it, and takes
    /// nothing beside it. Red where "below" took in the root: the walk asked to hold the root from above it.
    /// </summary>
    [Fact]
    public void BelowARoot_IsTheHoldsOwnReading_AndTheEmptiedWalkStopsAtTheRoot_TakingNothingBesideIt()
    {
        using var temp = new TempDirectory();
        var files = new HarnessFactory().FileSystem;
        var root = temp.Combine("copy");
        var beside = temp.Combine("copy2");
        Directory.CreateDirectory(Path.Combine(root, "a", "b"));
        Directory.CreateDirectory(Path.Combine(beside, "c"));

        Assert.Equal(
            (false, true, true, false, false),
            (HeldDirectory.IsBelow(root, root),
                HeldDirectory.IsBelow(root, Path.Combine(root, "a")),
                HeldDirectory.IsBelow(root, Path.Combine(root, "a", "..", "a", "b")),
                HeldDirectory.IsBelow(root, Path.Combine(beside, "c")),
                HeldDirectory.IsBelow(root, temp.Path)));

        Assert.Equal(0, files.RemoveEmptiedDirectories(root, Path.Combine(beside, "c")).Count);
        Assert.True(Directory.Exists(Path.Combine(beside, "c")));

        Assert.Equal(2, files.RemoveEmptiedDirectories(root, Path.Combine(root, "a", "b")).Count);
        Assert.True(Directory.Exists(root));
        Assert.Empty(Directory.EnumerateFileSystemEntries(root));
    }

    /// <summary>
    /// A chain of directories a removal emptied is removed from its deepest up with each directory opened once each way: the
    /// root held once, each directory above the one asked opened once on the way down by its name and once on the way up as
    /// itself from the one below, each removed once - the work linear in the depth, twice as deep twice as much. Red where
    /// each level was held again from the root: the anchors held grew with the depth, the opens with its square.
    /// </summary>
    /// <param name="depth">How deep the chain is.</param>
    [Theory]
    [InlineData(8)]
    [InlineData(16)]
    [InlineData(24)]
    public void AnEmptiedChain_IsRemovedUpward_EachDirectoryOpenedOnceEachWay(int depth)
    {
        using var temp = new TempDirectory();
        var root = temp.Combine("copy");
        var deepest = Path.Combine([root, .. Enumerable.Repeat("d", depth)]);
        Directory.CreateDirectory(deepest);
        var native = new CountingNative();

        var removed = new HeldThrough(new HarnessFactory().FileSystem, native).RemoveEmptiedDirectories(root, deepest);

        Assert.Equal((depth, 1, depth - 1, depth - 1, depth), (removed.Count, native.Anchors, native.Opens, native.Aboves, native.Removals));
        Assert.Empty(Directory.EnumerateFileSystemEntries(root));
    }

    /// <summary>
    /// The walk that removes an emptied chain is linear in its depth, the path text it makes through the one count counted
    /// with it (WalkedPath.Text, Work.Text): each level's path is carried a name after the one above it and handed so to the
    /// system's own calls, and what went is answered as the one asked and how many went (EmptiedChain), so no level's path
    /// is made while nothing fails and nothing is said. Red where a level's path was joined whole for its open or its
    /// removal: the text made grew with the square of the depth. What went is said by whoever asked, each path cut from its
    /// own spelling of the one asked (EmptiedDirectory.Chain).
    /// </summary>
    [Fact]
    public void AnEmptiedChainsWalk_IsLinearInItsDepth_NoLevelsPathMadeWhole()
    {
        using var temp = new TempDirectory();
        var files = new HarnessFactory().FileSystem;

        LinearWork.Holds(
            depth =>
            {
                var root = temp.Combine($"copy{depth}");
                var deepest = Path.Combine([root, .. Enumerable.Repeat("d", depth)]);
                Directory.CreateDirectory(deepest);

                return () => Assert.Equal(depth, files.RemoveEmptiedDirectories(root, deepest).Count);
            },
            10,
            "the emptied walk's steps and the path text it made");
    }

    /// <summary>
    /// A directory above that nothing tells - a volume that keeps no file id - is kept held as the walk goes below it, handed
    /// back once as itself, and a second asking is refused rather than read as a directory to hold by nothing: nothing that
    /// tells no directory ever reaches the system as what to hold one by. Red where the second asking went on to hold a
    /// directory by an empty identity.
    /// </summary>
    [Fact]
    public void ADirectoryAboveNothingTells_IsHandedBackOnce_ASecondAskingRefused()
    {
        using var temp = new TempDirectory();
        var root = temp.Combine("copy");
        Directory.CreateDirectory(Path.Combine(root, "a"));

        using var held = HeldDirectory.Hold(new UntoldVolume(), temp.Path, root, make: false);
        using var below = held.Below("a", make: false);
        using var left = held.LetGoBelow(below);

        Assert.Same(held, left.Back(below));

        var again = Assert.Throws<InvalidOperationException>(() => left.Back(below));

        Assert.Equal($"'{root}' was kept, as nothing tells it, and handed back already: it is held again by nothing.", again.Message);
    }

    /// <summary>
    /// What an emptied walk took is answered as one chain - the one asked and how many went - counted as each goes, the walk
    /// stopping at the one left holding something; and a chain is one walk's: walked again, it is refused, its count left as
    /// the walk made it, never a second walk's levels added to it. Red where what went was counted short of the chain or past
    /// it, or where a chain walked twice counted both walks.
    /// </summary>
    [Fact]
    public void EmptiedChain_CountsEachDirectoryThatWent_AndIsOneWalks()
    {
        using var temp = new TempDirectory();
        var files = new HarnessFactory().FileSystem;
        var root = temp.Combine("copy");
        var deepest = Path.Combine(root, "a", "b", "c");
        Directory.CreateDirectory(deepest);
        Directory.CreateDirectory(Path.Combine(root, "kept"));
        var chain = files.RemoveEmptiedDirectories(root, deepest);

        Assert.Equal(3, chain.Count);
        Assert.Equal(["kept"], Directory.GetDirectories(root).Select(Path.GetFileName));

        Directory.CreateDirectory(deepest);

        var again = Assert.Throws<InvalidOperationException>(() => files.RemoveEmptiedDirectories(chain));

        Assert.Equal($"The emptied chain from '{deepest}' was walked already: a chain is one walk's, its count that walk's alone.", again.Message);
        Assert.Equal(3, chain.Count);
        Assert.True(Directory.Exists(deepest));
    }

    /// <summary>
    /// The walk that removes an emptied chain never holds the directory it removes, and holds two directories at once however
    /// deep the chain is: each level above let go once the one below it is held, held again as itself on the way back, and
    /// the one below let go before it is removed. So on a volume that takes no POSIX removal - where a directory removed while
    /// it is held stays pending, and the one above it is then not empty - the whole chain goes, and no chain runs out of the
    /// handles a process may hold. Red where every level was kept held down the chain: the removal of each directory above
    /// the one asked met a handle of its own, and the most held at once grew with the depth.
    /// </summary>
    /// <param name="depth">How deep the chain is.</param>
    [Theory]
    [InlineData(8)]
    [InlineData(16)]
    [InlineData(24)]
    public void AnEmptiedChain_IsRemovedWithNoDirectoryHeldAsItIsRemoved_TwoHeldAtOnceAtAnyDepth(int depth)
    {
        using var temp = new TempDirectory();
        var root = temp.Combine("copy");
        var deepest = Path.Combine([root, .. Enumerable.Repeat("d", depth)]);
        Directory.CreateDirectory(deepest);
        var native = new PendingWhileHeld();

        var removed = new HeldThrough(new HarnessFactory().FileSystem, native).RemoveEmptiedDirectories(root, deepest);

        Assert.Equal((depth, 2), (removed.Count, native.MostHeld));
        Assert.Empty(Directory.EnumerateFileSystemEntries(root));
    }

    /// <summary>
    /// A directory above an emptied chain, found gone as the walk comes back to it - another removal took it, with all it held -
    /// ends the walk as one not there does, on every system: what went before it counted, nothing raised. As the system answers
    /// it (real) - on Windows an open by an id that names nothing any more, whatever Windows answers for it - and as a file not
    /// found (said). Red where the walk raised it: a sync's removal of what its deletions emptied was refused, its legs
    /// unmeasured, for a directory that was gone as asked; and, on Windows, where an id naming nothing was answered as a failure
    /// of the system.
    /// </summary>
    /// <param name="answer">How the parent's absence is answered: by the system's own open (<c>real</c>) or a file not found (<c>said</c>).</param>
    [Theory]
    [InlineData("real")]
    [InlineData("said")]
    public void ADirectoryAboveFoundGoneAsTheWalkComesBack_EndsTheWalk_WhatWentCounted_NothingRaised(string answer)
    {
        using var temp = new TempDirectory();
        var root = temp.Combine("copy");
        var deepest = Path.Combine(root, "x", "y", "z");
        Directory.CreateDirectory(deepest);
        var chain = new EmptiedChain(root, deepest);

        _ = new HeldThrough(new HarnessFactory().FileSystem, new AboveTakenAway("x", answer)).RemoveEmptiedDirectories(chain);

        Assert.Equal(1, chain.Count);
        Assert.Empty(Directory.EnumerateFileSystemEntries(root));
    }

    /// <summary>
    /// A directory above an emptied chain that is no longer the one the walk went below from - the one below moved into another
    /// while the walk was below it - is raised, naming it, never passed over as gone: what went before it counted, and nothing
    /// more removed through a directory the walk cannot tell. Red where the walk took every failure to hold the one above as
    /// one gone, and ended in silence.
    /// </summary>
    [Fact]
    public void ADirectoryAboveMovedAsTheWalkComesBack_IsRaisedNamingIt_WhatWentCounted()
    {
        using var temp = new TempDirectory();
        var root = temp.Combine("copy");
        var deepest = Path.Combine(root, "x", "y", "z");
        Directory.CreateDirectory(deepest);
        var chain = new EmptiedChain(root, deepest);

        var raised = Assert.Throws<IOException>(() => new HeldThrough(new HarnessFactory().FileSystem, new AboveTakenAway("x", "moved")).RemoveEmptiedDirectories(chain));

        Assert.Equal(
            $"'{Path.Combine(root, "x")}' is no longer the directory a directory walked below it stood in: it was moved while that was walked, so nothing more is done through it",
            raised.Message);
        Assert.Equal(1, chain.Count);
        Assert.True(Directory.Exists(Path.Combine(root, "x", "y")));
    }

    /// <summary>
    /// The system's own calls, but that as the directory named <paramref name="at"/> is held again from the one below it, it is
    /// taken away first: removed with the one below by another removal, then answered by the system's own open
    /// (<c>real</c>) or as a file not found (<c>said</c>); or answered as one that is no longer the directory the walk went
    /// below from (<c>moved</c>), left as it stands.
    /// </summary>
    private sealed class AboveTakenAway(string at, string how) : PassThroughNative
    {
        public override SafeFileHandle OpenAbove(SafeFileHandle child, byte[] identity, string path)
        {
            if (!string.Equals(Path.GetFileName(path), at, StringComparison.Ordinal))
            {
                return base.OpenAbove(child, identity, path);
            }

            if (how == "moved")
            {
                throw new IOException($"'{path}' is no longer the directory a directory walked below it stood in: it was moved while that was walked, so nothing more is done through it");
            }

            using (var above = base.OpenAbove(child, identity, path))
            {
                foreach (var entry in base.Entries(above, path))
                {
                    base.Remove(above, entry.Name, directory: true, Path.Combine(path, entry.Name));
                }
            }

            Directory.Delete(path);

            return how == "real" ? base.OpenAbove(child, identity, path) : throw new FileNotFoundException($"Could not find '{path}'.", path);
        }
    }

    /// <summary>
    /// The system's own calls, but that a directory removed while a handle this process opened on it is still open is refused,
    /// as a volume that takes no POSIX removal leaves it pending; and the most handles held at once counted.
    /// </summary>
    private sealed class PendingWhileHeld : PassThroughNative
    {
        private readonly List<(SafeFileHandle Handle, string Path)> _opened = [];

        public int MostHeld { get; private set; }

        public override SafeFileHandle OpenAnchor(string path) => Held(base.OpenAnchor(path), path);

        public override HeldOpen OpenDirectory(SafeFileHandle parent, string name, string path)
        {
            var opened = base.OpenDirectory(parent, name, path);

            if (opened.Handle is { } handle)
            {
                _ = Held(handle, path);
            }

            return opened;
        }

        public override SafeFileHandle OpenAbove(SafeFileHandle child, byte[] identity, string path) => Held(base.OpenAbove(child, identity, path), path);

        public override void Remove(SafeFileHandle parent, string name, bool directory, string path)
        {
            if (_opened.Any(open => !open.Handle.IsClosed && string.Equals(open.Path, path, StringComparison.Ordinal)))
            {
                throw new IOException($"'{path}' is held open, so this volume leaves its removal pending");
            }

            base.Remove(parent, name, directory, path);
        }

        private SafeFileHandle Held(SafeFileHandle handle, string path)
        {
            _opened.Add((handle, path));
            MostHeld = Math.Max(MostHeld, _opened.Count(open => !open.Handle.IsClosed));

            return handle;
        }
    }

    /// <summary>
    /// A directory renamed as it is held is the very directory held: a link or a directory put at its name between its hold
    /// and its rename - as a command still running in the copy could put one - is never renamed unsaid. On Windows the
    /// directory held is renamed by its handle, wherever it stands, and what was put there is left where it was put; on Linux
    /// and macOS, which rename by a name alone, the entry at the new name is told against the directory held, and the rename
    /// refused naming both - a link as one on the way, for which a sync refuses the copy (13) as it does the same link met at the
    /// hold, anything else as not the directory held. Red where the rename went by the name alone: what was put there was
    /// renamed, with nothing said, and the directory held was then entered by its new name; and red where the refusal was a
    /// plain failure of the system, which a sync reads as the machine's.
    /// </summary>
    /// <param name="link">Whether a link is put at the name; a directory otherwise.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ADirectoryRenamedAsItIsHeld_IsTheOneRenamed_ALinkPutAtItsNameNeverRenamedUnsaid(bool link)
    {
        using var temp = new TempDirectory();
        var root = temp.Combine("copy");
        Directory.CreateDirectory(Path.Combine(root, "old"));
        File.WriteAllText(Path.Combine(root, "old", "a.txt"), "a");
        Directory.CreateDirectory(temp.Combine("outside"));
        using var top = HeldDirectory.Hold(new PutAtRename(root, "old", "moved", link ? temp.Combine("outside") : null), root, root, make: false);
        var put = link ? PathKind.Link : PathKind.Directory;

        if (OperatingSystem.IsWindows())
        {
            using var renamed = top.Renamed("old", "new", replace: false);

            Assert.Equal(["a.txt"], renamed.Entries().Select(entry => entry.Name));
            Assert.Equal((PathKind.Directory, put, PathKind.None), (top.KindOf("new"), top.KindOf("old"), top.KindOf("moved")));
            Assert.True(File.Exists(Path.Combine(root, "new", "a.txt")));
            return;
        }

        var (renamedTo, heldAt) = (Path.Combine(root, "new"), Path.Combine(root, "old"));

        if (link)
        {
            var refused = Assert.Throws<LinkOnTheWayException>(() => top.Renamed("old", "new", replace: false));

            Assert.Equal(
                ($"'{renamedTo}' is a link put at '{heldAt}' since the directory there was held, and was renamed in its place: the tool never follows a link in a place an isolated process writes", renamedTo),
                (refused.Message, refused.Link));
        }
        else
        {
            var refused = Assert.Throws<NotTheHeldDirectoryException>(() => top.Renamed("old", "new", replace: false));

            Assert.Equal(
                $"'{renamedTo}' is not the directory '{heldAt}' held before it was renamed: what stood at '{heldAt}' was put there since, and was renamed in its place",
                refused.Message);
        }

        Assert.Equal((put, PathKind.Directory, PathKind.None), (top.KindOf("new"), top.KindOf("moved"), top.KindOf("old")));
        Assert.True(File.Exists(Path.Combine(root, "moved", "a.txt")));
    }

    /// <summary>The system's own, but no directory told from another: a volume that keeps no file id.</summary>
    internal sealed class UntoldVolume() : PassThroughNative
    {
        public override byte[]? IdentityOf(SafeFileHandle directory, WalkedPath path) => null;
    }

    /// <summary>
    /// A rename by a held directory's name that finds nothing at the new name once renamed - what it renamed moved or removed
    /// since - is a plain failure of the machine's, which a sync reads as its work unmeasured, run again: what the rename took
    /// is not told, so it is never said to be something put at the name since, which refuses a copy (13) with a remedy the
    /// next run does not need. A link there is one on the way; anything else is not the directory held. Red where nothing
    /// there was read as not the directory held.
    /// </summary>
    [Fact]
    public void ARenameFindingNothingAtTheNewName_IsTheMachinesFailure_NeverSomethingPutThere()
    {
        var (to, from) = (WalkedPath.Whole("/copy/new"), WalkedPath.Whole("/copy/old"));
        var gone = HeldDirectory.NotRenamedAsHeld(PathKind.None, to, from);
        var refused = DssHarness.Core.Sync.SyncRefusals.Unwritten("'old/' could not be renamed 'new/'", gone);

        Assert.Equal(
            (typeof(IOException), "'/copy/new' is not there once '/copy/old' was renamed to it: what was renamed was moved or removed since"),
            (gone.GetType(), gone.Message));
        Assert.Equal((DssHarness.Core.Execution.LegExit.InputsMoved, true), (refused.ExitCode, refused.Unmeasured));
        Assert.IsType<LinkOnTheWayException>(HeldDirectory.NotRenamedAsHeld(PathKind.Link, to, from));
        Assert.IsType<NotTheHeldDirectoryException>(HeldDirectory.NotRenamedAsHeld(PathKind.Directory, to, from));
        Assert.IsType<NotTheHeldDirectoryException>(HeldDirectory.NotRenamedAsHeld(PathKind.File, to, from));
    }

    /// <summary>
    /// The system's own calls, but that as the directory <paramref name="at"/> of <paramref name="root"/>, held, is to be
    /// renamed, it is first renamed <paramref name="movedTo"/> by its name and something else put at its name: a link to
    /// <paramref name="target"/>, or an empty directory where none is given.
    /// </summary>
    internal sealed class PutAtRename(string root, string at, string movedTo, string? target) : PassThroughNative
    {
        public override void RenameHeld(SafeFileHandle parent, string name, SafeFileHandle held, string newName, bool replace, WalkedPath from, WalkedPath to)
        {
            if (string.Equals(name, at, StringComparison.Ordinal))
            {
                base.Rename(parent, name, parent, movedTo, replace: false, from.Text, Path.Combine(root, movedTo));

                if (target is null)
                {
                    Directory.CreateDirectory(Path.Combine(root, at));
                }
                else
                {
                    TestLinks.DirectoryLink(Path.Combine(root, at), target);
                }
            }

            base.RenameHeld(parent, name, held, newName, replace, from, to);
        }
    }

    /// <summary>The system's own calls, each anchor held, directory opened by name, directory held again from below and entry removed by name counted.</summary>
    private sealed class CountingNative : PassThroughNative
    {
        public int Anchors { get; private set; }

        public int Opens { get; private set; }

        public int Aboves { get; private set; }

        public override SafeFileHandle OpenAbove(SafeFileHandle child, byte[] identity, string path)
        {
            Aboves++;
            return base.OpenAbove(child, identity, path);
        }

        public int Removals { get; private set; }

        public override SafeFileHandle OpenAnchor(string path)
        {
            Anchors++;
            return base.OpenAnchor(path);
        }

        public override HeldOpen OpenDirectory(SafeFileHandle parent, string name, string path)
        {
            Opens++;
            return base.OpenDirectory(parent, name, path);
        }

        public override void Remove(SafeFileHandle parent, string name, bool directory, string path)
        {
            Removals++;
            base.Remove(parent, name, directory, path);
        }
    }

    /// <summary>
    /// A directory made below a held anchor, with a file, a directory holding a file, a link and - where a pipe can be made
    /// in a directory - a pipe, is listed whole, each entry once with its kind as itself (the link as a link, never what it
    /// leads to; a pipe as no directory and no link), and then removed through the handle by a walk of that listing: gone
    /// from its anchor afterwards, with everything in it.
    /// </summary>
    [Fact]
    public void AHeldDirectory_IsListedAndEmptied_ByTheSystemsOwnCalls()
    {
        using var temp = new TempDirectory();
        using var anchor = HeldDirectory.Hold(HeldDirectory.SystemNative, temp.Path, temp.Path, make: false);
        var tree = anchor.Below("tree", make: true);
        tree.Write("a.txt", stream => stream.WriteByte(1));
        using (var below = tree.Below("d", make: true))
        {
            below.Write("b.txt", stream => stream.WriteByte(2));
        }

        TestLinks.DirectoryLink(Path.Combine(temp.Path, "tree", "l"), Path.Combine(temp.Path, "tree", "d"));

        if (!OperatingSystem.IsWindows())
        {
            TestLinks.Fifo(Path.Combine(temp.Path, "tree", "p"));
        }

        var listed = tree.Entries();

        Assert.Equal(
            OperatingSystem.IsWindows() ? Files : FilesWithPipe,
            listed.Select(entry => (entry.Name, entry.Kind)).OrderBy(entry => entry.Name, StringComparer.Ordinal).ToArray());

        // Listed again through the same handle, every entry again: a listing reads from the directory's first entry, never
        // from where the one before it ended.
        Assert.Equal(
            OperatingSystem.IsWindows() ? Files : FilesWithPipe,
            tree.Entries().Select(entry => (entry.Name, entry.Kind)).OrderBy(entry => entry.Name, StringComparer.Ordinal).ToArray());
        Assert.Equal(PathKind.File, tree.KindOf("a.txt"));
        Assert.Equal(PathKind.Directory, tree.KindOf("d"));
        Assert.Equal(PathKind.Link, tree.KindOf("l"));
        tree.Dispose();

        anchor.DeleteDirectory("tree", TestContext.Current.CancellationToken);

        Assert.Equal(PathKind.None, anchor.KindOf("tree"));
        Assert.False(Directory.Exists(temp.Combine("tree")));
        Assert.DoesNotContain(anchor.Entries(), entry => entry.Name == "tree");
    }

    /// <summary>
    /// A removal adds up what it frees as it goes, at any depth: each file whose last name went, once, and nothing of one a name
    /// outside holds still, nor of a link. Red where a linked file is counted, or one with two names in the tree twice or never.
    /// </summary>
    [Fact]
    public void ARemoval_AddsUpWhatItFrees_AFileLinkedElsewhereCountingNothing()
    {
        using var temp = new TempDirectory();
        using var anchor = HeldDirectory.Hold(HeldDirectory.SystemNative, temp.Path, temp.Path, make: false);
        var deep = Directory.CreateDirectory(temp.Combine("tree", "d")).FullName;
        File.WriteAllText(temp.Combine("tree", "a.txt"), "12345");
        File.WriteAllText(Path.Combine(deep, "b.txt"), "1234567");
        File.WriteAllText(Path.Combine(deep, "twice"), new string('t', 100));
        TestLinks.FileLink(temp.Combine("tree", "again"), Path.Combine(deep, "twice"));
        File.WriteAllText(temp.Combine("outside"), new string('o', 1000));
        TestLinks.FileLink(Path.Combine(deep, "shared"), temp.Combine("outside"));
        TestLinks.DirectoryLink(temp.Combine("tree", "l"), deep);
        var freed = new HeldFreed();

        anchor.DeleteDirectory(new HeldName("tree", PathKind.Directory), TestContext.Current.CancellationToken, freed);

        Assert.Equal((112L, false, true), (freed.Bytes, Directory.Exists(temp.Combine("tree")), File.Exists(temp.Combine("outside"))));
    }

    /// <summary>
    /// On Linux a name may be any bytes, and a tree can hold one that is no UTF-8. Such a tree is emptied, and then removed
    /// from the directory it is in, whole: each entry by the bytes the system gave its name - a file so named, and a
    /// directory so named holding a file so named and one whose name is UTF-8. What such a name reads as, each byte that is
    /// no UTF-8 a U+FFFD, is no name the system takes, and is asked of nothing: not opened by, not looked up by, not removed
    /// by. So what isolated work names so is deleted as anything else is, never left standing behind a failure. macOS keeps
    /// no such name; on Windows every name is told (<see cref="OnWindows_EveryNameIsTold_SoNothingIsAskedByBytes"/>).
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void OnLinux_ATreeHoldingANameThatIsNoUtf8_IsEmptiedAndRemoved_ByItsBytes_NeverByTheNameItReadsAs()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Only Linux keeps a name that is no UTF-8, as macOS's keeps none; on Windows see OnWindows_EveryNameIsTold_SoNothingIsAskedByBytes.");

        using var temp = new TempDirectory();
        var tree = Encoding.UTF8.GetBytes(temp.Combine("tree"));

        // The names' bytes as the system keeps them: 0xE9, 0xFE and 0xFF are no UTF-8. Not string literals, whose \xE9 is
        // the character it names, which UTF-8 spells in two bytes.
        var odd = Under(tree, [0x63, 0x61, 0x66, 0xE9, 0x2E, 0x74, 0x78, 0x74]);
        var named = Under(tree, [0x63, 0x61, 0x66, 0xFE, 0x2E, 0x64]);
        var inner = Under(named, [0x63, 0x61, 0x66, 0xFF, 0x2E, 0x74, 0x78, 0x74]);
        var inside = Under(named, "inside.txt"u8.ToArray());
        var asked = new Asking();

        try
        {
            Assert.SkipUnless(Scene(), "This file system keeps no name that is no UTF-8, as macOS's keeps none.");

            // Emptied: the directory so named is entered by its bytes and emptied with the rest, and nothing is left in the tree.
            using (var anchor = HeldDirectory.Hold(asked, temp.Path, temp.Path, make: false))
            using (var held = anchor.Below("tree", make: false))
            {
                held.Empty();

                Assert.Empty(held.Entries());
            }

            Assert.Equal(["open tree", "remove file inside.txt", "remove file told.txt"], Said(asked.ByName));
            Assert.Equal(["open caf\\xFE.d", "remove directory caf\\xFE.d", "remove file caf\\xE9.txt", "remove file caf\\xFF.txt"], Said(asked.ByBytes));

            // Removed whole from the directory it is in, by what each entry is as listed; the last question is whether it is gone.
            Assert.True(Scene());
            asked.ByName.Clear();
            asked.ByBytes.Clear();

            using (var anchor = HeldDirectory.Hold(asked, temp.Path, temp.Path, make: false))
            {
                anchor.DeleteDirectory("tree", TestContext.Current.CancellationToken);

                Assert.Equal(PathKind.None, anchor.KindOf("tree"));
            }

            Assert.Equal(["kind tree", "kind tree", "open tree", "remove directory tree", "remove file inside.txt", "remove file told.txt"], Said(asked.ByName));
            Assert.Equal(["open caf\\xFE.d", "remove directory caf\\xFE.d", "remove file caf\\xE9.txt", "remove file caf\\xFF.txt"], Said(asked.ByBytes));
        }
        finally
        {
            // By their bytes, whatever the test left: the runtime's own removal of the temporary directory cannot name them.
            foreach (var left in new[] { odd, inner, inside }.Where(TestLinks.ThereByBytes))
            {
                TestLinks.RemoveByBytes(left);
            }

            if (TestLinks.ThereByBytes(named))
            {
                TestLinks.RemoveDirectoryByBytes(named);
            }
        }

        static byte[] Under(byte[] directory, byte[] name) => [.. directory, (byte)'/', .. name];

        static List<string> Said(List<(string Asked, string Name)> asked) => [.. asked.Select(one => $"{one.Asked} {one.Name}").Order(StringComparer.Ordinal)];

        bool Scene()
        {
            Directory.CreateDirectory(temp.Combine("tree"));
            File.WriteAllText(temp.Combine("tree", "told.txt"), "told");

            return TestLinks.FileByBytes(odd, "odd"u8.ToArray()) && TestLinks.DirectoryByBytes(named)
                && TestLinks.FileByBytes(inner, "x"u8.ToArray()) && TestLinks.FileByBytes(inside, "in"u8.ToArray());
        }
    }

    /// <summary>
    /// On Windows every name is told: a listing names each entry in UTF-16, which is always whole, so no entry is named by
    /// its bytes and nothing is asked of them - the three acts that could take a name so are refused, saying why, before
    /// anything reaches the system. Linux and macOS keep a name that is no UTF-8; see
    /// <see cref="OnLinux_ATreeHoldingANameThatIsNoUtf8_IsEmptiedAndRemoved_ByItsBytes_NeverByTheNameItReadsAs"/>.
    /// </summary>
    [Fact]
    public void OnWindows_EveryNameIsTold_SoNothingIsAskedByBytes()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows names every entry in UTF-16; on Linux and macOS see OnLinux_ATreeHoldingANameThatIsNoUtf8_IsEmptiedAndRemoved_ByItsBytes_NeverByTheNameItReadsAs.");

        using var temp = new TempDirectory();
        var folder = temp.Combine("caf\u00e9");

        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "\u00e9.txt"), "\u00e9");

        using var held = HeldDirectory.Hold(HeldDirectory.SystemNative, temp.Path, temp.Path, make: false);
        using var below = held.Below("caf\u00e9", make: false);
        using var nothing = new SafeFileHandle();

        Assert.Equal([("\u00e9.txt", PathKind.File)], below.Entries().Select(entry => (entry.Name, entry.Kind)).ToArray());
        Assert.Equal([("\u00e9.txt", true, "\u00e9.txt")], below.Entries().Select(entry => (entry.Name, entry.Told, entry.Said)).ToArray());

        const string refused = "A name that is no UTF-8 is kept by Linux and macOS alone; this system's listings give none, so nothing here is asked by bytes.";

        Assert.Equal(refused, Assert.Throws<InvalidOperationException>(() => HeldDirectory.SystemNative.Remove(nothing, [0x63, 0x61, 0x66, 0xE9], directory: false, temp.Combine("caf\uFFFD.txt"))).Message);
        Assert.Equal(refused, Assert.Throws<InvalidOperationException>(() => HeldDirectory.SystemNative.OpenDirectory(nothing, [0x63, 0x61, 0x66, 0xE9], temp.Combine("caf\uFFFD.txt"))).Message);
        Assert.Equal(refused, Assert.Throws<InvalidOperationException>(() => HeldDirectory.SystemNative.StandingAt(nothing, [0x63, 0x61, 0x66, 0xE9], temp.Combine("caf\uFFFD.txt"))).Message);
    }

    /// <summary>
    /// On Windows an entry is hard-linked by its handle, opened relative to its directory as itself, into a directory named by
    /// its own handle: the link is the very file, told by the same identity - its volume's serial and its file id - and what
    /// is written through either is the other's; a directory is never linked, refused as an I/O failure that says so, and an
    /// entry that is not there is not found. The identity of an entry is read by it opened relative to its directory, and
    /// none is told where nothing is there.
    /// </summary>
    [Fact]
    public void OnWindows_AnEntryIsHardLinkedByItsHandle_TheVeryFile_ADirectoryNever()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Linux and macOS link by linkat; the mirror's tests hold it there.");

        using var temp = new TempDirectory();
        Directory.CreateDirectory(temp.Combine("into"));
        Directory.CreateDirectory(temp.Combine("d"));
        File.WriteAllText(temp.Combine("a.txt"), "first");

        using var held = HeldDirectory.Hold(HeldDirectory.SystemNative, temp.Path, temp.Path, make: false);
        using var into = held.Below("into", make: false);

        held.Link("a.txt", into, "b.txt");
        File.AppendAllText(temp.Combine("a.txt"), " and more");

        Assert.NotNull(held.IdentityOf("a.txt"));
        Assert.Equal(held.IdentityOf("a.txt"), into.IdentityOf("b.txt"));
        Assert.NotEqual(held.IdentityOf("a.txt"), held.IdentityOf("d"));
        Assert.Equal("first and more", File.ReadAllText(temp.Combine("into", "b.txt")));
        Assert.Null(held.IdentityOf("absent"));
        Assert.Equal(
            $"'{temp.Combine("d")}' is a directory, which is never hard-linked",
            Assert.Throws<IOException>(() => held.Link("d", into, "e")).Message);
        Assert.Throws<FileNotFoundException>(() => held.Link("absent", into, "f"));
        Assert.Equal(["b.txt"], Directory.GetFileSystemEntries(temp.Combine("into")).Select(Path.GetFileName).ToArray());
    }

    /// <summary>
    /// On Windows an anchor this process may pass through but not list - the root a walk begins at among them, which can be a
    /// share's - is held as every step of a walk is, by the weakest open that holds it: what is in it is reached by its name,
    /// as the system passes it, and the listing it is denied is still refused.
    /// </summary>
    [Fact]
    public void OnWindows_AnAnchorThisProcessMayPassButNotList_IsHeld_AndWhatIsInItReached()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows opens an anchor asking to list it before it passes it; a walk on Linux and macOS begins at the root, which every account lists.");

        using var temp = new TempDirectory();
        var anchor = temp.Combine("unlisted");

        temp.WriteFile(Path.Combine("unlisted", "f.txt"), "f");

        using var unlisted = TestLinks.Unlisted(anchor);

        Assert.SkipWhen(unlisted is null, "This account lists a directory it is denied the listing of.");

        using var held = HeldDirectory.Hold(HeldDirectory.SystemNative, anchor, anchor, make: false);
        using var read = new StreamReader(held.OpenRead("f.txt"));

        Assert.Equal("f", read.ReadToEnd());
        Assert.Throws<UnauthorizedAccessException>(() => held.Entries());
    }

    /// <summary>
    /// A name the system gives a directory held is taken only once it is walked by name to that very directory: one that
    /// names another - here one beside it - or only the last names of its path, as macOS gives for a path deeper than it
    /// keeps, is refused, naming why; the true one is taken.
    /// </summary>
    [Fact]
    public void TheNameTheSystemGives_IsTakenOnlyWhereItLeadsToWhatWasNamed()
    {
        using var temp = new TempDirectory();
        var top = new HarnessFactory().FileSystem.ResolveLinks(temp.Path);
        var named = Directory.CreateDirectory(Path.Join(top, "a", "held")).FullName;
        var other = Directory.CreateDirectory(Path.Join(top, "other")).FullName;
        var tail = Path.Join("a", "held");

        foreach (var (told, why) in new[] { (other, "another is there"), (tail, "it is no whole path") })
        {
            using var held = HeldDirectory.Hold(new Telling(told), named, named, make: false);

            Assert.Equal($"'{told}', the name the system gives, is not taken: {why}.", Assert.Throws<IOException>(held.FinalPath).Message);
        }

        using (var held = HeldDirectory.Hold(new Telling(named), named, named, make: false))
        {
            Assert.Equal(named, held.FinalPath());
        }
    }

    /// <summary>
    /// A name the system gives that cannot be walked back by name - the root on its way will not open - is refused, naming
    /// why in the system's own words; the message ends with exactly one full stop, as every message ending with another's
    /// words ends (<see cref="Core.Output.ReportText.Sentence"/>), however those words end.
    /// </summary>
    [Fact]
    public void TheNameTheSystemGives_ThatCannotBeWalkedBack_IsRefusedInTheSystemsWords_EndingWithOneStop()
    {
        using var temp = new TempDirectory();
        var top = new HarnessFactory().FileSystem.ResolveLinks(temp.Path);
        var named = Directory.CreateDirectory(Path.Join(top, "a", "held")).FullName;
        var root = Path.TrimEndingDirectorySeparator(Path.GetPathRoot(top)!);

        using var held = HeldDirectory.Hold(new Unwalkable(named, root), named, named, make: false);

        Assert.Equal(
            $"'{named}', the name the system gives, is not taken: it could not be walked: {Unwalkable.Why}",
            Assert.Throws<IOException>(held.FinalPath).Message);
    }

    /// <summary>
    /// The name the system gives a root held is taken only once it is walked back by name to that very root: one that names
    /// another directory, and one that names nothing, is refused, naming why; the root's own is taken.
    /// </summary>
    [Fact]
    public void ARootsName_IsTakenOnlyWhereItLeadsToTheRootHeld()
    {
        using var temp = new TempDirectory();
        var top = new HarnessFactory().FileSystem.ResolveLinks(temp.Path);
        var root = Path.GetPathRoot(top)!;
        var other = Directory.CreateDirectory(Path.Join(top, "other")).FullName;
        var absent = Path.Join(top, "absent");

        foreach (var (told, why) in new[] { (other, "another is there"), (absent, "nothing there can be told from every other") })
        {
            using var held = HeldDirectory.Hold(new Telling(told), root, root, make: false);

            Assert.Equal($"'{told}', the name the system gives, is not taken: {why}.", Assert.Throws<IOException>(held.FinalPath).Message);
        }

        using (var held = HeldDirectory.Hold(new Telling(root), root, root, make: false))
        {
            Assert.Equal(root, held.FinalPath());
        }
    }

    /// <summary>
    /// A name the system gives through a folder a volume is mounted in - as it names what is on a volume with no letter of
    /// its own - is walked back as the system follows it: the folder followed into the root of the volume it mounts, so the
    /// volume's root, a directory on it and a file in that are each taken by such a name. A link that says anything else is
    /// no such folder, and a name through it is refused: here a junction to a directory on the volume by its number. The
    /// mount is a junction to this test's own volume's root by its number, and the double names what it holds through it,
    /// as the system names what is on a volume mounted in a folder alone.
    /// </summary>
    [Fact]
    public void ANameThroughAFolderAVolumeIsMountedIn_IsWalkedIntoThatVolume_AndThroughNoOtherLink()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows mounts a volume in a folder by a link to its number.");

        using var temp = new TempDirectory();
        var top = new HarnessFactory().FileSystem.ResolveLinks(temp.Path);
        var root = Path.GetPathRoot(top)!;
        var mount = Path.Join(top, "mount");
        var sub = Path.Join(top, "sub");
        var inner = Directory.CreateDirectory(Path.Join(top, "inner")).FullName;
        var through = Path.Join(mount, inner[root.Length..]);
        var volume = TestLinks.OnItsVolume(root);

        File.WriteAllText(Path.Join(inner, "f.txt"), "f");
        TestLinks.Junction(mount, volume);

        try
        {
            TestLinks.Junction(sub, TestLinks.OnItsVolume(inner));

            using (var held = HeldDirectory.Hold(new Telling(mount), volume, volume, make: false))
            {
                Assert.Equal(mount, held.FinalPath());
            }

            using var directory = HeldDirectory.Hold(new Telling(through), inner, inner, make: false);
            var file = directory.IdentityOf("f.txt");

            Assert.Equal(through, directory.FinalPath());
            Assert.Equal(Path.Join(through, "f.txt"), HeldDirectory.Named(HeldDirectory.SystemNative, file, Path.Join(through, "f.txt")));
            Assert.Equal(
                $"'{Path.Join(sub, "f.txt")}', the name the system gives, is not taken: '{sub}' is a link.",
                Assert.Throws<IOException>(() => HeldDirectory.Named(HeldDirectory.SystemNative, file, Path.Join(sub, "f.txt"))).Message);
        }
        finally
        {
            // As what a volume is mounted in, which nothing else removes.
            Directory.Delete(mount);

            if (Directory.Exists(sub))
            {
                Directory.Delete(sub);
            }
        }
    }

    /// <summary>
    /// A write that fails, or is stopped, before its file is in place, whose file begun cannot be removed, says that file
    /// beside why it ended, by the one rule every whole write keeps (TemporaryBeside.TakeBack): a failure as a file failure
    /// in its own words with the file left after them, the failure within as it came (TemporaryLeftException); a stop raised
    /// as the stop it is, carrying what it left - never the file left unsaid, nor said in place of what ended the write. The file written stays as it was. Red where the
    /// file begun is taken back as before, its removal's failure dropped (HeldDirectory.Write).
    /// </summary>
    /// <param name="stops">Whether the write is stopped, or fails.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AWriteEndedBeforeItsFileIsInPlace_WhoseFileBegunCannotBeRemoved_SaysItBesideWhatEndedIt(bool stops)
    {
        using var temp = new TempDirectory();
        var path = temp.WriteFile("record.json", "old");
        using var stop = new CancellationTokenSource();
        using var held = HeldDirectory.Hold(
            new RefusingRemoval(name => name.StartsWith("record.json.tmp-", StringComparison.Ordinal), "the file begun is held"),
            temp.Path,
            temp.Path,
            make: false);

        var full = new IOException("There is not enough space on the disk.");
        var raised = Record.Exception(() => held.Write("record.json", stream =>
        {
            stream.Write("half of the new"u8);
            stop.Cancel();
            throw stops ? new OperationCanceledException(stop.Token) : full;
        }));
        var begun = Assert.Single(Directory.GetFiles(temp.Path, "record.json.tmp-*"));

        if (stops)
        {
            var leaving = Assert.IsType<StoppedLeavingException>(raised);
            Assert.Equal(
                ($"'{begun}', the temporary copy made for '{path}', could not be removed: the file begun is held", stop.Token),
                (leaving.Left, leaving.CancellationToken));
        }
        else
        {
            var failed = Assert.IsType<TemporaryLeftException>(raised);
            Assert.Equal(
                $"There is not enough space on the disk. Then, met beside it: '{begun}', the temporary copy made for '{path}', could not be removed: the file begun is held.",
                failed.Message);
            Assert.Same(full, failed.Ended);
            Assert.Same(full, TemporaryBeside.Ending(failed));
        }

        Assert.Equal("old", File.ReadAllText(path));
    }

    /// <summary>
    /// A write a check of what it wrote refuses - a refusal of the code the write ends with, as a sync's check of a file
    /// carried in pieces is - whose file begun cannot be removed, is that refusal still: its code kept, its words first,
    /// the file begun named after them by the one owner of a second failure beside the first (KnownCauses.BesideFailure),
    /// the file written as it was. Red where what is neither a file failure nor a stop ends the write with its file begun
    /// dropped unsaid (HeldDirectory.Write).
    /// </summary>
    [Fact]
    public void AWriteItsCheckRefuses_WhoseFileBegunCannotBeRemoved_IsTheRefusalStill_TheFileBegunNamedAfterIt()
    {
        using var temp = new TempDirectory();
        var path = temp.WriteFile("record.json", "old");
        using var held = HeldDirectory.Hold(
            new RefusingRemoval(name => name.StartsWith("record.json.tmp-", StringComparison.Ordinal), "the file begun is held"),
            temp.Path,
            temp.Path,
            make: false);

        var raised = Record.Exception(() => held.Write(
            "record.json",
            stream => stream.Write("the new"u8),
            check: _ => throw new HarnessException(HarnessExit.CommandFailed, "'record.json' did not arrive as it was read. Nothing was put in its place.")));
        var begun = Assert.Single(Directory.GetFiles(temp.Path, "record.json.tmp-*"));

        var refused = Assert.IsType<HarnessException>(raised);
        Assert.Equal(
            (HarnessExit.CommandFailed, $"'record.json' did not arrive as it was read. Nothing was put in its place. Then, met beside it: '{begun}', the temporary copy made for '{path}', could not be removed: the file begun is held."),
            (refused.ExitCode, refused.Message));
        Assert.Equal("old", File.ReadAllText(path));
    }

    /// <summary>
    /// A write that ends before its file is in place, whose file begun then cannot be closed - its last bytes flushed to a
    /// file that takes none, as to a full disk - still has that file removed, for the close lets its handle go whatever the
    /// flush met: what ended the write is raised as it came, nothing left beside it, and nothing said of a file that is
    /// gone. Red where a failed close skips the removal and says the file left, in the close's words (HeldDirectory.TakenBack).
    /// </summary>
    [Fact]
    public void AWriteEndedWhoseFileBegunCannotBeClosed_StillHasItRemoved_AndRaisesWhatEndedIt()
    {
        using var temp = new TempDirectory();
        var path = temp.WriteFile("record.json", "old");
        var full = new IOException("There is not enough space on the disk.");
        using var held = HeldDirectory.Hold(new BegunToRead("record.json.tmp-"), temp.Path, temp.Path, make: false);

        var raised = Record.Exception(() => held.Write("record.json", stream =>
        {
            // Kept in the stream's buffer, flushed only as it closes - to a file opened to be read alone.
            stream.Write("half of the new"u8);
            throw full;
        }));

        Assert.Same(full, raised);
        Assert.Empty(Directory.GetFiles(temp.Path, "record.json.tmp-*"));
        Assert.Equal("old", File.ReadAllText(path));
    }

    private static readonly (string Name, PathKind Kind)[] Files = [("a.txt", PathKind.File), ("d", PathKind.Directory), ("l", PathKind.Link)];

    private static readonly (string Name, PathKind Kind)[] FilesWithPipe = [.. Files, ("p", PathKind.File)];

    /// <summary>
    /// On Linux and macOS the listing is the runtime's own - <c>SystemNative_OpenDir</c>, <c>SystemNative_ReadDir</c> and
    /// <c>SystemNative_CloseDir</c>, three exports of <c>libSystem.Native</c> - and gives each entry's name as the bytes the
    /// system spelt it, with the type the listing gives (<c>d_type</c>: 8 a file, 4 a directory, 10 a link, 1 a pipe),
    /// <c>.</c> and <c>..</c> left out; a directory that is not there is refused, never listed as empty. It is by a
    /// descriptor's link under <c>/proc</c> that the held listing reads on Linux, a path as short however deep the directory
    /// is, and a path that no command of the work can swap.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void OnLinuxAndMacOs_ADirectory_IsListedByTheRuntimesOwnExports()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), Why);

        using var temp = new TempDirectory();
        Directory.CreateDirectory(temp.Combine("d"));
        File.WriteAllText(temp.Combine("a.txt"), "a");
        File.WriteAllText(temp.Combine("\u00e9.txt"), "\u00e9");
        File.CreateSymbolicLink(temp.Combine("l"), "d");
        TestLinks.Fifo(temp.Combine("p"));

        Assert.Equal(
            new (string Name, int Type)[] { ("a.txt", 8), ("d", 4), ("l", 10), ("p", 1), ("\u00e9.txt", 8) },
            UnixFiles.Listed(temp.Path).Select(entry => (Name: Encoding.UTF8.GetString(entry.Name), entry.Type)).OrderBy(entry => entry.Name, StringComparer.Ordinal).ToArray());

        Assert.ThrowsAny<IOException>(() => UnixFiles.Listed(temp.Combine("none")));
    }

    /// <summary>
    /// A pipe is refused before anything opens it, by a told name and by one of bytes that are no UTF-8 alike: an open of
    /// one acts on it even where it waits on nothing - the writer it waits for let through - so a witness of each counts no
    /// reader, and each refusal names the pipe.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void APipe_IsRefusedBeforeAnythingOpensIt_ByAToldNameAndByOneOfBytes()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), "Only Linux and macOS keep a pipe under a name in a directory.");

        using var temp = new TempDirectory();
        Directory.CreateDirectory(temp.Combine("into"));
        byte[] name = [.. "p"u8, 0xFF];
        var told = TestLinks.Witnessed(temp.Combine("p"));
        var bytes = TestLinks.Witnessed([.. Encoding.UTF8.GetBytes(temp.Path), (byte)'/', .. name]);
        Exception? byTold, byBytes = null;
        int openedTold, openedBytes = 0;

        try
        {
            using var held = HeldDirectory.Hold(HeldDirectory.SystemNative, temp.Path, temp.Path, make: false);
            using var into = held.Below("into", make: false);
            byTold = Record.Exception(() => held.OpenRead("p").Dispose());

            if (bytes is not null)
            {
                var entry = Assert.Single(held.Entries(), one => one.Bytes is { } spelt && spelt.AsSpan().SequenceEqual(name));
                byBytes = Record.Exception(() => held.CopyAs(entry, into, "copy"));
            }
        }
        finally
        {
            openedTold = told.Release();
            openedBytes = bytes?.Release() ?? 0;
        }

        Assert.Equal((0, 0), (openedTold, openedBytes));
        Assert.Equal($"'{temp.Combine("p")}' is a pipe, which is no file to read", Assert.IsType<IOException>(byTold).Message);
        Assert.SkipWhen(bytes is null, "This file system keeps no name that is no UTF-8, as macOS's keeps none.");
        Assert.EndsWith(" is a pipe, which is no file to read", Assert.IsType<IOException>(byBytes).Message, StringComparison.Ordinal);
        Assert.Empty(Directory.EnumerateFileSystemEntries(temp.Combine("into")));
    }

    /// <summary>
    /// A copy into a held directory whose writing ends - its last bytes flushed to a file that takes none - and whose close,
    /// flushing them again, fails too, raises what ended the writing, as it came: a close after an ending is no end of its
    /// own (TemporaryBeside.Written); the file made is left for the caller to take back. Red where the file made in place is
    /// closed around its writing, its close's failure raised in place of the writing's (HeldDirectory.Made).
    /// </summary>
    [Fact]
    public void ACopyIntoAHeldDirectory_WhoseWritingThenItsCloseFail_RaisesWhatEndedTheWriting()
    {
        using var temp = new TempDirectory();
        temp.WriteFile("a.txt", "copied\n");
        Directory.CreateDirectory(temp.Combine("into"));
        var thread = Environment.CurrentManagedThreadId;
        var thrown = new List<Exception>();
        Exception? raised;

        // Each file failure thrown on this thread, in the order thrown: the writing's, then its close's.
        void Seen(object? sender, System.Runtime.ExceptionServices.FirstChanceExceptionEventArgs thrownOne)
        {
            if (Environment.CurrentManagedThreadId == thread && KnownCauses.FileFailure(thrownOne.Exception) && !thrown.Contains(thrownOne.Exception))
            {
                thrown.Add(thrownOne.Exception);
            }
        }

        using (var held = HeldDirectory.Hold(new MadeUnwritable(), temp.Path, temp.Path, make: false))
        using (var into = held.Below("into", make: false))
        {
            var entry = Assert.Single(held.Entries(), one => string.Equals(one.Name, "a.txt", StringComparison.Ordinal));

            AppDomain.CurrentDomain.FirstChanceException += Seen;

            try
            {
                raised = Record.Exception(() => held.CopyAs(entry, into, "copy"));
            }
            finally
            {
                AppDomain.CurrentDomain.FirstChanceException -= Seen;
            }
        }

        Assert.Equal(2, thrown.Count);
        Assert.Same(thrown[0], raised);
        Assert.True(File.Exists(temp.Combine("into", "copy")));
    }

    /// <summary>
    /// This system's way of acting on held directories, but that each file it makes is handed back open only to be read, as
    /// a disk that takes no more bytes refuses them: every write through it - its last bytes flushed, its close's - fails.
    /// </summary>
    private sealed class MadeUnwritable : PassThroughNative
    {
        public override SafeFileHandle CreateFile(SafeFileHandle parent, string name, string path, bool ownersAlone)
        {
            base.CreateFile(parent, name, path, ownersAlone).Dispose();

            return File.OpenHandle(path, FileMode.Open, FileAccess.Read);
        }
    }

    /// <summary>
    /// One listing of a held directory is read at a time: on Windows and macOS a listing reads from where the handle stands
    /// in the directory, rewound first, which two read at once would read past each other - so each is read with the handle
    /// held to it alone.
    /// </summary>
    [Fact]
    public void AHeldDirectory_IsReadOneListingAtATime()
    {
        using var temp = new TempDirectory();
        temp.WriteFile("a.txt", "a");
        var native = new ListedAlone();

        using (var held = HeldDirectory.Hold(native, temp.Path, temp.Path, make: false))
        {
            Assert.Equal(["a.txt"], held.Entries().Select(entry => entry.Name));
        }

        Assert.Equal([true], native.Alone);
    }

    /// <summary>This system's way of acting on held directories, which says of each listing whether the handle it reads was held to it alone.</summary>
    private sealed class ListedAlone : PassThroughNative
    {
        /// <summary>Of each listing, whether the thread that read it held its handle.</summary>
        public List<bool> Alone { get; } = [];

        public override IReadOnlyList<HeldName> Entries(SafeFileHandle directory, string path)
        {
            Alone.Add(Monitor.IsEntered(directory));
            return base.Entries(directory, path);
        }
    }

    /// <summary>
    /// This system's way of acting on held directories, but that it names whatever it holds <paramref name="told"/>, and will
    /// not open <paramref name="root"/> to anchor a walk, in words of its own that end with a full stop.
    /// </summary>
    /// <param name="told">The name it gives.</param>
    /// <param name="root">The root it will not open.</param>
    private sealed class Unwalkable(string told, string root) : PassThroughNative
    {
        /// <summary>What it raises with, ending with a full stop.</summary>
        public const string Why = "the root gave way.";

        public override string FinalPathOf(SafeFileHandle handle, WalkedPath path) => told;

        public override SafeFileHandle OpenAnchor(string path) => path == root ? throw new IOException(Why) : base.OpenAnchor(path);
    }

    /// <summary>
    /// This system's way of acting on held directories, each file made whose name begins with <paramref name="prefix"/>
    /// handed over opened to be read alone, so a write to it fails as its bytes are flushed.
    /// </summary>
    private sealed class BegunToRead(string prefix) : PassThroughNative
    {
        public override SafeFileHandle CreateFile(SafeFileHandle parent, string name, string path, bool ownersAlone)
        {
            var made = base.CreateFile(parent, name, path, ownersAlone);

            if (!name.StartsWith(prefix, StringComparison.Ordinal))
            {
                return made;
            }

            made.Dispose();
            return base.OpenFile(parent, name, path);
        }
    }
}
