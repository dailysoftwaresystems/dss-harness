using System.Xml;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Output;

namespace DssHarness.Core.Build;

/// <summary>
/// The witness of a leg whose tests run in more processes than one (<see cref="Testing.Shards.ShardedTests"/>): a listing,
/// each shard's processes and the whole command each says what <c>dotnet test</c> ran into a record of its own, readied as
/// its first process is started and never an earlier run's, and the leg is held to what they ran together.
/// </summary>
internal sealed partial class MSBuildWitness
{
    /// <summary>Each record of the leg's tests, by where it is below the witness's directory, with every argument list a process was started with into it, in the order they were.</summary>
    private readonly Dictionary<string, List<IReadOnlyList<string>>> _started = new(StringComparer.Ordinal);

    private readonly Lock _gate = new();

    /// <summary>Where the records of this project's tests are below the witness's directory - its key, then <c>tested/</c> - before the name of each (<see cref="TestedBelow"/>).</summary>
    private string TestedPrefix => $"{Key(_project)}/tested/";

    /// <summary>
    /// Readies the record <paramref name="arguments"/> name with <see cref="TestedArgument(string, string)"/> - whatever an
    /// earlier run left in it is gone, so one that does not finish says nothing - before the first process started with them,
    /// and keeps them as a list started into it (<see cref="Unproved(string, IReadOnlyList{string}, IReadOnlyList{string}, bool)"/>).
    /// Only where they name one of this project's records, and once for each: nothing else is ever removed.
    /// </summary>
    /// <param name="arguments">What a process of the leg's tests is started with: the leg's args, which name the record.</param>
    public void BeginTests(IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);

        if (RecordOf(arguments) is not { } record)
        {
            return;
        }

