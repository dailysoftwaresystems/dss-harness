using DssHarness.Core.Build;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Walks;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// The main checkout's builds, as they say how the files of another worktree of it are compiled that has no build of its own yet: each whose last configure read what stands in that worktree too, file by
/// file as CMake lists them, with what the harness's configuration there has it given. A path of the checkout is read as the worktree's own, by the root alone, and one of the build's as it stands there, but for what a
/// command of the build makes of what is otherwise in the worktree. Nothing is run, and nothing written there.
/// </summary>
internal sealed class ClangLent
{
    private readonly IFileSystem _files;
    private readonly CMakeToolchainReader _toolchains;
    private readonly PlatformId _system;
    private readonly CodeGraphTree _tree;
    private readonly CodeGraphTreeRoot _main;
    private readonly Lazy<HarnessConfig?> _config;

    /// <summary>The worktree from the main checkout, where it stands in it.</summary>
    private readonly string? _within;
    private readonly Dictionary<string, string?> _fromMain = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (string? Answered, FileStanding? Recorded)> _seen = new(StringComparer.Ordinal);
    private bool _isUnread;

    private ClangLent(IFileSystem files, CMakeToolchainReader toolchains, PlatformId system, CodeGraphTree tree, string main)
    {
        (_files, _toolchains, _system, _tree) = (files, toolchains, system, tree);
        _main = CodeGraphTreeRoot.Of(files, main);
        _within = _main.PathOf(tree.Root);
        _config = new(() =>
        {
            try
            {
                return new JsonConfigStore(files).Load(Path.Combine(tree.Root, HarnessLayout.ConfigFileRelative));
            }
            catch (ConfigException)
            {
                // Whoever builds there is told why.
                return null;
            }
        });
    }

    /// <summary>The builds' directories, whole.</summary>
    internal IReadOnlyList<string> Directories { get; private init; } = [];

    /// <summary>What says, in the sync's words, that they were read.</summary>
    internal string Said => $"C and C++ are read as the main checkout's {ReportWords(Directories)} the same project, configured from the same files, as this tree has no build of its own yet";

    private string ReportWords(IReadOnlyList<string> directories)
        => $"{(directories.Count == 1 ? "build" : "builds")} {Names.All([.. directories.Select(directory => $"'{_main.PathOf(directory) ?? directory}'")])} {(directories.Count == 1 ? "compiles" : "compile")}";

    /// <summary>
    /// Those of the main checkout's builds that say how the files of <paramref name="tree"/> are compiled; or why none does, null where that has none to ask or the tree is its own.
    /// </summary>
    /// <param name="files">Reads them.</param>
    /// <param name="toolchains">Reads what CMake answered of them.</param>
    /// <param name="system">The system that builds.</param>
    /// <param name="tree">The tree.</param>
    /// <param name="reading">Told each file and directory that decides whether one is taken, before it is read.</param>
    /// <returns>Those, or why none; and whether something that decides it could not be read, so the next asking may come to another answer though nothing moved.</returns>
    internal static (ClangLent? Lent, string? Why, bool IsUnread) Of(IFileSystem files, CMakeToolchainReader toolchains, PlatformId system, CodeGraphTree tree, Action<string>? reading = null)
    {
        if (tree.Main is not { } main || Path.Combine(main, VariantKey.BuildRootName) is not { } builds || !files.IsDirectoryOrUnlooked(builds))
        {
            return (null, null, false);
        }

        string? why = null;
        var lent = new ClangLent(files, toolchains, system, tree, main);
        var directories = new List<string>();

        try
        {
            foreach (var build in files.EnumerateDirectories(builds).Order(StringComparer.Ordinal).Where(build => toolchains.Answered(build) is not null))
            {
                reading?.Invoke(Path.Combine(build, BuildRecord.FileName));
                var stands = lent.StandingOf(build);

                if (lent.Otherwise(build, main, reading) is { } otherwise)
                {
                    why ??= $"'{VariantKey.BuildRootName}/{Path.GetFileName(build)}' {otherwise}";
                    continue;
                }

                lent._seen[build] = stands;
                directories.Add(build);
            }
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return (null, $"it could not be read: {ex.Message.TrimEnd('.')}", true);
        }

        return directories.Count == 0 ? (null, why, lent._isUnread) : (new(files, toolchains, system, tree, main) { Directories = directories, Seen = lent._seen }, null, lent._isUnread);
    }

