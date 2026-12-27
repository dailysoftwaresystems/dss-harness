using DssHarness.Core.Platform;

namespace DssHarness.Core.Testing.Shards;

/// <summary>
/// What xUnit.net v3's own runner - the test program itself - chooses of its tests by the filters of its command line, as
/// it chooses them. Ported from xUnit.net 4.0.2, read from its packages: the in-process console's command line
/// (<c>CommandLineParserBase</c>, <c>CommandLine</c>), and how its filters match (<c>XunitFilters</c>,
/// <c>XunitSimpleFilters</c>, <c>XunitQueryFilters</c>, <c>QueryFilterParser</c> and the filters it builds).
/// </summary>
/// <remarks>
/// <para>
/// Its options are read in order, named after one <c>-</c> and ignoring case, each taking the next argument as its value
/// unless that begins with <c>-</c>; a seed (<c>:</c> and a number) and then a file of configuration (<c>.json</c>) may
/// stand before them. <c>-class</c>, <c>-method</c>, <c>-namespace</c>, <c>-trait</c> and <c>-displayName</c> each give one
/// pattern, of the class's whole name, of the class's whole name and the method's, of the namespace, of a trait as
/// <c>name=value</c>, and of the test's display name; the same with a <c>-</c> after them (or, for the first four, a
/// <c>no</c> before them) exclude what they match. Patterns of one option choose what any of them matches; the options
/// choose what each matches; exclusions leave out what any matches. A <c>-filter</c> is a query
/// (<c>/assembly/namespace/class/method[trait=value]</c>, with <c>!</c>, <c>|</c>, <c>&amp;</c> and parentheses), and
/// several choose what any does. Queries and the other filters together, a value missing, a trait without one <c>=</c>
/// between a name and a value, and a pattern with a <c>*</c> elsewhere than at its start or its end are refused by the
/// runner, so not read here: the entry's own command fails as it would. Nor is a query a segment of which holds a
/// <c>[</c> after its start: 4.0.2's parser reads it as part of a name, as was measured, and its help as a trait's after
/// a method's name, <c>/assembly/namespace/class/method[trait=value]</c>, which a later runner may read it as.
/// </para>
/// <para>
/// A pattern matches ignoring case, whole, or at the start of a name where it ends in <c>*</c>, at its end where it begins
/// with one, anywhere where both; <c>&amp;#x</c>, one to four hexadecimal digits and <c>;</c> stand for the character they
/// number, read again until none is left. Its runtime folds case: ASCII alike everywhere, other letters by the runtime's
/// own tables, in which a dotless i and a long s may or may not fold to ASCII. So a filter is not read here where a
/// pattern holds what is beyond ASCII, or where a name of the program's holds either of those two letters.
/// </para>
/// </remarks>
internal sealed class XunitFilter
{
    /// <summary>The segments of a query, in order, and what each matches.</summary>
    private static readonly Field[] Segments = [Field.Assembly, Field.Namespace, Field.SimpleClass, Field.SimpleMethod];

    /// <summary>
    /// The options it reads that choose tests by what is not read here: a test as xUnit serialized it, which only the program that did makes a test of again - and one it cannot, it passes over, running every test
    /// where nothing else is given -, and a VSTest filter.
    /// </summary>
    private static readonly string[] Unread = ["run", "filterVSTest"];

    /// <summary>Its file of arguments, which it reads alone; beside anything else, it is an argument its runner refuses.</summary>
    private const string File = "@@";

    /// <summary>What a filter of whole names is looked up by, in the order they are asked.</summary>
    private static readonly Field[] Looked = [Field.Class, Field.Method, Field.DisplayName, Field.Namespace];

    private readonly Dictionary<Field, List<Pattern>> _included;
    private readonly Dictionary<Field, List<Pattern>> _excluded;
    private readonly List<(Pattern Name, Pattern Value)> _traits;
    private readonly List<(Pattern Name, Pattern Value)> _notTraits;
    private readonly List<Choice> _queries;

    private XunitFilter(
        Dictionary<Field, List<Pattern>> included,
        Dictionary<Field, List<Pattern>> excluded,
        List<(Pattern Name, Pattern Value)> traits,
        List<(Pattern Name, Pattern Value)> notTraits,
        List<Choice> queries,
        IReadOnlySet<string>? ids,
        bool ascii)
    {
        (_included, _excluded, _traits, _notTraits, _queries) = (included, excluded, traits, notTraits, queries);
        (Ids, Ascii) = (ids, ascii);
    }

