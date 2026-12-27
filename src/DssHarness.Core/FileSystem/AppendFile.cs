using DssHarness.Core.Results;

namespace DssHarness.Core.FileSystem;

/// <summary>
/// One file of lines that only grows, open for its one writer (<see cref="IFileSystem.OpenForAppend"/>): what a writer
/// needs to take back a torn last line when it opens the file, and to add a line that is on the disk before the next is
/// taken - or, for a writer that puts its lines on the disk a batch at a time, a line the system holds at once and the
/// disk at the batch's flush. Readers stand beside it, sharing what it holds.
/// </summary>
public interface IAppendFile : IDisposable
{
    /// <summary>How many bytes the file holds now.</summary>
    long Length { get; }

    /// <summary>
    /// Fills <paramref name="buffer"/> with the bytes that begin at <paramref name="position"/>, every one of them: a read
    /// that comes back short is read on, never taken for the file's end.
    /// </summary>
    /// <param name="position">Where the bytes begin.</param>
    /// <param name="buffer">Where they go; its length is how many are read.</param>
    /// <exception cref="EndOfStreamException">The file ends before the buffer is filled.</exception>
    void ReadExactlyAt(long position, Span<byte> buffer);

    /// <summary>Cuts the file to its first <paramref name="length"/> bytes.</summary>
    /// <param name="length">How many bytes it keeps.</param>
    void TruncateTo(long length);

    /// <summary>
    /// Writes <paramref name="bytes"/> at the file's end, and returns once they are on the disk. Where they could not be
    /// put there - failed, refused or aborted by the system (<see cref="KnownCauses.FileFailure"/>) - what was written of
    /// them is taken back as far as the disk allows, so that bytes counted lost do not land later, and the failure is raised
    /// as it came.
    /// </summary>
    /// <param name="bytes">What is appended.</param>
    /// <exception cref="IOException">The bytes could not be written or put on the disk.</exception>
    void AppendFlushed(ReadOnlySpan<byte> bytes);

    /// <summary>
    /// Writes <paramref name="bytes"/> at the file's end, handed to the system before it returns - a reader sees them, and
    /// an end of this process loses none of them - and on the disk at the next <see cref="Flush"/>. Where they could not be
    /// written, what was written of them is taken back as <see cref="AppendFlushed"/>'s is. A file that puts every write on the
    /// disk as it takes it (<see cref="AppendFlushed"/>) needs no flush after it, which is what a file of no flush of its
    /// own does.
    /// </summary>
    /// <param name="bytes">What is appended.</param>
    /// <exception cref="IOException">The bytes could not be written.</exception>
    void Append(ReadOnlySpan<byte> bytes) => AppendFlushed(bytes);

    /// <summary>
    /// Puts every byte written since the last flush on the disk. Nothing is taken back where it cannot: what was written is
    /// the system's already, each line whole and in its order, and is counted written by its writer.
    /// </summary>
    /// <exception cref="IOException">What was written could not be put on the disk.</exception>
    void Flush()
    {
    }
}

