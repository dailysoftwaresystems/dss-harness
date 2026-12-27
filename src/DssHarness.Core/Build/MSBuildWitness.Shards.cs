using System.Xml;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Output;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;
using DssHarness.Core.Testing;

namespace DssHarness.Core.Build;

/// <summary>
/// The witness of a leg whose tests run in more processes than one (<see cref="Testing.Shards.ShardedTests"/>): a listing,
/// each shard's processes and the whole command each says what <c>dotnet test</c> ran into a record of its own, readied as
/// its first process is started and never an earlier run's, and the leg is held to what they ran together.
/// </summary>
internal sealed partial class MSBuildWitness
{
    /// <summary>Each record of the leg's tests, by where it is below the witness's directory, with every process started into it, in the order they were.</summary>
    private readonly Dictionary<string, List<Begun>> _started = new(StringComparer.Ordinal);

    /// <summary>
    /// Each record of this project's tests readied this run, by where it is below the witness's directory: only what one of
    /// them says is read of a run, and never an earlier run's words.
    /// </summary>
    private readonly HashSet<string> _readied = new(StringComparer.Ordinal);

    private readonly Lock _gate = new();

    /// <summary>Where the records of this project's tests are below the witness's directory - its key, then <c>tested/</c> - before the name of each (<see cref="TestedBelow"/>).</summary>
    private string TestedPrefix => $"{Key(_project)}/tested/";

    /// <summary>
    /// Readies the record <paramref name="arguments"/> name with <see cref="TestedArgument(string, string)"/> - whatever an
    /// earlier run left in it is gone, so one that does not finish says nothing - before the first process started with them,
    /// and keeps them as a process begun into it (<see cref="Begun"/>, with what <see cref="Reading"/> then read for it:
    /// <see cref="Readied"/>). Only where they name one of this project's records, and once for each: nothing else is ever
    /// removed.
    /// </summary>
    /// <param name="arguments">What a process of the leg's tests is started with: the leg's args, which name the record.</param>
    /// <param name="atOnce">
    /// How it meets a project that asks for xUnit v3's own report where nothing read it before it started
    /// (<see cref="DotnetTest.ReportsAtOnceOf"/>); <see langword="null"/> where its applications run one at a time, or it
    /// runs none. Kept with it, for what is said of it after it ran (<see cref="AskedAtOnce"/>).
    /// </param>
    /// <param name="reports">
    /// Where its test applications write their reports, as its own arguments say it before it starts
    /// (<see cref="DotnetTest.ReportsOf"/>); <see langword="null"/> where it runs no test. Kept with it, for what is said
    /// after it ran of a report their projects name one file for (<see cref="ReportsHanded"/>).
    /// </param>
    public void BeginTests(IReadOnlyList<string> arguments, ReportsAtOnce? atOnce, TestReports? reports)
    {
        ArgumentNullException.ThrowIfNull(arguments);

        if (RecordOf(arguments) is not { } record)
        {
            return;
        }

        lock (_gate)
        {
            Snapshot();

            if (!_started.TryGetValue(record, out var begun))
            {
                Ready(Path.Combine(_directory, record));
                _readied.Add(record);

                _started[record] = begun = [];
            }

            begun.Add(new Begun(arguments, null, null, atOnce, reports));
        }
    }

