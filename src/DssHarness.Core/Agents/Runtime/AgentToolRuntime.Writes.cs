using System.Text;
using System.Text.Json.Nodes;
using DssHarness.Core.Agents.Policy;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Output;
using DssHarness.Core.Pages;
using DssHarness.Core.Results;

namespace DssHarness.Core.Agents.Runtime;

/// <summary>
/// The tools that write: a file created, a string replaced, lines inserted, a directory made, a file or a directory
/// deleted, a path moved. Each is a write to every path it touches - each entry it deletes or moves, at both ends of a
/// move - held to the writable roots and asked of the policy, what it takes away (each entry it deletes, a move's source)
/// asked as a delete, which a step's <c>writes</c> let by where the step made the path itself
/// (<see cref="AgentPolicy.Delete"/>); the directories made on a path's way are part of the write
/// to that path, decided with it and never asked apart. Each then acts relative to the directories it touches, held from
/// the writable root it was decided in with no link on the way (<see cref="UnfollowedFiles"/>, <see cref="AgentFiles.Write(string, string, Action{Stream}, Func{string, AgentPolicyAnswer.Denied?}, HeldBaseline, CancellationToken)"/>):
/// a link a command still running puts on the way after the decision reaches nothing, and the call is refused naming it.
/// </summary>
public sealed partial class AgentToolRuntime
{
    /// <summary>
    /// <c>create_file</c>: a new file holding the content as given, in UTF-8 with no mark - a source its tree's builds name
    /// another character set for in that (<see cref="HeldInSet"/>) - the directories on its way made,
    /// where it lands decided again before a byte is written (<see cref="AgentFiles.Write(string, string, Action{Stream}, Func{string, AgentPolicyAnswer.Denied?}, HeldBaseline, CancellationToken)"/>).
    /// </summary>
    private async Task<Answer> Create(JsonObject input, CancellationToken cancellationToken)
    {
        var path = Text(input, "path")!;
        var place = WritePlace(path);

        if (place.Denied is { } denied)
        {
            return Answer.Refused(path, denied);
        }

        var full = place.Full!;
        var files = _host.FileSystem;

        var kind = files.KindOf(full);

        switch (kind)
        {
            case PathKind.Directory:
                return Answer.Failed($"'{Said(full)}' is a directory");
            case PathKind.File when !Flag(input, "overwrite"):
                return Answer.Failed($"'{Said(full)}' is there already: overwrite: true writes over it");
        }

        // The directories on its way are made by the write itself.
        var content = Text(input, "content")!;
        (EncodedText Found, string Digest)? held;

        try
        {
            held = HeldInSet(full, content, isThere: kind != PathKind.None, unread: UnreadIsNotWrittenOver);
        }
        catch (AgentReadRefusedException refused)
        {
            return Answer.Refused(path, refused.Denied);
        }
        catch (InvalidDataException ex)
        {
            return Answer.Failed(ViewUnread(ex, full));
        }

        var (bytes, unwritten) = held is { } found ? found.Found.Written(content) : (Utf8Text.Encode(content), null);

        if (bytes is null)
        {
            return Answer.Failed($"'{Said(full)}' is not written: {unwritten}");
        }

        if (_host.Files.Write(_paths.WritableRootOf(full), full, bytes, landing => OpenedPlace(landing, write: true).Denied, kind == PathKind.None ? HeldBaseline.Of(digest: null) : held is { } was ? HeldBaseline.Of(was.Digest) : HeldBaseline.AsFound, cancellationToken) is { } moved)
        {
            return Answer.Refused(path, moved);
        }

        // The agent wrote what it holds, and knows it as well as one it viewed.
        _viewed[full] = Hash(bytes);
        await WroteAsync(AgentTools.CreateFile, full).ConfigureAwait(false);

        return Answer.Done($"wrote '{Said(full)}' ({DiskSpace.Size(bytes.Length)}){InItsSet(held?.Found)}");
    }

