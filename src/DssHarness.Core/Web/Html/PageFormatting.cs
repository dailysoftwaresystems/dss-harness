namespace DssHarness.Core.Web.Html;

/// <summary>An element of formatting left open - a <c>b</c>, an <c>a</c> - which HTML opens again wherever what it stood in closed over it.</summary>
/// <param name="name">Its name.</param>
/// <param name="written">Its start tag, its attributes in order (<see cref="PageToken.AsWritten"/>).</param>
/// <param name="hidden">Whether its start tag hides it.</param>
/// <param name="order">Its place among the formatting of the page: one opened later, or opened further in, has a greater one.</param>
internal sealed class PageFormat(string name, string written, bool hidden, long order)
{
    /// <summary>Its name.</summary>
    public string Name { get; } = name;

    /// <summary>Its start tag, its attributes in order.</summary>
    public string Written { get; } = written;

    /// <summary>Whether its start tag hides it.</summary>
    public bool Hidden { get; } = hidden;

    /// <summary>Its place among the formatting of the page.</summary>
    public long Order { get; internal set; } = order;

    /// <summary>Whether it is opened again no more: an end tag, or what stands for one, closed it, or three alike were opened after it.</summary>
    public bool Ended { get; internal set; }

    /// <summary>How many blocks were stood outside it, each with a copy of it inside: what is open is the last copy, the element itself closed.</summary>
    public int Copies { get; internal set; }

    /// <summary>The list it was opened in.</summary>
    public PageFormatting List { get; internal set; } = null!;

    /// <summary>Its place in its list; null once it has ended.</summary>
    internal LinkedListNode<PageFormat>? Node { get; set; }
}

/// <summary>
/// The formatting left open inside one cell, caption, object or template, or the page itself: HTML's list of active
/// formatting elements from one marker on. Those that stand open come first, those what they stood in closed over after them
/// (<see cref="OpenEnd"/>), so what is to be opened again is one stretch of the list, never walked - a page that leaves a
/// thousand open and begins a thousand paragraphs opens a stretch a thousand times, not a million elements.
/// </summary>
/// <remarks>
/// HTML keeps three alike at the most: the oldest of four is forgotten - never opened again, though it stays open where it
/// stands until what it stands in closes (<see cref="ForgottenOf"/>).
/// </remarks>
/// <param name="first">The place its first is to have.</param>
/// <param name="outer">The formatting outside that element; null for the page's own.</param>
internal sealed class PageFormatting(long first, PageFormatting? outer)
{
    private readonly LinkedList<PageFormat> _list = new();

    /// <summary>Those of the list by their places, and the places in order.</summary>
    private readonly Dictionary<long, PageFormat> _placed = [];
    private readonly SortedSet<long> _orders = [];

    /// <summary>The places of each name's, in order: the last that stands open is asked of an ordered set, for what stands open ends at any place.</summary>
    private readonly Dictionary<string, SortedSet<long>> _named = new(StringComparer.Ordinal);

    /// <summary>For each name asked for outside, the nearest list outside that may hold one open; null where none does.</summary>
    private readonly Dictionary<string, PageFormatting?> _beyond = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<PageFormat>> _alike = new(StringComparer.Ordinal);

    /// <summary>Those forgotten and still open, by their places.</summary>
    private readonly Dictionary<long, PageFormat> _forgotten = [];

    /// <summary>Their places in order, and those of each name: which stand in what closes, and which is the innermost, is asked of an ordered set, for they are forgotten in no order.</summary>
    private readonly SortedSet<long> _forgottenOrders = [];
    private readonly Dictionary<string, SortedSet<long>> _forgottenNamed = new(StringComparer.Ordinal);

    /// <summary>
    /// The places of those hidden, in order: which is the first of a stretch is a lookup in an ordered set - the logarithm of
    /// how many are hidden - for stretches are cut and joined at any place, so no place kept beside one stays its first.
    /// </summary>
    private SortedSet<long>? _hidden;

