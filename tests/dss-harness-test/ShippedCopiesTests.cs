using System.Diagnostics;
using System.Text;
using System.Text.Json.Nodes;
using NSubstitute;
using DssHarness.Core.Commands;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;

namespace DssHarness.Tests;

/// <summary>
/// How a repository's copies of the shipped workflows stand to what this version ships (<see cref="ShippedCopies"/>), and
/// their update (<see cref="ShippedCopiesUpdate"/>): what nobody edited is brought to this version's, and an edited file is
/// never written over.
/// </summary>
public sealed class ShippedCopiesTests
{
    private const string Name = WorkflowTemplates.ShippedWorkflowName;

    /// <summary>A file as 0.7.2 shipped it, which this version ships otherwise.</summary>
    private const string FixesOf072 =
        """
        An issue the list says is being fixed is the recovery's: no work item fixes it or rewrites its lines. An item that
        needs its fix names the issue under needs, by its id as the list gives it, and the run holds the item until that fix
        has ended, so it builds on the tree the fix leaves; an item that owns a file the fix holds waits for it alike. An item
        names under needs only an issue the list says is being fixed or fixed, or joined to one still being triaged: the run
        holds an item that needs that one until that triage has ended, and then until the fix it goes with has.

        """;

    /// <summary>A file as 0.6.17 shipped it, at a path no version since ships.</summary>
    private const string ScopeOf0617 =
        """
        Say which aspects of a review this change has anything of.

        ## The change

        The item: {item.title}

        It is what this run changed under these paths since commit `{orient.startCommit}`: {item.ownedPaths}

        Read it in the main tree: `git diff {orient.startCommit} HEAD -- <paths>` shows it, with the paths above after `--`.

        ## What to return

        For each of the five aspects - errors, tests, types, comments, simplicity - true or false. Where you are not sure,
        true.

        """;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// The list of what the releases before the record shipped is closed: no release adds to it, for each since records what
    /// it writes. Where the repository's tags are at hand, it holds what they do and no more.
    /// </summary>
    [Fact]
    public void TheListOfTheReleasesBeforeTheRecord_IsClosed_AndIsWhatTheirTagsHold()
    {
        var text = ShippedCopies.ReleasedText().ReplaceLineEndings("\n");

        Assert.Equal("ce4871442343b945e03317a48961345cc9af26811bd6bead2f58865c4bf35561", ShippedCopies.DigestOf(Encoding.UTF8.GetBytes(text)));

        const string Templates = "src/DssHarness.Core/Orchestration/Flow/Templates";
        var tags = Git("tag", "--list", "v0.6.*", "v0.7.*").Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Where(tag => Version.TryParse(tag[1..], out var version) && version >= new Version(0, 6, 17) && version <= new Version(0, 7, 2))
            .ToList();
        var listed = text.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => line.Split(' ', 3)).Select(parts => (Digest: parts[0], File: parts[2])).ToHashSet();
        var own = WorkflowTemplates.ToolOwnFiles.Select(file => $"{Name}/{file}").ToHashSet(StringComparer.Ordinal);

        Assert.SkipWhen(tags.Count == 0, "This checkout has no tags to hold the list against.");

        var held = tags.SelectMany(tag => Git("ls-tree", "-r", tag, Templates).Split('\n', StringSplitOptions.RemoveEmptyEntries))
            .Distinct(StringComparer.Ordinal)
            .Select(line => (Blob: line.Split(' ', '\t')[2], File: line.Split('\t')[1][(Templates.Length + 1)..]))
            .Where(entry => !own.Contains(entry.File))
            .Select(entry => (ShippedCopies.DigestOf(Encoding.UTF8.GetBytes(Git("cat-file", "blob", entry.Blob))), entry.File))
            .ToHashSet();

