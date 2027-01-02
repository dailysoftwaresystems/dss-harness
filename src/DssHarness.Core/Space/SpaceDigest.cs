using System.Globalization;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Output;

namespace DssHarness.Core.Space;

/// <summary>One line of a listing as it is read: an item, or the smaller ones of one kind that stand alike, together.</summary>
/// <param name="Choices">What it is of, one or more; a person who chooses the line chooses all of them.</param>
/// <param name="Bytes">What they hold together, one inside another counted once.</param>
public sealed record SpaceLine(IReadOnlyList<SpaceChoice> Choices, long Bytes)
{
    /// <summary>Whether it is of several.</summary>
    public bool Together => Choices.Count > 1;

    /// <summary>How each of them stands.</summary>
    public SpaceStanding Standing => Choices[0].Item.Standing;
}

/// <summary>
/// A listing as it is read, by a person and by an agent alike: the largest items first, each by itself, and the smaller ones summed,
/// a line a kind, for a machine may hold ten thousand. Nothing is left out: the lines' items together are the listing's.
/// </summary>
public static class SpaceDigest
{
    /// <summary>How many of the largest stand by themselves.</summary>
    public const int Largest = 30;

    /// <summary>The lines of what may go, and those of what something holds, each the largest first.</summary>
    /// <param name="choices">Every item.</param>
    /// <param name="bytesOf">What items hold together, one inside another counted once.</param>
    public static (IReadOnlyList<SpaceLine> Free, IReadOnlyList<SpaceLine> Held) Of(IReadOnlyList<SpaceChoice> choices, Func<IEnumerable<SpaceChoice>, long> bytesOf)
    {
        ArgumentNullException.ThrowIfNull(choices);
        ArgumentNullException.ThrowIfNull(bytesOf);

        return (Lines(choices.Where(choice => choice.Item.Standing != SpaceStanding.InUse), bytesOf), Lines(choices.Where(choice => choice.Item.Standing == SpaceStanding.InUse), bytesOf));
    }

    /// <summary>The parts of <paramref name="all"/> a person is shown: each of the largest, and the others as one part.</summary>
    /// <typeparam name="T">What they are.</typeparam>
    /// <param name="all">All of them, the largest first.</param>
    public static IReadOnlyList<IReadOnlyList<T>> Parts<T>(IReadOnlyList<T> all)
    {
        ArgumentNullException.ThrowIfNull(all);

        // One more by itself says more than a line that sums one.
        return all.Count <= Largest + 1 ? [.. all.Select(one => (IReadOnlyList<T>)[one])] : [.. all.Take(Largest).Select(one => (IReadOnlyList<T>)[one]), [.. all.Skip(Largest)]];
    }

    /// <summary>What a line is, as it is said.</summary>
    /// <param name="line">The line.</param>
    public static string What(SpaceLine line)
    {
        ArgumentNullException.ThrowIfNull(line);

        var item = line.Choices[0].Item;

        return line.Together
            ? $"{ReportText.Counted(line.Choices.Count, "smaller item")} of kind {item.Kind}, the largest {Size(item)}"
            : $"{FreeDiskReports.Placed(line.Choices[0].Host, item.Path)} - {item.What}: {item.Why}";
    }

    /// <summary>An item's size as it is said.</summary>
    /// <param name="item">The item.</param>
    public static string Size(SpaceItem item)
    {
        ArgumentNullException.ThrowIfNull(item);

        // A whole repository that cannot be chosen is not weighed (CheckoutsSpace.RepositoryAsync); any other without a size could not be read.
        return item.Bytes is { } bytes ? DiskSpace.Size(bytes) : item is { Kind: SpaceKind.Repository, Standing: SpaceStanding.InUse } ? "not measured" : "not known";
    }

    /// <summary>One line, its number first where it may be chosen.</summary>
    /// <param name="line">The line.</param>
    /// <param name="number">Its number; none for what is in use.</param>
    public static string Said(SpaceLine line, int? number)
    {
        ArgumentNullException.ThrowIfNull(line);

        var item = line.Choices[0].Item;
        var used = line.Together ? string.Empty : item.LastUsedUtc is { } when ? SpaceRules.Day(when) : "not known";

        return $"  {number?.ToString(CultureInfo.InvariantCulture) ?? "-",4}  {(line.Together ? DiskSpace.Size(line.Bytes) : Size(item)),12}  {used,-10}  {FreeDiskReports.Standing(item),-11}  {What(line)}";
    }

    private static IReadOnlyList<SpaceLine> Lines(IEnumerable<SpaceChoice> choices, Func<IEnumerable<SpaceChoice>, long> bytesOf)
    {
        // One whose size is not known stands among the first, for it may be the largest - but not where it cannot be chosen.
        var ordered = choices.OrderByDescending(choice => choice.Item.Bytes ?? (choice.Item.Standing == SpaceStanding.InUse ? 0 : long.MaxValue)).ThenBy(choice => choice.Item.Path, StringComparer.Ordinal).ToList();
        var parts = Parts(ordered);
        var smaller = parts.Count > 0 && parts[^1].Count > 1 ? parts[^1] : [];

        return
        [
            .. parts.Where(part => part.Count == 1).Select(part => new SpaceLine(part, part[0].Item.Bytes ?? 0)),
            .. smaller.GroupBy(choice => (choice.Item.Kind, choice.Item.Standing)).Select(group => new SpaceLine([.. group], bytesOf(group))).OrderByDescending(line => line.Bytes),
        ];
    }
}