/// <summary>
/// A file of lines not opened for writing because another writer - in this process or another - holds its claim
/// (<see cref="IFileSystem.OpenForAppend"/>). Raised for that alone: a claim that could not be taken for any other reason
/// - a read-only file system, a denial, a disk's failure, the system's abort of the open - is a plain
/// <see cref="IOException"/>, so a caller that leaves the file to the writer holding it never takes a failure of this
/// machine's for one.
/// </summary>
public sealed class AppendFileHeldException : IOException
{
    /// <summary>The file's claim is held, as <paramref name="message"/> says.</summary>
    /// <param name="message">Which file, and which claim.</param>
    /// <param name="innerException">What the system raised opening the claim.</param>
    public AppendFileHeldException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>
/// The real file behind <see cref="IAppendFile"/>: the writer's claim on a file beside it, held for as long as the writer
/// is open, and the file itself, open to read and write without a buffer of its own.
/// </summary>
/// <remarks>
/// <para>
/// One writer, on every system. Windows refuses a second writer of a file opened sharing reads only, but Linux and macOS
/// lock a file only by advice, and .NET asks them for a shared lock for any sharing but none - which a second writer is
/// granted as readily as the first. So the writer first claims <c>&lt;file&gt;.lock</c>, opened sharing nothing: an
/// exclusive lock of that open on Linux and macOS and a refusal of every other open on Windows, which a second writer -
/// in this process or another - is refused before it reads or cuts a byte of the file. Readers never open the claim, and
/// read the file beside its writer. The claim is left in place when the writer closes: removing it would let a writer
/// that opened it a moment before hold a lock on a file no later writer could see. One made for a file that must be there
/// and went before it was opened is taken away, for there is no file to write under it. That leaves one window, on Linux
/// and macOS alone: a writer that opened that claim and had not locked it yet as it was taken away locks a file no later
/// writer sees, and a second could then claim the same log beside it. It is accepted, with nothing made to close it: it
/// takes a second writer at a log in the moment after something else removed that log, and no two processes of this tool
/// come to that - each log has one writer, inside the section its record is written in, and the claim is what tells a
/// writer outside every section.
/// </para>
/// <para>
/// The file is opened without a buffer, so a write is the system's at once and a failure is raised by the write or the
/// flush that met it - never kept in a buffer to be written, and raised again, when the file is closed.
/// </para>
/// </remarks>
internal sealed class PhysicalAppendFile : IAppendFile
{
    /// <summary>What the writer's claim adds to the file's name.</summary>
    internal const string ClaimSuffix = ".lock";

    private readonly FileStream _claim;
    private readonly FileStream _file;

    private PhysicalAppendFile(FileStream claim, FileStream file)
    {
        _claim = claim;
        _file = file;
    }

    public long Length => _file.Length;

    /// <summary>
    /// Claims <paramref name="path"/> for its one writer, and opens it: made where it is not there, or, where it must be
    /// (<paramref name="existing"/>), looked at first - so one that is not there makes neither it nor its claim - and opened
    /// only as it stands, never made: one that went between the look and its opening leaves no claim this opening made, which
    /// is taken away again before it is raised.
    /// </summary>
    /// <param name="path">The file, its directory already there.</param>
    /// <param name="open">Opens the claim, then the file itself, each with the options given; the runtime's own unless a test says otherwise.</param>
    /// <param name="existing">Whether the file must be there (<see cref="IFileSystem.OpenExistingForAppend"/>).</param>
    /// <exception cref="FileNotFoundException">It must be there, and is not; nothing was made.</exception>
    /// <exception cref="DirectoryNotFoundException">It must be there, and a directory on its way is not; nothing was made.</exception>
    /// <exception cref="AppendFileHeldException">Another writer holds the file's claim.</exception>
    /// <exception cref="IOException">
    /// The claim could not be taken for any other reason - refused, denied or aborted by the system, said as that, naming the
    /// claim - or the file could not be opened.
    /// </exception>
    /// <exception cref="UnauthorizedAccessException">The claim is this writer's, and this process may not write the file.</exception>
    internal static PhysicalAppendFile Open(string path, Func<string, FileStreamOptions, FileStream>? open = null, bool existing = false)
    {
        open ??= (file, with) => new FileStream(file, with);

        // One that must be there is looked at before its claim is taken: where it is not, that is raised as it came, and
        // nothing is made; a path this process may not look at raises that, never "not there".
        if (existing)
        {
            _ = Asked(() => File.GetAttributes(path));
        }

        var claimPath = path + ClaimSuffix;
        var claimStood = !existing || File.Exists(claimPath);
        FileStream claim;

        try
        {
            claim = Asked(() => open(claimPath, new FileStreamOptions { Mode = FileMode.OpenOrCreate, Access = FileAccess.ReadWrite, Share = FileShare.None }));
        }
        catch (IOException ex) when (HeldElsewhere(ex))
        {
            throw new AppendFileHeldException($"'{path}' is not opened for writing: another writer holds its claim '{claimPath}'. Nothing was read or written.", ex);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex) && ex is not (FileNotFoundException or DirectoryNotFoundException or PathTooLongException))
        {
            throw new IOException($"'{path}' is not opened for writing: its claim '{claimPath}' could not be taken ({ex.Message}). Nothing was read or written.", ex);
        }

