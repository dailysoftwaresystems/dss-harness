using DssHarness.Core.Agents.Isolation;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Hosts;
using DssHarness.Core.Output;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;
using DssHarness.Core.Sync;

namespace DssHarness.Core.Application.Hosting;

/// <summary>
/// One served sync operation's answer, as the machine asking reads it on the wire: the line that says what
/// happened - and, where the operation carries bytes back, the lines that follow it, a file's content a line at a
/// time - or no line at all, where the operation answers nothing and must still say nothing rather than a status
/// line the machine did not ask for.
/// </summary>
public sealed record SyncServeAnswer(string? Line, IReadOnlyList<string> Following)
{
    /// <summary>The answer of an operation that answers nothing.</summary>
    public static SyncServeAnswer None { get; } = new(null, []);
}

/// <summary>
/// Serves one sync operation on this host's copy of the repository: the body of the hidden
/// <c>sync-serve</c> command, a use case now, so a front end resolves it as any other and the command only wires
/// its arguments.
/// </summary>
/// <remarks>
/// Nobody types it: it is the far side of a sync, and every operation it performs is one the machine asking
/// already decided on. It serves them through the same <see cref="LocalSyncTransport"/> this machine uses for a
/// copy of its own, so there is one implementation of what a sync does to a tree and no second one to drift from
/// it.
/// </remarks>
public sealed class SyncServeHandler(ISyncTransport transport, IAgentIsolation isolation, HostPlaces places, IHarnessOutput output) : IUseCase
{
    private readonly ISyncTransport _transport = transport;
    private readonly IAgentIsolation _isolation = isolation;
    private readonly HostPlaces _places = places;
    private readonly IHarnessOutput _output = output;

