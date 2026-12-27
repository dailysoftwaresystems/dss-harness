using System.Runtime.InteropServices;
using NSubstitute;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Projects;
using DssHarness.Core.Repository;

namespace DssHarness.Tests;

/// <summary>
/// Expectations come from <see cref="RuntimeInformation"/>, never from the platform
/// object itself: a test that asks the code under test what to expect cannot fail.
/// </summary>
public sealed class HostPlatformTests
{
    private static readonly PlatformId Running =
        RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? PlatformId.Windows
        : RuntimeInformation.IsOSPlatform(OSPlatform.OSX) ? PlatformId.MacOs
        : PlatformId.Linux;

    [Fact]
    public void Current_IsTheRunningOperatingSystem()
    {
        Assert.Equal(Running, new HostPlatform().Current);
    }

    [Fact]
    public void PlatformKey_IsTheKeyConfigJsonUses()
    {
        var expected = Running switch
        {
            PlatformId.Windows => "windows",
            PlatformId.MacOs => "macos",
            _ => "linux",
        };

        Assert.Equal(expected, new HostPlatform().PlatformKey);
    }

    [Fact]
    public void MaxPathLength_IsSet_OnlyOnWindows()
    {
        Assert.Equal(Running == PlatformId.Windows ? 260 : null, new HostPlatform().MaxPathLength);
    }

    /// <summary>
    /// The machine's comparison of paths is the one rule of whether two paths are one place
    /// (<see cref="PathCase.Compared"/>): letter by letter on Linux alone, in any case on Windows, macOS and any
    /// other system.
    /// </summary>
    [Fact]
    public void PathComparison_IsTheOneRuleOfOnePlace_LetterByLetterOnLinuxAlone()
    {
        var expected = Running == PlatformId.Linux ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;

        Assert.Equal((expected, expected), (new HostPlatform().PathComparison, PathCase.Compared));
    }

    /// <summary>
    /// The account's home is the one the system keeps for the account, as the system's own readers name it beside the
    /// tool: on Windows the profile the registry's profile list records for the account's SID; elsewhere the passwd entry
    /// getent reads on Linux and id -P prints on macOS - never a variable of the process's. The passwd entry of another
    /// account, root's, is read alike, which no variable of this process names.
    /// </summary>
    [Fact]
    public async Task AccountHome_IsTheHomeTheSystemKeepsForTheAccount_NeverAVariablesOwn()
    {
        if (OperatingSystem.IsWindows())
        {
            var account = System.Security.Principal.WindowsIdentity.GetCurrent().User!.Value;
            using var profile = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(Path.Join("SOFTWARE", "Microsoft", "Windows NT", "CurrentVersion", "ProfileList", account));

            Assert.Equal(profile?.GetValue("ProfileImagePath") as string, new HostPlatform().AccountHome, StringComparer.OrdinalIgnoreCase);
            return;
        }

        var own = (await OutputOfAsync("id", "-u")).Trim();

        Assert.Equal(await KeptHomeAsync(own), new HostPlatform().AccountHome);
        Assert.Equal(await KeptHomeAsync("0"), HostPlatform.PasswdHomeOf(0));
    }

    /// <summary>
    /// No variable of a process moves its account's home: a child started with <c>HOME</c>, <c>XDG_CACHE_HOME</c> and the
    /// tool's state variable naming another directory - whose own home is that one - finds the home the passwd database
    /// keeps for the account, as the system's own reader prints it, and the account's isolation directory below it as
    /// this process finds it. A child, never this process's own environment, which every other test shares. On Windows the
    /// account's home is the very call the process's home makes (<see cref="IHostPlatform.AccountHome"/>), so there is
    /// nothing apart to ask.
    /// </summary>
    [Fact]
    public async Task AChildGivenAnotherHome_FindsTheAccountsHomeTheSystemKeeps()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows' account home is the process's home, by one call.");

        using var moved = new TempDirectory();
        var start = TestHost.StartOf(TestHost.ChildRequest(AccountHomeChild));
        start.RedirectStandardOutput = true;
        start.Environment["HOME"] = moved.Path;
        start.Environment["XDG_CACHE_HOME"] = moved.Combine("cache");
        start.Environment[UserState.Variable] = moved.Combine("state");

