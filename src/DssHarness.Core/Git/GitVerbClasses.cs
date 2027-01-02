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
    /// Whether the question whose verb is at <paramref name="at"/> can have git look whether a repository stands in a directory of the
    /// tree: every one but <c>check-ignore</c>, which reads the ignore files on the way to the paths it is given alone (measured: git 2.56).
    /// </summary>
    /// <param name="arguments">The command's arguments, as git takes them.</param>
    /// <param name="at">Where its verb is.</param>
    public static bool LooksForRepositories(IReadOnlyList<string> arguments, int at) => arguments[at] != "check-ignore";

    /// <summary>
    /// Whether the question whose verb is at <paramref name="at"/> has git enter directories its ignore rules leave out, though the index
    /// holds nothing there: a listing of the untracked that is given no rules, or of the ignored one by one, and a search told to pass the rules over.
    /// </summary>
    /// <param name="arguments">The command's arguments, as git takes them.</param>
    /// <param name="at">Where its verb is.</param>
    public static bool EntersIgnored(IReadOnlyList<string> arguments, int at)
    {
        var options = arguments.Skip(at + 1).TakeWhile(word => word != "--").Where(word => word.StartsWith('-')).ToHashSet(StringComparer.Ordinal);

        return arguments[at] switch
        {
            "ls-files" => !options.Contains("--exclude-standard") || (options.Contains("--ignored") && !options.Contains("--directory")) || options.Contains("-i"),
            "status" => options.Any(option => option.StartsWith("--ignored", StringComparison.Ordinal) && option is not ("--ignored=matching" or "--ignored=no")),
            "grep" => options.Contains("--no-exclude-standard") || options.Contains("--no-index"),
            _ => false,
        };
    }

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
    /// meets it whatever it names. Each with what it names, and where git reads a name of it that is not whole from
    /// (<see cref="GitNamedForm.From"/>), as git's own source reads each: <c>notes</c>, <c>pack-objects</c>,
    /// <c>maintenance</c>, <c>repack</c> and <c>gc</c> - set up at the work tree's top, which git moves to - from there, the
    /// name used as given; <c>config</c>, <c>tag</c>, <c>merge-file</c>, <c>fast-import</c> - the start of each name
    /// git's prefix of where it is asked - and <c>index-pack</c>, which moves back there, from where git is asked;
    /// <c>rev-parse</c>'s from where it is asked until a word before it has git find its repository, and from the top after.
    /// </summary>
    public static IReadOnlyDictionary<string, GitNamedForm> NamingForms { get; } = new Dictionary<string, GitNamedForm>(StringComparer.Ordinal)
    {
        ["rev-parse"] = new(["--resolve-git-dir"], From: GitNameBase.Asked | GitNameBase.Top, Abbreviated: false), // a directory it reads as a git directory
        ["ls-remote"] = new([], Repository: new(["--upload-pack", "--exec", "--sort", "-o", "--server-option"], Unnamed: GitRemoteDefault.Fetch)), // the repository, then patterns; none, the branch's remote
        ["config"] = new(["--file", "-f"]), // the file it reads or writes
        ["index-pack"] = new(["-o"], Operands: true, Abbreviated: false), // the pack it is handed, the index it writes
        ["pack-objects"] = new([], Operands: true, From: GitNameBase.Top), // the base of the names of the packs it writes
        ["repack"] = new(["--expire-to", "--filter-to"], From: GitNameBase.Top, Exact: ["--filter"]), // the base of the names of the packs it writes of what it prunes, or filters out; --filter, a spec
        ["gc"] = new(["--expire-to"], From: GitNameBase.Top), // as repack's, which it runs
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
        ["push"] = new(["--repo"], Repository: new(
            ["--receive-pack", "--exec", "-o", "--push-option", "--recurse-submodules"],
            Lookup: GitWordLookup.RemoteOrGroup,
            Unnamed: GitRemoteDefault.Push,
            Push: true)), // the repository or group, then refspecs, past the options builtin/push.c (git 2.43) takes the next word for; none, the branch's push remote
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
        ["maintenance"] = new(["--config-file"], From: GitNameBase.Top), // the configuration it registers the repository in
        ["tag"] = new([new("--file", GitOptionValue.FileNamed), new("-F", GitOptionValue.FileNamed)]), // the file of the message
        ["notes"] = new(["--file", "-F"], From: GitNameBase.Top), // the file of the note
        ["fast-import"] = new(
            [
                new("--import-marks", Moved: true),
                new("--import-marks-if-exists", Moved: true),
                new("--export-marks", Moved: true),
                "--export-pack-edges",
                new("--rewrite-submodules-from", GitOptionValue.Paired),
                new("--rewrite-submodules-to", GitOptionValue.Paired),
            ],
            Unweighed: ["--allow-unsafe-features"],
            Relative: new("--relative-marks", "info/fast-import"),
            Abbreviated: false), // the files of the marks, which that option lets its input name, the edges, a submodule's marks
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
/// What a git verb that opens no name of the work tree of its own opens - a file it reads or writes, a repository it
/// reaches at a path on this machine (<see cref="GitVerbClasses.NamingForms"/>) - as its command line names it, read by its
/// one reader (<see cref="GitMirrors.NamesOf"/>).
/// </summary>
/// <param name="Options">
/// The options whose value is such a name, each once, with every trait of it - how its value holds the name and whether
/// <paramref name="Relative"/>'s option moves where git reads it from (<see cref="GitNamedOption"/>): a long one given its
/// value as the next word or after a <c>=</c>, by its whole name or, where the verb's parser takes one
/// (<paramref name="Abbreviated"/>), any start of it, as git takes a start for the option it begins; a short one given its
/// value as the next word or glued to it, alone or in a cluster of short options. An option given twice, or moved by no
/// such option, is refused where the form is made, and so is a name not spelled as git spells an option whole - a <c>-</c>
/// first and no <c>=</c>, which no word would be read as; the list is copied there, so nothing changes it after it is
/// checked.
/// </param>
/// <param name="Operands">
/// Whether each word that is no option names one - a value an option takes as the next word among them, weighed all the
/// same - and every word after a <c>--end-of-options</c> or a <c>--</c>.
/// </param>
/// <param name="Repository">
/// Where what it names are repositories, which of its words name one, by git's own grammar (<see cref="GitRepositoryWords"/>):
/// an address git reaches by another transport than a path on this machine names none (<see cref="GitTransport.Of"/>),
/// and a <c>file://</c> address names the path after it; null where what it names are no repositories.
/// </param>
/// <param name="Always">Whether every form of it opens a name of the work tree, or makes a work tree, whatever it names.</param>
/// <param name="Unweighed">
/// The options that let its input name what it opens, where no name is there to weigh; none where null. One that is also
/// a name of <paramref name="Options"/> or an entry of <paramref name="Exact"/> is refused where the form is made: a word
/// would be one entry or the other.
/// </param>
/// <param name="From">
/// Where git reads a file's name of it that is not whole from, as git's own source reads it: where git is asked - the
/// name made whole by git's prefix of it, or read once git moves back there - or the work tree's top, which a verb git sets
/// up moves to before it reads a name as given; both where which one depends on the words before it, each weighed. Never
/// none, which would weigh no name git opens, and never the git directory, which only <paramref name="Relative"/>'s option
/// reads a name from: refused where it is made.
/// </param>
/// <param name="Relative">
/// The option that has git read the names of its options marked moved (<see cref="GitNamedOption.Moved"/>) from a directory
/// of the git directory instead; none where null. Its option is an entry of the form as each listed one is, read by its
/// whole name or, where the parser takes one (<paramref name="Abbreviated"/>), a start of it, and so is its negation: one
/// that is also an entry of <paramref name="Options"/>, <paramref name="Unweighed"/> or <paramref name="Exact"/> is refused
/// where the form is made, a word being one entry alone.
/// </param>
/// <param name="Exact">
/// The verb's other options a listed one starts with, which git's parse-options, given one whole, reads as itself and
/// never as a start of the listed one; none where null. One that is also a name of <paramref name="Options"/> or an entry
/// of <paramref name="Unweighed"/> is refused where the form is made: its value would never be weighed, or its input's
/// naming never refused.
/// </param>
/// <param name="Abbreviated">
/// Whether the verb's parser takes a start of a long option's name for the option it begins: git's parse-options, which
/// takes a whole name at once however many longer names it starts (<c>parse_long_opt</c>'s
/// <c>skip_prefix(arg_start, long_name, &amp;rest)</c>), and a start of one option alone (<c>register_abbrev</c>) - a
/// start of two an <c>ambiguous option</c> error, which runs nothing; false where the verb reads its options itself by
/// whole names alone, a word it does not know refused before anything runs. So git v2.47.0's own source reads them:
/// <c>fast-import</c>'s <c>parse_argv</c> hands each word after <c>--</c> to <c>parse_one_option</c> and
/// <c>parse_one_feature</c>, which match whole names - the <c>import-marks</c> feature's whole, its value after a <c>=</c>
/// alone (<c>skip_prefix</c>), and <c>relative-marks</c> whole (<c>!strcmp</c>) - and dies on any other
/// (<c>die("unknown option --%s", a)</c>); <c>index-pack</c>'s <c>cmd_index_pack</c> matches each word that starts with
/// <c>-</c> whole (<c>!strcmp(arg, "-o")</c>, its value the next word) and answers any other with its usage; and
/// <c>rev-parse</c> reads <c>!strcmp(arg, "--resolve-git-dir")</c>.
/// </param>
/// <exception cref="ArgumentException">
/// An option is given twice, is moved and no option moves it, or is an entry of <see cref="Unweighed"/> or
/// <see cref="Exact"/> too; an entry of <see cref="Unweighed"/> is one of <see cref="Exact"/> too; <see cref="Relative"/>'s
/// option is an entry of any of the three; or a name of any of the three does not start with a <c>-</c> or holds a
/// <c>=</c> - the one check of every grammar's options (<see cref="GitOptionSpelling"/>).
/// </exception>
public sealed record GitNamedForm(
    IReadOnlyList<GitNamedOption> Options,
    bool Operands = false,
    GitRepositoryWords? Repository = null,
    bool Always = false,
    IReadOnlyList<string>? Unweighed = null,
    GitNameBase From = GitNameBase.Asked,
    GitRelativeNames? Relative = null,
    IReadOnlyList<string>? Exact = null,
    bool Abbreviated = true)
{
    /// <summary>Where what it names are repositories, which of its words name one; null where what it names are none.</summary>
    public GitRepositoryWords? Repository { get; } = Repository;

    /// <summary>The options that let its input name what it opens, copied where the form is made (<see cref="Options"/>); none where null.</summary>
    public IReadOnlyList<string>? Unweighed { get; } = Unweighed is null ? null : [.. Unweighed];

    /// <summary>The verb's other options a listed one starts with, copied where the form is made (<see cref="Options"/>); none where null.</summary>
    public IReadOnlyList<string>? Exact { get; } = Exact is null ? null : [.. Exact];

    /// <summary>
    /// The option that has git read the names of the options it moves from a directory of the git directory: set by the
    /// form's making alone, with the options it moves (<see cref="Options"/>).
    /// </summary>
    public GitRelativeNames? Relative { get; } = Relative;

    /// <summary>Where git reads a file's name of it that is not whole from: where it is asked, the top, or both - refused where it is made otherwise.</summary>
    /// <exception cref="ArgumentOutOfRangeException">It is none, or holds the git directory.</exception>
    public GitNameBase From
    {
        get => _from;
        init => _from = ReadFromAskedOrTop(value);
    }

    /// <summary><see cref="From"/>, checked where it was made.</summary>
    private readonly GitNameBase _from = ReadFromAskedOrTop(From);

    /// <summary>
    /// The options whose value is such a name, as the form's maker gives them, checked and copied where it is made; nothing
    /// sets them after.
    /// </summary>
    public IReadOnlyList<GitNamedOption> Options { get; } = Checked(Options, Relative, Unweighed, Exact);

    /// <summary>
    /// Which entry of the form the long option named <paramref name="name"/> is - read to its exact extent, up to a
    /// <c>=</c> or the word's end - as the verb's parser reads it, the one owner of that: one of <see cref="Exact"/>, which
    /// git reads as itself, naming nothing (<c>Itself</c>), as a name of two letters or fewer does; else, a whole name
    /// first, as every parser takes one whole, an entry of <see cref="Unweighed"/>, then of <see cref="Options"/>, then
    /// <see cref="Relative"/>'s option (<c>Relative</c> true) or its negation (false); then, where the parser takes a start
    /// of a name (<see cref="Abbreviated"/>), the first of each it starts, in that order - one git reads as that entry where
    /// it starts no other option, and where it starts two refuses, running nothing, so weighing it is the reading that
    /// refuses. None of them where it is no entry.
    /// </summary>
    /// <param name="name">The long option's name as given, its <c>--</c> with it.</param>
    internal (bool Itself, string? Unweighed, GitNamedOption? Option, bool? Relative) EntryOf(string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        if (name.Length <= 2 || Exact?.Contains(name, StringComparer.Ordinal) is true)
        {
            return (true, null, null, null);
        }

        if (Unweighed?.FirstOrDefault(one => string.Equals(one, name, StringComparison.Ordinal)) is { } whole)
        {
            return (false, whole, null, null);
        }

        if (Options.FirstOrDefault(one => string.Equals(one.Name, name, StringComparison.Ordinal)) is { } named)
        {
            return (false, null, named, null);
        }

        if (Moving(name, whole: true) is { } moving)
        {
            return (false, null, null, moving);
        }

        if (!Abbreviated)
        {
            return default;
        }

        if (Unweighed?.FirstOrDefault(one => one.StartsWith(name, StringComparison.Ordinal)) is { } started)
        {
            return (false, started, null, null);
        }

        return Options.FirstOrDefault(one => one.Name.Length > 2 && one.Name.StartsWith(name, StringComparison.Ordinal)) is { } begun
            ? (false, null, begun, null)
            : (false, null, null, Moving(name, whole: false));
    }

    /// <summary>
    /// Whether the long option named <paramref name="name"/> is <see cref="Relative"/>'s option (true) or its negation -
    /// <c>--no-</c> and its name (<see cref="GitOptionSpelling.Negated"/>) - (false), by its whole name or, where not
    /// <paramref name="whole"/>, a start of it; null where it is neither, or the form has no such option.
    /// </summary>
    /// <param name="name">The long option's name as given, its <c>--</c> with it.</param>
    /// <param name="whole">Whether only the whole name is read, not a start of it.</param>
    private bool? Moving(string name, bool whole)
    {
        if (Relative is not { Option: var option })
        {
            return null;
        }

        bool Reads(string given) => whole ? string.Equals(option, given, StringComparison.Ordinal) : option.StartsWith(given, StringComparison.Ordinal);

        return Reads(name) ? true : GitOptionSpelling.Negated(name) is { } negated && Reads(negated) ? false : (bool?)null;
    }

    /// <summary>
    /// A copy of <paramref name="options"/> where each is given once, every one moved has <paramref name="relative"/> to
    /// move it, every name of <paramref name="options"/>, <paramref name="unweighed"/> and <paramref name="exact"/> starts
    /// with a <c>-</c> and holds no <c>=</c> - a command line's option read up to its <c>=</c>, and a word with no <c>-</c>
    /// first no option, one otherwise would never be read as itself, and the value it names never weighed - and no name is
    /// in more than one of them or is <paramref name="relative"/>'s option, checked where it was made
    /// (<see cref="GitRelativeNames.Option"/>); refused otherwise, naming the first that is not, and the two entries it is: a command line's
    /// option is read as one entry alone (<see cref="EntryOf"/>), so another entry's traits - its being moved among them,
    /// its value weighed at all, its input's naming refused - would be dropped, and a name git reads from the git directory
    /// where the input or the command line says would be weighed from elsewhere alone. Checked once, the form whole, for
    /// only its making sets them, <see cref="Relative"/>, <see cref="Unweighed"/> and <see cref="Exact"/> - no copy changes
    /// any, so none is judged against another halfway, and nothing changes them after.
    /// </summary>
    private static IReadOnlyList<GitNamedOption> Checked(IReadOnlyList<GitNamedOption> options, GitRelativeNames? relative, IReadOnlyList<string>? unweighed, IReadOnlyList<string>? exact)
    {
        ArgumentNullException.ThrowIfNull(options);

        var given = new HashSet<string>(StringComparer.Ordinal);
        IReadOnlyList<GitNamedOption> copied = [.. options];

        foreach (var option in copied)
        {
            if (!given.Add(option.Name))
            {
                throw new ArgumentException($"the option '{option.Name}' is given twice, and one entry of a form says all its value names", nameof(Options));
            }

            if (option.Moved && relative is null)
            {
                throw new ArgumentException($"the option '{option.Name}' is moved, and no option of its form moves it", nameof(Options));
            }
        }

        // A word is one entry alone (EntryOf): a name is in at most one of the three lists, each held to those before it, so
        // one in two is refused naming both - whichever two, as EntryOf reads one entry and drops the other's traits.
        var entries = new Dictionary<string, string>(StringComparer.Ordinal);
        (IEnumerable<string> Names, string Entry, string Parameter)[] lists =
        [
            (copied.Select(option => option.Name), "one whose value names", nameof(Options)),
            (unweighed ?? [], "one that lets the input name", nameof(Unweighed)),
            (exact ?? [], "one git reads as itself, naming nothing", nameof(Exact)),
            (relative is null ? [] : [relative.Option], "the one that has git read the moved options' names from its git directory", nameof(Relative)),
        ];

        foreach (var (names, entry, parameter) in lists)
        {
            foreach (var name in names.Distinct(StringComparer.Ordinal))
            {
                GitOptionSpelling.Check(name, parameter);

                if (!entries.TryAdd(name, entry))
                {
                    throw new ArgumentException($"the option '{name}' is both {entries[name]} and {entry}, and a word is one entry alone", parameter);
                }
            }
        }

        return copied;
    }

    /// <summary><paramref name="from"/> where it reads a name from where git is asked, the top, or both; refused otherwise.</summary>
    private static GitNameBase ReadFromAskedOrTop(GitNameBase from)
        => from is GitNameBase.Asked or GitNameBase.Top or (GitNameBase.Asked | GitNameBase.Top)
            ? from
            : throw new ArgumentOutOfRangeException(nameof(From), from, "a name form reads a name from where git is asked, from the top, or from both: never from none, which weighs no name, and from the git directory only by its Relative option");
}

/// <summary>Where git reads a file's name that is not whole from (<see cref="GitNamedForm.From"/>): one or more of them, each weighed.</summary>
[Flags]
public enum GitNameBase
{
    /// <summary>The directory git is asked in.</summary>
    Asked = 1,

    /// <summary>The work tree's top, where git, set up, has moved.</summary>
    Top = 2,

    /// <summary>A directory of the git directory a form names (<see cref="GitRelativeNames.Directory"/>), held to it.</summary>
    GitDirectory = 4,
}

/// <summary>
/// The option with which git reads the names of the options it moves (<see cref="GitNamedOption.Moved"/>) given after it
/// from <paramref name="Directory"/> of its common git directory, as git's <c>fast-import</c> reads its marks' files with <c>--relative-marks</c> (its
/// <c>make_fast_import_path</c>, <c>info</c> being of the common directory in git's <c>path.c</c>), and its negation
/// (<c>--no-</c> and its name) from where git is asked, the last given before a name winning - each by its whole name or,
/// where the verb's parser takes one, a start of it, as every entry of its form is read (<see cref="GitNamedForm.EntryOf"/>),
/// <c>fast-import</c> reading both whole. Neither
/// given before a name, the input may have had git read it so - <c>fast-import</c> reads a <c>feature relative-marks</c>
/// at the head of its input, which no option guards, before its command line - so it is weighed from both.
/// </summary>
/// <param name="Option">
/// The option, as git spells a long option whole - <c>--</c> and its name, no <c>=</c> - refused where it is made otherwise
/// (<see cref="GitOptionSpelling.Long"/>): no word would be read as it, or as its negation.
/// </param>
/// <param name="Directory">The directory of the common git directory, its names parted by <c>/</c>.</param>
/// <exception cref="ArgumentException"><paramref name="Option"/> is not spelled as git spells a long option whole.</exception>
public sealed record GitRelativeNames(string Option, string Directory)
{
    /// <summary>The option, checked where it is made (<see cref="GitOptionSpelling.Long"/>); nothing sets it after.</summary>
    public string Option { get; } = GitOptionSpelling.Long(Option, nameof(Option));
}

/// <summary>
/// An option of a git verb's form whose value names what the form names (<see cref="GitNamedForm.Options"/>), with every
/// trait of it in one place.
/// </summary>
/// <param name="Name">
/// The option, as git spells it whole - a <c>-</c> first and no <c>=</c>, refused where its form is made otherwise
/// (<see cref="GitNamedForm.Options"/>): a long one given its value as the next word or after a <c>=</c>, by its whole name
/// or, where its verb's parser takes one (<see cref="GitNamedForm.Abbreviated"/>), any start of it, as git takes a start for
/// the option it begins - a whole name first (<see cref="GitNamedForm.EntryOf"/>); a short one given its value as the next
/// word or glued to it, alone or in a cluster of short options.
/// </param>
/// <param name="Value">How its value holds the name (<see cref="GitOptionValue"/>).</param>
/// <param name="Moved">
/// Whether its form's <see cref="GitNamedForm.Relative"/> option moves where git reads its name from, to a directory of the
/// git directory; refused where the form has no such option.
/// </param>
public sealed record GitNamedOption(string Name, GitOptionValue Value = GitOptionValue.Name, bool Moved = false)
{
    /// <summary>An option whose whole value is the name, read from where its form says.</summary>
    /// <param name="name">The option, as git spells it whole.</param>
    public static implicit operator GitNamedOption(string name) => new(name);
}

/// <summary>How the value of an option of a form holds the name it gives (<see cref="GitNamedOption.Value"/>).</summary>
public enum GitOptionValue
{
    /// <summary>The value is the name.</summary>
    Name,

    /// <summary>A word, a <c>:</c> and a file's name: the name after the first <c>:</c>, as git splits it.</summary>
    Paired,

    /// <summary>A file's name git's parse-options reads as one (its <c>OPT_FILENAME</c>), passing over a leading <c>:(optional)</c> before it makes the rest whole.</summary>
    FileNamed,
}

/// <summary>
/// Which operands of a verb name a repository it reaches, by git's own grammar (<see cref="GitNamedForm.Repository"/>), and
/// what it reaches where they name none; besides the options of its form (<see cref="GitNamedForm.Options"/>): the operand
/// at <paramref name="At"/>, or every one from it on, counted past its options and the values they take, each looked up as
/// <paramref name="Lookup"/> says - as a configured remote or group alone where an option of <paramref name="Configured"/>
/// is given; every configured remote its skip settings leave where an option of <paramref name="All"/> is; and where no
/// word names one, what git reaches then (<paramref name="Unnamed"/>). Where it has subcommands, its first operand names
/// one, whose own grammar reads the words after it, and a subcommand not listed names none. Every other operand - a
/// refspec, a pattern, a subcommand's word, a remote's name a subcommand reads or writes its configuration by - names no
/// repository. Which addresses each word and default reaches is git's own answer, asked of git
/// (<see cref="GitRemotes.Chosen"/>).
/// </summary>
/// <param name="Valued">
/// The options that take a value, as the next word where it is neither glued nor after a <c>=</c>, which names nothing it
/// reaches: each as git spells it whole, a long one by any start of its name, a short one alone or last in a cluster.
/// </param>
/// <param name="At">The operand that names one, counted from zero.</param>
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
/// <param name="Subcommands">
/// The subcommands its first operand names that name one by what they name, each with its grammar - held to the same
/// spelling where it is made; none where null.
/// </param>
/// <exception cref="ArgumentException">
/// An option of <paramref name="Valued"/>, <paramref name="All"/>, <paramref name="Configured"/> or
/// <paramref name="Unsure"/> is not spelled as git spells an option whole (<see cref="GitOptionSpelling"/>), the check every
/// form's option is held to; or a subcommand is spelled as an option, which git never reads as a subcommand.
/// </exception>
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
    IReadOnlyDictionary<string, GitRepositoryWords>? Subcommands = null)
{
    /// <summary>The options that take a value as the next word, copied where it is made and each spelled as git spells an option whole.</summary>
    public IReadOnlyList<string> Valued { get; } = GitOptionSpelling.Whole(Valued, nameof(Valued));

    /// <summary>The options with which git reaches every configured remote, copied and checked so; none where null.</summary>
    public IReadOnlyList<string>? All { get; } = All is null ? null : GitOptionSpelling.Whole(All, nameof(All));

    /// <summary>The options with which git takes each operand for a configured remote or group alone, copied and checked so; none where null.</summary>
    public IReadOnlyList<string>? Configured { get; } = Configured is null ? null : GitOptionSpelling.Whole(Configured, nameof(Configured));

    /// <summary>The options whose value one git takes from the next word and another only glued, copied and checked so; none where null.</summary>
    public IReadOnlyList<string>? Unsure { get; } = Unsure is null ? null : GitOptionSpelling.Whole(Unsure, nameof(Unsure));

    /// <summary>
    /// The subcommands its first operand names that name one, copied where it is made - each a word git reads as a
    /// subcommand, its grammar held to the same checks where it was made; none where null.
    /// </summary>
    public IReadOnlyDictionary<string, GitRepositoryWords>? Subcommands { get; } = Subcommands is null ? null : GitOptionSpelling.Subcommands(Subcommands, nameof(Subcommands));
}

