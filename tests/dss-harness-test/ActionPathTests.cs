using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;
using DssHarness.Core.Runners;

namespace DssHarness.Tests;

/// <summary>
/// Which files above an action make a directory an action: one rule (ActionPath.RefuseNesting), which the one reader of an
/// action (<see cref="ActionPath.Resolve"/>) looks up where it reads the action - the tree's actions directory,
/// or a commit's .harness-config written out (<see cref="DssHarness.Core.Repository.CommittedHarness"/>).
/// </summary>
public sealed class ActionPathTests
{
    private const string Steps = "steps:\n  - name: build\n    run: [[cmake, --build, build]]\n";

    /// <summary>
    /// The one reader of an action refuses one inside a directory that is itself an action by any file the one rule names - its
    /// parent's, or one further up, by either extension - naming the file it found; a directory that only groups actions,
    /// carrying no file of its own name, holds one the reader reads.
    /// </summary>
    [Theory]
    [InlineData("a/b/b.yml", "b")]
    [InlineData("a/a.yaml", "a")]
    public void AnActionInsideAnother_IsRefusedByTheOneReader_ByTheOneRule(string own, string name)
    {
        using var temp = new TempDirectory();
        var actions = temp.Combine("actions");
        var fileSystem = new PhysicalFileSystem(FilePermissionsFactory.Create());
        var comparison = new HostPlatform().PathComparison;

        temp.WriteFile(Path.Combine("actions", "a", "b", "c", "c.yml"), Steps);
        temp.WriteFile(Path.Combine("actions", "g", "c", "c.yml"), Steps);

        Assert.EndsWith(Path.Combine("g", "c", "c.yml"), ActionPath.Resolve(ActionsAt.Tree(actions), "g/c/c.yml", fileSystem, comparison), StringComparison.Ordinal);
        Assert.EndsWith(Path.Combine("a", "b", "c", "c.yml"), ActionPath.Resolve(ActionsAt.Tree(actions), "a/b/c/c.yml", fileSystem, comparison), StringComparison.Ordinal);

        temp.WriteFile(Path.Combine(["actions", .. own.Split('/')]), Steps);

        var refused = Assert.Throws<HarnessException>(() => ActionPath.Resolve(ActionsAt.Tree(actions), "a/b/c/c.yml", fileSystem, comparison));
        var file = Path.Combine([fileSystem.ResolveLinks(Path.GetFullPath(actions)), .. own.Split('/')]);

        Assert.Equal(HarnessExit.ConfigInvalid, refused.ExitCode);
        Assert.Equal(
            $"A runner's action 'a/b/c/c.yml' is inside '{name}', which is itself an action: '{file}' is there. "
                + "An action owns its directory and everything beside its file belongs to it, so one cannot contain another. "
                + "Directories that only group actions carry no file of their own name.",
            refused.Message);
    }

    /// <summary>
    /// An action whose walk failed is answered by the one rule of a failed walk: links that lead round to themselves are the
    /// configuration's own fault (12), in the walk's own words; a walk the disk would not give is a file failure the harness
    /// met (16), never the configuration's.
    /// </summary>
    [Fact]
    public void AnActionWhoseWalkFailed_IsTheConfigurationsOnlyWhereItsLinksLeadNowhere()
    {
        using var temp = new TempDirectory();
        var actions = temp.Combine("actions");
        var inner = new PhysicalFileSystem(FilePermissionsFactory.Create());
        var comparison = new HostPlatform().PathComparison;

        temp.WriteFile(Path.Combine("actions", "round", "round.yml"), Steps);
        temp.WriteFile(Path.Combine("actions", "held", "held.yml"), Steps);

        var fileSystem = new FailedWalks(inner);
        var round = Assert.Throws<HarnessException>(() => ActionPath.Resolve(ActionsAt.Tree(actions), "round/round.yml", fileSystem, comparison));
        var held = Assert.Throws<HarnessException>(() => ActionPath.Resolve(ActionsAt.Tree(actions), "held/held.yml", fileSystem, comparison));

        Assert.Equal(
            (HarnessExit.ConfigInvalid, $"A runner's action 'round/round.yml' could not be resolved inside '{actions}': {FailedWalks.Round.Message}"),
            (round.ExitCode, round.Message));
        Assert.Equal(
            (HarnessExit.FileFailed, $"A runner's action 'held/held.yml' could not be resolved inside '{actions}': {FailedWalks.Why}."),
            (held.ExitCode, held.Message));
    }

