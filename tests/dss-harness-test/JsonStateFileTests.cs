using System.Globalization;
using System.Text.Json;
using DssHarness.Core;
using DssHarness.Core.Agents;
using DssHarness.Core.Agents.Runtime;
using DssHarness.Core.Agents.SideTasks;
using DssHarness.Core.Codebase;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Json;
using DssHarness.Core.Mutations;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;
using DssHarness.Core.Runners;
using DssHarness.Core.Runs;
using DssHarness.Core.Web.Search;

namespace DssHarness.Tests;

/// <summary>
/// A state file is written straight to the disk and read straight from it, never held as one text: a codebase graph's
/// link result runs to tens of megabytes, and its text held whole costs twice its size again, in buffers the runtime's
/// shared pool keeps.
/// </summary>
public sealed class JsonStateFileTests
{
    /// <summary>A record is written as its text would be, ending with a newline - indented, or on one line - and reads back.</summary>
    [Fact]
    public void ARecord_IsWrittenAsItsTextWouldBe_EndingWithANewline_AndReadsBack()
    {
        using var temp = new TempDirectory();
        var fileSystem = new HarnessFactory().FileSystem;
        var record = new Named(["C:\\tree\\a\u00E7\u00E3o", "<b>"], 3);
        var indented = temp.Combine("nested", "indented.json");
        var line = temp.Combine("line.json");

        JsonStateFile.Write(fileSystem, indented, record, TestContext.Current.CancellationToken);
        JsonStateFile.Write(fileSystem, line, record, TestContext.Current.CancellationToken, JsonStateFile.LineOptions);

        Assert.Equal(JsonSerializer.Serialize(record, JsonStateFile.Options) + "\n", File.ReadAllText(indented));
        Assert.Equal(JsonSerializer.Serialize(record, JsonStateFile.LineOptions) + "\n", File.ReadAllText(line));
        Assert.Equivalent(record, JsonStateFile.Read<Named>(fileSystem, indented), strict: true);
        Assert.Equivalent(record, JsonStateFile.Read<Named>(fileSystem, line), strict: true);
    }

    /// <summary>
    /// A record is on the disk before it is in its place, so a power cut right after leaves it whole: the run lock and the file
    /// beside it that tells its holder's system, a record of lines, a held run's journal, a text. What a cut may leave without its
    /// bytes is what is made again: a deflated extract, a call's progress. Red where a record's bytes are left to the system: every
    /// run after the cut is refused by a lock file of zeros until a person removes it.
    /// </summary>
    [Fact]
    public async Task ARecordIsOnTheDiskBeforeItIsInItsPlace_SoAPowerCutLeavesItWhole()
    {
        using var temp = new TempDirectory();
        var factory = new HarnessFactory();
        var files = new PowerCut(factory.FileSystem);
        var layout = new Core.Repository.HarnessLayout(temp.Path, temp.Path);
        var runLock = new RunLock(files, factory.Output, factory.Identity, factory.HostCopyRecord);
        var request = new LockRequest { Host = "local", Tree = "/repo", Scope = LockScope.TreeExclusive, RunId = RunId.New(), Command = "sync" };

        await using var held = HeldLock.Of(await runLock.TryAcquireAsync(layout, request, TestContext.Current.CancellationToken));
        Assert.True(File.Exists(RecordedSystems.FileOf(layout.LockFile)));

        JsonStateFile.WriteLines(files, temp.Combine("lines.jsonl"), lines => lines.Write(new Named(["a"], 1)), TestContext.Current.CancellationToken);
        var journal = new Core.Hosts.HostRunJournal(files, () => temp.Combine("held"));
        var nonce = Guid.NewGuid().ToString("N");
        Directory.CreateDirectory(journal.DirectoryOf(nonce));
        journal.RecordKeeper(nonce, new Core.Hosts.HostRunProcess(7, "stamp", null));
        JsonStateFile.WriteDeflated(files, temp.Combine("extract.json.gz"), new Named(["a"], 1), TestContext.Current.CancellationToken);

        files.WriteAllTextAtomic(temp.Combine("registry.md"), "| R-1 |\n", TestContext.Current.CancellationToken);
        files.WriteAllTextUnflushed(temp.Combine("progress.json"), "{}", TestContext.Current.CancellationToken);

        Assert.Equal(["extract.json.gz", "progress.json"], files.Cut());

        Assert.Equal("sync", Assert.Single(runLock.Read(layout)).Holder.Command);
        Assert.Equal(7, Assert.IsType<Core.Hosts.HostRunRecord<Core.Hosts.HostRunProcess>.Read>(journal.Keeper(nonce)).Value.ProcessId);
        Assert.ThrowsAny<JsonException>(() => JsonStateFile.ReadDeflated<Named>(files, temp.Combine("extract.json.gz")));
    }

