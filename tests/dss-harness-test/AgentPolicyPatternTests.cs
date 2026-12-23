namespace DssHarness.Tests;

/// <summary>
/// A pattern a step's writes and the policy's rules are read by decides alike however it is read: a segment at a time as
/// the path whole.
/// </summary>
public sealed class AgentPolicyPatternTests
{
    /// <summary>
    /// A pattern read a segment at a time (<c>GlobPattern.Begin</c>, <c>Next</c>, <c>Ends</c>) decides what reading the
    /// path whole decides, for every pattern shape - anchored or not, naming a directory or not, <c>**</c> leading, inside
    /// and trailing, and each read from the root too, as a step's writes are, where <c>a</c> names a directory and nothing
    /// else does - against every path of up to four segments over its names. Red with a trailing <c>**</c> matched by the
    /// segment it begins at, with a matched directory forgotten by the segments after it, or with a path that names no
    /// directory matched beneath itself. And read over the key a refusal compares names by
    /// (<c>GlobPattern.NextRefused</c>), it decides what a refusal deciding the path whole decides (<c>GlobPattern.Refuses</c>),
    /// a <c>ß</c> among the names that <c>**/ss</c> refuses: red with a segment read over the key read as written.
    /// </summary>
    [Fact]
    public void APatternReadASegmentAtATime_DecidesAsTheWholePath()
    {
        string[] patterns = ["a", "a/", "*.txt", "/a", "a/b", "a/b/", "**/b", "a/**", "a/**/b", "**/a/**", "a/*/b/", "**", "**/ss"];
        string[] names = ["a", "b", "x.txt", "A", "\u00DF"];
        var paths = new List<string[]> { Array.Empty<string>() };

        for (var length = 1; length <= 4; length++)
        {
            paths.AddRange(paths.Where(path => path.Length == length - 1).SelectMany(path => names.Select(name => (string[])[.. path, name])).ToList());
        }

        var read = patterns.Select(text => (Text: text, Pattern: DssHarness.Core.Repository.GlobPattern.Parse(text)))
            .Concat(patterns.Select(text => (Text: $"{text} from the root", Pattern: DssHarness.Core.Repository.GlobPattern.FromRoot(text, path => path == "a"))));

        foreach (var (text, pattern) in read)
        {
            foreach (var path in paths.Where(path => path.Length > 0))
            {
                foreach (var comparison in new[] { StringComparison.Ordinal, StringComparison.OrdinalIgnoreCase })
                {
                    var stands = pattern.Begin();

                    foreach (var segment in path)
                    {
                        stands = pattern.Next(stands, segment, comparison);
                    }

                    Assert.True(
                        pattern.Matches(string.Join('/', path), comparison) == pattern.Ends(stands),
                        $"'{text}' against '{string.Join('/', path)}' ({comparison}): whole {pattern.Matches(string.Join('/', path), comparison)}, a segment at a time {pattern.Ends(stands)}");
                }

                var refused = pattern.Begin();

                foreach (var segment in path)
                {
                    refused = pattern.NextRefused(refused, segment);
                }

                Assert.True(
                    pattern.Refuses(string.Join('/', path)) == pattern.Ends(refused),
                    $"'{text}' against '{string.Join('/', path)}' refused: whole {pattern.Refuses(string.Join('/', path))}, a segment at a time {pattern.Ends(refused)}");
            }
        }
    }
}
