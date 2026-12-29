using System.Globalization;
using System.Text;
using DssHarness.Core.Output;

namespace DssHarness.Core.Agents;

/// <summary>
/// The bounds of the engine's compaction, each with its default (<c>agentContext.compaction</c>).
/// </summary>
/// <param name="ReducedChars">
/// The most characters of the compaction record's reduced part, as far as giving the oldest messages by reference makes it
/// fit - every step reading them by their ids.
/// </param>
/// <param name="CallInputChars">The most characters of a call's input in a reduced line, which names the whole of a longer one by the id <c>read_result</c> gives it by.</param>
public sealed record AgentCompactionBounds(int ReducedChars = AgentCompactionBounds.DefaultReducedChars, int CallInputChars = AgentCompactionBounds.DefaultCallInputChars)
{
    /// <summary>The most characters of the reduced part where <c>reducedChars</c> says none.</summary>
    public const int DefaultReducedChars = 200_000;

    /// <summary>The most characters of a call's input in a reduced line where <c>callInputChars</c> says none.</summary>
    public const int DefaultCallInputChars = 400;

    /// <summary>How many of the last iterations a compaction keeps word for word, whatever their size: the rule of the record it makes.</summary>
    public const int LastIterations = 3;

    /// <summary>The bounds the configuration gives, each at its default where it says none.</summary>
    /// <param name="config">The <c>agentContext.compaction</c> entry; null where the configuration declares none.</param>
    public static AgentCompactionBounds Of(Configuration.AgentCompactionConfig? config)
        => new(config?.ReducedChars ?? DefaultReducedChars, config?.CallInputChars ?? DefaultCallInputChars);
}

/// <summary>
/// What one compaction made of an attempt: the compaction record itself - the first message of the conversation it
/// begins - and how much of the attempt it kept word for word and reduced, in iterations and in characters, which the
/// <see cref="Compacted"/> event of the run begun from it says.
/// </summary>
/// <param name="Record">The compaction record, whole.</param>
/// <param name="KeptWordForWord">How many of the last iterations it kept word for word.</param>
/// <param name="Reduced">How many iterations it reduced.</param>
/// <param name="SizeBefore">The size of what it reduced, as the stream held it.</param>
/// <param name="SizeAfter">The size of the record it made of it.</param>
public sealed record AgentCompacted(string Record, int KeptWordForWord, int Reduced, long SizeBefore, long SizeAfter)
{
    /// <summary>The conversation the compaction leaves: the last session the attempt's stream names; null where it names none.</summary>
    public string? Left { get; init; }

    /// <summary>Why the conversation was compacted, as the <see cref="Compacted"/> event of the run begun from it says.</summary>
    public string Why { get; init; } = AgentCompaction.AnsweredCompact;

    /// <summary>
    /// Whether the record is carried before a task of its own - the run's continuation, a side-task's next message its
    /// task - rather than being the new conversation's first message whole, the task again at its end, as a step's
    /// answer <c>compact</c> begins one. Either way it stands in place of any continuation the request carries.
    /// </summary>
    public bool BeforeItsTask { get; init; }
}

/// <summary>
/// The engine's compaction: a reduction the engine works out from the stored stream, the same
/// input always giving the same output, no model in it - the run context and the task whole as they were sent, the
/// handoff the agent answered as the conversation ended, where it said its work stands (<see cref="AgentStanding"/>) and the files its tree says it changed, the
/// last iterations word for word by the continuation record's rule, every earlier message of the agent its text whole
/// with its thinking left out, every earlier call one line, every earlier result left out, and every message the
/// engine sent since the first whole - where that is more than the reduced part's bound, the oldest of the agent's
/// messages given by reference instead, each by the id <c>read_result</c> gives it whole by
/// (<see cref="StoredStream.MessageId"/>), kept whole among the results of the step the record begins a conversation of as
/// the compaction names it (<see cref="Runtime.KeptResults.KeepMessage"/>), never cut - every step is offered <c>read_result</c>, which reads its own
/// conversation's records - so no record passes its bound for the step it is given to. Of an attempt that handed itself off
/// before, only what came since that handoff is told so, beside the newest: what the newest covers is named by one id, and
/// what the engine said then that binds still (<see cref="Binds"/>) told whole, so a record holds one conversation's work
/// however many there were. And where a handoff ended the conversation, none of its iterations stands word for word: the
/// handoff was written with them in view too, and they are kept with the rest. It begins a new
/// conversation, on every client: the record is the first message of one, and the old is kept whole and never sent again.
/// </summary>
public static class AgentCompaction
{
    /// <summary>The head of a compaction record, as it says what it is.</summary>
    public const string SaysWhatItIs = "This conversation was compacted by the engine at iteration ";

