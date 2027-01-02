using System.Runtime.InteropServices;
using DssHarness.Core.FileSystem;
using Microsoft.Win32.SafeHandles;

namespace DssHarness.Tests;

/// <summary>
/// A way of acting on held directories that passes every call on - to this system's own where none is given: what a test's
/// own way overrides only where it stands in for an answer of the system's, or keeps what it was asked.
/// </summary>
/// <param name="system">The way every call is passed on to; this system's own where left out.</param>
internal class PassThroughNative(IHeldNative? system = null) : IHeldNative
{
    private readonly IHeldNative _system = system ?? HeldDirectory.SystemNative;

    public virtual bool TellsHolds => _system.TellsHolds;

    public virtual SafeFileHandle? OpenStraight(SafeFileHandle root, string below, string path) => _system.OpenStraight(root, below, path);

    public virtual bool RefusesName(IOException refusal) => _system.RefusesName(refusal);

    public virtual bool LeadsRound(IOException met) => _system.LeadsRound(met);

    public virtual SafeFileHandle OpenAnchor(string path) => _system.OpenAnchor(path);

    public virtual HeldOpen OpenDirectory(SafeFileHandle parent, string name, string path) => _system.OpenDirectory(parent, name, path);

    public virtual SafeFileHandle MakeDirectory(SafeFileHandle parent, string name, string path) => _system.MakeDirectory(parent, name, path);

    public virtual PathKind KindOf(SafeFileHandle parent, string name, string path) => _system.KindOf(parent, name, path);

    public virtual IReadOnlyList<HeldName> Entries(SafeFileHandle directory, string path) => _system.Entries(directory, path);

    public virtual SafeFileHandle OpenFile(SafeFileHandle parent, string name, string path) => _system.OpenFile(parent, name, path);

    public virtual SafeFileHandle CreateFile(SafeFileHandle parent, string name, string path, bool ownersAlone) => _system.CreateFile(parent, name, path, ownersAlone);

    public virtual void KeepMode(SafeFileHandle parent, string name, string temporary, SafeFileHandle written) => _system.KeepMode(parent, name, temporary, written);

    public virtual void Replace(SafeFileHandle parent, string temporary, SafeFileHandle written, string name, string path)
        => _system.Replace(parent, temporary, written, name, path);

    public virtual void Rename(SafeFileHandle fromParent, string fromName, SafeFileHandle toParent, string toName, bool replace, string from, string to)
        => _system.Rename(fromParent, fromName, toParent, toName, replace, from, to);

    public virtual void Remove(SafeFileHandle parent, string name, bool directory, string path) => _system.Remove(parent, name, directory, path);

    /// <summary>Removed as this double removes, and counted as the system would.</summary>
    public virtual long RemoveCounted(SafeFileHandle parent, string name, WalkedPath path)
    {
        var length = _system.StandingAt(parent, name, path.Text) is { Regular: true } standing ? standing.Length : 0;

        Remove(parent, name, directory: false, path.Text);
        return length;
    }

    public virtual HeldOpen OpenToRename(SafeFileHandle parent, string name, WalkedPath path) => _system.OpenToRename(parent, name, path);

    public virtual void RenameHeld(SafeFileHandle parent, string name, SafeFileHandle held, string newName, bool replace, WalkedPath from, WalkedPath to)
        => _system.RenameHeld(parent, name, held, newName, replace, from, to);

    public virtual HeldOpen OpenDirectory(SafeFileHandle parent, byte[] name, string path) => _system.OpenDirectory(parent, name, path);

    public virtual void Remove(SafeFileHandle parent, byte[] name, bool directory, string path) => _system.Remove(parent, name, directory, path);

    public virtual HeldStanding? StandingAt(SafeFileHandle parent, byte[] name, string path) => _system.StandingAt(parent, name, path);

    public virtual bool IsMountedOn(SafeFileHandle parent, SafeFileHandle child, string path) => _system.IsMountedOn(parent, child, path);

    public virtual bool IsMountedAt(SafeFileHandle parent, string name, WalkedPath path) => _system.IsMountedAt(parent, name, path);

    public virtual byte[]? IdentityOf(SafeFileHandle directory, WalkedPath path) => _system.IdentityOf(directory, path);

    public ReadOnlySpan<byte> ToldAtOnce(byte[] identity) => _system.ToldAtOnce(identity);

