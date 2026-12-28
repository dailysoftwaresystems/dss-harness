using System.Reflection;
using System.Runtime.CompilerServices;
using DssHarness.Core.Agents;
using DssHarness.Core.Agents.Isolation;
using DssHarness.Core.Agents.Policy;
using DssHarness.Core.Configuration;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Platform;
using DssHarness.Core.Repository;
using DssHarness.Core.Runs;
using Xunit;

namespace DssHarness.Tests;

/// <summary>
/// The agents' policy over their file and web tools: everything allowed except the places no agent reaches
/// and the restrictions, each refusal by its own sentence with its rule and where the rule stands, and
/// nothing allowed where the tool cannot decide.
/// </summary>
public sealed partial class AgentPolicyTests
{
    [Fact]
    public void EverythingIsAllowedWhereNothingRefusesIt()
    {
        using var ground = Ground();
        var policy = ground.Policy();

        Assert.Equal(AgentPolicyAnswer.Allow, policy.Read("src/a.cs"));
        Assert.Equal(AgentPolicyAnswer.Allow, policy.Write("src/a.cs"));
    }

    [Fact]
    public void NoFileToolReadsOrWritesACredentialSlot()
    {
        using var ground = Ground();
        var policy = ground.Policy();

        var read = Assert.IsType<AgentPolicyAnswer.Denied>(policy.Read(Path.Combine(ground.Slot, "keys.env")));
        var written = Assert.IsType<AgentPolicyAnswer.Denied>(policy.Write(Path.Combine(ground.Slot, "planted.env")));

        Assert.Equal("the credential slots", read.Rule);
        Assert.Contains("is a credential slot of this tool: no file tool of an agent reads or writes one", read.Reason, StringComparison.Ordinal);
        Assert.Contains("is a credential slot of this tool", written.Reason, StringComparison.Ordinal);
    }

    /// <summary>
    /// The places the user keeps credentials in are refused as the slots are: a file tool's read and write in one.
    /// </summary>
    [Fact]
    public void NoFileToolReadsAPlaceTheUserKeepsCredentialsIn()
    {
        using var ground = Ground();
        using var home = new TempDirectory();
        var credentials = Path.Combine(Directory.CreateDirectory(Path.Combine(home.Path, ".aws")).FullName, "credentials");
        var policy = ground.Policy(credentialPlaces: UserCredentials.Of(new HarnessConfig(), home.Path, new HostPlatform().Current, _ => null, new SystemKept(null)));
        const string Rule = "the user's credentials";

        Assert.Equal(new AgentPolicyAnswer.Denied(Rule, AgentPolicySource.Builtin, $"'{credentials}' lies in a place the user keeps credentials in: no file tool of an agent reads or writes one"), policy.Read(credentials));
        Assert.Equal(new AgentPolicyAnswer.Denied(Rule, AgentPolicySource.Builtin, $"'{credentials}' lies in a place the user keeps credentials in: no file tool of an agent reads or writes one"), policy.Write(credentials));
    }

    /// <summary>
    /// The places the Windows machine's user keeps credentials in, which a WSL distribution reaches through its mounts, are
    /// refused as this user's are, whether or not the isolation can hide them.
    /// </summary>
    [Fact]
    public void NoFileToolReadsAPlaceTheWindowsMachinesUserKeepsCredentialsIn()
    {
        using var ground = Ground();
        using var profile = new TempDirectory();
        var aws = Directory.CreateDirectory(Path.Combine(profile.Path, ".aws")).FullName;
        var credentials = Path.Combine(aws, "credentials");
        var policy = ground.Policy(windowsUser: new WindowsUserGround([new HiddenPlace(aws, Directory: true)], "a mount is not told"));
        var denied = new AgentPolicyAnswer.Denied("the Windows user's credentials", AgentPolicySource.Builtin, $"'{credentials}' lies in a place the Windows machine's user keeps credentials in: no file tool of an agent reads or writes one");

        Assert.Equal((denied, denied), (policy.Read(credentials), policy.Write(credentials)));
        Assert.Equal(AgentPolicyAnswer.Allow, policy.Read(Path.Combine(profile.Path, "sdk", "sdk.h")));
    }

    /// <summary>
    /// A place of the Windows machine's user whose way cannot be followed - a link this process may not read, a cycle - is
    /// refused by its own spelling, and every other as before: no agent is kept from starting for it. Red where one was.
    /// </summary>
    [Fact]
    public void APlaceOfTheWindowsMachinesUserThatCannotBeFollowed_IsRefusedAsSpelt_AndKeepsNoAgentFromStarting()
    {
        using var ground = Ground();
        using var profile = new TempDirectory();
        var (aws, ssh) = (Path.Combine(profile.Path, ".aws"), Path.Combine(profile.Path, ".ssh"));
        var policy = ground.Policy(
            files: inner => new Unfollowed(inner, aws),
            windowsUser: new WindowsUserGround([new HiddenPlace(aws, Directory: true), new HiddenPlace(ssh, Directory: true)], null));

        Assert.All([aws, Path.Combine(ssh, "id")], file => Assert.IsType<AgentPolicyAnswer.Denied>(policy.Read(file)));
        Assert.Equal(AgentPolicyAnswer.Allow, policy.Read(Path.Combine(profile.Path, "sdk")));
    }

    /// <summary>This machine's files, where what is at <paramref name="place"/> cannot be followed.</summary>
    private sealed class Unfollowed(IFileSystem inner, string place) : PassThroughFileSystem(inner)
    {
        public override string ResolveLinks(string path) => path == place && !_asked ? throw Once() : base.ResolveLinks(path);

        private bool _asked;

        private UnauthorizedAccessException Once()
        {
            _asked = true;

            return new UnauthorizedAccessException("Access to the path is denied.");
        }
    }

    /// <summary>
    /// A place the user keeps credentials in is refused by both names macOS gives what is on its data volume: a path asked
    /// through the volume's own name, as the system may tell it, is refused as the place is. Off Windows, which makes a path
    /// from the root <c>/</c> whole on a drive.
    /// </summary>
    [Fact]
    public void APlaceTheUserKeepsCredentialsIn_IsRefusedByEitherNameOfMacOsDataVolume()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows makes a path from the root / whole on a drive, which no volume's name begins.");

        using var ground = Ground();
        using var home = new TempDirectory();
        var aws = Directory.CreateDirectory(Path.Combine(LinkPaths.Resolve(home.Path), ".aws")).FullName;
        var credentials = "/System/Volumes/Data" + Path.Combine(aws, "credentials");
        var policy = ground.Policy(credentialPlaces: UserCredentials.Of(new HarnessConfig(), home.Path, PlatformId.Linux, _ => null, new SystemKept(null)));

