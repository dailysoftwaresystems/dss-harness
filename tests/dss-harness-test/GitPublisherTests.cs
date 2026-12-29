using DssHarness.Core.Ci;
using DssHarness.Core.Git;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;
using NSubstitute;

namespace DssHarness.Tests;

/// <summary>
/// What the publishing steps run: the closed list of commands, each given the step's limit else its own and not done
/// past it; a forge's repository read from a remote's address; and the git writes a commit step publishes with, over a
/// real repository: staging by explicit path - each read literally,
/// in as many runs as the command line holds, a removal among them and nothing else - one commit with its message and a
/// sign-off where asked, answering the commit made; unstaging back to HEAD, or out of the index where there is no commit
/// yet; and git's refusal said with its own words as a failed command.
/// </summary>
public sealed class GitPublisherTests
{
    /// <summary>The checkout git's push starts its ssh in, where ssh is asked what it dials.</summary>
    private static readonly string Checkout = Path.Combine(TestHost.TemporaryRoot, "publisher", "checkout");

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// What a stop of ssh's reading of its configuration could not reach or end is said under ssh, by the command line,
    /// once (<see cref="UnreachedSaying"/>).
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhatAStopOfSshsReadingCouldNotReachOrEnd_IsSaidUnderSsh(bool stopped)
    {
        var harness = new HarnessFactory();

        var (said, _) = await UnreachedSaid.ByAsync(
            harness,
            stopped,
            (stop, token) => new SshHostNames(UnreachingRunner.For(stop, _ => HostResults.Ok("hostname github.com\n")), harness.Platform, harness.Output).HostNameAsync("work-gh", Checkout, token));

        Assert.Equal([UnreachedSaid.Warned(SshHostNames.Said, "'ssh -G work-gh'")], said);
    }

    /// <summary>
    /// What is staged is each path named, read literally - a name that would be a pattern stages that file alone - and the
    /// removal of each path named deleted, one the index does not hold left as it is; what is not named stays unstaged.
    /// </summary>
    [Fact]
    public async Task Staging_TakesEachPathNamedLiterally_AndNothingElse()
    {
        using var temp = new TempDirectory();
        var harness = await RepositoryAsync(temp);
        temp.WriteFile("[a].txt", "pattern\n");
        temp.WriteFile("a.txt", "changed\n");
        temp.WriteFile("other.txt", "not named\n");
        File.Delete(temp.Combine("gone.txt"));

        await harness.GitPublisher.StageAsync(temp.Path, ["[a].txt"], ["gone.txt", "never.txt"], null, Token);

        Assert.Equal(["A  [a].txt", " M a.txt", "D  gone.txt", "?? other.txt"], await StatusAsync(harness, temp));
    }

    /// <summary>
    /// More paths than one command line holds are staged, unstaged and staged as removed in as many runs as it takes,
    /// every one of them.
    /// </summary>
    [Fact]
    public async Task ManyPaths_AreStagedAndUnstagedInBatches_EveryOne()
    {
        using var temp = new TempDirectory();
        var harness = await RepositoryAsync(temp);
        var publisher = harness.GitPublisher;
        var paths = Enumerable.Range(0, 450).Select(n => $"many/f{n:D3}.txt").ToList();

        foreach (var path in paths)
        {
            temp.WriteFile(path, path + "\n");
        }

        await publisher.StageAsync(temp.Path, paths, [], null, Token);

        Assert.Equal(450, (await StatusAsync(harness, temp)).Count(line => line.StartsWith("A  many/", StringComparison.Ordinal)));

        await publisher.UnstageAsync(temp.Path, paths, null, Token);

        Assert.Equal(450, (await StatusAsync(harness, temp)).Count(line => line.StartsWith("?? many/", StringComparison.Ordinal)));

        await publisher.StageAsync(temp.Path, paths, [], null, Token);
        await harness.RunGitAsync(temp.Path, ["commit", "--quiet", "-m", "many"], Token);
        Directory.Delete(temp.Combine("many"), recursive: true);

        await publisher.StageAsync(temp.Path, [], paths, null, Token);

        Assert.Equal(450, (await StatusAsync(harness, temp)).Count(line => line.StartsWith("D  many/", StringComparison.Ordinal)));
    }

    /// <summary>
    /// With the hooks off a commit and a push run none, though one stands that would refuse each - as one made between the
    /// decision that none stood and git's start would: git makes both, and neither hook left a trace.
    /// </summary>
    [Fact]
    public async Task WithTheHooksOff_ACommitAndAPush_RunNoHookThatStands()
    {
        using var temp = new TempDirectory();
        using var remote = new TempDirectory();
        var harness = await RepositoryAsync(temp);
        var publisher = harness.GitPublisher;
        await harness.RunGitAsync(remote.Path, ["init", "--quiet", "--bare", "."], Token);
        await harness.RunGitAsync(temp.Path, ["remote", "add", "origin", remote.Path], Token);
        var hooks = Directory.CreateDirectory(temp.Combine(".git", "hooks")).FullName;

        foreach (var name in new[] { "pre-commit", "commit-msg", "pre-push" })
        {
            var hook = Path.Combine(hooks, name);
            await File.WriteAllTextAsync(hook, "#!/bin/sh\ntouch ran\nexit 1\n", Token);

            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(hook, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }
        }

        temp.WriteFile("a.txt", "changed\n");
        temp.WriteFile("message.txt", "subject\n");
        await publisher.StageAsync(temp.Path, ["a.txt"], [], null, Token);

        await Assert.ThrowsAsync<HarnessException>(() => publisher.CommitAsync(temp.Path, temp.Combine("message.txt"), signOff: false, null, null, Token));
        File.Delete(temp.Combine("ran"));

        var started = 0;
        var made = await publisher.CommitAsync(temp.Path, temp.Combine("message.txt"), signOff: false, null, null, Token, hooksOff: true);
        var pushed = await publisher.PushAsync(temp.Path, "origin", made, "work", null, null, Token, () => started++, hooksOff: true);

        Assert.True(pushed);
        Assert.Equal(1, started);
        Assert.Equal(made, (await harness.RunGitAsync(remote.Path, ["--git-dir=.", "rev-parse", "refs/heads/work"], Token)).StandardOutput.Trim());
        Assert.False(File.Exists(temp.Combine("ran")));
    }

    /// <summary>
    /// What signs a commit git makes alone, a program of the person's outside the tree, starts another by its bare name: on
    /// Windows, which looks in the current directory first, never one of the work tree git stands in.
    /// </summary>
    [Fact]
    public async Task AProgramGitStartsAlone_FindsNoOtherByItsBareNameInTheWorkTree()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows looks for a program in the current directory first.");
        using var temp = new TempDirectory();
        using var outside = new TempDirectory();
        var harness = await RepositoryAsync(temp);
        outside.WriteFile("sign.cmd", "@echo off\r\necho begun> \"%~dp0begun\"\r\nplanted\r\nexit /b 1\r\n");
        temp.WriteFile("planted.cmd", $"@echo off\r\necho ran> \"{outside.Combine("ran")}\"\r\n");
        temp.WriteFile("a.txt", "changed\n");
        temp.WriteFile("message.txt", "subject\n");
        await harness.RunGitAsync(temp.Path, ["config", "gpg.program", outside.Combine("sign.cmd").Replace('\\', '/')], Token);
        await harness.RunGitAsync(temp.Path, ["config", "commit.gpgsign", "true"], Token);
        await harness.GitPublisher.StageAsync(temp.Path, ["a.txt"], [], null, Token);