    public virtual SafeFileHandle OpenAbove(SafeFileHandle child, byte[] identity, string path) => _system.OpenAbove(child, identity, path);

    public virtual bool ClimbsOutOf(SafeFileHandle directory) => _system.ClimbsOutOf(directory);

    public virtual HeldOpen OpenToPass(SafeFileHandle parent, string name, WalkedPath path) => _system.OpenToPass(parent, name, path);

    public virtual LinkTarget? LinkAt(SafeFileHandle parent, string name, WalkedPath path) => _system.LinkAt(parent, name, path);

    public virtual HeldStanding? StandingAt(SafeFileHandle parent, string name, string path) => _system.StandingAt(parent, name, path);

    public virtual HeldStanding StandingOf(SafeFileHandle handle, string path) => _system.StandingOf(handle, path);

    public virtual string NameAt(SafeFileHandle parent, string name, string path) => _system.NameAt(parent, name, path);

    public virtual string KeptNameAt(SafeFileHandle parent, string name, WalkedPath path) => _system.KeptNameAt(parent, name, path);

    public virtual bool IsOnAWindowsMount(SafeFileHandle directory, WalkedPath path) => _system.IsOnAWindowsMount(directory, path);

    public virtual string FinalPathOf(SafeFileHandle handle, WalkedPath path) => _system.FinalPathOf(handle, path);

    public virtual HeldEntry? HeldAt(SafeFileHandle parent, string name, bool isDirectory, string path) => _system.HeldAt(parent, name, isDirectory, path);

    public virtual bool WaitsOnOpens => _system.WaitsOnOpens;

    public virtual bool LinksKeepAKind => _system.LinksKeepAKind;

    public virtual bool ListsStandings => _system.ListsStandings;

    public virtual bool ListsLetContainersIn => _system.ListsLetContainersIn;

    public virtual void CloseToContainers(SafeFileHandle parent, string name, WalkedPath path) => _system.CloseToContainers(parent, name, path);

    public virtual void Synced(SafeFileHandle handle, string path) => _system.Synced(handle, path);

    public virtual void EntriesSynced(string directory) => _system.EntriesSynced(directory);

    public virtual SafeFileHandle OpenLock(SafeFileHandle parent, string name, string path) => _system.OpenLock(parent, name, path);

    public virtual bool Lock(SafeFileHandle file, bool shared, bool wait, string path) => _system.Lock(file, shared, wait, path);

    public virtual void Unlock(SafeFileHandle file, string path) => _system.Unlock(file, path);

    public virtual void Link(SafeFileHandle parent, string name, SafeFileHandle into, string newName, string path) => _system.Link(parent, name, into, newName, path);

    public virtual void MakeLink(SafeFileHandle parent, string target, string name, string path) => _system.MakeLink(parent, target, name, path);

    public virtual void CopyLink(SafeFileHandle parent, string name, SafeFileHandle into, string newName, string path) => _system.CopyLink(parent, name, into, newName, path);

    public virtual byte[]? EntryIdentityOf(SafeFileHandle parent, string name, WalkedPath path) => _system.EntryIdentityOf(parent, name, path);

    public virtual SafeFileHandle MakeDirectory(SafeFileHandle parent, byte[] name, string path) => _system.MakeDirectory(parent, name, path);

    public virtual byte[]? EntryIdentityOf(SafeFileHandle parent, byte[] name, string path) => _system.EntryIdentityOf(parent, name, path);

    public virtual void Link(SafeFileHandle parent, byte[] name, SafeFileHandle into, string newName, string path) => _system.Link(parent, name, into, newName, path);

    public virtual void CopyLink(SafeFileHandle parent, byte[] name, SafeFileHandle into, string newName, string path) => _system.CopyLink(parent, name, into, newName, path);

    public virtual byte[]? LinkSays(SafeFileHandle parent, byte[] name, string path) => _system.LinkSays(parent, name, path);

    public virtual SafeFileHandle OpenFile(SafeFileHandle parent, byte[] name, string path) => _system.OpenFile(parent, name, path);

    public virtual void Rename(SafeFileHandle fromParent, string fromName, SafeFileHandle toParent, byte[] toName, string from, string to)
        => _system.Rename(fromParent, fromName, toParent, toName, from, to);
}

