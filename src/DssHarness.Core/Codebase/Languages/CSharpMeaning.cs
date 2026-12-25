using System.Globalization;
using System.Text;
using DssHarness.Core.FileSystem;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// What the names a declaration of one file is written with mean, by the compiler's own word: the type, the namespace or the member each is bound to, by the assembly it is of and its whole name, whatever
/// using directive, alias or nearer declaration brought it. Two readings of a declaration that write the same and mean the same are one declaration to every other file; one that writes the same and
/// means another is another. Where what is meant is declared is not said: that is no meaning.
/// </summary>
/// <param name="model">The file as one build's compiler binds it.</param>
/// <param name="attributes">Which classes are attributes', told once for every file asked of.</param>
internal sealed class CSharpMeaning(SemanticModel model, CSharpAttributeClasses attributes)
{
    private readonly Dictionary<ISymbol, string> _said = new(SymbolEqualityComparer.IncludeNullability);

    /// <summary>Whether <paramref name="type"/> is an attribute's class, whose own code a test framework's attribute is read by.</summary>
    public bool IsAttribute(TypeDeclarationSyntax type) => model.GetDeclaredSymbol(type) is INamedTypeSymbol declared && attributes.Holds(declared);

    /// <summary>Which type parameters of <paramref name="declaration"/>, a type or a method, are made, as its file shows it (<see cref="CSharpMakers.Shown"/>); null where none is.</summary>
    public string? Makes(MemberDeclarationSyntax declaration) => model.GetDeclaredSymbol(declaration) switch
    {
        IMethodSymbol method => CSharpMakers.Of(model.Compilation).Shown(method, method.TypeParameters),
        INamedTypeSymbol type => CSharpMakers.Of(model.Compilation).Shown(type, type.TypeParameters),
        _ => null,
    };

    /// <summary>
    /// Says to <paramref name="into"/> what each name of <paramref name="node"/> means, in their order. A name of a type is asked for once, whole: with all it is made with, which its own symbol holds.
    /// </summary>
    public void Say(SyntaxNode node, StringBuilder into)
    {
        var open = new Stack<SyntaxNode>([node]);

        while (open.TryPop(out var at))
        {
            Work.Step();

            switch (at)
            {
                case AttributeSyntax attribute:
                    Meant(model.GetSymbolInfo(attribute), into);
                    Push(attribute.ArgumentList);
                    break;

                case NameSyntax { Parent: AttributeSyntax marked } name when marked.Name == name:
                    Meant(model.GetSymbolInfo(marked), into);
                    break;

                case NameSyntax name when SyntaxFacts.IsInNamespaceOrTypeContext(name):
                    Meant(model.GetSymbolInfo(name), into);
                    break;

                // One of a type, or a type, is told whole: what is written before the dot is where it is.
                case MemberAccessExpressionSyntax access when model.GetSymbolInfo(access.Name) is { Symbol: INamespaceOrTypeSymbol or { IsStatic: true } } info:
                    Meant(info, into);
                    Push((access.Name as GenericNameSyntax)?.TypeArgumentList);
                    break;

                case SimpleNameSyntax name:
                    Meant(model.GetSymbolInfo(name), into);
                    Push((name as GenericNameSyntax)?.TypeArgumentList);
                    break;

                default:
                    foreach (var child in at.ChildNodesAndTokens().Reverse())
                    {
                        Push(child.AsNode());
                    }

                    break;
            }
        }

        void Push(SyntaxNode? next)
        {
            if (next is not null)
            {
                open.Push(next);
            }
        }
    }

    private void Meant(SymbolInfo info, StringBuilder into)
    {
        into.Append('\u0003');

        if (info.Symbol is { } symbol)
        {
            into.Append(Said(symbol));
            return;
        }

        // Bound to none, or to several: by what the compiler had to take from.
        into.Append('!').Append(((int)info.CandidateReason).ToString(CultureInfo.InvariantCulture));

        foreach (var candidate in info.CandidateSymbols.Select(Said).Order(StringComparer.Ordinal))
        {
            Work.Step();
            into.Append('|').Append(candidate);
        }
    }

