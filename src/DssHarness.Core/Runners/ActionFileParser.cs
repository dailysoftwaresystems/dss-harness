using System.Diagnostics;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Yaml;
using YamlDotNet.RepresentationModel;

namespace DssHarness.Core.Runners;

/// <summary>Reads a runner's action file.</summary>
public interface IActionFileParser
{
    /// <summary>
    /// Parses <paramref name="text"/> as the action file at <paramref name="path"/>.
    /// </summary>
    /// <param name="path">Where the text came from, quoted in every refusal about it.</param>
    /// <param name="text">The file's contents.</param>
    /// <exception cref="HarnessException">
    /// The file is not usable. Every problem found is reported together.
    /// </exception>
    ActionFile Parse(string path, string text);

    /// <summary>
    /// Reads the action file <paramref name="action"/> names from where <paramref name="actions"/> says: a tree's actions
    /// directory, or a commit's written out, each link of the commit on its way followed as the tree's reader follows one on
    /// the disk (<see cref="CommittedHarness.ActionAt"/>), every refusal of it naming the commit's file, as the file's
    /// <see cref="ActionFile.Path"/> does.
    /// </summary>
    /// <param name="actions">Where the actions are read from.</param>
    /// <param name="action">
    /// The path a runner's <c>action</c> key gives, as <c>&lt;name&gt;/&lt;name&gt;.yml</c>.
    /// </param>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <exception cref="HarnessException">
    /// The path leaves the actions directory, the file is absent or cannot be read, it is not usable, or a name of the
    /// commit it reaches or its directory holds is refused.
    /// </exception>
    /// <exception cref="UntoldPathException">The way to the file passes a place this process cannot see past.</exception>
    Task<ActionFile> LoadAsync(
        ActionsAt actions,
        string action,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Reads the action file <paramref name="action"/> names, as <see cref="LoadAsync"/> reads it: what an agent's leg tools
    /// read a runner's inputs by, as the offer of its tools is made - each line judged on its words as a run of the runner
    /// on this machine fills them, where <paramref name="asRun"/> gives what fills them.
    /// </summary>
    /// <param name="actions">Where the actions are read from.</param>
    /// <param name="action">
    /// The path a runner's <c>action</c> key gives, as <c>&lt;name&gt;/&lt;name&gt;.yml</c>.
    /// </param>
    /// <param name="asRun">
    /// The runner's env and the values this machine's <c>.env</c> gives as it stands now, which fill each line a run here
    /// runs; none to read the file alone.
    /// </param>
    /// <exception cref="HarnessException">
    /// The path leaves the actions directory, the file is absent or cannot be read, it is not usable, or a name of the
    /// commit it reaches or its directory holds is refused.
    /// </exception>
    /// <exception cref="UntoldPathException">The way to the file passes a place this process cannot see past.</exception>
    ActionFile Load(ActionsAt actions, string action, ActionLineValues? asRun = null);
}

/// <summary>
/// What fills an action file's lines beyond the file and its inputs, as a run of its runner on this machine fills them: the
/// env the runner gives every step beneath the step's own, and the values the runner's <c>.env</c> gives the names a line
/// holds, as it stands when they are read. Each line is judged on its words so filled (<see cref="ActionFileParser"/>).
/// </summary>
/// <param name="Env">The runner's own env, which every step's programs are handed, on every machine.</param>
/// <param name="Given">
/// The values the <c>.env</c> of the machine that runs them gives, by name: they fill the lines of the steps that machine's
/// system runs (<see cref="ActionStep.RunsOn"/>) - the reader's own system where it reads the file
/// (<see cref="IActionFileParser.Load"/>), the system a caller names where it asks again
/// (<see cref="ActionFileParser.RefuseHandedKinds"/>) - and a step of another system is another machine's, which fills it
/// from its own.
/// </param>
public sealed record ActionLineValues(IReadOnlyDictionary<string, string> Env, IReadOnlyDictionary<string, string> Given);

/// <inheritdoc cref="IActionFileParser"/>
/// <remarks>
/// <para>
/// Parsed through the one YAML reader, <see cref="YamlReading"/>, which owns the reasons it reads
/// YamlDotNet's representation model rather than a serialiser: the position of the key that was
/// wrong, and the fact that a key was not recognised at all.
/// </para>
/// <para>
/// Every problem in a file is collected and reported together. Fixing one error only to be shown
/// the next is a poor way to correct a file, and an action file usually goes wrong in the same way
/// several times over.
/// </para>
/// </remarks>
public sealed class ActionFileParser(
    IFileSystem fileSystem,
    IHarnessOutput output,
    IHostPlatform platform) : IActionFileParser
{
    /// <summary>Top-level keys an action file may hold.</summary>
    private static readonly IReadOnlyList<string> FileKeys = KeyDescription.Names(ActionFileKeys.File);

    /// <summary>Keys one declared input may hold.</summary>
    private static readonly IReadOnlyList<string> InputKeys = KeyDescription.Names(ActionFileKeys.Input);

    /// <summary>Keys one step may hold.</summary>
    private static readonly IReadOnlyList<string> StepKeys = KeyDescription.Names(ActionFileKeys.Step);

    /// <summary>Keys only a step's run block reads.</summary>
    private static readonly IReadOnlyList<string> RunBlockKeys = KeyDescription.Names(ActionFileKeys.RunBlock);

    private readonly IFileSystem _fileSystem = fileSystem;
    private readonly IHarnessOutput _output = output;
    private readonly IHostPlatform _platform = platform;

    public Task<ActionFile> LoadAsync(
        ActionsAt actions,
        string action,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(actions);
        ArgumentException.ThrowIfNullOrWhiteSpace(action);

        cancellationToken.ThrowIfCancellationRequested();

        return Task.FromResult(Load(actions, action));
    }

    public ActionFile Load(ActionsAt actions, string action, ActionLineValues? asRun = null)
    {
        ArgumentNullException.ThrowIfNull(actions);
        ArgumentException.ThrowIfNullOrWhiteSpace(action);

        // The action arrives spelled: its spelling is checked once, by the configuration's validator, the one door every
        // configuration read passes - the tree's file and a commit's written out - and never again here. What is checked
        // here, after every link is followed, is where it leads: inside the actions directory, the file there, no
        // directory above it an action - so no file from anywhere else is read, and run (ActionPath.Read).
        var (path, said) = ActionPath.Read(actions, action, _fileSystem, _platform.PathComparison);

        _output.Detail("run", $"reading action file '{path}'");

        string text;

        try
        {
            text = _fileSystem.ReadAllText(path);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            // A file this user may not read, one another process holds, a failing disk: the runner's action cannot be
            // read, which refuses that runner alone, as any other fault of its file does - the run that names it, and the
            // offer of an agent's leg tools, which leaves that runner out - in the code of a file failure the harness met,
            // never the configuration's nor a defect of this tool's. A place the walk to it could not see past is no fault
            // of the file, and is raised naming that place.
            throw KnownCauses.UnplacedInOtherWords(ex, why => $"A runner's action '{said}' could not be read: {why}");
        }

        // The directory as the runner spelled it, so a grouped action keeps every segment above
        // its own. Derived from the configured value rather than from the resolved path, which has
        // followed links and no longer says where in the actions tree the author put it.
        return Read(said, text, asRun) with
        {
            Directory = ActionPath.DirectoryOf(action),
        };
    }

    public ActionFile Parse(string path, string text)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(text);

        return Read(path, text, asRun: null);
    }

    /// <summary>
    /// Reads <paramref name="text"/> as the action file at <paramref name="path"/>, every problem found reported together:
    /// each line judged where its kinded values stand (<see cref="RefuseMisplacedKinds"/>) on its words as written, or as a
    /// run here fills them where <paramref name="asRun"/> gives what fills them - the steps this machine's system runs
    /// filled from its <c>.env</c>.
    /// </summary>
    private ActionFile Read(string path, string text, ActionLineValues? asRun)
    {
        var problems = new List<string>();
        var root = YamlReading.Root(
            text,
            "an action file holds one, so that nothing has to decide which of them a runner ran",
            problems);

        if (root is null)
        {
            throw Refuse(path, problems);
        }

        string? name = null;
        string? description = null;
        var inputs = new List<ActionInput>();
        var steps = new List<ActionStep>();
        var sawSteps = false;

        foreach (var (keyNode, valueNode) in root.Children)
        {
            var key = YamlReading.KnownKey(keyNode, FileKeys, "top-level key", problems);

            if (key is null)
            {
                continue;
            }

            switch (key)
            {
                case "name":
                    name = YamlReading.RequireScalar(valueNode, "name", problems);
                    break;

                case "description":
                    description = YamlReading.RequireScalar(valueNode, "description", problems);
                    break;

                case "inputs":
                    inputs.AddRange(ReadInputs(valueNode, "inputs", problems));
                    break;

                case "steps":
                    sawSteps = true;
                    steps.AddRange(ReadSteps(valueNode, problems));
                    break;

                default:
                    throw Unread(key);
            }
        }

        foreach (var step in steps)
        {
            foreach (var input in step.Inputs.Where(input => inputs.Any(declared => string.Equals(declared.Name, input.Name, StringComparison.Ordinal))))
            {
                problems.Add($"step '{step.Name}' declares input '{input.Name}', which the action declares too: "
                    + $"{CommandLineInputs.Option} {input.Name}=... would give both one value, and a run line naming "
                    + "it could only mean one of them. Name it once: under the action's inputs for every step, or "
                    + "under the step's for that step alone.");
            }
        }

        if (!sawSteps)
        {
            problems.Add("the file declares no 'steps'; an action file that runs nothing is a file "
                + "whose runner reports success having done no work.");
        }

        // A run here fills the steps this machine's system runs, and no other, from its .env: the reader's own system.
        RefuseMisplacedKinds(inputs, steps, problems, asRun is null ? null : (asRun, _platform.PlatformKey));

        if (problems.Count > 0)
        {
            throw Refuse(path, problems);
        }

        foreach (var step in steps.Where(step => step.PlainLine))
        {
            _output.Warn("run", PlainLineWarning(path, step));
        }

        return new ActionFile(path, name, description, inputs, steps);
    }

