using System.Globalization;
using System.Reflection;
using DssHarness.Core.Application;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;

namespace DssHarness.Core.Hosts;

/// <summary>What <c>update-tool</c> was asked to do.</summary>
/// <param name="Wait">Whether to wait for every DssHarness running on this machine to end, rather than be refused by one.</param>
/// <param name="ToolPath">The directory the tool is kept in, or <see langword="null"/> for this user's global tools.</param>
public sealed record ToolUpdateRequest(bool Wait = false, string? ToolPath = null);

/// <summary>The program this process is.</summary>
/// <remarks>
/// A seam, like the process table: what <c>update-tool</c> does turns on whether the process asking is the installed tool
/// itself, and a test says which without having to be it.
/// </remarks>
public interface IOwnProgram
{
    /// <summary>The file this process runs as, or <see langword="null"/> where the platform would not say.</summary>
    string? Path { get; }

    /// <summary>
    /// Loads everything this program would otherwise load from its own directory later, so nothing it has left to do asks
    /// for a file that is no longer there.
    /// </summary>
    void LoadWhole();
}

/// <inheritdoc cref="IOwnProgram"/>
public sealed class OwnProgram : IOwnProgram
{
    public string? Path => Environment.ProcessPath;

    public void LoadWhole()
    {
        foreach (var file in Directory.EnumerateFiles(AppContext.BaseDirectory, "*.dll"))
        {
            try
            {
                Assembly.LoadFrom(file);
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex) || ex is BadImageFormatException)
            {
                // Not an assembly - a native library the runtime loads its own way - or one already loaded from elsewhere.
            }
        }
    }
}

