using System.Collections.Immutable;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Results;

namespace DssHarness.Core.Testing.Shards;

/// <summary>What a class's author says of what it never runs beside.</summary>
/// <param name="BesideNothing">Whether it runs with no other test beside it.</param>
/// <param name="Keys">What it shares with the classes it never runs beside, each once: two that share one never run beside each other.</param>
internal sealed record ClassMarks(bool BesideNothing, IReadOnlyList<string> Keys)
{
    /// <summary>What a class whose author says nothing has.</summary>
    public static ClassMarks None { get; } = new(false, []);
}

/// <summary>
/// What the authors of one test assembly's classes say of which of them never run beside one another, by the marks their
/// framework keeps within one process, read from the assembly's metadata: no listing of a .NET runner says any of them.
/// The one owner of what those marks are. A framework's own order between classes no mark is about is none of it.
/// </summary>
/// <remarks>
/// <para>
/// Measured of xUnit v3 4.0.4, NUnit 5.0.0, MSTest 4.5.3 and TUnit 1.96.0, each in one process whose classes run beside one
/// another. A mark on a base class holds for each class built on it, wherever that base is declared, and the class's own is
/// read over it. Marks of a method hold for its class, which one process runs whole.
/// </para>
/// <para>
/// xUnit: classes of one collection (<c>[Collection]</c> by a name, by a type or by a type argument) never run beside each
/// other, and those of one whose <c>[CollectionDefinition]</c> has <c>DisableParallelization</c> beside nothing. Classes with
/// none are one collection where the assembly says <c>CollectionPerAssembly</c>, and are kept as one where it names a factory of its own, whose collections only its
/// code says. NUnit: <c>[NonParallelizable]</c> and <c>[Parallelizable(ParallelScope.None)]</c>, on a class, a method, the
/// assembly, or the <c>[SetUpFixture]</c> of a namespace, which holds for the classes in it. MSTest: <c>[DoNotParallelize]</c>.
/// TUnit: <c>[NotInParallel]</c>, beside nothing, or beside none that shares a key where it gives keys, a class's read over the
/// assembly's; <c>[ParallelGroup]</c>, whose tests run beside none that is not of the group; and <c>[ParallelLimiter]</c>, of
/// whose tests one process alone keeps to the limit, whatever it is, the assembly's read over a base's, and that over the class's
/// and over a method's.
/// </para>
/// <para>
/// An assembly that says its tests run one at a time - xUnit's <c>[Parallelization]</c> of no mode or one thread, or what
/// <c>[CollectionBehavior]</c> of an older one says so by, NUnit's <c>[LevelOfParallelism(1)]</c>, MSTest's
/// <c>[DoNotParallelize]</c> or one worker - has each of its classes run beside nothing, and so does one whose
/// <c>xunit.runner.json</c> or <c>testconfig.json</c> says so (<see cref="OneWorker.Beside"/>), and one whose own code gives
/// TUnit's tests a limiter or a constraint as they are registered.
/// </para>
/// </remarks>
internal sealed class DotnetMarks
{
    private const string XunitCollection = "Xunit.CollectionAttribute";
    private const string XunitCollectionOf = "Xunit.CollectionAttribute`1";
    private const string XunitCollectionKind = "Xunit.v3.ICollectionAttribute";
    private const string XunitDefinition = "Xunit.CollectionDefinitionAttribute";
    private const string XunitBehavior = "Xunit.CollectionBehaviorAttribute";
    private const string XunitBehaviorOf = "Xunit.CollectionBehaviorAttribute`1";
    private const string XunitParallelization = "Xunit.v3.ParallelizationAttribute";
    private const string NUnitParallelizable = "NUnit.Framework.ParallelizableAttribute";
    private const string NUnitNonParallelizable = "NUnit.Framework.NonParallelizableAttribute";
    private const string NUnitLevel = "NUnit.Framework.LevelOfParallelismAttribute";
    private const string NUnitSetUp = "NUnit.Framework.SetUpFixtureAttribute";
    private const string MSTestNot = "Microsoft.VisualStudio.TestTools.UnitTesting.DoNotParallelizeAttribute";
    private const string MSTestParallelize = "Microsoft.VisualStudio.TestTools.UnitTesting.ParallelizeAttribute";
    private const string TUnitNot = "TUnit.Core.NotInParallelAttribute";
    private const string TUnitGroup = "TUnit.Core.ParallelGroupAttribute";
    private const string TUnitLimiter = "TUnit.Core.ParallelLimiterAttribute`1";

