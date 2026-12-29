using System.Text;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;

namespace DssHarness.Core.Worktrees;

/// <summary>
/// Whether an agent's repository of its own stands as it was made: no ref of its own, and HEAD on the commit the main checkout's
/// record of its base keeps (<see cref="WorktreeKeepalive.BaseRef"/>). No commit is then its own but one HEAD was moved off
/// (<see cref="LeftCommits"/>), and git need not walk its history to count none. Read from the files git itself reads both from,
/// as they stand at the moment asked and never kept: whatever they do not tell - a ref of its own, refs packed or kept in another
/// form, a worktree of it, a file that cannot be read - is git's to answer.
/// </summary>
internal static class KeptHead
{
    /// <summary>Whether the repository at <paramref name="path"/> stands so.</summary>
    /// <param name="gitClient">Asks where the main checkout keeps its objects, once a session (<see cref="AgentRepositoryMark.ObjectsOfAsync"/>).</param>
    /// <param name="fileSystem">Reads the files, no link followed in the agent's repository.</param>
    /// <param name="mainCheckoutRoot">The main checkout.</param>
    /// <param name="path">The agent's repository.</param>
    /// <param name="head">The commit its HEAD named as its status was told; null where it named none.</param>
    /// <param name="cancellationToken">Stops git.</param>
    /// <exception cref="HarnessException">git could not say where the main checkout keeps its objects.</exception>
    public static async Task<bool> StandsAsync(IGitClient gitClient, IFileSystem fileSystem, string mainCheckoutRoot, string path, string? head, CancellationToken cancellationToken)
    {
        if (head is null || AgentRepositoryMark.OfMet(fileSystem, path) is not { Agent.Length: > 0 } mark)
        {
            return false;
        }

        var objects = await AgentRepositoryMark.ObjectsOfAsync(gitClient, fileSystem, mainCheckoutRoot, cancellationToken).ConfigureAwait(false);

        if (!mark.IsMadeFrom(fileSystem, path, mainCheckoutRoot, objects))
        {
            return false;
        }

        try
        {
            using (var git = GitDirectoryFiles.Held(fileSystem, path, Path.Combine(path, GitFile.Name, "HEAD"), workWrites: _ => true))
            {
                if (!Holds(git, "HEAD") || KeepsRefs(git))
                {
                    return false;
                }
            }

            var kept = Path.Combine([Path.GetDirectoryName(objects)!, .. WorktreeKeepalive.BaseRef(mark.Agent).Split('/')]);
            using var record = GitDirectoryFiles.Held(fileSystem, mainCheckoutRoot, kept, workWrites: _ => false);

            return Holds(record, Path.GetFileName(kept));
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return false;
        }

        // A name that leads to another ref, or to none, holds no commit.
        bool Holds(HeldDirectory directory, string name)
        {
            if (directory.KindOf(name) is not PathKind.File)
            {
                return false;
            }

            using var read = new StreamReader(directory.OpenRead(name), Encoding.UTF8);

            return string.Equals(read.ReadToEnd().TrimEnd(), head, StringComparison.Ordinal);
        }
    }

    /// <summary>Whether the git directory <paramref name="git"/> holds a ref below <c>refs/</c>, or keeps refs, or worktrees with a HEAD of their own, elsewhere in it. A step each entry.</summary>
    private static bool KeepsRefs(HeldDirectory git)
    {
        if (git.KindOf("packed-refs") is not PathKind.None || git.KindOf("reftable") is not PathKind.None || git.KindOf("worktrees") is not PathKind.None)
        {
            return true;
        }

        if (git.KindOf("refs") is not PathKind.Directory)
        {
            return true;
        }

        var below = new Stack<HeldDirectory>();
        below.Push(git.Below("refs", make: false));

        try
        {
            while (below.TryPop(out var directory))
            {
                using (directory)
                {
                    foreach (var entry in directory.Entries())
                    {
                        Work.Step();

                        if (entry.Kind is not PathKind.Directory)
                        {
                            return true;
                        }

                        below.Push(directory.Below(entry, make: false));
                    }
                }
            }

            return false;
        }
        finally
        {
            foreach (var directory in below)
            {
                directory.Dispose();
            }
        }
    }
}