    /// <summary>What a test's name is matched by: the parts of it its filters read.</summary>
    internal enum Field
    {
        /// <summary>The assembly's file name, without <c>.dll</c> or <c>.exe</c>.</summary>
        Assembly,

        /// <summary>The class's namespace.</summary>
        Namespace,

        /// <summary>The class's name without its namespace, the types around it before it and a <c>+</c>.</summary>
        SimpleClass,

        /// <summary>The method's name.</summary>
        SimpleMethod,

        /// <summary>The class's whole name.</summary>
        Class,

        /// <summary>The class's whole name, a dot and the method's.</summary>
        Method,

        /// <summary>The test's display name.</summary>
        DisplayName,
    }

    /// <summary>Whether it chooses every test: no filter is given.</summary>
    public bool Empty => Ids is null && _included.Count == 0 && _excluded.Count == 0 && _traits.Count == 0 && _notTraits.Count == 0 && _queries.Count == 0;

    /// <summary>The ids it gives tests by, of which it runs those its other filters choose too; null where it gives none. One no test has runs none.</summary>
    public IReadOnlySet<string>? Ids { get; }

    /// <summary>Whether each of its patterns is within ASCII, which every runtime folds alike.</summary>
    public bool Ascii { get; }

    /// <summary>
    /// Where every test it chooses has a name it looks up: the first part it chooses by - the class, the method, the display
    /// name or the namespace - all of whose patterns are whole names, with those; none where no part is so chosen.
    /// </summary>
    public (Field Field, IReadOnlyList<string> Names)? Lookup
    {
        get
        {
            if (_queries.Count > 0)
            {
                return null;
            }

            foreach (var part in Looked)
            {
                if (_included.TryGetValue(part, out var patterns) && patterns.TrueForAll(pattern => pattern.Whole is not null))
                {
                    return (part, patterns.ConvertAll(pattern => pattern.Whole!));
                }
            }

            return null;
        }
    }

    /// <summary>
    /// <paramref name="own"/>, the runner's own arguments, without its filters and their values; null where they give it its
    /// tests otherwise - as xUnit serialized them, or by a VSTest filter - which is not read here, and where its file of arguments stands beside others, which it refuses.
    /// </summary>
    /// <param name="own">Its own arguments, those of its file of them in its place.</param>
    public static IReadOnlyList<string>? Unfiltered(IReadOnlyList<string> own)
    {
        ArgumentNullException.ThrowIfNull(own);

        if (own.Contains(File, StringComparer.Ordinal))
        {
            return null;
        }

        var (first, options) = Options(own);

        if (options.Any(option => Unread.Contains(option.Name, StringComparer.OrdinalIgnoreCase)))
        {
            return null;
        }

        var kept = new List<string>(own.Count);

        for (var at = 0; at < first; at++)
        {
            kept.Add(own[at]);
        }

        foreach (var (at, _, value) in options.Where(option => !IsFilter(option.Name)))
        {
            kept.Add(own[at]);

            if (value is not null)
            {
                kept.Add(value);
            }
        }

        return kept;
    }

