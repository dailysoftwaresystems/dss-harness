using System.Globalization;
using DssHarness.Core.FileSystem;

namespace DssHarness.Core.Codebase;

/// <summary>
/// A folder a child of a tree's toolchain writes, as this process acts on it, which no isolation holds: made, emptied, removed and taken
/// from by handles alone, reached from a folder no child writes with no link on the way followed (<see cref="IFileSystem.Hold"/>), so a link
/// a child left there, or anywhere above in what it writes, leads nothing of the tool's anywhere. What the tool keeps of it is copied out
/// (<see cref="TakeInto(string, CancellationToken)"/>) into a folder no child writes, and never moved, as its files are the child's to change.
/// </summary>
/// <param name="fileSystem">Holds it.</param>
/// <param name="anchor">A folder above it no child writes, whole, or the machine's temporary directory.</param>
/// <param name="path">It, whole, below <paramref name="anchor"/>.</param>
public sealed class ToolFolder(IFileSystem fileSystem, string anchor, string path)
{
    /// <summary>Its path, which a child is given.</summary>
    public string Path { get; } = path;

    /// <summary>The folder <paramref name="name"/> in it.</summary>
    /// <param name="name">One name.</param>
    public ToolFolder Below(string name) => new(fileSystem, anchor, System.IO.Path.Combine(Path, name));

    /// <summary>Makes it anew, empty: what is there, or in place of a folder above it, goes first, a link as itself.</summary>
    public void Fresh()
    {
        Remove();
        fileSystem.Hold(anchor, Path, make: true).Dispose();
    }

    /// <summary>Removes it with everything in it, each link as itself; nothing where nothing is there.</summary>
    public void Remove()
    {
        using var above = Held(System.IO.Path.GetDirectoryName(Path)!, clear: true);
        above?.DeleteDirectory(System.IO.Path.GetFileName(Path));
    }

    /// <summary>Removes each entry of it but those <paramref name="kept"/> names.</summary>
    /// <param name="kept">The names kept.</param>
    public void Keep(IReadOnlySet<string> kept)
    {
        ArgumentNullException.ThrowIfNull(kept);

        using var held = Held(Path, clear: false);

        foreach (var entry in (held?.Entries() ?? []).Where(entry => !entry.Told || !kept.Contains(entry.Name)))
        {
            Work.Step();
            held!.DeleteDirectory(entry, CancellationToken.None);
        }
    }

    /// <summary>
    /// Copies every file of it into <paramref name="folder"/>, which no child writes, at the same path below it, each opened as itself.
    /// </summary>
    /// <param name="folder">Where they are copied.</param>
    /// <param name="cancellationToken">Stops it between two files.</param>
    /// <returns>The path of the first entry that is neither a folder nor an ordinary file - a link, a pipe -, which ends it; null where each file was copied.</returns>
    public string? TakeInto(string folder, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(folder);

        return Take(
            (held, relative, name) =>
            {
                var into = System.IO.Path.Combine(folder, relative, name);
                fileSystem.CreateDirectory(System.IO.Path.GetDirectoryName(into)!);

                using var opened = held.OpenRead(name);
                fileSystem.CopyFile(opened, into);
            },
            cancellationToken);
    }

    /// <summary>
    /// Copies every file of it into <paramref name="folder"/>, which a child writes too, at the same path below it, each opened as itself, written
    /// in a folder held, and written when its own was.
    /// </summary>
    /// <param name="folder">Where they are copied; made where nothing is there.</param>
    /// <param name="cancellationToken">Stops it between two files.</param>
    /// <returns>As <see cref="TakeInto(string, CancellationToken)"/>.</returns>
    public string? TakeInto(ToolFolder folder, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(folder);

        (string Relative, HeldDirectory Held)? into = null;

        try
        {
            return Take(
                (held, relative, name) =>
                {
                    if (into?.Relative != relative)
                    {
                        into?.Held.Dispose();
                        into = null;
                        into = (relative, folder.Making(relative));
                    }

                    _ = held.CopyInto(name, into.Value.Held, name, held.StandingOf(name)?.Written);
                },
                cancellationToken);
        }
        finally
        {
            into?.Held.Dispose();
        }
    }

    private HeldDirectory Making(string relative) => fileSystem.Hold(anchor, System.IO.Path.Combine(Path, relative), make: true);

    /// <summary>Hands <paramref name="take"/> each ordinary file of it, in the folder it is in, held, whose path below it is the second; ends at any other entry, which it answers with.</summary>
    private string? Take(Action<HeldDirectory, string, string> take, CancellationToken cancellationToken)
    {
        if (Held(Path, clear: false) is not { } top)
        {
            return null;
        }

        foreach (var step in HeldDirectory.Walk(top, static (entry, _) => entry is { Kind: PathKind.Directory, Told: true }, cancellationToken))
        {
            Work.Step();
            var entry = System.IO.Path.Join(step.Relative, step.Entry.Said);

            switch (step.Kind)
            {
                case HeldWalkKind.Met when !step.Entry.Told || step.Directory.StandingOf(step.Entry.Name) is not { Regular: true }:
                case HeldWalkKind.Fell or HeldWalkKind.Unread:
                    return entry;

                case HeldWalkKind.Met:
                    take(step.Directory, step.Relative, step.Entry.Name);
                    break;
            }
        }

        return null;
    }

