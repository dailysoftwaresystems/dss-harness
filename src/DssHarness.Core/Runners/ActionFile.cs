using System.Text.RegularExpressions;
using DssHarness.Core.Configuration;
using DssHarness.Core.Output;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;
using DssHarness.Core.Text;

namespace DssHarness.Core.Runners;

/// <summary>
/// A predefined action a step names under <c>uses</c>. The set is closed and small on purpose:
/// an action file describes what a runner does, and every step that is not one of these is a
/// program the repository or a declared tool provides, which the tool policy can vet.
/// </summary>
public enum PredefinedAction
{
    /// <summary>The step runs programs from its own <c>run</c> block rather than a predefined action.</summary>
    None = 0,

    /// <summary>
    /// <c>harness/checkout</c>: confirm the leg's tree is already at a named commit or branch before
    /// the next step. It never moves the tree: a runner that moved the tree would decide for itself
    /// what was being measured, after the sync that put it there.
    /// </summary>
    Checkout,

    /// <summary>
    /// <c>harness/read-inputs</c>: resolve the file's declared inputs from the runner value
    /// directories, so later steps see them.
    /// </summary>
    ReadInputs,
}

/// <summary>
/// How an action file spells each predefined action, and how a spelling is read back.
/// </summary>
/// <remarks>
/// The spellings live here rather than in the parser so that a refusal can list what is available.
/// An unknown <c>uses</c> that merely said "unknown action" left the author guessing at the
/// spelling, and the guess that follows is usually the GitHub one, which this tool does not have.
/// </remarks>
public static class PredefinedActions
{
    /// <summary>The spelling of <see cref="PredefinedAction.Checkout"/>.</summary>
    public const string Checkout = "harness/checkout";

    /// <summary>The spelling of <see cref="PredefinedAction.ReadInputs"/>.</summary>
    public const string ReadInputs = "harness/read-inputs";

    /// <summary>Every spelling, in the order a refusal lists them.</summary>
    /// <remarks>
    /// Derived from the actions themselves, so an action added to the enum cannot go missing from
    /// the refusal that lists what is available.
    /// </remarks>
    public static IReadOnlyList<string> All { get; } =
        [.. Enum.GetValues<PredefinedAction>().Where(action => action != PredefinedAction.None).Select(Spell)];

    /// <summary>
    /// The action <paramref name="uses"/> names, or <see langword="null"/> when nothing does.
    /// Compared exactly: an action file is tracked, so a spelling that only differs by case is a
    /// typo, and accepting it would make two files that read differently run the same.
    /// </summary>
    /// <param name="uses">The value of a step's <c>uses</c> key.</param>
    public static PredefinedAction? Parse(string uses) => uses switch
    {
        Checkout => PredefinedAction.Checkout,
        ReadInputs => PredefinedAction.ReadInputs,
        _ => null,
    };

    /// <summary>How <paramref name="action"/> is spelled in an action file.</summary>
    /// <param name="action">The action to spell.</param>
    public static string Spell(PredefinedAction action) => action switch
    {
        PredefinedAction.Checkout => Checkout,
        PredefinedAction.ReadInputs => ReadInputs,
        _ => throw new ArgumentOutOfRangeException(nameof(action), action, "This build has no spelling for that action."),
    };
}

