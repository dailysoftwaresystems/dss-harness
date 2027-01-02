using System.Text;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Output;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;
using DssHarness.Core.Sync;

namespace DssHarness.Tests;

/// <summary>
/// A sync's requests as a host's agent serves them: this build's own DssHarness, started on this machine as a host starts
/// it, so each request crosses as it does to any host - one line of JSON on its standard input, its command parsed there.
/// </summary>
public sealed class RemoteSyncTransportTests
{
    /// <summary>
    /// What the end of a request to a host's side of the sync could not reach or end is said under the sync, naming the
    /// host, once (<see cref="UnreachedSaying"/>).
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhatTheEndOfARequestCouldNotReachOrEnd_IsSaidNamingTheHost(bool stopped)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();

        var (said, _) = await UnreachedSaid.ByAsync(
            harness,
            stopped,
            async (stop, token) =>
            {
                // The process is the connection's, whose end says it: every request over it is answered before.
                await using var transport = new RemoteSyncTransport(
                    HostId.Ssh("vps"),
                    new HostSession(new HostConnection { Host = HostId.Local }, CliRunner.CliProgram),
                    new UnreachingHostCommands(new HostCommandRunner(harness.ProcessRunner), stop),
                    harness.Output);

                await transport.CreateRootAsync(temp.Combine("copy"), cancellationToken: token);
            });

