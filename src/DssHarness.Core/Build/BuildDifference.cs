using System.Text;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;

namespace DssHarness.Core.Build;

/// <summary>
/// What of a build of CMake's that ninja or make makes comes to be otherwise between two configures of it, as its manifests and what each configure wrote say it: each step whose command or inputs are
/// not what they were, or that was none, each file a configure wrote otherwise, each step of the project's own that takes in a changed file, and what is made of any of those, however far on. A step for each edge, file and symbol read.
/// </summary>
/// <remarks>
/// Of a static library a program holds the objects it refers to and no other, so one whose objects changed, came or went counts for a link that takes in one of those: as the
/// symbols of the objects themselves say it (<see cref="ObjectSymbols"/>), each object of any library that gives a name one taken in needs being taken in, whatever other gives it too, and what a library the build does not make needs of them.
/// It counts for every link of it where one is told to take libraries in whole, or names a symbol to take, where an object's symbols, or a library it names, cannot be read, and where an object went, whose symbols nothing holds.
/// </remarks>
internal sealed class BuildDifference
{
    /// <summary>The rules by which ninja runs CMake itself.</summary>
    private static readonly string[] CMakesOwn = ["RERUN_CMAKE", "VERIFY_GLOBS"];

    /// <summary>What a link is told by to take in what nothing it is given refers to, or to refer to another name than is written: GNU's words, how those that go on begin, and how Microsoft's do.</summary>
    private static readonly string[] Takes = ["--whole-archive", "-force_load", "-all_load", "-ObjC", "-u", "-e", "--undefined", "--require-defined", "--entry", "--wrap", "--defsym"];
    private static readonly string[] TakesBy = ["--undefined=", "--require-defined=", "--entry=", "--wrap=", "--defsym=", "-u_"];
    private static readonly string[] TakesAsLink = ["WHOLEARCHIVE", "INCLUDE:", "ENTRY:", "ALTERNATENAME:"];

    /// <summary>What a program's start asks of it, which no object of the build does: a library may hold it, as a test framework's <c>main</c> stands in one.</summary>
    private static readonly HashSet<string> Starts = new(StringComparer.Ordinal)
    {
        "main", "_main", "wmain", "_wmain", "WinMain", "_WinMain@16", "wWinMain", "_wWinMain@16", "DllMain", "_DllMain@12",
    };

    private readonly IFileSystem _files;
    private readonly string _directory;
    private readonly string _tree;
    private readonly PlatformId _system;
    private readonly Func<string, string?> _whole;
    private readonly BuildPlaces _places;
    private readonly NamedLibraries _named;
    private readonly StringComparer _paths;
    private readonly List<NinjaEdge> _edges;
    private readonly List<CompiledSource> _compiles;

    /// <summary>The steps of the project's own.</summary>
    private readonly OwnSteps _own;
    private readonly Dictionary<string, BuildChanged> _made;
    private readonly Queue<string> _left = [];

    /// <summary>By a file that is otherwise, each it is so by; empty for its own making.</summary>
    private readonly Dictionary<string, List<string>> _from;

    /// <summary>By a file, each step that takes it in.</summary>
    private readonly Dictionary<string, List<NinjaEdge>> _takenBy;

    /// <summary>By a file of the tree or of the build a compile read, what that made.</summary>
    private readonly Dictionary<string, List<string>> _readBy;

    /// <summary>By a static library, its step, and those of its objects that are otherwise; null for one that went.</summary>
    private readonly Dictionary<string, NinjaEdge> _archives;
    private readonly Dictionary<string, HashSet<string>> _members;
    private readonly HashSet<string> _lost;

    /// <summary>By a link, each object it takes in; null where any may be.</summary>
    private readonly Dictionary<NinjaEdge, HashSet<string>?> _taken = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<string, ObjectSymbols?> _symbols;
    private readonly Dictionary<string, IReadOnlySet<string>?> _asked;

