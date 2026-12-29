using System.Text.Json.Nodes;
using DssHarness.Core.Agents.Runtime;
using DssHarness.Core.Json;
using DssHarness.Core.Results;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>How a value the run carries on was made of what it read (<see cref="FlowOrigin"/>).</summary>
public enum FlowOriginKind
{
    /// <summary>An expression's value.</summary>
    Value,

    /// <summary>A template's text.</summary>
    Text,

    /// <summary>A question's text: a template filled for the person asked (<see cref="FlowTemplate.FillAsked(string, Func{string, FlowValue}, out string?)"/>).</summary>
    Asked,

    /// <summary>Every list read, one after the other: what a group gathers.</summary>
    Joined,

    /// <summary>A member of a list that was read: one work item's, which stands where every log it was read of may be told.</summary>
    Part,

    /// <summary>The logs items of a list were read of, by their paths: one for every item read of them.</summary>
    Logs,

    /// <summary>Nothing says: the session that made it ended before its records did, so it is told to no step.</summary>
    Lost,
}

/// <summary>The names the values an instance carries on go by in its record (<see cref="FlowOriginNamed"/>).</summary>
internal static class FlowOriginNames
{
    /// <summary>What the name of an input a use was filled with begins with.</summary>
    internal const string Input = "input.";

    /// <summary>What the name of an output a group declares or gathers begins with.</summary>
    internal const string Output = "output.";

    /// <summary>The name of a work item's value.</summary>
    internal const string Item = "item";

    /// <summary>The name of what a repeat that ended left.</summary>
    internal const string Leftover = "leftover";

    /// <summary>The name of the question a pause step asks.</summary>
    internal const string Question = "question";
}

/// <summary>One path as the run read it, its value kept: every value a red entry's log may be told in is held by one.</summary>
/// <param name="Value">What it read, as far down the path as no red entry and no carried value was passed.</param>
/// <param name="Walked">How many of the path's steps that went down, keys and indexes alike.</param>
/// <param name="From">Where the value came from, by its member's name - the value itself by the empty one; null where none of it was carried.</param>
/// <param name="Unread">Why the path could not be read; null where it was.</param>
/// <param name="Left">Whether the path read the text of what the run's loops left, whose value here is what each left, by the loop's name (<see cref="FlowRunValues.LeftSaid"/>).</param>
internal sealed record FlowRead(FlowValue Value, int Walked, IReadOnlyDictionary<string, FlowOrigin>? From, string? Unread = null, bool Left = false)
{
    /// <summary>The name the value itself goes by in <see cref="From"/>.</summary>
    public const string Whole = "";

    /// <summary>The value itself, carried from <paramref name="origin"/>.</summary>
    public static IReadOnlyDictionary<string, FlowOrigin> OfWhole(FlowOrigin origin)
        => new Dictionary<string, FlowOrigin>(StringComparer.Ordinal) { [Whole] = origin };

    /// <summary><paramref name="value"/>, this read's as the run held it or as a step is told it, as the path reads it.</summary>
    public FlowValue Said(FlowValue value) => Left ? FlowValue.Of(FlowRunValues.LeftSaid((JsonObject)value.ToNode()!)) : value;

    /// <summary>
    /// <paramref name="value"/>, this read's as the run held it or as a step is told it, as an expression reads it: with what
    /// each loop left beside the text of them, which a question says in its place (<see cref="FlowTemplate.FillAsked(string, Func{FlowExpression.Path, FlowExpression.PathRead}, Func{FlowExpression, FlowExpression}, out string?)"/>).
    /// </summary>
    public FlowExpression.PathRead Read(FlowValue value) => new(Said(value), Walked) { Left = Left ? (JsonObject)value.ToNode()! : null };
}

/// <summary>
/// Where the one walk down a value the run holds came to (<see cref="Of"/>): what a kept read narrows to
/// (<see cref="FlowReads"/>) and where the items of a list stand (<see cref="FlowItemLogs"/>) are each found by it, so the
/// two never go down a path apart - each step by the one rule of a step (<see cref="Step"/>), which what a path yields as an
/// expression reads it (<see cref="Through"/>) and a value's member (<see cref="FlowValue.Member"/>) go by too. Made by that
/// walk alone: what it came to and where it began are set together, so none is ever made without the other - a class whose
/// one constructor is the walk's, so no other way of making one, a default one among them, holds neither.
/// </summary>
internal sealed record FlowDown
{
    private FlowDown(JsonNode? node, bool missing, int walked, IReadOnlyDictionary<string, FlowOrigin>? from, FlowValue began, int beganAt)
        => (Node, Missing, Walked, From, Began, BeganAt) = (node, missing, walked, from, began, beganAt);

    /// <summary>
    /// What the walk came to, as the run holds it; null where that is nothing, the JSON null (<see cref="Missing"/> tells
    /// those apart), or a scalar it began at and went down nothing of, which the run holds as no node (<see cref="Value"/> gives
    /// it all the same).
    /// </summary>
    public JsonNode? Node { get; }

    /// <summary>Whether the walk came to nothing: a key the object does not hold, an index past the list, a step into anything else.</summary>
    public bool Missing { get; }

    /// <summary>How many of the steps were gone down, from the first, those before the walk began among them.</summary>
    public int Walked { get; }

    /// <summary>Where what it came to came from, by its member's name - the value itself by the empty one; null where none of it was carried.</summary>
    public IReadOnlyDictionary<string, FlowOrigin>? From { get; }

    /// <summary>The value the walk began at, as it was given.</summary>
    private FlowValue Began { get; }

    /// <summary>How many of the steps were gone down before the walk began.</summary>
    private int BeganAt { get; }

