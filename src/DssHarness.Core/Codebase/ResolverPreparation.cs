using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using DssHarness.Core.Agents;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Output;
using DssHarness.Core.Processes;

namespace DssHarness.Core.Codebase;

/// <summary>
/// The one owner of what a language's resolver needs done to a project before it can read it - the resolver's preparation: a
/// C# project restored, and the next languages' installs and configures alike. Each language is an entry
/// (<see cref="IResolverPreparationEntry"/>) that says what shows a project is ready, and the toolchain's own command that
/// prepares it, asking no source the repository's own configuration does not name - the machine's own packages alone where
/// it names none; this owner runs that command through the process seam, in a
/// child that loses the tool's secret-shaped names and takes the entry's own settings (<see cref="ResolverChildren"/>), one start for all that one
/// command prepares (<see cref="PrepareAllAsync"/>) and once a project however often it is asked while what its readiness stands on holds (<see cref="IResolverPreparationEntry.StandingAsync"/>),
/// and says what it ran, where, and - where it failed or could not be started - its error, which the resolver's reading of
/// the project carries as its doubt; where what that command needs cannot be told (<see cref="ResolverCommand.Untold"/>), it
/// runs nothing and says the command it would run, where, and why it was not run, that doubt alike. A project already ready
/// runs nothing. The graph's service runs it, for each project its
/// resolver judges it reads again (<see cref="CodeGraphJudgement.Projects"/>), before the resolver binds (<see cref="CodeGraphResolvers.BindAsync"/>),
/// and again under the bind's hold of its place (<see cref="CodeGraphResolveRequest.JudgedAsync"/>), where a project another
/// process prepared between is asked again (<see cref="PrepareAsync"/>).
/// It is the sync's: it keeps each resolver's judgement of the tree (<see cref="JudgedAsync"/>), made once whether the sync asks it
/// whether its reading moved, binds it, or both - each project's staleness and each command line its records hold worked out
/// once a sync.
/// </summary>
/// <param name="runner">Starts each toolchain's command.</param>
/// <param name="own">The names of the tool's environment, which a child would otherwise inherit; the process's own where none are given.</param>
public sealed class ResolverPreparation(IProcessRunner runner, IEnumerable<string>? own = null)
{
    /// <summary>
    /// What was prepared, by the entry's language and the project, with what its readiness stood on once it was
    /// (<see cref="IResolverPreparationEntry.StandingAsync"/>): one run a project while that holds.
    /// </summary>
    private readonly Dictionary<(string Language, string Project), (ResolverPrepared? Answer, string Standing)> _prepared = [];

    /// <summary>Each resolver's judgement of a tree this sync, by its language, with what of the tree it was judged of.</summary>
    private readonly Dictionary<string, (JudgedTree Of, CodeGraphJudgement Judgement)> _judged = new(StringComparer.Ordinal);

    /// <summary>
    /// <paramref name="resolver"/>'s judgement of <paramref name="tree"/> this sync (<see cref="ICodeGraphResolver.JudgeAsync"/>):
    /// the one it made of the tree as it stands where it judged it already, else made now and kept - so whether its reading
    /// moved (<see cref="CodeGraphResolvers.MovedAsync"/>)
    /// and its bind (<see cref="TakeAsync"/>) read one judgement. A tree is as it was judged where the place its resolver keeps what
    /// it asks - the tree's alone (<see cref="CodeGraphTree.Place"/>) - and each file's entry are the ones judged: compared by
    /// the change alone where both trees are told their change since the same entries (<see cref="CodeGraphTree.Since"/>),
    /// in work linear in the changes; else in work linear in its files (<see cref="JudgedTree"/>).
    /// </summary>
    /// <param name="resolver">The resolver.</param>
    /// <param name="tree">The tree.</param>
    /// <param name="cancellationToken">Stops the resolver's toolchain.</param>
    public async Task<CodeGraphJudgement> JudgedAsync(ICodeGraphResolver resolver, CodeGraphTree tree, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(resolver);
        ArgumentNullException.ThrowIfNull(tree);

        if (_judged.TryGetValue(resolver.Language, out var kept) && kept.Of.Alike(tree))
        {
            return kept.Judgement;
        }

        var judgement = await JudgeAsync(resolver, tree, cancellationToken).ConfigureAwait(false);
        _judged[resolver.Language] = (JudgedTree.Of(tree), judgement);
        return judgement;
    }

    /// <summary>
    /// Each judgement this sync made whole though its tree was told its change (<see cref="CodeGraphJudgement.Whole"/>), with
    /// its resolver's language, in the order they were made, each handed once: the service says each, once, as it is taken.
    /// </summary>
    public IReadOnlyList<(string Language, string Why)> TakeWholes()
    {
        var taken = _wholes.ToList();
        _wholes.Clear();
        return taken;
    }

    /// <summary>
    /// Of each language judged, what its last judgement says of lending: whether the tree is lent the main checkout's binding
    /// (<see cref="CodeGraphJudgement.LentWhole"/>), and what kept it from it (<see cref="CodeGraphJudgement.NotLent"/>). One judged again is as it was judged last.
    /// </summary>
    public IReadOnlyDictionary<string, (bool Lent, string? NotLent)> Lending => _lending;

    private readonly Dictionary<string, (bool Lent, string? NotLent)> _lending = new(StringComparer.Ordinal);

