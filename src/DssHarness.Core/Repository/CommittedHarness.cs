using System.Text;
using DssHarness.Core.Configuration;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Hosts;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;
using DssHarness.Core.Runners;

namespace DssHarness.Core.Repository;

/// <summary>
/// Where a leg tool's run reads the tree's <see cref="HarnessLayout.DirectoryName"/> from: the commit the tree's HEAD named
/// as the call began, taken before its check (<see cref="HarnessConfigAtHead.CheckedAsync"/>) - its directory's copy, kept
/// in a place of the run's own at its address (<see cref="AddressOf"/>), written once by the first call whose commit holds
/// it and read by every call after it
/// (<see cref="WrittenOutAsync"/>), never the working tree, which another agent may
/// write between that check and the read, and never into it; and what <c>run_runner</c> offers is read from, the commit
/// HEAD named as the leg tools were given, its copy kept so in the same place. The one member a run's request
/// says it by - <see cref="Application.Legs.LegWorkRequest.Committed"/>, handed on as
/// <see cref="Runs.LegRunRequest.Committed"/>, <see cref="RunnerRunRequest.Committed"/> and
/// <see cref="Testing.TestRequest.Committed"/> - so the configuration the run is placed by, each action its legs run and each
/// file beside it are read from the one commit, and no two members can name two. Null on each where the tree's own files
/// are read - a person's command - and for a leg that works in a copy, which its sync gave the commit's files. Made by one
/// maker alone (<see cref="Of"/>, which <see cref="MaterializeAsync"/> makes it by), and no member of it changed after, so
/// its configuration is always the one read from its <see cref="Root"/>.
/// </summary>
public sealed class CommittedHarness
{
    private CommittedHarness(
        string tree,
        string commit,
        string root,
        HarnessConfig config,
        string worktreesRoot,
        StringComparison comparison,
        IReadOnlyDictionary<string, string> followed,
        IReadOnlyDictionary<string, string> refused,
        IEnumerable<string> directories,
        IEnumerable<(string At, bool Executable)> written,
        string? own)
    {
        Tree = tree;
        Commit = commit;
        Root = root;
        Config = config;
        WorktreesRoot = worktreesRoot;
        Comparison = comparison;
        Followed = followed;
        Refused = refused;
        _directories = new HashSet<string>(directories, StringComparer.FromComparison(comparison));
        _written = [.. written];
        _own = own;

        foreach (var link in refused.Keys)
        {
            for (var slash = link.IndexOf('/'); slash > 0; slash = link.IndexOf('/', slash + 1))
            {
                Work.Step();
                _holding.TryAdd(link[..slash], link);
            }
        }
    }

    /// <summary>
    /// The name of the directory of a run's own - an orchestrator's, a side-task's - each commit's
    /// <see cref="HarnessLayout.DirectoryName"/> its leg tools read is copied into, one copy for each address of it
    /// (<see cref="AddressOf"/>, by <see cref="MaterializeAsync"/>).
    /// </summary>
    public const string DirectoryName = "committed";

    /// <summary>The tree checked, the top of its work tree.</summary>
    public string Tree { get; }

    /// <summary>
    /// The commit, its full id: the one the tree's HEAD named as a leg tool's call began, before its check - or as the leg
    /// tools were given, for what <c>run_runner</c> offers (<see cref="HarnessHead.Taken"/>).
    /// </summary>
    public string Commit { get; }

    /// <summary>
    /// The copy of the commit's <see cref="HarnessLayout.DirectoryName"/>, as the tree holds it under its top, kept at its
    /// address (<see cref="AddressOf"/>, by <see cref="MaterializeAsync"/>) - one copy, never rewritten, for every call whose
    /// commit holds it, read by this build, its files written read-only, so no one edits it: what the tool reads in the
    /// place of the tree's - its
    /// configuration (<see cref="ConfigFile"/>, by <see cref="MaterializeAsync"/>) and each action
    /// (<see cref="ActionAt"/>) - and hands a build (<see cref="HandedToTheBuild"/>), and what a copy of the tree is given
    /// of it (<see cref="WrittenFiles"/>) - never a step, which is handed the call's own copy (<see cref="Started"/>).
    /// </summary>
    public string Root { get; }

    /// <summary>The configuration the commit holds, read from what was written.</summary>
    public HarnessConfig Config { get; }

    /// <summary>
    /// The configured worktrees root the commit was written out by, among the tool's own state: a place of the tree's
    /// <see cref="HarnessLayout.DirectoryName"/> where it lies there, as it does by default, which no commit holds.
    /// </summary>
    public string WorktreesRoot { get; }

    /// <summary>
    /// How the machine the commit was written out on compares paths (<see cref="PathCase.Compared"/>) - the machine whose
    /// run in the tree reads it: what every reading of a path at the commit (<see cref="Refusing"/>) compares it with the
    /// tree by, so no reader of it is handed a comparison of its own to give.
    /// </summary>
    public StringComparison Comparison { get; }

    /// <summary>The commit's actions directory, as written: where a run in the tree reads each action, and each file beside it.</summary>
    public string ActionsDirectory => Under(Root, HarnessLayout.RunnerActionsDirectoryRelative);

    /// <summary>
    /// The commit's configuration file, as written: the file <see cref="Config"/> was read from, which a run given the commit
    /// reads in place of the tree's (<see cref="IHarnessContextLoader.LoadAtAsync"/>) and a sync places in a copy.
    /// </summary>
    public string ConfigFile => Under(Root, HarnessLayout.ConfigFileRelative);

    /// <summary>
    /// Each link of the commit's <see cref="HarnessLayout.DirectoryName"/> followed, by its name from the tree's top with
    /// forward separators, with the name it leads to by the one rule of a link (<see cref="ActionPath.Leads"/>), every link
    /// on the way followed too: a file or a directory the commit holds inside the actions directory, written at its own name
    /// (<see cref="MaterializeAsync"/>). What a run reads through it is read there (<see cref="Refusing"/>,
    /// <see cref="ActionAt"/>), as the tree's reader follows the link on the disk.
    /// </summary>
    internal IReadOnlyDictionary<string, string> Followed { get; }

    /// <summary>
    /// Each name of the commit's <see cref="HarnessLayout.DirectoryName"/> that is refused, from the tree's top, with its
    /// refusal - a link (<see cref="ActionPath.LinkRefused"/>), never followed, and a name not in UTF-8
    /// (<see cref="GitName.Unreadable"/>), never written: the refusal of the runner whose action it reaches or whose action's
    /// directory holds it alone (<see cref="ActionAt"/>).
    /// </summary>
    internal IReadOnlyDictionary<string, string> Refused { get; }

    /// <summary>
    /// Each directory that holds a name of <see cref="Refused"/> - a link, or a name not in UTF-8 - however deep, with one
    /// such name.
    /// </summary>
    private readonly Dictionary<string, string> _holding = new(StringComparer.Ordinal);

    /// <summary>
    /// Each directory the commit holds in its <see cref="HarnessLayout.DirectoryName"/>, the directory itself among them, by
    /// its name from the tree's top with forward separators (<see cref="DirectoriesOf"/>), compared as this machine compares
    /// paths: what a <c>..</c> of a run's path is taken after, as this system's reader takes one (<see cref="Climbed"/>).
    /// </summary>
    private readonly HashSet<string> _directories;

    /// <summary>
    /// Each place a file of the commit is written at in <see cref="Root"/>, by its name from the tree's top with forward
    /// separators, with whether it can be run there (<see cref="Written"/>): what the call's own copy is made of
    /// (<see cref="OwnCopy"/>), never what <see cref="Root"/> holds by then.
    /// </summary>
    private readonly IReadOnlyList<(string At, bool Executable)> _written;

    /// <summary>
    /// Each file the commit wrote in <see cref="Root"/>, by its name from the tree's top with forward separators, in the
    /// order written (<see cref="_written"/>): what a copy given the commit is carried of the directory
    /// (<see cref="Sync.SyncService"/>), as the call's own copy is made of it (<see cref="OwnCopy"/>) - never what
    /// <see cref="Root"/> holds besides by then, which nothing of the commit's wrote.
    /// </summary>
    internal IEnumerable<string> WrittenFiles => _written.Select(file => file.At);

    /// <summary>Those of <see cref="WrittenFiles"/> the commit holds as files that can be run, as a copy given the commit is given them.</summary>
    internal IReadOnlySet<string> ExecutableFiles => _written.Where(file => file.Executable).Select(file => file.At).ToHashSet(StringComparer.Ordinal);

