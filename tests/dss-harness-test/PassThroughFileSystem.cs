using System.Text;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Results;
using Microsoft.Win32.SafeHandles;

namespace DssHarness.Tests;

/// <summary>
/// The real file system, member for member, for a double to change what it needs to: every member is
/// virtual, so a double says only what it does differently.
/// </summary>
/// <param name="inner">The file system every member passes through to.</param>
internal class PassThroughFileSystem(IFileSystem inner) : IFileSystem
{
    public virtual bool FileExists(string path) => inner.FileExists(path);

    public virtual bool DirectoryExists(string path) => inner.DirectoryExists(path);

    public virtual IReadOnlyList<(string Entry, bool Link)> LinksAndDirectories(string path) => inner.LinksAndDirectories(path);

    public virtual IReadOnlyList<string> GitEntriesAndDirectories(string path) => inner.GitEntriesAndDirectories(path);

    public virtual FileStanding? StandingOf(string path) => inner.StandingOf(path);

    public virtual PathKind KindOf(string path) => inner.KindOf(path);

    public virtual PathKind KindOf(string path, bool linkKind) => inner.KindOf(path, linkKind);

    public virtual bool IsSpecialFile(string path) => inner.IsSpecialFile(path);

    public virtual bool OpensNothing(string path) => inner.OpensNothing(path);

    public virtual string ResolveLinks(string path) => inner.ResolveLinks(path);

    public virtual string ResolveLinks(string path, Action<string, string> followed) => inner.ResolveLinks(path, followed);

    public virtual OpenedPath Opened(string spelt, string directory) => inner.Opened(spelt, directory);

    public virtual void CreateDirectory(string path) => inner.CreateDirectory(path);

    public virtual void DeleteFile(string path) => inner.DeleteFile(path);

    /// <inheritdoc/>
    public virtual string TemporaryDirectory => inner.TemporaryDirectory;

    /// <inheritdoc/>
    public virtual string CopyToTemporaryFile(string path) => inner.CopyToTemporaryFile(path);

    public virtual string CopyToTemporaryFile(Stream opened) => inner.CopyToTemporaryFile(opened);

    public virtual void CopyFile(string source, string destination, bool overwrite = false)
        => inner.CopyFile(source, destination, overwrite);

    public virtual void CopyFile(Stream opened, string destination, bool overwrite = false)
        => inner.CopyFile(opened, destination, overwrite);

    public virtual Task ReplaceFileAsync(string source, string destination, CancellationToken cancellationToken)
        => inner.ReplaceFileAsync(source, destination, cancellationToken);

    public virtual void DeleteDirectory(string path) => inner.DeleteDirectory(path);

    public virtual void EmptyDirectory(string path, IReadOnlyCollection<string> keeping, CancellationToken cancellationToken = default)
        => inner.EmptyDirectory(path, keeping, cancellationToken);

    public virtual Task MoveDirectoryAsync(string source, string destination, CancellationToken cancellationToken)
        => inner.MoveDirectoryAsync(source, destination, cancellationToken);

    public virtual bool IsLink(string path) => inner.IsLink(path);

    public virtual bool IsHidden(string path) => inner.IsHidden(path);

    public virtual Func<string, bool>? HiddenBelow(string directory) => inner.HiddenBelow(directory);

    public virtual string? SymbolicLinkTarget(string path) => inner.SymbolicLinkTarget(path);

    public virtual void CreateDirectoryLink(string path, string target) => inner.CreateDirectoryLink(path, target);

    public virtual long DirectorySize(string path) => inner.DirectorySize(path);

    public virtual DiskSpace SpaceAt(string path) => inner.SpaceAt(path);

    public virtual IEnumerable<string> EnumerateFiles(string path, bool recursive) => inner.EnumerateFiles(path, recursive);

    public virtual IEnumerable<string> EnumerateFiles(string path, bool recursive, Action<string> hidden) => inner.EnumerateFiles(path, recursive, hidden);

    public virtual IEnumerable<string> EnumerateReachableFiles(string path, Action<string, Exception> unread) => inner.EnumerateReachableFiles(path, unread);

    public virtual IEnumerable<WrittenFile> EnumerateWrittenFiles(string path) => inner.EnumerateWrittenFiles(path);

    public virtual (IReadOnlyList<WrittenFile> Files, IReadOnlyList<string> Directories) ListWritten(string path) => inner.ListWritten(path);

    public virtual IEnumerable<string> EnumerateDirectoryLinks(string path) => inner.EnumerateDirectoryLinks(path);

    public virtual IReadOnlyList<string> RemoveJunctions(string path) => inner.RemoveJunctions(path);

    public virtual IReadOnlyList<HeldEntry> FindHeld(string path, CancellationToken cancellationToken = default)
        => inner.FindHeld(path, cancellationToken);

    public virtual IEnumerable<string> EnumerateDirectories(string path) => inner.EnumerateDirectories(path);

    public virtual Stream OpenRead(string path) => inner.OpenRead(path);

    public virtual string FinalPathOf(Stream opened) => inner.FinalPathOf(opened);

    /// <summary>As the file system puts it there; what a double holds in memory before it writes it is on no disk yet.</summary>
    /// <param name="written">The stream a writer was handed.</param>
    public virtual void PutOnDisk(Stream written)
    {
        if (written is not MemoryStream)
        {
            inner.PutOnDisk(written);
        }
    }

    public virtual string FinalPathAt(string directory) => inner.FinalPathAt(directory);

    public virtual string? OpensAt(string path) => inner.OpensAt(path);

    public virtual string? AliasTargetOf(string path) => inner.AliasTargetOf(path);

    public virtual HeldDirectory Hold(string anchor, string directory, bool make, string? asked = null) => inner.Hold(anchor, directory, make, asked);

    public virtual IAppendFile OpenForAppend(string path) => inner.OpenForAppend(path);

    /// <summary>
    /// Opens a file of lines only where it is there, as the inner file system does - nothing made where it is not, and what
    /// it raises raised as it came - and hands it on through <see cref="OpenForAppend"/>, so a double that watches, counts or
    /// cuts what is appended sees these opens too.
    /// </summary>
    public virtual IAppendFile OpenExistingForAppend(string path)
    {
        inner.OpenExistingForAppend(path).Dispose();
        return OpenForAppend(path);
    }

    public virtual Stream OpenToWrite(string path) => inner.OpenToWrite(path);

    public virtual FileMade CreateNew(string path, byte[] contents, string making, byte[]? held = null) => inner.CreateNew(path, contents, making, held);

    public virtual UnheldRemoval RemoveUnheld(string path, Func<byte[], bool> itIs) => inner.RemoveUnheld(path, itIs);

    public virtual string FileSystemIdOf(string path) => inner.FileSystemIdOf(path);

    public virtual IDisposable MadeOnce(string place) => inner.MadeOnce(place);

    public virtual DateTime LastWriteTimeUtc(string path) => inner.LastWriteTimeUtc(path);

    public virtual DateTime DirectoryLastWriteTimeUtc(string path) => inner.DirectoryLastWriteTimeUtc(path);

    public virtual DateTime CreationTimeUtc(string path) => inner.CreationTimeUtc(path);

    public virtual void SetLastWriteTimeUtc(string path, DateTime writtenUtc) => inner.SetLastWriteTimeUtc(path, writtenUtc);

    public virtual Task WriteAllBytesAtomicAsync(string path, byte[] contents, CancellationToken cancellationToken = default)
        => inner.WriteAllBytesAtomicAsync(path, contents, cancellationToken);

    public virtual void WriteAtomic(string path, Action<Stream> write, CancellationToken cancellationToken) => inner.WriteAtomic(path, write, cancellationToken);

    public virtual bool WriteAtomicOver(string path, Action<Stream> write, Func<bool> stands, CancellationToken cancellationToken) => inner.WriteAtomicOver(path, write, stands, cancellationToken);

    public virtual void WriteAtomicIntoExisting(string path, Action<Stream> write, CancellationToken cancellationToken) => inner.WriteAtomicIntoExisting(path, write, cancellationToken);

    public virtual void ProtectSecretFile(string path) => inner.ProtectSecretFile(path);

    /// <summary><paramref name="text"/>, as a file holding it reads: for a double that says what a file holds.</summary>
    /// <param name="text">What the file holds.</param>
    protected static Stream Reading(string text) => new MemoryStream(Encoding.UTF8.GetBytes(text));

