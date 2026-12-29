using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Platform;

namespace DssHarness.Tests;

/// <summary>
/// What a commit or a push that git makes by itself, outside the isolation, may start: only what is told to stand outside
/// what agents write. Whatever is not told is refused, naming the setting and never its value.
/// </summary>
public sealed class GitStartedProgramsTests
{
    private const string Tree = "names a place in the work tree, or in a tree of the agents', or one told only from there";
    private const string Shell = "names a command only a shell completes, so what it starts cannot be told";
    private const string Words = "hands its program words that may lead it to what agents wrote";

    private static readonly string Root = OperatingSystem.IsWindows() ? @"C:\src\app" : "/src/app";
    private static readonly string Slashed = Root.Replace('\\', '/');
    private static readonly string Out = OperatingSystem.IsWindows() ? "C:/tools" : "/opt/tools";

    /// <summary>A commit starts what signs it and nothing else: an odd program for a push, or to sign where nothing is signed, stands in no way.</summary>
    [Theory]
    [InlineData("gpg.program", "tools/sign", false, null)]
    [InlineData("credential.helper", "!python -m x", true, null)]
    [InlineData("filter.x.clean", "python -m nbstripout", true, null)]
    [InlineData("gpg.program", "gpg2", true, null)]
    [InlineData("gpg.program", "{out}/sign", true, null)]
    [InlineData("gpg.program", "tools/sign", true, Tree)]
    [InlineData("gpg.program", "{tree}/tools/sign", true, Tree)]
    [InlineData("gpg.ssh.program", "../other/sign", true, Tree)]
    [InlineData("gpg.ssh.defaultkeycommand", "ssh-add -L", true, null)]
    [InlineData("gpg.ssh.defaultkeycommand", "python -m key", true, Words)]
    [InlineData("gc.recentobjectshook", "bash keep.sh", false, Words)]
    public void ACommit_StartsWhatSignsIt_ToldToBeOutside(string key, string value, bool signs, string? why)
        => Assert.Equal(
            why is null ? null : $"the configuration's {key} {why}",
            Of().NotTold(Answer((key, Placed(value)), ("commit.gpgsign", signs ? "true" : "false")), [], addresses: null));

    /// <summary>A push over https starts what hands it a credential.</summary>
    [Theory]
    [InlineData("credential.helper", "", null)]
    [InlineData("credential.helper", "manager", null)]
    [InlineData("credential.helper", "store --file ~/.keys", null)]
    [InlineData("credential.helper", "store --file ./keys", Tree)]
    [InlineData("credential.https://example.com.helper", "!'{out}/gh cli/gh.exe' auth git-credential", null)]
    [InlineData("credential.helper", "{out}/helper", null)]
    [InlineData("credential.helper", "!{tree}/helper", Tree)]
    [InlineData("credential.helper", "!python -m helper", Words)]
    [InlineData("credential.helper", "!{out}/python helper.py", Words)]
    [InlineData("credential.helper", "!f() { echo password=$SECRET; }; f", Shell)]
    [InlineData("credential.helper", "!X=1 gh auth git-credential", Shell)]
    [InlineData("core.askpass", "tools/ask", Tree)]
    [InlineData("core.sshcommand", "bash x.sh", null)]
    [InlineData("remote.origin.vcs", "foo", Words)]
    public void APushOverHttps_StartsWhatHandsItACredential_ToldToBeOutside(string key, string value, string? why)
        => Assert.Equal(
            why is null ? null : $"the configuration's {key} {why}",
            Of().NotTold(Answer((key, Placed(value))), [], ["https://example.com/r.git"]));

    /// <summary>A push over ssh starts the user's ssh, its options read, and one that may name a command refused.</summary>
    [Theory]
    [InlineData("ssh -i ~/.ssh/id -o IdentitiesOnly=yes -p 22 -T", null)]
    [InlineData("{out}/ssh.exe", null)]
    [InlineData("ssh -i keys/id", Words)]
    [InlineData("ssh -o ProxyCommand=nc", Words)]
    [InlineData("ssh -o 'IdentityFile={tree}/id'", Words)]
    [InlineData("{tree}/ssh", Tree)]
    public void APushOverSsh_StartsTheUsersSsh(string value, string? why)
    {
        Assert.Equal(why is null ? null : $"the configuration's core.sshcommand {why}", Of().NotTold(Answer(("core.sshcommand", Placed(value))), [], ["git@example.com:team/r.git"]));
        Assert.Equal(
            why is null ? null : $"the variable GIT_SSH_COMMAND {why}",
            Of(name => name == "GIT_SSH_COMMAND" ? Placed(value) : null).NotTold(Answer(), [], ["git@example.com:team/r.git"]));
    }