    /// <summary>
    /// Copies its file <paramref name="name"/> to <paramref name="into"/>, which no child writes, opened as itself; nothing where no ordinary file is there.
    /// </summary>
    /// <param name="name">One name.</param>
    /// <param name="into">The copy, whole.</param>
    public void TakeFile(string name, string into)
    {
        using var held = Held(Path, clear: false);

        if (held?.StandingOf(name) is { Regular: true })
        {
            using var opened = held.OpenRead(name);
            fileSystem.CopyFile(opened, into, overwrite: true);
        }
    }

    /// <summary>
    /// How each ordinary file of it stands whose name <paramref name="named"/> takes, by its path below it with forward separators: its length and when it was last written, as one
    /// text. No file is opened: a step an entry.
    /// </summary>
    /// <param name="named">Whether a file of the name is asked of.</param>
    /// <param name="cancellationToken">Stops it between two entries.</param>
    public IReadOnlyDictionary<string, string> Standings(Func<string, bool> named, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(named);

        var standings = new Dictionary<string, string>(StringComparer.Ordinal);

        if (Held(Path, clear: false) is not { } top)
        {
            return standings;
        }

        foreach (var step in HeldDirectory.Walk(top, static (entry, _) => entry is { Kind: PathKind.Directory, Told: true }, cancellationToken))
        {
            Work.Step();

            if (step is { Kind: HeldWalkKind.Met, Entry.Told: true } && named(step.Entry.Name) && step.Directory.StandingOf(step.Entry.Name) is { Regular: true } standing)
            {
                standings[PathContainment.Forward(System.IO.Path.Join(step.Relative, step.Entry.Name))] = string.Create(CultureInfo.InvariantCulture, $"{standing.Length} {standing.Written.Ticks}");
            }
        }

        return standings;
    }

    /// <summary>The names of the folders in it, in order; none where it is not there.</summary>
    public IReadOnlyList<string> Folders() => Names(PathKind.Directory);

    /// <summary>The names of the files in it, in order; none where it is not there.</summary>
    public IReadOnlyList<string> Files() => Names(PathKind.File);

    private List<string> Names(PathKind kind)
    {
        using var held = Held(Path, clear: false);
        return [.. (held?.Entries() ?? []).Where(entry => entry.Told && entry.Kind == kind).Select(entry => entry.Name).Order(StringComparer.Ordinal)];
    }

    /// <summary>The bytes of its file <paramref name="name"/>, opened as itself; null where no ordinary file is there.</summary>
    /// <param name="name">One name.</param>
    public byte[]? Read(string name)
    {
        using var held = Held(Path, clear: false);

        if (held?.StandingOf(name) is not { Regular: true })
        {
            return null;
        }

        using var opened = held.OpenRead(name);
        using var bytes = new MemoryStream();
        opened.CopyTo(bytes);
        return bytes.ToArray();
    }

    /// <summary>Removes its entry <paramref name="name"/>, a link as itself; nothing where nothing is there.</summary>
    /// <param name="name">One name.</param>
    public void Remove(string name)
    {
        using var held = Held(Path, clear: false);
        held?.DeleteDirectory(name);
    }

    /// <summary>
    /// <paramref name="folder"/>, held, reached a name at a time from the anchor; null where it is not there, or where what is no folder is in
    /// place of one on the way, which goes as itself where <paramref name="clear"/>.
    /// </summary>
    private HeldDirectory? Held(string folder, bool clear)
    {
        if (!fileSystem.IsDirectoryOrUnlooked(anchor))
        {
            return null;
        }

        var held = fileSystem.Hold(anchor, anchor, make: false);

        foreach (var name in HeldDirectory.Names(anchor, folder))
        {
            Work.Step();
            HeldDirectory? next = null;

            try
            {
                var kind = held.KindOf(name);

                if (kind == PathKind.Directory)
                {
                    next = held.Below(name, make: false);
                }
                else if (clear && kind != PathKind.None)
                {
                    held.DeleteDirectory(name);
                }
            }
            finally
            {
                held.Dispose();
            }

            if (next is null)
            {
                return null;
            }

            held = next;
        }

        return held;
    }
}

/// <summary>
/// One file a child of a tree's toolchain writes for this process: named to the child where it writes (<see cref="GraphToolchain.WrittenIn"/>),
/// and read, once the child ended, as copied out of there (<see cref="Taken"/>). Both go as it is let go of.
/// </summary>
/// <param name="fileSystem">Copies and removes it.</param>
/// <param name="name">Its name, no other's.</param>
internal sealed class ToolOutput(IFileSystem fileSystem, string name) : IDisposable
{
    private readonly ToolFolder _folder = GraphToolchain.WrittenIn(fileSystem);
    private readonly string _copy = System.IO.Path.Combine(GraphToolchain.AskedIn(fileSystem), name);

    /// <summary>Where the child writes it.</summary>
    public string Path => System.IO.Path.Combine(_folder.Path, name);

    /// <summary>The path it is read at, copied there: nothing is there where the child wrote no ordinary file.</summary>
    public string Taken()
    {
        if (_copy != Path)
        {
            _folder.TakeFile(name, _copy);
        }

        return _copy;
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        _folder.Remove(name);

        if (fileSystem.StandsAtNameOrUnlooked(_copy))
        {
            fileSystem.DeleteFile(_copy);
        }
    }
}
