namespace DssHarness.Tests;

/// <summary>
/// The workflow that runs this suite, with the actions its jobs take a runner's build and each artifact by
/// (<c>take-test-build.yml</c>, <c>take-artifact.yml</c> and <c>hand-on-artifact.yml</c> here), and
/// the two workflows that release this tool, as written: embedded into the tests, so a
/// test can hold a job or a step of one to what it has to say. Nothing runs a workflow here; what one says is all a
/// test of it can read.
/// </summary>
internal static class WorkflowFiles
{
    /// <summary>The job of <c>test.yml</c> that holds the steps every runner's shards run; the other runners' test jobs take them by their anchor.</summary>
    public const string Shards = "test-linux-x64";

    /// <summary>The job of <c>test.yml</c> that holds the steps every runner's build runs; the other runners' build jobs take them by their anchor.</summary>
    public const string Build = "build-linux-x64";

    /// <summary>
    /// The one step of <paramref name="workflow"/> - of its job <paramref name="job"/>, where one is named - whose run line,
    /// or the script its run block holds, names <paramref name="runs"/>: its lines from its name to the line that names
    /// it, each without the space around it.
    /// </summary>
    /// <param name="workflow">The workflow's file name, under <c>.github/workflows</c>.</param>
    /// <param name="runs">What the step's run line or script names.</param>
    /// <param name="job">The key of the job whose steps alone are looked through; null for every job's.</param>
    public static IReadOnlyList<string> StepRunning(string workflow, string runs, string? job = null)
    {
        var lines = Lines(workflow);
        var (from, to) = job is null ? (0, lines.Length) : JobLines(lines, job);
        var run = Assert.Single(
            Enumerable.Range(from, to - from),
            line => lines[line].Contains(runs, StringComparison.Ordinal) && (IsRun(lines[line]) || InRunBlock(lines, line)));
        var named = Array.FindLastIndex(lines, run, line => line.TrimStart().StartsWith("- name:", StringComparison.Ordinal));

        Assert.True(named >= from, $"No step of '{workflow}' is named above the line that runs {runs}.");

        return [.. lines[named..(run + 1)].Select(line => line.Trim())];
    }

    /// <summary>
    /// The job of <paramref name="workflow"/> keyed <paramref name="job"/>: its lines, down to the next job's, each
    /// without the space around it.
    /// </summary>
    /// <param name="workflow">The workflow's file name, under <c>.github/workflows</c>.</param>
    /// <param name="job">The job's key, as <c>needs</c> names it.</param>
    public static IReadOnlyList<string> Job(string workflow, string job)
    {
        var lines = Lines(workflow);
        var (from, to) = JobLines(lines, job);

        return [.. lines[from..to].Select(line => line.Trim())];
    }

    /// <summary>
    /// The one step of <paramref name="workflow"/> named <paramref name="step"/>: its lines, down to the next step's,
    /// each without the space around it.
    /// </summary>
    /// <param name="workflow">The workflow's file name, under <c>.github/workflows</c>.</param>
    /// <param name="step">The step's name.</param>
    public static IReadOnlyList<string> StepNamed(string workflow, string step)
    {
        var lines = Lines(workflow);
        var named = Assert.Single(Enumerable.Range(0, lines.Length), line => lines[line].Trim() == "- name: " + step);
        var next = Array.FindIndex(lines, named + 1, line => line.Trim().Length > 0 && Indent(line) <= Indent(lines[named]));

        return [.. lines[named..(next < 0 ? lines.Length : next)].Select(line => line.Trim())];
    }

    /// <summary>
    /// The script the one step of <paramref name="workflow"/> named <paramref name="step"/> runs: its run block's lines, as
    /// the runner writes them to the file its shell reads.
    /// </summary>
    /// <param name="workflow">The workflow's file name, under <c>.github/workflows</c>.</param>
    /// <param name="step">The step's name.</param>
    public static string Script(string workflow, string step)
    {
        var lines = Lines(workflow);
        var named = Assert.Single(Enumerable.Range(0, lines.Length), line => lines[line].Trim() == "- name: " + step);
        var run = Array.FindIndex(lines, named, line => line.Trim() == "run: |");

        Assert.True(run > 0, $"The step '{step}' of '{workflow}' runs no script.");

        var held = lines.Skip(run + 1).TakeWhile(line => line.Trim().Length == 0 || Indent(line) > Indent(lines[run])).ToList();
        var within = Indent(held[0]);

        return string.Concat(held.Select(line => (line.Length > within ? line[within..] : string.Empty) + "\n"));
    }

    /// <summary>The lines of <paramref name="workflow"/>, as written.</summary>
    /// <param name="workflow">The workflow's file name, under <c>.github/workflows</c>.</param>
    public static string[] Lines(string workflow)
    {
        using var held = typeof(WorkflowFiles).Assembly.GetManifestResourceStream("workflows/" + workflow);

        Assert.NotNull(held);

        using var reader = new StreamReader(held);

        return reader.ReadToEnd().ReplaceLineEndings("\n").Split('\n');
    }

    /// <summary>Where the job keyed <paramref name="job"/> lies among <paramref name="lines"/>: from its key's line to the next job's, that one left out.</summary>
    private static (int From, int To) JobLines(string[] lines, string job)
    {
        var keyed = Assert.Single(Enumerable.Range(0, lines.Length), line => lines[line].TrimEnd() == $"  {job}:");

        // A job's key is two spaces in: the next line no further in than that, a comment aside, is where this one ends.
        var next = Array.FindIndex(lines, keyed + 1, line => line.Trim().Length > 0 && !line.TrimStart().StartsWith('#') && Indent(line) <= 2);

        return (keyed, next < 0 ? lines.Length : next);
    }

    private static int Indent(string line) => line.Length - line.TrimStart().Length;

    private static bool IsRun(string line) => line.TrimStart().StartsWith("run:", StringComparison.Ordinal);

    /// <summary>Whether line <paramref name="at"/> is in the script a <c>run: |</c> block holds: the first line further out than it is that run.</summary>
    private static bool InRunBlock(string[] lines, int at)
    {
        var outer = Array.FindLastIndex(lines, at, line => line.Trim().Length > 0 && Indent(line) < Indent(lines[at]));

        return outer >= 0 && IsRun(lines[outer]) && lines[outer].TrimEnd().EndsWith('|');
    }
}
