using System.Globalization;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// What the units clang read of a tree say of its files together: a file is what every unit that reads it says of it, each a share
/// kept by its content (<see cref="ClangShare"/>) - so what is read for a file is its own shares, however many units read
/// it - with what a share leaves open told by the units' records: the body another unit holds of what the file names, and what
/// gives the cases of a suite of its tests.
/// </summary>
internal sealed class ClangBinding
{
    private readonly ClangRecords _records;
    private readonly IReadOnlyDictionary<string, ClangUnitRecord> _units;
    private readonly string? _untold;
    private readonly ClangPrograms _programs;

    /// <summary>Each unit that says something of a file, with where that is kept.</summary>
    private readonly Dictionary<string, List<(string Unit, ClangKeptShare Share)>> _reading = new(StringComparer.Ordinal);

    /// <summary>Each unit left out that read a file, or compiles it.</summary>
    private readonly Dictionary<string, List<ClangUnitRecord>> _refused = new(StringComparer.Ordinal);

    /// <summary>The first lack of a unit that said none of what it reads: what a file no unit reads may be left out by.</summary>
    private readonly ClangUnitRecord? _unlisted;

    private readonly Lazy<ILookup<string, (ClangDefines Defines, IReadOnlySet<string> Targets)>> _bodies;
    private readonly Lazy<ILookup<string, (ClangDefines Defines, IReadOnlySet<string> Targets)>> _shared;
    private readonly Lazy<ILookup<string, (string Node, IReadOnlySet<string> Targets)>> _giving;

    /// <summary>What <paramref name="units"/> say.</summary>
    /// <param name="records">Where they are kept.</param>
    /// <param name="units">What each came to, by its key.</param>
    /// <param name="untold">What a build that does not say how it compiles its files says of that; null where each does.</param>
    /// <param name="programs">What each program of the tree's builds is made of.</param>
    internal ClangBinding(ClangRecords records, IReadOnlyDictionary<string, ClangUnitRecord> units, string? untold, ClangPrograms programs)
    {
        (_records, _units, _untold, _programs) = (records, units, untold, programs);

        foreach (var (key, unit) in units.OrderBy(unit => unit.Key, StringComparer.Ordinal))
        {
            Work.Step();

            foreach (var share in unit.Shares)
            {
                Of(_reading, share.Path).Add((key, share));
            }

            if (unit.Problem is null)
            {
                continue;
            }

            foreach (var path in unit.Files)
            {
                Of(_refused, path).Add(unit);
            }

            if (_unlisted is null && unit is { Read.Count: 0, Outside.Length: 0 })
            {
                _unlisted = unit;
            }
        }

        _bodies = new(() => Work.Each(_units.Values).SelectMany(unit => unit.Defines.Select(defines => (Defines: defines, unit.Targets))).ToLookup(body => body.Defines.Symbol, StringComparer.Ordinal));
        _shared = new(() => Shared().ToLookup(body => body.Defines.Symbol, StringComparer.Ordinal));
        _giving = new(() => Work.Each(_units.Values).SelectMany(unit => unit.Gives.Select(gives => (gives.Suite, Giving: (gives.Node, unit.Targets)))).ToLookup(one => one.Suite, one => one.Giving, StringComparer.Ordinal));
    }

    /// <summary>What a file no unit reads is said to be bound to nothing by: what moves it moves each such file.</summary>
    internal string Elsewhere => string.Join('\0', _untold ?? string.Empty, _units.Count == 0 ? "none" : string.Empty, _unlisted?.Problem ?? string.Empty);

    /// <summary>The units whose share of a file did not read as the file was bound: each is asked again, and the file bound then.</summary>
    internal HashSet<string> Unread { get; } = new(StringComparer.Ordinal);

