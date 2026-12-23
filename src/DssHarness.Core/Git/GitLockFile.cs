using System.Security.Cryptography;
using System.Text;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Output;
using DssHarness.Core.Results;

namespace DssHarness.Core.Git;

/// <summary>
/// The one way the tool writes a file of a git directory that git guards with <c>&lt;file&gt;.lock</c> and whose bytes the
/// tool made - the index a sync builds (<see cref="GitClient.IndexExactlyAsync"/>) and the record of where history stops a
/// take writes; what git wrote in a tree mirror is carried back by a rule of its own (remarks) - by git's own
/// lock protocol, through the file's directory held, never by the path alone (<see cref="GitDirectoryFiles"/>): what is to
/// stand there made first beside it, as its staging (<see cref="StagingSuffix"/>); what the staging is and holds recorded
/// (<see cref="TakenSuffix"/>); the staging renamed to the lock where none is there - a git that holds it, or may, is never
/// written past, nor writes past this - and the lock renamed over the file, or the file removed under it and the lock let
/// go; the record removed last. A write ended between the two renames - its process killed where it stood - leaves a lock
/// provably its own, which the next write lets go (<see cref="LetGoOwnLeft"/>); every other lock stays a git's.
/// </summary>
/// <remarks>
/// No wait is in it: like every write through a held directory, a rename another program's hold refuses is refused at
/// once, said, and what the write took let go - so nothing in it waits on a stop, and a write is never ended part way but
/// by its process ending, which the record answers for.
/// <para>
/// A file git wrote in a tree mirror is carried back to the git directory by the same protocol under a rule of its own,
/// never this one (<see cref="FileSystem.TreeMirror"/>'s carry-back of git's files): it puts the very inode git wrote,
/// linked from the mirror as the lock, proven the tool's by the mirror's journal rather than by a record here, weighs it
/// against its baseline under the lock, and says a step it cannot carry, never refusing.
/// </para>
/// </remarks>
internal static class GitLockFile
{
    /// <summary>
    /// What the staging of a file is called after it, beside it: nothing else writes a file of this name, so one a stopped
    /// write left, and a lock git took on it, are this tool's own.
    /// </summary>
    public const string StagingSuffix = ".harness-sync";

    /// <summary>
    /// What the record a write leaves beside the file while its staging is git's lock is called after the staging: what the
    /// staging is and what it holds, written before it is renamed to the lock and removed once the lock is renamed over the
    /// file or let go - so a lock that is that very file, holding those very bytes, is one of this tool's own that a write
    /// ended between the two renames left, and no other git's.
    /// </summary>
    private const string TakenSuffix = ".taken";

    /// <summary>
    /// Lets go the lock on the file <paramref name="name"/> of <paramref name="held"/> that a write of this tool's own left
    /// between renaming its staging to the lock and the lock over the file, where its record is there: only a lock that is
    /// the very file the record names, holding the very bytes it records - one no other git made, since git makes its lock a
    /// new file - and the record itself. A lock of any other git's stays as it is.
    /// </summary>
    /// <param name="held">The file's directory, held.</param>
    /// <param name="name">The file's name in it.</param>
    /// <exception cref="IOException">The lock or the record could not be read or removed.</exception>
    public static void LetGoOwnLeft(HeldDirectory held, string name)
    {
        ArgumentNullException.ThrowIfNull(held);

        var taken = name + StagingSuffix + TakenSuffix;
        var locked = name + ".lock";

        if (held.KindOf(taken) is not PathKind.File)
        {
            return;
        }

        string[] record;

        using (var read = new StreamReader(held.OpenRead(taken), Encoding.ASCII))
        {
            record = read.ReadToEnd().Split('\n');
        }

        if (record is [{ Length: > 0 } identity, { Length: > 0 } digest, ""]
            && held.KindOf(locked) is PathKind.File
            && held.IdentityOf(locked) is { } lockIdentity
            && string.Equals(Convert.ToHexString(lockIdentity), identity, StringComparison.Ordinal)
            && string.Equals(DigestOf(held, locked), digest, StringComparison.Ordinal))
        {
            held.DeleteFile(locked);
        }

        held.DeleteFile(taken);
    }

