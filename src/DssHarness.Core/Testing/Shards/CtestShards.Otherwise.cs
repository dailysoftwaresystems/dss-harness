using DssHarness.Core.Build;
using DssHarness.Core.Codebase;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;
using DssHarness.Core.Output;
using DssHarness.Core.Results;
using DssHarness.Core.Testing.Affected;

namespace DssHarness.Core.Testing.Shards;

public sealed partial class CtestShards
{
    /// <summary>What a framework's own CMake code names the one entry of a program by that is not built, whose tests it asks the program for once it is.</summary>
    private const string NotBuilt = "_NOT_BUILT";

    /// <summary>
    /// <paramref name="started"/> with what the change changes of how the build is made (<see cref="SplitTests.Changed"/>): each entry whose command names a file the build makes otherwise, each whose
    /// command or properties are not what they were or that was none, held against what ctest lists of the build as it was configured before the change, and each that needs a fixture one of those sets
    /// up. An entry its framework asked the program for, once built, is none ctest listed before: its program and what its framework's code writes for it say of it.
    /// </summary>
    /// <param name="tests">The leg's tests, built.</param>
    /// <param name="listed">The entries.</param>
    /// <param name="started">What they start.</param>
    /// <param name="isListed">Whether ctest lists them, and so listed those of the build before; else each is the one it was.</param>
    /// <param name="cancellationToken">Stops the build's answer.</param>
    private static async Task<StartedPrograms> StartedOtherwiseAsync(SplitTests tests, IReadOnlyList<CtestTest> listed, StartedPrograms started, bool isListed, CancellationToken cancellationToken)
    {
        if (tests.Changed is not { } changed)
        {
            return started;
        }

        var ways = new Dictionary<string, (IReadOnlyList<AffectedChange> Changes, IReadOnlyList<AffectedStep> Steps)>(started.Files);
        var changes = await changed(Running, cancellationToken).ConfigureAwait(false);

        if (changes.Why is { } untold)
        {
            return started with { Otherwise = new($"what the change makes otherwise of the build is not told: {untold}") };
        }

        // None of the changes is one its build is made by.
        if (changes.Files.Count + changes.Taken.Count + changes.Programs.Count == 0)
        {
            return changes.NotRead is { } unread ? started with { Otherwise = new((string?)null) { NotRead = unread } } : started;
        }

        var build = tests.BuildDirectory!;

        if (changes.Files.Count == 0 || !isListed)
        {
            return MadeOtherwise(tests, listed, started, changes, ways, build, null);
        }

        var comparison = PathCase.ComparisonOf(started.Files);
        var command = tests.Command with
        {
            Arguments = [.. tests.Command.Arguments.Select(Before), CtestEntries.ShowOnly],
            WorkingDirectory = tests.Command.WorkingDirectory is { } directory ? Before(directory) : null,
        };

        if (command.Arguments.SkipLast(1).SequenceEqual(tests.Command.Arguments, StringComparer.Ordinal) && command.WorkingDirectory == tests.Command.WorkingDirectory)
        {
            return started with { Otherwise = new("how the build is made changed, and the command its tests run by names no build directory, so which were registered before is not told") };
        }

        var answer = await tests.Ask(command, cancellationToken).ConfigureAwait(false);
        var read = answer.ExitCode != 0 || string.IsNullOrWhiteSpace(answer.Output) ? CtestRead.Refused(answer.Said) : CtestEntries.Read(answer.Output);

        if (read.Tests is not { } were)
        {
            return started with { Otherwise = new($"how the build is made changed, and ctest could not list the tests as they were registered before: {read.Why}") };
        }

        return MadeOtherwise(tests, listed, started, changes, ways, build, were);

        // Those of the build's programs that run what changed, each with the way there.
        IReadOnlyList<string> Running(IReadOnlyList<string> programs)
        {
            if (tests.Reached is not { } answer || answer.Files.Count + answer.Tests.Count == 0)
            {
                return [];
            }

            var made = started.Made.ToDictionary(program => program.File, started.Files);
            var to = new ProgramWays(started, answer);

            foreach (var program in programs)
            {
                if (made.TryGetValue(program, out var one) && to.To(one) is { } way)
                {
                    ways[program] = (way.Changes, way.Steps);
                }
            }

            return [.. ways.Keys];
        }

        string Before(string word) => InStead(word, build, changes.Before, comparison);
    }