        using var child = System.Diagnostics.Process.Start(start)!;
        var said = await child.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);
        await child.WaitForExitAsync(TestContext.Current.CancellationToken);

        Assert.Equal(
            (0, $"{await KeptHomeAsync((await OutputOfAsync("id", "-u")).Trim())}\n{UserState.AccountIsolationDirectory(new HostPlatform())}\n{moved.Path}\n"),
            (child.ExitCode, said));
    }

    /// <summary>
    /// A system call the runtime cannot make - its native library, or its entry point, not there - answers no account home,
    /// as the machine's identifier beside it answers the machine's name, at every ask: the isolation alone refuses then,
    /// and no command that only builds the records fails on it. Any other failure is not taken for one.
    /// </summary>
    [Fact]
    public void ASystemCallThatCannotBeMade_AnswersNoAccountHome_AtEveryAsk()
    {
        using var temp = new TempDirectory();
        var unloaded = new HostPlatform(() => throw new DllNotFoundException("libSystem.Native"));
        var unexported = new HostPlatform(() => throw new EntryPointNotFoundException("SystemNative_GetPwUidR"));

        Assert.Equal(
            ((string?)null, (string?)null, (string?)null, (string?)null, (string?)temp.Path),
            (unloaded.AccountHome, unloaded.AccountHome, unexported.AccountHome, unexported.AccountHome, new HostPlatform(() => temp.Path).AccountHome));
        Assert.Equal("broken", Assert.Throws<InvalidOperationException>(() => new HostPlatform(() => throw new InvalidOperationException("broken")).AccountHome).Message);
    }

    /// <summary>The mode of the child <see cref="AccountHomeFromInside"/> runs as.</summary>
    internal const string AccountHomeChild = "account-home";

    /// <summary>
    /// Run as a child: prints the account's home, the account's isolation directory and the process's own home, a line
    /// each, as the machine names them in this process's environment.
    /// </summary>
    /// <param name="output">Where the lines are written.</param>
    internal static int AccountHomeFromInside(TextWriter output)
    {
        var platform = new HostPlatform();
        output.Write($"{platform.AccountHome}\n{UserState.AccountIsolationDirectory(platform)}\n{platform.HomeDirectory}\n");

        return 0;
    }

    /// <summary>
    /// The roaming application data folder the system keeps is the system's own, never APPDATA's: on Windows the one the
    /// account's shell folders record - a child started with APPDATA naming another directory finds that one all the same -
    /// and none off Windows.
    /// </summary>
    [Fact]
    public async Task TheRoamingFolderTheSystemKeeps_IsTheSystemsOwn_NeverTheVariables()
    {
        var platform = new HostPlatform();

        if (!OperatingSystem.IsWindows())
        {
            Assert.Null(platform.RoamingApplicationData);
            return;
        }

        using var folders = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(Path.Join("Software", "Microsoft", "Windows", "CurrentVersion", "Explorer", "User Shell Folders"));
        var recorded = folders?.GetValue("AppData") as string;
        using var moved = new TempDirectory();
        var start = TestHost.StartOf(TestHost.ChildRequest(SystemFolderChild));
        start.RedirectStandardOutput = true;
        start.Environment["APPDATA"] = moved.Path;

        using var child = System.Diagnostics.Process.Start(start)!;
        var said = await child.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);
        await child.WaitForExitAsync(TestContext.Current.CancellationToken);

        Assert.NotNull(recorded);
        Assert.Equal(recorded, platform.RoamingApplicationData, StringComparer.OrdinalIgnoreCase);
        Assert.Equal(0, child.ExitCode);
        Assert.Equal($"{recorded}\n", said, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Where 64-bit Windows keeps a key of the machine's hive in the 32-bit view is told from the key alone: below Software,
    /// in whatever case, below its WOW6432Node; any other key as it is, which both views share.
    /// </summary>
    [Fact]
    public void TheThirtyTwoBitViewsKey_IsTheKeyBelowSoftwaresWow6432Node()
        => Assert.Equal(
            [@"Software\WOW6432Node\GNU\GnuPG", @"SOFTWARE\WOW6432Node\x", @"Software\WOW6432Node", @"System\x", @"Softwares\x"],
            new[] { @"Software\GNU\GnuPG", @"SOFTWARE\x", "Software", @"System\x", @"Softwares\x" }.Select(RegistryViews.ThirtyTwoBitKey));

    /// <summary>
    /// The registry is read through the seam as a program reading its text reads it, on Windows alone: a string as it is in
    /// the view asked - the one 64-bit programs read and the one 32-bit programs read each its own - an expandable string with
    /// the variables it names expanded, and a 32-bit number in its decimal digits; none where the value or its key is not
    /// there, and none at all off Windows.
    /// </summary>
    [Fact]
    public void TheRegistry_IsReadAsAProgramReadingItsTextReadsIt_OnWindowsAlone()
    {
        const string Version = @"SOFTWARE\Microsoft\Windows\CurrentVersion";
        var platform = new HostPlatform();

        if (!OperatingSystem.IsWindows())
        {
            Assert.Null(platform.RegistryValue(RegistryRoot.Machine64, Version, "ProgramFilesDir"));
            return;
        }

        Assert.Equal(WindowsRegistryValue.Of(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles)), platform.RegistryValue(RegistryRoot.Machine64, Version, "ProgramFilesDir"));
        Assert.Equal(WindowsRegistryValue.Of(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86)), platform.RegistryValue(RegistryRoot.Machine32, Version, "ProgramFilesDir"));
        Assert.Equal(
            WindowsRegistryValue.Of(Environment.OSVersion.Version.Major.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            platform.RegistryValue(RegistryRoot.Machine64, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion", "CurrentMajorVersionNumber"));
        var roaming = platform.RegistryValue(RegistryRoot.User, @"Software\Microsoft\Windows\CurrentVersion\Explorer\User Shell Folders", "AppData");
        Assert.Equal(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), roaming?.Text, StringComparer.OrdinalIgnoreCase);
        Assert.Null(platform.RegistryValue(RegistryRoot.Machine64, Version, "NoSuchValueOfDssHarness"));
        Assert.Null(platform.RegistryValue(RegistryRoot.Machine64, @"SOFTWARE\NoSuchKeyOfDssHarness", "ProgramFilesDir"));
    }

    /// <summary>
    /// The system's ANSI code page is Windows' own, by the system's conversions: a text held as the bytes the C runtime and
    /// the registry's ANSI functions hold it as, kept where they read back as the text - ASCII always, a character the code
    /// page lacks never - and bytes read as UTF-8 as Windows reads them for a program naming its files so, a sequence that is
    /// no UTF-8 the replacement character; none off Windows.
    /// </summary>
    [Fact]
    public void TheAnsiCodePage_IsWindowsOwn_HeldAndReadAsUtf8AsTheSystemConverts()
    {
        var platform = new HostPlatform();

        if (!OperatingSystem.IsWindows())
        {
            Assert.Null(platform.AnsiCodePage);
            return;
        }

        using var codePages = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Nls\CodePage");
        var acp = codePages?.GetValue("ACP") as string;
        var codePage = platform.AnsiCodePage!;
        var ascii = codePage.Held(@"C:\x\gnupg");

        Assert.True(ascii.Kept);
        Assert.Equal(@"C:\x\gnupg"u8.ToArray(), ascii.Bytes);
        Assert.Equal(@"C:\x\gnupg", codePage.ReadAsUtf8(ascii.Bytes));
        Assert.Equal("\ufffd\\", codePage.ReadAsUtf8([0xe9, (byte)'\\']));
        Assert.Equal(string.Equals(acp, "65001", StringComparison.Ordinal), codePage.Held("\U0001F600").Kept);

        if (string.Equals(acp, "1252", StringComparison.Ordinal))
        {
            var accented = codePage.Held("\u00e9");
            Assert.True(accented.Kept);
            Assert.Equal([0xe9], accented.Bytes);
            Assert.Equal("\ufffd", codePage.ReadAsUtf8(accented.Bytes));
            Assert.False(codePage.Held("\u0142").Kept);
        }
    }

    /// <summary>The mode of the child <see cref="SystemFolderFromInside"/> runs as.</summary>
    internal const string SystemFolderChild = "system-folder";

    /// <summary>Run as a child: prints the roaming application data folder the system keeps, as the machine names it, on a line.</summary>
    /// <param name="output">Where the line is written.</param>
    internal static int SystemFolderFromInside(TextWriter output)
    {
        output.Write($"{new HostPlatform().RoamingApplicationData}\n");

        return 0;
    }

    /// <summary>
    /// A variable's name is compared as its system compares it: on Windows a name in another letter case is the same
    /// variable, on Linux and macOS another one; a name spelt alike is the same everywhere - and a process's whole
    /// environment made one of the environment type for a system (<see cref="EnvironmentVariables.Of"/>) holds Path and
    /// PATH as one variable on Windows, the later spelling and value kept, and as two on Linux and macOS.
    /// </summary>
    [Fact]
    public void AVariablesName_IsComparedAsItsSystemComparesIt()
    {
        Assert.True(string.Equals("GnuPGHome", "GNUPGHOME", EnvironmentVariables.NamesOn(PlatformId.Windows)));
        Assert.False(string.Equals("GnuPGHome", "GNUPGHOME", EnvironmentVariables.NamesOn(PlatformId.Linux)));
        Assert.False(string.Equals("GnuPGHome", "GNUPGHOME", EnvironmentVariables.NamesOn(PlatformId.MacOs)));
        Assert.All(Enum.GetValues<PlatformId>(), platform => Assert.True(string.Equals("GNUPGHOME", "GNUPGHOME", EnvironmentVariables.NamesOn(platform))));

        KeyValuePair<string, string>[] both = [new("Path", "a"), new("PATH", "b")];

        var linux = EnvironmentVariables.Of(PlatformId.Linux, both);
        var macOs = EnvironmentVariables.Of(PlatformId.MacOs, both);

        Assert.Equal(new KeyValuePair<string, string>("PATH", "b"), Assert.Single(EnvironmentVariables.Of(PlatformId.Windows, both)));
        Assert.Equal((2, "a", "b"), (linux.Count, linux["Path"], linux["PATH"]));
        Assert.Equal((2, "a", "b"), (macOs.Count, macOs["Path"], macOs["PATH"]));
    }

    /// <summary>
    /// A configuration's environment names a variable in any letter case on every system, never as the system names its own,
    /// by its own type (<see cref="EnvironmentVariables"/>): one made empty, or from pairs, finds a name in any case; a value
    /// set over one in another case stands in its place, its spelling with it, as one layer's stands over another's; and a
    /// PATH it sets in any spelling is one the harness does not choose.
    /// </summary>
    [Fact]
    public void AConfiguredEnvironmentsName_IsOneVariableInAnyCase_OnEverySystem()
    {
        var made = new EnvironmentVariables { ["GnuPGHome"] = "a" };

        made.Set("GNUPGHOME", "b");

        Assert.True(EnvironmentVariables.ConfiguredNames.Equals("GnuPGHome", "GNUPGHOME"));
        Assert.Equal(new KeyValuePair<string, string>("GNUPGHOME", "b"), Assert.Single(made));
        Assert.Equal("b", new EnvironmentVariables(made)["gnupghome"]);
        Assert.Equal(new KeyValuePair<string, string>("HOME", "b"), Assert.Single(new EnvironmentVariables([new("Home", "a"), new("HOME", "b")])));
        Assert.Equal(new KeyValuePair<string, string?>("HOME", "b"), Assert.Single(PhaseEnvironment.Layered([new("Home", "a")], [new("HOME", "b")])));
        Assert.True(ProcessRunner.SetsPath(["path"]));
    }

    /// <summary>
    /// A variable's one name, however it is spelt, is of the rule its system compares names by and of no copy of it: where
    /// any case is the same variable, as on Windows, it is in capitals, so two spellings are one name exactly where the
    /// system takes them for one variable; elsewhere each spelling is its own. The process starter keeps no rule of its own.
    /// </summary>
    [Theory]
    [InlineData(PlatformId.Windows, "PROGRAMFILES")]
    [InlineData(PlatformId.Linux, "ProgramFiles")]
    [InlineData(PlatformId.MacOs, "ProgramFiles")]
    public void AVariablesOneName_IsOfTheRuleItsSystemComparesNamesBy(PlatformId platform, string named)
    {
        string[] spellings = ["ProgramFiles", "PROGRAMFILES", "programfiles", "Path"];

        Assert.Equal(named, EnvironmentVariables.NameOn(platform, "ProgramFiles"));
        Assert.All(spellings, first => Assert.All(spellings, second => Assert.Equal(
            string.Equals(first, second, EnvironmentVariables.NamesOn(platform)),
            string.Equals(EnvironmentVariables.NameOn(platform, first), EnvironmentVariables.NameOn(platform, second), StringComparison.Ordinal))));
        Assert.Null(typeof(ProcessRunner).GetMethod(
            "NameOf",
            System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Instance));
        Assert.Contains(
            Prose.Words(
                "that name is in capitals (`EnvironmentVariables.NameOn`, of the rule the system compares names by, "
                + "`EnvironmentVariables.NamesOn`, and no copy of it)"),
            Prose.Words(Prose.Document("docs", "architecture.md")),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// An environment holds its variables itself, and every way to write one is <see cref="EnvironmentVariables.Set"/>'s:
    /// its indexer, its <c>Add</c> - so a collection initializer of either form - and the writes of the dictionary it is read
    /// and written as, each over a variable held under another spelling, leave one variable, spelt as it was written last,
    /// with the value written. It derives from no map whose own writes keep the earlier spelling, it is no dictionary of
    /// objects to be written around the rule, and no other public member of it writes - so the harness's own variable set
    /// over a configured one of another case reaches a program as the harness spells it.
    /// </summary>
    [Fact]
    public void AnEnvironmentsEveryWrite_IsItsSet_TheSpellingWrittenLastKept()
    {
        KeyValuePair<string, string> written = new("DOTNET_CLI_UI_LANGUAGE", "en");

        static EnvironmentVariables Configured() => new([new("dotnet_cli_ui_language", "de")]);

        var indexed = Configured();
        var added = Configured();
        var asDictionary = Configured();
        var addedAsDictionary = Configured();
        var addedAsPair = Configured();

        indexed["DOTNET_CLI_UI_LANGUAGE"] = "en";
        added.Add("DOTNET_CLI_UI_LANGUAGE", "en");
        ((IDictionary<string, string>)asDictionary)["DOTNET_CLI_UI_LANGUAGE"] = "en";
        ((IDictionary<string, string>)addedAsDictionary).Add("DOTNET_CLI_UI_LANGUAGE", "en");
        ((ICollection<KeyValuePair<string, string>>)addedAsPair).Add(written);

        EnvironmentVariables[] environments =
        [
            indexed,
            added,
            asDictionary,
            addedAsDictionary,
            addedAsPair,
            new EnvironmentVariables([new("dotnet_cli_ui_language", "de")]) { ["DOTNET_CLI_UI_LANGUAGE"] = "en" },
            new EnvironmentVariables { { "dotnet_cli_ui_language", "de" }, { "DOTNET_CLI_UI_LANGUAGE", "en" } },
        ];

        Assert.All(environments, environment => Assert.Equal(written, Assert.Single(environment)));
        Assert.Equal(typeof(object), typeof(EnvironmentVariables).BaseType);
        Assert.False(typeof(System.Collections.IDictionary).IsAssignableFrom(typeof(EnvironmentVariables)));
        Assert.Equal(
            ["Add", "ContainsKey", "GetEnumerator", "Holding", "Remove", "Set", "TryGetValue", "get_Count", "get_Item", "get_Keys", "get_Values", "set_Item"],
            typeof(EnvironmentVariables)
                .GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.DeclaredOnly)
                .Select(method => method.Name)
                .Order(StringComparer.Ordinal));
        Assert.Contains(
            Prose.Words("The type holds its variables itself, and every write of one is `Set` - its indexer's, an initializer's, the dictionary's it is read and written as"),
            Prose.Words(Prose.Document("docs", "architecture.md")),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A home the system names is the account's only where it stands: one that is not there - an account made with no home,
    /// or one whose home was removed - or a file in its place, is no home, so nothing is kept below it nor the home made by
    /// the tool; and none named is none.
    /// </summary>
    [Fact]
    public void AHomeTheSystemNames_IsTheAccountsOnlyWhereItStands()
    {
        using var temp = new TempDirectory();
        var file = temp.Combine("file");
        File.WriteAllText(file, "not a home");

        Assert.Equal(
            (temp.Path, (string?)null, (string?)null, (string?)null, (string?)null),
            (HostPlatform.Standing(temp.Path), HostPlatform.Standing(temp.Combine("gone")), HostPlatform.Standing(file), HostPlatform.Standing(string.Empty), HostPlatform.Standing(null)));
        Assert.False(Directory.Exists(temp.Combine("gone")));
    }

    /// <summary>The home the system's passwd database keeps for the account <paramref name="account"/>, as its own reader prints the entry.</summary>
    private static async Task<string> KeptHomeAsync(string account)
        => (OperatingSystem.IsMacOS() ? await OutputOfAsync("id", "-P", account) : await OutputOfAsync("getent", "passwd", account)).Trim().Split(':')[^2];

    /// <summary>What <paramref name="program"/> prints, given <paramref name="arguments"/>, where it ends well.</summary>
    private static async Task<string> OutputOfAsync(string program, params string[] arguments)
    {
        var start = new System.Diagnostics.ProcessStartInfo(program) { RedirectStandardOutput = true, UseShellExecute = false };

        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using var process = System.Diagnostics.Process.Start(start)!;
        var output = await process.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);
        await process.WaitForExitAsync(TestContext.Current.CancellationToken);

        Assert.Equal(0, process.ExitCode);
        return output;
    }
}

public sealed class HarnessLayoutTests
{
    private static readonly string Main = Path.Combine(TestHost.TemporaryRoot, "layout", "repo");

    private static readonly string Worktree = Path.Combine(Main, ".harness-config", "worktrees", "wt");

    /// <summary>
    /// A configured worktrees root written with a backslash is the directory the check of it at load and the floor a tree
    /// never moves read - <c>wt\x</c> is <c>wt/x</c> - as the configuration reads every path it writes, on every system.
    /// Red, on Linux and macOS, where the root was joined as this machine spells a path: a directory literally named
    /// <c>wt\x</c>, which the floor does not name.
    /// </summary>
    [Fact]
    public void AWorktreesRootConfiguredWithABackslash_IsTheOneTheConfigurationReads()
        => Assert.Equal(Path.Combine(Main, "wt", "x"), new HarnessLayout(Main, Main).WorktreesDirectoryUnder(@"wt\x"));

    [Fact]
    public void IsWorktree_IsFalse_ForTheMainCheckout_WithOrWithoutATrailingSeparator()
    {
        var platform = Comparing(StringComparison.Ordinal);

        Assert.False(new HarnessLayout(Main, Main).IsWorktree(platform));
        Assert.False(new HarnessLayout(Main + Path.DirectorySeparatorChar, Main).IsWorktree(platform));
    }

    [Fact]
    public void IsWorktree_IsTrue_ForALinkedWorktree()
    {
        Assert.True(new HarnessLayout(Worktree, Main).IsWorktree(Comparing(StringComparison.Ordinal)));
    }

    [Fact]
    public void IsWorktree_ComparesPathsTheWayThePlatformDoes()
    {
        // On Linux two directories differing only in case are two directories.
        var layout = new HarnessLayout(Main.ToUpperInvariant(), Main);

        Assert.False(layout.IsWorktree(Comparing(StringComparison.OrdinalIgnoreCase)));
        Assert.True(layout.IsWorktree(Comparing(StringComparison.Ordinal)));
    }

    [Fact]
    public void ConfigFile_ResolvesAgainstTheTree_BecauseItIsTrackedByGit()
    {
        var layout = new HarnessLayout(Worktree, Main);

        Assert.Equal(Path.Combine(Worktree, ".harness-config", "config.json"), layout.ConfigFile);
    }

    [Fact]
    public void IgnoredState_AlwaysResolvesAgainstTheMainCheckout()
    {
        // A worktree checks out the tracked parts of .harness-config but never the
        // ignored ones, and two runs of the same leg must contend over one lock.
        var layout = new HarnessLayout(Worktree, Main);
        var mainHarness = Path.Combine(Main, ".harness-config");

        Assert.Equal(mainHarness, layout.MainHarnessDirectory);
        Assert.Equal(Path.Combine(mainHarness, "worktrees"), layout.WorktreesDirectory);
        Assert.Equal(Path.Combine(mainHarness, "sshItems"), layout.SshItemsDirectory);
        Assert.Equal(Path.Combine(mainHarness, "wslDistros"), layout.WslDistrosDirectory);
        Assert.Equal(Path.Combine(mainHarness, "runner", ".env"), layout.RunnerEnvDirectory);
        Assert.Equal(Path.Combine(mainHarness, "runner", ".secrets"), layout.RunnerSecretsDirectory);
        Assert.Equal(Path.Combine(mainHarness, "workflows", ".env"), layout.WorkflowsEnvSlot);
        Assert.Equal(Path.Combine(mainHarness, "lock.json"), layout.LockFile);
    }

    /// <summary>
    /// A run's records belong to the tree that ran it, so a worktree reads what it judged without leaving
    /// its worktree - while the lock two runs contend over stays in the main checkout.
    /// </summary>
    [Fact]
    public void RunRecords_ResolveAgainstTheTreeThatRan_WhileTheLockStaysInTheMainCheckout()
    {
        var worktree = new HarnessLayout(Worktree, Main);
        var main = new HarnessLayout(Main, Main);

        Assert.Equal(Path.Combine(Worktree, ".harness-config", "runs"), worktree.RunsDirectory);
        Assert.Equal(Path.Combine(Worktree, ".harness-config", "runs", "r1"), worktree.RunDirectory("r1"));
        Assert.Equal(Path.Combine(Main, ".harness-config", "runs"), main.RunsDirectory);
        Assert.Equal(Path.Combine(Main, ".harness-config", "lock.json"), worktree.LockFile);
    }

    [Fact]
    public void ActionFiles_ResolveAgainstTheTreeBeingActedOn_BecauseGitTracksThem()
    {
        // The values an action reads are ignored state and belong to the main checkout; the action
        // files themselves are tracked, so a worktree has its own and a runner acts on the tree it
        // was asked about.
        var layout = new HarnessLayout(Worktree, Main);

        Assert.Equal(
            Path.Combine(Worktree, ".harness-config", "runner", "actions"),
            layout.RunnerActionsDirectory);
    }

    [Fact]
    public void WorktreesRoot_FollowsTheConfiguredRoot_BecauseItSpendsPathBudget()
    {
        // The default root spends 22 characters before a worktree's own name. On Windows that
        // difference decides whether any name fits inside the path limit at all.
        var layout = new HarnessLayout(Worktree, Main);

        PathAssert.Same(
            Path.Combine(Main, ".worktrees"),
            layout.WorktreesDirectoryUnder(".worktrees"));
    }

    [Fact]
    public void WorktreePath_LiesInsideTheWorktreesDirectory()
    {
        var layout = new HarnessLayout(Worktree, Main);

        Assert.True(PathContainment.IsStrictlyInside(
            layout.WorktreesDirectory,
            layout.WorktreePath("other"),
            StringComparison.Ordinal));
    }

    private static IHostPlatform Comparing(StringComparison comparison)
    {
        var platform = Substitute.For<IHostPlatform>();
        platform.PathComparison.Returns(comparison);
        return platform;
    }
}

public sealed class ProjectDetectorTests
{
    [Fact]
    public void Detect_FindsNothing_InAnEmptyDirectory()
    {
        using var temp = new TempDirectory();

        Assert.Empty(Detected(temp.Path));
    }

    [Fact]
    public void Detect_FindsNothing_WhenTheDirectoryDoesNotExist()
    {
        using var temp = new TempDirectory();

        Assert.Empty(Detected(temp.Combine("absent")));
    }

    [Fact]
    public void Detect_RecognisesCmake()
    {
        using var temp = new TempDirectory();
        temp.WriteFile("CMakeLists.txt");

        var project = Assert.Single(Detected(temp.Path));

        Assert.Equal("cmake", project.Type);
        Assert.Equal(".", project.Path);
    }

    /// <summary>
    /// A project's file in a root that may be listed and not searched is told by the listing: the look at it fails, and it is
    /// not passed over as one not there. Red where each file is asked for beside the listing.
    /// </summary>
    [Fact]
    public void Detect_AProjectWhoseFileCannotBeLookedAt_IsToldByTheListing()
    {
        using var temp = new TempDirectory();
        var file = temp.WriteFile("CMakeLists.txt");
        var detector = new ProjectDetector(new UnlookedAt(new PhysicalFileSystem(FilePermissionsFactory.Create()), file));

        Assert.Equal("cmake", Assert.Single(detector.Detect(temp.Path, PlatformNames.Linux).Projects).Type);
    }

    /// <summary>
    /// A project's file whose name is in another letter case is that project's where the system its legs run on reads names
    /// so, Windows and macOS, and no project's on Linux, whose build finds no such file: told by the legs' system, never by the
    /// one init runs on.
    /// </summary>
    [Theory]
    [InlineData(PlatformNames.Linux, false)]
    [InlineData(PlatformNames.Windows, true)]
    [InlineData(PlatformNames.MacOs, true)]
    public void Detect_AProjectsFileInAnotherLetterCase_IsItsWhereTheLegsSystemReadsItSo(string os, bool told)
    {
        using var temp = new TempDirectory();
        temp.WriteFile("cmakelists.txt");

        var detected = new ProjectDetector(new PhysicalFileSystem(FilePermissionsFactory.Create())).Detect(temp.Path, os).Projects;

        Assert.Equal(told ? ["cmake"] : Array.Empty<string>(), detected.Select(project => project.Type));
    }

    /// <summary>
    /// A package that takes the Flutter SDK - a dependency of any section from it, or its environment naming the Flutter it
    /// needs - is one <c>flutter test</c> runs; a package of the Dart SDK alone, one that only has a dependency named so, and a
    /// pubspec that cannot be read are not.
    /// </summary>
    [Theory]
    [InlineData("dependencies:\n  flutter:\n    sdk: flutter\n", true)]
    [InlineData("dev_dependencies:\n  flutter_test:\n    sdk: flutter\n", true)]
    [InlineData("environment:\n  sdk: ^3.0.0\n  flutter: '>=3.44.0'\n", true)]
    [InlineData("environment:\n  sdk: ^3.0.0\ndev_dependencies:\n  test: 1.31.1\n", false)]
    [InlineData("dependencies:\n  flutter: ^1.0.0\n", false)]
    [InlineData("dependencies: [\n", false)]
    public void Detect_TellsAPackageThatTakesFlutter(string pubspec, bool flutter)
    {
        using var temp = new TempDirectory();
        temp.WriteFile("pubspec.yaml", $"name: units\n{pubspec}");

        var project = Assert.Single(Detected(temp.Path));

        Assert.Equal(("dart", flutter), (project.Type, project.Flutter));
    }

    [Fact]
    public void Detect_RecognisesDart()
    {
        using var temp = new TempDirectory();
        temp.WriteFile("pubspec.yaml");

        Assert.Equal("dart", Assert.Single(Detected(temp.Path)).Type);
    }

    [Theory]
    [InlineData("App.sln")]
    [InlineData("App.slnx")]
    [InlineData("Tool.csproj")]
    public void Detect_RecognisesDotnet_ByItsSolutionOrProjectFile(string fileName)
    {
        using var temp = new TempDirectory();
        temp.WriteFile(fileName);

        var project = Assert.Single(Detected(temp.Path));

        Assert.Equal("dotnet", project.Type);
        Assert.Equal(fileName, project.Path);
    }

    [Fact]
    public void Detect_PrefersASolution_OverAProjectFile()
    {
        // The solution names the whole build; one project file is only part of it.
        using var temp = new TempDirectory();
        temp.WriteFile("A.csproj");
        temp.WriteFile("Z.sln");

        Assert.Equal("Z.sln", Assert.Single(Detected(temp.Path)).Path);
    }

    [Fact]
    public void Detect_ReportsEveryProjectKind_InPriorityOrder()
    {
        using var temp = new TempDirectory();
        temp.WriteFile("App.sln");
        temp.WriteFile("pubspec.yaml");
        temp.WriteFile("CMakeLists.txt");

        var detected = Detected(temp.Path);

        Assert.Equal(["cmake", "dart", "dotnet"], detected.Select(project => project.Type));
    }

    [Theory]
    [InlineData("""{ "test": { "runner": "Microsoft.Testing.Platform" } }""", true)]
    [InlineData("""{ "test": { "runner": "microsoft.testing.platform" } }""", true)]
    [InlineData("{\n  // the SDK's own\n  \"sdk\": { \"version\": \"10.0.100\", },\n  \"test\": { \"runner\": \"Microsoft.Testing.Platform\" },\n}", true)]
    [InlineData("""{ "test": { "runner": "VSTest" } }""", false)]
    [InlineData("""{ "test": { "runner": 1 } }""", false)]
    [InlineData("""{ "test": "Microsoft.Testing.Platform" }""", false)]
    [InlineData("""{ "sdk": { "version": "10.0.100" } }""", false)]
    [InlineData("""[ "Microsoft.Testing.Platform" ]""", false)]
    [InlineData("""{ "test": { "runner": """, false)]
    [InlineData(null, false)]
    public void Detect_ReadsDotnetsTestPlatform_FromTheRootsGlobalJson(string? globalJson, bool testingPlatform)
    {
        using var temp = new TempDirectory();
        temp.WriteFile("App.slnx");

        if (globalJson is not null)
        {
            temp.WriteFile("global.json", globalJson);
        }

        var detected = Assert.Single(Detected(temp.Path));

        Assert.Equal(("dotnet", "App.slnx", "App.slnx", testingPlatform), (detected.Type, detected.Path, detected.Marker, detected.TestingPlatform));
    }

    /// <summary>
    /// dotnet reads the nearest global.json at the tree's root or above it, and that one alone: one above names the platform
    /// where the root has none, and one at the root that names none leaves it VSTest's. Red where only the root is looked in.
    /// </summary>
    [Theory]
    [InlineData(null, true)]
    [InlineData("{ }", false)]
    public void Detect_ReadsTheNearestGlobalJson_AboveTheRootToo(string? atTheRoot, bool testingPlatform)
    {
        using var temp = new TempDirectory();
        var above = temp.WriteFile("global.json", """{ "test": { "runner": "Microsoft.Testing.Platform" } }""");

        temp.WriteFile("outer/tree/App.slnx");

        if (atTheRoot is not null)
        {
            above = temp.WriteFile("outer/tree/global.json", atTheRoot);
        }

        var detected = Assert.Single(Detected(temp.Combine("outer", "tree")));

        Assert.Equal(testingPlatform, detected.TestingPlatform);
        Assert.Equal(File.ReadAllText(above), File.ReadAllText(detected.TestSettings!));
        Assert.Equal(atTheRoot is null ? 0 : 1, detected.TestSettings!.Split(Path.DirectorySeparatorChar).Count(part => part == "outer"));
    }

    /// <summary>
    /// A .NET project's build outputs are read from its files as written: each C#, F# or Visual Basic project its solution
    /// names - a .slnx's Project elements, a .sln's Project lines - or the project file itself, at its assembly, the
    /// project's AssemblyName else its file's name, in the artifacts layout's directory for it. What only an evaluation could name - a property in either - and what is no
    /// assembly-building project are left out, and a solution that does not read names none.
    /// </summary>
    [Fact]
    public void Detect_ReadsEachAssemblyADotnetBuildLeaves()
    {
        using var temp = new TempDirectory();
        temp.WriteFile("App.slnx", """
            <Solution>
              <Folder Name="/src/">
                <Project Path="src/Core/Core.csproj" />
                <Project Path="src\Cli\Cli.csproj" />
                <Project Path="src/Multi/Multi.fsproj" />
                <Project Path="src/Named/Named.csproj" />
                <Project Path="src/Native/Native.vcxproj" />
                <Project Path="src/Missing/Missing.csproj" />
              </Folder>
              <File Path="README.md" />
            </Solution>
            """);
        temp.WriteFile("Directory.Build.props", "<Project><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>");
        temp.WriteFile(Path.Combine("src", "Core", "Core.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\" />");
        temp.WriteFile(Path.Combine("src", "Cli", "Cli.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><OutputType>Exe</OutputType><AssemblyName>tool</AssemblyName></PropertyGroup></Project>");
        temp.WriteFile(Path.Combine("src", "Multi", "Multi.fsproj"), "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFrameworks>net10.0; NetStandard2.0</TargetFrameworks></PropertyGroup></Project>");
        temp.WriteFile(Path.Combine("src", "Named", "Named.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><AssemblyName>$(Prefix).Named</AssemblyName></PropertyGroup></Project>");
        temp.WriteFile(Path.Combine("src", "Native", "Native.vcxproj"), "<Project />");

        Assert.Equal(
            [
                "bin/Core/{configDir}/Core.dll",
                "bin/Cli/{configDir}/tool.dll",

                // Its frameworks beside the TargetFramework the props set: a build of that one alone, measured so.
                "bin/Multi/{configDir}_net10.0/Multi.dll",
            ],
            Assert.Single(Detected(temp.Path)).BuildOutputs);
    }

    /// <summary>
    /// On Linux and macOS a solution at the tree's root may hold a backslash in its name, a character of it there: the
    /// projects it names are read from where it is, the tree's root, never from a directory its name's backslash would
    /// part off.
    /// </summary>
    [Fact]
    public void ASolutionNamedWithABackslash_NamesItsProjectsFromWhereItIs()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows holds no backslash in a file's name.");

        using var temp = new TempDirectory();
        temp.WriteFile(@"x\y.slnx", "<Solution><Project Path=\"App/App.csproj\" /></Solution>");
        temp.WriteFile(Path.Combine("App", "App.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>");

        var detected = Assert.Single(Detected(temp.Path));

        Assert.Equal(@"x\y.slnx", detected.Marker);
        Assert.Equal(["bin/App/{configDir}/App.dll"], detected.BuildOutputs);
    }

    /// <summary>
    /// A .sln names its projects on its Project lines, each path relative to it; a project file alone is its own build;
    /// the nearest Directory.Build.props is the one read; and wherever TargetFrameworks is set - one framework in it, or one
    /// TargetFramework names beside it - the SDK's pivot names the framework built.
    /// </summary>
    [Fact]
    public void Detect_ReadsTheAssembliesOfASlnAndOfAProjectFileAlone()
    {
        using var sln = new TempDirectory();
        sln.WriteFile("App.sln", "Microsoft Visual Studio Solution File, Format Version 12.00\r\n"
            + "Project(\"{FAE04EC0-301F-11D3-BF4B-00C04F79EFBC}\") = \"Lib\", \"src\\Lib\\Lib.csproj\", \"{11111111-1111-1111-1111-111111111111}\"\r\n"
            + "EndProject\r\n"
            + "Project(\"{2150E333-8FDC-42A3-9474-1A3956D46DE8}\") = \"src\", \"src\", \"{22222222-2222-2222-2222-222222222222}\"\r\n"
            + "EndProject\r\n");
        sln.WriteFile("Directory.Build.props", "<Project><PropertyGroup><TargetFrameworks>net8.0;net10.0</TargetFrameworks></PropertyGroup></Project>");
        sln.WriteFile(Path.Combine("src", "Directory.Build.props"), "<Project><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>");
        sln.WriteFile(Path.Combine("src", "Lib", "Lib.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\" />");

        Assert.Equal(["bin/Lib/{configDir}/Lib.dll"], Assert.Single(Detected(sln.Path)).BuildOutputs);

        using var alone = new TempDirectory();
        alone.WriteFile("Directory.Build.props", "<Project><PropertyGroup><TargetFrameworks>net8.0;net10.0</TargetFrameworks></PropertyGroup></Project>");
        alone.WriteFile("Tool.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>");

        // TargetFrameworks set, beside the project's own TargetFramework: a build of that one, its pivot naming it.
        Assert.Equal(["bin/Tool/{configDir}_net10.0/Tool.dll"], Assert.Single(Detected(alone.Path)).BuildOutputs);

        using var single = new TempDirectory();
        single.WriteFile("One.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFrameworks>net10.0;</TargetFrameworks></PropertyGroup></Project>");

        Assert.Equal(["bin/One/{configDir}_net10.0/One.dll"], Assert.Single(Detected(single.Path)).BuildOutputs);

        using var several = new TempDirectory();
        several.WriteFile("Two.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFrameworks>net10.0; NetStandard2.0</TargetFrameworks></PropertyGroup></Project>");

        Assert.Equal(["bin/Two/{configDir}_net10.0/Two.dll", "bin/Two/{configDir}_netstandard2.0/Two.dll"], Assert.Single(Detected(several.Path)).BuildOutputs);

        using var beside = new TempDirectory();
        beside.WriteFile("Directory.Build.props", "<Project><PropertyGroup><TargetFrameworks>net8.0;net10.0</TargetFrameworks></PropertyGroup></Project>");
        beside.WriteFile("One.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>");

        Assert.Equal(["bin/One/{configDir}_net10.0/One.dll"], Assert.Single(Detected(beside.Path)).BuildOutputs);

        using var unread = new TempDirectory();
        unread.WriteFile("App.slnx", "<Solution><Project Path=");

        Assert.Empty(Assert.Single(Detected(unread.Path)).BuildOutputs);
    }

    /// <summary>
    /// A project whose output only an evaluation could place is left out of what init seeds - a property it reads set
    /// twice, under a condition of its own or its group's, or through another property; an output path, an artifacts pivot
    /// or name, or a runtime of its own; an import or a choice; a .NET Framework program, its .exe alone; or a file that does
    /// not read - and one beside it is still read: a guessed output is a build that never
    /// passes, where one left out is a witness fewer.
    /// </summary>
    [Theory]
    [InlineData("<PropertyGroup><TargetFramework>net10.0</TargetFramework><TargetFramework Condition=\"'$(OS)' == 'Windows_NT'\">net10.0-windows</TargetFramework></PropertyGroup>")]
    [InlineData("<PropertyGroup Condition=\"'$(Configuration)' == 'Release'\"><AssemblyName>Other</AssemblyName></PropertyGroup>")]
    [InlineData("<PropertyGroup><AssemblyName>$(Prefix).App</AssemblyName></PropertyGroup>")]
    [InlineData("<PropertyGroup><RuntimeIdentifier>win-x64</RuntimeIdentifier></PropertyGroup>")]
    [InlineData("<PropertyGroup><OutputPath>out</OutputPath></PropertyGroup>")]
    [InlineData("<PropertyGroup><ArtifactsPivots>mine</ArtifactsPivots></PropertyGroup>")]
    [InlineData("<PropertyGroup><UseArtifactsOutput>false</UseArtifactsOutput></PropertyGroup>")]
    [InlineData("<Import Project=\"shared.props\" />")]
    [InlineData("<Choose><When Condition=\"'$(OS)' == 'Windows_NT'\"><PropertyGroup><AssemblyName>Win</AssemblyName></PropertyGroup></When></Choose>")]
    [InlineData("<PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net48</TargetFramework></PropertyGroup>")]
    [InlineData("<PropertyGroup><Unclosed>")]
    public void Detect_LeavesOutAProjectWhoseOutputOnlyAnEvaluationCouldPlace(string properties)
    {
        using var temp = new TempDirectory();
        temp.WriteFile("App.slnx", "<Solution><Project Path=\"App/App.csproj\" /><Project Path=\"Lib/Lib.csproj\" /></Solution>");
        temp.WriteFile(Path.Combine("App", "App.csproj"), $"<Project Sdk=\"Microsoft.NET.Sdk\">{properties}</Project>");
        temp.WriteFile(Path.Combine("Lib", "Lib.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><UseArtifactsOutput>true</UseArtifactsOutput></PropertyGroup></Project>");

        Assert.Equal(["bin/Lib/{configDir}/Lib.dll"], Assert.Single(Detected(temp.Path)).BuildOutputs);
    }
    /// <summary>
    /// A solution's name only in another letter case is no solution to MSBuild on Linux, which compares a path's letters
    /// exactly (SolutionFile.ComparisonOn): init, whose legs run there, seeds the project beside it - or nothing - and says
    /// the file, never seeding it. On Windows and macOS it is the solution, seeded as one, and nothing is said. Each system
    /// is the one the legs run on, whatever this test runs on.
    /// </summary>
    [Theory]
    [InlineData("linux", "Tool.csproj", "'App.SLN' is a solution's name only in another letter case, and MSBuild on linux, where the legs init seeds run, compares a path's letters exactly: it reads the file as a project's and never builds it; rename it 'App.sln'")]
    [InlineData("windows", "App.SLN", null)]
    [InlineData("macos", "App.SLN", null)]
    public void Detect_ASolutionInAnotherLetterCase_IsSeededOnlyWhereMSBuildTakesItForOne(string os, string seeded, string? said)
    {
        using var temp = new TempDirectory();
        temp.WriteFile("App.SLN");
        temp.WriteFile("Tool.csproj");
        temp.WriteFile("Part.SLNF");

        var detection = CreateDetector().Detect(temp.Path, os);

        Assert.Equal(seeded, Assert.Single(detection.Projects).Path);
        Assert.Equal(said is null ? [] : [said], detection.Misread);
    }

    /// <summary>What the detector finds at <paramref name="root"/> for legs on Linux, having said nothing of a solution's name.</summary>
    private static IReadOnlyList<DetectedProject> Detected(string root)
    {
        var detection = CreateDetector().Detect(root, PlatformNames.Linux);

        Assert.Empty(detection.Misread);

        return detection.Projects;
    }

    private static ProjectDetector CreateDetector()
        => new(new PhysicalFileSystem(FilePermissionsFactory.Create()));
}
