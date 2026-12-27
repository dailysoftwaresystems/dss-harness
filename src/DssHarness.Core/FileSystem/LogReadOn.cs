using DssHarness.Core.Execution;
using DssHarness.Core.Output;
using DssHarness.Core.Results;

namespace DssHarness.Core.FileSystem;

/// <summary>What a reading of a log gave (<see cref="LogReadOn"/>).</summary>
/// <param name="Lines">The lines read, as the log holds them, each without its ending.</param>
/// <param name="First">The number of the first of them in the log, from 1; of the next one, where none was read.</param>
/// <param name="Next">Where the next reading goes on from (<see cref="LogCursor"/>).</param>
/// <param name="More">Whether the log held a whole line past them as it was read.</param>
public sealed record LogPart(IReadOnlyList<string> Lines, int First, string Next, bool More);

/// <summary>
/// Reads a log as it is written from where an earlier reading ended: the one way a command answers a log raw, whichever log.
/// Whole lines alone are given - half of one its writer is in is given once it is whole - and nothing before the cursor is
/// read but the one line that ends there, which tells whether the log is the one read before.
/// </summary>
public static class LogReadOn
{
    /// <summary>Reads the lines of <paramref name="path"/> from <paramref name="from"/> on.</summary>
    /// <param name="fileSystem">Reads the log.</param>
    /// <param name="path">The log.</param>
    /// <param name="from">The cursor an earlier reading gave (<see cref="LogPart.Next"/>); <see langword="null"/> for the log's start.</param>
    /// <param name="lines">The most lines asked for; <see langword="null"/> for every one there is.</param>
    /// <param name="ask">Asks the log's own id, of one that has one (<see cref="LogId"/>); <see langword="null"/> of one that has none.</param>
    /// <exception cref="HarnessException">
    /// <paramref name="from"/> is no cursor (<see cref="HarnessExit.UsageError"/>); the log is not there, or was made again since
    /// the cursor was given (<see cref="HarnessExit.Refused"/>); or it could not be read, in the code of that failure.
    /// </exception>
    public static LogPart Read(IFileSystem fileSystem, string path, string? from = null, int? lines = null, Func<LogId>? ask = null)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentOutOfRangeException.ThrowIfLessThan(lines ?? 1, 1);

        var cursor = LogCursor.Start;

        if (from is not null && !LogCursor.TryParse(from, out cursor))
        {
            throw new HarnessException(HarnessExit.UsageError, $"'{from}' is no place to read on from: give the 'next' an earlier reading of the same log answered.");
        }

        try
        {
            return FileHeld.Said(path, () => LogId.Steady(ask ?? (() => LogId.None), log => Read(fileSystem, path, cursor, lines, log)).Read);
        }
        catch (LogCutException cut)
        {
            throw new HarnessException(HarnessExit.Refused, $"{ReportText.Sentence(cut.Message)} Nothing is read on from there: read it from its start.", cut);
        }
        catch (Exception gone) when (gone is FileNotFoundException or DirectoryNotFoundException)
        {
            throw new HarnessException(HarnessExit.Refused, $"There is no '{path}'.", gone);
        }
        catch (Exception unread) when (KnownCauses.FileFailure(unread))
        {
            throw KnownCauses.UnplacedInOtherWords(unread, why => $"'{path}' could not be read: {why}");
        }
    }

    private static LogPart Read(IFileSystem fileSystem, string path, LogCursor cursor, int? lines, LogId log)
    {
        if (cursor.Last is { } kept)
        {
            kept.Check(fileSystem, path, cursor.Place);
            kept.Same(path, cursor.Place, log, () => fileSystem.StandingOf(path)?.Length ?? 0);
        }

        using var stream = LogLines.Opened(path, cursor.Place.Bytes, () => fileSystem.OpenRead(path));

        stream.Seek(cursor.Place.Bytes, SeekOrigin.Begin);

        var read = new List<string>();
        var last = new LogLastLine(cursor.Place.Bytes);
        var whole = cursor.Place;
        var began = cursor.Place.Bytes;
        var more = false;

        foreach (var (text, ended, ends) in LogLines.Split((_, buffer) => Given(stream, buffer, last), cursor.Place))
        {
            if (!ended)
            {
                break;
            }

            if (read.Count == lines)
            {
                more = true;
                break;
            }

            read.Add(PhaseOutput.WithoutEnding(text));
            began = whole.Bytes;
            last.Begins(began);
            whole = ends;
        }

        var mark = read.Count == 0 ? cursor.Last : last.Mark(began, whole.Bytes, log);

        return new LogPart(read, cursor.Place.Lines + 1, new LogCursor(whole, mark).ToString(), more);
    }

    private static int Given(Stream stream, Span<byte> buffer, LogLastLine last)
    {
        var given = stream.Read(buffer);

        last.Give(buffer[..given]);

        return given;
    }
}
