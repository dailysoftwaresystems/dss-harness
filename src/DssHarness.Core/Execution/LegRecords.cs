using System.Text.Json.Serialization;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;

namespace DssHarness.Core.Execution;

/// <summary>One phase's log among a leg's records.</summary>
/// <param name="Phase">The phase, as its log is named for it.</param>
/// <param name="File">The log.</param>
/// <remarks>Wherever it is read back - a ledger's line among them (<see cref="LedgerDocument"/>) - each member must be there, as every release that wrote one wrote each.</remarks>
public sealed record PhaseLogFile([property: JsonRequired] string Phase, [property: JsonRequired] string File);

/// <summary>
/// How a phase's log is named, said once for everything that writes one and for what lists the logs that are there.
/// </summary>
public static class PhaseLogs
{
    /// <summary>What every phase log's name ends with, after the phase.</summary>
    public const string Extension = ".log";

    /// <summary>
    /// A phase's name as its log is named for it: every character a path cannot carry replaced - the one rule every
    /// writer of a phase's log names it by, and every reader finds a phase's log by.
    /// </summary>
    /// <remarks>
    /// A runner's step whose <c>run</c> block holds several lines is named <c>step (1/2)</c>, and that slash is a
    /// directory separator on every platform this tool runs on. Replaced rather than stripped, so a name keeps its length
    /// and its shape. Two names that differ only in such characters are then one file's, as are two that differ only in
    /// case where a file system folds it: steps named so are refused before any of them runs.
    /// </remarks>
    /// <param name="phase">The phase's name, as the ledger shows it.</param>
    public static string NameFor(string phase) => FileNames.SafeFor(phase);

    /// <summary>
    /// The name of the <paramref name="index"/>th of <paramref name="total"/> phases one thing runs - a runner's step whose
    /// <c>run</c> block holds several lines, a set-up's list of commands - <c>name (n/total)</c>, or the name alone where
    /// it runs one: the one rule every such list's phases are named by, so each has a log and a verdict line of its own
    /// and is told by the same words wherever it is seen.
    /// </summary>
    /// <param name="name">What runs them: the step's name, <c>set-up e2e up</c>.</param>
    /// <param name="index">The phase's place among them, from 0.</param>
    /// <param name="total">How many it runs.</param>
    public static string Numbered(string name, int index, int total)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, total);

        return total == 1 ? name : $"{name} ({index + 1}/{total})";
    }

    /// <summary>The log of <paramref name="phase"/> in <paramref name="directory"/>.</summary>
    /// <param name="directory">The directory of records the phase's log is kept in: a leg's, an arm's, a control's.</param>
    /// <param name="phase">The phase, as its log is named for it.</param>
    public static string In(string directory, string phase) => Path.Combine(directory, phase + Extension);

    /// <summary>
    /// The copy of <paramref name="leg"/>'s log of <paramref name="phase"/> in <paramref name="directory"/>, where logs of
    /// several legs are kept side by side - a step's red legs' logs, a continuation record's copies of them: named for
    /// its leg and its phase, the phase as its log is named for it.
    /// </summary>
    /// <param name="directory">The directory the copies are kept in.</param>
    /// <param name="leg">The leg.</param>
    /// <param name="phase">The phase, as the ledger shows it.</param>
    public static string OfLeg(string directory, string leg, string phase) => Path.Combine(directory, $"{leg}.{NameFor(phase)}{Extension}");

    /// <summary>What every record of what a phase's child wrote to stderr, kept apart beside its log, is named with after the log's own name.</summary>
    public const string ErrorsExtension = ".stderr";

    /// <summary>
    /// Where what the child of the phase whose log is <paramref name="logFile"/> wrote to stderr is kept apart, where the
    /// phase keeps it so (<see cref="PhaseRequest.ErrorsApart"/>): beside the log, named for it - never a name of a log.
    /// </summary>
    /// <param name="logFile">The phase's log.</param>
    public static string ErrorsOf(string logFile) => Beside(logFile, ErrorsExtension);

    /// <summary>What every phase's stamp record is named with after its log's own name.</summary>
    public const string ClockExtension = ".clock";

    /// <summary>
    /// Where the stamps of the phase whose log is <paramref name="logFile"/> are kept (<see cref="PhaseClock"/>): beside the
    /// log, named for it - never a name of a log.
    /// </summary>
    /// <param name="logFile">The phase's log.</param>
    public static string ClockOf(string logFile) => Beside(logFile, ClockExtension);

    /// <summary>The directory stays as it was written: a log of another machine's copy is named the way that machine reads a path.</summary>
    private static string Beside(string logFile, string extension)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(logFile);

        return logFile[..^Path.GetFileName(logFile).Length] + Path.GetFileNameWithoutExtension(logFile) + extension;
    }

    /// <summary>The phase <paramref name="file"/> is the log of, or <see langword="null"/> where it is no phase's log.</summary>
    /// <param name="file">A file's name or its path.</param>
    public static string? PhaseOf(string file)
    {
        var name = Path.GetFileName(file);

        return name.Length > Extension.Length && name.EndsWith(Extension, StringComparison.Ordinal) ? name[..^Extension.Length] : null;
    }
}

