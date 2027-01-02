using System.Text.Json.Nodes;
using DssHarness.Core.Execution;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Results;
using DssHarness.Core.Testing.Affected;

namespace DssHarness.Tests;

/// <summary>
/// The older failures that do not block a work item, as the engine reports them of its proof: one issue for each cause, whatever differs from one run of it to the next.
/// </summary>
public sealed class OlderRedsTests
{
    private const string Record = "steps/verify/proof.json";

    /// <summary>What a failure says without what differs from run to run; words alone stay as they are.</summary>
    /// <param name="message">What it says.</param>
    /// <param name="told">What is left.</param>
    [Theory]
    [InlineData("expected 12, got 204", "expected #, got #")]
    [InlineData(@"no file D:\a b\x.txt at /tmp/y/z", "no file <path> <path> at <path>")]
    [InlineData("no file 'D:\\a b\\x.txt' there", "no file '<path>' there")]
    [InlineData("no key 'timeout' in 'a 12'", "no key 'timeout' in 'a #'")]
    [InlineData("the user's own can't be read", "the user's own can't be read")]
    [InlineData("run 3f2504e0-4f89-11d3-9a0c-0305e82c3301 failed", "run # failed")]
    [InlineData("commit 6d40c33ed of add", "commit # of add")]
    [InlineData("a 'b", "a 'b")]
    [InlineData("first\r\nsecond 2", "first\nsecond #")]
    [InlineData("", "")]
    public void WhatAFailureSays_IsTheSameForEveryRunOfIt(string message, string told) => Assert.Equal(told, OlderReds.Told(message));

    /// <summary>
    /// Tests that fail with the same words at the same place are one issue, on whichever leg; the same words at another place, or other words at
    /// that place, are another. It names each of its tests, blocks nothing, and says what the engine proved.
    /// </summary>
    [Fact]
    public void RedTestsOfOneCause_AreOneIssue_ThatNamesEachOfThem()
    {
        var issues = OlderReds.Of(
            Proof(("win", [Test("Links.A"), Test("Links.B"), Test("Rates.C")]), ("linux", [Test("Links.A"), Test("Rates.D")])),
            [
                Line("win", Failure("Links.A", "link 'x1' failed: denied", "tests/Links.cs", 59), Failure("Links.B", "link 'x3' failed: denied", "tests/Links.cs", 61), Failure("Rates.C", "link 'x9' failed: denied", "tests/Rates.cs", 3)),
                Line("linux", Failure("Links.A", "link 'x2' failed: denied", "tests/Links.cs", 59), Failure("Rates.D", "expected 1, got 2", "tests/Rates.cs", 3)),
            ],
            Record);

        Assert.Equal(["link 'x#' failed: denied", "link 'x#' failed: denied", "expected #, got #"], issues.Select(issue => issue.Title));
        Assert.Equal(["tests/Links.cs", "tests/Rates.cs", "tests/Rates.cs"], issues.Select(issue => issue.Where));
        Assert.Equal([new FlowRedTest("win", "Links.A", "Links"), new FlowRedTest("win", "Links.B", "Links"), new FlowRedTest("linux", "Links.A", "Links")], issues[0].Shown!);
        Assert.All(issues, issue => Assert.Equal((true, false), (issue.IsProved, issue.Blocks)));
        Assert.Contains(Record, issues[0].Evidence, StringComparison.Ordinal);
    }

    /// <summary>
    /// Only what is red without the item's changes, blocks nothing and is no other work item's is an older problem; one that another item may have broken is told so, and is not proved.
    /// </summary>
    /// <param name="kind">What the proof found.</param>
    /// <param name="proved">Whether the issue is proved; null where there is none.</param>
    [Theory]
    [InlineData("before", true)]
    [InlineData("own", null)]
    [InlineData("changing", null)]
    [InlineData("untold", null)]
    [InlineData("named", null)]
    [InlineData("owned", null)]
    [InlineData("needed", null)]
    [InlineData("notNeeded", true)]
    [InlineData("untoldCandidate", false)]
    [InlineData("selectedUnknown", false)]
    public void OnlyARedTestThatIsNoWorkItems_IsAnOlderProblem(string kind, bool? proved)
    {
        FlowProofTest With(string verdict) => Test("Rates.C") with { Candidates = [new("i2", "work item 'two'", verdict, "why", Known: true, "red", "red")] };
        var test = kind switch
        {
            "before" => Test("Rates.C"),
            "named" => Test("Rates.C") with { Named = true },
            "owned" => Test("Rates.C") with { Owner = "i2" },
            "needed" => With(FlowProofCandidateVerdicts.Needed),
            "notNeeded" => With(FlowProofCandidateVerdicts.NotNeeded),
            "untoldCandidate" => With(FlowProofVerdicts.Untold),
            "selectedUnknown" => Test("Rates.C") with { SelectedUnknown = true },
            _ => Test("Rates.C") with { Verdict = kind },
        };

        var issues = OlderReds.Of(Proof(("win", [test])), [Line("win", Failure("Rates.C", "wrong", "tests/Rates.cs", 3))], Record);

        Assert.Equal(proved is null ? [] : [proved.Value], issues.Select(issue => issue.IsProved));
    }