    /// <summary>What the walk came to, how far, and where it came from, as one reads them together.</summary>
    /// <param name="node">What the walk came to (<see cref="Node"/>).</param>
    /// <param name="missing">Whether it came to nothing (<see cref="Missing"/>).</param>
    /// <param name="walked">How many steps were gone down (<see cref="Walked"/>).</param>
    /// <param name="from">Where what it came to came from (<see cref="From"/>).</param>
    public void Deconstruct(out JsonNode? node, out bool missing, out int walked, out IReadOnlyDictionary<string, FlowOrigin>? from)
        => (node, missing, walked, from) = (Node, Missing, Walked, From);

    /// <summary>
    /// Goes down <paramref name="steps"/> of <paramref name="value"/> from the step at <paramref name="walked"/> - by its keys
    /// and its indexes alike - looking at each value as the run holds it and copying none, as far as a red entry, a carried
    /// value or the path's end: one step each. An index names no member of a value whose members came from apart: what it
    /// reaches came of none of them.
    /// </summary>
    /// <param name="value">The value the walk begins at.</param>
    /// <param name="from">Where its members came from, by name - the value itself by the empty one; null where none was carried.</param>
    /// <param name="steps">The steps of the way down.</param>
    /// <param name="walked">How many of them were gone down before the walk begins.</param>
    public static FlowDown Of(FlowValue value, IReadOnlyDictionary<string, FlowOrigin>? from, IReadOnlyList<FlowExpression.Segment> steps, int walked)
    {
        var (node, missing, began) = (value.Held, value.IsMissing, walked);

        while (from?.ContainsKey(FlowRead.Whole) != true && walked < steps.Count && !LegRedEntry.Is(node))
        {
            Work.Step();

            var step = steps[walked++];
            from = step.Key is { } key && from?.GetValueOrDefault(key) is { } member ? FlowRead.OfWhole(member) : null;
            (node, missing) = Step(node, step);
        }

        return new(node, missing, walked, from, value, began);
    }

    /// <summary>
    /// What <paramref name="value"/> is at the end of <paramref name="steps"/>, from the one at <paramref name="walked"/>: gone
    /// down all of them by the one rule of a step, through a red entry as through any value, looking at each value as the run
    /// holds it and copying none - one counted step each - and the end made the run's own once; the value as it was given
    /// where no step is left, and Missing from the first step that finds nothing. What a path yields as an expression reads it.
    /// </summary>
    /// <param name="value">The value the walk begins at.</param>
    /// <param name="steps">The steps of the way down.</param>
    /// <param name="walked">How many of them were gone down before the walk begins.</param>
    public static FlowValue Through(FlowValue value, IReadOnlyList<FlowExpression.Segment> steps, int walked)
    {
        ArgumentNullException.ThrowIfNull(steps);

        if (walked == steps.Count)
        {
            return value;
        }

        var node = value.Held;

        for (; walked < steps.Count; walked++)
        {
            Work.Step();

            var (next, missing) = Step(node, steps[walked]);

            if (missing)
            {
                return FlowValue.Missing;
            }

            node = next;
        }

        return FlowValue.Of(node);
    }

    /// <summary>
    /// One step down <paramref name="node"/>, the one rule of a step every walk down a value goes by: the member a key names
    /// of an object that holds it, the item an index names inside a list; nothing - Missing - for every other step, a step
    /// into a scalar, into null or into nothing among them.
    /// </summary>
    /// <param name="node">What the walk stands at, as the run holds it; null where that is no node.</param>
    /// <param name="step">The step.</param>
    internal static (JsonNode? Node, bool Missing) Step(JsonNode? node, FlowExpression.Segment step)
        => step.Key is { } named
            ? node is JsonObject map && map.TryGetPropertyValue(named, out var held) ? (held, false) : (null, true)
            : node is JsonArray items && step.Index is { } at && at >= 0 && at < items.Count ? (items[at], false) : (null, true);

    /// <summary>
    /// What the walk came to: the value it began at, as it was given, where it went down nothing - a scalar among them - and
    /// else the run's own copy of where it ended, made once, at its end.
    /// </summary>
    public FlowValue Value => Walked == BeganAt ? Began : Missing ? FlowValue.Missing : FlowValue.Of(Node);
}

/// <summary>
/// Where a value the run carries on came from, where it read a red entry's log or a part of such an entry: a use's input, an
/// output a group declares or gathers, a work item, what a loop left, the question a pause step asks. A part of an entry says nothing of the entry it is of, so the value keeps
/// how it was made and what it read, and is made again of each entry as a step is told it (<see cref="FlowOriginsTold"/>) -
/// never looked through for a log's path. Closed as it is made: it reads nothing of the run after. What it read of another
/// carried value names that one's origin, so each is kept once: whole in the run's step log, in the line of the change that
/// first has a record name it (<see cref="FlowStepsLine.Origins"/>), and by its number wherever else it is named - a number of
/// the run's own, given to no other, for the value a name stands for can be made again while one made of the old goes on.
/// </summary>
/// <param name="kind">How the value was made.</param>
/// <param name="written">The expression or the template; empty for the kinds that have none.</param>
/// <param name="number">
/// Its number, above that of every origin it read - but of one no record names, made for one reading of the value it follows
/// (<see cref="Followed"/>), which carries the number of the origin it follows.
/// </param>
public sealed class FlowOrigin(FlowOriginKind kind, string written, long number)
{
    /// <summary>The name a <see cref="FlowOriginKind.Part"/>'s own value is read by.</summary>
    internal const string PartValue = "value";

    /// <summary>The name the logs a <see cref="FlowOriginKind.Part"/> came of are read by, there and in <see cref="FlowOriginKind.Logs"/>.</summary>
    internal const string PartLogs = "logs";

    /// <summary>How the value was made.</summary>
    public FlowOriginKind Kind => kind;

    /// <summary>The expression or the template it was made by; empty for the kinds that have none.</summary>
    public string Written => written;

    /// <summary>Its number in the run.</summary>
    public long Number => number;

    /// <summary>What it read. Set once, as it is made, or as a resume links what its records say.</summary>
    internal FlowReadsKept Reads { get; set; } = FlowReadsKept.None;

