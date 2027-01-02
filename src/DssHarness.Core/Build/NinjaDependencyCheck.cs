using DssHarness.Core.FileSystem;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;

namespace DssHarness.Core.Build;

/// <summary>What the assembler of an object takes in.</summary>
/// <param name="Source">Its source, whole.</param>
/// <param name="Files">Each file it takes in that ninja does not make the object again for, whole.</param>
/// <param name="Edge">The build line that makes it.</param>
public sealed record AssembledRead(string Source, IReadOnlyList<string> Files, NinjaEdge Edge);

/// <summary>What a build directory's dependency records say.</summary>
/// <param name="ObjectsRead">How many objects had a dependency record at all.</param>
/// <param name="WithoutHeaders">Objects that recorded no header dependencies, and are not excused.</param>
/// <param name="Excused">
/// Objects that recorded none legitimately, each with the source that explains it.
/// </param>
/// <param name="Skipped">Why the check did not run, or null when it did.</param>
public sealed record NinjaDependencyReport(
    int ObjectsRead,
    IReadOnlyList<string> WithoutHeaders,
    IReadOnlyDictionary<string, string> Excused,
    string? Skipped)
{
    /// <summary>Each object of an assembler's source whose assembler is known to take in what is listed: its build sees to those files (<see cref="BuildService"/>).</summary>
    public IReadOnlyDictionary<string, AssembledRead> Assembled { get; init; } = new Dictionary<string, AssembledRead>(StringComparer.Ordinal);

    /// <summary>Objects of an assembler's source that nothing can have made again for what the assembler takes in, each with why as a clause: that is not known, or changes after each was made.</summary>
    public IReadOnlyDictionary<string, string> Unrecorded { get; init; } = new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>Whether every object that should have recorded headers did, and each file an assembler takes in has its object made again.</summary>
    public bool IsClean => Skipped is not null || (WithoutHeaders.Count == 0 && Unrecorded.Count == 0);

    /// <summary>What it found, in words; empty where it is clean.</summary>
    public string Said => ReportText.Clauses(new[]
    {
        WithoutHeaders.Count == 0 ? null : $"{ReportText.Counted(WithoutHeaders.Count, "object")} recorded no header dependencies: {Names.All(WithoutHeaders)}",
        Unrecorded.Count == 0 ? null
            : $"{ReportText.Counted(Unrecorded.Count, "object")} of an assembler's source could not be held to what the source takes in: "
                + ReportText.Apart(Unrecorded.Select(one => $"'{one.Key}' {one.Value}"))
                + "; name each file in the source's OBJECT_DEPENDS property, set_source_files_properties(<source> PROPERTIES OBJECT_DEPENDS <file>)",
    }.OfType<string>());
}

/// <summary>
/// Finds objects a build produced without recording which headers they depend on.
/// </summary>
/// <remarks>
/// An object with no recorded header dependencies is never rebuilt when a header it includes
/// changes, so the next build links yesterday's object and reports success. The check runs per leg,
/// on that leg's own build directory, because every leg has one: run only where the harness happens
/// to be, it leaves every other leg unchecked, and the leg most likely to be misconfigured is the
/// one nobody is sitting at.
/// </remarks>
/// <param name="processRunner">Runs ninja.</param>
/// <param name="fileSystem">Reads the build directory.</param>
/// <param name="platform">Says the system ninja runs the build on, which its manifest is read for.</param>
/// <param name="clock">Times the wait for ninja's answer; the system's where none is given.</param>
public sealed class NinjaDependencyCheck(IProcessRunner processRunner, IFileSystem fileSystem, IHostPlatform platform, TimeProvider? clock = null)
{
    /// <summary>The file a ninja build directory describes itself in.</summary>
    public const string ManifestFileName = "build.ninja";

    /// <summary>
    /// What a Ninja generator starts to build, and the name the check looks ninja up by when the build
    /// recorded no program of its own.
    /// </summary>
    public const string Program = "ninja";

    /// <summary>
    /// Runs ninja in <paramref name="buildDirectory"/> as the build ran it: a probe, run to its end through
    /// <see cref="BuildProbes"/>, so it sets no timeout of its own.
    /// </summary>
    /// <param name="buildDirectory">The build directory, which ninja runs in.</param>
    /// <param name="arguments">What ninja is asked.</param>
    /// <param name="programDirectories">
    /// The directories the build was given, for a ninja looked up by name: the one the survey found for the
    /// build, not "not installed".
    /// </param>
    /// <param name="program">The ninja the build ran, as its configuration recorded it, or <see langword="null"/> to look one up.</param>
    /// <param name="environment">The environment the build's phases ran in.</param>
    internal static ProcessRequest Request(
        string buildDirectory,
        IReadOnlyList<string> arguments,
        ProgramDirectories programDirectories,
        string? program,
        IReadOnlyDictionary<string, string?>? environment) => new()
        {
            FileName = string.IsNullOrWhiteSpace(program) ? Program : ProcessRunner.Anchored(program, buildDirectory),
            Arguments = arguments,
            ProgramDirectories = programDirectories,
            Environment = environment ?? new Dictionary<string, string?>(StringComparer.Ordinal),
            WorkingDirectory = buildDirectory,
        };

