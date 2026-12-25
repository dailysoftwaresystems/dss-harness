using System.Collections.Concurrent;

namespace DssHarness.Core.Walks;

/// <summary>
/// What a value may be: something said of it as it is, or any of several said elsewhere, held as they are, none copied. What is
/// asked of one that may be any of several is asked of each of them once and kept, so one made of others at every depth is made
/// and asked in work linear in them. One made while keys that ask for one another are read (<see cref="JoinedRing{TSelf, TAsked}"/>)
/// is open until they close: what it may be is not all known, and what is asked of it is noted and answered as they do.
/// </summary>
/// <remarks>
/// One that closed may hold itself below what it is asked for - a list whose items are the list, an object a member of which is
/// the object - and never among what it may be any of. So what goes down one by what it answers ends only where its own questions
/// do, as the steps of a path; and nothing here goes down one by itself: two are one where they are the same instance.
/// </remarks>
/// <typeparam name="TSelf">The type itself.</typeparam>
/// <typeparam name="TAsked">What may be asked of one: each question answered by another of the type, or by none.</typeparam>
public abstract class Joined<TSelf, TAsked>
    where TSelf : Joined<TSelf, TAsked>
    where TAsked : struct, IEquatable<TAsked>
{
    /// <summary>What was asked of each of <see cref="Among"/>, and answered, by what was asked (<see cref="OfEach"/>); made when something first is.</summary>
    private ConcurrentDictionary<TAsked, TSelf?>? _answers;

    /// <summary>One said as it is, whose answers are <paramref name="parts"/>: kept by a ring any of them is open in.</summary>
    /// <param name="parts">Each other it answers with that was made before it.</param>
    private protected Joined(IEnumerable<TSelf> parts)
    {
        Among = [];
        MayHoldItself = JoinedRing<TSelf, TAsked>.Enter((TSelf)this, [.. parts], own: true);
    }

    /// <summary>
    /// One that may be any of <paramref name="among"/>: open where any of them is, and else closed at once, what is known of it
    /// taken from them (<see cref="Settle"/>) - the one place a value that may be any of several is settled or left open.
    /// </summary>
    /// <param name="among">Those it may be any of.</param>
    private protected Joined(IReadOnlyList<TSelf> among)
    {
        Among = [];

        if (!JoinedRing<TSelf, TAsked>.Enter((TSelf)this, among, own: false))
        {
            Close(among);
        }
    }

    /// <summary>
    /// One <paramref name="ring"/> is to say, open in it from the moment it is made: what it may be is not known, so it may be
    /// anything, until the ring closes it.
    /// </summary>
    /// <param name="ring">The ring it is open in.</param>
    private protected Joined(JoinedRing<TSelf, TAsked> ring)
    {
        ArgumentNullException.ThrowIfNull(ring);

        Among = [];
        _ = ring.Opening((TSelf)this);
    }

    /// <summary>Those it may be any of; none where it is said as it is, and while it is open.</summary>
    internal IReadOnlyList<TSelf> Among { get; private set; }

    /// <summary>What the ring it was made in knows of it; null once that closed, and where it was made in none.</summary>
    internal JoinedRing<TSelf, TAsked>.Open? Opened { get; set; }

    /// <summary>Whether what it may be is not all known yet: it was made of what keys that ask for one another are read for.</summary>
    internal bool IsOpen => Opened is { Own: false };

    /// <summary>Whether it closed with nothing it may be: each that would hold it holds nothing there.</summary>
    internal bool HoldsNothing { get; private set; }

    /// <summary>
    /// Whether it may hold itself below what it is asked for: one said as it is whose answers a ring held open as it was made - each that
    /// holds itself does so through one - or one closed as any of such.
    /// </summary>
    internal bool MayHoldItself { get; private set; }

    /// <summary>Whether one said as it is says something whatever its answers hold; else it does only where one of them does.</summary>
    internal virtual bool Stands => true;

    /// <summary>
    /// Whether every answer to <paramref name="asked"/> answers it with itself - what a value is where it is not of a kind is of that
    /// kind no more - so what is asked twice is asked once; never where an answer may be asked it as anything else is, as a member of a member.
    /// </summary>
    internal virtual bool AnswersItself(TAsked asked) => false;

    /// <summary>
    /// Whether every answer to <paramref name="before"/> answers <paramref name="asked"/> as the one that gave it does - a member of what
    /// a value is where it is not null is that member of the value - so it is asked of that one instead.
    /// </summary>
    internal virtual bool AnswersAsBefore(TAsked before, TAsked asked) => false;

    /// <summary>What one said as it is answers to <paramref name="asked"/>; null where nothing.</summary>
    internal abstract TSelf? Answer(TAsked asked);

    /// <summary>The one that may be any of <paramref name="found"/>, the answers of those this one may be any of; null where there is none.</summary>
    private protected abstract TSelf? Join(IEnumerable<TSelf> found);

    /// <summary>
    /// Takes what is known at once of one that may be any of <paramref name="among"/>, each of them closed: as a ring closes it, or
    /// as it is made where it is not open - before the type's own constructor, so it reads nothing but <paramref name="among"/>.
    /// </summary>
    private protected abstract void Settle(IReadOnlyList<TSelf> among);

    /// <summary>Closes it as any of <paramref name="among"/>, each closed before it.</summary>
    internal void Close(IReadOnlyList<TSelf> among)
    {
        Among = among;
        MayHoldItself = among.Any(each => each.MayHoldItself);
        Settle(among);
    }

    /// <summary>Closes it as one that holds nothing.</summary>
    internal void CloseEmpty() => HoldsNothing = true;

    /// <summary>Keeps <paramref name="answer"/>, what it was found to answer to <paramref name="asked"/> as a ring closed.</summary>
    internal void Keep(TAsked asked, TSelf? answer) => _ = Answers().TryAdd(asked, answer);

    /// <summary>Whether it was asked <paramref name="asked"/> before, and what it answered.</summary>
    internal bool TryAnswered(TAsked asked, out TSelf? answered)
    {
        answered = null;

        return _answers is { } answers && answers.TryGetValue(asked, out answered);
    }

    /// <summary>
    /// What it answers to <paramref name="asked"/>, one that may be any of several with what each of them does, together; null where
    /// nothing. While it is open, one the ring answers as it closes (<see cref="JoinedRing{TSelf, TAsked}"/>), never null.
    /// </summary>
    internal TSelf? Ask(TAsked asked)
    {
        if (IsOpen)
        {
            return Opened!.Ring.Link((TSelf)this, asked);
        }

        return Among.Count > 0 ? OfEach(asked) : Answer(asked) is { HoldsNothing: false } answer ? answer : null;
    }

    /// <summary>
    /// What each it may be any of answers to <paramref name="asked"/>, together: asked of each once, and kept. However deep one
    /// is made of others, they are answered from the innermost out on a stack of the walk's own
    /// (<see cref="Memo{TKey, TAnswer}"/>), never a call inside a call: a thread's stack that deep is gone through whole by every
    /// collection the runtime makes while it stands.
    /// </summary>
    private TSelf? OfEach(TAsked asked)
        => TryAnswered(asked, out var kept)
            ? kept
            : new Memo<TSelf, TSelf?>(
                each => each.TryAnswered(asked, out _) ? [] : Work.Each(each.Among),
                (each, found) => each.Among.Count == 0
                    ? each.Ask(asked)
                    : each.TryAnswered(asked, out var answered)
                        ? answered
                        : each.Answers().GetOrAdd(asked, each.Join(found.OfType<TSelf>())),
                static _ => null,
                ReferenceEqualityComparer.Instance).Of((TSelf)this);

    /// <summary>What it was asked, made once.</summary>
    private ConcurrentDictionary<TAsked, TSelf?> Answers() => LazyInitializer.EnsureInitialized(ref _answers, () => new(1, 1));
}
