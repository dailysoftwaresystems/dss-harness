using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Json;
using DssHarness.Core.Results;

namespace DssHarness.Core.Build;

public sealed partial class BuildService
{
    /// <summary>The phase that configures the side before a change of a leg's build, as its log is named.</summary>
    public const string BeforePhase = "configure-before";

    /// <summary>Where a build directory keeps the build of the side before a change of it, configured and not built.</summary>
    internal const string BeforeDirectoryName = ".harness-before";

    /// <summary>What says of which tree, by what options, the build of the side before was configured.</summary>
    private const string BeforeRecordName = "configured.json";

    /// <summary>What the build of the side before was configured of: as it is found again, it is that of the same side and is not configured again.</summary>
    /// <param name="Options">CMake's words, each side's own places taken out, with what the build was given, digested.</param>
    /// <param name="Names">Each file of the tree, digested: what a configure looks for by a pattern, or finds missing.</param>
    /// <param name="Held">What each file of the tree held, digested: a configure says of none that it read it by <c>file(READ)</c>, or by a program it runs.</param>
    /// <param name="Read">What each file the configure said it read held, digested, by its path from the tree's root, or whole.</param>
    private sealed record ConfiguredBefore(string Options, string Names, string Held, IReadOnlyDictionary<string, string> Read);

    /// <summary>The build of the side before, configured.</summary>
    /// <param name="Directory">Its build directory, whole.</param>
    /// <param name="Tree">Where its tree stood, whole.</param>
    /// <param name="Wrote">Where what its configure wrote into that tree is kept, whole, each file by its path from the tree's root.</param>
    /// <param name="Files">Each file of the tree of either side that git knows, from its root.</param>
    /// <param name="Read">Each file its configure read, from the tree's root, or whole.</param>
    /// <param name="Why">Why there is none, as a clause; null where there is.</param>
    private sealed record SideBefore(string Directory, string Tree, string Wrote, IReadOnlyList<string> Files, IReadOnlyCollection<string> Read, string? Why);

    /// <inheritdoc/>
    public async Task<BuildChanges> ChangedAsync(
        HarnessConfig config,
        BuildRequest request,
        IReadOnlyList<FileBefore> before,
        Func<IReadOnlyList<string>, IReadOnlyList<string>> runs,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(runs);

        if (BuildAdapters.For(request.Project.Type) is not CMakeAdapter adapter || _buildDirectoryGuard.Read(request.BuildDirectory) is not { } configured)
        {
            return BuildChanges.Untold("the leg's build is none CMake configured");
        }

        var paths = PathCase.In(_fileSystem, request.TreeRoot);
        var comparison = PathCase.ComparisonOf(paths);
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(request.TreeRoot));

        // CMake says which files it was configured from, of any name, but none its project reads by itself.
        var read = (_toolchainReader.ConfiguredFrom(request.BuildDirectory) ?? []).Select(file => FromRoot(file, root, comparison)).ToHashSet(paths);
        IReadOnlyList<FileBefore> asked = [.. before.Where(file => FileBefore.MaySay(file.Path) || read.Contains(file.Path))];

        IReadOnlyList<string> others = [.. before.Except(asked).Select(file => file.Path)];

        if (asked.Count == 0)
        {
            return IsSaid(configured.Generator) ? await OfItsOwnStepsAsync(config, request, configured, root, paths, others, runs, cancellationToken).ConfigureAwait(false) : OfStepsNotRead(adapter, configured, (Path.TrimEndingDirectorySeparator(Path.GetFullPath(request.BuildDirectory)), root), paths, others, runs, () => LibrariesOf(config, request, configured));
        }

        if (!IsSaid(configured.Generator))
        {
            return BuildChanges.Untold($"only what ninja and make build by says each command of a build, and generator '{configured.Generator}' writes none such: with generator Ninja the tests of what it changes alone run");
        }

        if (asked.FirstOrDefault(file => file.Why is not null) is { } unknown)
        {
            return BuildChanges.Untold($"what '{unknown.Path}' was before the change is not known: {unknown.Why}");
        }

