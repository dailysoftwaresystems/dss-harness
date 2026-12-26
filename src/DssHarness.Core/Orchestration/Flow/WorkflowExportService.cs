using System.Text.Json.Nodes;
using DssHarness.Core.Application;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Json;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>What export-workflow is asked.</summary>
/// <param name="Workflow">
/// The workflow: one config.json declares, or, with <paramref name="Shipped"/>, the one this tool ships; null where
/// <paramref name="From"/> names the workflow, and with it none is given.
/// </param>
/// <param name="To">
/// The folder the workflow's own folder is made in, as it was given: absolute, or relative to the directory the command was
/// typed in.
/// </param>
/// <param name="Shipped">Whether the workflow is the one this tool ships, read from the tool itself rather than from the repository.</param>
/// <param name="From">
/// A remote workflow to vendor into the repository, as a use names it - <c>owner/repo/path/workflow.yml@ref</c> - fetched at
/// its resolved commit with every file of its directory and a note of where it came from, so a team can review it and use it
/// as <c>./</c>; null where a workflow of the repository's own is exported.
/// </param>
public sealed record WorkflowExportRequest(string? Workflow, string To, bool Shipped, string? From = null);

/// <summary>What export-workflow wrote: the typed answer a front end reads, the same the lines say.</summary>
/// <param name="Workflow">The workflow exported: its name, or a vendored one's directory's.</param>
/// <param name="Shipped">Whether it was the one this tool ships.</param>
/// <param name="Destination">The folder made for it, absolute: the folder asked for, and the workflow's name under it.</param>
/// <param name="Files">
/// Each file written, relative to <paramref name="Destination"/> with '/', in the order it was written: every file the
/// definition names, then the definition; for a vendored one, every file of its directory, then the note of where it
/// came from.
/// </param>
/// <param name="Vendored">
/// Where a vendored remote workflow came from: its repository, its ref, and the commit it resolved to - said where that
/// commit is the cache's last resolution standing in, or the ref a branch, which moves.
/// </param>
/// <param name="Cache">
/// The workflow cache's directory, where the remote workflows an export resolves are read from and fetched into - named
/// for every export of a repository's workflow or a remote one; null for the shipped one, which reads none, and where no
/// directory of this user's own can be named.
/// </param>
public sealed record WorkflowExport(string Workflow, bool Shipped, string Destination, IReadOnlyList<string> Files, string? Vendored = null, string? Cache = null);

/// <summary>
/// Copies a workflow - its yml and every file it names - into a folder of its own, so a person or a repository has it to
/// read and make their own version of: one a repository declares, once it holds, or the one this tool ships.
/// </summary>
/// <remarks>
/// The files are the ones the definition names (<see cref="WorkflowFiles.AllUnder"/>), the one list <c>validate-workflow</c>
/// and <c>init</c> read, so a file a repository took out with its step is not exported, and one the definition names is
/// never left behind; a use of a workflow outside the workflow's folder, or of a remote one, is refused, for the folder
/// does not hold it. A declared workflow's files are copied byte for byte and each proved where it lands
/// (<see cref="VerifiedFileCopy"/>); the shipped one's are written as <c>init</c> writes them.
/// </remarks>
public interface IWorkflowExportService : DssHarness.Core.Application.IUseCase
{
    /// <summary>Exports the workflow <paramref name="request"/> names into a folder of its own under the folder it gives.</summary>
    /// <param name="startDirectory">A directory inside the repository, whose configuration declares the workflow; unread where it is the shipped one.</param>
    /// <param name="request">What is exported, and where to.</param>
    /// <param name="cancellationToken">Stops the export, taking back what it wrote.</param>
    /// <returns>Where the workflow was written, and each file.</returns>
    /// <exception cref="HarnessException">
    /// A workflow nobody declared, the shipped one asked for under a name it does not have, no workflow named, a workflow
    /// name or <c>--shipped</c> given beside <c>--from</c>, a <c>--from</c> that names no remote workflow, or no folder to
    /// write to (<see cref="HarnessExit.UsageError"/>); a declared workflow that does not hold
    /// (<see cref="HarnessExit.ConfigInvalid"/>, naming each problem); a workflow that uses one outside its folder or a
    /// remote one, a vendored directory holding a file named as the note, or a folder for it that is there already
    /// (<see cref="HarnessExit.Refused"/>); a folder for it that could not be looked at - looked at before anything is
    /// fetched - or a file that could not be written, in the code of a file failure the harness met
    /// (<see cref="HarnessExit.FileFailed"/>); a folder given relative to a current directory that cannot be read, in the
    /// same code; a remote workflow's fetch that could not run, with its own code
    /// (<see cref="WorkflowRemoteFetcher.ResolveAsync"/>); stopped while it wrote (<see cref="HarnessExit.Cancelled"/>,
    /// where what it wrote could not be taken back; otherwise the cancellation itself). What was written before a failure
    /// is taken back, every folder the export made with it, or the end says why it could not be; a failure after a
    /// remote workflow was fetched names the workflow cache it was fetched into.
    /// </exception>
    Task<WorkflowExport> ExportAsync(string startDirectory, WorkflowExportRequest request, CancellationToken cancellationToken = default);
}