    /// <summary>
    /// A record a power cut left as zeros, which a release before this one wrote, is refused as what it is, however long: that
    /// nothing it held is left to read is what a person told to remove it asks first. One of no byte is said empty, by the
    /// same cut; one that holds any other byte is refused in the words of what does not read. Red where the refusal names a character of JSON.
    /// </summary>
    [Theory]
    [InlineData(1)]
    [InlineData(1559)]
    [InlineData(16 * 1024)]
    [InlineData((16 * 1024) + 1)]
    public void ARecordOfZeros_IsRefusedAsWhatAPowerCutLeft(int length)
    {
        using var temp = new TempDirectory();
        var fileSystem = new HarnessFactory().FileSystem;
        var path = temp.Combine("record.json");
        File.WriteAllBytes(path, new byte[length]);

        const string Zeros = "it holds nothing but zeros: a power cut came before what was written had reached the disk, and nothing it held is left to read";

        Assert.Equal(Zeros, Assert.ThrowsAny<JsonException>(() => JsonStateFile.Read<Named>(fileSystem, path)).Message);
        Assert.Equal(Zeros, Assert.ThrowsAny<JsonException>(() => JsonStateFile.ReadOfSchema<Named>(fileSystem, path, 1, _ => null)).Message);

        File.WriteAllBytes(path, [.. new byte[length], (byte)'{']);
        Assert.DoesNotContain("power", Assert.ThrowsAny<JsonException>(() => JsonStateFile.Read<Named>(fileSystem, path)).Message, StringComparison.Ordinal);

        File.WriteAllBytes(path, []);
        Assert.Equal(Zeros.Replace("holds nothing but zeros", "is empty", StringComparison.Ordinal), Assert.ThrowsAny<JsonException>(() => JsonStateFile.Read<Named>(fileSystem, path)).Message);
    }

