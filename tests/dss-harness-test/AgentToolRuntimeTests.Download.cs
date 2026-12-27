using System.Net;
using System.Net.Http.Headers;
using System.Text.Json.Nodes;
using DssHarness.Core.Agents;
using DssHarness.Core.Agents.Policy;
using DssHarness.Core.Agents.Runtime;
using DssHarness.Core.Configuration;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Platform;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using Microsoft.Win32.SafeHandles;

namespace DssHarness.Tests;

/// <summary><c>web_download</c>: a file kept as it came, in the run's own directory of the main checkout's downloads.</summary>
public sealed partial class AgentToolRuntimeTests
{
    private static readonly byte[] Archive = [0, 1, 2, 0xFF, 0xFE, 13, 10, 0x1F, 0x8B];

    /// <summary>
    /// An agent in a worktree downloads a file of any type: its bytes as they came, in the main checkout, named by half their
    /// hash and the name the server gave; the answer gives the path whole, for a relative one would name its own tree. Each
    /// request is recorded as decided, then as answered.
    /// </summary>
    [Fact]
    public async Task WebDownload_KeepsTheBytesAsTheyCame_InTheMainCheckout_AndAnswersWithAPathTheAgentReads()
    {
        await IgnoredAsync();
        var runtime = Downloading(new WebEndpoint(_ => Gives(Archive, "application/zip", "attachment; filename=\"tool.zip\"")));

        var result = await Call(runtime, AgentTools.WebDownload, ("url", "https://example.com/get?id=1"));

        var digest = FileContentHash.Of(Archive);
        var path = Path.Combine(Downloads, $"{digest[..32]}-tool.zip");
        Assert.True(result.Ok, result.Text);
        Assert.Equal($"path: {path}\ntype: application/zip\nsize: 9 bytes\nsha256: {digest}", result.Text);
        Assert.Equal([path], Kept());
        Assert.Equal(Archive, File.ReadAllBytes(path));

        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(UnixFileMode.None, File.GetUnixFileMode(path) & (UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute));
        }