    /// <summary>Why a step's conversation is compacted, as the <see cref="Compacted"/> event says it.</summary>
    public const string AnsweredCompact = "the conversation filled its model's context, and its limit's question was answered compact";

    /// <summary>Why a side-task's conversation is compacted, as the <see cref="Compacted"/> event says it.</summary>
    public const string OutgrewItsContext = "the conversation outgrew its model's context";

    /// <summary>
    /// Works the compaction of an attempt out: the record, and how much of the attempt it kept and reduced, its last
    /// <see cref="AgentCompactionBounds.LastIterations"/> iterations word for word. The same events always give the same
    /// record. An attempt compacted before is reduced whole all the same: the record that began its newest conversation
    /// stands for the items before it, which the attempt's events hold themselves, so each record is the attempt's first
    /// prompt and its items once, never the records before it again.
    /// </summary>
    /// <param name="attempt">The attempt's events (<see cref="AgentAttempt.Of"/>): every run of it, from its first prompt on.</param>
    /// <param name="bounds">The compaction's bounds.</param>
    /// <param name="ground">The ground of the step the record begins a conversation of: what tells it where a call's whole result is (<see cref="Runtime.KeptPlaces"/>).</param>
    /// <param name="kept">The results of the conversation the record begins, where each message it gives by reference is kept whole (<see cref="Runtime.KeptResults.KeepMessage"/>).</param>
    /// <param name="changed">The files the agent's work has changed so far, as its tree says, said after where it stands; null where none is said - an agent that only reads, a side-task.</param>
    public static AgentCompacted Reduce(IReadOnlyList<AgentEvent> attempt, AgentCompactionBounds bounds, Policy.AgentPolicyGround ground, Runtime.KeptResults kept, IReadOnlyList<string>? changed = null)
        => Reduce(attempt, bounds, ground, kept, AgentCompactionBounds.LastIterations, changed);

    /// <summary>
    /// The compaction of an attempt, its last <paramref name="last"/> iterations word for word: the one reduction
    /// <see cref="Reduce(IReadOnlyList{AgentEvent}, AgentCompactionBounds, Policy.AgentPolicyGround, Runtime.KeptResults, IReadOnlyList{string})"/> gives, and the tests'
    /// way to hold the iterations kept apart from the rest.
    /// </summary>
    internal static AgentCompacted Reduce(IReadOnlyList<AgentEvent> attempt, AgentCompactionBounds bounds, Policy.AgentPolicyGround ground, Runtime.KeptResults kept, int last, IReadOnlyList<string>? changed = null)
    {
        ArgumentNullException.ThrowIfNull(attempt);

        // The first prompt as it was sent - the run context and the task whole; the calls' answers, joined to the
        // messages that made them; and the attempt's items in the stream's order, the engine's messages among the
        // agent's iterations, each turn numbered across the attempt's runs.
        return Reduce(
            AgentAttempt.Items(attempt),
            attempt.OfType<SessionStarted>().LastOrDefault(started => started.SessionId is { Length: > 0 })?.SessionId,
            bounds,
            ground,
            kept,
            last,
            changed);
    }

