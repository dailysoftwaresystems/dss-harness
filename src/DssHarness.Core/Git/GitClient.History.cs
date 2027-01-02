using System.Globalization;
using System.Text;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Output;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;
using DssHarness.Core.Sync;

namespace DssHarness.Core.Git;

/// <content>Carrying a tree's HEAD commit, and the history behind it, into another repository.</content>
public sealed partial class GitClient
{
    /// <summary>What the packs written for a copy are called, before the name git gives each.</summary>
    private const string PackBase = "history";

    /// <summary>
    /// Where, in a repository's git directory, the pieces of a pack on its way are kept until it is taken whole. Nothing
    /// else writes there, so what a transfer that stopped left in it is this tool's own to clear.
    /// </summary>
    private const string IncomingDirectory = "dssharness-incoming";

    /// <summary>What a pack's file ends in, and its index's.</summary>
    private const string PackSuffix = ".pack";

    /// <summary>What the file a pack is written into as git writes it ends in, until it is named by what it holds.</summary>
    private const string WritingSuffix = ".writing";

    /// <summary>How many bytes git's pack begins with: its signature, its version and how many objects it holds.</summary>
    private const int PackHeaderLength = 12;

    private const string IndexSuffix = ".idx";

    /// <summary>What the copy's record of its HEAD's moves says of one a sync made.</summary>
    private const string HeadMovedBy = "dssharness sync: moved to the commit of the tree synced";

    public async Task<GitHistoryWanted> DescribeHistoryAsync(string directory, bool whole, CancellationToken cancellationToken = default, bool ofASubmodule = false)
        => await DescribeHistoryAsync(
                directory,
                await ResolveCommitAsync(directory, "HEAD", fetches: !ofASubmodule, cancellationToken).ConfigureAwait(false),
                whole,
                ofASubmodule,
                cancellationToken)
            .ConfigureAwait(false);

    public Task<GitHistoryWanted> DescribeHistoryAsync(string directory, string? commit, bool whole, CancellationToken cancellationToken = default)
        => DescribeHistoryAsync(directory, commit, whole, ofASubmodule: false, cancellationToken);

    /// <summary>The history of <paramref name="directory"/>, whose HEAD names <paramref name="commit"/>: how it names its objects and where git records its history to stop, both of one git.</summary>
    private async Task<GitHistoryWanted> DescribeHistoryAsync(string directory, string? commit, bool whole, bool ofASubmodule, CancellationToken cancellationToken)
    {
        var tags = whole ? await ListTagsAsync(directory, cancellationToken).ConfigureAwait(false) : [];

        // The tree's own git fetches what it lacks as it packs; one inside the tree has nothing fetched, and gives a history
        // only where it holds all of it: walked where a filter may have left some out, and nowhere else.
        var filtered = whole && ofASubmodule && commit is not null
            && await IsPartialAsync(directory, cancellationToken).ConfigureAwait(false)
            && !(await WalkedAsync(directory, [], [commit, .. tags.Select(tag => tag.Id)], cancellationToken, fetches: false).ConfigureAwait(false)).Succeeded;

        var asked = await RunAsync(directory, ["rev-parse", "--show-object-format", .. ShallowAsked], cancellationToken: cancellationToken).ConfigureAwait(false);

        // Each asked alone where the two are not answered, so what fails is said in its own words.
        var (format, stops) = asked.Succeeded && GitLines.Of(asked.StandardOutput) is [var named, { Length: > 0 } recorded] && IsObjectFormat(named)
            ? (named, ReadShallow(directory, ShallowAt(directory, recorded)))
            : (await ObjectFormatAsync(directory, cancellationToken).ConfigureAwait(false), await ListShallowAsync(directory, cancellationToken).ConfigureAwait(false));

        return new(commit, whole && !filtered, format, stops)
        {
            OfASubmodule = ofASubmodule,
            Filtered = filtered,
            Tags = filtered ? [] : tags,
        };
    }

    public async Task<GitHistoryPack> PackHistoryAsync(
        string directory,
        GitHistoryWanted wanted,
        string? leftOut,
        string into,
        CancellationToken cancellationToken = default,
        IReadOnlyList<string>? tagsHeld = null)
    {
        ArgumentNullException.ThrowIfNull(wanted);
        ArgumentException.ThrowIfNullOrWhiteSpace(into);

        var commit = GitObjectId.Require(wanted.Commit, "packed");
        var revisions = new StringBuilder();

        // The commit alone: named as a place history stops, it is walked as a commit with no parent, so the pack holds
        // it and what its tree names and nothing behind it - what git itself sends a clone of depth one.
        if (!wanted.Whole)
        {
            revisions.Append("--shallow ").Append(commit).Append('\n');
        }

        revisions.Append(commit).Append('\n');

        foreach (var tag in wanted.Tags)
        {
            revisions.Append(GitObjectId.Require(tag.Id, "packed for a tag")).Append('\n');
        }

        foreach (var held in tagsHeld ?? [])
        {
            revisions.Append('^').Append(GitObjectId.Require(held, "left out of a pack")).Append('\n');
        }

        // What the copy holds already is left out: every commit behind its own, where they are all asked for; and where
        // the commit alone is, what its own commit's tree names - never that commit's history, which the copy may not hold.
        if (leftOut is not null)
        {
            revisions.Append('^').Append(GitObjectId.Require(leftOut, "left out of a pack")).Append(wanted.Whole ? "\n" : "^{tree}\n");
        }

        // Written by the harness as git writes it to its output, never by git into a file of its own: a file that cannot be
        // written - a full disk - is the harness's own failure, said in its own code, and git's failure is git's alone.
        var writing = Path.Combine(into, PackBase + PackSuffix + WritingSuffix);

        HarnessException Unwritten(Exception ex)
            => KnownCauses.UnplacedInOtherWords(ex, why => $"{commit} could not be packed for a copy of '{directory}': '{writing}' could not be written: {why}");

        _fileSystem.CreateDirectory(into);

        Stream file;

        try
        {
            file = _fileSystem.OpenToWrite(writing);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            throw Unwritten(ex);
        }

        // The checksum git ends the pack with is of the hash the commit is named by: as long as a whole object name's bytes.
        var pack = new PackWriting(file, commit.Length / 2);
        GitCommandResult packed;

        try
        {
            using (pack)
            {
                packed = await RunCoreAsync(
                        directory,
                        // One pack, whatever size the repository's own configuration holds a pack to: split, it is several
                        // packs, and a piece of each is no pack the copy can take.
                        ["-c", "pack.packSizeLimit=0", "pack-objects", "--revs", "--quiet", "--stdout",],
                        echoOutput: false,
                        indexFile: null,
                        revisions.ToString(),
                        cancellationToken,
                        fetches: !wanted.OfASubmodule,
                        outputTo: pack)
                    .ConfigureAwait(false);
                pack.Finish();
            }
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex) && ex == pack.Refused)
        {
            // What the file refused, raised by the run once git had gone, by the last of it written out or as it closed:
            // never git's failure.
            throw Unwritten(ex);
        }