    private BuildDifference(IFileSystem files, (string Build, string Tree) side, PlatformId system, BuildPlaces places, StringComparer paths, NinjaManifest now, IReadOnlyList<CompiledSource> compiles, IReadOnlyList<CompileRead> steps, NamedLibraries named)
    {
        (_files, _directory, _tree, _places, _paths, _named) = (files, side.Build, side.Tree, places, paths, named);
        _system = system;
        _whole = IncludeSearch.WholeFrom(_directory);
        _edges = [.. now.Edges.Where(edge => !CMakesOwn.Contains(edge.Rule, StringComparer.Ordinal))];
        _made = new(paths);
        _from = new(paths);
        _takenBy = new(paths);
        _readBy = new(paths);
        _archives = new(paths);
        _members = new(paths);
        _lost = new(paths);
        _symbols = new(paths);
        _asked = new(paths);

        foreach (var edge in _edges)
        {
            foreach (var input in Work.Each(edge.Inputs).Select(_whole).OfType<string>())
            {
                Into(_takenBy, input).Add(edge);
            }

            if (IsArchive(edge) && Of(edge) is { } library)
            {
                _archives[library] = edge;
            }
        }

        // What a step of the project's own said it read as it ran, which its inputs need not name.
        _own = new(files, now, side, system, paths);
        var said = steps.Where(step => step.Read is not null).ToLookup(step => SpeltPath.Whole(step.Output, step.Directory) ?? step.Output, step => step.Read!, paths);

        foreach (var edge in said.Count == 0 ? [] : _edges.Where(edge => edge.Rule == Custom))
        {
            foreach (var input in edge.Outputs.Select(_whole).OfType<string>().Distinct(paths).SelectMany(output => said[output]).SelectMany(Work.Each).Select(_whole).OfType<string>())
            {
                Into(_takenBy, input).Add(edge);
                _own.Said(edge, input);
            }
        }

        // A file of the build that a command names is taken in though no input says so.
        var makes = _edges.SelectMany(edge => Work.Each(edge.Outputs)).Select(_whole).OfType<string>().ToHashSet(paths);

        foreach (var (place, edges) in _own.Named.Where(named => makes.Contains(named.Key)))
        {
            Into(_takenBy, place).AddRange(edges);
        }

        // Ninja keeps what such a step read as it keeps what a compile did.
        var own = _edges.Where(edge => edge.Rule == Custom).SelectMany(edge => edge.Outputs).Select(_whole).OfType<string>().ToHashSet(paths);
        _compiles = [.. compiles.Where(compile => compile.Made is null || !own.Contains(compile.Made))];

        foreach (var compile in _compiles.Where(compile => compile.Made is not null))
        {
            foreach (var read in Work.Each(compile.Read).Where(read => SpeltPath.Holds(_tree, read, PathCase.ComparisonOf(paths)) || SpeltPath.Holds(_directory, read, PathCase.ComparisonOf(paths))))
            {
                Into(_readBy, read).Add(compile.Made!);
            }
        }
    }

