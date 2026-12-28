using System.Text.Json.Nodes;
using DssHarness.Core.Agents;
using DssHarness.Core.Codebase;
using DssHarness.Core.Git;
using DssHarness.Core.Json;
using DssHarness.Core.Platform;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// The <c>review-delta</c> step: what each aspect of a review reads in the round it stands in, told from the findings of the
/// round before and from what changed since, with no model (<see cref="ReviewDelta"/>). In a first round every aspect that
/// runs reads the whole; <c>closure</c> runs only where the work declares a class. In a later one an aspect is asked where it reported something the work since answers, or where what changed is of it:
/// changed code <c>correctness</c>, changed tests <c>tests</c>, a type or a header <c>types</c>, a comment or a document
/// <c>comments</c>, a home or a site of a class <c>closure</c> - read of the two commits by the codebase graph's own comparison
/// (<see cref="ICodebaseGraphService.CompareAsync"/>), and a change nothing tells of goes to <c>correctness</c>, and is said.
/// Each reads from the commit it last read, which its agent's record holds (<see cref="AgentRecord.Base"/>), so what a round it
/// sat out brought is in what it reads next; one that never read it, or whose commit is gone, reads the whole.
/// </summary>
/// <param name="contextLoader">Finds the repository and its configuration.</param>
/// <param name="platform">This machine.</param>
/// <param name="store">Reads the record of each aspect's agent.</param>
/// <param name="git">Reads the commits.</param>
/// <param name="graph">Compares what two commits hold.</param>
public sealed class ReviewDeltaStepRunner(IHarnessContextLoader contextLoader, IHostPlatform platform, OrchestrationStore store, IGitClient git, ICodebaseGraphService graph) : IFlowStepTypeRunner
{
    /// <summary>The type as a workflow writes it.</summary>
    public const string StepType = "review-delta";

    /// <inheritdoc/>
    public string Type => StepType;

    /// <inheritdoc/>
    public async Task<FlowStepResult> RunAsync(FlowStepRun run, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);

        var (place, context) = await FlowStepRunners.PlaceOf(run, contextLoader, platform, cancellationToken).ConfigureAwait(false);
        var before = run.ReviewBefore ?? throw new InvalidOperationException($"'{run.Spelling}' was run with no round of its review said");
        var main = context.Layout.MainCheckoutRoot;

        if (await git.ResolveCommitAsync(main, "HEAD", cancellationToken).ConfigureAwait(false) is not { } head)
        {
            return FlowStepResult.Ended(passed: false, HarnessExit.Refused, $"'{run.Spelling}' tells a review what changed, and the main checkout holds no commit");
        }

        var layout = OrchestratorLayout.Of(context.Layout, place.Run);
        var read = new Dictionary<string, string>(StringComparer.Ordinal);

        // What the round before said each aspect had read, and over it what the agent of each that ended there read since.
        foreach (var entry in (before.Told?["read"] as JsonArray ?? []).OfType<JsonObject>())
        {
            if (ClassClosureReading.Text(entry["aspect"]) is { } aspect && ClassClosureReading.Text(entry["commit"]) is { } commit)
            {
                read[aspect] = commit;
            }
        }

        foreach (var (aspect, agent) in before.Aspects)
        {
            if (agent is not null && store.ReadAgent(layout, agent)?.Base is { } based)
            {
                read[aspect] = based;
            }
        }

        var aspects = before.Aspects.Select(aspect => aspect.Aspect).ToList();
        var findings = ReviewDelta.FindingsOf(ReadOf(run, "findings"));
        ReviewChange? change = null;

        if (ClassClosureReading.Text(before.Told?["commit"]) is { } last && await git.ResolveCommitAsync(main, last, cancellationToken).ConfigureAwait(false) is not null)
        {
            change = await ChangeAsync(run, place, context, last, head, cancellationToken).ConfigureAwait(false);
        }

        // A commit an aspect read that this repository holds no more is none it can read a difference from.
        var gone = new HashSet<string>(StringComparer.Ordinal);

        foreach (var commit in read.Values.Distinct(StringComparer.Ordinal).ToList())
        {
            if (await git.ResolveCommitAsync(main, commit, cancellationToken).ConfigureAwait(false) is null)
            {
                _ = gone.Add(commit);
            }
        }