    /// <summary>
    /// The files whose binding may be another than <paramref name="before"/> gave: those a unit that moved says otherwise of, reads
    /// no more or reads now, and, of what crosses units - a body that came, went or is another node, what gives a suite its cases -,
    /// each file that leaves it open. Told by the records of the units alone, the lists of open symbols read only where a body moved.
    /// </summary>
    internal IReadOnlySet<string> Moved(ClangBinding before)
    {
        var moved = new HashSet<string>(StringComparer.Ordinal);
        var bodies = new HashSet<string>(StringComparer.Ordinal);
        var suites = new HashSet<string>(StringComparer.Ordinal);
        var shared = new HashSet<string>(StringComparer.Ordinal);
        var programs = false;

        foreach (var key in _units.Keys.Concat(before._units.Keys).Distinct(StringComparer.Ordinal))
        {
            var (now, then) = (_units.GetValueOrDefault(key), before._units.GetValueOrDefault(key));

            if (ReferenceEquals(now, then))
            {
                continue;
            }

            Work.Step();
            var alike = now is not null && then is not null && now.Targets.SetEquals(then.Targets);
            moved.UnionWith(Differing(Said(now), Said(then), alike).Select(said => said.Path));
            bodies.UnionWith(Differing(now?.Defines ?? [], then?.Defines ?? [], alike).Select(defines => defines.Symbol));
            shared.UnionWith(Differing(Bodies(now), Bodies(then), alike));
            suites.UnionWith(Differing(now?.Gives ?? [], then?.Gives ?? [], alike).Select(gives => gives.Suite));
            programs |= !alike || now!.Problem is null != then!.Problem is null || Differing(now.Tests, then.Tests, alike).Any() || Differing(now.Around, then.Around, alike).Any();
        }

        // Which tests a program holds may be others: what runs around them is of those.
        if (programs)
        {
            moved.UnionWith(Around);
        }

        foreach (var one in shared)
        {
            // One that does not read, as one taken out since, may be of any.
            if (_records.BodiesOf(one) is { } held)
            {
                bodies.UnionWith(held.Select(body => body.Symbol));
            }
            else
            {
                moved.UnionWith(_reading.Where(file => file.Value.Any(reading => reading.Share.Opens.Length > 0)).Select(file => file.Key));
            }
        }

        // Where one node is the body before and after, whatever file holds it, what names it is linked alike.
        bodies.RemoveWhere(symbol => NodesOf(symbol) is [var now] && before.NodesOf(symbol) is [var then] && now == then);

        if (bodies.Count > 0)
        {
            foreach (var opens in _reading.SelectMany(file => file.Value.Select(reading => (file.Key, reading.Share.Opens))).Where(file => file.Opens.Length > 0).GroupBy(file => file.Opens, file => file.Key, StringComparer.Ordinal))
            {
                // One that does not read may name any of them.
                if (_records.OpensOf(opens.Key) is not { } open || open.Any(bodies.Contains))
                {
                    moved.UnionWith(opens);
                }
            }
        }

        if (suites.Count > 0)
        {
            moved.UnionWith(_units.Values.SelectMany(unit => unit.Suites).Where(suite => suites.Contains(suite.Suite)).Select(suite => suite.Path));
        }

        return moved;

        static IEnumerable<(string Path, string Said)> Said(ClangUnitRecord? unit)
            => unit is null ? []
                : unit.Shares.Select(share => (share.Path, share.Share)).Concat(unit.Takes.Where(_ => unit.Main.Length > 0).Select(taken => (unit.Main, $"takes\0{taken.Named.Name}\0{taken.Named.Line}\0{taken.Path}"))).Concat(unit.Problem is null ? [] : unit.Files.Select(path => (path, $"{unit.Failure}\0{unit.Problem}\0{unit.Main == path}")));

        static IEnumerable<string> Bodies(ClangUnitRecord? unit) => unit?.Shares.Select(share => share.Bodies).Where(share => share.Length > 0) ?? [];

        static IEnumerable<T> Differing<T>(IEnumerable<T> now, IEnumerable<T> then, bool alike)
        {
            var differing = now.ToHashSet();

            if (alike)
            {
                differing.SymmetricExceptWith(then);
            }
            else
            {
                differing.UnionWith(then);
            }

            return differing;
        }
    }

    /// <summary>Each body a file holds for the units that read it otherwise, read once however many units read it so, with all those are built for.</summary>
    private IEnumerable<(ClangDefines Defines, IReadOnlySet<string> Targets)> Shared()
    {
        foreach (var kept in _reading.SelectMany(file => file.Value.Where(reading => reading.Share.Bodies.Length > 0).Select(reading => (Path: file.Key, reading.Unit, reading.Share.Bodies))).GroupBy(one => (one.Bodies, one.Path)))
        {
            Work.Step();

            if (_records.BodiesOf(kept.Key.Bodies) is not { } bodies)
            {
                Unread.UnionWith(kept.Select(one => one.Unit));
                continue;
            }

            var targets = kept.SelectMany(one => _units[one.Unit].Targets).ToHashSet(StringComparer.Ordinal);

            foreach (var (symbol, node) in bodies)
            {
                yield return (new(symbol, node, kept.Key.Path), targets);
            }
        }
    }

    /// <summary>The names the code of a file writes, by its path, with its extract (<see cref="CFamilyReading.Names"/>); asked of one nothing binds alone.</summary>
    internal required Func<string, FileExtract, IReadOnlyList<ExtractReference>> Names { private get; init; }

