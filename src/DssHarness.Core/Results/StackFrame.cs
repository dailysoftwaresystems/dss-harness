using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DssHarness.Core.Results;

/// <summary>
/// One frame of a stack a tool printed - a thrown error's call stack, a compiler's include or instantiation chain,
/// an awaited boundary a runtime marked - typed once so every digest holds one shape of it: the line as printed,
/// where it names a place, the symbol it names, what kind of frame it is, and whether its file is inside the tree.
/// </summary>
/// <param name="Text">The frame's line as the tool printed it, masked.</param>
/// <param name="File">The file the frame names, as the tool gave it, the path made relative to the tree where it is inside it; null where it names none.</param>
/// <param name="Line">The line the frame names; null where it names none.</param>
/// <param name="Column">The column the frame names; null where it names none.</param>
/// <param name="Module">The assembly, library, package or binary the frame names; null where it names none.</param>
/// <param name="Symbol">The frame's function as printed - <c>Namespace.Class.Method</c>, <c>ns::f&lt;T&gt;</c>; null where it names none. The declaration the tree's graph holds at its line is its <see cref="StackFrame.Declaration"/>, said beside it in the record (<see cref="StackFrame.SymbolSaid"/>).</param>
/// <param name="Kind">Which kind of frame it is: <c>call</c>, <c>include</c>, <c>instantiation</c>, <c>macro</c> or <c>async</c>.</param>
/// <param name="InTree">Whether the tree holds the frame's file (<see cref="ResultDigest.WithInTree(Func{string, string?}, Func{string, string, string?})"/>); false where it names no file.</param>
public sealed record StackFrame(
    string Text,
    string? File = null,
    int? Line = null,
    int? Column = null,
    string? Module = null,
    string? Symbol = null,
    string Kind = "call",
    bool InTree = false)
{
    /// <summary>The kinds a frame can be.</summary>
    public static readonly IReadOnlyList<string> Kinds = ["call", "include", "instantiation", "macro", "async"];

    /// <summary>
    /// The declaration enclosing the frame's line as the tree's graph holds it - its kind, its qualified name, the node's
    /// handle - joined where the graph is (<see cref="ResultDigest.Declared"/>) for a frame in the tree; null where none
    /// was joined: a frame outside the tree, a digest no graph was asked of, a line the graph holds no declaration at.
    /// </summary>
    public EnclosingDeclaration? Declaration { get; init; }

    /// <summary>
    /// The frame's symbol as a record says it: the function as printed and, in brackets after it, the declaration the
    /// tree's graph holds at its line (<see cref="EnclosingDeclaration.Said"/>) - the declaration alone where the frame
    /// printed no function, the function alone where none was joined; null where neither is. What a digest's document
    /// writes as the frame's symbol, and reads back as its symbol.
    /// </summary>
    public string? SymbolSaid
        => Declaration is not { } declared ? Symbol
            : Symbol is { } printed ? $"{printed} [{declared.Said()}]"
            : declared.Said();

    /// <summary>What is wrong with this frame; null when nothing is.</summary>
    public string? Problem()
        => string.IsNullOrWhiteSpace(Text) ? "a frame holds no line"
            : !Kinds.Contains(Kind, StringComparer.Ordinal) ? $"'{Kind}' is not a kind a frame is"
            : Line is < 1 ? $"a frame names line {Line?.ToString(CultureInfo.InvariantCulture)}"
            : Column is < 1 ? $"a frame names column {Column?.ToString(CultureInfo.InvariantCulture)}"
            : null;
}


/// <summary>
/// One level of a thrown error's chain, as every record of it keeps it: its type, its message and its own stack, every
/// frame the tool printed. The error itself is level 0 (<see cref="ExceptionRecord"/>) and each cause is a row of its own
/// (<see cref="ExceptionCause"/>), never a record nested inside another, so a chain of any depth is so many rows. What one
/// level must hold is checked here, once, for both.
/// </summary>
/// <param name="Type">The exception's or error's type as printed (<c>InvalidOperationException</c>, <c>panic</c>); never empty.</param>
/// <param name="Message">The message as printed, masked; empty where the error printed none, as a JVM's bare <c>NullPointerException</c> and a Python <c>AssertionError</c> may.</param>
/// <param name="Stack">The stack the tool printed for this level, innermost first, every frame of it as the tool printed it; empty where none was.</param>
public abstract record ThrownLevel(string Type, string Message, IReadOnlyList<StackFrame> Stack)
{
    /// <summary>
    /// How many frames of <see cref="Stack"/> an earlier release's digest left out of its middle, after its first
    /// <see cref="StackTrace.EarlierCutAfter"/> - which the log still holds: read from such a digest and said again, never
    /// made by this build, which keeps every frame; 0 where none were.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int StackCut { get; init; }

    /// <summary>
    /// How many causes below this level an earlier release's digest left out, every one below it counted: read from such a
    /// digest and said again, never made by this build, which keeps every cause; 0 where none were.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int CausesCut { get; init; }