/// <summary>
/// This system's way of acting on held directories, but that it names whatever it holds <paramref name="told"/>
/// (<see cref="IHeldNative.FinalPathOf"/>): a name the system gives that names another, or is cut short.
/// </summary>
/// <param name="told">The name it gives whatever it holds.</param>
internal sealed class Telling(string told) : PassThroughNative
{
    public override string FinalPathOf(SafeFileHandle handle, WalkedPath path) => told;
}

/// <summary>
/// A file system whose held directories are acted on through <paramref name="native"/>: what holds the root of every path
/// isolated work's view walks (<see cref="Core.Agents.Isolation.HiddenPlaces"/>), so a test stands its answers in there.
/// </summary>
/// <param name="inner">The file system every other call is passed on to.</param>
/// <param name="native">How its held directories are acted on.</param>
internal class HeldThrough(IFileSystem inner, IHeldNative native) : PassThroughFileSystem(inner)
{
    public override HeldDirectory Hold(string anchor, string directory, bool make, string? asked = null)
        => HeldDirectory.Hold(native, anchor, directory, make, asked);
}

/// <summary>
/// This system's way of acting on held directories, but that a file made beside its place to be put there, opened again to be
/// read back, is the file at <paramref name="other"/>: as a disk answers that kept other bytes than it was given.
/// </summary>
/// <param name="other">The file read back in place of the one made.</param>
internal sealed class LandsOtherwise(string other) : PassThroughNative
{
    public override SafeFileHandle OpenFile(SafeFileHandle parent, string name, string path)
        => TemporaryBeside.Is(name) ? File.OpenHandle(other) : base.OpenFile(parent, name, path);
}

/// <summary>
/// This system's way of acting on held directories, the opening of each file <paramref name="unreadable"/> answers for, by its
/// whole path, refused with <paramref name="why"/>: a file another program holds, or one this process may not read.
/// </summary>
/// <param name="unreadable">Whether the file at a path is one whose opening is refused.</param>
/// <param name="why">What the refusal says.</param>
internal sealed class RefusingRead(Func<string, bool> unreadable, string why) : PassThroughNative
{
    public override SafeFileHandle OpenFile(SafeFileHandle parent, string name, string path)
        => unreadable(path) ? throw new IOException(why) : base.OpenFile(parent, name, path);
}

/// <summary>What a write meets where a test stops it where it stands, as a killed process or a dropped connection would: nothing of the write catches it.</summary>
internal sealed class StoppedException() : Exception("the write stopped here");

/// <summary>
/// This system's way of acting on held directories, the removal of each entry <paramref name="unremovable"/> answers for
/// refused with <paramref name="why"/>.
/// </summary>
/// <param name="unremovable">Whether the entry of a name is one whose removal is refused.</param>
/// <param name="why">What the refusal says.</param>
internal class RefusingRemoval(Func<string, bool> unremovable, string why) : PassThroughNative
{
    /// <summary>The removal of <paramref name="unremovable"/>, where one is named, refused as a held lock.</summary>
    /// <param name="unremovable">The entry whose removal is refused, if any.</param>
    public RefusingRemoval(string? unremovable)
        : this(name => string.Equals(name, unremovable, StringComparison.Ordinal), "the lock is held")
    {
    }

    public override void Remove(SafeFileHandle parent, string name, bool directory, string path)
    {
        if (unremovable(name))
        {
            throw new IOException(why);
        }

        base.Remove(parent, name, directory, path);
    }
}

/// <summary>
/// This system's way of acting on held directories, the rename of <paramref name="at"/> meeting what
/// <paramref name="failure"/> makes before it renames, and the removal of <paramref name="unremovable"/>, where one is
/// named, refused as held (<see cref="RefusingRemoval"/>).
/// </summary>
/// <param name="at">The entry whose rename fails.</param>
/// <param name="failure">What its rename meets.</param>
/// <param name="unremovable">The entry whose removal is refused, if any.</param>
internal sealed class FailingRename(string at, Func<Exception> failure, string? unremovable = null) : RefusingRemoval(unremovable)
{
    public override void Rename(SafeFileHandle fromParent, string fromName, SafeFileHandle toParent, string toName, bool replace, string from, string to)
    {
        if (string.Equals(fromName, at, StringComparison.Ordinal))
        {
            throw failure();
        }

        base.Rename(fromParent, fromName, toParent, toName, replace, from, to);
    }
}

