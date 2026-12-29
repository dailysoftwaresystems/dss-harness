using DssHarness.Core.Anchors;
using DssHarness.Core.Ci;
using DssHarness.Core.Execution;
using DssHarness.Core.Git;
using DssHarness.Core.Hosts;
using DssHarness.Core.Legs;
using DssHarness.Core.Mutations;
using DssHarness.Core.Results;
using DssHarness.Core.Runs;
using DssHarness.Core.Tools;


namespace DssHarness.Tests;

/// <summary>
/// The exit-code contract is a promise to callers, and the parts of it that are
/// conventions rather than types are pinned here so they become build failures.
/// </summary>
public sealed class ExitCodeContractTests
{
    [Fact]
    public void SharedCodes_NeverIntrudeOnThePerCommandRange()
    {
        // Codes 1-9 belong to individual commands (see VerifyGitStatus), all but 3, unmeasured, which every command
        // shares (LegExit.InputsMoved). A shared code landing there would silently collide with a command's own contract,
        // and HarnessExit.All is built by reflection, so a new constant joins the
        // shared set without anyone deciding it should.
        foreach (var description in HarnessExit.All)
        {
            Assert.True(
                description.Code == 0 || description.Code >= 10 || (description.Code, description.Name) == (LegExit.InputsMoved, nameof(LegExit.InputsMoved)),
                $"{description.Name} = {description.Code} intrudes on the per-command range 1-9");
        }
    }

    [Fact]
    public void SharedCodes_AreUnique()
    {
        var duplicates = HarnessExit.All
            .GroupBy(description => description.Code)
            .Where(group => group.Count() > 1)
            .Select(group => $"{group.Key}: {string.Join(", ", group.Select(d => d.Name))}")
            .ToList();

        Assert.Empty(duplicates);
    }

    [Fact]
    public void EverySharedCode_IsExplained()
    {
        foreach (var description in HarnessExit.All)
        {
            Assert.False(
                string.IsNullOrWhiteSpace(description.Explanation),
                $"{description.Name} has no explanation, so 'help exit-codes' shows a blank line");
        }
    }

    [Fact]
    public void SuccessIsZero_Everywhere()
    {
        Assert.Equal(0, HarnessExit.Success);
        Assert.Equal(0, (int)VerifyGitStatus.Success);
    }

    [Fact]
    public void PerCommandCodes_StayInsideTheirRange()
    {
        foreach (var status in Enum.GetValues<VerifyGitStatus>())
        {
            var value = (int)status;
            Assert.True(value is >= 0 and <= 9, $"{status} = {value} is outside the per-command range");
        }

        Assert.InRange(AnchorExit.Findings, 1, 9);
        Assert.InRange(LegsExit.Unavailable, 1, 9);
        Assert.InRange(ToolsExit.NotProvisioned, 1, 9);
        Assert.InRange(CiExit.LegRed, 1, 9);
        Assert.InRange(CiExit.MatrixDidNotRun, 1, 9);
        Assert.InRange(LegExit.InputsMoved, 1, 9);
        Assert.InRange(LegExit.Contended, 1, 9);
        Assert.InRange(LegExit.Unwitnessed, 1, 9);
        Assert.InRange(LegExit.LogHeld, 1, 9);
        Assert.InRange(LegExit.NotAdmitted, 1, 9);
        Assert.InRange(LegExit.Violated, 1, 9);
        Assert.InRange(LegExit.Survived, 1, 9);
        Assert.InRange(LegExit.Unattributed, 1, 9);
    }

    [Fact]
    public void EveryLegVerdict_MapsToACodeThatSaysWhatToDoNext()
    {
        // The whole reason the leg commands have a contract of their own: a reader who cannot tell
        // which of these fired cannot pick the remedy, and four of them call for four different ones.
        Assert.Equal(LegExit.InputsMoved, Verdicts.ExitCodeFor(LegVerdict.InputsMoved));
        Assert.Equal(LegExit.InputsMoved, Verdicts.ExitCodeFor(LegVerdict.Unmeasured));
        Assert.Equal(LegExit.Contended, Verdicts.ExitCodeFor(LegVerdict.Contended));
        Assert.Equal(LegExit.Unwitnessed, Verdicts.ExitCodeFor(LegVerdict.Unwitnessed));
        Assert.Equal(LegExit.LogHeld, Verdicts.ExitCodeFor(LegVerdict.LogHeld));
        Assert.Equal(LegExit.NotAdmitted, Verdicts.ExitCodeFor(LegVerdict.NotAdmitted));
        Assert.Equal(LegExit.Violated, Verdicts.ExitCodeFor(LegVerdict.Violated));
        Assert.Equal(LegExit.Survived, Verdicts.ExitCodeFor(LegVerdict.Survived));
        Assert.Equal(LegExit.Unattributed, Verdicts.ExitCodeFor(LegVerdict.Unattributed));

        // And the four that reuse a shared code, because their remedy is the shared one: the harness that could not do
        // its work here for a file it met exits as any command such a failure ends does.
        Assert.Equal(HarnessExit.CommandFailed, Verdicts.ExitCodeFor(LegVerdict.Failed));
        Assert.Equal(HarnessExit.FileFailed, Verdicts.ExitCodeFor(LegVerdict.FileFailed));
        Assert.Equal(HarnessExit.Refused, Verdicts.ExitCodeFor(LegVerdict.RefusedLocked));
        Assert.Equal(HarnessExit.InternalError, Verdicts.ExitCodeFor(LegVerdict.Poisoned));
    }

