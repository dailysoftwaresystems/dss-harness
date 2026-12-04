using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;

namespace DssHarness.Core.Execution;

/// <summary>One phase's log among a leg's records.</summary>
/// <param name="Phase">The phase, as its log is named for it.</param>
/// <param name="File">The log.</param>
public sealed record PhaseLogFile(string Phase, string File);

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
    public static string ErrorsOf(string logFile)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(logFile);

        return Path.Combine(Path.GetDirectoryName(logFile) ?? string.Empty, Path.GetFileNameWithoutExtension(logFile) + ErrorsExtension);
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
    /// What the leg keeps <paramref name="below"/> its own directory, part by part: a sweep's <c>arms/&lt;arm&gt;</c>,
    /// its <c>controls/&lt;runner&gt;</c>.
    /// </summary>
    /// <param name="below">Each directory's name on the way down from the leg's own.</param>
    public string Under(params string[] below) => Path.Combine([Directory, .. below]);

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
    /// what is kept below it, and none where the leg kept nothing.
    /// </summary>
    /// <param name="fileSystem">Lists the directory.</param>
    public IReadOnlyList<PhaseLogFile> Logs(IFileSystem fileSystem)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);

        if (!fileSystem.DirectoryExists(Directory))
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
}