    /// <summary>
    /// <paramref name="started"/> with each entry of <paramref name="listed"/> that <paramref name="changes"/> come to: by what its command names, and where <paramref name="were"/>, the entries of the side
    /// before, are given, by how it is registered.
    /// </summary>
    private static StartedPrograms MadeOtherwise(
        SplitTests tests,
        IReadOnlyList<CtestTest> listed,
        StartedPrograms started,
        BuildChanges changes,
        IReadOnlyDictionary<string, (IReadOnlyList<AffectedChange> Changes, IReadOnlyList<AffectedStep> Steps)> ways,
        string build,
        IReadOnlyList<CtestTest>? were)
    {
        var comparison = PathCase.ComparisonOf(started.Files);
        var answer = tests.Reached!;
        var said = changes.Files.ToHashSet(StringComparer.Ordinal);

        // What says how the build is made, which what no step makes otherwise comes from.
        IReadOnlyList<AffectedChange> asked = [.. Work.Each(answer.Changes).Where(change => said.Contains(change.Path))];
        IReadOnlyList<AffectedStep> begins = asked.Count == 0 ? [] : [new(CodeGraphIds.FileId(asked[0].Path), asked[0].Path, "changed how the build is made")];
        var changesOf = Work.Each(answer.Changes).ToLookup(change => change.Path, StringComparer.Ordinal);
        var asks = new Lazy<Dictionary<string, string>>(Asks);
        var before = (were ?? []).ToLookup(test => test.Name, StringComparer.Ordinal);
        var (added, addedBefore) = were is null ? (before.ToLookup(_ => string.Empty, _ => string.Empty), before.ToLookup(_ => string.Empty, _ => string.Empty)) : (AddedIn(tests.Files, build, changes.Said), AddedIn(tests.Files, changes.Before, changes.Said));
        var units = new Dictionary<string, (List<AffectedChange> Changes, IReadOnlyList<AffectedStep> Path)>(StringComparer.Ordinal);
        var named = new HashSet<string>(started.Files);
        var back = new HashSet<string>(started.Files);
        var taken = changes.Taken.ToDictionary(file => SpeltPath.ByName(file, tests.Tree), started.Files);

        foreach (var entry in listed)
        {
            Work.Step();

            var start = entry.Property("WORKING_DIRECTORY")?.Value.Shown is [var given] ? given : tests.Start;
            var files = Work.Each((entry.Command ?? []).Concat(entry.Property("REQUIRED_FILES")?.Value.Shown ?? [])).Select(word => SpeltPath.Whole(word, start)).OfType<string>().ToList();
            named.UnionWith(files);

            if (files.FirstOrDefault(changes.Made.ContainsKey) is { } made)
            {
                Reaches(entry, made, $"runs {Named(made)}");
                Meet(units[entry.Name].Changes, files);
            }
            else if (were is null || before[entry.Name].Any(was => IsAsBefore(entry, was)))
            {
                continue;
            }
            else if (started.Of.GetValueOrDefault(entry.Name)?.Select(program => program.Target).OfType<string>().FirstOrDefault(target => before.Contains(target + NotBuilt)) is { } target)
            {
                if (!asks.Value.TryGetValue(target, out var writes))
                {
                    continue;
                }

                Reaches(entry, writes, $"is registered by {Named(writes)}");
            }
            else
            {
                Reaches(entry, null, before.Contains(entry.Name) ? "is registered with another command or other properties than before" : "is new to the build");
            }
        }

        return started with
        {
            Otherwise = new((string?)null)
            {
                Units = units.ToDictionary(unit => unit.Key, unit => ((IReadOnlyList<AffectedChange>)[.. unit.Value.Changes.Distinct()], unit.Value.Path), StringComparer.Ordinal),
                Programs = changes.Programs.ToHashSet(started.Files),
                Files = changes.Files,
                Taken = changes.Taken,
                Hidden = changes.Hidden,
                Unasked = changes.Unasked,
                IsOtherwise = changes.Made.Count > 0,
                Unread = [.. changes.Unread.Where(file => !named.Contains(file) && !IsAsked(Path.GetFileName(file))).Select(Named).Order(StringComparer.Ordinal)],
            },
        };

        // Every changed file the unit's own lead back to, but those another led back to before it: each file is gone back from once.
        void Meet(List<AffectedChange> by, IReadOnlyList<string> files)
        {
            var left = new Queue<string>(files.Where(changes.Made.ContainsKey));

            while (left.TryDequeue(out var at))
            {
                Work.Step();

                if (!back.Add(at))
                {
                    continue;
                }

                // A program made otherwise may run a change of its own too.
                if (ways.TryGetValue(at, out var way))
                {
                    by.AddRange(way.Changes);
                }

                if (changes.From.TryGetValue(at, out var from))
                {
                    from.ForEach(left.Enqueue);
                }
                else if (way.Changes is null && !changes.Made.ContainsKey(at))
                {
                    by.AddRange(FromOf(at).Changes);
                }
            }
        }

        // Ctest gives no command of a program that is not built, so that is held by what CMake wrote for ctest of both.
        bool IsAsBefore(CtestTest test, CtestTest was)
            => PropertiesOf(test) == PropertiesOf(was)
                && (added.Contains(test.Name) || addedBefore.Contains(test.Name) ? added[test.Name].SequenceEqual(addedBefore[test.Name], StringComparer.Ordinal)
                    : was.Command is not null && CommandOf(test) == CommandOf(was));

        string CommandOf(CtestTest test) => changes.Said(string.Join('\n', test.Command ?? []));

        string PropertiesOf(CtestTest test) => changes.Said(string.Join('\n', test.Properties.Select(property => $"{property.Name}={string.Join(';', property.Value.Shown ?? [])}").Order(StringComparer.Ordinal)));

        // By a target, what its framework's code writes to register its tests by: a name that begins with the target's.
        Dictionary<string, string> Asks()
        {
            var asked = new Dictionary<string, string>(StringComparer.Ordinal);

            foreach (var file in Work.Each(changes.Made.Keys).Where(file => IsAsked(Path.GetFileName(file))))
            {
                var name = Path.GetFileName(file);

                for (var at = name.IndexOfAny(['[', '_', '-']); at >= 0; at = name.IndexOfAny(['[', '_', '-'], at + 1))
                {
                    _ = asked.TryAdd(name[..at], file);
                }
            }

            return asked;
        }

        static bool IsAsked(string name) => name.EndsWith(".cmake", StringComparison.Ordinal) && (name.Contains("_include", StringComparison.Ordinal) || name.Contains("_tests", StringComparison.Ordinal));

        string Named(string file) => PathContainment.Forward(SpeltPath.Relative(build, file, comparison));

        AffectedStep Runs(CtestTest entry, string said) => new($"ctest:{entry.Name}", $"ctest's '{entry.Name}'", said);

        // The unit by the way from a change to what it runs or is registered by; with none, by how the build is made.
        void Reaches(CtestTest entry, string? made, string how)
        {
            var steps = new List<AffectedStep>();
            var met = new HashSet<string>(started.Files);
            var at = made;

            for (; at is not null && met.Add(at) && changes.Made.TryGetValue(at, out var by); at = by.From)
            {
                Work.Step();
                steps.Add(new($"build:{Named(at)}", Named(at), by.Said));
            }

            steps.Reverse();
            var (from, way) = FromOf(at ?? string.Empty);
            _ = units.TryAdd(entry.Name, ([.. from], [.. way, .. steps, Runs(entry, how)]));
        }

        // What a file no step makes comes to it by: a changed one, a program that runs what changed, and with neither what says how the build is made.
        (IReadOnlyList<AffectedChange> Changes, IReadOnlyList<AffectedStep> Steps) FromOf(string at)
            => taken.TryGetValue(at, out var file) ? ([.. changesOf[file]], [new(CodeGraphIds.FileId(file), file, "changed")])
                : ways.TryGetValue(at, out var way) ? way
                : (asked, begins);
    }