    /// <summary>
    /// What <paramref name="write"/> writes, as text, and a write of those same bytes again: for a double that decides by
    /// what a file is written holding, and still writes it.
    /// </summary>
    /// <param name="write">The write.</param>
    protected static (string Text, Action<Stream> Again) WrittenText(Action<Stream> write)
    {
        using var buffer = new MemoryStream();
        write(buffer);
        var bytes = buffer.ToArray();

        return (Encoding.UTF8.GetString(bytes), stream => stream.Write(bytes));
    }
}

/// <summary>
/// The real file system, for a double that steps in as a file is opened to be read, however it is: by its path, or
/// relative to its directory held, with no link followed.
/// </summary>
/// <param name="inner">The file system every member passes through to.</param>
internal abstract class OpeningFileSystem(IFileSystem inner) : PassThroughFileSystem(inner)
{
    public override Stream OpenRead(string path)
    {
        Opening(path);
        return base.OpenRead(path);
    }

    public override HeldDirectory Hold(string anchor, string directory, bool make, string? asked = null)
    {
        // Held with nothing made on the way to it, a directory is held to open a file in it, or to remove one.
        if (!make && asked is not null)
        {
            Opening(asked);
        }

        return base.Hold(anchor, directory, make, asked);
    }

    /// <summary>Called right before the file at <paramref name="path"/> is opened.</summary>
    /// <param name="path">The file, as it was asked for.</param>
    protected abstract void Opening(string path);
}

/// <summary>
/// The real file system, which keeps each path below one link that is looked at by its path, opened or listed: what is
/// asked of a path below a link is asked through it, of whatever it leads to.
/// </summary>
/// <param name="inner">The file system every member passes through to.</param>
/// <param name="link">The link, which may be looked at itself.</param>
internal sealed class LooksThrough(IFileSystem inner, string link) : PassThroughFileSystem(inner)
{
    private readonly string _below = Path.GetFullPath(link) + Path.DirectorySeparatorChar;

    /// <summary>Each such path, in order.</summary>
    public List<string> Looked { get; } = [];

    public override bool FileExists(string path) => base.FileExists(Seen(path));

    public override bool DirectoryExists(string path) => base.DirectoryExists(Seen(path));

    public override FileStanding? StandingOf(string path) => base.StandingOf(Seen(path));

    public override PathKind KindOf(string path) => base.KindOf(Seen(path));

    public override PathKind KindOf(string path, bool linkKind) => base.KindOf(Seen(path), linkKind);

    public override string ResolveLinks(string path) => base.ResolveLinks(Seen(path));

    public override string ResolveLinks(string path, Action<string, string> followed) => base.ResolveLinks(Seen(path), followed);

    public override OpenedPath Opened(string spelt, string directory)
    {
        Seen(Path.Combine(directory, spelt));

        return base.Opened(spelt, directory);
    }

    public override bool IsLink(string path) => base.IsLink(Seen(path));

    public override string? SymbolicLinkTarget(string path) => base.SymbolicLinkTarget(Seen(path));

    public override void CreateDirectoryLink(string path, string target) => base.CreateDirectoryLink(Seen(path), target);

    public override IEnumerable<string> EnumerateFiles(string path, bool recursive) => base.EnumerateFiles(Seen(path), recursive);

    public override IEnumerable<string> EnumerateFiles(string path, bool recursive, Action<string> hidden) => base.EnumerateFiles(Seen(path), recursive, hidden);

    public override IEnumerable<string> EnumerateDirectories(string path) => base.EnumerateDirectories(Seen(path));

    public override Stream OpenRead(string path) => base.OpenRead(Seen(path));

    private string Seen(string path)
    {
        if (Path.GetFullPath(path).StartsWith(_below, StringComparison.OrdinalIgnoreCase))
        {
            Looked.Add(path);
        }

        return path;
    }
}

/// <summary>
/// The real file system, save that it tells no file's times, as one that keeps none does: each standing its length alone,
/// so no standing is ever confirmed (<see cref="FileStanding.StandsAs"/>).
/// </summary>
/// <param name="inner">The file system every member passes through to.</param>
internal sealed class NoTimes(IFileSystem inner) : PassThroughFileSystem(inner)
{
    public override FileStanding? StandingOf(string path) => base.StandingOf(path) is { } standing ? standing with { Written = null, Created = null } : null;
}

/// <summary>
/// The real file system, save that every file's times are <paramref name="at"/>: each writing as within one tick of the
/// file system's clock, a file made under a name another left taking that one's creation time, as Windows gives it - so
/// two writings of one length stand alike (<see cref="FileStanding.StandsAs"/>), and only what they hold tells them apart.
/// </summary>
/// <param name="inner">The file system every member passes through to.</param>
/// <param name="at">The time every file was written and made at.</param>
internal sealed class OneTick(IFileSystem inner, DateTime at) : PassThroughFileSystem(inner)
{
    public override FileStanding? StandingOf(string path) => base.StandingOf(path) is { } standing ? standing with { Written = at, Created = at } : null;
}

/// <summary>The real file system, save that one file cannot be read, however it is opened, as while another program holds it without sharing.</summary>
/// <param name="inner">The file system every member passes through to.</param>
/// <param name="held">The file that cannot be read.</param>
internal sealed class UnreadableFileSystem(IFileSystem inner, string held) : OpeningFileSystem(inner)
{
    protected override void Opening(string path)
    {
        if (string.Equals(Path.GetFullPath(path), Path.GetFullPath(held), StringComparison.OrdinalIgnoreCase))
        {
            throw new IOException($"The process cannot access the file '{path}' because it is being used by another process.");
        }
    }
}

/// <summary>
/// The real file system, save that <paramref name="path"/> is there and cannot be read, as a file another process holds
/// cannot - or, where <paramref name="denied"/>, as one this user may not read cannot, which is raised as no kind of
/// the other.
/// </summary>
/// <param name="inner">The file system every member passes through to.</param>
/// <param name="path">The file that cannot be read.</param>
/// <param name="denied">Whether it is this user's not to read, rather than another process's to hold.</param>
internal sealed class Held(IFileSystem inner, string path, bool denied = false) : OpeningFileSystem(inner)
{
    /// <summary>Why it cannot be read, as whatever reads it says.</summary>
    public const string Why = "it is held by another process";

    public override IAppendFile OpenForAppend(string open)
    {
        Opening(open);
        return base.OpenForAppend(open);
    }

    protected override void Opening(string open)
    {
        if (Path.GetFullPath(open) == Path.GetFullPath(path))
        {
            throw denied ? new UnauthorizedAccessException(Why) : new IOException(Why);
        }
    }
}

/// <summary>
/// The real file system, save that <paramref name="path"/> is removed the moment it is opened to be read - as a file
/// another process deletes between a reader's look and its read - so the read finds it gone.
/// </summary>
/// <param name="inner">The file system every member passes through to.</param>
/// <param name="path">The file removed as it is opened.</param>
internal sealed class GoneAtOpen(IFileSystem inner, string path) : OpeningFileSystem(inner)
{
    protected override void Opening(string read)
    {
        if (Path.GetFullPath(read) == Path.GetFullPath(path))
        {
            File.Delete(path);
        }
    }
}

/// <summary>
/// The real file system, whose atomic writes and appends fail while <see cref="Full"/> says so, as a full disk's do.
/// </summary>
/// <param name="inner">The file system every member passes through to.</param>
internal sealed class FullDiskFileSystem(IFileSystem inner) : PassThroughFileSystem(inner)
{
    /// <summary>What a full disk says to a write.</summary>
    public const string Why = "There is not enough space on the disk.";

    /// <summary>Whether a write fails.</summary>
    public bool Full { get; set; }

    /// <summary>The one file whose atomic writes fail, as a disk whose last room went to the others; every write, where null.</summary>
    public string? Only { get; init; }

    public override void WriteAtomic(string path, Action<Stream> write, CancellationToken cancellationToken)
    {
        if (Full && (Only is null || path == Only))
        {
            throw new IOException(Why);
        }

        base.WriteAtomic(path, write, cancellationToken);
    }

    public override void WriteAtomicIntoExisting(string path, Action<Stream> write, CancellationToken cancellationToken)
    {
        if (Full)
        {
            throw new IOException(Why);
        }

        base.WriteAtomicIntoExisting(path, write, cancellationToken);
    }

