using DssHarness.Core.Text;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>One part of a component's file that stands in what Vue's tools make of it, each place counted in characters from its text's beginning.</summary>
/// <param name="At">Where it begins in the component's file.</param>
/// <param name="Length">How long it is there.</param>
/// <param name="MadeAt">Where it begins in what is made.</param>
/// <param name="MadeLength">How long it is there: another where a name is written another way, <c>line-item</c> as <c>lineItem</c>.</param>
internal readonly record struct VuePlace(int At, int Length, int MadeAt, int MadeLength);

/// <summary>What Vue's tools make of a component (<see cref="VueCompiler.MakeAsync"/>): the TypeScript that TypeScript checks, and which part of it stands where in the component's file.</summary>
internal sealed class VueMade
{
    /// <summary>Its places in the order of the component's file; and in the order of what is made.</summary>
    private readonly VuePlace[] _written, _made;

    /// <summary>For each of those, the farthest end of it and of every one before it: past which none before it reaches.</summary>
    private readonly int[] _writtenEnds, _madeEnds;

    private CodeText? _text;

    /// <summary>Holds what was made.</summary>
    /// <param name="extension">The ending of a file of its kind: <c>.ts</c>, <c>.tsx</c>, <c>.js</c>, <c>.jsx</c>.</param>
    /// <param name="text">The text.</param>
    /// <param name="places">What of it stands where in the component's file.</param>
    public VueMade(string extension, string text, IReadOnlyList<VuePlace> places)
    {
        (Extension, Text, Places) = (extension, text, places);
        _written = [.. places.OrderBy(place => place.At)];
        _made = [.. places.OrderBy(place => place.MadeAt)];
        _writtenEnds = Ends(_written, place => place.At + place.Length);
        _madeEnds = Ends(_made, place => place.MadeAt + place.MadeLength);
        GivesOn = VueShown.NameOf(text);
    }

    /// <summary>The ending of a file of its kind.</summary>
    public string Extension { get; }

    /// <summary>What was made.</summary>
    public string Text { get; }

    /// <summary>What of it stands where in the component's file.</summary>
    public IReadOnlyList<VuePlace> Places { get; }

    /// <summary>
    /// The types the tools declare to every file, where they wrote them into what they made, as version 2.2 does: a file of their own, which it names;
    /// null where they stand in the tools' own files.
    /// </summary>
    public VueTypes? Types { get; init; }

    /// <summary>Its lines.</summary>
    public CodeLineIndex Lines => (_text ??= CodeText.Of(Text)).LineIndex;

    /// <summary>
    /// Each place of what is made that the character at <paramref name="at"/> of the component's file is: several where the tools write one name
    /// more than once, none where they write it nowhere. What they write of a name that is another word there, as <c>modelValue</c> of <c>v-model</c>, is a place of no length where that one begins.
    /// </summary>
    /// <param name="at">A character of the component's file.</param>
    public IEnumerable<int> MadeOf(long at)
    {
        var held = Holding(_written, _writtenEnds, at, place => place.At, place => place.Length).Select(place => place.MadeAt + (int)Math.Min(at - place.At, place.MadeLength)).Distinct().ToList();
        return held.Count > 0 ? held : (_begins ??= _written.Where(place => place.Length == 0).ToLookup(place => place.At, place => place.MadeAt))[(int)at].Distinct();
    }

    /// <summary>Where each place of no length stands in what is made, by where it does in the component's file.</summary>
    private ILookup<int, int>? _begins;

    /// <summary>
    /// Where the character at <paramref name="at"/> of what is made stands in the component's file; 0, where the component itself does, for what is the
    /// component as another file takes it - the module, its default export -; null for what the tools write that no place of the file says. A name
    /// the tools write in quotes the file writes with none, as a class's, stands where it does past the quote.
    /// </summary>
    /// <param name="at">A character of what is made.</param>
    public int? WrittenOf(int at)
        => Holding(_made, _madeEnds, at, place => place.MadeAt, place => place.MadeLength).Select(place => (int?)(place.At + Math.Min(at - place.MadeAt, place.Length))).FirstOrDefault()
            ?? (at < Text.Length - 1 && Text[at] is '\'' or '"' ? WrittenOf(at + 1) : at == 0 || Text.AsSpan(at).StartsWith("export default", StringComparison.Ordinal) || Text.AsSpan(at).StartsWith(VueShown.Itself, StringComparison.Ordinal) ? 0 : null);

    /// <summary>Where the name stands that says what the component is, of one that gives itself out by another's type (<see cref="VueShown"/>); null where its own script says it.</summary>
    public int? GivesOn { get; }

    /// <summary>
    /// Where the name stands that the member at <paramref name="at"/> of what is made is the value of, a member the tools of version 2 write to hand the script's names to the template
    /// (<c>total: total as typeof total</c>); null of any other place.
    /// </summary>
    /// <param name="at">A character of what is made.</param>
    public int? ValueOf(int at)
    {
        var line = Text.AsSpan(at) is var rest && rest.IndexOf('\n') is var end and >= 0 ? rest[..end] : rest;
        var colon = line.IndexOf(':');

        if (colon < 1)
        {
            return null;
        }

        var name = line[..colon];
        var value = line[(colon + 1)..];
        return value.StartsWith(" ") && value[1..].StartsWith(name) && value[(1 + name.Length)..].StartsWith(" as typeof ") ? at + colon + 2 : null;
    }

    /// <summary>The places of <paramref name="places"/>, in order of where they begin, that hold <paramref name="at"/>: by halves to the last that begins there or before, then back while one may reach so far.</summary>
    private static IEnumerable<VuePlace> Holding(VuePlace[] places, int[] ends, long at, Func<VuePlace, int> start, Func<VuePlace, int> length)
    {
        var (low, high) = (0, places.Length);

        while (low < high)
        {
            var middle = (low + high) / 2;
            (low, high) = start(places[middle]) <= at ? (middle + 1, high) : (low, middle);
        }

        for (var held = low - 1; held >= 0 && ends[held] > at; held--)
        {
            Work.Step();

            if (start(places[held]) + length(places[held]) > at)
            {
                yield return places[held];
            }
        }
    }

    private static int[] Ends(VuePlace[] places, Func<VuePlace, int> end)
    {
        var ends = new int[places.Length];
        var last = 0;

        for (var at = 0; at < places.Length; at++)
        {
            ends[at] = last = Math.Max(last, end(places[at]));
        }

        return ends;
    }
}
