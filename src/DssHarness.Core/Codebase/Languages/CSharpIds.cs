using System.Globalization;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// The one maker of the ids of what a C# file declares, and the one reader of the build unit an id is of. An id names a
/// declaration as its compiler binds it: what a file its compiler binds declares - a type, a member, a function, a
/// delegate, its top-level statements, its assembly's attributes - is named under the unit its compilation builds
/// (<see cref="CSharpUnits"/>), <c>csharp:/&lt;unit&gt;/&lt;name&gt;</c> - its assembly's name, and where more than one of the
/// repository's projects builds an assembly of that name, the project's file too, <c>csharp:/&lt;assembly&gt;?&lt;project&gt;?/&lt;name&gt;</c>
/// (<see cref="Unit"/>) - so two declarations of one full name in two units are two nodes, while the parts of one partial
/// type, and one file as each build of one unit reads it, are one. A namespace, which no assembly owns, and what a file no
/// compiler binds declares are named by their names alone, <c>csharp:&lt;name&gt;</c>. No assembly's name holds a slash, and
/// neither a name nor a file's path from the root begins with one, so no two forms meet. One is made for each file read,
/// telling apart two alike declarations of it by their places (<see cref="ExtractIds"/>).
/// </summary>
internal sealed class CSharpIds
{
    /// <summary>What begins the id of a declaration of a unit, the unit following.</summary>
    private const string Assembled = $"{CSharpExtractor.Name}:/";

    /// <summary>
    /// What stands between a unit's assembly and its project, and after its project (<see cref="Unit"/>): no member-key
    /// builder of the graph joins its parts by it, and it is written of neither part but as itself (<see cref="Escaped"/>).
    /// </summary>
    private const char Apart = '?';

    /// <summary>What begins every id of the file read that no assembly owns: the language's name.</summary>
    private readonly string _plain;

    /// <summary>What begins every id of the file read that its unit owns: its unit's, else the plain one.</summary>
    private readonly string _owned;

    /// <summary>The ids given so far in the file read, each once.</summary>
    private readonly ExtractIds _given = new();

    private CSharpIds(string language, string? unit)
    {
        _plain = $"{language}:";
        _owned = unit is null ? _plain : $"{Assembled}{unit}/";
    }

    /// <summary>The ids of a file no compiler binds, read as <paramref name="language"/>'s - C#'s own, or another implementation's whose code is C#.</summary>
    /// <param name="language">The implementation the file's extract is part of.</param>
    public static CSharpIds Unbound(string language) => new(language, null);

    /// <summary>The ids of a file <paramref name="compilation"/> compiles, as its compiler binds it: what it declares is of the compilation's unit.</summary>
    /// <param name="compilation">The compilation whose tree the file is.</param>
    /// <param name="units">The unit of each assembly of the bind (<see cref="CSharpBoundUnits"/>).</param>
    public static CSharpIds Bound(Compilation compilation, CSharpBoundUnits units)
    {
        ArgumentNullException.ThrowIfNull(compilation);
        ArgumentNullException.ThrowIfNull(units);

        return new(CSharpExtractor.Name, units.Of(compilation.Assembly));
    }

    /// <summary>
    /// The ids of a file read under the unit <paramref name="unit"/> its build compiles it into, as a compilation of that
    /// unit binds it (<see cref="Bound"/>): a side of a change read beside a graph that names it so (<see cref="CodeFileInput.Units"/>).
    /// </summary>
    /// <param name="unit">The unit, as an id names it (<see cref="Unit"/>).</param>
    public static CSharpIds Assembly(string unit)
    {
        ArgumentException.ThrowIfNullOrEmpty(unit);

        return End($"{unit}/", 0) != unit.Length || unit[0] == Apart
            ? throw new ArgumentException($"'{unit}' is no unit of an assembly: it holds a slash outside a project's path, or its parts are not each closed", nameof(unit))
            : new(CSharpExtractor.Name, unit);
    }

