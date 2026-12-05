using System.Collections.Frozen;

namespace DssHarness.Core.Git;

/// <summary>
/// The classing of every verb a git of the tool's runs by what it opens - the one owner of it, which the mirrors of the
/// trees isolated agents work over meet each git by (<see cref="GitMirrors"/>): the questions, which read the work tree
/// and write neither it nor its index; the verbs that read the git directory alone; the verbs that open no name of the
/// work tree of their own and may write the git directory; and the writers of the work tree or its index - four lists
/// that share no verb - with the forms of a question that read no name of the work tree or write the repository's
/// objects, and what the command line of a verb that opens no name of the work tree of its own names for it to open.
/// </summary>
public static class GitVerbClasses
{
    /// <summary>
    /// The git verbs that write its index: staging, taking out, moving and the index's own plumbing - and <c>apply</c>,
    /// whose <c>--index</c> and <c>--cached</c> write it wherever they stand among its words, so the verb is held whole.
    /// </summary>
    public static IReadOnlyList<string> IndexVerbs { get; } = ["add", "stage", "rm", "mv", "apply", "update-index"];

    /// <summary>
    /// The git verbs of the tool's own that read the work tree - a file of it, or an ignore or attributes file git looks
    /// for there - and write neither it nor its index: the questions, which a git of the tool's asks over the mirror of a
    /// tree an isolated agent works over, never over the tree (<see cref="GitMirrors"/>), so git opens no name the work
    /// could have written. Each with what it opens. With <see cref="TreelessReaders"/>, <see cref="TreelessVerbs"/>
    /// and <see cref="TreeWriters"/> the one classing of every verb a git of the tool's runs: a verb in none of the four
    /// is refused over such a tree. Some forms of some of them read no name of the work tree (<see cref="ReadingForms"/>).
    /// </summary>
    public static IReadOnlyList<string> TreeQuestions { get; } =
    [
        "status", // every file's state, the ignore and attributes files
        "ls-files", // the tree's directories and ignore files (-o, -i), each file's state (-m)
        "diff", // the files compared, the attributes that name a diff's driver
        "diff-files", // as diff
        "diff-index", // as diff
        "blame", // the file, the attributes
        "annotate", // as blame
        "grep", // every file searched, the attributes
        "check-ignore", // the ignore files
        "check-attr", // the attributes files
        "hash-object", // the files named, from where it runs, and the attributes of a filter
        "cat-file", // the attributes, for --filters and --textconv
        "log", // the attributes a diff's driver is named by, which a rename's detection reads, and the .mailmap it reads by default
    ];