    /// <summary>
    /// The compaction of an attempt already read as items (<see cref="AgentAttempt.Items"/>), its last
    /// <paramref name="last"/> iterations word for word: the one rule both forms keep. Its work is what the record it makes
    /// holds - the items and answers it carries - so a reading that keeps an attempt's items as its events come (a
    /// side-task's conversation) compacts it without reading its events again.
    /// </summary>
    /// <param name="read">The attempt's items.</param>
    /// <param name="session">The last session the attempt names a stored conversation by; null where it names none.</param>
    /// <param name="bounds">The compaction's bounds.</param>
    /// <param name="ground">The ground of the step the record begins a conversation of.</param>
    /// <param name="kept">The results of the conversation the record begins, where each message it gives by reference is kept whole.</param>
    /// <param name="last">How many of the last iterations it keeps word for word.</param>
    /// <param name="changed">The files the agent's work has changed so far, as its tree says; null where none is said.</param>
    internal static AgentCompacted Reduce(AgentAttemptItems read, string? session, AgentCompactionBounds bounds, Policy.AgentPolicyGround ground, Runtime.KeptResults kept, int last = AgentCompactionBounds.LastIterations, IReadOnlyList<string>? changed = null)
    {
        ArgumentNullException.ThrowIfNull(read);
        ArgumentNullException.ThrowIfNull(bounds);
        ArgumentNullException.ThrowIfNull(ground);
        ArgumentNullException.ThrowIfNull(kept);

        var first = read.First;
        var answers = read.Answers;
        var told = ToldOn(read.Items);
        var items = told.Since;
        var covered = told.Ended.Take(told.WentOn ? told.Ended.Count : told.Ended.Count - 1).SelectMany(part => part.Items).ToList();
        var sizeBefore = covered.Concat(items).Sum(item => (long)(item.Engine?.Text.Length ?? (item.Agent!.Text.Length + (item.Agent.Thinking?.Length ?? 0))))
            + answers.Values.Sum(answer => (long)(answer.Result.Length + answer.Input.Length));

        // The last iterations word for word; the items before them are the reduced, after what still binds of what the
        // engine said in the conversations a handoff covers. Where a handoff ended the conversation none stands word for word:
        // it was written with the last ones in view as with every other, and they are kept with them.
        var agents = items.Where(item => item.Agent is not null).ToList();
        var ended = told.Handoff is not null && !told.WentOn;
        var lastKept = ended ? 0 : Math.Min(Math.Max(0, last), agents.Count);
        var before = items.Take(FirstOfTheLast(items, agents, lastKept)).ToList();
        List<AgentAttemptItem> reducedItems = [.. covered.Where(Binds), .. before];
        var places = Runtime.KeptPlaces.OfCalls(ground);
        var earlier = KeepEnded(told.Ended, read, places, kept);

        // Where the reduced part is over its bound, the oldest messages of the agent are given by reference instead,
        // oldest first, until it fits - each kept whole among the conversation's results, once, by the id read_result gives
        // it by - and the record says how many were. Nothing of one is cut. A reference changes its message's line alone, by what the
        // message and its reference each take, so how many it takes is found in one pass over the messages, and the part
        // is written once more at most - never again whole for each message given by reference. Every step reads it by its id:
        // read_result is offered to every step, for its own conversation's records.
        var (reduced, given) = Reduced(reducedItems, answers, bounds, referenced: 0, places);
        var referenced = 0;

        if (reduced.Length > bounds.ReducedChars)
        {
            long length = reduced.Length;

            foreach (var agent in reducedItems.Select(item => item.Agent).OfType<AssistantMessage>())
            {
                if (length <= bounds.ReducedChars)
                {
                    break;
                }

                Work.Step();
                length -= agent.Text.TrimEnd().Length - Reference(agent.Text).Length;
                referenced++;
            }

            (reduced, given) = Reduced(reducedItems, answers, bounds, referenced, places);
        }

        // Each text the walk that wrote the part gave by reference, a message or a call's input, kept where read_result reads
        // it, its file alone: never the stream again, and never a second walk deciding which those were.
        foreach (var text in given)
        {
            _ = kept.KeepMessage(text);
        }

        var written = new StringBuilder();
        var iteration = (agents.Count > 0 ? agents[^1] : covered.LastOrDefault(item => item.Agent is not null))?.Turn ?? 0;
        var reducedTo = (before.Count > 0 ? before[^1] : covered.LastOrDefault())?.Turn ?? 0;
        written.AppendLine(CultureInfo.InvariantCulture, $"{SaysWhatItIs}{iteration}. Everything up to iteration {reducedTo} is reduced to what you wrote and what you called{(ended ? "." : string.Create(CultureInfo.InvariantCulture, $"; the last {lastKept} iterations are word for word."))}");
        written.AppendLine();
        written.AppendLine("The run context and the task, as they were sent:");
        written.AppendLine();
        written.AppendLine(first.TrimEnd());
        written.AppendLine();

        // Where the work stands, before all that led there: the handoff it answered, its own account where it kept one since,
        // then what its tree says.
        var handed = told.Handoff is not { Handoff: { } handoff } left ? null
            : $"{(told.WentOn ? string.Create(CultureInfo.InvariantCulture, $"What you left for yourself at iteration {left.Turn}, before what follows below:") : "What you left for yourself as the conversation before this one ended:")}{Environment.NewLine}{handoff.Trim()}";

        foreach (var stands in new[] { handed, AgentStanding.Of(read with { Items = told.Handoff is null || told.WentOn ? items : [] }), Changed(changed, bounds, kept) }.OfType<string>())
        {
            written.AppendLine(stands);
            written.AppendLine();
        }

        if (earlier is { } id)
        {
            written.AppendLine(CultureInfo.InvariantCulture, $"{(told.WentOn ? string.Create(CultureInfo.InvariantCulture, $"The work before that is left out here, up to iteration {told.Ended[^1].Ended.Turn}: what you left for yourself tells what of it counts. It is kept") : "All of the work so far is kept")} word for word, each call with its input and its result: {Runtime.AgentTools.ReadResult} with id '{id}' gives the last conversation of it a page at a time{(told.Ended.Count > 1 ? ", and that names the one before" : string.Empty)}.");
            written.AppendLine();
        }

        if (reducedItems.Count > 0)
        {
            written.AppendLine((ended, told.Ended.Count) switch
            {
                (true, 1) => "Reduced, everything up to here:",
                (true, _) => "Reduced, what the engine told you before the conversation that just ended, and all of that one:",
                (_, 0) => "Reduced, everything up to the last iterations:",
                _ => "Reduced, what the engine told you before that and everything since, up to the last iterations:",
            });
            written.AppendLine();
            written.Append(reduced.TrimEnd());
            written.AppendLine();

            if (referenced > 0)
            {
                written.AppendLine();
                written.AppendLine(CultureInfo.InvariantCulture, $"{referenced} of the oldest messages are given by reference, each whole: {Runtime.AgentTools.ReadResult} with the id it names gives it a page at a time.");
            }

            written.AppendLine();
        }

        if (!ended)
        {
            written.AppendLine("The last iterations, word for word:");
            written.AppendLine();
            written.Append(AgentContinuation.WordForWord(read with { Items = items }, lastKept, places).TrimEnd());
            written.AppendLine();
            written.AppendLine();
        }

        written.AppendLine("The task again:");
        written.AppendLine();
        written.Append(first.TrimEnd());

        var record = written.ToString();

        return new AgentCompacted(record, lastKept, covered.Count(item => item.Agent is not null) + agents.Count - lastKept, sizeBefore, record.Length)
        {
            Left = session,
        };
    }

