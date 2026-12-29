namespace DssHarness.Core.Results;

/// <summary>
/// The rows a test runner prints of tests that passed or were skipped: a log's last lines are read to learn why it ended
/// so, and none of these says it. The one owner of which rows they are, each runner's asked of its own parser.
/// </summary>
internal static class TestRows
{
    /// <summary>
    /// <paramref name="lines"/> without the rows of tests that passed or were skipped, nor the lines set in under a
    /// skipped one's, which say why it was. One step a line.
    /// </summary>
    /// <param name="lines">The lines, as the parsers read them.</param>
    public static IEnumerable<string> Without(IEnumerable<string> lines)
    {
        int? under = null;

        foreach (var line in lines)
        {
            Work.Step();
            var set = line.Length - line.AsSpan().TrimStart().Length;

            if (under is { } row && set > row && set < line.Length)
            {
                continue;
            }

            var skipped = false;

            if (DotNetTestParser.IsRowOf(line, out skipped) || GTestParser.IsRowOf(line) || CTestParser.IsRowOf(line))
            {
                under = skipped ? set : null;
                continue;
            }

            under = null;
            yield return line;
        }
    }
}