    /// <summary>
    /// A lock file a power cut left as zeros, with the file beside it that tells its holders' systems, holds nothing where this
    /// machine started after it was written: whoever it named ended with the machine, so the next run takes the lock and
    /// writes it anew, told once a command. One written since this machine started is refused as before - nothing ended its
    /// holder - and so is one on a system whose own start does not tell it: a WSL distribution, a file system that is no disk
    /// of this machine's. A record of other than zeros is refused however old. Red where zeros are refused whenever they were
    /// written, as they stopped every sync until a person removed them, and where they are taken without asking when.
    /// </summary>
    [Fact]
    public async Task ALockFileOfZeros_HoldsNothing_OnlyWhereThisMachineStartedSinceItWasWritten()
    {
        // On the disk the suite was built on: a temporary directory a system keeps in its memory is no disk a cut leaves zeros on.
        using var temp = new TempDirectory(AppContext.BaseDirectory, "power-cut-");
        var factory = new HarnessFactory();
        var layout = new Core.Repository.HarnessLayout(temp.Path, temp.Path);
        var runLock = new RunLock(factory.FileSystem, factory.Output, factory.Identity, factory.HostCopyRecord);
        var request = new LockRequest { Host = "local", Tree = "/repo", Scope = LockScope.TreeExclusive, RunId = RunId.New(), Command = "sync" };
        var told = new List<string>();
        using var telling = PowerCuts.TellingTo(told.Add);
        var before = new DateTime(2020, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        Directory.CreateDirectory(Path.GetDirectoryName(RecordedSystems.FileOf(layout.LockFile))!);
        Directory.CreateDirectory(Path.GetDirectoryName(layout.LockFile)!);

        Left(new byte[1559], DateTime.UtcNow);
        Assert.Contains("holds nothing but zeros", Assert.Throws<HarnessException>(() => runLock.Read(layout)).Message, StringComparison.Ordinal);

        Left("[{"u8.ToArray(), before);
        Assert.Throws<HarnessException>(() => runLock.Read(layout));
        Assert.Empty(told);

        Left([], DateTime.UtcNow);
        Assert.Contains("it is empty: a power cut", Assert.Throws<HarnessException>(() => runLock.Read(layout)).Message, StringComparison.Ordinal);

        Left(new byte[1559], before);

        if (PowerCuts.Started(factory.FileSystem, layout.LockFile) is null)
        {
            Assert.True(OperatingSystem.IsLinux() && Core.Hosts.WslKernel.Says(PlatformId.Linux, factory.FileSystem));
            Assert.Contains("holds nothing but zeros", Assert.Throws<HarnessException>(() => runLock.Read(layout)).Message, StringComparison.Ordinal);
            return;
        }

        Assert.Empty(runLock.Read(layout));
        await using var held = HeldLock.Of(await runLock.TryAcquireAsync(layout, request, TestContext.Current.CancellationToken));

        Assert.Equal([PowerCuts.Said(layout.LockFile)], told);
        Assert.Equal("sync", Assert.Single(runLock.Read(layout)).Holder.Command);

        // The file beside it alone left so: the lock it stands beside reads, its holder told by its machine's name.
        File.WriteAllBytes(RecordedSystems.FileOf(layout.LockFile), new byte[639]);
        Assert.Throws<HarnessException>(() => runLock.Read(layout));
        File.SetLastWriteTimeUtc(RecordedSystems.FileOf(layout.LockFile), before);
        Assert.Null(Assert.Single(runLock.Read(layout)).Holder.System);

        void Left(byte[] bytes, DateTime written)
        {
            foreach (var file in new[] { layout.LockFile, RecordedSystems.FileOf(layout.LockFile) })
            {
                File.WriteAllBytes(file, bytes);
                File.SetLastWriteTimeUtc(file, written);
            }
        }
    }

    /// <summary>
    /// A deflated file is told to hold a record by what it inflates to: the record it was written of, and none that is another in one place, however far into the file, nor one that begins as it
    /// does and goes on, or ends before it; and a file that does not inflate holds none.
    /// </summary>
    [Fact]
    public void ADeflatedFile_HoldsTheRecordItWasWrittenOf_AndNoOther()
    {
        using var temp = new TempDirectory();
        var fileSystem = new HarnessFactory().FileSystem;
        var file = temp.Combine("held.json.gz");
        string[] names = [.. Enumerable.Range(0, 20_000).Select(at => $"name {at}")];

        JsonStateFile.WriteDeflated(fileSystem, file, names, TestContext.Current.CancellationToken, JsonStateFile.LineOptions);

        Assert.True(Holds([.. names]));
        Assert.False(Holds(["other", .. names.Skip(1)]));
        Assert.False(Holds([.. names.SkipLast(1), "other"]));
        Assert.False(Holds([.. names, "more"]));
        Assert.False(Holds([.. names.SkipLast(1)]));
        Assert.False(Holds([]));

        File.WriteAllText(file, "no deflated text");
        Assert.False(Holds(names));

        // What the file holds after the record is no part of it.
        JsonStateFile.WriteDeflated(fileSystem, file, names, TestContext.Current.CancellationToken, JsonStateFile.LineOptions);
        using (var end = new FileStream(file, FileMode.Append))
        using (var more = new System.IO.Compression.GZipStream(end, System.IO.Compression.CompressionLevel.Optimal))
        {
            more.Write("more"u8);
        }

        Assert.False(Holds(names));

        bool Holds(string[] record) => JsonStateFile.HoldsDeflated(fileSystem, file, record, JsonStateFile.LineOptions);
    }

    /// <summary>
    /// A whole write through a helper over it - a text, a record, a record's lines - hands on its caller's stop: stopped
    /// while its put in place waits on a holder (<see cref="StoppedWhileHeld"/>), it ends as asked, the file it was to write
    /// not made - never a wait its caller cannot end. Red where a helper hands the write no stop (WholeFiles.WriteAllTextAtomic,
    /// JsonStateFile.Write, JsonStateFile.WriteLines).
    /// </summary>
    /// <param name="helper">The helper written through: <c>text</c>, <c>record</c> or <c>lines</c>.</param>
    [Theory]
    [InlineData("text")]
    [InlineData("record")]
    [InlineData("lines")]
    public void AWholeWriteThroughAHelper_HandsOnItsCallersStop(string helper)
    {
        using var temp = new TempDirectory();
        var path = temp.Combine("record.json");
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var files = new StoppedWhileHeld(new HarnessFactory().FileSystem, nameof(IFileSystem.WriteAtomic), stop);
        Action write = helper switch
        {
            "text" => () => files.WriteAllTextAtomic(path, "the text\n", stop.Token),
            "record" => () => JsonStateFile.Write(files, path, new Named(["a record"], 1), stop.Token),
            _ => () => JsonStateFile.WriteLines(files, path, lines => lines.Write(new Named(["a line"], 1)), stop.Token),
        };

        var ended = Record.Exception(write);

        Assert.IsAssignableFrom<OperationCanceledException>(ended);
        Assert.Equal((path, true, false), (files.Held, files.Stopped, File.Exists(path)));
    }

    /// <summary>
    /// The records the tool keeps by a state file's rules, each file's own, and each line's of a log - those of every part of
    /// the core (<see cref="CoreParts.All"/>), each record a resolver keeps among them (<see cref="RunRecordShapeTests.RecordsResolversKeep"/>).
    /// </summary>
    private static readonly IReadOnlyList<Type> Kept =
    [
        typeof(AgentEvent), typeof(AgentRecord), typeof(AgentRunResult), typeof(AppliedRowsRecord), typeof(BuiltFromTable), typeof(ChildSessionRecord),
        typeof(CodebaseWorkingSet), typeof(CodeGraphManifest), typeof(CodeGraphStoredExtract), typeof(CodeGraphSyncLine), typeof(CodeGraphView), typeof(DispatchRecord),
        typeof(FlowAffectedTestsFile), typeof(FlowClosureLedgerFile), typeof(FlowEvent), typeof(FlowFile), typeof(FlowFoldRecord), typeof(FlowFoldWrite), typeof(FlowInboxFile),
        typeof(FlowOwnChanges), typeof(FlowProof), typeof(FlowQuestionsFile), typeof(FlowStepRecord), typeof(FlowStepsLine), typeof(FlowStopFile), typeof(FlowUpdatesChange),
        typeof(FlowUpdatesFile), typeof(GitWorkRecordFile), typeof(GraphStepLine), typeof(HoldAwakeState), typeof(LogOwner), typeof(NotedArm), typeof(NotedVerified),
        typeof(OrchestratorRecord), typeof(RunOwner), typeof(RunSegmentRecord), typeof(RunStopRequest), typeof(RunStopTaken), typeof(SeedRecord), typeof(SideTaskRecord),
        typeof(UnitHistory), typeof(WebSearchRunLine), typeof(WorkflowCacheEntry), typeof(WorkflowCacheResolution), typeof(WorkflowStatus),
        .. RunRecordShapeTests.RecordsResolversKeep(),
        .. CoreParts.All.SelectMany(part => part.GetTypes()).Where(type => type is { IsClass: true, IsAbstract: false }
            && type.GetInterfaces().Any(held => held.IsGenericType && held.GetGenericTypeDefinition() == typeof(ILoggedLine<>))),
    ];

    /// <summary>
    /// A member a type declares and never writes - made of its others, or kept beside the record - is no member of what is
    /// read: a file or an answer naming it is refused as one naming any member no type declares is, by every reader that
    /// refuses those, never read with the value dropped unsaid - an earlier release refuses that file, and what it says is
    /// not what is kept. Red where a reader leaves such a member in what it knows of a type (IgnoredMembers.Remove).
    /// </summary>
    /// <param name="reader">Whose options read it.</param>
    [Theory]
    [InlineData("a state file")]
    [InlineData("a log's line")]
    [InlineData("the configuration")]
    [InlineData("a host agent's request")]
    [InlineData("a sync's answer")]
    [InlineData("a copy's marker")]
    public void AMemberNeverWritten_IsRefusedWhereAFileNamesIt(string reader)
    {
        var options = reader switch
        {
            "a state file" => JsonStateFile.Options,
            "a log's line" => JsonStateFile.LineOptions,
            "the configuration" => DssHarness.Core.Configuration.JsonConfigOptions.Default,
            "a host agent's request" => DssHarness.Core.Hosts.HostAgentProtocol.JsonOptions,
            "a sync's answer" => DssHarness.Core.Sync.SyncServe.JsonOptions,
            _ => DssHarness.Core.Sync.LocalSyncTransport.MarkerOptions,
        };
        var written = JsonSerializer.Serialize(new KeptBeside { Name = "one", Beside = "two", Said = "four" }, options);
        var read = JsonSerializer.Deserialize<KeptBeside>(written, options)!;

        Assert.DoesNotContain("two", written, StringComparison.Ordinal);

        // One left out only where it is null is written, and read.
        Assert.Equal(("one", "four"), (read.Name, read.Said));

        foreach (var member in new[] { nameof(KeptBeside.Beside), nameof(KeptBeside.Nowhere) })
        {
            var named = options.PropertyNamingPolicy?.ConvertName(member) ?? member;

            Assert.Contains(
                $"'{named}'",
                Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<KeptBeside>(written.Insert(written.IndexOf('{') + 1, $"\"{named}\": \"three\","), options)).Message,
                StringComparison.Ordinal);
        }
    }