    /// <summary>The origin of the text <paramref name="text"/> is of with <paramref name="after"/> after it, for one reading: no record names it, so it carries the number of <paramref name="text"/>.</summary>
    /// <param name="text">Where the text came from.</param>
    /// <param name="after">What follows it, which came of no log.</param>
    internal static FlowOrigin Followed(FlowOrigin text, string after)
        => new(FlowOriginKind.Text, "{text}{after}", text.Number)
        {
            Reads = new(new Dictionary<string, FlowRead>(StringComparer.Ordinal)
            {
                ["text"] = new(FlowValue.Null, 0, FlowRead.OfWhole(text)),
                ["after"] = new(FlowValue.Of(after), 0, null),
            }),
        };

    /// <summary>The logs items of a list were read of.</summary>
    /// <param name="logs">The logs, by their paths.</param>
    /// <param name="number">The origin's number.</param>
    internal static FlowOrigin LogsOf(IEnumerable<string> logs, long number)
        => new(FlowOriginKind.Logs, string.Empty, number)
        {
            Reads = new(new Dictionary<string, FlowRead>(StringComparer.Ordinal) { [PartLogs] = new(FlowValue.Of(new JsonArray([.. logs.Select(log => (JsonNode?)log)])), 0, null) }),
        };

    /// <summary>The origin of one item of a list, where the item names no log itself.</summary>
    /// <param name="value">The item.</param>
    /// <param name="logs">The logs it was read of, the one origin of every item read of them (<see cref="FlowItemLogs"/>).</param>
    /// <param name="number">The origin's number.</param>
    internal static FlowOrigin PartOf(FlowValue value, FlowOrigin logs, long number)
        => new(FlowOriginKind.Part, string.Empty, number)
        {
            Reads = new(new Dictionary<string, FlowRead>(StringComparer.Ordinal)
            {
                [PartValue] = new(value, 0, null),
                [PartLogs] = new(FlowValue.Null, 0, FlowRead.OfWhole(logs)),
            }),
        };

    /// <summary>The origin of the lists <paramref name="lists"/> joined.</summary>
    /// <param name="lists">Each list, with its own origin where it has one.</param>
    /// <param name="number">The origin's number.</param>
    internal static FlowOrigin JoinedOf(IEnumerable<(JsonArray List, FlowOrigin? From)> lists, long number)
        => new(FlowOriginKind.Joined, string.Empty, number)
        {
            Reads = new(lists.Select((read, at) => (at, read)).ToDictionary(
                read => read.at.ToString(System.Globalization.CultureInfo.InvariantCulture),
                read => new FlowRead(FlowValue.Of(read.read.List), 0, read.read.From is { } from ? FlowRead.OfWhole(from) : null),
                StringComparer.Ordinal)),
        };

    /// <summary>The origin whole, as the run's step log keeps it, each other it read by its number.</summary>
    private FlowOriginKept Kept()
        => new(
            Number,
            Kind.ToString(),
            Written,
            [
                .. Reads.ByPath.Select(read => new FlowOriginReadKept(
                    read.Key,
                    read.Value.Value.ToNode(),
                    read.Value.Value.IsMissing ? true : null,
                    read.Value.Walked,
                    read.Value.Unread,
                    read.Value.From?.Select(from => new FlowOriginFrom(from.Key, from.Value.Number)).ToList(),
                    read.Value.Left ? true : null)),
            ]);

    /// <summary>
    /// The origins <paramref name="named"/> and each they read, whole, each once, but those <paramref name="said"/> holds, which
    /// say all they read already: on a stack of its own, at the cost of what is said anew.
    /// </summary>
    /// <param name="named">The origins a run's records name.</param>
    /// <param name="said">The numbers of those the run's step log holds.</param>
    internal static IReadOnlyList<FlowOriginKept> Said(IEnumerable<FlowOrigin> named, IReadOnlySet<long> said)
        => [.. FlowOriginKept.Walk(named, origin => origin.Number, origin => origin.Reads.ByPath.Values.SelectMany(read => read.From?.Values ?? []), said.Contains).Select(origin => origin.Kept())];

    /// <summary>
    /// The origins of a run's records made again, each by its number, and linked: those <paramref name="named"/> and each they
    /// read, in one pass over them, however deep a value was carried; every other is let go.
    /// </summary>
    /// <param name="named">The numbers the run's records name.</param>
    /// <param name="kept">Each origin the run's step log holds, which are sound (<see cref="FlowStepsLine.Problem(FlowStepsHeld)"/>).</param>
    internal static IReadOnlyDictionary<long, FlowOrigin> Linked(IEnumerable<long> named, IReadOnlyDictionary<long, FlowOriginKept> kept)
    {
        var reached = FlowOriginKept.Reached(named, kept, _ => false);
        var origins = reached.ToDictionary(one => one.Number, one => new FlowOrigin(FlowRecordNames.Of<FlowOriginKind>(one.Kind), one.Written, one.Number));

        foreach (var origin in reached)
        {
            origins[origin.Number].Reads = new(origin.Reads.ToDictionary(
                read => read.Path,
                read => new FlowRead(
                    read.Missing == true ? FlowValue.Missing : FlowValue.Of(read.Value),
                    read.Walked,
                    read.From?.ToDictionary(from => from.Member, from => origins[from.Number], StringComparer.Ordinal),
                    read.Unread,
                    read.Left == true),
                StringComparer.Ordinal));
        }

        return origins;
    }
}

