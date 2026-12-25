using DssHarness.Core.Agents.Policy;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;

namespace DssHarness.Tests;

/// <summary>The long name a Windows short name of a program stands for, by its one owner (<see cref="ProgramFiles"/>).</summary>
public sealed class ProgramFilesTests
{
    /// <summary>
    /// A program file whose path leads past a place the walk could not see past is raised, naming the place, and a command
    /// it ends is refused (13) - never read as a word that names no long name, which leaves the short name as it is spelt.
    /// </summary>
    [Fact]
    public void AProgramFileUntoldPastAPlace_IsRaisedNamingIt_NeverReadAsNoLongName()
    {
        using var bin = new TempDirectory();
        bin.WriteFile("DOTNET~1.exe");
        var files = new UntoldOn(new PhysicalFileSystem(FilePermissionsFactory.Create()), nameof(IFileSystem.IsLink), bin.Path, below: true);

        var raised = Assert.Throws<UntoldPathException>(() => ProgramFiles.LongName("DOTNET~1", bin.Path, files, bin.Path, windows: true));
        var meaning = KnownCauses.Meaning(raised);

        Assert.Same(Assert.Single(files.Raised), raised);
        Assert.Equal(files.Place, raised.Place);
        Assert.Equal((HarnessExit.Refused, false), (meaning.ExitCode, meaning.Defect));
    }

    /// <summary>
    /// A program found by its name on a PATH entry that is no whole path is read from where its command starts, as the
    /// runner's walk reads that entry for a child it starts there - never from where this process stands. Red where the
    /// entry is read from this process's directory, or passed by (ProgramFiles.FileOf).
    /// </summary>
    [Fact]
    public void AProgramOnAPathEntryThatIsNoWholePath_IsReadFromWhereItsCommandStarts()
    {
        using var start = new TempDirectory();
        start.WriteFile(Path.Combine("bin", "dh-long-name-tool.exe"));
        var files = new PhysicalFileSystem(FilePermissionsFactory.Create());

        Assert.Equal("dh-long-name-tool.exe", ProgramFiles.LongName("dh-long-name-tool", start.Path, files, "bin", windows: true));
    }

    /// <summary>
    /// A program named by its path is the file the runner starts by it (ProcessRunner.ProgramAtPath, the one reading of
    /// Windows' .exe): a name with no extension is that name with .exe - never a file of the name alone, which the runner
    /// never starts - and a name's trailing dot is read as Windows reaches a file by it. Red where the path is read as a
    /// file of its own besides, or its name as written (ProgramFiles.FileOf).
    /// </summary>
    [Fact]
    public void AProgramNamedByItsPath_IsTheFileTheRunnerStartsByIt()
    {
        using var start = new TempDirectory();
        start.WriteFile(Path.Combine("tools", "DH-LONG~1"));
        start.WriteFile(Path.Combine("tools", "DH-LONG~2.exe"));
        var files = new PhysicalFileSystem(FilePermissionsFactory.Create());

        Assert.Equal<(string?, string?)>(
            (null, Path.Combine("tools", "DH-LONG~2.exe")),
            (ProgramFiles.LongName(Path.Combine("tools", "DH-LONG~1"), start.Path, files, null, windows: true),
                ProgramFiles.LongName(Path.Combine("tools", "DH-LONG~2."), start.Path, files, null, windows: true)));
    }
}
