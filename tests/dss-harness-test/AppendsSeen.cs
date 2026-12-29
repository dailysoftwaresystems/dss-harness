using System.Text;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;

namespace DssHarness.Tests;

/// <summary>
/// The real file system, saying in order what is done to each file by its name: its bytes put on the disk before it is in its
/// place, and how many (<c>on the disk</c>), its putting there (<c>put</c>), and its removal (<c>removed</c>).
/// </summary>
/// <param name="inner">The file system every member passes through to.</param>
internal sealed class PutsSeen(IFileSystem inner) : PassThroughFileSystem(inner)
{
    private string _writing = string.Empty;

    /// <summary>What was done, in order.</summary>
    public List<string> Done { get; } = [];

    public override void WriteAtomic(string path, Action<Stream> write, CancellationToken cancellationToken)
    {
        _writing = Path.GetFileName(path);
        base.WriteAtomic(path, write, cancellationToken);
        Done.Add($"{Path.GetFileName(path)} put");
    }

    public override void PutOnDisk(Stream written)
    {
        base.PutOnDisk(written);
        Done.Add(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{_writing} on the disk, {written.Length} bytes"));
    }

    public override void DeleteFile(string path)
    {
        base.DeleteFile(path);
        Done.Add($"{Path.GetFileName(path)} removed");
    }
}

/// <summary>
/// The real file system on a machine whose power may be cut: a file written whole whose bytes its writer did not put on the
/// disk keeps its place and its length, and holds zeros, as such a cut leaves it.
/// </summary>
/// <param name="inner">The file system every member passes through to.</param>
internal sealed class PowerCut(IFileSystem inner) : PassThroughFileSystem(inner)
{
    private readonly Dictionary<Stream, long> _landed = [];
    private readonly HashSet<string> _unlanded = new(StringComparer.Ordinal);

    public override void WriteAtomic(string path, Action<Stream> write, CancellationToken cancellationToken)
        => base.WriteAtomic(path, stream => Written(path, stream, write), cancellationToken);

    public override void WriteAtomicIntoExisting(string path, Action<Stream> write, CancellationToken cancellationToken)
        => base.WriteAtomicIntoExisting(path, stream => Written(path, stream, write), cancellationToken);

    public override void PutOnDisk(Stream written)
    {
        base.PutOnDisk(written);
        _landed[written] = written.Length;
    }

    /// <summary>The power is cut: the files left without their bytes, by their names.</summary>
    public IReadOnlyList<string> Cut()
    {
        var torn = _unlanded.Where(File.Exists).ToList();

        foreach (var path in torn)
        {
            File.WriteAllBytes(path, new byte[new FileInfo(path).Length]);
        }

        return [.. torn.Select(path => Path.GetFileName(path)!).Order(StringComparer.Ordinal)];
    }

    private void Written(string path, Stream stream, Action<Stream> write)
    {
        write(stream);

        // What is written after the last put is not on the disk either.
        _ = _landed.Remove(stream, out var landed) && landed == stream.Length ? _unlanded.Remove(path) : _unlanded.Add(path);
    }
}

/// <summary>
/// A file system whose logs take every line and put none on the disk while it is told to, as a disk that fails at the flush
/// does: a writer that says a line is on the disk is told, and one that only handed it to the system is not.
/// </summary>
/// <param name="inner">The file system every member passes through to.</param>
internal sealed class FailingFlushes(IFileSystem inner) : PassThroughFileSystem(inner)
{
    /// <summary>What a flush that fails says.</summary>
    public const string Why = "the disk failed at the flush";

    public bool Failing { get; set; }

    public override IAppendFile OpenForAppend(string path)
        => new AppendsSeen(base.OpenForAppend(path), () => { }, () =>
        {
            if (Failing)
            {
                throw new IOException(Why);
            }
        });
}

/// <summary>A log open for its writer, each line said as the writer comes to append it, before any byte of it is written.</summary>
/// <param name="inner">The log.</param>
/// <param name="coming">What is told: one that throws leaves the line unwritten.</param>
/// <param name="flushing">What is told as the writer comes to put on the disk what it wrote, a line's own append that puts it there among them.</param>
/// <param name="cutting">What is told as the writer comes to cut it back.</param>
internal sealed class AppendsSeen(IAppendFile inner, Action coming, Action? flushing = null, Action? cutting = null) : IAppendFile
{
    public long Length => inner.Length;

    public void ReadExactlyAt(long position, Span<byte> buffer) => inner.ReadExactlyAt(position, buffer);

    public void TruncateTo(long length)
    {
        cutting?.Invoke();
        inner.TruncateTo(length);
    }

    public void AppendFlushed(ReadOnlySpan<byte> bytes)
    {
        coming();
        flushing?.Invoke();
        inner.AppendFlushed(bytes);
    }

