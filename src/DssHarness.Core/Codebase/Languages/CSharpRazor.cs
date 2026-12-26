using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// The Razor files a build compiles - a Blazor component (<c>.razor</c>), a Razor view (<c>.cshtml</c>) - by the C# the
/// SDK's Razor generator writes of each, which the build's own compiler binds as it binds any other source. What the generator
/// wrote says which file it is of (<c>#pragma checksum</c>) and where in that file each piece of it stands (<c>#line</c>), so
/// what the compiler binds there is given back as the file's own: the class it is compiled to and each declaration its code
/// writes a node of the file, the rest of what the generator writes of it - the method that renders it, what sets its
/// attributes - the class's. Nothing here reads a name of the markup: which component, parameter, handler or tag helper it is
/// of is what the generated code names and the compiler binds.
/// </summary>
internal static class CSharpRazor
{
    /// <summary>The first line of what the generator writes of a file: the file, by its full path.</summary>
    private static readonly Regex Checksum = LinearRegex.Compile("^\\uFEFF?#pragma checksum \"(?<file>[^\"\\r\\n]+)\"");

    /// <summary>How the name of a file the generator writes ends; what an SDK writes of a file's declarations apart (<see cref="Declared"/>) among them.</summary>
    private const string Written = ".g.cs";

    /// <summary>How the name of a file ends that an SDK's generator writes a component's declarations in, apart from what renders it: beside the one that ends in <see cref="Written"/> alone, which names the component.</summary>
    private const string Declared = ".decl" + Written;

    /// <summary>What the name of each file the generator writes holds of the file it is of: its extension.</summary>
    private static readonly string[] Of = ["_razor.", "_cshtml."];

    /// <summary>Whether the file at <paramref name="path"/> is one Razor compiles, by its name.</summary>
    /// <param name="path">A file's path.</param>
    public static bool Is(string path) => path.EndsWith(".razor", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".cshtml", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The Razor file each of <paramref name="files"/>, what the generators of a build wrote, is of, by its full path as the
    /// generator names it; null where none is of one. A component's declarations written apart name none, and are of the
    /// component the file beside them names.
    /// </summary>
    /// <param name="files">The files, by their full paths.</param>
    /// <param name="textOf">The text of one of them; null where it is not there.</param>
    public static IReadOnlyDictionary<string, string>? SourcesOf(IReadOnlyList<string> files, Func<string, string?> textOf)
    {
        var sources = new Dictionary<string, string>(StringComparer.Ordinal);
        var apart = new List<string>();

        foreach (var file in files)
        {
            Work.Step();
            var name = Path.GetFileName(file);

            if (!name.EndsWith(Written, StringComparison.Ordinal) || !Of.Any(of => name.Contains(of, StringComparison.Ordinal)))
            {
                continue;
            }

            if (textOf(file) is { } text && Checksum.Match(text) is { Success: true } said && Is(said.Groups["file"].Value))
            {
                sources[file] = Path.GetFullPath(said.Groups["file"].Value);
            }
            else if (name.EndsWith(Declared, StringComparison.Ordinal))
            {
                apart.Add(file);
            }
        }

        foreach (var file in apart)
        {
            if (sources.TryGetValue(file[..^Declared.Length] + Written, out var source))
            {
                sources[file] = source;
            }
        }

        return sources.Count == 0 ? null : sources;
    }

    /// <summary>
    /// Whether <paramref name="path"/> is a file whose directives reach every file of its kind below its folder:
    /// <c>_Imports.razor</c> a component's, <c>_ViewImports.cshtml</c> a view's.
    /// </summary>
    /// <param name="path">A Razor file's path.</param>
    public static bool Imports(string path) => string.Equals(Path.GetFileName(path), ImportsOf(path), StringComparison.OrdinalIgnoreCase);

    /// <summary>The name of the files whose directives reach the file at <paramref name="path"/>.</summary>
    /// <param name="path">A Razor file's path.</param>
    public static string ImportsOf(string path) => path.EndsWith(".razor", StringComparison.OrdinalIgnoreCase) ? "_Imports.razor" : "_ViewImports.cshtml";
}

/// <summary>A Razor file a bind reads, with its text, which what its generator wrote was made of.</summary>
/// <param name="file">The file, by its full path.</param>
/// <param name="text">The text the bind holds: a version's, where the bind is of one; null where it is not there.</param>
internal sealed class CSharpRazorSource(string file, Func<string?> text)
{
    private readonly Lazy<CodeText> _text = new(() => CodeText.Of(text() ?? string.Empty));

    /// <summary>The file, by its full path.</summary>
    public string File { get; } = file;

    /// <summary>Its text.</summary>
    public CodeText Text => _text.Value;

    /// <summary>What its directives name that its class is written with (<see cref="RazorExtractor.NamedIn"/>), the first of each, read once, where one is first asked for.</summary>
    private readonly Lazy<(Dictionary<string, RazorNamed> Injected, Dictionary<(string Directive, string Type), RazorNamed> Types)> _named = new(() =>
    {
        var (injected, types) = (new Dictionary<string, RazorNamed>(StringComparer.Ordinal), new Dictionary<(string Directive, string Type), RazorNamed>());

        foreach (var named in Work.Each(RazorExtractor.NamedIn(CodeText.Of(text() ?? string.Empty))))
        {
            types.TryAdd((named.Directive, named.Type), named);

            if (named.Property is { } property)
            {
                injected.TryAdd(property.Name, named);
            }
        }

        return (injected, types);
    });

