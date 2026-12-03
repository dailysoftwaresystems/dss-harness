using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.Hosts;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Runners;
using DssHarness.Core.Tools;

namespace DssHarness.Core.SetUps;

/// <summary>
/// A set-up's <c>up</c> or <c>down</c> line: what it starts, read once for <c>up &lt;name&gt;</c> and
/// <c>down &lt;name&gt;</c>, which run it at the root of the tree they were given, and for a leg that sets up, which
/// runs it in its own tree.
/// </summary>
public interface ISetUpService : DssHarness.Core.Application.IUseCase
{
    /// <summary>
    /// Runs the line <paramref name="direction"/> names for the set-up <paramref name="name"/> at the root of the tree
    /// <paramref name="directory"/> is in, on this machine, its inputs given <paramref name="inputs"/> over their
    /// defaults, its output streamed as it arrives.
    /// </summary>
    /// <param name="directory">A directory inside the tree.</param>
    /// <param name="direction">Up or down.</param>
    /// <param name="name">The set-up's name as typed; matched ignoring case.</param>
    /// <param name="inputs">What <c>--input name=value</c> gave, by input.</param>
    /// <param name="cancellationToken">Stops the line, and every process it started.</param>
    /// <exception cref="HarnessException">
    /// The name is not declared, or the values given cannot be had (<see cref="HarnessExit.UsageError"/>); the set-up
    /// names no line for this machine's platform, or a program the configuration does not allow; or, for down, a leg of
    /// a run still uses it, or its line runs this tool beside a program that builds or runs tests
    /// (<see cref="HarnessExit.Refused"/>); or, for up, its line's program builds or runs tests, and was given none of this
    /// machine's process slots in the time its rule allows (<see cref="LegExit.NotAdmitted"/>): nothing was run. A down
    /// line's program never waits for a slot, nor is refused one: it takes one free at once, or runs without one, saying so.
    /// </exception>
    /// <exception cref="ProgramStartException">The line's program could not be started.</exception>
    Task<SetUpReport> RunAsync(
        string directory,
        SetUpDirection direction,
        string name,
        IReadOnlyDictionary<string, string> inputs,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// What the line <paramref name="direction"/> names for the declared set-up <paramref name="name"/> starts on a
    /// <paramref name="platformKey"/> machine at <paramref name="treeRoot"/>, its arguments filled in with
    /// <paramref name="values"/>.
    /// </summary>
    /// <param name="config">The configuration that declares the set-up.</param>
    /// <param name="name">The set-up's name as declared.</param>
    /// <param name="values">Every input's value, as <see cref="SetUpValues.Resolve"/> gives them.</param>
    /// <param name="direction">Up or down.</param>
    /// <param name="platformKey">The platform of the machine the line runs on.</param>
    /// <param name="treeRoot">The root of the tree the line runs in, and the repository its program must be inside.</param>
    /// <exception cref="HarnessException">
    /// The configuration declares no such set-up, or it names no line for the platform, or a program the configuration
    /// does not allow (<see cref="HarnessExit.Refused"/>).
    /// </exception>
    SetUpCommandLine Resolve(
        HarnessConfig config,
        string name,
        IReadOnlyDictionary<string, string> values,
        SetUpDirection direction,
        string platformKey,
        string treeRoot);
}

/// <inheritdoc cref="ISetUpService" />
/// <param name="contextLoader">Reads the tree and its configuration.</param>
/// <param name="processRunner">Starts the line's program.</param>
/// <param name="platform">Says which platform's line runs.</param>
/// <param name="toolPolicy">Says whether the line's program may run.</param>
/// <param name="programFloors">Finds the line's program as a leg on this machine finds what it starts.</param>
/// <param name="holds">Says which legs still use a set-up a typed down would bring down.</param>
/// <param name="output">Where the command says what it runs, and the line's output goes.</param>
/// <param name="slots">Takes one of this machine's process slots for a line whose program is heavy, for exactly its run.</param>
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
    /// <summary>The command that runs a set-up's <c>up</c> line, named as its key is.</summary>
    public const string UpCommand = SetUpConfig.UpKey;

    /// <summary>The command that runs a set-up's <c>down</c> line, named as its key is.</summary>
    public const string DownCommand = SetUpConfig.DownKey;

    private readonly IHarnessContextLoader _contextLoader = contextLoader;
    private readonly IProcessRunner _processRunner = processRunner;
    private readonly IHostPlatform _platform = platform;
    private readonly ActionToolPolicy _toolPolicy = toolPolicy;
    private readonly ProgramFloors _programFloors = programFloors;
    private readonly SetUpHolds _holds = holds;
    private readonly IHarnessOutput _output = output;
    private readonly CommandSlots _slots = slots;

    /// <summary>A line's environment where nothing is added to what it inherits.</summary>
    private static readonly IReadOnlyDictionary<string, string?> Inherited = new Dictionary<string, string?>(StringComparer.Ordinal);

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

        var line = Resolve(config, declared, values, direction, _platform.PlatformKey, root);

        // One rule for every program this tool starts: a line whose program builds or runs tests holds one of this machine's
        // process slots for its run, as a leg's does, and one that runs this tool beside such a program is refused - the one
        // is never run in a slot, the other only in one.
        var runs = _slots.Read([line.FileName, .. line.Arguments], root, _platform.PlatformKey);

