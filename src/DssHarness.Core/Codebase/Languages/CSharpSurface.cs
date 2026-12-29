using System.Collections.Frozen;
using System.Text;
using DssHarness.Core.FileSystem;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// What one C# file, as its compiler's parser read it for one build, shows the other files bound with it
/// (<see cref="ExtractSurface"/>), and what it asks of them. Shown is each declaration but the code inside bodies - with what
/// of such code a binding of another file reads: whether a member is given a value, a constant's and an enum's values,
/// whether a constructor hands its making on, and all the code of a class built on another, which a test framework's
/// attribute is read by. Asked is each name the file writes (<see cref="Written"/>), with each name C# looks up where the code
/// writes none (<see cref="Implied"/>): so a declaration that comes, goes or changes is met in every file that may bind to it,
/// never in too few. A step each token.
/// </summary>
internal sealed class CSharpSurface
{
    /// <summary>The name a type's instance constructors are held by.</summary>
    internal const string Constructor = ".ctor";

    /// <summary>The name a type's static constructor is held by.</summary>
    internal const string StaticConstructor = ".cctor";

    /// <summary>The name an indexer is held by.</summary>
    internal const string Indexer = "this[]";

    /// <summary>The name an operator or a conversion is held by: a conversion may be asked for anywhere, with no word of the code.</summary>
    internal const string Operator = "operator";

    /// <summary>What begins the name of an extension block's place, the digest of its receiver and a closing parenthesis after it.</summary>
    private const string Extension = "extension(";

    private const string Attribute = "Attribute";

    private static readonly string[] Awaited = ["GetAwaiter", "IsCompleted", "GetResult", "OnCompleted", "UnsafeOnCompleted"];
    private static readonly string[] Disposed = ["Dispose", "DisposeAsync", .. Awaited];
    private static readonly string[] Looped = ["GetEnumerator", "GetAsyncEnumerator", "MoveNext", "MoveNextAsync", "Current", .. Disposed];
    private static readonly string[] Indexed = [Indexer, "Length", "Count", "Slice"];
    private static readonly string[] Queried = ["Select", "SelectMany", "Where", "Join", "GroupJoin", "GroupBy", "OrderBy", "OrderByDescending", "ThenBy", "ThenByDescending", "Cast"];
    private static readonly string[] Interpolated = ["AppendLiteral", "AppendFormatted", "ToStringAndClear", WellKnownMemberNames.ObjectToString];
    private static readonly string[] Printed = [WellKnownMemberNames.ObjectToString];
    private static readonly string[] Collected = ["Add", "AddRange", "ToArray", "CopyTo", Builder, "Length", "Count", .. Looped];

    /// <summary>
    /// The names C# looks a member up by where the code writes none of them, by the syntax that has it look: the one list of
    /// them. What is looked up by no name at all - a conversion, an operator, the method a collection's own attribute names - is
    /// met otherwise (<see cref="CSharpReach"/>), and so is a constructor of a type the code does not name, but where another
    /// type decides which is taken: that is asked for by the name it is held by.
    /// </summary>
    private static readonly FrozenDictionary<SyntaxKind, string[]> Implied = new Dictionary<SyntaxKind, string[]>
    {
        [SyntaxKind.ForEachStatement] = Looped,
        [SyntaxKind.ForEachVariableStatement] = [.. Looped, Deconstruct],
        [SyntaxKind.AwaitExpression] = Awaited,
        [SyntaxKind.UsingStatement] = Disposed,
        [SyntaxKind.LockStatement] = ["EnterScope", "Dispose"],
        [SyntaxKind.FixedStatement] = ["GetPinnableReference"],
        [SyntaxKind.QueryExpression] = Queried,
        [SyntaxKind.CollectionInitializerExpression] = ["Add"],
        [SyntaxKind.ComplexElementInitializerExpression] = ["Add"],
        [SyntaxKind.CollectionExpression] = Collected,
        [SyntaxKind.SpreadElement] = Looped,
        [SyntaxKind.ElementAccessExpression] = Indexed,
        [SyntaxKind.ElementBindingExpression] = Indexed,
        [SyntaxKind.ImplicitElementAccess] = Indexed,
        [SyntaxKind.RangeExpression] = Indexed,
        [SyntaxKind.IndexExpression] = Indexed,
        [SyntaxKind.ListPattern] = Indexed,
        [SyntaxKind.SlicePattern] = Indexed,
        [SyntaxKind.PositionalPatternClause] = [Deconstruct],
        [SyntaxKind.ParenthesizedVariableDesignation] = [Deconstruct],
        [SyntaxKind.InterpolatedStringExpression] = Interpolated,
        [SyntaxKind.AddExpression] = Printed,
        [SyntaxKind.AddAssignmentExpression] = Printed,
        [SyntaxKind.ImplicitObjectCreationExpression] = [Constructor],
        [SyntaxKind.BaseConstructorInitializer] = [Constructor],
        [SyntaxKind.ThisConstructorInitializer] = [Constructor],
    }.ToFrozenDictionary();

    private static readonly FrozenSet<string> LookedUp = Implied.Values.SelectMany(names => names).Concat(Disposed).Append(Deconstruct).ToFrozenSet(StringComparer.Ordinal);

    /// <summary>The name a collection expression looks the method that makes its type up by, for each a type's own attribute gives (<see cref="Builders"/>).</summary>
    internal const string Builder = "Create";

    /// <summary>The name a value is taken apart by.</summary>
    private const string Deconstruct = WellKnownMemberNames.DeconstructMethodName;