    /// <summary>What is otherwise in the build of <paramref name="now"/>, built, than in the one configured of <paramref name="before"/>.</summary>
    /// <param name="files">Reads both.</param>
    /// <param name="now">The leg's build directory and its tree, whole.</param>
    /// <param name="before">The build directory of the side before, and where what its configure wrote into its tree is kept, whole.</param>
    /// <param name="places">Takes each side's own places out of a text.</param>
    /// <param name="system">The system ninja runs on.</param>
    /// <param name="compiles">What each compile of the leg's build read.</param>
    /// <param name="compiler">What the build's compilers link by themselves.</param>
    /// <param name="known">Each file of the tree of either side that git knows, from its root: another a compile reads is one a configure may have written.</param>
    /// <param name="asked">Each changed file the build is asked of, from the tree's root, and whether a configure read it: a step of the build that takes one in is run by what it says.</param>
    /// <param name="steps">What each step of the leg's build read, those that compile nothing among them.</param>
    /// <param name="others">Each other changed file, from the tree's root: one counts by the steps of the project's own that take it in.</param>
    /// <param name="programs">Each program of the build that runs what changed and that a step of the project's own takes in, whole.</param>
    internal static BuildChanges Of(
        IFileSystem files,
        (string Build, string Tree) now,
        (string Build, string Wrote) before,
        BuildPlaces places,
        PlatformId system,
        IReadOnlyList<CompiledSource> compiles,
        CompilersLibraries compiler,
        IReadOnlyList<string> known,
        IReadOnlyDictionary<string, bool> asked,
        IReadOnlyList<CompileRead>? steps = null,
        IReadOnlyList<string>? others = null,
        IReadOnlyList<string>? programs = null)
    {
        var (was, made) = (NinjaManifest.Of(files, before.Build, system, now.Build), NinjaManifest.Of(files, now.Build, system));

        if (was.PassedOver.Concat(made.PassedOver).FirstOrDefault() is { File: { } passed } over)
        {
            return BuildChanges.Untold($"'{passed}', which ninja reads, {over.Why}");
        }

        var difference = new BuildDifference(files, now, system, places, PathCase.In(files, now.Build), made, compiles, steps ?? [], new(files, system, now.Build, compiler));
        difference.Compare(was);
        difference.Written(before, known);
        var unasked = new List<string>();

        foreach (var (file, isRead) in asked)
        {
            var takes = difference._takenBy.GetValueOrDefault(SpeltPath.ByName(file, now.Tree), []);

            if (!isRead && takes.Count == 0)
            {
                unasked.Add(file);
            }

            foreach (var edge in takes)
            {
                difference.Make(edge, new(null, $"is made by '{Path.GetFileName(file)}', which changed"));
            }
        }

        return difference.Told(others ?? [], programs ?? []) with
        {
            Before = before.Build,
            Files = [.. asked.Keys],
            Unasked = unasked,
            Said = places.Said,
        };
    }

    /// <summary>What is made otherwise in a build by its own steps that take in a changed file, where none of its files says how it is made: the build after the change alone says that.</summary>
    /// <param name="files">Reads it.</param>
    /// <param name="now">The leg's build directory and its tree, whole.</param>
    /// <param name="paths">How two of its paths compare.</param>
    /// <param name="system">The system ninja runs on.</param>
    /// <param name="made">Its manifest.</param>
    /// <param name="compiles">What each of its compiles read.</param>
    /// <param name="steps">What each of its steps read, those that compile nothing among them.</param>
    /// <param name="compiler">What its compilers link by themselves.</param>
    /// <param name="changed">Each changed file, from the tree's root.</param>
    /// <param name="programs">Each program of the build that runs what changed and that a step of the project's own takes in, whole.</param>
    internal static BuildChanges OfItsOwnSteps(
        IFileSystem files,
        (string Build, string Tree) now,
        StringComparer paths,
        PlatformId system,
        NinjaManifest made,
        IReadOnlyList<CompiledSource> compiles,
        IReadOnlyList<CompileRead> steps,
        CompilersLibraries compiler,
        IReadOnlyList<string> changed,
        IReadOnlyList<string> programs)
        => new BuildDifference(files, now, system, new(files, PathCase.ComparisonOf(paths)), paths, made, compiles, steps, new(files, system, now.Build, compiler)).Told(changed, programs);

