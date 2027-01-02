using System.Runtime.ExceptionServices;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Runners;
using DssHarness.Core.Runs;
using DssHarness.Core.Tools;

namespace DssHarness.Core.SetUps;

/// <summary>
/// A set-up's <c>up</c> or <c>down</c> commands: what they start, read once for <c>up &lt;name&gt;</c> and
/// <c>down &lt;name&gt;</c>, which run them at the root of the tree they were given, and for a leg that sets up, which
/// runs them in its own tree.
/// </summary>
public interface ISetUpService : DssHarness.Core.Application.IUseCase
{
    /// <summary>
    /// Runs the commands <paramref name="direction"/> names for the set-up <paramref name="name"/> at the root of the tree
    /// <paramref name="directory"/> is in, on this machine, in turn - each once the one before it exited 0 - its inputs
    /// given <paramref name="inputs"/> over their defaults, their output streamed as it arrives.
    /// </summary>
    /// <param name="directory">A directory inside the tree.</param>
    /// <param name="direction">Up or down.</param>
    /// <param name="name">The set-up's name as typed; matched ignoring case.</param>
    /// <param name="inputs">What <c>--input name=value</c> gave, by input.</param>
    /// <param name="cancellationToken">Stops the command running, and every process it started.</param>
    /// <returns>
    /// Each command that ran, in turn, and the words of each not run - and, where one stopped them before it could exit of
    /// itself (<see cref="SetUpReport.Stop"/>), the code the command ends with and why, whatever had run before it: a
    /// program that could not start (<see cref="HarnessExit.ToolMissing"/>); for up, a program that builds or runs tests
    /// given none of this machine's process slots in the time its rule allows (<see cref="LegExit.NotAdmitted"/>) - a down
    /// command's never waits for a slot, nor is refused one: it takes one free at once, or runs without one, saying so; a
    /// slot whose rule or record could not be read (its own code); a place the walk could not see past, where this machine's
    /// slot records lead past one (<see cref="HarnessExit.Refused"/>, the place carried, <see cref="SetUpStop.PartWay"/>); or
    /// a stop (<see cref="HarnessExit.Cancelled"/>), the command it stopped among those that ran where it had started.
    /// </returns>
    /// <exception cref="HarnessException">
    /// The name is not declared, or the values given cannot be had (<see cref="HarnessExit.UsageError"/>); the set-up
    /// names no command for this machine's platform, or a program the configuration does not allow; or a command runs
    /// this tool beside a program that builds or runs tests; or, for down, a leg of a run still uses it
    /// (<see cref="HarnessExit.Refused"/>): nothing was run.
    /// </exception>
    /// <remarks>
    /// What ends the commands and is raised - for up, a line of it that could not be told, a command's own once that command
    /// has ended; a failure of a file, or a defect of this tool, for down raised with what bringing it down had met beside it,
    /// that end first - carries
    /// the stopped form of the command's document, saying each command that ran before it and each not run
    /// (<see cref="RaisedDocuments"/>).
    /// </remarks>
    Task<SetUpReport> RunAsync(
        string directory,
        SetUpDirection direction,
        string name,
        IReadOnlyDictionary<string, string> inputs,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// What each command <paramref name="direction"/> names for the declared set-up <paramref name="name"/> starts on a
    /// <paramref name="platformKey"/> machine at <paramref name="treeRoot"/>, in the order they run, its words, its working
    /// directory and its variables' values filled in with <paramref name="values"/>.
    /// </summary>
    /// <param name="config">The configuration that declares the set-up.</param>
    /// <param name="name">The set-up's name as declared.</param>
    /// <param name="values">Every input's value, as <see cref="SetUpValues.Resolve"/> gives them.</param>
    /// <param name="direction">Up or down.</param>
    /// <param name="platformKey">The platform of the machine the commands run on.</param>
    /// <param name="treeRoot">
    /// The root of the tree the commands run in, which a working directory is read from, and the repository a program
    /// named by its path must be inside.
    /// </param>
    /// <exception cref="HarnessException">
    /// The configuration declares no such set-up, or it names no command for the platform, or a command that names no
    /// program, runs in what is no directory, or names a program the configuration does not allow
    /// (<see cref="HarnessExit.Refused"/>).
    /// </exception>
    IReadOnlyList<SetUpCommandLine> Resolve(
        HarnessConfig config,
        string name,
        IReadOnlyDictionary<string, string> values,
        SetUpDirection direction,
        string platformKey,
        string treeRoot);
}

/// <inheritdoc cref="ISetUpService" />
/// <param name="contextLoader">Reads the tree and its configuration.</param>
/// <param name="processRunner">Starts each command's program.</param>
/// <param name="platform">Says which platform's commands run.</param>
/// <param name="toolPolicy">Says whether a command's program may run.</param>
/// <param name="programFloors">Finds each command's program as a leg on this machine finds what it starts.</param>
/// <param name="holds">Says which legs still use a set-up a typed down would bring down.</param>
/// <param name="output">Where the command says what it runs, and each command's output goes.</param>
/// <param name="slots">Takes one of this machine's process slots for a command whose program is heavy, for exactly its run.</param>
public sealed class SetUpService(
    IHarnessContextLoader contextLoader,
    IProcessRunner processRunner,
    IHostPlatform platform,
    ActionToolPolicy toolPolicy,
    ProgramFloors programFloors,
    SetUpHolds holds,
    IHarnessOutput output,
    CommandSlots slots) : ISetUpService
{
    /// <summary>The command that runs a set-up's <c>up</c> commands, named as its key is.</summary>
    public const string UpCommand = SetUpConfig.UpKey;

    /// <summary>The command that runs a set-up's <c>down</c> commands, named as its key is.</summary>
    public const string DownCommand = SetUpConfig.DownKey;

    private readonly IHarnessContextLoader _contextLoader = contextLoader;
    private readonly IProcessRunner _processRunner = processRunner;
    private readonly IHostPlatform _platform = platform;
    private readonly ActionToolPolicy _toolPolicy = toolPolicy;
    private readonly ProgramFloors _programFloors = programFloors;
    private readonly SetUpHolds _holds = holds;
    private readonly IHarnessOutput _output = output;
    private readonly CommandSlots _slots = slots;

    /// <summary>A command's environment where nothing is added to what it inherits.</summary>
    private static readonly IReadOnlyDictionary<string, string?> Inherited = new Dictionary<string, string?>(StringComparer.Ordinal);

    /// <summary>The clock a command stopped before it exited is timed on, from its start to its stop; tests give one of their own.</summary>
    internal TimeProvider Clock { get; init; } = TimeProvider.System;

    /// <summary>The command, and the key in <c>config.json</c>, of <paramref name="direction"/>.</summary>
    /// <param name="direction">Up or down.</param>
    public static string CommandName(SetUpDirection direction) => SetUpConfig.KeyOf(direction);

    /// <inheritdoc />
    public async Task<SetUpReport> RunAsync(
        string directory,
        SetUpDirection direction,
        string name,
        IReadOnlyDictionary<string, string> inputs,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(inputs);

        var context = await _contextLoader.LoadAsync(directory, cancellationToken).ConfigureAwait(false);
        var config = context.Config;
        var root = context.Layout.RepositoryRoot;
        var declared = DeclaredName.In(config.SetUp.Keys, name)
            ?? throw new HarnessException(HarnessExit.UsageError, DeclaredName.NotDeclared(name, "setUp", config.SetUp.Keys));
        var values = SetUpValues.Resolve(declared, config.SetUp[declared], inputs, CommandLineInputs.Option, out var problems);

        if (problems.Count > 0)
        {
            throw new HarnessException(HarnessExit.UsageError, $"{string.Join("; ", problems)}. Nothing was run.");
        }

        var commands = Resolve(config, declared, values, direction, _platform.PlatformKey, root);

        // One rule for every program this tool starts: a command whose program builds or runs tests holds one of this
        // machine's process slots for its run, as a leg's does, and one that runs this tool beside such a program is refused
        // - the one is never run in a slot, the other only in one. Every command is read before the first starts.
        var runs = commands.Select(command => _slots.Read([command.FileName, .. command.Arguments], root, _platform.PlatformKey, command.Directory, command.Env)).ToList();

        foreach (var (command, read) in commands.Zip(runs))
        {
            if (read.Mixed is { } mixed)
            {
                throw new HarnessException(
                    HarnessExit.Refused,
                    $"set-up '{declared}' {CommandName(direction)} command {command} {mixed}: run each as a command of its own. Nothing was run.") { Mend = EndMend.OfFile(HarnessLayout.ConfigFileRelative) };
            }
        }

        // Brought down under legs still using it, their work would go on against services that are gone, and fail for a
        // reason no line of theirs says. The last of them brings it down as it ends.
        if (direction == SetUpDirection.Down)
        {
            var sharing = new SetUpSharing(await _contextLoader.RepositoryOfAsync(context, cancellationToken).ConfigureAwait(false), config.SetUp[declared].MachineWide);

            if (_holds.HeldOn(declared, root, sharing) is { Count: > 0 } held)
            {
                throw new HarnessException(
                    HarnessExit.Refused,
                    $"set-up '{declared}' {(sharing.MachineWide ? "on this machine" : $"in '{_output.Shown(root)}'")} is still used by "
                    + $"{string.Join(", ", held.Select(hold => _holds.Said(hold, root)))}: "
                    + $"the last of them brings it down as it ends (record: '{_output.Shown(_holds.Location)}'). Nothing was run.");
            }
        }

        // Looked for as a leg on this machine looks for what it starts - on the PATH, then where toolSearchDirectories
        // names, each declared tool held to its minimum version - so a program a leg's command found, this one finds too,
        // and so does every program it starts by a declared tool's name.
        var floors = ToolFloor.Of(config.Tools);
        var search = await _programFloors
            .ResolveAsync(
                [.. commands.Select(command => command.FileName).Distinct(StringComparer.Ordinal), .. floors.Select(floor => floor.Name)],
                ToolSearchDirectories.For(config.ToolSearchDirectories, _platform.PlatformKey),
                floors,
                cancellationToken)
            .ConfigureAwait(false);

        var ran = new List<SetUpRan>();

        // A down command runs whatever telling a line raises, as a leg's does: each line told through the one keeper of what
        // bringing a set-up down meets, answered on the report once the last command has run. An up's own line that cannot be
        // told is raised where it is told; what its command says, once that command has ended.
        var down = direction == SetUpDirection.Down ? new BringingDown() : null;

        // And each wait deep below its commands - for a child's output to end, for what a stop ended to go, for another
        // process's change of a machine-wide record - told through that keeper too, from before the first down command until
        // the last has ended and its slot is given back, never through the session's own teller, which raises.
        using var waits = down?.TellingWaits(line => _output.Info(CommandName(direction), line));

        // Every command's slot asked through one keeper, as a leg's set-ups' are (UnansweredSlots): the place an ask meets in
        // this machine's slot records kept with them, a down command's ask the keeper's own.
        var asks = new UnansweredSlots(SlotAsync);
        var unit = $"set-up {declared} {CommandName(direction)}";

        // In turn, each once the one before it exited 0: a command that did not stops the rest, which are said as not run. One
        // that could not start, was not let start or was stopped ends the command, saying which ran before it - what they
        // brought up is up, and its down commands are owed - so every way the commands end answers in the one report; and
        // what ends them raised as it came - a line of up's that could not be told, a defect - carries that report's document
        // with it, so whatever the command raises, its answer says what ran and what did not (RaisedDocuments).
        try
        {
            foreach (var (index, (command, read)) in commands.Zip(runs).Index())
            {
                var where = command.Directory ?? root;
                long? started = null;

                // What the command's program prints, and what its end could not reach, told as they come through the one keeper
                // of the command's lines (ICommandLines): a down's into the keeper of bringing it down (BringingDown.Command); an
                // up's through the one keeper a phase's are kept by, each with what it was - a line it printed, a warning, what
                // giving its slot back said (UntoldLines) - until the command has ended, then raised together, each place first.
                // Its output echoed as a phase's is, each stream's echo ended at its first line that cannot be told (Echoes), so
                // that line's failure is kept once whatever it prints after.
                ICommandLines kept = down is null ? new UntoldLines() : down.Command();

                Info($"'{declared}'{SetUpValues.Said(values)} in '{_output.Shown(where)}': {command}");

                // What an end of the command other than a stop raised with a line of it that could not be told beside it, where
                // it did: raised as it is, never taken as the command's cause below - what giving its slot back met alone is.
                Exception? carried = null;

                try
                {
                    // Asked once the command is known to start here, and before it does; given back as it ends, however that is. An
                    // up command waits for one; a down command, which ends what an up command brought up, takes one free at once or
                    // runs without, saying why - never waiting, never refused (UnansweredSlots.FreeSlotAsync).
                    var slot = read.Slotted is null ? null
                        : direction == SetUpDirection.Up ? await asks.AdmitAsync(UnitAdmission.HeavyProgram(unit, why: read.Why), cancellationToken).ConfigureAwait(false)
                        : await asks
                            .FreeSlotAsync(
                                unit,
                                read.Why,
                                why => Info($"{command} runs without one of this machine's process slots: {why}"),
                                cancellationToken)
                            .ConfigureAwait(false);

                    // What ended the command other than its exit, where something did.
                    Exception? ending = null;

                    try
                    {
                        if (slot?.Refusal is { } refusal)
                        {
                            return Report(new SetUpStop(LegExit.NotAdmitted, Line(ReportText.Sentence(SetUpCauses.NotLetStart(refusal)), index, started: false)), index);
                        }

                        started = Clock.GetTimestamp();

                        // Read against where the command runs, never this process's own directory: '-C' runs a command somewhere
                        // this process is not.
                        var result = await _processRunner
                            .RunAsync(
                                new ProcessRequest
                                {
                                    FileName = command.FileName,
                                    Arguments = command.Arguments,
                                    WorkingDirectory = where,

                                    // Told the slot it runs under, so a command of this tool it starts runs under it and waits for no other.
                                    Environment = slot?.Fact.Record is { } record ? LegAdmission.UnderSlot(Given(command), record) : Given(command),
                                    ProgramDirectories = search.Directories,
                                    OnOutputLine = line => Echo(kept, error: false, () => _output.Raw(line)),
                                    OnErrorLine = line => Echo(kept, error: true, () => _output.RawError(line)),
                                    OutputKept = StreamKept.Tail,
                                    ErrorKept = StreamKept.Tail,
                                },
                                cancellationToken)
                            .SayingUnreached($"'{declared}'", line => Warn(kept, line))
                            .ConfigureAwait(false);

                        ran.Add(new SetUpRan(command.Command, result.ExitCode, result.Duration));
                    }
                    catch (Exception ex)
                    {
                        ending = ex;
                        throw;
                    }
                    finally
                    {
                        // What giving it back meets hides nothing that ended the command, and leaves no down command after it unrun.
                        if (slot is not null)
                        {
                            GiveBack(slot, ending, kept, exited: ran.Count > index);
                        }

                        // Whatever but a stop ended an up command carries what it could not tell beside it, each place first; a
                        // stop's is said after it (SetUpReport.Unsaid). A stop raised together with a defect is none
                        // (KnownCauses.StoppedWithoutDefect): what the command could not tell is raised beside it, never dropped.
                        if (ending is not null && !KnownCauses.StoppedWithoutDefect(ending) && kept.Met(ending) is { } met)
                        {
                            carried = UntoldLines.Of(met).Any(each => !each.Slot) ? met : null;
                            ExceptionDispatchInfo.Throw(met);
                        }
                    }

                    // An up command that exited of itself and could not tell something of it ends there, so what ran says how it
                    // exited: where its slot could not be given back, or a place is among it, the commands end of it, each part
                    // said by what it was (Ended); lines alone, none a place, are raised as they came - one read as several are.
                    if (kept.Met(ending: null) is { } untold)
                    {
                        if (UntoldLines.Of(untold).Any(each => each.Slot) || KnownCauses.PlaceAmong(untold) is not null)
                        {
                            return Ended(untold, index, started: false);
                        }

                        ExceptionDispatchInfo.Throw(Untold(untold));
                    }
                }
                catch (Exception ex) when (KnownCauses.StoppedWithoutDefect(ex) && cancellationToken.IsCancellationRequested)
                {
                    // Stopped once its child had started, it ran, and what it brought up may be up; stopped before, it did not.
                    // A stop raised together with a defect is none (KnownCauses.StoppedWithoutDefect): raised as the defect it
                    // is, as a defect alone is, never answered in a stop's words.
                    var begun = KnownCauses.FirstEnd(ex) is ProcessStoppedException ? started : null;

                    if (begun is { } since)
                    {
                        ran.Add(new SetUpRan(command.Command, ExitCode: null, Clock.GetElapsedTime(since)));
                    }

                    // A line of its that could not be told before the stop is said after it, as a down's is.
                    return Ended(ex, index, begun is not null) with { Unsaid = kept.Met(ending: null) ?? down?.Met };
                }
                catch (Exception ex) when (!ReferenceEquals(ex, carried) && SetUpCauses.Reads(ex)
                    && (KnownCauses.PlaceAmong(ex) is not null || !KnownCauses.FileFailure(KnownCauses.FirstEnd(ex))))
                {
                    // A place, whatever it was met beside, is taken as the command's cause, what ran said - but where an end of the
                    // command raised it with a line of the command's that could not be told, which is raised as it is, a place
                    // among it or not; a failure of a file is raised - a down's beside what bringing it down had met.
                    return Ended(ex, index, started: false);
                }

                if (!ran[^1].Succeeded)
                {
                    break;
                }
            }
        }
        catch (Exception ex)
        {
            // A down keeps what bringing it down had met: raised beside what ended it, that end first (KnownCauses.BesideFailure),
            // so a place met telling a line before a defect is never dropped for it.
            var raised = KnownCauses.BesideFailure(ex, down?.Met);
            var sofar = Report(stop: null, ran.Count);

            RaisedDocuments.Carry(raised, CommandName(direction), (exitCode, summary) => SetUpReports.Stopped(exitCode, summary, sofar));
            ExceptionDispatchInfo.Throw(raised);
        }

        return Report(stop: null, ran.Count);

        // What ran, and the words of each command from the first not run.
        SetUpReport Report(SetUpStop? stop, int notRunFrom)
            => new(direction, declared, values, _platform.PlatformKey, _output.Shown(root), [.. ran], [.. commands.Skip(notRunFrom).Select(command => command.Command)])
            {
                Stop = stop,
                Unsaid = down?.Met,
            };

        // One line of the commands' told: raised where it cannot be and they bring the set-up up - read as several are
        // (Untold) - kept where they bring it down.
        void Tell(Action line)
        {
            if (down is not null)
            {
                down.Tell(line);
                return;
            }

            try
            {
                line();
            }
            catch (Exception ex)
            {
                ExceptionDispatchInfo.Throw(Untold(ex));
            }
        }

        // What an up could not tell, raised: a failure of a file by itself in its own code and words, as several raised together
        // are and as the one reader of what was raised reads one (KnownCauses.UnplacedInOtherWords, KnownCauses.MeaningAmong) -
        // never a defect's; anything else as it came.
        static Exception Untold(Exception met) => KnownCauses.FileFailure(met) ? KnownCauses.UnplacedInOtherWords(met, words => words) : met;

        void Info(string message) => Tell(() => _output.Info(CommandName(direction), message));

        // A line of the command's program echoed by its stream's one echo, what it cannot tell kept with what it was.
        static void Echo(ICommandLines kept, bool error, Action echo)
            => kept.Echo(error, () => error ? "a line it printed to its error output, echoed no further" : "a line it printed, echoed no further", echo);

        // What the command's end could not reach or end, said as a warning, what cannot be told kept by its words.
        void Warn(ICommandLines kept, string line) => kept.Say(() => $"the warning {line}", () => _output.Warn(CommandName(direction), line));

        // The slot a command held given back: what that meets kept with what bringing the set-up down met; an up's, once its
        // command exited or anything but a stop ended it - a stop raised together with a defect is none
        // (KnownCauses.StoppedWithoutDefect) - kept with what that command could not tell, as what giving its slot back said,
        // else raised - beside the stop, where one ended it, hiding neither; a place among it kept by the keeper of the slot
        // asks as well, as the slot is given back (Admission.Telling), so no down command after it asks.
        static void GiveBack(Admission slot, Exception? ending, ICommandLines kept, bool exited)
        {
            if (kept.KeepsEveryGivingBack || exited || (ending is not null && !KnownCauses.StoppedWithoutDefect(ending)))
            {
                kept.Say(() => "what giving its process slot back said", slot.Dispose, slot: true);
            }
            else if (EachPart.Met(ending, slot.Dispose) is { } met && !ReferenceEquals(met, ending))
            {
                ExceptionDispatchInfo.Throw(met);
            }
        }

        // The commands stopped at the one at index at by what was raised, its program started or not: said as the command's
        // cause in a leg's set-up's words (SetUpCauses), with what ran before it, read by what it holds and never by the type
        // several things met were raised together as - its code, and the place it carries, by the one reader of that
        // (KnownCauses.MeaningAmong). Where it names a place the walk could not see past - its slot's, where this machine's
        // slot records lead past one, whatever it was met beside - that place is carried on the report (KnownCauses.PartWay),
        // its code read only by the answer the stop makes with its place (SetUpStop.Outcome) - never let through, which would
        // lose what ran.
        SetUpReport Ended(Exception raised, int at, bool started)
        {
            // One that had exited of itself ran, whatever it then could not tell or give back, and says how it exited. One that
            // exited other than 0 ends as its failure does, what it met after said after it - a place carried as a down's is
            // (SetUpReports.Unsaid, KnownCauses.AfterTheEnd, never by the place) - for a refusal would hide what it came to; one
            // that exited 0 ends of what it met, each part said by what it was (SetUpCauses.AfterItEnded), its code what they
            // come to (KnownCauses.MeaningAmong) - 70 where a defect is among them.
            var exited = !started && ran.Count > at;

            if (exited && !ran[at].Succeeded && !KnownCauses.Stopped(raised))
            {
                return Report(stop: null, at + 1) with { Unsaid = raised };
            }

            var line = Line(ReportText.Sentence(exited ? SetUpCauses.AfterItEnded($"exited {ran[at].ExitCode}", raised) : SetUpCauses.Of(raised)), at, started || exited);
            return Report(new SetUpStop(KnownCauses.PartWay(raised, KnownCauses.MeaningAmong(raised).ExitCode), line), started || exited ? at + 1 : at);
        }

        // The line naming the command at index at, which ended as how says, started or not, each command before it that ran -
        // all of them, each having exited 0 - and those after it, not run.
        string Line(string how, int at, bool started)
        {
            var after = commands.Skip(at + 1).ToList();

            return $"set-up '{declared}' {CommandName(direction)} command {commands[at]} {how} "
                + (at == 0 && !started
                    ? "Nothing was run."
                    : (at == 0 ? "Nothing ran before it" : $"{string.Join(", then ", ran.Take(at).Select(each => each.ToString()))} ran before it")
                        + (after.Count == 0 ? "." : $"; {string.Join(", ", after.Select(each => each.ToString()))} {(after.Count == 1 ? "was" : "were")} not run."));
        }

        // Waited for or taken free at once as the unit says, said after each line of its wait and after its refusal where
        // something says why its program is heavy.
        Task<Admission?> SlotAsync(UnitAdmission asked, CancellationToken token)
            => _slots.TakeAsync(
                RunId.New().Value,
                CommandName(direction),
                asked.Unit,
                root,
                root,
                asked.Waits,
                asked.Why,
                Info,
                token);
    }

    /// <summary>What <paramref name="command"/> is given over what it inherits: its own variables, where it names any.</summary>
    private static IReadOnlyDictionary<string, string?> Given(SetUpCommandLine command)
        => command.Env.Count == 0 ? Inherited : command.Env.ToDictionary(pair => pair.Key, string? (pair) => pair.Value, StringComparer.Ordinal);

    /// <inheritdoc />
    public IReadOnlyList<SetUpCommandLine> Resolve(
        HarnessConfig config,
        string name,
        IReadOnlyDictionary<string, string> values,
        SetUpDirection direction,
        string platformKey,
        string treeRoot)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(values);
        ArgumentException.ThrowIfNullOrWhiteSpace(platformKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(treeRoot);

        var owner = $"setUp '{name}' {CommandName(direction)}";

        // A tree a leg works in reads its own configuration, which may be older than the one the run was asked from.
        if (!config.SetUp.TryGetValue(name, out var setUp))
        {
            throw new HarnessException(HarnessExit.Refused, $"{DeclaredName.NotDeclared(name, "setUp", config.SetUp.Keys)} Nothing was run.");
        }

        var sequences = setUp.Line(direction);
        var sequence = sequences.For(platformKey)
            ?? throw new HarnessException(
                HarnessExit.Refused,
                $"{owner} has no command for {platformKey}: it names {string.Join(", ", sequences.Values.Keys)}. Nothing was run.");

        return [.. sequence.Commands.Select(command => Resolved(config, owner, command, values, treeRoot))];
    }

    /// <summary>
    /// What <paramref name="command"/> starts at <paramref name="treeRoot"/>: each word, its working directory and its
    /// variables' values filled in with <paramref name="values"/> apart - so a value holding a space is still the one word it
    /// was written as - its directory made whole against the tree, and its program, a path, read from where it runs.
    /// </summary>
    private SetUpCommandLine Resolved(HarnessConfig config, string owner, SetUpCommand command, IReadOnlyDictionary<string, string> values, string treeRoot)
    {
        var said = $"{owner} {command}";

        // The file was refused for these already; a configuration built in memory is held to the same.
        if (command.Command.Count == 0 || string.IsNullOrWhiteSpace(command.Command[0]))
        {
            throw new HarnessException(HarnessExit.Refused, $"{said} names no program. Nothing was run.") { Mend = EndMend.OfFile(HarnessLayout.ConfigFileRelative) };
        }

        var filled = command.Command.Select(word => LegPathNames.Fill(word, values, said)).ToList();
        string? directory = null;

        if (command.WorkingDirectory is { Length: > 0 } written)
        {
            var named = LegPathNames.Fill(written, values, said);

            try
            {
                directory = Path.GetFullPath(named, treeRoot);
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
                throw new HarnessException(HarnessExit.Refused, $"{said} runs in '{named}', which is no directory: {ex.Message} Nothing was run.");
            }
        }

        var env = new EnvironmentVariables(command.Env.Select(pair => KeyValuePair.Create(pair.Key, LegPathNames.Fill(pair.Value, values, said))));

        if (string.IsNullOrWhiteSpace(filled[0]))
        {
            throw new HarnessException(HarnessExit.Refused, $"{said} names no program once its inputs are filled in. Nothing was run.") { Mend = EndMend.OfFile(HarnessLayout.ConfigFileRelative) };
        }

        if (_toolPolicy.Classify(filled[0], config.Tools, treeRoot, directory) == ProgramAllowance.Undeclared)
        {
            throw new HarnessException(
                HarnessExit.Refused,
                $"{owner} '{filled[0]}' {ActionToolPolicy.Undeclared(config.Tools)}. Nothing was run.") { Mend = EndMend.OfFile(HarnessLayout.ConfigFileRelative) };
        }

        return new SetUpCommandLine(command.Command, ProcessRunner.Anchored(filled[0], directory ?? treeRoot), [.. filled.Skip(1)], directory, env);
    }
}

/// <summary>What one of a set-up's commands starts.</summary>
/// <param name="Command">The command's words, as the configuration wrote them for this platform, before its inputs are filled in.</param>
/// <param name="FileName">Its program: a name looked for on PATH, or a full path read against where it runs.</param>
/// <param name="Arguments">Its arguments, one each, its inputs filled in.</param>
/// <param name="Directory">Where it runs, whole, where it names a working directory; <see langword="null"/> where it runs where its set-up runs.</param>
/// <param name="Environment">Its own variables, its inputs filled in; <see langword="null"/> or empty where it names none.</param>
public sealed record SetUpCommandLine(
    IReadOnlyList<string> Command,
    string FileName,
    IReadOnlyList<string> Arguments,
    string? Directory = null,
    EnvironmentVariables? Environment = null)
{
    /// <summary>Its own variables, none where it names none.</summary>
    public EnvironmentVariables Env => Environment ?? new();

    /// <summary>The command as a refusal shows it: its words as written (<see cref="CommandList.Said"/>).</summary>
    public override string ToString() => CommandList.Said(Command);
}

/// <summary>
/// One of a set-up's commands that ran - its program started: its words, how it exited, or that it was stopped before it
/// exited, and how long it ran.
/// </summary>
/// <param name="Command">Its words, as the configuration wrote them for this platform.</param>
/// <param name="ExitCode">The code its program exited with; <see langword="null"/> where it was stopped before it exited.</param>
/// <param name="Duration">How long it ran.</param>
public sealed record SetUpRan(IReadOnlyList<string> Command, int? ExitCode, TimeSpan Duration)
{
    /// <summary>Whether the program exited zero.</summary>
    public bool Succeeded => ExitCode == 0;