/// <summary>
/// This system's way of acting on held directories, keeping each rename and removal of an entry whose name begins with
/// <paramref name="prefix"/>, in order: <c>rename from to replace:x</c>, <c>remove name</c>.
/// </summary>
/// <param name="prefix">What the names kept begin with.</param>
internal sealed class ActsOn(string prefix) : PassThroughNative
{
    /// <summary>Each rename and removal, in order.</summary>
    public List<string> Done { get; } = [];

    public override void Rename(SafeFileHandle fromParent, string fromName, SafeFileHandle toParent, string toName, bool replace, string from, string to)
    {
        if (fromName.StartsWith(prefix, StringComparison.Ordinal))
        {
            Done.Add($"rename {fromName} {toName} replace:{replace}");
        }

        base.Rename(fromParent, fromName, toParent, toName, replace, from, to);
    }

    public override void Remove(SafeFileHandle parent, string name, bool directory, string path)
    {
        if (name.StartsWith(prefix, StringComparison.Ordinal))
        {
            Done.Add($"remove {name}");
        }

        base.Remove(parent, name, directory, path);
    }
}

/// <summary>
/// This system's way of acting on held directories, keeping each name it was asked of, with what was asked of it: by its
/// letters (<see cref="ByName"/>) and by the bytes a listing gave (<see cref="ByBytes"/>), so that a test proves a name the
/// system takes for no name - what a name that is no UTF-8 reads as - was asked of nothing.
/// </summary>
internal sealed class Asking : PassThroughNative
{
    /// <summary>Each name this was asked of by its letters, in order, with what was asked of it: open, make, kind, open file, make file, keep mode, replace, rename, remove file, remove directory, pass through, read link, look up, name, kept name, held, link, make link, copy link, identify.</summary>
    public List<(string Asked, string Name)> ByName { get; } = [];

    /// <summary>Each name this was asked of by the bytes a listing gave it, as a path says it (<see cref="HeldName.Escaped"/>), in order, with what was asked of it: open, remove file, remove directory, look up.</summary>
    public List<(string Asked, string Name)> ByBytes { get; } = [];

    /// <summary>Each root this was asked to hold, in order: the first thing any walk by handles asks.</summary>
    public List<string> Anchors { get; } = [];

    /// <summary>Each directory this was asked to list, by its path, in order: what a walk or a listing of a mirror costs.</summary>
    public List<string> Listed { get; } = [];

    public override IReadOnlyList<HeldName> Entries(SafeFileHandle directory, string path)
    {
        Listed.Add(path);

        return base.Entries(directory, path);
    }

    public override SafeFileHandle OpenAnchor(string path)
    {
        Anchors.Add(path);

        return base.OpenAnchor(path);
    }

    public override HeldOpen OpenDirectory(SafeFileHandle parent, string name, string path) => Asked("open", name, () => base.OpenDirectory(parent, name, path));

    public override HeldOpen OpenDirectory(SafeFileHandle parent, byte[] name, string path) => Asked("open", name, () => base.OpenDirectory(parent, name, path));

    public override SafeFileHandle MakeDirectory(SafeFileHandle parent, string name, string path) => Asked("make", name, () => base.MakeDirectory(parent, name, path));

    public override PathKind KindOf(SafeFileHandle parent, string name, string path) => Asked("kind", name, () => base.KindOf(parent, name, path));

    public override SafeFileHandle OpenFile(SafeFileHandle parent, string name, string path) => Asked("open file", name, () => base.OpenFile(parent, name, path));

    public override SafeFileHandle CreateFile(SafeFileHandle parent, string name, string path, bool ownersAlone) => Asked("make file", name, () => base.CreateFile(parent, name, path, ownersAlone));

    public override void KeepMode(SafeFileHandle parent, string name, string temporary, SafeFileHandle written) => Asked("keep mode", name, () => base.KeepMode(parent, name, temporary, written));

    public override void Replace(SafeFileHandle parent, string temporary, SafeFileHandle written, string name, string path)
        => Asked("replace", name, () => base.Replace(parent, temporary, written, name, path));

    public override void Rename(SafeFileHandle fromParent, string fromName, SafeFileHandle toParent, string toName, bool replace, string from, string to)
    {
        ByName.Add(("rename", fromName));
        ByName.Add(("rename to", toName));
        base.Rename(fromParent, fromName, toParent, toName, replace, from, to);
    }