    /// <summary><paramref name="word"/> with <paramref name="before"/> where it names <paramref name="build"/>, whichever way its separators lean: once, for the one stands within the other.</summary>
    internal static string InStead(string word, string build, string before, StringComparison comparison)
        => word.Contains(build, comparison) ? word.Replace(build, before, comparison) : word.Replace(PathContainment.Forward(build), PathContainment.Forward(before), comparison);

    /// <summary>
    /// By its name, how CMake wrote each test of the build at <paramref name="directory"/> for ctest, its command in it, in order: read of the files its configure writes for ctest alone, of a form of CMake's own, and
    /// of each those of a subdirectory a line of one names.
    /// </summary>
    private static ILookup<string, string> AddedIn(IFileSystem files, string directory, Func<string, string> said)
    {
        const string File = "CTestTestfile.cmake", Adds = "add_test(", Goes = "subdirs(";
        string[] commands = [Adds, Goes, "set_tests_properties(", "if(", "else", "endif("];

        var added = new List<(string Name, string Text)>();
        var left = new Queue<string>([directory]);
        var met = new HashSet<string>(StringComparer.Ordinal);

        while (left.TryDequeue(out var within))
        {
            if (!met.Add(within) || !files.IsFileOrUnlooked(Path.Combine(within, File)))
            {
                continue;
            }

            string? name = null;
            var text = new List<string>();

            foreach (var line in files.ReadAllText(Path.Combine(within, File)).Split('\n').Append("endif()"))
            {
                Work.Step();

                // A word of a command may hold an end of a line: what it is goes on to the next command.
                var command = line.TrimStart();

                if (name is not null && commands.Any(begins => command.StartsWith(begins, StringComparison.Ordinal)))
                {
                    added.Add((name, said(string.Join('\n', text))));
                    name = null;
                }

                if (command.StartsWith(Adds, StringComparison.Ordinal))
                {
                    name = NameIn(command[Adds.Length..]);
                    text = [];
                }
                else if (command.StartsWith(Goes, StringComparison.Ordinal) && SpeltPath.Whole(command[Goes.Length..].TrimEnd().TrimEnd(')').Trim('"'), within) is { } below)
                {
                    left.Enqueue(below);
                }

                if (name is not null)
                {
                    text.Add(line);
                }
            }
        }

        return added.ToLookup(one => one.Name, one => one.Text, StringComparer.Ordinal);

        // [=[name]=], with as many signs as the name asks for; an older CMake writes it bare.
        static string NameIn(string rest)
        {
            if (rest.StartsWith('[') && rest.IndexOf('[', 1) is var opens and > 0 && rest[1..opens].Trim('=').Length == 0
                && rest.IndexOf($"]{rest[1..opens]}]", opens, StringComparison.Ordinal) is var closes and > 0)
            {
                return rest[(opens + 1)..closes];
            }

            return rest.IndexOfAny([' ', ')']) is var ends and > 0 ? rest[..ends].Trim('"') : rest.Trim('"');
        }
    }

