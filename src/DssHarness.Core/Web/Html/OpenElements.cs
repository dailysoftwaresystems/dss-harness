using System.Numerics;
using System.Runtime.InteropServices;

namespace DssHarness.Core.Web.Html;

/// <summary>
/// The elements open where a reader of markup's tokens stands, the innermost last: which of a name, or of a kind, is the
/// nearest is answered without walking them, however deep the markup nests - each name and each kind keeps the places of its
/// own - so what a tag closes is found in the same work at any depth.
/// </summary>
/// <typeparam name="T">What the reader keeps of an element.</typeparam>
internal sealed class OpenElements<T>
{
    /// <summary>How many kinds there are.</summary>
    private static readonly int KindCount = BitOperations.Log2((uint)Enum.GetValues<HtmlKinds>().Max()) + 1;

    private readonly List<(string Name, HtmlKinds Kinds, T Item, bool Gone)> _open = [];
    private readonly Dictionary<string, List<int>> _named = new(StringComparer.Ordinal);
    private readonly List<int>[] _kinds = [.. Enumerable.Range(0, KindCount).Select(_ => new List<int>())];

    /// <summary>How many places there are, those of elements taken out from among the others counted.</summary>
    public int Count => _open.Count;

    /// <summary>What is kept of the element at <paramref name="index"/>.</summary>
    public T this[int index] => _open[index].Item;

    /// <summary>What is kept of the innermost element.</summary>
    public T Top => _open[^1].Item;

    /// <summary>The innermost element's name; empty where none is open.</summary>
    public string TopName => _open.Count > 0 ? _open[^1].Name : string.Empty;

    /// <summary>Opens an element inside the innermost one.</summary>
    /// <param name="name">Its name, as HTML names it.</param>
    /// <param name="kinds">What it is to those open around it.</param>
    /// <param name="item">What is kept of it.</param>
    /// <returns>Its place.</returns>
    public int Push(string name, HtmlKinds kinds, T item)
    {
        var index = _open.Count;
        _open.Add((name, kinds, item, false));
        (CollectionsMarshal.GetValueRefOrAddDefault(_named, name, out _) ??= []).Add(index);

        for (var left = (uint)kinds; left != 0; left &= left - 1)
        {
            _kinds[BitOperations.TrailingZeroCount(left)].Add(index);
        }

        return index;
    }

    /// <summary>Closes the innermost element: what was kept of it.</summary>
    public T Pop()
    {
        var item = _open[^1].Item;
        Drop();

        // One taken out from under it is no element open: never the innermost.
        while (_open.Count > 0 && _open[^1].Gone)
        {
            Drop();
        }

        return item;
    }

    /// <summary>Takes the element at <paramref name="index"/> out from among the others, which stay open and keep their places.</summary>
    public void TakeOut(int index)
    {
        if (index == _open.Count - 1)
        {
            Pop();
            return;
        }

        _open[index] = _open[index] with { Gone = true };
    }

    /// <summary>The place of the nearest element of <paramref name="name"/>; -1 where none is open.</summary>
    public int Nearest(string name) => _named.TryGetValue(name, out var places) ? Nearest(places) : -1;

    /// <summary>The place of the nearest element of the one kind <paramref name="kind"/>; -1 where none is open.</summary>
    public int Nearest(HtmlKinds kind) => Nearest(_kinds[BitOperations.TrailingZeroCount((uint)kind)]);

    /// <summary>The place of the nearest element of <paramref name="name"/> no further out than the nearest of <paramref name="barrier"/>; -1 where there is none.</summary>
    public int Within(string name, HtmlKinds barrier) => Nearest(name) is var index && index >= Nearest(barrier) ? index : -1;

    /// <summary>The place of the element open next inside the one at <paramref name="index"/>; -1 where it is the innermost.</summary>
    public int Inside(int index)
    {
        do
        {
            index++;
        }
        while (index < _open.Count && _open[index].Gone);

        return index < _open.Count ? index : -1;
    }

    /// <summary>The place at or nearest outside <paramref name="index"/> of an element still open.</summary>
    public int AtOrOutside(int index)
    {
        while (_open[index].Gone)
        {
            index--;
        }

        return index;
    }

    private int Nearest(List<int> places)
    {
        while (places.Count > 0 && _open[places[^1]].Gone)
        {
            places.RemoveAt(places.Count - 1);
        }

        return places.Count > 0 ? places[^1] : -1;
    }

    /// <summary>The last place, and what its name and its kinds keep of it.</summary>
    private void Drop()
    {
        var index = _open.Count - 1;
        var (name, kinds, _, _) = _open[index];
        Forget(_named[name], index);

        for (var left = (uint)kinds; left != 0; left &= left - 1)
        {
            Forget(_kinds[BitOperations.TrailingZeroCount(left)], index);
        }

        _open.RemoveAt(index);
    }

    private static void Forget(List<int> places, int index)
    {
        if (places.Count > 0 && places[^1] == index)
        {
            places.RemoveAt(places.Count - 1);
        }
    }
}
