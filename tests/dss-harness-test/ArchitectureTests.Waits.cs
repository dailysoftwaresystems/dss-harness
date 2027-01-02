using DssHarness.Core.Hosts;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace DssHarness.Tests;

public sealed partial class ArchitectureTests
{
    /// <summary>
    /// The members that take the CLI where it was built, which reads or loads it and starts nothing: started there it keeps its records and locks in the machine
    /// user's own folder, which no variable moves, and every run of theirs reads what the row wrote. Every other member takes the one on trial.
    /// </summary>
    private static readonly string[] TakeTheBuiltCli =
    [
        "ArchitectureTests.Waits|NoTestStartsTheCliWhereItWasBuilt",
        "ArchitectureTests|CoreTypesTheCommandLineReferences",
        "ArchitectureTests|TheCommandLine_ReferencesNoContainer",
        "CliEndToEndTests|ABuildHandedToAHost_LeavesTheReleasesRecordsAsTheyAre_AndReadsTheMachinesSettings",
        "CliRunner|BuiltAssemblyPath",
        "CliRunner|LaidOnTrial",
        "CliRunner|LocateCliAssembly",
        "CliRunner|Trials",
        "HarnessReadVerbsTests|Commands",
        "TestMatrixTests|TheSuite_NamesTheCliByWhereItLiesFromItself",
    ];

    [Fact]
    public void NoTestStartsTheCliWhereItWasBuilt()
    {
        var found = new SortedSet<string>(StringComparer.Ordinal);

        foreach (var file in Directory.EnumerateFiles(Path.Combine(Prose.RepositoryRoot(), "tests", "dss-harness-test"), "*.cs"))
        {
            var text = File.ReadAllText(file);

            if (!text.Contains("BuiltAssemblyPath", StringComparison.Ordinal) && !text.Contains("DssHarnessCliPath", StringComparison.Ordinal))
            {
                continue;
            }

            foreach (var token in CSharpSyntaxTree.ParseText(text, cancellationToken: TestContext.Current.CancellationToken).GetRoot(TestContext.Current.CancellationToken).DescendantTokens())
            {
                if (token.ValueText is "BuiltAssemblyPath" or "DssHarnessCliPath")
                {
                    var member = token.Parent!.AncestorsAndSelf().OfType<MemberDeclarationSyntax>().First();
                    found.Add($"{Path.GetFileNameWithoutExtension(file)}|{(member as MethodDeclarationSyntax)?.Identifier.ValueText ?? (member as PropertyDeclarationSyntax)?.Identifier.ValueText ?? member.Kind().ToString()}");
                }
            }
        }

        Assert.Equal(TakeTheBuiltCli.Order(StringComparer.Ordinal), found);
        Assert.NotNull(OwnBuildPlace.TrialAccountOf(CliRunner.CliAssemblyPath));
        Assert.Equal(Path.GetDirectoryName(CliRunner.CliAssemblyPath), Path.GetDirectoryName(OwnBuildPlace.TrialAccountOf(CliRunner.CliAssemblyPath)));
        Assert.Equal(Path.GetDirectoryName(CliRunner.CliAssemblyPath), Path.GetDirectoryName(CliRunner.CliProgram));
    }