    /// <summary>
    /// What every read of an action file says of a step whose <c>run</c> is one plain line: deprecated, and going.
    /// </summary>
    /// <param name="path">The action file.</param>
    /// <param name="step">The step.</param>
    internal static string PlainLineWarning(string path, ActionStep step)
        => $"'{path}': step '{step.Name}' writes its 'run' as one plain line, read as {CommandList.Sequence([.. step.Commands.Select(command => command.Arguments)])} "
            + "with no shell between; plain lines are deprecated and go in a coming release - write it as that list, the official form.";

    /// <summary>
    /// Holds each input of a kind but <c>choice</c> to where its value may stand, by no grammar: a word of its own, whole,
    /// after the name of a plain program - one the table of programs that run an argument as code or as a command does not
    /// hold (<see cref="ProgramTable"/>). Never the program a line runs, never inside a longer word, never a word of a
    /// program that table holds or of one an input's value names, never a word of a step whose env - or the runner's, beneath
    /// it, where <paramref name="asRun"/> gives it - assigns a variable that chooses what runs and hands code
    /// (<see cref="ProgramVariables"/>: <c>GIT_SSH_COMMAND</c>, <c>NODE_OPTIONS=--import=data:...</c>), which every program
    /// the step runs is handed, never a step's <c>workingDirectory</c>; and, where a <c>harness/read-inputs</c> step hands
    /// the action's inputs to every step's environment, never while a line runs a program that may read them there as code
    /// or as a command. A choice stands anywhere a person's own word may, for its values are the person's.
    /// </summary>
    /// <remarks>
    /// Refused when the file is read, whoever will give the value: a kind says what any giver's value is, and a place that
    /// would read it otherwise is the file's to fix, named with its line. Each line is judged on its words as they will
    /// run (<see cref="Filled"/>): every part the person gives filled first - a choice's values and a boolean's words, its
    /// word present or absent, each read where it stands, and the values of the runner's <c>.env</c> where
    /// <paramref name="asRun"/> holds them, in the steps its system runs - then the table judges the program they make, its options and where each
    /// kinded value stands. The one judgment, asked as the file is read - on its words as written, or, where the reader
    /// knows them (<see cref="IActionFileParser.Load"/>, <see cref="RefuseHandedKinds"/> before any leg of a run is placed),
    /// with the runner's env and the <c>.env</c> as it stands then - and again as each leg's run starts
    /// (<see cref="RefuseHandedKinds"/>), where the <c>.env</c> may have moved since. Each word is looked at once, and each
    /// line's program once.
    /// </remarks>
    /// <param name="inputs">The action's own inputs, which every step reads and the environment holds.</param>
    /// <param name="steps">The steps, each with its own inputs, which its lines alone read.</param>
    /// <param name="problems">Where problems are collected.</param>
    /// <param name="asRun">
    /// What a run fills the lines with, <c>Values</c>: the env the runner gives every step beneath the step's own, and the
    /// values the <c>.env</c> of the machine that runs them gives the names its lines hold, filling the steps that machine's
    /// system, <c>System</c>, runs alone (<see cref="ActionStep.RunsOn"/>) - a step of another system judged on its words as
    /// written, for the machine that runs it fills it from its own. None where the file is read alone, whose lines such a
    /// name leaves as written until the run fills it.
    /// </param>
    private static void RefuseMisplacedKinds(
        IReadOnlyList<ActionInput> inputs,
        IReadOnlyList<ActionStep> steps,
        List<string> problems,
        (ActionLineValues Values, string System)? asRun = null)
    {
        var around = asRun?.Values.Env;

        var actions = new Dictionary<string, ActionInput>(StringComparer.Ordinal);

        foreach (var input in Work.Each(inputs))
        {
            actions.TryAdd(input.Name, input);
        }

        (ActionCommand Command, string Program)? reading = null;

        foreach (var step in steps)
        {
            var own = new Dictionary<string, ActionInput>(StringComparer.Ordinal);

            foreach (var input in Work.Each(step.Inputs))
            {
                own.TryAdd(input.Name, input);
            }

            ActionInput? Find(string name) => own.TryGetValue(name, out var input) || actions.TryGetValue(name, out input) ? input : null;

            var assigning = Handed(step, around);

            // An input's name is its own, over a value the .env gives the same name, as the run fills it; and a step another
            // system runs is filled by that machine's .env, never this one's.
            var filling = asRun is { } run && step.RunsOn(run.System) ? run.Values.Given : null;
            var persons = filling is not null && actions.Keys.Concat(own.Keys).Any(filling.ContainsKey)
                ? filling.Where(pair => Find(pair.Key) is null).ToDictionary(StringComparer.Ordinal)
                : filling;

            foreach (var command in step.Commands)
            {
                var words = Filled(command.Arguments, persons);
                var unplain = Unplain(command.Arguments, words, Find) ?? (assigning is null ? null : $"{Program(command.Arguments[0], words[0])}, given {assigning}");

                if (reading is null && unplain is not null)
                {
                    reading = (command, unplain);
                }

                for (var index = 0; index < command.Arguments.Count; index++)
                {
                    var word = command.Arguments[index];
                    HashSet<string>? placed = null;
                    string? where = null;

                    foreach (var name in Work.Each(LegPathNames.NamesIn(word)))
                    {
                        if (Find(name) is not { Kind: not (null or InputKind.Choice) } input || !(placed ??= new(StringComparer.Ordinal)).Add(name))
                        {
                            continue;
                        }

                        // Where the word stands is the same for every name in it, so it is read once, at the first.
                        where ??= index == 0 ? "as the program it runs"
                            : unplain is not null ? $"among the words of {unplain}"
                            : LegPathNames.NameAlone(word) is null ? $"inside the word '{word}'"
                            : string.Empty;

                        if (where.Length > 0)
                        {
                            problems.Add($"line {command.LineNumber}: {command.Said} places {{{name}}} {where}; {StandsAlone(input)}");
                        }
                    }
                }
            }

            foreach (var name in Work.Each(LegPathNames.NamesIn(step.WorkingDirectory).Distinct(StringComparer.Ordinal)))
            {
                if (Find(name) is { Kind: not (null or InputKind.Choice) } input)
                {
                    problems.Add($"step '{step.Name}' places {{{name}}} in its workingDirectory '{step.WorkingDirectory}'; {StandsAlone(input)}");
                }
            }
        }

        // The environment a read-inputs step fills holds the action's inputs alone, and reaches every step's program.
        if (reading is not { } read || steps.FirstOrDefault(step => step.Uses == PredefinedAction.ReadInputs) is not { } handing)
        {
            return;
        }

        var handed = Work.Each(inputs).Where(input => input.Kind is not (null or InputKind.Choice)).Select(input => $"input '{input.Name}' as {ActionInputs.VariableOf(input.Name)}").ToList();

        if (handed.Count > 0)
        {
            problems.Add($"step '{handing.Name}' ({PredefinedActions.ReadInputs}) hands {string.Join(", ", handed)} to every step's "
                + $"environment, and line {read.Command.LineNumber}: {read.Command.Said} runs {read.Program}: it may read them there "
                + "as code or as a command, and a value of a kind but choice reaches a program only as a word of its own. Make each "
                + $"a choice, or leave '{PredefinedActions.ReadInputs}' out and give each value as a word to the lines that read it.");
        }
    }

    /// <summary>
    /// The variable of <paramref name="step"/>'s env - or of the runner's beneath it, <paramref name="around"/>, where the
    /// step's own does not set it - that chooses what runs and hands code (<see cref="ProgramVariables.Handing"/>), every
    /// program the step runs handed it, as a refusal says it: its name, what gives it, and what its program does with it;
    /// none where none does.
    /// </summary>
    private static string? Handed(ActionStep step, IReadOnlyDictionary<string, string>? around)
    {
        var given = around is null ? PhaseEnvironment.Layered(step.Env) : PhaseEnvironment.Layered(around, step.Env);

        return ProgramVariables.Handing(given) is ({ } name, { } row, { } why)
            ? $"{name} by {(step.Env.ContainsKey(name) ? "its step's env" : "its runner's env")}, which {row.Said}{why}"
            : null;
    }

    /// <summary>
    /// Refuses the steps of <paramref name="file"/> - the action a runner runs - by the one judgment the file is read with
    /// (<see cref="RefuseMisplacedKinds"/>), asked with what a run of it knows, <paramref name="asRun"/>: the env the runner
    /// gives every step, where it assigns a variable that chooses what runs and hands code (<see cref="ProgramVariables"/>),
    /// and the values the <c>.env</c> of the machine that runs it gives the names a line holds, filled in as the run fills
    /// them in the steps that machine's system runs, and no other - so a program word <c>{PY}</c> the <c>.env</c> makes
    /// python is python, and a value of a kind but <c>choice</c> among its words is refused as it is on a line that names
    /// python. Asked before a run places any leg, of the steps each system its legs here run, by this machine's
    /// <c>.env</c> as it stands then; and again as each leg's run starts, before it starts anything, by the <c>.env</c> of
    /// the machine that runs it as it stands then.
    /// </summary>
    /// <param name="file">The action file, as read.</param>
    /// <param name="asRun">The runner's own env, and the values the <c>.env</c> of the machine that runs it gives, by name; none given where it gives none, or where none is read.</param>
    /// <param name="system">The system of the machine whose <c>.env</c> gives those values (<see cref="ActionStep.RunsOn"/>): the steps it runs alone are filled from it.</param>
    /// <exception cref="HarnessException">A value of a kind but choice stands where the line, as it will run, reads it as code.</exception>
    internal static void RefuseHandedKinds(ActionFile file, ActionLineValues asRun, string system)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(asRun);
        ArgumentException.ThrowIfNullOrWhiteSpace(system);

