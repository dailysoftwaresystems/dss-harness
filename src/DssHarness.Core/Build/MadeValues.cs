using System.Text;
using DssHarness.Core.Execution;

namespace DssHarness.Core.Build;

/// <summary>One value the files of a tree give a name.</summary>
/// <param name="Text">What it is made of; none where it cannot be told.</param>
/// <param name="Whole">Whether the name holds it whole, a list where what it is made of is one; else each item of it on its own.</param>
/// <param name="Tells">
/// Whether the name cannot be told where what this is made of cannot: not so of a value that only can be the name's, beside
/// the one that is.
/// </param>
internal readonly record struct MadeValue(MadeText? Text, bool Whole = true, bool Tells = true);

/// <summary>
/// Every value the files of a tree give each of their names - a property of MSBuild's, a variable of CMake's - file by file,
/// whatever condition stands over one: what a text made of such names can come to (<see cref="Settle"/>). A name can be one
/// the files write, or one a text made of others' values comes to (<see cref="Named"/>, <see cref="Read"/>): what is given
/// to the names a name's values are is kept once for that name, however many they are, so what each can come to is told in
/// work linear in what the files write - but for CMake's places let go of as the calls that include a file are found to run,
/// which is n log n in those places and calls, an exception to the linear rule the owner named (<see cref="Settled"/>).
/// </summary>
/// <param name="names">How the build system whose files they are compares names.</param>
internal sealed partial class MadeValues(StringComparer names)
{
    /// <summary>What begins, and ends, a name the files did not write (<see cref="Key"/>): no file's text holds it.</summary>
    private const char Mark = '\0';

    /// <summary>
    /// What a place of a file that holds a name for itself gives it - a parameter, a loop's variable - is given to this of the
    /// name (<see cref="Key"/>) too: what one who reads the name where no such place holds it can see.
    /// </summary>
    public const string Held = "held";

    /// <summary>What is given to each name the values of a name are, of that name.</summary>
    private const string GivenBy = "given by";

    /// <summary>What is read by each name the values of a name are, of that name.</summary>
    private const string ReadBy = "read by";

    /// <summary>Has every name that begins as one does be given what those are, of what those are given together.</summary>
    private const string Each = "each";

    /// <summary>What places that run in that of whoever calls them give a name is given to this of the name too (<see cref="Reached"/>).</summary>
    private const string ReachedBy = "reached by";

    /// <summary>Each name the files give a value, with each they give it.</summary>
    private readonly Dictionary<string, List<MadeValue>> _values = new(names);

    /// <summary>The names the files give a list of more than one item.</summary>
    private readonly HashSet<string> _lists = new(names);

    /// <summary>
    /// The names whose value is never none where read, but where a text of the tree's own can have run before the read
    /// (<see cref="Settled.Holds"/>): each <see cref="Standing"/> made - a read of CMake's places it sets on entering a
    /// directory, from its CMakeLists.txt's start, and of where a project stands, from its <c>project()</c>, read in statement
    /// order up to what can take one away (<see cref="CMakeFile"/>). And each <see cref="InTree"/> names, a path whatever runs.
    /// </summary>
    private readonly HashSet<string> _held = new(names);

    /// <summary>What each name <see cref="Set"/>, <see cref="Standing"/> or <see cref="Left"/> made stands for.</summary>
    private readonly Dictionary<string, Stood> _standing = new(names);

    /// <summary>What a name of its own stands for: a value given a variable at one place, and what can have run between that and its read.</summary>
    /// <param name="Value">What it is given.</param>
    /// <param name="Calls">
    /// The calls its read stands across: from where the one that gave it stands among the calls met (<see cref="_called"/>), or
    /// among those of every row (<see cref="_rows"/>) where <paramref name="InRow"/>, to how many of those were met where it is read.
    /// </param>
    /// <param name="Variable">The variable a read of it stands for; none where it was not read.</param>
    /// <param name="File">The file it is of.</param>
    /// <param name="Watched">Whether a watch of a variable was met in that file before it was given (<see cref="Watches"/>).</param>
    /// <param name="Told">How many calls were met before it a word of which a <c>set</c> tells (<see cref="_told"/>).</param>
    /// <param name="Unless">The name that, defined in whichever of the files, says that it may never have been given there; none where it was.</param>
    /// <param name="InRow">Whether a <c>set</c> or a <c>list</c> in a row gave it, read by one after it (<see cref="Left"/>).</param>
    /// <param name="Again">The name that, defined in whichever of the files, says that what follows its read in the file can run before it too.</param>
    private readonly record struct Stood(MadeText Value, CallSpan Calls, string? Variable, string File, bool Watched, int Told, string? Unless, bool InRow, string Again);

    /// <summary>
    /// Each call met where a name <see cref="Set"/> made can be read after, in reading order, that can run a text of the tree's
    /// own (<see cref="Calls"/>): of a command by its key, which runs the tree's own where the files define it
    /// (<c>macro(add_library)</c>); and of each file it includes by the name of the variable that says it, which runs where
    /// that variable is found to name one as the values settle (<see cref="Settled"/>).
    /// </summary>
    private readonly List<(string? Command, IReadOnlyList<RunsFiles> Including)> _called = [];

    /// <summary>
    /// Each <c>set</c> and <c>list</c> met in a row of them, in reading order, by its command's key (<see cref="InRow"/>): in a
    /// function's body too, where <see cref="_called"/> holds none, for a row is read whole in one place.
    /// </summary>
    private readonly List<(string? Command, IReadOnlyList<RunsFiles> Including)> _rows = [];

    /// <summary>
    /// Of each call one of whose words the <c>set</c> in a row before it tells, where in <see cref="_rows"/> that stands, how
    /// many were met at the call, its file, whether a watch was met there before it, and the name that, defined, says that
    /// what follows it there can run before it too (<see cref="Tells"/>).
    /// </summary>
    private readonly List<(CallSpan Calls, string File, bool Watched, string Again)> _told = [];

    /// <summary>The files a watch of a variable was met in, whose command runs at a read of it: a text of the tree's own (<see cref="Watches"/>).</summary>
    private readonly HashSet<string> _watching = new(StringComparer.Ordinal);

    /// <summary>
    /// Whether the tree defines a command by a name no reading tells - a function or a macro whose name is made, one that a
    /// <c>cmake_language</c> whose text, command or own subcommand is untold defines, or one a file a <c>project()</c> or an
    /// <c>enable_language()</c> runs that is none read can (<see cref="DefinesAnyCommand"/>; the last two, each a text nothing
    /// here reads, by their one owner <c>CMakeFile.RunsAnyText</c>) - so every call met can be of one.
    /// </summary>
    private bool _anyCommand;

    /// <summary>
    /// The names that hold where an <c>add_subdirectory</c> stands - a place CMake sets on entering a directory, or where a
    /// project stands, read in statement order (<see cref="Standing"/>) - whose source is that place, then names below it
    /// (<see cref="EntersBelow"/>): strictly below it, so never the configured project's own top, where the name holds that place.
    /// </summary>
    private readonly List<string> _below = [];

    /// <summary>
    /// The variables whose values name files a command of CMake's runs, in no statement of the tree's (<see cref="Runs"/>), each
    /// with whose place what such a file gives a variable reaches (<see cref="Named"/>).
    /// </summary>
    private readonly HashSet<(RunsFiles Files, string? When)> _running = [];

    /// <summary>The names that stand for a directory of the tree, whose files are read (<see cref="InTree"/>).</summary>
    private readonly HashSet<string> _inTree = new(names);

    /// <summary>The names that stand for how a path from a root begins (<see cref="Rooted"/>).</summary>
    private readonly HashSet<string> _rooted = new(names);

    /// <summary>
    /// What is given to each name a text made of others' values comes to, by its own name and by what of it reaches a place
    /// (<see cref="Reaching"/>): that text, and what the names alike are given together, which is given it (<see cref="_shared"/>).
    /// </summary>
    private readonly Dictionary<string, (MadeText Text, string Among)> _made = new(names);

    /// <summary>
    /// What names alike are given together, and what of that reaches a place, by its name: what each of those begins with, or
    /// ends with; none where they are any name, or any that is not plain.
    /// </summary>
    private readonly Dictionary<string, (string End, bool Tails)?> _shared = new(names);

    /// <summary>The names whose values are themselves names something is given to, each with whose place that reaches (<see cref="Named"/>).</summary>
    private readonly HashSet<(string By, string? When)> _naming = [];

    /// <summary>The names whose values are themselves names that are read.</summary>
    private readonly HashSet<string> _reading = new(names);

    /// <summary>What names are known by that the files did not write, by what each is and of which name.</summary>
    private readonly Dictionary<string, string> _keys = new(names);

    /// <summary>
    /// The names whose values, with a text written before (none where none is) and one after, begin names given a value
    /// nothing tells, each with whose place that reaches.
    /// </summary>
    private readonly HashSet<(string Head, string By, string After, string? When)> _beginning = [];

    /// <summary>The names given a value nothing tells, unless another is one the files say all of, each with whose place that reaches.</summary>
    private readonly List<(string Unless, MadeText? Name, string? When)> _unless = [];

    /// <summary>The names given what another is, unless a third is one the files say all of (<see cref="GiveUnless(string, string, string)"/>).</summary>
    private readonly List<(string Unless, string Name, string Value)> _unlessGiven = [];

    /// <summary>Of each name that is what reaches another, that other, and each name that is what reaches it where a third is defined.</summary>
    private readonly Dictionary<string, (string Name, List<(string When, string Key)> By)> _reached = new(names);

    /// <summary>What the names that begin alike are given together, where the rest of each is made of others' values.</summary>
    private readonly NameEnds _heads = new(tails: false);

    /// <summary>The same of those that end alike.</summary>
    private readonly NameEnds _tails = new(tails: true);

    /// <summary>
    /// The settling going on (<see cref="Settled"/>), told of each name defined, each value given and each name of what names
    /// alike are given together that is added while it goes on - so each that has gone through a name hears of what it gains,
    /// however that comes; none while none goes on.
    /// </summary>
    private Settled? _settling;

    /// <summary>How names are compared.</summary>
    private StringComparer Names { get; } = names;