    /// <summary>What all that is otherwise comes to, each step of the project's own that takes in one of <paramref name="others"/>, or runs one of <paramref name="programs"/>, among it.</summary>
    private BuildChanges Told(IReadOnlyList<string> others, IReadOnlyList<string> programs)
    {
        var code = _compiles.SelectMany(compile => Work.Each(compile.Read).Append(compile.Source)).ToHashSet(_paths);
        var taken = new List<string>();
        var hidden = new List<(string, string, string?)>();
        var built = new Lazy<HashSet<string>>(Built);
        var generatedBy = new Lazy<ILookup<string, string>>(() => _readBy.Keys.Select(read => (Read: read, In: AutogenOf(read))).Where(read => read.In is not null).ToLookup(read => read.In!, read => read.Read, _paths));

        foreach (var name in others)
        {
            var file = SpeltPath.ByName(name, _tree);
            var isTaken = false;

            foreach (var edge in _own.Taking(name))
            {
                Work.Step();
                var outputs = edge.Outputs.Select(_whole).OfType<string>().ToList();
                var generated = outputs.Select(AutogenOf).FirstOrDefault(directory => directory is not null);

                // Qt's own step takes in every header of its target, whose change the graph tells.
                if (generated is not null && code.Contains(file))
                {
                    continue;
                }

                if (outputs.Exists(_files.IsFileOrUnlooked))
                {
                    isTaken = true;
                    Make(edge, new(file, $"is made of {name}"));
                }
                else if (outputs.Exists(built.Value.Contains))
                {
                    isTaken = true;
                    hidden.Add((name, Named(outputs[0]), null));
                }

                // It writes more than it names, each below a directory of its own.
                foreach (var read in generated is null ? [] : generatedBy.Value[generated])
                {
                    Add(read, new(file, $"is made of {name}"));
                }
            }

            // Nor does a command say what it reads of a directory it names.
            if (!isTaken && !code.Contains(file) && _own.Holding(name) is { } holding
                && holding.Edges.FirstOrDefault(edge => edge.Outputs.Select(_whole).OfType<string>().Any(built.Value.Contains)) is { } reads)
            {
                isTaken = true;
                hidden.Add((name, Named(_whole(reads.Outputs[0])!), holding.Directory));
            }

            if (isTaken)
            {
                taken.Add(name);
            }
        }

        // What a program the change reaches makes, as the build runs it.
        var generators = new List<string>();

        foreach (var program in programs)
        {
            var makes = false;

            foreach (var edge in _own.TakingOfTheBuild(program))
            {
                Work.Step();
                var outputs = edge.Outputs.Select(_whole).OfType<string>().ToList();

                if (outputs.Exists(_files.IsFileOrUnlooked))
                {
                    makes = true;
                    Make(edge, new(program, $"is made by {Named(program)}"));
                }
                else if (outputs.Exists(built.Value.Contains))
                {
                    makes = true;
                    hidden.Add((program, Named(outputs[0]), null));
                }
            }

            // One that only a target a person asks for runs makes nothing the build holds.
            if (makes)
            {
                generators.Add(program);
            }
        }

        // One that does not say what it read may have read any of those.
        foreach (var compile in _compiles.Where(compile => compile is { Told: false, Made: not null } && _made.Count > 0))
        {
            Work.Step();
            Add(compile.Made!, new(null, "does not say which of the build's files it is compiled from"));
        }

        Follow();

        return new(null)
        {
            Taken = taken,
            Programs = generators,
            Hidden = hidden,
            Made = _made,
            From = _from,
            Unread = [.. Unread()],
        };
    }

    /// <summary>The directory Qt's step of a target writes in, where <paramref name="output"/> is in one.</summary>
    private static string? AutogenOf(string output)
    {
        for (var at = output; Path.GetDirectoryName(at) is { Length: > 0 } above; at = above)
        {
            if (above.EndsWith("_autogen", StringComparison.Ordinal))
            {
                return above;
            }
        }

        return null;
    }

    /// <summary>Each file a build of all it holds comes to.</summary>
    private HashSet<string> Built()
    {
        var makes = new Dictionary<string, NinjaEdge>(_paths);

        foreach (var edge in _edges)
        {
            foreach (var output in edge.Outputs.Select(_whole).OfType<string>())
            {
                _ = makes.TryAdd(output, edge);
            }
        }

        var built = new HashSet<string>(_paths);
        var left = new Queue<string>(_whole("all") is { } all ? [all] : []);

        while (left.TryDequeue(out var file))
        {
            if (built.Add(file) && makes.TryGetValue(file, out var edge))
            {
                foreach (var input in Work.Each(edge.Inputs).Select(_whole).OfType<string>())
                {
                    left.Enqueue(input);
                }
            }
        }

        return built;
    }

