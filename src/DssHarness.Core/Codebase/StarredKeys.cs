namespace DssHarness.Core.Codebase;

/// <summary>
/// Keys that take a name by how it begins and ends, in one tree of their characters: the one lookup of the patterns a
/// package's <c>exports</c> (<see cref="PackageExports"/>) and a TypeScript project's <c>paths</c> (<see cref="PathMappings"/>)
/// are written as. It answers every key that takes a name; which of them the name picks is its reader's rule, for the two
/// read theirs apart.
/// </summary>
/// <remarks>
/// Each key is read once, a step a character (<see cref="Work.Step"/>): its characters up to its <c>*</c>, and from there what
/// follows the <c>*</c> from its end. A name is looked up a step a character along it, and from each place a <c>*</c> stands at
/// a step a character back from its own end: each step comes to a place of the tree no other does, so a lookup takes no more
/// steps than the name and the keys have characters, however many keys there are.
/// </remarks>
internal sealed class StarredKeys
{
    /// <summary>The place every key begins at.</summary>
    private const int Top = 0;

    /// <summary>Each place below another, by the place above it and the character it adds.</summary>
    private readonly Dictionary<(int Above, char Adds), int> _below = [];

    /// <summary>Where what follows a key's <c>*</c> is read from, back from its end, by the place what stands before that <c>*</c> comes to.</summary>
    private readonly Dictionary<int, int> _starred = [];

    /// <summary>The key that ends at a place: read whole, or up to its <c>*</c> and then back from its end.</summary>
    private readonly Dictionary<int, int> _ends = [];

    /// <summary>The number of the place made last.</summary>
    private int _last = Top;

    /// <summary>A key that takes a name.</summary>
    /// <param name="Key">The key, by the number it was added with.</param>
    /// <param name="Before">How many characters of the name's beginning are the key's: those before its <c>*</c>, or all it has.</param>
    /// <param name="After">How many of the name's end are: those after its <c>*</c>. The two may meet in the name, which is its reader's to say.</param>
    /// <param name="Starred">Whether it is by its <c>*</c>, not by its beginning alone.</param>
    public readonly record struct Taken(int Key, int Before, int After, bool Starred);

    /// <summary>Adds the key <paramref name="at"/>, which takes each name that begins with <paramref name="before"/> and ends with <paramref name="after"/>: the two sides of its <c>*</c>.</summary>
    /// <param name="before">What stands before its <c>*</c>.</param>
    /// <param name="after">What stands after it.</param>
    /// <param name="at">The key's number.</param>
    public void AddStarred(ReadOnlySpan<char> before, ReadOnlySpan<char> after, int at)
    {
        var place = Put(Top, before, back: false);

        if (!_starred.TryGetValue(place, out var from))
        {
            _starred[place] = from = ++_last;
        }

        _ends.Add(Put(from, after, back: true), at);
    }

    /// <summary>Adds the key <paramref name="at"/>, which takes each name that begins with <paramref name="beginning"/>.</summary>
    /// <param name="beginning">The whole key.</param>
    /// <param name="at">The key's number.</param>
    public void AddBeginning(ReadOnlySpan<char> beginning, int at) => _ends.Add(Put(Top, beginning, back: false), at);

    /// <summary>The keys that take <paramref name="name"/>: those that stand for the fewest of its first characters first, and of those before one <c>*</c> the shortest after it first.</summary>
    /// <param name="name">The name.</param>
    public IEnumerable<Taken> Taking(string name)
    {
        var place = Top;

        for (var read = 0; ; read++)
        {
            if (_starred.TryGetValue(place, out var after))
            {
                foreach (var (key, length) in Ending(after, name))
                {
                    yield return new Taken(key, read, length, Starred: true);
                }
            }

            if (_ends.TryGetValue(place, out var begun))
            {
                yield return new Taken(begun, read, 0, Starred: false);
            }

            if (read == name.Length)
            {
                yield break;
            }

            Work.Step();

            if (!_below.TryGetValue((place, name[read]), out place))
            {
                yield break;
            }
        }
    }

    /// <summary>The keys what follows whose <c>*</c> is read from the place <paramref name="after"/> that <paramref name="name"/> ends with, each with how long that is, the shortest first.</summary>
    private IEnumerable<(int Key, int Length)> Ending(int after, string name)
    {
        var place = after;

        for (var read = 0; ; read++)
        {
            if (_ends.TryGetValue(place, out var key))
            {
                yield return (key, read);
            }

            if (read == name.Length)
            {
                yield break;
            }

            Work.Step();

            if (!_below.TryGetValue((place, name[^(read + 1)]), out place))
            {
                yield break;
            }
        }
    }

    /// <summary>The place the characters of <paramref name="text"/> come to from <paramref name="from"/> - read from its end where <paramref name="back"/> - each place made where none is, a step each.</summary>
    private int Put(int from, ReadOnlySpan<char> text, bool back)
    {
        var place = from;

        for (var read = 0; read < text.Length; read++)
        {
            Work.Step();

            var adds = text[back ? ^(read + 1) : read];

            if (!_below.TryGetValue((place, adds), out var next))
            {
                _below[(place, adds)] = next = ++_last;
            }

            place = next;
        }

        return place;
    }
}