    /// <summary>The files that hold what runs around every test of a program.</summary>
    internal IEnumerable<string> Around => _units.Values.SelectMany(unit => unit.Around).Distinct(StringComparer.Ordinal);

    /// <summary>
    /// Whether <paramref name="node"/> runs around every test of the program its file is built into, and of no other: GoogleTest's environment, Boost's global fixture, and a <c>main</c> that runs a
    /// framework's tests. What runs as any program starts, one a test may start among them, is none.
    /// </summary>
    internal static bool IsAround(ExtractNode node) => node.WithProject && (node.Entry || node.SubKind is CFamilyReading.GlobalFixtureKind or "method");

    /// <summary>What of the file of <paramref name="extract"/> runs around the tests of the programs the units <paramref name="reading"/> it are built into, and the files that hold those; null where nothing does, or nothing says around which.</summary>
    private ExtractPrograms? ProgramsOf(FileExtract extract, IEnumerable<string> reading, bool isRefused)
    {
        if (extract.Nodes.Where(IsAround).Select(node => node.Id.Whole()).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList() is not { Count: > 0 } around || isRefused || _untold is not null)
        {
            return null;
        }

        var files = new SortedSet<string>(StringComparer.Ordinal);

        foreach (var unit in _programs.With(reading) ?? (IEnumerable<string?>)[null])
        {
            Work.Step();

            // One that was not read may take in a test no other does; one that is not there has none.
            if (unit is null || (_units.TryGetValue(unit, out var record) && record.Problem is not null))
            {
                return null;
            }

            files.UnionWith(record?.Tests ?? []);
        }

        return new([.. around], [.. files]);
    }

    private List<string> NodesOf(string symbol) => [.. _bodies.Value[symbol].Concat(_shared.Value[symbol]).Select(body => body.Defines.Node).Distinct(StringComparer.Ordinal)];

    /// <summary>The file at <paramref name="path"/> bound: <paramref name="extract"/>, its reader's own, with what clang bound in place of every name it refers by.</summary>
    internal FileExtract Of(string path, FileExtract extract)
    {
        var reading = _reading.GetValueOrDefault(path) ?? [];
        var refused = _refused.GetValueOrDefault(path) ?? [];

        // What its own compile lacks here, the project does; and a file none is known to read may be one such a unit reads.
        if (refused.Where(unit => unit.Failure != ClangFailure.Own && (unit.Main == path || reading.Count == 0)).Select(unit => unit.Problem!).Order(StringComparer.Ordinal).FirstOrDefault() is { } lacking)
        {
            return extract.UnboundBy(new ExtractLack("cpp", lacking));
        }

        var whys = refused.Select(unit => unit.Problem!).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();

        // A build that does not say what it compiles may compile this one too, and bind of it what no other does.
        var unsaid = whys.Concat(_untold is null ? [] : [_untold]);

        if (reading.Count == 0)
        {
            return whys.Count > 0 ? Written(extract).UnboundBy(whys[0], toolFailed: true)
                : _units.Count == 0 || _untold is not null ? extract.UnboundBy(new ExtractLack("cpp", _untold ?? ClangResolver.NoBuild))
                : _unlisted is { } unlisted ? extract.UnboundBy(new ExtractLack("cpp", unlisted.Problem!))
                : Written(extract).UnboundBy(ClangResolver.NotCompiled);
        }

        // Nothing binds it, so it is told by the names it writes: those its reader found and those of its code, beside the reader's own, which the file is bound by where a build compiles it later.
        FileExtract Written(FileExtract extract)
        {
            var own = Work.Each(extract.References).Where(reference => reference.Probe).ToList();
            return extract with { References = [.. own, .. own.Select(reference => reference with { Probe = false }), .. Names(path, extract)] };
        }

        var references = new Dictionary<(string From, string Kind, string Name, int Line, bool Told), Bound>();
        var edges = new SortedSet<(string From, string To, int Line, string Kind)>();
        var marks = new SortedSet<(int Line, string Why, string Kind, string Name)>(unsaid.Select(why => (1, why, CodeGraphResolverMarks.PartlyBound, string.Empty)));

        foreach (var kept in reading.GroupBy(one => one.Share.Share, StringComparer.Ordinal))
        {
            if (_records.ShareOf(kept.Key) is not { } share)
            {
                Unread.UnionWith(kept.Select(one => one.Unit));
                continue;
            }

            // Of what the units are built for, each once: what is open in it is told by that.
            foreach (var targets in share.IsOfAnyProgram ? [(IReadOnlySet<string>)new HashSet<string>()] : kept.Select(one => _units[one.Unit].Targets).DistinctBy(targets => string.Join('\n', targets.Order(StringComparer.Ordinal)), StringComparer.Ordinal))
            {
                Take(share, targets, references, edges, marks);
            }
        }

        // Of what a framework's macro says, how its reader says it.
        foreach (var reference in extract.References.Where(reference => reference.Probe))
        {
            Work.Step();

            if (references.TryGetValue((reference.From.Whole(), reference.Kind, reference.Name, reference.Line, true), out var told))
            {
                told.Qualifier = reference.Qualifier;
            }
        }

        return extract with
        {
            Bound = true,
            Lack = null,
            Imports = [.. extract.Imports, .. ModulesOf(path, reading.Select(one => _units[one.Unit]))],
            References = [.. references.OrderBy(one => one.Key.Line).ThenBy(one => one.Key.Kind, StringComparer.Ordinal).ThenBy(one => one.Key.Name, StringComparer.Ordinal).ThenBy(one => one.Key.From, StringComparer.Ordinal).ThenBy(one => one.Key.Told)
                .SelectMany(one => (IEnumerable<ExtractReference>)[new ExtractReference(QualifiedName.Of(one.Key.From), one.Key.Kind, one.Key.Name, one.Key.Line)
                {
                    Targets = [.. one.Value.Sure.Union(one.Value.Perhaps, StringComparer.Ordinal).Order(StringComparer.Ordinal)],
                    Perhaps = one.Value.Perhaps.Except(one.Value.Sure, StringComparer.Ordinal).ToList() is { Count: > 0 } perhaps ? perhaps : null,
                    Constructor = one.Value.Constructor.Count > 0 ? [.. one.Value.Constructor] : null,
                    Qualifier = one.Value.Qualifier,
                    Probe = one.Key.Told,
                }, .. ConstructorsOf(one.Key, one.Value)])],
            Programs = ProgramsOf(extract, reading.Select(one => one.Unit).Distinct(StringComparer.Ordinal), refused.Count > 0),
            Edges = edges.Count > 0 ? [.. edges.Select(edge => new ExtractEdge(edge.From, edge.To, edge.Kind, edge.Line))] : null,
            Dynamic = [.. marks.Select(mark => new ExtractDynamic(mark.Line, mark.Why, mark.Kind) { Unbound = mark.Name.Length > 0 ? mark.Name : null }), .. extract.Dynamic.Where(mark => !CodeGraphResolverMarks.IsOne(mark.Kind) && mark.Kind != ClangMarks.Dependent)],
        };
    }

