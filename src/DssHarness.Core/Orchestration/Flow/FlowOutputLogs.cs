using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using DssHarness.Core.Application;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Hosts;
using DssHarness.Core.Json;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Runners;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>How a command ended, as its output logs say it.</summary>
/// <param name="Command">The command.</param>
/// <param name="CommandLine">The command line as it was typed, the tool's name first.</param>
/// <param name="Directory">The directory the command acted on; null where it named none that could be.</param>
/// <param name="Run">The repository and the run the command reached; null where it reached none.</param>
/// <param name="ExitCode">The code it exits with.</param>
/// <param name="Summary">The line it ends on: why it stopped.</param>
/// <param name="Output">What it wrote.</param>
public sealed record OutputLogsEnd(
    string Command,
    IReadOnlyList<string> CommandLine,
    string? Directory,
    (HarnessLayout Repository, OrchestratorLayout Run)? Run,
    int ExitCode,
    string Summary,
    CapturedOutput Output);

/// <summary>
/// A command's output logs: one zip holding everything needed to understand a run and to put right what it met - the
/// run's whole directory, its folders kept, the configuration the run was read with, and <c>manifest.json</c> at the zip's
/// root, the place to start reading: what was run, on which build and system, how it ended and why, the run's state and
/// its open questions, the command's own output, every entry with its size, and what was left out and why. Asked of
/// <c>run-orchestrator</c>, <c>resume-orchestrator</c> and <c>answer-orchestrator</c> by <see cref="Option"/>
/// (<see cref="Commands"/>), and only then: no key of the configuration, no default.
/// </summary>
/// <remarks>
/// <para>
/// Written at every end of the command - done, failed, paused, stopped, refused before a run was reached or after, a
/// failure the command caught - by the one lifecycle every command shares (<see cref="CommandSession"/>), whole each time
/// through a file beside the target that then replaces it (<see cref="IFileSystem.WriteAtomic"/>), so a crash never leaves
/// half a zip and a resumed run's zip holds the whole run. Where it is, is named in the command's text and in its
/// <c>--json</c> document (<see cref="IDocumentFacts"/>) as every record of a run is, on every end; a path the zip cannot
/// be written at is refused before anything runs (<see cref="CheckAsync"/>), and so is one inside the repository's main
/// checkout or one of its agents' trees where that tree does not ignore it, which would be handed to the run's agents as the
/// tree's uncommitted state. A path in any other work tree - another project's checkout, a worktree of a bare repository,
/// a repository of dotfiles at the home - is no tree a run hands or folds from, and the zip is written there.
/// </para>
/// <para>
/// The run's directory is read as the tool reads a place an isolated process writes (<see cref="IFileSystem.Hold"/>): a
/// link or a junction is never followed, wherever it stands, so nothing outside the run is carried into the zip. Left out,
/// each named with why: every link, every key store and dotenv file at any depth and every copy the run keeps of one by its
/// digest - one shared with an agent, or a side of what an agent changed - each side of a change that no readable record
/// names, the run's temporary directory, the caches of its codebase graph that are made again from the tree, and each
/// agent's worktree, which is outside the run. Nothing is capped, cut or dropped: a file that could not be read whole is
/// said so.
/// </para>
/// <para>
/// Every byte of the zip is held to the mask the command's own sessions kept their records through
/// (<see cref="FlowRunReached.Masks"/>, <see cref="SessionMasks"/>) - every secret the configuration appoints that the key
/// slot answers, as each session began, every form each web-search key a step was given is sent in, and every gh login
/// token a step came to hold - never built again at the end, read byte for byte (<see cref="ActionValues.ReadByteForByte"/>:
/// as Latin-1, as UTF-8 and as UTF-16 in either byte order), the configuration, the command line and the command's output
/// among it. That is the mask of this command's sessions, not of every session whose records the run holds: an earlier
/// session's records were masked as they were written, and a file it kept as it came may hold a secret this command's
/// sessions no longer hold - a key since rotated out of the slot, a provider taken out of the configuration - for nothing
/// derived from a secret is kept across sessions. Where no session of the command built a mask - none began, as where an
/// answer is handed to an engine running elsewhere or a resume is refused, or none could build it - every place the run's
/// layout marks as kept as it came (<see cref="OrchestratorLayout.IsKeptAsItCame"/>), which no record's mask was ever
/// applied to, is left out, each named with why: never an unmasked copy of it.
/// </para>
/// </remarks>
/// <param name="fileSystem">Reads the run and writes the zip.</param>
/// <param name="repositories">Finds the repository the command acted in, where it reached no run.</param>
/// <param name="git">Finds the work tree the zip would be written in, and says whether it ignores it.</param>
/// <param name="store">Reads the run's state, its questions and its agents' records, for the manifest.</param>
/// <param name="platform">Which system this is, and how its paths compare.</param>
/// <param name="process">The directory a relative path is read from.</param>
/// <param name="tool">Which build of the tool this is.</param>
/// <param name="reached">The run the command reached, and the masks its sessions kept their records through.</param>
/// <param name="capture">The command's lines, kept; null where nothing keeps them.</param>
/// <param name="clock">When the zip is written.</param>
/// <param name="pins">
/// What every live launch's work writes (<see cref="GitDirectoryPins.WorkWrites"/>), by which a tree's <c>.git</c> that is a
/// link is refused or followed when its mark is read (<see cref="AgentRepositoryMark.Read"/>); none known where null.
/// </param>
public sealed class FlowOutputLogs(
    IFileSystem fileSystem,
    IRepositoryLocator repositories,
    IGitClient git,
    OrchestrationStore store,
    IHostPlatform platform,
    IProcessContext process,
    IToolIdentityProvider tool,
    FlowRunReached reached,
    OutputCapture? capture = null,
    TimeProvider? clock = null,
    GitDirectoryPins? pins = null) : IDocumentFacts, IEndWrites
{
    /// <summary>The option that asks for the zip.</summary>
    public const string Option = "--output-logs";

    /// <summary>What the zip is named by among a command's records: the member of its document's <c>records</c>, and its line's name.</summary>
    public const string Record = "outputLogs";

    /// <summary>The manifest, at the zip's root.</summary>
    public const string ManifestName = "manifest.json";

    /// <summary>The configuration the run was read with, at the zip's root.</summary>
    public const string ConfigName = "config.json";

    /// <summary>The folder of the zip the run's directory is kept in.</summary>
    public const string RunFolder = "run";

    /// <summary>The manifest's schema.</summary>
    public const int Schema = 1;

    /// <summary>Why a link or a junction is left out.</summary>
    public const string LinkWhy = "a link or a junction, never followed: it could lead outside the run";

    /// <summary>Why a key store or a dotenv file is left out.</summary>
    public const string KeyStoreWhy = "a key store or a dotenv file, whose values are secrets";

    /// <summary>Why a side of what an agent changed itself is left out where no record that reads names its file.</summary>
    public const string UnnamedWhy = "a side of a change whose file no readable record names, which may be a key store or a dotenv file";

    /// <summary>Why the run's temporary directory is left out.</summary>
    public const string TempWhy = "the run's temporary directory: what its launches and their children left as temp";

    /// <summary>Why a cache of the run's codebase graph is left out.</summary>
    public const string GraphCacheWhy = "a cache of the run's codebase graph, made again from the tree";

    /// <summary>Why an entry whose name is no UTF-8 is left out, named by its bytes escaped (<see cref="HeldName.Said"/>).</summary>
    public const string NoUtf8Why = "a name that is no UTF-8, said by its bytes escaped, which the zip cannot name";

    /// <summary>Where the run keeps the contents of what its agents changed themselves, relative to its directory, to be followed by one's name.</summary>
    private const string ContentsFolder = OrchestratorLayout.OwnChangesDirectoryName + "/" + OrchestratorLayout.OwnContentsDirectoryName + "/";

    /// <summary>The commands that take <see cref="Option"/>: the three that drive a session of a run.</summary>
    public static IReadOnlyList<string> Commands { get; } = [FlowService.RunCommand, FlowService.ResumeCommand, FlowService.AnswerCommand];

    /// <summary>The names in the graph's directory that are its caches, made again from the tree: its database, its link result, the extracts and the agents' views.</summary>
    public static IReadOnlyList<string> GraphCaches { get; } =
    [
        OrchestratorLayout.GraphManifestFileName,
        OrchestratorLayout.GraphSymbolsFileName,
        OrchestratorLayout.GraphExtractsDirectoryName,
        OrchestratorLayout.GraphViewsDirectoryName,
    ];

    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly Lock _gate = new();
    private string? _target;
    private IReadOnlyList<string>? _commandLine;
    private string? _directory;
    private bool _named;

    /// <summary>The zip's whole path, once <see cref="CheckAsync"/> held it to be one that can be written; null until then.</summary>
    public string? Target
    {
        get
        {
            lock (_gate)
            {
                return _target;
            }
        }
    }

    /// <inheritdoc/>
    /// <remarks>The zip, from the check that held its path to the end that wrote it, or found it could not.</remarks>
    public string? AtTheEnd
    {
        get
        {
            lock (_gate)
            {
                return _named ? _target : null;
            }
        }
    }

    /// <inheritdoc/>
    /// <remarks>True from the check that held the path to the end that wrote the zip, or found it could not.</remarks>
    public bool HasAny
    {
        get
        {
            lock (_gate)
            {
                return _named;
            }
        }
    }

    /// <summary>The line the command names the zip with, among the lines that name its records.</summary>
    public string Line => $"{Record}: {Target}";

    /// <summary>Whether <paramref name="name"/>, a file's or a directory's, is a key store or a dotenv file: the tool's own slots' names - <c>.env</c>, <c>.secrets</c>, <c>.key</c> - and <c>.env.&lt;any&gt;</c> or <c>&lt;any&gt;.env</c>, in any case.</summary>
    /// <param name="name">One name, no separator in it.</param>
    public static bool IsKeyStore(string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        return string.Equals(name, HarnessLayout.ItemEnvFileName, StringComparison.OrdinalIgnoreCase)
            || string.Equals(name, HarnessLayout.RunnerSecretsDirectoryName, StringComparison.OrdinalIgnoreCase)
            || string.Equals(name, HarnessLayout.ItemKeyFileName, StringComparison.OrdinalIgnoreCase)
            || name.StartsWith(HarnessLayout.ItemEnvFileName + ".", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith(HarnessLayout.ItemEnvFileName, StringComparison.OrdinalIgnoreCase);
    }

    /// <inheritdoc/>
    /// <remarks>
    /// The zip, by its whole path, in the document's <c>records</c> as <see cref="Record"/>, as every record a command of a
    /// run wrote is named there (<see cref="FlowReports.Document"/>).
    /// </remarks>
    public void WriteInto(JsonObject document)
    {
        ArgumentNullException.ThrowIfNull(document);

        if (document[FlowReports.RecordsMember] is not JsonObject records)
        {
            records = [];
            document[FlowReports.RecordsMember] = records;
        }

        records[Record] = Target;
    }

    /// <summary>
    /// Holds <paramref name="path"/> to one the zip can be written at, before anything of the command
    /// runs: whole, read from the directory the process stands in where it is relative; not a directory; outside the
    /// repository's orchestrators, where every run keeps its own records - a run started without <c>--run</c> is named
    /// only as it starts; outside the repository's main checkout and its agents' trees wherever such a tree does not ignore
    /// it, as git reads it - a zip such a tree does not ignore is one of its uncommitted files, handed to every agent a run
    /// of it makes, and so into the next zip once for each - while any other work tree is none of the run's, and takes it;
    /// and in a directory that is there or can be made, which is made now.
    /// </summary>
    /// <param name="path">Where the zip is asked to be written, as the front end was given it.</param>
    /// <param name="commandLine">The command line as it was typed, the tool's name first, for the manifest.</param>
    /// <param name="directory">The directory the command acts on; null where it names none that could be.</param>
    /// <param name="cancellationToken">Stops the look at the repository.</param>
    /// <returns>The refusal, saying nothing was started; null where the path holds, from then on the zip's <see cref="Target"/>.</returns>
    public async Task<string?> CheckAsync(string path, IReadOnlyList<string> commandLine, string? directory, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(commandLine);

        string target;

        try
        {
            target = Path.GetFullPath(path, process.CurrentDirectory);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return $"{Option} names '{path}', which is no path a file can be written at: {Why(ex)}; name a file. Nothing was started.";
        }

        try
        {
            if (fileSystem.KindOf(target) == PathKind.Directory)
            {
                return $"{Option} names '{target}', which is a directory; name the file the zip is written to. Nothing was started.";
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return $"{Option} names '{target}', which could not be looked at: {Why(ex)}; name a file that can be written. Nothing was started.";
        }

        var repository = directory is null ? null : await LocateAsync(directory, cancellationToken).ConfigureAwait(false);

        if (repository is not null && PathContainment.IsInsideOrSame(Resolved(repository.OrchestratorsDirectory), Resolved(target), HeldDirectory.NamesCompared))
        {
            return $"{Option} names '{target}', inside '{repository.OrchestratorsDirectory}', where every run keeps its own records; "
                + "name a file outside it. Nothing was started.";
        }

        if (repository is not null && await UnignoredInAsync(target, repository, cancellationToken).ConfigureAwait(false) is { } unignored)
        {
            return unignored;
        }

        var parent = Path.GetDirectoryName(target)!;

        try
        {
            fileSystem.CreateDirectory(parent);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return $"{Option} names '{target}', whose directory '{parent}' could not be made: {Why(ex)}; name a file in a directory that can be. Nothing was started.";
        }

        lock (_gate)
        {
            _target = target;
            _commandLine = commandLine;
            _directory = directory;
            _named = true;
        }

        return null;
    }

    /// <summary>
    /// Writes the zip at the end of the command, over the run it reached, with the lines it wrote - <paramref name="report"/>,
    /// the events it is about to end with, kept as they will be written first, so the zip holds the command's output as it
    /// ends.
    /// </summary>
    /// <param name="command">The command.</param>
    /// <param name="exitCode">The code it exits with.</param>
    /// <param name="summary">The line it ends on.</param>
    /// <param name="json">Whether it answers with its <c>--json</c> document.</param>
    /// <param name="report">The events it ends with, not yet written.</param>
    /// <param name="cancellationToken">Stops the reading of the configuration and the key slot; the zip is written whole or not at all.</param>
    /// <exception cref="InvalidOperationException">No path was held (<see cref="CheckAsync"/>).</exception>
    /// <exception cref="IOException">The zip could not be written; what was there before is as it was.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not write the zip; what was there before is as it was.</exception>
    public async Task WriteAsync(string command, int exitCode, string summary, IReadOnlyList<RunEvent> report, bool json, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(report);

        string target;
        IReadOnlyList<string> commandLine;
        string? directory;

        lock (_gate)
        {
            target = _target ?? throw new InvalidOperationException($"no path was held for {Option}: {nameof(CheckAsync)} holds one first.");
            commandLine = _commandLine!;
            directory = _directory;
        }

        foreach (var @event in report)
        {
            capture?.Emit(@event);
        }

        await WriteAsync(
            target,
            new OutputLogsEnd(command, commandLine, directory, reached.Reached, exitCode, summary, capture?.Captured(json) ?? new CapturedOutput(json, null, [])),
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Writes the zip <paramref name="end"/> says, at <paramref name="target"/>: the run's directory, the configuration and the
    /// manifest, through a file beside it that then replaces whatever is there. The one writer of the zip, for any front end.
    /// </summary>
    /// <param name="target">Where the zip is written, whole.</param>
    /// <param name="end">How the command ended.</param>
    /// <param name="cancellationToken">Stops the reading of the configuration and the key slot; the zip is written whole or not at all.</param>
    /// <exception cref="IOException">The zip could not be written; what was there before is as it was.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not write the zip; what was there before is as it was.</exception>
    public async Task WriteAsync(string target, OutputLogsEnd end, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(target);
        ArgumentNullException.ThrowIfNull(end);

        var repository = end.Run?.Repository
            ?? (end.Directory is not null ? await LocateAsync(end.Directory, cancellationToken).ConfigureAwait(false) : null);
        var (mask, masked, unmasked) = MaskOf(repository);
        var bytes = mask?.ReadByteForByte();
        var written = _clock.GetLocalNow();

        fileSystem.WriteAtomic(target, stream =>
        {
            using var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true, Encoding.UTF8);
            var entries = new List<(string Path, long Size, string? Incomplete)>();
            var leftOut = new List<(string Path, string Why)>();

            if (end.Run is { } run)
            {
                AddRun(zip, run.Repository, run.Run, bytes, unmasked, written, entries, leftOut);
            }

            var config = repository is null ? null : Path.Combine(repository.MainHarnessDirectory, HarnessLayout.ConfigFileName);
            var configSaid = config is null ? "no repository was found" : AddConfig(zip, config, bytes, written, entries);

            var manifest = Manifest(end, run: end.Run, configSaid, masked, entries, leftOut);
            Mask(manifest, mask);

            var entry = zip.CreateEntry(ManifestName, CompressionLevel.Optimal);
            entry.LastWriteTime = written;
            using var into = entry.Open();
            into.Write(Encoding.UTF8.GetBytes(manifest.ToJsonString(ReportJson.Options) + "\n"));
        });
    }

    /// <summary>Its documents name the zip no more: it could not be written.</summary>
    internal void Unnamed()
    {
        lock (_gate)
        {
            _named = false;
        }
    }

    /// <summary>
    /// Why <paramref name="target"/> is refused as a place in a tree of <paramref name="repository"/>'s (<see cref="IsTheRunsAsync"/>)
    /// that does not ignore it, as git reads it, a path the tree tracks never ignored; or that git could not be asked about;
    /// null where it is in no work tree, in one of another repository, which no run of this one hands or folds from, or in
    /// one that ignores it. Asked from the nearest directory on its way that is there, its links followed, for the zip's
    /// own may not be made yet.
    /// </summary>
    private async Task<string?> UnignoredInAsync(string target, HarnessLayout repository, CancellationToken cancellationToken)
    {
        var there = Path.GetDirectoryName(target)!;
        var below = new Stack<string>();

        try
        {
            while (fileSystem.KindOf(there) != PathKind.Directory && Path.GetDirectoryName(there) is { } up)
            {
                below.Push(Path.GetFileName(there));
                there = up;
            }

            if (await git.GetRepositoryRootAsync(there, cancellationToken).ConfigureAwait(false) is not { } tree)
            {
                return null;
            }

            // Only a tree the run hands its agents or folds from: every other work tree takes the zip.
            if (!await IsTheRunsAsync(tree, repository, cancellationToken).ConfigureAwait(false))
            {
                return null;
            }

            var relative = Path.GetRelativePath(tree, Path.Combine([Resolved(there), .. below, Path.GetFileName(target)])).Replace('\\', '/');

            if (await git.IsIgnoredAsync(tree, relative, cancellationToken, asTheIndexHolds: true).ConfigureAwait(false))
            {
                return null;
            }

            return $"{Option} names '{target}', inside the work tree '{tree}' of the repository's main checkout or an agent's, which "
                + "does not ignore it: it would be handed to the run's agents as uncommitted state; name a path outside the tree or "
                + "one git ignores. Nothing was started.";
        }
        catch (Exception ex) when (ex is HarnessException or ProgramStartException or IOException or UnauthorizedAccessException)
        {
            return $"{Option} names '{target}', and git could not say whether a work tree holds it unignored: {Why(ex)}; name a "
                + "path outside every work tree, or one git ignores. Nothing was started.";
        }
    }

    /// <summary>
    /// Whether the work tree at <paramref name="tree"/> is one a run of <paramref name="repository"/> hands its agents or
    /// folds from: its main checkout, or a worktree git keeps of it, which share that checkout's git common directory
    /// (<see cref="AgentRepositoryMark.CommonDirectoryAsync"/>); or an agent's repository, a repository of its own whose
    /// mark names that checkout (<see cref="AgentRepositoryMark.Read"/>), lent its objects or not. Asked of git and of
    /// the tree's own configuration directly, never of the locator of a tree's repository, which refuses a tree it runs
    /// nothing from - a worktree of a bare repository, another project's - where the question is only whose tree it is.
    /// </summary>
    /// <exception cref="HarnessException">git could not say where either repository keeps its common directory, or the tree's configuration could not be read.</exception>
    private async Task<bool> IsTheRunsAsync(string tree, HarnessLayout repository, CancellationToken cancellationToken)
    {
        var common = await AgentRepositoryMark.CommonDirectoryAsync(git, tree, "keeps its git directory", cancellationToken).ConfigureAwait(false);
        var runs = await AgentRepositoryMark.CommonDirectoryAsync(git, repository.MainCheckoutRoot, "keeps its git directory", cancellationToken).ConfigureAwait(false);

        if (PathContainment.AreSame(Resolved(common), Resolved(runs), HeldDirectory.NamesCompared))
        {
            return true;
        }

        return AgentRepositoryMark.Read(fileSystem, tree, place => GitDirectoryPins.WorkWritesOf(pins, place)) is { } mark
            && Path.IsPathFullyQualified(mark.MainCheckout)
            && PathContainment.AreSame(Resolved(mark.MainCheckout), Resolved(repository.MainCheckoutRoot), HeldDirectory.NamesCompared);
    }

    /// <summary>The repository <paramref name="directory"/> is in; null where it is in none, or git could not say.</summary>
    private async Task<HarnessLayout?> LocateAsync(string directory, CancellationToken cancellationToken)
    {
        try
        {
            return await repositories.LocateAsync(directory, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HarnessException or ProgramStartException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary><paramref name="path"/> with its links followed, as spelled where they cannot be read: compared, never acted on.</summary>
    private string Resolved(string path)
    {
        try
        {
            return fileSystem.ResolveLinks(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return path;
        }
    }

    /// <summary>
    /// The mask the zip is held to - the one the command's sessions kept their records through
    /// (<see cref="FlowRunReached.Masks"/>), never built again here - with how many secrets it masks, or why there is none;
    /// and, where no session built it, why the places the run keeps as they came are left out
    /// (<see cref="OrchestratorLayout.IsKeptAsItCame"/>).
    /// </summary>
    private (ActionValues? Mask, JsonObject Said, string? Unmasked) MaskOf(HarnessLayout? repository)
    {
        var masks = reached.Masks();
        var why = masks switch
        {
            null when repository is null => "no repository was found, so no configuration appoints a secret",
            null => "the command began no session of a run, so no mask of a run's records was built",
            { Unbuilt: { } unbuilt } => unbuilt,
            _ => null,
        };

        return why is null
            ? (masks!.Value.Mask, new JsonObject { ["secrets"] = masks.Value.Mask?.SecretNames.Count ?? 0 }, null)
            : (null, new JsonObject { ["secrets"] = 0, ["whyNone"] = why }, $"kept in the run as it came, and no mask of the run's records stands for the zip: {why}");
    }

    /// <summary>
    /// Adds the run's directory under <see cref="RunFolder"/>, its folders kept - a folder that holds nothing as one of its
    /// own - walked from the run's directory held, one directory held for each level, however deep, never through a link.
    /// </summary>
    private void AddRun(
        ZipArchive zip,
        HarnessLayout repository,
        OrchestratorLayout run,
        ActionValues? mask,
        string? unmasked,
        DateTimeOffset written,
        List<(string Path, long Size, string? Incomplete)> entries,
        List<(string Path, string Why)> leftOut)
    {
        foreach (var agent in SafeAgents(run))
        {
            if (agent.Record?.WorktreePath(repository) is { } tree)
            {
                leftOut.Add((tree, $"the worktree of agent '{agent.Name}', outside the run: the tree it worked in, which git holds; its records and its steps' records say what it did there"));
            }
        }

        var copies = CopiesOf(run);
        HeldDirectory root;

        try
        {
            root = fileSystem.Hold(run.Directory, run.Directory, make: false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            leftOut.Add((RunFolder, $"the run's directory '{run.Directory}' could not be read: {Why(ex)}"));
            return;
        }

        var frames = new Stack<Frame>();
        frames.Push(new Frame(root, string.Empty, Listed(root, RunFolder, leftOut)));

        while (frames.Count > 0)
        {
            var frame = frames.Peek();

            if (!frame.Entries.MoveNext())
            {
                frames.Pop();
                frame.Held.Dispose();

                if (frame.Relative.Length > 0 && frame.Added == 0)
                {
                    // A folder that holds nothing is kept as itself, so the zip's folders are the run's.
                    var folder = zip.CreateEntry($"{RunFolder}/{frame.Relative}/");
                    folder.LastWriteTime = written;
                    entries.Add(($"{RunFolder}/{frame.Relative}/", 0, null));
                }

                if (frames.Count > 0)
                {
                    frames.Peek().Added += frame.Added + (frame.Added == 0 && frame.Relative.Length > 0 ? 1 : 0);
                }

                continue;
            }

            var entry = frame.Entries.Current;
            var relative = frame.Relative.Length == 0 ? entry.Said : $"{frame.Relative}/{entry.Said}";
            var path = $"{RunFolder}/{relative}";

            // A name that is no UTF-8 is no name a zip entry can have: said as the system gave it, and left out whole - never
            // asked for by what it reads as, which is no name the system takes.
            if (!entry.Told)
            {
                leftOut.Add((path, NoUtf8Why));
                continue;
            }

            if (LeftOutBecause(relative, entry, copies, unmasked) is { } why)
            {
                leftOut.Add((path, why));
                continue;
            }

            switch (entry.Kind)
            {
                case PathKind.Directory:
                    HeldDirectory below;

                    try
                    {
                        below = frame.Held.Below(entry.Name, make: false);
                    }
                    catch (LinkOnTheWayException)
                    {
                        leftOut.Add((path, LinkWhy));
                        break;
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        leftOut.Add((path, $"could not be read: {Why(ex)}"));
                        break;
                    }

                    frames.Push(new Frame(below, relative, Listed(below, path, leftOut)));
                    break;

                case PathKind.File:
                    if (AddFile(zip, path, () => frame.Held.OpenRead(entry.Name), mask, written, entries, leftOut))
                    {
                        frame.Added++;
                    }

                    break;

                case PathKind.Link:
                    leftOut.Add((path, LinkWhy));
                    break;

                default:
                    leftOut.Add((path, "was gone by the time it was read"));
                    break;
            }
        }
    }

    /// <summary>The entries of <paramref name="held"/>, in name order; none, said, where it cannot be listed.</summary>
    private static IEnumerator<HeldName> Listed(HeldDirectory held, string path, List<(string Path, string Why)> leftOut)
    {
        try
        {
            return held.Entries().OrderBy(entry => entry.Said, StringComparer.Ordinal).ToList().GetEnumerator();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            leftOut.Add((path, $"could not be listed: {Why(ex)}"));
            return Enumerable.Empty<HeldName>().GetEnumerator();
        }
    }

    /// <summary>
    /// Why the entry at <paramref name="relative"/>, in the run's directory, is left out; null where it is kept. A place the
    /// run's layout marks as kept as it came (<see cref="OrchestratorLayout.IsKeptAsItCame"/>) is left out whole where
    /// <paramref name="unmasked"/> says why no mask stands for it, and a side of what an agent changed itself wherever
    /// <paramref name="copies"/> does not name it.
    /// </summary>
    private static string? LeftOutBecause(string relative, HeldName entry, Copies copies, string? unmasked)
    {
        if (IsKeyStore(entry.Name) || copies.OfKeyStores.Contains(relative))
        {
            return KeyStoreWhy;
        }

        if (unmasked is not null && entry.Kind is PathKind.Directory or PathKind.File && OrchestratorLayout.IsKeptAsItCame(relative, entry.Kind == PathKind.Directory))
        {
            return unmasked;
        }

        if (entry.Kind == PathKind.File && relative.StartsWith(ContentsFolder, StringComparison.Ordinal) && !copies.OfChanges.Contains(relative))
        {
            return UnnamedWhy;
        }

        if (string.Equals(relative, HarnessLayout.OrchestratorTempDirectoryName, StringComparison.Ordinal))
        {
            return TempWhy;
        }

        var graph = OrchestratorLayout.GraphDirectoryName + "/";

        return relative.StartsWith(graph, StringComparison.Ordinal) && GraphCaches.Contains(relative[graph.Length..], StringComparer.Ordinal)
            ? GraphCacheWhy
            : null;
    }


    /// <summary>
    /// What the run keeps a copy of by its digest alone, as its records name it: the shared copy of each file an agent was
    /// handed, which the agent's seed names, and each content of what an agent changed itself, which the record of an entry
    /// of the run's ledger of its folds does.
    /// </summary>
    private Copies CopiesOf(OrchestratorLayout run)
    {
        var keyStores = new HashSet<string>(StringComparer.Ordinal);
        var changes = new HashSet<string>(StringComparer.Ordinal);

        static bool OfKeyStore(string path) => path.Split('/').Any(IsKeyStore);

        foreach (var agent in SafeAgents(run))
        {
            SeedRecord? seed;

            try
            {
                seed = store.ReadSeed(run, agent.Name);
            }
            catch (HarnessException)
            {
                continue;
            }

            foreach (var (path, digest) in seed?.Paths ?? [])
            {
                if (OfKeyStore(path))
                {
                    keyStores.Add($"{OrchestratorLayout.AgentsDirectoryName}/{agent.Name}/{OrchestratorLayout.SharedDirectoryName}/{digest}");
                }
            }
        }

        foreach (var sides in SafeChanges(run).SelectMany(told => told.Sides))
        {
            foreach (var content in new[] { sides.Before, sides.After }.OfType<FlowOwnSide>().Select(side => ContentsFolder + side.Digest))
            {
                changes.Add(content);

                if (OfKeyStore(sides.Path))
                {
                    keyStores.Add(content);
                }
            }
        }

        return new Copies(keyStores, changes);
    }

    /// <summary>What each entry of the run's ledger of its folds recorded its agent changed itself, of each whose record reads; none where the ledger does not.</summary>
    private List<FlowOwnChanges> SafeChanges(OrchestratorLayout run)
    {
        FlowFoldLedgerFile? folds;

        try
        {
            folds = store.ReadFolds(run);
        }
        catch (HarnessException)
        {
            return [];
        }

        var changes = new List<FlowOwnChanges>();

        foreach (var id in (folds?.Folds ?? []).Where(fold => fold.Told == true).Select(fold => fold.Id).Concat((folds?.Moves ?? []).Where(move => move.Told == true).Select(move => move.Id)))
        {
            try
            {
                if (store.ReadOwnChanges(run, id) is { } told)
                {
                    changes.Add(told);
                }
            }
            catch (HarnessException)
            {
                // Nothing says what its contents are, so they are left out, each with why.
            }
        }

        return changes;
    }

    /// <summary>The copies a run keeps by their digests alone, relative to its directory, as its records name them.</summary>
    /// <param name="OfKeyStores">Each that is of a key store or a dotenv file.</param>
    /// <param name="OfChanges">Each content of what an agent changed itself that a record names.</param>
    private sealed record Copies(IReadOnlySet<string> OfKeyStores, IReadOnlySet<string> OfChanges);

    /// <summary>The run's agents, each with its record where it reads; none where they cannot be listed.</summary>
    private IReadOnlyList<AgentEntry> SafeAgents(OrchestratorLayout run)
    {
        try
        {
            return store.Agents(run);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or HarnessException)
        {
            return [];
        }
    }

    /// <summary>Adds the configuration, read as the harness reads it, masked; what the manifest says of it.</summary>
    private string AddConfig(ZipArchive zip, string config, ActionValues? mask, DateTimeOffset written, List<(string Path, long Size, string? Incomplete)> entries)
    {
        var leftOut = new List<(string Path, string Why)>();

        if (!fileSystem.FileExists(config))
        {
            return $"'{config}' is not there";
        }

        return AddFile(zip, ConfigName, () => fileSystem.OpenRead(config), mask, written, entries, leftOut)
            ? config
            : $"'{config}' {leftOut[0].Why}";
    }

    /// <summary>
    /// Adds the file <paramref name="open"/> opens at <paramref name="path"/> in the zip, masked, with its size; said in
    /// <paramref name="leftOut"/> where it could not be opened, and as incomplete where it could not be read whole.
    /// </summary>
    /// <returns>Whether it was added.</returns>
    private static bool AddFile(
        ZipArchive zip,
        string path,
        Func<Stream> open,
        ActionValues? mask,
        DateTimeOffset written,
        List<(string Path, long Size, string? Incomplete)> entries,
        List<(string Path, string Why)> leftOut)
    {
        Stream read;

        try
        {
            read = open();
        }
        catch (LinkOnTheWayException)
        {
            leftOut.Add((path, LinkWhy));
            return false;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            leftOut.Add((path, "was gone by the time it was read"));
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            leftOut.Add((path, $"could not be read: {Why(ex)}"));
            return false;
        }

        using (read)
        {
            var entry = zip.CreateEntry(path, CompressionLevel.Optimal);
            entry.LastWriteTime = written;
            using var into = entry.Open();
            var (size, incomplete) = MaskedCopy(read, into, mask);
            entries.Add((path, size, incomplete));
            return true;
        }
    }

    /// <summary>
    /// Copies <paramref name="from"/> to <paramref name="into"/> with every secret <paramref name="mask"/> masks masked, read
    /// byte for byte so every other byte is kept as it was: a little at a time, never parting a secret where one piece ends
    /// (<see cref="Execution.ILineMask.Cut"/>), however long the file.
    /// </summary>
    /// <returns>How many bytes were written; why the file could not be read whole, where it could not.</returns>
    private static (long Size, string? Incomplete) MaskedCopy(Stream from, Stream into, ActionValues? mask)
    {
        var buffer = new byte[81920];
        var pending = new StringBuilder();
        long size = 0;
        string? incomplete = null;

        while (true)
        {
            int read;

            try
            {
                read = from.Read(buffer);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                incomplete = $"could not be read whole: {Why(ex)}";
                break;
            }

            if (read == 0)
            {
                break;
            }

            if (mask is null)
            {
                into.Write(buffer, 0, read);
                size += read;
                continue;
            }

            pending.Append(Encoding.Latin1.GetString(buffer, 0, read));
            var text = pending.ToString();
            var cut = mask.Cut(text);

            if (cut > 0)
            {
                size += Written(into, mask.Redact(text[..cut]));
                pending.Clear().Append(text, cut, text.Length - cut);
            }
        }

        if (pending.Length > 0)
        {
            size += Written(into, mask!.Redact(pending.ToString()));
        }

        return (size, incomplete);
    }

    /// <summary>Writes <paramref name="text"/>, a byte-for-byte reading, back as the bytes it reads; how many.</summary>
    private static long Written(Stream into, string text)
    {
        var bytes = Encoding.Latin1.GetBytes(text);
        into.Write(bytes);
        return bytes.Length;
    }

    /// <summary>The manifest: the place to start reading.</summary>
    private JsonObject Manifest(
        OutputLogsEnd end,
        (HarnessLayout Repository, OrchestratorLayout Run)? run,
        string configSaid,
        JsonObject masked,
        List<(string Path, long Size, string? Incomplete)> entries,
        List<(string Path, string Why)> leftOut)
    {
        var identity = tool.Current;

        return new JsonObject
        {
            ["schema"] = Schema,
            ["writtenAt"] = FlowTimeConverter.Written(_clock.GetUtcNow()),
            ["harness"] = new JsonObject { ["version"] = identity.Version, ["assemblySha256"] = identity.AssemblySha256 },
            ["platform"] = new JsonObject { ["os"] = platform.PlatformKey, ["processor"] = platform.Processor },
            ["command"] = end.Command,
            ["commandLine"] = new JsonArray([.. end.CommandLine.Select(token => JsonValue.Create(token))]),
            ["directory"] = end.Directory,
            ["exitCode"] = end.ExitCode,
            ["summary"] = end.Summary,
            ["run"] = run is { } reached ? RunOf(reached.Run) : null,
            ["output"] = new JsonObject
            {
                ["json"] = end.Output.Json,
                ["document"] = end.Output.Document is { } document ? DocumentOf(document) : null,
                ["lines"] = new JsonArray([.. end.Output.Lines.Select(line => JsonValue.Create(line))]),
            },
            ["config"] = configSaid,
            ["mask"] = masked,
            ["entries"] = new JsonArray([.. entries.Select(EntryOf)]),
            ["leftOut"] = new JsonArray([.. leftOut.Select(left => (JsonNode)new JsonObject { ["path"] = left.Path, ["why"] = left.Why })]),
        };
    }

    /// <summary>One entry of the zip, as the manifest lists it: its path, its size, and why it is not whole where it is not.</summary>
    private static JsonNode EntryOf((string Path, long Size, string? Incomplete) entry)
    {
        var said = new JsonObject { ["path"] = entry.Path, ["size"] = entry.Size };

        if (entry.Incomplete is { } why)
        {
            said["incomplete"] = why;
        }

        return said;
    }

    /// <summary>What the manifest says of the run: its name, workflow, state, directory and open questions, as its records hold them.</summary>
    private JsonObject RunOf(OrchestratorLayout run)
    {
        var flow = SafeRead(() => store.ReadFlow(run));
        var questions = SafeRead(() => store.ReadFlowQuestions(run));

        return new JsonObject
        {
            ["name"] = run.Name,
            ["workflow"] = flow?.Definition ?? SafeRead(() => store.ReadDefinition(run))?.Name,
            ["state"] = flow?.Status,
            ["directory"] = run.Directory,
            ["questions"] = new JsonArray([.. (questions?.Open ?? []).Select(question => (JsonNode)new JsonObject
            {
                ["id"] = question.Id,
                ["kind"] = question.Kind,
                ["step"] = question.RaisedBy?.Step,
                ["question"] = question.ProblemShown?.Happened,
            })]),
        };
    }

    /// <summary>The command's document as it printed it: read as the JSON it is, or kept as its text where it is not.</summary>
    private static JsonNode? DocumentOf(string document)
    {
        try
        {
            return JsonDepth.ParseNode(document);
        }
        catch (JsonException)
        {
            return JsonValue.Create(document);
        }
    }

    /// <summary>Every string of <paramref name="manifest"/>, at any depth, masked by <paramref name="mask"/>: as text, never through the escapes it is written with.</summary>
    private static void Mask(JsonNode manifest, ActionValues? mask)
    {
        if (mask is null)
        {
            return;
        }

        var strings = JsonWalk.Descendants(manifest)
            .Select(found => found.Node)
            .OfType<JsonValue>()
            .Where(value => value.TryGetValue<string>(out _))
            .ToList();

        foreach (var value in strings)
        {
            var text = value.GetValue<string>();
            var redacted = mask.Redact(text);

            if (!string.Equals(text, redacted, StringComparison.Ordinal))
            {
                value.ReplaceWith(redacted);
            }
        }
    }

    /// <summary>A record read for the manifest that must not fail it: null where it is not there or does not read.</summary>
    private static T? SafeRead<T>(Func<T?> read)
        where T : class
    {
        try
        {
            return read();
        }
        catch (Exception ex) when (ex is HarnessException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>An exception's message, as a clause of a sentence.</summary>
    private static string Why(Exception exception) => exception.Message.TrimEnd('.');

    /// <summary>One directory of the walk, held: its path below the run's, its entries still to be taken, and how many entries the zip took from it.</summary>
    private sealed class Frame(HeldDirectory held, string relative, IEnumerator<HeldName> entries)
    {
        public HeldDirectory Held { get; } = held;

        public string Relative { get; } = relative;

        public IEnumerator<HeldName> Entries { get; } = entries;

        public int Added { get; set; }
    }
}
