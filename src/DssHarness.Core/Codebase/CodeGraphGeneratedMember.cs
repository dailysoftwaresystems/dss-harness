namespace DssHarness.Core.Codebase;

/// <summary>
/// The id of a declaration only generated code declares, a node of its own (<see cref="CodeNodeKinds.Generated"/>, which
/// says which are): <c>generated:</c>, the container its toolchain says declares it - an assembly - and
/// the id its toolchain gives the declaration there, as an outside id is made of both (<see cref="CodeGraphOutside"/>); one
/// id wherever it is named, so what calls it and what answers it, each bound in its own file, meet at one node. The one rule
/// of it: a resolver writes it - as a reference's target (<see cref="ExtractReference.Targets"/>) and as an end of an edge it
/// says (<see cref="ExtractEdge"/>) - and the linker holds the node of each it finds an edge to or from. Its scheme is its
/// kind's (<see cref="CodeGraphIds.Scheme"/>), which no language's name is. The one owner of its shape too
/// (<see cref="Problem"/>), which every door that takes one reads, so a node held is never one <see cref="SymbolOf"/> refuses.
/// </summary>
public static class CodeGraphGeneratedMember
{
    /// <summary>What the id of a type's initialization ends with, past the type's (<see cref="Initialization"/>): no toolchain ends a declaration's so.</summary>
    private const string Initializing = ".#init";

    /// <summary>What the id of all a file may give a test ends with, past the file's (<see cref="Given"/>).</summary>
    private const string Giving = ".#given";

    /// <summary>What every such id begins with.</summary>
    public const string Prefix = CodeNodeKinds.Generated + ":";

    /// <summary>The id of the declaration <paramref name="symbol"/> of the container <paramref name="container"/>.</summary>
    /// <param name="container">The name of what declares it, as its toolchain names it.</param>
    /// <param name="symbol">The declaration's id there, as its toolchain gives it.</param>
    public static string Of(string container, string symbol)
    {
        ArgumentException.ThrowIfNullOrEmpty(container);
        ArgumentException.ThrowIfNullOrEmpty(symbol);
        return $"{Prefix}{container}:{symbol}";
    }

    /// <summary>
    /// The id of what making a value of the type <paramref name="type"/> names runs before a constructor's own code, as one
    /// (<see cref="IsInitialization"/>): of a type a generator or a repository's file writes alike, which no toolchain names - each
    /// constructor calls it, and it runs each initializer; or, of a static constructor in the type's place, of what it runs, which
    /// each static member it stores to leads to.
    /// </summary>
    /// <param name="type">The type's id, or a static constructor's, as <see cref="Of"/> makes one.</param>
    public static string Initialization(string type)
    {
        ArgumentException.ThrowIfNullOrEmpty(type);
        return type + Initializing;
    }