    /// <summary>Takes what <paramref name="share"/> says, what it leaves open told for units built for <paramref name="targets"/>.</summary>
    private void Take(
        ClangShare share,
        IReadOnlySet<string> targets,
        Dictionary<(string From, string Kind, string Name, int Line, bool Told), Bound> references,
        SortedSet<(string From, string To, int Line, string Kind)> edges,
        SortedSet<(int Line, string Why, string Kind, string Name)> marks)
    {
        foreach (var said in share.References)
        {
            Work.Step();
            var key = (said.From, said.Kind, said.Name, said.Line, said.Told);

            if (!references.TryGetValue(key, out var bound))
            {
                references[key] = bound = new();
            }

            bound.Sure.UnionWith(said.Targets.Except(said.Perhaps, StringComparer.Ordinal));
            bound.Perhaps.UnionWith(said.Perhaps);
            bound.Constructor.UnionWith(said.Constructor ?? []);

            foreach (var open in said.Open)
            {
                var (sure, perhaps) = BodyOf(open.Symbol, targets) is { Sure.Count: 0, Perhaps.Count: 0 } ? (open.Nodes, []) : BodyOf(open.Symbol, targets);

                if (open.Constructor)
                {
                    bound.Constructor.UnionWith(sure);
                    bound.Constructor.UnionWith(perhaps);
                }
                else
                {
                    bound.Sure.UnionWith(sure);
                    bound.Perhaps.UnionWith(perhaps);
                }
            }

            foreach (var suite in said.Suites)
            {
                bound.Sure.UnionWith(_giving.Value[suite].Where(giving => giving.Targets.Overlaps(targets)).Select(giving => giving.Node));
            }
        }

        edges.UnionWith(share.Edges);
        marks.UnionWith(share.Marks);

        foreach (var (node, line, symbol) in share.Prototypes)
        {
            var (sure, perhaps) = BodyOf(symbol, targets);
            edges.UnionWith(sure.Concat(perhaps).Where(body => body != node).Select(body => (node, body, line, CodeEdgeKinds.Declares)));
        }
    }