    /// <summary>Each judgement made whole though its tree was told its change, not yet taken (<see cref="TakeWholes"/>).</summary>
    private readonly List<(string Language, string Why)> _wholes = [];

    /// <summary><paramref name="resolver"/>'s judgement of <paramref name="tree"/> made now, kept among those to say where it is whole (<see cref="TakeWholes"/>).</summary>
    private async Task<CodeGraphJudgement> JudgeAsync(ICodeGraphResolver resolver, CodeGraphTree tree, CancellationToken cancellationToken)
    {
        var judgement = await resolver.JudgeAsync(tree, cancellationToken).ConfigureAwait(false);

        if (judgement.Whole is { } why)
        {
            _wholes.Add((resolver.Language, why));
        }

        _lending[resolver.Language] = (judgement.LentWhole, judgement.NotLent);
        return judgement;
    }

    /// <summary>
    /// <paramref name="resolver"/>'s judgement of <paramref name="tree"/> this sync, as <see cref="JudgedAsync"/> gives it, for its
    /// bind, which writes what it judged by: it is kept no longer, so a bind asked again of the tree is judged again.
    /// </summary>
    /// <param name="resolver">The resolver.</param>
    /// <param name="tree">The tree.</param>
    /// <param name="cancellationToken">Stops the resolver's toolchain.</param>
    public async Task<CodeGraphJudgement> TakeAsync(ICodeGraphResolver resolver, CodeGraphTree tree, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(resolver);
        ArgumentNullException.ThrowIfNull(tree);

        // A judgement taken is kept no longer, so none made now is kept - its tree never copied.
        return _judged.Remove(resolver.Language, out var kept) && kept.Of.Alike(tree)
            ? kept.Judgement
            : await JudgeAsync(resolver, tree, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Prepares <paramref name="project"/> alone, as <see cref="PrepareAllAsync"/> prepares several.
    /// </summary>
    /// <param name="entry">The language's entry.</param>
    /// <param name="project">The project file's full path.</param>
    /// <param name="root">The tree's root, the folder above which nothing of the repository's own configuration is read.</param>
    /// <param name="cancellationToken">Stops the command.</param>
    /// <returns>What ran, or why nothing did; null where the project was ready and nothing ran.</returns>
    public async Task<ResolverPrepared?> PrepareAsync(IResolverPreparationEntry entry, string project, string root, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(project);
        return (await PrepareAllAsync(entry, [project], root, cancellationToken).ConfigureAwait(false))[project];
    }

    /// <summary>
    /// Prepares what each of <paramref name="projects"/> is prepared as by <paramref name="entry"/> - the project itself, or the file it
    /// shares with others that one command prepares them all by (<see cref="IResolverPreparationEntry.UnitOf"/>), called the
    /// project from here on, prepared once: nothing where it is ready; those that are not, by one command for as many as one prepares
    /// (<see cref="IResolverPreparationEntry.TogetherAsync"/>), and one no other shares a command with by its own, from the project's
    /// folder - or, where what that command needs cannot be told, nothing run. Where a command of several failed, each it said something of failed with that
    /// (<see cref="ResolverTogether.Said"/>), nothing more run of it - a source not reached is waited for once -, and each other is asked
    /// again and prepared by its own where it is still not ready. Each answer is kept with
    /// what the project's readiness stands on then (<see cref="IResolverPreparationEntry.StandingAsync"/>), so a project asked
    /// again is not prepared again while that holds; one whose files moved since - another process's preparation of it among
    /// them, which no hold of this sync's keeps out - is asked again as a project first asked is, and kept anew: prepared again
    /// where it is not ready; where it is, what this sync ran of it that did not fail is still what it ran, and any other
    /// answer, whose doubt the project being ready no longer stands for, is none. A read of what it stands on each time it is
    /// asked, linear in those files.
    /// </summary>
    /// <param name="entry">The language's entry.</param>
    /// <param name="projects">Each project file's full path.</param>
    /// <param name="root">The tree's root, the folder above which nothing of the repository's own configuration is read.</param>
    /// <param name="cancellationToken">Stops the commands.</param>
    /// <returns>
    /// Of each project, what ran, where, and its error where it failed; the command it would run, where, and why it was not run, where what it
    /// needs cannot be told; null where the project was ready and nothing ran.
    /// </returns>
    public async Task<IReadOnlyDictionary<string, ResolverPrepared?>> PrepareAllAsync(IResolverPreparationEntry entry, IReadOnlyList<string> projects, string root, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(projects);
        ArgumentException.ThrowIfNullOrEmpty(root);

        var units = new Dictionary<string, string>(StringComparer.Ordinal);
        var answers = new Dictionary<string, ResolverPrepared?>(StringComparer.Ordinal);
        var lacking = new List<string>();

        var asking = new List<string>();

        foreach (var project in projects)
        {
            Work.Step();
            var unit = units[project] = entry.UnitOf(project, root);

            if (answers.TryAdd(unit, null) && !await StandsAsync(unit).ConfigureAwait(false))
            {
                asking.Add(unit);
            }
        }

        await entry.ReadyingAsync(asking, cancellationToken).ConfigureAwait(false);

        foreach (var unit in asking)
        {
            if (await ReadyAsync(entry, unit, _prepared.TryGetValue((entry.Language, unit), out var before) ? before.Answer : null, cancellationToken).ConfigureAwait(false))
            {
                answers[unit] = _prepared[(entry.Language, unit)].Answer;
            }
            else
            {
                lacking.Add(unit);
            }
        }

        foreach (var together in lacking.Count > 1 ? await entry.TogetherAsync(lacking, root, cancellationToken).ConfigureAwait(false) : [.. lacking.Select(one => (IReadOnlyList<string>)[one])])
        {
            if (together.Count == 1)
            {
                answers[together[0]] = await PreparedAsync(entry, together[0], root, ran: null, cancellationToken).ConfigureAwait(false);
                continue;
            }

            using var all = await entry.PrepareAllAsync(together, root, cancellationToken).ConfigureAwait(false);
            var (result, failed) = await RunAsync(entry, all.Command, all.Directory, cancellationToken).ConfigureAwait(false);
            var each = failed is null || result is null ? null : all.Said(result);

            foreach (var unit in together)
            {
                var said = each?.GetValueOrDefault(unit);
                var ran = failed is null || said is not null || await entry.IsReadyAsync(unit, cancellationToken).ConfigureAwait(false);
                answers[unit] = await PreparedAsync(entry, unit, root, ran ? new(said) : null, cancellationToken).ConfigureAwait(false);
            }
        }

        return projects.Distinct(StringComparer.Ordinal).ToDictionary(project => project, project => answers[units[project]], StringComparer.Ordinal);

        // Whether what was kept of it holds, its answer that then.
        async Task<bool> StandsAsync(string unit)
        {
            if (!_prepared.TryGetValue((entry.Language, unit), out var done) || !string.Equals(done.Standing, await entry.StandingAsync(unit, cancellationToken).ConfigureAwait(false), StringComparison.Ordinal))
            {
                return false;
            }

            answers[unit] = done.Answer;
            return true;
        }
    }

    /// <summary>
    /// Whether <paramref name="project"/> is ready, its answer then kept with what its readiness stands on now: <paramref name="ran"/>
    /// where that is a command this sync ran of it that did not fail, else none.
    /// </summary>
    private async Task<bool> ReadyAsync(IResolverPreparationEntry entry, string project, ResolverPrepared? ran, CancellationToken cancellationToken)
    {
        if (!await entry.IsReadyAsync(project, cancellationToken).ConfigureAwait(false))
        {
            return false;
        }

        _prepared[(entry.Language, project)] = (ran is ResolverPrepared.Ran { Doubt: null } ? ran : null, await entry.StandingAsync(project, cancellationToken).ConfigureAwait(false));
        return true;
    }

    /// <summary>
    /// Prepares <paramref name="project"/>, which is not ready, by its own command, or, where a command of several ran for it, says what that said
    /// of it (<paramref name="ran"/>), its answer kept with what its readiness stands on now.
    /// </summary>
    private async Task<ResolverPrepared> PreparedAsync(IResolverPreparationEntry entry, string project, string root, RanTogether? ran, CancellationToken cancellationToken)
    {
        var command = await entry.PrepareAsync(project, root, cancellationToken).ConfigureAwait(false);
        var directory = Path.GetDirectoryName(project)!;
        ResolverPrepared prepared;

        if (command is ResolverCommand.Told told)
        {
            var failed = ran is { } together ? together.Failed : (await RunAsync(entry, told, directory, cancellationToken).ConfigureAwait(false)).Failed;
            prepared = new ResolverPrepared.Ran(entry.Language, project, told.ShownIn(directory, root), directory, failed, Withheld(entry));
        }
        else
        {
            // What its command needs that cannot be told is said as the project's doubt, nothing run.
            var untold = (ResolverCommand.Untold)command;
            prepared = new ResolverPrepared.Unrun(entry.Language, project, untold.ShownIn(directory, root), directory, untold.Why);
        }

        _prepared[(entry.Language, project)] = (prepared, await entry.StandingAsync(project, cancellationToken).ConfigureAwait(false));
        return prepared;
    }

    /// <summary>What a command of several did for one project of them.</summary>
    /// <param name="Failed">What it said of it where it failed for it; null where it did not.</param>
    private readonly record struct RanTogether(string? Failed);

    /// <summary>Runs <paramref name="command"/> in <paramref name="directory"/> (<see cref="ResolverChildren.RunAsync"/>).</summary>
    private Task<(ProcessResult? Result, string? Failed)> RunAsync(IResolverPreparationEntry entry, ResolverCommand.Told command, string directory, CancellationToken cancellationToken)
        => ResolverChildren.RunAsync(
            runner,
            new ProcessRequest { FileName = command.Program, Arguments = command.Arguments, WorkingDirectory = directory, Environment = ResolverChildren.Environment(own, entry.Environment) },
            cancellationToken);

    /// <summary>The names of the tool's environment a command of <paramref name="entry"/>'s runs without, in order.</summary>
    private IReadOnlyList<string> Withheld(IResolverPreparationEntry entry)
        => [.. ResolverChildren.Environment(own, entry.Environment).Where(name => name.Value is null).Select(name => name.Key).Order(StringComparer.Ordinal)];
}

/// <summary>
/// The tree a resolver's judgement was made of (<see cref="ResolverPreparation.JudgedAsync"/>): the place its resolver keeps what
/// it asks, the tree's alone, and - where the tree was told its change since the entries it follows
/// (<see cref="CodeGraphTree.Since"/>) - those very entries, never copied, and the entry of each path the change names as it
/// was, by its path: what it holds told by its change alone. Else each file's entry as it was, by its path - copied, as the
/// sync's own entries move on.
/// </summary>
internal sealed class JudgedTree
{
    /// <summary>The place its resolver keeps what it asks of its projects (<see cref="CodeGraphTree.Place"/>).</summary>
    private readonly string _place;

    /// <summary>The entries its change is of; null where it was judged whole.</summary>
    private readonly IReadOnlyDictionary<string, CodeGraphFileEntry>? _since;

    /// <summary>The entry of each path its change named as it was judged, null where it held none; none where it was judged whole.</summary>
    private readonly IReadOnlyDictionary<string, CodeGraphFileEntry?> _changed;

    /// <summary>Each file's entry as it was judged whole, by its path; null where it was judged by its change.</summary>
    private readonly IReadOnlyDictionary<string, CodeGraphFileEntry>? _whole;

    private JudgedTree(string place, IReadOnlyDictionary<string, CodeGraphFileEntry>? since, IReadOnlyDictionary<string, CodeGraphFileEntry?> changed, IReadOnlyDictionary<string, CodeGraphFileEntry>? whole)
        => (_place, _since, _changed, _whole) = (place, since, changed, whole);

    /// <summary>
    /// The tree <paramref name="tree"/> is now, as a judgement of it is made of: by its change since the entries it follows
    /// where it is told both, a step each path the change names; else every file's entry, copied, a step each - the work it
    /// is, so a judgement kept whole where its tree was told its change is counted as a walk of every file.
    /// </summary>
    /// <param name="tree">The tree.</param>
    public static JudgedTree Of(CodeGraphTree tree)
        => tree is { Since: { } since, Changed: { } changed }
            ? new(tree.Place, since, Work.Each(changed).ToDictionary(path => path, path => tree.Entries.GetValueOrDefault(path), StringComparer.Ordinal), null)
            : new(tree.Place, null, new Dictionary<string, CodeGraphFileEntry?>(StringComparer.Ordinal), new Dictionary<string, CodeGraphFileEntry>(Work.Each(tree.Entries), StringComparer.Ordinal));

    /// <summary>
    /// Whether <paramref name="tree"/> is as this was: its place the one judged, and each file's entry - where this was told its
    /// change, of a tree told its change since the very same entries, each path either change names holding what it held as
    /// judged, every other path the entry both hold of those entries, a step each path; else of every file, a step each.
    /// </summary>
    /// <param name="tree">The tree.</param>
    public bool Alike(CodeGraphTree tree)
    {
        if (tree.Place != _place)
        {
            return false;
        }

        if (_whole is not null)
        {
            if (tree.Entries.Count != _whole.Count)
            {
                return false;
            }

            foreach (var (path, entry) in tree.Entries)
            {
                Work.Step();

                if (!_whole.TryGetValue(path, out var was) || was != entry)
                {
                    return false;
                }
            }

            return true;
        }

        if (!ReferenceEquals(tree.Since, _since) || _since is null || tree.Changed is not { } changed)
        {
            return false;
        }

        foreach (var (path, was) in _changed)
        {
            Work.Step();

            if (tree.Entries.GetValueOrDefault(path) != was)
            {
                return false;
            }
        }

        foreach (var path in changed)
        {
            Work.Step();

            if (!_changed.ContainsKey(path) && tree.Entries.GetValueOrDefault(path) != _since.GetValueOrDefault(path))
            {
                return false;
            }
        }

        return true;
    }
}

/// <summary>
/// What a language's resolver needs done to a project before it reads it (<see cref="ResolverPreparation"/>): what shows the
/// project is ready, and the toolchain's own command that makes it so, asking no source the repository's own configuration
/// does not name.
/// </summary>
public interface IResolverPreparationEntry
{
    /// <summary>The language whose resolver it prepares for.</summary>
    string Language { get; }

    /// <summary>The settings the toolchain's command runs with, beside the tool's own environment without its secret-shaped names: the language's own, set by its entry alone.</summary>
    IReadOnlyDictionary<string, string> Environment { get; }

    /// <summary>
    /// The file <paramref name="project"/> is prepared by: what each other member here is asked of, beside which its command runs,
    /// and which what it ran is said of - so projects that share one are prepared once. The project itself where its language
    /// prepares each by itself; a workspace's lock file, of the many projects one install lays the packages of.
    /// </summary>
    /// <param name="project">The project file's full path, as the resolver's judgement names it (<see cref="CodeGraphJudgement.Projects"/>).</param>
    /// <param name="root">The tree's root, no file above which is one.</param>
    string UnitOf(string project, string root) => project;

    /// <summary>
    /// Told each project about to be asked whether it is ready (<see cref="IsReadyAsync"/>), so a toolchain that answers of several at less than each
    /// by itself is asked of them once. Nothing where it gains nothing by that; what it does not answer so, the ask of the project asks.
    /// </summary>
    /// <param name="projects">Each project file's full path.</param>
    /// <param name="cancellationToken">Stops the toolchain.</param>
    Task ReadyingAsync(IReadOnlyList<string> projects, CancellationToken cancellationToken = default) => Task.CompletedTask;

    /// <summary>Whether the project at <paramref name="project"/> is ready for its resolver, as its toolchain says where it keeps what preparing it writes.</summary>
    /// <param name="project">The project file's full path.</param>
    /// <param name="cancellationToken">Stops what it asks its toolchain.</param>
    Task<bool> IsReadyAsync(string project, CancellationToken cancellationToken = default);

    /// <summary>
    /// What the readiness of the project at <paramref name="project"/> stands on, read now without its toolchain: the content of
    /// each file its readiness weighs that the entry can name - the project file, and what its preparation writes, as its
    /// readiness was last asked - and whether each file its readiness asks only to be there is, so an answer kept of the
    /// project (<see cref="ResolverPreparation.PrepareAsync"/>) is given back only where none of them moved since, and one that
    /// another process's preparation moved, or a file it laid out that was taken away since, is asked again.
    /// </summary>
    /// <param name="project">The project file's full path.</param>
    /// <param name="cancellationToken">Stops the reads.</param>
    Task<string> StandingAsync(string project, CancellationToken cancellationToken = default);

    /// <summary>
    /// The toolchain's own command that prepares <paramref name="project"/>, asking no source the repository's own configuration
    /// below <paramref name="root"/> does not name (<see cref="ResolverCommand.Told"/>); or, where what that command needs
    /// cannot be told, why, with the command as far as it is told, shown alone (<see cref="ResolverCommand.Untold"/>) - which
    /// is the project's doubt, nothing run.
    /// </summary>
    /// <param name="project">The project file's full path.</param>
    /// <param name="root">The tree's root.</param>
    /// <param name="cancellationToken">Stops what it asks.</param>
    Task<ResolverCommand> PrepareAsync(string project, string root, CancellationToken cancellationToken = default);

    /// <summary>
    /// <paramref name="projects"/>, none of which is ready, parted into those one command prepares as each one's own
    /// (<see cref="PrepareAsync"/>) would: each in one part, in their order. Each by itself where its language prepares no two at once.
    /// </summary>
    /// <param name="projects">Each project file's full path.</param>
    /// <param name="root">The tree's root.</param>
    /// <param name="cancellationToken">Stops what it asks.</param>
    Task<IReadOnlyList<IReadOnlyList<string>>> TogetherAsync(IReadOnlyList<string> projects, string root, CancellationToken cancellationToken = default)
        => Task.FromResult<IReadOnlyList<IReadOnlyList<string>>>([.. projects.Select(project => (IReadOnlyList<string>)[project])]);

    /// <summary>The one command that prepares <paramref name="projects"/>, a part of several of <see cref="TogetherAsync"/>'s; what it reads is let go of with it.</summary>
    /// <param name="projects">Each project file's full path.</param>
    /// <param name="root">The tree's root.</param>
    /// <param name="cancellationToken">Stops what it asks.</param>
    Task<ResolverTogether> PrepareAllAsync(IReadOnlyList<string> projects, string root, CancellationToken cancellationToken = default)
        => throw new NotSupportedException($"{Language} prepares no two projects by one command");
}

/// <summary>The one command that prepares several projects (<see cref="IResolverPreparationEntry.PrepareAllAsync"/>).</summary>
/// <param name="command">The command.</param>
/// <param name="directory">The folder it runs in.</param>
/// <param name="said">What a run of it that failed said of each project alone, by its full path as it was asked; none of one it said nothing of.</param>
/// <param name="ended">Lets go of what was written for it to read, once it ended.</param>
public sealed class ResolverTogether(ResolverCommand.Told command, string directory, Func<ProcessResult, IReadOnlyDictionary<string, string>> said, Action ended) : IDisposable
{
    /// <summary>The command.</summary>
    public ResolverCommand.Told Command => command;

    /// <summary>The folder it runs in.</summary>
    public string Directory => directory;

    /// <summary>What <paramref name="failed"/>, a run of it that failed, said of each project alone, so that is what failed of it; none of one it said nothing of.</summary>
    /// <param name="failed">The run.</param>
    public IReadOnlyDictionary<string, string> Said(ProcessResult failed) => said(failed);

    /// <inheritdoc/>
    public void Dispose() => ended();
}

/// <summary>
/// How an entry prepares a project (<see cref="IResolverPreparationEntry.PrepareAsync"/>): the toolchain's command to run
/// (<see cref="Told"/>), or why none is run (<see cref="Untold"/>) - never both, so no caller can run a command whose needs
/// could not be told.
/// </summary>
public abstract record ResolverCommand
{
    private ResolverCommand()
    {
    }

    /// <summary>The command as a record and a doubt show it: one a person pastes in <paramref name="directory"/>, where it ran, each path of the tree written from there, in any tree that holds the same files.</summary>
    /// <param name="directory">The folder it runs in, absolute.</param>
    /// <param name="root">The tree's root, absolute.</param>
    public abstract string ShownIn(string directory, string root);

    /// <summary><paramref name="word"/> as a person types it as one word of a command: in quotes where a shell would part it.</summary>
    /// <param name="word">The word, as its program is given it.</param>
    internal static string Typed(string word) => word.Length > 0 && word.All(character => char.IsLetterOrDigit(character) || "-_./\\:=+@%~,".Contains(character, StringComparison.Ordinal)) ? word : $"\"{word}\"";

    /// <summary>The words of <paramref name="program"/> and <paramref name="arguments"/>, joined as a command is shown.</summary>
    private string Joined(string program, IReadOnlyList<string> arguments, string directory, string root)
        => string.Join(' ', arguments.Select(argument => string.Join(';', argument.Split(';').Select(part => From(part, directory, root)))).Prepend(program).Select(Typed));

    /// <summary><paramref name="part"/>, a path or what a value is given by with one after its <c>=</c>, with a path of the tree written from <paramref name="directory"/>.</summary>
    private string From(string part, string directory, string root)
    {
        var at = part.IndexOf('=', StringComparison.Ordinal) + 1;

        // A value may be written otherwise than it is read, a path's blank as %20: what it names is what the program reads.
        var values = at > 0 ? Values : null;
        var path = values is null ? part[at..] : values.Read(part[at..]);

        if (!Path.IsPathFullyQualified(path) || !PathContainment.IsInsideOrSame(root, path, PathCase.ComparisonOf(PathCase.Comparer)))
        {
            return part;
        }

        var from = PathContainment.Forward(Path.GetRelativePath(directory, path));
        return part[..at] + (values is null ? from : values.Write(from));
    }

    /// <summary>How the program is given what stands after an argument's <c>=</c>; null where it reads each as it is written.</summary>
    public ResolverValues? Values { get; init; }

    /// <summary>The toolchain's command that prepares the project: run once, from its folder.</summary>
    /// <param name="Program">The program.</param>
    /// <param name="Arguments">Its arguments, each one word.</param>
    public sealed record Told(string Program, IReadOnlyList<string> Arguments) : ResolverCommand
    {
        /// <inheritdoc/>
        public override string ShownIn(string directory, string root) => Joined(Program, Arguments, directory, root);
    }

    /// <summary>
    /// No command is run: what the toolchain's command needs cannot be told, or it is the person's own to run, as one that asks
    /// a network the graph never does. It keeps that command as far as it is told as words to show alone, so nothing of it can be run.
    /// </summary>
    public sealed record Untold : ResolverCommand
    {
        private readonly string _program;
        private readonly IReadOnlyList<string> _told;

        /// <summary>The command <paramref name="program"/> <paramref name="told"/>, as far as it is told, not run for <paramref name="why"/>.</summary>
        /// <param name="program">The program it would run.</param>
        /// <param name="told">Its arguments as far as they are told.</param>
        /// <param name="why">Why it is not run: what it needs that cannot be told, or whose it is to run.</param>
        public Untold(string program, IReadOnlyList<string> told, string why)
        {
            ArgumentException.ThrowIfNullOrEmpty(program);
            ArgumentNullException.ThrowIfNull(told);
            ArgumentException.ThrowIfNullOrWhiteSpace(why);

            _program = program;
            _told = [.. told];
            Why = why;
        }

        /// <inheritdoc/>
        public override string ShownIn(string directory, string root) => Joined(_program, _told, directory, root);

        /// <summary>Why it is not run: what it needs that cannot be told.</summary>
        public string Why { get; }
    }
}

/// <summary>How a program that reads a value otherwise than it is written is given one, as MSBuild is a blank written <c>%20</c>.</summary>
/// <param name="Read">A value as the program reads it, of what is written.</param>
/// <param name="Write">What is written, of a value as the program is to read it.</param>
public sealed record ResolverValues(Func<string, string> Read, Func<string, string> Write);

/// <summary>
/// What the resolver's preparation did for a project, one of two cases and never both, as its command is
/// (<see cref="ResolverCommand"/>): it ran its command (<see cref="Ran"/>) - where, its error where it failed, the names its
/// child ran without - or ran none, what that command needs not told (<see cref="Unrun"/>) - the command as far as it is told,
/// where it would run, and why it was not. Kept in a project's record (the record of a C# project)
/// in the one shape both are written in (<see cref="ResolverPreparedJson"/>).
/// </summary>
[JsonConverter(typeof(ResolverPreparedJson))]
public abstract record ResolverPrepared
{
    private ResolverPrepared(string language, string project, string command, string directory)
    {
        ArgumentException.ThrowIfNullOrEmpty(language);
        ArgumentException.ThrowIfNullOrEmpty(project);
        ArgumentException.ThrowIfNullOrEmpty(command);
        ArgumentException.ThrowIfNullOrEmpty(directory);

        Language = language;
        Project = project;
        Command = command;
        Directory = directory;
    }

    /// <summary>The language whose entry prepared it.</summary>
    public string Language { get; }

    /// <summary>The project file's full path.</summary>
    public string Project { get; }

    /// <summary>
    /// The project's own command, as a person pastes it in <see cref="Directory"/> (<see cref="ResolverCommand.ShownIn"/>): what ran, or what would have, as far as it is told. Where one command prepared it with others
    /// (<see cref="IResolverPreparationEntry.PrepareAllAsync"/>), which does for each what its own does, it is its own all the same, so what is kept of a project says nothing of which others were not ready.
    /// </summary>
    public string Command { get; }

    /// <summary>The folder it ran in, or would have.</summary>
    public string Directory { get; }

    /// <summary>The doubt a preparation that did not prepare is; null where it ran and did not fail.</summary>
    public abstract string? Doubt { get; }

    /// <summary>The command ran, from the project's folder.</summary>
    public sealed record Ran : ResolverPrepared
    {
        /// <summary>The command <paramref name="command"/> of <paramref name="language"/>'s entry, run for <paramref name="project"/> in <paramref name="directory"/>.</summary>
        /// <param name="language">The language whose entry ran.</param>
        /// <param name="project">The project file's full path.</param>
        /// <param name="command">The command, its words joined.</param>
        /// <param name="directory">The folder it ran in.</param>
        /// <param name="failed">What it said where it failed; null where it did not.</param>
        /// <param name="withheld">The names of the tool's environment its child ran without, in order.</param>
        public Ran(string language, string project, string command, string directory, string? failed, IReadOnlyList<string> withheld)
            : base(language, project, command, directory)
        {
            ArgumentNullException.ThrowIfNull(withheld);

            Failed = failed;
            Withheld = withheld;
        }

        /// <summary>What it said where it failed; null where it did not.</summary>
        public string? Failed { get; }

        /// <summary>The names of the tool's environment its child ran without, the secret-shaped ones (<see cref="ResolverChildren.Environment"/>), in order: their names alone, never a value.</summary>
        public IReadOnlyList<string> Withheld { get; }

        /// <summary>
        /// Of one that failed, the command, where it ran, and its error - and, where its child ran without names of the tool's
        /// environment, those names alone, which a feed's credentials may be read from, and that where its failure is one of
        /// those the project's own build, run with them, may prepare it: nothing tells what the failure is but its error. Null
        /// where it did not fail.
        /// </summary>
        public override string? Doubt => Failed is { } failed
            ? $"'{Command}' in '{Directory}' failed: {failed}" + (Withheld is { Count: > 0 } withheld ? $" - it ran without the names this tool keeps from what it starts: {ReportText.Listed(withheld, "and")}, which a feed's credentials may be read from; where its failure is one of those, the project's own build, run with them, may prepare it" : string.Empty)
            : null;
    }

    /// <summary>No command ran: what it needs could not be told (<see cref="ResolverCommand.Untold"/>).</summary>
    public sealed record Unrun : ResolverPrepared
    {
        /// <summary>The command <paramref name="command"/> of <paramref name="language"/>'s entry, as far as it is told, not run for <paramref name="project"/> in <paramref name="directory"/> for <paramref name="why"/>.</summary>
        /// <param name="language">The language whose entry would run it.</param>
        /// <param name="project">The project file's full path.</param>
        /// <param name="command">The command as far as it is told, its words joined.</param>
        /// <param name="directory">The folder it would run in.</param>
        /// <param name="why">Why it was not run: what it needs that could not be told.</param>
        public Unrun(string language, string project, string command, string directory, string why)
            : base(language, project, command, directory)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(why);
            Why = why;
        }

        /// <summary>Why it was not run: what it needs that could not be told.</summary>
        public string Why { get; }

        /// <summary>The command, where it would run, and why it was not.</summary>
        public override string Doubt => $"'{Command}' in '{Directory}' was not run: {Why}";
    }
}

/// <summary>
/// Reads and writes a <see cref="ResolverPrepared"/> in the one shape both its cases are kept in (<see cref="Stored"/>): its
/// language, project, command and folder and the names its child ran without - none where it was not run; of one that
/// ran, what it said where it failed; of one not run, why. A record of any other shape is none no release wrote - one
/// holding a member no writer of it writes, as a build before this shape wrote its doubt, or missing one every writer
/// writes - and is refused as a record that does not read, made again as the store makes one it cannot read. One that
/// holds why it was not run and what a run leaves - what it said, or names it ran without - holds both cases, and one
/// missing what its case needs is none: each is refused alike.
/// </summary>
internal sealed class ResolverPreparedJson : JsonConverter<ResolverPrepared>
{
    /// <inheritdoc/>
    public override ResolverPrepared Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var stored = JsonSerializer.Deserialize<Stored>(ref reader, options) ?? throw new JsonException("a preparation is null");