    /// <summary>The formatting outside that element; null for the page's own.</summary>
    public PageFormatting? Outer { get; } = outer;

    /// <summary>The place from which on none stands open: each of the list there is to be opened again.</summary>
    public long OpenEnd { get; internal set; } = first;

    /// <summary>The place of the last; null where the list is empty.</summary>
    public long? Last => _list.Last?.Value.Order;

    /// <summary>Adds one, the last.</summary>
    public void Add(PageFormat format)
    {
        format.Node = _list.AddLast(format);
        format.List = this;
        _placed.Add(format.Order, format);
        _orders.Add(format.Order);

        if (!_named.TryGetValue(format.Name, out var orders))
        {
            _named[format.Name] = orders = [];
        }

        orders.Add(format.Order);

        if (format.Hidden)
        {
            (_hidden ??= []).Add(format.Order);
        }

        ForgetTheOldestAlike(format);
    }

    /// <summary>Forgets the oldest of those written as <paramref name="format"/>, just opened, is, where there are more than HTML keeps.</summary>
    private void ForgetTheOldestAlike(PageFormat format)
    {
        const int KeptAlike = 3;

        if (!_alike.TryGetValue(format.Written, out var alike))
        {
            _alike[format.Written] = alike = [];
        }

        alike.RemoveAll(one => one.Ended);
        alike.Add(format);

        if (alike.Count > KeptAlike)
        {
            var oldest = alike.MinBy(one => one.Order)!;
            End(oldest);

            if (oldest.Order < OpenEnd)
            {
                _forgotten.Add(oldest.Order, oldest);
                _forgottenOrders.Add(oldest.Order);

                if (!_forgottenNamed.TryGetValue(oldest.Name, out var orders))
                {
                    _forgottenNamed[oldest.Name] = orders = [];
                }

                orders.Add(oldest.Order);
            }
        }
    }

    /// <summary>The innermost of <paramref name="name"/> forgotten and still open; null where there is none.</summary>
    public PageFormat? ForgottenOf(string name)
        => _forgottenNamed.TryGetValue(name, out var orders) && orders.Count > 0 ? _forgotten[orders.Max] : null;

    /// <summary>All from the place <paramref name="from"/> on open no more: to be opened again, those not ended.</summary>
    public void CloseFrom(long from)
    {
        OpenEnd = Math.Min(OpenEnd, from);

        while (_forgottenOrders.Count > 0 && _forgottenOrders.Max >= from)
        {
            Close(_forgotten[_forgottenOrders.Max]);
        }
    }

    /// <summary>Closes <paramref name="format"/>, forgotten and still open: it is open no more.</summary>
    public void Close(PageFormat format)
    {
        _forgotten.Remove(format.Order);
        _forgottenOrders.Remove(format.Order);
        _forgottenNamed[format.Name].Remove(format.Order);
    }

    /// <summary>Those after <paramref name="format"/> and before the place <paramref name="end"/>, in order, those forgotten and still open among them.</summary>
    public List<PageFormat> Between(PageFormat format, long end)
    {
        var between = new List<PageFormat>();

        for (var at = format.Node!.Next; at is not null && at.Value.Order < end; at = at.Next)
        {
            between.Add(at.Value);
        }

        if (_forgottenOrders.Count > 0 && end > format.Order + 1)
        {
            between.AddRange(_forgottenOrders.GetViewBetween(format.Order + 1, end - 1).Select(order => _forgotten[order]));
            between.Sort((one, other) => one.Order.CompareTo(other.Order));
        }

        return between;
    }

    /// <summary>The last of <paramref name="name"/> not ended; null where there is none.</summary>
    public PageFormat? LastOf(string name)
        => _named.TryGetValue(name, out var orders) && orders.Count > 0 ? _placed[orders.Max] : null;