    /// <summary>What is wrong with this level alone, its frames among it; null when nothing is.</summary>
    internal string? LevelProblem()
        => string.IsNullOrWhiteSpace(Type) ? "an exception names no type"
            : StackCut < 0 || CausesCut < 0 ? "it says a negative cut"
            : Stack.Select(frame => frame.Problem()).FirstOrDefault(wrong => wrong is not null);
}

/// <summary>
/// A cause of a thrown error, one row of its chain (<see cref="ExceptionRecord.Causes"/>): an inner exception, a
/// <c>Caused by:</c>, one of an aggregate's - its level, its type, its message and its own stack.
/// </summary>
/// <param name="Level">How far below the error it stands: 1 for a cause of the error itself, one more for each cause between them.</param>
/// <param name="Type">The cause's type as printed; never empty.</param>
/// <param name="Message">The cause's message as printed, masked; empty where it printed none.</param>
/// <param name="Stack">The cause's own stack, innermost first, every frame of it; empty where none was printed.</param>
public sealed record ExceptionCause(int Level, string Type, string Message, IReadOnlyList<StackFrame> Stack)
    : ThrownLevel(Type, Message, Stack);

/// <summary>
/// A thrown error, typed: its type, its message, the stack the tool printed for it - the chain's level 0 - and its causes,
/// the inner exceptions or cause chain, as rows of their own, each carrying its level (<see cref="ExceptionCause"/>). The
/// rows stand in the chain's order, each cause after the error or cause it caused and before that one's next sibling, so
/// an aggregate's causes stand side by side at one level and the chain is told whole by the levels alone; no row holds
/// another, so a chain of any depth is so many rows and is read, written and checked in work linear in them. The one owner
/// of the chain: it is made here (<see cref="Of"/>, <see cref="Chained"/>), each level changed here
/// (<see cref="WithEachLevel"/>), and checked here (<see cref="Problem"/>). One shape is read by a test failure, by a run
/// check's failure and by a step attempt of the engine's that ended in an error it did not expect.
/// </summary>
/// <param name="Type">The exception's or error's type as printed; never empty.</param>
/// <param name="Message">The message as printed, masked; empty where the error printed none.</param>
/// <param name="Stack">The stack the tool printed for it, innermost first, every frame of it as the tool printed it; empty where none was.</param>
/// <param name="Causes">Its causes, one row each, in the chain's order, each carrying its level; empty where it names none.</param>
[JsonConverter(typeof(ExceptionRecordJson))]
public sealed record ExceptionRecord(string Type, string Message, IReadOnlyList<StackFrame> Stack, IReadOnlyList<ExceptionCause> Causes)
    : ThrownLevel(Type, Message, Stack)
{
    /// <summary>
    /// What is wrong with this record; null when nothing is: each level as <see cref="ThrownLevel.LevelProblem"/> holds it,
    /// and each cause's level from 1 to one below the row before it - a cause below none, or one that skips a level, tells no
    /// chain. One pass over the rows.
    /// </summary>
    public string? Problem()
    {
        var above = 0;

        foreach (var row in Levels())
        {
            Work.Step();

            if (row.LevelProblem() is { } wrong)
            {
                return wrong;
            }

            if (row is ExceptionCause cause)
            {
                if (cause.Level < 1 || cause.Level > above + 1)
                {
                    return $"a cause at level {cause.Level.ToString(CultureInfo.InvariantCulture)} follows a row at level {above.ToString(CultureInfo.InvariantCulture)}, where a cause stands at level 1 or more and at most one below the row before it";
                }

                above = cause.Level;
            }
        }

        return null;
    }

    /// <summary>Every level of the chain in its order: this record's own, level 0, then each cause.</summary>
    public IEnumerable<ThrownLevel> Levels()
    {
        yield return this;

        foreach (var cause in Causes)
        {
            yield return cause;
        }
    }

    /// <summary>
    /// This chain with each level's stack made anew by <paramref name="stack"/> and, where it is given, each level's message
    /// by <paramref name="message"/> - every level once, each keeping its place and its level.
    /// </summary>
    /// <param name="stack">What a level's stack becomes.</param>
    /// <param name="message">What a level's message becomes; none where messages stay as they are.</param>
    public ExceptionRecord WithEachLevel(Func<IReadOnlyList<StackFrame>, IReadOnlyList<StackFrame>> stack, Func<string, string>? message = null)
    {
        ArgumentNullException.ThrowIfNull(stack);

        return this with
        {
            Message = message is null ? Message : message(Message),
            Stack = stack(Stack),
            Causes = [.. Causes.Select(cause => cause with { Message = message is null ? cause.Message : message(cause.Message), Stack = stack(cause.Stack) })],
        };
    }

    /// <summary>
    /// The chain of <paramref name="outermostFirst"/>: the error, then its cause, then that one's cause - each level the cause
    /// of the one before it, the first at level 0 and each after it one level further down. The one making of a chain read
    /// as a run of causes, whichever form printed it.
    /// </summary>
    /// <param name="outermostFirst">The chain's levels, the error itself first; at least one.</param>
    /// <exception cref="ArgumentException"><paramref name="outermostFirst"/> holds no level.</exception>
    public static ExceptionRecord Chained(IReadOnlyList<(string Type, string Message, IReadOnlyList<StackFrame> Stack)> outermostFirst)
    {
        ArgumentNullException.ThrowIfNull(outermostFirst);

        if (outermostFirst.Count == 0)
        {
            throw new ArgumentException("A chain holds no error.", nameof(outermostFirst));
        }

        var (type, message, stack) = outermostFirst[0];
        var causes = new List<ExceptionCause>(outermostFirst.Count - 1);

        for (var at = 1; at < outermostFirst.Count; at++)
        {
            causes.Add(new ExceptionCause(at, outermostFirst[at].Type, outermostFirst[at].Message, outermostFirst[at].Stack));
        }

        return new ExceptionRecord(type, message, stack, causes);
    }

    /// <summary>
    /// The record of <paramref name="thrown"/>, as the engine keeps an error it did not expect: its type, its message, its
    /// stack as the runtime prints it - read by the one owner of the .NET frame form - and each inner exception a row after
    /// the one it caused, an aggregate's every one side by side at one level, every level and every frame kept. Its frames
    /// are the tool's own and in no tree of the run's.
    /// </summary>
    /// <param name="thrown">The exception.</param>
    public static ExceptionRecord Of(Exception thrown)
    {
        ArgumentNullException.ThrowIfNull(thrown);

        // Each exception once, however its chain loops back on itself - a cause already met is no deeper cause - and the
        // chain walked on a stack of its own, each cause taken after the one it caused and before that one's next sibling:
        // a row a cause, at any depth, in one pass.
        var met = new HashSet<Exception>(ReferenceEqualityComparer.Instance) { thrown };
        var waiting = new Stack<(Exception Exception, int Level)>();
        var causes = new List<ExceptionCause>();

        Wait(thrown, 1);

        while (waiting.TryPop(out var next))
        {
            Work.Step();
            causes.Add(new ExceptionCause(next.Level, TypeOf(next.Exception), next.Exception.Message, FramesOf(next.Exception)));
            Wait(next.Exception, next.Level + 1);
        }

        return new ExceptionRecord(TypeOf(thrown), thrown.Message, FramesOf(thrown), causes);

        void Wait(Exception exception, int level)
        {
            IEnumerable<Exception> inner = exception is AggregateException aggregate ? aggregate.InnerExceptions : exception.InnerException is { } one ? [one] : [];
            IReadOnlyList<Exception> unmet = [.. inner.Where(met.Add)];

            for (var at = unmet.Count - 1; at >= 0; at--)
            {
                waiting.Push((unmet[at], level));
            }
        }

        static string TypeOf(Exception exception) => exception.GetType().FullName ?? exception.GetType().Name;

        static IReadOnlyList<StackFrame> FramesOf(Exception exception) => StackForms.DotNetFramesOf(Text.LineEnds.Lines(exception.StackTrace ?? string.Empty));
    }
}

