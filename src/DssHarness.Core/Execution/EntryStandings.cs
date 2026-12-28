using DssHarness.Core.FileSystem;
using DssHarness.Core.Results;

namespace DssHarness.Core.Execution;

/// <summary>
/// The entries a watch weighs the end of its span by - each input where it is, each link on the way to one, and each
/// directory an input lies in or below - and how each stands itself, its change time with it, at the moment it is asked.
/// </summary>
/// <remarks>
/// The change time is what no program puts back: a file rewritten and restored, its old time put back with it, one moved
/// aside and back, and a directory moved so, each keep it as the one trace of it. A directory's is also moved by each entry
/// made, removed or renamed in it, and its time of last write with it, so a directory whose change time alone is another
/// was itself moved, or had its mode, its owner or what is kept beside it changed.
/// <para>
/// Read by the handle of the directory each is in, held only as it is read, a directory reached from the one above it, so
/// a look costs one step an entry however deep the inputs lie, and leads through no link.
/// </para>
/// </remarks>
internal sealed class EntryStandings
{
    private static readonly IReadOnlyDictionary<string, HeldStanding> NothingListed = new Dictionary<string, HeldStanding>();

    private readonly IFileSystem _fileSystem;
    private readonly Func<string, string> _full;
    private readonly IEqualityComparer<string> _comparer;
    private readonly HashSet<string> _directories;
    private readonly HashSet<string> _names;
    private readonly Dictionary<string, List<string>> _in;
    private readonly List<string> _roots = [];

    /// <summary>Names the entries.</summary>
    /// <param name="fileSystem">Where they are looked at.</param>
    /// <param name="full">Where an entry is, by its name in the tree; the tree's own the empty one.</param>
    /// <param name="comparer">How names in the tree compare.</param>
    /// <param name="directories">Each directory an input lies in or below, by where it is, no link on the way; the tree among them.</param>
    /// <param name="others">Each input, and each link on the way to one, so too.</param>
    public EntryStandings(
        IFileSystem fileSystem,
        Func<string, string> full,
        IEqualityComparer<string> comparer,
        IEnumerable<string> directories,
        IEnumerable<string> others)
    {
        _fileSystem = fileSystem;
        _full = full;
        _comparer = comparer;
        _directories = new HashSet<string>(directories, comparer);
        _in = new Dictionary<string, List<string>>(comparer);
        _names = new HashSet<string>(_directories.Concat(others), comparer);
        Names = [.. _names.Order(StringComparer.Ordinal)];

        foreach (var name in Names)
        {
            // The tree, and a directory above it, which inputs outside it are named from: each is taken as it is.
            if (IsRoot(name))
            {
                _roots.Add(name);
                continue;
            }

            var holder = InputWatch.Holder(name);

            if (!_in.TryGetValue(holder, out var held))
            {
                _in[holder] = held = [];
            }

            held.Add(name);
        }
    }

    /// <summary>Every entry, by its name in the tree, in the order of their spelling.</summary>
    public IReadOnlyList<string> Names { get; }

    /// <summary>Whether <paramref name="name"/> is one of the entries.</summary>
    /// <param name="name">A name in the tree.</param>
    public bool Has(string name) => _names.Contains(name);

    /// <summary>Whether <paramref name="name"/> is one of the directories.</summary>
    /// <param name="name">A name in the tree.</param>
    public bool IsDirectory(string name) => _directories.Contains(name);

    /// <summary>Whether <paramref name="name"/> is a directory the others are reached from: the tree, or one above it.</summary>
    /// <param name="name">An entry's name in the tree.</param>
    public static bool IsRoot(string name) => name.Length == 0 || name == ".." || name.EndsWith("/..", StringComparison.Ordinal);

