using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace DssHarness.Core.Codebase.Languages;

public static partial class CSharpBinder
{
    private sealed partial class Binding
    {
        private readonly List<ExtractDynamic> _finders = [];

        /// <summary>
        /// The mark of what reflection finds or makes by <paramref name="operation"/> - a call or a read the compiler bound to
        /// <paramref name="member"/>, which <see cref="CSharpLibraries.Reflection"/> says finds or makes declarations - or a scanner
        /// registers (<see cref="CSharpLibraries.Scanners"/>), or, of any other member of code outside the repository, of each
        /// assembly it is given, whose types that code may look through: what the code there names no more than an answer says of
        /// it, and no link. None where it is asked on what <c>typeof</c> names and that is none of the repository's, or is given a
        /// name <c>nameof</c> gives, which links what it names.
        /// </summary>
        private void Finds(IOperation operation, ISymbol member, IOperation? instance, ImmutableArray<IArgumentOperation> arguments)
        {
            if (CSharpLibraries.ScannerOf(member) is { } scanner)
            {
                Mark(operation, $"types {scanner.Library} scans ({member.ContainingType.Name}.{member.Name})");
                return;
            }

            if (CSharpLibraries.FindingOf(member) is not { } kind)
            {
                HandsOn(operation, member, arguments);
                return;
            }

            var (named, name) = NameGiven(arguments);
            var on = instance ?? (arguments.IsDefaultOrEmpty ? null : arguments[0].Value);
            var computed = named is not null && name is null;
            var call = member.Name;

            if (Bare(named) is INameOfOperation || IsOutside(on))
            {
                return;
            }

            switch (kind)
            {
                case CSharpFindings.Types:
                    Mark(operation, name is not null ? $"a type named by a string to reflection ({call})" : computed ? $"a type named by a computed name to reflection ({call})" : $"an assembly's types ({call})");
                    break;

                case CSharpFindings.Members:
                    Mark(operation, name is not null ? $"a member named by a string to reflection ({call})" : computed ? $"a member named by a computed name to reflection ({call})" : $"a type's members ({call})");
                    break;

                case CSharpFindings.Constructors:
                    Mark(operation, $"a type's constructors ({call})");
                    break;

                case CSharpFindings.Nested or CSharpFindings.Interfaces:
                    var what = kind == CSharpFindings.Nested ? ("a nested type", "nested types") : ("an interface", "interfaces");
                    Mark(operation, name is not null ? $"{what.Item1} named by a string to reflection ({call})" : computed ? $"{what.Item1} named by a computed name to reflection ({call})" : $"a type's {what.Item2} ({call})");
                    break;

                case CSharpFindings.Delegates when named is not null:
                    Mark(operation, name is not null ? $"a method named by a string to reflection ({call})" : $"a method named by a computed name to reflection ({call})");
                    break;

                // One given the type it makes by a type argument the code writes makes what that names.
                case CSharpFindings.Makes when member is not IMethodSymbol { TypeArguments: { Length: > 0 } given } || given.Any(type => type is ITypeParameterSymbol):
                    Mark(operation, $"a type made by {member.ContainingType.Name}.{call}");
                    break;

                case CSharpFindings.Named when named is not null:
                    Mark(operation, name is not null ? $"a type named by a string to reflection ({call})" : $"a type named by a computed name to reflection ({call})");
                    break;
            }
        }

        /// <summary>Whether <paramref name="value"/> is a type <c>typeof</c> names, or its assembly, and that is none of the repository's.</summary>
        private static bool IsOutside(IOperation? value) => Bare(value) switch
        {
            ITypeOfOperation { TypeOperand: var type } => type is not ITypeParameterSymbol && Outside(type.OriginalDefinition),
            IPropertyReferenceOperation { Property.Name: nameof(Type.Assembly), Instance: { } of } => IsOutside(of),
            _ => false,
        };

        /// <summary>
        /// The argument reflection's member is given the name of what it finds by (<see cref="CSharpLibraries.ReflectionNames"/>),
        /// with that name where a constant gives it; none where it is given none.
        /// </summary>
        private static (IOperation? Named, string? Name) NameGiven(ImmutableArray<IArgumentOperation> arguments)
        {
            var named = arguments.FirstOrDefault(argument => argument.Parameter is { Type.SpecialType: SpecialType.System_String } parameter && CSharpLibraries.ReflectionNames.Contains(parameter.Name, StringComparer.Ordinal))?.Value;
            return (named, named is { ConstantValue: { HasValue: true, Value: string constant } } ? constant : null);
        }

        /// <summary>
        /// The mark of each assembly <paramref name="operation"/> gives <paramref name="member"/>, a member of code outside the
        /// repository, as a parameter of an assembly's type or of a sequence of it: what it is given may be looked through.
        /// </summary>
        private void HandsOn(IOperation operation, ISymbol member, ImmutableArray<IArgumentOperation> arguments)
        {
            if (member.ContainingType is not { } type || !Outside(type))
            {
                return;
            }

            foreach (var argument in arguments)
            {
                Work.Step();

                // The parameter as its member declares it: one a generic's item is given - a sequence's - looks through nothing.
                if (argument.Parameter?.OriginalDefinition.Type is { } parameter && !IsOutside(argument.Value)
                    && ItemTypesOf(parameter).Prepend(parameter).Any(item => CSharpLibraries.IdOf(item) == CSharpLibraries.AssemblyType))
                {
                    Mark(operation, $"an assembly handed on ({(member is IMethodSymbol { MethodKind: MethodKind.Constructor } ? $"new {type.Name}" : $"{type.Name}.{member.Name}")})");
                }
            }
        }

