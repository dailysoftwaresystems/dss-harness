namespace DssHarness.Core.FileSystem;

/// <summary>
/// A file <see cref="IFileSystem.CreateNew"/> made, open: read and written as the open it is over is, and removed from its
/// place as it is disposed. What that removal found is answered once it is (<see cref="AnotherStands"/>), never told by it:
/// the file is let go under what its maker holds, where a line would hold every other process for as long as it took to
/// write, and only its maker knows when it may be said. Let go once, however many times and from whatever thread it is
/// disposed (<see cref="LetGo"/>): a second removal would ask which file it is of an open already closed.
/// </summary>
/// <param name="held">The file, open; let go as this is disposed.</param>
public class FileMade(Stream held) : Stream
{
    private int _letGo;

    /// <summary>
    /// Whether the file's place held, as this was disposed, what its file system tells as another file, which was left as it
    /// stands; <see langword="false"/> where this one was removed, or nothing stood there, and until it is disposed - and always
    /// on Windows, where the system removes the file by its handle, whatever name it then has, and its place is not looked at:
    /// another's there is left, and not answered. A mount
    /// that numbers files by their names tells this one so where it was put in place by a second name: its maker tells the two
    /// apart by what it holds (<see cref="Execution.SystemsClaim"/>).
    /// </summary>
    public virtual bool AnotherStands => false;

    /// <inheritdoc/>
    public override bool CanRead => held.CanRead;

    /// <inheritdoc/>
    public override bool CanSeek => held.CanSeek;

    /// <inheritdoc/>
    public override bool CanWrite => held.CanWrite;

    /// <inheritdoc/>
    public override long Length => held.Length;

    /// <inheritdoc/>
    public override long Position { get => held.Position; set => held.Position = value; }

    /// <inheritdoc/>
    public override void Flush() => held.Flush();

    /// <inheritdoc/>
    public override int Read(byte[] buffer, int offset, int count) => held.Read(buffer, offset, count);

    /// <inheritdoc/>
    public override long Seek(long offset, SeekOrigin origin) => held.Seek(offset, origin);

    /// <inheritdoc/>
    public override void SetLength(long value) => held.SetLength(value);

    /// <inheritdoc/>
    public override void Write(byte[] buffer, int offset, int count) => held.Write(buffer, offset, count);

    /// <inheritdoc/>
    protected sealed override void Dispose(bool disposing)
    {
        if (disposing && Interlocked.Exchange(ref _letGo, 1) == 0)
        {
            LetGo();
        }

        base.Dispose(disposing);
    }

    /// <summary>
    /// Lets the file go, as this is first disposed and never again: the one step a file made over another, or removed in a
    /// way of its own, overrides, calling this one for the file it is over.
    /// </summary>
    protected virtual void LetGo() => held.Dispose();
}
