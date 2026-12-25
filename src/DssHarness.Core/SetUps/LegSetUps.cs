using System.Runtime.ExceptionServices;
using System.Text.Json.Serialization;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Legs;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;
using DssHarness.Core.Runners;
using DssHarness.Core.Runs;
using DssHarness.Core.Testing;
using DssHarness.Core.Waiting;

namespace DssHarness.Core.SetUps;

/// <summary>
/// The set-ups a leg brings up around its work, where its run is asked to set up (<see cref="Option"/>): the refusals
/// of a run that cannot have them, and the bringing up and down.
/// </summary>
/// <remarks>
/// <para>
/// A test invocation (<c>test</c>) or a runner (<c>run</c>) names its set-ups under <c>setUp</c>, and a run brings them
/// up only when it says <see cref="Option"/>: never otherwise, so a run that names one runs exactly as it did until it is
/// asked to. Which a leg brings up is <see cref="LegWorkload.SetUpsOf"/>'s to say.
/// </para>
/// <para>
/// Each runs on the machine that runs the leg's work, in the leg's own tree there - a copy, a host's copy, or the tree
/// itself - before its work starts and after it ends, whatever its verdict. Legs sharing a set-up share it
/// (<see cref="SetUpHolds"/>): the first brings it up, the last brings it down. Its commands run as a phase of the leg does,
/// with the leg's environment, its log among the leg's records.
/// </para>
/// <para>
/// A set-up's commands run outside the operating system's isolation, always: what an up command brings up outlives every
/// isolation, and a container engine's socket is hidden inside one. Where the leg's work is held inside it under
/// <c>required</c>, they read none of what the agents wrote (<see cref="SetUpConfinement"/>): each runs from an empty
/// directory outside every tree, and a command that names a place in one is refused, its leg failed, before any set-up of
/// it is held. A command that needs the tree - its compose file, its package's scripts - cannot run so: it finds nothing of
/// the tree where it runs, and its failure says so, with the remedy - keep what it reads outside the trees, named by its
/// whole path, or bring what it serves up by hand.
/// </para>
/// </remarks>
/// <param name="setUps">Reads what a set-up's command starts.</param>
/// <param name="holds">Shares a set-up among the legs that use it.</param>
/// <param name="phases">Runs a set-up's command as a phase of the leg.</param>
/// <param name="files">What a command's program is read by, where it is told whether it builds or runs tests (<see cref="HeavyCommands"/>).</param>
/// <param name="host">This machine, whose account a command starts as: whose home a program reads its own settings below.</param>
public sealed class LegSetUps(ISetUpService setUps, SetUpHolds holds, PhaseRunner phases, IFileSystem files, IHostPlatform host)
{
    /// <summary>The option that asks a run to set up.</summary>
    public const string Option = "--set-up";

    /// <summary>The commands that take <see cref="Option"/>: the ones whose legs run what names a set-up.</summary>
    public static IReadOnlySet<string> Commands { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        TestService.CommandName,
        RunnerRunService.CommandName,
    };

    private readonly ISetUpService _setUps = setUps;
    private readonly SetUpHolds _holds = holds;
    private readonly PhaseRunner _phases = phases;
    private readonly IFileSystem _files = files;

    /// <summary>
    /// The clock the bringing down of a leg's set-ups is timed on as it goes on to its end, told every
    /// <see cref="Waits.SaidEvery"/>; tests give one of their own.
    /// </summary>
    internal TimeProvider Clock { get; init; } = TimeProvider.System;

    /// <summary>
    /// Refuses a run asked to set up, before any host is measured, where nothing its legs run names a set-up, where a leg
    /// names one set-up twice with other values, or where a command a leg would run cannot start as written on its system:
    /// no command for it, or a program the configuration does not allow.
    /// </summary>
    /// <param name="config">The configuration.</param>
    /// <param name="treeRoot">The tree the run was asked from, whose root a program that is a path is held inside.</param>
    /// <param name="legs">The legs the run selected.</param>
    /// <param name="workload">What the command has each leg do.</param>
    /// <exception cref="HarnessException">
    /// Nothing names a set-up (<see cref="HarnessExit.UsageError"/>: the option would change nothing while the command
    /// line says it did), or a command cannot run (<see cref="HarnessExit.Refused"/>, naming every one): asked of every
    /// command a leg would run, both ways, so none is found out after its leg's tree was synced, its lock taken and its
    /// earlier set-ups brought up.
    /// </exception>
    public void Require(HarnessConfig config, string treeRoot, IReadOnlyList<SelectedLeg> legs, LegWorkload workload)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(legs);
        ArgumentNullException.ThrowIfNull(workload);

        var named = legs.Select(selected => (Selected: selected, Uses: workload.SetUpsOf(config, selected.Leg))).ToList();

        if (named.All(entry => entry.Uses.Count == 0))
        {
            throw new HarnessException(
                HarnessExit.UsageError,
                $"{Option} was given, but nothing the selected legs run names a set-up: a test invocation's or a runner's "
                + "setUp names the ones a leg brings up. Nothing was run.");
        }

        var problems = new List<string>();

        foreach (var (selected, uses) in named)
        {
            foreach (var twice in uses.GroupBy(use => use.Name, StringComparer.OrdinalIgnoreCase).Where(group => group.Count() > 1))
            {
                problems.Add($"leg '{selected.Name}' names set-up '{twice.Key}' with other values: {ReportText.Listed(twice.Select(use => $"'{use}'"), "and")}");
            }

            foreach (var use in uses.DistinctBy(use => use.Name, StringComparer.OrdinalIgnoreCase))
            {
                if (Values(config, use, out var values) is { } unvalued)
                {
                    problems.Add($"leg '{selected.Name}': {unvalued}");
                    continue;
                }

                foreach (var direction in Enum.GetValues<SetUpDirection>())
                {
                    try
                    {
                        _ = _setUps.Resolve(config, use.Name, values, direction, selected.Leg.Os, treeRoot);
                    }
                    catch (HarnessException ex) when (KnownCauses.Answerable(ex))
                    {
                        problems.Add($"leg '{selected.Name}': {ex.Message.Replace(" Nothing was run.", string.Empty, StringComparison.Ordinal).TrimEnd('.')}");
                    }
                }
            }
        }

