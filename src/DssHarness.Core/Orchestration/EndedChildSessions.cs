using System.Text.Json.Nodes;
using DssHarness.Core.Application;
using DssHarness.Core.Output;
using DssHarness.Core.Processes;

namespace DssHarness.Core.Orchestration;

/// <summary>
/// The sessions and groups one operation's sweeps ended (<see cref="ChildSessions.SweepAsync(OrchestratorLayout, string)"/>,
/// and a side-task's, <see cref="ChildSessions.SweepAsync(Agents.SideTasks.SideTaskLayout, string)"/>), and the one writer
/// of what its documents say of them: <c>ended</c>, written into every document the operation answers with - its own, and
/// the stopped form of it where it stopped or threw after a sweep - by its session, so no command over an orchestrator or
/// a side-task, one added later included, answers without it. Beside them, the records those sweeps removed, which no
/// document names: what a refusal over a record a sweep kept says was changed first (<see cref="ChildSweep.Refusal"/>).
/// </summary>
/// <remarks>
/// One per operation, as every service of an operation is. Where a sweep ended nothing, no document has <c>ended</c>, and
/// each is exactly what it always was.
/// </remarks>
public sealed class EndedChildSessions : IDocumentFacts
{
    /// <summary>The member each document names the sessions and groups with.</summary>
    public const string Member = "ended";

    private readonly Lock _gate = new();

    private readonly List<EndedChildSession> _ended = [];

    private readonly List<string> _removed = [];

    /// <summary>Each session or group ended so far, in the order it was ended.</summary>
    public IReadOnlyList<EndedChildSession> All
    {
        get
        {
            lock (_gate)
            {
                return [.. _ended];
            }
        }
    }

    /// <summary>Each record removed so far - of a session or a group ended, or of one holding nothing any more - in the order it was removed.</summary>
    public IReadOnlyList<string> Removed
    {
        get
        {
            lock (_gate)
            {
                return [.. _removed];
            }
        }
    }

    /// <inheritdoc/>
    public bool HasAny
    {
        get
        {
            lock (_gate)
            {
                return _ended.Count > 0;
            }
        }
    }

    /// <inheritdoc/>
    /// <remarks>
    /// One object per session or process group: its <c>orchestrator</c>, its <c>agent</c> (null for a step no agent owns),
    /// its <c>step</c> - or, for one a side-task's leg tools left, its <c>sideTask</c> in place of those three - its
    /// <c>session</c> (the leader's id, a group's as a session's), whether it was a <c>group</c> - of what a machine step's
    /// legs start - its <c>program</c>, the <c>owner</c> that had gone, and what of it was <c>unreached</c> (null where
    /// everything in it was).
    /// </remarks>
    public void WriteInto(JsonObject document)
    {
        ArgumentNullException.ThrowIfNull(document);

        var list = new JsonArray();

        foreach (var session in All)
        {
            var entry = session.SideTask is { } task
                ? new JsonObject { ["sideTask"] = task }
                : new JsonObject { ["orchestrator"] = session.Orchestrator, ["agent"] = session.Agent, ["step"] = session.Step };

            entry["session"] = session.Session;
            entry["group"] = session.Group;
            entry["program"] = session.Program;
            entry["owner"] = session.Owner;
            entry["unreached"] = session.Unreached;
            list.Add(entry);
        }

        document[Member] = list;
    }

    /// <summary>What <paramref name="ended"/> holds, counted by kind - the sessions, then the process groups - as one line names them.</summary>
    /// <param name="ended">What a sweep ended.</param>
    public static string Counted(IReadOnlyList<EndedChildSession> ended)
    {
        ArgumentNullException.ThrowIfNull(ended);

        return Names.Line(
            [
            .. new[] { false, true }
                .Select(group => (Group: group, Count: ended.Count(session => session.Group == group)))
                .Where(kind => kind.Count > 0)
                .Select(kind => ReportText.Counted(kind.Count, LeftSessions.Noun(kind.Group))),
            ],
            $"--json {Member}");
    }

    /// <summary>Keeps a session or a group a sweep of this operation ended.</summary>
    /// <param name="session">The session or the group.</param>
    internal void Add(EndedChildSession session)
    {
        ArgumentNullException.ThrowIfNull(session);

        lock (_gate)
        {
            _ended.Add(session);
        }
    }

    /// <summary>Keeps a record a sweep of this operation removed.</summary>
    /// <param name="file">The record's path.</param>
    internal void Removing(string file)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(file);

        lock (_gate)
        {
            _removed.Add(file);
        }
    }
}
