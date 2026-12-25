using System.Globalization;
using System.Text;
using DssHarness.Core.FileSystem;

namespace DssHarness.Core.Repository;

/// <summary>
/// A pattern that holds a choice <c>{a,b}</c> or a class <c>[ch]</c>, as <see cref="GlobPattern"/> reads one: its grammar's
/// wildcards, a choice whose alternatives may hold any of the grammar - separators and choices among them - and a class,
/// <c>[ch]</c>, <c>[a-z]</c>, <c>[!x]</c> or <c>[^x]</c>, one character of a name.
/// </summary>
/// <remarks>
/// <para>
/// One that holds a choice means what it means with each alternative written in its place - so <c>{src/a,b}.c</c> is
/// <c>src/a.c</c> from the root, and <c>b.c</c> at any depth - yet is never written out so: it is read once into places
/// (<see cref="Place"/>), each character of the pattern one or two, and a path is walked once, holding the places it may
/// stand at. A walk's work is the path's length by the pattern's, however many ways its choices combine.
/// </para>
/// <para>
/// A name may itself hold brackets or braces (<c>app/[id]/page.tsx</c>, <c>{{cookiecutter.slug}}/x.py</c>): each class, and
/// each choice that stands in no other, is met too by its own letters as they stand, so such a path is found by its own
/// name, whatever wildcards stand beside it. A choice inside another is a choice alone.
/// </para>
/// </remarks>
internal sealed class GlobPlaces
{
    /// <summary>Where a path stands before its first name is read, as <see cref="Step"/> takes it.</summary>
    internal const string Beginning = "^";

    /// <summary>How a character the grammar reads is written where it is part of a name, as a refusal says it.</summary>
    private const string OfAName = "or '?' where the character is part of a name";

    /// <summary>How many ways a walk comes to a place (<see cref="Way"/>).</summary>
    private const int Ways = 6;

    /// <summary>The places, in the pattern's order, each going on to a later one alone, the last its end.</summary>
    private readonly IReadOnlyList<Place> _places;

    /// <summary>Whether it is matched from the root alone, whatever it holds.</summary>
    private readonly bool _anchored;

    private GlobPlaces(IReadOnlyList<Place> places, bool anchored)
    {
        _places = places;
        _anchored = anchored;
    }

    /// <summary>What a place takes of a path.</summary>
    private enum Takes
    {
        /// <summary>One character, the place's own.</summary>
        Letter,

        /// <summary>One character of a name: <c>?</c>.</summary>
        One,

        /// <summary>Any run of a name's characters: <c>*</c>.</summary>
        Run,

        /// <summary>Whole names, any number of them: <c>**</c>.</summary>
        Names,

        /// <summary>One character of a name that a class holds, or does not hold.</summary>
        Class,

        /// <summary>One character of several, each going on to a place of its own: what a class's characters key to.</summary>
        Branch,

        /// <summary>The separator between two names.</summary>
        Separator,

        /// <summary>Nothing: what stands before it took a part of a name, though it may have taken no character of the name's key.</summary>
        Begun,

        /// <summary>Nothing: the pattern goes on at any of several places.</summary>
        Either,

        /// <summary>Nothing: the pattern goes on elsewhere, past the alternatives not taken.</summary>
        On,

        /// <summary>Nothing: the pattern's end.</summary>
        End,
    }

    /// <summary>How a walk came to a place, which decides what it may go on to.</summary>
    private enum Way
    {
        /// <summary>
        /// From the path's root, nothing of the pattern taken yet: a separator there - of <c>{,src}/a.c</c>, whose first
        /// alternative holds nothing - stands for the root, and for nothing of the path.
        /// </summary>
        AtStart,

        /// <summary>From the path's root.</summary>
        FromRoot,

        /// <summary>From a name beneath the root, as a pattern with no separator is matched: the walk ends at the pattern's first.</summary>
        FromBeneath,

        /// <summary>From the root, past a <c>**</c> that stood for no name: the separator after it stands for nothing either.</summary>
        PastNoNames,

        /// <summary>From the root, past a <c>.</c> written first: the separator after it stands for the root, as in <c>./a.c</c>.</summary>
        PastDot,

        /// <summary>
        /// From the root, a <c>.</c> written first taken as a name's first character, as of <c>.env</c>: no name of a path is a
        /// <c>.</c> alone, so no separator is taken before another part of the name is.
        /// </summary>
        InDot,
    }

    /// <summary>Whether <paramref name="pattern"/> holds a character of a choice or a class, and so is read here: a brace, or the bracket that begins a class.</summary>
    /// <param name="pattern">The pattern, as written.</param>
    internal static bool Holds(string pattern) => pattern.AsSpan().IndexOfAny('{', '}', '[') >= 0;

    /// <summary>
    /// Reads <paramref name="pattern"/>, or says why it cannot be read: a brace or a bracket nothing closes, a brace that
    /// closes nothing, a <c>**</c> beside a character of a name, or a name some of its alternatives leave empty, a <c>.</c> or a
    /// <c>..</c>. An empty one is read in two places: the first, a <c>.</c> too, where a separator follows it, is the root's; and
    /// the last, past a separator, names all that is beneath the directory before it.
    /// </summary>
    /// <param name="pattern">The pattern, its separators forward, none first, one last where it was written with one.</param>
    /// <param name="anchored">Whether it is matched from the root alone, whatever it holds.</param>
    /// <param name="groups">Whether it holds choices and classes; where not, a brace and a bracket are characters of a name.</param>
    internal static (GlobPlaces? Read, string? Problem) Read(string pattern, bool anchored, bool groups = true)
    {
        var reading = new Reading(pattern, groups);

        return reading.Problem() is { } problem ? (null, problem) : (new GlobPlaces(reading.Places, anchored), null);
    }

    /// <summary>Everything beneath <paramref name="directory"/>, every character of it one of a name as it stands, a wildcard's among them.</summary>
    /// <param name="directory">The directory, from the root, its names separated by <c>/</c>.</param>
    internal static GlobPlaces Below(string directory)
        => new(
            [
                .. $"{directory}/".Select(character => new Place(character == '/' ? Takes.Separator : Takes.Letter, Letters: true) { Letter = character }),
                new Place(Takes.Names),
                new Place(Takes.End) { Ends = true },
            ],
            anchored: true);