/// <summary>
/// Updates the DssHarness installed on this machine to the newest release, through the one door that is safe on a machine
/// several sessions share: only while no DssHarness runs there.
/// </summary>
/// <remarks>
/// <para>
/// Measured on a consumer's Windows host: a <c>dotnet tool update</c> typed by one session while another's commands were
/// running took the tool's shim away for ten seconds, failed, and put it back - twice - and every command typed
/// meanwhile, by anybody, found no tool. The update moves the installed version's directory aside before it writes the
/// new one, and Windows moves no directory a running program has loaded files from; elsewhere the move succeeds, and
/// takes the files from under whatever is running. So an update beside a running DssHarness is refused, each one named,
/// or waited for where asked - as a host's is refused by the machine that dispatches to it
/// (<see cref="HostInspector"/>).
/// </para>
/// <para>
/// The process that keeps this machine awake between commands (<see cref="HoldAwakeService"/>) is a DssHarness and no
/// work: the one whose hold stands for this user is ended by the hold's own owner (<see cref="HoldAwakeStore.End"/>) and
/// waited for, once nothing else runs, rather than kept clear of until its hours are up. Any other is counted.
/// </para>
/// <para>
/// The command asking is a DssHarness too. Typed by its name on Windows - as the installed tool is - it is itself what
/// stops the update, so there it changes nothing and says the command that does: the newest release run beside the
/// installed one by <c>dotnet tool exec</c>, as the program <c>dotnet</c>, from the package cache, holding none of the
/// installed files. Elsewhere the installed tool replaces its own files while it runs, having first loaded the whole
/// of itself. A DssHarness is told by the name of its program, as a host's is, so one kept elsewhere - a build from
/// source, a tool in a directory of its own - is counted too: wrongly, and safely.
/// </para>
/// <para>
/// Versions only move up, to the newest release nuget.org lists, from nuget.org alone
/// (<see cref="ToolPackage.Source"/>), and an update is said done only once the tool is listed as that release.
/// </para>
/// <para>
/// Two copies run beside the installed tool are each the program <c>dotnet</c>, so neither counts the other, and both
/// would change the same directory at once: the change is made under the machine-wide lock on the directory the tool is
/// kept in (<see cref="ProgramUpdate.TryHold"/>), and an update that finds it held changes nothing and is refused,
/// whether it was asked to wait or not: it read what is installed before the other changed it, and once waited it would
/// only make that change again.
/// </para>
/// </remarks>
public sealed class ToolUpdateService(
    IProcessTable processes,
    IProcessRunner processRunner,
    IPublishedToolVersions published,
    IToolIdentityProvider identity,
    IProcessIdentity process,
    IOwnProgram program,
    IDotnetCopies dotnets,
    IHostPlatform platform,
    IHarnessOutput output,
    HoldAwakeStore holds,
    Func<TimeSpan, CancellationToken, Task>? wait = null) : IUseCase
{
    /// <summary>The command, as it is typed and as it reports.</summary>
    public const string CommandName = "update-tool";

    /// <summary>The option that names a directory the tool is kept in.</summary>
    public const string ToolPathOption = "--tool-path";

    /// <summary>The option that waits for every DssHarness running on the machine to end.</summary>
    public const string WaitOption = "--wait";

    /// <summary>How often a wait looks at what the machine runs: reading the table asks every process of it, and on macOS starts a program.</summary>
    public static readonly TimeSpan LooksEvery = TimeSpan.FromSeconds(5);

    /// <summary>How often a wait says again who it waits for, as a leg waiting for its machine does.</summary>
    public static readonly TimeSpan SaidAgainEvery = LegAdmission.SaidAgainEvery;

    private readonly IProcessTable _processes = processes;
    private readonly IProcessRunner _processRunner = processRunner;
    private readonly IPublishedToolVersions _published = published;
    private readonly IToolIdentityProvider _identity = identity;
    private readonly IProcessIdentity _process = process;
    private readonly IOwnProgram _program = program;
    private readonly IDotnetCopies _dotnets = dotnets;
    private readonly IHostPlatform _platform = platform;
    private readonly IHarnessOutput _output = output;
    private readonly HoldAwakeStore _holds = holds;

    /// <summary>Whether this machine is Windows, whose process table and own program spell a path with either slash.</summary>
    private bool OnWindows => _platform.Current == PlatformId.Windows;
    private readonly Func<TimeSpan, CancellationToken, Task> _wait = wait ?? Task.Delay;

    /// <summary>The parts of the update sequence every program's updater shares, run over this service's own collaborators.</summary>
    private readonly ProgramUpdate _updates = new(processRunner, platform);

    /// <summary>
    /// The command that updates the installed tool from a copy of the newest release run beside it, as a refusal names
    /// it and as help does: one line, to type as it stands.
    /// </summary>
    /// <remarks>
    /// Without <c>--no-http-cache</c> the .NET 11 SDK asks no feed where the package cache holds any release: it runs the
    /// newest of those. Measured with 11.0.101 over a cache holding 0.6.18 alone, while nuget.org listed 0.8.0: 0.6.18 ran, with
    /// <c>@*</c> and with <c>--prerelease</c> too, and with <c>--no-http-cache</c> 0.8.0 did. The .NET 10 SDK, 10.0.116, asks
    /// the feed either way. A range is no cure: each SDK takes the lowest release in it.
    /// </remarks>
    /// <param name="request">The options it carries.</param>
    public static string FromBeside(ToolUpdateRequest request) => FromBeside(request, null);

    /// <summary><see cref="FromBeside(ToolUpdateRequest)"/>, naming the release to run where the newest is known.</summary>
    /// <param name="request">The options it carries.</param>
    /// <param name="release">The newest release; <see langword="null"/> leaves dotnet to ask for it.</param>
    private static string FromBeside(ToolUpdateRequest request, SemanticVersion? release)
    {
        ArgumentNullException.ThrowIfNull(request);

        return string.Join(
            ' ',
            [
                HostInspector.DotnetProgram, "tool", "exec", release is null ? ToolPackage.Id : $"{ToolPackage.Id}@{release}", "--yes", "--no-http-cache", "--source", ToolPackage.Source, "--", CommandName,
                .. request.ToolPath is { } path ? new[] { ToolPathOption, OrchestrationReports.Argument(path) } : [],
                .. request.Wait ? new[] { WaitOption } : [],
            ]);
    }

    /// <summary>
    /// What a running DssHarness was asked, read from its <paramref name="commandLine"/> as the word after its program,
    /// or <see langword="null"/> where that is no command's name. Nothing else of the line is ever repeated: an input's
    /// value may be on it.
    /// </summary>
    /// <param name="commandLine">The command line, where the platform exposes one.</param>
    public static string? AskedOf(string? commandLine)
    {
        if (string.IsNullOrWhiteSpace(commandLine))
        {
            return null;
        }

        var line = commandLine.TrimStart();
        var rest = line[0] == '"'
            ? line.IndexOf('"', 1) is var close and > 0 ? line[(close + 1)..] : string.Empty
            : line.IndexOfAny([' ', '\t']) is var space and > 0 ? line[space..] : string.Empty;
        var word = rest.Split([' ', '\t'], 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault();

        return word is { Length: > 0 } && char.IsAsciiLetterLower(word[0]) && word.All(letter => char.IsAsciiLetterLower(letter) || letter == '-')
            ? word
            : null;
    }

    /// <summary>Updates the installed tool, or says why it was not.</summary>
    /// <param name="request">What the command was asked to do.</param>
    /// <param name="cancellationToken">Stops what comes before the update - the readings, a wait - and never the update once it has begun.</param>
    public async Task<CommandOutcome> RunAsync(ToolUpdateRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var kept = request.ToolPath is { } path ? $"'{path}'" : "this user's global tools";
        var sdks = await SdksAsync(cancellationToken).ConfigureAwait(false);
        var listing = await ListAsync(sdks.Dotnet, request, cancellationToken).ConfigureAwait(false);

        if (!listing.Succeeded || !HostProbes.TryReadToolVersion(listing.StandardOutput, ToolPackage.Id, out var installed))
        {
            // A dotnet with no SDK runs programs and lists no tools: what it lacks is said, not its words about a command it has none of.
            return sdks is { Enough: false, Listing.Succeeded: true }
                ? NoSdk($"{ToolPackage.Id} in {kept} was not updated", sdks)
                : new CommandOutcome(HarnessExit.CommandFailed, HostProbes.Failure($"the .NET tools in {kept} could not be listed, so nothing was changed", listing));
        }

        var (aim, untold) = await TargetAsync(installed, kept, cancellationToken).ConfigureAwait(false);

        if (aim is not { } target)
        {
            return new CommandOutcome(HarnessExit.CommandFailed, untold!);
        }

        if (installed is not null && SemanticVersion.TryParse(installed, out var held) && SemanticVersion.Compare(held, target) >= 0)
        {
            return CommandOutcome.Ok($"{ToolPackage.Id} {installed} in {kept} is the newest release: nothing to update");
        }

        var move = installed is null ? $"{ToolPackage.Id} {target} was not installed in {kept}" : $"{ToolPackage.Id} in {kept} was not updated from {installed} to {target}";
        var table = await _processes.ReadAsync(cancellationToken).ConfigureAwait(false);
        var ended = new HashSet<string>(StringComparer.Ordinal);
        var look = Look(table, ended);
        var running = look.Working;
        var lookedAgain = false;

        // An SDK list that could not be read says nothing of what is there: the trial below, or dotnet itself, does.
        if (!sdks.Enough && sdks.Listing.Succeeded)
        {
            return NoSdk(move, sdks);
        }

        if (OnWindows && ToolPackage.IsCommand(_program.Path, OnWindows))
        {
            return new CommandOutcome(
                HarnessExit.Refused,
                $"{move}: Windows replaces no program while it runs, and this command is itself a {ToolPackage.Id} running on this machine. Nothing was changed.",
                [
                    "Run the update from a copy of the newest release beside the installed one, which this does without installing it:",
                    "  " + FromBeside(request, target),
                    $"Type it in a directory with no global.json at or above it that names an SDK older than {ToolPackage.MinimumSdkMajor}.",
                    .. Named($"{Count(running)} on this machine, which that command waits for with {WaitOption}, and is refused by without it:", running),
                    .. running.Count == 0 ? [] : Unread(table),
                ]);
        }

        // What is not there is replaced by nothing, so nothing is tried ahead of it.
        var tried = installed is null;

        while (!tried || look.Working.Count > 0 || look.Holding.Count > 0)
        {
            running = look.Working;

            // Before anybody is waited for, and never beside a DssHarness that refuses the update as it stands; the machine is
            // looked at again after it, for the trial took as long as a download.
            if (!tried && (request.Wait || running.Count == 0))
            {
                tried = true;

                if (await WhyNotStartedAsync(sdks.Dotnet, request, kept, move, target.ToString(), cancellationToken).ConfigureAwait(false) is { } unstarted)
                {
                    return unstarted;
                }

                look = Look(await _processes.ReadAsync(cancellationToken).ConfigureAwait(false), ended);
                continue;
            }

            if (running.Count == 0)
            {
                if (End(look.Holding, ended) is { } why)
                {
                    return new CommandOutcome(
                        HarnessExit.Refused,
                        $"{move}: {string.Join(", ", look.Holding.Select(Describe))} keeps this machine awake between commands, and its hold "
                        + $"could not be ended: {why}. Nothing was changed.");
                }

                look = await HoldGoneAsync(ended, cancellationToken).ConfigureAwait(false);
                continue;
            }

            // This user's own holds alone, none of them the one that stands: one just replaced or just ended goes at its
            // process's next look at its state, so they are looked at once more past it before they are called work.
            if (!request.Wait && !lookedAgain && running.All(one => HoldAwakeService.GenerationOf(one.CommandLine) is not null))
            {
                lookedAgain = true;
                await _wait(HoldAwakeService.PollInterval, cancellationToken).ConfigureAwait(false);
                look = Look(await _processes.ReadAsync(cancellationToken).ConfigureAwait(false), ended);
                continue;
            }

            if (!request.Wait)
            {
                return new CommandOutcome(
                    HarnessExit.Refused,
                    $"{move}: {Count(running)} on this machine, and an update beside one fails where a running program cannot be replaced, "
                    + "takes its files from under it where one can, and leaves no tool to find for whatever is typed meanwhile. Nothing was changed.",
                    [.. running.Select(one => "  " + Describe(one)), .. Unread(look.Table), RunAgain]);
            }

            // A table read by names alone names no process's parent: a wait asked from inside one of these could not be
            // told from one that ends, and would be waited on for good without a word.
            if (ProgramUpdate.Unread(look.Table, "which process started which") is { } unread)
            {
                return new CommandOutcome(
                    HarnessExit.Refused,
                    $"{move}: {Count(running)} on this machine, and {unread} so "
                    + "a wait asked from inside one of them could not be told from one that ends. Nothing was changed.",
                    [.. running.Select(one => "  " + Describe(one)), "Run again once each has ended."]);
            }

            if (_updates.StartedThis(look.Table, running, _process.CurrentId) is { } parent)
            {
                return new CommandOutcome(
                    HarnessExit.Refused,
                    $"{move}: this command was started by a {ToolPackage.Id} that is still running, {Describe(parent)}, which an update would "
                    + "take the files of, and which a wait from inside it would never see end. Nothing was changed: run it once that command has ended.");
            }

            var moving = installed is null ? $"install {ToolPackage.Id} {target} in {kept}" : $"update {ToolPackage.Id} in {kept} from {installed} to {target}";

            look = await WaitAsync(moving, running, ended, cancellationToken).ConfigureAwait(false);
        }

        return await ChangeAsync(sdks.Dotnet, request, kept, move, installed, target.ToString()).ConfigureAwait(false);
    }

    /// <summary>What a refusal over running processes ends with.</summary>
    private const string RunAgain = $"Run again once each has ended, or with {WaitOption} to wait for them.";

    /// <summary>What an update begun and not finished ends with, where nothing that started while it ran stands in the way.</summary>
    private const string UnfinishedAgain = "It was begun and not finished; running it again can finish it.";

    /// <summary>
    /// The release the tool is moved to, or why there is none to move it to. It is the newest nuget.org lists; or, where
    /// the feed does not say, the copy running where that is a release newer than what is installed - run from its
    /// package, as <c>dotnet tool exec</c> runs one - which is then said, with why the feed did not: the tool is moved to
    /// a release nobody named.
    /// </summary>
    private async Task<(SemanticVersion? Target, string? Untold)> TargetAsync(string? installed, string kept, CancellationToken cancellationToken)
    {
        var copy = SemanticVersion.TryParse(_identity.Current.Version, out var running) ? running : null;
        var held = SemanticVersion.TryParse(installed, out var listed) ? listed : null;
        var holds = installed is null ? $"{ToolPackage.Id} is not installed in {kept}" : $"{ToolPackage.Id} {installed} is installed in {kept}";

        if ((held ?? copy) is not { } from)
        {
            // No fault of the feed's, which was never asked: said as what it is.
            var own = $"this copy's own version, '{_identity.Current.Version}',";

            return (
                null,
                $"which release of {ToolPackage.Id} is the newest was not asked of nuget.org, so nothing was changed: {holds}, and "
                + $"{(installed is null ? $"{own} is not" : $"neither '{installed}' nor {own} is")} one a release can be told newer than");
        }

        var answer = await _published.NewestAsync(from, cancellationToken).ConfigureAwait(false);

        if (answer.Newest is { } newest)
        {
            return (newest, null);
        }

        var unanswered = $"nuget.org did not say which release of {ToolPackage.Id} is the newest - {answer.Untold} -";

        if (copy is { IsPrerelease: false } && (held is null || SemanticVersion.Compare(copy, held) > 0))
        {
            _output.Info(
                CommandName,
                $"{unanswered} so the release this copy is, {copy}, is the one {(held is null ? "installed" : $"the {held} installed is moved to")}");

            return (copy, null);
        }

        return (null, $"{unanswered} so nothing was changed: {holds}");
    }

    /// <summary>
    /// Installs the tool, or updates it, and says so once it is listed as the release it was moved to; or, where another
    /// update of the place the tool is kept holds its lock, changes nothing and says so.
    /// </summary>
    /// <remarks>
    /// Never stopped by this command once it has begun, nor is the reading of what it left: an update cut off part way
    /// leaves a machine with no tool, or half of one, and a command that then says nothing of which. An interruption
    /// that reaches dotnet itself, as one typed at a terminal can, is read back as any failure is. dotnet is waited for to
    /// its end, however long it takes, and told every few minutes while it lasts; the command line waits for this as for
    /// any command past its point of no return (<see cref="PointOfNoReturn"/>). The lock is taken before anything is said or loaded: an update
    /// refused by it has begun nothing.
    /// </remarks>
    private async Task<CommandOutcome> ChangeAsync(string dotnet, ToolUpdateRequest request, string kept, string move, string? installed, string target)
    {
        var (verb, doing, did) = installed is null
            ? ("install", $"installing {ToolPackage.Id} {target} in {kept}", $"installed {ToolPackage.Id} {target} in {kept}")
            : ("update", $"updating {ToolPackage.Id} in {kept} from {installed} to {target}", $"updated {ToolPackage.Id} in {kept} from {installed} to {target}");

        using var held = _updates.TryHold(ToolPackage.KeptIn(request.ToolPath, _platform.HomeDirectory));

        if (held is null)
        {
            return Another(move, kept);
        }

        // Where this process is the installed tool, its files are about to be replaced under it.
        if (ToolPackage.IsCommand(_program.Path, OnWindows))
        {
            _program.LoadWhole();
        }

        _output.Info(CommandName, doing);

        var change = await _updates
            .ChangeAsync(
                held,
                new ProcessRequest
                {
                    FileName = dotnet,
                    Arguments = ToolPackage.ChangeArguments(verb, target, request.ToolPath),
                    WorkingDirectory = _platform.HomeDirectory,
                },
                ListRequest(dotnet, request.ToolPath),
                listing => HostProbes.TryReadToolVersion(listing, ToolPackage.Id, out var release)
                    ? ListedRelease.Read(release)
                    : ListedRelease.Unreadable,
                ProgramWait.Told(_output, CommandName))
            .ConfigureAwait(false);

        var (ran, listing, reading) = change;
        var now = reading.Release;

        // What the machine now runs, in dotnet's own listing - or why that is not known, in dotnet's own words. A
        // listing read whole that does not hold the tool says so: that is what the machine now runs.
        string? unknown = !listing.Succeeded
            ? HostProbes.Failure("its tools could not be listed", listing)
            : !reading.Readable ? "what dotnet listed is not something this build reads" : null;
        var listed = now is null ? "not listed there" : $"listed there as {now}";
        var since = unknown is null ? $"it is {listed} since" : $"what is listed there since is not known: {unknown}";

        if (!ran.Succeeded)
        {
            var started = _updates.Running(
                await _processes.ReadAsync(CancellationToken.None).ConfigureAwait(false),
                one => ToolPackage.IsCommand(one.Name, OnWindows),
                _process.CurrentId);

            // dotnet says a feed it did not reach in the machine's own language, with no code a reader could match
            // (measured on a machine set to Portuguese), and it is waited for to its own end, so what it refused and what
            // ended it part way - a signal from outside - read alike, by the code it ended with.
            var code = ProgramUpdate.FailedExit(ran, unreached: false, HarnessExit.CommandFailed);

            return new CommandOutcome(
                code,
                HostProbes.Failure($"{doing} failed", ran),
                [
                    .. Named($"{Count(started, "started")} on this machine while it ran, which is what stops an update:", started),
                    unknown is null ? $"{ToolPackage.Id} is {listed} since." : $"What is listed there since is not known: {ReportText.Sentence(unknown)}",
                    .. started.Count > 0 ? new[] { RunAgain } : code == HarnessExit.Incomplete ? new[] { UnfinishedAgain } : [],
                ]);
        }

        return now == target
            ? CommandOutcome.Ok($"{did}, and {since}")
            : new CommandOutcome(HarnessExit.CommandFailed, $"dotnet said it {did}, and {since}");
    }

    /// <summary>Waits until no DssHarness runs on this machine, saying who it waits for as it starts and every so often.</summary>
    private async Task<Running> WaitAsync(string moving, IReadOnlyList<SampledProcess> running, HashSet<string> ended, CancellationToken cancellationToken)
    {
        Running look;
        var waited = TimeSpan.Zero;

        _output.Info(CommandName, $"waiting to {moving} until {Awaited(running)}");

        do
        {
            await _wait(LooksEvery, cancellationToken).ConfigureAwait(false);

            waited += LooksEvery;
            look = Look(await _processes.ReadAsync(cancellationToken).ConfigureAwait(false), ended);
            running = look.Working;

            if (running.Count > 0 && waited >= SaidAgainEvery)
            {
                waited = TimeSpan.Zero;
                _output.Info(CommandName, $"still waiting to {moving} until {Awaited(running)}");
            }
        }
        while (running.Count > 0);

        _output.Info(CommandName, look.Holding.Count == 0
            ? $"no {ToolPackage.Id} is running on this machine now"
            : $"no {ToolPackage.Id} but the one that keeps this machine awake between commands is running on it now");

        return look;
    }

    /// <summary>
    /// What <paramref name="table"/> shows of this machine's DssHarness processes, but for this one: those at work, and
    /// those that keep it awake between commands for the hold that stands for this user, or for one <paramref name="ended"/>
    /// here. A hold is told by its generation, which its process carries on its line, so another user's - or one kept
    /// elsewhere, which nothing here can end - is counted among those at work.
    /// </summary>
    private Running Look(ProcessTableReading table, HashSet<string> ended)
    {
        var running = _updates.Running(table, one => ToolPackage.IsCommand(one.Name, OnWindows), _process.CurrentId);
        var standing = running.Any(one => HoldAwakeService.GenerationOf(one.CommandLine) is not null) ? _holds.Read()?.Generation : null;
        var holding = running
            .Where(one => HoldAwakeService.GenerationOf(one.CommandLine) is { } generation && (generation == standing || ended.Contains(generation)))
            .ToList();

        return new Running(table, [.. running.Except(holding)], holding);
    }

    /// <summary>Ends the hold <paramref name="holding"/> keeps, where it is not <paramref name="ended"/> already; why it could not be, where it could not.</summary>
    private string? End(IReadOnlyList<SampledProcess> holding, HashSet<string> ended)
    {
        var generations = holding.Select(one => HoldAwakeService.GenerationOf(one.CommandLine)!).ToList();

        if (generations.TrueForAll(ended.Contains))
        {
            return null;
        }

        // The one that stands as it is ended, where another command left it since the look, ends with it.
        var standing = _holds.Read()?.Generation;

        if (_holds.End() is { } why)
        {
            return why;
        }

        ended.UnionWith(standing is null ? generations : [.. generations, standing]);
        _output.Info(CommandName, $"ended the hold that keeps this machine awake between commands, and waits for {string.Join(", ", holding.Select(Describe))} to end");

        return null;
    }

    /// <summary>
    /// Waits until the processes of the holds <paramref name="ended"/> have gone, each stopping as it next reads its state,
    /// saying every so often which are left.
    /// </summary>
    private async Task<Running> HoldGoneAsync(HashSet<string> ended, CancellationToken cancellationToken)
    {
        var waited = TimeSpan.Zero;

        while (true)
        {
            await _wait(HoldAwakeService.PollInterval, cancellationToken).ConfigureAwait(false);

            waited += HoldAwakeService.PollInterval;

            var look = Look(await _processes.ReadAsync(cancellationToken).ConfigureAwait(false), ended);

            if (look.Working.Count > 0 || look.Holding.Count == 0 || look.Holding.Any(one => !ended.Contains(HoldAwakeService.GenerationOf(one.CommandLine)!)))
            {
                return look;
            }

            if (waited >= SaidAgainEvery)
            {
                waited = TimeSpan.Zero;
                _output.Info(CommandName, $"still waits for {string.Join(", ", look.Holding.Select(Describe))} to end, whose hold was ended");
            }
        }
    }

    /// <summary>This machine's DssHarness processes but for this one, as one look found them.</summary>
    /// <param name="Table">The machine's processes, as it was read.</param>
    /// <param name="Working">Those an update is kept from.</param>
    /// <param name="Holding">Those that keep the machine awake between commands, which an update ends.</param>
    private sealed record Running(ProcessTableReading Table, IReadOnlyList<SampledProcess> Working, IReadOnlyList<SampledProcess> Holding);

    /// <summary>
    /// The <c>dotnet</c> the update is made with (<see cref="DotnetSdks{T}"/>), by its path, or by its name where none was
    /// found, so starting it says so. Every one is run in the home directory: a <c>global.json</c> above the directory this
    /// command is typed in names the SDK of that repository's builds, which may be older than the tool runs on.
    /// </summary>
    private Task<DotnetSdks<string>> SdksAsync(CancellationToken cancellationToken)
    {
        var copies = _dotnets.Here();

        return DotnetSdks<string>.ChooseAsync(
            copies is [var first, ..] ? first : HostInspector.DotnetProgram,
            () => Task.FromResult<IReadOnlyList<string>>([.. copies.Skip(1)]),
            dotnet => RunAsync(dotnet, ["--list-sdks"], "to list its SDKs", cancellationToken));
    }

    /// <summary>Runs <paramref name="program"/> in the home directory, waited for to its end and told while it lasts.</summary>
    private Task<ProcessResult> RunAsync(string program, IReadOnlyList<string> arguments, string what, CancellationToken cancellationToken)
        => ProgramWait.ToItsEndAsync(
            token => _processRunner
                .RunAsync(new ProcessRequest { FileName = program, Arguments = arguments, WorkingDirectory = _platform.HomeDirectory }, token)
                .SayingUnreached($"'{program} {string.Join(' ', arguments)}'", line => _output.Warn(CommandName, line)),
            $"'{program}' {what}",
            ProgramWait.Told(_output, CommandName),
            clock: null,
            cancellationToken);

    /// <summary>That no SDK here is new enough to install or run the tool, naming those there are.</summary>
    private static CommandOutcome NoSdk(string move, DotnetSdks<string> sdks)
        => new(
            HarnessExit.ToolMissing,
            $"{move}: it needs the .NET {ToolPackage.MinimumSdkMajor} SDK, and this machine has {sdks.Versions}. Nothing was changed.",
            [Again]);

    /// <summary>What an update refused for want of a .NET ends with.</summary>
    private static readonly string Again = $"To update it, {ToolTrial.Remedy}, and run this again.";

    /// <summary>That another update holds the lock on the place the tool is kept.</summary>
    private static CommandOutcome Another(string move, string kept)
        => new(
            HarnessExit.Refused,
            $"{move}: another update is changing {kept} on this machine, and two at once would each write over what the "
            + "other is writing. Nothing was changed.",
            ["Run again once it has ended."]);

    /// <summary>
    /// What stops the update where <paramref name="version"/> does not run on this machine, or <see langword="null"/> where it
    /// does: put in a directory of its own by the very <c>dotnet</c> that would update the tool, and started from it as the
    /// installed one is, so its program looks for .NET where the installed one's will - in the directory <c>DOTNET_ROOT</c>
    /// names, else where the system registers one, else where the system's installer puts it. Taken away again, whatever it
    /// said. Made under the lock on the place the tool is kept, so two updates of it never share the directory.
    /// </summary>
    private async Task<CommandOutcome?> WhyNotStartedAsync(string dotnet, ToolUpdateRequest request, string kept, string move, string version, CancellationToken cancellationToken)
    {
        var place = ToolPackage.KeptIn(request.ToolPath, _platform.HomeDirectory);

        using var held = _updates.TryHold(place);

        if (held is null)
        {
            return Another(move, kept);
        }

        // Its own for each place the tool is kept in: two places are updated beside each other.
        var directory = Path.Combine([_platform.HomeDirectory, .. ToolPackage.TrialFromHome($"{version}-{FileContentHash.HalfOf(FileContentHash.OfText(_updates.LockName(place)))}")]);

        _output.Info(CommandName, $"trying {ToolPackage.Id} {version} beside the installed one, in '{directory}'");

        var put = await RunAsync(dotnet, ToolPackage.TrialArguments(version, directory), $"to put {ToolPackage.Id} {version} there", cancellationToken).ConfigureAwait(false);

        if (!put.Succeeded)
        {
            return ToolTrial.SdkTooOld(put)
                ? new CommandOutcome(
                    HarnessExit.ToolMissing,
                    $"{move}: it is built for a newer .NET than the SDK '{dotnet}' runs. Nothing was changed.",
                    [Again])
                : new CommandOutcome(
                    ProgramUpdate.FailedExit(put, unreached: false, HarnessExit.CommandFailed),
                    HostProbes.Failure($"{move}: putting it beside the installed one to try it failed, and nothing was changed", put));
        }

        ProcessResult started;

        try
        {
            started = await RunAsync(Path.Combine(directory, ToolPackage.ProgramOn(OnWindows)), ["--version"], "to say its version", cancellationToken).ConfigureAwait(false);
        }
        catch (ProgramStartException ex)
        {
            started = ProcessResult.NotRun(ex.Message);
        }

        var over = await RunAsync(dotnet, ToolPackage.TrialOverArguments(directory), $"to take away the {ToolPackage.Id} tried", cancellationToken).ConfigureAwait(false);

        if (!over.Succeeded)
        {
            _output.Warn(CommandName, HostProbes.Failure($"the {ToolPackage.Id} tried in '{directory}' could not be taken away", over));
        }

        return ToolTrial.Runs(started, version)
            ? null
            : new CommandOutcome(
                HarnessExit.ToolMissing,
                HostProbes.Failure($"{move}: it was put beside the installed one and does not run on this machine, so nothing was changed", started),
                [Again]);
    }

    /// <summary>Lists what is installed, waited for to its end and told while it lasts.</summary>
    private Task<ProcessResult> ListAsync(string dotnet, ToolUpdateRequest request, CancellationToken cancellationToken)
        => ProgramWait.ToItsEndAsync(
            token => _processRunner.RunAsync(ListRequest(dotnet, request.ToolPath), token).SayingUnreached(Listing(request.ToolPath), line => _output.Warn(CommandName, line)),
            "dotnet to list the installed tools",
            ProgramWait.Told(_output, CommandName),
            clock: null,
            cancellationToken);

    /// <summary>The listing, by its command line, as what its stop could not reach or end is said of it.</summary>
    private static string Listing(string? toolPath) => $"'{HostInspector.DotnetProgram} {string.Join(' ', ToolPackage.ListArguments(toolPath))}'";

    /// <summary>The one request that lists what is installed, wherever the update reads it: before it begins, and since it changed.</summary>
    private ProcessRequest ListRequest(string dotnet, string? toolPath) => new()
    {
        FileName = dotnet,
        Arguments = ToolPackage.ListArguments(toolPath),
        WorkingDirectory = _platform.HomeDirectory,
    };

    /// <summary>
    /// That <paramref name="table"/> was read by names alone, and why, where it was: what each process was asked is then
    /// missing from its line, and said to be rather than left to look like a process that was asked nothing.
    /// </summary>
    private static IEnumerable<string> Unread(ProcessTableReading table)
        => table.Degraded is { } why ? [$"What each was asked could not be read: {ReportText.Sentence(why)}"] : [];

    /// <summary>Each of <paramref name="running"/> on a line of its own, under <paramref name="heading"/>; nothing where there is none.</summary>
    private static IEnumerable<string> Named(string heading, IReadOnlyList<SampledProcess> running)
        => running.Count == 0 ? [] : [heading, .. running.Select(one => "  " + Describe(one))];

    /// <summary>A DssHarness as a line names it: its process, and the command it was asked where its line says one.</summary>
    /// <param name="one">The process.</param>
    internal static string Describe(SampledProcess one)
        => string.Create(CultureInfo.InvariantCulture, $"pid {one.Id}") + (AskedOf(one.CommandLine) is { } asked ? $" ({ToolPackage.Command} {asked})" : string.Empty);

    private static string Count(IReadOnlyList<SampledProcess> running, string doing = "running")
        => running.Count == 1
            ? $"1 {ToolPackage.Id} process {(doing == "running" ? "is running" : doing)}"
            : string.Create(CultureInfo.InvariantCulture, $"{running.Count} {ToolPackage.Id} processes {(doing == "running" ? "are running" : doing)}");

    private static string Awaited(IReadOnlyList<SampledProcess> running)
        => (running.Count == 1
                ? $"1 {ToolPackage.Id} process on this machine has ended: "
                : string.Create(CultureInfo.InvariantCulture, $"{running.Count} {ToolPackage.Id} processes on this machine have ended: "))
            + string.Join(", ", running.Select(Describe));
}