    /// <summary>The directive that injects the property <paramref name="property"/>; null where none of the file's does.</summary>
    /// <param name="property">The property's name.</param>
    public RazorNamed? Injected(string property) => _named.Value.Injected.GetValueOrDefault(property);

    /// <summary>The first of the file's <paramref name="directive"/>s that names <paramref name="type"/>; null where none does.</summary>
    /// <param name="directive">The directive, without its <c>@</c>.</param>
    /// <param name="type">The type, as it is written.</param>
    public RazorNamed? Naming(string directive, string type) => _named.Value.Types.GetValueOrDefault((directive, type));
}

/// <summary>A parameter the generator sets on a component by its name's text (<see cref="CSharpRazorTree.Set"/>).</summary>
/// <param name="At">The text, where the tree writes it.</param>
/// <param name="Name">The name it says.</param>
/// <param name="Component">The component's type, as the tree names it where it opens it.</param>
internal sealed record CSharpRazorSet(LiteralExpressionSyntax At, string Name, TypeSyntax Component);

/// <summary>
/// The parameters Blazor sets on a component by a name's text, as its <c>ParameterView</c> finds them, over the components of one bind: what each type
/// declares itself is read once, however many tags set how many of them.
/// </summary>
internal sealed class CSharpRazorParameters
{
    private readonly ConcurrentDictionary<ITypeSymbol, Lazy<Own>> _own = new(SymbolEqualityComparer.Default);

    /// <summary>What one type declares itself.</summary>
    /// <param name="Named">Its parameters, by their names in any case.</param>
    /// <param name="Rest">The one that takes each value no parameter is named for; null where it has none.</param>
    private sealed record Own(IReadOnlyDictionary<string, IPropertySymbol> Named, IPropertySymbol? Rest);

    /// <summary>Whether <paramref name="property"/> is a component's parameter.</summary>
    /// <param name="property">A property.</param>
    public static bool Is(IPropertySymbol property) => Marked(property) is not null;

    /// <summary>
    /// The property of <paramref name="component"/> Blazor sets by <paramref name="name"/>: its parameter of that name in any case, the nearest of its bases', else
    /// the one that takes each value no parameter is named for; null where it has neither, which Blazor refuses as it runs.
    /// </summary>
    /// <param name="component">The component's type.</param>
    /// <param name="name">The name.</param>
    public IPropertySymbol? Of(ITypeSymbol? component, string name)
    {
        IPropertySymbol? rest = null;

        for (var at = component?.OriginalDefinition; at is not null; at = at.BaseType?.OriginalDefinition)
        {
            Work.Step();
            var own = _own.GetOrAdd(at, type => new Lazy<Own>(() => Read(type))).Value;

            if (own.Named.TryGetValue(name, out var property))
            {
                return property;
            }

            rest ??= own.Rest;
        }

        return rest;
    }

    private static Own Read(ITypeSymbol type)
    {
        var named = new Dictionary<string, IPropertySymbol>(StringComparer.OrdinalIgnoreCase);
        IPropertySymbol? rest = null;

        foreach (var member in type.GetMembers())
        {
            Work.Step();

            if (member is IPropertySymbol property && Marked(property) is { } parameter)
            {
                named.TryAdd(property.Name, property);
                rest ??= parameter.NamedArguments.Any(argument => argument is { Key: "CaptureUnmatchedValues", Value.Value: true }) ? property : null;
            }
        }

        return new Own(named, rest);
    }

    private static AttributeData? Marked(IPropertySymbol property)
        => property.GetAttributes().FirstOrDefault(attribute => attribute.AttributeClass is { Name: "ParameterAttribute" } marked && marked.ToDisplayString() == "Microsoft.AspNetCore.Components.ParameterAttribute");
}

/// <summary>The trees of one compilation that are what the Razor generator wrote of a file, each with its file.</summary>
internal sealed class CSharpRazorTrees
{
    private readonly IReadOnlyDictionary<string, CSharpRazorSource> _sources;
    private readonly ConcurrentDictionary<SyntaxTree, CSharpRazorTree?> _trees = new(ReferenceEqualityComparer.Instance);

    private CSharpRazorTrees(IReadOnlyDictionary<string, CSharpRazorSource> sources) => _sources = sources;

    /// <summary>None: a build that compiles no Razor file.</summary>
    public static CSharpRazorTrees None { get; } = new(new Dictionary<string, CSharpRazorSource>());

    /// <summary>The trees of a build whose generators wrote the files <paramref name="sources"/> holds, each of the Razor file beside it.</summary>
    /// <param name="sources">Each file a generator wrote of a Razor file, with that file's full path; null for none.</param>
    /// <param name="paths">How the tree's file system compares paths.</param>
    /// <param name="textOf">The text of a file as the bind holds it.</param>
    public static CSharpRazorTrees Of(IReadOnlyDictionary<string, string>? sources, StringComparer paths, Func<string, string?> textOf)
    {
        if (sources is null)
        {
            return None;
        }

        var files = sources.Values.Distinct(paths).ToDictionary(file => file, file => new CSharpRazorSource(file, () => textOf(file)), paths);
        return new(sources.ToDictionary(source => source.Key, source => files[source.Value], StringComparer.Ordinal));
    }

    /// <summary>The files the build's generator wrote of a Razor file, by their full paths.</summary>
    public IEnumerable<string> Written => _sources.Keys;