        await Assert.ThrowsAsync<HarnessException>(() => harness.GitPublisher.CommitAsync(temp.Path, temp.Combine("message.txt"), signOff: false, null, null, Token, hooksOff: true));

        Assert.Equal((true, false), (File.Exists(outside.Combine("begun")), File.Exists(outside.Combine("ran"))));
    }

    /// <summary>
    /// git in a repository goes into its submodules by itself, and reads there the submodule's own configuration, in the
    /// modules/ of its git directory, which work over that submodule writes: an fsmonitor, a filter, a diff's program, a hook and
    /// what signs, each leaving a mark, as a plain status there shows. No git of the tool's in the repository starts any: neither
    /// a question of its state nor the staging, commit, branch and push it makes alone.
    /// </summary>
    [Fact]
    public async Task WhatASubmodulesConfigurationNames_IsStartedByNoGitOfTheRepositorys()
    {
        using var temp = new TempDirectory();
        using var library = new TempDirectory();
        using var remote = new TempDirectory();
        using var marks = new TempDirectory();
        var harness = await RepositoryAsync(temp);
        await harness.InitializeGitRepositoryAsync(library.Path, Token);
        library.WriteFile("lib.txt", "one\n");
        library.WriteFile(".gitattributes", "* filter=x diff=x\n");
        await harness.CommitAllAsync(library.Path, "library", Token);
        await harness.RunGitAsync(temp.Path, ["-c", "protocol.file.allow=always", "submodule", "--quiet", "add", library.Path, "lib"], Token);
        await harness.CommitAllAsync(temp.Path, "submodule", Token);
        await harness.RunGitAsync(remote.Path, ["init", "--quiet", "--bare", "."], Token);
        await harness.RunGitAsync(temp.Path, ["remote", "add", "origin", remote.Path], Token);
        var lib = temp.Combine("lib");

        // The library moved on, with a commit of its own and a file changed since at the same length, which only its content tells, before what stands there names anything.
        await harness.RunGitAsync(lib, ["config", "user.name", "Harness Test"], Token);
        await harness.RunGitAsync(lib, ["config", "user.email", "harness@test.invalid"], Token);
        temp.WriteFile(Path.Combine("lib", "lib.txt"), "two\n");
        await harness.CommitAllAsync(lib, "moved", Token);
        temp.WriteFile(Path.Combine("lib", "lib.txt"), "six\n");
        temp.WriteFile("a.txt", "changed\n");
        temp.WriteFile("message.txt", "subject\n");

        string Marking(string name, string then) => $"touch '{marks.Combine(name).Replace('\\', '/')}'; {then}";
        var hooks = Directory.CreateDirectory(marks.Combine("hooks")).FullName;

        foreach (var hook in new[] { "pre-commit", "post-checkout", "post-index-change", "pre-push", "reference-transaction" })
        {
            await File.WriteAllTextAsync(Path.Combine(hooks, hook), $"#!/bin/sh\n{Marking(hook, ":")}\n", Token);

            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(Path.Combine(hooks, hook), UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }
        }

        foreach (var (name, value) in new[]
        {
            ("core.fsmonitor", Marking("fsmonitor", ":")), ("filter.x.clean", Marking("clean", "cat")), ("filter.x.smudge", Marking("smudge", "cat")), ("filter.x.required", "true"),
            ("diff.x.command", Marking("diff", ":")), ("diff.x.textconv", Marking("textconv", "cat")), ("diff.external", Marking("external", ":")),
            ("core.hooksPath", hooks.Replace('\\', '/')), ("core.sshCommand", Marking("ssh", "false")), ("gpg.program", Marking("gpg", "false")), ("commit.gpgsign", "true"),
        })
        {
            await harness.RunGitAsync(temp.Path, ["config", "--file", temp.Combine(".git", "modules", "lib", "config"), name, value], Token);
        }

        string[] Left() => [.. Directory.EnumerateFiles(marks.Path).Select(Path.GetFileName).OfType<string>().Order(StringComparer.Ordinal)];

        // The scene bites: git as the person runs it goes in, and starts them.
        var plain = await harness.ProcessRunner.RunAsync(new ProcessRequest { FileName = "git", Arguments = ["status", "--porcelain"], WorkingDirectory = temp.Path }, Token);
        Assert.Equal(0, plain.ExitCode);
        Assert.Contains("clean", Left());
        Assert.Contains("fsmonitor", Left());
        Array.ForEach(Left(), mark => File.Delete(marks.Combine(mark)));

        var git = harness.GitClient;
        var publisher = harness.GitPublisher;

        async Task Asked(params string[] arguments)
        {
            Assert.True((await git.RunAsync(temp.Path, arguments, cancellationToken: Token)).Succeeded, string.Join(' ', arguments));
            Assert.True(Left() is [], $"git {string.Join(' ', arguments)} started {string.Join(", ", Left())}");
        }

        await Asked("status", "--porcelain");
        await Asked("diff", "--name-only");
        await Asked("diff", "HEAD");
        await Asked("ls-files", "--modified");
        await publisher.OnBranchAsync(temp.Path, "work", made: true, null, Token);
        await publisher.StageAsync(temp.Path, ["a.txt", "lib"], [], null, Token);
        await publisher.UnstageAsync(temp.Path, ["a.txt", "lib"], null, Token);
        await publisher.StageAsync(temp.Path, ["a.txt", "lib"], [], null, Token);
        await Asked("diff", "--cached", "HEAD");
        var made = await publisher.CommitAsync(temp.Path, temp.Combine("message.txt"), signOff: false, null, null, Token, hooksOff: true);
        Assert.True(await publisher.PushAsync(temp.Path, "origin", made, "work", null, null, Token, hooksOff: true));
        await Asked("show", "--stat", "HEAD");

        // With nothing staged git looks further before it says there is nothing to commit.
        await publisher.StageAsync(temp.Path, ["lib"], [], null, Token);
        await Assert.ThrowsAsync<HarnessException>(() => publisher.CommitAsync(temp.Path, temp.Combine("message.txt"), signOff: false, null, null, Token, hooksOff: true));

        Assert.Equal([], Left());
        Assert.Equal(["a.txt", "lib"], (await harness.RunGitAsync(temp.Path, ["diff-tree", "-r", "--name-only", "--no-commit-id", "HEAD"], Token)).StandardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries));
    }

    /// <summary>
    /// What stands where the index holds a submodule is staged as what it is, as git stages it: a file as a file, a symbolic link to another
    /// repository as a link, never as that repository's commit.
    /// </summary>
    [Theory]
    [InlineData(false, "100644")]
    [InlineData(true, "120000")]
    public async Task WhatStandsInASubmodulesPlace_IsStagedAsWhatItIs(bool link, string mode)
    {
        using var temp = new TempDirectory();
        using var library = new TempDirectory();
        var harness = await RepositoryAsync(temp);
        await harness.InitializeGitRepositoryAsync(library.Path, Token);
        library.WriteFile("lib.txt", "one\n");
        await harness.CommitAllAsync(library.Path, "library", Token);
        var at = (await harness.RunGitAsync(library.Path, ["rev-parse", "HEAD"], Token)).StandardOutput.Trim();
        await harness.RunGitAsync(temp.Path, ["config", "core.symlinks", "true"], Token);
        await harness.RunGitAsync(temp.Path, ["update-index", "--add", "--cacheinfo", $"160000,{at},lib"], Token);

        if (link)
        {
            TestLinks.OrSkip(() => Directory.CreateSymbolicLink(temp.Combine("lib"), library.Path));
        }
        else
        {
            temp.WriteFile("lib", "a file\n");
        }

        await harness.GitPublisher.StageAsync(temp.Path, ["lib"], [], null, Token);

        Assert.StartsWith($"{mode} ", (await harness.RunGitAsync(temp.Path, ["ls-files", "--stage", "lib"], Token)).StandardOutput, StringComparison.Ordinal);
    }

    /// <summary>
    /// A commit takes what the index holds, with the message as the file holds it - blank lines at its ends and trailing
    /// blanks dropped, a run of blank lines made one - a sign-off where asked and none where not, and answers the commit it
    /// made.
    /// </summary>
    [Fact]
    public async Task ACommit_TakesTheIndexWithItsMessage_AndAnswersTheCommitMade()
    {
        using var temp = new TempDirectory();
        var harness = await RepositoryAsync(temp);
        var publisher = harness.GitPublisher;
        temp.WriteFile("a.txt", "changed\n");
        temp.WriteFile("message.txt", "\nsubject\n\n\n\nthe body  \n\n");
        await publisher.StageAsync(temp.Path, ["a.txt"], [], null, Token);

        var signed = await publisher.CommitAsync(temp.Path, temp.Combine("message.txt"), signOff: true, null, null, Token);

        Assert.Equal(signed, await harness.GitClient.ResolveCommitAsync(temp.Path, "HEAD", Token));
        Assert.Matches(@"\Asubject\n\nthe body\n\nSigned-off-by: [^\n]+\n\z", await MessageAsync(harness, temp));

        temp.WriteFile("a.txt", "again\n");
        await publisher.StageAsync(temp.Path, ["a.txt"], [], null, Token);
        _ = await publisher.CommitAsync(temp.Path, temp.Combine("message.txt"), signOff: false, null, null, Token);

        Assert.DoesNotContain("Signed-off-by", await MessageAsync(harness, temp), StringComparison.Ordinal);
    }

    /// <summary>
    /// A message's lines that begin with # are its own, kept as written - git drops only blank lines and trailing blanks
    /// from it - even where the repository's configuration would have git strip them as comments.
    /// </summary>
    [Fact]
    public async Task ACommitsMessage_KeepsItsLinesThatBeginWithAHash()
    {
        using var temp = new TempDirectory();
        var harness = await RepositoryAsync(temp);
        var publisher = harness.GitPublisher;
        temp.WriteFile("a.txt", "changed\n");
        temp.WriteFile("message.txt", "fix: the parser\n\n#42 is closed by it   \n\n\n");
        await publisher.StageAsync(temp.Path, ["a.txt"], [], null, Token);
        _ = await harness.RunGitAsync(temp.Path, ["config", "commit.cleanup", "strip"], Token);

        _ = await publisher.CommitAsync(temp.Path, temp.Combine("message.txt"), signOff: false, null, null, Token);

        Assert.Equal("fix: the parser\n\n#42 is closed by it\n", await MessageAsync(harness, temp));
    }

    /// <summary>
    /// A commit git made is never said not made: where its id cannot be read after - git not answering, or finding no room to
    /// start - it is said to stand, its id not read, unfinished (21), so nothing of it is unstaged as a refusal's is.
    /// </summary>
    [Fact]
    public async Task ACommitGitMade_WhoseIdCannotBeRead_IsSaidToStand_NothingUnstaged()
    {
        using var temp = new TempDirectory();
        var harness = await RepositoryAsync(temp);
        var before = await harness.GitClient.ResolveCommitAsync(temp.Path, "HEAD", Token);
        temp.WriteFile("a.txt", "changed\n");
        temp.WriteFile("message.txt", "subject\n");
        var silent = new InterceptingGitClient(harness.GitClient) { ResolveCommitFails = (_, reference) => reference == "HEAD" };
        var commits = new DssHarness.Core.Orchestration.Flow.MainTreeCommits(silent, new GitPublisher(silent, new GhProcess(harness.ProcessRunner, harness.LocalVariables)));

        var said = await Assert.ThrowsAsync<HarnessException>(() => commits.MadeAsync(temp.Path, ["a.txt"], [], temp.Combine("message.txt"), signOff: false, null, null, Token));

        Assert.Equal(HarnessExit.Incomplete, said.ExitCode);
        Assert.StartsWith("git made the commit, which stands, and its id could not be read: ", said.Message, StringComparison.Ordinal);
        Assert.NotEqual(before, await harness.GitClient.ResolveCommitAsync(temp.Path, "HEAD", Token));
        Assert.Equal("subject\n", await MessageAsync(harness, temp));
    }

    /// <summary>git refusing to commit - nothing staged, a hook - is a failed command, said in git's own words.</summary>
    [Fact]
    public async Task GitRefusingToCommit_IsAFailedCommand_InItsOwnWords()
    {
        using var temp = new TempDirectory();
        var harness = await RepositoryAsync(temp);
        temp.WriteFile("message.txt", "subject\n");

        var refused = await Assert.ThrowsAsync<HarnessException>(() => harness.GitPublisher.CommitAsync(temp.Path, temp.Combine("message.txt"), signOff: false, null, null, Token));

        Assert.Equal(HarnessExit.CommandFailed, refused.ExitCode);
        Assert.StartsWith("git did not commit: ", refused.Message, StringComparison.Ordinal);
        Assert.Contains("nothing", refused.Message, StringComparison.Ordinal);

        var unstaged = await Assert.ThrowsAsync<HarnessException>(() => harness.GitPublisher.StageAsync(temp.Path, ["absent.txt"], [], null, Token));

        Assert.Equal(HarnessExit.CommandFailed, unstaged.ExitCode);
        Assert.StartsWith("git could not stage 1 path(s): ", unstaged.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// Unstaging puts the index back at each path as HEAD holds it, leaving the work tree as it is - a removal staged
    /// among it - and, on a branch with no commit yet, takes each path out of the index.
    /// </summary>
    [Fact]
    public async Task Unstaging_PutsTheIndexBackAtHead_OrOutOfTheIndexWhereThereIsNone()
    {
        using var temp = new TempDirectory();
        var harness = await RepositoryAsync(temp);
        var publisher = harness.GitPublisher;
        temp.WriteFile("a.txt", "changed\n");
        temp.WriteFile("new.txt", "new\n");
        File.Delete(temp.Combine("gone.txt"));
        await publisher.StageAsync(temp.Path, ["a.txt", "new.txt"], ["gone.txt"], null, Token);

        await publisher.UnstageAsync(temp.Path, ["a.txt", "new.txt", "gone.txt"], null, Token);

        Assert.Equal([" M a.txt", " D gone.txt", "?? new.txt"], await StatusAsync(harness, temp));
        Assert.Equal("changed\n", File.ReadAllText(temp.Combine("a.txt")));

        using var empty = new TempDirectory();
        await harness.InitializeGitRepositoryAsync(empty.Path, Token);
        empty.WriteFile("first.txt", "first\n");
        await publisher.StageAsync(empty.Path, ["first.txt"], [], null, Token);

        await publisher.UnstageAsync(empty.Path, ["first.txt"], null, Token);

        Assert.Equal(["?? first.txt"], await StatusAsync(harness, empty));
    }

    /// <summary>
    /// Every git command the publisher runs is one of its closed list, begun with that command's own arguments - a push
    /// with one commit to one branch, never forced - and each is given the step's limit where the step says one, else its
    /// own: fifteen minutes for a commit's commands, five for a push. The commit and the push alone run the repository's
    /// hooks; staging and unstaging run none.
    /// </summary>
    [Fact]
    public async Task EveryCommand_IsOneOfTheClosedList_GivenTheStepsLimitElseItsOwn()
    {
        var git = Substitute.For<IGitClient>();
        var asked = new List<(IReadOnlyList<string> Arguments, TimeSpan Limit)>();
        var hooked = new List<string>();

        Task<GitCommandResult> Answer(IReadOnlyList<string> arguments, TimeSpan limit)
        {
            asked.Add((arguments, limit));
            return Task.FromResult(new GitCommandResult(0, arguments.Contains("push") ? "To remote\n*\tabc:refs/heads/work\t[new branch]\nDone\n" : string.Empty, string.Empty));
        }

        git.RunWithinAsync(default!, default!, default, Token).ReturnsForAnyArgs(call => Answer(call.ArgAt<IReadOnlyList<string>>(1), call.ArgAt<TimeSpan>(2)));
        git.RunWithHooksAsync(default!, default!, default, default, default, Token).ReturnsForAnyArgs(call =>
        {
            hooked.Add(call.ArgAt<IReadOnlyList<string>>(1)[0]);
            return Answer(call.ArgAt<IReadOnlyList<string>>(1), call.ArgAt<TimeSpan>(2));
        });
        // 1: something is staged, so the commit is asked.
        git.RunAsync(default!, default!, default, Token).ReturnsForAnyArgs(Task.FromResult(new GitCommandResult(1, string.Empty, string.Empty)));
        git.ResolveCommitAsync(default!, default!, Token).ReturnsForAnyArgs(Task.FromResult<string?>("abc"));
        var publisher = new GitPublisher(git, new GhProcess(Substitute.For<IProcessRunner>(), GitLocalVariables.Fixed([]), _ => null));

        await publisher.StageAsync("/tree", ["a.txt"], ["gone.txt"], null, Token);
        await publisher.UnstageAsync("/tree", ["a.txt"], TimeSpan.FromMinutes(2), Token);
        _ = await publisher.CommitAsync("/tree", "/message.txt", signOff: true, null, null, Token);
        var pushed = await publisher.PushAsync("/tree", "origin", "abc", "work", null, null, Token);
        _ = await publisher.PushAsync("/tree", "origin", "abc", "work", TimeSpan.FromMinutes(2), null, Token);

        Assert.All(asked, call => Assert.Contains(
            PublisherCommands.All,
            command => command.Program == "git" && call.Arguments.Take(command.Leading.Count).SequenceEqual(command.Leading)));
        Assert.Equal(
            [PublisherCommands.CommitLimit, PublisherCommands.CommitLimit, TimeSpan.FromMinutes(2), PublisherCommands.CommitLimit, PublisherCommands.PushLimit, TimeSpan.FromMinutes(2)],
            asked.Select(call => call.Limit));
        Assert.Equal((TimeSpan.FromMinutes(15), TimeSpan.FromMinutes(5)), (PublisherCommands.CommitLimit, PublisherCommands.PushLimit));
        Assert.Equal(["git", "push", "--porcelain", "origin", "abc:refs/heads/work"], ["git", .. asked[^1].Arguments]);
        Assert.Equal(["/message.txt", "-s"], asked[3].Arguments.Skip(PublisherCommands.Commit.Leading.Count));
        Assert.True(pushed);
        Assert.Equal(11, PublisherCommands.All.Count);
        Assert.Equal(["commit", "push", "push"], hooked);
    }

    /// <summary>
    /// A push reads the line of the branch it pushed, whatever else git pushed beside it - tags a configuration follows -
    /// and answers whether that branch moved; git saying it pushed and naming no line of the branch fails it (20).
    /// </summary>
    [Fact]
    public async Task APush_ReadsTheLineOfItsBranch_AndOneItDoesNotNameFails()
    {
        var git = Substitute.For<IGitClient>();
        git.RunWithHooksAsync(default!, default!, default, default, default, Token).ReturnsForAnyArgs(
            Task.FromResult(new GitCommandResult(0, "To remote\n*\trefs/tags/v1:refs/tags/v1\t[new tag]\n=\tabc:refs/heads/work\t[up to date]\nDone\n", string.Empty)),
            Task.FromResult(new GitCommandResult(0, "To remote\nDone\n", string.Empty)));
        var publisher = new GitPublisher(git, new GhProcess(Substitute.For<IProcessRunner>(), GitLocalVariables.Fixed([]), _ => null));

        var moved = await publisher.PushAsync("/tree", "origin", "abc", "work", null, null, Token);
        var unnamed = await Assert.ThrowsAsync<HarnessException>(() => publisher.PushAsync("/tree", "origin", "abc", "work", null, null, Token));

        Assert.False(moved);
        Assert.Equal((HarnessExit.CommandFailed, "git said it pushed abc to origin, and named no line of 'work' in what it pushed: To remote\nDone"), (unnamed.ExitCode, unnamed.Message));
    }

    /// <summary>
    /// A command that did not finish within its limit is not done (21), saying which, its limit and that what it may have
    /// written before it was ended is not known; asked again, it may finish.
    /// </summary>
    [Fact]
    public async Task ACommandPastItsLimit_IsNotDone_SayingWhatItLeftUndone()
    {
        var git = Substitute.For<IGitClient>();
        git.RunAsync(default!, default!, default, Token).ReturnsForAnyArgs(Task.FromResult(new GitCommandResult(1, string.Empty, string.Empty)));
        git.RunWithinAsync(default!, default!, default, Token).ReturnsForAnyArgs(Task.FromResult(new GitCommandResult(-1, string.Empty, string.Empty, TimedOut: true)));
        git.RunWithHooksAsync(default!, default!, default, default, default, Token).ReturnsForAnyArgs(Task.FromResult(new GitCommandResult(-1, string.Empty, string.Empty, TimedOut: true)));
        var publisher = new GitPublisher(git, new GhProcess(Substitute.For<IProcessRunner>(), GitLocalVariables.Fixed([]), _ => null));

        var push = await Assert.ThrowsAsync<HarnessException>(() => publisher.PushAsync("/tree", "origin", "abc", "work", TimeSpan.FromSeconds(90), null, Token));
        var commit = await Assert.ThrowsAsync<HarnessException>(() => publisher.CommitAsync("/tree", "/message.txt", signOff: false, null, null, Token));
        var stage = await Assert.ThrowsAsync<HarnessException>(() => publisher.StageAsync("/tree", ["a.txt"], [], null, Token));

        Assert.Equal((HarnessExit.Incomplete, "git push --porcelain did not finish within 90 s, so whether abc reached origin's 'work' is not known: asked again, it may finish."), (push.ExitCode, push.Message));
        Assert.Equal((HarnessExit.Incomplete, "git commit --cleanup=whitespace -F did not finish within 15 minutes, so whether it committed is not known: asked again, it may finish."), (commit.ExitCode, commit.Message));
        Assert.Equal((HarnessExit.Incomplete, "git --literal-pathspecs add -- did not finish within 15 minutes, so which of 1 path(s) git got to stage is not known: asked again, it may finish."), (stage.ExitCode, stage.Message));
    }

    /// <summary>
    /// The repository on a forge a remote's address names, as the forge's tool takes it - host, owner and name, the user
    /// and .git left out, and the port but a web address's - of every form git writes one in, an address over ssh said
    /// so - its scp-like form as git reads one, a host in brackets among it, a port in its brackets ssh's, a drive's name a path's where git runs on
    /// Windows and a host's elsewhere, a port as its transport reads it (+22 git's 22); none of a path on the machine git runs on, a file address, a path
    /// from an ssh server's root, an address of more or fewer parts than an owner and a name, or a web port no web client reads. Red where the port's digits
    /// are read a second time, git's +22 refused (GitRemotes.ForgeAddress, GitAddress.PortRead).
    /// </summary>
    [Theory]
    [InlineData("https://github.com/acme/widgets.git", false, "github.com/acme/widgets", false)]
    [InlineData("https://user@github.example.com:8443/acme/widgets/", false, "github.example.com:8443/acme/widgets", false)]
    [InlineData("http://[::1]:8080/acme/widgets", false, "[::1]:8080/acme/widgets", false)]
    [InlineData("ssh://git@github.com:22/acme/widgets.git", false, "github.com/acme/widgets", true)]
    [InlineData("ssh://git@github.com:+22/acme/widgets.git", false, "github.com/acme/widgets", true)]
    [InlineData("git+ssh://git@github.com/acme/widgets.git", false, "github.com/acme/widgets", true)]
    [InlineData("ssh://git@[::1]:2222/acme/widgets", false, "[::1]/acme/widgets", true)]
    [InlineData("git://github.com:9418/acme/widgets", false, "github.com/acme/widgets", false)]
    [InlineData("git@github.com:acme/widgets.git", false, "github.com/acme/widgets", true)]
    [InlineData("work-gh:acme/widgets", false, "work-gh/acme/widgets", true)]
    [InlineData("git@[::1]:acme/widgets", false, "[::1]/acme/widgets", true)]
    [InlineData("[github.com:22]:acme/widgets", false, "github.com/acme/widgets", true)]
    [InlineData("C:acme/widgets", false, "C/acme/widgets", true)]
    [InlineData("git@server:/acme/widgets", false, null, false)]
    [InlineData("C:acme/widgets", true, null, false)]
    [InlineData("https://github.com:x/acme/widgets", false, null, false)]
    [InlineData("https://[::1/acme/widgets", false, null, false)]
    [InlineData("C:\\repos\\widgets", true, null, false)]
    [InlineData("C:\\repos\\widgets", false, null, false)]
    [InlineData("C:/repos/acme/widgets", true, null, false)]
    [InlineData("C:/acme/widgets", true, null, false)]
    [InlineData("C:/acme/widgets", false, null, false)]
    [InlineData("/srv/git:acme/widgets", false, null, false)]
    [InlineData("ftps://example.com/acme/widgets.git", false, null, false)]
    [InlineData("/srv/git/acme/widgets.git", false, null, false)]
    [InlineData("../acme/widgets", false, null, false)]
    [InlineData("file:///srv/acme/widgets.git", false, null, false)]
    [InlineData("https://dev.azure.com/acme/project/_git/widgets", false, null, false)]
    [InlineData("https://github.com/acme", false, null, false)]
    [InlineData("https://github.com/acme/.git", false, null, false)]
    public void AForgesRepository_IsReadFromItsRemotesAddress_OnTheSystemGitRunsOn(string url, bool windows, string? repository, bool overSsh)
    {
        var address = GitRemotes.ForgeAddress(url, new SaidPlatform(windows ? PlatformId.Windows : PlatformId.Linux));

        Assert.Equal((repository, overSsh), (address?.Repository, address?.OverSsh ?? false));
    }

    /// <summary>
    /// The host an address over ssh reaches is the one ssh's configuration names it, read as ssh would dial it and
    /// dialing nothing - a forge's ssh-only host named as the forge's own, as its tool names it; none where ssh is not
    /// here, did not say, or the host would read as an option of ssh's. ssh is asked where git's push starts the ssh that
    /// dials it, the checkout, so a PATH entry that is no whole path finds the ssh git runs. Red where ssh starts wherever
    /// this process stands (SshHostNames.HostNameAsync).
    /// </summary>
    [Fact]
    public async Task AHostOverSsh_IsTheOneSshsConfigurationNamesIt()
    {
        var requests = new List<ProcessRequest>();
        var runner = Substitute.For<IProcessRunner>();
        runner.Locate("ssh").Returns(HostDoubles.Found("ssh"));
        runner.RunAsync(Arg.Do<ProcessRequest>(requests.Add), Token).ReturnsForAnyArgs(
            Task.FromResult(new ProcessResult(0, "user git\r\nhostname github.example.com\r\nport 22\r\n", string.Empty, TimeSpan.Zero, TimedOut: false)),
            Task.FromResult(new ProcessResult(0, "user git\nhostname SSH.github.com\nport 443\n", string.Empty, TimeSpan.Zero, TimedOut: false)),
            Task.FromResult(new ProcessResult(255, string.Empty, "Bad configuration option", TimeSpan.Zero, TimedOut: false)));
        var hosts = new SshHostNames(runner, new SaidPlatform(PlatformId.Linux));

        var aliased = await hosts.HostNameAsync("work-gh", Checkout, Token);
        var throughTheWebsPort = await hosts.HostNameAsync("github.com", Checkout, Token);
        var unsaid = await hosts.HostNameAsync("work-gh", Checkout, Token);
        var option = await hosts.HostNameAsync("-oProxyCommand=x", Checkout, Token);
        runner.Locate("ssh").Returns(HostDoubles.Missing("ssh"));
        var noSsh = await hosts.HostNameAsync("work-gh", Checkout, Token);

        Assert.Equal(("github.example.com", "github.com", null, null, null), (aliased, throughTheWebsPort, unsaid, option, noSsh));
        Assert.Equal(3, requests.Count);
        Assert.Equal(["-G", "--", "work-gh"], requests[0].Arguments);
        Assert.All(requests, request => Assert.Equal<(TimeSpan?, string?)>((null, Checkout), (request.Timeout, request.WorkingDirectory)));
    }

    /// <summary>
    /// Where a push goes is what ssh makes of the address, asked with its user and port as git gives them: another server, another port, the hosts on the way; a command of its own,
    /// or no answer, says that it cannot be told, and nothing is said where ssh reaches the server the address names.
    /// </summary>
    /// <param name="address">The address git pushes to.</param>
    /// <param name="answer">What ssh says of it; null where it fails.</param>
    /// <param name="asked">What ssh is asked; null where it is not.</param>
    /// <param name="told">What a person is told.</param>
    [Theory]
    [InlineData("git@forge.example:o/n.git", "hostname forge.example\nport 22\n", "-G -- git@forge.example", null)]
    [InlineData("git@forge.example:o/n.git", "hostname Other.example\nport 22\n", "-G -- git@forge.example", "your ssh configuration sends its push to Other.example")]
    [InlineData("forge.example:o/n.git", "hostname forge.example\nport 2222\n", "-G -- forge.example", "your ssh configuration sends its push to port 2222 of forge.example")]
    [InlineData("ssh://git@forge.example:2222/o/n", "hostname forge.example\nport 2222\n", "-G -p 2222 -- git@forge.example", null)]
    [InlineData("ssh://git@forge.example:2222/o/n", "hostname other.example\nport 2222\n", "-G -p 2222 -- git@forge.example", "your ssh configuration sends its push to port 2222 of other.example")]
    [InlineData("ssh://git@ssh.github.com:443/o/n", "hostname ssh.github.com\nport 443\n", "-G -p 443 -- git@ssh.github.com", null)]
    [InlineData("git@github.com:o/n.git", "hostname ssh.github.com\nport 443\n", "-G -- git@github.com", null)]
    [InlineData("git@forge.example:o/n.git", "hostname forge.example\nport 22\nproxyjump gate.example\n", "-G -- git@forge.example", "your ssh configuration sends its push by way of gate.example")]
    [InlineData("git@forge.example:o/n.git", "hostname other.example\nport 22\nproxycommand nc %h %p\n", "-G -- git@forge.example", "your ssh configuration sends its push to other.example through a command of its own (ProxyCommand), so which server it reaches cannot be told")]
    [InlineData("git@forge.example:o/n.git", null, "-G -- git@forge.example", SshHostNames.Untold)]
    [InlineData("git@-forge:o/n.git", "hostname forge.example\n", null, SshHostNames.Untold)]
    [InlineData("https://forge.example/o/n.git", "hostname other.example\n", null, null)]
    public async Task WhereSshTakesAPush_IsTold_WhereItIsNotTheServerTheAddressNames(string address, string? answer, string? asked, string? told)
    {
        var requests = new List<ProcessRequest>();
        var runner = Substitute.For<IProcessRunner>();
        runner.Locate("ssh").Returns(HostDoubles.Found("ssh"));
        runner.RunAsync(Arg.Do<ProcessRequest>(requests.Add), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(answer is null ? new ProcessResult(255, string.Empty, "Bad configuration option", TimeSpan.Zero, TimedOut: false) : HostResults.Ok(answer)));

        Assert.Equal(told, await new SshHostNames(runner, new SaidPlatform(PlatformId.Linux)).LeadsAsync(address, Checkout, Token));
        Assert.Equal(asked is null ? [] : [asked], requests.Select(request => string.Join(' ', request.Arguments)));
        Assert.All(requests, request => Assert.Equal(Checkout, request.WorkingDirectory));
    }

    /// <summary>
    /// The ssh asked is the one git calls: a command of the environment, else of git's configuration, else the program <c>GIT_SSH</c> names, else on Windows the one git brings
    /// along, whichever of them names a bare <c>ssh</c>; a command only a shell reads, and one that is no OpenSSH, is asked nothing, and it is told so.
    /// </summary>
    /// <param name="variables">The environment's, as <c>NAME=value</c>.</param>
    /// <param name="configured">git's <c>core.sshCommand</c>; null where it has none.</param>
    /// <param name="windows">Whether git runs on Windows.</param>
    /// <param name="started">The command started; null where none is.</param>
    /// <param name="variant">git's <c>ssh.variant</c>; null where it has none.</param>
    [Theory]
    [InlineData("GIT_SSH_COMMAND=ssh -F given", "ssh -F configured", false, "ssh -F given -G -- git@forge.example")]
    [InlineData("GIT_SSH=/opt/ssh", "ssh -F 'a b'", false, "ssh -F a b -G -- git@forge.example")]
    [InlineData("GIT_SSH=/opt/ssh", null, false, "/opt/ssh -G -- git@forge.example")]
    [InlineData(null, "ssh -F \"$HOME/x\"", false, null)]
    [InlineData(null, null, false, "ssh -G -- git@forge.example")]
    [InlineData(null, null, true, "<git's>ssh.exe -G -- git@forge.example")]
    [InlineData("GIT_SSH_COMMAND=ssh -i key", null, true, "<git's>ssh.exe -i key -G -- git@forge.example")]
    [InlineData(null, "ssh.exe -i key", true, "<git's>ssh.exe -i key -G -- git@forge.example")]
    [InlineData("GIT_SSH=ssh", null, true, "<git's>ssh.exe -G -- git@forge.example")]
    [InlineData(null, "C:/other/ssh.exe", true, "C:/other/ssh.exe -G -- git@forge.example")]
    [InlineData("GIT_SSH=C:\\putty\\TortoisePlink.exe", null, true, null)]
    [InlineData(null, "/opt/plink -batch", false, null)]
    [InlineData("GIT_SSH_VARIANT=simple", "/opt/dial", false, null)]
    [InlineData(null, "/opt/dial", false, null, "simple")]
    [InlineData(null, "/opt/dial", false, "/opt/dial -G -- git@forge.example", "auto")]
    public async Task TheSshAsked_IsTheOneGitCalls(string? variables, string? configured, bool windows, string? started, string? variant = null)
    {
        var given = variables?.Split('=', 2);
        var root = Path.Combine(Path.GetTempPath(), "git");
        var git = Substitute.For<IGitClient>();
        git.RunAsync(Checkout, Arg.Any<IReadOnlyList<string>>(), cancellationToken: Token).Returns(call => Task.FromResult(
            call.Arg<IReadOnlyList<string>>() is ["--exec-path"] ? new GitCommandResult(0, Path.Combine(root, "ucrt64", "libexec", "git-core") + "\n", string.Empty)
            : (call.Arg<IReadOnlyList<string>>()[^1] == "ssh.variant" ? variant : configured) is { } set ? new GitCommandResult(0, set + "\n", string.Empty) : new GitCommandResult(1, string.Empty, string.Empty)));
        var requests = new List<ProcessRequest>();
        var runner = Substitute.For<IProcessRunner>();
        runner.Locate(Arg.Any<string>()).Returns(call => HostDoubles.Found(call.Arg<string>()));
        runner.RunAsync(Arg.Do<ProcessRequest>(requests.Add), Arg.Any<CancellationToken>()).Returns(Task.FromResult(HostResults.Ok("hostname forge.example\nport 22\n")));
        var hosts = new SshHostNames(runner, new SaidPlatform(windows ? PlatformId.Windows : PlatformId.Linux), git: git, variable: name => given?[0] == name ? given[1] : null);

        Assert.Equal(started is null ? SshHostNames.Untold : null, await hosts.LeadsAsync("git@forge.example:o/n.git", Checkout, Token));
        Assert.Equal(
            started is null ? [] : [started.Replace("<git's>", Path.Combine(root, "usr", "bin") + Path.DirectorySeparatorChar, StringComparison.Ordinal)],
            requests.Select(request => $"{request.FileName} {string.Join(' ', request.Arguments)}"));
    }

    /// <summary>What a person approved covers the same place alone, and the server the address names where they were told that ssh had not said.</summary>
    [Fact]
    public void AnApproval_CoversThePlaceShown_AndTheAddressesOwnServerWhereSshHadNotSaid()
    {
        var plain = new DssHarness.Core.Orchestration.Flow.FlowSubmodule("lib", "forge.example/o/n");
        var (moved, untold) = (plain with { Ssh = "your ssh configuration sends its push to other.example" }, plain with { Ssh = SshHostNames.Untold });

        Assert.Equal([true, false, false], new[] { plain, moved, untold }.Select(plain.Covers));
        Assert.Equal([false, true, false], new[] { plain, moved, untold }.Select(moved.Covers));
        Assert.Equal([true, false, true], new[] { plain, moved, untold }.Select(untold.Covers));
    }

    /// <summary>
    /// ssh a look could not place is asked, never taken for missing; where its start then finds none there is no host
    /// ssh's configuration names, as where it is known missing - whoever asks goes on without it, never failing on it. Red
    /// where the look's not-established verdict is taken for missing (SshHostNames' precheck), or where the start's
    /// failure is let through (UnplacedStarts).
    /// </summary>
    [Fact]
    public async Task ASshALookCannotPlace_IsAsked_AndAStartThatFindsNoneNamesNoHost()
    {
        var requests = new List<ProcessRequest>();
        var runner = Substitute.For<IProcessRunner>();
        runner.Locate("ssh").Returns(HostDoubles.Unplaced("ssh"));
        runner.RunAsync(Arg.Do<ProcessRequest>(requests.Add), Arg.Any<CancellationToken>()).Returns(Task.FromException<ProcessResult>(new ExecutableNotFoundException("ssh")));

        var named = await new SshHostNames(runner, new SaidPlatform(PlatformId.Linux)).HostNameAsync("work-gh", Checkout, Token);

        Assert.Null(named);
        Assert.Equal(["-G", "--", "work-gh"], Assert.Single(requests).Arguments);
    }

    /// <summary>
    /// ssh is waited for until it says, with no time of the code's own: a configuration whose <c>Match exec</c> runs a
    /// slow program of the person's is read to its end, the wait told every five minutes while it lasts, and its answer
    /// taken once it comes. A number of the code's own would have refused a person's slow configuration as no answer.
    /// </summary>
    [Fact]
    public async Task SshDashG_IsWaitedAndTold()
    {
        var clock = new TimerClock();
        var said = new TaskCompletionSource<ProcessResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var requests = new List<ProcessRequest>();
        var told = new List<string>();
        var runner = Substitute.For<IProcessRunner>();
        runner.Locate("ssh").Returns(HostDoubles.Found("ssh"));
        runner.RunAsync(Arg.Do<ProcessRequest>(requests.Add), Arg.Any<CancellationToken>()).Returns(said.Task);
        var output = Substitute.For<DssHarness.Core.Output.IHarnessOutput>();
        output.Info(SshHostNames.Said, Arg.Do<string>(told.Add));

        var asked = new SshHostNames(runner, new SaidPlatform(PlatformId.Linux), output, clock).HostNameAsync("work-gh", Checkout, Token);

        await clock.WaitingAsync().WaitAsync(ClockDrive.Within, Token);

        for (var tellings = 0; tellings < 3; tellings++)
        {
            clock.Advance(DssHarness.Core.Waiting.Waits.SaidEvery);
            await clock.WaitingAsync().WaitAsync(ClockDrive.Within, Token);
        }

        said.SetResult(new ProcessResult(0, "user git\nhostname github.example.com\n", string.Empty, TimeSpan.FromMinutes(15), TimedOut: false));

        Assert.Equal("github.example.com", await asked.WaitAsync(ClockDrive.Within, Token));
        Assert.Null(Assert.Single(requests).Timeout);
        Assert.Equal(
            [
                "has waited 5m00s for ssh -G work-gh to say the host it dials",
                "has waited 10m00s for ssh -G work-gh to say the host it dials",
                "has waited 15m00s for ssh -G work-gh to say the host it dials",
            ],
            told);
    }

    /// <summary>
    /// The branch's open pull request is found however many forks opened one from a branch of the same name: the forge's
    /// tool lists only as many as it is asked for, so a list that comes back full without the repository's own is asked
    /// for again, twice as long, until it holds it - here the 1,500th of 2,000 - and a list shorter than asked is every one
    /// there is. One list of the tool's own length would have answered that none was open, and opened a second.
    /// </summary>
    [Fact]
    public async Task TheBranchsOpenPullRequest_IsFoundAmongTwoThousand()
    {
        var open = Enumerable.Range(1, 2_000)
            .Select(number => $$"""{"number":{{number}},"url":"https://github.com/acme/widgets/pull/{{number}}","isCrossRepository":{{(number == 1_500 ? "false" : "true")}}}""")
            .ToList();
        var asked = new List<int>();
        var runner = Substitute.For<IProcessRunner>();
        runner.Locate(GhProcess.Executable).Returns(HostDoubles.Found(GhProcess.Executable));
        runner.RunAsync(Arg.Any<ProcessRequest>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            var arguments = call.Arg<ProcessRequest>().Arguments;
            var at = arguments.ToList().IndexOf("--limit");

            // The tool's own length where none is asked, as gh lists thirty.
            var most = at < 0 ? 30 : int.Parse(arguments[at + 1], System.Globalization.CultureInfo.InvariantCulture);
            asked.Add(most);

            return Task.FromResult(new ProcessResult(0, $"[{string.Join(',', open.Take(most))}]", string.Empty, TimeSpan.Zero, TimedOut: false));
        });
        var publisher = new GitPublisher(new HarnessFactory().GitClient, new GhProcess(runner, GitLocalVariables.Fixed([]), _ => null));
        var target = new GitPullRequestTarget("github.com/acme/widgets", "main", "work");

        var found = await publisher.FindPullRequestAsync(Path.GetTempPath(), target, null, Token);

        Assert.Equal(new GitPullRequest(1_500, "https://github.com/acme/widgets/pull/1500"), found);
        Assert.Equal([100, 200, 400, 800, 1_600], asked);

        // A list shorter than asked is the whole of it: none of the repository's own among it is none open.
        open[1_499] = open[1_499].Replace("\"isCrossRepository\":false", "\"isCrossRepository\":true", StringComparison.Ordinal);
        asked.Clear();

        Assert.Null(await publisher.FindPullRequestAsync(Path.GetTempPath(), target, null, Token));
        Assert.Equal([100, 200, 400, 800, 1_600, 3_200], asked);
    }

    /// <summary>A branch that only names another is one branch of the remote's, at its commit; the default is what HEAD names, and none where HEAD names a commit.</summary>
    [Fact]
    public async Task ARemotesBranches_AreEachReadOnce_WhereOneOnlyNamesAnother()
    {
        using var temp = new TempDirectory();
        var harness = await RepositoryAsync(temp);
        File.WriteAllText(Path.Combine(temp.Path, "one.txt"), "one\n");
        await harness.CommitAllAsync(temp.Path, "one", Token);
        await harness.RunGitAsync(temp.Path, ["branch", "-M", "trunk"], Token);
        await harness.RunGitAsync(temp.Path, ["symbolic-ref", "refs/heads/master", "refs/heads/trunk"], Token);
        var at = (await harness.RunGitAsync(temp.Path, ["rev-parse", "HEAD"], Token)).StandardOutput.Trim();

        var heads = await harness.GitPublisher.HeadsAsync(temp.Path, ".", Token);
        Assert.Equal([("master", at), ("trunk", at)], heads.Branches.OrderBy(head => head.Key, StringComparer.Ordinal).Select(head => (head.Key, head.Value)));
        Assert.Equal("trunk", heads.Default);

        await harness.RunGitAsync(temp.Path, ["checkout", "--quiet", "--detach"], Token);
        Assert.Null((await harness.GitPublisher.HeadsAsync(temp.Path, ".", Token)).Default);
    }

    /// <summary>
    /// A commit's pull request is one that holds it: the forge's search answers one whose text speaks of it too, merged among them, which is taken for none. One whose
    /// branch ends at the commit comes before one that went on; a fork's is none.
    /// </summary>
    [Fact]
    public async Task ACommitsPullRequest_IsOneThatHoldsIt_NeverOneThatSpeaksOfIt()
    {
        var commit = new string('a', 40);
        List<string> listed = [];

        static string Request(int number, string ends, string holds, bool fork = false)
            => $$"""{"url":"https://forge.example/pull/{{number}}","state":"MERGED","headRefName":"b{{number}}","headRefOid":"{{ends}}","commits":[{"oid":"{{holds}}"},{"oid":"{{ends}}"}],"mergeCommit":{"oid":"m{{number}}"},"isCrossRepository":{{(fork ? "true" : "false")}}}""";

        var runner = Substitute.For<IProcessRunner>();
        runner.Locate(GhProcess.Executable).Returns(HostDoubles.Found(GhProcess.Executable));
        runner.RunAsync(Arg.Any<ProcessRequest>(), Arg.Any<CancellationToken>()).Returns(_ => Task.FromResult(new ProcessResult(0, $"[{string.Join(',', listed)}]", string.Empty, TimeSpan.Zero, TimedOut: false)));
        var publisher = new GitPublisher(new HarnessFactory().GitClient, new GhProcess(runner, GitLocalVariables.Fixed([]), _ => null));

        async Task<string?> OfAsync() => (await publisher.PullRequestOfAsync(Path.GetTempPath(), "forge.example/team/lib", commit, Token))?.Merged;

        listed = [Request(1, "other", "another"), Request(2, commit, commit, fork: true)];
        Assert.Null(await OfAsync());
        listed.Add(Request(3, "later", commit));
        Assert.Equal("m3", await OfAsync());
        listed.Add(Request(4, commit, commit));
        Assert.Equal("m4", await OfAsync());
    }

    /// <summary>
    /// The forge's tool is started in the directory of the tool's own it is given, named the repository it answers for,
    /// with git told to look for no repository above that directory: a git started as it is - the real git, in a
    /// directory inside a work tree - finds none, where one started there without that finds the work tree's; so no git
    /// the forge's tool runs reads, or waits on, a repository a work may have written.
    /// </summary>
    [Fact]
    public async Task TheForgesTool_IsStartedInADirectoryOfTheToolsOwn_WhereGitFindsNoRepository()
    {
        using var temp = new TempDirectory();
        var harness = await RepositoryAsync(temp);
        var own = Directory.CreateDirectory(Path.Combine(temp.Path, "state", "step")).FullName;
        var requests = new List<ProcessRequest>();
        var runner = Substitute.For<IProcessRunner>();
        runner.Locate(GhProcess.Executable).Returns(HostDoubles.Found(GhProcess.Executable));
        runner.RunAsync(Arg.Do<ProcessRequest>(requests.Add), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new ProcessResult(0, "[]", string.Empty, TimeSpan.Zero, TimedOut: false)));
        var publisher = new GitPublisher(harness.GitClient, new GhProcess(runner, GitLocalVariables.Fixed([]), _ => null));

        Assert.Null(await publisher.FindPullRequestAsync(own, new GitPullRequestTarget("github.com/acme/widgets", "main", "work"), null, Token));

        var started = Assert.Single(requests);
        Assert.Equal(own, started.WorkingDirectory);
        Assert.Equal(["--repo", "github.com/acme/widgets"], started.Arguments.Skip(PublisherCommands.FindPullRequest.Leading.Count).Take(2));

        var apart = await harness.ProcessRunner.RunAsync(
            new ProcessRequest { FileName = "git", Arguments = ["rev-parse", "--git-dir"], WorkingDirectory = own, Environment = started.Environment },
            Token);
        var within = await harness.ProcessRunner.RunAsync(new ProcessRequest { FileName = "git", Arguments = ["rev-parse", "--git-dir"], WorkingDirectory = own }, Token);

        Assert.Equal(128, apart.ExitCode);
        Assert.True(within.Succeeded, within.StandardError);
    }

    /// <summary>A repository with <c>a.txt</c> and <c>gone.txt</c> committed.</summary>
    private static async Task<HarnessFactory> RepositoryAsync(TempDirectory temp)
    {
        var harness = new HarnessFactory();
        await harness.InitializeGitRepositoryAsync(temp.Path, Token);
        temp.WriteFile("a.txt", "one\n");
        temp.WriteFile("gone.txt", "two\n");
        await harness.CommitAllAsync(temp.Path, "files", Token);
        return harness;
    }

    /// <summary>The repository's status, a line each as <c>git status --porcelain</c> prints it, in git's order.</summary>
    private static async Task<IReadOnlyList<string>> StatusAsync(HarnessFactory harness, TempDirectory temp)
        => [.. (await harness.RunGitAsync(temp.Path, ["status", "--porcelain", "--untracked-files=all"], Token)).StandardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries).Where(line => !line.EndsWith("message.txt", StringComparison.Ordinal))];

    /// <summary>The message of HEAD, whole.</summary>
    private static async Task<string> MessageAsync(HarnessFactory harness, TempDirectory temp)
        => (await harness.RunGitAsync(temp.Path, ["log", "-1", "--format=%B"], Token)).StandardOutput.TrimEnd('\n') + "\n";
}