    /// <summary>A record that keeps one of its members beside it, and makes another of those it holds.</summary>
    private sealed record KeptBeside
    {
        public string? Name { get; init; }

        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public string? Said { get; init; }

        [System.Text.Json.Serialization.JsonIgnore]
        public string? Beside { get; init; }

        [System.Text.Json.Serialization.JsonIgnore]
        public string Nowhere => $"{Name} made";
    }

    /// <summary>
    /// No member that may be null is needed by the read of a record: the rules leave each that is null out as it is written,
    /// so one needed would be a record the tool wrote and refuses to read - at any level of any record the tool keeps. Red
    /// where one is needed, naming the record and the member.
    /// </summary>
    [Fact]
    public void AMemberThatMayBeNull_LeftOutWhereItIs_IsNeededByNoRead()
    {
        var waiting = new Stack<Type>(Kept);
        var seen = new HashSet<Type>();
        var needed = new List<string>();

        while (waiting.TryPop(out var type))
        {
            if (!seen.Add(type))
            {
                continue;
            }

            foreach (var held in type.IsArray ? [type.GetElementType()!] : type.GetGenericArguments())
            {
                waiting.Push(held);
            }

            // A record of any part of the core is the core's own (CoreParts.All): the C# part's records are held to the rule too.
            if (!CoreParts.All.Contains(type.Assembly))
            {
                continue;
            }

            var read = JsonStateFile.Options.GetTypeInfo(type);

            foreach (var derived in read.PolymorphismOptions?.DerivedTypes ?? [])
            {
                waiting.Push(derived.DerivedType);
            }

            foreach (var member in read.Properties.Where(member => member.Get is not null))
            {
                waiting.Push(member.PropertyType);

                if (member is { IsRequired: true, IsSetNullable: true })
                {
                    needed.Add($"{type.Name}.{member.Name}");
                }
            }
        }

        Assert.Contains(typeof(FlowInstanceLink), seen);
        Assert.Contains(typeof(GitWorkRecord), seen);
        Assert.Contains(typeof(DssHarness.Core.Codebase.Languages.CSharpIndexedBind), seen);
        Assert.Contains(typeof(DssHarness.Core.Codebase.Languages.CSharpIndexedUnits), seen);
        Assert.Empty(needed);
    }