    /// <summary>The id of <paramref name="symbol"/>, which only the compiler makes, as the file at <paramref name="path"/> is compiled: its container is that file.</summary>
    /// <param name="path">The file's path, relative to the tree with forward separators.</param>
    /// <param name="symbol">The declaration's id there, as its toolchain gives it.</param>
    public static string InFile(string path, string symbol)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        return Of(path.Replace("%", "%25", StringComparison.Ordinal).Replace(":", "%3A", StringComparison.Ordinal), symbol);
    }

    /// <summary>The path of the file <paramref name="id"/> is of where <see cref="InFile"/> made it; of any other such id, its container's name, which is no file's.</summary>
    /// <param name="id">Such an id.</param>
    /// <exception cref="ArgumentException">It is no such id.</exception>
    public static string FileOf(string id)
        => Is(id) && Problem(id) is null
            ? id[Prefix.Length..id.IndexOf(':', Prefix.Length)].Replace("%3A", ":", StringComparison.Ordinal).Replace("%25", "%", StringComparison.Ordinal)
            : throw new ArgumentException($"'{id}' names no declaration only generated code declares", nameof(id));

    /// <summary>
    /// The id of what stands in for the member <paramref name="name"/> of the type <paramref name="type"/>, which declares none: a C# structure's <c>Equals</c> and <c>GetHashCode</c>, by which the runtime compares each value it holds.
    /// No symbol of any toolchain is one.
    /// </summary>
    /// <param name="type">The type's id, as <see cref="Of"/> makes one.</param>
    /// <param name="name">The member's name.</param>
    public static string Standing(string type, string name)
    {
        ArgumentException.ThrowIfNullOrEmpty(type);
        ArgumentException.ThrowIfNullOrEmpty(name);
        return $"{type}.#{name}";
    }

    /// <summary>
    /// The id of all a test may be given by loading the file at <paramref name="path"/>, as one: it leads to each fixture that file declares, and to
    /// the id of each file it loads in turn. What stands between many tests of which nothing says what each is given and what they may be, so each leads to
    /// the files it loads and never to every fixture of them.
    /// </summary>
    /// <param name="path">The file's path from the tree's root.</param>
    public static string Given(string path) => Of("fixtures", path + Giving);

    /// <summary>Whether <paramref name="id"/> is of all a file may give (<see cref="Given"/>).</summary>
    /// <param name="id">A node's id.</param>
    public static bool IsGiven(string id) => Is(id) && id.EndsWith(Giving, StringComparison.Ordinal);

    /// <summary>Whether <paramref name="id"/> is of no declaration, but of what stands for others as one: a type's initialization (<see cref="Initialization"/>), or all a file may give (<see cref="Given"/>). What names it names each it names.</summary>
    /// <param name="id">A node's id.</param>
    public static bool StandsForOthers(string id) => IsInitialization(id) || IsGiven(id);

    /// <summary>The name of the member of a C# record its compiler prints each value it declares by, in the order they are declared in.</summary>
    internal const string Printing = "PrintMembers";

    /// <summary>Whether <paramref name="id"/> is a record's member that prints each value it declares (<see cref="Printing"/>), as its toolchain names it.</summary>
    /// <param name="id">A node's id.</param>
    public static bool IsPrinting(string id) => Is(id) && id.EndsWith($".{Printing}(System.Text.StringBuilder)", StringComparison.Ordinal);

    /// <summary>
    /// Whether <paramref name="id"/> is a type's initialization's (<see cref="Initialization"/>), the one rule of it: an edge from
    /// it to a member writes that member's initializer, and never reads or invokes what the member holds.
    /// </summary>
    /// <param name="id">A node's id.</param>
    public static bool IsInitialization(string id) => Is(id) && id.EndsWith(Initializing, StringComparison.Ordinal);

    /// <summary>
    /// The id the toolchain gives the declaration <paramref name="id"/> names in its container (<see cref="Of"/>): what its node
    /// is named by in an answer, for no file holds a line of it. A container's name holds no colon - an assembly's never does.
    /// </summary>
    /// <param name="id">Such an id.</param>
    /// <exception cref="ArgumentException">It is no such id.</exception>
    public static string SymbolOf(string id)
        => Is(id) && Problem(id) is null
            ? id[(id.IndexOf(':', Prefix.Length) + 1)..]
            : throw new ArgumentException($"'{id}' names no declaration only generated code declares", nameof(id));

    /// <summary>
    /// What is wrong with <paramref name="id"/>, which begins as such an id does (<see cref="Is"/>), as one (<see cref="Of"/>):
    /// its prefix, a container that holds something and no colon, a colon, and a declaration's id that holds something;
    /// null where it is so, or is no such id at all.
    /// </summary>
    /// <param name="id">A node's or a target's id.</param>
    public static string? Problem(string id)
    {
        if (!Is(id))
        {
            return null;
        }

        var colon = id.IndexOf(':', Prefix.Length);

        return colon > Prefix.Length && colon < id.Length - 1
            ? null
            : $"'{id}', which names no declaration only generated code declares: such an id is '{Prefix}', the container that declares it, which holds no colon, ':' and the id its toolchain gives it there, neither empty";
    }

    /// <summary>Whether <paramref name="id"/> is such an id (<see cref="Of"/>).</summary>
    /// <param name="id">A node's or a target's id.</param>
    public static bool Is(string id)
    {
        ArgumentNullException.ThrowIfNull(id);
        return id.StartsWith(Prefix, StringComparison.Ordinal);
    }
}
