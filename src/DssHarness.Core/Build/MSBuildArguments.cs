using System.Globalization;
using System.Text;
using DssHarness.Core.Codebase.MSBuild;

namespace DssHarness.Core.Build;

/// <summary>
/// An argument of a property function as MSBuild reads it: the one reading of what a call writes, for which variables
/// choose a build (<see cref="BuildAdapters"/>) and for what keys the codebase graph's listing of a project's item types
/// alike. Read in the text MSBuild's expander reads - a project's XML read, each entity the character it stands for - whose
/// marks are an apostrophe, a double quote and a backtick alone (<see cref="IsMark"/>; the expander's
/// <c>ScanForClosingQuote</c> and <c>ExtractArgument</c>): the expander reads no entity, so an <c>&amp;quot;</c> or an
/// <c>&amp;apos;</c> left in that text - a file's <c>&amp;amp;quot;</c> - is six characters of text, never a mark. Each
/// method of MSBuild's named here is dotnet/msbuild main's: <c>ScanForClosingParenthesis</c>, <c>ScanForClosingQuote</c>,
/// <c>ExtractArgument</c> and <c>ExtractFunctionArguments</c> of <c>src/Build/Evaluation/Expander.cs</c>;
/// <c>TryGetPropertyInfo</c>, <c>ExpandPropertyValues</c> and <c>TryExpandRegistryValue</c> of
/// <c>Expander.PropertyExpander.cs</c>; <c>ConstructFunction</c> of <c>Expander.Function.cs</c>.
/// </summary>
internal static class MSBuildArguments
{
    /// <summary>
    /// The text the first argument of a property function's call whose name ends at <paramref name="at"/> in
    /// <paramref name="text"/> writes - <c>GetEnvironmentVariable('X')</c>'s <c>X</c> - as MSBuild reads it: where it stands
    /// as every argument is taken (<see cref="First"/>), so <c>''FOO''</c> is <c>FOO</c> and <c>'a' 'b'</c> is
    /// <c>a' 'b</c>, an unquoted one text too, never a value - <c>GetEnvironmentVariable(ProgramFiles(x86))</c> names
    /// <c>ProgramFiles(x86)</c>, <c>(a&lt;b)</c> <c>a&lt;b</c>, as <see cref="Each"/> reads them; each <c>%XX</c> the
    /// character it escapes. The expander hands it to its function whole, so a call written in it is text of it, none made.
    /// Null where it has none (<see cref="First"/>), and where it is made of what is read - a property, an item, an item's
    /// metadata - told by where the next of those begins (<see cref="Walks.Read"/>), never copied. Work is a step a character
    /// of the argument kept, the text walked and looked over once for every call it holds.
    /// </summary>
    /// <param name="whole">The whole of <paramref name="text"/> walked (<see cref="Walks.Whole"/>), once for every call read of it.</param>
    /// <param name="text">The text the call is written in, as MSBuild's expander reads it: its file's XML read, each entity the character it stands for.</param>
    /// <param name="at">Where the call's name ends.</param>
    internal static string? Written(Walks whole, string text, int at)
        => First(whole, text, at) is { } argument && whole.Read(argument.Start) >= argument.End
            ? Unescaped(Work.Text(text[argument.Start..argument.End]))
            : null;

    /// <summary>
    /// Where the first argument of a property function's call whose name ends at <paramref name="at"/> stands, as the
    /// expander takes every argument (<see cref="Taken"/>), whatever it is made of; none where the call has none
    /// (<see cref="Placed"/>), or is given an empty one or no value (<see cref="IsNull"/>). Nothing is copied: the blanks and
    /// the marks at its ends alone are looked at.
    /// </summary>
    /// <param name="whole">The whole of <paramref name="text"/> walked.</param>
    /// <param name="text">The text.</param>
    /// <param name="at">Where the call's name ends.</param>
    internal static (int Start, int End)? First(Walks whole, string text, int at)
        => Placed(whole, text, at) is { } placed && Taken(text, placed.Start, placed.End) is { } taken && taken.Start < taken.End ? taken : null;

    /// <summary>
    /// Where the first argument of a call whose name ends at <paramref name="at"/> stands as it is written, the blanks at its
    /// ends left out: from the call's parenthesis to the first comma of its own arguments, or its close, as the one walk of
    /// the whole text finds them (<paramref name="whole"/>, <see cref="Walks"/>: quoted text to the next mark of its kind,
    /// every parenthesis outside a mark counted; a property function's arguments parted as the expander's
    /// <c>ExtractFunctionArguments</c> parts them, any other call's at its own depth, so one nested in another's in a task's
    /// code has its own, <see cref="Walks.First"/>). None where no parenthesis follows the name, or it is never closed. The one
    /// finder of a call's first argument: a property function's (<see cref="First"/>) and a task's code's
    /// (<see cref="MadeVariables.Coded"/>) are read where it finds them, each in its own language.
    /// </summary>
    /// <param name="whole">The whole of <paramref name="text"/> walked.</param>
    /// <param name="text">The text.</param>
    /// <param name="at">Where the call's name ends.</param>
    internal static (int Start, int End)? Placed(Walks whole, string text, int at)
    {
        ArgumentNullException.ThrowIfNull(whole);
        ArgumentNullException.ThrowIfNull(text);

        return Opens(text, at) is >= 0 and var open && whole.Close(open + 1) is >= 0 and var close
            ? Trimmed(text, open + 1, whole.First(open + 1) is >= 0 and var comma ? comma : close)
            : null;
    }

