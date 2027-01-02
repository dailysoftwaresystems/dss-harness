using DssHarness.Core.Build;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;
using DssHarness.Core.Testing.Shards;

namespace DssHarness.Core.Testing;

/// <summary>
/// Works out how one leg runs its tests, from the project's settings, the leg's own, and the
/// platform it runs on.
/// </summary>
/// <remarks>
/// Three layers, each more particular than the last: the project's settings; a leg's own, which replace
/// them for a leg that runs another suite, a sanitizer's subset say; and an operating system's section,
/// merged over the shared one. What a leg on a host's copy leaves out beside the rest is the invocation's
/// remoteExcludes. Resolving them in one place is what keeps the runner, the success pattern and the
/// exclusions from being decided by three different rules.
/// </remarks>
public static class TestInvocationResolver
{
    /// <summary>
    /// A leg's test command, as a refusal of a path it reaches through a refused name of the commit names it
    /// (<see cref="Repository.CommittedHarness.Started"/>), with which of its runner, start, words or variables reached it.
    /// </summary>
    private const string CommandWho = "The leg's test command";

    /// <summary>The test settings a leg uses, or null when neither it nor its project declares any.</summary>
    /// <param name="config">The whole configuration.</param>
    /// <param name="leg">The leg.</param>
    /// <param name="project">The project the leg builds.</param>
    public static TestConfig? SettingsFor(HarnessConfig config, LegConfig leg, ProjectConfig? project)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(leg);

