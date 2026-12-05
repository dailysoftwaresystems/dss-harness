using System.Globalization;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Results;
using DssHarness.Core.Testing.Affected;

namespace DssHarness.Core.Testing.Shards;

/// <summary>
/// The tests of an invocation that says itself how they are split (<see cref="ShardForm"/>): listed by its list's
/// arguments, given in a file of their units, and read back from the report it has the runner write. The one owner of
/// what a form may say, and of what is filled in there.
/// </summary>
/// <remarks>
/// It is told by the form and never by the runner, and an invocation that has one is split by nothing else
/// (<see cref="TestShardStrategies.Serving"/>). What the list names is every test there is as far as an ordinary run can
/// tell, so a form is kept only once its shards were shown to run what the whole command runs
/// (<see cref="ShardSplit.Proves"/>).
/// </remarks>
public sealed class ConfiguredShardStrategy : ITestShardStrategy
{
    /// <summary>Names the file that holds a shard's units, one to a line.</summary>
    public const string UnitsName = "units";

    /// <summary>Names which shard it is, from one.</summary>
    public const string ShardName = "shard";

    /// <summary>Names how many shards there are.</summary>
    public const string ShardsName = "shards";

    /// <summary>What an invocation's test section calls its form.</summary>
    public const string Key = "shard";

    private const char Between = '\t';

    /// <summary>What a form's run may name.</summary>
    private static readonly IReadOnlyList<string> Chosen = [UnitsName, ShardName, ShardsName];

    /// <summary>What its report may.</summary>
    private static readonly IReadOnlyList<string> Reported = [LegPathNames.ResultsDirectory];

    /// <inheritdoc/>
    public string Runner => "the invocation's shard form";

    /// <inheritdoc/>
    /// <remarks>
    /// Its units are what the repository's own list says, run by its own command: nothing says what they start, so a program
    /// the changes reach may be run by any of them, and the leg runs whole for it - more, never fewer.
    /// </remarks>
    public bool RunsPrograms => true;

    /// <inheritdoc/>
    public NamedChoice Named(SplitTests tests, TestListing listing, string name) => NamedChoice.Unread("nothing says how the invocation's own runner reads a name given after its filter option");

    /// <inheritdoc/>
    public string? Untold => "its runner is known only by the invocation's own shard form, which says nothing of what that runner ends with or reports beside its tests";

    /// <inheritdoc/>
    public bool Matches(SplitTests tests)
    {
        ArgumentNullException.ThrowIfNull(tests);

        return tests.Invocation.Shard is not null;
    }

    /// <inheritdoc/>
    /// <remarks>None: the invocation's own shard form says its runs, whatever program it starts.</remarks>
    public bool Reads(string program) => false;

    /// <summary>
    /// What is wrong with the form <paramref name="invocation"/> declares, as the configuration's reader says it: a form
    /// that could not list its tests, or give a shard its own, or say where a shard's report goes; and a name nothing
    /// fills in. None where it declares no form.
    /// </summary>
    /// <param name="invocation">The invocation, merged for one operating system.</param>
    public static IEnumerable<string> Misread(ResolvedTestInvocation invocation)
    {
        ArgumentNullException.ThrowIfNull(invocation);

        if (invocation.Shard is not { } form)
        {
            yield break;
        }

        IReadOnlyList<string> variables = [.. form.Env?.Values ?? Enumerable.Empty<string>()];

        if (form.List is not { Count: > 0 })
        {
            yield return $"its {Key} form has no list, the arguments that have its runner name each test and run none: without "
                + "them nothing would show that its shards ran every test between them";
        }

        (string Key, IReadOnlyList<string> Values, IReadOnlyList<string> Held)[] parts =
        [
            ("list", form.List ?? [], []),
            ("run", form.Run ?? [], Chosen),
            ("env", variables, [.. Chosen, .. Reported]),
            ("report", form.Report ?? [], Reported),
        ];

        foreach (var (key, values, held) in parts)
        {
            foreach (var name in values.SelectMany(LegPathNames.NamesIn).Except(held, StringComparer.Ordinal))
            {
                yield return $"its {Key} form's {key} names '{{{name}}}', and "
                    + (held.Count == 0
                        ? "nothing is filled in there; a brace it means is written twice"
                        : $"it can hold only {string.Join(", ", held.Select(known => $"{{{known}}}"))}");
            }
        }

        if (!Holds([.. form.Run ?? [], .. variables], UnitsName))
        {
            yield return $"its {Key} form never names {{{UnitsName}}}, the file of the units a shard runs, so each shard would run "
                + "every test; name it in the form's run or its env";
        }

        if (!Holds([.. invocation.Args, .. form.Report ?? [], .. variables.Where(OfEvery)], LegPathNames.ResultsDirectory))
        {
            yield return $"nothing of it names {{{LegPathNames.ResultsDirectory}}}, where the report that shows what a process ran must "
                + $"go; name it in args, in its {Key} form's report, or in a value of the form's env that does not name {{{UnitsName}}}";
        }
    }