    /// <summary>
    /// A row waits for the event itself (<see cref="TestWaits"/>, or a task given <see cref="TestBound.Hang"/>), never for a
    /// time: a machine that is slow passes any time a row is written with, and the row is then red, or sees nothing, for no
    /// fault. The waits by a time that stand are each named here by its member, with how many there are and why no event does.
    /// </summary>
    [Fact]
    public void NoTestWaitsByATime_ButThoseThatSayWhy()
    {
        var directory = Path.Combine(Prose.RepositoryRoot(), "tests", "dss-harness-test");
        var found = new SortedDictionary<string, int>(StringComparer.Ordinal);

        foreach (var file in Directory.EnumerateFiles(directory, "*.cs"))
        {
            var text = File.ReadAllText(file);

            if (!TimedWaiters.Any(waiter => text.Contains(waiter, StringComparison.Ordinal)))
            {
                continue;
            }

            foreach (var member in TimedWaits(text))
            {
                var key = $"{Path.GetFileNameWithoutExtension(file)}|{member}";
                found[key] = found.GetValueOrDefault(key) + 1;
            }
        }

        var said = WaitsByATime.SelectMany(reason => reason.Value.Select(wait => (Key: wait.Member, wait.Count))).ToList();

        Assert.Equal(said.Count, said.Select(wait => wait.Key).Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(
            said.OrderBy(wait => wait.Key, StringComparer.Ordinal).Select(wait => $"{wait.Key} {wait.Count}"),
            found.Select(wait => $"{wait.Key} {wait.Value}"));
    }

    /// <summary>What <see cref="NoTestWaitsByATime_ButThoseThatSayWhy"/> reads as a wait by a time, and what it does not.</summary>
    [Theory]
    [InlineData(true, "await Task.Delay(200, token);")]
    [InlineData(true, "await Task.Delay(TimeSpan.FromSeconds(1));")]
    [InlineData(true, "await Task.WhenAny(come, Task.Delay(after));")]
    [InlineData(true, "Thread.Sleep(1);")]
    [InlineData(true, "SpinWait.SpinUntil(() => come.IsCompleted, TimeSpan.FromSeconds(2));")]
    [InlineData(true, "await come.WaitAsync(TimeSpan.FromSeconds(30), token);")]
    [InlineData(true, "come.Wait(500);")]
    [InlineData(true, "Assert.False(come?.Wait(TimeSpan.FromMilliseconds(500), token));")]
    [InlineData(true, "other.Join(TimeSpan.FromMinutes(2));")]
    [InlineData(true, "stop.CancelAfter(TimeSpan.FromSeconds(60));")]
    [InlineData(true, "using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(60));")]
    [InlineData(true, "using CancellationTokenSource stop = new(TimeSpan.FromSeconds(5));")]
    [InlineData(true, "await come.WaitAsync(Quick);")]
    [InlineData(true, "var soon = 500; come.Wait(soon);")]
    [InlineData(true, "await Task.Delay(options.Timeout);")]
    [InlineData(false, "CancellationTokenSource stop = new();")]
    [InlineData(false, "await come.WaitAsync(Given);")]
    [InlineData(false, "await Task.Delay(Timeout.Infinite, token);")]
    [InlineData(false, "await Task.Delay(Timeout.InfiniteTimeSpan, token);")]
    [InlineData(false, "await Task.Delay(TimeSpan.FromMinutes(5), clock, token);")]
    [InlineData(false, "await Task.Delay(pause, this, token);")]
    [InlineData(true, "await Task.Delay(pause, this.Token);")]
    [InlineData(false, "await Task.Delay(TestBound.Hang.Span, token);")]
    [InlineData(false, "await Task.Delay(Bound.Span, token);")]
    [InlineData(false, "using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(60), clock);")]
    [InlineData(false, "await come.WaitAsync(TestBound.Hang, token);")]
    [InlineData(false, "await come.WaitAsync(Bound, token);")]
    [InlineData(false, "await come.WaitAsync(token);")]
    [InlineData(false, "mutex.WaitOne(0);")]
    [InlineData(false, "var text = \"await Task.Delay(200, token);\";")]
    [InlineData(false, "var lines = string.Join('\\n', texts);")]
    public void AWaitByATime_IsReadAsOne(bool read, string line)
        => Assert.Equal(read ? ["M"] : Array.Empty<string>(), TimedWaits($"class C {{ static readonly TimeSpan Quick = TimeSpan.FromSeconds(5); static readonly TimeSpan Given = Read(); void M() {{ {line} }} }}"));

    /// <summary>The words one of which stands in every wait <see cref="TimedWaits"/> names.</summary>
    private static readonly string[] TimedWaiters = ["Delay(", "Sleep(", "SpinUntil(", "WaitAsync(", "Wait(", "WaitOne(", "WaitForExit(", "Join(", "CancelAfter(", nameof(CancellationTokenSource)];

    /// <summary>
    /// The member each wait by a time in <paramref name="source"/> stands in: a delay or a sleep of any time but one without
    /// end, the tests' own bound's, or a clock's of the row's; and any other wait given a time spelt where it is given, or in the same
    /// file, where the name it is given by is declared. A time from anywhere else is not seen.
    /// </summary>
    private static List<string> TimedWaits(string source)
    {
        var root = CSharpSyntaxTree.ParseText(source, cancellationToken: TestContext.Current.CancellationToken).GetRoot(TestContext.Current.CancellationToken);
        var times = root.DescendantNodes().OfType<VariableDeclaratorSyntax>().Where(declared => IsTime(declared.Initializer?.Value)).Select(declared => declared.Identifier.ValueText).ToHashSet(StringComparer.Ordinal);

        return [.. root.DescendantNodes().Where(node => node switch
        {
            InvocationExpressionSyntax call => ByATime(CalledIn(call), call.ArgumentList.Arguments),
            ObjectCreationExpressionSyntax { ArgumentList.Arguments: [var given, ..] } made => Rightmost(made.Type) == nameof(CancellationTokenSource) && Spelt(given) && !OnAClock(made.ArgumentList!.Arguments),
            ImplicitObjectCreationExpressionSyntax { ArgumentList.Arguments: [var given, ..], Parent.Parent.Parent: VariableDeclarationSyntax { Type: var type } } made
                => Rightmost(type) == nameof(CancellationTokenSource) && Spelt(given) && !OnAClock(made.ArgumentList.Arguments),
            _ => false,
        }).Select(MemberOf)];

        static string CalledIn(InvocationExpressionSyntax call) => call.Expression switch
        {
            MemberAccessExpressionSyntax { Expression: var on, Name.Identifier.ValueText: var name } => name is "Delay" or "Sleep" or "SpinUntil" ? $"{Rightmost(on)}.{name}" : name,
            MemberBindingExpressionSyntax bound => bound.Name.Identifier.ValueText,
            _ => string.Empty,
        };

        bool ByATime(string called, SeparatedSyntaxList<ArgumentSyntax> given) => called switch
        {
            "Task.Delay" or "Thread.Sleep" => !Endless(given[0]) && !OnAClock(given),
            "SpinWait.SpinUntil" => given.Count > 1,
            "WaitAsync" or "Wait" or "WaitOne" or "WaitForExit" or "Join" or "CancelAfter" => given.Count > 0 && Spelt(given[0]),
            _ => false,
        };

        // Without end, or as long as a bound of the tests', which a row that meets it fails by.
        static bool Endless(ArgumentSyntax given)
            => given.DescendantNodesAndSelf().OfType<MemberAccessExpressionSyntax>().Any(access => Rightmost(access.Expression) == nameof(Timeout) && access.Name.Identifier.ValueText.StartsWith(nameof(Timeout.Infinite), StringComparison.Ordinal))
            || Mentions(given, nameof(TestBound))
            || given.Expression is MemberAccessExpressionSyntax { Expression: IdentifierNameSyntax { Identifier.ValueText: var bound }, Name.Identifier.ValueText: nameof(TestBound.Span) } && bound.EndsWith("Bound", StringComparison.Ordinal);

        // Timed by a clock the row moves itself: one named so, or the clock whose own member waits, for a delay takes nothing else that could be `this`.
        static bool OnAClock(SeparatedSyntaxList<ArgumentSyntax> given)
            => given.Count > 1 && (given[1].Expression is ThisExpressionSyntax || (given[1].Expression is IdentifierNameSyntax { Identifier.ValueText: var name } && name.EndsWith("clock", StringComparison.OrdinalIgnoreCase)));

        // A number but none at all, which asks and does not wait; a span made of one; or the name of one the file declares.
        bool Spelt(ArgumentSyntax given)
            => IsTime(given.Expression) || (given.Expression is IdentifierNameSyntax { Identifier.ValueText: var name } && times.Contains(name));

        static bool IsTime(ExpressionSyntax? given) => given switch
        {
            LiteralExpressionSyntax number => number.IsKind(SyntaxKind.NumericLiteralExpression) && number.Token.ValueText != "0",
            InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax { Expression: var on, Name.Identifier.ValueText: var name } } => Rightmost(on) == nameof(TimeSpan) && name.StartsWith("From", StringComparison.Ordinal),
            _ => false,
        };
    }

