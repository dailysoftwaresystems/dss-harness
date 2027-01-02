using System.Globalization;
using System.Text.Json.Nodes;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Json;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Repository;
using DssHarness.Core.Worktrees;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// The machine's check of a plan's work items before an agent is started on any of them, as a
/// <c>validate-plan</c> step runs it: at least one, and as many as the work needs - no count of items is refused, for each is
/// sized to one builder's cycle and a round runs them in waves of the run's open agents (<c>maxOpenAgents</c>); each of
/// the shape a work item has;
/// every name valid and used once - in the list, and across the run where the list opens a round, for a work item is
/// known by its name alone; no path owned by two items; each item's forbidden paths kept by its own owned
/// paths - each entry read from the repository's root, as the item's agent's writes and its fold's within read it
/// (<see cref="GlobPattern.FromRoot"/>), whether it names a directory asked of the run's start tree as they ask it
/// (<see cref="TreeDirectories"/>), so two entries meet only where some path the tree can hold is matched by both; no
/// entry an item owns with no trailing separator that names a directory of the main tree the start tree does not hold -
/// one an earlier round made - for every write beneath it would be refused; the path budget of the worktree each would get, with the copies and workers its legs keep inside it and the
/// deepest file it owns; and the lists that hold an item to what the repository has - every path it reuses or replaces
/// there in the main tree, something under one of the three, and a reason and a search for everything it creates. Each
/// item also carries its classes - the decisions it changes, each with its one home, its sites, its searches and its
/// universe - or says in <c>noClass</c> why it decides nothing, and the classes are held to what the tree and the
/// item's own paths say of them, and each universe to the two ways an axis is answered (P-C1 to P-C8); and each names the tests its change affects, the units it is tested on
/// alone, or says in <c>noTests</c> why it affects none, and names in <c>newTests</c> those of them it has still to
/// write (P-C9). The rules that read the main tree as it now is - an
/// owned entry naming one of its directories, a path reused or replaced, a class's home and sites being there - hold
/// every item still to be built: an item an opened round of the run holds that nothing is to build again - no piece of a
/// plan update places it, and no owed one does it again - was checked when its round opened, against the tree of that
/// moment, and what a fold has made of the tree since is no breach of it; a removed piece's item builds nothing; and an
/// item of a round that has not opened, whose check has just found it wanting, is held as it is
/// (<see cref="CheckedBefore"/>). Each breach is a problem of the plan, worded once here; none is a failure.
/// </summary>
/// <param name="fileSystem">Reads the main tree for the paths the items reuse and replace, and the directories it holds.</param>
/// <param name="pathBudget">Reckons the paths of the worktree each item would get.</param>
/// <param name="platform">This machine: its operating system, and how the tree's names compare.</param>
/// <param name="gitClient">Lists the repository's trees here, whose builds say how long a path a build makes.</param>
/// <param name="output">Told where they could not all be listed.</param>
public sealed class PlanValidator(IFileSystem fileSystem, IPathBudget pathBudget, IHostPlatform platform, IGitClient gitClient, IHarnessOutput output)
{
    /// <summary>The lists every work item has, beside its name and the paths it owns and must not touch.</summary>
    private static readonly string[] Lists = ["reuses", "creates", "replaces"];

    /// <summary>What a plan with no work item is: a problem, never a round that ends at once.</summary>
    public const string NoItems = "the plan holds no work item: it would build nothing";

    /// <summary>Checks <paramref name="items"/>, a plan's work items, as the run <paramref name="run"/> of <paramref name="definition"/> would build them.</summary>
    /// <param name="items">The work items, as the plan gives them.</param>
    /// <param name="context">The repository and its configuration.</param>
    /// <param name="run">The run's name, which names its agents' worktrees' directory.</param>
    /// <param name="definition">The workflow, whose leg steps say which copies a worktree keeps.</param>
    /// <param name="startTree">
    /// The directories of the run's start tree (<see cref="FlowRunPlace.Directories"/>), which every entry is read against:
    /// for whether two entries meet, a path the tree could not answer for counts as a directory; for what an item owns, as
    /// none.
    /// </param>
    /// <param name="reserves">How long a path each variant's build makes below its build directory (<see cref="ReservesAsync"/>).</param>
    /// <param name="noItems">Whether a list of no work item is a problem: one that carries only what updates placed is not.</param>
    /// <param name="carried">
    /// The names of the work items earlier rounds of the run carry, which no item of the list may take: a work item is
    /// known by its name across the run - its record of affected tests, its plan updates and its account are kept under
    /// it - so a later item under an earlier one's name would stand in that item's place. None where the list opens no
    /// round, the run has none before it, or the round builds none of the list's own items: one added to a work-item
    /// group with no loop around it carries the owed work alone, its own items built by the round before.
    /// </param>
    /// <param name="checkedBefore">
    /// The names of the items the rules that read the main tree as it now is pass over (<see cref="CheckedBefore"/>;
    /// <see cref="DirectoryProblems"/>, and the paths <see cref="ListProblems"/> and <see cref="ClassesProblems"/> look
    /// for there): each an opened round holds that nothing is to build again - it was checked when its round opened,
    /// against the main tree of that moment, and a fold since that made a directory of its bare entry or took away a path
    /// it reused is no breach of it - and each a removed piece takes back, which builds nothing. An item of a round that
    /// has not opened is never among them. None where the check holds every item to the tree: a plan's first check, and
    /// every check that opens no round and is handed no plan update - a recovery's.
    /// </param>
    /// <returns>Every problem of the plan, in the order of its items; none where it passes.</returns>
    public IReadOnlyList<string> Check(IReadOnlyList<JsonNode?> items, HarnessContext context, string run, WorkflowDefinition definition, TreeDirectories startTree, PathReserves reserves, bool noItems = true, FlowNames? carried = null, FlowNames? checkedBefore = null)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentException.ThrowIfNullOrWhiteSpace(run);
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(startTree);

        if (items.Count == 0)
        {
            return noItems ? [NoItems] : [];
        }

        var problems = new List<string>();
        var read = new List<Item>();

        foreach (var (node, at) in items.Select((node, at) => (node, at)))
        {
            if (ItemOf(node, at, startTree, problems) is { } item)
            {
                read.Add(item);
            }
        }

        var comparison = platform.PathComparison;

