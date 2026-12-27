using DssHarness.Core.Agents;
using DssHarness.Core.Agents.Runtime;
using DssHarness.Core.Codebase;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// What <c>note_slice</c> does with a note one work item's agent gives for another's: the slice found (<see cref="FlowSlices"/>),
/// the place looked at - it is there, or the other slice's item names it, made yet or not, and the other slice owns the file,
/// changed it, or uses the declaration by the graph -
/// and the note kept in the run's record (<see cref="OrchestrationStore.AddNote"/>), whose engine gives it. Where the graph
/// cannot tell, that is said to the sender and on the note, and it is sent: what cannot be told is never taken for no.
/// </summary>
/// <param name="store">Reads the run's records, and keeps its notes.</param>
/// <param name="changes">Which files a slice changed.</param>
/// <param name="fileSystem">Looks at the place.</param>
/// <param name="platform">How this machine compares paths.</param>
/// <param name="clock">Dates a note.</param>
/// <param name="graph">Reads the run's codebase graph; null where none is given, and what a slice uses cannot be told.</param>
public sealed class FlowNoteSender(OrchestrationStore store, ItemChanges changes, IFileSystem fileSystem, IHostPlatform platform, TimeProvider clock, ICodebaseGraphService? graph = null)
{
    /// <summary>The note tool of the step <paramref name="instance"/>.</summary>
    /// <param name="place">The run's place.</param>
    /// <param name="context">The repository's context.</param>
    /// <param name="instance">The step whose agent sends.</param>
    /// <param name="worktree">The agent's worktree.</param>
    public IAgentNotes Of(FlowRunPlace place, HarnessContext context, string instance, string worktree)
    {
        ArgumentNullException.ThrowIfNull(place);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentException.ThrowIfNullOrWhiteSpace(instance);
        ArgumentException.ThrowIfNullOrWhiteSpace(worktree);

        return new OfAStep(this, place, context, instance, worktree);
    }

    private const string NothingSent = "nothing was sent";

    private async Task<AgentNoteAnswer> SendAsync(OfAStep from, AgentNote note, CancellationToken cancellationToken)
    {
        var layout = OrchestratorLayout.Of(from.Context.Layout, from.Place.Run);
        var (flow, gone) = store.OfTheRun(layout, () => store.ReadToChange(() => store.ReadFlow(layout)));

        if (flow is null)
        {
            return Refused(gone ?? $"run '{from.Place.Run}' holds no '{layout.FlowFile}'");
        }

        var items = FlowItems.Of(flow);
        var slices = FlowSlices.Of(flow, items);
        var (to, unnamed) = slices.Find(note.Slice);

        if (to is null)
        {
            return Refused(unnamed!);
        }

        if (slices.Holding(from.Instance) is not { } own)
        {
            return Refused("your step is of no slice");
        }

        if (to.Named.Item == own.Named.Item)
        {
            return Refused($"'{to.Name}' is your own slice");
        }

        if (to.Standing == FlowSliceStanding.NotBegun)
        {
            return Refused($"nobody works on '{to.Name}' yet: its agent reads the code as it stands once it begins");
        }

        if (to.Standing == FlowSliceStanding.Over)
        {
            return Refused($"'{to.Name}' is over, so nobody is left to read a note");
        }

        var (refusal, doubts) = await JudgedAsync(layout, from, note, to, items, cancellationToken).ConfigureAwait(false);

        if (refusal is not null)
        {
            return Refused(refusal);
        }

        var (sent, before) = store.AddNote(layout, id => new FlowNote(id, clock.GetUtcNow(), new FlowNoteTo(to.Named.Item!, to.Name), note.Text)
        {
            From = new FlowNoteFrom(own.Named.Item!, own.Name, from.Instance),
            Kind = note.Kind,
            Place = new FlowNotePlace(note.Path, note.Name),
            Doubts = doubts,
        });

        return new AgentNoteAnswer(true, before
            ? $"you sent '{to.Name}' the same note before, as {sent.Id}; {NothingSent} again"
            : $"note {sent.Id} is sent: the agent of '{to.Name}' is given it {(to.Now.Any(step => step.Writes && FlowStatus.IsRunning(step.Record)) ? "between its turns" : "as its next step that writes code begins, if one does")}. Go on with your work; no answer comes back."
                + (doubts is null ? string.Empty : $" It could not be told whether '{to.Name}' uses that place ({FlowNoteDoubts.Said(doubts)}), and the note says so."));
    }

