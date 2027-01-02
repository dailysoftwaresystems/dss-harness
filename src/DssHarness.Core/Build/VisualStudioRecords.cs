using System.Text;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;

namespace DssHarness.Core.Build;

/// <summary>
/// What a build by Visual Studio's own generator made of what, as MSBuild records it to tell what to make again: beside each target's objects, in a <c>.tlog</c> directory, the files each compile, library and
/// link read and wrote. With the commands its projects say (<see cref="VisualStudioSteps"/>) these are the steps ninja's manifest and its records say of the same build.
/// </summary>
/// <remarks>
/// Measured with Visual Studio 18 and CMake 4.3.2: <c>CL.read.1.tlog</c> names by a line that begins with <c>^</c> a source, or several with <c>|</c> between, and then each file it read, <c>Cl.items.tlog</c>
/// each source with its object, <c>link</c> and <c>Lib-link</c> the objects and what was read and made of them - all in capitals but the items, some behind <c>\\?\</c>: each file a project or an item names is spelt as it does, and each beside the objects as it stands there.
/// </remarks>
/// <param name="Edges">Each step, as ninja's manifest would say it: the project's own first.</param>
/// <param name="Compiles">What each compile read.</param>
internal sealed record VisualStudioRecords(IReadOnlyList<NinjaEdge> Edges, IReadOnlyList<CompileRead> Compiles)
{
    private const string Ending = ".tlog";

    /// <summary>What a link reads of its own to say where a program's lines come from, which its program does nothing by.</summary>
    private static readonly string[] Beside = [".pdb", ".ilk", ".exp"];

    /// <summary>The records of the build in <paramref name="directory"/>.</summary>
    /// <param name="fileSystem">Reads them.</param>
    /// <param name="directory">A directory CMake generated Visual Studio's projects in, whole.</param>
    /// <param name="tree">The tree it is built of, whole.</param>
    /// <param name="configuration">The configuration that is built there; null where that is not known, and each is read.</param>
    /// <exception cref="IOException">What CMake generated, or a record, is not there or not as it is known to be.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not read it.</exception>
    internal static VisualStudioRecords In(IFileSystem fileSystem, string directory, string tree, string? configuration)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        ArgumentException.ThrowIfNullOrWhiteSpace(tree);

        var edges = new List<NinjaEdge>();
        var compiles = new List<CompileRead>();

