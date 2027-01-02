using System.Text.Json.Nodes;
using DssHarness.Core.Json;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Worktrees;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// The <c>validate-plan</c> step: the work items its <c>items</c> yields, checked by <see cref="PlanValidator"/>; its
/// answer is an output - <c>ok</c>, each problem as a line, the items it checked, and the test units they name that are
/// there before any is built (<see cref="PlanValidator.ExistingTests"/>) - never a failure. The pieces of a
/// plan update its <c>scope</c> yields are checked with them, and with the items of the round they join, the main tree as
/// it now is asked of every item still to be built and of none an opened round holds that nothing is to build again,
/// whose names the engine hands the check (<c>opened</c>), nor any a removed piece takes back
/// (<see cref="PlanValidator.CheckedBefore"/>) - an item of the list the check that opens a round was opening it with,
/// which raised the update, is held as it is, for that round has not opened, and that list is held, the names an earlier
/// round carries that it may not take among it (<c>opening</c>), whether or not the update answers a piece; where it opens
/// a round, it checks one list - its own items, less each an update took out of it (<c>withdrawn</c>), and every work
/// item plan updates owe it - and its output <c>items</c> is that list, so nothing joins a round unchecked. A work item is known by its name across the run, so no item a round
/// builds but an owed one, and no added piece, takes a name an instance of the work-item group carries already: a round
/// added to a work-item group with no loop around it builds the owed work alone, and its own items, which the group's
/// round before built under those names, are held to none. An item's <c>settles</c> names one of the issues the run
/// owes its next round whose ids the engine hands the check (<c>settleable</c>), or is refused; and a check handed those
/// issues whole (<c>next</c>) - the engine hands them to every check whose list the next round opens with - holds that
/// list to them as well, each settled, the settling items first: its own items, or, where it names a scope and is handed
/// the round a plan update joins (<c>round</c>), that round joined with the update's pieces - that round alone where the
/// update answers none. An item's <c>needs</c> names only issues the recovery takes - being fixed or fixed, or joined to
/// one still being triaged - whose ids the engine hands the same checks (<c>fixes</c>), or is refused - the engine holds
/// the item until each such fix has ended; and a check handed no ids at all under either - a recovery's - refuses every
/// <c>settles</c> and every <c>needs</c>, saying its items are never held for a fix nor settle an issue. The rule is
/// this step's alone; which checks apply it is the engine's. The same check reads the answer of a reason step whose items it will read, at the answer itself
/// (<see cref="AnswerProblemsAsync"/>), so the agent puts right in its own conversation what this step would find.
/// </summary>
/// <param name="contextLoader">Finds the repository and its configuration.</param>
/// <param name="platform">This machine.</param>
/// <param name="validator">Checks the items.</param>
/// <param name="submodules">Says which submodules the items change, and what keeps the run from it; null where none is asked of.</param>
public sealed class PlanCheckRunner(IHarnessContextLoader contextLoader, IHostPlatform platform, PlanValidator validator, PlanSubmodules? submodules = null) : IFlowStepTypeRunner, IFlowAnswerCheckRunner
{
    /// <inheritdoc/>
    public string Type => "validate-plan";

    /// <inheritdoc/>
    public async Task<FlowStepResult> RunAsync(FlowStepRun run, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);

        var (place, context) = await FlowStepRunners.PlaceOf(run, contextLoader, platform, cancellationToken).ConfigureAwait(false);
        var found = Checked(run, run.Read, context, place, await validator.ReservesAsync(context, cancellationToken).ConfigureAwait(false));

        if (found.Refused is { } refused)
        {
            return FlowStepResult.Ended(passed: false, HarnessExit.ConfigInvalid, refused);
        }

        var changed = await SubmodulesAsync(found.Items!, context, place, looked: true, cancellationToken).ConfigureAwait(false);
        var without = run.Answers.LastOrDefault() is { Kind: FlowQuestions.SubmoduleKept, Answer: FlowQuestions.Without } given && given.Attempt == run.Attempt;