    /// <summary>A file that does not read as the record is refused as JSON that does not, and one that holds null reads as null.</summary>
    [Fact]
    public void AFileThatIsNotTheRecord_IsRefused_AndNullReadsAsNull()
    {
        using var temp = new TempDirectory();
        var fileSystem = new HarnessFactory().FileSystem;

        Assert.ThrowsAny<JsonException>(() => JsonStateFile.Read<Named>(fileSystem, temp.WriteFile("empty.json", "")));
        Assert.Throws<JsonException>(() => JsonStateFile.Read<Named>(fileSystem, temp.WriteFile("other.json", "{\"names\":[],\"count\":1,\"more\":2}\n")));
        Assert.Null(JsonStateFile.Read<Named>(fileSystem, temp.WriteFile("null.json", "null\n")));
    }

    /// <summary>
    /// A large record is serialized onto the disk and parsed off it a little at a time: neither costs the text it is held
    /// as on the disk - twice its size as a string - nor a buffer of all its bytes.
    /// </summary>
    [Fact]
    public void ALargeRecord_IsNeverHeldAsOneText_WrittenOrRead()
    {
        using var temp = new TempDirectory();
        var fileSystem = new HarnessFactory().FileSystem;
        var path = temp.Combine("large.json");
        var record = new Flags([.. Enumerable.Repeat(false, 1 << 20)]);
        JsonStateFile.Write(fileSystem, temp.Combine("warm.json"), new Flags([true]), TestContext.Current.CancellationToken);
        _ = JsonStateFile.Read<Flags>(fileSystem, temp.Combine("warm.json"));

        var before = GC.GetAllocatedBytesForCurrentThread();
        JsonStateFile.Write(fileSystem, path, record, TestContext.Current.CancellationToken);
        var written = GC.GetAllocatedBytesForCurrentThread() - before;

        before = GC.GetAllocatedBytesForCurrentThread();
        var read = JsonStateFile.Read<Flags>(fileSystem, path);
        var parsed = GC.GetAllocatedBytesForCurrentThread() - before;

        var length = new FileInfo(path).Length;
        Assert.Equal(record.Values.Count, read!.Values.Count);
        Assert.True(written < length / 4, $"writing a record of {length:N0} bytes allocated {written:N0}");
        Assert.True(parsed < length / 2, $"reading a record of {length:N0} bytes allocated {parsed:N0}");
    }