    /// <summary>The name of what any name of the tree's files can be given, as whose it is cannot be told.</summary>
    private string Any => Key("any", string.Empty);

    /// <summary>The same of what each that is not plain can: a text with another character between two made of others' values names no other.</summary>
    private string AnyUnplain => Key("any", "unplain");

    /// <summary>Whether <paramref name="name"/> is one the files write, which a value of theirs can name.</summary>
    private static bool Nameable(string name) => !name.StartsWith(Mark);

    /// <summary>Whether a text is made of letters, digits and underscores alone, as the names of most files' variables are.</summary>
    private static bool IsPlain(string text) => Work.Each(text).All(character => char.IsLetterOrDigit(character) || character == '_');

    /// <summary>
    /// Whether a path a file of CMake's writes, <paramref name="written"/>, begins at a root: by a <c>/</c>, or by a drive's
    /// name - a character and a <c>:</c> -, each <c>\</c> a <c>/</c> as Windows parts names (<see cref="SpeltPath.WindowsForward"/>).
    /// The one owner of it, with <see cref="Climbs"/>: of a file a command runs (<see cref="Settled.Unread"/>), and of a
    /// directory an <c>add_subdirectory</c> enters (<see cref="CMakeFile"/>).
    /// </summary>
    /// <param name="written">The path, as written.</param>
    public static bool IsRooted(string written) => SpeltPath.WindowsForward(written) is ['/', ..] or [_, ':', ..];

    /// <summary>Whether a path a file of CMake's writes, <paramref name="written"/>, climbs: a name of it, parted as <see cref="IsRooted"/> parts them, is <c>..</c>.</summary>
    /// <param name="written">The path, as written.</param>
    public static bool Climbs(string written) => SpeltPath.WindowsForward(written).Split('/').Contains("..", StringComparer.Ordinal);

    /// <summary>
    /// Whether a path a file of CMake's writes after a value, <paramref name="written"/>, goes below where that value stands:
    /// a <c>/</c>, then names, one at least that is neither empty nor <c>.</c>, none <c>..</c> (<see cref="Climbs"/>), parted as
    /// <see cref="IsRooted"/> parts them.
    /// </summary>
    /// <param name="written">The path, as written after the value.</param>
    public static bool GoesBelow(string written)
        => SpeltPath.WindowsForward(written) is ['/', ..] forward && !Climbs(forward) && forward.Split('/').Any(name => name is not ("" or "."));

    /// <summary>
    /// Has an <c>add_subdirectory</c> be met whose source is <paramref name="place"/>'s value, then a path that goes below it
    /// (<see cref="GoesBelow"/>): it can enter the configured project's own top where that name can be other than a place it
    /// holds (<see cref="EntersAbove"/>).
    /// </summary>
    /// <param name="place">The name the source's value is, as read.</param>
    public void EntersBelow(string place) => _below.Add(place);

    /// <summary>
    /// Whether an <c>add_subdirectory</c> whose source goes below a name's value (<see cref="EntersBelow"/>) can enter the
    /// configured project's own top: where that name does not hold a place once every file is read (<see cref="Settled.Holds"/>
    /// - one not read in statement order, or let go of), so it can stand above the top. Settled once for them all.
    /// </summary>
    /// <param name="otherwise">Whether what no file writes gives a name a value too.</param>
    public bool EntersAbove(Func<string, bool> otherwise)
    {
        ArgumentNullException.ThrowIfNull(otherwise);

        if (_below.Count == 0)
        {
            return false;
        }

        var settled = Settled.Made(this, [], otherwise);

        return Work.Each(_below).Any(place => !settled.Holds(place));
    }

    /// <summary>The name something of the files' is known by here that is none they write: one of itself for each.</summary>
    /// <param name="what">What it is.</param>
    /// <param name="of">Of which name it is.</param>
    public string Key(string what, string of)
    {
        var known = $"{what}{Mark}{of}";

        if (!_keys.TryGetValue(known, out var key))
        {
            _keys[known] = key = $"{Mark}{_keys.Count}{Mark}";
        }

        return key;
    }

    /// <summary>A name of its own for something of the files' that has none.</summary>
    public string New() => Key("new", $"{_keys.Count}");

    /// <summary>Whether the files give <paramref name="name"/> a value, or say it is given none (<see cref="Define"/>).</summary>
    /// <param name="name">The name.</param>
    public bool Defines(string name) => _values.ContainsKey(name);

    /// <summary>Each value the files give <paramref name="name"/>, in order; none where they give it none.</summary>
    /// <param name="name">The name.</param>
    public IReadOnlyList<MadeValue> Of(string name) => _values.GetValueOrDefault(name) ?? [];

    /// <summary>Has <paramref name="name"/> be one the files say all of, though none gives it a value; answers whether it was not yet.</summary>
    /// <param name="name">The name.</param>
    public bool Define(string name)
    {
        Work.Step();

        if (!_values.TryAdd(name, []))
        {
            return false;
        }

        _settling?.Defined(name);
        return true;
    }

    /// <summary>Adds a value of <paramref name="name"/>.</summary>
    /// <param name="name">The name: one written, a <see cref="Key"/>, or what <see cref="Named"/> answers.</param>
    /// <param name="value">The value.</param>
    public void Give(string name, MadeValue value)
    {
        Define(name);
        _values[name].Add(value);
        _settling?.Gained(name, value);
    }

    /// <summary>Has <paramref name="name"/> be given a value nothing tells, unless the files define <paramref name="unless"/>, in whichever of them.</summary>
    /// <param name="unless">The name that, defined, says what is given instead.</param>
    /// <param name="name">The name given the value, as what it is made of.</param>
    /// <param name="when">As of <see cref="Named"/>.</param>
    public void GiveUnless(string unless, MadeText? name, string? when = null)
    {
        Work.Step();
        _unless.Add((unless, name, when));
    }

    /// <summary>
    /// Has <paramref name="name"/> be given what <paramref name="value"/> is, unless the files define <paramref name="unless"/>,
    /// in whichever of them: which is known only once every file is read, as <see cref="GiveUnless(string, MadeText?, string?)"/>
    /// knows it.
    /// </summary>
    /// <param name="unless">The name that, defined, says <paramref name="name"/> is given nothing of it.</param>
    /// <param name="name">The name given the value.</param>
    /// <param name="value">The name whose value it is given.</param>
    public void GiveUnless(string unless, string name, string value)
    {
        Define(name);
        _unlessGiven.Add((unless, name, value));
    }

    /// <summary>
    /// What reaches <paramref name="name"/> from the places that run in that of whoever calls them, as a name of its own: a
    /// place that holds the name for itself can be given it by each place it calls, whatever another place gives the name.
    /// Nothing, where no place does.
    /// </summary>
    /// <param name="name">The name, or what names alike are given together.</param>
    public string Reached(string name)
    {
        var key = Key(ReachedBy, name);

        _reached.TryAdd(key, (name, []));
        return key;
    }

    /// <summary>What is given to <paramref name="name"/>, and to each place that holds it for itself where the files define <paramref name="when"/>, as a name of its own; the name itself where that is none.</summary>
    private string Reaching(string name, string? when)
    {
        if (when is null)
        {
            return name;
        }

        var key = Key(when, name);

        if (Define(key))
        {
            var value = new MadeValue(MadeText.ValueOf(key));

            Give(name, value);

            // What a text's names are given reaches a place by what those alike are.
            if (_made.TryGetValue(name, out var made))
            {
                _made.Add(key, made);
                Give(Reaching(made.Among, when), value);
                return key;
            }

            if (_shared.TryGetValue(name, out var alike))
            {
                Share(key, alike);
            }

            _reached[Reached(name)].By.Add((when, key));
        }

        return key;
    }

    /// <summary>
    /// Has each name that begins as <paramref name="name"/> does, with <paramref name="after"/> after it, be given a value
    /// nothing tells beside those the files write for it, in capitals too: as what it writes, or begins by writing, or as each
    /// value of one name is, where it is that name's value alone - or what it writes and then that value, where it is that
    /// (<c>find_package(P${X})</c> begins <c>P</c> and each value of X, never every name beginning <c>P</c>), what it writes
    /// alone where that value can be anything. What begins otherwise is no name's beginning told here.
    /// </summary>
    /// <param name="name">What the names begin with, as what it is made of.</param>
    /// <param name="after">What follows it in each: nothing where <paramref name="name"/> writes its beginning alone.</param>
    /// <param name="when">As of <see cref="Named"/>.</param>
    public void GiveBegun(MadeText? name, string after, string? when = null)
    {
        if (name?.Only is { } by)
        {
            _beginning.Add((string.Empty, by, after, when));
            return;
        }

        if (name?.Terms is [{ Property: null, Literal: var head }, { Property: { } then }])
        {
            _beginning.Add((head, then, after, when));
            return;
        }

        foreach (var key in Begun(name, after))
        {
            Give(Reaching(key, when), new(null));
        }
    }

    /// <summary>What the names that begin as a text does, with another after it, are given together: as it is written, and in capitals.</summary>
    private IEnumerable<string> Begun(MadeText? name, string after)
    {
        if (name is not { Terms: [{ Property: null, Literal: var written }, ..] })
        {
            return [];
        }

        var begins = name.Terms.Count == 1 ? written + after : written;

        return new[] { begins, begins.ToUpperInvariant() }.Distinct(StringComparer.Ordinal).Select(begin => Headed(begin)).ToList();
    }

    /// <summary>What the names that begin as <paramref name="head"/> does are given together.</summary>
    private string Headed(string head)
    {
        var key = Key("headed", head);

        _heads.Add(head, key);
        Share(key, (head, false));
        return key;
    }