    /// <summary>Each step that is not what it was.</summary>
    private void Compare(NinjaManifest was)
    {
        var before = new Dictionary<string, NinjaEdge>(StringComparer.Ordinal);

        foreach (var edge in was.Edges.Where(edge => edge.Outputs.Count > 0))
        {
            Work.Step();
            _ = before.TryAdd(_places.Said(edge.Outputs[0]), edge);
        }

        foreach (var edge in _edges.Where(edge => edge is { Rule: not NinjaManifest.PhonyRule, Outputs.Count: > 0 }))
        {
            Work.Step();

            var then = before.GetValueOrDefault(_places.Said(edge.Outputs[0]));

            if (then is not null && _places.Said(then.Command) == _places.Said(edge.Command) && then.Inputs.Select(_places.Said).SequenceEqual(edge.Inputs.Select(_places.Said), StringComparer.Ordinal))
            {
                continue;
            }

            if (then is null || !IsArchive(edge) || !IsArchive(then) || Of(edge) is not { } library || Apart(then) != Apart(edge))
            {
                Make(edge, new(null, then is null ? "is new to the build" : CMakeNinjaRule.Compiles(edge) ? "is compiled by another command than before" : "is made by another command than before, or of other files"));
                continue;
            }

            // A library's objects: each that came, and whether one went.
            var held = then.Inputs.Select(_places.Said).ToHashSet(StringComparer.Ordinal);

            foreach (var input in Work.Each(edge.Inputs).Where(input => !held.Remove(_places.Said(input))).Select(_whole).OfType<string>())
            {
                Join(library, input);
            }

            if (held.Count > 0)
            {
                _ = _lost.Add(library);
                Into(_from, library).Add(string.Empty);
                Pend(library, null);
            }
        }
    }

    /// <summary>What a command says with the files it is given taken out.</summary>
    private string Apart(NinjaEdge edge)
    {
        var given = edge.Inputs.Select(_places.Said).ToHashSet(StringComparer.Ordinal);
        return string.Join(' ', _places.Said(edge.Command).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Where(word => !given.Contains(word.Trim('"', '\''))));
    }

    /// <summary>Each file the configure before wrote, in its build directory or its tree, that the one since wrote otherwise or not at all, and each a compile read that no step makes, git does not know and that one did not write.</summary>
    private void Written((string Build, string Wrote) before, IReadOnlyList<string> known)
    {
        var wrote = new HashSet<string>(_paths);

        foreach (var (file, below) in In(before.Build))
        {
            if ((!CMakeBuilds.IsTheToolsOwn(below) || Path.GetFileName(below).StartsWith("cmake_pch", StringComparison.Ordinal)) && !below.Split('/').Contains(".git"))
            {
                Hold(file, SpeltPath.ByName(below, _directory));
            }
        }

        foreach (var (file, below) in _files.IsDirectoryOrUnlooked(before.Wrote) ? In(before.Wrote) : [])
        {
            Hold(file, SpeltPath.ByName(below, _tree));
        }

        var makes = _edges.SelectMany(edge => Work.Each(edge.Outputs)).Select(_whole).OfType<string>().Concat(Work.Each(known).Select(file => SpeltPath.ByName(file, _tree))).ToHashSet(_paths);

        foreach (var read in _readBy.Keys.Where(read => !wrote.Contains(read) && !makes.Contains(read) && !read.EndsWith(".pch", StringComparison.OrdinalIgnoreCase)).ToList())
        {
            Add(read, new(null, "is new to what CMake's configure writes"));
        }

        void Hold(string was, string now)
        {
            _ = wrote.Add(now);

            if (!_files.IsFileOrUnlooked(now) || TextOf(was) != TextOf(now))
            {
                Add(now, new(null, "is written otherwise by CMake's configure"));
            }
        }
    }