    /// <summary>NUnit's <c>ParallelScope.None</c>, a bit of its scope.</summary>
    private const int NUnitNone = 2;

    private static readonly IReadOnlySet<string> Known = new HashSet<string>(StringComparer.Ordinal)
    {
        XunitCollection, XunitCollectionOf, XunitCollectionKind, XunitDefinition, XunitBehavior, XunitBehaviorOf, XunitParallelization, NUnitParallelizable,
        NUnitNonParallelizable, NUnitLevel, NUnitSetUp, MSTestNot, MSTestParallelize, TUnitNot, TUnitGroup, TUnitLimiter,
    };

    private readonly IReadOnlyDictionary<string, ClassMarks> _classes;
    private readonly bool _marks;

    private DotnetMarks(IReadOnlyDictionary<string, ClassMarks> classes)
    {
        _classes = classes;
        _marks = classes.Values.Any(marks => marks.BesideNothing || marks.Keys.Count > 0);
    }

    /// <summary>
    /// What the marks say of <paramref name="listed"/>. A class no type of the assembly is, as NUnit lists a fixture given a
    /// name of its own, may be any of those marked: it runs beside nothing where one is.
    /// </summary>
    /// <param name="listed">A class, as its runner lists it (<see cref="DotnetClasses.Declared"/>).</param>
    public ClassMarks Of(string listed)
    {
        ArgumentNullException.ThrowIfNull(listed);

        return _classes.TryGetValue(DotnetClasses.Declared(listed), out var marks) ? marks
            : _marks ? new ClassMarks(true, [])
            : ClassMarks.None;
    }

    /// <summary>The marks of the assembly <paramref name="application"/> is or starts, or why they cannot be read, to follow that its tests run one at a time.</summary>
    /// <param name="tests">The leg's tests, whose files they are read from.</param>
    /// <param name="application">The assembly, or the executable beside it that starts it.</param>
    /// <param name="start">Where a relative one is read from.</param>
    public static (DotnetMarks? Marks, string? Unread) Read(SplitTests tests, string application, string start)
    {
        ArgumentNullException.ThrowIfNull(tests);
        ArgumentNullException.ThrowIfNull(application);
        ArgumentNullException.ThrowIfNull(start);

        var whole = Path.GetFullPath(application, start);

        // An executable of .NET starts the assembly of its name beside it, and is one itself where .NET Framework runs it.
        IReadOnlyList<string> may = whole.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ? [whole]
            : [whole.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? Path.ChangeExtension(whole, ".dll") : whole + ".dll", whole];

        try
        {
            using var assemblies = new Assemblies(tests, Path.GetDirectoryName(whole)!);

            return may.Select(assemblies.At).FirstOrDefault(found => found is not null) is { } assembly
                ? (new Reader(assemblies, assembly).Marks(OneWorker.Beside(tests, assembly.Path)), null)
                : (null, Untold("it is no assembly of .NET, nor is one beside it"));
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex) || ex is BadImageFormatException)
        {
            return (null, Untold(ex.Message.TrimEnd('.')));
        }

