using System.Text.Json.Nodes;
using DssHarness.Core.Agents;
using DssHarness.Core.Agents.Runtime;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Platform;
using Xunit;

namespace DssHarness.Tests;

/// <summary>What the newest conversation of a step's attempt came to (<see cref="StepProgress"/>), which a context's limit answered <c>while: progress</c> goes on by.</summary>
public sealed class StepProgressTests
{
    private int _calls;

    /// <summary>
    /// The newest conversation is held to every one before it: a file or a symbol an earlier one read is nothing new, however
    /// this machine spells its path, and a call refused is none. An attempt's first conversation is measured
    /// from the tree its first run began on, whatever runs it took since, and one begun from a compaction from the tree that
    /// run began on.
    /// </summary>
    [Fact]
    public void TheNewestConversation_IsHeldToEveryOneBeforeIt()
    {
        AgentEvent[] first = [Began("t0"), .. View("src/a.cs"), .. Kept("read a"), new RunStarted(1), .. Body("n:1")];

        Assert.Equal(["its tree changed", "it read 2 place(s) of the code no conversation before it had"], StepProgress.Of(first, "t1"));
        Assert.Equal(["it read 2 place(s) of the code no conversation before it had"], StepProgress.Of(first, "t0"));

        AgentEvent[] second = [.. first, Began("t1"), Compaction, .. View($"src{Path.DirectorySeparatorChar}a.cs"), .. Kept("read a"), .. Body("n:1"), .. View("src/b.cs", ok: false)];

        Assert.Empty(StepProgress.Of(second, "t1"));
        Assert.Equal(["its tree changed"], StepProgress.Of(second, "t2"));
        Assert.Empty(StepProgress.Of([.. second, Began("t2"), Compaction], "t2"));
    }

    /// <summary>
    /// The agent's own word is no progress: a conversation that kept new lines as done and decided, and changed and read nothing
    /// new, came no further.
    /// </summary>
    [Fact]
    public void WhatTheAgentSaysItDid_IsNoProgress()
    {
        AgentEvent[] read = [Began(null), .. View("src/a.cs"), .. Kept("finding one"), Began(null), Compaction, .. View("src/a.cs")];

        Assert.Empty(StepProgress.Of([.. read, .. Kept("finding one\nfinding two", decided: "no third")], tree: null));
        Assert.Equal(["it read 1 place(s) of the code no conversation before it had"], StepProgress.Of([.. read, .. View("src/b.cs")], tree: null));
    }

    /// <summary>
    /// A tree the attempt had before is no progress: a change written, taken back and written again is told as one the first
    /// time alone. Red where the tree is held to the newest conversation's beginning only.
    /// </summary>
    [Fact]
    public void ATreeAnEarlierConversationBeganOn_IsNoProgress()
    {
        AgentEvent[] back = [Began("t0"), Began("t1"), Compaction];
        AgentEvent[] again = [.. back, Began("t0"), Compaction];

        Assert.Equal(["its tree changed"], StepProgress.Of([Began("t0")], "t1"));
        Assert.Empty(StepProgress.Of(back, "t0"));
        Assert.Empty(StepProgress.Of(again, "t1"));
        Assert.Equal(["its tree changed"], StepProgress.Of(again, "t2"));
    }

    /// <summary>
    /// A file is read by its lines, as its answers number them: the next page of a long one is new, and lines read already are
    /// none, whichever page or range gives them. A page that gives no line whole - inside one wide line - is told by its number.
    /// Red where a file is told by its path alone.
    /// </summary>
    [Fact]
    public void ReadingOnInOneFile_IsProgress_AndReadingItsLinesAgainIsNone()
    {
        AgentEvent[] one = [Began(null), .. Page(1, "page 1 of 3\n1\ta\n2\tb\n[ask on]")];
        AgentEvent[] two = [.. one, Began(null), Compaction, .. Page(2, "page 2 of 3\n3\tc\n4\td")];
        string[] read = ["it read 1 place(s) of the code no conversation before it had"];

        Assert.Equal(read, StepProgress.Of(two, tree: null));
        AgentEvent[] then = [.. two, Began(null), Compaction];
        Assert.Empty(StepProgress.Of([.. then, .. Range(2, "2\tb\n3\tc"), .. Page(1, "page 1 of 3\n1\ta\n2\tb\n[ask on]")], tree: null));
        Assert.Equal(read, StepProgress.Of([.. then, .. Range(4, "4\td\n5\te")], tree: null));
        Assert.Equal(read, StepProgress.Of([.. then, .. Page(3, "page 3 of 3\n…the rest of one wide line")], tree: null));
    }

    /// <summary>The measure is one pass: its steps are the attempt's events, however many conversations it held.</summary>
    [Fact]
    public void TheMeasure_IsLinearInTheAttempt()
    {
        AgentEvent[] Held(int conversations) => [Began("t0"), .. Enumerable.Range(0, conversations).SelectMany(at => (AgentEvent[])[.. View($"src/{at}.cs"), Began($"t{at}"), Compaction])];

        var (few, many) = (Held(100), Held(200));

        Assert.Equal(few.Length, Core.Work.Counted(() => _ = StepProgress.Of(few, "t")));
        Assert.Equal(many.Length, Core.Work.Counted(() => _ = StepProgress.Of(many, "t")));
    }

    /// <summary>The tree's mark is of what the changed paths hold: the same while they do, another where one is written, or gone.</summary>
    [Fact]
    public async Task TheTreesMark_IsOfWhatTheChangedPathsHold()
    {
        using var temp = new TempDirectory();
        var files = new PhysicalFileSystem(FilePermissionsFactory.Create());
        await File.WriteAllTextAsync(temp.Combine("a.txt"), "one", TestContext.Current.CancellationToken);
        Task<string> Mark() => StepProgress.MarkOf(files, temp.Path, ["a.txt", "gone.txt"], TestContext.Current.CancellationToken);

        var began = await Mark();
        Assert.Equal(began, await Mark());

        await File.WriteAllTextAsync(temp.Combine("a.txt"), "two", TestContext.Current.CancellationToken);
        var changed = await Mark();
        File.Delete(temp.Combine("a.txt"));

        Assert.Equal(3, new[] { began, changed, await Mark() }.Distinct().Count());
    }

    private static Compacted Compaction => new("its context", "one", "two", 1, 0, 10, 5);

    private static RunStarted Began(string? tree) => new(1) { Tree = tree };

    private AgentEvent[] View(string path, bool ok = true) => Call(AgentTools.ViewFile, new JsonObject { ["path"] = path }, ok);

    private AgentEvent[] Body(string symbol) => Call(AgentGraphSupport.ToolName, new JsonObject { ["op"] = "body", ["symbols"] = new JsonArray(symbol) });

    private AgentEvent[] Kept(string done, string left = "the rest", string? decided = null)
        => Call(AgentTools.KeepStanding, new JsonObject { ["done"] = done, ["left"] = left, ["next"] = "go on", ["decided"] = decided });

    private AgentEvent[] Page(int page, string answer) => Call(AgentTools.ViewFile, new JsonObject { ["path"] = "ci.log", ["page"] = page }, answer: answer);

    private AgentEvent[] Range(int from, string answer) => Call(AgentTools.ViewFile, new JsonObject { ["path"] = "ci.log", ["start_line"] = from }, answer: answer);

    private AgentEvent[] Call(string tool, JsonObject input, bool ok = true, string answer = "said")
    {
        var id = $"c{++_calls}";

        return [new ToolCallStarted(id, tool, AgentToolRunner.Harness), new ToolCallFinished(id, ok, TimeSpan.Zero, input.ToJsonString(), answer)];
    }
}
