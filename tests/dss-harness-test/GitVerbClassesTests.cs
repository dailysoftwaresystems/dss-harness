using DssHarness.Core.Agents.Policy;
using DssHarness.Core.Git;

namespace DssHarness.Tests;

/// <summary>
/// The classing of every verb a git of the tool's runs by what it opens, by one owner (<see cref="AgentPolicy"/>): the
/// questions, asked over a pinned tree's mirror with a copy of its index; the verbs that read the git directory alone,
/// asked over the mirror of it; the verbs that open no name of the work tree of their own and may write the git directory,
/// run over the mirror as a writer is; and the writers of the tree or its index - four lists that share no verb, that hold
/// every verb the policy's own lists of git's state and index writers hold, each in the class of what it opens, and of
/// git's own commands alone - and the forms of a question that read no name of the work tree. Each list is held whole, so a
/// verb that moves from one class to another, or comes or goes, is a decision a test sees.
/// </summary>
public sealed class GitVerbClassesTests
{
    /// <summary>The four classes share no verb, and each verb is one of git's own commands; a question's reading forms are a question's.</summary>
    [Fact]
    public void TheFourClasses_ShareNoVerb_AndEachIsOneOfGitsOwnCommands()
    {
        string[] all = [.. AgentPolicy.GitTreeQuestions, .. AgentPolicy.GitTreelessReaders, .. AgentPolicy.GitTreelessVerbs, .. AgentPolicy.GitTreeWriters];

        Assert.Equal(all.Length, all.Distinct(StringComparer.Ordinal).Count());
        Assert.Empty(all.Except(AgentPolicy.GitCommands, StringComparer.Ordinal));
        Assert.Empty(AgentPolicy.GitReadingForms.Keys.Except(AgentPolicy.GitTreeQuestions, StringComparer.Ordinal));
        Assert.Empty(AgentPolicy.GitWritingForms.Keys.Except(AgentPolicy.GitTreeQuestions, StringComparer.Ordinal));
    }

    /// <summary>The forms of a question that write objects into the repository's store, whole: each verb's option.</summary>
    [Fact]
    public void TheWritingForms_AreTheseOptions()
        => Assert.Equal(new[] { KeyValuePair.Create("hash-object", 'w') }, AgentPolicy.GitWritingForms.ToArray());

    /// <summary>
    /// Every verb that writes the index is a writer, and every state-writing verb is a writer or one that opens no name of
    /// the work tree and may write the git directory - never one that writes nothing: the policy's own lists are classed,
    /// never a second list beside them.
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

    /// <summary>The verbs that read the git directory alone, whole.</summary>
    [Fact]
    public void TheTreelessReaders_AreTheseVerbs()
        => Assert.Equal(
            ["version", "rev-parse", "ls-tree", "merge-base", "rev-list", "for-each-ref", "count-objects", "ls-remote"],
            AgentPolicy.GitTreelessReaders);

    /// <summary>The verbs that open no name of the work tree of their own and may write the git directory, whole.</summary>
    [Fact]
    public void TheTreelessVerbs_AreTheseVerbs()
        => Assert.Equal(
            [
                "config", "symbolic-ref", "update-ref", "index-pack", "pack-objects", "mktree", "credential", "remote", "fetch", "push",
                "init", "worktree", "merge-file", "unpack-file", "branch", "tag", "gc", "maintenance", "prune", "repack", "pack-refs",
                "reflog", "refs", "replace", "notes", "fast-import", "replay",
            ],
            AgentPolicy.GitTreelessVerbs);