/// <summary>A value an instance carries on and the number of the origin that says where it came from (<see cref="FlowOrigin"/>), as the instance's record names it.</summary>
/// <param name="Name">The value's name: an input of its use, an output, its work item, what it left as a loop; of a pause step, its question.</param>
/// <param name="Number">The origin's number, which the run's step log says whole.</param>
public sealed record FlowOriginNamed(string Name, long Number)
{
    /// <summary>What is wrong with it as the record of an instance says it; null when nothing is.</summary>
    /// <param name="group">Whether the instance is a group.</param>
    /// <param name="asks">Whether it is a pause step's.</param>
    /// <param name="inputs">The inputs the group's use was filled with; null where it is none.</param>
    /// <param name="index">The group's place among the items of its list; null where it is no item.</param>
    internal string? Problem(bool group, bool asks, JsonObject? inputs, int? index)
        => Number < 1 ? $"it says where '{Name}' came from by the number {Number.ToString(System.Globalization.CultureInfo.InvariantCulture)}, and they go from 1"
            : Name is FlowOriginNames.Question ? asks ? null : "it says where its question came from, and only a pause step's own record does"
            : !group ? "it says where a value it carries on came from, and only a group's own record does"
            : Name is FlowOriginNames.Leftover || Name?.StartsWith(FlowOriginNames.Output, StringComparison.Ordinal) == true ? null
            : Name is FlowOriginNames.Item ? index is null ? "it says where its work item came from, and it is no item" : null
            : Name?.StartsWith(FlowOriginNames.Input, StringComparison.Ordinal) != true ? $"it says where '{Name}' came from, which is no input, output, item or leftover"
            : inputs?.ContainsKey(Name[FlowOriginNames.Input.Length..]) != true ? $"it says where '{Name}' came from, and it holds no such input"
            : null;
}

/// <summary>A value an instance carries on, with where it came from, as the engine holds it (<see cref="FlowOriginNamed"/>).</summary>
/// <param name="Name">The value's name.</param>
/// <param name="Origin">Where it came from.</param>
public sealed record FlowOriginHeld(string Name, FlowOrigin Origin);

/// <summary>Where a carried value came from, whole, as a line of the run's step log keeps it (<see cref="FlowOrigin"/>).</summary>
/// <param name="Number">Its number, given to no other origin of the run.</param>
/// <param name="Kind">How the value was made (<see cref="FlowOriginKind"/>).</param>
/// <param name="Written">The expression or the template it was made by; empty for the kinds that have none.</param>
/// <param name="Reads">Each path read.</param>
public sealed record FlowOriginKept(long Number, string Kind, string Written, IReadOnlyList<FlowOriginReadKept> Reads)
{
    /// <summary>The origin of a value whose session ended before the run's step log said it.</summary>
    /// <param name="number">The number the value's record names.</param>
    internal static FlowOriginKept Lost(long number) => new(number, nameof(FlowOriginKind.Lost), string.Empty, []);

    /// <summary>Those of <paramref name="kept"/> that <paramref name="named"/> names and each they read, each once, but those <paramref name="said"/> already: on a stack of its own.</summary>
    /// <param name="named">The numbers named.</param>
    /// <param name="kept">The origins, by their numbers.</param>
    /// <param name="said">Whether an origin is said already, with all it read.</param>
    internal static IReadOnlyList<FlowOriginKept> Reached(IEnumerable<long> named, IReadOnlyDictionary<long, FlowOriginKept> kept, Func<long, bool> said)
        => Walk(
            named.Select(kept.GetValueOrDefault).OfType<FlowOriginKept>(),
            origin => origin.Number,
            origin => origin.Reads.SelectMany(read => read.From ?? []).Select(from => kept.GetValueOrDefault(from.Number)).OfType<FlowOriginKept>(),
            said);

    /// <summary>
    /// The origins <paramref name="named"/> and each they read, each once by its number, in the order met, but those
    /// <paramref name="said"/> says are said already, with all they read: on a stack of its own, at the cost of what it reaches.
    /// The one walk over origins by their numbers, of those a run holds (<see cref="FlowOrigin.Said"/>) and of those its step
    /// log keeps (<see cref="Reached"/>) alike.
    /// </summary>
    /// <typeparam name="T">An origin, as the run holds it or as a line keeps it.</typeparam>
    /// <param name="named">The origins named.</param>
    /// <param name="number">An origin's number.</param>
    /// <param name="read">The origins one read.</param>
    /// <param name="said">Whether an origin, by its number, is said already.</param>
    internal static IReadOnlyList<T> Walk<T>(IEnumerable<T> named, Func<T, long> number, Func<T, IEnumerable<T>> read, Func<long, bool> said)
    {
        var reached = new List<T>();
        var met = new HashSet<long>();
        var pending = new Stack<T>(named);

        while (pending.TryPop(out var origin))
        {
            Work.Step();

            if (said(number(origin)) || !met.Add(number(origin)))
            {
                continue;
            }

            reached.Add(origin);

            foreach (var held in read(origin))
            {
                pending.Push(held);
            }
        }

        return reached;
    }

    /// <summary>What is wrong with the origin as a line says it, each kind held to the shape it is told by; null when nothing is.</summary>
    internal string? Problem()
        => Shape() is { } problem ? $"origin {Number.ToString(System.Globalization.CultureInfo.InvariantCulture)} {problem}" : null;

