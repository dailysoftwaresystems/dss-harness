using DssHarness.Core.Git;

namespace DssHarness.Tests;

/// <summary>
/// The classing of every verb a git of the tool's runs by what it opens, by one owner (<see cref="GitVerbClasses"/>): the
/// questions, asked over a pinned tree's mirror with a copy of its index; the verbs that read the git directory alone,
/// asked over the mirror of it; the verbs that open no name of the work tree of their own and may write the git directory,
/// run over the mirror as a writer is; and the writers of the tree or its index - four lists that share no verb, that hold
/// every verb git's state and index writers are, each in the class of what it opens, and of git's own commands alone -
/// and the forms of a question that read no name of the work tree. Each list is held whole, so a verb that moves from one
/// class to another, or comes or goes, is a decision a test sees.
/// </summary>
public sealed class GitVerbClassesTests
{
    /// <summary>
    /// Git's state-writing verbs: the verbs that move a worktree's HEAD or write what the repository holds beside it - its
    /// refs and the store that holds them, objects, configuration, remotes and worktrees, its experimental history
    /// rewriters (<c>history</c>, <c>replay</c>) among them - which the classes hold each in the class of what it opens.
    /// </summary>
    private static readonly string[] GitsStateVerbs =
    [
        "commit", "stash", "reset", "clean", "checkout", "switch", "restore", "rebase", "merge", "cherry-pick", "revert", "pull", "push", "am", "worktree", "branch", "tag", "update-ref", "config", "gc",
        "bisect", "symbolic-ref", "filter-branch", "fast-import", "replace", "notes", "reflog", "remote", "submodule", "sparse-checkout", "read-tree", "prune", "repack", "pack-refs", "maintenance",
        "history", "replay", "refs",
    ];

    /// <summary>
    /// git's own commands, as git 2.55 lists its builtins and its main commands (<c>git --list-cmds=builtins,main</c>) -
    /// its porcelain, its ancillary and interacting commands, its plumbing, its internal helpers and its experimental
    /// commands - with the helpers git runs under its own name: every verb of the classes is one of them. The list is the
    /// test's own rather than asked of a git: git's listing of its commands is internal to git and no stable interface.
    /// </summary>
    private static readonly string[] GitsCommands =
    [
        "add", "am", "annotate", "apply", "archimport", "archive", "backfill", "bisect", "blame", "branch", "bugreport", "bundle",
        "cat-file", "check-attr", "check-ignore", "check-mailmap", "check-ref-format", "checkout", "checkout--worker", "checkout-index",
        "cherry", "cherry-pick", "citool", "clean", "clone", "column", "commit", "commit-graph", "commit-tree", "config",
        "count-objects", "credential", "credential-cache", "credential-cache--daemon", "credential-store", "cvsexportcommit",
        "credential-wincred", "cvsimport", "cvsserver", "daemon", "describe", "diagnose", "diff", "diff-files", "diff-index", "diff-pairs", "diff-tree",
        "difftool", "difftool--helper", "fast-export", "fast-import", "fetch", "fetch-pack", "filter-branch", "fmt-merge-msg",
        "for-each-ref", "for-each-repo", "format-patch", "format-rev", "fsck", "fsck-objects", "fsmonitor--daemon", "gc", "get-tar-commit-id",
        "gitk", "gitweb", "grep", "gui", "gui--askpass", "gui--askyesno", "hash-object", "help", "history", "hook", "http-backend", "http-fetch", "http-push",
        "imap-send", "index-pack", "init", "init-db", "instaweb", "interpret-trailers", "last-modified", "log", "ls-files",
        "ls-remote", "ls-tree", "mailinfo", "mailsplit", "maintenance", "merge", "merge-base", "merge-file", "merge-index",
        "merge-octopus", "merge-one-file", "merge-ours", "merge-recursive", "merge-recursive-ours", "merge-recursive-theirs",
        "merge-resolve", "merge-subtree", "merge-tree", "mergetool", "mergetool--lib", "mktag", "mktree", "multi-pack-index", "mv",
        "name-rev", "notes", "p4", "pack-objects", "pack-redundant", "pack-refs", "patch-id", "pickaxe", "prune", "prune-packed", "pull",
        "push", "quiltimport", "range-diff", "read-tree", "rebase", "receive-pack", "reflog", "refs", "remote", "remote-ext",
        "remote-fd", "remote-ftp", "remote-ftps", "remote-http", "remote-https", "repack", "replace", "replay", "repo",
        "request-pull", "rerere", "reset", "restore", "rev-list", "rev-parse", "revert", "rm", "scalar", "send-email", "send-pack",
        "sh-i18n", "sh-i18n--envsubst", "sh-setup", "shell", "shortlog", "show", "show-branch", "show-index", "show-ref",
        "sparse-checkout", "stage", "stash", "status", "stripspace", "submodule", "submodule--helper", "subtree", "survey", "svn",
        "switch", "symbolic-ref", "tag", "unpack-file", "unpack-objects", "update-index", "update-ref", "update-server-info",
        "upload-archive", "upload-archive--writer", "upload-pack", "url-parse", "var", "verify-commit", "verify-pack", "verify-tag", "version",
        "web--browse", "whatchanged", "worktree", "write-tree",
    ];