    /// <summary>
    /// The unit a declaration of the assembly <paramref name="assembly"/> is named under (<see cref="CSharpIds"/>): its name
    /// alone, where its build's project is none (<paramref name="project"/> null); else its name and the project's file by its
    /// path from the root, each closed by <see cref="Apart"/>. A <c>%</c> or a <see cref="Apart"/> of either part is written
    /// as its code (<see cref="Escaped"/>), so the unit's end in an id is where its parts say, whatever its project's path holds,
    /// and two units are one text only where they are one.
    /// </summary>
    /// <param name="assembly">The assembly's name, as its compilation is made with: no slash in it, as no assembly's name holds one.</param>
    /// <param name="project">The project's file, by its path from the repository's root with forward separators; null where its name alone names it.</param>
    public static string Unit(string assembly, string? project)
    {
        ArgumentException.ThrowIfNullOrEmpty(assembly);

        if (assembly.Contains('/', StringComparison.Ordinal))
        {
            throw new ArgumentException($"'{assembly}' is no assembly's name: it holds a slash", nameof(assembly));
        }

        return project is null ? Escaped(assembly) : $"{Escaped(assembly)}{Apart}{Escaped(project)}{Apart}";
    }

    /// <summary><paramref name="text"/> with each <c>%</c> and each <see cref="Apart"/> written as its code, so neither stands in it as itself.</summary>
    private static string Escaped(string text)
        => text.Replace("%", "%25", StringComparison.Ordinal).Replace(Apart.ToString(), "%3F", StringComparison.Ordinal);

    /// <summary>
    /// Where the unit that begins at <paramref name="start"/> of <paramref name="text"/> ends: the slash after it - the first
    /// slash, of an assembly's name alone; the slash after the second <see cref="Apart"/>, of a unit with its project. Less
    /// than none where no unit ends so.
    /// </summary>
    private static int End(string text, int start)
    {
        var at = text.IndexOfAny(['/', Apart], start);

        if (at < 0 || text[at] == '/')
        {
            return at;
        }

        var close = text.IndexOf(Apart, at + 1);
        return close > at + 1 && close + 1 < text.Length && text[close + 1] == '/' ? close + 1 : -1;
    }

    /// <summary>The id of a declaration of the file named <paramref name="name"/>, a namespace's where <paramref name="space"/> says so, told apart from an earlier one alike by its place.</summary>
    /// <param name="name">The declaration's name, as its id spells it.</param>
    /// <param name="space">Whether it is a namespace's.</param>
    public QualifiedName Of(QualifiedName name, bool space = false) => _given.Next(Keyed(name, space));

    /// <summary>The id <paramref name="name"/> would be given before any place tells it apart: what the parts of one declaration are kept by.</summary>
    /// <param name="name">The declaration's name, as its id spells it.</param>
    /// <param name="space">Whether it is a namespace's.</param>
    public QualifiedName Keyed(QualifiedName name, bool space) => name.Prepend(space ? _plain : _owned);

    /// <summary>The name <paramref name="id"/>, one this file's reading gave a declaration of its unit's, is made of: the id less what begins it.</summary>
    /// <param name="id">An id <see cref="Of"/> gave, no namespace's.</param>
    public QualifiedName NameOf(QualifiedName id) => QualifiedName.Of(id.Whole()[_owned.Length..]);

    /// <summary>
    /// The unit <paramref name="id"/> is of (<see cref="Unit"/>) - its assembly's name, and its project where two of the
    /// repository's projects build that name; null where it is of none - a namespace's, a declaration of a file no compiler
    /// binds, no C# id.
    /// </summary>
    /// <param name="id">A node's id.</param>
    public static string? AssemblyOf(string id)
    {
        ArgumentNullException.ThrowIfNull(id);

        return id.StartsWith(Assembled, StringComparison.Ordinal) && End(id, Assembled.Length) is var end && end > Assembled.Length
            ? id[Assembled.Length..end]
            : null;
    }
}

