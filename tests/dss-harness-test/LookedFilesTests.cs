using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;
using DssHarness.Core.Runs;

namespace DssHarness.Tests;

/// <summary>The one look at whether a file or a directory is at a path, told apart from a look that failed (<see cref="LookedFiles"/>).</summary>
public sealed class LookedFilesTests
{
    /// <summary>
    /// A link is told by where it leads, by both looks alike: one whose links lead round, or to a name no system takes, is
    /// none there for any process - no file, no directory and no look that failed; one whose end could not be looked at is a
    /// look that failed, kept for its reader to say; and one whose way cannot be told past a place raises that place, never
    /// read as none. Red where the walk's leading nowhere is kept as a look that failed, or where a link's end is never
    /// looked at and the link is taken for one that leads to nothing.
    /// </summary>
    [Fact]
    public void ALink_IsToldByWhereItLeads()
    {
        using var temp = new TempDirectory();
        var link = temp.Combine("link");
        var physical = new HarnessFactory().FileSystem;
        var place = new UntoldPathException(link, temp.Path, "is a directory this process may not look in");

        foreach (var nowhere in new Exception[] { new LinkCycleException(link, link), new NoPathException("no system takes the name.") })
        {
            var leading = new Leading(physical, link, nowhere);

            Assert.False(leading.IsFile(link, out var fileUnlooked));
            Assert.Null(fileUnlooked);
            Assert.False(leading.IsDirectory(link, out var directoryUnlooked));
            Assert.Null(directoryUnlooked);
        }

        var unlooked = new LinkToUnlooked(physical, link);

        Assert.False(unlooked.IsFile(link, out var fileFailure));
        Assert.Equal($"{LinkToUnlooked.Why}.", Assert.IsType<UnauthorizedAccessException>(fileFailure).Message);
        Assert.False(unlooked.IsDirectory(link, out var directoryFailure));
        Assert.Equal($"{LinkToUnlooked.Why}.", Assert.IsType<UnauthorizedAccessException>(directoryFailure).Message);

        var untold = new Leading(physical, link, place);

        Assert.Same(place, Assert.Throws<UntoldPathException>(() => untold.IsFile(link, out _)));
        Assert.Same(place, Assert.Throws<UntoldPathException>(() => untold.IsDirectory(link, out _)));

        Assert.Contains(
            Prose.Words(
                "a link at either is told by where it leads (`IFileSystem.ResolveLinks`) - one whose end could not be looked at is "
                + "a look that failed, one that leads nowhere none there, and one whose way cannot be told past a place raises that place."),
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A link that leads to nothing, or round to itself, is none there - no file, no directory, and no look that failed - on
    /// every system, made for a file or for a directory, though the system's own look says one is there for the link itself:
    /// Linux and macOS a file, Windows the kind the link was made for. One that leads to a file or a directory is that one
    /// there, and a file the person named through such a link is there as well. Red where the system's yes is the answer.
    /// </summary>
    [Fact]
    public void ALinkThatLeadsToNothing_IsNoneThere_WhateverTheSystemSaysOfTheLink()
    {
        using var temp = new TempDirectory();
        var files = new HarnessFactory().FileSystem;
        var file = temp.WriteFile("file.txt", "x");
        var directory = Directory.CreateDirectory(temp.Combine("directory")).FullName;

        TestLinks.OrSkip(() =>
        {
            File.CreateSymbolicLink(temp.Combine("to-file"), file);
            Directory.CreateSymbolicLink(temp.Combine("to-directory"), directory);
            File.CreateSymbolicLink(temp.Combine("file-to-nothing"), temp.Combine("gone"));
            Directory.CreateSymbolicLink(temp.Combine("directory-to-nothing"), temp.Combine("gone"));
            File.CreateSymbolicLink(temp.Combine("file-round"), temp.Combine("file-round"));
            Directory.CreateSymbolicLink(temp.Combine("directory-round"), temp.Combine("directory-round"));
        });

        foreach (var name in new[] { "file-to-nothing", "directory-to-nothing", "file-round", "directory-round" })
        {
            var link = temp.Combine(name);

            Assert.Equal(
                (name, false, (Exception?)null, false, (Exception?)null, false, false, false),
                (name, files.IsFile(link, out var fileUnlooked), fileUnlooked, files.IsDirectory(link, out var directoryUnlooked), directoryUnlooked,
                    files.IsFileOrUnlooked(link), files.IsDirectoryOrUnlooked(link), Named(link) is not null));
        }

        Assert.Equal(
            (true, false, false, true),
            (files.IsFile(temp.Combine("to-file"), out _), files.IsDirectory(temp.Combine("to-file"), out _),
                files.IsFile(temp.Combine("to-directory"), out _), files.IsDirectory(temp.Combine("to-directory"), out _)));
        Assert.Equal("x", Named(temp.Combine("to-file")));
        Assert.Contains(
            Prose.Words(
                "The system's own yes is asked again at a link, since it may be the link's alone - Linux and macOS say a file is at a "
                + "link that leads to nothing, or round, Windows the kind a link was made for wherever it leads - by what an open of it "
                + "reaches (`IFileSystem.OpensNothing`: one `stat` that follows it, on Windows the harness's own walk), never by the "
                + "text it names, so a file whose name has been removed, or a pipe, is there through the link of the descriptor open on "
                + "it - and stands where that cannot be told (`LookedFiles.LeadsToNothing`), so such a link is none there on every system."),
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);

        string? Named(string asked) => files.ReadNamedFile(asked, static (disk, at) => disk.ReadAllText(at), why => why, why => why);
    }

    /// <summary>
    /// The system's yes at a link stands where the walk of the link cannot say otherwise: a place on its way it could not see
    /// past, and an end it could not look at - which whoever uses the path meets. Red where such a link is taken for none.
    /// </summary>
    [Fact]
    public void ALinkTheSystemSaysIsThere_WhoseWalkCannotSay_StaysThere()
    {
        using var temp = new TempDirectory();
        var link = temp.WriteFile("link", "x");
        var physical = new HarnessFactory().FileSystem;

        // Walked as a file system that follows links by the harness's own walk answers it: Windows', and an isolated one's.
        Assert.True(new SaidThere(physical, link, () => throw new UntoldPathException(link, temp.Path, "is a directory this process may not look in")).IsFile(link, out var untold));
        Assert.Null(untold);
        Assert.True(new SaidThere(new LookRaising(physical, temp.Combine("end"), new UnauthorizedAccessException("denied.")), link, () => temp.Combine("end")).IsFile(link, out var unlooked));
        Assert.Null(unlooked);
        Assert.False(new SaidThere(physical, link, () => temp.Combine("end")).IsFile(link, out _));
    }

    /// <summary>
    /// A file whose name has been removed, reached by the link of the descriptor open on it - as a shell hands a program a
    /// here-document on its standard input, and a launcher a temporary file - is there, and read whole as the file a person
    /// named, though the link's text names no path. Red where a link is taken for none by what its text names.
    /// </summary>
    [Fact]
    public void ALinkToAFileWhoseNameIsGone_IsTheFileThere_AndIsRead()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Linux names an open descriptor by a link.");

        using var temp = new TempDirectory();
        var files = new HarnessFactory().FileSystem;
        var path = temp.WriteFile("handed.txt", "what the person wrote");

        using var open = File.OpenHandle(path);
        File.Delete(path);

        var named = $"/proc/self/fd/{open.DangerousGetHandle()}";

        Assert.Equal((PathKind.Link, PathKind.None), (files.KindOf(named), files.KindOf(files.ResolveLinks(named))));
        Assert.True(files.IsFile(named, out var unlooked));
        Assert.Null(unlooked);
        Assert.Equal("what the person wrote", files.ReadNamedFile(named, (reading, at) => reading.ReadAllText(at), why => why, why => why));
    }

    /// <summary>
    /// A link of the system's own that names what is at no path - a pipe an open descriptor is on, as a process substitution
    /// hands a program - is the file there it is, so a reader that names it is told it is a pipe, never that nothing is
    /// there. Red where a link whose end is at no path is taken for none.
    /// </summary>
    [Fact]
    public void ALinkToAPipeOfThisProcess_IsTheFileThere()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Linux names an open descriptor by a link.");

        using var pipe = new System.IO.Pipes.AnonymousPipeServerStream(System.IO.Pipes.PipeDirection.In);
        var named = $"/proc/self/fd/{pipe.SafePipeHandle.DangerousGetHandle()}";

        var files = new HarnessFactory().FileSystem;

        Assert.True(files.IsFile(named, out var unlooked));
        Assert.Null(unlooked);
        Assert.Equal($"'{named}' is a pipe, which is no file to read", Assert.Throws<IOException>(() => files.OpenRead(named)).Message);
    }

