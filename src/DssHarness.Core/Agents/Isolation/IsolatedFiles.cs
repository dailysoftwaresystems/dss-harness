using System.Runtime.CompilerServices;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;

namespace DssHarness.Core.Agents.Isolation;

/// <summary>
/// The one file system of the tool, which shows isolated work's own view of the machine while the tool acts for that work
/// (<see cref="PhaseIsolation"/>): then nothing is in a hidden place (<see cref="HiddenPlaces"/>), whichever way a path
/// leads into one or through one, whether something is there or not. So no file that such work writes - a link, a record,
/// a makefile - has the tool read for it, or tell by what it then does, what that work is kept from itself. Held nowhere, it
/// is the whole file system.
/// </summary>
/// <remarks>
/// What is asked of a path is told before the system is asked anything of it, and what a file opened is, by what was
/// opened, before a byte of it is read. What is written, moved or removed is what the tool's own rules name, and passes
/// through, as does what is asked of a directory that is held open with no link on its way.
/// </remarks>
/// <param name="whole">The whole file system.</param>
public sealed class IsolatedFiles(IFileSystem whole) : IFileSystem
{
    private readonly ConditionalWeakTable<HeldIsolation, HiddenPlaces> _hidden = [];

    /// <inheritdoc/>
    public bool FileExists(string path) => IsThere(path, whole.FileExists);

    /// <inheritdoc/>
    public bool DirectoryExists(string path) => IsThere(path, whole.DirectoryExists);

    /// <inheritdoc/>
    public PathKind KindOf(string path) => Shown(path, itself: true) is { } shown ? whole.KindOf(shown) : PathKind.None;

    /// <inheritdoc/>
    public string ResolveLinks(string path) => Seen(path, itself: false) is { Place: { Hidden: true } hidden } ? hidden.Path : whole.ResolveLinks(path);

    /// <inheritdoc/>
    public void CreateDirectory(string path) => whole.CreateDirectory(path);

    /// <inheritdoc/>
    public void DeleteFile(string path) => whole.DeleteFile(path);

    /// <inheritdoc/>
    public string CopyToTemporaryFile(string path) => whole.CopyToTemporaryFile(Shown(path) ?? throw NoFile(path));

    /// <inheritdoc/>
    public void CopyFile(string source, string destination, bool overwrite = false) => whole.CopyFile(Shown(source) ?? throw NoFile(source), destination, overwrite);

    /// <inheritdoc/>
    public void ReplaceFile(string source, string destination) => whole.ReplaceFile(source, destination);

    /// <inheritdoc/>
    public void DeleteDirectory(string path) => whole.DeleteDirectory(path);

    /// <inheritdoc/>
    public void EmptyDirectory(string path, IReadOnlyCollection<string> keeping, CancellationToken cancellationToken = default)
        => whole.EmptyDirectory(path, keeping, cancellationToken);

    /// <inheritdoc/>
    public void MoveDirectory(string source, string destination) => whole.MoveDirectory(source, destination);

    /// <inheritdoc/>
    public bool IsLink(string path) => Shown(path, itself: true) is { } shown && whole.IsLink(shown);

    /// <inheritdoc/>
    public bool IsHidden(string path)
    {
        try
        {
            return Seen(path, itself: true) is { Place.Hidden: true };
        }
        catch (IOException)
        {
            // Links that lead nowhere on the way to it: nothing is there, and nothing hides that.
            return false;
        }
    }

    /// <inheritdoc/>
    public long DirectorySize(string path)
    {
        if (Seen(path, itself: false) is not var (places, place) || (!place.Hidden && !places.AnyBelow(place.Named)))
        {
            return whole.DirectorySize(Shown(path) ?? path);
        }

        try
        {
            return DirectoryExists(path) ? EnumerateReachableFiles(path, (_, _) => { }).Sum(file => LengthOf(file)) : 0;
        }
        catch (UnauthorizedAccessException)
        {
            return 0;
        }

        // What cannot be read counts as nothing, as the whole file system counts it.
        long LengthOf(string file)
        {
            try
            {
                return StandingOf(file)?.Length ?? 0;
            }
            catch (UnauthorizedAccessException)
            {
                return 0;
            }
        }
    }

    /// <inheritdoc/>
    public DiskSpace SpaceAt(string path) => whole.SpaceAt(path);

    /// <inheritdoc/>
    public IEnumerable<string> EnumerateFiles(string path, bool recursive) => Listed(path, () => whole.EnumerateFiles(path, recursive), file => file);

    /// <inheritdoc/>
    public IEnumerable<string> EnumerateReachableFiles(string path, Action<string, Exception> unread)
    {
        ArgumentNullException.ThrowIfNull(unread);

        return Listed(path, () => whole.EnumerateReachableFiles(path, Told), file => file);

        void Told(string directory, Exception why)
        {
            if (Shown(directory) is not null)
            {
                unread(directory, why);
            }
        }
    }

    /// <inheritdoc/>
    public IEnumerable<WrittenFile> EnumerateWrittenFiles(string path) => Listed(path, () => whole.EnumerateWrittenFiles(path), file => file.Path);

