using DssHarness.Core.Codebase.Lexing;

namespace DssHarness.Core.Codebase.Languages.Scanning;

/// <summary>
/// The statements of a file, each with the block it stands in and the statement that block is of: by which a value given in
/// one is followed to all it is made of - the conditions and the loops around it, what the names it reads were given before
/// in the same code, and what may have left that code before it. Told by the signs alone, one way for every language: what
/// ends a statement, and what a block is, its reader says.
/// </summary>
internal sealed class ScanSteps
{
    /// <summary>The words a statement begins with whose blocks run by what stands before them.</summary>
    private static readonly HashSet<string> Controls = new(StringComparer.Ordinal)
    {
        "if", "else", "elseif", "elif", "for", "foreach", "while", "do", "switch", "match", "try", "catch", "on", "finally", "except", "with",
    };

    /// <summary>Those that go on with the statement before.</summary>
    private static readonly HashSet<string> Onward = new(StringComparer.Ordinal) { "else", "elseif", "elif", "catch", "on", "finally", "except" };

    /// <summary>The words that leave the code around them, or its loop.</summary>
    private static readonly HashSet<string> Leaving = new(StringComparer.Ordinal) { "return", "break", "continue", "throw", "raise", "exit", "die" };

    /// <summary>The words that are no name wherever a statement writes them.</summary>
    private static readonly HashSet<string> Words = new(StringComparer.Ordinal)
    {
        "if", "else", "for", "while", "do", "switch", "try", "catch", "finally", "return", "break", "continue", "throw", "in", "new", "const", "let", "var", "function", "static", "typeof", "true", "false", "null",
    };

    /// <summary>Those that are one in one language, or in one place, and a name in another: none where another name follows.</summary>
    private static readonly HashSet<string> Leading = new(StringComparer.Ordinal)
    {
        "on", "match", "with", "of", "as", "is", "use", "final", "late", "async", "sync", "await", "yield", "elif", "elseif", "except", "foreach", "fn", "raise", "die", "exit", "and", "or", "not", "lambda", "echo",
        "print", "assert", "delete", "void", "class",
    };

    /// <summary>The words a loop begins with: what its code does is done again after what stands below it there.</summary>
    private static readonly HashSet<string> Loops = new(StringComparer.Ordinal) { "for", "foreach", "while", "do" };

    /// <summary>The words that may stand before a function's parameters, or before its code past them, and are neither its name nor a type's.</summary>
    private static readonly HashSet<string> Making = new(StringComparer.Ordinal) { "async", "sync", "function", "fn", "static", "return", "await", "use" };

    private readonly ScannedText _scan;

    /// <summary>The code the text's literals hold, each run of it scanned by the reader: what a string of an interpolation reads.</summary>
    private readonly InterpolatedText _text;
    private readonly Func<long, long, InterpolatedText> _held;

    /// <summary>What the code each such literal holds names, by its token, once asked.</summary>
    private readonly Dictionary<int, IReadOnlyList<string>> _named = [];
    private readonly List<Block> _blocks = [];
    private readonly List<Step> _steps = [];

    /// <summary>The innermost statement each token stands in; -1 for one in none.</summary>
    private readonly int[] _stepOf;

    /// <summary>For a name and a block, what gives the name a value there, or in a block of it that runs with it: the gifts of its own, and those blocks.</summary>
    private readonly Dictionary<(string Name, int Block), Giving> _giving = [];

    /// <summary>For each function's block, the statements that may leave its code, in the order they stand.</summary>
    private readonly Dictionary<int, List<int>> _leaving = [];

    /// <summary>For each loop's block, the statements that may leave it, or a round of it.</summary>
    private readonly Dictionary<int, List<int>> _leavingLoop = [];

    /// <summary>What a test or a group is registered with: the parentheses, by the first, and whether they are a group's.</summary>
    private readonly Dictionary<int, bool> _registered = [];

    /// <summary>What stands in what the text of a statement around it says nothing of - a group's own code, a test's and a hook's -, by its first token, with the one past it.</summary>
    private readonly Dictionary<int, int> _skipped = [];

    /// <summary>How many tests' and hooks' functions each token stands in: code that runs later than the file is loaded.</summary>
    private readonly int[] _apart;

    /// <summary>Each name the code may give a value, by where it stands, and whether it surely does.</summary>
    private readonly Dictionary<long, bool> _uses = [];

    /// <summary>The names some code of the file's, in no other than a block of it, gives a value as its own: of any other - a function's another file has - no statement leads to another by it.</summary>
    private readonly HashSet<string> _own = new(StringComparer.Ordinal);

    /// <summary>The names that are surely given a value, by their tokens, in a statement that may give another as well: none of them is read there.</summary>
    private readonly HashSet<int> _set = [];

    /// <summary>The statements that may change what they name, or give it another name.</summary>
    private readonly HashSet<int> _changing = [];

    /// <summary>Whether a <c>=&gt;</c> parts a key from its value, but in a function that <c>fn</c> begins, as PHP's does.</summary>
    private readonly bool _keys;

    /// <summary>Whether a block is the lines past its statement's, and none of it.</summary>
    private readonly bool _lines;

    /// <summary>The operators that may make what holds the same as what they are given (<see cref="ScanUses"/>).</summary>
    private readonly string _keeping;

    private ScanSteps(InterpolatedText text, Func<long, long, InterpolatedText> held, bool keys, string keeping, bool lines = false)
    {
        _keeping = keeping;
        _lines = lines;
        var scan = _scan = text.Scan;
        _text = text;
        _held = held;
        _keys = keys;
        _stepOf = new int[scan.Count];
        _apart = new int[scan.Count + 1];
        Array.Fill(_stepOf, -1);
    }

    /// <summary>One block: the statement it is of, where it begins and ends, and whether it is code that runs later than that statement, or a group's.</summary>
    private sealed class Block(int step, int open, int close)
    {
        /// <summary>The bracket of its statement it stands in, the outermost; -1 where it stands in none.</summary>
        public int Holder { get; init; } = -1;

        /// <summary>The bracket it stands in, the innermost; -1 where it stands in none.</summary>
        public int Call { get; init; } = -1;

        /// <summary>Where what it is written in begins, a call's argument, a value given: the token before that.</summary>
        public int Before { get; init; } = -1;

