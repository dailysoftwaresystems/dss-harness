using DssHarness.Core.FileSystem;
using DssHarness.Core.Output;
using DssHarness.Core.Results;

namespace DssHarness.Core.Execution;

/// <summary>
/// How every line a claim on one kind of directory says speaks of it: one set of terms for a run's log directory, one for
/// a mutation worker's copy.
/// </summary>
internal sealed record ClaimTerms
{
    /// <summary>The command the lines report under.</summary>
    public required string CommandName { get; init; }

    /// <summary>The suffix of the file recording the owner, beside the directory it claims.</summary>
    public required string OwnerSuffix { get; init; }

    /// <summary>The directory, as a line taking or reclaiming it names it: <c>the log path '...'</c>.</summary>
    public required Func<string, string> Directory { get; init; }

    /// <summary>The owner file, as a refusal names it before its path: <c>The log owner file</c>.</summary>
    public required string OwnerFile { get; init; }

    /// <summary>What may happen until the owner file can be written, as a refusal to write it ends.</summary>
    public required string Unwritten { get; init; }

    /// <summary>
    /// What to do where the owner file does not read as this build's JSON, after why - never where the disk would not give
    /// it (<see cref="MachineWideFile.Read{T}"/>).
    /// </summary>
    public required string Unreadable { get; init; }

    /// <summary>
    /// Where claiming the directory makes it, the directory as a refusal to make it names it: <c>The log directory
    /// '...'</c>; and <see langword="null"/> where claiming makes nothing - a worker's copy, which a sync refuses to make
    /// where a directory it did not make is there already.
    /// </summary>
    public Func<string, string>? Made { get; init; }

    /// <summary>What is lost until a directory claiming makes can be made, as the refusal to make it ends.</summary>
    public string Unmade { get; init; } = string.Empty;

    /// <summary>The other claims beside a directory, as a line that could not list them names them: <c>The runs beside</c>.</summary>
    public required string Beside { get; init; }

    /// <summary>What an abandoned claim held, as its warning names it where it is still there: <c>its records at '...'</c>.</summary>
    public required Func<string, string> Held { get; init; }

    /// <summary>What a claim abandoned may have cost, ending the warning that says it was.</summary>
    public required string Abandoned { get; init; }
}

/// <summary>
/// Records which run owns a directory, in a file beside it, so two runs never work in one: claimed by a run whose process
/// stands, reclaimed - and said - from one whose process has ended, and given up when the run is done. One implementation
/// for each kind of directory a run claims, spoken of in that kind's own <see cref="ClaimTerms"/>.
/// </summary>
/// <remarks>
/// Beside the directory rather than inside it, so wiping the directory cannot quietly free one a live run still owns.
/// A holder on another machine cannot be asked whether it still runs, so it stands; liveness, never a timeout, decides
/// for one on this machine.
/// </remarks>
internal sealed class DirectoryClaims(IFileSystem fileSystem, IHarnessOutput output, IProcessIdentity identity, ClaimTerms terms)
{
    private readonly IFileSystem _fileSystem = fileSystem;
    private readonly IHarnessOutput _output = output;
    private readonly IProcessIdentity _identity = identity;
    private readonly ClaimTerms _terms = terms;

    /// <summary>Where <paramref name="directory"/>'s ownership is recorded.</summary>
    /// <param name="directory">The directory claimed.</param>
    public string OwnerFile(string directory) => OwnerFile(directory, _terms.OwnerSuffix);

    /// <summary>Where the ownership of <paramref name="directory"/> is recorded, by a file ending in <paramref name="suffix"/> beside it.</summary>
    /// <param name="directory">The directory claimed.</param>
    /// <param name="suffix">What its owner file adds to its path.</param>
    public static string OwnerFile(string directory, string suffix)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        ArgumentException.ThrowIfNullOrWhiteSpace(suffix);