        // The leg's own settings replace the project's rather than merging with them: a leg that
        // declares a test section is saying what it runs, and a half-inherited runner is how a leg
        // ends up running the project's suite with its own arguments.
        return leg.Test ?? project?.Test;
    }

    /// <summary>
    /// The invocation for one platform: the platform's own section merged field by field over
    /// <c>all</c>.
    /// </summary>
    /// <param name="settings">The test settings.</param>
    /// <param name="platformKey">The operating system the leg runs on.</param>
    /// <exception cref="HarnessException">
    /// The merged invocation names no runner, or no success pattern. Both are refused rather than
    /// defaulted: a run with no runner does nothing, and a run with no pattern reports a zero exit
    /// code as a pass, which is indistinguishable from never having run.
    /// </exception>
    public static ResolvedTestInvocation Resolve(TestConfig settings, string platformKey)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var merged = Merge(settings.All, SectionFor(settings, platformKey));

        if (string.IsNullOrWhiteSpace(merged.Runner))
        {
            throw new HarnessException(
                HarnessExit.ConfigInvalid,
                $"The test settings name no runner on {platformKey}, so there is nothing to run.");
        }

        if (string.IsNullOrWhiteSpace(merged.SuccessPattern))
        {
            throw new HarnessException(
                HarnessExit.ConfigInvalid,
                $"The test settings name no successPattern on {platformKey}. A zero exit code is not "
                + "proof a suite ran: a wrapper that reports success without evidence cannot be told "
                + "apart from one that never ran.");
        }

        return merged;
    }

    /// <summary>
    /// What is wrong with how <paramref name="invocation"/> passes --filter, --label and --exclude on, where its runner
    /// would read them otherwise - as it reads no value where it is given one (<see cref="OptionValues.Misread"/>) - and with
    /// how it names what the leg's build is given (<see cref="DotnetTest.Misread"/>) - and with the form it says its tests
    /// are split by (<see cref="ConfiguredShardStrategy.Misread"/>). Each of ctest's options chooses tests or leaves them out,
    /// by name or by label, and one declared for another purpose does the opposite of what was asked without a word: an
    /// excludeArg of -L runs only the tests --exclude names. And ctest reads a joined value as one regular expression, so a
    /// join other than '|' leaves out nothing, and chooses nothing: measured with ctest 4.3.2, -LE "slow;gpu" ran every
    /// test. How several filter units reach the runners the harness knows - none of which runs the tests any of them names
    /// given apart - is <see cref="FilterUnits"/>'s to say.
    /// </summary>
    /// <param name="invocation">The invocation, merged for one operating system.</param>
    public static IEnumerable<string> Misread(ResolvedTestInvocation invocation)
    {
        ArgumentNullException.ThrowIfNull(invocation);

        foreach (var problem in OptionValues.Misread(invocation))
        {
            yield return problem;
        }

        if (Ctest.SelectionOf(invocation.Runner, invocation.FilterArg) is { Excludes: true })
        {
            yield return $"filterArg '{invocation.FilterArg}' leaves tests out to ctest, so --filter would run every test but "
                + $"those it names; declare an option that chooses them, such as '{Ctest.FilterArg}'";
        }
        else
        {
            foreach (var problem in FilterUnits.Misread(invocation))
            {
                yield return problem;
            }
        }

        foreach (var problem in DotnetTest.Misread(invocation))
        {
            yield return problem;
        }

        foreach (var problem in ConfiguredShardStrategy.Misread(invocation))
        {
            yield return problem;
        }

        if (Ctest.SelectionOf(invocation.Runner, invocation.LabelArg) is { } label && (label.Excludes || label.Reads != Ctest.Part.Label))
        {
            yield return label.Excludes
                ? $"labelArg '{invocation.LabelArg}' leaves tests out to ctest, so --label would run every test but those "
                  + $"carrying it; declare '{Ctest.LabelArg}'"
                : $"labelArg '{invocation.LabelArg}' chooses tests by name to ctest, so --label would read a label as a "
                  + $"name; declare '{Ctest.LabelArg}'";
        }

        if (Ctest.SelectionOf(invocation.Runner, invocation.ExcludeArg) is { } exclude)
        {
            if (!exclude.Excludes)
            {
                yield return $"excludeArg '{invocation.ExcludeArg}' chooses tests to ctest, so --exclude would run only the "
                    + $"tests it names; declare an option that leaves them out, such as '{Ctest.ExcludeArg}'";
            }

            if (invocation.ExcludeJoin is { Length: > 0 } join && !string.Equals(join, Ctest.ExcludeJoin, StringComparison.Ordinal))
            {
                yield return $"excludeJoin '{join}' joins nothing to ctest, which reads what it joins as one pattern holding "
                    + $"'{join}', so joined exclusions would leave out no test; declare \"excludeJoin\": \"{Ctest.ExcludeJoin}\"";
            }
        }
    }

    /// <summary>
    /// The command line for a resolved invocation, with the filter's units and exclusions spliced in - the caller's,
    /// and on a leg a host runs the invocation's remoteExcludes beside them - and the core count handed
    /// over explicitly.
    /// </summary>
    /// <param name="invocation">The resolved invocation.</param>
    /// <param name="cores">The core count this leg runs with.</param>
    /// <param name="filters">
    /// The filter units the caller asked for - each a value the invocation's filterArg takes - or none: joined into one
    /// value by its filterJoin, or by its runner's own where it declares none and the harness knows that runner, each
    /// given a filterArg of its own where nothing joins them (<see cref="FilterUnits.JoinOf"/>).
    /// </param>
    /// <param name="excludes">Exclusions to give the runner: the caller's, and any remoteExcludes beside them.</param>
    /// <param name="paths">
    /// The directories this leg runs against, which the arguments and the working directory may
    /// name. Null is for a caller with no leg in hand: every placeholder is left as written and the
    /// configured working directory is dropped rather than resolved, so what comes back describes
    /// the shape of the command and not a command anybody should run.
    /// </param>
    /// <param name="labels">Labels the tests to run must carry, as the caller asked for them.</param>
    /// <param name="fileSystem">
    /// What a ctest test preset the args name is read through, where one must be read, and a script of the project a
    /// filter's runner is started by.
    /// </param>
    /// <param name="leg">
    /// What the leg's host gives it: what of it is still as configured (<see cref="LegEnvironment.HeldAsConfigured"/>) handed
    /// through the commit, beneath the invocation's own environment and the build's, where the leg's paths carry one
    /// (<see cref="LegPaths.Committed"/>); the leg's environment holds it as configured where they do not.
    /// </param>
    /// <remarks>
    /// The core count goes through <c>coresEnv</c> where the runner reads a variable and
    /// <c>coresArgs</c> where it does not. A variable is preferred because an explicit option in the
    /// invocation's own arguments still wins, decided by the runner itself, where a spliced-in
    /// option would contradict it and the runner would pick one without saying which.
    /// <para>
    /// The filter chooses the tests to run - those any of its units names - each exclusion leaves its tests out and each
    /// label is one more the tests to run must carry, whatever else the invocation chooses them by. Several units reach a
    /// runner the harness knows only joined - one its command starts by a script of its project where
    /// <paramref name="fileSystem"/> and <paramref name="paths"/> show the script - and none is given a filter beside the
    /// same option its args give, since none runs the tests any value names given its filter option twice (see
    /// <see cref="FilterUnits"/>). ctest
    /// reads each of its options that choose tests beside another of the same kind - given twice, or set by a test
    /// preset - keeping only the last where it names tests, and taking only a test every one matches
    /// where it names labels. So exclusions are added to the args' own where they stand (see
    /// <see cref="Excluding"/>); a filter or an exclusion beside a
    /// preset that sets the same filter is refused rather than run on a selection nobody asked for. A
    /// label is not, since ctest reads it as one more a test must carry, which is what it asks. Beside
    /// what voids the options, any of the three is refused: --rerun-failed; --union in the args - but an
    /// exclusion by -E, which ctest still reads there unless something chooses tests by name; a preset that
    /// takes a union; and a preset that could not be read to say what it chooses. And so is a selection
    /// ctest could only find empty, where any of the three is part of it (see <see cref="RefuseChoosingNone"/>):
    /// ctest says so only once the leg has been built for it.
    /// </para>
    /// </remarks>
    public static TestCommand CommandFor(
        ResolvedTestInvocation invocation,
        int cores,
        IReadOnlyList<string>? filters,
        IReadOnlyList<string>? excludes,
        LegPaths? paths = null,
        IReadOnlyList<string>? labels = null,
        IFileSystem? fileSystem = null,
        LegEnvironment? leg = null)
    {
        ArgumentNullException.ThrowIfNull(invocation);

        // The directory the runner starts in as the command is judged, in the tree's terms; and the one it starts in, which
        // for a leg tool's run in the tree is read as a runner's step's is, by the one reading of where a step starts
        // (LegPaths.Committed, CommittedHarness.StartsIn) - the call's own copy of the commit's directory where it lies there,
        // a refused name on its way refused: what is read beside the runner where it starts - a test preset, a script of the
        // project - is read there, as the runner reads it.
        var judged = paths is null ? null : WorkingDirectoryFor(invocation, paths);
        var workingDirectory = judged is not null && paths!.Committed is { } held ? held.StartsIn(StartDirectory(judged, paths.TreeRoot), CommandWho) : judged;

        // A test preset the args name, read from the directory ctest starts in where an option beside it asks.
        var preset = new PresetBeside(invocation, fileSystem, paths, workingDirectory);

        RefuseBlank(filters ?? [], "A filter");
        RefuseBlank(excludes ?? [], "An exclusion");
        RefuseBlank(labels ?? [], "A label");

        var (args, exclusions) = Excluding(invocation, excludes ?? [], preset);
        List<string> arguments = [.. args, .. Ctest.ConfigurationOf(invocation.Runner, args, paths?.BuiltConfiguration)];

        if (filters is { Count: > 0 })
        {
            if (string.IsNullOrWhiteSpace(invocation.FilterArg))
            {
                throw new HarnessException(
                    HarnessExit.UsageError,
                    "A filter was given, but the test settings declare no filterArg, so nothing knows "
                    + "how to pass one to this runner.");
            }

            // Where the leg's tree is known, a runner its command starts by a script of its project is told too.
            var tree = fileSystem is null || paths is null ? null : new RunnerTree(fileSystem, StartDirectory(workingDirectory, paths.TreeRoot));
            var join = FilterUnits.JoinOf(invocation, tree);

            RefuseBeside(invocation, preset, Ctest.SelectionOf(invocation.Runner, invocation.FilterArg), "A filter", sameFilterRefuses: true);
            FilterUnits.RefuseGivenInArgs(invocation, tree);
            FilterUnits.RefuseApart(invocation, filters, tree);

            foreach (var value in join is null ? filters : [string.Join(join, filters)])
            {
                arguments.AddRange(OptionValues.Of(invocation.FilterArg, value));
            }
        }

        foreach (var exclude in exclusions)
        {
            arguments.AddRange(OptionValues.Of(invocation.ExcludeArg!, exclude));
        }

        if (labels is { Count: > 0 })
        {
            if (string.IsNullOrWhiteSpace(invocation.LabelArg))
            {
                throw new HarnessException(
                    HarnessExit.UsageError,
                    "A label was given, but the test settings declare no labelArg, so nothing knows how "
                    + "to pass one to this runner.");
            }

            // Beside a preset's own labels ctest reads each as one more a test must carry, which is what a label asks.
            RefuseBeside(invocation, preset, Ctest.SelectionOf(invocation.Runner, invocation.LabelArg), "A label", sameFilterRefuses: false);

            foreach (var label in labels)
            {
                arguments.AddRange(OptionValues.Of(invocation.LabelArg, label));
            }
        }

        RefuseChoosingNone(invocation, filters ?? [], excludes ?? [], labels ?? [], preset);

        // Through CoreCounts rather than spelled again here. A second implementation of the same
        // rule is how an explicit '-j 2' in args ends up beside a spliced '-j 6', with the runner
        // picking one and the report saying which it asked for rather than which it got.
        arguments.AddRange(CoreCounts.Arguments(invocation.CoresArgs, cores, invocation.Args));

        var environment = new EnvironmentVariables(invocation.Env);

        foreach (var (name, value) in CoreCounts.Environment(invocation.CoresEnv, cores))
        {
            if (value is not null)
            {
                environment[name] = value;
            }
        }

        // Expanded once, here, after the filter and the exclusions have been spliced in and the
        // core count added: every argument the runner will see goes through one rule, so an
        // argument that arrived from --filter cannot name a directory an argument from config
        // could not. What the leg's build is given is named by the settings' own args alone, which
        // were held to what naming it needs as they were read. Each as what it is: the args a word as configured, with where
        // in it a directory's name begins a path; a filter, an exclusion, a label and a core count a value handed as given.
        IReadOnlyList<LineWord> words = paths is null
            ? [.. arguments.Select(LineWord.Given)]
            :
            [
                .. LegPathNames.ExpandArguments(arguments.Take(args.Count), paths, "test.args"),
                .. arguments.Skip(args.Count).Select(argument => LegPathNames.ExpandWord(argument, paths, "test.args").AsGiven()),
            ];

        // A command given what the leg's build is given looks for that build where the build's environment put it too, and
        // so starts in that environment, below what the invocation sets.
        if (paths?.Build is { } build && invocation.Args.Any(LegPathNames.IsBuildArgs))
        {
            foreach (var (name, value) in build.Environment)
            {
                environment.TryAdd(name, value);
            }
        }

        // A leg tool's run in the tree starts its runner, and hands each place its line and its env name in the tree's
        // .harness-config, as the commit its call's HEAD named before its check holds it, in the call's own copy of it, never
        // the copy every call reads - by the one reading of a step's start by the commit, a runner's step's
        // (CommittedHarness.Started), and of a step's configured environment, each of the invocation's own env values the
        // command still starts with, and each its host's env declares, beneath the invocation's and the build's
        // (CommittedHarness.HandedVariables) - judged before in the tree's terms, the same names.
        if (paths?.Committed is { } committed)
        {
            var from = StartDirectory(judged, paths.TreeRoot);
            var (program, handed, _) = committed.Started(invocation.Runner, words, from, CommandWho);
            foreach (var (name, value) in committed.HandedVariables(environment.Holding(invocation.Env), from, CommandWho, "its own env"))
            {
                environment[name] = value;
            }

            foreach (var (name, value) in committed.HandedVariables((leg ?? LegEnvironment.None).HeldAsConfigured, from, CommandWho, "its host's env"))
            {
                environment.TryAdd(name, value);
            }

            return new TestCommand(program, handed, environment, workingDirectory);
        }

        return new TestCommand(invocation.Runner, [.. words.Select(word => word.Text)], environment, workingDirectory);
    }

    /// <summary>
    /// Refuses <paramref name="values"/> where any is empty, or spaces alone. Measured with ctest 4.3.2, an empty
    /// one alone is read as not given at all, and joined with another it matches everything; and spaces alone are
    /// a value lost on the way far more often than a pattern, which can spell a space <c>[ ]</c>.
    /// </summary>
    private static void RefuseBlank(IReadOnlyList<string> values, string what)
    {
        if (values.Any(string.IsNullOrWhiteSpace))
        {
            throw new HarnessException(
                HarnessExit.UsageError,
                $"{what} was given empty, or as spaces alone: a runner reads an empty one as not given, or, joined with "
                + "another, as matching everything, and spaces alone are a value lost on the way far more often than a "
                + "pattern, which can say '[ ]'. Give each a value.");
        }
    }

    /// <summary>
    /// Refuses <paramref name="what"/>, given as <paramref name="option"/>, where ctest would not choose the tests
    /// it names: beside <c>--rerun-failed</c>, which passes over -R, -L and -LE and given -E runs other tests than
    /// the ones that failed; beside <c>--union</c> in the args, where the option is one ctest then passes over; and
    /// beside a test preset that takes the union of what it chooses, that sets the same filter itself where
    /// <paramref name="sameFilterRefuses"/>, or that could not be read to say.
    /// </summary>
    private static void RefuseBeside(ResolvedTestInvocation invocation, PresetBeside preset, Ctest.Selection? option, string what, bool sameFilterRefuses)
    {
        if (Ctest.RerunsFailed(invocation.Runner, invocation.Args))
        {
            throw new HarnessException(
                HarnessExit.UsageError,
                $"{what} was given, and the test settings run ctest with --rerun-failed, which - measured with ctest 4.3.2 - "
                + "passes over -R, -L and -LE, and given -E runs other tests than the ones that failed. Run without "
                + "--rerun-failed.");
        }

        if (option is null)
        {
            return;
        }

        if (!option.ReadBesideUnion && Ctest.Unites(invocation.Runner, invocation.Args))
        {
            throw new HarnessException(
                HarnessExit.UsageError,
                $"{what} was given as {option.Spellings[0]}, and the test settings run ctest with --union, beside which - "
                + "measured with ctest 4.3.2, whatever value it is given - ctest also runs every test -I picks, every test "
                + "where the args give no -I, whatever -R, -L and -LE say. Take --union out of the args.");
        }

        if (option.ReadBesideUnion && Ctest.Unites(invocation.Runner, invocation.Args) && Ctest.ChoosesByName(invocation.Runner, invocation.Args))
        {
            throw new HarnessException(
                HarnessExit.UsageError,
                $"{what} was given as {option.Spellings[0]}, and the test settings run ctest with --union and -R, beside "
                + $"both of which - measured with ctest 4.3.2 - {option.Spellings[0]} narrows only the tests -R chooses, and "
                + "ctest also runs every test -I picks, every test where the args give no -I. Take --union out of the args.");
        }

        preset.Refuse(option, what, sameFilterRefuses);
    }

    /// <summary>
    /// Refuses a selection ctest could only find empty: a value one of its options chooses tests by, which another
    /// leaves out by the same part of a test - its name, or one of its labels - where the filter, a label or an
    /// exclusion given is either of the two. Measured with ctest 4.3.2, -L x beside -LE x, and -R x beside -E x,
    /// choose no test, and ctest says so - 'No tests were found!!!', exiting 8 under --no-tests=error - only once
    /// the leg has been built for it.
    /// </summary>
    /// <remarks>
    /// A value counts where ctest is bound to read it, and an empty one it reads as not given. Of the options
    /// choosing tests, every value of one it reads each of - a label - and the last of one it keeps only the last
    /// of; a label given counts as the one more a test must carry it is, the file's reader holding labelArg to an
    /// option that chooses tests by label. The filter given is one value, its units joined: it chooses the tests any
    /// of them names, and so chooses none only where every unit is left out. Of those leaving tests out, every exclusion given, since each leaves its
    /// tests out whatever else does (see <see cref="Excluding"/>); the last value the args give -E; and the value
    /// they give -LE where it is their only one and the test preset they name, if any, was read and adds none,
    /// since ctest leaves out only a test every one matches. Beside --union or --rerun-failed ctest reads the
    /// options otherwise, and nothing is judged there: anything given beside them that they void is refused
    /// already. Whether one value leaves out every test another chooses is told from their spelling alone (see
    /// <see cref="Ctest.Covers"/>), as written, before any placeholder is filled in: two patterns that match alike
    /// spelled otherwise are not refused, since a guess could refuse a selection that runs. Nor is a filter a test
    /// preset sets read for what it matches, nor are the args judged alone: they run as their author wrote them.
    /// </remarks>
    private static void RefuseChoosingNone(
        ResolvedTestInvocation invocation,
        IReadOnlyList<string> filters,
        IReadOnlyList<string> excludes,
        IReadOnlyList<string> labels,
        PresetBeside preset)
    {
        if (Ctest.Unites(invocation.Runner, invocation.Args) || Ctest.RerunsFailed(invocation.Runner, invocation.Args))
        {
            return;
        }

        var chosen = new List<Choice>();
        var leftOut = new List<Choice>();

        if (filters.Count > 0 && Ctest.SelectionOf(invocation.Runner, invocation.FilterArg) is { Excludes: false } filterOption)
        {
            // One value, its units joined - several reach ctest no other way - choosing what any unit names.
            chosen.Add(new Choice(filterOption, invocation.FilterArg!, string.Join(FilterUnits.JoinOf(invocation) ?? string.Empty, filters), "filter") { Units = filters });
        }

        if (Ctest.SelectionOf(invocation.Runner, invocation.LabelArg) is { Excludes: false, Narrows: true } labelOption)
        {
            chosen.AddRange(labels.Select(label => new Choice(labelOption, invocation.LabelArg!, label, "label")));
        }

        if (Ctest.SelectionOf(invocation.Runner, invocation.ExcludeArg) is { Excludes: true } excludeOption)
        {
            leftOut.AddRange(excludes.Select(exclude => new Choice(excludeOption, invocation.ExcludeArg!, exclude, "exclusion")));
        }

        foreach (var (option, values) in Ctest.SelectionsIn(invocation.Runner, invocation.Args))
        {
            var read = values.Where(value => value.Length > 0).ToList();

            if (!option.Excludes && option.Narrows)
            {
                chosen.AddRange(read.Select(value => Choice.InArgs(option, value)));
            }
            else if (!option.Narrows && values[^1].Length > 0)
            {
                (option.Excludes ? leftOut : chosen).Add(Choice.InArgs(option, values[^1]));
            }
            else if (option.Narrows && read.Count == 1 && !preset.MayAdd(option.PresetFilter))
            {
                leftOut.Add(Choice.InArgs(option, read[0]));
            }
        }

        foreach (var choice in chosen)
        {
            // A value of several units chooses what any of them names: it chooses none only where each is left out.
            var units = choice.Units ?? [choice.Value];
            var covered = units
                .Select(unit => (Unit: unit, By: leftOut.FirstOrDefault(exclusion => !(choice.FromArgs && exclusion.FromArgs)
                    && exclusion.Option.Reads == choice.Option.Reads
                    && Ctest.Covers(unit, exclusion.Value))))
                .ToList();

            if (covered.Any(unit => unit.By is null))
            {
                continue;
            }

            if (covered is [var (only, exclusion)])
            {
                var within = string.Equals(only, exclusion!.Value, StringComparison.Ordinal)
                    ? string.Empty
                    : $", since ctest finds '{exclusion.Value}' in all '{only}' matches";

                throw new HarnessException(
                    HarnessExit.UsageError,
                    $"{choice.Said(start: true)} chooses only tests {Matching(choice.Option)}, and {exclusion.Said(start: false)} "
                    + $"leaves every one of them out{within}, so ctest would choose no test - and say so only once the leg had "
                    + "been built for it. Take one of them out.");
            }

            throw new HarnessException(
                HarnessExit.UsageError,
                $"{choice.Said(start: true)} chooses only tests {Matching(choice.Option, "one of its units")}, and "
                + ReportText.Clauses(covered.Select(unit => $"{unit.By!.Said(start: false)} leaves out every test '{unit.Unit}' chooses"), "and")
                + ", so ctest would choose no test - and say so only once the leg had been built for it. Take one of them out.");
        }
    }

    /// <summary>Which tests one of ctest's options chooses with <paramref name="value"/>, to end a sentence that names it.</summary>
    private static string Matching(Ctest.Selection option, string value = "it")
        => option.Reads == Ctest.Part.Label ? $"carrying a label that matches {value}" : $"whose name matches {value}";

    /// <summary>
    /// The exclusions <paramref name="invocation"/>'s own args apply: each value they give its exclusion option, in
    /// any spelling and form the runner reads (<see cref="Ctest.Values"/>) - the last alone where ctest keeps the
    /// last of an option given twice, and every one where it reads each, a test then left out only where it matches
    /// them all - each split where the invocation declares an <c>excludeJoin</c>; an empty one leaves nothing out.
    /// </summary>
    /// <param name="invocation">A merged test invocation.</param>
    /// <returns>The exclusions, in the order the args give them; none where the invocation declares no excludeArg.</returns>
    public static IReadOnlyList<string> ExclusionsOf(ResolvedTestInvocation invocation)
    {
        ArgumentNullException.ThrowIfNull(invocation);

        if (string.IsNullOrWhiteSpace(invocation.ExcludeArg))
        {
            return [];
        }

        var option = Ctest.SelectionOf(invocation.Runner, invocation.ExcludeArg);
        var own = Ctest.Values(invocation.Args, option?.Spellings ?? [OptionValues.NameOf(invocation.ExcludeArg)]).Values;
        var read = option is { Narrows: false } ? own.TakeLast(1) : own;

        return [.. read.SelectMany(value => invocation.ExcludeJoin is { Length: > 0 } join ? value.Split(join) : [value]).Where(value => value.Length > 0)];
    }

    /// <summary>
    /// The invocation's args, and the exclusions to add after them, each after an excludeArg of its own.
    /// </summary>
    /// <param name="invocation">The resolved invocation.</param>
    /// <param name="given">The exclusions the caller asked for.</param>
    /// <param name="preset">A ctest test preset the args name.</param>
    /// <remarks>
    /// Each exclusion given leaves its tests out, whatever else leaves tests out beside it; where none is
    /// given, the args are the author's own, run as written. Several given reach a runner that declares an
    /// <c>excludeJoin</c> as one value joined by it.
    /// <para>
    /// ctest reads each value its args already give the option beside those given: as one more a test must
    /// match where it names labels, and keeping the last where it names tests. So each value the args give
    /// -LE, in any spelling and form, takes the exclusions given as one more alternative - "(A and B) or C"
    /// is "(A or C) and (B or C)", measured with ctest 4.3.2 - and the last value they give -E alone takes
    /// them, the others being read by nothing already. Written in place, each as the author spelled it.
    /// Beside another given apart with no join to give them as one, ctest is refused rather than run on a
    /// selection nobody asked for, and so it is beside a test preset that leaves tests out the same way.
    /// </para>
    /// <para>
    /// Another runner's reading of its option given twice is its own: where it declares a join, the values
    /// its args give are lifted out and joined with those given, as the exclusions they are.
    /// </para>
    /// </remarks>
    private static (IReadOnlyList<string> Args, IReadOnlyList<string> Exclusions) Excluding(
        ResolvedTestInvocation invocation,
        IReadOnlyList<string> given,
        PresetBeside preset)
    {
        if (given.Count == 0)
        {
            return (invocation.Args, []);
        }

        if (string.IsNullOrWhiteSpace(invocation.ExcludeArg))
        {
            throw new HarnessException(
                HarnessExit.UsageError,
                "An exclusion was given, but the test settings declare no excludeArg, so nothing "
                + "knows how to pass one to this runner.");
        }

        var join = invocation.ExcludeJoin is { Length: > 0 } declared ? declared : null;
        var option = Ctest.SelectionOf(invocation.Runner, invocation.ExcludeArg);
        var (own, others) = Ctest.Values(invocation.Args, option?.Spellings ?? [OptionValues.NameOf(invocation.ExcludeArg)]);

        if (own.Count + given.Count > 1 && join is null && option is not null)
        {
            throw new HarnessException(
                HarnessExit.UsageError,
                $"{own.Count + given.Count} exclusions would reach ctest apart, each after {invocation.ExcludeArg}, of which it "
                + $"{option.GivenTwice} - never what each leaves out. Declare \"excludeJoin\": \"{Ctest.ExcludeJoin}\" in the test "
                + "settings, so they reach it as one regular expression.");
        }

        if (own.Count + given.Count <= 1 || join is null)
        {
            RefuseBeside(invocation, preset, option, "An exclusion", sameFilterRefuses: true);

            return (invocation.Args, given);
        }

        // Joined with those given, an empty one matches every name or label, and would leave out every test.
        RefuseBlank(own, "An exclusion in the test settings' args");

        if (option is null)
        {
            return (others, [string.Join(join, own.Concat(given))]);
        }

        RefuseBeside(invocation, preset, option, "An exclusion", sameFilterRefuses: true);

        if (own.Count == 0)
        {
            return (invocation.Args, [string.Join(join, given)]);
        }

        return (Ctest.Appended(invocation.Args, option.Spellings, join + string.Join(join, given), lastOnly: !option.Narrows), []);
    }

    /// <summary>
    /// A ctest test preset an invocation's args name, its placeholders filled in, read - once, and only where an
    /// option given beside it asks - from the directory ctest starts in.
    /// </summary>
    private sealed class PresetBeside(ResolvedTestInvocation invocation, IFileSystem? fileSystem, LegPaths? paths, string? workingDirectory)
    {
        private readonly string? _name = Named(invocation, paths);

        private (IReadOnlySet<string>? Filters, string? Unread)? _read;

        /// <summary>
        /// Whether the preset the args name may set <paramref name="presetFilter"/> itself: it does, or it was not read -
        /// nothing given beside it asked - or could not be. False where the args name none.
        /// </summary>
        public bool MayAdd(string presetFilter)
            => _name is not null && (_read is not { } read || read.Filters is not { } filters || filters.Contains(presetFilter));

        /// <summary>The preset the args name, its placeholders filled in as every other argument's are, where the leg is in hand.</summary>
        private static string? Named(ResolvedTestInvocation invocation, LegPaths? paths)
            => Ctest.PresetIn(invocation.Runner, invocation.Args) is { } written && paths is not null
                ? LegPathNames.Expand(written, paths, "test.args")
                : Ctest.PresetIn(invocation.Runner, invocation.Args);

        /// <summary>
        /// Refuses <paramref name="what"/>, given as <paramref name="option"/>, where the preset takes the union of
        /// the tests its filters choose - which voids every option that chooses tests - where it sets the same filter
        /// itself and <paramref name="sameFilterRefuses"/>, where it chooses tests by name and the option is -E beside
        /// --union in the args, or where it could not be read to say. ctest combines a preset's filter with the command
        /// line's so that neither chooses the tests it names: measured, a preset's label exclusion and -LE leave out
        /// only a test both match, and -E and -R replace the preset's.
        /// </summary>
        public void Refuse(Ctest.Selection option, string what, bool sameFilterRefuses)
        {
            if (_name is null)
            {
                return;
            }

            _read ??= fileSystem is null || paths is null
                ? (null, "nothing here reads the preset files")
                : CtestPresets.FiltersOf(fileSystem, StartDirectory(workingDirectory, paths.TreeRoot), _name);

            var (filters, unread) = _read.Value;

            if (filters is null)
            {
                throw new HarnessException(
                    HarnessExit.UsageError,
                    $"{what} was given, and the test settings run ctest with test preset '{_name}', which could not be read to say "
                    + $"what it chooses itself: {unread}. Declare it in the preset, or run ctest without one.");
            }

            if (filters.Contains(CtestPresets.Union))
            {
                throw new HarnessException(
                    HarnessExit.UsageError,
                    $"{what} was given, and the test settings run ctest with test preset '{_name}', which takes the union of the "
                    + "tests its filters choose: measured, ctest then runs tests none of -R, -L, -E and -LE would. Declare it in "
                    + "the preset, or run ctest without one.");
            }

            if (sameFilterRefuses && filters.Contains(option.PresetFilter))
            {
                throw new HarnessException(
                    HarnessExit.UsageError,
                    $"{what} was given, and the test settings run ctest with test preset '{_name}', which sets "
                    + $"filter.{option.PresetFilter} itself; given that and {option.Spellings[0]}, ctest {option.GivenTwice}. Declare "
                    + "it in the preset, or run ctest without one.");
            }

            if (option.ReadBesideUnion && Ctest.Unites(invocation.Runner, invocation.Args) && filters.Contains(Ctest.ByNamePresetFilter))
            {
                throw new HarnessException(
                    HarnessExit.UsageError,
                    $"{what} was given as {option.Spellings[0]}, and the test settings run ctest with --union and test preset "
                    + $"'{_name}', which sets filter.{Ctest.ByNamePresetFilter}: beside both - measured with ctest 4.3.2 - "
                    + $"{option.Spellings[0]} narrows only the tests that filter chooses, and ctest also runs every test -I picks, "
                    + "every test where the args give no -I. Take --union out of the args.");
            }
        }
    }

    /// <summary>A value one of ctest's options is given that chooses tests, or leaves them out.</summary>
    /// <param name="Option">The option.</param>
    /// <param name="Spelled">The option as the test settings declare it, or its first spelling for a value the args give.</param>
    /// <param name="Value">The value.</param>
    /// <param name="Given">What was given as it - the filter, a label or an exclusion - or null for the args' own.</param>
    private sealed record Choice(Ctest.Selection Option, string Spelled, string Value, string? Given)
    {
        /// <summary>The filter's units the value joins, each one choice of its own; null for a value that is one.</summary>
        public IReadOnlyList<string>? Units { get; init; }

        /// <summary>A value the args give <paramref name="option"/>, spelled as the option first is.</summary>
        public static Choice InArgs(Ctest.Selection option, string value) => new(option, option.Spellings[0], value, Given: null);

        /// <summary>Whether the args give it, rather than the filter, a label or an exclusion given.</summary>
        public bool FromArgs => Given is null;

        /// <summary>The value, as a sentence names it, starting one where <paramref name="start"/>.</summary>
        public string Said(bool start)
            => FromArgs
                ? $"{Spelled} '{Value}' in the test settings' args"
                : $"{(start ? "The" : "the")} {Given} '{Value}', given with {Spelled},";
    }

    /// <summary>
    /// The directory a test runner starts in: <paramref name="workingDirectory"/>, the command's own, made
    /// whole against <paramref name="treeRoot"/>, or the tree root where it names none. Made whole on the
    /// machine that starts the runner, so one rooted but not whole - '\tests' on Windows - is on the tree's
    /// own drive, never on whichever drive this process happens to be on.
    /// </summary>
    /// <param name="workingDirectory">The command's working directory, as <see cref="CommandFor"/> gives it.</param>
    /// <param name="treeRoot">The leg's tree root.</param>
    public static string StartDirectory(string? workingDirectory, string treeRoot)
        => Path.GetFullPath(workingDirectory ?? treeRoot, treeRoot);

    /// <summary>
    /// The working directory <paramref name="invocation"/> declares, its names - <c>{buildDir}</c> and the rest - filled in
    /// from <paramref name="paths"/>, and read against the tree where it is relative; <see langword="null"/> where it
    /// declares none, and its runner starts at the tree root. One of the leg's compilers it names stands as written
    /// ahead of the leg's build: see <see cref="LegCompilers.AheadOfTheBuild"/>.
    /// </summary>
    /// <param name="invocation">The test invocation.</param>
    /// <param name="paths">The directories of the leg - or of a copy of its tree - its tests run against.</param>
    public static string? WorkingDirectoryFor(ResolvedTestInvocation invocation, LegPaths paths)
    {
        ArgumentNullException.ThrowIfNull(invocation);
        ArgumentNullException.ThrowIfNull(paths);

        return invocation.WorkingDirectory is { Length: > 0 } declared
            ? Rooted(LegPathNames.Expand(declared, paths, "test.workingDirectory"), paths.TreeRoot)
            : null;
    }

    /// <summary>
    /// The environment a leg's test runner starts in: what its host gives the leg - its <c>env</c>, with the developer
    /// environment its toolchain names set up over it - and the invocation's own over both.
    /// </summary>
    /// <param name="hostEnvironment">What the leg's host gives it.</param>
    /// <param name="invocationEnvironment">What the test invocation sets.</param>
    public static IReadOnlyDictionary<string, string?> EnvironmentFor(
        IReadOnlyDictionary<string, string> hostEnvironment,
        IReadOnlyDictionary<string, string> invocationEnvironment)
        => PhaseEnvironment.Layered(hostEnvironment, invocationEnvironment);

    /// <summary>
    /// <paramref name="path"/> read against <paramref name="treeRoot"/> when it is relative, and as
    /// written when it is already rooted - which on Windows may still lack a drive, for the machine
    /// that starts the runner to make whole.
    /// </summary>
    /// <remarks>
    /// So a working directory can be written either way: <c>{buildDir}</c> expands to an absolute
    /// path already, while a plain <c>tests/integration</c> means what every other path in the
    /// configuration means, which is somewhere under the tree.
    /// </remarks>
    private static string Rooted(string path, string treeRoot)
        => Path.IsPathRooted(path) ? path : Path.Combine(treeRoot, path);

    /// <summary>
    /// The invocation a leg's tests use on <paramref name="platformKey"/>: its runner - empty when the
    /// settings name none there - and the environment that runner starts in.
    /// </summary>
    /// <param name="settings">The test settings.</param>
    /// <param name="platformKey">The operating system the leg runs on.</param>
    /// <remarks>
    /// Read by the same merge <see cref="Resolve"/> uses, and without its refusals: a survey asks
    /// which program a host must have, and settings that name none are the test command's to refuse,
    /// in its own words, when somebody runs it.
    /// </remarks>
    public static ResolvedTestInvocation InvocationFor(TestConfig settings, string platformKey)
    {
        ArgumentNullException.ThrowIfNull(settings);

        return Merge(settings.All, SectionFor(settings, platformKey));
    }

    /// <summary>
    /// The section of <paramref name="settings"/> for one operating system, if it has one: found by the one rule every name
    /// of a system is compared by (<see cref="PlatformNames.Same"/>), as a leg's os is checked and compared everywhere else.
    /// </summary>
    private static TestInvocation? SectionFor(TestConfig settings, string platformKey)
        => PlatformNames.Same(platformKey, PlatformNames.Windows) ? settings.Windows
            : PlatformNames.Same(platformKey, PlatformNames.Linux) ? settings.Linux
            : PlatformNames.Same(platformKey, PlatformNames.MacOs) ? settings.Macos
            : null;

    /// <summary>
    /// What a leg of <paramref name="changed"/> inside an isolation leaves out (<see cref="TestInvocation.OwnIsolation"/>) that the same leg of <paramref name="config"/>
    /// runs: each leg by what its tests resolve to (<see cref="SettingsFor"/>), so a list it comes by as its own test section goes, as it moves to another project or to
    /// another system is as one written for it. A leg <paramref name="config"/> has none of is held to what the project it builds has there, and to nothing where that
    /// has no such project either.
    /// </summary>
    /// <param name="config">The configuration that says what may be left out.</param>
    /// <param name="changed">The one that is held to it.</param>
    internal static IReadOnlyList<(string Leg, string Test)> LeftOutMore(HarnessConfig config, HarnessConfig changed)
        => [.. changed.Legs
            .SelectMany(named =>
            {
                var (name, leg) = named;
                var project = VariantKey.ProjectFor(changed, leg);
                var allowed = config.Legs.TryGetValue(name, out var stood)
                    ? Of(SettingsFor(config, stood, VariantKey.ProjectFor(config, stood)), stood.Os)
                    : Of(config.Projects.FirstOrDefault(one => string.Equals(one.Name, project?.Name, StringComparison.Ordinal))?.Test, leg.Os);

                return Of(SettingsFor(changed, leg, project), leg.Os).Except(allowed, StringComparer.Ordinal).Select(test => (Leg: name, Test: test));
            })
            .Order()];

    /// <summary>What a leg on <paramref name="system"/> with these settings leaves out inside an isolation.</summary>
    private static IReadOnlyList<string> Of(TestConfig? settings, string system)
        => settings is null ? [] : InvocationFor(settings, system).OwnIsolation ?? [];

    private static ResolvedTestInvocation Merge(TestInvocation? all, TestInvocation? platform)
        => new(
            platform?.Runner ?? all?.Runner ?? string.Empty,
            platform?.Args ?? all?.Args ?? [],
            platform?.FilterArg ?? all?.FilterArg,
            platform?.ExcludeArg ?? all?.ExcludeArg,
            platform?.ExcludeJoin ?? all?.ExcludeJoin,
            platform?.LabelArg ?? all?.LabelArg,
            platform?.Cores ?? all?.Cores,
            platform?.CoresArgs ?? all?.CoresArgs ?? [],
            platform?.CoresEnv ?? all?.CoresEnv ?? [],
            platform?.Env ?? all?.Env ?? [],
            platform?.SuccessPattern ?? all?.SuccessPattern ?? string.Empty,
            platform?.CountPattern ?? all?.CountPattern,
            platform?.WorkingDirectory ?? all?.WorkingDirectory,
            platform?.TestSet ?? all?.TestSet,
            platform?.RemoteExcludes ?? all?.RemoteExcludes ?? [],
            platform?.SetUp ?? all?.SetUp ?? [],
            platform?.KeepOnFailure ?? all?.KeepOnFailure ?? [],
            platform?.KeepOnFailureCapBytes ?? all?.KeepOnFailureCapBytes,
            platform?.Results ?? all?.Results ?? [],
            FilterJoin: platform?.FilterJoin ?? all?.FilterJoin,
            Matchers: platform?.Matchers ?? all?.Matchers ?? [],
            Shard: platform?.Shard ?? all?.Shard,
            OwnIsolation: platform?.OwnIsolation ?? all?.OwnIsolation ?? []);
}