    /// <summary>
    /// <paramref name="listing"/>, of a leg whose tests are a program's own (<see cref="IOwnOptions"/>) that its build makes, with what the change makes otherwise of that program by more than a compile of a
    /// changed file, as that build says it: then each of its units, for the build says which program is otherwise and not which of its tests. What the changes of its code alone reach is the graph's to tell.
    /// </summary>
    /// <param name="tests">The leg's tests, built.</param>
    /// <param name="listing">What the program listed.</param>
    /// <param name="cancellationToken">Stops the build's answer.</param>
    internal static async Task<TestListing> OfItsBuildAsync(SplitTests tests, TestListing listing, CancellationToken cancellationToken)
    {
        IReadOnlyList<CtestTest> one = [new CtestTest(string.Empty, [SpeltPath.Whole(tests.Command.Program, tests.Start) ?? tests.Command.Program, .. tests.Command.Arguments], [])];
        var started = await StartedOtherwiseAsync(tests, one, await StartedOfAsync(tests, one, cancellationToken).ConfigureAwait(false), isListed: false, cancellationToken).ConfigureAwait(false);

        if (started.Otherwise is { } otherwise && otherwise.Units.TryGetValue(string.Empty, out var way))
        {
            // One way for all of them, which ends in the program and not in one of its units.
            var runs = (way.Changes, (IReadOnlyList<AffectedStep>)[.. way.Path.SkipLast(1)]);
            started = started with { Otherwise = otherwise with { Units = listing.Units.Select(unit => unit.Name).Distinct(StringComparer.Ordinal).ToDictionary(name => name, _ => runs, StringComparer.Ordinal) } };
        }

        return listing with { Started = started };
    }

