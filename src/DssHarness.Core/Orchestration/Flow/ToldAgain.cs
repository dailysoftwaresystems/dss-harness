using DssHarness.Core.Results;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// Which of an agent's own change, as it is told now, a fold of it that was cut off told and wrote already: the one place
/// that says so. The main tree then holds it alike, which looks as another's change of it would, and only the records of
/// that fold tell the two apart.
/// </summary>
/// <remarks>
/// A path is told again of a fold only where every record says so: the fold's write wrote the path as the agent holds it,
/// by what it wrote down as it went (<see cref="FlowFoldWrite"/>), and neither it nor any fold of the agent's since began
/// to record what the two trees hold alike as shared, from which on the agent is told from that and no longer from what
/// both held before; both sides of the path are those the fold told (<see cref="FlowOwnPath"/>); the main tree moved
/// there, and holds just what the agent does; and nothing else may have changed the path in the main tree or in the agent
/// since - no later fold, of any agent, and neither a command run by hand nor a refresh or a rebase that took the agent's
/// change of it. A fold that went through, one that never wrote the path, one whose records do not read and what the tree
/// alone tells after a crash are never evidence of it, and neither are two names, or two sides, that are the same. What a
/// refresh or a rebase took in is never told again of a fold, for nobody is said to have made it.
/// </remarks>
internal static class ToldAgain
{
    /// <summary>Each path of <paramref name="told"/> a fold of <paramref name="agent"/>'s told and wrote already, with that fold, in its order.</summary>
    /// <param name="store">Reads what each fold told and wrote.</param>
    /// <param name="layout">The run's orchestrator.</param>
    /// <param name="ledger">
    /// The run's ledger of its folds, no older than the change was weighed; for a fold's change, as it stands under the
    /// main tree's lock the fold's write is made under, to which what was weighed is held, right before that begins. Null
    /// where it has none.
    /// </param>
    /// <param name="agent">The agent.</param>
    /// <param name="told">Reads its own change, asked for only where a fold of it was cut off.</param>
    public static IReadOnlyList<FlowToldAgain> Of(
        OrchestrationStore store,
        OrchestratorLayout layout,
        FlowFoldLedgerFile? ledger,
        string agent,
        Func<FlowOwnChanges?> told)
    {
        // Each fold of the agent's that was cut off since one last began to record what both trees hold as shared, with
        // what it wrote and what it told - one that never began to write wrote nothing down, and tells nothing again.
        // Nothing is read of one that went through, which began to record it, nor of any before it.
        var cutOff = new Dictionary<string, (IReadOnlyDictionary<string, string?> Wrote, IReadOnlyDictionary<string, FlowOwnPath> Told)>(StringComparer.Ordinal);

        foreach (var fold in Enumerable.Reverse(ledger?.Folds ?? []).Where(fold => fold.Agent == agent))
        {
            if (fold.State == FlowFoldEntry.Applied || WroteUnshared(store, layout, fold.Id) is not { } wrote)
            {
                break;
            }

            cutOff.Add(fold.Id, (wrote, ToldBy(store, layout, fold.Id)));
        }

        if (cutOff.Count == 0)
        {
            return [];
        }

        var held = (Read(told)?.Paths ?? []).Where(path => path.InMain == true).ToList();
        var newest = Newest(ledger!, agent, held.Select(path => path.Path).ToHashSet(StringComparer.Ordinal));
        var again = new List<FlowToldAgain>();

        foreach (var path in held)
        {
            if (newest.TryGetValue(path.Path, out var id)
                && cutOff.TryGetValue(id, out var fold)
                && fold.Wrote.TryGetValue(path.Path, out var wrote)
                && wrote == path.After?.Content
                && fold.Told.GetValueOrDefault(path.Path) is { } then
                && (then.Before, then.After) == (path.Before, path.After))
            {
                again.Add(new FlowToldAgain(path.Path, id));
            }
        }

        return again;
    }