    public override void Remove(SafeFileHandle parent, string name, bool directory, string path) => Asked(directory ? "remove directory" : "remove file", name, () => base.Remove(parent, name, directory, path));

    public override void Remove(SafeFileHandle parent, byte[] name, bool directory, string path) => Asked(directory ? "remove directory" : "remove file", name, () => base.Remove(parent, name, directory, path));

    public override HeldOpen OpenToPass(SafeFileHandle parent, string name, WalkedPath path) => Asked("pass through", name, () => base.OpenToPass(parent, name, path));

    public override LinkTarget? LinkAt(SafeFileHandle parent, string name, WalkedPath path) => Asked("read link", name, () => base.LinkAt(parent, name, path));

    public override HeldStanding? StandingAt(SafeFileHandle parent, string name, string path) => Asked("look up", name, () => base.StandingAt(parent, name, path));

    public override HeldStanding? StandingAt(SafeFileHandle parent, byte[] name, string path) => Asked("look up", name, () => base.StandingAt(parent, name, path));

    public override string NameAt(SafeFileHandle parent, string name, string path) => Asked("name", name, () => base.NameAt(parent, name, path));

    public override string KeptNameAt(SafeFileHandle parent, string name, WalkedPath path) => Asked("kept name", name, () => base.KeptNameAt(parent, name, path));

    public override HeldEntry? HeldAt(SafeFileHandle parent, string name, bool isDirectory, string path) => Asked("held", name, () => base.HeldAt(parent, name, isDirectory, path));

    public override void Link(SafeFileHandle parent, string name, SafeFileHandle into, string newName, string path) => Asked("link", name, () => base.Link(parent, name, into, newName, path));

    public override void MakeLink(SafeFileHandle parent, string target, string name, string path) => Asked("make link", name, () => base.MakeLink(parent, target, name, path));

    public override void CopyLink(SafeFileHandle parent, string name, SafeFileHandle into, string newName, string path) => Asked("copy link", name, () => base.CopyLink(parent, name, into, newName, path));

    public override byte[]? EntryIdentityOf(SafeFileHandle parent, string name, WalkedPath path) => Asked("identify", name, () => base.EntryIdentityOf(parent, name, path));

    private T Asked<T>(string asked, string name, Func<T> call)
    {
        ByName.Add((asked, name));

        return call();
    }

    private T Asked<T>(string asked, byte[] name, Func<T> call)
    {
        ByBytes.Add((asked, HeldName.Escaped(name)));

        return call();
    }

    private void Asked(string asked, string name, Action call)
    {
        ByName.Add((asked, name));
        call();
    }

    private void Asked(string asked, byte[] name, Action call)
    {
        ByBytes.Add((asked, HeldName.Escaped(name)));
        call();
    }
}

/// <summary>
/// This system's own way, but one this process may not take where a test says: pass into the entry it names
/// (<see cref="Unpassed"/>) or read the link it names (<see cref="Unread"/>) - each refused as the system refuses this
/// process, so a directory a walk cannot hold stands on every system, whoever runs the test.
/// </summary>
internal sealed class Refusing : PassThroughNative
{
    /// <summary>The entry this may not pass into; none where null.</summary>
    public string? Unpassed { get; init; }

    /// <summary>The link this may not read; none where null.</summary>
    public string? Unread { get; init; }

    public override HeldOpen OpenToPass(SafeFileHandle parent, string name, WalkedPath path)
        => name == Unpassed ? throw Denied(path.Text) : base.OpenToPass(parent, name, path);

    public override LinkTarget? LinkAt(SafeFileHandle parent, string name, WalkedPath path)
        => name == Unread ? throw Denied(path.Text) : base.LinkAt(parent, name, path);

    private static UnauthorizedAccessException Denied(string path) => new($"Access to the path '{path}' is denied.");
}

/// <summary>
/// This system's own way, but one a call of which fails where a test says for a fault of the system's own - as one on a
/// device that does not answer does - and not for want of a right: the open of the entry it names (<see cref="Unopened"/>),
/// the look at how one this process may not open stands (<see cref="Unseen"/>), or the read of the link it names
/// (<see cref="Unread"/>), which stands there whatever does.
/// </summary>
internal sealed class Faulting : PassThroughNative
{
    /// <summary>The entry whose open fails; none where null.</summary>
    public string? Unopened { get; init; }