    /// <summary>The four classes share no verb, and each verb is one of git's own commands; a question's reading forms are a question's.</summary>
    [Fact]
    public void TheFourClasses_ShareNoVerb_AndEachIsOneOfGitsOwnCommands()
    {
        string[] all = [.. GitVerbClasses.TreeQuestions, .. GitVerbClasses.TreelessReaders, .. GitVerbClasses.TreelessVerbs, .. GitVerbClasses.TreeWriters];

        Assert.Equal(all.Length, all.Distinct(StringComparer.Ordinal).Count());
        Assert.Empty(all.Except(GitsCommands, StringComparer.Ordinal));
        Assert.Empty(GitVerbClasses.ReadingForms.Keys.Except(GitVerbClasses.TreeQuestions, StringComparer.Ordinal));
        Assert.Empty(GitVerbClasses.WritingForms.Keys.Except(GitVerbClasses.TreeQuestions, StringComparer.Ordinal));
    }

    /// <summary>The forms of a question that write objects into the repository's store, whole: each verb's option.</summary>
    [Fact]
    public void TheWritingForms_AreTheseOptions()
        => Assert.Equal(new[] { KeyValuePair.Create("hash-object", 'w') }, GitVerbClasses.WritingForms.ToArray());

    /// <summary>
    /// Every verb that writes the index is a writer, and every state-writing verb of git's is a writer or one that opens no
    /// name of the work tree and may write the git directory - never one that writes nothing.
    /// </summary>
    [Fact]
    public void GitsWritingVerbs_AreEachClassed_AsWhatTheyOpen()
    {
        Assert.Empty(GitVerbClasses.IndexVerbs.Except(GitVerbClasses.TreeWriters, StringComparer.Ordinal));
        Assert.Empty(GitsStateVerbs.Except([.. GitVerbClasses.TreeWriters, .. GitVerbClasses.TreelessVerbs], StringComparer.Ordinal));
        Assert.Equal(GitVerbClasses.IndexVerbs, GitVerbClasses.TreeWriters.Take(GitVerbClasses.IndexVerbs.Count));
    }

    /// <summary>The questions, whole.</summary>
    [Fact]
    public void TheQuestions_AreTheseVerbs()
        => Assert.Equal(
            ["status", "ls-files", "diff", "diff-files", "diff-index", "blame", "annotate", "grep", "check-ignore", "check-attr", "hash-object", "cat-file", "log"],
            GitVerbClasses.TreeQuestions);

    /// <summary>The verbs that read the git directory alone, whole.</summary>
    [Fact]
    public void TheTreelessReaders_AreTheseVerbs()
        => Assert.Equal(
            ["version", "rev-parse", "ls-tree", "merge-base", "rev-list", "for-each-ref", "count-objects", "ls-remote"],
            GitVerbClasses.TreelessReaders);