    private readonly IProcessRunner _processRunner = processRunner;
    private readonly IFileSystem _fileSystem = fileSystem;

    /// <summary>Says the system ninja runs a build on, which a manifest is read for (<see cref="NinjaManifest.Read"/>).</summary>
    private readonly IHostPlatform _platform = platform;
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    /// <summary>Checks one build directory.</summary>
    /// <param name="buildDirectory">The directory to read.</param>
    /// <param name="programDirectories">The directories the build put around its PATH, which ninja is looked up on too.</param>
    /// <param name="say">
    /// Says, through the output of the caller that owns the operation, what a stop of ninja could not reach or end
    /// (<see cref="Processes.UnreachedSaying"/>).
    /// </param>
    /// <param name="program">
    /// The ninja the build ran, as its configuration recorded it, or <see langword="null"/> to look one
    /// up. Read by the program that wrote them, the records are read the way they were written, and a
    /// ninja only the build's own environment could find is found all the same. A relative one is read
    /// from the build directory, where the check starts.
    /// </param>
    /// <param name="environment">
    /// The environment the build's phases ran in, which the check runs in too: a ninja looked up by
    /// name is found on the PATH the build had.
    /// </param>
    /// <param name="told">
    /// Told where the wait for ninja stands, every <see cref="Waiting.Waits.SaidEvery"/> it lasts: ninja is waited for to its
    /// end, however long it takes. Nothing is told where null.
    /// </param>
    /// <param name="cancellationToken">Stops the check.</param>
    /// <exception cref="HarnessException">
    /// The check could not run: the directory is missing, ninja could not be started, or it answered
    /// with nothing. An empty answer is a failure and never a pass — it is indistinguishable from
    /// "every object recorded its headers", and reading it as one is how a broken build directory
    /// stays green.
    /// </exception>
    public async Task<NinjaDependencyReport> CheckAsync(
        string buildDirectory,
        ProgramDirectories programDirectories,
        Action<string> say,
        string? program = null,
        IReadOnlyDictionary<string, string?>? environment = null,
        Action<Waiting.WaitTold>? told = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(programDirectories);

        if (!_fileSystem.IsDirectoryOrRaise(buildDirectory))
        {
            throw new HarnessException(
                HarnessExit.Refused,
                $"'{buildDirectory}' does not exist, so its dependency records cannot be read.");
        }

        var manifest = Path.Combine(buildDirectory, ManifestFileName);

        if (!_fileSystem.IsFileOrRaise(manifest))
        {
            // The one legitimate skip: a build system other than ninja records dependencies its own
            // way, and there is nothing here to read.
            return new NinjaDependencyReport(0, [], EmptyExcuses, $"'{buildDirectory}' is not a ninja build directory");
        }

        var records = await NinjaRebuildGraph
            .ReadRecordsAsync(_processRunner, _fileSystem, buildDirectory, programDirectories, program, environment, say, told, _clock, cancellationToken)
            .ConfigureAwait(false);

        var withoutHeaders = records.Values.Where(record => record.Count == 0).Select(record => record.Object).ToList();
        var assembled = records.Values.Where(record => record.Dependencies.Any(NinjaRebuildGraph.IsAssemblers)).Select(record => record.Object).ToList();

        if (withoutHeaders.Count + assembled.Count == 0)
        {
            return new NinjaDependencyReport(records.Count, [], EmptyExcuses, null);
        }

        var graph = new NinjaRebuildGraph(
            buildDirectory,
            NinjaManifest.Read(_fileSystem, buildDirectory, _platform.Current),
            records,
            _fileSystem,
            PathCase.In(_fileSystem, buildDirectory));
        var (flagged, excused) = Excuse(graph, withoutHeaders);
        var left = flagged.ToHashSet(StringComparer.Ordinal);
        var unrecorded = new Dictionary<string, string>(StringComparer.Ordinal);
        var known = new Dictionary<string, AssembledRead>(StringComparer.Ordinal);
        var assembler = new AssemblerFiles(_processRunner, _fileSystem, _platform.Current, _clock);

        // An empty record is asked of where it is one of a source that is not preprocessed, which legitimately has none; the rest are flagged for it already.
        foreach (var obj in flagged.Concat(assembled))
        {
            if (graph.EdgeFor(obj) is not { } edge || graph.AssembledFrom(edge) is not { } source || !_fileSystem.IsFileOrUnlooked(source)
                || (records[NinjaManifest.Normalize(obj)].Count == 0 && NinjaRebuildGraph.Preprocesses(edge, source)))
            {
                continue;
            }

            IReadOnlyList<string> without = [];

            if (!graph.ReadsItsSourceAlone(edge, source))
            {
                var (files, untold) = await assembler.TakenInAsync(edge, source, buildDirectory, programDirectories, environment, say, told, cancellationToken).ConfigureAwait(false);

                if (untold is not null)
                {
                    unrecorded[obj] = $"may take in a file that is not known, for {untold}";
                    left.Remove(obj);
                    continue;
                }

                without = [.. files.Where(file => !graph.RebuildsFor(edge, [file]))];
            }

            known[obj] = new(source, without, edge);

            if (left.Remove(obj))
            {
                excused[obj] = source;
            }
        }

        return new NinjaDependencyReport(records.Count, [.. flagged.Where(left.Contains)], excused, null) { Unrecorded = unrecorded, Assembled = known };
    }