    /// <summary>
    /// The command and how it ended, as a line says it: <c>["docker", "compose", "up"] exited 0</c>, or, where it was stopped
    /// before it exited, in the one spelling of a set-up's stop once its program had started
    /// (<see cref="SetUpCauses.Stopped"/>): <c>... was stopped before it exited</c>.
    /// </summary>
    public override string ToString() => $"{CommandList.Said(Command)} {(ExitCode is { } code ? $"exited {code}" : SetUpCauses.Stopped(started: true))}";
}

/// <summary>
/// Why a set-up's commands stopped before one of them could exit of itself - it could not start, was not let start, could
/// not run, or was stopped: the code the command ends with, and the line it ends on, which names it, each command that ran
/// before it and those not run after it. Its code is held once: its own where no place stopped the commands, else the
/// stop the place made (<see cref="PartWay"/>), read only through the answer it makes (<see cref="Outcome"/>).
/// </summary>
public sealed record SetUpStop
{
    /// <summary>The code the command ends with where no place stopped the commands; unread where one did.</summary>
    private readonly int _exitCode;

    /// <summary>A stop no place made: the commands ended with <paramref name="exitCode"/>.</summary>
    /// <param name="exitCode">The code the command ends with.</param>
    /// <param name="summary">The line it ends on.</param>
    public SetUpStop(int exitCode, string summary)
    {
        ArgumentNullException.ThrowIfNull(summary);

        _exitCode = exitCode;
        Summary = summary;
    }