    /// <summary>
    /// <paramref name="pattern"/>, one <see cref="Read"/> reads, written with no choice and no class and matching no less: each
    /// that holds no separator and no <c>**</c> a <c>*</c>, and each name one that does stands in a <c>**</c> - and so the first
    /// name, where its alternatives leave it nothing, or a <c>.</c>, and what follows it is the root's own.
    /// </summary>
    /// <param name="pattern">The pattern, as <see cref="Read"/> takes it, but for a separator it may begin with.</param>
    internal static string Broader(string pattern)
    {
        var written = new StringBuilder();
        var name = new StringBuilder();
        var names = false;
        var from = pattern.StartsWith('/') ? 1 : 0;
        written.Append(pattern, 0, from);

        // Whether every name so far may be the root's, as one whose alternatives may leave it nothing is where none stands before it.
        var root = true;

        for (var at = from; at < pattern.Length; at++)
        {
            switch (pattern[at])
            {
                case '[':
                    at = ClassEnd(pattern, at)!.Value;
                    name.Append('*');
                    break;

                case '{':
                    var began = at;
                    var open = 1;

                    while (open > 0)
                    {
                        at++;

                        if (pattern[at] == '[')
                        {
                            at = ClassEnd(pattern, at)!.Value;
                        }

                        open += pattern[at] == '{' ? 1 : pattern[at] == '}' ? -1 : 0;
                    }

                    names |= pattern.AsSpan(began, at - began).Contains('/') || pattern.AsSpan(began, at - began).IndexOf("**") >= 0;
                    name.Append('*');
                    break;

                case '/':
                    // Each name none but the root's stands before, asked once whether a path of what follows alone is matched past it.
                    root = root && Read($"{pattern[from..at]}/x", anchored: true).Read is { } first && first.Matches(["x"], StringComparison.Ordinal);
                    names |= root;
                    from = at + 1;
                    EndName();
                    written.Append('/');
                    break;

                default:
                    name.Append(pattern[at]);
                    break;
            }
        }

        EndName();
        return written.ToString();

        // The name written so far, ended: any number of names where a choice of whole ones stands in it, and else with each
        // '*' beside another one with it, which '**' would not be.
        void EndName()
        {
            var one = name.ToString();
            name.Clear();

            if (names || one == "**")
            {
                written.Append("**");
                names = false;
                return;
            }

            for (var at = 0; at < one.Length; at++)
            {
                if (one[at] != '*' || at == 0 || one[at - 1] != '*')
                {
                    written.Append(one[at]);
                }
            }
        }
    }

    /// <summary>
    /// Whether <paramref name="path"/>, or a directory it is beneath, is matched: the pattern's end reached where a name of the
    /// path ends - of one that ends in a separator, only where another name follows.
    /// </summary>
    /// <param name="path">The path's names, from the root.</param>
    /// <param name="comparison">How characters are compared, a class's among them.</param>
    internal bool Matches(IEnumerable<string> path, StringComparison comparison)
    {
        var walk = new Walk(_places, comparison);
        var first = true;

        foreach (var name in path)
        {
            if (walk.Reads(name, first, _anchored))
            {
                return true;
            }

            first = false;
        }

        return false;
    }

    /// <summary>
    /// Where a path stands once <paramref name="name"/> is read where it stood at <paramref name="places"/>: the places it may
    /// stand at now, spelled alike for two paths every continuation of which is matched alike; whether a directory above the
    /// name is matched; and whether the names read so far are.
    /// </summary>
    /// <param name="places">Where it stood: <see cref="Beginning"/>, or what this gave.</param>
    /// <param name="name">Its next name.</param>
    /// <param name="comparison">How characters are compared.</param>
    internal (string Places, bool Above, bool Here) Step(string places, string name, StringComparison comparison)
    {
        var walk = new Walk(_places, comparison);
        var first = places == Beginning;

        if (!first)
        {
            walk.StandAt(places);
        }

        var reached = walk.Reads(name, first, _anchored);

        return (reached ? string.Empty : walk.Standing, walk.ReachedAbove, reached && !walk.ReachedAbove);
    }

    /// <summary>
    /// Whether some path is matched by this pattern and by <paramref name="other"/> both. Two names that hold a class and
    /// neither a wildcard nor a choice are two names as they stand - <c>[id]</c> and <c>[userId]</c>, two routes - so a
    /// character both would take by a class of theirs is no meeting of the two (<see cref="Place.InAName"/>).
    /// </summary>
    /// <param name="other">The other pattern.</param>
    /// <param name="comparison">How characters are compared.</param>
    /// <param name="holdsBeneath">Whether this one matches what is beneath a path it matches: where not, only what the other names there in names written out.</param>
    /// <param name="otherHoldsBeneath">Whether the other does.</param>
    /// <remarks>
    /// The two are walked together over the paths there may be, each pair of places they may stand at decided once and a counted
    /// step: work that grows as the product of their lengths, on a stack of its own.
    /// </remarks>
    internal bool Meets(GlobPlaces other, StringComparison comparison, bool holdsBeneath, bool otherHoldsBeneath)
        => new Meeting(this, other, comparison, holdsBeneath, otherHoldsBeneath).Found();

    /// <summary>
    /// The pattern over the key a check that refuses compares names by (<see cref="PathCase.Refusing"/>), to be walked by each
    /// name's key and compared exactly: each run of letters keyed whole, a <c>?</c> what one character of a name may key to -
    /// nothing, up to <see cref="UnicodeFolding.Widest"/> - and a class what each character it holds keys to. Or why the key
    /// cannot match it soundly: text that may key together with what stands beside it (<see cref="UnicodeFolding.Bounded"/>),
    /// where what stands there is a wildcard, or a character that may too; or a class of what it does not hold, whose
    /// characters no key tells from another spelling of one it does.
    /// </summary>
    internal (GlobPlaces? Read, string? Unsound) Keyed()
    {
        var keying = new Keying(_places);

        return keying.Unsound() is { } unsound ? (null, unsound) : (new GlobPlaces(keying.Places, _anchored), null);
    }

    /// <summary>Where the class that begins at <paramref name="at"/> of <paramref name="text"/> ends, at its <c>]</c> - one written first in it is one it holds - or null where its name holds none.</summary>
    private static int? ClassEnd(string text, int at)
    {
        var from = ClassBegins(text, at);

        for (var end = from; end < text.Length && text[end] != '/'; end++)
        {
            if (text[end] == ']' && end > from)
            {
                return end;
            }
        }

        return null;
    }