/// <summary>
/// The one check of how an option a git grammar lists is spelled - every list of a name form (<see cref="GitNamedForm"/>)
/// and of a repository's grammar (<see cref="GitRepositoryWords"/>): as git spells an option whole, a <c>-</c> first and no
/// <c>=</c>. A command line's option is read up to its <c>=</c>, and a word with no <c>-</c> first is no option, so an
/// option listed otherwise would never be read as itself, and what it names, or how it reads the words after it, never
/// weighed.
/// </summary>
public static class GitOptionSpelling
{
    /// <summary><paramref name="name"/>, an option a grammar lists, spelled as git spells an option whole; refused otherwise, naming it.</summary>
    /// <param name="name">The option.</param>
    /// <param name="parameter">The list it is in, as a refusal names it.</param>
    /// <exception cref="ArgumentException"><paramref name="name"/> has no <c>-</c> first, or holds a <c>=</c>.</exception>
    public static void Check(string name, string parameter)
    {
        ArgumentNullException.ThrowIfNull(name);

        if (!name.StartsWith('-') || name.Contains('=', StringComparison.Ordinal))
        {
            throw new ArgumentException($"the option '{name}' is not spelled as git spells an option whole, a '-' first and no '=', and no word would be read as it: a command line's option is read up to its '=', and a word with no '-' first is no option", parameter);
        }
    }

