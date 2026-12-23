using System.Collections.Immutable;
using System.Text.Json.Nodes;
using DssHarness.Core.Repository;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// The files one issue the recovery is fixing holds, and which of them a work item owns - the one owner of both.
/// From the moment a triage sends an issue to fix until the recovery's visit for it ends, the
/// issue holds the files its triage's <c>where</c> names - each entry that is a path from the repository's root, never
/// the command an issue may be in instead - and, once a check of that visit has read the remedy items its diagnosis gives,
/// every path those items own. An issue joined to one still being triaged holds no file yet - the issue it joined holds
/// none before its triage sends it to fix - and is held under that triage. A work item that owns any of the files, or
/// that names the issue among those whose fix it needs (<c>needs</c>), and has not begun starts once that visit has ended
/// - one that needs an issue joined to another still being triaged once that triage has ended, and then the visit of the
/// fix it goes with; and where that triage ended without a fix, so the joined issue is triaged again on its own, once
/// that new triage has ended - held under it by the id the item named, holding no file - and then the visit of the fix it
/// sends or goes with, whose hold the item's named id meets too (<see cref="NeededAlsoBy"/>) - so it builds on the tree
/// the fix leaves and never writes the fix's lines beside it; every other goes on at once. Every path is read from the
/// repository's root, as the
/// plan's check reads an item's (<see cref="GlobPattern.FromRoot"/>): a root-level file a fix holds meets the item that
/// owns that file, and no other. The engine says which issues are being fixed and when an item has begun; this says
/// what each holds and what an item meets.
/// </summary>
public sealed class FlowIssueHold
{
    /// <summary>
    /// How a path an issue holds and a path an item owns are compared: with case folded, whatever the tree's own rule. A
    /// hold wider than the tree's case rule only keeps an item waiting for the fix; one narrower would let it build the
    /// fix's lines beside it on a file system that folds case.
    /// </summary>
    private const StringComparison Comparison = StringComparison.OrdinalIgnoreCase;

    private readonly IReadOnlyList<(string Text, GlobPattern Pattern)> _held;
    private readonly Func<string, bool> _directories;

    /// <summary>No other id: what a hold is also met by before any join is followed to its triage.</summary>
    private static readonly ImmutableSortedSet<string> NoOtherIds = ImmutableSortedSet.Create<string>(StringComparer.Ordinal);

    private FlowIssueHold(string issue, string title, string fixer, IReadOnlyList<(string Text, GlobPattern Pattern)> held, Func<string, bool> directories, ImmutableSortedSet<string> also)
    {
        Issue = issue;
        Title = title;
        Fixer = fixer;
        _held = held;
        _directories = directories;
        Also = also;
    }

    /// <summary>
    /// The issue's id, as <c>{run.preExisting}</c> words it - its triage's whole spelling, never the id the run's records name
    /// that instance by - which a work item that needs its fix names: for
    /// a join triaged again on its own while that triage decides, the join's, which an item checked before names.
    /// </summary>
    public string Issue { get; }

    /// <summary>
    /// The other ids a work item that needs this fix may name it by, in ordinal order: each a join's whose issue ended
    /// without a fix and is held now by this hold's triage, which triaged it again on its own (<see cref="NeededAlsoBy"/>)
    /// - an item checked before names the join's. None for every other hold. A set that is added to and taken from one id
    /// at a time, each in steps of the logarithm of its size, and shared by every hold made over it.
    /// </summary>
    public ImmutableSortedSet<string> Also { get; }

    /// <summary>No other id, in the order <see cref="Also"/> keeps them: the set every set of other ids is made from.</summary>
    public static ImmutableSortedSet<string> NoAlso => NoOtherIds;

    /// <summary>The issue's title, as its triage gave it: what a step held for it says it waits for.</summary>
    public string Title { get; }

    /// <summary>
    /// The id of what fixes it: the recovery's visit at work on it, the triage that sent it while that visit waits to be
    /// made, or - for an issue joined to one still being triaged, or triaged again on its own while that is - that triage.
    /// </summary>
    public string Fixer { get; }

    /// <summary>Every path it holds, as written: each path of its triage's <c>where</c>, then each pattern a remedy item of its visit owns.</summary>
    public IReadOnlyList<string> Paths => [.. _held.Select(held => held.Text)];