    /// <summary>Where what the class that begins at <paramref name="at"/> holds begins: past its bracket, and past the <c>!</c> or <c>^</c> of one of what it does not hold.</summary>
    private static int ClassBegins(string text, int at) => at + (at + 1 < text.Length && text[at + 1] is '!' or '^' ? 2 : 1);

    /// <summary>
    /// What may stand right before each of <paramref name="places"/>, and what each may begin with, whichever alternatives are
    /// taken - a class's and a choice's own letters apart: one pass forward and one back, every place going on to a later one alone.
    /// </summary>
    /// <param name="places">The places.</param>
    /// <param name="edge">What stands before the first.</param>
    /// <param name="closes">What the one at a place, which takes something, leaves at its end.</param>
    /// <param name="opens">What it begins with.</param>
    private static (int[] Before, int[] After) Sides(IReadOnlyList<Place> places, int edge, Func<int, int> closes, Func<int, int> opens)
    {
        var before = new int[places.Count + 1];
        var after = new int[places.Count + 1];
        before[0] = edge;

        for (var at = 0; at < places.Count; at++)
        {
            Work.Steps(1 + places[at].To.Count);

            if (places[at].Letters)
            {
                continue;
            }

            if (places[at].Takes is Takes.Either or Takes.On)
            {
                foreach (var to in places[at].To)
                {
                    before[to] |= before[at];
                }
            }
            else if (before[at] != 0)
            {
                before[at + 1] |= closes(at);
            }
        }

        for (var at = places.Count - 1; at >= 0; at--)
        {
            after[at] = places[at].Takes is Takes.Either or Takes.On
                ? places[at].To.Where(to => !places[to].Letters).Aggregate(0, (sides, to) => sides | after[to])
                : opens(at);
        }

        return (before, after);
    }

    /// <summary>Whether a walk that came to a place by <paramref name="way"/> may take a character there.</summary>
    private static bool Stands(Takes takes, Way way)
        => way is not (Way.PastNoNames or Way.PastDot) && takes is not (Takes.Either or Takes.On or Takes.Begun or Takes.End);

    /// <summary>The way a walk that came by <paramref name="way"/> goes on by past a part of a name, a <c>*</c> that took no character among them.</summary>
    private static Way Past(Way way) => way is Way.AtStart or Way.InDot ? Way.FromRoot : way;

    /// <summary>The way a walk that came to <paramref name="place"/> by <paramref name="way"/> goes on by once it took a character there.</summary>
    private static Way Took(Place place, Way way)
        => way == Way.AtStart && IsDot(place) ? Way.InDot
            : Past(way);

    /// <summary>Whether a place is a <c>.</c> written as one, never among a class's or a choice's own letters.</summary>
    private static bool IsDot(Place place) => place is { Takes: Takes.Letter, Letter: '.', Letters: false };

    /// <summary>Whether a pattern's end is one where a walk that came by <paramref name="way"/> comes to it as a name ends.</summary>
    private static bool Ended(Way way) => way is not (Way.PastNoNames or Way.PastDot or Way.InDot);

    /// <summary>The places a walk at <paramref name="place"/> goes on to with nothing taken, and the way it comes to each: the one rule a path's walk and two patterns' meeting go on by.</summary>
    /// <param name="places">The pattern's places.</param>
    /// <param name="place">The place.</param>
    /// <param name="way">How the walk came to it.</param>
    /// <param name="begins">Whether a name begins where the walk stands.</param>
    private static IEnumerable<(int Place, Way Way)> Onto(IReadOnlyList<Place> places, int place, Way way, bool begins)
    {
        switch (places[place].Takes)
        {
            case Takes.Either:
            case Takes.On:
                foreach (var to in places[place].To)
                {
                    yield return (to, way);
                }

                break;

            case Takes.Begun when way is not (Way.PastNoNames or Way.PastDot):
                yield return (place + 1, Took(places[place], way));
                break;

            case Takes.Letter when way == Way.AtStart && IsDot(places[place]):
                yield return (place + 1, Way.PastDot);
                break;

            case Takes.Separator when way == Way.AtStart:
                yield return (place + 1, way);
                break;

            case Takes.Separator when way is Way.PastNoNames or Way.PastDot:
                yield return (place + 1, Way.FromRoot);
                break;

            case Takes.Names when way is Way.AtStart or Way.FromRoot:
                // What it stands for may end here, where it took a name; or it may stand for none, or for no more.
                yield return (place + 1, Way.FromRoot);

                if (begins)
                {
                    yield return (place + 1, Way.PastNoNames);
                }

                break;

            case Takes.Run when Stands(Takes.Run, way):
                yield return (place + 1, Past(way));
                break;
        }
    }

    /// <summary>One place of a pattern, the next one after it where it says no other.</summary>
    /// <param name="Takes">What it takes of a path.</param>
    /// <param name="Letters">Whether it is of a class's or a choice's own letters, taken as they stand.</param>
    private sealed record Place(Takes Takes, bool Letters = false)
    {
        /// <summary>The character a <see cref="Takes.Letter"/> takes.</summary>
        public char Letter { get; init; }

        /// <summary>What a <see cref="Takes.Class"/> holds: its characters and ranges, as written.</summary>
        public string Held { get; init; } = string.Empty;

        /// <summary>Whether a <see cref="Takes.Class"/> takes what it does not hold.</summary>
        public bool Not { get; init; }

        /// <summary>Whether a <see cref="Takes.Class"/> stands in a name that holds no wildcard and no choice: one that may be a name as it stands.</summary>
        public bool InAName { get; init; }

        /// <summary>Where the pattern goes on: an <see cref="Takes.Either"/>'s places, and the one of an <see cref="Takes.On"/>.</summary>
        public List<int> To { get; init; } = [];

        /// <summary>Each character a <see cref="Takes.Branch"/> takes, and the place it goes on to.</summary>
        public Dictionary<char, int> Branches { get; } = [];

        /// <summary>Whether the pattern may end here with nothing more taken: at its end, or past alternatives that hold nothing.</summary>
        public bool Ends { get; set; }