    /// <summary>
    /// The forms of a question (<see cref="TreeQuestions"/>) that read no name of the work tree, each verb with every
    /// option such a form is made of - besides what it names, an object, a type or a path of the index: <c>cat-file</c> with
    /// no filter, no text conversion and no mailmap, and <c>ls-files</c> listing the index alone - never by a format, whose
    /// <c>%(eolinfo:worktree)</c> opens the work tree's file. A form whose every option is
    /// among its verb's here is asked as <see cref="TreelessReaders"/> are; any other form is a question. An option ending
    /// in <c>=</c> stands for each that starts with it; one of those named is told by its whole word, a cluster of short
    /// options among the rest.
    /// </summary>
    public static IReadOnlyDictionary<string, IReadOnlyList<string>> ReadingForms { get; } = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal)
    {
        ["cat-file"] =
        [
            "-t", "-s", "-e", "-p", "--batch", "--batch=", "--batch-check", "--batch-check=", "--batch-command", "--batch-command=",
            "--batch-all-objects", "--buffer", "--unordered", "-z", "-Z", "--allow-unknown-type",
        ],
        ["ls-files"] = ["-s", "--stage", "-c", "--cached", "-z", "-t", "--full-name", "--abbrev", "--abbrev=", "--deduplicate", "--sparse", "--error-unmatch"],
    };

    /// <summary>
    /// The forms of a question (<see cref="TreeQuestions"/>) that write objects into the repository's store, each verb
    /// with the short option that makes it write - <c>hash-object</c>'s <c>-w</c> - given whole or in a cluster of short
    /// options (where it may be another option's value, which costs only a way back that carries nothing). Over a tree an
    /// isolated agent works over such a form runs as a writer does, what it wrote carried back (<see cref="GitMirrors"/>);
    /// one whose objects go to a store of the question's own writes nothing of the repository's, and is a question still.
    /// </summary>
    public static IReadOnlyDictionary<string, char> WritingForms { get; } = new Dictionary<string, char>(StringComparer.Ordinal)
    {
        ["hash-object"] = 'w',
    };

    /// <summary>
    /// The git verbs that open no name of the work tree and write nothing: the git directory - its objects, refs,
    /// configuration and remotes - read alone. Over a tree an isolated agent works over each is asked over the mirror of the
    /// tree's git directory (<see cref="GitMirrors"/>), synced before it, and nothing is carried back. Each with what it
    /// opens.
    /// </summary>
    public static IReadOnlyList<string> TreelessReaders { get; } =
    [
        "version", // nothing
        "rev-parse", // the git directory, its refs
        "ls-tree", // objects
        "merge-base", // objects, refs
        "rev-list", // objects, refs
        "for-each-ref", // refs
        "count-objects", // the object store
        "ls-remote", // a remote
    ];

    /// <summary>
    /// The git verbs that open no name of the work tree of their own and may write the git directory - its objects, refs,
    /// configuration, remotes, the records of its worktrees - or what their command line names. Over a tree an isolated
    /// agent works over each runs over the mirror of the tree and its git directory as a writer does, what it did there
    /// carried back once it has run (<see cref="GitMirrors"/>) - but a verb of worktrees that writes their records, run
    /// where it is asked with the tree's pinned git directories, whose records the isolation seals; <c>init</c> runs in the
    /// mirror with no git directory given, which it would take for the one it makes, the repository it made carried into the
    /// tree. Each with what it opens.
    /// </summary>
    public static IReadOnlyList<string> TreelessVerbs { get; } =
    [
        "config", // the configuration files
        "symbolic-ref", // refs
        "update-ref", // refs
        "index-pack", // the object store, the pack it is handed
        "pack-objects", // the object store
        "mktree", // objects, from its input
        "credential", // the configuration's helper, from its input
        "remote", // the configuration
        "fetch", // remotes, refs, objects
        "push", // refs, objects, a remote
        "init", // the repository it makes, where it is asked
        "worktree", // the records of the worktrees, and a tree its command line names
        "merge-file", // the three files its command line names
        "unpack-file", // objects, and a file of its own where it runs
        "branch", // refs
        "tag", // refs
        "gc", // the object store, refs
        "maintenance", // the object store, refs
        "prune", // the object store
        "repack", // the object store
        "pack-refs", // refs
        "reflog", // the logs of refs
        "refs", // refs
        "replace", // refs
        "notes", // refs, objects
        "fast-import", // objects, refs, from its input
        "replay", // objects, refs: it touches no work tree
    ];

    /// <summary>
    /// What the command line of each verb that opens no name of the work tree of its own (<see cref="TreelessReaders"/>,
    /// <see cref="TreelessVerbs"/>) names for it to open - a file it reads or writes, a repository it reaches at a path on
    /// this machine, where git's own grammar reads a word as one (<see cref="GitRepositoryWords"/>): a remote's or a group's
    /// name the addresses git gives it, a refspec or a subcommand's word nothing, and where no word names one the remotes git
    /// reaches by default - by its forms (<see cref="GitNamedForm"/>); every other such verb names nothing it opens. With them
    /// the one writer of the work tree that reaches repositories by its own fetch, <c>pull</c>, by the same grammar: what it
    /// names is weighed as theirs is, its tree met as a writer's ever is. A form that names nothing opens no name of the work tree, and meets the mirror of
    /// the git directories alone; one that names
    /// anything meets the sync its names need (<see cref="GitMirrors"/>) - a name of the work tree met over the mirror's
    /// work tree, synced and listed as a writer's is, and one that leads out of the tree - a file's name from where it is
    /// asked, a repository's path from the tree's top (<see cref="GitLocalPlace"/>) - or names whole a place the work
    /// writes, refused - and a verb whose every form opens a name of the work tree or makes a work tree
    /// meets it whatever it names. Each with what it names.
    /// </summary>
    public static IReadOnlyDictionary<string, GitNamedForm> NamingForms { get; } = new Dictionary<string, GitNamedForm>(StringComparer.Ordinal)
    {
        ["rev-parse"] = new(["--resolve-git-dir"]), // a directory it reads as a git directory
        ["ls-remote"] = new([], Repository: new(["--upload-pack", "--exec", "--sort", "-o", "--server-option"], Unnamed: GitRemoteDefault.Fetch)), // the repository, then patterns; none, the branch's remote
        ["config"] = new(["--file", "-f"]), // the file it reads or writes
        ["index-pack"] = new(["-o"], Operands: true), // the pack it is handed, the index it writes
        ["pack-objects"] = new([], Operands: true), // the base of the names of the packs it writes
        ["remote"] = new([], Repository: new([], Subcommands: new Dictionary<string, GitRepositoryWords>(StringComparer.Ordinal)
        {
            ["add"] = new(["-t", "--track", "-m", "--master"], At: 1, Lookup: GitWordLookup.Address), // a name, then the address it adds, which -f fetches
            ["show"] = new([], Every: true), // the remotes it asks
            ["prune"] = new([], Every: true), // the remotes it asks
            ["set-head"] = new([]), // the remote it asks, with -a
            ["update"] = new([], Every: true, Lookup: GitWordLookup.Configured, Unnamed: GitRemoteDefault.Update), // the remotes and groups it fetches; none, the group default, else every remote
        })), // a subcommand, then by its own grammar
        ["fetch"] = new([], Repository: new(
            ["--upload-pack", "-j", "--jobs", "--depth", "--shallow-since", "--shallow-exclude", "--deepen", "--submodule-prefix", "--recurse-submodules-default", "--refmap", "-o", "--server-option", "--negotiation-tip", "--negotiation-restrict", "--negotiation-include", "--filter"],
            Lookup: GitWordLookup.RemoteOrGroup,
            All: ["--all"],
            Configured: ["--multiple", "-m"],
            Unnamed: GitRemoteDefault.Fetch)), // the repository or group, then refspecs; with --multiple, configured remotes and groups alone; --all, every remote; none, the branch's remote
        ["push"] = new(["--repo"], Repository: new(["--receive-pack", "--exec", "-o", "--push-option", "--recurse-submodules"], Lookup: GitWordLookup.RemoteOrGroup, Unnamed: GitRemoteDefault.Push, Push: true)), // the repository or group, then refspecs; none, the branch's push remote
        ["pull"] = new([], Repository: new(
            ["--upload-pack", "--depth", "--shallow-since", "--shallow-exclude", "--deepen", "--refmap", "-o", "--server-option", "--negotiation-tip", "--negotiation-restrict", "--negotiation-include", "--filter", "-s", "--strategy", "-X", "--strategy-option", "--cleanup"],
            Lookup: GitWordLookup.RemoteOrGroup,
            All: ["--all"],
            Unnamed: GitRemoteDefault.Fetch,
            Unsure: ["-j", "--jobs"])), // a writer: the repository or group its fetch reaches, then refspecs; --all, every remote; none, the branch's remote
        ["init"] = new([], Always: true), // the repository it makes, where it is asked
        ["worktree"] = new([], Always: true), // a tree its command line names
        ["merge-file"] = new([], Operands: true), // the three files it merges, the first written
        ["unpack-file"] = new([], Always: true), // a file of its own where it runs
        ["maintenance"] = new(["--config-file"]), // the configuration it registers the repository in
        ["tag"] = new(["--file", "-F"]), // the file of the message
        ["notes"] = new(["--file", "-F"]), // the file of the note
        ["fast-import"] = new(["--import-marks", "--import-marks-if-exists", "--export-marks", "--export-pack-edges"], Unweighed: ["--allow-unsafe-features"]), // the files of the marks, which that option lets its input name
    };

    /// <summary>
    /// The git verbs that write the work tree, or the index from it: the verbs that write the index
    /// (<see cref="IndexVerbs"/>), and the state-writing verbs that move the work tree's files. Each with what it opens
    /// beyond the index.
    /// </summary>
    public static IReadOnlyList<string> TreeWriters { get; } =
    [
        .. IndexVerbs, // the files staged, taken out, moved or applied, and the attributes
        "commit", // the files, as its refresh of the index reads them; with -a or paths, the files it stages
        "checkout", // the files it writes and removes
        "checkout-index", // the files it writes, where its prefix names
        "switch", // as checkout
        "restore", // as checkout
        "reset", // the files, as its refresh of the index reads them; with --hard or --merge, the files it writes
        "clean", // the files it removes, the ignore files
        "stash", // the files it saves and writes back
        "merge", // the files it writes
        "rebase", // the files it writes
        "cherry-pick", // the files it writes
        "revert", // the files it writes
        "pull", // as merge or rebase
        "am", // the files it writes
        "bisect", // the files of each commit it checks out
        "submodule", // a submodule's files, which it checks out
        "sparse-checkout", // the files it writes and removes
        "read-tree", // the files it writes with -u
        "filter-branch", // the files it writes back at its end
        "history", // the files a rewrite of the commit checked out moves
    ];

    /// <summary>Each verb a git of the tool's runs, with its class (<see cref="GitMirrors.KindOf"/>).</summary>
    internal static FrozenDictionary<string, GitVerbKind> Kinds { get; } = new[]
        {
            TreeQuestions.Select(verb => KeyValuePair.Create(verb, GitVerbKind.Question)),
            TreelessReaders.Select(verb => KeyValuePair.Create(verb, GitVerbKind.Reader)),
            TreelessVerbs.Select(verb => KeyValuePair.Create(verb, GitVerbKind.Treeless)),
            TreeWriters.Select(verb => KeyValuePair.Create(verb, GitVerbKind.Writer)),
        }
        .SelectMany(kinds => kinds)
        .ToFrozenDictionary(StringComparer.Ordinal);
}