    /// <summary>
    /// What the command line of each verb that opens no name of the work tree of its own names for it to open, whole: each
    /// such verb's options whose value is a name, whether its operands are names, which of its words name repositories by
    /// git's own grammar - the operand, how git looks it up, the options that take a value as the next word, those that
    /// reach every remote and those that take each operand for a configured remote or group alone, what git reaches where
    /// none names one, whether it pushes, and its subcommands that reach one - whether every form opens the tree, and the
    /// options that let its input name what it opens - each verb one that reads the git directory alone or may write it.
    /// </summary>
    [Fact]
    public void TheNamingForms_AreTheseForms()
    {
        Assert.Empty(AgentPolicy.GitNamingForms.Keys.Except([.. AgentPolicy.GitTreelessReaders, .. AgentPolicy.GitTreelessVerbs], StringComparer.Ordinal));
        Assert.Equal(
            [
                "config: --file -f",
                "fast-import: --import-marks --import-marks-if-exists --export-marks --export-pack-edges unweighed --allow-unsafe-features",
                "fetch: repository operand 0 remote-or-group valued --upload-pack -j --jobs --depth --shallow-since --shallow-exclude --deepen "
                    + "--submodule-prefix --recurse-submodules-default --refmap -o --server-option --negotiation-tip --filter all --all "
                    + "configured-by --multiple -m unnamed fetch",
                "index-pack: -o operands",
                "init: always",
                "ls-remote: repository operand 0 remote valued --upload-pack --exec --sort -o --server-option unnamed fetch",
                "maintenance: --config-file",
                "merge-file: operands",
                "notes: --file -F",
                "pack-objects: operands",
                "push: --repo repository operand 0 remote-or-group valued --receive-pack --exec -o --push-option --recurse-submodules unnamed push push",
                "remote: repository add (operand 1 address valued -t --track -m --master) prune (operands 0.. remote) set-head (operand 0 remote) "
                    + "show (operands 0.. remote) update (operands 0.. configured unnamed update)",
                "rev-parse: --resolve-git-dir",
                "tag: --file -F",
                "unpack-file: always",
                "worktree: always",
            ],
            AgentPolicy.GitNamingForms.OrderBy(form => form.Key, StringComparer.Ordinal).Select(form => Said(form.Key, form.Value)));

        static string Said(string verb, GitNamedForm form)
        {
            List<string> parts = [.. form.Options];

            if (form.Operands)
            {
                parts.Add("operands");
            }

            if (form.Repository is { } repository)
            {
                parts.Add($"repository {Grammar(repository)}");
            }

            if (form.Always)
            {
                parts.Add("always");
            }

            if (form.Unweighed is { } unweighed)
            {
                parts.Add("unweighed");
                parts.AddRange(unweighed);
            }

            return $"{verb}: {string.Join(' ', parts)}";
        }

        static string Grammar(GitRepositoryWords words)
        {
            List<string> parts = [];

            if (words.Subcommands is { } subcommands)
            {
                parts.AddRange(subcommands.OrderBy(one => one.Key, StringComparer.Ordinal).Select(one => $"{one.Key} ({Grammar(one.Value)})"));
            }
            else
            {
                parts.Add(words.Every ? $"operands {words.At}.." : $"operand {words.At}");
                parts.Add(words.Lookup switch
                {
                    GitWordLookup.Remote => "remote",
                    GitWordLookup.RemoteOrGroup => "remote-or-group",
                    GitWordLookup.Configured => "configured",
                    _ => "address",
                });
            }

            if (words.Valued.Count > 0)
            {
                parts.Add("valued");
                parts.AddRange(words.Valued);
            }

            if (words.All is { } all)
            {
                parts.Add("all");
                parts.AddRange(all);
            }

            if (words.Configured is { } configured)
            {
                parts.Add("configured-by");
                parts.AddRange(configured);
            }

            if (words.Unnamed is not GitRemoteDefault.None)
            {
                parts.Add($"unnamed {words.Unnamed.ToString().ToLowerInvariant()}");
            }

            if (words.Push)
            {
                parts.Add("push");
            }

            return string.Join(' ', parts);
        }
    }