        if (runs.Mixed is { } mixed)
        {
            throw new HarnessException(
                HarnessExit.Refused,
                $"set-up '{declared}' {CommandName(direction)} line '{line.Line}' {mixed}: run each as a line of its own. Nothing was run.");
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

        _output.Info(CommandName(direction), $"'{declared}'{SetUpValues.Said(values)} in '{_output.Shown(root)}': {line.Line}");

        // Looked for as a leg on this machine looks for what it starts - on the PATH, then where toolSearchDirectories
        // names, each declared tool held to its minimum version - so a program a leg's line found, this line finds too,
        // and so does every program it starts by a declared tool's name.
        var floors = ToolFloor.Of(config.Tools);
        var search = await _programFloors
            .ResolveAsync([line.FileName, .. floors.Select(floor => floor.Name)], ToolSearchDirectories.For(config.ToolSearchDirectories, _platform.PlatformKey), floors, cancellationToken)
            .ConfigureAwait(false);

        // Asked once the line is known to start here, and before it does; given back as it ends, however that is. An up line
        // waits for one; a down line, which ends what an up line brought up, takes one free at once or runs without, saying
        // why - never waiting, never refused (HeavyCommands.FreeSlotAsync).
        using var slot = runs.Slotted is null ? null
            : direction == SetUpDirection.Up ? await SlotAsync(waits: true, cancellationToken).ConfigureAwait(false)
            : await HeavyCommands
                .FreeSlotAsync(
                    token => SlotAsync(waits: false, token),
                    why => _output.Info(CommandName(direction), $"'{line.Line}' runs without one of this machine's process slots: {why}"),
                    cancellationToken)
                .ConfigureAwait(false);

        Task<Admission?> SlotAsync(bool waits, CancellationToken token)
            => _slots.TakeAsync(
                RunId.New().Value,
                CommandName(direction),
                $"set-up {declared} {CommandName(direction)}",
                root,
                root,
                waits,
                message => _output.Info(CommandName(direction), message),
                token);

        if (slot?.Refusal is { } refusal)
        {
            throw new HarnessException(
                LegExit.NotAdmitted,
                $"set-up '{declared}' {CommandName(direction)} line '{line.Line}' was not let start: {refusal.TrimEnd('.')}. Nothing was run.");
        }

        // Read against the tree the line runs in, never this process's own directory: '-C' runs a line somewhere this
        // process is not.
        var result = await _processRunner
            .RunAsync(
                new ProcessRequest
                {
                    FileName = line.FileName,
                    Arguments = line.Arguments,
                    WorkingDirectory = root,

                    // Told the slot it runs under, so a command of this tool it starts runs under it and waits for no other.
                    Environment = slot?.Fact.Record is { } record ? LegAdmission.UnderSlot(Inherited, record) : Inherited,
                    ProgramDirectories = search.Directories,
                    OnOutputLine = _output.Raw,
                    OnErrorLine = _output.RawError,
                    OutputKept = StreamKept.Tail,
                    ErrorKept = StreamKept.Tail,
                },
                cancellationToken)
            .SayingUnreached($"'{declared}'", line => _output.Warn(CommandName(direction), line))
            .ConfigureAwait(false);

        return new SetUpReport(direction, declared, values, _platform.PlatformKey, _output.Shown(root), new SetUpRan(line.Line, result.ExitCode, result.Duration));
    }

    /// <inheritdoc />
    public SetUpCommandLine Resolve(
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

        var lines = setUp.Line(direction);
        var line = lines.For(platformKey)
            ?? throw new HarnessException(
                HarnessExit.Refused,
                $"{owner} has no command line for {platformKey}: it names {string.Join(", ", lines.Values.Keys)}. Nothing was run.");

        // The file was refused for these already; a configuration built in memory is held to the same line.
        if (CommandLineText.Split(line, out var written) is { } problem)
        {
            throw new HarnessException(HarnessExit.Refused, $"{owner} '{line}' {problem} Nothing was run.");
        }

        // Each argument filled in apart, so a value holding a space is still the one argument it was written as.
        var filled = written.Select(argument => LegPathNames.Fill(argument, values, $"{owner} '{line}'")).ToList();

        if (_toolPolicy.Classify(filled[0], config.Tools, treeRoot) == ProgramAllowance.Undeclared)
        {
            throw new HarnessException(
                HarnessExit.Refused,
                $"{owner} '{filled[0]}' {ActionToolPolicy.Undeclared(config.Tools)}. Nothing was run.");
        }

        return new SetUpCommandLine(line, ProcessRunner.Anchored(filled[0], treeRoot), [.. filled.Skip(1)]);
    }
}

/// <summary>What a set-up's line starts.</summary>
/// <param name="Line">The line, as the configuration wrote it for this platform, before its inputs are filled in.</param>
/// <param name="FileName">Its program: a name looked for on PATH, or a full path read against the tree it runs in.</param>
/// <param name="Arguments">Its arguments, one each, its inputs filled in.</param>
public sealed record SetUpCommandLine(string Line, string FileName, IReadOnlyList<string> Arguments);

/// <summary>A set-up's line that ran: what it was, how it exited and how long it took.</summary>
/// <param name="Line">The line, as the configuration wrote it for this platform.</param>
/// <param name="ExitCode">The code its program exited with.</param>
/// <param name="Duration">How long it ran.</param>
public sealed record SetUpRan(string Line, int ExitCode, TimeSpan Duration)
{
    /// <summary>Whether the program exited zero.</summary>
    public bool Succeeded => ExitCode == 0;
}

/// <summary>What <c>up &lt;name&gt;</c> or <c>down &lt;name&gt;</c> ran.</summary>
/// <param name="Direction">Up or down.</param>
/// <param name="Name">The set-up, as declared.</param>
/// <param name="Inputs">The value each of its inputs was given.</param>
/// <param name="Platform">The platform whose line ran.</param>
/// <param name="Directory">The tree root it ran in, as the command shows a path.</param>
/// <param name="Ran">The line, its exit code and how long it took.</param>
public sealed record SetUpReport(
    SetUpDirection Direction,
    string Name,
    IReadOnlyDictionary<string, string> Inputs,
    string Platform,
    string Directory,
    SetUpRan Ran);