        /// <summary>Whether <paramref name="character"/> is one a <see cref="Takes.Class"/> takes.</summary>
        public bool Holds(char character, StringComparison comparison)
        {
            Work.Steps(Held.Length);

            foreach (var (from, to) in Ranges())
            {
                if (from == to
                    ? GlobPattern.Same(from, character, comparison)
                    : Within(from, character, to)
                        || (comparison == StringComparison.OrdinalIgnoreCase
                            && (Within(from, char.ToUpperInvariant(character), to) || Within(from, char.ToLowerInvariant(character), to))))
                {
                    return !Not;
                }
            }

            return Not;

            static bool Within(char from, char character, char to) => from <= character && character <= to;
        }

        /// <summary>What a <see cref="Takes.Class"/> holds, a range each, a character one of itself; a range that begins after it ends holds nothing.</summary>
        public IEnumerable<(char From, char To)> Ranges()
        {
            for (var at = 0; at < Held.Length; at++)
            {
                if (at + 2 < Held.Length && Held[at + 1] == '-')
                {
                    yield return (Held[at], Held[at + 2]);
                    at += 2;
                }
                else
                {
                    yield return (Held[at], Held[at]);
                }
            }
        }

        /// <summary>Every character of a name a <see cref="Takes.Class"/> takes, a bit each.</summary>
        public ulong[] Taken(StringComparison comparison)
        {
            var taken = new ulong[(char.MaxValue + 1) / 64];

            for (var character = 0; character <= char.MaxValue; character++)
            {
                if (character != '/' && Holds((char)character, comparison))
                {
                    taken[character / 64] |= 1UL << (character % 64);
                }
            }

            return taken;
        }
    }

    /// <summary>One reading of a pattern into its places, a character at a time, in one pass and with no call within a call.</summary>
    /// <param name="text">The pattern, as <see cref="Read"/> takes it.</param>
    /// <param name="groups">Whether it holds choices and classes.</param>
    private sealed class Reading(string text, bool groups)
    {
        /// <summary>What may stand at a place's side: the pattern's edge or a separator.</summary>
        private const int Edge = 1;

        /// <summary>What may stand at a place's side: a character of a name.</summary>
        private const int OfName = 2;

        private readonly List<Place> _places = [];

        /// <summary>The choices open where the reading stands, the innermost last: each its first character, its place, and where each alternative read ends.</summary>
        private readonly Stack<(int From, Place Either, List<Place> Ended)> _open = new();

        /// <summary>The name <see cref="NamesAsItStands"/> looked at last: where it ends, and whether it holds no wildcard and no choice.</summary>
        private (int End, bool AsItStands) _name;

        /// <summary>The places read, the pattern's end last.</summary>
        public IReadOnlyList<Place> Places => _places;

        /// <summary>Reads the pattern; why it cannot be read, or null where it can.</summary>
        public string? Problem()
        {
            for (var at = 0; at < text.Length; at++)
            {
                switch (text[at])
                {
                    // Braces that hold nothing are no choice: the two characters of a name.
                    case '{' when groups && at + 1 < text.Length && text[at + 1] == '}':
                        AddCharacter('{', letters: false);
                        AddCharacter('}', letters: false);
                        at++;
                        break;

                    case '{' when groups:
                        _open.Push((at, Add(Takes.Either), []));
                        _open.Peek().Either.To.Add(_places.Count);
                        break;

                    case ',' when _open.Count > 0:
                        _open.Peek().Ended.Add(Add(Takes.On));
                        _open.Peek().Either.To.Add(_places.Count);
                        break;

                    case '}' when groups && _open.Count == 0:
                        return $"holds a '}}' that closes no '{{': write a choice '{{a,b}}', {OfAName}";

                    case '}' when groups:
                        Close(at);
                        break;

                    case '[' when groups:
                        if (Class(at) is not { } last)
                        {
                            return $"holds a '[' no ']' of the same name closes: write one of several characters '[ch]', {OfAName}";
                        }

                        at = last;
                        break;

                    case '*' when at + 1 < text.Length && text[at + 1] == '*':
                        Add(Takes.Names);
                        at++;
                        break;

                    default:
                        AddCharacter(text[at], letters: false);
                        break;
                }
            }

            if (_open.Count > 0)
            {
                return $"holds a '{{' no '}}' closes: write a choice '{{a,b}}', {OfAName}";
            }

            Add(Takes.End);
            return Judged();
        }

        private Place Add(Takes takes)
        {
            var place = new Place(takes);
            _places.Add(place);
            return place;
        }

        /// <summary>The place of a character of the pattern, a wildcard one unless it is among <paramref name="letters"/>, taken as they stand.</summary>
        private void AddCharacter(char character, bool letters)
            => _places.Add(new Place(
                character switch
                {
                    '/' => Takes.Separator,
                    '*' when !letters => Takes.Run,
                    '?' when !letters => Takes.One,
                    _ => Takes.Letter,
                },
                letters) { Letter = character });

        /// <summary>
        /// Closes the innermost choice at its <c>}</c>, every alternative going on after it; one that stands in no other
        /// given its own letters for an alternative more. What a choice inside another is written with is among those
        /// letters already, so each character of the pattern is written out so once.
        /// </summary>
        private void Close(int at)
        {
            var (from, either, ended) = _open.Pop();

            if (_open.Count == 0)
            {
                ended.Add(Add(Takes.On));
                Own(either, from, at);
            }

            foreach (var on in ended)
            {
                on.To.Add(_places.Count);
            }
        }

        /// <summary>One alternative more of <paramref name="either"/>: the pattern's own letters from <paramref name="from"/> to <paramref name="to"/>, the last thing of it written.</summary>
        private void Own(Place either, int from, int to)
        {
            either.To.Add(_places.Count);

            for (var at = from; at <= to; at++)
            {
                AddCharacter(text[at], letters: true);
            }
        }

        /// <summary>Reads the class that begins at <paramref name="at"/>, or its own letters; the place of its <c>]</c>, or null where its name holds none.</summary>
        private int? Class(int at)
        {
            if (ClassEnd(text, at) is not { } end)
            {
                return null;
            }

            var from = ClassBegins(text, at);
            var either = Add(Takes.Either);
            either.To.Add(_places.Count);
            _places.Add(new Place(Takes.Class) { Held = text[from..end], Not = from > at + 1, InAName = NamesAsItStands(at) });
            var on = Add(Takes.On);
            Own(either, at, end);
            on.To.Add(_places.Count);
            return end;
        }

