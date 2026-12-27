namespace DssHarness.Core.Codebase;

/// <summary>
/// Each text of a graph's extracts once, whichever of them say it: a name of the framework every file calls is said by thousands of
/// references, each made with a copy of its own - by the reader of the file, the compiler that bound it or the record read back - and
/// an extract that comes among those held (<see cref="CodeGraphKeptExtracts"/>) takes the one held for each (<see cref="FileExtract.Share"/>).
/// It is of the extracts held and goes with them (<see cref="Clear"/>): never a store of the process's.
/// </summary>
internal sealed class SharedTexts
{
    /// <summary>The parts it is held in, so extracts read at once wait for each other a text's look at most.</summary>
    private const int Parts = 32;

    private readonly Part[] _parts = [.. Enumerable.Range(0, Parts).Select(_ => new Part())];

    /// <summary>The text held that spells <paramref name="text"/>: it itself where none was.</summary>
    public string Of(string text)
    {
        var part = PartOf(text);

        lock (part)
        {
            return Held(part.Texts, text);
        }
    }

    /// <summary>The list held of <paramref name="text"/> alone, its text the one held.</summary>
    public IReadOnlyList<string> Alone(string text)
    {
        var part = PartOf(text);

        lock (part)
        {
            if (part.Alone.TryGetValue(text, out var held))
            {
                return held;
            }

            var said = Held(part.Texts, text);
            return part.Alone[said] = [said];
        }
    }

    /// <summary>The list held of the texts of <paramref name="texts"/>, where it is of one; else one of each text held.</summary>
    public IReadOnlyList<string> Of(IReadOnlyList<string> texts) => texts.Count switch
    {
        0 => texts,
        1 => Alone(texts[0]),
        _ => [.. texts.Select(Of)],
    };

    /// <summary>
    /// The qualifier held that says what <paramref name="qualifier"/> does: it itself where none was, where a chain's link is it, and
    /// where its name is one before another's part, which its node holds already.
    /// </summary>
    public ExtractQualifier Of(ExtractQualifier qualifier)
    {
        if (qualifier.Link is not null || qualifier.Name is { Held: var held, Length: var length } && held != length)
        {
            return qualifier;
        }

        var part = _parts[(uint)qualifier.GetHashCode() % Parts];

        lock (part)
        {
            if (part.Qualifiers.TryGetValue(qualifier, out var said))
            {
                return said;
            }

            part.Qualifiers.Add(qualifier);
        }

        qualifier.Name?.Share(this);
        qualifier.Or?.Name?.Share(this);
        return qualifier;
    }

    /// <summary>Lets go of every text held.</summary>
    public void Clear()
    {
        foreach (var part in _parts)
        {
            lock (part)
            {
                part.Texts = new(StringComparer.Ordinal);
                part.Alone = new(StringComparer.Ordinal);
                part.Qualifiers = [];
            }
        }
    }

    private static string Held(HashSet<string> texts, string text)
    {
        Work.Step();

        if (texts.TryGetValue(text, out var held))
        {
            return held;
        }

        texts.Add(text);
        return text;
    }

    private Part PartOf(string text) => _parts[(uint)text.GetHashCode(StringComparison.Ordinal) % Parts];

    /// <summary>One part of what is held.</summary>
    private sealed class Part
    {
        public HashSet<string> Texts { get; set; } = new(StringComparer.Ordinal);

        public Dictionary<string, IReadOnlyList<string>> Alone { get; set; } = new(StringComparer.Ordinal);

        public HashSet<ExtractQualifier> Qualifiers { get; set; } = [];
    }
}