    private static AgentNoteAnswer Refused(string why) => new(false, $"{ReportText.Sentence(why).TrimEnd('.')}; {NothingSent}");

    /// <summary>Why the place is none the other slice has to know of; or, where that cannot be told, what kept it from being told; neither where it is.</summary>
    private async Task<(string? Refusal, IReadOnlyList<string>? Doubts)> JudgedAsync(OrchestratorLayout layout, OfAStep from, AgentNote note, FlowSlice to, FlowItems items, CancellationToken cancellationToken)
    {
        if (OrchestrationRules.RelativePathProblem(note.Path, "the path") is not null)
        {
            return ($"'{note.Path}' is outside your worktree", null);
        }

        // As the other slice knows it: a place the sender renamed, moved or removed is in the other's tree still.
        List<string> trees = [from.Worktree, .. to.Agents.Select(agent => TreeOf(layout, from.Context, agent)).OfType<string>(), from.Context.Layout.MainCheckoutRoot];

        var comparison = platform.PathComparison;
        var owned = FlowIssueHold.OwnedOf(to.Named.Planned, path => trees.Any(tree => fileSystem.KindOf(Path.Combine(tree, path)) == PathKind.Directory)).Select(entry => entry.Pattern).ToList();

        // A file its item names, written out, is one that slice knows of, made yet or not: what it is about to make is what
        // it has to be told of soonest. One only a directory or a wildcard of it would hold is named by nobody.
        if (!trees.Any(tree => fileSystem.KindOf(Path.Combine(tree, note.Path)) == PathKind.File)
            && (trees.Any(tree => fileSystem.KindOf(Path.Combine(tree, note.Path)) != PathKind.None)
                || !owned.Any(pattern => pattern.NamesAPath && pattern.Matches(note.Path, comparison) && string.Equals(string.Join('/', pattern.Literal), note.Path, comparison))))
        {
            return ($"no file '{note.Path}' is in your worktree, nor in the one '{to.Name}' works in: name the place as that slice knows it, before your change", null);
        }

        var paths = (await changes.PathsAsync(from.Place, from.Context, [to.Named.Item!], items, cancellationToken).ConfigureAwait(false))[to.Named.Item!];
        var changed = paths.Files.Select(file => file.Path).ToHashSet(StringComparer.FromComparison(comparison));

        bool Theirs(string path) => changed.Contains(path) || owned.Any(pattern => pattern.Matches(path, comparison));

        var theirs = Theirs(note.Path);

        if (theirs && note.Name is null)
        {
            return (null, null);
        }

        // Each view its agents are served says what the slice sees: the declaration, and what of its files names it.
        var doubts = new List<string>();
        var (looked, declared) = (false, false);

        foreach (var agent in to.Agents)
        {
            CodebaseGraphRead? read;

            try
            {
                (read, var unread) = graph is null ? (null, null) : await CodebaseGraphService.ReadOnlyOrUnreadAsync(graph, layout, agent, GraphAgentsWork.OfTheRun(from.Context, agent), cancellationToken).ConfigureAwait(false);

                if (unread is not null)
                {
                    doubts.Add(FlowNoteDoubts.GraphUnread);
                }
            }
            catch (Exception unseen) when (KnownCauses.Answerable(unseen))
            {
                doubts.Add(FlowNoteDoubts.GraphUnread);
                continue;
            }

            if (read is null)
            {
                continue;
            }

            using (read)
            {
                looked = true;
                var view = new CodebaseGraphQueries(read);
                var seen = Look(view, read, note, theirs, Theirs, comparison);
                declared |= seen.Declared;

                if (seen.Uses)
                {
                    return (null, null);
                }

                doubts.AddRange(seen.Doubts);
            }
        }

        if (!looked && doubts.Count == 0)
        {
            doubts.Add(FlowNoteDoubts.NoGraph);
        }

        if (doubts.Count > 0)
        {
            // A file of its own is its own whatever the graph cannot say of a name in it.
            return (null, theirs ? null : [.. doubts.Distinct(StringComparer.Ordinal)]);
        }

        if (!declared)
        {
            return ($"'{note.Path}' declares no '{note.Name}' as '{to.Name}' has it: name the place as that slice knows it, before your change", null);
        }

        if (theirs)
        {
            return (null, null);
        }

        return paths.Doubts.Count > 0 ? (null, [FlowNoteDoubts.ChangesUntold])
            : owned.Count == 0 && changed.Count == 0 ? (null, [FlowNoteDoubts.FilesUnknown])
            : ($"'{to.Name}' neither owns nor changed '{note.Path}', and none of its files uses {(note.Name is { } name ? $"'{name}'" : "it")}", null);
    }