    /// <summary>
    /// A stop what was raised made of the commands (<see cref="KnownCauses.PartWay(Exception, int)"/>), read through the answer
    /// it makes (<see cref="KnownCauses.PartWayOf.Outcome"/>): where a place the walk could not see past made it - one's slot
    /// asked where this machine's slot records lead past one - that stop, its code and its place, held whole; else its code
    /// alone, as a stop no place made holds it.
    /// </summary>
    /// <param name="partWay">The stop.</param>
    /// <param name="summary">The line it ends on.</param>
    public SetUpStop(KnownCauses.PartWayOf partWay, string summary)
    {
        ArgumentNullException.ThrowIfNull(partWay);
        ArgumentNullException.ThrowIfNull(summary);

        var outcome = partWay.Outcome(summary);

        _exitCode = outcome.ExitCode;
        PartWay = outcome.StoppedPartWay;
        Summary = summary;
    }

    /// <summary>The line it ends on.</summary>
    public string Summary { get; }

    /// <summary>
    /// Where a place the walk could not see past stopped the commands, that stop, carried on the command's answer
    /// (<see cref="Outcome"/>); <see langword="null"/> where they stopped otherwise.
    /// </summary>
    public KnownCauses.PartWayOf? PartWay { get; }

    /// <summary>The code the command ends with: its answer's (<see cref="Outcome"/>).</summary>
    public int ExitCode => Outcome().ExitCode;