    /// <summary>Why nothing of a build is taken that is another than it was as it was read, as a clause.</summary>
    internal const string Moved = "the main checkout's build was made anew, or taken away, as it was read";

    private IReadOnlyDictionary<string, (string? Answered, FileStanding? Recorded)> Seen { get; init; } = new Dictionary<string, (string?, FileStanding?)>();

    /// <summary>Whether each of them is the build it was before it was read: one made anew meanwhile, or taken away, was read in part.</summary>
    internal bool Stands()
    {
        try
        {
            return Seen.All(build => StandingOf(build.Key) == build.Value);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return false;
        }
    }

    private (string? Answered, FileStanding? Recorded) StandingOf(string build) => (_toolchains.Answered(build), _files.StandingOf(Path.Combine(build, BuildRecord.FileName)));

    /// <summary>Why the configure of <paramref name="build"/> is none the worktree would have, as a clause that follows its name; null where it is.</summary>
    private string? Otherwise(string build, string main, Action<string>? reading)
    {
        // It says so as a build of it runs, too.
        if (BuildRecord.In(_files, build) is not { Configured: { Count: > 0 } configured } record)
        {
            // One that is there may be written or held just now.
            _isUnread |= _files.IsFileOrUnlooked(Path.Combine(build, BuildRecord.FileName));
            return "does not say by which files it was configured, as one that is being made does not";
        }

        if (record.Resolved is not { } resolved)
        {
            return "does not say what its configure was given, as one an earlier version made does not";
        }

        reading?.Invoke(Path.Combine(_tree.Root, HarnessLayout.ConfigFileRelative));

        if (!Resolved(Path.GetFileName(build)).Contains(resolved))
        {
            return $"was configured otherwise than '{HarnessLayout.ConfigFileRelative}' says here";
        }

        foreach (var (file, held) in configured)
        {
            Work.Step();
            var place = At(ClangCompiles.Whole(file, main));
            reading?.Invoke(place);

            var here = BuildRecord.Held(_files, place);

            if (here == BuildRecord.Untold)
            {
                _isUnread = true;
                return $"was configured from '{file}', which could not be read here";
            }

            if (held != here)
            {
                return $"was configured from another '{file}'";
            }
        }

        return null;
    }

    /// <summary>What the worktree's own configuration has a configure given of each leg of this machine that builds in a directory named <paramref name="build"/>; nothing where it cannot be read.</summary>
    private IEnumerable<string> Resolved(string build)
    {
        if (_config.Value is not { } config)
        {
            return [];
        }

        return config.Legs.Values.Where(leg => leg.Ssh is null && leg.Wsl is null)
            .Select(leg => (Variant: VariantKey.For(config, leg, leg.Os), Project: VariantKey.ProjectFor(config, leg)))
            .Where(leg => leg.Project is { } project && BuildAdapters.Find(project.Type) is CMakeAdapter && _main.Paths.Equals(leg.Variant.DirectoryName, build))
            .Select(leg => CMakeAdapter.Resolved(config, leg.Variant, leg.Project!, config.Hosts.Local.Env));
    }

    /// <summary>
    /// Where the worktree has <paramref name="path"/>, a whole one: at the same place below its own root where it is the main checkout's, else as it is, as one of a build there, and one of the worktree itself, is.
    /// </summary>
    internal string At(string path)
        => _main.FolderOf(path) is { } from && IsMains(from) ? from.Length == 0 ? _tree.Root : Path.Combine(_tree.Root, from.Replace('/', Path.DirectorySeparatorChar)) : path;

    /// <summary>Whether the path <paramref name="from"/> the main checkout is one of its tree: none of a build's, nor of the worktree where that stands in it.</summary>
    private bool IsMains(string from) => !IsOfABuild(from) && (_within is null || !IsBelow(from, _within));

    // What is there says it: a project may keep files of its own beside its builds.
    private bool IsOfABuild(string from)
        => IsBelow(from, VariantKey.BuildRootName) && from.Split('/') is [_, { Length: > 0 } build, ..] && _files.IsFileOrUnlooked(Path.Combine(_main.Directory, VariantKey.BuildRootName, build, BuildRecord.FileName));

    private bool IsBelow(string from, string directory) => _main.Paths.Equals(from, directory) || (from.Length > directory.Length && from[directory.Length] == '/' && _main.Paths.Equals(from[..directory.Length], directory));