        if (stored.Unrun is not null && (stored.Failed is not null || stored.Withheld.Count > 0))
        {
            throw new JsonException("a preparation holds why its command was not run and what a run of it left");
        }

        // What a case refuses being made - a member it needs empty - is a record that does not read, as the store reads one.
        try
        {
            return stored.Unrun is { } unrun
                ? new ResolverPrepared.Unrun(stored.Language, stored.Project, stored.Command, stored.Directory, unrun)
                : new ResolverPrepared.Ran(stored.Language, stored.Project, stored.Command, stored.Directory, stored.Failed, stored.Withheld);
        }
        catch (ArgumentException ex)
        {
            throw new JsonException($"a preparation does not read as one: {ex.Message}", ex);
        }
    }

    /// <inheritdoc/>
    public override void Write(Utf8JsonWriter writer, ResolverPrepared value, JsonSerializerOptions options)
        => JsonSerializer.Serialize(
            writer,
            value switch
            {
                ResolverPrepared.Ran ran => new Stored(ran.Language, ran.Project, ran.Command, ran.Directory, ran.Failed) { Withheld = ran.Withheld },
                ResolverPrepared.Unrun unrun => new Stored(unrun.Language, unrun.Project, unrun.Command, unrun.Directory, null) { Withheld = [], Unrun = unrun.Why },
                _ => throw new ArgumentOutOfRangeException(nameof(value), value, "a preparation is one of its two cases"),
            },
            options);

