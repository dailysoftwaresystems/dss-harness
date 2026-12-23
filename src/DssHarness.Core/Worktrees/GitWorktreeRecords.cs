using System.Runtime.ExceptionServices;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;

namespace DssHarness.Core.Worktrees;

/// <summary>
/// git's records of its worktrees as one reading of them found each, looked up by the path of a worktree: the directory its
/// record is kept in, the first read where two name one path. A record that could not be read or followed is another's fault
/// until none names the path asked: then the first of them that could be the record of it (<see cref="Untold"/>) is raised as
/// it came, in its own words and code.
/// </summary>
/// <param name="comparison">How this platform compares paths.</param>
internal sealed class GitWorktreeRecords(StringComparison comparison)
{
    private readonly Dictionary<string, string> _at = new(StringComparer.FromComparison(comparison));
    private readonly Dictionary<string, (int Order, Exception Why)> _untoldAt = new(StringComparer.FromComparison(comparison));
    private readonly Dictionary<string, (int Order, Exception Why)> _untoldNamed = new(StringComparer.FromComparison(comparison));
    private (int Order, Exception Why)? _untoldAnywhere;
    private int _untold;

    /// <summary>Takes <paramref name="record"/> as the record of the worktree at <paramref name="path"/>.</summary>
    /// <param name="path">A path its worktree has: as the record names it, or where that leads.</param>
    /// <param name="record">The record's directory.</param>
    public void Add(string path, string record) => _at.TryAdd(PathContainment.Whole(path), record);

    /// <summary>
    /// Takes <paramref name="record"/> as one that could not be read or followed, under each path it could be the record of.
    /// One that names a place, <paramref name="spelt"/>, could only where a reading of that text is the path: git records a
    /// worktree by its path with every link followed, so a way that cannot be followed is another place's unless it is spelt
    /// as this one is. One that could not be read at all names none, and git's own list leaves it out: it could be the path's
    /// only where git would name a worktree made there so - the last name of the path, with a number after it where that name
    /// was taken (builtin/worktree.c, <c>add_worktree</c>).
    /// </summary>
    /// <param name="record">The record's directory.</param>
    /// <param name="spelt">The worktree's directory as the record spells it; <see langword="null"/> where it could not be read.</param>
    /// <param name="why">What was met.</param>
    public void Untold(string record, string? spelt, Exception why)
    {
        var met = (Order: _untold++, Why: why);

        if (spelt is null)
        {
            // Under its own name, and under each that is left as the number after it is taken off, a digit at a time: a path's
            // last name may end in digits of its own, so which of them are the number cannot be told.
            var id = Path.GetFileName(record);
            var length = id.Length;

            _untoldNamed.TryAdd(id, met);

            while (length > 1 && char.IsAsciiDigit(id[length - 1]))
            {
                _untoldNamed.TryAdd(id[..--length], met);
            }

            return;
        }

        if (PlatformPaths.Readings(spelt, OperatingSystem.IsWindows(), directory: true) is not { } readings)
        {
            _untoldAnywhere ??= met;
            return;
        }

        foreach (var reading in readings)
        {
            _untoldAt.TryAdd(PathContainment.Whole(reading), met);
        }
    }

    /// <summary>The directory of the record of the worktree at <paramref name="worktreePath"/>, or <see langword="null"/> where none is.</summary>
    /// <param name="worktreePath">The worktree's path, its links followed.</param>
    /// <exception cref="Exception">None names the path, and one that could not be read or followed could be the record of it: as it came.</exception>
    public string? Of(string worktreePath)
    {
        var whole = PathContainment.Whole(worktreePath);

        if (_at.TryGetValue(whole, out var record))
        {
            return record;
        }

        var first = _untoldAnywhere;

        Earlier(_untoldAt, whole);
        Earlier(_untoldNamed, Path.GetFileName(whole));

        if (first is { } met)
        {
            ExceptionDispatchInfo.Throw(met.Why);
        }

        return null;

        // The one met before what was found so far, where one is kept under the key.
        void Earlier(Dictionary<string, (int Order, Exception Why)> untold, string key)
        {
            if (untold.TryGetValue(key, out var could) && (first is not { } found || could.Order < found.Order))
            {
                first = could;
            }
        }
    }
}