    /// <summary>
    /// Where the build system has given a name <paramref name="value"/> in <paramref name="file"/>, as a name of its own that
    /// a read is of while nothing of the file's statements can have taken it away (<see cref="Standing"/>) - CMake's
    /// <c>CMAKE_SOURCE_DIR</c> and the other places it sets on entering a directory, from its CMakeLists.txt's start, and its
    /// <c>PROJECT_SOURCE_DIR</c> after the <c>project()</c> of its directory, read in statement order (<see cref="CMakeFile"/>).
    /// One for each value given so.
    /// </summary>
    /// <param name="value">The value given.</param>
    /// <param name="file">The file's own name (<see cref="New"/>).</param>
    /// <param name="again">The name that, defined in whichever of the files, says that the file can run again, so that a watch met after a read in it can run before that too.</param>
    /// <param name="call">The call that gives it, which a text it runs of the tree's own can take it away in (<see cref="Calls"/>); none where it is given before any.</param>
    /// <param name="unless">The name that, defined in whichever of the files, says that it may never have been given; none where it was.</param>
    public string Set(MadeText value, string file, string again, int? call = null, string? unless = null)
    {
        var key = New();

        _standing[key] = new(value, new(call ?? _called.Count, _called.Count), null, file, _watching.Contains(file), _told.Count, unless, InRow: false, again);
        return key;
    }

    /// <summary>
    /// What a read of <paramref name="variable"/> is of here where it stands as <paramref name="set"/> says (<see cref="Set"/>,
    /// or a read before): a name of its own, given that value alone and whose value is never none where read - but where a
    /// text of the tree's own can have run since it was given (<see cref="Settled.Holds"/>), which is then of what the variable
    /// can be. The one maker of such a name, which gives it and holds it; one for each variable and each span of calls read across.
    /// </summary>
    /// <param name="set">The name the variable stands as, as the last read of it, or its <see cref="Set"/>, made it.</param>
    /// <param name="variable">The variable read.</param>
    public string Standing(string set, string variable)
    {
        var stood = _standing[set];

        // A read again of what one before was of, no call met since.
        if (stood.Variable is not null && stood.Calls.At == _called.Count)
        {
            return set;
        }

        var key = New();

        Give(key, new(stood.Value));
        _held.Add(key);
        _standing[key] = stood with { Calls = stood.Calls with { At = _called.Count }, Variable = variable };

        return key;
    }

    /// <summary>
    /// Has a call met where a name <see cref="Set"/> made can be read after be one that can run a text of the tree's own: the
    /// command <paramref name="command"/> stands for where the files define it, and each file the variables named
    /// <paramref name="including"/> say, where such a variable is found to name one as the values settle (<see cref="Settled"/>).
    /// </summary>
    /// <param name="command">The command's key; none where the call runs no command of its own.</param>
    /// <param name="including">The variables that name files the call includes.</param>
    /// <returns>Where the call stands among those met (<see cref="Set"/>'s call).</returns>
    public int Calls(string? command, IReadOnlyList<RunsFiles> including)
    {
        Work.Step();
        _called.Add((command, including));

        return _called.Count - 1;
    }

    /// <summary>Has a <c>set</c> or a <c>list</c> be met in a row of them; answers where it stands among those of every row.</summary>
    /// <param name="command">Its command's key, which runs the tree's own where the files define it (<c>macro(_list)</c>).</param>
    public int InRow(string command)
    {
        Work.Step();
        _rows.Add((command, []));

        return _rows.Count - 1;
    }

    /// <summary>
    /// What a <c>set</c> or a <c>list</c> in a row reads of <paramref name="variable"/>, which one before it in the row left as
    /// <paramref name="value"/> holds: a name of its own, of that alone - but where a text of the tree's own can have run
    /// between, or at either, as of a word one tells (<see cref="Tells"/>), which is then of what the variable can be too, for
    /// that text can have given it any of those. Decided once every file is read, where a read across a call is
    /// (<see cref="Settled"/>' release).
    /// </summary>
    /// <param name="value">The name that holds what it was left.</param>
    /// <param name="variable">The variable.</param>
    /// <param name="from">Where the one that left it so stands among those met in rows (<see cref="InRow"/>).</param>
    /// <param name="file">The file's own name (<see cref="New"/>).</param>
    /// <param name="again">The name that, defined in whichever of the files, says that what follows the read in the file can run before it too.</param>
    public string Left(string value, string variable, int from, string file, string again)
    {
        var key = New();
        var text = MadeText.ValueOf(value);

        Give(key, new(text));
        _standing[key] = new(text, new(from, _rows.Count), variable, file, _watching.Contains(file), _told.Count, null, InRow: true, again);

        return key;
    }

    /// <summary>
    /// Has a call be met in <paramref name="file"/> a word of which the <c>set</c> at <paramref name="from"/> tells, asked before
    /// what it runs is read; answers what its read is of: told where no text of the tree's own can have run between, and not
    /// told where one can - where the tree defines a command of the name of one met in a row from there on, that <c>set</c>
    /// among them, or may define any, or where a variable is watched whose command can run at each: by a watch met in the file
    /// before it, one after it where that can run before it too - in a loop, a function or a macro, or in a file that can run
    /// more than once, as any that is included can (<paramref name="again"/>) -, or one in another file - never by
    /// one the call itself begins. Decided once every file is read, with what lets go of a read
    /// across a call (<see cref="Settled"/>' release), for one such call can then run what nothing here reads: define any
    /// command, and watch any variable.
    /// </summary>
    /// <param name="from">Where that <c>set</c> stands among those met in rows (<see cref="InRow"/>).</param>
    /// <param name="file">The file's own name (<see cref="New"/>).</param>
    /// <param name="again">The name that, defined in whichever of the files, says that what follows the call in the file can run before it too.</param>
    public MadeText Tells(int from, string file, string again)
    {
        Work.Step();
        Define(Told);
        _told.Add((new(from, _rows.Count), file, _watching.Contains(file), again));

        return MadeText.ValueOf(Told);
    }

    /// <summary>What the read of each call one of whose words a <c>set</c> tells is of: one for them all, as one let go of lets each go.</summary>
    private string Told => Key("told", "by a row");

    /// <summary>Has a command of CMake's, wherever it runs, run the files the values of <paramref name="files"/> name (<see cref="GiveOfUnread"/>).</summary>
    /// <param name="files">The variables that name them.</param>
    /// <param name="when">Whose place what such a file gives a variable reaches, as of <see cref="Named"/>.</param>
    public void Runs(IReadOnlyList<RunsFiles> files, string? when)
    {
        foreach (var one in Work.Each(files))
        {
            _running.Add((one, when));
        }
    }

    /// <summary>
    /// Whether a file a command of CMake's runs (<see cref="Runs"/>) can be one <paramref name="can"/> accepts the name of, by
    /// all that a variable that names such a file can be (<see cref="Settled.RunsAny"/>).
    /// </summary>
    /// <param name="can">Whether a file's name, as what it is made of, can be one's: none where nothing tells it.</param>
    /// <param name="otherwise">Whether what no file writes gives a name a value too.</param>
    public bool RunsAny(Func<MadeText?, bool> can, Func<string, bool> otherwise)
    {
        ArgumentNullException.ThrowIfNull(can);
        ArgumentNullException.ThrowIfNull(otherwise);

        return _running.Count > 0 && Settled.Made(this, [], otherwise).RunsAny(can);
    }

    /// <summary>
    /// Has <paramref name="name"/> stand for a directory of the tree, whichever it is: never none where read
    /// (<see cref="Settled.Holds"/>), and a file named from it the tree's (<see cref="GiveOfUnread"/>).
    /// </summary>
    /// <param name="name">The name, given that directory's path.</param>
    public void InTree(string name)
    {
        _inTree.Add(name);
        _held.Add(name);
    }

    /// <summary>Has <paramref name="name"/> stand for how a path from a root begins: by a <c>/</c> or a drive, as no variable that names a file CMake runs does.</summary>
    /// <param name="name">The name.</param>
    public void Rooted(string name) => _rooted.Add(name);

    /// <summary>
    /// Where a file a command of CMake's runs (<see cref="Runs"/>) is, or can be, none of those read (<see cref="Settled.Unread"/>),
    /// has any variable be given a value nothing tells, as that file's text can give any one: so a read of one is said as a
    /// read that is not told, never told by the tree's values alone. Answers whether one is.
    /// </summary>
    /// <param name="files">Each file read, from the tree's root.</param>
    /// <param name="whole">The same, whole, of those whose place is told.</param>
    /// <param name="otherwise">Whether what no file writes gives a name a value too.</param>
    public bool GiveOfUnread(IReadOnlyCollection<string> files, IEnumerable<string> whole, Func<string, bool> otherwise)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(whole);
        ArgumentNullException.ThrowIfNull(otherwise);

        if (_running.Count == 0)
        {
            return false;
        }

        var unread = Settled.Made(this, [], otherwise).Unread(files, whole);

        foreach (var when in unread)
        {
            Give(Named(null, when: when), new(null));
        }