        /// <summary>Whether the name the character at <paramref name="at"/> stands in holds no wildcard and no choice, each name looked at once.</summary>
        private bool NamesAsItStands(int at)
        {
            if (at >= _name.End)
            {
                var from = text.LastIndexOf('/', at) + 1;
                var end = text.IndexOf('/', at) is var separator && separator < 0 ? text.Length : separator;
                _name = (end, text.AsSpan(from, end - from).IndexOfAny("*?{}") < 0);
            }

            return _open.Count == 0 && _name.AsItStands;
        }

        /// <summary>
        /// Tells each place whether the pattern may end at it, and answers why a <c>**</c> of it stands for no names: one that a
        /// character of a name may stand beside, whichever alternatives are taken.
        /// </summary>
        private string? Judged()
        {
            var (before, after) = Sides(
                _places,
                Edge,
                at => _places[at].Takes is Takes.Separator ? Edge : OfName,
                at => _places[at].Takes is Takes.End or Takes.Separator ? Edge : OfName);

            for (var at = _places.Count - 1; at >= 0; at--)
            {
                var place = _places[at];
                place.Ends = place.Takes == Takes.End || place.To.Exists(to => _places[to].Ends);

                if (place.Takes == Takes.Names && ((before[at] | after[at + 1]) & OfName) != 0)
                {
                    return GlobPattern.NamesInsideAName;
                }
            }

            return Misnamed();
        }

        /// <summary>What the name written so far may be where a place stands, each alternative before it taken one way or another.</summary>
        [Flags]
        private enum Name
        {
            /// <summary>Nothing of the pattern, or separators alone.</summary>
            None = 1,

            /// <summary>Nothing, past the separator of a <c>./</c> the pattern begins with.</summary>
            Rooted = 2,

            /// <summary>Nothing, past a separator.</summary>
            Empty = 4,

            /// <summary>A <c>.</c> the pattern begins with.</summary>
            FirstDot = 8,

            /// <summary>A <c>.</c> past a separator.</summary>
            Dot = 16,

            /// <summary><c>..</c></summary>
            Dots = 32,

            /// <summary>Any other name.</summary>
            Other = 64,
        }

        /// <summary>
        /// Why a name of the pattern, some of its alternatives taken, is none a path holds: one that is nothing or a <c>.</c>
        /// between two separators, or a <c>..</c> - refused in the words the same name is where it is written out
        /// (<see cref="GlobPattern.Problem"/>) - or a whole pattern that is nothing, or the root. A first name that is nothing
        /// or a <c>.</c>, a separator after it, is the root's, and the pattern goes on from there.
        /// </summary>
        private string? Misnamed()
        {
            var names = new Name[_places.Count + 1];
            names[0] = Name.None;

            for (var at = 0; at < _places.Count; at++)
            {
                var (place, name) = (_places[at], names[at]);
                Work.Steps(1 + place.To.Count);

                switch (place.Takes)
                {
                    case var _ when name == 0 || place.Letters:
                        break;

                    case Takes.Either or Takes.On:
                        place.To.ForEach(to => names[to] |= name);
                        break;

                    case Takes.Letter when place.Letter == '.':
                        names[at + 1] |= Dotted(name);
                        break;

                    case Takes.Separator when name.HasFlag(Name.Dots):
                    case Takes.End when name.HasFlag(Name.Dots):
                        return GlobPattern.Climbs;

                    case Takes.Separator when (name & (Name.Rooted | Name.Empty | Name.Dot)) != 0:
                    case Takes.End when name.HasFlag(Name.Dot):
                        return $"{PathPatterns.Misspelt}, as this one is with one of its alternatives written in its place";

                    case Takes.Separator:
                        names[at + 1] |= (name.HasFlag(Name.None) ? Name.None : 0) | (name.HasFlag(Name.FirstDot) ? Name.Rooted : 0) | (name.HasFlag(Name.Other) ? Name.Empty : 0);
                        break;

                    case Takes.End when name.HasFlag(Name.None):
                        return "holds nothing with one of its alternatives written in its place";

                    case Takes.End when (name & (Name.Rooted | Name.FirstDot)) != 0:
                        return "is '.', the root itself, with one of its alternatives written in its place";

                    case Takes.End:
                        break;

                    default:
                        names[at + 1] |= Name.Other;
                        break;
                }
            }

            return null;

            static Name Dotted(Name name)
                => (name.HasFlag(Name.None) ? Name.FirstDot : 0)
                    | ((name & (Name.Rooted | Name.Empty)) != 0 ? Name.Dot : 0)
                    | ((name & (Name.FirstDot | Name.Dot)) != 0 ? Name.Dots : 0)
                    | ((name & (Name.Dots | Name.Other)) != 0 ? Name.Other : 0);
        }
    }

    /// <summary>A pattern's places read over the key a check that refuses compares names by (<see cref="GlobPlaces.Keyed"/>).</summary>
    /// <param name="read">The places, as the pattern reads.</param>
    private sealed class Keying(IReadOnlyList<Place> read)
    {
        /// <summary>What may stand at a place's side: the pattern's edge or a separator.</summary>
        private const int Edge = 1;

        /// <summary>What may stand at a place's side: text that keys alone there.</summary>
        private const int KeysAlone = 2;

        /// <summary>What may stand at a place's side: a wildcard, or text that may key together with what is beside it.</summary>
        private const int MayJoin = 4;

        private readonly List<Place> _places = [];

        /// <summary>Each run of letters as one text, at the first place of it; null at every other place.</summary>
        private readonly string?[] _texts = new string?[read.Count];

        /// <summary>What each class's characters key to, by its place.</summary>
        private readonly Dictionary<int, HashSet<string>> _keys = [];

        /// <summary>The places over the key.</summary>
        public IReadOnlyList<Place> Places => _places;