    /// <summary>The entry this process may not open, and whose look fails; none where null.</summary>
    public string? Unseen { get; init; }

    /// <summary>The link whose read fails; none where null.</summary>
    public string? Unread { get; init; }

    /// <summary>What a call that fails at <paramref name="path"/> says.</summary>
    public static string Fault(string path) => $"'{path}': the device is not ready";

    public override HeldOpen OpenToPass(SafeFileHandle parent, string name, WalkedPath path)
        => name == Unopened ? throw new IOException(Fault(path.Text) + ".")
            : name == Unseen ? throw new UnauthorizedAccessException(path.Text)
            : name == Unread ? HeldOpen.Not(PathKind.Link)
            : base.OpenToPass(parent, name, path);

    public override PathKind KindOf(SafeFileHandle parent, string name, string path)
        => name == Unseen ? throw new IOException(Fault(path) + ".") : base.KindOf(parent, name, path);

    public override LinkTarget? LinkAt(SafeFileHandle parent, string name, WalkedPath path)
        => name == Unread ? throw new IOException(Fault(path.Text) + ".") : base.LinkAt(parent, name, path);
}

/// <summary>
/// This system's own way, with each blocking take of a lock told as it starts (<see cref="IHeldNative.Lock"/>): the counted
/// step every wait for another's hold passes, which a test awaits in place of the wait's own telling - so a break that does
/// not tell the wait fails an assertion, and one that does not wait ends the take, never a test that waits for ever.
/// </summary>
/// <param name="reached">Completed as the first blocking take starts.</param>
internal sealed class LockWaitReached(TaskCompletionSource reached) : PassThroughNative
{
    public override bool Lock(SafeFileHandle file, bool shared, bool wait, string path)
    {
        if (wait)
        {
            reached.TrySetResult();
        }

        return base.Lock(file, shared, wait, path);
    }
}

/// <summary>This system's own way, counting the lock files it opens (<see cref="IHeldNative.OpenLock"/>).</summary>
internal sealed class LockOpensCounted : PassThroughNative
{
    /// <summary>How many lock files were opened.</summary>
    public int Opened { get; private set; }

    public override SafeFileHandle OpenLock(SafeFileHandle parent, string name, string path)
    {
        Opened++;

        return base.OpenLock(parent, name, path);
    }
}

/// <summary>
/// This system's own way, the locks swept by it before the first lock it takes (<see cref="MirrorLock.Sweep"/>): a file a
/// taker opened, removed before it holds it, as another process's sweep can. Every lock taken is counted.
/// </summary>
/// <param name="locks">The directory of the locks.</param>
internal sealed class SweptBeforeItsFirstHold(string locks) : PassThroughNative
{
    /// <summary>How many locks were taken.</summary>
    public int Locks { get; private set; }

    public override bool Lock(SafeFileHandle file, bool shared, bool wait, string path)
    {
        if (Locks++ == 0)
        {
            MirrorLock.Sweep(HeldDirectory.SystemNative, locks);
        }

        return base.Lock(file, shared, wait, path);
    }
}

/// <summary>
/// This system's own way, the lock file <paramref name="name"/> removed and another made at its name once the first lock
/// is taken: a file a sweep holds, put away and made again under it by another process's taker. Every lock taken is counted.
/// </summary>
/// <param name="locks">The directory of the locks.</param>
/// <param name="name">The lock's file.</param>
internal sealed class ReplacedOnceHeld(string locks, string name) : PassThroughNative
{
    /// <summary>How many locks were taken.</summary>
    public int Locks { get; private set; }

    public override bool Lock(SafeFileHandle file, bool shared, bool wait, string path)
    {
        var taken = base.Lock(file, shared, wait, path);

        if (Locks++ == 0)
        {
            using (var directory = HeldDirectory.Hold(Path.GetDirectoryName(locks)!, locks, make: false))
            {
                directory.DeleteFile(name);
            }

            File.WriteAllBytes(Path.Combine(locks, name), []);
        }

        return taken;
    }
}

/// <summary>A file system that counts how many times each file was opened to read, passing every call on.</summary>
/// <param name="inner">The file system every call is passed on to.</param>
internal sealed class ReadCounting(IFileSystem inner) : PassThroughFileSystem(inner)
{
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, int> _reads = new(StringComparer.Ordinal);