        return unread.Count > 0;
    }

    /// <summary>
    /// Has a watch of a variable be met in <paramref name="file"/>: from then on, and in every other file, which can be read
    /// after it, a read can run the tree's own text (<see cref="Settled.Holds"/>).
    /// </summary>
    /// <param name="file">The file's own name.</param>
    public void Watches(string file) => _watching.Add(file);

    /// <summary>
    /// Has the tree define a command by a name no reading tells (<see cref="_anyCommand"/>): from then on every call met can
    /// run a text of its own, as a call of a command it defines does (<see cref="Calls"/>, <see cref="Settled"/>' release).
    /// </summary>
    public void DefinesAnyCommand() => _anyCommand = true;

    /// <summary>Has <paramref name="name"/> hold a list, so a text it stands in can begin, or end, with any item of it.</summary>
    /// <param name="name">The name.</param>
    public void List(string name) => _lists.Add(name);

    /// <summary>
    /// What is given to the name <paramref name="name"/> comes to, as a name of its own: the one it is where it is written;
    /// what every value of one name is given together, where it is that name's value alone; what each name beginning, or
    /// ending, as it does can be given, where the rest of it is made; and what any can, where it cannot be told at all.
    /// </summary>
    /// <param name="name">The name, as what it is made of.</param>
    /// <param name="whole">Whether every name that begins as it does is one it comes to, so that one given nothing else is told.</param>
    /// <param name="when">
    /// The name that, defined in whichever of the files, says what gives it the value runs in the place of whoever calls it,
    /// so that each place that holds the name for itself can be given the value too (<see cref="Reached"/>); none where no
    /// such place can be.
    /// </param>
    public string Named(MadeText? name, bool whole = false, string? when = null)
    {
        if (name?.Only is { } by)
        {
            _naming.Add((by, when));
            return ByValuesOf(by, when);
        }

        var named = Alike(name);

        if (whole && name is { Text: null, Terms: [{ Property: null }, ..] })
        {
            Define(Key(Each, _made[named].Among));
        }

        return Reaching(named, when);
    }

    /// <summary>What every value of the name <paramref name="by"/> is given together, by what reaches the place <paramref name="when"/> says.</summary>
    private string ByValuesOf(string by, string? when) => Key(GivenBy + when, by);

    /// <summary>
    /// What the names a text comes to are given together, where it is no one name's value alone: that text, where it is
    /// written; else a name of its own for each text, which what those that begin, or end, as it does are given together is
    /// given - so what reads a name that can be one is given it by that, and what asks which names it can be, by its text
    /// (<see cref="_made"/>).
    /// </summary>
    private string Alike(MadeText? name)
    {
        if (name is null)
        {
            Share(Any, null);
            return Any;
        }

        if (name.Text is { } written)
        {
            return written;
        }

        var ((head, first), (tail, last)) = (name.Terms[0], name.Terms[^1]);

        if (first is null)
        {
            return Made(name, Headed(head));
        }

        if (last is not null)
        {
            var any = name.Terms.All(term => IsPlain(term.Literal)) ? Any : AnyUnplain;

            Share(any, null);
            return Made(name, any);
        }

        var ended = Key("ended", tail);

        _tails.Add(tail, ended);
        Share(ended, (tail, true));
        return Made(name, ended);
    }

    /// <summary>Has <paramref name="key"/> name what names alike are given together, as <paramref name="alike"/> says, where it did not yet (<see cref="_shared"/>).</summary>
    private void Share(string key, (string End, bool Tails)? alike)
    {
        if (_shared.TryAdd(key, alike))
        {
            _settling?.Shared(key);
        }
    }

    /// <summary>What the names <paramref name="name"/> comes to are given, as a name of its own that <paramref name="among"/>, what those alike are, is given.</summary>
    private string Made(MadeText name, string among)
    {
        var key = Key("made", string.Concat(name.Terms.Select(term => $"{term.Literal}{Mark}{term.Property}{Mark}")));

        if (_made.TryAdd(key, (name, among)))
        {
            Define(key);
            Give(among, new(MadeText.ValueOf(key)));
        }

        return key;
    }

    /// <summary>
    /// What the value of the name <paramref name="name"/> comes to is made of: that name where it is written, each value of
    /// each name it can be where it is another name's value alone; none where it is any other text, whose name cannot be told.
    /// </summary>
    /// <param name="name">The name, as what it is made of.</param>
    public MadeText? Read(MadeText? name)
    {
        if (name?.Text is { } written)
        {
            return MadeText.ValueOf(written);
        }

        if (name?.Only is not { } by)
        {
            return null;
        }

        _reading.Add(by);
        return MadeText.ValueOf(Key(ReadBy, by));
    }

    /// <summary>
    /// Gives <paramref name="name"/> each item of the list <paramref name="list"/> holds (<see cref="MadeText.Items"/>), by
    /// every value the files, and the environment, give it and each name those are made of, each gone through once: none where
    /// nothing gives it one, and what nothing tells where that is so of one of them.
    /// </summary>
    /// <param name="name">The name given them.</param>
    /// <param name="list">The name that holds the list.</param>
    /// <param name="environment">Each value the environment gives a name.</param>
    /// <param name="otherwise">Whether what no file writes gives a name a value too.</param>
    public void GiveItems(string name, string list, Func<string, IEnumerable<string>> environment, Func<string, bool> otherwise)
    {
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(otherwise);

        const string ItemOf = "item of";

        var open = new Queue<string>([list]);
        var gone = new HashSet<string>(open, Names);

        Give(name, new(MadeText.ValueOf(Key(ItemOf, list)), Whole: false));

        while (open.TryDequeue(out var of))
        {
            var items = Key(ItemOf, of);

            Define(items);

            if (otherwise(of) || (!Defines(of) && !Names.Equals(of, list)))
            {
                Give(items, new(null));
            }

            foreach (var text in environment(of).Select(MadeText.Writes).Concat((_values.GetValueOrDefault(of) ?? []).Select(value => value.Text)))
            {
                if (text is null)
                {
                    Give(items, new(null));
                    continue;
                }

                var count = 0;

                foreach (var item in text.Items())
                {
                    Give(items, new(new([.. item.Terms.Select(term => term.Property is { } held ? (string.Empty, Key(ItemOf, held)) : term)])));
                    count++;

                    foreach (var held in item.Properties.Where(held => gone.Add(held!)))
                    {
                        open.Enqueue(held!);
                    }
                }

                if (count > 1)
                {
                    List(items);
                }
            }
        }
    }

    /// <summary>What each name can come to, every file read.</summary>
    /// <param name="reads">The texts asked of.</param>
    /// <param name="otherwise">Whether what no file writes gives a name a value too, so that it is not told.</param>
    public Settled Settle(IEnumerable<MadeText> reads, Func<string, bool> otherwise) => Settled.Made(this, reads, otherwise);

    /// <summary>
    /// What each name of a tree's files can come to, every file read: settled once, in one propagation (<see cref="Settle"/>) -
    /// what is given to the names others' values are (<see cref="Name"/>), and to those that begin as one does
    /// (<see cref="Begin"/>), what is read by them (<see cref="ReadThrough"/>), which variables that name files a call includes
    /// can name one (<see cref="Naming"/>), and the places CMake set that such a file, run at that call, lets go of
    /// (<see cref="Run"/>) - each step told of every value a name gains, wherever from, once it has gone through that name
    /// (<see cref="Gaining"/>), and each name gaining each value once (<see cref="Link(string, MadeText)"/>), so nothing is
    /// settled again and a step whose own output feeds what it goes through ends. Its work is linear in what the files write,
    /// but for the places let go of as calls are found to run, which is n log n in those places and calls
    /// (<see cref="SpansAcross"/>): an exception to the linear rule the owner named, as npm's starts one below another are.
    /// </summary>
    internal sealed partial class Settled
    {
        /// <summary>What the files give.</summary>
        private readonly MadeValues _of;

        /// <summary>What each name is given besides, by those that name it by others' values.</summary>
        private readonly Dictionary<string, List<MadeValue>> _links;

        /// <summary>Of each name given by others' values, what it is given so: each text by its spelling, and one nothing tells as none (<see cref="Link(string, MadeText)"/>).</summary>
        private readonly Dictionary<string, HashSet<MadeText?>> _linkedAs;

        /// <summary>The names asked of that cannot be told.</summary>
        private readonly HashSet<string> _untold;

        /// <summary>The names that can hold a list of more than one item.</summary>
        private readonly HashSet<string> _lists;

        /// <summary>Whether what no file writes gives a name a value too.</summary>
        private readonly Func<string, bool> _otherwise;

        /// <summary>
        /// The names <see cref="MadeValues.Standing"/> and <see cref="MadeValues.Left"/> made that a text of the tree's own can
        /// have run before a read of: where a watch of a variable was met in the file before its value was given, or in any
        /// other file, or after it where that runs before it too; or where a call read across, or a command of a row, runs one
        /// (<see cref="MadeValues.Calls"/>, <see cref="MadeValues.InRow"/>) - and those that may never have been given there
        /// (<see cref="MadeValues.Set"/>'s unless). Each is not held, and is of what the variable it stands for can be too,
        /// wherever its values are gone through (<see cref="Written"/>): let go of before the values settle, or, at a call that
        /// includes a file, as that file is found while they do (<see cref="Run"/>).
        /// </summary>
        private readonly HashSet<string> _released;

        /// <summary>The files a watch of a variable can have been met in: each one was, and each that holds a call of a word let go of, which can watch any.</summary>
        private readonly HashSet<string> _watching;

        /// <summary>Of each file, where the first call of a word let go of stands: it can watch a variable from there on.</summary>
        private readonly Dictionary<string, int> _first = new(StringComparer.Ordinal);

        /// <summary>Whether the tree may define a command of any name: by one nothing tells, or by a call of a word let go of.</summary>
        private bool _anyCommand;

        /// <summary>The names whose values are themselves names something is given to, gone through, each with whose place that reaches (<see cref="Name"/>).</summary>
        private readonly HashSet<(string By, string? When)> _named = [];

        /// <summary>Of those, each whose values any name's can be, given to any name so (<see cref="Close"/>).</summary>
        private readonly HashSet<(string By, string? When)> _closed = [];

        /// <summary>Of those, each that is so once any name can be given what one gone through is (<see cref="AnyNamed"/>).</summary>
        private readonly List<(string By, string? When)> _awaitingAny = [];

        /// <summary>Of those, each that is so once what reaches any name can be (<see cref="ReachedNamed"/>).</summary>
        private readonly List<(string By, string? When)> _awaitingReached = [];

        /// <summary>Whether any name can be given what one gone through is: any name is given something, or one gone through is given by others' values.</summary>
        private bool _anyNamed;

        /// <summary>Whether what reaches any name can be given what one gone through is (<see cref="Close"/>).</summary>
        private bool _reachedNamed;

        /// <summary>Whether one gone through can name what reaches a place, so that what reaches any name can be given it once any name can.</summary>
        private bool _reachedOnAny;

        /// <summary>Whether what any name, and what reaches any name, is given is watched for (<see cref="Close"/>).</summary>
        private bool _closing;

        /// <summary>The names that begin as another's value does, gone through, each with what is written before and after it (<see cref="Begin"/>).</summary>
        private readonly HashSet<(string Head, string By, string After, string? When)> _begun = [];

        /// <summary>The names whose values are themselves names that are read, gone through (<see cref="ReadThrough"/>).</summary>
        private readonly HashSet<string> _read;

        /// <summary>What is read by those, of each given a value nothing tells (<see cref="ReadThrough"/>).</summary>
        private readonly HashSet<string> _readUntold;

        /// <summary>Of each call, whether it runs a text of the tree's own: one of a command the tree defines, or one that includes a file found (<see cref="Run"/>).</summary>
        private bool[] _ran = [];

        /// <summary>Of each variable that names files a call includes, those calls, by their place (<see cref="Run"/>); none till a file is found.</summary>
        private Dictionary<RunsFiles, List<int>>? _callsOf;

        /// <summary>The spans of calls the places not let go of before the values settle are read across (<see cref="Run"/>); none till a file is found.</summary>
        private SpansAcross? _spans;

        /// <summary>What each name <paramref name="reads"/> are made of can come to, settled once (<see cref="Settled"/>).</summary>
        /// <param name="of">What the files give.</param>
        /// <param name="reads">The texts asked of.</param>
        /// <param name="otherwise">Whether what no file writes gives a name a value too.</param>
        public static Settled Made(MadeValues of, IEnumerable<MadeText> reads, Func<string, bool> otherwise) => new(of, reads, otherwise);

        /// <summary>What each name <paramref name="reads"/> are made of can come to, as <see cref="Made"/> settles it.</summary>
        /// <param name="of">What the files give.</param>
        /// <param name="reads">The texts asked of.</param>
        /// <param name="otherwise">Whether what no file writes gives a name a value too.</param>
        private Settled(MadeValues of, IEnumerable<MadeText> reads, Func<string, bool> otherwise)
        {
            ArgumentNullException.ThrowIfNull(of);
            ArgumentNullException.ThrowIfNull(reads);
            ArgumentNullException.ThrowIfNull(otherwise);

            _of = of;
            _links = new(of.Names);
            _linkedAs = new(of.Names);
            _untold = new(of.Names);
            _lists = new(of._lists, of.Names);
            _otherwise = otherwise;
            _released = new(of.Names);
            _watching = [.. of._watching];
            _anyCommand = of._anyCommand;
            _read = new(of.Names);
            _readUntold = new(of.Names);
            _logs = new(of.Names);
            _endsOf = new(of.Names);
            _heldOf = new(of.Names);
            _anyOf = new(of.Names);
            _gives = new(of.Names);
            _letGo = new(of.Names);

            foreach (var (unless, name, when) in of._unless)
            {
                if (!of.Defines(unless))
                {
                    Link(of.Named(name, when: when), null);
                }
            }

            foreach (var (unless, name, value) in of._unlessGiven)
            {
                if (!of.Defines(unless))
                {
                    Link(name, MadeText.ValueOf(value));
                }
            }

            // What lets go of a row is told by no link, nor is what lets go of a place at a call of a command the tree defines,
            // and what either is of can be a name, so those are let go of first; a place a call that includes a file lets go
            // of, as that file is found to be one, while the values settle (Run).
            ReleaseRows();
            ReleasePlaces();
            Settle();
            Tell(reads);
        }

        /// <summary>
        /// Lets go of each value a <c>set</c> or a <c>list</c> in a row left a variable that is read across a text of the tree's
        /// own by one after it (<see cref="MadeValues.Left"/>), and of each word of a call told by a <c>set</c> one can have run
        /// after (<see cref="MadeValues.Tells"/>). A word let go of can be any, so its call can define any command and watch any
        /// variable: each other word told goes with it, what any row left where one of its commands runs between, and a place
        /// read across any call (<see cref="ReleasePlaces"/>). Each call gone through once: the last before each that runs one,
        /// so a read across a span is told by its end alone.
        /// </summary>
        private void ReleaseRows()
        {
            var rows = Runs(_of._rows, _anyCommand);

            if (Work.Each(_of._told).Any(word => Watched(word.File, word.Watched, word.Again) || Across(rows, word.Calls)))
            {
                Link(_of.Told, null);
                _anyCommand = true;
                rows = Runs(_of._rows, any: true);

                foreach (var (at, word) in _of._told.Index())
                {
                    Work.Step();
                    _watching.Add(word.File);
                    _first.TryAdd(word.File, at);
                }
            }

            Release(inRow: true, rows);
        }

        /// <summary>
        /// Lets go of each place CMake set that may never have been set there, that a watch can have run before a read of, or that
        /// is read across a call of a command the tree defines (<see cref="MadeValues.Standing"/>); one read across a call that
        /// includes a file is let go of as the variable that names it is found to name one (<see cref="Run"/>).
        /// </summary>
        private void ReleasePlaces()
        {
            var runs = Runs(_of._called, _anyCommand);

            _ran = [.. runs.Index().Select(run => run.Item == run.Index)];
            Release(inRow: false, runs);
        }

        /// <summary>
        /// Has <paramref name="file"/>, a variable that names files a call includes, be found to name one while the values settle
        /// (<see cref="Naming"/>): each call that includes it runs a text of the tree's own, and lets go of each place read across
        /// it that is not let go of yet - asked of the spans those are read across (<see cref="SpansAcross"/>), each call once and
        /// each place once, in steps that grow as the logarithm of them: the one step of the settling that is not linear.
        /// </summary>
        /// <param name="file">The variable found.</param>
        private void Run(RunsFiles file)
        {
            if (_callsOf is null)
            {
                _callsOf = [];

                foreach (var (at, (_, including)) in _of._called.Index())
                {
                    Work.Step();

                    foreach (var one in including)
                    {
                        (_callsOf.TryGetValue(one, out var calls) ? calls : _callsOf[one] = []).Add(at);
                    }
                }
            }

            foreach (var call in Work.Each(_callsOf.GetValueOrDefault(file) ?? []))
            {
                if (!_ran[call])
                {
                    _ran[call] = true;
                    (_spans ??= Spans()).Across(call, LetGo);
                }
            }
        }

        /// <summary>The spans of calls the places not let go of yet are read across, each to before its read (<see cref="SpansAcross"/>): of those <see cref="ToLetGo"/> names.</summary>
        private SpansAcross Spans() => new([.. ToLetGo(inRow: false).Select(stood => (stood.Key, stood.Value.Calls))], _of._called.Count);

        /// <summary>
        /// The names made for a read that stands for a variable and is not let go of yet (<see cref="MadeValues.Standing"/>,
        /// <see cref="MadeValues.Left"/>): what a row left a variable where <paramref name="inRow"/>, else the places CMake set -
        /// the one choice of what can be let go of, before the values settle (<see cref="Release"/>) and as they do (<see cref="Spans"/>).
        /// </summary>
        /// <param name="inRow">Whether those are what a row left a variable; else the places CMake set.</param>
        private IEnumerable<KeyValuePair<string, Stood>> ToLetGo(bool inRow)
            => Work.Each(_of._standing).Where(stood => stood.Value.InRow == inRow && stood.Value.Variable is not null && !_released.Contains(stood.Key));

        /// <summary>
        /// Lets go of each name <see cref="ToLetGo"/> names that is read across one of <paramref name="runs"/>, or where a watch
        /// can have run, or that may never have been given: what is let go of before the values settle; a place read across a
        /// call that includes a file is let go of as they do, as that file is found (<see cref="Run"/>), by the same span
        /// (<see cref="CallSpan.Holds"/>).
        /// </summary>
        /// <param name="inRow">Whether those are what a row left a variable; else the places CMake set.</param>
        /// <param name="runs">Of each call, the last up to it that runs a text of the tree's own.</param>
        private void Release(bool inRow, int[] runs)
        {
            foreach (var (key, stood) in ToLetGo(inRow))
            {
                if (Watched(stood.File, stood.Watched || (_first.TryGetValue(stood.File, out var unread) && unread < stood.Told), stood.Again)
                    || (stood.Unless is { } unless && _of.Defines(unless))
                    || Across(runs, stood.Calls))
                {
                    _released.Add(key);
                }
            }
        }

        /// <summary>
        /// Whether a watch can have run at a read: one met in the file before, one anywhere in it where what follows runs before
        /// too, or one in another file, which can be read before this one.
        /// </summary>
        private bool Watched(string file, bool before, string again)
            => before || (_watching.Contains(file) ? _watching.Count > 1 || _of.Defines(again) : _watching.Count > 0);

        /// <summary>Whether a call <paramref name="calls"/> stands across runs a text of the tree's own: the last before its read that runs one (<see cref="CallSpan.Holds"/>).</summary>
        private static bool Across(int[] runs, CallSpan calls) => calls.Last is { } last && calls.Holds(runs[last]);

        /// <summary>
        /// Of each of <paramref name="calls"/>, the last up to it that runs a text of the tree's own, by its place, -1 where none
        /// does: a call of a command the tree defines. A call that includes a file runs one once that file is found (<see cref="Run"/>).
        /// </summary>
        /// <param name="calls">The calls, in reading order.</param>
        /// <param name="any">Whether the tree may define a command of any name.</param>
        private int[] Runs(List<(string? Command, IReadOnlyList<RunsFiles> Including)> calls, bool any)
        {
            var runs = new int[calls.Count];
            var last = -1;

            foreach (var (at, (command, _)) in calls.Index())
            {
                Work.Step();

                if (command is not null && (any || _of.Defines(command)))
                {
                    last = at;
                }

                runs[at] = last;
            }

            return runs;
        }

        /// <summary>How names are compared.</summary>
        public StringComparer Names => _of.Names;

        /// <summary>Whether what <paramref name="text"/> comes to can be told: each name it is made of, by the files' values alone.</summary>
        /// <param name="text">A text asked of.</param>
        public bool Told(MadeText text) => !text.Properties.Any(property => _untold.Contains(property!));

        /// <summary>Whether <paramref name="name"/> can hold a list of more than one item.</summary>
        /// <param name="name">The name.</param>
        public bool Lists(string name) => _lists.Contains(name);

        /// <summary>
        /// Whether <paramref name="name"/> is a name whose value is never none where read (<see cref="MadeValues.Standing"/>: a
        /// read of a place CMake sets on entering a directory, or of where a project stands, each read in statement order, no
        /// text of the tree's own run before it - <see cref="_released"/>), so a read of it is of what it is given alone.
        /// </summary>
        /// <param name="name">The name.</param>
        public bool Holds(string name) => _of._held.Contains(name) && !_released.Contains(name);

        /// <summary>
        /// Each value <paramref name="name"/> can be given: those the files write for it, or for each name that begins or ends
        /// as it does; those given to the names another's values are, where it can be one; and those given to any name at all,
        /// but where it is one the files did not write, which none of them names.
        /// </summary>
        /// <param name="name">The name.</param>
        public IEnumerable<MadeValue> Of(string name) => Written(name).Concat(GivenBesides(name));

        /// <summary>
        /// What <paramref name="name"/> is given beside what the files write for it (<see cref="Of"/>): what the names another's
        /// values are give it, and each that begins, or ends, as it does, the files writing none of that one; and what any name
        /// is given, where it is one a value can name.
        /// </summary>
        private IEnumerable<MadeValue> GivenBesides(string name)
            => (_links.GetValueOrDefault(name) ?? [])
                .Concat(Ends(name).Where(key => !Writes(key) && _links.ContainsKey(key)).Select(key => new MadeValue(MadeText.ValueOf(key))))
                .Concat(OfAny(name) is { } any && Gives(any) ? [new MadeValue(MadeText.ValueOf(any))] : []);

        /// <summary>
        /// What the files write for <paramref name="name"/>: its own values; those that reach it; those given to each name that
        /// begins, or ends, as it does; what the places that hold it for themselves give it (<see cref="Held"/>), which alone
        /// tells it where it is given nothing itself; and, where it is one let go of (<see cref="_released"/>), what the
        /// variable it stands for is.
        /// </summary>
        private IEnumerable<MadeValue> Written(string name)
        {
            var held = _of.Key(Held, name);

            return (_of._values.GetValueOrDefault(name) ?? [])
                .Concat(Arriving(name).Concat(Ends(name).Where(Writes)).Select(key => new MadeValue(MadeText.ValueOf(key))))
                .Concat(_of.Defines(held) ? [new MadeValue(MadeText.ValueOf(held), Tells: !Itself(name))] : [])
                .Concat(_released.Contains(name) ? [new MadeValue(MadeText.ValueOf(_of._standing[name].Variable!))] : []);
        }

        /// <summary>What <paramref name="name"/> is what reaches (<see cref="MadeValues.Reached"/>); none where it is any other name.</summary>
        private string? Whose(string name) => _of._reached.TryGetValue(name, out var reached) ? reached.Name : null;

        /// <summary>What the files write for what reaches a name, where <paramref name="name"/> is that: each that does, as the files say.</summary>
        private IEnumerable<string> Arriving(string name)
            => _of._reached.TryGetValue(name, out var reached) ? reached.By.Where(by => _of.Defines(by.When)).Select(by => by.Key) : [];

        /// <summary>What any name at all is given, where <paramref name="name"/> is one a value can name; what of it reaches one, where that is what reaches such a name; none where it is neither.</summary>
        private string? OfAny(string name) => Whose(name) is { } reached ? Nameable(reached) ? _of.Reached(_of.Any) : null : Nameable(name) ? _of.Any : null;

        /// <summary>Whether the files give <paramref name="name"/> something as the name it is.</summary>
        private bool Writes(string name) => _of.Defines(name) || Arriving(name).Any();

        /// <summary>Whether something is given to <paramref name="name"/> by itself.</summary>
        private bool Gives(string name) => Writes(name) || _links.ContainsKey(name);

        /// <summary>Whether <paramref name="name"/> is given a value as the name it is, or as each that begins as it does is.</summary>
        private bool Itself(string name) => Gives(name) || Ends(name).Any(key => _of.Defines(_of.Key(Each, key)));

        /// <summary>Whether the files say anything of what <paramref name="name"/> is: what reaches a name is all that does, and can be nothing.</summary>
        private bool Says(string name) => Itself(name) || _of.Defines(_of.Key(Held, name)) || Whose(name) is not null;

        /// <summary>Whether what the files say of <paramref name="name"/> is not all it is: nothing, or what something else gives it a value beside.</summary>
        private bool Beyond(string name) => !Says(name) || _otherwise(name);

        /// <summary>Whether <paramref name="name"/> is given a value by another's.</summary>
        private bool Linked(string name) => _links.ContainsKey(name) || Ends(name).Any(_links.ContainsKey);

        /// <summary>What the names that begin, or end, as <paramref name="name"/> does are given together, and what those that are not plain are, where it is none.</summary>
        private IEnumerable<string> Ends(string name)
            => Whose(name) is { } reached ? Ends(reached).Select(_of.Reached)
                : Nameable(name) ? _of._heads.Of(name).Concat(_of._tails.Of(name)).Concat(IsPlain(name) ? [] : [_of.AnyUnplain])
                : [];

        /// <summary>
        /// Gives <paramref name="name"/> a value beside those the files write for it, where it was not given it yet - a value
        /// nothing tells once, a text once by its spelling (<see cref="MadeText.Spelling"/>) -; each that has gone through it is
        /// told (<see cref="LinkedTo"/>). So no step whose own output feeds what it goes through - a name begun as its own head
        /// is, <c>find_package(Qt${QT_VERSION_MAJOR})</c> after <c>find_package(QT ...)</c> - hands anything on again, and the
        /// values settle.
        /// </summary>
        private void Link(string name, MadeText? value)
        {
            Work.Step();

            if (!(_linkedAs.TryGetValue(name, out var spelt) ? spelt : _linkedAs[name] = new(MadeText.Spelling)).Add(value))
            {
                return;
            }

            var first = !_links.TryGetValue(name, out var values);

            if (first)
            {
                _links[name] = values = [];
            }

            var linked = new MadeValue(value);

            values!.Add(linked);
            LinkedTo(name, linked);

            if (first)
            {
                FirstLinked(name);
            }

            // What those alike are given together is given it, by the name of its own.
            if (_of._made.TryGetValue(name, out var made))
            {
                Linking(made.Among);
            }
        }

        /// <summary>Has <paramref name="name"/> be given by others' values, where it was not yet, though nothing is given it now.</summary>
        private void Linking(string name)
        {
            if (_links.TryAdd(name, []))
            {
                FirstLinked(name);
            }
        }

        /// <summary>Gives <paramref name="name"/> a value beside those the files write for it, and what reaches it too, where the files define <paramref name="when"/>.</summary>
        private void Link(string name, MadeText? value, string? when)
        {
            Link(name, value);

            if (when is not null && _of.Defines(when))
            {
                Link(_of.Reached(_of._made.TryGetValue(name, out var made) ? made.Among : name), value);
            }
        }

        /// <summary>
        /// Gives each name the values of <paramref name="next"/>'s name are what is given by them, now and as that name gains more
        /// (<see cref="Gaining"/>), each of those names gone through once: a value that is one name's value alone names what that
        /// one's do. Where the files do not say all such a name is (<see cref="Beyond"/>), what it gives is any name's; and where
        /// its own values are given by others', which names it can be is not told either (<see cref="Close"/>).
        /// </summary>
        /// <param name="next">The name whose values are names, and whose place what is given them reaches.</param>
        private void Name((string By, string? When) next)
        {
            var given = MadeText.ValueOf(_of.ByValuesOf(next.By, next.When));

            // Taken as they stand: what a made name is given is given to those alike, whose values these can be.
            foreach (var value in Work.Each(Gaining(next.By, written: true, Step.Named, value => NameBy(next, given, value))))
            {
                NameBy(next, given, value);
            }

            if (Beyond(next.By))
            {
                Link(_of.Any, given, next.When);
            }

            Then(Step.Closing, () => Close(next));
        }

        /// <summary>Gives the name <paramref name="value"/> is, or each it goes on to, what <paramref name="next"/>'s name gives (<see cref="Name"/>).</summary>
        private void NameBy((string By, string? When) next, MadeText given, MadeValue value)
        {
            if (value.Text?.Only is not { } through)
            {
                Link(_of.Alike(value.Text), given, next.When);
                return;
            }

            Link(_of.ByValuesOf(through, next.When), given);

            var on = (through, next.When);

            if (_named.Add(on))
            {
                Then(Step.Named, () => Name(on));
            }
        }

        /// <summary>
        /// Gives any name what <paramref name="next"/>'s name gives (<see cref="Name"/>), once it can be any name: where its own
        /// values are given by others' (<see cref="Linked(string)"/>); else, a name a value can name, once any name is given
        /// something or one gone through is given so; and one that reaches a place, once what reaches any name can be - which
        /// it can where that is given something, or one gone through names what reaches a place and is given by others', or
        /// can be any name. Each told once it is so, whatever makes it so after.
        /// </summary>
        /// <param name="next">The name whose values are names, and whose place what is given them reaches.</param>
        private void Close((string By, string? When) next)
        {
            var reaching = _of.Reached(_of.Any);

            if (!_closing)
            {
                _closing = true;
                WhenGives(_of.Any, Step.Closing, AnyNamed);
                WhenGives(reaching, Step.Closing, ReachedNamed);
            }

            var reaches = next.When is { } when && _of.Defines(when);

            LogOf(next.By).Linked.When(Step.Closing, () =>
            {
                Fire(next);
                AnyNamed();

                if (reaches)
                {
                    ReachedNamed();
                }
            });

            if (OfAny(next.By) is { } of)
            {
                if (of == reaching ? _reachedNamed : _anyNamed)
                {
                    Fire(next);
                }
                else
                {
                    (of == reaching ? _awaitingReached : _awaitingAny).Add(next);
                }
            }

            if (reaches && Nameable(next.By))
            {
                if (_anyNamed)
                {
                    ReachedNamed();
                }
                else
                {
                    _reachedOnAny = true;
                }
            }
        }

        /// <summary>Has any name be one that can be given what one gone through is (<see cref="Close"/>), where it was not yet.</summary>
        private void AnyNamed()
        {
            if (_anyNamed)
            {
                return;
            }

            _anyNamed = true;

            foreach (var next in Work.Each(_awaitingAny))
            {
                Fire(next);
            }

            _awaitingAny.Clear();

            if (_reachedOnAny)
            {
                ReachedNamed();
            }
        }

        /// <summary>Has what reaches any name be one that can be given what one gone through is (<see cref="Close"/>), where it was not yet.</summary>
        private void ReachedNamed()
        {
            if (_reachedNamed)
            {
                return;
            }

            _reachedNamed = true;

            foreach (var next in Work.Each(_awaitingReached))
            {
                Fire(next);
            }

            _awaitingReached.Clear();
        }

        /// <summary>Gives any name what <paramref name="next"/>'s name gives, once (<see cref="Close"/>).</summary>
        private void Fire((string By, string? When) next)
        {
            if (_closed.Add(next))
            {
                Link(_of.Any, MadeText.ValueOf(_of.ByValuesOf(next.By, next.When)), next.When);
            }
        }

        /// <summary>
        /// Gives each name that begins as <paramref name="next"/>'s name's values do a value nothing tells (<see cref="GiveBegun"/>),
        /// now and as that name gains more (<see cref="Gaining"/>), each name gone through once for each text after.
        /// </summary>
        /// <param name="next">What is written before the name's value, the name, what is written after, and whose place it reaches.</param>
        private void Begin((string Head, string By, string After, string? When) next)
        {
            foreach (var value in Work.Each(Gaining(next.By, written: false, Step.Begun, value => BeginBy(next, value))))
            {
                BeginBy(next, value);
            }
        }

        /// <summary>Gives each name <paramref name="value"/> begins, after what <paramref name="next"/> writes before it, a value nothing tells (<see cref="Begin"/>).</summary>
        private void BeginBy((string Head, string By, string After, string? When) next, MadeValue value)
        {
            // Taken as they stand: a beginning written before a value can head the name that value is of
            // (find_package(P${PROJECT_VERSION})), whose values its link then adds to - one it holds already, which the link
            // neither adds nor hands on again (Link).
            if (value.Text?.Only is { } through)
            {
                var on = next with { By = through };

                if (_begun.Add(on))
                {
                    Then(Step.Begun, () => Begin(on));
                }

                return;
            }

            // Written before the value, its beginning, joined to what the value begins by writing: what it writes alone where
            // the value can be anything.
            var begun = next.Head.Length == 0 ? value.Text
                : value.Text is null ? new MadeText([(next.Head, null), (string.Empty, next.By)])
                : value.Text.Terms is [{ Property: null, Literal: var first }, ..] ? new MadeText([(next.Head + first, null), .. value.Text.Terms.Skip(1)])
                : new MadeText([(next.Head, null), .. value.Text.Terms]);

            foreach (var key in _of.Begun(begun, next.After))
            {
                Link(key, null, next.When);
            }
        }

        /// <summary>
        /// Gives what is read by <paramref name="by"/>, a name whose values are names, those names' values, now and as it gains more
        /// (<see cref="Gaining"/>), each of them gone through once; and a value nothing tells, where the files do not say all it is
        /// (<see cref="Beyond"/>), or once its own values are given by others', or any name is given something where it can be one.
        /// </summary>
        /// <param name="by">The name.</param>
        private void ReadThrough(string by)
        {
            var read = _of.Key(ReadBy, by);

            Linking(read);

            if (Beyond(by))
            {
                Untold(read);
            }
            else
            {
                LogOf(by).Linked.When(Step.Read, () => Untold(read));

                if (OfAny(by) is { } any)
                {
                    WhenGives(any, Step.Read, () => Untold(read));
                }
            }

            foreach (var value in Work.Each(Gaining(by, written: true, Step.Read, value => ReadOf(read, value))))
            {
                ReadOf(read, value);
            }
        }

        /// <summary>Gives <paramref name="read"/>, what is read by a name, what <paramref name="value"/> of that name reads (<see cref="ReadThrough"/>).</summary>
        private void ReadOf(string read, MadeValue value)
        {
            if (value.Text?.Only is not { } through)
            {
                Link(read, _of.Read(value.Text));
                return;
            }

            Link(read, MadeText.ValueOf(_of.Key(ReadBy, through)));

            if (_read.Add(through))
            {
                Then(Step.Read, () => ReadThrough(through));
            }
        }

        /// <summary>Gives <paramref name="read"/>, what is read by a name, a value nothing tells, once (<see cref="ReadThrough"/>).</summary>
        private void Untold(string read)
        {
            if (_readUntold.Add(read))
            {
                Link(read, null);
            }
        }

        /// <summary>
        /// Whether a file a command runs (<see cref="MadeValues.Runs"/>) can be one <paramref name="can"/> accepts the name of
        /// (<see cref="Running"/>).
        /// </summary>
        /// <param name="can">Whether a file's name, as what it is made of, can be one's: none where nothing tells it.</param>
        public bool RunsAny(Func<MadeText?, bool> can) => Running(can).Count > 0;

        /// <summary>
        /// The variables that name files a command runs (<see cref="MadeValues.Runs"/>), those of them that can name one
        /// <paramref name="can"/> accepts the name of: by each value such a variable can be given, through each variable whose
        /// value alone it is; any file's where one of those is not told by the files alone (<see cref="Beyond"/>). Each name gone
        /// through once (<see cref="Naming"/>).
        /// </summary>
        /// <param name="can">Whether a file's name, as what it is made of, can be one's: none where nothing tells it.</param>
        private HashSet<RunsFiles> Running(Func<MadeText?, bool> can)
        {
            var naming = new Naming(this, NamesAFile(can), found: null);

            Drain();
            return naming.Found;
        }

        /// <summary>
        /// Whether a value of a variable that names a file a command runs can name one <paramref name="can"/> accepts the name of:
        /// one that is a variable's value alone goes on to that variable, but where the files do not say all it is
        /// (<see cref="Beyond"/>), which names any file (<see cref="Running"/>).
        /// </summary>
        /// <param name="can">Whether a file's name, as what it is made of, can be one's: none where nothing tells it.</param>
        private Naming.Goes NamesAFile(Func<MadeText?, bool> can) => (_, text, own, on) =>
        {
            if (text?.Only is not { } through)
            {
                return can(text);
            }

            if (Beyond(through))
            {
                return can(null);
            }

            on(new(through, own));
            return false;
        };

        /// <summary>
        /// Whose places what a file a command runs gives a variable reaches (<see cref="MadeValues.Runs"/>), of those where one
        /// is, or can be, none of those read: where a value a variable that names it can be given (<see cref="Naming"/>) is of the
        /// environment, a program's answer or another nothing tells, or names one beyond the tree. Which file a value names is
        /// told where it is written whole - a path from the root as that file's is, any other as the path of a file of the tree
        /// ends - or after a directory of the tree (<see cref="InTree"/>), each through the variables that hold it; not where it
        /// climbs by <c>..</c>, or its name is made. Each name is gone through once, however many of those places and of those
        /// variables it is asked for, and each file read once, for every end asked of.
        /// </summary>
        /// <param name="files">Each file read, from the tree's root.</param>
        /// <param name="whole">The same, whole, of those whose place is told.</param>
        public IReadOnlyList<string?> Unread(IEnumerable<string> files, IEnumerable<string> whole)
        {
            HashSet<string>? placed = null;
            NameEnds? read = null;

            var naming = new Naming(this, (from, text, own, on) => text is null || !(from.Begins ? BeginsInTree(text, own, on) : NamesRead(text, own, on)), found: null);

            Drain();

            var unread = naming.Found;

            return [.. Work.Each(_of._running).Where(run => unread.Contains(run.Files)).Select(run => run.When).Distinct()];

            // Whether a value can name a file read: written whole, one variable's value, or written after what one begins.
            bool NamesRead(MadeText text, bool own, Action<RunBy> on) => text.Terms switch
            {
                [] => true,
                [{ Property: { } only }] => Through(only, own, begins: false, on),
                [{ Property: null, Literal: var written }] => IsRead(SpeltPath.WindowsForward(written)),
                [{ Property: { } from }, { Property: null, Literal: var after }] => SpeltPath.WindowsForward(after) is ['/', ..] end && EndsOne(end) && Through(from, own: false, begins: true, on),
                _ => false,
            };

            // Whether what begins a file's name is a directory of the tree: one itself, or what is written below one.
            bool BeginsInTree(MadeText text, bool own, Action<RunBy> on) => text.Terms switch
            {
                [{ Property: { } only }] => Through(only, own, begins: true, on),
                [{ Property: null, Literal: var written }] => !IsRooted(written) && !Climbs(written),
                [{ Property: { } from }, { Property: null, Literal: var after }] => !Climbs(after) && Through(from, own: false, begins: true, on),
                _ => false,
            };

            // Goes on to what a name that a value is of holds; not where nothing tells all of that.
            bool Through(string name, bool own, bool begins, Action<RunBy> on)
            {
                if (_of._inTree.Contains(name))
                {
                    return begins;
                }

                if (Beyond(name))
                {
                    return false;
                }

                on(new(name, own, begins));
                return true;
            }

            bool IsRead(string path)
                => IsRooted(path)
                    ? (placed ??= new(Work.Each(whole).Select(SpeltPath.WindowsForward), StringComparer.Ordinal)).Contains(path)
                    : EndsOne("/" + (path.StartsWith("./", StringComparison.Ordinal) ? path[2..] : path));

            bool EndsOne(string end)
            {
                if (read is null)
                {
                    read = new(tails: true);

                    foreach (var file in Work.Each(files))
                    {
                        read.Add("/" + file, file);
                    }
                }

                return !Climbs(end) && read.Begins(end);
            }
        }

        /// <summary>
        /// Goes through each name <paramref name="reads"/> are made of, and those their values are, once, and finds those that
        /// cannot be told - given a value that cannot, or one no file writes, or none at all - and those that hold a list, with
        /// each made of one.
        /// </summary>
        private void Tell(IEnumerable<MadeText> reads)
        {
            var holders = new Dictionary<string, List<(string Name, MadeValue Value)>>(Names);
            var open = new Stack<string>();

            foreach (var name in Work.Each(reads.SelectMany(read => read.Properties)))
            {
                Ask(name!);
            }

            while (open.TryPop(out var name))
            {
                if (Beyond(name))
                {
                    _untold.Add(name);
                }

                foreach (var value in Work.Each(Of(name)))
                {
                    if (value.Text is not { } text)
                    {
                        _untold.Add(name);
                        continue;
                    }

                    foreach (var property in Work.Each(text.Properties))
                    {
                        Ask(property!);
                        holders[property!].Add((name, value));
                    }
                }
            }

            Spread(_untold, value => value.Tells);
            Spread(_lists, value => value.Whole);

            void Ask(string name)
            {
                if (holders.TryAdd(name, []))
                {
                    open.Push(name);
                }
            }

            // Has each name that holds one of these, by a value that hands it on, be one of them.
            void Spread(HashSet<string> these, Func<MadeValue, bool> hands)
            {
                var next = new Stack<string>(these.Where(holders.ContainsKey));

                while (next.TryPop(out var name))
                {
                    foreach (var (holder, value) in Work.Each(holders[name]))
                    {
                        if (hands(value) && these.Add(holder))
                        {
                            next.Push(holder);
                        }
                    }
                }
            }
        }
    }
}

