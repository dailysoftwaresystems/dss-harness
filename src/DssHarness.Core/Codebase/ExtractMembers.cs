namespace DssHarness.Core.Codebase;

/// <summary>What a file declares in nothing but its module, a variable or a function, or as a member of one of its types: by the type's own name and its own.</summary>
/// <param name="On">The type's name alone; <see langword="null"/> where it is of none.</param>
/// <param name="Name">Its name.</param>
internal readonly record struct ExtractMember(string? On, string Name);

/// <summary>
/// The variables and the functions of a file, and which of them each reference of the file names, by what the file alone says:
/// a name alone is the member of the type it is written in, or of one that is built on, where one of them declares it, else the
/// file's; one through a type is that type's, or that of one it is built on; and a function reached through a value, whose type the
/// file may not say, is that of each type of the file that declares one so named.
/// </summary>
internal sealed class ExtractMembers
{
    private readonly Dictionary<QualifiedName, ExtractNode> _nodes;
    private readonly ILookup<ExtractMember, ExtractNode> _members;

    /// <summary>The functions of the file's types, by name.</summary>
    private readonly ILookup<string, ExtractMember> _functions;

    /// <summary>What makes a value of each type, by the type's name.</summary>
    private readonly ILookup<string, ExtractMember> _constructors;

    /// <summary>What each type is built on, by their names.</summary>
    private readonly ILookup<string, string> _bases;

    /// <summary>The name of the type each node's code stands in, once asked; <see langword="null"/> where that is none.</summary>
    private readonly Dictionary<QualifiedName, string?> _within = [];

    /// <summary>Which type declares what is reached as a member of another, once asked.</summary>
    private readonly Dictionary<ExtractMember, ExtractMember?> _declared = [];

    /// <param name="nodes">What the file declares.</param>
    /// <param name="references">What its code refers to.</param>
    public ExtractMembers(IEnumerable<ExtractNode> nodes, IEnumerable<ExtractReference> references)
    {
        _nodes = Work.Each(nodes).DistinctBy(node => node.Id).ToDictionary(node => node.Id);
        _members = _nodes.Values.Where(IsMember).ToLookup(Of);
        _functions = _members.Where(member => member.Key.On is not null && member.Any(node => !IsVariable(node))).ToLookup(member => member.Key.Name, member => member.Key, StringComparer.Ordinal);
        _constructors = _members.SelectMany(member => member).Where(node => node.SubKind == CodeSubKinds.Constructor).Select(Of).Where(member => member.On is not null).Distinct().ToLookup(member => member.On!, StringComparer.Ordinal);
        _bases = Work.Each(references)
            .Where(reference => reference.Kind is CodeEdgeKinds.Inherits or CodeEdgeKinds.MixesIn or CodeEdgeKinds.Implements && _nodes.TryGetValue(reference.From, out var node) && node.Kind == CodeNodeKinds.Type)
            .ToLookup(reference => Own(_nodes[reference.From].Qualified), reference => Own(reference.Name), StringComparer.Ordinal);
    }

    /// <summary>The nodes that declare <paramref name="member"/>.</summary>
    public IEnumerable<ExtractNode> this[ExtractMember member] => _members[member];

    /// <summary>What <paramref name="node"/> is, by its type and its name.</summary>
    public ExtractMember Of(ExtractNode node)
        => new(node.Parent is { } parent && _nodes.TryGetValue(parent, out var type) && type.Kind == CodeNodeKinds.Type ? Own(type.Qualified) : null, node.SubKind == "setter" ? node.Name.TrimEnd('=') : node.Name);

    /// <summary>Whether <paramref name="node"/> holds a value, and is no function.</summary>
    public static bool IsVariable(ExtractNode node) => node.SubKind is "variable" or "constant" or CodeSubKinds.Field or CodeSubKinds.Property;

    /// <summary>What <paramref name="reference"/> may name of what the file declares.</summary>
    public IEnumerable<ExtractMember> Of(ExtractReference reference)
    {
        // A value a type makes: new Kept(), and Kept() where the language writes no more.
        if (reference.Kind == CodeEdgeKinds.Instantiates)
        {
            return On(Own(reference.Name)).SelectMany(type => _constructors[type]);
        }

        return reference.Qualifier switch
        {
            null or { Kind: CodeQualifierKinds.Scope } => Within(reference.From) is { } type && Declared(new(type, reference.Name)) is { } own ? [own]
                : _members.Contains(new(null, reference.Name)) ? [new(null, reference.Name)]
                : On(Own(reference.Name)).SelectMany(type => _constructors[type]),
            { Kind: CodeQualifierKinds.This or CodeQualifierKinds.Base, Name: null } when Within(reference.From) is { } type && Declared(new(type, reference.Name)) is { } own => [own],
            { Kind: CodeQualifierKinds.Type or CodeQualifierKinds.Named, Name: { } type } when Declared(new(Own(type), reference.Name)) is { } its => [its],
            _ => _functions[reference.Name],
        };
    }

    /// <summary>The member <paramref name="through"/> of the type <paramref name="reference"/> names alone, where the file declares it: <c>Kept.at</c>, whose <c>at</c> a reader may say no type of.</summary>
    public ExtractMember? Through(ExtractReference reference, string? through)
        => through is { Length: > 0 } && reference.Qualifier is null or { Kind: CodeQualifierKinds.Scope } ? Declared(new(Own(reference.Name), through)) : null;

    /// <summary>Whether <paramref name="node"/> is a variable or a function of the file's, or of a type's; one a function declares in itself, by its name alone.</summary>
    private bool IsMember(ExtractNode node)
        => node is { Kind: CodeNodeKinds.Member, Test: false, Top: false } && (node.Parent is not { } parent || (_nodes.TryGetValue(parent, out var holder) && (holder.Kind is CodeNodeKinds.Namespace or CodeNodeKinds.Type || !IsVariable(node))));

    /// <summary>A type's own name, with none of what its language writes it in: <c>App\Mode</c>, <c>e2e/a.spec.ts.Mode</c>.</summary>
    public static string Own(QualifiedName name) => name.PastLastDot() is var own && own.LastIndexOf('\\') is >= 0 and var scope ? own[(scope + 1)..] : own;

    /// <summary>The name of the type the code of <paramref name="from"/> stands in.</summary>
    private string? Within(QualifiedName from)
    {
        var passed = new List<QualifiedName>();
        string? within = null;

        for (QualifiedName? at = from; at is not null; at = _nodes.TryGetValue(at, out var node) ? node.Parent : null)
        {
            Work.Step();

            if (_within.TryGetValue(at, out within))
            {
                break;
            }

            passed.Add(at);

            if (_nodes.TryGetValue(at, out var type) && type.Kind == CodeNodeKinds.Type)
            {
                within = Own(type.Qualified);
                break;
            }
        }

        foreach (var each in passed)
        {
            _within[each] = within;
        }

        return within;
    }

    /// <summary>The member of its type, or of the nearest that is built on, which <paramref name="member"/> reaches.</summary>
    private ExtractMember? Declared(ExtractMember member)
    {
        if (!_declared.TryGetValue(member, out var known))
        {
            known = On(member.On!).Select(type => (ExtractMember?)new ExtractMember(type, member.Name)).FirstOrDefault(own => _members.Contains(own!.Value));
            _declared[member] = known;
        }

        return known;
    }

    /// <summary>The type <paramref name="name"/> and all it is built on, the nearest first.</summary>
    private IEnumerable<string> On(string name) => Walks.Walk.Visit([name], type => type, type => _bases[type], comparer: StringComparer.Ordinal);
}
