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

    public virtual SafeFileHandle OpenAnchor(string path) => _system.OpenAnchor(path);

    public virtual HeldOpen OpenDirectory(SafeFileHandle parent, string name, string path) => _system.OpenDirectory(parent, name, path);

    public virtual SafeFileHandle MakeDirectory(SafeFileHandle parent, string name, string path) => _system.MakeDirectory(parent, name, path);

    public virtual PathKind KindOf(SafeFileHandle parent, string name, string path) => _system.KindOf(parent, name, path);

    public virtual IReadOnlyList<HeldName> Entries(SafeFileHandle directory, string path) => _system.Entries(directory, path);

    public virtual SafeFileHandle OpenFile(SafeFileHandle parent, string name, string path) => _system.OpenFile(parent, name, path);

    public virtual SafeFileHandle CreateFile(SafeFileHandle parent, string name, string path) => _system.CreateFile(parent, name, path);

    public virtual void KeepMode(SafeFileHandle parent, string name, SafeFileHandle written) => _system.KeepMode(parent, name, written);

    public virtual void Replace(SafeFileHandle parent, string temporary, SafeFileHandle written, string name, string path)
        => _system.Replace(parent, temporary, written, name, path);

    public virtual void Rename(SafeFileHandle fromParent, string fromName, SafeFileHandle toParent, string toName, bool replace, string from, string to)
        => _system.Rename(fromParent, fromName, toParent, toName, replace, from, to);

    public virtual void Remove(SafeFileHandle parent, string name, bool directory, string path) => _system.Remove(parent, name, directory, path);

    public virtual HeldOpen OpenDirectory(SafeFileHandle parent, byte[] name, string path) => _system.OpenDirectory(parent, name, path);

    public virtual void Remove(SafeFileHandle parent, byte[] name, bool directory, string path) => _system.Remove(parent, name, directory, path);

    public virtual HeldStanding? StandingAt(SafeFileHandle parent, byte[] name, string path) => _system.StandingAt(parent, name, path);

    public virtual bool IsMountedOn(SafeFileHandle parent, SafeFileHandle child, string path) => _system.IsMountedOn(parent, child, path);

    public virtual byte[]? IdentityOf(SafeFileHandle directory, string path) => _system.IdentityOf(directory, path);

    public virtual SafeFileHandle OpenAbove(SafeFileHandle child, byte[] identity, string path) => _system.OpenAbove(child, identity, path);

    public virtual HeldOpen OpenToPass(SafeFileHandle parent, string name, string path) => _system.OpenToPass(parent, name, path);

    public virtual LinkTarget? LinkAt(SafeFileHandle parent, string name, string path) => _system.LinkAt(parent, name, path);

    public virtual HeldStanding? StandingAt(SafeFileHandle parent, string name, string path) => _system.StandingAt(parent, name, path);

    public virtual HeldStanding StandingOf(SafeFileHandle handle, string path) => _system.StandingOf(handle, path);

    public virtual string NameAt(SafeFileHandle parent, string name, string path) => _system.NameAt(parent, name, path);

    public virtual string FinalPathOf(SafeFileHandle handle, string path) => _system.FinalPathOf(handle, path);

    public virtual HeldEntry? HeldAt(SafeFileHandle parent, string name, bool isDirectory, string path) => _system.HeldAt(parent, name, isDirectory, path);

    public virtual bool WaitsOnOpens => _system.WaitsOnOpens;

    public virtual bool LinksKeepAKind => _system.LinksKeepAKind;

    public virtual void Synced(SafeFileHandle handle, string path) => _system.Synced(handle, path);

    public virtual SafeFileHandle OpenLock(SafeFileHandle parent, string name, string path) => _system.OpenLock(parent, name, path);

    public virtual bool Lock(SafeFileHandle file, bool shared, bool wait, string path) => _system.Lock(file, shared, wait, path);

    public virtual void Unlock(SafeFileHandle file, string path) => _system.Unlock(file, path);

    public virtual void Link(SafeFileHandle parent, string name, SafeFileHandle into, string newName, string path) => _system.Link(parent, name, into, newName, path);

    public virtual void MakeLink(SafeFileHandle parent, string target, string name, string path) => _system.MakeLink(parent, target, name, path);

    public virtual void CopyLink(SafeFileHandle parent, string name, SafeFileHandle into, string newName, string path) => _system.CopyLink(parent, name, into, newName, path);

    public virtual byte[]? EntryIdentityOf(SafeFileHandle parent, string name, string path) => _system.EntryIdentityOf(parent, name, path);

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
/// This system's way of acting on held directories, keeping each name it was asked of, with what was asked of it: by its
/// letters (<see cref="ByName"/>) and by the bytes a listing gave (<see cref="ByBytes"/>), so that a test proves a name the
/// system takes for no name - what a name that is no UTF-8 reads as - was asked of nothing.
/// </summary>
internal sealed class Asking : PassThroughNative
{
    /// <summary>Each name this was asked of by its letters, in order, with what was asked of it: open, make, kind, open file, make file, keep mode, replace, rename, remove file, remove directory, pass through, read link, look up, name, held, link, make link, copy link, identify.</summary>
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

    public override SafeFileHandle CreateFile(SafeFileHandle parent, string name, string path) => Asked("make file", name, () => base.CreateFile(parent, name, path));

    public override void KeepMode(SafeFileHandle parent, string name, SafeFileHandle written) => Asked("keep mode", name, () => base.KeepMode(parent, name, written));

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

    public override HeldOpen OpenToPass(SafeFileHandle parent, string name, string path) => Asked("pass through", name, () => base.OpenToPass(parent, name, path));

    public override LinkTarget? LinkAt(SafeFileHandle parent, string name, string path) => Asked("read link", name, () => base.LinkAt(parent, name, path));

    public override HeldStanding? StandingAt(SafeFileHandle parent, string name, string path) => Asked("look up", name, () => base.StandingAt(parent, name, path));

    public override HeldStanding? StandingAt(SafeFileHandle parent, byte[] name, string path) => Asked("look up", name, () => base.StandingAt(parent, name, path));

    public override string NameAt(SafeFileHandle parent, string name, string path) => Asked("name", name, () => base.NameAt(parent, name, path));

    public override HeldEntry? HeldAt(SafeFileHandle parent, string name, bool isDirectory, string path) => Asked("held", name, () => base.HeldAt(parent, name, isDirectory, path));

    public override void Link(SafeFileHandle parent, string name, SafeFileHandle into, string newName, string path) => Asked("link", name, () => base.Link(parent, name, into, newName, path));

    public override void MakeLink(SafeFileHandle parent, string target, string name, string path) => Asked("make link", name, () => base.MakeLink(parent, target, name, path));

    public override void CopyLink(SafeFileHandle parent, string name, SafeFileHandle into, string newName, string path) => Asked("copy link", name, () => base.CopyLink(parent, name, into, newName, path));

    public override byte[]? EntryIdentityOf(SafeFileHandle parent, string name, string path) => Asked("identify", name, () => base.EntryIdentityOf(parent, name, path));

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