/// <inheritdoc cref="IWorkflowExportService"/>
public sealed class WorkflowExportService(
    IWorkflowValidationService validation,
    IFileSystem fileSystem,
    IProcessContext process,
    IToolIdentityProvider tool,
    DssHarness.Core.Repository.IHarnessContextLoader? contextLoader = null,
    WorkflowRemoteFetcher? remotes = null,
    WorkflowCache? cache = null) : IWorkflowExportService
{
    /// <summary>The command this service reports under.</summary>
    public const string CommandName = "export-workflow";

    /// <summary>The name of the note a vendored remote workflow carries, saying where it came from.</summary>
    public const string VendoredNote = "source.md";

    private readonly IWorkflowValidationService _validation = validation;
    private readonly IFileSystem _fileSystem = fileSystem;
    private readonly IProcessContext _process = process;
    private readonly IToolIdentityProvider _tool = tool;
    private readonly DssHarness.Core.Repository.IHarnessContextLoader? _contextLoader = contextLoader;
    private readonly WorkflowRemoteFetcher? _remotes = remotes;
    private readonly WorkflowCache? _cache = cache;

    /// <inheritdoc/>
    public async Task<WorkflowExport> ExportAsync(
        string startDirectory,
        WorkflowExportRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(startDirectory);
        ArgumentNullException.ThrowIfNull(request);

        if (string.IsNullOrWhiteSpace(request.To))
        {
            throw new HarnessException(HarnessExit.UsageError, "--to names no folder; the workflow is written into a folder of its own under the one it names.");
        }

        if (request.From is { } vendored)
        {
            // The remote workflow --from names is the one exported, into a folder named for its directory: a workflow
            // name or --shipped beside it would name another, and is never passed over in silence.
            if (request.Workflow is not null || request.Shipped)
            {
                throw new HarnessException(
                    HarnessExit.UsageError,
                    $"--from names the workflow it vendors, and it is given with {(request.Workflow is not null ? $"the workflow '{request.Workflow}'" : "--shipped")} as well; "
                        + $"'{ToolPackage.Command} {CommandName} --from <use> --to <dir>' vendors a remote one, and '{ToolPackage.Command} {CommandName} <workflow> --to <dir> [--shipped]' exports one of the repository's or this tool's. Nothing was written.");
            }

            if (WorkflowRemote.Source(vendored) is not { } parsed)
            {
                throw new HarnessException(
                    HarnessExit.UsageError,
                    (string.IsNullOrWhiteSpace(vendored) ? "--from names nothing" : $"'{vendored}' is no remote workflow source")
                        + ": it names a remote workflow as a use does, owner/repo/path/workflow.yml@ref - an owner, a repository, a workflow file's path in it, and a ref after @. Nothing was written.");
            }

            // The folder is looked at before anything is fetched, so a folder that is there refuses with nothing written
            // anywhere - the workflow cache included.
            var folder = parsed.Directory[(parsed.Directory.LastIndexOf('/') + 1)..];
            _ = Unclaimed(DestinationOf(request.To, folder), fetchedInto: null);

            var from = await VendoredAsync(startDirectory, parsed, vendored, cancellationToken).ConfigureAwait(false);

            return await WriteAsync(new WorkflowExportRequest(folder, request.To, Shipped: false, From: vendored), from.Files, from.Said, from.FetchedInto, cancellationToken).ConfigureAwait(false);
        }

        if (string.IsNullOrWhiteSpace(request.Workflow))
        {
            throw new HarnessException(
                HarnessExit.UsageError,
                $"no workflow is named; '{ToolPackage.Command} {CommandName} <workflow> --to <dir> [--shipped]' exports one of the repository's or this tool's, and '{ToolPackage.Command} {CommandName} --from <use> --to <dir>' vendors a remote one. Nothing was written.");
        }

        if (request.Shipped)
        {
            return await WriteAsync(request, Shipped(request.Workflow), vendored: null, fetchedInto: null, cancellationToken).ConfigureAwait(false);
        }

        var (files, fetchedInto) = await DeclaredAsync(startDirectory, request.Workflow, cancellationToken).ConfigureAwait(false);

        return await WriteAsync(request, files, vendored: null, fetchedInto, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// What vendoring a remote workflow read: where it came from, said as one line; its files; and the workflow cache it was
    /// read from or fetched into.
    /// </summary>
    private sealed record Vendored(string Said, IReadOnlyList<(string File, Func<string, Task> Write)> Files, string? FetchedInto);

    /// <summary>
    /// The folder made for the workflow <paramref name="workflow"/>: the folder <paramref name="to"/> names, the workflow's
    /// name under it - the folder made whole from where the command was typed only where it is not whole
    /// (<see cref="CurrentDirectory.Whole"/>).
    /// </summary>
    /// <exception cref="HarnessException">The folder is not whole and the current directory could not be read, in the code its one reader gives; nothing was written.</exception>
    private string DestinationOf(string to, string workflow)
        => Path.Combine(
            CurrentDirectory.Whole(to, () => _process.CurrentDirectory, "--to", out var unread)
                ?? throw KnownCauses.InOtherWords(unread!, static why => $"{why} Nothing was written."),
            workflow);

    /// <summary>
    /// The outermost folder the export makes on the way to <paramref name="destination"/>, once it is told that nothing is
    /// there - a folder of its own, never one that is there, so what is written is the workflow and nothing else, and
    /// nothing a person put there is written over or mixed with it; refused, nothing written to it, where something is
    /// there or it could not be looked at, naming the workflow cache where a remote workflow was fetched into it first.
    /// </summary>
    private string Unclaimed(string destination, string? fetchedInto)
    {
        try
        {
            if (_fileSystem.KindOf(destination) != PathKind.None)
            {
                throw new HarnessException(
                    HarnessExit.Refused,
                    $"'{destination}' is there already; {CommandName} writes a workflow into a folder of its own that it makes, and never into or over one that is there. {NothingWritten(fetchedInto)}");
            }

            return Outermost(destination);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            throw KnownCauses.UnplacedInOtherWords(ex, why => $"'{destination}' could not be looked at: {why} {NothingWritten(fetchedInto)}");
        }
    }

    /// <summary>What a refusal after a fetch says of the workflow cache it was fetched into; nothing where none was.</summary>
    private static string Kept(string? fetchedInto)
        => fetchedInto is null ? string.Empty : $" What was fetched is kept in the workflow cache '{fetchedInto}'.";

    /// <summary>What a refusal that wrote nothing of the workflow says, and of the workflow cache where it fetched into it first.</summary>
    private static string NothingWritten(string? fetchedInto)
        => fetchedInto is null ? "Nothing was written." : $"Nothing of the workflow was written, and what was fetched is kept in the workflow cache '{fetchedInto}'.";

    /// <summary>Writes <paramref name="files"/> into the folder of the workflow's own the request asks for, taking back what a failure leaves.</summary>
    private async Task<WorkflowExport> WriteAsync(WorkflowExportRequest request, IReadOnlyList<(string File, Func<string, Task> Write)> files, string? vendored, string? fetchedInto, CancellationToken cancellationToken)
    {
        var destination = DestinationOf(request.To, request.Workflow!);
        var made = Unclaimed(destination, fetchedInto);
        var written = new List<string>();

        foreach (var (file, write) in files)
        {
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                await write(Path.Combine(destination, file.Replace('/', Path.DirectorySeparatorChar))).ConfigureAwait(false);
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex) || KnownCauses.Stop(ex))
            {
                // Taken back whole, with every folder the export made above it that is still empty: a folder with part
                // of a workflow in it would read as a workflow that names files it does not have, and a folder above it
                // another export has since written into is that export's.
                var left = TakeBack(destination, made);

                var stopped = KnownCauses.Stop(ex);

                if (stopped && left is null)
                {
                    throw;
                }

                var why = stopped ? "the export was stopped" : ex.Message.TrimEnd('.');
                var after = left ?? $"what was written before it was taken back, and '{made}' is not there";

                // In the code its one owner gives what stopped the export: a stop interrupted, a file failure the harness met.
                throw new HarnessException(KnownCauses.CodeOfWhatStopped(ex), $"'{file}' could not be written to '{destination}': {ReportText.Clause(why)}; {after}.{Kept(fetchedInto)}", ex);
            }

            written.Add(file);
        }

        return new WorkflowExport(request.Workflow!, request.Shipped, destination, written, vendored, request.Shipped ? null : _cache?.DirectoryIfNamed);
    }

    /// <summary>
    /// The remote workflow <paramref name="parsed"/> names, fetched at its resolved commit: every file of its directory,
    /// as the resolution read and hashed it, and the note that says where it came from - a team can review what is written
    /// and use it as <c>./</c>.
    /// </summary>
    private async Task<Vendored> VendoredAsync(string startDirectory, WorkflowRemoteSource parsed, string source, CancellationToken cancellationToken)
    {
        if (_contextLoader is null || _remotes is null || _cache is null)
        {
            throw new HarnessException(HarnessExit.Refused, $"'{source}' names a remote workflow, and this export reaches no fetcher for one. Nothing was written.");
        }

        var context = await _contextLoader.LoadAsync(startDirectory, cancellationToken).ConfigureAwait(false);
        WorkflowRemoteResolution resolution;

        try
        {
            resolution = await _remotes.ResolveAsync(parsed, context.Config.WorkflowSources, Environment.GetEnvironmentVariable, recorded: null, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception failed) when (WorkflowResolution.CouldNotRun(failed) && _cache.DirectoryIfNamed is { } kept)
        {
            // A fetch that could not run names the cache, where what it fetched before it stopped is kept - a place it met
            // among it, said as the place's refusal and carried on.
            throw KnownCauses.InOtherWords(failed, said => $"{said.TrimEnd('.')}; {WorkflowValidationService.CacheSaid(kept)}. Nothing was written.");
        }

        var fetchedInto = _cache.DirectoryIfNamed;
        var entry = resolution.Entry;
        var folder = parsed.Directory[(parsed.Directory.LastIndexOf('/') + 1)..];
        var files = new List<(string, Func<string, Task>)>();

        foreach (var file in entry.Files)
        {
            // As the bytes the forge gave, hashed as the resolution read them: a vendored file is the commit's, byte for
            // byte, whatever it holds - a byte order mark, or bytes that are no text at all - and never read from the cache
            // again, which a pruning may have changed since.
            var bytes = resolution.Files.TryGetValue(file.Path, out var read) ? read : throw new HarnessException(
                HarnessExit.Refused,
                $"'{source}' resolved to the commit '{entry.Commit}', whose directory as it was read holds no '{file.Path}'.{Kept(fetchedInto)}");
            var relative = file.Path[entry.Path.Length..].TrimStart('/');

            // The note of where the workflow came from is written beside its files, never over one of them.
            if (string.Equals(relative, VendoredNote, StringComparison.OrdinalIgnoreCase))
            {
                throw new HarnessException(
                    HarnessExit.Refused,
                    $"'{source}' holds a '{relative}' of its own in its directory, the name the note of where a vendored workflow came from is written as; {CommandName} writes that note beside a workflow's files and never over one of them. {NothingWritten(fetchedInto)}");
            }

            files.Add((relative, path =>
            {
                _fileSystem.CreateDirectory(Path.GetDirectoryName(path)!);
                return _fileSystem.WriteAllBytesAtomicAsync(path, bytes, cancellationToken);
            }));
        }

        // How the commit came about, where it is worth a word: the cache's last resolution standing in for a ref that
        // could not be resolved, or a branch, which names another commit tomorrow.
        var how = resolution.FromLastResolved
            ? $", the workflow cache's last resolution of '{parsed.Ref}', standing in where the ref could not be resolved"
            : resolution.Moving ? $", where the branch '{parsed.Ref}' stood then - a branch moves" : string.Empty;
        var said = $"{parsed.Repository}/{parsed.File}@{parsed.Ref} at commit {entry.Commit}{how}";

        files.Add((VendoredNote, path =>
        {
            _fileSystem.CreateDirectory(Path.GetDirectoryName(path)!);
            _fileSystem.WriteAllTextAtomic(
                path,
                $"Vendored from {parsed.Repository}/{parsed.File}@{parsed.Ref}, which resolved to the commit {entry.Commit}{how}, and was fetched on {entry.FetchedAt.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)}.\n"
                    + $"Use it as ./{folder}/{parsed.File[(parsed.File.LastIndexOf('/') + 1)..]} from a workflow of this repository, and take this note away when you have made it your own.\n", cancellationToken);
            return Task.CompletedTask;
        }));

        return new Vendored(said, [.. files], fetchedInto);
    }

    /// <summary>
    /// The outermost folder the export makes on the way to <paramref name="destination"/>: the destination itself where the
    /// folder it is made in is there, else the first of the folders above it that is not - what a failed export takes back,
    /// so no folder it made is left behind.
    /// </summary>
    private string Outermost(string destination)
    {
        var made = destination;

        while (Path.GetDirectoryName(made) is { } parent && _fileSystem.KindOf(parent) == PathKind.None)
        {
            made = parent;
        }

        return made;
    }

    /// <summary>
    /// The files of the declared workflow <paramref name="name"/>, once its check holds, each copied from the directory its
    /// check found it in: what is exported is what was checked - and the workflow cache the check read and fetched into,
    /// where it went to resolve a remote use, which every exit after it names.
    /// </summary>
    private async Task<(IReadOnlyList<(string File, Func<string, Task> Write)> Files, string? FetchedInto)> DeclaredAsync(
        string startDirectory,
        string name,
        CancellationToken cancellationToken)
    {
        var report = await _validation.CheckAsync(startDirectory, name, cancellationToken).ConfigureAwait(false);
        var check = report.Workflows.Single();
        var fetchedInto = check.ResolvedRemote ? report.Cache : null;

        if (check is not { Holds: true, Definition: { } definition, Directory: { } directory })
        {
            var problems = string.Join(Environment.NewLine, check.Lines.Select(line => "  - " + line));

            throw new HarnessException(
                HarnessExit.ConfigInvalid,
                $"the workflow '{name}' does not hold, so it was not exported and nothing was written{(fetchedInto is null ? string.Empty : $" of it - {WorkflowValidationService.CacheSaid(fetchedInto)} -")}; '{ToolPackage.Command} {WorkflowValidationService.CommandName} {name}' says the same:{Environment.NewLine}{problems}");
        }

        return (
        [
            .. Named(definition, name, TextIn, fetchedInto).Select(file => (file, (Func<string, Task>)(path => VerifiedFileCopy.CopyAsync(
                _fileSystem,
                In(file),
                path,
                cancellationToken: cancellationToken)))),
        ], fetchedInto);

        string In(string file) => Path.Combine(directory, file.Replace('/', Path.DirectorySeparatorChar));

        string? TextIn(string file)
        {
            try
            {
                return _fileSystem.ReadAllText(In(file));
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                throw KnownCauses.UnplacedInOtherWords(ex, why => $"'{In(file)}' could not be read, so which files '{name}' is made of cannot be told: {why} {NothingWritten(fetchedInto)}");
            }
        }
    }

    /// <summary>
    /// The files of a workflow this tool ships, read from this build and held to <see cref="WorkflowValidator"/>'s
    /// rules (<see cref="WorkflowTemplates.ShippedDefinition"/>), each written as <c>init</c> writes it.
    /// </summary>
    private IReadOnlyList<(string File, Func<string, Task> Write)> Shipped(string name)
    {
        if (!WorkflowTemplates.ShippedWorkflows.Contains(name, StringComparer.Ordinal))
        {
            throw new HarnessException(
                HarnessExit.UsageError,
                $"this tool ships the workflows {ReportText.Listed(WorkflowTemplates.ShippedWorkflows.Select(shipped => $"'{shipped}'"), "and")}, not '{name}'; "
                    + $"'{ToolPackage.Command} {CommandName} {WorkflowTemplates.ShippedWorkflowName} --shipped --to <dir>' exports the first.");
        }

        var texts = Named(WorkflowTemplates.ShippedDefinition(name), name, file => WorkflowTemplates.TextOf(file, name))
            .Select(file => (File: file, Text: WorkflowTemplates.TextOf(file, name)))
            .ToList();

        // Read whole before anything is written, so a build with a broken set writes nothing rather than part of a workflow.
        if (texts.Where(entry => entry.Text is null).Select(entry => $"'{entry.File}'").ToList() is [_, ..] absent)
        {
            throw new HarnessException(
                HarnessExit.InternalError,
                $"this build embeds no {string.Join(", ", absent)}; the {name} workflow is incomplete in it");
        }

        // With the record of what was written, so a copy nobody edited is told as one by any later version; the definition last.
        var record = ShippedCopies.RecordOf(name, texts.Select(entry => entry.File), ShippedCopies.VersionOf(_tool));

        return
        [
            .. texts[..^1].Append((File: ShippedCopies.RecordName, Text: record)).Append(texts[^1]).Select(entry => (entry.File, (Func<string, Task>)(path =>
            {
                _fileSystem.CreateDirectory(Path.GetDirectoryName(path)!);
                _fileSystem.WriteAllTextAtomic(path, entry.Text!, CancellationToken.None);
                return Task.CompletedTask;
            }))),
        ];
    }

    /// <summary>
    /// Every file the definition names, and each one a schema of it takes definitions in from, each with '/', and the
    /// definition last: a folder that has its yml has every file it is read by - a used workflow's own yml among them,
    /// and each file under the used workflow's place in the set.
    /// </summary>
    /// <exception cref="HarnessException">
    /// A use names a workflow outside the workflow's folder, or a remote one (<see cref="HarnessExit.Refused"/>): the
    /// folder does not hold it, so a copy of the folder would name a workflow it has not got - said for each, a remote
    /// one with the <c>--from</c> that vendors it, and the workflow cache named where the check fetched into it.
    /// </exception>
    private static IReadOnlyList<string> Named(WorkflowDefinition definition, string name, Func<string, string?> textOf, string? fetchedInto = null)
    {
        var placed = WorkflowFiles.AllUnder(definition, textOf);

        if (placed.Beyond.Count > 0)
        {
            var said = placed.Beyond.Select(use => use.Remote
                ? $"step '{use.Step.Path}' uses '{use.Source}', a remote workflow, which '{ToolPackage.Command} {CommandName} --from {use.Source} --to <dir>' vendors into the repository"
                : $"step '{use.Step.Path}' uses '{use.Source}', a workflow outside its folder, which is exported on its own");

            throw new HarnessException(
                HarnessExit.Refused,
                $"the workflow '{name}' uses what its folder does not hold - {string.Join("; ", said)} - and {CommandName} copies the workflow's own folder, which would then name a workflow it has not got. {NothingWritten(fetchedInto)}");
        }

        return [.. placed.Files, $"{name}{HarnessLayout.WorkflowFileExtension}"];
    }

    /// <summary>
    /// Removes the workflow's own folder, and all it holds, then each folder the export made above it, up to
    /// <paramref name="made"/>, while it is empty; says why where it cannot.
    /// </summary>
    private string? TakeBack(string destination, string made)
    {
        try
        {
            _fileSystem.DeleteDirectory(destination);

            // Each folder above it the export made, up to the outermost, while nothing else has come to be in it.
            for (var folder = destination; folder != made && Path.GetDirectoryName(folder) is { } parent; folder = parent)
            {
                if (_fileSystem.EnumerateFiles(parent, recursive: true).Any() || _fileSystem.EnumerateDirectories(parent).Any())
                {
                    break;
                }

                _fileSystem.DeleteDirectory(parent);
            }

            return null;
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return $"what was written before it could not be taken back from '{made}': {ex.Message.TrimEnd('.')}";
        }
    }

}

/// <summary>Turns what export-workflow wrote into what it prints.</summary>
public static class WorkflowExportReports
{
    /// <summary>
    /// What export-workflow reports: where the workflow went, and each file, or the document alone - a vendored one's line
    /// naming the workflow cache it was fetched into, and the document naming the cache for every export but the shipped
    /// one's.
    /// </summary>
    /// <param name="export">What was written.</param>
    /// <param name="json">Whether to write the result as JSON instead of as lines.</param>
    public static CommandOutcome Render(WorkflowExport export, bool json)
    {
        ArgumentNullException.ThrowIfNull(export);

        var shipped = export.Shipped ? ", as this tool ships it," : string.Empty;
        var vendored = export.Vendored is { } from ? $", vendored from {from}," : string.Empty;
        var cached = export is { Vendored: not null, Cache: { } directory } ? $"; it was fetched into the workflow cache '{directory}'" : string.Empty;

        return CommandOutcome.Ok($"'{export.Workflow}'{shipped}{vendored} exported to '{export.Destination}': {ReportText.Counted(export.Files.Count, "file")}{cached}") with
        {
            Data = json ? [Document(export, export.Shipped, export.Cache).ToText(ReportJson.Options)] : [],
            Quiet = json,
            Details = json ? null : export.Files,
            Facts = export,
        };
    }

    /// <summary>
    /// The document export-workflow answers with where it stops before it wrote anything: its own, nothing exported, after
    /// the code it exits with and the line it ends on, whether the shipped workflow was asked for, and - for any other - the
    /// workflow cache's directory where one can be named, where a remote workflow it resolved is read from and fetched into.
    /// </summary>
    /// <param name="exitCode">The code the command exits with.</param>
    /// <param name="summary">The line it ends on.</param>
    /// <param name="shipped">Whether its command line asked for the shipped workflow.</param>
    public static string Stopped(int exitCode, string summary, bool shipped)
        => ReportJson.Stopped(exitCode, summary, Document(export: null, shipped, shipped ? null : WorkflowCache.DefaultDirectoryIfNamed()));

    private static JsonObject Document(WorkflowExport? export, bool shipped, string? cache)
        => new()
        {
            ["workflow"] = export?.Workflow,
            ["shipped"] = shipped,
            ["destination"] = export?.Destination,
            ["files"] = new JsonArray([.. (export?.Files ?? []).Select(file => (JsonNode)file!)]),
            ["vendored"] = export?.Vendored,
            ["cache"] = cache,
        };
}