/// <summary>
/// Where a run keeps one leg's records: the one place that says it, for everything that writes there and for what
/// names what was written.
/// </summary>
/// <remarks>
/// Scoped to the leg inside the run, because one run's legs run at once under one run id: a file two legs shared
/// would be read as either's. The run directory is the one the work was given - the command's own, in the tree it
/// was typed in - and never one composed again from a layout, so a leg whose work happens in another tree still
/// keeps its records with its run's.
/// </remarks>
/// <param name="RunDirectory">The run's own directory.</param>
/// <param name="Leg">The leg, as the configuration names it.</param>
public sealed record LegRecords(string RunDirectory, string Leg)
{
    /// <summary>The leg's own directory in the run's.</summary>
    public string Directory => Path.Combine(RunDirectory, Leg);

    /// <summary>
    /// What a work item's changes chose of the leg's tests (<see cref="Testing.Affected.AffectedLeg"/>), written as it is chosen
    /// and before any of them runs, so a leg stopped or ended by an exception while they ran still shows what was chosen.
    /// </summary>
    public string Affected => Path.Combine(Directory, "affected.json");

    /// <summary>
    /// What chose the leg's tests (<see cref="Testing.Affected.AffectedAsk"/>) where a person asked what changed: its own, of a
    /// leg that acts on another tree than the checkout, and otherwise the run's (<see cref="RunAsk"/>). Beside the leg's
    /// directory, for it is written before the leg begins.
    /// </summary>
    public string Ask => Path.Combine(RunDirectory, AskOf(Leg));

    /// <summary>What chose the tests of each leg of the run that has no <see cref="Ask"/> of its own.</summary>
    public string RunAsk => Path.Combine(RunDirectory, Orchestration.OrchestratorLayout.AffectedAskFileName);

    /// <summary>The name of <paramref name="leg"/>'s own <see cref="Ask"/>.</summary>
    /// <param name="leg">The leg.</param>
    public static string AskOf(string leg) => $"{leg}-{Orchestration.OrchestratorLayout.AffectedAskFileName}";

    /// <summary>
    /// What the leg keeps <paramref name="below"/> its own directory, part by part: a sweep's <c>arms/&lt;arm&gt;</c>,
    /// its <c>controls/&lt;runner&gt;</c>.
    /// </summary>
    /// <param name="below">Each directory's name on the way down from the leg's own.</param>
    public string Under(params string[] below) => Path.Combine([Directory, .. below]);

    /// <summary>The directory below a leg's own, or below a check's, that each run check's records are kept in (<see cref="OfChecks"/>).</summary>
    public const string ChecksDirectory = "checks";

    /// <summary>
    /// The way down from the leg's own directory to the records of a run check's runner, to what its work goes by
    /// (<see cref="Under"/>, <see cref="Named"/>), and from the leg's kept outputs to its own: <c>checks/&lt;runner&gt;</c>, and again below it for a check of that
    /// runner's own - never among the leg's phases, whose logs a step of the same name would write over; nothing for the leg's
    /// own runner.
    /// </summary>
    /// <param name="checks">The place of each check, from the leg's own runner's down (<see cref="Runners.RunCheckCall.Place"/>).</param>
    public static string[] OfChecks(IReadOnlyList<string> checks)
    {
        ArgumentNullException.ThrowIfNull(checks);

        return [.. checks.SelectMany(place => new[] { ChecksDirectory, PhaseLogs.NameFor(place) })];
    }

    /// <summary>The name of the file a leg's tries of a lost host are kept in (<see cref="Outages"/>).</summary>
    public const string OutagesFile = "outages.jsonl";

    /// <summary>The name of the file a leg another machine ran keeps that machine's line of it in (<see cref="HostLedger"/>).</summary>
    public const string HostLedgerFile = "host-ledger.json";

    /// <summary>
    /// Where a leg another machine ran keeps the line that machine answered for it: a ledger of the one leg, as the ledger
    /// is written, naming where its records and logs are there, as that machine spells them (<see cref="LegEntry.HostLedger"/>).
    /// </summary>
    public string HostLedger => Path.Combine(Directory, HostLedgerFile);

    /// <summary>
    /// Each try the leg's work made of an ssh host lost under it (<see cref="Hosts.HostOutage"/>), one line of JSON to a try
    /// in the shape the ledger's data gives it, appended as each is made (<see cref="OutageRecords"/>).
    /// </summary>
    public string Outages => Path.Combine(Directory, OutagesFile);