    /// <summary>
    /// The newest fold that may have changed each of <paramref name="paths"/> in the main tree: none where something else
    /// may have since, or took what <paramref name="agent"/> changed there.
    /// </summary>
    private static Dictionary<string, string> Newest(FlowFoldLedgerFile ledger, string agent, HashSet<string> paths)
    {
        var newest = new Dictionary<string, string>(StringComparer.Ordinal);
        var places = new Dictionary<string, int>(StringComparer.Ordinal);

        foreach (var fold in ledger.Folds)
        {
            places.Add(fold.Id, places.Count);

            foreach (var path in fold.Paths.Where(path => paths.Contains(path.Path) && MayHaveChanged(fold, path)))
            {
                newest[path.Path] = fold.Id;
            }
        }

        foreach (var move in ledger.Moves.Where(move => move.After is not null && (move.Instance is null || move.Agent == agent)))
        {
            foreach (var path in move.Paths)
            {
                if (newest.TryGetValue(path, out var fold) && places[move.After!] >= places[fold])
                {
                    newest.Remove(path);
                }
            }
        }

        return newest;
    }

    /// <summary>
    /// Whether <paramref name="fold"/> may have changed <paramref name="path"/> in the main tree: it did, or only the tree
    /// tells whether it did, before it is settled or after.
    /// </summary>
    private static bool MayHaveChanged(FlowFoldEntry fold, FlowFoldPath path)
        => fold.Unsettled ? fold.WrittenUnrecorded : fold.ReadFromTree == true || path.Changed == true;

    /// <summary>
    /// What the write of the fold <paramref name="id"/> left at each path it wrote; null where it began to record what
    /// both trees hold as shared, or may have, for what it wrote down does not read.
    /// </summary>
    private static IReadOnlyDictionary<string, string?>? WroteUnshared(OrchestrationStore store, OrchestratorLayout layout, string id)
        => Read(() => store.ReadFoldWrites(layout, id)) is { } writes && !writes.Any(write => write.Shared == true)
            ? writes.GroupBy(write => write.Path!, StringComparer.Ordinal).ToDictionary(path => path.Key, path => path.Last().Digest, StringComparer.Ordinal)
            : null;

    /// <summary>Each path the fold <paramref name="id"/> told its agent's own change of; none where its record is gone or does not read.</summary>
    private static IReadOnlyDictionary<string, FlowOwnPath> ToldBy(OrchestrationStore store, OrchestratorLayout layout, string id)
        => (Read(() => store.ReadOwnChanges(layout, id))?.Paths ?? []).ToDictionary(path => path.Path, StringComparer.Ordinal);

    /// <summary>What <paramref name="read"/> reads, or null where it does not read: nothing is then said to be told again, and nothing is stopped by it.</summary>
    private static T? Read<T>(Func<T?> read)
        where T : class
    {
        try
        {
            return read();
        }
        catch (HarnessException)
        {
            return null;
        }
    }
}

/// <summary>
/// What the write of one fold writes down of itself as it goes (<see cref="FlowFoldWrite"/>), under the main tree's lock it
/// is made under: what is certain of it once it is cut off. A path that cannot be written down stops nothing, for it is
/// never taken for written; that the fold began to record what both trees hold as shared is written down always, before
/// it does, or the fold does not.
/// </summary>
/// <param name="store">Opens the log.</param>
/// <param name="layout">The run's orchestrator.</param>
/// <param name="id">The fold's entry.</param>
internal sealed class FoldWrites(OrchestrationStore store, OrchestratorLayout layout, string id) : IDisposable
{
    private DssHarness.Core.Agents.AppendLog? _log;
    private bool _failed;

    /// <summary>Writes down that the write left <paramref name="digest"/> at <paramref name="path"/>; once one line could not be written, no more are.</summary>
    /// <param name="path">The path, as git names it.</param>
    /// <param name="digest">The SHA-256 of what the main tree now holds there; null where it removed the file.</param>
    public void Wrote(string path, string? digest)
    {
        if (_failed)
        {
            return;
        }

        try
        {
            Log().Write(FlowFoldWrite.LineOf(new FlowFoldWrite(path, digest)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _failed = true;
        }
    }

    /// <summary>
    /// Puts on the disk that the fold now records what both trees hold as shared, before it does: from here on nothing the
    /// agent holds is told again of this fold, nor of one before it.
    /// </summary>
    /// <exception cref="IOException">It could not be put there: nothing is to be recorded as shared.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not write there.</exception>
    public void Sharing() => Log().Append(FlowFoldWrite.LineOf(new FlowFoldWrite(null, null, Shared: true)));

    private DssHarness.Core.Agents.AppendLog Log() => _log ??= store.OpenFoldWrites(layout, id);

    /// <inheritdoc/>
    public void Dispose() => _log?.Dispose();
}
