using System.Text;

using DssHarness.Core.FileSystem;
using DssHarness.Core.Waiting;

namespace DssHarness.Core.Git;

/// <summary>
/// The one making of a repository at a place whose <c>.git</c> stands already, holding what the tool keeps there or what a making cut off left:
/// git makes it in a new directory beside the place, and what git made is moved in beside what stands. Never by an init in place: where the
/// tree around it is one an isolated agent works over, a directory with a <c>.git</c> is the root of a repository, which no git of the tool's makes again
/// (<see cref="GitMirrors"/>).
/// </summary>
internal static class RepositoryBeside
{
    /// <summary>What the directory beside is for, so each making of one place finds by its name what one cut off left (<see cref="TemporaryBeside.For(string, ReadOnlySpan{byte})"/>).</summary>
    private static readonly byte[] Making = Encoding.ASCII.GetBytes("a repository");

    /// <summary>The directory git makes the repository of <paramref name="path"/> in, there only while it is made.</summary>
    /// <param name="path">The repository's root.</param>
    internal static string PlaceOf(string path) => TemporaryBeside.For(Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)), Making);

    /// <summary>Removes what a making of <paramref name="path"/> left beside it that ended once the repository was whole and before that directory was removed; one look where there is none.</summary>
    /// <param name="files">Removes it.</param>
    /// <param name="within">The directory it is held from, above <paramref name="path"/>; the one that holds it where null.</param>
    /// <param name="path">The repository's root.</param>
    /// <param name="cancellationToken">Stops the wait for a holder.</param>
    public static void Clear(IFileSystem files, string? within, string path, CancellationToken cancellationToken)
    {
        if (PlaceOf(path) is var at && files.KindOf(at) != PathKind.None)
        {
            FileHolds.DeleteDirectory(files, within ?? HolderOf(path), at, Waits.Told, TimeProvider.System, cancellationToken);
        }
    }

    /// <summary>The directory that holds <paramref name="path"/>, whatever separators end it.</summary>
    private static string HolderOf(string path) => Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)))!;

    /// <summary>
    /// Has git make a repository by <paramref name="arguments"/> in a new directory beside <paramref name="path"/>, and moves what it made into the
    /// <c>.git</c> of <paramref name="path"/>, its HEAD last, so one cut off part way is none git reads and is made again. A scanner's or an indexer's
    /// hold of what was just made is waited for (<see cref="FileHolds.Move"/>), and no link is followed.
    /// </summary>
    /// <param name="git">Makes it.</param>
    /// <param name="files">Moves it.</param>
    /// <param name="within">The directory the moves are held from, above <paramref name="path"/>; the one that holds it where null.</param>
    /// <param name="path">The repository's root, whose <c>.git</c> is a directory.</param>
    /// <param name="arguments">The <c>git init</c>, with no directory named.</param>
    /// <param name="fills">Whether what stands there is kept and only what is missing moved in, as git's own init over it does; else anything standing where git made something is a failure.</param>
    /// <param name="cancellationToken">Stops git, and the waits.</param>
    /// <returns>What git answered; nothing is moved where it failed.</returns>
    /// <exception cref="IOException">The directory beside could not be made or removed, or what git made could not be moved.</exception>
    public static async Task<GitCommandResult> MakeAsync(
        IGitClient git,
        IFileSystem files,
        string? within,
        string path,
        IReadOnlyList<string> arguments,
        bool fills,
        CancellationToken cancellationToken)
    {
        var place = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        var at = PlaceOf(place);
        var anchor = within ?? HolderOf(path);

        FileHolds.DeleteDirectory(files, anchor, at, Waits.Told, TimeProvider.System, cancellationToken);

        // Work may have made the place, and what stands there was then born with its access list: closed before anything is moved in beside it.
        UnfollowedFiles.CloseToContainers(files, anchor, place, below: false, cancellationToken);
        UnfollowedFiles.CloseToContainers(files, anchor, Path.Combine(place, GitFile.Name), below: true, cancellationToken);
        UnfollowedFiles.CreateDirectory(files, anchor, at);

        try
        {
            var made = await git.MakeRepositoryAsync(at, arguments, cancellationToken).ConfigureAwait(false);

            if (made.Succeeded)
            {
                MoveIn(Path.Combine(at, GitFile.Name), Path.Combine(place, GitFile.Name));
            }

            return made;
        }
        finally
        {
            FileHolds.DeleteDirectory(files, anchor, at, Waits.Told, TimeProvider.System, cancellationToken);
        }

        void MoveIn(string from, string to)
        {
            foreach (var name in files.EnumerateNames(from).OrderBy(name => name == "HEAD").ToList())
            {
                var (source, destination) = (Path.Combine(from, name), Path.Combine(to, name));
                var stands = fills ? files.KindOf(destination) : PathKind.None;

                if (stands == PathKind.None)
                {
                    FileHolds.Move(files, anchor, source, destination, Waits.Told, TimeProvider.System, cancellationToken);
                }
                else if (stands == PathKind.Directory && files.KindOf(source) == PathKind.Directory)
                {
                    MoveIn(source, destination);
                }
            }
        }
    }
}
