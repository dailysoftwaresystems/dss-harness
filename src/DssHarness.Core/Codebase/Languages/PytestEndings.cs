namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// What the runs of pytest of one configuration that ended without an answer say of its others, so none is started that would end the same. A <c>conftest.py</c> that does not load ends each run of a file at or below its folder,
/// and an option pytest does not know each of them all. Any other words of a run whose usage was wrong may be of what it was asked - a hook of a folder's <c>conftest.py</c> says them too, a file that is gone - so they are of another
/// only once two runs ended with them, one of them below no <c>conftest.py</c> but those both were below - else each may have said them by its own - and that one is below each of those, where one that answered was not.
/// </summary>
/// <param name="hasConftest">Whether a folder, by its path from the root, holds a <c>conftest.py</c>.</param>
internal sealed class PytestEndings(Func<string, bool> hasConftest)
{
    /// <summary>Why, by the folder of what ended a run.</summary>
    private readonly Dictionary<string, string> _below = new(StringComparer.Ordinal);

    /// <summary>
    /// The words that may be of one run alone, each with how many ended with them, the folders of each <c>conftest.py</c> every one of them was below, and whether one was below no other. Taken out as they are found to be of others
    /// (<see cref="_common"/>), so what is said again elsewhere is learnt there anew.
    /// </summary>
    private readonly Dictionary<string, (int Times, HashSet<string> Folders, bool Alone)> _words = new(StringComparer.Ordinal);

    /// <summary>The words that are of each run below every one of some folders, with those, by the longest of them; by the root where there is none. A run looks at those of a folder above it alone, whatever others ended with.</summary>
    private readonly Dictionary<string, List<(string Why, HashSet<string> Folders)>> _common = new(StringComparer.Ordinal);

    /// <summary>The folders of each <c>conftest.py</c> a run that answered was below; null where none answered.</summary>
    private HashSet<string>? _answered;

    /// <summary>Why a run over <paramref name="files"/> would end; null where nothing says it would. A step a file and a folder above it, and one for each folder that may have ended others.</summary>
    /// <param name="files">The files it is asked of, by their paths from the root.</param>
    public string? Of(IReadOnlyList<string> files)
    {
        if (_below.Count == 0 && _common.Count == 0)
        {
            return null;
        }

        var above = Above(files);

        foreach (var folder in Work.Each(above))
        {
            if (_below.TryGetValue(folder, out var why))
            {
                return why;
            }
        }

        foreach (var folder in Work.Each(above))
        {
            if (!_common.TryGetValue(folder, out var held))
            {
                continue;
            }

            // One that answered below each of them has none of them say the words, nor the configuration.
            held.RemoveAll(words => _answered is not null && Work.Each(words.Folders).All(_answered.Contains));

            foreach (var (why, folders) in Work.Each(held))
            {
                if (Work.Each(folders).All(above.Contains))
                {
                    return why;
                }
            }
        }

        return null;
    }

    /// <summary>A run over <paramref name="files"/> answered.</summary>
    /// <param name="files">The files it was asked of.</param>
    public void Answered(IReadOnlyList<string> files) => (_answered ??= new(StringComparer.Ordinal)).UnionWith(Above(files).Where(hasConftest));

    /// <summary>A run over <paramref name="files"/> ended without an answer.</summary>
    /// <param name="files">The files it was asked of.</param>
    /// <param name="why">Why, in its words.</param>
    /// <param name="folder">The folder below which every run ends so, empty for all of the configuration's; null where that is not known.</param>
    /// <param name="usage">Whether it ended as one used wrongly does, before it read a file of tests.</param>
    public void Ended(IReadOnlyList<string> files, string why, string? folder, bool usage)
    {
        if (folder is not null)
        {
            _below.TryAdd(folder, why);
        }
        else if (usage)
        {
            var own = Above(files).Where(hasConftest).ToHashSet(StringComparer.Ordinal);
            var (times, folders, alone) = _words.GetValueOrDefault(why, (0, own, false));
            var shared = Work.Each(own).Where(folders.Contains).ToHashSet(StringComparer.Ordinal);
            alone = shared.Count == own.Count || (alone && shared.Count == folders.Count);

            if (times == 0 || !alone)
            {
                _words[why] = (times + 1, shared, alone);
                return;
            }

            _words.Remove(why);
            var by = Work.Each(shared).Aggregate(string.Empty, (longest, one) => one.Length > longest.Length ? one : longest);

            if (!_common.TryGetValue(by, out var held))
            {
                _common[by] = held = [];
            }

            held.Add((why, shared));
        }
    }

    /// <summary>Each folder above a file of <paramref name="files"/>, the root's, empty, among them.</summary>
    private static HashSet<string> Above(IReadOnlyList<string> files)
    {
        var above = new HashSet<string>(StringComparer.Ordinal);

        foreach (var file in Work.Each(files))
        {
            for (var folder = file; folder.Length > 0;)
            {
                Work.Step();
                folder = folder.LastIndexOf('/') is var at and >= 0 ? folder[..at] : string.Empty;

                if (!above.Add(folder))
                {
                    break;
                }
            }
        }

        return above;
    }
}