    /// <summary>
    /// The filter <paramref name="own"/>, the runner's own arguments, give it, as the runner reads
    /// them; null where the runner refuses it, or where it chooses by what is not read here (<see cref="Unfiltered"/>).
    /// </summary>
    /// <param name="own">Its own arguments.</param>
    public static XunitFilter? Read(IReadOnlyList<string> own)
    {
        ArgumentNullException.ThrowIfNull(own);

        if (Unfiltered(own) is null)
        {
            return null;
        }

        var (included, excluded) = (new Dictionary<Field, List<Pattern>>(), new Dictionary<Field, List<Pattern>>());
        var (traits, notTraits, queries) = (new List<(Pattern, Pattern)>(), new List<(Pattern, Pattern)>(), new List<Choice>());
        HashSet<string>? ids = null;
        var ascii = true;

        try
        {
            foreach (var (_, name, value) in Options(own).Options.Where(option => IsFilter(option.Name)))
            {
                if (value is null)
                {
                    return null;
                }

                switch (name.ToUpperInvariant())
                {
                    case "CLASS": Add(included, Field.Class, value); break;
                    case "CLASS-" or "NOCLASS": Add(excluded, Field.Class, value); break;
                    case "METHOD": Add(included, Field.Method, value); break;
                    case "METHOD-" or "NOMETHOD": Add(excluded, Field.Method, value); break;
                    case "NAMESPACE": Add(included, Field.Namespace, value); break;
                    case "NAMESPACE-" or "NONAMESPACE": Add(excluded, Field.Namespace, value); break;
                    case "DISPLAYNAME": Add(included, Field.DisplayName, value); break;
                    case "DISPLAYNAME-": Add(excluded, Field.DisplayName, value); break;
                    case "TRAIT": traits.Add(Trait(value)); break;
                    case "TRAIT-" or "NOTRAIT": notTraits.Add(Trait(value)); break;
                    case "ID": (ids ??= new(StringComparer.Ordinal)).Add(value); break;
                    case "FILTER": queries.Add(QueryOf(value, pattern => Kept(pattern))); break;
                    default: return null;
                }
            }
        }
        catch (FormatException)
        {
            return null;
        }

        // Queries and the other filters together are refused.
        return queries.Count > 0 && (included.Count > 0 || excluded.Count > 0 || traits.Count > 0 || notTraits.Count > 0)
            ? null
            : new XunitFilter(included, excluded, traits, notTraits, queries, ids, ascii);

        void Add(Dictionary<Field, List<Pattern>> into, Field field, string value)
        {
            if (!into.TryGetValue(field, out var patterns))
            {
                into[field] = patterns = [];
            }

            patterns.Add(Kept(Pattern.Of(value)));
        }

        (Pattern Name, Pattern Value) Trait(string value)
            => value.Split('=') is [{ Length: > 0 } named, { Length: > 0 } valued]
                ? (Kept(Pattern.Of(named)), Kept(Pattern.Of(valued)))
                : throw new FormatException($"'{value}' is no trait's name and value.");

        Pattern Kept(Pattern pattern)
        {
            ascii &= pattern.Ascii;
            return pattern;
        }
    }

    /// <summary>Whether it chooses <paramref name="test"/>: what each of its queries chooses, or what all its other filters do.</summary>
    /// <param name="test">A test of the program.</param>
    public bool Chooses(XunitCase test)
    {
        ArgumentNullException.ThrowIfNull(test);

        if (Ids?.Contains(test.Id) == false)
        {
            return false;
        }

        if (_queries.Count > 0)
        {
            return _queries.Exists(query => query.Chooses(test));
        }

        return _included.All(group => group.Value.Exists(pattern => pattern.Matches(test.Of(group.Key))))
            && !_excluded.Any(group => group.Value.Exists(pattern => pattern.Matches(test.Of(group.Key))))
            && (_traits.Count == 0 || _traits.Exists(trait => test.Holds(trait.Name, trait.Value)))
            && !_notTraits.Exists(trait => test.Holds(trait.Name, trait.Value));
    }

    /// <summary>Whether <paramref name="name"/>, an option's name without its dash, is one of its filters, as it reads names: ignoring case.</summary>
    private static bool IsFilter(string name)
        => name.ToUpperInvariant() is "CLASS" or "CLASS-" or "NOCLASS" or "METHOD" or "METHOD-" or "NOMETHOD" or "NAMESPACE" or "NAMESPACE-"
            or "NONAMESPACE" or "TRAIT" or "TRAIT-" or "NOTRAIT" or "DISPLAYNAME" or "DISPLAYNAME-" or "FILTER" or "ID";

    /// <summary>
    /// Where the runner's options begin in <paramref name="own"/> - past a seed and a file of configuration - and each option,
    /// by where it stands, its name without its dash and its value, paired as the runner pairs them: the next argument is its
    /// value unless it begins with <c>-</c>, but for <c>-id</c> and <c>-run</c>, which always take it. An argument that is no
    /// option, which the runner refuses, is named nothing.
    /// </summary>
    private static (int First, IReadOnlyList<(int At, string Name, string? Value)> Options) Options(IReadOnlyList<string> own)
    {
        var first = 0;

        if (first < own.Count && own[first].StartsWith(':'))
        {
            first++;
        }

        if (first < own.Count && !own[first].StartsWith('-') && own[first].EndsWith(".json", StringComparison.OrdinalIgnoreCase))
        {
            first++;
        }

        var options = new List<(int, string, string?)>();

        for (var at = first; at < own.Count; at++)
        {
            var option = own[at];
            var valued = at + 1 < own.Count
                && (option.Equals("-id", StringComparison.OrdinalIgnoreCase) || option.Equals("-run", StringComparison.OrdinalIgnoreCase) || !own[at + 1].StartsWith('-'));

            // An argument that is no option is refused by the runner: it is named nothing here.
            options.Add((at, option.StartsWith('-') ? option[1..] : string.Empty, valued ? own[at + 1] : null));

            if (valued)
            {
                at++;
            }
        }

        return (first, options);
    }

