using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Results;

namespace DssHarness.Core.Repository;

/// <summary>The ignore file of a tree's runs directory (<see cref="HarnessLayout.RunsIgnoreFile"/>): the one writer of it, for whatever keeps a record there.</summary>
internal static class RunRecordsIgnore
{
    /// <summary>
    /// Makes the tree's runs directory ignore itself, before a run writes into it.
    /// </summary>
    /// <exception cref="HarnessException">
    /// The file could not be written: in the code of a file failure the harness met (<see cref="HarnessExit.FileFailed"/>),
    /// naming it, the end of the run.
    /// </exception>
    /// <remarks>
    /// Whatever the tree's own .gitignore says; see <see cref="HarnessLayout.RunsIgnoreFile"/>. Written
    /// through the rule every file a run decides by is written through, so a runs directory nobody can
    /// write ends the run here in that code, naming it, as the claim below would end it.
    /// </remarks>
    public static void Keep(IFileSystem fileSystem, HarnessLayout layout)
    {
        var ignore = layout.RunsIgnoreFile;

        if (fileSystem.FileExists(ignore))
        {
            return;
        }

        MachineWideFile.Written(
            $"The runs directory's own ignore file '{ignore}'",
            "Until it can be, a run's records would show in git status and be committed with the tree.",
            () =>
            {
                fileSystem.CreateDirectory(layout.RunsDirectory);
                fileSystem.WriteAllTextAtomic(ignore, HarnessLayout.SelfIgnoreRule, CancellationToken.None);
            });
    }
}