    /// <summary>
    /// What an issue being fixed holds: each entry of <paramref name="where"/> that is a path (<see cref="IsPath"/>), and
    /// each pattern every item of <paramref name="remedies"/> owns, as the item writes it - each once, in that order, each
    /// read from the repository's root. A pattern a remedy item owns that does not read as one holds nothing, as the plan's
    /// own check refuses it.
    /// </summary>
    /// <param name="issue">The issue's id, as <c>{run.preExisting}</c> words it (<see cref="Issue"/>).</param>
    /// <param name="title">The issue's title.</param>
    /// <param name="fixer">The id of what fixes it.</param>
    /// <param name="where">The triage's <c>where</c>: a list of texts, or one text; anything else names nothing - null for an issue joined to one still being triaged, which holds no file yet.</param>
    /// <param name="remedies">The remedy items the checks of its visit read; none before its diagnosis is checked.</param>
    /// <param name="directories">
    /// Whether a path from the repository's root names a directory of the run's start tree, where the question is whether
    /// two entries meet (<see cref="TreeDirectories.Meeting"/>): a path this holds, and one an item owns, holds what is
    /// beneath it only where it does.
    /// </param>
    public static FlowIssueHold Of(string issue, string title, string fixer, JsonNode? where, IEnumerable<JsonNode?> remedies, Func<string, bool> directories)
    {
        ArgumentNullException.ThrowIfNull(remedies);
        ArgumentNullException.ThrowIfNull(directories);

        var held = new List<(string Text, GlobPattern Pattern)>();
        IEnumerable<string?> entries = where switch
        {
            JsonArray list => list.Select(Text),
            JsonValue => [Text(where)],
            _ => [],
        };

        foreach (var entry in entries.OfType<string>().Where(IsPath))
        {
            // Spelled as the hold says it, from the root, a trailing separator kept where it says the path names a directory.
            var path = PathPatterns.Normalize(entry) + (entry.EndsWith('/') || entry.EndsWith('\\') ? "/" : string.Empty);
            held.Add((path, GlobPattern.PathFromRoot(path, directories)));
        }

        held.AddRange(remedies.SelectMany(remedy => OwnedOf(remedy, directories)));

        return new FlowIssueHold(issue, title, fixer, [.. held.DistinctBy(entry => entry.Text, StringComparer.Ordinal)], directories, NoOtherIds);
    }

    /// <summary>
    /// Whether <paramref name="entry"/>, one entry of a triage's <c>where</c>, is a path from the repository's root rather
    /// than the command the issue is in: a path relative to the tree (<see cref="OrchestrationRules.RelativePathProblem"/>),
    /// holding no wildcard and no whitespace - a command carries its arguments after a space, and a pattern names no one
    /// file. Only a path holds a file.
    /// </summary>
    /// <param name="entry">The entry, as the triage wrote it.</param>
    public static bool IsPath(string entry)
    {
        ArgumentNullException.ThrowIfNull(entry);

        return entry.Length > 0
            && !entry.Any(char.IsWhiteSpace)
            && !GlobPattern.IsPattern(entry)
            && OrchestrationRules.RelativePathProblem(entry.TrimEnd('/', '\\'), "the path") is null;
    }

    /// <summary>
    /// The paths this holds that the work item <paramref name="item"/> owns - each held path some entry of its
    /// <c>ownedPaths</c> meets (<see cref="GlobPattern.Overlaps"/>), both read from the root - in the order this holds
    /// them; empty where it owns none of them, and the item starts at once. Found for every held path at once, the item's
    /// paths weighed against them by the one owner of which patterns meet (<see cref="GlobMeetings"/>), never path by path.
    /// </summary>
    /// <param name="item">The work item, as its instance of the work-item group holds it.</param>
    public IReadOnlyList<string> Meeting(JsonNode? item)
    {
        IReadOnlyList<GlobPattern> owned = [.. OwnedOf(item, _directories).Select(entry => entry.Pattern)];
        var met = GlobMeetings.FirstOf([owned, .. _held.Select(held => (IReadOnlyList<GlobPattern>)[held.Pattern])], Comparison, against: 0);

        return [.. _held.Where((_, at) => met.ContainsKey((0, at + 1))).Select(held => held.Text)];
    }

    /// <summary>
    /// Whether the work item <paramref name="item"/> names this issue among those whose fix it needs
    /// (<see cref="FlowWorkItems.NeedsOf"/>), by its id or by one it is also named by (<see cref="Also"/>): it builds on
    /// what the fix makes, whatever files it owns, so it starts once the fix has ended.
    /// </summary>
    /// <param name="item">The work item, as its instance of the work-item group holds it.</param>
    public bool NeededBy(JsonNode? item)
        => FlowWorkItems.NeedsOf(item).Any(named => string.Equals(named, Issue, StringComparison.Ordinal) || Also.Contains(named));