    /// <summary>
    /// The query <paramref name="query"/> is, read as <c>QueryFilterParser.Parse</c> reads one, without its recursion: an
    /// open parenthesis is kept on a stack of its own, so a query of any depth is read in steps of its length.
    /// </summary>
    /// <param name="query">The query.</param>
    /// <param name="made">Told of each pattern it is read into.</param>
    /// <exception cref="FormatException">The runner refuses it.</exception>
    private static Choice QueryOf(string query, Action<Pattern> made)
    {
        if (query.Length == 0 || query[0] != '/')
        {
            throw Invalid(query, "query must begin with '/'");
        }

        var (at, end, segment) = (1, query.Length, 0);
        Choice? whole = null;

        while (at < end)
        {
            if (query.AsSpan(at, end - at).StartsWith("![", StringComparison.Ordinal))
            {
                throw Invalid(query, "negate a trait expression with 'name!=value'");
            }

            var trait = query[at] == '[';

            if (trait)
            {
                // The text left loses its last character for good, which must close the bracket.
                if (query[end - 1] != ']')
                {
                    throw Invalid(query, "saw opening '[' without ending ']'");
                }

                (at, end) = (at + 1, end - 1);
            }
            else if (segment >= Segments.Length)
            {
                throw Invalid(query, $"too many segments (max {Segments.Length})");
            }

            (var choice, at) = Logical(query, at, end, trait, Segments[Math.Min(segment, Segments.Length - 1)], made);

            if (choice is not null)
            {
                whole = whole switch
                {
                    null => choice,
                    All all => all.With(choice),
                    _ => new All([whole, choice]),
                };
            }

            segment++;
        }

        return whole ?? new All([]);
    }

    /// <summary>
    /// The expression of a query from <paramref name="at"/> to <paramref name="end"/> - one segment of names, or a trait's
    /// expression where <paramref name="trait"/> - and where what follows it begins: <c>ParseLogicalExpression</c>, each of
    /// whose calls for what a parenthesis holds is a frame here.
    /// </summary>
    private static (Choice? Choice, int At) Logical(string query, int at, int end, bool trait, Field field, Action<Pattern> made)
    {
        var open = new Stack<(List<Choice>? Operands, bool Any, bool Inside)>();
        var inside = false;

        while (true)
        {
            Work.Step();

            var negated = at < end && query[at] == '!';

            if (negated)
            {
                at++;
            }

            if (at < end && query[at] == '(')
            {
                if (negated)
                {
                    throw Invalid(query, trait ? "negate a trait expression with 'name!=value'" : "negating operator '!' must be inside parenthesis, not outside");
                }

                open.Push((null, false, inside));
                (at, inside) = (at + 1, true);
                continue;
            }

            var stop = inside ? query.IndexOf(')', at, end - at) : trait ? -1 : query.IndexOf('/', at, end - at);

            if (inside && stop < 0)
            {
                throw Invalid(query, "open '(' does not have matching closing ')'");
            }

            var text = query[at..(stop < 0 ? end : stop)];

            if (negated && (trait || text.Length == 0 || text == "*"))
            {
                throw Invalid(query, trait ? "negate a trait expression with 'name!=value'" : "'!' negates no segment, or every test");
            }

            // 4.0.2's parser reads a '[' after a segment's start as part of a name, its help as a trait's bracket after a
            // method's name: which a later runner reads is not known, so the query is not read here.
            if (!trait && text.Contains('[', StringComparison.Ordinal))
            {
                throw new FormatException($"Query filter '{query}' is not read here: its segment '{text}' holds a '[' after its start.");
            }

            var choice = trait ? TraitOf(query, text, made) : SegmentOf(text, negated, field, made);

            at = stop < 0 ? end : stop + 1;

            // Back in each parenthesis left open, with what was read in it.
            while (true)
            {
                Work.Step();

                if (open.Count == 0)
                {
                    return (choice, at);
                }

                var (operands, any, wasInside) = open.Pop();

                if (at >= end || (query[at] == '/' && !wasInside) || (query[at] == ')' && wasInside))
                {
                    if (operands is not null)
                    {
                        operands.Add(choice ?? throw Invalid(query, "an operator joins nothing"));
                        choice = any ? new Some(operands) : new All(operands);
                    }

                    at = at >= end ? end : at + 1;
                    continue;
                }

                var joins = query[at];

                if (joins is not ('|' or '&'))
                {
                    throw Invalid(query, $"unexpected character '{joins}' after closing parenthesis");
                }

                if (operands is not null && any != (joins == '|'))
                {
                    throw Invalid(query, "logical expressions cannot mix '|' and '&' without grouping parentheses");
                }

                operands ??= [];
                operands.Add(choice ?? throw Invalid(query, "an operator joins nothing"));

                if (end - at < 2)
                {
                    throw Invalid(query, $"logical operator '{joins}' cannot end a query");
                }

                if (query[at + 1] != '(')
                {
                    throw Invalid(query, $"logical operator '{joins}' must be followed by an open parenthesis");
                }

                open.Push((operands, joins == '|', wasInside));
                (at, inside) = (at + 2, true);
                break;
            }
        }
    }