    /// <summary><c>replace_in_file</c>: a string replaced in a file viewed since it last changed, its encoding and its endings kept, the file copied through.</summary>
    private async Task<Answer> ReplaceAsync(JsonObject input, CancellationToken cancellationToken)
    {
        var old = Text(input, "old_string")!;
        var replacement = Text(input, "new_string")!;

        if (old.Length == 0)
        {
            return Answer.Failed("old_string is empty: give the text to replace, as the file holds it");
        }

        if (old == replacement)
        {
            return Answer.Failed("old_string and new_string are the same: nothing would change");
        }

        return await EditAsync(
            AgentTools.ReplaceInFile,
            input,
            replacement,
            line: null,
            _ => null,
            (source, path, written, scan) => AgentEdits.Replace(source, path, written, scan, old, replacement),
            copy => copy.Found == 0 ? "old_string is not in the file: view it again, and give the text exactly as it stands"
                : copy.Found > 1 && !Flag(input, "replace_all") ? $"old_string stands {ReportText.Times(copy.Found)} in the file: give more of the text around it so it stands once, or replace_all: true"
                : null,
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// <c>insert_in_file</c>: lines inserted before a line of a file viewed since it last changed - from 1 as its schema
    /// holds it, to one past the file's last, which only the file says - its encoding and its endings kept, the file
    /// copied through.
    /// </summary>
    private async Task<Answer> InsertAsync(JsonObject input, CancellationToken cancellationToken)
    {
        var line = Number(input, "line")!.Value;
        var text = Text(input, "text")!;

        return await EditAsync(
            AgentTools.InsertInFile,
            input,
            text,
            line,
            scan => line > scan.Lines + 1
                ? $"line is {Count(line)}, and the file has {ReportText.Counted(scan.Lines, "line")}: give 1 to {Count(scan.Lines + 1)}, one past the last to append"
                : null,
            (source, path, written, scan) => AgentEdits.Insert(source, path, written, scan, line, text),
            _ => null,
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// An edit of the file <c>path</c> names, copied through (<see cref="AgentEdits"/>): decided as a write; read once whole
    /// a block at a time - through the file as it was opened, where it stands decided again as a write before a byte passes
    /// - for its digest, its lines and the endings that decide the edit; refused where the file was not viewed or changed
    /// since, or where <paramref name="refused"/> says why it would not be made; then copied a block at a time into the
    /// file that replaces it, the edit made on the way (<paramref name="copy"/>), read again through its decided open and
    /// held to the digest the first pass read, and put in place in one write (<see cref="AgentFiles.Write(string, string, Action{Stream}, Func{string, AgentPolicyAnswer.Denied?}, HeldBaseline, CancellationToken)"/>) -
    /// or dropped, the file as it was, where <paramref name="dropped"/> says why the copy is not kept. A file of any size
    /// is edited in a block of memory, but for one of another character set, or that takes one with <paramref name="given"/>, the text put into it (<see cref="HeldInSet"/>): it is held whole, edited as the UTF-8 of its
    /// text, and written back in its set, or not at all where that does not hold it (<see cref="EncodedText.Written"/>).
    /// </summary>
    private async Task<Answer> EditAsync(
        string tool,
        JsonObject input,
        string given,
        long? line,
        Func<EditScan, string?> refused,
        Func<Stream, string, Stream, EditScan, EditCopy> copy,
        Func<EditCopy, string?> dropped,
        CancellationToken cancellationToken)
    {
        var path = Text(input, "path")!;
        var place = WritePlace(path);

        if (place.Denied is { } denied)
        {
            return Answer.Refused(path, denied);
        }

        var full = place.Full!;

        if (!_host.FileSystem.IsFileOrUnlooked(full))
        {
            return Answer.Failed($"there is no file at '{Said(full)}'");
        }

        EditScan scan;
        (EncodedText Found, string Digest)? held;

        try
        {
            held = HeldInSet(full, given, isThere: true);
            var stream = Source();

            await using (stream.ConfigureAwait(false))
            {
                scan = await AgentEdits.ScanAsync(stream, full, line, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (AgentReadRefusedException moved)
        {
            return Answer.Refused(path, moved.Denied);
        }
        catch (StreamedTextUnreadException)
        {
            // No view gives a file that is no text: one viewed was text then, and changed since.
            return Answer.Failed(_viewed.ContainsKey(full) ? ChangedSinceViewed : NeverViewed);
        }
        catch (InvalidDataException ex)
        {
            return Answer.Failed(ViewUnread(ex, full));
        }

        if (!_viewed.TryGetValue(full, out var seen))
        {
            return Answer.Failed(NeverViewed);
        }

        // One of another set was viewed as its text, or as its bytes by what wrote it or gave a body of it.
        if (seen != scan.Digest && seen != held?.Digest)
        {
            return Answer.Failed(ChangedSinceViewed);
        }

        if (refused(scan) is { } why)
        {
            return Answer.Failed(why);
        }

        EditCopy? made = null;
        AgentPolicyAnswer.Denied? landed;

        try
        {
            landed = _host.Files.Write(_paths.WritableRootOf(full), full, written =>
            {
                using var source = Source();
                using var turned = held is null ? null : new MemoryStream();
                var copied = copy(source, full, turned ?? written, scan);

                // What the copy says is not kept leaves the file as it was: the write is given up before it is put in place.
                made = dropped(copied) is { } reason ? throw new EditDroppedException(reason) : copied;

                if (turned is not null)
                {
                    var (bytes, unwritten) = held!.Value.Found.Written(System.Text.Encoding.UTF8.GetString(turned.GetBuffer(), 0, (int)turned.Length));
                    written.Write(bytes ?? throw new EditDroppedException($"'{Said(full)}' is not changed: {unwritten}"));
                }
            }, landing => OpenedPlace(landing, write: true).Denied, HeldBaseline.Of(held?.Digest ?? scan.Digest), cancellationToken);
        }
        // Each answered as what ended the write, a part-copy the write could not take back said after it (TemporaryBeside).
        catch (IOException raised) when (TemporaryBeside.Ending(raised) is EditDroppedException givenUp)
        {
            return Answer.Failed(TemporaryBeside.Told(givenUp.Message, raised));
        }
        catch (IOException raised) when (TemporaryBeside.Ending(raised) is AgentReadRefusedException moved)
        {
            return Answer.Refused(path, moved.Denied with { Reason = TemporaryBeside.Told(moved.Denied.Reason, raised) });
        }
        catch (IOException raised) when (TemporaryBeside.Ending(raised) is EditMovedException or HeldChangedException or StreamedTextUnreadException)
        {
            return Answer.Failed(TemporaryBeside.Told(ChangedSinceViewed, raised));
        }

        if (landed is not null)
        {
            return Answer.Refused(path, landed);
        }

        _viewed[full] = made!.Digest;
        await WroteAsync(tool, full).ConfigureAwait(false);

        return Answer.Done($"edited '{Said(full)}': {ReportText.Counted(made.Lines, "line")} now{InItsSet(held?.Found)}");

        Stream Source() => held is { } text ? new MemoryStream(Utf8Text.Encode(text.Found.Text), writable: false) : OpenToEdit(full);
    }

    /// <summary>
    /// The file at <paramref name="full"/> held whole, with the digest of its bytes, where it is written in another character set once <paramref name="given"/> is put into it: one that is in such a set, and one of ASCII
    /// alone, or not there yet, that is given a character beyond it where its tree's builds name one (<see cref="EncodedText.ReadFor"/>). Null of every other, which is written as it was found.
    /// </summary>
    /// <param name="full">The file, absolute.</param>
    /// <param name="given">The text put into it.</param>
    /// <param name="isThere">Whether it is there.</param>
    /// <param name="unread">What a refusal says after why, where it is the file's own letters that could not be read and not the text given.</param>
    /// <exception cref="AgentReadRefusedException">The open file stands where the writer may not write.</exception>
    /// <exception cref="InvalidDataException">No one set is told of it and it needs one, with why.</exception>
    private (EncodedText Found, string Digest)? HeldInSet(string full, string given, bool isThere, string unread = "")
    {
        if (CharsetOf(full) is not { } said)
        {
            return null;
        }

        using var bytes = new MemoryStream();

        if (isThere)
        {
            using var stream = OpenToEdit(full);
            stream.CopyTo(bytes);
        }

        var held = bytes.GetBuffer().AsSpan(0, (int)bytes.Length);
        var reading = EncodedText.ReadFor(held, given, said);

        return reading is { IsRead: true, Text.Encoding: TextEncoding.Other } ? (reading.Text, Hash(held.ToArray()))
            : reading.IsRead || reading.Binary || reading.Why == EncodedText.NotUtf16Why ? null
            : throw TextPages.NotText(full, $"is not written: {reading.Why}{(Ascii.IsValid(held) ? string.Empty : unread)}", binary: false, reading.Why);
    }

    /// <summary>What a whole write over a file whose letters no set told reads is refused with: how it is done on purpose.</summary>
    internal const string UnreadIsNotWrittenOver = $". Its letters could not be read, so it is not written over unseen: {AgentTools.DeleteFile} and then {AgentTools.CreateFile} replaces it on purpose";

    /// <summary>What an answer says of a file written in another character set than UTF-8; nothing of any other.</summary>
    private static string InItsSet(EncodedText? found) => found?.Set is { } set ? $", in '{set}', the character set its tree's builds name" : string.Empty;

    /// <summary>A file an edit reads opened as itself, where it stands decided again as a write before a byte is read (<see cref="AgentFiles.OpenedOrRefused(string, Func{string, AgentPolicyAnswer.Denied?})"/>).</summary>
    private Stream OpenToEdit(string file) => _host.Files.OpenedOrRefused(file, opened => OpenedPlace(opened, write: true).Denied);

    /// <summary>
    /// Why the file an edit copied through is not kept: the copy is given up before it is put in place, the file as it was.
    /// A file failure, as the edit's other endings are (<see cref="EditMovedException"/>), so a part-copy the write cannot
    /// take back is said beside it as beside any of them (<see cref="TemporaryBeside.TakeBack"/>).
    /// </summary>
    private sealed class EditDroppedException(string why) : IOException(why);

    /// <summary>Counts a write of <paramref name="count"/> files at <paramref name="file"/> by <paramref name="tool"/>, and follows it as every write is.</summary>
    /// <param name="tool">The tool that wrote.</param>
    /// <param name="file">The file written, or the directory deleted whole.</param>
    /// <param name="count">How many files that was.</param>
    private Task WroteAsync(string tool, string file, int count = 1)
    {
        Tally.Wrote(file, count);
        return FollowedAsync(AgentGraphWrite.Of(tool, file));
    }

    /// <summary>
    /// What follows a write or a writing runner of the run's, on every client alike (<see cref="AfterWrites.FollowAsync"/>): its
    /// graph told of it - a side-task's own, kept under its records, a reason step's the run's own, scoped to its view -, whose sync
    /// goes on behind the write, and, for a side-task's edit of the configuration where a run is working over the tree, the chat told
    /// where the edit reaches.
    /// </summary>
    /// <param name="write">What was written.</param>
    private Task FollowedAsync(AgentGraphWrite write) => AfterWrites.FollowAsync(_run, write, _events, _host.Platform.PathComparison);

    /// <summary>
    /// What the graph's syncs behind the run's writes met since a call last ended: each that failed said as a notice of the run's, as its sync log
    /// says it, and a place one could not see past kept, the first such, to be raised once the call's own answer is kept
    /// (<see cref="ServeAsync"/>) - each write stands, and is never answered as one that failed.
    /// </summary>
    private async Task ToldBehindAsync()
    {
        if (_run.Graph?.Behind is not { } behind)
        {
            return;
        }

        foreach (var unsynced in behind.TakeSaid())
        {
            await _events.EmitAsync(new Notice(unsynced)).ConfigureAwait(false);
        }

        if (behind.TakeMet() is { } met)
        {
            Interlocked.CompareExchange(ref _met, met, null);
        }
    }

    /// <summary>
    /// Waits, before a call reads the run's graph, until the graph holds everything the run wrote before it
    /// (<see cref="GraphBehindWrites.UpToDateAsync"/>), and says how long where it waited.
    /// </summary>
    /// <param name="cancellationToken">Stops the wait.</param>
    private async Task GraphUpToDateAsync(CancellationToken cancellationToken)
    {
        if (_run.Graph?.Behind is { } behind && await behind.UpToDateAsync(cancellationToken).ConfigureAwait(false) is { Ticks: > 0 } waited)
        {
            await _events.EmitAsync(new Notice($"the graph was asked and first took in what was written before: {waited.TotalSeconds.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)} s")).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Whether <paramref name="call"/> works in the tree with programs of its own - a leg tool's, a program's -, or, a side-task's, holds the main
    /// tree's lock while it writes (<see cref="Locks"/>), which a sync of its graph holds too: a sync under way gives way to it, and none begins until
    /// it ended (<see cref="GraphBehindWrites.StandAsideAsync"/>).
    /// </summary>
    private bool WorksInTheTree(AgentToolCallRequest call)
        => _tools.ContainsKey(call.Name)
            && (AgentLegCalls.IsOne(call.Name) || AgentProgramCalls.IsOne(call.Name) || (_run.Ground is { SideTask: true } && Locks(call)));

    /// <summary><c>create_directory</c>: a directory made, with every one on its way; one that is there is no error.</summary>
    private Answer CreateDirectory(JsonObject input)
    {
        var path = Text(input, "path")!;
        var place = WritePlace(path);

        if (place.Denied is { } denied)
        {
            return Answer.Refused(path, denied);
        }

        var full = place.Full!;

        switch (_host.FileSystem.KindOf(full))
        {
            case PathKind.Directory:
                return Answer.Done($"'{Said(full)}' is there already");
            case PathKind.File:
                return Answer.Failed($"'{Said(full)}' is a file");
        }

        return Anchored(path, () => UnfollowedFiles.CreateDirectory(_host.FileSystem, _paths.WritableRootOf(full), full)) ?? Answer.Done($"made '{Said(full)}'");
    }

    /// <summary>
    /// <c>delete_file</c>: one file deleted, decided as a delete - one the step made itself taken back whatever its
    /// <c>writes</c> say (<see cref="TakenPlaceAsync"/>); one that is not there is an error.
    /// </summary>
    private async Task<Answer> DeleteFile(JsonObject input, CancellationToken cancellationToken)
    {
        var path = Text(input, "path")!;
        var place = await TakenPlaceAsync(path, cancellationToken).ConfigureAwait(false);

        if (place.Denied is { } denied)
        {
            return Answer.Refused(path, denied);
        }

        var full = place.Full!;

        switch (_host.FileSystem.KindOf(full))
        {
            case PathKind.None:
                return Answer.Failed($"there is no file at '{Said(full)}'");
            case PathKind.Directory:
                return Answer.Failed($"'{Said(full)}' is a directory: delete_directory deletes one");
        }

        if (Anchored(path, () => UnfollowedFiles.Delete(_host.FileSystem, _paths.WritableRootOf(full), full)) is { } refused)
        {
            return refused;
        }

        _viewed.TryRemove(full, out _);
        await WroteAsync(AgentTools.DeleteFile, full).ConfigureAwait(false);

        return Answer.Done($"deleted '{Said(full)}'");
    }

    /// <summary>
    /// <c>delete_directory</c>: an empty directory deleted, or with <c>recursive</c> everything in it - refused for a root,
    /// for one that holds a link, that holds a path the agent may not delete, or that holds more entries than the bound;
    /// the directory and every path it holds decided as deletes (<see cref="TakenPlaceAsync"/>, <see cref="HeldAsync"/>).
    /// </summary>
    private async Task<Answer> DeleteDirectory(JsonObject input, CancellationToken cancellationToken)
    {
        var path = Text(input, "path")!;
        var place = await TakenPlaceAsync(path, cancellationToken).ConfigureAwait(false);

        if (place.Denied is { } denied)
        {
            return Answer.Refused(path, denied);
        }

        var full = place.Full!;

        switch (_host.FileSystem.KindOf(full))
        {
            case PathKind.None:
                return Answer.Failed($"there is no directory at '{Said(full)}'");
            case PathKind.File:
                return Answer.Failed($"'{Said(full)}' is a file: delete_file deletes one");
        }

        if (_paths.RefusedAsARoot(full, "deletes") is { } rooted)
        {
            return Answer.Refused(path, rooted);
        }

        var entries = await HeldAsync(full, cancellationToken).ConfigureAwait(false);

        if (entries.Refusal is { } refusal)
        {
            return Answer.Refused(path, refusal);
        }

        if (entries.Entries.Count > 0 && !Flag(input, "recursive"))
        {
            return Answer.Failed($"'{Said(full)}' holds {ReportText.Counted(entries.Entries.Count, "entry")}: recursive: true deletes them with it");
        }

        try
        {
            UnfollowedFiles.DeleteDirectory(_host.FileSystem, _paths.WritableRootOf(full), full);
        }
        catch (LinkOnTheWayException link)
        {
            return Answer.Refused(path, AgentFiles.Linked(link));
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            // A delete stops at what it cannot remove, the rest gone before or after it: what is gone is a write all the same.
            var gone = entries.Files.Where(file => !_host.FileSystem.IsFileOrUnlooked(file)).ToList();
            await DeletedAsync(full, gone).ConfigureAwait(false);

            return Answer.Failed($"deleting '{Said(full)}' stopped part way, {gone.Count} of its {ReportText.Counted(entries.Files.Count, "file")} gone: {ex.Message.TrimEnd('.')}");
        }

        await DeletedAsync(full, entries.Files).ConfigureAwait(false);

        return Answer.Done($"deleted '{Said(full)}' and the {ReportText.Counted(entries.Entries.Count, "entry")} it held");
    }

    /// <summary>
    /// The files a delete under <paramref name="directory"/> removed: written, no longer known as they were viewed, and
    /// followed as every write is - by the directory, which names every file the graph held beneath it.
    /// </summary>
    private async Task DeletedAsync(string directory, IReadOnlyCollection<string> files)
    {
        foreach (var file in files)
        {
            _viewed.TryRemove(file, out _);
        }

        if (files.Count > 0)
        {
            await WroteAsync(AgentTools.DeleteDirectory, directory, files.Count).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// <c>move_path</c>: a file or a directory moved inside the writable roots - every path it touches at both ends a
    /// write, what it takes away from the source decided as a delete (<see cref="TakenPlaceAsync"/>, <see cref="HeldAsync"/>),
    /// so the step moves away what it made itself as it deletes it, and every path it lands at as a write - the directories
    /// on the way made; a file at the end replaced only with <c>overwrite</c>, a directory never.
    /// </summary>
    private async Task<Answer> MovePath(JsonObject input, CancellationToken cancellationToken)
    {
        var fromPath = Text(input, "from")!;
        var toPath = Text(input, "to")!;
        var from = await TakenPlaceAsync(fromPath, cancellationToken).ConfigureAwait(false);

        if (from.Denied is { } fromDenied)
        {
            return Answer.Refused(fromPath, fromDenied);
        }

        var to = WritePlace(toPath);

        if (to.Denied is { } toDenied)
        {
            return Answer.Refused(toPath, toDenied);
        }

        var source = from.Full!;
        var destination = to.Full!;
        var files = _host.FileSystem;
        var kind = files.KindOf(source);

        // Names compare as the file system the source stands in compares them, which is not always its platform's way.
        var comparison = _paths.ComparisonIn(Path.GetDirectoryName(source) ?? source);

        if (kind == PathKind.None)
        {
            return Answer.Failed($"there is nothing at '{Said(source)}' to move");
        }

        // A name changed in its case alone, in a directory that finds a name in any case, is the one entry renamed: it is
        // what stands at its end. A directory above it is renamed by no move of what it holds.
        var renamed = !string.Equals(source, destination, StringComparison.Ordinal)
            && string.Equals(Path.GetDirectoryName(source), Path.GetDirectoryName(destination), StringComparison.Ordinal)
            && PathContainment.AreSame(source, destination, comparison);

        if (!renamed && PathContainment.IsInsideOrSame(source, destination, comparison))
        {
            return Answer.Failed($"'{Said(destination)}' is '{Said(source)}' or inside it: nothing moves into itself");
        }

        switch (renamed ? PathKind.None : files.KindOf(destination))
        {
            case PathKind.Directory:
                return Answer.Failed($"a directory is at '{Said(destination)}', and a move never replaces one");
            case PathKind.File when kind == PathKind.Directory:
                return Answer.Failed($"a file is at '{Said(destination)}', and a directory never replaces one");
            case PathKind.File when !Flag(input, "overwrite"):
                return Answer.Failed($"a file is at '{Said(destination)}': overwrite: true replaces it");
        }

        IReadOnlyList<string> moved = [source];

        if (kind == PathKind.Directory)
        {
            if (_paths.RefusedAsARoot(source, "moves") is { } rooted)
            {
                return Answer.Refused(fromPath, rooted);
            }

            var held = await HeldAsync(source, cancellationToken).ConfigureAwait(false);

            if (held.Refusal is { } refusal)
            {
                return Answer.Refused(fromPath, refusal);
            }

            // Every path beneath, at the end it lands at, is a write too.
            foreach (var entry in held.Entries)
            {
                var landed = Path.Combine(destination, Path.GetRelativePath(source, entry));

                if (_policy.Write(landed).Refusal() is { } landing)
                {
                    return Answer.Refused(toPath, landing with { Reason = $"'{Said(landed)}', where '{Said(entry)}' would land, is refused: {landing.Reason}" });
                }
            }

            moved = held.Files;
        }

        // Relative to both directories, each held from the writable root it was decided in, the destination's made: the
        // directories made on its way are part of the write that was decided. A directory is never moved over anything
        // but itself: a name changed in its case alone, where the two spell the one entry, replaces only that entry.
        if (Anchored(toPath, () => Moved(source, destination, replace: renamed || (kind == PathKind.File && Flag(input, "overwrite")))) is { } refused)
        {
            return refused;
        }

        // A file moved is the file the agent viewed, at its new place: what it knew of it goes with it, and its old place,
        // and whatever stood where it landed, are known no more. Taken before anything is forgotten: a name renamed in its
        // case alone is its own destination where the views compare names without case.
        var carried = moved
            .Select(file => (Landed: kind == PathKind.Directory ? Path.Combine(destination, Path.GetRelativePath(source, file)) : destination, Seen: _viewed.TryRemove(file, out var seen) ? seen : null))
            .ToList();
        _viewed.TryRemove(destination, out _);

        foreach (var (landed, seen) in carried)
        {
            if (seen is not null)
            {
                _viewed[landed] = seen;
            }
        }

        // Both ends are written: a directory names every file beneath it, those it held and those it holds now.
        Tally.Wrote(source, moved.Count);
        Tally.Wrote(destination, moved.Count);
        await FollowedAsync(AgentGraphWrite.Of(AgentTools.MovePath, source, destination)).ConfigureAwait(false);

        return Answer.Done($"moved '{Said(source)}' to '{Said(destination)}'");
    }

    /// <summary>
    /// Moves <paramref name="source"/> to <paramref name="destination"/> relative to their directories, each held from the
    /// writable root it was decided in: in one root, by one rename; from one root into another, the destination's
    /// directory held from its own root and the entry renamed into it. The directories missing on the destination's way are
    /// made as part of the write to it that was decided: each lies inside the writable root the path does, through no link,
    /// and a rule that refuses a directory refuses what is written in it - while a step's <c>writes</c>, which names files,
    /// would refuse every directory its own files need.
    /// </summary>
    private void Moved(string source, string destination, bool replace)
    {
        var from = _paths.WritableRootOf(source);
        var to = _paths.WritableRootOf(destination);

        // An entry moved keeps its access list, which the work's programs may have given it. Before the move, so one that cannot be closed stays where it is.
        UnfollowedFiles.CloseToContainers(_host.FileSystem, from, source, below: true, CancellationToken.None);

        if (string.Equals(from, to, StringComparison.Ordinal))
        {
            UnfollowedFiles.Move(_host.FileSystem, from, source, destination, replace);
            return;
        }

        using var fromHeld = _host.FileSystem.Hold(from, Path.GetDirectoryName(source)!, make: false, source);
        using var toHeld = _host.FileSystem.Hold(to, Path.GetDirectoryName(destination)!, make: true, destination);

        fromHeld.Move(Path.GetFileName(source), toHeld, Path.GetFileName(destination), replace);
    }

    /// <summary>
    /// Does what <paramref name="act"/> does relative to the directories it touches, and answers null; or, where a link put
    /// on its way since it was decided stopped it, the call refused of <paramref name="path"/> naming the link, nothing done.
    /// </summary>
    private static Answer? Anchored(string path, Action act)
    {
        try
        {
            act();
            return null;
        }
        catch (LinkOnTheWayException link)
        {
            return Answer.Refused(path, AgentFiles.Linked(link));
        }
    }

    /// <summary>
    /// What <paramref name="directory"/> holds, walked whole without following a link: every entry and every file, or the
    /// refusal of the first that stops a tool taking it away - a link, a path the agent may not delete, or more entries than
    /// <see cref="AgentTools.MostDeletedEntries"/>. Each entry is decided as a delete (<see cref="AgentPolicy.Delete"/>) as
    /// it is met, as though git tracked nothing at it - the most a delete of it may be let by, so a refusal then stands
    /// whatever git says - and, where the step's ground holds the record of its start, each file is decided again once the
    /// walk is done, with whether git lists it untracked, asked of every file at once: a directory beneath holds only what
    /// the step made where each file in it is that.
    /// </summary>
    private async Task<Contents> HeldAsync(string directory, CancellationToken cancellationToken)
    {
        var files = _host.FileSystem;
        var entries = new List<string>();
        var held = new List<string>();
        var waiting = new Stack<string>([directory]);

        while (waiting.TryPop(out var at))
        {
            foreach (var entry in files.EnumerateDirectories(at).Concat(files.EnumerateFiles(at, recursive: false)))
            {
                entries.Add(entry);

                // Past the bound nothing more is walked: a tree of a million entries is refused at its two thousand and first.
                if (entries.Count > AgentTools.MostDeletedEntries)
                {
                    return new Contents(entries, held, new AgentPolicyAnswer.Denied(
                        MostEntriesRule,
                        AgentPolicySource.Builtin,
                        $"'{directory}' holds more than {Count(AgentTools.MostDeletedEntries)} entries, the most one call of a tool acts on"));
                }

                switch (files.KindOf(entry))
                {
                    case PathKind.Link:
                        return new Contents(entries, held, new AgentPolicyAnswer.Denied(
                            ConfinedPaths.LinksRule,
                            AgentPolicySource.Builtin,
                            $"'{directory}' holds the link '{entry}': no tool acts on a directory that holds a link"));
                    case PathKind.Directory:
                        waiting.Push(entry);
                        break;
                    default:
                        held.Add(entry);
                        break;
                }

                if (_policy.Delete(entry, untracked: true).Refusal() is { } denied)
                {
                    return new Contents(entries, held, Holding(directory, entry, denied));
                }
            }
        }

        if (_run.Ground?.StepStart is not null)
        {
            var untracked = await UntrackedAsync(held, cancellationToken).ConfigureAwait(false);

            foreach (var file in held.Where(file => !untracked.Contains(file)))
            {
                if (_policy.Delete(file, untracked: false).Refusal() is { } denied)
                {
                    return new Contents(entries, held, Holding(directory, file, denied));
                }
            }
        }

        return new Contents(entries, held, null);

        static AgentPolicyAnswer.Denied Holding(string directory, string entry, AgentPolicyAnswer.Denied denied)
            => denied with { Reason = $"'{directory}' holds '{entry}', which may not be taken away: {denied.Reason}" };
    }

    /// <summary>What a directory holds: every entry, every file, and the refusal of the first that stops a tool acting on it.</summary>
    private sealed record Contents(IReadOnlyList<string> Entries, IReadOnlyList<string> Files, AgentPolicyAnswer.Denied? Refusal);
}