    /// <summary>The verbs that open no name of the work tree of their own and may write the git directory, whole.</summary>
    [Fact]
    public void TheTreelessVerbs_AreTheseVerbs()
        => Assert.Equal(
            [
                "config", "symbolic-ref", "update-ref", "index-pack", "pack-objects", "mktree", "credential", "remote", "fetch", "push",
                "init", "worktree", "merge-file", "unpack-file", "branch", "tag", "gc", "maintenance", "prune", "repack", "pack-refs",
                "reflog", "refs", "replace", "notes", "fast-import", "replay",
            ],
            GitVerbClasses.TreelessVerbs);

    /// <summary>
    /// What the command line of each verb that opens no name of the work tree of its own names for it to open, whole: each
    /// such verb's options whose value is a name, whether its operands are names, which of its words name repositories by
    /// git's own grammar - the operand, how git looks it up, the options that take a value as the next word, those that
    /// reach every remote and those that take each operand for a configured remote or group alone, what git reaches where
    /// none names one, whether it pushes, the options whose value one git takes from the next word and another only glued,
    /// and its subcommands that reach one - whether every form opens the tree, and the options that let its input name what
    /// it opens; where git reads a name of it that is not whole from, as git's own source reads it - where it is asked, the
    /// work tree's top, or either - the option that moves some names to a directory of the git directory, the options whose
    /// value is a word, a colon and a name, those git reads as a file's name, and those git reads whole as themselves
    /// though a listed one starts with them - each verb one that reads the git directory alone or may write it, but pull,
    /// the one writer of the work tree that reaches repositories by its own fetch.
    /// </summary>
    [Fact]
    public void TheNamingForms_AreTheseForms()
    {
        Assert.Equal(["pull"], GitVerbClasses.NamingForms.Keys.Except([.. GitVerbClasses.TreelessReaders, .. GitVerbClasses.TreelessVerbs], StringComparer.Ordinal));
        Assert.Contains("pull", GitVerbClasses.TreeWriters);
        Assert.Equal(
            [
                "config: --file -f",
                "fast-import: --import-marks --import-marks-if-exists --export-marks --export-pack-edges --rewrite-submodules-from --rewrite-submodules-to "
                    + "unweighed --allow-unsafe-features relative --relative-marks (--import-marks --import-marks-if-exists --export-marks) info/fast-import "
                    + "paired --rewrite-submodules-from --rewrite-submodules-to whole-names",
                "fetch: repository operand 0 remote-or-group valued --upload-pack -j --jobs --depth --shallow-since --shallow-exclude --deepen "
                    + "--submodule-prefix --recurse-submodules-default --refmap -o --server-option --negotiation-tip --negotiation-restrict "
                    + "--negotiation-include --filter all --all "
                    + "configured-by --multiple -m unnamed fetch",
                "gc: --expire-to from Top",
                "index-pack: -o operands whole-names",
                "init: always",
                "ls-remote: repository operand 0 remote valued --upload-pack --exec --sort -o --server-option unnamed fetch",
                "maintenance: --config-file from Top",
                "merge-file: operands",
                "notes: --file -F from Top",
                "pack-objects: operands from Top",
                "pull: repository operand 0 remote-or-group valued --upload-pack --depth --shallow-since --shallow-exclude --deepen --refmap -o "
                    + "--server-option --negotiation-tip --negotiation-restrict --negotiation-include --filter -s --strategy -X --strategy-option "
                    + "--cleanup all --all unnamed fetch unsure -j --jobs",
                "push: --repo repository operand 0 remote-or-group valued --receive-pack --exec -o --push-option --recurse-submodules unnamed push push",
                "remote: repository add (operand 1 address valued -t --track -m --master) prune (operands 0.. remote) set-head (operand 0 remote) "
                    + "show (operands 0.. remote) update (operands 0.. configured unnamed update)",
                "repack: --expire-to --filter-to from Top exact --filter",
                "rev-parse: --resolve-git-dir from Asked, Top whole-names",
                "tag: --file -F file-named --file -F",
                "unpack-file: always",
                "worktree: always",
            ],
            GitVerbClasses.NamingForms.OrderBy(form => form.Key, StringComparer.Ordinal).Select(form => Said(form.Key, form.Value)));

        static string Said(string verb, GitNamedForm form)
        {
            List<string> parts = [.. form.Options.Select(option => option.Name)];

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

            if (form.From is not GitNameBase.Asked)
            {
                parts.Add($"from {form.From}");
            }

            if (form.Relative is { } relative)
            {
                parts.Add($"relative {relative.Option} ({string.Join(' ', form.Options.Where(option => option.Moved).Select(option => option.Name))}) {relative.Directory}");
            }

            foreach (var (value, said) in new[] { (GitOptionValue.Paired, "paired"), (GitOptionValue.FileNamed, "file-named") })
            {
                if (form.Options.Where(option => option.Value == value).Select(option => option.Name).ToList() is { Count: > 0 } named)
                {
                    parts.Add(said);
                    parts.AddRange(named);
                }
            }

            if (form.Exact is { } exact)
            {
                parts.Add("exact");
                parts.AddRange(exact);
            }

            if (!form.Abbreviated)
            {
                parts.Add("whole-names");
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

            if (words.Unsure is { } unsure)
            {
                parts.Add("unsure");
                parts.AddRange(unsure);
            }

            return string.Join(' ', parts);
        }
    }

    /// <summary>The forms of a question that read no name of the work tree, whole: each verb's options, every one of them.</summary>
    [Fact]
    public void TheReadingForms_AreTheseOptions()
    {
        Assert.Equal(["cat-file", "ls-files"], GitVerbClasses.ReadingForms.Keys.Order(StringComparer.Ordinal).ToArray());
        Assert.Equal(
            ["-t", "-s", "-e", "-p", "--batch", "--batch=", "--batch-check", "--batch-check=", "--batch-command", "--batch-command=", "--batch-all-objects", "--buffer", "--unordered", "-z", "-Z", "--allow-unknown-type"],
            GitVerbClasses.ReadingForms["cat-file"]);
        Assert.Equal(
            ["-s", "--stage", "-c", "--cached", "-z", "-t", "--full-name", "--abbrev", "--abbrev=", "--deduplicate", "--sparse", "--error-unmatch"],
            GitVerbClasses.ReadingForms["ls-files"]);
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
            GitVerbClasses.TreeWriters);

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

    /// <summary>
    /// A name form reads a name from where git is asked, the top, or both, and is refused where it is made reading it from
    /// none - which would weigh no name git opens - or from the git directory, which only its Relative option reads a name
    /// from: made whole, and made again by a copy.
    /// </summary>
    [Fact]
    public void ANameFormReadingANameFromNowhereOrTheGitDirectory_IsRefusedWhereItIsMade()
    {
        var form = new GitNamedForm(["--file"]);

        Assert.Equal(
            ["From", "From", "From", "From"],
            new Action[]
            {
                () => _ = new GitNamedForm(["--file"], From: default),
                () => _ = new GitNamedForm(["--file"], From: GitNameBase.GitDirectory),
                () => _ = new GitNamedForm(["--file"], From: GitNameBase.Asked | GitNameBase.GitDirectory),
                () => _ = form with { From = default },
            }.Select(made => Assert.Throws<ArgumentOutOfRangeException>(made).ParamName));
        Assert.Equal(
            [GitNameBase.Asked, GitNameBase.Top, GitNameBase.Asked | GitNameBase.Top],
            new[] { form.From, (form with { From = GitNameBase.Top }).From, new GitNamedForm(["--file"], From: GitNameBase.Asked | GitNameBase.Top).From });
    }

    /// <summary>
    /// An option a name form marks moved - its name read from a directory of the git directory where an option of its form
    /// says - is refused where the form is made with no such option, whose name would be weighed from elsewhere alone: the
    /// form made whole, which only its making sets the options and that option of, so no copy is judged halfway.
    /// </summary>
    [Fact]
    public void AnOptionMovedByNoOptionOfItsForm_IsRefusedWhereTheFormIsMade()
    {
        var moving = new GitRelativeNames("--relative-marks", "info/fast-import");
        var moved = new GitNamedForm([new GitNamedOption("--marks", Moved: true)], Relative: moving);

        Assert.Equal(
            "the option '--marks' is moved, and no option of its form moves it (Parameter 'Options')",
            Assert.Throws<ArgumentException>(() => new GitNamedForm([new GitNamedOption("--marks", Moved: true)])).Message);
        Assert.True(moved.Options[0].Moved);
        Assert.Same(moving, moved.Relative);
    }

    /// <summary>
    /// An option a name form gives twice is refused where the form is made, whichever traits the two entries give it: a
    /// command line's option is read by the first entry of its name alone, so an unmoved entry ahead of a moved one would
    /// have its name weighed from where git is asked while git reads it from the git directory, and a plain one ahead of a
    /// file's name would keep a <c>:(optional)</c> git passes over.
    /// </summary>
    [Fact]
    public void AnOptionGivenTwiceInANameForm_IsRefusedWhereTheFormIsMade()
    {
        var moving = new GitRelativeNames("--relative-marks", "info/fast-import");

        Assert.Equal(
            [
                "the option '--import-marks' is given twice, and one entry of a form says all its value names (Parameter 'Options')",
                "the option '-F' is given twice, and one entry of a form says all its value names (Parameter 'Options')",
            ],
            new Action[]
            {
                () => _ = new GitNamedForm(["--import-marks", new GitNamedOption("--import-marks", Moved: true)], Relative: moving),
                () => _ = new GitNamedForm(["-F", new GitNamedOption("-F", GitOptionValue.FileNamed)]),
            }.Select(made => Assert.Throws<ArgumentException>(made).Message));
    }

    /// <summary>
    /// A name of a name form not spelled as git spells an option whole - a <c>-</c> first and no <c>=</c> - is refused
    /// where the form is made, in each of its three lists and whether its verb's parser takes a start of a name or not: a
    /// command line's option is read up to its <c>=</c>, and a word with no <c>-</c> first is no option, so no word would be
    /// read as it and the value it names would go unweighed. The same names spelled whole are taken.
    /// </summary>
    [Fact]
    public void ANameNotSpelledAsAnOptionWholeInANameForm_IsRefusedWhereTheFormIsMade()
    {
        const string Reason = "is not spelled as git spells an option whole, a '-' first and no '=', and no word would be read as it: a command line's option is read up to its '=', and a word with no '-' first is no option";

        Assert.Equal(
            [
                $"the option '--import-marks=' {Reason} (Parameter 'Options')",
                $"the option '--import-marks=' {Reason} (Parameter 'Options')",
                $"the option '--a=b' {Reason} (Parameter 'Options')",
                $"the option 'import-marks' {Reason} (Parameter 'Options')",
                $"the option '--allow-unsafe-features=' {Reason} (Parameter 'Unweighed')",
                $"the option '--file=' {Reason} (Parameter 'Exact')",
                $"the option 'file' {Reason} (Parameter 'Exact')",
            ],
            new Action[]
            {
                () => _ = new GitNamedForm([new GitNamedOption("--import-marks=")], Abbreviated: false),
                () => _ = new GitNamedForm([new GitNamedOption("--import-marks=")]),
                () => _ = new GitNamedForm(["--a=b"]),
                () => _ = new GitNamedForm(["import-marks"]),
                () => _ = new GitNamedForm([], Unweighed: ["--allow-unsafe-features="]),
                () => _ = new GitNamedForm(["--file"], Exact: ["--file="]),
                () => _ = new GitNamedForm(["--file"], Exact: ["file"]),
            }.Select(made => Assert.Throws<ArgumentException>(made).Message));

        var whole = new GitNamedForm([new GitNamedOption("--import-marks"), "-F"], Unweighed: ["--allow-unsafe-features"], Exact: ["--import"], Abbreviated: false);

        Assert.Equal(["--import-marks", "-F"], whole.Options.Select(option => option.Name));
        Assert.Equal((false, (string?)null, whole.Options[0], (bool?)null), whole.EntryOf("--import-marks"));
    }

    /// <summary>
    /// A repository's grammar is held to the one check every name form's option is (<see cref="GitOptionSpelling"/>): an
    /// option of any of its lists not spelled as git spells one whole - a <c>-</c> first and no <c>=</c> - is refused where
    /// the grammar is made, a subcommand's own lists as its grammar is made, and so is a subcommand spelled as no word git
    /// reads as one; a list changed after it is made changes nothing of it; the same spelled whole are taken, and every
    /// grammar the verbs are read by is.
    /// </summary>
    [Fact]
    public void ANameNotSpelledAsAnOptionWholeInARepositorysGrammar_IsRefusedWhereItIsMade()
    {
        const string Reason = "is not spelled as git spells an option whole, a '-' first and no '=', and no word would be read as it: a command line's option is read up to its '=', and a word with no '-' first is no option";
        const string NoSubcommand = "is not a word git reads as one: a word with a '-' first is an option, and a blank one names nothing (Parameter 'Subcommands')";

        Assert.Equal(
            [
                $"the option '--upload-pack=' {Reason} (Parameter 'Valued')",
                $"the option 'all' {Reason} (Parameter 'All')",
                $"the option '--multiple=' {Reason} (Parameter 'Configured')",
                $"the option 'j' {Reason} (Parameter 'Unsure')",
                $"the option 'track' {Reason} (Parameter 'Valued')",
                $"the subcommand '--add' {NoSubcommand}",
                $"the subcommand ' ' {NoSubcommand}",
            ],
            new Action[]
            {
                () => _ = new GitRepositoryWords(["--upload-pack="]),
                () => _ = new GitRepositoryWords([], All: ["all"]),
                () => _ = new GitRepositoryWords([], Configured: ["--multiple="]),
                () => _ = new GitRepositoryWords([], Unsure: ["j"]),
                () => _ = new GitRepositoryWords([], Subcommands: new Dictionary<string, GitRepositoryWords>(StringComparer.Ordinal) { ["add"] = new(["track"]) }),
                () => _ = new GitRepositoryWords([], Subcommands: new Dictionary<string, GitRepositoryWords>(StringComparer.Ordinal) { ["--add"] = new([]) }),
                () => _ = new GitRepositoryWords([], Subcommands: new Dictionary<string, GitRepositoryWords>(StringComparer.Ordinal) { [" "] = new([]) }),
            }.Select(made => Assert.Throws<ArgumentException>(made).Message));

        List<string> valued = ["--upload-pack", "-o"];
        var whole = new GitRepositoryWords(
            valued,
            All: ["--all"],
            Configured: ["--multiple", "-m"],
            Unsure: ["-j"],
            Subcommands: new Dictionary<string, GitRepositoryWords>(StringComparer.Ordinal) { ["add"] = new(["--track"]) });

        valued.Add("upload-pack=");

        Assert.Equal(["--upload-pack", "-o"], whole.Valued);
        Assert.Equal(["--all"], whole.All!);
        Assert.Equal(["--multiple", "-m"], whole.Configured!);
        Assert.Equal(["-j"], whole.Unsure!);
        Assert.Equal(["--track"], Assert.Single(whole.Subcommands!, subcommand => subcommand.Key == "add").Value.Valued);
        Assert.Contains(GitVerbClasses.NamingForms.Values, form => form.Repository is not null);
    }

    /// <summary>
    /// An entry of a name form's <see cref="GitNamedForm.Exact"/> or <see cref="GitNamedForm.Unweighed"/> that is also an
    /// option whose value names is refused where the form is made: a word is one entry alone, so the other's - its value
    /// weighed at all - would be dropped.
    /// </summary>
    [Fact]
    public void AnOptionThatIsAlsoExactOrUnweighedInANameForm_IsRefusedWhereTheFormIsMade()
    {
        Assert.Equal(
            [
                "the option '--file' is both one whose value names and one git reads as itself, naming nothing, and a word is one entry alone (Parameter 'Exact')",
                "the option '--marks' is both one whose value names and one that lets the input name, and a word is one entry alone (Parameter 'Unweighed')",
            ],
            new Action[]
            {
                () => _ = new GitNamedForm(["--file"], Exact: ["--file"]),
                () => _ = new GitNamedForm(["--marks"], Unweighed: ["--marks"]),
            }.Select(made => Assert.Throws<ArgumentException>(made).Message));
    }

    /// <summary>
    /// An entry of a name form's <see cref="GitNamedForm.Unweighed"/> that is also one of its <see cref="GitNamedForm.Exact"/>
    /// is refused where the form is made: a word is one entry alone, and read as one git reads as itself, naming nothing
    /// (<see cref="GitNamedForm.EntryOf"/>), it would never be refused for letting the input name what it opens. Each list
    /// alone, and each beside the other with no name in both, is taken.
    /// </summary>
    [Fact]
    public void AnOptionThatIsBothExactAndUnweighedInANameForm_IsRefusedWhereTheFormIsMade()
    {
        Assert.Equal(
            "the option '--allow-unsafe-features' is both one that lets the input name and one git reads as itself, naming nothing, and a word is one entry alone (Parameter 'Exact')",
            Assert.Throws<ArgumentException>(() => new GitNamedForm([], Unweighed: ["--allow-unsafe-features"], Exact: ["--allow-unsafe-features"])).Message);

        var apart = new GitNamedForm([], Unweighed: ["--allow-unsafe-features"], Exact: ["--allow"]);

        Assert.Equal(["--allow-unsafe-features"], apart.Unweighed!);
        Assert.Equal(["--allow"], apart.Exact!);
        Assert.Equal((false, "--allow-unsafe-features", (GitNamedOption?)null, (bool?)null), apart.EntryOf("--allow-unsafe-features"));
    }

    /// <summary>
    /// A long option's name is the entry its verb's parser reads it as (<see cref="GitNamedForm.EntryOf"/>): a whole name
    /// first, though it starts a longer one listed ahead of it, as git's parse-options takes one whole at once; a start of
    /// one only where the parser takes one - never in <c>fast-import</c>, <c>rev-parse</c> or <c>index-pack</c>, which read
    /// their options by whole names alone (<see cref="TheNamingForms_AreTheseForms"/>); and one git reads as itself names nothing.
    /// </summary>
    [Fact]
    public void ALongOptionsName_IsTheEntryItNamesWhole_BeforeAnyItStarts_AndAStartOnlyWhereTheParserTakesOne()
    {
        var moving = new GitRelativeNames("--relative-marks", "info/fast-import");
        var marks = new GitNamedOption("--import-marks", Moved: true);
        var abbreviating = new GitNamedForm(["--import-marks-if-exists", marks], Relative: moving, Exact: ["--import"]);
        var whole = abbreviating with { Abbreviated = false };

        Assert.Equal(
            [
                (false, null, marks, null),
                (false, null, new GitNamedOption("--import-marks-if-exists"), null),
                (true, null, null, null),
                (false, null, marks, null),
                (false, null, null, null),
            ],
            new[] { abbreviating.EntryOf("--import-marks"), abbreviating.EntryOf("--import-marks-if"), abbreviating.EntryOf("--import"), whole.EntryOf("--import-marks"), whole.EntryOf("--import-marks-if") });
    }

    /// <summary>
    /// The option that has git read the moved options' names from its git directory (<see cref="GitRelativeNames"/>) is
    /// held to the one check of how a grammar spells an option (<see cref="GitOptionSpelling"/>), as a long one - its
    /// negation, <c>--no-</c> and its name, read too - and refused where it is made otherwise, nothing setting it after; and
    /// it is one entry of its form alone, refused where the form is made as an entry of any other list too, a word being
    /// read as one entry alone (<see cref="GitNamedForm.EntryOf"/>).
    /// </summary>
    [Fact]
    public void TheOptionThatMovesWhereGitReadsNames_IsSpelledAsALongOptionWhole_AndIsOneEntryAlone_RefusedWhereMadeOtherwise()
    {
        const string Reason = "is not spelled as git spells an option whole, a '-' first and no '=', and no word would be read as it: a command line's option is read up to its '=', and a word with no '-' first is no option";
        const string Short = "is not a long option, '--' and its name, and no word would be read as its negation, '--no-' and its name";
        const string Moves = "the one that has git read the moved options' names from its git directory, and a word is one entry alone (Parameter 'Relative')";
        var marks = new GitNamedOption("--import-marks", Moved: true);

        Assert.Equal(
            [
                $"the option 'relative-marks' {Reason} (Parameter 'Option')",
                $"the option '--relative-marks=' {Reason} (Parameter 'Option')",
                $"the option '-r' {Short} (Parameter 'Option')",
                $"the option '--' {Short} (Parameter 'Option')",
                $"the option '--import-marks' is both one whose value names and {Moves}",
                $"the option '--relative-marks' is both one that lets the input name and {Moves}",
                $"the option '--relative-marks' is both one git reads as itself, naming nothing and {Moves}",
            ],
            new Action[]
            {
                () => _ = new GitRelativeNames("relative-marks", "info/fast-import"),
                () => _ = new GitRelativeNames("--relative-marks=", "info/fast-import"),
                () => _ = new GitRelativeNames("-r", "info/fast-import"),
                () => _ = new GitRelativeNames("--", "info/fast-import"),
                () => _ = new GitNamedForm([marks], Relative: new("--import-marks", "info/fast-import")),
                () => _ = new GitNamedForm([marks], Unweighed: ["--relative-marks"], Relative: new("--relative-marks", "info/fast-import")),
                () => _ = new GitNamedForm([marks], Exact: ["--relative-marks"], Relative: new("--relative-marks", "info/fast-import")),
            }.Select(made => Assert.Throws<ArgumentException>(made).Message));

        Assert.Equal("--relative-marks", new GitNamedForm([marks], Relative: new("--relative-marks", "info/fast-import")).Relative!.Option);
    }

    /// <summary>
    /// The option that has git read the moved options' names from its git directory, and its negation, are each an entry of
    /// its form, read as the verb's parser reads a name (<see cref="GitNamedForm.EntryOf"/>): by its whole name, or a start
    /// of it only where the parser takes one - never in <c>fast-import</c>, which reads both whole (<c>!strcmp</c>) and dies
    /// on a start of either, which so moves nothing.
    /// </summary>
    [Fact]
    public void TheOptionThatMovesWhereGitReadsNames_AndItsNegation_AreReadAsTheParserReadsAName_AStartOnlyWhereItTakesOne()
    {
        var abbreviating = new GitNamedForm([new GitNamedOption("--import-marks", Moved: true)], Relative: new("--relative-marks", "info/fast-import"));
        var whole = abbreviating with { Abbreviated = false };
        var fastImport = GitVerbClasses.NamingForms["fast-import"];

        Assert.Equal(
            [
                (false, null, null, true),
                (false, null, null, false),
                (false, null, null, true),
                (false, null, null, false),
                (false, null, null, true),
                (false, null, null, false),
                (false, null, null, null),
                (false, null, null, null),
                (false, null, null, true),
                (false, null, null, false),
                (false, null, null, null),
                (false, null, null, null),
            ],
            new[]
            {
                abbreviating.EntryOf("--relative-marks"), abbreviating.EntryOf("--no-relative-marks"), abbreviating.EntryOf("--rel"), abbreviating.EntryOf("--no-rel"),
                whole.EntryOf("--relative-marks"), whole.EntryOf("--no-relative-marks"), whole.EntryOf("--rel"), whole.EntryOf("--no-rel"),
                fastImport.EntryOf("--relative-marks"), fastImport.EntryOf("--no-relative-marks"), fastImport.EntryOf("--relative"), fastImport.EntryOf("--no-relative"),
            });
    }

    /// <summary>A name form copies the lists it is given where it is made, so nothing changes them after they are checked.</summary>
    [Fact]
    public void ANameForm_CopiesWhatItIsGiven_SoNothingChangesItAfterTheCheck()
    {
        List<GitNamedOption> options = ["--file"];
        List<string> exact = ["--fil"];
        List<string> unweighed = ["--input"];
        var form = new GitNamedForm(options, Unweighed: unweighed, Exact: exact);
        options.Add("--file");
        exact.Add("--file");
        unweighed.Add("--file");

        Assert.Equal(["--file"], form.Options.Select(option => option.Name));
        Assert.Equal(["--fil"], form.Exact!);
        Assert.Equal(["--input"], form.Unweighed!);
    }
}