    /// <summary>
    /// Whether, and how, this hold meets the work item <paramref name="item"/>: the paths it holds that the item owns
    /// (<see cref="Meeting"/>), and whether the item names it among the issues whose fix it needs (<see cref="NeededBy"/>) -
    /// the one answer of whether an item waits for this fix (<see cref="FlowIssueMeeting.Any"/>), and of what its record
    /// says it waits for.
    /// </summary>
    /// <param name="item">The work item, as its instance of the work-item group holds it.</param>
    public FlowIssueMeeting Meets(JsonNode? item) => new(Meeting(item), NeededBy(item));

    /// <summary>
    /// Whether this hold says just what <paramref name="other"/> says: the same issue, title and fixer, the same paths in the
    /// same order, and the same other ids - so a hold made again that says nothing new asks no item again.
    /// </summary>
    /// <param name="other">Another hold.</param>
    public bool SameAs(FlowIssueHold other)
    {
        ArgumentNullException.ThrowIfNull(other);

        return string.Equals(Issue, other.Issue, StringComparison.Ordinal)
            && string.Equals(Title, other.Title, StringComparison.Ordinal)
            && string.Equals(Fixer, other.Fixer, StringComparison.Ordinal)
            && _held.Select(held => held.Text).SequenceEqual(other._held.Select(held => held.Text), StringComparer.Ordinal)
            && (ReferenceEquals(Also, other.Also) || Also.SetEquals(other.Also));
    }

    /// <summary>
    /// This hold, also met by a work item that names any of <paramref name="issues"/> among those whose fix it needs
    /// (<see cref="NeededBy"/>), in the place of the ids it was also met by: each a join's id, whose issue ended without a
    /// fix and which this hold's triage now holds, having triaged it again on its own - an item checked before names the
    /// join's - so one fix keeps one hold. The set is taken as it is, never copied: the engine adds a join's id to it and
    /// takes one from it as that join is followed to the triage or leaves it, and hands the hold the set it holds then, so
    /// a group of joins that changes by one costs that one, never the group again.
    /// </summary>
    /// <param name="issues">The other ids, as <c>{run.preExisting}</c> worded them, compared ordinally (<see cref="NoAlso"/>).</param>
    public FlowIssueHold NeededAlsoBy(ImmutableSortedSet<string> issues)
    {
        ArgumentNullException.ThrowIfNull(issues);

        if (issues.KeyComparer != StringComparer.Ordinal)
        {
            throw new ArgumentException("The other ids are compared ordinally.", nameof(issues));
        }

        return ReferenceEquals(issues, Also) ? this : new FlowIssueHold(Issue, Title, Fixer, _held, _directories, issues);
    }

    /// <summary>The names every path this holds begins with, one list for each path (<see cref="GlobPattern.Literal"/>): where an index finds the work items it may meet.</summary>
    internal IEnumerable<IReadOnlyList<string>> Places => _held.Select(held => held.Pattern.Literal);

    /// <summary>The names every path <paramref name="item"/>'s <c>ownedPaths</c> name begins with, one list for each entry that reads (<see cref="GlobPattern.Literal"/>): where an index finds the holds it may meet.</summary>
    /// <param name="item">The work item.</param>
    /// <param name="directories">Whether a path from the root names a directory of the run's start tree.</param>
    internal static IEnumerable<IReadOnlyList<string>> PlacesOwnedBy(JsonNode? item, Func<string, bool> directories)
        => OwnedOf(item, directories).Select(owned => owned.Pattern.Literal);

    /// <summary>Each entry <paramref name="item"/>'s <c>ownedPaths</c> names, as written, read from the root as the plan's check reads it; one that does not read is left out.</summary>
    private static IEnumerable<(string Text, GlobPattern Pattern)> OwnedOf(JsonNode? item, Func<string, bool> directories)
        => ((item as JsonObject)?["ownedPaths"] as JsonArray ?? [])
            .Select(Text)
            .OfType<string>()
            .Where(pattern => GlobPattern.Problem(pattern) is null)
            .Select(pattern => (pattern, GlobPattern.FromRoot(pattern, directories)));

    /// <summary>A value as text; null where it is none, or not text.</summary>
    private static string? Text(JsonNode? node)
        => node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;
}

/// <summary>How a hold of an issue being fixed meets one work item (<see cref="FlowIssueHold.Meets"/>).</summary>
/// <param name="Paths">The paths the hold holds that the item owns, in the order the hold holds them.</param>
/// <param name="Needed">Whether the item names the issue among those whose fix it needs.</param>
public readonly record struct FlowIssueMeeting(IReadOnlyList<string> Paths, bool Needed)
{
    /// <summary>Whether the hold meets the item at all, so it waits for the fix: it owns a path the hold holds, or needs the fix.</summary>
    public bool Any => Needed || Paths.Count > 0;
}
