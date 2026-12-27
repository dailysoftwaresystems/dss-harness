using System.IO.Compression;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using DssHarness.Core.Application;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Runners;
using DssHarness.Core.Secrets;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace DssHarness.Tests;

/// <summary>
/// A command's output logs (<see cref="FlowOutputLogs"/>): one zip holding the run's whole directory, its folders kept,
/// the configuration and the manifest - every link, key store, dotenv file, the run's temp, the graph's caches and each
/// agent's worktree left out and named with why, no secret value anywhere in it - rewritten whole through a file beside
/// it; and the lifecycle every command shares writing it at every end, a refusal before any run and a crash among them,
/// named in the text and in the document, refusing a path it cannot be written at before anything runs.
/// </summary>
public sealed class FlowOutputLogsTests
{
    /// <summary>A workflow that pauses on its first step, q1, and has one more after it.</summary>
    internal const string Paused = """
        name: flow
        steps:
          - name: ask
            type: pause
            question: go on?
            options: [stay, go]
          - name: after
            type: orient
            dependsOn: [ask]
        """;

    /// <summary>A workflow that pauses on q1 while its other branch runs a step a test holds, slow.</summary>
    private const string Holding = """
        name: flow
        steps:
          - name: holding
            type: pause
            question: what now?
            options: [stay, go]
          - name: after
            type: orient
            dependsOn: [holding]
          - name: warm
            type: orient
          - name: slow
            type: orient
            dependsOn: [warm]
        """;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// The run's whole directory is in the zip under run/, every file as it is on disk and a folder that holds nothing as
    /// one of its own, then the configuration, and the manifest last, listing every entry with its size.
    /// </summary>
    [Fact]
    public async Task TheZip_HoldsTheRunsWholeDirectory_ItsFoldersKept_ThenTheConfiguration_AndTheManifestLast()
    {
        using var scene = await PausedAsync();
        using var outside = new TempDirectory();
        Write(scene.Run, "notes/deep/er/x.txt", "deep\n");
        Directory.CreateDirectory(Path.Combine(scene.Run.Directory, "notes", "empty"));
        var zip = outside.Combine("logs.zip");

        await WriteAsync(Logs(scene.Harness), scene, zip);

        var entries = Entries(zip);
        var files = Directory.EnumerateFiles(scene.Run.Directory, "*", SearchOption.AllDirectories)
            .Select(file => Relative(scene.Run, file))
            .Where(relative => !relative.StartsWith($"{HarnessLayout.OrchestratorTempDirectoryName}/", StringComparison.Ordinal))
            .ToList();
        var folders = Directory.EnumerateDirectories(scene.Run.Directory, "*", SearchOption.AllDirectories)
            .Where(folder => !Directory.EnumerateFileSystemEntries(folder).Any())
            .Select(folder => Relative(scene.Run, folder) + "/")
            .Where(relative => !relative.StartsWith($"{HarnessLayout.OrchestratorTempDirectoryName}/", StringComparison.Ordinal))
            .ToList();

        Assert.Contains("notes/empty/", folders);
        Assert.Equal(
            [.. files.Concat(folders).Select(relative => $"{FlowOutputLogs.RunFolder}/{relative}").Order(StringComparer.Ordinal)],
            [.. entries.Take(entries.Count - 2).Select(entry => entry.Name).Order(StringComparer.Ordinal)]);
        Assert.Equal([FlowOutputLogs.ConfigName, FlowOutputLogs.ManifestName], entries.TakeLast(2).Select(entry => entry.Name));

        foreach (var relative in files)
        {
            Assert.Equal(File.ReadAllBytes(Path.Combine(scene.Run.Directory, relative)), entries.Single(entry => entry.Name == $"{FlowOutputLogs.RunFolder}/{relative}").Bytes);
        }

        var config = Path.Combine(scene.Layout.MainHarnessDirectory, HarnessLayout.ConfigFileName);
        Assert.Equal(File.ReadAllBytes(config), entries.Single(entry => entry.Name == FlowOutputLogs.ConfigName).Bytes);

        var manifest = Manifest(zip);
        Assert.Equal(config, manifest["config"]!.GetValue<string>());
        Assert.Equal(
            new JsonArray([.. entries.SkipLast(1).Select(entry => (JsonNode)new JsonObject { ["path"] = entry.Name, ["size"] = entry.Bytes.Length })]).ToJsonString(),
            manifest["entries"]!.ToJsonString());
        Assert.True(Directory.Exists(Path.Combine(scene.Run.Directory, HarnessLayout.OrchestratorTempDirectoryName)));
        Assert.Equal(TempLeftOut().ToJsonString(), manifest["leftOut"]!.ToJsonString());
    }

    /// <summary>
    /// A Claude Code launch's own temp in a call's directory - a reporter's under <c>asks/&lt;stamp&gt;/</c>, an analyst's under
    /// <c>analysis/&lt;stamp&gt;/</c> - is left out whole, as the run's temp is, each named with why and none of it in the zip,
    /// though a session's mask stands: bytes the launch wrote itself, never through the mask. What else the call keeps is
    /// zipped. Red where the launch's temp is a place the zip walks (FlowOutputLogs.LeftOutBecause,
    /// OrchestratorLayout.IsLaunchTemp).
    /// </summary>
    [Fact]
    public async Task ACallsClaudeCodeTemp_IsLeftOutWholeAsTheRunsTempIs_NoneOfItInTheZip()
    {
        using var scene = await PausedAsync();
        using var outside = new TempDirectory();
        var asked = $"{OrchestratorLayout.AsksDirectoryName}/20260101T000000Z-10000";
        var reporter = $"{asked}/{DssHarness.Core.Agents.Isolation.AgentIsolation.ClaudeCodeTempDirectory}";
        var analyst = $"{OrchestratorLayout.AnalysisDirectoryName}/20260101T000000Z-10000/{DssHarness.Core.Agents.Isolation.AgentIsolation.ClaudeCodeTempDirectory}";
        Write(scene.Run, $"{reporter}/left.txt", "temp\n");
        Write(scene.Run, $"{analyst}/deeper/left.txt", "temp\n");
        Write(scene.Run, $"{asked}/facts.md", "facts\n");
        var zip = outside.Combine("logs.zip");

        await WriteAsync(Logs(scene.Harness), scene, zip);

        var names = Entries(zip).Select(entry => entry.Name).ToList();
        var leftOut = Manifest(zip)["leftOut"]!.AsArray().Select(left => (left!["path"]!.GetValue<string>(), left["why"]!.GetValue<string>())).ToList();

        Assert.Equal(
            [($"run/{analyst}", FlowOutputLogs.LaunchTempWhy), ($"run/{reporter}", FlowOutputLogs.LaunchTempWhy), ("run/temp", FlowOutputLogs.TempWhy)],
            leftOut);
        Assert.DoesNotContain(names, name => name.Contains(DssHarness.Core.Agents.Isolation.AgentIsolation.ClaudeCodeTempDirectory, StringComparison.Ordinal));
        Assert.Contains($"run/{asked}/facts.md", names);
    }

    /// <summary>
    /// Left out, each named with why and none of it in the zip: every link or junction, never followed; every key store and
    /// dotenv file at any depth, a directory of one whole, in any case, and each copy the run keeps of one by its digest -
    /// one an agent was handed, or a side of one an agent changed itself; each such side no record that reads names; the
    /// run's temp; the graph's caches - its map and its sync kept - and each agent's worktree, outside the run. A folder
    /// all of whose entries are left out is kept as one that holds nothing.
    /// </summary>
    [Fact]
    public async Task WhatIsLeftOut_IsNamedWithWhy_AndNoneOfItIsInTheZip_NoLinkFollowed()
    {
        using var scene = await PausedAsync();
        using var outside = new TempDirectory();
        outside.WriteFile("elsewhere/outside.txt", "from outside the run\n");

        Write(scene.Run, ".env", "A=1\n");
        Write(scene.Run, "notes/.env.local", "A=1\n");
        Write(scene.Run, "notes/.key", "key\n");
        Write(scene.Run, "notes/.secrets/token", "token\n");
        Write(scene.Run, "notes/Local.ENV", "A=1\n");
        Write(scene.Run, "notes/keys.env", "A=1\n");
        Write(scene.Run, "notes/kept.txt", "kept\n");
        Write(scene.Run, "notes/only-keys/.env", "A=1\n");
        TestLinks.DirectoryLink(Path.Combine(scene.Run.Directory, "notes", "out"), outside.Combine("elsewhere"));
        Write(scene.Run, $"{HarnessLayout.OrchestratorTempDirectoryName}/left.txt", "temp\n");

        foreach (var cache in FlowOutputLogs.GraphCaches)
        {
            Write(scene.Run, cache.Contains('.', StringComparison.Ordinal) ? $"graph/{cache}" : $"graph/{cache}/one.json", "{}\n");
        }

        Write(scene.Run, "graph/map.md", "# map\n");
        Write(scene.Run, "graph/sync.jsonl", "{}\n");

        var handedKey = Digest("SECRET=1\n");
        var handedFile = Digest("a\n");
        var agent = new AgentRecord
        {
            Kind = AgentRecord.KindName,
            Name = "a1",
            Orchestrator = scene.Run.Name,
            Model = "m",
            CreatedAt = DateTimeOffset.UnixEpoch,
            State = AgentStates.Live,
            Worktree = $"{scene.Run.Name}/a1",
            Tree = AgentRecord.TreeRepository,
            WorktreesRoot = ".harness-config/worktrees",
        };
        scene.Harness.OrchestrationStore.WriteAgent(scene.Run, agent);
        scene.Harness.OrchestrationStore.WriteSeed(
            scene.Run,
            "a1",
            new SeedRecord { SeededAt = DateTimeOffset.UnixEpoch, Empty = false, Paths = new() { ["config/.env.local"] = handedKey, ["src/a.txt"] = handedFile } });
        Directory.CreateDirectory(scene.Run.SharedDirectory("a1"));
        File.WriteAllText(scene.Run.SharedFile("a1", handedKey), "SECRET=1\n");
        File.WriteAllText(scene.Run.SharedFile("a1", handedFile), "a\n");

        // What its agents changed themselves: a dotenv file and another that one fold names, one a refresh does, one of a
        // fold whose record does not read, and one of a fold a crash left without its entry.
        string Kept(string text)
        {
            Write(scene.Run, $"changes/contents/{Digest(text)}", text);
            return Digest(text);
        }

        static FlowFoldEntry Told(string id)
            => new(id, "fold", 1, "fold", "a1", FlowFoldEntry.Intended, DateTimeOffset.UnixEpoch, [], [], RecordsWrite: true, Told: true);

        var changedKey = Kept("SECRET=2\n");
        var changedFile = Kept("b\n");
        var refreshedFile = Kept("c\n");
        var unread = Kept("d\n");
        var ofNoEntry = Kept("e\n");
        scene.Harness.OrchestrationStore.WriteOwnChanges(
            scene.Run,
            "f1",
            FlowOwnChanges.None with { Sides = [new("config/.env.local", null, new(changedKey)), new("src/b.txt", new(changedFile), null)] }, OrchestrationKit.Spelt);
        scene.Harness.OrchestrationStore.WriteOwnChanges(scene.Run, "f3", FlowOwnChanges.None with { Sides = [new("src/e.txt", null, new(ofNoEntry))] }, OrchestrationKit.Spelt);
        scene.Harness.OrchestrationStore.WriteOwnChanges(scene.Run, "m1", FlowOwnChanges.None with { Sides = [new("src/c.txt", null, new(refreshedFile))] }, OrchestrationKit.Spelt);
        Write(scene.Run, "changes/f2.json", "{\n");
        _ = scene.Harness.OrchestrationStore.UpdateFolds(
            scene.Run,
            _ => new FlowFoldChange(Folds: [Told("f1"), Told("f2")], Moves: [new("m1", "take", "a1", DateTimeOffset.UnixEpoch, After: "f2", ["src/c.txt"], Told: true)]));
        var zip = outside.Combine("logs.zip");

        await WriteAsync(Logs(scene.Harness), scene, zip);

        var names = Entries(zip).Select(entry => entry.Name).ToList();
        var leftOut = Manifest(zip)["leftOut"]!.AsArray().Select(left => (left!["path"]!.GetValue<string>(), left["why"]!.GetValue<string>())).ToList();

        Assert.Equal(
            [
                (agent.WorktreePath(scene.Layout)!, "the worktree of agent 'a1', outside the run: the tree it worked in, which git holds; its records and its steps' records say what it did there"),
                ("run/.env", FlowOutputLogs.KeyStoreWhy),
                ($"run/agents/a1/shared/{handedKey}", FlowOutputLogs.KeyStoreWhy),
                .. new[] { (changedKey, FlowOutputLogs.KeyStoreWhy), (unread, FlowOutputLogs.UnnamedWhy), (ofNoEntry, FlowOutputLogs.UnnamedWhy) }
                    .OrderBy(left => left.Item1, StringComparer.Ordinal)
                    .Select(left => ($"run/changes/contents/{left.Item1}", left.Item2)),
                ("run/graph/extracts", FlowOutputLogs.GraphCacheWhy),
                ($"run/graph/{OrchestratorLayout.GraphExtractsUnreadDirectoryName}", FlowOutputLogs.GraphCacheWhy),
                ("run/graph/graph.journal.jsonl", FlowOutputLogs.GraphCacheWhy),
                ("run/graph/graph.json", FlowOutputLogs.GraphCacheWhy),
                ("run/graph/lookups", FlowOutputLogs.GraphCacheWhy),
                ("run/graph/resolved", FlowOutputLogs.GraphCacheWhy),
                ("run/graph/symbols.journal.jsonl", FlowOutputLogs.GraphCacheWhy),
                ("run/graph/symbols.jsonl", FlowOutputLogs.GraphCacheWhy),
                ("run/graph/views", FlowOutputLogs.GraphCacheWhy),
                ("run/graph/views.journal.jsonl", FlowOutputLogs.GraphCacheWhy),
                ("run/graph/views.json", FlowOutputLogs.GraphCacheWhy),
                ("run/notes/.env.local", FlowOutputLogs.KeyStoreWhy),
                ("run/notes/.key", FlowOutputLogs.KeyStoreWhy),
                ("run/notes/.secrets", FlowOutputLogs.KeyStoreWhy),
                ("run/notes/Local.ENV", FlowOutputLogs.KeyStoreWhy),
                ("run/notes/keys.env", FlowOutputLogs.KeyStoreWhy),
                ("run/notes/only-keys/.env", FlowOutputLogs.KeyStoreWhy),
                ("run/notes/out", FlowOutputLogs.LinkWhy),
                ("run/temp", FlowOutputLogs.TempWhy),
            ],
            leftOut);
        Assert.DoesNotContain(names, name => leftOut.Any(left => name == left.Item1 || name.StartsWith(left.Item1 + "/", StringComparison.Ordinal)));
        Assert.DoesNotContain(names, name => name.Contains("outside.txt", StringComparison.Ordinal));
        Assert.Contains("run/notes/kept.txt", names);
        Assert.Contains("run/notes/only-keys/", names);
        Assert.Contains("run/graph/map.md", names);
        Assert.Contains("run/graph/sync.jsonl", names);
        Assert.Contains($"run/agents/a1/shared/{handedFile}", names);
        Assert.Contains($"run/changes/contents/{changedFile}", names);
        Assert.Contains($"run/changes/contents/{refreshedFile}", names);
        Assert.Contains("run/changes/f1.json", names);
        Assert.Contains("run/changes/f2.json", names);
        Assert.Contains("run/agents/a1/agent.json", names);
    }

    /// <summary>
    /// A copy an agent was handed is kept only where a seed of it that reads names it: every copy of an agent whose seed
    /// does not read is left out, each named with the seed's own failure; a copy of an agent with no seed, or one its seed
    /// does not name, is left out as no seed's - never a key store's bytes taken into the zip because nothing said they
    /// were one.
    /// </summary>
    [Fact]
    public async Task ACopyAnAgentWasHanded_IsKeptOnlyWhereASeedOfItThatReadsNamesIt()
    {
        using var scene = await PausedAsync();
        using var outside = new TempDirectory();
        var store = scene.Harness.OrchestrationStore;
        var named = Digest("a\n");
        var unnamed = Digest("SECRET=0\n");
        var unread = Digest("SECRET=1\n");
        var unseeded = Digest("SECRET=2\n");

        store.WriteSeed(scene.Run, "a1", new SeedRecord { SeededAt = DateTimeOffset.UnixEpoch, Empty = false, Paths = new() { ["src/a.txt"] = named } });
        Write(scene.Run, $"agents/a1/shared/{named}", "a\n");
        Write(scene.Run, $"agents/a1/shared/{unnamed}", "SECRET=0\n");
        Write(scene.Run, $"agents/a2/{OrchestratorLayout.SeedFileName}", "{\n");
        Write(scene.Run, $"agents/a2/shared/{unread}", "SECRET=1\n");
        Write(scene.Run, $"agents/a3/shared/{unseeded}", "SECRET=2\n");
        var refused = Assert.Throws<HarnessException>(() => store.ReadSeed(scene.Run, "a2"));
        var zip = outside.Combine("logs.zip");

        await WriteAsync(Logs(scene.Harness), scene, zip);

        var names = Entries(zip).Select(entry => entry.Name).ToList();
        var leftOut = Manifest(zip)["leftOut"]!.AsArray().Select(left => (left!["path"]!.GetValue<string>(), left["why"]!.GetValue<string>())).ToList();

        Assert.Equal(
            [
                ($"run/agents/a1/shared/{unnamed}", FlowOutputLogs.UnseededWhy),
                (
                    $"run/agents/a2/shared/{unread}",
                    $"a copy agent 'a2' was handed, whose seed '{scene.Run.SeedFile("a2")}' does not read, so whether it is of a key store or a dotenv file cannot be told: {refused.Message.TrimEnd('.')}"
                ),
                ($"run/agents/a3/shared/{unseeded}", FlowOutputLogs.UnseededWhy),
            ],
            leftOut.Where(left => left.Item1.StartsWith("run/agents/", StringComparison.Ordinal)));
        Assert.Equal([$"run/agents/a1/shared/{named}"], names.Where(name => name.Contains("/shared/", StringComparison.Ordinal) && !name.EndsWith('/')));
    }

