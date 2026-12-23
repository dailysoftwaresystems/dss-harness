using System.Globalization;
using DssHarness.Core;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;

namespace DssHarness.Tests;

/// <summary>
/// What each step asks the run's ledger of its folds is found by an index kept beside the ledger and carried on by each of
/// its changes: the same answers as looking through the whole of it gives, at what the question's own folds cost, however
/// many the run made before.
/// </summary>
public sealed class FoldsFoundTests
{
    private const string Digest = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

    private static readonly DateTimeOffset At = new(2026, 12, 12, 12, 0, 0, TimeSpan.Zero);

    /// <summary>A run of no work item, in which each step stands for itself.</summary>
    private static readonly FlowItems Items = SpeltRun.ItemsOf(null, OrchestrationKit.Spelt);

    /// <summary>What is asked of the ledger for one step, each answer said as a text.</summary>
    public static TheoryData<string> Asked => [.. Questions.Keys];

    /// <summary>Each question a step asks of the ledger, by what asks it, of the step <c>mine</c>, its agent <c>a-mine</c> and the paths it folded.</summary>
    private static readonly Dictionary<string, Func<FlowFoldLedgerFile, string>> Questions = new(StringComparer.Ordinal)
    {
        ["what a commit owes"] = ledger => Said(FoldLedger.Owed(ledger, ["mine"])),
        ["what git ignores of a commit's folds"] = ledger => string.Join(' ', FoldLedger.IgnoredOf(ledger, ["mine"])),
        ["what the graph is owed"] = ledger => Said(FoldLedger.Ungraphed(ledger)),
        ["the folds of an agent"] = ledger => Said(ledger.FoldsOfAgent("a-mine")),
        ["the newest folds of an agent"] = ledger => Said(ledger.NewestFoldsOfAgent("a-mine").Take(1)),
        ["the folds of a step"] = ledger => Said(ledger.FoldsOfSteps("mine")),
        ["the folds an answer of git's changes"] = ledger => Said(ledger.FoldsMarkedOtherwise(["all.txt", "left-out.txt"], ["mine.txt"])),
        ["the fold that last changed a path"] = ledger => ledger.NewestFoldThatChanged("all.txt")?.Id ?? "none",
        ["the fold a path moved after"] = ledger => ledger.NewestFoldMovedAfter("all.txt", "a-mine") ?? "none",
        ["the sets a step left staged"] = ledger => string.Join(' ', ledger.StagedBy("commit").Select(commit => commit.Id)),
        ["the commit a step made last"] = ledger => ledger.NewestCommits("commit").FirstOrDefault()?.Id ?? "none",
        ["the folds of a work item"] = ledger => Said(ledger.FoldsOfWork(Items.Ids, ["mine"], ["a-mine"])),
        ["the moves of a work item"] = ledger => string.Join(' ', ledger.MovesOfWork(Items.Ids, ["mine"], ["a1"]).Select(move => move.Id)),
        ["the commits of a work item"] = ledger => string.Join(' ', FoldLedger.CommitsOf(ledger, Items, "mine", known: false)),
        ["the commit the run made last"] = ledger => ledger.NewestCommits().FirstOrDefault()?.Id ?? "none",
    };

    /// <summary>
    /// Each question costs the same after ten folds of other work items, each committed and in the graph, as after ten
    /// thousand: their folds are not looked at, nor their commits, nor the times their changes were taken in.
    /// </summary>
    /// <param name="question">The question.</param>
    [Theory]
    [MemberData(nameof(Asked))]
    public void AQuestionOfOneStep_CostsTheSame_HoweverManyFoldsTheRunMadeBefore(string question)
    {
        var few = Cost(10);

        Assert.Equal((few, few), (Cost(1_000), Cost(10_000)));
        Assert.InRange(few, 1, 60);

        long Cost(int others)
        {
            // Each entry read of the ledger's lists is a step, so a look through the whole of one counts as the work it is.
            var made = AfterOthers(others);
            var ledger = made with { Folds = Work.Looked(made.Folds), Commits = Work.Looked(made.Commits), Moves = Work.Looked(made.Moves) };
            var answer = Questions[question](ledger);

            return Work.Counted(() => Assert.Equal(answer, Questions[question](ledger)));
        }
    }