        /// <summary>Reads the places over the key; why the key cannot match them soundly, or null where it can.</summary>
        public string? Unsound()
        {
            var begins = Runs();
            var sound = new (bool Opens, bool Closes)[read.Count];

            for (var at = 0; at < read.Count; at++)
            {
                if (_texts[at] is { } text)
                {
                    // Text that keys as nothing stands for nothing: what is on one side of it stands beside what is on the other.
                    sound[at] = UnicodeFolding.Key(text).Length == 0 ? (false, false) : UnicodeFolding.Bounded(text);
                }
                else if (read[at].Takes == Takes.Class)
                {
                    if (read[at].Not)
                    {
                        return $"holds '[!{read[at].Held}]', every character but those, which a rule that refuses cannot hold in every spelling a file system takes for a name: "
                            + "write the characters it refuses, or '*' for any";
                    }

                    (_keys[at], sound[at]) = KeysOf(read[at]);
                }
            }

            var (before, after) = Sides(
                read,
                Edge,
                at => read[at].Takes switch
                {
                    Takes.Separator => Edge,
                    Takes.Letter or Takes.Class => sound[begins[at]].Closes ? KeysAlone : MayJoin,
                    _ => MayJoin,
                },
                at => read[at].Takes switch
                {
                    Takes.End or Takes.Separator => Edge,
                    Takes.Letter or Takes.Class => sound[begins[at]].Opens ? KeysAlone : MayJoin,
                    _ => MayJoin,
                });

            for (var at = 0; at < read.Count; at++)
            {
                var (said, length) = _texts[at] is { } text ? (text, text.Length) : read[at].Takes == Takes.Class ? ($"[{read[at].Held}]", 1) : (null, 0);

                if (said is null || (length == said.Length && UnicodeFolding.Key(said).Length == 0))
                {
                    continue;
                }

                if (!sound[at].Opens && (before[at] & MayJoin) != 0)
                {
                    return KeyedSegment.Unsound(said, "after", "beginning");
                }

                if (!sound[at].Closes && (after[at + length] & MayJoin) != 0)
                {
                    return KeyedSegment.Unsound(said, "before", "ending");
                }
            }

            Write();
            return null;
        }

        /// <summary>
        /// Reads each run of letters into one text (<see cref="_texts"/>), and gives each place the first of its run, itself
        /// where it is in none: a run holds no place past its first that another place goes on to.
        /// </summary>
        private int[] Runs()
        {
            var begins = new int[read.Count];
            var gone = new bool[read.Count + 1];

            foreach (var to in read.SelectMany(place => place.To))
            {
                gone[to] = true;
            }

            for (var at = 0; at < read.Count; at++)
            {
                begins[at] = at > 0 && !gone[at] && read[at].Takes == Takes.Letter && read[at - 1].Takes == Takes.Letter && read[at - 1].Letters == read[at].Letters
                    ? begins[at - 1]
                    : at;
            }

            foreach (var run in Enumerable.Range(0, read.Count).Where(at => read[at].Takes == Takes.Letter).GroupBy(at => begins[at]))
            {
                _texts[run.Key] = string.Concat(run.Select(at => read[at].Letter));
            }

            return begins;
        }

        /// <summary>What each character a class holds keys to, each once, and whether every one of them keys alone among any text beside it.</summary>
        private static (HashSet<string> Keys, (bool Opens, bool Closes) Sound) KeysOf(Place held)
        {
            var keys = new HashSet<string>(StringComparer.Ordinal);
            var (opens, closes) = (true, true);
            var past = -1;

            // The ranges in order, so that a character several of them hold is keyed once.
            foreach (var (from, to) in held.Ranges().Where(range => range.From <= range.To).Order())
            {
                for (var character = Math.Max(from, past + 1); character <= to; character++)
                {
                    if (character != '/')
                    {
                        var text = ((char)character).ToString();
                        var key = UnicodeFolding.Key(text);
                        var sound = key.Length == 0 ? (Opens: false, Closes: false) : UnicodeFolding.Bounded(text);
                        opens &= sound.Opens;
                        closes &= sound.Closes;
                        keys.Add(key);
                    }
                }

                past = Math.Max(past, to);
            }

            return (keys, (opens, closes));
        }

        /// <summary>Writes each place of the pattern over the key, each it goes on to where that one is written.</summary>
        private void Write()
        {
            var written = new int[read.Count];
            var going = new List<(Place Place, List<int> To)>();

            for (var at = 0; at < read.Count; at++)
            {
                written[at] = _places.Count;

                switch (read[at].Takes)
                {
                    case Takes.Letter when _texts[at] is { } text:
                        // Only a '.' written as one is the root's, never another character that keys as one.
                        var key = UnicodeFolding.Key(text);

                        foreach (var character in key)
                        {
                            _places.Add(new Place(Takes.Letter, read[at].Letters || text[0] != '.') { Letter = character });
                        }

                        // Letters that key as nothing - alone or past a '.' - and a wildcard or a class that takes nothing of the
                        // key take a part of a name still: what follows them is no first name's, and a '.' before them no root.
                        if (key.Length == 0 || (key == "." && text != "."))
                        {
                            _places.Add(new Place(Takes.Begun));
                        }

                        break;

                    case Takes.Letter:
                        break;

                    case Takes.One:
                        // Nothing, or one character more, as many times as one character may key to.
                        var past = _places.Count + (2 * UnicodeFolding.Widest);

                        for (var each = 0; each < UnicodeFolding.Widest; each++)
                        {
                            _places.Add(new Place(Takes.Either) { To = [_places.Count + 1, past] });
                            _places.Add(new Place(Takes.One));
                        }

                        _places.Add(new Place(Takes.Begun));
                        break;

                    case Takes.Class:
                        WriteKeys(_keys[at]);
                        _places.Add(new Place(Takes.Begun));
                        break;

                    case Takes.Either or Takes.On:
                        var place = new Place(read[at].Takes);
                        _places.Add(place);
                        going.Add((place, read[at].To));
                        break;

                    default:
                        _places.Add(new Place(read[at].Takes));
                        break;
                }
            }

            foreach (var (either, to) in going)
            {
                either.To.AddRange(to.Select(at => written[at]));
            }

            for (var at = _places.Count - 1; at >= 0; at--)
            {
                _places[at].Ends = _places[at].Takes == Takes.End || _places[at].To.Exists(to => _places[to].Ends);
            }
        }