    /// <summary>
    /// The shape a preparation is kept in, whichever case: what its writer writes, every member but why it was not run - none
    /// where it ran - and what it said where it failed - none where it did not - always.
    /// </summary>
    /// <param name="Language">The language whose entry prepared it.</param>
    /// <param name="Project">The project file's full path.</param>
    /// <param name="Command">The command, its words joined.</param>
    /// <param name="Directory">The folder it ran in, or would have.</param>
    /// <param name="Failed">What it said where it failed; null where it did not, or was not run.</param>
    private sealed record Stored(string Language, string Project, string Command, string Directory, string? Failed)
    {
        /// <summary>The names its child ran without; none where it was not run.</summary>
        public required IReadOnlyList<string> Withheld { get; init; }

        /// <summary>Why it was not run; null where it ran.</summary>
        public string? Unrun { get; init; }
    }
}

/// <summary>
/// The one rule a resolver's child runs by and is read by: started with the tool's environment, every secret-shaped name taken
/// away (<see cref="AgentChildEnvironment.WithoutSecrets"/>), and the language's own settings, which its provider gives; and
/// what it said where it failed.
/// </summary>
public static class ResolverChildren
{
    /// <summary>The environment of a child: the tool's own, every secret-shaped name taken away, with the language's own settings.</summary>
    /// <param name="own">The names of the tool's environment; the process's own where none are given.</param>
    /// <param name="settings">The language's own settings, which its provider gives.</param>
    public static Dictionary<string, string?> Environment(IEnumerable<string>? own, IReadOnlyDictionary<string, string> settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var environment = AgentChildEnvironment.WithoutSecrets(own ?? AgentChildEnvironment.Own().Keys);

        foreach (var (name, value) in settings)
        {
            environment[name] = value;
        }

        return environment;
    }