    private readonly List<Declared> _declared = [];
    private readonly Dictionary<string, HashSet<string>> _aliases = new(StringComparer.Ordinal);
    private readonly Dictionary<string, IReadOnlyList<string>> _globalAliases = new(StringComparer.Ordinal);
    private readonly HashSet<string> _usings = new(StringComparer.Ordinal);
    private readonly HashSet<string> _builders = new(StringComparer.Ordinal);
    private readonly SyntaxTree _tree;
    private readonly CSharpMeaning? _meaning;
    private readonly Func<int, int>? _placed;
    private readonly HashSet<string> _texts = new(StringComparer.Ordinal);
    private readonly HashSet<string> _tried = new(StringComparer.Ordinal);
    private readonly HashSet<string> _triedAlone = new(StringComparer.Ordinal);
    private readonly Dictionary<string, CSharpQuestions> _putting = new(StringComparer.Ordinal);
    private CSharpQuestions _puts;
    private bool _cites;
    private HashSet<string>? _written;

    /// <summary>Reads what <paramref name="root"/> shows.</summary>
    /// <param name="root">The file as the compiler's parser read it for one build.</param>
    /// <param name="meaning">What its names mean to that build's compiler, by which each declaration is shown with that: so its rows are those a graph holds. Null where the names it writes are asked for alone.</param>
    /// <param name="placed">Where in its file what begins at a place of the root is, of a tree a generator wrote of another file (<see cref="CSharpSourced.KeysOf"/>); null where the tree is the file's own text.</param>
    public CSharpSurface(CompilationUnitSyntax root, CSharpMeaning? meaning = null, Func<int, int>? placed = null)
    {
        ArgumentNullException.ThrowIfNull(root);

        _placed = placed;

        _tree = root.SyntaxTree;
        _meaning = meaning;
        Whole(root);

        // Each namespace and type with what it is declared in, by a stack of its own: code nests as deep as it is written.
        // A member of an extension block is written with what the block's receiver is.
        var open = new Stack<(MemberDeclarationSyntax Node, string In, Shown? Of)>();
        Push(root.Members, string.Empty);

        while (open.TryPop(out var at))
        {
            Work.Step();
            var within = at.In;

            switch (at.Node)
            {
                case BaseNamespaceDeclarationSyntax space:
                    foreach (var name in space.Name.DescendantTokens().Where(token => token.IsKind(SyntaxKind.IdentifierToken)))
                    {
                        _declared.Add(new Declared(ExtractSurfaceKinds.Space, within, name.ValueText, space.SpanStart, Shown.Nothing));
                        within = Under(within, name.ValueText);
                    }

                    Usings(space.Usings);
                    Push(space.Members, within);
                    break;

                case ExtensionBlockDeclarationSyntax block:
                    // What the block says of its receiver is each of its members': each is named in it, so moves as it does, and as what it is written with does.
                    // It is named by its words alone, and what those mean is each member's to show.
                    var (named, receiver) = (new Shown(), Says());

                    foreach (var one in new[] { named, receiver })
                    {
                        one.Attributes(block.AttributeLists);
                        one.Types(block.TypeParameterList);
                        one.Parameters(block.ParameterList);
                        one.Types(block.ConstraintClauses);
                    }

                    Push(block.Members, Under(within, $"{Extension}{named.Digest})"), receiver);
                    break;

                case TypeDeclarationSyntax type:
                    Type(type, within);
                    Push(type.Members, Under(within, NameOf(type.Identifier, type.TypeParameterList)));
                    break;

                case EnumDeclarationSyntax values:
                    Enum(values, within);
                    break;

                case DelegateDeclarationSyntax made:
                    var says = Says();
                    says.Attributes(made.AttributeLists);
                    says.Tokens(made.Modifiers);
                    says.Token(made.DelegateKeyword);
                    says.Types(made.ReturnType);
                    says.Types(made.TypeParameterList);
                    says.Parameters(made.ParameterList);
                    says.Types(made.ConstraintClauses);
                    _declared.Add(new Declared(ExtractSurfaceKinds.Type, within, NameOf(made.Identifier, made.TypeParameterList), made.SpanStart, says));
                    break;

                case GlobalStatementSyntax:
                    break;

                case var member:
                    Member(member, within, at.Of);
                    break;
            }
        }

        void Push(SyntaxList<MemberDeclarationSyntax> members, string within, Shown? of = null)
        {
            for (var next = members.Count - 1; next >= 0; next--)
            {
                open.Push((members[next], within, of));
            }
        }
    }

    /// <summary>What <paramref name="root"/> shows, with every name the file writes (<see cref="Written"/>) read now and not as it is first asked, so that files are read whole side by side.</summary>
    /// <param name="root">The file as the compiler's parser read it for one build.</param>
    public static CSharpSurface ReadWhole(CompilationUnitSyntax root)
    {
        var surface = new CSharpSurface(root);
        surface._written = surface.Writes();
        return surface;
    }

    /// <summary>Each declaration, in the file's order.</summary>
    public IReadOnlyList<Declared> Declarations => _declared;

    /// <summary>Each declaration as a row of the file's surface.</summary>
    public IReadOnlyList<ExtractSurfaceRow> Rows => [.. _declared.Select(one => new ExtractSurfaceRow(one.Kind, one.In, one.Name, one.Shown.Digest, _placed?.Invoke(one.At) ?? one.At) { But = one.But?.Digest })];

    /// <summary>The names the file's own using directives write, whose namespaces and types every name of it may be met in.</summary>
    public IReadOnlySet<string> UsingNames => _usings;