        /// <summary>The block whose code runs as one with it: the function's or the group's it is in, or its own; 0 at the file's top.</summary>
        public int Function { get; set; }

        public int Step { get; } = step;

        public int Open { get; } = open;

        public int Close { get; } = close;

        public bool Later { get; set; }

        public bool Group { get; set; }

        /// <summary>Whether a test or a hook runs it, once the file is loaded.</summary>
        public bool Apart { get; set; }

        /// <summary>Whether what is given in it is nothing to the code around it.</summary>
        public bool Alone { get; set; }
    }

    /// <summary>One statement: its tokens, the block it stands in, and the blocks it is of.</summary>
    private sealed record Step(int From, int To, int Block)
    {
        public List<int> Blocks { get; } = [];

        /// <summary>The first of its blocks that is a group's function; -1 where none is.</summary>
        public int Group { get; set; } = -1;

        /// <summary>The first of its blocks that stands in no bracket; -1 where none does.</summary>
        public int Body { get; set; } = -1;

        /// <summary>The statement it goes on from, as an <c>else</c> does; -1 where none.</summary>
        public int Before { get; init; } = -1;
    }

    /// <summary>One value a name may be given: in which statement, and by the head of which of its blocks, -1 where by itself.</summary>
    private readonly record struct Gift(int Step, int Block);

    /// <summary>What gives a name a value in a block (<see cref="_giving"/>).</summary>
    private sealed class Giving
    {
        /// <summary>What does there.</summary>
        public List<Gift> Own { get; } = [];

        /// <summary>The blocks in it that hold what does.</summary>
        public List<int> Within { get; } = [];

        /// <summary>Where the first token stands from which on the name has nothing it had before the block, as one there gives it another whatever stands around it; -1 where none does.</summary>
        public int Hiding { get; set; } = -1;
    }

    /// <summary>One part of what a value is made of: a statement, or the head of one of its blocks.</summary>
    internal readonly record struct Part(int Step, int Block);

    /// <summary>
    /// The statements of <paramref name="text"/>, whose blocks stand in braces: each ends where <paramref name="end"/>
    /// says of the one that begins at a token, within another.
    /// </summary>
    /// <param name="text">The text, scanned.</param>
    /// <param name="held">The code one of its literals holds, scanned, by where it begins and ends.</param>
    /// <param name="end">Where the statement that begins at the first token ends, before the second.</param>
    /// <param name="registered">Each call that registers a test or a group, from its first character to its last, and whether it is a group's.</param>
    /// <param name="own">Whether a name alone is one of the repository's own, and so no framework's.</param>
    /// <param name="keys">Whether a <c>=&gt;</c> parts a key from its value, but in a function that <c>fn</c> begins.</param>
    /// <param name="keeping">The operators, a space between, that may make a list or a map which holds what those they are given do.</param>
    public static ScanSteps OfBraces(InterpolatedText text, Func<long, long, InterpolatedText> held, Func<int, int, int> end, IReadOnlyList<(long Start, long End, bool Group)> registered, Func<string, bool> own, bool keys = false, string keeping = "")
    {
        var scan = text.Scan;
        var steps = new ScanSteps(text, held, keys, keeping);
        var open = new Queue<int>();
        steps._blocks.Add(new Block(-1, -1, scan.Count));
        open.Enqueue(0);

        while (open.TryDequeue(out var block))
        {
            var close = Math.Min(steps._blocks[block].Close, scan.Count);
            var before = -1;

            for (var at = scan.Next(steps._blocks[block].Open); at < close;)
            {
                Work.Step();
                var to = steps.Ended(at, Math.Clamp(end(at, close), at + 1, close));
                var step = steps.Add(at, to, block, before);

                foreach (var within in steps.BlocksIn(step, at, to))
                {
                    steps._steps[step].Blocks.Add(steps._blocks.Count);
                    open.Enqueue(steps._blocks.Count);
                    steps._blocks.Add(within);
                }

                before = step;
                at = to < close && scan[to].Kind == ScanTokenKind.Directive ? scan.Next(to) : to;
            }
        }

        steps.Close(registered, own);
        return steps;
    }

    /// <summary>
    /// The statements of <paramref name="text"/>, whose blocks are told by how deep their lines stand: each line one, and
    /// each part of a line a <c>;</c> ends, its block the lines from past it to where <paramref name="blockEnd"/> says.
    /// </summary>
    /// <param name="text">The text, scanned.</param>
    /// <param name="held">The code one of its literals holds, scanned, by where it begins and ends.</param>
    /// <param name="lines">Where each line begins, by its first token.</param>
    /// <param name="blockEnd">For each line, the first line after it that stands no deeper.</param>
    public static ScanSteps OfLines(InterpolatedText text, Func<long, long, InterpolatedText> held, IReadOnlyList<int> lines, IReadOnlyList<int> blockEnd)
    {
        var scan = text.Scan;
        var steps = new ScanSteps(text, held, keys: false, "+ - * | & ^", lines: true);
        steps._blocks.Add(new Block(-1, -1, scan.Count));
        var open = new Stack<(int End, int Block, int Before)>();
        open.Push((lines.Count, 0, -1));

        for (var line = 0; line < lines.Count; line++)
        {
            Work.Step();

            while (open.Peek().End <= line)
            {
                open.Pop();
            }

            var (end, block, before) = open.Pop();
            var stop = line + 1 < lines.Count ? lines[line + 1] : scan.Count;
            var step = -1;

            for (var at = lines[line]; at < stop;)
            {
                var to = at;

                for (; to < stop && !scan.Is(to, ";"); to = scan.Opens(to) ? Math.Clamp(scan.Past(to), to + 1, stop) : to + 1)
                {
                }

                if (to > at)
                {
                    step = steps.Add(at, to, block, before);
                    before = step;
                }

                at = to + 1;
            }

            open.Push((end, block, before));

            if (blockEnd[line] > line + 1 && step >= 0)
            {
                var past = blockEnd[line] < lines.Count ? lines[blockEnd[line]] : scan.Count;
                steps._steps[step].Blocks.Add(steps._blocks.Count);
                open.Push((blockEnd[line], steps._blocks.Count, -1));
                steps._blocks.Add(new Block(step, stop - 1, past) { Later = Enumerable.Range(steps._steps[step].From, Math.Min(2, stop - steps._steps[step].From)).Any(at => scan.Is(at, "def")) });
            }
        }

        steps.Close([], _ => true);
        return steps;
    }