    public override Task WriteAllBytesAtomicAsync(string path, byte[] contents, CancellationToken cancellationToken = default)
        => Full ? Task.FromException(new IOException(Why)) : base.WriteAllBytesAtomicAsync(path, contents, cancellationToken);

    public override IAppendFile OpenForAppend(string path) => new Appending(base.OpenForAppend(path), this);

    /// <summary>The real file, whose appends fail while the disk is full.</summary>
    private sealed class Appending(IAppendFile file, FullDiskFileSystem disk) : IAppendFile
    {
        public long Length => file.Length;

        public void ReadExactlyAt(long position, Span<byte> buffer) => file.ReadExactlyAt(position, buffer);

        public void TruncateTo(long length) => file.TruncateTo(length);

        public void AppendFlushed(ReadOnlySpan<byte> bytes)
        {
            if (disk.Full)
            {
                throw new IOException(Why);
            }

            file.AppendFlushed(bytes);
        }

        public void Dispose() => file.Dispose();
    }
}

/// <summary>
/// The real file system, save that the walk of links along any path at <paramref name="place"/> or below it fails as
/// <paramref name="raised"/> makes it fail for that path.
/// </summary>
/// <param name="inner">The file system every member passes through to.</param>
/// <param name="place">Where no walk goes on.</param>
/// <param name="raised">What the walk of a path there raises.</param>
internal sealed class WalkRaises(IFileSystem inner, string place, Func<string, Exception> raised) : PassThroughFileSystem(inner)
{
    private readonly string _place = Path.TrimEndingDirectorySeparator(Path.GetFullPath(place));

    /// <summary>Each path whose walk failed, in order.</summary>
    public List<string> Failed { get; } = [];

    public override string ResolveLinks(string path)
    {
        var whole = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

        if (whole != _place && !whole.StartsWith(_place + Path.DirectorySeparatorChar, StringComparison.Ordinal))
        {
            return base.ResolveLinks(path);
        }

        Failed.Add(whole);
        throw raised(whole);
    }
}

/// <summary>
/// The real file system, save that the walk of links cannot see past one place: where a path at it or below it leads is
/// untold (<see cref="UntoldPathException"/>), as of a directory this process may not look in - asked by either
/// <c>ResolveLinks</c> or by <c>Opened</c>.
/// </summary>
/// <param name="inner">The file system every member passes through to.</param>
/// <param name="place">The place the walk cannot see past.</param>
internal sealed class UntoldPast(IFileSystem inner, string place) : PassThroughFileSystem(inner)
{
    /// <summary>What the walk says the place is, as a clause after "which".</summary>
    public const string Why = "is a directory this process may not look in";

    /// <summary>The place, whole, as the walk names it.</summary>
    public string Place { get; } = Path.TrimEndingDirectorySeparator(Path.GetFullPath(place));

    /// <summary>Each refusal raised, in order.</summary>
    public List<UntoldPathException> Raised { get; } = [];

    /// <summary>What the walk raises for <paramref name="path"/>, as it is asked, whole.</summary>
    /// <param name="path">The path asked.</param>
    public string Message(string path) => $"Where '{path}' leads cannot be told past '{Place}', which {Why}.";

    public override string ResolveLinks(string path) => Past(path) ?? base.ResolveLinks(path);

    public override string ResolveLinks(string path, Action<string, string> followed) => Past(path) ?? base.ResolveLinks(path, followed);

    public override OpenedPath Opened(string spelt, string directory)
    {
        _ = Past(Path.GetFullPath(spelt, directory));

        return base.Opened(spelt, directory);
    }

    /// <summary>Raises where <paramref name="path"/> is at the place or below it; null where it is not.</summary>
    private string? Past(string path)
    {
        if (!PathContainment.IsInsideOrSame(Place, Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var untold = new UntoldPathException(path, Place, Why);
        Raised.Add(untold);
        throw untold;
    }
}

/// <summary>
/// The real file system, save that what is at <paramref name="path"/> cannot be looked at: neither said there - a file or a
/// directory - nor told apart, the look raising that this user may not, and so neither listed, read nor asked when it was
/// last written, each raising the same.
/// </summary>
/// <param name="inner">The file system every member passes through to.</param>
/// <param name="path">The path that cannot be looked at.</param>
/// <param name="now">Whether it cannot be by now, asked at each look; <see langword="null"/> for a place that never can.</param>
internal sealed class UnlookedAt(IFileSystem inner, string path, Func<bool>? now = null) : PassThroughFileSystem(inner)
{
    /// <summary>Why it could not be looked at.</summary>
    public const string Why = "access to the path is denied";

    public override bool FileExists(string asked) => !At(asked) && base.FileExists(asked);

    public override bool DirectoryExists(string asked) => !At(asked) && base.DirectoryExists(asked);

    public override PathKind KindOf(string asked) => At(asked) ? throw new UnauthorizedAccessException(Why + ".") : base.KindOf(asked);

    public override FileStanding? StandingOf(string asked) => At(asked) ? throw new UnauthorizedAccessException(Why + ".") : base.StandingOf(asked);

    public override DateTime LastWriteTimeUtc(string asked) => At(asked) ? throw new UnauthorizedAccessException(Why + ".") : base.LastWriteTimeUtc(asked);

    public override DateTime DirectoryLastWriteTimeUtc(string asked) => At(asked) ? throw new UnauthorizedAccessException(Why + ".") : base.DirectoryLastWriteTimeUtc(asked);

    public override IEnumerable<string> EnumerateFiles(string asked, bool recursive) => At(asked) ? throw new UnauthorizedAccessException(Why + ".") : base.EnumerateFiles(asked, recursive);

    public override IEnumerable<string> EnumerateDirectories(string asked) => At(asked) ? throw new UnauthorizedAccessException(Why + ".") : base.EnumerateDirectories(asked);

    // The directory asked of raises; one below it alone is told as unread, which the files listed below another never meet here.
    public override IEnumerable<string> EnumerateReachableFiles(string asked, Action<string, Exception> unread)
        => At(asked) ? throw new UnauthorizedAccessException(Why + ".") : base.EnumerateReachableFiles(asked, unread);

    public override Stream OpenRead(string asked) => At(asked) ? throw new UnauthorizedAccessException(Why + ".") : base.OpenRead(asked);

    public override HeldDirectory Hold(string anchor, string directory, bool make, string? asked = null)
        => asked is not null && At(asked) ? throw new UnauthorizedAccessException(Why + ".") : base.Hold(anchor, directory, make, asked);

    private bool At(string asked)
        => string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(asked)), Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)), StringComparison.Ordinal)
            && (now is null || now());
}

/// <summary>The real file system, save that the look at <paramref name="path"/> raises <paramref name="raised"/>.</summary>
/// <param name="inner">The file system every member passes through to.</param>
/// <param name="path">The path, as it is asked.</param>
/// <param name="raised">What the look raises.</param>
internal sealed class LookRaising(IFileSystem inner, string path, Exception raised) : PassThroughFileSystem(inner)
{
    public override PathKind KindOf(string asked) => string.Equals(asked, path, StringComparison.Ordinal) ? throw raised : base.KindOf(asked);
}

/// <summary>
/// The real file system, save that the file at <paramref name="file"/> is removed as it is opened to be read: the file a look
/// found is gone by the read, as one another program removed between them is; and, where <paramref name="held"/> is given, it
/// is raised there instead, the file left, as one the disk would not give is.
/// </summary>
/// <param name="inner">The file system every member passes through to.</param>
/// <param name="file">The file's path, whole.</param>
/// <param name="held">What the read raises in place of the file's removal; <see langword="null"/> to remove it.</param>
internal sealed class GoneByTheRead(IFileSystem inner, string file, Exception? held = null) : PassThroughFileSystem(inner)
{
    public override Stream OpenRead(string path)
    {
        if (string.Equals(path, file, StringComparison.Ordinal))
        {
            if (held is not null)
            {
                throw held;
            }

            File.Delete(path);
        }

        return base.OpenRead(path);
    }
}

/// <summary>
/// The real file system, save that <paramref name="link"/> is a link - neither a file nor a directory said there - whose way
/// cannot be told past <paramref name="place"/>: for a row that a reader of where a link leads answers such a place as its
/// owner says it, never as none there.
/// </summary>
/// <param name="inner">The file system every member passes through to.</param>
/// <param name="link">The link's path, whole.</param>
/// <param name="place">What a walk of it raises.</param>
internal sealed class LinkUntoldAt(IFileSystem inner, string link, UntoldPathException place) : PassThroughFileSystem(inner)
{
    public override bool FileExists(string path) => !At(path) && base.FileExists(path);