    private string? FromMain(string path)
    {
        if (!_fromMain.TryGetValue(path, out var from))
        {
            _fromMain[path] = from = _main.PathOf(path);
        }

        return from;
    }

    /// <summary>
    /// What of <paramref name="units"/>, read by these builds, is not what the worktree says: each that read a file of the main checkout's own, as one a define names whole, and each that read what a
    /// command of the build made of a file that is otherwise here, by a program of the build otherwise made, or one whose commands are not read.
    /// </summary>
    internal async Task<ClangLentSaid> AgainstAsync(ClangRecords records, IReadOnlyList<ClangUnitAsked> asked, IReadOnlyDictionary<string, ClangUnitRecord> units, CancellationToken cancellationToken)
    {
        var problems = new Dictionary<string, string>(StringComparer.Ordinal);
        var made = new Dictionary<string, List<string>>(_main.Paths);

        foreach (var (outside, reading) in Work.Each(units).Where(unit => unit.Value.Outside.Length > 0).GroupBy(unit => unit.Value.Outside, unit => unit.Key, StringComparer.Ordinal).Select(one => (one.Key, one.ToList())))
        {
            foreach (var file in Work.Each(records.OutsideFiles(outside)))
            {
                if (FromMain(file) is not { } from || (_within is not null && IsBelow(from, _within)))
                {
                    continue;
                }

                if (!IsOfABuild(from))
                {
                    foreach (var unit in reading)
                    {
                        _ = problems.TryAdd(unit, $"the main checkout's build has it read that checkout's own '{from}', by the whole path of it");
                    }
                }
                else if (made.TryGetValue(from, out var readers))
                {
                    readers.AddRange(reading);
                }
                else
                {
                    made[from] = [.. reading];
                }
            }
        }

        foreach (var build in made.Count == 0 ? [] : Directories)
        {
            var directory = _main.PathOf(build)!;

            if (made.Keys.Any(file => IsBelow(file, directory)))
            {
                foreach (var (file, why) in await MadeOtherwiseAsync(build, asked, units, records, [.. made.Keys.Where(file => IsBelow(file, directory))], cancellationToken).ConfigureAwait(false))
                {
                    foreach (var unit in made.GetValueOrDefault(file) ?? [])
                    {
                        _ = problems.TryAdd(unit, $"it reads '{file}' of the main checkout's build, {why}");
                    }
                }
            }
        }

        // None of what was read of it is taken where it was made anew since: a unit may hold what the build before it made. The next sync reads what stands then.
        if (!Stands())
        {
            foreach (var unit in units.Keys)
            {
                problems[unit] = Moved;
            }
        }

        return new(problems, ClangRecords.Digest([.. Directories, .. problems.OrderBy(problem => problem.Key, StringComparer.Ordinal).Select(problem => $"{problem.Key}\0{problem.Value}")]));
    }