    /// <summary>The waits by a time that stand, by why no event is waited for: <c>file|member</c>, and how many it holds.</summary>
    private static readonly Dictionary<string, (string Member, int Count)[]> WaitsByATime = new(StringComparer.Ordinal)
    {
        ["a child the rows start, or a stand-in for one: how long it lives or looks is what the row asks of it, and no row waits by it"] =
        [
            ("CommandInterruptsTests|InterruptedAsync", 1),
            ("CommandInterruptsTests|InterruptedOnceAsync", 1),
            ("FakeClaude|Once", 1),
            ("FakeClaude|Run", 2),
            ("QuietProcessRunner|RunAsync", 1),
            ("TestChild|CloseInputThenSleep", 2),
            ("TestChild|DenyTerminate", 1),
            ("TestChild|InterruptOwnConsole", 1),
            ("TestChild|NoteTermAndSleep", 1),
            ("TestChild|OwnGroupAndSleep", 1),
            ("TestChild|OwnGroupNoteTermAndSleep", 1),
            ("TestChild|OwnSessionAndSleep", 1),
            ("TestChild|ReadLinesFor", 2),
            ("TestChild|RefuseAndSleep", 1),
            ("TestChild|SayPidAndSleep", 1),
            ("TestChild|SayWaitSay", 1),
            ("TestChild|Sleep", 1),
            ("TestChild|SpawnGrandchild", 1),
            ("TestChild|SpawnHolder", 2),
            ("TestChild|SpawnLateHolder", 2),
            ("TestChild|SpawnOrphanAndSleep", 1),
            ("TestChild|SpawnOrphanHolder", 1),
            ("TestChild|SpawnZombieAndSleep", 1),
            ("TestChild|Stream", 1),
            ("TestChild|Until", 1),
            ("TestChild|WatchProcess", 1),
        ],
        ["a reader on a thread of its own, which goes on until it is stopped: the time is how often it reads the clock or the heap, and no row waits by it"] =
        [
            ("ClockWatch|ClockWatch", 1),
            ("HeapWatch|Read", 1),
        ],
        ["the owners of a wait, which look again after it, and what counts a run's quiet by its passes"] =
        [
            ("FlowOlderFailuresTests|SessionAsync", 1),
            ("HostCopiesTests|FindHeld", 1),
            ("LearnedProcess|AwaitGone", 1),
            ("RandomIssues|SessionAsync", 1),
            ("ShareListener|StartAsync", 1),
            ("TestBound|Until", 1),
            ("TestBound|UntilAsync", 1),
        ],
        ["that nothing came: the system tells this process of a visitor a moment after it answered him, and nothing marks that no more will be told"] =
        [
            ("ShareListener|HeardAsync", 1),
        ],
        ["a row run by hand against the real program or the network, whose times are what it records"] =
        [
            ("ClaudeCodeProbeTests|AnswerUntilResultAsync", 1),
            ("ClaudeCodeProbeTests|DisposeAsync", 3),
            ("ClaudeCodeProbeTests|TheHostGone_IsRecordedOnEveryChannel", 1),
            ("ClaudeCodeProbeTests|TheScenario_IsRecordedOnEveryChannel", 2),
            ("ClaudeCodeProbeTests|UntilAsync", 1),
            ("WebSearchLiveTests|ASource_AnswersARealQuery", 1),
        ],
        ["shows that something does not come while it may not: nothing tells of what does not happen, and a slow machine makes the row see less, never fail"] =
        [
            ("FlowCoordinatorTests|AnAttemptThatWritesConfig_HoldsTheMainTree_AndSpendsNoRetry", 1),
            ("ImplementationFlowTests|ALaterRoundsItems_AreAuditedBeforeTheyAreBuilt_AndJudgedByTheSelfAuditThatReadTheAudit", 1),
            ("ProcessRunnerTests|AChildsTimeLimit_StandsStill_WhileItsRunIsHeld", 1),
            ("AgentRunnerTests|AReaderThatStopsEarly_LeavesTheRunToFinishAlone_AndItsFailureIsSeenTo", 1),
            ("AnchorRegistryServiceTests|TheRegistryLock_WaitsWhileTheHolderLives", 1),
            ("ClaudeCodeProtocolTests|Dispose", 2),
            ("CleanServiceTests|ALegCopyACleanRemoves_IsMovedAsideWhileItsOwnLockIsHeldOff", 1),
            ("CliEndToEndTests|AHold_OutlivesTheAgentThatStartedIt_AndEndsWhenItIsEnded", 1),
            ("CliEndToEndTests|ALegAHostRunsForAnotherMachine_AsksItsSlotsUnderTheRunThatSentIt_SoAWaitBehindThatRunsLegsIsNotCounted", 1),
            ("ContainExecTests|TheStep_SaysNothingOnItsChannel_UntilItHearsItsConnectionTaken", 1),
            ("FileSystemWatcherKindTests|ADirectoryThatIsNotThere_IsRefused_AndTheOneBeforeItIsNoLongerWatched", 1),
            ("FlowResumeTests|AResumeBesideAQuestionOwingItsRecommendation_SeeksIt_AndOneBesideItThenIsRefused", 1),
            ("FlowServiceTests|AnAmendmentGivenAsAnEngineClaimsTheRun_IsDecidedInTheSectionTheClaimIsMadeIn", 1),
            ("HostAgentServiceTests|Run_LeavesTheCommandRunning_WhileTheInputStaysOpen", 1),
            ("HostCopiesTests|ACopyBeingRemoved_IsMovedAsideWhileNoRunCanTakeIt", 1),
            ("HostCopiesTests|ALegCopyADeletionRemoves_IsMovedAsideWhileNoRunCanTakeIt_WhatARunThenMakesThereStaying", 1),
            ("HostCopiesTests|HostCopies_WaitsWhileTheHolderLives", 1),
            ("KeepAwakeTests|AStoppedRunsKeepAwake_IsWaitedForUntilItEnds", 1),
            ("MachineWideFileTests|MachineWideFile_WaitsWhileTheHolderLives", 1),
            ("ProcessRunnerTests|TheLinesOfOneRead_AreHandedOnTogether_NeverPartedByALineOfTheOtherStream", 1),
            ("RemoteWorkflowUseTests|TheCachesLockHeldByAnother_IsWaitedFor_AndTheUseRecordedOnceItIsReleased", 1),
            ("RunLockTests|ARunAskingForALock_WaitsForWhatIsDoneWhileNothingHoldsIt", 1),
            ("RunStopTests|EndingWhereItStands_NeverEndsAProcessThatTookTheRecordedId", 1),
        ],
        ["a double that takes its time over what it is asked, so that a call let in beside it, or one that would not wait for it, is seen: a slow machine only makes it longer"] =
        [
            ("AgentRunnerTests|AppendFlushed", 1),
            ("AgentToolRuntimeTests|ReadAsync", 1),
            ("CSharpGeneratorRunsTests|RunAsync", 1),
            ("ClaudeCodeClientTests|CallsSentTogether_RunInTheOrderTheyWereSent", 1),
            ("ClaudeCodeClientTests|SendAsync", 1),
            ("CodeGraphContractTests|Concurrent_Fails_OnAnAnswerSharedStateSpoils", 1),
            ("CodebaseGraphServiceTests|SyncsAskedAtOnce_WaitForEachOther", 1),
            ("CodebaseGraphServiceTests|SyncsOfOneView_WaitForEachOther_AndOfDifferentViews_RunSideBySide", 1),
            ("ConnectionLivenessTests|OverHttp11_ASlowAnswerIsReadWhole_AndOneWhoseSocketGoesIsCut", 1),
            ("ContainExecTests|OutputAfterTheChildEnds_IsReadToEof", 1),
            ("EventHarnessOutputTests|Emit", 1),
            ("HostAgentServiceTests|ACommandPastItsPointOfNoReturn_IsGivenItsOwnTimeToFinish_OnceCancelled", 1),
            ("HostAgentServiceTests|ARunAskedToSetUp_IsGivenTheTimeToBringItsSetUpsDown_OnceCancelled", 1),
            ("HollowedMountsTests|KindOf", 1),
            ("LegAdmissionTests|ManyLegsAskingAtOnce_NeverRunMoreThanTheSlots", 2),
            ("LegRunServiceTests|ASetUpComesDownWhole_HoweverLongAfterTheInterruptionTheLegLetsGo", 1),
            ("MutationLegRunnerTests|TwoWorkers_ShareOneControlOfTheirBinary", 1),
            ("WorktreeRemovalTests|ARemovalStillRunningAsItIsInterrupted_GoesOnToItsEnd", 1),
            ("WorktreeRemovalTests|AnInterruptedForcedRemoval_GoesOnToItsEnd", 1),
            ("WorktreeServiceTests|WorkPastItsPointOfNoReturn_Finishes", 1),
        ],
        ["goes on at another moment, however soon: the product's own wait between two looks, a program let go of while it is tried, the system's late word of what was done before, or the next tick of the clock files are stamped by, which nothing outside it tells of"] =
        [
            ("BuildServiceTests|ARoomExactlyAtItsFloor_StopsNothing", 1),
            ("ImplementationFlowTests|AnswerTakenAsync", 1),
            ("BuildServiceTests|ARoomThatCannotBeRead_IsSaidOnce_AndStopsNoBuild", 1),
            ("ClaudeApiProviderTests|ASilentStream_IsLeftWhenItsRequestIs", 1),
            ("ContainExecTests|AProgramBeingWritten_StartedThroughTheStep_IsStartedOnceItIsNot", 1),
            ("InputFingerprintTests|AFileReplacedByItsOwnBytesAndTime_StillCounts_WhereTheWatchCanBeToldOfEarlierWrites", 1),
            ("InputWatchTests|AfterAsync", 1),
            ("ProcessAdmissionTests|CommandAsync", 1),
            ("ProcessAdmissionTests|HereAsync", 1),
            ("ProcessAdmissionTests|InADistributionAsync", 1),
            ("ProcessRunnerTests|RunAsync_StartsAProgramStillHeldForWriting_OnceItIsLetGo", 1),
            ("UnwindingTests|BindAsync", 1),
            ("UnwindingTests|BindVersionAsync", 1),
            ("UnwindingTests|HoldingAsync", 1),
        ],
    };
}