    /// <summary>What <paramref name="symbol"/> is, told once a file: by a digest where it is long, for one word, an alias, may stand for it at every place.</summary>
    private string Said(ISymbol symbol)
    {
        if (!_said.TryGetValue(symbol, out var said))
        {
            var told = Told(symbol);
            _said[symbol] = said = told.Length > FileContentHash.Length ? FileContentHash.HalfOf(FileContentHash.OfText(told)) : told;
        }

        return said;
    }

    /// <summary>What <paramref name="symbol"/> is, whole: a stack of its own, for a type is made with others as deep as it is written.</summary>
    private static string Told(ISymbol symbol)
    {
        var said = new StringBuilder();
        var open = new Stack<object>([symbol]);

        while (open.TryPop(out var at))
        {
            Work.Step();

            switch (at)
            {
                case string word:
                    said.Append(word);
                    break;

                case IAliasSymbol alias:
                    open.Push(alias.Target);
                    break;

                case INamespaceSymbol space:
                    said.Append("n:").Append(space.ToDisplayString());
                    break;

                case ITypeParameterSymbol parameter:
                    said.Append("t:").Append(parameter.TypeParameterKind).Append(parameter.Ordinal).Append(Null(parameter));
                    break;

                case IArrayTypeSymbol array:
                    said.Append("a:").Append(array.Rank).Append(Null(array));
                    open.Push(array.ElementType);
                    break;

                case IPointerTypeSymbol pointer:
                    said.Append("*:");
                    open.Push(pointer.PointedAtType);
                    break;

                case IFunctionPointerTypeSymbol { Signature: var signature }:
                    said.Append("f:").Append(signature.CallingConvention).Append(signature.RefKind).Append('(');
                    open.Push(")");

                    foreach (var convention in signature.UnmanagedCallingConventionTypes)
                    {
                        open.Push(convention);
                        open.Push(";");
                    }

                    foreach (var parameter in signature.Parameters)
                    {
                        open.Push(parameter.Type);
                        open.Push($",{parameter.RefKind} ");
                    }

                    open.Push(signature.ReturnType);
                    break;

                case INamedTypeSymbol named:
                    Named(named);
                    break;

                case ITypeSymbol other:
                    said.Append("o:").Append(other.TypeKind);
                    break;

                // One the declaration has of its own: its words say it.
                case IParameterSymbol or ILocalSymbol or IRangeVariableSymbol or IDiscardSymbol:
                    said.Append("p:").Append(((ISymbol)at).Name);
                    break;

                case ISymbol member:
                    said.Append("m:").Append(member.Kind).Append(' ').Append(member.OriginalDefinition.GetDocumentationCommentId() ?? member.Name).Append(" of ");

                    if (member.ContainingType is { } containing)
                    {
                        open.Push(containing);
                    }

                    break;
            }
        }

        return said.ToString();

        void Named(INamedTypeSymbol named)
        {
            if (named.IsTupleType)
            {
                said.Append("((").Append(Null(named));
                open.Push(")");

                foreach (var element in named.TupleElements.Reverse())
                {
                    open.Push(element.Type);
                    open.Push($",{(element.IsExplicitlyNamedTupleElement ? element.Name : string.Empty)}:");
                }

                return;
            }

            // A library's by which of its name it is, a version and a key with it; the sources' own by its name alone, whatever version its build gives it.
            said.Append(named.TypeKind == TypeKind.Error ? "!:" : "c:").Append(CSharpBinder.Outside(named.OriginalDefinition) ? named.ContainingAssembly?.Identity.GetDisplayName() : named.ContainingAssembly?.Name).Append('/').Append(CSharpSurface.WholeOf(named)).Append(Null(named));

            if (named.IsUnboundGenericType)
            {
                said.Append("<>");
                return;
            }

            if (SymbolEqualityComparer.Default.Equals(named, named.OriginalDefinition))
            {
                return;
            }

            said.Append('<');
            open.Push(">");

            for (var within = named; within is not null; within = within.ContainingType)
            {
                foreach (var with in within.TypeArguments.Reverse())
                {
                    open.Push(with);
                    open.Push(",");
                }
            }
        }

        static string Null(ITypeSymbol type) => type.NullableAnnotation == NullableAnnotation.Annotated ? "?" : string.Empty;
    }
}
