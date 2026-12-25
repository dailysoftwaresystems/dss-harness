namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// How a Dart file names what a library from outside the repository gives it, by what the file imports: past the prefix
/// of an import, or alone, where an import that has none lets the name through - so a name is the library's by the
/// file's own word, and never by how it is spelled. A part, whose imports are its library's, is taken to name it alone
/// and by its usual prefixes.
/// </summary>
/// <param name="addresses">What the address of each file that gives the library's names begins with: <c>package:path/</c>.</param>
/// <param name="usual">The prefixes it is usually imported by.</param>
internal sealed class DartImportedLibrary(IReadOnlyList<string> addresses, IReadOnlyList<string> usual)
{
    private readonly HashSet<string> _prefixes = new(StringComparer.Ordinal);

    /// <summary>The names its imports with no prefix show, of those that say which.</summary>
    private readonly HashSet<string> _shown = new(StringComparer.Ordinal);

    /// <summary>The names every one of its imports with neither a prefix nor a <c>show</c> hides; none where the file makes no such import.</summary>
    private HashSet<string>? _hidden;

    /// <summary>Whether the file imports it.</summary>
    public bool Imported { get; private set; }

    /// <summary>Takes an import the file makes, where it is of the library; answers whether it is.</summary>
    /// <param name="from">The addresses it names: its own, and each configuration's.</param>
    /// <param name="prefix">Its prefix; <see langword="null"/> where it has none.</param>
    /// <param name="show">The names it shows and no other; <see langword="null"/> where it does not say.</param>
    /// <param name="hide">The names it hides; <see langword="null"/> where it hides none.</param>
    public bool Import(IReadOnlyList<string> from, string? prefix, IReadOnlyList<string>? show, IReadOnlyList<string>? hide)
    {
        if (!from.Any(address => addresses.Any(begins => address.StartsWith(begins, StringComparison.Ordinal))))
        {
            return false;
        }

        Imported = true;

        if (prefix is not null)
        {
            _prefixes.Add(prefix);
        }
        else if (show is not null)
        {
            _shown.UnionWith(show.Except(hide ?? [], StringComparer.Ordinal));
        }
        else if (_hidden is null)
        {
            _hidden = new HashSet<string>(hide ?? [], StringComparer.Ordinal);
        }
        else
        {
            // Those this one hides too, and no walk of all the others hide.
            _hidden = new HashSet<string>((hide ?? []).Where(_hidden.Contains), StringComparer.Ordinal);
        }

        return true;
    }

    /// <summary>Takes the file to be a part, which may name it alone and by its usual prefixes.</summary>
    public void Part()
    {
        _prefixes.UnionWith(usual);
        _hidden = new HashSet<string>(StringComparer.Ordinal);
    }

    /// <summary>Whether the file imports the library by the prefix <paramref name="prefix"/>.</summary>
    /// <param name="prefix">A name.</param>
    public bool IsPrefix(string prefix) => _prefixes.Contains(prefix);

    /// <summary>The names of the chain <paramref name="names"/> past the library's prefix, where the first of them is one the library gives; <see langword="null"/> where it is none.</summary>
    /// <param name="names">The chain, one name at least.</param>
    public IReadOnlyList<string>? Named(IReadOnlyList<string> names)
        => Begins(names) is not { } begins ? null : begins == 0 ? names : [.. names.Skip(begins)];

    /// <summary>
    /// Where the names the library gives begin in the chain <paramref name="names"/> (<see cref="Named"/>): past its
    /// prefix, or at the first name; <see langword="null"/> where it gives none of them. Asked of the first name alone.
    /// </summary>
    /// <param name="names">The chain, one name at least.</param>
    public int? Begins(IReadOnlyList<string> names)
        => names.Count > 1 && IsPrefix(names[0]) ? 1
            : _shown.Contains(names[0]) || _hidden?.Contains(names[0]) == false ? 0
            : null;
}