        // No plan mends what keeps a submodule from being changed here: a person is asked at once, and no planner paid to plan around it unless they say so.
        if (changed.Kept.Count > 0 && !without)
        {
            return new()
            {
                Asked = new FlowQuestion(
                    FlowQuestions.SubmoduleKept,
                    FlowQuestions.SubmoduleKept,
                    run.Instance,
                    $"'{run.Spelling}': this run cannot change what the plan names. {string.Join(" ", changed.Kept.Select(ReportText.Sentence))}",
                    FlowQuestions.OptionsOf(FlowQuestions.SubmoduleKept, run.Step)),
                Passed = false,
                Exit = HarnessExit.Refused,
            };
        }

        IReadOnlyList<string> problems = [.. found.Problems, .. changed.Problems, .. changed.Kept.Select(kept => $"{kept}. A person was asked, and has the plan do without it")];

        return FlowStepResult.Ended(
                passed: true,
                HarnessExit.Success,
                output: new JsonObject
                {
                    ["ok"] = problems.Count == 0,
                    ["problems"] = new JsonArray([.. problems.Select(problem => (JsonNode)problem)]),
                    ["items"] = found.Items.Copy(),
                    ["existingTests"] = new JsonArray([.. PlanValidator.ExistingTests(found.Items!).Select(unit => (JsonNode)unit)]),
                    ["submodules"] = new JsonArray([.. changed.Named.Select(one => (JsonNode)new JsonObject { ["path"] = one.Path, ["repository"] = one.Repository, ["ssh"] = one.Ssh })]),
                });
    }

    /// <summary>The submodules the items change, with what keeps the run from it; none where none is asked of.</summary>
    private async Task<PlanSubmodules.Found> SubmodulesAsync(JsonArray items, HarnessContext context, FlowRunPlace place, bool looked, CancellationToken cancellationToken)
        => submodules is null ? new([], [], []) : await submodules.OfAsync([.. items], context, place.Run, looked, cancellationToken).ConfigureAwait(false);

    /// <summary>
    /// What this step, run as <paramref name="check"/> is with a reason step's answer in its read, would find wrong with that
    /// answer - by the one check its own run makes. None where the answer gives no work item: whether a list of none is a
    /// plan's problem is the check's own moment's, for its <c>when</c> and the loop around it decide whether it reads that
    /// answer at all - a diagnosis that is no fix and a self-audit that leaves nothing give none. None, too, where the check
    /// would refuse what it is handed, which it says at its own moment.
    /// </summary>
    /// <param name="check">The check's run, as the engine would hand it the run as it stands, with what it reads of the answer.</param>
    /// <param name="cancellationToken">Stops the loading of the repository's context.</param>
    public async Task<IReadOnlyList<string>> AnswerProblemsAsync(FlowStepRun check, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(check);

        if (check.Read is not { } read || !read.TryGetValue("items", out var given) || given.ToNode() is not JsonArray { Count: > 0 })
        {
            return [];
        }

        var (place, context) = await FlowStepRunners.PlaceOf(check, contextLoader, platform, cancellationToken).ConfigureAwait(false);

        return Checked(check, read, context, place, await validator.ReservesAsync(context, cancellationToken).ConfigureAwait(false)) is { Refused: null } found
            ? [.. found.Problems, .. (await SubmodulesAsync(found.Items!, context, place, looked: false, cancellationToken).ConfigureAwait(false)).Problems]
            : [];
    }

    /// <summary>
    /// What the check finds of what <paramref name="given"/> hands it: every problem, and the items it checked - its own and
    /// those plan updates owe the round it opens, the settling items first; or why it cannot check them at all, where its
    /// items yield no list or its scope no pieces. The one check the step's own run and an answer read ahead of it make.
    /// </summary>
    /// <param name="run">The check's run, whose instance a refusal names.</param>
    /// <param name="given">What the engine read for the check, by key.</param>
    /// <param name="context">The repository and its configuration.</param>
    /// <param name="place">The run the check belongs to.</param>
    /// <param name="reserves">How long a path each variant's build makes below its build directory.</param>
    private (IReadOnlyList<string> Problems, JsonArray? Items, string? Refused) Checked(FlowStepRun run, IReadOnlyDictionary<string, FlowValue>? given, HarnessContext context, FlowRunPlace place, PathReserves reserves)
    {
        if (given is not { } read || !read.TryGetValue("items", out var yielded) || yielded.IsMissing || yielded.ToNode() is not JsonArray items)
        {
            return ([], null, $"'{run.Spelling}' checks the work items its items yields, and it yields no list");
        }

        var problems = new List<string>();
        var checkedItems = items;

        // The names every instance of the work-item group carries, over every round: an update finds a work item by its
        // name, and its tests and its updates are kept under it, so no round opens with one of them, and no added piece takes
        // one.
        var carried = Names(read, "carried");

        // The names of the work items opened rounds hold that nothing owed is to build again: each was checked as its round
        // opened, against the tree of that moment, and is passed over where the check reads the main tree as it now is. An
        // item of a round that has not opened is never among them, whatever list the check is handed it in.
        var opened = Names(read, "opened");

        // The items plan updates owe the round this check opens, where it opens one: they join its own as one list,
        // checked together, and the group expands from what was checked. An owed work item replaces the one of its
        // name the round's own list holds - that list was written before the update that owes this one, and what the
        // update changed is the item it now owes - so the list holds one item of each name.
        List<JsonNode?>? owed = null;
        var opening = false;

        // Whether the round this check opens carries the owed work alone: one added to a work-item group with no loop
        // around it, whose own items the group's round before built, so it builds none of them again.
        var owedAlone = read.TryGetValue("owedAlone", out var alone) && alone.ToNode() is JsonValue flag && flag.TryGetValue<bool>(out var only) && only;

        if (read.TryGetValue("owed", out var owing) && !owing.IsMissing && owing.ToNode() is JsonArray owingList)
        {
            owed = [.. owingList.Where(item => item is JsonObject && FlowWorkItems.NameOf(item) is not null)];
            opening = true;
        }

        // The pieces of a plan update, checked with the items where the step names them: Missing, null or an empty
        // list is no update, and nothing more is checked - save where the round the update joins has not opened, whose
        // list is held all the same (below); anything but a list is no pieces at all. Where the check names
        // a scope and the engine hands it the round the update joins, the list that round opens with once the update is
        // placed is that round joined with the pieces - or the round alone, where the update answers none - and never
        // the plan's own: the update's work goes into that round, whatever the plan's items say.
        var updating = read.TryGetValue("scope", out var scope) && !scope.IsMissing;
        var pieces = updating ? scope.ToNode() : null;
        IReadOnlyList<JsonNode?>? round = read.TryGetValue("round", out var joining) && !joining.IsMissing && joining.ToNode() is JsonArray joiningList ? [.. joiningList] : null;

        if (updating && pieces is not (JsonArray or null))
        {
            return ([], null, $"'{run.Spelling}' is given the pieces of a plan update its scope yields, and it yields no list");
        }

        if (opening)
        {
            var owedNames = owed!.Select(FlowWorkItems.NameOf).OfType<string>().ToList();

            // What updates take out of the list the round opens with: an item of its own list that a removed piece
            // withdrew before the round opened - nothing of it was built, so it is dropped, never built and never undone.
            var withdrawn = Names(read, "withdrawn");

            checkedItems = new JsonArray(
                [.. items
                    .Where(item => FlowWorkItems.NameOf(item) is not { } named || !owedNames.Contains(named, StringComparer.Ordinal) && !withdrawn.Holds(named))
                    .Select(item => item?.Copy()),
                 .. owed!.Select(item => item?.Copy())]);

            // An owed item may bear the name of one an earlier round carries: a changed or a removed piece names the item
            // it changes or takes back. The round's own items may not, where the round builds them: a round that carries
            // the owed work alone builds none of them, for the round before built them under those very names. Where it
            // reads the main tree as it now is, the check holds every item the round builds - its own new items, and the
            // owed ones that add or change one - and passes over those an opened round holds that it builds not again: an
            // owed removed piece's, and the own items of a round that carries the owed work alone.
            problems.AddRange(validator.Check(
                [.. checkedItems],
                context,
                place.Run,
                place.Definition,
                place.Directories,
                reserves,
                carried: owedAlone ? null : carried.Without(owedNames),
                checkedBefore: PlanValidator.CheckedBefore([.. pieces as JsonArray ?? []], opened)));
        }
        else
        {
            // An update's check passes over, where it reads the main tree as it now is, every item of the plan's list an
            // opened round holds that nothing is to build again: each was checked when its round opened, against the tree
            // of that moment, and what a fold has made of the tree since is no breach of it.
            problems.AddRange(validator.Check(
                [.. items],
                context,
                place.Run,
                place.Definition,
                place.Directories,
                reserves,
                checkedBefore: updating ? PlanValidator.CheckedBefore([.. pieces as JsonArray ?? []], opened) : null));
        }

        IReadOnlyList<JsonNode?>? joinedRound = null;

        if (updating)
        {
            // Where the round the update joins has not opened - the check that opens it raised the update, and the engine
            // hands the names an earlier round carries that its list may not take (opening) - that round's list is held
            // whether or not the update answers a piece: an update of none leaves it as the check found it, and is told
            // so within its own step, never left to the check that opens the round to find again.
            var unopened = Handed(read, "opening");

            if (pieces is JsonArray { Count: > 0 } || unopened is not null)
            {
                problems.AddRange(validator.CheckPieces([.. pieces as JsonArray ?? []], [.. items], round, Names(read, "known"), context, place.Run, place.Definition, place.Directories, reserves, out var joined, carried, opened, unopened));
                joinedRound = round is null ? null : joined;
            }
            else
            {
                joinedRound = round;
            }
        }

        // The ids of the issues the run owes its next round, where the engine hands them - to every check whose items a
        // round opens with: an item may name one of them in settles and no other, for a round built on another would
        // settle nothing; a check handed none - a recovery's - refuses every settles, saying why. And the issues
        // themselves, where the engine hands them - to every check whose list the next round opens with - which the check
        // holds that list to: each named in an item's settles, none left unsettled, and the items that settle them ordered
        // first - the run's defects taken from its own rounds are built before the work that came after them. The list is
        // its own, or, where its update joins a round it is handed, that round joined with the pieces, or alone where there
        // are none: the one the round opens with.
        var settleable = Handed(read, "settleable");
        List<JsonObject> owedNext = read.TryGetValue("next", out var owedNow) && !owedNow.IsMissing && owedNow.ToNode() is JsonArray owedList
            ? [.. owedList.Select(issue => issue as JsonObject).OfType<JsonObject>()]
            : [];
        IReadOnlyList<JsonObject> held = [.. checkedItems.Select(item => item as JsonObject).OfType<JsonObject>()];
        IReadOnlyList<JsonObject> opensWith = joinedRound is null ? held : [.. joinedRound.Select(item => item as JsonObject).OfType<JsonObject>()];
        string? Settling(JsonObject item) => TextOf(item["settles"]) is { Length: > 0 } settles ? settles : null;
        string Settles(JsonObject item) => FlowWorkItems.NameOf(item) is { } named ? $"the item '{named}' settles '{Settling(item)}'" : $"an item settles '{Settling(item)}'";
        List<string> nextProblems =
        [
            .. held
                .Where(item => Settling(item) is { } names && settleable?.Holds(names) != true)
                .Select(item => settleable is null
                    ? $"{Settles(item)}, and the items this check reads settle no issue: only an item a round opens with settles one the run owes its next round, and a recovery's remedy never does"
                    : $"{Settles(item)}, which is not an issue the run owes its next round"),
            .. owedNext
                .Where(issue => !opensWith.Any(item => Settling(item) is { } names && string.Equals(names, TextOf(issue["id"]), StringComparison.Ordinal)))
                .Select(issue => $"the issue '{TextOf(issue["id"])}' ({TextOf(issue["title"])}) is owed the next round, and no work item settles it"),
        ];
        problems.AddRange(nextProblems);

        // The issues an item may name among those whose fix it needs, where the engine hands them - to every check whose
        // items a round opens with: each the recovery takes, by its id - being fixed or fixed, or joined to one still being
        // triaged - and none other, for the engine holds an item for no fix that is not made. A check handed none - a
        // recovery's - refuses every need, saying why: its items are never held for a fix, whatever issue they name.
        var fixes = Handed(read, "fixes");
        problems.AddRange(held.SelectMany(item => FlowWorkItems.NeedsOf(item)
            .Where(id => fixes?.Holds(id) != true)
            .Select(id => (FlowWorkItems.NameOf(item) is { } named ? $"the item '{named}' needs the fix of '{id}'" : $"an item needs the fix of '{id}'")
                + (fixes is null
                    ? ", and the items this check reads need no fix: only an item a round opens with is held for one, and a recovery's remedy never is"
                    : ", which is not an issue the run is fixing or has fixed, nor one joined to an issue it is still triaging"))));

        // What the recovery is there to mend, where the engine hands it: of several items one names each in its mends, for the tests of that remedy run it and only then say whether it is gone.
        // One item alone is held to all of it, whatever it names.
        if (held.Count > 1 && read.TryGetValue("mend", out var mending) && mending.ToNode() is JsonArray toMend)
        {
            var unnamed = toMend.OfType<JsonObject>().Select(FlowRedToMend.Of).Where(red => !held.Any(item => red.IsNamedBy(FlowWorkItems.MendsOf(item)))).ToList();

            problems.AddRange(unnamed.GroupBy(red => red.Leg, StringComparer.Ordinal).Select(leg => leg.Any(red => red.Test is null)
                ? $"no item's mends names the leg '{leg.Key}', whose build or whose run as a whole is what failed: name it in the mends of the item that mends it"
                : $"no item's mends names {ReportText.Listed(leg.Select(red => $"'{red.Test}'"), "or")}, red on the leg '{leg.Key}': name each in the mends of the item that turns it green, or '{leg.Key}' for all that was red there"));
        }

        // The items that settle an owed issue come first, their own order kept: what the run took from its own rounds
        // is built before the work planned around it, whatever order the round's own list held.
        if (nextProblems.Count == 0 && owedNext.Count > 0)
        {
            checkedItems = new JsonArray(
                [.. checkedItems
                    .Select(item => item?.Copy())
                    .OrderBy(item => item is JsonObject held && Settling(held) is { Length: > 0 } ? 0 : 1)]);
        }

        // A problem two of its rules find - a pair of items that meet, found in the plan's list and again in the round the
        // pieces join - is said once.
        return ([.. problems.Distinct(StringComparer.Ordinal)], checkedItems, null);
    }

    /// <summary>The names the engine hands the step under <paramref name="key"/>; none where it hands none.</summary>
    private static FlowNames Names(IReadOnlyDictionary<string, FlowValue> read, string key)
        => Handed(read, key) ?? FlowNames.None;

    /// <summary>
    /// The names the engine hands the step under <paramref name="key"/> - none where it hands an empty list;
    /// null where it hands none at all, so a refusal says why the step was not handed them rather than that one is not
    /// among them.
    /// </summary>
    private static FlowNames? Handed(IReadOnlyDictionary<string, FlowValue> read, string key)
        => read.TryGetValue(key, out var given) ? given.AsNames() : null;

    /// <summary>A value of an issue or an item as text; null where it is none, or not text.</summary>
    private static string? TextOf(JsonNode? node)
        => node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;
}