        Assert.Equal(held.Order(), listed.Order());
    }

    /// <summary>
    /// A copy is this version's, an earlier release's that nobody edited - by the list, or by the record of what was written -
    /// or edited; a checkout's line endings are no edit, and a file nobody can tell of is edited.
    /// </summary>
    [Fact]
    public async Task ACopy_IsCurrent_OfAnEarlierRelease_OrEdited()
    {
        using var temp = new TempDirectory();
        var harness = await InitializedAsync(temp);

        Put(temp, "fixes.md", FixesOf072.ReplaceLineEndings("\r\n"));
        Put(temp, "prompts/review-scope.md", ScopeOf0617.ReplaceLineEndings("\n"));
        Put(temp, "closure.md", "as some version wrote it\n");
        Put(temp, "done.md", "mine\n");
        Put(temp, "baseline.md", WorkflowTemplates.TextOf("baseline.md")!.ReplaceLineEndings("\r\n"));

        var record = At(temp, ShippedCopies.RecordName);
        var lines = File.ReadAllLines(record).Where(line => !line.EndsWith(" fixes.md", StringComparison.Ordinal) && !line.EndsWith(" closure.md", StringComparison.Ordinal));

        // As a merge leaves it, with marks no line is told by.
        File.WriteAllLines(record, [.. lines, "<<<<<<< ours", $"{ShippedCopies.DigestOf("as some version wrote it\n"u8)} 0.9.0 closure.md", "=======", $"{ShippedCopies.DigestOf("x"u8)} 0.9.0 ../../config.json"]);

        var there = Read(harness, temp);
        var standing = there.ToDictionary(copy => copy.File, copy => copy.Standing);

        Assert.Equal(
            (ShippedStanding.Older, ShippedStanding.Older, ShippedStanding.Older, ShippedStanding.EditedFromThis, ShippedStanding.Current),
            (standing["fixes.md"], standing["prompts/review-scope.md"], standing["closure.md"], standing["done.md"], standing["baseline.md"]));
        Assert.Equal(["prompts/review-scope.md"], there.Where(copy => !copy.Ships).Select(copy => copy.File));
        Assert.Equal((2, 0), ShippedCopies.Counts(there));

        File.Delete(record);

        // With no record: what the list tells, and else edited, never taken for a version's own.
        standing = Read(harness, temp).ToDictionary(copy => copy.File, copy => copy.Standing);

        Assert.Equal(
            (ShippedStanding.Older, ShippedStanding.Edited, ShippedStanding.Edited, ShippedStanding.Current),
            (standing["fixes.md"], standing["closure.md"], standing["done.md"], standing["baseline.md"]));
    }

    /// <summary>
    /// The update brings what nobody edited to this version's, puts this version's beside an edited file and leaves that as it
    /// is, and a second one changes nothing, whatever became of the file put beside. A dry run writes nothing.
    /// </summary>
    [Fact]
    public async Task TheUpdate_WritesOverWhatNobodyEdited_AndBesideWhatSomebodyDid_Once()
    {
        using var temp = new TempDirectory();
        var harness = await InitializedAsync(temp);

        Put(temp, "fixes.md", FixesOf072);
        Put(temp, "done.md", "mine\n");
        File.Delete(At(temp, ShippedCopies.RecordName));

        var before = Snapshot(temp);
        var plain = await harness.InitService.InitializeAsync(temp.Path, new InitRequest(UpdateWorkflows: new(DryRun: true, RemoveRetired: false), DryRun: true), Token);

        Assert.True(plain.Succeeded, plain.Message);
        Assert.Equal(before, Snapshot(temp));
        Assert.Equal(
            [
                $"would   update {Shown("fixes.md")}",
                $"would   write {Shown("done.md.shipped-1.0.0")}, this version's, beside {Shown("done.md")}, which is edited and stays",
            ],
            plain.Details!);

        var told = await harness.InitService.InitializeAsync(temp.Path, Token);

        Assert.Contains(
            $"note    .harness-config/workflows/{Name}/ is behind what this version ships: 1 file(s) as an earlier release shipped them, 1 edited file(s); "
                + "'dssharness init --update-workflows' updates the first and puts this version's beside each of the others",
            told.Details!);
        Assert.Equal((FixesOf072, "mine\n"), (Text(temp, "fixes.md"), Text(temp, "done.md")));

        var updated = await UpdateAsync(harness, temp);

        Assert.True(updated.Succeeded, updated.Message);
        Assert.Contains($"updated {Shown("fixes.md")}", updated.Details!);
        Assert.Single(updated.Details!, line => line.StartsWith($"updated {Shown(ShippedCopies.RecordName)} ", StringComparison.Ordinal));
        Assert.Equal(WorkflowTemplates.TextOf("fixes.md"), Text(temp, "fixes.md"));
        Assert.Equal(("mine\n", WorkflowTemplates.TextOf("done.md")), (Text(temp, "done.md"), Text(temp, "done.md.shipped-1.0.0")));

        File.Delete(At(temp, "done.md.shipped-1.0.0"));
        before = Snapshot(temp);

        var again = await UpdateAsync(harness, temp);

        Assert.Contains($"kept    .harness-config/workflows/{Name}/ (no file of it is behind version 1.0.0)", again.Details!);
        Assert.DoesNotContain(again.Details!, line => line.Contains("is behind what", StringComparison.Ordinal));
        Assert.Equal(before, Snapshot(temp));
    }

    /// <summary>What is there under the name this version's would be put beside an edited file by is never written over.</summary>
    [Fact]
    public async Task AFileThereUnderTheNameBesideAnEditedOne_IsLeft()
    {
        using var temp = new TempDirectory();
        var harness = await InitializedAsync(temp);

        Put(temp, "done.md", "mine\n");
        Put(temp, "done.md.shipped-1.0.0", "mine too\n");
        File.Delete(At(temp, ShippedCopies.RecordName));

        var updated = await UpdateAsync(harness, temp);

        Assert.True(updated.Succeeded, updated.Message);
        Assert.Contains($"kept    {Shown("done.md")} (edited: left as it is, and so is {Shown("done.md.shipped-1.0.0")}, there already)", updated.Details!);
        Assert.Equal("mine too\n", Text(temp, "done.md.shipped-1.0.0"));
    }

    /// <summary>
    /// Where the workflow would not hold with this version's files under an edited one, none is written over: refused (13) with
    /// the problems, this version's put beside the edited one alone. Red where the files are written before the whole is held.
    /// </summary>
    [Fact]
    public async Task AWorkflowThatWouldNotHold_IsLeftAsItIs()
    {
        using var temp = new TempDirectory();
        var harness = await InitializedAsync(temp);
        const string Prompt = "prompts/triage.md";

        // As a release wrote it whose definition declared a text this version's does not.
        Put(temp, Prompt, "Say what it is.\n");
        File.AppendAllText(At(temp, ShippedCopies.RecordName), $"{ShippedCopies.DigestOf("Say what it is.\n"u8)} 0.9.0 {Prompt}\n");
        Put(
            temp,
            $"{Name}.yml",
            $$"""
            name: {{Name}}
            steps:
              - name: only
                type: reason
                agent: triage
                prompt: {{Prompt}}
                outputs: schemas/triage.schema.json
            """);
        File.WriteAllLines(At(temp, ShippedCopies.RecordName), File.ReadAllLines(At(temp, ShippedCopies.RecordName)).Where(line => !line.EndsWith($" {Name}.yml", StringComparison.Ordinal)));

        var refused = await UpdateAsync(harness, temp);

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.StartsWith($"the {Name} workflow would not hold with its 1 unedited file(s) brought to version 1.0.0", refused.Message, StringComparison.Ordinal);
        Assert.Contains(Prompt, refused.Message, StringComparison.Ordinal);
        Assert.Equal("Say what it is.\n", Text(temp, Prompt));
        Assert.Equal(WorkflowTemplates.TextOf($"{Name}.yml"), Text(temp, $"{Name}.yml.shipped-1.0.0"));
    }

    /// <summary>
    /// A definition that does not read hides whatever else the update would break: nothing is written over, and the refusal says
    /// the look stopped. Red where the same line before and after is taken for no problem of the update's.
    /// </summary>
    [Fact]
    public async Task AWorkflowThatCannotBeLookedAtToItsEnd_IsLeftAsItIs()
    {
        using var temp = new TempDirectory();
        var harness = await InitializedAsync(temp);

        Put(temp, "fixes.md", FixesOf072);
        Put(temp, $"{Name}.yml", "<<<<<<< ours\nname: [unclosed\n");

        var refused = await UpdateAsync(harness, temp);

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.StartsWith($"the {Name} workflow could not be looked at to its end with its 1 unedited file(s) brought to version 1.0.0, so none was written over", refused.Message, StringComparison.Ordinal);
        Assert.Equal(FixesOf072, Text(temp, "fixes.md"));
    }

    /// <summary>
    /// Another declared workflow that uses this one is held with it: one that would lose what it goes by refuses the update,
    /// this workflow holding or not. Red where this one alone is held.
    /// </summary>
    [Fact]
    public async Task AnotherWorkflowThatUsesThisOne_IsHeldWithIt()
    {
        using var temp = new TempDirectory();
        var harness = await InitializedAsync(temp);
        const string Used = "item-pipeline/item-pipeline.yml";
        const string Before = "name: item-pipeline\nsteps:\n  - name: only\n    type: build\n";
        var config = HarnessFactory.ConfigPath(temp.Path);

        var both = JsonNode.Parse(File.ReadAllText(config))!;

        both["workflows"] = new JsonArray(Name, "mine");
        File.WriteAllText(config, both.ToJsonString());
        Put(temp, Used, Before);
        File.AppendAllText(At(temp, ShippedCopies.RecordName), $"{ShippedCopies.DigestOf(Encoding.UTF8.GetBytes(Before))} 0.9.0 {Used}\n");
        Put(temp, "../mine/mine.yml", $"name: mine\nsteps:\n  - name: go\n    use: ../{Name}/{Used}\n");

        var refused = await UpdateAsync(harness, temp);

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.Contains("mine", refused.Message, StringComparison.Ordinal);
        Assert.Contains("would not hold", refused.Message, StringComparison.Ordinal);
        Assert.Equal(Before, Text(temp, Used));
    }

    /// <summary>
    /// A problem the workflow has already is none of the update's, which goes on; and a file shipped no more that the definition
    /// names stays, asked for or not.
    /// </summary>
    [Fact]
    public async Task AProblemThereAlready_StopsNothing_AndARetiredFileTheDefinitionNames_Stays()
    {
        using var temp = new TempDirectory();
        var harness = await InitializedAsync(temp);
        const string Retired = "prompts/review-scope.md";

        Put(temp, "fixes.md", FixesOf072);
        Put(temp, Retired, ScopeOf0617);
        Put(
            temp,
            $"{Name}.yml",
            $"""
            name: {Name}
            steps:
              - name: only
                type: reason
                agent: triage
                prompt: {Retired}
                outputs: schemas/triage.schema.json
              - name: nobody
                type: run
                runner: no/such-runner
            """);

        var updated = await UpdateAsync(harness, temp, removeRetired: true);

        Assert.True(updated.Succeeded, updated.Message);
        Assert.Equal(WorkflowTemplates.TextOf("fixes.md"), Text(temp, "fixes.md"));
        Assert.Contains($"note    {Shown(Retired)} is shipped no more, and is left: a declared workflow names it", updated.Details!);
        Assert.Equal(ScopeOf0617, Text(temp, Retired));
    }

    /// <summary>
    /// What a newer version wrote is that version's: never told as behind, never written over by this one, edited or not. Red
    /// where every digest that is not this version's is an earlier one's.
    /// </summary>
    [Theory]
    [InlineData("newer\n")]
    [InlineData("newer, and edited\n")]
    public async Task WhatANewerVersionWrote_IsLeftToIt(string text)
    {
        using var temp = new TempDirectory();
        var harness = await InitializedAsync(temp);

        Put(temp, "done.md", text);
        File.AppendAllText(At(temp, ShippedCopies.RecordName), $"{ShippedCopies.DigestOf("newer\n"u8)} 1.10.0 done.md\n");
        File.AppendAllText(At(temp, ShippedCopies.RecordName), $"{ShippedCopies.DigestOf("older\n"u8)} 0.9.0 done.md\n");

        var before = Snapshot(temp);
        var told = harness.ShippedCopiesUpdate.Told(Path.Combine(At(temp, string.Empty), ".."), Name);
        var refused = await UpdateAsync(harness, temp);

        Assert.Equal((0, 0, "1.10.0"), (told.Older, told.Edited, told.By));
        Assert.Equal($".harness-config/workflows/{Name}/ was written by version 1.10.0, and this is 1.0.0: it needs dssharness 1.10.0 or later, and is left as it is", told.Said);
        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.Contains("updating it needs dssharness 1.10.0 or later", refused.Message, StringComparison.Ordinal);
        Assert.Equal(before, Snapshot(temp));
    }

    /// <summary>
    /// What the definition names is written before it, a missing file among them, and the definition last; a failure part way
    /// leaves what was done said, and the next update does the rest.
    /// </summary>
    [Fact]
    public async Task TheDefinitionIsWrittenLast_AndWhatWasDoneBeforeAFailure_IsSaid()
    {
        using var temp = new TempDirectory();
        var harness = await InitializedAsync(temp);
        var written = new List<string>();
        var old = $"{WorkflowTemplates.TextOf($"{Name}.yml")}# before\n";
        var fails = true;

        Put(temp, "fixes.md", FixesOf072);
        File.Delete(At(temp, "affected.md"));
        Put(temp, $"{Name}.yml", old);
        File.AppendAllText(At(temp, ShippedCopies.RecordName), $"{ShippedCopies.DigestOf(Encoding.UTF8.GetBytes(old))} 0.9.0 {Name}.yml\n");

        var disk = new BeforeEachWrite(harness.FileSystem, path =>
        {
            written.Add(Path.GetFileName(path));

            if (fails && path.EndsWith($"{Name}.yml", StringComparison.Ordinal))
            {
                throw new IOException("the disk is full.");
            }
        });
        var lines = new List<string>();
        var layout = await LayoutAsync(harness, temp.Path);
        var failed = await Assert.ThrowsAsync<HarnessException>(() => Over(harness, disk).UpdateAsync(layout, Name, [Name], new(false, false), lines, Token));

        Assert.Equal(HarnessExit.FileFailed, failed.ExitCode);
        Assert.Equal([$"updated {Shown("fixes.md")}", $"created {Shown("affected.md")}"], lines);
        Assert.Equal(["fixes.md", "affected.md", $"{Name}.yml"], written);
        Assert.Equal(old, Text(temp, $"{Name}.yml"));

        fails = false;

        Assert.Null(await Over(harness, disk).UpdateAsync(await LayoutAsync(harness, temp.Path), Name, [Name], new(false, false), lines, Token));
        Assert.Equal(WorkflowTemplates.TextOf($"{Name}.yml"), Text(temp, $"{Name}.yml"));
    }

    /// <summary>A directory where a missing file goes is met before anything is written over.</summary>
    [Fact]
    public async Task ADirectoryWhereAMissingFileGoes_IsMetBeforeAnythingIsWritten()
    {
        using var temp = new TempDirectory();
        var harness = await InitializedAsync(temp);

        Put(temp, "fixes.md", FixesOf072);
        File.Delete(At(temp, "affected.md"));
        Directory.CreateDirectory(At(temp, "affected.md"));

        var refused = await UpdateAsync(harness, temp);

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.StartsWith($"'{Shown("affected.md")}' is no file", refused.Message, StringComparison.Ordinal);
        Assert.Equal(FixesOf072, Text(temp, "fixes.md"));
    }

    /// <summary>
    /// A file another program holds is waited for, and looked at again before each try: let go as it was, it is written; saved
    /// anew, the edit stays and the update stops there. Red where the digest is asked once. Only Windows refuses a rename over
    /// a file held open.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnEditSavedWhileTheWriteWaits_Stays(bool saves)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows refuses a rename over a file another program holds.");

        using var temp = new TempDirectory();
        var harness = await InitializedAsync(temp);
        var layout = await LayoutAsync(harness, temp.Path);

        Put(temp, "fixes.md", FixesOf072);

        // Held with no share of its deletion, as an editor may, from right before the write until its rename was refused.
        FileStream? holder = null;
        Task? letsGo = null;
        var disk = new BeforeEachWrite(harness.FileSystem, path =>
        {
            if (path == At(temp, "fixes.md"))
            {
                holder = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);
                letsGo = Task.Run(async () =>
                {
                    await Task.Delay(TimeSpan.FromMilliseconds(300), Token);

                    if (saves)
                    {
                        holder.SetLength(0);
                        holder.Write("mine\n"u8);
                    }

                    await holder.DisposeAsync();
                }, Token);
            }
        });
        var refusal = await Over(harness, disk).UpdateAsync(layout, Name, [Name], new(false, false), new List<string>(), Token);

        await letsGo!;

        Assert.Equal(saves ? "mine\n" : WorkflowTemplates.TextOf("fixes.md"), Text(temp, "fixes.md"));
        Assert.Equal(saves, refusal?.StartsWith($"'{Shown("fixes.md")}' was changed while this ran", StringComparison.Ordinal) == true);
        Assert.Empty(Directory.GetFiles(At(temp, string.Empty), "*.tmp*"));
    }

    /// <summary>
    /// A rename refused for good, that no program's hold explains, ends the update in the code of a file failure, naming the
    /// file: a read-only one, which Windows refuses to replace. Red where every refusal is waited out as a holder's.
    /// </summary>
    [Fact]
    public async Task AFileThatCannotBeReplaced_EndsTheUpdate_NamingIt()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows refuses a rename over a read-only file.");

        using var temp = new TempDirectory();
        var harness = await InitializedAsync(temp);

        Put(temp, "fixes.md", FixesOf072);
        File.SetAttributes(At(temp, "fixes.md"), FileAttributes.ReadOnly);

        try
        {
            var failed = await UpdateAsync(harness, temp);

            Assert.Equal(HarnessExit.FileFailed, failed.ExitCode);
            Assert.StartsWith($"'{Shown("fixes.md")}' could not be changed: ", failed.Message, StringComparison.Ordinal);
            Assert.Equal(FixesOf072, Text(temp, "fixes.md"));
        }
        finally
        {
            File.SetAttributes(At(temp, "fixes.md"), FileAttributes.Normal);
        }
    }

    /// <summary>
    /// A declared workflow that does not use this one is not held with it, so a remote use of it that cannot be reached stops
    /// nothing, and nothing is asked of its forge; and a dry run asks for none, of one that does use this one either.
    /// </summary>
    [Fact]
    public async Task AnUnrelatedWorkflowsRemoteUse_IsNeverAskedFor()
    {
        using var temp = new TempDirectory();
        var harness = await InitializedAsync(temp);
        var layout = await LayoutAsync(harness, temp.Path);
        var validation = Substitute.For<IWorkflowValidationService>();
        var real = new WorkflowValidationService(harness.ContextLoader, harness.FileSystem, harness.Platform, new DssHarness.Core.Secrets.AgentKeyStore(harness.FileSystem, harness.FilePermissions, harness.Platform), DssHarness.Core.Codebase.CodeGraphExtractors.OfThisBuild);
        var asked = new List<string>();
        var update = new ShippedCopiesUpdate(harness.FileSystem, harness.Platform, validation, harness.OrchestrationStore, harness.RunningTool);

        validation.CheckAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<IReadOnlyDictionary<string, string>>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            asked.Add(call.ArgAt<string>(1));

            return real.CheckAsync(call.ArgAt<string>(0), call.ArgAt<string>(1), call.ArgAt<IReadOnlyDictionary<string, string>>(2), call.ArgAt<CancellationToken>(3));
        });
        Put(temp, "fixes.md", FixesOf072);
        Put(temp, "../mine/mine.yml", "name: mine\nsteps:\n  - name: go\n    use: owner/repo/x/x.yml@v1\n");
        Put(temp, "../both/both.yml", $"name: both\nsteps:\n  - name: far\n    use: owner/repo/x/x.yml@v1\n  - name: near\n    use: ../{Name}/shard-tests/shard-tests.yml\n");

        var lines = new List<string>();

        Assert.Null(await update.UpdateAsync(layout, Name, [Name, "mine", "both"], new(DryRun: true, RemoveRetired: false), lines, Token));
        Assert.Equal([Name], asked);
        Assert.Contains("note    'both' uses a remote workflow, and a dry run fetches nothing: whether it would hold is told as the update is made", lines);

        asked.Clear();

        Assert.Null(await update.UpdateAsync(layout, Name, [Name, "mine"], new(false, false), lines, Token));
        Assert.Equal([Name], asked);
        Assert.Equal(WorkflowTemplates.TextOf("fixes.md"), Text(temp, "fixes.md"));
    }

    /// <summary>A stop part way ends init interrupted (130) with every line of what was done by then.</summary>
    [Fact]
    public async Task AStopPartWay_SaysWhatWasWritten()
    {
        using var temp = new TempDirectory();
        var harness = await InitializedAsync(temp);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Token);

        Put(temp, "fixes.md", FixesOf072);
        Put(temp, "prompts/triage.md", "as it was\n");
        File.AppendAllText(At(temp, ShippedCopies.RecordName), $"{ShippedCopies.DigestOf("as it was\n"u8)} 0.9.0 prompts/triage.md\n");

        var disk = new BeforeEachWrite(harness.FileSystem, path =>
        {
            if (path.StartsWith(At(temp, string.Empty), StringComparison.Ordinal))
            {
                stop.Cancel();
            }
        });
        var stopped = await Init(harness, disk).InitializeAsync(temp.Path, InitRequest.Of(false, updateWorkflows: true, false, false), stop.Token);

        Assert.Equal(HarnessExit.Cancelled, stopped.ExitCode);
        Assert.Single(stopped.Details!, line => line.StartsWith("updated .harness-config/workflows/", StringComparison.Ordinal) && !line.Contains(ShippedCopies.RecordName, StringComparison.Ordinal));
        Assert.StartsWith($"stopped at the {Name} workflow", stopped.Message, StringComparison.Ordinal);
    }

    /// <summary>A record that cannot be written ends init in the code of a file failure, with the files it wrote named. Red where the list is lost.</summary>
    [Fact]
    public async Task ARecordThatCannotBeWritten_LeavesWhatWasWrittenSaid()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();

        await harness.InitializeGitRepositoryAsync(temp.Path, Token);

        var disk = new BeforeEachWrite(harness.FileSystem, path =>
        {
            if (Path.GetFileName(path) == ShippedCopies.RecordName)
            {
                throw new IOException("the disk is full.");
            }
        });
        var failed = await Init(harness, disk).InitializeAsync(temp.Path, Token);

        Assert.Equal(HarnessExit.FileFailed, failed.ExitCode);
        Assert.Contains(ShippedCopies.RecordName, failed.Message, StringComparison.Ordinal);
        Assert.Contains($"created {Shown($"{Name}.yml")}", failed.Details!);
    }

    /// <summary>A directory of the workflow's that leads out of it is written through by nothing: neither the update nor what init makes whole.</summary>
    [Fact]
    public async Task ADirectoryThatLeadsOut_IsWrittenThroughByNothing()
    {
        using var temp = new TempDirectory();
        using var outside = new TempDirectory();
        var harness = await InitializedAsync(temp);
        var prompts = At(temp, "prompts");

        foreach (var file in Directory.GetFiles(prompts))
        {
            File.Move(file, outside.Combine(Path.GetFileName(file)));
        }

        Directory.Delete(prompts);
        TestLinks.OrSkip(() => Directory.CreateSymbolicLink(prompts, outside.Path));
        File.Delete(outside.Combine("triage.md"));
        Put(temp, "fixes.md", FixesOf072);

        var refused = await UpdateAsync(harness, temp);
        var plain = await harness.InitService.InitializeAsync(temp.Path, Token);

        Assert.Equal((HarnessExit.Refused, HarnessExit.Refused), (refused.ExitCode, plain.ExitCode));
        Assert.Contains("leads to", refused.Message, StringComparison.Ordinal);
        Assert.False(File.Exists(outside.Combine("triage.md")));
        Assert.Equal(FixesOf072, Text(temp, "fixes.md"));
    }

    /// <summary>
    /// A run that uses this workflow, one whose state does not read, and one that has only its definition yet each stop the update
    /// in the main checkout; in a worktree, whose files no run reads, it is made, and says what its merge does.
    /// </summary>
    [Fact]
    public async Task ARunThatUsesIt_OneThatDoesNotRead_AndOneBeginning_StopTheUpdate_ButNotInAWorktree()
    {
        using var temp = new TempDirectory();
        using var beside = new TempDirectory();
        var harness = await InitializedAsync(temp);
        var layout = await LayoutAsync(harness, temp.Path);
        var uses = WorkflowResolver.Resolve(
            WorkflowFileParser.Parse("other.yml", $"name: other\nsteps:\n  - name: go\n    use: ../{Name}/x/x.yml\n"),
            "other",
            path => path == $"{Name}/x/x.yml" ? "name: x\nsteps:\n  - name: only\n    type: build\n" : null);

        Assert.Empty(uses.Problems);
        Put(temp, "fixes.md", FixesOf072);
        await harness.CommitAllAsync(temp.Path, "all", Token);

        foreach (var name in new[] { "begins", "uses", "unread" })
        {
            var run = OrchestratorLayout.Of(layout, name);

            harness.RunStands(run);
            harness.OrchestrationStore.WriteDefinition(run, uses.Definition);

            if (name != "begins")
            {
                harness.OrchestrationStore.WriteFlow(run, new FlowFile(1, name, "other", FlowRunContext.DigestOf(uses.Definition), new Dictionary<string, string>(), "Paused", new FlowBudgetRecord(0, 0, 0), 0, [], [], DateTimeOffset.UnixEpoch));
            }

            if (name == "unread")
            {
                File.WriteAllText(run.FlowFile, "{");
            }
        }

        var refused = await UpdateAsync(harness, temp);

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.StartsWith("3 run(s) not done", refused.Message, StringComparison.Ordinal);
        Assert.Contains("  - begins, begun and with no state yet: ", refused.Message, StringComparison.Ordinal);
        Assert.Contains("  - uses, paused: ", refused.Message, StringComparison.Ordinal);
        Assert.Contains("  - unread, whose state does not read", refused.Message, StringComparison.Ordinal);

        var worktree = beside.Combine("wt");

        await harness.RunGitAsync(temp.Path, ["worktree", "add", "--detach", worktree], Token);

        var updated = await harness.InitService.InitializeAsync(worktree, InitRequest.Of(false, updateWorkflows: true, false, false), Token);

        Assert.True(updated.Succeeded, updated.Message);
        Assert.Contains(updated.Details!, line => line.StartsWith("note    this is a worktree: a run reads the main checkout's files", StringComparison.Ordinal));
        Assert.Equal(WorkflowTemplates.TextOf("fixes.md"), File.ReadAllText(Path.Combine(worktree, ".harness-config", "workflows", Name, "fixes.md")));
        Assert.Equal(FixesOf072, Text(temp, "fixes.md"));
    }

    /// <summary>
    /// A run that is not done reads the main checkout's files as it goes, so it stops the update there, named with what ends
    /// the matter, a failed one alike; one that is done, or of another workflow, does not. Red where a run is passed over.
    /// </summary>
    [Theory]
    [InlineData("Paused", Name, true)]
    [InlineData("Failed", Name, true)]
    [InlineData("Done", Name, false)]
    [InlineData("Paused", "other", false)]
    public async Task ARunNotDone_StopsTheUpdateInTheMainCheckout(string status, string workflow, bool refuses)
    {
        using var temp = new TempDirectory();
        var harness = await InitializedAsync(temp);
        var context = await harness.ContextLoader.LoadAsync(temp.Path, Token);
        var run = OrchestratorLayout.Of(context.Layout, "o1");
        var definition = WorkflowFileParser.Parse("other.yml", "name: other\nsteps:\n  - name: go\n    type: build\n");

        Put(temp, "fixes.md", FixesOf072);
        harness.RunStands(run);
        harness.OrchestrationStore.WriteDefinition(run, definition);
        harness.OrchestrationStore.WriteFlow(run, new FlowFile(1, "o1", workflow, FlowRunContext.DigestOf(definition), new Dictionary<string, string>(), status, new FlowBudgetRecord(0, 0, 0), 0, [], [], DateTimeOffset.UnixEpoch));

        var outcome = await UpdateAsync(harness, temp);

        Assert.Equal(refuses ? HarnessExit.Refused : HarnessExit.Success, outcome.ExitCode);
        Assert.Equal(refuses ? FixesOf072 : WorkflowTemplates.TextOf("fixes.md"), Text(temp, "fixes.md"));

        if (refuses)
        {
            Assert.EndsWith(
                $"  - o1, {status.ToLowerInvariant()}: 'dssharness resume-orchestrator o1' goes on with it, 'dssharness delete-orchestrator o1' deletes it",
                outcome.Message,
                StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// A file that is shipped no more is said, and taken out only where that is asked for and nobody edited it. The options that
    /// go with the update are refused without it (10).
    /// </summary>
    [Fact]
    public async Task AFileShippedNoMore_IsTakenOut_OnlyWhereAskedForAndUnedited()
    {
        using var temp = new TempDirectory();
        var harness = await InitializedAsync(temp);
        const string Retired = "prompts/review-scope.md";

        Put(temp, Retired, ScopeOf0617);

        var said = await UpdateAsync(harness, temp);

        Assert.Contains($"note    {Shown(Retired)} is shipped no more, nobody edited it and no declared workflow names it: 'init --update-workflows --remove-retired' takes it out", said.Details!);
        Assert.True(File.Exists(At(temp, Retired)));

        Put(temp, Retired, $"{ScopeOf0617}mine\n");
        await UpdateAsync(harness, temp, removeRetired: true);

        Assert.True(File.Exists(At(temp, Retired)));

        Put(temp, Retired, ScopeOf0617);

        var removed = await UpdateAsync(harness, temp, removeRetired: true);

        Assert.Contains($"removed {Shown(Retired)} (shipped no more, and nobody edited it)", removed.Details!);
        Assert.False(File.Exists(At(temp, Retired)));

        var usage = await Assert.ThrowsAsync<HarnessException>(() => harness.InitService.InitializeAsync(temp.Path, InitRequest.Of(false, false, dryRun: true, removeRetired: false), Token));

        Assert.Equal((HarnessExit.UsageError, "'--dry-run' goes with '--update-workflows'. Nothing was done."), (usage.ExitCode, usage.Message));
    }

    /// <summary>validate-workflow says in one line how many of a shipped workflow's files are behind, and holds the counts in its document.</summary>
    [Fact]
    public async Task ValidateWorkflow_SaysHowManyFilesAreBehind()
    {
        using var temp = new TempDirectory();
        var harness = await InitializedAsync(temp);

        Put(temp, "fixes.md", FixesOf072);

        var checkedNow = new WorkflowValidationReport(temp.Path, [new WorkflowCheck(Name, [$"ok {Shown($"{Name}.yml")} (1 step, 1 reasoning)"])]);
        var copies = harness.ShippedCopiesUpdate.Told(checkedNow);
        var lines = WorkflowValidationReports.Render(checkedNow, json: false, copies);
        var document = JsonNode.Parse(Assert.Single(WorkflowValidationReports.Render(checkedNow, json: true, copies).Data))!;

        Assert.StartsWith($".harness-config/workflows/{Name}/ is behind what this version ships: 1 file(s)", lines.Details![^1], StringComparison.Ordinal);
        Assert.Equal((Name, 1, 0), (document["shipped"]![0]!["workflow"]!.GetValue<string>(), document["shipped"]![0]!["older"]!.GetValue<int>(), document["shipped"]![0]!["edited"]!.GetValue<int>()));
    }

    /// <summary>The real file system, with something done, or raised, right before each whole write of a file.</summary>
    private sealed class BeforeEachWrite(IFileSystem inner, Action<string> before) : PassThroughFileSystem(inner)
    {
        public override void WriteAtomic(string path, Action<Stream> write, CancellationToken cancellationToken)
        {
            before(path);
            base.WriteAtomic(path, write, cancellationToken);
        }

        public override bool WriteAtomicOver(string path, Action<Stream> write, Func<bool> stands, CancellationToken cancellationToken)
        {
            before(path);
            return base.WriteAtomicOver(path, write, stands, cancellationToken);
        }
    }

    /// <summary>The update over <paramref name="disk"/>.</summary>
    private static ShippedCopiesUpdate Over(HarnessFactory harness, IFileSystem disk)
        => new(
            disk,
            harness.Platform,
            new WorkflowValidationService(harness.ContextLoader, disk, harness.Platform, new DssHarness.Core.Secrets.AgentKeyStore(disk, harness.FilePermissions, harness.Platform), DssHarness.Core.Codebase.CodeGraphExtractors.OfThisBuild),
            harness.OrchestrationStore,
            harness.RunningTool);

    /// <summary>init over <paramref name="disk"/>.</summary>
    private static InitService Init(HarnessFactory harness, IFileSystem disk)
        => new(
            disk,
            harness.RepositoryLocator,
            harness.ConfigStore,
            harness.GitIgnoreManager,
            harness.ProjectDetector,
            harness.VerifyGitService,
            harness.AnchorRegistryLocator,
            harness.ToolProvisionService,
            harness.GitClient,
            new ManagedIgnoreCheck(harness.GitClient, harness.FileSystem, harness.Platform, harness.Output),
            harness.Platform,
            harness.PathBudget,
            Over(harness, disk),
            new([], harness.ProcessRunner));

    private static async Task<HarnessLayout> LayoutAsync(HarnessFactory harness, string directory) => (await harness.ContextLoader.LoadAsync(directory, Token)).Layout;

    private static async Task<HarnessFactory> InitializedAsync(TempDirectory temp)
    {
        var harness = new HarnessFactory();

        await harness.InitializeGitRepositoryAsync(temp.Path, Token);

        var made = await harness.InitService.InitializeAsync(temp.Path, Token);

        Assert.True(made.Succeeded, made.Message);

        return harness;
    }

    private static Task<CommandOutcome> UpdateAsync(HarnessFactory harness, TempDirectory temp, bool removeRetired = false)
        => harness.InitService.InitializeAsync(temp.Path, InitRequest.Of(installTools: false, updateWorkflows: true, dryRun: false, removeRetired), Token);

    private static IReadOnlyList<ShippedCopy> Read(HarnessFactory harness, TempDirectory temp) => new ShippedCopies(harness.FileSystem, "1.0.0").Read(At(temp, string.Empty), Name);

    private static string At(TempDirectory temp, string file) => Path.Combine([temp.Path, ".harness-config", "workflows", Name, .. file.Split('/', StringSplitOptions.RemoveEmptyEntries)]);

    private static string Shown(string file) => $".harness-config/workflows/{Name}/{file}";

    private static string Text(TempDirectory temp, string file) => File.ReadAllText(At(temp, file));

    private static void Put(TempDirectory temp, string file, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(At(temp, file))!);
        File.WriteAllText(At(temp, file), text);
    }

    private static IReadOnlyList<string> Snapshot(TempDirectory temp)
        =>
        [
            .. Directory.EnumerateFiles(temp.Combine(".harness-config"), "*", SearchOption.AllDirectories)
                .Order(StringComparer.Ordinal)
                .Select(file => $"{file} {ShippedCopies.DigestOf(File.ReadAllBytes(file))}"),
        ];

    private static string Git(params string[] arguments)
    {
        var start = new ProcessStartInfo("git") { RedirectStandardOutput = true, WorkingDirectory = Prose.RepositoryRoot(), StandardOutputEncoding = Encoding.UTF8 };

        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using var git = Process.Start(start)!;
        var said = git.StandardOutput.ReadToEnd();

        git.WaitForExit();

        return git.ExitCode == 0 ? said : string.Empty;
    }
}
