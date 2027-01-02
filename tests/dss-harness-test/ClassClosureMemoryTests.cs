using System.Text;
using DssHarness.Core.Codebase;

namespace DssHarness.Tests;

/// <summary>What the class-closure check holds of a deleted site's file it reads to judge a record, however large.</summary>
/// <remarks>Measured alone (<see cref="MemoryMeasured"/>): the heap one of them is held to is the process's.</remarks>
[Collection(MemoryMeasured.Name)]
public sealed class ClassClosureMemoryTests
{
    /// <summary>How large the site's file is: a hundred and twenty-eight megabytes.</summary>
    private const int FileBytes = 128 * 1024 * 1024;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// A deleted site's file of a hundred and twenty-eight megabytes, which no graph answers of, is decoded once for the
    /// judgement, streamed, then searched by position, one pass per search - its symbol's name and the pin's test found past
    /// every line before them, each pass reading again what the text no longer holds decoded - in a heap that grows by a few of the text's blocks, never by the file: not an eighth of
    /// it. Red where the file's bytes are read whole and decoded into one string (ReadAllBytes and CodeFileText.Decode, as the
    /// check read a site's file before): the heap holds the bytes and the text, three bytes a byte of the file at the least.
    /// </summary>
    [Fact]
    public async Task ADeletedSitesLargeFile_IsReadStreamedForTheJudgement_NeverHeldWhole()
    {
        using var temp = new TempDirectory();
        var kit = await OrchestrationKit.PrepareAsync(temp);
        var worktree = await CheckStepRunnerTests.HomedAgentAsync(kit);
        var path = Path.Combine(worktree, "db", "huge.sql");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);

        var line = Encoding.UTF8.GetBytes(new string(' ', (1 << 20) - 1) + "\n");

        using (var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, bufferSize: 0))
        {
            for (var written = 0; written < FileBytes; written += line.Length)
            {
                file.Write(line);
            }

            file.Write("CREATE TABLE OldRates (Rate int); -- RatesTest\n"u8);
        }

        var run = CheckStepRunnerTests.ClosureRun(
            kit,
            CheckStepRunnerTests.Class("c-rate", home: "src/Home.cs", symbol: "Home"),
            CheckStepRunnerTests.Entry("c-rate", home: "src/Home.cs", sites: [("db/huge.sql", "dbo.OldRates", "deleted")], searches: [], neighbours: [], tests: ["RatesTest"], axes: ["formats"], claim: "The rate holds over all formats"));
        var runner = CheckStepRunnerTests.Closure(kit, CheckStepRunnerTests.Weighing("db/huge.sql"));
        DssHarness.Core.Orchestration.Flow.FlowStepResult result;

        using (var heap = new HeapWatch(FileBytes / 8))
        {
            result = await runner.RunAsync(run, Token);

            Assert.True(heap.Growth <= FileBytes / 8, $"the heap grew by {heap.Growth:N0} bytes as a file of {FileBytes:N0} was judged, past an eighth of it: {heap.Where}");
        }

        // The name is held past every line before it, and the pin's test is found in the same read: no problem says it is not declared.
        Assert.Equal(
            ["class 'c-rate': the site 'db/huge.sql' is deleted, but whether it still declares 'dbo.OldRates' cannot be told: the run holds no codebase graph of its worktree, and its text holds 'OldRates'"],
            [.. result.Output!["problems"]!.AsArray().Select(problem => problem!.GetValue<string>())]);
    }

    /// <summary>
    /// A deleted site's Nim file of a hundred and twenty-eight megabytes, an underscore Nim's fold leaves out in each of its
    /// words, is searched as the check searches a site's text, as Nim compares names, streamed - each underscore left out inside
    /// the window the search copies, as it copies - in a heap that grows by a few of the text's blocks, never by the file: not an
    /// eighth of it. Red where what the fold leaves out is listed over the whole text first and the text it keeps made of the
    /// runs between, a place and a run held for each underscore.
    /// </summary>
    [Fact]
    public async Task ADeletedSitesLargeNimFile_IsSearchedWithItsUnderscoresLeftOutAsItIsCopied_NeverListedWhole()
    {
        using var temp = new TempDirectory();
        var path = temp.Combine("huge.nim");
        var line = Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat("a_ ", 8 * 1024)).PadRight((1 << 20) - 1) + "\n");

        using (var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, bufferSize: 0))
        {
            for (var written = 0; written < FileBytes; written += line.Length)
            {
                file.Write(line);
            }

            file.Write("proc old_Rate*(): int = 1\n"u8);
        }

        using var text = await CodeText.OpenAsync(() => File.OpenRead(path), path, Token);
        var search = CodebaseGraphQueries.DeclarationSearchWithNoGraph("rates.oldRate").OfFile("src/huge.nim", text);
        string? held;

        using (var heap = new HeapWatch(FileBytes / 8))
        {
            held = search.HeldIn(text);

            Assert.True(heap.Growth <= FileBytes / 8, $"the heap grew by {heap.Growth:N0} bytes as a Nim file of {FileBytes:N0} was searched, past an eighth of it: {heap.Where}");
        }

        Assert.Equal("old_Rate", held);
    }
}
