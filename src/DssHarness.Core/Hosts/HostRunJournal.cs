using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Json;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;

namespace DssHarness.Core.Hosts;

/// <summary>
/// Where a host keeps a held run (<see cref="HostAgentRequest.HoldSeconds"/>) for as long as the machine that asked may
/// come back for it: the request, the keeper that serves it, both of its streams and its input, line by line, and how it
/// ended - one directory a run, under this user's own (<c>host-runs/&lt;nonce&gt;</c>). The one owner of that layout.
/// </summary>
/// <remarks>
/// <para>
/// The keeper writes the run's streams (<see cref="OutputFile"/>, <see cref="ErrorFile"/>) and reads its input
/// (<see cref="InputFile"/>); each agent that relays the run reads the streams from the place the machine that asked had
/// come to, and appends what that machine writes - its beat, its answers, its stop - to the input. A line is whole in the
/// journal only once its end is: a reader takes no part of a line still being written. Agents serving runs that are not
/// held record only that they serve one (<see cref="ServedFile"/>), so a later request can wait for one whose machine has gone.
/// </para>
/// <para>
/// The journal is every build's on the host account, so what any agent decides of a run by its records - the keeper's,
/// the agent's, the end, and the request's hold, copy, leg, room and asker - is read field by field, each alone
/// (<see cref="Fields"/>), whatever else a build wrote beside it: a record another build wrote is judged by these as any
/// other, and only a field that cannot be read even alone leaves untold what turns on it. The keeper alone reads its run's
/// request whole (<see cref="Request"/>), to run it: a keeper is the build of the agent that began its journal.
/// </para>
/// <para>
/// Only this protocol's builds make journals - no released build of this tool keeps a held run, 0.7.2 the last before it
/// - and each makes one whole before it is seen under its run's nonce (<see cref="Made"/>): the sweep meets no journal a
/// build is still making another way, so one naming no run is a remnant (<see cref="NamesNoRun"/>), never one being begun.
/// </para>
/// </remarks>
/// <param name="fileSystem">Reads and writes the journal.</param>
/// <param name="root">The directory every run's journal is kept under, named when first needed.</param>
public sealed class HostRunJournal(IFileSystem fileSystem, Func<string> root)
{
    /// <summary>The directory under this user's own that holds every run's journal.</summary>
    public const string DirectoryName = "host-runs";

    /// <summary>The request, as the agent that started the run read it (<see cref="Request"/>).</summary>
    private const string RequestFile = "request.json";

    /// <summary>
    /// The keeper serving the run: its process, what tells it from a later one, and the boot it began on (<see cref="Keeper"/>)
    /// - written by that keeper alone, of itself (<see cref="RecordKeeper"/>).
    /// </summary>
    private const string KeeperFile = "keeper.json";

    /// <summary>The run's standard output, line by line.</summary>
    public const string OutputFile = "out.log";

    /// <summary>The run's standard error, line by line: its completion line last.</summary>
    public const string ErrorFile = "err.log";

    /// <summary>What the machine that asked wrote on the input it holds open, and the relays' own lines, line by line.</summary>
    public const string InputFile = "input.log";

    /// <summary>How the run ended, where the keeper could say: stopped with nobody to read its end, or failed as a defect (<see cref="End"/>).</summary>
    private const string EndFile = "end.json";

    /// <summary>
    /// The agent serving a run that is not held while it serves it, or that began a held run's journal - and, for a held run,
    /// the keeper it starts: that it starts it, before the keeper's process is started, and the keeper it started once it is
    /// (<see cref="RecordStart"/>) - written by that agent alone, as it begins the journal and as it starts the keeper, and
    /// kept for as long as the journal is (<see cref="Served"/>).
    /// </summary>
    private const string ServedFile = "served.json";

    /// <summary>What a journal being begun is named with, after its run's nonce and the agent making it (<see cref="BegunBy"/>).</summary>
    private const string BegunSuffix = ".begun";

    private readonly IFileSystem _fileSystem = fileSystem ?? throw new ArgumentNullException(nameof(fileSystem));
    private readonly Lazy<string> _root = new(root ?? throw new ArgumentNullException(nameof(root)));

    /// <summary>This user's own directory of journals: under the directory the tool keeps for this user.</summary>
    /// <exception cref="DirectoryNotFoundException">No directory of this user's own could be named.</exception>
    public static string DefaultRoot() => Path.Combine(UserState.Directory, DirectoryName);

    /// <summary>The directory every run's journal is kept under.</summary>
    public string Root => _root.Value;

    /// <summary>The directory of the run <paramref name="nonce"/> names.</summary>
    /// <param name="nonce">The run's nonce: letters, digits, <c>-</c> and <c>_</c> alone, so it names one directory and no other.</param>
    /// <exception cref="ArgumentException"><paramref name="nonce"/> holds anything else.</exception>
    public string DirectoryOf(string nonce)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(nonce);

        if (!IsNonce(nonce))
        {
            throw new ArgumentException($"'{nonce}' is no nonce a run's journal is kept under: it holds more than letters, digits, '-' and '_'", nameof(nonce));
        }