    public override bool DirectoryExists(string path) => !At(path) && base.DirectoryExists(path);

    public override PathKind KindOf(string path) => At(path) ? PathKind.Link : base.KindOf(path);

    public override string ResolveLinks(string path) => At(path) ? throw place : base.ResolveLinks(path);

    private bool At(string path) => string.Equals(path, link, StringComparison.Ordinal);
}

/// <summary>
/// The real file system, save that a path <paramref name="isTheLink"/> says is a link - neither a file nor a directory said
/// there - leading to a place beside it (<see cref="EndSuffix"/>) that cannot be looked at, the look there raising that this
/// user may not: for a row that a link is told by where it leads, never taken for one that leads to nothing.
/// </summary>
/// <param name="inner">The file system every member passes through to.</param>
/// <param name="isTheLink">Whether a path asked is the link.</param>
internal sealed class LinkToUnlooked(IFileSystem inner, Func<string, bool> isTheLink) : PassThroughFileSystem(inner)
{
    /// <summary>Why where the link leads could not be looked at.</summary>
    public const string Why = "access to the path is denied";

    /// <summary>What the link's own path is followed by to make where it leads.</summary>
    public const string EndSuffix = ".end";

    /// <summary>The real file system, save that <paramref name="link"/> is such a link.</summary>
    /// <param name="inner">The file system every member passes through to.</param>
    /// <param name="link">The link's path.</param>
    public LinkToUnlooked(IFileSystem inner, string link)
        : this(inner, asked => string.Equals(Whole(asked), Whole(link), StringComparison.Ordinal))
    {
    }

    public override bool FileExists(string path) => !isTheLink(path) && base.FileExists(path);

    public override bool DirectoryExists(string path) => !isTheLink(path) && base.DirectoryExists(path);

    public override PathKind KindOf(string path)
        => isTheLink(path) ? PathKind.Link
            : path.EndsWith(EndSuffix, StringComparison.Ordinal) && isTheLink(path[..^EndSuffix.Length]) ? throw new UnauthorizedAccessException(Why + ".")
            : base.KindOf(path);

    public override string ResolveLinks(string path) => isTheLink(path) ? path + EndSuffix : base.ResolveLinks(path);

    private static string Whole(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
}

/// <summary>
/// The real file system, save that what stands at <paramref name="link"/> is a link that leads to nothing: no file nor
/// directory there to a look that follows it, a link to one at the name - whatever really stands there, which a removal of
/// it removes.
/// </summary>
/// <param name="inner">The file system every member passes through to.</param>
/// <param name="link">The link's path.</param>
internal sealed class LinkToNothingAt(IFileSystem inner, string link) : PassThroughFileSystem(inner)
{
    /// <summary>What the link's own path is followed by to make where it leads, where nothing is.</summary>
    public const string EndSuffix = ".nowhere";

    public override bool FileExists(string path) => !IsTheLink(path) && base.FileExists(path);

    public override bool DirectoryExists(string path) => !IsTheLink(path) && base.DirectoryExists(path);

    public override PathKind KindOf(string path) => IsTheLink(path) ? PathKind.Link : base.KindOf(path);

    public override string ResolveLinks(string path) => IsTheLink(path) ? path + EndSuffix : base.ResolveLinks(path);

    private bool IsTheLink(string path)
        => string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)), Path.TrimEndingDirectorySeparator(Path.GetFullPath(link)), StringComparison.Ordinal);
}

/// <summary>
/// The real file system, save that once <paramref name="armed"/> says so, what stands at <paramref name="link"/> is told a link
/// to a place of its own: a link put there after the work that looks at it began, whatever really stands there.
/// </summary>
/// <param name="inner">The file system every member passes through to.</param>
/// <param name="link">The link's path.</param>
/// <param name="armed">Whether the link stands yet.</param>
internal sealed class LinkOnceArmed(IFileSystem inner, string link, Func<bool> armed) : PassThroughFileSystem(inner)
{
    /// <summary>What the link's own path is followed by to make where it leads.</summary>
    public const string EndSuffix = ".elsewhere";

    public override PathKind KindOf(string path) => IsTheLink(path) ? PathKind.Link : base.KindOf(path);

    public override string ResolveLinks(string path) => IsTheLink(path) ? path + EndSuffix : base.ResolveLinks(path);

    private bool IsTheLink(string path)
        => armed() && string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)), Path.TrimEndingDirectorySeparator(Path.GetFullPath(link)), StringComparison.Ordinal);
}

/// <summary>
/// The real file system, save that what stands at <paramref name="link"/> is told a link to a place of its own at one look
/// alone, the <see cref="At"/>-th: a link put there right before that look and gone right after it. It counts the looks before
/// <paramref name="watched"/> was opened, so a first pass over the same work finds which look the second is told a link at,
/// whatever looked there before.
/// </summary>
/// <param name="inner">The file system every member passes through to.</param>
/// <param name="link">The link's path.</param>
/// <param name="watched">The file whose openings are told apart from the looks.</param>
internal sealed class LinkForOneLook(IFileSystem inner, string link, string watched) : PassThroughFileSystem(inner)
{
    private int _looked;

    /// <summary>The look that finds a link; none in a pass that only counts.</summary>
    public int? At { get; init; }

    /// <summary>The looks made by the time <c>watched</c> was first opened; null where it never was.</summary>
    public int? AtFirstOpening { get; private set; }

    /// <summary>The looks made by the time <c>watched</c> was last opened; null where it never was.</summary>
    public int? AtLastOpening { get; private set; }

    public override Stream OpenRead(string path)
    {
        if (Is(path, watched))
        {
            AtFirstOpening ??= _looked;
            AtLastOpening = _looked;
        }

        return base.OpenRead(path);
    }

    public override PathKind KindOf(string path) => Is(path, link) && ++_looked == At ? PathKind.Link : base.KindOf(path);

    public override string ResolveLinks(string path) => Is(path, link) && _looked == At ? path + LinkOnceArmed.EndSuffix : base.ResolveLinks(path);

    private static bool Is(string path, string named)
        => string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)), Path.TrimEndingDirectorySeparator(Path.GetFullPath(named)), StringComparison.Ordinal);
}

/// <summary>
/// The real file system, save that what stands at <paramref name="link"/> is told a link to a place of its own once it has
/// been looked at <paramref name="looks"/> times: a link put there after that many looks, whatever really stands there.
/// </summary>
/// <param name="inner">The file system every member passes through to.</param>
/// <param name="link">The link's path.</param>
/// <param name="looks">How many looks find what really stands there.</param>
internal sealed class LinkAfterLooks(IFileSystem inner, string link, int looks) : PassThroughFileSystem(inner)
{
    private int _looked;

    /// <summary>How many times what stands at the link's path was asked.</summary>
    public int Looked => _looked;

    public override PathKind KindOf(string path) => IsTheLink(path) && Interlocked.Increment(ref _looked) > looks ? PathKind.Link : base.KindOf(path);

    public override string ResolveLinks(string path) => IsTheLink(path) && _looked > looks ? path + LinkOnceArmed.EndSuffix : base.ResolveLinks(path);

    private bool IsTheLink(string path)
        => string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)), Path.TrimEndingDirectorySeparator(Path.GetFullPath(link)), StringComparison.Ordinal);
}

/// <summary>
/// The real file system, save that what is at <paramref name="link"/> is a link whose way passes <paramref name="place"/>, a
/// directory this process may not look in: the system says nothing is there, what is there is told a link, and where it
/// leads, as whatever is opened, measured or listed through it, cannot be told past the place.
/// </summary>
/// <param name="inner">The file system every member passes through to.</param>
/// <param name="link">The link's path.</param>
/// <param name="place">The place the walk of the link cannot see past.</param>
internal sealed class LinkToUntold(IFileSystem inner, string link, string place) : PassThroughFileSystem(inner)
{
    /// <summary>What the walk raises for <paramref name="path"/>, as it is asked.</summary>
    /// <param name="path">The path asked.</param>
    public UntoldPathException Raised(string path) => new(path, place, UntoldPast.Why);

    public override bool FileExists(string path) => !IsTheLink(path) && base.FileExists(path);

    public override bool DirectoryExists(string path) => !IsTheLink(path) && base.DirectoryExists(path);