    /// <summary>The innermost of those from <paramref name="from"/> to <paramref name="to"/>, open, where it is one forgotten; null where it is not.</summary>
    public PageFormat? ForgottenInnermost(long from, long to)
    {
        if (_forgottenOrders.Count == 0 || _forgottenOrders.GetViewBetween(from, to).Max is var last && !_forgotten.ContainsKey(last))
        {
            return null;
        }

        // Its last asked for, never how many it holds: a view of a set counts itself one by one.
        return _orders.GetViewBetween(last, to).Max < last ? _forgotten[last] : null;
    }

    /// <summary>The innermost of <paramref name="name"/> that stands open, forgotten or not; null where none does.</summary>
    private PageFormat? OpenOf(string name)
    {
        PageFormat? open = null;

        if (_named.TryGetValue(name, out var orders) && orders.Count > 0 && orders.Min < OpenEnd)
        {
            open = _placed[orders.GetViewBetween(orders.Min, OpenEnd - 1).Max];
        }

        return ForgottenOf(name) is { } forgotten && forgotten.Order > (open?.Order ?? long.MinValue) ? forgotten : open;
    }

    /// <summary>
    /// The innermost of <paramref name="name"/> that stands open in a list outside this one; null where none does. A list
    /// found to hold none is passed by from then on: nothing is opened in a list while another stands inside it.
    /// </summary>
    /// <param name="name">The name.</param>
    /// <param name="looked">How many lists were looked at.</param>
    public PageFormat? OpenOutside(string name, out int looked)
    {
        var passed = new List<PageFormatting>();
        var at = this;
        PageFormatting? holds;
        PageFormat? open;

        do
        {
            passed.Add(at);
            holds = at._beyond.TryGetValue(name, out var known) ? known : at.Outer;
            open = holds?.OpenOf(name);
            at = holds;
        }
        while (at is not null && open is null);

        foreach (var list in passed)
        {
            list._beyond[name] = holds;
        }

        looked = passed.Count;
        return open;
    }

    /// <summary>Ends <paramref name="format"/>: it is opened again no more.</summary>
    public void End(PageFormat format)
    {
        _list.Remove(format.Node!);
        format.Node = null;
        format.Ended = true;
        _placed.Remove(format.Order);
        _orders.Remove(format.Order);
        _named[format.Name].Remove(format.Order);

        if (format.Hidden)
        {
            _hidden!.Remove(format.Order);
        }
    }

    /// <summary>The place of the first hidden one from <paramref name="from"/> to <paramref name="to"/>; null where none is.</summary>
    public long? FirstHidden(long from, long to)
    {
        if (_hidden is not { Count: > 0 } hidden)
        {
            return null;
        }

        var between = hidden.GetViewBetween(from, to);
        return between.Min is var first && first >= from && first <= to && hidden.Contains(first) ? first : null;
    }

    /// <summary>Puts <paramref name="format"/> right after the last of <paramref name="inner"/>, which follow it, in order: each takes the place of the one before it.</summary>
    public void MoveIn(PageFormat format, IReadOnlyList<PageFormat> inner)
    {
        if (inner.Count == 0)
        {
            return;
        }

        IReadOnlyList<PageFormat> after = [.. inner, format];
        long[] places = [format.Order, .. inner.Select(one => one.Order)];

        foreach (var one in after)
        {
            _placed.Remove(one.Order);
            _orders.Remove(one.Order);
            _named[one.Name].Remove(one.Order);

            if (one.Hidden)
            {
                _hidden!.Remove(one.Order);
            }
        }

        for (var at = 0; at < places.Length; at++)
        {
            after[at].Order = places[at];
            _placed.Add(places[at], after[at]);
            _orders.Add(places[at]);
            _named[after[at].Name].Add(places[at]);

            if (after[at].Hidden)
            {
                _hidden!.Add(places[at]);
            }
        }

        _list.Remove(format.Node!);
        _list.AddAfter(inner[^1].Node!, format.Node!);
    }
}