        if (problems.Count > 0)
        {
            throw new HarnessException(HarnessExit.Refused, $"{string.Join("; ", problems.Distinct(StringComparer.Ordinal))}. Nothing was run.");
        }
    }

    /// <summary>
    /// Brings each of <paramref name="uses"/> up for <paramref name="leg"/>, runs its <paramref name="work"/>, and lets
    /// each go again - bringing it down where no other leg still uses it - however the work ended: with a verdict, an
    /// exception, or stopped.
    /// </summary>
    /// <param name="config">The configuration of the tree the leg works in, which declares the set-ups.</param>
    /// <param name="leg">The leg, as it works on this machine.</param>
    /// <param name="uses">The set-ups it brings up, as <see cref="LegWorkload.SetUpsOf"/> names them.</param>
    /// <param name="runId">Its run.</param>
    /// <param name="runDirectory">Where its records are kept.</param>
    /// <param name="repository">
    /// The repository the leg's tree is of, as its main checkout is spelt on this machine: a set-up the machine shares is
    /// shared by the legs of that repository alone (<see cref="SetUpSharing"/>).
    /// </param>
    /// <param name="progress">Where what the leg does with its set-ups is said, as it does it.</param>
    /// <param name="failed">The leg's entry, ended with a verdict and why, where a set-up did not come up.</param>
    /// <param name="ended">
    /// Told what the leg did with each set-up it reached once it let every one go, whatever ended its work - so its
    /// ledger says it on the leg's line, or, where the leg ends with no line, in the run's own. A set-up held but never
    /// tried - one named after a set-up that did not come up - did nothing, and is not told, unless letting it go met
    /// something: then its record says what (<see cref="SetUpFact.NotTried"/>).
    /// </param>
    /// <param name="work">The leg's work.</param>
    /// <param name="asks">
    /// The leg's slot asks, its work's and its set-ups' commands' alike (<see cref="UnansweredSlots"/>): each command whose
    /// program builds or runs tests holds one of its machine's process slots for its run, asked through it, and the leg is
    /// not admitted where an up command was given none; once any ask of the leg - its work's own among them - met the
    /// machine's slot records past a place the walk could not see past, no down command of it asks.
    /// </param>
    /// <param name="confinement">
    /// Where the leg's work is held inside the operating system's isolation under <c>required</c>, the trees the agents
    /// wrote, none of which a set-up's command - run outside it - may read, and the empty directory outside them each command runs
    /// from; null where there is no such hold.
    /// </param>
    /// <param name="cancellationToken">
    /// Stops the work. What came up is brought down all the same, each down command run to its end however long it takes:
    /// only the hard stop ends that, the process with it, each set-up it may leave up said then with how it is brought down
    /// (<see cref="LeftByAHardStop"/>).
    /// </param>
    /// <returns>
    /// The work's entry, or the failure's - ending the run once it is recorded where letting the set-ups go met a refusal of
    /// the run, a place the walk could not see past among them (<see cref="LegEntry.WithRefusalMet"/>), and as it is where
    /// letting them go met anything else but a defect of this tool's, said in the record of the set-up it was met letting go;
    /// a raised end is kept beside what was met instead (<see cref="KnownCauses.BesideFailure"/>), for its leg's verdict to be
    /// read from it alone (<see cref="Verdicts.ForFailure"/>) - as the defect it is where one is among them, no refusal among
    /// them then ending the run (<see cref="LegEntry.WithRefusalMet"/>).
    /// </returns>
    /// <exception cref="Exception">
    /// Letting the set-ups go met a defect of this tool's - a down command's free slot's ask among them: raised as it is once
    /// every set-up is let go, beside the refusal of the run the line the leg came to carried (<see cref="LegEntry.EndsTheRun"/>),
    /// first, and whatever else letting them go met (<see cref="KnownCauses.BesideFailure"/>, read by
    /// <see cref="KnownCauses.MeaningAmong"/>), never left behind that line nor dropping its refusal - as a typed <c>down</c>
    /// whose bringing down met one ends <c>70</c> whatever its commands came to.
    /// </exception>
    /// <remarks>
    /// Every set-up is held before any comes up, in the order of their names, then each comes up in the order named:
    /// two legs naming two set-ups in opposite orders, with other values, would otherwise each hold one and wait for the
    /// other for ever.
    /// </remarks>
    public async Task<LegEntry> AroundAsync(
        HarnessConfig config,
        PlacedLeg leg,
        IReadOnlyList<SetUpUse> uses,
        RunId runId,
        string runDirectory,
        string repository,
        Action<string> progress,
        Func<LegVerdict, string, LegEntry> failed,
        Action<IReadOnlyList<SetUpFact>> ended,
        Func<CancellationToken, Task<LegEntry>> work,
        UnansweredSlots asks,
        SetUpConfinement? confinement,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(leg);
        ArgumentNullException.ThrowIfNull(uses);
        ArgumentNullException.ThrowIfNull(runId);
        ArgumentException.ThrowIfNullOrWhiteSpace(repository);
        ArgumentNullException.ThrowIfNull(progress);
        ArgumentNullException.ThrowIfNull(failed);
        ArgumentNullException.ThrowIfNull(ended);
        ArgumentNullException.ThrowIfNull(work);
        ArgumentNullException.ThrowIfNull(asks);

        // Every command both ways, before any set-up is held or comes up: a down command refused after its up command ran would
        // leave up what nothing may bring down.
        if (confinement is not null && Confined(config, leg, uses, confinement) is { } reads)
        {
            ended([]);
            return failed(LegVerdict.Failed, reads);
        }

        // Every command both ways, as above: one that runs this tool beside a heavy program would hold a slot for the one that the
        // other waits behind.
        if (Mixed(config, leg, uses, confinement) is { } mixed)
        {
            ended([]);
            return failed(LegVerdict.Failed, mixed);
        }

        var tree = leg.HostTreeRoot;

        // Each in the order named: what the leg did with it, filled as the leg reaches it, and its hold, as it is held.
        var facts = new SetUpFact?[uses.Count];
        var held = new Held?[uses.Count];

        // What was ending the leg as its set-ups are let go, where something was: what letting them go raises is said beside it.
        Exception? ending = null;

        // What letting them go met, each said in its set-up's record as it was met (LetGoAsync): every one raised together,
        // each place first - a line that could not be told among them (BringingDown.Met); null where nothing was. Beside the line the leg came to
        // - a set-up that did not come up, its work's own verdict - never in its place: the line's one owner reads whether it
        // refuses the run (LegEntry.WithRefusalMet), but a defect of this tool's among it, which is raised in the line's place.
        Exception? met = null;
        LegEntry entry;

        // What the process, ended where it stands, may leave up, until the last is let go.
        using var left = LeftByAHardStop.Told(() => held.OfType<Held>().Where(MayStayUp).Select(taken => StaysUp(leg, taken)));

        try
        {
            entry = await UpAndWorkAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            ending = ex;
            throw;
        }
        finally
        {
            // Every line told while they are let go - each set-up's, and the wait's, told from beside the letting go while it
            // lasts - is told through one keeper, which keeps what letting them go met and raises none of it: a line that
            // could not be told never ends the letting go, nor the wait, part way (LettingGo).
            var lettingGo = new LettingGo(progress);

            try
            {
                // Past its point of no return: what came up comes down whatever interrupted the run - a set-up left up runs on
                // after every run that used it - told while it lasts. Only a second interruption, the hard stop, ends it, the
                // process with it. The run's own stop says only that no slot is asked for a down command any more.
                await Waits.ForAsync(
                        async _ =>
                        {
                            await LetGoAsync(config, leg, runId, runDirectory, confinement, [.. held.OfType<Held>()], facts, lettingGo, asks, cancellationToken).ConfigureAwait(false);
                            return true;
                        },
                        new WaitWatch($"{leg.Name}'s set-ups to come down", told => lettingGo.Tell(told.Line()), Bound: null, Clock),
                        CancellationToken.None)
                    .ConfigureAwait(false);
            }
            finally
            {
                // Once no line is told of them any more: each that could not be told said in its set-up's record.
                met = lettingGo.Ended(facts);
                ended([.. facts.OfType<SetUpFact>()]);
            }

            // Raised in its place, what letting go met would hide what was ending the leg - a stop, a failure, the place an up
            // command met: that end is kept, as it was raised, and what was met said beside it, for the leg's verdict to be read
            // from that end alone (KnownCauses.KeptBeside).
            if (ending is not null && met is not null)
            {
                throw KnownCauses.BesideFailure(ending, met);
            }
        }

        // Reached only where the leg came to a line. A defect of this tool's among what was met - a down command's free slot's
        // ask that met one among it - is raised as it is, now that every set-up is let go, beside whatever else letting them
        // go met, each said in its own set-up's record, and after the refusal of the run the line carried - a place its build's
        // floor met beside its stop (LegEntry.EndsTheRun) - which the line raised in its place would otherwise drop: the leg's
        // line read from them as from a defect its work raised, never a line that hides it - as a typed down whose bringing
        // down met one ends 70 whatever its commands came to, the one reader of what was met deciding both
        // (KnownCauses.MeaningAmong). Else a refusal of the run among it - a place among them - ends the run once the line is
        // recorded; any other failure leaves the line as it is, said in the record of the set-up it was met letting go
        // (LegEntry.AfterLettingGo).
        return met is null ? entry : entry.AfterLettingGo(met);

        // Whether taken may be up and this leg's to bring down: its up command started, or another leg's was joined, and it is
        // neither down nor left up for the other legs that use it.
        bool MayStayUp(Held taken) => taken.Started && facts[taken.Fact] is not { Down: SetUpFact.BroughtDown or SetUpFact.LeftUp };

        // Every set-up held, each then brought up in the order named, and the leg's work run: its line, or the line of the
        // set-up that did not come up.
        async Task<LegEntry> UpAndWorkAsync()
        {
            foreach (var index in Enumerable.Range(0, uses.Count).OrderBy(index => uses[index].Name, StringComparer.OrdinalIgnoreCase))
            {
                var use = uses[index];

                // The run was refused for any the configuration it was asked from cannot give; the one a leg's tree holds
                // of its own may be older.
                if (Values(config, use, out var values) is { } unvalued)
                {
                    return failed(LegVerdict.Failed, $"set-up '{use.Name}' was not brought up: {unvalued}");
                }

                var sharing = new SetUpSharing(repository, config.SetUp.GetValueOrDefault(use.Name)?.MachineWide ?? false);
                var turn = await _holds.TakeAsync(use.Name, values, tree, runId.Value, leg.Name, progress, cancellationToken, sharing).ConfigureAwait(false);

                // One joined is the leg's to let go of, and maybe to bring down, from now: its fact goes with it.
                facts[index] = turn == SetUpTurn.Joined ? new SetUpFact(use.Name, SetUpFact.Joined, Inputs: values) : null;
                held[index] = new Held(use.Name, values, index, Joined: turn == SetUpTurn.Joined) { Started = turn == SetUpTurn.Joined };
            }

            foreach (var taken in held.OfType<Held>())
            {
                if (taken.Joined)
                {
                    progress($"set-up '{taken.Name}'{SetUpValues.Said(taken.Values)} is up already, for another leg; using it");
                    continue;
                }

                // Its fact first, so whatever stops what follows leaves the leg something to say of it as it lets it go: each
                // command's own cause, said below - a stop among them (SetUpCauses).
                facts[taken.Fact] = new SetUpFact(taken.Name, SetUpFact.Failed, Inputs: taken.Values);
                progress($"bringing set-up '{taken.Name}'{SetUpValues.Said(taken.Values)} up");

                var ran = await RunAsync(config, leg, taken, lettingGo: null, runDirectory, confinement, asks, cancellationToken).ConfigureAwait(false);

                if (ran is { } why)
                {
                    facts[taken.Fact] = facts[taken.Fact]! with { Detail = why };

                    // A place the walk could not see past ends the run refused naming it, and a stop stops it, its record saying
                    // the command it stopped: raised as it came, every set-up let go on the way out.
                    taken.Untold?.Throw();
                    taken.Stop?.Throw();

                    return failed(taken.NotLetStart ? LegVerdict.NotAdmitted : LegVerdict.Failed, $"set-up '{taken.Name}' did not come up: {why}");
                }

                _holds.Stood(taken.Name, tree, runId.Value, leg.Name);
                facts[taken.Fact] = facts[taken.Fact]! with { Up = SetUpFact.BroughtUp, Detail = null };
            }

            return await work(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Lets each of <paramref name="held"/> go, in the reverse of the order named - one set-up may stand on another -
    /// bringing down each this leg is the last to use and whose up command started, and letting go of each one's hold
    /// whatever that met; raising nothing, so no set-up is left up, nor any hold kept, for one that could not be let go,
    /// nor for a line that could not be told: each line it tells is told through <paramref name="lettingGo"/>. What letting
    /// one go met is said in its record as it is met, and kept by <paramref name="lettingGo"/> to be answered once every
    /// one is let go (<see cref="LettingGo.Ended"/>), all of it raised together (<see cref="BringingDown.Met"/>): each place the walk could not see past - met by one of a
    /// set-up's down commands (where the machine's slot records lead), which says that set-up not brought down, the command
    /// it stopped, naming the place, and the commands after it not run, or met letting go of
    /// its hold - for the run to end refused naming it, and never the place an up command met (<see cref="Held.Untold"/>),
    /// which ended the leg before any was let go - first; then each failure nothing here reads as a cause of its own -
    /// an exception a command's run does not handle among them, said in the record as what kept the set-up from being let
    /// go, and each line that could not be told, said there with why once all are let go; null where nothing was. Each down command after a
    /// place - or after any other ask of the leg, an up command's or its work's own, met one (<paramref name="asks"/>) -
    /// runs without asking for a slot, saying so, for those records answer none, so every other set-up still comes down.
    /// Each down command runs to its end, whatever interrupted the run - never waiting for a process slot, nor refused one:
    /// it takes one free at once or runs without, saying so (<see cref="UnansweredSlots.FreeSlotAsync"/>), and asks for
    /// none once <paramref name="stopping"/>, the run's own stop, has come.
    /// </summary>
    private async Task LetGoAsync(
        HarnessConfig config,
        PlacedLeg leg,
        RunId runId,
        string runDirectory,
        SetUpConfinement? confinement,
        IReadOnlyList<Held> held,
        SetUpFact?[] facts,
        LettingGo lettingGo,
        UnansweredSlots asks,
        CancellationToken stopping)
    {
        var tree = leg.HostTreeRoot;

        // Each wait deep below - for another process's change of a machine-wide record, for a command's output to end - is
        // told through the same keeper, so one whose line cannot be told goes on to its end as well (BringingDown.TellingWaits).
        using var telling = lettingGo.TellingWaits();

        foreach (var taken in Enumerable.Reverse(held))
        {
            // The set-up each line told from now - the wait's among them - is told of.
            lettingGo.Going(taken);

            // Whether its hold is still this leg's to let go of: not where another leg still uses it, which took it out.
            var release = true;

            try
            {
                release = await DownAsync(taken).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                // What the turn reads as no cause of its own - a failure a command's run does not handle, a place the holds'
                // record leads past - said in its record and kept, its hold still let go and every other set-up still let go.
                Met(taken, ex);
            }

            if (!release)
            {
                continue;
            }

            try
            {
                _holds.Gone(taken.Name, tree, runId.Value, leg.Name, lettingGo.Tell);
            }
            catch (Exception ex)
            {
                // Its hold leaves the record with this process's next change of it, or with this process: said and kept, as
                // above, and every other set-up still let go.
                Met(taken, ex);
            }
        }

        // Brings taken down where this leg is the last to use it and its up command started, saying what became of it:
        // whether its hold is still the leg's to let go of.
        async Task<bool> DownAsync(Held taken)
        {
            // An up command that never started brought nothing up, and has nothing to bring down.
            if (!taken.Started)
            {
                return true;
            }

            // Joined, or its up command reached: either way its fact was filled.
            var fact = facts[taken.Fact]!;

            bool last;

            try
            {
                last = _holds.Leave(taken.Name, tree, runId.Value, leg.Name, lettingGo.Tell);
            }
            catch (HarnessException ex) when (KnownCauses.Answerable(ex))
            {
                // Whether another leg still uses it cannot be told, so it is not brought down under one that might.
                facts[taken.Fact] = fact with { Down = SetUpFact.Failed, Detail = Joined(fact.Detail, $"whether another leg still used it could not be read: {ex.Message}") };
                lettingGo.Tell($"set-up '{taken.Name}' was not brought down: {ex.Message} {SetUpFact.Remedy(taken.Name, taken.Values)}");
                return true;
            }

            if (!last)
            {
                lettingGo.Tell($"leaving set-up '{taken.Name}' up for the other legs that use it");
                facts[taken.Fact] = fact with { Down = SetUpFact.LeftUp };
                return false;
            }

            lettingGo.Tell($"bringing set-up '{taken.Name}' down");

            var why = await RunAsync(config, leg, taken, lettingGo, runDirectory, confinement, asks, stopping).ConfigureAwait(false);

            facts[taken.Fact] = why is null
                ? fact with { Down = SetUpFact.BroughtDown }
                : fact with { Down = SetUpFact.Failed, Detail = Joined(fact.Detail, why) };

            if (why is not null)
            {
                lettingGo.Tell($"set-up '{taken.Name}' did not come down: {ReportText.Clause(why)}; what it brought up may still run - {SetUpFact.Remedy(taken.Name, taken.Values)}");
            }

            return true;
        }

        // What letting taken go met that nothing here reads as a cause of its own: said in its record - not brought down, where
        // its up command started and nothing said yet how it came down - and on the leg's line as it is met; kept, a refusal of
        // the run first (a place among them), so the first of either is what the letting go answers (LettingGo.Keep).
        void Met(Held taken, Exception ex)
        {
            lettingGo.Keep(ex);

            var why = Why(ex);
            var fact = Reached(facts, taken);
            var down = taken.Started && fact is { Down: null };

            facts[taken.Fact] = fact with { Down = down ? SetUpFact.Failed : fact.Down, Detail = Joined(fact.Detail, $"it could not be let go: {why}") };

            lettingGo.Tell(down
                ? $"set-up '{taken.Name}' could not be let go: {ReportText.Clause(why)}; what it brought up may still run - {SetUpFact.Remedy(taken.Name, taken.Values)}"
                : $"set-up '{taken.Name}' could not be let go: {why}");
        }
    }

    /// <summary>
    /// What is said of <paramref name="taken"/>, which <paramref name="leg"/> may leave up, as the process is ended where it
    /// stands (<see cref="LeftByAHardStop"/>): a clause, with how it is brought down.
    /// </summary>
    private static string StaysUp(PlacedLeg leg, Held taken)
        => $"leg '{leg.Name}' may leave set-up '{taken.Name}'{SetUpValues.Said(taken.Values)} up - {SetUpFact.Remedy(taken.Name, taken.Values)}";

    /// <summary>
    /// What a failure letting a set-up go met is said as, in its record and on its leg's line: its words
    /// (<see cref="KnownCauses.Words"/>), as a clause.
    /// </summary>
    private static string Why(Exception met) => KnownCauses.Words(met).TrimEnd('.');

    /// <summary>
    /// Why a command of <paramref name="uses"/>, either way, with the leg's environment and its host's program directories,
    /// would read a tree <paramref name="confinement"/> names, or cannot be told not to (<see cref="SetUpConfinement.Refusal"/>)
    /// - the leg failed for it, a refusal of the run's configuration, never a skip - or null where none would. A command that
    /// cannot be resolved is said where it would run, as it always is.
    /// </summary>
    private string? Confined(HarnessConfig config, PlacedLeg leg, IReadOnlyList<SetUpUse> uses, SetUpConfinement confinement)
    {
        foreach (var use in uses)
        {
            if (Values(config, use, out var values) is not null)
            {
                continue;
            }

            foreach (var direction in Enum.GetValues<SetUpDirection>())
            {
                foreach (var command in Resolved(config, use, values, direction, leg))
                {
                    if (confinement.Refusal(command, leg.Environment, leg.Host.ProgramDirectories) is { } why)
                    {
                        return $"set-up '{use.Name}' {SetUpService.CommandName(direction)} command {command} {why}, and a set-up's commands run outside the "
                            + $"operating system's isolation, which agentPolicy.isolation \"{Agents.Isolation.AgentIsolationMode.Required}\" holds the leg's work in - "
                            + "each from an empty directory outside every tree, reading nothing the agents wrote; nothing of the leg was run: keep what the command "
                            + "reads outside the trees and name it by its whole path, or bring what it serves up by hand";
                    }
                }
            }
        }

        return null;
    }

    /// <summary>
    /// Runs a set-up's commands one way, each as a phase of <paramref name="leg"/>, in turn - each once the one before it
    /// passed: its down commands for the letting go <paramref name="lettingGo"/>, its up commands where there is none. Why
    /// one did not pass, the rest then not run, or <see langword="null"/> where every one did. Commands that
    /// cannot be resolved are a reason, never an exception. Each command's slot is asked as one of the leg's
    /// (<paramref name="asks"/>).
    /// </summary>
    private async Task<string?> RunAsync(
        HarnessConfig config,
        PlacedLeg leg,
        Held taken,
        LettingGo? lettingGo,
        string runDirectory,
        SetUpConfinement? confinement,
        UnansweredSlots asks,
        CancellationToken stopping)
    {
        var direction = lettingGo is null ? SetUpDirection.Up : SetUpDirection.Down;
        IReadOnlyList<SetUpCommandLine> commands;

        try
        {
            commands = _setUps.Resolve(config, taken.Name, taken.Values, direction, leg.Os, leg.HostTreeRoot);
        }
        catch (HarnessException ex) when (KnownCauses.Answerable(ex))
        {
            return ex.Message;
        }

        for (var index = 0; index < commands.Count; index++)
        {
            var phase = PhaseLogs.Numbered($"set-up {taken.Name} {SetUpService.CommandName(direction)}", index, commands.Count);

            if (await RunAsync(config, leg, taken, lettingGo, runDirectory, confinement, asks, commands[index], phase, first: index == 0, stopping).ConfigureAwait(false) is { } why)
            {
                return index + 1 < commands.Count
                    ? $"{ReportText.Clause(why)}; {string.Join(", ", commands.Skip(index + 1).Select(command => command.ToString()))} {(index + 2 < commands.Count ? "were" : "was")} not run"
                    : why;
            }
        }

        return null;
    }

    /// <summary>
    /// Runs one of a set-up's commands as the phase <paramref name="phase"/> of <paramref name="leg"/>: why it did not pass,
    /// or <see langword="null"/> where it did. A command that cannot start is a reason, never an exception, and so is one
    /// stopped, said as a typed up or down says it (<see cref="SetUpCauses.Stopped"/>) - one that brings the set-up up kept as
    /// well (<see cref="Held.Stop"/>), raised once its set-up's record says it, which stops the leg. So is a place the walk
    /// could not see past that it met - its reading's, or its slot's where the machine's records lead past one - kept as well:
    /// an up command's with its set-up (<see cref="Held.Untold"/>), raised once that set-up's record says it; a down command's
    /// by <paramref name="lettingGo"/>, answered once every set-up is let go (<see cref="LetGoAsync"/>). What ended a command
    /// is read by what it holds, never by the type several things met were raised together as (<see cref="SetUpCauses"/>):
    /// the end it began as, and any place among it. An up command's set-up is
    /// marked started (<see cref="Held.Started"/>) only as its program is about to be asked to start, its process slot held
    /// - never while it waits for one, so a stop then brings nothing down that never came up. An up command whose program
    /// builds or runs tests waits for one of its machine's process slots, and its leg is not admitted where it is given
    /// none; a down command's takes one free at once or none, said on the leg's line, and runs to its end however the run
    /// was stopped, <paramref name="stopping"/> only saying no slot is asked for it any more - and whatever line of it cannot
    /// be told, and whatever of its log cannot be written, each told through <paramref name="lettingGo"/>, which raises none:
    /// the command runs and passes as it would have. Under
    /// <paramref name="confinement"/> it runs from the confinement's empty directory outside every tree, never in the tree,
    /// unless it names a working directory of its own, and one that does not pass says where it ran.
    /// </summary>
    private async Task<string?> RunAsync(
        HarnessConfig config,
        PlacedLeg leg,
        Held taken,
        LettingGo? lettingGo,
        string runDirectory,
        SetUpConfinement? confinement,
        UnansweredSlots asks,
        SetUpCommandLine command,
        string phase,
        bool first,
        CancellationToken stopping)
    {
        var log = PhaseLogs.NameFor(phase);
        var up = lettingGo is null;
        var start = Start(leg, confinement, command);
        IReadOnlyList<string> argv = [command.FileName, .. command.Arguments];

        // How its program ended, once it has: said where what its phase raises after it - giving its process slot back, a line
        // beside its log that could not be told - comes in its place, each said by what it was (SetUpCauses.AfterItEnded).
        PhaseResult? ended = null;

        try
        {
            var result = await _phases
                .RunAsync(
                    new PhaseRequest
                    {
                        Leg = leg.Name,
                        Phase = phase,
                        FileName = command.FileName,
                        Arguments = command.Arguments,
                        LogFile = new LegRecords(runDirectory, leg.Name).PhaseLog(log),

                        // Where it says, else under a confinement the empty directory outside every tree, so nothing a program
                        // finds where it runs, or above it, is the agents' - where its heavy reading reads it.
                        WorkingDirectory = start.Directory,
                        Environment = start.Environment,
                        ProgramDirectories = leg.Host.ProgramDirectories,
                        StallSeconds = config.Defaults.StallSeconds,

                        // A command whose program builds or runs tests holds one of its machine's process slots for its run: an
                        // up command waits for one; a down command, which ends what came up, takes one free at once or runs without.
                        ProcessSlot = lettingGo is null
                            ? HeavyCommands.SlotOf(argv, Place(leg, confinement, command), phase, asks.AdmitAsync)
                            : asks.FreeSlotOf(
                                argv,
                                Place(leg, confinement, command),
                                phase,
                                why => lettingGo.Tell($"set-up '{taken.Name}' down command {command} runs without one of this machine's process slots: {why}"),
                                stopping),

                        // Started only now, its slot held: a stop while it waited brought nothing up.
                        Starting = up ? (_, _) => Marked(taken) : null,

                        // What an up command brings up is shared by every leg that names the set-up, held across
                        // runs, and ended by its down commands: never by the end of the run that brought it up.
                        LeftRunning = up,

                        // A line of a down command that cannot be told - its output echoed, a warning of its run - and what its
                        // log does not hold, where that cannot be made or written, are the letting go's to keep, as every line
                        // told meanwhile is: never the command's failure, so it runs, and the down commands after it.
                        Unsaid = lettingGo is null ? null : lettingGo.Unsaid,
                        Ended = result => ended = result,
                    },

                    // A down command, past its point of no return, is ended only by the hard stop, the process with it.
                    up ? stopping : CancellationToken.None)
                .ConfigureAwait(false);

            return result.Passed ? null : $"{command} {Exited(result)}";
        }
        catch (Exception ex) when (KnownCauses.StoppedWithoutDefect(ex) && (!up || stopping.IsCancellationRequested))
        {
            // Said as a typed up or down says it (SetUpCauses), by whether its program had started: an up command's stop kept
            // to be raised as it came once its set-up's record says it, the leg stopped; a down command's, which runs to its
            // end however the run was stopped, said and the letting go gone on with - what was met beside it kept with what
            // letting the set-ups go met, a place among it for the run to end refused naming it. A stop raised together with a
            // defect is no stop here (KnownCauses.StoppedWithoutDefect): it goes the way a defect alone goes, never said in a
            // stop's words.
            if (lettingGo is null)
            {
                taken.Stop ??= ExceptionDispatchInfo.Capture(ex);
            }
            else if (KnownCauses.KeptBeside(ex) is not null || KnownCauses.PlaceAmong(ex) is not null)
            {
                lettingGo.Keep(ex);
            }

            return $"{command} {SetUpCauses.Of(ex)}";
        }
        catch (Exception ex) when (SetUpCauses.Reads(ex))
        {
            var cause = KnownCauses.FirstEnd(ex);

            if (cause is ProgramStartException)
            {
                // Nothing started, so nothing came up for this command to have brought - but what the commands before it did.
                taken.Started = taken.Started && (!up || !first);
            }

            if (cause is ProcessSlotRefusedException)
            {
                // Not let start in the time its machine's rule allows - only an up command waits for a slot: nothing of it
                // started, and the leg it was to bring the set-up up for is not admitted.
                taken.NotLetStart = true;
            }

            if (KnownCauses.PlaceAmong(ex) is not null)
            {
                // Said as any other cause is, naming the place, so the set-up's record says which command it stopped and which
                // never ran; kept for the run to end refused naming it: an up command's with the set-up, raised as it came once
                // that record says it, a down command's with what letting the set-ups go met, answered once every one is let go.
                if (lettingGo is null)
                {
                    taken.Untold = ExceptionDispatchInfo.Capture(ex);
                }
                else
                {
                    lettingGo.Keep(ex);
                }
            }

            // One whose program ended of itself says how, its log where it failed, then what its phase met after it, each by what
            // it was: giving its slot back, or a line that could not be told (SetUpCauses.AfterItEnded).
            return $"{command} {(ended is { } result ? SetUpCauses.AfterItEnded(result.Passed ? $"exited {result.ExitCode}" : Exited(result), ex) : SetUpCauses.Of(ex))}";
        }

        // How a program that ended of itself ended where that fails its command: stalled, or its exit, and where its log is.
        string Exited(PhaseResult result)
            => $"{(result.Stopped == PhaseStop.Silence ? "stalled" : $"exited {result.ExitCode}")}; its log is '{log}{PhaseLogs.Extension}' among the leg's records"
                + (confinement is null || command.Directory is not null ? string.Empty : Outside(confinement));
    }

    /// <summary>Marks <paramref name="taken"/> started: its up command's program is about to be asked to start.</summary>
    private static Task Marked(Held taken)
    {
        taken.Started = true;
        return Task.CompletedTask;
    }

    /// <summary>
    /// The value each input of the set-up <paramref name="use"/> names takes - what it gives, else the default - and why
    /// they cannot be had, or <see langword="null"/> where they can. A set-up <paramref name="config"/> does not declare
    /// is given what the use gives, for its command to be refused by name.
    /// </summary>
    private static string? Values(HarnessConfig config, SetUpUse use, out IReadOnlyDictionary<string, string> values)
    {
        if (!config.SetUp.TryGetValue(use.Name, out var setUp))
        {
            values = use.With;
            return null;
        }

        values = SetUpValues.Resolve(use.Name, setUp, use.With, $"setUp '{use.Name}'", out var problems);

        return problems.Count == 0 ? null : string.Join("; ", problems);
    }

    /// <summary>
    /// What the leg did with <paramref name="taken"/>, as <paramref name="facts"/> say it, for what letting it go met to be
    /// said there: for one held and never tried, which they say nothing of, that (<see cref="SetUpFact.NotTried"/>).
    /// </summary>
    private static SetUpFact Reached(SetUpFact?[] facts, Held taken)
        => facts[taken.Fact] ?? new SetUpFact(taken.Name, SetUpFact.NotTried, Inputs: taken.Values);

    private static string Joined(string? first, string then) => first is null ? then : $"{ReportText.Clause(first)}; {then}";

    /// <summary>
    /// Why a command of <paramref name="uses"/>, either way, may not run: it runs this tool's own command, which takes its own
    /// slots and is never run in one, beside a program that builds or runs tests, which holds one of its machine's process
    /// slots for its run (<see cref="HeavyCommands"/>) - the leg failed for it before any set-up is held or comes up; null
    /// where none does. A command that cannot be resolved is said where it would run, as it always is.
    /// </summary>
    private string? Mixed(HarnessConfig config, PlacedLeg leg, IReadOnlyList<SetUpUse> uses, SetUpConfinement? confinement)
    {
        foreach (var use in uses)
        {
            if (Values(config, use, out var values) is not null)
            {
                continue;
            }

            foreach (var direction in Enum.GetValues<SetUpDirection>())
            {
                foreach (var command in Resolved(config, use, values, direction, leg))
                {
                    if (HeavyCommands.Read([command.FileName, .. command.Arguments], Place(leg, confinement, command)).Mixed is { } mixed)
                    {
                        return $"set-up '{use.Name}' {SetUpService.CommandName(direction)} command {command} {mixed}: run each as a command of its own; nothing of the leg was run";
                    }
                }
            }
        }

        return null;
    }

    /// <summary>
    /// Where <paramref name="command"/> of <paramref name="leg"/>'s set-ups starts - the working directory it names, else
    /// the confinement's empty directory where there is one, else the leg's tree - and the environment it is given there:
    /// the leg's, its own variables over it. The one answer its run is started with and its heavy reading reads
    /// (<see cref="Place"/>), so a command is never read in one place and run in another.
    /// </summary>
    private static (string Directory, IReadOnlyDictionary<string, string?> Environment) Start(PlacedLeg leg, SetUpConfinement? confinement, SetUpCommandLine command)
        => (command.Directory ?? confinement?.Directory ?? leg.HostTreeRoot, PhaseEnvironment.Layered(leg.Environment, command.Env));

    /// <summary>
    /// The variables a set-up's command started with <paramref name="environment"/> has, as the runner its commands start by
    /// reads them (<see cref="PhaseRunner.Sees"/>): what its heavy reading and a confinement of its commands read
    /// (<see cref="SetUpConfinement"/>), the one reading of it.
    /// </summary>
    /// <param name="environment">What the command is started with; a variable without a value is one it is started without.</param>
    public IReadOnlyDictionary<string, string?> Sees(IReadOnlyDictionary<string, string?> environment) => _phases.Sees(environment);

    /// <summary>
    /// Where <paramref name="command"/> of <paramref name="leg"/>'s set-ups starts (<see cref="Start"/>), read as
    /// <see cref="HeavyCommands"/> reads a command: there, with the environment its process sees - this one's own with the
    /// one it is given over it, as the runner its commands start by reads it (<see cref="Sees"/>), as a configured
    /// command's is read (<see cref="CommandSlots"/>) - those its own variables assigned it (<see cref="CommandPlace.Assigned"/>).
    /// </summary>
    private CommandPlace Place(PlacedLeg leg, SetUpConfinement? confinement, SetUpCommandLine command)
    {
        var (directory, given) = Start(leg, confinement, command);
        var environment = Sees(given);

        return new(
            directory,
            leg.HostTreeRoot,
            leg.Os,
            _files,
            name => environment.GetValueOrDefault(name),
            () => environment,
            PhaseEnvironment.Layered(command.Env))
        {
            AccountHome = host.AccountHome,
        };
    }

    /// <summary>
    /// The commands <paramref name="direction"/> of the set-up <paramref name="use"/> runs for <paramref name="leg"/>, given
    /// <paramref name="values"/>; none where they cannot be resolved, which is said where they would run, as it always is.
    /// </summary>
    private IReadOnlyList<SetUpCommandLine> Resolved(HarnessConfig config, SetUpUse use, IReadOnlyDictionary<string, string> values, SetUpDirection direction, PlacedLeg leg)
    {
        try
        {
            return _setUps.Resolve(config, use.Name, values, direction, leg.Os, leg.HostTreeRoot);
        }
        catch (HarnessException caught) when (KnownCauses.Answerable(caught))
        {
            return [];
        }
    }

    /// <summary>
    /// Where a command that did not pass under <paramref name="confinement"/> ran, and what is not there: a command that needs a
    /// file of the tree finds none in the empty directory it runs from, and is told so rather than left to read as one that
    /// failed on its own.
    /// </summary>
    private static string Outside(SetUpConfinement confinement)
        => $"; it ran from '{confinement.Directory}', an empty directory outside every tree, as agentPolicy.isolation "
            + $"\"{Agents.Isolation.AgentIsolationMode.Required}\" runs a set-up's commands, where nothing of the tree is found - a file the command names "
            + "relatively, the project a program looks for where it runs, a compose file, a package's scripts: keep what the command reads outside the "
            + "trees and name it by its whole path, or bring what it serves up by hand";

    /// <summary>
    /// A set-up this leg holds: which, with what values, its fact, whether another leg had it up already, and whether its
    /// up command started.
    /// </summary>
    private sealed record Held(string Name, IReadOnlyDictionary<string, string> Values, int Fact, bool Joined)
    {
        /// <summary>Whether a command of this leg's brought it up, or another leg's: so it is the leg's to bring down.</summary>
        public bool Started { get; set; }

        /// <summary>Whether a command of its was not let start, its machine giving it no process slot in the time its rule allows.</summary>
        public bool NotLetStart { get; set; }

        /// <summary>
        /// The place the walk could not see past that an up command of its met, said in its record as that command's cause,
        /// for the run to end refused naming it: raised as it came at once, once that record says it, every set-up let go on
        /// the way out. Only an up command's is kept here: the one a down command met is what letting the set-ups go met
        /// (<see cref="LettingGo.Keep"/>), another fact, which is said beside this one where both are.
        /// </summary>
        public ExceptionDispatchInfo? Untold { get; set; }

        /// <summary>
        /// The stop that ended an up command of its, said in its record as that command's cause (<see cref="SetUpCauses.Stopped"/>):
        /// raised as it came at once, once that record says it, every set-up let go on the way out, the leg stopped. Only an
        /// up command's is kept: a down command runs to its end however the run was stopped, and its stop is said in the
        /// record and the letting go gone on with.
        /// </summary>
        public ExceptionDispatchInfo? Stop { get; set; }
    }

    /// <summary>
    /// What letting a leg's set-ups go met, kept as it is met by the one keeper of what bringing set-ups down meets
    /// (<see cref="BringingDown"/>), and the one way each line said while they are let go is told - each set-up's, and the
    /// wait's for them, told from beside the letting go while it lasts. A line that cannot be told is kept as what was met and
    /// said, with why, in the record of the set-up being let go as it was told, every one of them, never raised: every set-up
    /// is still let go and every hold released, and the wait goes on until they are.
    /// </summary>
    /// <param name="progress">Where each line is told: the leg's.</param>
    private sealed class LettingGo(Action<string> progress)
    {
        private readonly Lock _gate = new();

        /// <summary>Each line that could not be told, and why, in the order tried, with the set-up being let go as it was.</summary>
        private readonly List<(Held Taken, string Said, Exception Why)> _untellable = [];

        private readonly BringingDown _down = new();
        private Held? _going;

        /// <summary>Marks <paramref name="taken"/> the set-up being let go: each line told from now is told of it.</summary>
        public void Going(Held taken)
        {
            lock (_gate)
            {
                _going = taken;
            }
        }

        /// <summary>Keeps <paramref name="met"/>, as what bringing set-ups down met is kept (<see cref="BringingDown.Keep"/>).</summary>
        public void Keep(Exception met) => _down.Keep(met);

        /// <summary>
        /// Tells <paramref name="line"/>. One that cannot be told is kept (<see cref="BringingDown.Tell"/>) and said in the
        /// record of the set-up being let go once all are, never raised.
        /// </summary>
        public void Tell(string line) => _down.Tell(() => progress(line), why => Untellable($"'{line}'", why));

        /// <summary>
        /// Tells every wait deep below the letting go as <see cref="Tell"/> tells a line, in place of the operation's own teller,
        /// until the answer is disposed (<see cref="BringingDown.TellingWaits"/>).
        /// </summary>
        public IDisposable TellingWaits() => _down.TellingWaits(progress, (line, why) => Untellable($"'{line}'", why));

        /// <summary>
        /// Keeps <paramref name="why"/> what <paramref name="said"/> names - a line of this letting go's own, what a down
        /// command's run says beside its log, and what that log does not hold (<see cref="PhaseRequest.Unsaid"/>) - could not be
        /// told, beside every one before it.
        /// </summary>
        public void Unsaid(string said, Exception why)
        {
            Keep(why);
            Untellable(said, why);
        }

        /// <summary>Holds <paramref name="said"/>, which could not be told for <paramref name="why"/>, for the record of the set-up being let go.</summary>
        private void Untellable(string said, Exception why)
        {
            lock (_gate)
            {
                if (_going is { } taken)
                {
                    _untellable.Add((taken, said, why));
                }
            }
        }

        /// <summary>
        /// What letting the set-ups go met, once no line is told of it any more: each line that could not be told said in the
        /// record of its set-up, each with why, in the order tried, one held and never tried given a record to say it in
        /// (<see cref="Reached"/>); and everything met, raised together, each place the walk could not see past first
    /// (<see cref="BringingDown.Met"/>), else null.
        /// </summary>
        /// <param name="facts">What the leg did with each set-up, in the order named.</param>
        public Exception? Ended(SetUpFact?[] facts)
        {
            lock (_gate)
            {
                foreach (var lines in _untellable.GroupBy(line => line.Taken.Fact))
                {
                    var fact = Reached(facts, lines.First().Taken);
                    var said = lines.Select(line => $"{line.Said} ({Why(line.Why)})").ToList();

                    facts[lines.Key] = fact with
                    {
                        Detail = Joined(fact.Detail, $"{(said.Count == 1 ? "a line" : "lines")} its letting go said could not be told: {string.Join(", ", said)}"),
                    };
                }

                return _down.Met;
            }
        }
    }
}

/// <summary>What a leg did with one set-up its work named: how it came up for the leg, and how the leg let go of it.</summary>
/// <param name="Name">The set-up, as declared.</param>
/// <param name="Up">How it came up: <see cref="BroughtUp"/>, <see cref="Joined"/>, <see cref="Failed"/> or <see cref="NotTried"/>.</param>
/// <param name="Down">
/// How the leg let go of it: <see cref="BroughtDown"/>, <see cref="LeftUp"/> or <see cref="Failed"/>; <see langword="null"/>
/// where nothing of it was the leg's to bring down.
/// </param>
/// <param name="Detail">Why one of them failed, where one did, and what letting it go met.</param>
/// <param name="Inputs">The value each of its inputs was given.</param>
/// <remarks>Wherever it is read back - a ledger's line among them (<see cref="Execution.LedgerDocument"/>) - <paramref name="Name"/> and <paramref name="Up"/> must be there, as every release that wrote one wrote both; each other member is left out where it is null, and read so.</remarks>
public sealed record SetUpFact([property: JsonRequired] string Name, [property: JsonRequired] string Up, string? Down = null, string? Detail = null, IReadOnlyDictionary<string, string>? Inputs = null)
{
    /// <summary>The leg brought it up.</summary>
    public const string BroughtUp = "brought-up";

    /// <summary>Another leg had brought it up, and the leg used it.</summary>
    public const string Joined = "joined";

    /// <summary>A command of it did not pass.</summary>
    public const string Failed = "failed";

    /// <summary>The leg held it and never tried to bring it up, what came before it ending the leg: recorded only where letting go of it met something.</summary>
    public const string NotTried = "not-tried";

    /// <summary>The leg was the last to use it, and brought it down.</summary>
    public const string BroughtDown = "brought-down";

    /// <summary>Another leg still used it, and brings it down.</summary>
    public const string LeftUp = "left-for-other-legs";

    /// <summary>Whether the leg brought it up, or used it, and did not bring it down: what it started may still run.</summary>
    public bool LeftRunning => Down == Failed;

    /// <summary>How a set-up left running is brought down, as every line saying so says it.</summary>
    /// <param name="name">The set-up.</param>
    /// <param name="inputs">The values it was brought up with, given again.</param>
    public static string Remedy(string name, IReadOnlyDictionary<string, string>? inputs)
    {
        var given = (inputs ?? new Dictionary<string, string>())
            .OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase)
            .Select(pair => $"{pair.Key}={pair.Value}")
            .Select(pair => $" {CommandLineInputs.Option} {(pair.Any(char.IsWhiteSpace) ? $"\"{pair}\"" : pair)}");

        return $"'{ToolPackage.Command} {SetUpService.DownCommand} {name}{string.Concat(given)}', run in the tree the leg worked in, brings it down";
    }

    /// <summary>The fact as the leg's line says it.</summary>
    public string Describe()
        => $"set-up '{Name}'{SetUpValues.Said(Inputs ?? new Dictionary<string, string>())} {Up.Replace('-', ' ')}"
            + (Down is null ? string.Empty : Down == Failed ? ", not brought down" : $", {Down.Replace('-', ' ')}")
            + (Detail is null ? string.Empty : $": {Detail}");
}
