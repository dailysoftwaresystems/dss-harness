namespace DssHarness.Core.Codebase;

/// <summary>
/// What a package's <c>exports</c> give each name under it, and its <c>imports</c> each name of its own, as TypeScript 5.9.3
/// reads them both (<c>src/compiler/moduleNameResolver.ts</c>): the one rule of which key a name picks, and of what that
/// key's targets make of it - each a file of the package or a package's name (<see cref="PackageTarget"/>). A name is written as the keys are: from the package's directory, <c>./presets/node</c>, or, of
/// <c>imports</c>, as code writes it, <c>#db</c>.
/// </summary>
/// <remarks>
/// <para>
/// The key a name picks (<c>loadModuleFromExportsOrImports</c>) is the one written as it is, where the name holds no <c>*</c>
/// and no <c>/</c> at its end. Else it is the first that takes the name of those that hold one <c>*</c> or end with <c>/</c>,
/// in the order <c>comparePatternKeys</c> puts them: the longest up to its first <c>*</c> first - that counted, and the whole
/// key where it holds none - of two as long the one with a <c>*</c>, and then the longer. A key with a <c>*</c> takes a name
/// that begins with what stands before its first one and ends with what stands after it, wherever the <c>*</c> stands; the
/// <c>*</c> is what the name holds between the two, or what both hold of it where they meet in it. A key that ends with no
/// <c>*</c> also takes a name that begins with the whole key, and what follows goes after the key's targets.
/// </para>
/// <para>
/// The key picked decides: what it gives is all the package gives the name, whether a file stands there or not. Its targets
/// (<c>getLoadModuleFromTargetExportOrImport</c>) are given in order, which of them a run takes being the lookup's to say, every <c>*</c> of one, wherever it stands, what the
/// key's stands for (<see cref="StarredText.Put"/>) - put there as it is for code, as Node puts it
/// (<c>lib/internal/modules/esm/resolve.js</c>, <c>resolvePackageTargetString</c>), and with its <c>$</c> sequences read where
/// the lookup is TypeScript's own, whose <c>replace</c> reads them; where the key took the name by its beginning, only one that
/// ends with <c>/</c> is given more after it. One whose <c>*</c>, or what follows a directory's key, holds a <c>.</c>, <c>..</c> or <c>node_modules</c> segment
/// (<see cref="Refuses"/>) gives none.
/// </para>
/// <para>
/// The keys that take a name are found in one tree of their characters (<see cref="StarredKeys"/>), in no more steps than the
/// name and the keys have characters, however many keys there are.
/// </para>
/// </remarks>
internal sealed class PackageExports
{
    /// <summary>The segments no target, after its first, and no part of a name a key leaves open may hold.</summary>
    private static readonly HashSet<string> Refused = new(StringComparer.Ordinal) { ".", "..", "node_modules" };

    private readonly IReadOnlyList<ExtractExport> _exports;
    private readonly bool _sequences;

    /// <summary>What TypeScript's order (<c>comparePatternKeys</c>) puts each key by, by its place among them (<see cref="Order"/>).</summary>
    private readonly (int Base, bool Starred, int Length)[] _orders;

    /// <summary>Each key's place among them, by the key.</summary>
    private readonly Dictionary<string, int> _named = new(StringComparer.Ordinal);

    /// <summary>The keys that take a name by how it begins and ends, each by its place.</summary>
    private readonly StarredKeys _open = new();

    /// <summary>What <paramref name="exports"/> give.</summary>
    /// <param name="exports">The keys, in the order the package writes them, each once.</param>
    /// <param name="sequences">Whether the lookup reads the <c>$</c> sequences of what a key's <c>*</c> stands for where it puts it in a target (<see cref="ExtractAddressRoot.Sequences"/>).</param>
    public PackageExports(IReadOnlyList<ExtractExport> exports, bool sequences = false)
    {
        ArgumentNullException.ThrowIfNull(exports);

        _exports = exports;
        _sequences = sequences;
        _orders = new (int Base, bool Starred, int Length)[exports.Count];

        for (var at = 0; at < exports.Count; at++)
        {
            var key = exports[at].Key;
            var star = key.IndexOf('*', StringComparison.Ordinal);

            _named.Add(key, at);
            _orders[at] = (star < 0 ? key.Length : star + 1, star >= 0, key.Length);

            // Picked by its own name alone: one with no * that names a file, and one of several that names no directory.
            if (!key.EndsWith('/') && (star < 0 || key.IndexOf('*', star + 1) >= 0))
            {
                continue;
            }

            if (star >= 0)
            {
                _open.AddStarred(key.AsSpan(0, star), key.AsSpan(star + 1), at);
            }

            if (!key.EndsWith('*'))
            {
                _open.AddBeginning(key, at);
            }
        }
    }

    /// <summary>
    /// Whether <paramref name="name"/> is a name of a package's own (<see cref="CodeImportForms.Own"/>), which the nearest
    /// <c>package.json</c>'s <c>imports</c> give a file: one that begins with <c>#</c> and holds more after it, as Node and
    /// TypeScript take a specifier there - never a package's name. The one rule of it, asked by the readers of code and of a
    /// package's manifest and by the problems of an import and of an extract's own names alike.
    /// </summary>
    /// <param name="name">The name, as it is written.</param>
    public static bool IsOwnName(string name) => name is ['#', _, ..];