    private int Add(int from, int to, int block, int before)
    {
        _steps.Add(new Step(from, to, block) { Before = before >= 0 && Onward.Contains(_scan.Text(from)) ? before : -1 });
        return _steps.Count - 1;
    }

    /// <summary>
    /// The blocks of the statement <paramref name="step"/>, from <paramref name="from"/> to <paramref name="to"/>, none of those in
    /// them: each brace's, and what an arrow gives where no brace follows it.
    /// </summary>
    private IEnumerable<Block> BlocksIn(int step, int from, int to)
    {
        // The brackets around the token under way, with where the piece it is of begins in each.
        var around = new Stack<(int Open, int Close, int Before)>();
        around.Push((-1, to, from - 1));
        var holder = -1;
        var arrow = -1;

        for (var at = from; at < to; at++)
        {
            Work.Step();

            while (around.Count > 1 && at >= around.Peek().Close)
            {
                around.Pop();
                holder = around.Count > 1 ? holder : -1;
            }

            if (_scan.Is(at, "{") && _scan.Match(at) is var close && close > at)
            {
                yield return Of(at, Math.Min(close, to));
                at = close;
            }
            else if (_scan.Opens(at) && _scan.Match(at) is var last && last > at)
            {
                around.Push((at, Math.Min(last, to), at));
                holder = holder < 0 ? at : holder;
            }
            else if (_keys && _scan.Is(at, "fn") && _scan.Is(_scan.Next(at), "("))
            {
                // fn ($at): string => ...: past its parameters and its type.
                arrow = _scan.Past(_scan.Next(at));

                while (arrow < to && !_scan.Is(arrow, "=>") && (_scan.IsName(arrow) || _scan.Is(arrow, ":") || _scan.Is(arrow, "?") || _scan.Is(arrow, "|")))
                {
                    arrow++;
                }
            }
            else if (_scan.Is(at, "=>") && (_keys ? at == arrow : _scan.Previous(at) is var before && before >= from && (_scan.Is(before, ")") || _scan.IsName(before))) && _scan.Next(at) is var next && next < to && !_scan.Is(next, "{"))
            {
                var end = next;

                while (end < to && !_scan.Is(end, ",") && !_scan.Is(end, ";") && !_scan.Is(end, ")") && !_scan.Is(end, "]") && !_scan.Is(end, "}"))
                {
                    end = _scan.Opens(end) ? Math.Clamp(_scan.Past(end), end + 1, to) : end + 1;
                }

                yield return Of(at, end);
                at = end - 1;
            }
            else if (_scan.Is(at, ",") || (_scan.Is(at, "=") && ScanGiven.After(_scan, at) is true) || _scan.Is(at, "?") || (_scan.Is(at, ":") && !_scan.Is(at - 1, ")")) || (_keys && _scan.Is(at, "=>")))
            {
                around.Push(around.Pop() with { Before = at });
            }
        }

        Block Of(int open, int close) => new(step, open, close) { Holder = holder, Call = around.Peek().Open, Before = around.Peek().Before };
    }

    /// <summary>The words that name what a framework runs around its tests, once the file is loaded.</summary>
    private static readonly HashSet<string> Hooks = new(StringComparer.Ordinal)
    {
        "beforeEach", "beforeAll", "before", "afterEach", "afterAll", "after", "setUp", "setUpAll", "tearDown", "tearDownAll", "addTearDown", "onTestFinished", "onTestFailed",
    };

    /// <summary>Says which blocks are a function's, a group's, a test's and a hook's; then what each name is done with, and what each statement gives.</summary>
    private void Close(IReadOnlyList<(long Start, long End, bool Group)> registered, Func<string, bool> own)
    {
        foreach (var (start, end, group) in registered)
        {
            for (var (at, last) = (TokenAt(start), TokenAt(end - 1)); at >= 0 && at <= last; at = _scan.Opens(at) ? Math.Max(_scan.Past(at), at + 1) : at + 1)
            {
                Work.Step();

                if (_scan.Is(at, "("))
                {
                    _registered[at] = group;
                }
            }
        }

        for (var index = 1; index < _blocks.Count; index++)
        {
            Work.Step();
            var block = _blocks[index];
            var taking = Taking(block) is not null;
            var registers = taking && _registered.ContainsKey(block.Call);
            block.Group = registers && _registered[block.Call];
            block.Apart = registers && !block.Group;
            block.Later |= taking && !block.Group;
            block.Alone = block.Apart || (_lines && block.Later);

            var step = _steps[block.Step];
            step.Group = step.Group < 0 && block.Group ? index : step.Group;
            step.Body = step.Body < 0 && block.Holder < 0 ? index : step.Body;

            if (block.Group || block.Apart)
            {
                Skip(block.Open, _scan.Is(block.Open, "{") ? block.Close + 1 : block.Close, block.Apart);
            }
        }

        // What holds a block stands before it.
        for (var index = 1; index < _blocks.Count; index++)
        {
            Work.Step();
            _blocks[index].Function = _blocks[index].Later || _blocks[index].Group ? index : _blocks[_steps[_blocks[index].Step].Block].Function;
        }

        var frameworks = _registered.Keys.Select(Head).Concat(["test", "it", "describe", "suite", "uses", "pest"]).ToHashSet(StringComparer.Ordinal);

        for (var at = 1; at < _scan.Count; at++)
        {
            // beforeEach(() => { ... }), test.beforeEach(...): a framework's, where the repository has none of that name.
            if (_scan.Is(at, "(") && _scan.IsName(at - 1) && Hooks.Contains(_scan.Text(at - 1)) && (Reached(at - 1) ? frameworks.Contains(Head(at - 1)) : !own(_scan.Text(at - 1))))
            {
                Hooked(at, Math.Min(_scan.Past(at) - 1, _scan.Count));
            }
        }

        for (var at = 1; at < _apart.Length; at++)
        {
            _apart[at] += _apart[at - 1];
        }

        var order = InOrder();
        Uses();

        foreach (var index in order)
        {
            Work.Step();
            Gives(index);
        }

        // The name a call goes out from: test, of test.describe.each(...)(...).
        string Head(int at)
        {
            for (at = _scan.Is(at, "(") ? _scan.Previous(at) : at; at >= 0; at = _scan.Previous(at))
            {
                Work.Step();

                if (_scan.Is(at, ")") && _scan.Match(at) is >= 0 and var open)
                {
                    at = open;
                }
                else if (_scan.IsName(at) && !Reached(at))
                {
                    return _scan.Text(at);
                }
                else if (!_scan.IsName(at) && !(_scan.IsName(_scan.Next(at)) && Reached(_scan.Next(at))))
                {
                    break;
                }
            }

            return string.Empty;
        }

        // What a hook is given is worked out as the file is loaded, but its functions, written there or named, run later.
        void Hooked(int open, int close)
        {
            for (var from = open + 1; from < close;)
            {
                var to = from;
                var named = true;
                var function = false;

                for (; to < close && !_scan.Is(to, ","); to = _scan.Opens(to) ? Math.Clamp(_scan.Past(to), to + 1, close) : to + 1)
                {
                    Work.Step();
                    named &= _scan.IsName(to) || (_scan.IsName(_scan.Next(to)) && Reached(_scan.Next(to)));
                    function |= _scan.Is(to, "=>") || _scan.Is(to, "function") || _scan.Is(to, "fn") || (to == from && _scan.Is(to, "(") && (_scan.Is(_scan.Past(to), "{") || _scan.Is(_scan.Past(to), "async") || _scan.Is(_scan.Past(to), "=>")));
                }

                if (named || function)
                {
                    Skip(from, to, later: true);
                }

                from = to + 1;
            }
        }

        void Skip(int from, int to, bool later)
        {
            to = Math.Min(to, _scan.Count);

            if (to > from)
            {
                _skipped[from] = Math.Max(to, _skipped.GetValueOrDefault(from));
                _apart[from] += later ? 1 : 0;
                _apart[to] -= later ? 1 : 0;
            }
        }
    }