/// <summary>The class of a verb a git of the tool's runs, by what it opens (<see cref="GitMirrors.KindOf"/>).</summary>
internal enum GitVerbKind
{
    /// <summary>It reads the work tree and writes neither it nor the index (<see cref="GitVerbClasses.TreeQuestions"/>).</summary>
    Question,

    /// <summary>It opens no name of the work tree and writes nothing: it reads the git directory alone (<see cref="GitVerbClasses.TreelessReaders"/>, <see cref="GitVerbClasses.ReadingForms"/>).</summary>
    Reader,

    /// <summary>It opens no name of the work tree of its own, and may write the git directory (<see cref="GitVerbClasses.TreelessVerbs"/>).</summary>
    Treeless,

    /// <summary>It writes the work tree, or the index from it (<see cref="GitVerbClasses.TreeWriters"/>).</summary>
    Writer,
}

/// <summary>
/// How the command line of a verb that opens no name of the work tree of its own names what it opens: a file it reads or
/// writes, a repository it reaches at a path on this machine (<see cref="GitVerbClasses.NamingForms"/>).
/// </summary>
/// <param name="Options">
/// The options whose value is such a name, each as git spells it whole: a long one given its value as the next word or after
/// a <c>=</c>, by its whole name or any start of it, as git takes a start for the option it begins; a short one given its
/// value as the next word or glued to it, alone or in a cluster of short options.
/// </param>
/// <param name="Operands">
/// Whether each word that is no option names one - a value an option takes as the next word among them, weighed all the
/// same - and every word after a <c>--</c> or a <c>--end-of-options</c>.
/// </param>
/// <param name="Repository">
/// Where what it names are repositories, which of its words name one, by git's own grammar (<see cref="GitRepositoryWords"/>):
/// an address git reaches by another transport than a path on this machine names none (<see cref="GitTransport.Of"/>),
/// and a <c>file://</c> address names the path after it; null where what it names are no repositories.
/// </param>
/// <param name="Always">Whether every form of it opens a name of the work tree, or makes a work tree, whatever it names.</param>
/// <param name="Unweighed">The options that let its input name what it opens, where no name is there to weigh; none where null.</param>
public sealed record GitNamedForm(IReadOnlyList<string> Options, bool Operands = false, GitRepositoryWords? Repository = null, bool Always = false, IReadOnlyList<string>? Unweighed = null);