    /// <summary>What a segment's text chooses: every test where it is <c>*</c>, so nothing to add; else its pattern of <paramref name="field"/>.</summary>
    private static Choice? SegmentOf(string text, bool negated, Field field, Action<Pattern> made)
    {
        if (text == "*")
        {
            return negated ? new Not(new All([])) : null;
        }

        var pattern = Pattern.Of(text);

        made(pattern);

        Choice choice = new Of(field, pattern);

        return negated ? new Not(choice) : choice;
    }

    /// <summary>What a trait's expression chooses: <c>name=value</c>, or what <c>name!=value</c> does not.</summary>
    private static Choice TraitOf(string query, string text, Action<Pattern> made)
    {
        var equals = text.IndexOf('=', StringComparison.Ordinal);
        var length = 1;

        if (equals > 0 && text[equals - 1] == '!')
        {
            (equals, length) = (equals - 1, 2);
        }

        if (equals <= 0 || text.Length - equals - length <= 0)
        {
            throw Invalid(query, $"trait expression '{text}' is not 'name=value' or 'name!=value'");
        }

        var (name, value) = (Pattern.Of(text[..equals]), Pattern.Of(text[(equals + length)..]));

        made(name);
        made(value);

        Choice choice = new HasTrait(name, value);

        return length == 2 ? new Not(choice) : choice;
    }

    private static FormatException Invalid(string query, string why) => new($"Query filter '{query}' is not valid: {why}.");

    /// <summary>
    /// One pattern of a filter, as <c>QueryFilterParser.ToEvaluator</c> makes one: empty, or <c>*</c>, chooses every name,
    /// even none; else a <c>*</c> at its start, its end or both, its text between them matched ignoring case.
    /// </summary>
    internal sealed class Pattern
    {
        private readonly string? _text;
        private readonly bool _start;
        private readonly bool _end;

        private Pattern(string? text, bool start, bool end) => (_text, _start, _end) = (text, start, end);

        /// <summary>Whether it is within ASCII.</summary>
        public bool Ascii => _text is null || !_text.AsSpan().ContainsAnyExceptInRange((char)0, (char)0x7F);

        /// <summary>The one name it matches, ignoring case, where it has no wildcard; else none.</summary>
        public string? Whole => _start || _end ? null : _text;

        /// <summary>The pattern <paramref name="query"/> is.</summary>
        /// <param name="query">What the filter was given.</param>
        /// <exception cref="FormatException">The runner refuses it: a wildcard with nothing beside it, or one within it.</exception>
        public static Pattern Of(string query)
        {
            ArgumentNullException.ThrowIfNull(query);

            if (query.Length == 0 || query == "*")
            {
                return new Pattern(null, false, false);
            }

            var start = query.StartsWith('*');
            var end = query.Length > 1 && query.EndsWith('*');
            var text = query[(start ? 1 : 0)..(end ? ^1 : ^0)];

            if (text.Length == 0)
            {
                throw new FormatException($"Filter expression '{query}' is not valid: wildcards must include text in the middle.");
            }

            if (text.Contains('*', StringComparison.Ordinal))
            {
                throw new FormatException($"Filter expression '{query}' is not valid: wildcards may only be at the beginning and/or end of a filter expression.");
            }

            return new Pattern(Unescaped(text), start, end);
        }