    /// <summary>Whether <paramref name="target"/> is a string a key may give: one that begins <c>./</c> and holds no refused segment after it (<see cref="Refuses"/>).</summary>
    /// <param name="target">The target, as the package writes it.</param>
    public static bool IsTarget(string target)
    {
        ArgumentNullException.ThrowIfNull(target);

        return target.StartsWith("./", StringComparison.Ordinal) && !Refuses(target[2..]);
    }

    /// <summary>
    /// Whether a segment of <paramref name="path"/>, with either separator, is one no target holds after its first, and no part
    /// of a name a key leaves open: <c>.</c>, <c>..</c> or <c>node_modules</c>.
    /// </summary>
    private static bool Refuses(string path) => CodeGraphIds.Slashed(path).Split('/').Any(Refused.Contains);

    /// <summary>
    /// What the key <paramref name="name"/> picks gives it, in the order it is written, with forward separators; none where it
    /// picks no key, the key gives it none, or what it gives would be longer than any path
    /// (<see cref="CodeGraphIds.LongestPath"/>), which is told before more than that is put together. One that begins <c>./</c> is a
    /// file of the package, from its directory, as its lookup takes a path; any other, which a key of <c>imports</c> alone gives, is
    /// a package's name, or one under it, for who asks to look up as an import of it
    /// (<c>getLoadModuleFromTargetExportOrImport</c>).
    /// </summary>
    /// <param name="name">The name, as a key writes one: <c>./presets/node</c>, <c>#db</c>.</param>
    public IEnumerable<PackageTarget> TargetsOf(string name)
    {
        if (Picked(name) is not { } picked || Refuses(picked.Open))
        {
            yield break;
        }

        foreach (var target in _exports[picked.At].Targets)
        {
            if (!picked.Starred && picked.Open.Length > 0 && !target.EndsWith('/'))
            {
                continue;
            }

            var given = picked.Starred ? StarredText.Put(target, picked.Open, every: true, _sequences)
                : (long)target.Length + picked.Open.Length > CodeGraphIds.LongestPath ? null : target + picked.Open;

            if (given is null)
            {
                continue;
            }

            var named = Work.Text(CodeGraphIds.Slashed(given));

            yield return new PackageTarget(named, named.StartsWith("./", StringComparison.Ordinal));
        }
    }

    /// <summary>
    /// The key <paramref name="name"/> picks, by its place among them; what the key leaves open of it - what its <c>*</c>
    /// stands for, or what follows it - and whether that is its <c>*</c>'s. None where no key takes the name.
    /// </summary>
    private (int At, string Open, bool Starred)? Picked(string name)
    {
        if (!name.EndsWith('/') && !name.Contains('*', StringComparison.Ordinal) && _named.TryGetValue(name, out var written))
        {
            return (written, string.Empty, false);
        }

        StarredKeys.Taken? picked = null;

        foreach (var taken in _open.Taking(name))
        {
            if (picked is not { } held || Order(taken).CompareTo(Order(held)) > 0)
            {
                picked = taken;
            }
        }

        if (picked is not { } found)
        {
            return null;
        }

        // Where what stands before the * and what stands after it meet in the name, JavaScript's substring gives what both hold.
        var (from, to) = (found.Before, name.Length - found.After);

        return (found.Key, name[Math.Min(from, to)..Math.Max(from, to)], found.Starred);
    }

    /// <summary>
    /// What a key that takes a name is picked by, the greatest first: what TypeScript's order (<c>comparePatternKeys</c>) puts the
    /// key by - its length up to its first <c>*</c>, that counted, the whole key's where it holds none; whether it holds one; and
    /// its length - then, of two it does not part, as both of <c>./a*b</c> and <c>./a*c</c> take <c>./a*bc</c>, the one the package
    /// writes first, for the sort keeps their order; and, of one key, what its <c>*</c> takes before what its beginning does.
    /// </summary>
    private ((int Base, bool Starred, int Length) Key, int Written, bool ByStar) Order(StarredKeys.Taken taken) => (_orders[taken.Key], -taken.Key, taken.Starred);

    /// <summary>The name of the package <paramref name="named"/> begins with - its first name, or its first two where it is scoped - and what follows it, with no separator before it.</summary>
    internal static (string Package, string Under) Split(string named)
    {
        var slash = named.IndexOf('/', StringComparison.Ordinal);

        if (named.StartsWith('@') && slash >= 0)
        {
            slash = named.IndexOf('/', slash + 1);
        }

        return slash < 0 ? (named, string.Empty) : (named[..slash], named[(slash + 1)..]);
    }
}

/// <summary>What a key of a package's <c>exports</c>, or of its <c>imports</c>, gives a name (<see cref="PackageExports.TargetsOf"/>).</summary>
/// <param name="Named">The path from the package's directory, which begins <c>./</c>; or the package's name, or one under it.</param>
/// <param name="OfPackage">Whether it is a file of the package itself, rather than a package's name to look up as an import of it.</param>
internal readonly record struct PackageTarget(string Named, bool OfPackage);