    private string? Shape()
        => Number < 1 ? "is numbered below 1"
            : !Enum.GetNames<FlowOriginKind>().Contains(Kind, StringComparer.Ordinal) ? $"was made as '{Kind}', which is no way a value is made"
            : Written is null || Reads is null ? "says nothing of what it was made of"
            : Reads.Any(read => read?.Path is null || read.Walked < 0 || read.From?.Any(from => from?.Member is null) == true)
                || Reads.DistinctBy(read => read.Path, StringComparer.Ordinal).Count() != Reads.Count
                || Reads.Any(read => read.From?.DistinctBy(from => from.Member, StringComparer.Ordinal).Count() != read.From?.Count)
                ? "read no list of paths, each once"
            : Reads.Any(read => read.Left == true && (read.Missing == true || read.Value is not JsonObject || read.From?.Any(from => from.Member.Length == 0) == true))
                ? "reads what the run's loops left, and says not what each loop left"
            : Reads.SelectMany(read => read.From ?? []).FirstOrDefault(from => from.Number < 1 || from.Number >= Number) is { } later ? $"read origin {later.Number.ToString(System.Globalization.CultureInfo.InvariantCulture)}, which was made no sooner"
            : Enum.Parse<FlowOriginKind>(Kind) switch
            {
                FlowOriginKind.Value => ReadBy([Written]),
                FlowOriginKind.Text or FlowOriginKind.Asked => FlowTemplate.FillAroundSkills(Written, _ => FlowValue.Null, spell: null, values: null, out var unfilled) is null ? $"is no template: {unfilled}" : ReadBy(FlowTemplate.Named(Written)),
                FlowOriginKind.Joined => Written.Length == 0 ? null : "joins lists by an expression",
                FlowOriginKind.Part => Reads.Count == 2 && Reads.Any(read => read is { Path: FlowOrigin.PartValue, From: null }) && Reads.Any(read => read is { Path: FlowOrigin.PartLogs, From: [{ Member: FlowRead.Whole }] }) ? null : "is an item that says not its value and the logs it was read of",
                FlowOriginKind.Logs => Reads is [{ Path: FlowOrigin.PartLogs, From: null, Value: JsonArray logs }] && logs.All(log => log is JsonValue text && text.GetValueKind() == System.Text.Json.JsonValueKind.String) ? null : "is no list of logs",
                _ => Reads.Count == 0 ? null : "is lost, and says what it read",
            };

    /// <summary>What is wrong with what each of <paramref name="names"/> reads here: an expression none reads, or a path of one that was not read, or was walked past its own steps; null when nothing is.</summary>
    private string? ReadBy(IEnumerable<string> names)
    {
        var read = Reads.ToDictionary(one => one.Path, one => one.Walked, StringComparer.Ordinal);

        foreach (var name in names.Distinct(StringComparer.Ordinal))
        {
            if (FlowExpression.GrammarProblem(name) is { } wrong)
            {
                return $"reads '{name}', which is no expression: {wrong}";
            }

            foreach (var path in FlowExpression.Parse(name).Paths().Where(path => path.Root != "it"))
            {
                if (!read.TryGetValue(path.Whole, out var walked) || walked > path.Steps.Count)
                {
                    return $"says not what '{path.Whole}' read";
                }
            }
        }

        return null;
    }
}

/// <summary>One path a carried value read (<see cref="FlowOriginKept"/>).</summary>
/// <param name="Path">The path, as it is written.</param>
/// <param name="Value">What it read; null for null, and where it read nothing.</param>
/// <param name="Missing">Whether it read nothing; null where it read something.</param>
/// <param name="Walked">How many of the path's steps led to the value, keys and indexes alike.</param>
/// <param name="Unread">Why it could not be read; null where it was.</param>
/// <param name="From">The carried values the value is, or holds; null where none.</param>
/// <param name="Left">Whether it is what the run's loops left, each by its loop's name, which the path reads as a text; null for every other.</param>
public sealed record FlowOriginReadKept(string Path, JsonNode? Value, bool? Missing, int Walked, string? Unread, IReadOnlyList<FlowOriginFrom>? From, bool? Left = null);

/// <summary>A carried value another one read (<see cref="FlowOriginReadKept"/>).</summary>
/// <param name="Member">The member of the value read that it is; empty where it is the whole.</param>
/// <param name="Number">The number of its origin.</param>
public sealed record FlowOriginFrom(string Member, long Number);

/// <summary>
/// The logs each item of one list was read of, where the list read a part of a red entry: those of the entry the item is in,
/// found by going down what the list was read of as far as that entry - past an index, the side of a <c>??</c> that gave the
/// list, the list of a join the item came from, and each value carried on that one was read of - never those of an entry the
/// item is no part of. The way down to where the items stand is the same for every item, so it is gone once for the list, and
/// once for each list of a join an item came from: each carried value it was read of looked at once, and every value passed
/// looked down as the run holds it, nothing of it copied. An item then takes only its own place from there. The work is the
/// list's items, the values it was carried through and the entries they are in; the logs of one entry are one origin,
/// whatever items are read of it.
/// </summary>
/// <param name="list">Where the list came from.</param>
/// <param name="logs">The logs the run's red entries name.</param>
/// <param name="number">Gives the next origin of the run its number.</param>
internal sealed class FlowItemLogs(FlowOrigin list, RedLogs logs, Func<long> number)
{
    private readonly Dictionary<FlowOrigin, FlowExpression.Source?> _sources = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<FlowRead, Landing> _members = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<(FlowRead Read, string Down), FlowOrigin?> _entries = [];
    private Landing? _list;
    private FlowOrigin? _lost;

    /// <summary>The logs the item at <paramref name="index"/> was read of; null where it is in no red entry that names one, and stands as it was read.</summary>
    /// <param name="index">The item's place in the list, from 0.</param>
    public FlowOrigin? Of(int index)
    {
        var landing = _list ??= Land(list, []);

        while (true)
        {
            Work.Step();

            switch (landing)
            {
                case Every every:
                    return every.Logs;

                case Within within:
                    var item = within.List is JsonArray items && index >= 0 && index < items.Count ? items[index] : null;

                    return LegRedEntry.Is(item) ? LogsOf(within.Read, item!, $"{within.Down}[{index.ToString(System.Globalization.CultureInfo.InvariantCulture)}]") : null;

                case Joined joined when index >= 0 && index < joined.Members.Count:
                    var (path, at) = joined.Members[index];
                    (landing, index) = (Member(joined.Origin, path), at);
                    break;

                case Joined joined:
                    return Lost(joined.Origin);
            }
        }
    }