    /// <summary>What <paramref name="tree"/>, one of the compilation's, is of; null where it is of no Razor file.</summary>
    public CSharpRazorTree? At(SyntaxTree tree)
        => _sources.Count == 0 ? null
            : _trees.GetOrAdd(tree, at => _sources.TryGetValue(at.FilePath, out var source) ? new CSharpRazorTree(at, source) : null);

    /// <summary>The file <paramref name="tree"/> is of and where in it what stands at <paramref name="at"/> of the tree is declared: the tree's own file, and that place, where it is of no Razor file.</summary>
    /// <param name="tree">A tree of the compilation.</param>
    /// <param name="at">Where a declaration begins in it.</param>
    public (string File, int At) Spot(SyntaxTree tree, int at) => At(tree) is { } razor ? (razor.Source.File, razor.KeyOf(at)) : (tree.FilePath, at);
}

/// <summary>
/// One tree the Razor generator wrote of a file: where each piece of it stands in the file, as its <c>#line</c> directives say.
/// </summary>
/// <param name="tree">The tree.</param>
/// <param name="source">The file it is of.</param>
internal sealed class CSharpRazorTree(SyntaxTree tree, CSharpRazorSource source)
{
    private readonly ConcurrentDictionary<int, int> _keys = new();
    private readonly Lazy<(IReadOnlyList<int> At, IReadOnlyList<int> Lines, IReadOnlyList<int> Own)> _stretches = new(() => Stretches(tree, source));

    /// <summary>The tree.</summary>
    public SyntaxTree Tree => tree;

    /// <summary>The file it is of.</summary>
    public CSharpRazorSource Source { get; } = source;

    /// <summary>
    /// Where in the file the declaration that begins at <paramref name="start"/> of the tree is written, by its name's place; 0,
    /// where no code the file writes begins, of what the generator declares: the class it compiles the file to, and what is
    /// that class's.
    /// </summary>
    /// <param name="start">Where a declaration's syntax begins in the tree.</param>
    public int KeyOf(int start) => _keys.GetOrAdd(start, at => At(Named(at)) ?? 0);

    /// <summary>
    /// Where in the file what stands at <paramref name="position"/> of the tree is written; null of what the generator writes itself. Its <c>#line</c>
    /// says it, or, of what a directive names that the generator writes with none - a class's base, an injected property, as the SDK's 8.0.1xx does -, the directive.
    /// </summary>
    /// <param name="position">A place in the tree.</param>
    public int? At(int position) => Mapped(position) ?? Directed(position);

    /// <summary>Each parameter the generator sets on a component by its name's text, in the tree's order: what an SDK writes that names none by a <c>nameof</c>, and every one of a component's content.</summary>
    public IReadOnlyList<CSharpRazorSet> Set => _set.Value;

    private readonly Lazy<IReadOnlyList<CSharpRazorSet>> _set = new(() => SetIn(tree));

    private static List<CSharpRazorSet> SetIn(SyntaxTree tree)
    {
        var set = new List<CSharpRazorSet>();
        var open = new Dictionary<string, Stack<TypeSyntax?>>(StringComparer.Ordinal);

        // What each builder has open as the generator writes it: a component's content is another's, by a name of its own.
        foreach (var call in tree.GetRoot().DescendantNodes().OfType<InvocationExpressionSyntax>())
        {
            Work.Step();

            if (call.Expression is not MemberAccessExpressionSyntax { Expression: IdentifierNameSyntax { Identifier.ValueText: var builder }, Name: var method } || tree.GetLineVisibility(call.SpanStart) == LineVisibility.Visible)
            {
                continue;
            }

            var its = open.TryGetValue(builder, out var known) ? known : open[builder] = new();

            switch (method)
            {
                case GenericNameSyntax { Identifier.ValueText: "OpenComponent", TypeArgumentList.Arguments: [{ } component] }:
                    its.Push(component);
                    break;

                case IdentifierNameSyntax { Identifier.ValueText: "OpenElement" or "OpenRegion" }:
                    its.Push(null);
                    break;

                case IdentifierNameSyntax { Identifier.ValueText: "CloseComponent" or "CloseElement" or "CloseRegion" }:
                    its.TryPop(out _);
                    break;

                case SimpleNameSyntax { Identifier.ValueText: "AddAttribute" or "AddComponentParameter" }
                    when call.ArgumentList.Arguments is [_, { Expression: LiteralExpressionSyntax { Token.Value: string name } said }, ..] && its.TryPeek(out var on) && on is not null:
                    set.Add(new CSharpRazorSet(said, name, on));
                    break;
            }
        }

        return set;
    }