    /// <summary>
    /// A file of lines is read a line at a time: the first is in hand before the rest of the file is read, so a disk that
    /// fails past the first lines fails the reading of a later one, never of the first.
    /// </summary>
    [Fact]
    public void AFileOfLines_IsReadALineAtATime()
    {
        using var temp = new TempDirectory();
        var path = temp.Combine("lines.jsonl");
        var harness = new HarnessFactory();
        JsonStateFile.WriteLines(harness.FileSystem, path, lines =>
        {
            foreach (var at in Enumerable.Range(0, 20_000))
            {
                lines.Write(new Named([$"line {at}"], at));
            }
        }, TestContext.Current.CancellationToken);
        var read = new List<Named>();

        var failed = Assert.Throws<IOException>(() => JsonStateFile.ReadLines<object>(new FailsPast(harness.FileSystem, 64 << 10), path, lines =>
        {
            while (true)
            {
                read.Add(lines.Next<Named>("a line"));
            }
        }));

        Assert.Equal(FailsPast.Why, failed.Message);
        Assert.InRange(read.Count, 1, 19_999);
        Assert.Equal(["line 0"], read[0].Names);
    }

    /// <summary>
    /// A line of a file of lines its record's own reading refuses - a list's null item, whose place the serializer does not
    /// say in its words - is refused by its number with where in it (<see cref="JsonStateFile.Placed"/>), as a whole
    /// record's refusal says it.
    /// </summary>
    [Fact]
    public void ALineOfAFileOfLinesItsRecordsReadingRefuses_IsRefusedByItsNumber_SayingWhereInIt()
    {
        using var temp = new TempDirectory();
        var fileSystem = new HarnessFactory().FileSystem;
        var path = temp.WriteFile("lines.jsonl", "{\"names\":[\"a\"],\"count\":1}\n{\"names\":[\"a\",null],\"count\":2}\n");

        var refused = Assert.Throws<JsonException>(() => JsonStateFile.ReadLines(fileSystem, path, lines => (lines.Next<Named>("the first"), lines.Next<Named>("the second"))));

        Assert.Equal("line 2, the second, does not read: Item 1 of a list is null; a list in this file cannot contain null, at $.names[1]", refused.Message);
    }