    /// <summary>A cause is proved only where each of its tests is: one that another item may have broken leaves the whole to be looked at on the base commit. Quoted words that differ are two causes.</summary>
    [Fact]
    public void ACauseIsProved_OnlyWhereEachOfItsTestsIs_AndOtherQuotedWordsAreAnother()
    {
        var line = Line("win", Failure("Rates.A", "no key 'host'", "tests/Rates.cs", 3), Failure("Rates.B", "no key 'host'", "tests/Rates.cs", 3), Failure("Rates.C", "no key 'port'", "tests/Rates.cs", 3));

        var issues = OlderReds.Of(Proof(("win", [Test("Rates.A"), Test("Rates.B") with { SelectedUnknown = true }, Test("Rates.C")])), [line], Record);

        Assert.Equal([(2, false), (1, true)], issues.Select(issue => (issue.Shown!.Count, issue.IsProved)));
        Assert.Contains("of 1 test(s) it is not known", issues[0].Evidence, StringComparison.Ordinal);
    }

    /// <summary>The step's output says of each red test which older problem it is of, and that is read back with the test.</summary>
    [Fact]
    public void TheOutput_SaysWhichProblemEachRedTestIsOf()
    {
        var output = new JsonObject { ["red"] = new JsonArray(new JsonObject { ["leg"] = "win", ["tests"] = new JsonArray(new JsonObject { ["test"] = "Rates.C", ["unit"] = "Rates" }, new JsonObject { ["test"] = "Rates.Own", ["unit"] = "Rates" }) }) };
        var issues = OlderReds.Of(Proof(("win", [Test("Rates.C")])), [Line("win", Failure("Rates.C", "wrong", "tests/Rates.cs", 3))], Record);

        OlderReds.Tell(output, issues);

        var read = Assert.Single(FlowOlderFailure.CausesIn(output));
        Assert.Equal(("win", "Rates.C", "Rates", new FlowRedCause("wrong", "tests/Rates.cs")), (read.Leg, read.Where, read.Unit, read.Cause));
        Assert.Null(output["red"]![0]!["tests"]![1]![OlderReds.CauseMember]);
    }

    /// <summary>A proof that did not end, or that is of no work item, shows no older problem; a test whose run says nothing of why is an issue of its own.</summary>
    [Fact]
    public void AProofThatDidNotEnd_ShowsNone_AndATestThatSaysNothing_IsItsOwn()
    {
        var proof = Proof(("win", [Test("Rates.C"), Test("Rates.D")]));

        Assert.Empty(OlderReds.Of(proof with { Ended = false }, [], Record));
        Assert.Empty(OlderReds.Of(proof with { Item = null }, [], Record));
        Assert.Equal(2, OlderReds.Of(proof, [], Record).Select(issue => issue.Key()).Distinct().Count());
    }

    /// <summary>A leg's failures are found by the id its reports give and by class and name, each with its place in the digest.</summary>
    [Fact]
    public void ALegsFailures_AreFoundByEachName_WithTheirPlaceInTheDigest()
    {
        var named = LegFailures.ByName(Line("win", new TestFailure("trx", "id-1", Name: "C", Class: "Rates"), Failure("Rates.C", "wrong", "tests/Rates.cs", 3)));

        Assert.Equal([0, 1], named["Rates.C"].Select(found => found.Index));
        Assert.Equal([0], named["id-1"].Select(found => found.Index));
        Assert.Empty(LegFailures.ByName(null));
    }

    private static FlowProofTest Test(string name)
        => new(name, name[..name.IndexOf('.', StringComparison.Ordinal)], FlowProofVerdicts.Before, null, "red without the item's changes, twice", new FlowProofRuns(AgainOutcomes.Red, AgainOutcomes.Red, AgainOutcomes.Red, AgainOutcomes.Red));

    private static FlowProof Proof(params (string Leg, FlowProofTest[] Tests)[] legs)
        => new(FlowProof.CurrentSchema, "verify", 1, "i1", [.. legs.Select(leg => new FlowProofLeg(leg.Leg, leg.Tests, null) { Told = true })]) { Ended = true };

    private static TestFailure Failure(string id, string message, string file, int line) => new("trx", id, Message: message, File: file, Line: line);

    private static LedgerLine Line(string leg, params TestFailure[] failures)
        => new(leg, LegVerdict.Failed, TimeSpan.Zero, string.Empty, false, [], TimeSpan.Zero, TimeSpan.Zero, null, []) { Digest = ResultDigest.Of([], failures, []) };
}