    /// <summary>When the entry <paramref name="name"/> last changed, looked at alone; null where nothing is there, or that cannot be told.</summary>
    /// <param name="name">An entry's name in the tree.</param>
    public DateTime? ChangedAt(string name)
    {
        // The directory it is reached from: the tree, or the one above the tree that its name begins at.
        var root = _full(string.Join('/', name.Split('/').TakeWhile(part => part == "..")));

        try
        {
            if (IsRoot(name))
            {
                using var itself = _fileSystem.Hold(root, root, make: false);

                return itself.Standing().Changed;
            }

            using var holder = _fileSystem.Hold(root, _full(InputWatch.Holder(name)), make: false);

            return holder.StandingOf(name[(name.LastIndexOf('/') + 1)..])?.Changed;
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex) || ex is ArgumentException)
        {
            return null;
        }
    }

    /// <summary>
    /// How each entry stands now. One whose directory is not there, is no directory or could not be held has none: what is
    /// said of that directory says it.
    /// </summary>
    /// <param name="asListed">
    /// Whether an entry is to be taken as the listing of its directory says it stands, asked by its name in the tree: then
    /// no file so taken is opened, where the system lists that (<see cref="HeldDirectory.ListsStandings"/>), and a directory
    /// costs one listing. A listing can say how a file stood before, so this is for a look that others are held to, never for
    /// the one that says nothing happened. Null where each entry is asked itself.
    /// </param>
    public IReadOnlyDictionary<string, EntryLook> Look(Func<string, HeldStanding, bool>? asListed = null)
    {
        var looks = new Dictionary<string, EntryLook>(Names.Count, _comparer);
        var way = new Stack<(HeldDirectory Directory, List<string>.Enumerator Left, IReadOnlyDictionary<string, HeldStanding> Listed)>();

        try
        {
            foreach (var root in _roots)
            {
                Enter(root, () => _fileSystem.Hold(_full(root), _full(root), make: false), () => null);

                while (way.TryPop(out var at))
                {
                    if (!at.Left.MoveNext())
                    {
                        at.Directory.Dispose();
                        continue;
                    }

                    way.Push(at);

                    var name = at.Left.Current;
                    var last = name[(name.LastIndexOf('/') + 1)..];
                    var held = at.Directory;

                    if (at.Listed.TryGetValue(last, out var listed) && asListed!(name, listed))
                    {
                        looks[name] = new EntryLook(listed, Told: true);
                        continue;
                    }

                    if (!Told(name, () => held.StandingOf(last)) || !_directories.Contains(name) || looks[name].Standing is not { Directory: true, Link: false })
                    {
                        continue;
                    }

                    Enter(name, () => held.Below(last, make: false), () => looks[name].Standing);
                }
            }

            return looks;
        }
        finally
        {
            foreach (var (directory, _, _) in way)
            {
                directory.Dispose();
            }
        }

        // Holds a directory, to read what is in it; one that cannot be is not told of, nor is anything in it.
        void Enter(string name, Func<HeldDirectory> hold, Func<HeldStanding?> standing)
        {
            HeldDirectory? held = null;

            if (!Told(
                    name,
                    () =>
                    {
                        held = hold();

                        return standing() ?? held.Standing();
                    }))
            {
                held?.Dispose();
            }
            else if (_in.TryGetValue(name, out var children))
            {
                way.Push((held!, children.GetEnumerator(), Listed(held!, children)));
            }
            else
            {
                held!.Dispose();
            }
        }

        // How each file of a directory stands as its listing says, by the exact name it has there: an input spelt otherwise is
        // asked itself, as are all where the directory cannot be listed. None where every entry looked at in it is a directory.
        IReadOnlyDictionary<string, HeldStanding> Listed(HeldDirectory held, List<string> children)
        {
            if (asListed is null || !held.ListsStandings || children.TrueForAll(_directories.Contains))
            {
                return NothingListed;
            }

            try
            {
                return held.Entries()
                    .Where(entry => entry is { Told: true, Standing.Regular: true })
                    .ToDictionary(entry => entry.Name, entry => entry.Standing!, StringComparer.Ordinal);
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                return NothingListed;
            }
        }

        bool Told(string name, Func<HeldStanding?> look)
        {
            try
            {
                looks[name] = new EntryLook(look(), Told: true);
                return true;
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex) || ex is ArgumentException)
            {
                looks[name] = new EntryLook(null, Told: false);
                return false;
            }
        }
    }
}

/// <summary>What one look at an entry said.</summary>
/// <param name="Standing">How it stands itself; null where nothing is there, or that could not be told.</param>
/// <param name="Told">Whether it could be looked at.</param>
internal readonly record struct EntryLook(HeldStanding? Standing, bool Told);
