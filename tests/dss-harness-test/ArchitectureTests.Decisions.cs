using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace DssHarness.Tests;

public sealed partial class ArchitectureTests
{
    /// <summary>The gate every decision of a run's engine passes: the session goes no further, and the two rules that hold it among theirs.</summary>
    private static readonly string[] DecisionGate = ["EndsHere", "StartsNothing", "GivesNothingNow"];

    /// <summary>The deciding methods that ask the gate themselves, so whatever calls one need not.</summary>
    private static readonly string[] GatedDecisions =
    [
        "ApplyAnswer", "FinishTheChange", "HandleFailureNow", "MaybeSettle", "DecideAt", "RunTheReportersAgain", "DecideWhatFollows",
    ];

    /// <summary>The deciding methods that do not: each decides something of the run whenever it is called, so each of its callers asks the gate, or says below why it need not.</summary>
    private static readonly string[] Decisions =
    [
        "ApplyPolicy", "ApplyRedirect", "Carry", "CarryTheStop", "CarryWhatWasHeld", "Decide", "DecideRedirect", "DecideRedirectOf", "DecideTheThen",
        "DrainPendingFixes", "EndAtTheDecision", "EndGroup", "EndGroups", "EndLoop", "FixOf", "FixUnlessItStands", "GiveAFixOfItsOwn", "GiveUpWhatNothingPlans", "GiveWhatItsNameIsOwed", "GoOnFromTheRecovery",
        "InstantiateEachScope", "Iterate", "RaiseFor", "RaiseOwedIssues", "RaisePlanner", "RunTheReporterAgain", "SettleEnding", "SettleNamedIssues",
        "SettleUpdates", "SettleWhatTurned", "TakeRecovery", "TakeRecoveryOf", "TakeTheFixThatWaited",
    ];

    /// <summary>Why each method that calls one of <see cref="Decisions"/> without asking the gate need not.</summary>
    private static readonly Dictionary<string, string> UngatedDeciders = new(StringComparer.Ordinal)
    {
        ["AnswerLoopBound"] = AnAnswersChange,
        ["AnswerRecoveryBound"] = AnAnswersChange,
        ["AnswerVisitBound"] = AnAnswersChange,
        ["CarryTheFix"] = AnAnswersChange,
        ["Retry"] = AnAnswersChange,
        ["MendWhatWasNotLeft"] = "Retry alone calls it, part of an answer's change",
        ["SettleWhereNoneIsRaised"] = AnAnswersChange,
        ["Apply"] = AFailuresDecision,
        ["ApplyPolicy"] = AFailuresDecision,
        ["RaiseFor"] = AFailuresDecision,
        ["TakeRecovery"] = AFailuresDecision,
        ["SettleEnding"] = "MaybeSettle asks the gate, and what it settles is made whole",
        ["DecideRedirect"] = "SettleEnding's, whose caller asked the gate",
        ["FinishTheDecision"] = ALoopsTurn,
        ["FixUnlessItStands"] = "AfterTheTriage asks the gate before each, and so does whatever calls GiveWhatItsNameIsOwed",
        ["Follow"] = ALoopsTurn,
        ["GoOnPast"] = ALoopsTurn,
        ["DecideTheThen"] = "SettleUpdates asks the gate before each update's turn",
        ["GiveAFixOfItsOwn"] = "GiveWhatItsNameIsOwed alone calls it",
        ["GiveWhatItsNameIsOwed"] = "SettleWhatTurned alone calls it, and asks the gate before each",
        ["GoOnFromTheRecovery"] = "End asks the gate, and a session's start has met no failed write: what it writes is held",
        ["RunTheReporterAgain"] = "RunTheReportersAgain asks the gate before each",
        ["TakeTheFixThatWaited"] = "DrainPendingFixes asks the gate before each",
        ["TakeAnswer"] = "what waits beside the asking step is carried only where ApplyAnswer, which asks the gate, carried the answer out",
        ["DrawTheCheckAgain"] = "one draw's decision, of a round that asks the gate before each draw",
        ["HasItsTestsRunFirst"] = "the walk that admits asks the gate before each step it takes up",
        ["CheckThatOpensARoundRaises"] = "the check's own answer, its update written before its planner is raised, which the resume raises from it",
        ["AmendmentHandedOver"] = "a person's amendment, taken as its change begins",
        ["ApplyTheChange"] = "a person's changed answer, whose update is written as its change begins",
        ["SessionAsync"] = AtTheStart,
    };

