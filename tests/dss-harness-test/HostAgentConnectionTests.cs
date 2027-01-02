using System.Text;
using System.Text.Json;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;
using DssHarness.Core.Sync;

namespace DssHarness.Tests;

/// <summary>
/// One connection to a host that carries all a transport asks of it (<see cref="HostAgentConnection"/>): this build's own
/// agent, in a process of its own, is the host's in each.
/// </summary>
public sealed class HostAgentConnectionTests
{
    /// <summary>
    /// A file of many pieces, sent and read back, and the requests around it, are one connection: over ssh a login and a start
    /// of the host's tool, which cost more than a piece's bytes. Red where each request was a connection of its own.
    /// </summary>
    [Fact]
    public async Task AFileOfManyPieces_AndAllElseAskedOfTheHost_CrossOverOneConnection()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var root = temp.Combine("copy");
        var harness = new HarnessFactory();
        var asked = new AskedOperations(new HostCommandRunner(harness.ProcessRunner));
        var large = Bytes(200);

        await using (var transport = SyncKit.AgentHere(harness, pieceBytes: 4, asked))
        {
            await transport.CreateRootAsync(root, cancellationToken: token);
            await transport.WriteFileAsync(root, "big.bin", large, null, token);
            Assert.Equal(large, (await SyncPieces.ReadWholeAsync(transport, root, "big.bin", token)).Contents);
            Assert.True(await transport.RootExistsAsync(root, token));
        }