    /// <summary>An address that leads to what agents write, or that a program of its own reaches, is refused, one outside taken.</summary>
    [Theory]
    [InlineData("{out}/store.git", null)]
    [InlineData("./vendor/store.git", "it pushes to a repository that is, or may be, in the work tree or in a tree of the agents', whose hooks agents may have written")]
    [InlineData("{tree}/vendor/store.git", "it pushes to a repository that is, or may be, in the work tree or in a tree of the agents', whose hooks agents may have written")]
    [InlineData("file://{rooted}/vendor/store.git", "it pushes to a repository that is, or may be, in the work tree or in a tree of the agents', whose hooks agents may have written")]
    [InlineData("file://localhost{rooted}/vendor/store.git", "it pushes to a repository that is, or may be, in the work tree or in a tree of the agents', whose hooks agents may have written")]
    [InlineData("file://{rooted}/%76endor/store.git", "it pushes to a repository that is, or may be, in the work tree or in a tree of the agents', whose hooks agents may have written")]
    [InlineData("file://{outrooted}/store.git", null)]
    [InlineData("~/store.git", "it pushes to a repository that is, or may be, in the work tree or in a tree of the agents', whose hooks agents may have written")]
    [InlineData("ext::sh -c x", "it pushes to an address git reaches by 'ext'")]
    [InlineData("git://example.com/r.git", "it pushes to an address git reaches by 'git'")]
    public void APush_GoesOnlyWhereNothingOfTheAgentsAnswers(string address, string? why)
        => Assert.Equal(why, Of().NotTold(Answer(), [], ["https://example.com/r.git", Placed(address)]));

    /// <summary>A push that takes submodules with it runs each by its own settings.</summary>
    [Theory]
    [InlineData("push.recursesubmodules", "on-demand", false)]
    [InlineData("submodule.recurse", "true", false)]
    [InlineData("push.recursesubmodules", "check", true)]
    public void APushThatTakesSubmodules_IsRefused(string key, string value, bool told)
        => Assert.Equal(told ? null : $"the configuration's {key} has it push submodules too, each by its own settings", Of().NotTold(Answer((key, value)), [], ["https://example.com/r.git"]));

    /// <summary>
    /// The settings themselves are read from outside alone: a file of the work tree git reads them from, or may once a condition
    /// holds, is refused, and so is any read by the branch, which the commit's own step may change; the repository's own is not.
    /// </summary>
    [Fact]
    public void WhatGitReadsItsSettingsFrom_IsToldToBeOutside()
    {
        var file = Path.Combine(Root, "tools", "settings");

        Assert.Null(Of().NotTold("file:.git/config\0user.name\nx\0", [Path.GetFullPath(Out + "/settings")], addresses: null));
        Assert.Equal($"git reads its configuration, or may, from '{file}', which agents write", Of().NotTold("file:tools/settings\0user.name\nx\0", [], addresses: null));
        Assert.Equal($"git reads its configuration, or may, from '{file}', which agents write", Of().NotTold(Answer(), [file], addresses: null));
        Assert.Equal(
            "the configuration's includeif.onbranch:dssharness-*.path has it read other settings on another branch",
            Of().NotTold(Answer(("includeif.onbranch:dssharness-*.path", "/etc/other")), [], addresses: null));
    }

    /// <summary>A program found by its name is found on the PATH: a directory of it agents write is refused, where one is started at all.</summary>
    [Fact]
    public void AProgramFoundByItsName_IsFoundWhereNoAgentWrites()
    {
        var bin = Path.Combine(Root, "node_modules", ".bin");
        string? Path_(string name) => name == "PATH" ? string.Join(Path.PathSeparator, Path.GetFullPath(Out), bin) : null;

        Assert.Null(Of(Path_).NotTold(Answer(), [], addresses: null));
        Assert.Equal($"the PATH names '{bin}', which agents write, so a program found by its name may be theirs", Of(Path_).NotTold(Answer(("commit.gpgsign", "true")), [], addresses: null));
        Assert.Equal($"the PATH names '{bin}', which agents write, so a program found by its name may be theirs", Of(Path_).NotTold(Answer(), [], ["https://example.com/r.git"]));
    }