        if (!packed.Succeeded && wanted.OfASubmodule && await IsPartialAsync(directory, cancellationToken).ConfigureAwait(false))
        {
            throw GitFailure.Of(
                $"Could not pack {commit} for a copy of '{directory}', a clone made with a filter, which lacks objects its commit names, and a sync has "
                + $"no repository inside the tree fetch: {packed.FailureSentence} Fetch them here with '{FetchWhole(directory)}'.", met: packed);
        }

        Ensure(packed, $"pack {commit} for a copy of '{directory}'");

        // What git calls a pack: the checksum it ends with, the hash of what it holds.
        var name = pack.Name
            ?? throw GitFailure.Of(
                $"git packed {commit} for a copy of '{directory}' and wrote no whole pack: {ReportText.Counted(pack.Written, "byte")}.");
        var packFile = Path.Combine(into, $"{PackBase}-{name}{PackSuffix}");

        try
        {
            await _fileSystem.ReplaceFileAsync(writing, packFile, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            throw Unwritten(ex);
        }

        return new GitHistoryPack(packFile, name, pack.Written);
    }

    /// <summary>
    /// The pack git writes to its output, written on to its file as it comes: how many bytes it is, counted, and its last
    /// ones kept - the checksum git ends every pack with, the hash of what it holds, which git names a pack by - so nothing
    /// of it is held whole or read back.
    /// </summary>
    /// <param name="file">Where it is written, closed with this.</param>
    /// <param name="checksumLength">How many bytes the checksum it ends with is.</param>
    private sealed class PackWriting(Stream file, int checksumLength) : Stream
    {
        private readonly byte[] _end = new byte[checksumLength];
        private bool _finished;

        /// <summary>How many bytes were written.</summary>
        public long Written { get; private set; }

        /// <summary>What the file raised as it was written, flushed or closed, where it raised anything: told from what else a run raises.</summary>
        public Exception? Refused { get; private set; }

        /// <summary>
        /// The pack's name: the checksum it ends with, in hexadecimal digits - or <see langword="null"/> where what was
        /// written is too short to be a pack, its header and its checksum.
        /// </summary>
        public string? Name => Written < PackHeaderLength + _end.Length ? null : Convert.ToHexStringLower(_end);

        public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            try
            {
                file.Write(buffer);
            }
            catch (Exception ex)
            {
                Refused = ex;
                throw;
            }

            Written += buffer.Length;

            // The last bytes kept, whatever the reads were cut into: those of this write, after those kept before it.
            if (buffer.Length >= _end.Length)
            {
                buffer[^_end.Length..].CopyTo(_end);
            }
            else
            {
                _end.AsSpan(buffer.Length).CopyTo(_end);
                buffer.CopyTo(_end.AsSpan(_end.Length - buffer.Length));
            }
        }

        public override void Flush()
        {
            try
            {
                file.Flush();
            }
            catch (Exception ex)
            {
                Refused = ex;
                throw;
            }
        }

        /// <summary>Writes out what the file still holds back, once git has written all of the pack.</summary>
        public void Finish()
        {
            Flush();
            _finished = true;
        }