/// <summary>
/// One value an action file declares it reads, so a file states its interface rather than failing
/// part way through on a value nobody supplied.
/// </summary>
/// <param name="Name">The value's name, as a run line and the runner's <c>.env</c> directory spell it.</param>
/// <param name="Default">What to use when nothing supplies it, or <see langword="null"/>.</param>
/// <param name="Required">Whether the run is refused when nothing supplies it and there is no default.</param>
/// <param name="Description">What the value is for, shown when it is missing.</param>
/// <remarks>
/// What a value must be is declared beside it - its <see cref="Kind"/>, <see cref="Pattern"/>, and for a list
/// <see cref="MinItems"/> and <see cref="MaxItems"/> - rather than checked by the action's own program, because a run
/// gives every input its value before any leg is placed (<see cref="ActionInputs"/>): a value the program refused only
/// once its leg ran was refused after the leg had waited for its machine's heavy-leg slot, a consumer's run waiting 49
/// minutes to be told it gave 43 sources where its script took 32.
/// </remarks>
public sealed partial record ActionInput(string Name, string? Default, bool Required, string? Description)
{
    /// <summary>
    /// A .NET regular expression the whole value must match, or <see langword="null"/> where any value is taken. Held to
    /// the whole value - <c>[0-9]+</c> takes <c>12</c> and not <c>12a</c> - whatever <see cref="Separator"/> says, and
    /// matched as written, case and all.
    /// </summary>
    public string? Pattern { get; init; }

    /// <summary>
    /// The text between the items of a list value, which <see cref="MinItems"/> and <see cref="MaxItems"/> count; read
    /// only by them, so it is declared exactly where one of them is. Matched as written, never as a pattern.
    /// </summary>
    public string? Separator { get; init; }

    /// <summary>The fewest items the value may hold, as <see cref="Items"/> counts them - a list's, or those a separator parts; at least 1 where declared.</summary>
    public int? MinItems { get; init; }

    /// <summary>The most items the value may hold, as <see cref="Items"/> counts them - a list's, or those a separator parts; at least 1 where declared.</summary>
    public int? MaxItems { get; init; }

    /// <summary>
    /// How many items <paramref name="value"/> holds: a <see cref="InputKind.List"/>'s (<see cref="ListItems"/>); else the
    /// text between each <see cref="Separator"/>, white space trimmed from either end, an item left empty not counted. So a
    /// separator of one space parts a run of spaces as one does, and a doubled, leading or trailing separator adds no item;
    /// a value with no separator in it is one item, and an empty one none.
    /// </summary>
    /// <param name="value">The value.</param>
    /// <exception cref="InvalidOperationException">The input is no list and declares no separator.</exception>
    public int Items(string value)
    {
        ArgumentNullException.ThrowIfNull(value);

        if (Kind == InputKind.List)
        {
            return ListItems(value).Count;
        }

        var separator = Separator ?? throw new InvalidOperationException($"Input '{Name}' declares no separator, so its value holds no items.");

        return value.Split(separator, StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Length;
    }

    /// <summary>
    /// Why <paramref name="value"/> is not one this input takes, said as what follows the input's name - not of its kind
    /// (<see cref="Kind"/>), its pattern not matching it whole, or its items too few or too many - or
    /// <see langword="null"/> where it is one: the one owner of what a value of any giver's may be - a person's, an agent's
    /// call's, the runner's <c>.env</c>'s, a default. An empty value is held to them like any other: it holds no item.
    /// </summary>
    /// <param name="value">The value, as it was given, read or declared.</param>
    /// <remarks>
    /// Matched in time linear in the value, however the pattern nests (<see cref="LinearRegex"/>): no clock cuts a match
    /// off, so every value is known to be one the input takes or not. A pattern the linear matcher refuses - which reading
    /// the file refuses first - is said as that.
    /// </remarks>
    public string? Refusal(string value)
    {
        ArgumentNullException.ThrowIfNull(value);

        if (KindRefusal(value) is { } unkind)
        {
            return unkind;
        }

        if (Pattern is { } pattern)
        {
            if (!LinearRegex.TryCompile(Whole(pattern), RegexOptions.None, out var whole, out var refusal))
            {
                return $"is '{value}', and its pattern cannot be matched: {refusal.TrimEnd('.')}";
            }

            if (!whole.IsMatch(value))
            {
                return $"is '{value}', which its pattern '{pattern}' does not match";
            }
        }

        if ((MinItems is null && MaxItems is null) || (Kind != InputKind.List && Separator is null))
        {
            return null;
        }

        var items = Items(value);
        var parted = $"{ReportText.Counted(items, "item")} parted by {(Kind == InputKind.List ? "white space" : $"'{Shown(Separator!)}'")}";

        return items < MinItems
            ? $"holds {parted}, and it takes at least {MinItems}"
            : items > MaxItems
                ? $"holds {parted}, and it takes at most {MaxItems}"
                : null;
    }

    /// <summary>
    /// <paramref name="pattern"/> as it is matched: held to the whole value, from its start to its end, as a group of its
    /// own so an alternation inside it is held whole too.
    /// </summary>
    /// <param name="pattern">The pattern, as declared.</param>
    internal static string Whole(string pattern) => $@"\A(?:{pattern})\z";

    /// <summary><paramref name="separator"/> as a message quotes it, a line break, a return or a tab written as its escape.</summary>
    private static string Shown(string separator)
        => separator.Replace("\r", "\\r", StringComparison.Ordinal).Replace("\n", "\\n", StringComparison.Ordinal).Replace("\t", "\\t", StringComparison.Ordinal);
}

/// <summary>
/// One program and its arguments: one command of a step's <c>run</c> list, its words as the file writes them.
/// </summary>
/// <remarks>
/// A command is an argument list, never a shell string: nothing between the action file and the
/// child process expands a variable, splits on a space or interprets a metacharacter, so what the
/// file says is what runs.
/// </remarks>
/// <param name="LineNumber">The line the command starts on in the file, for a refusal that can be found.</param>
/// <param name="Arguments">The program, then its arguments. Never empty.</param>
public sealed record ActionCommand(int LineNumber, IReadOnlyList<string> Arguments)
{
    /// <summary>The program, then its arguments. Never empty.</summary>
    /// <exception cref="ArgumentException">
    /// The list is empty. Enforced here rather than only in the parser, because
    /// <see cref="Program"/> is what the tool policy vets and an empty list would reach it as an
    /// index out of range: a refusal about a program nobody can see, instead of one naming the line.
    /// </exception>
    public IReadOnlyList<string> Arguments { get; init; } = Arguments.Count > 0
        ? Arguments
        : throw new ArgumentException("A command line holds a program and its arguments, so it is never empty.", nameof(Arguments));