    /// <summary>
    /// Each compile that ninja keeps a record of in <paramref name="buildDirectory"/>, and each other step it keeps one of:
    /// none where there is no record. Where no build line makes its output any more, nothing says what its command was,
    /// nor how what it read was told, though one that makes it again takes what is there for its own.
    /// </summary>
    /// <param name="buildDirectory">A build directory of ninja's.</param>
    /// <param name="programDirectories">The directories the build was given, for a ninja looked up by name.</param>
    /// <param name="say">Says what a stop of the program could not reach or end.</param>
    /// <param name="program">The ninja the build ran, as its configuration recorded it, or <see langword="null"/> to look one up.</param>
    /// <param name="environment">The environment the build's phases run in.</param>
    /// <param name="told">Told where the wait for ninja stands.</param>
    /// <param name="cancellationToken">Stops the check.</param>
    /// <exception cref="HarnessException">ninja could not be started, or failed.</exception>
    internal async Task<IReadOnlyList<CompileRead>> CompilesAsync(
        string buildDirectory,
        ProgramDirectories programDirectories,
        Action<string> say,
        string? program,
        IReadOnlyDictionary<string, string?> environment,
        Action<Waiting.WaitTold>? told = null,
        CancellationToken cancellationToken = default)
    {
        if (!_fileSystem.IsFileOrRaise(Path.Combine(buildDirectory, RecordsFileName)))
        {
            return [];
        }

        var records = await NinjaRebuildGraph
            .ReadRecordsAsync(
                _processRunner, _fileSystem, buildDirectory, programDirectories, program, environment, say, told, _clock, cancellationToken, empty: true)
            .ConfigureAwait(false);

        var manifest = NinjaManifest.Read(_fileSystem, buildDirectory, _platform.Current);

        var whole = IncludeSearch.WholeFrom(buildDirectory);

        return [.. records.Values.Where(record => whole(record.Object) is not null).Select(record =>
        {
            var edge = manifest.EdgeFor(record.Object);

            // Only cl leaves the source out, so only what it read can be nothing at all.
            return new CompileRead(
                whole(record.Object)!,
                edge?.Source is { } source ? whole(source) : null,
                record.Count == 0 && record.TakenIn is null && edge is not { Deps: "msvc" } ? null : [.. record.Dependencies.Concat(record.TakenIn ?? []).Select(whole).OfType<string>()],
                edge?.Command,
                buildDirectory,
                AsCl: edge is null or { Deps: "msvc" })
            {
                Makes = (edge?.Outputs ?? []).Select(whole).OfType<string>(),
                From = (edge?.Inputs ?? []).Select(whole).OfType<string>(),
            };
        })];
    }

    /// <summary>Whether <paramref name="output"/> is what its command makes of what is there now (<see cref="AssemblerFiles.MakesAsync"/>).</summary>
    /// <param name="read">What its assembler takes in, with its build line.</param>
    /// <param name="output">The object, whole.</param>
    /// <param name="buildDirectory">The build directory.</param>
    /// <param name="programDirectories">The directories the build put around its PATH.</param>
    /// <param name="say">Says what a stop of the assembler could not reach or end.</param>
    /// <param name="environment">The environment the build's phases ran in.</param>
    /// <param name="told">Told where the wait stands; nothing where null.</param>
    /// <param name="cancellationToken">Stops it.</param>
    /// <exception cref="HarnessException">Nothing could be made in the build directory.</exception>
    internal Task<bool> MakesAsync(
        AssembledRead read,
        string output,
        string buildDirectory,
        ProgramDirectories programDirectories,
        Action<string> say,
        IReadOnlyDictionary<string, string?>? environment,
        Action<Waiting.WaitTold>? told,
        CancellationToken cancellationToken)
        => new AssemblerFiles(_processRunner, _fileSystem, _platform.Current, _clock)
            .MakesAsync(read.Edge, read.Source, output, buildDirectory, programDirectories, environment, say, told, cancellationToken);

