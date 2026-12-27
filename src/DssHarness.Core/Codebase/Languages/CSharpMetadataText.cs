using System.Text;
using DssHarness.Core.FileSystem;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// What of a C# source the metadata of its build holds, as the compiler's parser read it: all it says but the code of a
/// member's body and its comments - so a change of nothing else leaves the metadata a build gives those that reference it as
/// it was (<see cref="CSharpCompiling.Metadata"/>), and it is not emitted again. Of a body is told that it is there, and what
/// the compiler makes a field of for it: that an accessor's names its own (<c>field</c>), and, of a structure, whose private
/// fields its metadata holds, the whole body where a parameter of its own is named in it, or another part of the structure may
/// declare one: whether that is the parameter, or a member or a variable of its name, is the binding's to say. Each directive is
/// told where it stands among the rest, for what it says holds from there on. A step each token.
/// </summary>
internal static class CSharpMetadataText
{
    /// <summary>
    /// The digest of what the metadata of a build of <paramref name="tree"/> holds of it; null where its parser found anything
    /// wrong with it, wherever in it: an error in a body leaves no metadata at all, so nothing is told of it by its declarations.
    /// </summary>
    /// <param name="tree">The source as its build's compiler parses it.</param>
    public static string? Of(SyntaxTree tree)
    {
        ArgumentNullException.ThrowIfNull(tree);

        var root = tree.GetRoot();

        if (root.ContainsDiagnostics)
        {
            return null;
        }

        var text = new StringBuilder();

        foreach (var part in root.DescendantNodesAndTokens(node => !IsBody(node)))
        {
            Work.Step();

            if (part.IsToken)
            {
                Told(part.AsToken(), text);
            }
            else if (part.AsNode() is { } node && IsBody(node))
            {
                Body(node, text);
            }
        }

        return FileContentHash.OfText(text.ToString());
    }

    /// <summary>Says <paramref name="token"/> into <paramref name="text"/>, between the directives that stand before it and after it.</summary>
    private static void Told(SyntaxToken token, StringBuilder text)
    {
        Directives(token.LeadingTrivia, text);
        text.Append(token.Text).Append('\0');
        Directives(token.TrailingTrivia, text);
    }

    /// <summary>Says each directive of <paramref name="trivia"/> into <paramref name="text"/>.</summary>
    private static void Directives(SyntaxTriviaList trivia, StringBuilder text)
    {
        foreach (var one in trivia)
        {
            if (one.IsDirective)
            {
                Work.Step();
                text.Append('\n').Append(one.ToFullString()).Append('\n');
            }
        }
    }

    /// <summary>Whether <paramref name="node"/> is the code of a member: its block, or the expression after its arrow.</summary>
    private static bool IsBody(SyntaxNode node)
        => node is BlockSyntax or ArrowExpressionClauseSyntax && node.Parent is BaseMethodDeclarationSyntax or AccessorDeclarationSyntax or BasePropertyDeclarationSyntax;

    /// <summary>Says into <paramref name="text"/> what a build's metadata holds of the body <paramref name="body"/>.</summary>
    private static void Body(SyntaxNode body, StringBuilder text)
    {
        text.Append(body is BlockSyntax ? "{}" : "=>").Append('\0');

        if (body.Parent is not BaseMethodDeclarationSyntax && Work.Each(body.DescendantNodes()).Any(node => node.IsKind(SyntaxKind.FieldExpression)))
        {
            text.Append("field").Append('\0');
        }

        if (MayHoldAParameter(body))
        {
            foreach (var token in Work.Each(body.DescendantTokens()))
            {
                Told(token, text);
            }
        }
        else if (body.ContainsDirectives)
        {
            // One in a body holds after it too.
            foreach (var token in Work.Each(body.DescendantTokens()))
            {
                Directives(token.LeadingTrivia, text);
                Directives(token.TrailingTrivia, text);
            }
        }
    }

    /// <summary>Whether <paramref name="body"/> is of a structure and names what may be a parameter of its own, which its metadata then holds in a field.</summary>
    private static bool MayHoldAParameter(SyntaxNode body)
    {
        if (body.FirstAncestorOrSelf<TypeDeclarationSyntax>() is not { } type || !(type.IsKind(SyntaxKind.StructDeclaration) || type.IsKind(SyntaxKind.RecordStructDeclaration)))
        {
            return false;
        }

        if (type.Modifiers.Any(SyntaxKind.PartialKeyword))
        {
            return true;
        }

        var parameters = (type.ParameterList?.Parameters ?? default).Select(parameter => parameter.Identifier.ValueText).ToHashSet(StringComparer.Ordinal);
        return parameters.Count > 0 && Work.Each(body.DescendantTokens()).Any(token => parameters.Contains(token.ValueText));
    }
}

/// <summary>
/// What of each source of a build its metadata holds (<see cref="CSharpMetadataText"/>), as that metadata was last known to be
/// the build's: kept beside it, so a change of the build reads the sources that changed alone.
/// </summary>
/// <param name="Schema">The record's schema.</param>
/// <param name="By">The digest of the build's command line, which says how each source is read.</param>
/// <param name="Sources">Each source of the build, in the order it is compiled.</param>
public sealed record CSharpMetadataSources(int Schema, string By, IReadOnlyList<CSharpMetadataSource> Sources) : ICodeGraphResolvedRecord
{
    /// <summary>The schema this build writes and reads.</summary>
    public const int CurrentSchema = 1;

    /// <summary>What the record is called where it does not read.</summary>
    public const string What = "what the metadata of a C# build of the run's codebase graph holds";

    /// <inheritdoc/>
    public string? Problem()
        => new SchemaAlone(Schema).Problem(CurrentSchema)
            ?? (string.IsNullOrWhiteSpace(By) ? "it names no command line"
            : Sources is null || Sources.Any(source => source?.File is null || source.Content is null || source.Metadata is null) ? "it misses a list"
            : null);
}

/// <summary>What the metadata of a build holds of one source.</summary>
/// <param name="File">The source's full path; of a file a generator wrote, its path in the folder of its run.</param>
/// <param name="Content">What the source held, as a key says it.</param>
/// <param name="Metadata">The digest of what the build's metadata holds of it (<see cref="CSharpMetadataText.Of"/>).</param>
public sealed record CSharpMetadataSource(string File, string Content, string Metadata);