    /// <summary>Where the file's directive writes what stands at <paramref name="position"/> of the tree: in the class's bases, its layout or an injected property; null elsewhere, and of what no directive of the file's own writes.</summary>
    private int? Directed(int position)
    {
        var token = tree.GetRoot().FindToken(position);
        var types = new List<TypeSyntax>();

        for (var at = token.Parent; at is not null; at = at.Parent)
        {
            Work.Step();

            switch (at)
            {
                case TypeSyntax type:
                    types.Add(type);
                    break;

                case BaseListSyntax:
                    return Of("inherits", "implements", "model");

                case AttributeSyntax attribute:
                    return Ends(attribute, "LayoutAttribute") ? Of("layout") : null;

                case PropertyDeclarationSyntax property when property.AttributeLists.SelectMany(list => list.Attributes).Any(attribute => Ends(attribute, "InjectAttribute")):
                    return Source.Injected(property.Identifier.ValueText) is not { Property: { } given } injected ? null
                        : token == property.Identifier ? PlaceOf(injected.Line, given.Column)
                        : types.LastOrDefault() is { } its && its == property.Type ? Within(injected, its)
                        : null;

                case StatementSyntax or MemberDeclarationSyntax or CompilationUnitSyntax:
                    return null;
            }
        }

        return null;

        static bool Ends(AttributeSyntax attribute, string name) => attribute.Name.ToString().EndsWith(name, StringComparison.Ordinal);

        // The widest type there a directive names: one that stands in another is a part of it.
        int? Of(params string[] directives)
            => types.AsEnumerable().Reverse()
                .Select(type => (Type: type, Named: directives.Select(directive => Source.Naming(directive, type.ToString())).OfType<RazorNamed>().MinBy(named => named.Line)))
                .FirstOrDefault(type => type.Named is not null) is { Named: { } named } found ? Within(named, found.Type) : null;

        int? Within(RazorNamed named, TypeSyntax type) => PlaceOf(named.Line, named.Column + (named.Type == type.ToString() ? position - type.SpanStart : 0));

        int? PlaceOf(int line, int column) => line > Source.Text.LineIndex.Count ? null : (int)Math.Min(Source.Text.LineIndex.StartOf(line) + column, Source.Text.Length);
    }

    /// <summary>Where in the file the tree's <c>#line</c> says what stands at <paramref name="position"/> is written; null where none does.</summary>
    private int? Mapped(int position)
    {
        if (tree.GetLineVisibility(position) != LineVisibility.Visible
            || tree.GetMappedLineSpan(new Microsoft.CodeAnalysis.Text.TextSpan(position, 0)) is not { HasMappedPath: true } mapped
            || !IsOwn(mapped.Path, Source))
        {
            return null;
        }

        // What stands on a stretch's first line before the file's code, as its #line says, the generator writes.
        if (StretchAt(position) is var stretch && stretch >= 0 && position < _stretches.Value.Own[stretch])
        {
            return null;
        }

        var (lines, line) = (Source.Text.LineIndex, mapped.StartLinePosition.Line + 1);
        return line > lines.Count ? null : (int)Math.Min(lines.StartOf(line) + mapped.StartLinePosition.Character, Source.Text.Length);
    }

    /// <summary>The line of the file the code that begins line <paramref name="line"/> of the tree stands on; null where the generator writes that line itself.</summary>
    /// <param name="line">A line of the tree, from 1.</param>
    public int? LineAt(int line)
    {
        var lines = tree.GetText().Lines;

        if (line < 1 || line > lines.Count)
        {
            return null;
        }

        var text = tree.GetText();

        // From where the file's code begins on it, where the generator writes something before that.
        var begins = StretchAt(lines[line - 1].Start) is var stretch && stretch >= 0 ? Math.Max(lines[line - 1].Start, _stretches.Value.Own[stretch]) : lines[line - 1].Start;

        for (var at = begins; at < lines[line - 1].End; at++)
        {
            if (!char.IsWhiteSpace(text[at]))
            {
                return At(at) is { } place ? Source.Text.LineIndex.LineAt(place) : null;
            }
        }

        return null;
    }

    /// <summary>The line of the file the last code of it before <paramref name="position"/> of the tree stands on - what the generator writes there is of what stands there or after it; 1 where none is before it.</summary>
    /// <param name="position">A place in the tree.</param>
    public int LineBefore(int position) => StretchAt(position) is var stretch && stretch < 0 ? 1 : _stretches.Value.Lines[stretch];

    /// <summary>The last stretch of the file's own code that begins at <paramref name="position"/> of the tree or before it, by its place among them; -1 where none does.</summary>
    private int StretchAt(int position)
    {
        var at = _stretches.Value.At;
        var (low, high) = (0, at.Count);

        while (low < high)
        {
            var middle = (low + high) / 2;
            (low, high) = at[middle] <= position ? (middle + 1, high) : (low, middle);
        }

        return low - 1;
    }

    /// <summary>Whether the file writes <paramref name="name"/> at the place in it <paramref name="at"/>.</summary>
    /// <param name="at">A place in the file.</param>
    /// <param name="name">A name.</param>
    public bool Writes(int at, string name) => Source.Text.At(at, name);

    /// <summary>Where the name of the declaration whose syntax begins at <paramref name="start"/> stands; there itself where what begins there has none.</summary>
    private int Named(int start)
    {
        var token = tree.GetRoot().FindToken(start);
        SyntaxNode? declared = null;

        for (var at = token.Parent; at is not null and not CompilationUnitSyntax && at.SpanStart == start; at = at.Parent)
        {
            if (at is MemberDeclarationSyntax or LocalFunctionStatementSyntax or VariableDeclaratorSyntax)
            {
                declared = at;
            }
        }

        var name = declared switch
        {
            BaseTypeDeclarationSyntax type => type.Identifier,
            DelegateDeclarationSyntax type => type.Identifier,
            MethodDeclarationSyntax method => method.Identifier,
            ConstructorDeclarationSyntax constructor => constructor.Identifier,
            DestructorDeclarationSyntax destructor => destructor.Identifier,
            PropertyDeclarationSyntax property => property.Identifier,
            EventDeclarationSyntax @event => @event.Identifier,
            IndexerDeclarationSyntax indexer => indexer.ThisKeyword,
            OperatorDeclarationSyntax operation => operation.OperatorToken,
            ConversionOperatorDeclarationSyntax conversion => conversion.OperatorKeyword,
            EnumMemberDeclarationSyntax member => member.Identifier,
            LocalFunctionStatementSyntax function => function.Identifier,
            _ => token,
        };

        return name.SpanStart;
    }