    /// <inheritdoc/>
    public IEnumerable<string> EnumerateDirectoryLinks(string path) => Listed(path, () => whole.EnumerateDirectoryLinks(path), link => link);

    /// <inheritdoc/>
    public IReadOnlyList<string> RemoveJunctions(string path) => whole.RemoveJunctions(path);

    /// <inheritdoc/>
    public IReadOnlyList<HeldEntry> FindHeld(string path, CancellationToken cancellationToken = default)
        => Shown(path) is { } shown ? [.. whole.FindHeld(shown, cancellationToken).Where(held => Shown(held.Path, itself: true) is not null)] : [];

    /// <inheritdoc/>
    public IEnumerable<string> EnumerateDirectories(string path) => Listed(path, () => whole.EnumerateDirectories(path), directory => directory);

    /// <inheritdoc/>
    public Stream OpenRead(string path)
    {
        if (Seen(path, itself: false) is not var (places, place))
        {
            return whole.OpenRead(path);
        }

        var opened = whole.OpenRead(place.Hidden ? throw NoFile(path) : SpeltPath.ByName(path));

        try
        {
            return places.Holding(whole.FinalPathOf(opened)) is null ? opened : throw NoFile(path);
        }
        catch
        {
            opened.Dispose();
            throw;
        }
    }

    /// <inheritdoc/>
    public string FinalPathOf(Stream opened) => whole.FinalPathOf(opened);

    /// <inheritdoc/>
    public string FinalPathAt(string path) => whole.FinalPathAt(Shown(path) ?? throw NoFile(path));

    /// <inheritdoc/>
    public HeldDirectory Hold(string anchor, string directory, bool make, string? asked = null) => whole.Hold(anchor, directory, make, asked);

    /// <inheritdoc/>
    public IAppendFile OpenForAppend(string path) => whole.OpenForAppend(path);

    /// <inheritdoc/>
    public DateTime LastWriteTimeUtc(string path) => whole.LastWriteTimeUtc(Shown(path, itself: true) ?? throw NoFile(path));

    /// <inheritdoc/>
    public DateTime DirectoryLastWriteTimeUtc(string path) => whole.DirectoryLastWriteTimeUtc(Shown(path, itself: true) ?? throw NoDirectory(path));

    /// <inheritdoc/>
    public FileStanding? StandingOf(string path) => Shown(path, itself: true) is { } shown ? whole.StandingOf(shown) : null;

    /// <inheritdoc/>
    public DateTime CreationTimeUtc(string path) => whole.CreationTimeUtc(Shown(path, itself: true) ?? throw NoFile(path));

    /// <inheritdoc/>
    public void SetLastWriteTimeUtc(string path, DateTime writtenUtc) => whole.SetLastWriteTimeUtc(path, writtenUtc);

    /// <inheritdoc/>
    public Task WriteAllBytesAtomicAsync(string path, byte[] contents, CancellationToken cancellationToken = default)
        => whole.WriteAllBytesAtomicAsync(path, contents, cancellationToken);

    /// <inheritdoc/>
    public void WriteAtomic(string path, Action<Stream> write) => whole.WriteAtomic(path, write);

    /// <inheritdoc/>
    public void ProtectSecretFile(string path) => whole.ProtectSecretFile(path);

    /// <summary>Where <paramref name="path"/> leads, and what is hidden; <see langword="null"/> where nothing is, or it names nothing, which the whole file system says.</summary>
    private (HiddenPlaces Places, LinkWalk.Place Place)? Seen(string path, bool itself)
    {
        if (PhaseIsolation.Held is not { } held || string.IsNullOrWhiteSpace(path) || path.Contains('\0', StringComparison.Ordinal))
        {
            return null;
        }

        var places = _hidden.GetValue(held, OfHeld);

        return (places, places.Of(path, itself, held.Since));
    }

    private HiddenPlaces OfHeld(HeldIsolation held)
    {
        var profile = held.Isolation.Profile;

        return new HiddenPlaces(whole, profile.Hidden, [.. profile.Writes.Select(write => write.Path), .. profile.Reads]);
    }

    /// <summary>The path to ask the whole file system of for <paramref name="path"/>, the one that was judged; <see langword="null"/> where that is hidden.</summary>
    private string? Shown(string path, bool itself = false)
        => Seen(path, itself) is not var (_, place) ? path : place.Hidden ? null : SpeltPath.ByName(path);

    private bool IsThere(string path, Func<string, bool> asked)
    {
        try
        {
            return Shown(path) is { } shown && asked(shown);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>What <paramref name="list"/> lists in <paramref name="path"/>, but for what is hidden in it: nothing listed is below a link.</summary>
    private IEnumerable<T> Listed<T>(string path, Func<IEnumerable<T>> list, Func<T, string> pathOf)
        => Seen(path, itself: false) is not var (places, place) ? list()
            : place.Hidden ? throw NoDirectory(path)
            : places.AnyBelow(place.Named) ? list().Where(one => places.Holding(Path.Combine(place.Named, Path.GetRelativePath(path, pathOf(one)))) is null)
            : list();

    private static FileNotFoundException NoFile(string path) => new($"Could not find file '{path}'.", path);

    private static DirectoryNotFoundException NoDirectory(string path) => new($"Could not find a part of the path '{path}'.");
}