    /// <summary>
    /// Work that failed as it was done - a program the harness ran reporting failure (20), or a file the harness met
    /// failing (16) - is one question with one answer (HarnessExit.Failed), which every reader that takes a failure for an
    /// answer of its own asks, so a file failure said in its own code is taken there as git's failing is; a refusal, a stop,
    /// a defect, an unfinished run and success are none. Red where either failure is left out, or another code let in.
    /// </summary>
    [Theory]
    [InlineData(HarnessExit.CommandFailed, true)]
    [InlineData(HarnessExit.FileFailed, true)]
    [InlineData(HarnessExit.Success, false)]
    [InlineData(HarnessExit.Refused, false)]
    [InlineData(HarnessExit.ToolMissing, false)]
    [InlineData(HarnessExit.Incomplete, false)]
    [InlineData(HarnessExit.InternalError, false)]
    [InlineData(HarnessExit.Cancelled, false)]
    public void WorkThatFailedAsItWasDone_IsAProgramsFailureOrAFilesAlone(int exitCode, bool failed)
    {
        Assert.Equal(failed, HarnessExit.Failed(exitCode));
    }

    /// <summary>
    /// A failure of a file the harness itself met that no catch answered - a full disk, a denied path, a pipe that closed,
    /// the system's abort of a call - has a code of its own, 16, among the shared codes the harness could not do its work
    /// with (the 1x group), so "the thing you asked about failed" (20, the wrapped command ran and reported failure, and
    /// nothing else) never shares a code with it: the one owner of a file failure's code gives it so
    /// (KnownCauses.UnplacedCode), and every reader of it reads it there - the session's end (MeaningAmong), a failure said
    /// in other words (InOtherWords), work stopped part way (PartWay) and several raised together (Together). Red where a file failure is coded 20 again, or 20 explained as more than the wrapped
    /// command failing.
    /// </summary>
    [Fact]
    public void AFileFailureTheHarnessMet_HasACodeOfItsOwn_NeverTheWrappedCommandsFailure()
    {
        Assert.Equal((16, 20), (HarnessExit.FileFailed, HarnessExit.CommandFailed));
        Assert.Equal(HarnessExit.FileFailed, KnownCauses.UnplacedCode(new IOException("There is not enough space on the disk.")));
        Assert.Equal(HarnessExit.FileFailed, KnownCauses.UnplacedCode(new UnauthorizedAccessException("Access to the path 'x' is denied.")));

        // Every reader of it reads it there: alone, in other words, part way, and beside another end.
        var full = new IOException("There is not enough space on the disk.");
        var together = Assert.IsType<HarnessException>(KnownCauses.Together([full, new IOException("The pipe has been ended.")]));

        Assert.Equal(
            (HarnessExit.FileFailed, HarnessExit.FileFailed, HarnessExit.FileFailed, HarnessExit.FileFailed),
            (KnownCauses.MeaningAmong(full).ExitCode, KnownCauses.InOtherWords(full, why => why).ExitCode, KnownCauses.PartWay(full).ExitCode, together.ExitCode));
        Assert.Equal(
            new ExitCodeDescription(HarnessExit.FileFailed, nameof(HarnessExit.FileFailed), "The harness could not do its work on this machine: a file it met itself failed (a full disk, a denied path, a pipe that closed, the system's abort of a call), said in its own words, git did not answer what the harness asked it for itself, or its own memory ran out; nothing asked about failed: free, allow or repair what it names, then run again."),
            HarnessExit.Describe(HarnessExit.FileFailed));
        Assert.Equal(
            new ExitCodeDescription(HarnessExit.CommandFailed, nameof(HarnessExit.CommandFailed), "The wrapped command ran and reported failure - git or gh only where a commit, a push, a pull request or a workflow's fetch was the work asked for."),
            HarnessExit.Describe(HarnessExit.CommandFailed));
    }

