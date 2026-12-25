using DssHarness.Core.FileSystem;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// A file a workflow's definition names - a prompt, a schema, a pull request's body - held to one rule wherever it is
/// read: spelt as a path inside the workflow's own directory, kept there once every link along it is followed, and there.
/// What a reviewer reads there is what the workflow runs, as an action's files are to its own directory. The definition's
/// check reads each file's problem here, and a run the text of one it needs as it runs. A workflow resolved from a remote
/// source keeps its files in a cache of the workflow cache's shape - for a run, the copy it keeps of the remote workflows
/// it began with (<see cref="OfRun"/>) - and they are read there under the same rule, their blobs hashed again as they are.
/// </summary>
/// <param name="fileSystem">Follows links and reads the files.</param>
/// <param name="pathComparison">How this machine compares paths.</param>
/// <param name="cache">
/// Where a remote workflow's files are read: a run's own copy of the remote workflows it began with; null where the reader
/// serves a definition whose workflows are local only.
/// </param>
/// <param name="planned">Whether a file, every link along its path followed, is one about to be written, which is taken as there; null where none is.</param>
public sealed class WorkflowNamedFiles(IFileSystem fileSystem, StringComparison pathComparison, WorkflowCache? cache = null, Func<string, bool>? planned = null)
{
    /// <summary>Where a remote workflow's files are read; null where none is read here.</summary>
    private readonly WorkflowCache? _cache = cache;

    /// <summary>
    /// The reader a run reads its files by as it runs: the repository's own for a local workflow, and for a remote one the
    /// copy the run keeps of the remote workflows it began with (<see cref="OrchestratorLayout.RemoteWorkflowsDirectory"/>),
    /// never the user's workflow cache, which a pruning may change while the run goes on.
    /// </summary>
    /// <param name="fileSystem">Follows links and reads the files.</param>
    /// <param name="pathComparison">How this machine compares paths.</param>
    /// <param name="run">The run.</param>
    public static WorkflowNamedFiles OfRun(IFileSystem fileSystem, StringComparison pathComparison, OrchestratorLayout run)
    {
        ArgumentNullException.ThrowIfNull(run);

        return new WorkflowNamedFiles(fileSystem, pathComparison, WorkflowCache.OfRun(fileSystem, run));
    }
    /// <summary>The workflow's directory, every link along it followed, as a file it names is held to it.</summary>
    /// <param name="layout">The repository's layout.</param>
    /// <param name="name">The workflow.</param>
    public string Directory(HarnessLayout layout, string name)
    {
        ArgumentNullException.ThrowIfNull(layout);

        return Path.TrimEndingDirectorySeparator(fileSystem.ResolveLinks(Path.GetFullPath(layout.WorkflowDirectory(name))));
    }

    /// <summary>
    /// The one problem with one file the definition names: that it is spelt as a path inside the workflow's own directory,
    /// that it stays there once every link along it is followed, and that it is there; null where it is. A walk or a look
    /// the disk would not give is no problem of the definition's: raised, in the code of a file failure the harness met
    /// (<see cref="KnownCauses.UnwalkedProblem"/>).
    /// </summary>
    /// <param name="named">The file, as the definition names it.</param>
    /// <param name="directory">The workflow's directory, every link along it followed (<see cref="Directory"/>).</param>
    /// <param name="name">The workflow.</param>
    /// <param name="what">What names the file, as a problem says it.</param>
    /// <param name="path">The file with every link along it followed, where it could be resolved.</param>
    /// <exception cref="UntoldPathException">Where the file leads met a place the walk could not see past: raised, naming the place.</exception>
    /// <exception cref="HarnessException">Its walk or its look met a file failure: in that failure's code (<see cref="HarnessExit.FileFailed"/>).</exception>
    public string? Problem(string named, string directory, string name, Said what, out string path)
        => Problem(named, directory, name, what, out path, out _);

