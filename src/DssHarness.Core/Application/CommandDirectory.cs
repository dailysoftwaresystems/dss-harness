using DssHarness.Core.FileSystem;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;

namespace DssHarness.Core.Application;

/// <summary>
/// What resolving the directory a command acts on answered: the directory, absolute and there, or the problem with
/// what was asked - one of the two, never both and never neither, by construction: made only by its two factories
/// (<see cref="Of"/>, <see cref="Unresolved"/>), each of which takes the one it answers.
/// </summary>
public sealed record ResolvedDirectory
{
    private ResolvedDirectory(string? directory, DirectoryUnresolved? problem)
    {
        Directory = directory;
        Problem = problem;
    }

    /// <summary>The directory to act on; <see langword="null"/> where the answer is a problem.</summary>
    public string? Directory { get; }

    /// <summary>Why the directory cannot be acted on, and the code that ends the command; <see langword="null"/> where it can.</summary>
    public DirectoryUnresolved? Problem { get; }

    /// <summary>Whether the directory can be acted on.</summary>
    [System.Diagnostics.CodeAnalysis.MemberNotNullWhen(true, nameof(Directory))]
    [System.Diagnostics.CodeAnalysis.MemberNotNullWhen(false, nameof(Problem))]
    public bool Holds => Directory is not null;

    /// <summary>The directory, absolute and there, to act on.</summary>
    /// <param name="directory">The directory.</param>
    public static ResolvedDirectory Of(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);

        return new(directory, null);
    }

    /// <summary>Why the directory asked for cannot be acted on, in the code that ends the command.</summary>
    /// <param name="problem">The problem.</param>
    public static ResolvedDirectory Unresolved(DirectoryUnresolved problem)
    {
        ArgumentNullException.ThrowIfNull(problem);

        return new(null, problem);
    }
}

/// <summary>
/// Why the directory a command acts on could not be resolved, and the code the command ends in, as its owner gave it -
/// never coded again here, and never one without the other: a usage error (<see cref="HarnessExit.UsageError"/>) where
/// what was asked is no directory there or no path - a name the system takes no file by among them - a file failure the
/// harness met (<see cref="HarnessExit.FileFailed"/>) where the directory, or the current directory, could not be looked at
/// or read (<see cref="KnownCauses.Unwalked(Exception, int, Func{string, string})"/>, <see cref="KnownCauses.UnplacedInOtherWords"/>),
/// and a refusal (<see cref="HarnessExit.Refused"/>) where a place on its way could not be seen past
/// (<see cref="KnownCauses.Meaning"/>) - never said not to exist.
/// </summary>
/// <param name="Message">Why it could not be resolved.</param>
/// <param name="Code">The code the command ends in.</param>
public sealed record DirectoryUnresolved(string Message, int Code)
{
    /// <summary>The problem a raised end comes to, in its own words and code.</summary>
    /// <param name="raised">What its owner raised.</param>
    internal static DirectoryUnresolved Of(HarnessException raised) => new(raised.Message, raised.ExitCode);
}

/// <summary>
/// The directory a command acts on: the one it was asked for, or the current directory where it was asked for none.
/// </summary>
public static class CommandDirectory
{
    /// <summary>
    /// Resolves <paramref name="requested"/> to an absolute path and confirms it exists, a directory that could not be looked
    /// at told from one that is not there (<see cref="LookedFiles.IsDirectory"/>), each problem in the code its one owner
    /// gives (<see cref="DirectoryUnresolved"/>).
    /// </summary>
    /// <param name="requested">The directory as it was asked for; <see langword="null"/> where the command was given none.</param>
    /// <param name="current">
    /// Reads the process's current directory, which stands in where none was asked for and makes a relative one whole:
    /// asked only then, never where the directory asked for is whole already, so a shell standing in a directory since
    /// removed - whose current directory Linux and macOS cannot read - can still name another.
    /// </param>
    /// <param name="fileSystem">Says whether the directory is there.</param>
    /// <remarks>
    /// Done once, before a command's body runs. Without the existence check, the first service to start a child
    /// process in a missing directory fails with an error that names the wrong cause, and a relative path would reach
    /// every message as a fragment rather than the directory the user meant.
    /// </remarks>
    public static ResolvedDirectory Resolve(string? requested, Func<string> current, IFileSystem fileSystem)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(fileSystem);

        // A directory asked for blank names none. Made whole against the current directory it would name that one, and
        // the command would act on a tree nobody asked for, where it has always been refused.
        if (requested is not null && string.IsNullOrWhiteSpace(requested))
        {
            return ResolvedDirectory.Unresolved(new($"'{requested}' is not a usable directory path: it names no directory.", HarnessExit.UsageError));
        }

        string? here = null;

        if (requested is null || !Path.IsPathFullyQualified(requested))
        {
            here = CurrentDirectory.Read(current, "--directory", out var unread);

            if (here is null)
            {
                return ResolvedDirectory.Unresolved(DirectoryUnresolved.Of(unread!));
            }
        }

        var given = requested ?? here!;

        try
        {
            // Relative against the current directory it was handed, not the process's own: the reader of that
            // directory is the seam, and what it answers is what "here" means here.
            var directory = here is null ? Path.GetFullPath(given) : Path.GetFullPath(given, here);

            if (fileSystem.IsDirectory(directory, out var unlooked))
            {
                return ResolvedDirectory.Of(directory);
            }

            // One the disk would not let be looked at may be there - under a parent this user may not search: never said
            // not to exist, ending in the code of what kept it.
            return ResolvedDirectory.Unresolved(unlooked is null
                ? new($"Directory '{directory}' does not exist.", HarnessExit.UsageError)
                : DirectoryUnresolved.Of(KnownCauses.Unwalked(unlooked, HarnessExit.UsageError, why => $"Directory '{directory}' could not be looked at: {why}")));
        }
        catch (ArgumentException ex)
        {
            // Text no path of this platform can hold: the command line's, as the one owner of a path given says it.
            return ResolvedDirectory.Unresolved(DirectoryUnresolved.Of(KnownCauses.Unwalked(ex, HarnessExit.UsageError, why => $"'{given}' is not a usable directory path: {why}")));
        }
        catch (UntoldPathException untold)
        {
            // A link on its way whose end cannot be told past a place: refused naming it, as every such place is, and answered
            // as a problem so the command stops as for any other - holding what it was asked to write on every exit.
            var meaning = KnownCauses.Meaning(untold);

            return ResolvedDirectory.Unresolved(new(meaning.Message, meaning.ExitCode));
        }
    }
}