        /// <summary>Whether it matches <paramref name="value"/>, a name; none matches only a pattern of every name.</summary>
        /// <param name="value">The name, or none.</param>
        public bool Matches(string? value)
            => _text is null
                || (value is not null && (_start, _end) switch
                {
                    (true, true) => value.Contains(_text, StringComparison.OrdinalIgnoreCase),
                    (false, true) => value.StartsWith(_text, StringComparison.OrdinalIgnoreCase),
                    (true, false) => value.EndsWith(_text, StringComparison.OrdinalIgnoreCase),
                    _ => value.Equals(_text, StringComparison.OrdinalIgnoreCase),
                });

        /// <summary>
        /// <paramref name="text"/> with each <c>&amp;#x</c>, one to four hexadecimal digits and <c>;</c> the character they
        /// number, the leftmost first and the text read again from its start after each, as the runner does - here in one
        /// pass, each character kept on a stack and each <c>;</c> looking back at most eight: a character made may end, or
        /// begin, another such, but never one that ends before it.
        /// </summary>
        private static string Unescaped(string text)
        {
            if (!text.Contains("&#", StringComparison.Ordinal))
            {
                return text;
            }

            var kept = new System.Text.StringBuilder(text.Length);

            foreach (var character in text)
            {
                kept.Append(character);

                while (kept[^1] == ';' && Numbered(kept) is { } numbered)
                {
                    kept.Length -= numbered.Length;
                    kept.Append(numbered.Character);
                }
            }

            return kept.ToString();
        }

        /// <summary>The character the end of <paramref name="kept"/>, which is a <c>;</c>, numbers, and how long its number is written; none where it numbers none.</summary>
        private static (char Character, int Length)? Numbered(System.Text.StringBuilder kept)
        {
            var digits = 0;

            while (digits < 5 && kept.Length - 2 - digits >= 0 && char.IsAsciiHexDigit(kept[kept.Length - 2 - digits]))
            {
                digits++;
            }

            var x = kept.Length - 2 - digits;

            if (digits is 0 or > 4 || x < 2 || kept[x] is not ('x' or 'X') || kept[x - 1] != '#' || kept[x - 2] != '&')
            {
                return null;
            }

            var number = 0;

            for (var at = x + 1; at < kept.Length - 1; at++)
            {
                number = (number * 16) + Convert.ToInt32(kept[at].ToString(), 16);
            }

            return ((char)number, digits + 4);
        }
    }

    /// <summary>What a query chooses of a test.</summary>
    private abstract class Choice
    {
        /// <summary>
        /// Whether it chooses <paramref name="test"/>, as the evaluators <c>QueryFilterParser</c> builds decide it - a group
        /// by its choices in order, up to the first that decides it - without their recursion: each group and negation on the
        /// way down to the choice weighed is kept on a stack of its own, with the next of its choices, so a choice nested to
        /// any depth is weighed in steps of its size, as <see cref="QueryOf"/> reads it.
        /// </summary>
        /// <param name="test">A test of the program.</param>
        public bool Chooses(XunitCase test)
        {
            var open = new Stack<(Choice Choice, int Next)>();
            var choice = this;

            while (true)
            {
                // Down to the first choice that holds none: each group or negation on the way is left open.
                while (choice is Not or Group { Choices.Count: > 0 })
                {
                    Work.Step();
                    open.Push((choice, 1));
                    choice = choice is Not negation ? negation.Negated : ((Group)choice).Choices[0];
                }

                // A pattern of the test's, or a group of none, which chooses every test.
                var chosen = choice is not Leaf leaf || leaf.Matches(test);
                Choice? next = null;

                // Back up, through each negation and each group what is weighed decides, to a group that weighs one more.
                while (next is null)
                {
                    Work.Step();

                    if (!open.TryPop(out var frame))
                    {
                        return chosen;
                    }

                    if (frame.Choice is Not)
                    {
                        chosen = !chosen;
                    }
                    else if (frame.Choice is Group group && !group.DecidedBy(chosen) && frame.Next < group.Choices.Count)
                    {
                        open.Push((group, frame.Next + 1));
                        next = group.Choices[frame.Next];
                    }
                }

                choice = next;
            }
        }
    }