    /// <summary>
    /// The call's own copy of the commit's directory, laid out as <see cref="Root"/> is, the files written so a step may
    /// write beside them (<see cref="OwnCopy"/>): what a step is started at, in and handed wherever its program, its start
    /// or a word of it lies in the copy (<see cref="Started"/>), so no call's writes there reach another's, nor the copy
    /// every call reads. Null for a reading that starts nothing - what <c>run_runner</c> offers.
    /// </summary>
    private readonly string? _own;

    /// <summary>
    /// The one maker of a commit's <see cref="HarnessLayout.DirectoryName"/> written out: <see cref="MaterializeAsync"/>
    /// makes it by this, from what it wrote, and a row by it alone, from what it says was written.
    /// </summary>
    /// <param name="tree">The tree checked, the top of its work tree.</param>
    /// <param name="commit">The commit, its full id.</param>
    /// <param name="root">The copy of the commit's directory (<see cref="Root"/>).</param>
    /// <param name="config">The configuration the commit holds, read from what was written.</param>
    /// <param name="worktreesRoot">The configured worktrees root the commit was written out by.</param>
    /// <param name="comparison">How the machine it was written out on compares paths.</param>
    /// <param name="followed">Each link followed, with the name it leads to; none where null.</param>
    /// <param name="refused">Each name refused - a link, or a name not in UTF-8 - with its refusal; none where null.</param>
    /// <param name="directories">
    /// Each directory the commit holds in its <see cref="HarnessLayout.DirectoryName"/>, from the tree's top
    /// (<see cref="DirectoriesOf"/>); none where null.
    /// </param>
    /// <param name="written">
    /// Each place a file of the commit is written at in <paramref name="root"/>, from the tree's top, with whether it can be
    /// run there: what a call's own copy is made of (<see cref="OwnCopy"/>); none where null.
    /// </param>
    /// <param name="own">
    /// The call's own copy of the commit's directory, laid out as <paramref name="root"/> is, which a step is started at, in
    /// and handed where it lies in the copy (<see cref="Started"/>); none where null, for a reading that starts nothing.
    /// </param>
    internal static CommittedHarness Of(
        string tree,
        string commit,
        string root,
        HarnessConfig config,
        string worktreesRoot,
        StringComparison comparison,
        IReadOnlyDictionary<string, string>? followed = null,
        IReadOnlyDictionary<string, string>? refused = null,
        IEnumerable<string>? directories = null,
        IEnumerable<(string At, bool Executable)>? written = null,
        string? own = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tree);
        ArgumentException.ThrowIfNullOrWhiteSpace(commit);
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(worktreesRoot);