/// <summary>
/// An exception record as every record that keeps one writes and reads it - a step attempt's, a run's failure's - through the
/// digest's one writer and reader of a thrown error (<see cref="ResultDigest.Thrown"/>, <see cref="ResultDigest.ExceptionOf"/>):
/// one shape everywhere, its causes written only where there are any, an earlier release's nested chain read into the rows,
/// and a record whose levels tell no chain refused as it is read (<see cref="ExceptionRecord.Problem"/>).
/// </summary>
internal sealed class ExceptionRecordJson : JsonConverter<ExceptionRecord>
{
    /// <inheritdoc/>
    public override ExceptionRecord Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using var value = Json.JsonDepth.ParseValue(ref reader);
        var read = ResultDigest.ExceptionOf(Json.JsonDepth.ParseNode(value.RootElement.GetRawText()) ?? throw new JsonException("an exception is null"), text => text);

        return read.Problem() is { } wrong ? throw new JsonException(wrong) : read;
    }

    /// <inheritdoc/>
    public override void Write(Utf8JsonWriter writer, ExceptionRecord value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(value);

        ResultDigest.Thrown(value).WriteTo(writer, options);
    }
}

/// <summary>What a stack an earlier release's digest cut is read by.</summary>
public static class StackTrace
{
    /// <summary>
    /// Where an earlier release's digest cut a stack it held: after its first 48 frames, the last 16 kept after the cut. A
    /// fact of that release's form, read to say the cut where it stood (<see cref="ThrownLevel.StackCut"/>); this build keeps
    /// every frame and cuts none.
    /// </summary>
    public const int EarlierCutAfter = 48;
}