    /// <summary>A choice that holds no other: a pattern of a test's.</summary>
    private abstract class Leaf : Choice
    {
        /// <summary>Whether it matches <paramref name="test"/>.</summary>
        public abstract bool Matches(XunitCase test);
    }

    /// <summary>A test one part of whose name a pattern matches.</summary>
    private sealed class Of(Field field, Pattern pattern) : Leaf
    {
        /// <inheritdoc/>
        public override bool Matches(XunitCase test) => pattern.Matches(test.Of(field));
    }

    /// <summary>A test with a trait whose name one pattern matches and one of whose values another does.</summary>
    private sealed class HasTrait(Pattern name, Pattern value) : Leaf
    {
        /// <inheritdoc/>
        public override bool Matches(XunitCase test) => test.Holds(name, value);
    }

    /// <summary>A test another choice leaves.</summary>
    private sealed class Not(Choice negated) : Choice
    {
        /// <summary>The choice it leaves the tests of.</summary>
        public Choice Negated => negated;
    }

    /// <summary>A test some choices choose, together: every test where they are none.</summary>
    private abstract class Group(List<Choice> choices) : Choice
    {
        /// <summary>Its choices, in the order they are weighed.</summary>
        public List<Choice> Choices => choices;

        /// <summary>Whether a choice of its that chose a test, or did not, as <paramref name="chosen"/> says, decides it whatever the others do.</summary>
        public abstract bool DecidedBy(bool chosen);
    }

    /// <summary>A test each of some choices chooses; every test where they are none.</summary>
    private sealed class All(List<Choice> choices) : Group(choices)
    {
        /// <summary>It with one more choice.</summary>
        public All With(Choice choice)
        {
            Choices.Add(choice);
            return this;
        }

        /// <inheritdoc/>
        public override bool DecidedBy(bool chosen) => !chosen;
    }

    /// <summary>A test one of some choices chooses; every test where they are none.</summary>
    private sealed class Some(List<Choice> choices) : Group(choices)
    {
        /// <inheritdoc/>
        public override bool DecidedBy(bool chosen) => chosen;
    }
}

/// <summary>One test of an xUnit.net program, by what its filters read of it.</summary>
/// <param name="Assembly">The assembly's file name, without <c>.dll</c> or <c>.exe</c>.</param>
/// <param name="Class">The class's whole name: its namespace and a dot, then the types around it and its own, each after a <c>+</c>.</param>
/// <param name="Method">The method's name.</param>
/// <param name="DisplayName">The name it is shown by.</param>
/// <param name="Traits">Its traits, each name with its values.</param>
/// <param name="Id">What the program knows it by.</param>
internal sealed record XunitCase(string Assembly, string Class, string Method, string DisplayName, IReadOnlyList<KeyValuePair<string, IReadOnlyList<string>>> Traits, string Id)
{
    /// <summary>Where the class's own name and those of the types around it begin: after the last dot.</summary>
    private int Named => Class.LastIndexOf('.') + 1;

    /// <summary>
    /// What <paramref name="field"/> of it is. The namespace is read off the class's whole name - all before its last dot,
    /// none where it has none - as a class's namespace stands there whenever no name of a type holds a dot, which no type
    /// C# or Visual Basic compiles does: the listing says no namespace of its own.
    /// </summary>
    /// <param name="field">The part of its name.</param>
    public string? Of(XunitFilter.Field field) => field switch
    {
        XunitFilter.Field.Assembly => Assembly,
        XunitFilter.Field.Namespace => Named == 0 ? null : Class[..(Named - 1)],
        XunitFilter.Field.SimpleClass => Class[Named..],
        XunitFilter.Field.SimpleMethod => Method,
        XunitFilter.Field.Class => Class,
        XunitFilter.Field.Method => $"{Class}.{Method}",
        _ => DisplayName,
    };

    /// <summary>Whether it has a trait whose name <paramref name="name"/> matches, one of whose values <paramref name="value"/> matches.</summary>
    /// <param name="name">The pattern of the trait's name.</param>
    /// <param name="value">The pattern of one of its values.</param>
    public bool Holds(XunitFilter.Pattern name, XunitFilter.Pattern value)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(value);

        return Traits.Any(trait => name.Matches(trait.Key) && trait.Value.Any(value.Matches));
    }
}