    /// <summary>Whether <paramref name="path"/>, one a <c>#line</c> names, is the file <paramref name="source"/> is.</summary>
    private static bool IsOwn(string path, CSharpRazorSource source)
        => path.Length == source.File.Length ? string.Equals(path, source.File, StringComparison.OrdinalIgnoreCase)
            : path.Length > 0 && string.Equals(Path.GetFullPath(path), source.File, StringComparison.OrdinalIgnoreCase);

    /// <summary>Where the line each stretch of the file's own code begins on begins in the tree, in order, with the line of the file it stands on, and where on it the file's code begins.</summary>
    private static (IReadOnlyList<int> At, IReadOnlyList<int> Lines, IReadOnlyList<int> Own) Stretches(SyntaxTree tree, CSharpRazorSource source)
    {
        var (at, lines, own) = (new List<int>(), new List<int>(), new List<int>());

        foreach (var mapping in tree.GetLineMappings())
        {
            Work.Step();

            if (!mapping.IsHidden && mapping.MappedSpan is { HasMappedPath: true } mapped && IsOwn(mapped.Path, source))
            {
                at.Add(tree.GetText().Lines[mapping.Span.Start.Line].Start);
                lines.Add(mapped.StartLinePosition.Line + 1);
                own.Add(at[^1] + (mapping.CharacterOffset ?? 0));
            }
        }

        return (at, lines, own);
    }
}

/// <summary>
/// Which file of the repository's each tree of a bind is of: its own, or the Razor file its build's generator wrote it of;
/// and where in that file what begins at a place of it is declared - the one owner of both, for a tree and for a
/// declaration alike.
/// </summary>
internal sealed class CSharpSourced(IReadOnlyList<CSharpCompiled> compiled, string root, HashSet<string> repository, StringComparer paths)
{
    private readonly Dictionary<string, CSharpRazorTrees> _razors = Razors(compiled);

    /// <summary>The files of the repository whose declarations the graph links.</summary>
    public HashSet<string> Repository => repository;

    /// <summary>What <paramref name="tree"/> is of a Razor file of the repository's; null where it is of none.</summary>
    public CSharpRazorTree? RazorAt(SyntaxTree tree)
        => _razors.Count > 0 && _razors.TryGetValue(tree.FilePath, out var trees) && trees.At(tree) is { } razor && CSharpBinder.PathOf(root, repository, razor.Source.File, paths) is not null ? razor : null;

    /// <summary>The path from the root of the file of the repository's <paramref name="tree"/> is of; null where it is of none.</summary>
    public string? PathOf(SyntaxTree tree) => CSharpBinder.PathOf(root, repository, RazorAt(tree)?.Source.File ?? tree.FilePath, paths);

    /// <summary>Where in its file (<see cref="PathOf"/>) what begins at <paramref name="at"/> of <paramref name="tree"/> is declared.</summary>
    public int KeyOf(SyntaxTree tree, int at) => RazorAt(tree)?.KeyOf(at) ?? at;

    /// <summary>Where in its file each place of <paramref name="tree"/> is (<see cref="KeyOf"/>); null where the tree is its file's own text.</summary>
    public Func<int, int>? KeysOf(SyntaxTree tree) => RazorAt(tree) is { } razor ? razor.KeyOf : null;

    /// <summary>The Razor trees of each build, by the file each is written in: what one run of a build's generators wrote is that build's alone.</summary>
    private static Dictionary<string, CSharpRazorTrees> Razors(IReadOnlyList<CSharpCompiled> compiled)
    {
        var razors = new Dictionary<string, CSharpRazorTrees>(StringComparer.Ordinal);

        foreach (var build in compiled)
        {
            foreach (var file in build.Razor.Written)
            {
                Work.Step();
                razors[file] = build.Razor;
            }
        }

        return razors;
    }
}

/// <summary>
/// A Razor file as one build compiles it: the class it is compiled to and what that declares, named as the build's compiler
/// names them, with what the trees its generator wrote of it (<see cref="CSharpRazorTree"/>) are bound to given back as the
/// file's own.
/// </summary>
internal sealed class CSharpRazorFile
{
    private readonly RazorRead _read;
    private readonly HashSet<QualifiedName> _ids;

    /// <summary>The file at <paramref name="path"/>, compiled in the unit <paramref name="unit"/> to the class <paramref name="type"/>.</summary>
    /// <param name="path">Its path from the tree's root.</param>
    /// <param name="source">Its text.</param>
    /// <param name="unit">The unit, as an id names it.</param>
    /// <param name="type">The class's whole name.</param>
    public CSharpRazorFile(string path, CSharpRazorSource source, string unit, string type)
    {
        _read = RazorExtractor.Read(new CodeFileInput(path, source.Text) { Type = type }, unit);
        _ids = [.. _read.Whole.Nodes.Select(node => node.Id)];
        Class = _read.Class ?? CSharpIds.Assembly(unit).Keyed(QualifiedName.Of(type), space: false);
    }

    /// <summary>The id of the class the file is compiled to.</summary>
    public QualifiedName Class { get; }

