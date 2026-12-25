using System.Collections.Concurrent;
using DssHarness.Core.Agents;
using DssHarness.Core.Anchors;
using DssHarness.Core.Configuration;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Output;
using DssHarness.Core.Repository;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// The issues the repository keeps for later, as the agents of a run file, change, close and look them up
/// (<see cref="IAgentIssues"/>): what each call says is a line of the agent's record and nothing else is written; its row is made
/// of those onto the registries' own as it stands (<see cref="ComposedIssue"/>), at each call and again under its fold's lock.
/// Every call is judged by the registries' own door (<see cref="IAnchorRegistryService.Check"/>, the weighing the
/// fold makes of the same row again), and one of an id another agent of the run holds unfolded is answered naming that agent. One call at a time of
/// a run, so no two agents file one issue without either being told. What a run's agents hold is read once from their
/// records and kept, and so are the registries, read again only where one was written since
/// (<see cref="IAnchorRegistryService.HoldAsync"/>): a call costs what it says and a look for each thing it names, however
/// many issues the run or the repository holds.
/// </summary>
/// <param name="store">Keeps each agent's issues, and says which agents are live.</param>
/// <param name="anchors">Reads the registries, and judges each row.</param>
/// <param name="fileSystem">Tells whether a registry or a fold's record was written since it was read.</param>
public sealed class FlowIssues(OrchestrationStore store, IAnchorRegistryService anchors, IFileSystem fileSystem)
{
    /// <summary>What each run's agents hold, by the run's directory.</summary>
    private readonly ConcurrentDictionary<string, RunIssues> _runs = new(StringComparer.Ordinal);

    /// <summary>
    /// The issue tools of <paramref name="agent"/>, or null where the repository keeps no registry its files cite, by the one
    /// reading of it (<see cref="AnchorCitationService.RootsOf"/>), which orient answers as <c>anchors</c>.
    /// </summary>
    /// <param name="context">The repository.</param>
    /// <param name="layout">The run.</param>
    /// <param name="agent">The agent.</param>
    /// <param name="worktree">Its worktree, whose directories a path it names may start at.</param>
    public IAgentIssues? Of(HarnessContext context, OrchestratorLayout layout, string agent, string worktree)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(layout);

