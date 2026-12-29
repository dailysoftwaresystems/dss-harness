using System.Globalization;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// The own code of each declaration of one C# file (<see cref="CodeOwnCode"/>), as the compiler's parser reads its tokens: a
/// member's every token but those of a lambda, a local function or a type declared in it, whose place it keeps; a type's head
/// alone. A comment, white space, where a line is broken or ends, a <c>#region</c>, a <c>#pragma</c> and a <c>#nullable</c>
/// are no token, and a literal is its value, however it is spelt. Nor is a condition, or what the parse leaves out by one: the
/// code told is what a build that defines what the parse did compiles, and no more. Each token is read once.
/// </summary>
/// <param name="declared">Each syntax that declares a node of the file, with the node's id, in the file's order.</param>
internal sealed class CSharpOwnCode(IReadOnlyList<(SyntaxNode Syntax, QualifiedName Id)> declared)
{
    private readonly HashSet<SyntaxNode> _declared = new(declared.Select(one => one.Syntax), ReferenceEqualityComparer.Instance);

    /// <summary>For each member of an enum that says no value, the last before it that says one, its value's code, and how many past it the member is.</summary>
    private readonly Dictionary<EnumMemberDeclarationSyntax, (string? From, int Past)> _counted = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<EnumDeclarationSyntax> _counting = new(ReferenceEqualityComparer.Instance);

    /// <summary>The own code of each node, by its id: the statements at a file's top one piece, in their order.</summary>
    public IReadOnlyDictionary<QualifiedName, string> Read()
        => declared.GroupBy(one => one.Id).ToDictionary(node => node.Key, node => node.First().Syntax is GlobalStatementSyntax
            ? CodeOwnCode.Of([Piece(node.SelectMany(one => Own(one.Syntax)))])
            : CodeOwnCode.Of(node.SelectMany(one => Pieces(one.Syntax))));

    /// <summary>The code of <paramref name="root"/> no declaration holds: its extern aliases.</summary>
    public static string Outside(CompilationUnitSyntax root)
        => root.Externs.SelectMany(alias => alias.DescendantTokens()).Select(Said).ToList() is { Count: > 0 } said ? CodeOwnCode.Piece(CodeOwnCode.Says, said) : string.Empty;

    /// <summary>
    /// The order of the members of each part of a type whose order is code (<see cref="CodeOrder"/>): its static fields and
    /// properties given a value, which are given it in that order as the type is first used; a value's, as one is made;
    /// and what a record prints.
    /// </summary>
    public IReadOnlyList<CodeOrder> Orders()
    {
        var ids = declared.Where(one => one.Syntax is TypeDeclarationSyntax).ToDictionary(one => one.Syntax, one => one.Id, (IEqualityComparer<SyntaxNode>)ReferenceEqualityComparer.Instance);
        var orders = new Dictionary<(SyntaxNode Type, char Part), List<(string Id, bool Reads)>>();

        foreach (var (syntax, id) in declared)
        {
            Work.Step();

            var (member, value) = syntax switch
            {
                VariableDeclaratorSyntax { Parent.Parent: BaseFieldDeclarationSyntax field } variable => ((MemberDeclarationSyntax)field, variable.Initializer),
                PropertyDeclarationSyntax property => (property, property.Initializer),
                _ => (null, null),
            };

            if (member?.Parent is not TypeDeclarationSyntax type || !ids.ContainsKey(type) || member.Modifiers.Any(SyntaxKind.ConstKeyword))
            {
                continue;
            }

            var shared = member.Modifiers.Any(SyntaxKind.StaticKeyword);

            if (type is RecordDeclarationSyntax && !shared && IsPrinted(member))
            {
                Add(type, CodeOrder.Printed, (id.Whole(), true));
            }

            if (value is not null)
            {
                Add(type, shared ? CodeOrder.Static : CodeOrder.Making, (id.Whole(), Reads(value)));
            }
        }

        return [.. orders.Where(order => order.Value.Count > 1 || order.Key.Part == CodeOrder.Static).Select(order => new CodeOrder(ids[order.Key.Type], string.Empty, order.Key.Part, order.Value))];

        void Add(SyntaxNode type, char part, (string Id, bool Reads) member)
            => (orders.TryGetValue((type, part), out var held) ? held : orders[(type, part)] = []).Add(member);

        // As its compiler prints a record: each public field, and each public property it can read and that overrides none.
        static bool IsPrinted(MemberDeclarationSyntax member)
            => member.Modifiers.Any(SyntaxKind.PublicKeyword) && !member.Modifiers.Any(SyntaxKind.OverrideKeyword)
                && (member is FieldDeclarationSyntax or PropertyDeclarationSyntax { ExpressionBody: not null }
                    || (member is PropertyDeclarationSyntax { AccessorList.Accessors: var accessors } && accessors.Any(accessor => accessor.IsKind(SyntaxKind.GetAccessorDeclaration))));

        // A value written of literals alone is the same wherever it is given.
        static bool Reads(EqualsValueClauseSyntax value) => value.DescendantTokens().Any(token => token.IsKind(SyntaxKind.IdentifierToken) || token.IsKind(SyntaxKind.NewKeyword));
    }

