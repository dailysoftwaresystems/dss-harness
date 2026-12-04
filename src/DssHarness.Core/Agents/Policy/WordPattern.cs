using System.Collections.Immutable;
using System.Text;
using DssHarness.Core.Walks;

namespace DssHarness.Core.Agents.Policy;

/// <summary>
/// A word as the shell may spell it, kept as it is written rather than spelled out: a sequence of parts, each a piece of
/// text or a choice among alternatives - a brace group's, each a pattern of its own since groups nest, or the values a
/// variable may hold. A choice is one wherever it stands: a variable read in two words of a command holds the same value in
/// both, as the shell substitutes one value of it, so the spellings of a command are the ways its choices may be made -
/// what is true - never every word's alternatives multiplied apart. Spellings are given one at a time, never held all at
/// once: <c>{a,b}</c> written forty times is forty choices, never 2^40 words.
/// </summary>
/// <param name="Parts">The parts, in order.</param>
public sealed record WordPattern(IReadOnlyList<WordPart> Parts)
{
    /// <summary>The pattern of one piece of text, each character standing to the shell as <paramref name="quoted"/> says.</summary>
    /// <param name="text">The text.</param>
    /// <param name="quoted">How each of its characters stands to the shell (<see cref="WordQuoting"/>), in step.</param>
    public static WordPattern Of(string text, string quoted) => new([new WordPart.Text(text, quoted)]);

    /// <summary>The pattern of <paramref name="first"/>'s parts, then <paramref name="second"/>'s: a choice of either the same choice in both.</summary>
    public static WordPattern Joined(WordPattern first, WordPattern second) => new([.. first.Parts, .. second.Parts]);

    /// <summary>
    /// The pattern of <paramref name="word"/>'s brace groups, as <see cref="CommandAnalysis.BraceExpansions"/> spells
    /// them: each group of alternatives a choice of its own, a group nested in an alternative a choice within it. Null where
    /// the word holds no group the shell expands, or where its braces do not pair - a word whose spellings are then told
    /// one at a time, by the expansion itself.
    /// </summary>
    /// <param name="word">The word.</param>
    /// <param name="quoted">
    /// How each of the word's characters stands to the shell (<see cref="WordQuoting"/>), or null where its spelling was
    /// not kept: each character a spelling holds keeps the class it has in the word.
    /// </param>
    public static WordPattern? Braces(string word, string? quoted = null)
    {
        ArgumentNullException.ThrowIfNull(word);

        return Paired(word) && CommandAnalysis.BraceGroup(word) is not null ? BracesOf(word, CommandAnalysis.ClassesOf(word, quoted)) : null;
    }

    /// <summary>
    /// <paramref name="text"/>'s pattern: the text before its first group, the group's alternatives as one choice, then
    /// what follows - each alternative and what follows read alike, a level deeper through <see cref="DeepCalls"/>, so no
    /// nesting of groups is refused or overflows the stack. Each character keeps its class of <paramref name="mask"/>.
    /// </summary>
    private static WordPattern BracesOf(string text, string mask) => DeepCalls.Run(() =>
    {
        if (CommandAnalysis.BraceGroup(text) is not { } group)
        {
            return Of(text, mask);
        }

        // Each alternative is the text between the group's commas, so its mask is the same slice of the word's.
        var alternatives = new List<WordPattern>();
        var start = group.Open + 1;

        foreach (var alternative in group.Alternatives)
        {
            alternatives.Add(BracesOf(alternative, mask.Substring(start, alternative.Length)));
            start += alternative.Length + 1;
        }

        var choice = new WordChoice(alternatives);
        var before = text[..group.Open];
        IReadOnlyList<WordPart> parts = before.Length > 0 ? [new WordPart.Text(before, mask[..group.Open]), new WordPart.Choice(choice)] : [new WordPart.Choice(choice)];

        return Joined(new WordPattern(parts), BracesOf(text[(group.Close + 1)..], mask[(group.Close + 1)..]));
    });

    /// <summary>
    /// Whether every brace of <paramref name="word"/> pairs, each <c>}</c> closing a <c>{</c> before it and none left open:
    /// in such a word an alternative, and what stands around its group, pairs its own braces, so the groups the shell
    /// expands after one is spelled are the ones its pattern holds.
    /// </summary>
    private static bool Paired(string word)
    {
        var open = 0;

        foreach (var character in word)
        {
            open += character switch { '{' => 1, '}' => -1, _ => 0 };

            if (open < 0)
            {
                return false;
            }
        }

        return open == 0;
    }

