using System.Threading.Channels;
using DssHarness.Core.Execution;
using DssHarness.Core.Hosts;
using DssHarness.Core.Runs;
using DssHarness.Core.Testing.Shards;

namespace DssHarness.Tests;

/// <summary>
/// What the process that runs a leg on another machine is answered as it asks how many of the leg's shards may run at once,
/// and how long what lets them run is held here.
/// </summary>
public sealed class DispatchedShardsTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// An ask is answered once what lets its shards run is held, and never before, with how many that lets run. It is given
    /// back as soon as its process says that none of them runs any more, while its command goes on.
    /// </summary>
    [Fact]
    public async Task AnAsk_IsAnsweredOnceWhatItNeedsIsHeld_WhichIsGivenBackOnceItsShardsHaveEnded()
    {
        var kit = new Kit();
        var others = await kit.Turns.TakeAsync(3, null, Token);

        kit.Ask(2);
        Assert.Equal(2, await kit.HoldsAsync());
        Assert.False(kit.Answered);

        others.KeepOnly(1);
        Assert.Equal(("ask", new ShardsLet(2)), await kit.AnswerAsync());
        Assert.False(ShardTurnsTests.AnyLeft(kit.Turns));

        kit.Ended();

        using (var back = await kit.Turns.TakeAsync(2, null, Token).WaitAsync(Kit.Within, Token))
        {
            Assert.Equal(2, back.Count);
        }

        await kit.Shards.EndedAsync();
        kit.Shards.ThrowIfFailed();
    }

    /// <summary>
    /// A wait for a turn that still waits as an ask's shards end is handed one of the turns they give back, and holds it
    /// until it is disposed, though it is stopped at once: a stop heard too late gives nothing back. So the next to ask finds
    /// one fewer - which is why a look for a free turn never waits: one that waited where none was free, and was stopped as
    /// it said so, left such a wait behind.
    /// </summary>
    [Fact]
    public async Task AWaitLeftWaiting_TakesATurnAnAskGivesBack_UntilItIsDisposed()
    {
        var kit = new Kit();
        var others = await kit.Turns.TakeAsync(3, null, Token);

        kit.Ask(2);
        Assert.Equal(2, await kit.HoldsAsync());

        others.KeepOnly(1);
        Assert.Equal(("ask", new ShardsLet(2)), await kit.AnswerAsync());

        // None is free, so it waits; and it is stopped only once a turn the ask gives back has reached it. A look that waited
        // met this now and then - its wait still there as the turns came back, its stop not yet heard - and here every time.
        using var stopping = new CancellationTokenSource();
        var left = kit.Turns.TakeAsync(1, null, stopping.Token);

        Assert.False(left.IsCompleted);

        kit.Ended();

        var lost = await left.WaitAsync(Kit.Within, Token);

        await stopping.CancelAsync();

        using (var back = await kit.Turns.TakeAsync(2, null, Token).WaitAsync(Kit.Within, Token))
        {
            Assert.Equal((1, 1), (lost.Count, back.Count));
        }

        lost.Dispose();

        using (var back = kit.Turns.TryTake(2))
        {
            Assert.Equal(2, back?.Count);
        }

        await kit.Shards.EndedAsync();
        kit.Shards.ThrowIfFailed();
    }

    /// <summary>
    /// An ask told again is the same one: it is held for once, and it is answered again as it was where it has been, its
    /// first answer having been lost. One that still waits is answered once.
    /// </summary>
    [Fact]
    public async Task AnAskToldAgain_IsHeldForOnce_AndAnsweredAgainAsItWas()
    {
        var kit = new Kit();
        var others = await kit.Turns.TakeAsync(3, null, Token);

        kit.Ask(3);
        kit.Ask(3);
        Assert.Equal(3, await kit.HoldsAsync());

        others.Dispose();
        Assert.Equal(("ask", new ShardsLet(3)), await kit.AnswerAsync());

        kit.Ask(3);
        Assert.Equal(("ask", new ShardsLet(3)), await kit.AnswerAsync());
        Assert.Equal((false, 1), (kit.Answered, kit.Asked));

        kit.Ended();
        await kit.Shards.EndedAsync().WaitAsync(Kit.Within, Token);
        Assert.True(ShardTurnsTests.AnyLeft(kit.Turns));
    }

    /// <summary>
    /// Everything held for a command is given back once it has finished, whatever it said, and an ask of its that still
    /// waits is answered no more. A command started once more asks anew, and is answered.
    /// </summary>
    [Fact]
    public async Task OnceACommandHasFinished_NothingIsHeldForIt_AndOneStartedOnceMoreIsAnswered()
    {
        var kit = new Kit();

        kit.Ask(3, "first");
        Assert.Equal(("first", new ShardsLet(3)), await kit.AnswerAsync());

        kit.Ask(3, "waits");
        Assert.Equal((3, 3), (await kit.HoldsAsync(), await kit.HoldsAsync()));

        kit.Shards.CommandFinished();
        kit.Ask(1, "again");
        Assert.Equal(("again", new ShardsLet(1)), await kit.AnswerAsync());

        kit.Shards.CommandFinished();
        await kit.Shards.EndedAsync().WaitAsync(Kit.Within, Token);

        using var back = await kit.Turns.TakeAsync(3, null, Token);

        Assert.Equal((false, 3), (kit.Answered, back.Count));
    }

    /// <summary>
    /// Where nobody heard that shards let run have ended - the connection was lost, the run was stopped - what they run by
    /// is held until the process that asked is known to have ended, however long that takes.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhereNobodyHeardThatShardsHaveEnded_WhatTheyRunByIsHeld_UntilTheirProcessHas(bool stopped)
    {
        using var stopping = new CancellationTokenSource();
        var gone = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var waitedFor = new List<HostProcess>();
        var kit = new Kit(
            agent =>
            {
                waitedFor.Add(agent);
                return gone.Task;
            },
            stopping.Token);

        kit.Ask(3);
        await kit.AnswerAsync();

        if (stopped)
        {
            await stopping.CancelAsync();
        }

        var ended = kit.Shards.EndedAsync();

        Assert.Equal([AskingHost.Agent], waitedFor);
        Assert.False(ended.IsCompleted);
        Assert.False(ShardTurnsTests.AnyLeft(kit.Turns));

        gone.SetResult();
        await ended.WaitAsync(Kit.Within, Token);

        Assert.True(ShardTurnsTests.AnyLeft(kit.Turns));
        kit.Shards.ThrowIfFailed();
    }

    /// <summary>
    /// Where none of the leg's shards runs, or may, nothing is waited for as its dispatch ends: not where it asked nothing
    /// or still waits, whose wait is stopped, nor where its asks ended, its command finished, or none was let run.
    /// </summary>
    [Theory]
    [InlineData("nothing")]
    [InlineData("waits")]
    [InlineData("ended")]
    [InlineData("finished")]
    [InlineData("refused")]
    public async Task WhereNoShardMayRun_NoProcessIsWaitedFor_AsTheDispatchEnds(string what)
    {
        var kit = new Kit(_ => throw new InvalidOperationException("No process was to be waited for."));
        var others = what == "waits" ? await kit.Turns.TakeAsync(3, null, Token) : null;

        if (what == "refused")
        {
            kit.Hold = (asked, _) =>
            {
                var held = new ShardsHeld(asked);

                Assert.False(held.Took(Admission.Refused(new AdmissionFact(false, 0), "none is free")));
                return Task.FromResult(held);
            };
        }

        if (what != "nothing")
        {
            kit.Ask(3);
            Assert.Equal(3, await kit.HoldsAsync());
        }

        if (what is "ended" or "finished" or "refused")
        {
            Assert.Equal(("ask", what == "refused" ? new ShardsLet(Refused: "none is free") : new ShardsLet(3)), await kit.AnswerAsync());
        }

        if (what == "ended")
        {
            kit.Ended();
        }
        else if (what == "finished")
        {
            kit.Shards.CommandFinished();
        }

        await kit.Shards.EndedAsync().WaitAsync(Kit.Within, Token);
        others?.Dispose();

        using var back = await kit.Turns.TakeAsync(3, null, Token);

        Assert.Equal((false, 3), (kit.Answered, back.Count));
        kit.Shards.ThrowIfFailed();
    }

    /// <summary>
    /// Where the leg's machine cannot be asked whether its process has ended, what is held for the leg ends with its
    /// dispatch.
    /// </summary>
    [Fact]
    public async Task WhereItsMachineCannotBeAsked_WhatIsHeldEndsWithTheDispatch()
    {
        var kit = new Kit();

        kit.Ask(3);
        await kit.AnswerAsync();
        await kit.Shards.EndedAsync().WaitAsync(Kit.Within, Token);

        Assert.True(ShardTurnsTests.AnyLeft(kit.Turns));
    }

    /// <summary>Nothing is held for an ask that comes once its leg's dispatch has ended, and none is answered.</summary>
    [Fact]
    public async Task AnAskThatComesOnceTheDispatchHasEnded_IsNotTaken()
    {
        var kit = new Kit();

        await kit.Shards.EndedAsync();
        kit.Ask(3);
        await kit.Shards.EndedAsync();

        Assert.Equal((0, false), (kit.Asked, kit.Answered));
    }

    /// <summary>
    /// What an ask that ended waits for is given back as soon as it comes, where its wait could not be stopped, and the
    /// ask is not answered: none of its shards is to run.
    /// </summary>
    [Fact]
    public async Task WhatComesForAnAskThatHasEnded_IsGivenBack_AndItIsNotAnswered()
    {
        var kit = new Kit();
        var comes = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        kit.Hold = async (asked, _) =>
        {
            await comes.Task;
            return new ShardsHeld(asked) { Turns = await kit.Turns.TakeAsync(asked, null, CancellationToken.None) };
        };
        kit.Ask(3);
        await kit.HoldsAsync();
        kit.Ended();
        comes.SetResult();
        await kit.Shards.EndedAsync().WaitAsync(Kit.Within, Token);

        Assert.False(kit.Answered);
        Assert.True(ShardTurnsTests.AnyLeft(kit.Turns));
        kit.Shards.ThrowIfFailed();
    }

    /// <summary>An ask that waits as the run is stopped waits no more, is not answered, and is no failure.</summary>
    [Fact]
    public async Task AnAskThatWaitsAsTheRunIsStopped_WaitsNoMore()
    {
        using var stopping = new CancellationTokenSource();
        var kit = new Kit(_ => throw new InvalidOperationException("No process was to be waited for."), stopping.Token);
        using var others = await kit.Turns.TakeAsync(3, null, Token);

        kit.Ask(3);
        await kit.HoldsAsync();
        await stopping.CancelAsync();
        await kit.Shards.EndedAsync().WaitAsync(Kit.Within, Token);

        Assert.False(kit.Answered);
        kit.Shards.ThrowIfFailed();
    }

    /// <summary>
    /// Where what lets shards run cannot be held, none is let run, and their process is told why; what failed is thrown here
    /// once the leg has ended.
    /// </summary>
    [Fact]
    public async Task WhatKeepsShardsFromBeingLetRun_IsToldToTheirProcess_AndThrownHere()
    {
        var kit = new Kit(_ => throw new InvalidOperationException("No process was to be waited for."));
        var failure = new InvalidDataException("the record cannot be read");

        kit.Hold = (_, _) => Task.FromException<ShardsHeld>(failure);
        kit.Ask(3);

        Assert.Equal(("ask", new ShardsLet(Refused: "the record cannot be read")), await kit.AnswerAsync());

        await kit.Shards.EndedAsync().WaitAsync(Kit.Within, Token);

        Assert.Same(failure, Assert.Throws<InvalidDataException>(kit.Shards.ThrowIfFailed));
    }

    /// <summary>A note that is none a process writes of its shards, as a damaged one is not, asks nothing and ends nothing.</summary>
    [Theory]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("""{"ask": "ask", "shards": 2""")]
    [InlineData("""{"ask": "new", "shards": 2}""")]
    [InlineData("""{"ask": "new", "shards": 0, "agent": {"id": 1}}""")]
    [InlineData("""{"shards": 2, "agent": {"id": 1}}""")]
    [InlineData("""{"ask": "new", "shards": 2, "agent": {"id": 1}, "more": 1}""")]
    [InlineData("""{"ask": "ask", "agent": {"id": 1}}""")]
    public async Task ANoteThatIsNone_AsksNothing_AndEndsNothing(string text)
    {
        var kit = new Kit();

        kit.Ask(3);
        await kit.AnswerAsync();
        kit.Say(text);

        Assert.Equal((1, false), (kit.Asked, kit.Answered));
        Assert.False(ShardTurnsTests.AnyLeft(kit.Turns));

        await kit.Shards.EndedAsync().WaitAsync(Kit.Within, Token);

        Assert.Equal((1, false), (kit.Asked, kit.Answered));
    }

    /// <summary>
    /// What an ask was answered reads as it was written, and an answer that is none of those lets none run, and says what
    /// it was.
    /// </summary>
    [Theory]
    [InlineData("""{"shards":2}""", 2, null)]
    [InlineData("""{"refused":"none is free"}""", null, "none is free")]
    [InlineData("""{"shards":0}""", null, "the machine that dispatched the leg did not say how many of its shards may run at once, but '{\"shards\":0}'")]
    [InlineData("""{"shards":2,"refused":"none"}""", null, "the machine that dispatched the leg did not say how many of its shards may run at once, but '{\"shards\":2,\"refused\":\"none\"}'")]
    [InlineData("{}", null, "the machine that dispatched the leg did not say how many of its shards may run at once, but '{}'")]
    [InlineData("null", null, "the machine that dispatched the leg did not say how many of its shards may run at once, but 'null'")]
    [InlineData("two", null, "the machine that dispatched the leg did not say how many of its shards may run at once, but 'two'")]
    public void AnAnswer_ReadsAsItWasWritten_AndOneThatIsNoneLetsNoneRun(string text, int? shards, string? refused)
    {
        var read = ShardsLet.Read(text);

        Assert.Equal(new ShardsLet(shards, refused), read);

        if (refused is null or "none is free")
        {
            Assert.Equal(text, read.Write());
        }
    }

    /// <summary>A leg whose process asks, whose shards run by turns of the test's own.</summary>
    private sealed class Kit
    {
        /// <summary>How long a test waits for what is to come at once: one that never does fails there, rather than hang the suite.</summary>
        public static readonly TimeSpan Within = TimeSpan.FromMinutes(1);

        private readonly Channel<(string Ask, ShardsLet Let)> _answers = Channel.CreateUnbounded<(string, ShardsLet)>();
        private readonly Channel<int> _holds = Channel.CreateUnbounded<int>();
        private int _asked;

        public Kit(Func<HostProcess, Task>? agentEnded = null, CancellationToken cancellationToken = default)
        {
            Hold = async (asked, stopped) => new ShardsHeld(asked) { Turns = await Turns.TakeAsync(asked, null, stopped) };
            Shards = new DispatchedShards(
                (asked, stopped) =>
                {
                    Interlocked.Increment(ref _asked);
                    _holds.Writer.TryWrite(asked);
                    return Hold(asked, stopped);
                },
                agentEnded,
                cancellationToken);
        }

        public ShardTurns Turns { get; } = new(3);

        public DispatchedShards Shards { get; }

        /// <summary>Holds what lets as many shards run as it is given; by default, as many turns of those that are free.</summary>
        public Func<int, CancellationToken, Task<ShardsHeld>> Hold { get; set; }

        /// <summary>How many times something was to be held.</summary>
        public int Asked => Volatile.Read(ref _asked);

        /// <summary>Whether an answer has come that <see cref="AnswerAsync"/> has not given.</summary>
        public bool Answered => _answers.Reader.TryPeek(out _);

        public void Ask(int shards, string ask = "ask") => Say(new ShardsNote(ask, shards, AskingHost.Agent).Write());

        public void Ended(string ask = "ask") => Say(new ShardsNote(ask).Write());

        public void Say(string text) => Shards.Told(text, (ask, said) => _answers.Writer.TryWrite((ask, ShardsLet.Read(said))));

        /// <summary>The next answer, once it comes.</summary>
        public Task<(string Ask, ShardsLet Let)> AnswerAsync() => _answers.Reader.ReadAsync(Token).AsTask().WaitAsync(Within, Token);

        /// <summary>How many shards the next thing to be held is for, once it is to be.</summary>
        public Task<int> HoldsAsync() => _holds.Reader.ReadAsync(Token).AsTask().WaitAsync(Within, Token);
    }
}