    /// <summary>
    /// The command's answer: where a place stopped the commands, the one its stop makes, its code and its place carried
    /// (<see cref="KnownCauses.PartWayOf.Outcome"/>); else a failure with its own code - each with its line.
    /// </summary>
    public CommandOutcome Outcome() => PartWay is { } partWay ? partWay.Outcome(Summary) : CommandOutcome.Failed(_exitCode, Summary);
}

/// <summary>
/// Why a set-up's command ended before it could exit of itself - it could not start, was not let start, could not run or
/// was stopped - in the words said after the command's own: a leg's set-up's (<see cref="LegSetUps"/>) and the typed up's
/// and down's (<see cref="SetUpService"/>, each ended as a sentence) alike. The one spelling of each, so neither is said
/// apart from the other.
/// </summary>
public static class SetUpCauses
{
    /// <summary>
    /// What ended a command, read by what it holds and never by the type several things met were raised together as
    /// (<see cref="KnownCauses.KeptBeside"/>): the end it began as (<see cref="KnownCauses.FirstEnd"/>) says what became of
    /// the command - stopped, not started, not let start, or not run - and each thing met is said in its own words, a place
    /// the walk could not see past by where it leads, the first first (<see cref="KnownCauses.EachSaid"/>).
    /// </summary>
    /// <param name="raised">What ended it.</param>
    public static string Of(Exception raised)
    {
        ArgumentNullException.ThrowIfNull(raised);

        var why = KnownCauses.EachSaid(raised, Cause);

        return KnownCauses.FirstEnd(raised) switch
        {
            var end when KnownCauses.Stop(end) => why,
            ProgramStartException => $"could not start: {why}",
            ProcessSlotRefusedException => NotLetStart(why),
            _ => $"could not run: {why}",
        };
    }

