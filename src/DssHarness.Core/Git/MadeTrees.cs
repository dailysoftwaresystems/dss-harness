using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;

namespace DssHarness.Core.Git;

/// <summary>
/// The tool's own record of each tree it made for work to run in - an agent's repository, a copy the engine keeps - so any process of the account tells one by what no
/// work can write: a file for each tree in the account's isolation directory, which no isolated launch is given to write (<see cref="GitWorkRecords"/>) - work that runs without the isolation may write there as it may write all the user's - named by the tree's place.
/// One file each, so a making writes one and a question looks at one, however many trees there are.
/// </summary>
/// <param name="fileSystem">Keeps the files.</param>
/// <param name="directory">Where they are kept.</param>
internal sealed class MadeTrees(IFileSystem fileSystem, string directory)
{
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
            fileSystem.WriteAllTextAtomic(file, $"{tree}\n{lender}\n", CancellationToken.None);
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
            throw KnownCauses.OfADirectory(unlooked, why => $"Whether the tool made the tree at '{tree}' could not be told, for its record '{file}' could not be looked at: {why}");
        }
    }

    /// <summary>Takes the record of the tree at <paramref name="tree"/> out, once the tree is gone.</summary>
    /// <param name="tree">Its root, as the system names it.</param>
    public void Remove(string tree)
    {
        using var whole = PhaseIsolation.Leave();

        try
        {
            FileHolds.RemoveRecord(fileSystem, FileOf(tree));
        }
        catch (Exception kept) when (KnownCauses.FileFailure(kept))
        {
            // One left names a place with no tree: a later one made there is asked with the tool's own settings, which costs it a mirror and nothing else.
        }
    }

    /// <summary>Takes out the record of each tree that is gone, in one pass over them, as a launch starts: a tree taken away by a person, or with the directory it stood in, had none to do it.</summary>
    public void Sweep()
    {
        using var whole = PhaseIsolation.Leave();

        try
        {
            foreach (var file in fileSystem.KindOf(directory) == PathKind.Directory ? fileSystem.EnumerateFiles(directory, recursive: false).ToList() : [])
            {
                // One that cannot be looked at stands.
                if (fileSystem.ReadAllText(file).Split('\n') is [{ Length: > 0 } tree, ..] && !fileSystem.StandsAtNameOrUnlooked(tree))
                {
                    fileSystem.DeleteFile(file);
                }
            }
        }
        catch (Exception kept) when (KnownCauses.FileFailure(kept))
        {
            // Left for the next launch's pass.
        }
    }

    private string FileOf(string tree)
    {
        var place = Path.TrimEndingDirectorySeparator(tree);

        // One name for one place, as the system compares names (PathCase.Compared).
        return Path.Combine(directory, FileContentHash.OfText(PathCase.Compared == StringComparison.Ordinal ? place : place.ToUpperInvariant()));
    }
}
