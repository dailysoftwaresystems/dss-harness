using DssHarness.Core.Execution;
using DssHarness.Core.Platform;

namespace DssHarness.Core.Results;

/// <summary>
/// The one owner of digesting a phase that did not pass - a build's, a test's, a run check's: its structured results
/// files first, its log read by the parsers chosen for it in the same digest, what the log said that the files lack
/// gathered beside them (<see cref="ResultDigest.Gathering.Beside"/>), and every place marked and made the tree's once
/// (<see cref="ResultDigest.WithInTree(Func{string, string?}, Func{string, string, string?})"/>), so every caller's digest
/// is read and marked by one rule.
/// </summary>
public static class PhaseDigest
{
    /// <summary>
    /// The digest of a phase that did not pass. What its results files gave is gathered first - a file holds its findings
    /// typed already, the runner's own record of its run - and its log is read by <paramref name="parsers"/> in one
    /// streaming pass all the same, for the console says what no file holds: a diagnostic the build or the runner printed,
    /// a crash, a host that died, a test whose file was never written; what it said that the files lack is gathered beside
    /// them, each finding said once, and a failure of a test a file names gives the file's what the file's lacks
    /// (<see cref="ResultDigest.Gathering.Beside"/>). A log that is gone gives nothing - the verdict already says what the
    /// phase came to, and its tail what is left of it - and what the files said stands alone. Null where nothing was read
    /// and nothing said.
    /// </summary>
    /// <param name="output">The phase's own lines, read from its log a line at a time.</param>
    /// <param name="exit">
    /// The code the phase's program ended with (<see cref="PhaseResult.ProgramExit"/>), which its log's parsers are told as
    /// they end; null where that is not known.
    /// </param>
    /// <param name="parsers">The parsers chosen for the phase (<see cref="PhaseParsers"/>).</param>
    /// <param name="tree">The tree the phase ran in, and where its tool ran.</param>
    /// <param name="files">
    /// Reads the phase's results files into the gathering it is given, the files' text masked as the phase's log is, and
    /// answers whether it read or said anything (<see cref="Testing.TestResults.Read"/>); null where the phase names none.
    /// </param>
    public static ResultDigest? Of(PhaseOutput output, int? exit, IReadOnlyList<IResultParser> parsers, DigestTree tree, Func<ResultDigest.Gathering, bool>? files = null)
    {
        ArgumentNullException.ThrowIfNull(tree);

        var (gathering, filed) = Gathered(output, exit, parsers, tree, files);

        return Digested(gathering, filed, tree);
    }

    /// <summary>
    /// The one digest of the processes a leg's tests ran in, each read whole as <see cref="Of"/> reads a phase - its own
    /// results files and its own log beside them - and then joined, in the order given
    /// (<see cref="ResultDigest.Gathering.Join"/>). Null where nothing was read of any and nothing said.
    /// </summary>
    /// <param name="processes">The processes whose accounts are the leg's.</param>
    /// <param name="parsers">The parsers chosen for the phase.</param>
    /// <param name="tree">The tree they ran in, and where their tool ran.</param>
    internal static ResultDigest? OfAll(IEnumerable<DigestedProcess> processes, IReadOnlyList<IResultParser> parsers, DigestTree tree)
    {
        ArgumentNullException.ThrowIfNull(processes);
        ArgumentNullException.ThrowIfNull(tree);

        var joined = new ResultDigest.Gathering();
        var filed = false;

        foreach (var process in processes)
        {
            var (gathering, read) = Gathered(process.Output, process.Exit, parsers, tree, process.Files);

            joined.Join(gathering, process.Shard, process.Ranges);
            filed |= read;
        }

        return Digested(joined, filed, tree);
    }

    private static (ResultDigest.Gathering Gathering, bool Filed) Gathered(
        PhaseOutput output,
        int? exit,
        IReadOnlyList<IResultParser> parsers,
        DigestTree tree,
        Func<ResultDigest.Gathering, bool>? files)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(parsers);

        var gathering = new ResultDigest.Gathering();
        var filed = files?.Invoke(gathering) ?? false;

        // What a results file gave is in no line of the log, whatever the log says of the same tests: its stack, its message.
        gathering.GatheredBeyondTheLog();
        PhaseFindings? log;

        try
        {
            log = PhaseParsers.FindingsOf(output.NumberedLines(), parsers, line => gathering.Unparsed(line.Text), () => exit);
        }
        catch (PhaseOutputUnreadException)
        {
            log = null;
        }

        if (log is not null)
        {
            // A path read as the tree reads it, so one file is one place whichever form named it; one the tree cannot
            // place, as written.
            gathering.Beside(log, file => PlatformPaths.RelativeAsWritten(tree.Root, file, tree.WorkingDirectory) ?? file);
        }

        return (gathering, filed);
    }

    private static ResultDigest? Digested(ResultDigest.Gathering gathering, bool filed, DigestTree tree)
    {
        var digest = gathering.Digest();

        return filed || digest.HoldsAFinding || digest.UnparsedCount > 0 ? digest.WithInTree(tree) : null;
    }
}

/// <summary>One process of a leg's tests that ran in several (<see cref="PhaseDigest.OfAll"/>).</summary>
/// <param name="Output">Its own lines, read from its log.</param>
/// <param name="Exit">The code its program ended with; null where that is not known.</param>
/// <param name="Files">Reads its results files; null where it names none.</param>
/// <param name="Shard">The shard it ran; null where the leg's tests were not dealt to any.</param>
/// <param name="Ranges">Whether its log is the one a reader of the digest is given, whose ranges it keeps.</param>
internal sealed record DigestedProcess(PhaseOutput Output, int? Exit, Func<ResultDigest.Gathering, bool>? Files, (int Index, int Count)? Shard, bool Ranges);