        try
        {
            var options = new FileStreamOptions
            {
                Mode = existing ? FileMode.Open : FileMode.OpenOrCreate,
                Access = FileAccess.ReadWrite,
                Share = FileShare.Read,
                BufferSize = 0,
            };

            return new PhysicalAppendFile(claim, Asked(() => open(path, options)));
        }
        catch (Exception met)
        {
            // The file went once it was looked at: the claim made for it here is beside no file, and goes with it - taken away
            // while it is held, so no writer that took it since loses it; a system that removes no file held open refuses
            // that, and refuses it too once another writer holds it. One that stood before is its writers', and stays. On
            // Linux and macOS a writer that opened the claim and has not locked it yet is not seen here, and keeps a claim no
            // later writer meets: accepted, for no two writers of this tool come to one log at once (see the remarks).
            var goes = !claimStood && met is FileNotFoundException or DirectoryNotFoundException;
            var gone = goes && TakenAway(claimPath);
            claim.Dispose();

            if (goes && !gone)
            {
                _ = TakenAway(claimPath);
            }

            throw;
        }

        // A file that must be there and is being deleted, or in a directory that is, is not there, as a read of it says
        // (IFileSystem.OpenRead): Windows denies each step of its opening, so what became of the file is asked. One that is made
        // where it is not there is denied still, for Windows makes none while the one before it goes.
        T Asked<T>(Func<T> step)
        {
            try
            {
                return step();
            }
            catch (UnauthorizedAccessException denied)
            {
                if (existing && FileHolds.DeniedAsItWent(denied, path, followed: true))
                {
                    throw new FileNotFoundException($"'{path}' is not there: it was deleted as it was opened.", path, denied);
                }

                throw;
            }
        }
    }

    /// <summary>
    /// Takes away the claim an opening made of a file that is not there, and says whether it did: what stops it is never
    /// raised over the opening's own failure, for a claim left beside no file is the next writer's of that file to take.
    /// </summary>
    /// <param name="claimPath">The claim.</param>
    private static bool TakenAway(string claimPath)
    {
        try
        {
            File.Delete(claimPath);
            return true;
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return false;
        }
    }

    public void ReadExactlyAt(long position, Span<byte> buffer)
    {
        _file.Position = position;
        _file.ReadExactly(buffer);
    }

    public void TruncateTo(long length) => _file.SetLength(length);

    public void AppendFlushed(ReadOnlySpan<byte> bytes)
    {
        var end = _file.Seek(0, SeekOrigin.End);

        try
        {
            _file.Write(bytes);
            _file.Flush(flushToDisk: true);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            TakeBack(end);
            throw;
        }
    }

    public void Append(ReadOnlySpan<byte> bytes)
    {
        var end = _file.Seek(0, SeekOrigin.End);

        try
        {
            // The file has no buffer of its own: the write is the system's when it returns.
            _file.Write(bytes);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            TakeBack(end);
            throw;
        }
    }

    public void Flush() => _file.Flush(flushToDisk: true);

    public void Dispose()
    {
        try
        {
            _file.Dispose();
        }
        finally
        {
            _claim.Dispose();
        }
    }

    /// <summary>
    /// Whether <paramref name="refusal"/>, raised opening the claim, says another open holds it - and nothing else: on
    /// Windows a sharing or a lock violation, the system refusing an open the claim's sharing nothing forbids; on Linux and
    /// macOS the exclusive lock .NET asks of an open sharing nothing refused (EWOULDBLOCK), which .NET raises with the
    /// system's own error number. A read-only file system, a disk's failure, any other refusal is no writer's hold.
    /// </summary>
    /// <param name="refusal">What opening the claim raised.</param>
    private static bool HeldElsewhere(IOException refusal)
        => FileHolds.HeldElsewhere(refusal);

    /// <summary>
    /// Cuts the file back to <paramref name="end"/>, where an append failed: a line the disk did not take whole is not
    /// left to land later. Where the disk will not even do that, the next opening takes a torn line back all the same, so
    /// the failure of the append is the one raised.
    /// </summary>
    /// <param name="end">Where the file ended before the append.</param>
    private void TakeBack(long end)
    {
        try
        {
            _file.SetLength(end);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            // The append's own failure is the one that matters, and is raised by the caller.
        }
    }
}