    /// <summary>
    /// How a value of <paramref name="type"/> lies in memory (<see cref="CodeOwnCode.Lies"/>): each field, and each property and
    /// parameter that is one, by its attributes, its type and its name - in their order as they are written, and in none where an
    /// attribute says each one's place or leaves it to the runtime. None of a class, whose fields' places no code asks, but one laid out by an attribute.
    /// </summary>
    private static IEnumerable<string> Layout(TypeDeclarationSyntax type)
    {
        var said = type.AttributeLists.SelectMany(list => list.Attributes)
            .Where(attribute => (attribute.Name is QualifiedNameSyntax named ? named.Right : attribute.Name) is SimpleNameSyntax { Identifier.ValueText: "StructLayout" or "StructLayoutAttribute" })
            .SelectMany(attribute => attribute.ArgumentList?.DescendantTokens() ?? []).Select(token => token.ValueText).ToHashSet(StringComparer.Ordinal);
        var value = type is StructDeclarationSyntax || type.IsKind(SyntaxKind.RecordStructDeclaration);

        if (!value && !said.Contains("Sequential") && !said.Contains("Explicit"))
        {
            return [];
        }

        // A struct's own parameter is a field where a member reads it, and a record's always.
        var parameters = value ? type.ParameterList?.Parameters.Select(parameter => Lying(parameter.AttributeLists, parameter.Type, [parameter.Identifier])) : null;
        var fields = (parameters ?? []).Concat(type.Members.Where(member => !member.Modifiers.Any(SyntaxKind.StaticKeyword) && !member.Modifiers.Any(SyntaxKind.ConstKeyword)).SelectMany(member => member switch
        {
            BaseFieldDeclarationSyntax field => field.Declaration.Variables.Select(variable => Lying(field.AttributeLists, field.Declaration.Type, [variable.Identifier, .. variable.ArgumentList?.DescendantTokens() ?? []])),
            PropertyDeclarationSyntax { AccessorList.Accessors: var accessors } property when accessors.All(accessor => accessor is { Body: null, ExpressionBody: null }) || accessors.Any(accessor => accessor.DescendantTokens().Any(token => token.IsKind(SyntaxKind.FieldKeyword)))
                => [Lying(property.AttributeLists, property.Type, [property.Identifier])],
            _ => Enumerable.Empty<IReadOnlyList<string>>(),
        })).ToList();

        return fields.Count == 0 ? []
            : said.Contains("Auto") || said.Contains("Explicit") ? fields.Select(field => CodeOwnCode.Piece(CodeOwnCode.Lies, field))
            : [CodeOwnCode.Piece(CodeOwnCode.Lies, fields.SelectMany(field => field))];

        static IReadOnlyList<string> Lying(SyntaxList<AttributeListSyntax> attributes, TypeSyntax? held, IEnumerable<SyntaxToken> name)
            => [.. attributes.SelectMany(list => list.DescendantTokens()).Concat(held?.DescendantTokens() ?? []).Concat(name).Select(Said), ";"];
    }