    public override PathKind KindOf(string path) => IsTheLink(path) ? PathKind.Link : base.KindOf(path);

    public override string ResolveLinks(string path) => IsTheLink(path) ? throw Raised(path) : base.ResolveLinks(path);

    public override string ResolveLinks(string path, Action<string, string> followed) => IsTheLink(path) ? throw Raised(path) : base.ResolveLinks(path, followed);

    public override DiskSpace SpaceAt(string path) => IsTheLink(path) ? throw Raised(path) : base.SpaceAt(path);

    private bool IsTheLink(string path)
        => string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)), Path.TrimEndingDirectorySeparator(Path.GetFullPath(link)), StringComparison.Ordinal);
}

/// <summary>
/// The real file system, save that one of its members, asked of one path - or of any path at it or below it, where
/// <paramref name="below"/> - raises that where the path leads cannot be told past the directory above it
/// (<see cref="UntoldPathException"/>), as a walk of links raises from whatever member walks it, every member of the
/// file system a held isolation keeps among them: for a row that a catch along the way lets the place through.
/// </summary>
/// <param name="inner">The file system every member passes through to.</param>
/// <param name="member">The member that raises, as <c>nameof</c> spells it.</param>
/// <param name="raisedFor">The path it raises for.</param>
/// <param name="below">Whether it raises for a path below <paramref name="raisedFor"/> too.</param>
internal sealed class UntoldOn(IFileSystem inner, string member, string raisedFor, bool below = false) : PassThroughFileSystem(inner)
{
    private readonly string _at = Path.TrimEndingDirectorySeparator(Path.GetFullPath(raisedFor));

    /// <summary>The place named as the one the walk could not see past: the directory above the path.</summary>
    public string Place => Path.GetDirectoryName(_at) ?? _at;

    /// <summary>Each refusal raised, in order.</summary>
    public List<UntoldPathException> Raised { get; } = [];

    /// <summary>
    /// How many times the member, asked of the path, answers as the real file system does before it raises: for a row
    /// whose place is met by a later look than the first, as one taken after work it stops part way.
    /// </summary>
    public int Passed { get; init; }

    private int _asked;

    public override bool FileExists(string path)
    {
        Raise(nameof(FileExists), path);
        return base.FileExists(path);
    }

    public override bool DirectoryExists(string path)
    {
        Raise(nameof(DirectoryExists), path);
        return base.DirectoryExists(path);
    }

    public override FileStanding? StandingOf(string path)
    {
        Raise(nameof(StandingOf), path);
        return base.StandingOf(path);
    }

    public override PathKind KindOf(string path)
    {
        Raise(nameof(KindOf), path);
        return base.KindOf(path);
    }

    public override PathKind KindOf(string path, bool linkKind)
    {
        Raise(nameof(KindOf), path);
        return base.KindOf(path, linkKind);
    }

    public override string ResolveLinks(string path)
    {
        Raise(nameof(ResolveLinks), path);
        return base.ResolveLinks(path);
    }

    public override string ResolveLinks(string path, Action<string, string> followed)
    {
        Raise(nameof(ResolveLinks), path);
        return base.ResolveLinks(path, followed);
    }

    public override OpenedPath Opened(string spelt, string directory)
    {
        Raise(nameof(Opened), Path.GetFullPath(spelt, directory));
        return base.Opened(spelt, directory);
    }

    public override void CreateDirectory(string path)
    {
        Raise(nameof(CreateDirectory), path);
        base.CreateDirectory(path);
    }

    public override void DeleteFile(string path)
    {
        Raise(nameof(DeleteFile), path);
        base.DeleteFile(path);
    }

    public override void DeleteDirectory(string path)
    {
        Raise(nameof(DeleteDirectory), path);
        base.DeleteDirectory(path);
    }

    public override void EmptyDirectory(string path, IReadOnlyCollection<string> keeping, CancellationToken cancellationToken = default)
    {
        Raise(nameof(EmptyDirectory), path);
        base.EmptyDirectory(path, keeping, cancellationToken);
    }

    public override bool IsLink(string path)
    {
        Raise(nameof(IsLink), path);
        return base.IsLink(path);
    }

    public override bool IsHidden(string path)
    {
        Raise(nameof(IsHidden), path);
        return base.IsHidden(path);
    }

    public override long DirectorySize(string path)
    {
        Raise(nameof(DirectorySize), path);
        return base.DirectorySize(path);
    }

    public override DiskSpace SpaceAt(string path)
    {
        Raise(nameof(SpaceAt), path);
        return base.SpaceAt(path);
    }

    public override IEnumerable<string> EnumerateFiles(string path, bool recursive)
    {
        Raise(nameof(EnumerateFiles), path);
        return base.EnumerateFiles(path, recursive);
    }

    public override IEnumerable<WrittenFile> EnumerateWrittenFiles(string path)
    {
        Raise(nameof(EnumerateWrittenFiles), path);
        return base.EnumerateWrittenFiles(path);
    }

    public override (IReadOnlyList<WrittenFile> Files, IReadOnlyList<string> Directories) ListWritten(string path)
    {
        Raise(nameof(ListWritten), path);
        return base.ListWritten(path);
    }

    public override IEnumerable<string> EnumerateDirectories(string path)
    {
        Raise(nameof(EnumerateDirectories), path);
        return base.EnumerateDirectories(path);
    }

    public override Stream OpenRead(string path)
    {
        Raise(nameof(OpenRead), path);
        return base.OpenRead(path);
    }

    public override string FinalPathAt(string directory)
    {
        Raise(nameof(FinalPathAt), directory);
        return base.FinalPathAt(directory);
    }

    public override HeldDirectory Hold(string anchor, string directory, bool make, string? asked = null)
    {
        // A hold taken to read or remove, never one that makes its way: asked for the path it is taken toward where it names
        // one, as the walk names that path.
        if (!make)
        {
            Raise(nameof(Hold), asked ?? directory);
        }

        return base.Hold(anchor, directory, make, asked);
    }

    public override IAppendFile OpenForAppend(string path)
    {
        Raise(nameof(OpenForAppend), path);
        return base.OpenForAppend(path);
    }

    public override Stream OpenToWrite(string path)
    {
        Raise(nameof(OpenToWrite), path);
        return base.OpenToWrite(path);
    }

    public override DateTime LastWriteTimeUtc(string path)
    {
        Raise(nameof(LastWriteTimeUtc), path);
        return base.LastWriteTimeUtc(path);
    }

    public override Task WriteAllBytesAtomicAsync(string path, byte[] contents, CancellationToken cancellationToken = default)
    {
        Raise(nameof(WriteAllBytesAtomicAsync), path);
        return base.WriteAllBytesAtomicAsync(path, contents, cancellationToken);
    }

    public override void WriteAtomic(string path, Action<Stream> write, CancellationToken cancellationToken)
    {
        Raise(nameof(WriteAtomic), path);
        base.WriteAtomic(path, write, cancellationToken);
    }

    /// <summary>Raises where <paramref name="called"/>, asked of <paramref name="asked"/>, is the one that raises.</summary>
    private void Raise(string called, string asked)
    {
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(asked));
        if (string.Equals(called, member, StringComparison.Ordinal)
            && (string.Equals(full, _at, StringComparison.OrdinalIgnoreCase) || (below && PathContainment.IsInsideOrSame(_at, full, StringComparison.OrdinalIgnoreCase)))
            && _asked++ >= Passed)
        {
            var untold = new UntoldPathException(asked, Place, UntoldPast.Why);
            Raised.Add(untold);
            throw untold;
        }
    }
}

/// <summary>The real file system, which does <paramref name="renaming"/> as the first entry is renamed through a directory it holds.</summary>
/// <param name="inner">The file system every member passes through to.</param>
/// <param name="renaming">What happens just before that rename; what it raises, the rename raises, nothing renamed.</param>
internal sealed class AsItIsRenamed(IFileSystem inner, Action renaming) : PassThroughFileSystem(inner)
{
    private Action? _renaming = renaming;

    public override HeldDirectory Hold(string anchor, string directory, bool make, string? asked = null)
        => HeldDirectory.Hold(new Native(this), anchor, directory, make, asked);

    private sealed class Native(AsItIsRenamed disk) : PassThroughNative
    {
        public override void Rename(SafeFileHandle fromParent, string fromName, SafeFileHandle toParent, string toName, bool replace, string from, string to)
        {
            Interlocked.Exchange(ref disk._renaming, null)?.Invoke();
            base.Rename(fromParent, fromName, toParent, toName, replace, from, to);
        }
    }
}