    /// <summary>
    /// Whether an argument of a property function, trimmed and not yet out of its marks, is the bare word <c>null</c> in any
    /// case, which MSBuild's expander passes to the function as no value at all - <c>'null'</c> is the text <c>null</c> (its
    /// <c>ExtractArgument</c> asks before it takes an argument out of its marks). The one reading of it.
    /// </summary>
    /// <param name="trimmed">The argument, trimmed.</param>
    internal static bool IsNull(ReadOnlySpan<char> trimmed) => trimmed.Equals("null", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The arguments of a call whose parenthesis opens before <paramref name="from"/> in <paramref name="text"/> - at least
    /// one - each trimmed, then out of every mark of one kind at each end where a mark of that kind stands at each, as
    /// MSBuild's expander takes an argument out of its marks (its <c>ExtractArgument</c>: <c>Trim</c> of that mark, so
    /// <c>''a.props''</c> is <c>a.props</c>, and the blanks inside the marks stay), as written - each <c>%XX</c> left for the
    /// value it makes, which reads it as the character it escapes (<see cref="Unescaped"/>) - with where the call ends; none
    /// where it is never closed. Of a property function - a member a type's <c>::</c> calls, and what a <c>$(</c> holds - as
    /// MSBuild's expander reads it, by one walk of the text (<see cref="Walks"/>): a mark (<see cref="IsMark"/>) opens text
    /// at any depth that runs to the next mark of its kind, a parenthesis and a comma in it text, and a parenthesis outside
    /// one is counted, so <c>[System.IO.File]::Exists('a(b.props')</c> closes and a call quoted inside a quoted argument reads
    /// as the expander pairs its marks (its <c>ScanForClosingParenthesis</c> and <c>ScanForClosingQuote</c>); a comma outside
    /// quoted text parts two arguments at any depth of a parenthesis but where a <c>$(</c> the argument holds keeps it, as
    /// the expander parts them (its <c>ExtractFunctionArguments</c>, which skips a <c>$(...)</c> whole and counts no other
    /// parenthesis: <c>Combine(a(b, c))</c> is given <c>a(b</c> and <c>c)</c>); and the bare word <c>null</c> in any case is
    /// no value at all, a null here, as the expander passes it (<see cref="IsNull"/>) - <c>'null'</c> is the text. The one
    /// reading of every argument of a property function's call (<see cref="Taken"/>), beside the first's alone as text
    /// (<see cref="Written"/>) and a condition's own call's (<see cref="ConditionCut.Call"/>). Each taken as it is first read
    /// (<see cref="Parted"/>). A step a character of the call.
    /// </summary>
    /// <param name="text">The text the call is written in, as MSBuild's expander reads it: its file's XML read, each entity the character it stands for.</param>
    /// <param name="from">Just past the call's opening parenthesis.</param>
    internal static (IReadOnlyList<string?>? Arguments, int End) Each(string text, int from)
    {
        ArgumentNullException.ThrowIfNull(text);

        // One walk from the call's parenthesis, to where it closes: the commas that part its arguments are its own.
        var walks = new Walks(text, from);

        while (walks.Close(from) < 0 && walks.Step())
        {
        }

        return walks.Close(from) is var close and >= 0 ? (new Parted(text, from, close, walks.Parts(from)), close + 1) : (null, text.Length);
    }

    /// <summary>
    /// The arguments between <paramref name="from"/> and <paramref name="close"/> of <paramref name="text"/>, parted at
    /// <paramref name="parts"/>, as MSBuild's expander takes each (its <c>ExtractArgument</c>): trimmed; the bare word
    /// <c>null</c> a null (<see cref="IsNull"/>); else out of every mark of one kind at each end where one of that kind
    /// stands at each - <c>Trim</c> of that mark alone. Each taken as it is first read, and never again: an argument no one
    /// reads is never copied, so the calls nested in each other's arguments cost what is read of them - a step a character
    /// of each argument read.
    /// </summary>
    private sealed class Parted(string text, int from, int close, IReadOnlyList<int> parts) : IReadOnlyList<string?>
    {
        /// <summary>Each argument taken so far, by its place.</summary>
        private readonly string?[] _taken = new string?[parts.Count + 1];

        /// <summary>Whether each argument was taken.</summary>
        private readonly bool[] _read = new bool[parts.Count + 1];

        /// <inheritdoc/>
        public int Count => _taken.Length;

        /// <inheritdoc/>
        public string? this[int index]
        {
            get
            {
                if (!_read[index])
                {
                    var start = index == 0 ? from : parts[index - 1] + 1;
                    var end = index < parts.Count ? parts[index] : close;
                    _taken[index] = Taken(text, start, end) is { } taken ? Work.Text(text[taken.Start..taken.End]) : null;
                    _read[index] = true;
                }

                return _taken[index];
            }
        }

        /// <inheritdoc/>
        public IEnumerator<string?> GetEnumerator()
        {
            for (var index = 0; index < Count; index++)
            {
                yield return this[index];
            }
        }

        /// <inheritdoc/>
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    /// <summary>
    /// Where what an argument of a property function's call, from <paramref name="start"/> to <paramref name="end"/> of
    /// <paramref name="text"/>, writes stands, as the expander's <c>ExtractArgument</c> takes it: trimmed; the bare word
    /// <c>null</c> no value at all, none here (<see cref="IsNull"/>); else out of every mark of one kind at each end where one
    /// of that kind stands at each (<see cref="Unmarked"/>). The one taking of an argument: every one (<see cref="Each"/>) and
    /// the first alone (<see cref="First"/>) are taken by it.
    /// </summary>
    private static (int Start, int End)? Taken(string text, int start, int end)
    {
        (start, end) = Trimmed(text, start, end);
        return IsNull(text.AsSpan(start, end - start)) ? null : Unmarked(text, start, end);
    }

    /// <summary>
    /// Where what stands between <paramref name="start"/> and <paramref name="end"/> of <paramref name="text"/>, trimmed,
    /// stands out of every mark of one kind at each end where one of that kind stands at each, as the expander's
    /// <c>ExtractArgument</c> takes an argument: its <c>Trim</c> of that mark alone. A step a mark.
    /// </summary>
    private static (int Start, int End) Unmarked(string text, int start, int end)
    {
        if (start == end || !IsMark(text[start]) || text[end - 1] != text[start])
        {
            return (start, end);
        }

        var mark = text[start];

        while (start < end && text[start] == mark)
        {
            Work.Step();
            start++;
        }

        while (end > start && text[end - 1] == mark)
        {
            Work.Step();
            end--;
        }

        return (start, end);
    }

    /// <summary>
    /// A condition as MSBuild's condition scanner cuts it (its <c>Scanner</c>'s <c>Advance</c>), the one cut of one: each part
    /// in order, the blanks between them passed over - a string an apostrophe quotes, to the next apostrophe, an item list in
    /// it read whole so its own apostrophes end none (its <c>ParseQuotedString</c> and <c>ParseInternalItemList</c>;
    /// <see cref="QuotedEnd"/>), a <c>$(</c> in it no part of its own, the string's text the expander's alone; one a double
    /// quote or a backtick quotes, which that scanner refuses, read to the next of its kind (<see cref="MarkEnd"/>); a
    /// property and an item's metadata (<c>$(</c>, <c>%(</c>) to the parenthesis that closes it, every parenthesis in it
    /// counted and no mark read (its <c>ScanForPropertyExpressionEnd</c>); an item list (<c>@(</c>) to its close, as in a
    /// string (<see cref="ItemListEnd"/>); a word - a letter or <c>_</c>, then letters, digits and <c>_</c> - a function's
    /// name where a parenthesis follows it past blanks (its <c>ParseSimpleStringOrFunction</c>); each parenthesis and
    /// comma; and every other character a part alone. Each string, property, metadata and item list is a text the expander
    /// reads on its own (<see cref="Texts"/>; the scanner's <c>StringExpressionNode</c> expands each apart), so a <c>$(</c>
    /// a string leaves never closed is malformed in that text alone and every later part is read afresh. One never closed
    /// runs to the condition's end. The one cut of a condition: its own calls (<see cref="Call"/>,
    /// <see cref="CSharpFunctions.OwnCalls(string)"/>) and every reader of what its texts read, call and look at
    /// (<see cref="CSharpFunctions.Read"/> - what chooses a .NET build read by it, <see cref="BuildAdapters"/> -,
    /// <see cref="CSharpFunctions.Named"/> - what the tree can change, a property's own condition as one it stands under,
    /// the property pass's renaming and the graph's uses of a property read by it, the codebase graph's reading of an MSBuild file -,
    /// <see cref="CSharpProbes.Calls"/>, the property pass's copy) read it. A step a character: linear in the condition.
    /// </summary>
    internal sealed class ConditionCut
    {
        /// <summary>The condition.</summary>
        private readonly string _text;

        /// <summary>Its parts, in order.</summary>
        private readonly List<ConditionPart> _parts = [];

        /// <summary>The parts of <paramref name="condition"/>, as MSBuild's condition scanner cuts it.</summary>
        /// <param name="condition">The condition, as MSBuild reads it: its file's XML read, each entity the character it stands for.</param>
        public ConditionCut(string condition)
        {
            ArgumentNullException.ThrowIfNull(condition);

            _text = condition;

            for (var at = 0; at < condition.Length;)
            {
                Work.Step();

                var character = condition[at];

                if (char.IsWhiteSpace(character))
                {
                    at++;
                }
                else if (IsMark(character))
                {
                    // A string: to the apostrophe that closes it, past an item list whole, or to the next of its other kind.
                    var close = character == '\'' ? QuotedEnd(condition, at + 1) : MarkEnd(condition, at + 1, character);
                    at = Add(ConditionPartKind.Quoted, at + 1, close, close + 1);
                }
                else if (character is '$' or '%' or '@' && at + 1 < condition.Length && condition[at + 1] == '(')
                {
                    var close = character == '@' ? ItemListEnd(condition, at + 2) : PropertyEnd(condition, at + 1);
                    var kind = character switch { '$' => ConditionPartKind.Property, '%' => ConditionPartKind.Metadata, _ => ConditionPartKind.Items };
                    at = Add(kind, at, close < 0 ? -1 : close + 1, close + 1);
                }
                else if (char.IsLetter(character) || character == '_')
                {
                    var end = at + 1;

                    while (end < condition.Length && (char.IsLetterOrDigit(condition[end]) || condition[end] == '_'))
                    {
                        Work.Step();
                        end++;
                    }

                    var next = Blank(condition, end);
                    _parts.Add(new(next < condition.Length && condition[next] == '(' ? ConditionPartKind.Function : ConditionPartKind.Other, at, end));
                    at = end;
                }
                else
                {
                    _parts.Add(new(character switch { '(' => ConditionPartKind.Open, ')' => ConditionPartKind.Close, ',' => ConditionPartKind.Comma, _ => ConditionPartKind.Other }, at, at + 1));
                    at++;
                }
            }
        }

        /// <summary>The condition's text.</summary>
        public string Text => _text;

        /// <summary>Its parts, in order.</summary>
        public IReadOnlyList<ConditionPart> Parts => _parts;

        /// <summary>
        /// Where each text the condition hands MSBuild's expander begins and ends, in order: each string's, between its marks,
        /// and each property, metadata and item list whole - each a text of its own (its <c>StringExpressionNode</c>).
        /// </summary>
        public IEnumerable<(int Start, int End)> Texts
            => _parts.Where(part => part.Kind is ConditionPartKind.Quoted or ConditionPartKind.Property or ConditionPartKind.Metadata or ConditionPartKind.Items)
                .Select(part => (part.Start, part.End));

        /// <summary>
        /// The arguments of the call whose name is the part at <paramref name="function"/> - at least one, each trimmed and out
        /// of every mark of one kind at each end (<see cref="Unmarked"/>) - with just past its close and the place of the part
        /// after it; none where it is never closed, the condition's end and its parts'. As MSBuild's condition scanner reads
        /// them, by its parts: a comma parts two of them in the call's own parenthesis alone, a parenthesis in a string or a
        /// property counting nothing; and none is a null, for that scanner reads the bare word <c>null</c> as its text. A step
        /// a part.
        /// </summary>
        /// <param name="function">The place of the call's name among the parts.</param>
        public (IReadOnlyList<string>? Arguments, int End, int Next) Call(int function)
        {
            var arguments = new List<string>();
            var depth = 0;
            var start = 0;

            for (var at = function + 1; at < _parts.Count; at++)
            {
                Work.Step();

                var part = _parts[at];

                if (part.Kind == ConditionPartKind.Open && depth++ == 0)
                {
                    start = part.End;
                }
                else if (part.Kind == ConditionPartKind.Close && depth > 0 && --depth == 0)
                {
                    arguments.Add(Own(start, part.Start));
                    return (arguments, part.End, at + 1);
                }
                else if (part.Kind == ConditionPartKind.Comma && depth == 1)
                {
                    arguments.Add(Own(start, part.Start));
                    start = part.End;
                }
            }

            return (null, _text.Length, _parts.Count);

            string Own(int from, int to)
            {
                var trimmed = Trimmed(_text, from, to);
                var own = Unmarked(_text, trimmed.Start, trimmed.End);
                return _text[own.Start..own.End];
            }
        }

        /// <summary>
        /// Adds a part of <paramref name="kind"/> from <paramref name="start"/> to <paramref name="end"/>, the condition's end
        /// where that is none (-1): one never closed is the last, for the scan ends with it. Where the scan goes on:
        /// <paramref name="next"/>, or the condition's end.
        /// </summary>
        private int Add(ConditionPartKind kind, int start, int end, int next)
        {
            _parts.Add(new(kind, start, end >= 0 ? end : _text.Length));
            return end >= 0 ? next : _text.Length;
        }
    }

    /// <summary>
    /// Where MSBuild's condition scanner ends a property or an item's metadata whose parenthesis stands at
    /// <paramref name="open"/> (its <c>ScanForPropertyExpressionEnd</c>): the parenthesis that brings the count of those
    /// it met to none, every one counted and no mark read; -1 where none does. A step a character.
    /// </summary>
    private static int PropertyEnd(string text, int open)
    {
        var depth = 0;

        for (var at = open; at < text.Length; at++)
        {
            Work.Step();

            if (text[at] == '(')
            {
                depth++;
            }
            else if (text[at] == ')' && --depth == 0)
            {
                return at;
            }
        }

        return -1;
    }

    /// <summary>
    /// Where MSBuild's condition scanner ends an item list whose text begins at <paramref name="from"/>, just past its
    /// <c>@(</c> (its <c>ParseInternalItemList</c>): the parenthesis that closes it outside what its apostrophes quote, those
    /// it opens counted there; -1 where none does. A step a character.
    /// </summary>
    private static int ItemListEnd(string text, int from)
    {
        var depth = 0;
        var quoted = false;

        for (var at = from; at < text.Length; at++)
        {
            Work.Step();

            if (text[at] == '\'')
            {
                quoted = !quoted;
            }
            else if (!quoted && text[at] == '(')
            {
                depth++;
            }
            else if (!quoted && text[at] == ')' && depth-- == 0)
            {
                return at;
            }
        }

        return -1;
    }

    /// <summary>
    /// Where MSBuild's expander finds the closing parenthesis of each parenthesis a text opens - every one at once, in one
    /// walk of the text - and which commas part the arguments of each, as the expander reads them. From each parenthesis
    /// (and the place a walk is begun at, <see cref="Walks(string, int)"/>) the expander's own scan runs (its
    /// <c>ScanForClosingParenthesis</c>, which <c>ConstructFunction</c> runs, and <c>TryGetPropertyInfo</c>'s own scan of a
    /// property's text, which reads it alike): a mark
    /// (<see cref="IsMark"/>) opens text that runs to the next mark of its kind (<c>ScanForClosingQuote</c>), and outside
    /// it each parenthesis is counted, the walk ending at the <c>)</c> that brings its count to none; none where the text
    /// ends first. Every walk that stands outside a mark reads each character alike, and a mark swaps which walks stand
    /// outside one with those inside that kind: so the walks are kept in four companies - outside a mark, inside each of the
    /// three - that a mark swaps, never merging, each a stack of its walks, the newest on top, whose counts differ by one
    /// count of the company's own; a parenthesis moves that count of the company outside a mark alone, and a <c>)</c> ends
    /// at most its top walk. A comma outside a mark parts the arguments of the oldest walk of that company begun after its
    /// newest <c>$(</c>, as the expander parts a call's arguments (its <c>ExtractFunctionArguments</c>: a <c>$(...)</c> the
    /// arguments hold skipped whole, no other parenthesis counted) - of the oldest of all where it holds no <c>$(</c>. And the
    /// first comma of a call's own arguments (<see cref="First"/>) is the first that parts them so where a <c>$(</c> stands
    /// below the call - a property function's, as the expander parts them - else the first at the call's own depth, the top
    /// of its company - a call no <c>$(</c> makes, a task's code, whose language parts each call's own: so
    /// <c>WriteAllText(Path, GetEnvironmentVariable("X", y))</c>'s inner call is given <c>"X"</c>, never the outer's
    /// arguments. A step a character, a step a walk begun or ended: linear in the text, however deep its parentheses and its
    /// marks nest.
    /// </summary>
    internal sealed class Walks
    {
        /// <summary>The text walked.</summary>
        private readonly string _text;

        /// <summary>Each walk by where it begins: just past its parenthesis, or where it was begun.</summary>
        private readonly Dictionary<int, Walk> _walks = [];

        /// <summary>
        /// The company of walks each state stands in: outside a mark (0), inside an apostrophe, a double quote or a backtick
        /// (1, 2, 3) - which a mark swaps for the company outside one.
        /// </summary>
        private readonly int[] _in = [0, 1, 2, 3];

        /// <summary>The parentheses each company counted while it stood outside a mark - the parentheses it opened, less those it closed.</summary>
        private readonly int[] _opened = new int[4];

        /// <summary>The walks of each company that are open, the newest on top.</summary>
        private readonly List<Walk>[] _companies = [[], [], [], []];

        /// <summary>Where in its company's stack each <c>$(</c> walk of the company stands, the newest last.</summary>
        private readonly List<int>[] _properties = [[], [], [], []];

        /// <summary>Where the first <c>$(</c>, <c>@(</c> or <c>%(</c> at or after each place of the text begins (<see cref="Read"/>); none until first asked.</summary>
        private int[]? _reads;

        /// <summary>The text walked from <paramref name="from"/>; a walk begun there - just past a parenthesis a caller read - where one is given.</summary>
        /// <param name="text">The text, as MSBuild's expander reads it: its file's XML read, each entity the character it stands for.</param>
        /// <param name="from">Where the walk begins, and its own walk where one is given: -1 for the whole text, no walk but those its parentheses begin.</param>
        public Walks(string text, int from = -1)
        {
            ArgumentNullException.ThrowIfNull(text);

            _text = text;
            At = Math.Max(from, 0);

            if (from >= 0)
            {
                Begin(from, property: false);
            }
        }

        /// <summary>The next character to walk.</summary>
        public int At { get; private set; }

        /// <summary>The whole of <paramref name="text"/> walked, every walk its parentheses begin with where it ends and what parts it.</summary>
        /// <param name="text">The text, as MSBuild's expander reads it.</param>
        public static Walks Whole(string text)
        {
            var walks = new Walks(text);

            while (walks.Step())
            {
            }

            return walks;
        }

        /// <summary>
        /// Walks the next character, if any is left: a mark swaps the company outside a mark with the one inside its kind; a
        /// <c>(</c> counts for the company outside a mark and begins a walk just past it in that company, a <c>$(</c>'s a
        /// property's; a <c>)</c> counts back and ends that company's top walk where its count comes to none; a comma parts
        /// the arguments of that company's oldest walk begun after its newest <c>$(</c>. Whether a character was walked.
        /// </summary>
        public bool Step()
        {
            if (At >= _text.Length)
            {
                return false;
            }

            Work.Step();

            var at = At++;
            var outside = _in[0];

            switch (_text[at])
            {
                case '\'':
                    (_in[0], _in[1]) = (_in[1], _in[0]);
                    break;

                case '"':
                    (_in[0], _in[2]) = (_in[2], _in[0]);
                    break;

                case '`':
                    (_in[0], _in[3]) = (_in[3], _in[0]);
                    break;

                case '(':
                    _opened[outside]++;
                    Begin(at + 1, property: at > 0 && _text[at - 1] == '$');
                    break;

                case ')':
                    var company = _companies[outside];

                    if (--_opened[outside] is var opened && company.Count > 0 && company[^1] is var top && top.Base + opened == 0)
                    {
                        top.Close = at;
                        company.RemoveAt(company.Count - 1);

                        if (top.Property)
                        {
                            _properties[outside].RemoveAt(_properties[outside].Count - 1);
                        }
                    }

                    break;

                case ',':
                    var walks = _companies[outside];
                    var properties = _properties[outside];
                    var place = properties.Count > 0 ? properties[^1] + 1 : 0;

                    if (place < walks.Count)
                    {
                        (walks[place].Parts ??= []).Add(at);
                    }

                    // The first comma of a call's own arguments: the top walk's, at its own depth; and, where a $( stands
                    // below it, the walk whose arguments it parts as the expander parts a property function's.
                    if (walks.Count > 0 && walks[^1].First < 0)
                    {
                        walks[^1].First = at;
                    }

                    if (properties.Count > 0 && place < walks.Count && walks[place].First < 0)
                    {
                        walks[place].First = at;
                    }

                    break;
            }

            return true;
        }

        /// <summary>Where the walk begun at <paramref name="start"/> ended - its <c>)</c>; -1 where it is open, or none begins there.</summary>
        /// <param name="start">Where the walk begins.</param>
        public int Close(int start) => _walks.TryGetValue(start, out var walk) ? walk.Close : -1;

        /// <summary>The commas walked so far that part the arguments of the walk begun at <paramref name="start"/>, in order.</summary>
        /// <param name="start">Where the walk begins.</param>
        public IReadOnlyList<int> Parts(int start) => _walks.TryGetValue(start, out var walk) && walk.Parts is { } parts ? parts : [];

        /// <summary>
        /// The first comma of the arguments of the call whose walk begins at <paramref name="start"/>, its own (see
        /// <see cref="Walks"/>): of a property function's call, the first that parts them as the expander parts them; of any
        /// other, the first at its own depth. -1 where none was walked while it was open, or no walk begins there.
        /// </summary>
        /// <param name="start">Where the walk begins.</param>
        public int First(int start) => _walks.TryGetValue(start, out var walk) ? walk.First : -1;

        /// <summary>
        /// Where the first <c>$(</c>, <c>@(</c> or <c>%(</c> at or after <paramref name="from"/> begins - a property, an item
        /// list or an item's metadata, what the expander reads in a text; the text's length where none does. Of one look over
        /// the whole text from its end, made when first asked: a step a character, once a text.
        /// </summary>
        /// <param name="from">Where to look from.</param>
        public int Read(int from)
        {
            if (_reads is null)
            {
                _reads = new int[_text.Length + 1];
                _reads[_text.Length] = _text.Length;

                for (var at = _text.Length - 1; at >= 0; at--)
                {
                    Work.Step();
                    _reads[at] = _text[at] is '$' or '@' or '%' && at + 1 < _text.Length && _text[at + 1] == '(' ? at : _reads[at + 1];
                }
            }

            return _reads[Math.Clamp(from, 0, _text.Length)];
        }

        /// <summary>Whether a walk begins at <paramref name="start"/> just past a <c>$(</c>: a property's.</summary>
        /// <param name="start">Where the walk begins.</param>
        public bool IsProperty(int start) => _walks.TryGetValue(start, out var walk) && walk.Property;

        /// <summary>
        /// Where the walk that stands just above the open walk begun at <paramref name="start"/> in its company begins - the
        /// oldest open walk begun after it that reads the text alike: the parenthesis its own text opens that holds
        /// <see cref="At"/>, where <see cref="At"/> stands outside the marks it holds; -1 where none is open.
        /// </summary>
        /// <param name="start">Where the open walk begins.</param>
        public int Above(int start)
            => _walks.TryGetValue(start, out var walk) && walk.Close < 0 && walk.Place + 1 < _companies[walk.Company].Count && _companies[walk.Company][walk.Place] == walk
                ? _companies[walk.Company][walk.Place + 1].Start
                : -1;

        /// <summary>Begins a walk at <paramref name="start"/> in the company outside a mark, its count one.</summary>
        private void Begin(int start, bool property)
        {
            var outside = _in[0];
            var company = _companies[outside];
            var walk = new Walk(start, outside, company.Count, 1 - _opened[outside], property);

            company.Add(walk);
            _walks[start] = walk;

            if (property)
            {
                _properties[outside].Add(walk.Place);
            }
        }

        /// <summary>A walk: where it begins, its company, its place in that company's stack and its count less the company's.</summary>
        /// <param name="start">Where it begins.</param>
        /// <param name="company">Its company.</param>
        /// <param name="place">Its place in the company's stack while it is open.</param>
        /// <param name="count">Its count, less what its company counted: its count is this and the company's together.</param>
        /// <param name="property">Whether a <c>$(</c> begins it.</param>
        private sealed class Walk(int start, int company, int place, int count, bool property)
        {
            /// <summary>Where it begins.</summary>
            public int Start { get; } = start;

            /// <summary>Its company.</summary>
            public int Company { get; } = company;

            /// <summary>Its place in the company's stack while it is open.</summary>
            public int Place { get; } = place;

            /// <summary>Its count, less what its company counted.</summary>
            public int Base { get; } = count;

            /// <summary>Whether a <c>$(</c> begins it.</summary>
            public bool Property { get; } = property;

            /// <summary>Where it ended; -1 while it is open.</summary>
            public int Close { get; set; } = -1;

            /// <summary>The commas that part its arguments, in order; none where none does.</summary>
            public List<int>? Parts { get; set; }

            /// <summary>The first comma of its own arguments (<see cref="Walks.First"/>); -1 where none was walked while it was open.</summary>
            public int First { get; set; } = -1;
        }
    }

    /// <summary>
    /// Each <c>$(</c> of a text that MSBuild's property expander reads as a property, stepped through in order, the text
    /// walked whole first (<see cref="Walks"/>): a <c>$(</c> of the text's own is one where its walk closes, each after it
    /// up to that close inside it, the next after that close of the text's own again, and none after one never closed - the
    /// rest is text (its <c>ExpandPropertyValues</c>); a <c>$(</c> inside a property is one only where it stands in an
    /// argument of a call the property makes and its walk closes before that argument ends - at the next comma that parts
    /// the call's arguments, or its close - and no <c>$(</c> of that argument before it was left text, as the expander
    /// reads each argument apart as a text of its own (its <c>ExtractFunctionArguments</c> and
    /// <c>ExpandFunctionArgumentProperties</c>). The text of an index its own text writes is an argument of one such call:
    /// from its <c>[</c> to the next <c>]</c>, whatever stands between (its <c>ExtractPropertyFunction</c>, which cuts an
    /// index at the first <c>]</c>, and <c>ConstructIndexerFunction</c>; dotnet/msbuild main's Expander.Function.cs) - so a
    /// registry's value and a member's answer are read there, and a static call never is: its type's own <c>]</c> ends the
    /// index, which the expander refuses. So one quoted in an argument whose walk runs past it, or one in a
    /// property's own text outside every argument and index (a registry's place, read raw by <c>TryExpandRegistryValue</c>),
    /// is text.
    /// The properties open at a place are nested, the innermost on top (<see cref="Top"/>). Where
    /// <see cref="Properties(string, bool)"/> is told to, the first <c>$(</c> of the text's own that is never closed is read
    /// as a property that runs to the text's end - what it may call never read as less than it is; else every property open
    /// closes. A step a character and a step an argument's comma: linear in the text.
    /// </summary>
    internal sealed class Properties
    {
        /// <summary>The text.</summary>
        private readonly string _text;

        /// <summary>The text walked whole: where each walk closes and what parts it.</summary>
        private readonly Walks _whole;

        /// <summary>The text walked to the place stepped to.</summary>
        private readonly Walks _walks;

        /// <summary>Whether the first <c>$(</c> of the text's own that is never closed is read as a property to the text's end.</summary>
        private readonly bool _toTheEnd;

        /// <summary>The properties open, the innermost on top: where each one's walk begins.</summary>
        private readonly Stack<int> _open = new();

        /// <summary>By the walk of an argument list, where the argument a <c>$(</c> left text ends: every <c>$(</c> before it is text too.</summary>
        private readonly Dictionary<int, int> _textTo = [];

        /// <summary>By the walk of an argument list, how many of the commas that part it lie behind the place stepped to.</summary>
        private readonly Dictionary<int, int> _behind = [];

        /// <summary>By the walk of a property, where the <c>]</c> that ends the index its own text wrote last stands.</summary>
        private readonly Dictionary<int, int> _index = [];

        /// <summary>The <c>]</c> found last (<see cref="Bracket"/>), the text's length where none is left; none before the first asked.</summary>
        private int _bracket = -1;

        /// <summary>Whether a <c>$(</c> of the text's own was never closed: each after it is text.</summary>
        private bool _left;

        /// <summary>Each <c>$(</c> of <paramref name="text"/> MSBuild's expander reads as a property, from its start.</summary>
        /// <param name="text">The text, as MSBuild's expander reads it: its file's XML read, each entity the character it stands for.</param>
        /// <param name="toTheEnd">Whether the first <c>$(</c> of the text's own that is never closed is read as a property to the text's end.</param>
        public Properties(string text, bool toTheEnd)
        {
            _text = text;
            _whole = Walks.Whole(text);
            _walks = new Walks(text);
            _toTheEnd = toTheEnd;
        }

        /// <summary>Where the walk of the innermost property open before the place stepped to begins - just past its <c>$(</c>; -1 where none is open.</summary>
        public int Top => _open.Count > 0 ? _open.Peek() : -1;

        /// <summary>How many properties are open before the place stepped to.</summary>
        public int Depth => _open.Count;

        /// <summary>
        /// Whether the place stepped to stands where the innermost property open calls a member: in its own text outside
        /// every parenthesis and every index that text opens - never in an argument's text, an index's too, quoted or not,
        /// which the expander passes to its function as text (its <c>ExtractFunctionArguments</c>), reading but the properties
        /// it holds; nor in a registry's place (<see cref="CSharpFunctions.IsPlace"/>), read raw.
        /// </summary>
        public bool Calling => _open.Count > 0 && _walks.Above(_open.Peek()) < 0 && !Indexed && !CSharpFunctions.IsPlace(_text, _open.Peek());

        /// <summary>Whether the place stepped to stands in the text of an index the innermost property open writes in its own text.</summary>
        private bool Indexed => _open.Count > 0 && _index.TryGetValue(_open.Peek(), out var end) && _walks.At < end;

        /// <summary>Where the walk begun at <paramref name="start"/> closes: its <c>)</c>; -1 where it never does.</summary>
        /// <param name="start">Where the walk begins: just past its parenthesis.</param>
        public int Close(int start) => _whole.Close(start);

        /// <summary>The commas that part the arguments of the walk begun at <paramref name="start"/>, in order (<see cref="Walks"/>).</summary>
        /// <param name="start">Where the walk begins: just past its parenthesis.</param>
        public IReadOnlyList<int> Parts(int start) => _whole.Parts(start);

        /// <summary>The text the first argument of a property function's call whose name ends at <paramref name="at"/> writes, of the text walked whole once (<see cref="MSBuildArguments.Written"/>).</summary>
        /// <param name="at">Where the call's name ends.</param>
        public string? Written(int at) => MSBuildArguments.Written(_whole, _text, at);

        /// <summary>Where the first argument of a property function's call whose name ends at <paramref name="at"/> stands, of the text walked whole once (<see cref="MSBuildArguments.First"/>).</summary>
        /// <param name="at">Where the call's name ends.</param>
        public (int Start, int End)? First(int at) => MSBuildArguments.First(_whole, _text, at);

        /// <summary>Where the first argument of a call whose name ends at <paramref name="at"/> stands as it is written, of the text walked whole once (<see cref="MSBuildArguments.Placed"/>).</summary>
        /// <param name="at">Where the call's name ends.</param>
        public (int Start, int End)? Placed(int at) => MSBuildArguments.Placed(_whole, _text, at);

        /// <summary>A call whose name stands from <paramref name="start"/> to <paramref name="at"/>, as it is written: to the close of its arguments; its name alone where it is given none, or they never close.</summary>
        /// <param name="start">Where the call's name begins.</param>
        /// <param name="at">Where it ends.</param>
        public string Call(int start, int at)
            => Opens(_text, at) is >= 0 and var open && _whole.Close(open + 1) is >= 0 and var close ? _text[start..(close + 1)] : _text[start..at];

        /// <summary>Whether what is named up to <paramref name="at"/> is called there: a parenthesis opens after it, closed or not.</summary>
        /// <param name="at">Where the name ends.</param>
        public bool IsCalled(int at) => Opens(_text, at) >= 0;

        /// <summary>
        /// The arguments of the call whose parenthesis's walk begins at <paramref name="start"/>, as <see cref="Each"/> reads
        /// a property function's (<see cref="Taken"/>), each taken as it is first read (<see cref="Parted"/>), with just past
        /// where it closes; none where it never closes, the text's end. Of the text walked whole once: a step a character of
        /// each argument read, however many calls are read and however deep they nest.
        /// </summary>
        /// <param name="start">Where the walk begins: just past its parenthesis.</param>
        public (IReadOnlyList<string?>? Arguments, int End) Arguments(int start)
            => _whole.Close(start) is var close and >= 0 ? (new Parted(_text, start, close, _whole.Parts(start)), close + 1) : (null, _text.Length);

        /// <summary>Steps to <paramref name="at"/>: every character before it read, each property it opens or closes told.</summary>
        /// <param name="at">The place to step to.</param>
        public void To(int at)
        {
            while (_walks.At < at && _walks.At < _text.Length)
            {
                var step = _walks.At;

                if (_text[step] == ')' && _open.Count > 0 && _whole.Close(_open.Peek()) == step)
                {
                    _open.Pop();
                }
                else if (_text[step] == '(' && step > 0 && _text[step - 1] == '$')
                {
                    Opened(step + 1);
                }
                else if (_text[step] == '[' && Calling && Bracket(step + 1) is var end && end < _text.Length)
                {
                    _index[_open.Peek()] = end;
                }

                _walks.Step();
            }
        }

        /// <summary>
        /// Where the first <c>]</c> at or after <paramref name="from"/> stands, the text's length where none does: asked of
        /// later places alone, so each character is looked at once, however many indexes the text writes.
        /// </summary>
        /// <param name="from">Where to look from: never before a place asked of before.</param>
        private int Bracket(int from)
        {
            if (_bracket < from)
            {
                for (_bracket = from; _bracket < _text.Length && _text[_bracket] != ']'; _bracket++)
                {
                    Work.Step();
                }
            }

            return _bracket;
        }

        /// <summary>Whether the <c>$(</c> whose walk begins at <paramref name="start"/> is a property, read before its parenthesis is walked; one that is is opened.</summary>
        private void Opened(int start)
        {
            var close = _whole.Close(start);

            if (_open.Count == 0)
            {
                if (_left)
                {
                    return;
                }

                _left = close < 0;

                if (close >= 0 || _toTheEnd)
                {
                    _open.Push(start);
                }

                return;
            }

            // The argument it stands in: of the argument list just above the property it is read in, which holds it; else of
            // an index the property's own text writes; else that own text, outside every argument, where every $( is text -
            // a registry's place whole, which the expander reads raw before it asks for a function (its
            // TryExpandRegistryValue).
            var property = _open.Peek();
            var list = _walks.Above(property);

            if (_whole.IsProperty(list) || CSharpFunctions.IsPlace(_text, property))
            {
                return;
            }

            if (list < 0)
            {
                // One never closed before its index ends stops the evaluation: nothing after it is read.
                if (Indexed && close >= 0 && close < _index[property])
                {
                    _open.Push(start);
                }

                return;
            }

            var end = Next(list, start);

            if (_textTo.TryGetValue(list, out var text) && start < text)
            {
                return;
            }

            if (close >= 0 && close < end)
            {
                _open.Push(start);
                return;
            }

            _textTo[list] = end;
        }

        /// <summary>Where the argument of the argument list whose walk begins at <paramref name="list"/> that holds <paramref name="at"/> ends: the next comma that parts the list, else its close, else the text's end.</summary>
        private int Next(int list, int at)
        {
            var parts = _whole.Parts(list);
            var behind = _behind.GetValueOrDefault(list);

            while (behind < parts.Count && parts[behind] < at)
            {
                Work.Step();
                behind++;
            }

            _behind[list] = behind;
            return behind < parts.Count ? parts[behind] : _whole.Close(list) is var close and >= 0 ? close : _text.Length;
        }
    }

    /// <summary>
    /// Whether <paramref name="character"/> is a mark an argument of a call may stand between as MSBuild's expander reads
    /// one - an apostrophe, a double quote or a backtick (its <c>ScanForClosingParenthesis</c> and <c>ExtractArgument</c>):
    /// the one list of them.
    /// </summary>
    internal static bool IsMark(char character) => character is '\'' or '"' or '`';

    /// <summary>
    /// Where the mark <paramref name="kind"/> that closes quoted text begun at <paramref name="from"/> is, as MSBuild's
    /// expander finds it (<c>ScanForClosingQuote</c>): the next of that kind, whatever is between; -1 where none closes it.
    /// A step a character.
    /// </summary>
    private static int MarkEnd(string text, int from, char kind)
    {
        for (var at = from; at < text.Length; at++)
        {
            Work.Step();

            if (text[at] == kind)
            {
                return at;
            }
        }

        return -1;
    }

    /// <summary>
    /// Where the apostrophe that closes a condition's quoted text begun at <paramref name="from"/> is, as MSBuild's condition
    /// scanner finds it (<c>ParseQuotedString</c>): the next, past an item list in the text whole (<see cref="ItemListEnd"/>);
    /// -1 where none closes it. A step a character.
    /// </summary>
    private static int QuotedEnd(string text, int from)
    {
        for (var at = from; at < text.Length; at++)
        {
            Work.Step();

            if (text[at] == '\'')
            {
                return at;
            }

            if (text[at] == '@' && at + 1 < text.Length && text[at + 1] == '(' && ItemListEnd(text, at + 2) is var close)
            {
                if (close < 0)
                {
                    return -1;
                }

                at = close;
            }
        }

        return -1;
    }

    /// <summary>What stands between <paramref name="start"/> and <paramref name="end"/> of <paramref name="text"/> without the blanks at its ends, as where it begins and ends.</summary>
    internal static (int Start, int End) Trimmed(string text, int start, int end)
    {
        while (start < end && char.IsWhiteSpace(text[start]))
        {
            Work.Step();
            start++;
        }

        while (end > start && char.IsWhiteSpace(text[end - 1]))
        {
            Work.Step();
            end--;
        }

        return (start, end);
    }

    /// <summary>Where the parenthesis of a call whose name ends at <paramref name="at"/> stands, past the blanks after the name; -1 where none does.</summary>
    private static int Opens(string text, int at) => Blank(text, at) is var open && open < text.Length && text[open] == '(' ? open : -1;

    /// <summary>Where the blanks that begin at <paramref name="at"/> end.</summary>
    private static int Blank(string text, int at)
    {
        while (at < text.Length && char.IsWhiteSpace(text[at]))
        {
            Work.Step();
            at++;
        }

        return at;
    }

    /// <summary>
    /// <paramref name="value"/> written so MSBuild reads it back as it is (<see cref="Unescaped"/>): each character MSBuild
    /// reads as more than itself - <c>% * ? @ $ ( ) ; '</c> - and each blank or control character, which a project file's
    /// text would trim or fold, written <c>%XX</c>. A step a character.
    /// </summary>
    /// <param name="value">The value.</param>
    internal static string Escaped(string value) => EscapedFor(value, switched: false, argued: false);

    /// <summary>
    /// <paramref name="value"/> written as a parameter of a switch of MSBuild's command line so MSBuild reads it back as it is:
    /// as <see cref="Escaped(string)"/> writes it, and each <c>,</c> and <c>"</c> too, which MSBuild reads a switch's
    /// parameters apart at and quoted by (its <c>QuotingUtilities.SplitUnquoted</c>) before it reads each value's escapes.
    /// </summary>
    /// <param name="value">The value.</param>
    internal static string Switched(string value) => EscapedFor(value, switched: true, argued: false);

    /// <summary>
    /// <paramref name="value"/> written as an argument of a property function with no mark around it, so MSBuild's expander
    /// reads it back as it is wherever the call is written - inside another's quoted argument too: as
    /// <see cref="Escaped(string)"/> writes it, and each <c>,</c> and mark (<see cref="IsMark"/>) too, so no walk of the text
    /// reads a mark or a parenthesis in it (<see cref="Walks"/>) and no comma parts it - the expander reads each argument's
    /// escapes once it is parted (its <c>Function.Execute</c>: <c>EscapingUtilities.UnescapeAll</c>); and a value that is the
    /// bare word <c>null</c> with its first letter escaped, which the expander would pass as no value (<see cref="IsNull"/>).
    /// </summary>
    /// <param name="value">The value.</param>
    internal static string Argued(string value) => EscapedFor(value, switched: false, argued: true);

    /// <summary><paramref name="value"/> written <c>%XX</c> where MSBuild reads a character as more than itself; where <paramref name="switched"/>, as a switch's parameter; where <paramref name="argued"/>, as an argument with no mark around it.</summary>
    private static string EscapedFor(string value, bool switched, bool argued)
    {
        ArgumentNullException.ThrowIfNull(value);

        var made = new StringBuilder(value.Length);
        var bare = argued && IsNull(value);

        foreach (var character in value)
        {
            Work.Step();

            // An argument the bare word null would be no value: its first letter escaped, it is the text.
            if (character is '%' or '*' or '?' or '@' or '$' or '(' or ')' or ';' or '\'' or ' ' or < ' ' or '\u007F' || (switched && character is ',' or '"') || (argued && (character == ',' || IsMark(character))) || (bare && made.Length == 0))
            {
                made.Append('%').Append(((int)character).ToString("X2", CultureInfo.InvariantCulture));
                continue;
            }

            made.Append(character);
        }

        return made.ToString();
    }

    /// <summary><paramref name="written"/> with each <c>%XX</c> the character it escapes, as MSBuild reads an argument.</summary>
    internal static string Unescaped(string written)
    {
        var made = new StringBuilder(written.Length);

        for (var at = 0; at < written.Length; at++)
        {
            if (written[at] == '%' && at + 2 < written.Length && char.IsAsciiHexDigit(written[at + 1]) && char.IsAsciiHexDigit(written[at + 2]))
            {
                made.Append((char)int.Parse(written.AsSpan(at + 1, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
                at += 2;
                continue;
            }

            made.Append(written[at]);
        }

        return made.ToString();
    }
}

/// <summary>What a part of a condition is, as MSBuild's condition scanner cuts it (<see cref="MSBuildArguments.ConditionCut"/>).</summary>
internal enum ConditionPartKind
{
    /// <summary>A string a mark quotes: its text, between its marks.</summary>
    Quoted,

    /// <summary>A property, <c>$(...)</c> whole.</summary>
    Property,

    /// <summary>An item's metadata, <c>%(...)</c> whole.</summary>
    Metadata,

    /// <summary>An item list, <c>@(...)</c> whole.</summary>
    Items,

    /// <summary>A function's name, a parenthesis after it past blanks.</summary>
    Function,

    /// <summary>A parenthesis that opens.</summary>
    Open,

    /// <summary>A parenthesis that closes.</summary>
    Close,

    /// <summary>A comma.</summary>
    Comma,

    /// <summary>Anything else: a word, an operator's character, a character the scanner refuses.</summary>
    Other,
}

/// <summary>A part of a condition (<see cref="MSBuildArguments.ConditionCut"/>).</summary>
/// <param name="Kind">What it is.</param>
/// <param name="Start">Where it begins: a string's text just past its mark.</param>
/// <param name="End">Where it ends: a string's text at its closing mark; the condition's end where it is never closed.</param>
internal readonly record struct ConditionPart(ConditionPartKind Kind, int Start, int End);
