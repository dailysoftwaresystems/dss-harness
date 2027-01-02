using DssHarness.Core.Sync;
using DssHarness.Core.Configuration;
using System.Globalization;
using DssHarness.Core.Output;
using DssHarness.Core.Execution;
using System.Text.Json;
using DssHarness.Core.Waiting;
using NSubstitute;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Mutations;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Runs;
using DssHarness.Core.Tools;

namespace DssHarness.Tests;

/// <summary>What the DssHarness on a host answers, what it agrees to run, and how it says a run ended.</summary>
public sealed class HostAgentServiceTests
{
    private const string Nonce = "0123456789abcdef0123456789abcdef";

    private static readonly Func<string, string[], Dispatch, CancellationToken, Task<int>> NothingRuns
        = (_, _, _, _) => throw new InvalidOperationException("Nothing should have run.");

    [Fact]
    public async Task Info_AnswersWithThisBuild_AndThisMachine()
    {
        using var output = new StringWriter();

        var exitCode = await Service().ServeAsync(
            new StringReader("""{"kind":"info"}"""),
            output,
            new StringWriter(),
            NothingRuns,
            TestContext.Current.CancellationToken);

        Assert.Equal(HarnessExit.Success, exitCode);

        var info = JsonSerializer.Deserialize<HostAgentInfo>(output.ToString(), HostAgentProtocol.JsonOptions);
        Assert.NotNull(info);
        Assert.Equal("1.2.3", info.Version);
        Assert.Equal("abc123", info.AssemblySha256);
        Assert.Equal("linux", info.Os);
        Assert.Equal("arm64", info.Processor);
    }

    /// <summary>
    /// Asked about the room, the host answers the room where its copies are kept, and for each build directory
    /// whether it is there, what the build that last finished there recorded it came to, and the room where it
    /// is - or would be. A path from the home directory is read from this user's; one no build recorded says
    /// nothing about what it holds. Nothing is walked.
    /// </summary>
    [Fact]
    public async Task Info_AnswersTheRoom_AndWhatEachBuildDirectoryRecorded()
    {
        using var home = new TempDirectory();
        var built = home.Combine(Path.Combine("repo", "build", "arm64-gcc-debug"));
        home.WriteFile(Path.Combine("repo", "build", "arm64-gcc-debug", ".harness-build"), "clean\narm64-gcc-debug\nsize 4096\n");
        home.WriteFile(Path.Combine("repo", "build", "arm64-gcc-release", "unrecorded.o"), "x");
        using var output = new StringWriter();

        var request = JsonSerializer.Serialize(
            new HostAgentRequest
            {
                Kind = HostAgentRequestKind.Info,
                SpaceAt = "~/repo",
                Builds = ["~/repo/build/arm64-gcc-debug", built, "~/repo/build/arm64-gcc-release", "~/repo.worktree-x/build/arm64-gcc-debug"],
            },
            HostAgentProtocol.JsonOptions);

        await Service(home.Path).ServeAsync(new StringReader(request), output, new StringWriter(), NothingRuns, TestContext.Current.CancellationToken);

        var info = JsonSerializer.Deserialize<HostAgentInfo>(output.ToString(), HostAgentProtocol.JsonOptions)!;

        var space = Assert.IsType<RoomReading.Measured>(info.Space).Disk;
        Assert.True(space.TotalBytes > 0);

        Assert.Equal(
            [
                ("~/repo/build/arm64-gcc-debug", true, (long?)4096),
                (built, true, 4096),
                ("~/repo/build/arm64-gcc-release", true, null),
                ("~/repo.worktree-x/build/arm64-gcc-debug", false, null),
            ],
            info.Builds.Select(room => (room.Path, room.Exists, room.RecordedBytes)));
        Assert.All(info.Builds, room => Assert.Equal(space.Filesystem, Assert.IsType<RoomReading.Measured>(room.Room).Disk.Filesystem));
    }

    [Fact]
    public async Task Run_RunsTheCommand_InTheHostsCopy_WithItsArgumentsUnchanged_AndSaysHowItFinished()
    {
        using var copy = new TempDirectory();
        using var error = new StringWriter();
        string? ranIn = null;
        string[]? ranWith = null;

        var exitCode = await Service().ServeAsync(
            new StringReader(RunRequest(copy.Path, "read-anchor", "D-A B", "--json")),
            new StringWriter(),
            error,
            (directory, arguments, _, _) =>
            {
                ranIn = directory;
                ranWith = arguments;
                return Task.FromResult(4);
            },
            TestContext.Current.CancellationToken);

        // The command's own exit code is what the host reports, unchanged.
        Assert.Equal(4, exitCode);
        Assert.Equal(copy.Path, ranIn);
        Assert.NotNull(ranWith);
        Assert.Equal(["read-anchor", "D-A B", "--json"], ranWith);

        // The first line marks where this request's own output begins, so that whatever the host's login
        // shell wrote to the same stream before the agent ran is not taken for it; the last says how the
        // command finished, where the machine that asked reads it instead of from ssh's exit code.
        Assert.Equal(
            [HostAgentProtocol.StartedLine(Nonce), HostAgentProtocol.CompletionLine(Nonce, 4)],
            error.ToString().TrimEnd().Split('\n').Select(line => line.TrimEnd('\r')));
    }

    /// <summary>
    /// What a request says of the command it asks for beside its line - the run it is a leg of, that run's priority, how
    /// many of its shards run at once, the drive its WSL disk grows on - is handed to the command, never added to its
    /// arguments; a run that is not a run id, a priority below the least a run has, no shard at once, a rest of its memory below no
    /// seconds, and a blank drive, are refused, and nothing runs.
    /// </summary>
    [Theory]
    [InlineData("20261008-120000-0a1b2c3d", 8, 3, "C:\\", null)]
    [InlineData("../../somewhere", 8, 3, "C:\\", "the request names its run as '../../somewhere', which is not a run id")]
    [InlineData("20261008-120000-0a1b2c3d", 0, 3, "C:\\", "the request names its run's priority as 0, below the least a run has, 1")]
    [InlineData("20261008-120000-0a1b2c3d", 8, 0, "C:\\", "the request names its leg's shards at once as 0, and at least one always may run")]
    [InlineData("20261008-120000-0a1b2c3d", 8, 3, " ", "the request names a blank drive as where WSL keeps the distribution's disk")]
    [InlineData("20261008-120000-0a1b2c3d", 8, 3, "C:\\", "the request names the seconds its leg's memory rests after as -1, and they are 0 or more", -1)]
    public async Task Run_HandsTheCommandWhatTheRequestSaysOfIt_AndRefusesARunThatIsNotARunId(string run, int priority, int shards, string drive, string? refusal, int rests = 15)
    {
        using var copy = new TempDirectory();
        using var error = new StringWriter();
        Dispatch? ranFor = null;
        string[]? ranWith = null;
        var request = JsonSerializer.Serialize(
            new HostAgentRequest
            {
                Kind = HostAgentRequestKind.Run,
                Directory = copy.Path,
                Arguments = ["build", "--json"],
                Nonce = Nonce,
                RunId = run,
                Priority = priority,
                ShardsAtOnce = shards,
                AsksForShards = true,
                MemoryRestSeconds = rests,
                DiskImageDrive = drive,
            },
            HostAgentProtocol.JsonOptions);

        var exitCode = await Service().ServeAsync(
            new StringReader(request),
            new StringWriter(),
            error,
            (_, arguments, dispatched, _) =>
            {
                (ranWith, ranFor) = (arguments, dispatched);
                return Task.FromResult(0);
            },
            TestContext.Current.CancellationToken);

        if (refusal is null)
        {
            Assert.Equal(HarnessExit.Success, exitCode);
            Assert.NotNull(ranFor);
            Assert.Equal((run, (int?)priority, (int?)shards, drive, Nonce), (ranFor.RunId?.ToString(), ranFor.Priority, ranFor.ShardsAtOnce, ranFor.DiskImageDrive, ranFor.Nonce));
            Assert.True(ranFor.AsksForShards);
            Assert.Equal(TimeSpan.FromSeconds(rests), ranFor.MemoryRests);
            Assert.Equal(["build", "--json"], ranWith!);
        }
        else
        {
            Assert.Equal(HarnessExit.UsageError, exitCode);
            Assert.Null(ranWith);
            Assert.Contains(refusal, error.ToString(), StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// An answer written on the input held open reaches the command that asked, however the line comes: behind beats, in
    /// pieces, longer than one read, and with the next thing written after it. One of another request, one cut short or
    /// damaged, one to what was never asked, and any after the first is passed over, and the command runs on.
    /// </summary>
    [Fact]
    public async Task AnAnswerOnTheInputHeldOpen_ReachesTheCommandThatAsked()
    {
        using var copy = new TempDirectory();
        var token = TestContext.Current.CancellationToken;
        var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var answered = new string('a', 1000);
        using var input = new BeatingReader(JsonSerializer.Serialize(
            new HostAgentRequest { Kind = HostAgentRequestKind.Run, Directory = copy.Path, Arguments = ["test"], Nonce = Nonce },
            HostAgentProtocol.JsonOptions));
        string[]? read = null;

        var serving = Service().ServeAsync(
            input,
            new StringWriter(),
            new StringWriter(),
            async (_, _, dispatched, stopped) =>
            {
                var (first, second) = (dispatched.Answers.To("first"), dispatched.Answers.To("second"));

                asked.SetResult();
                read = [await first.WaitAsync(stopped), await second.WaitAsync(stopped)];
                return 0;
            },
            token);

        await asked.Task.WaitAsync(token);

        var line = HostAgentProtocol.AnswerLine(Nonce, "first", answered);

        // One whose write the system cut right after its question, ended as the machine that asked ends what its input took.
        var cut = HostAgentProtocol.AnswerLine(Nonce, "second", "lost")[..^(Convert.ToBase64String("lost"u8).Length + 1)];

        input.Beat();
        input.Write(HostAgentProtocol.AnswerLine("another", "first", "another request's") + "\n");
        input.Write(HostAgentProtocol.AnswerLine(Nonce, "first", "cut short")[..^3] + "\n");
        input.Write(HostAgentProtocol.AnswerLine(Nonce, "never", "asked by nobody") + "\n" + line[..20]);
        input.Write(line[20..] + "\r\n" + HostAgentProtocol.AnswerLine(Nonce, "first", "too late") + "\n" + HostAgentProtocol.BeatLine);
        input.Write("\n" + cut + " \n" + HostAgentProtocol.AnswerLine(Nonce, "second", "told again") + "\n");

        // Its answers are all it waits for, so one that never reached it fails here rather than hang the suite.
        Assert.Equal(HarnessExit.Success, await serving.WaitAsync(TestBound.Hang, token));
        Assert.Equal([answered, "told again"], read!);
    }

    /// <summary>An answer's line reads back as it was written, whatever the answer holds, and no other line reads as one.</summary>
    [Theory]
    [InlineData("host-agent: answer nonce ask dHdvCmxpbmVz", true, "ask", "two\nlines")]
    [InlineData("host-agent: answer nonce ask dHdvCmxpbmVz\r", true, "ask", "two\nlines")]
    [InlineData("host-agent: answer nonce ask ", false, "", "")]
    [InlineData("host-agent: answer other ask dHdvCmxpbmVz", false, "", "")]
    [InlineData("host-agent: answer nonce ask dHdvCmxpbmV", false, "", "")]
    [InlineData("host-agent: answer nonce ask", false, "", "")]
    [InlineData("host-agent: note nonce ask dHdvCmxpbmVz", false, "", "")]
    [InlineData("beathost-agent: answer nonce ask dHdvCmxpbmVz", false, "", "")]
    [InlineData("host-agent: beat", false, "", "")]
    public void AnAnswersLine_IsReadAsItWasWritten_AndNoOtherIs(string line, bool reads, string question, string text)
    {
        Assert.Equal((reads, question, text), (HostAgentProtocol.TryReadAnswerLine(line, "nonce", out var asked, out var answer), asked, answer));

        if (reads)
        {
            Assert.Equal(line.TrimEnd('\r'), HostAgentProtocol.AnswerLine("nonce", question, text));
        }
    }

    /// <summary>
    /// A command a host serves for another machine tells it something while it runs by notes on its own standard error:
    /// each whole note cut into pieces of at most <see cref="HostAgentProtocol.NotePiece"/> bytes, each piece one line
    /// carrying the request's nonce, its kind and whether it is the last, so the machine that asked reads it whole and
    /// relays none of it. A note of nothing is one line, so no reader is left waiting for a last piece that says nothing;
    /// and nothing is written where no machine asked, which is a command typed on the host by hand.
    /// </summary>
    [Fact]
    public void ACommandServedForAnotherMachine_WritesItsNotesInPiecesOfOneLineEach_AndNothingWhereNoMachineAsked()
    {
        var lines = new StringWriter();
        var notes = new HostNotes(
            CommandOrigin.Served(Dispatch.Of(new HostAgentRequest { Kind = HostAgentRequestKind.Run, Arguments = ["check-mutations"], Nonce = Nonce })),
            new ConsoleHarnessOutput(new StringWriter(), lines, verbose: false));

        notes.Write(NoteSink.ArmKind, new string('t', HostAgentProtocol.NotePiece(NoteSink.ArmKind) * 2 + 3));
        notes.Write(NoteSink.VerifiedKind, string.Empty);
        new HostNotes(CommandOrigin.Typed, new ConsoleHarnessOutput(new StringWriter(), lines, verbose: false)).Write(NoteSink.ArmKind, "typed by hand");

        var written = lines.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => line.TrimEnd('\r')).ToList();

        Assert.Equal(4, written.Count);

        var gathered = new List<byte>();

        foreach (var (line, last) in written.Take(3).Select((line, at) => (line, at == 2)))
        {
            Assert.True(HostAgentProtocol.TryReadNoteLine(line, out var nonce, out var kind, out var readLast, out var base64));
            Assert.Equal((Nonce, NoteSink.ArmKind, last), (nonce, kind, readLast));
            gathered.AddRange(Convert.FromBase64String(base64));
        }

        Assert.Equal(new string('t', HostAgentProtocol.NotePiece(NoteSink.ArmKind) * 2 + 3), System.Text.Encoding.UTF8.GetString([.. gathered]));

        Assert.True(HostAgentProtocol.TryReadNoteLine(written[3], out var nonceOfNone, out var kindOfNone, out var lastOfNone, out var base64OfNone));
        Assert.Equal((Nonce, NoteSink.VerifiedKind, true, ""), (nonceOfNone, kindOfNone, lastOfNone, base64OfNone));
    }

    /// <summary>
    /// A leg an ssh host admits tells the machine that dispatched it each stage of its admission there - and, where the
    /// stage is the machine's queue, who stands ahead in it - by a note of one line of JSON its watch is told, while
    /// every other note reaches the command's own reader, and one that does not read as this build writes is dropped. A
    /// run nobody dispatched, with no watch, tells nobody.
    /// </summary>
    [Fact]
    public void AHostsAdmissionStages_ReachTheDispatchersWatch_AsNotes()
    {
        var lines = new StringWriter();
        var origin = CommandOrigin.Served(Dispatch.Of(new HostAgentRequest { Kind = HostAgentRequestKind.Run, Arguments = ["check-mutations"], Nonce = Nonce }));
        var notes = new HostNotes(origin, new ConsoleHarnessOutput(new StringWriter(), lines, verbose: false));
        var told = LegRunService.Told("linux", "linux/arm-1", watch: null, notes, origin)!;

        told(new AdmissionTold(AdmissionStage.Queue, new QueueAhead(DispatchClassName.Heavy, ["local/src/them"])));
        notes.Write(NoteSink.ArmKind, "an arm's verdict");
        notes.Write(LegRunService.AdmissionNote, "linux\nlinux/arm-1\nQueue");
        told(new AdmissionTold(AdmissionStage.Taken));

        var watch = new StagesWatch();
        var command = new List<(string Kind, string Text)>();
        var agent = new HostAgentLines(Nonce, LegRunService.NotesOf((kind, text) => command.Add((kind, text)), watch));

        foreach (var line in lines.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            Assert.False(agent.Error(line.TrimEnd('\r')), "no piece of a note is relayed");
        }

        Assert.Equal(
            [
                ("linux", "linux/arm-1", new AdmissionTold(AdmissionStage.Queue, new QueueAhead(DispatchClassName.Heavy, ["local/src/them"]))),
                ("linux", "linux/arm-1", new AdmissionTold(AdmissionStage.Taken)),
            ],
            watch.Told);
        Assert.Equal([(NoteSink.ArmKind, "an arm's verdict")], command);
        Assert.Null(LegRunService.Told("linux", "linux", watch: null, notes, CommandOrigin.Typed));
    }

    /// <summary>A watch that keeps each stage of its legs' admission it is told, in order.</summary>
    private sealed class StagesWatch : ILegRunWatch
    {
        /// <summary>Each stage told, with the leg and what asked.</summary>
        public List<(string Leg, string Asking, AdmissionTold Told)> Told { get; } = [];

        public void Began(RunId run, string runDirectory)
        {
        }

        public void Placed(IReadOnlyList<LegPlace> legs)
        {
        }

        public void CopyMade(string leg)
        {
        }

        public void Ended(LegEntry line)
        {
        }

        public void OutagesKept(string leg, string record)
        {
        }

        public void Admitting(string leg, string asking, AdmissionTold told) => Told.Add((leg, asking, told));
    }

    /// <summary>
    /// Every line a note is cut into fits whole what a stream kept as a tail is handed on in - the longest line the
    /// process reader hands on, which cuts a longer one in two and would land the note's base64 damaged: fed through that
    /// very cut, each piece arrives whole and the note reads back as it was written, however many pieces it took.
    /// </summary>
    [Fact]
    public void EachLineOfANote_FitsWhatAReaderHandsOnInPieces()
    {
        var lines = new StringWriter();
        var notes = new HostNotes(
            CommandOrigin.Served(Dispatch.Of(new HostAgentRequest { Kind = HostAgentRequestKind.Run, Arguments = ["check-mutations"], Nonce = Nonce })),
            new ConsoleHarnessOutput(new StringWriter(), lines, verbose: false));
        var text = new string('t', HostAgentProtocol.NotePiece(NoteSink.VerifiedKind) * 2 + 3);

        notes.Write(NoteSink.VerifiedKind, text);

        var written = lines.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => line.TrimEnd('\r')).ToList();

        // The real cut the dispatcher's tail-kept standard error is read through.
        var read = new List<string>();
        var splitter = new LineSplitter(read.Add, ProcessRunner.LongestLine);

        foreach (var line in written)
        {
            splitter.Add(line + "\n");
        }

        splitter.End();

        Assert.Equal(written, read);

        var noted = new List<(string Kind, string Text)>();
        var agent = new HostAgentLines(Nonce, (kind, body) => noted.Add((kind, body)));

        foreach (var line in read)
        {
            Assert.False(agent.Error(line), "no piece of a note is relayed");
        }

        Assert.Equal([(NoteSink.VerifiedKind, text)], noted);
    }

    /// <summary>
    /// A note of the request is never relayed, whether or not the machine that asked reads notes: where it reads none - a
    /// sweep typed by hand in a synced copy, which records nothing - each line of it is dropped, before the agent serves
    /// and after, while a line of the command's own and a note of another request are relayed as ever.
    /// </summary>
    [Fact]
    public void ANoteOfTheRequest_IsDroppedNeverRelayed_WhereTheMachineThatAskedReadsNone()
    {
        var lines = new StringWriter();
        var notes = new HostNotes(
            CommandOrigin.Served(Dispatch.Of(new HostAgentRequest { Kind = HostAgentRequestKind.Run, Arguments = ["check-mutations"], Nonce = Nonce })),
            new ConsoleHarnessOutput(new StringWriter(), lines, verbose: false));

        notes.Write(NoteSink.ArmKind, new string('t', HostAgentProtocol.NotePiece(NoteSink.ArmKind) * 2 + 3));
        notes.Write(NoteSink.VerifiedKind, string.Empty);

        var written = lines.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => line.TrimEnd('\r')).ToList();
        var agent = new HostAgentLines(Nonce);

        Assert.Equal(4, written.Count);
        Assert.False(agent.Error(written[0]), "a note's line is relayed before the agent serves");
        Assert.False(agent.Error(HostAgentProtocol.StartedLine(Nonce)));

        foreach (var line in written.Skip(1))
        {
            Assert.False(agent.Error(line), "a note's line is relayed");
        }

        Assert.True(agent.Error("check-mutations: arm charge, on worker 1: passed"));
        Assert.True(agent.Error(HostAgentProtocol.NoteLine("fedcba9876543210fedcba9876543210", NoteSink.ArmKind, last: true, "e30=")));
    }