/// <summary>
/// Which words of a verb that reaches repositories name one it reaches, by git's own grammar
/// (<see cref="GitNamedForm.Repository"/>), besides the options of its form (<see cref="GitNamedForm.Options"/>), and what
/// it reaches where they name none: the operand at <paramref name="At"/>, or every one from it on, counted past its options
/// and the values they take, each looked up as <paramref name="Lookup"/> says - as a configured remote or group alone where
/// an option of <paramref name="Configured"/> is given; every configured remote its skip settings leave where an option of
/// <paramref name="All"/> is; and where no word names one, what git reaches then (<paramref name="Unnamed"/>). Where it has
/// subcommands, its first operand names one, whose own grammar reads the words after it, and a subcommand not listed
/// reaches none. Every other operand - a refspec, a pattern, a subcommand's word, a remote's name a subcommand reads or
/// writes its configuration by - names no repository. Which addresses each word and default reaches is git's own answer,
/// asked of git (<see cref="GitRemotes.Chosen"/>).
/// </summary>
/// <param name="Valued">
/// The options that take a value, as the next word where it is neither glued nor after a <c>=</c>, which names nothing it
/// reaches: each as git spells it whole, a long one by any start of its name, a short one alone or last in a cluster.
/// </param>
/// <param name="At">The operand that names the repository, counted from zero.</param>
/// <param name="Every">Whether every operand from <paramref name="At"/> on names one.</param>
/// <param name="Lookup">How git looks each such word up: a remote's name first, a group's too, a configured remote or group alone, or an address alone.</param>
/// <param name="All">
/// The options with which git reaches every configured remote its skip settings leave: each as <paramref name="Valued"/>
/// spells one, a long one's negation (<c>--no-</c> and its name, or any start of it) read as git's parse-options reads it,
/// the last given winning; none where null.
/// </param>
/// <param name="Configured">
/// The options with which git takes each operand for a configured remote or group alone, and refuses any other: each as
/// <paramref name="Valued"/> spells one, a long one's negation read so, the last given winning; none where null.
/// </param>
/// <param name="Unnamed">What git reaches where no word names a repository.</param>
/// <param name="Push">Whether it reaches the addresses a remote pushes to, weighed beside the one it fetches from.</param>
/// <param name="Unsure">
/// The options whose value one git takes from the next word and another only glued (<c>pull</c>'s <c>-j</c>): given alone,
/// the count of the operands from there is not known, and every one from there is weighed; none where null.
/// </param>
/// <param name="Subcommands">The subcommands its first operand names that reach a repository by what they name, each with its grammar; none where null.</param>
public sealed record GitRepositoryWords(
    IReadOnlyList<string> Valued,
    int At = 0,
    bool Every = false,
    GitWordLookup Lookup = GitWordLookup.Remote,
    IReadOnlyList<string>? All = null,
    IReadOnlyList<string>? Configured = null,
    GitRemoteDefault Unnamed = GitRemoteDefault.None,
    bool Push = false,
    IReadOnlyList<string>? Unsure = null,
    IReadOnlyDictionary<string, GitRepositoryWords>? Subcommands = null);
