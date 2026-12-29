using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Runtime.CompilerServices;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// The questions by which the compiler lets what a type holds decide what code is bound to though that code writes no name of what moved: the one table of them, with what of a type answers each
/// (<see cref="CSharpQuestionsAsked.AnsweredBy"/>) and where one is put (<see cref="CSharpSurface.Puts"/>, <see cref="CSharpSurface.Putting"/>, <see cref="CSharpLibraryQuestions"/>). A file one is put in is asked
/// again (<see cref="CSharpReach"/>) where what answers it moved.
/// </summary>
[Flags]
internal enum CSharpQuestions
{
    /// <summary>None.</summary>
    None = 0,

    /// <summary>Whether a type inferred for a type parameter has a constructor of no arguments, and requires none given: <c>where T : new()</c>. A method of whose it fails is no candidate. A member answers it as a constructor does where a type it is built on requires one of its name (<c>CSharpReach.Hiding</c>).</summary>
    New = 1 << 0,

    /// <summary>The same of a type the code writes, which no parameter gives: it is written there, or one built on it, or an alias.</summary>
    NewOfWritten = 1 << 1,

    /// <summary>Whether a type is <c>unmanaged</c>: by what a structure holds, and whether one it holds may hold itself (<c>CSharpReach.Ringed</c>). A value of one is had by no name but of what is written with it, whatever puts the question, so that is what is asked for (<c>Walk.Holds</c>).</summary>
    Unmanaged = 1 << 2,

    /// <summary>Whether a type is a class, a structure, a <c>ref struct</c> or may be null, and what it is built on - <c>struct</c>, <c>class</c>, <c>notnull</c>, <c>allows ref struct</c>, a base or an interface: by its own head, for which every file is asked.</summary>
    Kind = 1 << 3,

    /// <summary>Whether a value can be made by <c>new(...)</c>, which writes no type, in code tried for several types: a function's given as a value, a query's.</summary>
    Made = 1 << 4,

    /// <summary>Whether a collection expression can make a type: by its constructors, and by the names C# looks up for it, which the file is held to write.</summary>
    Collection = 1 << 5,

    /// <summary>The same of the arguments given one by one for a <c>params</c> parameter that is no array: nothing of the call says a collection is made.</summary>
    Params = 1 << 6,

    /// <summary>Whether an interpolated string makes a value of a type that handles one, in the same code as <see cref="Made"/>: by its constructors, of which the string writes nothing.</summary>
    Handled = 1 << 7,
}

/// <summary>What answers each of <see cref="CSharpQuestions"/>, and where a declaration has one put.</summary>
internal static class CSharpQuestionsAsked
{
    /// <summary>The questions a declaration of <paramref name="kind"/> named <paramref name="name"/> answers for the type it is of.</summary>
    public static CSharpQuestions AnsweredBy(string kind, string name) => kind switch
    {
        ExtractSurfaceKinds.Member when name == CSharpSurface.Constructor => CSharpQuestions.New | CSharpQuestions.NewOfWritten | CSharpQuestions.Made | CSharpQuestions.Collection | CSharpQuestions.Params | CSharpQuestions.Handled,
        ExtractSurfaceKinds.Member when CSharpSurface.IsCollecting(name) => CSharpQuestions.Params,
        ExtractSurfaceKinds.Storage => CSharpQuestions.Unmanaged,
        ExtractSurfaceKinds.Type or ExtractSurfaceKinds.Head => CSharpQuestions.Kind,
        _ => CSharpQuestions.None,
    };

    /// <summary>
    /// Those a constructor answers by standing in its type, whatever types it is written with: whether there is one of no arguments that requires none given. One that names a type as a parameter's is none, before and after that
    /// type came, went or moved; one of no arguments names a type in what it is marked with alone, of which one mark counts (<c>SetsRequiredMembers</c>).
    /// </summary>
    public const CSharpQuestions AnsweredByStanding = CSharpQuestions.New | CSharpQuestions.NewOfWritten;