    /// <summary>
    /// Tells what is done with each name of the text's code (<see cref="ScanUses"/>), and notes each that may be given a value: by the
    /// statement it stands in, or by what a block of that runs by.
    /// </summary>
    private void Uses()
    {
        // A name a function takes is its own, and given by its caller.
        var taken = new HashSet<int>();

        for (var index = 1; index < _blocks.Count; index++)
        {
            if (Taking(_blocks[index]) is not var (from, to))
            {
                continue;
            }

            for (var at = from; at < to; at++)
            {
                if (IsPlain(at) && _scan.Next(at) is var next && (next >= to || _scan.Is(next, ",") || _scan.Is(next, "=") || _scan.Is(next, ":") || _scan.Is(next, "}") || _scan.Is(next, "]"))
                    && _scan.Previous(at) is var before && (before < from || _scan.IsName(before) || !(_scan.Is(before, "=") || _scan.Is(before, ":") || _scan.Is(before, "(") || _scan.Is(before, "+"))))
                {
                    taken.Add(at);
                    _set.Add(at);
                    _own.Add(NameOf(at));
                    Add(at, new Gift(_blocks[index].Step, index), hiding: _blocks[index].Open);
                }
            }
        }

        var uses = new ScanUses(_scan, _keys, _lines, CodeOpen, at => _stepOf[at] is >= 0 and var step ? (_steps[step].From, _steps[step].To) : (0, _scan.Count), open => _registered.TryGetValue(open, out var group) && !group, _keeping);

        var found = new List<(int At, ScanUse Use)>();

        // The names that hold a text or a number wherever the file gives them a value: what they are handed to changes neither.
        var plain = new Dictionary<string, bool>(StringComparer.Ordinal);

        for (var at = 0; at < _scan.Count; at++)
        {
            Work.Step();

            if (_scan[at].Kind == ScanTokenKind.Text && _text.Interpolations.ContainsKey(_scan[at].Start))
            {
                foreach (var (name, place) in Held(at))
                {
                    _uses.TryAdd(place, false);
                    plain[name] = false;
                    Add(name, GiftAt(at));
                    _changing.Add(GiftAt(at).Step);
                }

                continue;
            }

            if (IsPlain(at) && taken.Contains(at))
            {
                plain[NameOf(at)] = false;
            }
            else if (IsPlain(at) && uses.Of(at) is var told and (ScanUse.Gives or ScanUse.Sets or ScanUse.Binds))
            {
                found.Add((at, told));

                if (told != ScanUse.Gives)
                {
                    plain[NameOf(at)] = !_keys && told == ScanUse.Sets && uses.IsPlain(at) && plain.GetValueOrDefault(NameOf(at), true);
                }
            }
        }

        foreach (var (at, use) in found)
        {
            Work.Step();

            if (use == ScanUse.Gives && plain.GetValueOrDefault(NameOf(at)))
            {
                continue;
            }

            var gift = GiftAt(at);
            var sets = use == ScanUse.Sets;
            _uses[_scan[at].Start] = sets;

            if (use != ScanUse.Gives && _steps[gift.Step].Block + Math.Max(gift.Block, 0) > 0)
            {
                _own.Add(NameOf(at));
            }

            if (sets)
            {
                _set.Add(at);
            }
            else
            {
                _changing.Add(gift.Step);
            }

            // A statement under a condition may give none, so it hides nothing the name had.
            Add(at, gift, sets && IsSure(_steps[gift.Step]) ? _steps[gift.Step].From : -1);
        }
    }

    /// <summary>Whether <paramref name="step"/> runs wherever the code of its block does: none under a condition of its own, and none of a <c>switch</c>'s or a <c>match</c>'s, whose block holds what one case of several does.</summary>
    private bool IsSure(Step step)
        => !IsControl(step) && First(step) is not ("case" or "default") && !(step.Block > 0 && _blocks[step.Block].Holder < 0 && First(_steps[_blocks[step.Block].Step]) is "switch" or "match");

    /// <summary>Which statement, or which of its blocks' heads, the token at <paramref name="at"/> is of: that around it, where it stands in an object or a list.</summary>
    private Gift GiftAt(int at)
    {
        var step = _stepOf[at];

        while (_steps[step].Block > 0 && IsValue(_blocks[_steps[step].Block]))
        {
            step = _blocks[_steps[step].Block].Step;
        }

        // The rows a group is run for: what its function takes of them.
        if (_steps[step].Group is >= 0 and var group && at < _blocks[group].Open)
        {
            return new Gift(step, group);
        }

        return new Gift(step, IsControl(_steps[step]) ? _steps[step].Body : -1);
    }