        return new CommittedHarness(
            tree,
            commit,
            root,
            config,
            worktreesRoot,
            comparison,
            followed ?? new Dictionary<string, string>(StringComparer.Ordinal),
            refused ?? new Dictionary<string, string>(StringComparer.Ordinal),
            directories ?? [],
            written ?? [],
            own);
    }

    /// <summary>
    /// Each directory that holds one of <paramref name="names"/> - names of the commit's from the tree's top with forward
    /// separators - however deep, by its name so: the directories the commit holds, read from what it lists, each name's
    /// characters once.
    /// </summary>
    /// <param name="names">Every name the commit lists under its <see cref="HarnessLayout.DirectoryName"/>.</param>
    internal static HashSet<string> DirectoriesOf(IEnumerable<string> names)
    {
        ArgumentNullException.ThrowIfNull(names);

        var directories = new HashSet<string>(StringComparer.Ordinal);

        foreach (var name in names)
        {
            for (var slash = name.IndexOf('/'); slash > 0; slash = name.IndexOf('/', slash + 1))
            {
                Work.Step();
                directories.Add(name[..slash]);
            }
        }

        return directories;
    }

    /// <summary>
    /// Where <paramref name="path"/> is read in a run given the commit: where the one rule says (<see cref="Refusing"/>) - at
    /// the call's own copy for a step (<paramref name="step"/>), at the copy every call reads for a build - and exactly as
    /// written where it says nothing. The one reading of a path at the commit: a step's program and start
    /// (<see cref="Started"/>, <see cref="StartsIn"/>), and each path a word names (<see cref="Handing"/>), a step's and a
    /// build's alike.
    /// </summary>
    /// <param name="path">
    /// A full path, or a program's bare name or any other word that is none - one this system cannot read as a path at all,
    /// a NUL in it, among them - which is left as it is.
    /// </param>
    /// <param name="step">Whether a step reads it, at the call's own copy, rather than a build, at <see cref="Root"/>.</param>
    /// <param name="who">Who it is read for, as a refusal names them (<see cref="Refusing"/>).</param>
    /// <param name="by">What of theirs names it, as a refusal names it (<see cref="Refusing"/>).</param>
    /// <exception cref="HarnessException">
    /// Its way reaches a name of the commit that is refused (<see cref="Refused"/>), at which nothing was written: its
    /// refusal (<see cref="HarnessExit.ConfigInvalid"/>), naming <paramref name="who"/> and <paramref name="by"/>.
    /// </exception>
    /// <exception cref="InvalidOperationException">A step's path lies in the copy, and no copy of the call's own was given: a defect.</exception>
    private string Read(string path, bool step, string who, string by) => Refusing(path, step, who, by) ?? path;

    /// <summary>
    /// Where <paramref name="path"/>, a full path a step starts in, starts, or names in a word of its line or its env, or a
    /// toolchain's file or a value of its host's env the tool hands a build, is read in a run given the commit where that
    /// is not the path as written: the
    /// same path under a copy of the commit's directory where it lies in the tree's
    /// <see cref="HarnessLayout.DirectoryName"/> and is what a commit holds there by design, so an action's own directory and
    /// every script beside it are the commit's, however a line reaches them - each link of the commit on its way followed as
    /// the tree's reader follows it on the disk (<see cref="Followed"/>) - under the call's own copy for a step
    /// (<paramref name="step"/>), which it may write in as it may in the tree's and no other call reads, and under
    /// <see cref="Root"/>, which no one edits, for a build; where a link of the commit on its way led it elsewhere than its
    /// text says, to a kept place or out of the directory, the place that link leads to in the tree, never the tree's link
    /// of that name; null for every other path, read exactly as it is written, the tree's - a place the tool writes or keeps
    /// there among them (<see cref="Kept"/>), which no commit holds: a step's own directory a step writes in, what a run
    /// keeps, the tool's state and the credential slots are each where the tool makes and reads them, whichever word names
    /// them. A path read at a place keeps the separator it ends in, so a program reads a directory, or fails on a file, as it
    /// would there. Which of the three a path is, is the walk's (<see cref="Reach"/>), never a comparison of how two
    /// spellings of it read; and a way that meets a refused name of the commit is refused, whoever reads it, the refusal
    /// naming who reached it and by what of theirs - a step or a test leg's command by its program, the directory it starts
    /// in, a word as written or an env variable by its name, a build by the CMake value it sets, by that value's name
    /// (<c>its CMAKE_TOOLCHAIN_FILE</c>), or a variable of its host's env by its name, never a value filled in - beside the
    /// name's own words. The one rule of where a run given the commit reads such a path, and of the refusal of one it cannot.
    /// </summary>
    /// <param name="path">The path, or any other word (<see cref="Read"/>).</param>
    /// <param name="step">Whether a step reads it, at the call's own copy, rather than a build, at <see cref="Root"/>.</param>
    /// <param name="who">Who it is read for - <c>Step 'x' of runner 'y'</c>, a test leg's command, a leg's build.</param>
    /// <param name="by">What of theirs names it - <c>its program</c>, <c>its word '...'</c>, <c>the variable 'X' of its own env</c>, <c>its CMAKE_TOOLCHAIN_FILE</c>.</param>
    /// <exception cref="HarnessException">
    /// Its way reaches a name of the commit that is refused (<see cref="Refused"/>): its refusal (<see cref="HarnessExit.ConfigInvalid"/>),
    /// naming <paramref name="who"/> and <paramref name="by"/>.
    /// </exception>
    /// <exception cref="InvalidOperationException">A step's path lies in the copy, and no copy of the call's own was given: a defect.</exception>
    private string? Refusing(string path, bool step, string who, string by)
    {
        ArgumentNullException.ThrowIfNull(path);

        if (Reach(path) is not { } reached)
        {
            return null;
        }

        if (reached.Refusal is { } refusal)
        {
            throw new HarnessException(HarnessExit.ConfigInvalid, $"{who} reaches a refused name of the commit by {by}: {refusal}");
        }

        return reached.InCopy ? Spelt(step ? OwnRoot(path) : Root, reached.Name, path)
            : reached.Led ? Spelt(Tree, reached.Name, path)
            : null;
    }

    /// <summary>The call's own copy, which a step reads <paramref name="path"/> at; given none, a defect.</summary>
    private string OwnRoot(string path)
        => _own ?? throw new InvalidOperationException($"A step reads '{path}', in the commit's copy of {HarnessLayout.DirectoryName}, with no copy of the call's own to read it at.");

    /// <summary>
    /// What the one walk of <paramref name="path"/>'s names below the tree reaches, as this machine's system walks a path
    /// (<see cref="LinkPaths.NamesBelow"/>), each link of the commit on the way followed and each <c>..</c> after one taken
    /// where it leads (<see cref="Through(string)"/>), so the place is the tree's reader's: whether it lies in the commit's
    /// copy - in the tree's <see cref="HarnessLayout.DirectoryName"/>, no place the tool writes or keeps there - with the
    /// name, whether a link led it, and the refusal its way meets; null where it is no full path below the tree, or a word
    /// no path of this system can be, which names nothing a program could open, here or there.
    /// </summary>
    private Reached? Reach(string path)
    {
        try
        {
            if (!Path.IsPathFullyQualified(path)
                || LinkPaths.NamesBelow(Tree, path, Comparison) is not { } names
                || Through(names) is not { } walked)
            {
                return null;
            }

            return new Reached(walked.Name, walked.Led, walked.Refusal, Inside(walked.Name) && !Kept(walked.Name, WorktreesRoot, Comparison));
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    /// <summary>
    /// The full path the name <paramref name="name"/> is at under <paramref name="root"/> (<see cref="Under"/>), ending in a
    /// separator where <paramref name="path"/>, the path it is read for, ends in one.
    /// </summary>
    private static string Spelt(string root, string name, string path)
        => Under(root, name) is var under && Path.EndsInDirectorySeparator(path) && !Path.EndsInDirectorySeparator(under)
            ? under + Path.DirectorySeparatorChar
            : under;

    /// <summary>
    /// What <see cref="Reach"/> found of a path: its name from the tree's top with forward separators, whether a link of
    /// the commit was followed on its way, the refusal its way met, and whether it lies in the commit's copy.
    /// </summary>
    private readonly record struct Reached(string Name, bool Led, string? Refusal, bool InCopy);

    /// <summary>
    /// The word a run in the tree hands a step's program for <paramref name="word"/> - a word of its line, or a value of its
    /// configured env (<see cref="HandedVariables"/>): the word a person's run hands it, but where the tool knows it names a
    /// place in the tree's <see cref="HarnessLayout.DirectoryName"/>, which names that place in the call's own copy of the
    /// commit's directory (<see cref="Refusing"/>) - so the program reads what the commit holds there, never what the tree
    /// holds since, and writes where no other call reads; every other word - an address, an option, a path anywhere else -
    /// exactly as written. The tool knows a place by what the word is, never by guessing at its text (<see cref="Handing"/>).
    /// </summary>
    /// <param name="word">The word, filled in, with what is known of the places in it.</param>
    /// <param name="from">The directory the step starts in, in the tree's terms, whole.</param>
    /// <param name="who">The step it is handed to, as a refusal names it (<see cref="Refusing"/>).</param>
    /// <param name="by">What of the step's the word is - one of its line, a value of an env - as a refusal names it.</param>
    /// <exception cref="HarnessException">
    /// A place the word names reaches a name of the commit that is refused (<see cref="Refused"/>), at which nothing was
    /// written: its refusal (<see cref="HarnessExit.ConfigInvalid"/>), naming the step and the word, the runner or the test
    /// leg the word is handed by alone refused by it, before anything starts, as an action reaching one is (<see cref="ActionAt"/>).
    /// </exception>
    /// <exception cref="InvalidOperationException">It names a place in the copy, and no copy of the call's own was given: a defect.</exception>
    public string Handed(Execution.LineWord word, string from, string who, string by) => Handing(word, from, step: true, who, by);

    /// <summary>
    /// The variables a run in the tree hands a step - a runner's step, or a test invocation's runner - for
    /// <paramref name="variables"/>, each one its configuration assigns it, in their order: each value a word as configured,
    /// handed as a word of its line is (<see cref="Handed"/>) from where the step starts - so a value naming a place in the
    /// tree's <see cref="HarnessLayout.DirectoryName"/>, whole or relative to a start in the tree, names that place in the
    /// call's own copy of the commit's directory, and every other value is handed exactly as written. The one reading of a
    /// step's configured environment by the commit - a runner's env and its step's own, a test invocation's env, and what
    /// of its leg's host's env is still as configured (<see cref="Platform.LegEnvironment.HeldAsConfigured"/>), alike, a
    /// build's host's env read so too, at the copy every call reads (<see cref="HandedVariablesToTheBuild"/>); never a
    /// variable the tool sets of its own, nor one an action's inputs fill, whose values are handed as given.
    /// </summary>
    /// <param name="variables">Each variable, its name with its value as configured.</param>
    /// <param name="from">The directory the step starts in, in the tree's terms, whole.</param>
    /// <param name="who">The step they are handed to, as a refusal names it (<see cref="Refusing"/>).</param>
    /// <param name="env">Whose env they are, as a refusal names it - <c>its runner's env</c>, <c>its own env</c>, <c>its host's env</c>.</param>
    /// <exception cref="HarnessException">
    /// A place a value names reaches a name of the commit that is refused (<see cref="Refused"/>): its refusal
    /// (<see cref="HarnessExit.ConfigInvalid"/>), naming the step and the variable by its name, never its value, the runner
    /// or the test leg alone refused by it, before anything starts.
    /// </exception>
    /// <exception cref="InvalidOperationException">A value names a place in the copy, and no copy of the call's own was given: a defect.</exception>
    internal IReadOnlyList<KeyValuePair<string, string>> HandedVariables(IEnumerable<KeyValuePair<string, string>> variables, string from, string who, string env)
        => HandingVariables(variables, from, step: true, who, env);

    /// <summary>
    /// The variables a run in the tree hands a leg's build for <paramref name="variables"/> - what of its host's env is
    /// still as configured (<see cref="Platform.LegEnvironment.HeldAsConfigured"/>): as a step's are handed
    /// (<see cref="HandedVariables"/>), but a place in the tree's <see cref="HarnessLayout.DirectoryName"/> named at the copy
    /// every call reads, as the build's toolchain file is (<see cref="HandedToTheBuild"/>) - so every call whose commit holds
    /// the directory alike hands one path, and what the build records it was given changes only where that directory did.
    /// </summary>
    /// <param name="variables">Each variable, its name with its value as configured.</param>
    /// <param name="from">The directory the build's phases start in, in the tree's terms, whole.</param>
    /// <param name="who">The build they are handed to, as a refusal names it (<see cref="Refusing"/>).</param>
    /// <param name="env">Whose env they are, as a refusal names it - <c>its host's env</c>.</param>
    /// <exception cref="HarnessException">
    /// A place a value names reaches a name of the commit that is refused (<see cref="Refused"/>): its refusal
    /// (<see cref="HarnessExit.ConfigInvalid"/>), naming the build and the variable by its name, never its value, before it starts.
    /// </exception>
    internal IReadOnlyList<KeyValuePair<string, string>> HandedVariablesToTheBuild(IEnumerable<KeyValuePair<string, string>> variables, string from, string who, string env)
        => HandingVariables(variables, from, step: false, who, env);

    /// <summary>
    /// The variables a run in the tree hands a program for <paramref name="variables"/>, each value a word as configured,
    /// read where a step reads a path or where the tool does (<see cref="Handing"/>, by <paramref name="step"/>): the one
    /// reading of a configured environment by the commit, for a step and a build alike.
    /// </summary>
    private IReadOnlyList<KeyValuePair<string, string>> HandingVariables(IEnumerable<KeyValuePair<string, string>> variables, string from, bool step, string who, string env)
    {
        ArgumentNullException.ThrowIfNull(variables);

        return
        [
            .. variables.Select(variable => KeyValuePair.Create(
                variable.Key,
                Handing(Execution.LineWord.Written(variable.Value), from, step, who, $"the variable '{variable.Key}' of {env}"))),
        ];
    }

    /// <summary>
    /// The word a run in the tree hands a leg's build for <paramref name="word"/> - a CMake toolchain's file, which the tool
    /// reads: as a step's word is handed (<see cref="Handed"/>), but a place in the tree's
    /// <see cref="HarnessLayout.DirectoryName"/> named at the copy every call reads (<see cref="Read"/>), which the tool hands
    /// a build and no step, as it hands a value of the build's host's env (<see cref="HandedVariablesToTheBuild"/>) - so every
    /// call whose commit holds the directory alike hands one path, and the build configures again only where the directory
    /// it reads changed.
    /// </summary>
    /// <param name="word">The word, filled in, with what is known of the places in it.</param>
    /// <param name="from">The directory the build reads a relative one from - the project's source directory - in the tree's terms, whole.</param>
    /// <param name="who">The build it is handed to, as a refusal names it (<see cref="Refusing"/>).</param>
    /// <param name="by">What of the build's the word is - the value it sets - as a refusal names it.</param>
    /// <exception cref="HarnessException">
    /// A place the word names reaches a name of the commit that is refused (<see cref="Refused"/>): its refusal
    /// (<see cref="HarnessExit.ConfigInvalid"/>), naming the build and the value, the build alone refused by it, before it starts.
    /// </exception>
    public string HandedToTheBuild(Execution.LineWord word, string from, string who, string by) => Handing(word, from, step: false, who, by);

    /// <summary>
    /// The word a run in the tree hands a program for <paramref name="word"/>, read where a step reads a path or where the
    /// tool does (<see cref="Refusing"/>, by <paramref name="step"/>). Where a directory's name begins a path inside the
    /// word, at each of its <see cref="Execution.LineWord.Paths"/>, that path - from there to the word's end, never the
    /// text before it - is read so (<see cref="Read"/>), the last first; a value handed as it is given - an input's words, what the leg's build
    /// is given, a filter - is handed so, whatever it says; and a word of the line as configured is read as a path from
    /// where the program starts, <paramref name="from"/>, as its program reads it: an absolute one is read so, a relative
    /// one is handed as it is where the program starts in the commit's copy - the call's own (<see cref="StartsIn"/>), where
    /// it names the commit's place by itself - and read so where the program starts in the tree. Where the program starts
    /// is the walk's (<see cref="Reach"/>), as where a path is read is. A refusal names <paramref name="who"/> and
    /// <paramref name="by"/> (<see cref="Refusing"/>).
    /// </summary>
    private string Handing(Execution.LineWord word, string from, bool step, string who, string by)
    {
        ArgumentNullException.ThrowIfNull(word);
        ArgumentException.ThrowIfNullOrWhiteSpace(from);

        if (word.Paths.Count > 0)
        {
            var handed = word.Text;

            for (var index = word.Paths.Count - 1; index >= 0; index--)
            {
                var at = handed[word.Paths[index]..];

                handed = handed[..word.Paths[index]] + Read(at, step, who, by);
            }

            return handed;
        }

        if (!word.Configured)
        {
            return word.Text;
        }

        try
        {
            if (Path.IsPathFullyQualified(word.Text))
            {
                return Read(word.Text, step, who, by);
            }

            // A relative word: where the program starts in the commit's copy, it reads the commit's place by itself - one
            // reached through a refused name of the commit refused all the same, since nothing was written there.
            var whole = Path.IsPathRooted(word.Text) ? Path.GetFullPath(word.Text, from) : Path.Join(from, word.Text);

            return Refusing(whole, step, who, by) is { } named && Reach(from) is not { InCopy: true }
                ? named
                : word.Text;
        }
        catch (ArgumentException)
        {
            // A word no path of this system can be - a NUL in it - names no place a program could open.
            return word.Text;
        }
    }

    /// <summary>
    /// What a run in the tree starts a step with - a runner's step, or a test invocation's runner - given it in the tree's
    /// terms, as the step was judged: its program anchored where the step starts (<see cref="Processes.ProcessRunner.Anchored"/>)
    /// and read where a step reads it - in the call's own copy of the commit's directory where it lies in the copy
    /// (<see cref="Read"/>), so a program that writes beside itself writes where no other call reads, never in the copy
    /// every call reads - each word of its line handed so (<see cref="Handed"/>), and the
    /// directory it starts in (<see cref="StartsIn"/>). The one reading of a step's start by the commit, whoever starts the
    /// step: no step is ever handed the copy every call reads, which the tool reads, and a build it hands a CMake
    /// toolchain's file there (<see cref="HandedToTheBuild"/>) and each value of its host's env still as configured
    /// (<see cref="HandedVariablesToTheBuild"/>).
    /// </summary>
    /// <param name="program">The program, as the step names it, filled in.</param>
    /// <param name="words">Each word of its line, filled in, with what is known of the places in it.</param>
    /// <param name="from">The directory the step starts in, in the tree's terms, whole.</param>
    /// <param name="who">The step, as a refusal names it (<see cref="Refusing"/>) - <c>Step 'x' of runner 'y'</c>, a test leg's command.</param>
    /// <exception cref="HarnessException">
    /// The program, the directory it starts in or a word reaches a name of the commit that is refused (<see cref="Refused"/>):
    /// its refusal (<see cref="HarnessExit.ConfigInvalid"/>), naming the step and which of them - a word as its line writes
    /// it (<see cref="Execution.LineWord.WrittenAs"/>) - the runner or the test leg alone refused by it, before anything
    /// starts - a runner's every step's start read so before its first step runs.
    /// </exception>
    /// <exception cref="InvalidOperationException">One of them lies in the copy, and no copy of the call's own was given: a defect.</exception>
    internal (string Program, IReadOnlyList<string> Words, string WorkingDirectory) Started(
        string program,
        IEnumerable<Execution.LineWord> words,
        string from,
        string who)
    {
        ArgumentNullException.ThrowIfNull(program);
        ArgumentNullException.ThrowIfNull(words);

        // Where it starts first: its program and each word that names a place from there are read from it, so a start
        // that reaches a refused name is said as itself, never as the first word read through it.
        var startsIn = StartsIn(from, who);

        return (
            string.IsNullOrWhiteSpace(program) ? program : Read(Processes.ProcessRunner.Anchored(program, from), step: true, who, "its program"),
            [.. words.Select(word => Handed(word, from, who, $"its word '{word.WrittenAs}'"))],
            startsIn);
    }

    /// <summary>
    /// The directory a run in the tree starts a step in for <paramref name="from"/>, the directory it starts in in the tree's
    /// terms, read where a step reads a path (<see cref="Read"/>): where that lies in the commit's copy, the same place in
    /// the call's own copy of it (<see cref="_own"/>), which the step may write in as it may in the tree's, and no other call
    /// reads - never the copy every call reads by name, whose files no one edits. The one reading of where a step starts, a
    /// runner's step's and a test leg's runner's alike.
    /// </summary>
    /// <param name="from">The directory the step starts in, in the tree's terms, whole.</param>
    /// <param name="who">The step, as a refusal names it (<see cref="Refusing"/>).</param>
    /// <exception cref="HarnessException">
    /// Its way reaches a name of the commit that is refused (<see cref="Refused"/>): its refusal (<see cref="HarnessExit.ConfigInvalid"/>),
    /// naming the step and the directory it starts in.
    /// </exception>
    /// <exception cref="InvalidOperationException">It lies in the commit's copy, and no copy of the call's own was given: a defect.</exception>
    internal string StartsIn(string from, string who)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(from);

        return Read(from, step: true, who, "the directory it starts in");
    }

    /// <summary>
    /// This commit's directory with the call's own copy of it at <paramref name="own"/>, laid out as <see cref="Root"/> is:
    /// each file the commit wrote there (<see cref="_written"/>) written at its place by its bytes, read from the copy every
    /// call reads, as one that can be run where the commit holds it so, and as one a step may write beside - never
    /// read-only, as the copy's are - so a step started at, in or handed a place in the copy writes where no other call reads
    /// (<see cref="Started"/>); never what the copy holds besides by then, which no call's own copy is made of. Linear in
    /// what the commit wrote.
    /// </summary>
    /// <param name="fileSystem">Reads the copy, and writes the call's own.</param>
    /// <param name="permissions">Makes a file that can be run so.</param>
    /// <param name="own">The call's own place for it, in its records.</param>
    /// <param name="cancellationToken">The call's stop, which ends a file's put in place where it waits on a holder (<see cref="IFileSystem.WriteAtomic"/>).</param>
    /// <exception cref="IOException">
    /// A file of the copy every call reads could not be read (<see cref="CopyUnreadException"/>, said as such by
    /// <see cref="WrittenOutAsync"/>), or one of the call's own could not be written.
    /// </exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> stopped it.</exception>
    internal CommittedHarness OwnCopy(IFileSystem fileSystem, IFilePermissions permissions, string own, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentNullException.ThrowIfNull(permissions);
        ArgumentException.ThrowIfNullOrWhiteSpace(own);

        foreach (var (at, executable) in _written)
        {
            Work.Step();

            var place = Place(fileSystem, own, at);

            using (var read = Unread(() => fileSystem.OpenRead(Under(Root, at))))
            {
                fileSystem.WriteAtomic(place, into => CopiedOut(read, into), cancellationToken);
            }

            permissions.SetExecutable(place, executable);
        }

        return Of(Tree, Commit, Root, Config, WorktreesRoot, Comparison, Followed, Refused, _directories, _written, own);
    }

    /// <summary>
    /// Copies <paramref name="read"/>, a file of the copy every call reads, into <paramref name="into"/>, a read of it that
    /// fails raised as one of the copy (<see cref="Unread{T}"/>), never as a write that failed.
    /// </summary>
    private void CopiedOut(Stream read, Stream into)
    {
        var buffer = new byte[81920];

        for (var count = Unread(() => read.Read(buffer)); count > 0; count = Unread(() => read.Read(buffer)))
        {
            into.Write(buffer, 0, count);
        }
    }

    /// <summary>
    /// What <paramref name="read"/>, a read of the copy every call reads, answers; a file failure it raises raised as a read
    /// of the copy that failed (<see cref="CopyUnreadException"/>), so <see cref="WrittenOutAsync"/> words it as what it was.
    /// </summary>
    private T Unread<T>(Func<T> read)
    {
        try
        {
            return read();
        }
        catch (Exception unread) when (KnownCauses.FileFailure(unread))
        {
            throw new CopyUnreadException(Root, unread);
        }
    }

    /// <summary>
    /// How a refusal names <paramref name="path"/>, a full path in the directory written out: as the commit's file it was
    /// written from, <c>{commit}:{name}</c> - the name from the tree's top with forward separators, as git names a file of a
    /// commit - never the run's copy of it, which no one edits and which goes with the run's own place; any other path as
    /// it is. The reverse of where a path is read at the copy (<see cref="Refusing"/>), so a refusal of what was read from the
    /// commit says where its fix belongs.
    /// </summary>
    /// <param name="path">The full path, as the directory written out spells it.</param>
    public string Named(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        return PathContainment.IsStrictlyInside(Root, path, StringComparison.Ordinal)
            ? FileOf(Commit, PathContainment.Forward(Path.GetRelativePath(Root, path)))
            : path;
    }

    /// <summary>
    /// How a refusal names the file <paramref name="name"/> of the commit <paramref name="commit"/>: <c>{commit}:{name}</c>,
    /// as git names a file of a commit - the one spelling of it, <see cref="Named"/>'s and that of the configuration it holds
    /// as it is read (<see cref="HarnessConfigAtHead.ConfigOf"/>).
    /// </summary>
    /// <param name="commit">The commit, its full id.</param>
    /// <param name="name">The file's name, from the tree's top with forward separators.</param>
    internal static string FileOf(string commit, string name) => $"{commit}:{name}";

    /// <summary>
    /// Where the action file <paramref name="path"/> - a full path in the commit's actions directory written out - leads,
    /// each link of the commit on its way followed as the tree's reader follows each on the disk (<see cref="Followed"/>):
    /// what the one reader of an action (<see cref="ActionPath.Resolve"/>) follows its path by in a commit's directory, so
    /// it judges the place the path leads to there as in the tree. Any other path as it is.
    /// </summary>
    /// <param name="path">The action file, whole.</param>
    /// <exception cref="HarnessException">
    /// A name of the commit the path reaches, or one the directory it leads to holds - a link, or a name not in UTF-8 - is
    /// refused: its refusal, the runner that names the action alone refused by it (<see cref="HarnessExit.ConfigInvalid"/>).
    /// </exception>
    public string ActionAt(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        if (!PathContainment.IsInsideOrSame(Root, path, StringComparison.Ordinal))
        {
            return path;
        }

        if (LinkPaths.NamesBelow(Root, path, Comparison) is not { } names || Through(names) is not { } walked)
        {
            return path;
        }

        var held = walked.Name.LastIndexOf('/') is var end and > 0 ? _holding.GetValueOrDefault(walked.Name[..end]) : null;

        return (walked.Refusal ?? (held is null ? null : Refused[held])) is { } refusal
            ? throw new HarnessException(HarnessExit.ConfigInvalid, refusal)
            : Under(Root, walked.Name);
    }

    /// <summary>
    /// What the name <paramref name="name"/> - a name of the commit's, from the tree's top with forward separators - leads to,
    /// each link on its way followed (<see cref="Followed"/>), a name at a time from the top, each <c>..</c> taken where the
    /// walk then stands, as the tree's reader takes one after a link: the one walk of a name through the commit's links;
    /// null where a <c>..</c> climbs above the top. A refused name is not followed, and a <c>..</c> after what this system
    /// takes none after leads nowhere (<see cref="Climbed"/>); the refusal of the first of them met is the walk's.
    /// </summary>
    private Walked? Through(string name) => Through(name, Followed, Refused, Climbed);

    /// <summary>
    /// <see cref="Through(string)"/> over <paramref name="followed"/> and <paramref name="refused"/>, the commit's links as
    /// they were written out, with <paramref name="climbed"/> the refusal of a <c>..</c> taken after a name, null where it
    /// is taken: the one walk, for a commit written out and for what its writing out read.
    /// </summary>
    private static Walked? Through(
        string name,
        IReadOnlyDictionary<string, string> followed,
        IReadOnlyDictionary<string, string> refused,
        Func<string, string?> climbed)
    {
        string? refusal = null;
        var led = false;
        var at = new StringBuilder(name.Length);

        foreach (var segment in name.Split('/'))
        {
            Work.Step();

            if (segment.Length == 0)
            {
                continue;
            }

            if (segment == "..")
            {
                if (at.Length == 0)
                {
                    return null;
                }

                if (refusal is null && climbed(at.ToString()) is { } nowhere)
                {
                    refusal = nowhere;
                }

                // The name before it taken off - each character once, as each was put on once.
                var end = at.Length - 1;

                while (end >= 0 && at[end] != '/')
                {
                    end--;
                }

                at.Length = Math.Max(end, 0);
                continue;
            }

            if (at.Length > 0)
            {
                at.Append('/');
            }

            var here = at.Append(segment).ToString();

            if (followed.TryGetValue(here, out var to))
            {
                at.Clear().Append(to);
                led = true;
            }
            else if (refusal is null && refused.TryGetValue(here, out var why))
            {
                refusal = why;
            }
        }

        return new Walked(at.ToString(), led, refusal);
    }

    /// <summary>
    /// Where the one walk of a name through the commit's links (<see cref="Through(string)"/>) ends: the name it reached,
    /// whether it followed a link of the commit on the way, and the refusal of the first refused name it met - null where it
    /// met none.
    /// </summary>
    private readonly record struct Walked(string Name, bool Led, string? Refusal);

    /// <summary>
    /// The refusal of a <c>..</c> a run's path takes after <paramref name="name"/>, where it lies in the commit's copy - in
    /// the tree's <see cref="HarnessLayout.DirectoryName"/>, no place the tool writes or keeps there - and is no directory
    /// the commit holds there (<see cref="_directories"/>): a file of it, or nothing it holds, after which this system's
    /// reader fails a <c>..</c> on Linux and macOS, so it never reads the place the <c>..</c> would reach were it text; null
    /// where the <c>..</c> is taken. Windows takes one off with the name before it, as text, before the walk.
    /// </summary>
    /// <param name="name">The name the walk stands at, from the tree's top with forward separators.</param>
    private string? Climbed(string name)
        => Inside(name) && !_directories.Contains(name) && !Kept(name, WorktreesRoot, Comparison)
            ? $"A path climbs by '..' out of '{FileOf(Commit, name)}', which is no directory the commit holds, so it leads nowhere, as this system reads a path: name the place without climbing out of what is not a directory."
            : null;

    /// <summary>
    /// Whether <paramref name="name"/>, from the tree's top with forward separators, is the tree's
    /// <see cref="HarnessLayout.DirectoryName"/> or lies in it, as this machine compares paths.
    /// </summary>
    private bool Inside(string name)
        => string.Equals(name, HarnessLayout.DirectoryName, Comparison) || name.StartsWith(HarnessLayout.DirectoryName + "/", Comparison);

    /// <summary>The full path the commit's name <paramref name="name"/>, from the tree's top, is at under <paramref name="root"/>.</summary>
    private static string Under(string root, string name) => Path.Combine(root, name.Replace('/', Path.DirectorySeparatorChar));

    /// <summary>
    /// Whether <paramref name="name"/>, a path of the tree's <see cref="HarnessLayout.DirectoryName"/> from the tree's top
    /// with forward separators, is a place the tool writes or keeps there, which no commit holds and a run never reads at a
    /// commit's copy: the tool's state and the credential slots (<see cref="HarnessConfigAtHead.Unheld"/>), and what a run
    /// writes there as it works (<see cref="Sync.HarnessDirectorySync.IsRunState"/>) - each run's records, each action's
    /// build and artifacts, at any depth.
    /// </summary>
    /// <param name="name">The path, from the tree's top.</param>
    /// <param name="worktreesRoot">The configured worktrees root, among the tool's own state.</param>
    /// <param name="comparison">How this machine compares paths.</param>
    private static bool Kept(string name, string worktreesRoot, StringComparison comparison)
        => PathPatterns.Matches(HarnessConfigAtHead.Unheld(worktreesRoot), name, comparison)
            || Sync.HarnessDirectorySync.IsRunState(name, comparison);

    /// <summary>
    /// The mark between a copy's name and a part being written of it, beside it in the same place
    /// (<see cref="MaterializeAsync"/>): no copy's name holds it, so no part is ever read as a copy.
    /// </summary>
    public const string PartMark = ".part-";

    /// <summary>
    /// The copy of <paramref name="head"/>'s commit's <see cref="HarnessLayout.DirectoryName"/> in <paramref name="store"/>,
    /// a place of the run's own: every file the commit holds there - but the tool's own state there and the credential
    /// slots, which no commit holds by design (<see cref="HarnessConfigAtHead.Unheld"/>) - as the tree holds it under its
    /// top, from git's objects of the commit, so no write of the tree after the check is read; each file that can be run
    /// written so. A link the commit holds is followed once,
    /// by the one rule of a link of the actions directory (<see cref="ActionPath.Leads"/>), each link on its way followed
    /// as the tree's reader follows it on the disk - to a file the commit holds strictly inside it, written once more in the
    /// link's place, or a directory it holds there, read through the link where it leads (<see cref="Followed"/>) - and
    /// refused, naming it a link, anywhere else: the refusal of the runner whose action it reaches or whose action's
    /// directory holds it alone (<see cref="Refused"/>), as a name not in UTF-8 is, never written. The copy is kept by what
    /// it holds and by the build of the tool that writes it, <paramref name="build"/>: at its address (<see cref="AddressOf"/>),
    /// so every commit that holds that directory alike is read from one
    /// copy - a build handed a path in it handed the same path, and so reconfigured only where the directory it reads
    /// changed - and a directory changed, or another build of the tool, is another copy. Written once, by the first call that
    /// finds none: into a part of its own beside it (<see cref="PartMark"/>), moved into place whole, so a copy is seen whole
    /// or not at all however many calls write it at once - a call whose move comes second taking the copy that came first,
    /// the same files - and never rewritten. A part a failure or a stop leaves is removed, and one that cannot be is said
    /// beside what ended the call, never in its place (<see cref="TemporaryBeside.TakeBack"/>); the part of a call whose move
    /// came second that cannot be removed, as one a crash leaves, is never read, and goes with the place - said through
    /// <paramref name="left"/>, for the call ends as it was asked and raises nothing. The commit is
    /// listed by every call, its copy or not, for what is followed and
    /// refused names it. Linear in what the commit holds there, however its links lead to one another. The configuration
    /// it holds is read from the copy.
    /// </summary>
    /// <param name="git">Reads the commit.</param>
    /// <param name="fileSystem">Writes the files.</param>
    /// <param name="permissions">Makes a file the commit holds as one that can be run so, where the platform keeps the bit.</param>
    /// <param name="head">The commit, and the tree as git names the top of its work tree (<see cref="HarnessConfigAtHead.HeadAsync"/>).</param>
    /// <param name="worktreesRoot">The configured worktrees root, among the tool's own state.</param>
    /// <param name="store">The run's own place the copies are kept in (<see cref="DirectoryName"/>).</param>
    /// <param name="build">The build of the tool that reads the copy (<see cref="Build"/>).</param>
    /// <param name="left">Says what a call whose move came second left that could not be removed, in the one sentence of a temporary left (<see cref="TemporaryBeside.Unremoved"/>).</param>
    /// <param name="cancellationToken">Stops the reading and the writing.</param>
    /// <exception cref="HarnessException">
    /// git could not read the commit, or its configuration is none or is refused, each in its own words - one the commit
    /// holds as a refused name, a link, in that name's refusal.
    /// </exception>
    public static async Task<CommittedHarness> MaterializeAsync(
        IGitClient git,
        IFileSystem fileSystem,
        IFilePermissions permissions,
        HarnessHead head,
        string worktreesRoot,
        string store,
        string build,
        Action<string> left,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(git);
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentNullException.ThrowIfNull(permissions);
        ArgumentNullException.ThrowIfNull(head);
        ArgumentException.ThrowIfNullOrWhiteSpace(store);
        ArgumentException.ThrowIfNullOrWhiteSpace(build);

        var (tree, commit) = (head.Tree, head.Commit);
        var held = await git.ListEntriesAtAsync(tree, commit, [HarnessLayout.DirectoryName], cancellationToken).ConfigureAwait(false);

        if (held.GetValueOrDefault(HarnessLayout.DirectoryName) is not { } directory)
        {
            // A commit that holds no such directory holds no configuration: refused in the one wording of one that is none.
            throw HarnessConfigAtHead.NoConfig(head);
        }

        var unheld = HarnessConfigAtHead.Unheld(worktreesRoot);
        var listed = new SortedDictionary<string, GitEntry>(StringComparer.Ordinal);
        var unnamed = new Dictionary<string, string>(StringComparer.Ordinal);
        var leftOut = new List<string>();

        foreach (var file in await git.ListFilesUnderAtCommitAsync(tree, commit, HarnessLayout.DirectoryName, cancellationToken).ConfigureAwait(false))
        {
            if (PathPatterns.Matches(unheld, file.Name.Text))
            {
                leftOut.Add(file.Name.Text);
                continue;
            }

            // A name not in UTF-8 opens no file here, nor reads from git: never written, and the refusal of the runner
            // whose action's directory holds it alone, by the one wording of such a name.
            if (!file.Name.IsUtf8)
            {
                unnamed.TryAdd(file.Name.Text, file.Name.Unreadable($"it is not written out of {head.Named}, and a runner whose action's directory holds it is refused").Message);
                continue;
            }

            listed[file.Name.Text] = file.Entry;
        }

        var linked = listed.Where(file => file.Value.IsLink).Select(file => file.Key).ToList();
        var targets = linked.Count == 0
            ? new Dictionary<string, string?>(StringComparer.Ordinal)
            : await git.ReadFilesAtCommitAsync(tree, commit, linked, cancellationToken).ConfigureAwait(false);

        // Every name the commit lists there - written, left out or unnamed - says which directories it holds.
        var directories = DirectoriesOf(listed.Keys.Concat(leftOut).Concat(unnamed.Keys));
        var (written, followed, refused) = Written(commit, listed, targets, directories);

        foreach (var (name, refusal) in unnamed)
        {
            refused.TryAdd(name, refusal);
        }

        var root = Path.Combine(store, AddressOf(directory.ObjectId, build, leftOut));

        if (!fileSystem.DirectoryExists(root))
        {
            await WriteOnceAsync(git, fileSystem, permissions, tree, commit, written, root, left, cancellationToken).ConfigureAwait(false);
        }

        var configFile = Under(root, HarnessLayout.ConfigFileRelative);
        string? text = null;

        if (fileSystem.IsFileOrUnlooked(configFile))
        {
            try
            {
                using var reader = new StreamReader(fileSystem.OpenRead(configFile));
                text = await reader.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception unread) when (KnownCauses.FileFailure(unread))
            {
                // Read from the copy, this call's write or another's: never said as a write that failed.
                throw new CopyUnreadException(root, unread);
            }
        }
        else
        {
            // A configuration the commit holds as a name that is refused - a link, or one on its way - was written nowhere,
            // and is said in that name's own words, never as a file the commit lacks.
            if (Through(HarnessLayout.ConfigFileRelative, followed, refused, static _ => null) is { Refusal: { } refusal })
            {
                throw new HarnessException(HarnessExit.ConfigInvalid, refusal);
            }
        }

        return Of(
            tree,
            commit,
            root,
            HarnessConfigAtHead.ConfigOf(text, head),
            worktreesRoot,
            PathCase.Compared,
            followed,
            refused,
            directories,
            written.Values.SelectMany(static places => places));
    }

    /// <summary>
    /// A read of a commit's copy that failed - its configuration, or a file of it a call's own copy is made of
    /// (<see cref="OwnCopy"/>), whether this call wrote the copy or another call did - told apart from a write that failed,
    /// so <see cref="WrittenOutAsync"/> words each as what it was.
    /// </summary>
    /// <param name="root">Where the copy is.</param>
    /// <param name="unread">What the read raised.</param>
    private sealed class CopyUnreadException(string root, Exception unread) : IOException(unread.Message, unread)
    {
        /// <summary>Where the copy is.</summary>
        public string Root { get; } = root;
    }

    /// <summary>
    /// The name a commit's copy of its <see cref="HarnessLayout.DirectoryName"/> is kept by (<see cref="MaterializeAsync"/>):
    /// one digest - the SHA-256, in lower-case hex - of the git tree id of that directory, the build of the tool that writes
    /// it, and each name the commit holds there that is left out of the copy as the tool's own
    /// (<see cref="HarnessConfigAtHead.Unheld"/>), each ended by a NUL, the names in git's order - so two copies of one tree
    /// that hold other files, or that another build wrote, which may write what it holds otherwise, are never one. Its
    /// length is the digest's, 64 characters, whatever the tree id's, so a path in the copy is no longer than it must be
    /// where a system limits a path's length, as a build meets on Windows.
    /// </summary>
    /// <param name="tree">The git tree id of the commit's directory.</param>
    /// <param name="build">The build of the tool that writes the copy (<see cref="Build"/>).</param>
    /// <param name="leftOut">Each name of the directory left out of the copy, from the tree's top, in git's order.</param>
    internal static string AddressOf(string tree, string build, IReadOnlyList<string> leftOut)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tree);
        ArgumentException.ThrowIfNullOrWhiteSpace(build);
        ArgumentNullException.ThrowIfNull(leftOut);

        var named = new StringBuilder(tree).Append('\0').Append(build).Append('\0');

        foreach (var name in leftOut)
        {
            named.Append(name).Append('\0');
        }

        return FileContentHash.OfText(named.ToString());
    }

    /// <summary>
    /// The build of this tool, as a copy's name holds it (<see cref="AddressOf"/>): the informational version of the
    /// assembly that writes and reads the copies, which names the commit it was built from
    /// (<see cref="ToolIdentity.InformationalVersionOf"/>) - so a copy one build wrote is never read by another.
    /// </summary>
    public static string Build { get; } = ToolIdentity.InformationalVersionOf(typeof(CommittedHarness).Assembly);

    /// <summary>
    /// Writes each file of <paramref name="written"/> out of the commit as <paramref name="root"/>, whole or not at all, each
    /// read-only, as no one edits it: into a part of its own beside it (<see cref="PartMark"/>), then moved into place at
    /// once, a move that refuses a place already there. Where the move is refused as another call's copy is there by then,
    /// whole - its move first, every file this call wrote there, read back by name (<see cref="WhollyThere"/>) - it is kept,
    /// and this part removed where it can be, one that cannot be said through <paramref name="left"/>; where the writing failed - this call's own, whatever is there by then - or the
    /// move failed otherwise, or was stopped - a stop ends the move's wait for a holder too - or anything else ended it, the
    /// part is taken back and the failure or the stop thrown, a part that cannot be removed said beside it, never in its
    /// place (<see cref="TemporaryBeside.TakeBack"/>).
    /// </summary>
    private static async Task WriteOnceAsync(
        IGitClient git,
        IFileSystem fileSystem,
        IFilePermissions permissions,
        string tree,
        string commit,
        Dictionary<string, List<(string At, bool Executable)>> written,
        string root,
        Action<string> left,
        CancellationToken cancellationToken)
    {
        var part = $"{root}{PartMark}{Guid.NewGuid():N}";
        var moving = false;

        try
        {
            fileSystem.CreateDirectory(part);
            await git.ReadBlobsAtCommitAsync(
                    tree,
                    commit,
                    [.. written.Keys],
                    (source, content, token) =>
                    {
                        var places = written[source];
                        var first = Place(fileSystem, part, places[0].At);

                        fileSystem.WriteAtomic(first, into => content.CopyTo(into), token);
                        permissions.SetExecutable(first, places[0].Executable);

                        foreach (var (at, executable) in places.Skip(1))
                        {
                            var other = Place(fileSystem, part, at);

                            fileSystem.CopyFile(first, other, overwrite: true);
                            permissions.SetExecutable(other, executable);
                            permissions.SetReadOnly(other);
                        }

                        // Read by every call whose commit holds the tree, by name: no one edits it.
                        permissions.SetReadOnly(first);

                        return Task.CompletedTask;
                    },
                    cancellationToken)
                .ConfigureAwait(false);
            moving = true;
            await fileSystem.MoveDirectoryAsync(part, root, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception failed) when (KnownCauses.FileFailure(failed))
        {
            // Another call wrote this copy first, of the same tree, and moved it whole into the place this move was refused:
            // its copy is kept, and this call's part removed where it can be - the call ends as it was asked, so one that
            // cannot be is left as a crash leaves one: never read, for no copy's name holds the mark, and taken away with its
            // place - and said, never dropped.
            if (moving && WhollyThere(fileSystem, root, written))
            {
                try
                {
                    Removed(fileSystem, part);
                }
                catch (Exception kept) when (KnownCauses.FileFailure(kept))
                {
                    left($"{TemporaryBeside.Unremoved(part, root, kept)}; it is never read, and goes with its place");
                }

                return;
            }

            // Anything else is this call's failure, said - its own writing's above all, never taken for another's copy
            // because one is there by then - with its part taken back, one that cannot be said beside it.
            TemporaryBeside.TakeBack(failed, part, root, () => Removed(fileSystem, part));
            throw;
        }
        catch (Exception ended)
        {
            // A stop, a refusal, a defect: the part taken back whatever ended the call, one that cannot be said beside it.
            TemporaryBeside.TakeBack(ended, part, root, () => Removed(fileSystem, part));
            throw;
        }
    }

    /// <summary>
    /// Whether the copy at <paramref name="root"/> is there whole, as another call's move puts one (<see cref="WriteOnceAsync"/>):
    /// every file <paramref name="written"/> places there, read back by name - a copy moves in at once, so one that holds
    /// each holds them whole.
    /// </summary>
    private static bool WhollyThere(IFileSystem fileSystem, string root, Dictionary<string, List<(string At, bool Executable)>> written)
        => fileSystem.DirectoryExists(root) && written.Values.All(places => places.All(place => fileSystem.FileExists(Under(root, place.At))));

    /// <summary>Removes a part of a copy that is not moved into place (<see cref="WriteOnceAsync"/>), nothing where it is not there.</summary>
    /// <exception cref="IOException">The part could not be removed.</exception>
    /// <exception cref="UnauthorizedAccessException">The part could not be removed.</exception>
    private static void Removed(IFileSystem fileSystem, string part)
    {
        if (fileSystem.StandsAtNameOrUnlooked(part))
        {
            fileSystem.DeleteDirectory(part);
        }
    }

    /// <summary>
    /// <paramref name="head"/>'s commit's <see cref="HarnessLayout.DirectoryName"/> as its copy in <paramref name="store"/>
    /// holds it (<see cref="MaterializeAsync"/>) for <paramref name="who"/> - a leg tool's call, whose run reads it, or what
    /// <c>run_runner</c> offers, read from it - or why <paramref name="who"/> runs nothing: git could not read the commit, its
    /// configuration is none or is refused, each in its own words, it could not be written out, or its copy - this call's
    /// write or another's - could not be read, its configuration or a file a call's own copy is made of. A call's is given a
    /// copy of its own besides, in its records (<see cref="OwnCopy"/>), which each step is started at, in and handed where
    /// it lies in the copy. The one writing out of a leg tool's commit, and the one wording of what could not be written and
    /// of a copy that could not be read.
    /// </summary>
    /// <param name="git">Reads the commit.</param>
    /// <param name="fileSystem">Writes the files.</param>
    /// <param name="permissions">Makes a file the commit holds as one that can be run so.</param>
    /// <param name="head">The commit, and the tree as git names the top of its work tree.</param>
    /// <param name="worktreesRoot">The configured worktrees root, among the tool's own state.</param>
    /// <param name="store">The run's own place the copies are kept in (<see cref="DirectoryName"/>).</param>
    /// <param name="own">
    /// The call's own place for a copy of its own - <see cref="DirectoryName"/> of its records - which each step is started
    /// at, in and handed where it lies in the copy (<see cref="OwnCopy"/>); null for what <c>run_runner</c> offers, which
    /// starts nothing.
    /// </param>
    /// <param name="who">What a refusal names as reading the directory: <c>the measure call 'm1' of 'implement'</c>.</param>
    /// <param name="left">Says what a call whose move came second left that could not be removed (<see cref="MaterializeAsync"/>).</param>
    /// <param name="cancellationToken">Stops the reading and the writing.</param>
    public static async Task<(CommittedHarness? Committed, string? Refusal)> WrittenOutAsync(
        IGitClient git,
        IFileSystem fileSystem,
        IFilePermissions permissions,
        HarnessHead head,
        string worktreesRoot,
        string store,
        string? own,
        string who,
        Action<string> left,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(head);
        ArgumentException.ThrowIfNullOrWhiteSpace(who);

        try
        {
            var committed = await MaterializeAsync(git, fileSystem, permissions, head, worktreesRoot, store, Build, left, cancellationToken).ConfigureAwait(false);

            return (own is null ? committed : committed.OwnCopy(fileSystem, permissions, own, cancellationToken), null);
        }
        catch (HarnessException unread) when (KnownCauses.Answerable(unread))
        {
            return (null, unread.Message);
        }
        catch (IOException raised) when (TemporaryBeside.Ending(raised) is CopyUnreadException unread)
        {
            // Said as the read it was, a part-copy its write could not take back after it.
            var words = $"{who} reads {HarnessLayout.DirectoryName} as {head.Named} holds it, from its copy at '{unread.Root}', which could not be read: {Output.ReportText.Sentence(unread.Message)}";

            return (null, $"{TemporaryBeside.Told(words, raised)} Nothing was run.");
        }
        catch (Exception unwritten) when (KnownCauses.FileFailure(unwritten))
        {
            return (null, $"{who} reads {HarnessLayout.DirectoryName} as {head.Named} holds it, which could not be written out for it: {Output.ReportText.Sentence(unwritten.Message)} Nothing was run.");
        }
    }

    /// <summary>
    /// Each file of <paramref name="listed"/> whose bytes are written, by its name in the commit, with each place it is
    /// written at and whether it can be run there - a file once at its own name, and a link that leads to a file once at
    /// the link's own place, with the bytes of the file it leads to - and each link followed, with the name it leads to,
    /// or refused, with its refusal: a link to a directory is written nowhere, what is read through it read where it leads
    /// (<see cref="Through(string)"/>). Each link is followed once along the names of the way it leads, by a walk with no
    /// recursion: a link met on that way is followed first and kept (<see cref="Followed"/>), and the walk goes on from
    /// the name it stopped at, so the work is linear in the names the commit holds and the links among them, however they
    /// lead to one another; a link met again while it is followed leads back around the links it is reached through and
    /// is refused. A <c>..</c> on its way after what is no directory of <paramref name="directories"/> leads to nothing the
    /// commit holds, as a run's path's does (<see cref="Climbed"/>).
    /// </summary>
    internal static (Dictionary<string, List<(string At, bool Executable)>> Written, Dictionary<string, string> Followed, Dictionary<string, string> Refused) Written(
        string commit,
        SortedDictionary<string, GitEntry> listed,
        IReadOnlyDictionary<string, string?> targets,
        IReadOnlySet<string> directories)
    {
        const string Out = "leads out of the actions directory, or to it";
        const string Nothing = "leads to nothing the commit holds";
        var actions = HarnessLayout.RunnerActionsDirectoryRelative;
        var written = new Dictionary<string, List<(string At, bool Executable)>>(StringComparer.Ordinal);
        var followed = new Dictionary<string, string>(StringComparer.Ordinal);
        var refused = new Dictionary<string, string>(StringComparer.Ordinal);
        var following = new HashSet<string>(StringComparer.Ordinal);
        var ways = new Stack<Way>();

        foreach (var (name, entry) in listed)
        {
            Work.Step();

            if (!entry.IsLink)
            {
                Add(name, name, entry.IsExecutable);
            }
            else if (!followed.ContainsKey(name) && !refused.ContainsKey(name))
            {
                Begin(name);

                while (ways.Count > 0)
                {
                    Walk(ways.Peek());
                }
            }
        }

        foreach (var (link, led) in followed)
        {
            Work.Step();

            if (listed.TryGetValue(led, out var file))
            {
                Add(led, link, file.IsExecutable);
            }
        }

        return (written, followed, refused);

        void Add(string source, string at, bool executable)
        {
            if (!written.TryGetValue(source, out var places))
            {
                written[source] = places = [];
            }

            places.Add((at, executable));
        }

        // A link begun: refused at once outside the actions directory or leading out of it, else its way walked.
        void Begin(string link)
        {
            if (!link.StartsWith(actions + "/", StringComparison.Ordinal))
            {
                Refuse(link, "lies outside the actions directory");
            }
            else if (ActionPath.Leads(link[(actions.Length + 1)..], targets.GetValueOrDefault(link) ?? string.Empty) is not { } way)
            {
                Refuse(link, Out);
            }
            else
            {
                following.Add(link);
                ways.Push(new Way(link, [.. way], actions));
            }
        }

        // The way on top walked from the name it stopped at: to its end, or to a link on it not yet followed.
        void Walk(Way way)
        {
            for (; way.Next < way.Names.Length; way.Next++)
            {
                Work.Step();

                // A '..' taken where the way stands, each link before it followed, as the tree's reader takes one: out of the
                // actions directory refused, and after what is no directory the commit holds, leading nowhere.
                if (way.Names[way.Next] == "..")
                {
                    if (way.At == actions)
                    {
                        End(way, null, Out);
                        return;
                    }

                    if (!directories.Contains(way.At))
                    {
                        End(way, null, Nothing);
                        return;
                    }

                    way.At = way.At[..way.At.LastIndexOf('/')];
                    continue;
                }

                var here = way.At + "/" + way.Names[way.Next];

                if (followed.TryGetValue(here, out var led))
                {
                    way.At = led;
                }
                else if (refused.ContainsKey(here))
                {
                    End(way, null, $"leads through '{here}', a link that is refused");
                    return;
                }
                else if (listed.TryGetValue(here, out var entry) && entry.IsLink)
                {
                    if (following.Contains(here))
                    {
                        End(way, null, "leads back around the links it is reached through");
                    }
                    else
                    {
                        Begin(here);
                    }

                    return;
                }
                else
                {
                    way.At = here;
                }
            }

            if (way.At == actions)
            {
                End(way, null, Out);
            }
            else
            {
                End(way, listed.ContainsKey(way.At) || directories.Contains(way.At) ? way.At : null, Nothing);
            }
        }

        void End(Way way, string? led, string why)
        {
            ways.Pop();
            following.Remove(way.Link);

            if (led is not null)
            {
                followed[way.Link] = led;
            }
            else
            {
                Refuse(way.Link, why);
            }
        }

        void Refuse(string link, string why)
            => refused[link] = ActionPath.LinkRefused(link, targets.GetValueOrDefault(link) ?? string.Empty, commit, why).Message;
    }

    /// <summary>
    /// A link being followed (<see cref="Written"/>): the names of the way it leads, from the actions directory; the next
    /// of them to walk; and the name the way has reached, each link before it followed.
    /// </summary>
    private sealed class Way(string link, string[] names, string at)
    {
        public string Link { get; } = link;

        public string[] Names { get; } = names;

        public int Next { get; set; }

        public string At { get; set; } = at;
    }

    /// <summary>The full path <paramref name="name"/>, a name of the commit's, is written at under <paramref name="root"/>, its directory made.</summary>
    private static string Place(IFileSystem fileSystem, string root, string name)
    {
        var path = Under(root, name);

        fileSystem.CreateDirectory(Path.GetDirectoryName(path)!);

        return path;
    }
}
