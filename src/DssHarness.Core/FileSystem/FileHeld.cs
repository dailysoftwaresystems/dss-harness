using DssHarness.Core.Results;

namespace DssHarness.Core.FileSystem;

/// <summary>
/// A file this process could not read because another program's open holds it, and for no other reason
/// (<see cref="FileHolds.HeldWhy"/>): a virus scanner, an indexer, a backup at it for a moment. It passes once that open lets
/// go, so a wait that looks again anyway looks again past it (<see cref="Among"/>), where every other failure to read ends it.
/// </summary>
/// <param name="Path">The file whose read was asked for.</param>
/// <param name="Why">What the system said, naming the file held: the one asked for, or one beside it that is read with it.</param>
public sealed record FileHeld(string Path, string Why)
{
    /// <summary>
    /// The holder as a wait's line names it after <c>held by</c>: which program it is Windows does not say as it refuses a
    /// read, so the file is named, and what the system said of it.
    /// </summary>
    public string Holder => $"another program, so '{Path}' could not be read ({Why.TrimEnd('.')})";

    /// <summary>
    /// What <paramref name="read"/> reads of <paramref name="path"/>, a hold of another program on it raised as a refusal that
    /// says so (<see cref="HarnessException.Held"/>), for a reader of no store whose caller looks again past one; every other
    /// failure as it came.
    /// </summary>
    /// <typeparam name="T">What is read.</typeparam>
    /// <param name="path">The file.</param>
    /// <param name="read">The read.</param>
    public static T Said<T>(string path, Func<T> read)
    {
        ArgumentNullException.ThrowIfNull(read);

        try
        {
            return read();
        }
        catch (Exception met) when (KnownCauses.FileFailure(met) && FileHolds.HeldWhy(met) is not null)
        {
            throw KnownCauses.HeldInOtherWords(met, why => $"'{path}' could not be read: {why}", new FileHeld(path, FileHolds.HeldWhy(met)!));
        }
    }

    /// <summary>
    /// The file held, where that is all <paramref name="raised"/> says: the one failure, or each of several raised together
    /// (<see cref="KnownCauses.EachKept"/>), a read of a file another program holds - the first of them, one hold being
    /// enough to look again for. Null where anything else is among them, which no hold's end changes.
    /// </summary>
    /// <param name="raised">What a look raised.</param>
    public static FileHeld? Among(Exception raised)
    {
        ArgumentNullException.ThrowIfNull(raised);

        FileHeld? first = null;

        foreach (var met in KnownCauses.EachKept(raised))
        {
            if (met is not HarnessException { Held: { } held })
            {
                return null;
            }

            first ??= held;
        }

        return first;
    }
}
