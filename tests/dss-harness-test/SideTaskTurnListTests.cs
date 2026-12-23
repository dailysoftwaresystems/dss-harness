using DssHarness.Core.Agents;
using DssHarness.Core.Agents.SideTasks;

namespace DssHarness.Tests;

/// <summary>
/// A side-task's turns as its work holds them (<see cref="SideTaskTurnList"/>): a value a turn is added to, or its last
/// written over, in a step whatever its length, each value holding what it held however the turns go on after it.
/// </summary>
public sealed class SideTaskTurnListTests
{
    /// <summary>
    /// A chat's turns, each added and then written over as its launch's ending is said of it, take one step for each turn
    /// added and each read however many there are, and read back each as it was last written: work linear in the turns,
    /// never a copy of them at an add. Red where an add copies the turns before it (SideTaskTurnList.Add).
    /// </summary>
    [Fact]
    public void TurnsAddedAndWrittenOver_TakeAStepEach_LinearInTheirCount()
    {
        LinearWork.Holds(
            count => () =>
            {
                var list = SideTaskTurnList.Empty();
                var written = new List<SideTaskTurn>();

                for (var at = 0; at < count; at++)
                {
                    list = list.Add(Turn(at));
                    var over = list[^1] with { Status = AgentRunStatus.Completed };
                    list = list.WithLast(over);
                    written.Add(over);
                }

                Assert.Equal(count, list.Count);
                Must.Hold(written.Select((turn, at) => ReferenceEquals(turn, list[at])).All(same => same), $"a turn of {count} reads back as it was last written");
            },
            10,
            "the steps of adding turns and writing each over");
    }

    /// <summary>
    /// A chat's record looked at by the keeping at each of its turns - the turns from the first that keeping has not looked
    /// at on, as a write looks (SideTaskStore.Write) - takes a step for each turn added and each turn looked at, however long
    /// the chat: each keeping reads only its own turns by their place, never every turn before them walked past, so keeping
    /// a chat is linear in its turns. Red where the turns looked at are reached by walking past every earlier one, as a
    /// skip over the list does (SideTaskRecord.ProblemsFrom).
    /// </summary>
    [Fact]
    public void AChatsRecordLookedAtByTheKeepingAtEachTurn_TakesAStepForEachTurn_LinearInItsTurns()
    {
        LinearWork.Holds(
            count => () =>
            {
                var record = new SideTaskRecord("linear", DateTimeOffset.UnixEpoch);
                var turns = SideTaskTurnList.Empty();

                for (var at = 0; at < count; at++)
                {
                    turns = turns.Add(Turn(at));
                    record = record with { Turns = turns };
                    Assert.Empty(record.ProblemsFrom(at));
                }

                Assert.Equal(count, record.Turns.Count);
            },
            10,
            "the steps of looking at a chat's record at each of its turns");
    }

    /// <summary>
    /// Each value holds what it held however the turns go on after it: the one a keeping took keeps the last turn as it
    /// stood, written over since, and one added to after another was made past it holds its own turns, the other's left as
    /// they were. Red where an add writes over a place a value made before it reads (SideTaskTurnList.Add).
    /// </summary>
    [Fact]
    public void AValue_HoldsWhatItHeld_HoweverTheTurnsGoOnAfterIt()
    {
        var (first, second, third, fourth) = (Turn(1), Turn(2), Turn(3), Turn(4));
        var secondOver = second with { Status = AgentRunStatus.Completed };

        var kept = SideTaskTurnList.Empty().Add(first).Add(second);
        var written = kept.WithLast(secondOver);
        var goneOn = kept.Add(third);
        var branched = written.Add(fourth);

        Assert.Equal(new[] { first, second }, kept);
        Assert.Same(second, kept[1]);
        Assert.Same(secondOver, written[1]);
        Assert.Equal((3, true, true), (goneOn.Count, ReferenceEquals(second, goneOn[1]), ReferenceEquals(third, goneOn[2])));
        Assert.Equal((3, true, true), (branched.Count, ReferenceEquals(secondOver, branched[1]), ReferenceEquals(fourth, branched[2])));
        Assert.Same(first, branched[0]);
    }

    /// <summary>A list of no turn has no place to read and no last turn to write over.</summary>
    [Fact]
    public void AListOfNoTurn_RefusesAPlaceAndALastTurn()
    {
        var none = SideTaskTurnList.Empty();

        Assert.Equal(
            "A list of no turn has no last turn to write over.",
            Assert.Throws<InvalidOperationException>(() => none.WithLast(Turn(0))).Message);
        Assert.Throws<ArgumentOutOfRangeException>(() => none[0]);
    }

    /// <summary>A turn as a strict read takes it (<see cref="SideTaskTurn.Problem"/>), its policy said among the rest.</summary>
    /// <param name="at">Its minute after the epoch, and its turns.</param>
    private static SideTaskTurn Turn(int at)
        => new(DateTimeOffset.UnixEpoch.AddMinutes(at), "claude-api", "anthropic", "claude-opus", Turns: at, Policy: "default");
}