    private IEnumerable<(string File, string Below)> In(string directory)
        => Work.Each(_files.EnumerateFiles(directory, recursive: true)).Select(file => (file, PathContainment.Forward(SpeltPath.Relative(directory, file, StringComparison.Ordinal))));

    /// <summary>What the file holds, each side's own places taken out of a text; a digest of what is no text.</summary>
    private string TextOf(string file)
    {
        using var stream = _files.OpenRead(file);
        using var held = new MemoryStream();
        stream.CopyTo(held);
        var bytes = held.GetBuffer().AsSpan(0, (int)held.Length);
        return bytes.Contains((byte)0) ? FileContentHash.Of(bytes) : _places.Said(Encoding.UTF8.GetString(bytes));
    }

    /// <summary>Goes on from each file that is otherwise to what is made of it.</summary>
    private void Follow()
    {
        while (_left.TryDequeue(out var file))
        {
            Work.Step();
            var said = new BuildChanged(file, $"is made of {Named(file)}");

            foreach (var made in _readBy.GetValueOrDefault(file, []))
            {
                Add(made, new(file, $"includes {Named(file)}"));
            }

            foreach (var edge in _takenBy.GetValueOrDefault(file, []))
            {
                if (IsArchive(edge) && Of(edge) is { } library)
                {
                    Join(library, file);
                }
                else
                {
                    Make(edge, said);
                }
            }
        }
    }

    private void Make(NinjaEdge edge, BuildChanged by)
    {
        foreach (var output in edge.Outputs.Select(_whole).OfType<string>())
        {
            Add(output, by);
        }

        // Every link of a library made by another command.
        if (IsArchive(edge) && Of(edge) is { } library)
        {
            _ = _lost.Add(library);
            Pend(library, null);
        }
    }

    private void Add(string file, BuildChanged by)
    {
        Into(_from, file).Add(by.From ?? string.Empty);

        // A library's links are weighed by its objects (Pend), and not by the library.
        if (_made.TryAdd(file, by) && !_archives.ContainsKey(file))
        {
            _left.Enqueue(file);
        }
    }

    private void Join(string library, string member)
    {
        if (_members.TryGetValue(library, out var members) ? members.Add(member) : _members.TryAdd(library, new(_paths) { member }))
        {
            _ = _made.TryAdd(library, new(member, $"holds {Named(member)}"));
            Into(_from, library).Add(member);
            Pend(library, member);
        }
    }

    /// <summary>Makes each step that takes the library in and comes to <paramref name="member"/>, which is otherwise in it, or to any of it where that is null.</summary>
    private void Pend(string library, string? member)
    {
        foreach (var edge in _takenBy.GetValueOrDefault(library, []))
        {
            if (member is null || !CMakeNinjaRule.Links(edge) || _lost.Contains(library) || TakenBy(edge) is not { } taken)
            {
                Make(edge, new(library, $"links {Named(library)}, whose objects changed"));
            }
            else if (taken.Contains(member))
            {
                Make(edge, new(member, $"refers to what {Named(member)} of {Named(library)} defines"));
            }
        }
    }

    /// <summary>Each object the link <paramref name="edge"/> takes in of its libraries, or more: its own, and each that gives a name one of those needs; null where any may be.</summary>
    private HashSet<string>? TakenBy(NinjaEdge edge)
    {
        if (!_taken.TryGetValue(edge, out var taken))
        {
            _taken[edge] = taken = TakenOf(edge);
        }

        return taken;
    }

