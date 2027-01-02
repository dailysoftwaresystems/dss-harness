using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Processes;
using DssHarness.Core.Repository;
using DssHarness.Core.Testing;

namespace DssHarness.Tests;

/// <summary>
/// What work gives an access list as it makes it is closed to the programs of containers before the tool has anything made in it that work leaves alone
/// (<see cref="HeldDirectory.CloseToContainers"/>): Windows' alone, for elsewhere no isolation goes by an entry's own list.
/// </summary>
public sealed class ContainerListsTests
{
    private const string Windows = "Only Windows lets a container's programs in by an entry's own access list.";

    /// <summary>Every container's programs, as Windows names them all.</summary>
    private const string EveryContainer = "S-1-15-2-1";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// What lets a container's programs write goes from the list of an entry and of all below it - inherited or its own, of every container, of one, or of what
    /// one is given - and what lets them read, and everybody else's, stays; what is made there afterwards has none either. An entry with no list still lets everybody in after, and no container.
    /// </summary>
    [Fact]
    [SupportedOSPlatform("windows")]
    public void WhatLetsAContainerWrite_GoesFromAnEntryAndAllBelowIt_AndNothingElseDoes()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), Windows);
        using var temp = new TempDirectory();
        var files = new HarnessFactory().FileSystem;
        var made = temp.Combine("made");
        Made(made, (EveryContainer, FileSystemRights.FullControl), ("S-1-15-3-1", FileSystemRights.Modify), ("S-1-15-2-2", FileSystemRights.ReadAndExecute), ("S-1-1-0", FileSystemRights.Modify));
        Directory.CreateDirectory(Path.Combine(made, "in", "it"));
        File.WriteAllText(Path.Combine(made, "in", "it", "file"), "text");
        var bare = Path.Combine(made, "in", "bare");
        File.WriteAllText(bare, "no list");
        var none = new FileSecurity();
        none.SetSecurityDescriptorSddlForm("D:NO_ACCESS_CONTROL", AccessControlSections.Access);
        new FileInfo(bare).SetAccessControl(none);
        Assert.Contains(EveryContainer, Writers(Path.Combine(made, "in", "it", "file")));

        UnfollowedFiles.CloseToContainers(files, temp.Path, made, below: true, Token);
        File.WriteAllText(Path.Combine(made, "in", "later"), "text");

        foreach (var each in new[] { made, Path.Combine(made, "in"), Path.Combine(made, "in", "it"), Path.Combine(made, "in", "it", "file"), Path.Combine(made, "in", "later") })
        {
            Assert.Equal(["S-1-1-0", Me()], Writers(each).Order(StringComparer.Ordinal));
        }

        Assert.Equal(["S-1-1-0"], Writers(bare));
        Assert.Contains("S-1-15-2-2", Allowed(made, FileSystemRights.ReadData));

        // One that lets none in is left as it is, inheriting what it did.
        var plain = Directory.CreateDirectory(temp.Combine("plain")).FullName;
        var before = new DirectoryInfo(plain).GetAccessControl().GetSecurityDescriptorSddlForm(AccessControlSections.Access);
        UnfollowedFiles.CloseToContainers(files, temp.Path, plain, below: true, Token);
        Assert.Equal(before, new DirectoryInfo(plain).GetAccessControl().GetSecurityDescriptorSddlForm(AccessControlSections.Access));
        UnfollowedFiles.CloseToContainers(files, temp.Path, temp.Combine("gone", "deeper"), below: true, Token);
    }

    /// <summary>
    /// Who may write an entry and not its access list, as where somebody else owns it, is refused nothing where no container is let in; where one is, the entry cannot be closed, and that is
    /// said, with the list as it was - but to a process Windows lets write every list (its restore right is switched on), which closes it.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [SupportedOSPlatform("windows")]
    public void AnEntryWhoseListThisUserMayNotWrite_IsLeft_AndRefusedWhereAContainerIsLetIn(bool let)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), Windows);
        using var temp = new TempDirectory();
        var files = new HarnessFactory().FileSystem;
        var theirs = temp.Combine("theirs");
        Theirs(theirs, let);
        var before = Listed();

        var refused = Record.Exception(() => UnfollowedFiles.CloseToContainers(files, temp.Path, theirs, below: true, Token));

        if (let && refused is null)
        {
            Assert.DoesNotContain(EveryContainer, Writers(theirs));
            return;
        }

        Assert.Equal(let ? typeof(UnauthorizedAccessException) : null, refused?.GetType());
        Assert.Equal(before, Listed());

        string Listed() => new DirectoryInfo(theirs).GetAccessControl(AccessControlSections.Access).GetSecurityDescriptorSddlForm(AccessControlSections.Access);
    }

    /// <summary>A file system that keeps no access lists, which Windows says in either of two errors, has none to close; any other error is the entry's, told.</summary>
    [Theory]
    [InlineData(1, 0)]
    [InlineData(50, 0)]
    [InlineData(5, 5)]
    [SupportedOSPlatform("windows")]
    public void AListThatCannotBeRead_IsNone_WhereTheFileSystemKeepsNone(int answered, int said)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), Windows);
        using var handle = new Microsoft.Win32.SafeHandles.SafeFileHandle(IntPtr.Zero, ownsHandle: false);

        Assert.Equal((said, (RawSecurityDescriptor?)null), WindowsLists.Kept(handle, _ => (answered, 0)));
    }

    /// <summary>Makes <paramref name="directory"/> as one somebody else owns: this user changes what it holds and removes it, and never writes its list, whose owner has no more by being it.</summary>
    /// <param name="directory">The directory, made.</param>
    /// <param name="let">Whether every container is let in too.</param>
    [SupportedOSPlatform("windows")]
    internal static void Theirs(string directory, bool let)
    {
        var list = new DirectorySecurity();
        list.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);

        // Owner rights, which take the place of what an owner has whatever the list says.
        foreach (var whom in (string[])["S-1-3-4", Me(), .. let ? (string[])[EveryContainer] : []])
        {
            list.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(whom), FileSystemRights.Modify, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        }

        list.CreateDirectory(directory);
    }

    /// <summary>
    /// A repository the tool makes in a directory earlier work made is the tool's: the next work, in a container of its own, writes neither its configuration nor its hooks, whether
    /// git makes it there or beside it, where the tool keeps a record there first. The first work really makes the directory anew inside, with a list that lets every container in.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [SupportedOSPlatform("windows")]
    public async Task OnWindows_ARepositoryMadeWhereWorkMadeTheDirectory_IsWrittenByNoLaterWork_ForReal(bool beside)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), Windows);
        var version = MxcProcessContainerTests.Supported();
        RealIsolation.NeedsADesktop();
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var root = LinkPaths.Resolve(temp.Path);
        // Beside it git makes the repository in the directory above, whose list it takes.
        var above = Directory.CreateDirectory(Path.Combine(root, "vendor")).FullName;
        var submodule = Path.Combine(above, "submodule");
        var anew = beside ? above : submodule;
        var (configuration, hooks) = (Path.Combine(submodule, ".git", "config"), Path.Combine(submodule, ".git", "hooks"));

        var first = await InsideAsync(PowerShell, "-NoProfile", "-Command", MakesAnew(anew));
        Assert.True(first.ExitCode == 0, first.StandardError);
        Directory.CreateDirectory(submodule);
        Assert.Contains(EveryContainer, Writers(submodule));

        if (beside)
        {
            Directory.CreateDirectory(hooks);
            File.WriteAllText(Path.Combine(submodule, ".git", "record"), "the tool's");
        }

        var made = beside
            ? await RepositoryBeside.MakeAsync(harness.GitClient, harness.FileSystem, root, submodule, ["init", "--quiet", "."], fills: true, Token)
            : await harness.GitClient.MakeRepositoryAsync(submodule, ["init", "--quiet"], Token);
        Assert.True(made.Succeeded, made.FailureMessage);
        Directory.CreateDirectory(hooks);
        var before = File.ReadAllText(configuration);

        await InsideAsync(Path.Combine(Environment.SystemDirectory, "cmd.exe"), "/d", "/c", $"echo x>>{configuration} & echo x>{Path.Combine(hooks, "pre-commit")} & echo x>{Path.Combine(root, "open")}");

        Assert.True(File.Exists(Path.Combine(root, "open")), "The next work wrote nothing at all: nothing is shown here.");
        Assert.Equal(before, File.ReadAllText(configuration));
        Assert.False(File.Exists(Path.Combine(hooks, "pre-commit")));

        Task<ProcessResult> InsideAsync(string program, params string[] arguments)
            => RealIsolation.InsideAsync(
                new ProcessIsolation(
                    new MxcProcessContainer(version, (CliRunner.CliProgram, [])),
                    new IsolationProfile(
                        [],
                        [
                            new IsolatedWrite(root, Directory: true, Writable: true),
                            .. File.Exists(configuration)
                                ? new[] { new IsolatedWrite(configuration, Directory: false, Writable: false), new IsolatedWrite(hooks, Directory: true, Writable: false) }
                                : [],
                        ])),
                root,
                program,
                arguments);
    }

    /// <summary>What a test phase's work makes in its results directory is closed as the phase ends, whatever list the work gave it: an older run's results are no later work's to write.</summary>
    [Fact]
    [SupportedOSPlatform("windows")]
    public async Task OnWindows_WhatAPhaseLeftInItsResults_IsWrittenByNoLaterWork_ForReal()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), Windows);
        RealIsolation.NeedsADesktop();
        using var temp = new TempDirectory();
        using var home = RealIsolation.Home();
        var (work, launch) = await RealIsolation.HeldAsync(temp, home);
        var files = launch.Kit.Harness.FileSystem;
        var records = new LegRecords(Path.Combine(launch.Worktree, HarnessLayout.DirectoryName, "runs", "one"), "native");
        var results = TestResults.DirectoryFor(records.RunDirectory, "native", "test");
        TestResults.MakeEmpty(files, records.Directory, results);
        var made = Path.Combine(results, "made");
        using var held = PhaseIsolation.Enter(work, WindowsDouble.Disks());

        using (TestResults.Written(files, records.Directory, results))
        {
            var ran = await PhaseIsolation.RunAsync(
                RealIsolation.Runner(),
                new ProcessRequest { FileName = PowerShell, Arguments = ["-NoProfile", "-Command", MakesAnew(made) + $"; 'red' | Set-Content '{Path.Combine(made, "report.xml")}'"], WorkingDirectory = launch.Worktree, Contained = true, Timeout = TestBound.Hang.Span },
                Token);
            Assert.True(ran.ExitCode == 0, ran.StandardError);
            Assert.Contains(EveryContainer, Writers(made));
        }

        Assert.DoesNotContain(EveryContainer, Writers(made));
        await PhaseIsolation.RunAsync(RealIsolation.Runner(), TestHost.ChildRequest("write-file", Path.Combine(made, "report.xml"), "green") with { WorkingDirectory = launch.Worktree, Contained = true, Timeout = TestBound.Hang.Span }, Token);
        Assert.Equal("red", File.ReadAllText(Path.Combine(made, "report.xml")).Trim());
    }

    /// <summary>Windows' own PowerShell, on every Windows: its runtime makes a directory with the list it is given.</summary>
    private static string PowerShell => Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");

    /// <summary>What makes <paramref name="directory"/> anew with a list that lets its user and every container in, whatever is made below it later too.</summary>
    private static string MakesAnew(string directory)
        => $"$ErrorActionPreference = 'Stop'; if (Test-Path '{directory}') {{ [IO.Directory]::Delete('{directory}') }}; $list = New-Object Security.AccessControl.DirectorySecurity; "
            + $"foreach ($whom in '{EveryContainer}', [Security.Principal.WindowsIdentity]::GetCurrent().User.Value) {{ $list.AddAccessRule((New-Object Security.AccessControl.FileSystemAccessRule -ArgumentList (New-Object Security.Principal.SecurityIdentifier $whom), 'FullControl', 'ContainerInherit,ObjectInherit', 'None', 'Allow')) }}; "
            + $"[void][IO.Directory]::CreateDirectory('{directory}', $list)";

    /// <summary>Makes <paramref name="directory"/> with a list of its own that lets this user do everything, and each of <paramref name="let"/> what it says, there and below.</summary>
    [SupportedOSPlatform("windows")]
    private static void Made(string directory, params (string Whom, FileSystemRights What)[] let)
    {
        var list = new DirectorySecurity();

        foreach (var (whom, what) in let.Append((Me(), FileSystemRights.FullControl)))
        {
            list.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(whom), what, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        }

        list.CreateDirectory(directory);
    }

    [SupportedOSPlatform("windows")]
    private static string Me()
    {
        using var identity = WindowsIdentity.GetCurrent();

        return identity.User!.Value;
    }

    /// <summary>Whom the list of <paramref name="path"/> lets write it.</summary>
    [SupportedOSPlatform("windows")]
    private static IEnumerable<string> Writers(string path) => Allowed(path, FileSystemRights.WriteData);

    [SupportedOSPlatform("windows")]
    private static IEnumerable<string> Allowed(string path, FileSystemRights what)
        => (Directory.Exists(path) ? (FileSystemSecurity)new DirectoryInfo(path).GetAccessControl(AccessControlSections.Access) : new FileInfo(path).GetAccessControl(AccessControlSections.Access))
            .GetAccessRules(includeExplicit: true, includeInherited: true, typeof(SecurityIdentifier))
            .Cast<FileSystemAccessRule>()
            .Where(rule => rule.AccessControlType == AccessControlType.Allow && rule.FileSystemRights.HasFlag(what))
            .Select(rule => rule.IdentityReference.Value)
            .Distinct(StringComparer.Ordinal);
}