/// <summary>
/// The real file system, save that a whole write of a file by one name, wherever it lies, raises that where the path leads
/// cannot be told past the directory above it (<see cref="UntoldPathException"/>): for a row whose record a place keeps from
/// being written in a directory named only as it is made.
/// </summary>
/// <param name="inner">The file system every member passes through to.</param>
/// <param name="name">The file's name.</param>
internal sealed class UntoldAtWrite(IFileSystem inner, string name) : PassThroughFileSystem(inner)
{
    /// <summary>What the last whole write of a file by that name raised; null until one did.</summary>
    public UntoldPathException? Raised { get; private set; }

    public override void WriteAtomic(string path, Action<Stream> write, CancellationToken cancellationToken)
    {
        if (string.Equals(Path.GetFileName(path), name, StringComparison.Ordinal))
        {
            var untold = new UntoldPathException(path, Path.GetDirectoryName(Path.GetFullPath(path))!, UntoldPast.Why);
            Raised = untold;
            throw untold;
        }

        base.WriteAtomic(path, write, cancellationToken);
    }
}

/// <summary>
/// The real file system, save that <paramref name="met"/> is told each directory of one name just before it is made - and
/// what it raises is raised in the make's place: for a row whose run is deleted, or whose disk fills, just as a paid call's
/// work folder is made.
/// </summary>
/// <param name="inner">The file system every member passes through to.</param>
/// <param name="name">The directory's name.</param>
/// <param name="met">Told the directory, as it is spelt, before it is made.</param>
internal sealed class AtTheMakeOf(IFileSystem inner, string name, Action<string> met) : PassThroughFileSystem(inner)
{
    public override void CreateDirectory(string path)
    {
        if (string.Equals(Path.GetFileName(Path.TrimEndingDirectorySeparator(path)), name, StringComparison.Ordinal))
        {
            met(path);
        }

        base.CreateDirectory(path);
    }
}

/// <summary>
/// The real file system, save that once the first whole write of a file named <paramref name="name"/> is done,
/// <paramref name="after"/> runs, once: for a row in which another process acts between that write and what the writer
/// does next.
/// </summary>
/// <param name="inner">The file system every member passes through to.</param>
/// <param name="name">The written file's name.</param>
/// <param name="after">What runs once that write is done.</param>
internal sealed class AfterTheWriteOf(IFileSystem inner, string name, Action after) : PassThroughFileSystem(inner)
{
    private int _done;

    public override void WriteAtomic(string path, Action<Stream> write, CancellationToken cancellationToken)
    {
        base.WriteAtomic(path, write, cancellationToken);
        After(path);
    }

    public override void WriteAtomicIntoExisting(string path, Action<Stream> write, CancellationToken cancellationToken)
    {
        base.WriteAtomicIntoExisting(path, write, cancellationToken);
        After(path);
    }

    private void After(string path)
    {
        if (string.Equals(Path.GetFileName(path), name, StringComparison.Ordinal) && Interlocked.Exchange(ref _done, 1) == 0)
        {
            after();
        }
    }
}

/// <summary>
/// The real file system, save that the first walk of the files of a directory directly in <see cref="Above"/> first
/// removes <see cref="Removed"/>: for a row whose run is deleted between a look at a directory and the walk of it.
/// </summary>
/// <param name="inner">The file system every member passes through to.</param>
internal sealed class RemovedAtTheWalk(IFileSystem inner) : PassThroughFileSystem(inner)
{
    private int _walked;

    /// <summary>The directory the walked one lies in; nothing is removed until it is set.</summary>
    public string? Above { get; set; }

    /// <summary>What is removed, recursively, before the walk.</summary>
    public string? Removed { get; set; }

    public override IEnumerable<string> EnumerateFiles(string path, bool recursive)
    {
        if (Above is { } above
            && Removed is { } removed
            && string.Equals(Path.GetDirectoryName(Path.GetFullPath(path)), Path.GetFullPath(above), StringComparison.OrdinalIgnoreCase)
            && Interlocked.Exchange(ref _walked, 1) == 0)
        {
            Directory.Delete(removed, recursive: true);
        }

        return base.EnumerateFiles(path, recursive);
    }
}

/// <summary>
/// The real file system, save that once the first walk of the files of a directory directly in <see cref="Above"/> is
/// done, <see cref="Removed"/> is removed: for a row whose run is deleted between a look that walked a directory and what
/// is said of it next.
/// </summary>
/// <param name="inner">The file system every member passes through to.</param>
internal sealed class RemovedAfterTheWalk(IFileSystem inner) : PassThroughFileSystem(inner)
{
    private int _walked;

    /// <summary>The directory the walked one lies in; nothing is removed until it is set.</summary>
    public string? Above { get; set; }

    /// <summary>What is removed, recursively, after the walk.</summary>
    public string? Removed { get; set; }

    public override IEnumerable<string> EnumerateFiles(string path, bool recursive)
    {
        var walked = base.EnumerateFiles(path, recursive).ToList();

        if (Above is { } above
            && Removed is { } removed
            && string.Equals(Path.GetDirectoryName(Path.GetFullPath(path)), Path.GetFullPath(above), StringComparison.OrdinalIgnoreCase)
            && Interlocked.Exchange(ref _walked, 1) == 0)
        {
            Directory.Delete(removed, recursive: true);
        }

        return walked;
    }
}

/// <summary>A disk that will not weigh one directory: something holds it, or it is not this user's to read.</summary>
internal sealed class CannotWeigh(IFileSystem inner, string directory, bool denied) : PassThroughFileSystem(inner)
{
    public override long DirectorySize(string path)
        => !string.Equals(Path.GetFullPath(path), Path.GetFullPath(directory), StringComparison.OrdinalIgnoreCase) ? base.DirectorySize(path)
            : denied ? throw new UnauthorizedAccessException("the disk would not say.")
            : throw new IOException("the disk would not say.");
}

/// <summary>
/// The real file system, except that another program holds <paramref name="held"/> open while <see cref="Holds"/>, as Windows
/// says of a file it will not delete; each directory asked about is counted.
/// </summary>
/// <param name="inner">The file system every member passes through to.</param>
/// <param name="held">The file the other program holds.</param>
internal sealed class OpenElsewhere(IFileSystem inner, string held) : PassThroughFileSystem(inner)
{
    /// <summary>Whether it is held still.</summary>
    public bool Holds { get; set; } = true;

    /// <summary>How often it was asked what another program holds.</summary>
    public int Asked { get; private set; }

    public override IReadOnlyList<HeldEntry> FindHeld(string path, CancellationToken cancellationToken = default)
    {
        Asked++;
        return Holds ? [new HeldEntry(held, "The process cannot access the file because it is being used by another process.")] : [];
    }
}

/// <summary>A disk that will not say what one directory holds: something holds it, or it is not this user's to read.</summary>
internal sealed class CannotList(IFileSystem inner, string directory, bool denied) : PassThroughFileSystem(inner)
{
    private int _asked;

    /// <summary>How many times it will not say, each time it is asked until then; every time, unless a test says.</summary>
    public int Times { get; init; } = int.MaxValue;

    public override IEnumerable<string> EnumerateDirectories(string path)
        => !string.Equals(Path.GetFullPath(path), Path.GetFullPath(directory), StringComparison.OrdinalIgnoreCase) || _asked++ >= Times ? base.EnumerateDirectories(path)
            : denied ? throw new UnauthorizedAccessException("the disk would not say.")
            : throw new IOException("the disk would not say.");
}

/// <summary>The file system, but that the directory the test names cannot be looked in by a walk that holds it.</summary>
internal sealed class WalkCannotLookIn(IFileSystem inner, string unread) : PassThroughFileSystem(inner)
{
    private readonly Native _native = new(unread);

    /// <summary>Whether it cannot be looked in by now: from the start, unless a test says since when.</summary>
    public bool Armed
    {
        get => _native.Armed;
        set => _native.Armed = value;
    }

    public override HeldDirectory Hold(string anchor, string directory, bool make, string? asked = null)
        => HeldDirectory.Hold(_native, anchor, directory, make, asked);

    private sealed class Native(string unread) : PassThroughNative
    {
        public bool Armed { get; set; } = true;