    /// <summary>
    /// The attempt's items by what a handoff tells of them (<see cref="AgentAttemptItem.Handoff"/>): the newest handoff stands,
    /// written with every item before it in view. So what an earlier handoff ended is covered - the newest was written by
    /// a conversation that had been given that one - and what came since it is told: the conversation the newest ended, or,
    /// where the agent wrote on after the newest, what it wrote since. An attempt that left no handoff is told whole.
    /// </summary>
    /// <param name="Handoff">The newest handoff; null where there is none.</param>
    /// <param name="WentOn">Whether the agent wrote on after it.</param>
    /// <param name="Ended">The conversations a handoff ended, oldest first: each one's items, and that handoff.</param>
    /// <param name="Since">The items told.</param>
    private sealed record Told(AgentAttemptItem? Handoff, bool WentOn, IReadOnlyList<(IReadOnlyList<AgentAttemptItem> Items, AgentAttemptItem Ended)> Ended, IReadOnlyList<AgentAttemptItem> Since);

    /// <summary>The attempt's items as <see cref="Told"/> says them, in one walk.</summary>
    private static Told ToldOn(IReadOnlyList<AgentAttemptItem> items)
    {
        var ended = new List<(IReadOnlyList<AgentAttemptItem> Items, AgentAttemptItem Ended)>();
        var part = new List<AgentAttemptItem>();

        foreach (var item in items)
        {
            Work.Step();

            if (item.Handoff is null)
            {
                part.Add(item);
                continue;
            }

            ended.Add((WithoutTheAsking(part, answered: true), item));
            part = [];
        }

        var last = WithoutTheAsking(part, answered: false);

        if (ended.Count == 0)
        {
            return new Told(null, WentOn: false, [], last);
        }

        return last.Any(item => item.Agent is not null)
            ? new Told(ended[^1].Ended, WentOn: true, ended, last)
            : new Told(ended[^1].Ended, WentOn: false, ended, [.. ended[^1].Items, .. last]);
    }