    /// <summary>Serves <paramref name="operation"/> on the copy its first argument names.</summary>
    /// <param name="operation">
    /// The operation to perform on this host's copy. One this build does not serve - an empty one among them - is
    /// refused by name as a usage error, for it means the two ends are different builds.
    /// </param>
    /// <param name="arguments">
    /// The operation's arguments: the copy's root first, then whatever the operation takes, each value an argument of
    /// its own.
    /// </param>
    /// <param name="cancellationToken">Stops the operation.</param>
    /// <returns>What the machine asking reads: an answer line and the lines that follow it, or none at all.</returns>
    /// <exception cref="HarnessException">
    /// The operation is not one this build serves, or was given no copy or fewer arguments than it takes: the two ends are
    /// different builds (<see cref="SyncServe.DifferentBuilds"/>, <see cref="HarnessExit.HostUnavailable"/>); or the
    /// operation itself failed, as the transport says.
    /// </exception>
    /// <remarks>
    /// What it carried that arrived otherwise than it was sent (<see cref="HarnessException.ArrivedOtherwise"/>) is answered,
    /// never failed: a line of its own in place of the answer (<see cref="SyncServe.ArrivedOtherwiseLine"/>), so the machine
    /// that sent it ends the request as the connection's and tries it again as a host lost is
    /// (<see cref="Hosts.HostOutages.ArrivedOtherwise"/>) - never by the code the agent would exit in, which a file failure the
    /// harness met shares. What was raised beside it that trying again would not mend, or that ends in a meaning of its own
    /// (<see cref="ArrivedOtherwise"/>), decides the request's end: raised first, with what arrived otherwise and the rest said
    /// after it, so the request ends as what it means, whichever was met first (<see cref="KnownCauses.MeaningAmong"/>).
    /// </remarks>
    public async Task<SyncServeAnswer> ServeAsync(
        string operation,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken = default)
    {
        try
        {
            return await ServeOperationAsync(operation, arguments, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (KnownCauses.PlaceAmong(ex) is null && ArrivedOtherwise(ex, out var deciding))
        {
            if (deciding is not null)
            {
                // Several raised together end in the code of the one they began as, and what arrived otherwise is often met
                // first: left so, a refusal beside it would end as this host's own file failure.
                throw KnownCauses.Together([deciding, .. KnownCauses.EachKept(ex).Where(kept => kept != deciding)]);
            }

            // Read among what was raised together too - what arrived otherwise, with what removing a file made beside its
            // place then met - and answered in all their words. A place the walk could not see past among them is let
            // through as it came, to be ended as what it means (KnownCauses.Meaning), a refusal of the run: answered as what
            // arrived otherwise, the machine that sent it would try the request again as a host lost, the place unsaid.
            return new SyncServeAnswer(SyncServe.ArrivedOtherwiseLine(ex.Message), []);
        }
    }

    /// <summary>
    /// Whether what arrived otherwise than it was sent (<see cref="HarnessException.ArrivedOtherwise"/>) is among what
    /// <paramref name="raised"/> was raised together as, and the first beside it that has an end of its own, which then
    /// <paramref name="deciding"/> the request's end is: a defect, a refusal of the run (<see cref="HarnessExit.RefusesTheRun"/>),
    /// or a file of the copy that could not be read, written or removed, the work unmeasured (<see cref="LegExit.InputsMoved"/>) -
    /// each read by what it means (<see cref="KnownCauses.Meaning"/>). Answered as the connection's, the request would be tried
    /// again as a host lost is, over a copy that refuses it again or a defect nobody is told of. A file made beside a place
    /// and left there, which the next try makes anew, is none of these. Work linear in what was raised: each part read once.
    /// </summary>
    /// <param name="raised">What the operation raised.</param>
    /// <param name="deciding">The first beside what arrived otherwise that has an end of its own; null where nothing has.</param>
    private static bool ArrivedOtherwise(Exception raised, out Exception? deciding)
    {
        var arrived = false;
        deciding = null;

        foreach (var kept in KnownCauses.EachKept(raised))
        {
            if (kept is HarnessException { ArrivedOtherwise: true })
            {
                arrived = true;
            }
            else if (deciding is null && KnownCauses.Meaning(kept) is var beside
                && (beside.Defect || beside.ExitCode == LegExit.InputsMoved || HarnessExit.RefusesTheRun(beside.ExitCode)))
            {
                deciding = kept;
            }
        }

        return arrived;
    }

    /// <summary>Serves <paramref name="operation"/>, as <see cref="ServeAsync"/> does, what arrived otherwise raised.</summary>
    private async Task<SyncServeAnswer> ServeOperationAsync(
        string operation,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken)
    {
        // Never an argument exception: an operation this build does not serve, an empty one too, is the switch's own
        // refusal below, named as the two ends being different builds rather than taken for a defect of this tool.
        ArgumentNullException.ThrowIfNull(operation);
        ArgumentNullException.ThrowIfNull(arguments);

        if (arguments.Count == 0)
        {
            throw SyncServe.DifferentBuilds($"sync operation '{operation}' was given no copy to act on. The two ends are different builds.");
        }

        var root = arguments[0];

        switch (operation)
        {
            case SyncServe.Inspect:
                return Answer(await _transport
                    .InspectAsync(root, SyncServe.WantedIn(arguments, 1), cancellationToken)
                    .ConfigureAwait(false));

            case SyncServe.Create:
                await (SyncServe.ReadingIn(arguments) is { } reading
                        ? _transport.MarkFinishedAsync(root, reading, SyncServe.FromIn(arguments), cancellationToken)
                        : _transport.CreateRootAsync(root, SyncServe.MarkIn(arguments), cancellationToken))
                    .ConfigureAwait(false);

                return SyncServeAnswer.None;

            case SyncServe.InitRepository:
                await _transport
                    .InitialiseRepositoryAsync(root, SyncServe.ObjectFormatIn(arguments), cancellationToken)
                    .ConfigureAwait(false);

                return SyncServeAnswer.None;

            case SyncServe.HistoryPiece:
                var history = SyncServe.HistoryPieceIn(arguments);

                await _transport
                    .SendHistoryAsync(root, history.Path, history.Offset, history.Bytes, cancellationToken)
                    .ConfigureAwait(false);

                return SyncServeAnswer.None;

            case SyncServe.TakeHistory:
                return Answer(await _transport
                    .TakeHistoryAsync(
                        root,
                        new GitHistoryTaken(
                            SyncServe.WantedIn(arguments, 3)
                                ?? throw SyncServe.DifferentBuilds($"sync operation '{operation}' was given no commit to take. The two ends are different builds."),
                            SyncServe.Given(arguments, 1, operation),
                            SyncServe.Given(arguments, 2, operation)),
                        cancellationToken)
                    .ConfigureAwait(false));

            case SyncServe.Index:
                var indexed = SyncServe.Indexed(arguments);

                await _transport
                    .IndexAsync(root, indexed.Paths, indexed.Executable, cancellationToken, indexed.Submodules)
                    .ConfigureAwait(false);
                return SyncServeAnswer.None;

            case SyncServe.InspectSubmodules:
                return Answer(new SubmodulesAnswer(await _transport
                    .InspectSubmodulesAsync(root, SubmoduleWords.Asked(arguments), cancellationToken)
                    .ConfigureAwait(false)));

            case SyncServe.SubmoduleHistory:
                await _transport
                    .SendSubmoduleHistoryAsync(root, SubmoduleWords.Carried(arguments), cancellationToken)
                    .ConfigureAwait(false);

                return SyncServeAnswer.None;

            case SyncServe.PlaceSubmodules:
                return Answer(new SubmodulesPlacedAnswer(await _transport
                    .PlaceSubmodulesAsync(root, SubmoduleWords.Placed(arguments), cancellationToken)
                    .ConfigureAwait(false)));

            case SyncServe.RemoveSubmodules:
                await _transport
                    .RemoveSubmodulesAsync(root, SyncServe.CarriedPaths(arguments, "The submodules to remove"), cancellationToken)
                    .ConfigureAwait(false);

                return SyncServeAnswer.None;

            case SyncServe.Admit:
                await _transport
                    .AdmitAsync(root, SyncServe.CarriedPaths(arguments, "The paths a plan acts on"), cancellationToken)
                    .ConfigureAwait(false);
                return SyncServeAnswer.None;

            case SyncServe.TakenForOne:
                return Answer(new SyncTakenAnswer(await _transport
                    .TakenForOneAsync(root, SyncServe.CarriedPaths(arguments, "The names asked after"), cancellationToken)
                    .ConfigureAwait(false)));

            case SyncServe.RemoveCopy:
                try
                {
                    var removed = await _transport.RemoveCopyAsync(root, cancellationToken).ConfigureAwait(false);

                    return Answer(new SyncRemoveAnswer(removed.As, Bytes: removed.Bytes));
                }
                catch (HarnessException ex) when (KnownCauses.Answerable(ex) && ex.MarkerUnread)
                {
                    // Answered as why the copy was left, as a listing answers its copy, so the machine asking weighs it so -
                    // never by the code the agent would exit in, which other refusals share.
                    return Answer(new SyncRemoveAnswer(Removal: null, ex.ExitCode, ex.Cause));
                }
                catch (HarnessException ex) when (KnownCauses.Answerable(ex) && ex.KeptBy is { } kept)
                {
                    return Answer(new SyncRemoveAnswer(Removal: null, Kept: kept));
                }

            case SyncServe.ListCopies:
                return Answer(new SyncCopiesAnswer(
                    await _transport.ListCopiesAsync(root, cancellationToken).ConfigureAwait(false)));

            case SyncServe.ReadMarker:
                return Answer(await _transport.ReadMarkerAsync(root, SyncServe.Weighs(arguments), cancellationToken).ConfigureAwait(false));

            case SyncServe.RemoveWorkers:
                return Answer(new SyncWorkersAnswer(
                    await _transport.RemoveWorkersAsync(root, SyncServe.MeasuresOnly(operation, arguments), cancellationToken).ConfigureAwait(false)));

            case SyncServe.Held:
                return Answer(new SyncManifestAnswer(await _transport
                    .ReadHeldAsync(root, SyncServe.CarriedPaths(arguments, "The files asked after"), cancellationToken)
                    .ConfigureAwait(false)));

            case SyncServe.Manifest:
                var manifest = await _transport
                    .ReadManifestAsync(root, SyncServe.Named(arguments), cancellationToken)
                    .ConfigureAwait(false);

                return Answer(new SyncManifestAnswer([.. manifest.Paths.Select(path => manifest.Entries[path])])
                {
                    Links = manifest.Links,
                    Hollow = manifest.Hollow,
                    Withholding = manifest.Withholding,
                    NamesIgnoreCase = manifest.NamesIgnoreCase,
                    Repositories = manifest.Repositories,
                });

            case SyncServe.Write:
                var file = SyncServe.WrittenIn(arguments);

                await _transport
                    .WriteFileAsync(root, file.Path, file.Contents, file.Executable, cancellationToken)
                    .ConfigureAwait(false);

                return SyncServeAnswer.None;

            case SyncServe.WriteMany:
                await _transport
                    .WriteFilesAsync(root, SyncServe.CarriedFiles(arguments), cancellationToken)
                    .ConfigureAwait(false);

                return SyncServeAnswer.None;

            case SyncServe.Delete:
                await _transport
                    .DeleteFilesAsync(root, SyncServe.CarriedPaths(arguments, "The files to delete"), Deleted, cancellationToken)
                    .ConfigureAwait(false);

                return SyncServeAnswer.None;

            case SyncServe.Respell:
                await _transport
                    .RespellAsync(root, SyncServe.Respelt(arguments, operation), said: null, cancellationToken)
                    .ConfigureAwait(false);

                return SyncServeAnswer.None;

            case SyncServe.Prune:
                return Answer(new SyncPruneAnswer(
                    await _transport
                        .RemoveEmptyDirectoriesAsync(root, SyncServe.Pruned(arguments, operation), answered: null, cancellationToken)
                        .ConfigureAwait(false)));

            case SyncServe.Hidden:
                // Once for a pull: each of its reads then carries what is answered here, and none reads it again. The root is
                // read here as the transport reads it for every other operation: the isolation knows whole paths alone. The
                // short names on the way are asked again where the places are read, on this same machine (HiddenPlaces).
                var hidden = await _isolation.HiddenAsync(new HarnessConfig(), _places.Of(root), cancellationToken).ConfigureAwait(false);
                var answered = await _transport.HiddenAsync(root, SyncServe.HidingIn(arguments, 1, operation) ?? [], cancellationToken).ConfigureAwait(false);

                return Answer(new SyncHiddenAnswer([.. hidden.Places, .. answered.Places], answered.KeepsExecutable));

            case SyncServe.Mounts:
                return Answer(await _transport.MountsAsync(root, cancellationToken).ConfigureAwait(false));

            case SyncServe.List:
                return Answer(await _transport
                    .ListFilesAsync(root, Required(arguments, 1, operation), SyncServe.HidingIn(arguments, 2, operation), cancellationToken)
                    .ConfigureAwait(false));

            case SyncServe.Read:
            case SyncServe.Pull:
                var path = Required(arguments, 1, operation);
                var offset = SyncServe.BytesIn(Required(arguments, 2, operation), SyncServe.PieceStartsAt);
                var count = SyncServe.PieceBytesIn(Required(arguments, 3, operation));
                var piece = await (operation == SyncServe.Pull
                        ? _transport.PullFileAsync(root, path, offset, count, PullHides(arguments, operation), cancellationToken)
                        : _transport.ReadFileAsync(root, path, offset, count, cancellationToken))
                    .ConfigureAwait(false);

                // Hashed here, where the bytes were read. A hash the asking machine took of what
                // arrived would agree with those bytes whatever happened on the way.
                return Answer(
                    new SyncFileAnswer(piece.Length, piece.Content, FileContentHash.Of(piece.Bytes), piece.Executable),
                    SyncServe.ContentLines(piece.Bytes));

            case SyncServe.PullMany:
                var pieceBytes = SyncServe.PieceBytesIn(Required(arguments, 1, operation));
                var several = SyncServe.PieceBytesIn(Required(arguments, 2, operation));

                _ = Required(arguments, 2 + several, operation);

                var firsts = await _transport
                    .PullFilesAsync(
                        root,
                        [.. arguments.Skip(3).Take(several)],
                        pieceBytes,
                        SyncServe.HidingIn(arguments, 3 + several, operation) ?? throw NoPlaces(operation),
                        cancellationToken)
                    .ConfigureAwait(false);

                foreach (var one in firsts)
                {
                    _output.Data(SyncServe.Answer(new SyncFileAnswer(one.Length, one.Content, FileContentHash.Of(one.Bytes), one.Executable)));

                    foreach (var line in SyncServe.ContentLines(one.Bytes))
                    {
                        _output.Data(line);
                    }
                }

                return SyncServeAnswer.None;

            case SyncServe.WritePiece:
                var carried = SyncServe.PieceIn(arguments);

                await _transport
                    .WritePieceAsync(root, carried.Path, carried.Whole, carried.Offset, carried.Bytes, cancellationToken)
                    .ConfigureAwait(false);

                return SyncServeAnswer.None;

            case SyncServe.BeginPieces:
                return Answer(await _transport
                    .BeginPiecesAsync(
                        root,
                        Required(arguments, 1, operation),
                        new FileContent(SyncServe.BytesIn(Required(arguments, 2, operation), "how many bytes a file holds"), Required(arguments, 3, operation)),
                        SyncServe.PieceBytesIn(Required(arguments, 4, operation)),
                        cancellationToken)
                    .ConfigureAwait(false));

            case SyncServe.HashPieces:
                return Answer(await _transport
                    .HashPiecesAsync(
                        root,
                        Required(arguments, 1, operation),
                        SyncServe.PieceBytesIn(Required(arguments, 2, operation)),
                        SyncServe.PieceBytesIn(Required(arguments, 3, operation)),
                        SyncServe.HidingIn(arguments, 4, operation),
                        cancellationToken)
                    .ConfigureAwait(false));

            case SyncServe.BeginHistory:
                return Answer(await _transport
                    .BeginHistoryAsync(
                        root,
                        SyncServe.Given(arguments, 1, operation),
                        Required(arguments, 2, operation),
                        SyncServe.BytesIn(Required(arguments, 3, operation), "how many bytes a pack holds"),
                        SyncServe.PieceBytesIn(Required(arguments, 4, operation)),
                        cancellationToken)
                    .ConfigureAwait(false));

            case SyncServe.PlacePieces:
                var placed = SyncServe.PlacedIn(arguments);

                return Answer(await _transport
                    .PlacePiecesAsync(root, placed.Path, placed.Whole, placed.Executable, cancellationToken)
                    .ConfigureAwait(false));

            case SyncServe.DropPieces:
                await _transport
                    .DropPiecesAsync(root, Required(arguments, 1, operation), cancellationToken)
                    .ConfigureAwait(false);

                return SyncServeAnswer.None;

            default:
                // Named rather than passed over: an operation this build does not know means the
                // two ends are different builds, which the version check should already have
                // refused, so reporting it as "nothing happened" would hide a real defect.
                throw SyncServe.DifferentBuilds($"'{operation}' is not a sync operation this build serves. The two ends are different builds.");
        }
    }

    /// <summary>
    /// Says what became of <paramref name="file"/>, asked deleted, on a line of its own at once: a connection lost before the
    /// next leaves the machine that asked knowing of this one.
    /// </summary>
    private void Deleted(FileDeletion file)
        => _output.Data(SyncServe.Answer(new SyncDeletedAnswer(
            file.Path,
            file.Refused is { } refused ? new SyncDeletionRefused(refused.ExitCode, _output.Shown(refused.Message)) : null)));

    /// <summary>
    /// An answer the machine syncing reads, written to standard output on its own line, and the lines that follow it - a
    /// file's content, a piece to a line - where it has any.
    /// </summary>
    private static SyncServeAnswer Answer<T>(T answer, IEnumerable<string>? following = null)
        => new(SyncServe.Answer(answer), [.. following ?? []]);

    /// <summary>
    /// The places a pull's piece hides, which its request carries after the piece asked: what <see cref="SyncServe.Hidden"/>
    /// answered for the pull - the places the isolation hides on this host, its user's Claude Code directories and the file
    /// Claude Code keeps beside one, the places its user keeps credentials in and any credential slot the copy holds, by the
    /// spellings it judged them by (<see cref="IAgentIsolation.HiddenAsync"/>, read with no provider of the machine asking, which
    /// names no directory here),
    /// and those of the machine that asks this host reaches - so no piece reads them again.
    /// </summary>
    /// <exception cref="HarnessException">The request carries none: the two ends are different builds.</exception>
    private static IReadOnlyList<IsolatedPath> PullHides(IReadOnlyList<string> arguments, string operation)
        => SyncServe.HidingIn(arguments, 4, operation) ?? throw NoPlaces(operation);

    private static HarnessException NoPlaces(string operation)
        => SyncServe.DifferentBuilds($"sync operation '{operation}' was given no places it hides, which every pull's piece carries. The two ends are different builds.");

    private static string Required(IReadOnlyList<string> arguments, int index, string operation)
        => index < arguments.Count
            ? arguments[index]
            : throw SyncServe.DifferentBuilds(
                $"sync operation '{operation}' needs {ReportText.Counted(index + 1, "argument")}; it was given {arguments.Count}. The two ends are different builds.");
}