    /// <summary>
    /// The harness's own memory running out ends a command with 16 too, in words that say so: alone, carried by what a task or a
    /// type's making raised, and beside a file's failure - never 70 as a defect of the tool's, nor 20, which is a program's own.
    /// A leg's line reads it so.
    /// </summary>
    [Fact]
    public void TheHarnesssOwnMemoryRunningOut_EndsAsWorkItCouldNotDoHere()
    {
        var memory = new OutOfMemoryException("Insufficient memory to continue the execution of the program.");

        foreach (var ended in new Exception[] { memory, new AggregateException(memory), new TypeInitializationException("T", memory) })
        {
            var meaning = KnownCauses.MeaningAmong(ended);

            Assert.Equal((HarnessExit.FileFailed, false), (meaning.ExitCode, meaning.Defect));
            Assert.StartsWith("the harness ran out of memory: ", meaning.Message, StringComparison.Ordinal);
            Assert.Equal((LegVerdict.FileFailed, meaning.Message), (Verdicts.ForFailure(ended)!.Verdict, Verdicts.ForFailure(ended)!.Detail));
        }

        var beside = KnownCauses.MeaningAmong(KnownCauses.Together([new IOException("There is not enough space on the disk."), memory]));

        Assert.Equal((HarnessExit.FileFailed, false), (beside.ExitCode, beside.Defect));
        Assert.Contains("the harness ran out of memory", beside.Message, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Within one command no exit code has two meanings. A command that runs legs exits with the code its run's worst
    /// verdict decides, or with the one it gives where no selected leg can run and none was turned away by a failure -
    /// which is therefore the code of no verdict its legs reach, save those that mean the same: nothing failed, and a
    /// leg reached no verdict. A build, a test and a run give 1 there, which no verdict of theirs is. A sweep's arms
    /// reach violated, which is 1: so a sweep gives what such a run is, incomplete.
    /// </summary>
    [Theory]
    [InlineData(false, LegsExit.Unavailable)]
    [InlineData(true, HarnessExit.Incomplete)]
    public void WhereNoSelectedLegCanRun_ACommandsCode_MeansNothingElseOfItsLegs(bool sweeps, int expected)
    {
        var code = sweeps ? MutationService.NothingRuns : new LegRunRequest(".", null) { Workload = LegWorkload.BuildAndTest }.NothingRunsExit;
        var reached = Verdicts.All.Where(info => sweeps || !info.OfASweep).ToList();

        Assert.Equal(expected, code);
        Assert.All(
            reached.Where(info => info.ExitCode == code),
            info => Assert.True(
                Verdicts.ReachedNone(info.Verdict),
                $"{code} is what the command gives where no selected leg can run, and what its legs' {info.Display} decides"));

        // What only a sweep reaches is what an arm's judge alone decides, and each has a code no other verdict has.
        var ofASweep = Verdicts.All.Where(info => info.OfASweep).ToList();

        Assert.Equal([LegVerdict.Violated, LegVerdict.Survived, LegVerdict.Unattributed], ofASweep.Select(info => info.Verdict));
        Assert.All(ofASweep, info => Assert.Single(Verdicts.All, other => other.ExitCode == info.ExitCode));
    }

    /// <summary>
    /// The exit-code topic lists a command's own codes under the commands that give them, no code twice under one
    /// heading: the verdicts every leg-running command reaches, the three only a sweep reaches under check-mutations
    /// alone, and under each what it gives where no selected leg can run.
    /// </summary>
    [Fact]
    public async Task ExitCodeTopic_ListsNoCodeTwiceUnderOneHeading_AndASweepsOwnUnderCheckMutations()
    {
        var result = await CliRunner.RunAsync(["help", "exit-codes"], TestContext.Current.CancellationToken);
        var blocks = Blocks(result.StandardOutput);

        Assert.All(blocks, block => Assert.Equal(block.Value.Distinct(), block.Value));

        var ofASweep = Verdicts.All.Where(info => info.OfASweep).Select(info => info.ExitCode).ToList();
        var ofEvery = Verdicts.All
            .Where(info => info is { IsFailure: true, OfASweep: false, ExitCode: >= 1 and <= 9 } && HarnessExit.Describe(info.ExitCode) is null)
            .Select(info => info.ExitCode)
            .Distinct()
            .Order()
            .ToList();

        Assert.Equal(ofEvery, blocks["build, test, run, check-mutations"]);
        Assert.Equal([LegsExit.Unavailable], blocks["build, test, run, clean"]);
        Assert.Equal([LegsExit.Unavailable, HarnessExit.Incomplete, HarnessExit.InternalError], blocks["legs, sync"]);
        Assert.Equal([.. ofASweep.Order(), MutationService.NothingRuns], blocks["check-mutations"]);

        foreach (var line in new[]
        {
            $"    {LegsExit.Unavailable,3}  no selected leg can run, no failure turned one away and no ssh host was lost",
            $"    {MutationService.NothingRuns,3}  no selected leg can run, and no failure turned one away: incomplete, since",
            $"         {LegsExit.Unavailable} is an arm violated here",
        })
        {
            Assert.Contains(line, result.StandardOutput, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// The exit-code topic names 3, unmeasured, once, among the codes every command shares - the machine's failure at a file
    /// of the tree or of a copy, here or at a host, or at a program's output, or a leg's inputs moved, which any command ends
    /// with (SyncService.SyncHostsAsync's as every other) - and under no command's own codes. Red where it is named apart for
    /// each command that ends with it, or not among the shared codes.
    /// </summary>
    [Fact]
    public async Task ExitCodeTopic_NamesUnmeasuredOnce_AmongTheCodesEveryCommandShares()
    {
        var result = await CliRunner.RunAsync(["help", "exit-codes"], TestContext.Current.CancellationToken);
        var shared = $"  {LegExit.InputsMoved,3}  {nameof(LegExit.InputsMoved),-16} Unmeasured: the machine could not give a command what it needed - ";

        Assert.DoesNotContain(Blocks(result.StandardOutput), block => block.Value.Contains(LegExit.InputsMoved));
        Assert.Single(result.StandardOutput.Split('\n'), line => line.StartsWith(shared, StringComparison.Ordinal));
        Assert.Contains("a leg's inputs-moved or unmeasured", result.StandardOutput, StringComparison.Ordinal);
        Assert.Contains($"Codes 1-9 are reserved for a command's own contract, but {LegExit.InputsMoved}, which every command shares:", result.StandardOutput, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ExitCodeTopic_DocumentsEveryPerCommandCode()
    {
        // The shared table is generated; these are prose, so nothing but a test keeps a new
        // per-command code from shipping undocumented.
        var result = await CliRunner.RunAsync(["help", "exit-codes"], TestContext.Current.CancellationToken);

        foreach (var expected in new[] { "install-missing-tools", "check-ci-legs", CiFailuresService.CommandName, "build, test, run, check-mutations", "legs, sync", AffectedProof.CommandName })
        {
            Assert.Contains(expected, result.StandardOutput, StringComparison.Ordinal);
        }

        foreach (var verdict in new[] { "inputs-moved", "contended", "unwitnessed", "log-held", "not-admitted", "violated", "survived", "unattributed" })
        {
            Assert.Contains(verdict, result.StandardOutput, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// The command a reader is told to type is spelt as the package installs it, lower case: a Linux filesystem is
    /// case-sensitive, and the product's name, capitalised, runs nothing there.
    /// </summary>
    [Fact]
    public void ANotInitialisedRepository_SaysToTypeTheCommandAsInstalled()
        => Assert.Contains($"run '{ToolPackage.Command} init'", HarnessExit.Describe(HarnessExit.NotInitialized)?.Explanation, StringComparison.Ordinal);

    /// <summary>
    /// The codes the exit-code topic lists under each heading of its commands' own contracts, in the order it lists them:
    /// a heading is a line indented two that starts with a letter, and each code a number ending in the seventh column,
    /// which a line a meaning wraps onto never has.
    /// </summary>
    private static Dictionary<string, List<int>> Blocks(string topic)
    {
        var blocks = new Dictionary<string, List<int>>(StringComparer.Ordinal);
        List<int>? codes = null;

        foreach (var line in topic.Split('\n').Select(line => line.TrimEnd('\r')))
        {
            if (line.Length > 2 && line.StartsWith("  ", StringComparison.Ordinal) && char.IsLetter(line[2]))
            {
                blocks[line.Trim()] = codes = [];
            }
            else if (System.Text.RegularExpressions.Regex.Match(line, @"^ {4}(?<code>[ \d]{2}\d)  \S") is { Success: true } listed)
            {
                codes?.Add(int.Parse(listed.Groups["code"].Value, System.Globalization.CultureInfo.InvariantCulture));
            }
            else if (line.Length > 0 && line[0] != ' ')
            {
                codes = null;
            }
        }

        return blocks;
    }

    [Fact]
    public void Describe_FindsASharedCode_AndIgnoresACommandSpecificOne()
    {
        Assert.Equal(nameof(HarnessExit.Refused), HarnessExit.Describe(HarnessExit.Refused)?.Name);

        // 2 is verify-git's "not a repository"; it is not a shared code. 3, unmeasured, is every command's.
        Assert.Null(HarnessExit.Describe(2));
        Assert.Equal(nameof(LegExit.InputsMoved), HarnessExit.Describe(LegExit.InputsMoved)?.Name);
    }
}
