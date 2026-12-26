using System.Buffers.Text;
using System.Globalization;
using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using DssHarness.Core.Agents;
using DssHarness.Core.Agents.Runtime;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Json;
using DssHarness.Core.Output;
using DssHarness.Core.Results;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// The transcript of a work item: the stored streams of its agents' steps told as a person reads them, every client's alike,
/// its other steps standing in order between them as they began and ended. It holds how far each step was told, which
/// <see cref="Cursor"/> gives as text to go on from, so nothing told is read again: reading on costs what is new, and one look at
/// each step that may still say more.
/// </summary>
/// <remarks>
/// A step's words are told as its stream holds them, masked as it was written. What an agent streams of an answer it is still
/// writing is no line of the stream, so it is told once the message is whole. How far a call with no answer yet is, is told from
/// what the call keeps beside the stream (<see cref="CallProgressFile"/>), its newest state alone.
/// </remarks>
internal sealed class ItemTranscript
{
    private readonly IFileSystem _fileSystem;
    private readonly OrchestratorLayout _layout;
    private readonly string _run;
    private readonly string _item;
    private readonly Dictionary<string, Told> _told;

    /// <summary>Where each call under way was as its progress was told last, by the call's id: none of the cursor's, for a call's newest state stands by itself.</summary>
    private readonly Dictionary<string, string> _shown = new(StringComparer.Ordinal);

    /// <summary>The step told of last, whose words need no new heading.</summary>
    private string? _last;

    private ItemTranscript(IFileSystem fileSystem, OrchestratorLayout layout, string item, Place? place)
    {
        _fileSystem = fileSystem;
        _layout = layout;
        _run = MadeOf(layout);
        _item = item;
        _last = place?.Last;
        _told = place?.Steps.ToDictionary(StringComparer.Ordinal) ?? new(StringComparer.Ordinal);
    }

    /// <summary>How far one step was told.</summary>
    /// <param name="Attempt">The attempt its stream was told in last; 0 for none.</param>
    /// <param name="Ended">The attempt whose ending was told; 0 for none.</param>
    /// <param name="Next">Where its stream is read on from; null for its start, and once the step ended.</param>
    /// <param name="Lines">How many lines of its stream were told by when it ended: all that is kept of the place then, for only a step run again after it goes on from there, by reading past them.</param>
    /// <param name="Calls">The tool of each call it made that no answer was read of yet, by the call's id: an answer names none.</param>
    /// <param name="Answered">Whether the last thing its agent said is the answer its schema asks for, which is not told again as the step ends.</param>
    internal sealed record Told(
        [property: JsonPropertyName("a")] int Attempt,
        [property: JsonPropertyName("e")] int Ended = 0,
        [property: JsonPropertyName("n")] string? Next = null,
        [property: JsonPropertyName("k")] int Lines = 0,
        [property: JsonPropertyName("c")] IReadOnlyDictionary<string, string>? Calls = null,
        [property: JsonPropertyName("w")] bool Answered = false);

    /// <summary>What a cursor spells: whose transcript it is a place of, and how far it was told.</summary>
    internal sealed record Place(
        [property: JsonPropertyName("r")] string Run,
        [property: JsonPropertyName("i")] string Item,
        [property: JsonPropertyName("l")] string? Last,
        [property: JsonPropertyName("s")] IReadOnlyDictionary<string, Told> Steps);

    /// <summary>
    /// The run at <paramref name="layout"/> as a cursor names it: by its name and when it was made (<see cref="OrchestratorLayout.Made"/>),
    /// for every run of a workflow names an item alike, and one deleted leaves its name to another.
    /// </summary>
    internal static string MadeOf(OrchestratorLayout layout) => string.Create(CultureInfo.InvariantCulture, $"{layout.Name} {layout.Made:O}");