/// <summary>
/// The unit each build of the repository's C# projects names what its files declare under (<see cref="CSharpIds"/>): the
/// assembly it compiles, by the name its compilation is made with (<see cref="CSharpCompilations.AssemblyOf"/>) - and, where
/// more than one of the repository's projects builds an assembly of that name, the project's file too, by its path from the
/// root, so two such projects never give two declarations of one full name one node, while the builds of one project for
/// each of its frameworks do. Told by every build of the repository's projects whose command line its compiler's parser
/// reads (<see cref="AssemblyTold"/>, <see cref="Add"/>), never by what one bind compiles, so a bind of a few projects names their declarations as a
/// bind of every one does; what the units are made of is in each project's key (<see cref="Lines"/>), so a project that
/// comes to build a name another builds binds both again.
/// </summary>
public sealed class CSharpUnits
{
    /// <summary>The projects that build each assembly, by its name: each project's file by its path from the root.</summary>
    private readonly Dictionary<string, SortedSet<string>> _projects;

    /// <summary>Each project's file's path from the root, by its full path.</summary>
    private readonly Dictionary<string, string> _fromRoot;

    /// <summary>Units told of nothing yet.</summary>
    /// <param name="paths">How the tree's file system compares paths: what a project's file is looked up by.</param>
    public CSharpUnits(StringComparer paths)
        : this(new CompilerUnits(paths ?? throw new ArgumentNullException(nameof(paths))))
    {
    }

    /// <summary>The units <paramref name="table"/> is told of, read where it stands.</summary>
    internal CSharpUnits(CompilerUnits table) => (_projects, _fromRoot) = (table.Projects, table.FromRoot);

    /// <summary>Tells that a build of <paramref name="project"/>, whose command line its compiler's parser reads, compiles the assembly <paramref name="assembly"/>.</summary>
    /// <param name="project">The project's file, by its full path.</param>
    /// <param name="path">The project's file, by its path from the repository's root with forward separators.</param>
    /// <param name="assembly">The assembly's name, as its compilation is made with (<see cref="CSharpCompilations.AssemblyOf"/>).</param>
    public void Add(string project, string path, string assembly)
    {
        ArgumentException.ThrowIfNullOrEmpty(project);
        ArgumentException.ThrowIfNullOrEmpty(path);
        ArgumentException.ThrowIfNullOrEmpty(assembly);

        _fromRoot.TryAdd(project, path);
        (_projects.TryGetValue(assembly, out var those) ? those : _projects[assembly] = new SortedSet<string>(StringComparer.Ordinal)).Add(path);
    }

    /// <summary>
    /// The assembly a build of <paramref name="project"/>, whose command line is <paramref name="line"/>, compiles where it tells
    /// a unit, by the name its compilation is made with (<see cref="CSharpCompilations.AssemblyOf"/>). Null where it tells none -
    /// its command line does not read, for <paramref name="unread"/>, as the bind's plan reads it
    /// (<see cref="CSharpCompilations.Unread(CSharpProjectRead, int)"/>): the one rule of which builds tell the units, the bind's
    /// (<see cref="CSharpAssemblies"/>) and its records' alike - so the name it would
    /// give, which the line gives or the project's file does, is no unit's, another project's of that name among them. The one
    /// way a build's unit is told, which what is kept of it - the repository's assemblies, the tree's index - holds, for
    /// <see cref="Of"/> to name.
    /// </summary>
    /// <param name="unread">Why its command line does not read; null where it does.</param>
    /// <param name="line">Its command line, parsed.</param>
    /// <param name="project">The project's file, by its full path.</param>
    public static string? AssemblyTold(string? unread, CSharpCommandLineArguments line, string project)
        => unread is null ? CSharpCompilations.AssemblyOf(line, project) : null;

    /// <summary>
    /// The unit a build of <paramref name="project"/> that compiles the assembly <paramref name="assembly"/> names its
    /// declarations under (<see cref="CSharpIds.Unit"/>): with the project's path where another project builds that name too.
    /// </summary>
    /// <param name="assembly">The assembly's name, as its compilation is made with.</param>
    /// <param name="project">The project's file, by its full path.</param>
    public string Of(string assembly, string project)
    {
        ArgumentException.ThrowIfNullOrEmpty(assembly);
        ArgumentNullException.ThrowIfNull(project);

        return Shared(assembly) && _fromRoot.TryGetValue(project, out var path)
            ? CSharpIds.Unit(assembly, path)
            : CSharpIds.Unit(assembly, null);
    }