    /// <summary>The class <paramref name="tree"/>, what the generator wrote of a file, compiles it to, by its whole name: the first it declares; null where it declares none.</summary>
    /// <param name="tree">The tree.</param>
    /// <param name="model">The compiler's reading of it.</param>
    public static string? TypeOf(SyntaxTree tree, SemanticModel model)
        => tree.GetRoot().DescendantNodes(node => node is CompilationUnitSyntax or BaseNamespaceDeclarationSyntax).OfType<TypeDeclarationSyntax>().FirstOrDefault() is { } declared
            && model.GetDeclaredSymbol(declared) is INamedTypeSymbol type
                ? type.ContainingNamespace is { IsGlobalNamespace: false } space ? $"{space.ToDisplayString()}.{type.Name}" : type.Name
                : null;

    /// <summary>
    /// The file's node each declaration of <paramref name="declarations"/> - of a tree the generator wrote of the file, by its syntax - is: itself,
    /// where the file's own code writes it; else the nearest around it the file's code writes, the class at the last.
    /// </summary>
    /// <param name="declarations">The id each syntax of the tree declares.</param>
    public Dictionary<QualifiedName, QualifiedName> Folded(IReadOnlyDictionary<SyntaxNode, QualifiedName> declarations)
    {
        var folded = new Dictionary<QualifiedName, QualifiedName>();

        foreach (var (syntax, id) in declarations)
        {
            Work.Step();

            if (folded.ContainsKey(id))
            {
                continue;
            }

            if (_ids.Contains(id))
            {
                folded[id] = id;
                continue;
            }

            var into = Class;

            for (var at = syntax.Parent; at is not null; at = at.Parent)
            {
                if (declarations.TryGetValue(at, out var around) && _ids.Contains(around))
                {
                    into = around;
                    break;
                }
            }

            folded[id] = into;
        }

        return folded;
    }