    /// <summary>
    /// A link put at an agent's place once the run's agents are listed, as its seed is read, leaves that agent's copies out,
    /// each said with the link's refusal, and the zip is written whole beside. Red where the agent's place is asked again
    /// apart from the read of its seed (FlowOutputLogs.CopiesOf), whose refusal ends the whole zip.
    /// </summary>
    [Fact]
    public async Task ALinkPutAtAnAgentsPlace_AsItsSeedIsRead_LeavesItsCopiesOut_TheZipWritten()
    {
        using var scene = await PausedAsync();
        using var outside = new TempDirectory();
        var named = Digest("a\n");
        scene.Harness.OrchestrationStore.WriteSeed(scene.Run, "a1", new SeedRecord { SeededAt = DateTimeOffset.UnixEpoch, Empty = false, Paths = new() { ["src/a.txt"] = named } });
        Write(scene.Run, $"agents/a1/shared/{named}", "a\n");
        var link = scene.Run.AgentDirectory("a1");

        // The look right before its seed is first opened is the ask that read makes.
        var counting = new LinkForOneLook(scene.Harness.FileSystem, link, scene.Run.SeedFile("a1"));
        await WriteAsync(Logs(scene.Harness, counting, store: new OrchestrationStore(counting, scene.Harness.Output)), scene, outside.Combine("counted.zip"));
        Assert.NotNull(counting.AtFirstOpening);

        var files = new LinkForOneLook(scene.Harness.FileSystem, link, scene.Run.SeedFile("a1")) { At = counting.AtFirstOpening };
        var zip = outside.Combine("logs.zip");
        await WriteAsync(Logs(scene.Harness, files, store: new OrchestrationStore(files, scene.Harness.Output)), scene, zip);

        Assert.Contains($"run/agents/a1/shared/{named}", Entries(outside.Combine("counted.zip")).Select(entry => entry.Name));
        Assert.DoesNotContain($"run/agents/a1/shared/{named}", Entries(zip).Select(entry => entry.Name));
        Assert.Equal(
            $"a copy agent 'a1' was handed, whose seed '{scene.Run.SeedFile("a1")}' does not read, so whether it is of a key store or a dotenv file cannot be told: "
                + $"No agent of 'r1' is reached through a link: '{link}' is a link to '{link}{LinkOnceArmed.EndSuffix}'. Nothing was read, written or run through it; "
                + "remove the link, or put the agent's directory back in its place",
            Assert.Single(Manifest(zip)["leftOut"]!.AsArray(), left => left!["path"]!.GetValue<string>() == $"run/agents/a1/shared/{named}")!["why"]!.GetValue<string>());
    }

    /// <summary>
    /// On Linux a name may be any bytes. An entry of the run's directory whose name is no UTF-8 is no entry the zip can
    /// have, as a zip names its entries in text: it is left out, named by its bytes escaped (<c>caf\xE9.txt</c>) and with
    /// why, in the manifest's list of what was left out - beside a file named in UTF-8 in the same folder, which is kept as
    /// any is - and never asked for by what it reads as, which is no name the system takes. macOS keeps no such name; on
    /// Windows every name is text.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public async Task OnLinux_AnEntryNamedByBytesThatAreNoUtf8_IsLeftOutOfTheZip_SaidByItsBytesEscaped()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Only Linux keeps a name that is no UTF-8, as macOS's keeps none; on Windows every name is text.");

        using var scene = await PausedAsync();
        using var outside = new TempDirectory();
        byte[] odd = [.. Encoding.UTF8.GetBytes(scene.Run.Directory), (byte)'/', .. "notes"u8.ToArray(), (byte)'/', 0x63, 0x61, 0x66, 0xE9, 0x2E, 0x74, 0x78, 0x74];

        Write(scene.Run, "notes/kept.txt", "kept\n");
        Assert.SkipUnless(TestLinks.FileByBytes(odd, "odd\n"u8.ToArray()), "This file system keeps no name that is no UTF-8, as macOS's keeps none.");

        var zip = outside.Combine("logs.zip");

        try
        {
            await WriteAsync(Logs(scene.Harness), scene, zip);
        }
        finally
        {
            // By its bytes: the runtime's own removal of the scene cannot name it.
            TestLinks.RemoveByBytes(odd);
        }

        var names = Entries(zip).Select(entry => entry.Name).ToList();

        Assert.Contains($"{FlowOutputLogs.RunFolder}/notes/kept.txt", names);
        Assert.DoesNotContain(names, name => name.Contains('\uFFFD'));

