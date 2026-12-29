using System.Globalization;
using System.Text.Json;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Results;

namespace DssHarness.Core.Agents.Runtime;

/// <summary>
/// One thing a tool call under way does now, as its progress tells it: what it does, on what, and how far it is where that
/// is counted. A total that is not known is left out, never guessed.
/// </summary>
/// <param name="Doing">What is done, in words: a leg's phase by its name, or what the harness does itself.</param>
/// <param name="Of">What it is done on - a leg, a language, a path; null where it is of the call as a whole.</param>
/// <param name="Unit">What is counted, one of it named: <c>test</c>, <c>file</c>, <c>step</c> or <c>leg</c>; null where nothing is.</param>
/// <param name="Done">How many are done; null where that is not known.</param>
/// <param name="Total">How many there are; null where that is not known.</param>
public sealed record WorkUnderWay(string Doing, string? Of = null, string? Unit = null, long? Done = null, long? Total = null)
{
    /// <summary>It as a person reads it: <c>win-x64 test: 120 of 400 tests</c>, with the count alone where no total is known.</summary>
    public string Said()
    {
        var work = Of is null ? Doing : $"{Of} {Doing}";

        return Done is not { } done || Unit is null ? work
            : string.Create(CultureInfo.InvariantCulture, $"{work}: {done}{(Total is { } of ? $" of {of}" : string.Empty)} {Unit}{((Total ?? done) == 1 ? string.Empty : "s")}");
    }
}

/// <summary>
/// The progress of one tool call while it runs, and its one owner: what works for the call tells here what it does and how
/// many it has done (<see cref="Begin"/>), and the newest state of all of it is given to whoever shows it to a person - the
/// step's records, which a followed work item reads (<see cref="CallProgressFile"/>), or an MCP client that asked
/// (<see cref="AgentToolServer"/>). Nothing of it is in the call's answer, so no model reads it.
/// </summary>
/// <remarks>
/// Telling costs the work a moment under a lock and never a wait: one task of the progress' own gives the newest state, and
/// the next only once that was taken, so a slow reader misses the states between and is never behind. A count is given
/// each time it moved by a hundredth - of the total, or of itself where none is known - so what is written grows with no
/// count's length; no clock decides anything. A reader that fails is given no more, and the call is none the worse. Once
/// <see cref="EndAsync"/> has returned nothing more is given, so nothing follows the call's answer.
/// </remarks>
public sealed class CallProgress
{
    private static readonly AsyncLocal<CallProgress?> Ambient = new();

    private readonly string _call;
    private readonly string _tool;
    private readonly ILineMask? _mask;
    private readonly TimeProvider _clock;
    private readonly Func<ToolCallProgressed, CancellationToken, Task> _give;
    private readonly CancellationTokenSource _ending = new();
    private readonly Lock _gate = new();
    private readonly LinkedList<Part> _parts = new();
    private Task _giving = Task.CompletedTask;
    private bool _busy;
    private bool _ended;
    private long _told;
    private long _given;

    /// <summary>The progress of one call.</summary>
    /// <param name="call">The call's id, as its client named it.</param>
    /// <param name="tool">The tool, as the runtime names it.</param>
    /// <param name="mask">What masks the secrets its words may hold; null where the call carries none.</param>
    /// <param name="clock">When each state was told.</param>
    /// <param name="give">Gives one state to whoever shows it; its token is cancelled as the call ends.</param>
    public CallProgress(string call, string tool, ILineMask? mask, TimeProvider clock, Func<ToolCallProgressed, CancellationToken, Task> give)
    {
        ArgumentNullException.ThrowIfNull(call);
        ArgumentNullException.ThrowIfNull(tool);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(give);

        (_call, _tool, _mask, _clock, _give) = (call, tool, mask, clock, give);
    }

    /// <summary>The progress of the call this work runs for; null where nobody is shown any, and nothing is counted for it.</summary>
    public static CallProgress? Current => Ambient.Value;