    /// <summary>What one view of the other slice says of the place: whether it declares it, whether a file of that slice names it for sure, and what of either it cannot tell.</summary>
    private static (bool Declared, bool Uses, IReadOnlyList<string> Doubts) Look(CodebaseGraphQueries view, CodebaseGraphRead read, AgentNote note, bool own, Func<string, bool> theirs, StringComparison comparison)
    {
        if (view.HeldPath(note.Path, comparison) is not { } held)
        {
            return (false, false, [FlowNoteDoubts.FileUnheld]);
        }

        var doubts = new List<string>();

        if (!view.Parsed(held))
        {
            doubts.Add(FlowNoteDoubts.FileUnsure);
        }
        else if (view.UnsureOfFile(held) is not null)
        {
            doubts.Add(FlowNoteDoubts.FileUnsure);
        }

        var ids = view.InFile(held).Where(id => note.Name is null || (view.Part(id, held) is { } card && Names(card, note.Name))).ToList();

        if (own)
        {
            // Its own file: only whether it declares the name is asked.
            return (ids.Count > 0, ids.Count > 0, doubts);
        }

        var unsureOf = false;

        foreach (var id in ids)
        {
            foreach (var reference in view.ReferencesTo(id, GraphRelations.Naming).Where(reference => theirs(reference.Path)))
            {
                if (!CodeConfidences.Unsure(reference.Confidence))
                {
                    return (true, true, []);
                }

                unsureOf = true;
            }

            unsureOf |= view.Unsure(id);
        }

        if (unsureOf)
        {
            doubts.Add(FlowNoteDoubts.UsesUnsure);
        }

        // A use it cannot see: a file the answer lost, or one of that slice the graph could not bind, of a language whose code
        // names what the place's declares. One of another language never does, bound or not.
        var naming = read.Files[held].Language is { } language ? CodeGraphExtractors.OfThisBuild.Naming(language) : [];

        if (view.Unheld.Count > 0 || Work.Each(read.Files).Any(file => file.Value.Language is { } its && naming.Contains(its, StringComparer.Ordinal) && view.Dynamic(file.Key) && theirs(file.Key)))
        {
            doubts.Add(FlowNoteDoubts.FilesUnbound);
        }

        return (ids.Count > 0, false, doubts);
    }

    /// <summary>Whether <paramref name="name"/> is what an agent calls <paramref name="card"/>: its simple name, its whole one, or its last parts.</summary>
    private static bool Names(GraphCard card, string name)
        => string.Equals(card.Name, name, StringComparison.Ordinal)
            || string.Equals(card.Qualified, name, StringComparison.Ordinal)
            || card.Qualified.EndsWith($".{name}", StringComparison.Ordinal)
            || card.Qualified.EndsWith($"::{name}", StringComparison.Ordinal);

    private string? TreeOf(OrchestratorLayout layout, HarnessContext context, string agent)
        => store.ReadToChange(() => store.ReadAgent(layout, agent)) is { State: AgentStates.Live } record ? AgentWorktrees.WorkedIn(fileSystem, record, context.Layout) : null;

    private sealed record OfAStep(FlowNoteSender Sender, FlowRunPlace Place, HarnessContext Context, string Instance, string Worktree) : IAgentNotes
    {
        public async Task<AgentNoteAnswer> SendAsync(AgentNote note, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(note);

            try
            {
                return await Sender.SendAsync(this, note, cancellationToken).ConfigureAwait(false);
            }
            catch (HarnessException unread) when (KnownCauses.Answerable(unread))
            {
                return Refused(unread.Message);
            }
        }
    }
}
