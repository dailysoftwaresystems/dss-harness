using System.Text;
using System.Text.RegularExpressions;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Output;
using DssHarness.Core.Results;
using DssHarness.Core.Text;

namespace DssHarness.Core.Testing.Shards;

/// <summary>
/// The one reader of a PHPUnit TeamCity log for the tests a run skipped because a test they depend on ran in another shard:
/// PHPUnit's and Pest's listings say no dependency, so the log is the only place it shows, and a run that skipped one passes
/// where the whole run would have run it. Both strategies read it here and say it with the same sentence.
/// </summary>
internal static class DependenceSkips
{
    /// <summary>A line of the log that says a test was skipped for want of another: no value there holds a quote of its own.</summary>
    private static readonly Regex Wants = LinearRegex.Compile(
        @"^##teamcity\[testIgnored .* message='This test depends on ""(?<class>[^"":]+)::(?<test>[^""]+)"" to pass'");

    /// <summary>How a test that depends on a whole class names what it wants: the class, then this.</summary>
    private const string WholeClass = "::class";

    /// <summary>
    /// The tests a run's log says were skipped for want of another that is not of a unit it was given, <c>Class::test</c> as
    /// PHPUnit names them, and why the log could not be read where it could not.
    /// </summary>
    /// <param name="files">The file system the run's results are on.</param>
    /// <param name="run">The run, ended.</param>
    /// <param name="log">Its log, read against the results directory, with <c>/</c> between.</param>
    /// <param name="given">The units it was given, as their strategy names them to it: a test whose dependency is of one is wanted by no other.</param>
    public static (IReadOnlyList<string> Wanted, string? Unread) Read(IFileSystem files, ShardRun run, string log, IReadOnlySet<string> given)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(log);
        ArgumentNullException.ThrowIfNull(given);

        var wanted = new SortedSet<string>(StringComparer.Ordinal);

        try
        {
            // The place's file is named whole below its root, as every other read of a shard's results names it.
            using var text = new StreamReader(UnfollowedFiles.OpenRead(files, run.Results, Path.Combine(run.Results, log)), Encoding.UTF8);

            while (text.ReadLine() is { } line)
            {
                if (Wants.Match(line) is { Success: true } wants && !given.Contains(wants.Groups["class"].Value))
                {
                    wanted.Add($"{wants.Groups["class"].Value}::{wants.Groups["test"].Value}");
                }
            }
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex) || ex is LinkOnTheWayException or NotSupportedException)
        {
            return ([.. wanted], $"its log '{log}', by which a test skipped for want of one another shard runs is told, could not be read: {ex.Message.TrimEnd('.')}");
        }

        return ([.. wanted], null);
    }

    /// <summary>
    /// Why a run that skipped tests for want of others ended otherwise than the whole run would, where those others belong to
    /// units it was not given; <see langword="null"/> where every test it wanted is of no unit the listing holds. Each test
    /// and class is in the one form PHPUnit's log names them in - <c>Class::method</c>, its namespace's backslashes kept - and a
    /// test that depends on a whole class (<c>#[DependsOnClass]</c>) wants <c>Class::class</c>, which is listed where the class is.
    /// </summary>
    /// <param name="runner">The runner, as its listing is spoken of.</param>
    /// <param name="wanted">The tests it wanted, <c>Class::method</c> or <c>Class::class</c>.</param>
    /// <param name="classes">Every class the listing names.</param>
    /// <param name="methods">Every test the listing names, <c>Class::method</c>, without its data set.</param>
    /// <param name="log">The log's name, read against the results directory.</param>
    public static string? Problem(string runner, IReadOnlyList<string> wanted, IReadOnlySet<string> classes, IReadOnlySet<string> methods, string log)
    {
        ArgumentNullException.ThrowIfNull(wanted);
        ArgumentNullException.ThrowIfNull(classes);
        ArgumentNullException.ThrowIfNull(methods);

        // What is not listed is of no shard, and the whole run would skip what depends on it too.
        IReadOnlyList<string> elsewhere = [.. wanted.Where(test => test.EndsWith(WholeClass, StringComparison.Ordinal)
            ? classes.Contains(test[..^WholeClass.Length])
            : methods.Contains(test))];

        return elsewhere.Count == 0
            ? null
            : $"it skipped tests that depend on ones of other classes, which it was not given: {Names.Line(elsewhere, $"its {log}")}. A listing of "
                + $"{runner}'s says no test's dependencies, so run the leg's tests without {ShardSplit.ShardsOption}";
    }
}
