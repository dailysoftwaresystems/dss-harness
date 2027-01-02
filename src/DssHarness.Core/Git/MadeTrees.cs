using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;

namespace DssHarness.Core.Git;

/// <summary>
/// The tool's own record of each tree it made for work to run in - an agent's repository, a copy the engine keeps - so any process of the account tells one by what no
/// work can write: a file for each tree in the account's isolation directory, which no isolated launch is given to write (<see cref="GitWorkRecords"/>) - work that runs without the isolation may write there as it may write all the user's - named by the tree's place.
/// One file each, so a making writes one and a question looks at one, however many trees there are. Each is on the disk before what it tells of is done, for a power cut may keep what one volume holds and lose
/// what another does: the note of a deletion before anything of the tree goes, and gone only once the tree is gone on its own volume.
/// </summary>
/// <param name="fileSystem">Keeps the files.</param>
/// <param name="directory">Where they are kept.</param>
/// <param name="native">Tells a tree's directory from every other, and puts what changed in a directory on the disk; the system's where null.</param>
/// <param name="inAnothers">Whether this process runs inside an isolation that is not this tool's (<see cref="HeldTrees.InAnothers"/>); as the system says where null.</param>
internal sealed class MadeTrees(IFileSystem fileSystem, string directory, IHeldNative? native = null, Func<bool>? inAnothers = null)
{
    private readonly IHeldNative _native = native ?? HeldDirectory.SystemNative;
    private readonly Func<bool> _inAnothers = inAnothers ?? HeldTrees.InAnothers;

    /// <summary>The directory's name, in the account's isolation directory.</summary>
    public const string DirectoryName = "made-trees";

    /// <summary>Records the tree at <paramref name="tree"/>, before anything runs in it.</summary>
    /// <param name="tree">Its root, as the system names it.</param>
    /// <param name="lender">The git directory of the repository whose objects it borrows, whole.</param>
    /// <exception cref="HarnessException">The file could not be written: a tree no later process would tell is not made.</exception>
    public void Add(string tree, string lender)
    {
        using var whole = PhaseIsolation.Leave();
        var file = FileOf(tree);

        MachineWideFile.Written($"The record of the tree made at '{tree}', '{file}'", "The tree is not used until it can be written.", () =>
        {
            fileSystem.CreateDirectory(directory);
            fileSystem.WriteOnDisk(file, stream => stream.Write(WholeFiles.BytesOf($"{tree}\n{lender}\n")), CancellationToken.None);
        });
    }

    /// <summary>The git directory whose objects the tree at <paramref name="tree"/> borrows, where the tool made it; null where it made none there.</summary>
    /// <param name="tree">Its root, as the system names it.</param>
    /// <exception cref="HarnessException">The record could not be looked at, and so whether it is one is not known.</exception>
    public string? LenderOf(string tree)
    {
        using var whole = PhaseIsolation.Leave();
        var file = FileOf(tree);

        try
        {
            return fileSystem.KindOf(file) == PathKind.None ? null : fileSystem.ReadAllText(file).Split('\n') is [_, { Length: > 0 } lender, ..] ? lender : string.Empty;
        }
        catch (Exception unlooked) when (KnownCauses.FileFailure(unlooked))
        {
            throw KnownCauses.OfADirectory(unlooked, why => HeldTrees.Closed($"Whether the tool made the tree at '{tree}' could not be told, for its record '{file}' could not be looked at: {ReportText.Sentence(why)}", unlooked, _inAnothers));
        }
    }

    /// <summary>What a record says after its first two lines once the tree's deletion began.</summary>
    private const string Deleting = "deleting";