    /// <summary>
    /// Whether no file but its own can call <paramref name="declared"/>: a function in code, or a method private to a type written in one part. What such a one asks is put by its file, and by no other that writes
    /// a method of the name.
    /// </summary>
    public static bool IsOfItsFile(SyntaxNode? declared)
        => declared is LocalFunctionStatementSyntax
            || (declared is MethodDeclarationSyntax { ExplicitInterfaceSpecifier: null, Parent: TypeDeclarationSyntax and not InterfaceDeclarationSyntax and var within } method
                && within is not ExtensionBlockDeclarationSyntax
                && !method.Modifiers.Any(SyntaxKind.PublicKeyword) && !method.Modifiers.Any(SyntaxKind.InternalKeyword) && !method.Modifiers.Any(SyntaxKind.ProtectedKeyword)
                && !within.Modifiers.Any(SyntaxKind.PartialKeyword));

    /// <summary>
    /// The names the <c>new()</c> of <paramref name="clause"/> and of each after it have their question put by: of the method, or the type, they are of; of each member of an extension block. None for a clause that is
    /// not the first, so what they are of is read once.
    /// </summary>
    public static IEnumerable<(string Name, CSharpQuestions Put)> By(TypeParameterConstraintClauseSyntax clause)
    {
        var clauses = clause.Parent switch
        {
            MethodDeclarationSyntax method => method.ConstraintClauses,
            LocalFunctionStatementSyntax local => local.ConstraintClauses,
            TypeDeclarationSyntax type => type.ConstraintClauses,
            DelegateDeclarationSyntax given => given.ConstraintClauses,
            _ => default,
        };

        if (clauses.Count == 0 || clauses[0] != clause)
        {
            return [];
        }

        var made = Work.Each(clauses).Where(each => each.Constraints.Any(SyntaxKind.ConstructorConstraint)).Select(each => each.Name.Identifier.ValueText).ToHashSet(StringComparer.Ordinal);

        if (made.Count == 0)
        {
            return [];
        }

        return clause.Parent switch
        {
            MethodDeclarationSyntax method => [(method.Identifier.ValueText, Of(method.ParameterList))],
            LocalFunctionStatementSyntax local => [(local.Identifier.ValueText, Of(local.ParameterList))],

            // What its receiver is given is what its members are of.
            ExtensionBlockDeclarationSyntax block => NamesOf(block.Members).Select(name => (name, CSharpQuestions.New)),
            BaseTypeDeclarationSyntax type => [(type.Identifier.ValueText, CSharpQuestions.NewOfWritten)],
            DelegateDeclarationSyntax given => [(given.Identifier.ValueText, CSharpQuestions.NewOfWritten)],
            _ => [],
        };

        // Each of them a parameter names is inferred; of one no parameter does, the type is written.
        CSharpQuestions Of(ParameterListSyntax parameters)
        {
            var inferred = new HashSet<string>(StringComparer.Ordinal);

            foreach (var token in parameters.Parameters.SelectMany(each => each.Type?.DescendantTokens() ?? []))
            {
                Work.Step();

                if (token.IsKind(SyntaxKind.IdentifierToken) && made.Contains(token.ValueText))
                {
                    inferred.Add(token.ValueText);
                }
            }

            return (inferred.Count > 0 ? CSharpQuestions.New : CSharpQuestions.None) | (inferred.Count < made.Count ? CSharpQuestions.NewOfWritten : CSharpQuestions.None);
        }
    }

    /// <summary>
    /// The names a call given <paramref name="parameter"/>, a <c>params</c> one that is no array, is made by; none where it is no such parameter, and null where a call of it is made by no name of a declaration - a
    /// function given as a value, a delegate -, so every file may put the question.
    /// </summary>
    public static IEnumerable<string?> By(ParameterSyntax parameter)
    {
        if (!parameter.Modifiers.Any(SyntaxKind.ParamsKeyword) || parameter.Type is ArrayTypeSyntax or NullableTypeSyntax { ElementType: ArrayTypeSyntax })
        {
            return [];
        }

        return parameter.Parent?.Parent switch
        {
            MethodDeclarationSyntax method => [method.Identifier.ValueText],
            LocalFunctionStatementSyntax local => [local.Identifier.ValueText],

            // By the type's name, or by none: new(...), and what a constructor hands its making on to.
            ConstructorDeclarationSyntax constructor => [constructor.Identifier.ValueText, CSharpSurface.Constructor],
            TypeDeclarationSyntax type and not ExtensionBlockDeclarationSyntax => [type.Identifier.ValueText, CSharpSurface.Constructor],
            IndexerDeclarationSyntax => [CSharpSurface.Indexer],
            _ => [null],
        };
    }

