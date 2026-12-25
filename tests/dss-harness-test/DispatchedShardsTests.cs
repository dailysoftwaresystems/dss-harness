using System.Threading.Channels;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Results;
using DssHarness.Core.Runs;
using DssHarness.Core.Testing.Shards;
using DssHarness.Core.Waiting;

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
            (agent, _) =>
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
    /// The wait for the process that served a leg, whose end nobody heard, gives back every turn held for the leg's asks
    /// whatever it comes to, and raises nothing: it failed, before it began or as it went, or a line of it - its own, or that
    /// of a wait deep below it - could not be told, after which it goes on. What was met ends the leg where nothing else did
    /// (DispatchedShards.ThrowIfFailed), and is said beside whatever else did, whose code is kept (DispatchedShards.Beside).
    /// Red where the failed wait leaves a turn held or is raised by the wait itself, where a line that cannot be told ends the
    /// wait, or where Beside says nothing of it.
    /// </summary>
    [Theory]
    [InlineData("at once")]
    [InlineData("as it went")]
    [InlineData("line")]
    [InlineData("deep line")]
    public async Task AWaitForTheLegsProcessThatMeetsAFailure_GivesEveryTurnBack_AndWhatItMetIsSaid(string how)
    {
        var failure = new HarnessException(HarnessExit.CommandFailed, "the line could not be written.");
        var wentOn = false;
        var kit = new Kit((_, saying) => how == "at once" ? throw failure : WaitsAsync(saying));

        async Task WaitsAsync(Action<Action> saying)
        {
            await Task.Yield();

            switch (how)
            {
                case "as it went":
                    throw failure;
                case "line":
                    saying(() => throw failure);
                    break;
                default:
                    Waits.Told(new WaitTold("what it started", TimeSpan.Zero, null, null));
                    break;
            }

            wentOn = true;
        }

        kit.Ask(1, "first");
        Assert.Equal(("first", new ShardsLet(1)), await kit.AnswerAsync());
        kit.Ask(2, "second");
        Assert.Equal(("second", new ShardsLet(2)), await kit.AnswerAsync());

        using (Waits.TellingTo(_ => throw failure))
        {
            await kit.Shards.EndedAsync().WaitAsync(Kit.Within, Token);
        }

        using var back = await kit.Turns.TakeAsync(3, null, Token).WaitAsync(Kit.Within, Token);

        Assert.Equal((how.EndsWith("line", StringComparison.Ordinal), 3), (wentOn, back.Count));
        Assert.Same(failure, Assert.Throws<HarnessException>(kit.Shards.ThrowIfFailed));
        Assert.Null(kit.Shards.Unheard);

        var both = Assert.IsType<HarnessException>(kit.Shards.Beside(new HarnessException(HarnessExit.HostUnavailable, "the connection was lost.")));

        Assert.Equal(
            (HarnessExit.HostUnavailable, "the connection was lost. Then, met beside it: the line could not be written."),
            (both.ExitCode, both.Message));
    }

    /// <summary>
    /// What a wait for the leg's process met, or holding for an ask met, however many things raised together - places and
    /// failures among them - is kept in work linear in how many: gathered first, then the places as the one no process was
    /// answered and the rest as the failures, each kept as it came and made once of all its parts, when read, by the one
    /// maker of several raised together (DispatchedShards.Keep, DispatchedShards.Unheard, DispatchedShards.Meets). Red where
    /// each is raised beside those before it, one at a time, all before it read again.
    /// </summary>
    /// <param name="met">Where it was met: the wait for the leg's process, or holding for an ask.</param>
    [Theory]
    [InlineData("wait")]
    [InlineData("hold")]
    public async Task WhatWasMet_HoweverManyRaisedTogether_IsKeptInWorkLinearInHowMany(string met)
        => await LinearWork.HoldsAsync(
            size =>
            {
                var raised = KnownCauses.Together([.. Enumerable.Range(0, size).Select(Exception (at) => at % 2 == 0
                    ? new UntoldPathException($"/tree/locked{at}/x", $"/tree/locked{at}", "is a directory this process may not look in")
                    : new HarnessException(HarnessExit.CommandFailed, $"line {at} could not be written."))]);
                var kit = met == "wait" ? new Kit((_, _) => throw raised) : new Kit { Hold = (_, _) => Task.FromException<ShardsHeld>(raised) };

                return async () =>
                {
                    kit.Ask(1, "first");
                    _ = await kit.AnswerAsync();
                    await kit.Shards.EndedAsync().WaitAsync(Kit.Within, Token);

                    Assert.NotNull(kit.Shards.Unheard);
                    Assert.Throws<HarnessException>(kit.Shards.ThrowIfFailed);
                };
            },
            20);

    /// <summary>
    /// Every slot and turn that lets a leg's shards run is given back, each once, whatever giving another back raises - a line
    /// of it that could not be told - and what was met is raised once all are, the first first (ShardsHeld.Dispose,
    /// EachPart.Done). Red where the first that raises leaves a slot or the turns held, or where a later one's is dropped.
    /// </summary>
    [Fact]
    public async Task WhatLetsShardsRun_IsGivenBackWhole_WhateverGivingOneBackRaises()
    {
        var turns = new ShardTurns(3);
        var given = new List<string>();
        var held = new ShardsHeld(3) { Turns = await turns.TakeAsync(3, null, Token) };

        foreach (var slot in new[] { "first", "second", "third" })
        {
            Assert.True(held.Took(Admission.Lent(new AdmissionFact(true, 0), () =>
            {
                given.Add(slot);

                if (slot != "second")
                {
                    throw new HarnessException(HarnessExit.CommandFailed, $"the {slot} slot's line could not be told.");
                }
            })));
        }

        var raised = Assert.Throws<HarnessException>(held.Dispose);

        held.Dispose();

        using var back = await turns.TakeAsync(3, null, Token).WaitAsync(Kit.Within, Token);

        Assert.Equal(["first", "second", "third"], given);
        Assert.Equal(3, back.Count);
        Assert.Equal("the first slot's line could not be told. Then, met beside it: the third slot's line could not be told.", raised.Message);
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
        var kit = new Kit((_, _) => throw new InvalidOperationException("No process was to be waited for."));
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
        Assert.Null(kit.Shards.Beside(new InvalidOperationException("what ended the leg's run there")));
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
        var kit = new Kit((_, _) => throw new InvalidOperationException("No process was to be waited for."), stopping.Token);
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
        var kit = new Kit((_, _) => throw new InvalidOperationException("No process was to be waited for."));
        var failure = new InvalidDataException("the record cannot be read");

        kit.Hold = (_, _) => Task.FromException<ShardsHeld>(failure);
        kit.Ask(3);

        Assert.Equal(("ask", new ShardsLet(Refused: "the record cannot be read")), await kit.AnswerAsync());

        await kit.Shards.EndedAsync().WaitAsync(Kit.Within, Token);

        Assert.Same(failure, Assert.Throws<InvalidDataException>(kit.Shards.ThrowIfFailed));
    }

    /// <summary>
    /// A place the walk could not see past, met holding what an ask asked for - this machine's slot records leading past one -
    /// is answered to the process as that place, never as a refusal, and never thrown here once the leg has ended, in the place
    /// of the line the process comes to; one whose answer reaches nobody - the process asked no more as it was met - is kept,
    /// for the leg's line to be kept beside it. Red where the place is answered as a refusal and kept to be thrown
    /// (DispatchedShards.ServeAsync), or one whose answer reaches nobody is lost (DispatchedShards.Unheard).
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task APlaceMetHoldingWhatAnAskAsksFor_IsAnsweredAsThePlace_NeverThrownHere(bool heard)
    {
        var kit = new Kit((_, _) => throw new InvalidOperationException("No process was to be waited for."));
        var untold = new UntoldPathException(Path.Combine(Path.GetTempPath(), "slots.json"), Path.GetTempPath(), UntoldPast.Why);

        kit.Hold = heard
            ? (_, _) => Task.FromException<ShardsHeld>(untold)
            : async (_, stopped) =>
            {
                // Met only as the process stops waiting for its answer.
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Task.Delay(Timeout.Infinite, stopped));
                throw untold;
            };
        kit.Ask(3);

        if (heard)
        {
            Assert.Equal(("ask", new ShardsLet(Untold: UntoldPlace.Of(untold))), await kit.AnswerAsync());
        }
        else
        {
            await kit.HoldsAsync();
            kit.Ended();
        }

        await kit.Shards.EndedAsync().WaitAsync(Kit.Within, Token);

        Assert.False(kit.Answered);
        Assert.Equal(heard ? null : untold, kit.Shards.Unheard);
        kit.Shards.ThrowIfFailed();
    }

    /// <summary>
    /// A place met holding what one ask asked for whose answer reaches nobody - the process asked no more as it was met - is
    /// said beside the failure another ask met holding what it asked for, never dropped for it: what is thrown once the leg
    /// has ended is that failure in its words, the place said after them and carried, both kept as what was raised together,
    /// in the failure's own code where it refuses the run itself - a configuration's (12) - as a refusal of the run beside a
    /// place keeps it (DispatchedShards.ThrowIfFailed, KnownCauses.MeaningAmong). Where the leg's run there raised, both are
    /// said beside that end, which is kept: the failure, then the place, the three refused (13) for the place where that end
    /// refuses no run of itself (DispatchedShards.Beside). Red where the failure alone is thrown, the place said nowhere, or
    /// where either is left unsaid beside the run's end.
    /// </summary>
    [Fact]
    public async Task APlaceWhoseAnswerReachedNobody_IsSaidBesideAFailureAnotherAskMet_NeverDropped()
    {
        var kit = new Kit((_, _) => throw new InvalidOperationException("No process was to be waited for."));
        var untold = new UntoldPathException(Path.Combine(Path.GetTempPath(), "slots.json"), Path.GetTempPath(), UntoldPast.Why);
        var failure = new HarnessException(HarnessExit.ConfigInvalid, "this machine's settings file could not be read.");

        kit.Hold = async (asked, stopped) =>
        {
            if (asked == 2)
            {
                throw failure;
            }

            // Met only as the process stops waiting for its answer.
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Task.Delay(Timeout.Infinite, stopped));
            throw untold;
        };
        kit.Ask(3, "first");
        await kit.HoldsAsync();
        kit.Ended("first");
        kit.Ask(2, "second");

        Assert.Equal(("second", new ShardsLet(Refused: failure.Message)), await kit.AnswerAsync());

        await kit.Shards.EndedAsync().WaitAsync(Kit.Within, Token);

        var raised = Assert.Throws<HarnessException>(kit.Shards.ThrowIfFailed);

        Assert.Equal(untold, kit.Shards.Unheard);
        Assert.Equal(
            (failure.ExitCode, KnownCauses.Then(failure.Message, KnownCauses.Refusal(untold).Message), untold),
            (raised.ExitCode, raised.Message, raised.Untold));
        Assert.Equal(new KnownCauses.EndBeside(failure, untold), KnownCauses.KeptBeside(raised));

        var lost = new HarnessException(HarnessExit.HostUnavailable, "the connection was lost.");
        var beside = Assert.IsType<HarnessException>(kit.Shards.Beside(lost));

        Assert.Equal(
            (HarnessExit.Refused, KnownCauses.Then(KnownCauses.Then(lost.Message, failure.Message), KnownCauses.Refusal(untold).Message), untold),
            (beside.ExitCode, beside.Message, beside.Untold));
    }

    /// <summary>
    /// Places met only giving back the slots an ask held - its process answered, and done with them - are no failure: none is
    /// thrown in the place of the line the process came to, and both are kept for that line to be kept beside, the first first
    /// (DispatchedShards.Keep, KnownCauses.PlaceAmong, as a slot ask's keeper asks it). A failure met giving another
    /// back is still what ends the leg, the place said beside it, whichever came first. Red where what the slots met together
    /// is read by the type it was raised as, the line lost to it, or where either is dropped for the other.
    /// </summary>
    [Theory]
    [InlineData("places")]
    [InlineData("a failure first")]
    [InlineData("a failure last")]
    public async Task PlacesMetGivingBackWhatAnAskHeld_LeaveTheLegItsLine_AFailureMetBesideThemEndsIt(string met)
    {
        var kit = new Kit((_, _) => throw new InvalidOperationException("No process was to be waited for."));
        var first = new UntoldPathException(Path.Combine(Path.GetTempPath(), "first", "slots.json"), Path.GetTempPath(), UntoldPast.Why);
        var second = new UntoldPathException(Path.Combine(Path.GetTempPath(), "second", "slots.json"), Path.GetTempPath(), UntoldPast.Why);
        var failure = new HarnessException(HarnessExit.CommandFailed, "the slot's line could not be told.");
        Exception[] raises = met switch
        {
            "places" => [first, second],
            "a failure first" => [failure, first],
            _ => [first, failure],
        };

        kit.Hold = (asked, _) =>
        {
            var held = new ShardsHeld(asked);

            Assert.All(raises, raised => Assert.True(held.Took(Admission.Lent(new AdmissionFact(true, 0), () => throw raised))));
            return Task.FromResult(held);
        };
        kit.Ask(2);

        Assert.Equal(("ask", new ShardsLet(2)), await kit.AnswerAsync());

        kit.Ended();
        await kit.Shards.EndedAsync().WaitAsync(Kit.Within, Token);

        Assert.False(kit.Answered);

        if (met == "places")
        {
            kit.Shards.ThrowIfFailed();

            var both = Assert.IsType<HarnessException>(kit.Shards.Unheard);

            Assert.Equal(
                (HarnessExit.Refused, KnownCauses.Then(KnownCauses.Refusal(first).Message, KnownCauses.Refusal(second).Message), first),
                (both.ExitCode, both.Message, both.Untold));
            return;
        }

        Assert.Same(first, kit.Shards.Unheard);
        Assert.Equal(new KnownCauses.EndBeside(failure, first), KnownCauses.KeptBeside(Assert.Throws<HarnessException>(kit.Shards.ThrowIfFailed)));
    }

    /// <summary>
    /// What two asks met giving back the slots each held - a place and a failure each - is every one kept, in the order met,
    /// none dropped for the first: the places are what no process was answered, together, and what is thrown once the leg
    /// has ended is both failures, then both places, raised together once (DispatchedShards.Keep, KnownCauses.Together).
    /// Red where only the first failure or the first place an ask met is kept, a later ask's dropped.
    /// </summary>
    [Fact]
    public async Task EveryFailureAndEveryPlaceTwoAsksMet_AreKeptInTheOrderMet_NoneDropped()
    {
        var kit = new Kit((_, _) => throw new InvalidOperationException("No process was to be waited for."));
        var firstPlace = new UntoldPathException(Path.Combine(Path.GetTempPath(), "first", "slots.json"), Path.GetTempPath(), UntoldPast.Why);
        var secondPlace = new UntoldPathException(Path.Combine(Path.GetTempPath(), "second", "slots.json"), Path.GetTempPath(), UntoldPast.Why);
        var firstFailure = new HarnessException(HarnessExit.CommandFailed, "the first slot's line could not be told.");
        var secondFailure = new HarnessException(HarnessExit.CommandFailed, "the second slot's line could not be told.");

        kit.Hold = (asked, _) =>
        {
            Exception[] raises = asked == 2 ? [firstPlace, firstFailure] : [secondPlace, secondFailure];
            var held = new ShardsHeld(asked);

            Assert.All(raises, raised => Assert.True(held.Took(Admission.Lent(new AdmissionFact(true, 0), () => throw raised))));
            return Task.FromResult(held);
        };
        kit.Ask(2, "first");

        Assert.Equal(("first", new ShardsLet(2)), await kit.AnswerAsync());

        kit.Ended("first");
        Assert.True(SpinWait.SpinUntil(() => kit.Shards.Unheard is not null, Kit.Within), "What giving back the first ask's slots met was never kept.");
        kit.Ask(3, "second");

        // Let as many as it holds slots, whatever it asked for.
        Assert.Equal(("second", new ShardsLet(2)), await kit.AnswerAsync());

        kit.Ended("second");
        await kit.Shards.EndedAsync().WaitAsync(Kit.Within, Token);

        var places = Assert.IsType<HarnessException>(kit.Shards.Unheard);
        var raised = Assert.Throws<HarnessException>(kit.Shards.ThrowIfFailed);

        Assert.Equal<Exception>([firstPlace, secondPlace], KnownCauses.EachKept(places));
        Assert.Equal<Exception>([firstFailure, secondFailure, firstPlace, secondPlace], KnownCauses.EachKept(raised));
        Assert.Equal((HarnessExit.Refused, firstPlace), (raised.ExitCode, raised.Untold));
    }

    /// <summary>
    /// What an ask met and what giving back what it held for it then met, raised together, are each answered and kept by what
    /// they are (DispatchedShards.Meets, KnownCauses.EachKept): the stop of an ask nobody waits for is nothing, what was met
    /// beside it kept; a place is answered as the place, what was met beside it kept to end the leg; a failure is answered in its
    /// own words, what was met beside it kept after it. Red where the two are read as the one they were raised as: the stop said
    /// as a failure, the place answered as a refusal, or either lost for the other.
    /// </summary>
    [Theory]
    [InlineData("stop")]
    [InlineData("place")]
    [InlineData("failure")]
    public async Task WhatAnAskMet_IsToldAsWhatItIs_WithWhatGivingBackItsSlotsMetBesideIt(string met)
    {
        var kit = new Kit((_, _) => throw new InvalidOperationException("No process was to be waited for."));
        var untold = new UntoldPathException(Path.Combine(Path.GetTempPath(), "slots.json"), Path.GetTempPath(), UntoldPast.Why);
        var failure = new HarnessException(HarnessExit.CommandFailed, "the memory's line could not be told.");
        var unsaid = new HarnessException(HarnessExit.CommandFailed, "the slot's line could not be told.");

        kit.Hold = async (_, stopped) =>
        {
            if (met == "stop")
            {
                var stop = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Task.Delay(Timeout.Infinite, stopped));

                throw EachPart.Met(stop, () => throw unsaid)!;
            }

            throw EachPart.Met(met == "place" ? untold : failure, () => throw unsaid)!;
        };
        kit.Ask(3);

        if (met == "stop")
        {
            await kit.HoldsAsync();
            kit.Ended();
        }
        else
        {
            Assert.Equal(("ask", met == "place" ? new ShardsLet(Untold: UntoldPlace.Of(untold)) : new ShardsLet(Refused: failure.Message)), await kit.AnswerAsync());
        }

        await kit.Shards.EndedAsync().WaitAsync(Kit.Within, Token);

        var raised = Assert.Throws<HarnessException>(kit.Shards.ThrowIfFailed);

        Assert.Equal((false, (Exception?)null), (kit.Answered, kit.Shards.Unheard));
        Assert.Equal(met == "failure" ? KnownCauses.Then(failure.Message, unsaid.Message) : unsaid.Message, raised.Message);
    }

    /// <summary>
    /// An answer that could not be sent to the process ends its ask, whose slots are given back; what giving them back met is
    /// said after it, neither hiding the other (DispatchedShards.ServeAsync, EachPart.Met). Red where the giving back's failure
    /// alone is kept.
    /// </summary>
    [Fact]
    public async Task AnAnswerThatCouldNotBeSent_IsKept_WithWhatGivingBackItsSlotsMetAfterIt()
    {
        var kit = new Kit();
        var unsent = new HarnessException(HarnessExit.CommandFailed, "the answer could not be sent.");
        var unsaid = new HarnessException(HarnessExit.CommandFailed, "the slot's line could not be told.");
        var tried = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        kit.Hold = (asked, _) =>
        {
            var held = new ShardsHeld(asked);

            Assert.True(held.Took(Admission.Lent(new AdmissionFact(true, 0), () => throw unsaid)));
            return Task.FromResult(held);
        };
        kit.Shards.Told(
            new ShardsNote("ask", 1, AskingHost.Agent).Write(),
            (_, _) =>
            {
                tried.SetResult();
                throw unsent;
            });

        // Once the answer was tried: an ask not answered yet as the dispatch ends is answered nothing.
        await tried.Task.WaitAsync(Kit.Within, Token);
        await kit.Shards.EndedAsync().WaitAsync(Kit.Within, Token);

        Assert.Equal(new KnownCauses.EndBeside(unsent, unsaid), KnownCauses.KeptBeside(Assert.Throws<HarnessException>(kit.Shards.ThrowIfFailed)));
    }

    /// <summary>
    /// What holding for an ask met - a place the walk could not see past, or a failure - is kept where the answer that says it
    /// could not be sent to its process either, and so is what sending it raised: the place, whose answer reached nobody, for
    /// the leg's line to be kept beside, and the failure met sending it ending the leg, the place said after it; a failure
    /// first, the sending's after it (DispatchedShards.Meets, EachPart.Met). Red where what sending raises leaves what was met
    /// unkept - it escapes the serving of the ask before either is - or is dropped for it.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WhatHoldingForAnAskMet_WhoseAnswerCouldNotBeSentEither_IsKept_WithWhatSendingItRaised(bool place)
    {
        var kit = new Kit();
        var untold = new UntoldPathException(Path.Combine(Path.GetTempPath(), "slots.json"), Path.GetTempPath(), UntoldPast.Why);
        var failure = new HarnessException(HarnessExit.CommandFailed, "the memory's line could not be told.");
        var unsent = new HarnessException(HarnessExit.CommandFailed, "the answer could not be sent.");
        var sent = new TaskCompletionSource<ShardsLet>(TaskCreationOptions.RunContinuationsAsynchronously);

        kit.Hold = (_, _) => throw (place ? untold : failure);
        kit.Shards.Told(
            new ShardsNote("ask", 1, AskingHost.Agent).Write(),
            (_, said) =>
            {
                sent.SetResult(ShardsLet.Read(said));
                throw unsent;
            });

        // Once the answer was tried: an ask not answered yet as the dispatch ends is answered nothing.
        var tried = await sent.Task.WaitAsync(Kit.Within, Token);

        await kit.Shards.EndedAsync().WaitAsync(Kit.Within, Token);

        Assert.Equal(place ? new ShardsLet(Untold: UntoldPlace.Of(untold)) : new ShardsLet(Refused: failure.Message), tried);
        Assert.Same(place ? untold : null, kit.Shards.Unheard);
        Assert.Equal(
            place ? new KnownCauses.EndBeside(unsent, untold) : new KnownCauses.EndBeside(failure, unsent),
            KnownCauses.KeptBeside(Assert.Throws<HarnessException>(kit.Shards.ThrowIfFailed)));
    }

    /// <summary>
    /// An answer that carries a place the walk could not see past reads as it was written, the place whole; one that carries it
    /// beside another answer, or carries less than the place, lets none run, and says what it was.
    /// </summary>
    [Fact]
    public void AnAnswerOfAPlace_ReadsAsItWasWritten_AndOneThatIsNoneLetsNoneRun()
    {
        const string Place = """{"untold":{"path":"/r/slots.json","place":"/r","why":"is a directory this process may not look in"}}""";
        const string Beside = """{"shards":2,"untold":{"path":"/r/slots.json","place":"/r","why":"is a directory this process may not look in"}}""";
        const string Less = """{"untold":{"path":"/r/slots.json","place":"/r"}}""";
        var let = new ShardsLet(Untold: new UntoldPlace("/r/slots.json", "/r", "is a directory this process may not look in"));

        Assert.Equal(Place, let.Write());
        Assert.Equal(let, ShardsLet.Read(Place));
        Assert.Equal(
            [
                new ShardsLet(Refused: $"the machine that dispatched the leg did not say how many of its shards may run at once, but '{Beside}'"),
                new ShardsLet(Refused: $"the machine that dispatched the leg did not say how many of its shards may run at once, but '{Less}'"),
            ],
            [ShardsLet.Read(Beside), ShardsLet.Read(Less)]);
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

        public Kit(Func<HostProcess, Action<Action>, Task>? agentEnded = null, CancellationToken cancellationToken = default)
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