    /// <summary>
    /// The program this line starts, as the file writes it. The tool policy vets it once its names
    /// are filled in, and a problem quotes it as written.
    /// </summary>
    public string Program => Arguments[0];

    /// <summary>The command as a refusal quotes it back: its words as a list (<see cref="CommandList.Said"/>).</summary>
    public string Said => CommandList.Said(Arguments);
}

/// <summary>
/// A runner's action file: what it is, what it reads, and the steps it runs, already checked.
/// </summary>
/// <remarks>
/// An action file replaces a runner's <c>phases</c>, so it must carry everything a phase carries.
/// <see cref="ToPhases"/> is that guarantee made executable: every step converts to the same
/// <see cref="RunnerPhase"/> the rest of the harness already knows how to run, witness and time.
/// A field that could not survive the conversion would be a field the verdict contract silently
/// lost.
/// </remarks>
/// <param name="Path">
/// How every refusal about the file names it: where it was read from - or, read from a commit's copy a leg tool's call
/// reads, the commit's file it was written from, <c>{commit}:{name}</c> (<see cref="Repository.CommittedHarness.Named"/>).
/// </param>
/// <param name="Name">The file's own name, shown in the ledger. Not the file name.</param>
/// <param name="Description">What the action does.</param>
/// <param name="Inputs">Values the action declares it reads.</param>
/// <param name="Steps">The steps, in order. Never empty.</param>
public sealed record ActionFile(
    string Path,
    string? Name,
    string? Description,
    IReadOnlyList<ActionInput> Inputs,
    IReadOnlyList<ActionStep> Steps)
{
    /// <summary>
    /// The action's own directory, relative to the actions directory, as the runner's <c>action</c>
    /// key spelled it. Null where the file was parsed without one, and then the leaf is used.
    /// </summary>
    /// <remarks>
    /// Carried rather than re-derived from <see cref="Path"/>, because the leaf alone is wrong for
    /// a grouped action: <c>real-examples/c/probe-nest</c> taken as <c>probe-nest</c> sends a step
    /// that runs in its action's directory to a directory at the top of the actions tree that
    /// nothing created.
    /// </remarks>
    public string? Directory { get; init; }

    /// <summary>
    /// The directory this action owns, relative to the actions directory, taken from where the file
    /// was read rather than from its <see cref="Name"/> key.
    /// </summary>
    /// <remarks>
    /// The layout requires the file to carry its directory's name, and this is the one the file
    /// system agrees with: a step that runs in its action's own directory has to reach the directory
    /// that is actually there, not the one a <c>name:</c> key claims it is.
    /// </remarks>
    public string DirectoryName
        => Directory
            ?? System.IO.Path.GetFileName(System.IO.Path.GetDirectoryName(Path))
            ?? string.Empty;

    /// <summary>
    /// The file's steps as the phases the harness runs. A predefined action contributes none,
    /// because it is not a child process; the caller performs it.
    /// </summary>
    public IReadOnlyList<RunnerPhase> ToPhases()
        => [.. Steps.SelectMany(step => step.ToPhases(DirectoryName))];

    /// <summary>
    /// The steps a leg of <paramref name="os"/> runs, in the order they are declared: each that names
    /// no <c>runOn</c>, and each whose <c>runOn</c> names <paramref name="os"/>.
    /// </summary>
    /// <param name="os">The leg's operating system.</param>
    public IReadOnlyList<ActionStep> StepsOn(string os) => [.. Steps.Where(step => step.RunsOn(os))];

    /// <summary>Refuses a run in which a leg would run none of this file's steps.</summary>
    /// <param name="runnerName">The runner, as the refusal names it.</param>
    /// <param name="legs">Each leg the run reaches, by name, with its operating system.</param>
    /// <exception cref="HarnessException">
    /// Some leg's operating system runs none of the steps that run programs, where the file has any.
    /// Every such leg is named.
    /// </exception>
    /// <remarks>
    /// Such a leg would pass having run nothing - every step it ran succeeded, since it ran none - and
    /// a green line that says nothing about its leg is what a verdict exists to prevent. So it is
    /// refused before anything starts, as a step whose <c>runOn</c> names no system is refused when
    /// the file is read. A predefined action is not such a step: checking out and reading inputs
    /// settle what the steps after them run, and run nothing of the file's own - left with only
    /// those, a leg passed on "0 step(s) passed". A file of predefined actions alone runs no program
    /// on any leg, and is what it always was.
    /// </remarks>
    public void RequireAStepOn(string runnerName, IEnumerable<(string Leg, string Os)> legs)
    {
        ArgumentNullException.ThrowIfNull(legs);

        if (!Steps.Any(RunsPrograms))
        {
            return;
        }

        var idle = legs.Where(leg => !StepsOn(leg.Os).Any(RunsPrograms)).ToList();

        if (idle.Count > 0)
        {
            throw new HarnessException(
                HarnessExit.Refused,
                $"Runner '{runnerName}' runs no step on the operating system of "
                + $"{string.Join(", ", idle.Select(leg => $"leg '{leg.Leg}' ({leg.Os})"))}, so it would run "
                + "nothing and pass. Name that system in a step's runOn, or leave the leg out of the run: "
                + "with --legs, or from the runner's own legs.")
            {
                Mend = EndMend.OfFile(Path),
            };
        }
    }

    /// <summary>Whether <paramref name="step"/> runs programs of its own, rather than a predefined action.</summary>
    private static bool RunsPrograms(ActionStep step) => step.Uses == PredefinedAction.None;
}