/// <summary>A name gone through for what a variable that names a file a command of CMake's runs is given (<see cref="MadeValues.Settled"/>).</summary>
/// <param name="Name">The name.</param>
/// <param name="Own">Whether it is such a variable's, or what names alike are given together, of which that can be one; else one its value is of.</param>
/// <param name="Begins">Whether its value begins a file's name; else it is one.</param>
internal readonly record struct RunBy(string Name, bool Own = false, bool Begins = false);

/// <summary>The variables whose values name files a command of CMake's runs: the one of a name, or each a name can be whose rest is made.</summary>
/// <param name="Name">The name, or what it begins with.</param>
/// <param name="After">What the name ends with, where what stands between is made; none where <paramref name="Name"/> is it whole.</param>
/// <param name="Spelt">The variable as CMake's pages spell it, where a project or a language names it - <c>CMAKE_PROJECT_&lt;PROJECT-NAME&gt;_INCLUDE</c> -; none where <paramref name="Name"/> is that.</param>
internal readonly record struct RunsFiles(string Name, string? After = null, string? Spelt = null)
{
    /// <summary>Which of CMake's variables it is, whatever project or language names it: as many as CMake has, however many a tree's calls name.</summary>
    public string Kind => Spelt ?? Name;

    /// <summary>Whether <paramref name="name"/> can be the one whose rest is made.</summary>
    /// <param name="name">A variable's name.</param>
    public bool CanBe(string name)
        => After is { } after && name.Length >= Name.Length + after.Length && name.StartsWith(Name, StringComparison.Ordinal) && name.EndsWith(after, StringComparison.Ordinal);
}