    /// <summary>
    /// What lines call the records <paramref name="below"/> the leg's own, and what work kept there goes by:
    /// <c>&lt;leg&gt;/arms/&lt;arm&gt;</c>, the leg's name and each part after it, whatever this machine separates a
    /// path with.
    /// </summary>
    /// <param name="below">Each directory's name on the way down from the leg's own.</param>
    public string Named(params string[] below) => string.Join('/', [Leg, .. below]);

    /// <summary>The log of <paramref name="phase"/>, in the leg's directory.</summary>
    /// <param name="phase">The phase, as its log is named for it.</param>
    public string PhaseLog(string phase) => PhaseLogs.In(Directory, phase);

    /// <summary>
    /// The log of <paramref name="phase"/> among <paramref name="leg"/>'s records of run <paramref name="run"/>, relative to
    /// the tree that ran it, with forward separators - as a copy's transport reads a file of it: a run keeps its records in
    /// the tree it ran in (<see cref="Repository.HarnessLayout.RunsDirectoryRelative"/>), each leg's in a directory of its
    /// own, each phase's log named for its phase.
    /// </summary>
    /// <param name="run">The run.</param>
    /// <param name="leg">The leg, as the configuration names it.</param>
    /// <param name="phase">The phase, as its log is named for it.</param>
    public static string PhaseLogInTree(RunId run, string leg, string phase)
    {
        ArgumentNullException.ThrowIfNull(run);

        return $"{Repository.HarnessLayout.RunsDirectoryRelative}/{run.Value}/{leg}/{phase}{PhaseLogs.Extension}";
    }

    /// <summary>
    /// The phase logs that are in the leg's directory now, each with its phase, in the order of their names: none of
    /// what is kept below it, and none where the leg kept nothing - a directory that could not be looked at is listed, and
    /// raises what kept it as one that could not be listed does (<see cref="LookedFiles.IsDirectoryOrUnlooked"/>).
    /// </summary>
    /// <param name="fileSystem">Lists the directory.</param>
    public IReadOnlyList<PhaseLogFile> Logs(IFileSystem fileSystem)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);

        if (!fileSystem.IsDirectoryOrUnlooked(Directory))
        {
            return [];
        }

        // Each named again as its writer named it, from its phase: what is listed is what was written.
        return
        [
            .. fileSystem.EnumerateFiles(Directory, recursive: false)
                .Select(PhaseLogs.PhaseOf)
                .OfType<string>()
                .Order(StringComparer.Ordinal)
                .Select(phase => new PhaseLogFile(phase, PhaseLog(phase))),
        ];
    }

    /// <summary>
    /// How a line names the records a leg kept: <c>logs of &lt;leg&gt; on &lt;host&gt;: &lt;directory&gt; (build.log, test.log)</c> -
    /// the host only where another machine ran the leg, and the files by name, in the order of their names. The one
    /// answer to whether another machine ran the leg: this machine's own, <see cref="HostId.Local"/>, is not named, and
    /// every other host is.
    /// </summary>
    /// <param name="leg">The leg, as the configuration names it.</param>
    /// <param name="host">The host that ran it, as the placement names it, or <see langword="null"/> where nothing said.</param>
    /// <param name="directory">The leg's own directory of records, as its machine spells it.</param>
    /// <param name="files">Each log file in it, by name, in the order of their names.</param>
    public static string Said(string leg, HostId? host, string directory, IReadOnlyList<string> files)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(leg);
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        ArgumentNullException.ThrowIfNull(files);

        return $"logs of {leg}{(host is { } named && named != HostId.Local ? $" on {named}" : string.Empty)}: {directory}"
            + (files.Count > 0 ? $" ({string.Join(", ", files)})" : string.Empty);
    }

    /// <summary>
    /// How a line names where a leg's tries of a lost host are kept (<see cref="Outages"/>): <c>outages of &lt;leg&gt;: &lt;file&gt;</c> -
    /// on this machine, whichever host the leg ran on, for this machine made each try.
    /// </summary>
    /// <param name="leg">The leg, as the configuration names it.</param>
    /// <param name="file">Its file of tries.</param>
    public static string OutagesSaid(string leg, string file)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(leg);
        ArgumentException.ThrowIfNullOrWhiteSpace(file);

        return $"outages of {leg}: {file}";
    }

    /// <summary>
    /// How a line names where this machine keeps the line another machine answered for a leg it ran (<see cref="HostLedger"/>):
    /// <c>ledger of &lt;leg&gt; from &lt;host&gt;: &lt;file&gt;</c>.
    /// </summary>
    /// <param name="leg">The leg, as the configuration names it.</param>
    /// <param name="host">The host that ran it.</param>
    /// <param name="file">Where this machine keeps its line.</param>
    public static string HostLedgerSaid(string leg, HostId host, string file)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(leg);
        ArgumentNullException.ThrowIfNull(host);
        ArgumentException.ThrowIfNullOrWhiteSpace(file);

        return $"ledger of {leg} from {host}: {file}";
    }
}