        foreach (var named in read.GroupBy(item => item.Name, StringComparer.Ordinal).Where(group => group.Count() > 1))
        {
            problems.Add($"{named.Count().ToString(CultureInfo.InvariantCulture)} work items are named '{named.Key}', and a work item is known by its name: name each once");
        }

        foreach (var name in read.Select(item => item.Name).Distinct(StringComparer.Ordinal).Where(name => carried?.Holds(name) == true))
        {
            problems.Add(ReusedProblem(name));
        }

        // No file is written by two items: each pair is said once, by the patterns found to meet - a pair that meets
        // whatever the start tree holds first, and only where none does, one that meets because the start tree could not
        // be read and every path was taken for a directory, saying so - found for every item at once (GlobMeetings).
        var meetings = Meetings(read, startTree, comparison);

        foreach (var (item, at) in read.Select((item, at) => (item, at)))
        {
            foreach (var (other, mine, theirs, unread) in meetings[at])
            {
                problems.Add($"work items '{item.Name}' and '{other}' both own what '{mine}' and '{theirs}' match: no file is written by two items, so give it to one{unread}");
            }

            if (Meetings(startTree, [item.Writes, item.Kept], [item.Owned, item.Forbidden], comparison, against: 0).TryGetValue((0, 1), out var met) && met is var (owned, forbidden, kept))
            {
                problems.Add($"work item '{item.Name}' owns '{owned}' and must not touch '{forbidden}', which match the same paths: an item's forbidden paths are kept by the paths it owns{kept}");
            }

            // What the main tree holds now is asked of every item but one an opened round holds that nothing builds again, and one taken back.
            var asNow = checkedBefore?.Holds(item.Name) != true;

            if (asNow)
            {
                DirectoryProblems(item, context.Layout.MainCheckoutRoot, problems);
            }

            var deepest = item.Owned.Select(pattern => Literal(pattern.Text).Length).DefaultIfEmpty(0).Max();

            if (FlowRunPaths.TooLongAtStart(pathBudget, context, run, definition, platform.PlatformKey, reserves, deepest) is { } tooLong)
            {
                problems.Add($"work item '{item.Name}' would work in paths too long for this machine - {tooLong.What}, and the deepest file it owns: {tooLong.Why}");
            }

            ListProblems(item, asNow ? context.Layout.MainCheckoutRoot : null, problems);
            ClassesProblems(item, asNow ? context.Layout.MainCheckoutRoot : null, comparison, problems);
        }

        ClassIdProblems(read, problems);
        HomeProblems(read, comparison, problems);