        /// <summary>
        /// Writes what a class takes over the key, any one of <paramref name="keys"/>: the keys read together a character at a
        /// time, those that begin alike going on from one place, so each character of a path is weighed once however many there are.
        /// </summary>
        private void WriteKeys(HashSet<string> keys)
        {
            List<(Dictionary<char, int> Next, bool Ends)> tree = [([], false)];

            foreach (var key in keys)
            {
                var at = 0;

                foreach (var character in key)
                {
                    if (!tree[at].Next.TryGetValue(character, out var next))
                    {
                        next = tree.Count;
                        tree[at].Next[character] = next;
                        tree.Add(([], false));
                    }

                    at = next;
                }

                tree[at] = (tree[at].Next, true);
            }

            var from = _places.Count;
            var past = from + (2 * tree.Count);

            foreach (var (next, ends) in tree)
            {
                var either = new Place(Takes.Either) { To = [_places.Count + 1] };

                if (ends)
                {
                    either.To.Add(past);
                }

                var branch = new Place(Takes.Branch);

                foreach (var (character, to) in next)
                {
                    branch.Branches[character] = from + (2 * to);
                }

                _places.Add(either);
                _places.Add(branch);
            }
        }
    }

    /// <summary>A path walked over a pattern's places, a name at a time and each a character at a time.</summary>
    /// <param name="places">The pattern's places.</param>
    /// <param name="comparison">How characters are compared.</param>
    private sealed class Walk(IReadOnlyList<Place> places, StringComparison comparison)
    {
        /// <summary>For each place and way, the turn the walk last came to it in: it goes on from one once a turn.</summary>
        private readonly int[] _met = new int[places.Count * Ways];

        /// <summary>The places the walk came to, still to be gone on from.</summary>
        private readonly Stack<(int Place, Way Way)> _through = new();

        /// <summary>The places the walk stands at, each to take the path's next character.</summary>
        private List<(int Place, Way Way)> _stands = [];

        /// <summary>Which character of the path the walk stands before, counted.</summary>
        private int _turn = 1;

        /// <summary>Whether a name begins where the walk stands, and whether one ends there.</summary>
        private (bool Begins, bool Ends) _name;

        /// <summary>Whether the pattern's end was reached at a name's end.</summary>
        private bool _reached;

        /// <summary>Whether it was reached above the name read last: that name is what a matched directory holds.</summary>
        public bool ReachedAbove { get; private set; }

        /// <summary>The places the walk stands at, spelled alike whatever order it came to them in.</summary>
        public string Standing
            => string.Join(',', _stands.Select(stand => (stand.Place * Ways) + (int)stand.Way).Order());

        /// <summary>Stands the walk at <paramref name="standing"/>, as <see cref="Standing"/> spelled them.</summary>
        /// <param name="standing">The places.</param>
        public void StandAt(string standing)
            => _stands = [.. standing.Split(',', StringSplitOptions.RemoveEmptyEntries)
                .Select(place => int.Parse(place, CultureInfo.InvariantCulture))
                .Select(place => (place / Ways, (Way)(place % Ways)))];

        /// <summary>Reads the path's next name; whether the pattern is matched by the path so far, or by a directory above it.</summary>
        /// <param name="name">The name.</param>
        /// <param name="first">Whether it is the path's first.</param>
        /// <param name="anchored">Whether the pattern is matched from the root alone; else from each name too.</param>
        public bool Reads(string name, bool first, bool anchored)
        {
            _name = (Begins: true, Ends: name.Length == 0);

            if (first)
            {
                Come(0, Way.AtStart);
            }
            else
            {
                Turn('/');
                ReachedAbove = _reached;

                if (!anchored)
                {
                    Come(0, Way.FromBeneath);
                }
            }

            for (var at = 0; at < name.Length && !_reached; at++)
            {
                _name = (Begins: false, Ends: at == name.Length - 1);
                Turn(name[at]);
            }

            return _reached;
        }

        /// <summary>Each place the walk stands at takes <paramref name="character"/>, where it can.</summary>
        private void Turn(char character)
        {
            _turn++;
            var stood = _stands;
            _stands = [];

            foreach (var (place, way) in stood)
            {
                Take(place, way, character);
            }
        }

        private void Take(int place, Way way, char character)
        {
            Work.Step();

            var taking = places[place];

            switch (taking.Takes)
            {
                case Takes.Names:
                    Come(place, Took(taking, way), taking: true);
                    break;

                case Takes.Separator when character == '/':
                    // A pattern that ends in its separator names what is beneath a directory, which the path is here.
                    _reached |= places[place + 1].Ends;

                    if (way == Way.FromRoot)
                    {
                        Come(place + 1, way);
                    }

                    break;

                case Takes.Run when character != '/':
                    Come(place, Took(taking, way));
                    break;

                case Takes.Branch when taking.Branches.TryGetValue(character, out var to):
                    Come(to, Took(taking, way));
                    break;

                case Takes.One when character != '/':
                case Takes.Letter when character != '/' && GlobPattern.Same(taking.Letter, character, comparison):
                case Takes.Class when character != '/' && taking.Holds(character, comparison):
                    Come(place + 1, Took(taking, way));
                    break;
            }
        }

        /// <summary>The walk comes to a place, and to each it goes on to with nothing taken.</summary>
        /// <param name="place">The place.</param>
        /// <param name="way">How it came there.</param>
        /// <param name="taking">Whether it is a <c>**</c> that took a character and stands where it stood.</param>
        private void Come(int place, Way way, bool taking = false)
        {
            _through.Push((place, way));

            while (_through.TryPop(out var next))
            {
                (place, way) = next;

                var coming = places[place];
                var met = (place * Ways) + (int)way;

                // Whole names alone stand for a '**': it begins where one does, and a walk from beneath the root ends at the
                // separator after it, so the walk from the root finds whatever that one would.
                if (_met[met] == _turn || (coming.Takes == Takes.Names && (way == Way.FromBeneath || !(taking || _name.Begins))))
                {
                    continue;
                }

                _met[met] = _turn;
                Work.Step();

                if (coming.Takes == Takes.End)
                {
                    _reached |= Ended(way) && _name.Ends;
                    continue;
                }

                if (Stands(coming.Takes, way))
                {
                    _stands.Add((place, way));
                }

                foreach (var onto in Onto(places, place, way, _name.Begins))
                {
                    Work.Step();
                    _through.Push(onto);
                }
            }
        }
    }

    /// <summary>Two patterns walked together over the paths there may be, to find one both match (<see cref="Meets"/>).</summary>
    private sealed class Meeting
    {
        private readonly StringComparison _comparison;
        private readonly (GlobPlaces Pattern, bool HoldsBeneath)[] _sides;