    /// <summary>Each file <paramref name="build"/>'s commands make, from the main checkout, that they would make otherwise in the worktree, or may, with why as a clause.</summary>
    private async Task<IReadOnlyDictionary<string, string>> MadeOtherwiseAsync(
        string build,
        IReadOnlyList<ClangUnitAsked> asked,
        IReadOnlyDictionary<string, ClangUnitRecord> units,
        ClangRecords records,
        IReadOnlyList<string> read,
        CancellationToken cancellationToken)
    {
        var otherwise = new Dictionary<string, string>(_main.Paths);
        IReadOnlyDictionary<string, string> Each(string why) => read.ToDictionary(file => file, _ => why, _main.Paths);

        try
        {
            var generator = _toolchains.GeneratorOf(build);
            var isSaid = Ninja.Generates(generator) || MakeCompiles.Generates(generator);

            if (!isSaid && !VisualStudioSteps.Generates(generator))
            {
                return Each($"and what the commands of generator '{generator}' take in is not read");
            }

            var (projects, notRead) = isSaid ? ([], null) : VisualStudioSteps.EdgesIn(_files, build);
            var edges = isSaid ? NinjaManifest.Of(_files, build, _system) : NinjaManifest.Of(projects);

            if (notRead is not null)
            {
                return Each($"and what the commands of its target '{notRead}' take in is not read");
            }

            var own = new OwnSteps(_files, edges, (build, _main.Directory), _system, _main.Paths);
            var steps = edges.Edges.Where(edge => edge.Rule == OwnSteps.Rule).ToHashSet<NinjaEdge>(ReferenceEqualityComparer.Instance);

            if (steps.Count == 0)
            {
                return otherwise;
            }

            var whole = IncludeSearch.WholeFrom(build);
            var record = BuildRecord.In(_files, build);
            var hasPassed = BuildProof.Passed(_files, _main.Directory, build);
            var done = new HashSet<NinjaEdge>(ReferenceEqualityComparer.Instance);
            var left = new Queue<string>();
            var alike = new Dictionary<string, bool>(_main.Paths);

            // Several projects can be built in one directory, and the last build there ran the commands of its own alone.
            var isOfOne = BuildProof.CountIn(_files, build) == 1;

            // What a file is made of, that no command says: a program's sources, and all that those read.
            var into = new Dictionary<string, List<string>>(_main.Paths);

            void Is(string file, string why)
            {
                if (_main.PathOf(file) is { } from && otherwise.TryAdd(from, why))
                {
                    left.Enqueue(file);
                }
            }

            void Makes(NinjaEdge step, string why)
            {
                if (steps.Contains(step) && done.Add(step))
                {
                    foreach (var output in Work.Each(step.Outputs).Select(whole).OfType<string>())
                    {
                        Is(output, why);
                    }
                }
            }

            foreach (var step in steps)
            {
                if (!hasPassed)
                {
                    Makes(step, "whose last build did not pass, so what its commands made may be of an earlier tree");
                }
                else if (step.Deps is not null)
                {
                    Makes(step, "made by a command that says only as it runs what it reads");
                }
            }

            var names = _tree.Entries.Keys.Concat(record?.Tree?.Keys ?? []).Concat(record?.Contents.Keys ?? []).Distinct(_main.Paths);

            foreach (var name in Work.Each(names))
            {
                List<NinjaEdge> taking = [.. own.Taking(name).Concat(own.Holding(name)?.Edges ?? []).Where(step => steps.Contains(step) && !done.Contains(step))];

                if (taking.Count == 0)
                {
                    continue;
                }

                var isAlike = await AlikeAsync(name).ConfigureAwait(false);

                foreach (var step in taking.Where(step => !isAlike || (!isOfOne && !IsOlder(name, step))))
                {
                    Makes(step, isAlike ? $"made before '{name}' came to be what it is" : $"made of '{name}', which is otherwise here");
                }
            }

            await OfProgramsAsync().ConfigureAwait(false);

            while (left.TryDequeue(out var file))
            {
                Work.Step();
                var why = otherwise[_main.PathOf(file)!];

                foreach (var step in own.TakingOfTheBuild(file))
                {
                    Makes(step, why);
                }

                foreach (var program in into.GetValueOrDefault(_main.PathOf(file)!) ?? [])
                {
                    Is(program, why);
                }
            }

            return otherwise;

            bool IsOlder(string name, NinjaEdge step) => IsOlderThan(name, step.Outputs);

            bool IsOlderThan(string name, IEnumerable<string> outputs)
                => SpeltPath.ByName(name, _main.Directory) is var there && _files.IsFileOrUnlooked(there) && _files.LastWriteTimeUtc(there) is var written
                    && Work.Each(outputs).Select(whole).OfType<string>().Where(_files.IsFileOrUnlooked).All(output => _files.LastWriteTimeUtc(output) >= written);

            // Whether the worktree holds what the last build took of the file.
            async Task<bool> AlikeAsync(string name)
            {
                if (!alike.TryGetValue(name, out var isAlike))
                {
                    var here = (await BuildRecord.HeldAsync(_files, _tree.Root, [name], cancellationToken).ConfigureAwait(false))[name];

                    if (record?.Contents.TryGetValue(name, out var took) == true)
                    {
                        isAlike = took == here;
                    }
                    else
                    {
                        var there = SpeltPath.ByName(name, _main.Directory);
                        isAlike = here != BuildRecord.Absent && here != BuildRecord.Untold && _files.IsFileOrUnlooked(there)
                            && record?.Dated.TryGetValue(name, out var dated) == true && dated == _files.LastWriteTimeUtc(there)
                            && (await BuildRecord.HeldAsync(_files, _main.Directory, [name], cancellationToken).ConfigureAwait(false))[name] == here;
                    }

                    alike[name] = isAlike;
                }

                return isAlike;
            }

            async Task OfProgramsAsync()
            {
                var said = _toolchains.Programs(build, null);
                var byFile = said.Made.ToLookup(program => program.File, _main.Paths);
                var bySource = asked.ToLookup(unit => unit.Question.File, _main.Paths);
                var programs = own.Places.Where(place => _main.PathOf(place) is { } from && IsOfABuild(from) && (byFile[place].Any() || (said.Why is not null && _files.IsFileOrUnlooked(place))))
                    .Distinct(_main.Paths).Where(place => own.TakingOfTheBuild(place).Any(steps.Contains)).ToList();

                foreach (var program in programs)
                {
                    Work.Step();

                    if (said.Why is not null)
                    {
                        Is(program, $"made by '{Path.GetFileName(program)}', and of what that is made is not told");
                        continue;
                    }

                    var sources = byFile[program].SelectMany(made => made.Sources.Concat(Walk.Visit(made.Links.Concat(made.Unnamed), library => library, library => library.Links.Concat(library.Unnamed),
                        comparer: (IEqualityComparer<CMakeLibrary>)ReferenceEqualityComparer.Instance).SelectMany(library => library.Sources))).Distinct(_main.Paths);

                    foreach (var source in sources)
                    {
                        var ways = bySource[At(source)].Select(unit => units.GetValueOrDefault(unit.Key)).ToList();

                        if (ways.Count == 0 || ways.Exists(unit => unit is null or { Problem: not null }))
                        {
                            Is(program, $"made by '{Path.GetFileName(program)}', of whose '{Path.GetFileName(source)}' is not told what it reads");
                            break;
                        }

                        foreach (var file in ways.SelectMany(unit => unit!.Read).Distinct(StringComparer.Ordinal))
                        {
                            var isAlike = await AlikeAsync(file).ConfigureAwait(false);

                            if (!isAlike || (!isOfOne && !IsOlderThan(file, [program])))
                            {
                                Is(program, isAlike ? $"made by '{Path.GetFileName(program)}', which was made before '{file}' came to be what it is" : $"made by '{Path.GetFileName(program)}', of whose '{file}' is otherwise here");
                                break;
                            }
                        }

                        foreach (var from in ways.SelectMany(unit => records.OutsideFiles(unit!.Outside)).Append(source).Select(FromMain).OfType<string>().Where(IsOfABuild))
                        {
                            if (!into.TryGetValue(from, out var of))
                            {
                                into[from] = of = [];
                            }

                            of.Add(program);

                            if (otherwise.TryGetValue(from, out var why))
                            {
                                Is(program, why);
                            }
                        }
                    }
                }
            }
        }
        catch (Exception ex) when (KnownCauses.FileFailureOrUntoldPlace(ex))
        {
            return Each($"and what that build's commands take in could not be read: {KnownCauses.Words(ex).TrimEnd('.')}");
        }
    }
}