    /// <summary>
    /// A reader that lists a directory it was told of lists it where the look at it failed, so the listing raises what kept
    /// it - never taking a directory that may be there for one that holds nothing - and answers none only where the file
    /// system looked and found none: a leg's logs, and a build directory's asides beside it. Red where a reader asks
    /// whether the directory exists alone, which answers false for a look that failed.
    /// </summary>
    [Fact]
    public void AReaderOfADirectoryItWasToldOf_ListsItWhereTheLookFailed_NeverTakingItForNone()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var records = new LegRecords(temp.Path, "linux");
        var build = temp.Combine("repo", "build", "x86_64-gcc-debug");
        var parent = Path.GetDirectoryName(build)!;
        var runLock = new RunLock(harness.FileSystem, harness.Output, harness.Identity, harness.HostCopyRecord);
        var blind = new BuildDirectoryRemoval(runLock, new UnlookedAt(harness.FileSystem, parent));

        Assert.Equal($"{UnlookedAt.Why}.", Assert.Throws<UnauthorizedAccessException>(() => records.Logs(new UnlookedAt(harness.FileSystem, records.Directory))).Message);
        Assert.Equal($"{UnlookedAt.Why}.", Assert.Throws<UnauthorizedAccessException>(() => blind.LeftAside(build)).Message);