    private static IEnumerable<string> NamesOf(SyntaxList<MemberDeclarationSyntax> members) => members.Select(member => member switch
    {
        MethodDeclarationSyntax method => method.Identifier.ValueText,
        PropertyDeclarationSyntax property => property.Identifier.ValueText,
        IndexerDeclarationSyntax => CSharpSurface.Indexer,
        _ => null,
    }).OfType<string>();
}

/// <summary>
/// The methods of the libraries a build is given that put a question of <see cref="CSharpQuestions"/>, by name: read off each library's own table of type parameters, a step each, once a library. One no code of
/// the build may call is no candidate of a call there, so it puts none: a private one, and an internal one of a library that lets the build see none (<see cref="IAssemblySymbol.GivesAccessTo"/>).
/// </summary>
internal static class CSharpLibraryQuestions
{
    private static readonly ConditionalWeakTable<MetadataReference, Library> Held = [];

    /// <summary>What one library puts.</summary>
    /// <param name="Open">By what any code may call, or a type built on one of the library's.</param>
    /// <param name="Internal">By what only code the library lets see its own may.</param>
    private sealed record Library(Dictionary<string, CSharpQuestions> Open, Dictionary<string, CSharpQuestions> Internal);

    /// <summary>Who may call a declaration, the fewest first.</summary>
    private enum Access
    {
        None,
        Internal,
        Open,
    }

    /// <summary>What each library of <paramref name="compilations"/> puts, by the name of the method that does.</summary>
    public static Dictionary<string, CSharpQuestions> Of(IEnumerable<CSharpCompilation> compilations)
    {
        var all = new Dictionary<string, CSharpQuestions>(StringComparer.Ordinal);

        var (open, seen) = (new HashSet<MetadataReference>(), new HashSet<MetadataReference>());

        foreach (var compilation in compilations)
        {
            foreach (var reference in compilation.References.OfType<PortableExecutableReference>())
            {
                Work.Step();
                var library = Held.GetValue(reference, static of => Read((PortableExecutableReference)of));

                if (open.Add(reference))
                {
                    Put(library.Open);
                }

                // A module is part of what it is given to, and hides nothing from it.
                if (library.Internal.Count > 0 && !seen.Contains(reference) && (compilation.GetAssemblyOrModuleSymbol(reference) is not IAssemblySymbol assembly || assembly.GivesAccessTo(compilation.Assembly)))
                {
                    seen.Add(reference);
                    Put(library.Internal);
                }
            }
        }

        return all;

        void Put(Dictionary<string, CSharpQuestions> names)
        {
            foreach (var (name, put) in names)
            {
                Work.Step();
                all[name] = all.GetValueOrDefault(name) | put;
            }
        }
    }