    /// <summary>
    /// The architecture names the cut a note crosses by - pieces of at most <see cref="HostAgentProtocol.NotePiece"/>
    /// bytes, each small enough that its whole line fits the protocol's own longest note line
    /// (<see cref="HostAgentProtocol.NoteLineLength"/>), which every build hands on whole - in the words the protocol owns,
    /// and names no other cut.
    /// </summary>
    [Fact]
    public void TheArchitecture_SaysTheCutANoteCrossesBy_InTheProtocolsOwnWords()
    {
        var architecture = Prose.Document("docs", "architecture.md");

        Assert.Contains(
            "carrying the text as base64 pieces sized by `HostAgentProtocol.NoteLineLength` "
                + "(32 KiB), the protocol's own longest line, so no piece is cut in two on the way",
            architecture,
            StringComparison.Ordinal);

        Assert.DoesNotContain("`CarriedPiece`", architecture, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Run_FindsACopyNamedFromTheHomeDirectory()
    {
        using var home = new TempDirectory();
        Directory.CreateDirectory(home.Combine("src", "repo"));
        string? ranIn = null;

        var exitCode = await Service(home.Path).ServeAsync(
            new StringReader(RunRequest("~/src/repo", "verify-git")),
            new StringWriter(),
            new StringWriter(),
            (directory, _, _, _) =>
            {
                ranIn = directory;
                return Task.FromResult(0);
            },
            TestContext.Current.CancellationToken);

        Assert.Equal(HarnessExit.Success, exitCode);
        Assert.Equal(Path.GetFullPath(home.Combine("src", "repo")), ranIn);
    }

    [Fact]
    public async Task Run_ReportsAHostWithNoCopyOfTheRepository_AsUnavailable_InItsCompletionLineToo()
    {
        using var temp = new TempDirectory();
        using var error = new StringWriter();

        var exitCode = await Service().ServeAsync(
            new StringReader(RunRequest(temp.Combine("absent"), "verify-git")),
            new StringWriter(),
            error,
            NothingRuns,
            TestContext.Current.CancellationToken);

        Assert.Equal(HarnessExit.HostUnavailable, exitCode);
        Assert.Contains("no copy of the repository", error.ToString(), StringComparison.Ordinal);
        Assert.EndsWith(
            HostAgentProtocol.CompletionLine(Nonce, HarnessExit.HostUnavailable),
            error.ToString().TrimEnd(),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The copy a host has not got is named from its home, as <c>~</c>, as it is in every line the host writes
    /// for another machine: the machine that asked quotes the refusal into every leg it reports.
    /// </summary>
    [Fact]
    public async Task Run_NamesACopyItHasNot_FromItsHome()
    {
        using var home = new TempDirectory();
        using var error = new StringWriter();

        var exitCode = await Service(home.Path, current: ThisPlatform).ServeAsync(
            new StringReader(RunRequest("~/src/absent", "verify-git")),
            new StringWriter(),
            error,
            NothingRuns,
            TestContext.Current.CancellationToken);

        Assert.Equal(HarnessExit.HostUnavailable, exitCode);
        Assert.Contains($"this host has no copy of the repository at '{Path.Combine("~", "src", "absent")}'", error.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain(home.Path, error.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// A host that cannot tell whether it has the copy a request names never says it has none, nor ends the request unsaid: a
    /// link past a directory it may not look in is refused naming the place (13), and a look that failed ends in the code of
    /// a file failure (16) with why - each said from the host's home and carried by the completion line. Red where the place
    /// is raised out of the request, and where the failed look is answered as no copy.
    /// </summary>
    /// <param name="untold">Whether the copy leads past a place; else the look at it fails.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Run_OfACopyThatCannotBeLookedAt_SaysWhy_InItsCompletionLineToo(bool untold)
    {
        using var home = new TempDirectory();
        using var error = new StringWriter();
        var copy = Directory.CreateDirectory(home.Combine("repo")).FullName;
        var files = new PhysicalFileSystem(FilePermissionsFactory.Create());

        var exitCode = await Service(home.Path, current: ThisPlatform, files: untold ? new LinkToUntold(files, copy, home.Combine("locked")) : new UnlookedAt(files, copy)).ServeAsync(
            new StringReader(RunRequest(copy, "verify-git")),
            new StringWriter(),
            error,
            NothingRuns,
            TestContext.Current.CancellationToken);

        var shown = Path.Combine("~", "repo");
        var expected = untold ? HarnessExit.Refused : HarnessExit.FileFailed;

        Assert.Equal(expected, exitCode);
        Assert.Equal(
            [
                HostAgentProtocol.StartedLine(Nonce),
                FailureLine.For(
                    HostAgentProtocol.CommandName,
                    untold
                        ? KnownCauses.Refusal(new UntoldPathException(shown, Path.Combine("~", "locked"), UntoldPast.Why)).Message
                        : $"this host's copy of the repository at '{shown}' could not be looked at: {UnlookedAt.Why}"),
                HostAgentProtocol.CompletionLine(Nonce, expected),
            ],
            LineSplitter.LinesOf(error.ToString()).Where(line => line.Length > 0));
    }

    /// <summary>
    /// A copy asked for by a name this host's system takes nothing by is none it has, as at a name nothing stands at: no
    /// directory is there for any process, so the request ends with the host unavailable (15), never in a file failure's
    /// code. Red where every look that failed is said as a copy that could not be looked at.
    /// </summary>
    [Fact]
    public async Task Run_OfACopyWhoseNameTheSystemRefuses_SaysTheHostHasNone()
    {
        using var home = new TempDirectory();
        using var error = new StringWriter();
        var copy = home.Combine("repo");
        var files = new LookRaising(new PhysicalFileSystem(FilePermissionsFactory.Create()), copy, new PathTooLongException("the name is longer than this system holds."));

        var exitCode = await Service(home.Path, current: ThisPlatform, files: files).ServeAsync(
            new StringReader(RunRequest(copy, "verify-git")),
            new StringWriter(),
            error,
            NothingRuns,
            TestContext.Current.CancellationToken);

        Assert.Equal(HarnessExit.HostUnavailable, exitCode);
        Assert.Contains(
            FailureLine.For(HostAgentProtocol.CommandName, $"this host has no copy of the repository at '{Path.Combine("~", "repo")}'"),
            LineSplitter.LinesOf(error.ToString()));
    }

    /// <summary>
    /// An answer about the host names from its home every place it only describes - where each program is, and
    /// where the filesystem its copies are on is mounted - and names in full the directories the programs were
    /// found in, which the machine that asked hands back for a hold here to look for its command in.
    /// </summary>
    [Fact]
    public async Task Info_NamesWhatItDescribesFromItsHome_AndTheDirectoriesItFoundProgramsInInFull()
    {
        using var home = new TempDirectory();
        var tool = home.WriteProgram("bin", "harness-home-tool");
        using var output = new StringWriter();

        var request = JsonSerializer.Serialize(
            new HostAgentRequest
            {
                Kind = HostAgentRequestKind.Info,
                Programs = ["harness-home-tool"],
                ToolSearchDirectories = new(StringComparer.OrdinalIgnoreCase) { [HostDoubles.Platform(ThisPlatform).PlatformKey] = ["~/bin"] },
                SpaceAt = "~/repo",
            },
            HostAgentProtocol.JsonOptions);

        await Service(home.Path, current: ThisPlatform, files: new MountedAt(home.Path)).ServeAsync(
            new StringReader(request),
            output,
            new StringWriter(),
            NothingRuns,
            TestContext.Current.CancellationToken);

        var info = JsonSerializer.Deserialize<HostAgentInfo>(output.ToString(), HostAgentProtocol.JsonOptions)!;

        Assert.Equal("~", Assert.IsType<RoomReading.Measured>(info.Space).Disk.Filesystem);
        Assert.Equal("~" + tool[home.Path.Length..], Assert.Single(info.Programs).Path);
        Assert.Equal([Path.GetDirectoryName(tool)!], info.AppendedDirectories);
    }

    /// <summary>
    /// An answer looks in each developer environment it was asked about - one with no instance here leaving the host's
    /// own PATH all there is - and names from its home every copy it held to a minimum, there and on that PATH: the copy
    /// it judged, and what that copy said.
    /// </summary>
    [Fact]
    public async Task Info_LooksInEachDeveloperEnvironmentAsked_AndNamesEveryCopyItJudgedFromItsHome()
    {
        using var home = new TempDirectory();
        var tool = home.WriteProgram("bin", "harness-home-tool");
        var told = "~" + tool[home.Path.Length..];
        using var output = new StringWriter();

        var request = JsonSerializer.Serialize(
            new HostAgentRequest
            {
                Kind = HostAgentRequestKind.Info,
                Programs = ["harness-home-tool"],
                ToolSearchDirectories = new(StringComparer.OrdinalIgnoreCase) { [HostDoubles.Platform(ThisPlatform).PlatformKey] = ["~/bin"] },
                Floors = [new ToolFloor { Name = "harness-home-tool", MinVersion = "1.0.0", Args = ["--version"], Regex = @"(\d+\.\d+\.\d+)" }],
                DeveloperEnvironments = new(StringComparer.OrdinalIgnoreCase) { ["elsewhere"] = new DeveloperEnvironmentConfig { Kind = "elsewhere" } },
                InDeveloperEnvironments = [new DeveloperEnvironmentLook { Name = "elsewhere", Processor = "arm64", Programs = ["harness-home-tool"] }],
            },
            HostAgentProtocol.JsonOptions);

        // Held open while it is answered, as the asker holds it: the copy is started to ask its version, and an input
        // that ended would say the asker had gone.
        using var input = new HeldOpenReader(request);

        await Service(home.Path, current: ThisPlatform).ServeAsync(
            input,
            output,
            new StringWriter(),
            NothingRuns,
            TestContext.Current.CancellationToken);

        var info = JsonSerializer.Deserialize<HostAgentInfo>(output.ToString(), HostAgentProtocol.JsonOptions)!;
        var program = Assert.Single(info.Programs);
        var look = Assert.Single(info.InDeveloperEnvironments);
        var there = Assert.Single(look.Programs);

        // The copy cannot say a version - it is no program here, or prints none - so it is judged and not known to meet it.
        Assert.Equal((ProgramFound.FloorUnknown, told, told), (program.Found, program.Path, program.Judged?.Copy));
        Assert.DoesNotContain(home.Path, program.Reason, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(home.Path, program.Judged?.Problem ?? string.Empty, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(("elsewhere", "arm64", (string?)null), (look.Name, look.Processor, look.Unestablished));
        Assert.Equal((ProgramFound.FloorUnknown, told), (there.Found, there.Judged?.Copy));
        Assert.DoesNotContain(home.Path, there.Reason, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// A reading that tells the room answers for both its cases, each its own (<see cref="RoomReading.Told.IsMeasured"/>):
    /// the room where it was measured, why not where it was not - one of the two, never both, never neither - and so do the
    /// room alone (<see cref="RoomReading.Told.Space"/>) and why it was not measured alone
    /// (<see cref="RoomReading.Told.Unread"/>), which every reader reads in place of a cast to a case.
    /// </summary>
    [Fact]
    public void ARoomReadingThatTellsTheRoom_AnswersForBothItsCases_EachItsOwn()
    {
        var disk = new DiskSpace(1, 2, "/srv");
        RoomReading.Told[] readings = [new RoomReading.Measured(disk), new RoomReading.Unmeasured("the volume is gone")];

        Assert.Equal(
            [(true, disk, (string?)null), (false, (DiskSpace?)null, "the volume is gone")],
            readings.Select(reading => (reading.IsMeasured(out var room, out var why), room, why)));
        Assert.Equal(
            [(disk, (string?)null), ((DiskSpace?)null, "the volume is gone")],
            readings.Select(reading => (reading.Space, reading.Unread)));
    }

    /// <summary>
    /// Every reason an answer gives names the host's home as <c>~</c> - why the room here, or a build
    /// directory's, could not be measured, and why an emulator cannot run - while each build directory is named
    /// as the machine that asked named it, which it matches the answer to its question by.
    /// </summary>
    [Fact]
    public async Task Info_TellsEveryReasonFromItsHome_AndNamesEachBuildDirectoryAsItWasAsked()
    {
        using var home = new TempDirectory();
        var build = home.Combine("repo", "build", "x");
        var absent = home.Combine("bin", "absent");
        var platform = HostDoubles.Platform(ThisPlatform, "arm64");
        using var output = new StringWriter();

        var request = JsonSerializer.Serialize(
            new HostAgentRequest
            {
                Kind = HostAgentRequestKind.Info,
                SpaceAt = "~/repo",
                Builds = [build],
                Emulators = new(StringComparer.OrdinalIgnoreCase)
                {
                    ["qemu"] = new EmulatorConfig
                    {
                        HostOs = platform.PlatformKey,
                        HostProcessor = "arm64",
                        Processor = "x86_64",
                        Requires = [absent],
                        Witness = new EmulatorWitness { Command = ["witness"], Pattern = "x" },
                    },
                },
            },
            HostAgentProtocol.JsonOptions);

        await Service(home.Path, current: ThisPlatform, files: new Unmeasurable()).ServeAsync(
            new StringReader(request),
            output,
            new StringWriter(),
            NothingRuns,
            TestContext.Current.CancellationToken);

        var info = JsonSerializer.Deserialize<HostAgentInfo>(output.ToString(), HostAgentProtocol.JsonOptions)!;
        var room = Assert.Single(info.Builds);

        Assert.Equal($"'{Path.Combine("~", "repo")}' cannot be measured", Assert.IsType<RoomReading.Unmeasured>(info.Space).Why);
        Assert.Equal(build, room.Path);
        Assert.Equal($"'{Path.Combine("~", "repo", "build", "x")}' cannot be measured", Assert.IsType<RoomReading.Unmeasured>(room.Room).Why);
        Assert.Equal($"{Path.Combine("~", "bin", "absent")} is missing", info.Emulators["qemu"].Reason);
    }

    /// <summary>
    /// A room here - where copies are kept, or where a build directory is - whose path leads past a place the walk could not
    /// see past is carried in the answer, path and place with the host's home written '~', for the machine that asked to
    /// raise: raised here, it would reach that machine as no answer at all, and it is no room that could not be measured.
    /// </summary>
    [Fact]
    public async Task Info_CarriesAPlaceItsRoomsWalkCouldNotSeePast_WithItsHomeWrittenAsTilde()
    {
        using var home = new TempDirectory();
        var build = home.Combine("repo", "build", "x");
        using var output = new StringWriter();

        var request = JsonSerializer.Serialize(
            new HostAgentRequest { Kind = HostAgentRequestKind.Info, SpaceAt = "~/repo", Builds = [build] },
            HostAgentProtocol.JsonOptions);

        await Service(home.Path, current: ThisPlatform, files: new UntoldRoom(home.Combine("locked"))).ServeAsync(
            new StringReader(request),
            output,
            new StringWriter(),
            NothingRuns,
            TestContext.Current.CancellationToken);

        var info = JsonSerializer.Deserialize<HostAgentInfo>(output.ToString(), HostAgentProtocol.JsonOptions)!;
        var room = Assert.Single(info.Builds);

        Assert.Equal(new UntoldPlace(Path.Combine("~", "repo"), Path.Combine("~", "locked"), UntoldPast.Why), Assert.IsType<RoomReading.Untold>(info.Space).Place);
        Assert.Equal(build, room.Path);
        Assert.Equal(new UntoldPlace(Path.Combine("~", "repo", "build", "x"), Path.Combine("~", "locked"), UntoldPast.Why), Assert.IsType<RoomReading.Untold>(room.Room).Place);
    }

    /// <summary>
    /// A build directory here that is a link, its way past a directory this user may not look in, is carried in the answer
    /// as that place, said neither there nor to hold anything - whichever look of it met the place - and the host still
    /// answers of every other directory it was asked about: raised here, the machine that asked would read a host that did
    /// not answer at all.
    /// </summary>
    [Fact]
    public async Task Info_CarriesABuildDirectoryWhoseLinkLeadsPastAPlace_AndAnswersOfEveryOther()
    {
        using var home = new TempDirectory();
        var linked = home.Combine("repo", "build", "x");
        var other = home.Combine("repo", "build", "y");
        Directory.CreateDirectory(other);
        using var output = new StringWriter();

        var exitCode = await Service(home.Path, current: ThisPlatform, files: new LinkToUntold(new PhysicalFileSystem(FilePermissionsFactory.Create()), linked, home.Combine("locked"))).ServeAsync(
            new StringReader(JsonSerializer.Serialize(
                new HostAgentRequest { Kind = HostAgentRequestKind.Info, SpaceAt = "~/repo", Builds = [linked, other] },
                HostAgentProtocol.JsonOptions)),
            output,
            new StringWriter(),
            NothingRuns,
            TestContext.Current.CancellationToken);

        Assert.Equal(HarnessExit.Success, exitCode);

        var info = JsonSerializer.Deserialize<HostAgentInfo>(output.ToString(), HostAgentProtocol.JsonOptions)!;

        Assert.IsType<RoomReading.Measured>(info.Space);
        Assert.Equal([(linked, false, null), (other, true, null)], info.Builds.Select(build => (build.Path, build.Exists, build.RecordedBytes)));
        Assert.Equal(new UntoldPlace(Path.Combine("~", "repo", "build", "x"), Path.Combine("~", "locked"), UntoldPast.Why), Assert.IsType<RoomReading.Untold>(info.Builds[0].Room).Place);
        Assert.IsType<RoomReading.Measured>(info.Builds[1].Room);
        Assert.Contains(
            "A build directory is read once for all its answer says - whether it is there, what it recorded, its room - so a place any of "
            + "those looks could not see past is carried as that third, and never keeps the host from answering of everything else it was "
            + "asked (`HostAgentService`).",
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A room reading on the wire says its case and what that case holds, and nothing a reader works out of it: a measured
    /// room its disk alone, an unmeasured one why alone - each read back as it was.
    /// </summary>
    [Fact]
    public void ARoomReading_IsWrittenAsItsCaseHoldsIt_AndNothingElse()
    {
        RoomReading measured = new RoomReading.Measured(new DiskSpace(1, 2, "/"));
        RoomReading unmeasured = new RoomReading.Unmeasured("the disk would not say");

        Assert.Equal(
            ("""{"kind":"measured","disk":{"freeBytes":1,"totalBytes":2,"filesystem":"/"}}""", """{"kind":"unmeasured","why":"the disk would not say"}"""),
            (JsonSerializer.Serialize(measured, HostAgentProtocol.JsonOptions), JsonSerializer.Serialize(unmeasured, HostAgentProtocol.JsonOptions)));
        Assert.Equal(measured, JsonSerializer.Deserialize<RoomReading>(JsonSerializer.Serialize(measured, HostAgentProtocol.JsonOptions), HostAgentProtocol.JsonOptions));
        Assert.Equal(unmeasured, JsonSerializer.Deserialize<RoomReading>(JsonSerializer.Serialize(unmeasured, HostAgentProtocol.JsonOptions), HostAgentProtocol.JsonOptions));
    }

    /// <summary>
    /// A host answers its own settings file as it reads it to admit the legs sent to it - its admission, or why it could not
    /// be read - with its home written '~', as every place in an answer is: the machine that asked shows it as the host's.
    /// </summary>
    [Theory]
    [InlineData("""{ "admission": { "heavyLegs": 3 } }""", 3, false)]
    [InlineData("""{ "admission": { "heavyLeg": 3 } }""", null, true)]
    public async Task Info_AnswersTheHostsOwnSettingsFile_WithItsHomeWrittenAsTilde(string json, int? heavyLegs, bool refused)
    {
        using var home = new TempDirectory();
        var path = home.WriteFile(Path.Combine(".local", "share", "dssharness", MachineSettingsFile.FileNameFor("tests")), json);
        var shown = Path.Combine("~", ".local", "share", "dssharness", MachineSettingsFile.FileNameFor("tests"));
        using var output = new StringWriter();

        await Service(home.Path, current: ThisPlatform, machineSettings: new MachineSettingsFile(new PhysicalFileSystem(FilePermissionsFactory.Create()), path)).ServeAsync(
            new StringReader(JsonSerializer.Serialize(new HostAgentRequest { Kind = HostAgentRequestKind.Info }, HostAgentProtocol.JsonOptions)),
            output,
            new StringWriter(),
            NothingRuns,
            TestContext.Current.CancellationToken);

        var answered = JsonSerializer.Deserialize<HostAgentInfo>(output.ToString(), HostAgentProtocol.JsonOptions)!.MachineSettings!;

        Assert.Equal(shown, answered.Path);
        Assert.Equal(heavyLegs, answered.Admission?.HeavyLegs);
        Assert.Equal(refused, answered.Problem?.StartsWith($"This machine's settings file '{shown}' could not be read: ", StringComparison.Ordinal) ?? false);
        Assert.DoesNotContain(home.Path, answered.Problem ?? string.Empty, StringComparison.Ordinal);
    }

    /// <summary>
    /// A copy the host cannot enter is reported as a host that is not there to run it, in one whole failure line among what
    /// it writes - read by the one owner of where a line ends - naming the copy and the system's words, without their stop.
    /// </summary>
    [Fact]
    public async Task Run_ReportsACopyThatCannotBeEntered_AsUnavailable()
    {
        using var copy = new TempDirectory();
        using var home = new TempDirectory();
        using var error = new StringWriter();

        var exitCode = await Service(home: home.Path).ServeAsync(
            new StringReader(RunRequest(copy.Path, "verify-git")),
            new StringWriter(),
            error,
            (_, _, _, _) => throw new UnauthorizedAccessException("Access to the path is denied."),
            TestContext.Current.CancellationToken);

        Assert.Equal(HarnessExit.HostUnavailable, exitCode);
        Assert.Contains(
            FailureLine.For(HostAgentProtocol.CommandName, $"this host's copy of the repository at '{copy.Path}' could not be entered: Access to the path is denied"),
            LineSplitter.LinesOf(error.ToString()));
    }

    [Fact]
    public async Task Run_CancelsTheCommand_WhenTheInputEnds_BecauseTheMachineThatAskedHasGone()
    {
        using var copy = new TempDirectory();
        using var input = new HeldOpenReader(RunRequest(copy.Path, "verify-git"));
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancellationToken = TestContext.Current.CancellationToken;

        var serving = Service().ServeAsync(
            input,
            new StringWriter(),
            new StringWriter(),
            async (_, _, _, token) =>
            {
                started.SetResult();

                try
                {
                    await Task.Delay(Timeout.InfiniteTimeSpan, token);
                    return HarnessExit.Success;
                }
                catch (OperationCanceledException)
                {
                    return HarnessExit.Cancelled;
                }
            },
            cancellationToken);

        await started.Task.WaitAsync(TestBound.Hang, cancellationToken);
        input.End();

        Assert.Equal(HarnessExit.Cancelled, await serving.WaitAsync(TestBound.Hang, cancellationToken));
    }

    [Fact]
    public async Task Run_LeavesTheCommandRunning_WhileTheInputStaysOpen()
    {
        using var copy = new TempDirectory();
        using var input = new HeldOpenReader(RunRequest(copy.Path, "verify-git"));
        var cancellationToken = TestContext.Current.CancellationToken;
        bool? cancelled = null;

        var exitCode = await Service().ServeAsync(
            input,
            new StringWriter(),
            new StringWriter(),
            async (_, _, _, token) =>
            {
                await Task.Delay(TimeSpan.FromMilliseconds(200), cancellationToken);
                cancelled = token.IsCancellationRequested;
                return HarnessExit.Success;
            },
            cancellationToken);

        Assert.Equal(HarnessExit.Success, exitCode);
        Assert.False(cancelled);
    }

    /// <summary>
    /// A run whose asker stops writing its beat is cancelled though the input stays open - the sign that needs nothing of
    /// whatever carries the input - once as many beats as a host lets pass have gone unheard, and says why where that
    /// machine would read it, were it still there. What the run started stopped in time, so nothing more is ended.
    /// </summary>
    [Fact]
    public async Task Run_CancelsTheCommand_WhenTheBeatFallsSilent_ThoughTheInputStaysOpen_AndSaysWhy()
    {
        using var copy = new TempDirectory();
        using var input = new BeatingReader(RunRequest(copy.Path, beatSeconds: 1, "verify-git"));
        using var error = new StringWriter();
        var lastResort = new RecordingLastResort();
        var stepped = new SteppedPatience();
        var cancellationToken = TestContext.Current.CancellationToken;
        var cancelledEarly = false;

        // A beat a second, so eight unheard are 8 s by the host's clock, which it looks at four times in that long.
        var exitCode = await Service(lastResort: lastResort, patience: stepped.Patience).ServeAsync(
            input,
            new StringWriter(),
            error,
            async (_, _, _, token) =>
            {
                for (var look = 0; look < 4; look++)
                {
                    // Not before the eighth: at 6 s, as at none, the run goes on.
                    cancelledEarly |= token.IsCancellationRequested;
                    await stepped.StepAsync(meanwhile: null, cancellationToken);
                }

                try
                {
                    await Task.Delay(Timeout.InfiniteTimeSpan, token);
                    return HarnessExit.Success;
                }
                catch (OperationCanceledException)
                {
                    return HarnessExit.Cancelled;
                }
            },
            cancellationToken).WaitAsync(TestBound.Hang, cancellationToken);

        Assert.Equal(HarnessExit.Cancelled, exitCode);
        Assert.False(cancelledEarly, "The run was cancelled before eight beats had gone unheard.");
        Assert.Equal(TimeSpan.FromSeconds(8), stepped.Clock.Moved);
        Assert.Contains(
            "host-agent: FAIL - the machine that asked has gone - it wrote nothing on the input it holds open here for 8 s, where it writes a beat "
            + "while it is there - so what it started here is stopped",
            error.ToString(),
            StringComparison.Ordinal);
        Assert.EndsWith(HostAgentProtocol.CompletionLine(Nonce, HarnessExit.Cancelled) + Environment.NewLine, error.ToString(), StringComparison.Ordinal);
        Assert.False(lastResort.Ended.IsCompleted);
    }

    /// <summary>
    /// A run whose asker goes on writing its beat is left running, however long it takes: eight times as long, by the
    /// host's clock, as the silence that would have cancelled it, a beat heard between every two looks at it.
    /// </summary>
    [Fact]
    public async Task Run_LeavesTheCommandRunning_WhileTheBeatGoesOn_HoweverLongItTakes()
    {
        using var copy = new TempDirectory();
        using var input = new BeatingReader(RunRequest(copy.Path, beatSeconds: 1, "verify-git"));
        using var error = new StringWriter();
        var stepped = new SteppedPatience();
        var cancellationToken = TestContext.Current.CancellationToken;
        bool? cancelled = null;

        var exitCode = await Service(patience: stepped.Patience).ServeAsync(
            input,
            new StringWriter(),
            error,
            async (_, _, _, token) =>
            {
                for (var look = 0; look < 32; look++)
                {
                    await stepped.StepAsync(() => input.BeatHeardAsync(cancellationToken), cancellationToken);
                }

                cancelled = token.IsCancellationRequested;
                return HarnessExit.Success;
            },
            cancellationToken).WaitAsync(TestBound.Hang, cancellationToken);

        Assert.Equal(HarnessExit.Success, exitCode);
        Assert.Equal(TimeSpan.FromSeconds(64), stepped.Clock.Moved);
        Assert.False(cancelled);
        Assert.DoesNotContain("has gone", error.ToString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// A run whose request says its asker writes no beat is never cancelled for its silence: the host does not watch for
    /// one, however long nothing is read on its input.
    /// </summary>
    [Fact]
    public async Task Run_IsNeverCancelledForItsSilence_WhereTheRequestSaysItsAskerWritesNoBeat()
    {
        using var copy = new TempDirectory();
        using var input = new BeatingReader(RunRequest(copy.Path, beatSeconds: 0, "verify-git"));
        using var error = new StringWriter();
        var stepped = new SteppedPatience();
        var cancellationToken = TestContext.Current.CancellationToken;
        (bool Watching, bool Cancelled)? found = null;

        var exitCode = await Service(patience: stepped.Patience).ServeAsync(
            input,
            new StringWriter(),
            error,
            (_, _, _, token) =>
            {
                stepped.Clock.Advance(TimeSpan.FromDays(1));
                found = (stepped.Watching, token.IsCancellationRequested);

                return Task.FromResult(HarnessExit.Success);
            },
            cancellationToken);

        Assert.Equal(HarnessExit.Success, exitCode);
        Assert.Equal((false, false), found);
        Assert.DoesNotContain("has gone", error.ToString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// An input that cannot be read has ended as surely as one that was closed, whatever the failure: the run is
    /// cancelled, where a failure nobody caught left it running with nothing left to end it.
    /// </summary>
    [Theory]
    [InlineData(typeof(IOException))]
    [InlineData(typeof(InvalidOperationException))]
    [InlineData(typeof(NotSupportedException))]
    public async Task Run_CancelsTheCommand_WhenTheInputCannotBeRead_WhateverTheFailure(Type failure)
    {
        using var copy = new TempDirectory();
        using var input = new BeatingReader(RunRequest(copy.Path, "verify-git"));
        using var error = new StringWriter();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancellationToken = TestContext.Current.CancellationToken;

        var serving = Service().ServeAsync(
            input,
            new StringWriter(),
            error,
            async (_, _, _, token) =>
            {
                started.SetResult();

                try
                {
                    await Task.Delay(Timeout.InfiniteTimeSpan, token);
                    return HarnessExit.Success;
                }
                catch (OperationCanceledException)
                {
                    return HarnessExit.Cancelled;
                }
            },
            cancellationToken);

        await started.Task.WaitAsync(TestBound.Hang, cancellationToken);
        input.Fail((Exception)Activator.CreateInstance(failure, "the input broke.")!);

        Assert.Equal(HarnessExit.Cancelled, await serving.WaitAsync(TestBound.Hang, cancellationToken));

        // Said, where an input that ended is not: this host's own fault as likely as the other machine's going, and a
        // machine still reading is owed why its run stopped.
        Assert.Contains(
            "host-agent: FAIL - the machine that asked has gone - the input it holds open here could not be read: the input broke - so what it "
            + "started here is stopped",
            error.ToString(),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The silence a host lets pass is counted in the beat its request says, eight of them: a request whose asker beats
    /// every five seconds is left running through thirty-nine seconds of silence, and cancelled at the fortieth.
    /// </summary>
    [Fact]
    public async Task Run_CountsTheSilenceItLetsPass_InTheBeatItsRequestSays()
    {
        using var copy = new TempDirectory();
        using var input = new BeatingReader(RunRequest(copy.Path, beatSeconds: 5, "verify-git"));
        using var error = new StringWriter();
        var stepped = new SteppedPatience();
        var cancellationToken = TestContext.Current.CancellationToken;
        var cancelledAt = new List<(TimeSpan Silent, bool Cancelled)>();

        var exitCode = await Service(patience: stepped.Patience).ServeAsync(
            input,
            new StringWriter(),
            error,
            async (_, _, _, token) =>
            {
                for (var look = 0; look < 4; look++)
                {
                    cancelledAt.Add((stepped.Clock.Moved, token.IsCancellationRequested));
                    await stepped.StepAsync(meanwhile: null, cancellationToken);
                }

                try
                {
                    await Task.Delay(Timeout.InfiniteTimeSpan, token);
                    return HarnessExit.Success;
                }
                catch (OperationCanceledException)
                {
                    return HarnessExit.Cancelled;
                }
            },
            cancellationToken).WaitAsync(TestBound.Hang, cancellationToken);

        Assert.Equal(HarnessExit.Cancelled, exitCode);
        Assert.Equal(
            [(TimeSpan.Zero, false), (TimeSpan.FromSeconds(10), false), (TimeSpan.FromSeconds(20), false), (TimeSpan.FromSeconds(30), false)],
            cancelledAt);
        Assert.Equal(TimeSpan.FromSeconds(40), stepped.Clock.Moved);
        Assert.Contains("it wrote nothing on the input it holds open here for 40 s", error.ToString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// A connection whose machine falls silent between two requests ends the agent once the silence it lets pass has passed: a
    /// machine that went to sleep there would leave it up for good otherwise. Red where silence ended only what was served.
    /// </summary>
    [Fact]
    public async Task AConnectionSilentBetweenTwoRequests_EndsTheAgent()
    {
        using var copy = new TempDirectory();
        using var input = new BeatingReader(Further("first", copy.Path));
        var stepped = new SteppedPatience();
        var cancellationToken = TestContext.Current.CancellationToken;
        var ran = 0;

        var serving = Service(patience: stepped.Patience).ServeAsync(
            input,
            new StringWriter(),
            new StringWriter(),
            (_, _, _, _) =>
            {
                ran++;
                return Task.FromResult(HarnessExit.Success);
            },
            cancellationToken);

        for (var look = 0; look < HostAgentProtocol.SilenceLooks; look++)
        {
            Assert.False(serving.IsCompleted, $"the agent ended at look {look}, before its silence had passed");
            await stepped.StepAsync(meanwhile: null, cancellationToken);
        }

        Assert.Equal(HarnessExit.Success, await serving.WaitAsync(TestBound.Hang, cancellationToken));
        Assert.Equal(1, ran);
    }

    /// <summary>
    /// Requests on one connection are served one after another, in order, each marked by its own nonce on both streams, however
    /// the lines are cut as they are read and with beats between; the end of the input ends the agent, as nothing is served.
    /// Red where the one after the first was read as a beat: nothing answered it.
    /// </summary>
    [Fact]
    public async Task FurtherRequests_AreServedInOrder_EachMarkedByItsOwnNonce_UntilTheInputEnds()
    {
        using var copy = new TempDirectory();
        using var input = new BeatingReader(Further("first", copy.Path, "a"));
        using var output = new StringWriter();
        using var error = new StringWriter();
        var ran = new List<string>();
        var second = Further("second", copy.Path, "b");

        input.Beat();
        input.Write(second[..10]);
        input.Write(second[10..] + "\n" + HostAgentProtocol.BeatLine + "\n");

        var serving = Service().ServeAsync(
            input,
            output,
            error,
            async (_, arguments, _, _) =>
            {
                ran.Add(arguments[1]);
                await output.WriteLineAsync($"answer {arguments[1]}");

                if (arguments[1] == "b")
                {
                    input.End();
                }

                return arguments[1] == "a" ? HarnessExit.Refused : HarnessExit.Success;
            },
            TestContext.Current.CancellationToken);

        await serving.WaitAsync(TestBound.Hang, TestContext.Current.CancellationToken);

        Assert.Equal(["a", "b"], ran);
        Assert.Equal(
            [
                HostAgentProtocol.StartedLine("first"), "answer a", HostAgentProtocol.CompletionLine("first", HarnessExit.Refused),
                HostAgentProtocol.StartedLine("second"), "answer b", HostAgentProtocol.CompletionLine("second", HarnessExit.Success),
            ],
            output.ToString().ReplaceLineEndings("\n").Split('\n', StringSplitOptions.RemoveEmptyEntries));
        Assert.Contains(HostAgentProtocol.CompletionLine("second", HarnessExit.Success), error.ToString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// A further request that is none of a sync's operations, or that cannot be read, is refused and ends the connection, nothing
    /// of it run: its machine hears that end, where one that went on would leave it waiting. Red where any command was served.
    /// </summary>
    [Theory]
    [InlineData("verify-git", "a further request on a connection is one of a sync's operations ('sync-serve'), which this is not")]
    [InlineData(null, "the request is not valid: ")]
    public async Task AFurtherRequestThatIsNoneOfASyncs_IsRefused_AndEndsTheConnection(string? command, string why)
    {
        using var copy = new TempDirectory();
        using var input = new BeatingReader(Further("first", copy.Path));
        using var error = new StringWriter();
        var ran = 0;

        input.Write((command is null ? "{ cut" : Further("second", copy.Path).Replace("sync-serve", command, StringComparison.Ordinal)) + "\n");

        var exitCode = await Service().ServeAsync(
            input,
            new StringWriter(),
            error,
            (_, _, _, _) =>
            {
                ran++;
                return Task.FromResult(HarnessExit.Success);
            },
            TestContext.Current.CancellationToken).WaitAsync(TestBound.Hang, TestContext.Current.CancellationToken);

        Assert.Equal((HarnessExit.UsageError, 1), (exitCode, ran));
        Assert.Contains(why, error.ToString(), StringComparison.Ordinal);
    }

    /// <summary>A request after which its machine may ask another over the same connection.</summary>
    private static string Further(string nonce, string directory, string operation = "inspect")
        => JsonSerializer.Serialize(
            new HostAgentRequest { Kind = HostAgentRequestKind.Run, Directory = directory, Arguments = [Core.Sync.SyncServe.CommandName, operation], Nonce = nonce, Further = true },
            HostAgentProtocol.JsonOptions);

    /// <summary>
    /// A request saying a beat no machine writes - less than none - is refused before anything runs: watched for, it is a
    /// silence that has passed before it began, and the run would be cancelled at once without a word.
    /// </summary>
    [Theory]
    [InlineData(-1)]
    [InlineData(int.MinValue)]
    public async Task ARequestSayingABeatNoMachineWrites_IsRefused_BeforeAnythingRuns(int beatSeconds)
    {
        using var copy = new TempDirectory();
        using var error = new StringWriter();
        var ran = false;

        var exitCode = await Service().ServeAsync(
            new StringReader(RunRequest(copy.Path, beatSeconds, "verify-git")),
            new StringWriter(),
            error,
            (_, _, _, _) =>
            {
                ran = true;
                return Task.FromResult(HarnessExit.Success);
            },
            TestContext.Current.CancellationToken);

        Assert.Equal(HarnessExit.UsageError, exitCode);
        Assert.False(ran);
        Assert.Contains(
            $"host-agent: FAIL - the request says its asker writes a beat every {beatSeconds} s, and a host counts one of 0, for none, or of a second or more",
            error.ToString(),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A beat of any length a machine writes is one a host watches for: its silence is a span of time that holds any count
    /// of seconds, waited in looks that each fit a timer. Held to an hour of the code's own, a beat of ten thousand seconds
    /// - an asker on a link that sleeps for hours - was refused, and its run never started.
    /// </summary>
    [Theory]
    [InlineData(10_000)]
    [InlineData(int.MaxValue)]
    public async Task ATenThousandSecondBeat_IsAccepted(int beatSeconds)
    {
        using var copy = new TempDirectory();
        using var error = new StringWriter();
        var ran = false;

        var exitCode = await Service().ServeAsync(
            new StringReader(RunRequest(copy.Path, beatSeconds, "verify-git")),
            new StringWriter(),
            error,
            (_, _, _, _) =>
            {
                ran = true;
                return Task.FromResult(HarnessExit.Success);
            },
            TestContext.Current.CancellationToken);

        Assert.Equal(HarnessExit.Success, exitCode);
        Assert.True(ran);
        Assert.DoesNotContain("FAIL", error.ToString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// The agent ends itself whatever ending what it started came to: a last resort that fails is the reason it gives no
    /// other, never a reason to stay.
    /// </summary>
    [Fact]
    public async Task Run_EndsItself_WhateverEndingWhatItStartedCameTo()
    {
        using var copy = new TempDirectory();
        using var input = new BeatingReader(RunRequest(copy.Path, "verify-git"));
        using var error = new StringWriter();
        var lastResort = new RecordingLastResort { Fails = new InvalidOperationException("the table broke") };
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancellationToken = TestContext.Current.CancellationToken;

        var serving = Service(lastResort: lastResort).ServeAsync(
            input,
            new StringWriter(),
            error,
            (_, _, _, _) =>
            {
                started.SetResult();
                return release.Task;
            },
            cancellationToken);

        try
        {
            await started.Task.WaitAsync(TestBound.Hang, cancellationToken);
            input.End();

            Assert.Equal(HarnessExit.Cancelled, await lastResort.Ended.WaitAsync(TestBound.Hang, cancellationToken));
            Assert.True(lastResort.Asked);
        }
        finally
        {
            release.TrySetResult(HarnessExit.Success);
        }

        // The failure is the agent's own to raise, once it has asked to end: nothing reads it where the process is gone.
        await Assert.ThrowsAsync<InvalidOperationException>(() => serving.WaitAsync(TestBound.Hang, cancellationToken));
    }

    /// <summary>
    /// What a run started is waited for, once cancelled, while anything it started still runs - however long that takes
    /// to stop - and once nothing does and the run still has not ended, the agent's last resort ends it, and the agent with
    /// it, saying so and how the request finished: a command stuck reading what a process its child left behind still holds
    /// would otherwise keep the host for good, with nobody reading it. Cut off at a time of the code's own, a run whose
    /// build tool took two minutes to stop was ended part way.
    /// </summary>
    [Fact]
    public async Task Run_EndsWhatItStarted_AndItself_OnceNothingItStartedRunsAndItHasNotStopped()
    {
        using var copy = new TempDirectory();
        using var input = new BeatingReader(RunRequest(copy.Path, beatSeconds: 0, "verify-git"));
        using var written = new StringWriter();
        var error = TextWriter.Synchronized(written);
        var stepped = new SteppedPatience();
        var lastResort = new RecordingLastResort { RunningLooks = 3 };
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancellationToken = TestContext.Current.CancellationToken;

        var serving = Service(lastResort: lastResort, patience: stepped.Patience).ServeAsync(
            input,
            new StringWriter(),
            error,
            (_, _, _, _) =>
            {
                // Never stops for its token, as a command whose child's output never ends.
                started.SetResult();
                return release.Task;
            },
            cancellationToken);

        try
        {
            await started.Task.WaitAsync(TestBound.Hang, cancellationToken);
            input.End();

            // Three looks find what it started still running, and the run is waited for through each of them.
            for (var look = 0; look < 4; look++)
            {
                Assert.False(lastResort.Asked, $"what the run started was ended while it still ran, at look {look}");
                await stepped.StepAsync(meanwhile: null, cancellationToken).WaitAsync(TestBound.Hang, cancellationToken);
            }

            Assert.Equal(HarnessExit.Cancelled, await lastResort.Ended.WaitAsync(TestBound.Hang, cancellationToken));
            Assert.Equal(HarnessExit.Cancelled, await serving.WaitAsync(TestBound.Hang, cancellationToken));
            Assert.Equal(4, lastResort.Looks);

            // What was ended, as the last resort found it: said once it was tried, never before.
            var said = await SaidAsync(error, written, HostAgentProtocol.CompletionLine(Nonce, HarnessExit.Cancelled), cancellationToken);
            Assert.Contains(
                "host-agent: FAIL - what the request started here was cancelled - the input it holds open here ended - and waits, with nothing "
                + "it started still running, on what will never end - the output of something its child left behind, or a line nobody reads: "
                + "2 processes it started were ended, each with what it started (pid 41, pid 42), and this process ends",
                said,
                StringComparison.Ordinal);
        }
        finally
        {
            release.TrySetResult(HarnessExit.Success);
        }
    }

    /// <summary>
    /// A run that stops while what it started is still stopping answers as it ends, however many looks that took, and
    /// nothing it started is ended by the agent.
    /// </summary>
    [Fact]
    public async Task Run_ThatStopsWhileWhatItStartedStillRuns_AnswersAsItEnds()
    {
        using var copy = new TempDirectory();
        using var input = new BeatingReader(RunRequest(copy.Path, beatSeconds: 0, "verify-git"));
        using var error = new StringWriter();
        var stepped = new SteppedPatience();
        var lastResort = new RecordingLastResort { RunningLooks = int.MaxValue };
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancellationToken = TestContext.Current.CancellationToken;

        var serving = Service(lastResort: lastResort, patience: stepped.Patience).ServeAsync(
            input,
            new StringWriter(),
            error,
            (_, _, _, _) =>
            {
                started.SetResult();
                return release.Task;
            },
            cancellationToken);

        await started.Task.WaitAsync(TestBound.Hang, cancellationToken);
        input.End();

        for (var look = 0; look < 10; look++)
        {
            await stepped.StepAsync(meanwhile: null, cancellationToken).WaitAsync(TestBound.Hang, cancellationToken);
        }

        // The look of a step lands as the step ends, after it: waited for, so the ten steps were all looked at before
        // the run is released to answer as it ends - a look still owed would read as one that never happened.
        await TestWaits.UntilAsync(() => lastResort.Looks >= 10, TestContext.Current.CancellationToken);

        release.SetResult(HarnessExit.Cancelled);

        Assert.Equal(HarnessExit.Cancelled, await serving.WaitAsync(TestBound.Hang, cancellationToken));
        Assert.False(lastResort.Asked, "What the run started was ended while it still stopped.");
        Assert.True(lastResort.Looks >= 10);
    }

    /// <summary>
    /// What a synchronized writer holds once <paramref name="last"/> ends it: what the agent says as it ends is written from
    /// another thread, so that a line nobody reads holds nothing up, and is read here once it is all there.
    /// </summary>
    private static Task<string> SaidAsync(TextWriter synchronized, StringWriter written, string last, CancellationToken cancellationToken)
    {
        return TestWaits.FoundAsync(() => Said() is var said && said.EndsWith(last + Environment.NewLine, StringComparison.Ordinal) ? said : null, cancellationToken, seen: Said);

        string Said()
        {
            lock (synchronized)
            {
                return written.ToString();
            }
        }
    }

    /// <summary>Every command past its point of no return that a host is ever asked to run.</summary>
    public static TheoryData<string> CommandsPastThePointOfNoReturn
        => [.. PointOfNoReturn.Commands.Where(command => !HostAgentProtocol.IsNotForwardable(command)).Order(StringComparer.Ordinal)];

    /// <summary>
    /// The one list of the commands no host is ever asked to run: the host agent's own verb and its hidden helpers, and
    /// the five run verbs - a flow runs where it was typed, and its machine steps reach hosts as legs do, never the
    /// session that drives them - and stop-run, whose dispatcher's stop is what stops its legs on every host - and the
    /// two side-task verbs, for a chat is the person's, on the machine the person typed on.
    /// </summary>
    [Fact]
    public void TheOneListOfTheCommandsNoHostIsEverAskedToRun()
        => Assert.Equal(
            new[]
            {
                DssHarness.Core.Agents.SideTasks.SideTaskService.RunCommand,
                DssHarness.Core.Agents.SideTasks.SideTaskService.ListCommand,
                FlowService.AnswerCommand,
                DssHarness.Core.Processes.ContainExec.CommandName,
                DssHarness.Core.Processes.MxcProcessContainer.CommandName,
                HostAgentProtocol.CommandName,
                HostAgentProtocol.KeeperCommandName,
                HostExecService.CommandName,
                DssHarness.Core.Execution.HoldAwakeService.CommandName,
                FlowService.PauseCommand,
                FlowService.ResumeCommand,
                FlowService.RunCommand,
                FlowService.StopCommand,
                DssHarness.Core.Runs.RunStopService.CommandName,
                DssHarness.Core.Codebase.CodebaseGraphQueryService.CommandName,
                DssHarness.Core.Codebase.CodeGraphReadingChildren.CommandName,
            }.Order(StringComparer.Ordinal),
            HostAgentProtocol.NotForwardable.Order(StringComparer.Ordinal));

    /// <summary>
    /// A command past its point of no return goes on once cancelled, to finish what it began or to say what is left: a
    /// host waits for it to its end, as the command line does one interrupted where it was typed, and ends nothing
    /// meanwhile. Cut off at the time any other command was given, a deletion was ended part way with nothing said of what
    /// remained.
    /// </summary>
    [Theory]
    [MemberData(nameof(CommandsPastThePointOfNoReturn))]
    public async Task ACommandPastItsPointOfNoReturn_IsGivenItsOwnTimeToFinish_OnceCancelled(string command)
    {
        using var copy = new TempDirectory();
        using var input = new BeatingReader(RunRequest(copy.Path, command, "anything"));
        using var error = new StringWriter();
        var lastResort = new RecordingLastResort();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancellationToken = TestContext.Current.CancellationToken;

        var serving = Service(lastResort: lastResort)
            .ServeAsync(
                input,
                new StringWriter(),
                error,
                async (_, _, _, token) =>
                {
                    var cancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

                    await using var registration = token.Register(() => cancelled.TrySetResult());

                    started.SetResult();
                    await cancelled.Task;

                    // Goes on, well past the time any other command is given to stop in.
                    await Task.Delay(TimeSpan.FromMilliseconds(700), CancellationToken.None);
                    return 9;
                },
                cancellationToken);

        await started.Task.WaitAsync(TestBound.Hang, cancellationToken);
        input.End();

        Assert.Equal(9, await serving.WaitAsync(TestBound.Hang, cancellationToken));
        Assert.False(lastResort.Asked, "What the command started was ended while it finished what it began.");
        Assert.EndsWith(HostAgentProtocol.CompletionLine(Nonce, 9) + Environment.NewLine, error.ToString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// A run asked to set up goes on once cancelled too, for its legs to bring down what they brought up: a host waits for
    /// it to its end, as for a command past its point of no return, and ends nothing meanwhile.
    /// </summary>
    [Theory]
    [InlineData("test", "--legs", "a", "--set-up")]
    [InlineData("run", "corpus", "--set-up")]
    public async Task ARunAskedToSetUp_IsGivenTheTimeToBringItsSetUpsDown_OnceCancelled(params string[] commandLine)
    {
        using var copy = new TempDirectory();
        using var input = new BeatingReader(RunRequest(copy.Path, commandLine));
        using var error = new StringWriter();
        var lastResort = new RecordingLastResort();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancellationToken = TestContext.Current.CancellationToken;

        var serving = Service(lastResort: lastResort)
            .ServeAsync(
                input,
                new StringWriter(),
                error,
                async (_, _, _, token) =>
                {
                    var cancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

                    await using var registration = token.Register(() => cancelled.TrySetResult());

                    started.SetResult();
                    await cancelled.Task;

                    // Brings its set-ups down, well past the time a run not asked to set up is given to stop in.
                    await Task.Delay(TimeSpan.FromMilliseconds(700), CancellationToken.None);
                    return HarnessExit.Cancelled;
                },
                cancellationToken);

        await started.Task.WaitAsync(TestBound.Hang, cancellationToken);
        input.End();

        Assert.Equal(HarnessExit.Cancelled, await serving.WaitAsync(TestBound.Hang, cancellationToken));
        Assert.False(lastResort.Asked, "What the run started was ended while its legs brought their set-ups down.");
    }

    /// <summary>
    /// A command past its point of no return is waited for to its end however long that takes, told every five minutes
    /// where the machine that asked would read it, and nothing it started is ended meanwhile: it finishes what it began by
    /// its own grace. Given a time of the code's own, one still finishing an hour on was ended part way.
    /// </summary>
    [Fact]
    public async Task ACommandPastItsPointOfNoReturn_IsWaitedForToItsEnd_AndTold()
    {
        using var copy = new TempDirectory();
        using var input = new BeatingReader(RunRequest(copy.Path, beatSeconds: 0, PointOfNoReturn.Commands.First(command => !HostAgentProtocol.IsNotForwardable(command)), "anything"));
        using var written = new StringWriter();
        var error = TextWriter.Synchronized(written);
        var clock = new TimerClock();
        var lastResort = new RecordingLastResort();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancellationToken = TestContext.Current.CancellationToken;

        var serving = Service(lastResort: lastResort, patience: new HostAgentPatience { Clock = clock })
            .ServeAsync(
                input,
                new StringWriter(),
                error,
                (_, _, _, _) =>
                {
                    started.SetResult();
                    return release.Task;
                },
                cancellationToken);

        await started.Task.WaitAsync(TestBound.Hang, cancellationToken);
        input.End();

        for (var told = 0; told < 12; told++)
        {
            await clock.WaitingAsync().WaitAsync(ClockDrive.Within, cancellationToken);
            clock.Advance(Waits.SaidEvery);
        }

        await clock.WaitingAsync().WaitAsync(ClockDrive.Within, cancellationToken);
        Assert.False(lastResort.Asked, "What the command started was ended while it finished what it began.");

        release.SetResult(9);

        Assert.Equal(9, await serving.WaitAsync(TestBound.Hang, cancellationToken));

        var said = await SaidAsync(error, written, HostAgentProtocol.CompletionLine(Nonce, 9), cancellationToken);
        Assert.Contains("has waited 5m00s for what the request started here to stop", said, StringComparison.Ordinal);
        Assert.Equal(12, said.Split("for what the request started here to stop").Length - 1);
        Assert.False(lastResort.Asked);
    }
    /// <summary>
    /// What the agent says to a machine that has stopped reading holds nothing up. The console's own writer writes where
    /// it is called, and one whose reader has gone never returns: the run is cancelled all the same, and where its last
    /// line is never read either, so that the request never answers, the agent ends what it started and itself - stopped
    /// meanwhile too: where a line it said is still unwritten, the lines it says as it end are begun alone and not waited
    /// for. Waited on where it was written, the first word of why held the cancellation it came before, for as long as the
    /// connection stood - which is the machine the beat is there to notice.
    /// </summary>
    [Fact]
    public async Task Run_IsCancelled_AndTheAgentEnds_ThoughNothingItSaysIsReadAnyMore()
    {
        using var copy = new TempDirectory();
        using var input = new BeatingReader(RunRequest(copy.Path, "verify-git"));
        using var error = new UnreadWriter();
        using var stopped = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var lastResort = new RecordingLastResort();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancellationToken = TestContext.Current.CancellationToken;

        var serving = Service(
                lastResort: lastResort,
                patience: null)
            .ServeAsync(
                input,
                new StringWriter(),
                error,
                async (_, _, _, token) =>
                {
                    started.SetResult();

                    try
                    {
                        await Task.Delay(Timeout.InfiniteTimeSpan, token);
                        return HarnessExit.Success;
                    }
                    catch (OperationCanceledException)
                    {
                        cancelled.SetResult();
                        return HarnessExit.Cancelled;
                    }
                },
                stopped.Token);

        try
        {
            await started.Task.WaitAsync(TestBound.Hang, cancellationToken);

            // The sign that is said, to a machine that reads nothing any more, and is still unwritten; then the agent stopped
            // meanwhile, where the lines it says as it ends would be waited for on any other stream.
            error.Stall();
            input.Fail(new IOException("the input broke."));
            await cancelled.Task.WaitAsync(TestBound.Hang, cancellationToken);

            // On another thread: what hears the stop may write on the thread that raises it, and the writer holds it there.
            _ = stopped.CancelAsync();

            Assert.Equal(HarnessExit.Cancelled, await lastResort.Ended.WaitAsync(TestBound.Hang, cancellationToken));
            Assert.True(lastResort.Asked);
        }
        finally
        {
            error.Release();
        }

        Assert.Equal(HarnessExit.Cancelled, await serving.WaitAsync(TestBound.Hang, cancellationToken));
    }

    /// <summary>
    /// Where the agent itself is stopped while its run goes on - a session hung up, which a machine may read the end of for
    /// a moment - what it says as it ends stands before the end: the failure line and the completion line are handed to the
    /// writer as one write, and the agent asks to end only once that write is taken, be the machine slow to take it. Begun
    /// alone and not waited for, a machine busy enough ended the process between the two lines - the failure line written,
    /// and the completion line, the one the machine reads the exit code from, never - as one CI runner in eighteen did
    /// (<see cref="HostAgentBeatEndToEndTests"/>).
    /// </summary>
    [Fact]
    public async Task Run_StoppedWhileItsRunGoesOn_EndsAfterItsLastLinesAreTaken_InOneWrite()
    {
        using var copy = new TempDirectory();
        using var input = new BeatingReader(RunRequest(copy.Path, beatSeconds: 0, "verify-git"));
        using var error = new HeldWriter();
        using var stopped = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var lastResort = new RecordingLastResort { OnEnd = _ => error.Note("ended") };
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancellationToken = TestContext.Current.CancellationToken;

        var serving = Service(lastResort: lastResort).ServeAsync(
            input,
            new StringWriter(),
            error,
            (_, _, _, _) =>
            {
                // Never stops for its token, as a command whose child's output never ends.
                started.SetResult();
                return release.Task;
            },
            stopped.Token);

        try
        {
            await started.Task.WaitAsync(TestBound.Hang, cancellationToken);

            // The agent is stopped, as the hang-up of its session stops it, its run still going - on another thread: what hears
            // the stop may write on the thread that raises it, and the writer holds it there.
            _ = stopped.CancelAsync();

            // The agent's last lines are handed to the machine that asked, both as one write, and it holds them.
            await error.Held.WaitAsync(TestBound.Hang, cancellationToken);
            Assert.Empty(error.Notes);

            // The machine takes them, and only then does the agent ask to end.
            error.Take();

            Assert.Equal(HarnessExit.Cancelled, await lastResort.Ended.WaitAsync(TestBound.Hang, cancellationToken));
            Assert.Equal(HarnessExit.Cancelled, await serving.WaitAsync(TestBound.Hang, cancellationToken));
        }
        finally
        {
            error.Take();
            release.TrySetResult(HarnessExit.Success);
        }

        Assert.Equal(
            [HostAgentProtocol.StartedLine(Nonce) + Environment.NewLine,
             FailureLine.For(
                 HostAgentProtocol.CommandName,
                 $"what the request started here was cancelled - and this agent was stopped before it had stopped: {lastResort.Found}, and this process ends")
             + Environment.NewLine
             + HostAgentProtocol.CompletionLine(Nonce, HarnessExit.Cancelled)
             + Environment.NewLine],
            error.Writes);

        Assert.Equal(["taken", "ended"], error.Notes);
    }

    /// <summary>
    /// Where the run waits on what will never end - among its causes a line nobody reads - the agent ends at once, as it
    /// always did, though its last lines are still untaken: a host held by a run nobody reads is what the last resort is
    /// there to end, and nothing says the stream takes what is written now. The lines are handed over all the same, and
    /// taken where the stream takes them.
    /// </summary>
    [Fact]
    public async Task Run_ThatNeverEndsOnceNothingItStartedRuns_EndsAtOnce_ItsLastLinesNotWaitedFor()
    {
        using var copy = new TempDirectory();
        using var input = new BeatingReader(RunRequest(copy.Path, beatSeconds: 0, "verify-git"));
        using var error = new HeldWriter();
        var lastResort = new RecordingLastResort { OnEnd = _ => error.Note("ended") };
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancellationToken = TestContext.Current.CancellationToken;

        var serving = Service(lastResort: lastResort).ServeAsync(
            input,
            new StringWriter(),
            error,
            (_, _, _, _) =>
            {
                // Never stops for its token, as a command whose child's output never ends.
                started.SetResult();
                return release.Task;
            },
            cancellationToken);

        try
        {
            await started.Task.WaitAsync(TestBound.Hang, cancellationToken);
            input.End();

            // The agent's last lines are handed over and held, and the agent asks to end without waiting for them.
            await error.Held.WaitAsync(TestBound.Hang, cancellationToken);
            Assert.Equal(HarnessExit.Cancelled, await lastResort.Ended.WaitAsync(TestBound.Hang, cancellationToken));
            Assert.Equal(["ended"], error.Notes);

            // The stream takes them in its own time - the agent has not waited for it - and the test waits for the writer.
            error.Take();
            await error.Taken.WaitAsync(TestBound.Hang, cancellationToken);

            Assert.Equal(HarnessExit.Cancelled, await serving.WaitAsync(TestBound.Hang, cancellationToken));
        }
        finally
        {
            error.Take();
            release.TrySetResult(HarnessExit.Success);
        }

        Assert.Equal(
            [HostAgentProtocol.StartedLine(Nonce) + Environment.NewLine,
             FailureLine.For(
                 HostAgentProtocol.CommandName,
                 "what the request started here was cancelled - the input it holds open here ended - and waits, with nothing it started still "
                 + "running, on what will never end - the output of something its child left behind, or a line nobody reads: "
                 + $"{lastResort.Found}, and this process ends")
             + Environment.NewLine
             + HostAgentProtocol.CompletionLine(Nonce, HarnessExit.Cancelled)
             + Environment.NewLine],
            error.Writes);

        Assert.Equal(["ended", "taken"], error.Notes);
    }

    /// <summary>
    /// A run that answers once the agent has taken its last resort writes no completion line of its own: how the request
    /// finished is said once, there, with the code the agent ends by. Answering in that moment, the run said it a second
    /// time with its own code, and a reader taking the last line read that one.
    /// </summary>
    [Fact]
    public async Task Run_AnsweringOnceTheLastResortIsTaken_WritesNoCompletionLineOfItsOwn()
    {
        using var copy = new TempDirectory();
        using var input = new BeatingReader(RunRequest(copy.Path, beatSeconds: 0, "verify-git"));
        using var written = new StringWriter();
        var error = TextWriter.Synchronized(written);

        // Answered where it is awaited, on the thread that takes the last resort: the run's completion has run its course
        // before the last resort goes on, so what it wrote is all there to be read.
        var release = new TaskCompletionSource<int>();
        var lastResort = new RecordingLastResort { OnEndStarted = () => release.TrySetResult(HarnessExit.Success) };
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancellationToken = TestContext.Current.CancellationToken;

        var serving = Service(lastResort: lastResort).ServeAsync(
            input,
            new StringWriter(),
            error,
            (_, _, _, _) =>
            {
                started.SetResult();
                return release.Task;
            },
            cancellationToken);

        await started.Task.WaitAsync(TestBound.Hang, cancellationToken);
        input.End();

        try
        {
            Assert.Equal(HarnessExit.Cancelled, await lastResort.Ended.WaitAsync(TestBound.Hang, cancellationToken));
            Assert.Equal(HarnessExit.Cancelled, await serving.WaitAsync(TestBound.Hang, cancellationToken));
        }
        finally
        {
            release.TrySetResult(HarnessExit.Success);
        }

        // What was said, once the last resort's completion line is all there.
        var said = await SaidAsync(error, written, HostAgentProtocol.CompletionLine(Nonce, HarnessExit.Cancelled), cancellationToken);

        Assert.DoesNotContain(HostAgentProtocol.CompletionLine(Nonce, HarnessExit.Success), said, StringComparison.Ordinal);
        Assert.Single(said.Split('\n'), line => HostAgentProtocol.TryReadCompletionLine(line.TrimEnd('\r'), Nonce, out _));
    }

    /// <summary>
    /// A writer whose reader may stop reading: from then on whatever is written to it does not return, as the console's own
    /// writer does not where the pipe it writes to is full, until it is read again.
    /// </summary>
    private sealed class UnreadWriter : StringWriter
    {
        private readonly ManualResetEventSlim _read = new(initialState: true);

        public void Stall() => _read.Reset();

        public void Release() => _read.Set();

        public override Task WriteAsync(string? value)
        {
            Assert.True(_read.Wait(TestBound.Hang.Span), "what was written was never read");
            return base.WriteAsync(value);
        }

        public override Task FlushAsync(CancellationToken cancellationToken)
        {
            Assert.True(_read.Wait(TestBound.Hang.Span), "what was written was never read");
            return base.FlushAsync(cancellationToken);
        }
    }

    /// <summary>
    /// A writer a test holds: what the agent says to it is handed over as one write and is not taken until the test lets it
    /// be, as a machine is slow to take what is written to it. Each text handed to it as one write, and each line it is
    /// asked for, is kept as it was handed, in order; and each write taken and each note a test makes is kept in the order
    /// it happened.
    /// </summary>
    private sealed class HeldWriter : StringWriter
    {
        private readonly ManualResetEventSlim _take = new(initialState: false);

        private readonly TaskCompletionSource _held = new(TaskCreationOptions.RunContinuationsAsynchronously);

        private readonly TaskCompletionSource _taken = new(TaskCreationOptions.RunContinuationsAsynchronously);

        private readonly object _kept = new();

        private readonly List<string> _writes = [];

        private readonly List<string> _notes = [];

        /// <summary>Completes once a write has been handed to it, and is held.</summary>
        public Task Held => _held.Task;

        /// <summary>Completes once the write held has been taken - on the writer's own thread, so nothing is read of the write before it is done, be that thread ever so slow to come back.</summary>
        public Task Taken => _taken.Task;

        /// <summary>Every text handed to it as one write, and each line asked for, in order.</summary>
        public string[] Writes
        {
            get
            {
                lock (_kept)
                {
                    return [.. _writes];
                }
            }
        }

        /// <summary>What happened, in order: each write taken, and each note.</summary>
        public string[] Notes
        {
            get
            {
                lock (_kept)
                {
                    return [.. _notes];
                }
            }
        }

        /// <summary>Lets the write held be taken.</summary>
        public void Take() => _take.Set();

        /// <summary>Keeps <paramref name="what"/>, in the order it happened.</summary>
        public void Note(string what)
        {
            lock (_kept)
            {
                _notes.Add(what);
            }
        }

        public override Task WriteLineAsync(string? value)
        {
            lock (_kept)
            {
                _writes.Add(value + NewLine);
            }

            return base.WriteLineAsync(value);
        }

        public override Task WriteAsync(string? value)
        {
            lock (_kept)
            {
                _writes.Add(value!);
            }

            _held.TrySetResult();
            Assert.True(_take.Wait(TestBound.Hang.Span), "what was written was never taken");
            Note("taken");
            _taken.TrySetResult();

            return base.WriteAsync(value);
        }
    }

    /// <summary>
    /// Every request says the beat its asker writes, in the protocol this build speaks, and the beat written for it is the
    /// one it says: a request that says none is written none.
    /// </summary>
    [Fact]
    public void ARequest_SaysTheBeatItsAskerWrites_AndIsWrittenThatBeat()
    {
        var run = new HostAgentRequest { Kind = HostAgentRequestKind.Run };
        var written = JsonSerializer.Serialize(run, HostAgentProtocol.JsonOptions);
        var read = JsonSerializer.Deserialize<HostAgentRequest>(written, HostAgentProtocol.JsonOptions)!;

        // The protocol is read through its constant, which every change of shape raises; the beat's seconds are the wire's.
        Assert.Equal(HostAgentProtocol.Version, System.Text.Json.Nodes.JsonNode.Parse(written)!["protocol"]!.GetValue<int>());
        Assert.Equal(15, read.BeatSeconds);
        Assert.Equal(new InputBeat(TimeSpan.FromSeconds(15), "host-agent: beat"), HostAgentProtocol.BeatOf(read));
        Assert.Null(HostAgentProtocol.BeatOf(new HostAgentRequest { Kind = HostAgentRequestKind.Run, BeatSeconds = 0 }));
    }

    /// <summary>
    /// A survey carries every declared tool's minimum version to the host, which holds the copies it finds to them, and
    /// its answer carries back the directories it raised, apart from the ones it appends: a host told only one list
    /// would put a raised directory behind the older copy it was raised past.
    /// </summary>
    [Fact]
    public void ASurvey_CarriesTheToolsMinimums_AndItsAnswerTheDirectoriesRaised()
    {
        var floor = new DssHarness.Core.Tools.ToolFloor { Name = "python3", MinVersion = "3.12.0", Args = ["--version"], Regex = @"(\d+\.\d+\.\d+)", Platforms = ["macos"] };
        var asked = new HostAgentRequest { Kind = HostAgentRequestKind.Info, Floors = [floor] };
        var answer = new HostAgentInfo { Version = "1.0.0", AssemblySha256 = "00", Os = "macos", Processor = "arm64", RaisedDirectories = ["/opt/homebrew/bin"], AppendedDirectories = ["/usr/local/bin"] };

        var read = JsonSerializer.Deserialize<HostAgentRequest>(JsonSerializer.Serialize(asked, HostAgentProtocol.JsonOptions), HostAgentProtocol.JsonOptions)!;
        var told = JsonSerializer.Deserialize<HostAgentInfo>(JsonSerializer.Serialize(answer, HostAgentProtocol.JsonOptions), HostAgentProtocol.JsonOptions)!;

        var carried = Assert.Single(read.Floors);
        Assert.Equal((floor.Name, floor.MinVersion, floor.Regex), (carried.Name, carried.MinVersion, carried.Regex));
        Assert.Equal(floor.Args, carried.Args);
        Assert.Equal(floor.Platforms, carried.Platforms);
        Assert.Equal(["/opt/homebrew/bin"], told.RaisedDirectories);
        Assert.Equal(["/usr/local/bin"], told.AppendedDirectories);
    }

    [Theory]
    [InlineData(HostExecService.CommandName)]
    [InlineData(HostAgentProtocol.CommandName)]
    [InlineData(HostAgentProtocol.KeeperCommandName)]
    [InlineData(HoldAwakeService.CommandName)]
    [InlineData(ContainExec.CommandName)]
    [InlineData(MxcProcessContainer.CommandName)]
    public async Task Run_RefusesToPassTheWorkOnToAnotherHost(string command)
    {
        using var temp = new TempDirectory();

        var exitCode = await Service().ServeAsync(
            new StringReader(RunRequest(temp.Path, command, "--ssh", "other", "--", "verify-git")),
            new StringWriter(),
            new StringWriter(),
            NothingRuns,
            TestContext.Current.CancellationToken);

        Assert.Equal(HarnessExit.UsageError, exitCode);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("[1, 2]")]
    [InlineData("""{"kind":"info","protocol":99}""")]
    [InlineData("""{"kind":"run","arguments":[]}""")]
    [InlineData("""{"kind":"run","directory":"/r","arguments":["verify-git"]}""")]
    [InlineData("""{"kind":"info","unexpected":true}""")]
    [InlineData("""{"kind":"run","directory":"/r","arguments":["verify-git",7],"nonce":"0123456789abcdef0123456789abcdef"}""")]
    [InlineData("""{"kind":"run","directory":"/r","arguments":["verify-git",{}],"nonce":"0123456789abcdef0123456789abcdef"}""")]
    [InlineData("""{"kind":"run","directory":"/r","arguments":["verify-git",null],"nonce":"0123456789abcdef0123456789abcdef"}""")]
    [InlineData("""{"kind":"run","directory":"/r","arguments":[null],"nonce":"0123456789abcdef0123456789abcdef"}""")]
    [InlineData("""{"kind":"info","emulators":{"qemu":{"hostOs":"linux","hostProcessor":"x86_64","processor":"arm64","witness":{"command":["w"],"pattern":"x"}},"QEMU":{}}}""")]
    public async Task ARequestThatCannotBeServed_IsAUsageError_Explained(string request)
    {
        using var error = new StringWriter();

        var exitCode = await Service().ServeAsync(
            new StringReader(request),
            new StringWriter(),
            error,
            NothingRuns,
            TestContext.Current.CancellationToken);

        Assert.Equal(HarnessExit.UsageError, exitCode);
        Assert.StartsWith("host-agent: FAIL - ", error.ToString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// A request the host cannot read is refused saying where it stands in the request, as a file's refusal is
    /// (<see cref="DssHarness.Core.Json.JsonRefusal.Said"/>): a list holding none, refused by the protocol's own reading, names
    /// the item. Red where the refusal was the reading's words alone.
    /// </summary>
    [Fact]
    public async Task ARequestHoldingAListWithNone_IsRefusedSayingWhereItStands()
    {
        using var error = new StringWriter();

        var exitCode = await Service().ServeAsync(
            new StringReader("""{"kind":"run","directory":"/r","arguments":["verify-git",null],"nonce":"0123456789abcdef0123456789abcdef"}"""),
            new StringWriter(),
            error,
            NothingRuns,
            TestContext.Current.CancellationToken);

        Assert.Equal(
            (HarnessExit.UsageError, "host-agent: FAIL - the request is not valid: Item 1 of a list is null; a list in this file cannot contain null. (at $.arguments[1], line 1)" + Environment.NewLine),
            (exitCode, error.ToString()));
    }

    [Fact]
    public async Task ARequestInAnotherProtocol_IsRefusedAsThat_ThoughItHasFieldsThisBuildDoesNotKnow()
    {
        using var error = new StringWriter();

        var other = HostAgentProtocol.Version + 1;

        var exitCode = await Service().ServeAsync(
            new StringReader($$"""{"kind":"info","protocol":{{other}},"addedLater":true}"""),
            new StringWriter(),
            error,
            NothingRuns,
            TestContext.Current.CancellationToken);

        Assert.Equal(HarnessExit.UsageError, exitCode);
        Assert.Contains(
            $"speaks protocol {other}, and DssHarness 1.2.3 on this host speaks {HostAgentProtocol.Version}",
            error.ToString(),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// Asked about a developer environment, a host says whether it can set it up there, under the name
    /// it was asked by, compared ignoring case; this one runs Linux, where Visual Studio never does.
    /// </summary>
    [Fact]
    public async Task Info_SaysWhichDeveloperEnvironmentsCanBeSetUpHere()
    {
        using var output = new StringWriter();

        var exitCode = await Service().ServeAsync(
            new StringReader("""{"kind":"info","developerEnvironments":{"VS":{"kind":"visualStudio"}}}"""),
            output,
            new StringWriter(),
            NothingRuns,
            TestContext.Current.CancellationToken);

        Assert.Equal(HarnessExit.Success, exitCode);

        var info = JsonSerializer.Deserialize<HostAgentInfo>(output.ToString(), HostAgentProtocol.JsonOptions);
        Assert.NotNull(info);

        var check = info.DeveloperEnvironments["vs"];
        Assert.Equal(DeveloperEnvironmentFound.Nowhere, check.Found);
        Assert.Equal("Visual Studio is set up on windows, and this host runs linux", check.Reason);
    }

    [Fact]
    public void ARequestAndAnAnswer_ReadBack_CompareEmulatorNamesIgnoringCase()
    {
        // Emulator names are names a person typed in config.json, where case is ignored. Read back on
        // either side of a host, they must compare the same way, not by the serializer's default comparer.
        var request = JsonSerializer.Deserialize<HostAgentRequest>(
            """{"kind":"info","emulators":{"Qemu-Arm64":{"hostOs":"linux","hostProcessor":"x86_64","processor":"arm64","witness":{"command":["uname","-m"],"pattern":"^aarch64$"}}}}""",
            HostAgentProtocol.JsonOptions);
        var info = JsonSerializer.Deserialize<HostAgentInfo>(
            """{"version":"1.2.3","assemblySha256":"abc123","os":"linux","processor":"x86_64","emulators":{"Qemu-Arm64":{"available":true,"witnessed":"aarch64"}}}""",
            HostAgentProtocol.JsonOptions);

        Assert.NotNull(request);
        Assert.NotNull(info);
        Assert.True(request.Emulators.ContainsKey("qemu-arm64"));
        Assert.True(info.Emulators.ContainsKey("qemu-arm64"));
    }

    /// <summary>
    /// A host holds itself awake while it serves a request, by the command the machine that asked carries for
    /// it, filled in with the agent's own process there so that it ends with the request however the
    /// connection ends. A sync to a fresh copy is the longest work a host does with no leg of its own running
    /// there, and a leg's own hold was all that ever kept one awake: a consumer's first sync of a worktree's
    /// copy ran past a Mac's wake, and both its legs were left unavailable.
    /// </summary>
    [Fact]
    public async Task Run_HoldsTheHostAwake_WhileItServesTheRequest()
    {
        using var copy = new TempDirectory();
        var processes = new HeldProcesses();
        var heldWhileRunning = false;

        var request = JsonSerializer.Serialize(
            new HostAgentRequest
            {
                Kind = HostAgentRequestKind.Run,
                Directory = copy.Path,
                Arguments = [SyncServe.CommandName, SyncServe.WriteMany],
                KeepAwake = ["caffeinate", "-dimsu", "-w", "{pid}"],
                Nonce = Nonce,
            },
            HostAgentProtocol.JsonOptions);

        await Service(keepingAwake: processes).ServeAsync(
            new StringReader(request),
            new StringWriter(),
            new StringWriter(),
            (_, _, _, _) =>
            {
                heldWhileRunning = processes.Started.Count == 1;
                return Task.FromResult(0);
            },
            TestContext.Current.CancellationToken);

        Assert.True(heldWhileRunning, "the host was not held awake while the request was served");

        var held = processes.Started[0].Request;
        Assert.Equal("caffeinate", held.FileName);
        Assert.Equal(["-dimsu", "-w", Environment.ProcessId.ToString(CultureInfo.InvariantCulture)], held.Arguments);
    }

    /// <summary>
    /// A request carrying no such command starts nothing: a host whose configuration declares none is held
    /// awake by nothing, here as when a leg runs on it.
    /// </summary>
    [Fact]
    public async Task Run_StartsNothing_WhereTheRequestCarriesNoCommandToHoldTheHostAwake()
    {
        using var copy = new TempDirectory();
        var processes = new HeldProcesses();

        await Service(keepingAwake: processes).ServeAsync(
            new StringReader(RunRequest(copy.Path, "read-anchor", "D-A B")),
            new StringWriter(),
            new StringWriter(),
            (_, _, _, _) => Task.FromResult(0),
            TestContext.Current.CancellationToken);

        Assert.Empty(processes.Started);
    }

    /// <summary>
    /// A request written as it is encoded is one line - the very line the serializer writes of it whole - and reads back as
    /// the request: each argument as its text, and what an argument carries as the base64 text of its bytes, however its
    /// length falls against the pieces it is encoded in, and a text longer than what is gathered before it is written on.
    /// </summary>
    [Fact]
    public void ARequestWrittenAsItIsEncoded_IsTheLineTheSerializerWrites_AndReadsBackWithWhatItCarriesAsBase64()
    {
        var random = new Random(9);
        int[] lengths = [0, 1, HostAgentProtocol.CarriedPiece - 1, HostAgentProtocol.CarriedPiece, HostAgentProtocol.CarriedPiece + 1, (3 * HostAgentProtocol.CarriedPiece) + 2];
        var carried = lengths.Select(length => { var bytes = new byte[length]; random.NextBytes(bytes); return bytes; }).ToList();
        var longText = string.Concat(Enumerable.Repeat("João + \"quoted\" / ", 20_000));

        var textOnly = new HostAgentRequest
        {
            Kind = HostAgentRequestKind.Run,
            Directory = "~/src/repo",
            Arguments = [SyncServe.CommandName, SyncServe.Index, SyncServe.OperandsFollow, "/r", longText, "a+b/c=d"],
            KeepAwakeEnvironment = new() { ["LANG"] = "pt_BR.UTF-8" },
            Nonce = Nonce,
        };

        Assert.Equal(JsonSerializer.Serialize(textOnly, HostAgentProtocol.JsonOptions) + "\n", HostAgentProtocol.Input(textOnly).Read());

        var line = HostAgentProtocol.Input(new HostAgentRequest
        {
            Kind = HostAgentRequestKind.Run,
            Directory = textOnly.Directory,
            Arguments = [.. textOnly.Arguments, .. carried.Select(bytes => HostArgument.Carrying(bytes))],
            Nonce = Nonce,
        }).Read();

        Assert.Single(line, character => character == '\n');
        Assert.EndsWith("\n", line, StringComparison.Ordinal);

        var read = JsonSerializer.Deserialize<HostAgentRequest>(line, HostAgentProtocol.JsonOptions)!;

        Assert.Equal(
            [.. textOnly.Arguments.Select(argument => argument.Text), .. carried.Select(Convert.ToBase64String)],
            read.Arguments.Select(argument => argument.Text));
    }

    /// <summary>
    /// Windows on Windows and Linux anywhere else, so the paths the tests make are read as this machine writes them.
    /// </summary>
    private static PlatformId ThisPlatform => OperatingSystem.IsWindows() ? PlatformId.Windows : PlatformId.Linux;

    private static string RunRequest(string directory, params string[] arguments)
        => RunRequest(directory, HostAgentProtocol.BeatSeconds, arguments);

    /// <summary>A run request whose asker says it writes a beat every <paramref name="beatSeconds"/> seconds; none where zero.</summary>
    private static string RunRequest(string directory, int beatSeconds, params string[] arguments)
        => JsonSerializer.Serialize(
            new HostAgentRequest { Kind = HostAgentRequestKind.Run, Directory = directory, Arguments = [.. arguments], Nonce = Nonce, BeatSeconds = beatSeconds },
            HostAgentProtocol.JsonOptions);

    internal static HostAgentService Service(
        string? home = null,
        IProcessRunner? keepingAwake = null,
        PlatformId current = PlatformId.Linux,
        IFileSystem? files = null,
        IHostAgentLastResort? lastResort = null,
        HostAgentPatience? patience = null,
        MachineSettingsFile? machineSettings = null,
        HostHeldRuns? held = null)
    {
        var platform = HostDoubles.Platform(current, "arm64", home);

        var identity = Substitute.For<IToolIdentityProvider>();
        identity.Current.Returns(new ToolIdentity("1.2.3", "abc123"));

        var fileSystem = files ?? new PhysicalFileSystem(FilePermissionsFactory.Create());
        var processRunner = new ProcessRunner(new HostPlatform(), FilePermissionsFactory.Create(), CliRunner.CliProgram);

        return new HostAgentService(
            platform,
            identity,
            new EmulatorProbe(platform, processRunner, fileSystem),
            new DeveloperEnvironmentProbe(platform, processRunner, fileSystem),
            new DeveloperEnvironmentProvider(platform, processRunner, fileSystem, new ConsoleHarnessOutput(new StringWriter(), new StringWriter(), verbose: false)),
            fileSystem,
            HostDoubles.Floors(platform, processRunner),
            new KeepAwake(keepingAwake ?? processRunner, new ConsoleHarnessOutput(new StringWriter(), new StringWriter(), verbose: false)),
                new HoldAwakeStore(new PhysicalFileSystem(FilePermissionsFactory.Create()), Path.Combine(TestHost.TemporaryRoot, "holds", Guid.NewGuid().ToString("N") + ".json")),
                new RecordingLauncher(),
                HomeShorthand.Of(platform, fileSystem),
                lastResort ?? new RecordingLastResort(),
                machineSettings ?? HostDoubles.MachineSettings(fileSystem),
                patience,
                held);
    }

    /// <summary>The real file system, except that every filesystem is mounted at <paramref name="mount"/>.</summary>
    private sealed class MountedAt(string mount) : PassThroughFileSystem(new PhysicalFileSystem(FilePermissionsFactory.Create()))
    {
        public override DiskSpace SpaceAt(string path) => base.SpaceAt(path) with { Filesystem = mount };
    }

    /// <summary>The real file system, except that the room at no path can be measured, as the system says it of one.</summary>
    private sealed class Unmeasurable() : PassThroughFileSystem(new PhysicalFileSystem(FilePermissionsFactory.Create()))
    {
        public override DiskSpace SpaceAt(string path) => throw new IOException($"'{path}' cannot be measured.");
    }

    /// <summary>The real file system, except that the room at every path leads past <paramref name="place"/>, which the walk could not see past.</summary>
    private sealed class UntoldRoom(string place) : PassThroughFileSystem(new PhysicalFileSystem(FilePermissionsFactory.Create()))
    {
        public override DiskSpace SpaceAt(string path) => throw new UntoldPathException(path, place, UntoldPast.Why);
    }
}