        return FlowStepResult.Ended(passed: true, HarnessExit.Success, output: ReviewDelta.Of(before.Told is null, head, aspects, ReadOf(run, "classes") is JsonArray { Count: > 0 }, findings, change, read, gone));
    }

    /// <summary>What changed of the work between the commits <paramref name="from"/> and <paramref name="to"/>, as the graph's comparison tells it.</summary>
    private async Task<ReviewChange> ChangeAsync(FlowStepRun run, FlowRunPlace place, HarnessContext context, string from, string to, CancellationToken cancellationToken)
    {
        var main = context.Layout.MainCheckoutRoot;
        var within = run.Read is { } values && values.TryGetValue("within", out var named) && !named.IsMissing
            ? [.. (named.ToNode() as JsonArray ?? []).Select(ClassClosureReading.Text).OfType<string>()]
            : run.Step.Within?.Written ?? [];
        // What changed in a submodule the run committed in, file by file: a reviewer is told the file, never only that the submodule moved.
        var tree = new TreeGit(git, store.ReadFolds(OrchestratorLayout.Of(context.Layout, place.Run))?.Submodules ?? []);
        var names = await tree.ListNamesChangedBetweenAsync(main, from, to, cancellationToken).ConfigureAwait(false);
        var changed = names.Where(name => name.IsUtf8).Select(name => name.Text).ToList();
        var outside = FoldWithin.Outside(changed, within, place.Directories, platform.PathComparison).ToHashSet(StringComparer.Ordinal);
        var paths = changed.Where(path => !outside.Contains(path)).Order(StringComparer.Ordinal).ToList();

        if (paths.Count == 0)
        {
            return new ReviewChange([], []);
        }

        var was = await tree.HeldAtAsync(main, from, paths, cancellationToken).ConfigureAwait(false);
        var made = await tree.HeldAtAsync(main, to, paths, cancellationToken).ConfigureAwait(false);
        var compared = await graph.CompareAsync(
            FlowGraphSyncs.RequestOf(context, place, $"{run.Spelling}:changes"),
            [.. paths.Select(path => new CodeFileSides(path, SideOf(tree, was, path), SideOf(tree, made, path)))],
            reach: true,
            cancellationToken).ConfigureAwait(false);

        var classes = (ReadOf(run, "classes") as JsonArray ?? []).Concat(ReadOf(run, "record") as JsonArray ?? [])
            .SelectMany(ReviewDelta.PathsOf)
            .ToHashSet(platform.PathComparison == StringComparison.Ordinal ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase);

        return ReviewChange.Of(compared, classes);

        static CodeFileSide SideOf(TreeGit tree, IReadOnlyDictionary<string, GitHeld> held, string path)
            => !held.TryGetValue(path, out var at) || at is { Blob: null, IsDirectory: false, Commit: null } || at.IsDirectory ? CodeFileSide.Nothing
                : tree.RepositoryOf(path) is { } submodule ? new CodeFileSide.Unread($"it is in the submodule '{submodule}'")
                : at.Blob is { } blob ? new CodeFileSide.Blob(blob)
                : new CodeFileSide.Unread("it is a submodule's commit");
    }

    /// <summary>What the engine read for <paramref name="key"/> where the step started; null where it read nothing.</summary>
    private static JsonNode? ReadOf(FlowStepRun run, string key)
        => run.Read is { } read && read.TryGetValue(key, out var value) && !value.IsMissing ? value.ToNode() : null;
}