    public void Append(ReadOnlySpan<byte> bytes)
    {
        coming();
        inner.Append(bytes);
    }

    public void Flush()
    {
        flushing?.Invoke();
        inner.Flush();
    }

    public void Dispose() => inner.Dispose();
}

/// <summary>A log open for its writer, each line told, whole, as the writer comes to append it, before any byte of it is written.</summary>
/// <param name="inner">The log.</param>
/// <param name="coming">What is told each line: one that throws leaves it unwritten.</param>
/// <param name="cutting">What is told as the writer comes to cut it back.</param>
/// <param name="made">What is told each line once it is written: never one the log refused.</param>
internal sealed class LinesSeen(IAppendFile inner, Action<string> coming, Action? cutting = null, Action<string>? made = null) : IAppendFile
{
    public long Length => inner.Length;

    public void ReadExactlyAt(long position, Span<byte> buffer) => inner.ReadExactlyAt(position, buffer);

    public void TruncateTo(long length)
    {
        cutting?.Invoke();
        inner.TruncateTo(length);
    }

    public void AppendFlushed(ReadOnlySpan<byte> bytes)
    {
        var line = Encoding.UTF8.GetString(bytes);
        coming(line);
        inner.AppendFlushed(bytes);
        made?.Invoke(line);
    }

    public void Append(ReadOnlySpan<byte> bytes)
    {
        var line = Encoding.UTF8.GetString(bytes);
        coming(line);
        inner.Append(bytes);
        made?.Invoke(line);
    }

    public void Flush() => inner.Flush();

    public void Dispose() => inner.Dispose();
}

/// <summary>
/// The real file system as a process that ends leaves it: its first <paramref name="writes"/> writes - a file made whole, a
/// line of a log, a log cut back, a file removed - are made, and none after them, each of which fails.
/// </summary>
/// <param name="inner">The file system every member passes through to.</param>
/// <param name="writes">How many writes are made.</param>
internal sealed class EndsAtAWrite(IFileSystem inner, int writes) : PassThroughFileSystem(inner)
{
    private readonly Lock _gate = new();
    private readonly List<(string File, string Text)> _made = [];

    /// <summary>Whether a write came after the last that is made.</summary>
    public bool Ended { get; private set; }

    /// <summary>Every write made, in order: the file's name, and what it wrote; nothing for a log cut back or a file removed.</summary>
    public IReadOnlyList<(string File, string Text)> Made
    {
        get
        {
            lock (_gate)
            {
                return [.. _made];
            }
        }
    }

    public override void WriteAtomic(string path, Action<Stream> write, CancellationToken cancellationToken)
    {
        (var text, write) = WrittenText(write);
        Make(path, text);
        base.WriteAtomic(path, write, cancellationToken);
    }

    public override IAppendFile OpenForAppend(string path)
        => new LinesSeen(base.OpenForAppend(path), line => Make(path, line), () => Make(path));

    public override void DeleteFile(string path)
    {
        Make(path);
        base.DeleteFile(path);
    }

    private void Make(string path, string text = "")
    {
        lock (_gate)
        {
            if (_made.Count >= writes)
            {
                Ended = true;
                throw new IOException("the process ended before this write");
            }

            _made.Add((Path.GetFileName(path), text));
        }
    }
}

/// <summary>
/// The real file system, but for the first write - or the first <paramref name="times"/> - that puts <paramref name="words"/> into a file named <paramref name="file"/>
/// - the whole of it, or a line of a log - which throws <paramref name="failure"/> with nothing written, as a disk full for
/// that moment does; every write after it is made.
/// </summary>
/// <param name="inner">The file system every member passes through to.</param>
/// <param name="file">The file's name.</param>
/// <param name="words">What the write that fails writes.</param>
/// <param name="failure">What it throws.</param>
/// <param name="times">How many such writes fail: one, unless told otherwise.</param>
internal sealed class WriteFailsOnce(IFileSystem inner, string file, string words, Exception failure, int times = 1) : PassThroughFileSystem(inner)
{
    private int _failed;

    /// <summary>The records of run <c>r1</c>, written through such a file system.</summary>
    public static FlowRunRecords Records(HarnessFactory harness, OrchestratorLayout layout, WorkflowDefinition definition, string file, string words, Exception failure, int times = 1)
        => Records(new WriteFailsOnce(harness.FileSystem, file, words, failure, times), harness, layout, definition);

    /// <summary>The records of run <c>r1</c>, written through <paramref name="files"/>: one such file system over another where several writes fail, each as it does.</summary>
    public static FlowRunRecords Records(WriteFailsOnce files, HarnessFactory harness, OrchestratorLayout layout, WorkflowDefinition definition)
    {
        return new FlowRunRecords(files, new OrchestrationStore(files, harness.Output), layout, FlowRunContext.Of("r1", definition));
    }