    /// <summary>
    /// What <paramref name="bound"/>, the bound extract of <paramref name="tree"/>, says of the file: each node of it the file
    /// writes, on the file's lines; each reference of its code where the file makes it, and of what the generator writes of its
    /// markup - which component a tag is, which parameter an attribute sets, which tag helper runs - on the line of the tag or
    /// the attribute; its edges, doubts, texts and paths alike. What the generator writes to run Razor itself and names nothing
    /// of the repository's is left out: no line of the file says it. With it, what the file's markup names that no compiler
    /// reads - the rule that styles an element, the file an address names.
    /// </summary>
    /// <param name="tree">The tree.</param>
    /// <param name="bound">What its binding made of it.</param>
    /// <param name="sites">Where each reference of <paramref name="bound"/> is made in the tree, by its place among them; null of one made at no syntax.</param>
    /// <param name="folded">The file's node each declaration of the tree is (<see cref="Folded"/>).</param>
    /// <param name="imports">The id of the class of each file whose directives reach this one, by its name.</param>
    /// <returns>The file's extract by this tree, and the place in the file each of its references is made at; null of one the generator writes.</returns>
    public (FileExtract Extract, IReadOnlyList<int?> Sites) Placed(CSharpRazorTree tree, FileExtract bound, IReadOnlyList<int?> sites, IReadOnlyDictionary<QualifiedName, QualifiedName> folded, IReadOnlyList<(string Name, string Id)> imports)
    {
        var count = Math.Max(tree.Source.Text.LineIndex.Count, 1);
        var given = bound.Nodes.ToDictionary(node => node.Id, FoldedInto);
        var (tags, set) = Tagged(tree);
        var references = new List<ExtractReference>();
        var places = new List<int?>();
        var placeOf = new int?[bound.References.Count];
        var at = sites.Select(site => site is { } stands ? tree.At(stands) : null).ToList();
        var said = new HashSet<(QualifiedName From, string Target)>();

        // What the file writes - what its code uses by no name of it too, an operator or what a foreach calls, as C#'s own does -
        // and each tag it makes; then what else the generator writes of the repository's that the declaration it writes it in
        // names by none of those, on the line of the code before it: never what it writes to run Razor itself - code outside,
        // the class it is writing - nor a type named again on the way to what the file does write of it.
        for (var pass = 0; pass < 2; pass++)
        {
            for (var index = 0; index < bound.References.Count; index++)
            {
                Work.Step();
                var reference = bound.References[index];
                var tag = sites[index] is { } begins && tags.TryGetValue(begins, out var line) ? line : (int?)null;
                var written = tag is not null || (at[index] is { } place && (reference.Kind != CodeEdgeKinds.Spells || tree.Writes(place, reference.Name)));

                if (written != (pass == 0))
                {
                    continue;
                }

                var from = Into(reference.From);
                var targets = (reference.Targets ?? []).Select(Id).Distinct(StringComparer.Ordinal).ToList();

                if (!written && (reference.Kind == CodeEdgeKinds.Spells || targets.All(target => CodeGraphOutside.Is(target) || target == from.Whole() || said.Contains((from, target)))))
                {
                    continue;
                }

                said.UnionWith(targets.Select(target => (from, target)));
                placeOf[index] = references.Count;
                places.Add(at[index]);
                references.Add(reference with
                {
                    From = from,
                    Kind = tag is not null && reference.Kind == CodeEdgeKinds.References ? CodeEdgeKinds.Instantiates
                        : reference.Kind == CodeEdgeKinds.Spells && sites[index] is { } named && set.Contains(named) ? CodeEdgeKinds.Uses
                        : reference.Kind,
                    MakesNone = tag is null && reference.MakesNone,
                    Line = Line(tag ?? (at[index] is { } here ? tree.Source.Text.LineIndex.LineAt(here) : sites[index] is { } alone ? tree.LineBefore(alone) : 1)),
                    At = null,
                    Targets = targets,
                    Perhaps = reference.Perhaps is null ? null : [.. reference.Perhaps.Select(Id).Distinct(StringComparer.Ordinal)],
                    Constructor = reference.Constructor is null ? null : [.. reference.Constructor.Select(Id).Distinct(StringComparer.Ordinal)],

                    // What a reference is written after says how it was looked for, which its compiler's answer leaves nothing of; and
                    // much of what the generator writes one after is no line of the file.
                    Qualifier = reference.Qualifier is { Kind: CodeQualifierKinds.Fixture } fixture ? fixture : null,
                });
            }
        }

        // The files whose directives reach this one: what each says is compiled into this one's class.
        foreach (var (name, id) in imports)
        {
            Work.Step();
            references.Add(new ExtractReference(Class, CodeEdgeKinds.References, name, 1) { Targets = [id], MakesNone = true });
            places.Add(null);
        }

        foreach (var styled in _read.Styled)
        {
            Work.Step();
            references.Add(styled with { From = Class });
            places.Add(null);
        }

        var edges = (bound.Edges ?? []).Select(edge => edge with { From = Id(edge.From), To = Id(edge.To), Line = Line(tree.LineAt(edge.Line) ?? 1) }).Where(edge => edge.From != edge.To).Distinct().ToList();
        List<ExtractPath> paths = [.. _read.Addresses, .. (bound.Paths ?? []).Select(Path).OfType<ExtractPath>()];
        var literals = (bound.Literals ?? []).Select(literal => literal with { Places = [.. literal.Places.Select(Place).OfType<ExtractLiteralPlace>()] }).Where(literal => literal.Places.Count > 0).ToList();
        var calls = (bound.BuiltInCalls ?? []).Select(call => tree.LineAt(call.Line) is { } line ? call with { Line = Line(line), Node = call.Node is { } node ? Into(node) : null } : null).OfType<ExtractBuiltInCall>().ToList();

        return ((bound with
        {
            Nodes = [.. Nodes()],
            Scopes = _read.Whole.Scopes,
            Imports = _read.Whole.Imports,
            AddressRoots = _read.Whole.AddressRoots,
            References = references,
            Edges = edges.Count == 0 ? null : edges,
            Dynamic = [.. bound.Dynamic.Select(mark => mark with { Line = Line(tree.LineAt(mark.Line) ?? 1), Node = mark.Node is { } node ? Into(node) : null }).Distinct()],
            Literals = literals.Count == 0 ? null : literals,
            Paths = paths.Count == 0 ? null : paths,
            BuiltInCalls = calls.Count == 0 ? null : calls,
            NodesByValue = null,
            Generated = null,
            Builds = null,
            Surface = bound.Surface is { } surface ? surface with { Also = null } : null,
        }).WithInstancesByValue(_ => true), places);

        QualifiedName FoldedInto(ExtractNode node)
        {
            if (folded.TryGetValue(node.Id, out var into))
            {
                return into;
            }

            return _ids.Contains(node.Id) ? node.Id : Class;
        }

        QualifiedName Into(QualifiedName id) => given.TryGetValue(id, out var into) ? into : folded.GetValueOrDefault(id, id);

        string Id(string id) => CodeGraphOutside.Is(id) || CodeGraphGeneratedMember.Is(id) ? id : Into(QualifiedName.Of(id)).Whole();

        int Line(int line) => FileExtract.LineWithin(line, count);

        ExtractLiteralPlace? Place(ExtractLiteralPlace place)
            => tree.LineAt(place.Line) is { } line ? place with { Line = Line(line), Node = place.Node is { } node ? Into(node) : null, Binds = Bound(place.Binds) } : null;

        ExtractPath? Path(ExtractPath path)
            => tree.LineAt(path.Line) is { } line ? path with { Line = Line(line), Node = path.Node is { } node ? Into(node) : null, Binds = Bound(path.Binds) } : null;

        ExtractBinding? Bound(ExtractBinding? binds) => binds is not null && placeOf[binds.Reference] is { } moved ? binds with { Reference = moved } : null;

        // Each node the file writes that this tree declares, as the compiler reads it, where the file writes it; the class
        // and its namespace as the file is one, whatever tree it is said by.
        IEnumerable<ExtractNode> Nodes()
        {
            var compiled = bound.Nodes.ToLookup(node => node.Id);

            foreach (var node in _read.Whole.Nodes)
            {
                Work.Step();
                var its = compiled[node.Id].FirstOrDefault();

                if (its is null && node.Id != Class && node.Kind != CodeNodeKinds.Namespace)
                {
                    continue;
                }

                yield return its is null ? node with { At = node.Id == Class ? 0 : null }
                    : its with
                    {
                        Name = node.Name,
                        SubKind = node.Id == Class ? node.SubKind : its.SubKind,
                        Start = node.Start,
                        End = node.End,
                        BodyStart = node.BodyStart,
                        Parent = node.Parent,
                        Signature = node.Signature,
                        Summary = node.Summary,
                        SuffixOf = node.SuffixOf,
                        At = its.At is { } at ? tree.KeyOf(at) : null,
                        InitializedBy = its.InitializedBy is { } binds ? [.. binds.Select(Id).Distinct(StringComparer.Ordinal)] : null,
                    };
            }
        }
    }