    /// <summary>Each name an attribute of a type of the file gives the method a collection expression makes the type by.</summary>
    public IReadOnlySet<string> Builders => _builders;

    /// <summary>The aliases the file's own using directives make, each with the names what it stands for is written by.</summary>
    public IReadOnlyDictionary<string, HashSet<string>> Aliases => _aliases;

    /// <summary>Of <see cref="Aliases"/>, those every file of the project may write: with no word there of what they stand for.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> GlobalAliases => _globalAliases;

    /// <summary>
    /// Every name the file writes, in its code and its documentation comments, with each C# looks up where it writes none
    /// (<see cref="Implied"/>), an attribute's with and without its ending, and each word of a text an attribute is given: a
    /// test framework finds a member by one.
    /// </summary>
    public IReadOnlySet<string> Written => _written ??= Writes();

    /// <summary>Of the names <see cref="Written"/> holds, those the file writes in a text an attribute is given: by each a test framework finds a member the compiler binds nothing to.</summary>
    public IReadOnlySet<string> Texts
    {
        get
        {
            _written ??= Writes();
            return _texts;
        }
    }

    /// <summary>Whether an attribute's argument is written by a name, which may stand for a text of another file: of what <see cref="Texts"/> does not say.</summary>
    public bool Cites
    {
        get
        {
            _written ??= Writes();
            return _cites;
        }
    }

    /// <summary>
    /// Of the names <see cref="Written"/> holds, those the file writes in code the compiler binds more than once, for each type what it is given may be of - a lambda's whose parameters
    /// say no type, a query's -, taking the one that fits: what it bound a name to there where it did not take it, no binding says. So are the members given to a value made of no type
    /// written (<c>new() { Member = ... }</c>) in any function given as a value or a query, whatever its parameters say: for each type it may give back, that is another's.
    /// </summary>
    public IReadOnlySet<string> Tried
    {
        get
        {
            _written ??= Writes();
            return _tried;
        }
    }

    /// <summary>
    /// Of the names <see cref="Written"/> holds, those the file writes in such code before a dot, on nothing: a type, a namespace, a local, or a member its own type or a using directive has at hand
    /// - never one of a value.
    /// </summary>
    public IReadOnlySet<string> TriedAlone
    {
        get
        {
            _written ??= Writes();
            return _triedAlone;
        }
    }

    /// <summary>The questions the file's own code puts by how it is written, and by what no other file can call (<see cref="CSharpQuestions"/>, <see cref="CSharpQuestionsAsked.IsOfItsFile"/>): what answers one decides a binding of it, and its last binding need not say what was asked.</summary>
    public CSharpQuestions Puts
    {
        get
        {
            _written ??= Writes();
            return _puts;
        }
    }

    /// <summary>The questions a declaration of the file that others may call has put by whatever file writes its name, each by that name.</summary>
    public IReadOnlyDictionary<string, CSharpQuestions> Putting
    {
        get
        {
            _written ??= Writes();
            return _putting;
        }
    }

    /// <summary>The names C# looks a member up by at a place of the syntax <paramref name="kind"/>, which writes none of them (<see cref="Implied"/>).</summary>
    internal static IReadOnlyList<string> ImpliedBy(SyntaxKind kind) => Implied.GetValueOrDefault(kind) ?? [];

    /// <summary>Whether C# looks a member of the name <paramref name="name"/> up where the code writes none (<see cref="Implied"/>).</summary>
    internal static bool IsLookedUp(string name) => LookedUp.Contains(name);

    /// <summary>
    /// Whether each place that has C# look a member of the name <paramref name="name"/> up writes the name, takes a value apart, puts one in a text or is a query's clause: the compiler says of each what it is bound to
    /// (<see cref="CSharpUntouched"/>).
    /// </summary>
    internal static bool IsToldByPlaces(string name) => name is not (Constructor or StaticConstructor or Indexer or Operator) && (name is Deconstruct or WellKnownMemberNames.ObjectToString || IsQueried(name) || (!IsLookedUp(name) && !IsCollecting(name)));

    /// <summary>Whether a query's clause has C# look a member of the name <paramref name="name"/> up.</summary>
    internal static bool IsQueried(string name) => Queried.Contains(name, StringComparer.Ordinal);

    /// <summary>Whether C# looks a member of the name <paramref name="name"/> up to make a collection.</summary>
    internal static bool IsCollecting(string name) => Collected.Contains(name, StringComparer.Ordinal);

    /// <summary>Whether, of those, C# takes an extension's too.</summary>
    internal static bool IsCollectingExtended(string name) => name is "Add" or "GetEnumerator";

    /// <summary>The simple name of a type whose row is named <paramref name="name"/>: without how many type parameters it takes.</summary>
    internal static string Simple(string name) => name.IndexOf('`', StringComparison.Ordinal) is >= 0 and var at ? name[..at] : name;

    /// <summary>Whether <paramref name="place"/>, what a declaration is in, is an extension block, which declares no type.</summary>
    internal static bool IsExtension(string place) => place.EndsWith(')') && place.Contains(Extension, StringComparison.Ordinal);

    /// <summary>The type a member in <paramref name="place"/> is of: the one an extension block stands in, else <paramref name="place"/> itself.</summary>
    internal static string Outer(string place) => IsExtension(place) ? place[..Math.Max(0, place.LastIndexOf(Extension, StringComparison.Ordinal) - 1)] : place;