    /// <summary>
    /// A change of the ledger carries its index on at what the change's own entries cost: a fold made, then asked about, is
    /// told at the same cost after ten folds of others as after ten thousand.
    /// </summary>
    /// <param name="question">The question.</param>
    [Theory]
    [MemberData(nameof(Asked))]
    public void AChangeOfTheLedger_CarriesItsIndexOn_AtWhatItChanges(string question)
    {
        var few = Cost(10);

        Assert.Equal((few, few), (Cost(1_000), Cost(10_000)));

        long Cost(int others)
        {
            var ledger = AfterOthers(others);
            var next = FlowFoldEntry.IdOf(ledger.Folds.Count + 1);
            _ = Questions.Values.Select(asked => asked(ledger)).ToList();

            return Work.Counted(() => Questions[question](ledger.With(new FlowFoldChange([Settled(next, "mine", "a-mine", "all.txt", "new.txt")]))));
        }
    }

    /// <summary>
    /// The index answers as looking through the ledger whole does, whatever its entries come to and however it was made: as
    /// folds are intended, settled each way, taken by the graph and by commits, ignored and moved, at each change of a ledger
    /// whose index every change carried on, and of the same ledger read whole.
    /// </summary>
    [Fact]
    public void WhatTheIndexFinds_IsWhatLookingThroughTheWholeLedgerDoes_AtEachChange()
    {
        var chance = new Random(20_261_212);
        var carried = FlowFoldLedgerFile.Begun("r1");
        var kinds = new HashSet<string>(StringComparer.Ordinal);

        for (var change = 0; change < 600; change++)
        {
            if (Next(carried, chance) is not { } line)
            {
                continue;
            }

            Assert.Null(line.Problem(carried));
            carried = carried.With(line);
            var whole = new FlowFoldLedgerFile(1, "r1", [.. carried.Folds]) { Commits = [.. carried.Commits], Moves = [.. carried.Moves] };

            foreach (var ledger in new[] { carried, whole })
            {
                foreach (var step in (string[])["s1", "s2", "s3"])
                {
                    Assert.Equal(OwedPlainly(whole, step), Said(FoldLedger.Owed(ledger, [step])));
                    Assert.Equal(
                        string.Join(' ', whole.Folds.Where(fold => fold.Settled && fold.Instance == step).SelectMany(fold => fold.Paths).Where(path => path.Uncommitted && path.Ignored == true).Select(path => path.Path).Distinct()),
                        string.Join(' ', FoldLedger.IgnoredOf(ledger, [step])));
                    Assert.Equal(whole.Folds.Where(fold => fold.Instance == step), ledger.FoldsOfSteps(step));
                    Assert.Equal(whole.Commits.Where(commit => commit.Instance == step && commit.State == FlowCommitEntry.Staged), ledger.StagedBy(step));
                    Assert.Equal(whole.Commits.Where(commit => commit.Instance == step && commit.State == FlowCommitEntry.Committed).Reverse(), ledger.NewestCommits(step));
                }

                foreach (var (step, agent) in new[] { ("s1", "a2"), ("s2", "a1"), ("s3", "a3") })
                {
                    var works = whole.Folds.Where(fold => fold.Instance == step || fold.Agent == agent).ToList();
                    Assert.Equal(works, ledger.FoldsOfWork(Items.Ids, [step], [agent]));
                    Assert.Equal(whole.Moves.Where(move => move.Instance == step || move.Agent == agent), ledger.MovesOfWork(Items.Ids, [step], [agent]));
                    Assert.Equal(whole.Commits.Where(commit => commit.Folds.Any(id => works.Any(fold => fold.Id == id))), ledger.CommitsThatTook(works.Select(fold => fold.Id)));
                }

                foreach (var agent in (string[])["a1", "a2", "a3"])
                {
                    Assert.Equal(whole.Folds.Where(fold => fold.Agent == agent), ledger.FoldsOfAgent(agent));
                    Assert.Equal(whole.Folds.Where(fold => fold.Agent == agent).Reverse(), ledger.NewestFoldsOfAgent(agent));

                    foreach (var path in Paths)
                    {
                        Assert.Equal(
                            whole.Moves.LastOrDefault(move => move.After is not null && move.Paths.Contains(path) && (move.Instance is null || move.Agent == agent))?.After,
                            ledger.NewestFoldMovedAfter(path, agent));
                    }
                }

                foreach (var path in Paths)
                {
                    Assert.Equal(whole.Folds.LastOrDefault(fold => fold.Paths.Any(named => named.Path == path && fold.MayHaveChanged(named))), ledger.NewestFoldThatChanged(path));
                    Assert.Equal(whole.Folds.Where(fold => fold.Paths.Any(named => named.Path == path && named.Uncommitted && named.Ignored != true)), ledger.FoldsMarkedOtherwise([path], []));
                    Assert.Equal(whole.Folds.Where(fold => fold.Paths.Any(named => named.Path == path && named.Uncommitted && named.Ignored == true)), ledger.FoldsMarkedOtherwise([], [path]));
                }

                Assert.Equal(whole.Folds.Where(fold => fold.Settled && fold.Graphed != true), FoldLedger.Ungraphed(ledger));
                Assert.Equal(whole.Commits.Where(commit => commit.State == FlowCommitEntry.Committed).Reverse(), ledger.NewestCommits());
            }

            kinds.UnionWith(carried.Folds.Select(fold => fold.State).Concat(carried.Commits.Select(commit => commit.State)));
        }

        Assert.Equal([.. FlowFoldEntry.States.Concat(FlowCommitEntry.States).Order(StringComparer.Ordinal)], kinds.Order(StringComparer.Ordinal));
        Assert.NotEmpty(carried.Moves);
    }

