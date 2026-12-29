using DssHarness.Core.Build;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Results;
using DssHarness.Core.Walks;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// Which sources each program of a tree's builds is made of, as CMake says it (<see cref="CMakeToolchainReader.Programs"/>): what a fixture of a whole program, or a
/// <c>main</c> that runs a framework's tests, runs around. Read of a build the first time it is asked of.
/// </summary>
/// <param name="toolchains">Says what each program of a build is made of.</param>
/// <param name="files">Reads the tree's build directories.</param>
/// <param name="units">The units asked of clang, by their keys.</param>
internal sealed class ClangPrograms(CMakeToolchainReader toolchains, IFileSystem files, IReadOnlyDictionary<string, ClangUnitAsked> units)
{
    /// <summary>Where a whole path of a build is read, as its units are (<see cref="ClangCompile.At"/>).</summary>
    internal Func<string, string> At { get; init; } = path => path;

    private readonly Dictionary<string, Build?> _builds = new(StringComparer.Ordinal);

    /// <summary>
    /// The units whose sources are built into a program one of <paramref name="of"/> is built into, by their keys; null where a build does not say it: one that names no program, a
    /// source no program of its build holds, and one in a library a program may open as it runs, which no build tells.
    /// </summary>
    /// <param name="of">Units, by their keys.</param>
    internal IReadOnlySet<string>? With(IEnumerable<string> of)
    {
        var with = new HashSet<string>(StringComparer.Ordinal);

        foreach (var source in Work.Each(of).SelectMany(unit => units[unit].Targets.Select(target => (Build: target.Split('\0'), units[unit].Question.File))).GroupBy(one => one.Build[0], StringComparer.Ordinal))
        {
            // A build that lists its compiles alone names no target, and no program.
            if (source.Any(one => one.Build.Length == 1) || BuildAt(source.Key) is not { } build || build.With(source.Select(one => one.File)) is not { } sources)
            {
                return null;
            }

            with.UnionWith(Work.Each(units).Where(unit => sources.Contains(unit.Value.Question.File)).Select(unit => unit.Key));
        }

        return with;
    }

    private Build? BuildAt(string directory)
    {
        if (!_builds.TryGetValue(directory, out var build))
        {
            try
            {
                build = toolchains.Programs(directory, null) is { Why: null } said ? new Build(said, PathCase.In(files, directory), At) : null;
            }
            catch (UntoldPathException)
            {
                // Which program holds a file is then said by nothing.
                build = null;
            }

            _builds[directory] = build;
        }

        return build;
    }

    /// <summary>The programs of one build.</summary>
    private sealed class Build
    {
        private readonly ILookup<string, CMakeProgram> _programs;
        private readonly ILookup<string, CMakeLibrary> _libraries;
        private readonly ILookup<CMakeLibrary, CMakeProgram> _programsOf;
        private readonly ILookup<CMakeLibrary, CMakeLibrary> _librariesOf;
        private readonly HashSet<CMakeLibrary> _linked;
        private readonly HashSet<string> _opened;
        private readonly StringComparer _paths;
        private readonly Func<string, string> _at;

        internal Build(CMakePrograms said, StringComparer paths, Func<string, string> at)
        {
            (_paths, _at) = (paths, at);
            _programs = Work.Each(said.Made).SelectMany(program => program.Sources.Select(source => (source: at(source), program))).ToLookup(one => one.source, one => one.program, paths);
            _libraries = Work.Each(said.Libraries).SelectMany(library => library.Sources.Select(source => (source: at(source), library))).ToLookup(one => one.source, one => one.library, paths);
            _programsOf = Work.Each(said.Made).SelectMany(program => program.Links.Concat(program.Unnamed).Select(library => (library, program))).ToLookup(one => one.library, one => one.program, Same);
            _librariesOf = Work.Each(said.Libraries).SelectMany(library => library.Links.Concat(library.Unnamed).Select(linked => (linked, library))).ToLookup(one => one.linked, one => one.library, Same);

            _linked = Reached(said.Made.SelectMany(program => program.Links.Concat(program.Unnamed))).ToHashSet(Same);

            // What a program may open as it runs, no build says of which: its tests may be of each.
            _opened = SourcesOf(said.Libraries.Where(library => library.Kind != CMakeLibraryKind.Static)).ToHashSet(paths);
        }

        private static IEqualityComparer<CMakeLibrary> Same => ReferenceEqualityComparer.Instance;

        /// <summary>Every source of the programs that hold one of <paramref name="sources"/>, and of the libraries a program may open; null where one is in no program, or in such a library.</summary>
        internal IReadOnlySet<string>? With(IEnumerable<string> sources)
        {
            var of = Work.Each(sources).Distinct(_paths).ToList();
            var holding = Walk.Visit(of.SelectMany(source => _libraries[source]), library => library, library => _librariesOf[library], comparer: Same).ToList();

            if (of.Exists(source => !_programs[source].Any() && !_libraries[source].Any(_linked.Contains)) || holding.Exists(library => library.Kind != CMakeLibraryKind.Static))
            {
                return null;
            }

            var programs = of.SelectMany(source => _programs[source]).Concat(holding.SelectMany(library => _programsOf[library])).ToHashSet<CMakeProgram>(ReferenceEqualityComparer.Instance);

            return programs.SelectMany(program => program.Sources).Select(_at).Concat(SourcesOf(programs.SelectMany(program => program.Links.Concat(program.Unnamed)))).Concat(_opened).ToHashSet(_paths);
        }

        /// <summary>The sources of <paramref name="libraries"/> and of all they link, at any remove.</summary>
        private IEnumerable<string> SourcesOf(IEnumerable<CMakeLibrary> libraries)
            => Reached(libraries).SelectMany(library => library.Sources).Select(_at);

        private static IEnumerable<CMakeLibrary> Reached(IEnumerable<CMakeLibrary> libraries)
            => Walk.Visit(libraries, library => library, library => library.Links.Concat(library.Unnamed), comparer: Same);
    }
}