/// <summary>What changed of a reviewed work since its last round, by the aspect it is of.</summary>
/// <param name="Concerns">Each file that changed what an aspect reads, by the aspect: the aspect and the file.</param>
/// <param name="Untold">Each file nothing tells the aspect of, with why.</param>
internal sealed record ReviewChange(IReadOnlyList<(string Aspect, string Path)> Concerns, IReadOnlyList<(string Path, string Why)> Untold)
{
    /// <summary>
    /// What <paramref name="compared"/> changed, by the aspect it is of. Its code by what the graph says changed of it, never by
    /// a file's name: a test file's is the tests', any other's correctness', and a declaration that came, went or says
    /// otherwise is the types' too. What a file says beside its code, and a document, are the comments'.
    /// </summary>
    /// <param name="compared">Each file, compared.</param>
    /// <param name="classed">Each home and site of a class of the work.</param>
    public static ReviewChange Of(CodebaseGraphCompared compared, IReadOnlySet<string> classed)
    {
        ArgumentNullException.ThrowIfNull(compared);
        ArgumentNullException.ThrowIfNull(classed);

        // A declaration whose code stands as it was and binds otherwise is another's change, met where that is.
        var code = (compared.Before?.Changes ?? []).Select(was => was.Change).Where(change => !change.Rebound).ToLookup(change => change.Path, StringComparer.Ordinal);
        var concerns = new List<(string Aspect, string Path)>();
        var untold = new List<(string Path, string Why)>();

        foreach (var file in compared.Files)
        {
            Work.Step();
            var path = file.Path;

            if (classed.Contains(path))
            {
                concerns.Add((ReviewDelta.Closure, path));
            }

            if (file.Documents && file.Uncompared is null)
            {
                concerns.Add((ReviewDelta.Comments, path));
                continue;
            }

            if (file.Beside)
            {
                concerns.Add((ReviewDelta.Comments, path));
            }

            if (file.Uncompared is { } why)
            {
                untold.Add((path, why));
            }
            else if (compared.Before is null)
            {
                untold.Add((path, compared.Unheld ?? "no codebase graph of the run lists it"));
            }
            else if (code[path].Any())
            {
                var test = compared.TestFiles.Contains(path);
                concerns.Add((test ? ReviewDelta.Tests : ReviewDelta.Correctness, path));

                if (!test && (file.Shapes || file.Nodes.Any(node => node.Kind == CodeNodeKinds.Type && code[path].Any(change => change.Id == node.Id))))
                {
                    concerns.Add((ReviewDelta.Types, path));
                }
            }
            else if (file.Own is (_, CodeFileChanges.Unlisted or CodeFileChanges.Binary) own)
            {
                untold.Add((path, CodeFileChanges.WhyOf(own.Kind, own.Change)));
            }
            else if (file.Writes || (!file.Beside && file.Own is not (_, CodeFileChanges.Layout)))
            {
                // A name bound otherwise, code no build compiles: no declaration tells it, whatever comment changed with it.
                untold.Add((path, "what changed is no declaration's code and no comment"));

                if (compared.TestFiles.Contains(path))
                {
                    concerns.Add((ReviewDelta.Tests, path));
                }
            }
        }

        return new ReviewChange(concerns, untold);
    }
}

/// <summary>
/// What each aspect of a review reads in a round, and how it is told: the one owner of both the answer of a
/// <c>review-delta</c> step (<see cref="Of"/>) and the text a reviewer reads of it (<see cref="Said"/>).
/// </summary>
internal static class ReviewDelta
{
    /// <summary>The aspect changed code goes to, and every change nothing tells the aspect of.</summary>
    public const string Correctness = "correctness";

    /// <summary>The aspect changed tests go to.</summary>
    public const string Tests = "tests";

    /// <summary>The aspect a changed type or header goes to.</summary>
    public const string Types = "types";

    /// <summary>The aspect changed comments and documents go to.</summary>
    public const string Comments = "comments";

    /// <summary>The aspect a changed home or site of a class, and a class reopened, go to.</summary>
    public const string Closure = "closure";

    /// <summary>What an aspect no step tells what it read is told.</summary>
    public const string Whole = "Read the whole of it.";

    /// <summary>Each finding of <paramref name="node"/>, a round's list; none where it is no list.</summary>
    /// <param name="node">What the round before gave.</param>
    public static IReadOnlyList<JsonObject> FindingsOf(JsonNode? node) => [.. (node as JsonArray ?? []).OfType<JsonObject>()];

    /// <summary>The home and the sites of <paramref name="node"/>, a planned class or an entry of a closing record, as a class's paths are read.</summary>
    /// <param name="node">The class.</param>
    public static IEnumerable<string> PathsOf(JsonNode? node)
        => node is not JsonObject entry ? []
            : (entry["sites"] as JsonArray ?? []).Prepend(entry["home"]).OfType<JsonObject>()
                .Select(at => ClassClosureReading.Text(at["path"])).OfType<string>()
                .Select(ClassClosureReading.PathOf);