        return Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory)) + suffix;
    }

    /// <summary>
    /// The way out a command asking with <paramref name="force"/> has of an owner recorded in <paramref name="ownerFile"/>
    /// this process cannot ask after (<see cref="WayOut"/>): <c>--force-lock</c> where that command has it, else the owner
    /// file removed once that owner has ended, as removing it does (<see cref="Removing"/>). The one owner of which way out
    /// a directory's claim names, whoever reads it - a claim, a clean, a stop.
    /// </summary>
    /// <param name="force">What the asking command's <c>--force-lock</c> comes to.</param>
    /// <param name="ownerFile">Where the ownership is recorded.</param>
    public static WayOut WayOutOf(LockForce force, string ownerFile)
        => WayOut.Of(force, [ownerFile], Removing);

    /// <summary>What removing a directory's owner file does, as a way out of an owner this process cannot ask after says it (<see cref="WayOut"/>).</summary>
    internal const string Removing = "Removing it lets the next run claim the directory it is beside; removed while the run that owns it still runs, two runs would write into one directory.";

    /// <summary>
    /// Claims <paramref name="directory"/> for <paramref name="runId"/>: an owner whose process has gone is reclaimed and
    /// said, and a live one refused, unless <paramref name="force"/> takes it - its refusal naming the way out the asking
    /// command has (<see cref="WayOutOf"/>).
    /// </summary>
    /// <param name="directory">The directory.</param>
    /// <param name="runId">The run claiming it.</param>
    /// <param name="force">What the asking command's <c>--force-lock</c> takes: an owner, live or not, that had the directory as the command began.</param>
    public LogClaim Claim(string directory, RunId runId, LockForcing force)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        ArgumentNullException.ThrowIfNull(runId);

        var file = OwnerFile(directory);

        // Claimed before anything else a run writes, so a directory this user cannot write - one an earlier run under
        // sudo left to root - is refused here, naming it, rather than escaping as an error that reads as a defect in
        // this tool.
        Written(file, () => _fileSystem.CreateDirectory(Path.GetDirectoryName(file)!));

        var wayOut = WayOutOf(force.Asked, file);

        return MachineWideFile.Update(_fileSystem, file, MachineWideFile.Window, afterwards =>
        {
            if (Read(file) is { } existing && !Mine(existing, runId))
            {
                var held = _identity.Stands(existing);

                if (held && !force.Takes(file, existing))
                {
                    // A holder on another machine cannot be asked whether it is still running, so it stands. Liveness,
                    // never a timeout, is what decides for one on this machine.
                    return new LogClaim(false, existing, file) { HeldBy = existing.Describe(_identity, wayOut) + _identity.ElsewhereNote(existing, wayOut) };
                }

                // Said once the owner file is let go, as every line about a machine-wide file is.
                afterwards(held
                    ? () => _output.Warn(_terms.CommandName, ProcessHolders.TakenByForce(_terms.Directory(directory), existing.Describe(_identity, wayOut)))
                    : () => _output.Info(_terms.CommandName, ProcessHolders.Reclaimed(_terms.Directory(directory), existing.Describe(_identity, wayOut))));
            }

            var owner = new LogOwner(
                _identity.CurrentMachine,
                _identity.CurrentId,
                runId.Value,
                DateTimeOffset.UtcNow,
                _identity.Current)
            {
                System = _identity.CurrentSystem,
            };

            // Its system beside it first, never in it: a build before this one reads the owner file strictly.
            Written(file, () => RecordedSystems.Write(
                _fileSystem,
                file,
                [owner],
                () => JsonStateFile.Write(_fileSystem, file, owner, CancellationToken.None),
                CancellationToken.None));

            // Made as it is claimed, where claiming makes it: a run names its log directory as where its records are, and
            // one whose legs wrote nothing would otherwise have named a directory that did not exist.
            if (_terms.Made is { } made)
            {
                MachineWideFile.Written(made(directory), _terms.Unmade, () => _fileSystem.CreateDirectory(directory));
            }

            return new LogClaim(true, owner, file);
        },
        giveBack: claim =>
        {
            // Its run is never told it owns the directory, so it gives it up here: the owner file would else name this
            // process, alive, for as long as it runs.
            if (claim.Taken)
            {
                Release(directory, runId);
            }
        });
    }

    /// <summary>
    /// Gives up <paramref name="directory"/>, and only when <paramref name="runId"/> of this process owns it: a release that
    /// did not check would free a directory another run had just claimed. A failure is said, never raised: the record names
    /// this process, and is reclaimed as a dead owner's is once it has ended.
    /// </summary>
    /// <param name="directory">The directory.</param>
    /// <param name="runId">The run giving it up.</param>
    public void Release(string directory, RunId runId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        ArgumentNullException.ThrowIfNull(runId);

        var file = OwnerFile(directory);

        try
        {
            MachineWideFile.Update<object?>(_fileSystem, file, MachineWideFile.Window, () =>
            {
                if (Read(file) is { } existing && Mine(existing, runId))
                {
                    Remove(file);
                }

                return null;
            });
        }
        catch (Exception ex) when (KnownCauses.Answerable(ex) || KnownCauses.FileFailureOrUntoldPlace(ex))
        {
            _output.Warn(_terms.CommandName, $"'{directory}' could not be given up: {ex.Message} It is reclaimed once this run has ended.");
        }
    }

    /// <summary>
    /// Releases every directory beside <paramref name="directory"/> that a run on this machine claimed and never gave up,
    /// its process having ended first, and says each; <paramref name="directory"/>'s own claim is left alone.
    /// </summary>
    /// <param name="directory">The directory whose neighbours are looked at.</param>
    /// <returns>The runs found abandoned, in the order their owner files sort.</returns>
    /// <remarks>
    /// Only a claim this machine can judge is released: one recorded on another machine stands. One this build cannot
    /// read, or whose mutex could not be opened, is left as it is, and said; another process's change of one is waited for
    /// as long as that process holds it (<see cref="MachineWideFile.Window"/>). No failure expected here fails the run that
    /// found them: a directory that cannot be listed is said, and nothing in it is released.
    /// </remarks>
    public IReadOnlyList<LogOwner> ReleaseAbandonedBeside(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);

        var own = OwnerFile(directory);
        IReadOnlyList<string> files;

        try
        {
            files = [.. _fileSystem.EnumerateFiles(Path.GetDirectoryName(own)!, recursive: false)
                .Where(file => file.EndsWith(_terms.OwnerSuffix, StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(Path.GetFullPath(file), own, StringComparison.OrdinalIgnoreCase))
                .Order(StringComparer.Ordinal)];
        }
        catch (Exception ex) when (KnownCauses.FileFailureOrUntoldPlace(ex))
        {
            _output.Warn(
                _terms.CommandName,
                $"{_terms.Beside} '{directory}' could not be listed: {ReportText.Sentence(ex.Message)} Any of them that was abandoned is said, and released, by a later run.");
            return [];
        }

        return [.. files.Select(ReleaseIfAbandoned).OfType<LogOwner>()];
    }

    /// <summary>
    /// Releases <paramref name="directory"/>'s own claim where a run on this machine made it and its process has ended, and
    /// says so; <see langword="null"/>, and nothing done, where no such run holds it.
    /// </summary>
    /// <param name="directory">The directory.</param>
    public LogOwner? ReleaseAbandoned(string directory) => ReleaseIfAbandoned(OwnerFile(directory));

    /// <summary>The run that owns <paramref name="directory"/>, or <see langword="null"/> when none does.</summary>
    /// <param name="directory">The directory.</param>
    public LogOwner? Owner(string directory) => Read(OwnerFile(directory));

    /// <summary>
    /// Who owns <paramref name="directory"/> now, by its owner file: what a <c>--force-lock</c> given to a command that begins
    /// now takes of it (<see cref="LockForcing"/>). None where nobody does, or where that cannot be read, which the claim says.
    /// </summary>
    /// <param name="directory">The directory.</param>
    internal IEnumerable<(string File, LogOwner Owner)> Stood(string directory) => StoodIn([OwnerFile(directory)]);

    /// <summary>
    /// Who owns <paramref name="directory"/> and each directory beside it now, as <see cref="Stood"/> tells one. Where they
    /// cannot be listed that is said and none is told: whose they are is not known, so none is taken, and a claim another run
    /// holds is refused as without the option. Where the directory they stand in is not there, nobody owns any.
    /// </summary>
    /// <param name="directory">A directory a claim may be taken of, there or not.</param>
    internal IEnumerable<(string File, LogOwner Owner)> StoodBeside(string directory)
    {
        var within = Path.GetDirectoryName(OwnerFile(directory))!;

        try
        {
            return StoodIn([.. _fileSystem.EnumerateFiles(within, recursive: false)
                .Where(file => file.EndsWith(_terms.OwnerSuffix, StringComparison.OrdinalIgnoreCase))
                .Select(Path.GetFullPath)]);
        }
        catch (DirectoryNotFoundException)
        {
            return [];
        }
        catch (Exception ex) when (KnownCauses.FileFailureOrUntoldPlace(ex))
        {
            _output.Warn(
                _terms.CommandName,
                $"'{within}' could not be listed: {ReportText.Sentence(ex.Message)} Nothing another run claimed there is taken by --force-lock.");
            return [];
        }
    }

    private List<(string File, LogOwner Owner)> StoodIn(IReadOnlyList<string> files)
    {
        var stood = new List<(string File, LogOwner Owner)>();

        foreach (var file in files)
        {
            try
            {
                if (Read(file) is { } owner)
                {
                    stood.Add((file, owner));
                }
            }
            catch (HarnessException ex) when (KnownCauses.Answerable(ex))
            {
                // Whose it is cannot be told, so it is never taken: the claim that needs it says so.
            }
        }

        return stood;
    }

    /// <summary>Whether <paramref name="owner"/>'s process still stands, as a claim it holds is judged.</summary>
    /// <param name="owner">The owner.</param>
    public bool Stands(LogOwner owner)
    {
        ArgumentNullException.ThrowIfNull(owner);

        return _identity.Stands(owner);
    }

    /// <summary>
    /// The owner <paramref name="file"/> records, released and said where it is a run on this machine that has ended;
    /// <see langword="null"/> otherwise, and where it could not be judged, which is said.
    /// </summary>
    private LogOwner? ReleaseIfAbandoned(string file)
    {
        try
        {
            return MachineWideFile.Update(_fileSystem, file, MachineWideFile.Window, afterwards => Abandoned(file, afterwards), giveBack: null);
        }
        catch (Exception ex) when (KnownCauses.Answerable(ex) || KnownCauses.FileFailureOrUntoldPlace(ex))
        {
            // Unreadable - a damaged claim refused (13), or one the disk would not give - or its mutex could not be opened;
            // another process's update of it is waited for as long as that process holds it, never refused for the wait.
            // Said once the file is let go, as everything said here is.
            _output.Warn(
                _terms.CommandName,
                $"Whether the run that claimed '{file[..^_terms.OwnerSuffix.Length]}' was abandoned could not be judged, so its claim is left as it is: {ReportText.Sentence(ex.Message)}");
            return null;
        }
    }

    /// <summary>
    /// The owner <paramref name="file"/> records, released and said once the file is let go, where it is a run on this
    /// machine that has ended; <see langword="null"/>, and nothing done, otherwise.
    /// </summary>
    private LogOwner? Abandoned(string file, Action<Action> afterwards)
    {
        // A holder on another machine stands, since nothing here can ask that machine; one on this machine, this run
        // among them, while its process runs.
        if (Read(file) is not { } owner || _identity.Stands(owner))
        {
            return null;
        }

        var directory = file[..^_terms.OwnerSuffix.Length];
        var held = _fileSystem.IsDirectoryOrUnlooked(directory) ? _terms.Held(directory) : $"'{directory}', which is gone";
        var holder = ProcessHolders.Describe(owner.ProcessId, owner.RunId, owner.TakenUtc);
        var abandoned = $"An earlier run was abandoned: {holder}, is no longer running, and never gave up {held} - "
            + "most likely it was killed, or stopped with its machine, before it finished, unless it said as it ended that its "
            + $"claim could not be given up - {_terms.Abandoned}";

        try
        {
            Remove(file);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            afterwards(() => _output.Warn(_terms.CommandName, $"{abandoned} Its owner file '{file}' could not be removed: {ReportText.Sentence(ex.Message)}"));
            return owner;
        }

        afterwards(() => _output.Warn(_terms.CommandName, $"{abandoned} Its claim is released."));
        return owner;
    }

    /// <summary>
    /// Removes the owner file <paramref name="file"/>, then the file beside it that tells its owner's system
    /// (<see cref="RecordedSystems"/>): the one removal of an owner file, so neither is left without the other.
    /// </summary>
    /// <param name="file">The owner file.</param>
    public void Remove(string file)
    {
        _fileSystem.DeleteFile(file);
        RecordedSystems.Remove(_fileSystem, file);
    }

    /// <summary>Does <paramref name="write"/>, and refuses, naming the owner file, when it could not be done.</summary>
    private void Written(string file, Action write) => MachineWideFile.Written($"{_terms.OwnerFile} '{file}'", _terms.Unwritten, write);

    /// <summary>
    /// Whether <paramref name="owner"/> is <paramref name="runId"/>'s claim by this very process
    /// (<see cref="ProcessHolders.IsThisProcess(IProcessIdentity, IRecordedProcess)"/>): one of that run by an ended process
    /// whose id this one now has is never read as this one's.
    /// </summary>
    private bool Mine(LogOwner owner, RunId runId)
        => string.Equals(owner.RunId, runId.Value, StringComparison.Ordinal) && _identity.IsThisProcess(owner);

    /// <summary>
    /// The owner <paramref name="file"/> records, by every state file's rules: an owner file that cannot be read says a
    /// run claimed this directory and nothing more, so the claim is never granted - ended in the code of a file failure the
    /// harness met where the disk would not give it, refused where it does not read as this build's JSON - never read as
    /// free, the one reading that lets two runs work in one directory. Its owner's system is read from the file beside it
    /// (<see cref="RecordedSystems"/>), refused alike where that cannot be read.
    /// </summary>
    private LogOwner? Read(string file)
    {
        if (MachineWideFile.Read<LogOwner>(_fileSystem, file, Unreadable(file), _terms.Unreadable) is not { } owner)
        {
            return null;
        }

        return RecordedSystems.Read(_fileSystem, file, BesideUnreadable(file)).Of(owner) is { } system
            ? owner with { System = system }
            : owner;
    }

    /// <summary>The refusal of <paramref name="file"/> - an owner file or the one beside it - where it cannot be read; what to do about one that does not read is said after it, by the reader.</summary>
    private Func<Exception, string> Unreadable(string file)
        => ex => $"{_terms.OwnerFile} '{file}' could not be read: {ReportText.Sentence(ex.Message)}";

    /// <summary>
    /// The refusal of the file beside the owner file <paramref name="file"/> that tells its owner's system, where it cannot be
    /// read: named itself, as the file beside it, never as the owner file; what removing it does is said after it.
    /// </summary>
    private Func<Exception, string> BesideUnreadable(string file)
        => ex => $"The file beside {char.ToLowerInvariant(_terms.OwnerFile[0])}{_terms.OwnerFile[1..]} '{file}' that tells the system of its owner, "
            + $"'{RecordedSystems.FileOf(file)}', could not be read: {ReportText.Sentence(ex.Message)}";
}