        var problems = new List<string>();

        RefuseMisplacedKinds(file.Inputs, file.Steps, problems, (asRun, system));

        if (problems.Count > 0)
        {
            throw Refuse(file.Path, problems);
        }
    }

    /// <summary>
    /// The words of a line as it will run, as far as <paramref name="given"/> tells them: each name a value of the runner's
    /// <c>.env</c> fills - never an input's, which its kind places, nor a name the tool fills - filled in as the run fills it
    /// (<see cref="LegPathNames.FillGiven"/>), and every other word as written; the words as written where nothing is given,
    /// as the file read alone leaves them until the run fills them. Each word looked at once.
    /// </summary>
    /// <param name="words">The line's words, as the file writes them.</param>
    /// <param name="given">The values the runner's <c>.env</c> gives names an input of the step does not take; none where the file is read alone.</param>
    private static IReadOnlyList<string> Filled(IReadOnlyList<string> words, IReadOnlyDictionary<string, string>? given)
        => given is not { Count: > 0 } ? words : [.. words.Select(word => LegPathNames.FillGiven(word, given))];

    /// <summary>How a refusal names the program a line's program word makes, <paramref name="filled"/> as it will run: by its name, and by the word as written where the run fills that word in.</summary>
    private static string Program(string written, string filled)
        => written == filled ? ProgramTable.Called(written) : $"'{written}', which is {ProgramTable.Called(filled)}";

    /// <summary>
    /// Why the program the line <paramref name="filled"/> runs - its program word first - is no plain one, as a refusal says
    /// it: the program the table of programs that run an argument as code or as a command holds (<see cref="ProgramTable.RowOf"/>)
    /// and what it does with its words, but one that runs code or a command only by its options that the line leaves plain
    /// (<see cref="PlainLine"/>); the first value of the choice it names alone that is such a program; or the input it names
    /// otherwise, whose value leaves what it runs untold - a boolean's too, whose word may be none, so a later word runs.
    /// Null where it is plain: a program that table does not hold, or whose line leaves it plain, named by no input, or by
    /// a choice none of whose values is otherwise. Read as the line will run (<see cref="Filled"/>): a program word the
    /// runner's <c>.env</c> fills is the program its value names. A name only the tool fills in, a leg's own, is the person's word.
    /// </summary>
    /// <param name="written">The line's words, its program word first, as the file writes them.</param>
    /// <param name="filled">The same words as they will run, as far as is known (<see cref="Filled"/>).</param>
    /// <param name="find">The input a name in braces names, or none.</param>
    private static string? Unplain(IReadOnlyList<string> written, IReadOnlyList<string> filled, Func<string, ActionInput?> find)
    {
        var word = written[0];

        if (LegPathNames.NameAlone(word) is { } alone && find(alone) is { Kind: InputKind.Choice } choice)
        {
            foreach (var value in Work.Each(choice.Values))
            {
                if (ProgramTable.RowOf(value) is { } chosen && !PlainLine(chosen, new WordsFrom(filled, 0, value), find))
                {
                    return $"'{word}', which may be {ProgramTable.Called(value)}, which {chosen.Said}";
                }
            }

            return null;
        }

        foreach (var name in Work.Each(LegPathNames.NamesIn(word)))
        {
            if (find(name) is not null)
            {
                return $"'{word}', a program the value of input '{name}' names, so what it does with its words cannot be told";
            }
        }

        return ProgramTable.RowOf(filled[0]) is { } row && !PlainLine(row, filled, find) ? $"{Program(word, filled[0])}, which {row.Said}" : null;
    }

    /// <summary>
    /// Whether the line <paramref name="words"/> leaves the program <paramref name="row"/> holds plain: one that runs code or a
    /// command only where one of its options hands it one (<see cref="ProgramRole.OptionCode"/>), where none of the line's
    /// words does (<see cref="ProgramTable.HandsCode"/>) and no input's value may make one: none stands where the program
    /// reads a word as its own syntax, which chooses what it does (<see cref="ProgramTable.SyntaxAt"/>: tar's first word,
    /// git's subcommand, the action of its <c>submodule</c>, <c>bisect</c> or <c>hook</c>, any word of its <c>config</c>, the
    /// value of its <c>merge</c>, <c>pull</c> or <c>rebase</c> <c>-s</c>, its <c>cherry-pick</c> or <c>revert</c>
    /// <c>--strategy</c>, its <c>difftool</c> or <c>mergetool</c> <c>--tool</c>, or its <c>web--browse</c>
    /// <c>--browser</c>, <c>--tool</c> or <c>--config</c>, the value of an option that hands code with some values
    /// alone) but a choice or a boolean none of whose words runs code there (<see cref="SyntaxPlaces.RunsCodeAt"/>), no
    /// choice's or boolean's word - the person's - is an option or an assignment the program may read as one (a <c>-</c>
    /// before it, an <c>=</c> in it), no input of no kind, whose value may be any word, stands among its words, and no input
    /// whose value may fill its word with none or with several - a boolean one of whose words is empty, a list - stands at
    /// such a place or before the last of them, where the words after it would move into one (<c>git {b} {x}</c>, <c>b</c>
    /// false, makes <c>x</c> git's subcommand). A value of any other kind is none of these: no such value starts with
    /// <c>-</c> or holds an <c>=</c>. Each word looked at once, and each word a choice or a boolean may fill it with.
    /// </summary>
    /// <param name="row">The program's row.</param>
    /// <param name="words">The line's words as they will run, as far as is known (<see cref="Filled"/>), its program word first.</param>
    /// <param name="find">The input a name in braces names, or none.</param>
    private static bool PlainLine(ProgramRow row, IReadOnlyList<string> words, Func<string, ActionInput?> find)
    {
        if (row.Role != ProgramRole.OptionCode || ProgramTable.HandsCode(row, words) is not null)
        {
            return false;
        }

        var syntax = ProgramTable.SyntaxAt(row, words);

        for (var index = 1; index < words.Count; index++)
        {
            foreach (var name in Work.Each(LegPathNames.NamesIn(words[index])))
            {
                if (find(name) is not { } input)
                {
                    continue;
                }

                if (input.Kind is null || (index <= syntax.Last && Moves(input)) || (syntax.At(index) && PersonsWords(input).Count == 0))
                {
                    return false;
                }

                foreach (var value in Work.Each(PersonsWords(input)))
                {
                    var filled = words[index].Replace($"{{{name}}}", value, StringComparison.Ordinal);

                    if (filled.StartsWith('-') || filled.Contains('=', StringComparison.Ordinal) || syntax.RunsCodeAt(index, filled))
                    {
                        return false;
                    }
                }
            }
        }

        return true;
    }

    /// <summary>
    /// Whether a value of <paramref name="input"/> may fill the word that names it with no word or with several
    /// (<see cref="ActionInput.Words"/>), so the words after it move: a list's, of any number of items, and a boolean's one of
    /// whose words is empty.
    /// </summary>
    private static bool Moves(ActionInput input)
        => input.Kind == InputKind.List || (input.Kind == InputKind.Boolean && (input.WhenTrue.Length == 0 || input.WhenFalse.Length == 0));

    /// <summary>
    /// The words a person wrote that a value of <paramref name="input"/> fills a word with: a choice's values, or a list of
    /// them; a boolean's words for true and false; none for any other kind, whose values the giver chooses.
    /// </summary>
    private static IReadOnlyList<string> PersonsWords(ActionInput input)
        => input.Kind == InputKind.Boolean ? [input.WhenTrue, input.WhenFalse]
            : input.FormKind == InputKind.Choice ? input.Values
            : [];

    /// <summary>Where the value of <paramref name="input"/>, of a kind but <c>choice</c>, stands, as a refusal says it.</summary>
    /// <param name="input">The input.</param>
    private static string StandsAlone(ActionInput input)
    {
        var kind = InputKinds.Spell(input.Kind!.Value);

        return $"input '{input.Name}' is {(kind[0] is 'a' or 'e' or 'i' or 'o' or 'u' ? "an" : "a")} {kind}, whose value stands only as "
            + "a word of its own, whole, after the name of a program that runs none of its words as code or as a command.";
    }

    /// <param name="node">The <c>inputs</c> mapping.</param>
    /// <param name="owner">
    /// Whose inputs these are, as a problem names them: <c>inputs</c> for the action's own, or a step's,
    /// so that a problem in one step's inputs is never read as one in the action's.
    /// </param>
    /// <param name="problems">Where problems are collected.</param>
    private static IEnumerable<ActionInput> ReadInputs(YamlNode node, string owner, List<string> problems)
    {
        if (node is not YamlMappingNode mapping)
        {
            problems.Add(YamlReading.At(node, $"'{owner}' is not a mapping of name to declaration."));
            yield break;
        }

        foreach (var (keyNode, valueNode) in mapping.Children)
        {
            var inputName = YamlReading.KeyOf(keyNode, problems);

            if (inputName is null)
            {
                continue;
            }

            if (valueNode is not YamlMappingNode declaration)
            {
                problems.Add(YamlReading.At(valueNode, $"{Named(owner, inputName)} is not a mapping; it declares "
                    + $"'{string.Join("', '", InputKeys)}'."));
                continue;
            }

            string? fallback = null;
            string? inputDescription = null;
            var required = false;
            string? pattern = null;
            string? separator = null;
            int? minItems = null;
            int? maxItems = null;
            InputKind? kind = null;
            InputKind? itemKind = null;
            IReadOnlyList<string>? choices = null;
            string? minimum = null;
            string? maximum = null;
            string? whenTrue = null;
            string? whenFalse = null;
            PathAccess? access = null;
            bool? exists = null;

            // Each key the declaration gives, by its value, for a refusal of one its kind does not read to name its line.
            var said = new Dictionary<string, YamlNode>(StringComparer.Ordinal);

            // Whether every key that bounds the value was read as it should be: a declaration that refused one is
            // not held to the others, nor its default to it, which would refuse it twice over one mistake.
            var bounded = true;

            foreach (var (declarationKeyNode, declarationValueNode) in declaration.Children)
            {
                var key = YamlReading.KnownKey(declarationKeyNode, InputKeys, $"key of {Named(owner, inputName)}", problems);

                if (key is null)
                {
                    continue;
                }

                var setting = $"{owner}.{inputName}.{key}";

                said[key] = declarationValueNode;

                switch (key)
                {
                    case "kind":
                        kind = ReadKind(declarationValueNode, setting, InputKinds.All, problems);
                        bounded &= kind is not null;
                        break;

                    case "items":
                        itemKind = ReadKind(declarationValueNode, setting, InputKinds.ItemKinds, problems);
                        bounded &= itemKind is not null;
                        break;

                    case "values":
                        choices = ReadChoices(declarationValueNode, setting, problems);
                        bounded &= choices is not null;
                        break;

                    case "minimum":
                        minimum = ReadWhole(declarationValueNode, setting, problems);
                        bounded &= minimum is not null;
                        break;

                    case "maximum":
                        maximum = ReadWhole(declarationValueNode, setting, problems);
                        bounded &= maximum is not null;
                        break;

                    case "whenTrue":
                        whenTrue = YamlReading.RequireScalar(declarationValueNode, setting, problems);
                        bounded &= whenTrue is not null;
                        break;

                    case "whenFalse":
                        whenFalse = YamlReading.RequireScalar(declarationValueNode, setting, problems);
                        bounded &= whenFalse is not null;
                        break;

                    case "access":
                        if (YamlReading.RequireScalar(declarationValueNode, setting, problems) is { } spelled
                            && (access = InputKinds.Access(spelled)) is null)
                        {
                            problems.Add(YamlReading.At(declarationValueNode, $"'{setting}' is '{spelled}', which is no access: {ReportText.Listed(InputKinds.Accesses, "or")}."));
                        }

                        bounded &= access is not null;
                        break;

                    case "exists":
                        exists = YamlReading.RequireBoolean(declarationValueNode, setting, problems);
                        bounded &= exists is not null;
                        break;

                    case "default":
                        fallback = YamlReading.RequireScalar(declarationValueNode, setting, problems);
                        break;

                    case "required":
                        required = YamlReading.RequireBoolean(declarationValueNode, setting, problems)
                            ?? false;
                        break;

                    case "description":
                        inputDescription = YamlReading.RequireScalar(declarationValueNode, setting, problems);
                        break;

                    case "pattern":
                        pattern = ReadInputPattern(declarationValueNode, setting, problems);
                        bounded &= pattern is not null;
                        break;

                    case "separator":
                        separator = ReadSeparator(declarationValueNode, setting, problems);
                        bounded &= separator is not null;
                        break;

                    case "minItems":
                        minItems = ReadItemCount(declarationValueNode, setting, most: false, problems);
                        bounded &= minItems is not null;
                        break;

                    case "maxItems":
                        maxItems = ReadItemCount(declarationValueNode, setting, most: true, problems);
                        bounded &= maxItems is not null;
                        break;

                    default:
                        throw Unread(key);
                }
            }

            RefuseShadowedInput(keyNode, inputName, problems);
            RefuseUnwritableInput(keyNode, inputName, problems);

            var input = new ActionInput(inputName, fallback, required, inputDescription)
            {
                Pattern = pattern,
                Separator = separator,
                MinItems = minItems,
                MaxItems = maxItems,
                Kind = kind,
                ItemKind = itemKind,
                Values = choices ?? [],
                Minimum = minimum,
                Maximum = maximum,
                WhenTrue = whenTrue ?? InputKinds.True,
                WhenFalse = whenFalse ?? InputKinds.False,
                Access = access ?? PathAccess.Read,
                Exists = exists ?? false,
            };

            if (bounded && KindMakesSense(declaration, owner, input, said, problems))
            {
                RefuseSenselessBounds(declaration, owner, input, problems);
            }

            yield return input;
        }
    }

    /// <summary>
    /// Records a problem for each bound of <paramref name="input"/> that reads nothing, or that no value could meet, and
    /// for a default its own declaration refuses.
    /// </summary>
    /// <param name="node">The input's declaration, for the line number.</param>
    /// <param name="owner">Whose inputs these are, as a problem names them.</param>
    /// <param name="input">The input as declared, every key it bounds its value by read as it should be.</param>
    /// <param name="problems">Where problems are collected.</param>
    /// <remarks>
    /// A key that loads is a key that is read: <c>minItems</c> or <c>maxItems</c> with no <c>separator</c> would count
    /// items nothing parts, and a <c>separator</c> with neither would part a value nothing counts. A default is a value
    /// like any other, and one its own input refuses would be refused on every run that left the input to it - said
    /// here, once, rather than on each of them.
    /// </remarks>
    private static void RefuseSenselessBounds(YamlNode node, string owner, ActionInput input, List<string> problems)
    {
        var name = Named(owner, input.Name);
        var counted = input.MinItems is not null || input.MaxItems is not null;

        if (counted && input.Separator is null && input.Kind is null)
        {
            problems.Add(YamlReading.At(node, $"{name} declares {(input.MinItems is null ? "maxItems" : "minItems")} and no "
                + "separator, so nothing parts its value into the items it would count. Declare the text between them under separator."));
            return;
        }

        if (!counted && input.Separator is not null)
        {
            problems.Add(YamlReading.At(node, $"{name} declares a separator and neither minItems nor maxItems, so nothing "
                + "counts the items it parts. Bound them, or leave separator out."));
            return;
        }

        if (input.MinItems > input.MaxItems)
        {
            problems.Add(YamlReading.At(node, $"{name} takes at least {input.MinItems} items and at most {input.MaxItems}, "
                + "which no value can hold."));
            return;
        }

        if (input.Default is { } fallback && input.Refusal(fallback) is { } refusal)
        {
            problems.Add(YamlReading.At(node, $"the default of {name} {refusal}, so every run left to it would be refused."));
        }
    }

    /// <summary>
    /// Whether <paramref name="input"/>'s kind reads every key its declaration gives - each key one kind reads given only
    /// with that kind: <c>items</c> with a list, <c>values</c> with a choice, <c>minimum</c> and <c>maximum</c> with an
    /// integer, <c>whenTrue</c> and <c>whenFalse</c> with a boolean, <c>access</c> and <c>exists</c> with a path - a list's
    /// item counting as its kind - <c>minItems</c> and <c>maxItems</c> with a list or no kind, and <c>separator</c> with no
    /// kind alone: a list's items are parted by white space. And whether it declares what its kind needs - a list its kind
    /// of item, a choice its values - and bounds an integer can meet, a least past the most a long holds with its own most
    /// declared. Each that does not recorded as a problem.
    /// </summary>
    /// <param name="node">The input's declaration, for the line number.</param>
    /// <param name="owner">Whose inputs these are, as a problem names them.</param>
    /// <param name="input">The input as declared, every key it bounds its value by read as it should be.</param>
    /// <param name="said">Each key the declaration gives, by its value.</param>
    /// <param name="problems">Where problems are collected.</param>
    /// <remarks>
    /// A key that loads is a key that is read: <c>values</c> beside a name would list choices nothing chooses from, and a
    /// file that read so would be trusted to hold a value to them.
    /// </remarks>
    private static bool KindMakesSense(YamlNode node, string owner, ActionInput input, IReadOnlyDictionary<string, YamlNode> said, List<string> problems)
    {
        var name = Named(owner, input.Name);
        var before = problems.Count;
        var form = input.FormKind;
        var its = input.Kind is not { } kind ? "it declares no kind"
            : kind == InputKind.List && input.ItemKind is { } item ? $"it is a list of {InputKinds.Spell(item)}"
            : $"its kind is {InputKinds.Spell(kind)}";

        void Read(string key, bool readHere, string what)
        {
            if (!readHere && said.TryGetValue(key, out var at))
            {
                problems.Add(YamlReading.At(at, $"{name} declares '{key}', which {what}, and {its}, so nothing reads it."));
            }
        }

        Read("items", input.Kind == InputKind.List, "names a list's kind of item");
        Read("values", form == InputKind.Choice, "lists the values a choice takes");
        Read("minimum", form == InputKind.Integer, "bounds an integer");
        Read("maximum", form == InputKind.Integer, "bounds an integer");
        Read("whenTrue", input.Kind == InputKind.Boolean, "is the word a boolean fills");
        Read("whenFalse", input.Kind == InputKind.Boolean, "is the word a boolean fills");
        Read("access", form == InputKind.Path, "is what a path is to the agent that gives it");
        Read("exists", form == InputKind.Path, "asks that a path names what the tree holds");
        Read("separator", input.Kind is null, "parts the items of a value of no kind - a list's are parted by white space");
        Read("minItems", input.Kind is null or InputKind.List, "counts a list's items");
        Read("maxItems", input.Kind is null or InputKind.List, "counts a list's items");

        if (input.Kind == InputKind.List && input.ItemKind is null)
        {
            problems.Add(YamlReading.At(node, $"{name} is a list and declares no 'items': name the kind of each of its items, "
                + $"of {string.Join(", ", InputKinds.ItemKinds)}."));
        }

        if (form == InputKind.Choice && input.Values.Count == 0)
        {
            problems.Add(YamlReading.At(node, $"{name} is a choice and declares no 'values': list the values it takes."));
        }

        // A list's value is parted into its items by the one parting of them (ActionInput.ListItems): a choice of a list that
        // parting never gives as one item - empty, or holding white space - is one no giver can give, a person's --input
        // or an agent's call, whose schema would offer it all the same.
        if (input.Kind == InputKind.List && input.ItemKind == InputKind.Choice)
        {
            foreach (var value in input.Values)
            {
                if (ActionInput.ListItems(value) is not [var one] || one != value)
                {
                    problems.Add(YamlReading.At(said.GetValueOrDefault("values") ?? node, $"{name} is a list of choices, whose items are "
                        + $"parted by white space, so its value '{value}' is one no giver can give: name each value as one word."));
                }
            }
        }

        if (input.Minimum is { } least && input.Maximum is { } most && Schemas.JsonSchemaSubset.CompareNumbers(least, most) > 0)
        {
            problems.Add(YamlReading.At(node, $"{name} takes at least {least} and at most {most}, which no whole number is."));
        }

        // An agent's call holds an integer that declares no maximum to the most a long holds (AgentTools.WholeNumber): one
        // whose least is past it no agent could give, so the file says its own most - one rule for a person's --input and an
        // agent's call alike, never a schema no value answers.
        var unsaid = Agents.Runtime.AgentTools.MostWhereNoneIsSaid.ToString(System.Globalization.CultureInfo.InvariantCulture);

        if (input.Minimum is { } past && input.Maximum is null && Schemas.JsonSchemaSubset.CompareNumbers(past, unsaid) > 0)
        {
            problems.Add(YamlReading.At(node, $"{name} takes at least {past} and declares no 'maximum', so an agent's call would be held to the most a long holds, {unsaid}, which is less: declare its maximum."));
        }

        return problems.Count == before;
    }

    /// <summary>A declared input's <c>kind</c> or <c>items</c>: one of <paramref name="kinds"/>, as spelled.</summary>
    /// <param name="node">The value.</param>
    /// <param name="setting">What a problem calls the key.</param>
    /// <param name="kinds">The spellings the key takes.</param>
    /// <param name="problems">Where problems are collected.</param>
    private static InputKind? ReadKind(YamlNode node, string setting, IReadOnlyList<string> kinds, List<string> problems)
    {
        if (YamlReading.RequireScalar(node, setting, problems) is not { } spelled)
        {
            return null;
        }

        if (kinds.Contains(spelled, StringComparer.Ordinal))
        {
            return InputKinds.Kind(spelled);
        }

        problems.Add(YamlReading.At(node, $"'{setting}' is '{spelled}', which is none of {string.Join(", ", kinds)}."));
        return null;
    }

    /// <summary>A choice's <c>values</c>: a list of at least one text, none twice - a choice of none takes nothing, and one given twice says nothing more.</summary>
    /// <param name="node">The value.</param>
    /// <param name="setting">What a problem calls the key.</param>
    /// <param name="problems">Where problems are collected.</param>
    private static IReadOnlyList<string>? ReadChoices(YamlNode node, string setting, List<string> problems)
    {
        if (node is not YamlSequenceNode sequence || sequence.Children.Count == 0)
        {
            problems.Add(YamlReading.At(node, $"'{setting}' is a list of at least one value the choice takes."));
            return null;
        }

        var values = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var read = true;

        foreach (var item in sequence.Children)
        {
            if (YamlReading.RequireScalar(item, $"a value in {setting}", problems) is not { } value)
            {
                read = false;
                continue;
            }

            if (!seen.Add(value))
            {
                problems.Add(YamlReading.At(item, $"'{setting}' lists '{value}' twice."));
                read = false;
                continue;
            }

            values.Add(value);
        }

        return read ? values : null;
    }

    /// <summary>An integer's <c>minimum</c> or <c>maximum</c>: a whole number written as the integer's values are.</summary>
    /// <param name="node">The value.</param>
    /// <param name="setting">What a problem calls the key.</param>
    /// <param name="problems">Where problems are collected.</param>
    private static string? ReadWhole(YamlNode node, string setting, List<string> problems)
    {
        if (YamlReading.RequireScalar(node, setting, problems) is not { } text)
        {
            return null;
        }

        if (ActionInput.IntegerProblem(text) is { } problem)
        {
            problems.Add(YamlReading.At(node, $"'{setting}' is '{text}', which {problem}."));
            return null;
        }

        return text;
    }

    /// <summary>
    /// A declared input's <c>pattern</c>: a regular expression its whole value must match, refused where it is empty -
    /// held to the whole value, it would take only an empty one - or is no regular expression this tool can run.
    /// </summary>
    /// <param name="node">The <c>pattern</c> value.</param>
    /// <param name="setting">What a problem calls the key.</param>
    /// <param name="problems">Where problems are collected.</param>
    private static string? ReadInputPattern(YamlNode node, string setting, List<string> problems)
    {
        var pattern = YamlReading.RequireScalar(node, setting, problems);

        if (pattern is null)
        {
            return null;
        }

        if (pattern.Length == 0)
        {
            problems.Add(YamlReading.At(node, $"'{setting}' is empty; held to the whole value, it would take only an empty "
                + "one. Leave it out to take any value."));
            return null;
        }

        if (HarnessConfigValidator.PatternProblem(pattern, $"'{setting}'") is { } problem)
        {
            problems.Add(YamlReading.At(node, problem));
            return null;
        }

        // Compiled as it is matched as well: a pattern that ends in a comment running to the end of its line, under
        // the x option, takes in what holds it to the whole value, and is a pattern no value could be matched against.
        if (HarnessConfigValidator.PatternProblem(ActionInput.Whole(pattern), $"'{setting}'") is not null)
        {
            problems.Add(YamlReading.At(node, $"'{setting}' ends in a comment that runs to the end of its line, which "
                + "would take in what holds it to the whole value. End the comment with a line break."));
            return null;
        }

        return pattern;
    }

    /// <summary>A declared input's <c>separator</c>: any text but the empty one, which parts nothing.</summary>
    /// <param name="node">The <c>separator</c> value.</param>
    /// <param name="setting">What a problem calls the key.</param>
    /// <param name="problems">Where problems are collected.</param>
    private static string? ReadSeparator(YamlNode node, string setting, List<string> problems)
    {
        var separator = YamlReading.RequireScalar(node, setting, problems);

        if (separator is { Length: 0 })
        {
            problems.Add(YamlReading.At(node, $"'{setting}' is empty, which parts nothing."));
            return null;
        }

        return separator;
    }

    /// <summary>
    /// A declared input's <c>minItems</c> or <c>maxItems</c>: a whole number of at least 1. Zero is refused as a negative
    /// count is: as the fewest it bounds nothing, every value holding at least none, and as the most it takes only a value
    /// with no item at all.
    /// </summary>
    /// <param name="node">The value.</param>
    /// <param name="setting">What a problem calls the key.</param>
    /// <param name="most">Whether it is <c>maxItems</c>, for what a problem says of zero.</param>
    /// <param name="problems">Where problems are collected.</param>
    private static int? ReadItemCount(YamlNode node, string setting, bool most, List<string> problems)
    {
        var text = YamlReading.RequireScalar(node, setting, problems);

        if (text is null)
        {
            return null;
        }

        if (!int.TryParse(text, System.Globalization.NumberStyles.AllowLeadingSign, System.Globalization.CultureInfo.InvariantCulture, out var count))
        {
            problems.Add(YamlReading.At(node, $"'{setting}' is '{text}', which is not a whole number of items."));
            return null;
        }

        if (count < 1)
        {
            problems.Add(YamlReading.At(node, $"'{setting}' is {count}: "
                + (count < 0 ? "a count of items is never negative."
                    : most ? "it would take only a value with no item at all. Leave it out to take any number."
                    : "every value holds at least none, so it bounds nothing. Leave it out.")));
            return null;
        }

        return count;
    }

    /// <summary>How a problem names one declared input: the action's as it always has, a step's under its step.</summary>
    private static string Named(string owner, string inputName)
        => owner == "inputs" ? $"input '{inputName}'" : $"{owner}.{inputName}";

    private static IEnumerable<ActionStep> ReadSteps(YamlNode node, List<string> problems)
    {
        if (node is not YamlSequenceNode sequence)
        {
            problems.Add(YamlReading.At(node, "'steps' is not a sequence."));
            yield break;
        }

        if (sequence.Children.Count == 0)
        {
            problems.Add(YamlReading.At(node, "'steps' is empty; an action file that runs nothing is a file "
                + "whose runner reports success having done no work."));
            yield break;
        }

        // The steps read so far, which a step's 'needs' may name: steps run in the order declared, so
        // a step can only need one that has already run by the time it starts.
        var earlier = new List<ActionStep>();

        foreach (var child in sequence.Children)
        {
            var step = ReadStep(child, earlier, problems);

            if (step is null)
            {
                continue;
            }

            // Steps of one name are one step to everything that names it - a run, a runner's steps,
            // another step's needs - which a leg's operating system then narrows to the one it runs.
            // One manual and one not would have a run that names no step run the one and not the
            // other, and '--manual-step' could not say which it meant.
            if (earlier.FirstOrDefault(declared => string.Equals(declared.Name, step.Name, StringComparison.Ordinal) && declared.Manual != step.Manual) is { } other)
            {
                problems.Add(YamlReading.At(child, $"step '{step.Name}' is {(step.Manual ? "manual" : "not manual")}, and a step declared before it "
                    + $"by that name is {(other.Manual ? "manual" : "not")}: a run that names no step would run one of them and "
                    + "not the other. Give them names of their own, or make both manual or neither."));
            }

            earlier.Add(step);
            yield return step;
        }
    }

    private static ActionStep? ReadStep(YamlNode node, IReadOnlyList<ActionStep> earlier, List<string> problems)
    {
        if (node is not YamlMappingNode mapping)
        {
            problems.Add(YamlReading.At(node, "a step is not a mapping of keys."));
            return null;
        }

        string? name = null;
        string? uses = null;
        YamlNode? usesNode = null;
        string? reference = null;
        YamlNode? referenceNode = null;
        YamlNode? runNode = null;
        string? workingDirectory = null;
        var workingDirectoryRoot = Runners.WorkingDirectoryRoot.Tree;
        var runOn = (IReadOnlyList<string>)[];
        var watchContention = false;
        var requireInputsUnmoved = false;
        string? successPattern = null;
        int? stallSeconds = null;
        var continueOnError = false;
        var outputs = (IReadOnlyList<string>)[];
        var persist = false;
        var manual = false;
        var heavy = false;
        YamlNode? needsNode = null;
        YamlNode? inputsNode = null;
        var env = new EnvironmentVariables();

        foreach (var (keyNode, valueNode) in mapping.Children)
        {
            var key = YamlReading.KnownKey(keyNode, StepKeys, "step key", problems);

            if (key is null)
            {
                continue;
            }

            switch (key)
            {
                case "name":
                    name = YamlReading.RequireScalar(valueNode, "a step's name", problems);
                    break;

                case "uses":
                    usesNode = valueNode;
                    uses = YamlReading.RequireScalar(valueNode, "a step's uses", problems);
                    break;

                case "ref":
                    referenceNode = valueNode;
                    reference = YamlReading.RequireScalar(valueNode, "a step's ref", problems);
                    break;

                case "run":
                    runNode = valueNode;
                    break;

                case "workingDirectory":
                    workingDirectory = ReadWorkingDirectory(valueNode, problems);
                    break;

                case "watchContention":
                    watchContention = ReadFlag(valueNode, "watchContention", problems);
                    break;

                case "requireInputsUnmoved":
                    requireInputsUnmoved = ReadFlag(valueNode, "requireInputsUnmoved", problems);
                    break;

                case "outputs":
                    outputs = ReadOutputs(valueNode, problems);
                    break;

                case "persist":
                    persist = ReadFlag(valueNode, "persist", problems);
                    break;

                case "manual":
                    manual = ReadFlag(valueNode, "manual", problems);
                    break;

                case "heavy":
                    heavy = ReadFlag(valueNode, "heavy", problems);
                    break;

                // Read once the step's name is known, which a problem in either names.
                case "needs":
                    needsNode = valueNode;
                    break;

                case "inputs":
                    inputsNode = valueNode;
                    break;

                case "workingDirectoryRoot":
                    workingDirectoryRoot = ReadWorkingDirectoryRoot(valueNode, problems);
                    break;

                case "runOn":
                    runOn = ReadRunOn(valueNode, problems);
                    break;

                case "env":
                    ReadEnv(valueNode, env, problems);
                    break;

                case "successPattern":
                    successPattern = ReadPattern(valueNode, problems);
                    break;

                case "stallSeconds":
                    stallSeconds = ReadStallSeconds(valueNode, problems);
                    break;

                case "continueOnError":
                    continueOnError = YamlReading.RequireBoolean(valueNode, "a step's continueOnError", problems) ?? false;
                    break;

                default:
                    throw Unread(key);
            }
        }

        if (string.IsNullOrWhiteSpace(name))
        {
            problems.Add(YamlReading.At(node, "a step has no 'name'; a step names its own log file, and two "
                + "unnamed steps would write one file, the second overwriting the first's evidence."));
            name = string.Empty;
        }
        else if (FileNames.SafeFor(name).Trim('.', ' ') is { Length: 0 })
        {
            // A step's name becomes a directory under the action's build directory as well as a log
            // file's name. Everything a path cannot carry is already replaced, but a name that is
            // only dots survives that and means 'the directory above' to every file system there is.
            problems.Add(YamlReading.At(node, $"a step named '{name}' has no name a directory can carry; a step "
                + "writes into a directory of its own, and this one would name the directory above "
                + "it."));
        }

        var action = ReadUses(usesNode, uses, runNode is not null, node, problems);
        var plainLine = false;
        var commands = runNode is null ? [] : ReadCommands(runNode, problems, out plainLine);

        var needs = needsNode is null ? [] : ReadNeeds(needsNode, name, manual, runOn, earlier, problems);
        IReadOnlyList<ActionInput> stepInputs = inputsNode is null ? [] : [.. ReadInputs(inputsNode, $"step '{name}' inputs", problems)];

        // A predefined action is performed by the harness to settle what the steps after it read: it
        // starts no program, so it has nothing of its own to read and no output to witness. A step
        // that must have it first names it under 'needs'.
        if (action != PredefinedAction.None && manual)
        {
            problems.Add(YamlReading.At(node, $"step '{name}' is '{PredefinedActions.Spell(action)}', which cannot be manual: the "
                + "harness performs it to settle what later steps read. A manual step that must have it first "
                + "names it under 'needs'."));
        }

        // Witnessed like any other step, and more to the point than most: a step that runs only when a
        // run names it is the one whose green line is read as having done that work, so it may not pass
        // on an exit code alone.
        if (action == PredefinedAction.None && manual && successPattern is null)
        {
            problems.Add(YamlReading.At(node, $"step '{name}' is manual and declares no 'successPattern'. A manual step is "
                + "witnessed like any other: it runs only when a run names it, and a line of its own output is "
                + "what says it did the work it was named for."));
        }

        if (action != PredefinedAction.Checkout && reference is not null)
        {
            problems.Add(YamlReading.At(referenceNode ?? node, $"'ref' applies only to '{PredefinedActions.Checkout}'."));
        }

        // A predefined action is performed by the harness, not started as a child process, so nothing
        // reads what only a run block reads: where it runs, its environment, its witness and bounds,
        // its outputs and inputs of its own, and whether its work is heavy. Accepted silently, these would be a rule nobody applied:
        // the file would read as though the action ran under them, and it never did.
        if (action != PredefinedAction.None)
        {
            foreach (var keyNode in mapping.Children.Keys.OfType<YamlScalarNode>().Where(key => key.Value is { } read && RunBlockKeys.Contains(read, StringComparer.Ordinal)))
            {
                problems.Add(YamlReading.At(keyNode, $"'{keyNode.Value}' applies only to a step's 'run' block; '{PredefinedActions.Spell(action)}' "
                    + "is performed by the harness rather than run as a program, so nothing reads it."));
            }
        }

        return new ActionStep
        {
            Name = name,
            Uses = action,
            Reference = reference,
            Commands = commands,
            PlainLine = plainLine,
            WorkingDirectory = workingDirectory,
            WorkingDirectoryRoot = workingDirectoryRoot,
            RunOn = runOn,
            WatchContention = watchContention,
            RequireInputsUnmoved = requireInputsUnmoved,
            Env = env,
            SuccessPattern = successPattern,
            StallSeconds = stallSeconds,
            ContinueOnError = continueOnError,
            Outputs = outputs,
            Persist = persist,
            Manual = manual,
            Heavy = heavy,
            Needs = needs,
            Inputs = stepInputs,
        };
    }

    /// <summary>
    /// The steps <paramref name="node"/> says <paramref name="name"/> needs, each one declared before it.
    /// </summary>
    /// <param name="node">The step's <c>needs</c>.</param>
    /// <param name="name">The step, as a problem names it.</param>
    /// <param name="manual">Whether the step is manual.</param>
    /// <param name="runOn">The operating systems the step runs on; empty, every one.</param>
    /// <param name="earlier">Every step declared before it.</param>
    /// <param name="problems">Where problems are collected.</param>
    private static IReadOnlyList<string> ReadNeeds(
        YamlNode node,
        string name,
        bool manual,
        IReadOnlyList<string> runOn,
        IReadOnlyList<ActionStep> earlier,
        List<string> problems)
    {
        if (node is not YamlSequenceNode sequence)
        {
            problems.Add(YamlReading.At(node, $"step '{name}' 'needs' is a list of the steps declared before it that run first."));
            return [];
        }

        if (sequence.Children.Count == 0)
        {
            problems.Add(YamlReading.At(node, $"step '{name}' 'needs' names no step. Leave the key out for a step that needs none."));
            return [];
        }

        var before = earlier.Select(step => step.Name).ToList();
        var needs = new List<string>();

        foreach (var item in sequence.Children)
        {
            if (YamlReading.RequireScalar(item, $"a step '{name}' needs", problems) is not { Length: > 0 } needed)
            {
                continue;
            }

            if (needs.Contains(needed, StringComparer.Ordinal))
            {
                problems.Add(YamlReading.At(item, $"step '{name}' names '{needed}' under 'needs' more than once."));
                continue;
            }

            needs.Add(needed);

            // Steps run in the order declared, so a step can need only one that has run by the time it
            // starts: itself, or one declared after it, would have to run before it had.
            if (earlier.FirstOrDefault(step => string.Equals(step.Name, needed, StringComparison.Ordinal)) is not { } step)
            {
                problems.Add(YamlReading.At(item, string.Equals(needed, name, StringComparison.Ordinal)
                    ? $"step '{name}' needs itself; a step can need only one declared before it."
                    : $"step '{name}' needs '{needed}', and no step declared before it has that name: steps run in "
                        + "the order declared, so a step can need only one declared before it. "
                        + (before.Count == 0 ? "No step is declared before it." : $"Declared before it: {string.Join(", ", before)}.")));
                continue;
            }

            // A run that names no step runs every step that is not manual. One of those needing a manual
            // step would have that run run it too - the very thing 'manual' says a plain run never does.
            if (!manual && step.Manual)
            {
                problems.Add(YamlReading.At(item, $"step '{name}' runs in every run of the action and needs '{needed}', which is "
                    + $"manual: a run that names no step would have to run '{needed}' too. Make '{name}' manual, or "
                    + $"'{needed}' not."));
            }

            // What a step needs runs first on every leg the step runs on. A leg's operating system
            // leaves out the steps that do not run on it, and what this step needs left out there
            // would have it run on that leg without it.
            var provided = earlier
                .Where(other => string.Equals(other.Name, needed, StringComparison.Ordinal))
                .SelectMany(other => other.RunOn.Count == 0 ? PlatformNames.OperatingSystems : other.RunOn)
                .ToHashSet(StringComparer.Ordinal);

            var unmet = (runOn.Count == 0 ? PlatformNames.OperatingSystems : runOn)
                .Where(system => !provided.Contains(system))
                .ToList();

            if (unmet.Count > 0)
            {
                problems.Add(YamlReading.At(item, $"step '{name}' needs '{needed}', which does not run on {ReportText.Listed(unmet, "or")}: "
                    + $"a leg there would run '{name}' without it. Name {ReportText.Listed(unmet, "and")} in '{needed}''s runOn, "
                    + $"or leave {(unmet.Count == 1 ? "it" : "them")} out of '{name}''s."));
            }
        }

        return needs;
    }

    /// <summary>
    /// Records a problem for a declared input whose name is one this tool already fills in.
    /// </summary>
    /// <param name="node">The input's own node, for the line number.</param>
    /// <param name="name">The declared name.</param>
    /// <param name="problems">Where problems are collected.</param>
    /// <remarks>
    /// Refused rather than resolved one way or the other, because the two halves would answer
    /// differently: a run line naming it gets this tool's value, while the environment a
    /// <c>harness/read-inputs</c> step fills gets the file's. An action declaring <c>config</c> would
    /// invoke its program with the leg's build configuration while telling it, in
    /// <c>INPUT_CONFIG</c>, the corpus the author meant — and both halves would report success.
    /// </remarks>
    private static void RefuseShadowedInput(YamlNode node, string name, List<string> problems)
    {
        if (!LegPathNames.IsOwned(name))
        {
            return;
        }

        problems.Add(YamlReading.At(
            node,
            $"an input named '{name}' is a name this tool already fills in, so a run line naming "
            + $"'{{{name}}}' would get this tool's value while {ActionInputs.VariableOf(name)} carried "
            + "the action's. Give the input another name."));
    }

    /// <summary>
    /// Records a problem for a declared input whose name a run line cannot write in braces.
    /// </summary>
    /// <param name="node">The input's own node, for the line number.</param>
    /// <param name="name">The declared name.</param>
    /// <param name="problems">Where problems are collected.</param>
    /// <remarks>
    /// Refused where it is declared, because nothing after could: a run line naming it would reach
    /// its program as the braces it was written as, filled in by nothing and refused by nothing, and
    /// the step would exit zero having used that text as the value, given one or not.
    /// </remarks>
    private static void RefuseUnwritableInput(YamlNode node, string name, List<string> problems)
    {
        if (LegPathNames.IsName(name))
        {
            return;
        }

        problems.Add(YamlReading.At(
            node,
            $"an input named '{name}' is not a name a run line can write in braces, so '{{{name}}}' would "
            + $"reach its program as written: a name {LegPathNames.NameRule}. Give the input another name."));
    }

    /// <summary>
    /// A step's <c>runOn</c>: the operating systems it runs on, each once. An empty list is refused,
    /// since a step naming none would never run: leaving the key out is how a step says every one.
    /// </summary>
    private static IReadOnlyList<string> ReadRunOn(YamlNode node, List<string> problems)
    {
        var available = $"'{string.Join("', '", PlatformNames.OperatingSystems)}'";

        if (node is not YamlSequenceNode sequence)
        {
            problems.Add(YamlReading.At(node, $"a step's 'runOn' is a list of the operating systems it runs on: {available}."));
            return [];
        }

        if (sequence.Children.Count == 0)
        {
            problems.Add(YamlReading.At(
                node,
                "a step's 'runOn' names no operating system, so the step would never run. Leave the key "
                + "out for a step every leg runs."));
            return [];
        }

        var systems = new List<string>();

        foreach (var item in sequence.Children)
        {
            if (YamlReading.RequireScalar(item, "an operating system in runOn", problems) is not { Length: > 0 } system)
            {
                continue;
            }

            if (!PlatformNames.OperatingSystems.Contains(system, StringComparer.Ordinal))
            {
                problems.Add(YamlReading.At(item, $"'{system}' is not an operating system runOn can name. Available: {available}."));
                continue;
            }

            if (!systems.Contains(system, StringComparer.Ordinal))
            {
                systems.Add(system);
            }
        }

        return systems;
    }

    /// <summary>
    /// The paths a step declares it produces, each relative to its own directory under the action's
    /// build directory.
    /// </summary>
    /// <param name="node">The <c>outputs</c> value.</param>
    /// <param name="problems">Where problems are collected.</param>
    /// <remarks>
    /// Relative, and refused otherwise. An output is something this step wrote in the directory the
    /// harness gave it; a path that climbs out of that directory names a file the harness did not
    /// create, cannot clean up, and would move somewhere else when the step asked to persist it.
    /// </remarks>
    private static IReadOnlyList<string> ReadOutputs(YamlNode node, List<string> problems)
    {
        if (node is not YamlSequenceNode sequence)
        {
            problems.Add(YamlReading.At(node, "a step's 'outputs' is a list of paths the step produces."));
            return [];
        }

        var outputs = new List<string>();

        foreach (var item in sequence.Children)
        {
            if (YamlReading.RequireScalar(item, "a step's output", problems) is not { Length: > 0 } path)
            {
                continue;
            }

            var normalised = PathPatterns.Slashed(path).Trim();

            if (PlatformPaths.IsRootedOnAnyPlatform(normalised)
                || normalised.Split('/').Any(segment => segment is ".." or "." or ""))
            {
                problems.Add(YamlReading.At(
                    item,
                    $"a step's output '{path}' is not a path inside the step's build directory, {{stepBuild}}; an "
                    + "output is something the step wrote where the harness put it, without '.' or "
                    + "'..' and never rooted."));
                continue;
            }

            outputs.Add(normalised);
        }

        return outputs;
    }

    private static PredefinedAction ReadUses(
        YamlNode? usesNode,
        string? uses,
        bool hasRun,
        YamlNode step,
        List<string> problems)
    {
        // Both, or neither, and nothing can say what the step was meant to do. A step that declared
        // both would have to pick one silently, and the file would then read as one thing and run
        // as another.
        if (uses is not null && hasRun)
        {
            problems.Add(YamlReading.At(step, "a step declares both 'uses' and 'run'; it does one or the other."));
            return PredefinedAction.None;
        }

        if (uses is null)
        {
            if (!hasRun)
            {
                problems.Add(YamlReading.At(step, "a step declares neither 'uses' nor 'run', so it does nothing."));
            }

            return PredefinedAction.None;
        }

        var action = PredefinedActions.Parse(uses);

        if (action is not null)
        {
            return action.Value;
        }

        problems.Add(YamlReading.At(
            usesNode ?? step,
            $"'{uses}' is not a predefined action. Available: '{string.Join("', '", PredefinedActions.All)}'."));

        return PredefinedAction.None;
    }

    /// <summary>
    /// A step's <c>run</c>: a list of commands, run in turn, each a list of words - its program, then its arguments - taken
    /// as the file writes them, with no shell between and nothing split, joined or trimmed. Text in its place - the form a
    /// step's lines were written in until they became lists - is refused showing the list to write
    /// (<see cref="CommandLineText.Retired"/>), and so is a command written as text among lists; a list of strings alone,
    /// which may be one command's words or commands each written as text, is refused showing the list either way would
    /// write (<see cref="CommandLineText.ReadAs"/>); and so are a run holding no command, a command that is no list, holds
    /// no word or names no program, and a word that is no single value.
    /// </summary>
    /// <remarks>
    /// Deprecated, and read until it goes: text that is one plain line - one command, no quote and no shell character - is
    /// read as its words split by white space alone (<see cref="CommandLineText.Plain"/>), and every read of it warns
    /// (<see cref="ActionStep.PlainLine"/>).
    /// </remarks>
    /// <param name="node">The <c>run</c> value.</param>
    /// <param name="problems">Where problems are collected.</param>
    /// <param name="plainLine">Whether it was read from one plain line.</param>
    private static IReadOnlyList<ActionCommand> ReadCommands(YamlNode node, List<string> problems, out bool plainLine)
    {
        const string Form = "a list of commands, each a list of words - its program, then its arguments - such as "
            + "[[\"cmake\", \"--build\", \"build\"], [\"ctest\"]]";

        plainLine = false;

        if (node is YamlScalarNode { Value: { } plain } && CommandLineText.Plain(plain) is { } split)
        {
            plainLine = true;

            return [new ActionCommand((int)node.Start.Line, split)];
        }

        if (node is YamlScalarNode { Value: { } text })
        {
            problems.Add(YamlReading.At(node, CommandLineText.Lines(text).Count == 0
                ? $"a step's 'run' holds no command; it is {Form}."
                : CommandLineText.Retired("a step's 'run'", text, lines: true)));
            return [];
        }

        if (node is not YamlSequenceNode sequence)
        {
            problems.Add(YamlReading.At(node, $"a step's 'run' is not a list; it is {Form}."));
            return [];
        }

        if (sequence.Children.Count == 0)
        {
            problems.Add(YamlReading.At(node, $"a step's 'run' holds no command; it is {Form}."));
            return [];
        }

        // Strings alone, where a list of commands is read: one command's words, or commands each written as text as the
        // lines of a run were - refused once, showing the list either reading writes, so neither is guessed.
        if (sequence.Children.All(item => item is YamlScalarNode))
        {
            var strings = sequence.Children.Select(item => YamlReading.ScalarOf(item) ?? string.Empty).ToList();
            var each = CommandLineText.ReadAs(strings) is { } read
                ? $"or as {read} where each is a command written as text, the words it was read as"
                : $"or as {CommandLineText.Placeholder} where each is a command of its own";

            problems.Add(YamlReading.At(node, $"a step's 'run' is a list of strings, {CommandList.Said(strings)}, where it is "
                + $"{Form}: write it as {CommandList.Sequence([strings])} where they are one command's words, {each}."));
            return [];
        }

        var commands = new List<ActionCommand>();

        foreach (var item in sequence.Children)
        {
            if (ReadCommand(item, problems) is { } words)
            {
                commands.Add(new ActionCommand((int)item.Start.Line, words));
            }
        }

        return commands;
    }

    /// <summary>One command of a step's <c>run</c>: its words, or none where it is refused, each problem with it recorded.</summary>
    /// <param name="node">The command, as the file writes it.</param>
    /// <param name="problems">Where problems are collected.</param>
    private static IReadOnlyList<string>? ReadCommand(YamlNode node, List<string> problems)
    {
        if (node is not YamlSequenceNode command)
        {
            problems.Add(YamlReading.At(node, YamlReading.ScalarOf(node) is { } text
                ? CommandLineText.Retired("a command of a step's 'run'", text, lines: false)
                : "a command of a step's 'run' is no list: a command is a list of words, its program and then its arguments."));
            return null;
        }

        if (command.Children.Count == 0)
        {
            problems.Add(YamlReading.At(node, "a command of a step's 'run' holds no word, so it names no program to run."));
            return null;
        }

        var words = new List<string>(command.Children.Count);
        var read = true;

        foreach (var word in command.Children)
        {
            if (YamlReading.ScalarOf(word) is { } value)
            {
                words.Add(value);
                continue;
            }

            problems.Add(YamlReading.At(word, "a word of a command of a step's 'run' is not a single value: a command is a "
                + "list of words, each one string."));
            read = false;
        }

        if (read && string.IsNullOrWhiteSpace(words[0]))
        {
            problems.Add(YamlReading.At(node, $"the command {CommandList.Said(words)} of a step's 'run' names no program: its "
                + "first word is the program it runs."));
            return null;
        }

        return read ? words : null;
    }

    private static void ReadEnv(YamlNode node, EnvironmentVariables env, List<string> problems)
    {
        if (node is not YamlMappingNode mapping)
        {
            problems.Add(YamlReading.At(node, "a step's 'env' is not a mapping of name to value."));
            return;
        }

        foreach (var (keyNode, valueNode) in mapping.Children)
        {
            var key = YamlReading.KeyOf(keyNode, problems);

            if (key is null)
            {
                continue;
            }

            var value = YamlReading.RequireScalar(valueNode, $"env.{key}", problems);

            if (value is null)
            {
                continue;
            }

            if (env.ContainsKey(key))
            {
                problems.Add(YamlReading.At(keyNode, $"'env.{key}' is set twice; nothing can say which value "
                    + "the step would have run with."));
            }
            else
            {
                env.Set(key, value);
            }
        }
    }

    /// <summary>
    /// A step's <c>workingDirectory</c>, refused unless it stays under the root it is resolved
    /// against (<see cref="ActionStep.DirectoryProblem"/>, the one rule).
    /// </summary>
    /// <remarks>
    /// Refused when the file is read, as a runner's action path is, so the refusal names the file and
    /// the line; and again as a run starts, of the directory every value given for a name in it fills
    /// it in to (<see cref="ActionStep.FilledDirectoryProblem"/>), which no file says.
    /// </remarks>
    private static string? ReadWorkingDirectory(YamlNode node, List<string> problems)
    {
        var path = YamlReading.RequireScalar(node, "a step's workingDirectory", problems);

        if (path is null)
        {
            return null;
        }

        if (ActionStep.DirectoryProblem(path) is { } problem)
        {
            problems.Add(YamlReading.At(node, $"a step's 'workingDirectory' is '{path}', which {problem}; it names a "
                + "directory under the step's own root, so that a step runs where its 'workingDirectoryRoot' says it does."));
            return null;
        }

        return path;
    }

    /// <summary>
    /// A step's yes-or-no key, refused rather than guessed at when it says something else.
    /// </summary>
    /// <param name="node">The value as written.</param>
    /// <param name="key">The key, which a refusal names.</param>
    /// <param name="problems">Where problems are collected.</param>
    /// <remarks>
    /// Anything that is not exactly true or false is refused, rather than read as false. These keys
    /// turn guards on, so a misspelling read as "off" is a step that looks guarded in the file and
    /// is not — which is the failure the guards exist to make impossible.
    /// </remarks>
    private static bool ReadFlag(YamlNode node, string key, List<string> problems)
    {
        var value = YamlReading.RequireScalar(node, $"a step's {key}", problems);

        if (value is null)
        {
            return false;
        }

        if (bool.TryParse(value, out var flag))
        {
            return flag;
        }

        problems.Add(YamlReading.At(node, $"'{value}' is not a value for {key}. Available: 'true', 'false'."));
        return false;
    }

    private static WorkingDirectoryRoot ReadWorkingDirectoryRoot(YamlNode node, List<string> problems)
    {
        var value = YamlReading.RequireScalar(node, "a step's workingDirectoryRoot", problems);

        if (value is null)
        {
            return Runners.WorkingDirectoryRoot.Tree;
        }

        if (WorkingDirectoryRoots.Parse(value) is { } root)
        {
            return root;
        }

        problems.Add(YamlReading.At(
            node,
            $"'{value}' is not a working directory root. Available: "
            + $"'{string.Join("', '", WorkingDirectoryRoots.All)}'."));

        return Runners.WorkingDirectoryRoot.Tree;
    }

    private static string? ReadPattern(YamlNode node, List<string> problems)
    {
        var pattern = YamlReading.RequireScalar(node, "a step's successPattern", problems);

        if (pattern is null)
        {
            return null;
        }

        if (pattern.Length == 0)
        {
            // An empty pattern matches everything, so a step declaring one would be witnessed by
            // nothing while appearing to be witnessed. Refused where the file is read, as the
            // phase runner refuses one read from config.json.
            problems.Add(YamlReading.At(node, "a step's 'successPattern' is empty; an empty pattern matches any "
                + "output, which is a witness that proves nothing."));
            return null;
        }

        if (HarnessConfigValidator.PatternProblem(pattern, "'successPattern'") is { } problem)
        {
            problems.Add(YamlReading.At(node, problem));
            return null;
        }

        return pattern;
    }

    private static int? ReadStallSeconds(YamlNode node, List<string> problems)
    {
        var text = YamlReading.RequireScalar(node, "a step's stallSeconds", problems);

        if (text is null)
        {
            return null;
        }

        if (!int.TryParse(text, System.Globalization.CultureInfo.InvariantCulture, out var seconds))
        {
            problems.Add(YamlReading.At(node, $"'stallSeconds' is '{text}', which is not a whole number of seconds."));
            return null;
        }

        if (seconds < 0)
        {
            problems.Add(YamlReading.At(node, $"'stallSeconds' is {seconds}; a stall bound is never negative, "
                + "and zero already means no bound."));
            return null;
        }

        return seconds;
    }

    /// <summary>
    /// A key <see cref="ActionFileKeys"/> lists that nothing here reads: a defect in this tool, never
    /// a problem in the file, since a key read by nothing would be one the file sets and nothing obeys.
    /// </summary>
    private static UnreachableException Unread(string key)
        => new($"'{key}' is a key action files take, and nothing reads it.");

    private static HarnessException Refuse(string path, IReadOnlyList<string> problems)
    {
        var detail = string.Join(Environment.NewLine, problems.Select(problem => "  - " + problem));

        return new HarnessException(
            HarnessExit.ConfigInvalid,
            $"'{path}' has {ReportText.Counted(problems.Count, "problem")}:{Environment.NewLine}{detail}");
    }
}
