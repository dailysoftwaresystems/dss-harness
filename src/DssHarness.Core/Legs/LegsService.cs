using System.Diagnostics.CodeAnalysis;
using System.Runtime.ExceptionServices;
using DssHarness.Core.Build;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Projects;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Sync;
using DssHarness.Core.Worktrees;

namespace DssHarness.Core.Legs;

/// <summary>The exit code <c>legs</c> uses for an answer of "no".</summary>
/// <remarks>
/// From the range reserved for a command's own contract, like <see cref="Git.VerifyGitStatus"/>: a leg
/// that cannot run is what the command was asked to find out, not a failure of the command.
/// </remarks>
public static class LegsExit
{
    /// <summary>A leg named with <c>--legs</c> cannot run, or no selected leg can.</summary>
    public const int Unavailable = 1;
}

/// <summary>What checking the selected legs found.</summary>
/// <param name="Placements">Where each selected leg runs, or why it cannot, in selection order.</param>
/// <param name="Hosts">Every host that was measured.</param>
/// <param name="Named">Whether the legs were named with <c>--legs</c>.</param>
public sealed record LegsReport(IReadOnlyList<LegPlacement> Placements, IReadOnlyList<HostReport> Hosts, bool Named)
{
    /// <summary>
    /// The host this machine is to the machine that dispatched the legs here, or <see langword="null"/>
    /// where this machine placed them itself.
    /// </summary>
    public HostId? Here { get; init; }

    /// <summary>Where this run's own legs work, as the command asked: beside <see cref="Here"/>, so placement and room agree.</summary>
    public LocalTrees LocalTrees { get; init; }

    /// <summary>
    /// Whether a leg another machine runs works in a copy of its own there (<see cref="LegWorkload.CopyOnHosts"/>): as the
    /// command's workload says, beside <see cref="LocalTrees"/>, so placement and room agree.
    /// </summary>
    public bool CopyOnHosts { get; init; }

    /// <summary>
    /// Whether the check passed. A leg named with <c>--legs</c> that cannot run fails it, because it
    /// was asked for; one that was merely declared does not, because a switched-off machine is normal.
    /// Either way at least one leg must be able to run, or nothing would - and a leg turned away
    /// through a defect in this tool fails it, named or not.
    /// </summary>
    public bool Passed => Placements.Any(placement => placement.Runnable)
        && (!Named || Placements.All(placement => placement.Runnable))
        && Defect is null;

    /// <summary>
    /// A leg this survey turned away through a defect of its own - a host never asked about a program
    /// the leg starts - or <see langword="null"/> when there is none.
    /// </summary>
    /// <remarks>
    /// Never passed over as a machine that happens to be off: whether the leg could run was never
    /// established, and a survey that did not ask must not read as one that looked.
    /// </remarks>
    public LegPlacement? Defect => Placements.FirstOrDefault(placement => !placement.Runnable && placement.Verdict == LegVerdict.Poisoned);

    /// <summary>
    /// What a check that did not pass (<see cref="Passed"/>) ends with, for every command that makes it: a defect's code; incomplete
    /// where a leg's host was left lost as it was asked, since whether that one takes it was never established; else that a leg
    /// cannot run.
    /// </summary>
    public int FailedExitCode => Defect is not null ? Verdicts.ExitCodeFor(LegVerdict.Poisoned)
        : Placements.Any(placement => placement.LeftLost) ? HarnessExit.Incomplete
        : LegsExit.Unavailable;
}