    /// <summary>
    /// The environment of a child that Node runs, whichever language's tool it is: <see cref="Environment"/>'s, and Node's cache of compiled code off. A tool turns that cache on for itself, as TypeScript
    /// 6's do, in the machine's temporary folder and by the path it stands at, where nothing ever removes it: each worktree's own tools would leave theirs. A start is a tenth of a second or so the slower.
    /// </summary>
    /// <param name="own">The names of the tool's environment; the process's own where none are given.</param>
    /// <param name="settings">The language's own settings, which its provider gives; null where it has none.</param>
    public static Dictionary<string, string?> NodeEnvironment(IEnumerable<string>? own, IReadOnlyDictionary<string, string>? settings = null)
    {
        var environment = Environment(own, settings ?? new Dictionary<string, string>());
        environment[NodeCompiledCode.Off] = "1";
        return environment;
    }

    /// <summary>
    /// Runs <paramref name="request"/>: its result, and what it said where it failed - or, where its program could not be
    /// started at all, the program and why, with no result. The one way a resolver's child is run, so a toolchain that is not
    /// there is the project's why, never the end of the sync.
    /// </summary>
    /// <param name="runner">Starts the child.</param>
    /// <param name="request">The child.</param>
    /// <param name="cancellationToken">Stops it.</param>
    public static async Task<(ProcessResult? Result, string? Failed)> RunAsync(IProcessRunner runner, ProcessRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(request);

        try
        {
            var result = await runner.RunAsync(GraphToolchain.Held(request), cancellationToken).ConfigureAwait(false);

            if (result.Uncontained is { } left)
            {
                CodeGraphBind.Current?.Say($"'{Path.GetFileName(request.FileName)}' was run, and did not end well: {CodeGraphBind.OnOneLine(left)}");
            }

            return (result, result.Succeeded ? null : Said(result));
        }
        catch (ProgramStartException ex)
        {
            return (null, $"'{ex.FileName}' could not be started: {ex.Message.TrimEnd('.')}");
        }
        catch (ChildOutputUnreadException ex)
        {
            // It is that run that failed: what a child said before it, or another says, stands.
            return (null, ex.Message.TrimEnd('.'));
        }
    }