    /// <summary>Where the items of the list <paramref name="origin"/> is of stand, found by going down <paramref name="before"/> first: once for each such list.</summary>
    private Landing Land(FlowOrigin origin, IReadOnlyList<FlowExpression.Segment> before)
    {
        while (true)
        {
            Work.Step();

            if (origin.Kind is FlowOriginKind.Part)
            {
                return new Every(origin.Reads.ByPath[FlowOrigin.PartLogs].From![FlowRead.Whole]);
            }

            var source = SourceOf(origin);
            FlowExpression.Path? path = null;

            if (source is { Path: { } whole })
            {
                path = whole;
            }
            else if (source is { Members: { } members })
            {
                // An item of the list itself: which list of the join it came from is its own place's to say.
                if (before is [])
                {
                    return new Joined(origin, members);
                }

                if (before[0] is { Index: { } at } && at >= 0 && at < members.Count)
                {
                    (path, before) = (members[at].Path, [new(null, members[at].At), .. before.Skip(1)]);
                }
            }

            if (path is null || origin.Reads.ByPath.GetValueOrDefault(path.Whole) is not { Unread: null } read)
            {
                // What it was read of is not told by how it was made: it is told to no step a log may be kept from.
                return new Every(Lost(origin));
            }

            var landing = Walk(read, [.. path.Steps.Skip(read.Walked), .. before]);

            if (landing is not Carried carried)
            {
                return landing;
            }

            (origin, before) = (carried.Origin, carried.Before);
        }
    }

    /// <summary>Where the items of the list a join read by <paramref name="path"/> stand: once for each list of the join.</summary>
    private Landing Member(FlowOrigin origin, FlowExpression.Path path)
    {
        if (origin.Reads.ByPath.GetValueOrDefault(path.Whole) is not { Unread: null } read)
        {
            return new Every(Lost(origin));
        }

        if (!_members.TryGetValue(read, out var landing))
        {
            landing = Walk(read, [.. path.Steps.Skip(read.Walked)]);
            _members[read] = landing = landing is Carried carried ? Land(carried.Origin, carried.Before) : landing;
        }

        return landing;
    }

    /// <summary>
    /// Goes down <paramref name="down"/> of what <paramref name="read"/> read, as the run holds it, as far as a red entry, a
    /// carried value, or the place where the items stand.
    /// </summary>
    private Landing Walk(FlowRead read, IReadOnlyList<FlowExpression.Segment> down)
    {
        var (node, _, walked, from) = FlowDown.Of(read.Value, read.From, down, 0);

        return from?.GetValueOrDefault(FlowRead.Whole) is { } carried ? new Carried(carried, [.. down.Skip(walked)])
            : LegRedEntry.Is(node) ? new Every(LogsOf(read, node!, Place(down.Take(walked))))
            : new Within(read, node, Place(down));
    }

    /// <summary>The logs the entry <paramref name="entry"/> names, which <paramref name="read"/> reads by <paramref name="down"/>: one origin, however often it is asked for.</summary>
    private FlowOrigin? LogsOf(FlowRead read, JsonNode entry, string down)
    {
        if (!_entries.TryGetValue((read, down), out var made))
        {
            var named = logs.NamedIn([FlowValue.Of(entry)]);
            _entries[(read, down)] = made = named.Count == 0 ? null : FlowOrigin.LogsOf(named, number());
        }

        return made;
    }

    /// <summary>The origin of a value whose making does not tell what it was read of: <paramref name="origin"/> where it is lost itself, else one for the list.</summary>
    private FlowOrigin Lost(FlowOrigin origin)
        => origin.Kind is FlowOriginKind.Lost ? origin : _lost ??= new FlowOrigin(FlowOriginKind.Lost, string.Empty, number());

    /// <summary>Where what <paramref name="origin"/> yields was read, worked out once.</summary>
    private FlowExpression.Source? SourceOf(FlowOrigin origin)
    {
        if (!_sources.TryGetValue(origin, out var source))
        {
            _sources[origin] = source = origin.Kind switch
            {
                FlowOriginKind.Value => FlowExpression.Parse(origin.Written).SourceOf(origin.Reads.Read),
                FlowOriginKind.Joined => new(null, [.. origin.Reads.ByPath.SelectMany(read => Enumerable.Range(0, read.Value.Value.Held is JsonArray joined ? joined.Count : 0).Select(at => (new FlowExpression.Path(read.Key, []), at)))]),
                _ => null,
            };
        }

        return source;
    }

    /// <summary><paramref name="down"/>, written as a path writes it.</summary>
    private static string Place(IEnumerable<FlowExpression.Segment> down)
        => string.Concat(down.Select(step => step.Key is { } key ? $".{key}" : $"[{step.Index?.ToString(System.Globalization.CultureInfo.InvariantCulture)}]"));

    /// <summary>Where the items of a list stand, as the way down to them ended.</summary>
    private abstract record Landing;

    /// <summary>Every item was read of the logs <paramref name="Logs"/>; null where of none, and each stands as it was read.</summary>
    private sealed record Every(FlowOrigin? Logs) : Landing;

    /// <summary>Each item is at its place of <paramref name="List"/>, which <paramref name="Read"/> reads by <paramref name="Down"/>, as the run holds it.</summary>
    private sealed record Within(FlowRead Read, JsonNode? List, string Down) : Landing;

    /// <summary>Each item is a member of a join <paramref name="Origin"/> made, by its place among <paramref name="Members"/>.</summary>
    private sealed record Joined(FlowOrigin Origin, IReadOnlyList<(FlowExpression.Path Path, int At)> Members) : Landing;

    /// <summary>The way down goes on in the carried value <paramref name="Origin"/>, by <paramref name="Before"/>, then to the items.</summary>
    private sealed record Carried(FlowOrigin Origin, IReadOnlyList<FlowExpression.Segment> Before) : Landing;
}

/// <summary>What a text or a value read of the run, each path once, as it was read - and nothing more: the run is asked for nothing here.</summary>
/// <param name="reads">Each path read, as it is written, with what it read.</param>
internal sealed class FlowReadsKept(IReadOnlyDictionary<string, FlowRead> reads)
{
    /// <summary>Nothing read.</summary>
    public static FlowReadsKept None { get; } = new(new Dictionary<string, FlowRead>(StringComparer.Ordinal));