        return problems;
    }

    /// <summary>What <see cref="Check"/> counts each variant's build to make: read once for a check of any number of items, and not at all where this machine holds no path to a limit.</summary>
    /// <param name="context">The repository and its configuration.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    public Task<PathReserves> ReservesAsync(HarnessContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        return pathBudget.Bounds(context.Config.Worktrees.PathLimit) ? PathReserves.ReadAsync(context, gitClient, fileSystem, platform, line => output.Warn("validate-plan", line), cancellationToken) : Task.FromResult(PathReserves.None);
    }

    /// <summary>What says a work item a round opens with takes the name <paramref name="name"/>, which an earlier round's item carries.</summary>
    private static string ReusedProblem(string name)
        => $"work item '{name}' is named as a work item an earlier round of the run carries, and a work item is known by its name across the run - its tests and its updates are kept under it: a further item is named for what it settles, and one that does that item again is a changed piece of it";

    /// <summary>
    /// Checks the pieces of a plan update, as the plan's scope concluded them, with the items the plan holds: each
    /// piece of the shape the engine takes - by the one rule of a piece's shape the engine reads it by
    /// (<see cref="FlowUpdatePiece.Read"/>), its first breach said; an <c>added</c> or a <c>changed</c> piece's item
    /// an item of the list, by name and member for member; a <c>removed</c> piece's of a work item's shape; no two
    /// pieces naming one work item; a <c>changed</c> or a <c>removed</c> piece naming a work item the plan had before
    /// the update, and an <c>added</c> one naming none a round of the run carries; and the items the update places
    /// checked with those of the round it joins, as one list - where the run has one; among themselves where it does not.
    /// </summary>
    /// <param name="pieces">The pieces, as the plan's scope yielded them.</param>
    /// <param name="items">The plan's items, as its <c>items</c> yielded them.</param>
    /// <param name="round">
    /// The items of the round the pieces would join, every one it holds: the list the check that opens that round was
    /// opening it with, where that check raised the update - the round has not opened, and no instance carries them yet -
    /// else the round the run reached; null where the run has neither.
    /// </param>
    /// <param name="known">The names of the work items the plan had before the update, those of the round the pieces join among them.</param>
    /// <param name="context">The repository and its configuration.</param>
    /// <param name="run">The run's name.</param>
    /// <param name="definition">The workflow.</param>
    /// <param name="startTree">The directories of the run's start tree, which every entry is read against (<see cref="Check"/>).</param>
    /// <param name="carried">
    /// The names every instance of the work-item group carries, over every round: an added piece under one of them would
    /// make a second work item of a name the run knows one by - the one it would replace is done again by a changed piece.
    /// </param>
    /// <param name="reserves">How long a path each variant's build makes below its build directory (<see cref="ReservesAsync"/>).</param>
    /// <param name="joined">
    /// The list the round opens with once the update is placed, as it was checked: the round's items less those a
    /// changed or a removed piece names, then each piece's item - or the pieces' items alone where the run has no round -
    /// save a removed piece's whose work item no instance carries (none of <paramref name="carried"/>): it builds
    /// nothing and is undone by nothing, so it is no item the round opens with.
    /// </param>
    /// <param name="opened">
    /// The names of the work items opened rounds hold that nothing owed is to build again, which the rules that read the
    /// main tree as it now is pass over where no piece places them (<see cref="CheckedBefore"/>) - never read of
    /// <paramref name="round"/>, which may be a round that has not opened.
    /// </param>
    /// <param name="unopened">
    /// Where <paramref name="round"/> is a round that has not opened - the list the check that opens it was opening it
    /// with, which raised the update - the names an earlier round carries that the list it opens with may not take, as
    /// that check holds them: none where the round carries the owed work alone, those the work owed it does not bear
    /// otherwise. Every item of the joined list but a piece's is held to them; null where the round has opened, or there
    /// is none.
    /// </param>
    /// <returns>Every problem of the pieces, in their order; none where they pass.</returns>
    public IReadOnlyList<string> CheckPieces(
        IReadOnlyList<JsonNode?> pieces,
        IReadOnlyList<JsonNode?> items,
        IReadOnlyList<JsonNode?>? round,
        FlowNames known,
        HarnessContext context,
        string run,
        WorkflowDefinition definition,
        TreeDirectories startTree,
        PathReserves reserves,
        out IReadOnlyList<JsonNode?> joined,
        FlowNames? carried = null,
        FlowNames? opened = null,
        FlowNames? unopened = null)
    {
        ArgumentNullException.ThrowIfNull(pieces);
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(known);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(startTree);

        var problems = new List<string>();

        // Each piece read by the one rule of a piece's shape the engine reads it by, its first breach said of it; an item it
        // adds or changes looked for among the list's by the one likeness of values, each found in one look - every read of
        // the list a counted step (Work.Looked), so a look through it for each piece counts as the work it is.
        items = Work.Looked(items);
        var held = new List<FlowUpdatePiece>();
        var listed = new HashSet<JsonNode?>(items, JsonWalk.BySaid);

        foreach (var (node, at) in pieces.Select((node, at) => (node, at)))
        {
            if (FlowUpdatePiece.Read(node, out var wrong) is not { } piece)
            {
                problems.Add($"piece {(at + 1).ToString(CultureInfo.InvariantCulture)} of the plan's scope {wrong}");
                continue;
            }

            if (piece.Kind == FlowUpdatePieceKinds.Told)
            {
                continue;
            }

            var name = piece.ItemName()!;

            if (piece.Kind == FlowUpdatePieceKinds.Removed)
            {
                // The item under the name it had, written for the step that takes it back: of a work item's shape,
                // so the step that takes back owns the paths it may write.
                _ = ItemOf(piece.Item, 0, startTree, problems);
            }
            else if (!listed.Contains(piece.Item))
            {
                problems.Add($"the piece for '{name}' is not an item of the plan's list, by name and member for member: an item the update adds or changes is an item of the updated plan");
            }

            held.Add(piece);
        }

        if (FlowUpdatePiece.NamedTwice(held) is { } twice)
        {
            problems.Add($"the pieces of the plan's scope {twice}");
        }

        foreach (var piece in held.Where(piece => piece.Kind is FlowUpdatePieceKinds.Changed or FlowUpdatePieceKinds.Removed))
        {
            if (!known.Holds(piece.ItemName()!))
            {
                problems.Add($"the piece for '{piece.ItemName()}' is '{piece.Kind}', and no work item the plan had is named so: one an instance of the work-item group carries, or an item of the list this check checked on its visit before");
            }
        }

        foreach (var piece in held.Where(piece => piece.Kind == FlowUpdatePieceKinds.Added && carried?.Holds(piece.ItemName()!) == true))
        {
            problems.Add($"the piece for '{piece.ItemName()}' is 'added', and a work item a round of the run carries is named so, and a work item is known by its name across the run: name the new item for what it settles, or make the piece 'changed' to do that item again");
        }

        // The items the update places, checked with those of the round it joins as one list - its own less the work
        // items a changed or a removed piece names, for their item replaces them - or, where the run has no round,
        // among themselves. A removed piece whose work item no instance carries builds nothing and nothing undoes it -
        // an item of a round not yet opened, or owed to one, is taken out of that round's list - so its item is none
        // of the list's. Each round item's name asked of the pieces' in one counted look (FlowNames.Holds).
        var namedByPieces = FlowNames.Of([.. held.Where(piece => piece.Kind is FlowUpdatePieceKinds.Changed or FlowUpdatePieceKinds.Removed)
            .Select(piece => piece.ItemName()!)]);

        joined = [.. (round ?? [])
            .Where(other => FlowWorkItems.NameOf(other) is not { } named || !namedByPieces.Holds(named))
            .Concat(held.Where(piece => piece.Kind != FlowUpdatePieceKinds.Removed || carried?.Holds(piece.ItemName()!) == true).Select(piece => piece.Item))];

        // The items an opened round holds were checked against the main tree as that round opened, and a removed piece's
        // item builds nothing: the pieces that build are held to it now, and so is every item of a round not yet opened.
        // Such a round's own items take no name an earlier round carries, and a list of none is a problem of it, as the
        // check that opens it holds them: a piece's item is held to the names by the rules of the pieces above.
        var pieceNames = held.Select(piece => piece.ItemName()!).ToHashSet(StringComparer.Ordinal);
        problems.AddRange(Check(
            joined,
            context,
            run,
            definition,
            startTree,
            reserves,
            noItems: unopened is not null,
            carried: unopened?.Without(pieceNames),
            checkedBefore: CheckedBeforeOf(held, opened)));

        return problems;
    }

    /// <summary>
    /// The names of the work items a check passes over where it reads the main tree as it now is (<see cref="Check"/>):
    /// each an opened round of the run holds - one an instance of the work-item group carries, which nothing owed is to
    /// build again (<paramref name="opened"/>, as the engine hands it) - that no <c>added</c> or <c>changed</c> piece of
    /// <paramref name="pieces"/> places, and every <c>removed</c> piece's item, whatever round holds it or none, for an
    /// item taken back builds nothing. Each of the first was checked when its round opened, against the tree of that
    /// moment, and is built as it was then; an item of a round that has not opened - the list the check that opens it was
    /// opening it with, the work an update owes it - is held to the tree as it now is, as every item still to be built is,
    /// and a plan's first check, before any round, passes none over. The one owner of which items a check leaves to the
    /// check that opened their round, which the check of a plan update's pieces, the check of the plan's own list beside
    /// them, and the check that opens a round read alike.
    /// </summary>
    /// <param name="pieces">The pieces of the plan update the check is handed, as its scope yielded them; none where it is handed no update.</param>
    /// <param name="opened">The names of the work items opened rounds hold that nothing owed is to build again, as the engine hands them; null where it hands none.</param>
    public static FlowNames CheckedBefore(IReadOnlyList<JsonNode?> pieces, FlowNames? opened)
    {
        ArgumentNullException.ThrowIfNull(pieces);

        return CheckedBeforeOf(pieces.Select(node => FlowUpdatePiece.Read(node, out _)).OfType<FlowUpdatePiece>(), opened);
    }

    /// <summary>The names of the work items a check handed the update <paramref name="pieces"/>, each read as a piece, passes over (<see cref="CheckedBefore"/>).</summary>
    private static FlowNames CheckedBeforeOf(IEnumerable<FlowUpdatePiece> pieces, FlowNames? opened)
    {
        var read = pieces.ToList();
        var placed = read.Where(piece => piece.Kind is FlowUpdatePieceKinds.Added or FlowUpdatePieceKinds.Changed)
            .Select(piece => piece.ItemName())
            .OfType<string>()
            .ToHashSet(StringComparer.Ordinal);

        return (opened ?? FlowNames.None)
            .Without(placed)
            .And([.. read.Where(piece => piece.Kind == FlowUpdatePieceKinds.Removed).Select(piece => piece.ItemName()).OfType<string>()]);
    }

    /// <summary>
    /// A work item read whole: its name, the paths it owns and must not touch - read for whether they meet another's - the
    /// same read for what may be written beneath them (<paramref name="Writes"/>, <paramref name="Kept"/>), and its three
    /// lists.
    /// </summary>
    /// <param name="Name">The item's name.</param>
    /// <param name="Owned">Its owned paths, read for whether they meet (<see cref="TreeDirectories.Meeting"/>).</param>
    /// <param name="Forbidden">Its forbidden paths, read for whether they meet.</param>
    /// <param name="Writes">Its owned paths, read for what its agent may write and its fold carry (<see cref="TreeDirectories.ForWriting"/>).</param>
    /// <param name="Kept">Its forbidden paths, read for what may be written beneath them, as its owned paths are.</param>
    /// <param name="Node">The item as the plan gives it.</param>
    private sealed record Item(
        string Name,
        IReadOnlyList<(string Text, GlobPattern Pattern)> Owned,
        IReadOnlyList<(string Text, GlobPattern Pattern)> Forbidden,
        IReadOnlyList<(string Text, GlobPattern Pattern)> Writes,
        IReadOnlyList<(string Text, GlobPattern Pattern)> Kept,
        JsonObject Node);

    /// <summary>
    /// The work item <paramref name="node"/> is, where it is of a work item's shape and its paths read from the
    /// repository's root (<see cref="GlobPattern.FromRoot"/>), as its agent's writes and its fold's within read them; each
    /// thing wrong with it is a problem, and an item of the wrong shape is checked no further.
    /// </summary>
    /// <param name="node">The item, as the plan gives it.</param>
    /// <param name="at">Where it stands in its list, from 0.</param>
    /// <param name="startTree">The directories of the run's start tree, which every entry is read against.</param>
    /// <param name="problems">The problems of the plan, its own added to.</param>
    private static Item? ItemOf(JsonNode? node, int at, TreeDirectories startTree, List<string> problems)
    {
        var place = $"work item {(at + 1).ToString(CultureInfo.InvariantCulture)}";

        if (node is not JsonObject item)
        {
            problems.Add($"{place} is of the wrong shape: it is no object, and a work item is one, with its name, the paths it owns and must not touch, and what it reuses, creates and replaces");
            return null;
        }

        if (FlowWorkItems.NameOf(item) is not { } name)
        {
            problems.Add($"{place} is of the wrong shape: it has no name, and a work item is known by its name");
            return null;
        }

        var where = $"work item '{name}'";
        var wrong = new[] { "ownedPaths", "forbiddenPaths" }.Where(member => Texts(item[member]) is null)
            .Concat(Lists.Where(member => item[member] is not JsonArray))
            .ToList();

        if (wrong.Count > 0)
        {
            problems.Add($"{where} is of the wrong shape: {string.Join(", ", wrong)} {(wrong.Count == 1 ? "is" : "are")} not there as {(wrong.Count == 1 ? "a list" : "lists")}, and each is part of what a work item is");
            return null;
        }

        if (OrchestrationRules.NameProblem(name) is not null)
        {
            problems.Add($"{where} is not named in lowercase letters, digits and single hyphens, as a work item is");
        }

        var owned = Patterns(item, "ownedPaths", "owns", where, startTree.Meeting, problems);
        var forbidden = Patterns(item, "forbiddenPaths", "must not touch", where, startTree.Meeting, problems);
        var writes = owned.Select(entry => (entry.Text, startTree.ForWriting(entry.Text))).ToList();
        var kept = forbidden.Select(entry => (entry.Text, startTree.ForWriting(entry.Text))).ToList();

        if (owned.Count == 0 && Texts(item["ownedPaths"])!.Count == 0)
        {
            problems.Add($"{where} owns no path, and an item writes only the paths it owns: name them");
        }

        // P-C1: an item declares its classes or says why it has none - one without either decides something unnamed.
        var classes = item["classes"] as JsonArray;
        var noClass = Text(item["noClass"]);

        if ((classes?.Count ?? 0) == 0 && noClass is null)
        {
            problems.Add($"{where} declares no class and says no reason: an item that changes a decision gives it a class, and one that decides nothing - a document, a rename the tools make, a dependency bump - says why in noClass");
        }
        else if ((classes?.Count ?? 0) > 0 && noClass is not null)
        {
            problems.Add($"{where} gives both classes and noClass: noClass says why an item decides nothing, and this one has classes");
        }

        // P-C9: an item names the tests its change affects or says why it affects none - it is tested on those alone, so
        // one without either would be tested on nothing, unsaid, and one with both says two things of one change.
        var tests = Texts(item["tests"]);
        var noTests = Text(item["noTests"]);

        if (tests is null && item["tests"] is not null)
        {
            problems.Add($"{where} gives tests that are not a list of units: each entry names the tests of one unit, a unit's or a test's name exactly as a leg's runner lists it");
        }
        else if ((tests?.Count ?? 0) == 0 && noTests is null)
        {
            problems.Add($"{where} names no test and says no reason: an item is tested on the tests its change affects alone, so it names them in tests, or says in noTests why its change affects none - a document, a comment, a file no test reads");
        }
        else if ((tests?.Count ?? 0) > 0 && noTests is not null)
        {
            problems.Add($"{where} gives both tests and noTests: noTests says why an item's change affects no test, and this one names tests");
        }

        if ((tests ?? []).Any(string.IsNullOrWhiteSpace))
        {
            problems.Add($"{where} names a test unit that is empty, or spaces alone: a runner reads it as no filter at all, or as one that matches every test - name the tests, or take it out");
        }

        // Absent is none: what an item has still to write is among the tests it names, so one named nowhere else is a unit
        // the item is never tested on.
        var newTests = Texts(item["newTests"]);

        if (newTests is null && item["newTests"] is not null)
        {
            problems.Add($"{where} gives newTests that are not a list of units: each entry is one of its tests no test is there for until the item writes it");
        }

        foreach (var unit in (newTests ?? []).Where(unit => tests?.Contains(unit, StringComparer.Ordinal) != true).Distinct(StringComparer.Ordinal))
        {
            problems.Add($"{where} names '{unit}' in newTests and not in tests: an item is tested on its tests alone, so name it there too, or take it out of newTests");
        }

        return new Item(name, owned, forbidden, writes, kept, item);
    }

    /// <summary>
    /// The units <paramref name="items"/>' tests name that are there before any of the items is built, each once, in the
    /// order first named: every unit but those an item says it has still to write (<c>newTests</c>), which no other item
    /// can find there either.
    /// </summary>
    /// <param name="items">The work items, as the plan gives them.</param>
    public static IReadOnlyList<string> ExistingTests(IEnumerable<JsonNode?> items)
    {
        ArgumentNullException.ThrowIfNull(items);

        var read = items.OfType<JsonObject>().ToList();
        var unwritten = read.SelectMany(item => Texts(item["newTests"]) ?? []).ToHashSet(StringComparer.Ordinal);

        return
        [
            .. read
                .SelectMany(item => Texts(item["tests"]) ?? [])
                .Where(unit => !string.IsNullOrWhiteSpace(unit) && !unwritten.Contains(unit))
                .Distinct(StringComparer.Ordinal),
        ];
    }

    /// <summary>The entries of <paramref name="member"/>, each read from the repository's root; one that does not read is a problem, and is left out.</summary>
    private static List<(string Text, GlobPattern Pattern)> Patterns(JsonObject item, string member, string does, string where, Func<string, bool> directories, List<string> problems)
    {
        var patterns = new List<(string, GlobPattern)>();

        foreach (var text in Texts(item[member])!)
        {
            if (GlobPattern.Problem(text) is { } problem)
            {
                problems.Add($"{where} {does} '{text}', which {problem}");
                continue;
            }

            patterns.Add((text, GlobPattern.FromRoot(text, directories)));
        }

        return patterns;
    }

    /// <summary>
    /// What the item's owned paths say of how to write what they once meant, where <paramref name="path"/> is none of
    /// theirs (<see cref="GlobPattern.WrittenFor(IEnumerable{ValueTuple{GlobPattern, string}}, IEnumerable{string}, StringComparison)"/>),
    /// as a clause after a semicolon; empty where they say nothing.
    /// </summary>
    private static string WrittenFor(Item item, string path, StringComparison comparison)
        => GlobPattern.WrittenFor(item.Writes.Select(entry => (entry.Pattern, entry.Text)), [path], comparison) is { } said ? $"; {said}" : string.Empty;

    /// <summary>
    /// For each item of <paramref name="read"/>, the items after it whose owned paths meet its own, in their order, each with
    /// the pair said of them as an item's own paths are said to meet its forbidden ones, by the one rule of what the check
    /// says meets (the <c>Meetings</c> of two readings): every item's paths weighed at once, never pair by pair.
    /// </summary>
    private static List<(string Other, string Mine, string Theirs, string Unread)>[] Meetings(IReadOnlyList<Item> read, TreeDirectories startTree, StringComparison comparison)
    {
        var meetings = read.Select(_ => new List<(int Second, string Other, string Mine, string Theirs, string Unread)>()).ToArray();

        foreach (var ((first, second), (mine, theirs, unread)) in Meetings(startTree, [.. read.Select(item => item.Writes)], [.. read.Select(item => item.Owned)], comparison))
        {
            meetings[first].Add((second, read[second].Name, mine, theirs, unread));
        }

        return [.. meetings.Select(found => found.OrderBy(meeting => meeting.Second).Select(meeting => (meeting.Other, meeting.Mine, meeting.Theirs, meeting.Unread)).ToList())];
    }

    /// <summary>
    /// The pair each two lists of entries are said to meet at, the first list's entry first, with what the start tree says
    /// of it as a clause after a semicolon: the first pair, in the order written, that meets read narrowly - as what may be
    /// written beneath each (<paramref name="narrow"/>) - which meets whatever the tree holds and is said with nothing of it;
    /// and only where none does, the first that meets read wide - every path the tree could not answer for taken for one of
    /// its directories (<paramref name="wide"/>) - with why, where the tree could not be read
    /// (<see cref="TreeDirectories.UnreadForMeeting"/>). So a conflict that is real is never hidden behind one the unread tree
    /// alone made, and one it made is never said without why; where the tree was read, the two readings are one. The one
    /// rule of what the check says meets, for two items' owned paths and for an item's owned and forbidden ones: each list
    /// weighed at once by the one owner of which lists of patterns meet (<see cref="GlobMeetings"/>), never pair by pair, a
    /// counted step for each pair said.
    /// </summary>
    /// <param name="startTree">The directories of the run's start tree, whose unread reading the wide pairs say.</param>
    /// <param name="narrow">The lists, each read for what may be written beneath its entries.</param>
    /// <param name="wide">The same lists, in the same order, each read for whether its entries meet.</param>
    /// <param name="comparison">How names are compared: the case rule of the tree the paths would be in.</param>
    /// <param name="against">The place of the one list every other is weighed against alone; null where every two are.</param>
    private static Dictionary<(int First, int Second), (string Mine, string Theirs, string Unread)> Meetings(
        TreeDirectories startTree,
        IReadOnlyList<IReadOnlyList<(string Text, GlobPattern Pattern)>> narrow,
        IReadOnlyList<IReadOnlyList<(string Text, GlobPattern Pattern)>> wide,
        StringComparison comparison,
        int? against = null)
    {
        var narrowly = GlobMeetings.FirstOf([.. narrow.Select(list => (IReadOnlyList<GlobPattern>)[.. list.Select(entry => entry.Pattern)])], comparison, against);
        var widely = GlobMeetings.FirstOf([.. wide.Select(list => (IReadOnlyList<GlobPattern>)[.. list.Select(entry => entry.Pattern)])], comparison, against);
        var said = new Dictionary<(int First, int Second), (string Mine, string Theirs, string Unread)>();

        foreach (var ((first, second), (mine, theirs)) in narrowly)
        {
            Work.Step();
            said[(first, second)] = (narrow[first][mine].Text, narrow[second][theirs].Text, string.Empty);
        }

        foreach (var ((first, second), (mine, theirs)) in widely.Where(pair => !narrowly.ContainsKey(pair.Key)))
        {
            Work.Step();
            said[(first, second)] = (wide[first][mine].Text, wide[second][theirs].Text, startTree.UnreadForMeeting is { } unread ? $"; {unread}" : string.Empty);
        }

        return said;
    }

    /// <summary>
    /// An entry an item owns that names no directory of the run's start tree, read for what may be written beneath it - a
    /// path with no trailing separator - and a directory of the main tree at <paramref name="root"/>: one an earlier round's
    /// fold made since the run began, or one the start tree could not say it holds. Every reader of the item's paths reads
    /// it as that one path, so the builder's every write beneath it would be refused, and its fold would carry none of it;
    /// the check refuses it first, saying how to write it (<see cref="GlobPattern.WrittenForDirectory"/>). An entry an item
    /// must not touch is never refused so: nothing gates a write by an item's forbidden paths - the check weighs them for
    /// meeting the item's own owned paths, and its builder is told them - so no write is refused for how one is written.
    /// </summary>
    private void DirectoryProblems(Item item, string root, List<string> problems)
    {
        foreach (var (text, pattern) in item.Writes)
        {
            if (pattern.WrittenForDirectory(text) is { } said && fileSystem.KindOf(Path.Combine(root, PathPatterns.Normalize(text))) == PathKind.Directory)
            {
                problems.Add($"work item '{item.Name}' owns '{text}', which names nothing beneath it: {said}");
            }
        }
    }

    /// <summary>
    /// What a work item's lists say of the repository, checked against the main tree at <paramref name="root"/>: something
    /// under one of the three; every path it reuses or replaces a path inside the tree, and there; a reason and a search
    /// for everything it creates.
    /// </summary>
    /// <param name="item">The work item.</param>
    /// <param name="root">The main tree's root, every path it reuses or replaces is looked for in; null where the item is not held to the tree as it now is (<see cref="Check"/>'s <c>checkedBefore</c>).</param>
    /// <param name="problems">The problems of the plan, each breach added to.</param>
    private void ListProblems(Item item, string? root, List<string> problems)
    {
        var where = $"work item '{item.Name}'";

        if (Lists.All(member => item.Node[member] is JsonArray { Count: 0 }))
        {
            problems.Add($"{where} names nothing it reuses, creates or replaces: say what it builds on, or what it adds where nothing there serves");
        }

        foreach (var (member, does) in new[] { ("reuses", "reuses"), ("replaces", "replaces") })
        {
            foreach (var (entry, at) in ((JsonArray)item.Node[member]!).Select((entry, at) => (entry, at)))
            {
                if (Text((entry as JsonObject)?["path"]) is not { } path)
                {
                    problems.Add($"{where}'s {member} entry {(at + 1).ToString(CultureInfo.InvariantCulture)} names no path");
                }
                else if (OrchestrationRules.PathsProblem([path], $"the path {where} {does}") is { } problem)
                {
                    problems.Add(problem);
                }
                else if (root is not null && fileSystem.KindOf(Path.Combine(root, PathPatterns.Normalize(path))) == PathKind.None)
                {
                    problems.Add($"{where} {does} '{path}', which is not in the main tree: a plan builds on what is there");
                }
            }
        }

        foreach (var (entry, at) in ((JsonArray)item.Node["creates"]!).Select((entry, at) => (entry, at)))
        {
            var what = Text((entry as JsonObject)?["what"]) ?? $"entry {(at + 1).ToString(CultureInfo.InvariantCulture)}";
            var missing = new[] { ("why", "why nothing there serves"), ("searched", "where it looked") }.Where(member => Text((entry as JsonObject)?[member.Item1]) is null && !(member.Item1 == "searched" && (entry as JsonObject)?[member.Item1] is JsonArray { Count: > 0 })).Select(member => member.Item2).ToList();

            if (missing.Count > 0)
            {
                problems.Add($"{where} creates '{what}' and does not say {ReportText.Listed(missing, "or")}: what is made from nothing says why, and where it searched first");
            }

            foreach (var none in ((entry as JsonObject)?["searched"] as JsonArray ?? []).Select(Agents.AgentCitations.Unfilled).OfType<string>())
            {
                problems.Add($"{where} creates '{what}' and cites a search that was not made: {none}");
            }
        }
    }

    /// <summary>
    /// What a work item's classes say of the repository and of the item's own paths (P-C3 to P-C7): each home and each
    /// site a path inside the tree, as the paths an item reuses and replaces are; the home of each class the item's to
    /// change and there in the tree where it exists; a site marked the home exactly where it is the home, by its path and
    /// its symbol; every other site the item's too, for it changes - it reads the home or is deleted - and patching some
    /// of a class's sites is never done; more than one site means consolidate, as one site that is not the home does; a
    /// class without a search and a search that names no call decide nothing checkable; and a universe answers each axis in
    /// one of the two ways an axis is answered.
    /// </summary>
    /// <param name="item">The work item, its classes read as they are given.</param>
    /// <param name="root">The main tree's root, the paths of a home and a site are looked for in; null where the item is not held to the tree as it now is (<see cref="Check"/>'s <c>checkedBefore</c>).</param>
    /// <param name="comparison">How this machine compares paths.</param>
    /// <param name="problems">The problems of the plan, each breach added to.</param>
    private void ClassesProblems(Item item, string? root, StringComparison comparison, List<string> problems)
    {
        var where = $"work item '{item.Name}'";

        foreach (var (node, at) in (item.Node["classes"] as JsonArray ?? []).Select((node, at) => (node, at)))
        {
            if (node is not JsonObject @class)
            {
                problems.Add($"{where}'s class {(at + 1).ToString(CultureInfo.InvariantCulture)} is of the wrong shape: it is no object");
                continue;
            }

            var id = Text(@class["id"]) ?? $"class {(at + 1).ToString(CultureInfo.InvariantCulture)}";
            var home = @class["home"] as JsonObject;
            var homePath = Text(home?["path"]);
            var homeSymbol = SymbolOf(home?["symbol"]);
            var homeExists = home?["exists"] is JsonValue exists && exists.TryGetValue<bool>(out var there) && there;
            var sites = @class["sites"] as JsonArray ?? [];
            var action = Text(@class["action"]);

            if (homePath is null)
            {
                problems.Add($"{where}'s {id} names no home: the one place that decides the class, or one to create where none does");
            }

            // A home that is no path inside the tree is said, and nothing more is asked of it: matched against the item's
            // paths or looked for in the tree it would name no path the tree holds, or one outside it.
            var homeAt = homePath is null ? null : TreePathOf(homePath, $"the home {where}'s {id} names", problems);

            if (homeAt is not null)
            {
                // P-C3: the home is the item's to change, and where it exists it is in the tree.
                if (!item.Writes.Any(pattern => pattern.Pattern.Matches(homeAt, comparison)))
                {
                    problems.Add($"{where}'s {id} has its home at '{homePath}', which the item does not own: the home changes, and the item that changes it owns it{WrittenFor(item, homeAt, comparison)}");
                }

                if (homeExists && root is not null && fileSystem.KindOf(Path.Combine(root, homeAt)) == PathKind.None)
                {
                    problems.Add($"{where}'s {id} has its home at '{homePath}', which is not in the main tree: a class is closed at what is there, or its home is created (exists: false)");
                }
            }

            var homeIsASite = false;

            foreach (var site in sites)
            {
                var path = Text((site as JsonObject)?["path"]);

                if (path is null)
                {
                    problems.Add($"{where}'s {id} has a site that names no path");
                    continue;
                }

                if (TreePathOf(path, $"a site {where}'s {id} names", problems) is not { } siteAt)
                {
                    continue;
                }

                var symbol = SymbolOf((site as JsonObject)?["symbol"]);
                var then = Text((site as JsonObject)?["then"]);

                if (root is not null && fileSystem.KindOf(Path.Combine(root, siteAt)) == PathKind.None)
                {
                    problems.Add($"{where}'s {id} has its site at '{path}', which is not in the main tree: the sites are the places that decide today");
                }

                // A site is the home only where its path and its symbol are the home's, and then it is marked so; a site
                // marked home anywhere else is a place that decides today, which the plan would leave deciding.
                var isHome = homeAt is not null && string.Equals(siteAt, homeAt, comparison) && string.Equals(symbol, homeSymbol, StringComparison.Ordinal);

                if (isHome && !string.Equals(then, "home", StringComparison.Ordinal))
                {
                    problems.Add($"{where}'s {id} has its site at '{path}' marked '{then}', and it is its home: the home's own site is marked home, for it is the place that decides");
                }
                else if (homeAt is not null && !isHome && string.Equals(then, "home", StringComparison.Ordinal))
                {
                    problems.Add($"{where}'s {id} has its site at '{path}' marked home, and its home is '{homePath}' at '{homeSymbol}': a site is the home only at the home's path and symbol - every other site reads the home or is deleted");
                }

                // P-C4: every site that must change is the item's - every one but the home, where the home is known; each
                // marked reads-home or deleted, where it is not - so patching N-1 of N is refused.
                var changes = homeAt is not null ? !isHome : then is "reads-home" or "deleted";

                if (changes && !item.Writes.Any(pattern => pattern.Pattern.Matches(siteAt, comparison)))
                {
                    problems.Add($"{where}'s {id} has its site at '{path}' ({then}) outside the item: the item owns it, or the class belongs to the item that owns it{WrittenFor(item, siteAt, comparison)}");
                }

                homeIsASite |= isHome;
            }

            // P-C5: one decision, one place - a class of many sites is consolidated, and one site that is not the home
            // is a duplicate deciding; creating a home is where none exists.
            if (sites.Count > 1 && !string.Equals(action, "consolidate", StringComparison.Ordinal))
            {
                problems.Add($"{where}'s {id} holds {sites.Count.ToString(CultureInfo.InvariantCulture)} sites and its action is '{action}': more than one site means consolidate - the home decides, every other site reads it");
            }

            if (sites.Count == 1 && homeAt is not null && !homeIsASite && !string.Equals(action, "consolidate", StringComparison.Ordinal))
            {
                problems.Add($"{where}'s {id} holds one site, which is not its home, and its action is '{action}': consolidate - the home decides, every other site reads it");
            }

            if (string.Equals(action, "create-home", StringComparison.Ordinal) && homeExists)
            {
                problems.Add($"{where}'s {id} says create-home and its home exists: create-home is where no place decides it today");
            }

            // P-C6: the sites are found by searching the data, and each search can be made again.
            var searches = @class["searches"] as JsonArray ?? [];

            if (searches.Count == 0)
            {
                problems.Add($"{where}'s {id} names no search: the sites are found by searching the data, and each search is recorded");
            }

            foreach (var search in searches)
            {
                // A search is the call that made it, by its number - what no call answers to was said where the plan was answered -
                // or, in a plan an earlier release's schema shaped, what it asked.
                if (Schemas.JsonSchemaSubset.Integer(search is JsonObject filled ? filled[Schemas.JsonSchemaSubset.CitedMembers.Call] : search) is null && Text((search as JsonObject)?["query"]) is null)
                {
                    problems.Add($"{where}'s {id} has a search that names no call: a search is the call that made it, by its number");
                }

                if (Agents.AgentCitations.Unfilled(search) is { } none)
                {
                    problems.Add($"{where}'s {id} cites a search that was not made: {none}");
                }
            }

            foreach (var universe in UniverseProblems(@class["universe"] as JsonObject))
            {
                problems.Add($"{where}'s {id} {universe}");
            }
        }
    }

    /// <summary>
    /// What an answer of an axis must say beside its values, said once: where it applies, where they are declared and no
    /// why; where it does not, why and nothing declared.
    /// </summary>
    private const string AxisRule = "an axis applies exactly where it names values - then it says where the repository declares them, and gives no why - and does not apply where it names none - then it says why, and declares nothing";

    /// <summary>
    /// P-C7: what is wrong with a universe, each axis read by the one reading of a planned universe
    /// (<see cref="ClassClosureReading.PlannedAxes"/>): every axis answered in the one shape the plan's schema gives an axis
    /// (<c>axis</c>), and so in one of its two ways - applying exactly where it names values, with where the repository
    /// declares them and no why; not applying where it names none, with why and nothing declared. A universe holds no
    /// count of its cells: its size is what its axes that apply say, the counts of their values as factors - kinds 2 x
    /// tiers 3 - never multiplied into a count, which would be a second owner of what the axes say and whose check would
    /// take work beyond what the plan writes. That the universe
    /// answers every axis the closure text lists, by a member of its own, is the plan's schema's to hold, in the step that
    /// answers it, as it holds every answer's shape; these, which a shape cannot say, this check holds there too.
    /// </summary>
    /// <param name="universe">The class's universe, as the plan gives it.</param>
    private static IEnumerable<string> UniverseProblems(JsonObject? universe)
    {
        foreach (var axis in ClassClosureReading.PlannedAxes(universe))
        {
            var declared = !string.IsNullOrWhiteSpace(axis.DeclaredIn);
            var reasoned = !string.IsNullOrWhiteSpace(axis.Why);
            List<string> wrong = axis.Applies
                ? [.. declared ? [] : new[] { "not where the repository declares them" }, .. reasoned ? new[] { "why it does not apply" } : []]
                : [.. reasoned ? [] : new[] { "not why it does not apply" }, .. declared ? new[] { "where its values are declared" } : []];

            if (wrong.Count > 0)
            {
                var named = axis.Applies ? $"names the values of its axis '{axis.Name}'" : $"names no value of its axis '{axis.Name}'";
                yield return $"{named} and says {ReportText.Clauses(wrong, "and")}: {AxisRule}";
            }
        }
    }

    /// <summary>
    /// P-C2: a class id is used once in a plan - findings, records and the ledger name a class by it, so it names one.
    /// </summary>
    private static void ClassIdProblems(IReadOnlyList<Item> items, List<string> problems)
    {
        var byId = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var item in items)
        {
            foreach (var @class in item.Node["classes"] as JsonArray ?? [])
            {
                if (Text((@class as JsonObject)?["id"]) is not { } id)
                {
                    continue;
                }

                if (byId.TryGetValue(id, out var first))
                {
                    problems.Add($"the class id '{id}' is used twice in the plan, by work items '{first}' and '{item.Name}': an id names one class");
                }
                else
                {
                    byId[id] = item.Name;
                }
            }
        }
    }

    /// <summary>
    /// P-C8: two items' classes name the same home, by path and symbol - one home, one item, for a home two items
    /// change is a home decided in two places. Two classes of one item may share a home: one place may decide more than
    /// one thing, and the item that owns it changes it in one sitting, so no rule of one item's own is broken. Where two
    /// items share one, the home rule (P-C3) and the rule that no path is owned by two items say so as well, each of its
    /// own part; this names the cause. A home that is no path inside the tree is said by the class rules, and compared
    /// with none.
    /// </summary>
    private static void HomeProblems(IReadOnlyList<Item> items, StringComparison comparison, List<string> problems)
    {
        Func<string, string> fold = comparison == StringComparison.OrdinalIgnoreCase
            ? static path => path.ToUpperInvariant()
            : static path => path;
        var homes = new Dictionary<(string Path, string Symbol), Item>();

        foreach (var item in items)
        {
            foreach (var @class in item.Node["classes"] as JsonArray ?? [])
            {
                var home = (@class as JsonObject)?["home"] as JsonObject;

                if (Text(home?["path"]) is not { } path || TreePathOf(path, "a home", problems: null) is not { } homeAt)
                {
                    continue;
                }

                var named = (Path: fold(homeAt), Symbol: SymbolOf(home?["symbol"]));

                if (!homes.TryGetValue(named, out var first))
                {
                    homes[named] = item;
                }
                else if (!ReferenceEquals(first, item))
                {
                    problems.Add($"work items '{first.Name}' and '{item.Name}' both hold a class whose home is '{path}' at '{named.Symbol}': one home, one item");
                }
            }
        }
    }

    /// <summary>
    /// The path a class's home or site names, as the class rules compare it - its separators made forward slashes, read
    /// past at either end - where it is a path inside the tree by the rule the paths an item reuses and replaces are held
    /// to (<see cref="OrchestrationRules.PathsProblem"/>): neither rooted nor climbing out, with no empty or <c>.</c>
    /// part - and one a pattern reads (<see cref="GlobPattern.Unread"/>: no name of white space alone). Null where it is
    /// not, its problem added to <paramref name="problems"/> where they are given, for no pattern matches such a path and
    /// no look in the tree for it stays inside the tree.
    /// </summary>
    /// <param name="path">The path, as the plan gives it.</param>
    /// <param name="what">What names it, as its problem says it.</param>
    /// <param name="problems">The problems of the plan, the path's own added to; null where it is said elsewhere.</param>
    private static string? TreePathOf(string path, string what, List<string>? problems)
    {
        if (OrchestrationRules.PathsProblem([path], what) is { } problem)
        {
            problems?.Add(problem);
            return null;
        }

        var named = PathPatterns.Normalize(path);

        if (GlobPattern.Unread(named) is { } unread)
        {
            problems?.Add($"{what}, '{path}', is no path a pattern reads: {GlobPattern.Cause(unread)}");
            return null;
        }

        return named;
    }

    /// <summary>A symbol as the class rules compare it: its text, or empty where none is given.</summary>
    private static string SymbolOf(JsonNode? node)
        => node is JsonValue value && value.TryGetValue<string>(out var symbol) ? symbol : string.Empty;

    /// <summary>A pattern's part before its first wildcard: the deepest path it names outright, from the tree's root.</summary>
    private static string Literal(string pattern)
        => string.Join('/', PathPatterns.Normalize(pattern).Split('/').TakeWhile(segment => segment.IndexOfAny(['*', '?']) < 0));

    /// <summary>A member's text, where it is one that is not blank; null otherwise.</summary>
    private static string? Text(JsonNode? node)
        => node is JsonValue value && value.TryGetValue<string>(out var text) && !string.IsNullOrWhiteSpace(text) ? text : null;

    /// <summary>A member's list of texts, where it is a list holding texts alone; null otherwise.</summary>
    private static IReadOnlyList<string>? Texts(JsonNode? node)
        => node is JsonArray list && list.All(entry => entry is JsonValue value && value.TryGetValue<string>(out _))
            ? [.. list.Select(entry => entry!.GetValue<string>())]
            : null;
}