    /// <summary>
    /// Keeps what <see cref="Reading"/> read before a process starts - where it starts, and its response files as they were
    /// then - with the process its <paramref name="arguments"/> were begun as (<see cref="BeginTests(IReadOnlyList{string}, Nullable{ReportsAtOnce}, TestReports)"/>):
    /// the same list, by reference, so two processes started beside each other are never confused. Under <see cref="_gate"/>,
    /// as <paramref name="read"/> was found: called from <see cref="Reading"/> inside its lock. Where the arguments name none
    /// of this project's records, nothing is kept: no record will be judged of them.
    /// </summary>
    /// <param name="arguments">What the process is started with, the very list <see cref="BeginTests(IReadOnlyList{string}, Nullable{ReportsAtOnce}, TestReports)"/> was given.</param>
    /// <param name="startedIn">Where it is started, whole.</param>
    /// <param name="read">Its response files, as they were before it started.</param>
    private void Readied(IReadOnlyList<string> arguments, string startedIn, IReadOnlyList<MSBuildResponseFiles.Response> read)
    {
        if (RecordOf(arguments) is not { } record || !_started.TryGetValue(record, out var begun))
        {
            return;
        }

        var at = begun.FindLastIndex(one => ReferenceEquals(one.Arguments, arguments) && one.Read is null);

        if (at >= 0)
        {
            begun[at] = begun[at] with { StartedIn = startedIn, Read = read };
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
    /// own record (<see cref="BeginTests(IReadOnlyList{string}, Nullable{ReportsAtOnce}, TestReports)"/>): all that <see cref="Unproved(string, IReadOnlyList{string}, IReadOnlyDictionary{string, string?})"/>
    /// says of one run, of each of them; and over them together, that each of the listing, the whole command, and the shards
    /// together where every shard ran here (<paramref name="everyShardRan"/>: one shard of a <c>--shard</c> matrix covers
    /// nothing) ran every test project that build made and nothing else. What a shard's command line gives is the harness's
    /// own selection of its tests, and is never a property the leg's args do not say; what a project sets is, as of any run.
    /// The witness judges the leg's <paramref name="environment"/>, never a shard's: a shard's sets the codes its tests pass over.
    /// </summary>
    /// <param name="phase">The leg's test phase, whose records are named after it.</param>
    /// <param name="arguments">The leg's own args, whose <c>--framework</c> leaves the rest out.</param>
    /// <param name="environment">The environment the leg's tests are started with, over this process's own - the leg's, not a shard's.</param>
    /// <param name="shards">The records of the shards' processes, each by its phase (<see cref="Testing.Shards.ShardedTests.PhaseOf"/>).</param>
    /// <param name="everyShardRan">Whether every shard ran here.</param>
    public string? Unproved(string phase, IReadOnlyList<string> arguments, IReadOnlyDictionary<string, string?> environment, IReadOnlyList<string> shards, bool everyShardRan)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(phase);
        ArgumentNullException.ThrowIfNull(arguments);
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(shards);

        List<Started> started;

        lock (_gate)
        {
            started = [.. _started.Select(pair => new Started(pair.Key, [.. pair.Value]))];
        }

        // Where no process was started through this witness, the leg's tests are one run of its own phase - its record readied
        // by the single run's form where nothing else readied it, so an earlier run's words are never taken for this one's.
        return started.Count == 0
            ? Unproved(phase, arguments, environment)
            : Unproved(started, arguments, environment, shards.Select(name => TestedBelow(_project, name)).ToHashSet(StringComparer.Ordinal), everyShardRan);
    }

    /// <summary>
    /// Whether no project said anything of the run of <paramref name="phase"/>, nor was entered for it: <c>dotnet test</c>
    /// ended before it came to run a test project of the leg's, so why it did is its own to say and none of what its tests
    /// were given. False where what they said cannot be read, which <see cref="Unproved(string, IReadOnlyList{string}, IReadOnlyDictionary{string, string?})"/> says.
    /// </summary>
    /// <param name="phase">The leg's test phase, its tests run whole.</param>
    public bool NoneCameToRun(string phase)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(phase);

        var record = Path.Combine(_directory, TestedBelow(_project, phase));

        try
        {
            return Read(record).Count == 0 && Entered(record).Count == 0;
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex) || ex is XmlException)
        {
            return false;
        }
    }

    /// <summary>
    /// What asked the test applications of the leg's tests for xUnit v3's own report where nothing read it before they started,
    /// of each record a process was started into with its applications side by side (<see cref="BeginTests(IReadOnlyList{string}, Nullable{ReportsAtOnce}, TestReports)"/>):
    /// what each project said asks for it (<see cref="ReportsAsked"/>) - each as a message names it, and whether the targets
    /// file read it - with how the record's processes were to meet it, the strictest of them: one entry of each record of
    /// which anything asked. None where nothing did, or what MSBuild said cannot be read, which what the leg's tests are
    /// judged by says (<see cref="Unproved(string, IReadOnlyList{string}, IReadOnlyDictionary{string, string?}, IReadOnlyList{string}, bool)"/>).
    /// </summary>
    public IReadOnlyList<(ReportsAtOnce Meets, IReadOnlyList<(string Asked, bool TargetsRead)> Asked)> AskedAtOnce()
    {
        List<Started> started;

        lock (_gate)
        {
            started = [.. _started.Select(pair => new Started(pair.Key, [.. pair.Value]))];
        }

        var comparison = PathCase.ComparisonOf(PathCase.In(_fileSystem, _buildDirectory));
        var asked = new List<(ReportsAtOnce, IReadOnlyList<(string, bool)>)>();

        try
        {
            foreach (var run in started)
            {
                if (run.Begun.Select(one => one.AtOnce).Min() is not { } meets)
                {
                    continue;
                }

                IReadOnlyList<(string, bool)> record = [.. Read(Path.Combine(_directory, run.Record)).SelectMany(said => ReportsAsked(said, comparison)).Distinct()];

                if (record.Count > 0)
                {
                    asked.Add((meets, record));
                }
            }
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex) || ex is XmlException)
        {
            return [];
        }

        return asked;
    }

    /// <summary>
    /// What each project of the leg's tests handed its test application that can name where a report is written, of each
    /// process started into a record that runs tests (<see cref="BeginTests(IReadOnlyList{string}, Nullable{ReportsAtOnce}, TestReports)"/>,
    /// with where it has them write their reports): each application of Microsoft.Testing.Platform a project of the record
    /// said it was about to run, with what each property that hands it its arguments gave it - read as
    /// <see cref="ArgumentsLeavingOut"/> reads them: its words, each value of where a report goes as the digest the targets
    /// file made of it (<see cref="ReportDigest"/>), a response file one names, the options a configuration file one names
    /// turns on, of what they held then - and this witness's key and directory, which those digests are asked by, and why
    /// a value MSBuild said no digest of that is believed is not known (<see cref="Said.Undigested"/>). Every
    /// property, whoever gave it: what a process's own arguments give was judged before it started only of what they say,
    /// and what is said twice is said once (<see cref="DotnetTest.OneReportFileHanded"/>). None where what MSBuild said
    /// cannot be read, which what the leg's tests are judged by says (<see cref="Unproved(string, IReadOnlyList{string}, IReadOnlyDictionary{string, string?}, IReadOnlyList{string}, bool)"/>).
    /// </summary>
    public IReadOnlyList<IReadOnlyList<HandedApplication>> ReportsHanded()
    {
        List<Started> started;

        lock (_gate)
        {
            started = [.. _started.Select(pair => new Started(pair.Key, [.. pair.Value]))];
        }

        var comparison = PathCase.ComparisonOf(PathCase.In(_fileSystem, _buildDirectory));
        var runs = new List<IReadOnlyList<HandedApplication>>();

        try
        {
            foreach (var run in started)
            {
                var running = run.Begun.Where(one => one.Reports is not null).ToList();

                if (running.Count == 0)
                {
                    continue;
                }

                var applications = Read(Path.Combine(_directory, run.Record)).Where(said => said.OnPlatform && said.Path.Length > 0).ToList();

                foreach (var begun in running)
                {
                    runs.Add(
                    [
                        .. applications.Select((said, at) => new HandedApplication(
                            said.Path,

                            // In a folder of its own none shares one: named here by its place, as dotnet test alone names it.
                            begun.Reports! is { Apart: true, Directory: { } laidOut } ? Path.Combine(laidOut, at.ToString(System.Globalization.CultureInfo.InvariantCulture)) : begun.Reports!.Directory,
                            said.Base.Length > 0 ? said.Base : Path.GetDirectoryName(said.Project)!,
                            [
                                .. PlatformArgumentProperties
                                    .Select(property => ($"the {property} of '{said.Project}'", ArgumentsLeavingOut(said, property, ArgumentsOf(said, property), comparison).Asked))
                                    .Where(handed => handed.Asked.Count > 0),
                            ],
                            new ReportDigests(_key, _directory),
                            said.Undigested)),
                    ]);
                }
            }
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex) || ex is XmlException)
        {
            return [];
        }

        return runs;
    }

    /// <summary>
    /// Why what <paramref name="runs"/> ran proves nothing of what the last build of the project made: of the build, once;
    /// of each run, what it ran and was started with; and of what covers the leg's tests together, whether it ran every test
    /// project the build made - the records that are no shard's each alone, and those that are shards' together where
    /// <paramref name="everyShardRan"/>.
    /// </summary>
    /// <param name="runs">Each record of the leg's tests with every process started into it, in the order they were.</param>
    /// <param name="arguments">The leg's own args, whose <c>--framework</c> leaves the rest out.</param>
    /// <param name="environment">The environment the leg's tests are started with, over this process's own - the leg's, not a shard's.</param>
    /// <param name="shards">The records of the shards' processes, by where they are below the witness's directory.</param>
    /// <param name="everyShardRan">Whether every shard ran here; one alone covers nothing.</param>
    private string? Unproved(IReadOnlyList<Started> runs, IReadOnlyList<string> arguments, IReadOnlyDictionary<string, string?> environment, IReadOnlySet<string> shards, bool everyShardRan)
    {
        IReadOnlyList<Said> made;
        IReadOnlyList<(string Place, string Project)> makings;
        Func<string, bool> asked;
        IReadOnlyList<string> unheard;
        List<(string Record, IReadOnlyList<Begun> Begun, IReadOnlyList<Said> Said, IReadOnlyList<(string Project, string Framework)> Entered, IReadOnlyList<string> Profiles)> said;
        var paths = PathCase.In(_fileSystem, _buildDirectory);

        try
        {
            if (!_fileSystem.IsDirectoryOrUnlooked(Saved))
            {
                return $"no build of '{_project}' that finished here says what it made, so nothing says what its tests are of; build the leg";
            }

            made = ReadSaved();
            makings = Makings();
            (asked, unheard) = Asked(made, paths);
            said =
            [
                .. runs.Select(run =>
                {
                    var told = Read(Path.Combine(_directory, run.Record));
                    var entered = Entered(Path.Combine(_directory, run.Record));

                    // A launch profile is not even looked for where every process started into the record refuses it: what is
                    // named from another machine is then asked nothing.
                    var profiles = RunReadsProfiles(run.Begun) ? LaunchFilesOf(told).Distinct(paths).Order(paths).ToList() : [];

                    return (run.Record, run.Begun, Said: told, Entered: entered, Profiles: (IReadOnlyList<string>)profiles);
                }),
            ];
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex) || ex is XmlException)
        {
            return Unread(ex);
        }

        if (unheard.Count > 0)
        {
            return $"the build of {Names.All(unheard)} said nothing, so nothing says which tests it made: a project of it sets "
                + $"{Imports} itself";
        }

        if (NotKept(made, makings, paths) is { } notKept)
        {
            return notKept;
        }

        for (var at = 0; at < runs.Count; at++)
        {
            if (RanOtherwise(said[at].Begun, said[at].Said, said[at].Entered, said[at].Profiles, shards.Contains(runs[at].Record), made, paths, environment) is { } otherwise)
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
    /// Whether a run of the leg's tests reads a launch profile: one of its processes does where any started into its
    /// record does not refuse it (<see cref="NoLaunchProfile"/>, before any <c>--</c>).
    /// </summary>
    /// <param name="begun">Every process started into the record.</param>
    private static bool RunReadsProfiles(IReadOnlyList<Begun> begun)
        => begun.Any(one => !one.Arguments.TakeWhile(argument => argument != "--").Contains(NoLaunchProfile, StringComparer.Ordinal));

    /// <summary>
    /// Why what <paramref name="tested"/> says of one run of the leg's tests proves nothing of <paramref name="made"/>: it
    /// entered a target that is no test task of the SDK's or of the platform's, ran something the build did not make, started a
    /// program that is not the test project's own, was given a launch profile's arguments, or a property, an element or a
    /// variable that can leave tests out or pass tests that failed, which the leg's args do not give - unless <paramref name="shard"/>
    /// says the record is a shard's, whose command line gives the harness's own selection of its tests: its <c>Gives</c> is
    /// never counted, and what the project <c>Sets</c> is its own, as of any run. What could not be read as it was when the
    /// process began is said so too, with why a file of it is not known where MSBuild said no digest of it that is believed
    /// (<see cref="Said.Undigested"/>). <see langword="null"/> where none of these.
    /// </summary>
    /// <param name="begun">Every process started into the record, with what <see cref="Reading"/> read for it.</param>
    /// <param name="tested">What the record says each project ran as <c>dotnet test</c> was about to run it.</param>
    /// <param name="entered">What the record says <c>dotnet test</c> entered the target of, which runs its tests by the SDK's test task, or the platform's, where it is their own.</param>
    /// <param name="profiles">The files that hold launch profiles of the projects <paramref name="tested"/> says were started, looked for only where the run reads them (<see cref="RunReadsProfiles"/>).</param>
    /// <param name="shard">Whether the record is a shard's.</param>
    /// <param name="made">What the build says it made.</param>
    /// <param name="paths">How paths compare where the build directory is.</param>
    /// <param name="environment">The environment the leg's tests are started with, over this process's own - the leg's, not a shard's.</param>
    private string? RanOtherwise(
        IReadOnlyList<Begun> begun,
        IReadOnlyList<Said> tested,
        IReadOnlyList<(string Project, string Framework)> entered,
        IReadOnlyList<string> profiles,
        bool shard,
        IReadOnlyList<Said> made,
        StringComparer paths,
        IReadOnlyDictionary<string, string?> environment)
    {
        // Each says what it runs just before the SDK's test task starts, or the platform's, in their own targets; one that
        // entered its tests and said nothing ran a target of its own in their place.
        var own = entered
            .Where(one => !tested.Any(said => paths.Equals(said.Project, one.Project) && string.Equals(said.Framework, one.Framework, StringComparison.OrdinalIgnoreCase)))
            .Select(one => one.Project)
            .Distinct(paths)
            .Order(paths)
            .ToList();

        if (own.Count > 0)
        {
            return $"dotnet test ran a target of {Names.All(own)} that is no test task of the SDK's or of Microsoft.Testing.Platform's: "
                + "a project or a file it imports defines VSTest or InvokeTestingPlatform, or names another in InnerVSTestTargets, so "
                + "nothing says which tests it ran; remove it there";
        }

        var elsewhere = PathsOf(tested, paths).Except(PathsOf(made, paths), paths).Order(paths).ToList();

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
        var said = shard ? [.. tested.Select(one => one with { Gives = [] })] : tested;

        // A record that no process was begun into - which BeginTests never leaves, but nothing here may count on - is asked
        // as one begun with nothing: no command line gives a property, so every one its projects are given counts.
        begun = begun.Count == 0 ? [new Begun([], null, null)] : begun;

        // Once for each process the record was started with, of what each was started with and what was read for it: a property
        // counts where none of their command lines gives it, and a file none can show as it was is refused by any.
        var whole = ProcessRunner.Sees(environment);
        IReadOnlyList<string>? choosing = null;
        var unread = new SortedSet<string>(StringComparer.Ordinal);
        var undigested = new SortedSet<string>(StringComparer.Ordinal);

        foreach (var one in begun)
        {
            var (leaving, couldNotRead, unknown) = Choosing(said, one.Arguments, one.StartedIn, one.Read, whole, PathCase.ComparisonOf(paths));

            choosing = choosing is null ? leaving : [.. choosing.Intersect(leaving, StringComparer.Ordinal)];
            unread.UnionWith(couldNotRead);
            undigested.UnionWith(unknown);
        }

        if (choosing is { Count: > 0 })
        {
            return $"dotnet test gives its tests the value of {Names.All(choosing)}, which can leave tests out or pass tests "
                + "that failed, and the leg's args do not say it: a project, a file it imports or that stands beside the "
                + "tests, a variable or a response file does; remove it there, and say it with the leg's args";
        }

        return unread.Count > 0
            ? $"what {Names.All([.. unread])} gives its tests could not be read through no link as it was when dotnet test "
                + $"began{(undigested.Count == 0 ? string.Empty : $" ({ReportText.Apart(undigested)})")}, so nothing says it leaves "
                + "no test out; remove it there, or give it with the leg's args"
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
        var ran = PathsOf(tested, paths);
        var missed = PathsOf(
                made
                    .Where(said => said.Tests && asked(said.Project))
                    .Where(said => framework is null || string.Equals(said.Framework, framework, StringComparison.OrdinalIgnoreCase)),
                paths)
            .Where(path => !ran.Contains(path))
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
    /// The files <paramref name="said"/> says its projects' builds make, whole, each once: of what a run ran, as of what a
    /// build made. A project that only builds others, as some project kinds do, makes nothing of its own and says no path,
    /// which is never a file that was made or run.
    /// </summary>
    /// <param name="said">What projects said, of a build or of a run.</param>
    /// <param name="paths">How paths compare where the build directory is.</param>
    private static HashSet<string> PathsOf(IEnumerable<Said> said, StringComparer paths)
        => said.Select(one => one.Path).Where(path => path.Length > 0).ToHashSet(paths);

    /// <summary>
    /// One record of the leg's tests with every process started into it.
    /// </summary>
    /// <param name="Record">Where it is below the witness's directory.</param>
    /// <param name="Begun">The processes, in the order they were started.</param>
    private sealed record Started(string Record, IReadOnlyList<Begun> Begun);

    /// <summary>
    /// One process of the leg's tests: what it was started with, what <see cref="Reading"/> read for it before it started,
    /// how it meets a project that asks for xUnit v3's own report where nothing read it before then, and where its test
    /// applications write their reports.
    /// </summary>
    /// <param name="Arguments">What it was started with.</param>
    /// <param name="StartedIn">Where it was started, whole; <see langword="null"/> where it was not read for.</param>
    /// <param name="Read">Its response files as they were before it started; <see langword="null"/> where it was not read for.</param>
    /// <param name="AtOnce">How it meets such a project (<see cref="DotnetTest.ReportsAtOnceOf"/>); <see langword="null"/> where it meets none.</param>
    /// <param name="Reports">Where its test applications write their reports (<see cref="DotnetTest.ReportsOf"/>); <see langword="null"/> where it runs no test.</param>
    private sealed record Begun(
        IReadOnlyList<string> Arguments,
        string? StartedIn,
        IReadOnlyList<MSBuildResponseFiles.Response>? Read,
        ReportsAtOnce? AtOnce = null,
        TestReports? Reports = null);
}