    /// <summary>
    /// Every spelling of <paramref name="words"/> together, one for each way their choices may be made - a choice met in
    /// two of them made once, the same in both - each a word for each pattern, with how its characters stand to the
    /// shell. Given lazily, depth first, on a stack of its own: a caller that stops at the first spelling it refuses
    /// spells no more, and nothing is held but the way to the spelling at hand.
    /// </summary>
    /// <param name="words">The patterns, in order.</param>
    public static IEnumerable<IReadOnlyList<(string Word, string Quoted)>> Spellings(IReadOnlyList<WordPattern> words)
    {
        ArgumentNullException.ThrowIfNull(words);

        // What is still to be spelled, as a stack of items: a part, with the class every character of it takes where a
        // variable's value stands in a word (the class of the dollar it stands for), or the end of a word.
        var pending = ImmutableStack<Pending>.Empty;

        for (var at = words.Count - 1; at >= 0; at--)
        {
            pending = pending.Push(Pending.EndOfWord);
            pending = Pushed(pending, words[at].Parts, null);
        }

        var ways = new Stack<Way>();
        ways.Push(new Way(pending, ImmutableList<(string, string)>.Empty, string.Empty, string.Empty, ImmutableDictionary<WordChoice, int>.Empty));

        while (ways.TryPop(out var way))
        {
            var (left, spelled, text, quoted, chosen) = way;
            var branched = false;

            while (!left.IsEmpty)
            {
                left = left.Pop(out var item);

                if (item.Part is null)
                {
                    spelled = spelled.Add((text, quoted));
                    (text, quoted) = (string.Empty, string.Empty);
                    continue;
                }

                if (item.Part is WordPart.Text piece)
                {
                    text += piece.Spelled;
                    quoted += item.Class is { } its ? new string(its, piece.Spelled.Length) : piece.Quoted;
                    continue;
                }

                var part = (WordPart.Choice)item.Part;
                var choice = part.Of;
                var alternatives = choice.Alternatives;
                var taken = part.Class ?? item.Class;

                if (chosen.TryGetValue(choice, out var made))
                {
                    left = Pushed(left, alternatives[made].Parts, taken);
                    continue;
                }

                // Each alternative a way of its own, the first given first.
                for (var at = alternatives.Count - 1; at >= 0; at--)
                {
                    ways.Push(new Way(Pushed(left, alternatives[at].Parts, taken), spelled, text, quoted, chosen.Add(choice, at)));
                }

                branched = true;
                break;
            }

            if (!branched)
            {
                yield return spelled;
            }
        }
    }

    /// <summary><paramref name="parts"/> on top of <paramref name="pending"/>, the first on top, each taking <paramref name="taken"/>'s class where one is given.</summary>
    private static ImmutableStack<Pending> Pushed(ImmutableStack<Pending> pending, IReadOnlyList<WordPart> parts, char? taken)
    {
        for (var at = parts.Count - 1; at >= 0; at--)
        {
            pending = pending.Push(new Pending(parts[at], taken));
        }

        return pending;
    }

    /// <summary>The spellings of this one pattern (<see cref="Spellings(IReadOnlyList{WordPattern})"/>), each with how its characters stand to the shell.</summary>
    public IEnumerable<(string Word, string Quoted)> Spellings() => Spellings([this]).Select(spelled => spelled[0]);

    /// <summary>What is still to be spelled: a part and the class its characters take, or the end of a word (no part).</summary>
    private readonly record struct Pending(WordPart? Part, char? Class)
    {
        public static Pending EndOfWord => new(null, null);
    }

    /// <summary>One way of spelling being followed: what is left, the words spelled, the word at hand, and the choices made.</summary>
    private readonly record struct Way(ImmutableStack<Pending> Left, ImmutableList<(string, string)> Spelled, string Text, string Quoted, ImmutableDictionary<WordChoice, int> Chosen);
}

/// <summary>One part of a <see cref="WordPattern"/>.</summary>
public abstract record WordPart
{
    /// <summary>A piece of text, with how each of its characters stands to the shell (<see cref="WordQuoting"/>), in step.</summary>
    /// <param name="Spelled">The text.</param>
    /// <param name="Quoted">How each character stands.</param>
    public sealed record Text(string Spelled, string Quoted) : WordPart;

    /// <summary>
    /// A choice among alternatives, one wherever it stands (<see cref="WordChoice"/>): where it stands for a variable's
    /// value, every character of the alternative taken stands to the shell as the dollar it stands for did
    /// (<paramref name="Class"/>); as each alternative spells it where no class is given.
    /// </summary>
    /// <param name="Of">The choice.</param>
    /// <param name="Class">The class every character it spells takes, or null where each keeps its own.</param>
    public sealed record Choice(WordChoice Of, char? Class = null) : WordPart;
}

/// <summary>
/// A choice among alternatives, each a <see cref="WordPattern"/>, known by its identity alone: wherever the same choice
/// stands, in one word or in several, one alternative is taken for all of them - a variable's one value, read twice.
/// </summary>
/// <param name="alternatives">The alternatives, in order.</param>
public sealed class WordChoice(IReadOnlyList<WordPattern> alternatives)
{
    /// <summary>The alternatives, in order.</summary>
    public IReadOnlyList<WordPattern> Alternatives { get; } = alternatives ?? throw new ArgumentNullException(nameof(alternatives));
}