    public override void WriteAtomic(string path, Action<Stream> write, CancellationToken cancellationToken)
    {
        (var text, write) = WrittenText(write);
        FailOnce(path, text);
        base.WriteAtomic(path, write, cancellationToken);
    }

    public override IAppendFile OpenForAppend(string path) => new LinesSeen(base.OpenForAppend(path), line => FailOnce(path, line));

    private void FailOnce(string path, string text)
    {
        if (_failed < times && Path.GetFileName(path) == file && text.Contains(words, StringComparison.Ordinal))
        {
            _failed++;
            throw failure;
        }
    }
}

/// <summary>
/// A file system whose every write of the files named <paramref name="file"/> fails from the first <paramref name="from"/>
/// says, with nothing written, as one another program holds does; every other file is written.
/// </summary>
/// <param name="inner">The file system every member passes through to.</param>
/// <param name="file">The files' name.</param>
/// <param name="from">Told what each write of them would write, until the first that fails.</param>
internal sealed class WritesHeld(IFileSystem inner, string file, Func<System.Text.Json.Nodes.JsonNode, bool> from) : PassThroughFileSystem(inner)
{
    private volatile bool _held;

    /// <summary>What each write that failed threw.</summary>
    public IOException Failure { get; } = new("The process cannot access the file because it is being used by another process.");

    /// <summary>Whether a write failed.</summary>
    public bool Held => _held;

    public override void WriteAtomic(string path, Action<Stream> write, CancellationToken cancellationToken)
    {
        if (Path.GetFileName(path) == file)
        {
            (var text, write) = WrittenText(write);

            if (_held || from(System.Text.Json.Nodes.JsonNode.Parse(text)!))
            {
                _held = true;
                throw Failure;
            }
        }

        base.WriteAtomic(path, write, cancellationToken);
    }
}

/// <summary>
/// A file system whose every write of the run's facts (<c>flow.json</c>), which make a change of the run its own, fails from the first
/// change after which the redirects the run owes are what <paramref name="from"/> says, with nothing written, as one another program
/// holds does; every other file is written - the line of the run's steps that says what turned of its redirects, before its facts, too.
/// </summary>
/// <param name="inner">The file system every member passes through to.</param>
/// <param name="from">Told the redirects the run would owe by each write of its facts, until the first that fails.</param>
internal sealed class RedirectsHeld(IFileSystem inner, Func<IReadOnlyList<FlowRedirectRecord>, bool> from) : PassThroughFileSystem(inner)
{
    private readonly Lock _gate = new();
    private RecordEntries<FlowRedirectRecord> _owed = RecordEntries<FlowRedirectRecord>.None();
    private FlowRedirectsTurn? _turn;
    private volatile bool _held;

    /// <summary>What each write that failed threw.</summary>
    public IOException Failure { get; } = new("The process cannot access the file because it is being used by another process.");

    /// <summary>Whether a write failed.</summary>
    public bool Held => _held;

    /// <summary>One whose writes of the run's facts fail from the first change after which the run owes what <paramref name="from"/> says.</summary>
    /// <param name="inner">The file system every member passes through to.</param>
    /// <param name="from">Told the redirects the run would owe.</param>
    public static RedirectsHeld State(IFileSystem inner, Func<IReadOnlyList<FlowRedirectRecord>, bool> from) => new(inner, from);

    /// <summary>One whose writes of the run's facts fail from the first change after which it owes no asking redirect any more, once one was owed.</summary>
    /// <param name="inner">The file system every member passes through to.</param>
    public static RedirectsHeld OnceNoneAsks(IFileSystem inner)
    {
        var wasAsking = false;
        return State(inner, redirects =>
        {
            var asks = redirects.Any(redirect => redirect.Question is not null);
            wasAsking |= asks;
            return wasAsking && !asks;
        });
    }

    public override IAppendFile OpenForAppend(string path)
        => Path.GetFileName(path) != OrchestratorLayout.StepsFileName ? base.OpenForAppend(path) : new LinesSeen(base.OpenForAppend(path), line =>
        {
            lock (_gate)
            {
                _turn = System.Text.Json.JsonSerializer.Deserialize<FlowStepsLine>(line, JsonStateFile.LineOptions)!.Redirects;
            }
        });

    public override void WriteAtomic(string path, Action<Stream> write, CancellationToken cancellationToken)
    {
        if (Path.GetFileName(path) == OrchestratorLayout.FlowFileName)
        {
            lock (_gate)
            {
                var owes = _turn?.After(_owed) ?? _owed;

                if (_held || from(owes))
                {
                    _held = true;
                    throw Failure;
                }

                (_owed, _turn) = (owes, null);
            }
        }

        base.WriteAtomic(path, write, cancellationToken);
    }
}