        try
        {
            var (steps, compiles) = await ReadBySteps(config, request, configured, cancellationToken).ConfigureAwait(false);
            var side = await BeforeAsync(config, adapter, request, before, cancellationToken).ConfigureAwait(false);

            if (side.Why is { } why)
            {
                return BuildChanges.Untold(why);
            }

            read.UnionWith(side.Read);

            return BuildDifference.Of(
                _fileSystem,
                new(Path.TrimEndingDirectorySeparator(Path.GetFullPath(request.BuildDirectory)), root),
                new(side.Directory, side.Wrote),
                PlacesOf(request, side.Directory, side.Tree),
                _platform.Current,
                compiles,
                LibrariesOf(config, request, configured),
                side.Files,
                asked.ToDictionary(file => file.Path, file => read.Contains(file.Path), StringComparer.Ordinal),
                steps,
                others,
                Running(new(_fileSystem, NinjaManifest.Of(_fileSystem, request.BuildDirectory, _platform.Current), (Path.TrimEndingDirectorySeparator(Path.GetFullPath(request.BuildDirectory)), root), _platform.Current, paths), runs));
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return BuildChanges.Untold($"what the build was before the change could not be read: {ex.Message.TrimEnd('.')}");
        }
    }

    /// <inheritdoc/>
    public async Task<string?> MayMakeOtherwiseAsync(HarnessConfig config, BuildRequest request, IReadOnlyList<FileBefore> before, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(before);

        const string ItIsMade = "says how its build is made, and what that changes only a build tells";

        if (before.FirstOrDefault(file => FileBefore.MaySay(file.Path)) is { } says)
        {
            return $"'{says.Path}' {ItIsMade}";
        }

        if (BuildRecord.In(_fileSystem, request.BuildDirectory) is null)
        {
            return "nothing was built there before, so nothing says what its commands take in";
        }

        if (await UnprovedAsync(config, request, cancellationToken).ConfigureAwait(false) is not null)
        {
            return "its last build is none that passed of the tree as it says now what there is to build, so nothing says what its commands take in";
        }

        var paths = PathCase.In(_fileSystem, request.TreeRoot);
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(request.TreeRoot));
        var read = (_toolchainReader.ConfiguredFrom(request.BuildDirectory) ?? []).Select(file => FromRoot(file, root, PathCase.ComparisonOf(paths))).ToHashSet(paths);

        if (before.FirstOrDefault(file => read.Contains(file.Path)) is { } configures)
        {
            return $"'{configures.Path}' {ItIsMade}";
        }

        if (await SaidOfOthersAsync(config, request, configured: _buildDirectoryGuard.Read(request.BuildDirectory), paths, cancellationToken).ConfigureAwait(false) is { } since)
        {
            return $"'{FromRoot(since, root, PathCase.ComparisonOf(paths))}' is not as a command of its last build read it, so what that command takes in now is not told";
        }

        // Which programs a changed source is compiled into is asked once the leg is built: here each may be.
        var isCompiled = before.Any(file => BuildAdapters.For(request.Project.Type).InputKinds.Names(file.Path));
        var changes = await ChangedAsync(config, request, before, programs => isCompiled ? programs : [], cancellationToken).ConfigureAwait(false);

        return changes switch
        {
            { Why: { } why } => why,
            { Taken: [var taken, ..] } => $"a command of its build takes in '{taken}'",
            { Programs: [var program, ..] } => $"a command of its build runs '{Path.GetFileName(program)}', a program of its own, and only a build tells whether a changed source is one of that program's",
            { Hidden: [var hidden, ..] } => $"a command of its build may take in '{Path.GetFileName(hidden.File)}'",
            _ => changes.NotRead,
        };
    }

    /// <summary>
    /// A file that a step of the last build that says what it read only as it ran took in, and that came to be otherwise since, or went: what it says of an older one is not what it would say now. Null where there
    /// is none.
    /// </summary>
    private async Task<string?> SaidOfOthersAsync(HarnessConfig config, BuildRequest request, BuildDirectoryRecord? configured, StringComparer paths, CancellationToken cancellationToken)
    {
        if (configured is null || !IsSaid(configured.Generator))
        {
            return null;
        }

        var directory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(request.BuildDirectory));

        try
        {
            var saying = new OwnSteps(_fileSystem, NinjaManifest.Of(_fileSystem, directory, _platform.Current), (directory, request.TreeRoot), _platform.Current, paths).Saying.ToList();

            if (saying.Count == 0)
            {
                return null;
            }

            var whole = IncludeSearch.WholeFrom(directory);
            var (steps, _) = await ReadBySteps(config, request, configured, cancellationToken).ConfigureAwait(false);
            var said = steps.Where(step => step.Read is not null).ToLookup(step => SpeltPath.Whole(step.Output, step.Directory) ?? step.Output, step => step.Read!, paths);

            // The last build passed: a file that has the date it had as that began was taken up, though a command that found nothing to change left its output's date as it was. Another project's, in the same directory, ran none of this one's commands.
            var last = BuildRecord.In(_fileSystem, directory);
            var dated = last?.Project == request.Project.Name ? last.Dated : new Dictionary<string, DateTime>();
            var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(request.TreeRoot));

            foreach (var edge in saying)
            {
                Work.Step();

                var outputs = edge.Outputs.Select(whole).OfType<string>().Where(_fileSystem.IsFileOrUnlooked).ToList();

                // One that never ran, or whose output is gone, the build runs for that alone.
                if (outputs.Count == 0)
                {
                    continue;
                }

                var ran = outputs.Min(_fileSystem.LastWriteTimeUtc);

                if (Work.Each(edge.Inputs.Concat(outputs.SelectMany(output => said[output]).SelectMany(read => read))).Select(whole).OfType<string>()
                    .FirstOrDefault(file => !_fileSystem.IsFileOrUnlooked(file) || (_fileSystem.LastWriteTimeUtc(file) is var written && written > ran
                        && !(dated.TryGetValue(FromRoot(file, root, PathCase.ComparisonOf(paths)), out var then) && then == written))) is { } since)
                {
                    return since;
                }
            }

            return null;
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return directory;
        }
    }

    /// <summary>Whether what <paramref name="generator"/> writes to build by says each step's command (<see cref="NinjaManifest"/>).</summary>
    private static bool IsSaid(string? generator) => Ninja.Generates(generator) || MakeCompiles.Generates(generator);

    /// <summary>Those of the programs <paramref name="own"/> take in that run what changed.</summary>
    private static IReadOnlyList<string> Running(OwnSteps own, Func<IReadOnlyList<string>, IReadOnlyList<string>> runs) => own.Programs().ToList() is { Count: > 0 } programs ? runs(programs) : [];

    /// <summary>What the steps of the project's own that take in one of <paramref name="changed"/>, or run a program it reaches, make otherwise; nothing, and no more read of the build than its manifest, where none does.</summary>
    private async Task<BuildChanges> OfItsOwnStepsAsync(
        HarnessConfig config,
        BuildRequest request,
        BuildDirectoryRecord configured,
        string root,
        StringComparer paths,
        IReadOnlyList<string> changed,
        Func<IReadOnlyList<string>, IReadOnlyList<string>> runs,
        CancellationToken cancellationToken)
    {
        var directory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(request.BuildDirectory));

        try
        {
            var made = NinjaManifest.Of(_fileSystem, directory, _platform.Current);

            var own = new OwnSteps(_fileSystem, made, (directory, root), _platform.Current, paths);
            var programs = Running(own, runs);

            if (programs.Count == 0 && !own.MayTake(changed))
            {
                return new(null);
            }

            var (steps, compiles) = await ReadBySteps(config, request, configured, cancellationToken).ConfigureAwait(false);
            return BuildDifference.OfItsOwnSteps(_fileSystem, (directory, root), paths, _platform.Current, made, compiles, steps, LibrariesOf(config, request, configured), changed, programs);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return BuildChanges.Untold($"what the build's own steps make could not be read: {ex.Message.TrimEnd('.')}");
        }
    }

    /// <summary>What has fewer tests run, where a build's steps are not read.</summary>
    private const string Finer = "with generator Ninja the tests of it alone run";

    /// <summary>
    /// What is said of <paramref name="changed"/> where neither ninja nor make builds the leg, so what the build's steps make is not read: that it is not told, where a command of the project's own may take one
    /// in, or run a program it reaches - as the projects of Visual Studio's say it. What any other generator writes is not read at all: there it is not told of each file that is no source a compiler reads.
    /// </summary>
    private BuildChanges OfStepsNotRead(
        CMakeAdapter adapter,
        BuildDirectoryRecord configured,
        (string Build, string Tree) now,
        StringComparer paths,
        IReadOnlyList<string> changed,
        Func<IReadOnlyList<string>, IReadOnlyList<string>> runs,
        Func<CompilersLibraries> libraries)
    {
        var others = Work.Each(changed).Where(file => !adapter.InputKinds.Names(file)).ToList();

        if (!VisualStudioSteps.Generates(configured.Generator))
        {
            return MayBeTaken("a command of the build");
        }

        try
        {
            var (edges, notRead) = VisualStudioSteps.EdgesIn(_fileSystem, now.Build);
            var own = new OwnSteps(_fileSystem, NinjaManifest.Of(edges), now, _platform.Current, paths);
            string? unsaid = null;

            // What the build itself recorded says the rest, where all of it does.
            if (notRead is null && !own.MaySayMore)
            {
                try
                {
                    return OfItsRecords(VisualStudioRecords.In(_fileSystem, now.Build, now.Tree, CMakeCache.BuiltIn(_fileSystem, now.Build)), now, paths, libraries(), changed, runs);
                }
                catch (Exception ex) when (KnownCauses.FileFailure(ex))
                {
                    unsaid = $" - {ex.Message.TrimEnd('.')}";
                }
            }

            // What a command makes is read where ninja or make builds the leg alone: here that one may take the file in is all there is to say.
            if (Work.Each(changed).FirstOrDefault(own.IsNamed) is { } taken)
            {
                return BuildChanges.Untold($"a command of the build takes in '{taken}', and what it makes of it is not read where generator '{configured.Generator}' builds the leg{unsaid}: {Finer}");
            }

            var programs = own.Places.Where(place => SpeltPath.Holds(now.Build, place, PathCase.ComparisonOf(paths)) && Path.GetExtension(place).Equals(".exe", StringComparison.OrdinalIgnoreCase)).ToList();

            if (programs.Count > 0 && runs(programs) is [var program, ..])
            {
                return BuildChanges.Untold($"a command of the build runs '{Path.GetFileName(program)}', which the change reaches, and what it makes is not read where generator '{configured.Generator}' builds the leg{unsaid}: {Finer}");
            }

            return own.MaySayMore ? MayBeTaken("a command of the build, one of which says only as it runs what it read,")
                : notRead is not null ? MayBeTaken($"a command of the build's target '{notRead}', whose project is none of C or C++ that CMake names by it,")
                : new(null);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return BuildChanges.Untold($"what the build's own commands take in could not be read: {ex.Message.TrimEnd('.')}");
        }

        // Each file may be taken in, and which is not told: every test runs for one that is no source, and of a source, which the graph follows, it is said alone.
        BuildChanges MayBeTaken(string by)
            => others.Count > 0 ? BuildChanges.Untold($"whether {by} takes in '{others[0]}' is not read where generator '{configured.Generator}' builds the leg: {Finer}")
                : new(null) { NotRead = changed.Count == 0 ? null : $"whether {by} takes in a changed source, as one that makes code of a header does, is not read where generator '{configured.Generator}' builds the leg, so none is chosen for that: {Finer}" };
    }

    /// <summary>What a build by Visual Studio's own generator makes otherwise of <paramref name="changed"/>, by what it recorded: told as of one by ninja.</summary>
    private BuildChanges OfItsRecords(
        VisualStudioRecords records,
        (string Build, string Tree) now,
        StringComparer paths,
        CompilersLibraries libraries,
        IReadOnlyList<string> changed,
        Func<IReadOnlyList<string>, IReadOnlyList<string>> runs)
    {
        var made = NinjaManifest.Of(records.Edges);
        var own = new OwnSteps(_fileSystem, made, now, _platform.Current, paths);
        var programs = Running(own, runs);

        return programs.Count == 0 && !own.MayTake(changed) ? new(null)
            : BuildDifference.OfItsOwnSteps(_fileSystem, now, paths, _platform.Current, made, CompiledSource.Of(records.Compiles, [], paths), [], libraries, changed, programs);
    }

    /// <summary>What each step of the leg's build read, and of those each that compiles a source.</summary>
    private async Task<(IReadOnlyList<CompileRead> Steps, IReadOnlyList<CompiledSource> Compiles)> ReadBySteps(HarnessConfig config, BuildRequest request, BuildDirectoryRecord configured, CancellationToken cancellationToken)
    {
        var build = new CMakeBuild(Path.TrimEndingDirectorySeparator(Path.GetFullPath(request.BuildDirectory)), configured.Generator, configured.MakeProgram);
        var steps = await CompiledAsync(request, BuildAdapters.EnvironmentFor(request.Variant.Overlay(config, request.Project), request), build, cancellationToken).ConfigureAwait(false) ?? [];

        return (steps, CompiledSource.Of(steps, [], PathCase.In(_fileSystem, build.Directory)));
    }

    private CompilersLibraries LibrariesOf(HarnessConfig config, BuildRequest request, BuildDirectoryRecord configured)
    {
        var libraries = _toolchainReader.Libraries(request.BuildDirectory);
        var looksIn = BuildAdapters.EnvironmentFor(request.Variant.Overlay(config, request.Project), request).GetValueOrDefault("LIB")?.Split(';', StringSplitOptions.RemoveEmptyEntries) ?? [];

        return new([.. libraries.Directories, .. looksIn], [.. libraries.Own, .. configured.StandardLibraries]);
    }

    /// <summary>A file by its path from the tree's root, where it is of the tree; else whole.</summary>
    private static string FromRoot(string file, string tree, StringComparison comparison) => SpeltPath.Holds(tree, file, comparison) ? Below(tree, file, comparison) : file;

    private BuildPlaces PlacesOf(BuildRequest request, string directory, string tree)
        => new(
            _fileSystem,
            PathCase.ComparisonOf(PathCase.In(_fileSystem, request.TreeRoot)),
            (directory, "{build}"),
            (tree, "{tree}"),
            (Path.TrimEndingDirectorySeparator(Path.GetFullPath(request.BuildDirectory)), "{build}"),
            (Path.TrimEndingDirectorySeparator(Path.GetFullPath(request.TreeRoot)), "{tree}"));

    /// <summary>
    /// The build of the tree as it was before the change, configured as the leg's is and never built: the one kept, where it is of the same tree and options, else one configured now of a copy of
    /// the tree that is gone after. It stands in the leg's own build directory, so whatever holds, isolates, measures and clears that one does this; and it is stopped as the leg's build is where its machine has too little room.
    /// </summary>
    /// <remarks>What the configure runs may write in all of it, a link too: each file and directory here is made, written and removed by way of no link (<see cref="UnfollowedFiles"/>).</remarks>
    private async Task<SideBefore> BeforeAsync(
        HarnessConfig config,
        CMakeAdapter adapter,
        BuildRequest request,
        IReadOnlyList<FileBefore> before,
        CancellationToken cancellationToken)
    {
        var place = Path.Combine(Path.GetFullPath(request.BuildDirectory), BeforeDirectoryName);
        var directory = Path.Combine(place, "b");

        // Named as the tree is: a project may name itself by its directory.
        var tree = Path.Combine(place, "t", Path.GetFileName(Path.TrimEndingDirectorySeparator(Path.GetFullPath(request.TreeRoot))));
        var record = Path.Combine(place, BeforeRecordName);
        var wrote = Path.Combine(place, "w");
        var paths = PathCase.In(_fileSystem, request.TreeRoot);
        var comparison = PathCase.ComparisonOf(paths);
        var overlay = request.Variant.Overlay(config, request.Project);
        var environment = BuildAdapters.EnvironmentFor(overlay, request);
        var then = request with { TreeRoot = tree, BuildDirectory = directory };
        var configure = adapter.Phases(config, then, directory, overlay, environment).First();
        var (given, _, _, _) = await GivenAsync(config, request, adapter, environment, cancellationToken).ConfigureAwait(false);
        var was = before.ToDictionary(file => file.Path, StringComparer.Ordinal);
        var files = await FilesBeforeAsync(request.TreeRoot, request.BuildDirectory, was, cancellationToken).ConfigureAwait(false);
        var options = Hashed(string.Join('\n', configure.Arguments.Concat(given.OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => $"{pair.Key}={pair.Value}"))));
        IReadOnlyList<string> stood = [.. files.Concat(before.Where(file => file.Stood).Select(file => file.Path)).Order(StringComparer.Ordinal)];
        var names = Hashed(string.Join('\n', stood));
        var holds = Hashed(string.Join('\n', (await ReadBeforeAsync(stood).ConfigureAwait(false))
            .OrderBy(file => file.Key, StringComparer.Ordinal)
            .Select(file => $"{file.Key} {file.Value}")));
        IReadOnlyList<string> known = [.. files, .. before.Select(file => file.Path)];

        // CMake says of no preset file that it read it.
        IReadOnlyList<string> presets = configure.Arguments.Any(word => word.StartsWith("--preset", StringComparison.Ordinal)) ? [.. known.Where(file => Path.GetFileName(file) is "CMakePresets.json" or "CMakeUserPresets.json")] : [];

        if (KeptBefore(request, record) is { } kept && kept.Options == options && kept.Names == names && kept.Held == holds && _buildDirectoryGuard.Read(directory) is not null
            && (await ReadBeforeAsync(kept.Read.Keys).ConfigureAwait(false)).All(read => kept.Read[read.Key] == read.Value))
        {
            return new(directory, tree, wrote, known, [.. kept.Read.Keys, .. presets], null);
        }

        await using var floor = request.Floor is { } least
            ? await RoomFloorWatch.StartAsync(_fileSystem, least, request.BuildDirectory, _floorWait, message => _output.Warn(CommandName, $"{request.Leg}: {message}"), cancellationToken).ConfigureAwait(false)
            : null;
        using var making = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, floor?.Stopping ?? CancellationToken.None);

        try
        {
            UnfollowedFiles.DeleteDirectory(_fileSystem, request.TreeRoot, place);
            UnfollowedFiles.CreateDirectory(_fileSystem, request.TreeRoot, tree);

            foreach (var file in files)
            {
                making.Token.ThrowIfCancellationRequested();
                Work.Step();
                Copy(SpeltPath.ByName(file, request.TreeRoot), SpeltPath.ByName(file, tree));
            }

            foreach (var file in before.Where(file => file.Stood))
            {
                var at = SpeltPath.ByName(file.Path, tree);

                // One whose content is not carried stands as it is now, or empty: a configure that reads it is not taken for what it was.
                if (file.Content is { } content)
                {
                    Write(at, content);
                }
                else if (!Copy(SpeltPath.ByName(file.Path, request.TreeRoot), at))
                {
                    Write(at, []);
                }
            }

            var placed = StandingIn(tree);
            UnfollowedFiles.CreateDirectory(_fileSystem, request.TreeRoot, directory);
            var asked = _toolchainReader.Ask(directory);
            var ran = await _phaseRunner.RunAsync(
                configure with
                {
                    Phase = BeforePhase,
                    LogFile = BuildAdapters.LogFor(request, BeforePhase),
                    ClockStepToleranceMilliseconds = config.Defaults.ClockStepToleranceMilliseconds,
                    StallSeconds = config.Defaults.StallSeconds,
                    ProcessSlot = request.ProcessSlot is { } slotOf ? token => slotOf(BeforePhase, token) : null,
                },
                making.Token).ConfigureAwait(false);

            if (!ran.Passed)
            {
                return None($"the tree as it was before the change does not configure: {ran.Verdict().Detail}, in {ran.LogFile}");
            }

            if (_toolchainReader.ConfiguredFrom(directory, asked) is not { } read)
            {
                return None("CMake did not say which files the configure of the tree as it was before the change read");
            }

            var held = await ReadBeforeAsync(read.Select(file => FromRoot(file, tree, comparison)).Distinct(StringComparer.Ordinal)).ConfigureAwait(false);

            if (held.Keys.FirstOrDefault(file => was.TryGetValue(file, out var one) && one is { Stood: true, Content: null }) is { } unheld)
            {
                return None($"CMake configures by '{unheld}', and what it was before the change is not known: {was[unheld].Why}");
            }

            // What it wrote into the tree beside what it was given, which goes with the tree.
            foreach (var (file, written) in StandingIn(tree).Where(file => placed.GetValueOrDefault(file.Key) != file.Value))
            {
                Work.Step();
                var to = SpeltPath.ByName(file, wrote);
                UnfollowedFiles.CreateDirectory(_fileSystem, request.TreeRoot, Path.GetDirectoryName(to)!);
                UnfollowedFiles.Copy(_fileSystem, request.TreeRoot, SpeltPath.ByName(file, tree), request.TreeRoot, to);
            }

            Write(record, System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new ConfiguredBefore(options, names, holds, held), JsonStateFile.LineOptions));
            return new(directory, tree, wrote, known, [.. held.Keys, .. presets], null);
        }
        catch (Exception stopped) when (making.IsCancellationRequested && !cancellationToken.IsCancellationRequested && floor?.Why is { } room && KnownCauses.StoppedWithNothingToSay(stopped))
        {
            return None($"the tree as it was before the change was not configured: {room}");
        }
        finally
        {
            // Its files are the tree's: read again only where it is configured again.
            UnfollowedFiles.DeleteDirectory(_fileSystem, request.TreeRoot, tree);
        }

        SideBefore None(string why) => new(directory, tree, wrote, known, [], why);

        void Write(string at, byte[] content)
        {
            UnfollowedFiles.CreateDirectory(_fileSystem, request.TreeRoot, Path.GetDirectoryName(at)!);
            UnfollowedFiles.Write(_fileSystem, request.TreeRoot, at, stream => stream.Write(content));
        }

        // Each file below the directory, from it, and when it was last written.
        Dictionary<string, DateTime> StandingIn(string below)
            => _fileSystem.EnumerateFiles(below, recursive: true).ToDictionary(file => Below(below, file, StringComparison.Ordinal), _fileSystem.LastWriteTimeUtc, StringComparer.Ordinal);

        // What each file a configure read held on that side.
        async Task<IReadOnlyDictionary<string, string>> ReadBeforeAsync(IEnumerable<string> read)
        {
            var held = new Dictionary<string, string>(StringComparer.Ordinal);
            var alike = new List<string>();

            foreach (var file in read)
            {
                if (was.TryGetValue(file, out var one))
                {
                    held[file] = !one.Stood ? BuildRecord.Absent : one.Content is { } content ? FileContentHash.Of(content) : BuildRecord.Untold;
                }
                else
                {
                    alike.Add(file);
                }
            }

            foreach (var (file, digest) in await BuildRecord.HeldAsync(_fileSystem, request.TreeRoot, alike, cancellationToken).ConfigureAwait(false))
            {
                held[file] = digest;
            }

            return held;
        }

        bool Copy(string from, string to)
        {
            if (!_fileSystem.IsFileOrUnlooked(from))
            {
                return false;
            }

            if (_fileSystem.IsLink(from))
            {
                Write(to, _fileSystem.ReadAllBytes(from));
                return true;
            }

            UnfollowedFiles.CreateDirectory(_fileSystem, request.TreeRoot, Path.GetDirectoryName(to)!);
            UnfollowedFiles.Copy(_fileSystem, request.TreeRoot, from, request.TreeRoot, to);
            return true;
        }
    }

    private ConfiguredBefore? KeptBefore(BuildRequest request, string record)
    {
        try
        {
            using var held = UnfollowedFiles.OpenRead(_fileSystem, request.TreeRoot, record);
            return System.Text.Json.JsonSerializer.Deserialize<ConfiguredBefore>(held, JsonStateFile.LineOptions);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
        catch (System.Text.Json.JsonException)
        {
            // One written in part is none: the side is configured again.
            return null;
        }
    }

    /// <summary>Each file of the tree that the change left as it was, from its root, those of each repository within it that is there too; none of the build's own.</summary>
    private async Task<IReadOnlyList<string>> FilesBeforeAsync(string tree, string build, IReadOnlyDictionary<string, FileBefore> was, CancellationToken cancellationToken)
    {
        var files = new List<string>();
        var left = new Queue<string>([string.Empty]);
        var comparison = PathCase.ComparisonOf(PathCase.In(_fileSystem, tree));

        while (left.TryDequeue(out var within))
        {
            foreach (var name in (await _gitClient.ListTreeFilesAsync(Path.Combine(tree, within), cancellationToken: cancellationToken).ConfigureAwait(false)).Where(name => name.IsUtf8))
            {
                Work.Step();
                var path = within + name.Text.TrimEnd('/');
                var whole = SpeltPath.ByName(path, tree);

                if (was.ContainsKey(path) || SpeltPath.Holds(Path.GetFullPath(build), whole, comparison))
                {
                    continue;
                }

                if (_fileSystem.IsFileOrUnlooked(whole))
                {
                    files.Add(path);
                }
                else if (_fileSystem.IsDirectoryOrUnlooked(whole) && !_fileSystem.IsLink(whole)
                    && (_fileSystem.IsFileOrUnlooked(Path.Combine(whole, ".git")) || _fileSystem.IsDirectoryOrUnlooked(Path.Combine(whole, ".git"))))
                {
                    left.Enqueue(path + "/");
                }
            }
        }

        return files;
    }
}
