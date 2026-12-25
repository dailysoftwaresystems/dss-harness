using System.Text;

namespace DssHarness.Core.FileSystem;

/// <summary>
/// One segment of a pattern matched over the key a check that refuses compares names by (<see cref="PathCase.Refusing"/>):
/// where the pattern's letters, as written, match a name, the key of every spelling a file system takes for that name is
/// matched, so a refusal by a pattern misses no spelling of what it refuses. Its literal text is keyed a run at a time; a
/// <c>*</c> matches any run of the key's characters; a <c>?</c> matches what one character of a name may key to - nothing,
/// for a default-ignorable one, up to <see cref="UnicodeFolding.Widest"/> characters, as <c>ß</c> keys to <c>ss</c> - and a
/// run of them together what as many may; every other character - a bracket among them - is the character it is: a pattern
/// that holds a choice or a class is matched over the key by its own reading (<see cref="Repository.GlobPlaces"/>). Refusing more than the pattern's letters say is the
/// safe side; refusing less is no refusal.
/// </summary>
/// <remarks>
/// The key of a name is the keys of its pieces side by side only where nothing the key orders moves across where they meet
/// (<see cref="UnicodeFolding.Bounded"/>): a literal run beside a wildcard meets it at a character of class 0 at every step
/// of the key, or the marks the wildcard matches may be ordered into it. A segment with a literal run that does not is one
/// the key cannot match soundly, and reads as why (<see cref="Read"/>). A segment is read in steps linear in it, and a name
/// matched in steps linear in the name: each piece of the segment weighed once at each place of it.
/// </remarks>
internal sealed class KeyedSegment
{
    private readonly Piece[] _pieces;

    private KeyedSegment(Piece[] pieces) => _pieces = pieces;

    /// <summary>
    /// <paramref name="segment"/> read to be matched over the key; or why the key cannot match it soundly, and no segment: a
    /// literal run of it beside a wildcard that may key together with what the wildcard matches, at the side it meets it.
    /// </summary>
    /// <param name="segment">The segment, as written: no separator in it.</param>
    public static (KeyedSegment? Segment, string? Unsound) Read(string segment)
    {
        ArgumentNullException.ThrowIfNull(segment);

        // The segment as pieces: each literal run whole, each run of wildcards side by side one run - the two kinds in
        // turn, so a run of wildcards stands at each side of a literal run but at the segment's ends.
        var read = new List<(string? Text, Run? Wildcards)>();
        var literal = new StringBuilder();
        var star = false;
        var units = 0;

        foreach (var character in segment)
        {
            Work.Step();

            if (character is '*' or '?')
            {
                EndLiteral();
                star |= character == '*';
                units += character == '?' ? 1 : 0;
                continue;
            }

            EndWildcards();
            literal.Append(character);
        }

        EndWildcards();
        EndLiteral();

        var pieces = new List<Piece>();

        for (var at = 0; at < read.Count; at++)
        {
            if (read[at].Text is not { } text)
            {
                pieces.Add(read[at].Wildcards!);
                continue;
            }

            var (soundAtStart, soundAtEnd) = UnicodeFolding.Bounded(text);

            if (at > 0 && !soundAtStart)
            {
                return (null, Unsound(text, "after", "beginning"));
            }

            if (at + 1 < read.Count && !soundAtEnd)
            {
                return (null, Unsound(text, "before", "ending"));
            }

            pieces.Add(new Literal(UnicodeFolding.Key(text)));
        }

        return (new KeyedSegment([.. pieces]), null);

        // The literal run read so far, ended where a wildcard follows it.
        void EndLiteral()
        {
            if (literal.Length > 0)
            {
                read.Add((literal.ToString(), null));
                literal.Clear();
            }
        }

        // The run of wildcards read so far, ended where literal text follows it.
        void EndWildcards()
        {
            if (star || units > 0)
            {
                read.Add((null, new Run(star ? null : units * UnicodeFolding.Widest)));
                star = false;
                units = 0;
            }
        }

    }

    /// <summary>Why the key matches no pattern soundly that holds <paramref name="text"/> where what stands beside it may key together with it, to follow the pattern's own text.</summary>
    /// <param name="text">The text, as the pattern holds it.</param>
    /// <param name="where">Which side of a wildcard it stands on: <c>after</c>, <c>before</c>.</param>
    /// <param name="side">Which end of it meets the wildcard: <c>beginning</c>, <c>ending</c>.</param>
    internal static string Unsound(string text, string where, string side)
        => $"holds '{text}' right {where} a wildcard, {side} with a mark of a canonical class other than 0 once decomposed (an accented letter's), an iota or half of a surrogate pair, which "
            + "the key a refusal compares names by may join to what the wildcard matches, so no match of it is sure";

    /// <summary>
    /// Whether <paramref name="keyed"/> - a name's key (<see cref="PathCase.Refusing"/>) - is matched: the pieces in turn,
    /// the places of the name each may end at weighed from those the one before ended at.
    /// </summary>
    /// <param name="keyed">The key of one name.</param>
    public bool Matches(string keyed)
    {
        ArgumentNullException.ThrowIfNull(keyed);

        var ended = new bool[keyed.Length + 1];
        var next = new bool[keyed.Length + 1];
        ended[0] = true;

        foreach (var piece in _pieces)
        {
            Array.Clear(next);

            switch (piece)
            {
                case Literal { Keyed: var text }:
                    for (var place = 0; place + text.Length <= keyed.Length; place++)
                    {
                        Work.Step();
                        next[place + text.Length] = ended[place] && keyed.AsSpan(place).StartsWith(text, StringComparison.Ordinal);
                    }

                    break;

                case Run { Most: var most }:
                    // A place is reached where a place no further back than the run may reach ended one before: a count of
                    // those within reach, kept as the place moves on.
                    var within = 0;

                    for (var place = 0; place <= keyed.Length; place++)
                    {
                        Work.Step();
                        within += ended[place] ? 1 : 0;

                        if (most is { } reach && place - reach - 1 >= 0 && ended[place - reach - 1])
                        {
                            within--;
                        }

                        next[place] = within > 0;
                    }

                    break;
            }

            (ended, next) = (next, ended);
        }

        return ended[keyed.Length];
    }

    /// <summary>A piece of a segment.</summary>
    private abstract record Piece;

    /// <summary>A literal run, keyed.</summary>
    /// <param name="Keyed">Its key.</param>
    private sealed record Literal(string Keyed) : Piece;

    /// <summary>A run of wildcards: any run of the key's characters, or one no longer than <paramref name="Most"/>.</summary>
    /// <param name="Most">The most characters it matches; null where a <c>*</c> is among it.</param>
    private sealed record Run(int? Most) : Piece;
}