    /// <summary>
    /// Puts what the staging beside <paramref name="path"/> holds in its place, or removes it where <paramref name="remove"/>,
    /// by the protocol this type is: its record written, the staging renamed to the lock where none is there, the lock
    /// renamed over the file - or the file removed under it and the lock let go - and the record removed. Where it cannot,
    /// what it took is let go, and what could not be is said with why it failed, never in place of it.
    /// </summary>
    /// <param name="held">The file's directory, held.</param>
    /// <param name="path">The file, whole, as git named it: what the refusals name.</param>
    /// <param name="remove">Whether the file is removed under the lock, rather than replaced by the staging.</param>
    /// <param name="directory">The work tree the file is of, as the refusal of a lock there names it.</param>
    /// <param name="what">What could not be done, as a refusal begins: <c>The index built for 'x' could not replace 'y'</c>.</param>
    /// <param name="whose">Whose lock it is, as the refusal of one there names it: <c>the index's</c>.</param>
    /// <exception cref="HarnessException">
    /// A lock is there - a git's that may still run there - or the file could not be put in place or removed, in
    /// <paramref name="what"/>'s words: a file failure of the harness's own, said through its one owner in its own code
    /// (<see cref="KnownCauses.UnplacedInOtherWords"/>, <see cref="HarnessExit.FileFailed"/>), as a file another program
    /// holds is - never a program the harness ran failing.
    /// </exception>
    public static void Put(HeldDirectory held, string path, bool remove, string directory, string what, string whose)
    {
        ArgumentNullException.ThrowIfNull(held);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        var name = Path.GetFileName(path);
        var staging = name + StagingSuffix;
        var taken = staging + TakenSuffix;
        var locked = name + ".lock";

        try
        {
            var record = Convert.ToHexString(held.IdentityOf(staging) ?? []) + "\n" + DigestOf(held, staging) + "\n";
            held.Write(taken, stream => stream.Write(Encoding.ASCII.GetBytes(record)), durable: true);

            try
            {
                held.Move(staging, held, locked, replace: false);
            }
            catch (IOException taking) when (held.KindOf(locked) is not PathKind.None)
            {
                // Another git's lock, which may still be writing the file: what this write made goes, where it can - a
                // staging and a record left are this tool's own, the next write's to replace and let go.
                _ = GitClient.Discard(() => held.DeleteFile(taken));
                _ = GitClient.Discard(() => held.DeleteFile(staging));

                throw KnownCauses.UnplacedInOtherWords(
                    taking,
                    _ => $"{what}: '{path}.lock' is there - a git that may still run there holds {whose} lock - and git's own protocol "
                        + $"writes nothing past it. Once no git runs in '{directory}', remove '{path}.lock' and run again.");
            }

            try
            {
                if (remove)
                {
                    if (held.KindOf(name) is not PathKind.None)
                    {
                        held.DeleteFile(name);
                    }

                    held.DeleteFile(locked);
                }
                else
                {
                    held.Move(locked, held, name, replace: true);
                }
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                // The lock this write took let go, so no git meets it; where it cannot be, its record stays beside it, and the
                // next write lets it go - said beside why the write failed, never in its place.
                var left = GitClient.Discard(() => held.DeleteFile(locked));

                if (left is null)
                {
                    DiscardRecord(held, taken);
                }

                throw KnownCauses.UnplacedInOtherWords(
                    ex,
                    why => $"{what}: {why}"
                        + (left is null
                            ? string.Empty
                            : $" '{path}.lock', which this write took, could not be let go either ({left}); its record beside it proves it "
                                + "this tool's, and the next write there lets it go."));
            }

            DiscardRecord(held, taken);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            throw KnownCauses.UnplacedInOtherWords(ex, why => $"{what}: {why}");
        }
    }

    /// <summary>
    /// Removes the record <paramref name="taken"/> of <paramref name="held"/> once its lock is gone; one that cannot be is
    /// left, and nothing is said of it: a record whose lock is gone names a file no lock is, proves no lock this tool's, and
    /// the next write lets it go - said, it would read as a write that failed where the file stands as it was to.
    /// </summary>
    private static void DiscardRecord(HeldDirectory held, string taken) => _ = GitClient.Discard(() => held.DeleteFile(taken));

    /// <summary>The SHA-256 of the regular file <paramref name="name"/> of <paramref name="held"/>, in hexadecimal.</summary>
    /// <exception cref="IOException">It is no regular file, or could not be read.</exception>
    private static string DigestOf(HeldDirectory held, string name)
    {
        using var read = held.OpenRead(name);
        return FileContentHash.OfStream(read).ToUpperInvariant();
    }
}