    /// <summary>Holds this progress for the work begun in this flow until the answer is disposed.</summary>
    /// <returns>What puts back the one held before.</returns>
    public IDisposable Enter()
    {
        var before = Ambient.Value;
        Ambient.Value = this;

        return new Left(before);
    }

    /// <summary>Something the call does begins.</summary>
    /// <param name="work">What it is, and how far it is.</param>
    /// <param name="whole">Whether it is told only while nothing begun apart is told of the same <see cref="WorkUnderWay.Of"/>: where a leg stands, beside the phase it runs.</param>
    /// <returns>What tells how it goes on, and, disposed, that it ended.</returns>
    public Part Begin(WorkUnderWay work, bool whole = false)
    {
        ArgumentNullException.ThrowIfNull(work);

        lock (_gate)
        {
            var part = new Part(this, work, whole);

            part.Node = _parts.AddLast(part);
            Moved();

            return part;
        }
    }

    /// <summary>
    /// The call has ended: nothing more is given. Returns once a state being given has been taken or let go, so the answer
    /// written after this is after every state. What the giving raised that is no file's or pipe's failure is raised here as it came.
    /// </summary>
    public async Task EndAsync()
    {
        Task giving;

        lock (_gate)
        {
            _ended = true;
            giving = _giving;
        }

        await _ending.CancelAsync().ConfigureAwait(false);
        await giving.ConfigureAwait(false);
    }

    /// <summary>Something told moved: the newest state is given, now or once the one being given was taken. Under the gate.</summary>
    private void Moved()
    {
        if (_ended)
        {
            return;
        }

        _told++;

        if (!_busy)
        {
            _busy = true;
            _giving = Task.Run(GiveAsync);
        }
    }