    /// <summary>A ledger given other folds after it was asked answers by those it holds, never by the ones it was asked of before.</summary>
    [Fact]
    public void ALedgerGivenOtherFolds_AnswersByThoseItHolds()
    {
        var one = new FlowFoldLedgerFile(1, "r1", [Settled("f1", "s1", "a1", "a.txt")]);

        Assert.Equal(["f1"], FoldLedger.Ungraphed(one).Select(fold => fold.Id));

        var other = one with { Folds = [Settled("f1", "s1", "a1", "a.txt") with { Graphed = true }, Settled("f2", "s1", "a1", "b.txt")] };

        Assert.Equal(["f2"], FoldLedger.Ungraphed(other).Select(fold => fold.Id));
        Assert.Equal(["f1"], FoldLedger.Ungraphed(one).Select(fold => fold.Id));
    }

    /// <summary>
    /// An index whose entries are found by what something else says of them - the work items, by the run's instances - is made
    /// again for another that says otherwise, never answered by what the first said.
    /// </summary>
    [Fact]
    public void AnIndexReadByAnother_AnswersByWhatThatOneSays()
    {
        IReadOnlyList<string> held = ["a", "bb", "cc"];
        var (lengths, signs) = (new object(), new object());
        var kept = new KeptIndex<string, int>();

        Assert.Equal(["bb", "cc"], kept.Of(held, text => [text.Length], lengths).Of([2]));
        Assert.Equal(["a"], kept.Of(held, text => [-text.Length], signs).Of([-1]));
        Assert.Same(kept.Of(held, text => [-text.Length], signs), kept.Of(held, text => [0], signs));
    }