/// <summary>
/// The tests of one xUnit.net program's listing, as its filters read them, and what a filter chooses of them: made once for
/// the listing, in steps linear in its tests, and a filter of whole names looked up.
/// </summary>
internal sealed class XunitCases
{
    private readonly IReadOnlyList<XunitCase> _cases;
    private readonly IReadOnlySet<string> _classes;
    private readonly Dictionary<XunitFilter.Field, Dictionary<string, List<int>>> _named;
    private readonly ILookup<string, int> _byId;

    /// <summary>
    /// Whether every test's name is read here alike on every runtime: it says its assembly, and no part of its name holds a
    /// dotless i or a long s, which a runtime may fold to ASCII or not.
    /// </summary>
    private readonly bool _read;

    private XunitCases(IReadOnlyList<XunitCase> cases, bool read)
    {
        _cases = cases;
        _read = read;
        _classes = cases.Select(test => test.Class).ToHashSet(StringComparer.Ordinal);
        _byId = Enumerable.Range(0, cases.Count).ToLookup(at => cases[at].Id, StringComparer.Ordinal);
        _named = new[] { XunitFilter.Field.Class, XunitFilter.Field.Method, XunitFilter.Field.DisplayName, XunitFilter.Field.Namespace }
            .ToDictionary(field => field, _ => new Dictionary<string, List<int>>(StringComparer.OrdinalIgnoreCase));

        for (var at = 0; at < cases.Count; at++)
        {
            Work.Step();

            foreach (var (field, names) in _named)
            {
                if (cases[at].Of(field) is { } name)
                {
                    if (!names.TryGetValue(name, out var tests))
                    {
                        names[name] = tests = [];
                    }

                    tests.Add(at);
                }
            }
        }
    }

    /// <summary>
    /// The tests of a listing, each of a class and a method, with the file of its assembly as the program's runtime names it
    /// on <paramref name="platform"/>: its name after the last separator of that system's paths, without <c>.dll</c> or
    /// <c>.exe</c>.
    /// </summary>
    /// <param name="tests">The tests listed (<see cref="TestApplications.ReadXunit"/>).</param>
    /// <param name="platform">The system the program runs on (<see cref="PlatformNames"/>).</param>
    public static XunitCases Of(IEnumerable<ApplicationTest> tests, string platform)
    {
        ArgumentNullException.ThrowIfNull(tests);

        var cases = new List<XunitCase>();
        var read = true;
        char[] separators = PlatformNames.Same(platform, PlatformNames.Windows) ? ['\\', '/'] : ['/'];

        foreach (var test in tests)
        {
            var file = test.Assembly is { } assembly ? assembly[(assembly.LastIndexOfAny(separators) + 1)..] : string.Empty;
            var named = file.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) || file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? file[..^4] : file;
            var made = new XunitCase(named, test.Class!, test.Method!, test.Shown, test.Traits, test.Id);

            read &= test.Assembly is not null
                && !new[] { named, made.Class, made.Method, made.DisplayName }
                    .Concat(made.Traits.SelectMany(trait => trait.Value.Prepend(trait.Key)))
                    .Any(name => name.AsSpan().ContainsAny('\u0131', '\u017F'));
            cases.Add(made);
        }

        return new XunitCases(cases, read);
    }

    /// <summary>
    /// The classes <paramref name="filter"/> chooses a test of; every class where it is empty; null where it is not read here
    /// alike on every runtime: a pattern beyond ASCII, or a name it may be matched against that is (<see cref="_read"/>).
    /// </summary>
    /// <param name="filter">The filter.</param>
    public IReadOnlySet<string>? Chosen(XunitFilter filter)
    {
        ArgumentNullException.ThrowIfNull(filter);

        if (filter.Empty)
        {
            return _classes;
        }

        if (!filter.Ascii || !_read)
        {
            return null;
        }

        var asked = filter.Ids is { } ids ? ids.SelectMany(id => _byId[id])
            : filter.Lookup is { } lookup
            ? lookup.Names.SelectMany(name => _named[lookup.Field].GetValueOrDefault(name) ?? [])
            : Enumerable.Range(0, _cases.Count);
        var chosen = new HashSet<string>(StringComparer.Ordinal);

        foreach (var at in asked)
        {
            Work.Step();

            if (filter.Chooses(_cases[at]))
            {
                chosen.Add(_cases[at].Class);
            }
        }

        return chosen;
    }
}