    /// <summary>
    /// A set-up's command - a typed one's or a leg's - whose program ended of itself as <paramref name="ended"/> says - its
    /// exit, in every case - and which then raised <paramref name="raised"/>: each part said by what it was
    /// (<see cref="UntoldLines.Of"/>) - what giving back the process slot it held met, and a line said beside its output that
    /// could not be told, by what that line was - in the order raised; anything raised by none of them said as what it is.
    /// The one spelling of it, never a line's failure said as the slot's, nor of a command that held none.
    /// </summary>
    /// <param name="ended">How it ended: <c>exited 3</c>, and where its log is where a leg's failed.</param>
    /// <param name="raised">What it raised once it had ended.</param>
    public static string AfterItEnded(string ended, Exception raised)
    {
        ArgumentNullException.ThrowIfNull(ended);
        ArgumentNullException.ThrowIfNull(raised);

        var lines = UntoldLines.Of(raised);

        return lines.Count == 0
            ? $"{ended}, and then met: {KnownCauses.EachSaid(raised, Cause)}"
            : $"{ended}, and {ReportText.Clauses(lines.Select(line => line.Slot ? SlotMet(line.Why) : $"{line.Said} could not be told: {KnownCauses.EachSaid(line.Why, Cause)}"))}";
    }

    /// <summary>What giving back a command's process slot met, <paramref name="raised"/>, each part in its own words.</summary>
    private static string SlotMet(Exception raised) => $"giving its process slot back met: {KnownCauses.EachSaid(raised, Cause)}";