    /// <inheritdoc/>
    public string? Problem(SplitTests tests) => null;

    /// <inheritdoc/>
    public async Task<TestListing> ListAsync(SplitTests tests, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(tests);

        var list = (tests.Invocation.Shard!.List ?? []).Select(argument => Filled(argument, new Dictionary<string, string>(), "list"));
        var answer = await tests.Ask(tests.Command with { Arguments = [.. tests.Command.Arguments, .. list] }, cancellationToken).ConfigureAwait(false);

        if (answer.ExitCode != 0)
        {
            throw Unlisted($"could not list its tests by its {Key} form's list: {answer.Said}");
        }

        var sources = new SourceFiles(tests.Files, tests.Start);
        var listed = answer.Output.Split('\n').Select(line => line.TrimEnd('\r')).Where(line => !string.IsNullOrWhiteSpace(line)).Select(ReadLine).ToList();
        var unitOf = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var (unit, test, _) in listed)
        {
            // A report says a test's name and no unit's: of two tests of one name, one that ran twice would stand for both.
            if (!unitOf.TryAdd(test, unit) && unitOf[test] != unit)
            {
                throw Unlisted($"names the test '{test}' in two units, '{unitOf[test]}' and '{unit}', by its {Key} form's list, and its "
                    + "report would not say whose it ran: have the list, and the report, name each apart");
            }
        }

        // A unit's files are each that a line of it names, once; its one Source is left to the runners whose unit is a file,
        // so a form's units are held to their tests as before, and its files say only which unit holds a test (Holding). A
        // line that names no file leaves its test's file unknown, which may be any unit's: then no unit is given one.
        var placed = listed.TrueForAll(test => test.Source is not null);

        return new TestListing([.. listed
            .GroupBy(test => test.Unit, StringComparer.Ordinal)
            .Select(unit => new TestUnit(unit.Key, [.. unit.Select(test => new ListedTest(test.Test, test.Test))])
            {
                Sources = placed ? [.. unit.Select(test => test.Source!).Distinct(StringComparer.Ordinal)] : [],
            })])
        {
            MayBeGone = $"what its {Key} form's list prints for a test must be the name its report gives it",
        };

        (string Unit, string Test, string? Source) ReadLine(string line)
        {
            var columns = line.Split(Between);
            (string Unit, string Test, string? Source) read = columns.Length switch
            {
                1 => (line, line, null),
                2 => (columns[0], columns[1], null),
                3 => (columns[0], columns[1], columns[2]),
                _ => (string.Empty, string.Empty, null),
            };
            var (unit, test, source) = read;

            return string.IsNullOrWhiteSpace(unit) || string.IsNullOrWhiteSpace(test) || (source is not null && string.IsNullOrWhiteSpace(source))
                ? throw Unlisted($"printed '{line.Replace("\t", "\\t", StringComparison.Ordinal)}' for its {Key} form's list, where a line is a test's name, "
                    + "or its unit's, a tab and the test's, and then may be a tab and the test's file, from where the tests start")
                : (unit, test, source is null ? null : sources.Name(source));
        }

