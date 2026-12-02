using DssHarness.Core.Agents.Policy;
using DssHarness.Core.Git;

namespace DssHarness.Tests;

/// <summary>
/// The classing of every verb a git of the tool's runs by what it opens, by one owner (<see cref="AgentPolicy"/>): the
/// questions, asked over a pinned tree's mirror; the verbs that open no name of the work tree, run where asked; and the
/// writers of the tree or its index - three lists that share no verb, that hold every verb the policy's own lists of git's
/// state and index writers hold, each in the class of what it opens, and of git's own commands alone. Each list is held
/// whole, so a verb that moves from one class to another, or comes or goes, is a decision a test sees.
/// </summary>
public sealed class GitVerbClassesTests
{
    /// <summary>The three classes share no verb, and each verb is one of git's own commands.</summary>
    [Fact]
    public void TheThreeClasses_ShareNoVerb_AndEachIsOneOfGitsOwnCommands()
    {
        string[] all = [.. AgentPolicy.GitTreeQuestions, .. AgentPolicy.GitTreelessVerbs, .. AgentPolicy.GitTreeWriters];

        Assert.Equal(all.Length, all.Distinct(StringComparer.Ordinal).Count());
        Assert.Empty(all.Except(AgentPolicy.GitCommands, StringComparer.Ordinal));
    }

    /// <summary>
    /// Every verb that writes the index is a writer, and every state-writing verb is a writer or one that opens no name of
    /// the work tree: the policy's own lists are classed, never a second list beside them.
    /// </summary>
    [Fact]
    public void ThePolicysOwnVerbs_AreEachClassed_AsWhatTheyOpen()
    {
        Assert.Empty(AgentPolicy.GitIndexVerbs.Except(AgentPolicy.GitTreeWriters, StringComparer.Ordinal));
        Assert.Empty(AgentPolicy.GitStateVerbs.Except([.. AgentPolicy.GitTreeWriters, .. AgentPolicy.GitTreelessVerbs], StringComparer.Ordinal));
        Assert.Equal(AgentPolicy.GitIndexVerbs, AgentPolicy.GitTreeWriters.Take(AgentPolicy.GitIndexVerbs.Count));
    }

    /// <summary>The questions, whole.</summary>
    [Fact]
    public void TheQuestions_AreTheseVerbs()
        => Assert.Equal(
            ["status", "ls-files", "diff", "diff-files", "diff-index", "blame", "annotate", "grep", "check-ignore", "check-attr", "hash-object", "cat-file", "log"],
            AgentPolicy.GitTreeQuestions);

    /// <summary>The verbs that open no name of the work tree, whole.</summary>
    [Fact]
    public void TheTreelessVerbs_AreTheseVerbs()
        => Assert.Equal(
            [
                "version", "rev-parse", "config", "ls-tree", "merge-base", "rev-list", "for-each-ref", "symbolic-ref", "update-ref",
                "count-objects", "index-pack", "pack-objects", "mktree", "credential", "remote", "fetch", "ls-remote", "push", "init",
                "worktree", "merge-file", "unpack-file", "branch", "tag", "gc", "maintenance", "prune", "repack", "pack-refs", "reflog",
                "refs", "replace", "notes", "fast-import", "replay",
            ],
            AgentPolicy.GitTreelessVerbs);

    /// <summary>The writers of the tree or its index, whole.</summary>
    [Fact]
    public void TheTreeWriters_AreTheseVerbs()
        => Assert.Equal(
            [
                "add", "stage", "rm", "mv", "apply", "update-index", "commit", "checkout", "checkout-index", "switch", "restore", "reset",
                "clean", "stash", "merge", "rebase", "cherry-pick", "revert", "pull", "am", "bisect", "submodule", "sparse-checkout",
                "read-tree", "filter-branch", "history",
            ],
            AgentPolicy.GitTreeWriters);

    /// <summary>
    /// A command's class is its verb's, read past git's own options - a setting given with <c>-c</c>, a pathspec's magic
    /// turned off, a git directory named - and a command whose verb is in no list, or that names none, has none.
    /// </summary>
    [Fact]
    public void ACommandsClass_IsItsVerbs_ReadPastGitsOwnOptions()
    {
        Assert.Equal(GitVerbKind.Question, GitMirrors.KindOf(["-c", "core.quotePath=false", "--literal-pathspecs", "status", "--porcelain"]));
        Assert.Equal(GitVerbKind.Treeless, GitMirrors.KindOf(["--git-dir=/r/.git", "unpack-file", "abc"]));
        Assert.Equal(GitVerbKind.Writer, GitMirrors.KindOf(["--literal-pathspecs", "add", "--", "status"]));
        Assert.Null(GitMirrors.KindOf(["whatchanged"]));
        Assert.Null(GitMirrors.KindOf(["-c", "a.b=c"]));
        Assert.Null(GitMirrors.KindOf([]));
        Assert.True(GitMirrors.IsQuestion(["log", "--name-status"]));
        Assert.False(GitMirrors.IsQuestion(["rev-parse", "HEAD"]));
    }
}