        Assert.Equal([UnreachedSaid.Warned(SyncService.CommandName, "ssh vps")], said);
    }

    /// <summary>
    /// What no pull reaches crosses the wire both ways: the places of the machine asking that the host reaches are handed to
    /// it, which answers them beside its own as it names them - one this system names whole kept as it is - and each read of
    /// the pull carries that answer back to the host, which then follows a link along the path named to a place none of them
    /// holds, a file's piece and a directory's listing alike.
    /// </summary>
    [Fact]
    public async Task ThePlacesAPullHides_CrossTheWireBothWays_AndEachReadOfThePullCarriesThem()
    {
        using var temp = new TempDirectory();
        using var hidden = new TempDirectory();
        using var elsewhere = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var root = temp.Combine("copy");
        var place = new IsolatedPath(hidden.Path, Directory: true);
        await using var transport = SyncKit.AgentHere(new HarnessFactory());

        await transport.CreateRootAsync(root, cancellationToken: cancellationToken);
        await File.WriteAllTextAsync(Path.Combine(elsewhere.Path, "a.txt"), "made", cancellationToken);
        TestLinks.DirectoryLink(Path.Combine(root, "out"), elsewhere.Path);

        var answered = (await transport.HiddenAsync(root, [place], cancellationToken)).Places;
        var piece = await transport.PullFileAsync(root, "out/a.txt", 0, transport.PieceBytes, answered, cancellationToken);
        var listing = await transport.ListFilesAsync(root, "out", answered, cancellationToken);

        Assert.Contains(place, answered);
        Assert.Equal((4L, "made"), (piece.Length, Encoding.UTF8.GetString(piece.Bytes)));
        Assert.Equal([new SyncListedFile("out/a.txt", 4)], listing.Files);
    }

    /// <summary>
    /// The directories a plan renames at a host are asked by their own operation, <c>respell</c>: the copy's root, then each
    /// way of the plan's <see cref="SyncPlan.Respelt"/> as the copy spells it and as the tree does, in the plan's order - a
    /// way renamed before one below it - and each way is handed to what says it once the host answers, in that order. Red
    /// where the request carried the ways in another order, or none, or where the host's renames were never handed on.
    /// </summary>
    [Fact]
    public async Task ThePlansRenamesAtAHost_AreAskedByTheirOwnOperation_EachWayInOrder()
    {
        static SyncEntry Entry(string path) => new(path, 1, FileContentHash.OfText(path));

        var tree = new SyncManifest("/tree", new[] { "src/lib/a.c", "docs/api/x.md" }.ToDictionary(path => path, Entry, StringComparer.Ordinal));
        var copy = new SyncManifest("/home/dev/repo", new[] { "Src/Lib/a.c", "docs/Api/x.md" }.ToDictionary(path => path, path => Entry(path.ToLowerInvariant()) with { Path = path }, StringComparer.Ordinal))
        {
            NamesIgnoreCase = true,
        };
        var plan = SyncPlan.Between(tree, copy, new SyncExclusions(new DssHarness.Core.Configuration.SyncConfig(), ".harness-config/worktrees"));
        var asked = new List<string>();

        var transport = new RemoteSyncTransport(
            HostId.Ssh("vps"),
            new HostSession(new HostConnection { Host = HostId.Ssh("vps") }, "dssharness"),
            new ScriptedHostCommands((_, command) =>
            {
                asked.AddRange(HostResults.Sent(command).Arguments.Select(argument => argument.Text));
                ScriptedHostCommands.Mark(command);
                return HostResults.Finished(command, HarnessExit.Success);
            }),
            new ConsoleHarnessOutput(new StringWriter(), new StringWriter(), verbose: false));

        var said = new List<RespeltDirectory>();

        await transport.RespellAsync("/home/dev/repo", plan.Respelt, said.Add, TestContext.Current.CancellationToken);

        Assert.Equal(2, plan.Respelt.Count);

        // Each way the host renamed is handed on once it answers, in the plan's order, so a sync says a host's renames.
        Assert.Equal(plan.Respelt, said);
        Assert.Equal(
            [SyncServe.CommandName, SyncServe.Respell, SyncServe.OperandsFollow, "/home/dev/repo", .. plan.Respelt.SelectMany(way => new[] { way.Path, way.To })],
            asked);
    }

    /// <summary>
    /// A plan that names no path - nothing to rename, delete, write or remove: an up-to-date sync's, its tree and its copy
    /// alike - is admitted with nothing asked of the host, no request and no host process, as a plan with no renames or
    /// removals asks none; but an up-to-date sync whose copy holds a directory holding nothing removes it, so its plan names
    /// exactly that directory and asks one admission of it. Red where admission asked the host of every plan, a process more
    /// on every sync that carried nothing, or asked none of a plan that removes a directory.
    /// </summary>
    /// <param name="hollow">Whether the copy holds a directory holding nothing, which the tree does not.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnUpToDatePlan_IsAdmittedWithNothingAskedOfTheHost_ButOneRemovingADirectoryAsksItOnce(bool hollow)
    {
        const string Root = "/home/dev/repo";

        static SyncEntry Entry(string path) => new(path, 1, FileContentHash.OfText(path));

        var tree = new SyncManifest("/tree", new[] { "src/a.c" }.ToDictionary(path => path, Entry, StringComparer.Ordinal));
        var copy = new SyncManifest(Root, new[] { "src/a.c" }.ToDictionary(path => path, Entry, StringComparer.Ordinal))
        {
            Hollow = hollow ? ["tmp"] : [],
        };
        var plan = SyncPlan.Between(tree, copy, new SyncExclusions(new DssHarness.Core.Configuration.SyncConfig(), ".harness-config/worktrees"));
        var (transport, asked) = Mounting(null);

        await transport.AdmitAsync(Root, plan.Named, TestContext.Current.CancellationToken);

        string[] named = hollow ? ["tmp"] : [];
        string[] request = hollow ? [SyncServe.CommandName, SyncServe.Admit, SyncServe.OperandsFollow, Root, "tmp"] : [];

        // Up to date either way: nothing written, deleted or renamed; the hollow directory alone is named, and asked once.
        Assert.True(plan.IsUpToDate);
        Assert.Equal(named, plan.Named);
        Assert.Equal(request, asked);
    }

    /// <summary>
    /// A plan's paths are admitted at a host by one request, its own operation, naming the copy's root and then every path in
    /// the plan's order, each as itself; where the host's machine refuses one, the admission is refused as the host said it,
    /// under the code the host exited with. Red where the request named the paths otherwise - one left out, or out of order -
    /// and where a refusal there passed as admitted.
    /// </summary>
    /// <param name="refuses">Whether the host refuses a path of the plan.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task APlansPathsAtAHost_AreAdmittedByTheirOwnOperation_EachAsItself_ARefusalThereRaised(bool refuses)
    {
        const string Root = "/home/dev/repo";
        const string Said = "'z /f.c' names 'z ', which this machine would take for another name, so a sync will not touch it.";
        var (transport, asked) = refuses
            ? Mounting(null, HarnessExit.Refused, FailureLine.For(SyncServe.CommandName, Said) + "\n")
            : Mounting(null);
        string[] paths = ["good.c", "z /f.c", "-v", "@notes"];

        if (refuses)
        {
            var refused = await Assert.ThrowsAsync<HarnessException>(() => transport.AdmitAsync(Root, paths, TestContext.Current.CancellationToken));

            Assert.Equal(
                (HarnessExit.Refused, $"ssh vps: '{SyncServe.Admit}' exited {HarnessExit.Refused}: sync-serve: FAIL - {Said}"),
                (refused.ExitCode, refused.Message));
        }
        else
        {
            await transport.AdmitAsync(Root, paths, TestContext.Current.CancellationToken);
        }

        Assert.Equal([SyncServe.CommandName, SyncServe.Admit, SyncServe.OperandsFollow, Root, .. paths], asked);
    }

    /// <summary>
    /// A plan's renames asked of this build's own agent, as of any host, rename the copy's directories there to the tree's
    /// spelling, a way's directories each in turn and what they hold kept. Red where the request did not reach the agent's
    /// transport, or reached it with the names the other way round: nothing was renamed.
    /// </summary>
    [Fact]
    public async Task ThePlansRenames_AskedOfThisBuildsOwnAgent_RenameTheCopysDirectories()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        temp.WriteFile(Path.Combine("Src", "Lib", "a.c"), "a");

        await using var agent = SyncKit.AgentHere(new HarnessFactory());

        await agent.RespellAsync(temp.Path, [new RespeltDirectory("Src/Lib", "src/lib")], _ => { }, cancellationToken);

        Assert.Equal(["src"], Directory.GetDirectories(temp.Path).Select(Path.GetFileName));
        Assert.Equal(["lib"], Directory.GetDirectories(temp.Combine("src")).Select(Path.GetFileName));
        Assert.Equal("a", File.ReadAllText(temp.Combine("src", "lib", "a.c")));
    }

    /// <summary>
    /// A host's removal of what the deletions emptied, asked of this build's own agent, hands each directory it answered for
    /// on once it answers, in the answer's order - a walk's chain with the parent it emptied, each with its word - so a sync
    /// says a host's removals as it says this machine's. Red where the answer was returned and nothing handed on: the host's
    /// removals went unsaid.
    /// </summary>
    [Fact]
    public async Task AHostsRemovals_AreHandedOnOnceItAnswers_EachChainInOrder()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        List<(string Path, bool Hollow)> said = [];

        Directory.CreateDirectory(temp.Combine("deep", "gone"));
        Directory.CreateDirectory(temp.Combine("other"));

        await using var agent = SyncKit.AgentHere(new HarnessFactory());

        var answer = await agent.RemoveEmptyDirectoriesAsync(
            temp.Path,
            [new PrunedDirectory("deep/gone", Hollow: false), new PrunedDirectory("other", Hollow: true)],
            directory => said.AddRange(directory.Chain()),
            cancellationToken);

        Assert.Equal<(string Path, bool Hollow)>([("deep/gone", false), ("deep", false), ("other", true)], said);
        Assert.Equal<(string Path, bool Hollow)>(said, answer.SelectMany(directory => directory.Chain()));
        Assert.Empty(Directory.GetFileSystemEntries(temp.Path));
    }

    /// <summary>
    /// What is mounted where a host reads its copy is asked by its own operation, the copy's root its one operand, and the
    /// host's answer is read as the host said it: the table it listed, or why it could not list one.
    /// </summary>
    [Fact]
    public async Task WhatIsMountedWhereAHostReadsItsCopy_IsAskedByItsOwnOperation_AndReadAsTheHostSaidIt()
    {
        const string Root = "/home/dev/repo";
        SyncMountsAnswer[] answers =
        [
            new("50 25 0:50 / /mnt/c rw,noatime - 9p C:\\134 rw,aname=drvfs;path=C:\\;uid=1000\n", null),
            new(null, "what is mounted here could not be read from '/proc/self/mountinfo': Access to the path is denied"),
        ];

        foreach (var answer in answers)
        {
            var (transport, asked) = Mounting(SyncServe.Answer(answer));

            Assert.Equal(answer, await transport.MountsAsync(Root, TestContext.Current.CancellationToken));
            Assert.Equal([SyncServe.CommandName, SyncServe.Mounts, SyncServe.OperandsFollow, Root], asked);
        }
    }

    /// <summary>
    /// What is mounted where a host reads its copy is refused where the host refused the request - an older build that serves
    /// no such operation - saying what it said and nothing of the protocol's own lines; where it answered with neither the
    /// table nor why it could not list one, or with both, an answer in no shape this build reads; and where it answered
    /// nothing, as a host that did not answer.
    /// </summary>
    [Theory]
    [InlineData("refused")]
    [InlineData("neither")]
    [InlineData("both")]
    [InlineData("nothing")]
    public async Task WhatIsMountedWhereAHostReadsItsCopy_IsRefused_WhereTheHostRefusedOrAnsweredNoTableAndNoReason(string how)
    {
        const string Root = "/home/dev/repo";
        const string NotServed = "'mounts' is not a sync operation this build serves.";
        var (transport, _) = how switch
        {
            "refused" => Mounting(null, HarnessExit.UsageError, FailureLine.For(SyncServe.CommandName, NotServed) + "\n"),
            "neither" => Mounting(SyncServe.AnswerPrefix + "{}"),
            "both" => Mounting(SyncServe.AnswerPrefix + """{"table":"50 25 0:50 / /mnt/c rw - 9p drvfs rw\n","why":"it could not be read"}"""),
            _ => Mounting(null),
        };

        var refused = await Assert.ThrowsAsync<HarnessException>(() => transport.MountsAsync(Root, TestContext.Current.CancellationToken));

        Assert.Equal(
            how switch
            {
                "refused" => (HarnessExit.UsageError, $"ssh vps: 'mounts' exited {HarnessExit.UsageError}: sync-serve: FAIL - {NotServed}"),
                "neither" => (HarnessExit.HostUnavailable, "The far side answered in a shape this build cannot read: What is mounted where a copy is read is answered with neither its table nor why it could not be read."),
                "both" => (HarnessExit.HostUnavailable, "The far side answered in a shape this build cannot read: What is mounted where a copy is read is answered with its table and why it could not be read, both."),
                _ => (HarnessExit.HostUnavailable, $"ssh vps did not answer what is mounted where '{Root}' is read."),
            },
            (refused.ExitCode, refused.Message));
    }

    /// <summary>
    /// A file named as a file of arguments is - '@notes' - is written, read and deleted on the host as itself. Read there as
    /// a file of arguments, its deletion read 'notes' beside the copy and deleted the path that named instead; and a file
    /// named as an option is, '-v', was taken for one, and its operation for one given too few arguments.
    /// </summary>
    [Fact]
    public async Task FilesNamedAsArgumentsOrOptions_CrossAndAreDeletedOnTheHostAsThemselves_AndNothingElseIs()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var root = temp.Combine("copy");
        await using var transport = SyncKit.AgentHere(new HarnessFactory());

        // What a file of arguments named '@notes' would hold, beside the copy, where the agent serves from.
        await File.WriteAllTextAsync(temp.Combine("notes"), "victim.txt\n", cancellationToken);

        await transport.CreateRootAsync(root, cancellationToken: cancellationToken);
        await transport.WriteFilesAsync(
            root,
            [
                new SyncFileContent("victim.txt", Encoding.UTF8.GetBytes("keep me\n")),
                new SyncFileContent("@notes", Encoding.UTF8.GetBytes("at\n")),
                new SyncFileContent("-v", Encoding.UTF8.GetBytes("dash\n")),
            ],
            cancellationToken);
        await transport.WriteFileAsync(root, "@single", Encoding.UTF8.GetBytes("one\n"), cancellationToken);

        Assert.Equal("at\n", Encoding.UTF8.GetString((await SyncPieces.ReadWholeAsync(transport, root, "@notes", cancellationToken)).Contents));
        Assert.Equal("dash\n", Encoding.UTF8.GetString((await SyncPieces.ReadWholeAsync(transport, root, "-v", cancellationToken)).Contents));
        Assert.Equal("one\n", await File.ReadAllTextAsync(Path.Combine(root, "@single"), cancellationToken));

        // Each path asked after reaches the agent as itself: the one there answered by what it holds, the one that is not left out.
        Assert.Equal(
            [new SyncEntry("@notes", 3, FileContentHash.Of("at\n"u8), SyncKit.RunsNotHere), new SyncEntry("-v", 5, FileContentHash.Of("dash\n"u8), SyncKit.RunsNotHere)],
            await transport.ReadHeldAsync(root, ["@notes", "@gone", "-v"], cancellationToken));

        await transport.DeleteFileAsync(root, "@notes", cancellationToken);
        await transport.DeleteFileAsync(root, "-v", cancellationToken);

        Assert.False(File.Exists(Path.Combine(root, "@notes")));
        Assert.False(File.Exists(Path.Combine(root, "-v")));
        Assert.Equal("keep me\n", await File.ReadAllTextAsync(Path.Combine(root, "victim.txt"), cancellationToken));
    }

    /// <summary>
    /// Files asked deleted of a copy, here or at a host, are answered each by name, in order, by one request: one deleted, one
    /// that is not there as one deleted, one that could not be with why - and each after it is deleted all the same. Red
    /// where a refusal ended the request: the files after it stayed, and each was a request of its own.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FilesAskedDeleted_AreEachAnsweredByName_ARefusedOneLeavingTheRestDeleted(bool atAHost)
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var root = temp.Combine("copy");
        var harness = new HarnessFactory();
        var asked = new AskedOperations(new HostCommandRunner(harness.ProcessRunner));
        await using ISyncTransport transport = atAHost ? SyncKit.AgentHere(harness, hosts: asked) : SyncKit.Transport(harness);
        var answered = new List<FileDeletion>();

        await transport.CreateRootAsync(root, cancellationToken: cancellationToken);
        temp.WriteFile("copy/a.txt", "a");
        temp.WriteFile("copy/b.txt", "b");
        temp.WriteFile("beside/x.txt", "k");
        TestLinks.DirectoryLink(temp.Combine("copy", "one"), temp.Combine("beside"));
        TestLinks.DirectoryLink(temp.Combine("copy", "two"), temp.Combine("beside"));
        asked.Operations.Clear();

        // A link stands on the way to each of the two refused, which no removal goes through.
        await transport.DeleteFilesAsync(root, ["a.txt", "one/x.txt", "gone.txt", "two/x.txt", "b.txt"], answered.Add, cancellationToken);

        Assert.Equal(
            [("a.txt", null), ("one/x.txt", HarnessExit.Refused), ("gone.txt", null), ("two/x.txt", HarnessExit.Refused), ("b.txt", (int?)null)],
            answered.Select(file => (file.Path, file.Refused?.ExitCode)));
        Assert.All(
            answered.Where(file => file.Refused is not null),
            file => Assert.StartsWith($"{(atAHost ? "ssh vps: " : string.Empty)}'{file.Path}' could not be removed from '", file.Refused!.Message, StringComparison.Ordinal));
        Assert.Equal(atAHost ? ["delete a.txt one/x.txt"] : [], asked.Operations);
        Assert.Equal((false, false, true), (File.Exists(temp.Combine("copy", "a.txt")), File.Exists(temp.Combine("copy", "b.txt")), File.Exists(temp.Combine("beside", "x.txt"))));
    }

    /// <summary>
    /// A host lost part way through the deletions of one request leaves told each file it had answered, as each was made, and
    /// no other. One that ends well having answered fewer files than it was asked, or another than the next, is one this build
    /// cannot take at its word: refused, never read as every file deleted. Red where the answers were read only once the request had ended.
    /// </summary>
    /// <param name="ends">How the request ends once two of its three files were answered: lost, finished, or with a third answered that was not asked.</param>
    /// <param name="said">What is raised.</param>
    [Theory]
    [InlineData("lost", "ssh vps: 'delete' never reported how it finished, so it may not have run, or run only in part; the connection ended with exit 255: Connection to 192.0.2.10 closed by remote host.")]
    [InlineData("short", "ssh vps did not answer whether 'c.txt' was deleted from '/home/dev/repo'.")]
    [InlineData("other", "The far side answered in a shape this build cannot read: 'd.txt' was answered where 'c.txt' was next to be deleted.")]
    [InlineData("refused by none", "The far side answered in a shape this build cannot read: A deletion was answered refused with the code of a success.")]
    public async Task ARequestOfDeletionsEndedPartWay_LeavesToldEachFileAnswered_AndNoOther(string ends, string said)
    {
        var transport = OverSsh(new ScriptedHostCommands((_, command) =>
        {
            command.OnOutputLine?.Invoke(SyncServe.Answer(new SyncDeletedAnswer("a.txt")));
            command.OnOutputLine?.Invoke(SyncServe.Answer(new SyncDeletedAnswer("b.txt", new SyncDeletionRefused(LegExit.InputsMoved, "'b.txt' is held."))));

            if (ends == "other")
            {
                command.OnOutputLine?.Invoke(SyncServe.Answer(new SyncDeletedAnswer("d.txt")));
            }
            else if (ends == "refused by none")
            {
                command.OnOutputLine?.Invoke(SyncServe.AnswerPrefix + "{\"path\":\"c.txt\",\"refused\":{\"exitCode\":0,\"why\":\"w\"}}");
            }

            return ends == "lost" ? HostResults.Lost() : HostResults.Finished(command, HarnessExit.Success);
        }));
        var told = new List<(string Path, string? Refused)>();

        var raised = await Assert.ThrowsAsync<HarnessException>(() => transport.DeleteFilesAsync(
            "/home/dev/repo", ["a.txt", "b.txt", "c.txt"], file => told.Add((file.Path, file.Refused?.Message)), TestContext.Current.CancellationToken));

        Assert.Equal((HarnessExit.HostUnavailable, said, false), (raised.ExitCode, raised.Message, SyncPieces.RemovedNothing(raised)));
        Assert.Equal([("a.txt", null), ("b.txt", "ssh vps: 'b.txt' is held.")], told);
    }

    /// <summary>
    /// A connection lost inside a line the host was answering with is a host lost, tried again as one, whatever the request:
    /// the half of a line that arrived is no answer, and each whole line before it is. Read from a child's own output, cut as
    /// a connection cuts it. Red where the half was read as an answer: the two ends were said to be different builds, which
    /// no trying again changes.
    /// </summary>
    [Theory]
    [InlineData(SyncServe.Delete)]
    [InlineData(SyncServe.Manifest)]
    public async Task AConnectionLostInsideAnAnswersLine_IsAHostLost_NeverAnotherBuild(string operation)
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var harness = new HarnessFactory();
        var whole = SyncServe.Answer(new SyncDeletedAnswer("a.txt"));
        var transport = new RemoteSyncTransport(
            HostId.Ssh("vps"),
            new HostSession(new HostConnection { Host = HostId.Ssh("vps"), Address = "vps", User = "dev" }, "dssharness"),
            new CutConnection(harness.ProcessRunner, temp.Combine("said"), operation == SyncServe.Delete ? $"{whole}\n{whole[..^4]}" : SyncServe.AnswerPrefix + "{\"entries\":[{\"pa"),
            harness.Output);
        var told = new List<string>();

        var lost = await Assert.ThrowsAsync<HarnessException>(() => operation == SyncServe.Delete
            ? transport.DeleteFilesAsync("/home/dev/repo", ["a.txt", "b.txt"], file => told.Add(file.Path), cancellationToken)
            : transport.ReadManifestAsync("/home/dev/repo", [], cancellationToken));

        Assert.Equal(HarnessExit.HostUnavailable, lost.ExitCode);
        Assert.IsType<HostCallEnd.Lost>(HostOutages.UnreportedIn(lost)?.End);
        Assert.Equal(operation == SyncServe.Delete ? ["a.txt"] : [], told);
    }

    /// <summary>
    /// A host whose agent said it serves the request, then <paramref name="said"/>, and whose connection then ended: what it
    /// said read from the output of a child of this machine's that prints it from <paramref name="file"/>, so its lines are
    /// parted as any child's are.
    /// </summary>
    private sealed class CutConnection(IProcessRunner processes, string file, string said) : IHostCommandRunner
    {
        public async Task<ProcessResult> RunAsync(HostConnection connection, HostCommand command, CancellationToken cancellationToken = default)
        {
            ScriptedHostCommands.Mark(command);
            await File.WriteAllTextAsync(file, said, cancellationToken);

            var printed = await processes.RunAsync(
                new ProcessRequest
                {
                    FileName = OperatingSystem.IsWindows() ? "cmd.exe" : "cat",
                    Arguments = OperatingSystem.IsWindows() ? ["/c", "type", file] : [file],
                    OnOutputLine = command.OnOutputLine,
                    DropsUnendedLastLine = command.DropsUnendedLastLine,
                },
                cancellationToken);

            Assert.Equal((0, said), (printed.ExitCode, printed.StandardOutput));

            return HostResults.Lost();
        }

        public Task<ProcessResult> ProbeShellAsync(HostConnection connection, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<ProcessResult> ReadSshSettingsAsync(HostConnection connection, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<ProcessResult> ProbeDefaultWslDistributionAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<ProcessResult> ListRunningWslDistributionsAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    /// <summary>
    /// One request asks as many files deleted as their paths' bytes fill, and a path larger than that crosses alone: every
    /// file is in one of them, in order.
    /// </summary>
    [Fact]
    public void FilesToDelete_CrossByTheSizeOfTheirRequest_EveryOneOfThem()
    {
        var half = (int)(SyncServe.LargestBatch / 2);
        string[] paths = [new('a', half), new('b', half), "c", new('d', (half * 2) + 1), "e", "f"];
        var requests = new List<string>();

        for (var asked = 0; asked < paths.Length;)
        {
            var together = SyncServe.DeletedTogether(paths, asked, (int)SyncServe.LargestBatch);

            requests.Add(string.Concat(together.Select(path => path[0])));
            asked += together.Count;
        }

        Assert.Equal(["ab", "c", "d", "ef"], requests);
        Assert.Equal(2000, SyncServe.DeletedTogether([.. Enumerable.Range(0, 2000).Select(index => $"src/f{index}.c")], 0, (int)SyncServe.LargestBatch).Count);
    }

    /// <summary>
    /// A piece of a file read back arrives as the bytes its answer says it holds, a line at a time after the answer, and is
    /// refused where the lines say otherwise: fewer bytes than that is a piece cut short on the way - lines lost, what arrived
    /// otherwise than it was sent, so the connection's: a host lost under the request (15), tried again on the schedule where
    /// a stage is made again whole (HostOutages.ArrivedOtherwise), never the wrapped command failing (20), which nothing
    /// wrapped did, nor a different build, which no waiting changes; a line that is not
    /// base64, or that runs past that length, one this build cannot read; a piece after the first that says what the whole file
    /// holds, one this build cannot read; a length below nothing is an answer no build gives,
    /// refused as one this build cannot read as it is read, before anything is made for it, and so is a piece whose hash is
    /// answered as none or left out - never said as a file that changed on the way (20); and a piece that starts the file without saying what all of it holds, one this build
    /// cannot read either - the rest of the file would be held to nothing. However large the file is said to be, a piece
    /// of it is no larger than was asked for: one past what a request once held whole is read as any other.
    /// </summary>
    [Theory]
    [InlineData("short", "'a.bin' did not arrive whole from ssh vps: 3 of the 10 bytes of its piece at byte 0 did.")]
    [InlineData("long", "'a.bin' arrived in a shape this build cannot read: a line of it is not base64, or carries more than its answer said would follow.")]
    [InlineData("not base64", "'a.bin' arrived in a shape this build cannot read: a line of it is not base64, or carries more than its answer said would follow.")]
    [InlineData("below nothing", "The far side answered in a shape this build cannot read: A file was answered holding -1 bytes, which no file does.")]
    [InlineData("no piece hash", "The far side answered in a shape this build cannot read: A piece of a file was answered with its 'pieceHash' as none.")]
    [InlineData("piece hash left out", "The far side answered in a shape this build cannot read: A piece of a file was answered with its 'pieceHash' as none.")]
    [InlineData("no whole", "ssh vps answered with a piece of 'a.bin' at byte 0 in a shape this build cannot read: the hash of the whole file comes with the piece that starts it, and only with that one.")]
    [InlineData("whole of a later piece", "ssh vps answered with a piece of 'a.bin' at byte 4 in a shape this build cannot read: the hash of the whole file comes with the piece that starts it, and only with that one.")]
    [InlineData("past a string's hold", "'a.bin' did not arrive whole from ssh vps: 3 of the 1024 bytes of its piece at byte 0 did.")]
    public async Task APieceReadBack_IsRefused_WhereWhatArrivedIsNotWhatItsAnswerSaid(string arrival, string expected)
    {
        var offset = arrival == "whole of a later piece" ? 4 : 0;
        var three = "abc"u8.ToArray();
        var hash = FileContentHash.Of(three);

        (string Answer, string[] Lines) answered = arrival switch
        {
            "short" => (SyncServe.Answer(new SyncFileAnswer(10, hash, hash)), [.. SyncServe.ContentLines(three)]),
            "long" => (SyncServe.Answer(new SyncFileAnswer(3, hash, hash)), [.. SyncServe.ContentLines("abcdef"u8.ToArray())]),
            "not base64" => (SyncServe.Answer(new SyncFileAnswer(3, hash, hash)), [SyncServe.ContentPrefix + "@@@@"]),

            // No build makes such an answer: written as a host of another would.
            "below nothing" => (SyncServe.AnswerPrefix + $$"""{"length":-1,"contentHash":"{{hash}}","pieceHash":"{{hash}}"}""", []),
            "no piece hash" => (SyncServe.AnswerPrefix + $$"""{"length":3,"contentHash":"{{hash}}","pieceHash":null}""", [.. SyncServe.ContentLines(three)]),
            "piece hash left out" => (SyncServe.AnswerPrefix + $$"""{"length":3,"contentHash":"{{hash}}"}""", [.. SyncServe.ContentLines(three)]),
            "no whole" => (SyncServe.Answer(new SyncFileAnswer(3, null, hash)), [.. SyncServe.ContentLines(three)]),
            "whole of a later piece" => (SyncServe.Answer(new SyncFileAnswer(7, hash, hash)), [.. SyncServe.ContentLines(three)]),
            _ => (SyncServe.Answer(new SyncFileAnswer(804_519_910, hash, hash)), [.. SyncServe.ContentLines(three)]),
        };

        var refusal = await Assert.ThrowsAsync<HarnessException>(() => Answering(answered.Answer, answered.Lines)
            .ReadFileAsync("/home/dev/repo", "a.bin", offset, 1024, TestContext.Current.CancellationToken));

        // A shape this build cannot read is the two ends being different builds (SyncServe.DifferentBuilds), never tried again;
        // a piece cut short, lines lost on the way, the host lost under the request (HostOutages.ArrivedOtherwise). Red on the
        // second where a piece cut short ended as a different build.
        Assert.Equal(
            (HarnessExit.HostUnavailable, expected, arrival is "short" or "past a string's hold"),
            (refusal.ExitCode, refusal.Message, HostOutages.UnreportedIn(refusal)?.End is HostCallEnd.Lost));
    }

    /// <summary>
    /// An operation whose host finished cleanly with no answer line of what it asks - a line lost on the way, or an agent that
    /// answers no such operation as this build asks it - ends in the one code of a host this build cannot work with (15),
    /// whatever the operation: a piece of a file read back or pulled and a directory listed as a copy's existence is, never the wrapped
    /// command failing (20).
    /// </summary>
    [Theory]
    [InlineData("read")]
    [InlineData("pull")]
    [InlineData("list")]
    [InlineData("place-pieces")]
    [InlineData("held")]
    [InlineData("inspect")]
    public async Task AnOperationTheHostFinishedWithNoAnswer_EndsInTheCodeOfAHostThisBuildCannotWorkWith(string operation)
    {
        var transport = new RemoteSyncTransport(
            HostId.Ssh("vps"),
            new HostSession(new HostConnection { Host = HostId.Ssh("vps") }, "dssharness"),
            new ScriptedHostCommands((_, command) => HostResults.Finished(command, HarnessExit.Success)),
            new ConsoleHarnessOutput(new StringWriter(), new StringWriter(), verbose: false));
        var token = TestContext.Current.CancellationToken;

        var refusal = await Assert.ThrowsAsync<HarnessException>(operation switch
        {
            "read" => () => transport.ReadFileAsync("/home/dev/repo", "a.bin", 0, 1024, token),
            "pull" => () => transport.PullFileAsync("/home/dev/repo", "a.bin", 0, 1024, [], token),
            "list" => () => transport.ListFilesAsync("/home/dev/repo", "src", null, token),
            "held" => () => transport.ReadHeldAsync("/home/dev/repo", ["a.bin"], token),
            "place-pieces" => () => transport.PlacePiecesAsync("/home/dev/repo", "a.bin", new FileContent(1, "unread"), token),
            _ => () => transport.InspectAsync("/home/dev/repo", cancellationToken: token),
        });

        Assert.Equal(
            (HarnessExit.HostUnavailable, operation switch
            {
                "read" or "pull" => "ssh vps did not answer with the content of 'a.bin'.",
                "list" => "ssh vps did not answer with what 'src' holds.",
                "held" => "ssh vps did not answer with which of the files asked after '/home/dev/repo' holds.",
                "place-pieces" => "ssh vps did not answer whether 'a.bin' is in place in '/home/dev/repo'.",
                _ => "ssh vps did not answer whether '/home/dev/repo' exists.",
            }),
            (refusal.ExitCode, refusal.Message));
        // The sentence that states the rule: such an operation ends in 15, never 20, beside the rest of that code's cases.
        Assert.Contains(
            Prose.Words(
                "ends in the one code of a host this build cannot work with (`15`, `SyncServe.DifferentBuilds`), never a usage error "
                + "(`10`) of a command line nobody typed nor the wrapped command failing (`20`), and so does an operation whose host "
                + "finished with no answer of what it asks, whatever the operation (`RemoteSyncTransport.Unanswered`, "
                + "`RemoteSyncTransport.LostOnTheWay`),"),
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The transport ends an operation its host left with a line lost on the way, or a piece cut short, in the code of a
    /// host this build cannot work with through the one owner of that code (<see cref="SyncServe.DifferentBuilds"/>), as an
    /// answer it cannot read ends: its own source spells the code nowhere but in its comments, so a change of the owner's code
    /// reaches every end of the transport. Red where the transport built that code itself, a second owner that a change of
    /// the first would leave behind.
    /// </summary>
    [Fact]
    public void TheTransportsEndOfAHostThisBuildCannotWorkWith_IsTheOneOwnersOfThatCode()
    {
        var spelt = Prose.Raw("src", "DssHarness.Core", "Sync", "RemoteSyncTransport.cs")
            .Split('\n')
            .Where(line => !line.TrimStart().StartsWith("///", StringComparison.Ordinal)
                && line.Contains($"{nameof(HarnessExit)}.{nameof(HarnessExit.HostUnavailable)}", StringComparison.Ordinal))
            .Select(line => line.Trim());

        Assert.Empty(spelt);
    }

    /// <summary>
    /// Every count of bytes a host answers is read by one rule: a mutation worker a removal answers, or a copy a host keeps,
    /// holding fewer bytes than none - which nothing holds - and the workers or the copies of one answer holding more bytes
    /// together than a count holds - which no copy holds - are each an answer no build of this tool gives, refused as one
    /// this build cannot read (15) as it is read, before any of it is said, as a file's length and a pull's files are. Red
    /// where a count was taken as answered: a count below none said as a size, and a sum past a count the runtime's checked
    /// one, which ended the command as a defect (70).
    /// </summary>
    /// <param name="answered">What the host answers wrongly.</param>
    /// <param name="why">Why it is refused.</param>
    [Theory]
    [InlineData("a worker below none", "A mutation worker was answered holding -1 bytes, which no mutation worker does.")]
    [InlineData("workers past a count", "the mutation workers removed were answered holding more than 9223372036854775807 bytes together, which no copy holds.")]
    [InlineData("a copy below none", "A copy was answered holding -1 bytes, which no copy does.")]
    [InlineData("copies past a count", "the copies a host keeps were answered holding more than 9223372036854775807 bytes together, which no copy holds.")]
    public async Task AByteCountAHostAnswers_IsRefusedAsAnAnswerThisBuildCannotRead_BelowNoneOrPastACountTogether(string answered, string why)
    {
        var token = TestContext.Current.CancellationToken;
        var pastHalf = ((long.MaxValue / 2) + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);

        // Made as a host of this build would answer, each of one byte, then its counts written as a host of another would.
        static string Workers(int count)
            => SyncServe.Answer(new SyncWorkersAnswer(new WorkersRemoval([.. Enumerable.Range(0, count).Select(at => new WorkerRemoved($"w{at}", 1))], [])));

        static string Copies(int count)
            => SyncServe.Answer(new SyncCopiesAnswer([.. Enumerable.Range(0, count).Select(at => new HostCopyFound($"c{at}", $"/home/dev/c{at}", CopyOrigin.Made, 1))]));

        var (transport, _) = Mounting(answered switch
        {
            "a worker below none" => Workers(1).Replace("\"bytes\":1", "\"bytes\":-1", StringComparison.Ordinal),
            "workers past a count" => Workers(2).Replace("\"bytes\":1", $"\"bytes\":{pastHalf}", StringComparison.Ordinal),
            "a copy below none" => Copies(1).Replace("\"bytes\":1", "\"bytes\":-1", StringComparison.Ordinal),
            _ => Copies(2).Replace("\"bytes\":1", $"\"bytes\":{pastHalf}", StringComparison.Ordinal),
        });

        var refused = await Assert.ThrowsAsync<HarnessException>(answered.Contains("worker", StringComparison.Ordinal)
            ? () => transport.RemoveWorkersAsync("/home/dev/repo", cancellationToken: token)
            : () => transport.ListCopiesAsync("/home/dev/repo", token));

        Assert.Equal(
            (HarnessExit.HostUnavailable, $"The far side answered in a shape this build cannot read: {why}"),
            (refused.ExitCode, refused.Message));
    }

    /// <summary>
    /// What a removal of mutation workers says its workers held together is always its workers' sum, however its workers
    /// are set - as it is made, or on a copy of one given others - and a copy given workers past what a count of bytes holds
    /// together is refused as they are, as a host's answer of them is. Red where the sum was taken once as it was made: a
    /// copy given other workers said the first workers' bytes, and took workers no count holds.
    /// </summary>
    [Fact]
    public void AWorkersRemovalsBytes_AreItsWorkersSum_HoweverItsWorkersAreSet()
    {
        var made = new WorkersRemoval([new WorkerRemoved("w0", 1)], []);
        var pastHalf = (long.MaxValue / 2) + 1;

        var given = made with { Removed = [new WorkerRemoved("w1", 5), new WorkerRemoved("w2", 7)] };
        var refused = Assert.Throws<HarnessException>(() => made with { Removed = [new WorkerRemoved("w1", pastHalf), new WorkerRemoved("w2", pastHalf)] });

        Assert.Equal((1L, 12L), (made.Bytes, given.Bytes));
        Assert.Equal(
            (HarnessExit.HostUnavailable,
                "The far side answered in a shape this build cannot read: the mutation workers removed were answered holding more than 9223372036854775807 bytes together, which no copy holds."),
            (refused.ExitCode, refused.Message));
    }

    /// <summary>
    /// A host's answer of the copies it keeps, or of the mutation workers a removal removed and left, whose list - or a
    /// member of it, or a removal's workers themselves - is answered as none, or left out where every build sends it, is
    /// one no build of this tool gives: refused as it is read (15), naming the member, by the one rule of a list or a member
    /// answered as none - as a manifest's, a listing's and a pruning's are - never read as a defect (70) where a member of it
    /// is read, nor said as a question the host did not answer. Red where the rule was left out: a member of none read as a
    /// count ended the command as a defect, a list of none was said as unanswered or in the runtime's words.
    /// </summary>
    /// <param name="json">What the host answers.</param>
    /// <param name="why">Why it is refused.</param>
    [Theory]
    [InlineData("""{}""", "A listing of a host's copies was answered with its 'copies' as none.")]
    [InlineData("""{"copies":null}""", "A listing of a host's copies was answered with its 'copies' as none.")]
    [InlineData("""{"copies":[null]}""", "A listing of a host's copies was answered with one of its 'copies' as none.")]
    [InlineData("""{"workers":null}""", "A removal of mutation workers was answered with its 'workers' as none.")]
    [InlineData("""{"workers":{"left":[]}}""", "A removal of mutation workers was answered with its 'removed' as none.")]
    [InlineData("""{"workers":{"removed":null,"left":[]}}""", "A removal of mutation workers was answered with its 'removed' as none.")]
    [InlineData("""{"workers":{"removed":[null],"left":[]}}""", "A removal of mutation workers was answered with one of its 'removed' as none.")]
    [InlineData("""{"workers":{"removed":[]}}""", "A removal of mutation workers was answered with its 'left' as none.")]
    [InlineData("""{"workers":{"removed":[],"left":null}}""", "A removal of mutation workers was answered with its 'left' as none.")]
    [InlineData("""{"workers":{"removed":[],"left":[null]}}""", "A removal of mutation workers was answered with one of its 'left' as none.")]
    [InlineData("""{"workers":{"removed":[],"left":[{"path":null,"why":"held","as":"Held"}]}}""", "A mutation worker left was answered with its 'path' as none.")]
    [InlineData("""{"workers":{"removed":[],"left":[{"path":"w0","why":null,"as":"Held"}]}}""", "A mutation worker left was answered with its 'why' as none.")]
    [InlineData("""{"workers":{"removed":[],"left":[{"path":"w0","as":"Held"}]}}""", "A mutation worker left was answered with its 'why' as none.")]
    public async Task AHostsCopiesOrWorkersAnswerOfNone_IsRefusedAsItIsRead_NamingTheMember(string json, string why)
    {
        var token = TestContext.Current.CancellationToken;
        var (transport, _) = Mounting(SyncServe.AnswerPrefix + json);

        var refused = await Assert.ThrowsAsync<HarnessException>(json.Contains("workers", StringComparison.Ordinal)
            ? () => transport.RemoveWorkersAsync("/home/dev/repo", cancellationToken: token)
            : () => transport.ListCopiesAsync("/home/dev/repo", token));

        Assert.Equal(
            (HarnessExit.HostUnavailable, $"The far side answered in a shape this build cannot read: {why}"),
            (refused.ExitCode, refused.Message));
    }

    /// <summary>
    /// A host's answer of the places no pull out of its copy reaches whose list - or a place in it, or a place's path - is
    /// answered as none, or left out where every build sends it, is one no build of this tool gives: refused as it is read
    /// (15), naming the member, by the one rule of a list or a member answered as none - as the copies a host keeps are -
    /// never read as a defect (70) where a place is read for the pull's requests, nor said as a question the host did not
    /// answer. Red where the places were taken as answered: a list of none said as unanswered, a place of none or a path of
    /// none read as a defect.
    /// </summary>
    /// <param name="json">What the host answers.</param>
    /// <param name="why">Why it is refused.</param>
    [Theory]
    [InlineData("""{}""", "A listing of hidden places was answered with its 'places' as none.")]
    [InlineData("""{"places":null}""", "A listing of hidden places was answered with its 'places' as none.")]
    [InlineData("""{"places":[null]}""", "A listing of hidden places was answered with one of its 'places' as none.")]
    [InlineData("""{"places":[{"path":null,"directory":true}]}""", "A hidden place was answered with its 'path' as none.")]
    [InlineData("""{"places":[{"directory":false}]}""", "A hidden place was answered with its 'path' as none.")]
    public async Task AHostsHiddenPlacesAnswerOfNone_IsRefusedAsItIsRead_NamingTheMember(string json, string why)
    {
        var (transport, _) = Mounting(SyncServe.AnswerPrefix + json);

        var refused = await Assert.ThrowsAsync<HarnessException>(
            () => transport.HiddenAsync("/home/dev/repo", [], TestContext.Current.CancellationToken));

        Assert.Equal(
            (HarnessExit.HostUnavailable, $"The far side answered in a shape this build cannot read: {why}"),
            (refused.ExitCode, refused.Message));
    }

    /// <summary>
    /// A piece read back whose bytes arrived whole but not as the far side hashed them is refused naming the piece - the
    /// file, how many bytes, where it starts, and both hashes - and nothing of it is answered: kept, it would cross on as
    /// part of a file nobody sent, found only once the whole file failed its hash, naming no piece of it. What arrived
    /// otherwise than it was sent is the connection's: the ssh host lost under the request (15), which a stage made again
    /// whole tries again on the schedule (HostOutages.ArrivedOtherwise), never the wrapped command failing (20). Red where it
    /// ended 20.
    /// </summary>
    [Fact]
    public async Task APieceReadBackWhoseHashIsWrong_IsRefusedNamingThePiece_AsTheHostLost()
    {
        var piece = "efgh"u8.ToArray();
        var damaged = FileContentHash.Of("efgX"u8);

        var refusal = await Assert.ThrowsAsync<HarnessException>(() => Answering(new SyncFileAnswer(12, null, damaged), [.. SyncServe.ContentLines(piece)])
            .ReadFileAsync("/home/dev/repo", "big.bin", 4, 4, TestContext.Current.CancellationToken));

        Assert.Equal(
            (HarnessExit.HostUnavailable,
                $"'big.bin' changed between ssh vps and here: its piece of 4 byte(s) at byte 4 was read as {damaged} and arrived as "
                + $"{FileContentHash.Of(piece)}. Nothing of it was kept.",
                true),
            (refusal.ExitCode, refusal.Message, HostOutages.UnreportedIn(refusal)?.End is HostCallEnd.Lost));
    }

    /// <summary>
    /// A host's agent that answers what a request carried as arrived otherwise than it was sent
    /// (SyncServe.ArrivedOtherwiseLine) - a piece of a file damaged or out of its turn on the way - ends the request as the
    /// connection's, in the host's words: over ssh the host lost under it (15), tried again on the schedule where a stage is
    /// made again whole; over a WSL distribution, no ssh host, an end no waiting changes (15), as every other end there -
    /// never the wrapped command failing (20), and never taken for an answer, which the agent exiting 0 would have passed.
    /// Red where the line was read past, or the request ended as a command's failure.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task APieceTheHostSaysArrivedOtherwise_EndsTheRequestAsTheConnections(bool wsl)
    {
        var host = wsl ? HostId.Wsl("Ubuntu") : HostId.Ssh("vps");
        const string said = "A piece of 'big.bin' sent to '/home/dev/repo' did not follow what arrived before it: it starts at byte 8, and 4 byte(s) had arrived. Nothing of it was kept.";

        var refusal = await Assert.ThrowsAsync<HarnessException>(() => Answering(SyncServe.ArrivedOtherwiseLine(said), [], host)
            .WritePieceAsync("/home/dev/repo", "big.bin", SyncKit.AnyContent, 8, "ijkl"u8.ToArray(), TestContext.Current.CancellationToken));

        Assert.Equal(
            (HarnessExit.HostUnavailable, $"{host}: {said}", wsl ? typeof(HostCallEnd.Ended) : typeof(HostCallEnd.Lost)),
            (refusal.ExitCode, refusal.Message, HostOutages.UnreportedIn(refusal)?.End.GetType()));
    }

    /// <summary>An empty file is read back as the empty file it is: its answer says so, and no line follows it.</summary>
    [Fact]
    public async Task AnEmptyFileReadBack_IsEmpty()
    {
        var empty = FileContentHash.Of(ReadOnlySpan<byte>.Empty);
        var read = await Answering(new SyncFileAnswer(0, empty, empty), [])
            .ReadFileAsync("/home/dev/repo", "empty.txt", 0, 1024, TestContext.Current.CancellationToken);

        Assert.Equal(new FileContent(0, empty), read.Whole);
        Assert.Empty(read.Bytes);
        Assert.True(read.IsWholeFile);
    }

    /// <summary>
    /// A file larger than a piece is written to a host a piece to a request, and put in place there only once all of it has
    /// arrived - nothing at its path until then, nothing kept aside after - and read back a piece at a time as it was
    /// written; in a batch, the files before it and after it cross as one, and in their order. Held whole inside one request,
    /// a file was refused past what a request's one line could carry.
    /// </summary>
    [Fact]
    public async Task AFileLargerThanAPiece_IsWrittenToAHostInPieces_AndReadBackSo()
    {
        using var temp = new TempDirectory();
        var cancellationToken = TestContext.Current.CancellationToken;
        var root = temp.Combine("copy");
        var harness = new HarnessFactory();
        var asked = new AskedOperations(new HostCommandRunner(harness.ProcessRunner));
        await using var transport = SyncKit.AgentHere(harness, pieceBytes: 4, asked);
        var large = "abcdefghij"u8.ToArray();

        await transport.CreateRootAsync(root, cancellationToken: cancellationToken);
        asked.Operations.Clear();

        await transport.WriteFilesAsync(
            root,
            [new SyncFileContent("a.txt", "a"u8.ToArray()), new SyncFileContent("big.bin", large), new SyncFileContent("z.txt", "z"u8.ToArray())],
            cancellationToken);

        Assert.Equal(
            [
                $"write-many a.txt {FileContentHash.Of("a"u8)}",
                "begin-pieces big.bin 10",
                "write-piece big.bin 0",
                "write-piece big.bin 4",
                "write-piece big.bin 8",
                "place-pieces big.bin 10",
                $"write-many z.txt {FileContentHash.Of("z"u8)}",
            ],
            asked.Operations);
        Assert.Equal("abcdefghij", await File.ReadAllTextAsync(Path.Combine(root, "big.bin"), cancellationToken));
        Assert.Equal("a", await File.ReadAllTextAsync(Path.Combine(root, "a.txt"), cancellationToken));
        Assert.Equal("z", await File.ReadAllTextAsync(Path.Combine(root, "z.txt"), cancellationToken));
        Assert.False(Directory.Exists(Path.Combine(root, LocalSyncTransport.PiecesDirectory)), "pieces were kept aside once the file was in place");

        var first = await transport.ReadFileAsync(root, "big.bin", 0, transport.PieceBytes, cancellationToken);
        var last = await transport.ReadFileAsync(root, "big.bin", 8, transport.PieceBytes, cancellationToken);

        Assert.Equal((10L, FileContentHash.Of(large), "abcd"), (first.Length, first.Content, Encoding.UTF8.GetString(first.Bytes)));
        Assert.Equal((10L, (string?)null, "ij"), (last.Length, last.Content, Encoding.UTF8.GetString(last.Bytes)));
        Assert.Equal(large, (await SyncPieces.ReadWholeAsync(transport, root, "big.bin", cancellationToken)).Contents);
    }

    /// <summary>
    /// A child whose output could be read no more, met by a host's agent as it serves a copy's operation, ends the agent's
    /// command with the code a failure of the machine has, no defect (<see cref="KnownCauses.Meaning"/>) - as it ends any
    /// command typed here - which this machine reads as a copy that could not be measured: its legs unmeasured, to be run
    /// again, never poisoned, nor recorded as a crash of this tool. Red where the command ended as this tool's defect, 70.
    /// </summary>
    [Fact]
    public async Task AChildWhoseOutputCouldBeReadNoMore_AtAHostsAgent_LeavesTheLegsUnmeasured()
    {
        var unread = new ChildOutputUnreadException("git", new IOException("The pipe has been ended."), uncontained: null);
        var meaning = KnownCauses.Meaning(unread);
        var transport = new RemoteSyncTransport(
            HostId.Ssh("vps"),
            new HostSession(new HostConnection { Host = HostId.Ssh("vps") }, "dssharness"),
            new ScriptedHostCommands((_, command) =>
            {
                ScriptedHostCommands.Mark(command);
                return HostResults.Finished(command, meaning.ExitCode, FailureLine.For(HostAgentProtocol.CommandName, meaning.Message));
            }),
            new ConsoleHarnessOutput(new StringWriter(), new StringWriter(), verbose: false));

        var refused = await Assert.ThrowsAsync<HarnessException>(
            () => transport.IndexAsync("/home/dev/repo", ["a.c"], TestContext.Current.CancellationToken));

        Assert.Equal((LegExit.InputsMoved, unread.Message, false), (meaning.ExitCode, meaning.Message, meaning.Defect));
        Assert.True(refused.Unmeasured);
        Assert.Equal(LegVerdict.Unmeasured, Verdicts.ForFailure(refused)?.Verdict);
    }

    /// <summary>
    /// A host's agent that ended its request on a file it met itself that no catch of its answered - a full disk - ends 16
    /// (KnownCauses.MeaningAmong), and the request is the machine's failure there as a 3 is: the legs it was for are unmeasured,
    /// by the one reading of a host's code (LegExit.UnmeasuredAtAHost), never failed as if the code had been judged.
    /// </summary>
    [Fact]
    public async Task AFileTheHostsAgentMetFailing_LeavesTheLegsUnmeasured_NeverFailed()
    {
        var full = new IOException("There is not enough space on the disk.");
        var meaning = KnownCauses.MeaningAmong(full);
        var transport = new RemoteSyncTransport(
            HostId.Ssh("vps"),
            new HostSession(new HostConnection { Host = HostId.Ssh("vps") }, "dssharness"),
            new ScriptedHostCommands((_, command) =>
            {
                ScriptedHostCommands.Mark(command);
                return HostResults.Finished(command, meaning.ExitCode, FailureLine.For(HostAgentProtocol.CommandName, meaning.Message));
            }),
            new ConsoleHarnessOutput(new StringWriter(), new StringWriter(), verbose: false));

        var refused = await Assert.ThrowsAsync<HarnessException>(
            () => transport.IndexAsync("/home/dev/repo", ["a.c"], TestContext.Current.CancellationToken));

        Assert.Equal((HarnessExit.FileFailed, false), (meaning.ExitCode, meaning.Defect));
        Assert.Equal((HarnessExit.FileFailed, true), (refused.ExitCode, refused.Unmeasured));
        Assert.Equal(LegVerdict.Unmeasured, Verdicts.ForFailure(refused)?.Verdict);
    }

    /// <summary>
    /// A far side of the protocol before files crossed in pieces - 14, which a host not yet updated speaks - refuses a
    /// piece of a file this build sends it, before it reads any part of the request it does not know, naming both
    /// protocols and its own version; this machine says so under the host's name, and asks the host to remove what it was
    /// sent, which it refuses alike. Without the protocol raised, such a host would read the request as its own, and turn
    /// it away over whichever operation it happens not to know.
    /// </summary>
    [Fact]
    public async Task AFarSideOfTheProtocolBeforePieces_RefusesAPiece_NamingBothProtocols()
    {
        const int BeforePieces = 14;
        var asked = new List<string>();

        var transport = new RemoteSyncTransport(
            HostId.Ssh("vps"),
            new HostSession(new HostConnection { Host = HostId.Ssh("vps") }, "dssharness"),
            new ScriptedHostCommands((_, command) =>
            {
                // What every build since the protocol was carried does first: the protocol read on its own, and a request in
                // another refused, naming both, with no completion line.
                using var request = System.Text.Json.JsonDocument.Parse(command.StandardInput.Read());
                var protocol = request.RootElement.GetProperty("protocol").GetInt32();

                asked.Add(request.RootElement.GetProperty("arguments")[1].GetString()!);

                if (protocol != BeforePieces)
                {
                    return HostResults.Failed(
                        HarnessExit.UsageError,
                        FailureLine.For(HostAgentProtocol.CommandName, $"the request speaks protocol {protocol}, and DssHarness 0.6.21 on this host speaks {BeforePieces}"));
                }

                // A request it reads, it serves: its mark first.
                ScriptedHostCommands.Mark(command);
                return HostResults.Finished(command, HarnessExit.Success);
            })
            {
                // Refused before it read the request, a host writes no mark: a request it never served lost nothing there.
                Marks = false,
            },
            new ConsoleHarnessOutput(new StringWriter(), new StringWriter(), verbose: false),
            pieceBytes: 4);

        var refusal = await Assert.ThrowsAsync<HarnessException>(
            () => transport.WriteFileAsync("/home/dev/repo", "big.bin", "abcdefghij"u8.ToArray(), TestContext.Current.CancellationToken));

        Assert.Equal(
            (HarnessExit.HostUnavailable,
                $"ssh vps: '{SyncServe.BeginPieces}' never reported how it finished, so it may not have run, or run only in part; the "
                + $"connection ended with exit {HarnessExit.UsageError}: host-agent: FAIL - the request speaks protocol "
                + $"{HostAgentProtocol.Version}, and DssHarness 0.6.21 on this host speaks {BeforePieces}"),
            (refusal.ExitCode, refusal.Message));
        Assert.Equal([SyncServe.BeginPieces], asked);
    }

    /// <summary>
    /// Each of a sync's requests holds the host's input open and writes on it the beat the request says, as a leg's does:
    /// a sync's operation on a host is cancelled there too once neither its asker's input nor its beat reaches it.
    /// </summary>
    [Fact]
    public async Task ASyncsRequest_HoldsItsInputOpen_AndWritesTheBeatItSays()
    {
        HostCommand? sent = null;

        var transport = new RemoteSyncTransport(
            HostId.Ssh("vps"),
            new HostSession(new HostConnection { Host = HostId.Ssh("vps") }, "dssharness"),
            new ScriptedHostCommands((_, command) =>
            {
                sent = command;
                return HostResults.Finished(command, HarnessExit.Success);
            }),
            new ConsoleHarnessOutput(new StringWriter(), new StringWriter(), verbose: false));

        await transport.DropPiecesAsync("/home/dev/repo", "a.txt", TestContext.Current.CancellationToken);

        Assert.NotNull(sent);
        Assert.True(sent.HoldStandardInputOpen);
        Assert.Equal(new InputBeat(TimeSpan.FromSeconds(HostAgentProtocol.BeatSeconds), HostAgentProtocol.BeatLine), sent.StandardInputBeat);
        Assert.Equal(
            HostAgentProtocol.BeatSeconds,
            System.Text.Json.JsonSerializer.Deserialize<HostAgentRequest>(sent.StandardInput.Read(), HostAgentProtocol.JsonOptions)!.BeatSeconds);
    }

    /// <summary>
    /// A request whose connection, ssh or machine was lost after its agent said it serves it, with no report, ends the host
    /// unavailable carrying the loss, what lost it and the request's nonce, for the stage that makes its work again; and the next
    /// request waits first until the host says nothing of the lost one runs there - asked to take it up, answered gone, the
    /// beat that request says written as it waits - so no request of a sync runs on the host beside one it lost.
    /// </summary>
    [Fact]
    public async Task ARequestLostAfterItReachedTheHost_CarriesItsLoss_AndTheNextWaitsForItToEndThere()
    {
        var calls = 0;
        var hosts = new ScriptedHostCommands((_, command) => ++calls switch
        {
            1 => HostResults.Lost(),
            2 => Gone(command),
            _ => HostResults.Finished(command, HarnessExit.Success),
        });
        var transport = OverSsh(hosts);

        var lost = await Assert.ThrowsAsync<HarnessException>(
            () => transport.DropPiecesAsync("/home/dev/repo", "a.txt", TestContext.Current.CancellationToken));
        var first = HostResults.Sent(hosts.Calls[0].Command).Nonce;

        Assert.Equal(
            (HarnessExit.HostUnavailable,
                $"ssh vps: '{SyncServe.DropPieces}' never reported how it finished, so it may not have run, or run only in part; the "
                + "connection ended with exit 255: Connection to 192.0.2.10 closed by remote host."),
            (lost.ExitCode, lost.Message));
        Assert.Equal<(string?, HostCallEnd.Unreported?)>(
            (first, new HostCallEnd.Lost("the connection to ssh vps ended while the work ran (exit 255): Connection to 192.0.2.10 closed by remote host", Unreached: false)),
            (HostOutages.UnreportedIn(lost)?.Nonce, HostOutages.UnreportedIn(lost)?.End));

        await transport.DropPiecesAsync("/home/dev/repo", "a.txt", TestContext.Current.CancellationToken);

        Assert.Equal([$"run {SyncServe.DropPieces}", $"settle {first}", $"run {SyncServe.DropPieces}"], hosts.Calls.Select(call => Asked(call.Command)));

        // The wait writes the beat its request says, so the agent that answers it hears this machine there while it waits.
        Assert.Equal(new InputBeat(TimeSpan.FromSeconds(HostAgentProtocol.BeatSeconds), HostAgentProtocol.BeatLine), hosts.Calls[1].Command.StandardInputBeat);
    }

    /// <summary>
    /// A placing a stop ended here while the host served it - its agent's first line heard or not yet - may still put the file
    /// in place there, so the next request, the removal of what the carry wrote, waits first until the host says nothing of it
    /// runs: asked at once, the removal found no file and the placing then put it there, under "That run has nothing there".
    /// One whose completion line had arrived as the stop came is over, with nothing to wait for. One whose output here could be
    /// read no more - no stop, and no end of the connection's - is waited for as well, its agent's first line heard or not. Red
    /// where a stop left nothing to settle, where only a stop did, and where one unread before the first line was not waited for.
    /// </summary>
    /// <param name="heard">What had been heard of the placing as the stop came.</param>
    /// <param name="settled">Whether the next request waits for it to end first.</param>
    [Theory]
    [InlineData("nothing", true)]
    [InlineData("started", true)]
    [InlineData("finished", false)]
    [InlineData("unread", true)]
    [InlineData("unread before a word", true)]
    public async Task APlacingAStopEndedInFlight_IsSettledBeforeTheNextRequest_UnlessItHadFinished(string heard, bool settled)
    {
        using var stop = new CancellationTokenSource();
        var calls = 0;
        var hosts = new ScriptedHostCommands((_, command) =>
        {
            if (++calls == 1)
            {
                if (heard is not ("nothing" or "unread before a word"))
                {
                    HostResults.Serving(command, HostResults.Sent(command).Nonce!);
                }

                if (heard == "finished")
                {
                    HostResults.Finished(command, HarnessExit.Success);
                }

                if (heard.StartsWith("unread", StringComparison.Ordinal))
                {
                    throw new ChildOutputUnreadException("ssh", new IOException("The pipe has been ended."), uncontained: null);
                }

                stop.Cancel();
                throw new OperationCanceledException(stop.Token);
            }

            return HostResults.Sent(command).Kind == HostAgentRequestKind.Resume ? Gone(command) : HostResults.Finished(command, HarnessExit.Success);
        })
        {
            Marks = false,
        };
        var transport = OverSsh(hosts);

        var ended = await Assert.ThrowsAnyAsync<Exception>(
            () => transport.PlacePiecesAsync("/home/dev/repo", "a.bin", new FileContent(1, "unread"), stop.Token));
        await transport.DropPiecesAsync("/home/dev/repo", "a.bin", SyncPieces.CleanUpUnder(stop.Token));

        var placing = HostResults.Sent(hosts.Calls[0].Command).Nonce;

        if (heard.StartsWith("unread", StringComparison.Ordinal))
        {
            Assert.IsType<ChildOutputUnreadException>(ended);
        }
        else
        {
            Assert.Equal(stop.Token, Assert.IsAssignableFrom<OperationCanceledException>(ended).CancellationToken);
        }

        Assert.Equal(
            settled ? [$"run {SyncServe.PlacePieces}", $"settle {placing}", $"run {SyncServe.DropPieces}"] : [$"run {SyncServe.PlacePieces}", $"run {SyncServe.DropPieces}"],
            hosts.Calls.Select(call => Asked(call.Command)));

        // The sentence that states the rule.
        Assert.Contains(
            Prose.Words(
                "A request a stop ended here before its host said it had finished may still be served there - a file it was placing put in place "
                + "after the stop - so the next request of that transport, a stopped carry's removals among them, waits the same way first "
                + "(`RemoteSyncTransport.SettleAsync`), and nothing is said taken back that the host could still put there; and so after one whose "
                + "output could be read here no more, its agent's first line heard or not."),
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A wait for a lost request to end that is itself lost, after the host's agent said it serves it, carries that loss as
    /// the request's own did, naming the request still unsettled - and the next request waits for it again, rather than run
    /// beside it.
    /// </summary>
    [Fact]
    public async Task AWaitForALostRequestThatIsLostAgain_CarriesTheLoss_AndIsWaitedForAgain()
    {
        var calls = 0;
        var hosts = new ScriptedHostCommands((_, command) =>
        {
            switch (++calls)
            {
                case 1:
                    return HostResults.Lost();

                case 2:
                    HostResults.Serving(command, HostResults.Sent(command).ResumeOf!);
                    return HostResults.Lost();

                case 3:
                    return Gone(command);

                default:
                    return HostResults.Finished(command, HarnessExit.Success);
            }
        });
        var transport = OverSsh(hosts);
        var cancellationToken = TestContext.Current.CancellationToken;

        await Assert.ThrowsAsync<HarnessException>(() => transport.DropPiecesAsync("/home/dev/repo", "a.txt", cancellationToken));
        var first = HostResults.Sent(hosts.Calls[0].Command).Nonce;

        var lostAgain = await Assert.ThrowsAsync<HarnessException>(() => transport.DropPiecesAsync("/home/dev/repo", "a.txt", cancellationToken));

        Assert.Equal(
            (HarnessExit.HostUnavailable,
                "ssh vps: the wait for the request lost or stopped before to end there never reported how it finished, so it may not have run, "
                + "or run only in part; the connection ended with exit 255: Connection to 192.0.2.10 closed by remote host."),
            (lostAgain.ExitCode, lostAgain.Message));
        Assert.Equal<(string?, HostCallEnd.Unreported?)>(
            (first, new HostCallEnd.Lost("the connection to ssh vps ended while the work ran (exit 255): Connection to 192.0.2.10 closed by remote host", Unreached: false)),
            (HostOutages.UnreportedIn(lostAgain)?.Nonce, HostOutages.UnreportedIn(lostAgain)?.End));

        await transport.DropPiecesAsync("/home/dev/repo", "a.txt", cancellationToken);

        Assert.Equal(
            [$"run {SyncServe.DropPieces}", $"settle {first}", $"settle {first}", $"run {SyncServe.DropPieces}"],
            hosts.Calls.Select(call => Asked(call.Command)));
    }

    /// <summary>
    /// A wait for a lost request to end that meets an end no waiting changes - ssh refusing the host's key - carries that end,
    /// with what ended it and the request still unsettled, as the request's own end would: what its stage records a later
    /// try that met it by.
    /// </summary>
    [Fact]
    public async Task AWaitForALostRequestThatMetAnEndNoWaitingChanges_CarriesThatEnd()
    {
        var calls = 0;
        var hosts = new ScriptedHostCommands((_, _) => ++calls == 1 ? HostResults.Lost() : HostResults.Failed(HostProbes.SshFailed, "Host key verification failed.\n"));
        var transport = OverSsh(hosts);
        var cancellationToken = TestContext.Current.CancellationToken;

        await Assert.ThrowsAsync<HarnessException>(() => transport.DropPiecesAsync("/home/dev/repo", "a.txt", cancellationToken));
        var first = HostResults.Sent(hosts.Calls[0].Command).Nonce;

        var ended = await Assert.ThrowsAsync<HarnessException>(() => transport.DropPiecesAsync("/home/dev/repo", "a.txt", cancellationToken));

        Assert.Equal(
            (HarnessExit.HostUnavailable,
                "ssh vps: the wait for the request lost or stopped before to end there never reported how it finished, so it may not have run, "
                + "or run only in part; the connection ended with exit 255: Host key verification failed."),
            (ended.ExitCode, ended.Message));
        Assert.Equal<(string?, HostCallEnd.Unreported?)>(
            (first, new HostCallEnd.Ended("the key ssh vps showed is not the one known for it, so ssh refused it (exit 255): Host key verification failed")),
            (HostOutages.UnreportedIn(ended)?.Nonce, HostOutages.UnreportedIn(ended)?.End));
        Assert.Equal([$"run {SyncServe.DropPieces}", $"settle {first}"], hosts.Calls.Select(call => Asked(call.Command)));
    }

    /// <summary>
    /// What ends a removal proves the file was not removed only where the host refused it, or is known never to have served
    /// it: not sent, as the wait for an earlier request ended first - by its loss, or by a stop - or ended before its agent
    /// started, whatever the end is called. A connection that broke before the agent's first line came, or an ssh or a wsl.exe
    /// that failed itself, whose code no program there can give, leaves that untold, as one that took no more of this machine's
    /// input before that line, one lost under the removal and a stop that came in it do. Red where only an end called unreached was read so: a file never asked removed was said to be one
    /// that may have been; and where any code but ssh's own was read as the program's there: a file the host was still to
    /// remove was said to stand. A placing that ended so is read by the same proof: never served, it put nothing there. Red
    /// where only one that never reached the host was read so. A startup file's line that an exception ended a process, then
    /// an end over ssh above 128 - an <c>ssh</c> here a signal ended has such a code too - is no defect of the agent's: untold,
    /// settled. Red where the line was read beside any code a program there could give: the next request went out at once. An ssh that never opened a session served nothing whatever
    /// became of its input, and the next request is asked at once: red where the file was said to stand and the next request
    /// waited for it all the same.
    /// </summary>
    /// <param name="ended">How the removal ended; after a startup file's line, one a program of the host's own shell prints ahead of the agent.</param>
    /// <param name="wsl">Whether over WSL, rather than ssh.</param>
    /// <param name="stands">Whether the file is proved to stand.</param>
    [Theory]
    [InlineData("the wait lost", false, true)]
    [InlineData("the wait stopped", false, true)]
    [InlineData("unreached", false, true)]
    [InlineData("key refused", false, true)]
    [InlineData("login refused", false, true)]
    [InlineData("configuration refused", false, true)]
    [InlineData("configuration badly valued", false, true)]
    [InlineData("configuration open to others", false, true)]
    [InlineData("unreached, its input ended", false, true)]
    [InlineData("no program", false, true)]
    [InlineData("no program", true, true)]
    [InlineData("not started", false, true)]
    [InlineData("refused", false, true)]
    [InlineData("broken before a word", false, false)]
    [InlineData("broken before a word", true, false)]
    [InlineData("a pinned call unreached, then broken before a word", false, false)]
    [InlineData("a pinned call refused the key, then broken before a word", false, false)]
    [InlineData("a startup file's unreached host, then broken", false, false)]
    [InlineData("a startup file's refused key, then broken", false, false)]
    [InlineData("a startup file's refused login, then broken", false, false)]
    [InlineData("a startup file's configuration, then broken", false, false)]
    [InlineData("a startup file's defect, then broken", false, false)]
    [InlineData("a startup file's defect, then a signal", false, false)]
    [InlineData("a startup file's defect, then an abort", false, false)]
    [InlineData("a startup file's unreached host, with nothing after", false, false)]
    [InlineData("ended by a signal", false, false)]
    [InlineData("failed itself", false, false)]
    [InlineData("failed itself", true, false)]
    [InlineData("input ended before a word", false, false)]
    [InlineData("input ended before a word", true, false)]
    [InlineData("lost", false, false)]
    [InlineData("stopped", false, false)]
    public async Task TheEndOfARemoval_ProvesTheFileStands_OnlyWhereItWasRefusedOrNeverServed(string ended, bool wsl, bool stands)
    {
        const string Broken = "Connection closed by remote host.\n";

        using var stop = new CancellationTokenSource();
        var waits = ended.StartsWith("the wait", StringComparison.Ordinal);
        var calls = 0;
        var hosts = new ScriptedHostCommands((_, command) =>
        {
            if (++calls > (waits ? 2 : 1))
            {
                return HostResults.Sent(command).Kind == HostAgentRequestKind.Resume ? Gone(command) : HostResults.Finished(command, HarnessExit.Success);
            }

            // The request before, which the removal waits for first: lost once its agent had started.
            if (waits && calls == 1)
            {
                HostResults.Serving(command, HostResults.Sent(command).Nonce!);
                return HostResults.Lost(command);
            }

            switch (ended)
            {
                case "the wait stopped" or "stopped":
                    if (!waits)
                    {
                        HostResults.Serving(command, HostResults.Sent(command).Nonce!);
                    }

                    stop.Cancel();
                    throw new OperationCanceledException(stop.Token);
                case "the wait lost" or "broken before a word":
                    return HostResults.Lost();
                case "unreached":
                    return HostResults.Failed(HostProbes.SshFailed, "ssh: connect to host vps port 22: Connection timed out\n");
                case "key refused":
                    return HostResults.Failed(HostProbes.SshFailed, "Host key verification failed.\n");
                case "unreached, its input ended":
                    return HostResults.Failed(HostProbes.SshFailed, "ssh: connect to host vps port 22: Connection timed out\n") with
                    {
                        BeatLost = new BeatLoss("The pipe is being closed.", Ended: true),
                    };
                case "configuration refused":
                    return HostResults.Failed(HostProbes.SshFailed, "/home/dev/.ssh/config: line 3: Bad configuration option: hostt\n");
                case "configuration badly valued":
                    return HostResults.Failed(
                        HostProbes.SshFailed,
                        "/home/dev/.ssh/config line 3: Bad port 'abc'.\n/home/dev/.ssh/config: terminating, 1 bad configuration options\n");
                case "configuration open to others":
                    return HostResults.Failed(HostProbes.SshFailed, "Bad owner or permissions on /home/dev/.ssh/config\n");
                case "a pinned call unreached, then broken before a word":
                    return HostResults.Lost(Broken) with { EarlierError = "ssh: connect to host vps port 22: Connection timed out\n" };
                case "a pinned call refused the key, then broken before a word":
                    return HostResults.Lost(Broken) with { EarlierError = "Host key verification failed.\n" };
                case "a startup file's unreached host, then broken":
                    return HostResults.Lost("ssh: connect to host vps port 22: Connection timed out\n" + Broken);
                case "a startup file's refused key, then broken":
                    return HostResults.Lost("Host key verification failed.\n" + Broken);
                case "a startup file's refused login, then broken":
                    return HostResults.Lost("dev@vps: Permission denied (publickey).\n" + Broken);
                case "a startup file's configuration, then broken":
                    return HostResults.Lost("/home/dev/.ssh/config: line 3: Bad configuration option: hostt\n" + Broken);
                case "a startup file's defect, then broken":
                    return HostResults.Lost("Unhandled exception. System.Exception: a profile's own\n" + Broken);
                case "a startup file's defect, then a signal":
                    return HostResults.Failed(137, "Unhandled exception. System.Exception: a profile's own\n");
                case "a startup file's defect, then an abort":
                    return HostResults.Failed(134, "Unhandled exception. System.Exception: a profile's own\n");
                case "a startup file's unreached host, with nothing after":
                    return HostResults.Lost("ssh: connect to host git.example.invalid port 22: Connection timed out\n");
                case "ended by a signal":
                    return HostResults.Failed(137, string.Empty);
                case "login refused":
                    return HostResults.Failed(HostProbes.SshFailed, "dev@vps: Permission denied (publickey).\n");
                case "input ended before a word":
                    return HostResults.Failed(1, string.Empty) with { BeatLost = new BeatLoss("The pipe is being closed.", Ended: true) };
                case "no program":
                    return HostResults.Failed(127, "dssharness: not found\n");
                case "failed itself":
                    return HostResults.Failed(-1, string.Empty);
                case "not started":
                    throw HostResults.TransportWouldNotStart(HostId.Ssh("vps"));
                case "refused":
                    HostResults.Serving(command, HostResults.Sent(command).Nonce!);
                    return HostResults.Finished(command, HarnessExit.Refused);
                default:
                    HostResults.Serving(command, HostResults.Sent(command).Nonce!);
                    return HostResults.Lost(command);
            }
        })
        {
            Marks = false,
        };
        var host = wsl ? HostId.Wsl("Example-Linux") : HostId.Ssh("vps");
        var transport = wsl
            ? new RemoteSyncTransport(
                host,
                new HostSession(new HostConnection { Host = host, Distribution = host.Name }, "dssharness"),
                hosts,
                new ConsoleHarnessOutput(new StringWriter(), new StringWriter(), verbose: false))
            : OverSsh(hosts);

        if (waits)
        {
            await Assert.ThrowsAsync<HarnessException>(() => transport.DropPiecesAsync("/home/dev/repo", "before.txt", TestContext.Current.CancellationToken));
        }

        var raised = await Assert.ThrowsAnyAsync<Exception>(() => transport.DropPiecesAsync("/home/dev/repo", "a.txt", stop.Token));

        Assert.Equal((waits ? 2 : 1, stands, stands), (hosts.Calls.Count, SyncPieces.RemovedNothing(raised), SyncPieces.PutNothing(raised)));
        Assert.Equal(stop.IsCancellationRequested, raised is OperationCanceledException);

        // Waited for by the next request where it may still be served, as the one before it that it waited for is.
        await transport.DropPiecesAsync("/home/dev/repo", "after.txt", TestContext.Current.CancellationToken);

        Assert.Equal(waits || !stands ? HostAgentRequestKind.Resume : HostAgentRequestKind.Run, HostResults.Sent(hosts.Calls[waits ? 2 : 1].Command).Kind);

        // The sentence that states the rule.
        Assert.Contains(
            Prose.Words(
                "A connection that ended before its agent's first line came, for no cause that says none started - ssh that broke, an `ssh` or a "
                + "`wsl.exe` that failed itself rather than the program there giving its own code (`HostOutages.GaveItsOwnCode`), an `ssh` a signal ended, "
                + "which Linux and macOS give the code a program there would have - leaves that untold, so its "
                + "request is settled too (`HostOutages.NeverServed`). The causes that say none started are ssh's own before a session - a "
                + "configuration it could not read, a host it never reached, a key or a login refused - whatever became of what this machine wrote "
                + "to it, and that one rule alone says it, never what the end is called. They are read by one owner (`SshEnd`), of the last call made "
                + "alone - what a pinned call said before it was made again is shown, and proves nothing of the second - and only as ssh's own last "
                + "word, naming the host, port and user this call went to where it names any: a startup file's ssh or git prints the same line on the "
                + "same stream, ahead of the connection that then broke. Every ssh call is made at ssh's own log level (`LogLevel=INFO`), "
                + "whatever a configuration asks, so a quieter one never hides the words a session that broke ends with; ssh's words for a "
                + "connection it gives up are passed over only right after the banner that never came, and a jump's closing words only on a "
                + "call that goes through a jump host or a command. One case is left undecidable: a host's own ssh session that ends 255 with "
                + "no words of ssh's after a startup file's line of such a cause that names no host, port or user - or, on a call through a "
                + "jump host or a command, whose jump's own ssh may name any host, one that names another host than this call's - reads as "
                + "ssh's own end of this call."),
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A request that never reached the host - ssh never connected - is a host lost that may be waking, carried as one, and
    /// ran nothing there: the next request is asked at once, with nothing to wait for.
    /// </summary>
    [Fact]
    public async Task ARequestThatNeverReachedTheHost_IsLost_WithNothingToWaitFor()
    {
        var calls = 0;
        var hosts = new ScriptedHostCommands((_, command) =>
        {
            if (++calls == 1)
            {
                return HostResults.Failed(HostProbes.SshFailed, "ssh: connect to host vps port 22: Connection timed out\n");
            }

            ScriptedHostCommands.Mark(command);
            return HostResults.Finished(command, HarnessExit.Success);
        })
        {
            Marks = false,
        };
        var transport = OverSsh(hosts);

        var lost = await Assert.ThrowsAsync<HarnessException>(
            () => transport.DropPiecesAsync("/home/dev/repo", "a.txt", TestContext.Current.CancellationToken));

        Assert.Equal(
            (HarnessExit.HostUnavailable, "ssh vps: the host could not be reached: ssh said ssh: connect to host vps port 22: Connection timed out"),
            (lost.ExitCode, lost.Message));
        Assert.Equal<HostCallEnd.Unreported?>(
            new HostCallEnd.Lost("ssh vps did not answer: the host could not be reached: ssh said ssh: connect to host vps port 22: Connection timed out", Unreached: true),
            HostOutages.UnreportedIn(lost)?.End);

        await transport.DropPiecesAsync("/home/dev/repo", "a.txt", TestContext.Current.CancellationToken);

        Assert.Equal([$"run {SyncServe.DropPieces}", $"run {SyncServe.DropPieces}"], hosts.Calls.Select(call => Asked(call.Command)));
    }

    /// <summary>
    /// A request whose host's own DssHarness failed as a defect with no report, where the program there gave a code of its own
    /// - the runtime saying an exception ended it, or the code a defect has - meets the same defect if it is made again: the host is
    /// unavailable in its words, carrying the defect as an end no waiting changes - no loss for its stage to make again,
    /// what its stage records a later try that met it by - and the next request is asked at once, with nothing to wait for.
    /// </summary>
    [Theory]
    [InlineData(82, "Unhandled exception. System.InvalidOperationException: the defect.\n   at Somewhere()\n", ": Unhandled exception. System.InvalidOperationException: the defect. / at Somewhere()")]
    [InlineData(HarnessExit.InternalError, "host-agent: FAIL - the defect\n", ": host-agent: FAIL - the defect")]
    public async Task ARequestWhoseDssHarnessFailedAsADefect_IsSaid_AndCarriesTheDefectAsItsEnd(int exitCode, string error, string said)
    {
        var calls = 0;
        var hosts = new ScriptedHostCommands((_, command) => ++calls == 1 ? HostResults.Failed(exitCode, error) : HostResults.Finished(command, HarnessExit.Success));
        var transport = OverSsh(hosts);

        var ended = await Assert.ThrowsAsync<HarnessException>(
            () => transport.DropPiecesAsync("/home/dev/repo", "a.txt", TestContext.Current.CancellationToken));

        Assert.Equal(
            (HarnessExit.HostUnavailable,
                $"ssh vps: '{SyncServe.DropPieces}' never reported how it finished, so it may not have run, or run only in part; the "
                + $"connection ended with exit {exitCode}{said}",
                (HostCallEnd.Unreported?)new HostCallEnd.Ended($"the host's DssHarness on ssh vps failed as a defect (exit {exitCode}){said}")),
            (ended.ExitCode, ended.Message, HostOutages.UnreportedIn(ended)?.End));

        await transport.DropPiecesAsync("/home/dev/repo", "a.txt", TestContext.Current.CancellationToken);

        Assert.Equal([$"run {SyncServe.DropPieces}", $"run {SyncServe.DropPieces}"], hosts.Calls.Select(call => Asked(call.Command)));
    }

    /// <summary>
    /// A request whose agent said it serves it and then that an exception ended it - its own words, after its started line -
    /// failed as a defect whatever the code it ended with, a signal's above 128 over ssh among them: carried as that defect,
    /// and the next request is asked at once, with nothing to wait for. Red where the line was read only beside a code of
    /// the program's own: the agent that had ended was waited for.
    /// </summary>
    [Fact]
    public async Task ARequestWhoseAgentSaidItsDefectAfterItsStartedLine_IsTheDefect_WhateverItsCode()
    {
        string? nonce = null;
        var hosts = new ScriptedHostCommands((_, command) =>
        {
            if (nonce is not null)
            {
                return HostResults.Finished(command, HarnessExit.Success);
            }

            nonce = HostResults.Sent(command).Nonce!;
            HostResults.Serving(command, nonce);

            return HostResults.Failed(command, 134, "Unhandled exception. System.InvalidOperationException: the defect.\n");
        })
        {
            Marks = false,
        };
        var transport = OverSsh(hosts);

        var ended = await Assert.ThrowsAsync<HarnessException>(
            () => transport.DropPiecesAsync("/home/dev/repo", "a.txt", TestContext.Current.CancellationToken));

        Assert.Equal<HostCallEnd.Unreported?>(
            new HostCallEnd.Ended(
                $"the host's DssHarness on ssh vps failed as a defect (exit 134): {HostAgentProtocol.StartedLine(nonce!)} / Unhandled exception. "
                + "System.InvalidOperationException: the defect"),
            HostOutages.UnreportedIn(ended)?.End);

        await transport.DropPiecesAsync("/home/dev/repo", "a.txt", TestContext.Current.CancellationToken);

        Assert.Equal([$"run {SyncServe.DropPieces}", $"run {SyncServe.DropPieces}"], hosts.Calls.Select(call => Asked(call.Command)));
    }

    /// <summary>
    /// A request whose agent said it serves it, wrote more of its own words than the end of a stream kept here holds
    /// (<see cref="ProcessRunner.TailLength"/>), and then that an exception ended it, failed as a defect whatever its code, a
    /// signal's above 128 over ssh among them: read as its lines arrived, never searched for in the kept end, which by then holds
    /// nothing of its started line - carried as that defect, and the next request is asked at once, with nothing to wait for.
    /// Red where the started line was searched for in the kept end: the crash was a host lost, waited for first.
    /// </summary>
    [Fact]
    public async Task ARequestWhoseAgentSaidItsDefectPastTheKeptEndOfItsStream_IsTheDefect()
    {
        string? nonce = null;
        var kept = string.Empty;
        var hosts = new ScriptedHostCommands((_, command) =>
        {
            if (nonce is not null)
            {
                return HostResults.Finished(command, HarnessExit.Success);
            }

            nonce = HostResults.Sent(command).Nonce!;
            HostResults.Serving(command, nonce);
            kept = HostResults.Kept(Crashed(command, HostAgentProtocol.StartedLine(nonce)));

            return HostResults.Failed(134, kept);
        })
        {
            Marks = false,
        };
        var transport = OverSsh(hosts);

        var ended = await Assert.ThrowsAsync<HarnessException>(
            () => transport.DropPiecesAsync("/home/dev/repo", "a.txt", TestContext.Current.CancellationToken));

        Assert.Equal(
            (HarnessExit.HostUnavailable,
                $"ssh vps: '{SyncServe.DropPieces}' never reported how it finished, so it may not have run, or run only in part; the "
                + $"connection ended with exit 134{HostProbes.Detail(kept)}",
                (HostCallEnd.Unreported?)new HostCallEnd.Ended($"the host's DssHarness on ssh vps failed as a defect (exit 134){HostProbes.Detail(kept).TrimEnd('.')}")),
            (ended.ExitCode, ended.Message, HostOutages.UnreportedIn(ended)?.End));

        await transport.DropPiecesAsync("/home/dev/repo", "a.txt", TestContext.Current.CancellationToken);

        Assert.Equal([$"run {SyncServe.DropPieces}", $"run {SyncServe.DropPieces}"], hosts.Calls.Select(call => Asked(call.Command)));
    }

    /// <summary>
    /// The wait for a request lost before, whose agent said it serves the wait, wrote more of its own words than the end of a
    /// stream kept here holds (<see cref="ProcessRunner.TailLength"/>), and then that an exception ended it, failed as a defect
    /// whatever its code: read as its lines arrived, never searched for in the kept end - carried as that defect, never a host
    /// lost again. Red where the started line was searched for in the kept end: the crash was a host lost.
    /// </summary>
    [Fact]
    public async Task AWaitWhoseAgentSaidItsDefectPastTheKeptEndOfItsStream_IsTheDefect()
    {
        var kept = string.Empty;
        var hosts = new ScriptedHostCommands((_, command) =>
        {
            var request = HostResults.Sent(command);

            if (request.Kind == HostAgentRequestKind.Run)
            {
                HostResults.Serving(command, request.Nonce!);
                return HostResults.Lost(command);
            }

            HostResults.Serving(command, request.ResumeOf!);
            kept = HostResults.Kept(Crashed(command, HostAgentProtocol.StartedLine(request.ResumeOf!)));

            return HostResults.Failed(134, kept);
        })
        {
            Marks = false,
        };
        var transport = OverSsh(hosts);

        await Assert.ThrowsAsync<HarnessException>(() => transport.DropPiecesAsync("/home/dev/repo", "a.txt", TestContext.Current.CancellationToken));

        var ended = await Assert.ThrowsAsync<HarnessException>(
            () => transport.DropPiecesAsync("/home/dev/repo", "b.txt", TestContext.Current.CancellationToken));

        Assert.Equal(
            (HarnessExit.HostUnavailable,
                "ssh vps: the wait for the request lost or stopped before to end there never reported how it finished, so it may not "
                + $"have run, or run only in part; the connection ended with exit 134{HostProbes.Detail(kept)}",
                (HostCallEnd.Unreported?)new HostCallEnd.Ended($"the host's DssHarness on ssh vps failed as a defect (exit 134){HostProbes.Detail(kept).TrimEnd('.')}")),
            (ended.ExitCode, ended.Message, HostOutages.UnreportedIn(ended)?.End));
        Assert.Equal(
            [$"run {SyncServe.DropPieces}", $"settle {HostResults.Sent(hosts.Calls[0].Command).Nonce}"],
            hosts.Calls.Select(call => Asked(call.Command)));
    }

    /// <summary>
    /// The stream of an agent that said it serves a request, then more of its own words than the end of a stream kept here
    /// holds, each handed on as it came, and then that an exception ended it: the whole of it, its started line first.
    /// </summary>
    private static string Crashed(HostCommand command, string started)
    {
        var stream = new StringBuilder(started).Append('\n');

        for (var index = 0; index < ProcessRunner.TailLength / 32; index++)
        {
            var line = $"{HostAgentProtocol.CommandName}: the copy is busy, a wait of {index:D6}";
            command.OnErrorLine?.Invoke(line);
            stream.Append(line).Append('\n');
        }

        command.OnErrorLine?.Invoke("Unhandled exception. System.InvalidOperationException: the defect.");

        return stream.Append("Unhandled exception. System.InvalidOperationException: the defect.\n").ToString();
    }

    /// <summary>
    /// A request over WSL that ended with no report is no host lost over ssh: unavailable, carrying an end no waiting
    /// changes - nothing to make again. But <c>wsl.exe</c> may end while the distribution lives on and serves it, its agent's
    /// first line heard or not, so the next request waits first until the host says nothing of it runs; one no agent started
    /// for, the program there giving its own code, ran nothing, and one whose agent failed as a defect has ended - by its own
    /// line after its started line, or before it, the runtime there giving its code - so after either the next is asked at
    /// once. Each end carries what the stream did, the agent's started line among it where it wrote one. Red
    /// where only a host called lost was settled: a carry's removal went out beside the placing still served, which then put
    /// the file there; and where an agent that had ended was waited for, by the build whose defect ended it - its runtime's
    /// line beside a code above 128 among them, which over WSL is the program's own, no <c>ssh</c> here between.
    /// </summary>
    /// <param name="started">Whether the agent had said it serves the request before the end.</param>
    /// <param name="code">What the connection ended with.</param>
    /// <param name="why">What was said as it ended.</param>
    /// <param name="settled">Whether the next request waits for it to end first.</param>
    [Theory]
    [InlineData(true, 255, "Connection reset", true)]
    [InlineData(false, 255, "Connection reset", true)]
    [InlineData(false, -1, "Catastrophic failure", true)]
    [InlineData(false, 127, "dssharness: not found", false)]
    [InlineData(true, HarnessExit.InternalError, "host-agent: FAIL - the defect", false)]
    [InlineData(true, 134, "Unhandled exception. System.Exception: the defect", false)]
    [InlineData(false, 134, "Unhandled exception. System.Exception: the defect", false)]
    public async Task ARequestOverWslWithNoReport_IsNoHostLost_AndIsSettledFirst_UnlessNothingOfItRuns(bool started, int code, string why, bool settled)
    {
        var calls = 0;
        var hosts = new ScriptedHostCommands((_, command) =>
        {
            if (++calls == 1)
            {
                if (started)
                {
                    HostResults.Serving(command, HostResults.Sent(command).Nonce!);
                }

                return HostResults.Failed(command, code, why + "\n");
            }

            return HostResults.Sent(command).Kind == HostAgentRequestKind.Resume ? Gone(command) : HostResults.Finished(command, HarnessExit.Success);
        })
        {
            Marks = false,
        };
        var transport = new RemoteSyncTransport(
            HostId.Wsl("Example-Linux"),
            new HostSession(new HostConnection { Host = HostId.Wsl("Example-Linux"), Distribution = "Example-Linux" }, "dssharness"),
            hosts,
            new ConsoleHarnessOutput(new StringWriter(), new StringWriter(), verbose: false));

        var ended = await Assert.ThrowsAsync<HarnessException>(
            () => transport.DropPiecesAsync("/home/dev/repo", "a.txt", TestContext.Current.CancellationToken));
        var carried = (started ? $"{HostAgentProtocol.StartedLine(HostResults.Sent(hosts.Calls[0].Command).Nonce!)} / " : string.Empty) + why;

        Assert.Equal(
            (HarnessExit.HostUnavailable,
                $"wsl Example-Linux: '{SyncServe.DropPieces}' never reported how it finished, so it may not have run, or run only in "
                + $"part; the connection ended with exit {code}: {carried}",
                (HostCallEnd.Unreported?)new HostCallEnd.Ended($"the work on wsl Example-Linux ended with no report (exit {code}): {carried}")),
            (ended.ExitCode, ended.Message, HostOutages.UnreportedIn(ended)?.End));

        await transport.DropPiecesAsync("/home/dev/repo", "a.txt", TestContext.Current.CancellationToken);

        Assert.Equal(
            settled
                ? [$"run {SyncServe.DropPieces}", $"settle {HostResults.Sent(hosts.Calls[0].Command).Nonce}", $"run {SyncServe.DropPieces}"]
                : [$"run {SyncServe.DropPieces}", $"run {SyncServe.DropPieces}"],
            hosts.Calls.Select(call => Asked(call.Command)));

        // The sentence that states the rule.
        Assert.Contains(
            Prose.Words(
                "A request whose agent had started and whose completion line was never heard is settled so before the transport's next one whatever "
                + "its end is called - a host lost over ssh, or an end over WSL, which no waiting makes again: `wsl.exe` may end while the distribution "
                + "lives on and serves it. One whose agent failed as a defect (`HostOutages.EndedAsADefect`) has ended there, so the next is asked at once."),
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A request that met an ssh host that may be asleep keeps connecting for the host's wake window, as the host's first
    /// connection does, all inside the one request: the same request, made again, every poll of the window - through the
    /// transport every sync of an ssh host is given.
    /// </summary>
    [Fact]
    public async Task ARequestThatMetASleepingHost_KeepsConnectingForItsWakeWindow()
    {
        var harness = new HarnessFactory();
        var clock = new JumpingClock();
        var calls = 0;
        var hosts = new ScriptedHostCommands((_, command) =>
        {
            if (++calls < 3)
            {
                return HostResults.Failed(HostProbes.SshFailed, "ssh: connect to host vps port 22: Connection timed out\n");
            }

            ScriptedHostCommands.Mark(command);
            return HostResults.Finished(command, HarnessExit.Success);
        })
        {
            Marks = false,
        };
        var transport = new SyncTransportFactory(
                harness.FileSystem,
                new ManifestBuilder(harness.FileSystem, harness.Platform),
                harness.GitClient,
                hosts,
                harness.Platform,
                harness.Windows,
                harness.Output,
                NSubstitute.Substitute.For<ICopyClaims>(),
                harness.RunLock,
                new SshWakeWindow(NSubstitute.Substitute.For<INameLookup>(), clock, TimeSpan.FromSeconds(3)))
            .For(new HostReport
            {
                Host = HostId.Ssh("vps"),
                Session = new HostSession(new HostConnection { Host = HostId.Ssh("vps"), Address = "vps", WakeWaitSeconds = 9 }, "dssharness"),
            });

        await transport.DropPiecesAsync("/home/dev/repo", "a.txt", TestContext.Current.CancellationToken);

        // The window's two connections after the first, 3 s apart, the last 6 s in: inside its 9 s.
        Assert.Equal([TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(3)], clock.Waits);
        Assert.Equal(3, hosts.Calls.Count);
        Assert.Single(hosts.Calls.Select(call => HostResults.Sent(call.Command).Nonce).Distinct());
    }

    /// <summary>
    /// A stop in the wait between two tries of a host that may be asleep, no try of which reached it, ended a request the host
    /// was never given: the file it was to remove is proved to stand, and the next request is asked at once. One that comes
    /// while a later try is under way leaves both untold. Red where the stop said nothing of what its tries had come to, and
    /// where a try that never reached the host spoke for the one after it.
    /// </summary>
    /// <param name="trying">Whether a second try is under way as the stop comes, rather than the wait for it.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AStopBetweenTwoTriesOfASleepingHost_EndsARequestNeverServed(bool trying)
    {
        using var stop = new CancellationTokenSource();
        var calls = 0;
        var hosts = new ScriptedHostCommands((_, command) =>
        {
            switch (++calls)
            {
                case 1:
                    if (!trying)
                    {
                        stop.Cancel();
                    }

                    return HostResults.Failed(HostProbes.SshFailed, "ssh: connect to host vps port 22: Connection timed out\n");

                case 2 when trying:
                    stop.Cancel();
                    throw new OperationCanceledException(stop.Token);

                default:
                    return HostResults.Sent(command).Kind == HostAgentRequestKind.Resume ? Gone(command) : HostResults.Finished(command, HarnessExit.Success);
            }
        })
        {
            Marks = false,
        };
        var transport = new RemoteSyncTransport(
            HostId.Ssh("vps"),
            new HostSession(new HostConnection { Host = HostId.Ssh("vps"), Address = "vps", WakeWaitSeconds = 9 }, "dssharness"),
            hosts,
            new ConsoleHarnessOutput(new StringWriter(), new StringWriter(), verbose: false),
            wakeWindow: new SshWakeWindow(NSubstitute.Substitute.For<INameLookup>(), new JumpingClock(), TimeSpan.FromSeconds(3)));

        var stopped = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => transport.DropPiecesAsync("/home/dev/repo", "a.txt", stop.Token));

        Assert.Equal((trying ? 2 : 1, !trying), (hosts.Calls.Count, SyncPieces.RemovedNothing(stopped)));

        await transport.DropPiecesAsync("/home/dev/repo", "a.txt", TestContext.Current.CancellationToken);

        Assert.Equal(
            trying
                ? [$"run {SyncServe.DropPieces}", $"run {SyncServe.DropPieces}", $"settle {HostResults.Sent(hosts.Calls[0].Command).Nonce}", $"run {SyncServe.DropPieces}"]
                : [$"run {SyncServe.DropPieces}", $"run {SyncServe.DropPieces}"],
            hosts.Calls.Select(call => Asked(call.Command)));

        // The sentence that states the rule.
        Assert.Contains(
            Prose.Words(
                "One a stop ended between two tries of a host that may be asleep, none of which reached it, was never served: nothing is waited "
                + "for, and a file it was to remove is said to be there."),
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>A sync's transport to ssh vps, through <paramref name="hosts"/>.</summary>
    private static RemoteSyncTransport OverSsh(ScriptedHostCommands hosts) => new(
        HostId.Ssh("vps"),
        new HostSession(new HostConnection { Host = HostId.Ssh("vps"), Address = "vps", User = "dev" }, "dssharness"),
        hosts,
        new ConsoleHarnessOutput(new StringWriter(), new StringWriter(), verbose: false));

    /// <summary>What the host's agent asked to take up a request no longer running says: that it serves it, and found it gone.</summary>
    private static ProcessResult Gone(HostCommand command)
    {
        HostResults.Resumed(command, HostRunState.Gone);
        return HostResults.Ok(string.Empty);
    }

    /// <summary>
    /// What <paramref name="command"/> asked of the host: the sync operation it runs, or, for the request it waits to end,
    /// that request's nonce.
    /// </summary>
    private static string Asked(HostCommand command)
        => HostResults.Sent(command) is { Kind: HostAgentRequestKind.Resume, ResumeOf: { } of }
            ? $"settle {of}"
            : $"run {HostResults.Sent(command).Arguments[1].Text}";

    /// <summary>
    /// A host whose agent answers a request with <paramref name="answer"/> - a line, where there is one - having written
    /// <paramref name="error"/>, and finishes with <paramref name="exitCode"/>; and the arguments of the request it was sent,
    /// as it reads them.
    /// </summary>
    private static (RemoteSyncTransport Transport, List<string> Asked) Mounting(string? answer, int exitCode = HarnessExit.Success, string error = "")
    {
        var asked = new List<string>();
        var transport = new RemoteSyncTransport(
            HostId.Ssh("vps"),
            new HostSession(new HostConnection { Host = HostId.Ssh("vps") }, "dssharness"),
            new ScriptedHostCommands((_, command) =>
            {
                asked.AddRange(System.Text.Json.JsonSerializer.Deserialize<HostAgentRequest>(command.StandardInput.Read(), HostAgentProtocol.JsonOptions)!.Arguments
                    .Select(argument => argument.Text));

                if (answer is not null)
                {
                    command.OnOutputLine?.Invoke(answer);
                }

                return HostResults.Finished(command, exitCode, error);
            }),
            new ConsoleHarnessOutput(new StringWriter(), new StringWriter(), verbose: false));

        return (transport, asked);
    }

    /// <summary>A host whose agent answers a read with <paramref name="answer"/>, then <paramref name="lines"/>.</summary>
    private static RemoteSyncTransport Answering(SyncFileAnswer answer, string[] lines) => Answering(SyncServe.Answer(answer), lines);

    /// <summary>
    /// A transport whose host - <paramref name="host"/>, or the ssh host vps - answers a read with the answer line
    /// <paramref name="answer"/>, then <paramref name="lines"/>.
    /// </summary>
    private static RemoteSyncTransport Answering(string answer, string[] lines, HostId? host = null) => new(
        host ?? HostId.Ssh("vps"),
        new HostSession(new HostConnection { Host = host ?? HostId.Ssh("vps") }, "dssharness"),
        new ScriptedHostCommands((_, command) =>
        {
            command.OnOutputLine?.Invoke(answer);

            foreach (var line in lines)
            {
                command.OnOutputLine?.Invoke(line);
            }

            return HostResults.Finished(command, HarnessExit.Success);
        }),
        new ConsoleHarnessOutput(new StringWriter(), new StringWriter(), verbose: false));
}