    private static Library Read(PortableExecutableReference reference)
    {
        var library = new Library(new(StringComparer.Ordinal), new(StringComparer.Ordinal));

        foreach (var module in reference.GetMetadata() switch { AssemblyMetadata assembly => assembly.GetModules().AsEnumerable(), ModuleMetadata one => [one], _ => [] })
        {
            var metadata = module.GetMetadataReader();
            var types = AccessOf(metadata);

            for (var row = 1; row <= metadata.GetTableRowCount(TableIndex.GenericParam); row++)
            {
                Work.Step();
                var parameter = metadata.GetGenericParameter(MetadataTokens.GenericParameterHandle(row));

                // A structure's constraint says it too, and needs no constructor asked for.
                if ((parameter.Attributes & (GenericParameterAttributes.DefaultConstructorConstraint | GenericParameterAttributes.NotNullableValueTypeConstraint)) != GenericParameterAttributes.DefaultConstructorConstraint)
                {
                    continue;
                }

                if (parameter.Parent.Kind == HandleKind.TypeDefinition)
                {
                    var type = metadata.GetString(metadata.GetTypeDefinition((TypeDefinitionHandle)parameter.Parent).Name);
                    Put(types[MetadataTokens.GetRowNumber(parameter.Parent)], type.IndexOf('`', StringComparison.Ordinal) is >= 0 and var at ? type[..at] : type, CSharpQuestions.NewOfWritten);
                    continue;
                }

                var method = metadata.GetMethodDefinition((MethodDefinitionHandle)parameter.Parent);
                var access = Fewer(types[MetadataTokens.GetRowNumber(method.GetDeclaringType())], (method.Attributes & MethodAttributes.MemberAccessMask) switch
                {
                    MethodAttributes.Public or MethodAttributes.Family or MethodAttributes.FamORAssem => Access.Open,
                    MethodAttributes.Assembly or MethodAttributes.FamANDAssem => Access.Internal,
                    _ => Access.None,
                });

                if (access == Access.None)
                {
                    continue;
                }

                var given = method.DecodeSignature(Names.Parameter, parameter.Index).ParameterTypes.Any(names => names);
                var name = metadata.GetString(method.Name);
                Put(access, name.StartsWith("get_", StringComparison.Ordinal) || name.StartsWith("set_", StringComparison.Ordinal) ? name[4..] : name, given ? CSharpQuestions.New : CSharpQuestions.NewOfWritten);
            }
        }

        return library;

        void Put(Access access, string name, CSharpQuestions put)
        {
            if (access != Access.None)
            {
                var names = access == Access.Open ? library.Open : library.Internal;
                names[name] = names.GetValueOrDefault(name) | put;
            }
        }
    }

    /// <summary>Who may name each type of <paramref name="metadata"/>, by its row: no more than may name the one it is in, which stands before it in the table.</summary>
    private static Access[] AccessOf(MetadataReader metadata)
    {
        var all = new Access[metadata.TypeDefinitions.Count + 1];

        foreach (var handle in metadata.TypeDefinitions)
        {
            Work.Step();
            var type = metadata.GetTypeDefinition(handle);
            var own = (type.Attributes & TypeAttributes.VisibilityMask) switch
            {
                TypeAttributes.Public or TypeAttributes.NestedPublic or TypeAttributes.NestedFamily or TypeAttributes.NestedFamORAssem => Access.Open,
                TypeAttributes.NestedPrivate => Access.None,
                _ => Access.Internal,
            };
            all[MetadataTokens.GetRowNumber(handle)] = type.GetDeclaringType() is { IsNil: false } within ? Fewer(own, all[MetadataTokens.GetRowNumber(within)]) : own;
        }

        return all;
    }

    private static Access Fewer(Access one, Access other) => one < other ? one : other;

    /// <summary>Whether a type of a signature names the method's type parameter of an index.</summary>
    private sealed class Names : ISignatureTypeProvider<bool, int>
    {
        public static Names Parameter { get; } = new();

        public bool GetGenericMethodParameter(int genericContext, int index) => index == genericContext;

        public bool GetGenericTypeParameter(int genericContext, int index) => false;

        public bool GetGenericInstantiation(bool genericType, System.Collections.Immutable.ImmutableArray<bool> typeArguments) => genericType || typeArguments.Contains(true);

        public bool GetArrayType(bool elementType, ArrayShape shape) => elementType;

        public bool GetSZArrayType(bool elementType) => elementType;

        public bool GetByReferenceType(bool elementType) => elementType;

        public bool GetPointerType(bool elementType) => elementType;

        public bool GetPinnedType(bool elementType) => elementType;

        public bool GetModifiedType(bool modifier, bool unmodifiedType, bool isRequired) => unmodifiedType;

        public bool GetFunctionPointerType(MethodSignature<bool> signature) => signature.ReturnType || signature.ParameterTypes.Contains(true);

        public bool GetPrimitiveType(PrimitiveTypeCode typeCode) => false;

        public bool GetTypeFromDefinition(MetadataReader reader, TypeDefinitionHandle handle, byte rawTypeKind) => false;

        public bool GetTypeFromReference(MetadataReader reader, TypeReferenceHandle handle, byte rawTypeKind) => false;

        public bool GetTypeFromSpecification(MetadataReader reader, int genericContext, TypeSpecificationHandle handle, byte rawTypeKind) => reader.GetTypeSpecification(handle).DecodeSignature(this, genericContext);
    }
}