    /// <summary>
    /// What an index keeps beside a record is one whole behind one reference: the index, the list it is to find and the
    /// entries not read yet are never parts a question reads one by one while another that asks at once replaces them - so
    /// what is kept holds one field, and nothing of what that field names is set once it is made. Red where any of them is a
    /// field of its own, which two askers race on: one's changed places read as the other lets them go.
    /// </summary>
    [Fact]
    public void WhatAnIndexKeeps_IsOneWholeBehindOneReference_WhichNothingChangesOnceMade()
    {
        const System.Reflection.BindingFlags Held = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
        var kept = Assert.Single(typeof(KeptIndex<string, int>).GetFields(Held)).FieldType;

        Assert.True(kept.IsClass, kept.ToString());
        Assert.Equal(["Changed", "Index", "Now"], kept.GetProperties(Held).Where(part => part.Name != "EqualityContract").Select(part => part.Name).Order(StringComparer.Ordinal));
        Assert.All(kept.GetFields(Held), part => Assert.True(part.IsInitOnly, part.Name));
    }

    /// <summary>
    /// A question asked, or a change made, while another question is still reading the entries a change left answers by its
    /// own list: here the first question's own reader of keys asks the same index again and carries it on as it reads the
    /// changed entry - and each answer, the one carried on among them, is what its list read whole gives.
    /// </summary>
    [Fact]
    public void AnIndexAskedAndCarriedOnWhileAnotherQuestionReadsIt_AnswersEachByItsOwnList()
    {
        IReadOnlyList<string> first = ["a", "bb"];
        IReadOnlyList<string> second = ["a", "bb", "cc"];
        IReadOnlyList<string> third = ["a", "bb", "cc", "dd"];
        var (within, carried, reading) = ((IReadOnlyList<string>?)null, new KeptIndex<string, int>(), false);
        var asked = new KeptIndex<string, int>();

        // Read by what asks again, so the reading of the changed entry meets a question and a change of the same index.
        Assert.Equal(["bb"], asked.Of(first, Asking).Of([2]));
        asked = asked.With(first, second, [2]);
        reading = true;

        Assert.Equal(["bb", "cc"], asked.Of(second, Asking).Of([2]));
        Assert.Equal(["bb", "cc"], within);
        Assert.Equal(["bb", "cc", "dd"], carried.Of(third, Length).Of([2]));
        Assert.Equal(["bb", "cc"], asked.Of(second, Length).Of([2]));

        static IEnumerable<int> Length(string text) => [text.Length];

        IEnumerable<int> Asking(string text)
        {
            if (reading)
            {
                reading = false;
                carried = asked.With(second, third, [3]);
                within = asked.Of(second, Length).Of([2]);
            }

            return Length(text);
        }
    }

    /// <summary>What a ledger was asked is no part of it: one that was asked and one that was not are the same ledger, and are written the same.</summary>
    [Fact]
    public void WhatALedgerWasAsked_IsNoPartOfIt()
    {
        var asked = new FlowFoldLedgerFile(1, "r1", [Settled("f1", "s1", "a1", "a.txt")]);
        var not = asked with { Run = "r1" };

        _ = Questions.Values.Select(question => question(asked)).ToList();

        Assert.Equal(not, asked);
        Assert.Equal(not.GetHashCode(), asked.GetHashCode());
        Assert.Equal(System.Text.Json.JsonSerializer.Serialize(not), System.Text.Json.JsonSerializer.Serialize(asked));
    }

    private static readonly string[] Paths = ["p1.txt", "p2.txt", "p3.txt", "p4.txt"];