        Assert.Equal(
            [$"{FlowOutputLogs.RunFolder}/notes/caf\\xE9.txt | {FlowOutputLogs.NoUtf8Why}", .. TempLeftOut().Select(left => LeftLine(left!))],
            [.. Manifest(zip)["leftOut"]!.AsArray().Select(left => LeftLine(left!)).Order(StringComparer.Ordinal)]);
    }

    /// <summary>A line of the manifest's list of what was left out: its path, then why, as text that orders.</summary>
    private static string LeftLine(JsonNode left)
    {
        var path = left["path"]!.GetValue<string>();
        var why = left["why"]!.GetValue<string>();

        return path + " | " + why;
    }

    /// <summary>
    /// The manifest says what was run and how it ended: its schema, when it was written, which build on which system, the
    /// command and its line, the directory, the code and the summary, the run's name, workflow, state and open questions,
    /// the command's own output - a document read as the JSON it is, or kept as its text - the configuration and the mask.
    /// </summary>
    [Fact]
    public async Task TheManifest_SaysWhatWasRun_HowItEnded_AndTheRunsOpenQuestions()
    {
        using var scene = await PausedAsync();
        using var outside = new TempDirectory();
        var zip = outside.Combine("logs.zip");
        var clock = new ManualClock();

        await Logs(scene.Harness, clock: clock).WriteAsync(
            zip,
            new OutputLogsEnd(
                FlowService.ResumeCommand,
                ["dssharness", FlowService.ResumeCommand, "r1", "--json"],
                scene.Repository.Path,
                (scene.Layout, scene.Run),
                FlowExit.Paused,
                "r1 is paused on q1",
                new CapturedOutput(true, """{"exitCode":1,"run":"r1"}""", ["resume-orchestrator: r1 is paused on q1"])),
            Token);

        var manifest = Manifest(zip);
        manifest.Remove("entries");

        Assert.Equal(
            new JsonObject
            {
                ["schema"] = FlowOutputLogs.Schema,
                ["writtenAt"] = FlowTimeConverter.Written(clock.GetUtcNow()),
                ["harness"] = new JsonObject { ["version"] = "1.0.0", ["assemblySha256"] = "0000" },
                ["platform"] = new JsonObject { ["os"] = scene.Harness.Platform.PlatformKey, ["processor"] = scene.Harness.Platform.Processor },
                ["command"] = FlowService.ResumeCommand,
                ["commandLine"] = new JsonArray("dssharness", FlowService.ResumeCommand, "r1", "--json"),
                ["directory"] = scene.Repository.Path,
                ["exitCode"] = FlowExit.Paused,
                ["summary"] = "r1 is paused on q1",
                ["run"] = new JsonObject
                {
                    ["name"] = "r1",
                    ["workflow"] = FlowServiceTests.Workflow,
                    ["state"] = "Paused",
                    ["directory"] = scene.Run.Directory,
                    ["questions"] = new JsonArray(new JsonObject { ["id"] = "q1", ["kind"] = "pause", ["step"] = "ask", ["question"] = "go on?" }),
                },
                ["output"] = new JsonObject
                {
                    ["json"] = true,
                    ["document"] = new JsonObject { ["exitCode"] = 1, ["run"] = "r1" },
                    ["lines"] = new JsonArray("resume-orchestrator: r1 is paused on q1"),
                },
                ["config"] = Path.Combine(scene.Layout.MainHarnessDirectory, HarnessLayout.ConfigFileName),
                ["mask"] = new JsonObject { ["secrets"] = 0 },
                ["leftOut"] = TempLeftOut(),
            }.ToJsonString(),
            manifest.ToJsonString());

        await Logs(scene.Harness, clock: clock).WriteAsync(
            zip,
            new OutputLogsEnd(FlowService.ResumeCommand, ["dssharness"], scene.Repository.Path, null, HarnessExit.Refused, "refused", new CapturedOutput(true, "not a document", [])),
            Token);

        var kept = Manifest(zip);
        Assert.Equal("""{"json":true,"document":"not a document","lines":[]}""", kept["output"]!.ToJsonString());
        Assert.Null(kept["run"]);
    }

    /// <summary>
    /// The manifest of a run whose state does not read says an open question's step by its spelling all the same: the step's
    /// own record keeps it, and a key of the run's records is never said.
    /// </summary>
    [Fact]
    public async Task AQuestionOfARunWhoseStateDoesNotRead_NamesItsStepAsItsOwnRecordSpellsIt()
    {
        using var scene = await PausedAsync();
        using var outside = new TempDirectory();
        var zip = outside.Combine("logs.zip");
        File.WriteAllText(scene.Run.FlowFile, "not the run's state\n");

        await WriteAsync(Logs(scene.Harness), scene, zip);

        var run = Manifest(zip)["run"]!;
        Assert.Null(run["state"]);
        Assert.Equal("ask", Assert.Single(run["questions"]!.AsArray())!["step"]!.GetValue<string>());
    }

    /// <summary>
    /// However many questions a run whose state does not read leaves open, of steps kept in however many of its agents, each
    /// names its step by its spelling with each step's record read once: the run's records are gone through once, never once
    /// for each question. Red where a question's step is looked for through the agents again (FlowOutputLogs.KeptSpellings).
    /// </summary>
    [Fact]
    public async Task TheQuestionsOfARunWhoseStateDoesNotRead_AreNamedWithEachStepsRecordReadOnce()
    {
        const int Agents = 12;
        using var scene = await PausedAsync();
        using var outside = new TempDirectory();
        var harness = scene.Harness;
        var zip = outside.Combine("logs.zip");
        var questions = harness.OrchestrationStore.ReadFlowQuestions(scene.Run)!;
        var asked = Assert.Single(questions.Questions);
        var own = harness.OrchestrationStore.ReadStepRecord(Path.Combine(scene.Run.InstanceDirectory(harness.FileSystem, asked.RaisedBy!.Step!, agent: null), OrchestratorLayout.StepRecordFileName))!;
        var ids = new FlowInstanceTree(keyed: true);
        var names = Enumerable.Range(2, Agents).Select(at => $"ask{at}").ToList();

        // Each more question's step kept in an agent of its own, as a step that names one is, and the question naming who asked.
        foreach (var (name, at) in names.Select((name, at) => (name, at)))
        {
            var key = ids.Member(null, name, 1);
            var directory = scene.Run.InstanceDirectory(harness.FileSystem, key, $"a{at + 1}");
            var (parent, mark) = ids.LinkOf(key);
            Directory.CreateDirectory(directory);
            harness.OrchestrationStore.WriteStepRecord(Path.Combine(directory, OrchestratorLayout.StepRecordFileName), own with { Instance = key, Parent = parent, Mark = mark });
        }

        harness.OrchestrationStore.WriteFlowQuestions(scene.Run, questions with
        {
            Questions = [asked, .. names.Select((name, at) => asked with { Id = FlowQuestionIds.Of(at + 2), RaisedBy = new FlowQuestionRaisedBy("agent", ids.Member(null, name, 1), $"a{at + 1}") })],
        });
        File.WriteAllText(scene.Run.FlowFile, "not the run's state\n");

        var reads = new RecordReads(harness.FileSystem);
        var reached = new FlowRunReached();
        reached.Masked(new SessionMasks());
        var logs = new FlowOutputLogs(
            harness.FileSystem,
            harness.RepositoryLocator,
            harness.GitClient,
            new OrchestrationStore(reads, harness.Output),
            harness.Platform,
            harness.ProcessContext,
            new RunningToolDouble("1.0.0"),
            reached,
            capture: null,
            new ManualClock());

        await WriteAsync(logs, scene, zip);

        Assert.Equal(["ask", .. names], Manifest(zip)["run"]!["questions"]!.AsArray().Select(question => question!["step"]!.GetValue<string>()));
        Assert.All(names.Select((name, at) => Path.Combine(scene.Run.InstanceDirectory(harness.FileSystem, ids.Member(null, name, 1), $"a{at + 1}"), OrchestratorLayout.StepRecordFileName)), record => Assert.Contains(record, reads.Records));
        Assert.Equal(reads.Records.Distinct(StringComparer.Ordinal).Count(), reads.Records.Count);
        Assert.Equal(Directory.EnumerateFiles(scene.Run.Directory, OrchestratorLayout.StepRecordFileName, SearchOption.AllDirectories).Count(), reads.Records.Count);
    }

    /// <summary>
    /// A place of a run whose state does not read that the disk will not list leaves out the spellings of the steps it keeps
    /// alone: the question of a step kept in an agent whose steps cannot be listed says its step as the records' key, and the
    /// question of a step kept in the agent after it still says its spelling. Red where a place that cannot be listed ends the
    /// walk of every place after it (FlowOutputLogs.KeptSpellings).
    /// </summary>
    [Fact]
    public async Task APlaceOfTheRunTheDiskWillNotList_LeavesOutTheSpellingsOfItsOwnStepsAlone()
    {
        using var scene = await PausedAsync();
        using var outside = new TempDirectory();
        var harness = scene.Harness;
        var zip = outside.Combine("logs.zip");
        var questions = harness.OrchestrationStore.ReadFlowQuestions(scene.Run)!;
        var asked = Assert.Single(questions.Questions);
        var own = harness.OrchestrationStore.ReadStepRecord(Path.Combine(scene.Run.InstanceDirectory(harness.FileSystem, asked.RaisedBy!.Step!, agent: null), OrchestratorLayout.StepRecordFileName))!;
        var ids = new FlowInstanceTree(keyed: true);
        string[] names = ["ask2", "ask3"];

        // Each more question's step kept in an agent of its own, the first agent's the one the disk will not list.
        foreach (var (name, at) in names.Select((name, at) => (name, at)))
        {
            var key = ids.Member(null, name, 1);
            var directory = scene.Run.InstanceDirectory(harness.FileSystem, key, $"a{at + 1}");
            var (parent, mark) = ids.LinkOf(key);
            Directory.CreateDirectory(directory);
            harness.OrchestrationStore.WriteStepRecord(Path.Combine(directory, OrchestratorLayout.StepRecordFileName), own with { Instance = key, Parent = parent, Mark = mark });
        }

        harness.OrchestrationStore.WriteFlowQuestions(scene.Run, questions with
        {
            Questions = [asked, .. names.Select((name, at) => asked with { Id = FlowQuestionIds.Of(at + 2), RaisedBy = new FlowQuestionRaisedBy("agent", ids.Member(null, name, 1), $"a{at + 1}") })],
        });
        File.WriteAllText(scene.Run.FlowFile, "not the run's state\n");

        var unlistable = scene.Run.StepRoots(harness.FileSystem).Single(root => root.Agent == "a1").Root;
        var reached = new FlowRunReached();
        reached.Masked(new SessionMasks());
        var logs = new FlowOutputLogs(
            new CannotList(harness.FileSystem, unlistable, denied: false),
            harness.RepositoryLocator,
            harness.GitClient,
            harness.OrchestrationStore,
            harness.Platform,
            harness.ProcessContext,
            new RunningToolDouble("1.0.0"),
            reached,
            capture: null,
            new ManualClock());

        await WriteAsync(logs, scene, zip);

        Assert.Equal(["ask", ids.Member(null, "ask2", 1), "ask3"], Manifest(zip)["run"]!["questions"]!.AsArray().Select(question => question!["step"]!.GetValue<string>()));
    }

    /// <summary>
    /// The question of a step nested in a group, of a run whose state does not read, names its step by its whole dotted
    /// spelling - the group's mark, then its own - spelt from the links the group's record and the step's keep, never by
    /// its own mark alone nor by its key. Red where a step is spelt from its own record alone (FlowOutputLogs.KeptLinks).
    /// </summary>
    [Fact]
    public async Task TheQuestionOfAStepNestedInAGroup_NamesItsStepByItsWholeSpelling_FromTheLinksItsRecordsKeep()
    {
        using var scene = await PausedAsync();
        using var outside = new TempDirectory();
        var harness = scene.Harness;
        var zip = outside.Combine("logs.zip");
        var questions = harness.OrchestrationStore.ReadFlowQuestions(scene.Run)!;
        var asked = Assert.Single(questions.Questions);
        var own = harness.OrchestrationStore.ReadStepRecord(Path.Combine(scene.Run.InstanceDirectory(harness.FileSystem, asked.RaisedBy!.Step!, agent: null), OrchestratorLayout.StepRecordFileName))!;
        var ids = new FlowInstanceTree(keyed: true);
        var group = ids.Member(null, "review", 1);
        var nested = ids.Member(group, "ask2", 1);

        // The group's record and its step's, each kept in the agent the step names, each keeping its link alone.
        foreach (var key in new[] { group, nested })
        {
            var directory = scene.Run.InstanceDirectory(harness.FileSystem, key, "a1");
            var (parent, mark) = ids.LinkOf(key);
            Directory.CreateDirectory(directory);
            harness.OrchestrationStore.WriteStepRecord(Path.Combine(directory, OrchestratorLayout.StepRecordFileName), own with { Instance = key, Parent = parent, Mark = mark });
        }

        harness.OrchestrationStore.WriteFlowQuestions(scene.Run, questions with
        {
            Questions = [asked, asked with { Id = FlowQuestionIds.Of(2), RaisedBy = new FlowQuestionRaisedBy("agent", nested, "a1") }],
        });
        File.WriteAllText(scene.Run.FlowFile, "not the run's state\n");

        var reached = new FlowRunReached();
        reached.Masked(new SessionMasks());
        var logs = new FlowOutputLogs(
            harness.FileSystem,
            harness.RepositoryLocator,
            harness.GitClient,
            harness.OrchestrationStore,
            harness.Platform,
            harness.ProcessContext,
            new RunningToolDouble("1.0.0"),
            reached,
            capture: null,
            new ManualClock());

        await WriteAsync(logs, scene, zip);

        Assert.Equal("review.ask2", ids.Spelt(nested));
        Assert.Equal(["ask", "review.ask2"], Manifest(zip)["run"]!["questions"]!.AsArray().Select(question => question!["step"]!.GetValue<string>()));
    }

    /// <summary>The disk, with each read asked of a step's own record kept, in turn, whether it is there or not.</summary>
    private sealed class RecordReads(IFileSystem inner) : PassThroughFileSystem(inner)
    {
        /// <summary>Each step's record read asked of, in turn.</summary>
        public List<string> Records { get; } = [];

        /// <inheritdoc/>
        public override Stream OpenRead(string path)
        {
            if (Path.GetFileName(path) == OrchestratorLayout.StepRecordFileName)
            {
                Records.Add(path);
            }

            return base.OpenRead(path);
        }
    }

    /// <summary>
    /// No secret the session's records were masked of lands anywhere in the zip - each the configuration appoints, as the
    /// one builder of a launch's mask made it in the session, a web-search key's form a step was given, and a token a step's
    /// mask came to hold after it was told - in a file of the run, in UTF-8, in Latin-1 or in UTF-16 of either byte order
    /// with its mark or without, across the piece a long file is read in, in the command line, the output or its document:
    /// each masked where it stood, every other byte kept, though the configuration no longer reads by the end; the manifest
    /// says how many secrets the zip is held to.
    /// </summary>
    [Fact]
    public async Task NoSecretTheSessionsRecordsWereMaskedOf_LandsInTheZip_EachMaskedWhereItStood()
    {
        const string Anthropic = "test-anthropic-value-0123456789";
        const string Zai = "zai-clé-ünï-9876";
        const string Web = "web-search-value-4242";
        const string Later = "gho_read-again-7777";
        var agents = DssHarness.Core.Agents.AgentProviderTemplates.Read();
        using var scene = await PausedAsync(new HarnessConfig
        {
            Workflows = [FlowServiceTests.Workflow],
            Defaults = new() { AgentTier = agents.AgentTier },
            Providers = [.. agents.Providers],
            TierConfig = new Dictionary<string, List<string>>(agents.TierConfig, StringComparer.OrdinalIgnoreCase),
        });
        using var outside = new TempDirectory();
        var slot = scene.Repository.Tree.WriteFile(".harness-config/workflows/.env/keys.env", $"ANTHROPIC_API_KEY={Anthropic}\nZAI_API_KEY={Zai}\n");
        scene.Harness.FilePermissions.ProtectSecret(slot);

        Write(scene.Run, "notes/said.txt", $"anthropic {Anthropic} zai {Zai} end\n");
        File.WriteAllBytes(Path.Combine(scene.Run.Directory, "notes", "latin1.txt"), Encoding.Latin1.GetBytes($"zai {Zai} end\n"));
        File.WriteAllBytes(Path.Combine(scene.Run.Directory, "notes", "utf16le.txt"), [.. Encoding.Unicode.GetPreamble(), .. Encoding.Unicode.GetBytes($"zai {Zai} key {Web} end\n")]);
        File.WriteAllBytes(Path.Combine(scene.Run.Directory, "notes", "utf16be.txt"), Encoding.BigEndianUnicode.GetBytes($"anthropic {Anthropic} token {Later} end\n"));
        Write(scene.Run, "notes/web.txt", $"sent {Web} then {Later}\n");
        Write(scene.Run, "notes/record.json", System.Text.Json.JsonSerializer.Serialize(new { said = $"zai {Zai} end" }) + "\n");
        var across = new string('x', 81920 - 5);
        Write(scene.Run, "notes/across.txt", across + Anthropic + "\n");
        var zip = outside.Combine("logs.zip");

        // The session's masks, as a session of the run builds them: the configuration's secrets and a step's web-search
        // key by the one builder, and a mask that comes to hold a token only after it was told.
        var reached = new FlowRunReached();

        using (EngineSession.Begin())
        {
            var masks = SessionMasks.OfSession()!;
            reached.Masked(masks);
            var keys = new AgentKeyStore(scene.Harness.FileSystem, scene.Harness.FilePermissions, scene.Harness.Platform);
            var launch = new ReasonLaunch(scene.Harness.FileSystem, keys, updates: null, new TestIsolation { GroundReader = new(scene.Harness.FileSystem, scene.Harness.Platform, keys) });
            var providers = DssHarness.Core.Agents.AgentProviders.Resolve((await scene.Harness.ContextLoader.LoadAsync(scene.Repository.Path, Token)).Config).Providers!;
            _ = launch.Mask(scene.Layout, providers, new ActionValues(new EnvironmentVariables(), new EnvironmentVariables { ["web-search-key-1"] = Web }));
            var growing = new GrowingMask(ActionValues.Empty);
            masks.Hold(growing);
            growing.Hold([Later]);
        }

        // The configuration no longer reads by the end, and the zip is masked all the same.
        File.WriteAllText(Path.Combine(scene.Layout.MainHarnessDirectory, HarnessLayout.ConfigFileName), "{ not json");

        await Logs(scene.Harness, reached: reached).WriteAsync(
            zip,
            new OutputLogsEnd(
                FlowService.RunCommand,
                ["dssharness", FlowService.RunCommand, "flow", "--input", $"request={Anthropic}"],
                scene.Repository.Path,
                (scene.Layout, scene.Run),
                FlowExit.Paused,
                $"paused, {Zai}",
                new CapturedOutput(true, $$"""{"said":"{{Zai}}"}""", [$"run-orchestrator: said {Zai}"])),
            Token);

        var entries = Entries(zip);
        var forms = new[] { Anthropic, Zai, Web, Later }
            .SelectMany(secret => new[] { Encoding.UTF8, Encoding.Latin1, Encoding.Unicode, Encoding.BigEndianUnicode }.Select(encoding => encoding.GetBytes(secret)))
            .ToArray();

        foreach (var (name, bytes) in entries)
        {
            Assert.DoesNotContain(forms, form => bytes.AsSpan().IndexOf(form) >= 0);
        }

        Assert.Equal("anthropic *** zai *** end\n", Text(entries, "run/notes/said.txt"));
        Assert.Equal(Encoding.Latin1.GetBytes("zai *** end\n"), entries.Single(entry => entry.Name == "run/notes/latin1.txt").Bytes);
        // Each masked in its own encoding: the file still reads as UTF-16 past it.
        Assert.Equal([.. Encoding.Unicode.GetPreamble(), .. Encoding.Unicode.GetBytes("zai *** key *** end\n")], entries.Single(entry => entry.Name == "run/notes/utf16le.txt").Bytes);
        Assert.Equal(Encoding.BigEndianUnicode.GetBytes("anthropic *** token *** end\n"), entries.Single(entry => entry.Name == "run/notes/utf16be.txt").Bytes);
        Assert.Equal("sent *** then ***\n", Text(entries, "run/notes/web.txt"));
        Assert.Equal("{\"said\":\"zai *** end\"}\n", Text(entries, "run/notes/record.json"));
        Assert.Equal(across + "***\n", Text(entries, "run/notes/across.txt"));

        var manifest = Manifest(zip);
        var strings = Strings(manifest).ToList();

        Assert.DoesNotContain(strings, text => text.Contains(Anthropic, StringComparison.Ordinal) || text.Contains(Zai, StringComparison.Ordinal));
        Assert.Equal("request=***", manifest["commandLine"]![4]!.GetValue<string>());
        Assert.Equal("paused, ***", manifest["summary"]!.GetValue<string>());
        Assert.Equal("""{"json":true,"document":{"said":"***"},"lines":["run-orchestrator: said ***"]}""", manifest["output"]!.ToJsonString());
        Assert.Equal("""{"secrets":4}""", manifest["mask"]!.ToJsonString());
    }

    /// <summary>
    /// Where no mask of the session's records stands for the zip - the session could not build the mask of the secrets its
    /// configuration appoints, or the command began no session at all - every place the run's layout marks as kept as it
    /// came is left out whole, each named with why - an agent's evidence and its conversations, a red leg's and a red CI
    /// job's logs, what a step's agent was handed, both sides of what an agent changed itself, a side agent's work, the
    /// continuation record - and the records the run's masks were applied to are kept beside them: never an unmasked copy
    /// of a transcript, a handed file, an agent's own work or a log of what its commands printed.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AZipNoMaskStandsFor_LeavesOutWhatTheRunKeptAsItCame_EachNamedWithWhy(bool began)
    {
        using var scene = await PausedAsync();
        using var outside = new TempDirectory();
        var zip = outside.Combine("logs.zip");
        var continuation = Path.GetFileName(DssHarness.Core.Agents.AgentCallRecords.ResultFile(".", DssHarness.Core.Agents.Runtime.KeptResults.ContinuationId));

        foreach (var file in new[]
        {
            "logs/a1/session.jsonl", "agents/a1/shared/0123", "agents/a1/rows/r.json", "work/a1/scratch.txt", "plans/a1/plan.md", "inputs/spec/spec.md", "notes/kept.txt",
            "remote-workflows/blobs/ab", "agents/a1/evidence/r1/TestResults/env.txt", "agents/a1/sessions/s1/conversation.jsonl",
            "changes/contents/0123", "changes/f1.json", "changes/f1.jsonl",
            "steps/ci/logs/build.log", "steps/ci/step.json", "agents/a1/steps/fix/logs/a.build.log", "agents/a1/steps/fix/measures/m1/logs/a.test.log",
            "agents/a1/steps/fix/measures/m1/ledger.json", "agents/a1/steps/fix/handed/skills/s/SKILL.md", $"agents/a1/steps/fix/tool-results/{continuation}",
            "agents/a1/steps/fix/tool-results/call-other.txt", "agents/a1/steps/fix/ledger.json", "agents/a1/steps/fix/advice/1/work/x.txt",
            "agents/a1/steps/fix/advice/1/stream.jsonl", "asks/s1/sessions/c1/conversation.jsonl", "asks/s1/ask.json", "analysis/s1/work/y.txt",
        })
        {
            Write(scene.Run, file, "anything\n");
        }

        Write(scene.Run, "logs/r1.log", "the tool's own log\n");
        var reached = new FlowRunReached();

        if (began)
        {
            var masks = new SessionMasks();
            masks.Unbuilt("the configuration's providers do not resolve, so it appoints no secret a mask could be built of");
            reached.Masked(masks);
        }

        await WriteAsync(Logs(scene.Harness, reached: reached), scene, zip);

        var why = began
            ? "the configuration's providers do not resolve, so it appoints no secret a mask could be built of"
            : "the command ended before it read the repository's configuration, so no mask of its secrets was built";
        var manifest = Manifest(zip);
        var leftOut = manifest["leftOut"]!.AsArray().Select(left => (left!["path"]!.GetValue<string>(), left["why"]!.GetValue<string>())).ToList();
        var unmasked = $"kept in the run as it came, and no mask of the run's records stands for the zip: {why}";
        var ask = Path.GetFileName(scene.Run.StepDirectory("ask"));

        List<(string, string)> expected =
            [
                ("run/agents/a1/evidence", unmasked),
                ("run/agents/a1/rows", unmasked),
                ("run/agents/a1/sessions", unmasked),
                ("run/agents/a1/shared", unmasked),
                ("run/agents/a1/steps/fix/advice/1/work", unmasked),
                ("run/agents/a1/steps/fix/handed", unmasked),
                ("run/agents/a1/steps/fix/ledger.json", unmasked),
                ("run/agents/a1/steps/fix/logs", unmasked),
                ("run/agents/a1/steps/fix/measures/m1/logs", unmasked),
                ($"run/agents/a1/steps/fix/tool-results/{continuation}", unmasked),
                ("run/analysis/s1/work", unmasked),
                ("run/artifacts", unmasked),
                ("run/asks/s1/ask.json", unmasked),
                ("run/asks/s1/sessions", unmasked),
                ("run/changes/contents", unmasked),
                ("run/events.jsonl", unmasked),
                ("run/flow.json", unmasked),
                ("run/inputs", unmasked),
                ("run/logs", unmasked),
                ("run/plans", unmasked),
                ("run/pre-existing-issues.jsonl", unmasked),
                ("run/questions.jsonl", unmasked),
                ("run/remote-workflows", unmasked),
                ("run/report.json", unmasked),
                ("run/report.md", unmasked),

                // The advice the run's advisor was asked of the question the run is paused on, as every question is.
                ($"run/steps/{ask}/advice/1/tool-results/{continuation}", unmasked),
                ($"run/steps/{ask}/advice/1/work", unmasked),
                ($"run/steps/{ask}/step.json", unmasked),
                ("run/steps/ci/logs", unmasked),
                ("run/steps/ci/step.json", unmasked),
                ("run/steps.jsonl", unmasked),
                ("run/temp", FlowOutputLogs.TempWhy),
                ("run/updates.jsonl", unmasked),
                ("run/work", unmasked),
                ("run/workflow-plan.jsonl", unmasked),
                ("run/workflow.json", unmasked),
                (FlowOutputLogs.ManifestName, $"the command's output and the run's open questions, in it: {unmasked}"),
            ];
        Assert.True(expected.SequenceEqual(leftOut), string.Join('\n', leftOut));
        Assert.Equal((0, why), (manifest["mask"]!["secrets"]!.GetValue<int>(), manifest["mask"]!["whyNone"]!.GetValue<string>()));
        Assert.Equal(2, manifest["mask"]!.AsObject().Count);

        var names = Entries(zip).Select(entry => entry.Name).ToList();
        Assert.DoesNotContain(names, name => leftOut.Where(left => left.Item1 != FlowOutputLogs.ManifestName).Any(left => name == left.Item1 || name.StartsWith(left.Item1 + "/", StringComparison.Ordinal)));

        // The records beside them, which the run's masks were applied to as they were written, are kept.
        foreach (var kept in new[]
        {
            "run/notes/kept.txt", "run/definition.json",
            "run/agents/a1/steps/fix/measures/m1/ledger.json", "run/agents/a1/steps/fix/tool-results/call-other.txt", "run/agents/a1/steps/fix/advice/1/stream.jsonl",
            "run/changes/f1.json",
        })
        {
            Assert.Contains(kept, names);
        }
    }

    /// <summary>
    /// An answer handed to the engine that runs the run in another session begins no session of its own, and its zip is masked as
    /// one's is, by the mask the command built: nothing of the run is left out for want of one, and a key is in no entry - one an
    /// agent's test run wrote into its kept evidence, one given as an input, which the run's steps' log holds as given, nor one an
    /// earlier release kept of a person's words in its report, its events and its steps.
    /// </summary>
    [Fact]
    public async Task AnAnswerHandedToAnEngineRunningElsewhere_LeavesAMaskedZip_NothingLeftOutForWantOfAMask()
    {
        const string Key = "test-anthropic-value-in-the-evidence-5150";
        var (repository, runner) = await FlowServiceTests.RepositoryAsync(Asking(Holding));
        using var disposed = repository;
        using var outside = new TempDirectory();
        var zip = outside.Combine("logs.zip");
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        runner.Holds("slow", release.Task);
        FlowServiceTests.Appoint(repository, Key);

        // The engine runs the run in a session of its own, holding a step while its question is open.
        var driving = FlowServiceTests.Service(repository.Harness, runner).RunAsync(repository.Path, FlowServiceTests.Workflow, run: "r1", inputs: [$"request=use {Key}"], json: false, cancellationToken: Token);
        await runner.WaitStartedAsync("slow");

        var run = FlowServiceTests.RunOf(repository);
        Write(run, "agents/a1/evidence/r1/TestResults/env.txt", $"ANTHROPIC_API_KEY={Key}\n");

        // As a release before a person's words were masked left them.
        foreach (var file in new[] { "report.md", "report.json", "events.json", "steps.json", "questions.json", "updates.json" })
        {
            Write(run, file, $"\"the key is {Key}\"\n");
        }

        var answered = await SessionAsync(
            Options(FlowService.AnswerCommand, repository.Path, zip, json: false),
            (scope, token) => scope.Use<IFlowService>().AnswerAsync(scope.Directory, "r1", "go", question: null, text: null, textFile: null, again: false, json: false, cancellationToken: token));

        release.SetResult();
        _ = await driving.WaitAsync(FlowServiceTests.Bound, Token);

        Assert.Equal(HarnessExit.Success, answered.Completion.ExitCode);

        var manifest = Manifest(zip);
        Assert.Equal(1, manifest["mask"]!["secrets"]!.GetValue<int>());
        Assert.DoesNotContain("no mask of", manifest["leftOut"]!.ToJsonString(), StringComparison.Ordinal);
        Assert.DoesNotContain(Entries(zip), entry => entry.Bytes.AsSpan().IndexOf(Encoding.UTF8.GetBytes(Key)) >= 0);
        Assert.Contains($"use {Key}", File.ReadAllText(run.StepsFile), StringComparison.Ordinal);

        foreach (var kept in new[] { "steps.jsonl", "report.md", "events.json", "steps.json", "questions.json", "updates.json", "agents/a1/evidence/r1/TestResults/env.txt" })
        {
            Assert.Contains("***", Encoding.UTF8.GetString(Entries(zip).Single(entry => entry.Name == $"run/{kept}").Bytes), StringComparison.Ordinal);
        }
    }

    /// <summary>A start refused before a run is made leaves a zip masked by the command's own mask: a secret given as an input is in no entry, the command line among them.</summary>
    [Fact]
    public async Task AStartRefusedBeforeItsRun_LeavesAMaskedZip()
    {
        const string Key = "test-anthropic-value-in-an-input-5153";
        var (repository, _) = await FlowServiceTests.RepositoryAsync(Paused);
        using var disposed = repository;
        using var outside = new TempDirectory();
        var zip = outside.Combine("logs.zip");
        FlowServiceTests.Appoint(repository, Key);
        var options = Options(FlowService.RunCommand, repository.Path, zip, json: false);

        var refused = await SessionAsync(
            options with { OutputLogs = options.OutputLogs! with { CommandLine = ["dssharness", "run-orchestrator", "nope", "--input", $"request={Key}"] } },
            (scope, token) => scope.Use<IFlowService>().RunAsync(scope.Directory, "nope", run: null, inputs: [$"request={Key}"], json: false, cancellationToken: token));

        Assert.NotEqual(HarnessExit.Success, refused.Completion.ExitCode);
        Assert.Equal(["dssharness", "run-orchestrator", "nope", "--input", "request=***"], Values(Manifest(zip)["commandLine"]!));
        Assert.DoesNotContain(Entries(zip), entry => entry.Bytes.AsSpan().IndexOf(Encoding.UTF8.GetBytes(Key)) >= 0);
    }

    /// <summary>
    /// Every file of a run that holds what was given as an input or typed as an answer is one the layout marks, so a zip no mask
    /// stands for holds neither - nor does its manifest, of the command line, the output or the run's questions.
    /// </summary>
    [Fact]
    public async Task AZipNoMaskStandsFor_HoldsNoInputAndNoWords()
    {
        const string Given = "given-as-an-input-5154";
        const string Typed = "typed-as-an-answer-5155";
        var (repository, runner) = await FlowServiceTests.RepositoryAsync(Asking(Holding).Replace("options: [stay, go]", "options: [stay, go]\n    text: [go]", StringComparison.Ordinal));
        using var disposed = repository;
        using var outside = new TempDirectory();
        var zip = outside.Combine("logs.zip");
        var service = FlowServiceTests.Service(repository.Harness, runner);
        _ = await service.RunAsync(repository.Path, FlowServiceTests.Workflow, run: "r1", inputs: [$"request={Given}"], json: false, cancellationToken: Token).WaitAsync(FlowServiceTests.Bound, Token);
        _ = await service.AnswerAsync(repository.Path, "r1", "go", question: null, text: Typed, textFile: null, again: false, json: false, cancellationToken: Token).WaitAsync(FlowServiceTests.Bound, Token);
        var run = FlowServiceTests.RunOf(repository);
        var reached = new FlowRunReached();
        var masks = new SessionMasks();
        masks.Unbuilt("the key slot could not be read: it is held");
        reached.Masked(masks);

        await Logs(repository.Harness, reached: reached).WriteAsync(
            zip,
            new OutputLogsEnd(FlowService.AnswerCommand, ["dssharness", "answer-orchestrator", "r1", "go", "--text", Typed], repository.Path, (new HarnessLayout(repository.Path, repository.Path), run), HarnessExit.Success, $"asked {Given}", new CapturedOutput(false, null, [$"asked {Given}"])),
            Token);

        Assert.Contains(Given, File.ReadAllText(run.StepsFile), StringComparison.Ordinal);
        Assert.Contains(Typed, File.ReadAllText(run.QuestionsFile), StringComparison.Ordinal);
        Assert.All(new[] { Given, Typed }, words => Assert.Equal([], Entries(zip).Where(entry => entry.Bytes.AsSpan().IndexOf(Encoding.UTF8.GetBytes(words)) >= 0).Select(entry => entry.Name)));
        Assert.Contains(FlowOutputLogs.ManifestName, Manifest(zip)["leftOut"]!.AsArray().Select(left => left!["path"]!.GetValue<string>()));
        Assert.Equal("***", Values(Manifest(zip)["commandLine"]!)[^1]);
    }

    /// <summary><paramref name="flow"/>, whose first pause asks what its one input holds.</summary>
    private static string Asking(string flow)
        => flow.Replace("name: flow\n", "name: flow\ninputs:\n  - name: request\n", StringComparison.Ordinal).Replace("question: what now?", "question: '{input.request}'", StringComparison.Ordinal);

    /// <summary>
    /// A run whose records hold a person's words as they were typed - an earlier release's, in its own files, or what stands in
    /// the inbox of one - puts no secret of them in a zip no mask stands for: the questions, the updates and the inbox are left
    /// out, each named with why.
    /// </summary>
    [Fact]
    public async Task AZipNoMaskStandsFor_LeavesOutTheWordsAPersonTyped()
    {
        const string Key = "test-anthropic-value-in-the-words-5151";
        using var scene = await PausedAsync();
        using var outside = new TempDirectory();
        var zip = outside.Combine("logs.zip");
        var store = scene.Harness.OrchestrationStore;
        var questions = store.ReadFlowQuestions(scene.Run)!;

        store.WriteFlowQuestions(scene.Run, questions with { Questions = [questions.Questions[0] with { Ideas = [new FlowIdea($"use {Key}", DateTimeOffset.UnixEpoch)] }] });
        store.WriteFlowUpdates(scene.Run, new FlowUpdatesFile(1, scene.Run.Name, DateTimeOffset.UnixEpoch, [new("u1", FlowUpdateCauses.Amendment, FlowUpdateStates.Queued, DateTimeOffset.UnixEpoch, Amendment: $"the key is {Key}")]));
        Write(scene.Run, "questions.json", Key);
        Write(scene.Run, "updates.json", Key);
        Write(scene.Run, "inbox.json", Key);

        await WriteAsync(Logs(scene.Harness, reached: new FlowRunReached()), scene, zip);

        Assert.DoesNotContain(Entries(zip), entry => entry.Bytes.AsSpan().IndexOf(Encoding.UTF8.GetBytes(Key)) >= 0);
        var leftOut = Manifest(zip)["leftOut"]!.AsArray().Select(left => left!["path"]!.GetValue<string>()).ToList();
        Assert.All(new[] { "questions.jsonl", "questions.json", "updates.jsonl", "updates.json", "inbox.json" }, file => Assert.Contains($"run/{file}", leftOut));
    }

    /// <summary>
    /// The zip is written through a file beside it that then replaces whatever was there, whole each time: what the run
    /// holds now, never what it held before, and nothing left beside it.
    /// </summary>
    [Fact]
    public async Task TheZip_IsRewrittenWhole_ThroughAFileBesideIt()
    {
        using var scene = await PausedAsync();
        using var outside = new TempDirectory();
        var zip = outside.WriteFile("logs.zip", "what was there before");
        var writes = new RecordedWrites(scene.Harness.FileSystem);
        Write(scene.Run, "notes/first.txt", "first\n");

        await WriteAsync(Logs(scene.Harness, writes), scene, zip);

        Assert.Contains("run/notes/first.txt", Entries(zip).Select(entry => entry.Name));

        File.Delete(Path.Combine(scene.Run.Directory, "notes", "first.txt"));
        Write(scene.Run, "notes/later.txt", "later\n");

        await WriteAsync(Logs(scene.Harness, writes), scene, zip);

        var names = Entries(zip).Select(entry => entry.Name).ToList();
        Assert.Equal([zip, zip], writes.Written);
        Assert.Contains("run/notes/later.txt", names);
        Assert.DoesNotContain("run/notes/first.txt", names);
        Assert.Equal(["logs.zip"], Directory.EnumerateFileSystemEntries(outside.Path).Select(Path.GetFileName));
    }

    /// <summary>A zip that could not be written throws, and leaves what was there as it was.</summary>
    [Fact]
    public async Task AZipThatCannotBeWritten_Throws_AndLeavesWhatWasThere()
    {
        using var scene = await PausedAsync();
        using var outside = new TempDirectory();
        var zip = outside.WriteFile("logs.zip", "what was there before");

        var raised = await Assert.ThrowsAsync<IOException>(() => WriteAsync(Logs(scene.Harness, new FailedWrites(scene.Harness.FileSystem, new IOException("no room is left on the device"))), scene, zip));

        Assert.Equal("no room is left on the device", raised.Message);
        Assert.Equal("what was there before", File.ReadAllText(zip));
    }

    /// <summary>
    /// A zip whose writing meets a full disk raises what the writing met, as it came: the closes after it - an entry's,
    /// writing its last block, and the archive's, writing its directory, to the same full disk - are no end of their own
    /// (TemporaryBeside.Written). The first entry written a run's file, or - with no run and no repository - the manifest.
    /// Red where the archive, a file's entry or the manifest's is closed around its writing, the close's failure raised in
    /// the writing's place (FlowOutputLogs.WriteAsync, AddFile).
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AZipWhoseWritingMeetsAFullDisk_RaisesWhatTheWritingMet_NeverAClosesFailure(bool run)
    {
        using var scene = await PausedAsync();
        using var outside = new TempDirectory();
        var zip = outside.Combine("logs.zip");
        var full = new FullAsItWritesFileSystem(scene.Harness.FileSystem) { Full = true };
        var logs = Logs(scene.Harness, full);

        var raised = await Assert.ThrowsAsync<IOException>(() => run
            ? WriteAsync(logs, scene, zip)
            : logs.WriteAsync(zip, new OutputLogsEnd(FlowService.ResumeCommand, ["dssharness"], null, null, HarnessExit.Refused, "refused", new CapturedOutput(true, "not a document", [])), Token));

        Assert.Same(full.Met, raised);
    }

    /// <summary>
    /// The manifest's read of the run's state meeting a refusal that carries a place raises it, naming the place: never a
    /// manifest that says the run holds no state, as one a failure no place made kept unread does.
    /// </summary>
    [Fact]
    public async Task TheManifestsReadOfTheRunsStateMeetingACarriedPlace_RaisesIt_NeverAStatelessRun()
    {
        using var scene = await PausedAsync();
        using var outside = new TempDirectory();
        var harness = scene.Harness;
        var carried = KnownCauses.Refusal(new UntoldPathException(scene.Run.FlowFile, scene.Run.Directory, UntoldPast.Why));
        var reached = new FlowRunReached();
        reached.Masked(new SessionMasks());
        var logs = new FlowOutputLogs(
            harness.FileSystem,
            harness.RepositoryLocator,
            harness.GitClient,
            new OrchestrationStore(new StateReadMeets(harness.FileSystem, scene.Run.FlowFile, carried), harness.Output),
            harness.Platform,
            harness.ProcessContext,
            new RunningToolDouble("1.0.0"),
            reached,
            capture: null,
            new ManualClock());

        Assert.Same(carried, await Assert.ThrowsAnyAsync<Exception>(() => WriteAsync(logs, scene, outside.Combine("logs.zip"))));
    }

    /// <summary>
    /// The read of an agent's record meeting a refusal that carries a place raises it, naming the place: never an agent
    /// listed with no record and its why, the place lost and the zip written as though the agent had none.
    /// </summary>
    [Fact]
    public async Task AnAgentsRecordReadMeetingACarriedPlace_RaisesIt_NeverAnAgentWithNoRecord()
    {
        using var scene = await PausedAsync();
        using var outside = new TempDirectory();
        var harness = scene.Harness;
        Write(scene.Run, $"agents/a1/{OrchestratorLayout.RecordFileName}", "{}\n");
        var record = scene.Run.AgentRecordFile("a1");
        var carried = KnownCauses.Refusal(new UntoldPathException(record, Path.GetDirectoryName(record)!, UntoldPast.Why));
        var store = new OrchestrationStore(new StateReadMeets(harness.FileSystem, record, carried), harness.Output);
        var reached = new FlowRunReached();
        reached.Masked(new SessionMasks());
        var logs = new FlowOutputLogs(
            harness.FileSystem,
            harness.RepositoryLocator,
            harness.GitClient,
            store,
            harness.Platform,
            harness.ProcessContext,
            new RunningToolDouble("1.0.0"),
            reached,
            capture: null,
            new ManualClock());

        Assert.Same(carried, Assert.Throws<HarnessException>(() => store.Agents(scene.Run)));
        Assert.Same(carried, await Assert.ThrowsAnyAsync<Exception>(() => WriteAsync(logs, scene, outside.Combine("logs.zip"))));
    }

    /// <summary>
    /// A read of a record that names the run's copies - an agent's seed, the ledger of the run's folds, the record of what a
    /// fold's agent changed itself - meeting a refusal that carries a place raises it, naming the place: never taken for a
    /// record that does not read, its copies left out and the place lost.
    /// </summary>
    [Theory]
    [InlineData("seed")]
    [InlineData("folds")]
    [InlineData("changes")]
    public async Task ARecordNamingTheRunsCopies_WhoseReadMeetsACarriedPlace_RaisesIt(string record)
    {
        using var scene = await PausedAsync();
        using var outside = new TempDirectory();
        var harness = scene.Harness;

        harness.OrchestrationStore.WriteSeed(scene.Run, "a1", new SeedRecord { SeededAt = DateTimeOffset.UnixEpoch, Empty = false, Paths = new() });
        harness.OrchestrationStore.WriteOwnChanges(scene.Run, "f1", FlowOwnChanges.None, OrchestrationKit.Spelt);
        _ = harness.OrchestrationStore.UpdateFolds(
            scene.Run,
            _ => new FlowFoldChange(Folds: [new("f1", "fold", 1, "fold", "a1", FlowFoldEntry.Intended, DateTimeOffset.UnixEpoch, [], [], RecordsWrite: true, Told: true)]));

        var read = record switch
        {
            "seed" => scene.Run.SeedFile("a1"),
            "folds" => scene.Run.FoldsFile,
            _ => scene.Run.OwnChangesFile("f1"),
        };
        var carried = KnownCauses.Refusal(new UntoldPathException(read, Path.GetDirectoryName(read)!, UntoldPast.Why));
        var reached = new FlowRunReached();
        reached.Masked(new SessionMasks());
        var logs = new FlowOutputLogs(
            harness.FileSystem,
            harness.RepositoryLocator,
            harness.GitClient,
            new OrchestrationStore(new StateReadMeets(harness.FileSystem, read, carried), harness.Output),
            harness.Platform,
            harness.ProcessContext,
            new RunningToolDouble("1.0.0"),
            reached,
            capture: null,
            new ManualClock());

        Assert.Same(carried, await Assert.ThrowsAnyAsync<Exception>(() => WriteAsync(logs, scene, outside.Combine("logs.zip"))));
    }

    /// <summary>A file system whose every read of one file meets what a test gives.</summary>
    private sealed class StateReadMeets(IFileSystem inner, string path, Exception met) : PassThroughFileSystem(inner)
    {
        public override Stream OpenRead(string read)
            => string.Equals(read, path, StringComparison.Ordinal) ? throw met : base.OpenRead(read);
    }

    /// <summary>
    /// A path the zip cannot be written at is refused, saying nothing was started, and holds no target: a directory, one
    /// inside the repository's orchestrators, and one whose directory is a file or below one - the first file on its way
    /// named, nothing made.
    /// </summary>
    [Theory]
    [InlineData("directory")]
    [InlineData("inside")]
    [InlineData("parent")]
    [InlineData("below")]
    public async Task APathTheZipCannotBeWrittenAt_IsRefused_SayingNothingWasStarted(string kind)
    {
        var (repository, _) = await FlowServiceTests.RepositoryAsync(Paused);
        using var disposed = repository;
        using var outside = new TempDirectory();
        var layout = (await repository.Harness.RepositoryLocator.LocateAsync(repository.Path, Token))!;
        var file = outside.WriteFile("file.txt", "a file\n");
        var target = kind switch
        {
            "directory" => outside.Path,
            "inside" => Path.Combine(layout.OrchestratorsDirectory, "logs.zip"),
            "parent" => Path.Combine(file, "logs.zip"),
            _ => Path.Combine(file, "deeper", "logs.zip"),
        };
        var logs = Logs(repository.Harness);

        var refused = await logs.CheckAsync(target, ["dssharness"], repository.Path, Token);

        switch (kind)
        {
            case "directory":
                Assert.Equal($"--output-logs names '{target}', which is a directory; name the file the zip is written to. Nothing was started.", refused);
                break;
            case "inside":
                Assert.Equal(
                    $"--output-logs names '{target}', inside '{layout.OrchestratorsDirectory}', where every run keeps its own records; name a file outside it. Nothing was started.",
                    refused);
                break;
            default:
                Assert.Equal($"--output-logs names '{target}', whose directory '{file}' is a file; name a file in a directory that is there or can be made. Nothing was started.", refused);
                Assert.True(File.Exists(file));
                break;
        }

        Assert.Null(logs.Target);
        Assert.False(logs.HasAny);
    }

    /// <summary>
    /// A directory whose repository could not be located - a file the locator needed that the disk would not give, git
    /// failing - ends the check in the code of what was met, naming it, nothing started: never taken for a directory in no
    /// repository, whose zip no check of the run's records or its work trees would hold. A zip written at the end says what
    /// was met where it says why no mask stands, never that no repository was found.
    /// </summary>
    [Theory]
    [InlineData("disk")]
    [InlineData("git")]
    public async Task ARepositoryThatCouldNotBeLocated_EndsTheCheckInTheCodeOfWhatWasMet_NeverAsNone(string met)
    {
        using var outside = new TempDirectory();
        var harness = new HarnessFactory();
        Exception raised = met == "disk" ? new IOException("the device is not ready") : DssHarness.Core.Git.GitFailure.Of("git failed.");
        var locator = new Unlocating(raised);
        var target = outside.Combine("logs.zip");
        var logs = Logs(harness, repositories: locator);

        var failure = await Assert.ThrowsAsync<HarnessException>(() => logs.CheckAsync(target, ["dssharness"], outside.Path, Token));

        var why = met == "disk" ? "the device is not ready" : "git failed";

        Assert.Equal(
            (met == "disk" ? HarnessExit.FileFailed : HarnessExit.FileFailed,
                $"--output-logs names '{target}', and the repository '{outside.Path}' is in could not be located: {why}. Nothing was started."),
            (failure.ExitCode, failure.Message));
        Assert.Null(logs.Target);

        // The end's zip, written whatever it met, says why no mask stands.
        var zip = outside.Combine("end.zip");

        await Logs(harness, repositories: locator, reached: new FlowRunReached()).WriteAsync(
            zip,
            new OutputLogsEnd(FlowService.RunCommand, ["dssharness"], outside.Path, null, HarnessExit.UsageError, "refused", new CapturedOutput(false, null, [])),
            Token);

        var manifest = Manifest(zip);

        Assert.Equal(
            $"the repository '{outside.Path}' is in could not be located: {why}, so no configuration's secrets are known",
            manifest["mask"]!["whyNone"]!.GetValue<string>());

        // And what of the configuration it holds, the same sentence: never said as no repository found.
        Assert.Equal($"the repository '{outside.Path}' is in could not be located: {why}", manifest["config"]!.GetValue<string>());
        Assert.Contains(
            Prose.Words("said by a zip written at the end as why no mask stands and as what of the configuration it holds, alike"),
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A directory whose way to its repository meets a place the walk cannot see past ends the check refused naming the
    /// place (13), nothing started, and never keeps the zip written at the end from being written: it says the place where
    /// it says why no mask stands and what of the configuration it holds.
    /// </summary>
    [Fact]
    public async Task ARepositoryWhoseWayMeetsAPlace_EndsTheCheckRefusedNamingIt_TheEndsZipWrittenSayingIt()
    {
        using var outside = new TempDirectory();
        var harness = new HarnessFactory();
        var place = outside.Combine("locked");
        var untold = new UntoldPathException(Path.Combine(place, "x"), place, "is a directory this process may not look in");
        var target = outside.Combine("logs.zip");

        var failure = await Assert.ThrowsAsync<HarnessException>(() => Logs(harness, repositories: new Unlocating(untold)).CheckAsync(target, ["dssharness"], outside.Path, Token));

        Assert.Equal(HarnessExit.Refused, failure.ExitCode);
        Assert.StartsWith($"--output-logs names '{target}', and the repository '{outside.Path}' is in could not be located: ", failure.Message, StringComparison.Ordinal);
        Assert.Same(untold, KnownCauses.Meaning(failure).Untold);

        var zip = outside.Combine("end.zip");

        await Logs(harness, repositories: new Unlocating(untold), reached: new FlowRunReached()).WriteAsync(
            zip,
            new OutputLogsEnd(FlowService.RunCommand, ["dssharness"], outside.Path, null, HarnessExit.Refused, "refused", new CapturedOutput(false, null, [])),
            Token);

        var config = Manifest(zip)["config"]!.GetValue<string>();

        Assert.StartsWith($"the repository '{outside.Path}' is in could not be located: ", config, StringComparison.Ordinal);
        Assert.Contains(place, config, StringComparison.Ordinal);
        Assert.Contains(
            Prose.Words("being located (`FlowOutputLogs.LocateAsync`) - a place on its way the walk could not see past refused naming it (13) - never taken for a directory in none"),
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>A locator that meets <paramref name="met"/> wherever it looks.</summary>
    private sealed class Unlocating(Exception met) : IRepositoryLocator
    {
        public Task<HarnessLayout?> LocateAsync(string startDirectory, CancellationToken cancellationToken = default) => Task.FromException<HarnessLayout?>(met);
    }

    /// <summary>
    /// A link on the zip's way is told by where it leads, as every path the harness reads is: one to a file is a file on the
    /// way and one that leads to nothing is a place no directory can be made through - each the asker's, refused, nothing
    /// made - and one to a directory is where the walk stops, git asked of the tree where it leads, so a link in the run's
    /// main checkout to a directory of it is refused as that tree's unignored place, never as git's failure to say.
    /// </summary>
    [Theory]
    [InlineData("file")]
    [InlineData("nowhere")]
    [InlineData("directory")]
    public async Task ALinkOnTheZipsWay_IsToldByWhereItLeads(string leads)
    {
        var (repository, _) = await FlowServiceTests.RepositoryAsync(Paused);
        using var disposed = repository;
        using var outside = new TempDirectory();
        var link = leads == "directory" ? Path.Combine(repository.Path, "out") : outside.Combine("out");

        switch (leads)
        {
            case "file":
                var file = outside.WriteFile("file.txt", "a file\n");
                TestLinks.OrSkip(() => File.CreateSymbolicLink(link, file));
                break;
            case "nowhere":
                var gone = outside.Combine("gone");
                Directory.CreateDirectory(gone);
                TestLinks.DirectoryLink(link, gone);
                Directory.Delete(gone);
                break;
            default:
                var kept = Path.Combine(repository.Path, "kept");
                Directory.CreateDirectory(kept);
                TestLinks.DirectoryLink(link, kept);
                break;
        }

        var target = Path.Combine(link, "r1.zip");
        var root = await repository.Harness.GitClient.GetRepositoryRootAsync(repository.Path, Token);
        var logs = Logs(repository.Harness);

        var refused = await logs.CheckAsync(target, ["dssharness"], repository.Path, Token);

        Assert.Equal(
            leads switch
            {
                "file" => $"--output-logs names '{target}', whose directory '{link}' is a link to a file; name a file in a directory that is there or can be made. Nothing was started.",
                "nowhere" => $"--output-logs names '{target}', whose directory '{link}' is a link that leads to nothing; name a file in a directory that is there or can be made. Nothing was started.",
                _ => $"--output-logs names '{target}', inside the work tree '{root}' of the repository's main checkout or an agent's, which does not ignore it: it would be handed to the run's agents as uncommitted state; name a path outside the tree or one git ignores. Nothing was started.",
            },
            refused);
        Assert.Null(logs.Target);
        Assert.False(File.Exists(target));
    }

    /// <summary>
    /// A zip named by what Windows takes no file by - a '*' the shell passed through - is the command line's to put right, a
    /// usage error (10) in the words of the system's refusal with nothing started and no target held, as the one owner of a
    /// look that failed tells it for every option naming a file (<see cref="KnownCauses.Unwalked(Exception, int, Func{string, string})"/>),
    /// never a file failure the harness met (16), which the look's failure alone once made it, nor a refusal (13) of what the
    /// path is. Windows' alone: Linux and macOS take '*' in a name; <see cref="AZipNamedByTextNoPlatformExpresses_IsAUsageError_NothingStarted"/>
    /// holds the same rule everywhere.
    /// </summary>
    [Fact]
    public async Task AZipNamedByWhatTheSystemTakesNoFileBy_IsAUsageError_NothingStarted()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows refuses '*' in a file's name.");

        var (repository, _) = await FlowServiceTests.RepositoryAsync(Paused);
        using var disposed = repository;
        using var outside = new TempDirectory();
        var target = outside.Combine("a*b.zip");
        var refusedByTheSystem = Assert.ThrowsAny<IOException>(() => File.GetAttributes(target));
        var logs = Logs(repository.Harness);

        var raised = await Assert.ThrowsAsync<HarnessException>(() => logs.CheckAsync(target, ["dssharness"], repository.Path, Token));

        Assert.Equal(
            (HarnessExit.UsageError, $"--output-logs names '{target}', which could not be looked at: {ReportText.Sentence(refusedByTheSystem.Message).TrimEnd('.')}; name a file that can be written. Nothing was started."),
            (raised.ExitCode, raised.Message));
        Assert.Null(logs.Target);
        Assert.False(logs.HasAny);
    }

    /// <summary>
    /// A zip named through a link on its way that leads to itself is the command line's to put right as a name the system
    /// takes no file by is, a usage error (10) with nothing started and no target held, in the same words on every system:
    /// the link is found by the harness's own walk of the path's links, which meets the link it still follows
    /// (<see cref="LookedFiles.KindOfNamed"/>, <see cref="LinkCycleException"/>), never by the system's answer alone -
    /// Windows answers a look through such a link as no file there, Linux and macOS in their own word, ELOOP. Red on Windows
    /// where the look is the system's alone (its way then refused in other words, at the directory), and on Linux and macOS,
    /// where the system's word is said in place of the walk's. Skipped only where the system makes no such link.
    /// </summary>
    [Fact]
    public async Task AZipNamedThroughALinkThatLeadsRound_IsAUsageError_NothingStarted()
    {
        var (repository, _) = await FlowServiceTests.RepositoryAsync(Paused);
        using var disposed = repository;
        using var outside = new TempDirectory();
        var round = outside.Combine("round");
        TestLinks.OrSkip(() => Directory.CreateSymbolicLink(round, round));
        var target = Path.Combine(round, "r1.zip");
        var walked = Assert.Throws<LinkCycleException>(() => repository.Harness.FileSystem.ResolveLinks(target));
        var logs = Logs(repository.Harness);

        var raised = await Assert.ThrowsAsync<HarnessException>(() => logs.CheckAsync(target, ["dssharness"], repository.Path, Token));

        Assert.Equal(
            (HarnessExit.UsageError, $"--output-logs names '{target}', which could not be looked at: {ReportText.Sentence(walked.Message).TrimEnd('.')}; name a file that can be written. Nothing was started."),
            (raised.ExitCode, raised.Message));
        Assert.IsType<LinkCycleException>(raised.InnerException);
        Assert.Null(logs.Target);
        Assert.False(logs.HasAny);
        Assert.Contains(
            Prose.Words("a link on its way that leads round, found by the harness's own walk of the links on every system - is a usage error (10)"),
            Prose.Document("README.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The look at a zip answered in this system's own word for links that lead round - ELOOP on Linux and macOS,
    /// ERROR_CANT_RESOLVE_FILENAME on Windows, each as .NET carries it in the error's HRESULT - is a usage error (10) with
    /// nothing started, as the system's word met through a real link is
    /// (<see cref="AZipNamedThroughALinkThatLeadsRound_IsAUsageError_NothingStarted"/>): read by the file-system layer's one
    /// owner of the question on every system (<see cref="HeldDirectory.LeadsRound"/>), never a file failure the harness met.
    /// </summary>
    [Fact]
    public async Task AZipLookedAtInTheSystemsWordForLinksThatLeadRound_IsAUsageError_NothingStarted()
    {
        var (repository, _) = await FlowServiceTests.RepositoryAsync(Paused);
        using var disposed = repository;
        using var outside = new TempDirectory();
        var target = outside.Combine("r1.zip");
        var met = OperatingSystem.IsWindows()
            ? new IOException("The name of the file cannot be resolved by the system.", WindowsHolds.HResultOf(1921))
            : new IOException("Too many levels of symbolic links", UnixErrors.Loop);
        var logs = Logs(repository.Harness, new MeetsOn(repository.Harness.FileSystem, nameof(IFileSystem.KindOf), target, met));

        var raised = await Assert.ThrowsAsync<HarnessException>(() => logs.CheckAsync(target, ["dssharness"], repository.Path, Token));

        Assert.Equal(
            (HarnessExit.UsageError, $"--output-logs names '{target}', which could not be looked at: {ReportText.Sentence(met.Message).TrimEnd('.')}; name a file that can be written. Nothing was started."),
            (raised.ExitCode, raised.Message));
        Assert.Null(logs.Target);
        Assert.False(logs.HasAny);
    }

    /// <summary>
    /// A zip named by text no platform expresses as a path - a NUL in it - or by a name longer than the system holds, met as
    /// the path itself or a directory on its way is looked at, is the command line's to put right as a name the system takes
    /// no file by is (<see cref="AZipNamedByWhatTheSystemTakesNoFileBy_IsAUsageError_NothingStarted"/>): one rule of all of
    /// them at each place, the asker's path (<see cref="KnownCauses.Unwalked(Exception, int, Func{string, string})"/>), a
    /// usage error (10) with nothing started and no target held, never a refusal (13) of what the path is nor a file failure
    /// the harness met (16). The architecture says so.
    /// </summary>
    /// <param name="where">Where the path fails: <c>text</c>, its text; <c>target</c>, the look at it; <c>way</c>, the look at its directory.</param>
    [Theory]
    [InlineData("text")]
    [InlineData("target")]
    [InlineData("way")]
    public async Task AZipNamedByTextNoPlatformExpresses_IsAUsageError_NothingStarted(string where)
    {
        var (repository, _) = await FlowServiceTests.RepositoryAsync(Paused);
        using var disposed = repository;
        using var outside = new TempDirectory();
        var directory = outside.Combine("logs");
        var named = where == "text" ? "a\0b.zip" : Path.Combine(directory, "r1.zip");
        Exception met = where == "text"
            ? Assert.Throws<ArgumentException>(() => Path.GetFullPath(named, repository.Path))
            : new PathTooLongException("the name is longer than this system holds");
        var logs = Logs(
            repository.Harness,
            where == "text" ? repository.Harness.FileSystem : new MeetsOn(repository.Harness.FileSystem, nameof(IFileSystem.KindOf), where == "target" ? named : directory, met));

        var raised = await Assert.ThrowsAsync<HarnessException>(() => logs.CheckAsync(named, ["dssharness"], repository.Path, Token));

        var why = ReportText.Sentence(met.Message).TrimEnd('.');
        Assert.Equal(
            (HarnessExit.UsageError, where switch
            {
                "text" => $"--output-logs names '{named}', which is no path a file can be written at: {why}; name a file. Nothing was started.",
                "target" => $"--output-logs names '{named}', which could not be looked at: {why}; name a file that can be written. Nothing was started.",
                _ => $"--output-logs names '{named}', whose directory '{directory}' could not be looked at: {why}; name a file in a directory that can be. Nothing was started.",
            }),
            (raised.ExitCode, raised.Message));
        Assert.Null(logs.Target);
        Assert.False(logs.HasAny);
        Assert.Contains(
            Prose.Words(
                "a path no file can be at - text the platform cannot express, a name the system takes no file by, a link on its way that "
                + "leads round - is the command line's, a usage error (10), as for every option naming a file (`KnownCauses.Unwalked`)"),
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// What the harness meets on the zip's way is no refusal of the path: the path itself that could not be looked at, a
    /// directory on its way that could not be, its directory that could not be made, and a work tree's configuration git
    /// reads to say whether the tree is the run's that the disk would not give - its git directory, which that configuration
    /// is read through, refused as it is held - all end in the code of a file failure the
    /// harness met, through the one owner of each - in words that say what was asked and that nothing was started, the
    /// failure kept as the cause - and hold no target.
    /// </summary>
    [Theory]
    [InlineData("target")]
    [InlineData("way")]
    [InlineData("made")]
    [InlineData("tree")]
    public async Task AZipsWayTheDiskWouldNotGive_EndsInTheCodeOfAFileFailure_SayingNothingWasStarted(string where)
    {
        var (repository, _) = await FlowServiceTests.RepositoryAsync(Paused);
        using var disposed = repository;
        using var outside = new TempDirectory();
        await repository.Harness.InitializeGitRepositoryAsync(outside.Path, Token);
        var directory = outside.Combine("logs");
        var target = Path.Combine(directory, "r1.zip");
        var met = new IOException("the device is not ready");
        IFileSystem fileSystem = where switch
        {
            "target" => new MeetsOn(repository.Harness.FileSystem, nameof(IFileSystem.KindOf), target, met),
            "way" => new MeetsOn(repository.Harness.FileSystem, nameof(IFileSystem.KindOf), directory, met),
            "made" => new MeetsOn(repository.Harness.FileSystem, nameof(IFileSystem.CreateDirectory), directory, met),
            _ => new MeetsOn(repository.Harness.FileSystem, nameof(IFileSystem.Hold), Path.Combine(outside.Path, ".git"), met),
        };
        var logs = Logs(repository.Harness, fileSystem);

        var raised = await Assert.ThrowsAsync<HarnessException>(() => logs.CheckAsync(target, ["dssharness"], repository.Path, Token));

        Assert.Equal(HarnessExit.FileFailed, raised.ExitCode);
        Assert.Equal(
            where switch
            {
                "target" => $"--output-logs names '{target}', which could not be looked at: the device is not ready; name a file that can be written. Nothing was started.",
                "way" => $"--output-logs names '{target}', whose directory '{directory}' could not be looked at: the device is not ready; name a file in a directory that can be. Nothing was started.",
                "made" => $"--output-logs names '{target}', whose directory '{directory}' could not be made: the device is not ready; name a file in a directory that can be. Nothing was started.",
                _ => $"--output-logs names '{target}', and git could not say whether a work tree holds it unignored: {raised.InnerException!.Message.TrimEnd('.')}; name a path outside every work tree, or one git ignores. Nothing was started.",
            },
            raised.Message);

        // The failure the disk gave is the cause, never a word of the path's: the tree's own reader says it first, in its code.
        if (where == "tree")
        {
            var read = Assert.IsType<HarnessException>(raised.InnerException);
            Assert.Equal(HarnessExit.FileFailed, read.ExitCode);
            Assert.Same(met, read.InnerException);
        }
        else
        {
            Assert.Same(met, raised.InnerException);
        }

        Assert.Null(logs.Target);
        Assert.False(logs.HasAny);
        Assert.False(Directory.Exists(directory));
    }

    /// <summary>
    /// Through a command's session, a zip's directory the disk would not make ends the command before anything runs - the
    /// body never reached - in the code of a file failure the harness met, never as a refusal of the path, in the command's
    /// own shape, naming no zip.
    /// </summary>
    [Fact]
    public async Task AZipsDirectoryTheDiskWouldNotMake_EndsTheCommandInTheCodeOfAFileFailure_BeforeAnythingRuns()
    {
        var (repository, _) = await FlowServiceTests.RepositoryAsync(Paused);
        using var disposed = repository;
        using var outside = new TempDirectory();
        var directory = outside.Combine("logs");
        var target = Path.Combine(directory, "r1.zip");
        var reached = false;

        var ended = await SessionAsync(
            Options(FlowService.AnswerCommand, repository.Path, target, json: true),
            (_, _) =>
            {
                reached = true;
                return Task.FromResult(CommandOutcome.Ok("answered"));
            },
            services => services.Replace(ServiceDescriptor.Singleton<IFileSystem>(provider
                => new MeetsOn(new PhysicalFileSystem(provider.GetRequiredService<IFilePermissions>()), nameof(IFileSystem.CreateDirectory), directory, new IOException("no room is left on the device")))));

        Assert.False(reached);
        Assert.Equal(HarnessExit.FileFailed, ended.Completion.ExitCode);

        var document = JsonNode.Parse(ended.Output)!;
        var summary = $"--output-logs names '{target}', whose directory '{directory}' could not be made: no room is left on the device; name a file in a directory that can be. Nothing was started.";
        Assert.Equal((HarnessExit.FileFailed, summary), (document["exitCode"]!.GetValue<int>(), document["summary"]!.GetValue<string>()));
        Assert.Null(document["records"]?["outputLogs"]);
        Assert.Equal([$"answer-orchestrator: FAIL - {summary}"], ended.Error);
        Assert.False(Directory.Exists(directory));
    }

    /// <summary>
    /// Where the repository's orchestrators lead cannot be told past a place, the path is not weighed against them as spelled -
    /// a zip written inside them through a link would pass - but raised as the walk raised it, naming the place.
    /// </summary>
    [Fact]
    public async Task OrchestratorsUntoldPastAPlace_AreRaisedAsTheZipsPathIsChecked_NeverWeighedAsSpelt()
    {
        var (repository, _) = await FlowServiceTests.RepositoryAsync(Paused);
        using var disposed = repository;
        using var outside = new TempDirectory();
        var layout = (await repository.Harness.RepositoryLocator.LocateAsync(repository.Path, Token))!;
        var target = Path.Combine(outside.Path, "logs.zip");
        var untold = new UntoldPast(repository.Harness.FileSystem, layout.OrchestratorsDirectory);
        var logs = Logs(repository.Harness, untold);

        var raised = await Assert.ThrowsAsync<UntoldPathException>(() => logs.CheckAsync(target, ["dssharness"], repository.Path, Token));

        Assert.Same(Assert.Single(untold.Raised), raised);
        Assert.Equal(untold.Message(layout.OrchestratorsDirectory), raised.Message);
        Assert.Null(logs.Target);
    }

    /// <summary>
    /// Where the directory the zip would be written in leads cannot be told past a place, whether a work tree of the run's
    /// holds it unignored is never taken for a question git could not answer, refused as such, but raised as the walk
    /// raised it, naming the place.
    /// </summary>
    [Fact]
    public async Task AZipsDirectoryUntoldPastAPlace_IsRaisedAsItsTreeIsAsked_NeverAQuestionGitCouldNotAnswer()
    {
        var (repository, _) = await FlowServiceTests.RepositoryAsync(Paused);
        using var disposed = repository;
        using var outside = new TempDirectory();
        var target = Path.Combine(outside.Path, "logs.zip");
        var untold = new UntoldOn(repository.Harness.FileSystem, nameof(IFileSystem.KindOf), outside.Path);
        var logs = Logs(repository.Harness, untold);

        var raised = await Assert.ThrowsAsync<UntoldPathException>(() => logs.CheckAsync(target, ["dssharness"], repository.Path, Token));

        Assert.Same(Assert.Single(untold.Raised), raised);
        Assert.Null(logs.Target);
    }

    /// <summary>
    /// A path inside the repository's main checkout or one of its agents' trees, where that tree does not ignore it, is
    /// refused before anything runs - the zip would be one of the tree's uncommitted files, handed to every agent a run of
    /// it makes - whether it is there yet or not, its directory made or not, and where the tree tracks it, though its ignore
    /// rules match it; one the tree ignores is the zip's, and so is one in a work tree of another repository, which no run
    /// of this one hands or folds from.
    /// </summary>
    [Fact]
    public async Task APathInAWorkTreeThatDoesNotIgnoreIt_IsRefused_SayingNothingWasStarted()
    {
        var (repository, _) = await FlowServiceTests.RepositoryAsync(Paused);
        using var disposed = repository;
        var tree = repository.Path;
        repository.Tree.WriteFile("tracked.zip", "tracked\n");
        await repository.Harness.CommitAllAsync(tree, "a tracked zip", Token);
        repository.Tree.WriteFile(".gitignore", "*.zip\nignored/\n");
        await repository.Harness.CommitAllAsync(tree, "ignore zips", Token);
        var root = await repository.Harness.GitClient.GetRepositoryRootAsync(tree, Token);

        // An agent's tree: a repository of its own, which names the main checkout as its own.
        var agent = Path.Combine(new HarnessLayout(root!, root!).WorktreesDirectoryUnder(OrchestrationKit.Settings.Root), "r1", "a1");
        Directory.CreateDirectory(Path.GetDirectoryName(agent)!);
        Assert.Null((await new DssHarness.Core.Worktrees.AgentRepositories(repository.Harness.GitClient, repository.Harness.FileSystem)
            .MakeAsync(root!, DssHarness.Core.Worktrees.WorktreeAddress.Nested("r1", "a1"), agent, Token)).Failure);

        foreach (var (refused, inTree) in new[] { (Path.Combine(tree, "r1.log"), root), (Path.Combine(tree, "not", "made", "yet.log"), root), (Path.Combine(tree, "tracked.zip"), root), (Path.Combine(agent, "r1.log"), agent) })
        {
            var logs = Logs(repository.Harness);

            Assert.Equal(
                $"--output-logs names '{refused}', inside the work tree '{inTree}' of the repository's main checkout or an agent's, which does not ignore it: it would be handed to the run's agents as uncommitted state; name a path outside the tree or one git ignores. Nothing was started.",
                await logs.CheckAsync(refused, ["dssharness"], tree, Token));
            Assert.Null(logs.Target);
        }

        Assert.False(Directory.Exists(Path.Combine(tree, "not")));

        // Another repository's work tree - dotfiles kept at the home, another project's checkout - is none of the run's.
        using var other = new TempDirectory();
        await repository.Harness.InitializeGitRepositoryAsync(other.Path, Token);

        foreach (var kept in new[] { Path.Combine(tree, "r1.zip"), Path.Combine(tree, "ignored", "deep", "r1.log"), Path.Combine(other.Path, "Downloads", "r1.log") })
        {
            var logs = Logs(repository.Harness);

            Assert.Null(await logs.CheckAsync(kept, ["dssharness"], tree, Token));
            Assert.Equal(kept, logs.Target);
        }
    }

    /// <summary>
    /// A path in a work tree the locator of a tree's repository refuses to run anything from - a worktree of another
    /// project's bare repository, which has no main checkout - is none a run of this repository hands or folds from, and
    /// takes the zip: whose tree it is is asked of git's common directory and the agent's mark, never of that refusal. A
    /// worktree git keeps of the run's own main checkout shares its common directory, and is the run's.
    /// </summary>
    [Fact]
    public async Task APathInAWorktreeOfABareRepository_TakesTheZip_AndOneInAWorktreeOfTheRunsCheckoutIsRefused()
    {
        var (repository, _) = await FlowServiceTests.RepositoryAsync(Paused);
        using var disposed = repository;
        var tree = repository.Path;

        // Another project kept as a bare repository, worked on in a worktree of it.
        using var other = new TempDirectory();
        var project = other.Combine("project");
        var bare = other.Combine("project.git");
        var worktree = other.Combine("work");
        Directory.CreateDirectory(project);
        await repository.Harness.InitializeGitRepositoryAsync(project, Token);
        File.WriteAllText(Path.Combine(project, "README.md"), "another project\n");
        await repository.Harness.CommitAllAsync(project, "another project", Token);
        await repository.Harness.RunGitAsync(other.Path, ["clone", "--quiet", "--bare", project, bare], Token);
        await repository.Harness.RunGitAsync(other.Path, ["--git-dir", bare, "worktree", "add", "--quiet", "--detach", worktree], Token);
        await Assert.ThrowsAsync<HarnessException>(async () => await repository.Harness.RepositoryLocator.LocateAsync(worktree, Token));

        var kept = Path.Combine(worktree, "logs", "r1.zip");
        var keeping = Logs(repository.Harness);

        Assert.Null(await keeping.CheckAsync(kept, ["dssharness"], tree, Token));
        Assert.Equal(kept, keeping.Target);

        // A worktree of the run's own checkout shares its git, and is handed to the run as any tree of the checkout is.
        var linked = other.Combine("linked");
        await repository.Harness.RunGitAsync(tree, ["worktree", "add", "--quiet", "--detach", linked], Token);
        var linkedRoot = await repository.Harness.GitClient.GetRepositoryRootAsync(linked, Token);
        var refused = Path.Combine(linked, "r1.log");
        var refusing = Logs(repository.Harness);

        Assert.Equal(
            $"--output-logs names '{refused}', inside the work tree '{linkedRoot}' of the repository's main checkout or an agent's, which does not ignore it: it would be handed to the run's agents as uncommitted state; name a path outside the tree or one git ignores. Nothing was started.",
            await refusing.CheckAsync(refused, ["dssharness"], tree, Token));
        Assert.Null(refusing.Target);
    }

    /// <summary>
    /// Where the system takes one letter case for another, a path spelt in another case is in the run's places, by the one
    /// rule of whether two paths are one place (<see cref="PathCase.Compared"/>): one inside the repository's
    /// orchestrators is refused, and an agent's tree whose mark names the run's main checkout in another case is the
    /// run's, a path in it that it does not ignore refused.
    /// </summary>
    [Fact]
    public async Task APathSpeltInAnotherCase_IsInTheRunsPlaces_WhereTheSystemTakesOneCaseForAnother()
    {
        Assert.SkipUnless(PathCase.Compared == StringComparison.OrdinalIgnoreCase, "Only a system that takes one letter case for another holds one place spelt in two cases.");

        var (repository, _) = await FlowServiceTests.RepositoryAsync(Paused);
        using var disposed = repository;
        var tree = repository.Path;
        var layout = (await repository.Harness.RepositoryLocator.LocateAsync(tree, Token))!;
        var inside = Path.Combine(Path.GetDirectoryName(layout.OrchestratorsDirectory)!, Path.GetFileName(layout.OrchestratorsDirectory).ToUpperInvariant(), "logs.zip");
        var logs = Logs(repository.Harness);

        Assert.Equal(
            $"--output-logs names '{inside}', inside '{layout.OrchestratorsDirectory}', where every run keeps its own records; name a file outside it. Nothing was started.",
            await logs.CheckAsync(inside, ["dssharness"], tree, Token));

        // An agent's tree whose mark names the run's main checkout spelt in another case.
        var root = (await repository.Harness.GitClient.GetRepositoryRootAsync(tree, Token))!;
        var agent = Path.Combine(new HarnessLayout(root, root).WorktreesDirectoryUnder(OrchestrationKit.Settings.Root), "r1", "a1");
        Directory.CreateDirectory(Path.GetDirectoryName(agent)!);
        Assert.Null((await new DssHarness.Core.Worktrees.AgentRepositories(repository.Harness.GitClient, repository.Harness.FileSystem)
            .MakeAsync(root, DssHarness.Core.Worktrees.WorktreeAddress.Nested("r1", "a1"), agent, Token)).Failure);
        await repository.Harness.RunGitAsync(agent, ["config", "--file", Path.Combine(agent, ".git", "config"), AgentRepositoryMark.MainCheckoutKey, root.ToUpperInvariant()], Token);
        var refused = Path.Combine(agent, "r1.log");
        var refusing = Logs(repository.Harness);

        Assert.Equal(
            $"--output-logs names '{refused}', inside the work tree '{agent}' of the repository's main checkout or an agent's, which does not ignore it: it would be handed to the run's agents as uncommitted state; name a path outside the tree or one git ignores. Nothing was started.",
            await refusing.CheckAsync(refused, ["dssharness"], tree, Token));
    }

    /// <summary>A relative path is read from the directory the process stands in, whose directories on the way are made.</summary>
    [Fact]
    public async Task ARelativePath_IsReadFromTheDirectoryTheProcessStandsIn_ItsDirectoryMade()
    {
        var (repository, _) = await FlowServiceTests.RepositoryAsync(Paused);
        using var disposed = repository;
        using var outside = new TempDirectory();
        repository.Harness.ProcessContext.Fixed = outside.Path;
        var logs = Logs(repository.Harness);

        Assert.Null(await logs.CheckAsync(Path.Combine("sub", "logs.zip"), ["dssharness"], repository.Path, Token));

        Assert.Equal(outside.Combine("sub", "logs.zip"), logs.Target);
        Assert.True(Directory.Exists(outside.Combine("sub")));
        Assert.True(logs.HasAny);
        Assert.Equal($"outputLogs: {outside.Combine("sub", "logs.zip")}", logs.Line);
    }

    /// <summary>A key store or a dotenv file, by its name alone: the tool's own slots' names, .env.* and *.env, in any case.</summary>
    [Theory]
    [InlineData(".env", true)]
    [InlineData(".ENV", true)]
    [InlineData(".secrets", true)]
    [InlineData(".key", true)]
    [InlineData(".env.local", true)]
    [InlineData("keys.env", true)]
    [InlineData("Prod.Env", true)]
    [InlineData("env", false)]
    [InlineData("venv", false)]
    [InlineData("environment.md", false)]
    [InlineData("key", false)]
    [InlineData("secrets.json", false)]
    public void AKeyStore_IsKnownByItsName(string name, bool keyStore)
        => Assert.Equal(keyStore, FlowOutputLogs.IsKeyStore(name));

    /// <summary>
    /// The capture keeps every line the console writes, in order, its --json answer apart, and changes nothing the console
    /// prints: the console teed writes exactly what it writes alone.
    /// </summary>
    [Fact]
    public void TheCapture_KeepsEveryLineTheConsoleWrites_AndChangesNothingItPrints()
    {
        var (plainOut, plainError, teedOut, teedError) = (new StringWriter(), new StringWriter(), new StringWriter(), new StringWriter());
        var capture = new OutputCapture(verbose: false);
        IHarnessOutput plain = new ConsoleHarnessOutput(plainOut, plainError, verbose: false);
        IHarnessOutput teed = new CapturedHarnessOutput(new ConsoleHarnessOutput(teedOut, teedError, verbose: false), capture);

        foreach (var output in new[] { plain, teed })
        {
            output.Info(FlowService.RunCommand, "one");
            output.Warn(FlowService.RunCommand, "two");

            using (output.DataOnly())
            {
                Assert.True(output.IsDataOnly);
                output.Info(FlowService.RunCommand, "three");
                output.Data("""{"a":1}""");
            }

            output.Fail(FlowService.RunCommand, "four");
        }

        Assert.Equal(plainOut.ToString(), teedOut.ToString());
        Assert.Equal(plainError.ToString(), teedError.ToString());

        var lines = new[] { "run-orchestrator: one", "run-orchestrator: WARN - two", "run-orchestrator: three", """{"a":1}""", "run-orchestrator: FAIL - four" };
        Assert.Equal(lines, capture.Captured(json: false).Lines);
        Assert.Null(capture.Captured(json: false).Document);

        var answered = capture.Captured(json: true);
        Assert.Equal("""{"a":1}""", answered.Document);
        Assert.Equal(lines.Where(line => line != """{"a":1}"""), answered.Lines);
    }

    /// <summary>
    /// A session asked for its output logs writes the zip as it ends, with what the command printed - its document whole,
    /// and every line - named as the last line naming its records and in its document's records.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ASessionsZip_HoldsWhatItPrinted_NamedLastAmongItsRecords_AndInItsDocument(bool json)
    {
        using var scene = await PausedAsync();
        using var outside = new TempDirectory();
        var zip = outside.Combine("logs.zip");

        var ended = await SessionAsync(
            Options(FlowService.ResumeCommand, scene.Repository.Path, zip, json),
            (scope, _) =>
            {
                scope.Services.GetRequiredService<FlowRunReached>().Reach(scene.Layout, scene.Run);
                scope.Services.GetRequiredService<FlowRunReached>().Masked(new SessionMasks());
                return Task.FromResult(new CommandOutcome(FlowExit.Paused, "r1 is paused on q1", ["events: e.jsonl"]) { Data = json ? ["""{"exitCode":1,"records":{"events":"e.jsonl"}}"""] : [] });
            });

        Assert.Equal(FlowExit.Paused, ended.Completion.ExitCode);

        var manifest = Manifest(zip);
        Assert.Equal("r1", manifest["run"]!["name"]!.GetValue<string>());
        Assert.Equal(FlowExit.Paused, manifest["exitCode"]!.GetValue<int>());

        if (json)
        {
            var document = JsonNode.Parse(ended.Output)!;
            Assert.Equal("""{"events":"e.jsonl","outputLogs":"__ZIP__"}""".Replace("__ZIP__", zip.Replace("\\", "\\\\", StringComparison.Ordinal), StringComparison.Ordinal), document["records"]!.ToJsonString());
            Assert.True(JsonNode.DeepEquals(document, manifest["output"]!["document"]));
            Assert.Equal(ended.Error, Values(manifest["output"]!["lines"]!));
            Assert.Equal(["resume-orchestrator: events: e.jsonl", $"resume-orchestrator: outputLogs: {zip}", "resume-orchestrator: FAIL - r1 is paused on q1"], ended.Error);
        }
        else
        {
            Assert.Equal([.. Lines(ended.Output), .. ended.Error], Values(manifest["output"]!["lines"]!));
            Assert.Equal(["resume-orchestrator: events: e.jsonl", $"resume-orchestrator: outputLogs: {zip}", "resume-orchestrator: FAIL - r1 is paused on q1"], [.. Lines(ended.Output), .. ended.Error]);
        }
    }

    /// <summary>
    /// A crash the body throws still leaves the zip, the run it reached in it and the failure among its lines - named in a
    /// line of its own before the line the command ends on - and ends as a defect does.
    /// </summary>
    [Fact]
    public async Task ACrash_StillLeavesTheZip_WithTheRunItReached_AndEndsAsADefect()
    {
        using var scene = await PausedAsync();
        using var outside = new TempDirectory();
        var zip = outside.Combine("logs.zip");

        var ended = await SessionAsync(
            Options(FlowService.RunCommand, scene.Repository.Path, zip, json: false),
            (scope, _) =>
            {
                scope.Services.GetRequiredService<FlowRunReached>().Reach(scene.Layout, scene.Run);
                scope.Services.GetRequiredService<FlowRunReached>().Masked(new SessionMasks());
                throw new InvalidOperationException("the engine met a defect");
            });

        Assert.Equal(HarnessExit.InternalError, ended.Completion.ExitCode);

        var manifest = Manifest(zip);
        Assert.Equal((HarnessExit.InternalError, "Unexpected InvalidOperationException: the engine met a defect.", "r1"), (manifest["exitCode"]!.GetValue<int>(), manifest["summary"]!.GetValue<string>(), manifest["run"]!["name"]!.GetValue<string>()));
        Assert.Equal([.. Lines(ended.Output), .. ended.Error], Values(manifest["output"]!["lines"]!));
        Assert.Equal([$"run-orchestrator: outputLogs: {zip}"], Lines(ended.Output));
        Assert.Equal(["run-orchestrator: FAIL - Unexpected InvalidOperationException: the engine met a defect."], ended.Error);
    }

    /// <summary>
    /// A session of a run begins the mask its records are kept through with every secret its configuration appoints that the
    /// key slot answers, and the zip is held to that mask - never to the configuration read again at the end, which may no
    /// longer read: a secret typed on the command line is masked in the manifest though the configuration was broken before
    /// the zip was written.
    /// </summary>
    [Fact]
    public async Task ASessionsZip_IsHeldToTheMaskItsSessionBegan_NeverToTheConfigurationReadAgain()
    {
        const string Anthropic = "test-anthropic-value-0123456789";
        var agents = DssHarness.Core.Agents.AgentProviderTemplates.Read();
        var (repository, _) = await FlowServiceTests.RepositoryAsync(Paused, new HarnessConfig
        {
            Workflows = [FlowServiceTests.Workflow],
            Defaults = new() { AgentTier = agents.AgentTier },
            Providers = [.. agents.Providers],
            TierConfig = new Dictionary<string, List<string>>(agents.TierConfig, StringComparer.OrdinalIgnoreCase),
        });
        using var disposed = repository;
        using var outside = new TempDirectory();
        var slot = repository.Tree.WriteFile(".harness-config/workflows/.env/keys.env", $"ANTHROPIC_API_KEY={Anthropic}\n");
        repository.Harness.FilePermissions.ProtectSecret(slot);
        var zip = outside.Combine("logs.zip");
        var config = Path.Combine(repository.Path, HarnessLayout.DirectoryName, HarnessLayout.ConfigFileName);

        var ended = await SessionAsync(
            new SessionOptions
            {
                Command = FlowService.RunCommand,
                Directory = repository.Path,
                Prompting = false,
                Document = DocumentKind.None,
                OutputLogs = new OutputLogsRequest(zip, ["dssharness", FlowService.RunCommand, FlowServiceTests.Workflow, "--input", $"request={Anthropic}"]),
            },
            async (scope, token) =>
            {
                var outcome = await scope.Use<IFlowService>().RunAsync(scope.Directory, FlowServiceTests.Workflow, run: "r1", inputs: null, json: false, cancellationToken: token);
                File.WriteAllText(config, "{ not json");
                return outcome;
            });

        Assert.Equal(FlowExit.Paused, ended.Completion.ExitCode);

        var manifest = Manifest(zip);
        Assert.Equal("request=***", manifest["commandLine"]![4]!.GetValue<string>());
        Assert.Equal("""{"secrets":1}""", manifest["mask"]!.ToJsonString());
        Assert.DoesNotContain(Entries(zip), entry => entry.Bytes.AsSpan().IndexOf(Encoding.UTF8.GetBytes(Anthropic)) >= 0);
    }

    /// <summary>
    /// A start refused before any run exists still writes the zip: the manifest, with no run, and the command's output; and
    /// so does a command refused before its directory could be read, which finds no repository and so no configuration.
    /// </summary>
    [Fact]
    public async Task ARefusedStart_StillWritesTheManifest_AndItsOutput_WithNoRun()
    {
        var (repository, _) = await FlowServiceTests.RepositoryAsync(Paused);
        using var disposed = repository;
        using var outside = new TempDirectory();
        var zip = outside.Combine("logs.zip");

        var refused = await SessionAsync(
            Options(FlowService.RunCommand, repository.Path, zip, json: true),
            (scope, token) => scope.Use<IFlowService>().RunAsync(scope.Directory, "nope", run: null, inputs: null, json: true, cancellationToken: token));

        var manifest = Manifest(zip);
        Assert.Equal(refused.Completion.ExitCode, manifest["exitCode"]!.GetValue<int>());
        Assert.NotEqual(HarnessExit.Success, refused.Completion.ExitCode);
        Assert.Null(manifest["run"]);
        Assert.Equal([FlowOutputLogs.ConfigName, FlowOutputLogs.ManifestName], Entries(zip).Select(entry => entry.Name));
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(refused.Output), manifest["output"]!["document"]));
        Assert.Equal(refused.Error, Values(manifest["output"]!["lines"]!));
        Assert.False(Directory.Exists(Path.Combine(repository.Path, HarnessLayout.OrchestratorsDirectoryName, "r1")));

        var nowhere = outside.Combine("nowhere.zip");
        var missing = outside.Combine("not-there");
        var unread = await SessionAsync(Options(FlowService.RunCommand, missing, nowhere, json: false), (_, _) => throw new InvalidOperationException("never reached"));

        Assert.Equal(HarnessExit.UsageError, unread.Completion.ExitCode);

        var unreadManifest = Manifest(nowhere);
        Assert.Equal(
            (HarnessExit.UsageError, (string?)null, "no repository was found", """{"secrets":0,"whyNone":"no repository was found, so no configuration appoints a secret"}"""),
            (unreadManifest["exitCode"]!.GetValue<int>(), unreadManifest["directory"]?.GetValue<string>(), unreadManifest["config"]!.GetValue<string>(), unreadManifest["mask"]!.ToJsonString()));
        Assert.Equal([FlowOutputLogs.ManifestName], Entries(nowhere).Select(entry => entry.Name));
        Assert.Equal([$"run-orchestrator: outputLogs: {nowhere}", $"run-orchestrator: FAIL - Directory '{missing}' does not exist."], [.. Lines(unread.Output), .. unread.Error]);
    }

    /// <summary>
    /// A --directory whose way holds a link that cannot be told past a place is refused (13) naming the place, as every such
    /// place is, and the command stops as for any other problem with its directory: the zip --output-logs asks for is held
    /// before it stops and written at its end, saying the refusal - never lost to an end raised before the zip was held.
    /// </summary>
    [Fact]
    public async Task ADirectoryWhoseWayCannotBeToldPastAPlace_IsRefusedNamingIt_TheZipWritten()
    {
        using var outside = new TempDirectory();
        var zip = outside.Combine("logs.zip");
        var linked = outside.Combine("linked");
        var place = new UntoldPathException(linked, outside.Combine("locked"), "is a directory this process may not look in");

        var ended = await SessionAsync(
            Options(FlowService.RunCommand, linked, zip, json: false),
            (_, _) => throw new InvalidOperationException("never reached"),
            services => services.Replace(ServiceDescriptor.Singleton<IFileSystem>(provider => new LinkUntoldAt(new PhysicalFileSystem(provider.GetRequiredService<IFilePermissions>()), linked, place))));

        Assert.Equal(HarnessExit.Refused, ended.Completion.ExitCode);
        Assert.Equal(HarnessExit.Refused, Manifest(zip)["exitCode"]!.GetValue<int>());
        Assert.Equal([$"run-orchestrator: outputLogs: {zip}", $"run-orchestrator: FAIL - {KnownCauses.Meaning(place).Message}"], [.. Lines(ended.Output), .. ended.Error]);
    }

    /// <summary>
    /// A current directory that cannot be read - a shell standing in a directory since removed - is read only for a path
    /// relative to it, through its one owner (<see cref="CurrentDirectory.Read"/>): a whole zip path is held and written
    /// whatever it is, the command stopping as its directory's problem in that owner's code and words where none was asked
    /// for, and running its body where a whole one was; a relative zip path is that owner's failure, in its code and words,
    /// said to have started nothing, nothing held. Red where the zip's path reads the current directory whatever it is, or
    /// the failure does not say nothing was started, as every other refusal of the path does.
    /// </summary>
    /// <param name="directory">Whether a whole <c>--directory</c> is given.</param>
    /// <param name="relative">Whether the zip's path is relative.</param>
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task ACurrentDirectoryThatCannotBeRead_IsReadOnlyForARelativeZipPath(bool directory, bool relative)
    {
        var (repository, _) = await FlowServiceTests.RepositoryAsync(Paused);
        using var disposed = repository;
        using var outside = new TempDirectory();
        var zip = relative ? "logs.zip" : outside.Combine("logs.zip");
        var options = Options(FlowService.RunCommand, repository.Path, zip, json: false) with { Directory = directory ? repository.Path : null };
        var ran = false;
        var owner = (string option) => CurrentDirectory.Read(() => new UnreadableProcessContext().CurrentDirectory, option, out var unread) is null ? unread! : null!;

        var ended = await SessionAsync(
            options,
            (_, _) =>
            {
                ran = true;
                return Task.FromResult(CommandOutcome.Ok("ran"));
            },
            services => services.Replace(ServiceDescriptor.Singleton<IProcessContext>(new UnreadableProcessContext())));

        if (relative)
        {
            Assert.Equal((owner(FlowOutputLogs.Option).ExitCode, false), (ended.Completion.ExitCode, ran));
            Assert.Equal([$"run-orchestrator: FAIL - {owner(FlowOutputLogs.Option).Message} Nothing was started."], [.. Lines(ended.Output), .. ended.Error]);
            Assert.False(File.Exists(Path.Combine(repository.Path, zip)));
            return;
        }

        var code = directory ? HarnessExit.Success : owner("--directory").ExitCode;

        Assert.Equal((code, directory, code), (ended.Completion.ExitCode, ran, Manifest(zip)["exitCode"]!.GetValue<int>()));
        Assert.Equal(
            [$"run-orchestrator: outputLogs: {zip}", .. directory ? new[] { "run-orchestrator: OK - ran" } : [$"run-orchestrator: FAIL - {owner("--directory").Message}"]],
            [.. Lines(ended.Output), .. ended.Error]);
        Assert.Contains(
            Prose.Words("it is read only for a path relative to it: a whole `--directory` runs the command and a whole `--output-logs` is held wherever the shell stands"),
            Prose.Document("README.md"),
            StringComparison.Ordinal);
        Assert.Contains(
            Prose.Words("read only for a path relative to it, by its one owner for `--directory` and `--output-logs` alike (`CurrentDirectory.Read`)"),
            Prose.Document("docs", "architecture.md"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// A path the zip cannot be written at is refused before anything runs - the body never reached - in the command's own
    /// shape, naming no zip.
    /// </summary>
    [Theory]
    [InlineData("directory")]
    [InlineData("inside")]
    [InlineData("parent")]
    public async Task AnUnusablePath_IsRefusedBeforeAnythingRuns_NamingNoZip(string kind)
    {
        var (repository, _) = await FlowServiceTests.RepositoryAsync(Paused);
        using var disposed = repository;
        using var outside = new TempDirectory();
        var file = outside.WriteFile("file.txt", "a file\n");
        var target = kind switch
        {
            "directory" => outside.Path,
            "inside" => Path.Combine(repository.Path, HarnessLayout.OrchestratorsDirectoryName, "logs.zip"),
            _ => Path.Combine(file, "logs.zip"),
        };
        var reached = false;

        var ended = await SessionAsync(
            Options(FlowService.AnswerCommand, repository.Path, target, json: true),
            (_, _) =>
            {
                reached = true;
                return Task.FromResult(CommandOutcome.Ok("answered"));
            });

        Assert.False(reached);
        Assert.Equal(HarnessExit.Refused, ended.Completion.ExitCode);

        var document = JsonNode.Parse(ended.Output)!;
        Assert.Equal(HarnessExit.Refused, document["exitCode"]!.GetValue<int>());
        Assert.EndsWith("Nothing was started.", document["summary"]!.GetValue<string>(), StringComparison.Ordinal);
        Assert.Null(document["records"]?["outputLogs"]);
        Assert.Equal([$"answer-orchestrator: FAIL - {document["summary"]!.GetValue<string>()}"], ended.Error);
        Assert.False(File.Exists(target));
    }

    /// <summary>
    /// A zip that could not be written is said in its place and named nowhere: a cause this tool knows as a warning, the
    /// code standing; a defect as a failure, which ends the command as one does - its document saying that code too and what was
    /// met at its end, and the line it ends on the defect.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AZipThatCouldNotBeWritten_IsSaid_NamedNowhere_TheCodeStandingSaveForADefect(bool defect)
    {
        using var scene = await PausedAsync();
        using var outside = new TempDirectory();
        var zip = outside.Combine("logs.zip");
        Exception failure = defect ? new InvalidOperationException("the writer broke") : new IOException("no room is left on the device");

        var ended = await SessionAsync(
            Options(FlowService.ResumeCommand, scene.Repository.Path, zip, json: true),
            (scope, _) =>
            {
                scope.Services.GetRequiredService<FlowRunReached>().Reach(scene.Layout, scene.Run);
                scope.Services.GetRequiredService<FlowRunReached>().Masked(new SessionMasks());
                return Task.FromResult(new CommandOutcome(FlowExit.Paused, "r1 is paused on q1") { Data = ["""{"exitCode":1}"""] });
            },
            services => services.Replace(ServiceDescriptor.Singleton<IFileSystem>(provider => new FailedWrites(new PhysicalFileSystem(provider.GetRequiredService<IFilePermissions>()), failure))));

        var code = defect ? HarnessExit.InternalError : FlowExit.Paused;
        Assert.Equal(code, ended.Completion.ExitCode);
        var document = new JsonObject { ["exitCode"] = code };

        if (defect)
        {
            document["metAtItsEnd"] = new JsonArray($"the output logs '{zip}' could not be written: Unexpected InvalidOperationException: the writer broke.");
        }

        Assert.Equal(document.ToJsonString(), JsonNode.Parse(ended.Output)!.ToJsonString());
        Assert.Equal(
            [
                defect
                    ? $"resume-orchestrator: FAIL - the output logs '{zip}' could not be written: Unexpected InvalidOperationException: the writer broke."
                    : $"resume-orchestrator: WARN - the output logs '{zip}' could not be written: no room is left on the device.",
                defect
                    ? $"resume-orchestrator: FAIL - r1 is paused on q1. Then, met beside it: the output logs '{zip}' could not be written: Unexpected InvalidOperationException: the writer broke."
                    : "resume-orchestrator: FAIL - r1 is paused on q1",
            ],
            ended.Error);
        Assert.False(File.Exists(zip));
    }

    /// <summary>
    /// A wait the zip's replacing makes - over one another program holds open - is said as the command's lines are at every
    /// end of it, not only where its body answered: a command that ends by a defect, and one refused before its body for a
    /// directory that is not there, each say it, and then write the zip.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AWaitToReplaceTheZip_IsSaid_AtAFailuresEndAndARefusalsToo(bool failed)
    {
        using var scene = await PausedAsync();
        using var outside = new TempDirectory();
        var zip = outside.Combine("logs.zip");
        var told = new DssHarness.Core.Waiting.WaitTold($"'{zip}' to be replaced", TimeSpan.FromMinutes(5), "another program", null);

        var ended = await SessionAsync(
            Options(FlowService.RunCommand, failed ? scene.Repository.Path : outside.Combine("not-there"), zip, json: false),
            (_, _) => throw new InvalidOperationException("the engine met a defect"),
            services => services.Replace(ServiceDescriptor.Singleton<IFileSystem>(provider => new WaitingWrites(new PhysicalFileSystem(provider.GetRequiredService<IFilePermissions>()), told))));

        Assert.Equal(failed ? HarnessExit.InternalError : HarnessExit.UsageError, ended.Completion.ExitCode);
        Assert.Contains($"run-orchestrator: {told.Line()}", Lines(ended.Output));
        Assert.True(File.Exists(zip));
    }

    /// <summary>
    /// Without --json as with it, the operation's own end runs before the zip is written: a defect it meets is the code the
    /// manifest says - the code the process exits with - and the line that says it is among the zip's lines, as is the one the
    /// command ends on, which says it after its own words, as the manifest's summary does - a stop's words where the command
    /// stopped before its body ran, its directory not there.
    /// </summary>
    /// <param name="stopped">Whether the command stops before its body runs.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheOperationsEnd_RunsBeforeTheZip_WithoutJsonToo_ItsDefectTheManifestsCode(bool stopped)
    {
        using var scene = await PausedAsync();
        using var outside = new TempDirectory();
        var zip = outside.Combine("logs.zip");
        var missing = outside.Combine("not-there");

        var ended = await SessionAsync(
            Options(FlowService.ResumeCommand, stopped ? missing : scene.Repository.Path, zip, json: false),
            (scope, _) =>
            {
                scope.Services.GetRequiredService<FlowRunReached>().Reach(scene.Layout, scene.Run);
                scope.Services.GetRequiredService<FlowRunReached>().Masked(new SessionMasks());
                return Task.FromResult(new CommandOutcome(FlowExit.Paused, "r1 is paused on q1"));
            },
            services => services.Replace(ServiceDescriptor.Singleton<DssHarness.Core.Hosts.CommandEnd>(_ => throw new InvalidOperationException("the end broke"))));

        Assert.Equal(HarnessExit.InternalError, ended.Completion.ExitCode);

        var manifest = Manifest(zip);
        var said = (stopped ? $"Directory '{missing}' does not exist." : "r1 is paused on q1.")
            + " Then, met beside it: this operation's own end could not run: Unexpected InvalidOperationException: the end broke.";

        Assert.Equal((HarnessExit.InternalError, said), (manifest["exitCode"]!.GetValue<int>(), manifest["summary"]!.GetValue<string>()));
        Assert.Equal(
            [
                "resume-orchestrator: FAIL - this operation's own end could not run: Unexpected InvalidOperationException: the end broke.",
                $"resume-orchestrator: outputLogs: {zip}",
                $"resume-orchestrator: FAIL - {said}",
            ],
            Values(manifest["output"]!["lines"]!));
    }

    /// <summary>
    /// The second interrupt says the command writes its output logs once the run is stopped, after the bound - never that
    /// the command ends within it - where the zip was asked for, and the bound alone where it was not.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheSecondInterrupt_SaysTheZipIsWrittenAfterTheRunIsStopped(bool asked)
    {
        using var scene = await PausedAsync();
        using var outside = new TempDirectory();
        var (standardOutput, standardError) = (new StringWriter(), new StringWriter());
        var output = new ConsoleHarnessOutput(standardOutput, standardError, verbose: false);
        var logs = Logs(scene.Harness);
        var zip = outside.Combine("logs.zip");

        if (asked)
        {
            Assert.Null(await logs.CheckAsync(zip, ["dssharness"], scene.Repository.Path, Token));
        }

        var terminal = new FlowTerminal(output, FlowService.RunCommand, end: logs);
        terminal.Interrupted();
        terminal.Interrupted();

        Assert.Equal(
            asked
                ? $"run-orchestrator: WARN - interrupted again: the run is stopped where it stands, within {PointOfNoReturn.HardStopBound.TotalSeconds} s whatever is left; the command then writes its output logs '{output.Shown(zip)}', for as long as packing the run's records takes, and ends"
                : $"run-orchestrator: WARN - interrupted again: the run is stopped where it stands, and the command ends within {PointOfNoReturn.HardStopBound.TotalSeconds} s whatever is left",
            Lines(standardError.ToString())[^1]);
    }

    /// <summary>A file system whose whole write of a zip first waits, as a rename over a file another program holds tells it.</summary>
    private sealed class WaitingWrites(IFileSystem inner, DssHarness.Core.Waiting.WaitTold told) : PassThroughFileSystem(inner)
    {
        public override void WriteAtomic(string path, Action<Stream> write, CancellationToken cancellationToken)
        {
            if (path.EndsWith(".zip", StringComparison.Ordinal))
            {
                DssHarness.Core.Waiting.Waits.Told(told);
            }

            base.WriteAtomic(path, write, cancellationToken);
        }
    }

    /// <summary>A command other than the three that drive a session of a run is refused its output logs before any service is built for it.</summary>
    [Fact]
    public void AnotherCommandAskedForOutputLogs_IsRefused_BeforeAnyServiceIsBuilt()
    {
        var built = 0;
        var host = new DssHarnessHost((_, _) =>
        {
            built++;
            return new ServiceCollection().BuildServiceProvider();
        });

        Assert.Equal(
            "'list-orchestrator' writes no output logs (OutputLogs): run-orchestrator, resume-orchestrator, answer-orchestrator alone write them.",
            Assert.Throws<InvalidOperationException>(() => host.Begin(new SessionOptions { Command = "list-orchestrator", OutputLogs = new OutputLogsRequest("logs.zip", ["dssharness"]) })).Message);
        Assert.Equal(0, built);
    }

    /// <summary>A repository whose run r1 of <see cref="Paused"/> is paused on q1.</summary>
    internal static async Task<Scene> PausedAsync(HarnessConfig? config = null)
    {
        var (repository, runner) = await FlowServiceTests.RepositoryAsync(Paused, config);
        var outcome = await FlowServiceTests.Service(repository.Harness, runner)
            .RunAsync(repository.Path, FlowServiceTests.Workflow, run: "r1", inputs: null, json: false, cancellationToken: Token)
            .WaitAsync(FlowServiceTests.Bound, Token);

        Assert.True(outcome.ExitCode == FlowExit.Paused, $"{outcome.ExitCode}: {outcome.Message}");

        var layout = (await repository.Harness.RepositoryLocator.LocateAsync(repository.Path, Token))!;
        return new Scene(repository, layout, FlowServiceTests.RunOf(repository));
    }

    /// <summary>
    /// The output logs over <paramref name="harness"/>'s services, on <paramref name="fileSystem"/>, of a command that reached
    /// <paramref name="reached"/> - where none is given, one whose one session built a mask of no secret.
    /// </summary>
    private static FlowOutputLogs Logs(HarnessFactory harness, IFileSystem? fileSystem = null, TimeProvider? clock = null, FlowRunReached? reached = null, IRepositoryLocator? repositories = null, OrchestrationStore? store = null)
    {
        if (reached is null)
        {
            reached = new FlowRunReached();
            reached.Masked(new SessionMasks());
        }

        return new(
            fileSystem ?? harness.FileSystem,
            repositories ?? harness.RepositoryLocator,
            harness.GitClient,
            store ?? harness.OrchestrationStore,
            harness.Platform,
            harness.ProcessContext,
            new RunningToolDouble("1.0.0"),
            reached,
            capture: null,
            clock ?? new ManualClock());
    }

    /// <summary>Writes the zip of <paramref name="scene"/>'s run as a resume that left it paused would.</summary>
    private static Task WriteAsync(FlowOutputLogs logs, Scene scene, string zip)
        => logs.WriteAsync(
            zip,
            new OutputLogsEnd(
                FlowService.ResumeCommand,
                ["dssharness", FlowService.ResumeCommand, "r1"],
                scene.Repository.Path,
                (scene.Layout, scene.Run),
                FlowExit.Paused,
                "r1 is paused on q1",
                new CapturedOutput(false, null, ["resume-orchestrator: r1 is paused on q1"])),
            Token);

    /// <summary>
    /// A step whose zip could not be written for a defect ends with that defect, its own; the end it hands the operation it
    /// is a step of carries only what that end meets: nothing, so the operation ends as its body answered - or, where the
    /// step's own end met a defect too, that one alone, which the line the operation ends on says after its own words, never
    /// the zip's beside it. Red where the handed end carries every defect of the step's session, ending the operation as a
    /// defect of an end that met none, or saying the step's zip as one its end met (CommandSession.HandedEndAsync).
    /// </summary>
    /// <param name="endBreaks">Whether the step's own end meets a defect too, the operation answering with a document.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AStepsZipDefect_IsTheStepsOwn_NeverCarriedByTheEndItHandsOn(bool endBreaks)
    {
        using var scene = await PausedAsync();
        using var outside = new TempDirectory();
        var zip = outside.Combine("logs.zip");
        var output = new StringWriter();
        var error = new StringWriter();
        var host = new DssHarnessHost((asked, operation) => Ends(asked, TestRegistrations.Of(asked, operation, output: provider => new ConsoleHarnessOutput(output, error, verbose: false, provider.GetRequiredService<HomeShorthand>()))
            .Replace(ServiceDescriptor.Singleton<IFileSystem>(provider => new FailedWrites(new PhysicalFileSystem(provider.GetRequiredService<IFilePermissions>()), new InvalidOperationException("the writer broke")))))
            .BuildServiceProvider());
        var parent = host.Begin(
            new SessionOptions { Command = "parent", Directory = scene.Repository.Path, Prompting = false, Document = endBreaks ? DocumentKind.Own : DocumentKind.None },
            endBreaks ? new SessionFrontEnd(Stopped: (_, exitCode, summary) => new JsonObject { ["exitCode"] = exitCode, ["summary"] = summary }.ToJsonString()) : null);
        var stepCode = HarnessExit.Success;
        CommandCompletion completion;

        await using (parent.ConfigureAwait(false))
        {
            completion = await parent.RunAsync(
                async (_, _) =>
                {
                    var step = host.Begin(Options(FlowService.ResumeCommand, scene.Repository.Path, zip, json: false) with { Parent = parent.Id, DefersCommandEnd = true });

                    await using (step.ConfigureAwait(false))
                    {
                        stepCode = (await step.RunAsync(
                            (scope, _) =>
                            {
                                scope.Services.GetRequiredService<FlowRunReached>().Reach(scene.Layout, scene.Run);
                                scope.Services.GetRequiredService<FlowRunReached>().Masked(new SessionMasks());
                                return Task.FromResult(new CommandOutcome(FlowExit.Paused, "r1 is paused on q1"));
                            },
                            Token)).ExitCode;
                    }

                    return CommandOutcome.Ok("the run's answer");
                },
                Token);
        }

        Assert.Equal((HarnessExit.InternalError, endBreaks ? HarnessExit.InternalError : HarnessExit.Success), (stepCode, completion.ExitCode));
        Assert.Equal(
            endBreaks
                ? ["parent: FAIL - the run's answer. Then, met beside it: an end this operation was handed could not run: Unexpected InvalidOperationException: the end broke."]
                : Array.Empty<string>(),
            Lines(error.ToString()).Where(line => line.StartsWith("parent: ", StringComparison.Ordinal)));

        // The step's own end, where it breaks: the step's alone, never the operation's it is a step of.
        IServiceCollection Ends(SessionOptions asked, IServiceCollection services)
            => endBreaks && string.Equals(asked.Command, FlowService.ResumeCommand, StringComparison.Ordinal)
                ? services.Replace(ServiceDescriptor.Singleton<DssHarness.Core.Hosts.CommandEnd>(_ => throw new InvalidOperationException("the end broke")))
                : services;
    }

    /// <summary>What a session of <paramref name="command"/> is asked, its zip at <paramref name="zip"/>.</summary>
    private static SessionOptions Options(string command, string directory, string zip, bool json)
        => new()
        {
            Command = command,
            Directory = directory,
            Prompting = false,
            Document = json ? DocumentKind.Own : DocumentKind.None,
            OutputLogs = new OutputLogsRequest(zip, ["dssharness", command]),
        };

    /// <summary>Runs one session of <paramref name="options"/> over the tool's own registrations, changed as asked, writing to buffers.</summary>
    private static async Task<Ended> SessionAsync(
        SessionOptions options,
        Func<CommandScope, CancellationToken, Task<CommandOutcome>> body,
        Func<IServiceCollection, IServiceCollection>? change = null)
    {
        var output = new StringWriter();
        var error = new StringWriter();
        var host = new DssHarnessHost((asked, operation) => (change ?? (services => services))(
                TestRegistrations.Of(asked, operation, output: provider => new ConsoleHarnessOutput(output, error, verbose: false, provider.GetRequiredService<HomeShorthand>())))
            .BuildServiceProvider());
        var session = host.Begin(
            options,
            options.Document == DocumentKind.Own ? new SessionFrontEnd(Stopped: (_, exitCode, summary) => new JsonObject { ["exitCode"] = exitCode, ["summary"] = summary }.ToJsonString()) : null);
        CommandCompletion completion;

        await using (session.ConfigureAwait(false))
        {
            completion = await session.RunAsync(body, Token);
        }

        return new Ended(completion, output.ToString(), Lines(error.ToString()));
    }

    private static void Write(OrchestratorLayout run, string relative, string text)
    {
        var path = Path.Combine([run.Directory, .. relative.Split('/')]);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    /// <summary>What a paused run's zip leaves out where nothing else is planted: its temp, which every run has.</summary>
    private static JsonArray TempLeftOut()
        => new(new JsonObject { ["path"] = $"{FlowOutputLogs.RunFolder}/{HarnessLayout.OrchestratorTempDirectoryName}", ["why"] = FlowOutputLogs.TempWhy });

    private static string Relative(OrchestratorLayout run, string path) => Path.GetRelativePath(run.Directory, path).Replace('\\', '/');

    private static string Digest(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    /// <summary>Every entry of <paramref name="zip"/>, in the order it was written, with its bytes.</summary>
    internal static List<(string Name, byte[] Bytes)> Entries(string zip)
    {
        using var archive = ZipFile.OpenRead(zip);

        return [.. archive.Entries.Select(entry =>
        {
            using var read = entry.Open();
            using var bytes = new MemoryStream();
            read.CopyTo(bytes);
            return (entry.FullName, bytes.ToArray());
        })];
    }

    /// <summary>The manifest of <paramref name="zip"/>.</summary>
    internal static JsonObject Manifest(string zip) => JsonNode.Parse(Entries(zip).Single(entry => entry.Name == FlowOutputLogs.ManifestName).Bytes)!.AsObject();

    private static string Text(List<(string Name, byte[] Bytes)> entries, string name) => Encoding.UTF8.GetString(entries.Single(entry => entry.Name == name).Bytes);

    private static List<string> Values(JsonNode array) => [.. array.AsArray().Select(value => value!.GetValue<string>())];

    private static List<string> Lines(string text) => [.. text.Split('\n').Select(line => line.TrimEnd('\r')).Where(line => line.Length > 0)];

    /// <summary>Every string of <paramref name="node"/>, at any depth.</summary>
    private static IEnumerable<string> Strings(JsonNode? node)
        => node switch
        {
            JsonObject members => members.SelectMany(member => Strings(member.Value)),
            JsonArray items => items.SelectMany(Strings),
            JsonValue value when value.TryGetValue<string>(out var text) => [text],
            _ => [],
        };

    /// <summary>A repository, its layout, and its run r1.</summary>
    internal sealed record Scene(FlowServiceTests.Repository Repository, HarnessLayout Layout, OrchestratorLayout Run) : IDisposable
    {
        public HarnessFactory Harness => Repository.Harness;

        public void Dispose() => Repository.Dispose();
    }

    /// <summary>How a session ended: its completion, its standard output, and its standard error's lines.</summary>
    private sealed record Ended(CommandCompletion Completion, string Output, List<string> Error);

    /// <summary>A file system that keeps the path of every whole write it is asked.</summary>
    private sealed class RecordedWrites(IFileSystem inner) : PassThroughFileSystem(inner)
    {
        public List<string> Written { get; } = [];

        public override void WriteAtomic(string path, Action<Stream> write, CancellationToken cancellationToken)
        {
            Written.Add(path);
            base.WriteAtomic(path, write, cancellationToken);
        }
    }

    /// <summary>The real file system, save that one of its members, asked of one path, meets what a test gives.</summary>
    private sealed class MeetsOn(IFileSystem inner, string member, string path, Exception met) : PassThroughFileSystem(inner)
    {
        public override PathKind KindOf(string asked)
            => member == nameof(KindOf) && string.Equals(Path.GetFullPath(asked), Path.GetFullPath(path), StringComparison.Ordinal) ? throw met : base.KindOf(asked);

        // The tree's configuration is read by its git directory held, never by its path: the disk refuses that hold.
        public override HeldDirectory Hold(string anchor, string directory, bool make, string? asked = null)
            => member == nameof(Hold) && string.Equals(Path.GetFullPath(directory), Path.GetFullPath(path), StringComparison.Ordinal) ? throw met : base.Hold(anchor, directory, make, asked);

        public override void CreateDirectory(string asked)
        {
            if (member == nameof(CreateDirectory) && string.Equals(Path.GetFullPath(asked), Path.GetFullPath(path), StringComparison.Ordinal))
            {
                throw met;
            }

            base.CreateDirectory(asked);
        }
    }

    /// <summary>A file system whose whole write of a zip is made and then fails as <paramref name="failure"/>, before it replaces anything; every other write as it is.</summary>
    private sealed class FailedWrites(IFileSystem inner, Exception failure) : PassThroughFileSystem(inner)
    {
        public override void WriteAtomic(string path, Action<Stream> write, CancellationToken cancellationToken)
        {
            if (!path.EndsWith(".zip", StringComparison.Ordinal))
            {
                base.WriteAtomic(path, write, cancellationToken);
                return;
            }

            using var made = new MemoryStream();
            write(made);
            throw failure;
        }
    }
}
