using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;

using Xunit.v3;

[assembly: DssHarness.Tests.SaysNoKey]

namespace DssHarness.Tests;

/// <summary>
/// The kit's guard that a run names a step to a person, or to an agent, by its whole spelling and never by the key its
/// records hold it by (<see cref="FlowInstanceTree"/>): every text a test's run says is held here, whatever the test asks of
/// it, and one that names a key fails the test that ran it. Held are the output of a test's services
/// (<see cref="Writer"/>), what a command answers - its message, lines and <c>--json</c> document (<see cref="Answered"/>) -
/// what a step's agent is given (<see cref="Held(IFlowStepRunner)"/>), what an engine held in memory keeps of its steps and
/// its questions (<see cref="Watch"/>), and every record, report, prompt and conversation a run leaves in a test's
/// directory (<see cref="HoldRuns"/>). A path may hold a key, for a step's directory is named by it; a record names a step by
/// its key where the key is the whole value, as the run's records do; the keys row an agent that reads the run's records is
/// given begins each of its lines with a step's key (<see cref="FlowStatus.Keys"/>) - a key's place only where an agent's
/// prompt or conversation is kept, as the prompt a reporter or an analyst was given is (its first message, a file in a
/// sessions directory, a stored stream), never in a command's lines or answer, a writer's output, a call's facts.md or
/// analysis.md, or the run's report, which a person is shown; and nothing else is a key's place.
/// </summary>
internal static class SaidKeys
{
    /// <summary>The tests that ended, for what a test says after its end - a directory disposed of with its class.</summary>
    private static readonly ConcurrentDictionary<string, byte> Over = new(StringComparer.Ordinal);

    /// <summary>
    /// The test a child of the suite runs (<see cref="ChildRun.Run"/>), which no runner of tests starts there: the one method the
    /// child runs, held and ended as any test is; null in the suite's own process.
    /// </summary>
    private static string? _child;

    /// <summary>What each test under way has said, by the test's id.</summary>
    private static readonly ConcurrentDictionary<string, Said> Tests = new(StringComparer.Ordinal);

    /// <summary>What reads each engine a test under way made whole once it is done with, by the test's id.</summary>
    private static readonly ConcurrentDictionary<string, ConcurrentQueue<WholeRead>> Reads = new(StringComparer.Ordinal);

    /// <summary>The record's files a run writes as text: each is read whole, or a line at a time where it is one record a line.</summary>
    private static readonly string[] Texts = [".md", ".txt"];

    /// <summary>A writer of a test's output, each text it is given held as it is written.</summary>
    /// <param name="where">What it writes, as a failure names it.</param>
    public static StringWriter Writer(string where) => new HeldWriter(where);

    /// <summary>A runner that asks <paramref name="runner"/>, what each step's agent is given held first.</summary>
    /// <param name="runner">The test's runner.</param>
    public static IFlowStepRunner Held(IFlowStepRunner runner) => runner is HeldRunner ? runner : new HeldRunner(runner);

    /// <summary>The commands of <paramref name="service"/>, what each answers held.</summary>
    /// <param name="service">A test's service.</param>
    public static HeldFlowService Held(FlowService service) => new(service);

    /// <summary>Holds what <paramref name="coordinator"/> keeps of its steps and its questions, as its test ends.</summary>
    /// <param name="coordinator">An engine the test runs.</param>
    public static FlowCoordinator Watch(FlowCoordinator coordinator)
    {
        Under()?.Engines.Enqueue(coordinator);
        return coordinator;
    }

    /// <summary>What a command answered, held: its message, its lines and its document.</summary>
    /// <param name="answer">The command's answer, in its own time.</param>
    public static async Task<CommandOutcome> Answered(Task<CommandOutcome> answer)
    {
        var outcome = await answer.ConfigureAwait(false);

        Hold("a command's message", outcome.Message);

        foreach (var line in outcome.Details ?? [])
        {
            Hold("a command's line", line);
        }

        foreach (var document in outcome.Data)
        {
            Hold("a command's answer", document);
        }

        return outcome;
    }

