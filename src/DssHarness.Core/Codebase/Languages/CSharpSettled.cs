using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// Whether the code a place of a file stands in is read by the compiler for one thing alone: each call that code is given to, as a function or a part of one, is bound to one thing, and gives it one type whichever overload it is
/// (<see cref="CSharpGivenFunctions"/>). The compiler reads such code once for each type it may be given, and a place it reads for one it did not take is said by no binding, nor is one it took before and does not now.
/// </summary>
/// <param name="model">The compiler's reading of the file.</param>
/// <param name="cancellationToken">Stops it.</param>
internal sealed class CSharpSettled(SemanticModel model, CancellationToken cancellationToken)
{
    private readonly Dictionary<(SyntaxNode At, bool Function), bool> _known = [];

    /// <summary>Whether <paramref name="place"/> stands in such code. A step each place over it, once for all the places asked of.</summary>
    /// <param name="place">A place of the file.</param>
    public bool Is(SyntaxNode place)
    {
        var climbed = new List<(SyntaxNode At, bool Function)>();
        var (at, function, settled) = (place, false, true);

        // Up to the member, or to where another place climbed from already.
        while (at is not null and not MemberDeclarationSyntax)
        {
            Work.Step();

            if (_known.TryGetValue((at, function), out var known))
            {
                settled = known;
                break;
            }

            climbed.Add((at, function));
            function |= at is AnonymousFunctionExpressionSyntax or QueryExpressionSyntax;
            at = at.Parent;
        }

        for (var back = climbed.Count - 1; back >= 0; back--)
        {
            var (step, within) = climbed[back];

            if (settled && step is QueryExpressionSyntax)
            {
                settled = false;
            }
            else if (settled && within && step is InvocationExpressionSyntax or BaseObjectCreationExpressionSyntax or ConstructorInitializerSyntax or PrimaryConstructorBaseTypeSyntax or ElementAccessExpressionSyntax)
            {
                settled = model.GetSymbolInfo(step, cancellationToken).Symbol is not null;
            }
            else if (settled && within && step is ArgumentSyntax argument)
            {
                settled = CSharpGivenFunctions.IsReadOnce(model, argument, cancellationToken);
            }

            _known[climbed[back]] = settled;
        }

        return settled;
    }
}