        public override IReadOnlyList<HeldName> Entries(Microsoft.Win32.SafeHandles.SafeFileHandle directory, string path)
            => Armed && string.Equals(Path.GetFullPath(path), Path.GetFullPath(unread), StringComparison.Ordinal)
                ? throw new UnauthorizedAccessException("the disk would not let it be looked in.")
                : base.Entries(directory, path);
    }
}

/// <summary>The real file system, save that one file is never written anew, as on a disk whose last room went to the others.</summary>
/// <param name="inner">The file system every member passes through to.</param>
/// <param name="record">The file.</param>
internal sealed class UnwritableRecord(IFileSystem inner, string record) : PassThroughFileSystem(inner)
{
    /// <summary>Whether it was asked to be written.</summary>
    public bool Asked { get; private set; }

    public override void WriteAtomic(string path, Action<Stream> write, CancellationToken cancellationToken)
    {
        if (string.Equals(Path.GetFullPath(path), Path.GetFullPath(record), StringComparison.Ordinal))
        {
            Asked = true;
            throw new IOException(FullDiskFileSystem.Why);
        }

        base.WriteAtomic(path, write, cancellationToken);
    }
}

/// <summary>A disk that says what one directory holds once, and never again.</summary>
internal sealed class ListsOnce(IFileSystem inner, string directory) : PassThroughFileSystem(inner)
{
    private int _asked;

    public override IEnumerable<string> EnumerateDirectories(string path)
        => string.Equals(Path.GetFullPath(path), Path.GetFullPath(directory), StringComparison.OrdinalIgnoreCase) && _asked++ > 0
            ? throw new IOException("the disk would not say.")
            : base.EnumerateDirectories(path);
}

/// <summary>A disk on which the command is interrupted the second time one directory is weighed.</summary>
internal sealed class InterruptsOnceWeighedAgain(IFileSystem inner, string directory, CancellationTokenSource interruption) : PassThroughFileSystem(inner)
{
    private int _weighed;

    public override long DirectorySize(string path)
    {
        if (string.Equals(Path.GetFullPath(path), Path.GetFullPath(directory), StringComparison.OrdinalIgnoreCase) && ++_weighed == 2)
        {
            interruption.Cancel();
        }

        return base.DirectorySize(path);
    }
}

/// <summary>
/// The real file system, but that the first move into place of one kind - a directory's move
/// (<see cref="IFileSystem.MoveDirectoryAsync"/>), a file's put in place (<see cref="IFileSystem.ReplaceFileAsync"/>), or a
/// whole write's (<see cref="IFileSystem.WriteAtomic"/>, <see cref="IFileSystem.WriteAtomicIntoExisting"/>), as
/// <paramref name="held"/> names it - waits on a holder its caller asks to stop: <paramref name="stop"/> is asked as the wait
/// begins, and the wait ends by the stop it was handed where that is the one asked, as the real wait does; where it is not,
/// it goes on into the real move, as a wait no stop of the caller's ends would once the holder let go.
/// </summary>
/// <param name="inner">The file system every member passes through to.</param>
/// <param name="held">
/// The member whose first call waits: <c>MoveDirectoryAsync</c>, <c>ReplaceFileAsync</c>, <c>WriteAtomic</c> or
/// <c>WriteAtomicIntoExisting</c>.
/// </param>
/// <param name="stop">The caller's stop, asked as the wait begins.</param>
/// <param name="at">Where the call that waits puts what it moves; the first call of <paramref name="held"/> wherever it puts it where none is given.</param>
internal sealed class StoppedWhileHeld(IFileSystem inner, string held, CancellationTokenSource stop, string? at = null) : PassThroughFileSystem(inner)
{
    /// <summary>Where the call that waited was to put what it moves; <see langword="null"/> until one waited.</summary>
    public string? Held { get; private set; }

    /// <summary>Whether the wait was handed the stop its caller asked, so that the stop ended it.</summary>
    public bool Stopped { get; private set; }

    public override async Task MoveDirectoryAsync(string source, string destination, CancellationToken cancellationToken)
    {
        Wait(nameof(MoveDirectoryAsync), destination, cancellationToken);
        await base.MoveDirectoryAsync(source, destination, cancellationToken);
    }

    public override async Task ReplaceFileAsync(string source, string destination, CancellationToken cancellationToken)
    {
        Wait(nameof(ReplaceFileAsync), destination, cancellationToken);
        await base.ReplaceFileAsync(source, destination, cancellationToken);
    }

    public override void WriteAtomic(string path, Action<Stream> write, CancellationToken cancellationToken)
    {
        Wait(nameof(WriteAtomic), path, cancellationToken);
        base.WriteAtomic(path, write, cancellationToken);
    }

    public override void WriteAtomicIntoExisting(string path, Action<Stream> write, CancellationToken cancellationToken)
    {
        Wait(nameof(WriteAtomicIntoExisting), path, cancellationToken);
        base.WriteAtomicIntoExisting(path, write, cancellationToken);
    }

    /// <summary>
    /// The wait of the first call of <paramref name="member"/>, where it is the one held: the stop asked, and raised where
    /// <paramref name="cancellationToken"/> is the one asked - as the real wait raises it, the stop saying the put it left
    /// undone (<see cref="StoppedLeavingException.LeftUndone"/>).
    /// </summary>
    private void Wait(string member, string destination, CancellationToken cancellationToken)
    {
        if (!string.Equals(member, held, StringComparison.Ordinal) || Held is not null || at is not null && !string.Equals(destination, at, StringComparison.Ordinal))
        {
            return;
        }

        Held = destination;
        stop.Cancel();
        Stopped = cancellationToken.IsCancellationRequested;

        if (Stopped)
        {
            throw StoppedLeavingException.LeftUndone(Undone(destination), cancellationToken);
        }
    }

    /// <summary>What the stop of a wait this double stands in for says it left undone at <paramref name="destination"/>.</summary>
    /// <param name="destination">Where the call that waited was to put what it moves.</param>
    public static string Undone(string destination)
        => $"nothing was put at '{destination}', which stands as it stood: the stop came as the put waited to try again - another program holds '{destination}' (a holder this double stands in for)";
}

/// <summary>
/// A file system whose whole writes, once <see cref="Full"/> is set, run their writer on a disk that is full - every write
/// of what they write fails, and so does every flush, each saying which it was - and put nothing in place; before it is
/// set, as <paramref name="inner"/> writes them. Where <see cref="FullDiskFileSystem"/> fails a whole write before its
/// writer runs, this one fails it as its writer writes.
/// </summary>
/// <param name="inner">The file system every member passes through to.</param>
internal sealed class FullAsItWritesFileSystem(IFileSystem inner) : PassThroughFileSystem(inner)
{
    /// <summary>What a write of a whole write's bytes says once the disk is full.</summary>
    public const string WriteFailed = "the write met a full disk";

    /// <summary>What a flush of a whole write's stream says once the disk is full.</summary>
    public const string FlushFailed = "the flush met a full disk";

    /// <summary>Whether the disk is full.</summary>
    public bool Full { get; set; }

    /// <summary>The first failure the full disk raised - what ended the writing, the one a write raises as it came.</summary>
    public IOException? Met { get; private set; }

    public override void WriteAtomic(string path, Action<Stream> write, CancellationToken cancellationToken)
    {
        if (!Full)
        {
            base.WriteAtomic(path, write, cancellationToken);
            return;
        }

        using var disk = new FullDisk(this);
        write(disk);
    }

    /// <summary>A failure of the full disk, saying <paramref name="why"/>: a new one each time, the first kept (<see cref="Met"/>).</summary>
    private IOException Failed(string why)
    {
        var failed = new IOException(why);
        Met ??= failed;
        return failed;
    }

    /// <summary>A stream on a full disk: every write and every flush fails.</summary>
    private sealed class FullDisk(FullAsItWritesFileSystem disk) : MemoryStream
    {
        public override void Write(byte[] buffer, int offset, int count) => throw disk.Failed(WriteFailed);

        public override void Write(ReadOnlySpan<byte> buffer) => throw disk.Failed(WriteFailed);

        public override void WriteByte(byte value) => throw disk.Failed(WriteFailed);

        public override void Flush() => throw disk.Failed(FlushFailed);
    }
}