    /// <summary>
    /// The ledger of a run in which <paramref name="others"/> work items each folded a file of its own and one they all
    /// change, the graph and a commit having taken both, and took that one in again, and one they all change that git
    /// ignores, which no commit took, before the step <c>mine</c> folded each of the two and a file of its own git ignored.
    /// </summary>
    private static FlowFoldLedgerFile AfterOthers(int others)
    {
        var ledger = FlowFoldLedgerFile.Begun("r1");

        for (var n = 1; n <= others; n++)
        {
            var (fold, commit, agent) = (FlowFoldEntry.IdOf(n), FlowCommitEntry.IdOf(n), string.Create(CultureInfo.InvariantCulture, $"a{n}"));
            var settled = Settled(fold, string.Create(CultureInfo.InvariantCulture, $"items[{n}].fold"), agent, "all.txt", string.Create(CultureInfo.InvariantCulture, $"src/{n}.txt"), "left-out.txt");

            ledger = ledger.With(new FlowFoldChange(
                [settled with { Graphed = true, Paths = [.. settled.Paths.Select(path => path.Path == "left-out.txt" ? path with { Ignored = true } : path with { Committed = commit })] }],
                [Commit(commit, string.Create(CultureInfo.InvariantCulture, $"items[{n}].commit"), [fold], "all.txt") with { State = FlowCommitEntry.Committed, SettledAt = At, Sha = Digest[..40] }],
                [new FlowOwnMove(FlowOwnMove.IdOf(n), "refresh", agent, At, fold, ["all.txt"])]));
        }

        var mine = FlowFoldEntry.IdOf(others + 1);
        var owing = Settled(mine, "mine", "a-mine", "all.txt", "mine.txt", "left-out.txt");

        return ledger.With(new FlowFoldChange(
            [owing with { Paths = [owing.Paths[0], owing.Paths[1] with { Ignored = true }, owing.Paths[2]] }],
            [
                Commit(FlowCommitEntry.IdOf(others + 1), "commit", [mine], "all.txt") with { State = FlowCommitEntry.Committed, SettledAt = At, Sha = Digest[..40] },
                Commit(FlowCommitEntry.IdOf(others + 2), "commit", [mine], "all.txt"),
            ],
            [new FlowOwnMove(FlowOwnMove.IdOf(others + 1), null, "a1", At, mine, ["all.txt"])]));
    }

    /// <summary>A change that may follow <paramref name="ledger"/>, of what a run writes; null where the kind drawn has nothing to change.</summary>
    private static FlowFoldChange? Next(FlowFoldLedgerFile ledger, Random chance)
    {
        var step = $"s{chance.Next(1, 4)}";
        var agent = $"a{chance.Next(1, 4)}";
        string[] paths = [.. Paths.Where(_ => chance.Next(2) == 0)];
        paths = paths.Length == 0 ? [Paths[0]] : paths;
        var unsettled = ledger.Folds.LastOrDefault(fold => fold.State is FlowFoldEntry.Intended or FlowFoldEntry.Writing or FlowFoldEntry.Written);
        var staged = ledger.Commits.LastOrDefault(commit => commit.State == FlowCommitEntry.Staged);

        FlowFoldPath Left(FlowFoldPath path) => chance.Next(4) == 0 ? path with { Left = path.Before, Changed = false } : path with { Left = Digest, Changed = true };

        switch (chance.Next(9))
        {
            case 0 or 1:
                return new([
                    new FlowFoldEntry(FlowFoldEntry.IdOf(ledger.Folds.Count + 1), step, 1, "fold", agent, FlowFoldEntry.Intended, At, [.. paths.Select(path => new FlowFoldPath(path, "written", null))], [], RecordsWrite: chance.Next(3) == 0 ? null : true),
                ]);
            case 2 or 3 when unsettled is { State: FlowFoldEntry.Intended } intended:
                return new([
                    chance.Next(4) switch
                    {
                        0 => intended with { State = FlowFoldEntry.Refused, SettledAt = At },
                        1 => intended with { State = FlowFoldEntry.Interrupted, SettledAt = At, ReadFromTree = true, Paths = [.. intended.Paths.Select(Left)] },
                        2 => intended with { State = "stopped", SettledAt = At, Paths = [.. intended.Paths.Select(path => path with { Left = path.Before, Changed = false })] },
                        _ => intended with { State = FlowFoldEntry.Writing, RecordsWrite = true },
                    },
                ]);
            case 2 or 3 when unsettled is { State: FlowFoldEntry.Writing } writing:
                return new([writing with { State = FlowFoldEntry.Written, SettledAt = At, Paths = [.. writing.Paths.Select(Left)] }]);
            case 2 or 3 when unsettled is { } written:
                return new([written with { State = chance.Next(3) == 0 ? FlowFoldEntry.Failed : FlowFoldEntry.Applied }]);
            case 4 when FoldLedger.Ungraphed(ledger) is { Count: > 0 } ungraphed:
                return new([.. ungraphed.Where(_ => chance.Next(2) == 0).DefaultIfEmpty(ungraphed[0]).Select(fold => fold with { Graphed = true })]);
            case 5 when ledger.FoldsMarkedOtherwise(paths, paths) is { Count: > 0 } owing:
                return new(Commits: [Commit(FlowCommitEntry.IdOf(ledger.Commits.Count + 1), step, [.. owing.Select(fold => fold.Id)], paths)]);
            case 6 when staged is not null:
                var taken = staged.Folds.Select(id => ledger.Of(id)!).ToList();

                return chance.Next(4) == 0
                    ? new(Commits: [staged with { State = FlowCommitEntry.Unstaged, SettledAt = At }])
                    : new(
                        [.. taken.Select(fold => fold with { Paths = [.. fold.Paths.Select(path => path.Owed && staged.Paths.Any(of => of.Path == path.Path) ? path with { Committed = staged.Id } : path)] })],
                        [staged with { State = FlowCommitEntry.Committed, SettledAt = At, Sha = Digest[..40] }]);
            case 7 when ledger.FoldsMarkedOtherwise(paths, paths) is { Count: > 0 } asked:
                return new([.. asked.Select(fold => fold with { Paths = [.. fold.Paths.Select(path => path.Uncommitted && paths.Contains(path.Path) ? path with { Ignored = path.Ignored == true ? null : true } : path)] })]);
            case 8:
                return new(Moves: [new FlowOwnMove(FlowOwnMove.IdOf(ledger.Moves.Count + 1), chance.Next(3) == 0 ? null : step, agent, At, ledger.Folds is [.., var last] ? last.Id : null, paths)]);
            default:
                return null;
        }
    }