    /// <summary>How many times <paramref name="path"/> was opened to read.</summary>
    public int Read(string path) => _reads.GetValueOrDefault(path);

    public override Stream OpenRead(string path)
    {
        _reads.AddOrUpdate(path, 1, (_, count) => count + 1);

        return base.OpenRead(path);
    }
}

/// <summary>
/// The real file system, noting each file a stream opened read from its start to its end, in order - only
/// <paramref name="only"/>, where it is given, every other file's stream the inner one as it is.
/// </summary>
/// <param name="inner">The file system every call is passed on to.</param>
/// <param name="only">The one file noted, by its path as asked; every file where none is given.</param>
internal sealed class ReadsWhole(IFileSystem inner, string? only = null) : PassThroughFileSystem(inner)
{
    private readonly System.Collections.Concurrent.ConcurrentQueue<string> _whole = new();

    /// <summary>Each file read whole, as its path was asked.</summary>
    public IReadOnlyCollection<string> Whole => _whole;

    public override Stream OpenRead(string path)
        => only is null || string.Equals(path, only, StringComparison.Ordinal) ? new Noted(base.OpenRead(path), () => _whole.Enqueue(path)) : base.OpenRead(path);

    /// <summary>A stream that says, as it is let go, whether it was read from its start to its end, never placed.</summary>
    private sealed class Noted(Stream inner, Action whole) : Stream
    {
        private readonly long _length = inner.Length;
        private long _read;
        private bool _placed;
        private bool _ended;

        public override bool CanRead => inner.CanRead;

        public override bool CanSeek => inner.CanSeek;

        public override bool CanWrite => false;

        public override long Length => inner.Length;

        public override long Position
        {
            get => inner.Position;
            set
            {
                _placed = true;
                inner.Position = value;
            }
        }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override int Read(Span<byte> buffer)
        {
            var read = inner.Read(buffer);
            _read += read;
            return read;
        }

        public override long Seek(long offset, SeekOrigin origin)
        {
            _placed = true;
            return inner.Seek(offset, origin);
        }

        public override void Flush() => inner.Flush();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing && !_ended)
            {
                _ended = true;

                if (!_placed && _read >= _length)
                {
                    whole();
                }

                inner.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}

/// <summary>
/// This system's own way, a copy of each handle made as its lock is taken (<see cref="IHeldNative.Lock"/>) and kept open
/// until this is disposed: what a program the process starts holds from its start until it runs its own code - on Linux and
/// macOS a duplicate of the descriptor (<c>dup</c>, as a fork's is), on Windows a duplicate of the handle.
/// </summary>
internal sealed class CopiedWhenHeld : PassThroughNative, IDisposable
{
    private readonly List<SafeFileHandle> _copies = [];

    /// <summary>How many copies were made.</summary>
    public int Copies => _copies.Count;

    public override bool Lock(SafeFileHandle file, bool shared, bool wait, string path)
    {
        var taken = base.Lock(file, shared, wait, path);

        if (taken)
        {
            _copies.Add(CopyOf(file));
        }

        return taken;
    }

    /// <summary>Closes every copy.</summary>
    public void Dispose()
    {
        foreach (var copy in _copies)
        {
            copy.Dispose();
        }
    }

    private static SafeFileHandle CopyOf(SafeFileHandle file)
    {
        if (OperatingSystem.IsWindows())
        {
            var self = GetCurrentProcess();

            return DuplicateHandle(self, file, self, out var copy, 0, false, SameAccess)
                ? copy
                : throw new IOException($"the handle was not copied: {Marshal.GetLastPInvokeError()}");
        }

        var descriptor = dup((int)file.DangerousGetHandle());

        return descriptor >= 0
            ? new SafeFileHandle(descriptor, ownsHandle: true)
            : throw new IOException($"the descriptor was not copied: {Marshal.GetLastPInvokeError()}");
    }

    /// <summary>DUPLICATE_SAME_ACCESS.</summary>
    private const uint SameAccess = 2;

    [DllImport("libc", SetLastError = true)]
    private static extern int dup(int descriptor);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern IntPtr GetCurrentProcess();

    [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DuplicateHandle(IntPtr sourceProcess, SafeFileHandle source, IntPtr targetProcess, out SafeFileHandle target, uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint options);
}