    /// <summary>Whether <paramref name="block"/> is an object's or a map's, and no code.</summary>
    private bool IsValue(Block block)
        => _value.TryGetValue(block, out var known) ? known
            : _value[block] = _scan.Is(block.Open, "{") && Taking(block) is null && (block.Holder >= 0 || _scan.Text(_scan.Previous(block.Open)) is "const" or "let" or "var" or "final"
                || (block.Before >= _steps[block.Step].From && Class(_steps[block.Step]) < 0) || First(_steps[block.Step]) is "return" or "throw" or "yield");

    private readonly Dictionary<Block, bool> _value = [];

    /// <summary>Where the block of code the token at <paramref name="at"/> stands in begins; -1 at the file's top.</summary>
    private int CodeOpen(int at)
    {
        if (_stepOf[at] < 0)
        {
            return -1;
        }

        var block = _blocks[_steps[_stepOf[at]].Block];

        if (_openOf.TryGetValue(block, out var known))
        {
            return known;
        }

        var code = block;

        while (code.Step >= 0 && IsValue(code))
        {
            Work.Step();
            code = _blocks[_steps[code.Step].Block];
        }

        return _openOf[block] = code.Open;
    }

    private readonly Dictionary<Block, int> _openOf = [];

    /// <summary>
    /// The statements in the order they stand, each before those in it; and which each token stands in, the innermost: one that is in
    /// another was read after it.
    /// </summary>
    private List<int> InOrder()
    {
        var beginning = new List<int>[_scan.Count];

        for (var index = 0; index < _steps.Count; index++)
        {
            (beginning[_steps[index].From] ??= []).Add(index);
        }

        var order = new List<int>(_steps.Count);
        var around = new Stack<int>();

        for (var at = 0; at < _scan.Count; at++)
        {
            Work.Step();

            while (around.TryPeek(out var last) && _steps[last].To <= at)
            {
                around.Pop();
            }

            foreach (var index in beginning[at] ?? [])
            {
                order.Add(index);
                around.Push(index);
            }

            _stepOf[at] = around.TryPeek(out var innermost) ? innermost : -1;
        }

        return order;
    }

    private string First(Step step) => _scan.Text(_scan.Is(step.From, "}") ? _scan.Next(step.From) : step.From);

    /// <summary>Whether <paramref name="step"/> runs what is in it by what stands before that, or as often, as an <c>if</c> and a loop do.</summary>
    private bool IsControl(Step step) => IsControl(_scan.Is(step.From, "}") ? _scan.Next(step.From) : step.From);

    /// <summary>Whether the word at <paramref name="at"/> begins such a statement: one a language leaves free for a name, as <c>on</c> and <c>match</c>, only where a block follows it.</summary>
    private bool IsControl(int at)
    {
        if (!_scan.IsName(at) || !Controls.Contains(_scan.Text(at)) || _scan.Next(at) is not (var next and >= 0) || next >= _scan.Count)
        {
            return false;
        }

        return !Leading.Contains(_scan.Text(at)) || _scan.IsName(next) || _scan[next].Kind is ScanTokenKind.Text or ScanTokenKind.Number
            || (_scan.Opens(next) && _scan.Past(next) is var past && (_scan.Is(past, "{") || _scan.Is(past, ":") || _scan.Is(past, ",") || (_scan.Is(at, "foreach") && _scan.Is(next, "("))));
    }

    /// <summary>
    /// Where the statement from <paramref name="at"/> to <paramref name="to"/> ends whose last is its block, whatever stands past that on its
    /// line: an <c>if</c>'s, a loop's, a function's; <paramref name="to"/> of any other.
    /// </summary>
    private int Ended(int at, int to)
    {
        var first = at;

        while (IsControl(at) && at < to)
        {
            at = _scan.Next(at);
            at = _scan.Is(at, "(") ? _scan.Past(at) : at;
        }

        if (at == first)
        {
            at = _scan.Is(at, "async") ? _scan.Next(at) : at;

            if (!_scan.Is(at, "function"))
            {
                return to;
            }

            at = _scan.Next(at);
            at = _scan.IsName(at) ? _scan.Next(at) : at;
            at = _scan.Is(at, "(") ? _scan.Past(at) : at;
        }

        // do { ... } while (on); is one.
        return at < to && _scan.Is(at, "{") && !_scan.Is(first, "do") ? Math.Min(_scan.Past(at), to) : to;
    }

    /// <summary>
    /// What the function <paramref name="block"/> is the code of takes: the stretch its parameters stand in, or its one parameter's;
    /// <see langword="null"/> where it is no function's, as an object's or a class's is.
    /// </summary>
    private (int From, int To)? Taking(Block block)
    {
        var step = _steps[block.Step];

        if (!_scan.Is(block.Open, "{") && !_scan.Is(block.Open, "=>"))
        {
            return null;
        }

        if (block.Holder < 0 && IsControl(step))
        {
            return null;
        }

        for (var at = Math.Max(block.Before + 1, step.From); at < block.Open; at++)
        {
            Work.Step();

            if (_scan.Is(at, "("))
            {
                var past = _scan.Past(at);

                return past <= block.Open && (past == block.Open || _scan.Is(past, "=>") || _scan.Is(past, ":") || Making.Contains(_scan.Text(past))) ? (at + 1, past - 1) : null;
            }

            if (_scan.IsName(at) && _scan.Is(at + 1, "=>") && at + 1 == (_scan.Is(block.Open, "=>") ? block.Open : _scan.Previous(block.Open)))
            {
                return (at, at + 1);
            }

            // Its name, and the types and the words before it.
            if (_scan.Is(at, "class") || !(_scan.IsName(at) || _scan.Is(at, "<") || _scan.Is(at, ">") || _scan.Is(at, "*") || _scan.Is(at, "&") || _scan.Is(at, "?") || _scan.Is(at, ".")))
            {
                return null;
            }
        }

        return null;
    }