    private async Task GiveAsync()
    {
        while (Newest() is { } newest)
        {
            try
            {
                await _give(newest, _ending.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (_ending.IsCancellationRequested)
            {
                // The call has ended, and with it the giving.
            }
            catch (Exception left) when (KnownCauses.FileFailure(left))
            {
                // Whoever shows it cannot: it is shown no more, and the work it told of goes on as if nobody had asked. What
                // is wrong with the place it goes to is met, and said, by the call's own answer.
                lock (_gate)
                {
                    _ended = true;
                }
            }
        }
    }

    /// <summary>The newest state, where one was told since the last given; null, the giving over, where none was, or the call ended.</summary>
    private ToolCallProgressed? Newest()
    {
        lock (_gate)
        {
            if (_ended || _given == _told)
            {
                _busy = false;
                return null;
            }

            _given = _told;

            var apart = _parts.Where(part => !part.Whole).Select(part => part.Work.Of).ToHashSet();

            return new ToolCallProgressed(
                _call,
                _tool,
                [.. _parts.Where(part => !part.Whole || !apart.Contains(part.Work.Of)).Select(part => Masked(part.Work))])
            {
                At = _clock.GetUtcNow(),
                Seq = _told,
            };
        }
    }

    private WorkUnderWay Masked(WorkUnderWay work)
        => _mask is { } mask ? work with { Doing = mask.Redact(work.Doing), Of = work.Of is { } of ? mask.Redact(of) : null } : work;

    /// <summary>One thing a call does, from its beginning until it is disposed.</summary>
    public sealed class Part : IDisposable
    {
        private readonly CallProgress _progress;
        private long? _said;

        internal Part(CallProgress progress, WorkUnderWay work, bool whole)
            => (_progress, Work, Whole, _said) = (progress, work, whole, work.Done);

        internal WorkUnderWay Work { get; private set; }

        internal bool Whole { get; }

        internal LinkedListNode<Part>? Node { get; set; }

        /// <summary>Where it stands now, in other words than before.</summary>
        /// <param name="doing">What it does.</param>
        public void Now(string doing)
        {
            lock (_progress._gate)
            {
                if (Node is not null && Work.Doing != doing)
                {
                    Work = Work with { Doing = doing };
                    _progress.Moved();
                }
            }
        }

        /// <summary>How far it is now.</summary>
        /// <param name="done">How many are done; null where that is not known any more.</param>
        /// <param name="total">How many there are; null where that is not known.</param>
        public void Now(long? done, long? total)
        {
            lock (_progress._gate)
            {
                if (Node is not null)
                {
                    Counts(done, total);
                }
            }
        }

        /// <summary>One more is done.</summary>
        public void One()
        {
            lock (_progress._gate)
            {
                if (Node is not null)
                {
                    Counts((Work.Done ?? 0) + 1, Work.Total);
                }
            }
        }

        /// <summary>It has ended, and is told no more.</summary>
        public void Dispose()
        {
            lock (_progress._gate)
            {
                if (Node is { } node)
                {
                    _progress._parts.Remove(node);
                    Node = null;
                    _progress.Moved();
                }
            }
        }

        private void Counts(long? done, long? total)
        {
            var (before, of) = (_said, Work.Total);

            Work = Work with { Done = done, Total = total };

            var moved = total != of || (done is null) != (before is null)
                || (done is { } now && before is { } then && now != then && (now < then || now == total || now - then >= Math.Max(1, (total ?? now) / 100)));

            if (moved)
            {
                _said = done;
                _progress.Moved();
            }
        }
    }

    private sealed class Left(CallProgress? before) : IDisposable
    {
        public void Dispose() => Ambient.Value = before;
    }
}

/// <summary>
/// The newest progress of a tool call under way, kept beside its step's stream while the call runs: one file a call, written
/// whole over the one before it and gone as the call ends, never a line of the stream - so the stream holds what happened, and a
/// person's look at the step reads how far a call is from another process. One a killed engine left is of a call the stream
/// says is over, and is read by nobody.
/// </summary>
public static class CallProgressFile
{
    /// <summary>What the file's name begins with, the call's id after it.</summary>
    public const string Prefix = "progress-";

    /// <summary>The file of the call <paramref name="call"/> of the step kept at <paramref name="stepDirectory"/>.</summary>
    /// <param name="stepDirectory">The step's own directory.</param>
    /// <param name="call">The call's id, as the stream holds it.</param>
    public static string Of(string stepDirectory, string call)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(stepDirectory);

        return Path.Combine(stepDirectory, $"{Prefix}{AgentCallRecords.NameOf(call)}.json");
    }

    /// <summary>Writes one state, whole, over the one before it.</summary>
    internal static void Write(IFileSystem fileSystem, string stepDirectory, ToolCallProgressed progress, CancellationToken cancellationToken)
        => fileSystem.WriteAllTextUnflushed(Of(stepDirectory, progress.Id), JsonSerializer.Serialize<AgentEvent>(progress, JsonStateFile.LineOptions) + "\n", cancellationToken);

    /// <summary>Takes the file away as its call ends; one that cannot be is left, for nobody reads the progress of a call that ended.</summary>
    internal static void Remove(IFileSystem fileSystem, string stepDirectory, string call)
    {
        try
        {
            fileSystem.DeleteFile(Of(stepDirectory, call));
        }
        catch (Exception left) when (KnownCauses.FileFailure(left))
        {
            // Left where it is.
        }
    }

    /// <summary>The newest progress of the call; null where it told none, what it told of has ended and nothing else began, or it does not read - a look at a step fails on no such file.</summary>
    /// <param name="fileSystem">Reads the file.</param>
    /// <param name="stepDirectory">The step's own directory.</param>
    /// <param name="call">The call's id, as the stream holds it.</param>
    public static ToolCallProgressed? Read(IFileSystem fileSystem, string stepDirectory, string call)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);

        var file = Of(stepDirectory, call);

        try
        {
            return fileSystem.IsFileOrUnlooked(file) && JsonSerializer.Deserialize<AgentEvent>(fileSystem.ReadAllText(file), JsonStateFile.LineOptions) is ToolCallProgressed { Work.Count: > 0 } told ? told : null;
        }
        catch (Exception unread) when (unread is JsonException or NotSupportedException || KnownCauses.FileFailure(unread))
        {
            return null;
        }
    }
}
