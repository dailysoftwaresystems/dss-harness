using DssHarness.Core.Results;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace DssHarness.Tests;

public sealed partial class ArchitectureTests
{
    /// <summary>
    /// Every catch of the tool that can hold a place the harness cannot look into (<c>UntoldPathException</c>) - one naming
    /// no type, <see cref="Exception"/>, the untold place's own type, or a wrapper that carries it - lets it through, or
    /// hands it to the owner that says what it comes to. It lets it through where its filter is false for each (a pattern
    /// that leaves it out, or one of the types it is not, as <c>KnownCauses.FileFailure</c> asks), an earlier catch of its
    /// try takes each, or it raises what it caught as it came. One that does not stands in <see cref="UntoldTakers"/> by
    /// itself - its file, type, member and place among that member's - naming the owner its body or filter hands what it
    /// caught to (a call given it, a field or local it is kept in, what the catch returns or raises), read through the
    /// file's own helpers too, and why; one that names no exception, what its try handed the work to. The owner is the code
    /// that receives the place, never a test of it, which only filters: a rule of <c>KnownCauses</c> a filter asks, or a
    /// helper of the file the row reads whole as one test, receives nothing. And no catch's
    /// filter calls anything that can raise one, for a filter that raises is false and what it raised is lost: each call a
    /// filter makes is on what it caught or declares, <c>KnownCauses</c>', a helper of its file that keeps to the same, or
    /// stands in <see cref="FilterCalls"/> with why it raises none. And no condition spells out again a rule <c>KnownCauses</c>
    /// owns for them - a file failure (<c>FileFailure</c>), a file failure and an untold place alike
    /// (<c>FileFailureOrUntoldPlace</c>), a failure no place made and a place alike (<c>UnplacedOrPlace</c>), or the code a
    /// failure no place made answers in (<c>UnplacedCode</c>) - nor does a try's catch of each of a file failure's two types
    /// take them alike, so no catch takes more or less than the others that ask it, and no answer says one in another code. And each member a listed why names as its owner, in
    /// parentheses as <c>Type.Member</c>, is one a source declares, so no rename leaves the table naming one that is gone.
    /// Read from every source of the tool by the compiler's own parser, one pass over each, so no spelling hides one.
    /// </summary>
    [Fact]
    public void EveryCatch_LetsAnUntoldPlaceThrough_OrHandsItToItsOwner()
    {
        var (taken, called, spelt, declared) = CatchesOfTheTool();
        var unlisted = taken
            .Where(site => !UntoldTakers.ContainsKey(site.Key))
            .Select(site => $"{site.Key}: takes an untold place and is listed nowhere; it hands what it caught to {Said(site.Value)}")
            .ToList();
        var unhanded = taken
            .Where(site => UntoldTakers.TryGetValue(site.Key, out var listed) && !site.Value.Contains(listed.Owner))
            .Select(site => $"{site.Key}: listed as handing it to {UntoldTakers[site.Key].Owner}, which it does not; it hands it to {Said(site.Value)}")
            .ToList();
        var stale = UntoldTakers.Keys.Where(key => !taken.ContainsKey(key)).ToList();
        var gone = UntoldTakers
            .SelectMany(entry => OwnersNamed(entry.Value.Why)
                .Where(owner => !declared.Contains(owner))
                .Select(owner => $"{entry.Key}: its why names {owner}, which no source declares"))
            .ToList();
        var unheld = called.Where(call => !FilterCalls.ContainsKey(call)).ToList();
        var staleCalls = FilterCalls.Keys.Where(call => !called.Contains(call)).ToList();

        Assert.Equal(string.Empty, string.Join(Environment.NewLine, unlisted));
        Assert.Equal(string.Empty, string.Join(Environment.NewLine, unhanded));
        Assert.Equal(string.Empty, string.Join(Environment.NewLine, stale));
        Assert.Equal(string.Empty, string.Join(Environment.NewLine, gone));
        Assert.Equal(string.Empty, string.Join(Environment.NewLine, unheld));
        Assert.Equal(string.Empty, string.Join(Environment.NewLine, staleCalls));
        Assert.Empty(spelt);
        Assert.Contains(
            Prose.Words(
                "stand in one table, each by itself with the owner it hands the place to and why, held by a row that reads the tool's "
                + $"sources with the compiler's own parser (`{nameof(ArchitectureTests)}.{nameof(EveryCatch_LetsAnUntoldPlaceThrough_OrHandsItToItsOwner)}`)"),
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// No catch of the tool takes memory that ran out for a failure of what it worked on - a file, a language, a side of a
    /// change, an advice, a graph - for the work then ends as if well (<c>KnownCauses.EndsTheWork</c>): its filter lets it through
    /// (<see cref="LetsMemoryThrough"/>), its body leaves by a throw of what it caught alone (<see cref="LeavesByAThrow"/>), or it
    /// stands in <see cref="MemoryTakers"/>, by its member and its number among the takers there, with why. And each entry still
    /// stands. Read of every source of the tool by the compiler's own parser.
    /// </summary>
    [Fact]
    public void EveryCatch_LetsMemoryThatRanOutThrough_OrIsListedWithWhy()
    {
        var roots = SourcesUnderSrc()
            .Select(source => (source.Relative, Root: (SyntaxNode)CSharpSyntaxTree.ParseText(string.Join('\n', source.Lines), cancellationToken: TestContext.Current.CancellationToken)
                .GetRoot(TestContext.Current.CancellationToken)))
            .ToList();
        var tests = TestsOfAnException(roots.Select(source => source.Root));
        var taken = roots
            .SelectMany(source => source.Root.DescendantNodes().OfType<CatchClauseSyntax>()
                .Where(caught => (caught.Declaration is null || MayBeMemory(caught.Declaration.Type))
                    && (caught.Filter is null || !LetsMemoryThrough(caught.Filter.FilterExpression, tests))
                    && !LeavesByAThrow(caught))
                .Select(caught => $"{source.Relative}|{TypeOf(caught)}.{MemberOf(caught)}")
                .GroupBy(key => key)
                .SelectMany(member => member.Select((key, at) => $"{key}#{at + 1}")))
            .Order(StringComparer.Ordinal);

        Assert.Equal(MemoryTakers.Keys.Order(StringComparer.Ordinal), taken);
    }

    /// <summary>
    /// A filter lets memory that ran out through where it asks for it, or takes only kinds it is none of, however its parts are
    /// joined, a test of the tool's own that it asks read by that test's own words.
    /// </summary>
    /// <param name="filter">The filter.</param>
    /// <param name="through">Whether it lets it through.</param>
    [Theory]
    [InlineData("!KnownCauses.Stop(ex) && !KnownCauses.OutOfMemory(ex)", true)]
    [InlineData("wentOn && !KnownCauses.EndsTheWork(ending)", true)]
    [InlineData("KnownCauses.FileFailure(ex) || ex is JsonException or FormatException", true)]
    [InlineData("Settled.Unread(ex)", true)]
    [InlineData("FlowAdvice.OfFailure(failed, directory) is { } failing", true)]
    [InlineData("KnownCauses.Meaning(ex) is { Defect: false, Untold: not null }", true)]
    [InlineData("!KnownCauses.Stop(ex) && ex is not UntoldPathException", false)]
    [InlineData("KnownCauses.FileFailure(ex) || !KnownCauses.Stop(ex)", false)]
    [InlineData("KnownCauses.OutOfMemory(ex)", false)]
    [InlineData("KnownCauses.NothingToSay(ex)", false)]
    [InlineData("KnownCauses.MeaningAmong(ex) is { Defect: false } meaning", false)]
    [InlineData("Settled.Whatever(ex)", false)]
    [InlineData("Settled.Round(ex)", false)]
    [InlineData("ex is OutOfMemoryException or JsonException", false)]
    public void AFilter_LetsMemoryThatRanOutThrough_WhereItAsksForIt(string filter, bool through)
    {
        var tests = TestsOfAnException([CSharpSyntaxTree.ParseText("""
            static class Settled
            {
                static bool Unread(Exception met) => KnownCauses.EachIs(met, static part => part is IOException) || met is JsonException;
                static bool Whatever(Exception met) => Unread(met) || met.Message.Length > 0;
                static bool Round(Exception met) => Settled.Round(met);
            }
            """, cancellationToken: TestContext.Current.CancellationToken).GetRoot(TestContext.Current.CancellationToken)]);

        Assert.Equal(through, LetsMemoryThrough(SyntaxFactory.ParseExpression(filter), tests));
    }

    /// <summary>A catch leaves by a throw of what it caught alone where nothing of its body goes on: no return, no next turn of a loop, and what it throws is made of what it caught.</summary>
    /// <param name="body">The catch's body.</param>
    /// <param name="leaves">Whether it leaves so.</param>
    [Theory]
    [InlineData("Undo(); throw;", true)]
    [InlineData("throw KnownCauses.BesideFailure(ex, met);", true)]
    [InlineData("ExceptionDispatchInfo.Throw(Beside(ex));", true)]
    [InlineData("Run(() => { return 1; }); throw;", true)]
    [InlineData("throw new HarnessException(13, \"no\");", false)]
    [InlineData("if (goesOn) { return; } throw;", false)]
    [InlineData("if (goesOn) { continue; } throw;", false)]
    [InlineData("kept = ex;", false)]
    public void ACatch_LeavesByAThrowOfWhatItCaughtAlone_WhereNothingOfItGoesOn(string body, bool leaves)
        => Assert.Equal(
            leaves,
            LeavesByAThrow(SyntaxFactory.ParseStatement($"try {{ }} catch (Exception ex) {{ {body} }}").DescendantNodes().OfType<CatchClauseSyntax>().Single()));

    /// <summary>
    /// The rules of <c>KnownCauses</c> a filter lets memory through by, asked as they are named, are false of memory that ran
    /// out, alone and carried by what a task or a type's start raised it as.
    /// </summary>
    [Fact]
    public void TheRulesAFilterLetsMemoryThroughBy_AreFalseOfMemoryThatRanOut()
    {
        var asked = MemoryPassings.Select(name => typeof(KnownCauses).GetMethod(name, [typeof(Exception)])!).ToList();

        Assert.All(asked, Assert.NotNull);
        Assert.All(
            from rule in asked
            from met in new Exception[] { new OutOfMemoryException(), new InsufficientMemoryException(), new AggregateException(new OutOfMemoryException()), new TypeInitializationException("T", new OutOfMemoryException()) }
            select (rule, met),
            each => Assert.True(each.rule.Invoke(null, [each.met]) is false, $"{each.rule.Name} takes {each.met.GetType().Name}"));
    }

    /// <summary>The rules of <c>KnownCauses</c> that are false of memory that ran out: a catch whose filter asks one lets it through.</summary>
    private static readonly string[] MemoryPassings =
    [
        nameof(KnownCauses.FileFailure), nameof(KnownCauses.FileFailureOrUntoldPlace), nameof(KnownCauses.Answerable), nameof(KnownCauses.Unplaced),
        nameof(KnownCauses.UnplacedOrPlace), nameof(KnownCauses.Stop), nameof(KnownCauses.Stopped), nameof(KnownCauses.StoppedWithoutDefect),
        nameof(KnownCauses.StoppedWithNothingToSay), nameof(KnownCauses.LeadsNowhere), nameof(KnownCauses.NameRefused), nameof(KnownCauses.TheAskersPath),
    ];

    /// <summary>What it met is handed on by whoever keeps it, never dropped.</summary>
    private const string MemoryKept = "kept as it came, and raised, or said beside the end that leaves, once what is under way has ended";

    /// <summary>One piece of work whose own end it is.</summary>
    private const string MemoryIsItsEnd = "the piece of work it ended - a step, a leg, an arm, a worker, a runner's control - is answered as ended by it, in its code (16), never as well";

    /// <summary>What goes on only ends what others wait for.</summary>
    private const string BringsDown = "only brings down what is up, or ends what is left running, which would hold this machine's memory: said, and gone past";

    /// <summary>Each catch of the tool that takes memory that ran out all the same, by its member and its number among those of it, with why the work does not go on past it as if well.</summary>
    private static readonly Dictionary<string, string> MemoryTakers = new(StringComparer.Ordinal)
    {
        [@"DssHarness.Core\Agents\AgentContinuation.cs|AgentContinuationText.ReadAsync#1"] = "kept as the reading's own outcome: whoever awaits it is raised it",
        [@"DssHarness.Core\Agents\AgentEventPump.cs|AgentEventPump.CompleteAsync#1"] = MemoryKept,
        [@"DssHarness.Core\Agents\AgentEventPump.cs|AgentEventPump.HandAsync#1"] = MemoryKept,
        [@"DssHarness.Core\Agents\AgentEventPump.cs|AgentEventPump.RecordAsync#1"] = MemoryKept,
        [@"DssHarness.Core\Agents\Runtime\GraphBehindWrites.cs|GraphBehindWrites.TakeInAsync#1"] = MemoryKept,
        [@"DssHarness.Core\Agents\AgentRunner.cs|AgentRunner.EndAsync#1"] = "the run's stream not closed whole: the run is failed for it, in its result",
        [@"DssHarness.Core\Agents\AgentRunner.cs|AgentRunner.NamedAsync#1"] = MemoryKept,
        [@"DssHarness.Core\Agents\AgentRunner.cs|AgentRunner.OrderedAsync#1"] = MemoryKept,
        [@"DssHarness.Core\Agents\AgentRunner.cs|AgentRunner.OrderedAsync#2"] = MemoryKept,
        [@"DssHarness.Core\Agents\AgentRunner.cs|AgentRunner.SpentAsItRaisedAsync#1"] = MemoryKept,
        [@"DssHarness.Core\Agents\AppendLog.cs|AppendLog.Dispose#1"] = "taken only where the writer's own flush raised it before the close: never raised twice",
        [@"DssHarness.Core\Agents\ClaudeCode\ClaudeCodeClient.cs|Launch.Decide#1"] = "a call that could not be decided is denied, with why: never let by",
        [@"DssHarness.Core\Agents\ClaudeCode\ClaudeCodeClient.cs|Launch.Ended#1"] = "each fault went to the launch's loop before this wait for its tasks",
        [@"DssHarness.Core\Agents\ClaudeCode\ClaudeCodeClient.cs|Launch.ServeAsync#1"] = "handed to the launch's loop, which ends the launch by it",
        [@"DssHarness.Core\Agents\Runtime\AgentToolStdio.cs|Session.Owe#1"] = MemoryKept,
        [@"DssHarness.Core\Agents\SideTasks\SideTaskWorking.cs|Working.LeftRaisingAsync#1"] = MemoryKept,
        [@"DssHarness.Core\Application\CommandSession.cs|CommandSession.OwnEndAsync#1"] = BringsDown,
        [@"DssHarness.Core\Application\CommandSession.cs|CommandSession.ReportAsync#1"] = "the answer is made without the output logs it names, and says so: the work is done, and its end stands",
        [@"DssHarness.Core\Application\CommandSession.cs|CommandSession.RunAsync#1"] = "the command's own end: answered in what it means, 16",
        [@"DssHarness.Core\Application\CommandSession.cs|CommandSession.RunHandedEndsAsync#1"] = BringsDown,
        [@"DssHarness.Core\Application\Hosting\SyncServeHandler.cs|SyncServeHandler.ServeAsync#1"] = "taken only beside what arrived otherwise, which decides the end: raised together, or answered as that arrival, to be sent again",
        [@"DssHarness.Core\Codebase\CodebaseGraphServer.cs|GraphAlone.ServeAsync#1"] = "the call's own answer is that it failed, in the failure's words, and the server stands for the next",
        [@"DssHarness.Core\Codebase\CodebaseGraphService.cs|CodebaseGraphService.MoveViews#1"] = "the base's manifest is written and its lookups are next: they are written whatever a view met, and the views are listed and moved again under their gates (CodebaseGraphService.RebaseViewsAsync), where memory that runs out ends the sync",
        [@"DssHarness.Core\Codebase\CodebaseGraphService.cs|CodebaseGraphService.MoveViews#2"] = "the base's manifest is written and its lookups are next: they are written whatever a view met, and the views are listed and moved again under their gates (CodebaseGraphService.RebaseViewsAsync), where memory that runs out ends the sync",
        [@"DssHarness.Core\Codebase\ToolServers\ToolServer.cs|Arriving.Write#1"] = "kept as the cause of what every question of the tool is answered by, whoever asks it raised that, for the runner's own reading of the tool's output is never thrown into",
        [@"DssHarness.Core\Codebase\Languages\CSharpCompilers.cs|CSharpCompilers.AnswerAsync#1"] = "raised as it came once the ask is let go: only another's stop is asked again",
        [@"DssHarness.Core\Execution\HeavyCommands.cs|UnansweredSlots.FreeSlotAsync#1"] = BringsDown,
        [@"DssHarness.Core\Execution\LegExecutor.cs|LegExecutor.RunOneAsync#1"] = MemoryIsItsEnd,
        [@"DssHarness.Core\Execution\PhaseRunner.cs|LineCallback.Hand#1"] = MemoryKept,
        [@"DssHarness.Core\Execution\ProcessIdentity.cs|ProcessHolders.EndWhereItStandsWithAsync#1"] = "an ending of a process that raised several failures: said as one it could not end",
        [@"DssHarness.Core\FileSystem\LockWait.cs|LockWait.Wait#1"] = MemoryKept,
        [@"DssHarness.Core\Hosts\HoldAwakeRegistry.cs|HoldAwakeRegistry.LeaveHoldsAsync#1"] = "every hold's failure raised together, where more than one failed",
        [@"DssHarness.Core\Hosts\HostAgentConnection.cs|HostAgentAsk.Give#1"] = MemoryKept,
        [@"DssHarness.Core\Hosts\HostAgentLastResort.cs|HostAgentLastResort.EndStartedAsync#1"] = BringsDown,
        [@"DssHarness.Core\Hosts\HostAgentLastResort.cs|HostAgentLastResort.EndStartedByAsync#1"] = BringsDown,
        [@"DssHarness.Core\Hosts\HostAgentService.cs|Gone.BecauseAsync#1"] = MemoryKept,
        [@"DssHarness.Core\Hosts\HostAgentService.cs|HostAgentService.WatchInputAsync#1"] = BringsDown,
        [@"DssHarness.Core\Hosts\HostKeeperStart.cs|HostKeeperStart.RunAsync#1"] = "the keeper's own end: answered in what it means, 16",
        [@"DssHarness.Core\Mutations\MutationLegRunner.cs|Sweep.DriveArmAsync#1"] = MemoryIsItsEnd,
        [@"DssHarness.Core\Mutations\MutationLegRunner.cs|Sweep.GuardedAsync#1"] = MemoryKept,
        [@"DssHarness.Core\Mutations\MutationLegRunner.cs|Sweep.JudgingAsync#1"] = "the keys' reading, which the worker that failed at it says as its own failure",
        [@"DssHarness.Core\Mutations\MutationLegRunner.cs|Sweep.MakeAsync#1"] = MemoryIsItsEnd,
        [@"DssHarness.Core\Mutations\MutationLegRunner.cs|Sweep.ObserveAsync#1"] = MemoryIsItsEnd,
        [@"DssHarness.Core\Mutations\MutationLegRunner.cs|Sweep.RunControlAsync#1"] = MemoryIsItsEnd,
        [@"DssHarness.Core\Orchestration\AgentService.cs|AgentService.WriteRecordedAsync#1"] = "the write's own failure is raised after it; what it left stays begun, for the step to settle",
        [@"DssHarness.Core\Orchestration\Flow\FlowCoordinator.cs|FlowCoordinator.DeleteReadOnlyAsync#1"] = MemoryKept,
        [@"DssHarness.Core\Orchestration\Flow\FlowCoordinator.cs|FlowCoordinator.EndAdviceAsync#1"] = "the wait alone: each asking's own failure is read right after it",
        [@"DssHarness.Core\Orchestration\Flow\FlowCoordinator.cs|FlowCoordinator.EndTheStartThatNeverWentOn#1"] = MemoryKept,
        [@"DssHarness.Core\Orchestration\Flow\FlowCoordinator.cs|FlowCoordinator.EndedWithinTheDrainAsync#1"] = "asks only whether the runner has ended: what it raised is its answer's",
        [@"DssHarness.Core\Orchestration\Flow\FlowCoordinator.cs|FlowCoordinator.HandoffTurnAsync#1"] = "a pause bringing its steps to rest: the handoff is the engine's own, saying the turn failed; the wait before it leaves the runner's failure to its answer",
        [@"DssHarness.Core\Orchestration\Flow\FlowCoordinator.cs|FlowCoordinator.HandoffTurnAsync#2"] = "a pause bringing its steps to rest: the handoff is the engine's own, saying the turn failed; the wait before it leaves the runner's failure to its answer",
        [@"DssHarness.Core\Orchestration\Flow\FlowCoordinator.cs|FlowCoordinator.Start#1"] = MemoryIsItsEnd,
        [@"DssHarness.Core\Orchestration\Flow\FlowCoordinator.cs|FlowCoordinator.TakeOnTheWayOutAsync#1"] = MemoryKept,
        [@"DssHarness.Core\Orchestration\Flow\FlowCoordinator.cs|FlowCoordinator.Write#1"] = "the session's last write: nothing of the run is written after it, and it is raised as the session ends on it",
        [@"DssHarness.Core\Orchestration\Flow\FlowResume.cs|FlowRunLeaving.Go#1"] = MemoryKept,
        [@"DssHarness.Core\Orchestration\Flow\FlowResume.cs|FlowRunOwner.AskedAgain#1"] = MemoryKept,
        [@"DssHarness.Core\Orchestration\Flow\FlowRunRecords.cs|FlowRunRecords.Dispose#1"] = MemoryKept,
        [@"DssHarness.Core\Orchestration\Flow\FlowRunRecords.cs|FlowRunRecords.Dispose#2"] = MemoryKept,
        [@"DssHarness.Core\Orchestration\Flow\FlowRunRecords.cs|FlowRunRecords.Dispose#3"] = MemoryKept,
        [@"DssHarness.Core\Orchestration\Flow\FlowRunRecords.cs|FlowRunRecords.WriteQuestions#1"] = "raised as it came, once each question it left unwritten is held so",
        [@"DssHarness.Core\Orchestration\Flow\FlowService.cs|FlowService.AskAsync#1"] = "raised as it came once the call's record is kept",
        [@"DssHarness.Core\Orchestration\Flow\FlowService.cs|FlowService.PollAsync#1"] = "the run is asked to pause, and it is raised beside the session's end",
        [@"DssHarness.Core\Orchestration\Flow\FlowService.cs|FlowService.SessionHeldAsync#1"] = "the session's own end: answered in what it means, 16; or beside the defect that ended it",
        [@"DssHarness.Core\Orchestration\Flow\FlowService.cs|FlowService.SessionHeldAsync#2"] = "the session's own end: answered in what it means, 16; or beside the defect that ended it",
        [@"DssHarness.Core\Orchestration\Flow\Runners\FoldFamilyStepRunners.cs|FoldFamilyStepRunner.RunAsync#1"] = "what ended the apply is raised after it; its intent stays, for the next attempt to settle",
        [@"DssHarness.Core\Orchestration\Flow\Runners\FoldFamilyStepRunners.cs|FoldFamilyStepRunner.RunAsync#2"] = "what ended the apply is raised after it; its intent stays, for the next attempt to settle",
        [@"DssHarness.Core\Orchestration\Flow\Runners\ReasonStepRunner.cs|ReasonStepRunner.RunAskedAsync#1"] = MemoryIsItsEnd,
        [@"DssHarness.Core\Orchestration\Flow\Runners\ReasonStepRunner.cs|ReasonStepRunner.RunAskedAsync#2"] = MemoryIsItsEnd,
        [@"DssHarness.Core\Orchestration\Flow\Runners\ReasonStepRunner.cs|ReasonStepRunner.RunAsync#1"] = "ends the step as the engine ends it with what a runner raises (FlowStepResult.Raised), its defect's record kept, and the answer it goes on with kept beside",
        [@"DssHarness.Core\Orchestration\Flow\Runners\RecordsAgentRunner.cs|RecordsAgentRunner.RunAsync#1"] = "handed back with what the call spent, for its caller to raise once the call's record is kept, or to refuse the analysis in 16",
        [@"DssHarness.Core\Output\Echoes.cs|Echoes.Echo#1"] = MemoryKept,
        [@"DssHarness.Core\Output\EventHarnessOutput.cs|EventHarnessOutput.EmitTo#1"] = "a front end's own listener, detached: what it threw is kept for that front end",
        [@"DssHarness.Core\Output\UntoldLines.cs|UntoldLines.Say#1"] = MemoryKept,
        [@"DssHarness.Core\Platform\MachineWideMutex.cs|MachineWideHold.HoldFor#1"] = MemoryKept,
        [@"DssHarness.Core\Platform\MachineWideMutex.cs|MachineWideHold.HoldFor#2"] = MemoryKept,
        [@"DssHarness.Core\Platform\WindowsContainerHost.cs|WindowsContainerHost.Asked#1"] = "a library whose types would not load: said as this Windows having no such container, so nothing is isolated by it",
        [@"DssHarness.Core\Processes\IsolateExec.cs|IsolateExec.RunAsync#1"] = "a library whose types would not load: the program is not started, and its exit says so",
        [@"DssHarness.Core\Processes\ProcessRunner.cs|ProcessRunner.EndTree#1"] = BringsDown,
        [@"DssHarness.Core\Processes\ProcessRunner.cs|StreamCapture.Hand#1"] = MemoryKept,
        [@"DssHarness.Core\Results\EachPart.cs|EachPart.Met#1"] = MemoryKept,
        [@"DssHarness.Core\Runs\BuildDirectoryRemoval.cs|BuildDirectoryRemoval.Remove#1"] = MemoryKept,
        [@"DssHarness.Core\Runs\DispatchedShards.cs|DispatchedShards.KeptAsync#1"] = MemoryKept,
        [@"DssHarness.Core\Runs\DispatchedShards.cs|DispatchedShards.Saying#1"] = MemoryKept,
        [@"DssHarness.Core\Runs\DispatchedShards.cs|DispatchedShards.ServeAsync#1"] = MemoryKept,
        [@"DssHarness.Core\Runs\LegRunService.cs|LegRunService.RunLegAsync#1"] = "raised again with what the host's earlier starts said: a refusal or a place alone (HostRestarts.On)",
        [@"DssHarness.Core\Runs\RemoteLegRunner.cs|RemoteLegRunner.StartedOnceMoreAsync#1"] = "raised again with what the host's earlier starts said: a refusal or a place alone (HostRestarts.On)",
        [@"DssHarness.Core\SetUps\BringingDown.cs|BringingDown.Tell#1"] = MemoryKept,
        [@"DssHarness.Core\SetUps\LegSetUps.cs|LegSetUps.LetGoAsync#1"] = BringsDown,
        [@"DssHarness.Core\SetUps\LegSetUps.cs|LegSetUps.LetGoAsync#2"] = BringsDown,
        [@"DssHarness.Core\SetUps\LegSetUps.cs|LegSetUps.RunAsync#1"] = "taken only beside a place, which ends the run (SetUpCauses.Reads)",
        [@"DssHarness.Core\SetUps\SetUpService.cs|SetUpService.RunAsync#1"] = "taken only beside a place, which ends the command (SetUpCauses.Reads)",
        [@"DssHarness.Core\Space\FreeDiskTools.cs|Served.ServeAsync#1"] = "the call's own answer is that it failed, in the failure's words, and the server stands for the next",
        [@"DssHarness.Core\Sync\LocalSyncTransport.cs|LocalSyncTransport.RemoveHostCopiesInTree#1"] = "what a removal ended part way says: its own failure's code, what was removed named",
        [@"DssHarness.Core\Sync\LocalSyncTransport.cs|LocalSyncTransport.RemoveInAsync#1"] = "what a removal ended part way says: its own failure's code, what was removed named",
        [@"DssHarness.Core\Sync\SyncPieces.cs|SyncPieces.DropAsync#1"] = "a refusal, a stop or a failure of a file alone (SyncPieces.WhyStayed)",
        [@"DssHarness.Core\Sync\SyncService.cs|SyncService.BringBackListedAsync#1"] = "a refusal or a stop alone (SyncService.StopOf)",
        [@"DssHarness.Core\Sync\SyncService.cs|SyncService.SyncHeldHostsAsync#1"] = "the command's own end: answered in what it means, 16, after what each host before it was given",
        [@"DssHarness.Core\Sync\SyncService.cs|SyncService.TakeBackAsync#1"] = "a host that did not answer, or a stop, alone (SyncPieces.Unanswered)",
        [@"DssHarness.Core\Testing\Shards\ShardedTests.cs|ShardedTests.BesideEachOtherAsync#1"] = MemoryKept,
        [@"DssHarness.Core\Walks\DeepCalls.cs|DeepCalls.OnThread#1"] = MemoryKept,
        [@"DssHarness.Core\Walks\SideBySide.cs|SideBySide.Each#1"] = MemoryKept,
        [@"DssHarness.Core\Web\Index\WebIndexes.cs|WebIndexes.FillAsync#1"] = "a fill in the background, which nothing awaits: what ended it is said where every search of the index reads it",
        [@"DssHarness.Core\Web\Search\HarnessWebSearch.cs|HarnessWebSearch.AskAsync#1"] = MemoryKept,
        [@"DssHarness.Core\Web\Search\HarnessWebSearch.cs|HarnessWebSearch.Beside#1"] = MemoryKept,
        [@"DssHarness.Core\Web\Search\HarnessWebSearch.cs|HarnessWebSearch.SearchAsync#1"] = "every asking's failure raised together, where more than one failed",
    };

    /// <summary>Whether a catch of <paramref name="type"/> can take memory that ran out, or a wrapper that carries it.</summary>
    private static bool MayBeMemory(ExpressionSyntax type)
        => Rightmost(type) is "Exception" or "SystemException" or "OutOfMemoryException" or "InsufficientMemoryException" or "AggregateException" or "TargetInvocationException" or "TypeInitializationException";

    /// <summary>
    /// The tests of an exception the tool's own types make - each a method that answers whether by one expression - by their
    /// type's name, their own and how many they take: what a filter that asks one is read by.
    /// </summary>
    private static ILookup<(string Name, int Takes), ExpressionSyntax> TestsOfAnException(IEnumerable<SyntaxNode> roots)
        => roots.SelectMany(root => root.DescendantNodes().OfType<MethodDeclarationSyntax>())
            .Where(method => method is { ExpressionBody: not null, ReturnType: PredefinedTypeSyntax { Keyword.RawKind: (int)SyntaxKind.BoolKeyword } }
                && method.ParameterList.Parameters.Any(parameter => parameter.Type is { } type && Rightmost(type).EndsWith("Exception", StringComparison.Ordinal)))
            .ToLookup(method => ($"{TypeOf(method)}.{method.Identifier.ValueText}", method.ParameterList.Parameters.Count), method => method.ExpressionBody!.Expression);

    /// <summary>
    /// Whether <paramref name="filter"/> is false of memory that ran out: it says so, asks for kinds that are none, or asks a
    /// test of the tool's own (<paramref name="tests"/>) whose every spelling is - one that comes back to itself read as one that
    /// is not.
    /// </summary>
    private static bool LetsMemoryThrough(ExpressionSyntax filter, ILookup<(string Name, int Takes), ExpressionSyntax> tests, params string[] within)
    {
        return Passes(filter);

        bool Passes(ExpressionSyntax asked)
            => asked switch
            {
                ParenthesizedExpressionSyntax parenthesized => Passes(parenthesized.Expression),
                BinaryExpressionSyntax { RawKind: (int)SyntaxKind.LogicalAndExpression } both => Passes(both.Left) || Passes(both.Right),
                BinaryExpressionSyntax { RawKind: (int)SyntaxKind.LogicalOrExpression } either => Passes(either.Left) && Passes(either.Right),
                PrefixUnaryExpressionSyntax { RawKind: (int)SyntaxKind.LogicalNotExpression, Operand: InvocationExpressionSyntax refused } => Rule(refused) is "OutOfMemory" or "EndsTheWork",
                InvocationExpressionSyntax each when Rule(each) == "EachIs" => each.ArgumentList.Arguments[^1].Expression is LambdaExpressionSyntax { ExpressionBody: { } part } && Passes(part),
                InvocationExpressionSyntax rule when Rule(rule) is { } name && MemoryPassings.Contains(name) => true,
                InvocationExpressionSyntax own => Own(own),
                BinaryExpressionSyntax { RawKind: (int)SyntaxKind.IsExpression, Right: TypeSyntax type } => !MayBeMemory(type),

                // A reading that is null of memory - a refusal, a failed asking's advice - matched where it is not.
                IsPatternExpressionSyntax { Expression: InvocationExpressionSyntax read } matched when Dotted(read.Expression) is "KnownCauses.RefusalBegun" or "FlowAdvice.OfFailure"
                    => matched.Pattern is not ConstantPatternSyntax,
                IsPatternExpressionSyntax { Expression: InvocationExpressionSyntax read, Pattern: RecursivePatternSyntax { Type: null, PropertyPatternClause: { } clause } } when Rule(read) is "Meaning" or "MeaningAmong"
                    => clause.Subpatterns.Any(property => property.ToString() is "Defect: true" or "Untold: not null"),
                IsPatternExpressionSyntax matched => Takes(matched.Pattern, _ => true) && !Takes(matched.Pattern, MayBeMemory),
                _ => false,
            };

        static string? Rule(InvocationExpressionSyntax asked) => Dotted(asked.Expression)?.Split('.') is [.., "KnownCauses", var name] ? name : null;

        bool Own(InvocationExpressionSyntax asked)
        {
            if (Dotted(asked.Expression) is not { } name)
            {
                return false;
            }

            foreach (var spelt in asked.Ancestors().OfType<BaseTypeDeclarationSyntax>().Select(type => $"{type.Identifier.ValueText}.{name}").Append(name))
            {
                if (tests[(spelt, asked.ArgumentList.Arguments.Count)].ToList() is [_, ..] made)
                {
                    return !within.Contains(spelt) && made.All(test => LetsMemoryThrough(test, tests, [.. within, spelt]));
                }
            }

            return false;
        }
    }

    /// <summary>
    /// Whether <paramref name="caught"/> leaves by a throw of what it caught alone: its last statement throws - what it
    /// caught as it came, or what is made of it - and nothing of it, the functions it only makes aside, returns, goes on with a
    /// loop or leaves one.
    /// </summary>
    private static bool LeavesByAThrow(CatchClauseSyntax caught)
    {
        var ofIt = caught.Declaration is { Identifier.ValueText: { Length: > 0 } name } && Mentions(caught.Block, name);

        return caught.Block.Statements.LastOrDefault() switch
            {
                ThrowStatementSyntax { Expression: null } => true,
                ThrowStatementSyntax => ofIt,
                ExpressionStatementSyntax { Expression: InvocationExpressionSyntax raised } => ofIt && Dotted(raised.Expression) is "ExceptionDispatchInfo.Throw",
                _ => false,
            }
            && !caught.Block.DescendantNodes(node => node is not (AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax))
                .Any(node => node is ReturnStatementSyntax or BreakStatementSyntax or ContinueStatementSyntax or GotoStatementSyntax or YieldStatementSyntax);
    }

    /// <summary>
    /// No table of these rows holds one key twice. An entry is written by its key (<c>[key] = value</c>), where the later of
    /// two takes the earlier's place and nothing is said, so a catch listed twice - as two changes merged leave it - would
    /// be held to one why and read by the other. Read from this file by the compiler's own parser. Red where a key of a
    /// table stands in it twice.
    /// </summary>
    [Fact]
    public void NoTableOfTheCatches_HoldsOneKeyTwice()
    {
        var file = Path.Combine(Prose.RepositoryRoot(), "tests", "dss-harness-test", "ArchitectureTests.Catches.cs");
        var keys = CSharpSyntaxTree.ParseText(File.ReadAllText(file), cancellationToken: TestContext.Current.CancellationToken)
            .GetRoot(TestContext.Current.CancellationToken)
            .DescendantNodes()
            .OfType<AssignmentExpressionSyntax>()
            .Where(entry => entry.Left is ImplicitElementAccessSyntax)
            .Select(entry => (
                Table: entry.FirstAncestorOrSelf<VariableDeclaratorSyntax>()!.Identifier.ValueText,
                Key: ((LiteralExpressionSyntax)((ImplicitElementAccessSyntax)entry.Left).ArgumentList.Arguments.Single().Expression).Token.ValueText))
            .ToList();

        Assert.Empty(keys.GroupBy(key => key).Where(held => held.Skip(1).Any()).Select(held => $"{held.Key.Table}: {held.Key.Key}"));
        Assert.Equal(UntoldTakers.Count, keys.Count(key => key.Table is nameof(UntoldTakers)));
    }

    /// <summary>
    /// The code a stop part way ends with reaches an answer only through the one factory that carries the place it was read
    /// from (<c>KnownCauses.PartWayOf.Outcome</c>): no source reads <c>ExitCode</c> off what <c>KnownCauses.PartWay</c>
    /// answered - called in place, or held in a name of the same member - so a 13 for a place the walk could not see past
    /// never goes out without the place (<c>CommandOutcome.Untold</c>) for whoever composes the work to hand on. Read from
    /// every source of the tool by the compiler's own parser.
    /// </summary>
    [Fact]
    public void TheCodeOfAStopPartWay_ReachesAnAnswerOnlyThroughTheFactoryThatCarriesItsPlace()
    {
        var read = new List<string>();

        foreach (var (relative, lines) in SourcesUnderSrc())
        {
            var root = CSharpSyntaxTree.ParseText(string.Join('\n', lines), cancellationToken: TestContext.Current.CancellationToken)
                .GetRoot(TestContext.Current.CancellationToken);
            var named = root.DescendantNodes().OfType<VariableDeclaratorSyntax>()
                .Where(declared => declared.Initializer?.Value is InvocationExpressionSyntax call && StopPartWay(call))
                .Select(declared => (declared.FirstAncestorOrSelf<MemberDeclarationSyntax>(), declared.Identifier.ValueText))
                .Concat(root.DescendantNodes().OfType<AssignmentExpressionSyntax>()
                    .Where(assigned => assigned.Right is InvocationExpressionSyntax call && StopPartWay(call))
                    .Select(assigned => (assigned.FirstAncestorOrSelf<MemberDeclarationSyntax>(), assigned.Left.ToString())))
                .ToHashSet();

            read.AddRange(root.DescendantNodes().OfType<MemberAccessExpressionSyntax>()
                .Where(access => access.Name.Identifier.ValueText is "ExitCode"
                    && ((access.Expression is InvocationExpressionSyntax call && StopPartWay(call))
                        || named.Contains((access.FirstAncestorOrSelf<MemberDeclarationSyntax>(), access.Expression.ToString()))))
                .Select(access => $"{relative}:{access.GetLocation().GetLineSpan().StartLinePosition.Line + 1}: {access}"));
        }

        Assert.Empty(read);
    }

    /// <summary>
    /// The tool's own sources compiled once as its build reads them (<see cref="SourcesCompiled"/>), for every row that reads
    /// what a name binds to: one compilation, bound as each row asks, however many rows read it.
    /// </summary>
    private static readonly Lazy<CSharpCompilation> ToolCompiled = new(SourcesCompiled);

    /// <summary>
    /// The members that carry a place only <c>KnownCauses</c> may set, so the place and the code and words it ends with
    /// never disagree: the place a raised end carries (<c>HarnessException.Untold</c>), the stop part way an answer carries -
    /// its words, its place and what a stop beside it left (<c>CommandOutcome.StoppedPartWay</c>) - and the place of the stop
    /// itself and what a stop beside it left (<c>KnownCauses.PartWayOf.Untold</c>, <c>KnownCauses.PartWayOf.Left</c>), by
    /// their types' metadata names.
    /// </summary>
    private static readonly (string Type, string Member)[] PlaceCarriers =
    [
        ("DssHarness.Core.Results.HarnessException", "Untold"),
        ("DssHarness.Core.Results.CommandOutcome", "StoppedPartWay"),
        ("DssHarness.Core.Results.KnownCauses+PartWayOf", "Untold"),
        ("DssHarness.Core.Results.KnownCauses+PartWayOf", "Left"),
    ];

    /// <summary>
    /// The place a raised end carries and the stop part way an answer carries (<see cref="PlaceCarriers"/>) are set by
    /// <c>KnownCauses</c> alone - its refusal of a place (<c>Refusal</c>), the refusal of work that cannot answer a step
    /// whose answer carries one (<c>RefusalOf</c>), an end met beside one (<c>Beside</c>), an end met beside another failure
    /// (<c>BesideFailure</c>), an end said in the words of the work it ended (<c>InOtherWords</c>), the one maker of an
    /// answer a place stopped part way, and an answer of its own words that carries the place its work ended on
    /// (<c>Carrying</c>) - so the place and the code and words it ends with never disagree: no other source sets any, in
    /// whatever shape the value comes - made by a creation that names its type or a target-typed one, or copied, however
    /// it was got. Each setting is found by what it binds to in the tool's own compilation (<see cref="ToolCompiled"/>),
    /// read where that compilation says no error, so a member of the same name another type declares is never taken for
    /// one, nor one missed by how its value was spelt.
    /// </summary>
    [Fact]
    public void ThePlaceARaisedEndCarries_IsSetByKnownCausesAlone()
        => Assert.Empty(CarriersSet(
            ToolCompiled.Value,
            tree => Path.IsPathFullyQualified(tree.FilePath)
                && Path.GetRelativePath(Src(), tree.FilePath).Replace('/', '\\') is var relative
                && !string.Equals(relative, @"DssHarness.Core\Results\KnownCauses.cs", StringComparison.Ordinal)
                    ? relative
                    : null));

    /// <summary>
    /// A setting of a carrier of a place (<see cref="PlaceCarriers"/>) is found by what it binds to, in each shape the value
    /// comes in: made by a creation that names its type or a target-typed one, and copied from a local an awaited call
    /// set, from what a method of its own file makes, from a property of a type another file declares, from a pattern's
    /// variable and from a loop's - and never a member of the same name another type declares, made or copied. Read of
    /// sources compiled with the tool as it is built, which compile with no error.
    /// </summary>
    [Fact]
    public void ASettingOfACarrierOfAPlace_IsFound_ByWhatItBindsTo()
    {
        string[] lines =
        [
            "namespace Control;",
            "using DssHarness.Core.FileSystem;",
            "using DssHarness.Core.Results;",
            "public sealed record Moves(string[] By)",
            "{",
            "    public string? Untold { get; init; }",
            "}",
            "public static class Shapes",
            "{",
            "    private static readonly UntoldPathException Place = new(\"/tree/x\", \"/tree\", \"is shut\");",
            "    public static HarnessException Named() => new HarnessException(HarnessExit.Refused, \"no\") { Untold = Place }; // found",
            "    public static KnownCauses.PartWayOf Typed() => new(HarnessExit.Refused, \"no\") { Untold = Place }; // found",
            "    public static Moves Table() => new([]) { Untold = \"under another root\" };",
            "    public static async Task<CommandOutcome> Awaited(Task<CommandOutcome> making)",
            "    {",
            "        var made = await making;",
            "        return made with { StoppedPartWay = null }; // found",
            "    }",
            "    public static CommandOutcome Own() => Refused() with { StoppedPartWay = new(HarnessExit.Refused, \"no\") }; // found",
            "    private static CommandOutcome Refused() => CommandOutcome.Failed(HarnessExit.Refused, \"no\");",
            "    public static CommandOutcome Held(Holder holder) => holder.Outcome with { StoppedPartWay = null }; // found",
            "    public static CommandOutcome? Matched(object any) => any is CommandOutcome found ? found with { StoppedPartWay = null } : null; // found",
            "    public static IEnumerable<CommandOutcome> Each(IEnumerable<CommandOutcome> outcomes)",
            "    {",
            "        foreach (var outcome in outcomes)",
            "        {",
            "            yield return outcome with { StoppedPartWay = null }; // found",
            "        }",
            "    }",
            "    public static KnownCauses.PartWayOf Copied(KnownCauses.PartWayOf stop) => stop with { Untold = Place }; // found",
            "    public static KnownCauses.PartWayOf Leaving(KnownCauses.PartWayOf stop) => stop with { Left = \"'x.part', the copy made for 'x', could not be removed\" }; // found",
            "    public static Moves Kept(Moves moves) => moves with { Untold = \"in the home of the user it runs it as\" };",
            "}",
        ];
        string[] other =
        [
            "namespace Control;",
            "using DssHarness.Core.Results;",
            "public sealed record Holder(CommandOutcome Outcome);",
        ];
        SyntaxTree[] control =
        [
            CSharpSyntaxTree.ParseText(string.Join('\n', lines), AsBuilt, "Control.cs", cancellationToken: TestContext.Current.CancellationToken),
            CSharpSyntaxTree.ParseText(string.Join('\n', other), AsBuilt, "Other.cs", cancellationToken: TestContext.Current.CancellationToken),
        ];
        var compilation = ToolCompiled.Value.AddSyntaxTrees(control);

        Assert.All(control, tree => Assert.Empty(compilation.GetSemanticModel(tree).GetDiagnostics(cancellationToken: TestContext.Current.CancellationToken)
            .Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)));
        Assert.Equal(
            lines.Select((line, at) => (Line: line, At: at + 1)).Where(line => line.Line.EndsWith("// found", StringComparison.Ordinal)).Select(line => $"Control.cs:{line.At}"),
            CarriersSet(compilation, tree => control.Contains(tree) ? tree.FilePath : null));
    }

    /// <summary>
    /// Each setting, in <paramref name="compilation"/>'s sources, of a carrier of a place only <c>KnownCauses</c> may set
    /// (<see cref="PlaceCarriers"/>), as <paramref name="named"/> names its source, with its line: each assignment to a
    /// member of a carrier's name is bound, and found where it binds to a carrier; and one that binds to nothing, or whose
    /// value the compilation says an error of, is found too, with why, for the row cannot tell what it sets - in the order
    /// of the sources and of their lines. A carrier the compilation declares nowhere is found as well.
    /// </summary>
    /// <param name="compilation">The sources, compiled.</param>
    /// <param name="named">The name a source is said by; <see langword="null"/> for one that is not read.</param>
    private static List<string> CarriersSet(CSharpCompilation compilation, Func<SyntaxTree, string?> named)
        => [.. Settings(compilation, named, PlaceCarriers).Select(setting => setting.At)];

    /// <summary>
    /// The two marks only their makers give a failure (<c>HarnessException.CachesLock</c>, <c>HarnessException.MarkerUnread</c>),
    /// by their type's metadata name.
    /// </summary>
    private static readonly (string Type, string Member)[] MarkCarriers =
    [
        ("DssHarness.Core.Results.HarnessException", "CachesLock"),
        ("DssHarness.Core.Results.HarnessException", "MarkerUnread"),
    ];

    /// <summary>
    /// Where each mark only its maker gives (<see cref="MarkCarriers"/>) is set, by source and member: the one copy that marks a
    /// failure already raised (<c>KnownCauses.Remarked</c>), and, for a marker that cannot be read, the host's answer of a
    /// copy it left for one (<c>RemoteSyncTransport.RemoveCopyAsync</c>).
    /// </summary>
    private static readonly Dictionary<string, string[]> MarkMakers = new(StringComparer.Ordinal)
    {
        ["CachesLock"] = [@"DssHarness.Core\Results\KnownCauses.cs|KnownCauses.Remarked"],
        ["MarkerUnread"] = [@"DssHarness.Core\Results\KnownCauses.cs|KnownCauses.Remarked", @"DssHarness.Core\Sync\RemoteSyncTransport.cs|RemoteSyncTransport.RemoveCopyAsync"],
    };

    /// <summary>
    /// The marks only their makers give a failure (<see cref="MarkCarriers"/>) are set where <see cref="MarkMakers"/> says
    /// alone - the workflow cache's lock inside the one copy that marks a failure already raised, a copy's unread marker there
    /// and in the host's answer of a copy it left for one - and at each of those: never set on a failure by another source or
    /// member, made or copied, found by what each setting binds to in the tool's own compilation (<see cref="ToolCompiled"/>).
    /// </summary>
    [Fact]
    public void TheMarksOnlyTheirMakersGive_AreSetByThoseMakersAlone()
    {
        var set = Settings(
            ToolCompiled.Value,
            tree => Path.IsPathFullyQualified(tree.FilePath) ? Path.GetRelativePath(Src(), tree.FilePath).Replace('/', '\\') : null,
            MarkCarriers);

        Assert.Equal(
            [.. MarkMakers.SelectMany(maker => maker.Value.Select(within => $"{maker.Key} in {within}")).Order(StringComparer.Ordinal)],
            [.. set.Select(setting => setting.Within is null ? setting.At : $"{setting.Carrier} in {setting.File}|{setting.Within}").Distinct().Order(StringComparer.Ordinal)]);
        Assert.Contains(
            Prose.Words("each set by its one maker alone, and by the host's answer of a copy it left for a marker it could not read (`ArchitectureTests.TheMarksOnlyTheirMakersGive_AreSetByThoseMakersAlone`)"),
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// Each setting, in <paramref name="compilation"/>'s sources, of a member <paramref name="table"/> names, as
    /// <paramref name="named"/> names its source: where it is, which member it sets and the member it is set within (a lambda's
    /// or a local function's read as the member that holds it); one that binds to nothing, or whose value the compilation says
    /// an error of, with why and no member it is set within, for the row cannot tell what it sets - and a member the table
    /// names that the compilation declares nowhere, or more than once. In the order of the sources and of their lines.
    /// </summary>
    /// <param name="compilation">The sources, compiled.</param>
    /// <param name="named">The name of a source to read; null for one not to.</param>
    /// <param name="table">The members looked for, by their types' metadata names.</param>
    private static List<(string At, string File, string Carrier, string? Within)> Settings(
        CSharpCompilation compilation,
        Func<SyntaxTree, string?> named,
        IReadOnlyList<(string Type, string Member)> table)
    {
        var found = new List<(string At, string File, string Carrier, string? Within)>();
        var carriers = new HashSet<ISymbol>(SymbolEqualityComparer.Default);

        foreach (var (type, member) in table)
        {
            if (compilation.GetTypeByMetadataName(type)?.GetMembers(member) is [var carrier])
            {
                carriers.Add(carrier);
            }
            else
            {
                found.Add(($"{type}.{member} is declared nowhere, or more than once", string.Empty, member, null));
            }
        }

        foreach (var tree in compilation.SyntaxTrees)
        {
            if (named(tree) is not { } name)
            {
                continue;
            }

            SemanticModel? model = null;

            foreach (var assigned in tree.GetRoot(TestContext.Current.CancellationToken).DescendantNodes().OfType<AssignmentExpressionSyntax>()
                .Where(assigned => (assigned.Left as SimpleNameSyntax ?? (assigned.Left as MemberAccessExpressionSyntax)?.Name)?.Identifier.ValueText is { } member
                    && table.Any(carrier => string.Equals(carrier.Member, member, StringComparison.Ordinal))))
            {
                model ??= compilation.GetSemanticModel(tree);
                var at = $"{name}:{assigned.GetLocation().GetLineSpan().StartLinePosition.Line + 1}";
                var errors = model.GetDiagnostics((assigned.Parent?.Parent ?? assigned).Span, TestContext.Current.CancellationToken)
                    .Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
                    .ToList();

                if (errors.Count > 0)
                {
                    found.AddRange(errors.Select(error => ($"{at}: {error.Id} {error.GetMessage(System.Globalization.CultureInfo.InvariantCulture)}", name, string.Empty, (string?)null)));
                }
                else if (model.GetSymbolInfo(assigned.Left, TestContext.Current.CancellationToken).Symbol is not { } bound)
                {
                    found.Add(($"{at}: binds to nothing", name, string.Empty, null));
                }
                else if (carriers.Contains(bound.OriginalDefinition))
                {
                    var within = model.GetEnclosingSymbol(assigned.SpanStart, TestContext.Current.CancellationToken);

                    while (within is IMethodSymbol { MethodKind: MethodKind.AnonymousFunction or MethodKind.LocalFunction })
                    {
                        within = within.ContainingSymbol;
                    }

                    found.Add((at, name, bound.Name, within is null ? $"{at}: set within nothing" : $"{within.ContainingType?.Name}.{(within is IMethodSymbol { AssociatedSymbol: { } property } ? property.Name : within.Name)}"));
                }
            }
        }

        return found;
    }

    /// <summary>
    /// A catch whose filter asks the one reader of a place's end - the refusal of the run, or what an end means - is read
    /// by what its pattern says of every untold place: one that asks only that there is a refusal, or that names what every
    /// place means, takes each, so a later catch of its try takes none; one that asks there is none takes none; and one
    /// that names more of the refusal, or of what it means, than the row can tell takes some, so a later catch of its try
    /// takes the rest - never read as taking every place for a pattern of any property.
    /// </summary>
    [Fact]
    public void ACatchAskingTheRefusalOfTheRun_IsReadByWhatItsPatternSays()
    {
        string[] lines =
        [
            "class Shapes",
            "{",
            "    void Each()",
            "    {",
            "        try { } catch (Exception ex) when (KnownCauses.RefusalOfTheRun(ex) is { } ending) { } catch (Exception) { }",
            "        try { } catch (Exception ex) when (KnownCauses.RefusalOfTheRun(ex) is not null) { } catch (Exception) { }",
            "        try { } catch (Exception ex) when (KnownCauses.RefusalOfTheRun(ex) is null) { } catch (Exception) { }",
            "        try { } catch (Exception ex) when (KnownCauses.RefusalOfTheRun(ex) is { ExitCode: 13 }) { } catch (Exception) { }",
            "        try { } catch (Exception ex) when (KnownCauses.Meaning(ex) is { Defect: false, Untold: { } }) { } catch (Exception) { }",
            "        try { } catch (Exception ex) when (KnownCauses.Meaning(ex) is { Defect: false, ExitCode: 13 }) { } catch (Exception) { }",
            "        try { } catch (Exception ex) when (KnownCauses.RefusalBegun(ex) is { } ending) { } catch (Exception) { }",
            "    }",
            "}",
        ];
        var root = CSharpSyntaxTree.ParseText(string.Join('\n', lines), cancellationToken: TestContext.Current.CancellationToken).GetRoot(TestContext.Current.CancellationToken);
        var file = new SourceFile("Control.cs", root);

        Assert.Equal(
            ["5:1", "6:1", "7:2", "8:1", "8:2", "9:1", "10:1", "10:2", "11:1"],
            root.DescendantNodes().OfType<CatchClauseSyntax>()
                .Where(caught => TakesUntold(caught, file))
                .Select(caught => $"{caught.GetLocation().GetLineSpan().StartLinePosition.Line + 1}:{((TryStatementSyntax)caught.Parent!).Catches.IndexOf(caught) + 1}"));
    }

    /// <summary>
    /// No source reads a cancellation by its type alone, as a stop or as a bound's end: every catch of one
    /// (<see cref="OperationCanceledException"/>, <see cref="TaskCanceledException"/>), and every test of either type - an
    /// <c>is</c>, a pattern, a switch's arm - stands beside a reading of whose it is, in its filter, its chain of
    /// <c>&amp;&amp;</c>s or its arm's <c>when</c>: a token of its own asked whether it is cancelled
    /// (<c>IsCancellationRequested</c>, not negated), or the one reading of a cancellation (<c>KnownCauses.Stop</c>, either
    /// way, or over what an end began as: <c>KnownCauses.Stopped</c>, <c>KnownCauses.StoppedWithoutDefect</c>); else its catch raises what it caught as it came, or stands in <see cref="CancellationsHandedOn"/> with why. The
    /// system's abort of a call is a cancellation on no token, a file failure (<c>KnownCauses.FileFailure</c>): read by its
    /// type alone it would be said as a stop nobody gave, a bound that never ran out, or no failure at all. And each entry of
    /// the table still stands. Read from every source of the tool by the compiler's own parser.
    /// </summary>
    [Fact]
    public void NoSource_ReadsACancellationByItsTypeAlone_AsAStopOrABoundsEnd()
    {
        var unread = new List<string>();
        var handedOn = new HashSet<string>(StringComparer.Ordinal);

        foreach (var (relative, lines) in SourcesUnderSrc().Where(source => !string.Equals(source.Relative, @"DssHarness.Core\Results\KnownCauses.cs", StringComparison.Ordinal)))
        {
            var root = CSharpSyntaxTree.ParseText(string.Join('\n', lines), cancellationToken: TestContext.Current.CancellationToken)
                .GetRoot(TestContext.Current.CancellationToken);
            var counted = new Dictionary<string, int>(StringComparer.Ordinal);

            foreach (var node in root.DescendantNodes())
            {
                var read = node switch
                {
                    CatchClauseSyntax { Declaration.Type: var type } caught when Cancellation(type)
                        => (caught.Filter is { } filter && ReadsWhose(filter.FilterExpression)) || RaisedAsItCame(caught.Block),
                    BinaryExpressionSyntax { RawKind: (int)SyntaxKind.IsExpression, Right: TypeSyntax type } typed when Cancellation(type) => ReadsWhose(Chain(typed)),
                    IsPatternExpressionSyntax matched when NamesACancellation(matched.Pattern) => ReadsWhose(Chain(matched)),
                    SwitchExpressionArmSyntax arm when NamesACancellation(arm.Pattern) => arm.WhenClause is { } clause && ReadsWhose(clause.Condition),
                    CasePatternSwitchLabelSyntax label when NamesACancellation(label.Pattern) => label.WhenClause is { } clause && ReadsWhose(clause.Condition),
                    _ => true,
                };

                if (read)
                {
                    continue;
                }

                var member = $"{relative}|{TypeOf(node)}.{MemberOf(node)}";
                var site = $"{member}#{counted[member] = counted.GetValueOrDefault(member) + 1}";

                if (CancellationsHandedOn.ContainsKey(site))
                {
                    handedOn.Add(site);
                    continue;
                }

                unread.Add($"{site} ({relative}:{node.GetLocation().GetLineSpan().StartLinePosition.Line + 1}): '{string.Join(' ', node.ToString().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))}' reads a cancellation by its type alone; ask its own token or KnownCauses.Stop");
            }
        }

        var stale = CancellationsHandedOn.Keys.Where(site => !handedOn.Contains(site)).ToList();

        Assert.Empty(unread);
        Assert.Empty(stale);
        Assert.Contains(
            Prose.Words(
                $"no source reads a cancellation by its type alone (`{nameof(ArchitectureTests)}.{nameof(NoSource_ReadsACancellationByItsTypeAlone_AsAStopOrABoundsEnd)}`)"),
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The places that take a cancellation by its type and hand it on as it was raised, reading nothing of it, by
    /// <c>{file relative to src}|{Type}.{Member}#{n}</c> - the n-th such place of its member - with why.
    /// </summary>
    private static readonly Dictionary<string, string> CancellationsHandedOn = new(StringComparer.Ordinal)
    {
        [@"DssHarness.Core\FileSystem\PhysicalFileSystem.cs|PhysicalFileSystem.ReplaceWithAsync#1"] = "Windows' own move's abort, handed to the one reading of a failed Windows file call by the caller's token (PhysicalFileSystem.Aborted)",
        [@"DssHarness.Core\Results\TaskEnding.cs|TaskEnding.RaisedBy#1"] = "what an ended task raised, handed back as it was raised, token and all, for its reader to read (TaskEnding.RaisedBy)",
    };

    /// <summary>
    /// No source takes an end of this tool's by its type alone, a defect among them: every catch of one
    /// (<c>HarnessException</c>), and every test of that type a catch's filter makes - an <c>is</c>, a pattern that
    /// takes it - stands beside a reading that lets an end raised in a defect's code (70) pass, in its filter's chain of
    /// <c>&amp;&amp;</c>s: the one rule of the end a catch may answer as its own (<c>KnownCauses.Answerable</c>), another
    /// rule of that class that lets every defect pass (<see cref="DefectPassings"/>), or a test of the code it was raised in
    /// that names no defect's; else its catch raises what it caught as it came. So does every other test of that type - in
    /// a catch's body, a reading a filter asks, a switch's arm or case, beside its <c>when</c> - or it is listed with why
    /// no defect reaches it, or it reads one as the defect it is (<see cref="EndsReadByTypeBeyondACatch"/>). The one reader of an end reads a 70 as the
    /// defect it is wherever it is raised (<c>KnownCauses.Meaning</c>): taken by its type it would be answered as a refusal
    /// or a failure of the catch's own, its code handed on and its record lost. And the architecture says so. Read from
    /// every source of the tool by the compiler's own parser.
    /// </summary>
    [Fact]
    public void NoSource_TakesAnEndOfThisToolsByItsTypeAlone_ADefectAmongThem()
    {
        var unread = new List<string>();
        var listed = new HashSet<string>(StringComparer.Ordinal);

        foreach (var (relative, lines) in SourcesUnderSrc().Where(source => !string.Equals(source.Relative, @"DssHarness.Core\Results\KnownCauses.cs", StringComparison.Ordinal)))
        {
            var root = CSharpSyntaxTree.ParseText(string.Join('\n', lines), cancellationToken: TestContext.Current.CancellationToken)
                .GetRoot(TestContext.Current.CancellationToken);
            var counted = new Dictionary<string, int>(StringComparer.Ordinal);

            foreach (var node in root.DescendantNodes())
            {
                if (LetsADefectPassAt(node))
                {
                    continue;
                }

                var said = $"'{string.Join(' ', node.ToString().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).Split('{')[0].Trim()}' takes an end of this tool's by its type alone; ask KnownCauses.Answerable";
                var line = node.GetLocation().GetLineSpan().StartLinePosition.Line + 1;

                if (node is CatchClauseSyntax || InAFilter(node))
                {
                    unread.Add($"{relative}:{line}: {said}");
                    continue;
                }

                var member = $"{relative}|{TypeOf(node)}.{MemberOf(node)}";
                var site = $"{member}#{counted[member] = counted.GetValueOrDefault(member) + 1}";

                if (EndsReadByTypeBeyondACatch.ContainsKey(site))
                {
                    listed.Add(site);
                    continue;
                }

                unread.Add($"{site} ({relative}:{line}): {said}, or list it with why no defect reaches it or it raises one as the defect it is");
            }
        }

        Assert.Equal(string.Empty, string.Join(Environment.NewLine, unread));
        Assert.Equal(string.Empty, string.Join(Environment.NewLine, EndsReadByTypeBeyondACatch.Keys.Where(site => !listed.Contains(site))));
        Assert.Contains(
            Prose.Words(
                $"no source takes an end of this tool's by its type alone (`{nameof(ArchitectureTests)}.{nameof(NoSource_TakesAnEndOfThisToolsByItsTypeAlone_ADefectAmongThem)}`)"),
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The tests of an end of this tool's by its type made beyond a catch and its filter, by
    /// <c>{file relative to src}|{Type}.{Member}#{n}</c> - the n-th such test of its member - with why no defect reaches it
    /// there, or it reads one as the defect it is (<see cref="NoSource_TakesAnEndOfThisToolsByItsTypeAlone_ADefectAmongThem"/>).
    /// </summary>
    private static readonly Dictionary<string, string> EndsReadByTypeBeyondACatch = new(StringComparer.Ordinal)
    {
        [@"DssHarness.Core\Application\Hosting\SyncServeHandler.cs|SyncServeHandler.ArrivedOtherwise#1"] = "asks the mark only a file that arrived otherwise (HarnessExit.FileFailed) or a host's unreported work (HarnessExit.HostUnavailable) is made with, never a defect's",
        [@"DssHarness.Core\Execution\LegVerdict.cs|Verdicts.Named#1"] = "asked only where no defect is among what the work raised (Verdicts.ForFailure); the mark is a sync's unmeasured end's",
        [@"DssHarness.Core\Execution\MachineWideFile.cs|MachineWideFile.Unread#1"] = "asks the table of the refusals its own reader raised for a file that does not read, by the exception itself: no defect is ever put in it",
        [@"DssHarness.Core\Execution\SystemsClaim.cs|ClaimLeftException.Alone#1"] = "asks for the end a claim left is raised as, told by what it carries: never a defect's",
        [@"DssHarness.Core\Orchestration\AgentService.cs|AgentService.TreeUnread#1"] = "asks the mark only the reading of an agent's tree makes, in a failure's code (HarnessExit.CommandFailed): never a defect's",
        [@"DssHarness.Core\Orchestration\OrchestrationStore.cs|OrchestrationStore.UnreadBesideMark#1"] = "asks the mark only a record that does not read is made with, in its own code: never a defect's",
        [@"DssHarness.Core\Orchestration\OrchestrationStore.cs|OrchestrationStore.HowUnread#1"] = "asks the mark only a record that does not read is made with, in its own code: never a defect's",
        [@"DssHarness.Core\Orchestration\OrchestrationStore.cs|OrchestrationStore.ViewsIndexUnkeptHeld#1"] = "asks the mark only a record that does not read is made with, of an end its catch let through as no defect (KnownCauses.Answerable)",
        [@"DssHarness.Core\Results\Unanswered.cs|Unanswered.Is#1"] = "asks the mark only git's failing is made with (GitFailure.Of), in its own code: never a defect's",
        [@"DssHarness.Core\Results\Unanswered.cs|Unanswered.Ending#1"] = "asks the mark only this member makes, in the unmeasured code: never a defect's",
        [@"DssHarness.Core\Results\HarnessException.cs|HarnessException.CauseOf#1"] = "reads the words an end was raised with, before any its readers added; it answers nothing, the end goes on as it came",
        [@"DssHarness.Core\Runs\HostRestarts.cs|HostRestarts.On#1"] = "asks the mark only the end of a host's run is made with (KnownCauses.EndOfAHostsRun), in the code the host ended in: never a defect's",
        [@"DssHarness.Core\Sync\SyncPieces.cs|SyncPieces.PutNothing#1"] = "asks the mark only a file that arrived otherwise (HarnessExit.FileFailed) or a host's unreported work (HarnessExit.HostUnavailable) is made with, never a defect's",
        [@"DssHarness.Core\Sync\SyncPieces.cs|SyncPieces.Unanswered#1"] = "taken only where it carries a host's unreported work, in the code of a host unreached (HostOutages.UnreportedIn): never a defect's",
        [@"DssHarness.Core\Sync\SyncRefusals.cs|SyncRefusals.Refusal#1"] = "reads what an end carries for the words of the write it ended; the end itself is raised beside, as it came",
        [@"DssHarness.Core\Sync\SyncService.cs|SyncService.EndOf#1"] = "asked only of an end its one asker let through as no defect (SyncService.StopOf, KnownCauses.Answerable); the mark is a sync's unmeasured end's",
        [@"DssHarness.Core\Worktrees\HostCopyRemover.cs|HostCopyRemover.DealWithEachAsync#1"] = "reads what letting the lock files go met, which is a failure no place made or a place alone, never a defect (LockAttempts.Met, RunLock.WhileHeldAsync)",
        [@"DssHarness.Core\Worktrees\WorktreeService.cs|WorktreeService.ListAsync#1"] = "asks the mark only the reading of a tree's directory makes, in a failure's code (HarnessExit.CommandFailed): never a defect's",
    };

    /// <summary>
    /// The row that holds every catch of an end of this tool's to letting a defect pass reads each form of it alike: a
    /// catch that asks the one rule, another rule that lets a defect pass, or a code that names no defect's, and one that
    /// raises what it caught as it came, are read; one that takes the type alone, asks the rule only on one side of an
    /// <c>||</c> or negated, tests a code a defect's could be, or takes the type in a filter's test with no such reading
    /// beside it, is not - and a filter's <c>not</c> of the type takes none of it. Beyond a catch alike: a test of the type in
    /// codes no defect has, or beside the rule, is read; one by the type alone, in a defect's code, or beside a reading of
    /// its own that is not the rule's, is not.
    /// </summary>
    [Fact]
    public void ACatchOfAnEndOfThisTools_IsReadByWhetherItLetsADefectPass()
    {
        string[] lines =
        [
            "class Shapes",
            "{",
            "    void Each()",
            "    {",
            "        try { } catch (HarnessException ex) when (KnownCauses.Answerable(ex)) { }",
            "        try { } catch (HarnessException ex) when (KnownCauses.Answerable(ex) && (ex.Changed || ex.Unreadable)) { }",
            "        try { } catch (HarnessException ex) when (ex.ExitCode is HarnessExit.Refused or HarnessExit.FileFailed) { }",
            "        try { } catch (HarnessException ex) when (HarnessExit.Failed(ex.ExitCode) && ex.Untold is null) { }",
            "        try { } catch (HarnessException ex) when (KnownCauses.Unplaced(ex)) { }",
            "        try { } catch (HarnessException) { Undo(); throw; }",
            "        try { } catch (Exception ex) when (KnownCauses.FileFailure(ex) || KnownCauses.Answerable(ex)) { }",
            "        try { } catch (Exception ex) when (ex is HarnessException failed && HarnessExit.Failed(failed.ExitCode)) { }",
            "        try { } catch (Exception ex) when (ex is not (UntoldPathException or HarnessException)) { }",
            "        try { } catch (HarnessException ex) { }",
            "        try { } catch (HarnessException ex) when (ex.Unreadable) { }",
            "        try { } catch (HarnessException ex) when (ex.Changed || KnownCauses.Answerable(ex)) { }",
            "        try { } catch (HarnessException ex) when (!KnownCauses.Answerable(ex)) { }",
            "        try { } catch (HarnessException ex) when (ex.ExitCode is not HarnessExit.Refused) { }",
            "        try { } catch (HarnessException ex) when (ex.ExitCode == code) { }",
            "        try { } catch (Exception ex) when (KnownCauses.FileFailure(ex) || ex is HarnessException) { }",
            "        try { } catch (Exception ex) when (ex is HarnessException or ProgramStartException) { }",
            "        try { } catch (Exception ex) when (ex is HarnessException unread && RunLock.Unread(unread)) { }",
            "        var a = ex is HarnessException { ExitCode: HarnessExit.Refused or LegExit.InputsMoved };",
            "        var b = KnownCauses.Answerable(ex) && ex is HarnessException { Unreadable: true };",
            "        var c = ex switch { HarnessException refused when KnownCauses.Answerable(refused) => 1, _ => 0 };",
            "        var d = ex is HarnessException ? 1 : 0;",
            "        var e = ex switch { HarnessException refused => 1, _ => 0 };",
            "        var f = ex is HarnessException { ExitCode: HarnessExit.InternalError };",
            "        var g = ex switch { HarnessException refused when !KnownCauses.Meaning(refused).Defect => 1, _ => 0 };",
            "    }",
            "}",
        ];
        var root = CSharpSyntaxTree.ParseText(string.Join('\n', lines), cancellationToken: TestContext.Current.CancellationToken).GetRoot(TestContext.Current.CancellationToken);

        Assert.Equal(
            ["14", "15", "16", "17", "18", "19", "20", "21", "22", "26", "27", "28", "29"],
            root.DescendantNodes()
                .Where(node => !LetsADefectPassAt(node))
                .Select(node => $"{node.GetLocation().GetLineSpan().StartLinePosition.Line + 1}")
                .Distinct(StringComparer.Ordinal));
    }

    /// <summary>Whether <paramref name="type"/> names an end of this tool's, <c>HarnessException</c>.</summary>
    private static bool AnEndOfThisTools(ExpressionSyntax type) => Rightmost(type) == "HarnessException";

    /// <summary>Whether <paramref name="test"/> stands in a catch's filter.</summary>
    private static bool InAFilter(SyntaxNode test) => test.Ancestors().Any(node => node is CatchFilterClauseSyntax);

    /// <summary>
    /// Whether <paramref name="pattern"/> takes a type <paramref name="asked"/> takes: one it names that a match can be - in
    /// its alternatives and its parts, never under a <c>not</c>, which takes none of what it names.
    /// </summary>
    private static bool Takes(PatternSyntax pattern, Func<ExpressionSyntax, bool> asked)
        => pattern switch
        {
            ParenthesizedPatternSyntax parenthesized => Takes(parenthesized.Pattern, asked),
            UnaryPatternSyntax => false,
            BinaryPatternSyntax either => Takes(either.Left, asked) || Takes(either.Right, asked),
            TypePatternSyntax typed => asked(typed.Type),
            DeclarationPatternSyntax declared => asked(declared.Type),
            RecursivePatternSyntax { Type: { } type } => asked(type),
            ConstantPatternSyntax { Expression: NameSyntax or MemberAccessExpressionSyntax } named => asked(named.Expression),
            _ => false,
        };

    /// <summary>
    /// The rules of <c>KnownCauses</c> besides <c>Answerable</c> that are false for every end raised in a defect's code, as
    /// the one reader of an end reads it: a catch whose filter asks one lets every defect pass.
    /// </summary>
    private static readonly string[] DefectPassings = ["Answerable", "Unplaced", "UnplacedOrPlace", "NothingToSay", "StoppedWithoutDefect", "StoppedWithNothingToSay"];

    /// <summary>
    /// Whether one of <paramref name="condition"/>'s <c>&amp;&amp;</c>s lets an end raised in a defect's code pass: a rule
    /// of <c>KnownCauses</c> that is false for each asked, not negated (<see cref="DefectPassings"/>), or the code it was
    /// raised in tested against named codes none of which is a defect's - by <c>==</c>, by a pattern of codes alone, or as
    /// a failure (<c>HarnessExit.Failed</c>).
    /// </summary>
    private static bool LetsADefectPass(ExpressionSyntax condition)
        => condition switch
        {
            ParenthesizedExpressionSyntax parenthesized => LetsADefectPass(parenthesized.Expression),
            BinaryExpressionSyntax { RawKind: (int)SyntaxKind.LogicalAndExpression } both => LetsADefectPass(both.Left) || LetsADefectPass(both.Right),
            InvocationExpressionSyntax call when Dotted(call.Expression) is { } called
                && DefectPassings.Any(rule => called == $"KnownCauses.{rule}" || called.EndsWith($".KnownCauses.{rule}", StringComparison.Ordinal)) => true,
            InvocationExpressionSyntax { ArgumentList.Arguments: [{ Expression: MemberAccessExpressionSyntax { Name.Identifier.ValueText: "ExitCode" } }] } call
                => Dotted(call.Expression) is "HarnessExit.Failed" or "Results.HarnessExit.Failed",
            BinaryExpressionSyntax { RawKind: (int)SyntaxKind.EqualsExpression, Left: MemberAccessExpressionSyntax { Name.Identifier.ValueText: "ExitCode" }, Right: var code }
                => ANamedCodeNoDefects(code),
            IsPatternExpressionSyntax { Expression: MemberAccessExpressionSyntax { Name.Identifier.ValueText: "ExitCode" }, Pattern: var codes } => NamedCodesNoDefects(codes),
            _ => false,
        };

    /// <summary>
    /// Whether <paramref name="node"/> lets an end raised in a defect's code pass, or takes no end of this tool's at all: a
    /// catch of one whose filter lets a defect pass or that raises what it caught as it came, and a test of the type - an
    /// <c>is</c>, a pattern, a switch's arm or case - that takes it only in codes no defect has or beside a reading in its
    /// chain of <c>&amp;&amp;</c>s, or its <c>when</c>, that lets a defect pass (<see cref="LetsADefectPass"/>).
    /// </summary>
    private static bool LetsADefectPassAt(SyntaxNode node)
        => node switch
        {
            CatchClauseSyntax { Declaration.Type: var type } caught when AnEndOfThisTools(type)
                => (caught.Filter is { } filter && LetsADefectPass(filter.FilterExpression)) || RaisedAsItCame(caught.Block),
            BinaryExpressionSyntax { RawKind: (int)SyntaxKind.IsExpression, Right: TypeSyntax type } typed when AnEndOfThisTools(type)
                => LetsADefectPass(Chain(typed)),
            IsPatternExpressionSyntax matched when Takes(matched.Pattern, AnEndOfThisTools)
                => CodedNoDefects(matched.Pattern) || LetsADefectPass(Chain(matched)),
            SwitchExpressionArmSyntax arm when Takes(arm.Pattern, AnEndOfThisTools)
                => CodedNoDefects(arm.Pattern) || (arm.WhenClause is { } clause && LetsADefectPass(clause.Condition)),
            CasePatternSwitchLabelSyntax label when Takes(label.Pattern, AnEndOfThisTools)
                => CodedNoDefects(label.Pattern) || (label.WhenClause is { } clause && LetsADefectPass(clause.Condition)),
            _ => true,
        };

    /// <summary>
    /// Whether <paramref name="pattern"/> takes the type only in codes named by their owner, none of them a defect's: its
    /// <c>ExitCode</c> matched by a pattern of such codes alone (<see cref="NamedCodesNoDefects"/>).
    /// </summary>
    private static bool CodedNoDefects(PatternSyntax pattern)
        => pattern switch
        {
            ParenthesizedPatternSyntax parenthesized => CodedNoDefects(parenthesized.Pattern),
            RecursivePatternSyntax { PropertyPatternClause.Subpatterns: var parts } => parts.Any(part
                => (part.NameColon?.Name.Identifier.ValueText == "ExitCode" || part.ExpressionColon?.Expression is IdentifierNameSyntax { Identifier.ValueText: "ExitCode" })
                    && NamedCodesNoDefects(part.Pattern)),
            _ => false,
        };

    /// <summary>Whether <paramref name="code"/> is a code named by its owner, and not a defect's.</summary>
    private static bool ANamedCodeNoDefects(ExpressionSyntax code)
        => code is MemberAccessExpressionSyntax && Dotted(code) is { } named && Rightmost(code) != "InternalError" && named.Contains("Exit.", StringComparison.Ordinal);

    /// <summary>Whether <paramref name="codes"/> matches named codes alone, a defect's not among them (<see cref="ANamedCodeNoDefects"/>).</summary>
    private static bool NamedCodesNoDefects(PatternSyntax codes)
        => codes switch
        {
            ParenthesizedPatternSyntax parenthesized => NamedCodesNoDefects(parenthesized.Pattern),
            BinaryPatternSyntax { RawKind: (int)SyntaxKind.OrPattern } either => NamedCodesNoDefects(either.Left) && NamedCodesNoDefects(either.Right),
            ConstantPatternSyntax constant => ANamedCodeNoDefects(constant.Expression),
            _ => false,
        };

    /// <summary>
    /// Every cancellation the tool makes is handed the token that gave it, so the one reading of a stop
    /// (<c>KnownCauses.Stop</c>) reads it as the stop it is: each creation of one (<see cref="OperationCanceledException"/>,
    /// <see cref="TaskCanceledException"/>), each constructor of a type of the tool's own below them, and each task ended as
    /// cancelled (<c>SetCanceled</c>, <c>TrySetCanceled</c>, <c>FromCanceled</c>) is handed, last, a token its file declares
    /// or one read off what holds it (<c>Token</c>, <c>CancellationToken</c>), or the stop the one owner of a wait for a holder
    /// gave that wait (<c>FileHolds.StopOf</c>); one handed none - which would end a command as
    /// a defect, or be answered as a failed file call - stands in <see cref="CancellationsOnNoToken"/> with why. And each
    /// entry of the table still stands. Read from every source of the tool by the compiler's own parser.
    /// </summary>
    [Fact]
    public void EveryCancellationTheToolMakes_IsOnTheTokenThatGaveIt()
    {
        var onNone = new List<string>();
        var standing = new HashSet<string>(StringComparer.Ordinal);

        foreach (var (relative, lines) in SourcesUnderSrc())
        {
            var root = CSharpSyntaxTree.ParseText(string.Join('\n', lines), cancellationToken: TestContext.Current.CancellationToken)
                .GetRoot(TestContext.Current.CancellationToken);
            var counted = new Dictionary<string, int>(StringComparer.Ordinal);
            var tokens = root.DescendantNodes().Select(TokenDeclared).OfType<string>().ToHashSet(StringComparer.Ordinal);

            foreach (var node in root.DescendantNodes())
            {
                var (made, handed) = node switch
                {
                    ObjectCreationExpressionSyntax created when Cancellation(created.Type) => (true, created.ArgumentList),
                    PrimaryConstructorBaseTypeSyntax below when Cancellation(below.Type) => (true, below.ArgumentList),
                    ConstructorInitializerSyntax { RawKind: (int)SyntaxKind.BaseConstructorInitializer } initializer
                        when initializer.FirstAncestorOrSelf<TypeDeclarationSyntax>()!.BaseList is { } bases && bases.Types.Any(each => Cancellation(each.Type)) => (true, initializer.ArgumentList),
                    InvocationExpressionSyntax call when Rightmost(call.Expression) is "SetCanceled" or "TrySetCanceled" or "FromCanceled" => (true, call.ArgumentList),
                    _ => (false, null),
                };

                if (!made || (handed?.Arguments is [.., var last] && last.Expression switch
                {
                    IdentifierNameSyntax named => tokens.Contains(named.Identifier.ValueText),
                    MemberAccessExpressionSyntax { Name.Identifier.ValueText: "Token" or "CancellationToken" } => true,
                    // The stop a wait for a holder was given, as the one owner of it chose it (FileHolds.StopOf): the token
                    // that ended the wait, whichever of its caller's and its work's it was.
                    InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax { Expression: IdentifierNameSyntax { Identifier.ValueText: "FileHolds" }, Name.Identifier.ValueText: "StopOf" } } => true,
                    _ => false,
                }))
                {
                    continue;
                }

                // A type's own base, named where the type begins, is in no member of it.
                var member = node is PrimaryConstructorBaseTypeSyntax ? $"{relative}|{TypeOf(node)}" : $"{relative}|{TypeOf(node)}.{MemberOf(node)}";
                var site = $"{member}#{counted[member] = counted.GetValueOrDefault(member) + 1}";

                standing.Add(site);

                if (!CancellationsOnNoToken.ContainsKey(site))
                {
                    onNone.Add($"{site} ({relative}:{node.GetLocation().GetLineSpan().StartLinePosition.Line + 1}): '{string.Join(' ', node.ToString().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))}' is a cancellation on no token; hand it the one that gave it, or list it with why");
                }
            }
        }

        var stale = CancellationsOnNoToken.Keys.Where(site => !standing.Contains(site)).ToList();

        Assert.Empty(onNone);
        Assert.Empty(stale);
        Assert.Contains(
            Prose.Words(
                $"every stop the tool raises is raised on the token that gave it (`{nameof(ArchitectureTests)}.{nameof(EveryCancellationTheToolMakes_IsOnTheTokenThatGaveIt)}`)"),
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>An offer handed back: a state its taker asks of the task, which nobody awaits.</summary>
    private const string AnOfferHandedBack = "an offer whose weighing no record holds, handed back as a task its taker only asks whether it succeeded; nobody awaits it, so nothing is raised of it";

    /// <summary>
    /// The cancellations made on no token, by <c>{file relative to src}|{Type}.{Member}#{n}</c> - the n-th such of its member;
    /// of a type's own base, its type alone - with why nobody reads one as a stop, or why it reads as one.
    /// </summary>
    private static readonly Dictionary<string, string> CancellationsOnNoToken = new(StringComparer.Ordinal)
    {
        [@"DssHarness.Core\FileSystem\LockWait.cs|LockWait.GiveUp#1"] = "ends a wait its taker has given up already, so its thread's hold is let go as it comes; nobody awaits it any longer",
        [@"DssHarness.Core\Orchestration\Flow\FlowCoordinator.cs|FlowCoordinator.HandBackWhatIsLeft#1"] = AnOfferHandedBack,
        [@"DssHarness.Core\Orchestration\Flow\FlowCoordinator.cs|FlowCoordinator.HandBackWhatIsLeft#2"] = AnOfferHandedBack,
        [@"DssHarness.Core\Orchestration\Flow\FlowCoordinator.cs|FlowCoordinator.WeighOffer#1"] = AnOfferHandedBack,
        [@"DssHarness.Core\Orchestration\Flow\FlowCoordinator.cs|FlowCoordinator.WeighOffer#2"] = AnOfferHandedBack,
        [@"DssHarness.Core\Work.cs|WorkPastMostException#1"] = "a test's count passed its most: raised on a token made cancelled, so it reads as a stop and no catch of another failure keeps it",
    };

    /// <summary>
    /// The name <paramref name="node"/> declares a token by - a parameter's, a local's, a field's or a property's - one of a
    /// lambda's whose type its spelling leaves out among them; null where it declares none.
    /// </summary>
    private static string? TokenDeclared(SyntaxNode node)
        => node switch
        {
            ParameterSyntax parameter when parameter.Type is null || Rightmost(parameter.Type) is "CancellationToken" => parameter.Identifier.ValueText,
            VariableDeclaratorSyntax { Parent: VariableDeclarationSyntax { Type: var type } } variable when Rightmost(type) is "CancellationToken" => variable.Identifier.ValueText,
            PropertyDeclarationSyntax property when Rightmost(property.Type) is "CancellationToken" => property.Identifier.ValueText,
            _ => null,
        };

    /// <summary>
    /// No catch that takes a file failure the harness itself met - one whose filter asks the one rule of it
    /// (<c>KnownCauses.FileFailure</c>, <c>KnownCauses.FileFailureOrUntoldPlace</c>, <c>KnownCauses.Unplaced</c>), or one of
    /// its two types alone (<see cref="IOException"/>, <see cref="UnauthorizedAccessException"/>) - makes the code it answers
    /// it in by hand (<see cref="HandMadeCodes"/>): in its block, through a field of its file or through a member of its file
    /// that makes one. It takes it from the one owner of it (<see cref="CodeOwners"/>: <c>KnownCauses.UnplacedCode</c>,
    /// <c>KnownCauses.UnplacedInOtherWords</c>, <c>KnownCauses.InAFileEveryRunDecidesBy</c>, <c>KnownCauses.OfADirectory</c>, <c>KnownCauses.Unwalked</c>,
    /// <c>KnownCauses.InALegsPlace</c>, <c>KnownCauses.PartWay</c>, <c>KnownCauses.InOtherWords</c>,
    /// <c>KnownCauses.CodeOfWhatStopped</c>, or the sync's own answer, <c>SyncRefusals</c>), so a full disk, a denied path or
    /// a pipe that closed is said in the code of a file failure the harness met (16) wherever it is met - never as the
    /// wrapped command failing (20), a refusal of what was asked (13) or the configuration's fault (12) - but where
    /// <see cref="MadeByHand"/> says why that is right there; and each entry of that list still stands. And no source reads
    /// a failure by its code being the wrapped command's alone (<see cref="ReadsTwentyAlone"/>) but where
    /// <see cref="TwentyAlone"/> says why that is right there: every other asks the one rule of a failure
    /// (<c>HarnessExit.Failed</c>), so a file failure said in its own code is taken as git's failing is, never passed by to
    /// end the command unsaid; and each entry of that list still stands. And no catch of a failure the tool raised
    /// (<c>HarnessException</c>) raises it again in a code made by hand - in what it throws, or through a member of its file
    /// that makes one (<see cref="HandMadeCodes.ReCoded"/>) - a file
    /// failure's 16 said again as a refusal, the wrapped command's failing or the configuration's fault - but keeps the code
    /// it came in, save where <see cref="ReCodedByHand"/> says why that is right there; and each entry of that list still
    /// stands. And no catch that takes a file failure answers it as words its caller codes - a string spelt in its own block,
    /// never in a lambda or a local function there, that it returns (<see cref="SaysInWords"/>) - but raises it through its
    /// one owner, save where <see cref="SaidAsWords"/> says why that is right there; and each entry of that list still
    /// stands. Read from every source under <c>src</c> by the compiler's own parser.
    /// </summary>
    [Fact]
    public void ACatchOfAFileFailure_TakesItsCodeFromItsOneOwner()
    {
        var found = new List<string>();
        var made = new HashSet<string>(StringComparer.Ordinal);
        var standing = new HashSet<string>(StringComparer.Ordinal);
        var reCoded = new HashSet<string>(StringComparer.Ordinal);
        var worded = new HashSet<string>(StringComparer.Ordinal);
        var rules = new HashSet<string>(["FileFailure", "FileFailureOrUntoldPlace", "Unplaced"], StringComparer.Ordinal);

        foreach (var (relative, lines) in SourcesUnderSrc())
        {
            var root = CSharpSyntaxTree.ParseText(string.Join('\n', lines), cancellationToken: TestContext.Current.CancellationToken)
                .GetRoot(TestContext.Current.CancellationToken);
            var codes = new HandMadeCodes(root);
            var counted = new Dictionary<string, int>(StringComparer.Ordinal);
            var answered = new Dictionary<string, int>(StringComparer.Ordinal);
            var raisedAgain = new Dictionary<string, int>(StringComparer.Ordinal);
            var said = new Dictionary<string, int>(StringComparer.Ordinal);

            foreach (var caught in root.DescendantNodes().OfType<CatchClauseSyntax>())
            {
                if (caught.Declaration?.Type is { } declared && Rightmost(declared) == "HarnessException" && codes.ReCoded(caught.Block) is { } again)
                {
                    var member = $"{relative}|{TypeOf(caught)}.{MemberOf(caught)}";
                    var site = $"{member}#{raisedAgain[member] = raisedAgain.GetValueOrDefault(member) + 1}";

                    reCoded.Add(site);

                    if (!ReCodedByHand.ContainsKey(site))
                    {
                        found.Add($"{site} ({relative}:{caught.GetLocation().GetLineSpan().StartLinePosition.Line + 1}) raises what it caught again in {again}, made by hand; keep the code it came in, or list it with why");
                    }
                }

                var asks = caught.Filter?.FilterExpression.DescendantNodesAndSelf().OfType<InvocationExpressionSyntax>().Any(call => call.Expression is MemberAccessExpressionSyntax
                {
                    Expression: IdentifierNameSyntax { Identifier.ValueText: "KnownCauses" },
                    Name.Identifier.ValueText: var rule,
                } && rules.Contains(rule)) == true;
                var typed = caught.Declaration?.Type is IdentifierNameSyntax { Identifier.ValueText: nameof(IOException) or nameof(UnauthorizedAccessException) };

                if ((asks || typed) && codes.In(caught.Block) is { } code)
                {
                    var member = $"{relative}|{TypeOf(caught)}.{MemberOf(caught)}";
                    var site = $"{member}#{answered[member] = answered.GetValueOrDefault(member) + 1}";

                    made.Add(site);

                    if (!MadeByHand.ContainsKey(site))
                    {
                        found.Add($"{site} ({relative}:{caught.GetLocation().GetLineSpan().StartLinePosition.Line + 1}) answers a file failure in {code}, made by hand; take it from its one owner, or list it with why");
                    }
                }

                if ((asks || typed) && SaysInWords(caught.Block))
                {
                    var member = $"{relative}|{TypeOf(caught)}.{MemberOf(caught)}";
                    var site = $"{member}#{said[member] = said.GetValueOrDefault(member) + 1}";

                    worded.Add(site);

                    if (!SaidAsWords.ContainsKey(site))
                    {
                        found.Add($"{site} ({relative}:{caught.GetLocation().GetLineSpan().StartLinePosition.Line + 1}) answers a file failure as words its caller codes; raise it through its one owner, or list it with why");
                    }
                }
            }

            foreach (var read in root.DescendantNodes().Where(ReadsTwentyAlone))
            {
                var member = $"{relative}|{TypeOf(read)}.{MemberOf(read)}";
                var site = $"{member}#{counted[member] = counted.GetValueOrDefault(member) + 1}";

                standing.Add(site);

                if (!TwentyAlone.ContainsKey(site))
                {
                    found.Add($"{site} ({relative}:{read.GetLocation().GetLineSpan().StartLinePosition.Line + 1}) reads 20 alone; ask HarnessExit.Failed, or list it with why");
                }
            }
        }

        var stale = MadeByHand.Keys.Where(site => !made.Contains(site))
            .Concat(TwentyAlone.Keys.Where(site => !standing.Contains(site)))
            .Concat(ReCodedByHand.Keys.Where(site => !reCoded.Contains(site)))
            .Concat(SaidAsWords.Keys.Where(site => !worded.Contains(site)))
            .ToList();

        Assert.Empty(found);
        Assert.Empty(stale);
        Assert.Contains(
            Prose.Words(
                "No catch anywhere in the tool that takes a file failure makes the code it answers it in by hand - in its "
                + "block, through a field of its file, through a member of its file that makes one or in a failure made so and handed to "
                + "its owner - but takes it from the one owner of "
                + "it (`KnownCauses.UnplacedCode`, `UnplacedInOtherWords`, `InAFileEveryRunDecidesBy`, `OfADirectory`, `Unwalked`, `InALegsPlace`, `PartWay`, "
                + "`InOtherWords`, `CodeOfWhatStopped`, or the sync's own answer, `SyncRefusals`), save where a list says why: a host "
                + "agent's answer to the machine that asked, which retries it as the host's failure; contain-exec's own end of a start "
                + "it could not make. A walk"),
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
        Assert.Contains(
            Prose.Words(
                "A walk of a path's links or a look at what is there that failed comes to one answer wherever it is met "
                + "(`KnownCauses.Unwalked`, and `KnownCauses.UnwalkedProblem` for a check that lists what is wrong): a path that "
                + "leads nowhere, that the platform cannot express or that names what the system takes no file by "
                + "(`KnownCauses.NameRefused`: a name too long, a character Windows refuses) is what the asker was given, in the "
                + "asker's own code for it - a "
                + "definition's `12`, the run lock's `13`, a command line's option naming a file (`--prompt-file`, `--trigger-file`, "
                + "`--output-logs`, `--text-file`, `amend-orchestrator-request`'s `--file`, `--input <name>=@<file>`; every one that "
                + "names a file to read looked at and read by the one look and read of a file a person names, "
                + "`LookedFiles.ReadNamedFile`, a link to a file read, one gone by the read no file there, alike for every option; links that lead round on its way told by the harness's "
                + "own walk of them on every system, never by the system's answer alone, which on Windows is no file there - "
                + "`LookedFiles.KindOfNamed`, the look `--output-logs` takes too) `10` - and any other failure is a file failure the harness met, `16`, never "
                + "listed among a definition's problems."),
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
        Assert.Contains(
            Prose.Words(
                "but where a list says why: each reads what a program that ran answered "
                + "(gh's or git's words, git's refusal of a commit or of an unstaging, gh's checks while it waits)."),
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
        Assert.Contains(
            Prose.Words(
                "And no catch of a failure the tool raised (`HarnessException`) raises it again in a code made by hand - in what it "
                + "throws, a failure made so and handed to an owner among it, or through a member of its file that makes one - never the code it came in, but where a list says why: "
                + "this build's own embedded workflow that does not read, a defect of the build (`70`); a side-task's leg refused "
                + "the main tree's lock, as every write of the side-task is (`13`); git that could not say whether it ignores a "
                + "slot, a tree that cannot hold the work (`15`); a file a sync carries that went or changed since its tree was "
                + "read, a tree that moved (`3`). And no catch that takes a file failure answers it as words its caller codes - a "
                + "string it returns - but raises it through its one owner, save where a list says why: words that keep a doubt "
                + "standing, never a verdict (a build not proven to be one an incremental build can go on from, a fingerprint "
                + "never equal to another, a read untold, what a project's readiness stands on with a file of it unread, never "
                + "equal to another either, a plan of shards not taken); what tells one refused rename from "
                + "another for its retry; a directory a mirror leaves out, said to the work it shows nothing of; what was left "
                + "over beside an outcome already decided; where a link leads, in the refusal the link itself decided; what an engine's account says in place of a record it could not "
                + "read; and a read that models a program's own, which meets the same failure there "
                + $"(`{nameof(ArchitectureTests)}.{nameof(ACatchOfAFileFailure_TakesItsCodeFromItsOneOwner)}`)"),
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);

        // Architecture names the 20s those owners give, which are no file failure the harness met; the repository's guide
        // names the one reader of an end and sends a catch to the owners architecture names and this row lists.
        Assert.Contains(
            Prose.Words(
                "The `20`s those owners give are no file failure the harness met: what stands in a leg's own place - a link its work put "
                + "there (`KnownCauses.InALegsPlace`) - while what stands in a copy's way - a link, a file where a directory is held, no "
                + "directory on the way, history kept elsewhere - is no `20` either, but the copy refused, `13`, a refusal of the run "
                + "(`SyncRefusals.Refusal`, through `SyncRefusals.Unmade`), and a file of a copy the disk would not write or remove is the machine's, `SyncRefusals`' "
                + "unmeasured answer (`3`, `LegExit.InputsMoved`); nothing at a path a sync names is no file failure either, and its read "
                + "refuses it as what stands in the way (`13`, `SyncRefusals.Unmade` through `LocalSyncTransport`'s read of a file that is "
                + "not there), as it does a directory where a file is named and a link on the way."),
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
        Assert.Contains(
            "`KnownCauses.MeaningAmong` alone reads what ended a command into its code (`KnownCauses.Meaning` for one cause, "
            + "`CommandSession.FailAsync` its caller), and a catch chooses a code only through its one owner - one of the owners "
            + $"`docs/architecture.md` names and `{nameof(ArchitectureTests)}.{nameof(CodeOwners)}` lists (`KnownCauses.UnplacedCode` "
            + "for a file failure, `KnownCauses.InALegsPlace` for one in a leg's own place, `KnownCauses.CodeOfWhatStopped` for "
            + "what stopped work part way, and the others there) - never by hand.",
            Prose.Document(".claude", "skills", "dss-harness", "references", "testing-and-conventions.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The one owners a catch of a file failure takes the code it answers it in from, by the type that holds them and their
    /// names: the code of a failure no place made and what says it in other words - at what every run decides by, and
    /// as one directory's own, among them - of a walk or a look that failed, of a failure in a leg's own place, of a
    /// step stopped part way, of what stopped work - and every answer of the sync's own (<c>SyncRefusals</c>), which says a
    /// copy that could not be written or removed in its own code. A code given one of them is theirs to read.
    /// </summary>
    private static readonly Dictionary<string, HashSet<string>?> CodeOwners = new(StringComparer.Ordinal)
    {
        ["KnownCauses"] = new(["UnplacedCode", "UnplacedInOtherWords", "InAFileEveryRunDecidesBy", "OfADirectory", "Unwalked", "InALegsPlace", "PartWay", "InOtherWords", "CodeOfWhatStopped"], StringComparer.Ordinal),
        ["SyncRefusals"] = null,
    };

    /// <summary>A host agent's answer to the machine that asked, which that machine retries as the host's failure.</summary>
    private const string TheHostsAnswer = "a host agent's answer to the machine that asked it, which retries a host's failure (15) as one; never a command's end here";

    /// <summary>
    /// The catches that take a file failure and answer it in a code made by hand, by
    /// <c>{file relative to src}|{Type}.{Member}#{n}</c> - the n-th such catch of its member - with why that is right there.
    /// </summary>
    private static readonly Dictionary<string, string> MadeByHand = new(StringComparer.Ordinal)
    {
        [@"DssHarness.Core\Hosts\HostAgentService.cs|HostAgentService.ServeAsync#1"] = TheHostsAnswer,
        [@"DssHarness.Core\Hosts\HostAgentService.cs|HostAgentService.ServeHoldAsync#1"] = TheHostsAnswer,
        [@"DssHarness.Core\Hosts\HostAgentService.cs|HostAgentService.ServeRunAsync#1"] = TheHostsAnswer,
        [@"DssHarness.Core\Hosts\HostHeldRuns.cs|HostHeldRuns.RelayAsync#1"] = TheHostsAnswer,
        [@"DssHarness.Core\Hosts\HostHeldRuns.cs|HostHeldRuns.RelayAsync#2"] = TheHostsAnswer,
        [@"DssHarness.Core\Processes\ContainExec.cs|ContainExec.Run#1"] = "contain-exec's own end of a start it could not make (ContainExec.Failed), read by the step that started it as a program that never started",
    };

    /// <summary>
    /// The reader of codes made by hand (<see cref="HandMadeCodes"/>) passes by the code an owner of codes reads among its
    /// arguments, and never one inside a <c>HarnessException</c> made by hand and handed to an owner: a catch that raises a
    /// failure again through an owner given such a failure, or answers a file failure so, is found, in that code; one that
    /// hands the owner what it caught, or a code the owner reads, is not.
    /// </summary>
    [Fact]
    public void ACodeMadeByHandAndHandedToAnOwner_IsFound_ACodeTheOwnerReadsIsNot()
    {
        string[] lines =
        [
            "public static class Shapes",
            "{",
            "    public static void A() { try { } catch (HarnessException raised) { throw KnownCauses.InOtherWords(new HarnessException(HarnessExit.HostUnavailable, raised.Message), why => why); } }",
            "    public static void B() { try { } catch (HarnessException raised) { throw KnownCauses.InOtherWords(raised, why => why); } }",
            "    public static void C() { try { } catch (System.IO.IOException ex) when (KnownCauses.FileFailure(ex)) { throw KnownCauses.UnplacedInOtherWords(new HarnessException(HarnessExit.HostUnavailable, ex.Message), why => why); } }",
            "    public static void D() { try { } catch (System.IO.IOException ex) when (KnownCauses.FileFailure(ex)) { throw KnownCauses.Unwalked(ex, HarnessExit.UsageError, why => why); } }",
            "}",
        ];
        var root = CSharpSyntaxTree.ParseText(string.Join('\n', lines), cancellationToken: TestContext.Current.CancellationToken).GetRoot(TestContext.Current.CancellationToken);
        var codes = new HandMadeCodes(root);
        var blocks = root.DescendantNodes().OfType<CatchClauseSyntax>().Select(caught => caught.Block).ToList();

        Assert.Equal(
            ((string?)"HarnessExit.HostUnavailable", (string?)null, (string?)"HarnessExit.HostUnavailable", (string?)null),
            (codes.ReCoded(blocks[0]), codes.ReCoded(blocks[1]), codes.In(blocks[2]), codes.In(blocks[3])));
    }

    /// <summary>A file a sync carries that its reader said went or changed since its tree was read: the tree moved.</summary>
    private const string TheTreeMoved = "a file the reader says went or changed since the tree was read (its NoFile or Changed mark, never a file failure, which passes as it came): the tree the copy was to be made of moved, so the leg is unmeasured (3, LegExit.InputsMoved) and run again";

    /// <summary>A shipped workflow this build embeds read back, whose fault is the build's own.</summary>
    private const string TheBuildsOwn = "reads this build's own embedded workflow, text no disk gives: what does not read in it is a defect of the build (70), never a repository's configuration";

    /// <summary>
    /// The catches of a failure the tool raised that raise it again in a code made by hand, by
    /// <c>{file relative to src}|{Type}.{Member}#{n}</c> - the n-th such catch of its member - with why that is right there.
    /// </summary>
    private static readonly Dictionary<string, string> ReCodedByHand = new(StringComparer.Ordinal)
    {
        [@"DssHarness.Core\Agents\Runtime\AgentToolRuntime.Legs.cs|AgentToolRuntime.TreeHeldAsync#1"] = "a side-task's leg the main tree's lock could not be taken for is refused to the agent in the lock's own words (13), as every write of the side-task is (MainTreeWriteLock.Refusal), and its run goes on",
        [@"DssHarness.Core\Orchestration\Flow\WorkflowTemplates.cs|WorkflowTemplates.ShippedTextsRead#1"] = TheBuildsOwn,
        [@"DssHarness.Core\Orchestration\Flow\WorkflowTemplates.cs|WorkflowTemplates.ShippedAdvisorRead#1"] = TheBuildsOwn,
        [@"DssHarness.Core\Orchestration\Flow\WorkflowTemplates.cs|WorkflowTemplates.ShippedDefinition#1"] = TheBuildsOwn,
        [@"DssHarness.Core\Sync\SyncService.cs|SyncService.CarriedAsync#1"] = TheTreeMoved,
        [@"DssHarness.Core\Sync\SyncService.cs|SyncService.CarriedAsync#2"] = TheTreeMoved,
        [@"DssHarness.Core\Sync\SyncRefusals.cs|SyncRefusals.GitAnsweredAsync#1"] = "takes git's failure as a copy is made, in its tree or on it, the one owner of it: what stands in the copy's way, no command the copy was for failed, refused (13) by the one maker of that refusal, Unmade",
        [@"DssHarness.Core\Repository\SlotIgnored.cs|SlotIgnored.IsIgnoredAsync#1"] = "takes git's failing, which ran and could not say whether it ignores a slot: the tree cannot hold the work (15), so a leg on another tree still reports; a file failure the harness met passes as it came",
    };

    /// <summary>Words that keep a doubt standing where what could not be read would have decided: never a verdict.</summary>
    private const string KeepsADoubt = "what could not be read leaves the safe answer standing, said where it stands - never a verdict of the work, so no code of the run's is chosen by it";

    /// <summary>Words of what was left over once an outcome was decided, said beside it.</summary>
    private const string LeftOverBeside = "what is left over once the outcome is decided - a keeping, a place or a copy not taken back - said beside that outcome, which a file failure while tidying never changes";

    /// <summary>A read that models a program's own, which meets the same failure where the program runs.</summary>
    private const string ModelsTheProgramsRead = "models the program's own read of what it is given, which meets the same failure where it runs: the plan of shards is not taken, said, and the program reads it itself";

    /// <summary>
    /// The catches that take a file failure and answer it as words their caller codes - a string spelt in their own block
    /// that they return (<see cref="SaysInWords"/>) - by <c>{file relative to src}|{Type}.{Member}#{n}</c>, the n-th such
    /// catch of its member, with why that is right there.
    /// </summary>
    private static readonly Dictionary<string, string> SaidAsWords = new(StringComparer.Ordinal)
    {
        [@"DssHarness.Core\Testing\Shards\OneWorker.cs|OneWorker.SettingsFile#1"] = "a run settings file that could not be read may have the tests run one at a time, so no two shards run at once and the leg's line says why - " + KeepsADoubt,
        [@"DssHarness.Core\Testing\Shards\OneWorker.cs|OneWorker.OfApplication#1"] = "the same of a test application's configuration - " + KeepsADoubt,
        [@"DssHarness.Core\Space\RepositoryLoss.cs|RepositoryLoss.HeldInAsync#1"] = "whether a repository in a build's folder holds work could not be read, so the folder is held and never offered - " + KeepsADoubt,
        [@"DssHarness.Core\Space\CheckoutsSpace.cs|CheckoutsSpace.HeldAsync#1"] = "whether a checkout holds work could not be read, so it is held and never offered - " + KeepsADoubt,
        [@"DssHarness.Core\Agents\Isolation\AgentIsolation.cs|AgentIsolation.Holding#1"] = "a fingerprint of what a git directory holds: one the disk would not give is made unique, never equal to another, so the hold is never taken as unchanged - " + KeepsADoubt,
        [@"DssHarness.Core\Agents\Runtime\AfterWrites.cs|AfterWrites.Unsynced#1"] = "the agent's write stands and the graph's view owes a sync; the sync log's line that could not be written is said to the run beside that - " + LeftOverBeside,
        [@"DssHarness.Core\Build\BuildService.cs|BuildService.NotKept#1"] = "a build directory not proven to keep what its build makes is built from clean - " + KeepsADoubt,
        [@"DssHarness.Core\Build\BuildService.cs|BuildService.ChangedSinceRecord#1"] = "an input that could not be dated is one that may have changed, so the build is not taken as incremental - " + KeepsADoubt,
        [@"DssHarness.Core\Build\BuildService.cs|BuildService.Redefined#1"] = "what there is to build may have been said otherwise, so the build is not taken as incremental - " + KeepsADoubt,
        [@"DssHarness.Core\Build\BuildService.cs|BuildService.StillThere#1"] = "whether a gone file's copy is still there could not be read, so the build is not taken as incremental - " + KeepsADoubt,
        [@"DssHarness.Core\Build\BuildService.cs|BuildService.Unaccounted#1"] = "a build directory with no record whose content could not be read is not taken as one a build can go on from - " + KeepsADoubt,
        [@"DssHarness.Core\Build\CMakeToolchainReader.cs|CMakeToolchainReader.NotKept#1"] = "what CMake says a build makes, unread, leaves its build directory not proven to keep it, so it is built from clean - " + KeepsADoubt,
        [@"DssHarness.Core\Build\CMakeToolchainReader.cs|CMakeToolchainReader.TestsOfAnother#1"] = "whether ctest was told the configuration that was built, unread, leaves a pass of its tests unproven - " + KeepsADoubt,
        [@"DssHarness.Core\Build\MSBuildBeyond.cs|MSBuildBeyond.Read#1"] = "what MSBuild reads beyond the tree, unread, is a read untold, so nothing is taken as unchanged by it - " + KeepsADoubt,
        [@"DssHarness.Core\Codebase\GraphToolchain.cs|GraphToolchain.KeptOut#1"] = "whether agents write a file whose code would run inside this tool could not be read, so it is not loaded - " + KeepsADoubt,
        [@"DssHarness.Core\Codebase\Languages\CSharpPreparation.cs|CSharpPreparation.StoodAsync#1"] = "what a C# project's readiness stands on: a file of it the disk would not give is said with why in its place, made unique, never equal to another, so the project is asked again and its ask says the doubt, never taken as unchanged nor the resolver failed - " + KeepsADoubt,
        [@"DssHarness.Core\FileSystem\PhysicalFileSystem.cs|PhysicalFileSystem.StateOf#1"] = "the state a refused rename met, which tells one refusal from another for its retry; never an end of anything",
        [@"DssHarness.Core\FileSystem\TreeMirror.cs|Walking.Refusal#1"] = "why the mirror leaves a directory out, said to the work it shows nothing of; the mirror's walk goes on without it",
        [@"DssHarness.Core\Orchestration\AgentEvidence.cs|AgentEvidence.TakeBack#1"] = LeftOverBeside,
        [@"DssHarness.Core\Orchestration\AgentService.cs|AgentService.GiveBack#1"] = LeftOverBeside,
        [@"DssHarness.Core\Orchestration\SharedCopies.cs|SharedCopies.Remove#1"] = LeftOverBeside,
        [@"DssHarness.Core\Orchestration\Flow\WorkflowExportService.cs|WorkflowExportService.TakeBack#1"] = LeftOverBeside,
        [@"DssHarness.Core\Orchestration\Flow\Runners\ReasonStepRunner.cs|ReasonStepRunner.Account#1"] = "said in the engine's account in place of the records of the steps before it, as its stream's are; the step's own end is decided by what it ran",
        [@"DssHarness.Core\Testing\Shards\CypressShards.cs|Glob.Walked#1"] = ModelsTheProgramsRead,
        [@"DssHarness.Core\Testing\Shards\PytestRules.cs|PytestRules.Expanded#1"] = ModelsTheProgramsRead,
        [@"DssHarness.Core\Testing\Shards\PytestShards.cs|PytestShards.Started#1"] = "whether what started pytest is the script an installer writes could not be read, so what it ran is not read, and the plan of shards is not taken - " + KeepsADoubt,
        [@"DssHarness.Core\Testing\Shards\PytestShards.cs|PytestShards.Shadows#1"] = "whether where pytest starts holds a module of its name could not be listed, so what it ran is not read, and the plan of shards is not taken - " + KeepsADoubt,
        [@"DssHarness.Core\Worktrees\WorktreeInspector.cs|WorktreeInspector.SaidLink#1"] = "where a link leads, said in the refusal that a link stands there decided, wherever it leads: its own code is the refusal's",
    };

    /// <summary>
    /// Whether <paramref name="block"/>, a catch's, returns a string spelt in it - a literal, an interpolated string, or a
    /// join whose leftmost part is one - in its own statements, never in a lambda or a local function there, whose returns
    /// are theirs.
    /// </summary>
    private static bool SaysInWords(BlockSyntax block)
        => block.DescendantNodes(node => node is not (AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax))
            .OfType<ReturnStatementSyntax>()
            .Any(returned => returned.Expression is { } expression && Spelt(expression));

    /// <summary>Whether <paramref name="expression"/> is a string spelt as one: a literal, an interpolated string, or a join whose leftmost part is one.</summary>
    private static bool Spelt(ExpressionSyntax expression)
        => expression switch
        {
            LiteralExpressionSyntax literal => literal.IsKind(SyntaxKind.StringLiteralExpression),
            InterpolatedStringExpressionSyntax => true,
            BinaryExpressionSyntax joined when joined.IsKind(SyntaxKind.AddExpression) => Spelt(joined.Left),
            _ => false,
        };

    /// <summary>
    /// The codes one source makes by hand: a code of the tool's or of a leg's (<c>HarnessExit</c>, <c>LegExit</c>) spelt
    /// as a value - never one read (compared, matched, a case), nor one given one of <see cref="CodeOwners"/> - an answer
    /// that is a refusal or a usage error by its kind (<c>CommandOutcome.Refused</c>, <c>CommandOutcome.Usage</c>), or a
    /// field of the file whose value is such a code, by its bare name; and a member of the file - a method or a local
    /// function, by its name and a count of parameters the call can give - whose body makes one, or whose default of a
    /// parameter the call leaves out does. Each member and field is read once, however many catches ask it.
    /// </summary>
    private sealed class HandMadeCodes
    {
        private readonly ILookup<string, (ParameterListSyntax Parameters, SyntaxNode Body)> _members;
        private readonly Dictionary<string, string> _fields = new(StringComparer.Ordinal);
        private readonly Dictionary<SyntaxNode, string?> _made = [];

        public HandMadeCodes(SyntaxNode root)
        {
            _members = root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Where(method => method.Body is not null || method.ExpressionBody is not null)
                .Select(method => (Name: method.Identifier.ValueText, Parameters: method.ParameterList, Body: (SyntaxNode?)method.Body ?? method.ExpressionBody!))
                .Concat(root.DescendantNodes().OfType<LocalFunctionStatementSyntax>()
                    .Where(local => local.Body is not null || local.ExpressionBody is not null)
                    .Select(local => (Name: local.Identifier.ValueText, Parameters: local.ParameterList, Body: (SyntaxNode?)local.Body ?? local.ExpressionBody!)))
                .ToLookup(member => member.Name, member => (member.Parameters, member.Body), StringComparer.Ordinal);

            foreach (var field in root.DescendantNodes().OfType<VariableDeclaratorSyntax>())
            {
                if (field is { Parent.Parent: BaseFieldDeclarationSyntax, Initializer.Value: var value } && Own(value) is { } code)
                {
                    _fields.TryAdd(field.Identifier.ValueText, code);
                }
            }
        }

        /// <summary>
        /// The code <paramref name="block"/> makes by hand, as spelt, and the member of the file it makes it through;
        /// <see langword="null"/> where it makes none.
        /// </summary>
        /// <param name="block">A catch's block.</param>
        public string? In(BlockSyntax block)
        {
            if (Own(block) is { } code)
            {
                return code;
            }

            return block.DescendantNodes().OfType<InvocationExpressionSyntax>().Select(Through).FirstOrDefault(made => made is not null);
        }

        /// <summary>
        /// The code made by hand that <paramref name="block"/>, a catch's, raises a failure the tool raised again in - in what
        /// it throws: the first argument of a <c>HarnessException</c> it makes there, where that is one made by hand, or the
        /// code a member of the file it calls there makes (<see cref="Through"/>) - and <see langword="null"/> where it raises
        /// none so: the code it came in kept, or one of <see cref="CodeOwners"/> asked.
        /// </summary>
        /// <param name="block">A catch's block.</param>
        public string? ReCoded(BlockSyntax block)
            => block.DescendantNodes()
                .Select(node => node switch
                {
                    ThrowStatementSyntax { Expression: { } thrown } => thrown,
                    ThrowExpressionSyntax { Expression: var thrown } => thrown,
                    _ => null,
                })
                .Select(thrown => thrown switch
                {
                    ObjectCreationExpressionSyntax raised when Rightmost(raised.Type) == "HarnessException"
                        => raised.ArgumentList is { Arguments.Count: > 0 } arguments ? Own(arguments.Arguments[0].Expression) : null,
                    // An owner's call raises in a code made by hand only where it is handed a failure made so (Given).
                    InvocationExpressionSyntax call when Owns(call) => Own(call),
                    InvocationExpressionSyntax call => Through(call),
                    _ => null,
                })
                .FirstOrDefault(code => code is not null);

        /// <summary>
        /// The code made by hand that <paramref name="call"/> makes through a member of the file - a method or a local function
        /// by its name and a count of parameters the call can give, whose body makes one, or whose default of a parameter the
        /// call leaves out does - as spelt, with the member's name; <see langword="null"/> where it calls none such, or is given
        /// one of <see cref="CodeOwners"/>.
        /// </summary>
        /// <param name="call">A call in a catch's block.</param>
        private string? Through(InvocationExpressionSyntax call)
        {
            if (call.Expression is not SimpleNameSyntax { Identifier.ValueText: var name } || Given(call))
            {
                return null;
            }

            var given = call.ArgumentList.Arguments.Count;

            foreach (var (parameters, body) in _members[name])
            {
                var each = parameters.Parameters;

                if (given <= each.Count && given >= each.Count(parameter => parameter.Default is null && !parameter.Modifiers.Any(SyntaxKind.ParamsKeyword))
                    && (Once(body) ?? each.Skip(given).Select(parameter => parameter.Default is { } left ? Once(left) : null).FirstOrDefault(found => found is not null)) is { } made)
                {
                    return $"{made} through {name}";
                }
            }

            return null;
        }

        /// <summary>Whether <paramref name="call"/> is one of <see cref="CodeOwners"/>.</summary>
        private static bool Owns(InvocationExpressionSyntax call)
            => call.Expression is MemberAccessExpressionSyntax { Expression: IdentifierNameSyntax { Identifier.ValueText: var type }, Name.Identifier.ValueText: var name }
                && CodeOwners.TryGetValue(type, out var names) && (names is null || names.Contains(name));

        /// <summary>
        /// Whether <paramref name="node"/> is given one of <see cref="CodeOwners"/>, anywhere among its arguments: a code the
        /// owner reads - never one inside a <c>HarnessException</c> made by hand and handed to it, which is a code made by hand
        /// all the same (<c>KnownCauses.InOtherWords(new HarnessException(HarnessExit.HostUnavailable, ...), ...)</c>).
        /// </summary>
        private static bool Given(SyntaxNode node)
            => node.Ancestors()
                .TakeWhile(ancestor => ancestor is not ObjectCreationExpressionSyntax made || Rightmost(made.Type) != "HarnessException")
                .OfType<ArgumentListSyntax>()
                .Any(arguments => arguments.Parent is InvocationExpressionSyntax call && Owns(call));

        /// <summary>Whether <paramref name="node"/> is a code read - compared, matched or a case - rather than made.</summary>
        private static bool Read(SyntaxNode node)
            => node.Parent is ConstantPatternSyntax or CaseSwitchLabelSyntax
                || node.Parent is BinaryExpressionSyntax compared && (compared.IsKind(SyntaxKind.EqualsExpression) || compared.IsKind(SyntaxKind.NotEqualsExpression));

        /// <summary>What <paramref name="node"/> makes by hand, read once.</summary>
        private string? Once(SyntaxNode node)
            => _made.TryGetValue(node, out var known) ? known : _made[node] = Own(node);

        /// <summary>The first code <paramref name="node"/> itself makes by hand, as spelt.</summary>
        private string? Own(SyntaxNode node)
            => node.DescendantNodesAndSelf().Select(Made).FirstOrDefault(made => made is not null);

        /// <summary>The code <paramref name="node"/> is, made by hand; <see langword="null"/> where it is none.</summary>
        private string? Made(SyntaxNode node)
            => node switch
            {
                MemberAccessExpressionSyntax { Expression: IdentifierNameSyntax { Identifier.ValueText: "HarnessExit" or "LegExit" } } code
                    when code.Parent is not InvocationExpressionSyntax && !Read(code) && !Given(code) => code.ToString(),
                InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax { Expression: IdentifierNameSyntax { Identifier.ValueText: "CommandOutcome" }, Name.Identifier.ValueText: "Refused" or "Usage" } } answer
                    when !Given(answer) => answer.Expression.ToString(),
                IdentifierNameSyntax { Identifier.ValueText: var name } named
                    when (named.Parent is not MemberAccessExpressionSyntax access || access.Name != named) && _fields.ContainsKey(name) && !Read(named) && !Given(named)
                    => $"{name} ({_fields[name]})",
                _ => null,
            };
    }

    /// <summary>
    /// Whether <paramref name="node"/> reads a failure by its code - an exit code, however its name is cased - being the
    /// wrapped command's failing alone, in any of the forms that reads it: compared
    /// (<c>ex.ExitCode == HarnessExit.CommandFailed</c>, or <c>!=</c>), matched as a property
    /// (<c>ex is HarnessException { ExitCode: HarnessExit.CommandFailed }</c>), tested as a constant
    /// (<c>ex.ExitCode is HarnessExit.CommandFailed</c>, which the compiler's parser reads as a test of a type), or matched by
    /// a pattern that names 20 and not 16 (<c>ex.ExitCode is HarnessExit.CommandFailed or HarnessExit.Incomplete</c>).
    /// </summary>
    /// <param name="node">A node of a source.</param>
    private static bool ReadsTwentyAlone(SyntaxNode node)
    {
        static bool Twenty(SyntaxNode node) => node.ToString() == "HarnessExit.CommandFailed";
        static bool NamesSixteen(SyntaxNode node) => node.DescendantNodesAndSelf().Any(each => each.ToString() == "HarnessExit.FileFailed");
        static bool ACode(ExpressionSyntax read) => read.ToString().EndsWith("ExitCode", StringComparison.OrdinalIgnoreCase);

        return node switch
        {
            BinaryExpressionSyntax compared when compared.IsKind(SyntaxKind.EqualsExpression) || compared.IsKind(SyntaxKind.NotEqualsExpression) => Twenty(compared.Right) && ACode(compared.Left),
            BinaryExpressionSyntax tested when tested.IsKind(SyntaxKind.IsExpression) => Twenty(tested.Right) && ACode(tested.Left),
            SubpatternSyntax { ExpressionColon: { } named, Pattern: ConstantPatternSyntax { Expression: var value } } => named.Expression.ToString() == "ExitCode" && Twenty(value),
            IsPatternExpressionSyntax matched => ACode(matched.Expression) && matched.Pattern.DescendantNodesAndSelf().Any(Twenty) && !NamesSixteen(matched.Pattern),
            _ => false,
        };
    }

    /// <summary>The wrapped command's failing, read by its words as what the gh program or git says when the place it asks of could not be reached.</summary>
    private const string ReachedByItsWords = "reads the words a program that failed said - that the place it asked of could not be reached, or the status it answered - which only a program that ran and failed says; a file failure the harness met is none of them";

    /// <summary>
    /// The places that read a failure by its code being the wrapped command's failing alone, by
    /// <c>{file relative to src}|{Type}.{Member}#{n}</c> - the n-th such read of its member - with why that is right there:
    /// each takes what a program it ran answered, which a file failure the harness met (16) never is.
    /// </summary>
    private static readonly Dictionary<string, string> TwentyAlone = new(StringComparer.Ordinal)
    {
        [@"DssHarness.Core\Ci\CiChecksService.cs|CiChecksService.ReadUntilAnsweredAsync#1"] = "waits again while gh, which ran, failed or did not finish; a file failure the harness met ends the wait in its own code",
        [@"DssHarness.Core\Ci\GhProcess.cs|GhProcess.Unreached#1"] = ReachedByItsWords,
        [@"DssHarness.Core\Ci\GhProcess.cs|GhProcess.HttpStatus#1"] = ReachedByItsWords,
        [@"DssHarness.Core\Orchestration\Flow\Runners\MainTreeCommits.cs|MainTreeCommits.MadeAsync#1"] = "takes git's refusal of the commit, which ran and said no; a file failure the harness met passes as its own end",
        [@"DssHarness.Core\Orchestration\Flow\Runners\MainTreeCommits.cs|MainTreeCommits.MadeAsync#2"] = "takes git's refusal to unstage, which ran and said no, or did not finish; a file failure the harness met passes as its own end",
        [@"DssHarness.Core\Orchestration\Flow\WorkflowGitFetch.cs|WorkflowGitFetch.Unreached#1"] = ReachedByItsWords,
    };

    /// <summary>
    /// No source but the one owner of the code of what stopped work (<c>KnownCauses.CodeOfWhatStopped</c>) chooses that code
    /// again: a conditional one of whose arms is the code a failure no place made answers in (<c>KnownCauses.UnplacedCode</c>)
    /// beside the wrapped command's failing or an interruption (<c>HarnessExit.CommandFailed</c>,
    /// <c>HarnessExit.Cancelled</c>), or beside anything where its condition asks what was met (<c>KnownCauses.FileFailure</c>,
    /// <c>KnownCauses.Unplaced</c>, <c>KnownCauses.Stop</c>); or one whose condition reads a code as a failure's
    /// (<c>HarnessExit.Failed</c>) beside the wrapped command's failing; or one an arm of which is an interruption
    /// (<c>HarnessExit.Cancelled</c>), beside any other code, whose condition asks whether a stop was met
    /// (<c>KnownCauses.Stop</c>, <c>KnownCauses.Stopped</c>) itself or through a local of its member that asked it. Spelt
    /// again, one answer would say a stop, a code raised or a file failure as git's failing (16), or a file failure as a
    /// refusal (13), while the others kept it. Read from every source under <c>src</c> by the compiler's own parser, each
    /// member's locals that ask a stop read once.
    /// </summary>
    [Fact]
    public void TheCodeOfWhatStoppedWork_IsChosenByItsOneOwnerAlone()
    {
        static bool Is(ExpressionSyntax arm, params string[] codes) => codes.Contains(arm.ToString(), StringComparer.Ordinal);
        static bool Asks(ExpressionSyntax expression, params string[] rules)
            => expression.DescendantNodesAndSelf().OfType<InvocationExpressionSyntax>().Any(call => rules.Contains(call.Expression.ToString(), StringComparer.Ordinal));
        static bool Unplaced(ExpressionSyntax arm) => arm is InvocationExpressionSyntax call && call.Expression.ToString() == "KnownCauses.UnplacedCode";

        string[] stops = ["KnownCauses.Stop", "KnownCauses.Stopped"];
        var found = new List<string>();
        var stopsOf = new Dictionary<SyntaxNode, HashSet<string>>();

        // The locals of the member a conditional stands in that ask whether a stop was met, by name, read once a member.
        HashSet<string> AskingAStop(ConditionalExpressionSyntax chosen)
        {
            var member = chosen.Ancestors().OfType<MemberDeclarationSyntax>().First();

            return stopsOf.TryGetValue(member, out var known)
                ? known
                : stopsOf[member] = member.DescendantNodes().OfType<VariableDeclaratorSyntax>()
                    .Where(local => local.Initializer is { Value: var value } && Asks(value, stops))
                    .Select(local => local.Identifier.ValueText)
                    .ToHashSet(StringComparer.Ordinal);
        }

        foreach (var (relative, lines) in SourcesUnderSrc().Where(source => !string.Equals(source.Relative, @"DssHarness.Core\Results\KnownCauses.cs", StringComparison.Ordinal)))
        {
            var root = CSharpSyntaxTree.ParseText(string.Join('\n', lines), cancellationToken: TestContext.Current.CancellationToken)
                .GetRoot(TestContext.Current.CancellationToken);

            foreach (var chosen in root.DescendantNodes().OfType<ConditionalExpressionSyntax>())
            {
                var unplaced = Unplaced(chosen.WhenTrue) ? chosen.WhenFalse : Unplaced(chosen.WhenFalse) ? chosen.WhenTrue : null;

                if ((unplaced is not null
                        && (Is(unplaced, "HarnessExit.CommandFailed", "HarnessExit.Cancelled")
                            || Asks(chosen.Condition, "KnownCauses.FileFailure", "KnownCauses.Unplaced", "KnownCauses.Stop")))
                    || (Asks(chosen.Condition, "HarnessExit.Failed") && (Is(chosen.WhenTrue, "HarnessExit.CommandFailed") || Is(chosen.WhenFalse, "HarnessExit.CommandFailed")))
                    || ((Is(chosen.WhenTrue, "HarnessExit.Cancelled") || Is(chosen.WhenFalse, "HarnessExit.Cancelled"))
                        && (Asks(chosen.Condition, stops)
                            || chosen.Condition.DescendantNodesAndSelf().OfType<IdentifierNameSyntax>().Any(named => AskingAStop(chosen).Contains(named.Identifier.ValueText)))))
                {
                    found.Add($"{relative}:{chosen.GetLocation().GetLineSpan().StartLinePosition.Line + 1}");
                }
            }
        }

        Assert.Empty(found);
    }

    /// <summary>
    /// No source takes a failed file call narrower than the one rule of it (<c>KnownCauses.FileFailure</c>): every catch of
    /// one of its types alone (<see cref="IOException"/>, <see cref="UnauthorizedAccessException"/>), and every test of
    /// either - an <c>is</c>, a pattern, a switch's arm - stands in <see cref="NarrowerThanAFileFailure"/> by itself with why,
    /// one that raises what it caught as it came too, for what it does first it does for that type alone. The runtime
    /// raises the system's abort of a call as a cancellation on no token, and a denial as the other of the two types: a
    /// catch that answers one of the types would end a command, or a thread of the system's, on the others. And each entry
    /// of the table still stands, and each member its why names as its owner, in parentheses as <c>Type.Member</c>, is one a
    /// source declares. A type of either's own (<see cref="FileNotFoundException"/> and its kind) asks another question,
    /// what is there, and is none of this row's. Read from every source of the tool by the compiler's own parser.
    /// </summary>
    [Fact]
    public void NoSource_TakesAFailedFileCallNarrowerThanTheRule_ButWhereTheListSaysWhy()
    {
        var unlisted = new List<string>();
        var standing = new HashSet<string>(StringComparer.Ordinal);
        var declared = new HashSet<string>(StringComparer.Ordinal);

        foreach (var (relative, lines) in SourcesUnderSrc())
        {
            var root = CSharpSyntaxTree.ParseText(string.Join('\n', lines), cancellationToken: TestContext.Current.CancellationToken)
                .GetRoot(TestContext.Current.CancellationToken);
            var counted = new Dictionary<string, int>(StringComparer.Ordinal);

            declared.UnionWith(DeclaredIn(root));

            if (string.Equals(relative, @"DssHarness.Core\Results\KnownCauses.cs", StringComparison.Ordinal))
            {
                continue;
            }

            foreach (var node in root.DescendantNodes())
            {
                var narrower = node switch
                {
                    CatchClauseSyntax { Declaration.Type: var type } => OneOfAFileFailures(type),
                    BinaryExpressionSyntax { RawKind: (int)SyntaxKind.IsExpression, Right: TypeSyntax type } => OneOfAFileFailures(type),
                    IsPatternExpressionSyntax matched => Names(matched.Pattern, OneOfAFileFailures),
                    SwitchExpressionArmSyntax arm => Names(arm.Pattern, OneOfAFileFailures),
                    CasePatternSwitchLabelSyntax label => Names(label.Pattern, OneOfAFileFailures),
                    _ => false,
                };

                if (!narrower)
                {
                    continue;
                }

                var member = $"{relative}|{TypeOf(node)}.{MemberOf(node)}";
                var site = $"{member}#{counted[member] = counted.GetValueOrDefault(member) + 1}";

                standing.Add(site);

                if (!NarrowerThanAFileFailure.ContainsKey(site))
                {
                    unlisted.Add($"{site} ({relative}:{node.GetLocation().GetLineSpan().StartLinePosition.Line + 1}) takes a failed file call by one type alone; ask KnownCauses.FileFailure, or list it with why");
                }
            }
        }

        var stale = NarrowerThanAFileFailure.Keys.Where(site => !standing.Contains(site)).ToList();
        var gone = NarrowerThanAFileFailure
            .SelectMany(entry => OwnersNamed(entry.Value)
                .Where(owner => !declared.Contains(owner))
                .Select(owner => $"{entry.Key}: its why names {owner}, which no source declares"))
            .ToList();

        Assert.Empty(unlisted);
        Assert.Empty(stale);
        Assert.Empty(gone);
        Assert.Contains(
            Prose.Words(
                "stands only in a list that says why each is right "
                + $"(`{nameof(ArchitectureTests)}.{nameof(NoSource_TakesAFailedFileCallNarrowerThanTheRule_ButWhereTheListSaysWhy)}`)"),
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>A build directory's failure asks the room alone: one the room does not explain, the system's abort among it, is raised as it came.</summary>
    private const string AsksTheRoom = "asks whether want of room stopped the build, which raises what it does not explain as it came (RoomFloorWatch.Explains) - several raised together where each is a write that failed (KnownCauses.EachIs); a denial and the system's abort are no want of room";

    /// <summary>The walk of links is the tool's own, over native calls of its own, which raise no cancellation.</summary>
    private const string TheWalksOwn = "the one walk of links raises it itself, of a link it could not follow; what it could not look at is an untold place, which passes, as the walk HeldLinkWalk holds raises it (Walking.Unwalked)";

    /// <summary>A hold alone is waited out; the next catch of the same try asks the one rule of every other failure.</summary>
    private const string AHoldAlone = "asks whether another open holds the file, which passes once it is let go; every other failure goes on to the next catch, which asks the one rule (FileHolds.HeldElsewhere)";

    /// <summary>An ending the work's own code raised is asked for by its type, whatever else a file call raised.</summary>
    private const string AnEndingOfItsOwn = "asks for an ending the work's own code raised of the file it wrote, a type of the tool's own, alone or with a temporary left beside it (TemporaryBeside.Ending); every other failure passes, or goes on to the next catch, which asks the one rule";

    /// <summary>A path that leads nowhere is the walk's own to say, of that type alone.</summary>
    private const string ThatLeadsNowhere = "asks whether the path leads nowhere, which the walk raises as that type alone (KnownCauses.LeadsNowhere); any other failure passes";

    /// <summary>A denial is told apart from the other failures, whose catch beside it asks the one rule or says the same of them.</summary>
    private const string ADenialApart = "a denial, answered otherwise than any other failure of the tool's own native call, which raises no cancellation";

    /// <summary>What became of a name is asked where Windows denied it, which it raises as that type alone; what stands is raised as it came.</summary>
    private const string AsksWhatWent = "asks what became of a name Windows denied, which it raises as that type alone: one gone, or being deleted, is not there, and what stands is raised as it came (FileHolds.DeniedAsItWent)";

    /// <summary>
    /// The places that take a failed file call by one of its types alone, by <c>{file relative to src}|{Type}.{Member}#{n}</c>
    /// - the n-th such place of its member - with why that is right there.
    /// </summary>
    private static readonly Dictionary<string, string> NarrowerThanAFileFailure = new(StringComparer.Ordinal)
    {
        [@"DssHarness.Core\Agents\AppendLog.cs|AppendLog.OpenFileOnceFree#1"] = "asks whether another open holds the log, which passes once it is let go; any other failure is raised as it came (FileHolds.HeldElsewhere)",
        [@"DssHarness.Core\FileSystem\FileHolds.cs|FileHolds.Delete#1"] = "asks whether another open holds the file it removes, which passes once it is let go; any other failure is raised as it came (FileHolds.HeldElsewhere)",
        [@"DssHarness.Core\Agents\Runtime\AgentToolRuntime.Web.cs|AgentToolRuntime.DownloadAsync#1"] = AnEndingOfItsOwn,
        [@"DssHarness.Core\Agents\Runtime\AgentToolRuntime.Writes.cs|AgentToolRuntime.EditAsync#1"] = AnEndingOfItsOwn,
        [@"DssHarness.Core\Agents\Runtime\AgentToolRuntime.Writes.cs|AgentToolRuntime.EditAsync#2"] = AnEndingOfItsOwn,
        [@"DssHarness.Core\Agents\Runtime\AgentToolRuntime.Writes.cs|AgentToolRuntime.EditAsync#3"] = AnEndingOfItsOwn,
        [@"DssHarness.Core\Build\BuildService.cs|BuildService.Filled#1"] = AsksTheRoom,
        [@"DssHarness.Core\Build\BuildService.cs|BuildService.TreeSaysAsync#1"] = TheWalksOwn,
        [@"DssHarness.Core\Build\MSBuildWitness.cs|MSBuildWitness.MadersIn#1"] = "raised by the parse of a text already read, which says what of it does not read; the reading before it asks the one rule",
        [@"DssHarness.Core\Execution\LibcInotifyCalls.cs|LibcInotifyCalls.AddWatch#1"] = "gives a failure its catch took by the one rule the system's number for its kind, every other kind its own",
        [@"DssHarness.Core\FileSystem\AppendFile.cs|PhysicalAppendFile.Open#1"] = AHoldAlone,
        [@"DssHarness.Core\FileSystem\AppendFile.cs|PhysicalAppendFile.Open#2"] = AsksWhatWent,
        [@"DssHarness.Core\FileSystem\FileHolds.cs|FileHolds.NoRoom#1"] = "asks whether a failure is a write there was no room for, which only the system's refusal of the write says, by its own code, read through what carries it; a denial is never a want of room (FileHolds.NoRoom)",
        [@"DssHarness.Core\FileSystem\FileHolds.cs|FileHolds.RemoveTreeAsync#1"] = "asks whether Windows denied the removal of an entry this user may remove, which it raises as that type alone and which passes once whoever deletes it lets go; every other failure is raised as it came (WindowsHolds.Unremovable)",
        [@"DssHarness.Core\FileSystem\FileHolds.cs|FileHolds.HeldWhy#1"] = "asks whether another open holds the file a read failed on, which only the system's refusal of the open says, by its own code; every other failure, and none, waits on no holder (FileHolds.HeldElsewhere)",
        [@"DssHarness.Core\FileSystem\HeldDirectory.cs|HeldDirectory.NoEntryNamed#1"] = "asks whether the system refused the name by the error it raised, which it raises as that type alone (IHeldNative.RefusesName); a denial or an abort is no name refused",
        [@"DssHarness.Core\FileSystem\HeldDirectory.cs|HeldDirectory.MakeExecutable#1"] = "takes the denial of a mode on a file this process has just made as a file system that keeps none, which denies it alone; any other failure is the write's",
        [@"DssHarness.Core\FileSystem\HeldDirectory.cs|HeldDirectory.LeadsRound#1"] = "asks whether the system's own error says the path's links lead round, which it raises as that type alone (IHeldNative.LeadsRound); a denial or an abort is no such answer",
        [@"DssHarness.Core\FileSystem\HeldLinkWalk.cs|Walking.Step#1"] = ADenialApart,
        [@"DssHarness.Core\FileSystem\HeldLinkWalk.cs|Walking.Step#2"] = "raised by the tool's own open of the entry, a native call that raises no cancellation; a denial is the catch before it, and a name no entry can have passes (KnownCauses.LeadsNowhere)",
        [@"DssHarness.Core\FileSystem\HeldLinkWalk.cs|Walking.KindOrUntold#1"] = ADenialApart,
        [@"DssHarness.Core\FileSystem\HeldLinkWalk.cs|Walking.KindOrUntold#2"] = "raised by the tool's own look at the entry, a native call that raises no cancellation; a denial is the catch before it, and a name no entry can have passes (KnownCauses.LeadsNowhere)",
        [@"DssHarness.Core\FileSystem\HeldLinkWalk.cs|Walking.Linked#1"] = ADenialApart,
        [@"DssHarness.Core\FileSystem\HeldLinkWalk.cs|Walking.Linked#2"] = "raised by the tool's own reading of a link, a native call that raises no cancellation; a denial is the catch before it",
        [@"DssHarness.Core\FileSystem\HeldLinkWalk.cs|Walking.Up#1"] = ADenialApart,
        [@"DssHarness.Core\FileSystem\HeldLinkWalk.cs|Walking.Up#2"] = "raised by the tool's own opening of the directory above, a native call that raises no cancellation; a denial is the catch before it",
        [@"DssHarness.Core\FileSystem\HeldLinkWalk.cs|Walking.Root#1"] = ADenialApart,
        [@"DssHarness.Core\Agents\Isolation\IsolatedFiles.cs|IsolatedFiles.GitEntriesAndDirectories#1"] = "answers none for a directory this process may not list, as the whole file system's own listing does (IFileSystem.GitEntriesAndDirectories): git lists it no more than this; any other failure is raised",
        [@"DssHarness.Core\FileSystem\PhysicalFileSystem.cs|PhysicalFileSystem.DeleteFile#1"] = AsksWhatWent,
        [@"DssHarness.Core\FileSystem\PhysicalFileSystem.cs|PhysicalFileSystem.DeleteFile#2"] = "Windows' denial of the removal of a read-only file, which is made writable and removed again; no other failure is one",
        [@"DssHarness.Core\FileSystem\PhysicalFileSystem.cs|PhysicalFileSystem.OpenRead#1"] = "asks what became of a name whose open Windows denied, which it raises as that type alone; what still refuses is raised as it came (WindowsHolds.AfterADenial)",
        [@"DssHarness.Core\FileSystem\PhysicalFileSystem.cs|PhysicalFileSystem.KindOf#1"] = AsksWhatWent,
        [@"DssHarness.Core\FileSystem\PhysicalFileSystem.cs|PhysicalFileSystem.StandingOf#1"] = AsksWhatWent,
        [@"DssHarness.Core\FileSystem\FileHolds.cs|FileHolds.DeniedAsItWent#1"] = AsksWhatWent,
        [@"DssHarness.Core\FileSystem\FileHolds.cs|FileHolds.OrNotThere#1"] = AsksWhatWent,
        [@"DssHarness.Core\FileSystem\PhysicalFileSystem.cs|PhysicalFileSystem.ReplaceWithAsync#1"] = "what the one reading of Windows' own move's abort answered: a refusal, or the caller's stop, raised (PhysicalFileSystem.Aborted)",
        [@"DssHarness.Core\FileSystem\PhysicalFileSystem.cs|PhysicalFileSystem.Renaming#1"] = "marks the rename's own denial, which Windows raises as that type alone, for the wait to read this user's rights for, and raises it as it came (PhysicalFileSystem.Renaming)",
        [@"DssHarness.Core\FileSystem\HeldDirectory.cs|HeldDirectory.AsItWas#1"] = "asks whether another program's hold kept the file from being read again, which Windows raises as that type alone; any other failure is raised as it came (FileHolds.HeldElsewhere)",
        [@"DssHarness.Core\FileSystem\HeldDirectory.cs|HeldDirectory.AsItWas#2"] = "asks whether a denied read is a file being deleted, which Windows raises as that type alone, before this user's right to read it is asked; any other failure is raised as it came (WindowsHolds.ReadMissing)",
        [@"DssHarness.Core\FileSystem\PhysicalFileSystem.cs|PhysicalFileSystem.WaitsOn#1"] = "asks whether the rename itself was denied, which Windows raises as that type alone, before this user's rights are read for it; any other failure waits for nothing (WindowsHolds.RightMissing)",
        [@"DssHarness.Core\FileSystem\PhysicalFileSystem.cs|PhysicalFileSystem.HolderOf#1"] = "asks whether a refusal is another program's hold, which Windows raises as that type alone (WindowsHolds.HeldBy)",
        [@"DssHarness.Core\FileSystem\TreeMirror.Back.cs|TreeMirror.Once#1"] = "asks whether another put the object there first, of the tool's own native call; any other failure passes",
        [@"DssHarness.Core\FileSystem\OpenedFiles.cs|OpenedFiles.OnWindows#1"] = ADenialApart,
        [@"DssHarness.Core\FileSystem\OpenedFiles.cs|OpenedFiles.FinalPathAt#1"] = ADenialApart,
        [@"DssHarness.Core\Platform\ProcessView.cs|ProcessView.IdOf#1"] = "asks whether the process ended as its status was read, which the kernel says by an error of its own; any other failure goes on to the next catch, which asks the one rule",
        [@"DssHarness.Core\FileSystem\TreeMirror.cs|Walking.Filed#1"] = "asks whether the file is still one, of the tool's own native call; any other failure goes on to the next catch, which asks the one rule",
        [@"DssHarness.Core\FileSystem\TreeMirror.cs|Walking.HeldAsLink#1"] = ADenialApart,
        [@"DssHarness.Core\FileSystem\TreeMirror.cs|Walking.HeldAsLink#2"] = "raised by the tool's own reading of a link, a native call that raises no cancellation; a denial is the catch before it",
        [@"DssHarness.Core\FileSystem\UntoldPathException.cs|UntoldPathException.Denied#1"] = "asks whether a denial, and nothing else, is why the place could not be looked into",
        [@"DssHarness.Core\FileSystem\WindowsLinks.cs|WindowsLinks.IsLink#1"] = "a denial, of which the look at the entry says whether a link is there; every other failure goes on to the next catch, which asks the one rule",
        [@"DssHarness.Core\FileSystem\WindowsLinks.cs|WindowsLinks.IsLink#2"] = "a denial of the look itself, after which nothing says a link is there; every other failure goes on to the next catch, which asks the one rule",
        [@"DssHarness.Core\Git\GitLockFile.cs|GitLockFile.Put#1"] = "asks whether another git's lock is there, of the tool's own native call; any other failure passes",
        [@"DssHarness.Core\Mutations\ArmTestRunner.cs|ArmTestRunner.ReadAsync#1"] = AHoldAlone,
        [@"DssHarness.Core\Orchestration\AgentFold.cs|AgentFold.LookAsync#1"] = TheWalksOwn,
        [@"DssHarness.Core\Orchestration\AgentService.cs|AgentService.StandsIn#1"] = TheWalksOwn,
        [@"DssHarness.Core\Pages\KeptAnswers.cs|KeptAnswers.FailureSaid#1"] = "says a failure its caller took by the one rule (KnownCauses.FileFailure) in the words of its kind - a denial, the system's abort, every other by its code - never the system's own, which name a path; every kind is answered, none passed by",
        [@"DssHarness.Core\Platform\MachineWideMutex.cs|MachineWideMutex.Open#1"] = "a mutex of another user's, which no further try opens; every other failure goes on to the next catch, which asks the one rule",
        [@"DssHarness.Core\Processes\ContainExec.cs|StartStatus.Say#1"] = "a channel the process runner let go of, which nobody reads; the system's abort of a line it still reads goes on to the next catch, which gives the start up",
        [@"DssHarness.Core\Processes\IsolateExec.cs|Handing.InAsync#1"] = "a program that reads no more of its input, which MXC's library says by either type; every other failure goes on to the next catch, which says the input was cut",
        [@"DssHarness.Core\Platform\HeldTrees.cs|HeldTrees.ClosedBy#1"] = "asks whether an isolation denied the look, which the system raises as that type alone, to say to run outside it; the look's failure itself is refused by the rule, whatever it is (KnownCauses.FileFailure)",
        [@"DssHarness.Core\Processes\ProcessGoing.cs|ProcessGoing.EveryThread#1"] = "a thread gone since it was listed; a read aborted or denied says nothing of one and goes on to the next catch, which calls none gone",
        [@"DssHarness.Core\Processes\ProcessRunner.cs|ProcessRunner.HeardAsync#1"] = "a step gone before it heard its connection taken, whose end says why; one whose write the system aborted still waits, so it passes and the step is ended",
        [@"DssHarness.Core\Processes\ProcessRunner.cs|ProcessRunner.WriteInputAsync#1"] = "a child that ceased to read; the system's abort goes on to the next catch, which asks whether the child still runs",
        [@"DssHarness.Core\Processes\ProcessRunner.cs|ProcessRunner.GoOnAsync#1"] = "an input that takes nothing more; the system's abort of one write goes on to the next catch, after which the next are written",
        [@"DssHarness.Core\Repository\CommittedHarness.cs|CommittedHarness.WrittenOutAsync#1"] = AnEndingOfItsOwn,
        [@"DssHarness.Core\Runs\BuildDirectoryRemoval.cs|BuildDirectoryRemoval.TakenOver#1"] = "asks whether the directory went to another, of the tool's own native call; any other failure passes",
        [@"DssHarness.Core\SetUps\SetUpConfinement.cs|SetUpConfinement.DirectoryOpensAt#1"] = "a denial of the directory itself, which a start passes over; every other failure goes on to its caller's catch, which asks the one rule (SetUpConfinement.PassedOver)",
        [@"DssHarness.Core\SetUps\SetUpConfinement.cs|SetUpConfinement.Found#1"] = ThatLeadsNowhere,
        [@"DssHarness.Core\SetUps\SetUpConfinement.cs|SetUpConfinement.Followed#1"] = ThatLeadsNowhere,
        [@"DssHarness.Core\Sync\SyncRefusals.cs|SyncRefusals.Refusal#1"] = "asks whether another open holds the file, of a failure its read took by the one rule; every other is said in the system's own words (FileHolds.HeldElsewhere)",
        [@"DssHarness.Core\Testing\KeptOnFailure.cs|KeptOnFailure.KeepAsync#1"] = AnEndingOfItsOwn,
        [@"DssHarness.Core\Worktrees\WorktreeInspector.cs|WorktreeInspector.DeleteTemporaryCopyAsync#1"] = AHoldAlone,
    };

    /// <summary>Whether <paramref name="type"/> names one of a file failure's two types, and none of a type of its own below them.</summary>
    private static bool OneOfAFileFailures(ExpressionSyntax type) => Rightmost(type) is "IOException" or "UnauthorizedAccessException";

    /// <summary>Whether <paramref name="type"/> names a cancellation: <see cref="OperationCanceledException"/> or <see cref="TaskCanceledException"/>.</summary>
    private static bool Cancellation(ExpressionSyntax type) => Rightmost(type) is "OperationCanceledException" or "TaskCanceledException";

    /// <summary>Whether <paramref name="pattern"/> names a cancellation anywhere in it (<see cref="Names"/>).</summary>
    private static bool NamesACancellation(PatternSyntax pattern) => Names(pattern, Cancellation);

    /// <summary>
    /// Whether <paramref name="pattern"/> names a type <paramref name="asked"/> takes anywhere in it, its alternatives,
    /// negations and properties' types among them.
    /// </summary>
    private static bool Names(PatternSyntax pattern, Func<ExpressionSyntax, bool> asked)
        => pattern.DescendantNodesAndSelf().Any(node => node switch
        {
            TypePatternSyntax typed => asked(typed.Type),
            DeclarationPatternSyntax declared => asked(declared.Type),
            RecursivePatternSyntax { Type: { } type } => asked(type),
            ConstantPatternSyntax { Expression: NameSyntax or MemberAccessExpressionSyntax } named => asked(named.Expression),
            _ => false,
        });

    /// <summary>The whole chain of <c>&amp;&amp;</c>s <paramref name="test"/> stands in, parentheses aside: itself where it stands in none.</summary>
    private static ExpressionSyntax Chain(ExpressionSyntax test)
    {
        var chain = test;

        while (chain.Parent is ParenthesizedExpressionSyntax or BinaryExpressionSyntax { RawKind: (int)SyntaxKind.LogicalAndExpression })
        {
            chain = (ExpressionSyntax)chain.Parent;
        }

        return chain;
    }

    /// <summary>
    /// Whether one of <paramref name="condition"/>'s <c>&amp;&amp;</c>s reads whose a cancellation is: a token asked whether it
    /// is cancelled, not negated, or <c>KnownCauses.Stop</c> asked, either way.
    /// </summary>
    private static bool ReadsWhose(ExpressionSyntax condition)
        => condition switch
        {
            ParenthesizedExpressionSyntax parenthesized => ReadsWhose(parenthesized.Expression),
            BinaryExpressionSyntax { RawKind: (int)SyntaxKind.LogicalAndExpression } both => ReadsWhose(both.Left) || ReadsWhose(both.Right),
            MemberAccessExpressionSyntax { Name.Identifier.ValueText: "IsCancellationRequested" } => true,
            InvocationExpressionSyntax call => AsksStop(call),
            PrefixUnaryExpressionSyntax { RawKind: (int)SyntaxKind.LogicalNotExpression, Operand: InvocationExpressionSyntax call } => AsksStop(call),
            _ => false,
        };

    /// <summary>
    /// Whether <paramref name="call"/> asks the one reading of a cancellation, <c>KnownCauses.Stop</c> - itself, or over
    /// what an end began as (<c>KnownCauses.Stopped</c>, <c>KnownCauses.StoppedWithoutDefect</c>), which ask it of that.
    /// </summary>
    private static bool AsksStop(InvocationExpressionSyntax call)
        => Dotted(call.Expression) is { } called
            && StopReadings.Any(reading => called == $"KnownCauses.{reading}" || called.EndsWith($".KnownCauses.{reading}", StringComparison.Ordinal));

    /// <summary>The readings of whose a cancellation is: <c>KnownCauses.Stop</c>, and those that ask it of the end something began as.</summary>
    private static readonly string[] StopReadings = ["Stop", "Stopped", "StoppedWithoutDefect"];

    /// <summary>Whether <paramref name="call"/> asks <c>KnownCauses.PartWay</c> what a stop part way ends with.</summary>
    private static bool StopPartWay(InvocationExpressionSyntax call)
        => call.Expression is MemberAccessExpressionSyntax { Name.Identifier.ValueText: "PartWay", Expression: IdentifierNameSyntax { Identifier.ValueText: "KnownCauses" } };

    /// <summary>What a catch hands what it caught to, said for a failure: each, or none.</summary>
    private static string Said(IReadOnlySet<string> handed) => handed.Count == 0 ? "nothing" : string.Join(", ", handed.Order(StringComparer.Ordinal));

    /// <summary>What ends on the way out says what it could not do and never raises it over what is in flight.</summary>
    private const string OnTheWayOut = "a clean-up on the way out: what it could not do is said or left for the next, never raised over the result or the failure in flight";

    /// <summary>What a sweep of what an earlier run left meets is said and left, beside this command's own work.</summary>
    private const string Swept = "a sweep of what an earlier run left, beside this command's own work: what it cannot reach is said and left for the next sweep";

    /// <summary>Whose a claim is where none can be listed is not known, so the force given takes none of them.</summary>
    private const string TakenByNoForce = "what stood claimed as the command began, for its --force-lock: where it cannot be listed that is said and none is taken, so a claim another run holds is refused as without the option";

    /// <summary>What is kept to be raised later goes on as it came.</summary>
    private const string KeptAsItCame = "kept as it came, and raised as it came once the work around it has ended";

    /// <summary>One directory of a listing that cannot be told is said, and the rest listed.</summary>
    private const string OneOfTheListing = "one directory of a listing that cannot be told: said with its name in the words the place ends in (KnownCauses.Meaning), nothing below it listed, and every other listed - whoever works on that one is refused naming the place";

    /// <summary>One run, or one side-task, of a listing that cannot be read is said with it.</summary>
    private const string OneUnread = "one member of a listing that cannot be read: named with why, in the words a command on it by its name is refused with (KnownCauses.MeaningAmong), and the way on, every other listed, and the listing ending in its code - a place 13 (ListedUnread.CodeOf)";

    /// <summary>What a hold's waiter is handed it raises as it came.</summary>
    private const string HandedToTheWaiter = "handed to the waiter as the hold's failure, which raises it as it came";

    /// <summary>A refusal of the run a leg's end began as ends the run: an untold place alone 13, naming it.</summary>
    private const string RefusalBegun = "KnownCauses.RefusalBegun: an untold place the leg raised alone ends the run as the refusal it comes to, 13 naming the place; one kept beside another end is that end's line, the place refusing the run after it (LegEntry.WithRefusalMet)";

    /// <summary>A place a leg's clean met once something of the leg had gone ends the run after the line that says what went.</summary>
    private const string CleanEnded = "kept on the leg's line (LegEntry.WithRefusalMet), which says what had gone: recorded, the place then refuses the run, 13 naming it (LegEntry.EndsTheRun)";

    /// <summary>A place a clean's removal of the copies kept in a tree met is raised as it came once what had gone is kept.</summary>
    private const string CleanKept = "kept as it came beside what had gone by then, and raised by the leg's clean, whose line says what went before the place refuses the run (LegEntry.EndsTheRun)";

    /// <summary>A place that ended a removal of the copies kept in a tree is handed to the one owner of that end.</summary>
    private const string WorkersEndedPartWay = "handed to the one owner of a removal of copies kept in a tree that ends part way (LocalSyncTransport.EndedPartWay): carried in its answer beside what had gone by then (WorkersRemoval.Untold), and raised as it came where nothing had, or it was only measured";

    /// <summary>A place that ended a removal of the copies kept in a tree once one had gone is answered beside what went.</summary>
    private const string WorkersEnded = "carried in the removal's answer beside what had gone by then (WorkersRemoval.Untold), here and from a host, and raised by whoever asked for it once it has said what went";

    /// <summary>An end a removal of a build directory met is answered beside what it had done, for whoever asked to raise.</summary>
    private const string RemovalMet = "kept as it came beside what the removal had done by then (BuildDirectoryRemoved.Met), and raised by whoever asked for it once it has read that";

    /// <summary>A refusal of the run an arm's end began as ends the sweep, then the run: an untold place alone 13, naming it.</summary>
    private const string ArmsRefusalBegun = "KnownCauses.RefusalBegun: an untold place the arm raised alone ends the sweep and then the run as the refusal it comes to, 13 naming the place; one kept beside another end is that end's arm line, the place ending the sweep after it (KnownCauses.RefusalAfterTheLine)";

    /// <summary>A command's end is said by the one mapping every failure is read by.</summary>
    private const string SaidByMeaning = "said through KnownCauses.Meaning, by which an untold place ends 13 naming it";

    /// <summary>A side-task refused ends as the place's refusal.</summary>
    private const string RefusedByThePlace = "a side-task's refusal: KnownCauses.PartWay ends it 13 in the place's own refusal, carried on its answer by the one factory (PartWayOf.Outcome), with its records named";

    /// <summary>A side-task refused before or as it is claimed says what became of its records.</summary>
    private const string RefusedAtTheClaim = "a side-task's refusal before or at its claim: KnownCauses.PartWay answers it in its own code and words - a place 13 - carried by the one factory (PartWayOf.Outcome), saying no records were written, or naming those there are";

    /// <summary>A turn refused in a chat ends that turn alone.</summary>
    private const string SaidInTheChat = "a chat's turn refused ends that turn and never the command: the person is told the place's refusal in the words of the one answer of a side-task's refusal, KnownCauses.PartWay's, and the chat stays open";

    /// <summary>A policy that cannot decide denies.</summary>
    private const string Undecided = "a decision the policy cannot make denies the agent's call, never allows it; the place is named in why";

    /// <summary>A step that stopped part way after it wrote says what is in and how to finish it, whatever stopped it.</summary>
    private const string PartWay = "a step that stopped part way after it wrote: KnownCauses.PartWay ends it 13 naming the place, carried on its answer by the one factory (PartWayOf.Outcome), beside what was written and how to finish or undo it";

    /// <summary>The isolation's file system answers its questions as the whole file system does.</summary>
    private const string AsTheFileSystemAnswers = "a question the whole file system answers rather than raises (IFileSystem), answered as it does for an untold place";

    /// <summary>A set-up's line that meets one is refused, the place named in why.</summary>
    private const string SetUpRefused = "the set-up's line refused, naming the place: the leg failed for it, a refusal of the run's configuration (LegSetUps.Confined)";

    /// <summary>Where a place the isolation hides is, or a mount of it opens, is untold: refused by whoever would hide it.</summary>
    private const string HiddenUntold = "where a hidden place is, or a mount of it opens, is untold, naming the place (HiddenSpelt.Untold): refused by whoever would hide it, the isolation of a launch or an execution and a pull (AgentIsolation.Judged)";

    /// <summary>An address, or a file a git's line names, whose place is untold: that git refused.</summary>
    private const string GitUnplaced = "where git would open what its line names is untold: that git refused over the tree and its mirror alike, naming the place (GitPlaced.Unplaced), as one is for any path the tool cannot place";

    /// <summary>A fetch of a remote workflow that met one could not run: said with the cache, the place carried on.</summary>
    private const string FetchCouldNotRun = "a fetch that could not run (WorkflowResolution.CouldNotRun): said as the place's refusal, 13, naming the workflow cache, the place carried on (KnownCauses.InOtherWords)";

    /// <summary>What the close of a run's records met and does not say as a warning.</summary>
    private const string KeptByTheClose = "a place met as the run's records close - the plan or the status written, the events flushed, a log closed: kept, never thrown over the failure in flight, and handed once every log is closed to the session's way out (FlowRunLeaving.Closing) as what the letting go met (FlowRunLet.Met) - said after an answer in order, or raised beside what leaves - or raised by the close itself where no one is told";

    /// <summary>A leg whose host's earlier starts failed says them in what ends it with no line.</summary>
    private const string RestartsSaid = "what the host's earlier starts said, said in the place's refusal, 13, the place carried on (KnownCauses.InOtherWords), as in any refusal that ends the leg with no line (HostRestarts.On)";

    /// <summary>What a host's earlier starts said is said in memory, never looked for on the disk.</summary>
    private const string RestartsMadeInMemory = "HostRestarts.On: what the earlier starts said, made into the words of what it is given in memory through KnownCauses.InOtherWords, for a refusal, a failure or a place alone - none a defect, which it would refuse - looking at nothing on the disk";

    /// <summary>
    /// The catches of the tool that take an untold place, each by itself, with the owner it hands the place to - the code
    /// that receives it, as the row reads what it hands what it caught to, never a test of it - and why that owner says
    /// what the place comes to: none turns one into a
    /// failure, a refusal or a line of its own that ends a command any other way than 13 naming the place.
    /// </summary>
    private static readonly Dictionary<string, (string Owner, string Why)> UntoldTakers = new(StringComparer.Ordinal)
    {
        [@"DssHarness.Core\Agents\AgentContinuation.cs|AgentContinuationText.ReadAsync#1"] = ("Task.FromException", "a making of the record that raised before it ran: kept as the record's one making, faulted, so every reading of it awaits what was raised as it came, as a making that raised as it ran is"),
        [@"DssHarness.Core\Agents\AgentEventPump.cs|AgentEventPump.CompleteAsync#1"] = ("StopFailure", KeptAsItCame),
        [@"DssHarness.Core\Commands\VerifyGitService.cs|VerifyGitService.OfItsOwnAsync#1"] = ("new Undecided", "whose repository a directory is: kept as why it could not be told, which init raises as it came before it writes, and verify-git, which answers of git alone, does not say"),
        [@"DssHarness.Core\Agents\Policy\AgentProgramPlaces.cs|AgentProgramPlaces.Started#1"] = ("InTheStore", "where a program of an app execution alias leads, past the Store's folder: told by what the system opens where no step is a link, else raised again of the same place (AgentProgramPlaces.InTheStore)"),
        [@"DssHarness.Core\Git\GitStartedPrograms.cs|GitStartedPrograms.LeadsTo#1"] = ("EndedAt", "where a place git may read or start from leads: kept as untold, which refuses the commit or the push where anything opens there for this user (GitStartedPrograms.OfAPlace), and is nobody's where nothing does, for no git of this user's starts anything there"),
        [@"DssHarness.Core\Agents\Isolation\AgentIsolation.cs|AgentIsolation.WindowsUsers#1"] = ("said.Add", "where a place of the Windows machine's user leads: said in its words as why that user's places stay readable, for no work is refused for them"),
        [@"DssHarness.Core\Git\GitWorkRecords.cs|GitWorkRecords.Leave#1"] = ("return", "where the account's file of launches leads as a process ends: goes back as why its record stayed, which nothing hangs on, for a record whose process has ended is read by nobody"),
        [@"DssHarness.Core\Agents\Isolation\HollowedMounts.cs|HollowedMounts.Of#1"] = ("return", "whether a link is on the way of a path that opens a hidden place: goes back as why that path is not held, which is said as the work starts"),
        [@"DssHarness.Core\Agents\Isolation\HollowedMounts.cs|HollowedMounts.Of#2"] = ("new Reached", "which place of the Windows machine a mount, or a hidden place, really is: kept with why, said of a mount that may open one (HollowedMounts.Untold), for its letter alone may tell the two apart"),
        [@"DssHarness.Core\Agents\Isolation\HiddenWays.cs|HiddenWays.Followed#1"] = ("new HiddenWay", "where a hidden place leads as a command line is made, or a tool is called: kept with why, and said of a command's as one the work may read, for no command is refused for what cannot be told"),
        [@"DssHarness.Core\Processes\ContainerGrants.cs|ContainerGrants.Entries#1"] = ("Untold", "whether a link stands at a directory held read alone, as a container is made: kept as why the program is not started (ContainerGrants.Led)"),
        [@"DssHarness.Core\Processes\ContainerGrants.cs|ContainerGrants.Led#1"] = ("return", "whether a link stands at a root a program writes: goes back as why the program is not started, or is ended with no result"),
        [@"DssHarness.Core\Processes\ContainerGrants.cs|ContainerGrants.Led#2"] = ("return", "whether a link stands at an entry a program writes: goes back as why the program is not started, or is ended with no result"),
        [@"DssHarness.Core\Processes\SandboxExec.cs|SandboxExec.HiddenAt#1"] = ("AsSpelt", "the real spelling of a hidden place as macOS's rules are made: the rule laid at it as it is spelt, for no command is stopped for a hidden place that cannot be walked, and the child cannot walk to it either"),
        [@"DssHarness.Core\Agents\Policy\AgentPolicy.cs|AgentPolicy.ResolvedOrSpelt#1"] = ("AsSpelt", "where a place of the Windows machine's user leads: the place kept as it is spelt, refused to every file tool by that name, for no agent is kept from starting for it"),
        [@"DssHarness.Core\Agents\AgentEventPump.cs|AgentEventPump.RecordAsync#1"] = ("RecordFailure", "the record lost: kept, the run stopped, and raised as it came once the run has ended"),
        [@"DssHarness.Core\Agents\AgentEventPump.cs|AgentEventPump.HandAsync#1"] = ("ListenerFailure", KeptAsItCame),
        [@"DssHarness.Core\Agents\Runtime\GraphBehindWrites.cs|GraphBehindWrites.TakeInAsync#1"] = ("met", "met by a sync that goes on behind the run's writes: kept, and raised as it came once the run's next call is answered, or as the run ends (GraphBehindWrites.TakeMet)"),
        [@"DssHarness.Core\Agents\AgentRunner.cs|AgentRunner.EndAsync#1"] = ("unclosed", "closing the run's stored stream, already open, which reaches no path: no untold place comes to it"),
        [@"DssHarness.Core\Agents\AgentRunner.cs|AgentRunner.Written#1"] = ("KnownCauses.BesideFailure", "met as the run's result was written, what the run did told first: raised as it came, or beside what the run raises - the client's, else a listener's - its place carried on"),
        [@"DssHarness.Core\Agents\AgentRunner.cs|AgentRunner.NamedAsync#1"] = ("return", "goes back beside the result it is written into, and is raised as it came once the result is written"),
        [@"DssHarness.Core\Agents\AgentRunner.cs|AgentRunner.OrderedAsync#1"] = ("return", "goes back beside the result it is written into, and is raised as it came once the result is written"),
        [@"DssHarness.Core\Agents\AgentRunner.cs|AgentRunner.OrderedAsync#2"] = ("return", "goes back beside the result it is written into, and is raised as it came once the result is written"),
        [@"DssHarness.Core\Agents\AgentRunner.cs|AgentRunner.TellRaised#1"] = ("KnownCauses.BesideFailure", "met as whoever keeps what a raising run did was told it: raised beside what the run raises, read together with it, its place carried on"),
        [@"DssHarness.Core\Agents\AgentRunner.cs|AgentRunner.SpentAsItRaisedAsync#1"] = ("KnownCauses.BesideFailure", "met as what a raising launch spent was recorded: raised beside what the launch raised, its place carried on"),
        [@"DssHarness.Core\Agents\ClaudeCode\ClaudeCodeClient.cs|Launch.ServeAsync#1"] = ("_arrivals.Writer.TryWrite", "handed to the launch's loop as an arrival, which raises it as it came"),
        [@"DssHarness.Core\Agents\ClaudeCode\ClaudeCodeClient.cs|Launch.Decide#1"] = ("new Denied", Undecided),
        [@"DssHarness.Core\Agents\ClaudeCode\ClaudeCodeClient.cs|Launch.Ended#1"] = ("tasks", "each fault was handed to the launch's loop as an arrival, which raises it as it came"),
        [@"DssHarness.Core\Agents\ClaudeCode\ClaudeCodeInstall.cs|ClaudeCodeInstall.Followed#1"] = ("return", "handed back in what the walk of the install answers, whose reader raises it as it came"),
        [@"DssHarness.Core\Agents\Isolation\IsolatedFiles.cs|IsolatedFiles.DirectorySize#1"] = ("AsTheWholeFileSystemAnswers", AsTheFileSystemAnswers),
        [@"DssHarness.Core\Agents\Isolation\IsolatedFiles.cs|IsolatedFiles.Is#1"] = ("AsTheWholeFileSystemAnswers", AsTheFileSystemAnswers),
        [@"DssHarness.Core\Agents\Isolation\IsolatedFiles.cs|IsolatedFiles.IsDirectory#1"] = ("AsTheWholeFileSystemAnswers", AsTheFileSystemAnswers),
        [@"DssHarness.Core\Agents\Isolation\KeptSignIns.cs|KeptSignIns.Looked#1"] = ("unlooked", "a folder near the person's other checkouts, which each look answers for itself: one the work, run as the same user, may not look into either holds no sign-in it reads, and a slot that cannot be listed is hidden"),
        [@"DssHarness.Core\Agents\Isolation\PlaceSpellings.cs|PlaceSpellings.Linked#1"] = ("WindowsTold.Not", HiddenUntold),
        [@"DssHarness.Core\Agents\Policy\AgentPolicy.Readings.cs|AgentPolicy.ResolvedPlace#1"] = ("Unresolved", "a place the policy cannot resolve stands apart, as its own text, which no rule naming another place reaches"),
        [@"DssHarness.Core\Agents\Policy\AgentPolicy.cs|AgentPolicy.Web#1"] = ("Undecided", Undecided),
        [@"DssHarness.Core\Agents\Policy\AgentPolicy.cs|AgentPolicy.WebSource#1"] = ("Undecided", Undecided),
        [@"DssHarness.Core\Agents\Policy\AgentPolicy.cs|AgentPolicy.WebFill#1"] = ("Undecided", Undecided),
        [@"DssHarness.Core\Agents\Policy\AgentPolicy.cs|AgentPolicy.Decide#1"] = ("Undecided", Undecided),
        [@"DssHarness.Core\Agents\Runtime\AgentToolStdio.cs|Session.Owe#1"] = ("_unwritten", "what a reply met as it was written: kept, the serving ended, and raised as it came (Session.RunAsync)"),
        [@"DssHarness.Core\Agents\Runtime\AgentToolRuntime.Programs.cs|AgentToolRuntime.OneProgramAsync#1"] = ("ProgramRan.Refused", "where an agent's program, or the script or file its words have it run, leads: the call is refused, the place named in why, and nothing is started, for a file that cannot be followed is never run"),
        [@"DssHarness.Core\Agents\Runtime\ConfinedPaths.cs|ConfinedPaths.RefusedAsARoot#1"] = ("Unfollowed", Undecided),
        [@"DssHarness.Core\Agents\Runtime\ConfinedPaths.cs|ConfinedPaths.Confined#1"] = ("Unfollowed", Undecided),
        [@"DssHarness.Core\Codebase\CodebaseGraphServer.cs|GraphAlone.ServeAsync#1"] = ("KnownCauses.Words", "what one call of a server met, a place among it: the call's answer names it in its own words, an error the model reads, and the server, which no call ends, stands for the next"),
        [@"DssHarness.Core\Codebase\Languages\ClangPrograms.cs|ClangPrograms.BuildAt#1"] = ("toolchains.Programs", "where a file of a build's answer leads, as its programs are read: that build then says of no source which programs hold it, so every test stays, as where no build says it"),
        [@"DssHarness.Core\Codebase\Languages\ClangLent.cs|ClangLent.MadeOtherwiseAsync#1"] = ("KnownCauses.Words", "where a file a command of the main checkout's build takes in stands could not be told: each unit that reads what those commands make is left out with the words, so its file is said to be bound to nothing and asked again at the next sync"),
        [@"DssHarness.Core\Codebase\Languages\ClangRecords.cs|ClangRecords.LeadsTo#1"] = ("KnownCauses.Words", "where a name a unit read a file by leads now could not be told: the words stand in the place of the file's path in what the unit was read of, which no path equals, so it is read again and never taken as standing"),
        [@"DssHarness.Core\Codebase\Languages\ClangRecords.cs|ClangRecords.MainOf#1"] = ("KnownCauses.Words", "which file of the tree one unit compiles could not be told: kept as that unit's problem, in its own words, so its file is said to be bound to nothing and asked again at the next sync, while every other unit is read"),
        [@"DssHarness.Core\Codebase\Languages\ClangReader.cs|ClangReader.Read#1"] = ("KnownCauses.Words", "where a file one unit of C or C++ names leads could not be told: the unit's answer is why, in its own words, so its project is said to be bound to nothing, never the file taken for none of the tree's; the child reads the next"),
        [@"DssHarness.Core\Agents\SideTasks\SideTaskService.cs|SideTaskService.WorkAsync#1"] = ("KnownCauses.PartWay", RefusedByThePlace),
        [@"DssHarness.Core\Agents\SideTasks\SideTaskService.cs|SideTaskService.WorkAsync#2"] = ("EachPart.Met", "what a side-task's work raised, its way out done - the stored stream its work held let go (Working.Dispose), its graph's read let go, its launches' temporary directory taken away, its owner given back: raised as it came, or with what the way out met beside it, in one step (KnownCauses.Together), never in its place; what it answered takes what the way out met beside it (SideTaskService.Left)"),
        [@"DssHarness.Core\Agents\SideTasks\SideTaskService.cs|SideTaskService.Unbegun#1"] = ("KnownCauses.BesideFailure", "met as the record of work that never began was ended: raised beside what ended the work, never in its place, its place carried on, for the end's own answer"),
        [@"DssHarness.Core\Agents\SideTasks\SideTaskOwner.cs|SideTaskOwner.Claimed#1"] = ("throw", "what followed the owner written failed: the owner given back, what that met raised beside the failure, else the failure raised as it came"),
        [@"DssHarness.Core\Agents\SideTasks\SideTaskOwner.cs|SideTaskOwner.Claimed#2"] = ("KnownCauses.BesideFailure", "met as the owner of a claim that failed was given back: raised beside the claim's own failure, never in its place, its place carried on"),
        [@"DssHarness.Core\Agents\SideTasks\SideTaskService.cs|SideTaskService.StartAsync#1"] = ("KnownCauses.PartWay", RefusedAtTheClaim),
        [@"DssHarness.Core\Agents\SideTasks\SideTaskService.cs|SideTaskService.StartAsync#2"] = ("KnownCauses.PartWay", RefusedAtTheClaim),
        [@"DssHarness.Core\Agents\SideTasks\SideTaskService.cs|SideTaskService.AgainAsync#1"] = ("KnownCauses.PartWay", RefusedAtTheClaim),
        [@"DssHarness.Core\Agents\SideTasks\SideTaskService.cs|SideTaskService.AgainAsync#2"] = ("EachPart.Met", "what setting a side-task opened again up raised, its owner given back: raised as it came, or with what giving it back met beside it, in one step (KnownCauses.Together), never in its place"),
        [@"DssHarness.Core\Agents\SideTasks\SideTaskService.cs|SideTaskService.AgainAsync#3"] = ("KnownCauses.PartWay", RefusedByThePlace),
        [@"DssHarness.Core\Agents\SideTasks\SideTaskService.cs|SideTaskService.ListAsync#1"] = ("KnownCauses.PartWay", "a listing's refusal before it reads anything, its configuration unread: KnownCauses.PartWay answers it in its own code and words - a place 13 - carried by the one factory (PartWayOf.Outcome)"),
        [@"DssHarness.Core\Agents\SideTasks\SideTaskService.cs|SideTaskService.NewAsync#1"] = ("KnownCauses.PartWay", RefusedAtTheClaim),
        [@"DssHarness.Core\Agents\SideTasks\SideTaskService.cs|SideTaskService.ListAsync#2"] = ("Untold", OneUnread),
        [@"DssHarness.Core\Agents\SideTasks\SideTaskRecords.cs|SideTaskStore.List#1"] = ("unread", OneUnread),
        [@"DssHarness.Core\Agents\SideTasks\SideTaskService.cs|SideTaskService.ListAsync#3"] = ("KnownCauses.PartWay", "a listing's refusal: KnownCauses.PartWay answers it in its own code and words - a place 13 - carried by the one factory (PartWayOf.Outcome), the side-tasks' directory named"),
        [@"DssHarness.Core\Agents\SideTasks\SideTaskService.cs|SideTaskService.SetUpAsync#1"] = ("KnownCauses.PartWay", RefusedByThePlace),
        [@"DssHarness.Core\Agents\SideTasks\SideTaskWorking.cs|Working.OneShotAsync#1"] = ("KnownCauses.PartWay", RefusedByThePlace),
        [@"DssHarness.Core\Agents\SideTasks\SideTaskWorking.cs|Working.OneShotAsync#2"] = ("EndedBeside", "anything else a one shot's turn raised, raised as it came once its record is kept ended, what keeping its tries and its end met raised beside it (Working.EndedBeside)"),
        [@"DssHarness.Core\Agents\SideTasks\SideTaskWorking.cs|Working.EndedBeside#1"] = ("KnownCauses.Together", "a defect met as the side-task's record was kept ended while something was ending it or its keepings had met something: raised together with all of it once, never in its place"),
        [@"DssHarness.Core\Agents\SideTasks\SideTaskWorking.cs|Working.Unkept#1"] = ("return", "a record that could not be kept is answered, never raised: handed back for whoever keeps it to say beside what it is doing - a chat's line in the words of the one answer of a side-task's refusal (Working.Unwritten), a one shot's answer and the chat's ending beside their own (KnownCauses.MetOnTheWayOut) - its place carried on"),
        [@"DssHarness.Core\Agents\SideTasks\SideTaskWorking.cs|Working.ChatAsync#1"] = ("LeftRaisingAsync", "what the chat raised, raised as it came - its trace kept - once its launch is ended and its record kept, what either met raised beside it (Working.LeftRaisingAsync)"),
        [@"DssHarness.Core\Agents\SideTasks\SideTaskWorking.cs|Working.LeftAsync#1"] = ("EndedBeside", "met as the chat's launch was ended on its way out of a chat that ended in order: raised as it came - its trace kept - once the record is kept ended, what that met raised together with it (Working.EndedBeside), its place carried on"),
        [@"DssHarness.Core\Agents\SideTasks\SideTaskWorking.cs|Working.LeftRaisingAsync#1"] = ("met.Add", "met as the chat's launch was ended on its way out of a chat that raised: kept after what the chat raised and raised together with it once the record is kept ended (Working.EndedBeside), never in its place, its place carried on"),
        [@"DssHarness.Core\Agents\SideTasks\SideTaskWorking.cs|Working.ChatTurnAsync#1"] = ("KnownCauses.PartWay", SaidInTheChat),
        [@"DssHarness.Core\Agents\SideTasks\SideTaskWorking.cs|Working.EndAsync#1"] = ("KnownCauses.PartWay", SaidInTheChat),
        [@"DssHarness.Core\Application\CommandDirectory.cs|CommandDirectory.Resolve#1"] = ("KnownCauses.Meaning", "a link on the way of the directory a command acts on whose end cannot be told past a place: answered as the directory's problem in the code and words that place ends in, refused naming it (KnownCauses.Meaning), so the session stops as for any other problem with its directory, holding first what it was asked to write on every exit (CommandSession.RunAsync)"),
        [@"DssHarness.Core\Application\CommandSession.cs|CommandSession.RunAsync#1"] = ("FailAsync", SaidByMeaning),
        [@"DssHarness.Core\Application\CommandSession.cs|CommandSession.OwnEndAsync#1"] = ("Say", SaidByMeaning),
        [@"DssHarness.Core\Application\CommandSession.cs|CommandSession.RunHandedEndsAsync#1"] = ("Say", SaidByMeaning),
        [@"DssHarness.Core\Application\CommandSession.cs|CommandSession.ReportAsync#1"] = ("Say", SaidByMeaning),
        [@"DssHarness.Core\Codebase\ToolServers\ToolServer.cs|Arriving.Write#1"] = ("server.Broken", "a message of a language's tool that could not be taken: the tool is ended and it is kept as the cause of what every question of it is answered by, so whoever asks is raised it, never thrown into the runner's own reading"),
        [@"DssHarness.Core\Codebase\CodebaseGraphService.cs|Graph.Ended#1"] = ("service._output.Warn", Swept),
        [@"DssHarness.Core\Codebase\CodebaseGraphService.cs|Graph.Ended#2"] = ("service._output.Warn", OnTheWayOut),
        [@"DssHarness.Core\Execution\DirectoryClaims.cs|DirectoryClaims.Release#1"] = ("_output.Warn", OnTheWayOut),
        [@"DssHarness.Core\Execution\DirectoryClaims.cs|DirectoryClaims.ReleaseAbandonedBeside#1"] = ("_output.Warn", Swept),
        [@"DssHarness.Core\Execution\DirectoryClaims.cs|DirectoryClaims.ReleaseIfAbandoned#1"] = ("_output.Warn", Swept),
        [@"DssHarness.Core\Execution\DirectoryClaims.cs|DirectoryClaims.StoodBeside#1"] = ("_output.Warn", TakenByNoForce),
        [@"DssHarness.Core\Execution\HeavyCommands.cs|UnansweredSlots.FreeSlotOf#1"] = ("new CommandsRun", "a set-up's down command whose reading met a place, past its leg's point of no return: heavy by its program's name, the cautious side, its slot asked saying where the place is (CommandsRun.Why) - never raised, which would leave up what the command was to bring down; the place decided only whether it holds a slot"),
        [@"DssHarness.Core\Execution\InputFingerprint.cs|InputWatch.Hidden#1"] = ("Keep", "kept by the watch (InputWatch.Untold), and raised where what it saw is compared"),
        [@"DssHarness.Core\Execution\InputFingerprint.cs|InputWatch.StandsAsFound#1"] = ("Keep", "kept by the watch (InputWatch.Untold), and raised where what it saw is compared"),
        [@"DssHarness.Core\Execution\InputFingerprint.cs|InputWatch.AsFound#1"] = ("Keep", "kept by the watch (InputWatch.Untold), and raised where what it saw is compared"),
        [@"DssHarness.Core\Execution\LegExecutor.cs|LegExecutor.RunOneAsync#1"] = ("KnownCauses.RefusalBegun", RefusalBegun),
        [@"DssHarness.Core\Runs\BuildDirectoryRemoval.cs|BuildDirectoryRemoval.Remove#1"] = ("ExceptionDispatchInfo.Capture", RemovalMet),
        [@"DssHarness.Core\Runs\CleanService.cs|CleanService.CleanAsync#1"] = ("ended.WithRefusalMet", CleanEnded),
        [@"DssHarness.Core\Runs\CleanService.cs|CleanService.CleanHere#1"] = ("ended.WithRefusalMet", CleanEnded),
        [@"DssHarness.Core\Sync\LocalSyncTransport.cs|LocalSyncTransport.TakenForOneUnheldAsync#1"] = ("KnownCauses.BesideFailure", "met as which names a copy's file system takes for one was looked at: raised as it came where the look left nothing, else beside what it left there, its place carried on"),
        [@"DssHarness.Core\Sync\LocalSyncTransport.cs|LocalSyncTransport.RemoveInAsync#1"] = ("EndedPartWay", WorkersEndedPartWay),
        [@"DssHarness.Core\Sync\LocalSyncTransport.cs|LocalSyncTransport.RemoveHostCopiesInTree#1"] = ("unwalked", "met by the walk of a tree whose removal is held off already: nothing is removed whatever it would have found, so it is said in its own words beside what holds the tree (LocalSyncTransport.PlaceHeldBy), which ends the removal"),
        [@"DssHarness.Core\Sync\LocalSyncTransport.cs|LocalSyncTransport.RemoveHostCopiesInTree#2"] = ("EndedPartWay", WorkersEndedPartWay),
        [@"DssHarness.Core\Execution\RunLock.cs|RunLock.AskingOf#1"] = ("untold", "met telling what one of several locks asked reads - a tree asked whose way cannot be walked, a record of holds that cannot be named: kept as that lock's own, before any file is read, and answered in its place, every other lock asked still answered (RunLock.HoldersOf, RunLock.HeldOf); a question of one lock alone raises it as it came"),
        [@"DssHarness.Core\Execution\RunLock.cs|RunLock.InOrder#1"] = ("unplaced", "met naming this machine's record of holds, which is opened before any other: kept as why none of the records asked together is opened, as which goes first cannot be told, each lock reading one answered with it (RunLock.ReadEach) and a take of them raising it as it came"),
        [@"DssHarness.Core\Execution\RunLock.cs|RunLock.InOrder#2"] = ("unplaced", "met telling the place a file's mutex is named by, which the files of one kind are opened in the order of: kept as why that file is not opened, each lock reading it answered with it (RunLock.ReadEach) and a take of it raising it as it came"),
        [@"DssHarness.Core\Execution\RunLock.cs|RunLock.HoldersOf#1"] = ("new LockHolders", "met weighing what one of several locks holds: kept as what kept who holds from being told in that lock alone, its code, words and place carried for the asker to answer (HeldFailure.Of), every other lock asked with it still answered"),
        [@"DssHarness.Core\Execution\RunLock.cs|RunLock.HeldOf#1"] = ("new LockHeldBy", "met weighing what one of several locks holds against one request: kept as what kept it from being told of that request alone, its code, words and place carried, which its asker answers of one copy or raises as it came (LockHeldBy.SaidOrRaised)"),
        [@"DssHarness.Core\Execution\RunLock.cs|RunLock.ReadEach#1"] = ("read.Unread", "met opening one of several files read together, never what was raised inside its window: kept as why every lock reading that file is untold, and answered in each one's place (RunLock.HoldersOf, RunLock.HeldOf), the other files still read"),
        [@"DssHarness.Core\Execution\RunLock.cs|RunLock.AskHolder#1"] = ("new HolderAsked", "met asking the lock alone which run holds a request, beside a lock file that does not read: kept as what kept who holds from being told, its code, words and place carried for the asker to answer - a take on a full disk (RunLock.TakenOrAskedAsync), a worktree's deletion (WorktreeService.HolderOf) - never raised in its place"),
        [@"DssHarness.Core\Execution\RunLock.cs|RunLock.Placing#1"] = ("KnownCauses.InOtherWords", "met walking to the place of a tree whose hold is kept in the record of the system its files lie on: refused in the place's own words, the place carried, saying the hold is unchanged"),
        [@"DssHarness.Core\Worktrees\WorktreeService.cs|WorktreeService.TakenAsync#1"] = ("KnownCauses.Refusal", "met as a forced deletion asked which run holds the worktree: said as why that could not be told, the place named in its refusal, and the deletion goes on all the same, as --force asks (WorktreeService.TakenAsync); not forced, it is let through"),
        [@"DssHarness.Core\Hosts\HostRunRecorder.cs|HostRunRecorder.RecordedBeside#1"] = ("KnownCauses.BesideFailure", "a place, or a defect, met as what ended a keeper was recorded - its defect, the exit code it ended in before it took its run up, a stop whose record failed: raised beside that end, never in its place, so the keeper ends as that end reads beside what was met, the place carried with it and neither lost behind the other (HostAgentService.KeepAsync, HostKeeperStart.RunAsync, HostRunRecorder.Abandon)"),
        [@"DssHarness.Core\Hosts\HostAgentService.cs|HostAgentService.ServeRunAsync#1"] = ("KnownCauses.Meaning", "the copy a request is to run in, its place untold: the request refused in the code and words the place ends in, its completion line carrying the code, so the machine that asked reads the place and never a host that fell silent"),
        [@"DssHarness.Core\Worktrees\WorktreeService.cs|WorktreeService.ListAsync#1"] = ("KnownCauses.Meaning", OneOfTheListing),
        [@"DssHarness.Core\Orchestration\OrchestratorService.cs|OrchestratorService.ListAsync#1"] = ("ListedUnread.Of", OneUnread),
        [@"DssHarness.Core\Orchestration\OrchestratorService.cs|OrchestratorService.ListAsync#2"] = ("ListedUnread.Of", OneUnread),
        [@"DssHarness.Core\Orchestration\Flow\FlowSessions.cs|FlowSessions.Unfinished#1"] = ("KnownCauses.InOtherWords", "another run that may hold work in the tree and cannot be read: the start refused in the place's refusal, 13, the place carried on, naming that run and the ways on"),
        [@"DssHarness.Core\Orchestration\Flow\Runners\OrientRunner.cs|OrientRunner.EarlierSizes#1"] = ("KnownCauses.Words", "an earlier run whose records cannot be read: said in orient's answer in that run's own line, naming the place, what the other runs built said"),
        [@"DssHarness.Core\Orchestration\Flow\Runners\OrientRunner.cs|OrientRunner.OpenAgents#1"] = ("KnownCauses.Words", "another run's agents that cannot be read: said in orient's answer in that run's own entry, naming the place, every other run's agents said"),
        [@"DssHarness.Core\Orchestration\OrchestratorService.cs|OrchestratorService.InventoryAsync#1"] = ("KnownCauses.Meaning", OneOfTheListing),
        [@"DssHarness.Core\Worktrees\WorktreeService.cs|WorktreeService.RemoveCopiesAsync#1"] = ("UntoldPlace.Of", WorkersEnded),
        [@"DssHarness.Core\Worktrees\WorktreeService.cs|WorktreeService.RemoveCopiesAsync#2"] = ("WorkersGone.PastSeeing", "met measuring one family of the copies kept in a worktree: a line that says so and carries the place, where the measure ends naming it (WorkersGone.Ends) as the removal, which raises it, ends - which a dry run ends 13 over, delete-worktree's own check raises again (WorktreeService.Raising), and a deletion that ended already says after what ended it"),
        [@"DssHarness.Core\Runs\CleanService.cs|CleanService.RemoveKept#1"] = ("ExceptionDispatchInfo.Capture", CleanKept),
        [@"DssHarness.Core\Execution\PhaseRunner.cs|LineCallback.Hand#1"] = ("_failed", KeptAsItCame),
        [@"DssHarness.Core\FileSystem\TemporaryBeside.cs|TemporaryBeside.TakeBackMade#1"] = ("KnownCauses.BesideFailure", "met as a file made for a write that ended was taken back, and no file failure: raised beside what ended the write, never in its place, its place carried on"),
        [@"DssHarness.Core\Execution\RoomFloorWatch.cs|RoomFloorWatch.Read#1"] = ("_untold", "a reading in the background: kept, and raised at the build's next question of its room"),
        [@"DssHarness.Core\Execution\RoomFloorWatch.cs|RoomFloorWatch.UnderAsync#1"] = ("untoldAfter", "kept while the room is made, and raised as it came once the making has ended"),
        [@"DssHarness.Core\FileSystem\LockWait.cs|LockWait.Wait#1"] = ("_taken.TrySetException", HandedToTheWaiter),
        [@"DssHarness.Core\FileSystem\PathContainment.cs|PathContainment.PlaceOrSpelling#1"] = ("new PathPlace", "a place the walk could not see past, kept in the path's place told as spelt with why: a build directory's tree raises it as it came (PathContainment.LeadToOnePlaceOrAsWritten), and a host copy's tree is keyed as spelt and looked at next, whose look says why it cannot be told (HostCopyRecord.KeyOf)"),
        [@"DssHarness.Core\FileSystem\LookedFiles.cs|LookedFiles.MayBeADirectory#1"] = ("MayHoldOne", "a look that only weighs what work a command may do, never one that lists, reads or moves the place: what it could not look at, or a place on the way to where a link leads that it could not see past, taken for a directory that may be there, toward more work, by its one receiver (LookedFiles.MayHoldOne) - as npm's walk asks the projects above that may be its root by their whole ways (NpmRoots.Reading)"),
        [@"DssHarness.Core\Git\GitLocalPlace.cs|GitLocalPlace.Placed#1"] = ("Unplaced", GitUnplaced),
        [@"DssHarness.Core\Git\GitLocalPlace.cs|GitLocalPlace.Placed#2"] = ("Unplaced", GitUnplaced),
        [@"DssHarness.Core\Hosts\TreeMachines.cs|TreeMachines.ByItsLetter#1"] = ("ByWhatLettersStandFor", "a tree of the record of hosts' copies whose drive letter's place is untold: keyed as it is spelt, so two spellings of one checkout stay two trees there, which refuses a copy and never takes another's - whoever works on the tree is refused naming the place by the rule a hold of it is spelt by (TreeMachines.PlaceOf)"),
        [@"DssHarness.Core\Hosts\TreeMachines.cs|TreeMachines.ByWhatLettersStandFor#1"] = ("walked", "the way to a place a drive letter stands for, untold: raised as it came, unless what cannot be walked is the way to the letter's own place, which the letter opens whatever this user may see above it, and which the letter itself tells"),
        [@"DssHarness.Core\Hosts\TreeMachines.cs|TreeMachines.ByWhatLettersStandFor#2"] = ("walked", "asks whether the way to a letter's own place can be walked, once a place below it was untold: the answer, never an end - what the walk below met is raised as it came where it can"),
        [@"DssHarness.Core\Hosts\HoldAwakeRegistry.cs|HoldAwakeRegistry.LeaveHoldsAsync#1"] = ("holds", "more than one hold failed: every failure is raised together, none hidden"),
        [@"DssHarness.Core\Hosts\HostAgentConnection.cs|HostAgentAsk.Give#1"] = ("ExceptionDispatchInfo.Capture", "what a reader of a host's answer raised: kept until the request has ended, then raised as it came (RaiseFailure), never in the midst of the lines, whose reader a connection's other requests share"),
        [@"DssHarness.Core\Hosts\HostAgentLastResort.cs|HostAgentLastResort.EndStartedAsync#1"] = ("new LastResortOutcome", "the host agent's last resort on its way out: nothing listed is nothing ended, said, and the agent ends all the same"),
        [@"DssHarness.Core\Hosts\HostAgentService.cs|HostAgentService.WatchHeldAsync#1"] = ("gone.BecauseAsync", "a watch of a held run's input: input that can no longer be read has ended, said, as any end of it is"),
        [@"DssHarness.Core\Hosts\HostAgentService.cs|HostAgentService.Carried#1"] = ("UntoldPlace.Of", "carried in the host's answer about its room to the machine that asked, which raises it (UntoldPlace)"),
        [@"DssHarness.Core\Hosts\HostAgentService.cs|HostAgentService.WatchInputAsync#1"] = ("why", "a watch of a request's input: input that can no longer be read has ended, said, as any end of it is"),
        [@"DssHarness.Core\Hosts\HostAgentService.cs|Gone.BecauseAsync#1"] = ("_unrecorded", "a held run's abandonment its record could not be made of - a failure, a place, the failure with a place its defect's record met beside it, or a defect met making it, each read by the one reader of an end: the run stopped all the same, and what was raised kept and raised as it came once the request ends, a defect as the defect it is (HostRunRecorder.Abandon)"),
        [@"DssHarness.Core\Hosts\HostKeeperStart.cs|HostKeeperStart.RunAsync#1"] = ("Ended", "what ended the keeper process's work, recorded already where it ended it before it took its run up: said as the keeper's failure line on its own standard error and ended in the code the one reader of an end gives it, a place carried read as that reader reads it (HostKeeperStart.Ended), never the command line's own handler's 1"),
        [@"DssHarness.Core\Hosts\WslDiskImages.cs|WindowsMountReach.FinalAt#1"] = ("WindowsTold.Not", HiddenUntold),
        [@"DssHarness.Core\Hosts\HostOutages.cs|HostOutages.StageAsync#1"] = ("UnreportedIn", "its filter takes a host lost alone (UnreportedIn), never an untold place"),
        [@"DssHarness.Core\Mutations\MutationLegRunner.cs|Sweep.JudgingAsync#1"] = ("new Judging", "the keys' reading failed: the worker that read them raises that failure; the arm's line says it has no key"),
        [@"DssHarness.Core\Mutations\MutationLegRunner.cs|Sweep.GuardedAsync#1"] = ("_escaped", "kept for the leg's line, and raised as it came once every worker has stopped"),
        [@"DssHarness.Core\Mutations\MutationLegRunner.cs|Sweep.ObserveAsync#1"] = ("KnownCauses.RefusalBegun", ArmsRefusalBegun),
        [@"DssHarness.Core\Orchestration\AgentFold.cs|AgentFold.MergeRefreshAsync#1"] = ("return", "what stopped a refresh's merges part way, handed back beside how many it merged, which its caller records and ends through KnownCauses.PartWay (AgentService.RefreshAsync)"),
        [@"DssHarness.Core\Orchestration\AgentFold.cs|AgentFold.HandAsync#1"] = ("return", "what stopped a hand-over part way, handed back beside how many it handed, which its caller records and ends through KnownCauses.PartWay (create-agent, seed-agent, refresh-agent)"),
        [@"DssHarness.Core\Orchestration\AgentFold.cs|AgentFold.ApplyAsync#1"] = ("new FoldApplied", "what stopped a fold part way, kept beside what it wrote, which records it and ends through KnownCauses.PartWay (AgentService.WriteAsync)"),
        [@"DssHarness.Core\Orchestration\AgentService.cs|AgentService.FinishMakingAsync#1"] = ("KnownCauses.PartWay", PartWay),
        [@"DssHarness.Core\Orchestration\OrchestratorService.cs|OrchestratorService.DeleteAsync#1"] = ("met", "met once the orchestrator is deleted whole, tidying what it leaves: kept as the first place, after a copy's taking away stopped at one, and said beside the deletion through KnownCauses.AfterWhole, its lines and facts kept, ending 13"),
        [@"DssHarness.Core\Orchestration\OrchestratorService.cs|OrchestratorService.RemoveLeft#1"] = ("KnownCauses.PartWay", "what stopped the removal of a folder a deletion left empty: ended part way through KnownCauses.PartWay, the place carried on, with the line that removes it when run again"),
        [@"DssHarness.Core\Orchestration\OrchestratorService.cs|OrchestratorService.Removed#1"] = ("KnownCauses.PartWay", "what kept the mark of a deletion begun from being put down, before anything of the run went: ended part way through KnownCauses.PartWay, the place carried on, the record kept, with the line that finishes the deletion when run again"),
        [@"DssHarness.Core\Orchestration\OrchestratorService.cs|OrchestratorService.Removed#2"] = ("KnownCauses.PartWay", "what the removal of one reading agent's tree raised once the mark was down: that tree's stop, ended part way through KnownCauses.PartWay, the place carried on the deletion's answer, every other tree still asked"),
        [@"DssHarness.Core\Orchestration\OrchestratorService.cs|OrchestratorService.Remove#1"] = ("return", "what stopped the removal part way, which the deletion ends through KnownCauses.PartWay with the line that finishes it"),
        [@"DssHarness.Core\Orchestration\AgentService.cs|AgentService.DeleteUnrecorded#1"] = ("KnownCauses.PartWay", "what stopped the removal of an agent's folder that holds no record: ended part way through KnownCauses.PartWay, the place carried on by the one factory (PartWayOf.Outcome), with the line that finishes it when run again"),
        [@"DssHarness.Core\Orchestration\AgentService.cs|AgentService.DeleteReadingAsync#1"] = ("KnownCauses.PartWay", "met writing that a reading agent is deleted, its tree gone by then: ended through KnownCauses.PartWay, 13 naming the place, carried on its answer by the one factory (PartWayOf.Outcome), beside what the removal took"),
        [@"DssHarness.Core\Orchestration\AgentService.cs|AgentService.DeleteReadingAsync#2"] = ("KnownCauses.PartWay", "what the removal of a reading agent's tree raised before anything of its deletion was written: ended through KnownCauses.PartWay, 13 naming the place, carried on its answer by the one factory (PartWayOf.Outcome), beside who holds the tree's copies"),
        [@"DssHarness.Core\Worktrees\WorktreeService.cs|WorktreeService.RemoveRepositoryAsync#1"] = ("KnownCauses.PartWay", PartWay),
        [@"DssHarness.Core\Worktrees\WorktreeService.cs|WorktreeService.RemoveCheckedAsync#1"] = ("KnownCauses.PartWay", PartWay),
        [@"DssHarness.Core\Worktrees\WorktreeService.cs|WorktreeService.MovedCopyAsync#1"] = ("KnownCauses.PartWay", PartWay),
        [@"DssHarness.Core\Worktrees\WorktreeService.cs|WorktreeService.RemoveOwnCopyAsync#1"] = ("KnownCauses.PartWay", PartWay),
        [@"DssHarness.Core\Worktrees\WorktreeService.cs|WorktreeService.RemoveForcedAsync#1"] = ("KnownCauses.PartWay", PartWay),
        [@"DssHarness.Core\Worktrees\WorktreeService.cs|WorktreeService.UnlinkedAt#1"] = ("KnownCauses.PartWay", PartWay),
        [@"DssHarness.Core\Orchestration\AgentService.cs|AgentService.SeedLiveAsync#1"] = ("KnownCauses.PartWay", PartWay),
        [@"DssHarness.Core\Orchestration\AgentService.cs|AgentService.CreateAsync#1"] = ("KnownCauses.PartWay", "met before create-agent wrote anything: answered as the verb's own refusal through KnownCauses.PartWay, 13 naming the place, carried on (AgentService.NotHandedOver)"),
        [@"DssHarness.Core\Orchestration\AgentService.cs|AgentService.CreateAsync#2"] = ("KnownCauses.PartWay", "met before create-agent wrote anything: answered as the verb's own refusal through KnownCauses.PartWay, 13 naming the place, carried on (AgentService.NotHandedOver)"),
        [@"DssHarness.Core\Orchestration\AgentService.cs|AgentService.CreateAsync#3"] = ("KnownCauses.PartWay", "met before create-agent wrote anything: answered as the verb's own refusal through KnownCauses.PartWay, 13 naming the place, carried on (AgentService.NotHandedOver)"),
        [@"DssHarness.Core\Orchestration\AgentService.cs|AgentService.CreateAsync#4"] = ("KnownCauses.PartWay", PartWay),
        [@"DssHarness.Core\Orchestration\AgentService.cs|AgentService.ReadyTreeAsync#1"] = ("KnownCauses.PartWay", PartWay),
        [@"DssHarness.Core\Orchestration\AgentService.cs|AgentService.CreateAsync#5"] = ("KnownCauses.PartWay", "met before create-agent wrote anything: answered as the verb's own refusal through KnownCauses.PartWay, 13 naming the place, carried on (AgentService.NotHandedOver)"),
        [@"DssHarness.Core\Orchestration\AgentService.cs|AgentService.HandedToAsync#1"] = ("KnownCauses.PartWay", "met before seed-agent or refresh-agent wrote anything: answered as the verb's own refusal through KnownCauses.PartWay, 13 naming the place, carried on (AgentService.NotHandedOver)"),
        [@"DssHarness.Core\Orchestration\AgentService.cs|AgentService.SeedAsync#1"] = ("KnownCauses.PartWay", "met before seed-agent wrote anything: answered as the verb's own refusal through KnownCauses.PartWay, 13 naming the place, carried on (AgentService.NotHandedOver)"),
        [@"DssHarness.Core\Orchestration\AgentService.cs|AgentService.RefreshAskedAsync#1"] = ("KnownCauses.PartWay", "met before refresh-agent wrote anything: answered as the verb's own refusal through KnownCauses.PartWay, 13 naming the place, carried on (AgentService.NotHandedOver)"),
        [@"DssHarness.Core\Orchestration\AgentService.cs|AgentService.RefreshLiveAsync#1"] = ("KnownCauses.PartWay", PartWay),
        [@"DssHarness.Core\Orchestration\AgentService.cs|AgentService.RebaseLiveAsync#1"] = ("stoppedAt", PartWay + "; the first keeps what stopped git's write while what the move removed is recorded, and raises it as it came to the second"),
        [@"DssHarness.Core\Orchestration\AgentService.cs|AgentService.RebaseLiveAsync#2"] = ("KnownCauses.PartWay", PartWay + "; the first keeps what stopped git's write while what the move removed is recorded, and raises it as it came to the second"),
        [@"DssHarness.Core\Orchestration\AgentService.cs|AgentService.CloseAsync#1"] = ("KnownCauses.PartWay", PartWay),
        [@"DssHarness.Core\Orchestration\AgentService.cs|AgentService.AfterClosingAsync#1"] = ("KnownCauses.PartWay", PartWay),
        [@"DssHarness.Core\Orchestration\AgentService.cs|AgentService.FinishAsync#1"] = ("KnownCauses.PartWay", PartWay),
        [@"DssHarness.Core\Orchestration\AgentService.cs|AgentService.AbandonGoneAsync#1"] = ("KnownCauses.PartWay", PartWay),
        [@"DssHarness.Core\Orchestration\AgentService.cs|AgentService.WriteRecordedAsync#1"] = ("intent", "a failure writing the step's record while what ended the step is raised as it came"),
        [@"DssHarness.Core\Orchestration\AgentService.cs|AgentService.WriteAsync#1"] = ("KnownCauses.PartWay", PartWay),
        [@"DssHarness.Core\Orchestration\AgentService.cs|AgentService.WriteAsync#2"] = ("KnownCauses.PartWay", PartWay),
        [@"DssHarness.Core\Worktrees\WorktreeInspector.cs|WorktreeInspector.ReadRecordsAsync#1"] = ("records.Untold", "git's record of a worktree that cannot be read or followed, kept as that while the rest are read: raised as it came for a path no record names that it could be the record of (GitWorktreeRecords.Of), and another's fault for any other"),
        [@"DssHarness.Core\Orchestration\AgentService.cs|AgentService.WriteAsync#3"] = ("KnownCauses.PartWay", PartWay),
        [@"DssHarness.Core\Orchestration\Flow\FlowCoordinator.cs|FlowCoordinator.HandoffTurnAsync#1"] = ("work", "the runner's own failure is its answer's to say, raised as it came where that answer is read"),
        [@"DssHarness.Core\Orchestration\Flow\FlowCoordinator.cs|FlowCoordinator.EndedWithinTheDrainAsync#1"] = ("work", "asks only whether the step ended: its failure is raised as it came where the step is read"),
        [@"DssHarness.Core\Orchestration\Flow\FlowCoordinator.cs|FlowCoordinator.Start#1"] = ("FlowStepResult.Raised", "what the step's runner raised ends the step, a place among it refused, 13 naming it, as every untold path ends a command (FlowStepResult.Raised)"),
        [@"DssHarness.Core\Orchestration\Flow\FlowCoordinator.cs|FlowCoordinator.RunAsync#1"] = ("KnownCauses.Together", "what ended the session other than in order, raised together in one step with the place its way out met - a read-only agent's deletion's, in the words of the refusal that carried it, or an advice's its end took - and with every failure its way out raised - a deletion's past its deleter's log (FlowCoordinator.DeleteReadOnlyAsync), an advisor's asking's its end took (FlowCoordinator.EndAdviceAsync) - none hiding another; as it came where nothing was met"),
        [@"DssHarness.Core\Orchestration\Flow\FlowCoordinator.cs|FlowCoordinator.SessionAsync#1"] = ("KnownCauses.BesideFailure", "a write of the session's end that fails while the stop its token made or the end a place or any other failure but a defect the loop met made is ending it, raised beside that end, kept whole - its code, its words and the first place it carries - neither hiding the other"),
        [@"DssHarness.Core\Orchestration\Flow\FlowCoordinator.cs|FlowCoordinator.TakeAdviceAsync#1"] = ("KnownCauses.Beside", "a later asking's taking that fails, raised beside the place an earlier asking carried, neither hiding the other"),
        [@"DssHarness.Core\Orchestration\Flow\FlowEarlierIssues.cs|FlowEarlierIssues.Of#1"] = ("new FlowEarlierIssue", "another run's list of the issues it met, read for what was decided there: said unread in that run's place among the others, so a triage reads that it is not known (FlowEarlierIssue.Said), and an answer that names an issue of it is refused; nothing of this run stands on it"),
        [@"DssHarness.Core\Orchestration\Flow\FlowService.cs|FlowService.MaskOf#1"] = ("return", "the place the read of the key slot met as the mask was built, handed back beside why there is none: raised as it came by a session, its masks said unbuilt first (FlowService.BeginMasks); a command that leaves output logs says it in what they leave out (FlowService.MaskTheLogs), and one that keeps a person's words says they stand as typed, naming the place (FlowService.SayUnmasked) - neither refused for a slot it only masks by"),
        [@"DssHarness.Core\Orchestration\Flow\FlowService.cs|FlowService.Guarded#1"] = ("return", "a read of what was asked of the engine between its drives, stopped by the place or a refusal carrying one (KnownCauses.Meaning), which reads nothing more: what it took kept counted and the inbox it stopped in named among the records (InboxCount.Stopped), the place handed back - raised by the session's start, ending it where it stands, and said beside the session's end by its last poll through KnownCauses.AfterTheEnd, its report and answer kept"),
        [@"DssHarness.Core\Orchestration\Flow\FlowService.cs|FlowService.SafeRead#1"] = ("PlaceMet.With", "a record read for an answer that must not fail for it: the place its read met kept with what was met before it, the first met said after the answer, which stands, through KnownCauses.AfterTheEnd - the session's end, or the command's own (FlowService.Ended) - and the answer still saying what it can, a failure no place made given back in its words for the answer that says a record there that does not read (FlowService.EngineLeft)"),
        [@"DssHarness.Core\Orchestration\Flow\FlowService.cs|FlowService.ReadKept#1"] = ("PlaceMet.With", "the run's owner, or whether the run went, read for an answer a command gives (FlowService.Look): the place its read met kept with what was met before it, the answer's fate unread for it, which the command answers by (FlowService.UnreadHanded) - the answer staying in the inbox, the place said after it"),
        [@"DssHarness.Core\Orchestration\Flow\FlowService.cs|FlowService.WaitOnHandedAsync#1"] = ("PlaceMet.With", "the wait on the engine an answer was handed to, whose look at the run's owner met a place: kept, the wait ended, and the command answering by it (FlowService.UnreadHanded) - the answer staying in the inbox, the place said after it"),
        [@"DssHarness.Core\Orchestration\Flow\FlowService.cs|FlowService.DeleteReadingAgentAsync#1"] = ("KnownCauses.InOtherWords", "the engine's failed deletion of a read-only agent whose line the agent's log met a place writing: raised in the deletion's words and the log's, the place carried on, for the engine to say beside the session's end (FlowCoordinator.DeleteReadOnlyAsync); a failure that is no place warned"),
        [@"DssHarness.Core\Orchestration\Flow\FlowService.cs|FlowService.DeleteReadOnlyAgentsAsync#1"] = ("left.Add", "a place the deletion of a read-only agent met once the run's records said it is done, or a refusal carrying one: the agent named among what the end leaves for a person, in the place's words, and the run's end, whose work is whole, as it was"),
        [@"DssHarness.Core\Orchestration\Flow\FlowStepWorks.cs|FlowStepWorks.Reads#1"] = ("unread", "the look at how long steps worked in earlier runs, which orders a run and decides nothing else: kept as why it was not read, said in a warning, and the workflow's own order holds, for no run starts or ends otherwise for it"),
        [@"DssHarness.Core\Orchestration\Flow\FlowStepWorks.cs|FlowStepWorks.Record#1"] = ("Unkept", "how long a run's steps worked could not be kept as it ended: said in a warning, for no end of a run is another for it"),
        [@"DssHarness.Core\Orchestration\Flow\FlowService.cs|FlowService.WriteReport#1"] = ("return", "the report of a session that ended in order, the last step of its way out: what it met handed back - a place, bare or carried by a refusal, kept as every place met on the way out is (FlowService.PlaceMet) and said after the session's end in its words and the code KnownCauses.AfterTheEnd gives it - 13 where the session ended done or the place ended it, its own otherwise - a failure no place made said after the end as every keeping on the way out is (KnownCauses.MetOnTheWayOut) - the report left unwritten"),
        [@"DssHarness.Core\Orchestration\Flow\FlowService.cs|FlowService.Empty#1"] = ("return", "the inbox's emptying of what the session settled: the place, or a refusal carrying one (KnownCauses.Meaning), handed back beside why, carried with every place met at the session's end (FlowService.PlaceMet) and said beside what the session ends with through KnownCauses.AfterTheEnd, its report and answer kept"),
        [@"DssHarness.Core\Orchestration\Flow\FlowService.cs|FlowService.SessionHeldAsync#1"] = ("PlaceMet.With", "an end of the session that is no defect, read by the one reader of what was raised, by itself or together with more (KnownCauses.MeaningAmong): the place it carries joining the places met, every one kept in the order met and said by every exit (FlowService.PlaceMet), what was handed over said, and the end answered in its code and words, which name its own place, every other place met said after them"),
        [@"DssHarness.Core\Orchestration\Flow\FlowService.cs|FlowService.SessionHeldAsync#2"] = ("KnownCauses.BesideFailure", "whatever kept the run's log from taking the line of a session a defect ended: raised beside the defect and any place met before, a place, a refusal carrying one or a defect as it came, and a failure no place made (KnownCauses.Unplaced) in words that name the log and the line it kept out, neither hiding the other"),
        [@"DssHarness.Core\Orchestration\AgentPlace.cs|AgentPlace.ThroughALink#1"] = ("KnownCauses.InOtherWords", "a place the end of a link at an agent's place cannot be told past: said in the refusal of the link, 13, which names the place and carries it (AgentPlace.ThroughALink) - a reader that opens what is kept there raises it, and one that only names it says it as behind the link and goes on"),
        [@"DssHarness.Core\Orchestration\Flow\FlowOutputLogs.cs|FlowOutputLogs.LocateAsync#1"] = ("return", "what kept the repository from being located, a place among it, handed back: the check of --output-logs refuses on it in its words, its place carried on (KnownCauses.InOtherWords), and the zip written at the end says it where it says why no mask stands for it, in the words its one reader gives (KnownCauses.Meaning), written whatever the end met"),
        [@"DssHarness.Core\Orchestration\Flow\WorkflowCache.cs|WorkflowCache.Prune#1"] = ("new WorkflowCachePruning", "what stopped a pruning once it had removed or met anything - a refusal, a listing or a record the disk would not give, a place on the cache's way: kept as what stopped it (WorkflowCachePruning.Stopped), said beside what it removed, could not and did not read, and ended in its own code through the one reader of a stop (KnownCauses.CodeOfWhatStopped), a place refused naming it"),
        [@"DssHarness.Core\Orchestration\Flow\FlowResume.cs|FlowRunLeaving.HoldAsync#1"] = ("Beside", "what left a command holding the run past every answer of its own - a session's (FlowService.SessionHeldAsync), the answer command's from its claim on (FlowService.AnswerAsync): a refusal before any answer, a cancellation that ended it where it stood, a defect - the run let go as it leaves, where no exit let it go first: what the letting go met and no exit said (FlowRunLeaving.Beside) raised beside it, neither hiding the other; as it came where nothing was"),
        [@"DssHarness.Core\Orchestration\Flow\FlowResume.cs|FlowRunLeaving.Go#1"] = ("new FlowRunLet", "whatever letting the run go raised - a defect, a failure no place made, a place, memory that ran out: kept whole as what the letting go met, for the exit to raise beside what it ends with or say after its answer, the place carried on (KnownCauses.MetOnTheWayOut)"),
        [@"DssHarness.Core\Orchestration\Flow\FlowResume.cs|FlowRunLeaving.Answer#1"] = ("With", "what making an answer in order raised in its place - a defect the run's log met taking its line, the letting go's own defect raised once that line is written: raised with the place the command met before its answer and what the letting go met beside it (FlowRunLeaving.With), neither hiding the other; as it came where nothing was"),
        [@"DssHarness.Core\Orchestration\Flow\FlowSessions.cs|FlowSessions.ClaimAsync#1"] = ("KnownCauses.Refusal", "a place the walk could not see past that a claim of a run met: refused in the refusal of the place, which carries it on (KnownCauses.Refusal), for each command that claims a run to answer as it answers any refusal of its claim - its line in the run's log, an answer it handed over said to stay in the inbox (FlowService.AnswerAsync)"),
        [@"DssHarness.Core\Orchestration\Flow\FlowSessions.cs|FlowSessions.GoesOn#1"] = ("unread", "asks whether a run a build on a host was used by may still be taken up: the answer, never an end - a run that cannot be told keeps the build, and is raised where that run itself is read"),
        [@"DssHarness.Core\Orchestration\Flow\FlowSessions.cs|FlowSessions.CreateAsync#1"] = ("KnownCauses.InOtherWords", "a place the walk could not see past, or a refusal carrying one, that kept a run's places, a file input's copy or one of its first records from being made: what the start made taken back as for any failure there, and the start refused in the place's own words, the place carried on"),
        [@"DssHarness.Core\Orchestration\Flow\FlowSessions.cs|FlowSessions.Emptied#1"] = ("KnownCauses.Words", "the look at whether what a failed take-back left stands empty, met a failure or a place: said in its own words in the clause of what is left, beside what ended the start, which it is refused by - never dropped"),
        [@"DssHarness.Core\Orchestration\Flow\FlowSessions.cs|FlowSessions.Left#1"] = ("KnownCauses.Words", "the take-back of a start that was refused or stopped, met a place removing what it had made: what is left and why said beside what ended the start, which it is refused by - never in its place"),
        [@"DssHarness.Core\Orchestration\Flow\FlowResume.cs|FlowRunOwner.OwnerLetGo#1"] = ("return", "the owner of a run let go: a place met looking at it or removing it handed back, the owner left as it stands - every claim of the run refused in the place's words while the place keeps it unread - for the caller to say after its answer (FlowRunLeaving.Answer) or raise beside what leaves (FlowRunLeaving.Beside)"),
        [@"DssHarness.Core\Orchestration\Flow\FlowResume.cs|FlowRunOwner.AskedAgain#1"] = ("KnownCauses.BesideFailure", "a request handed to the session, asked in stop.json again as the run is let go over a state that is gone, which that file could not take: handed back lost, and what kept it - a place, a defect - as what was met after the owner, for the caller to say after its answer (FlowRunLeaving.Answer) or raise beside what leaves (FlowRunLeaving.Beside)"),
        [@"DssHarness.Core\Orchestration\Flow\FlowResume.cs|FlowRunOwner.Release#1"] = ("KnownCauses.BesideFailure", "the repository's one section, which letting a run go could not enter: the owner let go outside it, and the place met entering it handed back, apart from what kept the owner, for the caller to say after its answer (FlowRunLeaving.Answer) or raise beside what leaves (FlowRunLeaving.Beside)"),
        [@"DssHarness.Core\Orchestration\Flow\FlowResume.cs|FlowRunOwner.LetGo#1"] = ("KnownCauses.BesideFailure", "the mark of an engine's start taken back, or the state read, as the run is let go: a place met there handed back, the mark kept, apart from what kept the owner, for the caller to say after its answer (FlowRunLeaving.Answer) or raise beside what leaves (FlowRunLeaving.Beside)"),
        [@"DssHarness.Core\Orchestration\Flow\FlowResume.cs|FlowRunOwner.Claim#1"] = ("KnownCauses.BesideFailure", "the owner's write of a claim that marked the state by then: raised as it came where the claim made nothing of a request, else raised beside what it made of it - the request handed on in the state (FlowStopAsked.LeftByTheClaim), or the one closed or removed - a place carried on"),
        [@"DssHarness.Core\Orchestration\Flow\FlowResume.cs|FlowRunOwner.Marked#1"] = ("KnownCauses.BesideFailure", "a claim refused at the removal of stop.json: the mark and the hand-on it wrote taken back in the same section and the refusal raised as it came, or - where the state cannot be given back - raised beside what the state holds (FlowStopAsked.NotGivenBack), neither hiding the other"),
        [@"DssHarness.Core\Orchestration\Flow\FlowResume.cs|FlowRunOwner.Marked#2"] = ("KnownCauses.BesideFailure", "the take-back of a refused claim's mark that fails: a failure no place made said as what the state holds (FlowStopAsked.NotGivenBack), a place as it came, raised beside the claim's refusal, neither hiding the other"),
        [@"DssHarness.Core\Orchestration\Flow\FlowService.cs|FlowService.PauseLooked#1"] = ("Kept", "a place a pause's wait met reading the run's state, or a refusal carrying one: answered, what holds of the pause looked at and said, 13, the place said after the answer, which stands"),
        [@"DssHarness.Core\Orchestration\Flow\FlowService.cs|FlowService.PauseLooked#2"] = ("Kept", "a place a pause's wait met looking whether the pause was taken or the engine lives, or a refusal carrying one: answered, what holds of the pause looked at and said, 13, the place said after the answer, which stands"),
        [@"DssHarness.Core\Orchestration\Flow\FlowService.cs|FlowService.StopAsync#1"] = ("WaitUnread", "a place a stop's wait met reading the engine's owner, or a refusal carrying one: answered, what holds of the stop looked at and said, 13, the place said after the answer, which stands"),
        [@"DssHarness.Core\Orchestration\Flow\FlowService.cs|FlowService.EngineLeft#1"] = ("WaitUnread", "the one look of a pause or a stop whose engine left, kept from the repository's one section - a place met entering it, or a refusal carrying one: answered as a wait that could not read how the run stands, what holds of the request looked at once outside it and said, 13, the place said after the answer, which stands"),
        [@"DssHarness.Core\Orchestration\Flow\FlowService.cs|FlowService.StopAskedHolds#1"] = ("PlaceMet.With", "a place a command's look at what it asked of the engine met reading stop.json: kept with what was met before it, the request said not to be told (FlowStopAsked.Untold), the first place met said after the answer, which stands"),
        [@"DssHarness.Core\Orchestration\Flow\FlowService.cs|FlowService.OwnerLooked#1"] = ("PlaceMet.With", "a place a command's look at the run's owner met as it says what became of a request: kept with what was met before it, whether the engine lives said not to be told, the first place met said after the answer, which stands"),
        [@"DssHarness.Core\Orchestration\OrchestrationStore.cs|OrchestrationStore.Beside#1"] = ("KnownCauses.BesideFailure", "a look whether a run went made while something else was raised - a read of the run's records that failed (OrchestrationStore.HeldAsync), a claim refused (FlowService.AnswerAsync): what the look raised, a place it could not see past as it came, a failure no place made in a file failure's code or a defect, raised beside what was raised, neither hiding the other, never read as no deletion seen - a record there that cannot be read stands, by OrchestrationStore.Gone's own rule"),
        [@"DssHarness.Core\Orchestration\OrchestrationStore.cs|OrchestrationStore.UnreadBesideMark#1"] = ("KnownCauses.BesideFailure", "the look at the mark of a deletion begun beside a run's record whose read failed (OrchestrationStore.DeletionMark): what it met - a mark this process could not read at all, a place it could not see past - raised beside the record's own failure, neither hiding the other, never read as no mark there"),
        [@"DssHarness.Core\Orchestration\Flow\FlowService.cs|FlowService.AmendAsync#1"] = ("new OwnerUnseen", "a place the section's look at the run's live engine met: carried out of the section as its one typed answer, the amendment refused through the one end of a look that met one (FlowService.OwnerRefused), the place said, nothing handed"),
        [@"DssHarness.Core\Orchestration\Flow\FlowService.cs|FlowService.LiveOf#1"] = ("KnownCauses.InOtherWords", "a place a command's look at the run's live engine met before it asked, answered or handed anything: the command refused in the place's refusal (FlowService.OwnerUnread), nothing done, its records named and its line in the run's log (FlowService.NothingAsked)"),
        [@"DssHarness.Core\Orchestration\Flow\FlowService.cs|FlowService.AskAsync#1"] = ("KnownCauses.MeaningAmong", "what ended a reporter's call before it answered, the facts standing, read by the one reader of an end (KnownCauses.MeaningAmong): a defect, or memory that ran out, raised as it came, a place the record's keeping met raised beside it; anything else the answer, a place the raise carried said after the facts (KnownCauses.AfterTheEnd), ending 13, the answer's record named"),
        [@"DssHarness.Core\Orchestration\Flow\FlowService.cs|FlowService.Ask#1"] = ("KnownCauses.InOtherWords", "a place a pause or a stop met asking its request through stop.json: the command refused in the place's refusal, nothing asked, its records named and its line in the run's log, a done run's closed request said after it (FlowService.NothingAsked)"),
        [@"DssHarness.Core\Orchestration\Flow\FlowService.cs|FlowService.HandOver#1"] = ("KnownCauses.InOtherWords", "a place an answer or an amendment met on its way into the run's inbox or its record of updates: the command refused in the place's refusal, nothing handed over, its line in the run's log (FlowService.NothingAsked)"),
        [@"DssHarness.Core\Orchestration\Flow\FlowService.cs|FlowService.EndNowAsync#1"] = ("PlaceMet.With", "a place stop-orchestrator --now met reading or removing the owner of the engine it ended: kept, what was asked of the engine left as it stands, the place said after the answer that the engine was ended, which stands"),
        [@"DssHarness.Core\Orchestration\Flow\FlowService.cs|FlowService.LastPoll#1"] = ("return", "a place the last poll's take of what was asked of the engine met: the poll stopped, the request and the inbox left for the next session of the run and said so, the place handed back for the session to say beside its end"),
        [@"DssHarness.Core\Orchestration\Flow\FlowService.cs|FlowService.Ended#1"] =("KnownCauses.AfterTheEnd", "a place the log's write met once the command's answer was composed: said after the answer, which stands, a place it said already the first"),
        [@"DssHarness.Core\Orchestration\Flow\FlowService.cs|FlowService.DriveAsync#1"] =("KnownCauses.BesideFailure", "what ended the session, raised beside what stopped the poller - the place it could not see past, or a defect - neither hiding the other; as it came where nothing stopped it"),
        [@"DssHarness.Core\Orchestration\Flow\FlowCoordinator.cs|FlowCoordinator.DeleteReadOnlyAsync#1"] = ("_metOnTheWayOut.Add", "kept whole among the places the deletions met, every one in the order met - the place itself or an end raised that carries one, in its own words, read by the one reader of it (KnownCauses.Meaning) - and answered once every deletion is seen to and the session's last record written: beside the end where the session ended in order (FlowSessionEnd.MetOnTheWayOut), or raised beside what else ended it (FlowCoordinator.RunAsync)"),
        [@"DssHarness.Core\Orchestration\Flow\FlowCoordinator.cs|FlowCoordinator.HandoffTurnAsync#2"] = ("met", "a place the read of the agent's answer could not see past: kept beside the turn's account, the engine's handoff written saying so, and raised once every turn's record is (FlowCoordinator.RaiseTheFirst)"),
        [@"DssHarness.Core\Orchestration\Flow\FlowCoordinator.cs|FlowCoordinator.Write#1"] = ("_keepsUnwritten", "a place a write of the run's records met once the session went on: kept in the order met while every later write of the change is made, and raised, alone as it came or together with what those met, once the change is whole (FlowCoordinator.RaiseTheFirst) - or, as the session ends, among the places its way out met (FlowCoordinator.KeepEachOnTheWayOut), answered once its last record is written"),
        [@"DssHarness.Core\Orchestration\Flow\FlowCoordinator.cs|FlowCoordinator.AdviceOfAsync#1"] = ("FlowAdvice.OfFailure", "an asking that failed before it spent - a place among it, raised as it came, carried by a refusal or beside another - read as the advisor reads one, by the one reader of a failed asking (FlowAdvice.OfFailure, through KnownCauses.MeaningAmong): carried in the advice (FlowAdvice.Untold), which is charged and recorded before the place is raised; a defect is none of it, raised as it is"),
        [@"DssHarness.Core\Orchestration\Flow\Runners\BuildOutputsReader.cs|BuildOutputsReader.ReadAsync#1"] = ("FlowAdvice.OfFailure", "what the asking met, read by the one reader of a failed asking (FlowAdvice.OfFailure): a person is asked in its place, saying why; a place among it is raised as it came, for the filter takes none that reader carries (FlowAdvice.Untold)"),
        [@"DssHarness.Core\Orchestration\Flow\Runners\AdvisorRunner.cs|AdvisorRunner.AdviseAsync#1"] = ("FlowAdvice.OfFailure", "whatever the asking met once its directory was made, a place among it, read by the one reader of a failed asking (FlowAdvice.OfFailure, through KnownCauses.MeaningAmong): carried beside what the asking spent (FlowAdvice.Untold, AdvisorRunner.SpentBy), which the engine charges and records before it raises the place; a defect is none of it, raised as it is"),
        [@"DssHarness.Core\Orchestration\Flow\FlowCoordinator.cs|FlowCoordinator.EndTheStartThatNeverWentOn#1"] = ("_metOnTheWayOut.Add", "what the taking back of the standing of a start that never went on met, kept among the places the session's way out met - or, where it is a defect, as a failure it raised, each kept (FlowCoordinator.KeepOnTheWayOut) - so the rest of the way out runs, and said beside what ended the start (FlowCoordinator.RunAsync)"),
        [@"DssHarness.Core\Orchestration\Flow\FlowRunRecords.cs|FlowRunRecords.Dispose#1"] = ("met", KeptByTheClose),
        [@"DssHarness.Core\Orchestration\Flow\FlowRunRecords.cs|FlowRunRecords.Dispose#2"] = ("KnownCauses.BesideFailure", KeptByTheClose),
        [@"DssHarness.Core\Orchestration\Flow\FlowRunRecords.cs|FlowRunRecords.Dispose#3"] = ("KnownCauses.BesideFailure", KeptByTheClose),
        [@"DssHarness.Core\Orchestration\Flow\FlowRunRecords.cs|FlowRunRecords.Left#1"] = ("unread", "a place the read of the questions or the plan updates the session before left met, as a write of them failed: kept, and raised beside that write's failure, neither hiding the other (FlowRunRecords.WriteQuestions, FlowRunRecords.WriteUpdates)"),
        [@"DssHarness.Core\Orchestration\Flow\FlowRunRecords.cs|FlowRunRecords.WriteQuestions#1"] = ("KnownCauses.BesideFailure", "what a write of the run's questions met: raised as it came once each question it left unwritten is held so, with a place the read of those the session before left met beside it (FlowRunRecords.QuestionsLeft)"),
        [@"DssHarness.Core\Orchestration\Flow\FlowRunRecords.cs|FlowRunRecords.WriteUpdates#1"] = ("KnownCauses.BesideFailure", "what a write of the run's plan updates met: raised as it came once each entry it left unwritten is held so, with a place the read of those the session before left met beside it (FlowRunRecords.UpdatesLeft)"),
        [@"DssHarness.Core\Orchestration\Flow\FlowRunRecords.cs|FlowRunRecords.Unstand#1"] = ("KnownCauses.BesideFailure", "what giving the run's state back met as a start that never went on is taken back: raised as it came once the questions are given back too, or with what they met beside it, neither hiding the other"),
        [@"DssHarness.Core\Orchestration\Flow\FlowRunRecords.cs|FlowRunRecords.Unstand#2"] = ("KnownCauses.BesideFailure", "what giving the run's questions back met where the state met something before it: raised beside that, neither hiding the other"),
        [@"DssHarness.Core\Orchestration\Flow\FlowCoordinator.cs|FlowCoordinator.TakeTheStartsStandingAsAsked#1"] = ("_metOnTheWayOut.Add", "a place the write of what the start stands on met as a stop or a pause was asked - the place itself or a refusal that carries it (KnownCauses.Meaning) - never thrown at whoever asked, which cannot answer it, but kept among the places the session's way out met and said after the end the ask brings (FlowCoordinator.RunAsync)"),
        [@"DssHarness.Core\Orchestration\Flow\FlowCoordinator.cs|FlowCoordinator.EndAdviceAsync#1"] = ("_advising", "an asking that failed answers for itself where its advice is read, its failure raised there as it came"),
        [@"DssHarness.Core\Orchestration\Flow\FlowCoordinator.cs|FlowCoordinator.TakeOnTheWayOutAsync#1"] = ("_metOnTheWayOut.Add", "what reading an asking the session's end took raised - a defect of this tool's (FlowCoordinator.AdviceOfAsync): kept as a failure the session's way out raised (FlowCoordinator.KeepOnTheWayOut), every other asking still charged, and recorded where the session's records are written (its token, a place or any other failure but a defect ended it), and raised once the session's last record is written, beside whatever ended it (FlowCoordinator.RunAsync)"),
        [@"DssHarness.Core\Orchestration\Flow\FlowService.cs|FlowService.PollAsync#1"] = ("return", "the engine's poll in the background, stopped by a place or a refusal carrying one (KnownCauses.Meaning): the run is paused, resumable, and the place handed back and said beside the session's end through KnownCauses.AfterTheEnd, ending 13 where it paused the run (FlowService.RunAsync)"),
        [@"DssHarness.Core\Orchestration\Flow\Runners\FoldFamilyStepRunners.cs|FoldFamilyStepRunner.RunAsync#1"] = ("ledger", "left intended for the next attempt, which settles it before it does anything, while what ended this one is raised"),
        [@"DssHarness.Core\Orchestration\Flow\Runners\FoldFamilyStepRunners.cs|FoldFamilyStepRunner.RunAsync#2"] = ("ledger", "left intended for the next attempt, which settles it before it does anything, while what ended this one is raised"),
        [@"DssHarness.Core\Orchestration\Flow\Runners\LegStepRunner.cs|LegStepRunner.RunAskedAsync#1"] = ("KnownCauses.Beside", "the copy the legs worked on taken away however they ended: a place its taking away stopped at is raised beside what ended them, neither hiding the other; as it came where none was met"),
        [@"DssHarness.Core\Orchestration\Flow\Runners\LegStepRunner.cs|LegStepRunner.RunAskedAsync#2"] = ("KnownCauses.Beside", "the place the copy's taking away stopped at, raised beside what ended the legs, neither hiding the other"),
        [@"DssHarness.Core\Orchestration\Flow\Runners\ReasonStepRunner.cs|ReasonStepRunner.ReadItsEndAsync#1"] = ("KnownCauses.Words", "what the records of a run that ended at a limit could not tell, a place among it: said as a warning naming it, the run's end and what its agent left standing, and its limit's question a person's"),
        [@"DssHarness.Core\Orchestration\Flow\Runners\ReasonStepRunner.cs|ReasonStepRunner.RunAskedAsync#1"] = ("raised", "what the agent's run raised, a place among it: answered as the engine answers what a runner raises (FlowStepResult.Raised) - a place by its refusal, named - with what its attempt made before it"),
        [@"DssHarness.Core\Orchestration\Flow\Runners\ReasonStepRunner.cs|ReasonStepRunner.RunAskedAsync#2"] = ("met", "a place met as the step's graph ends, kept and raised beside what its agent's run raised (KnownCauses.BesideFailure), neither hiding the other, and after the run's own words where that raised nothing (ReasonStepRunner.MetAfter): answered by the same one rule (FlowStepResult.Raised)"),
        [@"DssHarness.Core\Orchestration\Flow\Runners\ReasonStepRunner.cs|ReasonStepRunner.RunAsync#1"] = ("FlowStepResult.Raised", "met before the agent of an attempt that goes on with an answer is asked, a place among it: answered as the engine answers what a runner raises (FlowStepResult.Raised), by its refusal, named, and the answer kept for the attempt that runs it again"),
        [@"DssHarness.Core\Orchestration\Flow\Runners\RecordsAgentRunner.cs|RecordsAgentRunner.RunAsync#1"] = ("KnownCauses.MeaningAmong", "said through the one reader of what was raised, by itself or together with more (KnownCauses.MeaningAmong), by which an untold place ends 13 naming it"),
        [@"DssHarness.Core\Orchestration\Flow\Runners\RecordsAgentRunner.cs|RecordsAgentRunner.RunAsync#2"] = ("KnownCauses.Words", "the take-back of the copy of the configuration made for an agent no model was asked for, met a failure or a place: said in its own words after why the call gave no answer, which keeps its own code, the call having ended on that before - never dropped"),
        [@"DssHarness.Core\Orchestration\Flow\WorkflowExportService.cs|WorkflowExportService.VendoredAsync#1"] = ("KnownCauses.InOtherWords", FetchCouldNotRun),
        [@"DssHarness.Core\Orchestration\Flow\WorkflowValidationService.cs|WorkflowValidationService.CheckAsync#1"] = ("KnownCauses.InOtherWords", FetchCouldNotRun),
        [@"DssHarness.Core\Output\Echoes.cs|Echoes.Echo#1"] = ("ended", "a place the echo of a line a child printed met: that stream's echo ended, and the place handed to whoever keeps what could not be told - a phase's or a typed up's command's, kept with what it was and raised once it has ended (UntoldLines.Met), or a typed down's (BringingDown.Keep) - the line in a phase's log all the same"),
        [@"DssHarness.Core\Output\UntoldLines.cs|UntoldLines.Say#1"] = ("Keep", "a place a line work says beside what it does met - a phase's beside its log, or one of its own files where its request takes such lines (KeptFile.Write), a typed up's command's, giving back a slot: kept with what it was, and once the work has ended raised as it came, beside what ended it (UntoldLines.Met), or handed to the request that takes such lines (PhaseRequest.Unsaid)"),
        [@"DssHarness.Core\Output\EventHarnessOutput.cs|EventHarnessOutput.EmitTo#1"] = ("_sinkFault", "a front end's sink: what it threw is the front end's, kept for it to read"),
        [@"DssHarness.Core\Platform\HomeShorthand.cs|HomeShorthand.Of#1"] = ("unfollowed", "the home every line of a command is written through, built before the lifecycle that would say what ended it: written as the platform names it, why kept (HomeShorthand.Unfollowed) and said once by the command, under --verbose (CommandSession.RunAsync)"),
        [@"DssHarness.Core\Platform\MachineWideMutex.cs|MachineWideHold.HoldFor#1"] = ("taken.SetException", HandedToTheWaiter),
        [@"DssHarness.Core\Platform\MachineWideMutex.cs|MachineWideHold.HoldFor#2"] = ("taken.SetException", HandedToTheWaiter),
        [@"DssHarness.Core\Processes\ProcessRunner.cs|ProcessRunner.RecordedAsync#1"] = ("KnownCauses.BesideFailure", "met as a child's record was written: raised as it came once the child is stopped, or beside it what the stop could not end, its place carried on"),
        [@"DssHarness.Core\Processes\ProcessRunner.cs|ProcessRunner.EndTree#1"] = ("ended", "ending a process tree: what could not be ended is said in what the end could not end, which raises nothing over the run's own end"),
        [@"DssHarness.Core\Processes\ProcessRunner.cs|StreamCapture.Hand#1"] = ("_failed", KeptAsItCame),
        [@"DssHarness.Core\Runners\RunnerRunService.cs|RunnerRunService.RemoveWorkingSpace#1"] = ("_output.Warn", OnTheWayOut),
        [@"DssHarness.Core\Results\EachPart.cs|EachPart.Met#1"] = ("raised.Add", "a place one part of a way out met - a line said of a change of a machine-wide record (MachineWideFile.Update), the giving back of a slot, a turn or a room (Admission.Dispose, ShardsHeld.Dispose): raised once every part is done, as it came, or together with what the others raised, in one step (KnownCauses.Together), none hiding another"),
        [@"DssHarness.Core\Runs\DispatchedShards.cs|DispatchedShards.Saying#1"] = ("Keep", "a place a line of the wait for the leg's process met: kept as the place no process was answered (DispatchedShards.Unheard), the wait gone on with, and read once it has ended as any such place is - the leg's line kept beside it, or it beside whatever ended the leg (DispatchedShards.Beside)"),
        [@"DssHarness.Core\Runs\DispatchedShards.cs|DispatchedShards.KeptAsync#1"] = ("Keep", "a place the wait for the leg's process met: kept as above (DispatchedShards.Unheard), every ask still ended and what was held for it given back, what that meets kept by the ask's own way out (DispatchedShards.Meets)"),
        [@"DssHarness.Core\Runs\DispatchedShards.cs|DispatchedShards.ServeAsync#1"] = ("met", "kept until what was held for the ask is given back, what that meets beside it (EachPart.Met), then each told by what it is (DispatchedShards.Meets): a place answered to the leg's process as the place (ShardsLet.Untold), which raises it as its own ask would meet it, kept with its leg's slot asks - a heavy program's slot ask (UnansweredSlots.AdmitAsync), the shards' (UnansweredSlots.GrantShards) - and ending its run refused naming it; one whose answer reaches nobody kept for the leg's line to be kept beside (DispatchedShards.Unheard), or whatever else ends the leg (DispatchedShards.Beside)"),
        [@"DssHarness.Core\Runs\IdleBuilds.cs|IdleBuilds.RemoveAsync#1"] = ("untold", "a place one idle build's removal met: said of that build among what was left, the making of room ended there, and answered beside what had gone (ReclaimedRoom.Untold), which whoever made the room says first and then raises"),
        [@"DssHarness.Core\Runs\IdleBuilds.cs|IdleBuilds.RemoveAsync#2"] = ("untold", "a place the note of a removed build met: said among what was left, and answered beside what had gone (ReclaimedRoom.Untold) where no earlier place is, which whoever made the room says first and then raises"),
        [@"DssHarness.Core\Runs\IdleBuilds.cs|IdleBuilds.RemoveAsync#3"] = ("untold", "a place the reading of the room afterwards met: the room after said to be unread, and answered beside what had gone (ReclaimedRoom.Untold) where no earlier place is, which whoever made the room says first and then raises"),
        [@"DssHarness.Core\Runs\LegRunService.cs|LegRunService.RunLegAsync#1"] = ("check.Restarts.On", RestartsSaid),
        [@"DssHarness.Core\Runs\RemoteLegRunner.cs|RemoteLegRunner.StartedOnceMoreAsync#1"] = ("restarts.On", RestartsSaid),
        [@"DssHarness.Core\SetUps\SetUpService.cs|SetUpService.RunAsync#1"] = ("KnownCauses.PartWay", PartWay),
        [@"DssHarness.Core\SetUps\SetUpService.cs|SetUpService.RunAsync#2"] = ("KnownCauses.BesideFailure", "whatever ended a typed set-up's commands past their causes: a down's raised beside what bringing it down had met, that end first, and every raise carrying the command's document of what ran (RaisedDocuments.Carry)"),
        [@"DssHarness.Core\SetUps\SetUpService.cs|SetUpService.RunAsync#3"] = ("Untold", "a place an up's own line met as it was told: raised as it came, and a failure of a file by itself in its own code and words, as several raised together are (KnownCauses.UnplacedInOtherWords)"),
        [@"DssHarness.Core\SetUps\LegSetUps.cs|LegSetUps.LetGoAsync#1"] = ("lettingGo.Keep", "a place letting a set-up go met that no command of it said - the holds' record leading past one as the leg left it - said in the set-up's record as what kept it from being let go and on the leg's line, kept as the first place met (LettingGo.Keep), its hold still let go and every other set-up still let go, then answered once all are (LegSetUps.AroundAsync): beside what was already ending the leg, else after the leg's line, the run then refused naming it (LegEntry.WithRefusalMet)"),
        [@"DssHarness.Core\SetUps\LegSetUps.cs|LegSetUps.LetGoAsync#2"] = ("lettingGo.Keep", "a place the release of a set-up's hold met - the holds' record leading past one: said and kept as above, every other set-up still let go, and answered as above once all are (LegSetUps.AroundAsync)"),
        [@"DssHarness.Core\SetUps\LegSetUps.cs|LegSetUps.RunAsync#1"] = ("lettingGo.Keep", "a place one of a set-up's commands met - its reading's, or its slot's where the machine's records lead past one: said as that command's cause in the set-up's record, the commands after it not run, and kept - an up command's with the set-up (Held.Untold), raised as it came at once; a down command's with what letting the set-ups go met (LettingGo.Keep), answered once every one is let go (LegSetUps.LetGoAsync) - for the run to end refused naming it"),
        [@"DssHarness.Core\SetUps\BringingDown.cs|BringingDown.Tell#1"] = ("Keep", "a place a line told while set-ups come down met - told where what it is written to leads past one: kept as the first place met (BringingDown.Keep), never raised, so every down command still runs - a leg's said in the record of the set-up being let go once all are, every hold released and the wait for them gone on with, then answered as any place letting them go met is (LegSetUps.AroundAsync); a typed down's answered on its report once the last command has run, the command ended refused naming it (SetUpReports.Render)"),
        [@"DssHarness.Core\SetUps\SetUpConfinement.cs|SetUpConfinement.Refusal#1"] = ("return", SetUpRefused),
        [@"DssHarness.Core\SetUps\SetUpConfinement.cs|SetUpConfinement.Code#1"] = ("return", SetUpRefused),
        [@"DssHarness.Core\SetUps\SetUpConfinement.cs|SetUpConfinement.CheckInstall#1"] = ("return", SetUpRefused),
        [@"DssHarness.Core\SetUps\SetUpConfinement.cs|SetUpConfinement.Named#1"] = ("return", SetUpRefused),
        [@"DssHarness.Core\SetUps\SetUpConfinement.cs|SetUpConfinement.Named#2"] = ("return", SetUpRefused),
        [@"DssHarness.Core\SetUps\SetUpConfinement.cs|SetUpConfinement.Leads#1"] = ("return", SetUpRefused),
        [@"DssHarness.Core\SetUps\SetUpConfinement.cs|SetUpConfinement.OnPath#1"] = ("return", SetUpRefused),
        [@"DssHarness.Core\SetUps\SetUpConfinement.cs|SetUpConfinement.Sought#1"] = ("return", SetUpRefused),
        [@"DssHarness.Core\Space\SpaceRules.cs|FolderMeasures.Walked#1"] = ("ExceptionDispatchInfo.Throw", "what folders walked side by side met, a place among it: the first is raised as it came, as a walk of one after another raises it"),
        [@"DssHarness.Core\Space\FreeDiskTools.cs|Served.ServeAsync#1"] = ("KnownCauses.Words", "what one call of a server met, a place among it: the call's answer names it in its own words, an error the model reads, and the server, which no call ends, stands for the next"),
        [@"DssHarness.Core\Sync\HistoryPacks.cs|HistoryPacks.ClearAbandoned#1"] = ("_warn", Swept),
        [@"DssHarness.Core\Sync\HistoryPacks.cs|HistoryPacks.ClearAbandoned#2"] = ("_warn", Swept),
        [@"DssHarness.Core\Sync\SyncManifest.cs|ManifestBuilder.WalkedAsync#1"] = ("KnownCauses.BesideFailure", "met as what stands where a tree's reading failed was looked at again: raised beside that failure, its place carried on"),
        [@"DssHarness.Core\Sync\SyncPieces.cs|SyncPieces.DropAsync#1"] = ("WhyStayed", "a clean-up after a stop: why the pieces stayed is said beside the carrying's own failure, which is raised"),
        [@"DssHarness.Core\Sync\SyncService.cs|SyncService.BringBackListedAsync#1"] = ("StopOf", "StopOf answers no stop for an untold place, its file arm asking KnownCauses.FileFailure"),
        [@"DssHarness.Core\Sync\SyncService.cs|SyncService.SyncHeldHostsAsync#1"] = ("EndOf", "the one end of any host's work - its sync, its carry, its pull: SyncService.EndOf reads it through KnownCauses.PartWay, a place ending the command 13 in the place's own refusal, carried on its answer by the one factory (PartWayOf.Outcome), the lines of the hosts before it kept"),
        [@"DssHarness.Core\Sync\SyncService.cs|SyncService.TakeBackAsync#1"] = ("SyncPieces.Unanswered", "SyncPieces.Unanswered answers a stop and a host unavailable alone, never an untold place"),
        [@"DssHarness.Core\Testing\Shards\CypressShards.cs|Glob.Met#1"] = ("untold.Denied", "a place this process may not look past, read as fast-glob's own stat reads it on Linux and macOS: no file there"),
        [@"DssHarness.Core\Testing\Shards\ShardedTests.cs|ShardedTests.BesideEachOtherAsync#1"] = ("first", KeptAsItCame),
        [@"DssHarness.Core\Walks\DeepCalls.cs|DeepCalls.OnThread#1"] = ("thrown", "a call run on a thread of its own: what it threw is raised as it came on the caller's"),
        [@"DssHarness.Core\Walks\SideBySide.cs|SideBySide.Each#1"] = ("failed", "an item's work run beside others': what the first item that failed threw is raised as it came on the caller's thread, once every one begun has ended"),
        [@"DssHarness.Core\Web\HarnessFetch.cs|FetchRun.EndTurnAsync#1"] = ("KnownCauses.BesideFailure", "what ended the fetch and what failed letting its turn go are raised together, neither hidden"),
        [@"DssHarness.Core\Web\HarnessFetch.cs|FetchRun.AskWatchedAsync#1"] = ("KnownCauses.BesideFailure", "a defect still leaves the address its line, and is raised as it came - beside what failed recording it, never hidden"),
        [@"DssHarness.Core\Web\HarnessFetch.cs|FetchRun.AskWatchedAsync#2"] = ("KnownCauses.BesideFailure", "a defect still leaves the address its line, and is raised as it came - beside what failed recording it, never hidden"),
        [@"DssHarness.Core\Web\Index\WebIndexes.cs|WebIndexes.FillAsync#1"] = ("state.Stopped", "a fill nothing awaits: what ended it is kept in the index's state, which every search of it reads"),
        [@"DssHarness.Core\Web\Search\HarnessWebSearch.cs|HarnessWebSearch.SearchAsync#1"] = ("asking", "two or more parts failed, one otherwise than at an untold place: every failure is raised together, none hidden"),
        [@"DssHarness.Core\Web\Search\HarnessWebSearch.cs|HarnessWebSearch.PartAsync#1"] = ("Beside", "a kind's reading of an answer it was given, which reaches no path: raised as it came, beside what failed holding its source"),
        [@"DssHarness.Core\Web\Search\HarnessWebSearch.cs|HarnessWebSearch.Beside#1"] = ("unheld", "what failed holding the answer, kept and raised together with the defect it came with and, after it, what failed recording the answer, where anything did - all gathered first and made one once, never one beside the other beside the defect, nor in its place (KnownCauses.Together)"),
        [@"DssHarness.Core\Web\Search\HarnessWebSearch.cs|HarnessWebSearch.LookupAsync#1"] = ("Beside", "a kind's reading of answers it was given, which reaches no path: raised as it came, beside what failed holding its source"),
        [@"DssHarness.Core\Web\Search\HarnessWebSearch.cs|HarnessWebSearch.AskAsync#1"] = ("unrecorded", "kept, and raised as it came once the pause the answer asks for holds its source"),
    };

    /// <summary>
    /// Why reading a failed asking of the advisor raises no untold place (<see cref="FilterCalls"/>): the one reader of a
    /// failed asking reads what was met in memory and makes a record of it.
    /// </summary>
    private const string AdviceOfAFailure = "reads the failure it is given (KnownCauses.MeaningAmong, HarnessException.CauseOf) and makes the advice of it in memory: nothing on the disk";

    /// <summary>Why asking whether a set-up's command ended of a cause raises no untold place (<see cref="FilterCalls"/>).</summary>
    private const string CauseRead = "reads what was raised (SetUpCauses.Reads), each part of it by its type, and nothing on the disk";

    /// <summary>
    /// The calls catch filters make that the row cannot read as harmless by their spelling, each with why it raises no
    /// untold place: a filter that raises is false, and what it raised is lost.
    /// </summary>
    private static readonly Dictionary<string, string> FilterCalls = new(StringComparer.Ordinal)
    {
        [@"DssHarness.Core\Codebase\Languages\TypeScriptResolver.cs|ToolServer.FailsAlone"] = "tests what was caught by its type and KnownCauses' own rules alone: no file is looked at (ToolServer.FailsAlone)",
        [@"DssHarness.Core\Codebase\Languages\PythonResolver.cs|ToolServer.FailsAlone"] = "tests what was caught by its type and KnownCauses' own rules alone: no file is looked at (ToolServer.FailsAlone)",
        [@"DssHarness.Core\Codebase\Languages\DartResolver.cs|ToolServer.FailsAlone"] = "tests what was caught by its type and KnownCauses' own rules alone: no file is looked at (ToolServer.FailsAlone)",
        [@"DssHarness.Core\Orchestration\Flow\Runners\FlowStepRunners.cs|Unanswered.Ending"] = "reads what was raised, its marks and the causes it carries, and makes the unmeasured end of it in memory: no file is looked at (Unanswered.Ending)",
        [@"DssHarness.Core\Orchestration\Flow\Runners\LegStepRunner.cs|Unanswered.Ending"] = "reads what was raised, its marks and the causes it carries, and makes the unmeasured end of it in memory: no file is looked at (Unanswered.Ending)",
        [@"DssHarness.Core\Orchestration\Flow\Runners\CommitStepRunner.cs|Unanswered.Ending"] = "reads what was raised, its marks and the causes it carries, and makes the unmeasured end of it in memory: no file is looked at (Unanswered.Ending)",
        [@"DssHarness.Core\Orchestration\Flow\Runners\ReasonStepRunner.cs|Unanswered.Ending"] = "reads what was raised, its marks and the causes it carries, and makes the unmeasured end of it in memory: no file is looked at (Unanswered.Ending)",
        [@"DssHarness.Core\Orchestration\Flow\Runners\ReasonStepRunner.cs|Git.LaunchHold.Of"] = "reads what was raised and the causes it carries, by their type and their own member: no file is looked at (LaunchHold.Of)",
        [@"DssHarness.Core\Orchestration\Flow\RedProof.cs|Unanswered.Ending"] = "reads what was raised, its marks and the causes it carries, and makes the unmeasured end of it in memory: no file is looked at (Unanswered.Ending)",
        [@"DssHarness.Core\Git\GitPublisher.cs|Unanswered.Ending"] = "reads what was raised, its marks and the causes it carries, and makes the unmeasured end of it in memory: no file is looked at (Unanswered.Ending)",
        [@"DssHarness.Core\Execution\RunLock.cs|ArgumentNullException.ThrowIfNull"] = "a null check of the refusal given, which what was caught never fails (RunLock.Unread)",
        [@"DssHarness.Core\Execution\RunLock.cs|FileHolds.NoRoom"] = "asks whether the lock's write found no room, by the system's own code read through what carries it; any other failure goes on as it came (FileHolds.NoRoom)",
        [@"DssHarness.Core\Agents\AgentContinuation.cs|Equals"] = "two paths compared as text: no file is looked at",
        [@"DssHarness.Core\Sync\LocalSyncTransport.cs|EndedPartWay"] = "makes, of what ended a removal of the copies kept in a tree and of the lists it is given, the answer of a removal that ended part way, in memory - the end read by the one reader of what work raised (KnownCauses.MeaningAmong): no file is looked at (LocalSyncTransport.EndedPartWay)",
        [@"DssHarness.Core\Orchestration\OrchestratorService.cs|AgentService.Unfinished"] = "tests what was caught by KnownCauses.FileFailureOrUntoldPlace and its type alone: no file is looked at (AgentService.Unfinished)",
        [@"DssHarness.Core\Hosts\HostAgentService.cs|HostRunRecorder.RecordsAsItsDefect"] = "reads what was raised by the one reader of an end (KnownCauses.MeaningAmong) and whether that reader reads it as a defect: no file is looked at (HostRunRecorder.RecordsAsItsDefect)",
        [@"DssHarness.Core\Agents\AppendLog.cs|FileHolds.HeldElsewhere"] = "reads the refusal's own code (and, on Windows, which processes hold the file), never walks a path",
        [@"DssHarness.Core\Agents\Policy\AgentPolicy.Readings.cs|Undecidable"] = "AgentPolicy.Undecidable, of AgentPolicy.cs: a test of the exception's type alone",
        [@"DssHarness.Core\Agents\Policy\AgentPolicy.cs|Path.GetDirectoryName"] = "a path's text read as text: no file is looked at",
        [@"DssHarness.Core\Agents\Policy\AgentPolicy.cs|Path.GetFileName"] = "a path's text read as text: no file is looked at",
        [@"DssHarness.Core\Agents\Policy\AgentPolicy.cs|SpeltPath.WindowsForward"] = "a path's text with its backslashes turned forward, as text: no file is looked at",
        [@"DssHarness.Core\Agents\Policy\AgentPolicy.cs|Runtime.ConfinedPaths.DeviceStem"] = "a name's text read against a set of device names held in memory: no file is looked at",
        [@"DssHarness.Core\Agents\Runtime\AgentToolRuntime.Reads.cs|TextUnread.Of"] = "reads what the refusal it is given holds of the text that did not read - its file, its line, why - and nothing on the disk",
        [@"DssHarness.Core\Agents\Runtime\AgentToolRuntime.Web.cs|FileHolds.NoRoom"] = "what the keeping of a download raised read for a disk with no room (FileHolds.NoRoom): a test of the exception it is given, and nothing on the disk",
        [@"DssHarness.Core\Agents\Runtime\ArchiveUnpacking.cs|FileHolds.NoRoom"] = "what the making of an entry raised read for a disk with no room (FileHolds.NoRoom): a test of the exception it is given, and nothing on the disk",
        [@"DssHarness.Core\Repository\RunDownloads.cs|FileHolds.MadeAlready"] = "what making a new file raised read for one that stands there already (FileHolds.MadeAlready): a test of the exception it is given, and nothing on the disk",
        [@"DssHarness.Core\Agents\Runtime\AgentToolRuntime.Web.cs|TemporaryBeside.Ending"] = "what the keeping of a download raised read for what ended it (TemporaryBeside.Ending): a test of the exception it is given, and nothing on the disk",
        [@"DssHarness.Core\Agents\Runtime\AgentToolRuntime.Writes.cs|TemporaryBeside.Ending"] = "what the put raised read for what ended it (TemporaryBeside.Ending): a test of the exception it is given, and nothing on the disk",
        [@"DssHarness.Core\Agents\Runtime\KeptResults.cs|Equals"] = "two texts compared as text",
        [@"DssHarness.Core\Agents\Runtime\KeptResults.cs|TextUnread.Of"] = "reads what the refusal it is given holds of the text that did not read - its file, its line, why - and nothing on the disk",
        [@"DssHarness.Core\Application\Hosting\SyncServeHandler.cs|HarnessExit.RefusesTheRun"] = "an exit code read against the codes that refuse a run: no file is looked at",
        [@"DssHarness.Core\Codebase\CodeFileText.cs|Pages.TextPages.ReadingOf"] = "reads the exception it is given, and nothing on the disk",
        [@"DssHarness.Core\Execution\LedgerDocument.cs|FileSystem.JsonStateFile.Placed"] = "reads the refusal it is given - its words and the place in the document it names - and nothing on the disk",
        [@"DssHarness.Core\FileSystem\FileHolds.cs|ArgumentNullException.ThrowIfNull"] = "a null check of the refusal given, which what was caught never fails (FileHolds.HeldElsewhere)",
        [@"DssHarness.Core\FileSystem\FileHolds.cs|OperatingSystem.IsWindows"] = "asks which system this build runs on: no file is looked at",
        [@"DssHarness.Core\FileSystem\FileHolds.cs|WindowsHolds.HeldBy"] = "reads the refusal's own code, and nothing on the disk (WindowsHolds.HeldBy)",
        [@"DssHarness.Core\FileSystem\FileHolds.cs|UnixFiles.WouldBlock"] = "reads the refusal's own code, and nothing on the disk (UnixFiles.WouldBlock)",
        [@"DssHarness.Core\FileSystem\AppendFile.cs|FileHolds.HeldElsewhere"] = "reads the refusal's own code (and, on Windows, which processes hold the file), never walks a path",
        [@"DssHarness.Core\FileSystem\PhysicalFileSystem.cs|FileHolds.DeniedAsItWent"] = "asks Windows once what became of a name it has just denied, answered as a status (WindowsHolds.AfterADenial): it walks no link of this tool's and raises no untold place",
        [@"DssHarness.Core\FileSystem\PhysicalFileSystem.cs|File.GetAttributes"] = "the system's own call, which walks no link of this tool's and raises no untold place",
        [@"DssHarness.Core\FileSystem\FileHeld.cs|FileHolds.HeldWhy"] = "reads the failure's own code, and nothing on the disk (FileHolds.HeldWhy)",
        [@"DssHarness.Core\FileSystem\PhysicalFileSystem.cs|FileHolds.BeingDeletedOnTheWay"] = "asks Windows whether a name is being deleted, answered as a status, and the runtime whether a directory stands, which raises nothing: it walks no link of this tool's and raises no untold place",
        [@"DssHarness.Core\Orchestration\Flow\ItemTranscript.cs|FileHeld.Among"] = "reads what the refusal it is given holds of the file another program held, and nothing on the disk",
        [@"DssHarness.Core\Orchestration\Flow\OrchestratorItemService.cs|FileHeld.Among"] = "reads what the refusal it is given holds of the file another program held, and nothing on the disk",
        [@"DssHarness.Core\Orchestration\Flow\FlowResume.cs|FileHeld.Among"] = "reads what the refusal it is given holds of the file another program held, and nothing on the disk",
        [@"DssHarness.Core\FileSystem\LookedFiles.cs|HeldDirectory.LeadsRound"] = "reads an error's own code - whether it is the system's word for links that lead round - never walks a path",
        [@"DssHarness.Core\FileSystem\PhysicalFileSystem.cs|ReferenceEquals"] = "compares two references",
        [@"DssHarness.Core\FileSystem\TreeMirror.Back.cs|into.KindOf"] = "a held directory's entry looked up through its handle, which walks no link and raises no untold place",
        [@"DssHarness.Core\FileSystem\TreeMirror.cs|real.StandingOf"] = "a held directory's entry looked up through its handle, which walks no link and raises no untold place",
        [@"DssHarness.Core\Git\GitClient.Listing.cs|Path.Combine"] = "a path's text joined as text: no file is looked at",
        [@"DssHarness.Core\Git\GitClient.Listing.cs|_fileSystem.IsFileOrRaise"] = "LookedFiles.IsFileOrRaise: one whose look failed, or past an untold place, leaves the filter false, so git's refusal is raised as it came, the file never taken for gone",
        [@"DssHarness.Core\Git\GitClient.Listing.cs|batch.All"] = "each path asked through There, LookedFiles.IsFileOrRaise: one whose look failed, or past an untold place, leaves the filter false, so git's refusal is raised as it came, the file never taken for gone",
        [@"DssHarness.Core\Git\GitClient.Listing.cs|there.All"] = "each path asked through There, LookedFiles.IsFileOrRaise: one whose look failed, or past an untold place, leaves the filter false, so git's refusal is raised as it came, the file never taken for gone",
        [@"DssHarness.Core\Git\GitLockFile.cs|held.KindOf"] = "a held directory's entry looked up through its handle, which walks no link and raises no untold place",
        [@"DssHarness.Core\Hosts\HoldAwakeRegistry.cs|HostOutages.UnreportedIn"] = "reads the exception it is given, and nothing on the disk",
        [@"DssHarness.Core\Hosts\HoldAwakeRegistry.cs|holds.Count"] = "counts the holds' tasks that failed, in memory",
        [@"DssHarness.Core\Hosts\HostAddressResolver.cs|trimmed.Contains"] = "a host name's text read as text",
        [@"DssHarness.Core\Hosts\HostAddressResolver.cs|trimmed.EndsWith"] = "a host name's text read as text",
        [@"DssHarness.Core\Hosts\HostConnector.cs|ArgumentNullException.ThrowIfNull"] = "a null check of the exception given",
        [@"DssHarness.Core\Hosts\HostConnector.cs|HostOutages.UnreportedIn"] = "reads the exception it is given, and nothing on the disk",
        [@"DssHarness.Core\Hosts\HostInspector.cs|HostOutages.LeftLost"] = "reads the tries kept in memory, and nothing on the disk",
        [@"DssHarness.Core\Hosts\HostInspector.cs|HostOutages.UnreportedIn"] = "reads the exception it is given, and nothing on the disk",
        [@"DssHarness.Core\Hosts\HostInspector.cs|HostConnector.Unreached"] = "reads the exception it is given, and nothing on the disk",
        [@"DssHarness.Core\Mutations\ArmTestRunner.cs|FileHolds.HeldElsewhere"] = "reads the refusal's own code (and, on Windows, which processes hold the file), never walks a path",
        [@"DssHarness.Core\Orchestration\Flow\FlowCoordinator.cs|FlowAdvice.OfFailure"] = AdviceOfAFailure,
        [@"DssHarness.Core\Orchestration\Flow\Runners\BuildOutputsReader.cs|FlowAdvice.OfFailure"] = AdviceOfAFailure,
        [@"DssHarness.Core\Orchestration\Flow\Runners\AdvisorRunner.cs|FlowAdvice.OfFailure"] = AdviceOfAFailure,
        [@"DssHarness.Core\Orchestration\Flow\WorkflowExportService.cs|WorkflowResolution.CouldNotRun"] = "reads the failure it is given, and nothing on the disk",
        [@"DssHarness.Core\Orchestration\Flow\WorkflowRemoteFetcher.cs|WorkflowGitFetch.Unreached"] = "reads the failure it is given, and nothing on the disk",
        [@"DssHarness.Core\Orchestration\Flow\WorkflowResolver.cs|WorkflowResolution.RefusesTheSource"] = "reads the refusal it is given, and nothing on the disk",
        [@"DssHarness.Core\Processes\UnplacedStarts.cs|Equals"] = "compares two names as text",
        [@"DssHarness.Core\Repository\CommittedHarness.cs|TemporaryBeside.Ending"] = "what the put raised read for what ended it (TemporaryBeside.Ending): a test of the exception it is given, and nothing on the disk",
        [@"DssHarness.Core\Runs\BuildDirectoryRemoval.cs|_fileSystem.StandsAtNameOrUnlooked"] = "LookedFiles.StandsAtNameOrUnlooked: one raising an untold place leaves the filter false, so what kept the aside from moving is raised as it came, the aside never taken for gone",
        [@"DssHarness.Core\Runs\LegRunService.cs|check.Restarts.On"] = RestartsMadeInMemory,
        [@"DssHarness.Core\Runs\RemoteLegRunner.cs|restarts.On"] = RestartsMadeInMemory,
        [@"DssHarness.Core\SetUps\LegSetUps.cs|SetUpCauses.Reads"] = CauseRead,
        [@"DssHarness.Core\SetUps\SetUpService.cs|SetUpCauses.Reads"] = CauseRead,
        [@"DssHarness.Core\SetUps\SetUpService.cs|ReferenceEquals"] = "compares two references",
        [@"DssHarness.Core\Sync\SyncService.cs|SyncPieces.Unanswered"] = "reads the failure it is given and the stop asked, and nothing on the disk",
        [@"DssHarness.Core\Testing\Shards\CypressShards.cs|PlatformNames.Same"] = "compares two names of a system as words, in memory",
        [@"DssHarness.Core\Testing\KeptOnFailure.cs|TemporaryBeside.Ending"] = "what the put raised read for what ended it (TemporaryBeside.Ending): a test of the exception it is given, and nothing on the disk",
        [@"DssHarness.Core\Tools\ToolProvisionService.cs|HostOutages.UnreportedIn"] = "reads the exception it is given, and nothing on the disk",
        [@"DssHarness.Core\Tools\ToolProvisionService.cs|HostConnector.Unreached"] = "reads the exception it is given, and nothing on the disk",
        [@"DssHarness.Core\Worktrees\HostCopyRemover.cs|CopyLeft.KeptBy"] = "weighs what a removal of workers answered, in memory, and nothing on the disk",
        [@"DssHarness.Core\Worktrees\AgentRepositories.cs|_gitClient.DeletionBegan"] = "MadeTrees.DeletionBegan: a record that cannot be read tells of no deletion, so git's failure is raised as it came, which is what the asking met, the directory never taken for one being deleted",
        [@"DssHarness.Core\Worktrees\AgentRepositories.cs|WorktreeInspector.HoldsOwnGitOrUnlooked"] = "LookedFiles.KindAtName: what stands at the name, through no walk that raises an untold place, one whose look failed taken for still there, so git's failure is raised as it came, the directory never taken for gone",
        [@"DssHarness.Core\Git\GitClient.Merge.cs|HarnessExit.Failed"] = "reads an exit code",
        [@"DssHarness.Core\Orchestration\AgentFold.cs|HarnessExit.Failed"] = "reads an exit code",
        [@"DssHarness.Core\Orchestration\AgentService.cs|HarnessExit.Failed"] = "reads an exit code",
        [@"DssHarness.Core\Orchestration\AgentWorktrees.cs|HarnessExit.Failed"] = "reads an exit code",
        [@"DssHarness.Core\Orchestration\Flow\OwnTakeOut.cs|HarnessExit.Failed"] = "reads an exit code",
        [@"DssHarness.Core\Orchestration\Flow\KeptCopy.cs|HarnessExit.Failed"] = "reads an exit code",
        [@"DssHarness.Core\Orchestration\Flow\RerunTree.cs|HarnessExit.Failed"] = "reads an exit code",
        [@"DssHarness.Core\Orchestration\TreeAfter.cs|HarnessExit.Failed"] = "reads an exit code",
        [@"DssHarness.Core\Orchestration\TwoChanges.cs|HarnessExit.Failed"] = "reads an exit code",
        [@"DssHarness.Core\Sync\SyncService.cs|HarnessExit.Failed"] = "reads an exit code",
        [@"DssHarness.Core\Worktrees\WorktreeService.cs|HarnessExit.Failed"] = "reads an exit code",
        [@"DssHarness.Core\Execution\MachineWideFile.cs|ClaimLeftException.Alone"] = "a test of the cause the refusal it is given carries, and nothing on the disk",
        [@"DssHarness.Core\Orchestration\AgentService.cs|RunLock.Unread"] = "a test of the refusal it is given - whether each part is a lock file that could not be read - and nothing on the disk",
        [@"DssHarness.Core\FileSystem\HeldDirectory.cs|KindOf"] = "a held directory's entry looked up through its handle, which walks no link and raises no untold place",
        [@"DssHarness.Core\Orchestration\Flow\FlowService.cs|OrchestratorGoneException.Is"] = "a test of the type of the cause the exception it is given carries, and nothing on the disk",
        [@"DssHarness.Core\Orchestration\AgentService.cs|OrchestratorGoneException.Is"] = "a test of the type of the cause the exception it is given carries, and nothing on the disk",
        [@"DssHarness.Core\Worktrees\WorktreeInspector.cs|FileHolds.HeldElsewhere"] = "reads the refusal's own code (and, on Windows, which processes hold the file), never walks a path",
        [@"DssHarness.Core\Runs\CleanService.cs|Verdicts.ForFailure"] = "reads what the failure it is given comes to as a verdict (LegVerdict.ForFailure), a reading of the exception alone, and nothing on the disk",
        [@"DssHarness.Core\Sync\SyncPieces.cs|HostOutages.UnreportedIn"] = "a test of the refusal it is given - its code and what it carries - and nothing on the disk",
    };

    /// <summary>
    /// Every catch of the tool that takes an untold place, by <c>{file relative to src}|{Type}.{Member}#{n}</c> - the n-th
    /// such catch of its member, a constructor named as its type - with what it hands what it caught to; and every call a
    /// catch filter makes, or a helper one calls, that is neither on what the filter caught or declares, nor
    /// <c>KnownCauses</c>', nor a helper of its file, by <c>{file}|{callee as spelt}</c>; every condition that spells
    /// out a rule of <c>KnownCauses</c> (<see cref="SpeltOut"/>); and every member the sources declare, by
    /// <c>{Type}.{Member}</c>, the type its own name, nested or not (<see cref="DeclaredIn"/>).
    /// </summary>
    private static (SortedDictionary<string, IReadOnlySet<string>> Taken, SortedSet<string> Called, SortedSet<string> Spelt, HashSet<string> Declared) CatchesOfTheTool()
    {
        var taken = new SortedDictionary<string, IReadOnlySet<string>>(StringComparer.Ordinal);
        var called = new SortedSet<string>(StringComparer.Ordinal);
        var spelt = new SortedSet<string>(StringComparer.Ordinal);
        var declared = new HashSet<string>(StringComparer.Ordinal);

        foreach (var (relative, lines) in SourcesUnderSrc())
        {
            var root = CSharpSyntaxTree.ParseText(string.Join('\n', lines)).GetRoot(TestContext.Current.CancellationToken);
            var file = new SourceFile(relative, root);
            var counted = new Dictionary<string, int>(StringComparer.Ordinal);
            SpeltOut(relative, root, spelt);
            declared.UnionWith(DeclaredIn(root));

            foreach (var caught in root.DescendantNodes().OfType<CatchClauseSyntax>())
            {
                if (caught.Filter is { } filter)
                {
                    file.CallsIn(filter.FilterExpression, [.. Named(caught)], called);
                }

                if (TakesUntold(caught, file))
                {
                    var member = $"{relative}|{TypeOf(caught)}.{MemberOf(caught)}";
                    var n = counted[member] = counted.GetValueOrDefault(member) + 1;
                    taken[$"{member}#{n}"] = file.Handed(caught);
                }
            }
        }

        return (taken, called, spelt, declared);
    }

    /// <summary>
    /// Every member <paramref name="root"/> declares, by <c>{Type}.{Member}</c>: its methods, properties, fields, events,
    /// nested types and a record's or a primary constructor's parameters, and an enum's members.
    /// </summary>
    private static IEnumerable<string> DeclaredIn(SyntaxNode root)
        => root.DescendantNodes().OfType<BaseTypeDeclarationSyntax>().SelectMany(type => (type switch
        {
            TypeDeclarationSyntax typed => typed.Members.SelectMany(MembersNamed).Concat(typed.ParameterList?.Parameters.Select(parameter => parameter.Identifier.ValueText) ?? []),
            EnumDeclarationSyntax listed => listed.Members.Select(member => member.Identifier.ValueText),
            _ => [],
        }).Select(member => $"{type.Identifier.ValueText}.{member}"));

    /// <summary>The names <paramref name="member"/> declares: one, a field's or an event's each, or none.</summary>
    private static IEnumerable<string> MembersNamed(MemberDeclarationSyntax member)
        => member switch
        {
            MethodDeclarationSyntax method => [method.Identifier.ValueText],
            PropertyDeclarationSyntax property => [property.Identifier.ValueText],
            EventDeclarationSyntax raised => [raised.Identifier.ValueText],
            BaseFieldDeclarationSyntax field => field.Declaration.Variables.Select(variable => variable.Identifier.ValueText),
            BaseTypeDeclarationSyntax nested => [nested.Identifier.ValueText],
            DelegateDeclarationSyntax called => [called.Identifier.ValueText],
            _ => [],
        };

    /// <summary>
    /// Each owner <paramref name="why"/> names in parentheses as <c>Type.Member</c> - two names, the type's capitalised,
    /// and nothing else between the parentheses.
    /// </summary>
    private static IEnumerable<string> OwnersNamed(string why)
    {
        for (var open = why.IndexOf('(', StringComparison.Ordinal); open >= 0; open = why.IndexOf('(', open + 1))
        {
            var close = why.IndexOf(')', open);

            if (close < 0)
            {
                yield break;
            }

            var named = why[(open + 1)..close];

            if (named.Split('.') is [var type, var member] && SyntaxFacts.IsValidIdentifier(type) && SyntaxFacts.IsValidIdentifier(member) && char.IsUpper(type[0]))
            {
                yield return named;
            }
        }
    }

    /// <summary>The members that own a rule <see cref="SpeltOut"/> holds, which spell it, as nothing else may.</summary>
    private static readonly HashSet<string> RuleOwners = new(StringComparer.Ordinal)
    {
        @"DssHarness.Core\Results\KnownCauses.cs|KnownCauses.FileFailure",
        @"DssHarness.Core\Results\KnownCauses.cs|KnownCauses.FileFailureOrUntoldPlace",
        @"DssHarness.Core\Results\KnownCauses.cs|KnownCauses.Unplaced",
        @"DssHarness.Core\Results\KnownCauses.cs|KnownCauses.UnplacedOrPlace",
        @"DssHarness.Core\Results\KnownCauses.cs|KnownCauses.UnplacedCode",
    };

    /// <summary>
    /// Each condition in <paramref name="root"/> that spells out a rule <c>KnownCauses</c> owns, into <paramref name="spelt"/>
    /// by <c>{file}|{Type}.{Member}: {the condition}</c>: one true of a subject for an <see cref="IOException"/> and an
    /// <see cref="UnauthorizedAccessException"/> alike - a file failure, <c>KnownCauses.FileFailure</c> - or for a file
    /// failure and an untold place alike - <c>KnownCauses.FileFailureOrUntoldPlace</c> - or for a failure no place made and
    /// a place its meaning names alike - <c>KnownCauses.UnplacedOrPlace</c>. A condition is an expression's alternatives
    /// (its <c>||</c>s, each a type tested, a pattern's alternatives, <c>KnownCauses.FileFailure</c> or
    /// <c>KnownCauses.Unplaced</c> asked, or <c>KnownCauses.Meaning</c> matched to a place it names) or a switch's arm, read
    /// by its subject; the rules' own members aside (<see cref="RuleOwners"/>). And each try whose
    /// catches of the two types take them alike (<see cref="TakesAFileFailureAlike"/>): a file failure spelt as two catches.
    /// And each choice of a refusal's own code, or <c>HarnessExit.CommandFailed</c> where what was caught is none - the code
    /// a failure no place made answers in, <c>KnownCauses.UnplacedCode</c>.
    /// </summary>
    private static void SpeltOut(string relative, SyntaxNode root, SortedSet<string> spelt)
    {
        foreach (var node in root.DescendantNodes())
        {
            if (node is TryStatementSyntax tried && TakesAFileFailureAlike(tried))
            {
                spelt.Add($"{relative}|{TypeOf(node)}.{MemberOf(node)}: its catches of IOException and UnauthorizedAccessException take them alike, which spells out KnownCauses.FileFailure; ask it");
            }

            if (node is ConditionalExpressionSyntax
                {
                    Condition: IsPatternExpressionSyntax { Pattern: DeclarationPatternSyntax { Designation: SingleVariableDesignationSyntax refused } declared },
                    WhenTrue: MemberAccessExpressionSyntax { Expression: IdentifierNameSyntax read, Name.Identifier.ValueText: "ExitCode" },
                    WhenFalse: var otherwise,
                }
                && Rightmost(declared.Type) == "HarnessException"
                && read.Identifier.ValueText == refused.Identifier.ValueText
                && Dotted(otherwise) is "HarnessExit.CommandFailed" or "Results.HarnessExit.CommandFailed"
                && $"{relative}|{TypeOf(node)}.{MemberOf(node)}" is var coded
                && !RuleOwners.Contains(coded))
            {
                spelt.Add($"{coded}: '{string.Join(' ', node.ToString().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))}' spells out KnownCauses.UnplacedCode; ask it");
            }

            IEnumerable<(string Subject, string Named)> alternatives = node switch
            {
                ExpressionSyntax test when Outermost(test) => Alternatives(test),
                SwitchExpressionArmSyntax arm => OrTypes(arm.Pattern).Select(type => (((SwitchExpressionSyntax)arm.Parent!).GoverningExpression.ToString(), type)),
                CasePatternSwitchLabelSyntax label => OrTypes(label.Pattern).Select(type => (((SwitchStatementSyntax)label.Parent!.Parent!).Expression.ToString(), type)),
                _ => [],
            };

            foreach (var named in alternatives.GroupBy(alternative => alternative.Subject, alternative => alternative.Named, StringComparer.Ordinal))
            {
                var both = named.Contains("IOException") && named.Contains("UnauthorizedAccessException");
                var owner = (both || named.Contains("FileFailure")) && named.Contains("UntoldPathException") ? "KnownCauses.FileFailureOrUntoldPlace"
                    : both ? "KnownCauses.FileFailure"
                    : named.Contains("Unplaced") && named.Contains("Place") ? "KnownCauses.UnplacedOrPlace"
                    : null;

                if (owner is not null && $"{relative}|{TypeOf(node)}.{MemberOf(node)}" is var where && !RuleOwners.Contains(where))
                {
                    spelt.Add($"{where}: '{string.Join(' ', node.ToString().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))}' spells out {owner}; ask it");
                }
            }
        }
    }

    /// <summary>
    /// Whether <paramref name="tried"/> has a catch of <see cref="IOException"/> and one of <see cref="UnauthorizedAccessException"/>
    /// that take what they caught alike - the same filter and the same body, but for the names they give it.
    /// </summary>
    private static bool TakesAFileFailureAlike(TryStatementSyntax tried)
    {
        var failed = tried.Catches.Where(caught => caught.Declaration is { } declared && Rightmost(declared.Type) == "IOException").Select(Taking).ToList();

        return tried.Catches.Any(caught => caught.Declaration is { } declared && Rightmost(declared.Type) == "UnauthorizedAccessException" && failed.Contains(Taking(caught)));
    }

    /// <summary>How <paramref name="caught"/> takes what it caught, by its filter's and its body's tokens: comments and spacing aside, the name it gives what it caught read as any other's.</summary>
    private static string Taking(CatchClauseSyntax caught)
    {
        var name = Named(caught).FirstOrDefault();
        SyntaxNode[] parts = caught.Filter is { } filter ? [filter, caught.Block] : [caught.Block];

        return string.Join(' ', parts.SelectMany(part => part.DescendantTokens()).Select(token => token.IsKind(SyntaxKind.IdentifierToken) && token.ValueText == name ? "(caught)" : token.ValueText));
    }

    /// <summary>Whether <paramref name="test"/> is a condition no <c>||</c> around it goes on: a whole one of its own.</summary>
    private static bool Outermost(ExpressionSyntax test)
        => test is BinaryExpressionSyntax { RawKind: (int)SyntaxKind.LogicalOrExpression or (int)SyntaxKind.IsExpression } or IsPatternExpressionSyntax
            && test.Ancestors().FirstOrDefault(above => above is not ParenthesizedExpressionSyntax)
                is not BinaryExpressionSyntax { RawKind: (int)SyntaxKind.LogicalOrExpression };

    /// <summary>
    /// The alternatives of <paramref name="test"/>, each by its subject as spelt and what it names: a type,
    /// <c>FileFailure</c> or <c>Unplaced</c> asked, or <c>Place</c> - its meaning matched to a place it names
    /// (<c>KnownCauses.Meaning(x) is { Untold: not null }</c>).
    /// </summary>
    private static IEnumerable<(string Subject, string Named)> Alternatives(ExpressionSyntax test)
        => test switch
        {
            ParenthesizedExpressionSyntax parenthesized => Alternatives(parenthesized.Expression),
            BinaryExpressionSyntax { RawKind: (int)SyntaxKind.LogicalOrExpression } either => [.. Alternatives(either.Left), .. Alternatives(either.Right)],
            BinaryExpressionSyntax { RawKind: (int)SyntaxKind.IsExpression, Right: TypeSyntax type } typed => [(typed.Left.ToString(), Rightmost(type))],
            IsPatternExpressionSyntax { Expression: InvocationExpressionSyntax { ArgumentList.Arguments: [var meant] } meaning, Pattern: RecursivePatternSyntax place }
                when Dotted(meaning.Expression) is { } reader && AsksKnownCauses(reader, "Meaning")
                    && place.PropertyPatternClause?.Subpatterns.Any(sub => string.Concat(sub.DescendantTokens().Select(token => token.ValueText)) == "Untold:notnull") == true
                => [(meant.Expression.ToString(), "Place")],
            IsPatternExpressionSyntax matched => OrTypes(matched.Pattern).Select(type => (matched.Expression.ToString(), type)),
            InvocationExpressionSyntax { ArgumentList.Arguments: [var only] } call
                when Dotted(call.Expression) is { } callee && AsksKnownCauses(callee, "FileFailure")
                => [(only.Expression.ToString(), "FileFailure")],
            InvocationExpressionSyntax { ArgumentList.Arguments: [var only] } call
                when Dotted(call.Expression) is { } callee && AsksKnownCauses(callee, "Unplaced")
                => [(only.Expression.ToString(), "Unplaced")],
            _ => [],
        };

    /// <summary>Whether <paramref name="callee"/>, a call's dotted name as spelt, asks <c>KnownCauses</c>' <paramref name="member"/>: bare, by its type, or by its namespace.</summary>
    private static bool AsksKnownCauses(string callee, string member)
        => callee == member || callee == $"KnownCauses.{member}" || callee.EndsWith($".KnownCauses.{member}", StringComparison.Ordinal);

    /// <summary>The types <paramref name="pattern"/> takes whole, through its alternatives; one it goes on into the properties of is none.</summary>
    private static IEnumerable<string> OrTypes(PatternSyntax pattern)
        => pattern switch
        {
            ParenthesizedPatternSyntax parenthesized => OrTypes(parenthesized.Pattern),
            BinaryPatternSyntax { RawKind: (int)SyntaxKind.OrPattern } either => [.. OrTypes(either.Left), .. OrTypes(either.Right)],
            TypePatternSyntax typed => [Rightmost(typed.Type)],
            DeclarationPatternSyntax declared => [Rightmost(declared.Type)],
            ConstantPatternSyntax { Expression: NameSyntax or MemberAccessExpressionSyntax } named => [Rightmost(named.Expression)],
            _ => [],
        };

    /// <summary>The name a catch gives what it caught, where it gives one.</summary>
    private static IEnumerable<string> Named(CatchClauseSyntax caught)
        => caught.Declaration?.Identifier.ValueText is { Length: > 0 } name ? [name] : [];

    /// <summary>
    /// Whether <paramref name="caught"/> takes an untold place: it names a type one is, or one that carries it, and neither
    /// its filter, nor an earlier catch of its try, nor a body that raises what it caught as it came lets every one through.
    /// </summary>
    private static bool TakesUntold(CatchClauseSyntax caught, SourceFile file)
    {
        if (!UntoldIs(caught.Declaration?.Type, untoldItself: true, carried: true))
        {
            return false;
        }

        var name = Named(caught).FirstOrDefault();

        if (caught.Filter is { } filter && file.Reading(filter.FilterExpression, name, []).Excludes)
        {
            return false;
        }

        var earlier = ((TryStatementSyntax)caught.Parent!).Catches.TakeWhile(other => other != caught);

        if (earlier.Any(other => UntoldIs(other.Declaration?.Type, untoldItself: true, carried: false)
            && (other.Filter is null || file.Reading(other.Filter.FilterExpression, Named(other).FirstOrDefault(), []).Includes)))
        {
            return false;
        }

        return !RaisedAsItCame(caught.Block);
    }

    /// <summary>
    /// Whether a catch of <paramref name="type"/> can take an untold place: none named or <see cref="Exception"/> - and, where
    /// <paramref name="untoldItself"/>, the untold place's own type; where <paramref name="carried"/>, a wrapper that carries
    /// one too (<see cref="AggregateException"/>, <see cref="System.Reflection.TargetInvocationException"/>,
    /// <see cref="TypeInitializationException"/>).
    /// </summary>
    private static bool UntoldIs(TypeSyntax? type, bool untoldItself, bool carried)
        => type is null
            || Rightmost(type) == "Exception"
            || (untoldItself && Rightmost(type) == "UntoldPathException")
            || (carried && Rightmost(type) is "AggregateException" or "TargetInvocationException" or "TypeInitializationException");

    /// <summary>Whether <paramref name="body"/> ends raising what it caught as it came, and nothing in it leaves the catch another way.</summary>
    private static bool RaisedAsItCame(BlockSyntax body)
        => body.Statements.LastOrDefault() is ThrowStatementSyntax { Expression: null }
            && !body.DescendantNodes().Any(node => node is ReturnStatementSyntax or BreakStatementSyntax or ContinueStatementSyntax or GotoStatementSyntax
                or YieldStatementSyntax or ThrowStatementSyntax { Expression: not null } or ThrowExpressionSyntax);

    /// <summary>
    /// What <paramref name="pattern"/>, matched against what an untold place means (<c>KnownCauses.Meaning</c>), reads
    /// of every one, as <see cref="SourceFile.Reading"/> says: each property it names is read - <c>Defect</c> false and
    /// <c>Untold</c> set for every untold place - and a pattern of any other form, or a property it cannot tell, neither.
    /// </summary>
    private static (bool Excludes, bool Includes) MeaningReading(PatternSyntax pattern)
    {
        if (pattern is not RecursivePatternSyntax { Type: null, PositionalPatternClause: null, PropertyPatternClause: { } clause })
        {
            return (false, false);
        }

        var (excludes, includes) = (false, true);

        foreach (var property in clause.Subpatterns)
        {
            var (propertyExcludes, propertyIncludes) = ((property.NameColon?.Name ?? property.ExpressionColon?.Expression) as IdentifierNameSyntax)?.Identifier.ValueText switch
            {
                "Defect" => property.Pattern switch
                {
                    ConstantPatternSyntax { Expression: LiteralExpressionSyntax { RawKind: (int)SyntaxKind.FalseLiteralExpression } } => (false, true),
                    ConstantPatternSyntax { Expression: LiteralExpressionSyntax { RawKind: (int)SyntaxKind.TrueLiteralExpression } } => (true, false),
                    _ => (false, false),
                },
                "Untold" => NotNullReading(property.Pattern),
                _ => (false, false),
            };

            (excludes, includes) = (excludes || propertyExcludes, includes && propertyIncludes);
        }

        return (excludes, includes);
    }

    /// <summary>
    /// What <paramref name="pattern"/>, matched against a value that is there for every untold place and says nothing more
    /// the row can read of it, reads of every one: <c>{ }</c> - with or without a name - and <c>not null</c> include each,
    /// <c>null</c> excludes each, and any other form, a property it names among them, neither, for the row cannot tell
    /// what that property holds.
    /// </summary>
    private static (bool Excludes, bool Includes) NotNullReading(PatternSyntax pattern)
        => pattern switch
        {
            RecursivePatternSyntax { Type: null, PositionalPatternClause: null, PropertyPatternClause.Subpatterns.Count: 0 }
                or UnaryPatternSyntax { Pattern: ConstantPatternSyntax { Expression: LiteralExpressionSyntax { RawKind: (int)SyntaxKind.NullLiteralExpression } } } => (false, true),
            ConstantPatternSyntax { Expression: LiteralExpressionSyntax { RawKind: (int)SyntaxKind.NullLiteralExpression } } => (true, false),
            _ => (false, false),
        };

    /// <summary>What <paramref name="pattern"/> reads of every untold place it is matched against, as <see cref="SourceFile.Reading"/> says.</summary>
    private static (bool Excludes, bool Includes) PatternReading(PatternSyntax pattern)
    {
        switch (pattern)
        {
            case ParenthesizedPatternSyntax parenthesized:
                return PatternReading(parenthesized.Pattern);
            case UnaryPatternSyntax negated:
                var (excludes, includes) = PatternReading(negated.Pattern);
                return (includes, excludes);
            case BinaryPatternSyntax { RawKind: (int)SyntaxKind.OrPattern } either:
                var (eitherExcludes, eitherIncludes) = PatternReading(either.Left);
                var (otherExcludes, otherIncludes) = PatternReading(either.Right);
                return (eitherExcludes && otherExcludes, eitherIncludes || otherIncludes);
            case BinaryPatternSyntax both:
                var (leftExcludes, leftIncludes) = PatternReading(both.Left);
                var (rightExcludes, rightIncludes) = PatternReading(both.Right);
                return (leftExcludes || rightExcludes, leftIncludes && rightIncludes);
            case TypePatternSyntax typed:
                return TypeReading(typed.Type, recursive: false);
            case DeclarationPatternSyntax declared:
                return TypeReading(declared.Type, recursive: false);
            case RecursivePatternSyntax { Type: { } type }:
                return TypeReading(type, recursive: true);
            case ConstantPatternSyntax { Expression: LiteralExpressionSyntax { RawKind: (int)SyntaxKind.NullLiteralExpression } }:
                return (true, false);
            case ConstantPatternSyntax { Expression: NameSyntax or MemberAccessExpressionSyntax } named:
                // A type's name in a pattern the parser cannot tell from a constant's: read as the type it names.
                return TypeReading(named.Expression, recursive: false);
            case VarPatternSyntax or DiscardPatternSyntax:
                return (false, true);
            default:
                return (false, false);
        }
    }

    /// <summary>
    /// What a match of the type <paramref name="type"/> names reads of every untold place: true for each where it is one an
    /// untold place is - unless the match goes on into its properties, which cannot be told - and false for each otherwise.
    /// </summary>
    private static (bool Excludes, bool Includes) TypeReading(ExpressionSyntax type, bool recursive)
        => Rightmost(type) is "UntoldPathException" or "Exception" or "Object" or "object"
            ? (false, !recursive)
            : (true, false);

    /// <summary>Whether <paramref name="call"/> calls <paramref name="owned"/> (<c>Owner.Member</c>, however qualified) on <paramref name="caught"/> alone.</summary>
    private static bool Calls(InvocationExpressionSyntax call, string owned, string caught)
        => Dotted(call.Expression) is { } called
            && (called == owned || called.EndsWith("." + owned, StringComparison.Ordinal))
            && call.ArgumentList.Arguments is [{ Expression: IdentifierNameSyntax argument }]
            && argument.Identifier.ValueText == caught;

    /// <summary>A name as its dotted parts spell it; <see langword="null"/> for an expression that is none.</summary>
    private static string? Dotted(ExpressionSyntax expression)
        => expression switch
        {
            IdentifierNameSyntax identifier => identifier.Identifier.ValueText,
            GenericNameSyntax generic => generic.Identifier.ValueText,
            ThisExpressionSyntax => "this",
            MemberAccessExpressionSyntax { RawKind: (int)SyntaxKind.SimpleMemberAccessExpression } access
                => Dotted(access.Expression) is { } owner ? $"{owner}.{access.Name.Identifier.ValueText}" : null,
            QualifiedNameSyntax qualified => Dotted(qualified.Left) is { } left ? $"{left}.{qualified.Right.Identifier.ValueText}" : null,
            AliasQualifiedNameSyntax aliased => aliased.Name.Identifier.ValueText,
            _ => null,
        };

    /// <summary>The last identifier of a type's or a name's spelling, its type arguments left out.</summary>
    private static string Rightmost(ExpressionSyntax type)
        => type switch
        {
            QualifiedNameSyntax qualified => qualified.Right.Identifier.ValueText,
            AliasQualifiedNameSyntax aliased => aliased.Name.Identifier.ValueText,
            SimpleNameSyntax simple => simple.Identifier.ValueText,
            MemberAccessExpressionSyntax access => access.Name.Identifier.ValueText,
            PredefinedTypeSyntax predefined => predefined.Keyword.ValueText,
            NullableTypeSyntax nullable => Rightmost(nullable.ElementType),
            _ => type.ToString(),
        };

    /// <summary>Whether <paramref name="node"/> names <paramref name="name"/> anywhere in it.</summary>
    private static bool Mentions(SyntaxNode node, string name)
        => node.DescendantNodesAndSelf().OfType<IdentifierNameSyntax>().Any(identifier => identifier.Identifier.ValueText == name);

    /// <summary>The type a catch or a condition is declared in, by its name.</summary>
    private static string TypeOf(SyntaxNode caught)
        => caught.Ancestors().OfType<BaseTypeDeclarationSyntax>().First().Identifier.ValueText;

    /// <summary>The member of its type a catch or a condition is in, by its name: a constructor's is its type's.</summary>
    private static string MemberOf(SyntaxNode caught)
        => caught.Ancestors().OfType<MemberDeclarationSyntax>().First() switch
        {
            MethodDeclarationSyntax method => method.Identifier.ValueText,
            ConstructorDeclarationSyntax constructor => constructor.Identifier.ValueText,
            PropertyDeclarationSyntax property => property.Identifier.ValueText,
            EventDeclarationSyntax declared => declared.Identifier.ValueText,
            BaseFieldDeclarationSyntax field => field.Declaration.Variables[0].Identifier.ValueText,
            OperatorDeclarationSyntax => "operator",
            DestructorDeclarationSyntax destructor => "~" + destructor.Identifier.ValueText,
            IndexerDeclarationSyntax => "this",
            var other => other.Kind().ToString(),
        };

    /// <summary>
    /// One source file as the row reads it: its helpers - each method and local function with a body, by name and how many
    /// parameters it takes, one spelt more than once that way read as none - each read once, however many catches ask it.
    /// </summary>
    private sealed class SourceFile
    {
        private readonly string _relative;
        private readonly Dictionary<(string Name, int Arity), (IReadOnlyList<string> Parameters, SyntaxNode Body)?> _helpers = [];
        private readonly Dictionary<(string Name, int Arity, int At), HashSet<string>> _handed = [];
        private readonly HashSet<(string Name, int Arity)> _read = [];

        public SourceFile(string relative, SyntaxNode root)
        {
            _relative = relative;

            foreach (var node in root.DescendantNodes())
            {
                (SyntaxToken Name, ParameterListSyntax Parameters, SyntaxNode? Body) declared = node switch
                {
                    MethodDeclarationSyntax method => (method.Identifier, method.ParameterList, (SyntaxNode?)method.Body ?? method.ExpressionBody?.Expression),
                    LocalFunctionStatementSyntax local => (local.Identifier, local.ParameterList, (SyntaxNode?)local.Body ?? local.ExpressionBody?.Expression),
                    _ => (default, null!, null),
                };

                if (declared.Body is null)
                {
                    continue;
                }

                var key = (declared.Name.ValueText, declared.Parameters.Parameters.Count);
                _helpers[key] = _helpers.ContainsKey(key)
                    ? null
                    : (declared.Parameters.Parameters.Select(parameter => parameter.Identifier.ValueText).ToList(), declared.Body);
            }
        }

        /// <summary>The helper <paramref name="call"/> calls, where it calls one of this file by its bare name.</summary>
        private (string Name, int Arity, IReadOnlyList<string> Parameters, SyntaxNode Body)? HelperOf(InvocationExpressionSyntax call)
            => call.Expression is IdentifierNameSyntax { Identifier.ValueText: var name }
                && _helpers.GetValueOrDefault((name, call.ArgumentList.Arguments.Count)) is { } helper
                    ? (name, call.ArgumentList.Arguments.Count, helper.Parameters, helper.Body)
                    : null;

        /// <summary>
        /// What <paramref name="caught"/> hands what it caught to: in its body and filter, each call given it (and each
        /// field or local it hands by reference), each field or local assigned it, or an element of one, a creation given it, a return or a throw
        /// of it, a member of it read, and the same of each name its filter's pattern declares off it - and, through a helper
        /// of this file given it, what the helper hands its parameter to. One that names no exception hands it to whatever its try handed the work to: each name its try's block names.
        /// </summary>
        public IReadOnlySet<string> Handed(CatchClauseSyntax caught)
        {
            var handed = new HashSet<string>(StringComparer.Ordinal);

            if (Named(caught).FirstOrDefault() is not { } name)
            {
                foreach (var node in ((TryStatementSyntax)caught.Parent!).Block.DescendantNodes().OfType<ExpressionSyntax>())
                {
                    if (Dotted(node) is { } named)
                    {
                        handed.Add(named);
                    }
                }

                return handed;
            }

            HandedIn(caught.Block, name, handed);

            if (caught.Filter is { } filter)
            {
                HandedIn(filter.FilterExpression, name, handed);

                // A name the filter's pattern declares off what was caught - the place an end carries, read off it - is
                // handed on as what was caught is.
                foreach (var declared in filter.FilterExpression.DescendantNodesAndSelf().OfType<IsPatternExpressionSyntax>()
                    .Where(matched => Mentions(matched.Expression, name))
                    .SelectMany(matched => matched.Pattern.DescendantNodesAndSelf().OfType<SingleVariableDesignationSyntax>()))
                {
                    HandedIn(caught.Block, declared.Identifier.ValueText, handed);
                }
            }

            return handed;
        }

        /// <summary>What <paramref name="node"/> hands <paramref name="name"/> to, into <paramref name="handed"/>.</summary>
        private void HandedIn(SyntaxNode node, string name, HashSet<string> handed)
        {
            foreach (var part in node.DescendantNodesAndSelf())
            {
                switch (part)
                {
                    case InvocationExpressionSyntax call when Mentions(call.ArgumentList, name) && !Tests(call, name):
                        if (Dotted(call.Expression) is { } callee)
                        {
                            handed.Add(callee);
                        }

                        foreach (var argument in call.ArgumentList.Arguments)
                        {
                            if (!argument.RefKindKeyword.IsKind(SyntaxKind.None) && Dotted(argument.Expression) is { } kept)
                            {
                                handed.Add(kept);
                            }
                        }

                        if (HelperOf(call) is { } helper)
                        {
                            for (var at = 0; at < call.ArgumentList.Arguments.Count; at++)
                            {
                                if (call.ArgumentList.Arguments[at].Expression is IdentifierNameSyntax { Identifier.ValueText: var given } && given == name)
                                {
                                    handed.UnionWith(HandedBy(helper, at));
                                }
                            }
                        }

                        break;
                    case BaseObjectCreationExpressionSyntax { ArgumentList: { } arguments } created when Mentions(arguments, name):
                        handed.Add(created is ObjectCreationExpressionSyntax typed ? $"new {Rightmost(typed.Type)}" : "new");
                        break;
                    case AssignmentExpressionSyntax assigned when Mentions(assigned.Right, name)
                        && Dotted(assigned.Left is ElementAccessExpressionSyntax { Expression: var table } ? table : assigned.Left) is { } kept:
                        handed.Add(kept);
                        break;
                    case ReturnStatementSyntax { Expression: { } returned } when Mentions(returned, name):
                        handed.Add("return");
                        break;
                    case ThrowStatementSyntax { Expression: { } thrown } when Mentions(thrown, name):
                        handed.Add("throw");
                        break;
                    case ThrowExpressionSyntax thrown when Mentions(thrown.Expression, name):
                        handed.Add("throw");
                        break;
                    case MemberAccessExpressionSyntax { Expression: IdentifierNameSyntax { Identifier.ValueText: var owner } } read
                        when owner == name && Dotted(read) is { } member:
                        handed.Add(member);
                        break;
                }
            }
        }

        /// <summary>
        /// Whether <paramref name="call"/> only tests <paramref name="name"/>, which receives nothing: a rule of
        /// <c>KnownCauses</c> a filter asks (<see cref="RuleOwners"/>, the one reading of a cancellation,
        /// <c>KnownCauses.Stop</c>, and the one rule of the end a catch may answer as its own, <c>KnownCauses.Answerable</c>), or a helper of this file whose body the row reads whole as one test of its parameter
        /// (<see cref="Reading"/> tells it false or true for every untold place).
        /// </summary>
        private bool Tests(InvocationExpressionSyntax call, string name)
            => RuleOwners.Any(owner => Calls(call, owner[(owner.IndexOf('|', StringComparison.Ordinal) + 1)..], name))
                || Calls(call, "KnownCauses.Stop", name)
                || Calls(call, "KnownCauses.Answerable", name)
                || (HelperOf(call) is { } helper
                    && ExpressionOf(helper.Body) is { } body
                    && call.ArgumentList.Arguments.Select(argument => (argument.Expression as IdentifierNameSyntax)?.Identifier.ValueText).ToList().IndexOf(name) is var at
                    && at >= 0
                    && at < helper.Parameters.Count
                    && Reading(body, helper.Parameters[at], [helper.Name]) is var (excludes, includes)
                    && (excludes || includes));

        /// <summary>What <paramref name="helper"/> hands its parameter at <paramref name="at"/> to: read once, a helper met again on its own way read as handing nothing more.</summary>
        private HashSet<string> HandedBy((string Name, int Arity, IReadOnlyList<string> Parameters, SyntaxNode Body) helper, int at)
        {
            var key = (helper.Name, helper.Arity, at);

            if (_handed.TryGetValue(key, out var known))
            {
                return known;
            }

            var handed = _handed[key] = new HashSet<string>(StringComparer.Ordinal);

            if (at < helper.Parameters.Count)
            {
                HandedIn(helper.Body, helper.Parameters[at], handed);
            }

            return handed;
        }

        /// <summary>
        /// What <paramref name="expression"/> reads for every untold place <paramref name="caught"/> holds: whether it is false
        /// for each (<c>Excludes</c>), and whether it is true for each (<c>Includes</c>) - neither where it cannot be told.
        /// </summary>
        public (bool Excludes, bool Includes) Reading(ExpressionSyntax expression, string? caught, HashSet<string> seen)
        {
            switch (expression)
            {
                case ParenthesizedExpressionSyntax parenthesized:
                    return Reading(parenthesized.Expression, caught, seen);
                case PrefixUnaryExpressionSyntax { RawKind: (int)SyntaxKind.LogicalNotExpression } negated:
                    var (excludes, includes) = Reading(negated.Operand, caught, seen);
                    return (includes, excludes);
                case BinaryExpressionSyntax { RawKind: (int)SyntaxKind.LogicalAndExpression } both:
                    var (leftExcludes, leftIncludes) = Reading(both.Left, caught, seen);
                    var (rightExcludes, rightIncludes) = Reading(both.Right, caught, seen);
                    return (leftExcludes || rightExcludes, leftIncludes && rightIncludes);
                case BinaryExpressionSyntax { RawKind: (int)SyntaxKind.LogicalOrExpression } either:
                    var (eitherExcludes, eitherIncludes) = Reading(either.Left, caught, seen);
                    var (otherExcludes, otherIncludes) = Reading(either.Right, caught, seen);
                    return (eitherExcludes && otherExcludes, eitherIncludes || otherIncludes);
                case BinaryExpressionSyntax { RawKind: (int)SyntaxKind.IsExpression, Left: IdentifierNameSyntax subject, Right: TypeSyntax type }
                    when caught is not null && subject.Identifier.ValueText == caught:
                    return TypeReading(type, recursive: false);
                case IsPatternExpressionSyntax { Expression: IdentifierNameSyntax subject } matched
                    when caught is not null && subject.Identifier.ValueText == caught:
                    return PatternReading(matched.Pattern);
                case IsPatternExpressionSyntax { Expression: InvocationExpressionSyntax refusal } matched
                    when caught is not null && (Calls(refusal, "KnownCauses.RefusalOfTheRun", caught) || Calls(refusal, "KnownCauses.RefusalBegun", caught)):
                    // An untold place is always a refusal of the run, never none - raised alone, the end it began as too - and
                    // what more of that refusal a pattern names, the row cannot tell.
                    return NotNullReading(matched.Pattern);
                case IsPatternExpressionSyntax { Expression: InvocationExpressionSyntax meaning } matched
                    when caught is not null && (Calls(meaning, "KnownCauses.Meaning", caught) || Calls(meaning, "KnownCauses.MeaningAmong", caught)):
                    // An untold place always means an end that carries it, never a defect: the one reader of the place an
                    // exception carries, and the one reader of several raised together, which reads a place raised by itself
                    // as that reader does.
                    return MeaningReading(matched.Pattern);
                case IsPatternExpressionSyntax { Expression: InvocationExpressionSyntax among } matched
                    when caught is not null && Calls(among, "KnownCauses.PlaceAmong", caught):
                    // An untold place is always the first place among what it was raised together as, never none.
                    return NotNullReading(matched.Pattern);
                case InvocationExpressionSyntax call when caught is not null && Calls(call, "KnownCauses.FileFailure", caught):
                    return (true, false);
                case InvocationExpressionSyntax call when caught is not null && Calls(call, "KnownCauses.Stopped", caught):
                    // An untold place is never a stop; one met beside a stop goes where that stop goes, as it was raised.
                    return (true, false);
                case InvocationExpressionSyntax call when caught is not null && Calls(call, "KnownCauses.StoppedWithoutDefect", caught):
                    // A stop that is no defect: an untold place is never one, and one met beside such a stop goes where it goes.
                    return (true, false);
                case InvocationExpressionSyntax call when caught is not null && Calls(call, "KnownCauses.StoppedWithNothingToSay", caught):
                    // A stop with neither a defect nor a place among it: never a place, nor one beside a stop.
                    return (true, false);
                case InvocationExpressionSyntax call when caught is not null && Calls(call, "KnownCauses.NothingToSay", caught):
                    // Neither a defect nor a place among what was raised: never a place, nor one beside anything.
                    return (true, false);
                case InvocationExpressionSyntax call when caught is not null && Calls(call, "KnownCauses.LeadsNowhere", caught):
                    // A cycle, or a text that is no path: never a place the walk could not see past.
                    return (true, false);
                case InvocationExpressionSyntax call when caught is not null && Calls(call, "KnownCauses.TheAskersPath", caught):
                    // A path that leads nowhere, text no platform expresses, a name the system takes no file by: never a
                    // place the walk could not see past.
                    return (true, false);
                case InvocationExpressionSyntax call when caught is not null && Calls(call, "KnownCauses.Unplaced", caught):
                    // A failure no place made: never a place, nor a refusal that carries one.
                    return (true, false);
                case InvocationExpressionSyntax call when caught is not null && Calls(call, "KnownCauses.Answerable", caught):
                    // An end of this tool's a catch may answer as its own: never an untold place, which is no end of that type.
                    return (true, false);
                case InvocationExpressionSyntax call when caught is not null && Calls(call, "KnownCauses.FileFailureOrUntoldPlace", caught):
                    return (false, true);
                case InvocationExpressionSyntax call when caught is not null && Calls(call, "KnownCauses.Stop", caught):
                    // An untold place is never a stop.
                    return (true, false);
                case InvocationExpressionSyntax call when caught is not null && Calls(call, "KnownCauses.UnplacedOrPlace", caught):
                    // A failure no place made or a place, each for the answer to say: every place taken.
                    return (false, true);
                case InvocationExpressionSyntax { ArgumentList.Arguments: [{ Expression: IdentifierNameSyntax subject }, { Expression: SimpleLambdaExpressionSyntax { Body: ExpressionSyntax kind } each }] } call
                    when caught is not null
                        && subject.Identifier.ValueText == caught
                        && Dotted(call.Expression) is { } callee
                        && AsksKnownCauses(callee, "EachIs"):
                    // An untold place is one of what it was raised together as, or what was raised: read as the kind asked of each reads it.
                    return Reading(kind, each.Parameter.Identifier.ValueText, seen);
                case InvocationExpressionSyntax call
                    when caught is not null
                        && HelperOf(call) is { } helper
                        && ExpressionOf(helper.Body) is { } body
                        && !seen.Contains(helper.Name)
                        && call.ArgumentList.Arguments.Select(argument => (argument.Expression as IdentifierNameSyntax)?.Identifier.ValueText).ToList().IndexOf(caught) is var at
                        && at >= 0
                        && at < helper.Parameters.Count:
                    // A helper of the file reads as its body does, the catch's exception its parameter's name.
                    return Reading(body, helper.Parameters[at], [.. seen, helper.Name]);
                default:
                    return (false, false);
            }
        }

        /// <summary>A helper's body read as one expression: its arrow's, or the one its block returns first; <see langword="null"/> for any other.</summary>
        private static ExpressionSyntax? ExpressionOf(SyntaxNode body)
            => body as ExpressionSyntax ?? ((body as BlockSyntax)?.Statements.FirstOrDefault() as ReturnStatementSyntax)?.Expression;

        /// <summary>
        /// Each call <paramref name="filter"/> makes that is neither on what it may name (<paramref name="own"/>: what the
        /// catch caught, a helper's parameters, and what the filter itself declares - a pattern's variable, a lambda's
        /// parameter), nor <c>KnownCauses</c>', nor <c>nameof</c>, nor a helper of this file - whose own calls are read the
        /// same way, once - into <paramref name="called"/>, by <c>{file}|{callee as spelt}</c>.
        /// </summary>
        public void CallsIn(SyntaxNode filter, HashSet<string> own, SortedSet<string> called)
        {
            own.UnionWith(filter.DescendantNodes().OfType<SingleVariableDesignationSyntax>().Select(designation => designation.Identifier.ValueText));
            own.UnionWith(filter.DescendantNodes().OfType<ParameterSyntax>().Select(parameter => parameter.Identifier.ValueText));

            foreach (var call in filter.DescendantNodesAndSelf().OfType<InvocationExpressionSyntax>())
            {
                var dotted = Dotted(call.Expression);

                if (dotted is "nameof"
                    || dotted?.StartsWith("KnownCauses.", StringComparison.Ordinal) == true
                    || dotted?.Contains(".KnownCauses.", StringComparison.Ordinal) == true
                    || (dotted?.Contains('.', StringComparison.Ordinal) == true && own.Contains(dotted[..dotted.IndexOf('.', StringComparison.Ordinal)])))
                {
                    continue;
                }

                if (HelperOf(call) is { } helper)
                {
                    if (_read.Add((helper.Name, helper.Arity)))
                    {
                        CallsIn(helper.Body, [.. helper.Parameters], called);
                    }

                    continue;
                }

                called.Add($"{_relative}|{dotted ?? (call.Expression as MemberAccessExpressionSyntax)?.Name.Identifier.ValueText ?? call.Expression.ToString()}");
            }
        }
    }
}