    /// <summary>The groups in parentheses of the head of <paramref name="block"/>, a declaration's: its parameters.</summary>
    private List<(int From, int To)> Parameters(Block block)
    {
        var groups = new List<(int From, int To)>();

        for (var at = _steps[block.Step].From; at < block.Open; at = _scan.Opens(at) ? Math.Max(_scan.Past(at), at + 1) : at + 1)
        {
            if (_scan.Is(at, "("))
            {
                groups.Add((at, Math.Min(_scan.Past(at), block.Open)));
            }
        }

        return groups;
    }

    /// <summary>The tokens of the head of <paramref name="block"/>: what has its code run, and with what.</summary>
    private List<(int From, int To)> Head(Block block)
    {
        var step = _steps[block.Step];
        var first = First(step);

        if (block.Holder < 0 && !IsControl(step))
        {
            return Parameters(block);
        }

        // A switch's cases stand among its statements: which one runs, its whole text says.
        if (block.Holder < 0 && first is "switch" or "match")
        {
            return [(step.From, _lines ? Math.Max(block.Close, step.To) : step.To)];
        }

        var parts = new List<(int From, int To)>();

        if (block.Group)
        {
            // A group's function, run once for each row it is given: the rows, and what the function takes of one.
            for (var at = step.From; at < block.Call; at = _scan.Opens(at) && _scan.Past(at) <= block.Call ? Math.Max(_scan.Past(at), at + 1) : at + 1)
            {
                if (_scan.Opens(at) && _scan.Past(at) <= block.Call)
                {
                    parts.Add((at, _scan.Past(at)));
                }
            }

            parts.Add((block.Before + 1, block.Open));
            return parts;
        }

        // All the statement says but what is in its blocks: each condition of an if and its elses among it.
        var from = step.From;

        foreach (var each in block.Holder < 0 ? step.Blocks.Select(index => _blocks[index]).Where(each => each.Holder < 0) : [block])
        {
            parts.Add((from, each.Open));
            from = Math.Min(each.Close + (_scan.Is(each.Open, "{") ? 1 : 0), step.To);
        }

        parts.Add((from, step.To));
        return parts;
    }

    /// <summary>The tokens of <paramref name="part"/>, none of those a group, a test or a hook in it runs.</summary>
    public IReadOnlyList<(int From, int To)> Tokens(Part part)
    {
        var runs = part.Block >= 0 ? Head(_blocks[part.Block])

            // What a line declares, all of it says: def make(): and what stands below that.
            : _lines && _steps[part.Step].Blocks is [var declared] && Declared(_steps[part.Step]) >= 0 ? [(_steps[part.Step].From, _blocks[declared].Close)]
            : [(_steps[part.Step].From, _steps[part.Step].To)];
        var tokens = new List<(int From, int To)>();

        foreach (var (from, to) in runs)
        {
            var begins = from;

            for (var at = from + 1; at < to;)
            {
                Work.Step();

                if (!_skipped.TryGetValue(at, out var past))
                {
                    at++;
                    continue;
                }

                tokens.Add((begins, at));
                begins = at = past;
            }

            tokens.Add((begins, to));
        }

        return [.. tokens.Where(run => run.To > run.From)];
    }

    /// <summary>Notes whether the statement at <paramref name="index"/> may leave the code around it, and the name it declares.</summary>
    private void Gives(int index)
    {
        var step = _steps[index];

        if (Declared(step) is >= 0 and var declared)
        {
            _names[index] = declared;
            _set.Add(declared);
            _own.Add(NameOf(declared));
            Add(declared, new Gift(index, -1), hiding: step.From);
        }

        for (var at = step.From; at < step.To; at = _scan.Opens(at) ? Math.Clamp(_scan.Past(at), at + 1, step.To) : at + 1)
        {
            if (_scan.IsName(at) && Leaving.Contains(_scan.Text(at)) && !Reached(at) && !_scan.Is(_scan.Next(at), "="))
            {
                Leaves(index, _scan.Text(at));
            }
        }
    }

    /// <summary>The name each statement declares a function by, or surely gives one, by its token.</summary>
    private readonly Dictionary<int, int> _names = [];

    /// <summary>The name of the function or the class the statement <paramref name="step"/> declares; -1 where it declares none, and of a class's own, which code names through it.</summary>
    private int Declared(Step step)
    {
        if (!_lines && step.Block > 0 && Class(_steps[_blocks[step.Block].Step]) >= 0)
        {
            return -1;
        }

        if (Class(step) is >= 0 and var named)
        {
            return _scan.IsName(named) ? named : -1;
        }

        // def make():
        for (var at = step.From; at < Math.Min(step.From + 2, step.To); at++)
        {
            if (_scan.Is(at, "def"))
            {
                return _scan.IsName(at + 1) ? at + 1 : -1;
            }
        }

        // function make() { ... }, String make() => ...: written in no bracket and given to nothing.
        return step.Blocks is [var first, ..] && _blocks[first] is { Holder: < 0 } block && block.Before < step.From && Taking(block) is var (from, _)
            && _scan.Is(from - 1, "(") && _scan.Previous(from - 1) is var name && name >= step.From && IsPlain(name) && !Making.Contains(_scan.Text(name)) ? name : -1;
    }

    /// <summary>What stands past the word <c>class</c> the statement <paramref name="step"/> begins with, after the words about it; -1 where it declares none.</summary>
    private int Class(Step step)
    {
        for (var at = step.From; at < step.To && _scan.IsName(at); at++)
        {
            if (_scan.Is(at, "class"))
            {
                return at + 1;
            }
        }

        return -1;
    }

    /// <summary>Notes that the statement at <paramref name="index"/> may leave its function by <paramref name="word"/>, or the loop it is in: what stands below it is then not reached, and in a loop none of it again.</summary>
    private void Leaves(int index, string word)
    {
        var own = _steps[index].Block;
        var function = _blocks[own].Function;
        var once = word is "break" or "continue";

        if (!once)
        {
            (_leaving.TryGetValue(function, out var leaving) ? leaving : _leaving[function] = []).Add(index);
        }

        for (var block = own; block != function && block > 0; block = _steps[_blocks[block].Step].Block)
        {
            Work.Step();
            var holder = First(_steps[_blocks[block].Step]);

            if (Loops.Contains(holder))
            {
                (_leavingLoop.TryGetValue(block, out var leaving) ? leaving : _leavingLoop[block] = []).Add(index);
            }

            if (once && (Loops.Contains(holder) || (holder == "switch" && word == "break")))
            {
                break;
            }
        }
    }