    /// <summary>
    /// The nodes of the body of <paramref name="symbol"/> to a unit built for <paramref name="targets"/> that holds none, and those that only
    /// may be: of several programs that each define it, that of its own; where none is, nothing clang read says which.
    /// </summary>
    private (IReadOnlyList<string> Sure, IReadOnlyList<string> Perhaps) BodyOf(string symbol, IReadOnlySet<string> targets)
    {
        var bodies = _bodies.Value[symbol].ToList();

        // Those of files units take in are read only where no source of its own program holds one.
        if (!bodies.Exists(body => body.Targets.Overlaps(targets)))
        {
            bodies.AddRange(_shared.Value[symbol]);
        }

        var own = bodies.Where(body => body.Targets.Overlaps(targets)).ToList();
        var nodes = (own.Count > 0 ? own : bodies).Select(body => body.Defines.Node).Distinct(StringComparer.Ordinal).ToList();
        return own.Count > 0 || nodes.Count < 2 ? (nodes, []) : ([], nodes);
    }

    /// <summary>The files that give the modules the file at <paramref name="path"/> takes in, as the units that compile it say: it takes in each as a source does a header, so what is done with one that includes a file is done with it.</summary>
    private static IEnumerable<ExtractImport> ModulesOf(string path, IEnumerable<ClangUnitRecord> reading)
        => reading.Where(unit => unit.Main == path).SelectMany(unit => unit.Takes).Where(taken => taken.Path.Length > 0).Select(taken => (taken.Named.Line, taken.Path)).Distinct().Order()
            .Select(taken => new ExtractImport(CodeImportForms.Relative, CodeGraphIds.Slashed(Path.GetRelativePath(Path.GetDirectoryName(path)!.Length > 0 ? Path.GetDirectoryName(path)! : ".", taken.Path)), taken.Line));

    /// <summary>All a binding says of a file, for its tag.</summary>
    internal static IEnumerable<string> Said(FileExtract file)
        => file.References.Select(reference => string.Join('\0', [reference.From.Whole(), reference.Kind, reference.Name, reference.Line.ToString(CultureInfo.InvariantCulture), .. reference.Targets ?? [], "?", .. reference.Perhaps ?? [], "new", .. reference.Constructor ?? []]))
            .Concat((file.Edges ?? []).Select(edge => $"{edge.From}\0{edge.To}\0{edge.Kind}\0{edge.Line}"))
            .Concat(file.Dynamic.Select(mark => $"{mark.Line}\0{mark.Why}\0{mark.Kind}\0{mark.ToolFailed}\0{mark.Unbound}"))
            .Concat(file.Programs is { } programs ? [.. programs.Around, "around", .. programs.Files] : [])
            .Concat(file.Imports.Select(import => $"{import.Form}\0{import.Target}\0{import.Line}"))
            .Concat(file.Lack is { } lack ? [lack.Why] : []);

    /// <summary>
    /// The call of the constructors a value is made by, beside the reference that says what is made: no word of the code names them, and what changes one is met by it. None where the compiler makes the
    /// constructor, which stands for the type, nor where another repository's does.
    /// </summary>
    private static IEnumerable<ExtractReference> ConstructorsOf((string From, string Kind, string Name, int Line, bool Told) key, Bound bound)
    {
        List<string> runs = [.. bound.Constructor.Where(run => !CodeGraphOutside.Is(run) && !bound.Sure.Contains(run) && !bound.Perhaps.Contains(run))];
        return runs.Count == 0 ? [] : [new ExtractReference(QualifiedName.Of(key.From), CodeEdgeKinds.Calls, key.Name, key.Line) { Targets = runs, Constructor = runs, Implied = true }];
    }

    private static List<T> Of<T>(Dictionary<string, List<T>> held, string key) => held.TryGetValue(key, out var list) ? list : held[key] = [];

    /// <summary>What a reference is bound to, by every unit that reads it.</summary>
    private sealed class Bound
    {
        internal SortedSet<string> Sure { get; } = new(StringComparer.Ordinal);

        internal SortedSet<string> Perhaps { get; } = new(StringComparer.Ordinal);

        internal SortedSet<string> Constructor { get; } = new(StringComparer.Ordinal);

        /// <summary>How a test framework's macro says it, where one does.</summary>
        internal ExtractQualifier? Qualifier { get; set; }
    }
}

/// <summary>The kinds of mark C's and C++'s resolver gives beside the contract's (<see cref="CodeGraphResolverMarks"/>).</summary>
internal static class ClangMarks
{
    /// <summary>A name that depends on a template's parameters, or a call through a value: clang binds it to nothing, and so does the graph.</summary>
    internal const string Dependent = "dependent-name";
}