    /// <summary>
    /// Whether what was <paramref name="raised"/> is a cause a set-up's command ends of (<see cref="Of"/>): one that names a
    /// place the walk could not see past, whatever it was met beside - a defect among them, said beside the place and read
    /// as the defect it is (<see cref="KnownCauses.MeaningAmong"/>), so the command's answer still says what ran - or whose
    /// every part is a program that could not start, a slot not given, a refusal or a file's failure - a stop only where met
    /// beside one of them, for a stop of its own is read by who was stopped. A defect with no place beside it is none, alone
    /// or beside any of those: it is raised.
    /// </summary>
    /// <param name="raised">What ended it.</param>
    public static bool Reads(Exception raised)
    {
        ArgumentNullException.ThrowIfNull(raised);

        return !KnownCauses.Stopped(raised)
            && (KnownCauses.PlaceAmong(raised) is not null
                || KnownCauses.EachIs(raised, static each => each is ProgramStartException or ProcessSlotRefusedException || KnownCauses.Answerable(each)
                    || KnownCauses.Stop(each) || KnownCauses.FileFailure(each)));
    }

    /// <summary>One thing met, in the words said of it: how it was stopped, where a place leads, why a slot was not given, or its own.</summary>
    private static string Cause(Exception met) => met switch
    {
        UntoldPathException place => $"where {place.Leads}",
        ProcessSlotRefusedException refused => refused.Refusal,
        _ when KnownCauses.Stop(met) => Stopped(started: met is ProcessStoppedException),
        _ => KnownCauses.Words(met),
    };