    /// <summary>Whether a unit of the assembly <paramref name="assembly"/> names its project: more than one project builds that name.</summary>
    /// <param name="assembly">The assembly's name.</param>
    internal bool Shared(string assembly) => _projects.GetValueOrDefault(assembly) is { Count: > 1 };

    /// <summary>What the units are made of: a line for each assembly name more than one project builds, with those projects, in order; none where no two projects build one name.</summary>
    public IEnumerable<string> Lines
        => _projects.Where(named => Shared(named.Key)).Select(named => $"unit\0{named.Key}\0{string.Join('\0', named.Value)}").Order(StringComparer.Ordinal);
}

/// <summary>
/// The unit each assembly of a bind's compilations is of (<see cref="CSharpUnits"/>), by its symbol - the compilation's own,
/// and the one each compilation that references it reads it as - so a symbol of either of two assemblies of one name is
/// named under its own project's unit. An assembly of no unit that names its project - code outside the repository, one
/// no other project's builds share a name with - is named by its name alone.
/// </summary>
public sealed class CSharpBoundUnits
{
    private readonly Dictionary<IAssemblySymbol, string> _units = new(ReferenceEqualityComparer.Instance);

    private CSharpBoundUnits()
    {
    }

    /// <summary>
    /// The units of the assemblies of <paramref name="compiled"/>, as <paramref name="units"/> name them: of each compilation
    /// whose unit names its project, its own assembly and the assembly each compilation of them that references it reads it
    /// as - once a reference.
    /// </summary>
    /// <param name="compiled">Each build's compilation of a bind.</param>
    /// <param name="units">The units of the repository's builds.</param>
    public static CSharpBoundUnits Of(IReadOnlyList<CSharpCompiled> compiled, CSharpUnits units)
    {
        ArgumentNullException.ThrowIfNull(compiled);
        ArgumentNullException.ThrowIfNull(units);

        var bound = new CSharpBoundUnits();
        var shared = new Dictionary<Compilation, string>(ReferenceEqualityComparer.Instance);

        foreach (var build in compiled)
        {
            Work.Step();

            if (build.Compilation is { AssemblyName: { } name } compilation && units.Shared(name))
            {
                var unit = units.Of(name, build.Project);
                shared[compilation] = unit;
                bound._units.TryAdd(compilation.Assembly, unit);
            }
        }

        // A project another compiler compiles is read as the assembly of the metadata it emits, whichever compilation holds it.
        foreach (var build in compiled)
        {
            foreach (var across in build.Across)
            {
                Work.Step();

                if (build.Compilation!.GetAssemblyOrModuleSymbol(across.Reference) is IAssemblySymbol assembly && units.Shared(assembly.Name))
                {
                    bound._units.TryAdd(assembly, units.Of(assembly.Name, across.Project));
                }
            }
        }

        if (shared.Count == 0)
        {
            return bound;
        }

        foreach (var build in compiled)
        {
            if (build.Compilation is not { } compilation)
            {
                continue;
            }

            foreach (var reference in compilation.References)
            {
                Work.Step();

                if (reference is CompilationReference { Compilation: var to } && shared.TryGetValue(to, out var unit) && compilation.GetAssemblyOrModuleSymbol(reference) is IAssemblySymbol assembly)
                {
                    bound._units.TryAdd(assembly, unit);
                }
            }
        }

        return bound;
    }

    /// <summary>The unit <paramref name="symbol"/>'s declaration is of: its assembly's; none of a namespace's.</summary>
    /// <param name="symbol">A declaration as its compiler binds it.</param>
    public string? Of(ISymbol symbol)
    {
        ArgumentNullException.ThrowIfNull(symbol);
        return symbol is INamespaceSymbol || symbol.ContainingAssembly is not { } assembly ? null : Of(assembly);
    }

    /// <summary>The unit <paramref name="assembly"/> is of: its project's, where a unit of its name names it; else its name alone.</summary>
    /// <param name="assembly">An assembly of a bind's compilations, or one they reference.</param>
    public string Of(IAssemblySymbol assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        return _units.GetValueOrDefault(assembly) ?? CSharpIds.Unit(assembly.Name, null);
    }
}
