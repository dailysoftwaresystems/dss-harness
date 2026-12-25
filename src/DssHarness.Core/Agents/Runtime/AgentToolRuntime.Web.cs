using System.Globalization;
using System.Text.Json.Nodes;
using DssHarness.Core.Agents.Policy;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Output;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Waiting;
using DssHarness.Core.Web;

namespace DssHarness.Core.Agents.Runtime;

/// <summary>
/// The tools of the web: a page or a file fetched by the harness's own fetch, and a query searched by the harness's own search - each
/// address decided and recorded before anything leaves the machine.
/// </summary>
public sealed partial class AgentToolRuntime
{
    /// <summary>The rule a call whose address, query or line holds a secret of the run's is refused by.</summary>
    public const string MaskRule = "the mask";

    /// <summary>What an address that holds a secret of the run's is refused with, whichever tool of the web would ask it.</summary>
    public static AgentPolicyAnswer.Denied SecretAddress { get; } = new(MaskRule, AgentPolicySource.Builtin, "the address holds a secret of this run's, which no request of the web carries");

    /// <summary>
    /// <c>web_fetch</c>: a page fetched by the harness's own fetch, each address - the first and each redirect - refused
    /// where it holds a secret, asked of the policy and recorded before it is asked, and what each was answered recorded;
    /// the text given inside a block that says where it is from and what it is. The text is written into the call's answer
    /// as it is read, a line at a time and each line masked (<see cref="ResultLines"/>), so the text of a page of any size is
    /// never held whole: one that passes a page is kept whole in the call's file, put inside its block where it lies, and
    /// given a page at a time.
    /// </summary>
    /// <param name="callId">The call's id, which names its answer's file.</param>
    /// <param name="input">The call's input.</param>
    /// <param name="cancellationToken">The hard stop.</param>
    private async Task<Answer> FetchAsync(string callId, JsonObject input, CancellationToken cancellationToken)
    {
        var url = Text(input, "url")!;

        if (await SecretAskedAsync(AgentTools.WebFetch, url).ConfigureAwait(false) is { } refused)
        {
            return refused;
        }

        var gate = WebGate(AgentTools.WebFetch);

        // The block's head names the address the redirects ended at and the status it answered, known once the text is
        // read: so the text is written first, and its block about it once the fetch has ended.
        await using var lines = _records.Lines(callId);
        using var text = lines.Writer(cancellationToken);
        var fetched = await _host.Fetch.FetchAsync(url, WebFetchAsk.Page with { Into = text }, gate, cancellationToken).ConfigureAwait(false);

        if (fetched.Denial is { } denied)
        {
            return Answer.Refused(fetched.Address, denied);
        }

        if (fetched.Failure is { } failure)
        {
            // Said behind its escapes too: an address never decided - no web one's, or one past the redirects followed - may
            // carry a secret echoed in another's parameter.
            return Answer.Failed(_run.Mask.RedactUnescaped($"'{fetched.Address}' was not read: {failure}"));
        }

        await text.EndAsync().ConfigureAwait(false);
        await lines.EndAsync().ConfigureAwait(false);

        // A page cannot end its own block, or open one that seems another's: its own tags are written as text. The address
        // is masked behind its escapes before the block writes it as an attribute, past which a secret no longer reads as
        // itself.
        var address = _run.Mask.RedactUnescaped(fetched.Address);

        if (lines.Text is { } whole)
        {
            return Answer.Done(WebBlocks.Page(address, fetched.Status, whole));
        }

        await lines.RewriteAsync((page, into) => WebBlocks.Page(into, address, fetched.Status, inside =>
        {
            var chunk = new char[PieceOfAPage];

            while (page.Read(chunk, 0, chunk.Length) is var read and > 0)
            {
                inside.Write(chunk, 0, read);
            }
        })).ConfigureAwait(false);

        return await FirstPageAsync(callId, lines.File!, ok: true, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// <c>web_download</c>: a file of any type fetched by the harness's own fetch - each address, the first and each redirect,
    /// decided and recorded before it is asked, as <c>web_fetch</c>'s are - and kept in the run's own directory of the main
    /// checkout's downloads (<see cref="RunDownloads"/>), which outlives the agent's worktree and is a
    /// root every agent of the run reads. Its bytes go to a file begun beside its place as they come, hashed on the way and
    /// never held whole, and that file is put in place, whole, under the name its hash begins; the same bytes again are the
    /// file kept already. Whatever ends it before then leaves nothing of it. A disk with no room for it ends the run, once
    /// the call is answered (<see cref="RaiseMet"/>). Asked to, it unpacks the file too (<see cref="UnpackedAsync"/>), which
    /// stays kept whatever comes of that.
    /// </summary>
    /// <param name="input">The call's input.</param>
    /// <param name="cancellationToken">The hard stop.</param>
    private async Task<Answer> DownloadAsync(JsonObject input, CancellationToken cancellationToken)
    {
        if (Text(input, "path") is { } there)
        {
            return await UnpackKeptAsync(there, cancellationToken).ConfigureAwait(false);
        }

        var url = Text(input, "url")!;

        if (await SecretAskedAsync(AgentTools.WebDownload, url).ConfigureAwait(false) is { } refused)
        {
            return refused;
        }

        if (await NoDownloadsAsync(cancellationToken).ConfigureAwait(false) is { } none)
        {
            return Answer.NotRun($"{none}. Nothing was downloaded.");
        }

        var downloads = _run.Workspace.Downloads!;
        var directory = downloads.Directory;
        (string Path, string Content, long Length, string? Encoding)? kept = null;
        Exception? unplaced = null;

        async Task KeepAsync(WebKeeping answer)
        {
            try
            {
                using var held = downloads.Take(_host.FileSystem);
                using var hash = FileContentHash.Running();
                var length = 0L;
                var content = string.Empty;

                var name = await held.Directory.WriteNamedAsync(
                    RunDownloads.Begun,
                    async file =>
                    {
                        await using var hashed = new HashedStream(file, hash);
                        await answer.CopyAsync(hashed).ConfigureAwait(false);
                        (content, length) = (hash.Content(), hashed.Written);
                        var named = WebFileName.Of(content, answer.Address, answer.Headers, _run.Mask.HoldsUnescaped);

                        // A path the agent may not read is no answer to it: refused, and nothing kept.
                        return ReadPlace(Path.Combine(directory, named)).Denied is { } denied
                            ? throw new AgentReadRefusedException(denied)
                            : (named, content);
                    },
                    answer.Stop).ConfigureAwait(false);

                kept = (Path.Combine(directory, name), content, length, answer.Headers.GetValueOrDefault("Content-Encoding"));
            }
            catch (Exception ex) when (KnownCauses.FileFailure(ex) && FileHolds.NoRoom(ex))
            {
                unplaced = ex;
                throw;
            }
        }

        WebFetched fetched;

        try
        {
            fetched = await _host.Fetch.FetchAsync(url, new WebFetchAsk { Accept = "*/*", Keep = KeepAsync }, WebGate(AgentTools.WebDownload), cancellationToken).ConfigureAwait(false);
        }
        catch (IOException raised) when (TemporaryBeside.Ending(raised) is AgentReadRefusedException unread)
        {
            // A file begun that could not be taken away is said after it.
            return Answer.Refused(url, unread.Denied with { Reason = TemporaryBeside.Told(unread.Denied.Reason, raised) });
        }
        catch (Exception ex) when (unplaced is not null && KnownCauses.Unplaced(ex))
        {
            // With what else was met as it ended - the web's record, on the same disk - each said once.
            var full = KnownCauses.UnplacedInOtherWords(unplaced, _ => _run.Mask.RedactUnescaped($"'{url}' was not downloaded, for the disk has no room for it in '{directory}': {KnownCauses.EachSaid(ex, static part => part.Message)}"));
            Interlocked.CompareExchange(ref _met, full, null);

            return Answer.Failed(full.Message);
        }

        if (fetched.Denial is { } denied)
        {
            return Answer.Refused(fetched.Address, denied);
        }

        if (fetched.Failure is { } failure)
        {
            return Answer.Failed(_run.Mask.RedactUnescaped($"'{fetched.Address}' was not downloaded: {failure}"));
        }

        var (path, digest, size, encoding) = kept!.Value;
        var unpacked = Flag(input, "unpack") ? await UnpackedAsync(downloads, Path.GetFileName(path), cancellationToken).ConfigureAwait(false) : null;

        return Answer.Done(string.Join('\n',
        [
            $"path: {Said(path)}",
            $"type: {fetched.Type ?? "not said"}{(encoding is null ? string.Empty : $", kept as it was sent, encoded: {EncodingSaid(encoding)}")}",
            $"size: {size.ToString(CultureInfo.InvariantCulture)} bytes",
            $"sha256: {digest}",
            .. unpacked is null ? [] : unpacked.Lines ?? [$"not unpacked: {unpacked.Why}"],
        ]));
    }

    /// <summary>Why the run keeps nothing its agents download, as a sentence with no end; null where it does.</summary>
    /// <param name="cancellationToken">Stops the asking.</param>
    private async Task<string?> NoDownloadsAsync(CancellationToken cancellationToken)
    {
        if (_run.Workspace.Downloads is not { } downloads)
        {
            return "this run's record does not say when it began, so it has no folder of its own to keep a file in";
        }

        // Kept in the main checkout, a file git does not ignore would be committed with whatever is folded next.
        return await SlotIgnored.RefusalAsync(_host.Git, downloads.MainCheckout, $"{HarnessLayout.DownloadsDirectoryName}/{Path.GetFileName(downloads.Directory)}/{WebFileName.Probe}", "what an agent downloads", cancellationToken).ConfigureAwait(false) is { } unignored
            ? unignored.TrimEnd('.')
            : downloads.Refusal(_host.FileSystem);
    }

    /// <summary><c>web_download</c> of a file it kept already, given by its place: unpacked, and no address asked.</summary>
    /// <param name="path">The file, as the call gave it.</param>
    /// <param name="cancellationToken">The hard stop.</param>
    private async Task<Answer> UnpackKeptAsync(string path, CancellationToken cancellationToken)
    {
        if (await NoDownloadsAsync(cancellationToken).ConfigureAwait(false) is { } none)
        {
            return Answer.NotRun($"{none}. Nothing was unpacked.");
        }

        var place = ReadPlace(path);

        if (place.Denied is { } denied)
        {
            return Answer.Refused(path, denied);
        }

        var downloads = _run.Workspace.Downloads!;

        if (HeldDirectory.NamesBelow(downloads.Directory, place.Full!) is not [var name] || !WebFileName.Is(name) || _host.FileSystem.KindOf(place.Full!) != PathKind.File)
        {
            return Answer.NotRun($"'{path}' is no file web_download kept in this run's '{Said(downloads.Directory)}'. Nothing was unpacked.");
        }

        var unpacked = await UnpackedAsync(downloads, name, cancellationToken).ConfigureAwait(false);

        return unpacked.Lines is { } lines ? Answer.Done(string.Join('\n', lines))
            : unpacked.Denied is { } refused ? Answer.Refused(path, refused)
            : Answer.Failed($"'{path}' was not unpacked: {unpacked.Why}");
    }

    /// <summary>
    /// Unpacks a file kept into a new folder beside it (<see cref="ArchiveUnpacking"/>, <see cref="RunDownloads.FolderBesideAsync"/>),
    /// the run's folder held as a download holds it. Whatever refuses or fails it - a disk with no room among it, which the
    /// folder's going gives back - takes the folder away and leaves the file; a stop goes on as the stop it is.
    /// </summary>
    /// <param name="downloads">Where the run's downloads are kept.</param>
    /// <param name="file">The file's name there.</param>
    /// <param name="cancellationToken">The hard stop.</param>
    private async Task<Unpacking> UnpackedAsync(RunDownloads downloads, string file, CancellationToken cancellationToken)
    {
        try
        {
            using var held = downloads.Take(_host.FileSystem);
            var archive = held.Directory.OpenRead(file);

            await using (archive.ConfigureAwait(false))
            {
                var (name, made) = await RunDownloads.FolderBesideAsync(
                    held.Directory,
                    file,
                    named =>
                    {
                        // A folder the agent may not read is no answer to it, as a file's place is none.
                        if (ReadPlace(Path.Combine(downloads.Directory, named)).Denied is { } denied)
                        {
                            throw new AgentReadRefusedException(denied);
                        }
                    },
                    folder => ArchiveUnpacking.IntoAsync(
                        archive,
                        folder,
                        (write, read) => RunDownloads.PassingAsync(held.Directory, write, read),
                        cancellationToken)).ConfigureAwait(false);

                return new Unpacking(
                [
                    $"unpacked: {Said(Path.Combine(downloads.Directory, name))}",
                    $"files: {made.Files.ToString(CultureInfo.InvariantCulture)}, {made.Bytes.ToString(CultureInfo.InvariantCulture)} bytes",
                    .. made.NotMadeSaid is { } left ? [$"not made: {left}"] : Array.Empty<string>(),
                    .. made.NotOnWindowsSaid is { } unnamed ? [$"names Windows cannot hold: {unnamed}"] : Array.Empty<string>(),
                ]);
            }
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            var ended = TemporaryBeside.Ending(ex);
            var why = FileHolds.NoRoom(ended) ? "the disk has no room for what it holds" : ended.Message;

            return new Unpacking(null, TemporaryBeside.Told(why, ex), (ended as AgentReadRefusedException)?.Denied);
        }
    }

    /// <summary>What unpacking a file came to.</summary>
    /// <param name="Lines">What the answer says of what was made; null where nothing was.</param>
    /// <param name="Why">Why nothing was.</param>
    /// <param name="Denied">The rule that refused the folder, where one did.</param>
    private sealed record Unpacking(IReadOnlyList<string>? Lines, string? Why = null, AgentPolicyAnswer.Denied? Denied = null);

    /// <summary>
    /// The refusal of <paramref name="url"/> where it holds a secret, held to the mask as it was asked, before the fetch reads
    /// it: a reading of an address folds its host's case and escapes its characters, past which a secret no longer reads as
    /// itself. Recorded as every decision is; null where it holds none.
    /// </summary>
    /// <param name="tool">The tool that asks, as its records name it.</param>
    /// <param name="url">The address, as the call gave it.</param>
    private async Task<Answer?> SecretAskedAsync(string tool, string url)
    {
        if (!_run.Mask.HoldsUnescaped(url))
        {
            return null;
        }

        Tally.Asked();
        await _records.WebDecidedAsync(tool, "fetch", url, SecretAddress).ConfigureAwait(false);

        return Answer.Refused(url, SecretAddress);
    }

    /// <summary>The content codings registered for HTTP (IANA), by name in any letter case.</summary>
    private static readonly HashSet<string> Codings = new(
        ["aes128gcm", "br", "compress", "dcb", "dcz", "deflate", "exi", "gzip", "identity", "pack200-gzip", "x-compress", "x-gzip", "zstd"],
        StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// What a server says its bytes are encoded in, where every name it gives is a coding registered for HTTP: any other
    /// word is a stranger's, and no part of the tool's own answer.
    /// </summary>
    /// <param name="given">The header, as the server gave it.</param>
    private static string EncodingSaid(string given)
    {
        var codings = given.Split(',', StringSplitOptions.TrimEntries);

        return codings.All(Codings.Contains)
            ? string.Join(", ", codings)
            : "in a way the server did not name";
    }

    /// <summary>A file written through, each byte taken into <paramref name="hash"/> as it is written.</summary>
    private sealed class HashedStream(Stream file, RunningHash hash) : Stream
    {
        /// <summary>How many bytes were written.</summary>
        public long Written { get; private set; }

        public override bool CanRead => false;

        public override bool CanSeek => false;

        public override bool CanWrite => true;

        public override long Length => Written;

        public override long Position { get => Written; set => throw new NotSupportedException(); }

        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            await file.WriteAsync(buffer, cancellationToken).ConfigureAwait(false);
            hash.Append(buffer.Span);
            Written += buffer.Length;
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            file.Write(buffer, offset, count);
            hash.Append(buffer.AsSpan(offset, count));
            Written += count;
        }

        public override void Flush() => file.Flush();

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();
    }

    /// <summary>
    /// What decides, records and bounds each address <paramref name="tool"/> asks, the first and each redirect: refused where
    /// it holds a secret, asked of the policy, recorded before it is asked and as it was answered.
    /// </summary>
    /// <param name="tool">The tool that asks, as its records name it.</param>
    private WebFetchGate WebGate(string tool)
    {
        return new WebFetchGate(
            async address =>
            {
                Tally.Asked();

                var answer = _run.Mask.HoldsUnescaped(address) ? SecretAddress : _policy.Web(address);

                await _records.WebDecidedAsync(tool, "fetch", address, answer).ConfigureAwait(false);

                return answer;
            },
            hop => _records.WebAnsweredAsync(tool, "fetch", hop.Address, hop.Status, hop.Type, hop.Bytes, hop.Failure))
        {
            // An answer's silence ends at the step's stall bound, as a child's does; one that goes on coming is read whole,
            // its wait told where the running operation says everything else.
            Stall = _run.Limits.StallSeconds is { } stall and > 0 ? TimeSpan.FromSeconds(stall) : null,
            Tell = Waits.Told,
        };
    }

    /// <summary>How many characters of a page kept in its call's file are put inside its block at a time.</summary>
    private const int PieceOfAPage = 81920;

    /// <summary>
    /// <c>web_search</c>: the query asked of the step's sources - those it names, else every one - by the harness's own
    /// search, every rule of which is <see cref="Web.Search.HarnessWebSearch"/>'s; each source's part in turn, and a
    /// search none of whose sources answered failed, each part's cause said - its page 1 to the most an int holds, as its
    /// schema holds it. A side-task's search asks one more beside
    /// them: the provider's own, its <c>native</c> part, where the run carries one - asked through the client's loop, as
    /// the run stands when the agent asks.
    /// </summary>
    private async Task<Answer> WebSearchAsync(JsonObject input, CancellationToken cancellationToken)
    {
        var step = _webSearch ?? throw new InvalidOperationException("the runtime offers web_search to a step with no source");
        var search = _host.Search!;
        var query = Text(input, "query")!;
        IReadOnlyList<string>? names = input["sources"] is JsonArray given ? [.. given.Select(name => name!.GetValue<string>())] : null;
        var page = (int)(Number(input, "page") ?? 1);
        var searched = await search.SearchAsync(step, query, names, page, cancellationToken).ConfigureAwait(false);

        if (searched.Refusal is { } refusal)
        {
            return searched.RefusedBy is { } rule
                ? Answer.Refused(query, new AgentPolicyAnswer.Denied(rule, AgentPolicySource.Builtin, refusal))
                : Answer.Failed(refusal);
        }

        if (_native is { } native)
        {
            searched = searched with { Parts = [.. searched.Parts, await NativeAsync(native, step, query, cancellationToken).ConfigureAwait(false)] };
        }

        return searched.Answered ? Answer.Done(searched.Text) : Answer.Failed($"no source answered the search:\n\n{searched.Text}");
    }

    /// <summary>
    /// The provider's own search, asked as one more source of the same search through the client's loop - which asks it
    /// with the entry serving the run, through the gate, and counts what it used - its part recorded as every source's
    /// is; a part that failed never hides the configured sources' answers. The run stopped is no failed part: the stop
    /// goes on as every stop of the run does. The ask is one request of the step's search, refused unasked where the
    /// step's are spent, and each search the provider ran of it counts as a request too: the provider decides them
    /// itself, so they are known only once the ask says how many it ran, and spent then - past the bound where the
    /// provider ran them, for they were made.
    /// </summary>
    /// <param name="native">What asks the provider's own search, as the run stands.</param>
    /// <param name="step">The step's search, whose requests it counts among.</param>
    /// <param name="query">The query, as the agent wrote it.</param>
    /// <param name="cancellationToken">Stops the search.</param>
    private async Task<Web.Search.WebSearchPart> NativeAsync(AgentNativeAsk native, Web.Search.WebSearchStep step, string query, CancellationToken cancellationToken)
    {
        Tally.Asked();

        if (!step.Take())
        {
            var unasked = Web.Search.WebSearchPart.NativeRefused(query, Web.Search.HarnessWebSearch.Spent(step));

            await _records.WebSearchedAsync(unasked).ConfigureAwait(false);

            return unasked;
        }

        var asked = await native(query, cancellationToken).ConfigureAwait(false);

        // Every search the ask ran is a request of the step's search: the ask's own request already counted, the rest are
        // counted here, as the ask says how many it ran.
        step.Made(asked.Searches);

        await _records.WebSearchedAsync(asked.Part).ConfigureAwait(false);

        return asked.Part;
    }

    /// <summary>What records the step's searches: its own records, and its tally of the requests it made.</summary>
    private sealed class SearchRecords(AgentToolRuntime runtime) : Web.Search.IWebSearchRecords
    {
        public Task DecidedAsync(string source, string address, AgentPolicyAnswer answer)
        {
            runtime.Tally.Asked();
            return runtime._records.WebDecidedAsync(AgentTools.WebSearch, source, address, answer);
        }

        public Task AnsweredAsync(string source, WebHop hop)
            => runtime._records.WebAnsweredAsync(AgentTools.WebSearch, source, hop.Address, hop.Status, hop.Type, hop.Bytes, hop.Failure);

        public Task SearchedAsync(Web.Search.WebSearchPart part) => runtime._records.WebSearchedAsync(part);
    }
}