    /// <summary>The forms of a question that read no name of the work tree, whole: each verb's options, every one of them.</summary>
    [Fact]
    public void TheReadingForms_AreTheseOptions()
    {
        Assert.Equal(["cat-file", "ls-files"], AgentPolicy.GitReadingForms.Keys.Order(StringComparer.Ordinal).ToArray());
        Assert.Equal(
            ["-t", "-s", "-e", "-p", "--batch", "--batch=", "--batch-check", "--batch-check=", "--batch-command", "--batch-command=", "--batch-all-objects", "--buffer", "--unordered", "-z", "-Z", "--allow-unknown-type"],
            AgentPolicy.GitReadingForms["cat-file"]);
        Assert.Equal(
            ["-s", "--stage", "-c", "--cached", "-z", "-t", "--full-name", "--abbrev", "--abbrev=", "--deduplicate", "--sparse", "--error-unmatch"],
            AgentPolicy.GitReadingForms["ls-files"]);
    }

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
    /// turned off, a git directory named - a question in a form whose every option is one its reading forms list, an option
    /// that takes a value by its start, a reader, and one with any other option, or no verb of them, a question; and a command
    /// whose verb is in no list, or that names none, has none. What writes nothing is a question or a reader.
    /// </summary>
    [Fact]
    public void ACommandsClass_IsItsVerbs_ReadPastGitsOwnOptions()
    {
        Assert.Equal(GitVerbKind.Question, GitMirrors.KindOf(["-c", "core.quotePath=false", "--literal-pathspecs", "status", "--porcelain"]));
        Assert.Equal(GitVerbKind.Reader, GitMirrors.KindOf(["rev-parse", "HEAD"]));
        Assert.Equal(GitVerbKind.Reader, GitMirrors.KindOf(["-c", "a.b=c", "cat-file", "-p", "HEAD:a.txt"]));
        Assert.Equal(GitVerbKind.Reader, GitMirrors.KindOf(["cat-file", "--batch-check=%(objectname)"]));
        Assert.Equal(GitVerbKind.Reader, GitMirrors.KindOf(["ls-files", "-s", "-z", "--", "-o"]));
        Assert.Equal(GitVerbKind.Reader, GitMirrors.KindOf(["ls-files", "-c", "--abbrev=8", "--full-name"]));
        Assert.Equal(GitVerbKind.Question, GitMirrors.KindOf(["cat-file", "--textconv", "HEAD:a.txt"]));
        Assert.Equal(GitVerbKind.Question, GitMirrors.KindOf(["cat-file", "--batch-checkx"]));
        Assert.Equal(GitVerbKind.Question, GitMirrors.KindOf(["ls-files", "-o"]));
        Assert.Equal(GitVerbKind.Question, GitMirrors.KindOf(["ls-files", "--format=%(eolinfo:worktree)"]));
        Assert.Equal(GitVerbKind.Question, GitMirrors.KindOf(["ls-files", "-s", "--modified"]));
        Assert.Equal(GitVerbKind.Treeless, GitMirrors.KindOf(["--git-dir=/r/.git", "unpack-file", "abc"]));
        Assert.Equal(GitVerbKind.Writer, GitMirrors.KindOf(["--literal-pathspecs", "add", "--", "status"]));
        Assert.Equal(GitVerbKind.Writer, GitMirrors.KindOf(["hash-object", "--no-filters", "-w", "--stdin-paths"]));
        Assert.Equal(GitVerbKind.Writer, GitMirrors.KindOf(["-c", "a.b=c", "hash-object", "-tw", "blob", "a.txt"]));
        Assert.Equal(GitVerbKind.Question, GitMirrors.KindOf(["hash-object", "-w", "--stdin-paths"], ownObjects: true));
        Assert.Equal(GitVerbKind.Question, GitMirrors.KindOf(["hash-object", "--stdin", "--path=w"]));
        Assert.Equal(GitVerbKind.Question, GitMirrors.KindOf(["hash-object", "--", "-w"]));
        Assert.False(GitMirrors.WritesNothing(["hash-object", "-w", "a.txt"]));
        Assert.Null(GitMirrors.KindOf(["whatchanged"]));
        Assert.Null(GitMirrors.KindOf(["-c", "a.b=c"]));
        Assert.Null(GitMirrors.KindOf([]));
        Assert.True(GitMirrors.IsQuestion(["log", "--name-status"]));
        Assert.False(GitMirrors.IsQuestion(["rev-parse", "HEAD"]));
        Assert.False(GitMirrors.IsQuestion(["ls-files", "-s"]));
        Assert.True(GitMirrors.WritesNothing(["ls-files", "-s"]));
        Assert.True(GitMirrors.WritesNothing(["rev-parse", "HEAD"]));
        Assert.True(GitMirrors.WritesNothing(["status"]));
        Assert.False(GitMirrors.WritesNothing(["fetch"]));
        Assert.False(GitMirrors.WritesNothing(["add", "."]));
        Assert.False(GitMirrors.WritesNothing(["whatchanged"]));
    }
}