        string Untold(string why) => $"which classes of '{application}' never run beside each other could not be read, for {why}";
    }

    /// <summary>A type as metadata names it: its whole name, and the assembly that declares it, none where that is the one that names it.</summary>
    private readonly record struct Named(string Name, string? Assembly = null)
    {
        /// <summary>One an attribute's value names, its assembly after a comma that stands in no bracket.</summary>
        public static Named Serialized(string name)
        {
            var depth = 0;

            for (var at = 0; at < name.Length; at++)
            {
                switch (name[at])
                {
                    case '[':
                        depth++;
                        break;

                    case ']':
                        depth--;
                        break;

                    case ',' when depth == 0:
                        return new Named(name[..at], name[(at + 1)..].Split(',')[0].Trim());
                }
            }

            return new Named(name);
        }
    }

    /// <summary>The marks of one type or method, or of an assembly: each kind apart, for a class's own of a kind is read over its base's of that kind.</summary>
    private sealed class Said
    {
        /// <summary>The xUnit collection it is of.</summary>
        public string? Collection { get; set; }

        /// <summary>Whether it may run beside others, as NUnit or MSTest is told.</summary>
        public bool? Beside { get; set; }

        /// <summary>The keys TUnit's tests share; empty where it runs beside nothing.</summary>
        public IReadOnlyList<string>? Keys { get; set; }

        /// <summary>The TUnit limiter it is under, by its type: the widest one's, for that is the one TUnit takes.</summary>
        public string? Limiter { get; set; }

        /// <summary>The limiters its methods are under where nothing wider names one.</summary>
        public HashSet<string> MethodLimiters { get; } = new(StringComparer.Ordinal);

        /// <summary>Whether it is of a group of TUnit's.</summary>
        public bool? Grouped { get; set; }

        /// <summary>Whether it sets its namespace up.</summary>
        public bool SetsUp { get; set; }

        /// <summary>The xUnit collection it defines, and whether that runs beside nothing.</summary>
        public (string? Name, bool Apart)? Defines { get; set; }

        /// <summary>Whether each of an assembly's tests runs beside nothing, whatever its class says.</summary>
        public bool OneAtATime { get; set; }

        /// <summary>Whether the marks of its methods have one run beside nothing.</summary>
        public bool MethodApart { get; set; }

        /// <summary>The keys its methods' marks give.</summary>
        public HashSet<string> MethodKeys { get; } = new(StringComparer.Ordinal);
    }

    /// <summary>One assembly, read.</summary>
    private sealed class Assembly(string path, PEReader image) : IDisposable
    {
        private Dictionary<string, TypeDefinitionHandle>? _types;

        /// <summary>The file.</summary>
        public string Path { get; } = path;

        /// <summary>Its metadata.</summary>
        public MetadataReader Metadata { get; } = image.GetMetadataReader();

        /// <summary>What each of its types says, by its handle.</summary>
        public Dictionary<TypeDefinitionHandle, Said> Said { get; } = [];

        /// <summary>Each type it declares, by its whole name.</summary>
        public Dictionary<string, TypeDefinitionHandle> Types
        {
            get
            {
                if (_types is null)
                {
                    _types = new Dictionary<string, TypeDefinitionHandle>(StringComparer.Ordinal);

                    foreach (var handle in Metadata.TypeDefinitions)
                    {
                        Work.Step();
                        _types.TryAdd(NameOf(Metadata, handle), handle);
                    }
                }

                return _types;
            }
        }

        /// <inheritdoc/>
        public void Dispose() => image.Dispose();
    }

    /// <summary>The assemblies of one directory, each read once.</summary>
    private sealed class Assemblies(SplitTests tests, string directory) : IDisposable
    {
        private readonly Dictionary<string, Assembly?> _read = new(StringComparer.Ordinal);

        /// <summary>The assembly the file at <paramref name="path"/> is; <see langword="null"/> where it is not there, or is none of .NET.</summary>
        public Assembly? At(string path)
        {
            if (!_read.TryGetValue(path, out var assembly))
            {
                _read[path] = assembly = Read(path);
            }

            return assembly;
        }

        /// <summary>The assembly <paramref name="name"/> beside the tests' own; <see langword="null"/> where none is, as one of .NET's.</summary>
        public Assembly? Of(string name) => At(Path.Combine(directory, name + ".dll"));

        /// <inheritdoc/>
        public void Dispose()
        {
            foreach (var assembly in _read.Values)
            {
                assembly?.Dispose();
            }
        }

        private Assembly? Read(string path)
        {
            if (!tests.Files.IsFileOrUnlooked(path))
            {
                return null;
            }

            var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(tests.Tree));

            using var stream = UnfollowedFiles.OpenReadFrom(tests.Files, root, path, PathCase.ComparisonOf(PathCase.In(tests.Files, tests.Tree)));

            var image = new PEReader(stream, PEStreamOptions.PrefetchMetadata);

            if (image.HasMetadata)
            {
                return new Assembly(path, image);
            }

            image.Dispose();

            return null;
        }
    }

    /// <summary>The types metadata names, as an attribute's values and a signature hold them.</summary>
    private sealed class Types : ICustomAttributeTypeProvider<Named>, ISignatureTypeProvider<Named, object?>
    {
        private const string TypeName = "System.Type";

        /// <summary>The one there is.</summary>
        public static Types One { get; } = new();

        /// <inheritdoc/>
        public Named GetPrimitiveType(PrimitiveTypeCode typeCode) => new($"System.{typeCode}");

        /// <inheritdoc/>
        public Named GetTypeFromDefinition(MetadataReader reader, TypeDefinitionHandle handle, byte rawTypeKind) => new(NameOf(reader, handle));

        /// <inheritdoc/>
        public Named GetTypeFromReference(MetadataReader reader, TypeReferenceHandle handle, byte rawTypeKind) => Referenced(reader, handle);

        /// <inheritdoc/>
        public Named GetTypeFromSpecification(MetadataReader reader, object? genericContext, TypeSpecificationHandle handle, byte rawTypeKind)
            => reader.GetTypeSpecification(handle).DecodeSignature(this, genericContext);

        /// <inheritdoc/>
        public Named GetTypeFromSerializedName(string name) => Named.Serialized(name);

        /// <inheritdoc/>
        public Named GetSystemType() => new(TypeName);

        /// <inheritdoc/>
        public bool IsSystemType(Named type) => type.Name == TypeName;

        /// <inheritdoc/>
        /// <remarks>Of every mark read here an enumeration is of 32 bits.</remarks>
        public PrimitiveTypeCode GetUnderlyingEnumType(Named type) => PrimitiveTypeCode.Int32;

        /// <inheritdoc/>
        public Named GetGenericInstantiation(Named genericType, ImmutableArray<Named> typeArguments) => genericType;

        /// <inheritdoc/>
        public Named GetSZArrayType(Named elementType) => new($"{elementType.Name}[]", elementType.Assembly);

        /// <inheritdoc/>
        public Named GetArrayType(Named elementType, ArrayShape shape) => new($"{elementType.Name}[,]", elementType.Assembly);

        /// <inheritdoc/>
        public Named GetByReferenceType(Named elementType) => elementType;

        /// <inheritdoc/>
        public Named GetPointerType(Named elementType) => elementType;

        /// <inheritdoc/>
        public Named GetPinnedType(Named elementType) => elementType;

        /// <inheritdoc/>
        public Named GetModifiedType(Named modifier, Named unmodifiedType, bool isRequired) => unmodifiedType;

        /// <inheritdoc/>
        public Named GetFunctionPointerType(MethodSignature<Named> signature) => new("method");

        /// <inheritdoc/>
        public Named GetGenericMethodParameter(object? genericContext, int index) => new($"!!{index}");

        /// <inheritdoc/>
        public Named GetGenericTypeParameter(object? genericContext, int index) => new($"!{index}");
    }

    /// <summary>The types a generic one is given, by its signature.</summary>
    private sealed class Arguments : ISignatureTypeProvider<ImmutableArray<Named>, object?>
    {
        /// <summary>The one there is.</summary>
        public static Arguments One { get; } = new();

        /// <inheritdoc/>
        public ImmutableArray<Named> GetGenericInstantiation(ImmutableArray<Named> genericType, ImmutableArray<ImmutableArray<Named>> typeArguments) => [.. typeArguments.Select(given => given[0])];

        /// <inheritdoc/>
        public ImmutableArray<Named> GetPrimitiveType(PrimitiveTypeCode typeCode) => [Types.One.GetPrimitiveType(typeCode)];

        /// <inheritdoc/>
        public ImmutableArray<Named> GetTypeFromDefinition(MetadataReader reader, TypeDefinitionHandle handle, byte rawTypeKind) => [new Named(NameOf(reader, handle))];

        /// <inheritdoc/>
        public ImmutableArray<Named> GetTypeFromReference(MetadataReader reader, TypeReferenceHandle handle, byte rawTypeKind) => [Referenced(reader, handle)];

        /// <inheritdoc/>
        public ImmutableArray<Named> GetTypeFromSpecification(MetadataReader reader, object? genericContext, TypeSpecificationHandle handle, byte rawTypeKind)
            => [Types.One.GetTypeFromSpecification(reader, genericContext, handle, rawTypeKind)];

        /// <inheritdoc/>
        public ImmutableArray<Named> GetSZArrayType(ImmutableArray<Named> elementType) => [Types.One.GetSZArrayType(elementType[0])];

        /// <inheritdoc/>
        public ImmutableArray<Named> GetArrayType(ImmutableArray<Named> elementType, ArrayShape shape) => [Types.One.GetArrayType(elementType[0], shape)];

        /// <inheritdoc/>
        public ImmutableArray<Named> GetByReferenceType(ImmutableArray<Named> elementType) => elementType;

        /// <inheritdoc/>
        public ImmutableArray<Named> GetPointerType(ImmutableArray<Named> elementType) => elementType;

        /// <inheritdoc/>
        public ImmutableArray<Named> GetPinnedType(ImmutableArray<Named> elementType) => elementType;

        /// <inheritdoc/>
        public ImmutableArray<Named> GetModifiedType(ImmutableArray<Named> modifier, ImmutableArray<Named> unmodifiedType, bool isRequired) => unmodifiedType;

        /// <inheritdoc/>
        public ImmutableArray<Named> GetFunctionPointerType(MethodSignature<ImmutableArray<Named>> signature) => [new Named("method")];

        /// <inheritdoc/>
        public ImmutableArray<Named> GetGenericMethodParameter(object? genericContext, int index) => [Types.One.GetGenericMethodParameter(genericContext, index)];

        /// <inheritdoc/>
        public ImmutableArray<Named> GetGenericTypeParameter(object? genericContext, int index) => [Types.One.GetGenericTypeParameter(genericContext, index)];
    }

    /// <summary>What reads one assembly's marks: a step for each type and method it declares, each attribute they have, and each base of a type.</summary>
    private sealed class Reader(Assemblies assemblies, Assembly tests)
    {
        /// <summary>The mark each attribute met is, by the assembly that names it and the name: none for one that is no mark.</summary>
        private readonly Dictionary<(string Assembly, string Name), string?> _kinds = [];

        /// <summary>What the assembly says of each class it declares.</summary>
        /// <param name="oneAtATime">Whether its configuration has its tests run one at a time, whatever its marks say.</param>
        public DotnetMarks Marks(bool oneAtATime)
        {
            var assembly = new Said { OneAtATime = oneAtATime };

            Read(tests, tests.Metadata.GetAssemblyDefinition().GetCustomAttributes(), assembly);

            assembly.OneAtATime |= SetsLimits();

            var apart = new HashSet<string>(StringComparer.Ordinal);
            var setUp = new Dictionary<string, bool>(StringComparer.Ordinal);

            foreach (var (name, handle) in tests.Types)
            {
                var said = SaidBy(tests, handle);

                if (said.Defines is { Apart: true } defines)
                {
                    apart.Add(defines.Name ?? OfType(name));
                }

                if (said is { SetsUp: true, Beside: { } beside })
                {
                    var space = tests.Metadata.GetString(tests.Metadata.GetTypeDefinition(handle).Namespace);

                    setUp[space] = beside && setUp.GetValueOrDefault(space, true);
                }
            }

            return new DotnetMarks(tests.Types.ToDictionary(type => type.Key, type => Of(type.Key, type.Value), StringComparer.Ordinal));

            ClassMarks Of(string name, TypeDefinitionHandle handle)
            {
                var said = SaidBy(tests, handle);
                var collection = said.Collection ?? assembly.Collection;
                var keys = said.Keys ?? assembly.Keys;
                IReadOnlyList<string> shared =
                [
                    .. collection is null ? Array.Empty<string>() : [$"collection {collection}"],
                    .. ((assembly.Limiter ?? said.Limiter) is { } limiter ? [limiter] : (IEnumerable<string>)said.MethodLimiters).Select(limiter => $"limiter {limiter}"),
                    .. (keys ?? []).Concat(said.MethodKeys).Distinct(StringComparer.Ordinal).Select(key => $"key {key}"),
                ];
                var beside = said.Beside ?? InSetUp(name) ?? assembly.Beside;

                return assembly.OneAtATime || beside == false || said.MethodApart || said.Grouped == true || keys is [] || (collection is not null && apart.Contains(collection))
                    ? new ClassMarks(true, shared)
                    : shared.Count > 0 ? new ClassMarks(false, shared) : ClassMarks.None;
            }

            // What the nearest namespace around a class says that one sets up; the one of no name is around every one.
            bool? InSetUp(string name)
            {
                if (setUp.Count == 0)
                {
                    return null;
                }

                for (var dot = name.LastIndexOf('.', name.IndexOf('+') is var nested && nested > 0 ? nested : name.Length - 1); dot > 0; dot = name.LastIndexOf('.', dot - 1))
                {
                    Work.Step();

                    if (setUp.TryGetValue(name[..dot], out var beside))
                    {
                        return beside;
                    }
                }

                return setUp.TryGetValue(string.Empty, out var all) ? all : null;
            }
        }

        /// <summary>Whether the assembly's own code gives TUnit's tests a limiter or a constraint as they are registered: which test gets which, only that code says.</summary>
        private bool SetsLimits()
        {
            var metadata = tests.Metadata;

            foreach (var handle in metadata.MemberReferences)
            {
                Work.Step();

                var called = metadata.GetMemberReference(handle);

                if ((metadata.StringComparer.Equals(called.Name, "SetParallelLimiter") || metadata.StringComparer.Equals(called.Name, "AddConstraint"))
                    && NamedBy(metadata, called.Parent)?.Name.StartsWith("TUnit.Core.", StringComparison.Ordinal) == true)
                {
                    return true;
                }
            }

            return false;
        }

        private static string OfType(string name) => $"of {name}";

        /// <summary>What <paramref name="type"/> says, with what each type it is built on does where its own says nothing of a kind.</summary>
        private Said SaidBy(Assembly assembly, TypeDefinitionHandle type)
        {
            // Up to the first type read before, then down again: however deep its bases go, each is read once.
            var ways = new Stack<(Assembly Assembly, TypeDefinitionHandle Type)>();
            Said? above = null;

            for ((Assembly Assembly, TypeDefinitionHandle Type)? at = (assembly, type); at is { } here; at = BaseOf(here.Assembly, here.Type))
            {
                Work.Step();

                if (here.Assembly.Said.TryGetValue(here.Type, out above))
                {
                    break;
                }

                ways.Push(here);
            }

            foreach (var (declaring, handle) in ways)
            {
                var said = new Said();
                var definition = declaring.Metadata.GetTypeDefinition(handle);

                Read(declaring, definition.GetCustomAttributes(), said);

                foreach (var method in definition.GetMethods())
                {
                    Work.Step();

                    var marks = new Said();

                    Read(declaring, declaring.Metadata.GetMethodDefinition(method).GetCustomAttributes(), marks);
                    said.MethodApart |= marks.Beside == false || marks.Grouped == true || marks.Keys is [];
                    said.MethodKeys.UnionWith(marks.Keys ?? []);
                    said.MethodLimiters.UnionWith(marks.Limiter is { } limiter ? [limiter] : Array.Empty<string>());
                }

                if (above is not null)
                {
                    said.Collection ??= above.Collection;
                    said.Beside ??= above.Beside;
                    said.Keys ??= above.Keys;
                    said.Grouped ??= above.Grouped;
                    said.MethodApart |= above.MethodApart;
                    said.MethodKeys.UnionWith(above.MethodKeys);

                    // The other way round from every mark above: a base's limiter is read over that of the class built on it.
                    said.Limiter = above.Limiter ?? said.Limiter;
                    said.MethodLimiters.UnionWith(above.MethodLimiters);
                }

                declaring.Said[handle] = above = said;
            }

            return above!;
        }

        /// <summary>The type <paramref name="type"/> is built on, where an assembly beside the tests' own declares it.</summary>
        private (Assembly Assembly, TypeDefinitionHandle Type)? BaseOf(Assembly assembly, TypeDefinitionHandle type)
            => assembly.Metadata.GetTypeDefinition(type).BaseType is { IsNil: false } above && NamedBy(assembly.Metadata, above) is { } named ? Declared(assembly, named) : null;

        private (Assembly Assembly, TypeDefinitionHandle Type)? Declared(Assembly from, Named type)
            => (type.Assembly is null ? from : assemblies.Of(type.Assembly)) is { } declaring && declaring.Types.TryGetValue(type.Name, out var handle) ? (declaring, handle) : null;

        /// <summary>The mark an attribute named <paramref name="type"/> is: itself, or the first it is built on or does as; <see langword="null"/> where it is none.</summary>
        private string? KindOf(Assembly from, Named type)
        {
            if (Known.Contains(type.Name))
            {
                return type.Name;
            }

            var key = (type.Assembly ?? from.Path, type.Name);

            if (_kinds.TryGetValue(key, out var kind))
            {
                return kind;
            }

            for (var at = Declared(from, type); at is { } here && kind is null; at = BaseOf(here.Assembly, here.Type))
            {
                Work.Step();

                var definition = here.Assembly.Metadata.GetTypeDefinition(here.Type);

                kind = NamedBy(here.Assembly.Metadata, definition.BaseType) is { } above && Known.Contains(above.Name) ? above.Name
                    : definition.GetInterfaceImplementations().Any(does => NamedBy(here.Assembly.Metadata, here.Assembly.Metadata.GetInterfaceImplementation(does).Interface)?.Name == XunitCollectionKind) ? XunitCollectionKind
                    : null;
            }

            return _kinds[key] = kind;
        }

        /// <summary>Reads the marks among <paramref name="attributes"/> into <paramref name="said"/>.</summary>
        private void Read(Assembly assembly, CustomAttributeHandleCollection attributes, Said said)
        {
            foreach (var handle in attributes)
            {
                Work.Step();

                var attribute = assembly.Metadata.GetCustomAttribute(handle);
                var made = attribute.Constructor.Kind == HandleKind.MemberReference
                    ? assembly.Metadata.GetMemberReference((MemberReferenceHandle)attribute.Constructor).Parent
                    : (EntityHandle)assembly.Metadata.GetMethodDefinition((MethodDefinitionHandle)attribute.Constructor).GetDeclaringType();

                if (NamedBy(assembly.Metadata, made) is not { } type || KindOf(assembly, type) is not { } kind)
                {
                    continue;
                }

                // One of the tests' own, built on a mark, gives that what only its code says: it is held to the most the mark may say.
                if (type.Name != kind)
                {
                    switch (kind)
                    {
                        case XunitCollectionKind:
                            said.Collection = $"by {type.Name}";
                            break;

                        case TUnitNot:
                            said.Keys = [];
                            break;

                        case TUnitGroup:
                            said.Grouped = true;
                            break;

                        case NUnitSetUp:
                            said.SetsUp = true;
                            break;

                        case NUnitParallelizable or MSTestNot:
                            said.Beside = false;
                            break;

                        default:
                            said.OneAtATime = true;
                            break;
                    }

                    continue;
                }

                var given = attribute.DecodeValue(Types.One);

                switch (kind)
                {
                    case XunitCollection when given.FixedArguments is [var by, ..]:
                        said.Collection = by.Value is Named typed ? OfType(typed.Name) : by.Value as string;
                        break;

                    case XunitCollectionOf when made.Kind == HandleKind.TypeSpecification:
                        said.Collection = OfType(assembly.Metadata.GetTypeSpecification((TypeSpecificationHandle)made).DecodeSignature(Arguments.One, null)[0].Name);
                        break;

                    case XunitDefinition:
                        said.Defines = (given.FixedArguments is [{ Value: string name }, ..] ? name : null, Value(given, "DisableParallelization") is true);
                        break;

                    case XunitBehavior or XunitBehaviorOf:
                        // By its enumeration 0 is a collection an assembly; by a type, or a type argument, a factory whose collections its code says.
                        said.Collection = kind == XunitBehaviorOf || given.FixedArguments is [{ Value: 0 or Named or string }, ..] ? "of the assembly" : said.Collection;
                        said.OneAtATime |= Value(given, "DisableTestParallelization") is true || Value(given, "MaxParallelThreads") is 1;
                        break;

                    case XunitParallelization:
                        said.OneAtATime |= Value(given, "Mode") is 0 || Value(given, "MaxThreads") is 1;
                        break;

                    case NUnitNonParallelizable:
                        said.Beside = false;
                        break;

                    case NUnitParallelizable:
                        said.Beside = given.FixedArguments is not [{ Value: int scope }, ..] || (scope & NUnitNone) == 0;
                        break;

                    case NUnitLevel:
                        said.OneAtATime |= given.FixedArguments is [{ Value: 1 }, ..];
                        break;

                    case NUnitSetUp:
                        said.SetsUp = true;
                        break;

                    case MSTestNot:
                        said.Beside = false;
                        break;

                    case MSTestParallelize:
                        said.OneAtATime |= Value(given, "Workers") is 1;
                        break;

                    case TUnitNot:
                        said.Keys = given.FixedArguments is [{ Value: string one }, ..] ? [one]
                            : given.FixedArguments is [{ Value: ImmutableArray<CustomAttributeTypedArgument<Named>> several }, ..] ? [.. several.Select(key => key.Value).OfType<string>()]
                            : [];
                        break;

                    case TUnitLimiter when made.Kind == HandleKind.TypeSpecification:
                        said.Limiter = assembly.Metadata.GetTypeSpecification((TypeSpecificationHandle)made).DecodeSignature(Arguments.One, null)[0].Name;
                        break;

                    case TUnitGroup:
                        said.Grouped = true;
                        break;
                }
            }

            static object? Value(CustomAttributeValue<Named> given, string name)
                => given.NamedArguments.Where(argument => argument.Name == name).Select(argument => argument.Value).FirstOrDefault();
        }
    }

    /// <summary>The whole name of the type <paramref name="handle"/>: its namespace and its name, a nested one's after those of the types it is in and a <c>+</c>.</summary>
    private static string NameOf(MetadataReader metadata, TypeDefinitionHandle handle)
    {
        var type = metadata.GetTypeDefinition(handle);
        var name = metadata.GetString(type.Name);

        while (type.GetDeclaringType() is { IsNil: false } outer)
        {
            type = metadata.GetTypeDefinition(outer);
            name = $"{metadata.GetString(type.Name)}+{name}";
        }

        return metadata.GetString(type.Namespace) is { Length: > 0 } space ? $"{space}.{name}" : name;
    }

    /// <summary>The type <paramref name="handle"/> names, declared by another assembly, a nested one by the types it is in too.</summary>
    private static Named Referenced(MetadataReader metadata, TypeReferenceHandle handle)
    {
        var type = metadata.GetTypeReference(handle);
        var name = metadata.GetString(type.Name);

        while (type.ResolutionScope.Kind == HandleKind.TypeReference)
        {
            type = metadata.GetTypeReference((TypeReferenceHandle)type.ResolutionScope);
            name = $"{metadata.GetString(type.Name)}+{name}";
        }

        return new Named(
            metadata.GetString(type.Namespace) is { Length: > 0 } space ? $"{space}.{name}" : name,
            type.ResolutionScope.Kind == HandleKind.AssemblyReference ? metadata.GetString(metadata.GetAssemblyReference((AssemblyReferenceHandle)type.ResolutionScope).Name) : null);
    }

    /// <summary>The type <paramref name="handle"/> names, a generic one by its own name alone; <see langword="null"/> where it names none.</summary>
    private static Named? NamedBy(MetadataReader metadata, EntityHandle handle) => handle.IsNil ? null : handle.Kind switch
    {
        HandleKind.TypeDefinition => new Named(NameOf(metadata, (TypeDefinitionHandle)handle)),
        HandleKind.TypeReference => Referenced(metadata, (TypeReferenceHandle)handle),
        HandleKind.TypeSpecification => metadata.GetTypeSpecification((TypeSpecificationHandle)handle).DecodeSignature(Types.One, null),
        _ => null,
    };
}