    /// <summary>
    /// A PATH like a real machine's holds directories git finds no program in: one of another account's, which this user may not look
    /// into, one that is not there, one on a drive or a share that does not answer, a name no system takes, one of quotes,
    /// one whose variable was never put in, and one whose own place cannot be told but which holds nothing git looks for. None
    /// ends the push, which starts a helper by its name. One of these that does hold the helper refuses it, and so does one
    /// in the tree, whatever stands before it.
    /// </summary>
    [Fact]
    public void ADirectoryOfThePath_ThatGivesThisUsersGitNoProgram_IsPassedOver()
    {
        var at = Path.GetPathRoot(Path.GetFullPath(Out))!;
        var denied = Path.Combine(at, "accounts", "system", "apps");
        var kept = Path.Combine(at, "store", "shell");
        var gone = Path.Combine(at, "gone", "bin");
        var offline = OperatingSystem.IsWindows() ? @"\\offline\tools" : "/net/offline/tools";
        var round = Path.Combine(at, "round");
        var quoted = Path.Combine(at, "quoted dir");
        var there = new HashSet<string>(PathCase.Comparer) { Path.GetFullPath(Out), kept, quoted };
        string[] path = [Path.GetFullPath(Out), denied, kept, gone, offline, round, $"\"{quoted}\"", "%NotPutIn%" + Path.DirectorySeparatorChar + "bin", " "];

        string PlaceOf(string place, Action<string, string> followed)
            => place == denied || place == kept || place == offline ? throw new UntoldPathException(place, Path.GetDirectoryName(place) ?? place, "is a directory this process may not look up a name in")
                : place == round ? throw new LinkCycleException(place, place)
                : place;

        string? Told(params string[] entries)
            => new GitStartedPrograms(Root, name => name == "PATH" ? string.Join(Path.PathSeparator, entries) : null, Path.Combine(at, "home"), [Root], PlaceOf, there.Contains, Opened, OperatingSystem.IsWindows())
                .NotTold(Answer(("credential.helper", "manager")), [], ["https://example.com/r.git"]);

        Assert.Null(Told(path));

        var bin = Path.Combine(Root, "bin");
        Assert.Equal($"the PATH names '{bin}', which agents write, so a program found by its name may be theirs", Told([.. path, bin]));

        foreach (var untold in new[] { denied, kept })
        {
            var helper = Path.Combine(untold, "git-credential-manager.exe");
            there.Add(helper);
            Assert.Equal($"the PATH names '{untold}', of which it cannot be told where it leads, and 'git-credential-manager.exe' there may be the agents'", Told(path));
            there.Remove(helper);
        }
    }

    /// <summary>
    /// A place outside the tree by its text whose way ends below the tree - a link of the person's own to a directory agents' work
    /// holds shut, or made lead back to itself - is the agents', though nothing opens there now: they may open it again.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AWayThatEndsBelowTheTree_IsTheAgents_ThoughNothingOpensThere(bool shut)
    {
        var tools = Path.GetFullPath(Out);
        var ended = Path.Combine(Root, "tools");
        string PlaceOf(string place, Action<string, string> followed) => !place.StartsWith(tools, StringComparison.Ordinal) ? place
            : throw (shut ? new UntoldPathException(place, ended, "is a directory this process may not look up a name in") : new LinkCycleException(place, ended));
        GitStartedPrograms Of(string? path) => new(Root, name => name == "PATH" ? path : null, Path.GetFullPath("/home"), [Root], PlaceOf, _ => false, Opened, OperatingSystem.IsWindows());

        Assert.Equal($"the PATH names '{tools}', which agents write, so a program found by its name may be theirs", Of(tools).NotTold(Answer(), [], ["https://example.com/r.git"]));
        Assert.Equal($"the configuration's core.askpass {Tree}", Of(null).NotTold(Answer(("core.askpass", Out + "/ask")), [], ["https://example.com/r.git"]));
        Assert.Equal($"git reads its configuration, or may, from '{Path.Combine(tools, "settings")}', which agents write", Of(null).NotTold(Answer(), [Path.Combine(tools, "settings")], addresses: null));
    }

    /// <summary>
    /// A program or a file named by a place this user may not look into is one git does not start or read; one that opens
    /// there all the same, though where it leads cannot be told, is refused.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void APlaceThatCannotBeTold_IsRefusedOnlyWhereSomethingOpensThere(bool opens)
    {
        var place = Path.GetFullPath(Out + "/kept/ask");
        var programs = new GitStartedPrograms(Root, _ => null, Path.GetFullPath("/home"), [Root], (path, _) => path == place ? throw new UntoldPathException(place, place, "is a directory") : path, path => opens && path == place, Opened, OperatingSystem.IsWindows());

        Assert.Equal(opens ? "the configuration's core.askpass names a place of which it cannot be told where it leads" : null, programs.NotTold(Answer(("core.askpass", place.Replace('\\', '/'))), [], ["https://example.com/r.git"]));
        Assert.Equal(opens ? $"git reads its configuration, or may, from '{place}', and where that leads cannot be told" : null, programs.NotTold(Answer(), [place], addresses: null));
    }