    /// <summary>The units of <paramref name="listing"/> that its build says are of a program made otherwise (<see cref="OfItsBuildAsync"/>), and what it does not tell; none where it was not asked.</summary>
    /// <param name="listing">What the program listed.</param>
    /// <param name="answer">What the changes reach.</param>
    internal static ProgramsReached ReachedByItsBuild(TestListing listing, AffectedAnswer answer)
    {
        ArgumentNullException.ThrowIfNull(listing);
        ArgumentNullException.ThrowIfNull(answer);

        if (listing.Started.Otherwise is not { } otherwise)
        {
            return ProgramsReached.None;
        }

        if (otherwise.Whole is { } whole)
        {
            return ProgramsReached.None with { Whole = whole };
        }

        var units = new List<UnitReached>();
        var said = new List<AffectedDoubt>();
        BuiltOtherwise(listing, answer, otherwise, units, said);

        return new ProgramsReached(units, said);
    }

    /// <summary>Takes each unit <paramref name="otherwise"/> names, by each change that may say how the build is made, and says what of the build no unit is known to read, or that nothing is otherwise.</summary>
    private static void BuiltOtherwise(TestListing listing, AffectedAnswer answer, StartedOtherwise otherwise, List<UnitReached> units, List<AffectedDoubt> said)
    {
        foreach (var unit in listing.Units)
        {
            Work.Step();

            if (otherwise.Units.TryGetValue(unit.Name, out var reached))
            {
                units.Add(new UnitReached(unit, reached.Changes, reached.Path));
            }
        }

        if (otherwise.NotRead is { } notRead)
        {
            Say(string.Empty, notRead);
        }

        if (otherwise.Unread.Count > 0)
        {
            Say(string.Empty, $"which test runs or reads {AffectedLeg.Quoted(otherwise.Unread)}, which the build makes otherwise than before, no build says, so none is chosen for it");
        }

        if (otherwise.Unasked.Count > 0)
        {
            Say(
                otherwise.Unasked.Count == 1 ? otherwise.Unasked[0] : string.Empty,
                $"what reads {AffectedLeg.Quoted(otherwise.Unasked)} is not told: no configure of this leg's build does, nor a step of it, so none is chosen for it but by a command that names it");
        }

        foreach (var (file, step, directory) in otherwise.Hidden)
        {
            var isProgram = otherwise.Programs.Contains(file);

            Say(
                isProgram ? string.Empty : file,
                directory is not null
                    ? $"whether the build's step '{step}' reads it is not told: its command names '{directory}', which holds it, and neither DEPENDS nor a DEPFILE says it, so none is chosen for it"
                    : $"what the build's step '{step}' makes {(isProgram ? $"by the program '{Path.GetFileName(file)}', which runs what changed," : "of it")} is not told, for that names no file it makes, so none is chosen for it");
        }

        if (otherwise.Unread.Count + otherwise.Units.Count > 0)
        {
            return;
        }

        foreach (var file in otherwise.Hidden.Count > 0 ? [] : otherwise.Taken)
        {
            Say(file, "a step of this leg's build makes files of it, and nothing a test runs of those, so none is chosen for it");
        }

        foreach (var program in otherwise.Programs.Where(_ => otherwise.Hidden.Count == 0))
        {
            Say(string.Empty, $"the program '{Path.GetFileName(program)}' runs what changed, and a step of this leg's build makes files by it, and nothing a test runs of those, so none is chosen for them");
        }

        var unasked = otherwise.Unasked.ToHashSet(StringComparer.Ordinal);
        var files = otherwise.Files.Where(file => !unasked.Contains(file)).ToList();

        if (files.Count > 0 && answer.Changes.Count > 0)
        {
            Say(
                files.Count == 1 ? files[0] : string.Empty,
                $"what changed in {AffectedLeg.Quoted(files)} changes {(otherwise.IsOtherwise ? "what this leg's build makes, and nothing a test runs of it" : "nothing this leg's build makes")}, nor how a test is registered, so none is chosen for it");
        }

        void Say(string path, string why) => said.Add(new AffectedDoubt(AffectedDoubtKinds.Match, path, why));
    }
}