        return Path.Combine(Root, nonce);
    }

    /// <summary>Whether <paramref name="nonce"/> names a run's journal: letters, digits, <c>-</c> and <c>_</c> alone, one at least.</summary>
    /// <param name="nonce">What is asked about.</param>
    public static bool IsNonce([System.Diagnostics.CodeAnalysis.NotNullWhen(true)] string? nonce)
        => !string.IsNullOrEmpty(nonce) && nonce.All(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '_');

    /// <summary>
    /// Begins the record of an agent serving a run that is not held - its directory, and who serves it - whole or not at all
    /// (<see cref="Made"/>).
    /// </summary>
    /// <param name="nonce">The run's nonce.</param>
    /// <param name="served">The agent serving it, this process.</param>
    /// <param name="cancellationToken">Ends each wait for a holder as it is made - of its records' put in place and of its move into place (<see cref="Made"/>).</param>
    /// <exception cref="IOException">It could not be made, or a journal of the run is kept already; nothing of it is under its name.</exception>
    /// <exception cref="UnauthorizedAccessException">It could not be made; nothing of it is under its name.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> ended it; nothing of it is under its name.</exception>
    public void BeginServed(string nonce, HostRunProcess served, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(served);

        Made(nonce, served, _ => { }, cancellationToken);
    }

    /// <summary>
    /// The request a run's journal was begun with, read whole, as its keeper runs it: read, not there, or there and unreadable
    /// (<see cref="HostRunRecord{T}"/>) - one this build does not read whole among those. What any other agent decides by is
    /// read alone (<see cref="Requested"/>, <see cref="Hold"/>).
    /// </summary>
    /// <param name="nonce">The run's nonce.</param>
    public HostRunRecord<HostAgentRequest> Request(string nonce) => Read<HostAgentRequest>(nonce, RequestFile);

    /// <summary>
    /// What every build reads of the request a run's journal was begun with (<see cref="HostRunRequested"/>): the copy it
    /// runs in, its leg, its room and who asked it, each read alone (<see cref="Fields"/>), so a request another build wrote
    /// is judged by these as any other - read, each field read or not written or unreadable; not there, where the journal
    /// holds no request; or there and no record at all, with why.
    /// </summary>
    /// <param name="nonce">The run's nonce.</param>
    public HostRunRecord<HostRunRequested> Requested(string nonce)
        => ReadFields(nonce, RequestFile, request => new HostRunRequested(
            request.Alone(field => field.Text(nameof(HostAgentRequest.Directory))),
            request.Alone(field => field.Texts(nameof(HostAgentRequest.Arguments)) is { } arguments ? HostRunRequested.LegOf(arguments) : null),
            request.Alone(field => field.Text(nameof(HostAgentRequest.Room))),
            request.Alone(field => field.Within(nameof(HostAgentRequest.Asker)) is { } asker
                ? new HostRunAsker(
                    asker.Named(nameof(HostRunAsker.Machine)),
                    asker.Whole(nameof(HostRunAsker.ProcessId)),
                    asker.Text(nameof(HostRunAsker.Stamp)),
                    asker.Text(nameof(HostRunAsker.System)))
                : null)));

    /// <summary>
    /// The keeper serving a held run, as recorded - its process, stamp and boot each read alone (<see cref="Fields"/>),
    /// whatever else a build wrote beside them: read, none recorded, or recorded and unreadable even so
    /// (<see cref="HostRunRecord{T}"/>).
    /// </summary>
    /// <param name="nonce">The run's nonce.</param>
    public HostRunRecord<HostRunProcess> Keeper(string nonce) => ReadFields(nonce, KeeperFile, ProcessOf);

    /// <summary>
    /// Records the keeper serving a held run, whole or not at all - written by that keeper alone, of itself, as it takes its
    /// run up, so the file has one writer: the agent that started it records what it knows of it in its own record
    /// (<see cref="RecordStart"/>). Never into a journal made again: one removed before the keeper takes it up stays removed,
    /// and the record fails.
    /// </summary>
    /// <param name="nonce">The run's nonce.</param>
    /// <param name="keeper">The keeper, this process.</param>
    /// <exception cref="IOException">It could not be written: the journal is gone, or refused it.</exception>
    /// <exception cref="UnauthorizedAccessException">It could not be written.</exception>
    public void RecordKeeper(string nonce, HostRunProcess keeper)
    {
        ArgumentNullException.ThrowIfNull(keeper);

        Record(nonce, KeeperFile, keeper);
    }

    /// <summary>
    /// How a held run ended, where its keeper could say - its defect, and whether it came after the run's report, each read
    /// alone (<see cref="Fields"/>), whatever else a build wrote beside it: read, nothing said, or said and unreadable even so (<see cref="HostRunRecord{T}"/>) - which is never
    /// taken for nothing said.
    /// </summary>
    /// <param name="nonce">The run's nonce.</param>
    public HostRunRecord<HostRunEnd> End(string nonce)
        => ReadFields(nonce, EndFile, end => HostRunEnd.Read(end.Text(nameof(HostRunEnd.Crash)), end.Flag(nameof(HostRunEnd.AfterItsReport))));

    /// <summary>
    /// Records how a held run ended, whole or not at all, into the run's journal where one is kept: never beginning one, nor
    /// making one removed again, so an end recorded for a run this host does not keep - a keeper asked for one, or one whose
    /// journal went before its end - is recorded nowhere. A journal being removed as the end is written may be left holding
    /// the end alone, naming no run (<see cref="NamesNoRun"/>), which the sweep removes.
    /// </summary>
    /// <param name="nonce">The run's nonce.</param>
    /// <param name="end">How it ended.</param>
    /// <exception cref="IOException">The journal is kept, and refused the record.</exception>
    /// <exception cref="UnauthorizedAccessException">The journal is kept, and refused the record.</exception>
    public void RecordEnd(string nonce, HostRunEnd end)
    {
        ArgumentNullException.ThrowIfNull(end);

        try
        {
            Record(nonce, EndFile, end);
        }
        catch (Exception ex) when (ex is DirectoryNotFoundException or FileNotFoundException)
        {
            // No journal of the run is kept - none ever, or it went: nothing records the end.
        }
    }

    /// <summary>
    /// Whether <paramref name="nonce"/>'s journal holds nothing that names a run - no request, no keeper, no agent serving or
    /// preparing one: what is left where a journal was removed only in part (<see cref="Remove"/>), or as its end was
    /// recorded (<see cref="RecordEnd"/>), which no run is kept by - every journal being seen whole, with what names its
    /// run, from the moment it is under its name (<see cref="Made"/>). Told by the files being there, read or not, so a
    /// journal whose records cannot be read is never taken for one.
    /// </summary>
    /// <param name="nonce">The run's nonce.</param>
    public bool NamesNoRun(string nonce)
        => !_fileSystem.IsFileOrUnlooked(PathOf(nonce, RequestFile))
            && !_fileSystem.IsFileOrUnlooked(PathOf(nonce, KeeperFile))
            && !_fileSystem.IsFileOrUnlooked(PathOf(nonce, ServedFile));

    /// <summary>
    /// The agent serving a run that is not held, or that began a held one, as it recorded itself - its process, stamp and boot
    /// each read alone (<see cref="ProcessOf"/>), whatever else a build wrote beside them: read, none recorded, or recorded and
    /// unreadable even so (<see cref="HostRunRecord{T}"/>) - and the keeper it starts, as it recorded it
    /// (<see cref="RecordStart"/>), read alone too (<see cref="HostRunServed.Keeper"/>).
    /// </summary>
    /// <param name="nonce">The run's nonce.</param>
    public HostRunRecord<HostRunServed> Served(string nonce)
        => ReadFields(nonce, ServedFile, served => new HostRunServed(
            ProcessOf(served),
            served.Alone(field => field.Within(nameof(HostRunServed.Keeper)) is { } keeper
                ? new HostRunKeeperStart(keeper.Writes(nameof(HostRunProcess.ProcessId)) ? ProcessOf(keeper) : null)
                : null)));

    /// <summary>
    /// Records, in the record of the agent that began a held run's journal (<see cref="ServedFile"/>) - written by that agent
    /// alone, whole or not at all - the keeper it starts: that it starts one, <paramref name="keeper"/> none, written before
    /// the keeper's process is started, so no reader takes the run for one whose keeper cannot come to run; and the keeper
    /// it started, once its process is, so every reader judges that process until the keeper records itself
    /// (<see cref="RecordKeeper"/>). Never into a journal made again: one removed stays removed, and the record fails.
    /// </summary>
    /// <param name="nonce">The run's nonce.</param>
    /// <param name="agent">The agent that began the journal, this process, as it recorded itself (<see cref="Begin"/>).</param>
    /// <param name="keeper">The keeper it started; <see langword="null"/> while it starts it.</param>
    /// <exception cref="IOException">It could not be written: the journal is gone, or refused it.</exception>
    /// <exception cref="UnauthorizedAccessException">It could not be written.</exception>
    public void RecordStart(string nonce, HostRunProcess agent, HostRunProcess? keeper)
    {
        ArgumentNullException.ThrowIfNull(agent);

        Record(nonce, ServedFile, new ServedWritten(agent.ProcessId, agent.Stamp, agent.Boot, new KeeperWritten(keeper?.ProcessId, keeper?.Stamp, keeper?.Boot)));
    }

    /// <summary>
    /// A process as a record of the journal names it (<see cref="HostRunProcess"/>) - its id, stamp and boot each read alone
    /// (<see cref="Fields"/>): the one reading of a keeper's record and an agent's alike.
    /// </summary>
    private static HostRunProcess ProcessOf(Fields record)
        => new(record.Whole(nameof(HostRunProcess.ProcessId)), record.Text(nameof(HostRunProcess.Stamp)), record.Text(nameof(HostRunProcess.Boot)));

    /// <summary>Whether a journal of <paramref name="nonce"/>'s run is kept.</summary>
    /// <param name="nonce">The run's nonce.</param>
    public bool Holds(string nonce) => _fileSystem.IsDirectoryOrUnlooked(DirectoryOf(nonce));

    /// <summary>
    /// The nonce of every run a journal is kept of: each directory named as a nonce alone (<see cref="IsNonce"/>), so a
    /// journal still being begun (<see cref="Begun"/>) is never one.
    /// </summary>
    public IReadOnlyList<string> Nonces() => [.. Listed().Where(IsNonce)];

    /// <summary>
    /// Every journal still being begun, or left so by an agent that could not finish it (<see cref="Made"/>): never a run's,
    /// which no reader takes it for, and removed by the sweep once the agent that made it has ended.
    /// </summary>
    public IReadOnlyList<HostRunBegun> Begun() => [.. Listed().Select(BegunOf).OfType<HostRunBegun>()];

    /// <summary>
    /// Begins the journal of a held run whole or not at all (<see cref="Made"/>): the agent preparing it, its request, and its
    /// streams and input, empty - so no journal of a run is ever seen without its request, nor without the agent preparing it.
    /// </summary>
    /// <param name="nonce">The run's nonce.</param>
    /// <param name="request">The run's request.</param>
    /// <param name="preparing">The agent preparing it, this process.</param>
    /// <param name="cancellationToken">Ends each wait for a holder as it is made - of its records' put in place and of its move into place (<see cref="Made"/>).</param>
    /// <exception cref="IOException">It could not be made, or a journal of the run is kept already; nothing of it is under its name.</exception>
    /// <exception cref="UnauthorizedAccessException">It could not be made; nothing of it is under its name.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> ended it; nothing of it is under its name.</exception>
    public void Begin(string nonce, HostAgentRequest request, HostRunProcess preparing, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(preparing);

        Made(
            nonce,
            preparing,
            begun =>
            {
                Write(begun, RequestFile, request, cancellationToken);

                foreach (var file in (string[])[OutputFile, ErrorFile, InputFile])
                {
                    using var _ = _fileSystem.OpenForAppend(Path.Combine(begun, file));
                }
            },
            cancellationToken);
    }

    /// <summary>
    /// The journal of <paramref name="nonce"/>'s run as <paramref name="maker"/> begins it, before it is moved into place
    /// (<see cref="Made"/>): named after the nonce and the agent making it whole - its process id, stamp and boot, each
    /// written as <see cref="Escaped"/> writes it - each after a dot, then <see cref="BegunSuffix"/>. A name no nonce is, so
    /// no reader nor the sweep takes it for a run's; and one that names its maker as a keeper's record names a keeper, so the
    /// sweep tells that agent from a later process given its id, or one of another boot (<see cref="Begun"/>).
    /// </summary>
    /// <param name="nonce">The run's nonce.</param>
    /// <param name="maker">The agent making it.</param>
    /// <exception cref="ArgumentException"><paramref name="nonce"/> is no nonce (<see cref="DirectoryOf"/>).</exception>
    public HostRunBegun BegunBy(string nonce, HostRunProcess maker)
    {
        ArgumentNullException.ThrowIfNull(maker);

        return new(
            nonce,
            maker,
            DirectoryOf(nonce) + string.Create(CultureInfo.InvariantCulture, $".{maker.ProcessId}.{Escaped(maker.Stamp)}.{Escaped(maker.Boot)}{BegunSuffix}"));
    }

    /// <summary>
    /// Removes a journal being begun, where it is there: one its agent could not finish, or one the sweep found its agent
    /// ended under.
    /// </summary>
    /// <param name="begun">The journal begun.</param>
    /// <exception cref="IOException">It could not be removed whole; what was removed before stays removed.</exception>
    /// <exception cref="UnauthorizedAccessException">It could not be removed whole; what was removed before stays removed.</exception>
    public void RemoveBegun(HostRunBegun begun)
    {
        ArgumentNullException.ThrowIfNull(begun);

        if (_fileSystem.StandsAtNameOrUnlooked(begun.Directory))
        {
            _fileSystem.DeleteDirectory(begun.Directory);
        }
    }

    /// <summary>
    /// Makes <paramref name="nonce"/>'s journal whole before it can be seen under its name - the one making of a journal:
    /// under a name no reader, and no sweep, takes for a run's (<see cref="BegunBy"/>), the agent making it recorded first
    /// (<see cref="ServedFile"/>), then what <paramref name="fill"/> writes there, then moved into place at once - so a
    /// journal is seen whole or not at all, never without what names its run. One left under that name - by this very
    /// agent, whose earlier making of it failed and could not be removed - is removed first. Where it cannot be made, or a
    /// stop ends a wait for a holder - a record's put in place, or its move - what was made of it stays under
    /// that name, for the caller to remove, or the sweep once its agent has ended (<see cref="RemoveBegun"/>); where a
    /// journal of the run is kept already the move is refused, and nothing is replaced.
    /// </summary>
    /// <param name="nonce">The run's nonce.</param>
    /// <param name="maker">The agent making it, this process.</param>
    /// <param name="fill">Writes the rest of the journal into the directory it is begun in.</param>
    /// <param name="cancellationToken">Ends each wait for a holder: of a record's put in place, and of the move into place.</param>
    private void Made(string nonce, HostRunProcess maker, Action<string> fill, CancellationToken cancellationToken)
    {
        var whole = DirectoryOf(nonce);
        var begun = BegunBy(nonce, maker).Directory;

        if (_fileSystem.StandsAtNameOrUnlooked(begun))
        {
            _fileSystem.DeleteDirectory(begun);
        }

        _fileSystem.CreateDirectory(begun);
        Write(begun, ServedFile, maker, cancellationToken);
        fill(begun);

        // Waited for here, as every record of the journal is written (Write): the journal is written in order, each step
        // waiting out a holder before the next; a stop ends each wait.
        _fileSystem.MoveDirectoryAsync(begun, whole, cancellationToken).GetAwaiter().GetResult();
    }

    /// <summary>The names of every directory under <see cref="Root"/>: each journal's, and each being begun.</summary>
    private IEnumerable<string> Listed()
        => _fileSystem.IsDirectoryOrUnlooked(Root) ? _fileSystem.EnumerateDirectories(Root).Select(Path.GetFileName).OfType<string>() : [];

    /// <summary>
    /// The journal being begun that <paramref name="name"/> names (<see cref="BegunBy"/>); <see langword="null"/> for any
    /// other name.
    /// </summary>
    private HostRunBegun? BegunOf(string name)
    {
        if (!name.EndsWith(BegunSuffix, StringComparison.Ordinal))
        {
            return null;
        }

        var parts = name[..^BegunSuffix.Length].Split('.');

        return parts.Length == 4
            && IsNonce(parts[0])
            && int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var processId)
            && Unescaped(parts[2], out var stamp)
            && Unescaped(parts[3], out var boot)
                ? new HostRunBegun(parts[0], new HostRunProcess(processId, stamp, boot), Path.Combine(Root, name))
                : null;
    }

    /// <summary>
    /// <paramref name="text"/> as a part of a name a directory may carry on every system: each letter and digit of ASCII, and
    /// <c>-</c>, as it is; every other byte of its UTF-8 as <c>_</c> and two upper-case hex digits - a dot among them, so no
    /// part holds the dot the parts are parted by. None, where there is no text, or none.
    /// </summary>
    private static string Escaped(string? text)
    {
        var escaped = new StringBuilder();

        foreach (var octet in Encoding.UTF8.GetBytes(text ?? string.Empty))
        {
            if (char.IsAsciiLetterOrDigit((char)octet) || octet == (byte)'-')
            {
                escaped.Append((char)octet);
            }
            else
            {
                escaped.Append(CultureInfo.InvariantCulture, $"_{octet:X2}");
            }
        }

        return escaped.ToString();
    }

    /// <summary>
    /// The text <paramref name="part"/> names, as <see cref="Escaped"/> wrote it - <see langword="null"/> for none: whether it
    /// is a part so written.
    /// </summary>
    private static bool Unescaped(string part, out string? text)
    {
        text = null;
        var octets = new List<byte>();

        for (var at = 0; at < part.Length; at++)
        {
            if (part[at] == '_')
            {
                if (at + 2 >= part.Length
                    || !byte.TryParse(part.AsSpan(at + 1, 2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var octet))
                {
                    return false;
                }

                octets.Add(octet);
                at += 2;
            }
            else if (char.IsAsciiLetterOrDigit(part[at]) || part[at] == '-')
            {
                octets.Add((byte)part[at]);
            }
            else
            {
                return false;
            }
        }

        text = octets.Count == 0 ? null : Encoding.UTF8.GetString([.. octets]);
        return true;
    }

    /// <summary>The path of <paramref name="file"/> in <paramref name="nonce"/>'s journal.</summary>
    /// <param name="nonce">The run's nonce.</param>
    /// <param name="file">One of the journal's files.</param>
    public string PathOf(string nonce, string file) => Path.Combine(DirectoryOf(nonce), file);

    /// <summary>
    /// Writes <paramref name="value"/> as <paramref name="file"/> of the journal, whole or not at all: what a keeper, a start
    /// or an end records of the run, which no stop reaches - it says how the run stands, whatever stopped it.
    /// </summary>
    private void Record<T>(string nonce, string file, T value) => Write(DirectoryOf(nonce), file, value, CancellationToken.None);

    /// <summary>
    /// Writes <paramref name="value"/> as <paramref name="file"/> of <paramref name="directory"/>, whole or not at all, into
    /// the directory as it stands (<see cref="IFileSystem.WriteAtomicIntoExisting"/>): every record of a journal is written so,
    /// so nothing written late - a keeper taking its run up, an end, an agent's record - makes a journal removed again.
    /// <paramref name="cancellationToken"/> ends its put in place's wait on a holder.
    /// </summary>
    private void Write<T>(string directory, string file, T value, CancellationToken cancellationToken)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(value, HostAgentProtocol.JsonOptions);

        // On the disk before it is in its place (WholeFiles.WriteOnDisk): a power loss leaves no journal of zeros.
        _fileSystem.WriteAtomicIntoExisting(
            Path.Combine(directory, file),
            stream =>
            {
                stream.Write(bytes);
                _fileSystem.PutOnDisk(stream);
            },
            cancellationToken);
    }

    /// <summary>The record of the agent that began a held run's journal, as it records the keeper it starts (<see cref="RecordStart"/>).</summary>
    /// <param name="ProcessId">The agent's process.</param>
    /// <param name="Stamp">What tells the agent from a later process given its id.</param>
    /// <param name="Boot">The boot the agent began on.</param>
    /// <param name="Keeper">The keeper it starts.</param>
    private sealed record ServedWritten(int ProcessId, string? Stamp, string? Boot, KeeperWritten Keeper);

    /// <summary>
    /// The keeper the agent starts, as its record carries it: its process, stamp and boot once it is started; nothing - an
    /// object with no member - while it starts it.
    /// </summary>
    /// <param name="ProcessId">The keeper's process; <see langword="null"/> while it is started.</param>
    /// <param name="Stamp">What tells it from a later process given its id.</param>
    /// <param name="Boot">The boot it began on.</param>
    private sealed record KeeperWritten(int? ProcessId, string? Stamp, string? Boot);

    /// <summary>
    /// The hold <paramref name="nonce"/>'s request names (<see cref="HostAgentRequest.HoldSeconds"/>), read alone
    /// (<see cref="Fields"/>) - whatever else of the request this build reads, so a request another build wrote still tells
    /// how long its machine may come back for the run: read; not there, where the journal holds no request; or there and
    /// unreadable, with why.
    /// </summary>
    /// <param name="nonce">The run's nonce.</param>
    public HostRunRecord<HostRunHold> Hold(string nonce)
        => ReadFields(nonce, RequestFile, request => new HostRunHold(request.Whole(nameof(HostAgentRequest.HoldSeconds))));

    /// <summary>What <paramref name="file"/> of the journal holds, read whole as its record (<see cref="Read{T}(string, string, Func{Stream, string, HostRunRecord{T}})"/>).</summary>
    private HostRunRecord<T> Read<T>(string nonce, string file)
        where T : class
        => Read<T>(nonce, file, (stream, path) => JsonSerializer.Deserialize<T>(stream, HostAgentProtocol.JsonOptions) is { } value
            ? new HostRunRecord<T>.Read(value)
            : new HostRunRecord<T>.Unreadable($"'{path}' holds null, no record"));

    /// <summary>
    /// What <paramref name="file"/> of the journal holds, as <paramref name="read"/> makes it of the record's fields, each read
    /// alone (<see cref="Fields"/>): read; not there; or there and unreadable - no record, or a field <paramref name="read"/>
    /// takes that cannot be read even alone - with why.
    /// </summary>
    private HostRunRecord<T> ReadFields<T>(string nonce, string file, Func<Fields, T> read)
        where T : class
        => Read<T>(nonce, file, (stream, path) =>
        {
            var document = JsonDepth.ParseDocument(stream, JsonDepth.Document);
            var record = document.RootElement;

            if (record.ValueKind != JsonValueKind.Object)
            {
                return new HostRunRecord<T>.Unreadable($"'{path}' holds {Fields.Kind(record)}, where a record is read");
            }

            try
            {
                return new HostRunRecord<T>.Read(read(new Fields(record, path, string.Empty)));
            }
            catch (UnreadFieldException ex)
            {
                return new HostRunRecord<T>.Unreadable(ex.Message);
            }
        });

    /// <summary>
    /// What <paramref name="file"/> of the journal holds, as <paramref name="read"/> reads it from the file and its path:
    /// read; not there - removed meanwhile among it; or there and unreadable - held by another process, refused, or no record
    /// of its kind - with why, which is never taken for not there.
    /// </summary>
    private HostRunRecord<T> Read<T>(string nonce, string file, Func<Stream, string, HostRunRecord<T>> read)
        where T : class
    {
        var path = PathOf(nonce, file);

        if (!_fileSystem.IsFileOrUnlooked(path))
        {
            return new HostRunRecord<T>.Absent();
        }

        try
        {
            using var stream = _fileSystem.OpenRead(path);

            return read(stream, path);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return new HostRunRecord<T>.Absent();
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return new HostRunRecord<T>.Unreadable(ex.Message.TrimEnd('.'));
        }
        catch (JsonException ex)
        {
            return new HostRunRecord<T>.Unreadable($"'{path}' is no record this build reads: {JsonRefusal.Said(ex).TrimEnd('.')}");
        }
    }

    /// <summary>
    /// Appends <paramref name="line"/> to <paramref name="file"/> of the journal, whole: taken again while another relay
    /// holds the file for a line of its own, which it lets go as soon as the line is written.
    /// </summary>
    /// <param name="nonce">The run's nonce.</param>
    /// <param name="file">The file.</param>
    /// <param name="line">The line, without its end.</param>
    /// <param name="pause">How the wait for the other writer passes.</param>
    /// <param name="cancellationToken">Stops the wait.</param>
    public async Task AppendAsync(string nonce, string file, string line, Func<TimeSpan, CancellationToken, Task> pause, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(line);
        ArgumentNullException.ThrowIfNull(pause);

        var bytes = Encoding.UTF8.GetBytes(line + "\n");

        while (true)
        {
            try
            {
                using var appended = _fileSystem.OpenForAppend(PathOf(nonce, file));
                appended.AppendFlushed(bytes);
                return;
            }
            catch (AppendFileHeldException)
            {
                await pause(Waiting.Waits.LooksAgainEvery, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// A writer of <paramref name="file"/> of the journal for the keeper, its one writer for as long as it runs: each line
    /// appended whole once it is ended, and what is left unended when it is disposed ended then. A line is ended, too, once
    /// it holds as many characters as, framed as a relaying agent frames it, the machine that asked is handed a line in
    /// (<see cref="HostAgentProtocol.LongestFramed"/>), the rest a line of its own: relayed so, every line reaches that
    /// machine as the one framed line it counts, never in pieces it would count as several, or as none.
    /// </summary>
    /// <param name="nonce">The run's nonce.</param>
    /// <param name="file">The file.</param>
    public TextWriter Writer(string nonce, string file) => new LineWriter(_fileSystem.OpenForAppend(PathOf(nonce, file)));

    /// <summary>A reader of the whole lines of <paramref name="file"/> of the journal, past the first <paramref name="skip"/>.</summary>
    /// <param name="nonce">The run's nonce.</param>
    /// <param name="file">The file.</param>
    /// <param name="skip">How many lines are passed over first: those the reader's machine has read.</param>
    public HostRunLines Lines(string nonce, string file, long skip) => new(_fileSystem, PathOf(nonce, file), skip);

    /// <summary>Removes the journal of <paramref name="nonce"/>'s run, where it is kept.</summary>
    /// <param name="nonce">The run's nonce.</param>
    public void Remove(string nonce)
    {
        var directory = DirectoryOf(nonce);

        if (_fileSystem.StandsAtNameOrUnlooked(directory))
        {
            _fileSystem.DeleteDirectory(directory);
        }
    }

    /// <summary>When anything of <paramref name="nonce"/>'s journal was last written, as the files say it.</summary>
    /// <param name="nonce">The run's nonce.</param>
    public DateTime LastWrittenUtc(string nonce)
        => _fileSystem.EnumerateFiles(DirectoryOf(nonce), recursive: false)
            .Select(_fileSystem.LastWriteTimeUtc)
            .DefaultIfEmpty(_fileSystem.DirectoryLastWriteTimeUtc(DirectoryOf(nonce)))
            .Max();

    /// <summary>
    /// A record of the journal as every build reads it - the one reading of a journal's fields: each member taken alone, by
    /// the name the protocol's options write it under (<see cref="HostAgentProtocol.JsonOptions"/>), whatever else a build
    /// wrote beside it; a member not written, or written null, is none; and one written as nothing it is read as is said,
    /// naming the file and the member (<see cref="UnreadFieldException"/>).
    /// </summary>
    /// <param name="record">The record, an object.</param>
    /// <param name="path">The file it is read from.</param>
    /// <param name="within">What a member is named after, within the record: empty at its top, <c>asker.</c> inside its asker.</param>
    private sealed class Fields(JsonPart record, string path, string within)
    {
        /// <summary>What a record of a field's value is said as, in a why: <c>text</c>, <c>the number 5</c>, <c>a list</c>, ...</summary>
        /// <param name="value">The value.</param>
        public static string Kind(JsonPart value) => value.ValueKind switch
        {
            JsonValueKind.String => "text",
            JsonValueKind.Number => $"the number {value.GetRawText()}",
            JsonValueKind.Object => "an object",
            JsonValueKind.Array => "a list",
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            _ => "null",
        };

        /// <summary>
        /// What <paramref name="read"/> takes of the record, taken alone: read; not written - <see langword="null"/>; or
        /// unreadable, with why - so a field that cannot be read leaves untold only what turns on it.
        /// </summary>
        /// <typeparam name="T">What is taken.</typeparam>
        /// <param name="read">Takes it.</param>
        public HostRunRecord<T> Alone<T>(Func<Fields, T?> read)
            where T : class
        {
            try
            {
                return read(this) is { } value ? new HostRunRecord<T>.Read(value) : new HostRunRecord<T>.Absent();
            }
            catch (UnreadFieldException ex)
            {
                return new HostRunRecord<T>.Unreadable(ex.Message);
            }
        }

        /// <summary>The text <paramref name="property"/> is written as; <see langword="null"/> where it is not written.</summary>
        /// <param name="property">The member, as the record's type names it.</param>
        /// <exception cref="UnreadFieldException">It is written as anything else.</exception>
        public string? Text(string property)
            => Value(property, out var member) is not { } value
                ? null
                : value.ValueKind == JsonValueKind.String ? value.GetString() : throw Unread(member, value, "text");

        /// <summary>The text <paramref name="property"/> is written as, which every record of its kind names.</summary>
        /// <param name="property">The member, as the record's type names it.</param>
        /// <exception cref="UnreadFieldException">It is not written, or is written as anything else.</exception>
        public string Named(string property)
            => Text(property) ?? throw new UnreadFieldException($"'{path}' names no '{within}{MemberOf(property)}'");

        /// <summary>The whole number, 0 or more, <paramref name="property"/> is written as, which every record of its kind names.</summary>
        /// <param name="property">The member, as the record's type names it.</param>
        /// <exception cref="UnreadFieldException">It is not written, or is written as anything else.</exception>
        public int Whole(string property)
        {
            if (Value(property, out var member) is not { } value)
            {
                throw new UnreadFieldException($"'{path}' names no '{member}'");
            }

            return value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var whole) && whole >= 0
                ? whole
                : throw Unread(member, value, "a whole number, 0 or more,");
        }

        /// <summary>Whether <paramref name="property"/> is written as <c>true</c>: <see langword="false"/> where it is not written, or written <c>false</c>.</summary>
        /// <param name="property">The member, as the record's type names it.</param>
        /// <exception cref="UnreadFieldException">It is written as anything else.</exception>
        public bool Flag(string property)
            => Value(property, out var member) is { } value
                && value.ValueKind switch
                {
                    JsonValueKind.True => true,
                    JsonValueKind.False => false,
                    _ => throw Unread(member, value, "true or false"),
                };

        /// <summary>The texts <paramref name="property"/> is written as, a list; <see langword="null"/> where it is not written.</summary>
        /// <param name="property">The member, as the record's type names it.</param>
        /// <exception cref="UnreadFieldException">It, or an item of it, is written as anything else.</exception>
        public IReadOnlyList<string>? Texts(string property)
        {
            if (Value(property, out var member) is not { } value)
            {
                return null;
            }

            if (value.ValueKind != JsonValueKind.Array)
            {
                throw Unread(member, value, "a list of text");
            }

            var texts = new List<string>(value.GetArrayLength());

            foreach (var item in value.EnumerateArray())
            {
                texts.Add(item.ValueKind == JsonValueKind.String
                    ? item.GetString()!
                    : throw Unread(string.Create(CultureInfo.InvariantCulture, $"{member}[{texts.Count}]"), item, "text"));
            }

            return texts;
        }

        /// <summary>Whether <paramref name="property"/> is written, as anything but null.</summary>
        /// <param name="property">The member, as the record's type names it.</param>
        public bool Writes(string property) => Value(property, out _) is not null;

        /// <summary>The record <paramref name="property"/> is written as, its own members read as these are; <see langword="null"/> where it is not written.</summary>
        /// <param name="property">The member, as the record's type names it.</param>
        /// <exception cref="UnreadFieldException">It is written as anything but an object.</exception>
        public Fields? Within(string property)
            => Value(property, out var member) is not { } value
                ? null
                : value.ValueKind == JsonValueKind.Object ? new Fields(value, path, member + ".") : throw Unread(member, value, "an object");

        /// <summary>The name <paramref name="property"/> is written under, as the protocol's options write it.</summary>
        private static string MemberOf(string property)
            => HostAgentProtocol.JsonOptions.PropertyNamingPolicy?.ConvertName(property) ?? property;

        /// <summary>What <paramref name="property"/> is written as, and its name as a why names it; <see langword="null"/> where it is not written, or written null.</summary>
        private JsonPart? Value(string property, out string member)
        {
            var name = MemberOf(property);
            member = within + name;

            return record.TryGetProperty(name, out var value) && value.ValueKind != JsonValueKind.Null ? value : null;
        }

        /// <summary>Why <paramref name="member"/>, written as <paramref name="value"/>, cannot be read as <paramref name="what"/>.</summary>
        private UnreadFieldException Unread(string member, JsonPart value, string what)
            => new($"'{path}' holds '{member}' as {Kind(value)}, where {what} is read");
    }

    /// <summary>A field of a journal's record written as nothing it is read as, or not written where every record names it: why, as a clause says it.</summary>
    /// <param name="why">Why, naming the file and the member.</param>
    private sealed class UnreadFieldException(string why) : Exception(why);

    /// <summary>
    /// Writes whole lines to an append file: each once its end is written. Let go once, whatever ending its last line meets: the
    /// file is closed all the same, and that line never written again.
    /// </summary>
    private sealed class LineWriter(IAppendFile file) : TextWriter
    {
        private readonly StringBuilder _line = new();
        private bool _letGo;

        /// <summary>The most characters a line is written with before it is ended, worked out at the first character.</summary>
        private int? _longest;

        public override Encoding Encoding => Encoding.UTF8;

        public override void Write(char value)
        {
            if (value == '\n')
            {
                EndLine();
                return;
            }

            if (value == '\r')
            {
                return;
            }

            // Full, a line is ended before the next character - before the first of a pair where only one would fit, which
            // written apart would each become a replacement character.
            var longest = _longest ??= HostAgentProtocol.LongestFramed(Processes.ProcessRunner.LongestLineHandedOn);

            if (_line.Length > 0 && (_line.Length >= longest || (_line.Length == longest - 1 && char.IsHighSurrogate(value))))
            {
                EndLine();
            }

            _line.Append(value);
        }

        public override void Write(string? value)
        {
            foreach (var character in value ?? string.Empty)
            {
                Write(character);
            }
        }

        public override void WriteLine(string? value)
        {
            Write(value);
            EndLine();
        }

        public override void WriteLine() => EndLine();

        protected override void Dispose(bool disposing)
        {
            if (disposing && !_letGo)
            {
                _letGo = true;
                EachPart.Done(
                    () =>
                    {
                        if (_line.Length > 0)
                        {
                            EndLine();
                        }
                    },
                    file.Dispose);
            }

            base.Dispose(disposing);
        }

        private void EndLine()
        {
            file.AppendFlushed(Encoding.UTF8.GetBytes(_line.Append('\n').ToString()));
            _line.Clear();
        }
    }
}

/// <summary>
/// Reads the whole lines of one file of a held run's journal as they are appended: never a line whose end is not written
/// yet, and each line once, numbered from the file's first.
/// </summary>
/// <param name="fileSystem">Reads the file.</param>
/// <param name="path">The file.</param>
/// <param name="skip">How many of its first lines are passed over.</param>
public sealed class HostRunLines(IFileSystem fileSystem, string path, long skip)
{
    private long _offset;
    private long _skip = skip;

    /// <summary>The whole lines appended since the last call, past those passed over; none where none is whole yet.</summary>
    public IReadOnlyList<string> Next()
    {
        if (!fileSystem.IsFileOrUnlooked(path))
        {
            return [];
        }

        byte[] bytes;

        using (var stream = fileSystem.OpenRead(path))
        {
            if (stream.Length <= _offset)
            {
                return [];
            }

            stream.Seek(_offset, SeekOrigin.Begin);
            using var rest = new MemoryStream();
            stream.CopyTo(rest);
            bytes = rest.ToArray();
        }

        var whole = Array.LastIndexOf(bytes, (byte)'\n') + 1;

        if (whole == 0)
        {
            return [];
        }

        _offset += whole;
        var lines = new List<string>();

        // Cut by the one rule for a child's output, as a log this machine wrote is (LineSplitter): each line ended with a
        // line feed alone, as the journal's writer ends every line (LineWriter), so a carriage return is never its ending.
        var splitter = new LineSplitter(
            line =>
            {
                if (_skip > 0)
                {
                    _skip--;
                    return;
                }

                lines.Add(line);
            },
            carriageReturnEnds: false);

        splitter.Add(Encoding.UTF8.GetString(bytes, 0, whole));

        return lines;
    }
}

/// <summary>
/// How a record of a run's journal, or a field of one read alone (<see cref="HostRunRequested"/>), was read
/// (<see cref="HostRunJournal"/>): read; not there; or there and unreadable, with why - three answers, so a record that cannot
/// be read is never taken for one that is not there: an end that cannot be read is never "no end", nor a keeper's record that
/// cannot be read "no keeper", nor a request's copy that cannot be read "another copy".
/// </summary>
/// <typeparam name="T">The record, or the field's value.</typeparam>
public abstract record HostRunRecord<T>
    where T : class
{
    private HostRunRecord()
    {
    }

    /// <summary>Not there: never written, or removed - a field, not written or written null.</summary>
    public sealed record Absent : HostRunRecord<T>;

    /// <summary>Read.</summary>
    /// <param name="Value">What it holds.</param>
    public sealed record Read(T Value) : HostRunRecord<T>;

    /// <summary>
    /// There, and unreadable: held by another process, refused, or no record of its kind - a field, written as nothing it is
    /// read as.
    /// </summary>
    /// <param name="Why">Why, as a clause says it: no full stop.</param>
    public sealed record Unreadable(string Why) : HostRunRecord<T>;
}

/// <summary>
/// What every build reads of a held run's request (<see cref="HostRunJournal.Requested"/>) - the copy it runs in, the leg it
/// runs, where its build fills and the process that asked it - each read alone, so a request another build wrote, with
/// members this one does not read or without some it does, is judged by these as any other: each read; not written; or
/// written as nothing it is read as, with why, which leaves untold only what turns on that field.
/// </summary>
/// <param name="Directory">The copy it runs in (<see cref="HostAgentRequest.Directory"/>).</param>
/// <param name="Leg">The leg it runs, as its arguments name it (<see cref="LegOf"/>): not written where they name none.</param>
/// <param name="Room">Where its build fills (<see cref="HostAgentRequest.Room"/>).</param>
/// <param name="Asker">The process that asked it (<see cref="HostAgentRequest.Asker"/>).</param>
public sealed record HostRunRequested(
    HostRunRecord<string> Directory,
    HostRunRecord<string> Leg,
    HostRunRecord<string> Room,
    HostRunRecord<HostRunAsker> Asker)
{
    /// <summary>
    /// The leg <paramref name="arguments"/> run (<c>--legs</c>), where they name one: the one reading of it, of a request
    /// read whole and of one read alone alike - <c>--legs=leg</c> as this build writes it, and <c>--legs leg</c> as a request
    /// an earlier build held does (<see cref="ToolCommandLine.ValueOf"/>).
    /// </summary>
    /// <param name="arguments">The command's arguments, as text.</param>
    public static string? LegOf(IReadOnlyList<string> arguments) => ToolCommandLine.ValueOf(arguments, Legs.LegSelection.Option);
}

/// <summary>How long a held run is kept for its machine to come back, as its request names it (<see cref="HostRunJournal.Hold"/>).</summary>
/// <param name="Seconds">The hold, in seconds after the journal was last written (<see cref="HostAgentRequest.HoldSeconds"/>).</param>
public sealed record HostRunHold(int Seconds);

/// <summary>
/// A process a held run's journal names - its keeper (<see cref="HostRunJournal.Keeper"/>), the agent serving it or that
/// began it (<see cref="HostRunJournal.Served"/>), or the agent making it (<see cref="HostRunJournal.BegunBy"/>) - by the one
/// identity that tells it from a later process given its id: its id, its stamp and the boot it began on.
/// </summary>
/// <param name="ProcessId">Its process.</param>
/// <param name="Stamp">What tells it from a later process given its id; <see langword="null"/> where it could not be read.</param>
/// <param name="Boot">The boot of the host it began on (<see cref="IMachineBoot.Current"/>); <see langword="null"/> where the host says none.</param>
public sealed record HostRunProcess(int ProcessId, string? Stamp, string? Boot);

/// <summary>
/// The record of the agent serving a run that is not held, or that began a held one (<see cref="HostRunJournal.Served"/>):
/// the agent, and the keeper it starts, each read alone.
/// </summary>
/// <param name="Agent">The agent, as it recorded itself.</param>
/// <param name="Keeper">
/// The keeper it starts, as it recorded it (<see cref="HostRunJournal.RecordStart"/>): read; not written - a run not held,
/// or a held one whose agent has not started a keeper yet; or unreadable, with why.
/// </param>
public sealed record HostRunServed(HostRunProcess Agent, HostRunRecord<HostRunKeeperStart> Keeper);

/// <summary>
/// The keeper the agent that began a held run's journal starts, as that agent recorded it (<see cref="HostRunJournal.RecordStart"/>):
/// the process it started, or none while it starts it.
/// </summary>
/// <param name="Process">The keeper's process, stamp and boot; <see langword="null"/> while it is being started.</param>
public sealed record HostRunKeeperStart(HostRunProcess? Process);

/// <summary>
/// How a held run ended, where its keeper could say (<see cref="HostRunJournal.End"/>): its keeper's DssHarness failed as a
/// defect, saying <see cref="Crash"/>, or - with none - the run was abandoned, stopped with nobody to read its end, so its
/// report, if it wrote one, answers nobody. One or the other, never both. A defect met once the run had reported - its own
/// completion line written, no abandonment recorded, as its keeper knew it (<see cref="HostRunRecorder"/>) - leaves that
/// report standing (<see cref="AfterItsReport"/>): the run's result, read as an ended run's is, with the defect said after it.
/// </summary>
public sealed record HostRunEnd
{
    private HostRunEnd(string? crash, bool afterItsReport)
    {
        Crash = crash;
        AfterItsReport = crash is not null && afterItsReport;
    }

    /// <summary>A run abandoned: stopped once nobody came back for it, or by a signal of its host's.</summary>
    public static HostRunEnd Abandonment { get; } = new(null, afterItsReport: false);

    /// <summary>What the defect said, whole; <see langword="null"/> for a run abandoned.</summary>
    public string? Crash { get; }

    /// <summary>
    /// Whether this end leaves the run's report standing as its result: a defect recorded once the run's own completion line
    /// stood, no abandonment recorded - the one reading of it, for the agent that settles the run and the relay that hands its
    /// completion line on alike (<see cref="HostHeldRuns"/>). Never for a run abandoned: built and read so.
    /// </summary>
    public bool AfterItsReport { get; }

    /// <summary>Whether the run was abandoned, rather than ended by its keeper's defect.</summary>
    [JsonIgnore]
    public bool Abandoned => Crash is null;

    /// <summary>The run's keeper failed as a defect, saying <paramref name="what"/>.</summary>
    /// <param name="what">What the defect said, whole.</param>
    /// <param name="afterItsReport">Whether it was met once the run had reported (<see cref="AfterItsReport"/>).</param>
    public static HostRunEnd Crashed(string what, bool afterItsReport = false)
    {
        ArgumentNullException.ThrowIfNull(what);

        return new(what, afterItsReport);
    }

    /// <summary>
    /// An end as a journal holds it, each member read alone (<see cref="HostRunJournal.End"/>): a flag beside no defect - which no
    /// build writes - read as the abandonment it stands beside, never as a report left standing.
    /// </summary>
    /// <param name="crash">The defect, as written; <see langword="null"/> where none is.</param>
    /// <param name="afterItsReport">The flag, as written.</param>
    internal static HostRunEnd Read(string? crash, bool afterItsReport) => new(crash, afterItsReport);
}

/// <summary>
/// A journal being begun, not yet under its run's nonce (<see cref="HostRunJournal.Begun"/>): the run's nonce, the agent
/// making it, and the directory it is made in.
/// </summary>
/// <param name="Nonce">The run's nonce.</param>
/// <param name="Maker">The agent making it, as its name names it whole.</param>
/// <param name="Directory">The directory it is made in.</param>
public sealed record HostRunBegun(string Nonce, HostRunProcess Maker, string Directory);
