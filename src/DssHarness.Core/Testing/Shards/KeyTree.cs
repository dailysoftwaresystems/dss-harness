namespace DssHarness.Core.Testing.Shards;

/// <summary>
/// Keys in a tree of their characters, each place counting the keys below it, and those of each length: how many keys
/// begin with any text, found in a step for each of its characters - and, of a tree of the keys read backwards
/// (<see cref="Backwards"/>), how many end with it. The one owner of telling whether a pattern with a wildcard at an end
/// matches one name alone among others, for every runner given such a pattern: doctest's filter, Boost.Test's levels.
/// </summary>
internal sealed class KeyTree
{
    /// <summary>The place each character leads to from a place; the root is 0.</summary>
    private readonly Dictionary<(int Place, char Next), int> _next = [];

    /// <summary>How many keys are below each place, itself among them.</summary>
    private readonly List<int> _below = [0];

    /// <summary>How many keys of each length are below a place.</summary>
    private readonly Dictionary<(int Place, int Length), int> _ofLength = [];

    /// <summary><paramref name="text"/> read from its end to its start.</summary>
    /// <param name="text">The text.</param>
    public static string Backwards(string text) => string.Create(text.Length, text, static (backwards, given) =>
    {
        for (var at = 0; at < given.Length; at++)
        {
            backwards[at] = given[given.Length - 1 - at];
        }
    });

    /// <summary>Adds <paramref name="key"/>, in a step for each of its characters.</summary>
    /// <param name="key">The key.</param>
    public void Add(string key)
    {
        ArgumentNullException.ThrowIfNull(key);

        var place = 0;

        Held(place, key.Length);

        foreach (var next in key)
        {
            Work.Step();

            if (!_next.TryGetValue((place, next), out var child))
            {
                child = _below.Count;
                _next[(place, next)] = child;
                _below.Add(0);
            }

            place = child;
            Held(place, key.Length);
        }
    }

    /// <summary>How many keys begin with <paramref name="start"/>, of the length <paramref name="length"/> says where it says one; in a step for each of its characters.</summary>
    /// <param name="start">What they begin with.</param>
    /// <param name="length">Their length, where only those of one are counted.</param>
    public int Count(ReadOnlySpan<char> start, int? length)
    {
        var place = 0;

        foreach (var next in start)
        {
            Work.Step();

            if (!_next.TryGetValue((place, next), out var child))
            {
                return 0;
            }

            place = child;
        }

        return length is { } of ? _ofLength.GetValueOrDefault((place, of)) : _below[place];
    }

    /// <summary>Counts a key of <paramref name="length"/> below <paramref name="place"/>.</summary>
    /// <param name="place">The place.</param>
    /// <param name="length">The key's length.</param>
    private void Held(int place, int length)
    {
        _below[place]++;
        _ofLength[(place, length)] = _ofLength.GetValueOrDefault((place, length)) + 1;
    }
}
