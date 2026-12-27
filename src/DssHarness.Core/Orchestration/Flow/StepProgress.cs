using System.Text.Json.Nodes;
using DssHarness.Core.Agents;
using DssHarness.Core.Agents.Runtime;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Json;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// What the newest conversation of a step's attempt came to that none before it had: the one owner of the measure a
/// context's limit answered <c>while: progress</c> goes on by. It is measured by the harness of what it did itself, one pass
/// over the attempt's events - the tree it left, held to every tree the attempt's conversations began on, and the lines of files and the symbols its agent was given - never read
/// of the agent's own word: what it keeps as done or decided (<see cref="AgentStanding"/>) is none. One that came to neither
/// is going round.
/// </summary>
public static class StepProgress
{
    /// <summary>The one word <c>while</c> takes.</summary>
    public const string Word = "progress";

    /// <summary>What a tree that changed is said by.</summary>
    public const string TreeChanged = "its tree changed";

    /// <summary>
    /// What the newest conversation came to, a phrase each; none where it made no progress.
    /// </summary>
    /// <param name="attempt">The attempt's events, each of its runs with its own start (<see cref="AgentAttempt.Of"/>).</param>
    /// <param name="tree">The tree as it stands now (<see cref="MarkOf"/>); null for a step that writes in none.</param>
    public static IReadOnlyList<string> Of(IEnumerable<AgentEvent> attempt, string? tree)
    {
        ArgumentNullException.ThrowIfNull(attempt);

        // The trees the attempt's conversations began on, the newest one's among them, and what they read, as they read it: how
        // much of it the newest was the first to.
        var trees = new HashSet<string>(StringComparer.Ordinal);
        var read = new PlacesRead();
        string? began = null;
        string? runBegan = null;
        var newlyRead = 0;
        var first = true;

        foreach (var call in AgentStreamCalls.Of(attempt.Select(Seen)))
        {
            newlyRead += read.First(call);
        }

        var came = new List<string>();

        // A tree written, taken back and written again is one a conversation before began on: it is going round.
        if (began is not null && tree is not null && !trees.Contains(tree))
        {
            came.Add(TreeChanged);
        }

        if (newlyRead > 0)
        {
            came.Add($"it read {Output.ReportText.Counted(newlyRead, "place")} of the code no conversation before it had");
        }

        return came;

        // Each event passed on as it is read, a conversation's beginning taken as it passes: what the one before it did is
        // then no longer new.
        AgentEvent Seen(AgentEvent @event)
        {
            Work.Step();

            switch (@event)
            {
                case RunStarted run:
                    runBegan = run.Tree;

                    if (first)
                    {
                        Begins();
                        first = false;
                    }

                    break;

                case Compacted:
                    Begins();
                    newlyRead = 0;
                    break;
            }

            return @event;
        }

        void Begins()
        {
            began = runBegan;

            if (began is not null)
            {
                _ = trees.Add(began);
            }
        }
    }

    /// <summary>
    /// The places of the code an attempt read so far: the lines of each file, told of the numbers its answers led them with,
    /// whichever page or range gave them, and each symbol's body, a page of it at a time - so an agent that reads on in one
    /// long file reads new places, and one that reads its lines again in other ranges reads none.
    /// </summary>
    private sealed class PlacesRead
    {
        private readonly HashSet<string> _named = new(StringComparer.Ordinal);
        private readonly Dictionary<string, SortedSet<(long First, long Last)>> _lines = new(StringComparer.Ordinal);

        /// <summary>How many places <paramref name="call"/>, one that went through, was the first to read.</summary>
        public int First(AgentStreamCall call)
        {
            if (call.Tool == AgentTools.ViewFile)
            {
                return Text(call.Input["path"]) is { } path && FirstOf(PathContainment.Forward(path), call) ? 1 : 0;
            }

            return call.Tool == AgentGraphSupport.ToolName && Text(call.Input["op"]) is { } op && CodebaseGraphTool.OpOf(op) == GraphOp.Body
                ? (call.Input["symbols"] as JsonArray ?? []).Select(Text).OfType<string>().Count(symbol => _named.Add($"symbol {symbol} {Asked(call, "page") ?? "1"}"))
                : 0;
        }

        /// <summary>Whether a view of the file at <paramref name="path"/> gave a line none before it had: one that gave no line whole - a directory, a page inside one wide line - by what it asked.</summary>
        private bool FirstOf(string path, AgentStreamCall view)
        {
            var asked = $"file {path} {Asked(view, "page")} {Asked(view, "start_line")}";

            if (Pages.TextPages.LinesOf(view.Result) is not { } given)
            {
                return _named.Add(asked);
            }

            if (!_lines.TryGetValue(path, out var held))
            {
                _lines[path] = held = [];
            }

            return Added(held, given) || (given.First == given.Last && Asked(view, "page") is not null && _named.Add(asked));
        }

        /// <summary>Adds the lines <paramref name="given"/>, numbered from 1, to the ranges <paramref name="held"/>, no two of which meet or follow on, in order; whether any was not among them.</summary>
        private static bool Added(SortedSet<(long First, long Last)> held, (long First, long Last) given)
        {
            var (from, to) = given;

            while (held.GetViewBetween((0, 0), (Math.Min(to, long.MaxValue - 1) + 1, long.MaxValue)).Max is { First: > 0 } last && last.Last >= from - 1)
            {
                if (last.First <= from && last.Last >= to)
                {
                    return false;
                }

                _ = held.Remove(last);
                (from, to) = (Math.Min(from, last.First), Math.Max(to, last.Last));
            }

            return held.Add((from, to));
        }

        private static string? Asked(AgentStreamCall call, string member) => (call.Input[member] as JsonValue)?.ToText();

        private static string? Text(JsonNode? node) => node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;
    }

    /// <summary>
    /// One mark of what <paramref name="paths"/> of the tree at <paramref name="worktree"/> hold, the same wherever they hold
    /// the same: read of those paths alone, which are what the step's agent changed, so it costs what the work is large and
    /// never what the repository is.
    /// </summary>
    /// <param name="fileSystem">Looks at each path and reads it.</param>
    /// <param name="worktree">The tree.</param>
    /// <param name="paths">The paths the agent changed, relative to it, in one order.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    public static async Task<string> MarkOf(IFileSystem fileSystem, string worktree, IReadOnlyList<string> paths, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentNullException.ThrowIfNull(worktree);
        ArgumentNullException.ThrowIfNull(paths);

        var held = new List<string>(paths.Count);

        foreach (var path in paths)
        {
            Work.Step();
            held.Add($"{await FileContentHash.OfFileAsync(fileSystem, Path.Combine(worktree, path), cancellationToken).ConfigureAwait(false) ?? "-"} {path}");
        }

        return FileContentHash.OfText(string.Join('\n', held));
    }
}
