using DssHarness.Core.Results;

namespace DssHarness.Tests;

/// <summary>
/// The digests of the processes a leg's tests ran in are one digest, the same as though one process had met it all: each
/// finding counted once over every one of them, past the digest's bounds alike.
/// </summary>
public sealed class ShardDigestTests
{
    /// <summary>
    /// Joined, the accounts of several processes hold and count what one gathering of everything they met would: the same
    /// diagnostics in the same order with the printings of each added, however many are past its severity's bound in either,
    /// the same counts by code, file, severity and outcome, the same failures and the same last unparsed lines.
    /// </summary>
    [Theory]
    [InlineData(1, 40)]
    [InlineData(2, 130)]
    [InlineData(3, 700)]
    public void JoinedAccounts_HoldAndCountWhatOneOfThemAllWould(int seed, int findings)
    {
        var random = new Random(seed);
        var whole = new ResultDigest.Gathering();
        var joined = new ResultDigest.Gathering();

        foreach (var _ in Enumerable.Range(0, 3))
        {
            var one = new ResultDigest.Gathering();

            for (var met = 0; met < findings; met++)
            {
                var number = random.Next(findings);
                var log = (met + 1, met + 2);

                switch (random.Next(4))
                {
                    case 0:
                        var failure = new TestFailure("xunit", $"T.{met}", Outcome: random.Next(2) == 0 ? "failed" : "crashed", Log: log);
                        whole.Add(failure);
                        one.Add(failure);
                        break;
                    case 1:
                        whole.Unparsed($"line {number}");
                        one.Unparsed($"line {number}");
                        break;
                    default:
                        var diagnostic = new Diagnostic("cc", Diagnostic.Severities[number % 3], $"C{number % 7}", $"message {number}", $"f{number % 5}.c", number, Count: 1 + (number % 2), Log: log);
                        whole.Add(diagnostic);
                        one.Add(diagnostic);
                        break;
                }
            }

            joined.Join(one, shard: null, ranges: true);
        }

        Assert.Equal(Said(whole), Said(joined));
    }

    /// <summary>
    /// Each failure keeps the shard that ran it, and what comes from a process whose log is not the one a reader is given
    /// keeps no range of it.
    /// </summary>
    [Fact]
    public void AJoinedFailure_KeepsItsShard_AndARangeOnlyOfTheLogGiven()
    {
        var first = new ResultDigest.Gathering();
        var second = new ResultDigest.Gathering();
        var joined = new ResultDigest.Gathering();

        first.Add(new TestFailure("xunit", "A", Outcome: "failed", Log: (1, 2)));
        first.Add(new Diagnostic("cc", "error", null, "elsewhere", Log: (7, 8)));
        second.Add(new TestFailure("xunit", "B", Outcome: "failed", Log: (3, 4)));
        second.Add(new Diagnostic("cc", "error", null, "broken", Log: (5, 6)));
        joined.Join(first, (1, 2), ranges: false);
        joined.Join(second, (2, 2), ranges: true);

        var digest = joined.Digest();

        Assert.Equal([("A", (1, 2), null), ("B", (2, 2), (3, 4))], digest.Failures.Select(failure => (failure.Id, failure.Shard!.Value, failure.Log)));
        Assert.Equal([("elsewhere", null), ("broken", (5, 6))], digest.Diagnostics.Select(diagnostic => (diagnostic.Message, diagnostic.Log)));
    }

    /// <summary>A masked view gathers one file's findings and holds none of its own, so it joins nothing and nothing joins it.</summary>
    [Fact]
    public void AMaskedView_JoinsNothing()
    {
        var gathering = new ResultDigest.Gathering();
        var masked = new ResultDigest.Gathering().Through(new Masking());

        Assert.Throws<InvalidOperationException>(() => gathering.Join(masked, null, ranges: true));
        Assert.Throws<InvalidOperationException>(() => masked.Join(gathering, null, ranges: true));
    }

    private static string Said(ResultDigest.Gathering gathering)
    {
        var digest = gathering.Digest();

        return string.Join(
            '\n',
            (IEnumerable<string>)
            [
                .. digest.Diagnostics.Select(diagnostic => $"{diagnostic.Severity} {diagnostic.Message} {diagnostic.Count} {diagnostic.Log}"),
                .. digest.Failures.Select(failure => $"{failure.Id} {failure.Outcome} {failure.Shard} {failure.Log}"),
                $"{digest.Errors} {digest.Warnings} {digest.Notes} {digest.Failed} {digest.Errored} {digest.TimedOut} {digest.Crashed}",
                .. digest.ByCode.Concat(digest.ByFile).Select(counted => $"{counted.Of} {counted.Count}"),
                .. digest.Unparsed,
                $"{digest.UnparsedCount}",
            ]);
    }
}