        /// <summary>
        /// Closes the file. What it still holds back is tried again as it closes: where the pack was finished, a failure is
        /// the file's as any other is; where it was not, the pack is abandoned, what ended it is being raised - the file's
        /// own refusal, a stop - and the bytes that go with it are no failure to say over that.
        /// </summary>
        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                try
                {
                    file.Dispose();
                }
                catch (Exception ex) when (!_finished && KnownCauses.FileFailure(ex))
                {
                    // Abandoned with what ended it, which is raised.
                }
                catch (Exception ex)
                {
                    Refused = ex;
                    throw;
                }
            }

            base.Dispose(disposing);
        }

        public override bool CanRead => false;

        public override bool CanSeek => false;

        public override bool CanWrite => true;

        public override long Length => throw new NotSupportedException("a pack being written is read for no length");

        public override long Position
        {
            get => throw new NotSupportedException("a pack being written has no position");
            set => throw new NotSupportedException("a pack being written has no position");
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException("a pack being written is only written");

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException("a pack being written has no position");

        public override void SetLength(long value) => throw new NotSupportedException("a pack being written has no length to set");
    }

    public async Task<GitHistoryHeld> ReadHistoryAsync(string directory, GitHistoryWanted? wanted, CancellationToken cancellationToken = default, bool ours = false)
        => await HeldAsync(
                directory,
                await StandingAsync(directory, cancellationToken).ConfigureAwait(false) ?? await StandingAloneAsync(directory, cancellationToken).ConfigureAwait(false),
                wanted,
                ours,
                cancellationToken)
            .ConfigureAwait(false);

    public async Task<GitHistoryHeld?> ReadOwnHistoryAsync(string directory, GitHistoryWanted? wanted, CancellationToken cancellationToken = default, bool ours = false)
    {
        var standing = await StandingAsync(directory, cancellationToken).ConfigureAwait(false);

        // Where git did not answer all of it, whose repository it is comes first: nothing more is asked of another's.
        if ((standing is null ? await GetLocationAsync(directory, cancellationToken).ConfigureAwait(false) : standing.Location) is not { Prefix.Length: 0 })
        {
            return null;
        }

        return await HeldAsync(directory, standing ?? await StandingAloneAsync(directory, cancellationToken).ConfigureAwait(false), wanted, ours, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Where a repository stands, as one git answers it.</summary>
    /// <param name="Location">Where the directory asked in sits in it; null where it was not asked.</param>
    /// <param name="Format">How it names its objects.</param>
    /// <param name="Head">The commit its HEAD names; null where it names none.</param>
    /// <param name="Branch">The branch its HEAD is on, where it names a commit through one.</param>
    /// <param name="Shallow">Where it records where its history stops; null where it was not asked.</param>
    private sealed record Standing(GitLocation? Location, string Format, string? Head, string? Branch, string? Shallow);

    /// <summary>
    /// Where the repository of <paramref name="directory"/> stands, all of one git and so of one moment; null where git did not answer all of it - its HEAD
    /// names no commit yet, no repository is there - and each question is then to be asked alone, answered or failing in its own words.
    /// </summary>
    private async Task<Standing?> StandingAsync(string directory, CancellationToken cancellationToken)
    {
        // The branch last, as its option holds for every name after it: spelt as 'symbolic-ref --short' spells it, and 'HEAD' where HEAD is on none.
        var result = await RunQueryAsync(
                directory,
                [.. LocationAsked, "--show-object-format", .. ShallowAsked, "HEAD^{commit}", "--abbrev-ref=loose", "HEAD"],
                cancellationToken)
            .ConfigureAwait(false);

        return result.Succeeded
            && GitLines.Of(result.StandardOutput) is [var prefix, { Length: > 0 } gitDirectory, var format, { Length: > 0 } shallow, var head, { Length: > 0 } branch]
            && IsObjectFormat(format)
            && GitObjectId.IsWhole(head)
                ? new(LocationOf(directory, prefix, gitDirectory), format, head, branch == "HEAD" ? null : branch, ShallowAt(directory, shallow))
                : null;
    }

    /// <summary>How the repository of <paramref name="directory"/> names its objects, its HEAD and its branch, each asked alone.</summary>
    private async Task<Standing> StandingAloneAsync(string directory, CancellationToken cancellationToken)
    {
        var format = await ObjectFormatAsync(directory, cancellationToken).ConfigureAwait(false);
        var head = await ResolveCommitAsync(directory, "HEAD", cancellationToken).ConfigureAwait(false);

        return new(null, format, head, head is null ? null : await GetBranchAsync(directory, cancellationToken).ConfigureAwait(false), null);
    }

    /// <summary>What the repository that stands so holds of what is <paramref name="wanted"/>.</summary>
    private async Task<GitHistoryHeld> HeldAsync(string directory, Standing standing, GitHistoryWanted? wanted, bool ours, CancellationToken cancellationToken)
    {
        var (_, format, head, branch, at) = standing;
        var here = new GitHistoryHeld(format) { Head = head, Branch = branch };

        // Nothing asked; or objects named another way, which are no objects of this repository's: it holds none of what is
        // asked, and can take none.
        if (wanted?.Commit is null || !string.Equals(format, wanted.ObjectFormat, StringComparison.Ordinal))
        {
            return here;
        }

        var commit = GitObjectId.Require(wanted.Commit, "looked for");
        var boundary = wanted.Boundary.Select(id => GitObjectId.Require(id, "a place history stops")).ToHashSet(StringComparer.Ordinal);

        // Where this repository's history stops and the asker's does not: behind each, the asker holds what this one lacks.
        // Looked for with the commit itself, by one git.
        List<string> stops = [.. (at is null ? await ListShallowAsync(directory, cancellationToken).ConfigureAwait(false) : ReadShallow(directory, at)).Where(id => !boundary.Contains(id))];
        var there = await HeldAsync(directory, [.. stops.Append(commit).Distinct(StringComparer.Ordinal)], cancellationToken).ConfigureAwait(false);
        List<string> short_ = [.. stops.Where(there.Contains).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];

        var tags = await TagsAsync(directory, wanted, ours, cancellationToken).ConfigureAwait(false);

        var holds = there.Contains(commit) && await HoldsAsync(directory, commit, wanted, tags, head, short_, cancellationToken).ConfigureAwait(false);

        // One made with a filter lacks objects its own commits name, and where nothing is fetched they are to be sent: nothing it holds is left out but by a walk of it all.
        var lacks = !holds && !fetchesLacked && wanted.Whole && await IsPartialAsync(directory, cancellationToken).ConfigureAwait(false)
            && (head is null || !(await WalkedAsync(directory, [], [head, .. tags.Standing], cancellationToken).ConfigureAwait(false)).Succeeded);

        return here with
        {
            Holds = holds,
            HeadHeld = !holds && !lacks && head is not null && await HeadHeldAsync(directory, head, wanted, short_, cancellationToken).ConfigureAwait(false),
            TagsStand = tags is { Changed.Count: 0, Gone.Count: 0 },
            TagsHeld = holds || lacks || short_.Count > 0 ? [] : tags.Standing,
        };
    }

    public async Task ReceiveHistoryAsync(string directory, string pack, long offset, byte[] piece, CancellationToken cancellationToken = default, string? within = null)
    {
        ArgumentNullException.ThrowIfNull(piece);
        ArgumentOutOfRangeException.ThrowIfNegative(offset);

        // What every write is held from: the copy's root, or the git directory the caller found its '.git' to name.
        var top = within ?? directory;

        var incoming = await IncomingAsync(directory, cancellationToken).ConfigureAwait(false);
        var kept = PiecesOf(incoming, pack);

        // Cleared, and each piece kept, held from the copy's root, as every write into a copy is (UnfollowedFiles): a link at
        // '.git', or on the way below it, is never followed, and a file on the way is told as what it is. Where git keeps it
        // outside the copy, its '.git' is no directory of the copy's own: told so, nothing written.
        if (Outside(top, kept))
        {
            throw SyncRefusals.Unwritten(
                $"A piece of the history sent to '{directory}' could not be kept at '{kept}'",
                new NoDirectoryOnTheWayException(Path.Combine(directory, ".git"), kept));
        }

        if (offset == 0)
        {
            try
            {
                // Passing over one not there; every pack an earlier sync left aside goes with it.
                UnfollowedFiles.DeleteDirectory(_fileSystem, top, incoming);
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex))
            {
                // Said as what it is - left, the piece would be refused as one that does not follow what arrived - and as a
                // removal from a copy as any other (SyncRefusals.Unremoved): a held file is the machine's failure.
                throw SyncRefusals.Unremoved($"'{incoming}', where an earlier pack sent to '{directory}' was kept, could not be cleared for this one", ex);
            }
        }

        try
        {
            // As every piece arriving in a copy is kept (ArrivingPieces): each a file of its own in the pack's directory of
            // pieces, made where it is not there, every piece looking again at what stands on its way.
            PiecesSent(directory).Keep(offset, piece, hold: () => _fileSystem.Hold(top, kept, make: true));
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            // A write into a copy as any other (SyncRefusals.Unwritten): a full disk or a held file is the machine's failure.
            throw SyncRefusals.Unwritten($"A piece of the history sent to '{directory}' could not be kept at '{kept}'", ex);
        }
    }

    public async Task<PiecesHeld> HeldHistoryAsync(string directory, string pack, long bytes, int pieceBytes, CancellationToken cancellationToken = default, string? within = null)
    {
        var top = within ?? directory;
        var incoming = await IncomingAsync(directory, cancellationToken).ConfigureAwait(false);

        // Where git keeps it outside the copy nothing is ever kept (ReceiveHistoryAsync).
        if (Outside(top, incoming))
        {
            return new PiecesHeld([]);
        }

        var kept = PiecesOf(incoming, pack);

        try
        {
            using var all = ArrivingPieces.HeldIfThere(_fileSystem, top, incoming);

            if (all is null)
            {
                return new PiecesHeld([]);
            }

            all.Empty([Path.GetFileName(kept)], cancellationToken);

            using var pieces = ArrivingPieces.HeldIfThere(_fileSystem, top, kept);

            return pieces is null ? new PiecesHeld([]) : ArrivingPieces.Held(pieces, bytes, pieceBytes, cancellationToken);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            throw SyncRefusals.Unwritten($"What '{incoming}' keeps of the history sent to '{directory}' could not be gone on with", ex);
        }
    }

    public async Task<GitHeadMoved> TakeHistoryAsync(string directory, GitHistoryTaken taken, CancellationToken cancellationToken = default, string? within = null, bool ours = false)
    {
        ArgumentNullException.ThrowIfNull(taken);

        var top = within ?? directory;

        var kept = await IncomingAsync(directory, cancellationToken).ConfigureAwait(false);
        GitHeadMoved moved;

        try
        {
            moved = await TakeAsync(directory, top, taken, taken.Pack is null ? null : Joined(directory, top, kept, taken.Pack), ours, cancellationToken)
                .ConfigureAwait(false);
        }
        catch
        {
            // What could not be taken is sent again whole, and its first piece clears this, or says why it cannot: the
            // failure of the take is what is said here.
            DiscardDirectory(top, kept);
            throw;
        }

        // Taken, what was kept aside has served. Left where it could not be removed, it is said: it is the size of
        // what was sent.
        return DiscardDirectory(top, kept) is { } why
            ? moved with { LeftAside = $"'{kept}', where the pack sent was kept until it was taken, could not be removed: {why}. {GitHeadMoved.ClearedNext}" }
            : moved;
    }

    /// <summary>Where, in the repository at <paramref name="directory"/>, packs on their way are kept (<see cref="IncomingDirectory"/>).</summary>
    private Task<string> IncomingAsync(string directory, CancellationToken cancellationToken)
        => GitPathAsync(directory, IncomingDirectory, names: true, "find where a pack on its way is kept", cancellationToken);

    /// <summary>The directory the pieces of the pack named <paramref name="pack"/> are kept in, in <paramref name="incoming"/>.</summary>
    private static string PiecesOf(string incoming, string pack) => Path.Combine(incoming, GitObjectId.Require(pack, "the name of a pack"));

    /// <summary>The pieces of the history sent to the repository at <paramref name="directory"/>, as a refusal names them.</summary>
    private static ArrivingPieces PiecesSent(string directory) => new("the history", directory, "pack");

    /// <summary>
    /// The pack named <paramref name="pack"/>, its pieces kept in <paramref name="incoming"/> joined in order into one file
    /// beside them, written as every file of a copy is, held from the copy's root and whole and at once
    /// (<see cref="UnfollowedFiles"/>): where git reads it to take it.
    /// </summary>
    /// <returns>The pack's file; where none of it arrived, where it would be, which taking it then finds not there.</returns>
    /// <exception cref="HarnessException">
    /// Its pieces are no pack sent; or it could not be written, the refusal of a copy that could not be written
    /// (<see cref="SyncRefusals.Unwritten"/>).
    /// </exception>
    private string Joined(string directory, string top, string incoming, string pack)
    {
        var kept = PiecesOf(incoming, pack);
        var file = kept + PackSuffix;

        try
        {
            HeldDirectory pieces;

            try
            {
                pieces = _fileSystem.Hold(top, kept, make: false);
            }
            catch (DirectoryNotFoundException ex) when (ex is not NoDirectoryOnTheWayException)
            {
                // None arrived: said where the pack is looked for (PlaceAsync).
                return file;
            }

            using (pieces)
            {
                var arrived = PiecesSent(directory).Arrived(pieces);

                UnfollowedFiles.Write(_fileSystem, top, file, stream => ArrivingPieces.Join(pieces, arrived.Names, stream));
            }
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            // A write into a copy as any other, as each of its pieces was (ReceiveHistoryAsync).
            throw SyncRefusals.Unwritten($"The history sent to '{directory}' could not be joined at '{file}' from its pieces", ex);
        }

        return file;
    }

    /// <summary>
    /// Whether <paramref name="path"/>, where git keeps something of the copy at <paramref name="directory"/>, is outside the
    /// copy, as every hold from the copy's root reads it (<see cref="HeldDirectory.IsAtOrBelow"/>).
    /// </summary>
    private static bool Outside(string directory, string path) => !HeldDirectory.IsAtOrBelow(directory, path);

    /// <summary>
    /// Removes <paramref name="path"/>, a directory of this tool's own in the copy at <paramref name="directory"/>, and all in
    /// it, where it is there: held from the copy's root, as its clearing for a pack's first piece is
    /// (<see cref="ReceiveHistoryAsync"/>), so a link at '.git' is never removed through. Where git keeps it outside the copy,
    /// nothing of this tool's was kept there (<see cref="ReceiveHistoryAsync"/> refuses it), and nothing is removed.
    /// </summary>
    /// <returns>Why it could not be removed, or <see langword="null"/> where it was, or was not there.</returns>
    private string? DiscardDirectory(string directory, string path)
    {
        if (Outside(directory, path))
        {
            return null;
        }

        try
        {
            // By the rule every removal from a copy is made by (UnfollowedFiles.DeleteDirectory, which passes over one not
            // there, and removes what is marked read-only too): git marks the index it writes beside a pack read-only, and one
            // left here - by a pack the repository held already, or a take that then failed - is refused by a plain removal on
            // Windows, for every pack sent after it.
            UnfollowedFiles.DeleteDirectory(_fileSystem, directory, path);

            return null;
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return ex.Message.TrimEnd('.');
        }
    }

    private async Task<GitHeadMoved> TakeAsync(string directory, string top, GitHistoryTaken taken, string? pack, bool ours, CancellationToken cancellationToken)
    {
        var wanted = taken.Wanted;
        var commit = GitObjectId.Require(wanted.Commit, "taken");
        var leftOut = taken.LeftOut is null ? null : GitObjectId.Require(taken.LeftOut, "left out of what is taken");
        var boundary = wanted.Boundary.Select(id => GitObjectId.Require(id, "a place history stops")).ToList();

        var head = await ResolveCommitAsync(directory, "HEAD", cancellationToken).ConfigureAwait(false);
        var branch = head is null ? null : await GetBranchAsync(directory, cancellationToken).ConfigureAwait(false);

        var tags = await TagsAsync(directory, wanted, ours, cancellationToken).ConfigureAwait(false);

        // What of the tags the pack leaves out, as the asker was told of it: read before what it brings.
        var tagsHeld = pack is null || (await ListShallowAsync(directory, cancellationToken).ConfigureAwait(false)).Except(boundary, StringComparer.Ordinal).Any() ? [] : tags.Standing;

        if (pack is not null)
        {
            await PlaceAsync(directory, top, pack, cancellationToken).ConfigureAwait(false);
        }

        if ((await HeldAsync(directory, [commit], cancellationToken).ConfigureAwait(false)).Count == 0)
        {
            throw GitFailure.Of(
                $"'{directory}' does not hold {commit}, the commit its HEAD was to name, "
                + $"{(pack is null ? "and was sent nothing" : "after taking what it was sent")}. Its HEAD was left where it was.");
        }

        // Where history stops is recorded where it does, and nowhere else: at each commit this repository holds a parent
        // of which it does not - of those it stopped at before, the commit taken, and those the asker's own stops at.
        // git reads a commit recorded so as one with no parent, and one not recorded with a parent missing as damage.
        var shallow = await GitPathAsync(directory, "shallow", names: false, "find where git records where history stops", cancellationToken).ConfigureAwait(false);
        var before = ReadShallow(directory, shallow);
        var after = await BoundaryAsync(directory, [.. before, commit, .. boundary], cancellationToken).ConfigureAwait(false);
        var stops = after;

        if (!before.ToHashSet(StringComparer.Ordinal).SetEquals(after))
        {
            WriteShallow(directory, shallow, after);
        }

        // The commit alone was asked for, and what is behind it is whatever the repository happens to hold - a commit
        // a take that stopped left without its parents among it, which nothing records and git reads as damage. Where
        // the history behind the commit cannot be walked, the commit is where history stops.
        if (!wanted.Whole
            && !after.Contains(commit, StringComparer.Ordinal)
            && !(await RunAsync(directory, ["rev-list", "--quiet", commit], cancellationToken: cancellationToken).ConfigureAwait(false)).Succeeded)
        {
            stops = [.. after, commit];
            WriteShallow(directory, shallow, stops);
        }

        // Said whether or not the take then succeeds: a repository that held commits, each with all behind it, and now
        // holds one without, is a shallow one to git from here on, and a fetch there stops where its history does.
        var cut = head is not null && before.Count == 0 && stops.Count > 0
            ? $"'{directory}' held every commit behind those it holds, and was given {commit} without the commits behind it: git "
                + "reads it as a shallow repository from here on, and a fetch there brings nothing from behind that commit until "
                + "'git fetch --unshallow' is run there."
            : null;

        // Every object the commit names, walked as git walks them after a fetch, before HEAD names it: all behind it too
        // where all was asked for, less what was left out as held already - and, where nothing was sent, less what the
        // repository's own branches, tags and HEAD reach, which git keeps whole: walked again, a tree put back at an
        // earlier commit read every object of the history for each copy.
        IReadOnlyList<string> options = !wanted.Whole ? ["--no-walk"] : pack is null ? ["--not", "--all"] : [];
        IReadOnlyList<string> walked =
            [commit, .. tags.Changed.Select(change => change.Tag.Id), .. wanted.Whole && pack is not null ? (string[])[.. leftOut is null ? (string[])[] : ["^" + leftOut], .. tagsHeld.Select(id => "^" + id)] : []];

        var connected = await WalkedAsync(directory, options, walked, cancellationToken).ConfigureAwait(false);

        // Where history stops stays as recorded: it is true of what the repository now holds, whether or not that is
        // all the commit names.
        if (!connected.Succeeded)
        {
            throw GitFailure.Of(
                $"'{directory}' does not hold all that {commit} names after taking what it was sent, so its HEAD was left "
                + $"where it was: {connected.FailureSentence}{(cut is null ? string.Empty : " " + cut)}", met: connected);
        }

        // Where it names the commit already it is left as it is, on whatever branch it is on.
        var moves = !string.Equals(head, commit, StringComparison.Ordinal);

        if (moves)
        {
            // HEAD itself, never the branch it is on: the branch, and every commit of it, stay as they were.
            var moved = await RunAsync(
                    directory,
                    ["update-ref", "--no-deref", "-m", HeadMovedBy, "HEAD", commit],
                    cancellationToken: cancellationToken)
                .ConfigureAwait(false);

            Ensure(moved, $"move the HEAD of '{directory}' to {commit}");
        }

        var unset = await PlaceTagsAsync(directory, tags, cancellationToken).ConfigureAwait(false);

        return new GitHeadMoved(head, branch, moves) { CutShort = cut, TagsLeftOut = [.. tags.LeftOut, .. unset] };
    }

    /// <summary>
    /// Puts the pack kept at <paramref name="pack"/> among the repository's own: read whole and checked object by object
    /// where it was kept, and only then moved in, its index first - so one cut short on the way is no part of the
    /// repository.
    /// </summary>
    /// <remarks>
    /// Read where it was kept, never through git's own taking of a fetch, which writes the pack a second time into a
    /// temporary file among the repository's packs: a take stopped part way left that there, the size of the pack, for
    /// nothing to clear. What a take stopped here leaves is where the next pack sent clears it - and, among the
    /// repository's own, at most an index with no pack, which git passes over.
    /// </remarks>
    private async Task PlaceAsync(string directory, string top, string pack, CancellationToken cancellationToken)
    {
        // Looked for before git is started: one that is not there is said as that, never as a pack git could not open.
        if (!_fileSystem.IsFileOrRaise(pack))
        {
            throw GitFailure.Of(
                $"The pack sent to '{directory}' is not where it was kept, at '{pack}'. Its HEAD was left where it was.");
        }

        // A copy in a place an isolated agent's work writes is met over its mirror, and no file there is named to git, which
        // would open it as it stands: git is handed what the pack holds, and what it takes comes back as every writer's does.
        if (pins?.Covers(directory) == true)
        {
            await TakePackAsync(directory, top, pack, cancellationToken).ConfigureAwait(false);
            return;
        }

        var indexed = await RunAsync(directory, ["index-pack", pack], cancellationToken: cancellationToken).ConfigureAwait(false);

        Ensure(indexed, $"take the history sent to '{directory}'");

        // What git calls it: the hash of what it holds, whatever the sender called it.
        var name = indexed.StandardOutput.Trim();

        if (!GitObjectId.IsWhole(name))
        {
            throw GitFailure.Of(
                $"git read the pack sent to '{directory}' and did not say what it holds: it answered '{name}'. Its HEAD was left where it was.");
        }

        var among = await GitPathAsync(directory, "objects/pack", names: true, "find where the repository keeps its packs", cancellationToken).ConfigureAwait(false);
        var kept = pack[..^PackSuffix.Length];
        var own = Path.Combine(among, "pack-" + name);

        try
        {
            // Held already - the same pack, taken before - it is the repository's own as it stands.
            if (_fileSystem.FileExists(own + IndexSuffix) && _fileSystem.FileExists(own + PackSuffix))
            {
                return;
            }

            _fileSystem.CreateDirectory(among);

            // The index first and the pack last: git finds a pack by its index, and passes over an index whose pack is
            // not there.
            foreach (var part in new[] { IndexSuffix, ".rev", PackSuffix })
            {
                if (_fileSystem.IsFileOrUnlooked(kept + part))
                {
                    await PutAmongAsync(kept + part, own + part, cancellationToken).ConfigureAwait(false);
                }
            }
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            throw KnownCauses.UnplacedInOtherWords(
                ex,
                why => $"The pack sent to '{directory}' was read whole and could not be put among its own, in '{among}': {why} Its HEAD was left where it was.");
        }
    }

    /// <summary>
    /// Has the repository at <paramref name="directory"/> take the pack kept at <paramref name="pack"/> by git's own taking of
    /// one, read held from <paramref name="top"/> through no link and handed to git as its input: read whole and checked object
    /// by object as it is taken, what a take stopped part way leaves staying in the mirror.
    /// </summary>
    private async Task TakePackAsync(string directory, string top, string pack, CancellationToken cancellationToken)
    {
        GitCommandResult taken;

        try
        {
            using var file = UnfollowedFiles.OpenRead(_fileSystem, top, pack);

            taken = await RunCoreAsync(
                    directory,
                    ["index-pack", "--stdin"],
                    echoOutput: false,
                    indexFile: null,
                    ChildInput.WrittenBy(input =>
                    {
                        file.Position = 0;
                        file.CopyTo(input);
                    }),
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            throw KnownCauses.UnplacedInOtherWords(
                ex,
                why => $"The pack sent to '{directory}' could not be read where it was kept, at '{pack}': {why} Its HEAD was left where it was.");
        }

        Ensure(taken, $"take the history sent to '{directory}'");
    }

    /// <summary>
    /// Moves <paramref name="from"/> to <paramref name="to"/>, in place of what an earlier take stopped part way left there,
    /// by the file system's one rename (<see cref="IFileSystem.ReplaceFileAsync"/>).
    /// </summary>
    private async Task PutAmongAsync(string from, string to, CancellationToken cancellationToken)
    {
        // git marks what it keeps among its packs read-only, which no system's rename replaces everywhere: what is there is
        // removed first, the mark and all (IFileSystem.DeleteFile).
        _fileSystem.DeleteFile(to);
        await _fileSystem.ReplaceFileAsync(from, to, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Where git keeps <paramref name="name"/> for the work tree at <paramref name="directory"/>, as an absolute path: git's
    /// answer as it spells it, never trimmed, made whole by the one reading of a place (<see cref="Placed"/>) - from
    /// <paramref name="directory"/>, where git answers relative to it - and refused where that reading makes none of it, or
    /// where git answered nothing (<see cref="PlaceAnswered"/>), which joined to that directory would be the directory itself.
    /// </summary>
    /// <param name="directory">The work tree git is asked in.</param>
    /// <param name="name">The name below the git directory asked for.</param>
    /// <param name="names">Whether it is a directory, which programs join names to; else a file, opened as it is spelt.</param>
    /// <param name="what">What asking does, as a failure says it.</param>
    /// <param name="cancellationToken">Stops the question.</param>
    private async Task<string> GitPathAsync(string directory, string name, bool names, string what, CancellationToken cancellationToken)
    {
        var result = await RunAsync(directory, ["rev-parse", "--git-path", name], cancellationToken: cancellationToken).ConfigureAwait(false);

        Ensure(result, what);

        return GitPathAt(directory, name, PlaceAnswered(result, GitPathAsked(directory, name)), names);
    }

    private static string GitPathAsked(string directory, string name) => $"for where it keeps {name} in '{directory}'";

    /// <summary>The place git printed for <c>--git-path</c> of <paramref name="name"/>, made whole: it answers relative to the directory it ran in, where it can.</summary>
    private static string GitPathAt(string directory, string name, string answered, bool names)
        => Placed(answered, GitPathAsked(directory, name), GitPlaceRemedy.Moving("that git directory"), names, from: directory);

    /// <summary>The question of where git records where a repository's history stops.</summary>
    private static readonly string[] ShallowAsked = ["--git-path", "shallow"];

    /// <summary>The place git printed for <see cref="ShallowAsked"/> in <paramref name="directory"/>, made whole as <see cref="GitPathAsync"/> makes one.</summary>
    private static string ShallowAt(string directory, string answered)
        => GitPathAt(directory, "shallow", answered, names: false);

    /// <summary>Whether git's answer <paramref name="said"/> names a way to name objects.</summary>
    private static bool IsObjectFormat(string said) => said.Length > 0 && said.All(char.IsAsciiLetterOrDigit);

    /// <summary>How the repository at <paramref name="directory"/> names its objects.</summary>
    private async Task<string> ObjectFormatAsync(string directory, CancellationToken cancellationToken)
    {
        var result = await RunAsync(directory, ["rev-parse", "--show-object-format"], cancellationToken: cancellationToken).ConfigureAwait(false);

        Ensure(result, $"read how the repository at '{directory}' names its objects");

        var said = result.StandardOutput.Trim();

        return IsObjectFormat(said) ? said
            : throw GitFailure.Of($"Could not read how the repository at '{directory}' names its objects: git answered '{said}'{Echoed(said)}.");
    }

    /// <inheritdoc/>
    public async Task<string?> GetBranchAsync(string directory, CancellationToken cancellationToken = default)
    {
        var result = await RunAsync(directory, ["symbolic-ref", "--quiet", "--short", "HEAD"], cancellationToken: cancellationToken).ConfigureAwait(false);

        // With --quiet, git answers "on no branch" with exit code 1 and nothing else.
        if (result.ExitCode == 1 && !result.TimedOut)
        {
            return null;
        }

        Ensure(result, $"read which branch the HEAD of '{directory}' is on");

        return result.StandardOutput.Trim();
    }

    /// <summary>The commits the history of the repository at <paramref name="directory"/> stops at; none where it holds every one.</summary>
    private async Task<IReadOnlyList<string>> ListShallowAsync(string directory, CancellationToken cancellationToken)
        => ReadShallow(directory, await GitPathAsync(directory, "shallow", names: false, "find where git records where history stops", cancellationToken).ConfigureAwait(false));

    /// <summary>The commits <paramref name="path"/>, of the repository at <paramref name="directory"/>, records, read through its directory held (<see cref="GitDirectoryFiles"/>).</summary>
    private List<string> ReadShallow(string directory, string path)
    {
        try
        {
            return GitDirectoryFiles.Read(_fileSystem, directory, path, WorkWrites) is { } read
                ? [.. Encoding.ASCII.GetString(read).Split('\n').Select(line => line.Trim()).Where(line => line.Length > 0)]
                : [];
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            throw KnownCauses.UnplacedInOtherWords(ex, why => $"Could not read '{path}', where git records where history stops: {why}");
        }
    }

    /// <summary>
    /// Makes <paramref name="path"/>, of the repository at <paramref name="directory"/>, record <paramref name="commits"/> as
    /// where history stops, as git writes it: whole, by git's own lock protocol through its directory held, as every file git
    /// guards with a lock whose bytes the tool made is written (<see cref="GitLockFile"/>) - written first as its staging
    /// beside it, and put in place under the lock - and removed under the lock where there are none, git reading a record
    /// that is there as a shallow repository's, however little it holds.
    /// </summary>
    /// <exception cref="HarnessException">
    /// A lock is there - a git's that may still run there - or the record could not be written, put in place or removed
    /// (<see cref="HarnessExit.FileFailed"/>, a file failure of the harness's own: <see cref="GitLockFile.Put"/>).
    /// </exception>
    private void WriteShallow(string directory, string path, IReadOnlyCollection<string> commits)
    {
        var what = $"Could not write '{path}', where git records where history stops";
        var name = Path.GetFileName(path);

        try
        {
            using var held = GitDirectoryFiles.Held(_fileSystem, directory, path, WorkWrites);

            GitLockFile.LetGoOwnLeft(held, name);
            held.Write(
                name + GitLockFile.StagingSuffix,
                stream => stream.Write(Encoding.ASCII.GetBytes(string.Concat(commits.Order(StringComparer.Ordinal).Select(commit => commit + "\n")))));
            GitLockFile.Put(held, path, remove: commits.Count == 0, directory, what, "the record's");
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            throw KnownCauses.UnplacedInOtherWords(ex, why => $"{what}: {why}");
        }
    }

    /// <summary>Whether the repository holds <paramref name="commit"/>, and as much behind it as is asked.</summary>
    private async Task<bool> HoldsAsync(
        string directory,
        string commit,
        GitHistoryWanted wanted,
        TagsToPlace tags,
        string? head,
        IReadOnlyList<string> stopsShortAt,
        CancellationToken cancellationToken)
    {
        // Each tag by the object it names; one that stands there already names what the repository holds.
        List<string> named = [.. tags.Changed.Select(change => change.Tag.Id).Distinct(StringComparer.Ordinal)];

        if ((await HeldAsync(directory, named, cancellationToken, anyKind: true).ConfigureAwait(false)).Count < named.Count)
        {
            return false;
        }

        // What HEAD names, the repository holds: git keeps it so. Anything else it holds may be part of something never
        // finished, and is walked.
        var atHead = string.Equals(head, commit, StringComparison.Ordinal);

        if (!wanted.Whole)
        {
            return atHead || (await WalkedAsync(directory, ["--no-walk"], [commit], cancellationToken).ConfigureAwait(false)).Succeeded;
        }

        return ((atHead && named.Count == 0) || (await WalkedAsync(directory, ["--not", "--all"], [commit, .. named], cancellationToken).ConfigureAwait(false)).Succeeded)
            && (await ReachedAsync(directory, [commit, .. named, .. tags.Standing], stopsShortAt, cancellationToken).ConfigureAwait(false)).Count == 0;
    }

    /// <summary>Whether a pack may leave out what the repository's own <paramref name="head"/> holds.</summary>
    private async Task<bool> HeadHeldAsync(
        string directory,
        string head,
        GitHistoryWanted wanted,
        IReadOnlyList<string> stopsShortAt,
        CancellationToken cancellationToken)
        => wanted.Whole
            ? (await ReachedAsync(directory, [head], stopsShortAt, cancellationToken).ConfigureAwait(false)).Count == 0
            : (await WalkedAsync(directory, ["--no-walk"], [head], cancellationToken).ConfigureAwait(false)).Succeeded;

    /// <summary>
    /// <c>git rev-list --objects</c> over <paramref name="revisions"/>, which fails where the repository lacks an object of
    /// what they select: named on the standard input, so however many tags there are fit.
    /// </summary>
    private Task<GitCommandResult> WalkedAsync(string directory, IReadOnlyList<string> options, IReadOnlyList<string> revisions, CancellationToken cancellationToken, bool fetches = true)
        => RunCoreAsync(
            directory,
            ["rev-list", "--objects", "--quiet", "--stdin", .. options],
            echoOutput: false,
            indexFile: null,
            string.Concat(revisions.Select(revision => revision + "\n")),
            cancellationToken,
            fetches: fetches);

    /// <summary>Which of <paramref name="commits"/>, each one the repository's history stops at, the history of any of <paramref name="from"/> reaches.</summary>
    private async Task<IReadOnlyList<string>> ReachedAsync(string directory, IReadOnlyList<string> from, IReadOnlyList<string> commits, CancellationToken cancellationToken)
    {
        if (commits.Count == 0)
        {
            return [];
        }

        // Each is walked as a commit with no parent, so what git lists is those of them the history does not reach.
        var listed = await RunCoreAsync(
                directory,
                ["rev-list", "--stdin"],
                echoOutput: false,
                indexFile: null,
                string.Concat(commits.Select(commit => commit + "\n")) + string.Concat(from.Select(id => "^" + id + "\n")),
                cancellationToken)
            .ConfigureAwait(false);

        Ensure(listed, $"walk the history behind {from[0]}");

        var beyond = listed.OutputLines.ToHashSet(StringComparer.Ordinal);

        return [.. commits.Where(commit => !beyond.Contains(commit))];
    }

    /// <summary>Which of <paramref name="ids"/> the repository holds as commits, or as objects of any kind.</summary>
    private async Task<IReadOnlySet<string>> HeldAsync(string directory, IReadOnlyList<string> ids, CancellationToken cancellationToken, bool anyKind = false)
    {
        var held = new HashSet<string>(StringComparer.Ordinal);

        if (ids.Count == 0)
        {
            return held;
        }

        var checkedFor = await RunCoreAsync(
                directory,
                ["cat-file", "--batch-check"],
                echoOutput: false,
                indexFile: null,
                string.Concat(ids.Select(id => id + "\n")),
                cancellationToken,
                // What it holds, not what it could fetch: a clone made with a filter that a sync took over fails as a whole
                // where it cannot reach its remote.
                fetches: false)
            .ConfigureAwait(false);

        Ensure(checkedFor, $"look for {ReportText.Counted(ids.Count, "commit")} in '{directory}'");

        // '<object id> <type> <size>' for one it holds; '<name> missing' for one it does not.
        foreach (var line in checkedFor.OutputLines)
        {
            if (line.Split(' ') is [var id, var kind, _] && (anyKind || kind == "commit"))
            {
                held.Add(id);
            }
        }

        return held;
    }

    /// <summary>
    /// Which of <paramref name="candidates"/> the repository's history stops at: each it holds, a parent of which it
    /// does not, in the order of their names.
    /// </summary>
    private async Task<IReadOnlyList<string>> BoundaryAsync(string directory, IReadOnlyCollection<string> candidates, CancellationToken cancellationToken)
    {
        var asked = candidates.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();

        if (asked.Count == 0)
        {
            return [];
        }

        // Each commit as its object names its parents: asked of git any other way, one recorded as where history stops
        // is answered as having none.
        var answers = await ReadBatchAsync(directory, [.. asked.Select(id => id + "^{commit}")], $"read where the history of '{directory}' stops", store: null, cancellationToken, fetches: false)
            .ConfigureAwait(false);
        var parents = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);

        foreach (var (id, answer) in asked.Zip(answers))
        {
            if (answer is { Type: "commit" } commit)
            {
                parents[id] = ParentsNamedBy(commit.Content);
            }
        }

        var held = await HeldAsync(directory, [.. parents.Values.SelectMany(named => named).Distinct(StringComparer.Ordinal)], cancellationToken)
            .ConfigureAwait(false);

        return [.. asked.Where(id => parents.TryGetValue(id, out var named) && named.Any(parent => !held.Contains(parent)))];
    }

    /// <summary>
    /// The parents a commit's object names, in its header: each line of it (<see cref="GitLines"/>) before the first empty
    /// one - the message after it may hold anything - that names one. Read from the object itself, where a shallow clone
    /// cut the history behind it every other view of the history answers that it has none.
    /// </summary>
    private static IReadOnlyList<string> ParentsNamedBy(string commit)
    {
        const string Parent = "parent ";

        return [.. GitLines.Of(commit)
            .TakeWhile(line => line.Length > 0)
            .Where(line => line.StartsWith(Parent, StringComparison.Ordinal))
            .Select(line => line[Parent.Length..].Trim())];
    }
}