        return AnchorCitationService.RootsOf(context.Config.Anchors).Count == 0
            ? null
            : new OfAgent(this, _runs.GetOrAdd(layout.Directory, _ => new RunIssues()), context.Layout.MainCheckoutRoot, context.Config.Anchors, layout, agent, worktree);
    }

    /// <summary>One issue as one agent holds it: what its calls said that no fold took in, and the row that makes.</summary>
    private sealed class HeldIssue(string id)
    {
        private readonly List<AgentIssueEntry> _untaken = [];
        private ComposedIssue? _composed;

        /// <summary>The issue's id.</summary>
        public string Id { get; } = id;

        /// <summary>What the agent filed it as last, taken in or not; null where it filed none of the id.</summary>
        public AgentIssueFields? Filed { get; private set; }

        /// <summary>The agent it is kept for, which filed it first; null where it is kept for none.</summary>
        public string? KeptFor { get; private set; }

        /// <summary>Whether a fold is left to take in anything said of it.</summary>
        public bool Untaken => _untaken.Count > 0;

        /// <summary>Whether what is left is a filing of the agent's.</summary>
        public bool Files => _untaken is [{ Said.Filed: not null }, ..];

        /// <summary>Whether the agent holds it against another's change: what is left is more than a filing kept for another.</summary>
        public bool Holds => Untaken && (KeptFor is null || !Files || _untaken.Count > 1);

        /// <summary>Takes in <paramref name="entry"/>, said after every one before it, and the issue as it made it where that is at hand.</summary>
        public void Say(AgentIssueEntry entry, ComposedIssue? composed = null)
        {
            _untaken.Add(entry);
            _composed = composed;

            if (entry.Said.Filed is { } filed)
            {
                (Filed, KeptFor) = (filed, entry.Said.KeptFor);
            }
        }

        /// <summary>Lets go of the first <paramref name="taken"/> calls of the agent's, which a fold took in.</summary>
        public void Took(int taken)
        {
            var gone = _untaken.TakeWhile(entry => entry.N <= taken).Count();

            if (gone > 0)
            {
                _untaken.RemoveRange(0, gone);
                _composed = null;
            }
        }

        /// <summary>The issue made of what is left onto <paramref name="there"/>, made again only where the registries' row is another.</summary>
        public ComposedIssue Over(AnchorRow? there, AnchorSettings settings)
            => _composed is { } composed && ReferenceEquals(composed.There, there)
                ? composed
                : _composed = _untaken.Aggregate(new ComposedIssue(Id, there), (issue, entry) => issue.With(entry.Said, settings));
    }

    /// <summary>What the agents of one run hold, read once, and the turn each call takes.</summary>
    private sealed class RunIssues
    {
        /// <summary>The turn: one call of the run at a time.</summary>
        public SemaphoreSlim Turn { get; } = new(1, 1);

        /// <summary>Each agent's issues, by its name and then by id; null until read.</summary>
        public Dictionary<string, Dictionary<string, HeldIssue>>? Held { get; set; }

        /// <summary>The agents that said something of an issue, by its id.</summary>
        public Dictionary<string, SortedSet<string>> Holders { get; } = new(AnchorIdMatch.Comparer);

        /// <summary>The issues an agent named a place of, by the place as a row spells it: whether one is open there now is asked as it is read.</summary>
        public Dictionary<string, SortedSet<string>> At { get; } = new(StringComparer.Ordinal);

        /// <summary>The registries as last read; null until read.</summary>
        public AnchorRegistriesHeld? Registries { get; private set; }

        /// <summary>The registries' rows that name a place, by the place, a closed one among them, which an agent may open again: whether one is open there now is asked as it is read.</summary>
        public Dictionary<string, SortedSet<string>> RegisteredAt { get; private set; } = [];

        /// <summary>How many of each agent's calls its folds took in, as last read.</summary>
        public Dictionary<string, StandingRead<int>> Taken { get; } = new(StringComparer.Ordinal);

        /// <summary>Takes <paramref name="held"/> as the registries, what names a place told again only where they were read anew.</summary>
        public void Hold(AnchorRegistriesHeld held)
        {
            if (!ReferenceEquals(Registries?.Rows, held.Rows))
            {
                RegisteredAt = new(StringComparer.Ordinal);

                foreach (var row in Work.Each(held.Rows.Values))
                {
                    foreach (var place in IssueRows.PlacesOf(row.CrossRefs))
                    {
                        Among(RegisteredAt, place, row.Id);
                    }
                }
            }

            Registries = held;
        }

        /// <summary>Takes in what <paramref name="agent"/> said last.</summary>
        public void Say(string agent, AgentIssueEntry entry, ComposedIssue? composed = null)
        {
            if (!Held!.TryGetValue(agent, out var held))
            {
                Held[agent] = held = new(AnchorIdMatch.Comparer);
            }

            if (!held.TryGetValue(entry.Issue, out var issue))
            {
                held[entry.Issue] = issue = new HeldIssue(entry.Issue);
            }

            issue.Say(entry, composed);
            Among(Holders, entry.Issue, agent);

            foreach (var place in (entry.Said.Filed ?? entry.Said.Changed)?.Places ?? [])
            {
                Among(At, IssueRows.PlaceSaid(place), entry.Issue);
            }
        }

        private static void Among(Dictionary<string, SortedSet<string>> sets, string key, string value)
        {
            if (!sets.TryGetValue(key, out var set))
            {
                sets[key] = set = new(StringComparer.Ordinal);
            }

            set.Add(value);
        }
    }

    /// <summary>The tools of one agent.</summary>
    private sealed class OfAgent(FlowIssues owner, RunIssues run, string main, AnchorSettings settings, OrchestratorLayout layout, string agent, string worktree) : IAgentIssues
    {
        private readonly AnchorIdRules _rules = AnchorIdRules.From(settings);

        /// <inheritdoc/>
        public Task<AgentIssueAnswer> FileAsync(AgentIssueFields fields, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(fields);

            return InTurnAsync(async () =>
            {
                var registered = await RegisteredAsync(cancellationToken).ConfigureAwait(false);
                var problems = ProblemsOf(fields, whole: true, registered);
                var (id, untitled) = IssueRows.IdOf(fields.Title ?? string.Empty, _rules);

                if (id is null)
                {
                    return Not("not filed", [untitled!, .. problems]);
                }

                var own = Own(id);
                var there = registered.GetValueOrDefault(id);

                // The same call again - a turn retried, a conversation gone on with - is no second issue.
                if (own is { Filed: { } before } && before.Same(fields) && (there is not null || own.Files))
                {
                    return new AgentIssueAnswer(true, $"filed already: {Said(id, own.Over(there, settings).Row!)}; nothing changed") { Id = id };
                }

                if (there is not null)
                {
                    return Not($"not filed: {id} is there already ({IssueRows.StateSaid(there.Status)}): {IssueRows.TitleOf(there.Trigger)}. {Elsewise(there.IsClosed)}", problems) with { Id = id };
                }

                if (own is { Files: true })
                {
                    var filed = own.Over(null, settings).Row!;
                    return Not($"not filed: you filed {id} already ({IssueRows.StateSaid(filed.Status)}). {(AnchorStatus.IsClosed(filed.Status) ? Elsewise(closed: true) : "Change what it says with amend_issue")}", problems) with { Id = id };
                }

                var holder = HolderBeside(id);
                var said = new AgentIssueSaid { Filed = fields, KeptFor = holder };
                var made = problems.Count == 0 ? new ComposedIssue(id, null).With(said, settings) : null;

                if (made is not null)
                {
                    problems.AddRange(Door(made));
                }

                if (problems.Count > 0)
                {
                    return Not("not filed", problems);
                }

                Keep(id, said, made!);

                if (holder is not null)
                {
                    return new AgentIssueAnswer(
                        false,
                        $"not filed again: agent {holder} filed {id} first, and its work is not folded yet. What you gave is kept beside your own work and is filed with "
                        + $"it where {holder}'s is not in by then, so nothing is lost: name the issue by that id") { Id = id };
                }

                return new AgentIssueAnswer(true, $"filed {Said(id, made!.Row!)}: it goes in as your work is folded; name it by that id where the work belongs{Counted(made.Row!)}{Alike(id, fields.Places, registered)}") { Id = id };
            }, cancellationToken);
        }

        /// <inheritdoc/>
        public async Task<IReadOnlyList<string>> RefusalsAsync(AgentIssueFields fields, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(fields);
            List<string> problems = [];

            _ = await InTurnAsync(async () =>
            {
                var registered = await RegisteredAsync(cancellationToken).ConfigureAwait(false);
                var (id, untitled) = IssueRows.IdOf(fields.Title ?? string.Empty, _rules);
                problems = [.. id is null ? [untitled!] : Array.Empty<string>(), .. ProblemsOf(fields, whole: true, registered)];

                if (problems.Count == 0)
                {
                    var there = registered.GetValueOrDefault(id!);
                    var said = there is null
                        ? new AgentIssueSaid { Filed = fields }
                        : new AgentIssueSaid { Changed = fields with { Title = null, Priority = null, OpenAgain = there.IsClosed ? "it was found again" : null } };
                    problems.AddRange(Door(new ComposedIssue(id!, there).With(said, settings)));
                }

                return new AgentIssueAnswer(true, string.Empty);
            }, cancellationToken).ConfigureAwait(false);

            return problems;
        }

        /// <inheritdoc/>
        public Task<AgentIssueAnswer> AmendAsync(string id, AgentIssueFields change, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(id);
            ArgumentNullException.ThrowIfNull(change);

            return InTurnAsync(async () =>
            {
                var registered = await RegisteredAsync(cancellationToken).ConfigureAwait(false);
                var problems = ProblemsOf(change, whole: false, registered);

                if (change.IsEmpty)
                {
                    problems.Add("give at least one field to change");
                }

                var (current, refused) = Current(id, registered, "changed", opens: change.OpenAgain is not null);

                if (refused is not null)
                {
                    return Not(refused, problems);
                }

                var closed = AnchorStatus.IsClosed(current!.Row!.Status);

                if (change.OpenAgain is not null && !closed)
                {
                    problems.Add("open_again is given and the issue is open: leave it out");
                }

                var said = new AgentIssueSaid { Changed = change };
                var made = current.With(said, settings);

                if (problems.Count == 0)
                {
                    problems.AddRange(Door(made));
                }

                if (problems.Count > 0)
                {
                    return Not($"{id} is not changed", problems);
                }

                Keep(id, said, made);

                return new AgentIssueAnswer(true, $"{(closed ? "opened again" : "changed")} {Said(id, made.Row!)}: it goes in as your work is folded{(made.There is null ? Counted(made.Row!) : string.Empty)}");
            }, cancellationToken);
        }

        /// <inheritdoc/>
        public Task<AgentIssueAnswer> CloseAsync(string id, string done, string shownBy, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(id);

            return InTurnAsync(async () =>
            {
                var registered = await RegisteredAsync(cancellationToken).ConfigureAwait(false);
                List<string> problems = [.. Blank(("done", done), ("shown_by", shownBy))];
                var (current, refused) = Current(id, registered, "closed", opens: false);

                if (refused is not null)
                {
                    return Not(refused, problems);
                }

                var said = new AgentIssueSaid { Closed = new(done, shownBy) };
                var made = problems.Count == 0 ? current!.With(said, settings) : null;

                if (made is not null)
                {
                    problems.AddRange(Door(made));
                }

                if (problems.Count > 0)
                {
                    return Not($"{id} is not closed", problems);
                }

                Keep(id, said, made!);

                return new AgentIssueAnswer(true, $"closed {Said(id, made!.Row!)}: it counts once your work passes the run's checks and is folded, and stays open where it is not");
            }, cancellationToken);
        }

        /// <inheritdoc/>
        public async Task<IReadOnlyList<string>> LinesAsync(string? text, CancellationToken cancellationToken)
        {
            List<string> lines = [];

            await InTurnAsync(async () =>
            {
                var registered = await RegisteredAsync(cancellationToken).ConfigureAwait(false);

                foreach (var row in Work.Each(registered.Values))
                {
                    Add(IssueRows.Declared(row), string.Empty);
                }

                foreach (var (name, held) in run.Held!.Where(held => IsLive(held.Key)))
                {
                    Refresh(name);

                    foreach (var issue in Work.Each(held.Values))
                    {
                        if (issue is { Files: true, KeptFor: null } && !registered.ContainsKey(issue.Id))
                        {
                            Add(issue.Over(null, settings).Row!, name == agent ? ", filed by you, not folded yet" : $", filed by agent {name}, not folded yet");
                        }
                    }
                }

                return new AgentIssueAnswer(true, string.Empty);
            }, cancellationToken).ConfigureAwait(false);

            return lines;

            void Add(AnchorRowDeclaration row, string by)
            {
                var where = IssueRows.PlacesOf(row.CrossRefs).FirstOrDefault();
                var line = $"{row.Id}: kept for later, {IssueRows.StateSaid(row.Status)}{by} - {IssueRows.TitleOf(row.Trigger)}{(where is null ? string.Empty : $" ({where})")}";

                if (text is null || new[] { line, row.Trigger, row.ClosingWork, row.CrossRefs }.Any(said => said.Contains(text, StringComparison.OrdinalIgnoreCase)))
                {
                    lines.Add(line);
                }
            }
        }

        /// <summary>The issue as a change of it finds it: the registries' row with what the agent said of it and no fold took, or why it cannot be <paramref name="what"/>.</summary>
        private (ComposedIssue? Issue, string? Refused) Current(string id, IReadOnlyDictionary<string, AnchorRow> registered, string what, bool opens)
        {
            var own = Own(id);
            var there = registered.GetValueOrDefault(id);

            if (there is null && own is not { Files: true })
            {
                return (null, HolderBeside(id) is { } filer
                    ? $"{id} is not {what}: agent {filer} filed it, and its work is not folded yet"
                    : $"{id} is not {what}: it is no issue the repository keeps, and none you filed; look its id up with search_issues");
            }

            if (there is not null && HolderBeside(id) is { } holder)
            {
                return (null, $"{id} is not {what}: agent {holder} changed it, and its work is not folded yet; say in your report what you would have changed");
            }

            // One it filed whose id the registries came to hold meanwhile is the same issue: theirs, with what it said added.
            var issue = own is { Untaken: true } ? own.Over(there, settings) : new ComposedIssue(id, there);

            return AnchorStatus.IsClosed(issue.Row!.Status) && !opens
                ? (null, $"{id} is not {what}: it is closed already. {Elsewise(closed: true)}")
                : (issue, null);
        }

        /// <summary>What to do with an issue that is there already in place of filing it.</summary>
        private static string Elsewise(bool closed)
            => closed
                ? "Where it came back, or the work that closed it is undone, open it again with amend_issue, saying why in open_again; file what is another thing under a title of its own, naming this one in relates_to"
                : "Name it by that id; add what you know of it with amend_issue";

        /// <summary>Every problem of the fields themselves, each by the field it is in.</summary>
        /// <param name="fields">The fields.</param>
        /// <param name="whole">Whether they file an issue, and must say all of it.</param>
        /// <param name="registered">The registries' rows.</param>
        private List<string> ProblemsOf(AgentIssueFields fields, bool whole, IReadOnlyDictionary<string, AnchorRow> registered)
        {
            List<string> problems =
            [
                .. Blank(
                    ("problem", fields.Problem ?? (whole ? string.Empty : null)),
                    ("remaining", fields.Remaining ?? (whole ? string.Empty : null)),
                    ("priority", fields.Priority ?? (whole ? string.Empty : null)),
                    ("in_the_way", fields.InTheWay),
                    ("lifted_by", fields.LiftedBy),
                    ("open_again", fields.OpenAgain)),
                .. fields.Places.Any(string.IsNullOrWhiteSpace) ? ["places holds an empty one"] : Array.Empty<string>(),
            ];

            if (fields.InTheWay is null != fields.LiftedBy is null)
            {
                problems.Add(fields.InTheWay is null
                    ? "lifted_by is given and in_the_way is not: say what is in the way as well"
                    : "in_the_way is given and lifted_by is not: say what would lift it as well");
            }

            problems.AddRange(fields.RelatesTo
                .Where(related => !registered.ContainsKey(related.Trim()) && Own(related.Trim()) is null)
                .Select(related => $"relates_to names '{related}', which is no issue the repository keeps and none you filed"));

            return problems;
        }

        /// <summary>Each of <paramref name="fields"/> given that says nothing; one that is null is not given.</summary>
        private static IEnumerable<string> Blank(params (string Name, string? Text)[] fields)
            => fields.Where(field => field.Text is not null && !field.Text.Any(char.IsLetterOrDigit)).Select(field => $"{field.Name} says nothing: say it in words");

        /// <summary>Every problem the registries' door finds in the row of <paramref name="issue"/>, as the agent's fold would check it, in the fields' words.</summary>
        private IEnumerable<string> Door(ComposedIssue issue)
            => owner.Anchors.Check(
                run.Registries!,
                new AnchorComposedRow(issue.Id, _ => issue.Row),
                id => Own(id) is not null,
                [.. owner.Files.EnumerateDirectories(worktree).Select(directory => Path.GetFileName(Path.TrimEndingDirectorySeparator(directory))).Where(name => name != ".git")])
                .SelectMany(IssueRows.InTheFieldsWords)
                .Distinct(StringComparer.Ordinal);

        /// <summary>Keeps what a call said, a line of the agent's record, and the issue as it makes it.</summary>
        private void Keep(string id, AgentIssueSaid said, ComposedIssue made)
            => run.Say(agent, new AgentIssueEntry(owner.Store.SayOfIssue(layout, agent, id, said), id, said), made);

        private HeldIssue? Own(string id) => run.Held!.GetValueOrDefault(agent)?.GetValueOrDefault(id);

        /// <summary>The live agent beside this one whose filing or change of <paramref name="id"/> no fold took yet; null where none is. One that keeps it for another holds nothing.</summary>
        private string? HolderBeside(string id)
            => run.Holders.GetValueOrDefault(id)?.FirstOrDefault(name => name != agent && HeldBy(name, id) is { Holds: true });

        /// <summary>The issue <paramref name="id"/> as the agent <paramref name="name"/> holds it, where that agent is live.</summary>
        private HeldIssue? HeldBy(string name, string id)
        {
            if (!IsLive(name))
            {
                return null;
            }

            Refresh(name);
            return run.Held![name].GetValueOrDefault(id);
        }

        private bool IsLive(string name) => owner.Store.ReadAgent(layout, name) is { State: AgentStates.Live };

        /// <summary>
        /// Lets go of what the folds of the agent <paramref name="name"/> took in, as the record of its calls says, which a fold
        /// notes it in (<see cref="AgentIssuesChange.Taken"/>) and nothing else does: read on only where it was written since.
        /// </summary>
        private void Refresh(string name)
        {
            if (run.Taken.GetValueOrDefault(name) is { Stands: true })
            {
                return;
            }

            var record = layout.AgentPlaceAt(owner.Files, name).IssuesFile;
            var taken = StandingRead<int>.Of(owner.Files, [record], () => owner.Store.ReadAgentIssues(layout, name)?.Taken ?? 0);

            if (taken.Read > (run.Taken.GetValueOrDefault(name)?.Read ?? 0))
            {
                foreach (var issue in Work.Each(run.Held!.GetValueOrDefault(name)?.Values ?? Enumerable.Empty<HeldIssue>()))
                {
                    issue.Took(taken.Read);
                }
            }

            run.Taken[name] = taken;
        }

        /// <summary>The registries' rows, by id: read again only where one of the files was written since the last call of the run.</summary>
        private async Task<IReadOnlyDictionary<string, AnchorRow>> RegisteredAsync(CancellationToken cancellationToken)
        {
            run.Hold(await owner.Anchors.HoldAsync(main, run.Registries, cancellationToken).ConfigureAwait(false));

            return run.Registries!.Rows;
        }

        /// <summary>What the run's check of its issues makes of a new one left open, where it counts against it.</summary>
        private static string Counted(AnchorRowDeclaration row)
            => AnchorStatus.TryParse(row.Status, out var state) && state == AnchorState.Open && !IssueRows.SaysWhatIsInTheWay(row.Trigger)
                ? ". It says nothing in the way, so the run's check fails it unless the work closes as many: do it now, or say what is in_the_way and what it is lifted_by"
                : string.Empty;

        /// <summary>The open issues that name a place this one does: said, for the agent to tell whether one is the same, and never refused.</summary>
        private string Alike(string id, IReadOnlyList<string> places, IReadOnlyDictionary<string, AnchorRow> registered)
        {
            var alike = new SortedSet<string>(StringComparer.Ordinal);

            foreach (var place in places.Select(IssueRows.PlaceSaid).Distinct(StringComparer.Ordinal))
            {
                foreach (var other in run.RegisteredAt.GetValueOrDefault(place, []).Concat(run.At.GetValueOrDefault(place, [])))
                {
                    if (IsOpenAt(other, place))
                    {
                        alike.Add(other);
                    }
                }
            }

            alike.Remove(id);

            return alike.Count == 0 ? string.Empty : $". Open issues that name the same place: {string.Join(", ", alike)}";

            // As it stands now: the row of the live agent that holds it, else the registries' own.
            bool IsOpenAt(string other, string place)
            {
                var there = registered.GetValueOrDefault(other);
                var row = run.Holders.GetValueOrDefault(other)?.Select(name => HeldBy(name, other)).FirstOrDefault(held => held is { Holds: true })?.Over(there, settings).Row
                    ?? (there is null ? null : IssueRows.Declared(there));

                return row is not null && !AnchorStatus.IsClosed(row.Status) && IssueRows.PlacesOf(row.CrossRefs).Contains(place, StringComparer.Ordinal);
            }
        }

        private static string Said(string id, AnchorRowDeclaration row) => $"{id} ({IssueRows.StateSaid(row.Status)})";

        private static AgentIssueAnswer Not(string what, IReadOnlyCollection<string> problems)
            => new(false, problems.Count == 0 ? what : $"{what}: {string.Join("; ", problems.Select(problem => problem.TrimEnd('.')))}");

        /// <summary>Runs <paramref name="call"/> alone of the run's, what its agents hold read first where no call read it yet.</summary>
        private async Task<AgentIssueAnswer> InTurnAsync(Func<Task<AgentIssueAnswer>> call, CancellationToken cancellationToken)
        {
            await run.Turn.WaitAsync(cancellationToken).ConfigureAwait(false);

            try
            {
                if (run.Held is null)
                {
                    var read = owner.Store.Agents(layout)
                        .Select(entry => (entry.Name, Said: owner.Store.ReadAgentIssues(layout, entry.Name)?.Said ?? []))
                        .ToList();

                    run.Held = new(StringComparer.Ordinal);

                    foreach (var (name, said) in read)
                    {
                        foreach (var entry in Work.Each(said))
                        {
                            run.Say(name, entry);
                        }
                    }
                }

                Refresh(agent);

                return await call().ConfigureAwait(false);
            }
            finally
            {
                run.Turn.Release();
            }
        }
    }

    private OrchestrationStore Store => store;

    private IAnchorRegistryService Anchors => anchors;

    private IFileSystem Files => fileSystem;
}