    /// <summary>What a commit of the step <paramref name="step"/>'s folds owes, told by looking through every fold of <paramref name="ledger"/> for each path.</summary>
    private static string OwedPlainly(FlowFoldLedgerFile ledger, string step)
    {
        var ours = ledger.Folds.Where(fold => fold.Instance == step).ToList();
        var paths = ours.Where(fold => fold.Settled).SelectMany(fold => fold.Paths).Where(path => path.Owed).Select(path => path.Path).Distinct().ToList();

        return Said(new FoldOwed(
            [
                .. paths.Select(path =>
                {
                    var naming = ledger.Folds.Where(fold => fold.Settled).SelectMany(fold => fold.Paths.Where(named => named.Path == path).Select(named => (Fold: fold, Path: named))).ToList();
                    var owing = naming.Where(named => named.Path.Owed).ToList();

                    return new FoldOwedPath(path, naming[^1].Path.Left, owing[0].Path.Before, naming[^1].Fold.Instance, [.. owing.Select(named => named.Fold.Id)]);
                }),
            ],
            [.. ours.Where(fold => fold.Settled).SelectMany(fold => fold.Paths).Where(path => path.Uncommitted && path.Ignored == true).Select(path => path.Path).Distinct()],
            [.. ours.Where(fold => fold.Unsettled)]));
    }

    private static FlowFoldEntry Settled(string id, string instance, string agent, params string[] paths)
        => new(id, instance, 1, "fold", agent, FlowFoldEntry.Applied, At, [.. paths.Select(path => new FlowFoldPath(path, "written", null, Digest, Changed: true))], [], SettledAt: At);

    private static FlowCommitEntry Commit(string id, string instance, IReadOnlyList<string> folds, params string[] paths)
        => new(id, instance, 1, FlowCommitEntry.Staged, null, [.. paths.Select(path => new FlowCommitPath(path, Digest))], folds, At);

    private static string Said(IEnumerable<FlowFoldEntry> folds) => string.Join(' ', folds.Select(fold => fold.Id));

    private static string Said(FoldOwed owed)
        => $"{string.Join("; ", owed.Paths.Select(path => $"{path.Path} {path.Digest} {path.Before} {path.LeftBy} {string.Join(',', path.Folds)}"))} | {string.Join(' ', owed.Ignored)} | {Said(owed.Unsettled)}";
}