/// <summary>
/// The real file system, whose opening of <paramref name="path"/> to be read another program's hold refuses a number of
/// times, as the system refuses it, and which then opens it.
/// </summary>
/// <param name="inner">The file system every member passes through to.</param>
/// <param name="path">The file held.</param>
internal sealed class HeldReads(IFileSystem inner, string path) : PassThroughFileSystem(inner)
{
    /// <summary>What the system says of it.</summary>
    public const string Why = "it is being used by another process";

    /// <summary>How many openings are refused yet.</summary>
    public int Refusals { get; set; }

    /// <summary>The refusal of an open another program's hold forbids, by the number each system gives it: ERROR_SHARING_VIOLATION, or EWOULDBLOCK.</summary>
    public static IOException Refusal() => new(Why + ".", OperatingSystem.IsWindows() ? unchecked((int)0x80070020) : OperatingSystem.IsMacOS() ? 35 : 11);

    public override Stream OpenRead(string asked)
        => asked == path && Refusals > 0 && Refusals-- > 0 ? throw Refusal() : base.OpenRead(asked);
}

/// <summary>
/// The real file system, whose first removal of each file <paramref name="held"/> names meets another program's open of it
/// that shares no deletion, as a scanner's does: a real one on Windows, let go as soon as the removal was refused; elsewhere,
/// where an open refuses no removal, that refusal as the system would number it.
/// </summary>
/// <param name="inner">The file system every member passes through to.</param>
/// <param name="held">Whether the file at a path is held.</param>
internal sealed class HeldRemovals(IFileSystem inner, Func<string, bool> held) : PassThroughFileSystem(inner)
{
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool> _met = new(StringComparer.Ordinal);

    /// <summary>The name of each file whose removal was refused.</summary>
    public IReadOnlyList<string> Met => [.. _met.Keys.Select(path => Path.GetFileName(path)!).Order(StringComparer.Ordinal)];

    public override void DeleteFile(string path)
    {
        if (!held(path) || !File.Exists(path) || !_met.TryAdd(path, true))
        {
            base.DeleteFile(path);
            return;
        }

        if (!OperatingSystem.IsWindows())
        {
            throw HeldReads.Refusal();
        }

        using var scanner = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        base.DeleteFile(path);
    }
}

/// <summary>
/// The real file system, but that <paramref name="writing"/> is told the path of each file as it is written or made: a
/// whole write, a write into a file already there, or an append.
/// </summary>
internal sealed class Writing(IFileSystem inner, Action<string> writing) : PassThroughFileSystem(inner)
{
    public override void WriteAtomic(string path, Action<Stream> write, CancellationToken cancellationToken)
    {
        writing(path);
        base.WriteAtomic(path, write, cancellationToken);
    }

    public override void WriteAtomicIntoExisting(string path, Action<Stream> write, CancellationToken cancellationToken)
    {
        writing(path);
        base.WriteAtomicIntoExisting(path, write, cancellationToken);
    }

    public override Task WriteAllBytesAtomicAsync(string path, byte[] contents, CancellationToken cancellationToken = default)
    {
        writing(path);
        return base.WriteAllBytesAtomicAsync(path, contents, cancellationToken);
    }

    public override IAppendFile OpenForAppend(string path)
    {
        writing(path);
        return base.OpenForAppend(path);
    }
}

/// <summary>
/// The real file system, counting how often a file named <paramref name="name"/> is opened to be read - a whole path that
/// file alone, so a file of the name the machine holds elsewhere is not counted.
/// </summary>
internal sealed class CountedReads(IFileSystem inner, string name) : PassThroughFileSystem(inner)
{
    /// <summary>How often a file of that name, or at that path, was opened to be read.</summary>
    public int Reads { get; private set; }

    public override Stream OpenRead(string path)
    {
        Reads += (Path.IsPathRooted(name) ? string.Equals(Path.GetFullPath(path), Path.GetFullPath(name), StringComparison.Ordinal) : Path.GetFileName(path) == name) ? 1 : 0;
        return base.OpenRead(path);
    }
}

/// <summary>
/// The real file system, counting how often <paramref name="file"/> is opened to be read, and how often it had been once it
/// is first opened to be appended to (<see cref="ReadsBeforeAppended"/>): what a session read of it before it wrote to it.
/// </summary>
/// <param name="inner">The real file system.</param>
/// <param name="file">The file whose reads are counted.</param>
internal sealed class ReadsTillAppended(IFileSystem inner, string file) : PassThroughFileSystem(inner)
{
    private int _reads;
    private int _before = -1;

    /// <summary>How often the file was opened to be read before it was first opened to be appended to; null where it never was.</summary>
    public int? ReadsBeforeAppended => Volatile.Read(ref _before) is var before and >= 0 ? before : null;

    public override Stream OpenRead(string path)
    {
        if (string.Equals(Path.GetFullPath(path), Path.GetFullPath(file), StringComparison.OrdinalIgnoreCase))
        {
            _ = Interlocked.Increment(ref _reads);
        }

        return base.OpenRead(path);
    }

    public override IAppendFile OpenForAppend(string path)
    {
        if (string.Equals(Path.GetFullPath(path), Path.GetFullPath(file), StringComparison.OrdinalIgnoreCase))
        {
            _ = Interlocked.CompareExchange(ref _before, Volatile.Read(ref _reads), -1);
        }

        return base.OpenForAppend(path);
    }
}

/// <summary>
/// The real file system, save that <paramref name="what"/> runs once, right after the next look at whether the directory
/// <paramref name="looked"/> is there: as another command acting just after this one looked.
/// </summary>
/// <param name="inner">The real file system.</param>
/// <param name="looked">The directory whose next look runs <paramref name="what"/>.</param>
/// <param name="what">What the other command does.</param>
internal sealed class AfterTheLookAt(IFileSystem inner, string looked, Action what) : PassThroughFileSystem(inner)
{
    private int _done;

    public override bool DirectoryExists(string path)
    {
        var there = base.DirectoryExists(path);

        if (string.Equals(Path.GetFullPath(path), Path.GetFullPath(looked), StringComparison.OrdinalIgnoreCase) && Interlocked.Exchange(ref _done, 1) == 0)
        {
            what();
        }

        return there;
    }
}

/// <summary>A write a full disk refused, as .NET gives it on this machine's system: the one the harness reads as a want of room (<see cref="FileHolds.NoRoom"/>).</summary>
internal static class FullDisks
{
    /// <summary>What it says.</summary>
    public const string Why = "There is not enough space on the disk.";

    /// <summary>The system's number of it, as .NET carries it: ERROR_DISK_FULL as an HRESULT on Windows, ENOSPC as it is elsewhere.</summary>
    public static int Number => OperatingSystem.IsWindows() ? unchecked((int)0x80070070) : 28;

    /// <summary>The refusal.</summary>
    public static IOException Raised() => new(Why, Number);
}

/// <summary>A refusal of a file another open holds, as this machine's system gives it: the one the harness reads as a hold (<see cref="FileHolds.HeldElsewhere"/>).</summary>
internal static class HeldRefusals
{
    /// <summary>
    /// The code this machine's system gives a refusal of a file another open holds: met once, by opening a file this
    /// process itself holds sharing nothing.
    /// </summary>
    private static readonly Lazy<int> Code = new(() =>
    {
        using var temp = new TempDirectory();
        var path = temp.WriteFile("held", "held");

        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            try
            {
                using var opened = File.OpenRead(path);
            }
            catch (IOException ex) when (FileHolds.HeldElsewhere(ex))
            {
                return ex.HResult;
            }
        }

        throw new InvalidOperationException("A file this process holds, sharing nothing, was opened again, or refused as no hold.");
    });

    /// <summary>A refusal saying <paramref name="message"/>, read as another open's hold.</summary>
    /// <param name="message">What the refusal says.</param>
    public static IOException Of(string message) => new(message, Code.Value);
}

/// <summary>A file system that keeps each path asked of it that holds <paramref name="name"/>.</summary>
internal sealed class Looks(IFileSystem inner, string name) : PassThroughFileSystem(inner)
{
    public List<string> Seen { get; } = [];

    public override bool FileExists(string path) => base.FileExists(Asked(path));

    public override bool DirectoryExists(string path) => base.DirectoryExists(Asked(path));

    public override PathKind KindOf(string path) => base.KindOf(Asked(path));

    public override PathKind KindOf(string path, bool linkKind) => base.KindOf(Asked(path), linkKind);

    private string Asked(string path)
    {
        if (path.Contains(name, StringComparison.Ordinal))
        {
            Seen.Add(path);
        }

        return path;
    }
}