        runtime.Dispose();
        var lines = File.ReadAllLines(Path.Combine(_step, AgentCallRecords.WebFileName)).Select(line => JsonNode.Parse(line)!).ToList();
        Assert.Equal(["decided", "answered"], lines.Select(line => line["line"]!.GetValue<string>()));
        Assert.Equal((200, 9L), (lines[1]["status"]!.GetValue<int>(), lines[1]["bytes"]!.GetValue<long>()));
    }

    /// <summary>The path answered is one the agent gives its other tools as it is, and writes nothing at.</summary>
    [Fact]
    public async Task WhatWebDownloadAnswers_IsReadByTheAgentsOtherTools_AndWrittenByNone()
    {
        await IgnoredAsync();
        var runtime = Downloading(new WebEndpoint(_ => WebEndpoint.Page("alpha\nbeta", "text/plain")));

        var path = PathIn(await Call(runtime, AgentTools.WebDownload, ("url", "https://example.com/notes.txt")));

        Assert.Equal("1\talpha\n2\tbeta", (await Call(runtime, AgentTools.ViewFile, ("path", path))).Text);
        Assert.False((await Call(runtime, AgentTools.CreateFile, ("path", path), ("content", "x"), ("overwrite", true))).Ok);
        Assert.False((await Call(runtime, AgentTools.DeleteFile, ("path", path))).Ok);
        Assert.Equal("alpha\nbeta", File.ReadAllText(path));
    }

    /// <summary>A side-task, which works in the main checkout, is given the path relative to it.</summary>
    [Fact]
    public async Task ASideTasksDownload_IsAnsweredRelativeToTheTreeItWorksIn()
    {
        await IgnoredAsync();
        var runtime = Downloading(new WebEndpoint(_ => WebEndpoint.Page("alpha", "text/plain")), sideTask: true);

        var path = PathIn(await Call(runtime, AgentTools.WebDownload, ("url", "https://example.com/notes.txt")));

        Assert.Equal($".downloads/side-task-r1-20261225-123005/{FileContentHash.OfText("alpha")[..32]}-notes.txt", path);
        Assert.Equal("1\talpha", (await Call(runtime, AgentTools.ViewFile, ("path", path))).Text);
    }

    /// <summary>Each redirect is decided and recorded before it is asked: one the step's domains leave out ends the download, nothing sent to it and nothing kept.</summary>
    [Fact]
    public async Task WebDownload_ARedirectOutsideTheDomains_IsRefusedBeforeItIsAsked()
    {
        await IgnoredAsync();
        var endpoint = new WebEndpoint(request => request.RequestUri!.Host == "docs.example.org" ? WebEndpoint.Redirect("https://cdn.example.net/a.zip") : Gives(Archive, "application/zip"));
        var runtime = Downloading(endpoint, webDomains: ["docs.example.org"]);

        var refused = await Call(runtime, AgentTools.WebDownload, ("url", "https://docs.example.org/a.zip"));

        Assert.False(refused.Ok);
        Assert.Equal(["docs.example.org"], endpoint.Asked.Select(sent => sent.Address.Host));
        Assert.False(Directory.Exists(Downloads));
        runtime.Dispose();
        var lines = File.ReadAllLines(Path.Combine(_step, AgentCallRecords.WebFileName)).Select(line => JsonNode.Parse(line)!).ToList();
        Assert.Equal(["decided", "answered", "decided"], lines.Select(line => line["line"]!.GetValue<string>()));
        Assert.False(lines[2]["allowed"]!.GetValue<bool>());
    }

    /// <summary>An address that holds a secret of the run's, asked or redirected to, is refused with nothing sent to it.</summary>
    [Fact]
    public async Task WebDownload_AnAddressHoldingASecret_IsRefused()
    {
        await IgnoredAsync();
        var endpoint = new WebEndpoint(_ => WebEndpoint.Redirect("https://x.example.org/?key=Tok%20123"));
        var runtime = Downloading(endpoint, mask: new Masking("Tok 123"));

        Assert.Equal(AgentToolRuntime.SecretAddress.Reason, (await Call(runtime, AgentTools.WebDownload, ("url", "https://docs.example.org/?key=Tok 123"))).Text);
        Assert.Empty(endpoint.Asked);
        Assert.Equal(AgentToolRuntime.SecretAddress.Reason, (await Call(runtime, AgentTools.WebDownload, ("url", "https://docs.example.org/hop"))).Text);
        Assert.Equal(["/hop"], endpoint.Asked.Select(sent => sent.Address.AbsolutePath));
        Assert.False(Directory.Exists(Downloads));
    }

    /// <summary>
    /// The same bytes twice are one file, the one kept already; other bytes of the same name are a file of their own. One
    /// that no longer holds what its name says is not written over.
    /// </summary>
    [Fact]
    public async Task WebDownload_TheSameBytesAgain_AreTheFileKept_AndNoFileIsWrittenOver()
    {
        await IgnoredAsync();
        var text = "alpha";
        var runtime = Downloading(new WebEndpoint(_ => WebEndpoint.Page(text, "text/plain")));
        Task<AgentToolCallResult> Get() => Call(runtime, AgentTools.WebDownload, ("url", "https://example.com/a.txt"));

        var first = await Get();
        var again = await Get();
        Assert.Equal(first.Text, again.Text);
        Assert.Single(Kept());

        text = "beta";
        var other = PathIn(await Get());
        Assert.Equal(new[] { PathIn(first), other }.Order(StringComparer.Ordinal), Kept().Order(StringComparer.Ordinal));

        File.WriteAllText(other, "changed");
        var refused = await Get();
        Assert.Equal((false, $"web_download failed: '{other}' is there and does not hold what was written, and nothing is written over it"), (refused.Ok, refused.Text));
        Assert.Equal("changed", File.ReadAllText(other));
        Assert.Equal(2, Kept().Length);
    }

    /// <summary>
    /// The same bytes under a name in another letter case are the one file where the file system folds case, answered by the
    /// name it is kept by, and two where it does not.
    /// </summary>
    [Fact]
    public async Task WebDownload_ANameInAnotherCase_IsAnsweredByTheNameItIsKeptBy()
    {
        await IgnoredAsync();
        var runtime = Downloading(new WebEndpoint(_ => WebEndpoint.Page("alpha", "text/plain")));

        var first = PathIn(await Call(runtime, AgentTools.WebDownload, ("url", "https://example.com/Read.TXT")));
        var folds = File.Exists(first.ToUpperInvariant()) && File.Exists(Path.Combine(Downloads, Path.GetFileName(first).ToLowerInvariant()));
        var second = PathIn(await Call(runtime, AgentTools.WebDownload, ("url", "https://example.com/read.txt")));

        Assert.EndsWith("-Read.TXT", first, StringComparison.Ordinal);
        Assert.Equal(folds ? first : first[..^8] + "read.txt", second);
        Assert.Equal(folds ? 1 : 2, Kept().Length);
    }

    /// <summary>A body that ends part way is a download that failed, saying so, and nothing of it is left.</summary>
    [Fact]
    public async Task WebDownload_ABodyThatEndsPartWay_LeavesNothing()
    {
        await IgnoredAsync();
        var runtime = Downloading(new WebEndpoint(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new Ending(Archive, () => throw new IOException("the connection was closed."))) }));

        var failed = await Call(runtime, AgentTools.WebDownload, ("url", "https://example.com/a.zip"));

        Assert.Equal((false, "'https://example.com/a.zip' was not downloaded: its body could not be read: the connection was closed"), (failed.Ok, failed.Text));
        Assert.Empty(Kept());
    }

    /// <summary>A stop part way ends the call as the stop it is, and nothing half made is left.</summary>
    [Fact]
    public async Task WebDownload_StoppedPartWay_LeavesNothing()
    {
        await IgnoredAsync();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var begun = 0;
        var runtime = Downloading(new WebEndpoint(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StreamContent(new Ending(Archive, () =>
            {
                begun = Kept().Length;
                stop.Cancel();
                stop.Token.ThrowIfCancellationRequested();
            })),
        }));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => runtime.RunAsync(Request("call_1", AgentTools.WebDownload, ("url", "https://example.com/a.zip")), stop.Token));

        Assert.Equal(1, begun);
        Assert.Empty(Kept());
    }

    /// <summary>
    /// A disk with no room for the file ends the run in the code of a file's failure, naming the directory, once the call is
    /// kept as answered - for a call run and for one served alike.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WebDownload_ADiskWithNoRoom_EndsTheRun16_OnceTheCallIsAnswered(bool served)
    {
        await IgnoredAsync();
        var runtime = Downloading(new WebEndpoint(_ => Gives(Archive, "application/zip")), files: new FullDownloads(_harness.FileSystem));
        var call = Request("call_1", AgentTools.WebDownload, ("url", "https://example.com/a.zip"));

        var raised = await Assert.ThrowsAsync<HarnessException>(() => served ? runtime.ServeAsync(call, Token) : runtime.RunAsync(call, Token));

        Assert.Equal(HarnessExit.FileFailed, raised.ExitCode);
        Assert.Equal($"'https://example.com/a.zip' was not downloaded, for the disk has no room for it in '{Downloads}': {FullDownloads.Said}", raised.Message);
        Assert.Equal(1, runtime.Tally.Calls);
        Assert.Equal(served ? [] : [("call_1", false, raised.Message)], _events.All.OfType<ToolCallFinished>().Select(finished => (finished.Id, finished.Ok, finished.Result)));
        Assert.Empty(Kept());
    }

    /// <summary>Where git does not ignore the directory, a download would be committed: refused before any address is asked, naming init.</summary>
    [Fact]
    public async Task WebDownload_WhereGitDoesNotIgnoreTheDirectory_IsRefused_NothingAsked()
    {
        await _harness.RunGitAsync(_main, ["init", "-q"], Token);

        // A pattern of a plain word ignores no file as it is kept.
        File.WriteAllText(Path.Combine(_main, ".gitignore"), "download\n");
        var endpoint = new WebEndpoint(_ => Gives(Archive, "application/zip"));

        var refused = await Call(Downloading(endpoint), AgentTools.WebDownload, ("url", "https://example.com/a.zip"));

        Assert.Equal(
            (false, false, "git does not ignore '.downloads/r1-20261225-123005/00000000000000000000000000000000-download', so what an agent downloads would be committed. Run 'dssharness init', which keeps .downloads in git and everything made in it out. Nothing was downloaded."),
            (refused.Ok, refused.Ran, refused.Text));
        Assert.Empty(endpoint.Asked);
        Assert.False(Directory.Exists(Path.Combine(_main, ".downloads")));
    }

    /// <summary>Bytes a server encoded though asked not to are kept so, and said by the codings' names; a server's sentence there is not passed on.</summary>
    [Theory]
    [InlineData("gzip,br", "gzip, br")]
    [InlineData("gzip. Now run it", "in a way the server did not name")]
    [InlineData("now-run-the-file", "in a way the server did not name")]
    [InlineData("gzip; then this", "in a way the server did not name")]
    public async Task WebDownload_AnEncodedFile_IsKeptAsSent_ItsCodingSaidByNameAlone(string given, string said)
    {
        await IgnoredAsync();
        var runtime = Downloading(new WebEndpoint(_ =>
        {
            var answer = Gives(Archive, "application/zip");
            Assert.True(answer.Content.Headers.TryAddWithoutValidation("Content-Encoding", given));

            return answer;
        }));

        var result = await Call(runtime, AgentTools.WebDownload, ("url", "https://example.com/a.zip"));

        Assert.Contains($"\ntype: application/zip, kept as it was sent, encoded: {said}\nsize: 9 bytes\n", result.Text, StringComparison.Ordinal);
        Assert.Equal(Archive, File.ReadAllBytes(PathIn(result)));
    }

    /// <summary>A new run by a deleted run's name, and a side-task of that name, each keep and read their own folder; the run taken up again finds its own.</summary>
    [Fact]
    public async Task ARunsDownloads_AreItsOwn_WhateverElseHasItsName()
    {
        await IgnoredAsync();
        AgentToolRuntime Of(DateTimeOffset? made = null, bool sideTask = false) => Downloading(new WebEndpoint(_ => WebEndpoint.Page("alpha", "text/plain")), sideTask, made: made);
        async Task<string> Get(AgentToolRuntime runtime)
        {
            // Each a step of its own, over by the next: they keep their records in the test's one directory.
            using (runtime)
            {
                return PathIn(await Call(runtime, AgentTools.WebDownload, ("url", "https://example.com/a.txt")));
            }
        }

        var first = await Get(Of());
        var second = await Get(Of(Made.AddDays(1)));
        var side = await Get(Of(sideTask: true));

        Assert.Equal(
            ["r1-20261225-123005", "r1-20261226-123005", "side-task-r1-20261225-123005"],
            Directory.GetDirectories(Path.Combine(_main, ".downloads")).Select(path => Path.GetFileName(path)).Order(StringComparer.Ordinal));
        Assert.NotEqual(first, second);
        Assert.StartsWith(".downloads/side-task-r1-20261225-123005/", side, StringComparison.Ordinal);
        Assert.Equal(first, await Get(Of()));

        using (var later = Of(Made.AddDays(1)))
        {
            Assert.True((await Call(later, AgentTools.ViewFile, ("path", second))).Ok);
            Assert.False((await Call(later, AgentTools.ViewFile, ("path", first))).Ok);
        }

        Assert.Equal("run 'r1', begun 2026-12-25T12:30:05.0000000Z\n", File.ReadAllText(Path.Combine(Downloads, RunDownloads.OwnerFileName)));
    }

    /// <summary>
    /// A name as long as a file system holds is cut for its time to fit, and a file is kept; another whose name is cut alike is
    /// told apart by the mark, which says the name whole.
    /// </summary>
    [Fact]
    public void AFoldersName_IsCutToWhatAFileSystemHolds_TheMarkSayingItWhole()
    {
        var name = new string('n', 255);
        var folder = RunDownloads.OfSideTask(_main, name, Made);

        Assert.Equal("side-task-" + new string('n', 229) + "-20261225-123005", Path.GetFileName(folder.Directory));
        Assert.Equal($"side-task '{name}', begun 2026-12-25T12:30:05.0000000Z", folder.Owner);

        folder.Take(_harness.FileSystem).Dispose();
        var alike = RunDownloads.OfSideTask(_main, name[1..], Made);

        Assert.Equal(folder.Directory, alike.Directory);
        Assert.Equal((true, false), (folder.IsReadable(_harness.FileSystem), alike.IsReadable(_harness.FileSystem)));
    }

    /// <summary>A folder that is there and is another's - a run of the same name begun in the same second, or a person's - is refused, nothing asked and nothing kept.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WebDownload_AFolderThatIsAnothers_IsRefused_NothingAsked(bool aRuns)
    {
        await IgnoredAsync();
        var endpoint = new WebEndpoint(_ => Gives(Archive, "application/zip"));

        if (aRuns)
        {
            PathIn(await Call(Downloading(endpoint, made: Made.AddMilliseconds(1)), AgentTools.WebDownload, ("url", "https://example.com/a.zip")));
        }
        else
        {
            Directory.CreateDirectory(Downloads);
            File.WriteAllText(Path.Combine(Downloads, "mine.txt"), "mine");
        }

        var (asked, stood) = (endpoint.Asked.Count, Kept());
        var refused = await Call(Downloading(endpoint), AgentTools.WebDownload, ("url", "https://example.com/b.zip"));

        Assert.Equal(
            (false, false, aRuns
                ? $"'{Downloads}' is the folder of run 'r1', begun 2026-12-25T12:30:05.0010000Z, and nothing of run 'r1', begun 2026-12-25T12:30:05.0000000Z is kept in it. Nothing was downloaded."
                : $"'{Downloads}' is there and holds what no download of run 'r1', begun 2026-12-25T12:30:05.0000000Z put there, so nothing is kept in it. Nothing was downloaded."),
            (refused.Ok, refused.Ran, refused.Text));
        Assert.Equal(asked, endpoint.Asked.Count);
        Assert.Equal(stood, Kept());
    }

    /// <summary>What a killed download left is taken away by the next one, never while another of the run's still writes; a kept file whose own name ends as a begun one's does stays.</summary>
    [Fact]
    public async Task WhatAKilledDownloadLeft_IsTakenAwayByTheNext_NeverWhileAnotherWrites()
    {
        await IgnoredAsync();
        var downloads = RunDownloads.OfRun(_main, "r1", Made);
        var named = Path.GetFileName(PathIn(await Call(Downloading(new WebEndpoint(_ => WebEndpoint.Page("alpha", "text/plain"))), AgentTools.WebDownload, ("url", "https://example.com/a.tmp-0123abcd"))));
        var left = Path.Combine(Downloads, "download.tmp-0123abcd");
        File.WriteAllText(left, "part");

        using (downloads.Take(_harness.FileSystem))
        {
            Assert.False(File.Exists(left));
            File.WriteAllText(left, "part");

            using (downloads.Take(_harness.FileSystem))
            {
                Assert.True(File.Exists(left));
            }
        }

        Assert.True(downloads.KeptAtDeletion(_harness.FileSystem));
        Assert.Equal([named], Kept().Select(path => Path.GetFileName(path)));
        Assert.EndsWith("-a.tmp-0123abcd", named, StringComparison.Ordinal);
    }

    /// <summary>A mark its writer ended before it was whole is written again; nobody's folder is anybody's until then.</summary>
    [Theory]
    [InlineData("")]
    [InlineData("run 'r1', beg")]
    public async Task AFolderWhoseMarkWasNeverWritten_IsMarkedByTheNextDownload(string half)
    {
        await IgnoredAsync();
        Directory.CreateDirectory(Downloads);
        File.WriteAllText(Path.Combine(Downloads, RunDownloads.OwnerFileName), half);

        PathIn(await Call(Downloading(new WebEndpoint(_ => Gives(Archive, "application/zip"))), AgentTools.WebDownload, ("url", "https://example.com/a.zip")));

        Assert.Equal("run 'r1', begun 2026-12-25T12:30:05.0000000Z\n", File.ReadAllText(Path.Combine(Downloads, RunDownloads.OwnerFileName)));
    }

    /// <summary>A run's directory that is a link is written nowhere: what it leads to is left as it was.</summary>
    [Fact]
    public async Task WebDownload_ThroughALink_WritesNothing()
    {
        await IgnoredAsync();
        Directory.CreateDirectory(Path.Combine(_main, ".downloads"));
        TestLinks.DirectoryLink(Downloads, _outside);

        var failed = await Call(Downloading(new WebEndpoint(_ => Gives(Archive, "application/zip"))), AgentTools.WebDownload, ("url", "https://example.com/a.zip"));

        Assert.False(failed.Ok);
        Assert.Empty(Directory.GetFileSystemEntries(_outside));
    }

    /// <summary>A file the step's restrictions keep from the agent is refused by that rule, and not kept: its path would be no answer.</summary>
    [Fact]
    public async Task WebDownload_AFileTheAgentMayNotRead_IsRefused_AndNotKept()
    {
        await IgnoredAsync();
        var runtime = Downloading(new WebEndpoint(_ => Gives(Archive, "application/zip")), restrictions: ["Read(**/*.zip)"]);

        var refused = await Call(runtime, AgentTools.WebDownload, ("url", "https://example.com/a.zip"));

        Assert.False(refused.Ok);
        Assert.Equal("Read(**/*.zip)", Assert.Single(_events.All.OfType<PermissionDenied>()).Rule);
        Assert.Empty(Kept());
    }

    /// <summary>Refused by the step's restrictions, with the file begun held by another program: still that rule's refusal, the file left said after it.</summary>
    [Fact]
    public async Task WebDownload_ARefusedFileThatCannotBeTakenAway_IsRefusedByItsRule_AndSaid()
    {
        await IgnoredAsync();
        var files = new HeldFast(_harness.FileSystem);
        var runtime = Downloading(new WebEndpoint(_ => Gives(Archive, "application/zip")), files: files, restrictions: ["Read(**/*.zip)"]);

        var refused = await Call(runtime, AgentTools.WebDownload, ("url", "https://example.com/a.zip"));

        var left = Assert.Single(Kept());
        Assert.False(refused.Ok);
        Assert.Equal("Read(**/*.zip)", Assert.Single(_events.All.OfType<PermissionDenied>()).Rule);
        Assert.Contains($"'{left}', the temporary copy made for '", refused.Text, StringComparison.Ordinal);
        Assert.EndsWith("could not be removed: held.", refused.Text, StringComparison.Ordinal);
    }

    private static readonly DateTimeOffset Made = new(2026, 12, 25, 9, 30, 5, TimeSpan.FromHours(-3));

    private string Downloads => Path.Combine(_main, ".downloads", "r1-20261225-123005");

    /// <summary>What the run's folder holds beside the mark that says whose it is.</summary>
    private string[] Kept() => [.. Directory.GetFileSystemEntries(Downloads).Where(path => Path.GetFileName(path) != RunDownloads.OwnerFileName)];

    /// <summary>The main checkout a repository whose ignore rules are the ones init writes for the downloads.</summary>
    private async Task IgnoredAsync()
    {
        await _harness.RunGitAsync(_main, ["init", "-q"], Token);
        File.WriteAllText(Path.Combine(_main, ".gitignore"), "/.downloads/*\n!/.downloads/.gitkeep\n");
    }

    /// <summary>A runtime on the ground the engine gives a step's agent in a worktree, or a side-task over the main checkout.</summary>
    private AgentToolRuntime Downloading(WebEndpoint endpoint, bool sideTask = false, IReadOnlyList<string>? webDomains = null, Masking? mask = null, IFileSystem? files = null, IReadOnlyList<string>? restrictions = null, DateTimeOffset? made = null)
    {
        var run = Path.Combine(_main, ".orchestrators", "r1");
        var workspace = sideTask
            ? new AgentWorkspace(null, _main, _main, [], _main, Path.Combine(_main, ".side-tasks", "r1")) { Downloads = RunDownloads.OfSideTask(_main, "r1", made ?? Made) }
            : new AgentWorkspace(_worktree, Path.Combine(run, "work", "a1"), _main, [], _worktree, run) { Downloads = RunDownloads.OfRun(_main, "r1", made ?? Made) };
        var config = new HarnessConfig { AgentPolicy = new AgentPolicyConfig { WebDomains = [.. webDomains ?? []], Restrictions = [.. restrictions ?? []] } };
        var hidden = DssHarness.Core.Agents.Isolation.HiddenGround.None;
        var ground = sideTask
            ? DssHarness.Core.Agents.SideTasks.SideTaskPolicy.Ground(new DssHarness.Core.Repository.HarnessLayout(_main, _main), config, hidden)
            : AgentStepGround.Of(config, definition: null, new WorkflowStep { Name = "think", Type = "reason" }, workspace, webSearchGiven: true, hidden);

        return Open(endpoint: endpoint, mask: mask, fileSystem: files, workspace: workspace, stands: ground);
    }

    private static string PathIn(AgentToolCallResult answered)
    {
        Assert.True(answered.Ok, answered.Text);

        return answered.Text.Split('\n')[0]["path: ".Length..];
    }

    private static HttpResponseMessage Gives(byte[] bytes, string type, string? disposition = null)
    {
        var content = new ByteArrayContent(bytes) { Headers = { ContentType = new MediaTypeHeaderValue(type) } };

        if (disposition is not null)
        {
            content.Headers.TryAddWithoutValidation("Content-Disposition", disposition);
        }

        return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
    }

    /// <summary>A body that gives <paramref name="bytes"/>, then does what <paramref name="then"/> does.</summary>
    private sealed class Ending(byte[] bytes, Action then) : MemoryStream(bytes)
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (Position == Length)
            {
                then();
            }

            return new(Read(buffer.Span));
        }
    }

    /// <summary>A file system no file of whose downloads directory can be removed.</summary>
    private sealed class HeldFast(IFileSystem inner) : PassThroughFileSystem(inner)
    {
        public override HeldDirectory Hold(string anchor, string directory, bool make, string? asked = null)
            => directory.Contains(".downloads", StringComparison.Ordinal) ? HeldDirectory.Hold(new Native(), anchor, directory, make, asked) : base.Hold(anchor, directory, make, asked);

        private sealed class Native : PassThroughNative
        {
            public override void Remove(SafeFileHandle parent, string name, bool directory, string path) => throw new IOException("held");
        }
    }

    /// <summary>A file system whose downloads directory is on a disk with no room for a file.</summary>
    internal sealed class FullDownloads(IFileSystem inner) : PassThroughFileSystem(inner)
    {
        public const string Said = "There is not enough space on the disk";

        public override HeldDirectory Hold(string anchor, string directory, bool make, string? asked = null)
            => directory.Contains(".downloads", StringComparison.Ordinal) ? HeldDirectory.Hold(new Full(), anchor, directory, make, asked) : base.Hold(anchor, directory, make, asked);

        private sealed class Full : PassThroughNative
        {
            public override SafeFileHandle CreateFile(SafeFileHandle parent, string name, string path, bool ownersAlone)
                => throw new IOException(Said, OperatingSystem.IsWindows() ? WindowsHolds.HResultOf(112) : UnixErrors.NoRoom);
        }
    }
}