    private IEnumerable<string> Pieces(SyntaxNode syntax) => syntax switch
    {
        BaseNamespaceDeclarationSyntax => [],
        TypeDeclarationSyntax type => Head(type).Concat(Layout(type)),
        BaseTypeDeclarationSyntax type => Head(type),
        MemberDeclarationSyntax { Parent: ExtensionBlockDeclarationSyntax block } member => [Piece(Own(member)), Extended(block)],
        VariableDeclaratorSyntax { Parent: VariableDeclarationSyntax { Parent: BaseFieldDeclarationSyntax field } declaration } variable
            => [
                Piece(field.AttributeLists.SelectMany(list => list.DescendantTokens()).Concat(field.Modifiers).Concat(declaration.Type.DescendantTokens()).Select(Said).Concat(Own(variable))),
                .. Initialized(variable.Initializer, field.Modifiers),
            ],
        PropertyDeclarationSyntax property => [Piece(Own(property)), .. Initialized(property.Initializer, property.Modifiers)],
        EnumMemberDeclarationSyntax { Parent: EnumDeclarationSyntax holder } constant => [Piece(constant.EqualsValue is null ? [.. Own(constant), .. Counted(holder, constant)] : Own(constant))],

        // The Deconstruct the compiler makes of a record's parameters reads each by its name and its type, and no more.
        ParameterListSyntax { Parent: TypeDeclarationSyntax } parameters => [Piece(parameters.Parameters.SelectMany(parameter => (parameter.Type?.DescendantTokens() ?? []).Append(parameter.Identifier)).Select(Said))],
        _ => [Piece(Own(syntax))],
    };

    /// <summary>What a field or a property is made with, which runs as its type's value is made: none of a constant or a static one, which is no more than what reads it holds.</summary>
    private IEnumerable<string> Initialized(EqualsValueClauseSyntax? initializer, SyntaxTokenList modifiers)
        => initializer is null || modifiers.Any(SyntaxKind.ConstKeyword) || modifiers.Any(SyntaxKind.StaticKeyword) ? [] : [CodeOwnCode.Piece(CodeOwnCode.Makes, Own(initializer))];

    /// <summary>What an extension block says of each of its members: its receiver, its type parameters and their constraints.</summary>
    private string Extended(TypeDeclarationSyntax block)
        => _extended.TryGetValue(block, out var said) ? said : _extended[block] = Piece(block.ChildNodesAndTokens().Where(child => child.AsNode() is not MemberDeclarationSyntax)
            .SelectMany(child => child.IsToken ? [child.AsToken()] : child.AsNode()!.DescendantTokens()).Select(Said));