    /// <summary>The whole name of <paramref name="type"/>, as the row of its declaration spells it (<see cref="ExtractSurfaceRow.Whole"/>).</summary>
    internal static string WholeOf(INamedTypeSymbol type)
    {
        var names = new Stack<string>();

        for (INamespaceOrTypeSymbol? at = type.OriginalDefinition; at is not null and not INamespaceSymbol { IsGlobalNamespace: true }; at = (INamespaceOrTypeSymbol?)at.ContainingType ?? at.ContainingNamespace)
        {
            Work.Step();
            names.Push(at is INamedTypeSymbol { Arity: > 0 } generic ? string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{generic.Name}`{generic.Arity}") : at.Name);
        }

        return string.Join('.', names);
    }

    /// <summary>Each name an attribute written <paramref name="name"/> may be of, or a class so named be written by as one.</summary>
    internal static IEnumerable<string> AttributeNames(string name)
        => name.Length > Attribute.Length && name.EndsWith(Attribute, StringComparison.Ordinal) ? [name, name[..^Attribute.Length]] : [name, name + Attribute];

    private static string Under(string place, string name) => place.Length == 0 ? name : $"{place}.{name}";

    private static string NameOf(SyntaxToken identifier, TypeParameterListSyntax? parameters)
        => parameters is null ? identifier.ValueText : string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{identifier.ValueText}`{parameters.Parameters.Count}");

    /// <summary>What the file says of its whole project: nothing, and no declaration, where it says none of it.</summary>
    private void Whole(CompilationUnitSyntax root)
    {
        Usings(root.Usings);

        var given = root.Usings.Where(each => each.GlobalKeyword.IsKind(SyntaxKind.GlobalKeyword)).ToList();
        var top = root.Members.Any(member => member is GlobalStatementSyntax);

        if (given.Count == 0 && root.AttributeLists.Count == 0 && !top)
        {
            return;
        }

        var says = Says();

        foreach (var each in given)
        {
            says.Types(each);
        }

        says.Attributes(root.AttributeLists);
        says.Mark(top ? "top" : "none");
        _declared.Add(new Declared(ExtractSurfaceKinds.Project, string.Empty, string.Empty, 0, says));
    }

    private void Usings(SyntaxList<UsingDirectiveSyntax> usings)
    {
        foreach (var given in usings)
        {
            Work.Step();
            var names = given.NamespaceOrType.DescendantTokens().Where(token => token.IsKind(SyntaxKind.IdentifierToken)).Select(token => token.ValueText).ToList();

            if (given.Alias is { Name.Identifier.ValueText: var alias })
            {
                (_aliases.TryGetValue(alias, out var held) ? held : _aliases[alias] = new HashSet<string>(StringComparer.Ordinal)).UnionWith(names);

                if (given.GlobalKeyword.IsKind(SyntaxKind.GlobalKeyword))
                {
                    _globalAliases[alias] = names;
                }
            }
            else
            {
                _usings.UnionWith(names);
            }
        }
    }

    private void Type(TypeDeclarationSyntax type, string within)
    {
        var name = NameOf(type.Identifier, type.TypeParameterList);
        var says = Says();
        says.Tokens(type.Modifiers.Where(modifier => !modifier.IsKind(SyntaxKind.PartialKeyword)));
        says.Token(type.Keyword);
        says.Token((type as RecordDeclarationSyntax)?.ClassOrStructKeyword ?? default);
        says.Types(type.TypeParameterList);
        _declared.Add(new Declared(ExtractSurfaceKinds.Type, within, name, type.SpanStart, says));
        Makes(type, type.TypeParameterList, within, name);

        if (type.AttributeLists.Count > 0 || type.BaseList is not null || type.ConstraintClauses.Count > 0)
        {
            foreach (var attribute in type.AttributeLists.SelectMany(list => list.Attributes).Where(attribute => AttributeNames(LastOf(attribute.Name)).Contains("CollectionBuilder")))
            {
                foreach (var token in attribute.ArgumentList?.DescendantTokens() ?? [])
                {
                    Work.Step();
                    _builders.UnionWith(Words(token.ValueText));
                }
            }

            var head = Says();
            head.Attributes(type.AttributeLists);

            foreach (var on in type.BaseList?.Types ?? default)
            {
                head.Types(on.Type);
            }

            head.Types(type.ConstraintClauses);
            _declared.Add(new Declared(ExtractSurfaceKinds.Head, within, name, type.SpanStart, head));
        }

        if (type is { BaseList: not null } and (ClassDeclarationSyntax or RecordDeclarationSyntax))
        {
            _declared.Add(new Declared(ExtractSurfaceKinds.Code, within, name, type.SpanStart, Coded(type)));
        }

        if (type is StructDeclarationSyntax or RecordDeclarationSyntax { ClassOrStructKeyword.RawKind: (int)SyntaxKind.StructKeyword })
        {
            _declared.Add(new Declared(ExtractSurfaceKinds.Storage, within, name, type.SpanStart, Stored(type)));
        }

        var place = Under(within, name);
        Required(type, place);

        if (type.ParameterList is not { } given)
        {
            return;
        }

        var made = Says();
        made.Parameters(given);
        _declared.Add(new Declared(ExtractSurfaceKinds.Member, place, Constructor, type.SpanStart, made));

        // A record's parameters are its properties, and what it is taken apart by.
        if (type is RecordDeclarationSyntax)
        {
            _declared.Add(new Declared(ExtractSurfaceKinds.Member, place, Deconstruct, given.SpanStart, made));

            foreach (var parameter in given.Parameters)
            {
                var one = Says();
                one.Parameter(parameter);
                _declared.Add(new Declared(ExtractSurfaceKinds.Member, place, parameter.Identifier.ValueText, parameter.SpanStart, one));
            }
        }
    }

    /// <summary>The members <paramref name="type"/> has whatever makes a value of it give, as this part of it says: with its constructors, for one that gives them not makes none, though it names no such member.</summary>
    private void Required(TypeDeclarationSyntax type, string place)
    {
        Shown? says = null;

        foreach (var member in type.Members)
        {
            Work.Step();

            if (!member.Modifiers.Any(SyntaxKind.RequiredKeyword))
            {
                continue;
            }

            says ??= Says();

            foreach (var name in member switch
            {
                PropertyDeclarationSyntax property => [property.Identifier],
                BaseFieldDeclarationSyntax field => field.Declaration.Variables.Select(variable => variable.Identifier),
                _ => (IEnumerable<SyntaxToken>)[],
            })
            {
                says.Token(name);
            }
        }

        if (says is not null)
        {
            _declared.Add(new Declared(ExtractSurfaceKinds.Member, place, Constructor, type.SpanStart, says));
        }
    }

    private Shown Says() => new(_meaning);

    /// <summary>Which of <paramref name="parameters"/>, the type parameters of <paramref name="declaration"/>, are made, where any is or it answers another: named with it, so each of several of one name is one.</summary>
    private void Makes(MemberDeclarationSyntax declaration, TypeParameterListSyntax? parameters, string within, string name)
    {
        if ((parameters is not null || declaration is TypeDeclarationSyntax) && _meaning?.Makes(declaration) is { } made)
        {
            _declared.Add(new Declared(ExtractSurfaceKinds.Makes, within, $"{name} {made}", declaration.SpanStart, Shown.Of(FileContentHash.OfText(made))));
        }
    }

    /// <summary>All the code of the class <paramref name="type"/>: with what its names mean where it is an attribute's, which alone is read by another file's binding.</summary>
    private Shown Coded(TypeDeclarationSyntax type)
    {
        var code = FileContentHash.OfText(_tree.GetText().ToString(type.Span));

        if (_meaning?.IsAttribute(type) != true)
        {
            return Shown.Of(code);
        }

        var meant = new StringBuilder(code);
        _meaning.Say(type, meant);
        return Shown.Of(FileContentHash.OfText(meant.ToString()));
    }

    /// <summary>What each value of the structure <paramref name="type"/> holds, as this part of it says: the type of each - a parameter's where it is a record's, whose property it is, or where the code writes its name, which keeps it.</summary>
    private Shown Stored(TypeDeclarationSyntax type)
    {
        var says = Says();

        foreach (var member in type.Members)
        {
            Work.Step();

            if (member.Modifiers.Any(SyntaxKind.StaticKeyword) || member.Modifiers.Any(SyntaxKind.ConstKeyword))
            {
                continue;
            }

            if (member is BaseFieldDeclarationSyntax field)
            {
                says.Types(field.Declaration.Type);
            }
            else if (member is PropertyDeclarationSyntax { AccessorList.Accessors: var accessors } property
                && accessors.Any(accessor => (accessor.Body is null && accessor.ExpressionBody is null) || accessor.DescendantNodes().Any(node => node.IsKind(SyntaxKind.FieldExpression))))
            {
                says.Types(property.Type);
            }
        }

        if (type.ParameterList is { Parameters: { Count: > 0 } parameters })
        {
            var written = type is RecordDeclarationSyntax ? null
                : type.Members.SelectMany(member => member.DescendantTokens()).Where(token => token.IsKind(SyntaxKind.IdentifierToken)).Select(token => token.ValueText).ToHashSet(StringComparer.Ordinal);

            foreach (var parameter in parameters.Where(parameter => written?.Contains(parameter.Identifier.ValueText) != false))
            {
                says.Types(parameter.Type);
            }
        }

        return says;
    }

    private void Enum(EnumDeclarationSyntax values, string within)
    {
        var says = Says();
        says.Attributes(values.AttributeLists);
        says.Tokens(values.Modifiers);
        says.Token(values.EnumKeyword);
        says.Types(values.BaseList);
        _declared.Add(new Declared(ExtractSurfaceKinds.Type, within, values.Identifier.ValueText, values.SpanStart, says));

        // A member that says no value counts from those before it: each moves as any of them does.
        var all = Says();
        var place = Under(within, values.Identifier.ValueText);

        foreach (var member in values.Members)
        {
            all.Attributes(member.AttributeLists);
            all.Token(member.Identifier);
            all.Values(member.EqualsValue);
        }

        foreach (var member in values.Members)
        {
            _declared.Add(new Declared(ExtractSurfaceKinds.Member, place, member.Identifier.ValueText, member.SpanStart, all));
        }
    }

    private void Member(MemberDeclarationSyntax member, string place, Shown? of)
    {
        var says = Says();
        says.In(of);
        says.Attributes(member.AttributeLists);
        says.Tokens(member.Modifiers.Where(modifier => !modifier.IsKind(SyntaxKind.AsyncKeyword)));

        switch (member)
        {
            case MethodDeclarationSyntax method:
                says.Types(method.ReturnType);
                says.Types(method.ExplicitInterfaceSpecifier);
                says.Types(method.TypeParameterList);
                says.Parameters(method.ParameterList);
                says.Types(method.ConstraintClauses);
                says.Mark(method.Body is not null || method.ExpressionBody is not null ? "code" : "none");
                Add(method.Identifier.ValueText);
                Makes(method, method.TypeParameterList, place, method.Identifier.ValueText);
                break;

            case ConstructorDeclarationSyntax constructor:
                says.Parameters(constructor.ParameterList);
                says.Mark(constructor.Initializer?.ThisOrBaseKeyword.IsKind(SyntaxKind.ThisKeyword) == true ? "this" : "none");
                Add(constructor.Modifiers.Any(SyntaxKind.StaticKeyword) ? StaticConstructor : Constructor);
                break;

            case OperatorDeclarationSyntax operation:
                says.Types(operation.ReturnType);
                says.Types(operation.ExplicitInterfaceSpecifier);
                says.Token(operation.CheckedKeyword);
                says.Token(operation.OperatorToken);
                says.Parameters(operation.ParameterList);
                Add(Operator);
                break;

            case ConversionOperatorDeclarationSyntax conversion:
                says.Token(conversion.ImplicitOrExplicitKeyword);
                says.Types(conversion.ExplicitInterfaceSpecifier);
                says.Token(conversion.CheckedKeyword);
                says.Types(conversion.Type);
                says.Parameters(conversion.ParameterList);
                Add(Operator);
                break;

            case PropertyDeclarationSyntax property:
                var but = says.Copy();
                says.Types(property.Type);

                foreach (var one in new[] { says, but })
                {
                    one.Types(property.ExplicitInterfaceSpecifier);
                    one.Accessors(property.AccessorList, property.ExpressionBody);
                    one.Mark(property.Initializer is null ? "none" : "given");
                }

                Add(property.Identifier.ValueText, IsNamedAsItsType(property.Type, property.Identifier) ? null : but);
                break;

            case IndexerDeclarationSyntax indexer:
                says.Types(indexer.Type);
                says.Types(indexer.ExplicitInterfaceSpecifier);
                says.Parameters(indexer.ParameterList);
                says.Accessors(indexer.AccessorList, indexer.ExpressionBody);
                Add(Indexer);
                break;

            case EventDeclarationSyntax raised:
                says.Types(raised.Type);
                says.Types(raised.ExplicitInterfaceSpecifier);
                says.Accessors(raised.AccessorList, null);
                Add(raised.Identifier.ValueText);
                break;

            case BaseFieldDeclarationSyntax field:
                var beside = field is EventFieldDeclarationSyntax || field.Modifiers.Any(SyntaxKind.ConstKeyword) ? null : says.Copy();
                says.Types(field.Declaration.Type);
                says.Token((field as EventFieldDeclarationSyntax)?.EventKeyword ?? default);

                foreach (var variable in field.Declaration.Variables)
                {
                    var one = says.Copy();
                    one.Values(variable.ArgumentList);

                    if (field.Modifiers.Any(SyntaxKind.ConstKeyword))
                    {
                        one.Values(variable.Initializer);
                    }
                    else
                    {
                        one.Mark(variable.Initializer is null ? "none" : "given");
                    }

                    var rest = variable.ArgumentList is not null || IsNamedAsItsType(field.Declaration.Type, variable.Identifier) ? null : beside?.Copy();
                    rest?.Mark(variable.Initializer is null ? "none" : "given");
                    _declared.Add(new Declared(ExtractSurfaceKinds.Member, place, variable.Identifier.ValueText, variable.SpanStart, one) { But = rest });
                }

                break;

            case DestructorDeclarationSyntax:
                Add(WellKnownMemberNames.DestructorName);
                break;

            // A member half written, which no code can name: what it shows is all it says.
            default:
                says.Types(member);
                Add(string.Empty);
                break;
        }

        void Add(string name, Shown? but = null) => _declared.Add(new Declared(ExtractSurfaceKinds.Member, place, name, member.SpanStart, says)
        {
            But = but,
            Extends = IsExtension(place) || (member is MethodDeclarationSyntax { ParameterList.Parameters: [var first, ..] } && first.Modifiers.Any(SyntaxKind.ThisKeyword)),
        });
    }

    /// <summary>Whether <paramref name="type"/> writes the name <paramref name="member"/> has too: such a name may be bound to the type wherever it is written, by what the member's type is.</summary>
    private static bool IsNamedAsItsType(TypeSyntax type, SyntaxToken member) => type.DescendantTokens().Any(token => token.IsKind(SyntaxKind.IdentifierToken) && token.ValueText == member.ValueText);

    /// <summary>Whether <paramref name="name"/> begins a dotted name, on nothing: not where a pattern says members of a value by one.</summary>
    private static bool IsAlone(SyntaxToken name)
    {
        if (name.Parent is not IdentifierNameSyntax { Parent: MemberAccessExpressionSyntax access } written || access.Expression != written)
        {
            return false;
        }

        SyntaxNode? above = access;

        while (above is MemberAccessExpressionSyntax)
        {
            Work.Step();
            above = above.Parent;
        }

        return above is not BaseExpressionColonSyntax;
    }

    private HashSet<string> Writes()
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        var tried = 0;
        var given = 0;

        foreach (var child in _tree.GetRoot().DescendantNodesAndTokens(descendIntoTrivia: true))
        {
            Work.Step();

            if (child.AsNode() is not { } node)
            {
                if (child.IsKind(SyntaxKind.IdentifierToken))
                {
                    names.Add(child.AsToken().ValueText);

                    if (CSharpBases.IsPrinting(child.AsToken().ValueText))
                    {
                        names.Add(WellKnownMemberNames.ObjectToString);
                    }

                    if (child.SpanStart < tried)
                    {
                        (IsAlone(child.AsToken()) ? _triedAlone : _tried).Add(child.AsToken().ValueText);
                    }
                }

                continue;
            }

            if (Implied.TryGetValue(node.Kind(), out var implied))
            {
                names.UnionWith(implied);
            }

            if (node is QueryExpressionSyntax or SimpleLambdaExpressionSyntax || (node is ParenthesizedLambdaExpressionSyntax { ParameterList.Parameters: var parameters } && parameters.Any(parameter => parameter.Type is null)))
            {
                tried = Math.Max(tried, node.Span.End);
            }

            // Each clause of a query is given as a function is, whatever it writes.
            if (node is AnonymousFunctionExpressionSyntax or QueryExpressionSyntax)
            {
                given = Math.Max(given, node.Span.End);
            }

            switch (node)
            {
                case ImplicitObjectCreationExpressionSyntax made when node.SpanStart < given:
                    _puts |= CSharpQuestions.Made;
                    Given(made.Initializer);
                    break;

                case InterpolatedStringExpressionSyntax when node.SpanStart < given:
                    _puts |= CSharpQuestions.Handled;
                    break;

                case CollectionExpressionSyntax:
                    _puts |= CSharpQuestions.Collection;
                    break;

                case TypeParameterConstraintClauseSyntax clause:
                    foreach (var (name, put) in CSharpQuestionsAsked.By(clause))
                    {
                        Put(clause.Parent, name, put);
                    }

                    break;

                case ParameterSyntax parameter:
                    foreach (var name in CSharpQuestionsAsked.By(parameter))
                    {
                        Put(parameter.Parent?.Parent, name ?? string.Empty, CSharpQuestions.Params);
                    }

                    break;

                case LocalDeclarationStatementSyntax local when local.UsingKeyword.IsKind(SyntaxKind.UsingKeyword):
                    names.UnionWith(Disposed);
                    break;

                case AssignmentExpressionSyntax { Left: TupleExpressionSyntax }:
                    names.Add(Deconstruct);
                    break;

                case AttributeSyntax attribute:
                    names.UnionWith(AttributeNames(LastOf(attribute.Name)));

                    _cites |= attribute.ArgumentList?.Arguments.Any(argument => argument.Expression is not (LiteralExpressionSyntax or TypeOfExpressionSyntax or InvocationExpressionSyntax)) == true;

                    foreach (var token in (attribute.ArgumentList?.DescendantTokens() ?? []).Where(token => token.Value is string))
                    {
                        _texts.UnionWith(Words(token.ValueText));
                    }

                    break;
            }
        }

        names.UnionWith(_texts);
        return names;

        void Put(SyntaxNode? declared, string name, CSharpQuestions put)
        {
            if (CSharpQuestionsAsked.IsOfItsFile(declared))
            {
                _puts |= put;
            }
            else
            {
                _putting[name] = _putting.GetValueOrDefault(name) | put;
            }
        }

        // Each member an initializer gives, and each given one by one of its own: what is given is a value of its own.
        void Given(InitializerExpressionSyntax? initializer)
        {
            var open = new Stack<InitializerExpressionSyntax>(initializer is null ? [] : [initializer]);

            while (open.TryPop(out var at))
            {
                foreach (var member in at.Expressions.OfType<AssignmentExpressionSyntax>())
                {
                    Work.Step();

                    if (member.Left is IdentifierNameSyntax name)
                    {
                        _tried.Add(name.Identifier.ValueText);
                    }

                    if (member.Right is InitializerExpressionSyntax inner)
                    {
                        open.Push(inner);
                    }
                }
            }
        }
    }

    private static string LastOf(NameSyntax name) => name switch
    {
        QualifiedNameSyntax qualified => qualified.Right.Identifier.ValueText,
        AliasQualifiedNameSyntax aliased => aliased.Name.Identifier.ValueText,
        SimpleNameSyntax simple => simple.Identifier.ValueText,
        _ => string.Empty,
    };

    /// <summary>Each run of a name's characters of <paramref name="text"/>.</summary>
    internal static IEnumerable<string> Words(string text)
    {
        for (var at = 0; at < text.Length; at++)
        {
            var start = at;

            while (at < text.Length && SyntaxFacts.IsIdentifierPartCharacter(text[at]))
            {
                at++;
            }

            if (at > start)
            {
                yield return text[start..at];
            }
        }
    }

    /// <summary>One declaration of the file, with what it shows.</summary>
    /// <param name="Kind">What it is (<see cref="ExtractSurfaceKinds"/>).</param>
    /// <param name="In">What it is declared in, dotted.</param>
    /// <param name="Name">Its name.</param>
    /// <param name="At">Where it begins.</param>
    /// <param name="Shown">What it shows.</param>
    internal sealed record Declared(string Kind, string In, string Name, int At, Shown Shown)
    {
        /// <summary>Whether it is a member met on values of other types than the one it is in: an extension's.</summary>
        public bool Extends { get; init; }

        /// <summary>What a property or a field shows but its type (<see cref="ExtractSurfaceRow.But"/>); null of any other, and of one named as its type is.</summary>
        public Shown? But { get; init; }

        /// <summary>What makes it one with its row (<see cref="ExtractSurfaceRow.Key"/>).</summary>
        public (string Kind, string In, string Name) Key => (Kind, In, Name);
    }

    /// <summary>
    /// What a declaration shows: its digest - of its words and of what those mean -, and the names it writes there - of types (<see cref="TypeNames"/>), and of what a
    /// value it writes is made of (<see cref="ValueNames"/>), a constant or an attribute's argument - by which it moves as what
    /// it names does.
    /// </summary>
    /// <param name="meaning">What the names mean, which the digest holds with the words; null where the words alone are said.</param>
    internal sealed class Shown(CSharpMeaning? meaning = null)
    {
        private readonly StringBuilder _said = new();
        private readonly HashSet<string> _types = new(StringComparer.Ordinal);
        private readonly HashSet<string> _values = new(StringComparer.Ordinal);
        private string? _digest;

        /// <summary>What a declaration that shows its name alone shows.</summary>
        public static Shown Nothing { get; } = new();

        /// <summary>What code of the digest <paramref name="digest"/> shows.</summary>
        public static Shown Of(string digest) => new() { _digest = FileContentHash.HalfOf(digest) };

        /// <summary>The digest of all of it.</summary>
        public string Digest => _digest ??= FileContentHash.HalfOf(FileContentHash.OfText(_said.ToString()));

        /// <summary>Each name a type is written by.</summary>
        public IReadOnlySet<string> TypeNames => _types;

        /// <summary>Each name a value is written by.</summary>
        public IReadOnlySet<string> ValueNames => _values;

        /// <summary>The same again, to say more of.</summary>
        public Shown Copy()
        {
            var copy = new Shown(meaning);
            copy._said.Append(_said);
            copy._types.UnionWith(_types);
            copy._values.UnionWith(_values);
            return copy;
        }

        /// <summary>Is in what <paramref name="other"/> shows: written with each name it is, and otherwise where it is.</summary>
        public void In(Shown? other)
        {
            if (other is not null)
            {
                _types.UnionWith(other._types);
                _values.UnionWith(other._values);
                Mark(other.Digest);
            }
        }

        /// <summary>Says <paramref name="word"/>, none of the code's.</summary>
        public void Mark(string word) => _said.Append('\u0002').Append(word).Append('\0');

        /// <summary>Says <paramref name="token"/>, no name of anything else.</summary>
        public void Token(SyntaxToken token)
        {
            Work.Step();
            _said.Append(CSharpOwnCode.Said(token)).Append('\0');
        }

        /// <summary>Says each of <paramref name="tokens"/> as <see cref="Token"/> does.</summary>
        public void Tokens(IEnumerable<SyntaxToken> tokens)
        {
            foreach (var token in tokens)
            {
                Token(token);
            }

            _said.Append('\u0001');
        }

        /// <summary>Says <paramref name="node"/>, each name of it a type's or a namespace's; that it is none where it is null.</summary>
        public void Types(SyntaxNode? node) => Say(node, _types);

        /// <summary>Says each of <paramref name="nodes"/> as <see cref="Types(SyntaxNode?)"/> does.</summary>
        public void Types<T>(SyntaxList<T> nodes)
            where T : SyntaxNode
        {
            foreach (var node in nodes)
            {
                Types(node);
            }

            _said.Append('\u0001');
        }

        /// <summary>Says <paramref name="node"/>, each name of it one a value is made of.</summary>
        public void Values(SyntaxNode? node) => Say(node, _values);

        /// <summary>Says each attribute of <paramref name="lists"/>.</summary>
        public void Attributes(SyntaxList<AttributeListSyntax> lists)
        {
            foreach (var list in lists)
            {
                Token(list.Target?.Identifier ?? default);

                foreach (var attribute in list.Attributes)
                {
                    Types(attribute.Name);
                    _types.UnionWith(AttributeNames(LastOf(attribute.Name)));
                    Values(attribute.ArgumentList);
                }
            }

            _said.Append('\u0001');
        }

        /// <summary>Says each of <paramref name="parameters"/>.</summary>
        public void Parameters(BaseParameterListSyntax? parameters)
        {
            if (parameters is not null)
            {
                foreach (var parameter in parameters.Parameters)
                {
                    Parameter(parameter);
                }
            }

            _said.Append('\u0001');
        }

        /// <summary>Says <paramref name="parameter"/>: by its name too, which a call may give it by.</summary>
        public void Parameter(ParameterSyntax parameter)
        {
            Attributes(parameter.AttributeLists);
            Tokens(parameter.Modifiers);
            Types(parameter.Type);
            Token(parameter.Identifier);
            Values(parameter.Default);
        }

        /// <summary>Says which accessors a member has, and whether each has code: one whole expression a getter with code.</summary>
        public void Accessors(AccessorListSyntax? accessors, ArrowExpressionClauseSyntax? whole)
        {
            if (accessors is not null)
            {
                foreach (var accessor in accessors.Accessors)
                {
                    Attributes(accessor.AttributeLists);
                    Tokens(accessor.Modifiers);
                    Mark(accessor.Keyword.ValueText);
                    Mark(accessor.Body is not null || accessor.ExpressionBody is not null ? "code" : "none");
                }
            }

            if (whole is not null)
            {
                Attributes(default);
                Tokens([]);
                Mark("get");
                Mark("code");
            }

            _said.Append('\u0001');
        }

        private void Say(SyntaxNode? node, HashSet<string> names)
        {
            if (node is not null)
            {
                foreach (var token in node.DescendantTokens())
                {
                    Token(token);

                    if (token.IsKind(SyntaxKind.IdentifierToken))
                    {
                        names.Add(token.ValueText);
                    }
                }

                meaning?.Say(node, _said);
            }

            _said.Append('\u0001');
        }
    }
}