    /// <summary>
    /// Notes in the tree's record that its deletion begins, every check of it passed, on the disk before anything of the tree goes: whoever finds the tree half gone then finishes it from this, for git
    /// tells nothing of what is left (<see cref="DeletionBegan"/>). A build that knows no such note reads the record as before.
    /// </summary>
    /// <param name="tree">Its root, as the system names it.</param>
    /// <param name="main">The main checkout it is a tree of.</param>
    /// <param name="address">Its address there.</param>
    /// <returns>Whether it is noted: never of a directory its volume does not tell from another made at its place since, which that note would delete unchecked.</returns>
    /// <exception cref="HarnessException">The note could not be written, the directory not looked at, or the record there not read: nothing of the tree is to go.</exception>
    public bool DeletionBegins(string tree, string main, string address)
    {
        using var whole = PhaseIsolation.Leave();
        var file = FileOf(tree);
        string? note = null;

        MachineWideFile.Written($"The note that the tree at '{tree}' is being deleted, '{file}'", "Nothing of the tree is removed until it can be.", () =>
        {
            if ((note = NoteOf(tree, main, address)) is null)
            {
                return;
            }

            var record = $"{tree}\n{LenderOf(tree)}\n";
            fileSystem.CreateDirectory(directory);
            fileSystem.WriteOnDisk(file, stream => stream.Write(WholeFiles.BytesOf(record + note)), CancellationToken.None);

            try
            {
                _native.EntriesSynced(directory);
            }
            catch
            {
                // In its place, and not known to be on the disk: nothing of the tree goes, so nothing is to say it does.
                fileSystem.WriteOnDisk(file, stream => stream.Write(WholeFiles.BytesOf(record)), CancellationToken.None);
                throw;
            }
        });

        return note is not null;
    }

    /// <summary>
    /// Whether the deletion of the very directory at <paramref name="tree"/>, as the tree <paramref name="address"/> of <paramref name="main"/>, began and was not finished: noted for that place, that
    /// checkout and that address, and for that directory, told from any other made at its place since.
    /// </summary>
    /// <param name="tree">Its root, as the system names it.</param>
    /// <param name="main">The main checkout.</param>
    /// <param name="address">Its address there.</param>
    /// <exception cref="HarnessException">The record, or the directory, could not be looked at, and so whether it is one is not known.</exception>
    public bool DeletionBegan(string tree, string main, string address)
    {
        using var whole = PhaseIsolation.Leave();
        var file = FileOf(tree);
        string? text = null;

        try
        {
            return fileSystem.KindOf(file) != PathKind.None
                && (text = fileSystem.ReadAllText(file)) is not null
                && text.Contains($"\n{Deleting}\n", StringComparison.Ordinal)
                && fileSystem.KindAtName(tree) == PathKind.Directory
                && text.StartsWith($"{tree}\n", PathCase.Compared)
                && NoteOf(tree, main, address) is { } note
                && text.EndsWith($"\n{note}", PathCase.Compared);
        }
        catch (Exception gone) when (gone is FileNotFoundException or DirectoryNotFoundException)
        {
            // Finished as it was asked.
            return false;
        }
        catch (Exception unlooked) when (KnownCauses.FileFailure(unlooked))
        {
            // The record is in the account's folder, which another tool's isolation closes; the tree is not.
            throw KnownCauses.OfADirectory(unlooked, why => text is null
                ? HeldTrees.Closed($"Whether the deletion of the tree at '{tree}' has begun could not be told, for its record '{file}' could not be looked at: {ReportText.Sentence(why)}", unlooked, _inAnothers)
                : $"Whether the deletion of the tree at '{tree}' has begun could not be told, for the tree could not be looked at: {ReportText.Sentence(why)}");
        }
    }

    /// <summary>The note of the deletion of the directory that stands at <paramref name="tree"/> now; null where nothing tells it from another at its place.</summary>
    private string? NoteOf(string tree, string main, string address)
    {
        var place = Path.TrimEndingDirectorySeparator(tree);
        using var above = HeldDirectory.Hold(_native, Path.GetDirectoryName(place)!, Path.GetDirectoryName(place)!, make: false);

        return above.IdentityOf(Path.GetFileName(place)) is { } itself ? $"{Deleting}\n{main}\n{address}\n{Convert.ToHexString(itself)}\n" : null;
    }