    /// <summary>Each path, with what it read.</summary>
    public IReadOnlyDictionary<string, FlowRead> ByPath => reads;

    /// <summary>Whether a value read here was carried on from an origin of its own, one nothing says the making of any more among them.</summary>
    public bool Carries => reads.Values.Any(read => read.From is not null);

    /// <summary>Each value read, and each the origins of those read, each once: on a stack of its own, however often a value was carried on.</summary>
    public IEnumerable<FlowValue> Values()
    {
        var seen = new HashSet<FlowOrigin>(ReferenceEqualityComparer.Instance);
        var pending = new Stack<FlowReadsKept>([this]);

        while (pending.TryPop(out var kept))
        {
            foreach (var read in kept.ByPath.Values)
            {
                Work.Step();

                if (read.Unread is null)
                {
                    yield return read.Value;
                }

                foreach (var origin in read.From?.Values ?? [])
                {
                    if (seen.Add(origin))
                    {
                        pending.Push(origin.Reads);
                    }
                }
            }
        }
    }

    /// <summary>What <paramref name="path"/> read, as the run held it.</summary>
    public FlowExpression.PathRead Read(FlowExpression.Path path)
    {
        var read = Of(path.Whole);

        return read.Read(read.Value);
    }

    /// <summary>What was read by <paramref name="path"/>, as it is written.</summary>
    /// <exception cref="UnresolvedReadException">It could not be read then.</exception>
    public FlowRead Of(string path)
    {
        var read = reads.GetValueOrDefault(path) ?? throw new InvalidOperationException($"'{path}' was not read while the run was asked");

        return read.Unread is { } why ? throw new UnresolvedReadException(why) : read;
    }

    /// <summary>The id of a handed thing <paramref name="name"/> read as the run held it, which names no place and stands whatever is told of the entry; null where it read anything else.</summary>
    /// <param name="name">The expression, as it is written.</param>
    public string? IdRead(string name)
    {
        var read = FlowExpression.Parse(name).Evaluate(Read).AsTemplateText();

        return string.Equals(KeptResults.IdsIn(read).FirstOrDefault(), read, StringComparison.Ordinal) ? read : null;
    }
}

/// <summary>
/// What a text or a value reads of the run as it is made, each path read once and kept, with where a carried value came from:
/// the one reader that keeps it, of a prompt and of every value carried on.
/// </summary>
/// <param name="read">Reads one path, as the run stands.</param>
internal sealed class FlowReads(Func<FlowExpression.Path, FlowExpression.PathRead> read)
{
    private readonly Dictionary<string, FlowRead> _reads = new(StringComparer.Ordinal);

    /// <summary>What was read so far.</summary>
    public FlowReadsKept Kept => new(_reads);

    /// <summary>What <paramref name="path"/> reads, read of the run the first time it is asked for alone.</summary>
    public FlowExpression.PathRead Read(FlowExpression.Path path)
    {
        var whole = path.Whole;

        if (!_reads.ContainsKey(whole))
        {
            try
            {
                _reads[whole] = Narrowed(path, read(path));
            }
            catch (UnresolvedReadException unread)
            {
                _reads[whole] = new(FlowValue.Missing, 0, null, unread.Message);
            }
        }

        return Kept.Read(path);
    }

    /// <summary>
    /// Reads each path of <paramref name="names"/> that was passed over - the side of a <c>??</c> or a join that was not
    /// needed, which another value may - so what reads them again is whole here.
    /// </summary>
    /// <param name="names">Each expression, as it is written.</param>
    /// <returns>Everything read, which asks the run for nothing.</returns>
    public FlowReadsKept Close(IEnumerable<string> names)
    {
        // An item a test looks into is of the list beside it, which is read there.
        foreach (var path in names.SelectMany(name => FlowExpression.Parse(name).Paths()).Where(path => path.Root != "it"))
        {
            try
            {
                _ = Read(path);
            }
            catch (UnresolvedReadException)
            {
                // Kept as what that name read, raised again where a reading comes to it: a refusal that hangs on what the run
                // holds - a bar or a text's file that does not read - for one refused for what it is was refused by the fill
                // before it read anything (FlowRefusedReads.Checked).
            }
        }

        return new(new Dictionary<string, FlowRead>(_reads, StringComparer.Ordinal));
    }

    /// <summary>
    /// What <paramref name="read"/> reached, gone down <paramref name="path"/> by the one walk (<see cref="FlowDown.Of"/>) as far
    /// as a red entry, whose members are told with it, or a carried value, whose origin says the rest: a value is kept no
    /// wider than the path needs it, the one entry an index names of a list rather than the list - copied once, where the
    /// walk ended, and not at all where it went down nothing (<see cref="FlowDown.Value"/>).
    /// </summary>
    private static FlowRead Narrowed(FlowExpression.Path path, FlowExpression.PathRead read)
    {
        if (read.Left is { } left)
        {
            return new(FlowValue.Of(left), read.Walked, read.From, Left: true);
        }

        var down = FlowDown.Of(read.Value, read.From, path.Steps, read.Walked);

        return new(down.Value, down.Walked, down.From);
    }
}

/// <summary>
/// What the values of a run are to one step, each made again of what a red entry is told as: a value read says each log as
/// the step may reach it, and one carried on is made again of what it read, as deep as it was carried - on a stack of its own,
/// each origin once.
/// </summary>
/// <param name="said">What a value the run held is for the step.</param>
internal sealed class FlowOriginsTold(Func<FlowValue, FlowValue> said)
{
    private readonly Dictionary<FlowOrigin, FlowValue> _told = new(ReferenceEqualityComparer.Instance);
    private readonly List<string> _untold = [];
    private readonly HashSet<string> _said = new(StringComparer.Ordinal);