    /// <summary>
    /// The runners' actions are checked together, every problem of the configuration's own listed (12); a walk the disk would
    /// not give ends the check as it came (16), never re-coded as one more problem of the configuration's.
    /// </summary>
    [Fact]
    public void TheRunnersActions_ListOnlyTheConfigurationsProblems_AFileFailureGoesOnAsItCame()
    {
        using var temp = new TempDirectory();
        var actions = temp.Combine("actions");
        var fileSystem = new FailedWalks(new PhysicalFileSystem(FilePermissionsFactory.Create()));
        var comparison = new HostPlatform().PathComparison;

        temp.WriteFile(Path.Combine("actions", "round", "round.yml"), Steps);
        temp.WriteFile(Path.Combine("actions", "held", "held.yml"), Steps);

        var listed = Assert.Throws<HarnessException>(() => ActionPath.RequireResolvable(
            [new("make", "make/make.yml"), new("round", "round/round.yml")], ActionsAt.Tree(actions), fileSystem, comparison));
        var raised = Assert.Throws<HarnessException>(() => ActionPath.RequireResolvable(
            [new("make", "make/make.yml"), new("held", "held/held.yml")], ActionsAt.Tree(actions), fileSystem, comparison));

        Assert.Equal(HarnessExit.ConfigInvalid, listed.ExitCode);
        Assert.StartsWith("2 runner action(s) could not be read:", listed.Message, StringComparison.Ordinal);
        Assert.Equal(
            (HarnessExit.FileFailed, $"A runner's action 'held/held.yml' could not be resolved inside '{actions}': {FailedWalks.Why}."),
            (raised.ExitCode, raised.Message));
    }

    /// <summary>
    /// An action file the disk would not let be looked at may be there: a file failure the harness met (16), saying why -
    /// never said not to exist, which would send the person to write one that is there.
    /// </summary>
    [Fact]
    public void AnActionFileThatCouldNotBeLookedAt_EndsInTheCodeOfAFileFailure_NeverAsNotThere()
    {
        using var temp = new TempDirectory();
        var actions = temp.Combine("actions");
        var inner = new PhysicalFileSystem(FilePermissionsFactory.Create());

        temp.WriteFile(Path.Combine("actions", "make", "make.yml"), Steps);

        var file = inner.ResolveLinks(Path.GetFullPath(Path.Combine(actions, "make", "make.yml")));
        var failure = Assert.Throws<HarnessException>(
            () => ActionPath.Resolve(ActionsAt.Tree(actions), "make/make.yml", new Unlooked(inner, file), new HostPlatform().PathComparison));

        Assert.Equal((HarnessExit.FileFailed, $"'{file}' could not be looked at: {Unlooked.Why}"), (failure.ExitCode, failure.Message));
    }

    /// <summary>
    /// An action of a name the system takes no file by, one too long, does not exist: the configuration's own fault (12), as a
    /// name nothing is at is - never a file the disk would not give. Nothing is there, and the look refuses the name on every
    /// system alike. Red where the look's refusal of the name is read as a look that failed.
    /// </summary>
    [Fact]
    public void AnActionOfANameTheSystemRefuses_DoesNotExist_AndIsTheConfigurationsFault()
    {
        using var temp = new TempDirectory();
        var actions = temp.Combine("actions");
        var inner = new PhysicalFileSystem(FilePermissionsFactory.Create());

        Directory.CreateDirectory(Path.Combine(actions, "make"));

        var file = inner.ResolveLinks(Path.GetFullPath(Path.Combine(actions, "make", "make.yml")));
        var refused = Assert.Throws<HarnessException>(() => ActionPath.Resolve(
            ActionsAt.Tree(actions), "make/make.yml", new LookRaising(inner, file, new PathTooLongException("the name is longer than this system holds.")), new HostPlatform().PathComparison));

        Assert.Equal((HarnessExit.ConfigInvalid, $"'{file}' does not exist."), (refused.ExitCode, refused.Message));
    }

    /// <summary>The real file system, but that the walk of an action named round leads round, and one named held is not given.</summary>
    private sealed class FailedWalks(IFileSystem inner) : PassThroughFileSystem(inner)
    {
        /// <summary>Why the disk would not give the walk.</summary>
        public const string Why = "the disk would not give the link";

        /// <summary>The walk that leads round to itself.</summary>
        public static readonly LinkCycleException Round = new("round.yml", "round.yml");

        public override string ResolveLinks(string path) => Path.GetFileName(path) switch
        {
            "round.yml" => throw Round,
            "held.yml" => throw new IOException(Why + "."),
            _ => base.ResolveLinks(path),
        };
    }

    /// <summary>The real file system, but that the file at <c>file</c> could not be looked at: neither said there nor told apart.</summary>
    private sealed class Unlooked(IFileSystem inner, string file) : PassThroughFileSystem(inner)
    {
        /// <summary>Why it could not be looked at.</summary>
        public const string Why = "access to the path is denied";

        public override bool FileExists(string path) => path != file && base.FileExists(path);

        public override PathKind KindOf(string path) => path == file ? throw new UnauthorizedAccessException(Why + ".") : base.KindOf(path);
    }
}