        Assert.Equal(large, await File.ReadAllBytesAsync(Path.Combine(root, "big.bin"), token));
        Assert.Equal((50, 50), (Count(asked, SyncServe.WritePiece), Count(asked, SyncServe.Read)));
        Assert.Equal(1, asked.Connections);
    }

    /// <summary>
    /// A stop that comes while the connection opens is seen by what opens it at once, before its first request is waited for: else a
    /// wait between two tries of a host goes on past it, and another try is made. Red where the stop is tied once the connection is open.
    /// </summary>
    [Fact]
    public async Task AStopAsTheConnectionOpens_IsSeenByWhatOpensIt()
    {
        using var stop = new CancellationTokenSource();
        var seen = false;
        var ask = Ask("n-1");

        await using var connection = new HostAgentConnection(
            ask,
            "dssharness",
            (_, _, stopped) =>
            {
                stop.Cancel();
                seen = stopped.IsCancellationRequested;
                return Task.FromCanceled<ProcessResult>(stop.Token);
            },
            stop.Token);

        Assert.True(seen);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => connection.AskAsync(ask, stop.Token));
    }

    /// <summary>
    /// Every order in which the command's stop, the answer's two ends and the connection's end can come before the request is looked at, each
    /// made by hand and no time waited: what the request is told as, and that a connection that ended, or that a stop has ending, takes no
    /// other. An answer a stop came beside is the stop's; a request never answered ends as its connection did. Red where the answer is looked at
    /// before the stop, where the stop is tied once the connection is open, and where a connection that is ending takes the next request.
    /// </summary>
    /// <param name="order">What came, in order: stop; answer, its end on both streams; output or error, its end on one; stopped, the connection's end by the stop; lost, its end by itself.</param>
    /// <param name="told">What the request is told as.</param>
    /// <param name="takes">Whether the connection takes another request then.</param>
    [Theory]
    [InlineData("answer", "answered", true)]
    [InlineData("answer lost", "answered", false)]
    [InlineData("answer stop", "stopped", false)]
    [InlineData("stop answer", "stopped", false)]
    [InlineData("answer stop stopped", "stopped", false)]
    [InlineData("answer stop lost", "stopped", false)]
    [InlineData("answer lost stop", "stopped", false)]
    [InlineData("stop answer stopped", "stopped", false)]
    [InlineData("stop answer lost", "stopped", false)]
    [InlineData("stop stopped", "stopped", false)]
    [InlineData("stop stop stopped", "stopped", false)]
    [InlineData("stop lost", "lost", false)]
    [InlineData("lost", "lost", false)]
    [InlineData("lost stop", "lost", false)]
    [InlineData("output stop error stopped", "stopped", false)]
    [InlineData("error stop stopped", "stopped", false)]
    [InlineData("error lost", "lost", false)]
    public async Task AStopAnAnswerAndTheConnectionsEnd_InEveryOrder_TellTheRequestOneWay(string order, string told, bool takes)
    {
        using var stop = new CancellationTokenSource();
        var ending = new TaskCompletionSource<ProcessResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var ask = Ask("n-1");
        var seen = true;

        await using var connection = new HostAgentConnection(
            ask,
            "dssharness",
            (command, _, stopped) =>
            {
                command.OnErrorLine!(HostAgentProtocol.StartedLine("n-1"));

                foreach (var came in order.Split(' '))
                {
                    switch (came)
                    {
                        case "stop":
                            stop.Cancel();
                            seen &= stopped.IsCancellationRequested;
                            break;
                        case "stopped":
                            ending.SetCanceled(stopped);
                            break;
                        case "lost":
                            ending.SetResult(HostResults.Lost());
                            break;
                        default:
                            if (came is "answer" or "output")
                            {
                                command.OnOutputLine!(HostAgentProtocol.CompletionLine("n-1", HarnessExit.Success));
                            }

                            if (came is "answer" or "error")
                            {
                                command.OnErrorLine!(HostAgentProtocol.CompletionLine("n-1", HarnessExit.Success));
                            }

                            break;
                    }
                }

                return ending.Task;
            },
            stop.Token);

        var asking = connection.AskAsync(ask, stop.Token);

        // A stop whose end has not come: the request waits for it, so it is over by the time the request is told.
        if (told == "stopped" && !ending.Task.IsCompleted)
        {
            Assert.False(asking.IsCompleted);
            ending.SetCanceled(stop.Token);
        }

        string ends;

        try
        {
            await asking;
            ends = ask.Finished is null ? "lost" : "answered";
        }
        catch (OperationCanceledException)
        {
            ends = "stopped";
        }

        Assert.Equal((told, takes, true), (ends, connection.TakesRequests, seen));

        // What is still open ends as its input does.
        ending.TrySetResult(HostResults.Lost());
    }

    /// <summary>
    /// A stop is its own request's alone: one that comes once its request was answered and told, twice over, leaves the connection to the next, which
    /// another command's part asks; and the next's own stop, there as it is asked, ends it and the connection. Red where a request's stop is tied
    /// for longer than the request.
    /// </summary>
    [Fact]
    public async Task AStopAfterItsRequestWasTold_LeavesTheNextAlone_WhoseOwnEndsIt()
    {
        using var first = new CancellationTokenSource();
        using var second = new CancellationTokenSource();
        var ending = new TaskCompletionSource<ProcessResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        HostCommand? opened = null;
        var (one, two, three) = (Ask("n-1"), Ask("n-2"), Ask("n-3"));

        await using var connection = new HostAgentConnection(
            one,
            "dssharness",
            (command, _, stopped) =>
            {
                opened = command;
                stopped.Register(() => ending.TrySetCanceled(stopped));
                Answer(command, "n-1");
                return ending.Task;
            },
            first.Token);

        Assert.Null(await connection.AskAsync(one, first.Token));
        first.Cancel();
        first.Cancel();
        Assert.True(connection.TakesRequests);

        var asking = connection.AskAsync(two, TestContext.Current.CancellationToken);
        Answer(opened!, "n-2");
        Assert.Null(await asking);

        second.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => connection.AskAsync(three, second.Token));
        Assert.False(connection.TakesRequests);

        static void Answer(HostCommand command, string nonce)
        {
            command.OnErrorLine!(HostAgentProtocol.StartedLine(nonce));
            command.OnOutputLine!(HostAgentProtocol.CompletionLine(nonce, HarnessExit.Success));
            command.OnErrorLine!(HostAgentProtocol.CompletionLine(nonce, HarnessExit.Success));
        }
    }

    /// <summary>
    /// A stop that came between two requests ends the next before it is sent, and the connection stands for the one after it. Red where a request is
    /// written though its command was stopped, or the connection is given up for one that never crossed it.
    /// </summary>
    [Fact]
    public async Task AStopBetweenTwoRequests_SendsNothing_AndLeavesTheConnection()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(token);
        var harness = new HarnessFactory();
        var asked = new AskedOperations(new HostCommandRunner(harness.ProcessRunner));

        await using var transport = SyncKit.AgentHere(harness, hosts: asked);

        Assert.True(await transport.RootExistsAsync(temp.Path, stop.Token));
        stop.Cancel();
        var stopped = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => transport.RootExistsAsync(temp.Path, stop.Token));
        Assert.True(HostOutages.NeverServed(stopped));
        Assert.True(await transport.RootExistsAsync(temp.Path, token));

        Assert.Equal((1, 2), (asked.Connections, asked.Operations.Count));
    }

    private static HostAgentAsk Ask(string nonce)
        => new(new HostAgentRequest { Kind = HostAgentRequestKind.Run, Nonce = nonce, Arguments = ["sync-serve"], Further = true }, _ => { }, _ => { });

    /// <summary>
    /// A request the host refuses ends itself alone, in its own words: the next is served over the same connection, and says
    /// nothing of the one before. Red where a refusal ended the connection, or stayed in what the next one is told by.
    /// </summary>
    [Fact]
    public async Task ARequestTheHostRefuses_EndsItselfAlone()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var harness = new HarnessFactory();
        var asked = new AskedOperations(new HostCommandRunner(harness.ProcessRunner));

        temp.WriteFile("a.txt", "a");

        await using var transport = SyncKit.AgentHere(harness, hosts: asked);

        Assert.True(await transport.RootExistsAsync(temp.Path, token));

        var first = await Assert.ThrowsAsync<HarnessException>(() => transport.ReadFileAsync(temp.Path, "gone.txt", 0, 4, token));
        var second = await Assert.ThrowsAsync<HarnessException>(() => transport.ReadFileAsync(temp.Path, "none.txt", 0, 4, token));

        Assert.Equal((HarnessExit.Refused, HarnessExit.Refused), (first.ExitCode, second.ExitCode));
        Assert.Contains("'gone.txt'", first.Message, StringComparison.Ordinal);
        Assert.Contains("'none.txt'", second.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("gone.txt", second.Message, StringComparison.Ordinal);
        Assert.Equal("a"u8.ToArray(), (await transport.ReadFileAsync(temp.Path, "a.txt", 0, 4, token)).Bytes);
        Assert.Equal(1, asked.Connections);
    }

    /// <summary>
    /// A stop ends the connection with the request under way, and the next request opens another once nothing of the stopped one
    /// runs there. Red where a stopped request's connection was used again, or its end left the transport unable to ask.
    /// </summary>
    [Fact]
    public async Task AStop_EndsTheConnection_AndTheNextRequestOpensAnother()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(token);
        var harness = new HarnessFactory();
        var asked = new AskedOperations(new HostCommandRunner(harness.ProcessRunner))
        {
            OnAsked = nth =>
            {
                if (nth == 2)
                {
                    stop.Cancel();
                }
            },
        };

        await using var transport = SyncKit.AgentHere(harness, hosts: asked);

        Assert.True(await transport.RootExistsAsync(temp.Path, token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => transport.RootExistsAsync(temp.Path, stop.Token));
        Assert.True(await transport.RootExistsAsync(temp.Path, token));

        // The first, the wait for the stopped one's agent to end, and the one opened after it.
        Assert.Equal(3, asked.Connections);
    }

    /// <summary>
    /// Requests asked at once of one transport go over its connection one after another, each answered by its own answer.
    /// Red where two were written together: the answers of one were read as the other's.
    /// </summary>
    [Fact]
    public async Task RequestsAskedAtOnce_AreServedOneAfterAnother_EachWithItsOwnAnswer()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var harness = new HarnessFactory();
        var asked = new AskedOperations(new HostCommandRunner(harness.ProcessRunner));

        for (var file = 0; file < 8; file++)
        {
            temp.WriteFile($"f{file}", $"held by {file}");
        }

        await using var transport = SyncKit.AgentHere(harness, hosts: asked);

        var read = await Task.WhenAll(Enumerable.Range(0, 8).Select(file => transport.ReadFileAsync(temp.Path, $"f{file}", 0, 64, token)));

        Assert.Equal(Enumerable.Range(0, 8).Select(file => $"held by {file}"), read.Select(each => Encoding.UTF8.GetString(each.Bytes)));
        Assert.Equal(1, asked.Connections);
    }

    /// <summary>
    /// One process serves a sync's operations one after another as as many processes did: what an operation made is seen by the
    /// next, with nothing remembered of before. Red where a service kept what it had read for the request before.
    /// </summary>
    [Fact]
    public async Task WhatOneRequestMade_TheNextOfTheSameProcessSees()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var root = temp.Combine("copy");
        var harness = new HarnessFactory();

        await using var transport = SyncKit.AgentHere(harness);

        Assert.False((await transport.InspectAsync(root, cancellationToken: token)).Exists);
        await transport.CreateRootAsync(root, CopyMark.Unfinished, token);
        Assert.Equal((true, CopyMark.Unfinished), await StandsAsync());
        await transport.InitialiseRepositoryAsync(root, cancellationToken: token);
        await transport.WriteFileAsync(root, "a.txt", "a"u8.ToArray(), null, token);
        Assert.Equal(["a.txt"], await FilesAsync());
        await transport.WriteFileAsync(root, "b.txt", "b"u8.ToArray(), null, token);
        Assert.Equal(["a.txt", "b.txt"], await FilesAsync());
        await transport.CreateRootAsync(root, CopyMark.Complete, token);
        Assert.Equal((true, CopyMark.Complete), await StandsAsync());

        async Task<IEnumerable<string>> FilesAsync() => (await transport.ReadManifestAsync(root, [], token)).Paths.Where(path => path.EndsWith(".txt", StringComparison.Ordinal));

        async Task<(bool, CopyMark)> StandsAsync() => await transport.InspectAsync(root, cancellationToken: token) is var found ? (found.Exists, found.Mark) : default;
    }

    /// <summary>
    /// A connection lost once a request's end was heard on one stream alone is a host lost, tried again as one: the answer, on the
    /// other stream, may have gone with it. Red where the end on standard error was enough: a lost answer was read as none
    /// given, two builds that differ, never tried again, and what a file had crossed was removed.
    /// </summary>
    [Theory]
    [InlineData(true, false, true)]
    [InlineData(false, true, true)]
    [InlineData(true, true, false)]
    public async Task ARequestWhoseEndCameOnOneStreamAlone_IsAHostLost(bool onError, bool onOutput, bool lost)
    {
        await using var transport = new RemoteSyncTransport(
            HostId.Ssh("vps"),
            new HostSession(new HostConnection { Host = HostId.Ssh("vps") }, "dssharness"),
            new ScriptedHostCommands((_, command) =>
            {
                var nonce = JsonSerializer.Deserialize<HostAgentRequest>(command.StandardInput!.Read(), HostAgentProtocol.JsonOptions)!.Nonce!;

                if (onOutput)
                {
                    command.OnOutputLine?.Invoke(HostAgentProtocol.CompletionLine(nonce, HarnessExit.Success));
                }

                if (onError)
                {
                    command.OnErrorLine?.Invoke(HostAgentProtocol.CompletionLine(nonce, HarnessExit.Success));
                }

                return HostResults.Lost();
            }),
            new HarnessFactory().Output);

        var ended = await Assert.ThrowsAsync<HarnessException>(
            () => transport.BeginPiecesAsync("/home/dev/repo", "big.bin", new FileContent(9, SyncKit.AnyContent), 4, TestContext.Current.CancellationToken));

        Assert.Equal(lost, HostOutages.UnreportedIn(ended) is { End: HostCallEnd.Lost });
    }

    /// <summary>
    /// A connection lost at any request of a file's carrying leaves the file as it was, and the next carrying goes on where it
    /// stood: each piece the host answered is there, proved by its hash, and is not sent again; the file then holds what was sent.
    /// The last case is lost as the file is put in place. Red where a carrying began again at the first piece.
    /// </summary>
    [Theory]
    [InlineData("begin-pieces", 1, 0)]
    [InlineData("write-piece", 1, 0)]
    [InlineData("write-piece", 4, 3)]
    [InlineData("write-piece", 10, 9)]
    [InlineData("place-pieces", 1, 10)]
    public async Task AConnectionLostWithinAFile_IsGoneOnFromTheFirstPieceNotHeld(string operation, int nth, int heldAtLeast)
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var root = temp.Combine("copy");
        var harness = new HarnessFactory();
        var large = Bytes(40);
        var lost = new LosesTheConnection(new HostCommandRunner(harness.ProcessRunner), operation, nth);
        var asked = new AskedOperations(lost);

        await using var transport = SyncKit.AgentHere(harness, pieceBytes: 4, asked);

        await transport.CreateRootAsync(root, cancellationToken: token);
        await File.WriteAllTextAsync(Path.Combine(root, "big.bin"), "as it was", token);

        var ended = await Assert.ThrowsAsync<HarnessException>(() => transport.WriteFileAsync(root, "big.bin", large, null, token));

        Assert.NotNull(HostOutages.UnreportedIn(ended));
        Assert.Equal(1, lost.Lost);

        // Answered or not, a request the host had read as the connection went may have been done: the file is whole either way.
        var between = await File.ReadAllBytesAsync(Path.Combine(root, "big.bin"), token);
        Assert.True(between.SequenceEqual(large) || between.SequenceEqual("as it was"u8.ToArray()), "the file was neither what was sent nor what it was");

        asked.Operations.Clear();
        await transport.WriteFileAsync(root, "big.bin", large, null, token);

        Assert.Equal(large, await File.ReadAllBytesAsync(Path.Combine(root, "big.bin"), token));

        // Whether the one under way was kept is untold: at most it is sent twice, and never one before it.
        if (!between.SequenceEqual(large))
        {
            Assert.InRange(Count(asked, SyncServe.WritePiece), 10 - heldAtLeast - 1, 10 - heldAtLeast);
        }

        Assert.False(Directory.Exists(Path.Combine(root, LocalSyncTransport.PiecesDirectory)), "pieces were kept once the file was in place");
    }

    /// <summary>
    /// A piece the disk no longer holds as it was kept is sent again with all that follow it, and pieces of what the file held
    /// before are none of what it holds now. Red where a piece was believed by its name.
    /// </summary>
    [Fact]
    public async Task WhatIsKeptOfAFile_IsBelievedByItsHashAlone()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var harness = new HarnessFactory();
        var asked = new AskedOperations(new LosesTheConnection(new HostCommandRunner(harness.ProcessRunner), SyncServe.WritePiece, 9));
        var root = temp.Combine("copy");
        var large = Bytes(40);

        await using var transport = SyncKit.AgentHere(harness, pieceBytes: 4, asked);

        await transport.CreateRootAsync(root, cancellationToken: token);

        var ended = await Assert.ThrowsAsync<HarnessException>(() => transport.WriteFileAsync(root, "big.bin", large, null, token));

        Assert.NotNull(HostOutages.UnreportedIn(ended));

        // What the disk gave back otherwise, at the third piece: as long as it was, and dated as it was.
        var third = Directory.GetFiles(Path.Combine(root, LocalSyncTransport.PiecesDirectory), "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal).ElementAt(2);
        var dated = File.GetLastWriteTimeUtc(third);
        await File.WriteAllBytesAsync(third, [9, 9, 9, 9], token);
        File.SetLastWriteTimeUtc(third, dated);

        asked.Operations.Clear();
        await transport.WriteFileAsync(root, "big.bin", large, null, token);

        Assert.Equal(8, Count(asked, SyncServe.WritePiece));
        Assert.Equal(large, await File.ReadAllBytesAsync(Path.Combine(root, "big.bin"), token));

        // Half sent, and then another content of the same length.
        await transport.WritePieceAsync(root, "big.bin", FileContentHash.Of(large), 0, large.AsMemory(0, 4), token);
        large[39]++;
        asked.Operations.Clear();
        await transport.WriteFileAsync(root, "big.bin", large, null, token);

        Assert.Equal(10, Count(asked, SyncServe.WritePiece));
        Assert.Equal(large, await File.ReadAllBytesAsync(Path.Combine(root, "big.bin"), token));
    }

    /// <summary>
    /// A command that ended with nothing more said - killed, its machine gone - leaves the pieces its host answered, and another
    /// command's carrying of the file goes on from them. A sync that then ends leaves none of any file. Red where what one
    /// process sent was only its own to go on from.
    /// </summary>
    [Fact]
    public async Task WhatAKilledCommandSent_IsGoneOnFromByTheNext()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var harness = new HarnessFactory();
        var root = temp.Combine("copy");
        var large = Bytes(40);

        await using (var killed = SyncKit.AgentHere(harness, pieceBytes: 4))
        {
            await killed.CreateRootAsync(root, cancellationToken: token);

            for (var at = 0; at < 12; at += 4)
            {
                await killed.WritePieceAsync(root, "big.bin", FileContentHash.Of(large), at, large.AsMemory(at, 4), token);
            }

            await killed.WritePieceAsync(root, "gone.bin", SyncKit.AnyContent, 0, large.AsMemory(0, 4), token);
        }

        var asked = new AskedOperations(new HostCommandRunner(harness.ProcessRunner));

        await using var next = SyncKit.AgentHere(harness, pieceBytes: 4, asked);

        await next.WriteFileAsync(root, "big.bin", large, null, token);

        Assert.Equal(7, Count(asked, SyncServe.WritePiece));
        Assert.Equal(large, await File.ReadAllBytesAsync(Path.Combine(root, "big.bin"), token));

        var reading = await next.InspectAsync(root, wanted: null, token);
        await next.MarkFinishedAsync(root, new CopyReading("a reading", null, 0), from: null, token);

        Assert.True(reading.Exists);
        Assert.False(Directory.Exists(Path.Combine(root, LocalSyncTransport.PiecesDirectory, FileContentHash.Of("gone.bin"u8))), "pieces no file needs outlived the sync");
    }

    /// <summary>
    /// How much crossed is said once 30 seconds passed since it was last, never at the last piece, whose end says it; and where a
    /// carrying goes on, at once. Red where nothing was said while a large file crossed.
    /// </summary>
    [Fact]
    public void HowMuchCrossed_IsSaidEveryThirtySeconds_AndAtOnceWhereItGoesOn()
    {
        var harness = new HarnessFactory();
        var clock = new TimedClock();
        var crossing = new PiecesCrossed(harness.Output, clock, SyncService.CommandName, "ssh vps: big.bin");

        crossing.GoesOnFrom(8, 40);
        clock.Advance(TimeSpan.FromSeconds(29));
        crossing.Crossed(12, 40);
        clock.Advance(TimeSpan.FromSeconds(1));
        crossing.Crossed(16, 40);
        crossing.Crossed(20, 40);
        clock.Advance(TimeSpan.FromSeconds(60));
        crossing.Crossed(40, 40);

        Assert.Equal(
            [
                "sync: ssh vps: big.bin: 8 bytes of 40 bytes are there from before, each piece as it was sent, and it goes on from them",
                "sync: ssh vps: big.bin: 16 bytes of 40 bytes crossed",
            ],
            harness.StandardOutput.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
    }

    /// <summary>
    /// A file the host has no room for is refused before a piece of it crosses, saying how much it needs and what is free.
    /// Red where it was found by the write that filled the disk.
    /// </summary>
    [Fact]
    public async Task AFileTheHostHasNoRoomFor_IsRefusedBeforeAnyOfItCrosses()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;

        await using var transport = SyncKit.AgentHere(new HarnessFactory());

        var refused = await Assert.ThrowsAsync<HarnessException>(
            () => transport.BeginPiecesAsync(temp.Path, "huge.bin", new FileContent(long.MaxValue, SyncKit.AnyContent), transport.PieceBytes, token));

        Assert.Equal(LegExit.InputsMoved, refused.ExitCode);
        Assert.Contains("needs room for the rest and once more for the whole", refused.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// Many small files brought back share requests, as many as a piece's bytes hold, one larger than that comes by its first
    /// piece, and one that cannot be read ends the answer before it and is refused as the first of the next. Red where each
    /// file was a request.
    /// </summary>
    [Fact]
    public async Task SmallFilesBroughtBack_ShareRequests()
    {
        using var temp = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var harness = new HarnessFactory();
        var asked = new AskedOperations(new HostCommandRunner(harness.ProcessRunner));
        string[] paths = ["a", "b", "large", "gone", "c"];

        temp.WriteFile("a", "aaaa");
        temp.WriteFile("b", string.Empty);
        temp.WriteFile("large", "0123456789ab");
        temp.WriteFile("c", "cc");

        await using var transport = SyncKit.AgentHere(harness, pieceBytes: 8, asked);

        var first = await transport.PullFilesAsync(temp.Path, paths, 8, [], token);
        var second = await transport.PullFilesAsync(temp.Path, paths[2..], 8, [], token);
        var refused = await Assert.ThrowsAsync<HarnessException>(() => transport.PullFilesAsync(temp.Path, paths[3..], 8, [], token));

        Assert.Equal(["aaaa", ""], first.Select(Text));
        Assert.Equal(["01234567"], second.Select(Text));
        Assert.Equal((12L, FileContentHash.Of("0123456789ab"u8)), (second[0].Length, second[0].Content));
        Assert.Contains("'gone' is not in", refused.Message, StringComparison.Ordinal);
        Assert.Equal(1, asked.Connections);

        static string Text(SyncFilePiece piece) => Encoding.UTF8.GetString(piece.Bytes);
    }

    /// <summary>Loses the connection as the <paramref name="nth"/> request of <paramref name="operation"/> is written, once: ssh's own end, its agent left to hear its input end.</summary>
    private sealed class LosesTheConnection(IHostCommandRunner inner, string operation, int nth) : IHostCommandRunner
    {
        private int _asked;

        public int Lost { get; private set; }

        public async Task<ProcessResult> RunAsync(HostConnection connection, HostCommand command, CancellationToken cancellationToken = default)
        {
            using var cut = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            var cutHere = false;
            var handed = new ChildLines();
            var handing = command.StandardInputLines is { } asked ? HandAsync(asked, cut.Token) : Task.CompletedTask;

            try
            {
                return await inner.RunAsync(connection, command.StandardInputLines is null ? command : command with { StandardInputLines = handed }, cut.Token);
            }
            catch (OperationCanceledException) when (cutHere && !cancellationToken.IsCancellationRequested)
            {
                return new ProcessResult(HostProbes.SshFailed, string.Empty, "Connection to 192.0.2.10 closed by remote host.\n", TimeSpan.Zero, TimedOut: false);
            }
            finally
            {
                await cut.CancelAsync();
                await handing;
            }

            async Task HandAsync(ChildLines asked, CancellationToken ended)
            {
                try
                {
                    while (await asked.NextAsync(ended) is { } line)
                    {
                        handed.Write(line.Input!);

                        if (JsonSerializer.Deserialize<HostAgentRequest>(line.Input!.Read(), HostAgentProtocol.JsonOptions)!.Arguments[1].Text == operation && ++_asked == nth)
                        {
                            Lost++;
                            cutHere = true;
                            await cut.CancelAsync();
                        }
                    }

                    handed.End();
                }
                catch (OperationCanceledException)
                {
                    // The connection ended.
                }
            }
        }

        public Task<ProcessResult> ProbeShellAsync(HostConnection connection, CancellationToken cancellationToken = default) => inner.ProbeShellAsync(connection, cancellationToken);

        public Task<ProcessResult> ReadSshSettingsAsync(HostConnection connection, CancellationToken cancellationToken = default) => inner.ReadSshSettingsAsync(connection, cancellationToken);

        public Task<ProcessResult> ProbeDefaultWslDistributionAsync(CancellationToken cancellationToken = default) => inner.ProbeDefaultWslDistributionAsync(cancellationToken);

        public Task<ProcessResult> ListRunningWslDistributionsAsync(CancellationToken cancellationToken = default) => inner.ListRunningWslDistributionsAsync(cancellationToken);
    }

    private static int Count(AskedOperations asked, string operation) => asked.Operations.Count(each => each.StartsWith(operation + " ", StringComparison.Ordinal));

    private static byte[] Bytes(int count) => [.. Enumerable.Range(0, count).Select(at => (byte)(at * 7))];
}