    private void Add(int token, Gift gift, int hiding = -1)
    {
        if (hiding >= 0 && gift.Block < 0)
        {
            _names.TryAdd(gift.Step, token);
        }

        Add(NameOf(token), gift, hiding);
    }

    /// <summary>Notes that <paramref name="gift"/> may give <paramref name="name"/> a value; from <paramref name="hiding"/> on surely, whatever it had outside its block.</summary>
    private void Add(string name, Gift gift, int hiding = -1)
    {
        var block = gift.Block >= 0 ? gift.Block : _steps[gift.Step].Block;

        if (!_giving.TryGetValue((name, block), out var giving))
        {
            // Each block around it whose code it runs with holds one that gives the name.
            _giving[(name, block)] = giving = new Giving();

            for (var at = block; at > 0 && !_blocks[at].Alone;)
            {
                Work.Step();
                var above = _steps[_blocks[at].Step].Block;
                var known = _giving.TryGetValue((name, above), out var holding);

                if (!known)
                {
                    _giving[(name, above)] = holding = new Giving();
                }

                holding!.Within.Add(at);

                if (known)
                {
                    break;
                }

                at = above;
            }
        }

        if (giving.Own.Count == 0 || giving.Own[^1] != gift)
        {
            giving.Own.Add(gift);
        }

        giving.Hiding = giving.Hiding < 0 ? hiding : hiding < 0 ? giving.Hiding : Math.Min(giving.Hiding, hiding);
    }

    /// <summary>The name at <paramref name="token"/>, after the type it is a static member of where it is one's.</summary>
    private string NameOf(int token) => NameOf(_scan, token);

    private static string NameOf(ScannedText scan, int token)
        => scan.Previous(token) is var before && scan.Is(before, "::") && scan.Previous(before) is >= 0 and var type ? $"{scan.Text(type)}::{scan.Text(token)}" : scan.Text(token);

    /// <summary>Whether the name at <paramref name="at"/> is reached through what stands before it.</summary>
    private bool Reached(int at) => ScanUses.Reached(_scan, at, _keys);

    /// <summary>Whether the token at <paramref name="at"/> is a name reached through nothing but its type, and no word.</summary>
    private bool IsPlain(int at) => IsPlain(_scan, at);

    private bool IsPlain(ScannedText scan, int at)
        => scan.IsName(at) && scan.Text(at) is var text && !Words.Contains(text) && !(Leading.Contains(text) && scan.IsName(scan.Next(at))) && !ScanUses.Reached(scan, at, _keys);

    /// <summary>What the code from <paramref name="from"/> to <paramref name="to"/> names that is reached through nothing, the code its strings hold among it; a name it only gives a value where <paramref name="all"/>.</summary>
    private IEnumerable<string> Names(int from, int to, bool all)
    {
        for (var at = from; at < to; at++)
        {
            Work.Step();

            if (IsPlain(at))
            {
                if (all || !_set.Contains(at))
                {
                    yield return NameOf(at);
                }
            }
            else if (_named.TryGetValue(at, out var held))
            {
                foreach (var name in held)
                {
                    yield return name;
                }
            }
        }
    }

    /// <summary>Keeps what the code held by the literal at <paramref name="at"/> names, that of the literals in it among it (<see cref="_named"/>), and tells each it may give a value, by where that stands.</summary>
    private List<(string Name, long Place)> Held(int at)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        var given = new List<(string Name, long Place)>();
        var open = new Stack<(long Start, long End, bool Taken)>(_text.Interpolations[_scan[at].Start].Select(hole => (hole.Start, hole.End, IsTaken(_scan, at))));

        while (open.TryPop(out var hole))
        {
            var text = _held(hole.Start, hole.End);
            var uses = new ScanUses(text.Scan, _keys, _lines, _ => -1, _ => (0, text.Scan.Count), _ => false, _keeping, hole.Taken);

            for (var index = 0; index < text.Scan.Count; index++)
            {
                foreach (var (start, end) in text.Scan[index].Kind == ScanTokenKind.Text && text.Interpolations.TryGetValue(text.Scan[index].Start, out var within) ? within : [])
                {
                    open.Push((start, end, IsTaken(text.Scan, index)));
                }

                if (IsPlain(text.Scan, index))
                {
                    names.Add(NameOf(text.Scan, index));

                    if (uses.Of(index) is ScanUse.Gives or ScanUse.Sets or ScanUse.Binds)
                    {
                        given.Add((NameOf(text.Scan, index), text.Scan[index].Start));
                    }
                }
            }
        }