        // Where it looked and found none, none.
        Assert.Empty(records.Logs(harness.FileSystem));
        Assert.Empty(new BuildDirectoryRemoval(runLock, harness.FileSystem).LeftAside(build));
        Assert.Equal((true, false), (harness.FileSystem.IsDirectoryOrUnlooked(temp.Path), harness.FileSystem.IsDirectoryOrUnlooked(temp.Combine("gone"))));
    }

    /// <summary>
    /// A directory whose look failed for what says the path is the asker's to put right - a name longer than the system
    /// holds, a name no system takes, links that lead round - is none to list, for any process alike, as one the file system
    /// looked at and found none: never listed so that its listing raises the refusal as a file failure the harness met. A
    /// look that failed for anything else is listed. Red where every look that failed is listed.
    /// </summary>
    [Fact]
    public void ADirectoryWhoseLookSaysThePathIsTheAskers_IsNoneToList()
    {
        using var temp = new TempDirectory();
        var physical = new HarnessFactory().FileSystem;
        var asked = temp.Combine("asked");

        foreach (var refused in new Exception[] { new PathTooLongException("the name is longer than this system holds."), new NoPathException("no system takes the name."), new LinkCycleException(asked, asked) })
        {
            Assert.False(new LookRaising(physical, asked, refused).IsDirectoryOrUnlooked(asked), refused.GetType().Name);
        }

        Assert.True(new UnlookedAt(physical, asked).IsDirectoryOrUnlooked(asked));
        Assert.Contains(
            Prose.Words(
                "or where the look's failure says the path is the asker's to put right - a name the system takes no file by, a "
                + "link that leads round (`KnownCauses.TheAskersPath`, the one rule `KnownCauses.Unwalked` answers by), at which no "
                + "directory is for any process"),
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A reader that reads, copies, moves or removes a file it was told of uses it where the look at it failed, so the use
    /// raises what kept it, and answers none only where the file system looked and found none or the look's failure says the
    /// path is the asker's (<see cref="LookedFiles.IsFileOrUnlooked"/>): the one rule of every such reader, as
    /// <see cref="LookedFiles.IsDirectoryOrUnlooked"/> is of a directory's. Red where a failed look is taken for no file.
    /// </summary>
    [Fact]
    public void AReaderOfAFileItWasToldOf_UsesItWhereTheLookFailed_NeverTakingItForNone()
    {
        using var temp = new TempDirectory();
        var physical = new HarnessFactory().FileSystem;
        var file = temp.WriteFile("there.txt", "x");
        var asked = temp.Combine("asked");

        Assert.Equal(
            (true, false, true, false, false),
            (physical.IsFileOrUnlooked(file), physical.IsFileOrUnlooked(asked), new UnlookedAt(physical, asked).IsFileOrUnlooked(asked),
                new LookRaising(physical, asked, new PathTooLongException("the name is longer than this system holds.")).IsFileOrUnlooked(asked),
                physical.IsFileOrUnlooked(temp.Path)));
        Assert.Contains(
            Prose.Words("Every reader that reads, lists, moves or removes a place it was told of, or looks in it, uses it where the look at it failed, so the use raises what kept it (`LookedFiles.IsDirectoryOrUnlooked`, `LookedFiles.IsFileOrUnlooked`)"),
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// Links that lead round met on a path's way, as the system answers them - ELOOP on Linux and macOS,
    /// ERROR_CANT_RESOLVE_FILENAME on Windows - are none there for a reader that asks directly whether a file or a directory
    /// is there, as links that lead round at the path's own end are: one rule wherever on the path the loop is, no look that
    /// failed handed on for a reader to end 16. Red where a loop on the way is handed on as a look that failed.
    /// </summary>
    [Fact]
    public void LinksThatLeadRoundOnAPathsWay_AreNoneThere_AsAtItsEnd()
    {
        using var temp = new TempDirectory();
        var asked = temp.Combine("round", "asked");
        var loop = OperatingSystem.IsWindows()
            ? new IOException("The name of the file cannot be resolved by the system.", WindowsHolds.HResultOf(1921))
            : new IOException("Too many levels of symbolic links", UnixErrors.Loop);
        var files = new LookRaising(new HarnessFactory().FileSystem, asked, loop);

        Assert.Equal(
            (false, (Exception?)null, false, (Exception?)null, false),
            (files.IsDirectory(asked, out var directory), directory, files.IsFile(asked, out var file), file, files.IsDirectoryOrUnlooked(asked)));
    }

    /// <summary>
    /// A file a person named through a link on its way that leads to itself is a look that failed, the command line's to put
    /// right (10), in the harness's own walk's words on every system (<see cref="LookedFiles.KindOfNamed"/>): Windows answers
    /// the system's look through such a link as no file there, which alone would say the file is not there, and Linux and
    /// macOS answer in their own word, ELOOP. A link at the path itself is still a link, told by where it leads: none there.
    /// Red where the named look is the system's alone.
    /// </summary>
    [Fact]
    public void AFileNamedThroughALinkThatLeadsRound_IsTheCommandLinesInTheWalksWords()
    {
        using var temp = new TempDirectory();
        var physical = new HarnessFactory().FileSystem;
        var round = temp.Combine("round");
        TestLinks.OrSkip(() => Directory.CreateSymbolicLink(round, round));
        var named = Path.Combine(round, "prompt.md");
        var walked = Assert.Throws<LinkCycleException>(() => physical.ResolveLinks(named));

        string? Read(string asked)
            => physical.ReadNamedFile(asked, static (files, at) => files.ReadAllText(at), why => $"'{asked}' could not be looked at: {why}", why => $"'{asked}' could not be read: {why}");

        var raised = Assert.Throws<HarnessException>(() => Read(named));

        Assert.Equal((HarnessExit.UsageError, $"'{named}' could not be looked at: {ReportText.Sentence(walked.Message)}"), (raised.ExitCode, raised.Message));
        Assert.IsType<LinkCycleException>(raised.InnerException);
        Assert.Equal(PathKind.Link, physical.KindOfNamed(round));
        Assert.Null(Read(round));
        Assert.Contains(
            Prose.Words(
                "links that lead round on its way told by the harness's own walk of them on every system, never by the system's "
                + $"answer alone, which on Windows is no file there - `{nameof(LookedFiles)}.{nameof(LookedFiles.KindOfNamed)}`, the look `--output-logs` takes too"),
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
        Assert.Contains(
            Prose.Words("a link on its way that leads round, found by the harness's own walk of the links on every system - is a usage error (10)"),
            Prose.Document("README.md"),
            StringComparison.Ordinal);
    }

    /// <summary>The real file system, save that the file at <paramref name="link"/> is a link the system says is there, leading where <paramref name="leads"/> says.</summary>
    private sealed class SaidThere(IFileSystem inner, string link, Func<string> leads) : PassThroughFileSystem(inner)
    {
        public override PathKind KindOf(string path) => At(path) ? PathKind.Link : base.KindOf(path);

        public override string ResolveLinks(string path) => At(path) ? leads() : base.ResolveLinks(path);

        public override bool OpensNothing(string path) => PathContainment.EndsAtNothing(this, path);

        private bool At(string path) => string.Equals(path, link, StringComparison.Ordinal);
    }

    /// <summary>
    /// The real file system, save that <paramref name="link"/> is a link - neither a file nor a directory said there -
    /// whose walk raises <paramref name="raised"/>.
    /// </summary>
    private sealed class Leading(IFileSystem inner, string link, Exception raised) : PassThroughFileSystem(inner)
    {
        public override bool FileExists(string path) => !At(path) && base.FileExists(path);

        public override bool DirectoryExists(string path) => !At(path) && base.DirectoryExists(path);

        public override PathKind KindOf(string path) => At(path) ? PathKind.Link : base.KindOf(path);

        public override string ResolveLinks(string path) => At(path) ? throw raised : base.ResolveLinks(path);

        private bool At(string path) => string.Equals(path, link, StringComparison.Ordinal);
    }
}