        var built = new List<(VisualStudioProject Project, string Kept)>();
        var spelt = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var project in VisualStudioSteps.ProjectsIn(fileSystem, directory, configuration))
        {
            Work.Step();
            edges.AddRange(project.Own);

            foreach (var named in Work.Each(project.Makes.Select(made => SpeltPath.WholeOrThrow(made, project.Directory)).Concat(project.Own.SelectMany(step => step.Outputs.Concat(step.Inputs)))))
            {
                _ = spelt.TryAdd(named, named);
            }

            // Each configuration has its own.
            var places = project.Objects.Select(objects => SpeltPath.WholeOrThrow(objects, project.Directory)).Where(fileSystem.IsDirectoryOrUnlooked).ToList();

            foreach (var stands in Work.Each(places.SelectMany(objects => fileSystem.EnumerateFiles(objects, recursive: false))))
            {
                _ = spelt.TryAdd(stands, stands);
            }

            var records = places.SelectMany(objects => fileSystem.EnumerateDirectories(objects)).Where(kept => Path.GetExtension(kept).Equals(Ending, StringComparison.OrdinalIgnoreCase)).ToList();

            if (records.Count == 0)
            {
                // One nothing was built of has made nothing.
                if (project.Makes.Select(made => SpeltPath.WholeOrThrow(made, project.Directory)).FirstOrDefault(fileSystem.IsFileOrUnlooked) is { } made)
                {
                    throw new IOException($"MSBuild's records of '{Path.GetFileName(made)}' are not beside its objects.");
                }

                continue;
            }

            foreach (var kept in records)
            {
                built.Add((project, kept));

                foreach (var (source, made) in ItemsIn(fileSystem, kept))
                {
                    _ = spelt.TryAdd(source, source);
                    _ = spelt.TryAdd(made, made);
                }
            }
        }

        foreach (var (project, kept) in built)
        {
            Of(fileSystem, (directory, tree), project, kept, spelt, edges, compiles);
        }

        // An object of the build that nothing says the making of would leave what it is made of unseen.
        var makes = edges.SelectMany(edge => Work.Each(edge.Outputs)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var unmade = edges.Where(CMakeNinjaRule.Links).SelectMany(edge => Work.Each(edge.Inputs))
            .FirstOrDefault(input => Path.GetExtension(input).ToLowerInvariant() is ".obj" or ".res" && SpeltPath.Holds(directory, input, StringComparison.OrdinalIgnoreCase) && !makes.Contains(input));

        return unmade is null ? new(edges, compiles) : throw new IOException($"no record of MSBuild's says what '{Path.GetFileName(unmade)}' was made of.");
    }

    private static void Of(IFileSystem fileSystem, (string Build, string Tree) at, VisualStudioProject project, string kept, Dictionary<string, string> spelt, List<NinjaEdge> edges, List<CompileRead> compiles)
    {
        var read = Sections("CL.read");
        var wrote = Sections("CL.write");
        var commands = Sections("CL.command");

        var items = ItemsIn(fileSystem, kept).ToList();
        var stems = items.Select(item => StemOf(item.Source)).ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var (source, made) in items)
        {
            // Beside its object, what others are compiled with: a precompiled header, a module's interface. What several compiled at once wrote is said of them all, and is of the one it is named by.
            var beside = (wrote.GetValueOrDefault(source) ?? []).Where(file => IsOfItsOwn(file) && !Path.GetExtension(file).Equals(".obj", StringComparison.OrdinalIgnoreCase)
                && (StemOf(file).Equals(StemOf(source), StringComparison.OrdinalIgnoreCase) || !stems.Contains(StemOf(file)))).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var command = string.Join('\n', commands.GetValueOrDefault(source) ?? []);

            edges.Add(new($"CXX_COMPILER__{project.Name}", [made, .. beside], [source], source, null, string.Empty));
            compiles.Add(new(made, source, read.GetValueOrDefault(source), command, project.Directory, AsCl: false) { Makes = beside });
            compiles.AddRange(beside.Where(file => !file.EndsWith(".pch", StringComparison.OrdinalIgnoreCase)).Select(file => new CompileRead(file, source, read.GetValueOrDefault(source), command, project.Directory, AsCl: false)));
        }

        // Any other tool, as the resource compiler and the assembler, keeps the same two: what it made of each root is of what it read for it.
        foreach (var tool in fileSystem.EnumerateFiles(kept, recursive: false).Select(file => Path.GetFileName(file).Split('.')[0]).Distinct(StringComparer.OrdinalIgnoreCase).Except(["CL", "link", "Lib-link", "Lib", "CustomBuild"], StringComparer.OrdinalIgnoreCase).ToList())
        {
            var reads = Sections($"{tool}.read");

            foreach (var (source, made) in Sections($"{tool}.write"))
            {
                edges.Add(new($"{tool.ToUpperInvariant()}_COMPILER__{project.Name}", made, [source, .. reads.GetValueOrDefault(source) ?? []], source, null, string.Empty));
            }
        }

        Link("Lib-link", "Lib", "CXX_STATIC_LIBRARY_LINKER__");
        Link("link", "link", project.IsProgram ? "CXX_EXECUTABLE_LINKER__" : "CXX_SHARED_LIBRARY_LINKER__");

        // One link, or none, of all the objects of the target.
        void Link(string record, string command, string rule)
        {
            var made = Files($"{record}.write").Where(IsOfItsOwn).ToList();

            if (made.Count > 0)
            {
                var ran = string.Join('\n', Sections($"{command}.command").Values.SelectMany(lines => lines));

                // A library that neither the build nor the tree holds and the linker found by its name alone, as each of the system's, is one the command names, and none of what is given.
                var given = NamedLibraries.WordsOf(ran, PlatformId.Windows).Where(word => IsLibrary(word) && word.IndexOfAny(['/', '\\']) >= 0)
                    .Select(word => SpeltPath.Whole(word, project.Directory)).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);

                edges.Add(new(rule + project.Name, made, [.. Files($"{record}.read").Where(file => IsOfItsOwn(file) && (!IsLibrary(file) || given.Contains(file) || SpeltPath.Holds(at.Build, file, StringComparison.OrdinalIgnoreCase) || SpeltPath.Holds(at.Tree, file, StringComparison.OrdinalIgnoreCase)))], null, null, ran));
            }
        }

        static string StemOf(string file) => Path.GetFileName(file).Split('.')[0];

        static bool IsLibrary(string file) => Path.GetExtension(file).Equals(".lib", StringComparison.OrdinalIgnoreCase);

        static bool IsOfItsOwn(string file) => !Beside.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase);

        // What it was made of, the objects it is named by among them, each once.
        IEnumerable<string> Files(string record)
            => Sections(record) is var sections && record.EndsWith("write", StringComparison.Ordinal) ? sections.Values.SelectMany(files => files).Distinct(StringComparer.OrdinalIgnoreCase)
                : sections.SelectMany(section => section.Value.Prepend(section.Key)).Distinct(StringComparer.OrdinalIgnoreCase);

        // By each root alone: what is written under several is of each.
        Dictionary<string, List<string>> Sections(string record)
        {
            var sections = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            List<List<string>> under = [];

            foreach (var file in fileSystem.EnumerateFiles(kept, recursive: false).Where(file => IsRecord(Path.GetFileName(file), record)).Order(StringComparer.OrdinalIgnoreCase))
            {
                foreach (var line in LinesOf(fileSystem, file))
                {
                    Work.Step();

                    if (line[0] == '^')
                    {
                        under = [.. line[1..].Split('|').Select(Named).Select(root => sections.TryGetValue(root, out var held) ? held : sections[root] = [])];
                    }
                    else
                    {
                        var named = Named(line);
                        under.ForEach(held => held.Add(named));
                    }
                }
            }

            return sections;
        }

        // CL.read.1.tlog; each program the compiler starts writes one of its own, CL.1234.read.1.tlog, till MSBuild puts them together.
        static bool IsRecord(string name, string record)
            => name.EndsWith(Ending, StringComparison.OrdinalIgnoreCase) && record.Split('.') is [var tool, var what] && name.Split('.') is [var by, .., var says, _, _]
                && by.Equals(tool, StringComparison.OrdinalIgnoreCase) && says.Equals(what, StringComparison.OrdinalIgnoreCase);

        string Named(string path) => Plain(path) is var plain && spelt.TryGetValue(plain, out var known) ? known : plain;
    }

    /// <summary>Each source with its object, as MSBuild pairs them.</summary>
    private static IEnumerable<(string Source, string Made)> ItemsIn(IFileSystem fileSystem, string kept)
    {
        var items = Path.Combine(kept, "Cl.items.tlog");

        foreach (var line in Work.Each(fileSystem.IsFileOrUnlooked(items) ? LinesOf(fileSystem, items) : []))
        {
            yield return line.Split(';') is [{ Length: > 0 } source, { Length: > 0 } made] ? (source, made) : throw new IOException($"'{items}' names no source with its object by '{line}'.");
        }
    }

    private static string[] LinesOf(IFileSystem fileSystem, string file)
    {
        using var reader = new StreamReader(fileSystem.OpenRead(file), Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd().Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
    }

    private static string Plain(string path) => path.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase) ? @"\\" + path[8..] : path.StartsWith(@"\\?\", StringComparison.Ordinal) ? path[4..] : path;
}

/// <summary>One project of a build by Visual Studio's own generator, as its file says it.</summary>
/// <param name="Name">Its target.</param>
/// <param name="Directory">Where it stands, whole, from which each of its paths is.</param>
/// <param name="Own">Its commands (<see cref="VisualStudioSteps"/>), but what its link names, which its link's record says.</param>
/// <param name="Makes">What it makes, of each configuration.</param>
/// <param name="Objects">The directory of its objects, of each.</param>
/// <param name="IsProgram">Whether it makes a program.</param>
internal sealed record VisualStudioProject(string Name, string Directory, IReadOnlyList<NinjaEdge> Own, IReadOnlyList<string> Makes, IReadOnlyList<string> Objects, bool IsProgram);