/// <summary>What of the units read by another checkout's builds is not what the worktree says (<see cref="ClangLent.AgainstAsync"/>).</summary>
/// <param name="Problems">Why, of each such unit, by its key.</param>
/// <param name="Digest">What names the builds and those.</param>
internal sealed record ClangLentSaid(IReadOnlyDictionary<string, string> Problems, string Digest)
{
    /// <summary>Of a tree whose own builds say how it is compiled.</summary>
    internal static ClangLentSaid None { get; } = new(new Dictionary<string, string>(), string.Empty);

    /// <summary><paramref name="units"/>, each of those left out with why.</summary>
    internal IReadOnlyDictionary<string, ClangUnitRecord> Of(IReadOnlyDictionary<string, ClangUnitRecord> units)
        => Problems.Count == 0 ? units : units.ToDictionary(unit => unit.Key, unit => Problems.TryGetValue(unit.Key, out var why) && unit.Value.Problem is null ? Without(unit.Value, why) : unit.Value, StringComparer.Ordinal);

    private static ClangUnitRecord Without(ClangUnitRecord unit, string why)
        => unit with
        {
            Problem = $"'{unit.Main}' is not told: {why}; run '{ToolPackage.Command} build --legs <leg>' in the tree once",
            Failure = ClangFailure.Lacking,
            Shares = [],
            Defines = [],
            Gives = [],
            Suites = [],
            Tests = [],
            Around = [],
        };
}