/// <summary>
/// What names begin with, or end with, each with the name of what those are given together: found for a name by going
/// through it once, however many ends there are - and, for a text watched (<see cref="Watch"/>), as each is added after,
/// the text gone through once in all, whatever is added.
/// </summary>
/// <param name="tails">Whether they are what names end with.</param>
internal sealed class NameEnds(bool tails)
{
    /// <summary>The place each place leads to by each character, the first being 0.</summary>
    private readonly Dictionary<(int Place, char Next), int> _next = [];

    /// <summary>The name of what is given, by the place its end leads to.</summary>
    private readonly Dictionary<int, string> _keys = [];

    /// <summary>Those watching a text whose next character leads nowhere yet, by the place they stand at and that character (<see cref="Watch"/>).</summary>
    private readonly Dictionary<(int Place, char Next), List<Watcher>> _waiting = [];

    /// <summary>Of each place a text watched for its ends went through, those that did: told of an end added there (<see cref="Watch"/>).</summary>
    private readonly Dictionary<int, List<Watcher>> _through = [];

    /// <summary>Those watching whether one goes as the empty text does, which one does once any end is added (<see cref="Begins"/>).</summary>
    private readonly List<Watcher> _empty = [];

    /// <summary>Adds an end, and tells each text watched that it goes as far as it does, or that it ends with (<see cref="Watch"/>).</summary>
    /// <param name="end">What the names begin, or end, with.</param>
    /// <param name="key">The name of what they are given together.</param>
    public void Add(string end, string key)
    {
        var place = 0;

        for (var at = 0; at < end.Length; at++)
        {
            Work.Step();

            var step = (place, tails ? end[^(at + 1)] : end[at]);

            if (!_next.TryGetValue(step, out place))
            {
                _next[step] = place = _next.Count + 1;

                // Each that waited for this step goes on, as far as there is to go.
                if (_waiting.Remove(step, out var waiting))
                {
                    foreach (var watcher in waiting)
                    {
                        watcher.At++;
                        Arrive(watcher, place);
                        Go(watcher, place);
                    }
                }
            }
        }

        var first = _keys.Count == 0;

        if (!_keys.TryGetValue(place, out var was) || !string.Equals(was, key, StringComparison.Ordinal))
        {
            _keys[place] = key;

            foreach (var watcher in _through.GetValueOrDefault(place) ?? [])
            {
                Work.Step();
                watcher.Ended!(key);
            }
        }

        if (first)
        {
            foreach (var watcher in _empty)
            {
                Work.Step();
                watcher.Whole!();
            }

            _empty.Clear();
        }
    }