        _named[at] = [.. names];
        return given;
    }

    /// <summary>Whether the values the code in the text at <paramref name="at"/> gives are handed on as they are, as markup's and those of a template a tag is given; a text made of them holds none.</summary>
    private bool IsTaken(ScannedText scan, int at)
    {
        var text = scan.Text(at);
        var quote = text.IndexOfAny(['"', '\'', '`']);

        return !_keys && (quote < 0 || !text.AsSpan(0, quote).ToString().All(char.IsAsciiLetter) || text.AsSpan(0, quote).ContainsAny('t', 'T')
            || (text[quote] == '`' && at > 0 && scan[at - 1].End == scan[at].Start && (scan.IsName(at - 1) || scan.Is(at - 1, ")") || scan.Is(at - 1, "]") || scan.Is(at - 1, ">"))));
    }

    /// <summary>The name of the member that is reached through the name at <paramref name="place"/>, or empty for an element; <see langword="null"/> where neither is.</summary>
    public string? Through(long place)
    {
        var at = TokenAt(place);

        return at < 0 || _scan.Next(at) is var next && next >= _scan.Count ? null
            : _scan.Is(next, "[") ? string.Empty
            : _scan.IsName(_scan.Next(next)) && Reached(_scan.Next(next)) ? _scan.Text(_scan.Next(next)) : null;
    }

    /// <summary>The token of the text that holds the character at <paramref name="place"/>, or the last before it; -1 where none is.</summary>
    public int TokenAt(long place)
    {
        var (low, high) = (0, _scan.Count - 1);

        while (low <= high)
        {
            var middle = (low + high) / 2;

            if (_scan[middle].Start > place)
            {
                high = middle - 1;
            }
            else
            {
                low = middle + 1;
            }
        }

        return high;
    }

    /// <summary>The text of the statement the character at <paramref name="place"/> stands in, or of what a block of it runs by where it stands in that.</summary>
    public string Said(long place) => PartAt(place) is { } part ? Text(part) : string.Empty;

    /// <summary>The part of the file the character at <paramref name="place"/> is of; null where it is of none.</summary>
    private Part? PartAt(long place) => TokenAt(place) is >= 0 and var token && _stepOf[token] >= 0 && GiftAt(token) is var gift ? new Part(gift.Step, gift.Block) : null;

    /// <summary>Whether the code at <paramref name="place"/> may give the variable it names there a value: surely, and whatever it had (<see langword="true"/>), or by any shape that is not surely a read; null where it only reads it.</summary>
    public bool? Gives(long place)
    {
        if (_uses.TryGetValue(place, out var sets))
        {
            return sets;
        }

        // Mode.at = 'b': a member of a type is given what stands before the sign of the whole.
        for (var at = TokenAt(place); at >= 0 && _scan[at].Start == place && _scan.IsName(at) && Reached(at);)
        {
            Work.Step();
            at = _scan.Previous(_scan.Previous(at));

            if (at >= 0 && !_scan.IsName(at))
            {
                return false;
            }

            if (at >= 0 && !Reached(at))
            {
                return _uses.ContainsKey(_scan[at].Start) ? false : null;
            }

            place = at >= 0 ? _scan[at].Start : place;
        }

        return null;
    }

    /// <summary>Whether the code at <paramref name="place"/> runs once the file is loaded: a test's or a hook's, or what a hook is given.</summary>
    public bool RunsLater(long place) => TokenAt(place) is >= 0 and var token && _apart[token] > 0;

    /// <summary>
    /// The parts of the file a value given at <paramref name="places"/> is made of, in the order they stand: the statement at each,
    /// the heads of the blocks around it, what may have left that code before it, and each statement that gives a value to a name
    /// any of those reads.
    /// </summary>
    /// <param name="places">Characters of the text.</param>
    public IReadOnlyList<Part> Of(IEnumerable<long> places)
    {
        var parts = new HashSet<Part>();
        var waiting = new Queue<Part>();
        var around = new HashSet<int>();
        var left = new Dictionary<int, int>();
        var climbed = new Dictionary<(string Name, int Block), bool>();
        var taken = new HashSet<(string Name, int Block)>();

        foreach (var part in places.Select(PartAt).OfType<Part>())
        {
            Take(part);
        }

        while (waiting.TryDequeue(out var part))
        {
            Around(part.Step);

            // held = state: what changes the one changes the other.
            foreach (var name in Tokens(part).SelectMany(run => Names(run.From, run.To, _changing.Contains(part.Step))).Distinct(StringComparer.Ordinal))
            {
                Given(name, _steps[part.Step]);

                if (part.Block > 0 && _blocks[part.Block].Group)
                {
                    Within(name, part.Block);
                }
            }
        }

        return [.. parts.OrderBy(part => _steps[part.Step].From).ThenBy(part => part.Block)];

        bool Take(Part part)
        {
            Work.Step();

            if (!parts.Add(part))
            {
                return false;
            }

            waiting.Enqueue(part);
            return true;
        }

        // The heads of the blocks the statement stands in, once each block, and what may leave the function it is in before it, or a
        // loop it is in.
        void Around(int step)
        {
            var from = _steps[step].From;
            var function = _blocks[_steps[step].Block].Function;

            for (var block = _steps[step].Block; block > 0 && around.Add(block); block = _steps[_blocks[block].Step].Block)
            {
                var holder = _blocks[block].Step;
                Take(new Part(holder, block));

                // Each if before its else, up to one told already, and with it those before it.
                for (var before = _steps[holder].Before; before >= 0 && Take(new Part(before, _steps[before].Blocks is [var first, ..] ? first : -1)); before = _steps[before].Before)
                {
                }

                // A function kept by a name runs where, and with what, that is named.
                if (_blocks[block].Later && _names.TryGetValue(holder, out var named))
                {
                    Given(NameOf(named), _steps[holder]);
                }

                foreach (var leaving in _leavingLoop.GetValueOrDefault(block) ?? [])
                {
                    Take(new Part(leaving, -1));
                }
            }

            if (function > 0 && _leaving.TryGetValue(function, out var all))
            {
                var next = left.GetValueOrDefault(function);

                for (; next < all.Count && _steps[all[next]].From < from; next++)
                {
                    Take(new Part(all[next], -1));
                }

                left[function] = next;
            }
        }

        // What gives the name the value the statement reads: what does in its block, and in those of it that run with it; and so in
        // each block around, up to one that gave it one before, whatever it had. None at the file's top, whose names are the file's own.
        void Given(string name, Step reading)
        {
            for (var block = _own.Contains(name) ? reading.Block : 0; block > 0; block = _steps[_blocks[block].Step].Block)
            {
                Work.Step();

                if (climbed.TryGetValue((name, block), out var past) && past)
                {
                    return;
                }

                Within(name, block);
                climbed[(name, block)] = !(_giving.TryGetValue((name, block), out var giving) && giving.Hiding >= 0 && giving.Hiding < reading.From);

                if (!climbed[(name, block)])
                {
                    return;
                }
            }
        }

        void Within(string name, int block)
        {
            var open = new Stack<int>();
            open.Push(block);

            while (open.TryPop(out var at))
            {
                if (!taken.Add((name, at)) || !_giving.TryGetValue((name, at), out var giving))
                {
                    continue;
                }

                foreach (var gift in giving.Own)
                {
                    Take(new Part(gift.Step, gift.Block));
                }

                foreach (var within in giving.Within)
                {
                    open.Push(within);
                }
            }
        }
    }

    /// <summary>The text of <paramref name="part"/>.</summary>
    public string Text(Part part) => string.Join(' ', Tokens(part).Select(run => _scan.Spelled(run.From, run.To)));

    /// <summary>Where <paramref name="part"/> stands: each stretch of it by its first character, and the one after its last.</summary>
    public IEnumerable<(long Start, long End)> Places(Part part) => Tokens(part).Select(run => (_scan[run.From].Start, _scan[run.To - 1].End));
}