    /// <summary>
    /// What a failed run said: that it did not end in time, where it timed out; else its error lines; else what it wrote to its
    /// error stream, each line but a blank one or a web address it points to - so a <c>dotnet</c> whose global.json names an SDK
    /// not installed says that, never the address it ends on -; else the last line it wrote that is no such address; else its
    /// exit code.
    /// </summary>
    /// <param name="result">The run.</param>
    public static string Said(ProcessResult result)
    {
        ArgumentNullException.ThrowIfNull(result);

        if (result.TimedOut)
        {
            return "it did not end in time";
        }

        return SaidIn(result.StandardOutput, result.StandardError) ?? string.Create(CultureInfo.InvariantCulture, $"it exited with {result.ExitCode}");
    }

    /// <summary>What a child that failed said on its streams, as <see cref="Said"/> reads them; null where it said nothing.</summary>
    /// <param name="output">What it wrote to its output.</param>
    /// <param name="error">What it wrote to its error stream.</param>
    internal static string? SaidIn(string output, string error)
    {
        var lines = (output + "\n" + error).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var errors = lines.Where(line => line.Contains(": error ", StringComparison.OrdinalIgnoreCase) || line.StartsWith("error ", StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.Ordinal).ToList();
        var written = error.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Where(line => !IsAddress(line)).ToList();
        var said = lines.Where(line => !IsAddress(line)).ToList();

        return errors.Count > 0 ? ReportText.Apart(errors)
            : written.Count > 0 ? ReportText.Apart(written)
            : said.Count > 0 ? said[^1]
            : null;
    }

    /// <summary>Whether <paramref name="line"/> is a web address alone - one a child's message points to for more, which says nothing of its failure.</summary>
    private static bool IsAddress(string line)
        => Uri.TryCreate(line, UriKind.Absolute, out var address) && (address.Scheme == Uri.UriSchemeHttps || address.Scheme == Uri.UriSchemeHttp);
}
