namespace DssHarness.Core.Testing.Shards;

/// <summary>Which tests are tied to one another, however many stand between two of them.</summary>
internal sealed class Ties
{
    private readonly Dictionary<string, string> _above = new(StringComparer.Ordinal);

    /// <summary>What every test tied to <paramref name="name"/> is said by, and none other.</summary>
    public string Of(string name)
    {
        var top = name;

        while (_above.TryGetValue(top, out var above))
        {
            top = above;
        }

        // Each on the way is held straight under it, so asking again is one step, however long the ties ran.
        while (_above.TryGetValue(name, out var above) && above != top)
        {
            _above[name] = top;
            name = above;
        }

        return top;
    }

    /// <summary>Ties <paramref name="one"/> and everything tied to it to <paramref name="other"/>.</summary>
    public void Tie(string one, string other)
    {
        var (first, second) = (Of(one), Of(other));

        if (!string.Equals(first, second, StringComparison.Ordinal))
        {
            _above[first] = second;
        }
    }
}