    private HashSet<string>? TakenOf(NinjaEdge edge)
    {
        if (NamedLibraries.WordsOf(edge.Command, _system).Any(TakesMore))
        {
            return null;
        }

        var taken = new HashSet<string>(_paths);
        var needs = new HashSet<string>(StringComparer.Ordinal);
        var left = new Queue<string>();
        var own = new HashSet<string>(StringComparer.Ordinal);
        var gives = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var inputs = edge.Inputs.Select(_whole).OfType<string>().Distinct(_paths).ToList();

        foreach (var input in inputs.Where(IsObject))
        {
            if (SymbolsOf(input) is not { } symbols)
            {
                return null;
            }

            _ = taken.Add(input);
            own.UnionWith(symbols.Defines);
            left.Enqueue(input);
        }

        foreach (var member in inputs.Where(_archives.ContainsKey).SelectMany(library => _archives[library].Inputs.Select(_whole).OfType<string>().Where(IsObject)).Distinct(_paths))
        {
            if (SymbolsOf(member) is not { } symbols)
            {
                return null;
            }

            foreach (var name in Work.Each(symbols.Defines.Concat(symbols.Weak)))
            {
                Into(gives, name).Add(member);
            }
        }

        // A library this build does not make as an archive may refer to what one of its own defines.
        if (_named.Of(edge.Command) is not { } named)
        {
            return null;
        }

        foreach (var (library, isOwn) in inputs.Select(input => (File: input, Own: false)).Concat(named).Where(one => IsLibrary(one.File) && !_archives.ContainsKey(one.File)))
        {
            if (NeedsOf(library) is { } asked)
            {
                Take(asked);
            }
            else if (!isOwn)
            {
                return null;
            }
        }

        Take(Starts);

        while (left.TryDequeue(out var held))
        {
            Take(SymbolsOf(held)!.Needs);
        }

        return taken;

        void Take(IReadOnlySet<string> names)
        {
            foreach (var member in Work.Each(names).Where(name => !own.Contains(name) && needs.Add(name)).SelectMany(name => gives.GetValueOrDefault(name, [])))
            {
                if (taken.Add(member))
                {
                    left.Enqueue(member);
                }
            }
        }
    }

    private static bool TakesMore(string word)
        => Takes.Contains(word, StringComparer.Ordinal) || TakesBy.Any(begins => word.StartsWith(begins, StringComparison.Ordinal))
            || (word.Length > 1 && word[0] is '/' or '-' && TakesAsLink.Any(begins => word[1..].StartsWith(begins, StringComparison.OrdinalIgnoreCase)));

    private IReadOnlySet<string>? NeedsOf(string library) => _asked.TryGetValue(library, out var known) ? known : _asked[library] = ObjectSymbols.NeedsOfLibrary(_files, library);

    private ObjectSymbols? SymbolsOf(string file) => _symbols.TryGetValue(file, out var known) ? known : _symbols[file] = ObjectSymbols.Read(_files, file);

    /// <summary>What is otherwise and no step takes in, nor compile reads: a program, a library loaded as a program runs, what a command of the project's own makes or its configure writes.</summary>
    private IEnumerable<string> Unread()
    {
        // A step that links makes more than what it is told to: a library to link by, what a debugger reads.
        var said = new HashSet<string>(_paths);
        var left = new HashSet<string>(_paths);

        foreach (var edge in _edges.Where(edge => edge.Rule is not (NinjaManifest.PhonyRule or Custom)))
        {
            Work.Step();
            var makes = Work.Each(edge.Outputs).Select(_whole).OfType<string>().ToList();

            if (CMakeNinjaRule.Links(edge) && !IsArchive(edge) && makes.Count > 0 && !makes.Exists(IsTaken))
            {
                _ = said.Add(makes[0]);
            }

            left.UnionWith(makes);
        }

        return Work.Each(_made.Keys).Where(file => said.Contains(file) || (!left.Contains(file) && !_readBy.ContainsKey(file) && _files.IsFileOrUnlooked(file) && !IsTaken(file)
            && (!SpeltPath.Holds(_directory, file, PathCase.ComparisonOf(_paths)) || !CMakeBuilds.IsTheToolsOwn(PathContainment.Forward(SpeltPath.Relative(_directory, file, PathCase.ComparisonOf(_paths)))))));

        // Not where a target the project names waits on it, whose step makes no file; and a library's own links to it are taken in or not for it.
        bool IsTaken(string file) => _takenBy.GetValueOrDefault(file, []).Exists(edge => edge.Rule switch
        {
            NinjaManifest.PhonyRule => false,
            Custom => edge.Outputs.Select(_whole).OfType<string>().Any(_files.IsFileOrUnlooked),
            var rule when rule.StartsWith(Symlinks, StringComparison.Ordinal) => edge.Outputs.Select(_whole).OfType<string>().Any(link => !_paths.Equals(link, file) && IsTaken(link)),
            _ => true,
        });
    }