    /// <summary>
    /// The items without the asking of a handoff, which is no word to go on by - it tells the agent to stop - and, where it was
    /// <paramref name="answered"/>, without the message that answered it, which the handoff gives.
    /// </summary>
    private static IReadOnlyList<AgentAttemptItem> WithoutTheAsking(List<AgentAttemptItem> items, bool answered)
    {
        var asked = items.FindLastIndex(item => item.Engine is { Which: AgentMessageKind.HandoffQuestion });

        return asked < 0
            ? items
            : [.. items.Where((item, at) => item.Engine is not { Which: AgentMessageKind.HandoffQuestion }
                && !(answered && at > asked && item.Agent is { Calls.Count: 0 }))];
    }

    /// <summary>
    /// Whether an item a handoff covers is told all the same: what the engine said that binds the work however long ago it was
    /// said - a person's words and answers, a plan update, a note about the code. What it said of an answer of that time - a
    /// repair, a nudge to go on, no tools now, the envelope, which every conversation is told, the effort - is over.
    /// </summary>
    private static bool Binds(AgentAttemptItem item)
        => item.Engine is { Which: AgentMessageKind.FirstPrompt or AgentMessageKind.ChatMessage or AgentMessageKind.PlanUpdate or AgentMessageKind.Note };

    /// <summary>
    /// Keeps each conversation a handoff ended where <c>read_result</c> reads it, word for word - nothing of it is cut, for it is given
    /// a page at a time, and only to an agent that asks - with the handoff that ended it and the id of the part before: so the record names the last alone, however many there are.
    /// Answers its id; null where no handoff ended one.
    /// </summary>
    private static string? KeepEnded(IReadOnlyList<(IReadOnlyList<AgentAttemptItem> Items, AgentAttemptItem Ended)> parts, AgentAttemptItems read, Runtime.KeptPlaces places, Runtime.KeptResults kept)
    {
        string? id = null;

        foreach (var (items, ended) in parts)
        {
            var part = new StringBuilder();
            part.AppendLine(id is null ? "This is where the work began." : $"The conversation before this one: {Runtime.AgentTools.ReadResult} with id '{id}'.");
            part.AppendLine();
            part.AppendLine(AgentContinuation.EveryWord(read with { Items = items }, places));
            part.AppendLine();
            part.AppendLine(CultureInfo.InvariantCulture, $"What you left for yourself as it ended, at iteration {ended.Turn}:");
            part.Append(ended.Handoff!.Trim());
            id = kept.KeepMessage(part.ToString());
        }

        return id;
    }

    /// <summary>
    /// The files the work has changed so far, a line each, as the tree says them; null where none is said. A list past the
    /// reduced part's bound is given by reference, kept whole where <c>read_result</c> reads it, as a message past it is.
    /// </summary>
    private static string? Changed(IReadOnlyList<string>? changed, AgentCompactionBounds bounds, Runtime.KeptResults kept)
    {
        if (changed is null)
        {
            return null;
        }

        if (changed.Count == 0)
        {
            return "Your work has changed no file so far, as its tree says.";
        }

        var paths = string.Join(Environment.NewLine, changed);

        if (paths.Length > bounds.ReducedChars)
        {
            _ = kept.KeepMessage(paths);
            paths = Reference(paths);
        }

        return $"The files your work has changed so far, as its tree says; view one again here before you edit it:{Environment.NewLine}{paths}";
    }

    /// <summary>The place in <paramref name="items"/> the last <paramref name="kept"/> iterations begin at: everything before it is the reduced part.</summary>
    private static int FirstOfTheLast(IReadOnlyList<AgentAttemptItem> items, List<AgentAttemptItem> agents, int kept)
    {
        if (agents.Count == 0 || kept == 0)
        {
            return items.Count;
        }

        var first = agents[^kept];

        for (var at = 0; at < items.Count; at++)
        {
            if (ReferenceEquals(items[at], first))
            {
                return at;
            }
        }

        return items.Count;
    }