    /// <summary>The file ninja keeps what each compile read in.</summary>
    internal const string RecordsFileName = ".ninja_deps";

    /// <summary>
    /// Separates objects that legitimately recorded no headers from those that did not.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Only an object built under <c>deps = msvc</c> - its own build line's, or else its rule's - can
    /// record zero legitimately. Ninja reads its headers from <c>/showIncludes</c>, which never names
    /// the source itself, and drops every header whose path, as ninja holds it, names
    /// <c>program files</c> or <c>microsoft visual studio</c> as the system's own; so a translation
    /// unit that includes nothing, or only the standard library and the Windows SDK, records none. So
    /// does one built from a precompiled header under <c>/Yu</c> that includes, besides, only headers
    /// the precompiled header holds and guards - with <c>#pragma once</c> or an include guard - which
    /// cl has compiled and never opens again. Under <c>deps = gcc</c> a source that is preprocessed is always
    /// listed, so zero can never be legitimate, and an object built that way keeps the check's full strength
    /// whatever else the manifest builds. An assembler's <c>.s</c> is not preprocessed: gcc writes no
    /// dependency file for one, as measured, so it records zero, which <see cref="CheckAsync"/> judges by what the
    /// assembler takes in, as it does every record of an assembler's source: no compiler names what its assembler reads.
    /// </para>
    /// <para>
    /// So a zero is excused only where ninja rebuilds the object, all the same, for every header its
    /// compile surely includes: each header its command force-includes with <c>/FI</c>, and what its
    /// source and each of those headers include by a quoted include resolving beside them, where cl
    /// looks first, of a header ninja keeps - never inside a comment, and inside a conditional block
    /// only where the block is surely compiled. A block is surely compiled where its condition is a
    /// number, or asks whether <c>__cplusplus</c> is defined, which the unit's language answers - C++
    /// under <c>/TP</c> or for a C++ source, C under <c>/TC</c> or for a <c>.c</c> one - and never where
    /// it asks anything else: one under <c>#ifndef _WIN32</c> may be compiled out. CMake force-includes
    /// the header it precompiles in the object compiling it and in every unit built from it, holding
    /// its includes under <c>#ifdef __cplusplus</c> for C++.
    /// </para>
    /// <para>
    /// What ninja rebuilds the object for is the inputs of its build line and, for each input that is
    /// itself built, the dependencies its build recorded and its own inputs, however far back. The
    /// object compiling a precompiled header records everything the header holds, and each unit built
    /// from it names its <c>.pch</c>, so a held header is rebuilt for through that object; while it
    /// records nothing, nothing is rebuilt for a header the precompiled header holds, and neither that
    /// object nor any unit built from it is excused.
    /// </para>
    /// <para>
    /// Only what the object's own build line leads to ever excuses it: another object's record may have
    /// been written by an older build, under a Visual Studio in another language, or replayed by a
    /// compiler cache, and says nothing of whether ninja read what cl named for this one.
    /// </para>
    /// <para>
    /// The manifest is read the way ninja reads it - across the files it includes, where CMake keeps its
    /// rules, with ninja's escapes undone and its variables evaluated - so the source CMake names
    /// absolutely is a file that can be read, and the command a build line ran is the one cl was given.
    /// An object no build line produces, and a source that is not there or cannot be read, are never
    /// excused.
    /// </para>
    /// </remarks>
    private static (List<string> Flagged, Dictionary<string, string> Excused) Excuse(NinjaRebuildGraph graph, List<string> withoutHeaders)
    {
        var flagged = new List<string>();
        var excused = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var obj in withoutHeaders)
        {
            if (graph.EdgeFor(obj) is { Deps: "msvc", Source: { } source } edge
                && graph.SurelyIncluded(edge, source) is { } included
                && graph.RebuildsFor(edge, included))
            {
                excused[obj] = source;
            }
            else
            {
                flagged.Add(obj);
            }
        }

        return (flagged, excused);
    }

    private static readonly Dictionary<string, string> EmptyExcuses = new(StringComparer.Ordinal);
}