        Assert.Equal(
            new AgentPolicyAnswer.Denied("the user's credentials", AgentPolicySource.Builtin, $"'{credentials}' lies in a place the user keeps credentials in: no file tool of an agent reads or writes one"),
            policy.Read(credentials));
    }

    /// <summary>
    /// Where a place the user keeps credentials in leads is told as each call of a tool begins, once for all the call asks: a link
    /// turned between two calls is refused where it leads by then, and no longer where it led. One that leads round is refused by its
    /// own name and stops nothing else, and so is one that came to hold the agent's own root. Red where it was told as the agent started.
    /// </summary>
    [Fact]
    public void APlaceTheUserKeepsCredentialsIn_IsRefusedWhereItLeads_AsEachCallBegins()
    {
        using var ground = Ground(new HostPlatform().Current);
        using var home = new TempDirectory();
        var (link, first, kept) = (home.Combine("keys"), Directory.CreateDirectory(home.Combine("first")).FullName, Directory.CreateDirectory(Path.Combine(ground.Main, "kept")).FullName);
        var looks = 0;

        TestLinks.DirectoryLink(link, first);

        var policy = ground.Policy(credentialPlaces: [new HiddenPlace(link, Directory: true)], files: inner => new Counted(inner, link, () => looks++));

        string Read(string path)
        {
            using var call = AgentPolicyCall.Begin();

            looks = 0;
            Assert.Equal(policy.Read(path), policy.Read(path));
            Assert.InRange(looks, 1, 3);

            return policy.Read(path).Refusal()?.Rule ?? "read";
        }

        void Turned(string to)
        {
            TestLinks.RemoveDirectoryLink(link);
            TestLinks.DirectoryLink(link, to);
        }

        Assert.Equal(("read", "the user's credentials"), (Read(Path.Combine(kept, "id")), Read(Path.Combine(first, "id"))));

        Turned(kept);
        Assert.Equal(("the user's credentials", "read"), (Read(Path.Combine(kept, "id")), Read(Path.Combine(first, "id"))));

        Turned(ground.Main);
        Assert.Equal(("read", "the user's credentials"), (Read(Path.Combine(kept, "id")), Read(link)));

        Turned(link);
        Assert.Equal(("read", AgentPolicy.UndecidedRule), (Read(Path.Combine(kept, "id")), Read(link)));
    }

    /// <summary>Counts each look at one name, and each link followed from it.</summary>
    private sealed class Counted(IFileSystem inner, string name, Action looked) : PassThroughFileSystem(inner)
    {
        public override PathKind KindOf(string path)
        {
            if (path == name)
            {
                looked();
            }

            return base.KindOf(path);
        }
    }

    /// <summary>
    /// A rule beneath a root, and git's own files beneath a tree, refuse a path by both names macOS gives what is on its data
    /// volume: one asked by the other name than the root's - through the volume's own name, or without it where the root
    /// is named through it - is beneath the root as one asked by the root's own name is, so a read the rule refuses is
    /// never let through for its other name, where a read outside every root is allowed. Off Windows, which makes a path
    /// from the root <c>/</c> whole on a drive.
    /// </summary>
    /// <param name="rootByTheVolume">Whether the root is named through the volume's name, and the path without it.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ARuleBeneathARoot_RefusesAPathByEitherNameOfMacOsDataVolume(bool rootByTheVolume)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows makes a path from the root / whole on a drive, which no volume's name begins.");

        using var ground = Ground();
        var worktree = LinkPaths.Resolve(ground.Worktree);
        var (root, asked) = rootByTheVolume ? ("/System/Volumes/Data" + worktree, worktree) : (worktree, "/System/Volumes/Data" + worktree);
        var secret = Path.Combine(asked, "secrets", "keys.json");
        var config = Path.Combine(asked, ".git", "config");
        var policy = ground.Policy([new("Read(secrets/**)", AgentPolicySource.Agent)], worktree: root);

        Assert.Equal(
            new AgentPolicyAnswer.Denied("Read(secrets/**)", AgentPolicySource.Agent, $"'{secret}' is denied by Read(secrets/**), a restriction of this agent"),
            policy.Read(secret));
        Assert.Equal(
            new AgentPolicyAnswer.Denied(AgentPolicy.GitsOwnRule, AgentPolicySource.Builtin, $"'{config}' is git's own: written by git's verbs and this tool's, never by an agent's file tool, whatever worktreeRules and protectedPaths say"),
            policy.Write(config));
    }

    /// <summary>
    /// A link in a directory this process may pass through and not list - which the system follows all the same - is
    /// followed by the policy as the system follows it: one into a place the user keeps credentials in is refused as that
    /// place is, never let through as it is spelt. On Windows the junction's own attributes are denied this user too.
    /// </summary>
    [Fact]
    public void ALinkInADirectoryThisProcessMayPassAndNotList_IntoTheUsersCredentials_IsRefused()
    {
        using var ground = Ground();
        using var home = new TempDirectory();
        using var temp = new TempDirectory();
        var ssh = Directory.CreateDirectory(Path.Combine(home.Path, ".ssh")).FullName;
        var closed = Directory.CreateDirectory(temp.Combine("closed")).FullName;
        var asked = Path.Combine(closed, "l", "id_rsa");
        var key = Path.Combine(LinkPaths.Resolve(ssh), "id_rsa");
        var policy = ground.Policy(credentialPlaces: UserCredentials.Of(new HarnessConfig(), home.Path, new HostPlatform().Current, _ => null, new SystemKept(null)));

        File.WriteAllText(Path.Combine(ssh, "id_rsa"), "key");
        TestLinks.DirectoryLink(Path.Combine(closed, "l"), ssh);

        using var unlisted = TestLinks.Unlisted(closed, "l");

        Assert.SkipWhen(unlisted is null, "This user lists a directory past its permissions.");
        Assert.Equal("key", File.ReadAllText(asked));
        Assert.Equal(
            new AgentPolicyAnswer.Denied("the user's credentials", AgentPolicySource.Builtin, $"'{key}' lies in a place the user keeps credentials in: no file tool of an agent reads or writes one"),
            policy.Read(asked));
    }

    /// <summary>
    /// A place the user keeps credentials in that no reader can tell - a variable naming it on a device that is no drive and
    /// no share - leaves the policy made, never thrown, and every path a file tool asks about refused in its words, naming
    /// the variable and its remedy, by a rule of its own: none could be told to lie outside it. Windows' policy among them,
    /// which reads a device's prefix and could not resolve such a place.
    /// </summary>
    [Theory]
    [InlineData(PlatformId.Linux)]
    [InlineData(PlatformId.Windows)]
    public void APlaceTheUserKeepsCredentialsInThatNoReaderCanTell_RefusesEveryPath_NamingItsVariable(PlatformId platform)
    {
        Assert.SkipWhen(platform == PlatformId.Windows && !OperatingSystem.IsWindows(), "Only Windows reads a device's prefix as a place it cannot tell.");

        using var ground = Ground(platform);
        const string Why = @"GNUPGHOME names '\\?\Volume{00000000-0000-0000-0000-000000000000}\gnupg', on a device that is no drive and no share, whose place its text cannot tell, so GnuPG's private keys there cannot be hidden";
        const string Remedy = "set GNUPGHOME to a whole path on a drive or a share whose names Windows keeps as they are spelt before this tool starts, or unset it";
        var policy = ground.Policy(credentialPlaces: [new UnplacedPlace(@"\\?\Volume{00000000-0000-0000-0000-000000000000}\gnupg\secring.gpg", Why, Remedy)]);
        var denied = new AgentPolicyAnswer.Denied("a place no reader can tell", AgentPolicySource.Builtin, $"{Why}; {Remedy}");

        Assert.Equal(denied, policy.Read(Path.Combine(ground.Worktree, "README.md")));
        Assert.Equal(denied, policy.Write(Path.Combine(ground.Worktree, "README.md")));
    }

    [Fact]
    public void AWriteOutsideTheWritableRootsIsRefused_NamingThem()
    {
        using var ground = Ground();
        var policy = ground.Policy();

        var denied = Assert.IsType<AgentPolicyAnswer.Denied>(policy.Write(Path.Combine(ground.Main, "README.md")));

        Assert.Equal("the writable roots", denied.Rule);
        Assert.Equal(AgentPolicySource.Builtin, denied.Source);
        Assert.Equal(
            $"'{Path.GetFullPath(Path.Combine(ground.Main, "README.md"))}' is outside the writable roots of this agent: {ground.Worktree}, {ground.WorkDirectory}",
            denied.Reason);
    }

    /// <summary>A file tool writes nothing in a submodule of the worktree, which no fold takes a change of: refused by name, a file beside it written, and every file of it read.</summary>
    [Fact]
    public void AWriteInASubmoduleOfTheWorktreeIsRefused_AndARead_IsNot()
    {
        using var ground = Ground();
        var submodule = Path.Combine(ground.Worktree, "lib");
        var policy = ground.Policy(submodules: [submodule]);
        var inside = Path.Combine(submodule, "src", "one.c");

        var denied = Assert.IsType<AgentPolicyAnswer.Denied>(policy.Write(inside));

        Assert.Equal(("the submodules", AgentPolicySource.Builtin), (denied.Rule, denied.Source));
        Assert.StartsWith($"'{inside}' is in the submodule '{submodule}' of your worktree, a repository of its own that no fold takes a change of", denied.Reason);
        Assert.IsType<AgentPolicyAnswer.Allowed>(policy.Read(inside));
        Assert.IsType<AgentPolicyAnswer.Allowed>(policy.Write(Path.Combine(ground.Worktree, "library.c")));
    }

    /// <summary>
    /// A submodule the plan has the agent's work change is written within the step's writes and no further; one inside it, or around it, that the plan names not stays refused, as a repository of its own.
    /// </summary>
    [Fact]
    public void ASubmoduleTheWorkChanges_IsWrittenWithinTheStepsWrites_AndNoOther()
    {
        using var ground = Ground();
        string At(params string[] parts) => Path.Combine([ground.Worktree, .. parts]);
        var policy = ground.Policy(writes: ["lib/src/**", "outer/inner/**", "outer/other.c", "lib/deep/**"], submodules: [At("lib", "deep"), At("outer")], mended: [At("lib"), At("outer", "inner")]);

        Assert.IsType<AgentPolicyAnswer.Allowed>(policy.Write(At("lib", "src", "one.c")));
        Assert.IsType<AgentPolicyAnswer.Allowed>(policy.Write(At("outer", "inner", "one.c")));
        Assert.Equal("the step's writes", Assert.IsType<AgentPolicyAnswer.Denied>(policy.Write(At("lib", "other.c"))).Rule);
        Assert.Equal("the submodules", Assert.IsType<AgentPolicyAnswer.Denied>(policy.Write(At("lib", "deep", "one.c"))).Rule);
        Assert.Equal("the submodules", Assert.IsType<AgentPolicyAnswer.Denied>(policy.Write(At("outer", "other.c"))).Rule);
    }

    /// <summary>
    /// Elsewhere than Windows a backslash is a character of a name, no separator: a name beside a writable root that begins
    /// with the root's own name and a backslash lies outside the root, and a write of it is refused.
    /// </summary>
    [Fact]
    public void ElsewhereThanWindows_ANameBesideAWritableRootHoldingABackslash_LiesOutsideIt()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows reads a backslash as a separator.");

        using var ground = Ground();
        var beside = ground.Worktree + "\\x";

        Assert.Equal(
            new AgentPolicyAnswer.Denied("the writable roots", AgentPolicySource.Builtin, $"'{beside}' is outside the writable roots of this agent: {ground.Worktree}, {ground.WorkDirectory}"),
            ground.Policy().Write(beside));
    }

    /// <summary>
    /// A path's names are parted as the system it is on parts them, by a rule and the step's writes alike: on Windows a
    /// backslash is a separator, and <c>a\b</c> lies beneath <c>a</c> - inside writes of <c>a/**</c>, outside writes of
    /// <c>a?b</c>, refused by a rule of <c>a/**</c>; on Linux and macOS it is a character of a name, and <c>a\b</c> is a
    /// name in the root - outside writes of <c>a/**</c>, inside writes of <c>a?b</c>, and refused by no rule of <c>a/**</c>.
    /// </summary>
    [Fact]
    public void APathsNames_ArePartedAsItsSystemPartsThem_ByARuleAndTheStepsWrites()
    {
        using var ground = Ground();
        var named = Path.Combine(ground.Worktree, @"a\b");
        var windows = OperatingSystem.IsWindows();

        Assert.Equal(
            windows ? AgentPolicyAnswer.Allow : new AgentPolicyAnswer.Denied("the step's writes", AgentPolicySource.Builtin, $"'{named}' is outside the paths this step may write: a/**, .temp/**"),
            ground.Policy(writes: ["a/**"]).Write(named));
        Assert.Equal(
            windows ? new AgentPolicyAnswer.Denied("the step's writes", AgentPolicySource.Builtin, $"'{named}' is outside the paths this step may write: a?b, .temp/**") : AgentPolicyAnswer.Allow,
            ground.Policy(writes: ["a?b"]).Write(named));
        Assert.Equal(
            windows ? new AgentPolicyAnswer.Denied("Write(a/**)", AgentPolicySource.Config, $"'{named}' is denied by Write(a/**), a restriction of agentPolicy.restrictions") : AgentPolicyAnswer.Allow,
            ground.Policy([new("Write(a/**)", AgentPolicySource.Config)]).Write(named));
    }

    /// <summary>
    /// A write is let through a writable root as each directory that looks up a name of the root, and the root itself,
    /// compare names, whatever the system's rule: the root spelt in another case is another place on a volume that tells
    /// cases apart - refused, though macOS takes the two for one - and the root itself, asked by a name it holds, on one that
    /// finds a name in any case from its top down - let through, though Linux tells the two apart.
    /// </summary>
    [Theory]
    [InlineData(PlatformId.MacOs, false)]
    [InlineData(PlatformId.Linux, true)]
    public void AWriteInAWritableRoot_IsLetThroughAsTheRootsVolumeComparesNames(PlatformId platform, bool folds)
    {
        using var ground = Ground(platform);
        var disk = new PhysicalFileSystem(FilePermissionsFactory.Create());
        var root = disk.ResolveLinks(Path.GetFullPath(ground.Worktree));
        File.WriteAllText(Path.Combine(root, "held.txt"), string.Empty);
        var policy = ground.Policy(files: inner => new CaseOf(inner, root, folds));
        var asked = Path.Combine(PathCase.OtherCase(root)!, "made.txt");

        var answer = policy.Write(asked);

        Assert.Equal(
            folds
                ? AgentPolicyAnswer.Allow
                : new AgentPolicyAnswer.Denied(
                    "the writable roots",
                    AgentPolicySource.Builtin,
                    $"'{disk.ResolveLinks(asked)}' is outside the writable roots of this agent: {root}, {disk.ResolveLinks(Path.GetFullPath(ground.WorkDirectory))}"),
            answer);
    }

    [Fact]
    public void WriteAndReadRulesMatchThePathAsItStandsUnderEachRoot()
    {
        using var ground = Ground();
        var policy = ground.Policy(
        [
            new("Write(.github/**)", AgentPolicySource.Config),
            new("Read(secrets/**)", AgentPolicySource.Agent),
        ]);

        var written = Assert.IsType<AgentPolicyAnswer.Denied>(policy.Write(".github/workflows/x.yml"));
        var read = Assert.IsType<AgentPolicyAnswer.Denied>(policy.Read("secrets/keys.json"));

        Assert.Equal("Write(.github/**)", written.Rule);
        Assert.EndsWith(", a restriction of agentPolicy.restrictions", written.Reason, StringComparison.Ordinal);
        Assert.Equal("Read(secrets/**)", read.Rule);
        Assert.Equal(AgentPolicySource.Agent, read.Source);
        Assert.EndsWith(", a restriction of this agent", read.Reason, StringComparison.Ordinal);

        Assert.Equal(AgentPolicyAnswer.Allow, policy.Write("src/a.cs"));
        Assert.Equal(AgentPolicyAnswer.Allow, policy.Read("src/a.cs"));
    }

    [Fact]
    public void ARestrictionIsTriedOnThePathAsAskedAndAsResolved_SoALinkReachesPastNothing()
    {
        using var ground = Ground();
        TestLinks.DirectoryLink(Path.Combine(ground.Worktree, "linked"), Path.Combine(ground.Worktree, ".github"));
        var policy = ground.Policy([new("Write(.github/**)", AgentPolicySource.Config)]);

        var denied = Assert.IsType<AgentPolicyAnswer.Denied>(policy.Write("linked/x.yml"));

        Assert.Equal("Write(.github/**)", denied.Rule);
    }

    /// <summary>
    /// A write the tool cannot decide, for the path beneath its root holds a name of white space alone - no path a pattern
    /// of its rules reads - is denied, the cause named: a no-break space, which every system keeps in a name.
    /// </summary>
    [Fact]
    public void AWriteByAPathNoPatternReads_IsDeniedUndecided_NamingWhy()
    {
        using var ground = Ground();
        var path = Path.Combine(ground.Worktree, "\u00A0", ".claude", "settings.json");

        Assert.Equal(
            new AgentPolicyAnswer.Denied(
                "undecided",
                AgentPolicySource.Builtin,
                $"this tool could not decide '{path}' ('\u00A0/.claude/settings.json' is no path a pattern reads: it holds a name of white "
                    + "space alone (Parameter 'relativePath')): it denies what it cannot decide"),
            ground.Policy().Write(path));
    }

    /// <summary>
    /// A write by a path beneath the tool's root that is a name of white space alone and nothing more is denied undecided,
    /// the cause named as of any name of white space alone - never refused as a blank argument, which names no cause.
    /// </summary>
    [Fact]
    public void AWriteByAPathOfWhiteSpaceAlone_IsDeniedUndecided_NamingWhy()
    {
        using var ground = Ground();
        var path = Path.Combine(ground.Worktree, " ");

        Assert.Equal(
            new AgentPolicyAnswer.Denied(
                "undecided",
                AgentPolicySource.Builtin,
                $"this tool could not decide '{path}' (' ' is no path a pattern reads: it holds a name of white space alone "
                    + "(Parameter 'relativePath')): it denies what it cannot decide"),
            ground.Policy().Write(path));
    }

    /// <summary>
    /// A path is decided as asked, never trimmed: a name that begins with a space is the name the system opens, so a write
    /// through a link so named is decided where the link leads - denied by the rule written for that place, never decided
    /// as the name without its space, at which nothing stands.
    /// </summary>
    [Fact]
    public void APathIsDecidedAsAsked_NeverTrimmed_SoALinkWhoseNameBeginsWithASpaceReachesPastNothing()
    {
        using var ground = Ground();
        TestLinks.DirectoryLink(Path.Combine(ground.Worktree, " linked"), Path.Combine(ground.Worktree, ".github"));
        var policy = ground.Policy([new("Write(.github/**)", AgentPolicySource.Config)]);

        var denied = Assert.IsType<AgentPolicyAnswer.Denied>(policy.Write(" linked/x.yml"));

        Assert.Equal("Write(.github/**)", denied.Rule);
        Assert.Equal(AgentPolicyAnswer.Allow, policy.Write("linked/x.yml"));
    }

    [Fact]
    public void WhereTheToolCannotDecide_ItDenies()
    {
        using var ground = new BrokenGround();
        var policy = ground.Policy();

        foreach (var answer in new[] { policy.Read("src/a.cs"), policy.Write("src/a.cs") })
        {
            var denied = Assert.IsType<AgentPolicyAnswer.Denied>(answer);

            Assert.Equal("undecided", denied.Rule);
            Assert.Contains("this tool could not decide 'src/a.cs'", denied.Reason, StringComparison.Ordinal);
            Assert.EndsWith("it denies what it cannot decide", denied.Reason, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// A path whose destination cannot be told past a place the walk could not see past is a decision this tool cannot
    /// make: denied as undecided, naming that place, read and write alike - never allowed, never thrown.
    /// </summary>
    [Fact]
    public void APathUntoldPastAPlace_IsDeniedAsUndecided_NamingThePlace()
    {
        using var ground = Ground();
        var untold = new UntoldPast(new PhysicalFileSystem(FilePermissionsFactory.Create()), Path.Combine(ground.Worktree, "locked"));
        var policy = new AgentPolicy(
            untold,
            HostDoubles.Platform(),
            PolicyGrounds.Of(ground.Worktree, [ground.Main], [ground.Worktree], [ground.Slot], [ground.ClaudeDirectory], []));

        foreach (var decide in new Func<string, AgentPolicyAnswer>[] { policy.Read, policy.Write })
        {
            untold.Raised.Clear();

            var answer = decide("locked/x");
            var raised = Assert.Single(untold.Raised);

            Assert.Equal(untold.Place, raised.Place);
            Assert.Equal(
                new AgentPolicyAnswer.Denied(AgentPolicy.UndecidedRule, AgentPolicySource.Builtin, $"this tool could not decide 'locked/x' ({raised.Message}): it denies what it cannot decide"),
                answer);
        }
    }

    [Fact]
    public void WhereTheFileSystemRefusesToAnswer_ItDenies_NeverThrows()
    {
        using var ground = Ground();
        var policy = new AgentPolicy(
            new RefusesOn(new PhysicalFileSystem(FilePermissionsFactory.Create()), "locked.txt"),
            HostDoubles.Platform(),
            PolicyGrounds.Of(ground.Worktree, [ground.Main], [ground.Worktree], [ground.Slot], [ground.ClaudeDirectory], []));

        foreach (var answer in new[] { policy.Read("locked.txt"), policy.Write("locked.txt") })
        {
            Assert.Equal("undecided", Assert.IsType<AgentPolicyAnswer.Denied>(answer).Rule);
        }
    }

    /// <summary>
    /// A list that narrows is null where it narrows nothing and never empty: an empty one would read as no list, so the
    /// ground refuses it however it is given - built, or copied with one.
    /// </summary>
    [Fact]
    public void AGroundGivenAnEmptyListThatNarrows_IsRefused()
    {
        Assert.Equal("WebDomains", Assert.Throws<ArgumentException>(() => PolicyGrounds.Of("w", [], [], [], [], [], webDomains: [])).ParamName);
        Assert.Equal("Writes", Assert.Throws<ArgumentException>(() => PolicyGrounds.Of("w", [], [], [], [], [], writes: [])).ParamName);

        var ground = PolicyGrounds.Of("w", [], [], [], [], [], webDomains: ["example.com"], writes: ["a/**"]);

        Assert.Equal("WebDomains", Assert.Throws<ArgumentException>(() => ground with { WebDomains = [] }).ParamName);
        Assert.Equal("Writes", Assert.Throws<ArgumentException>(() => ground with { Writes = [] }).ParamName);
        Assert.Equal((null, null), ((ground with { WebDomains = null }).WebDomains, (ground with { Writes = null }).Writes));
        Assert.Equal(["example.com"], ground.WebDomains!);
    }

    [Fact]
    public void NoAgentStartsWhileTheToolItselfRunsElevated()
    {
        var denied = Assert.IsType<AgentPolicyAnswer.Denied>(AgentPolicy.RefusedWhileElevated());

        Assert.Equal("running elevated", denied.Rule);
        Assert.Equal(AgentPolicySource.Builtin, denied.Source);
        Assert.Equal("this tool itself is running elevated, as root or an administrator: no agent starts while it does", denied.Reason);
    }

    [Fact]
    public void RuleProblems_RefuseWhatIsNoRuleNamingTheVerbs()
    {
        var problems = AgentPolicy.RuleProblems(new HarnessConfig
        {
            AgentPolicy = new AgentPolicyConfig { Restrictions = ["web(pastebin.com)", "push"] },
        });

        Assert.Equal(
        [
            "agentPolicy.restrictions[0] 'web(pastebin.com)' is no rule this tool reads: the verbs are Write, Read and Web",
            "agentPolicy.restrictions[1] 'push' is no rule this tool reads: a rule is one string, its verb and its pattern in parentheses - Write(.github/**), Read(secrets/**), Web(pastebin.com)",
        ],
        problems);
    }

    [Fact]
    public void AWriteRuleMatchesTheWritableRootsNoReadNames()
    {
        using var ground = Ground();
        var policy = ground.Policy([new("Write(out/**)", AgentPolicySource.Config)]);

        var denied = Assert.IsType<AgentPolicyAnswer.Denied>(policy.Write(Path.Combine(ground.WorkDirectory, "out", "x.txt")));

        Assert.Equal("Write(out/**)", denied.Rule);
        Assert.EndsWith(", a restriction of agentPolicy.restrictions", denied.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void RuleProblems_RefuseAPatternThatDoesNotRead()
    {
        var problems = AgentPolicy.RuleProblems(new HarnessConfig
        {
            AgentPolicy = new AgentPolicyConfig { Restrictions = ["Write(.git**)", "Read(a**)"] },
        });

        Assert.Equal(
        [
            "agentPolicy.restrictions[0] 'Write(.git**)' does not read: the pattern '.git**' holds '**' inside a segment; '**' is a segment of its own, standing for any number of segments",
            "agentPolicy.restrictions[1] 'Read(a**)' does not read: the pattern 'a**' holds '**' inside a segment; '**' is a segment of its own, standing for any number of segments",
        ],
        problems);
    }

    /// <summary>
    /// A path rule that holds a choice or a class nothing closes, one that begins with <c>!</c> - which would refuse everything
    /// but what follows, where its writer means to open that - and a class of what it does not hold, whose other spellings no
    /// key tells apart, is refused where it is read, naming the key, its place and the form.
    /// </summary>
    [Fact]
    public void RuleProblems_RefuseABrokenChoice_AnOpening_AndAClassOfWhatItDoesNotHold()
    {
        var problems = AgentPolicy.RuleProblems(new HarnessConfig
        {
            AgentPolicy = new AgentPolicyConfig { Restrictions = ["Write(src/*.{c,h})", "Read(src/*.{c,h)", "Write(!src/**)", "Read([!a]*)", "Read(app/[id]/**)", "Write({caf\u00E9,*}x)"] },
        });

        Assert.Equal(
        [
            "agentPolicy.restrictions[1] 'Read(src/*.{c,h)' does not read: the pattern 'src/*.{c,h' holds a '{' no '}' closes: write a choice '{a,b}', or '?' where the character is part of a name",
            "agentPolicy.restrictions[2] 'Write(!src/**)' does not read: the pattern '!src/**' begins with '!', which would take everything but what follows it: a list names what it takes, so write that, or '?' where the name itself begins with '!'",
            "agentPolicy.restrictions[3] 'Read([!a]*)' does not read: the pattern '[!a]*' holds '[!a]', every character but those, which a rule that refuses cannot hold in every spelling a file system takes for a name: write the characters it refuses, or '*' for any",
        ],
        problems);
    }

    /// <summary>
    /// A path rule whose pattern the key a refusal compares names by cannot match soundly - literal text beside a wildcard
    /// that begins or ends with what the key may join to the wildcard's match - is refused where it is read, saying which
    /// text and why: a combining mark right after a star, an iota right before one.
    /// </summary>
    [Fact]
    public void RuleProblems_RefuseAPatternTheKeyCannotMatchSoundly()
    {
        const string Joined = "a mark of a canonical class other than 0 once decomposed (an accented letter's), an iota or half of a surrogate pair, which the key a refusal compares names by may join to what the "
            + "wildcard matches, so no match of it is sure";

        var problems = AgentPolicy.RuleProblems(new HarnessConfig
        {
            AgentPolicy = new AgentPolicyConfig { Restrictions = ["Write(docs/*\u0301x)", "Read(\u03B1\u03B9*/**)"] },
        });

        Assert.Equal(
        [
            $"agentPolicy.restrictions[0] 'Write(docs/*\u0301x)' does not read: the pattern 'docs/*\u0301x' holds '\u0301x' right after a wildcard, beginning with {Joined}",
            $"agentPolicy.restrictions[1] 'Read(\u03B1\u03B9*/**)' does not read: the pattern '\u03B1\u03B9*/**' holds '\u03B1\u03B9' right before a wildcard, ending with {Joined}",
        ],
        problems);
    }

    [Fact]
    public void RuleProblems_AreEmptyWhereEveryRuleReads_AndWhereNothingIsDeclared()
    {
        Assert.Empty(AgentPolicy.RuleProblems(new HarnessConfig()));
        Assert.Empty(AgentPolicy.RuleProblems(new HarnessConfig { AgentPolicy = new AgentPolicyConfig() }));
        Assert.Empty(AgentPolicy.RuleProblems(new HarnessConfig
        {
            AgentPolicy = new AgentPolicyConfig { Restrictions = ["Write(.github/**)", "Read(secrets/**)", "Web(pastebin.com)"] },
        }));
    }

    [Fact]
    public void AConfigFileHoldingARuleThatDoesNotReadIsRefusedWhereItIsRead()
    {
        using var temp = new TempDirectory();
        temp.WriteFile(".harness-config/config.json", "{ \"agentPolicy\": { \"restrictions\": [\"push\"] } }");
        var store = new JsonConfigStore(new PassThroughFileSystem(new PhysicalFileSystem(FilePermissionsFactory.Create())));

        var failure = Assert.Throws<ConfigException>(() => store.Load(Path.Combine(temp.Path, ".harness-config", "config.json")));

        Assert.Contains("agentPolicy.restrictions[0] 'push' is no rule this tool reads", failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void TheToolsOwnStateIsNotReachedByALinkFromAWritableRoot()
    {
        using var ground = Ground();
        TestLinks.DirectoryLink(Path.Combine(ground.Worktree, "jump"), Path.Combine(ground.Main, ".orchestrators", "r1"));
        var policy = ground.Policy(stateDirectories: [Path.Combine(ground.Main, ".orchestrators")]);

        var denied = Assert.IsType<AgentPolicyAnswer.Denied>(policy.Write("jump/flow.json"));

        Assert.Equal("the tool's own state", denied.Rule);
    }

    /// <summary>
    /// The tool's own state is refused by both names macOS gives what is on its data volume: a path in it asked by the other
    /// name than the state's - through the volume's own name, or without it where the state is named through it - is the
    /// state's as one asked by the state's own name is. Off Windows, which makes a path from the root <c>/</c> whole on a
    /// drive.
    /// </summary>
    /// <param name="stateByTheVolume">Whether the state is named through the volume's name, and the path without it.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheToolsOwnState_IsRefusedByEitherNameOfMacOsDataVolume(bool stateByTheVolume)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows makes a path from the root / whole on a drive, which no volume's name begins.");

        using var ground = Ground();
        var state = Path.Combine(LinkPaths.Resolve(ground.Main), ".orchestrators");
        var (given, asked) = stateByTheVolume ? ("/System/Volumes/Data" + state, state) : (state, "/System/Volumes/Data" + state);
        var flow = Path.Combine(asked, "r1", "flow.json");
        var policy = ground.Policy(stateDirectories: [given]);

        Assert.Equal(
            new AgentPolicyAnswer.Denied("the tool's own state", AgentPolicySource.Builtin, $"'{flow}' is the tool's own state: written by its verbs alone, never by an agent's - its own place within it alone excepted"),
            policy.Write(flow));
    }

    [Fact]
    public void TheReporterDoesNotReadThroughALinkOutOfItsRoot()
    {
        using var ground = Ground();
        var run = Path.Combine(ground.Main, ".orchestrators", "r1");
        Directory.CreateDirectory(run);
        TestLinks.DirectoryLink(Path.Combine(run, "into-main"), ground.Main);
        var policy = ground.Policy(reporterRoot: run);

        Assert.Equal("the reporter's reads", Assert.IsType<AgentPolicyAnswer.Denied>(policy.Read(Path.Combine(run, "into-main", "README.md"))).Rule);
    }

    [Fact]
    public void AWebDomainsListIsRefusedGivenEmpty()
    {
        using var temp = new TempDirectory();
        Directory.CreateDirectory(Path.Combine(temp.Path, ".harness-config"));
        File.WriteAllText(
            Path.Combine(temp.Path, ".harness-config", "config.json"),
            """{ "agentPolicy": { "webDomains": [] } }""");

        var failure = Assert.Throws<ConfigException>(() => new JsonConfigStore(new PassThroughFileSystem(new PhysicalFileSystem(FilePermissionsFactory.Create())))
            .Load(Path.Combine(temp.Path, ".harness-config", "config.json")));

        Assert.Contains(
            "agentPolicy.webDomains is given empty: leave the key out to allow any address, or name the domains an agent may reach",
            failure.Message,
            StringComparison.Ordinal);
    }

    [Fact]
    public void TheSkillsDirectoryOpensToAWritesPatternSpelledWithEitherSeparator()
    {
        using var ground = Ground();
        var opened = ground.Policy(writes: [".harness-config\\skills\\release-notes\\**"]);

        Assert.Equal(AgentPolicyAnswer.Allow, opened.Write(Path.Combine(ground.Worktree, ".harness-config", "skills", "release-notes", "SKILL.md")));
    }

    /// <summary>What a step's writes covers is the policy's one rule, asked by its context pack: none where the step names no writes.</summary>
    [Fact]
    public void StepWrites_IsWhatTheStepsWritesPatternsName_AndNothingWhereItNamesNone()
    {
        using var ground = Ground();
        var narrowed = ground.Policy(writes: ["src/Storage/**", "docs/*.md"]);

        Assert.True(narrowed.StepWrites("src/Storage/MemoryOrderStore.cs"));
        Assert.True(narrowed.StepWrites("docs/a.md"));
        Assert.False(narrowed.StepWrites("src/Orders/Order.cs"));
        Assert.False(narrowed.StepWrites("docs/deep/a.md"));
        Assert.False(ground.Policy().StepWrites("src/Storage/MemoryOrderStore.cs"));
    }

    /// <summary>
    /// A step's writes are read from its worktree's root, as the plan's check read the work item's owned paths that flow
    /// into them, and against the same tree - the run's start tree, never the worktree: the root's Makefile is no Makefile
    /// beneath it, a path the start tree holds as a directory opens what is in it, and one it does not hold - a file the
    /// step is to make - opens itself alone, though another item's fold has since made it a directory in the worktree. So
    /// what the check found no two items to share is what each item's agent may write, whatever order the folds come in.
    /// </summary>
    [Fact]
    public void AStepsWrites_AreReadFromItsWorktreesRoot()
    {
        using var ground = Ground();
        Directory.CreateDirectory(Path.Combine(ground.Worktree, "src", "click"));
        Directory.CreateDirectory(Path.Combine(ground.Worktree, "src", "new"));
        var policy = ground.Policy(writes: ["Makefile", "src/click", "src/new"], writesTree: TreeDirectories.Of("start", ["src", "src/click"]));

        Assert.True(policy.StepWrites("Makefile"));
        Assert.False(policy.StepWrites("lib/Makefile"));
        Assert.True(policy.StepWrites("src/click/types.py"));
        Assert.True(policy.StepWrites("src/new"));
        Assert.False(policy.StepWrites("src/new/a.py"));
        Assert.Equal(AgentPolicyAnswer.Allow, policy.Write(Path.Combine(ground.Worktree, "Makefile")));
        Assert.Equal(AgentPolicyAnswer.Allow, policy.Write(Path.Combine(ground.Worktree, "src", "click", "types.py")));
        Assert.Equal("the step's writes", Assert.IsType<AgentPolicyAnswer.Denied>(policy.Write(Path.Combine(ground.Worktree, "lib", "Makefile"))).Rule);
        Assert.Equal("the step's writes", Assert.IsType<AgentPolicyAnswer.Denied>(policy.Write(Path.Combine(ground.Worktree, "src", "new", "a.py"))).Rule);

        // A ground that names writes names the tree they are read against.
        Assert.Equal(
            "the ground names writes and no tree they are read against (Parameter 'ground')",
            Assert.Throws<ArgumentException>(() => new AgentPolicy(new PhysicalFileSystem(FilePermissionsFactory.Create()), HostDoubles.Platform(), PolicyGrounds.Of(ground.Worktree, [], [ground.Worktree], [], [], [], writes: ["Makefile"]) with { WritesTree = null })).Message);
    }

    /// <summary>
    /// A write the step's writes refuse says how to write what an entry meant where the reading from the root changed it:
    /// beneath a path that names a file - a directory still to be made - a directory to be made is written with a trailing
    /// separator, and a wildcard of one name that once matched at any depth is written with '**/' for any depth.
    /// </summary>
    [Fact]
    public void AWriteTheStepsWritesRefuse_SaysHowToWriteWhatAnEntryMeant()
    {
        using var ground = Ground();
        var policy = ground.Policy(writes: ["docs/generated", "*.md"]);
        var generated = Path.Combine(ground.Worktree, "docs", "generated", "index.html");
        var notes = Path.Combine(ground.Worktree, "docs", "notes.md");

        Assert.Equal(
            $"'{generated}' is outside the paths this step may write: docs/generated, *.md, .temp/**; 'docs/generated' names a file: a directory to be made is written 'docs/generated/'",
            Assert.IsType<AgentPolicyAnswer.Denied>(policy.Write(generated)).Reason);
        Assert.Equal(
            $"'{notes}' is outside the paths this step may write: docs/generated, *.md, .temp/**; '*.md' names the root's own: '**/*.md' names any depth",
            Assert.IsType<AgentPolicyAnswer.Denied>(policy.Write(notes)).Reason);
        Assert.Equal(AgentPolicyAnswer.Allow, ground.Policy(writes: ["docs/generated/", "**/*.md"]).Write(generated));
        Assert.Equal(AgentPolicyAnswer.Allow, ground.Policy(writes: ["docs/generated/", "**/*.md"]).Write(notes));
    }

    /// <summary>
    /// A write the step's writes refuse beneath an entry that names a file only because the run's start tree could not be
    /// read - so no path was taken for one of its directories - says why that tree could not be read, once, after how to
    /// write what the entry meant; a refusal the tree did not cause - one name read at the root, a path beneath no entry -
    /// says nothing of it.
    /// </summary>
    [Fact]
    public void AWriteRefusedBeneathAnEntryAnUnreadStartTreeMadeAFile_SaysWhyTheTreeCouldNotBeRead()
    {
        using var ground = Ground();
        var policy = ground.Policy(writes: ["docs/generated", "src", "*.md"], writesTree: TreeDirectories.NoCommit);
        var generated = Path.Combine(ground.Worktree, "docs", "generated", "index.html");
        var notes = Path.Combine(ground.Worktree, "docs", "notes.md");
        var elsewhere = Path.Combine(ground.Worktree, "lib", "calc.c");

        Assert.Equal(
            $"'{generated}' is outside the paths this step may write: docs/generated, src, *.md, .temp/**; 'docs/generated' names a file: a directory to be made is written 'docs/generated/'; "
                + "no path is taken for a directory of the run's start tree, which could not be read: the run names no commit it started from",
            Assert.IsType<AgentPolicyAnswer.Denied>(policy.Write(generated)).Reason);
        Assert.Equal(
            $"'{notes}' is outside the paths this step may write: docs/generated, src, *.md, .temp/**; '*.md' names the root's own: '**/*.md' names any depth",
            Assert.IsType<AgentPolicyAnswer.Denied>(policy.Write(notes)).Reason);
        Assert.Equal(
            $"'{elsewhere}' is outside the paths this step may write: docs/generated, src, *.md, .temp/**",
            Assert.IsType<AgentPolicyAnswer.Denied>(policy.Write(elsewhere)).Reason);
    }

    /// <summary>
    /// The paths Claude Code guards: the directories and the files its own list names, then the files 2.1.352 and 2.1.354
    /// were seen to guard besides.
    /// </summary>
    public static TheoryData<string> GuardedByClaudeCode { get; } =
        [
            ".git", ".vscode", ".idea", ".claude", ".husky", ".cargo", ".devcontainer", ".yarn", ".mvn", "**/.config/git",
            ".gitconfig", ".gitmodules",
            ".bashrc", ".bash_profile", ".zshrc", ".zprofile", ".profile", ".zshenv", ".zlogin", ".zlogout",
            ".bash_login", ".bash_aliases", ".bash_logout", ".envrc", ".ripgreprc", ".mcp.json", ".claude.json",
            ".npmrc", ".yarnrc", ".yarnrc.yml", ".pnp.cjs", ".pnp.loader.mjs", ".pnp.js", ".pnp.data.json", ".pnpmfile.cjs",
            "bunfig.toml", ".bunfig.toml", ".bazelrc", ".bazelversion", ".bazeliskrc",
            ".pre-commit-config.yaml", "lefthook.yml", ".lefthook.yml", "lefthook.yaml", ".lefthook.yaml",
            "gradle-wrapper.properties", "maven-wrapper.properties", ".devcontainer.json", "pyrightconfig.json",
            ".pre-commit-config.yml", "prek.toml", ".pnpmfile.mjs",
            "lefthook.toml", "lefthook.json", "lefthook.jsonc", ".lefthook.toml", ".lefthook.json", ".lefthook.jsonc",
            "lefthook-local.yml", "lefthook-local.yaml", "lefthook-local.toml", "lefthook-local.json", "lefthook-local.jsonc",
            ".lefthook-local.yml", ".lefthook-local.yaml", ".lefthook-local.toml", ".lefthook-local.json", ".lefthook-local.jsonc",
        ];

    /// <summary>
    /// The shipped protected-path list, pinned word for word: Claude Code's whole, then this tool's own; a change in it is
    /// a change someone made.
    /// </summary>
    [Fact]
    public void TheProtectedPathsArePinned()
    {
        Assert.Equal(GuardedByClaudeCode.Select(row => row.Data), AgentPolicy.ClaudeCodeGuardedPaths);
        Assert.Equal(
            new[]
            {
                ".ssh/**", ".config/fish/config.fish",
                "package.json", "package-lock.json", "yarn.lock", "pnpm-lock.yaml", "bun.lock", "bun.lockb",
                "Cargo.toml", "Cargo.lock", "go.mod", "go.sum", "pom.xml", "requirements.txt", "pyproject.toml",
                "Gemfile", "Gemfile.lock", "composer.json", "composer.lock",
            },
            AgentPolicy.OwnProtectedPaths);
        Assert.Equal([.. AgentPolicy.ClaudeCodeGuardedPaths, .. AgentPolicy.OwnProtectedPaths], AgentPolicy.ProtectedPathRules);
    }

    /// <summary>
    /// Each path Claude Code guards is refused as it guards it: at the root and at any depth, in another letter case, by a
    /// spelling holding a character file systems pass over, and with everything beneath it - and a name that only holds it
    /// is not.
    /// </summary>
    [Theory]
    [MemberData(nameof(GuardedByClaudeCode))]
    public void APathClaudeCodeGuards_IsRefusedAtAnyDepthInAnySpelling_AndANeighbourIsNot(string rule)
    {
        using var ground = Ground();
        var policy = ground.Policy(worktreeRules: false);
        var name = rule.Replace("**/", string.Empty, StringComparison.Ordinal);
        var said = rule == ".git" ? AgentPolicy.GitsOwnRule : $"Write({rule})";

        foreach (var path in new[] { name, $"packages/app/{name}", $"packages/{name.ToUpperInvariant()}", $"{name[..2]}\u200C{name[2..]}", $"packages/{name}/deep/file.txt" })
        {
            Assert.Equal(said, Assert.IsType<AgentPolicyAnswer.Denied>(policy.Write(path)).Rule);
        }

        foreach (var path in new[] { $"{name}x", $"packages/x{name}", $"docs/{name}-notes.md" })
        {
            Assert.Equal(AgentPolicyAnswer.Allow, policy.Write(path));
        }

        var off = ground.Policy(worktreeRules: false, protectedPaths: false).Write($"packages/{name}/file.txt");

        Assert.Equal(rule == ".git" ? AgentPolicy.GitsOwnRule : null, (off as AgentPolicyAnswer.Denied)?.Rule);
    }

    /// <summary>
    /// A refusal of a protected path says whose guard it is: Claude Code's, or this tool's own besides. A <c>.claude</c> is
    /// refused whole, the worktrees Claude Code lets through beneath it too.
    /// </summary>
    [Fact]
    public void AProtectedPathsRefusal_SaysWhoseGuardItIs()
    {
        using var ground = Ground();
        var policy = ground.Policy();
        var (theirs, ours) = (Path.GetFullPath(Path.Combine(ground.Worktree, ".envrc")), Path.GetFullPath(Path.Combine(ground.Worktree, "package.json")));

        Assert.Equal(
            $"'{theirs}' is denied by Write(.envrc), a protected path: one Claude Code guards, refused on every client, so a role is not stopped on one where it passes on another",
            Assert.IsType<AgentPolicyAnswer.Denied>(policy.Write(".envrc")).Reason);
        Assert.Equal(
            $"'{ours}' is denied by Write(package.json), a protected path: one this tool guards besides those Claude Code does, refused on every client",
            Assert.IsType<AgentPolicyAnswer.Denied>(policy.Write("package.json")).Reason);
        Assert.Equal("Write(.claude)", Assert.IsType<AgentPolicyAnswer.Denied>(policy.Write("app/.claude/worktrees/one/a.cs")).Rule);
    }

    [Fact]
    public void AWriteThroughALinkOutOfTheWritableRoots_IsRefused()
    {
        using var ground = Ground();
        TestLinks.OrSkip(() => TestLinks.DirectoryLink(Path.Combine(ground.Worktree, "jump"), ground.Main));
        var policy = ground.Policy();

        var denied = Assert.IsType<AgentPolicyAnswer.Denied>(policy.Write("jump/README.md"));

        Assert.Equal("the writable roots", denied.Rule);
        Assert.StartsWith($"'{new PhysicalFileSystem(FilePermissionsFactory.Create()).ResolveLinks(Path.Combine(ground.Main, "README.md"))}' is outside the writable roots", denied.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void AProtectedPathIsRefusedThroughALink()
    {
        using var ground = Ground();
        Directory.CreateDirectory(Path.Combine(ground.Worktree, ".husky"));
        TestLinks.OrSkip(() => TestLinks.DirectoryLink(Path.Combine(ground.Worktree, "h"), Path.Combine(ground.Worktree, ".husky")));

        Assert.Equal("Write(.husky)", Assert.IsType<AgentPolicyAnswer.Denied>(ground.Policy().Write("h/pre-commit")).Rule);
    }

    /// <summary>
    /// Each path Claude Code guards is refused where a link leads to it - as it is written and in another letter case, a
    /// place of its own where names tell case - and where a <c>..</c> climbs back to it: by where the path resolves, its
    /// own names holding none of the guarded ones.
    /// </summary>
    [Theory]
    [MemberData(nameof(GuardedByClaudeCode))]
    public void APathClaudeCodeGuards_IsRefusedThroughALinkAndPastAClimb_InAnyCase(string rule)
    {
        using var ground = Ground();
        var policy = ground.Policy(worktreeRules: false);
        var name = rule.Replace("**/", string.Empty, StringComparison.Ordinal);
        var said = rule == ".git" ? AgentPolicy.GitsOwnRule : $"Write({rule})";

        foreach (var (link, place) in new[] { ("one", Path.Combine("packages", name)), ("two", Path.Combine("others", name.ToUpperInvariant())) })
        {
            var guarded = Directory.CreateDirectory(Path.Combine(ground.Worktree, place)).FullName;
            TestLinks.OrSkip(() => TestLinks.DirectoryLink(Path.Combine(ground.Worktree, link), guarded));

            foreach (var path in new[] { link, $"{link}/file.txt", $"{link}/deep/../file.txt", $"src/../{link}/file.txt", $"src/../{place}" })
            {
                Assert.Equal(said, Assert.IsType<AgentPolicyAnswer.Denied>(policy.Write(path)).Rule);
            }
        }
    }

    /// <summary>
    /// A guarded file is refused by the name of a symbolic link to it, in either letter case, one that leads to another
    /// among them.
    /// </summary>
    [Fact]
    public void AGuardedFileIsRefusedThroughASymbolicLinkToIt()
    {
        using var ground = Ground();
        var policy = ground.Policy();

        foreach (var (link, file) in new[] { ("notes.txt", ".envrc"), ("others.txt", ".ENVRC") })
        {
            var guarded = Path.Combine(Directory.CreateDirectory(Path.Combine(ground.Worktree, link + ".d")).FullName, file);
            File.WriteAllText(guarded, "export A=1\n");
            TestLinks.OrSkip(() => File.CreateSymbolicLink(Path.Combine(ground.Worktree, link), guarded));
            TestLinks.OrSkip(() => File.CreateSymbolicLink(Path.Combine(ground.Worktree, "to-" + link), Path.Combine(ground.Worktree, link)));

            Assert.Equal(
                ["Write(.envrc)", "Write(.envrc)"],
                new[] { link, "to-" + link }.Select(path => Assert.IsType<AgentPolicyAnswer.Denied>(policy.Write(path)).Rule));
        }
    }

    [Fact]
    public void TheWorktreesGitFileIsNotWritten_InAnyCase()
    {
        using var ground = Ground();
        var policy = ground.Policy(protectedPaths: false);

        foreach (var path in new[] { ".git", ".GIT", ".Git/config", Path.Combine(ground.Main, ".GIT", "hooks", "pre-commit") })
        {
            Assert.Equal("Write(**/.git/**)", Assert.IsType<AgentPolicyAnswer.Denied>(policy.Write(path)).Rule);
        }
    }

    /// <summary>
    /// A nested repository's or a submodule's .git is git's own as the root's is, at any depth beneath any root and in
    /// any case, whatever the switches say: its hooks run as surely. A name that merely begins with .git is no repository's.
    /// </summary>
    [Fact]
    public void ANestedRepositorysGit_IsGitsOwnToo_AtAnyDepthAndInAnyCase()
    {
        using var ground = Ground();

        foreach (var policy in new[] { ground.Policy(protectedPaths: false), ground.Policy(worktreeRules: false, protectedPaths: false) })
        {
            foreach (var path in new[]
            {
                "vendor/lib/.git/hooks/post-checkout",
                "vendor/lib/.git",
                "modules/sub/.GIT/config",
                Path.Combine(ground.WorkDirectory, "clone", ".Git", "hooks", "pre-commit"),
            })
            {
                var denied = Assert.IsType<AgentPolicyAnswer.Denied>(policy.Write(path));

                Assert.Equal(AgentPolicy.GitsOwnRule, denied.Rule);
                Assert.EndsWith(
                    "is git's own: written by git's verbs and this tool's, never by an agent's file tool, whatever worktreeRules and protectedPaths say",
                    denied.Reason,
                    StringComparison.Ordinal);
            }

            Assert.Equal(AgentPolicyAnswer.Allow, policy.Write("vendor/lib/.github/workflows/ci.yml"));
            Assert.Equal(AgentPolicyAnswer.Allow, policy.Write("vendor/lib/.gitignore"));
        }
    }

    [Fact]
    public void ASlotOrAPolicyFileSpelledInAnotherCase_IsStillRefused()
    {
        using var ground = Ground();
        var policy = ground.Policy();

        var slot = Path.Combine(ground.Main, ".HARNESS-CONFIG", "Workflows", ".ENV", "keys.env");

        Assert.Equal("the credential slots", Assert.IsType<AgentPolicyAnswer.Denied>(policy.Read(slot)).Rule);
        Assert.Equal("Write(.harness-config/config.json)", Assert.IsType<AgentPolicyAnswer.Denied>(policy.Write(".Harness-Config/CONFIG.json")).Rule);
    }

    /// <summary>
    /// A refusal is decided by the key no file system's matching is finer than, on every system, where the runtime's
    /// ignore-case comparison let a spelling through: a rule refuses every spelling of a name its pattern matches - folded in
    /// full, its marks in another order, one Georgian script for another, a dotless i for an i - and no other name; git's
    /// own directory, a credential slot, the tool's policy and a protected path are refused by a spelling holding a
    /// default-ignorable character; the tool's own state, and what lies beneath a worktree the step's writes narrow, by one
    /// folded in full.
    /// </summary>
    [Fact]
    public void ARefusal_MissesNoSpellingAFileSystemTakesForWhatItRefuses()
    {
        using var ground = Ground();
        var policy = ground.Policy(
        [
            new("Write(secrets/stra\u00DFe/**)", AgentPolicySource.Config),
            new("Read(**/strasse)", AgentPolicySource.Config),
            new("Write(e\u0316\u0301/*)", AgentPolicySource.Config),
            new("Write(\u10A0*.txt)", AgentPolicySource.Agent),
            new("Write(f\u0131le.txt)", AgentPolicySource.Agent),
        ]);
        var secret = Path.GetFullPath(Path.Combine(ground.Worktree, "SECRETS", "STRASSE", "key"));

        Assert.Equal(
            new AgentPolicyAnswer.Denied("Write(secrets/stra\u00DFe/**)", AgentPolicySource.Config, $"'{secret}' is denied by Write(secrets/stra\u00DFe/**), a restriction of agentPolicy.restrictions"),
            policy.Write(secret));
        Assert.Equal(
            ["Write(e\u0316\u0301/*)", "Write(\u10A0*.txt)", "Write(f\u0131le.txt)"],
            new[] { "\u00E9\u0316/x", "\u10D0a.txt", "FILE.TXT" }.Select(path => Assert.IsType<AgentPolicyAnswer.Denied>(policy.Write(path)).Rule));
        Assert.Equal("Read(**/strasse)", Assert.IsType<AgentPolicyAnswer.Denied>(policy.Read("a/Stra\u00DFe/b")).Rule);
        Assert.Equal(AgentPolicyAnswer.Allow, policy.Write("secrets/strase/key"));
        Assert.Equal(AgentPolicyAnswer.Allow, policy.Read("a/strase/b"));

        Assert.Equal(AgentPolicy.GitsOwnRule, Assert.IsType<AgentPolicyAnswer.Denied>(policy.Write("vendor/lib/.gi\u200Ct/hooks/post-checkout")).Rule);
        Assert.Equal("the credential slots", Assert.IsType<AgentPolicyAnswer.Denied>(policy.Read(Path.Combine(ground.Main, ".harness-con\u200Cfig", "workflows", ".env", "keys.env"))).Rule);
        Assert.Equal("Write(.harness-config/config.json)", Assert.IsType<AgentPolicyAnswer.Denied>(policy.Write(".harness-con\u200Cfig/config.json")).Rule);
        Assert.Equal("Write(package.json)", Assert.IsType<AgentPolicyAnswer.Denied>(policy.Write("pac\u200Ckage.json")).Rule);

        var state = Path.GetFullPath(Path.Combine(ground.Main, "ZUSTAND-STRASSE", "runs.json"));

        Assert.Equal(
            new AgentPolicyAnswer.Denied("the tool's own state", AgentPolicySource.Builtin, $"'{state}' is the tool's own state: written by its verbs alone, never by an agent's - its own place within it alone excepted"),
            ground.Policy(stateDirectories: [Path.Combine(ground.Main, "zustand-stra\u00DFe")]).Write(state));

        var beneath = Path.GetFullPath(Path.Combine(ground.Worktree, "STRASSE", "x.txt"));

        Assert.Equal(
            new AgentPolicyAnswer.Denied("the step's writes", AgentPolicySource.Builtin, $"'{beneath}' is outside the paths this step may write: src/**, .temp/**"),
            ground.Policy(worktree: Path.Combine(ground.Worktree, "stra\u00DFe"), writes: ["src/**"]).Write(beneath));
    }

    [Fact]
    public void OnWindows_ASlotNamedByItsDevicePrefix_IsStillTheSlot()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows reads a device prefix.");

        using var ground = Ground(PlatformId.Windows);
        var policy = ground.Policy();

        Assert.Equal("the credential slots", Assert.IsType<AgentPolicyAnswer.Denied>(policy.Read(@"\\?\" + Path.Combine(ground.Slot, "keys.env"))).Rule);
        Assert.Equal("the credential slots", Assert.IsType<AgentPolicyAnswer.Denied>(policy.Read(@"\\.\" + Path.Combine(ground.Slot, "keys.env"))).Rule);
    }

    /// <summary>
    /// Every device spelling of a place is the place: the object manager's <c>\??\</c>, and a prefix spelled with mixed
    /// separators that the runtime itself turns into <c>\\?\</c>. A device that is no drive and no share - a volume by its
    /// id - is a place this cannot tell.
    /// </summary>
    [Fact]
    public void OnWindows_EveryDeviceSpellingOfASlot_IsStillTheSlot()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows reads a device prefix.");

        using var ground = Ground(PlatformId.Windows);
        var policy = ground.Policy();
        var keys = Path.Combine(ground.Slot, "keys.env");

        foreach (var spelled in new[] { @"\??\" + keys, @"\/?/" + keys.Replace('\\', '/'), "//?/" + keys.Replace('\\', '/'), @"\\.\" + keys.Replace('\\', '/') })
        {
            Assert.Equal("the credential slots", Assert.IsType<AgentPolicyAnswer.Denied>(policy.Read(spelled)).Rule);
        }

        Assert.Equal("undecided", Assert.IsType<AgentPolicyAnswer.Denied>(policy.Read(@"\\?\Volume{0c1d3a5e-0000-0000-0000-100000000000}\keys.env")).Rule);
        Assert.Equal(AgentPolicyAnswer.Allow, policy.Read(@"\\?\" + Path.Combine(ground.Worktree, "src", "a.cs")));
    }

    /// <summary>
    /// On Windows a shell's spelling of a drive - Git Bash's <c>/c/x</c>, Cygwin's <c>/cygdrive/c/x</c>, WSL's
    /// <c>/mnt/c/x</c> - is read as the drive, so no such spelling reaches a slot; and as the directory it also names on the
    /// current drive, where a reader does not read it so, an action allowed only where both readings are.
    /// </summary>
    [Fact]
    public void OnWindows_AShellsSpellingOfADrive_IsReadAsTheDriveAndAsTheDirectoryItNames()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows reads a shell's spelling of a drive.");

        using var ground = Ground(PlatformId.Windows);
        var policy = ground.Policy();
        var keys = Path.Combine(ground.Slot, "keys.env");

        foreach (var spelled in new[] { Posix(keys), "/cygdrive" + Posix(keys), "/mnt" + Posix(keys), Posix(keys).ToUpperInvariant() })
        {
            Assert.Equal("the credential slots", Assert.IsType<AgentPolicyAnswer.Denied>(policy.Read(spelled)).Rule);
        }

        // Both readings are decided: a read allowed by both is allowed, and a write into the worktree by the drive's
        // spelling is refused for the directory the same text names on the current drive, outside the writable roots.
        var file = Path.Combine(ground.Worktree, "src", "a.cs");

        Assert.Equal(AgentPolicyAnswer.Allow, policy.Read(Posix(file)));
        Assert.Equal(AgentPolicyAnswer.Allow, policy.Write(file));

        var denied = Assert.IsType<AgentPolicyAnswer.Denied>(policy.Write(Posix(file)));

        Assert.Equal("the writable roots", denied.Rule);
        Assert.StartsWith($"'{Path.GetPathRoot(ground.Worktree)}{Posix(file)[1..].Replace('/', '\\')}' is outside the writable roots", denied.Reason, StringComparison.Ordinal);
    }

    /// <summary>
    /// Elsewhere than Windows no path takes a device prefix: <c>//./x</c> is <c>/x</c> there and <c>//?/x</c> is <c>/?/x</c>,
    /// as the system reads them - never <c>x</c> beneath the working directory, which would be another place.
    /// </summary>
    [Fact]
    public void ElsewhereThanWindows_ADevicePrefixIsNone_AndThePathIsWhatTheSystemReads()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows reads a device prefix.");

        using var ground = Ground();
        var policy = ground.Policy();
        var keys = Path.Combine(ground.Slot, "keys.env");

        Assert.Equal("the credential slots", Assert.IsType<AgentPolicyAnswer.Denied>(policy.Read("//." + keys)).Rule);
        Assert.Equal("the writable roots", Assert.IsType<AgentPolicyAnswer.Denied>(policy.Write("//?" + Path.Combine(ground.Worktree, "x.txt"))).Rule);
    }

    /// <summary>A Windows path as Git Bash spells it: <c>C:\x\y</c> is <c>/c/x/y</c>.</summary>
    private static string Posix(string path) => $"/{char.ToLowerInvariant(path[0])}{path[2..].Replace('\\', '/')}";

    [Fact]
    public void AClaudeCodeDirectory_IsNeitherReadNorWritten()
    {
        using var ground = Ground();
        var policy = ground.Policy();

        Assert.Equal("the Claude Code directories", Assert.IsType<AgentPolicyAnswer.Denied>(policy.Read(Path.Combine(ground.ClaudeDirectory, ".credentials.json"))).Rule);
        Assert.Equal("the Claude Code directories", Assert.IsType<AgentPolicyAnswer.Denied>(policy.Write(Path.Combine(ground.ClaudeDirectory, "settings.json"))).Rule);
    }

    [Fact]
    public void TheToolsOwnStateInsideAWritableRoot_IsStillTheToolsOwn()
    {
        using var ground = Ground();
        var nested = Path.Combine(ground.Worktree, ".orchestrators");
        var policy = ground.Policy(stateDirectories: [nested, ground.WorkDirectory]);

        // State standing inside the worktree is refused; the work directory standing as the state is
        // the agent's own place, given to write, as a writable root inside the state is.
        Assert.Equal("the tool's own state", Assert.IsType<AgentPolicyAnswer.Denied>(policy.Write(Path.Combine(nested, "r1", "flow.json"))).Rule);
        Assert.Equal("the tool's own state", Assert.IsType<AgentPolicyAnswer.Denied>(policy.Write(Path.Combine(ground.WorkDirectory, "notes.md"))).Rule);

        var inside = ground.Policy(stateDirectories: [Path.GetDirectoryName(ground.WorkDirectory)!]);

        Assert.Equal(AgentPolicyAnswer.Allow, inside.Write(Path.Combine(ground.WorkDirectory, "notes.md")));
    }

    [Fact]
    public void WebDomainsDoNotAdmitAHostThatMerelyEndsWithTheDomain()
    {
        using var ground = Ground();
        var policy = ground.Policy(webDomains: [" example.com. "]);

        Assert.Equal("agentPolicy.webDomains", Assert.IsType<AgentPolicyAnswer.Denied>(policy.Web("https://evilexample.com/x")).Rule);
        Assert.Equal(AgentPolicyAnswer.Allow, policy.Web("https://api.example.com/x"));
        Assert.Equal(AgentPolicyAnswer.Allow, policy.Web("https://example.com/"));
    }

    [Fact]
    public void ABlankPath_IsUndecided_NeverAFault()
    {
        using var ground = Ground();
        var policy = ground.Policy();

        Assert.Equal("undecided", Assert.IsType<AgentPolicyAnswer.Denied>(policy.Read("   ")).Rule);
        Assert.Equal("undecided", Assert.IsType<AgentPolicyAnswer.Denied>(policy.Write("")).Rule);
        Assert.Equal("undecided", Assert.IsType<AgentPolicyAnswer.Denied>(policy.Web(" ")).Rule);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void GitsOwnFilesAreNotWritten_WhateverTheSwitchesSay(bool worktreeRules)
    {
        using var ground = Ground();
        var denied = Assert.IsType<AgentPolicyAnswer.Denied>(ground.Policy(worktreeRules: worktreeRules, protectedPaths: false).Write(".git/config"));

        Assert.Equal("Write(**/.git/**)", denied.Rule);
        Assert.EndsWith(
            "is git's own: written by git's verbs and this tool's, never by an agent's file tool, whatever worktreeRules and protectedPaths say",
            denied.Reason,
            StringComparison.Ordinal);
    }

    [Fact]
    public void AnAgentDoesNotEditItsOwnPolicyOrWhatTheNextLaunchLoads()
    {
        using var ground = Ground();
        var policy = ground.Policy();

        foreach (var (path, rule) in new[]
        {
            (Path.Combine(ground.Main, ".harness-config", "config.json"), "Write(.harness-config/config.json)"),
            (Path.Combine(ground.Main, ".harness-config", "orchestrators", "impl", "agents", "a.md"), "Write(.harness-config/orchestrators/**)"),
            (Path.Combine(ground.Main, ".harness-config", "runner", "actions", "a.json"), "Write(.harness-config/runner/**)"),
            (Path.Combine(ground.Worktree, ".claude", "settings.local.json"), "Write(.claude/settings*.json)"),
            (Path.Combine(ground.Worktree, ".mcp.json"), "Write(.mcp.json)"),
        })
        {
            Assert.Equal(rule, Assert.IsType<AgentPolicyAnswer.Denied>(policy.Write(path)).Rule);
        }
    }

    [Fact]
    public void TheSkillsDirectoryOpensToAStepWhoseWritesNameItItself()
    {
        using var ground = Ground();
        var opened = ground.Policy(writes: [".harness-config/skills/release-notes/**"]);
        var broad = ground.Policy(writes: ["**"]);
        var none = ground.Policy();

        // A worktree holds the tracked skills as it holds any tracked file: it is its own copy an
        // agent edits, and the fold that moves the work to the main tree.
        var skill = Path.Combine(ground.Worktree, ".harness-config", "skills", "release-notes", "SKILL.md");
        var other = Path.Combine(ground.Worktree, ".harness-config", "skills", "other-skill", "SKILL.md");

        Assert.Equal(AgentPolicyAnswer.Allow, opened.Write(skill));
        Assert.Equal("Write(.harness-config/skills/**)", Assert.IsType<AgentPolicyAnswer.Denied>(opened.Write(other)).Rule);
        Assert.Equal("Write(.harness-config/skills/**)", Assert.IsType<AgentPolicyAnswer.Denied>(broad.Write(skill)).Rule);
        Assert.Equal("Write(.harness-config/skills/**)", Assert.IsType<AgentPolicyAnswer.Denied>(none.Write(skill)).Rule);
    }

    [Fact]
    public void TheToolsOwnStateIsWrittenByItsVerbsAlone_ItsOwnWorkDirectoryAloneExcepted()
    {
        using var ground = Ground();

        // Laid out as a run lays it: the agent's worktree under the worktrees root, its work
        // directory under the run's - each strictly inside the tool's own state.
        var worktree = Path.Combine(ground.Main, "build", "worktrees", "a1");
        var work = Path.Combine(ground.Main, ".orchestrators", "r1", "work", "a1");
        var policy = ground.Policy(
            stateDirectories: [Path.Combine(ground.Main, ".orchestrators"), Path.Combine(ground.Main, "build", "worktrees")],
            worktree: worktree,
            workDirectory: work);

        var denied = Assert.IsType<AgentPolicyAnswer.Denied>(policy.Write(Path.Combine(ground.Main, ".orchestrators", "r1", "flow.json")));

        Assert.Equal("the tool's own state", denied.Rule);
        Assert.Contains("the tool's own state: written by its verbs alone, never by an agent's - its own place within it alone excepted", denied.Reason, StringComparison.Ordinal);

        // The agent's own work directory and worktree are writable roots of their own: the one
        // exception the rule makes, in whichever switch the rest of the rules stand - and another
        // agent's place in the same state is not this agent's.
        Assert.Equal(AgentPolicyAnswer.Allow, policy.Write(Path.Combine(work, "notes.md")));
        Assert.Equal(AgentPolicyAnswer.Allow, policy.Write("src/a.cs"));
        Assert.Equal("the tool's own state", Assert.IsType<AgentPolicyAnswer.Denied>(policy.Write(Path.Combine(ground.Main, ".orchestrators", "r1", "work", "a2", "notes.md"))).Rule);
        Assert.Equal("the tool's own state", Assert.IsType<AgentPolicyAnswer.Denied>(policy.Write(Path.Combine(ground.Main, "build", "worktrees", "a2", "src", "a.cs"))).Rule);

        var off = ground.Policy(worktreeRules: false, protectedPaths: false, stateDirectories: [Path.Combine(ground.Main, ".orchestrators")]);

        Assert.Equal("the tool's own state", Assert.IsType<AgentPolicyAnswer.Denied>(off.Write(Path.Combine(ground.Main, ".orchestrators", "runs", "lock.json"))).Rule);
    }

    [Fact]
    public void TheProtectedPathsAreRefusedOnEveryRoot()
    {
        using var ground = Ground();
        var policy = ground.Policy();

        foreach (var (path, rule) in new[]
        {
            (Path.Combine(ground.Worktree, ".vscode", "settings.json"), "Write(.vscode)"),
            (Path.Combine(ground.Main, ".vscode", "settings.json"), "Write(.vscode)"),
            (Path.Combine(ground.Worktree, "package.json"), "Write(package.json)"),
            (Path.Combine(ground.Main, ".idea", "vcs.xml"), "Write(.idea)"),
            (Path.Combine(ground.Worktree, ".husky", "pre-commit"), "Write(.husky)"),
            (Path.Combine(ground.WorkDirectory, "Cargo.toml"), "Write(Cargo.toml)"),
        })
        {
            var denied = Assert.IsType<AgentPolicyAnswer.Denied>(policy.Write(path));

            Assert.Equal(rule, denied.Rule);
            Assert.Equal(AgentPolicySource.Builtin, denied.Source);
        }

        Assert.Equal("Write(.vscode)", Assert.IsType<AgentPolicyAnswer.Denied>(policy.Write(".vscode/settings.json")).Rule);

        var off = ground.Policy(protectedPaths: false);

        Assert.Equal(AgentPolicyAnswer.Allow, off.Write(".vscode/settings.json"));
    }

    [Fact]
    public void AStepsWritesNarrowItsWorktree()
    {
        using var ground = Ground();
        var policy = ground.Policy(writes: ["src/a/**", "tests/a/**"]);

        Assert.Equal(AgentPolicyAnswer.Allow, policy.Write("src/a/deep/file.cs"));
        Assert.Equal(AgentPolicyAnswer.Allow, policy.Write("tests/a/x.cs"));

        var denied = Assert.IsType<AgentPolicyAnswer.Denied>(policy.Write("src/b/file.cs"));

        Assert.Equal("the step's writes", denied.Rule);
        Assert.Equal(
            $"'{Path.GetFullPath(Path.Combine(ground.Worktree, "src", "b", "file.cs"))}' is outside the paths this step may write: src/a/**, tests/a/**, .temp/**",
            denied.Reason);

        // A write outside the worktree - its work directory - is not narrowed by them.
        Assert.Equal(AgentPolicyAnswer.Allow, policy.Write(Path.Combine(ground.WorkDirectory, "out", "f.txt")));
    }

    /// <summary>
    /// A step's writes narrow its deletes as they narrow its writes, but for what the step made itself: a path of its
    /// worktree git does not track that the record of the step's start holds by no spelling - a file, or a directory nothing
    /// of the record lies in - is taken back; one the record holds, in any case or beneath it, and one git tracks or
    /// ignores, is refused, the refusal saying what may be taken back. A write over the step's making stays narrowed, a
    /// ground with no record narrows its deletes whole, every other refusal of a write holds a delete as it holds the write,
    /// and a record of another tree than the agent's is refused where the policy is built.
    /// </summary>
    [Fact]
    public void AStepsWritesNarrowItsDeletes_ButOfWhatItMadeItself()
    {
        using var ground = Ground();
        var start = new AgentStepStart(ground.Worktree, ["old.o", "obj/kept/a.o"]);
        var policy = ground.Policy(writes: ["Makefile"], stepStart: start);

        string Outside(params string[] relative)
            => $"'{Path.GetFullPath(Path.Combine([ground.Worktree, .. relative]))}' is outside the paths this step may write: Makefile, .temp/**";

        Assert.Equal(AgentPolicyAnswer.Allow, policy.Delete("calc.o", untracked: true));
        Assert.Equal(AgentPolicyAnswer.Allow, policy.Delete("out/deps.o", untracked: true));
        Assert.Equal(AgentPolicyAnswer.Allow, policy.Delete("out", untracked: true));
        Assert.Equal(AgentPolicyAnswer.Allow, policy.Delete("Makefile", untracked: false));

        const string WasThere = "this one, or a path in it, was there untracked when the step's run began";
        const string Tracked = "git tracks this one, or ignores it";

        foreach (var (path, untracked, why) in new[]
        {
            (new[] { "old.o" }, true, WasThere),
            (new[] { "OLD.O" }, true, WasThere),
            (new[] { "obj" }, true, WasThere),
            (new[] { "obj", "kept" }, true, WasThere),
            (new[] { "obj", "kept", "a.o" }, true, WasThere),
            (new[] { "calc.o" }, false, Tracked),
            (new[] { "src", "a.c" }, false, Tracked),
        })
        {
            var denied = Assert.IsType<AgentPolicyAnswer.Denied>(policy.Delete(string.Join('/', path), untracked));

            Assert.Equal(("the step's writes", AgentPolicySource.Builtin), (denied.Rule, denied.Source));
            Assert.Equal($"{Outside(path)}; {AgentPolicy.OwnMakingSaid} - and {why}", denied.Reason);
        }

        // A write over what the step made would leave it standing outside the writes: narrowed, in a write's words.
        Assert.Equal(Outside("calc.o"), Assert.IsType<AgentPolicyAnswer.Denied>(policy.Write("calc.o")).Reason);

        // With no record of the step's start nothing is told apart: a delete is narrowed as a write is, in its words.
        Assert.Equal(Outside("calc.o"), Assert.IsType<AgentPolicyAnswer.Denied>(ground.Policy(writes: ["Makefile"]).Delete("calc.o", untracked: true)).Reason);

        // Every other refusal of a write holds a delete of what the step made as it holds the write.
        Assert.Equal(AgentPolicy.GitsOwnRule, Assert.IsType<AgentPolicyAnswer.Denied>(policy.Delete(".git/hooks/pre-commit", untracked: true)).Rule);
        Assert.Equal("Write(.vscode)", Assert.IsType<AgentPolicyAnswer.Denied>(policy.Delete(".vscode/settings.json", untracked: true)).Rule);
        Assert.Equal(
            "Write(gen/**)",
            Assert.IsType<AgentPolicyAnswer.Denied>(ground.Policy(restrictions: [new("Write(gen/**)", AgentPolicySource.Config)], writes: ["Makefile"], stepStart: start).Delete("gen/x.o", untracked: true)).Rule);
        Assert.Equal("the writable roots", Assert.IsType<AgentPolicyAnswer.Denied>(policy.Delete(Path.Combine(ground.Main, "x.o"), untracked: true)).Rule);

        // Outside the worktree the step's writes narrow nothing, a delete as a write.
        Assert.Equal(AgentPolicyAnswer.Allow, policy.Delete(Path.Combine(ground.WorkDirectory, "x.o"), untracked: false));

        // A record of another tree would read its paths against the wrong one.
        Assert.Equal(
            $"the record of the step's start is of '{ground.Main}', and the agent works in '{ground.Worktree}' (Parameter 'ground')",
            Assert.Throws<ArgumentException>(() => ground.Policy(writes: ["Makefile"], stepStart: new AgentStepStart(ground.Main, []))).Message);

        // And it is the worktree's only where the worktree's file system takes the two for one: spelled in another case, it
        // is another tree's where that system tells cases apart, never one by the key a refusal compares by.
        var otherCase = PathCase.OtherCase(ground.Worktree)!;
        var made = Record.Exception(() => ground.Policy(writes: ["Makefile"], stepStart: new AgentStepStart(otherCase, [])));

        Assert.Equal(
            PathCase.Permitting(new PhysicalFileSystem(FilePermissionsFactory.Create()), ground.Worktree) is StringComparison.Ordinal
                ? $"the record of the step's start is of '{otherCase}', and the agent works in '{ground.Worktree}' (Parameter 'ground')"
                : null,
            made?.Message);
    }

    [Fact]
    public void TheReporterReadsItsOneRootAlone_AndNothingElse()
    {
        using var ground = Ground();
        var run = Path.Combine(ground.Main, ".orchestrators", "r1");
        var policy = ground.Policy(reporterRoot: run);

        Assert.Equal(AgentPolicyAnswer.Allow, policy.Read(Path.Combine(run, "flow.json")));

        var denied = Assert.IsType<AgentPolicyAnswer.Denied>(policy.Read(Path.Combine(ground.Main, "README.md")));

        Assert.Equal("the reporter's reads", denied.Rule);
        Assert.Equal(
            $"'{Path.GetFullPath(Path.Combine(ground.Main, "README.md"))}' is outside what this agent may read: {run.Replace('\\', '/')}/**",
            denied.Reason);

        Assert.Equal("the reporter's reads", Assert.IsType<AgentPolicyAnswer.Denied>(policy.Write(Path.Combine(run, "x.md"))).Rule);
        Assert.Equal("the reporter's reads", Assert.IsType<AgentPolicyAnswer.Denied>(policy.Web("https://example.com/x")).Rule);
    }

    /// <summary>
    /// A reporter whose root is given by a link reads it by that name and by the name it resolves to: the path as asked
    /// stands in the root as given, where it lands in where the root resolves. A link inside the root that leads out of it
    /// is still a read of what it points at.
    /// </summary>
    [Fact]
    public void TheReporterReadsItsRootThroughTheLinkItIsGivenBy()
    {
        using var ground = Ground();
        var run = Path.Combine(ground.Main, ".orchestrators", "r1");
        var outside = Path.Combine(ground.Main, "elsewhere");
        var linked = Path.Combine(ground.WorkDirectory, "run");
        Directory.CreateDirectory(run);
        Directory.CreateDirectory(outside);
        TestLinks.OrSkip(() =>
        {
            TestLinks.DirectoryLink(linked, run);
            TestLinks.DirectoryLink(Path.Combine(run, "out"), outside);
        });
        var policy = ground.Policy(reporterRoot: linked);

        Assert.Equal(AgentPolicyAnswer.Allow, policy.Read(linked));
        Assert.Equal(AgentPolicyAnswer.Allow, policy.Read(Path.Combine(linked, "flow.json")));
        Assert.Equal(AgentPolicyAnswer.Allow, policy.Read(Path.Combine(run, "flow.json")));

        var denied = Assert.IsType<AgentPolicyAnswer.Denied>(policy.Read(Path.Combine(linked, "out", "x.md")));

        Assert.Equal("the reporter's reads", denied.Rule);
        Assert.EndsWith($"is outside what this agent may read: {linked.Replace('\\', '/')}/**", denied.Reason, StringComparison.Ordinal);
        Assert.Equal("the reporter's reads", Assert.IsType<AgentPolicyAnswer.Denied>(policy.Read(Path.Combine(ground.Main, "README.md"))).Rule);
    }

    /// <summary>
    /// An address a search's source asks is held to the step's web and its Web(...) rules, and never to webDomains - the
    /// source is the configuration's, asked by the harness - while a result it gives is, as any page the agent reads.
    /// </summary>
    [Fact]
    public void ASourcesAddress_IsHeldToTheWebRules_AndNeverToWebDomains()
    {
        using var ground = Ground();
        var policy = ground.Policy([new("Web(pastebin.com)", AgentPolicySource.Config)], webDomains: ["docs.example.org"]);

        Assert.Equal(AgentPolicyAnswer.Allow, policy.WebSource("https://api.stackexchange.com/2.3/search/excerpts?q=x"));
        Assert.Equal("agentPolicy.webDomains", Assert.IsType<AgentPolicyAnswer.Denied>(policy.Web("https://api.stackexchange.com/2.3/search/excerpts?q=x")).Rule);
        Assert.Equal(AgentPolicyAnswer.Allow, policy.Web("https://docs.example.org/page"));
        Assert.Equal("Web(pastebin.com)", Assert.IsType<AgentPolicyAnswer.Denied>(policy.WebSource("https://www.pastebin.com/raw/1")).Rule);
        Assert.Equal(AgentPolicy.UndecidedRule, Assert.IsType<AgentPolicyAnswer.Denied>(policy.WebSource("http:/\\pastebin.com/raw/1")).Rule);
        Assert.Equal(AgentPolicy.UndecidedRule, Assert.IsType<AgentPolicyAnswer.Denied>(policy.WebSource(" ")).Rule);
        Assert.IsType<AgentPolicyAnswer.Denied>(ground.Policy(web: false).WebSource("https://api.stackexchange.com/"));
    }

    /// <summary>
    /// A page an index's fill reads is held to the step's web and the configuration's Web(...) rules - the run's - and never
    /// to an agent's own list nor webDomains: the index is the repository's, and outlives the step that began its fill.
    /// </summary>
    [Fact]
    public void AnIndexsPage_IsHeldToTheRunsWebRules_AndNoAgentsOwn()
    {
        using var ground = Ground();
        var policy = ground.Policy(
            [new("Web(pastebin.com)", AgentPolicySource.Config), new("Web(developer.mozilla.org)", AgentPolicySource.Agent)],
            webDomains: ["docs.example.org"]);

        Assert.Equal(AgentPolicyAnswer.Allow, policy.WebFill("https://developer.mozilla.org/en-US/docs/Web"));
        Assert.Equal("Web(developer.mozilla.org)", Assert.IsType<AgentPolicyAnswer.Denied>(policy.WebSource("https://developer.mozilla.org/")).Rule);
        Assert.Equal("Web(pastebin.com)", Assert.IsType<AgentPolicyAnswer.Denied>(policy.WebFill("https://www.pastebin.com/raw/1")).Rule);
        Assert.Equal(AgentPolicy.UndecidedRule, Assert.IsType<AgentPolicyAnswer.Denied>(policy.WebFill("http:/\\pastebin.com/raw/1")).Rule);
        Assert.Equal("the web capability", Assert.IsType<AgentPolicyAnswer.Denied>(ground.Policy(web: false).WebFill("https://developer.mozilla.org/")).Rule);
    }

    [Fact]
    public void WebRulesRefuseADomainAndEveryNameUnderIt()
    {
        using var ground = Ground();
        var policy = ground.Policy([new("Web(pastebin.com)", AgentPolicySource.Config)]);

        Assert.Equal(AgentPolicyAnswer.Allow, policy.Web("https://example.com/page"));

        // An address whose slashes after its scheme readers read apart - each finding pastebin.com past them its own way -
        // names no host this can decide.
        foreach (var address in new[] { "http:/\\pastebin.com/raw/1", "HTTP:\\\\pastebin.com/x", "https:pastebin.com/x", "http:///pastebin.com/x", "https://\\pastebin.com/x", "wss:/pastebin.com", "gopher:/pastebin.com:70/_x", "ftps:\\pastebin.com/", "http:pastebin.com", "ws:pastebin.com", "wss:pastebin.com", "ftp:pastebin.com" })
        {
            var undecided = Assert.IsType<AgentPolicyAnswer.Denied>(policy.Web(address));

            Assert.Equal(AgentPolicy.UndecidedRule, undecided.Rule);
            Assert.Contains("spells the slashes after its scheme as readers of an address read apart", undecided.Reason, StringComparison.Ordinal);
        }

        // A host spelled beyond ASCII - full-width letters, an ideographic dot, a soft hyphen, a name of its own language -
        // is mapped by each reader its own way, so it names no host this can decide; its xn-- form does.
        foreach (var address in new[] { "https://\uFF50\uFF41\uFF53\uFF54\uFF45\uFF42\uFF49\uFF4E.com/x", "https://pastebin\u3002com/x", "https://paste\u00ADbin.com/x", "https://b\u00FCcher.de/" })
        {
            var undecided = Assert.IsType<AgentPolicyAnswer.Denied>(policy.Web(address));

            Assert.Equal(AgentPolicy.UndecidedRule, undecided.Rule);
            Assert.Contains("spells its host beyond ASCII, which readers of an address map each their own way", undecided.Reason, StringComparison.Ordinal);
        }

        Assert.Equal(AgentPolicyAnswer.Allow, policy.Web("https://xn--bcher-kva.de/"));

        foreach (var address in new[] { "https://pastebin.com/x", "https://www.pastebin.com/raw/1", "https://PasteBin.com/x" })
        {
            var denied = Assert.IsType<AgentPolicyAnswer.Denied>(policy.Web(address));

            Assert.Equal("Web(pastebin.com)", denied.Rule);
            Assert.EndsWith(", a restriction of agentPolicy.restrictions", denied.Reason, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void WebStarRefusesTheWebWhole()
    {
        using var ground = Ground();
        var policy = ground.Policy([new("Web(*)", AgentPolicySource.Agent)]);

        Assert.Equal("Web(*)", Assert.IsType<AgentPolicyAnswer.Denied>(policy.Web("https://example.com/x")).Rule);
    }

    [Fact]
    public void WebDomainsIsTheAllowListOfEveryRequest()
    {
        using var ground = Ground();
        var policy = ground.Policy(webDomains: ["example.com", "api.example.org"]);

        Assert.Equal(AgentPolicyAnswer.Allow, policy.Web("https://api.example.com/v1"));
        Assert.Equal(AgentPolicyAnswer.Allow, policy.Web("https://example.com"));

        var denied = Assert.IsType<AgentPolicyAnswer.Denied>(policy.Web("https://pastebin.com/x"));

        Assert.Equal("agentPolicy.webDomains", denied.Rule);
        Assert.Equal(AgentPolicySource.Config, denied.Source);
        Assert.Equal("'pastebin.com' is outside webDomains of agentPolicy: example.com, api.example.org", denied.Reason);
    }

    /// <summary>
    /// A step without the web is refused a request, said by the address alone. Red with the sentence the command gate shared,
    /// which named the address twice as what fetches it.
    /// </summary>
    [Fact]
    public void AStepWithoutTheWebIsRefusedARequest()
    {
        using var ground = Ground();
        var policy = ground.Policy(web: false);

        var page = Assert.IsType<AgentPolicyAnswer.Denied>(policy.Web("https://example.com/x"));

        Assert.Equal("the web capability", page.Rule);
        Assert.Equal("'https://example.com/x' is on the web, and this step has no web", page.Reason);
    }

    [Fact]
    public void WebRulesAndDomainsAreReadWhereTheConfigurationIs()
    {
        using var temp = new TempDirectory();
        var store = new JsonConfigStore(new PassThroughFileSystem(new PhysicalFileSystem(FilePermissionsFactory.Create())));
        store.Save(Path.Combine(temp.Path, ".harness-config", "config.json"), new HarnessConfig
        {
            AgentPolicy = new AgentPolicyConfig { Restrictions = ["Web(pastebin..com)"], WebDomains = ["example.com", "no host"] },
        });

        var failure = Assert.Throws<ConfigException>(() => store.Load(Path.Combine(temp.Path, ".harness-config", "config.json")));

        Assert.Contains("agentPolicy.restrictions[0] 'Web(pastebin..com)' does not read:", failure.Message, StringComparison.Ordinal);
        Assert.Contains("agentPolicy.webDomains[1] 'no host' is no domain:", failure.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// An answer allows or denies, and there is no third: no constructor but a private one makes an answer, the copy a
    /// record derived through C#'s open copy constructor would make is refused, and an answer of another kind made past every
    /// constructor is read by every reader as an undecided denial - so nothing runs that was not allowed.
    /// </summary>
    [Fact]
    public void AnAnswer_IsAllowedOrDenied_AndAnyOtherIsReadAsDenied()
    {
        var constructors = typeof(AgentPolicyAnswer).GetConstructors(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

        Assert.Equal(
            new[] { (0, true, false), (1, false, true) },
            constructors.Select(constructor => (constructor.GetParameters().Length, constructor.IsPrivate, constructor.IsFamily)).OrderBy(shape => shape.Length).ToArray());

        var made = Assert.Throws<InvalidOperationException>(() => new ThirdAnswer());
        Assert.Equal("'ThirdAnswer' is no answer of the policy's: an answer allows or denies, and there is no third", made.Message);

        // A denial's own copy is made as ever.
        var denied = new AgentPolicyAnswer.Denied("Run(git push *)", AgentPolicySource.Config, "refused");
        Assert.Equal(new AgentPolicyAnswer.Denied("Run(git push *)", AgentPolicySource.Config, "again"), denied with { Reason = "again" });

        Assert.Null(AgentPolicyAnswer.Allow.Refusal());
        Assert.Same(denied, denied.Refusal());
        Assert.Equal(
            new AgentPolicyAnswer.Denied(AgentPolicy.UndecidedRule, AgentPolicySource.Builtin, "this tool answered 'ThirdAnswer', which neither allows nor denies: it denies what it cannot read"),
            ThirdAnswer.Made().Refusal());
    }

    /// <summary>
    /// Each segment as Windows reads it: a stream's or an attribute's suffix and the trailing dots and spaces gone, a drive
    /// and a relative step kept, a step spelled with a trailing space the step; a short name may be each long name whose
    /// short name it could be, in any case, the hashed form among them, and is read so as every guarded name it may be.
    /// </summary>
    [Fact]
    public void WindowsNames_ReadEachSegmentAsWindowsDoes()
    {
        foreach (var (path, read) in new[]
        {
            (@"C:\r\.git::$INDEX_ALLOCATION\hooks\x", @"C:\r\.git\hooks\x"),
            ("C:/r/.git:$I30:$INDEX_ALLOCATION/hooks/x", "C:/r/.git/hooks/x"),
            ("r/k::$DATA", "r/k"),
            ("r/k:alt", "r/k"),
            ("r/.git. ./k. . .", "r/.git/k"),
            ("r/.git /k", "r/.git/k"),
            ("C:x.", "C:x"),
            ("x:$DATA", "x:$DATA"),
            ("../.. /./x", "../.././x"),
            ("r/.../x", "r/.../x"),
            ("r/:x", "r/:x"),
            ("plain/path", "plain/path"),
        })
        {
            Assert.Equal(read, WindowsNames.Trimmed(path));
        }

        foreach (var (segment, name) in new[]
        {
            ("GIT~1", ".git"), ("git~2", ".git"), ("HARNES~1", ".harness-config"), ("GI3F2A~1", ".git"), ("CONFIG~1.JSO", "config.json"),
            ("PACKAG~1.JSO", "package.json"), ("SECRET~1", ".secrets"),
        })
        {
            Assert.True(WindowsNames.MayShorten(segment, name), $"'{segment}' was not read as '{name}'");
        }

        foreach (var (segment, name) in new[] { ("HEAD~1", ".harness-config"), ("GIT~1", ".github-x.txt"), ("GIT~1.TXT", ".git"), ("HEADER~1", ".git"), ("GIT~X", ".git"), ("GIT", ".git") })
        {
            Assert.False(WindowsNames.MayShorten(segment, name), $"'{segment}' was read as '{name}'");
        }

        Assert.Equal(["/r/GIT~1/x", "/r/.git/x", "/r/.github/x"], WindowsNames.Lengthened("/r/GIT~1/x", [".git", ".github", "runner"]));
        Assert.Equal(["/r/HEAD~1"], WindowsNames.Lengthened("/r/HEAD~1", [".git", ".harness-config"]));
        Assert.Equal(5 * 4 * 4, WindowsNames.Lengthened("/A~1/B~1/C~1", ["a1", "a2", "a3", "a4", "b1", "b2", "b3", "c1", "c2", "c3"]).Count());
    }

    /// <summary>The ground of an agent with a worktree: a main checkout it reads, a worktree and a work directory it writes, the slot of the main checkout, and a Claude Code directory.</summary>
    private static AgentPolicyTree Ground(PlatformId platform = PlatformId.Linux) => new(platform);

    /// <summary>The ground of an agent with a worktree: a main checkout it reads, a worktree it writes, the slot of the main checkout, and a Claude Code directory.</summary>
    private class AgentPolicyTree(PlatformId platform = PlatformId.Linux) : IDisposable
    {
        private readonly TempDirectory _main = new();
        private readonly TempDirectory _claude = new();
        private readonly TempDirectory _worktree = new();
        private readonly TempDirectory _work = new();

        public string Main => _main.Path;

        public string Worktree => _worktree.Path;

        public string WorkDirectory => _work.Path;

        public string Slot => Path.Combine(Main, ".harness-config", "workflows", ".env");

        public string ClaudeDirectory => _claude.Path;

        public AgentPolicy Policy(
            IReadOnlyList<AgentRestriction>? restrictions = null,
            bool worktreeRules = true,
            bool protectedPaths = true,
            bool web = true,
            IReadOnlyList<string>? webDomains = null,
            IReadOnlyList<string>? writes = null,
            string? reporterRoot = null,
            IReadOnlyList<string>? stateDirectories = null,
            string? worktree = null,
            string? workDirectory = null,
            IReadOnlyList<ReadPlace>? credentialPlaces = null,
            AgentStepStart? stepStart = null,
            TreeDirectories? writesTree = null,
            Func<IFileSystem, IFileSystem>? files = null,
            WindowsUserGround? windowsUser = null,
            IReadOnlyList<string>? submodules = null,
            IReadOnlyList<string>? mended = null)
        {
            var ground = PolicyGrounds.Of(
                worktree ?? Worktree,
                [Main],
                [worktree ?? Worktree, workDirectory ?? WorkDirectory],
                [Slot],
                [ClaudeDirectory],
                restrictions ?? [],
                capabilities: web ? null : [AgentCapability.Read, AgentCapability.Write, AgentCapability.Run],
                webDomains: webDomains,
                writes: writes,
                reporterRoot: reporterRoot,
                worktreeRules: worktreeRules,
                protectedPaths: protectedPaths,
                stateDirectories: stateDirectories,
                credentialPlaces: credentialPlaces,
                writesTree: writesTree) with { Submodules = submodules ?? [], MendedSubmodules = mended ?? [] };

            return new(
                (files ?? (inner => new PassThroughFileSystem(inner)))(new PhysicalFileSystem(FilePermissionsFactory.Create())),
                HostDoubles.Platform(platform),
                ground with { StepStart = stepStart, Hidden = ground.Hidden with { WindowsUser = windowsUser ?? WindowsUserGround.None } });
        }

        public void Dispose()
        {
            _main.Dispose();
            _claude.Dispose();
            _worktree.Dispose();
            _work.Dispose();
        }
    }

    /// <summary>A ground whose paths cannot be resolved, so every decision has to deny.</summary>
    private sealed class BrokenGround : AgentPolicyTree
    {
        public AgentPolicy Policy()
            => new(
                new UnresolvablePaths(new PhysicalFileSystem(FilePermissionsFactory.Create())),
                HostDoubles.Platform(),
                PolicyGrounds.Of(
                    Path.Combine(Path.GetTempPath(), "nowhere"),
                    [],
                    [],
                    [],
                    [],
                    []));
    }

    /// <summary>A file system that refuses to look at the links of one file, as one the user may not read refuses.</summary>
    private sealed class RefusesOn(IFileSystem inner, string file) : PassThroughFileSystem(inner)
    {
        public override string ResolveLinks(string path)
            => Path.GetFileName(path) == file ? throw new UnauthorizedAccessException($"'{path}' cannot be looked at") : base.ResolveLinks(path);
    }

    /// <summary>A file system whose links under the ground alone can be read: every other path is undecided, as one is whose links form a cycle.</summary>
    private sealed class UnresolvablePaths(IFileSystem inner) : PassThroughFileSystem(inner)
    {
        public override string ResolveLinks(string path)
            => Path.GetFileName(path) == "nowhere" ? path : throw new IOException("the links form a cycle");
    }
}

/// <summary>
/// A third kind of the policy's answer, as a record derived through the copy constructor C# keeps open to every record
/// would make one - which that constructor refuses to finish; <see cref="Made"/> makes one past every constructor, as no
/// code of the tool's does, so a reader's handling of one can be seen.
/// </summary>
internal sealed record ThirdAnswer : AgentPolicyAnswer
{
    /// <summary>Makes the answer through the copy constructor, which refuses it.</summary>
    public ThirdAnswer()
        : base(Allow)
    {
    }

    /// <summary>One made past every constructor.</summary>
    public static AgentPolicyAnswer Made() => (AgentPolicyAnswer)RuntimeHelpers.GetUninitializedObject(typeof(ThirdAnswer));
}