    /// <summary>
    /// <see cref="Problem(string, string, string, Said, out string)"/>, saying beside it whether the one problem is
    /// that the file is not there - looked for, inside the workflow's directory, and not found - never where it could not
    /// be looked at.
    /// </summary>
    /// <param name="named">The file, as the definition names it.</param>
    /// <param name="directory">The workflow's directory, every link along it followed (<see cref="Directory"/>).</param>
    /// <param name="name">The workflow.</param>
    /// <param name="what">What names the file, as a problem says it.</param>
    /// <param name="path">The file with every link along it followed, where it could be resolved.</param>
    /// <param name="missing">Whether the problem is that the file is not there.</param>
    private string? Problem(string named, string directory, string name, Said what, out string path, out bool missing)
    {
        ArgumentNullException.ThrowIfNull(named);
        ArgumentNullException.ThrowIfNull(directory);

        path = string.Empty;
        missing = false;
        var relative = $"{HarnessLayout.WorkflowDirectoryRelative(name)}/";

        // Rooted by every platform's rules, as an action's path is: a drive written on Linux would otherwise read as a
        // directory's name, and a definition would mean two things on two machines.
        if (PlatformPaths.IsRootedOnAnyPlatform(named))
        {
            return $"'{named}', {what}, is an absolute path; every file a workflow names is relative to '{relative}', as an action's are to its own directory";
        }

        if (named.Split('/', '\\').Any(segment => segment is ".." or "." or ""))
        {
            return $"'{named}', {what}, does not name a file inside the workflow's directory; every file a workflow names is relative to '{relative}', without '.', '..' or an empty part, as an action's are to its own directory";
        }

        try
        {
            path = fileSystem.ResolveLinks(Path.GetFullPath(Path.Combine(directory, named)));
        }
        catch (Exception exception) when (KnownCauses.FileFailure(exception) || exception is ArgumentException)
        {
            // Links that lead round to themselves, or a path this platform cannot express: nothing can say which file the
            // definition names, and that is its problem; any other failure of the walk is a file failure the harness met,
            // raised in its own code. An untold place - a link that could not be read or followed among them - never comes
            // here: FileFailure lets it through, raised naming the place.
            return KnownCauses.UnwalkedProblem(exception, why => $"'{named}', {what}, could not be resolved inside '{directory}': {why}");
        }

        if (!PathContainment.IsStrictlyInside(directory, path, pathComparison))
        {
            return $"'{named}', {what}, leads to '{path}', which is outside '{directory}'; every file a workflow names is relative to '{relative}', as an action's are to its own directory";
        }

        if (planned?.Invoke(path) == true || fileSystem.IsFile(path, out var unlooked))
        {
            return null;
        }

        missing = unlooked is null;

        return unlooked is null
            ? $"'{named}', {what}, is not at '{relative}{PathPatterns.Slashed(named)}'; write it there, beside the definition that names it"
            : KnownCauses.UnwalkedProblem(unlooked, why => $"'{named}', {what}, could not be looked at: {why.TrimEnd('.')}");
    }

    /// <summary>
    /// The text of a file the definition names, as a run reads it where it needs it, held to <see cref="Problem(string, string, string, Said, out string)"/>'s rule.
    /// </summary>
    /// <param name="layout">The repository's layout.</param>
    /// <param name="name">The workflow.</param>
    /// <param name="named">The file, as the definition names it.</param>
    /// <param name="what">What names the file, as a refusal says it.</param>
    /// <exception cref="HarnessException">
    /// It breaks the rule (<see cref="HarnessExit.ConfigInvalid"/>), saying why; or could not be looked at or read, a file
    /// failure the harness met (<see cref="HarnessExit.FileFailed"/>), as a record or a blob of the cache a remote workflow is
    /// read from that the disk would not give is; or, for a remote workflow, a record of the cache's own does not read as it
    /// writes it (<see cref="WorkflowCache.FailedExit"/>).
    /// </exception>
    public string ReadText(HarnessLayout layout, string name, string named, string what)
        => Read(layout, name, named, what, missingIsNone: false)!;

