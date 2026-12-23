using System.Globalization;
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
/// names, the run's temporary directory, a reporter's and an analyst's Claude Code temporary directory in its call's own
/// (<c>asks/*/claude-tmp/</c>, <c>analysis/*/claude-tmp/</c>, <see cref="LaunchTempWhy"/>), the caches of its codebase graph that are made again from the tree, and each
/// agent's worktree, which is outside the run. Nothing is capped, cut or dropped: a file that could not be read whole is
/// said so.
/// </para>
/// <para>
/// Every byte of the zip is held to the mask the command built as it read the configuration, and those its own sessions kept
/// their records through (<see cref="FlowRunReached.Masks"/>, <see cref="SessionMasks"/>) - every secret the configuration appoints that the key
/// slot answers, as each session began, every form each web-search key a step was given is sent in, and every gh login
/// token a step came to hold - never built again at the end, read byte for byte (<see cref="ActionValues.ReadByteForByte"/>:
/// as Latin-1, as UTF-8 and as UTF-16 in either byte order), the configuration, the command line and the command's output
/// among it. That is the mask of this command's sessions, not of every session whose records the run holds: an earlier
/// session's records were masked as they were written, and a file it kept as it came may hold a secret this command's
/// sessions no longer hold - a key since rotated out of the slot, a provider taken out of the configuration - for nothing
/// derived from a secret is kept across sessions. Where no mask could be built - the key slot does not read, the
/// configuration's providers do not resolve - every place the run's layout marks as holding what no mask was applied to, an
/// input's value and a person's words among it (<see cref="OrchestratorLayout.IsKeptAsItCame"/>), is left out, each named
/// with why, and so are the run's questions and the command's output in the manifest: never an unmasked copy of it. What the
/// command line gave as an input or as words is masked there itself.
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

    /// <summary>Why a copy an agent was handed is left out where no seed of it there names it: no seed there, or none that names it.</summary>
    public const string UnseededWhy = "a copy an agent was handed that no seed of it names, which may be of a key store or a dotenv file";

    /// <summary>Why the run's temporary directory is left out.</summary>
    public const string TempWhy = "the run's temporary directory: what its launches and their children left as temp";

    /// <summary>Why a Claude Code launch's own temporary directory in a call's directory is left out (<see cref="OrchestratorLayout.IsLaunchTemp"/>).</summary>
    public const string LaunchTempWhy = "a Claude Code launch's own temporary directory: what it and its children left as temp, never masked";

    /// <summary>Why a cache of the run's codebase graph is left out.</summary>
    public const string GraphCacheWhy = "a cache of the run's codebase graph, made again from the tree";

    /// <summary>Why an entry whose name is no UTF-8 is left out, named by its bytes escaped (<see cref="HeldName.Said"/>).</summary>
    public const string NoUtf8Why = "a name that is no UTF-8, said by its bytes escaped, which the zip cannot name";

    /// <summary>Where the run keeps the contents of what its agents changed themselves, relative to its directory, to be followed by one's name.</summary>
    private const string ContentsFolder = OrchestratorLayout.OwnChangesDirectoryName + "/" + OrchestratorLayout.OwnContentsDirectoryName + "/";

    /// <summary>The commands that take <see cref="Option"/>: the three that drive a session of a run.</summary>
    public static IReadOnlyList<string> Commands { get; } = [FlowService.RunCommand, FlowService.ResumeCommand, FlowService.AnswerCommand];

    /// <summary>The names in the graph's directory that are its caches, made again from the tree: its database and its journal, its link by what an ask looks up, what an earlier release kept that in, the extracts with the marks of those found not to read, the agents' views with their index and its journal, and what the resolvers keep of each tree.</summary>
    public static IReadOnlyList<string> GraphCaches { get; } =
    [
        OrchestratorLayout.GraphManifestFileName,
        OrchestratorLayout.GraphJournalFileName,
        OrchestratorLayout.GraphSymbolsFileName,
        OrchestratorLayout.GraphSymbolsJournalFileName,
        OrchestratorLayout.GraphLookupsDirectoryName,
        OrchestratorLayout.GraphExtractsDirectoryName,
        OrchestratorLayout.GraphExtractsUnreadDirectoryName,
        OrchestratorLayout.GraphViewsDirectoryName,
        OrchestratorLayout.GraphViewsIndexFileName,
        OrchestratorLayout.GraphViewsIndexJournalFileName,
        OrchestratorLayout.GraphResolvedDirectoryName,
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
    /// and in a directory that is there or can be made, no file on its way, which is made now. What the path is - a
    /// directory, a file on its way, a link on its way to a file or to nothing - is the asker's, refused; a path no file can
    /// be at - text the platform cannot express, a name the system takes no file by, a link that leads round, told by the
    /// harness's own walk of the links on every system (<see cref="LookedFiles.KindOfNamed"/>) - is the
    /// command line's, a usage error, as it is for every option naming a file (<see cref="KnownCauses.Unwalked(Exception, int, Func{string, string})"/>);
    /// what the harness met looking at it or making its directory, and what git met saying whether a tree holds it, ends in
    /// its own code through the one owner of each (<see cref="KnownCauses.Unwalked(Exception, int, Func{string, string})"/>,
    /// <see cref="KnownCauses.UnplacedInOtherWords"/>, <see cref="KnownCauses.InOtherWords"/>), never as a refusal of the
    /// path; and so does what kept the repository the
    /// directory is in from being located - never taken for a directory in none, whose zip no check of the run's records or
    /// its work trees would hold (<see cref="LocateAsync"/>).
    /// </summary>
    /// <param name="path">Where the zip is asked to be written, as the front end was given it.</param>
    /// <param name="commandLine">The command line as it was typed, the tool's name first, for the manifest.</param>
    /// <param name="directory">The directory the command acts on; null where it names none that could be.</param>
    /// <param name="cancellationToken">Stops the look at the repository.</param>
    /// <returns>The refusal, saying nothing was started; null where the path holds, from then on the zip's <see cref="Target"/>.</returns>
    /// <exception cref="UntoldPathException">Where the path or the orchestrators lead cannot be told past a place; nothing was held.</exception>
    /// <exception cref="HarnessException">
    /// The path is none a file can be at (<see cref="HarnessExit.UsageError"/>); a relative path, where the current directory
    /// could not be read, in the code its one owner gives (<see cref="CurrentDirectory.Read"/>); what is on the zip's way could not be looked
    /// at or its directory made - a file failure the harness met (<see cref="HarnessExit.FileFailed"/>) - or git could not
    /// say whether a work tree of the run's holds it, or the repository the directory is in could not be located, in the
    /// code of what it met; nothing was held, saying nothing was started.
    /// </exception>
    public async Task<string?> CheckAsync(string path, IReadOnlyList<string> commandLine, string? directory, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(commandLine);

        string target;

        try
        {
            // The current directory is read only for a path relative to it, through the one owner of that read: a whole path
            // is held wherever the shell stands, even one standing in a directory since removed.
            target = CurrentDirectory.Whole(path, () => process.CurrentDirectory, Option, out var unread)
                ?? throw KnownCauses.InOtherWords(unread!, static why => $"{why} Nothing was started.");
        }
        catch (ArgumentException ex)
        {
            // The path's text alone: no disk is read to make it whole. Text the platform cannot express is the asker's path, as
            // a name the system takes no file by is at the look below - one rule of both.
            throw KnownCauses.Unwalked(ex, HarnessExit.UsageError, why => $"{Option} names '{path}', which is no path a file can be written at: {why.TrimEnd('.')}; name a file. Nothing was started.");
        }

        try
        {
            if (fileSystem.KindOfNamed(target) == PathKind.Directory)
            {
                return $"{Option} names '{target}', which is a directory; name the file the zip is written to. Nothing was started.";
            }
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            throw KnownCauses.Unwalked(ex, HarnessExit.UsageError, why => $"{Option} names '{target}', which could not be looked at: {why.TrimEnd('.')}; name a file that can be written. Nothing was started.");
        }

        var (repository, unlocated) = directory is null ? (null, null) : await LocateAsync(directory, cancellationToken).ConfigureAwait(false);

        if (unlocated is not null)
        {
            throw KnownCauses.InOtherWords(unlocated, why => $"{Option} names '{target}', and {Unlocated(directory!, why)}. Nothing was started.");
        }

        if (repository is not null && PathContainment.IsInsideOrSame(Resolved(repository.OrchestratorsDirectory), Resolved(target), PathCase.Compared))
        {
            return $"{Option} names '{target}', inside '{repository.OrchestratorsDirectory}', where every run keeps its own records; "
                + "name a file outside it. Nothing was started.";
        }

        var (there, below, unusable) = Nearest(target);

        if (unusable is not null)
        {
            return unusable;
        }

        if (repository is not null && await UnignoredInAsync(target, there, below, repository, cancellationToken).ConfigureAwait(false) is { } unignored)
        {
            return unignored;
        }

        var parent = Path.GetDirectoryName(target)!;

        try
        {
            fileSystem.CreateDirectory(parent);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            throw KnownCauses.UnplacedInOtherWords(ex, why => $"{Option} names '{target}', whose directory '{parent}' could not be made: {why.TrimEnd('.')}; name a file in a directory that can be. Nothing was started.");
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
    /// <param name="cancellationToken">Stops the reading of the configuration and the key slot, and the zip's put in place where it waits on a holder; the zip is written whole or not at all.</param>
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
    /// <param name="cancellationToken">Stops the reading of the configuration and the key slot, and the zip's put in place where it waits on a holder; the zip is written whole or not at all.</param>
    /// <exception cref="IOException">The zip could not be written; what was there before is as it was.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not write the zip; what was there before is as it was.</exception>
    public async Task WriteAsync(string target, OutputLogsEnd end, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(target);
        ArgumentNullException.ThrowIfNull(end);

        var (repository, unlocated) = end.Run?.Repository is { } run
            ? (run, null)
            : end.Directory is not null ? await LocateAsync(end.Directory, cancellationToken).ConfigureAwait(false) : (null, null);

        // What kept the repository from being located is said where the zip says why no mask stands for it and where it says
        // what of the configuration it holds, alike - never as no repository found: the zip is written whatever the end met.
        var unlocatedSaid = unlocated is null ? null : Unlocated(end.Directory!, ReportText.Sentence(KnownCauses.Meaning(unlocated).Message));
        var (built, masked, unmasked) = MaskOf(repository, unlocatedSaid);
        var bytes = built?.ReadByteForByte();
        var mask = unmasked is null ? built : GivenOn(end.CommandLine);
        var written = _clock.GetLocalNow();

        // The archive and each entry closed by the one frame of a write through what it closes: what ended the writing raised
        // as it came, never the close's failure after it - the archive's close writes its central directory, an entry's
        // its last block.
        fileSystem.WriteAtomic(target, stream => TemporaryBeside.Written(new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true, Encoding.UTF8), zip =>
        {
            var entries = new List<(string Path, long Size, string? Incomplete)>();
            var leftOut = new List<(string Path, string Why)>();

            if (end.Run is { } run)
            {
                AddRun(zip, run.Repository, run.Run, bytes, unmasked, written, entries, leftOut);
            }

            var config = repository is null ? null : Path.Combine(repository.MainHarnessDirectory, HarnessLayout.ConfigFileName);
            var configSaid = config is null ? unlocatedSaid ?? "no repository was found" : AddConfig(zip, config, bytes, written, entries);

            if (unmasked is not null && end.Run is not null)
            {
                leftOut.Add((ManifestName, $"the command's output and the run's open questions, in it: {unmasked}"));
            }

            var manifest = Manifest(end, run: end.Run, configSaid, masked, entries, leftOut, told: unmasked is null || end.Run is null);
            Mask(manifest, mask);

            var entry = zip.CreateEntry(ManifestName, CompressionLevel.Optimal);
            entry.LastWriteTime = written;
            TemporaryBeside.Written(entry.Open(), into => into.Write(Encoding.UTF8.GetBytes(manifest.ToJsonString(ReportJson.Options) + "\n")));
        }), cancellationToken);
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
    /// The nearest directory on the way to <paramref name="target"/> that is there - its links followed where git is asked
    /// from it - and the names below it, nearest first, still to be made; or why the path is refused: a file on its way,
    /// in which no directory can be made, or a link on its way that leads to nothing. A link on the way is told by where it
    /// leads, as every path the harness reads is (<see cref="IFileSystem.ResolveLinks(string)"/>): to a directory, the walk
    /// stops at it, git asked from where it leads; to a file, it is a file on the way; to nothing, no directory can be made
    /// through it - each of those two the asker's, refused. The one walk of the zip's way, linear in its depth.
    /// </summary>
    /// <exception cref="HarnessException">
    /// A place on the way could not be looked at - a file failure the harness met - or is none a file can be under: a link that
    /// leads round, a name the system takes no file by, a usage error (<see cref="KnownCauses.Unwalked(Exception, int, Func{string, string})"/>).
    /// </exception>
    /// <exception cref="UntoldPathException">Where a link on the way leads cannot be told past a place.</exception>
    private (string There, Stack<string> Below, string? Refusal) Nearest(string target)
    {
        var there = Path.GetDirectoryName(target)!;
        var below = new Stack<string>();

        try
        {
            for (var kind = fileSystem.KindOf(there); kind != PathKind.Directory; kind = fileSystem.KindOf(there))
            {
                if (kind == PathKind.Link)
                {
                    var leads = fileSystem.KindOf(fileSystem.ResolveLinks(there));

                    if (leads == PathKind.Directory)
                    {
                        break;
                    }

                    return (there, below, $"{Option} names '{target}', whose directory '{there}' is a link "
                        + (leads == PathKind.File ? "to a file" : "that leads to nothing")
                        + "; name a file in a directory that is there or can be made. Nothing was started.");
                }

                if (kind == PathKind.File)
                {
                    return (there, below, $"{Option} names '{target}', whose directory '{there}' is a file; name a file in a directory that is there or can be made. Nothing was started.");
                }

                if (Path.GetDirectoryName(there) is not { } up)
                {
                    break;
                }

                below.Push(Path.GetFileName(there));
                there = up;
            }
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            throw KnownCauses.Unwalked(ex, HarnessExit.UsageError, why => $"{Option} names '{target}', whose directory '{there}' could not be looked at: {why.TrimEnd('.')}; name a file in a directory that can be. Nothing was started.");
        }

        return (there, below, null);
    }

    /// <summary>
    /// Why <paramref name="target"/> is refused as a place in a tree of <paramref name="repository"/>'s (<see cref="IsTheRunsAsync"/>)
    /// that does not ignore it, as git reads it, a path the tree tracks never ignored; null where it is in no work tree, in
    /// one of another repository, which no run of this one hands or folds from, or in one that ignores it. Asked from
    /// <paramref name="there"/>, the nearest directory on its way that is there (<see cref="Nearest"/>), its links
    /// followed, for the zip's own may not be made yet.
    /// </summary>
    /// <exception cref="HarnessException">git could not say: in the code of what it met (<see cref="KnownCauses.InOtherWords"/>), saying nothing was started.</exception>
    private async Task<string?> UnignoredInAsync(string target, string there, Stack<string> below, HarnessLayout repository, CancellationToken cancellationToken)
    {
        try
        {
            if (await git.GetRepositoryRootAsync(there, cancellationToken).ConfigureAwait(false) is not { } tree)
            {
                return null;
            }

            // Only a tree the run hands its agents or folds from: every other work tree takes the zip.
            if (!await IsTheRunsAsync(tree, repository, cancellationToken).ConfigureAwait(false))
            {
                return null;
            }

            var relative = PathContainment.Forward(Path.GetRelativePath(tree, Path.Combine([Resolved(there), .. below, Path.GetFileName(target)])));

            if (await git.IsIgnoredAsync(tree, relative, cancellationToken, asTheIndexHolds: true).ConfigureAwait(false))
            {
                return null;
            }

            return $"{Option} names '{target}', inside the work tree '{tree}' of the repository's main checkout or an agent's, which "
                + "does not ignore it: it would be handed to the run's agents as uncommitted state; name a path outside the tree or "
                + "one git ignores. Nothing was started.";
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex) || KnownCauses.Answerable(ex) || ex is ProgramStartException)
        {
            throw KnownCauses.InOtherWords(ex, why => $"{Option} names '{target}', and git could not say whether a work tree holds it unignored: "
                + $"{why.TrimEnd('.')}; name a path outside every work tree, or one git ignores. Nothing was started.");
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

        if (PathContainment.AreSame(Resolved(common), Resolved(runs), PathCase.Compared))
        {
            return true;
        }

        return AgentRepositoryMark.Read(fileSystem, tree, place => GitDirectoryPins.WorkWritesOf(pins, place)) is { } mark
            && Path.IsPathFullyQualified(mark.MainCheckout)
            && PathContainment.AreSame(Resolved(mark.MainCheckout), Resolved(repository.MainCheckoutRoot), PathCase.Compared);
    }

    /// <summary>
    /// The repository <paramref name="directory"/> is in, null where it is in none; or what kept it from being located - a
    /// file the disk would not give, git missing or failing, a tree the locator refuses as one this tool runs nothing from,
    /// a place on its way the walk could not see past - for the caller to end in or to say, never taken for a directory in
    /// none, and never keeping the zip written at the end from being written.
    /// </summary>
    private async Task<(HarnessLayout? Repository, Exception? Unlocated)> LocateAsync(string directory, CancellationToken cancellationToken)
    {
        try
        {
            return (await repositories.LocateAsync(directory, cancellationToken).ConfigureAwait(false), null);
        }
        catch (Exception ex) when (KnownCauses.FileFailureOrUntoldPlace(ex) || KnownCauses.Answerable(ex) || ex is ProgramStartException)
        {
            return (null, ex);
        }
    }

    /// <summary>That the repository <paramref name="directory"/> is in could not be located, and <paramref name="why"/>.</summary>
    private static string Unlocated(string directory, string why) => $"the repository '{directory}' is in could not be located: {why.TrimEnd('.')}";

    /// <summary>
    /// <paramref name="path"/> with its links followed, as spelled where they lead round to themselves or it is no path the
    /// system takes: compared, never acted on - but never where it leads past a place the walk could not see past, a link it
    /// could not read or follow among them, which is raised, naming the place (<see cref="UntoldPathException"/>).
    /// </summary>
    private string Resolved(string path)
    {
        try
        {
            return fileSystem.ResolveLinks(path);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return path;
        }
    }

    /// <summary>
    /// The mask the zip is held to - the command's own and those its sessions kept their records through
    /// (<see cref="FlowRunReached.Masks"/>), never built again here - with how many secrets it masks, or why there is none;
    /// and, where none could be built, why the places the run keeps as they came are left out
    /// (<see cref="OrchestratorLayout.IsKeptAsItCame"/>).
    /// </summary>
    private (ActionValues? Mask, JsonObject Said, string? Unmasked) MaskOf(HarnessLayout? repository, string? unlocated)
    {
        var masks = reached.Masks();
        var why = masks switch
        {
            null when unlocated is not null => $"{unlocated}, so no configuration's secrets are known",
            null when repository is null => "no repository was found, so no configuration appoints a secret",
            null => "the command ended before it read the repository's configuration, so no mask of its secrets was built",
            { Unbuilt: { } unbuilt } => unbuilt,
            _ => null,
        };

        return why is null
            ? (masks!.Value.Mask, new JsonObject { ["secrets"] = masks.Value.Mask?.SecretNames.Count ?? 0 }, null)
            : (null, new JsonObject { ["secrets"] = 0, ["whyNone"] = why }, $"kept in the run as it came, and no mask of the run's records stands for the zip: {why}");
    }

    /// <summary>
    /// What masks the manifest where no mask of the configuration's secrets stands: every value the command line itself gave as
    /// an input or as a person's words, for one of them may be a secret nothing here can tell. Null where it gave none.
    /// </summary>
    private static ActionValues? GivenOn(IReadOnlyList<string> commandLine)
    {
        var given = new EnvironmentVariables();

        for (var at = 0; at < commandLine.Count; at++)
        {
            foreach (var option in new[] { "--input", "--text" })
            {
                var value = commandLine[at] == option && at + 1 < commandLine.Count ? commandLine[at + 1]
                    : commandLine[at].StartsWith($"{option}=", StringComparison.Ordinal) ? commandLine[at][(option.Length + 1)..]
                    : null;

                if (value is not null && (option == "--input" ? value[(value.IndexOf('=', StringComparison.Ordinal) + 1)..] : value) is { Length: > 0 } words)
                {
                    given[$"given{at.ToString(CultureInfo.InvariantCulture)}"] = words;
                }
            }
        }

        return given.Count == 0 ? null : new ActionValues(new EnvironmentVariables(), given);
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
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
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
                    catch (Exception ex) when (KnownCauses.FileFailure(ex))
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
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            leftOut.Add((path, $"could not be listed: {Why(ex)}"));
            return Enumerable.Empty<HeldName>().GetEnumerator();
        }
    }

    /// <summary>
    /// Why the entry at <paramref name="relative"/>, in the run's directory, is left out; null where it is kept. A place the
    /// run's layout marks as kept as it came (<see cref="OrchestratorLayout.IsKeptAsItCame"/>) is left out whole where
    /// <paramref name="unmasked"/> says why no mask stands for it, and a copy the run keeps by its digest alone - one an
    /// agent was handed, a side of what an agent changed itself - wherever <paramref name="copies"/> does not name it: a
    /// copy is kept only where a record that reads says it is of no key store.
    /// </summary>
    private static string? LeftOutBecause(string relative, HeldName entry, Copies copies, string? unmasked)
    {
        if (IsKeyStore(entry.Name) || copies.OfKeyStores.Contains(relative))
        {
            return KeyStoreWhy;
        }

        // Anything below an agent's copies that its seed does not name - a copy, or whatever else stands there - is left
        // out whole: what it holds no record says, so it may be a key store's bytes.
        if (relative.Split('/') is [OrchestratorLayout.AgentsDirectoryName, var agent, OrchestratorLayout.SharedDirectoryName, _, ..]
            && !copies.OfSeeds.Contains(relative))
        {
            return copies.Unseeded.TryGetValue(agent, out var unseeded) ? unseeded : UnseededWhy;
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

        if (entry.Kind == PathKind.Directory && OrchestratorLayout.IsLaunchTemp(relative))
        {
            return LaunchTempWhy;
        }

        var graph = OrchestratorLayout.GraphDirectoryName + "/";

        return relative.StartsWith(graph, StringComparison.Ordinal) && GraphCaches.Contains(relative[graph.Length..], StringComparer.Ordinal)
            ? GraphCacheWhy
            : null;
    }


    /// <summary>
    /// What the run keeps a copy of by its digest alone, as its records name it: the shared copy of each file an agent was
    /// handed, which the agent's seed names, and each content of what an agent changed itself, which the record of an entry
    /// of the run's ledger of its folds does. An agent whose seed does not read names none of its copies, and why is kept
    /// for each to be left out with; a failure no place made alone is so - a place, or a refusal carrying one, is raised.
    /// </summary>
    private Copies CopiesOf(OrchestratorLayout run)
    {
        var keyStores = new HashSet<string>(StringComparer.Ordinal);
        var seeds = new HashSet<string>(StringComparer.Ordinal);
        var unseeded = new Dictionary<string, string>(StringComparer.Ordinal);
        var changes = new HashSet<string>(StringComparer.Ordinal);

        static bool OfKeyStore(string path) => path.Split('/').Any(IsKeyStore);

        foreach (var agent in SafeAgents(run))
        {
            SeedRecord? seed;

            try
            {
                seed = store.ReadSeed(run, agent.Name);
            }
            catch (Exception ex) when (KnownCauses.Unplaced(ex))
            {
                unseeded[agent.Name] = $"a copy agent '{agent.Name}' was handed, whose seed '{agent.Place.SeedFile}' does not read, so whether it is of a key store or a dotenv file cannot be told: {Why(ex)}";
                continue;
            }

            foreach (var (path, digest) in seed?.Paths ?? [])
            {
                var copy = $"{OrchestratorLayout.AgentsDirectoryName}/{agent.Name}/{OrchestratorLayout.SharedDirectoryName}/{digest}";

                seeds.Add(copy);

                if (OfKeyStore(path))
                {
                    keyStores.Add(copy);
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

        return new Copies(keyStores, seeds, unseeded, changes);
    }

    /// <summary>What each entry of the run's ledger of its folds recorded its agent changed itself, of each whose record reads; none where the ledger does not.</summary>
    private List<FlowOwnChanges> SafeChanges(OrchestratorLayout run)
    {
        FlowFoldLedgerFile? folds;

        try
        {
            folds = store.ReadFolds(run);
        }
        catch (Exception ex) when (KnownCauses.Unplaced(ex))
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
            catch (Exception ex) when (KnownCauses.Unplaced(ex))
            {
                // Nothing says what its contents are, so they are left out, each with why.
            }
        }

        return changes;
    }

    /// <summary>The copies a run keeps by their digests alone, relative to its directory, as its records name them.</summary>
    /// <param name="OfKeyStores">Each that is of a key store or a dotenv file.</param>
    /// <param name="OfSeeds">Each copy an agent was handed that its seed names.</param>
    /// <param name="Unseeded">Why, for each agent whose seed does not read, none of its copies is named.</param>
    /// <param name="OfChanges">Each content of what an agent changed itself that a record names.</param>
    private sealed record Copies(IReadOnlySet<string> OfKeyStores, IReadOnlySet<string> OfSeeds, IReadOnlyDictionary<string, string> Unseeded, IReadOnlySet<string> OfChanges);

    /// <summary>
    /// The run's agents, each with its record where it reads; none where they cannot be listed for a failure no place made
    /// (<see cref="KnownCauses.Unplaced"/>) - a place the walk could not see past, or a refusal carrying one, raised, naming it.
    /// </summary>
    private IReadOnlyList<AgentEntry> SafeAgents(OrchestratorLayout run)
    {
        try
        {
            return store.Agents(run);
        }
        catch (Exception ex) when (KnownCauses.Unplaced(ex))
        {
            return [];
        }
    }

    /// <summary>Adds the configuration, read as the harness reads it, masked; what the manifest says of it.</summary>
    private string AddConfig(ZipArchive zip, string config, ActionValues? mask, DateTimeOffset written, List<(string Path, long Size, string? Incomplete)> entries)
    {
        var leftOut = new List<(string Path, string Why)>();

        if (!fileSystem.IsFileOrUnlooked(config))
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
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            leftOut.Add((path, $"could not be read: {Why(ex)}"));
            return false;
        }

        using (read)
        {
            var entry = zip.CreateEntry(path, CompressionLevel.Optimal);
            entry.LastWriteTime = written;
            TemporaryBeside.Written(entry.Open(), into =>
            {
                var (size, incomplete) = MaskedCopy(read, into, mask);
                entries.Add((path, size, incomplete));
            });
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
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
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
        List<(string Path, string Why)> leftOut,
        bool told)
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
            ["summary"] = told ? end.Summary : null,
            ["run"] = run is { } reached ? RunOf(reached.Run, told) : null,
            ["output"] = new JsonObject
            {
                ["json"] = end.Output.Json,
                ["document"] = told && end.Output.Document is { } document ? DocumentOf(document) : null,
                ["lines"] = new JsonArray([.. (told ? end.Output.Lines : []).Select(line => JsonValue.Create(line))]),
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

    /// <summary>What the manifest says of the run: its name, workflow, state, directory and open questions, as its records hold them, what each asks said only where <paramref name="told"/>.</summary>
    private JsonObject RunOf(OrchestratorLayout run, bool told)
    {
        var facts = SafeRead(() => store.ReadFlowState(run));
        var flow = SafeRead(() => store.ReadFlow(run));
        var questions = SafeRead(() => store.ReadFlowQuestions(run));

        // A question's step is said by its whole spelling, as every document of the run names it: read of the run's state,
        // and, where that does not read, spelt from the links the steps' own records keep - the records gone through once,
        // and only where a question needs them.
        var ids = FlowInstanceTree.Of(flow);
        FlowInstanceTree? kept = null;

        return new JsonObject
        {
            ["name"] = run.Name,
            ["workflow"] = facts?.Definition ?? SafeRead(() => store.ReadDefinition(run))?.Name,
            ["state"] = facts?.Status,
            ["directory"] = run.Directory,
            ["questions"] = new JsonArray([.. (questions?.Open ?? []).Select(question => (JsonNode)new JsonObject
            {
                ["id"] = question.Id,
                ["kind"] = question.Kind,
                ["step"] = question.RaisedBy?.Step is { } step ? ids.Reads(step) ? ids.Spelt(step) : (kept ??= KeptLinks(run)).Said(step) : null,
                ["question"] = told ? question.ProblemShown?.Happened : null,
            })]),
        };
    }

    /// <summary>
    /// The run's instances as the steps it keeps a record of link them - each the key it stands in and its own mark - for a
    /// run whose state does not read: each record read once, wherever the run keeps a step
    /// (<see cref="OrchestratorLayout.StepRoots"/>), and held by the one rule of which links hold (<see cref="FlowInstanceTree.Hold"/>),
    /// so a step is spelt where it is said, never from a spelling a record copies. A question names the agent that asked it,
    /// which is not always the one its step is kept in, so its step is looked up among them all; a place that cannot be
    /// listed, a record that does not read, or one an earlier release wrote, which links nothing, leaves out its own steps
    /// alone - said by the id the question names.
    /// </summary>
    private FlowInstanceTree KeptLinks(OrchestratorLayout run)
    {
        var kept = new List<(string Id, string? Parent, string? Mark)>();

        _ = SafeRead(() =>
        {
            foreach (var (_, root) in run.StepRoots(fileSystem))
            {
                foreach (var directory in SafeRead(() => OrchestratorLayout.StepDirectoriesIn(fileSystem, root)) ?? [])
                {
                    if (SafeRead(() => store.ReadStepRecord(Path.Combine(directory, OrchestratorLayout.StepRecordFileName))) is { Mark: not null } record)
                    {
                        kept.Add((record.Instance, record.Parent, record.Mark));
                    }
                }
            }

            return kept;
        });

        var tree = new FlowInstanceTree(keyed: true);
        _ = tree.Hold(kept);
        return tree;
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

    /// <summary>
    /// A record read for the manifest that must not fail it: null where it is not there or does not read for a failure no
    /// place made (<see cref="KnownCauses.Unplaced"/>) - a place the walk could not see past, or a refusal carrying one,
    /// raised, naming it.
    /// </summary>
    private static T? SafeRead<T>(Func<T?> read)
        where T : class
    {
        try
        {
            return read();
        }
        catch (Exception ex) when (KnownCauses.Unplaced(ex))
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