    /// <summary>
    /// A line of a log its record's own reading refuses - a list's null item, whose place the serializer does not say in its
    /// words - is refused by its number with where in it (<see cref="JsonStateFile.Placed"/>), as a whole record's refusal
    /// says it.
    /// </summary>
    [Fact]
    public void ALineOfALogItsRecordsReadingRefuses_IsRefusedByItsNumber_SayingWhereInIt()
    {
        using var temp = new TempDirectory();
        var fileSystem = new HarnessFactory().FileSystem;
        var path = temp.WriteFile("log.jsonl", "{\"names\":[\"a\"],\"count\":1}\n{\"names\":[\"a\",null],\"count\":2}\n");

        var refused = Assert.Throws<InvalidDataException>(() => JsonStateFile.ReadLog<Named>(
            fileSystem,
            path,
            (_, _) => null,
            (line, why) => new InvalidDataException(string.Create(CultureInfo.InvariantCulture, $"line {line}: {why}"))));

        Assert.Equal("line 2: Item 1 of a list is null; a list in this file cannot contain null, at $.names[1]", refused.Message);
    }

    /// <summary>How deep the deep value a state file and a file of lines hold nests: objects in objects, a number at the bottom.</summary>
    private const int Deep = 10_000;

    /// <summary>
    /// A value ten thousand deep is written to a state file and read back whole, and so is it as a line of a file of
    /// lines: the depth a state holds is its own, never a reader's default. Written and read in a child on a small stack,
    /// so a reading that recursed would end that child, never this run.
    /// </summary>
    [Fact]
    public async Task JsonStateAndLinesTenThousandDeep_AreRead()
    {
        var answer = await ChildRun.MethodAsync(typeof(JsonStateFileTests), nameof(ReadDeep), TestContext.Current.CancellationToken);

        Assert.Equal(new ChildRunAnswer(0, "state: 10001 places, 10000 deep\nlines: 10001 places, 10000 deep\n", string.Empty), answer);
    }

    /// <summary><see cref="JsonStateAndLinesTenThousandDeep_AreRead"/>'s child.</summary>
    private static string ReadDeep() => SmallStack.Run(() =>
    {
        using var temp = new TempDirectory();
        var fileSystem = new HarnessFactory().FileSystem;
        var deep = JsonDepth.ParseNode(string.Concat(Enumerable.Repeat("""{"a":""", Deep)) + "0" + new string('}', Deep))!;
        var state = temp.Combine("state.json");
        var lines = temp.Combine("lines.jsonl");

        JsonStateFile.Write(fileSystem, state, deep, TestContext.Current.CancellationToken);
        JsonStateFile.WriteLines(fileSystem, lines, writer => writer.Write(deep), TestContext.Current.CancellationToken);

        var read = JsonStateFile.Read<System.Text.Json.Nodes.JsonNode>(fileSystem, state);
        var line = JsonStateFile.ReadLines(fileSystem, lines, reader => reader.Next<System.Text.Json.Nodes.JsonNode>("the deep value"));

        static string Said(System.Text.Json.Nodes.JsonNode? value)
        {
            var places = JsonWalk.Descendants(value).ToList();
            return $"{places.Count} places, {places.Max(place => place.Place.Depth)} deep";
        }

        return $"state: {Said(read)}\nlines: {Said(line)}\n";
    });

    private sealed record Named(IReadOnlyList<string> Names, int Count);

    /// <summary>The real file system, whose reads fail once <paramref name="bytes"/> of a file are read, as a disk that went away does.</summary>
    private sealed class FailsPast(IFileSystem inner, long bytes) : PassThroughFileSystem(inner)
    {
        /// <summary>What the disk says.</summary>
        public const string Why = "the disk went away.";

        public override Stream OpenRead(string path) => new Failing(base.OpenRead(path), bytes);

        /// <summary>A stream that fails once it has given <paramref name="bytes"/>.</summary>
        private sealed class Failing(Stream inner, long bytes) : Stream
        {
            private long _given;

            public override bool CanRead => true;

            public override bool CanSeek => false;

            public override bool CanWrite => false;

            public override long Length => throw new NotSupportedException();

            public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

            public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

            public override int Read(Span<byte> buffer)
            {
                if (_given >= bytes)
                {
                    throw new IOException(Why);
                }

                var read = inner.Read(buffer[..(int)Math.Min(buffer.Length, bytes - _given)]);
                _given += read;
                return read;
            }

            public override void Flush()
            {
            }

            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

            public override void SetLength(long value) => throw new NotSupportedException();

            public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

            protected override void Dispose(bool disposing)
            {
                if (disposing)
                {
                    inner.Dispose();
                }

                base.Dispose(disposing);
            }
        }
    }

    private sealed record Flags(IReadOnlyList<bool> Values);
}