    /// <summary>
    /// Has <paramref name="text"/> be watched: <paramref name="ended"/> is told the name of what is given to each end it has
    /// (<see cref="Of"/>), now and as each is added; <paramref name="whole"/>, once one goes as it does (<see cref="Begins"/>),
    /// now or once one that does is added. The text is gone through once in all, a character a step, as far as what is
    /// added leads: each watcher waits where it can go no further, until the step it takes next is added.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <param name="ended">Told the name of what is given to each end of it; none where its ends are not asked.</param>
    /// <param name="whole">Told once one goes as it does; none where that is not asked.</param>
    public void Watch(string text, Action<string>? ended, Action? whole)
    {
        ArgumentNullException.ThrowIfNull(text);
        Go(new Watcher(text, ended, whole), 0);
    }

    /// <summary>Has no text be watched any longer: what is added from here on tells none of those that were.</summary>
    public void Unwatch()
    {
        _waiting.Clear();
        _through.Clear();
        _empty.Clear();
    }

    /// <summary>Goes on with <paramref name="watcher"/> from <paramref name="place"/>, as far as what is added leads.</summary>
    private void Go(Watcher watcher, int place)
    {
        while (watcher.At < watcher.Text.Length)
        {
            Work.Step();

            var step = (place, tails ? watcher.Text[^(watcher.At + 1)] : watcher.Text[watcher.At]);

            if (!_next.TryGetValue(step, out place))
            {
                (_waiting.TryGetValue(step, out var waiting) ? waiting : _waiting[step] = []).Add(watcher);
                return;
            }

            watcher.At++;
            Arrive(watcher, place);
        }

        if (watcher.Whole is { } whole)
        {
            if (_keys.Count > 0)
            {
                whole();
            }
            else
            {
                _empty.Add(watcher);
            }
        }
    }