/// <summary>One test invocation, with every field decided.</summary>
/// <param name="Runner">The test runner to start.</param>
/// <param name="Args">Its arguments.</param>
/// <param name="FilterArg">The argument that introduces a filter, or null.</param>
/// <param name="ExcludeArg">The argument that introduces an exclusion, or null.</param>
/// <param name="ExcludeJoin">What joins several exclusions into one value after it; null or empty to give each its own.</param>
/// <param name="LabelArg">The argument that introduces a label the tests to run must carry, or null.</param>
/// <param name="Cores">The core count this invocation asks for, or null to take the host's.</param>
/// <param name="CoresArgs">Arguments carrying the core count, with <c>{cores}</c> to replace.</param>
/// <param name="CoresEnv">Variables to set to the core count.</param>
/// <param name="Env">Environment for the invocation.</param>
/// <param name="SuccessPattern">What must appear in the runner's own output for this to pass.</param>
/// <param name="CountPattern">What captures how many tests ran, or null.</param>
/// <param name="WorkingDirectory">Where the runner starts, or null for the leg's tree root.</param>
/// <param name="TestSet">Which of the project's test sets it runs, or null for the shared one.</param>
/// <param name="RemoteExcludes">What a leg on a host reached through a transport leaves out beside what it is asked to.</param>
/// <param name="OwnIsolation">What a leg that runs inside the operating system's isolation leaves out beside that, for each starts one of its own.</param>
/// <param name="SetUp">The set-ups a leg running it brings up around its work, where the run is asked to set up.</param>
/// <param name="KeepOnFailure">What a run keeping evidence copies out of the build directory when it does not pass.</param>
/// <param name="KeepOnFailureCapBytes">The most to keep in all, in bytes, or null for the default cap.</param>
/// <param name="Results">The structured results files the runner writes, read where they are where the run does not pass.</param>
/// <param name="FilterJoin">
/// What joins several filter units into one value after <paramref name="FilterArg"/>, as the settings declare it: empty to
/// give each its own, and null where they declare none - the runner's own join then, where the harness knows the runner
/// (<see cref="FilterUnits.JoinOf"/>), and each its own for any other.
/// </param>
/// <param name="Matchers">The problem matchers the invocation names, which read its tests beside those no runner or invocation names.</param>
/// <param name="Shard">How its tests are run in shards, where it says so itself; null where its runner decides that.</param>
public sealed record ResolvedTestInvocation(
    string Runner,
    IReadOnlyList<string> Args,
    string? FilterArg,
    string? ExcludeArg,
    string? ExcludeJoin,
    string? LabelArg,
    int? Cores,
    IReadOnlyList<string> CoresArgs,
    IReadOnlyList<string> CoresEnv,
    EnvironmentVariables Env,
    string SuccessPattern,
    string? CountPattern,
    string? WorkingDirectory = null,
    string? TestSet = null,
    IReadOnlyList<string>? RemoteExcludes = null,
    IReadOnlyList<SetUpUse>? SetUp = null,
    IReadOnlyList<string>? KeepOnFailure = null,
    long? KeepOnFailureCapBytes = null,
    IReadOnlyList<string>? Results = null,
    string? FilterJoin = null,
    IReadOnlyList<string>? Matchers = null,
    ShardForm? Shard = null,
    IReadOnlyList<string>? OwnIsolation = null)
{
    /// <summary>The command of each program that runs its tests.</summary>
    public const string TestCommandName = "test";

    /// <summary>
    /// Whether this runs <paramref name="program"/>'s tests: its runner is that program by its name, however its path is
    /// spelled, as the one reading of a program's name reads it (<see cref="Processes.ProgramTable.IsNamed"/>), and the first
    /// of its args that is no option is <c>test</c>.
    /// </summary>
    /// <param name="program">The program: <c>dotnet</c>, <c>dart</c>.</param>
    public bool RunsTestsOf(string program)
        => Processes.ProgramTable.IsNamed(Runner, program)
            && string.Equals(Args.FirstOrDefault(argument => !argument.StartsWith('-')), TestCommandName, StringComparison.Ordinal);
}

/// <summary>A test invocation ready to start.</summary>
/// <param name="Program">The runner to start.</param>
/// <param name="Arguments">Its arguments, one element each, never a shell string.</param>
/// <param name="Environment">The environment it runs with.</param>
/// <param name="WorkingDirectory">Where it starts, or null for the leg's tree root.</param>
public sealed record TestCommand(
    string Program,
    IReadOnlyList<string> Arguments,
    EnvironmentVariables Environment,
    string? WorkingDirectory = null);