    /// <summary>It was not let start in the time its machine's rule allows.</summary>
    /// <param name="refusal">The slot's refusal.</param>
    public static string NotLetStart(string refusal) => $"was not let start: {refusal}";

    /// <summary>
    /// Its run's stop ended it: once its program had started, before it exited - what it brought up may be up - else before
    /// its program started, while it waited for its process slot among the ways, so it brought nothing up.
    /// </summary>
    /// <param name="started">Whether its program had started (<see cref="ProcessStoppedException"/>).</param>
    public static string Stopped(bool started) => started ? "was stopped before it exited" : "was stopped before it started";
}

/// <summary>What <c>up &lt;name&gt;</c> or <c>down &lt;name&gt;</c> ran.</summary>
/// <param name="Direction">Up or down.</param>
/// <param name="Name">The set-up, as declared.</param>
/// <param name="Inputs">The value each of its inputs was given.</param>
/// <param name="Platform">The platform whose commands ran.</param>
/// <param name="Directory">The tree root it ran in, as the command shows a path.</param>
/// <param name="Ran">
/// Each command that ran, in turn: its words, its exit code - none where it was stopped before it exited - and how long it
/// took.
/// </param>
/// <param name="NotRun">
/// The words of each command not run: after one that exited other than 0, or from the one that could not start, was not let
/// start, could not run or was stopped before it started - or after one stopped once it had started.
/// </param>
public sealed record SetUpReport(
    SetUpDirection Direction,
    string Name,
    IReadOnlyDictionary<string, string> Inputs,
    string Platform,
    string Directory,
    IReadOnlyList<SetUpRan> Ran,
    IReadOnlyList<IReadOnlyList<string>> NotRun)
{
    /// <summary>
    /// Why the commands stopped before one of them could exit of itself, whatever ran before it; <see langword="null"/>
    /// where each that ran exited.
    /// </summary>
    public SetUpStop? Stop { get; init; }

    /// <summary>
    /// What bringing the set-up <c>down</c> met that kept no command of it from running (<see cref="BringingDown.Met"/>) - a
    /// line that could not be told, its output failing, its own or one a command of its printed, or a process slot a command
    /// held that could not be given back - where it met something, every one met raised together, each place first: every
    /// command it came to ran all the same, and the answer says each after what ran (<see cref="SetUpReports.Render"/>). And
    /// for an <c>up</c>, which ends where it meets one: what a command that exited other than 0 then met giving back its
    /// process slot, or telling a line it printed or its warning where a place is among it - a place, a failure of a file,
    /// one or several, a defect - said after that failure, which ended the commands; or a line a command of it printed that
    /// could not be told before a stop ended it, said after the stop.
    /// <see langword="null"/> where nothing was met so.
    /// </summary>
    public Exception? Unsaid { get; init; }

    /// <summary>Whether every command ran, and each exited 0.</summary>
    public bool Succeeded => Stop is null && NotRun.Count == 0 && Ran.All(ran => ran.Succeeded);
}