    /// <summary>Has <paramref name="watcher"/> be at <paramref name="place"/>: told of the end there, and of one added there after.</summary>
    private void Arrive(Watcher watcher, int place)
    {
        if (watcher.Ended is not { } ended)
        {
            return;
        }

        (_through.TryGetValue(place, out var through) ? through : _through[place] = []).Add(watcher);

        if (_keys.TryGetValue(place, out var key))
        {
            ended(key);
        }
    }

    /// <summary>A text watched (<see cref="Watch"/>), how far it has gone, and who is told.</summary>
    /// <param name="text">The text.</param>
    /// <param name="ended">Told the name of what is given to each end of it; none where not asked.</param>
    /// <param name="whole">Told once one goes as it does; none where not asked.</param>
    private sealed class Watcher(string text, Action<string>? ended, Action? whole)
    {
        /// <summary>The text.</summary>
        public string Text { get; } = text;

        /// <summary>Told the name of what is given to each end of it; none where not asked.</summary>
        public Action<string>? Ended { get; } = ended;

        /// <summary>Told once one goes as it does; none where not asked.</summary>
        public Action? Whole { get; } = whole;

        /// <summary>How many of its characters it has gone through.</summary>
        public int At { get; set; }
    }

    /// <summary>Whether one of them goes as <paramref name="text"/> does from its start, or, where they are what names end with, up to its end; none where there are none.</summary>
    /// <param name="text">The text.</param>
    public bool Begins(string text)
    {
        var place = 0;

        for (var at = 0; at < text.Length; at++)
        {
            Work.Step();

            if (!_next.TryGetValue((place, tails ? text[^(at + 1)] : text[at]), out place))
            {
                return false;
            }
        }

        return _keys.Count > 0;
    }

    /// <summary>Whether <paramref name="text"/> has one of them, one that is nothing among those.</summary>
    /// <param name="text">The text.</param>
    public bool Ended(string text) => _keys.ContainsKey(0) || Of(text).Any();

    /// <summary>The name of what is given to each end <paramref name="name"/> has, the shortest first.</summary>
    /// <param name="name">The name.</param>
    public IEnumerable<string> Of(string name)
    {
        var place = 0;

        for (var at = 0; at < name.Length && _next.TryGetValue((place, tails ? name[^(at + 1)] : name[at]), out place); at++)
        {
            Work.Step();

            if (_keys.TryGetValue(place, out var key))
            {
                yield return key;
            }
        }
    }
}

/// <summary>A <see cref="MadeText"/> written piece by piece, what it writes in a row one text.</summary>
internal sealed class MadeTextWriter
{
    private readonly List<(string Literal, string? Property)> _terms = [];
    private readonly StringBuilder _written = new();
    private bool _untold;

    /// <summary>Whether nothing was written.</summary>
    public bool Empty => !_untold && _terms.Count == 0 && _written.Length == 0;

    /// <summary>Writes a character.</summary>
    /// <param name="character">The character.</param>
    public void Write(char character) => _written.Append(character);

    /// <summary>Writes a text as written.</summary>
    /// <param name="text">The text.</param>
    public void Write(ReadOnlySpan<char> text) => _written.Append(text);

    /// <summary>Writes what <paramref name="text"/> is made of; none where that cannot be told, nor can the whole then.</summary>
    /// <param name="text">The text.</param>
    public void Write(MadeText? text)
    {
        _untold |= text is null;

        foreach (var (literal, property) in text?.Terms ?? [])
        {
            Work.Step();

            if (property is null)
            {
                _written.Append(literal);
                continue;
            }

            Written();
            _terms.Add((string.Empty, property));
        }
    }

    /// <summary>The text so written; none where a piece of it cannot be told. What is written from here on is the next.</summary>
    public MadeText? Take()
    {
        Written();

        MadeText? made = _untold ? null : new([.. _terms]);

        _terms.Clear();
        _untold = false;
        return made;
    }

    private void Written()
    {
        if (_written.Length > 0)
        {
            _terms.Add((_written.ToString(), null));
            _written.Clear();
        }
    }
}