    /// <summary>Why each value told as null was, a sentence each, once, in the order met: a work item read of a log the step may not be told, a value nothing says any more what it was read of, and one whose reading an operator refused of what the step is told.</summary>
    public IReadOnlyList<string> Untold => _untold;

    /// <summary>
    /// What <paramref name="written"/>, an expression that read <paramref name="reads"/>, is of what the step is told
    /// (<paramref name="read"/>): the one reading of one, of a prompt's placeholder and of a value carried on alike. Where
    /// that is nothing, the id of a handed thing it read as the run held it (<see cref="FlowReadsKept.IdRead"/>), else null;
    /// and null where an operator is given a value it does not take now, with why (<see cref="Untold"/>) - what the step is
    /// not told made it so, and nothing is wrong with the run.
    /// </summary>
    /// <param name="written">The expression, as it is written.</param>
    /// <param name="reads">What it read of the run.</param>
    /// <param name="read">Reads each path of <paramref name="reads"/> as the step is told it (<see cref="Of(FlowReadsKept)"/>).</param>
    public FlowValue Of(string written, FlowReadsKept reads, Func<FlowExpression.Path, FlowExpression.PathRead> read)
    {
        try
        {
            return FlowExpression.Parse(written).Evaluate(read) is { IsMissing: false, IsNull: false } value ? value : FlowValue.Of(reads.IdRead(written));
        }
        catch (UnresolvedReadException refused)
        {
            Say($"'{{{written}}}' is told as null, for this step is not told all it reads: {refused.Message}.");
            return FlowValue.Null;
        }
    }

    /// <summary>Takes <paramref name="why"/>, once however often it is met.</summary>
    private void Say(string why)
    {
        if (_said.Add(why))
        {
            _untold.Add(why);
        }
    }

    /// <summary>Reads each path of <paramref name="reads"/> as the step is told it, each asked for once.</summary>
    /// <param name="reads">What was read of the run.</param>
    public Func<FlowExpression.Path, FlowExpression.PathRead> Of(FlowReadsKept reads)
    {
        var finished = new Dictionary<string, FlowExpression.PathRead>(StringComparer.Ordinal);

        return path =>
        {
            var whole = path.Whole;

            if (!finished.TryGetValue(whole, out var told))
            {
                var read = reads.Of(whole);
                finished[whole] = told = read.Read(Of(read));
            }

            return told;
        };
    }

    /// <summary>What <paramref name="read"/> read, as the step is told it.</summary>
    private FlowValue Of(FlowRead read)
    {
        if (read.From is not { } from)
        {
            return said(read.Value);
        }

        if (from.TryGetValue(FlowRead.Whole, out var origin))
        {
            return Of(origin);
        }

        var value = said(read.Value).ToNode();

        foreach (var (name, member) in from)
        {
            if (value is JsonObject held && held.ContainsKey(name))
            {
                held[name] = Of(member).ToNode();
            }
        }

        return FlowValue.Of(value);
    }

    /// <summary>The value <paramref name="origin"/> is of, made again.</summary>
    private FlowValue Of(FlowOrigin origin)
    {
        if (_told.TryGetValue(origin, out var known))
        {
            return known;
        }

        // Each is looked at twice: what it read is made first, then it. None is read by what it read itself: one a record names
        // is numbered above those it read (FlowOriginKept.Problem), and one none names is made of origins made before it.
        var begun = new HashSet<FlowOrigin>(ReferenceEqualityComparer.Instance);
        var pending = new Stack<FlowOrigin>([origin]);

        while (pending.TryPeek(out var next))
        {
            Work.Step();

            if (_told.ContainsKey(next))
            {
                _ = pending.Pop();
            }
            else if (begun.Add(next))
            {
                foreach (var held in next.Reads.ByPath.Values.SelectMany(read => read.From?.Values ?? []).Where(held => !_told.ContainsKey(held)))
                {
                    pending.Push(held);
                }
            }
            else
            {
                _ = pending.Pop();
                _told[next] = Again(next);
            }
        }

        return _told[origin];
    }

    /// <summary>The value <paramref name="origin"/> is of, made again of what is told of each value it read; null where that is nothing.</summary>
    private FlowValue Again(FlowOrigin origin)
    {
        var read = Of(origin.Reads);

        switch (origin.Kind)
        {
            case FlowOriginKind.Text:
                return FlowTemplate.FillAroundSkills(origin.Written, name => Of(name, origin.Reads, read), spell: null, values: null, out _) is { } filled
                    ? FlowValue.Of(FlowTemplate.Joined(filled))
                    : FlowValue.Null;

            case FlowOriginKind.Asked:
                return FlowTemplate.FillAsked(origin.Written, name => FlowTemplate.Asked(read, by => Of(name, origin.Reads, by)), out _) is { } question ? FlowValue.Of(question) : FlowValue.Null;

            case FlowOriginKind.Joined:
                return FlowValue.Of(new JsonArray([.. origin.Reads.ByPath.Values.SelectMany(list => Of(list).ToNode() as JsonArray ?? []).Select(item => item?.Copy())]));

            case FlowOriginKind.Part:
                var logs = Of(origin.Reads.ByPath[FlowOrigin.PartLogs]).ToNode() as JsonArray;

                if (logs?.Contains(null) == false)
                {
                    return origin.Reads.ByPath[FlowOrigin.PartValue].Value;
                }

                // Logs that are lost are said so where they are told.
                if (logs is not null)
                {
                    Say("The work item is told as null, for this step's policy keeps it from a log the item was read of.");
                }

                return FlowValue.Null;

            case FlowOriginKind.Logs:
                return Of(origin.Reads.ByPath[FlowOrigin.PartLogs]);

            case FlowOriginKind.Lost:
                Say("A value the run carried on is told as null, for the session that made it ended before the run's records said what it was read of.");
                return FlowValue.Null;

            default:
                return Of(origin.Written, origin.Reads, read);
        }
    }
}