    /// <summary>
    /// A step is sent back for its issues in one place, which names no issue: only <c>RunTheReportersAgain</c> calls
    /// <c>RunTheReporterAgain</c>, it takes nothing, and what it looks at is every step an issue of which turned - so nothing that
    /// settles an issue has a step to remember. Red where one settles an issue and says itself which step waited.
    /// </summary>
    [Fact]
    public void AStepIsSentBackForItsIssues_InOnePlace_WhateverSettledThem()
    {
        var methods = SourcesUnderSrc()
            .Where(source => Path.GetFileName(source.Relative.Replace('\\', '/')).StartsWith("FlowCoordinator", StringComparison.Ordinal))
            .SelectMany(source => CSharpSyntaxTree.ParseText(string.Join('\n', source.Lines)).GetRoot(TestContext.Current.CancellationToken).DescendantNodes().OfType<MethodDeclarationSyntax>())
            .ToList();

        Assert.Equal(["RunTheReportersAgain"], Calling("RunTheReporterAgain"));
        Assert.Equal(["RunTheReportersAgain"], Calling("TakeWhatStoppedTurned"));
        Assert.Equal(["DecideWhatFollows", "End", "GoOnWhereTheRunStood"], Calling("RunTheReportersAgain"));
        Assert.Empty(Assert.Single(methods, method => method.Identifier.ValueText == "RunTheReportersAgain").ParameterList.Parameters);

        IEnumerable<string> Calling(string name)
            => methods.Where(method => method.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(call => call.Expression is IdentifierNameSyntax called && called.Identifier.ValueText == name))
                .Select(method => method.Identifier.ValueText)
                .Distinct(StringComparer.Ordinal)
                .Order(StringComparer.Ordinal);
    }

    private const string AnAnswersChange = "part of an answer's change, which ApplyAnswer begins only where the answer is written";
    private const string AFailuresDecision = "part of a failure's or an ending's decision, begun where the gate was asked and made whole";
    private const string ALoopsTurn = "part of a loop's turn, which DecideAt or the round of EndGroups begins";
    private const string AtTheStart = "a session's start, whose writes are held: none has failed";

    /// <summary>
    /// Nothing of a run is decided on a change the disk does not hold, by one gate (<c>FlowCoordinator.EndsHere</c>): every
    /// method of the engine that calls one that decides asks it, or is listed with why it need not, and each that asks it for
    /// its callers does - so a new place that decides names itself here. Read from the engine's sources as the compiler's parser
    /// reads them.
    /// </summary>
    [Fact]
    public void EveryPlaceThatDecidesOfARun_AsksWhetherTheDiskHoldsTheChange_OrIsListedWithWhyItNeedNot()
    {
        var methods = SourcesUnderSrc()
            .Where(source => Path.GetFileName(source.Relative.Replace('\\', '/')).StartsWith("FlowCoordinator", StringComparison.Ordinal))
            .SelectMany(source => CSharpSyntaxTree.ParseText(string.Join('\n', source.Lines)).GetRoot(TestContext.Current.CancellationToken)
                .DescendantNodes()
                .OfType<MethodDeclarationSyntax>()
                .Where(method => method.Parent is ClassDeclarationSyntax { Identifier.ValueText: "FlowCoordinator" }))
            .ToList();
        var named = methods.Select(method => method.Identifier.ValueText).ToHashSet(StringComparer.Ordinal);

        Assert.Equal([], Decisions.Concat(GatedDecisions).Except(named, StringComparer.Ordinal));

        bool Asks(MethodDeclarationSyntax method) => method.DescendantNodes().OfType<IdentifierNameSyntax>().Any(name => DecisionGate.Contains(name.Identifier.ValueText, StringComparer.Ordinal));

        Assert.Empty(methods.Where(method => GatedDecisions.Contains(method.Identifier.ValueText, StringComparer.Ordinal) && !Asks(method)).Select(method => method.Identifier.ValueText));

        var ungated = methods
            .Where(method => !Asks(method) && method.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(call => call.Expression is IdentifierNameSyntax called && Decisions.Contains(called.Identifier.ValueText, StringComparer.Ordinal)))
            .Select(method => method.Identifier.ValueText)
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal);

        Assert.Equal(UngatedDeciders.Keys.Order(StringComparer.Ordinal), ungated);
    }
}