    /// <summary>Takes the record of the tree at <paramref name="tree"/> out, once the tree is gone, a note of its deletion with it.</summary>
    /// <param name="tree">Its root, as the system names it.</param>
    public void Remove(string tree)
    {
        using var whole = PhaseIsolation.Leave();

        try
        {
            var file = FileOf(tree);

            if (fileSystem.KindOf(file) != PathKind.None)
            {
                GoneOnDisk(tree, fileSystem.ReadAllText(file));
                FileHolds.RemoveRecord(fileSystem, file);
            }
        }
        catch (Exception kept) when (KnownCauses.FileFailure(kept))
        {
            // One left names a place with no tree: a later one made there is asked with the tool's own settings, which costs it a mirror and nothing else.
        }
    }

    /// <summary>
    /// Takes out the record of each tree that is gone, in one pass over them, as a launch starts: a tree a person took away had none to do it. Gone is one whose place could be looked at and holds
    /// nothing (<see cref="Gone"/>); a tree on a drive that is not there now is not, and its record stands for the day it is back.
    /// </summary>
    public void Sweep()
    {
        using var whole = PhaseIsolation.Leave();

        try
        {
            foreach (var file in fileSystem.KindOf(directory) == PathKind.Directory ? fileSystem.EnumerateFiles(directory, recursive: false).ToList() : [])
            {
                if (fileSystem.ReadAllText(file) is var text && text.Split('\n') is [{ Length: > 0 } tree, { Length: > 0 } lender, ..] && Gone(tree, lender))
                {
                    GoneOnDisk(tree, text);
                    fileSystem.DeleteFile(file);
                }
            }
        }
        catch (Exception kept) when (KnownCauses.FileFailure(kept))
        {
            // Left for the next launch's pass.
        }
    }

    /// <summary>
    /// Whether the tree at <paramref name="tree"/> is gone, and not merely out of reach: nothing stands at its name, the repository it borrows from does stand, and so does the directory
    /// that held the tree, or the tree was below that repository's checkout. What cannot be looked at stands. A tree on a volume mounted at a directory inside the checkout, or directly at a
    /// mount point that stands empty, is taken for gone while the volume is away, and is told by its own mark once it is back; the record of one whose checkout is gone stays.
    /// </summary>
    private bool Gone(string tree, string lender)
        => !fileSystem.StandsAtNameOrUnlooked(tree)
            && fileSystem.KindAtNameOrUnlooked(lender) is PathKind.Directory
            && ((Path.GetDirectoryName(lender) is { } checkout && PathContainment.IsBelow(checkout, tree, PathCase.Compared))
                || (Path.GetDirectoryName(tree) is { } held && fileSystem.KindAtNameOrUnlooked(held) is PathKind.Directory));

    /// <summary>
    /// Has the going of a tree whose record <paramref name="text"/> notes its deletion on the disk before that note goes: a power cut after it would else bring part of the tree back, on a volume that had not yet written
    /// it, with nothing left to finish it by.
    /// </summary>
    /// <exception cref="IOException">It could not be, and the record stands, for the next pass.</exception>
    private void GoneOnDisk(string tree, string text)
    {
        if (!text.Contains($"\n{Deleting}\n", StringComparison.Ordinal))
        {
            return;
        }

        // The nearest directory still there above it: one it stood in may have gone after it.
        var above = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(tree));

        while (above is not null && fileSystem.KindOf(above) != PathKind.Directory)
        {
            above = Path.GetDirectoryName(above);
        }

        if (above is not null)
        {
            _native.EntriesSynced(above);
        }
    }

    private string FileOf(string tree)
    {
        var place = Path.TrimEndingDirectorySeparator(tree);

        // One name for one place, as the system compares names (PathCase.Compared).
        return Path.Combine(directory, FileContentHash.OfText(PathCase.Compared == StringComparison.Ordinal ? place : place.ToUpperInvariant()));
    }
}