        /// <summary>
        /// A mark of what finds declarations as it runs at <paramref name="operation"/>: in the declaration the call is part of,
        /// though a lambda begins on its line.
        /// </summary>
        private void Mark(IOperation operation, string why)
        {
            var at = operation.Syntax switch
            {
                InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax access } => access.Name,
                InvocationExpressionSyntax { Expression: MemberBindingExpressionSyntax binding } => binding.Name,
                MemberAccessExpressionSyntax access => access.Name,
                MemberBindingExpressionSyntax binding => binding.Name,
                var other => other,
            };

            _finders.Add(new ExtractDynamic(LineOf(at), why, CSharpExtractor.Reflection) { Node = FromOf(at) });
        }

        /// <summary>The types <c>typeof</c> names among <paramref name="arguments"/> of which <paramref name="member"/>, of code outside the repository, makes a value: each given to a parameter that says so, or to a member that does of any it is so described.</summary>
        private static IEnumerable<ITypeSymbol> Described(IMethodSymbol member, ImmutableArray<IArgumentOperation> arguments)
            => arguments.Where(argument => CSharpMakers.Takes(argument, member)).SelectMany(argument => CSharpMakers.DescribedBy(argument.Value));

        /// <summary>Whether <paramref name="site"/> stands in what a <c>nameof</c> names: a text its compiler writes, which runs nothing.</summary>
        private bool Spelt(SyntaxNode site)
        {
            var at = site;
            var met = new List<SyntaxNode> { site };

            while (at.Parent is NameSyntax or MemberAccessExpressionSyntax or TypeSyntax or TypeArgumentListSyntax)
            {
                at = at.Parent;

                if (_spelt.TryGetValue(at, out var known))
                {
                    return All(known);
                }

                Work.Step();
                met.Add(at);
            }

            return All(at.Parent is ArgumentSyntax { Parent.Parent: InvocationExpressionSyntax { Expression: IdentifierNameSyntax { Identifier.ValueText: "nameof" } } named }
                && _model.GetOperation(named) is INameOfOperation);

            bool All(bool spelt)
            {
                foreach (var one in met)
                {
                    _spelt[one] = spelt;
                }

                return spelt;
            }
        }

        /// <summary>Whether each name met stands in a <c>nameof</c> (<see cref="Spelt"/>).</summary>
        private readonly Dictionary<SyntaxNode, bool> _spelt = [];

        /// <summary>
        /// The types of the items of <paramref name="type"/>: an array's; a sequence's own; else of each sequence it is, of none where
        /// it is none. The one reading of what a sequence holds.
        /// </summary>
        private static IEnumerable<ITypeSymbol> ItemTypesOf(ITypeSymbol type) => type switch
        {
            IArrayTypeSymbol array => [array.ElementType],
            INamedTypeSymbol named when CSharpLibraries.IdOf(named) == CSharpLibraries.SequenceType => [named.TypeArguments[0]],
            _ => type.AllInterfaces.Where(face => CSharpLibraries.IdOf(face) == CSharpLibraries.SequenceType).Select(face => face.TypeArguments[0]),
        };
    }

    /// <summary>Each operation <paramref name="operation"/> is part of, from the nearest out.</summary>
    private static IEnumerable<IOperation> Above(IOperation operation)
    {
        for (var at = operation.Parent; at is not null; at = at.Parent)
        {
            Work.Step();
            yield return at;
        }
    }

    /// <summary>
    /// The <c>?.</c> whose value <paramref name="instance"/> stands for: the nearest one of what it is part of that it is in what
    /// is made on that value of; null where none is.
    /// </summary>
    private static IConditionalAccessOperation? AccessOf(IConditionalAccessInstanceOperation instance)
    {
        IOperation within = instance;

        foreach (var above in Above(instance))
        {
            if (above is IConditionalAccessOperation access && access.WhenNotNull == within)
            {
                return access;
            }

            within = above;
        }

        return null;
    }

    /// <summary>
    /// <paramref name="operation"/> past the parentheses around it: as the value it is, past each conversion and, where it is
    /// what a <c>?.</c> is made on, the value it is made on; or, where <paramref name="written"/> says - a choice's reading,
    /// which compares what the code compares - past only what the compiler adds: its conversions and the delegate it makes of
    /// a function. The one look past what wraps an operation.
    /// </summary>
    private static IOperation? Bare(IOperation? operation, bool written = false)
    {
        while (true)
        {
            switch (operation)
            {
                case IConversionOperation converted when !written || converted.IsImplicit:
                    operation = converted.Operand;
                    continue;

                case IParenthesizedOperation parenthesized:
                    operation = parenthesized.Operand;
                    continue;

                case IDelegateCreationOperation made when written:
                    operation = made.Target;
                    continue;

                case IConditionalAccessOperation access when !written:
                    operation = access.WhenNotNull;
                    continue;

                case IConditionalAccessInstanceOperation instance when !written:
                    operation = AccessOf(instance)?.Operation;
                    continue;

                default:
                    return operation;
            }
        }
    }
}