    /// <summary>
    /// A link of the person's own that leads into the tree is the agents' wherever it then leads, asked of the real walk: to a
    /// directory there, to a link there that leads out again, to one that leads back to the person's, or to nothing.
    /// </summary>
    [Theory]
    [InlineData("a directory")]
    [InlineData("out again")]
    [InlineData("back")]
    [InlineData("nothing")]
    public void ALinkOfThePersonsIntoTheTree_IsTheAgents_WhereverItThenLeads(string then)
    {
        using var temp = new TempDirectory();
        var files = new PhysicalFileSystem(FilePermissionsFactory.Create());
        var tree = Directory.CreateDirectory(temp.Combine("tree")).FullName;
        var elsewhere = Directory.CreateDirectory(temp.Combine("elsewhere")).FullName;
        var tools = Path.Combine(tree, "tools");
        var bin = temp.Combine("bin");
        TestLinks.DirectoryLink(bin, tools);

        switch (then)
        {
            case "a directory":
                Directory.CreateDirectory(tools);
                break;
            case "out again":
                TestLinks.DirectoryLink(tools, elsewhere);
                break;
            case "back":
                TestLinks.DirectoryLink(tools, bin);
                break;
        }

        string? Told(string path) => new GitStartedPrograms(tree, name => name == "PATH" ? path : null, temp.Combine("home"), [tree], files.ResolveLinks, place => files.FileExists(place) || files.DirectoryExists(place), Opened, OperatingSystem.IsWindows())
            .NotTold(Answer(), [], ["https://example.com/r.git"]);

        Assert.Null(Told(elsewhere));
        Assert.Equal($"the PATH names '{bin}', which agents write, so a program found by its name may be theirs", Told(bin));
    }

    /// <summary>
    /// The PATH this machine has, with the directory of the system account's that many a Windows machine's holds, asked of the real
    /// file system: a push whose helper is found by its name is made by git alone.
    /// </summary>
    [Fact]
    public void ThisMachinesOwnPath_LetsAPushByAHelperGo()
    {
        var files = new PhysicalFileSystem(FilePermissionsFactory.Create());
        using var temp = new TempDirectory();
        var ofTheSystem = OperatingSystem.IsWindows() ? Path.Combine(Environment.SystemDirectory, "config", "systemprofile", "AppData", "Local", "Microsoft", "WindowsApps") : "/root/bin";
        var path = string.Join(Path.PathSeparator, ofTheSystem, Environment.GetEnvironmentVariable("PATH"));
        var programs = new GitStartedPrograms(temp.Path, name => name == "PATH" ? path : null, temp.Combine("home"), [temp.Path], files.ResolveLinks, place => files.FileExists(place) || files.DirectoryExists(place), Opened, OperatingSystem.IsWindows());

        Assert.Null(programs.NotTold(Answer(("credential.helper", "manager")), [], ["https://example.com/r.git"]));
    }

    private static GitStartedPrograms Of(Func<string, string?>? variable = null)
        => new(Root, variable ?? (_ => null), OperatingSystem.IsWindows() ? @"C:\Users\one" : "/home/one", [Root], (path, _) => path, _ => false, Opened, OperatingSystem.IsWindows());

    private static GitPlaced Opened(string address)
    {
        var files = new PhysicalFileSystem(FilePermissionsFactory.Create());

        return GitLocalPlace.Of(address, Root, new GitPlacing(null, _ => null, files.Opened, files.KindOf, files.IsSpecialFile, OperatingSystem.IsWindows()));
    }

    /// <summary>A path as a file address holds it: after a <c>/</c> where it starts with a drive.</summary>
    private static string Rooted(string path) => path.StartsWith('/') ? path : "/" + path;

    private static string Placed(string value) => value.Replace("{rooted}", Rooted(Slashed), StringComparison.Ordinal).Replace("{outrooted}", Rooted(Out), StringComparison.Ordinal).Replace("{tree}", Slashed, StringComparison.Ordinal).Replace("{out}", Out, StringComparison.Ordinal);

    private static string Answer(params (string Key, string Value)[] settings)
        => string.Concat(settings.Select(setting => $"file:.git/config\0{setting.Key}\n{setting.Value}\0"));
}
