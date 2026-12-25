namespace DssHarness.Core.Codebase;

/// <summary>One place of a file's code that names a declaration outside the repository (<see cref="ICodeGraphExtractor.OutsideNamesOf"/>).</summary>
/// <param name="Name">The declaration's qualified name, its places parted by dots.</param>
/// <param name="From">The node whose code names it; <see langword="null"/> where that is the file's top.</param>
/// <param name="Kind">How it does: a kind of edge (<see cref="CodeEdgeKinds"/>).</param>
/// <param name="Line">The line it does on.</param>
public sealed record CodeOutsideNaming(string Name, QualifiedName? From, string Kind, int Line)
{
    /// <summary>Another name code may ask it by: a method's as a member of the type of its first parameter, which it may extend; <see langword="null"/> where it has none.</summary>
    public string? On { get; init; }
}

/// <summary>
/// The id of a declaration no file of the repository holds, as a resolver binds a reference to one: <c>outside:</c>, the
/// container its toolchain says it is declared in - a package, a module, a library - and the id its toolchain gives the
/// declaration there; one id however a reference names it, so a call of a framework's member is told by what it calls and
/// never by a name. The one rule of it: a resolver writes it (<see cref="ExtractReference.Targets"/>) and the linker reads a
/// target so made as no node of the repository's, counted outside. Each language's resolver says what its container and
/// its id are.
/// </summary>
public static class CodeGraphOutside
{
    /// <summary>What every outside id begins with.</summary>
    public const string Prefix = "outside:";

    /// <summary>The outside id of the declaration <paramref name="symbol"/> of the container <paramref name="container"/>.</summary>
    /// <param name="container">The name of what declares it, as its toolchain names it.</param>
    /// <param name="symbol">The declaration's id there, as its toolchain gives it.</param>
    public static string Of(string container, string symbol)
    {
        ArgumentException.ThrowIfNullOrEmpty(container);
        ArgumentException.ThrowIfNullOrEmpty(symbol);
        return $"{Prefix}{container}:{symbol}";
    }

    /// <summary>The declaration's id in its container, as its toolchain gives it, of <paramref name="id"/>, an outside id.</summary>
    /// <param name="id">An outside id.</param>
    public static string SymbolOf(string id)
    {
        ArgumentNullException.ThrowIfNull(id);
        return id[(id.IndexOf(':', Prefix.Length) + 1)..];
    }

    /// <summary>Whether <paramref name="id"/> is an outside id (<see cref="Of"/>).</summary>
    /// <param name="id">A target's id.</param>
    public static bool Is(string id) => id.StartsWith(Prefix, StringComparison.Ordinal);
}