        /// <summary>What each class met by a class of the other takes, by the side and the place.</summary>
        private readonly Dictionary<(int Side, int Place), ulong[]> _taken = [];

        public Meeting(GlobPlaces one, GlobPlaces other, StringComparison comparison, bool holdsBeneath, bool otherHoldsBeneath)
        {
            _comparison = comparison;
            _sides = [(one, holdsBeneath), (other, otherHoldsBeneath)];
        }

        /// <summary>Whether some path is matched by both.</summary>
        public bool Found()
        {
            var width = (long)Seeking(1) + 1;
            var met = new HashSet<long>();
            var through = new Stack<(int One, int Other, bool Begins, bool Written)>();

            foreach (var one in Beginnings(0))
            {
                foreach (var other in Beginnings(1))
                {
                    Come(one, other, begins: true, written: true);
                }
            }

            while (through.TryPop(out var at))
            {
                var (one, other, begins, written) = at;

                if (!begins && Matched(0, one) && Matched(1, other))
                {
                    return true;
                }

                foreach (var onto in GoingOn(0, one, begins))
                {
                    Come(onto, other, begins, written);
                }

                foreach (var onto in GoingOn(1, other, begins))
                {
                    Come(one, onto, begins, written);
                }

                if (!begins)
                {
                    foreach (var onto in PastSeparator(0, one, written))
                    {
                        foreach (var otherOnto in PastSeparator(1, other, written))
                        {
                            Come(onto, otherOnto, begins: true, written);
                        }
                    }
                }

                if (PastCharacter(0, one) is { } past && PastCharacter(1, other) is { } otherPast && Alike(one, other))
                {
                    Come(past, otherPast, begins: false, written && PlaceAt(0, one) is { Takes: Takes.Letter } && PlaceAt(1, other) is { Takes: Takes.Letter });
                }
            }

            return false;

            // Whether every character so far was written out in both is part of where the two stand: a path that names no
            // directory goes on beneath itself only where the other names it so, and what follows it there.
            void Come(int one, int other, bool begins, bool written)
            {
                Work.Step();

                if (met.Add((((one * width) + other) * 4) + (begins ? 1 : 0) + (written ? 2 : 0)))
                {
                    through.Push((one, other, begins, written));
                }
            }
        }

        /// <summary>Where a side stands beneath a directory it matched: whatever follows, it is matched.</summary>
        private int Under(int side) => _sides[side].Pattern._places.Count * Ways;

        /// <summary>Where a side that may be matched from any name stands before the one it is.</summary>
        private int Seeking(int side) => Under(side) + 1;

        private IEnumerable<int> Beginnings(int side) => _sides[side].Pattern._anchored ? [0] : [0, Seeking(side)];

        /// <summary>The place a side stands at; null beneath a directory it matched, and before the name it is matched from.</summary>
        private Place? PlaceAt(int side, int stand) => stand < Under(side) ? _sides[side].Pattern._places[stand / Ways] : null;

        private bool Matched(int side, int stand)
            => stand == Under(side) || (PlaceAt(side, stand) is { Takes: Takes.End } && Ended((Way)(stand % Ways)));

        /// <summary>Where a side goes on to with nothing taken.</summary>
        private IEnumerable<int> GoingOn(int side, int stand, bool begins)
        {
            if (stand == Seeking(side))
            {
                return begins ? [(int)Way.FromBeneath] : [];
            }

            var places = _sides[side].Pattern._places;

            // A '**' begins where a name does, and from the root alone, as a path's walk comes to one.
            return stand == Under(side)
                ? []
                : Onto(places, stand / Ways, (Way)(stand % Ways), begins)
                    .Where(onto => places[onto.Place].Takes != Takes.Names || (begins && onto.Way != Way.FromBeneath))
                    .Select(onto => (onto.Place * Ways) + (int)onto.Way);
        }

        /// <summary>Where a side stands past a separator, a name having ended before it.</summary>
        /// <param name="side">The side.</param>
        /// <param name="stand">Where it stands.</param>
        /// <param name="written">Whether every character so far was written out in both.</param>
        private IEnumerable<int> PastSeparator(int side, int stand, bool written)
        {
            if (PlaceAt(side, stand) is not { } place)
            {
                yield return stand;
                yield break;
            }

            switch (place.Takes, (Way)(stand % Ways))
            {
                case (Takes.Names, Way.FromRoot):
                    yield return stand;
                    break;

                case (Takes.End, var way) when Ended(way) && (_sides[side].HoldsBeneath || written):
                    yield return Under(side);
                    break;

                case (Takes.Separator, var way) when Ended(way) && _sides[side].Pattern._places[(stand / Ways) + 1].Ends:
                    yield return Under(side);
                    break;

                case (Takes.Separator, Way.FromRoot):
                    yield return stand + Ways;
                    break;
            }
        }

        /// <summary>Where a side stands past a character of a name it takes; null where it takes none.</summary>
        private int? PastCharacter(int side, int stand)
            => PlaceAt(side, stand) is not { } place ? stand
                : !Stands(place.Takes, (Way)(stand % Ways)) || place.Takes == Takes.Separator ? null
                : ((place.Takes is Takes.Names or Takes.Run ? stand / Ways : (stand / Ways) + 1) * Ways) + (int)Took(place, (Way)(stand % Ways));

        /// <summary>Whether one character is taken by both where they stand, each taking one there.</summary>
        private bool Alike(int one, int other)
        {
            var (mine, theirs) = (PlaceAt(0, one), PlaceAt(1, other));

            return (mine?.Takes, theirs?.Takes) switch
            {
                (Takes.Letter, Takes.Letter) => GlobPattern.Same(mine!.Letter, theirs!.Letter, _comparison),
                (Takes.Letter, Takes.Class) => theirs!.Holds(mine!.Letter, _comparison),
                (Takes.Class, Takes.Letter) => mine!.Holds(theirs!.Letter, _comparison),
                (Takes.Class, Takes.Class) => !(mine!.InAName && theirs!.InAName) && Taken(0, one).Zip(Taken(1, other)).Any(held => (held.First & held.Second) != 0),
                _ => true,
            };
        }

        private ulong[] Taken(int side, int stand)
            => _taken.TryGetValue((side, stand / Ways), out var taken) ? taken : _taken[(side, stand / Ways)] = PlaceAt(side, stand)!.Taken(_comparison);
    }
}