    /// <summary>
    /// The reduced part: every earlier message of the agent its text whole (its thinking left out, and its first
    /// <paramref name="referenced"/> oldest given by reference), each call of it one line - the paths its input names said
    /// after it to a step told paths (<see cref="Runtime.KeptPlaces.Paths"/>) - every result left out, the engine's
    /// messages since the first whole, in the stream's order; and the texts it gave by reference, messages and the inputs past their bound, in its
    /// order, for the compaction to keep where <c>read_result</c> reads them - the one walk that says which they are.
    /// </summary>
    private static (string Text, List<string> Referenced) Reduced(IReadOnlyList<AgentAttemptItem> items, IReadOnlyDictionary<string, ToolCallFinished> answers, AgentCompactionBounds bounds, int referenced, Runtime.KeptPlaces places)
    {
        var written = new StringBuilder();
        var given = new List<string>(referenced);
        var agents = 0;

        foreach (var item in items)
        {
            Work.Step();

            if (item.Engine is { } engine)
            {
                written.AppendLine(AgentContinuation.EngineSaid);
                written.AppendLine(engine.Text.TrimEnd());
                continue;
            }

            var agent = item.Agent!;
            var byReference = agents < referenced;
            var text = byReference ? Reference(agent.Text) : agent.Text.TrimEnd();
            agents++;

            if (byReference)
            {
                given.Add(agent.Text);
            }

            written.AppendLine(CultureInfo.InvariantCulture, $"iteration {item.Turn}: {text}");

            foreach (var call in agent.Calls)
            {
                var answered = answers.TryGetValue(call.Id, out var finished) ? finished : null;
                var input = answered?.Input ?? string.Empty;

                written.AppendLine(CultureInfo.InvariantCulture, $"  call {call.Id} ({call.Name}): {Input(input, bounds, given)}{How(answered)}{(places.Paths ? PathOf(input) : string.Empty)}");
            }
        }

        return (written.ToString(), given);
    }

    /// <summary>A message of the agent's given by reference: how long it is, and the id <c>read_result</c> gives it whole by.</summary>
    private static string Reference(string text)
        => string.Create(CultureInfo.InvariantCulture, $"[a message of {text.Length:N0} characters, given whole by {Runtime.AgentTools.ReadResult} with id '{StoredStream.MessageId(text)}']");

    /// <summary>A call's input as a reduced line holds it: its head where it is past the bound, and the whole given by reference.</summary>
    private static string Input(string input, AgentCompactionBounds bounds, List<string> given)
    {
        if (input.Length <= bounds.CallInputChars)
        {
            return input;
        }

        given.Add(input);
        return string.Create(CultureInfo.InvariantCulture, $"{TextCut.Head(input, bounds.CallInputChars)} [the input of {input.Length:N0} characters, given whole by {Runtime.AgentTools.ReadResult} with id '{StoredStream.MessageId(input)}']");
    }

    /// <summary>How a call ended, as a reduced line says it: ok, the error's first line, that its answer was held back and what gives it, or no result recorded.</summary>
    private static string How(ToolCallFinished? answered)
        => answered is null ? " (no result is recorded)"
            : answered.Result.StartsWith(Runtime.AgentToolRuntime.HeldBackUnseen, StringComparison.Ordinal) ? $" {FirstLine(answered.Result)}"
            : answered.Ok ? " (ok)" : $" ({FirstLine(answered.Result)})";

    /// <summary>The paths a call is of, where its input names any - its <c>path</c>, or both ends of a move - read as the engine's account of a stream reads them.</summary>
    private static string PathOf(string input)
        => AgentStreamAccount.Paths(input) switch
        {
            [] => string.Empty,
            [var path] => $" [path: {path}]",
            var paths => $" [paths: {string.Join(", ", paths)}]",
        };

    /// <summary>The first line of a result, as a reduced line quotes it.</summary>
    private static string FirstLine(string result)
    {
        var text = result.TrimStart();
        var line = text.IndexOf('\n');

        return (line > 0 ? text[..line] : text).Trim();
    }
}