    /// <summary>
    /// <paramref name="name"/>, a long option a grammar names, spelled as git spells one whole (<see cref="Check"/>) with
    /// <c>--</c> and a name first; refused otherwise, naming it: a short option, read among a cluster of letters, has no
    /// negation, which git reads as <c>--no-</c> and a long one's name (<see cref="Negated"/>).
    /// </summary>
    /// <param name="name">The option.</param>
    /// <param name="parameter">Where it is named, as a refusal names it.</param>
    /// <exception cref="ArgumentException"><paramref name="name"/> is not spelled as git spells an option whole, or is no long option.</exception>
    public static string Long(string name, string parameter)
    {
        Check(name, parameter);

        return name.Length > LongStart.Length && name.StartsWith(LongStart, StringComparison.Ordinal)
            ? name
            : throw new ArgumentException($"the option '{name}' is not a long option, '{LongStart}' and its name, and no word would be read as its negation, '{NoStart}' and its name", parameter);
    }

    /// <summary>
    /// The long option the long option named <paramref name="name"/> negates, as git's parse-options reads <c>--no-</c> and
    /// an option's name: <c>--</c> and the rest; null where it negates none.
    /// </summary>
    /// <param name="name">The long option's name as given, its <c>--</c> with it.</param>
    public static string? Negated(string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        return name.Length > NoStart.Length && name.StartsWith(NoStart, StringComparison.Ordinal) ? LongStart + name[NoStart.Length..] : null;
    }