    private const string Custom = OwnSteps.Rule;

    /// <summary>What the rules begin with that make a program's or a library's names of other versions.</summary>
    private const string Symlinks = "CMAKE_SYMLINK_";

    private static bool IsArchive(NinjaEdge edge) => CMakeNinjaRule.MakesAStaticLibrary(edge);

    /// <summary>A static library, or a shared one a program's own names may be given to: Mach-O's and Windows' are bound as they are linked.</summary>
    private static bool IsLibrary(string file) => Path.GetExtension(file).ToLowerInvariant() is ".a" or ".lib" || Path.GetFileName(file) is var name && (name.EndsWith(".so", StringComparison.Ordinal) || name.Contains(".so.", StringComparison.Ordinal));

    private static bool IsObject(string file) => Path.GetExtension(file).ToLowerInvariant() is ".o" or ".obj";

    /// <summary>The library <paramref name="edge"/> makes, whole.</summary>
    private string? Of(NinjaEdge edge) => edge.Outputs.Count > 0 ? _whole(edge.Outputs[0]) : null;

    private string Named(string file) => PathContainment.Forward(SpeltPath.Relative(_directory, file, PathCase.ComparisonOf(_paths)));

    private static List<T> Into<T>(Dictionary<string, List<T>> of, string key)
    {
        if (!of.TryGetValue(key, out var held))
        {
            of[key] = held = [];
        }

        return held;
    }
}

/// <summary>Takes the places of a build and of its side before out of a text, so that what each says alike reads alike: whichever way its separators lean, and however many stand together.</summary>
internal sealed class BuildPlaces
{
    private readonly List<(string Place, string Said)> _places = [];
    private readonly StringComparison _comparison;

    /// <summary>The places of <paramref name="directories"/>, each with what stands for it, and wherever its links lead.</summary>
    internal BuildPlaces(IFileSystem files, StringComparison comparison, params IEnumerable<(string Directory, string Said)> directories)
    {
        _comparison = comparison;
        var real = new RealPaths(files);

        foreach (var (directory, said) in directories)
        {
            foreach (var place in new[] { directory, real.Of(directory) }.Select(Leaned).Distinct(StringComparer.Ordinal))
            {
                _places.Add((place, said));

                // As a shell's words write a space.
                if (place.Contains(' ', StringComparison.Ordinal))
                {
                    _places.Add((place.Replace(" ", "/ ", StringComparison.Ordinal), said));
                }
            }
        }

        // The longest first, for one holds another.
        _places.Sort((one, other) => other.Place.Length.CompareTo(one.Place.Length));
    }

    /// <summary><paramref name="text"/> with what stands for each place in its stead.</summary>
    internal string Said(string text)
    {
        text = Leaned(text);

        foreach (var (place, said) in _places)
        {
            Work.Step();
            text = text.Replace(place, said, _comparison);
        }

        return text;
    }

    private static string Leaned(string text)
    {
        var leaned = new StringBuilder(text.Length);

        foreach (var letter in text)
        {
            var one = letter == '\\' ? '/' : letter;

            if (one != '/' || leaned.Length == 0 || leaned[^1] != '/')
            {
                _ = leaned.Append(one);
            }
        }

        return leaned.ToString();
    }
}
