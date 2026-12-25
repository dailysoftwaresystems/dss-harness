using System.Collections.Immutable;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// Names kept each at a place of its own, taken in and let go of one at a time, and handed as they stand (<see cref="Now"/>): a
/// look at them costs the names asked of it, however many are kept, and answers of the moment it was handed whatever is kept
/// after - on any thread, for what it holds never changes.
/// </summary>
internal sealed class FlowPlacedNames
{
    private ImmutableSortedDictionary<int, string> _at = ImmutableSortedDictionary<int, string>.Empty;

    /// <summary>For each name kept: at how many places.</summary>
    private ImmutableDictionary<string, int> _places = ImmutableDictionary.Create<string, int>(StringComparer.Ordinal);

    /// <summary>The names as they stand now, each once, in the order of their places.</summary>
    public FlowNames Now
    {
        get
        {
            var (at, places) = (_at, _places);
            return new FlowNames(places.ContainsKey, () => at.Values.Distinct(StringComparer.Ordinal));
        }
    }

    /// <summary>
    /// The names as they stand now, apart from these: what is kept in the copy is never kept here, nor the other way, and the
    /// copy costs nothing of what is kept, for what it holds never changes.
    /// </summary>
    public FlowPlacedNames Copy() => new() { _at = _at, _places = _places };

    /// <summary>Keeps <paramref name="name"/> at <paramref name="place"/> in the place of what was kept there; nothing there where it is null.</summary>
    /// <param name="place">The place.</param>
    /// <param name="name">The name; null for none.</param>
    public void Keep(int place, string? name)
    {
        var was = _at.GetValueOrDefault(place);

        if (string.Equals(was, name, StringComparison.Ordinal))
        {
            return;
        }

        if (was is not null)
        {
            _at = _at.Remove(place);
            _places = _places[was] == 1 ? _places.Remove(was) : _places.SetItem(was, _places[was] - 1);
        }

        if (name is not null)
        {
            _at = _at.Add(place, name);
            _places = _places.SetItem(name, _places.GetValueOrDefault(name) + 1);
        }
    }
}