        lock (_gate)
        {
            if (!_started.TryGetValue(record, out var lists))
            {
                Ready(Path.Combine(_directory, record));

                _started[record] = lists = [];
            }

            lists.Add(arguments);
        }
    }

    /// <summary>
    /// Where <paramref name="arguments"/> name one of this project's tested records, below the witness's directory; <see
    /// langword="null"/> where they name none - another project's, or a path of a person's own, which is never touched. The
    /// last given is the one MSBuild obeys.
    /// </summary>
    /// <param name="arguments">What a process is started with.</param>
    private string? RecordOf(IReadOnlyList<string> arguments)
    {
        var prefix = $"-p:{TestedIn}=";
        var named = arguments.LastOrDefault(argument => argument.StartsWith(prefix, StringComparison.Ordinal))?[prefix.Length..];
        var name = named is null || !named.StartsWith(TestedPrefix, StringComparison.Ordinal) ? null : named[TestedPrefix.Length..];

        return name is { Length: > 0 } && name is not ("." or "..") && name.IndexOfAny(new[] { '/', '\\', ':' }) < 0 ? named : null;
    }

    /// <summary>
    /// Why what the processes of the leg's tests ran proves nothing of what the last build of the project made, each with its
    /// own record (<see cref="BeginTests(IReadOnlyList{string})"/>): all that <see cref="Unproved(string, IReadOnlyList{string})"/>
    /// says of one run, of each of them; and over them together, that each of the listing, the whole command, and the shards
    /// together where every shard ran here (<paramref name="everyShardRan"/>: one shard of a <c>--shard</c> matrix covers
    /// nothing) ran every test project that build made and nothing else. What a shard's command line gives is the harness's
    /// own selection of its tests, and is never a property the leg's args do not say; what a project sets is, as of any run.
    /// </summary>
    /// <param name="phase">The leg's test phase, whose records are named after it.</param>
    /// <param name="arguments">The leg's own args, whose <c>--framework</c> leaves the rest out.</param>
    /// <param name="shards">The records of the shards' processes, each by its phase (<see cref="Testing.Shards.ShardedTests.PhaseOf"/>).</param>
    /// <param name="everyShardRan">Whether every shard ran here.</param>
    public string? Unproved(string phase, IReadOnlyList<string> arguments, IReadOnlyList<string> shards, bool everyShardRan)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(phase);
        ArgumentNullException.ThrowIfNull(arguments);
        ArgumentNullException.ThrowIfNull(shards);

        List<Started> started;

        lock (_gate)
        {
            started = [.. _started.Select(pair => new Started(pair.Key, [.. pair.Value]))];
        }

        // Where no process was started through this witness, the leg's tests are one run of its own phase.
        return started.Count == 0
            ? Unproved(phase, arguments)
            : Unproved(started, arguments, shards.Select(name => TestedBelow(_project, name)).ToHashSet(StringComparer.Ordinal), everyShardRan);
    }

    /// <summary>
    /// Why what <paramref name="runs"/> ran proves nothing of what the last build of the project made: of the build, once;
    /// of each run, what it ran and was started with; and of what covers the leg's tests together, whether it ran every test
    /// project the build made - the records that are no shard's each alone, and those that are shards' together where
    /// <paramref name="everyShardRan"/>.
    /// </summary>
    /// <param name="runs">Each record of the leg's tests with every argument list a process was started with into it, in the order they were.</param>
    /// <param name="arguments">The leg's own args, whose <c>--framework</c> leaves the rest out.</param>
    /// <param name="shards">The records of the shards' processes, by where they are below the witness's directory.</param>
    /// <param name="everyShardRan">Whether every shard ran here; one alone covers nothing.</param>
    private string? Unproved(IReadOnlyList<Started> runs, IReadOnlyList<string> arguments, IReadOnlySet<string> shards, bool everyShardRan)
    {
        IReadOnlyList<Said> made;
        IReadOnlyList<(string Place, string Project)> makings;
        Func<string, bool> asked;
        IReadOnlyList<string> unheard;
        List<(string Record, IReadOnlyList<Said> Said, IReadOnlyList<string> Profiles)> said;
        var paths = PathCase.In(_fileSystem, _buildDirectory);

        try
        {
            if (!_fileSystem.FileExists(Whole))
            {
                return $"no build of '{_project}' that finished here says what it made, so nothing says what its tests are of; build the leg";
            }

            made = Read(Made);
            makings = Makings();
            (asked, unheard) = Asked(made, paths);
            said =
            [
                .. runs.Select(run =>
                {
                    var told = Read(Path.Combine(_directory, run.Record));

                    // A launch profile is not even looked for where every list started into the record refuses it: what is
                    // named from another machine is then asked nothing.
                    var profiles = RunReadsProfiles(run.Lists) ? LaunchFilesOf(told).Distinct(paths).Order(paths).ToList() : [];

                    return (run.Record, Said: told, Profiles: (IReadOnlyList<string>)profiles);
                }),
            ];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or XmlException)
        {
            return Unread(ex);
        }

        if (unheard.Count > 0)
        {
            return $"the build of {Names.All(unheard)} said nothing, so nothing says which tests it made: a project of it sets "
                + $"{Imports} itself, or its MSBuild is older than 17.8, which reads none";
        }

        if (NotKept(made, makings, paths) is { } notKept)
        {
            return notKept;
        }

        for (var at = 0; at < runs.Count; at++)
        {
            if (RanOtherwise(runs[at].Lists, said[at].Said, said[at].Profiles, shards.Contains(runs[at].Record), made, paths) is { } otherwise)
            {
                return otherwise;
            }
        }

        var framework = FrameworkOf(arguments);

        for (var at = 0; at < runs.Count; at++)
        {
            if (!shards.Contains(runs[at].Record) && Uncovered(said[at].Said, made, asked, framework, paths) is { } uncovered)
            {
                return uncovered;
            }
        }

        // The shards together cover the leg's tests where every shard ran here; where none is among the records, nothing more is asked.
        return everyShardRan && shards.Count > 0
            ? Uncovered([.. said.Where((_, index) => shards.Contains(runs[index].Record)).SelectMany(one => one.Said)], made, asked, framework, paths)
            : null;
    }

    /// <summary>
    /// Whether a run of the leg's tests reads a launch profile: one of its processes does where any list started into its
    /// record does not refuse it (<see cref="NoLaunchProfile"/>, before any <c>--</c>).
    /// </summary>
    /// <param name="lists">Every argument list a process was started with into the record.</param>
    private static bool RunReadsProfiles(IReadOnlyList<IReadOnlyList<string>> lists)
        => lists.Any(list => !list.TakeWhile(argument => argument != "--").Contains(NoLaunchProfile, StringComparer.Ordinal));

    /// <summary>
    /// Why what <paramref name="tested"/> says of one run of the leg's tests proves nothing of <paramref name="made"/>: it
    /// ran something the build did not make, started a program that is not the test project's own, was given a launch
    /// profile's arguments, or a property that can leave tests out which the leg's args do not give - unless
    /// <paramref name="shard"/> says the command line is a shard's, which gives the harness's own selection of its tests.
    /// <see langword="null"/> where none of these.
    /// </summary>
    /// <param name="lists">Every argument list a process was started with into the record.</param>
    /// <param name="tested">What the record says each project ran as <c>dotnet test</c> was about to run it.</param>
    /// <param name="profiles">The files that hold launch profiles of the projects <paramref name="tested"/> says were started, looked for only where the run reads them (<see cref="RunReadsProfiles"/>).</param>
    /// <param name="shard">Whether the record is a shard's.</param>
    /// <param name="made">What the build says it made.</param>
    /// <param name="paths">How paths compare where the build directory is.</param>
    private static string? RanOtherwise(IReadOnlyList<IReadOnlyList<string>> lists, IReadOnlyList<Said> tested, IReadOnlyList<string> profiles, bool shard, IReadOnlyList<Said> made, StringComparer paths)
    {
        // One that only builds others, as some project kinds do, makes nothing of its own.
        var ran = tested.Select(said => said.Path).Where(path => path.Length > 0).ToHashSet(paths);
        var elsewhere = ran.Except(made.Select(said => said.Path), paths).Order(paths).ToList();

        if (elsewhere.Count > 0)
        {
            return $"dotnet test ran {Names.All(elsewhere)}, which the leg's build did not make: one of its options, or a "
                + "variable or a response file that only one of the two reads, sends it to what another build left";
        }

        var programs = tested.Where(said => !said.Starts(paths)).Select(said => said.Command).Distinct(paths).Order(paths).ToList();

        if (programs.Count > 0)
        {
            return $"dotnet test started {Names.All(programs)}, which is no program of the test project's own that the leg's "
                + "build made: RunCommand says so, which a project, an option, a variable or a response file set";
        }

        if (profiles.Count > 0)
        {
            return $"dotnet test gives its tests the arguments and variables of the first launch profile in {Names.All(profiles)}, "
                + $"which can leave tests out: give it {NoLaunchProfile}";
        }

        // What a shard's command line gives is the harness's own selection of its tests: what the project sets is its own.
        var choosing = tested
            .SelectMany(said => said.Sets.Concat(shard ? Enumerable.Empty<string>() : said.Gives.Where(property => !lists.Any(list => CanGive(list, property)))))
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToList();

        return choosing.Count > 0
            ? $"dotnet test gives its tests the value of {Names.All(choosing)}, which can leave tests out, and the leg's "
                + "args do not say it: a project, a file it imports, a variable or a response file does; remove it there, and "
                + "give a filter with the leg's args"
            : null;
    }

    /// <summary>
    /// Why what <paramref name="tested"/> says was run leaves the leg's tests short of <paramref name="made"/>: a test
    /// project the build made, of the framework the leg names where it names one, that none of it ran; or none at all.
    /// <see langword="null"/> where it ran every one and something.
    /// </summary>
    /// <param name="tested">What the records of all that cover the leg's tests together say each project ran.</param>
    /// <param name="made">What the build says it made.</param>
    /// <param name="asked">Which built projects <c>dotnet test</c> is asked to test.</param>
    /// <param name="framework">The one framework the leg's args name, or <see langword="null"/>.</param>
    /// <param name="paths">How paths compare where the build directory is.</param>
    private static string? Uncovered(IReadOnlyList<Said> tested, IReadOnlyList<Said> made, Func<string, bool> asked, string? framework, StringComparer paths)
    {
        var ran = tested.Select(said => said.Path).Where(path => path.Length > 0).ToHashSet(paths);
        var missed = made
            .Where(said => said.Tests && asked(said.Project))
            .Where(said => framework is null || string.Equals(said.Framework, framework, StringComparison.OrdinalIgnoreCase))
            .Select(said => said.Path)
            .Where(path => path.Length > 0 && !ran.Contains(path))
            .Distinct(paths)
            .Order(paths)
            .ToList();

        return missed.Count > 0
            ? $"dotnet test ran nothing of {Names.All(missed)}, which the leg's build made as a test project: one of its "
                + "options, or a variable or a response file that only one of the two reads, leaves it out; to run fewer tests, "
                + "filter them, name one --framework, or have the leg build a solution filter or a project that holds no others"
            : ran.Count == 0
                ? "dotnet test ran no test project, and what the leg builds holds none" + (framework is null ? string.Empty : $" for {framework}")
                : null;
    }

    /// <summary>
    /// One record of the leg's tests with every argument list a process was started with into it.
    /// </summary>
    /// <param name="Record">Where it is below the witness's directory.</param>
    /// <param name="Lists">The argument lists, in the order they were started.</param>
    private sealed record Started(string Record, IReadOnlyList<IReadOnlyList<string>> Lists);
}