    /// <summary>
    /// The line of the tag each component and each tag helper <paramref name="razor"/>, what the generator wrote, makes is written
    /// by, by where the tree names its class. The generator writes them in the file's order - one whose type arguments it infers
    /// by a method of its own, called where the tag stands - so the first made of a class is the first tag of its name. None of
    /// a class or a tag the file writes another number of: which is which is not said there. With them, where the tree names each
    /// parameter an attribute sets, which it names by a <c>nameof</c> of its own; one it names by its name's text (<see cref="CSharpRazorTree.Set"/>) is on the
    /// line of the attribute.
    /// </summary>
    private (Dictionary<int, int> Tags, HashSet<int> Set) Tagged(CSharpRazorTree razor)
    {
        var of = razor.Tree;
        var set = new HashSet<int>();
        var calls = new Dictionary<string, int>(StringComparer.Ordinal);
        var components = new List<(string Name, int At, int Order)>();
        var begun = new Dictionary<string, int>(StringComparer.Ordinal);
        var open = new Stack<(string Tag, int Order)>();
        var helped = new List<(string Tag, int Order, int At)>();

        foreach (var call in of.GetRoot().DescendantNodes().OfType<InvocationExpressionSyntax>())
        {
            Work.Step();

            if (call.Expression is not MemberAccessExpressionSyntax access)
            {
                if (call is { Expression: IdentifierNameSyntax { Identifier.ValueText: "nameof" }, ArgumentList.Arguments: [{ Expression: MemberAccessExpressionSyntax parameter }] } && of.GetLineVisibility(call.SpanStart) != LineVisibility.Visible)
                {
                    set.Add(parameter.Name.SpanStart);
                }

                if (call.Expression is GenericNameSyntax { Identifier.ValueText: "CreateTagHelper" } made && open.TryPeek(out var tag) && made.TypeArgumentList.Arguments is [{ } helper])
                {
                    helped.Add((tag.Tag, tag.Order, Last(helper).SpanStart));
                }

                continue;
            }

            switch (access.Name)
            {
                case GenericNameSyntax { Identifier.ValueText: "OpenComponent", TypeArgumentList.Arguments: [{ } component] }:
                    components.Add((Last(component).Identifier.ValueText, Last(component).SpanStart, call.SpanStart));
                    break;

                case IdentifierNameSyntax { Identifier.ValueText: "Begin" } when call.ArgumentList.Arguments is [{ Expression: LiteralExpressionSyntax { Token.Value: string name } }, _, ..] && access.Expression.ToString().EndsWith("agHelperScopeManager", StringComparison.Ordinal):
                    begun[name] = begun.GetValueOrDefault(name) + 1;
                    open.Push((name, begun[name] - 1));
                    break;

                case IdentifierNameSyntax { Identifier.ValueText: "End" } when access.Expression.ToString().EndsWith("agHelperScopeManager", StringComparison.Ordinal):
                    open.TryPop(out _);
                    break;

                case SimpleNameSyntax { Identifier.ValueText: var method } when access.Expression.ToString().EndsWith("TypeInference", StringComparison.Ordinal):
                    calls.TryAdd(method, call.SpanStart);
                    break;
            }
        }

        var lines = new Dictionary<int, int>();
        var tagged = new Dictionary<int, RazorTag>();
        var byName = _read.Tags.ToLookup(tag => tag.Name[(tag.Name.LastIndexOf('.') + 1)..], StringComparer.Ordinal);

        // A component made in a method of the generator's is made where that method is called.
        foreach (var named in components.GroupBy(component => component.Name, StringComparer.Ordinal))
        {
            var written = byName[named.Key].ToList();
            var ordered = named.OrderBy(component => OrderOf(component.At, component.Order)).ToList();

            if (written.Count == ordered.Count)
            {
                foreach (var (component, tag) in ordered.Zip(written))
                {
                    lines[component.At] = tag.Line;
                    tagged[component.At] = tag;
                }
            }
        }

        var elements = _read.Tags.ToLookup(tag => tag.Name, tag => tag.Line, StringComparer.OrdinalIgnoreCase);

        foreach (var (tag, order, at) in helped)
        {
            if (elements[tag] is var written && written.Count() == begun[tag])
            {
                lines[at] = written.ElementAt(order);
            }
        }

        // A class is named by all its name, or by the last of it.
        foreach (var (at, line) in lines.ToList())
        {
            SyntaxNode? type = of.GetRoot().FindToken(at).Parent;

            while (type?.Parent is TypeSyntax around)
            {
                type = around;
            }

            lines[type?.SpanStart ?? at] = line;
        }

        foreach (var parameter in razor.Set)
        {
            Work.Step();

            if (tagged.TryGetValue(Last(parameter.Component).SpanStart, out var tag))
            {
                lines[parameter.At.SpanStart] = tag.LineOf(parameter.Name);
            }
        }

        return (lines, set);

        int OrderOf(int at, int order)
            => of.GetRoot().FindToken(at).Parent?.FirstAncestorOrSelf<MethodDeclarationSyntax>() is { Identifier.ValueText: var method } && calls.TryGetValue(method, out var called) ? called : order;

        static SimpleNameSyntax Last(TypeSyntax type) => type switch
        {
            QualifiedNameSyntax qualified => qualified.Right,
            AliasQualifiedNameSyntax alias => alias.Name,
            SimpleNameSyntax simple => simple,
            _ => type.DescendantNodesAndSelf().OfType<SimpleNameSyntax>().Last(),
        };
    }
}
