using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Output;
using DssHarness.Core.Repository;
using DssHarness.Core.Runs;
using DssHarness.Core.Testing.Shards;

namespace DssHarness.Tests;

/// <summary>How a command a host serves for another machine asks that machine something, and waits for its answer.</summary>
public sealed class HostAsksTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// A question is told at once, and again every minute until it is answered, so one lost on the way is only late: by its
    /// own answer alone, and by the first.
    /// </summary>
    [Fact]
    public async Task AQuestion_IsToldAgainEveryMinute_UntilItHasItsOwnAnswer()
    {
        var kit = new Kit();
        var asking = kit.Asks.AskAsync("kind", "question", "text", Token);

        Assert.Equal([("kind", "text")], kit.Noted());

        await kit.Clock.WaitingAsync().WaitAsync(ClockDrive.Within, Token);
        kit.Clock.Advance(HostAsks.ToldAgainEvery - TimeSpan.FromSeconds(1));
        Assert.Single(kit.Noted());

        kit.Clock.Advance(TimeSpan.FromSeconds(1));
        await kit.Clock.WaitingAsync().WaitAsync(ClockDrive.Within, Token);
        Assert.Equal([("kind", "text"), ("kind", "text")], kit.Noted());

        kit.Answers.Take("another", "another's answer");
        Assert.False(asking.IsCompleted);

        kit.Answers.Take("question", "its answer");
        kit.Answers.Take("question", "a later one");

        Assert.Equal("its answer", await asking.WaitAsync(ClockDrive.Within, Token));
        Assert.Equal(2, kit.Noted().Count);
    }

    /// <summary>A question is waited for until the command that asks it is stopped; one nobody could answer is refused.</summary>
    [Fact]
    public async Task AQuestionThatIsStopped_WaitsNoMore_AndACommandNobodyDispatchedHasNobodyToAsk()
    {
        var kit = new Kit();
        using var stopping = new CancellationTokenSource();
        var asking = kit.Asks.AskAsync("kind", "question", "text", stopping.Token);

        await stopping.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => asking.WaitAsync(ClockDrive.Within, Token));

        await Assert.ThrowsAsync<InvalidOperationException>(() => new Kit(typed: true).Asks.AskAsync("kind", "question", "text", Token));
    }

    /// <summary>
    /// How many shards may run is asked with the process that asks, and once the answer lets some run, that none does any
    /// more is told once, as it is disposed, however often that is.
    /// </summary>
    [Fact]
    public async Task ShardsThatAreLetRun_AreToldToHaveEndedOnce()
    {
        var kit = new Kit();
        var asking = ShardsNote.AskAsync(kit.Asks, 3, Token);
        var ask = ShardsNote.Read(Assert.Single(kit.Noted()).Text)!;

        Assert.Equal(((int?)3, kit.Asks.Agent), (ask.Shards, ask.Agent));

        kit.Answers.Take(ask.Ask, new ShardsLet(2).Write());

        var granted = await asking.WaitAsync(ClockDrive.Within, Token);

        Assert.Equal((2, null), (granted.Count, granted.Refusal));
        Assert.Single(kit.Noted());

        granted.Dispose();
        granted.Dispose();

        Assert.Equal([(ShardsNote.Kind, ask.Write()), (ShardsNote.Kind, new ShardsNote(ask.Ask).Write())], kit.Noted());
    }

    /// <summary>
    /// Where none is to run - they were refused, the answer cannot be read, or the wait for it was stopped - that none runs
    /// is told at once, so that nothing is held for them.
    /// </summary>
    [Theory]
    [InlineData("""{"refused":"none is free"}""", "none is free")]
    [InlineData("two", "the machine that dispatched the leg did not say how many of its shards may run at once, but 'two'")]
    [InlineData(null, null)]
    public async Task WhereNoShardIsToRun_ThatIsToldAtOnce(string? answer, string? refusal)
    {
        var kit = new Kit();
        using var stopping = new CancellationTokenSource();
        var asking = ShardsNote.AskAsync(kit.Asks, 3, stopping.Token);
        var ask = ShardsNote.Read(Assert.Single(kit.Noted()).Text)!;

        if (answer is null)
        {
            await stopping.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => asking.WaitAsync(ClockDrive.Within, Token));
        }
        else
        {
            kit.Answers.Take(ask.Ask, answer);

            using var granted = await asking.WaitAsync(ClockDrive.Within, Token);

            Assert.Equal((0, refusal), (granted.Count, granted.Refusal));
        }

        Assert.Equal([(ShardsNote.Kind, ask.Write()), (ShardsNote.Kind, new ShardsNote(ask.Ask).Write())], kit.Noted());
    }

    /// <summary>
    /// A place the walk could not see past that the machine that dispatched the leg met holding what it was asked for is
    /// raised here as it met it - the same place, in the same words - never given as a refusal, and that none runs is told at
    /// once. Red where the answer's place is read as a refusal, or not raised (ShardsLet.Read, ShardsNote.AskAsync).
    /// </summary>
    [Fact]
    public async Task APlaceTheAnswerCarries_IsRaisedHere_AndThatNoneRunsIsToldAtOnce()
    {
        var kit = new Kit();
        var untold = new UntoldPathException(Path.Combine(Path.GetTempPath(), "slots.json"), Path.GetTempPath(), UntoldPast.Why);
        var asking = ShardsNote.AskAsync(kit.Asks, 1, "build", atOnce: true, why: null, Token);
        var ask = ShardsNote.Read(Assert.Single(kit.Noted()).Text)!;

        kit.Answers.Take(ask.Ask, new ShardsLet(Untold: UntoldPlace.Of(untold)).Write());

        var raised = await Assert.ThrowsAsync<UntoldPathException>(() => asking.WaitAsync(ClockDrive.Within, Token));

        Assert.Equal((untold.Path, untold.Place, untold.Why, untold.Message), (raised.Path, raised.Place, raised.Why, raised.Message));
        Assert.Equal([(ShardsNote.Kind, ask.Write()), (ShardsNote.Kind, new ShardsNote(ask.Ask).Write())], kit.Noted());
    }

    /// <summary>Two asks are never one: each is told from any other, so neither is given the other's answer.</summary>
    [Fact]
    public async Task EachAskForShards_IsItsOwn()
    {
        var kit = new Kit();
        Task<ShardGrant>[] asking = [ShardsNote.AskAsync(kit.Asks, 3, Token), ShardsNote.AskAsync(kit.Asks, 3, Token)];
        var asks = kit.Noted().Select(note => ShardsNote.Read(note.Text)!.Ask).ToList();

        Assert.Equal(2, asks.Distinct().Count());
        Assert.All(asks, ask => Assert.DoesNotContain(' ', ask));

        kit.Answers.Take(asks[1], new ShardsLet(1).Write());

        using var granted = await asking[1].WaitAsync(ClockDrive.Within, Token);

        Assert.False(asking[0].IsCompleted);
    }

    /// <summary>A command another machine dispatched, or one typed here, on a clock the test moves, and the notes it writes.</summary>
    private sealed class Kit
    {
        private const string Nonce = "nonce";

        private readonly StringWriter _lines = new();

        public Kit(bool typed = false)
        {
            var origin = typed ? CommandOrigin.Typed : CommandOrigin.Served(Dispatch.Of(new HostAgentRequest { Kind = HostAgentRequestKind.Run, Nonce = Nonce }, Answers));

            Asks = new HostAsks(
                origin,
                new HostNotes(origin, new ConsoleHarnessOutput(new StringWriter(), _lines, verbose: false)),
                new HarnessFactory().Identity,
                Clock);
        }

        public HostAnswers Answers { get; } = new();

        public TimerClock Clock { get; } = new();

        public HostAsks Asks { get; }

        /// <summary>Each note written, whole, as the machine that dispatched the command reads it.</summary>
        public IReadOnlyList<(string Kind, string Text)> Noted()
        {
            var noted = new List<(string, string)>();
            var lines = new HostAgentLines(Nonce, (kind, text) => noted.Add((kind, text)));

            Assert.All(_lines.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries), line => Assert.False(lines.Error(line.TrimEnd('\r'))));

            return noted;
        }
    }
}
