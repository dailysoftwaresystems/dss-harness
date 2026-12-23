using System.Collections.Concurrent;

namespace DssHarness.Core.Codebase;

/// <summary>
/// The extracts of a graph's files that are kept on the disk, each read where first asked and held until what asked them ends
/// (<see cref="LetGo"/>), each text of them once (<see cref="SharedTexts"/>): so what a process holds of a graph between two calls is the names of its extracts, however many files it is of.
/// </summary>
/// <param name="read">Reads the extract of a file by its path and the name its extract is kept by; raises where it does not read (<see cref="CodeGraphExtractUnreadException"/>).</param>
internal sealed class CodeGraphKeptExtracts(Func<string, string, FileExtract> read)
{
    private readonly ConcurrentQueue<CodeGraphKeptExtract> _held = new();
    private readonly SharedTexts _texts = new();

    /// <summary>
    /// The extract of the file at <paramref name="path"/> kept by <paramref name="name"/>, <paramref name="extract"/> where it is at hand; one not yet made is
    /// made by <paramref name="make"/>, which keeps it, where it is first asked.
    /// </summary>
    public CodeGraphKeptExtract Of(string path, string name, FileExtract? extract = null, Func<FileExtract>? make = null)
    {
        var kept = new CodeGraphKeptExtract(this, path, name, make);

        if (extract is not null)
        {
            kept.Hold(extract);
        }

        return kept;
    }

    /// <summary>Lets go of each extract read, or given, since the last time: a step each.</summary>
    public void LetGo()
    {
        while (_held.TryDequeue(out var kept))
        {
            Work.Step();
            kept.LetGo();
        }

        _texts.Clear();
    }

    internal FileExtract Read(CodeGraphKeptExtract kept, Func<FileExtract>? make) => make is null ? read(kept.Path, kept.Name) : make();

    /// <summary>Holds <paramref name="extract"/> as <paramref name="kept"/>'s until they are let go, each text of it the one held for it.</summary>
    internal FileExtract Holds(CodeGraphKeptExtract kept, FileExtract extract)
    {
        extract.Share(_texts);
        _held.Enqueue(kept);
        return extract;
    }
}

/// <summary>One file's extract, kept on the disk by its name (<see cref="CodeGraphKeptExtracts"/>).</summary>
/// <param name="of">Those it is among.</param>
/// <param name="path">The file's path.</param>
/// <param name="name">What it is kept by.</param>
/// <param name="make">Makes it, and keeps it on the disk, where it is asked before it was; null where it is there.</param>
internal sealed class CodeGraphKeptExtract(CodeGraphKeptExtracts of, string path, string name, Func<FileExtract>? make)
{
    private readonly Lock _reading = new();
    private FileExtract? _extract;

    /// <summary>The file's path.</summary>
    public string Path => path;

    /// <summary>What it is kept by.</summary>
    public string Name => name;

    /// <summary>The extract: the one held, else read now and held, one object to every asker until it is let go.</summary>
    public FileExtract Value
    {
        get
        {
            if (Volatile.Read(ref _extract) is { } held)
            {
                return held;
            }

            lock (_reading)
            {
                if (_extract is { } now)
                {
                    return now;
                }

                var made = of.Holds(this, of.Read(this, make));
                Volatile.Write(ref _extract, made);
                return made;
            }
        }
    }

    internal void Hold(FileExtract extract) => Volatile.Write(ref _extract, of.Holds(this, extract));

    internal void LetGo() => Volatile.Write(ref _extract, null);
}

/// <summary>An extract a graph keeps that is there no more, or does not read: what is made of the graph's files is made again with each of them read.</summary>
/// <param name="path">The file it is of.</param>
/// <param name="name">What it was kept by.</param>
internal sealed class CodeGraphExtractUnreadException(string path, string name) : Exception($"the extract '{name}' of '{path}' does not read");