    /// <summary>
    /// The text of a file the workflow may hold and owes none of, as a run reads it where it needs it: null where it is
    /// not there - looked for inside the workflow's directory and not found - and held to
    /// <see cref="Problem(string, string, string, Said, out string)"/>'s rule otherwise, so a file that could not be
    /// looked at or read is never taken for one that is not there.
    /// </summary>
    /// <param name="layout">The repository's layout.</param>
    /// <param name="name">The workflow.</param>
    /// <param name="named">The file, as the workflow's own folder names it.</param>
    /// <param name="what">What names the file, as a refusal says it.</param>
    /// <exception cref="HarnessException">
    /// It breaks the rule but for not being there (<see cref="HarnessExit.ConfigInvalid"/>), saying why; or could not be looked at
    /// or read, a file failure the harness met (<see cref="HarnessExit.FileFailed"/>), as a record or a blob of the cache a remote
    /// workflow is read from that the disk would not give is; or, for a remote workflow, a record of the cache's own does not
    /// read as it writes it (<see cref="WorkflowCache.FailedExit"/>).
    /// </exception>
    public string? ReadTextIfThere(HarnessLayout layout, string name, string named, string what)
        => Read(layout, name, named, what, missingIsNone: true);

    /// <summary>The text of a file the definition names, held to the rule; null where <paramref name="missingIsNone"/> and it is not there.</summary>
    /// <param name="layout">The repository's layout.</param>
    /// <param name="name">The workflow.</param>
    /// <param name="named">The file, as the definition names it.</param>
    /// <param name="what">What names the file, as a refusal says it.</param>
    /// <param name="missingIsNone">Whether a file that is not there answers null rather than a refusal.</param>
    private string? Read(HarnessLayout layout, string name, string named, string what, bool missingIsNone)
    {
        ArgumentNullException.ThrowIfNull(layout);

        if (WorkflowRemote.Is(name))
        {
            // A workflow resolved from a remote source: its files are those of the entry that holds it, read under its
            // own directory in its repository - a workflow a relative use inside a remote one names sits in a directory of
            // that one's entry - hashed again as they are read, and no directory of the repository's own is asked for them.
            if (_cache?.FindNamed(name) is not { } entry || WorkflowRemote.PartsOf(name) is not { } parts)
            {
                return missingIsNone ? null : throw new HarnessException(
                    HarnessExit.ConfigInvalid,
                    $"'{named}', {what}, is of the workflow '{name}', which {(_cache is null ? "no reader of remote workflows is given here" : $"the remote workflows at '{_cache.DirectoryIfNamed}' hold no entry for")}; a run keeps every remote workflow it began with in its own, and the check a resume goes through keeps it again");
            }

            // A blob gone or changed on disk is refused as a file of the workflow's that is not whole, and one that could
            // not be read ends as the cache's own failure - each by WorkflowCache.ReadBytes, naming the blob.
            return _cache.ReadText(entry, $"{parts.Directory}/{PathPatterns.Slashed(named)}")
                ?? (missingIsNone ? null : throw new HarnessException(
                    HarnessExit.ConfigInvalid,
                    $"'{named}', {what}, is not in the workflow '{name}': the commit it was fetched at holds no such file in its directory"));
        }

        string directory;

        try
        {
            directory = Directory(layout, name);
        }
        catch (Exception exception) when (KnownCauses.FileFailure(exception) || exception is ArgumentException)
        {
            // A name no path takes, or links that lead nowhere, are the definition's own fault; any other failure of the
            // walk is a file failure the harness met, in that failure's code.
            string Words(string why) => $"'{named}', {what}, could not be read: the workflow's directory '{layout.WorkflowDirectory(name)}' could not be resolved: {why}";

            throw KnownCauses.Unwalked(exception, HarnessExit.ConfigInvalid, Words);
        }

        if (Problem(named, directory, name, Said.Of(what), out var path, out var missing) is { } problem)
        {
            return missingIsNone && missing ? null : throw new HarnessException(HarnessExit.ConfigInvalid, problem);
        }

        try
        {
            return fileSystem.ReadAllText(path);
        }
        catch (Exception exception) when (KnownCauses.FileFailure(exception))
        {
            throw KnownCauses.UnplacedInOtherWords(exception, why => $"'{named}', {what}, could not be read: {why}");
        }
    }
}
