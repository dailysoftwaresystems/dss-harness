using System.Globalization;
using DssHarness.Core.Codebase;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Repository;
using DssHarness.Core.Testing.Affected;

namespace DssHarness.Core.Mutations;

/// <summary>One file an arm changes: the bytes the tree holds, and what the arm's texts make of them.</summary>
/// <param name="Site">The file, relative to the tree's root as the registry spells it.</param>
/// <param name="Pristine">What the tree holds.</param>
/// <param name="Edited">What the arm makes of it.</param>
public sealed record ArmFile(string Site, byte[] Pristine, byte[] Edited);

/// <summary>
/// An arm's change of a tree, made in memory and asked of the codebase graph as a work item's changes are asked of it: the
/// one owner of both for whoever selects tests by an arm - <c>prove-affected-tests</c>, which then runs them, and a test
/// that holds a registry's rows to what the selection of each arm holds, which runs none.
/// </summary>
public static class ArmChange
{
    /// <summary>
    /// Each file <paramref name="arm"/> changes, as <paramref name="tree"/> holds it and as the arm's texts make it - every
    /// text of a file replaced together (<see cref="SiteEdit.ApplyAll"/>), each looked for as the tree holds the file and
    /// standing there exactly once - or why it cannot be made there. Nothing is written.
    /// </summary>
    /// <param name="fileSystem">Reads the tree.</param>
    /// <param name="tree">The tree's root: the sites and the texts the registry cites are read below it.</param>
    /// <param name="arm">The arm.</param>
    public static (IReadOnlyList<ArmFile> Files, string? Why) Made(IFileSystem fileSystem, string tree, MutationArm arm)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentException.ThrowIfNullOrWhiteSpace(tree);
        ArgumentNullException.ThrowIfNull(arm);

        var made = new List<ArmFile>(arm.Sites.Count);

        foreach (var site in arm.Sites)
        {
            var path = TreeRegistryFiles.In(tree, site.Site);

            if (!fileSystem.IsFileOrUnlooked(path))
            {
                return ([], $"its site '{site.Site}' is no file there");
            }

            var pristine = fileSystem.ReadAllBytes(path);
            var texts = site.Texts
                .Select(text => (
                    Before: SiteEdit.Text(fileSystem.ReadAllBytes(TreeRegistryFiles.In(tree, text.Before))),
                    After: SiteEdit.Text(fileSystem.ReadAllBytes(TreeRegistryFiles.In(tree, text.After)))))
                .ToList();
            var edits = SiteEdit.ApplyAll(pristine, texts);
            var wrong = edits.Texts
                .Select((edit, at) => (Edit: edit, Text: site.Texts[at]))
                .Where(one => one.Edit.Occurrences != 1 || one.Edit.ChangesNothing)
                .ToList();

            if (edits.Edited is not { } edited || wrong.Count > 0)
            {
                return ([], wrong is [var first, ..]
                    ? first.Edit.Occurrences != 1
                        ? new TextCount(first.Text.Before, site.Site, first.Edit.Occurrences).Said
                        : $"the text in '{first.Text.Before}' is what replaces it"
                    : $"its texts in '{site.Site}' share a byte of it");
            }

            made.Add(new ArmFile(site.Site, pristine, edited));
        }

        return (made, null);
    }

    /// <summary>
    /// The ask of an arm's change, as a work item's test step asks of its item's: both sides of each file kept in
    /// <paramref name="sides"/> and asked of the graph of the tree of <paramref name="request"/>, its view, or the base
    /// where it names no worktree, as any change given by its sides is (<see cref="SidesAffected"/>).
    /// The arm is the item: its instance and its name are the arm's id. The tree may hold either side of each file: what
    /// was before is told by the sides, whatever the tree holds of them.
    /// </summary>
    /// <param name="graphs">The one graph service every graph is read and written by.</param>
    /// <param name="fileSystem">Writes the sides.</param>
    /// <param name="request">The tree, the graph it is kept in, and why.</param>
    /// <param name="arm">The arm's id.</param>
    /// <param name="files">Each file the arm changes (<see cref="Made"/>).</param>
    /// <param name="sides">The directory both sides of each file are kept in, a pair a file in order.</param>
    /// <param name="programs">Whether a leg of the repository starts programs (<see cref="AffectedRunners.StartPrograms"/>), so the files one may be made of are asked too.</param>
    /// <param name="cancellationToken">Stops the sync, the compare and the reads.</param>
    public static async Task<AffectedAsk> AskAsync(
        ICodebaseGraphService graphs,
        IFileSystem fileSystem,
        CodebaseGraphSync request,
        string arm,
        IReadOnlyList<ArmFile> files,
        string sides,
        bool programs,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(graphs);
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(arm);
        ArgumentNullException.ThrowIfNull(files);
        ArgumentException.ThrowIfNullOrWhiteSpace(sides);

        var told = new List<CodeFileSides>(files.Count);

        fileSystem.CreateDirectory(sides);

        for (var at = 0; at < files.Count; at++)
        {
            var file = files[at];
            var was = Path.Combine(sides, $"{at.ToString(CultureInfo.InvariantCulture)}.before");
            var made = Path.Combine(sides, $"{at.ToString(CultureInfo.InvariantCulture)}.after");

            await fileSystem.WriteAllBytesAtomicAsync(was, file.Pristine, cancellationToken).ConfigureAwait(false);
            await fileSystem.WriteAllBytesAtomicAsync(made, file.Edited, cancellationToken).ConfigureAwait(false);

            told.Add(new CodeFileSides(
                PathPatterns.Normalize(file.Site),
                new CodeFileSide.Bytes(was, FileContentHash.Of(file.Pristine)),
                new CodeFileSide.Bytes(made, FileContentHash.Of(file.Edited))));
        }

        return await SidesAffected.AskAsync(graphs, request, arm, arm, told, [], programs, _ => Task.FromResult<IReadOnlyList<Build.FileBefore>>([.. files.Select(file => Build.FileBefore.Of(PathPatterns.Normalize(file.Site), file.Pristine))]), cancellationToken).ConfigureAwait(false);
    }
}