    /// <summary>
    /// Holds every file of every run kept in <paramref name="directory"/> - at its top, or at the top of a directory in it or
    /// in one of those, as a test places its repositories - before it is deleted.
    /// </summary>
    /// <param name="directory">A test's directory.</param>
    public static void HoldRuns(string directory)
    {
        try
        {
            var level = new List<string> { directory };

            for (var depth = 0; depth < 3; depth++)
            {
                foreach (var kept in level.Select(at => Path.Combine(at, HarnessLayout.OrchestratorsDirectoryName)).Where(Directory.Exists))
                {
                    HoldRecords(kept);
                }

                level = [.. level.SelectMany(at => Directory.EnumerateDirectories(at, "*", Below(recurse: false)))];
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A directory the test left gone, or closed to this process, holds nothing this reads.
        }
    }

    /// <summary>Holds <paramref name="said"/>, a text no agent's prompt or conversation keeps: a key in it, but in a path, is found.</summary>
    /// <param name="where">Where it was said, as a failure names it.</param>
    /// <param name="said">The text; null says nothing.</param>
    public static void Hold(string where, string? said) => Hold(where, said, conversation: false);

    /// <summary>Holds <paramref name="said"/>, a text: a key in it, but in a path or - in an agent's kept prompt or conversation - a keys row, is found.</summary>
    /// <param name="where">Where it was said, as a failure names it.</param>
    /// <param name="said">The text; null says nothing.</param>
    /// <param name="conversation">Whether the text is an agent's kept prompt or conversation, where a keys row is a key's place.</param>
    private static void Hold(string where, string? said, bool conversation)
    {
        if (said is null || KeyIn(said, conversation) is not { } at)
        {
            return;
        }

        var found = $"{where} names a step by its key, never by its spelling: {said[Math.Max(0, at - 120)..Math.Min(said.Length, at + 160)]}";

        if (Under() is { } test)
        {
            test.Found.Enqueue(found);
        }
        else
        {
            Assert.Fail(found);
        }
    }

    /// <summary>
    /// Where <paramref name="said"/> names a key - its mark and its digits, or the first eight of them or more - outside a
    /// path and, where it is an agent's kept prompt or conversation, outside the keys row an agent that reads a run's records
    /// is given (<see cref="FlowStatus.Keys"/>), each of whose lines begins with the path a step's key ends, or the key alone; null where it names none.
    /// </summary>
    /// <param name="said">A text.</param>
    /// <param name="conversation">Whether the text is an agent's kept prompt or conversation, the one place a keys row stands.</param>
    public static int? KeyIn(string said, bool conversation)
    {
        HashSet<int>? rowKeys = null;

        foreach (var match in KeysPattern.EnumerateMatches(said))
        {
            // In a path the key is a directory's name: the word it stands in holds a separator before it.
            var start = match.Index;

            while (start > 0 && !char.IsWhiteSpace(said[start - 1]) && !"'\"`,;()[]{}<>=".Contains(said[start - 1], StringComparison.Ordinal))
            {
                start--;
            }

            // The keys row opens each line with the path a step's key ends, which is no path a person is shown: outside an
            // agent's conversation the row is a key said, whatever stands before the key.
            var inTheRow = (rowKeys ??= KeysRowKeys(said)).Contains(start);

            if (inTheRow ? !conversation : said.AsSpan(start, match.Index - start).IndexOfAny('/', '\\') < 0)
            {
                return match.Index;
            }
        }

        return null;
    }

    /// <summary>
    /// Where each line of a keys row in <paramref name="said"/> has its key, or the path the key ends: the row's first line begins with its label
    /// (<see cref="FlowStatus.KeysLabel"/>) padded to the width every row's label takes (<see cref="FlowStatus.LabelWidth"/>),
    /// each of its lines after with as many spaces - the row's own shape, read from its one owner - and the key follows.
    /// One walk of the text's lines.
    /// </summary>
    private static HashSet<int> KeysRowKeys(string said)
    {
        var opens = FlowStatus.KeysLabel.PadRight(FlowStatus.LabelWidth);
        var goesOn = new string(' ', FlowStatus.LabelWidth);
        var keys = new HashSet<int>();
        var inRow = false;

        for (var line = 0; line <= said.Length;)
        {
            var end = said.IndexOf('\n', line);
            var text = said.AsSpan(line, (end < 0 ? said.Length : end) - line);

            inRow = text.StartsWith(opens, StringComparison.Ordinal) || inRow && text.StartsWith(goesOn, StringComparison.Ordinal);

            if (inRow)
            {
                _ = keys.Add(line + FlowStatus.LabelWidth);
            }

            if (end < 0)
            {
                break;
            }

            line = end + 1;
        }

        return keys;
    }

    /// <summary>
    /// Ends the test <paramref name="test"/>: each engine it made read whole by what looks at it (<see cref="WholeRead"/>), what
    /// its engines keep held, and nothing it said a key.
    /// </summary>
    /// <param name="test">The test's id.</param>
    public static void Ended(string test)
    {
        _ = Over.TryAdd(test, 0);

        List<string> failed = Reads.TryRemove(test, out var reads) ? [.. reads.Select(read => read.AtTheTestsEnd()).OfType<string>()] : [];
        var found = FoundOf(test);

        Assert.True(failed.Count == 0 && found.Count == 0, string.Join("\n", [.. failed, .. found]));
    }

    /// <summary>
    /// What the engines the test under way made so far fail over, each read whole now by what looks at it (<see cref="WholeRead"/>)
    /// and not again at the test's end: asked by a test of many runs as each ends, so what fails is said of that run.
    /// </summary>
    public static IReadOnlyList<string> EnginesSoFar() => UnderWay() is { } test && Reads.TryRemove(test, out var reads) ? [.. reads.Select(read => read.AtTheTestsEnd()).OfType<string>()] : [];

    /// <summary>Everything the test under way has said so far that names a key, taken for a test of this guard to ask: none of it fails the test.</summary>
    public static IReadOnlyList<string> Taken() => UnderWay() is { } test ? FoundOf(test) : [];

    /// <summary>
    /// Runs <paramref name="test"/>, the one method a child of the suite runs (<see cref="ChildRun.Run"/>), as the test under way
    /// there, then ends it as a test's end does (<see cref="Ended"/>): what each engine it made is read whole over, and what it
    /// said that names a key, fail it as they fail a test.
    /// </summary>
    /// <param name="name">The test's id: the method's type and name.</param>
    /// <param name="test">The method.</param>
    /// <returns>What it answered.</returns>
    /// <exception cref="InvalidOperationException">A test is under way in this process already.</exception>
    public static object? InAChild(string name, Func<object?> test)
    {
        if (UnderWay() is { } already)
        {
            throw new InvalidOperationException($"a child's test '{name}' was begun while '{already}' was under way");
        }

        _child = name;
        var answered = test();
        Ended(name);
        return answered;
    }

    /// <summary>The id of the test under way: the runner's, or the one a child of the suite runs (<see cref="InAChild"/>); null where none is.</summary>
    private static string? UnderWay() => TestContext.Current.Test?.UniqueID ?? _child;

    /// <summary>What the test <paramref name="test"/> has said that names a key, its engines asked, and nothing of it kept.</summary>
    private static IReadOnlyList<string> FoundOf(string test)
    {
        if (!Tests.TryRemove(test, out var said))
        {
            return [];
        }

        foreach (var engine in said.Engines)
        {
            foreach (var text in KeptOf(engine).Where(text => text is not null && KeyIn(text, conversation: false) is not null))
            {
                said.Found.Enqueue($"the engine names a step by its key, never by its spelling: {text}");
            }
        }

        return [.. said.Found];
    }

    /// <summary>What an engine keeps for a person: why each step ended as it did, and each question whole.</summary>
    private static List<string?> KeptOf(FlowCoordinator engine)
    {
        var kept = new List<string?>();

        // Read beside its loop, which a test may have left running, under the guard every reader of its steps takes - and
        // never by its Instances, which spell each one whole.
        lock (ShownOf(engine))
        {
            foreach (var instance in InstancesOf(engine).Values)
            {
                kept.AddRange([instance.Error, instance.SkippedBecause, instance.NotRunBecause]);
            }
        }

        foreach (var question in engine.Questions)
        {
            kept.AddRange([question.Problem, question.Tried, question.Means, question.Recommendation.Why, question.Recommendation.Text, .. question.Held.Select(option => option.Does), .. question.Given.Select(given => given.Did)]);
        }

        return kept;
    }

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_shown")]
    private static extern ref Lock ShownOf(FlowCoordinator engine);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_instances")]
    private static extern ref Dictionary<string, FlowInstance> InstancesOf(FlowCoordinator engine);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_driven")]
    private static extern ref bool DrivenOf(FlowCoordinator engine);

    /// <summary>
    /// What looks at one engine reads of it whole, once, as the engine is done with: as the test under way as it was made ends,
    /// where no session of it is driven then - under the guard a session's drive is taken under, so none begins while it reads
    /// - else at the end of the session that is, which the test left running, read then by none. An engine is made with a test
    /// under way, or its looks are refused: their read would be made by none.
    /// </summary>
    internal sealed class WholeRead
    {
        private readonly Lock _gate = new();
        private readonly Action[] _reads;
        private FlowCoordinator? _engine;
        private bool _looked;
        private bool _read;
        private bool _atTheDrivesEnd;

        /// <summary>The read of <paramref name="reads"/>, each made at the end whatever another says, held to the test under way.</summary>
        /// <param name="reads">What each holder of the engine reads of it whole.</param>
        /// <exception cref="InvalidOperationException">No test is under way.</exception>
        public WholeRead(params Action[] reads)
        {
            _reads = reads;

            if (UnderWay() is not { } test || Over.ContainsKey(test))
            {
                throw new InvalidOperationException("An engine's looks were made with no test under way: the read they make of it whole once it is done with would be made by none.");
            }

            Reads.GetOrAdd(test, _ => new()).Enqueue(this);
        }

        /// <summary>Takes the engine its looks look at, as it is made (<see cref="FlowLooks.Made"/>).</summary>
        /// <param name="engine">The engine.</param>
        public void Made(FlowCoordinator engine) => _engine = engine;

        /// <summary>Notes that the looks looked at their engine, so a read the engine was never handed for is said, never dropped.</summary>
        public void Looked() => _looked = true;

        /// <summary>At each end of a session of the engine (<see cref="FlowLooks.BeforeTheDriveEnds"/>): the read, where the test ended while the session was driven.</summary>
        public void DriveEnds()
        {
            if (Volatile.Read(ref _atTheDrivesEnd) && Once() is { } failed)
            {
                throw new InvalidOperationException(failed);
            }
        }

        /// <summary>The read as the test ends: what it failed over; null where it held, where it waits for the session under way, and where the looks looked at nothing.</summary>
        public string? AtTheTestsEnd()
        {
            if (_engine is not { } engine)
            {
                return _looked ? "an engine's looks looked at it and were never handed it as it was made (FlowLooks.Made): the read they make of it whole was made by none" : null;
            }

            lock (ShownOf(engine))
            {
                if (DrivenOf(engine))
                {
                    Volatile.Write(ref _atTheDrivesEnd, true);
                    return null;
                }

                return Once();
            }
        }

        /// <summary>Each read, once for the engine: what they failed over, a line each; null where they held.</summary>
        private string? Once()
        {
            lock (_gate)
            {
                if (_read)
                {
                    return null;
                }

                _read = true;
            }

            var failed = new List<string>();

            foreach (var read in _reads)
            {
                try
                {
                    read();
                }
                catch (Exception ex)
                {
                    failed.Add(ex.Message);
                }
            }

            return failed.Count == 0 ? null : string.Join("\n", failed);
        }
    }

    /// <summary>The fewest of a key's digits a text names that the guard reads as the key: a start of it long enough to be one's.</summary>
    private const int FewestDigits = 8;

    /// <summary>
    /// A key as a run's records hold one, or a start of it long enough to be one's: the layout's own mark
    /// (<see cref="OrchestratorLayout.StepDirectoryMark"/>), then <see cref="FewestDigits"/> to the layout's own count
    /// (<see cref="OrchestratorLayout.StepDirectoryDigits"/>) of lower-case hexadecimal digits, no word character on either
    /// side - built from the layout's constants, so a key of any length the layout makes is the one the guard looks for.
    /// </summary>
    internal static Regex KeysPattern { get; } = new(
        string.Create(
            System.Globalization.CultureInfo.InvariantCulture,
            $"(?<![0-9A-Za-z_]){Regex.Escape(OrchestratorLayout.StepDirectoryMark)}[0-9a-f]{{{FewestDigits},{OrchestratorLayout.StepDirectoryDigits}}}(?![0-9A-Za-z_])"),
        RegexOptions.CultureInvariant);

    /// <summary>What the test under way has said; null outside a test, and once it has ended.</summary>
    private static Said? Under()
        => UnderWay() is { } test && !Over.ContainsKey(test) ? Tests.GetOrAdd(test, _ => new Said()) : null;

    private static EnumerationOptions Below(bool recurse)
        => new() { RecurseSubdirectories = recurse, AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = true };

    /// <summary>
    /// Holds each file the runs in <paramref name="kept"/> hold: a text as it is, a record by each value it keeps - an agent's
    /// kept prompt or conversation (<see cref="IsAConversation"/>) the one place a keys row stands.
    /// </summary>
    private static void HoldRecords(string kept)
    {
        foreach (var file in Directory.EnumerateFiles(kept, "*", Below(recurse: true)))
        {
            var extension = Path.GetExtension(file);
            var conversation = IsAConversation(kept, file);

            if (Texts.Contains(extension, StringComparer.OrdinalIgnoreCase))
            {
                Hold(Path.GetFileName(file), Encoding.UTF8.GetString(BytesOf(file)), conversation);
            }
            else if (extension is OrchestratorLayout.ChildExtension)
            {
                // The run's report is a person's: it holds no key at all, where a record names a step by its own.
                HoldValues(file, BytesOf(file), records: Path.GetFileName(file) != OrchestratorLayout.ReportJsonFileName, conversation);
            }
            else if (extension is OrchestratorLayout.LogExtension)
            {
                foreach (var line in Lines(BytesOf(file)))
                {
                    HoldValues(file, line, records: true, conversation);
                }
            }
        }
    }

    /// <summary>
    /// Whether <paramref name="file"/>, kept below <paramref name="kept"/>, is an agent's kept prompt or conversation, where
    /// the prompt it was given is kept: its first message (<see cref="OrchestratorLayout.StepUserFileName"/>), a stored
    /// stream (<see cref="Core.Agents.StoredStream.FileName"/>), or a file in a sessions directory
    /// (<see cref="OrchestratorLayout.SessionsDirectoryName"/>), where an API client keeps its conversations.
    /// </summary>
    private static bool IsAConversation(string kept, string file)
        => Path.GetFileName(file) is OrchestratorLayout.StepUserFileName or Core.Agents.StoredStream.FileName
            || Path.GetRelativePath(kept, Path.GetDirectoryName(file)!).Split(Path.DirectorySeparatorChar).Contains(OrchestratorLayout.SessionsDirectoryName, StringComparer.Ordinal);

    /// <summary>
    /// Holds every name and every text of <paramref name="json"/>, a file's record; where it is a record of the run's own
    /// (<paramref name="records"/>), a value that is one key whole is how it names a step. What is no JSON - a record a test
    /// damaged, a line a crash cut off - holds nothing this reads.
    /// </summary>
    private static void HoldValues(string file, ReadOnlyMemory<byte> json, bool records, bool conversation)
    {
        // Looked for in its bytes first, so a record that holds no mark before a digit is read no further.
        if (json.Span.IndexOf((byte)'_') < 0)
        {
            return;
        }

        try
        {
            var reader = new Utf8JsonReader(json.Span, new JsonReaderOptions { MaxDepth = int.MaxValue });

            while (reader.Read())
            {
                if (reader.TokenType is JsonTokenType.String or JsonTokenType.PropertyName && reader.GetString() is { } said && !(records && FlowInstanceId.IsKey(said)))
                {
                    Hold(Path.GetFileName(file), said, conversation);
                }
            }
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
        }
    }

    private static IEnumerable<ReadOnlyMemory<byte>> Lines(byte[] bytes)
    {
        for (var start = 0; start < bytes.Length;)
        {
            var end = Array.IndexOf(bytes, (byte)'\n', start);
            var until = end < 0 ? bytes.Length : end;

            yield return bytes.AsMemory(start, until - start);
            start = until + 1;
        }
    }

    /// <summary>A file's bytes, read beside whoever writes it; none where it is gone or closed to this process.</summary>
    private static byte[] BytesOf(string file)
    {
        try
        {
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var bytes = new MemoryStream();

            stream.CopyTo(bytes);
            return bytes.ToArray();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>What one test has said so far that names a key, and the engines it runs.</summary>
    private sealed class Said
    {
        public ConcurrentQueue<string> Found { get; } = new();

        public ConcurrentQueue<FlowCoordinator> Engines { get; } = new();
    }

    /// <summary>
    /// The writer of a test's output. Written and read under one lock: a row that waits for a line reads what is said while the
    /// work it waits on says more, and a text builder read as it grows fails that read.
    /// </summary>
    private sealed class HeldWriter(string where) : StringWriter
    {
        private readonly Lock _gate = new();

        public override void Write(char value)
        {
            lock (_gate)
            {
                base.Write(value);
            }
        }

        public override void Write(char[] buffer, int index, int count)
        {
            lock (_gate)
            {
                base.Write(buffer, index, count);
            }
        }

        public override void Write(ReadOnlySpan<char> buffer)
        {
            lock (_gate)
            {
                base.Write(buffer);
            }
        }

        public override void Write(string? value)
        {
            // A line is written through here too, and held once.
            Hold(where, value);

            lock (_gate)
            {
                base.Write(value);
            }
        }

        /// <summary>Its end with it: whoever reads finds whole lines.</summary>
        public override void WriteLine(string? value)
        {
            lock (_gate)
            {
                base.WriteLine(value);
            }
        }

        public override string ToString()
        {
            lock (_gate)
            {
                return base.ToString();
            }
        }
    }

    private sealed class HeldRunner(IFlowStepRunner runner) : WrappedRunner(runner)
    {
        public override Task<FlowStepResult> RunAsync(FlowStepRun run, CancellationToken cancellationToken)
        {
            foreach (var (key, pieces) in run.Prompts ?? new Dictionary<string, IReadOnlyList<FlowTemplate.Piece>>())
            {
                Hold($"a step's {key}", string.Concat(pieces.Select(piece => piece.Text)));
            }

            Hold("what a plan update told a step", run.PlanTold);
            Hold("a step's handoff", run.Handoff);
            Hold("an issue a step was given", run.Issue is { } issue ? $"{issue.Title}\n{issue.Description}\n{issue.Where}\n{issue.Evidence}" : null);

            foreach (var answer in run.Answers)
            {
                Hold("an answer a step was given", answer.Text);
            }

            return base.RunAsync(run, cancellationToken);
        }
    }
}

/// <summary>The commands of a run as a test asks them, what each answers held to name no step by its key (<see cref="SaidKeys"/>).</summary>
/// <param name="service">The commands.</param>
internal sealed class HeldFlowService(FlowService service) : IFlowService
{
    /// <inheritdoc/>
    public Task<CommandOutcome> RunAsync(string startDirectory, string definition, string? run, IReadOnlyList<string>? inputs, bool json, FlowInterrupts? interrupts = null, CancellationToken cancellationToken = default)
        => SaidKeys.Answered(service.RunAsync(startDirectory, definition, run, inputs, json, interrupts, cancellationToken));

    /// <inheritdoc/>
    public Task<CommandOutcome> ResumeAsync(string startDirectory, string run, bool json, FlowInterrupts? interrupts = null, CancellationToken cancellationToken = default)
        => SaidKeys.Answered(service.ResumeAsync(startDirectory, run, json, interrupts, cancellationToken));

    /// <inheritdoc/>
    public Task<CommandOutcome> AnswerAsync(string startDirectory, string run, string? given, string? question, string? text, string? textFile, bool again, bool json, FlowInterrupts? interrupts = null, CancellationToken cancellationToken = default)
        => SaidKeys.Answered(service.AnswerAsync(startDirectory, run, given, question, text, textFile, again, json, interrupts, cancellationToken));

    /// <inheritdoc/>
    public Task<CommandOutcome> AmendAsync(string startDirectory, string run, string? text, string? textFile, bool json, string? item = null, CancellationToken cancellationToken = default)
        => SaidKeys.Answered(service.AmendAsync(startDirectory, run, text, textFile, json, item, cancellationToken));

    /// <inheritdoc/>
    public Task<CommandOutcome> NoteAsync(string startDirectory, string run, string item, string text, bool json, CancellationToken cancellationToken = default)
        => SaidKeys.Answered(service.NoteAsync(startDirectory, run, item, text, json, cancellationToken));

    /// <inheritdoc/>
    public Task<CommandOutcome> PauseAsync(string startDirectory, string run, bool all, bool json, CancellationToken cancellationToken = default)
        => SaidKeys.Answered(service.PauseAsync(startDirectory, run, all, json, cancellationToken));

    /// <inheritdoc/>
    public Task<CommandOutcome> StopAsync(string startDirectory, string run, bool now, bool json, CancellationToken cancellationToken = default)
        => SaidKeys.Answered(service.StopAsync(startDirectory, run, now, json, cancellationToken));

    /// <inheritdoc/>
    public Task<CommandOutcome> AskStatusAsync(string startDirectory, string run, bool json, CancellationToken cancellationToken = default)
        => SaidKeys.Answered(service.AskStatusAsync(startDirectory, run, json, cancellationToken));

    /// <inheritdoc/>
    public Task<CommandOutcome> AskAsync(string startDirectory, string run, string? question, bool json, CancellationToken cancellationToken = default)
        => SaidKeys.Answered(service.AskAsync(startDirectory, run, question, json, cancellationToken));

    /// <inheritdoc/>
    public Task<CommandOutcome> ReadReportAsync(string startDirectory, string run, IReadOnlyList<string>? steps = null, string? by = null, int? top = null, bool json = false, bool markdown = false, CancellationToken cancellationToken = default)
        => SaidKeys.Answered(service.ReadReportAsync(startDirectory, run, steps, by, top, json, markdown, cancellationToken));

    /// <inheritdoc/>
    public Task<CommandOutcome> AnalyzeReportAsync(string startDirectory, string run, bool json = false, bool markdown = false, CancellationToken cancellationToken = default)
        => SaidKeys.Answered(service.AnalyzeReportAsync(startDirectory, run, json, markdown, cancellationToken));
}

/// <summary>Holds every test of the suite to <see cref="SaidKeys"/> as it ends: nothing its runs said names a step by its key.</summary>
[AttributeUsage(AttributeTargets.Assembly)]
internal sealed class SaysNoKeyAttribute : BeforeAfterTestAttribute
{
    /// <inheritdoc/>
    public override void After(MethodInfo methodUnderTest, IXunitTest test)
    {
        TestStands.Ended(test.UniqueID);
        SaidKeys.Ended(test.UniqueID);
    }
}