/// <summary>
/// Finds where each selected leg can run before anything runs. It measures the hosts that could run
/// them, bringing DssHarness on each to this machine's build, and places each leg on the first host
/// that provides its operating system, its processor and its emulator - turning it away there when
/// that host lacks a program the command requires.
/// </summary>
/// <param name="contextLoader">Reads the repository and its configuration.</param>
/// <param name="inspector">Measures each host.</param>
/// <param name="trees">Lists the repository's trees each host holds.</param>
/// <param name="platform">How this machine compares paths.</param>
/// <param name="output">Says what cannot run, and why.</param>
/// <param name="fileSystem">Reads which SDK a Dart package of the tree takes, which says the program that builds it.</param>
/// <param name="origin">
/// Who the command runs for: in a WSL distribution running legs another machine sent it, that machine, whose settings file
/// came with them and admits them.
/// </param>
public sealed class LegsService(
    IHarnessContextLoader contextLoader,
    IHostInspector inspector,
    IRepositoryTrees trees,
    IHostPlatform platform,
    IHarnessOutput output,
    IFileSystem fileSystem,
    CommandOrigin? origin = null)
{
    /// <summary>The command's name, which prefixes what it reports.</summary>
    public const string CommandName = "legs";

    private readonly IHarnessContextLoader _contextLoader = contextLoader;
    private readonly IHostInspector _inspector = inspector;
    private readonly IRepositoryTrees _trees = trees;
    private readonly IHostPlatform _platform = platform;
    private readonly IHarnessOutput _output = output;
    private readonly IFileSystem _fileSystem = fileSystem;
    private readonly CommandOrigin _origin = origin ?? CommandOrigin.Typed;

    /// <summary>
    /// Checks the legs <paramref name="legNames"/> selects, or every leg when <c>--legs</c> was left out and
    /// <paramref name="legNames"/> is <see langword="null"/>.
    /// </summary>
    /// <param name="directory">A directory in the repository.</param>
    /// <param name="legNames">What <c>--legs</c> was given, or <see langword="null"/>.</param>
    /// <param name="workload">What the command asking will have each leg do, which says what a host must have.</param>
    /// <param name="here">
    /// The host this machine is to the machine that dispatched the legs here, which makes this machine
    /// the only candidate for each of them and names the settings they run with; <see langword="null"/>
    /// where this machine places them itself.
    /// </param>
    /// <param name="local">Where this run's own legs work, as the command asked.</param>
    /// <param name="committed">
    /// Where the configuration is read from where a leg tool's call runs: the commit the tree's HEAD named as the call
    /// began, before its check (<see cref="Application.Legs.LegWorkRequest.Committed"/>); null where the tree's file is
    /// read.
    /// </param>
    /// <param name="cancellationToken">Stops the measuring.</param>
    public async Task<LegsReport> CheckAsync(
        string directory,
        IReadOnlyList<string>? legNames,
        LegWorkload workload,
        HostId? here = null,
        LocalTrees local = LocalTrees.AsConfigured,
        CommittedHarness? committed = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        ArgumentNullException.ThrowIfNull(workload);

        var context = await _contextLoader.LoadAtAsync(directory, committed, cancellationToken).ConfigureAwait(false);
        var config = context.Config;
        var selection = LegSelection.Resolve(config, legNames);

        var (takingFlutter, unread) = FlutterTakenBy(context, selection, workload);

        workload = workload with { TakingFlutter = takingFlutter };

        var emulators = EmulatorsUsedBy(config, selection);
        var environments = DeveloperEnvironmentsUsedBy(config, selection, workload);
        var programs = LegPrograms.Wanted(config, workload);
        var candidates = selection.Legs.Select(leg => (leg, Hosts: LegPlacement.Candidates(config, leg.Leg, here is not null))).ToList();
        var reports = new Dictionary<HostId, HostReport>();

        // Asked in the same measuring, for nothing: the room on each host, and - for each leg the command builds -
        // what the build directories it would fill hold there, and every other tree's copy of its variant beside them.
        // A leg the command does not build needs no room, so its build directory is not asked about and it is never
        // turned away for room: clean, above all, is how room is made.
        var trees = await TreesAsync(context, candidates, here, workload, cancellationToken).ConfigureAwait(false);
        var room = LegRoom.Questions(context, candidates, here, _platform.PathComparison, workload, trees, local);

        // This machine costs nothing to reach, so it is measured first. Other hosts are measured only
        // for the legs it cannot take at all - the wrong machine, or an emulator that does not work
        // here - and all of those hosts at once. A leg it can take goes nowhere else, whatever
        // programs it lacks.
        if (candidates.Any(entry => entry.Hosts.Contains(HostId.Local)))
        {
            reports[HostId.Local] = await _inspector
                .InspectAsync(context, HostId.Local, emulators, environments, programs, room.GetValueOrDefault(HostId.Local), cancellationToken: cancellationToken)
                .ConfigureAwait(false);
        }

        var remote = candidates
            .Where(entry => !entry.Hosts.Contains(HostId.Local)
                || LegPlacement.PlatformObstacle(entry.leg.Leg, reports[HostId.Local]) is not null)
            .SelectMany(entry => entry.Hosts)
            .Where(host => host.Kind != HostKind.Local)
            .Distinct()
            .ToList();

        foreach (var report in await InspectAllAsync(context, remote, emulators, environments, programs, room, cancellationToken).ConfigureAwait(false))
        {
            reports[report.Host] = report;
        }

        // The rule each host's heavy legs are admitted by, as the machine that admits them reads it: before the legs are
        // placed, so each placed leg's host carries it.
        foreach (var host in reports.Keys.ToList())
        {
            reports[host] = WithAdmission(config, reports[host], here, _origin.Dispatched);
        }

        // A leg is refused a host without the room its build needs before it starts, as it is one without the
        // programs: started, it died with the disk full half way through, and took any other leg building there
        // with it.
        var (placements, roomUnchecked) = LegRoom.Apply(
            context,
            [
                .. selection.Legs.Select(leg => VariantKey.ProjectFor(config, leg.Leg) is { } project && workload.On(leg.Leg.Os).Build && unread.TryGetValue(project.Name, out var why)
                    ? new LegPlacement(leg, null, why) { Verdict = LegVerdict.Unmeasured }
                    : LegPlacement.Place(config, leg, workload, reports, here)),
            ],
            here,
            _platform.PathComparison,
            workload,
            trees,
            local);

        foreach (var note in roomUnchecked)
        {
            _output.Warn(CommandName, note);
        }

        // Each leg that cannot run is its own warning, naming it and saying why, while the others go on.
        foreach (var placement in placements.Where(placement => !placement.Runnable))
        {
            _output.Warn(CommandName, $"leg '{placement.Leg.Name}' cannot run: {placement.Reason}");
        }

        foreach (var host in reports.Keys.Where(host => host.Kind != HostKind.Local).ToList())
        {
            reports[host] = Described(context, reports[host]);
        }

        return new LegsReport(placements, [.. reports.Values], selection.Named) { Here = here, LocalTrees = local, CopyOnHosts = workload.CopyOnHosts };
    }

    /// <summary>
    /// Which projects of the legs <paramref name="selection"/> holds and <paramref name="workload"/> builds are packages whose
    /// build Flutter resolves (<see cref="DartAdapter.TakesFlutter"/>), read of the tree the legs are of, which each host's copy
    /// is made from; and, by the project's name, why it is not known of one whose pubspec could not be read, which holds that
    /// project's legs and no other.
    /// </summary>
    private (IReadOnlyList<string> Taking, IReadOnlyDictionary<string, string> Unread) FlutterTakenBy(HarnessContext context, LegSelection selection, LegWorkload workload)
    {
        var taking = new List<string>();
        var unread = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var project in selection.Legs
            .Where(leg => workload.On(leg.Leg.Os).Build)
            .Select(leg => VariantKey.ProjectFor(context.Config, leg.Leg))
            .OfType<ProjectConfig>()
            .Where(project => BuildAdapters.Find(project.Type) is DartAdapter)
            .DistinctBy(project => project.Name, StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                if (DartAdapter.TakesFlutter(_fileSystem, context.Layout.RepositoryRoot, project))
                {
                    taking.Add(project.Name);
                }
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                unread[project.Name] = $"which program builds its project '{project.Name}', dart or flutter, is not known, for its {Pubspec.FileName} could not be read: {ex.Message.TrimEnd('.')}";
            }
        }

        return (taking, unread);
    }

    /// <summary>
    /// <paramref name="report"/>, with the rule its heavy legs are admitted by - read from the sections
    /// <see cref="AdmissionSection.For"/> names for its host, the one owner of which, in which order, that a run's legs are
    /// admitted by too - or why that rule could not be read; as it was where the host was not reached, and said nothing.
    /// </summary>
    private static HostReport WithAdmission(HarnessConfig config, HostReport report, HostId? here, Dispatch? dispatched)
    {
        if (report.MachineSettings is not { } settings)
        {
            return report;
        }

        try
        {
            return report with { Admission = AdmissionSettings.InForce(AdmissionSection.For(report.Host, here, () => settings, dispatched, config)) };
        }
        catch (ConfigException ex)
        {
            return report with { AdmissionUnread = ex.Message };
        }
    }

    /// <summary>
    /// <paramref name="report"/> with what this machine's items say of its host that no measuring there could: where it
    /// keeps the copy of the tree the command was typed in for this machine, and what set it - or why that is not known -
    /// and a WSL host's distribution, which config.json never names. Read from the items here, never their credential.
    /// </summary>
    private HostReport Described(HarnessContext context, HostReport report)
    {
        var described = report with
        {
            Distribution = report.Host.Kind == HostKind.Wsl ? context.HostItems.Of(report.Host).Distribution : null,
        };

        try
        {
            return described with { CopyPlace = HostCopyPlace.Of(context, report.Host, context.Layout.RepositoryRoot, _platform.PathComparison) };
        }
        catch (HarnessException ex) when (KnownCauses.Answerable(ex))
        {
            return described with { CopyUnplaced = ex.Message.TrimEnd('.') };
        }
    }

    /// <summary>
    /// The trees of the repository each host a leg the command builds could be placed on holds: this machine's own, and
    /// the copies this machine knows each other host to keep. A host whose trees beside the main checkout's could not be
    /// listed is said, with why, rather than taken to hold none.
    /// </summary>
    /// <remarks>
    /// What a first build of a variant needs there is what another tree's copy of it came to: a consumer's leg, placed
    /// where neither its own tree's copy nor the main checkout's had built its variant, filled the disk under two other
    /// legs, while three worktrees' copies beside them had each recorded about 11.4 GiB.
    /// </remarks>
    private async Task<IReadOnlyDictionary<HostId, RepositoryTreesFound>> TreesAsync(
        HarnessContext context,
        IEnumerable<(SelectedLeg Leg, IReadOnlyList<HostId> Hosts)> candidates,
        HostId? here,
        LegWorkload workload,
        CancellationToken cancellationToken)
    {
        var found = new Dictionary<HostId, RepositoryTreesFound>();

        foreach (var host in candidates
            .Where(entry => workload.On(entry.Leg.Leg.Os) is { Build: true, BuildsTheLegsTree: true })
            .SelectMany(entry => entry.Hosts)
            .Distinct())
        {
            var trees = host.Kind == HostKind.Local
                ? await _trees.HereAsync(context, here, cancellationToken).ConfigureAwait(false)
                : _trees.On(context, host);

            // A host this machine knows nowhere to keep a copy for - none declared, or an item that cannot be read - holds
            // none of the repository's, and is refused where a leg is placed on it; this machine, running legs another
            // machine sent it, keeps them beside the copy it was sent, which it always knows.
            if (trees.Trees.Count == 0)
            {
                continue;
            }

            if (trees.Unlisted is { } why)
            {
                _output.Warn(
                    CommandName,
                    $"{host}: not every tree beside the main checkout could be listed, so a leg whose own tree never built its variant "
                    + $"there is measured by the listed trees' builds alone: {why}");
            }

            found[host] = trees;
        }

        return found;
    }

    /// <summary>
    /// Measures <paramref name="hosts"/> all at once. When any of them fails, what every other one changed is
    /// still reported before a failure is raised: hosts are measured together, so one may be updated while
    /// another refuses the run, and that update happened all the same.
    /// </summary>
    private async Task<HostReport[]> InspectAllAsync(
        HarnessContext context,
        List<HostId> hosts,
        IReadOnlyDictionary<string, EmulatorConfig> emulators,
        IReadOnlyDictionary<string, DeveloperEnvironmentConfig> environments,
        IReadOnlyList<string> programs,
        IReadOnlyDictionary<HostId, RoomQuestions> room,
        CancellationToken cancellationToken)
    {
        var inspections = hosts.Select(host => InspectOneAsync(context, host, emulators, environments, programs, room.GetValueOrDefault(host), cancellationToken)).ToList();

        try
        {
            return await Task.WhenAll(inspections).ConfigureAwait(false);
        }
        catch (Exception)
        {
            ReportThenThrow(hosts, inspections, cancellationToken);
            throw;
        }
    }

    /// <summary>Measures one host, keeping whatever it throws in the task instead of throwing it at the caller.</summary>
    private async Task<HostReport> InspectOneAsync(
        HarnessContext context,
        HostId host,
        IReadOnlyDictionary<string, EmulatorConfig> emulators,
        IReadOnlyDictionary<string, DeveloperEnvironmentConfig> environments,
        IReadOnlyList<string> programs,
        RoomQuestions? room,
        CancellationToken cancellationToken)
        => await _inspector.InspectAsync(context, host, emulators, environments, programs, room, cancellationToken: cancellationToken).ConfigureAwait(false);

    /// <summary>
    /// Reports what the measurements that finished changed, warns about every failure but one, and raises that
    /// one. A defect among them is raised as the defect it is, never warned behind another's end; else a refusal carries its
    /// remedy, such as the command that updates this machine, so it is the one raised.
    /// </summary>
    [DoesNotReturn]
    private void ReportThenThrow(List<HostId> hosts, List<Task<HostReport>> inspections, CancellationToken cancellationToken)
    {
        foreach (var report in inspections.Where(inspection => inspection.IsCompletedSuccessfully).Select(inspection => inspection.Result))
        {
            foreach (var action in report.Actions)
            {
                _output.Info(CommandName, $"{report.Host}: {action}");
            }
        }

        cancellationToken.ThrowIfCancellationRequested();

        var failures = hosts
            .Zip(inspections)
            .Where(pair => !pair.Second.IsCompletedSuccessfully)
            .Select(pair => (Host: pair.First, Exception: TaskEnding.RaisedBy(pair.Second)!))
            .ToList();

        var defect = failures.FindIndex(failure => KnownCauses.MeaningAmong(failure.Exception).Defect);
        var refusal = failures.FindIndex(failure => KnownCauses.Answerable(failure.Exception));
        var raised = failures[defect >= 0 ? defect : refusal < 0 ? 0 : refusal];

        foreach (var failure in failures.Where(failure => !ReferenceEquals(failure.Exception, raised.Exception)))
        {
            _output.Warn(CommandName, $"{failure.Host} could not be measured: {ReportText.Sentence(failure.Exception.Message)}");
        }

        ExceptionDispatchInfo.Capture(raised.Exception).Throw();
    }

    /// <summary>
    /// The developer environments the selected legs start <paramref name="workload"/> in, by name: the
    /// only ones worth asking a host about.
    /// </summary>
    /// <remarks>
    /// Decided from each leg's own operating system, never a measured host's: a leg only ever lands
    /// on a host whose system is its own, so the toolchain it builds with is known before any host is.
    /// </remarks>
    private static Dictionary<string, DeveloperEnvironmentConfig> DeveloperEnvironmentsUsedBy(
        HarnessConfig config,
        LegSelection selection,
        LegWorkload workload)
        => selection.Legs
            .Select(selected => LegPrograms.DeveloperEnvironmentOf(config, selected.Leg, workload))
            .OfType<string>()
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToDictionary(name => name, name => config.DeveloperEnvironments[name], StringComparer.OrdinalIgnoreCase);

    /// <summary>The emulators the selected legs use: the only ones worth running a witness for.</summary>
    private static Dictionary<string, EmulatorConfig> EmulatorsUsedBy(HarnessConfig config, LegSelection selection)
        => selection.Legs
            .Select(selected => selected.Leg.Emulator)
            .OfType<string>()
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToDictionary(name => name, name => config.Emulators[name], StringComparer.OrdinalIgnoreCase);
}