        HarnessException Unlisted(string why)
            => new(HarnessExit.CommandFailed, $"'{tests.Command.Program}' {why}. No test was run.");
    }

    /// <inheritdoc/>
    public IReadOnlyList<ShardRun> Give(SplitTests tests, TestListing listing, IReadOnlyList<TestUnit> units, Func<ShardRun> next)
    {
        ArgumentNullException.ThrowIfNull(tests);
        ArgumentNullException.ThrowIfNull(units);
        ArgumentNullException.ThrowIfNull(next);

        var form = tests.Invocation.Shard!;
        var run = next();

        // A file holds them all, however many they are.
        tests.Files.WriteAllTextAtomic(run.Given, string.Concat(units.Select(unit => unit.Name + "\n")));

        return [Formed(form, run, form.Run ?? [], _ => true)];
    }

    /// <inheritdoc/>
    public ShardRun? Whole(SplitTests tests, ShardRun run)
    {
        ArgumentNullException.ThrowIfNull(tests);
        ArgumentNullException.ThrowIfNull(run);

        return Formed(tests.Invocation.Shard!, run, [], OfEvery);
    }

    /// <inheritdoc/>
    public IEnumerable<string> ListedAs(ReportedTest test)
    {
        ArgumentNullException.ThrowIfNull(test);

        return [test.Full];
    }

    /// <inheritdoc/>
    /// <remarks>
    /// By the file a test is in, which the graph and the form's list both know: the units any of whose lines name the test's
    /// file. A form whose list leaves any test's file unnamed holds no test - that test may be of any file, and its unit
    /// hold a test of a file only others' lines name - a doubt the selection runs the whole leg for, never a wrong pass.
    /// </remarks>
    public IEnumerable<TestUnit> Holding(TestListing listing, AffectedTest test) => SourceFiles.Holding(listing, test);

    /// <summary>
    /// <paramref name="run"/> as <paramref name="form"/> has it run: its report's arguments, then <paramref name="chosen"/>,
    /// and each variable whose value is <paramref name="set"/>.
    /// </summary>
    private static ShardRun Formed(ShardForm form, ShardRun run, IReadOnlyList<string> chosen, Func<string, bool> set)
    {
        var names = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [UnitsName] = run.Given,
            [ShardName] = run.Shard.ToString(CultureInfo.InvariantCulture),
            [ShardsName] = run.Shards.ToString(CultureInfo.InvariantCulture),
            [LegPathNames.ResultsDirectory] = run.Results,
        };
        var environment = new Dictionary<string, string>(run.Command.Environment, StringComparer.OrdinalIgnoreCase);

        foreach (var (name, value) in (form.Env ?? []).Where(variable => set(variable.Value)))
        {
            environment[name] = Filled(value, names, "env");
        }

        IReadOnlyList<string> given =
        [
            .. (form.Report ?? []).Select(argument => Filled(argument, names, "report")),
            .. chosen.Select(argument => Filled(argument, names, "run")),
        ];
        var formed = run.With(given);

        return formed with { Command = formed.Command with { Environment = environment } };
    }

    /// <summary>Whether a variable of <paramref name="value"/> is every process's, and no shard's choice of units.</summary>
    private static bool OfEvery(string value) => !Holds([value], UnitsName);

    private static bool Holds(IEnumerable<string> values, string name)
        => values.SelectMany(LegPathNames.NamesIn).Contains(name, StringComparer.Ordinal);

    private static string Filled(string value, IReadOnlyDictionary<string, string> names, string key) => LegPathNames.Fill(value, names, $"test.{Key}.{key}");
}