    /// <summary>The transcript of <paramref name="item"/>, from where <paramref name="from"/> says an earlier reading of it ended.</summary>
    /// <param name="fileSystem">Reads the streams.</param>
    /// <param name="layout">The run's layout.</param>
    /// <param name="item">The item, as the run's records name it.</param>
    /// <param name="from">The cursor an earlier reading gave; null for the transcript's start.</param>
    /// <exception cref="HarnessException"><paramref name="from"/> is no place in this item's transcript, another run's among them.</exception>
    public static ItemTranscript Of(IFileSystem fileSystem, OrchestratorLayout layout, string item, string? from)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentException.ThrowIfNullOrWhiteSpace(item);

        return new ItemTranscript(
            fileSystem,
            layout,
            item,
            from is null ? null : Spelt(from) is { } place && place.Run == MadeOf(layout) && place.Item == item
                ? place
                : throw new HarnessException(HarnessExit.UsageError, $"'{from}' is no place in this work item's transcript: give the 'next' an earlier reading of it answered."));
    }

    /// <summary>Where the next reading goes on from.</summary>
    /// <remarks>Deflated, for it names every step told of and is given on a command line, which some systems bound.</remarks>
    public string Cursor
    {
        get
        {
            using var held = new MemoryStream();

            using (var deflated = new DeflateStream(held, CompressionLevel.SmallestSize, leaveOpen: true))
            {
                JsonSerializer.Serialize(deflated, new Place(_run, _item, _last, _told), JsonStateFile.LineOptions);
            }

            return Base64Url.EncodeToString(held.ToArray());
        }
    }

    /// <summary>What <paramref name="steps"/>, those of the item's that began, in that order, say that was not told yet.</summary>
    /// <param name="steps">The steps.</param>
    /// <param name="lines">The most lines of their streams read; null for every one there is.</param>
    /// <param name="settled">Told each step that ended and is told whole: it says no more unless it is run again.</param>
    /// <param name="held">
    /// Told the file of a step another program holds, where whoever reads looks again past one: what was read before it is
    /// answered then, and the next reading goes on from that step. A hold is raised as every failure is where null.
    /// </param>
    /// <param name="stands">Whether the run's engine stands: how far a call is, is told of none a gone one left.</param>
    /// <returns>What they say, and whether more stands there.</returns>
    public (IReadOnlyList<ItemTold> Told, bool More) Read(IEnumerable<ItemViewStep> steps, int? lines, Action<ItemViewStep>? settled = null, Action<FileHeld>? held = null, bool stands = true)
    {
        ArgumentNullException.ThrowIfNull(steps);

        var told = new List<ItemTold>();
        var left = lines;

        foreach (var step in steps)
        {
            Work.Step();

            var record = step.Record;
            var before = _told.GetValueOrDefault(record.Instance);
            var ended = ItemViewReader.HasEnded(record);

            if (ended && before is { } whole && whole.Ended == Attempt(record))
            {
                settled?.Invoke(step);
                continue;
            }

            if (left == 0)
            {
                return (told, More: true);
            }

            var now = before ?? new Told(0);

            void Say(ItemToldKind kind, string text, DateTimeOffset? at) => Tell(new ItemTold(kind, step.Spelling, text, at));

            void Tell(ItemTold one)
            {
                Begin();
                told.Add(one);
            }

            void Begin()
            {
                if (_last != record.Instance)
                {
                    _last = record.Instance;
                    told.Add(new ItemTold(ItemToldKind.Step, step.Spelling, Heading(step), record.StartedAt));
                }
            }

            // That a step began is told though it says nothing yet: its heading is all there is of it.
            if (before is null)
            {
                Begin();
            }

            var kept = _layout.InstanceNamed(_fileSystem, record.Instance, record.Agent);

            if (kept.Directory is null)
            {
                if (before is null)
                {
                    Say(ItemToldKind.Note, $"what it says is not read: {kept.Behind}", at: null);
                }
            }
            else if (Path.Combine(kept.Directory, StoredStream.FileName) is var file && _fileSystem.StandingOf(file) is { } standing && standing.Length != EndOf(now.Next))
            {
                LogPart part;

                try
                {
                    part = LogReadOn.Read(_fileSystem, file, now.Next, left + now.Lines, () => StoredStream.LogOf(_fileSystem, kept.Directory));
                }
                catch (HarnessException met) when (held is not null && KnownCauses.Unplaced(met) && FileHeld.Among(met) is not null)
                {
                    held(FileHeld.Among(met)!);

                    return (told, More: true);
                }

                var calls = now.Calls?.ToDictionary(StringComparer.Ordinal) ?? new Dictionary<string, string>(StringComparer.Ordinal);
                var number = part.First + now.Lines;

                foreach (var line in part.Lines.Skip(now.Lines))
                {
                    foreach (var one in TellOf(line, number++, step.Spelling, calls, ref now))
                    {
                        Tell(one);
                    }
                }

                foreach (var answered in (now.Calls ?? NoCalls).Keys.Where(call => !calls.ContainsKey(call)))
                {
                    _shown.Remove(answered);
                }

                left -= Math.Max(0, part.Lines.Count - now.Lines);
                now = now with { Next = part.Next, Lines = 0, Calls = calls.Count == 0 ? null : calls };

                if (part.More)
                {
                    _told[record.Instance] = now;
                    return (told, More: true);
                }
            }

            if (stands && !ended && kept.Directory is { } directory)
            {
                foreach (var (call, tool) in now.Calls ?? NoCalls)
                {
                    if (CallProgressFile.Read(_fileSystem, directory, call) is { } progress && MarkOf(progress) is var mark && _shown.GetValueOrDefault(call) != mark)
                    {
                        _shown[call] = mark;
                        Tell(new ItemTold(ItemToldKind.Progress, step.Spelling, $"{tool}: {progress.Said()}", progress.At) { Progress = progress, Tool = tool });
                    }
                }
            }

            if (ended)
            {
                // The answer of an agent whose client gives it as no message of its own is in the step's record alone.
                if (record is { Type: "reason", Output: JsonObject output } && !now.Answered)
                {
                    Say(ItemToldKind.Said, output.ToText(JsonStateFile.LineOptions), record.FinishedAt);
                }

                Say(ItemToldKind.Ended, EndedSaid(record), record.FinishedAt);
                now = now with { Ended = Attempt(record), Lines = LogCursor.TryParse(now.Next, out var end) ? end.Place.Lines : now.Lines, Next = null, Calls = null };
                settled?.Invoke(step);
            }

            _told[record.Instance] = now;
        }

        return (told, More: false);
    }

    private static readonly IReadOnlyDictionary<string, string> NoCalls = new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>
    /// Where a call is, as coarsely as a transcript that is followed says it again: what it does, and each count by the tenth
    /// of its total it is in - by its first digit and its length where no total is known - so a call is told by a few lines of what
    /// it did, however long it runs and however often it is looked at.
    /// </summary>
    private static string MarkOf(ToolCallProgressed progress)
        => string.Join('\n', progress.Work.Select(work => string.Join('\t', work.Of, work.Doing, work.Done is not { } done ? "-"
            : work.Total is > 0 and var total ? $"{(long)((decimal)done * 10 / total)}/10"
            : done.ToString(CultureInfo.InvariantCulture) is var digits ? $"{digits[0]}*{digits.Length}" : null)));

    /// <summary>What one line of a stream tells; nothing for what only counts, or is told by another line.</summary>
    private static IEnumerable<ItemTold> TellOf(string line, int number, string step, Dictionary<string, string> calls, ref Told now)
    {
        AgentEvent? read;
        string? unread = null;

        try
        {
            read = JsonSerializer.Deserialize<AgentEvent>(line, JsonStateFile.LineOptions);
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            (read, unread) = (null, ex.Message);
        }

        if (read is null)
        {
            return [new ItemTold(ItemToldKind.Note, step, $"line {Number(number)} of its stream is no event{(unread is null ? string.Empty : $": {unread}")}", At: null)];
        }

        ItemTold One(ItemToldKind kind, string text) => new(kind, step, text, read.At);

        switch (read)
        {
            case SessionStarted started:
                return [One(ItemToldKind.Note, $"works on {started.Model} by {started.Client}{(started.Effort is { } effort ? $", effort {effort}" : string.Empty)}")];

            case MessageSent { Which: AgentMessageKind.FirstPrompt } first:
                return [One(ItemToldKind.Asked, $"its task, {ReportText.Counted(AgentPromptParts.TaskOf(first.Text).TrimEnd().AsSpan().Count('\n') + 1, "line")}")];

            case MessageSent sent:
                return [One(ItemToldKind.Asked, sent.Text)];

            case AssistantMessage message:
                foreach (var call in message.Calls)
                {
                    calls[call.Id] = AgentStreamCalls.ToolOf(call.Name);
                }

                if (!string.IsNullOrWhiteSpace(message.Text))
                {
                    now = now with { Answered = AnswerOf(message.Text) is not null };
                }

                return
                [
                    .. string.IsNullOrWhiteSpace(message.Thinking) ? Array.Empty<ItemTold>() : [One(ItemToldKind.Thinking, message.Thinking)],
                    .. string.IsNullOrWhiteSpace(message.Text) ? Array.Empty<ItemTold>() : [One(ItemToldKind.Said, message.Text)],
                ];

            case ToolCallStarted started:
                calls[started.Id] = AgentStreamCalls.ToolOf(started.Tool);
                return [];

            case ToolCallFinished finished:
                return [CallOf(finished, calls.Remove(finished.Id, out var tool) ? tool : "a tool", step)];

            case RunStarted or LaunchLeft or RunFinished:
                List<ItemTold> cut = [.. calls.Values.Select(tool => One(ItemToldKind.Note, $"{tool} was cut off before it answered"))];
                calls.Clear();

                if (read is RunStarted run)
                {
                    if (now.Attempt > 0)
                    {
                        cut.Add(One(ItemToldKind.Note, $"attempt {Number(run.Attempt)} {(run.Attempt == now.Attempt ? "goes on" : "begins")}"));
                    }

                    now = now with { Attempt = run.Attempt, Answered = false };
                }

                return read is RunFinished { Error: { } error } ? [.. cut, One(ItemToldKind.Note, $"the agent ended: {error}")] : cut;

            case PermissionDenied denied:
                return [One(ItemToldKind.Note, $"denied {denied.Tool} {ReportText.Printable(denied.Subject)}: {denied.Reason}")];

            case WaitingToRetry waiting:
                return [One(ItemToldKind.Note, $"waits {FlowStatus.Span(waiting.Delay)} to try again: {waiting.Cause}")];

            case TurnRestarted again:
                return [One(ItemToldKind.Note, $"an answer part written was thrown away: {again.Why}")];

            case FallbackStarted moved:
                return [One(ItemToldKind.Note, $"goes on with {moved.ToModel} by {moved.ToClient}, not {moved.FromModel}: {moved.Why}")];

            case FallbackPassedOver passed:
                return [One(ItemToldKind.Note, $"{passed.Model} is passed over: {passed.Why}")];

            case OutputRepair repair:
                return [One(ItemToldKind.Note, $"its answer does not read and is sent back:\n{string.Join('\n', repair.Problems)}")];

            case OutputCorrection correction:
                return [One(ItemToldKind.Note, $"its answer is sent back to be put right:\n{string.Join('\n', correction.Problems)}")];

            case Compacted compacted:
                return [One(ItemToldKind.Note, $"its conversation is made shorter: {compacted.Why}")];

            case HandoffAsked asked:
                return [One(ItemToldKind.Note, $"is asked what it leaves: {asked.Why}")];

            case HandoffAnswered handed:
                return [handed.Answer is { } answer ? One(ItemToldKind.Said, answer) : One(ItemToldKind.Note, $"left no word of its own{(handed.WhyNot is { } why ? $": {why}" : string.Empty)}")];

            case PersonAsked asking:
                return [.. asking.Questions.Select(question => One(ItemToldKind.Note, $"asks the person: {question.Question}"))];

            case PersonAnswered person:
                return [One(ItemToldKind.Asked, $"the person answered: {person.Answer}")];

            case MessagesDropped dropped:
                return [One(ItemToldKind.Note, $"{ReportText.Counted(dropped.Count, "message")} written to it went untaken")];

            case Notice notice:
                return [One(ItemToldKind.Note, notice.Text)];

            default:
                return [];
        }
    }

    /// <summary>
    /// A call as one line: the tool, what it asked, what it found and how long it took - of one that wrote files, their paths and
    /// what the tool says of them, for what was written is in the call itself and in the item's diff.
    /// </summary>
    private static ItemTold CallOf(ToolCallFinished finished, string tool, string step)
    {
        var writes = AgentTools.Writes(tool, finished.Input);
        IReadOnlyList<string> paths = writes ? AgentStreamAccount.Paths(finished.Input) : [];
        var asked = paths.Count > 0 ? string.Join(" -> ", paths.Select(ReportText.Printable)) : AgentCallLog.AskedIn(finished.Input).Asked;
        var found = (finished.Ok && !writes) || (AgentLegCalls.IsOne(tool) && finished.Ran != false) ? AgentCallLog.FoundIn(tool, finished.Result, finished.Ok)
            : $"{(finished.Ok ? string.Empty : finished.Ran == false ? "refused: " : "failed: ")}{ReportText.Printable(finished.Result.TrimStart().Split('\n', 2)[0].TrimEnd())}";

        return new ItemTold(writes && finished.Ok ? ItemToldKind.Edit : ItemToldKind.Call, step, $"{tool} {asked} - {found} ({finished.Duration.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture)}s)", finished.At)
        {
            Call = finished,
            Tool = tool,
            Paths = paths,
        };
    }

    /// <summary>A step as its heading says it.</summary>
    private static string Heading(ItemViewStep step)
        => $"{step.Record.Type ?? "step"}, visit {Number(step.Record.Visit)}{(step.Record.Agent is { } agent ? $", agent {agent}{(step.Writes ? ", which writes its code" : string.Empty)}" : string.Empty)}";

    /// <summary>A message that is the answer its step's schema asks for, as the JSON object it is; null for one in words.</summary>
    /// <param name="text">The message.</param>
    internal static JsonObject? AnswerOf(string text)
    {
        try
        {
            return text.TrimStart() is ['{', ..] ? JsonDepth.ParseNode(text) as JsonObject : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string EndedSaid(FlowStepRecord record)
        => record.State.ToLower(CultureInfo.InvariantCulture)
            + (record is { StartedAt: { } began, FinishedAt: { } finished } ? $" after {FlowStatus.Span(FlowStatus.Since(began, finished))}" : string.Empty)
            + (record.Attempt > 1 ? $", on attempt {Number(record.Attempt)}" : string.Empty)
            + ((record.Error ?? record.SkippedBecause ?? record.NotRunBecause) is { } why ? $": {why}" : string.Empty);

    /// <summary>The attempt a record says, 1 for a record of one that says none.</summary>
    private static int Attempt(FlowStepRecord record) => Math.Max(1, record.Attempt);

    /// <summary>Where a stream read to <paramref name="next"/> ended.</summary>
    private static long EndOf(string? next) => LogCursor.TryParse(next, out var cursor) ? cursor.Place.Bytes : 0;

    private static Place? Spelt(string from)
    {
        try
        {
            if (!Base64Url.IsValid(from))
            {
                return null;
            }

            using var deflated = new DeflateStream(new MemoryStream(Base64Url.DecodeFromChars(from)), CompressionMode.Decompress);

            return JsonSerializer.Deserialize<Place>(deflated, JsonStateFile.LineOptions) is { Run: not null, Item: not null, Steps: not null } place
                && place.Steps.Values.All(step => step is { Lines: >= 0 } && (step.Next is null || LogCursor.TryParse(step.Next, out _)))
                    ? place
                    : null;
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException or InvalidDataException)
        {
            return null;
        }
    }

    private static string Number(int count) => count.ToString(CultureInfo.InvariantCulture);
}