    private readonly Dictionary<TypeDeclarationSyntax, string> _extended = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// A type's head: each attribute, each modifier but <c>partial</c>, its kind, type parameters, each base and constraint a
    /// piece of its own; and, apart, what runs as a value is made - its primary constructor and what that gives its base's.
    /// </summary>
    private IEnumerable<string> Head(BaseTypeDeclarationSyntax type)
    {
        foreach (var attribute in type.AttributeLists.SelectMany(list => list.Attributes))
        {
            yield return Piece(attribute.DescendantTokens().Select(Said));
        }

        foreach (var modifier in type.Modifiers.Where(modifier => !modifier.IsKind(SyntaxKind.PartialKeyword)))
        {
            yield return Piece([modifier.Text]);
        }

        yield return Piece([type switch
        {
            RecordDeclarationSyntax record => $"record {(record.ClassOrStructKeyword.IsKind(SyntaxKind.StructKeyword) ? "struct" : "class")}",
            TypeDeclarationSyntax other => other.Keyword.Text,
            _ => "enum",
        }]);

        foreach (var inherited in type.BaseList?.Types ?? default)
        {
            yield return Piece(inherited.Type.DescendantTokens().Select(Said).Prepend(":"));

            if (inherited is PrimaryConstructorBaseTypeSyntax made)
            {
                yield return CodeOwnCode.Piece(CodeOwnCode.Makes, made.ArgumentList.DescendantTokens().Select(Said));
            }
        }

        if (type is TypeDeclarationSyntax whole)
        {
            if (whole.TypeParameterList is { } parameters)
            {
                yield return Piece(parameters.DescendantTokens().Select(Said));
            }

            foreach (var constraint in whole.ConstraintClauses)
            {
                yield return Piece(constraint.DescendantTokens().Select(Said));
            }

            if (whole.ParameterList is { } given)
            {
                yield return CodeOwnCode.Piece(CodeOwnCode.Makes, given.DescendantTokens().Select(Said));
            }
        }
    }

    /// <summary>How a member of an enum that says no value counts to its own: from the last before it that says one, or from none.</summary>
    private IEnumerable<string> Counted(EnumDeclarationSyntax holder, EnumMemberDeclarationSyntax constant)
    {
        if (_counting.Add(holder))
        {
            var (from, past) = ((string?)null, 0);

            foreach (var member in holder.Members)
            {
                Work.Step();
                (from, past) = member.EqualsValue is { } value ? (Piece(value.DescendantTokens().Select(Said)), 0) : (from, past + 1);
                _counted[member] = (from, past);
            }
        }

        var counted = _counted[constant];
        return [counted.From ?? string.Empty, string.Create(CultureInfo.InvariantCulture, $"+{counted.Past}")];
    }

    private static string Piece(IEnumerable<string> tokens) => CodeOwnCode.Piece(CodeOwnCode.Says, tokens);

    /// <summary>The tokens of <paramref name="syntax"/> that are its own: a node declared in it is where it stands, and no more.</summary>
    private IEnumerable<string> Own(SyntaxNode syntax)
    {
        foreach (var child in syntax.DescendantNodesAndTokens(node => node == syntax || !_declared.Contains(node)))
        {
            Work.Step();

            if (child.AsNode() is { } inner)
            {
                if (_declared.Contains(inner))
                {
                    yield return "\u0001";
                }

                continue;
            }

            yield return Said(child.AsToken());
        }
    }

    /// <summary>What a token says: a literal its value and its type, whatever its spelling; any other its text.</summary>
    internal static string Said(SyntaxToken token) => token.Kind() switch
    {
        SyntaxKind.StringLiteralToken or SyntaxKind.SingleLineRawStringLiteralToken or SyntaxKind.MultiLineRawStringLiteralToken => $"\"{CodeTokens.Broken(token.ValueText)}",
        SyntaxKind.Utf8StringLiteralToken or SyntaxKind.Utf8SingleLineRawStringLiteralToken or SyntaxKind.Utf8MultiLineRawStringLiteralToken => $"u8\"{CodeTokens.Broken(token.ValueText)}",
        SyntaxKind.InterpolatedStringTextToken => $"$\"{CodeTokens.Broken(token.ValueText)}",
        SyntaxKind.InterpolatedStringStartToken or SyntaxKind.InterpolatedVerbatimStringStartToken or SyntaxKind.InterpolatedSingleLineRawStringStartToken or SyntaxKind.InterpolatedMultiLineRawStringStartToken => "$\"",
        SyntaxKind.InterpolatedStringEndToken or SyntaxKind.InterpolatedRawStringEndToken => "\"$",
        SyntaxKind.CharacterLiteralToken => $"'{token.ValueText}",
        SyntaxKind.NumericLiteralToken => $"{token.Value?.GetType().Name} {token.ValueText}",
        _ => token.Text,
    };
}