    /// <summary>The start of a long option's name.</summary>
    private const string LongStart = "--";

    /// <summary>The start of a long option's negation, as git's parse-options reads it.</summary>
    private const string NoStart = "--no-";

    /// <summary><paramref name="names"/>, copied, each spelled as git spells an option whole (<see cref="Check"/>); refused otherwise, naming the first that is not.</summary>
    /// <param name="names">The options a grammar lists.</param>
    /// <param name="parameter">The list, as a refusal names it.</param>
    /// <exception cref="ArgumentException">An option is not spelled as git spells one whole.</exception>
    public static IReadOnlyList<string> Whole(IEnumerable<string> names, string parameter)
    {
        ArgumentNullException.ThrowIfNull(names);

        IReadOnlyList<string> copied = [.. names];

        foreach (var name in copied)
        {
            Check(name, parameter);
        }

        return copied;
    }

    /// <summary>
    /// <paramref name="subcommands"/>, copied and compared exactly as git compares a subcommand's name, each a word git reads
    /// as one - no <c>-</c> first, which git reads as an option before any subcommand - and refused otherwise, naming it.
    /// </summary>
    /// <param name="subcommands">The subcommands a grammar lists, each with its own grammar.</param>
    /// <param name="parameter">The list, as a refusal names it.</param>
    /// <exception cref="ArgumentException">A subcommand is blank, or spelled as an option.</exception>
    public static IReadOnlyDictionary<string, GitRepositoryWords> Subcommands(IReadOnlyDictionary<string, GitRepositoryWords> subcommands, string parameter)
    {
        ArgumentNullException.ThrowIfNull(subcommands);

        var copied = new Dictionary<string, GitRepositoryWords>(StringComparer.Ordinal);

        foreach (var (name, grammar) in subcommands)
        {
            if (string.IsNullOrWhiteSpace(name) || name.StartsWith('-'))
            {
                throw new ArgumentException($"the subcommand '{name}' is not a word git reads as one: a word with a '-' first is an option, and a blank one names nothing", parameter);
            }

            copied.Add(name, grammar);
        }

        return copied;
    }
}
