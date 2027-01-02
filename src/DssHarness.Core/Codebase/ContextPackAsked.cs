namespace DssHarness.Core.Codebase;

/// <summary>
/// The context pack of a step's work, or of a side-task's message, where nothing of it is pushed: made as its first page is
/// asked - most are never asked - and once, whoever asks beside it waiting for the one made. A making its call was stopped in,
/// or that failed, is that call's alone: the next to ask makes it.
/// </summary>
/// <param name="make">Makes the pack, from the view its work began with.</param>
internal sealed class ContextPackAsked(Func<ContextPack> make)
{
    private readonly Lock _asking = new();
    private ContextPack? _made;
    private bool _ended;

    /// <summary>The pack's pages, the pack made where it is not yet; null where it holds none.</summary>
    /// <exception cref="InvalidOperationException">The view it is made from was let go before a page of it was asked.</exception>
    public GraphTextPages? Pages
        => TryPages(out var pages) ? pages : throw new InvalidOperationException("the context pack can no longer be made: the view it is made from was let go");

    /// <summary>
    /// As <see cref="Pages"/>, for whoever may ask as it ends: false, and nothing made, where it was ended before a page of it was
    /// asked.
    /// </summary>
    /// <param name="pages">The pack's pages; null where it holds none.</param>
    public bool TryPages(out GraphTextPages? pages)
    {
        lock (_asking)
        {
            if (_made is null && _ended)
            {
                pages = null;
                return false;
            }

            pages = (_made ??= make()).Paged;
            return true;
        }
    }

    /// <summary>Ends the making and the laying of its pages, once none is under way: what it is made from may be let go after.</summary>
    public void End()
    {
        lock (_asking)
        {
            _ended = true;
            _made?.Paged?.End();
        }
    }
}