    /// <summary>
    /// What a <c>review-delta</c> step answers. In a first round, and where the commit the last one was told at is gone, every
    /// aspect that runs is asked; else those the round before's findings and the change name. A finding of one that does not
    /// run goes to <see cref="Correctness"/>.
    /// </summary>
    /// <param name="first">Whether no round came before.</param>
    /// <param name="head">The commit it is told at.</param>
    /// <param name="aspects">Every aspect of the review.</param>
    /// <param name="classed">Whether the work declares a class: the closure aspect judges none where it does not, so it never runs.</param>
    /// <param name="findings">The findings of the round before.</param>
    /// <param name="change">What changed since the round before was told; null in a first round, and where that cannot be read any more.</param>
    /// <param name="read">The commit each aspect last read.</param>
    /// <param name="gone">Those of them this repository holds no more.</param>
    public static JsonObject Of(
        bool first,
        string head,
        IReadOnlyList<string> aspects,
        bool classed,
        IReadOnlyList<JsonObject> findings,
        ReviewChange? change,
        IReadOnlyDictionary<string, string> read,
        IReadOnlySet<string> gone)
    {
        var (asks, left) = (new JsonArray(), new JsonArray());

        // One that names no aspect of this review, or one that does not run, is checked by correctness, so none goes unchecked.
        var own = findings.ToLookup(finding => ClassClosureReading.Text(finding["aspect"]) is { } named && aspects.Contains(named, StringComparer.Ordinal) && Runs(named) ? named : Correctness, StringComparer.Ordinal);
        var reopened = findings.Any(finding => FindingRoutes.ClassOf(finding) == FindingRoutes.Reopened);
        var concerned = (change?.Concerns ?? []).ToLookup(concern => concern.Aspect, concern => concern.Path, StringComparer.Ordinal);

        foreach (var aspect in aspects)
        {
            if (!Runs(aspect))
            {
                left.Add(new JsonObject { ["aspect"] = aspect, ["why"] = "the work declares no class" });
                continue;
            }

            var why = new List<string>();

            if (own[aspect].Any())
            {
                why.Add("it reported what the work since answers");
            }

            if (aspect == Closure && reopened)
            {
                why.Add("a class of the work was reopened");
            }

            if (concerned[aspect].ToList() is { Count: > 0 } paths)
            {
                why.Add($"what changed is of it: {string.Join(", ", paths.Select(path => $"'{path}'"))}");
            }

            if (aspect == Correctness && change is { Untold.Count: > 0 })
            {
                why.Add($"nothing tells which aspect a change is of: {string.Join(", ", change.Untold.Select(untold => $"'{untold.Path}'"))}");
            }

            if (first)
            {
                why.Add("it is the first round");
            }
            else if (change is null)
            {
                why.Add("the commit the round before read is gone, so what changed since is not known");
            }

            if (why.Count == 0)
            {
                left.Add(new JsonObject { ["aspect"] = aspect, ["why"] = "it reported nothing in the round before, and nothing of it changed since" });
                continue;
            }

            var since = read.GetValueOrDefault(aspect);

            if (since is not null && gone.Contains(since))
            {
                why.Add($"the commit it last read, {since}, is gone, so it reads the whole");
                since = null;
            }

            asks.Add(new JsonObject
            {
                ["aspect"] = aspect,
                ["why"] = new JsonArray([.. why.Select(said => (JsonNode?)said)]),
                ["since"] = since,
                ["findings"] = new JsonArray([.. own[aspect].Select(finding => finding.Copy())]),
            });
        }

        return new JsonObject
        {
            ["first"] = first,
            ["commit"] = head,
            ["aspects"] = new JsonArray([.. asks.Select(asked => asked!["aspect"]!.Copy())]),
            ["asks"] = asks,
            ["left"] = left,
            ["untold"] = new JsonArray([.. (change?.Untold ?? []).Select(untold => (JsonNode?)$"'{untold.Path}': {untold.Why}")]),
            ["read"] = new JsonArray([.. aspects.Where(read.ContainsKey).Select(aspect => (JsonNode)new JsonObject { ["aspect"] = aspect, ["commit"] = read[aspect] })]),
        };

        bool Runs(string aspect) => classed || aspect != Closure;
    }

    /// <summary>What the reviewer of <paramref name="aspect"/> is to read, as <paramref name="told"/> says it.</summary>
    /// <param name="told">What the round's step answered (<see cref="Of"/>); null where it answered nothing.</param>
    /// <param name="aspect">The aspect.</param>
    public static string Said(JsonObject? told, string aspect)
    {
        if ((told?["asks"] as JsonArray ?? []).OfType<JsonObject>().FirstOrDefault(asked => ClassClosureReading.Text(asked["aspect"]) == aspect) is not { } ask)
        {
            return Whole;
        }

        var lines = new List<string>
        {
            ClassClosureReading.Text(ask["since"]) is { } since
                ? $"Your aspect was read before, at the commit `{since}`, and the rest of the work stands as it was reviewed there. Read what changed since: the `diff` from the commit whose `id` is `{since}` to the `ref` `HEAD`, with the item's paths in `paths` - and of the rest only what that reaches."
                : Whole,
        };

        if (told!["first"]?.GetValue<bool>() != true)
        {
            lines.Add($"Why your aspect is asked: {string.Join("; ", (ask["why"] as JsonArray ?? []).Select(ClassClosureReading.Text))}.");
        }

        if (ask["findings"] is JsonArray { Count: > 0 } findings)
        {
            lines.Add("What your aspect reported in the round before, which the work since is to answer. Check each in the code first, and report again each that still stands, as it stands now:");
            lines.Add(findings.ToText(AgentEnvelope.Written));
        }

        return string.Join("\n\n", lines);
    }
}
