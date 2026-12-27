using System.Text.Json.Nodes;
using DssHarness.Core.Application.Legs;
using DssHarness.Core.Runs;
using DssHarness.Core.Agents;
using DssHarness.Core.Build;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Platform;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Schemas;
using DssHarness.Core.Secrets;

namespace DssHarness.Tests;

/// <summary>
/// A run fills in the <c>buildOutputs</c> of a project that declares none: what a model finds is checked, written into
/// config.json, committed alone on the run's branch, and the step runs again; what the repository does not show is asked of
/// a person, one system at a time; and nothing is written over what is the person's.
/// </summary>
public sealed class BuildOutputsFillTests
{
    private const string Makefile = "add_executable(app main.c)\n";

    private const string List = "1\twritten\tmade\tbin/app\n2\twritten\tmade\tbin/tool\n3\tbefore\tmade\tbin/old\n4\twritten\tunsaid\tobj/main.o\n"
        + "5\twritten\town\tCMakeFiles/app.dir/main.c.o\n6\tbefore\town\tCMakeCache.txt\n";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static readonly WorkflowDefinition Definition = WorkflowFileParser.Parse("workflows/flow/flow.yml", """
        name: flow
        steps:
          - name: build
            type: build
        """);

    /// <summary>
    /// A file the model names out of the list, with a committed line that says what it wrote, is written into config.json -
    /// its comment and every other value as they were - and committed alone, the message saying the file, the line and the
    /// model; the step runs again, and nobody is asked.
    /// </summary>
    [Fact]
    public async Task AFileTheRepositoryShows_IsWrittenAndCommittedAlone_AndTheStepRunsAgain()
    {
        using var temp = new TempDirectory();
        var bed = await Bed.MadeAsync(temp, PlatformNames.Linux);
        var before = File.ReadAllText(bed.Config);
        bed.Kit.Harness.FileSystem.WriteAllTextAtomic(Path.Combine(bed.Kit.Main, "a.txt"), "a person's work\n", Token);
        bed.Finds((PlatformNames.Linux, "bin/app", "CMakeLists.txt", 1, "add_executable(app  main.c)"));

        var ended = (await bed.FillAsync())!;

        var sha = await bed.HeadAsync();
        Assert.Null(ended.Asked);
        Assert.Equal(
            (false, LegExit.Unwitnessed, $"config.json now holds the buildOutputs of 'app' on linux: bin/app (CMakeLists.txt:1, found by the-model), committed as {Core.Output.ReportText.Commit(sha)}; the step runs again"),
            (ended.Passed, ended.Exit, ended.Again));
        Assert.Equal(before.Replace("\"path\": \".\"", "\"path\": \".\", \"buildOutputs\": [\"bin/app\"]", StringComparison.Ordinal), File.ReadAllText(bed.Config));
        Assert.Equal([".harness-config/config.json"], await bed.LinesAsync("show", "--name-only", "--format=", "HEAD"));
        Assert.Equal([" M a.txt"], await bed.LinesAsync("status", "--porcelain"));
        Assert.Equal(
            """
            Declare the buildOutputs of app

            app:
            - linux: bin/app, CMakeLists.txt:1, found by the-model
              add_executable(app main.c)

            Step 'build' of run 'o1' found none declared. A build is held to the files named here:
            change them in .harness-config/config.json where they are not what it is for.

            """.ReplaceLineEndings("\n"),
            await bed.MessageAsync());
    }

    /// <summary>
    /// What the model names is dropped, saying why, where the build left no such file, or left it as one that witnesses nothing -
    /// the build tool's own, an object, one the tool does not say the build makes, one that build did not write - where the line
    /// it cites does not name it, where that line it cites is another's
    /// or no commit holds the file, and where it names none: a person is asked, with the list, and no model is asked again.
    /// </summary>
    [Theory]
    [InlineData("bin/other", "CMakeLists.txt", 1, "add_executable(app main.c)", "for linux it named 'bin/other', and the build of leg 'here' left no 'bin/other'.")]
    [InlineData("../app", "CMakeLists.txt", 1, "add_executable(app main.c)", "for linux it named '../app', and it is no path from the build directory.")]
    [InlineData("bin/app", "CMakeLists.txt", 1, "add_library(app main.c)", "for linux it named 'bin/app', and CMakeLists.txt:1 does not say what it wrote.")]
    [InlineData("bin/app", "CMakeLists.txt", 9, "add_executable(app main.c)", "for linux it named 'bin/app', and CMakeLists.txt:9 does not say what it wrote.")]
    [InlineData("bin/app", "secret.env", 1, "KEY=1", "for linux it named 'bin/app', and no commit of the run's branch holds the file it cites, 'secret.env'.")]
    [InlineData("CMakeCache.txt", "CMakeLists.txt", 1, "add_executable(app main.c)", "for linux it named 'CMakeCache.txt', and it is one the build tool keeps for itself, there whatever was built.")]
    [InlineData("CMakeFiles/app.dir/main.c.o", "CMakeLists.txt", 1, "add_executable(app main.c)", "for linux it named 'CMakeFiles/app.dir/main.c.o', and it is one the build tool keeps for itself, there whatever was built.")]
    [InlineData("obj/main.o", "CMakeLists.txt", 1, "add_executable(app main.c)", "for linux it named 'obj/main.o', and its build tool does not say the build makes it.")]
    [InlineData("bin/old", "CMakeLists.txt", 1, "add_executable(app main.c)", "for linux it named 'bin/old', and the build of leg 'here' did not write it.")]
    [InlineData("bin/tool", "CMakeLists.txt", 1, "add_executable(app main.c)", "for linux it named 'bin/tool', and CMakeLists.txt:1 does not name it.")]
    [InlineData(null, null, 0, null, "nothing it read shows the file on linux.")]
    public async Task WhatDoesNotHold_IsDropped_AndAPersonIsAskedOnce(string? path, string? file, int line, string? text, string why)
    {
        using var temp = new TempDirectory();
        var bed = await Bed.MadeAsync(temp, PlatformNames.Linux);
        var head = await bed.HeadAsync();
        temp.WriteFile("secret.env", "KEY=1\n");

        if (path is not null)
        {
            bed.Finds((PlatformNames.Linux, path, file!, line, text!));
        }

        var asked = (await bed.FillAsync())!.Asked!;

        Assert.Equal((FlowQuestions.BuildOutputs, "choose, retry, abort"), (asked.Kind, string.Join(", ", asked.Options)));
        Assert.Equal(
            "'build' built project 'app', which declares no buildOutputs, so nothing shows that the build made anything. Which file does it make on linux?"
            + $"\nWhy you are asked: a model read the repository's build files: {why}"
            + "\nGive a number, or a path from the build directory. What leg 'here' left, the files its build tool says it makes first:"
            + "\n   1  bin/app\n   2  bin/tool\n   3  bin/old (there before)\n   4  obj/main.o",
            asked.Problem);
        Assert.Equal(head, await bed.HeadAsync());

        _ = await bed.FillAsync();
        Assert.Equal(1, bed.Reader.Asked);
    }

    /// <summary>
    /// A person's choice, by its number or its path, is written and committed as a person's, and its question is taken once; one the list
    /// does not hold is asked again, saying so, with no leg run.
    /// </summary>
    [Theory]
    [InlineData("1", "9", "the list has no number 9: it holds 6 file(s).")]
    [InlineData("1", "6", "'CMakeCache.txt' was not taken: it is one the build tool keeps for itself, there whatever was built.")]
    [InlineData(" bin/app ", "bin/gone", "'bin/gone' was not taken: the build of leg 'here' left no 'bin/gone'.")]
    public async Task APersonsChoice_IsTaken_AndOneTheListDoesNotHoldIsAskedAgain(string text, string wrong, string why)
    {
        using var temp = new TempDirectory();
        var bed = await Bed.MadeAsync(temp, PlatformNames.Linux);
        _ = await bed.FillAsync();

        var again = (await bed.AnsweredAsync("q1", wrong))!.Asked!;
        Assert.StartsWith($"{why}\n'build' built project 'app'", again.Problem, StringComparison.Ordinal);

        var ended = (await bed.AnsweredAsync("q2", text))!;

        Assert.StartsWith("config.json now holds the buildOutputs of 'app' on linux: bin/app (named by a person (q2)), committed as ", ended.Again, StringComparison.Ordinal);
        Assert.Equal("""["bin/app"]""", bed.Outputs());
        Assert.Null(await bed.AnsweredAsync("q2", text));
    }

    /// <summary>
    /// The configuration's reader refuses an entry that leaves out a system a leg builds on, so what is found of one is kept, and
    /// said, until each has its file: of a system no leg ran on, by a line that names the file, or by the path a person gives.
    /// </summary>
    [Fact]
    public async Task EachSystemALegBuildsOn_HasItsFile_BeforeAnythingIsWritten()
    {
        using var temp = new TempDirectory();
        var bed = await Bed.MadeAsync(temp, PlatformNames.Linux, PlatformNames.Windows, PlatformNames.MacOs);
        bed.Finds(
            (PlatformNames.Linux, "bin/app", "CMakeLists.txt", 1, "add_executable(app main.c)"),
            (PlatformNames.Windows, "bin/app.exe", "CMakeLists.txt", 1, "add_executable(app main.c)"),
            (PlatformNames.MacOs, "bin/other", "CMakeLists.txt", 1, "add_executable(app main.c)"));

        var asked = (await bed.FillAsync())!.Asked!;

        Assert.Equal(
            "'build' built project 'app', which declares no buildOutputs, so nothing shows that the build made anything. Which file does it make on macos?"
            + "\nWhy you are asked: a model read the repository's build files: for macos it named 'bin/other', and CMakeLists.txt:1 does not name it."
            + "\nFound already: linux: bin/app (CMakeLists.txt:1, found by the-model); windows: bin/app.exe (CMakeLists.txt:1, found by the-model)."
            + "\nNo leg left a list of its files on macos: give the path from the build directory, as bin/app. The first build there checks it.",
            asked.Problem);
        Assert.Null(bed.Outputs());

        Assert.NotNull((await bed.AnsweredAsync("q1", "bin/app"))!.Again);
        Assert.Equal("""[{"linux":"bin/app","windows":"bin/app.exe","macos":"bin/app"}]""", bed.Outputs());
    }

    /// <summary>
    /// Of a system no leg ran on, the directory is shown by the line, or by where the same build put its file on a system that
    /// has a list; else a person is asked. Where no file a list holds may witness the build, no model is asked of it at all.
    /// </summary>
    [Fact]
    public async Task ADirectoryNothingShows_IsAsked_AndAListWithNoWitnessAsksNoModel()
    {
        using var temp = new TempDirectory();
        var bed = await Bed.MadeAsync(temp, PlatformNames.Linux, PlatformNames.Windows);
        bed.Finds((PlatformNames.Windows, "out/app.exe", "CMakeLists.txt", 1, "add_executable(app main.c)"), (PlatformNames.Linux, "bin/app", "CMakeLists.txt", 1, "add_executable(app main.c)"));

        Assert.Contains(
            "for windows it named 'out/app.exe', and no build ran there, and nothing shows its directory.",
            (await bed.FillAsync())!.Asked!.Problem,
            StringComparison.Ordinal);

        Assert.StartsWith("'CMakeCache.txt' was not taken: it is one the build tool keeps for itself, there whatever was built.\n", (await bed.AnsweredAsync("q1", "CMakeCache.txt"))!.Asked!.Problem, StringComparison.Ordinal);

        using var bare = new TempDirectory();
        var barren = await Bed.MadeAsync(bare, PlatformNames.Linux);
        barren.Left("1\tbefore\tmade\tbin/app\n2\twritten\tunsaid\tobj/main.o\n");

        Assert.Contains(
            "\nWhy you are asked: no file the build left on linux is one its build tool says it makes and it wrote.\n",
            (await barren.FillAsync())!.Asked!.Problem,
            StringComparison.Ordinal);
        Assert.Equal(0, barren.Reader.Asked);
    }

    /// <summary>A line names a file by its name, whole, or by that with no ending and no <c>lib</c> before it: another file's name, or a directory's, names nothing.</summary>
    [Theory]
    [InlineData("add_executable(app main.c)", "bin/app.exe", true)]
    [InlineData("add_library(core SHARED c.c)", "lib/libcore.so", true)]
    [InlineData("OUTPUT ${CMAKE_BINARY_DIR}/firmware.bin", "firmware.bin", true)]
    [InlineData("\"App\", \"App\\App.csproj\"", "bin/App/debug/App.dll", true)]
    [InlineData("add_executable(app main.c)", "obj/main.o", false)]
    [InlineData("add_executable(tool src/app/main.c)", "bin/app", false)]
    [InlineData("add_executable(my-app main.c)", "bin/app", false)]
    [InlineData("add_executable(app main.c)", "bin/.exe", false)]
    [InlineData("add_executable(application main.c)", "bin/app", false)]
    public void ALine_NamesAFile_ByItsWholeName(string line, string path, bool names)
        => Assert.Equal(names, BuildOutputsFill.NamesTheFile(line, path));

    /// <summary>
    /// A run stopped between its write of config.json and the commit is settled by its next step: committed where the file
    /// still holds the write, whether git had it staged or not; nothing said where it was put back; and asked of a person where
    /// it was changed since, their edit left as it is. Each commit it made is the run's newest by its own records, one made
    /// just before the stop among them, whatever a hook made of its message, and never one a person made
    /// beside work of theirs; one another commit of the run stands on by then is not the newest. Red where it is kept nowhere,
    /// or goes by when it was written down (FoldLedger.OwnAsync), or is known by its message (ConfigCommit). An attempt that
    /// does not hold the main tree leaves it to one that does.
    /// </summary>
    [Theory]
    [InlineData("written")]
    [InlineData("staged")]
    [InlineData("putBack")]
    [InlineData("edited")]
    [InlineData("committed")]
    [InlineData("committedUnderAHook")]
    [InlineData("committedByAPerson")]
    [InlineData("committedOn")]
    public async Task AWriteAStoppedRunLeft_IsSettledByItsNextStep(string how)
    {
        using var temp = new TempDirectory();
        var bed = await Bed.MadeAsync(temp, PlatformNames.Linux);
        var before = File.ReadAllBytes(bed.Config);
        var after = File.ReadAllText(bed.Config).Replace("\"path\": \".\"", "\"path\": \".\", \"buildOutputs\": [\"bin/app\"]", StringComparison.Ordinal);
        JsonStateFile.Write(bed.Kit.Harness.FileSystem, bed.Kit.Layout.ConfigWriteFile, new ConfigWrite(ConfigWrite.CurrentSchema, "the buildOutputs of 'app'", "Declare them\n", before, System.Text.Encoding.UTF8.GetBytes(after), Assert.Single(await bed.LinesAsync("rev-parse", "HEAD"))), Token);
        File.WriteAllText(bed.Config, how == "edited" ? after + "// mine\n" : after);

        if (how is "staged" or "putBack")
        {
            await bed.Kit.GitAsync(bed.Kit.Main, "add", "--", ".harness-config/config.json");
        }

        if (how == "putBack")
        {
            File.WriteAllBytes(bed.Config, before);
        }

        if (how.StartsWith("committed", StringComparison.Ordinal))
        {
            if (how == "committedByAPerson")
            {
                File.AppendAllText(Path.Combine(bed.Kit.Main, "CMakeLists.txt"), "# mine\n");
            }

            await bed.Kit.GitAsync(bed.Kit.Main, "commit", "-q", "-am", how is "committed" or "committedOn" ? "Declare them" : "[x] another subject");
            await bed.Kit.GitAsync(bed.Kit.Main, "commit", "-q", "--allow-empty", "-m", "a person's, on top");
        }

        if (how == "committedOn")
        {
            // Another item's commit step, in the session that took the run up, before any leg step settled the write.
            var ledger = new FoldLedger(bed.Kit.Harness.OrchestrationStore, bed.Kit.Harness.FileSystem, TimeProvider.System);
            var fold = await ledger.IntendAsync(bed.Kit.Layout, bed.Kit.Main, "fold", 1, "fold", "a1", new AgentPlanned([], [], [], [], null) { Written = ["a.txt"] }, FlowOwnChanges.None, OrchestrationKit.Spelt, Token);
            ledger.Committed(bed.Kit.Layout, ledger.Staging(bed.Kit.Layout, "commit", 1, null, [new FlowCommitPath("a.txt", null)], [fold]), Assert.Single(await bed.LinesAsync("rev-parse", "HEAD")));
        }

        var waits = (await bed.BeganAsync(writes: false))!;
        Assert.True(waits.ThenWrites);
        Assert.True(File.Exists(bed.Kit.Layout.ConfigWriteFile));

        var ended = await bed.BeganAsync();

        switch (how)
        {
            case "edited":
                Assert.Equal(
                    "This run was stopped while it wrote the buildOutputs of 'app' into config.json, and the file was changed since (M .harness-config/config.json)."
                    + " Nothing was written over it: commit what it is to hold, or undo it, then answer retry.",
                    ended!.Asked!.Problem);
                Assert.Equal(after + "// mine\n", File.ReadAllText(bed.Config));

                await bed.Kit.GitAsync(bed.Kit.Main, "commit", "-q", "-am", "mine");
                Assert.Null(await bed.BeganAsync());
                break;
            case "committed" or "committedUnderAHook" or "committedByAPerson" or "committedOn":
                Assert.Null(ended);
                break;
            case "putBack":
                Assert.Null(ended);
                Assert.Empty(await bed.LinesAsync("status", "--porcelain"));
                break;
            default:
                Assert.StartsWith("config.json now holds the buildOutputs of 'app', committed as ", ended!.Again, StringComparison.Ordinal);
                Assert.Equal([".harness-config/config.json"], await bed.LinesAsync("show", "--name-only", "--format=", "HEAD"));
                Assert.Equal("Declare them\n", await bed.MessageAsync());
                break;
        }

        Assert.False(File.Exists(bed.Kit.Layout.ConfigWriteFile));
        Assert.Equal(
            how is "edited" or "putBack" or "committedByAPerson" ? null : Assert.Single(await bed.LinesAsync("rev-parse", how is "committed" or "committedUnderAHook" ? "HEAD~1" : "HEAD")),
            FoldLedger.NewestCommit(bed.Kit.Harness.OrchestrationStore.ReadFolds(bed.Kit.Layout)));
    }

    /// <summary>A person's edit made while the commit's hook ran is never written over by putting the file back: it is left, out of the index, and the question says so.</summary>
    [Fact]
    public async Task AnEditMadeWhileTheCommitRan_IsLeftAsItIs()
    {
        using var temp = new TempDirectory();
        var bed = await Bed.MadeAsync(temp, PlatformNames.Linux);
        bed.Finds((PlatformNames.Linux, "bin/app", "CMakeLists.txt", 1, "add_executable(app main.c)"));
        bed.Hook("echo '// mine' >> .harness-config/config.json\nexit 1\n");

        var asked = (await bed.FillAsync())!.Asked!;

        Assert.Contains("could not be committed, so it was left as it stands, for it was changed while the commit was made: ", asked.Problem, StringComparison.Ordinal);
        Assert.EndsWith("// mine\n", File.ReadAllText(bed.Config), StringComparison.Ordinal);
        Assert.Equal("""["bin/app"]""", bed.Outputs());
        Assert.Equal([" M .harness-config/config.json"], await bed.LinesAsync("status", "--porcelain"));
        Assert.False(File.Exists(bed.Kit.Layout.ConfigWriteFile));
    }

    /// <summary>A commit git refuses, whose hook a <c>dotnet</c> could not run in, says that beside git's words: the hook's own do not.</summary>
    [Fact]
    public async Task ACommitThatWasRefused_SaysWhatKeptItsHooksDotnetFromRunning()
    {
        using var temp = new TempDirectory();
        var bed = (await Bed.MadeAsync(temp, PlatformNames.Linux)).Under(TestIsolation.Under(new PassThroughMechanism(), unreadied: ".NET SDK 1 has run nothing"));
        bed.Finds((PlatformNames.Linux, "bin/app", "CMakeLists.txt", 1, "add_executable(app main.c)"));
        bed.Hook("exit 1\n");

        var asked = (await bed.FillAsync())!.Asked!;

        Assert.Contains("could not be committed, so it was put back as it was: ", asked.Problem, StringComparison.Ordinal);
        Assert.EndsWith(" .NET SDK 1 has run nothing.", asked.Problem, StringComparison.Ordinal);
    }

    /// <summary>
    /// The attempt that finds the file without holding the main tree writes nothing: the next one holds it and writes. A step asks
    /// for the projects its own legs lacked alone, and where another asks for the same file already, waits on that question; the
    /// one answer serves both.
    /// </summary>
    [Fact]
    public async Task AWriteWaitsForTheMainTree_AndOneFileIsAskedForOnce()
    {
        using var temp = new TempDirectory();
        var bed = await Bed.MadeAsync(temp, PlatformNames.Linux);

        Assert.Empty((await bed.FillAsync(instance: "first"))!.AskedBy);
        var second = (await bed.FillAsync(instance: "second"))!;
        Assert.Equal(("first", FlowQuestions.BuildOutputs), (Assert.Single(second.AskedBy), second.Asked!.Kind));
        Assert.Equal(1, bed.Reader.Asked);

        Assert.StartsWith("config.json now holds", (await bed.AnsweredAsync("q1", "1", instance: "second"))!.Again, StringComparison.Ordinal);
        Assert.Equal("every project it built declares its buildOutputs in config.json now, so the step runs again", (await bed.AnsweredAsync("q1", "1", instance: "first"))!.Again);
        Assert.Null(await bed.BeganAsync(instance: "first"));

        using var other = new TempDirectory();
        var waiting = await Bed.MadeAsync(other, PlatformNames.Linux);
        waiting.Finds((PlatformNames.Linux, "bin/app", "CMakeLists.txt", 1, "add_executable(app main.c)"));

        var found = (await waiting.FillAsync(writes: false))!;
        Assert.Equal((true, "which file each build makes is known of 'app', so the step writes it into config.json next, holding the main tree"), (found.ThenWrites, found.Again));
        Assert.Null(waiting.Outputs());

        Assert.StartsWith("config.json now holds", (await waiting.BeganAsync())!.Again, StringComparison.Ordinal);
        Assert.Equal("""["bin/app"]""", waiting.Outputs());
    }

    /// <summary>
    /// Every step that asked for a file is said to one that lacks it too, for the first may be one whose question was withdrawn;
    /// and an answer to another question is its owner's: what the step's legs lacked before is let go of, and asks nothing.
    /// </summary>
    [Fact]
    public async Task EveryAskerIsSaid_AndAnotherQuestionsAnswerIsLeftToItsOwner()
    {
        using var temp = new TempDirectory();
        var bed = await Bed.MadeAsync(temp, PlatformNames.Linux);

        _ = await bed.FillAsync(instance: "first");
        _ = await bed.FillAsync(instance: "first+2");
        Assert.Equal(["first", "first+2"], (await bed.FillAsync())!.AskedBy.Order(StringComparer.Ordinal));

        Assert.Null(await bed.GivenAsync(new FlowAnswerGiven("q9", FlowQuestions.Yes, null, FlowQuestions.CompilerId, 1)));

        // Its entry is gone, so the attempt after it goes on by its legs alone.
        Assert.Null(await bed.BeganAsync());
        Assert.Null(bed.Outputs());
    }

    /// <summary>
    /// A .NET file stands in the directory of its leg's configuration, with the framework after it where a project names several:
    /// it is written with the placeholder every leg fills, whichever leg's list or line named it, and on a system no leg ran on
    /// it is taken where the same build put it elsewhere - so nobody is asked, and no leg is held to another's file.
    /// </summary>
    [Theory]
    [InlineData("")]
    [InlineData("_net10.0")]
    public async Task ADotnetFile_IsWrittenForEveryConfiguration_AndForASystemNoLegRanOn(string framework)
    {
        using var temp = new TempDirectory();
        var bed = await Bed.MadeAsync(temp, PlatformNames.Linux, PlatformNames.Windows);
        static string Leg(string os, string config) => $"{{ \"os\": \"{os}\", \"processor\": \"x86_64\", \"config\": \"{config}\" }}";

        File.WriteAllText(
            bed.Config,
            "{\n  \"worktrees\": { \"root\": \".worktrees\" },\n  \"projects\": [{ \"name\": \"app\", \"type\": \"dotnet\", \"path\": \"App.slnx\" }],\n"
            + "  \"buildConfigs\": { \"debug\": { \"dotnetConfiguration\": \"Debug\" }, \"release\": { \"dotnetConfiguration\": \"Release\" } },\n"
            + $"  \"legs\": {{ \"here\": {Leg("linux", "debug")}, \"rel\": {Leg("linux", "release")}, \"win\": {Leg("windows", "debug")}, \"winrel\": {Leg("windows", "release")} }}\n}}\n");
        await bed.Kit.Harness.CommitAllAsync(bed.Kit.Main, "a .NET project", Token);
        bed.Left($"1\twritten\tmade\tbin/app/debug{framework}/app.dll\n");
        bed.Left($"1\twritten\tmade\tbin/app/release{framework}/app.dll\n", "rel");
        bed.Finds(
            (PlatformNames.Linux, $"bin/app/debug{framework}/app.dll", "CMakeLists.txt", 1, "add_executable(app main.c)"),
            (PlatformNames.Windows, $"bin/app/debug{framework}/app.dll", "CMakeLists.txt", 1, "add_executable(app main.c)"));

        var ended = (await bed.FillAsync(legs: ["here", "rel"]))!;

        Assert.True(ended.Asked is null, ended.Asked?.Problem);
        Assert.Equal($"[\"bin/app/{{configDir}}{framework}/app.dll\"]", bed.Outputs());
    }

    /// <summary>
    /// Nothing is written over changes of config.json nobody committed, with something in the index, or on another branch than
    /// the run's; a commit git refuses leaves the file and the index as they were. Each asks, naming what to do, and what was
    /// found is written once it is done, with no model asked again.
    /// </summary>
    [Theory]
    [InlineData("edited", "and '.harness-config/config.json' has changes nobody committed (M .harness-config/config.json). Nothing was written over them: commit or undo them, then answer retry.")]
    [InlineData("staged", "and it is committed alone, while the index holds M  a.txt. Nothing was written: commit or unstage it, then answer retry.")]
    [InlineData("branch", "'build' works on 'main', the branch the run started on, and the main checkout is on 'other' now: check out 'main', then resume. Nothing was written.")]
    [InlineData("refused", "Put right what git reported, then answer retry.")]
    public async Task WhatIsThePersons_IsLeftAsItIs_AndSaid(string how, string said)
    {
        using var temp = new TempDirectory();
        var bed = await Bed.MadeAsync(temp, PlatformNames.Linux);
        bed.Finds((PlatformNames.Linux, "bin/app", "CMakeLists.txt", 1, "add_executable(app main.c)"));
        switch (how)
        {
            case "edited":
                File.AppendAllText(bed.Config, "// mine\n");
                break;
            case "staged":
                temp.WriteFile("a.txt", "staged\n");
                await bed.Kit.GitAsync(bed.Kit.Main, "add", "--", "a.txt");
                break;
            case "branch":
                await bed.Kit.GitAsync(bed.Kit.Main, "checkout", "-q", "-b", "other");
                break;
            default:
                bed.Hook("echo no such message >&2\nexit 1\n");
                break;
        }

        var (head, text, status) = (await bed.HeadAsync(), File.ReadAllText(bed.Config), await bed.LinesAsync("status", "--porcelain"));

        var asked = (await bed.FillAsync())!.Asked!;

        Assert.StartsWith("config.json ", asked.Problem, StringComparison.Ordinal);
        Assert.Contains("'app' on linux: bin/app (CMakeLists.txt:1, found by the-model)", asked.Problem, StringComparison.Ordinal);
        Assert.EndsWith(said, asked.Problem, StringComparison.Ordinal);
        Assert.Equal(["retry", "abort"], asked.Options);
        Assert.Equal((head, text), (await bed.HeadAsync(), File.ReadAllText(bed.Config)));
        Assert.Equal(status, await bed.LinesAsync("status", "--porcelain"));

        switch (how)
        {
            case "edited":
                await bed.Kit.GitAsync(bed.Kit.Main, "commit", "-q", "-am", "mine");
                break;
            case "staged":
                await bed.Kit.GitAsync(bed.Kit.Main, "commit", "-q", "-m", "mine");
                break;
            case "branch":
                await bed.Kit.GitAsync(bed.Kit.Main, "checkout", "-q", "main");
                break;
            default:
                File.Delete(temp.Combine(".git", "hooks", "commit-msg"));
                break;
        }

        Assert.NotNull((await bed.FillAsync())!.Again);
        Assert.Equal("""["bin/app"]""", bed.Outputs());
        Assert.Equal(how == "edited", File.ReadAllText(bed.Config).Contains("// mine", StringComparison.Ordinal));
        Assert.Equal(1, bed.Reader.Asked);
    }

    /// <summary>
    /// A step whose legs are red for another compiler than their toolchain declares asks a person, showing what CMake found;
    /// taken, it is written into config.json as the declaration and committed alone, and the step runs again. Not over edits
    /// of the file nobody committed: the question says so, and is asked again.
    /// </summary>
    [Fact]
    public async Task AnotherCompilerThanDeclared_IsAsked_AndTakenIsWrittenAndCommittedAlone()
    {
        using var temp = new TempDirectory();
        var bed = await Bed.MadeAsync(temp, PlatformNames.Linux);
        await bed.DeclareAsync("{ \"C\": \"MSVC\", \"CXX\": \"GNU\" }");
        var asked = await bed.CompilersAsync(("here", "GNU"));

        Assert.Equal((FlowQuestions.CompilerId, "yes, no, abort"), (asked.Kind, string.Join(", ", asked.Options)));
        Assert.Equal(
            "'build': CMake configured a build with another compiler than its toolchain's compilerId declares, so nothing was built:"
            + " toolchain 'gcc' declares C as MSVC, and CMake found GNU 13.2.0 (leg 'here')."
            + " To keep the declaration, name the compiler it means under the toolchain's env or cacheVars, commit it, and answer no."
            + " To declare what CMake found, answer yes: it is written into config.json and committed alone.",
            asked.Problem);
        Assert.Null(await bed.TakenAsync(attempt: 2));

        var text = File.ReadAllText(bed.Config);
        File.AppendAllText(bed.Config, "// mine\n");
        var refused = (await bed.TakenAsync())!.Asked!;
        Assert.StartsWith(
            "config.json is to hold what CMake found as compilerId: toolchain 'gcc' C: GNU, not MSVC, and '.harness-config/config.json' has changes nobody committed (M .harness-config/config.json). "
            + "Nothing was written over them: commit or undo them, then answer yes.\n'build': CMake configured",
            refused.Problem,
            StringComparison.Ordinal);
        File.WriteAllText(bed.Config, text);

        var ended = (await bed.TakenAsync())!;

        Assert.StartsWith("config.json now holds what CMake found as compilerId: toolchain 'gcc' C: GNU, not MSVC, committed as ", ended.Again, StringComparison.Ordinal);
        Assert.Equal(text.Replace("\"C\": \"MSVC\"", "\"C\": \"GNU\"", StringComparison.Ordinal), File.ReadAllText(bed.Config));
        Assert.Equal([".harness-config/config.json"], await bed.LinesAsync("show", "--name-only", "--format=", "HEAD"));
        Assert.Equal(
            "Declare the compiler CMake finds as compilerId\n\n- gcc, C: GNU 13.2.0, where MSVC was declared\n\nStep 'build' of run 'o1' met the difference, and a person took what CMake found (q1).\n",
            await bed.MessageAsync());

        // Taken once: the step's legs run on what is there now.
        Assert.Null(await bed.TakenAsync());
    }

    /// <summary>Legs of one toolchain that found different compilers cannot be held to one declaration, so taking it is not offered.</summary>
    [Fact]
    public async Task DifferentCompilersOfOneToolchain_AreNotOfferedToBeTaken()
    {
        using var temp = new TempDirectory();
        var bed = await Bed.MadeAsync(temp, PlatformNames.Linux, PlatformNames.MacOs);
        await bed.DeclareAsync("{ \"C\": \"MSVC\" }");

        var asked = await bed.CompilersAsync(("here", "GNU"), (PlatformNames.MacOs, "AppleClang"));

        Assert.Equal(["retry", "abort"], asked.Options);
        Assert.EndsWith("One toolchain's legs found different compilers, so no one declaration holds them: give each its own toolchain.", asked.Problem, StringComparison.Ordinal);
    }

    /// <summary>A project that came to declare its outputs since the step read the configuration is not written over: the step runs again on what is there.</summary>
    [Fact]
    public async Task AProjectThatDeclaresThemByNow_IsLeftAsItIs_AndTheStepRunsAgain()
    {
        using var temp = new TempDirectory();
        var bed = await Bed.MadeAsync(temp, PlatformNames.Linux);
        var read = await bed.Kit.Harness.ContextLoader.LoadAsync(bed.Kit.Main, Token);
        File.WriteAllText(bed.Config, File.ReadAllText(bed.Config).Replace("\"path\": \".\"", "\"path\": \".\", \"buildOutputs\": [\"mine\"]", StringComparison.Ordinal));

        var ended = (await bed.FillAsync(read))!;

        Assert.Equal("every project it built declares its buildOutputs in config.json now, so the step runs again", ended.Again);
        Assert.Equal(("""["mine"]""", 0), (bed.Outputs(), bed.Reader.Asked));
    }

    /// <summary>
    /// The list of a build directory: a line each, numbered, what the build tool says the build makes before what it says nothing
    /// of and its own last, those the build wrote first in each and the shallowest before the others, this tool's own records left out.
    /// </summary>
    [Fact]
    public void TheListOfABuildDirectory_HasWhatTheBuildWroteFirst()
    {
        using var temp = new TempDirectory();
        var files = new HarnessFactory().FileSystem;
        var began = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);

        foreach (var (file, written) in new[] { ("CMakeCache.txt", false), ("obj/deep/main.o", true), ("bin/deep/app", true), ("bin/app", true), ("bin/old", false), (BuildRecord.FileName, true) })
        {
            temp.WriteFile(Path.Combine("build", file), "x");
            File.SetLastWriteTimeUtc(temp.Combine("build", file), written ? began : began.AddSeconds(-5));
        }

        var records = new LegRecords(temp.Combine("run"), "here");
        BuildOutputsList.Keep(files, records, temp.Combine("build"), began, path => path == "CMakeCache.txt" ? BuiltFileKind.Own : DotnetAdapter.KindOf(path) is BuiltFileKind.Made ? BuiltFileKind.Made : BuiltFileKind.Unsaid);

        var text = File.ReadAllText(records.PhaseLog(BuildOutputsList.Phase));
        Assert.Equal("1\twritten\tmade\tbin/app\n2\twritten\tmade\tbin/deep/app\n3\tbefore\tmade\tbin/old\n4\twritten\tunsaid\tobj/deep/main.o\n5\tbefore\town\tCMakeCache.txt\n", text);
        Assert.Equal(
            [new BuiltFile("bin/app", true), new("bin/deep/app", true), new("bin/old", false), new("obj/deep/main.o", true, BuiltFileKind.Unsaid), new("CMakeCache.txt", false, BuiltFileKind.Own)],
            BuildOutputsList.Read(text));
        Assert.Equal([true, true, false, false, false], BuildOutputsList.Read(text).Select(file => file.Witnesses));
        Assert.Equal(
            [BuiltFileKind.Made, BuiltFileKind.Own, BuiltFileKind.Own, BuiltFileKind.Unsaid],
            new[] { "bin/App/debug/App.dll", "obj/App/debug/App.dll", ".harness-witness/x", "TestResults/a.trx" }.Select(DotnetAdapter.KindOf));
    }

    /// <summary>
    /// What the model answered is kept before anything of it is checked: where git does not answer the check, the next run of
    /// the step checks that same answer, asking no model again. Red where a paid answer is lost with the check.
    /// </summary>
    [Fact]
    public async Task AnAnswerGitDoesNotLetItCheck_IsCheckedByTheNextRun_TheModelNotAskedAgain()
    {
        using var temp = new TempDirectory();
        var bed = await Bed.MadeAsync(temp, PlatformNames.Linux);
        bed.Finds((PlatformNames.Linux, "bin/app", "CMakeLists.txt", 1, "add_executable(app main.c)"));
        var head = await bed.HeadAsync();
        var silent = true;
        var git = new InterceptingGitClient(bed.Kit.Harness.GitClient) { ResolveCommitFails = (_, reference) => silent && reference == "HEAD" };

        _ = await Assert.ThrowsAsync<HarnessException>(() => bed.Over(git).FillAsync());
        silent = false;
        bed.Finds();
        var ended = (await bed.Over(git).FillAsync())!;

        Assert.Equal(1, bed.Reader.Asked);
        Assert.StartsWith("config.json now holds the buildOutputs of 'app' on linux: bin/app (CMakeLists.txt:1, found by the-model), committed as ", ended.Again, StringComparison.Ordinal);
        Assert.NotEqual(head, await bed.HeadAsync());
    }

    /// <summary>
    /// A write of config.json git committed and whose id it then did not say is said to stand, and left for the step's next
    /// run to settle, which finds it committed: nothing is put back over it, and what ended the step is not hidden by what
    /// cleaning up met.
    /// </summary>
    [Fact]
    public async Task AWriteCommitted_WhoseIdGitDoesNotSay_StandsAndIsSettledByTheNextRun()
    {
        using var temp = new TempDirectory();
        var bed = await Bed.MadeAsync(temp, PlatformNames.Linux);
        bed.Finds((PlatformNames.Linux, "bin/app", "CMakeLists.txt", 1, "add_executable(app main.c)"));
        var git = new InterceptingGitClient(bed.Kit.Harness.GitClient) { ResolveCommitFails = (_, reference) => reference == "HEAD" && File.ReadAllText(bed.Config).Contains("buildOutputs", StringComparison.Ordinal) };

        var said = await Assert.ThrowsAsync<HarnessException>(() => bed.Over(git).FillAsync());

        Assert.StartsWith("git made the commit, which stands, and its id could not be read: ", said.Message, StringComparison.Ordinal);
        Assert.Empty(await bed.LinesAsync("status", "--porcelain"));
        Assert.Equal([".harness-config/config.json"], await bed.LinesAsync("show", "--name-only", "--format=", "HEAD"));

        Assert.Equal("every project it built declares its buildOutputs in config.json now, so the step runs again", (await bed.BeganAsync())!.Again);
        Assert.False(File.Exists(bed.Kit.Layout.ConfigWriteFile));
    }

    /// <summary>
    /// In a run, a fill whose commit git made and whose id it did not say - written by the attempt after the one whose legs
    /// lacked it, before any leg of its own runs - says in its attempt that the commit stands and is run again, and that run
    /// finds the write committed, so the build goes on with what is declared, no model asked twice and nobody asked.
    /// </summary>
    [Fact]
    public async Task AFillWhoseCommitGitDidNotName_RunsTheStepAgain_AndSaysTheCommitStands()
    {
        using var temp = new TempDirectory();
        var bed = await Bed.MadeAsync(temp, PlatformNames.Linux);
        bed.Finds((PlatformNames.Linux, "bin/app", "CMakeLists.txt", 1, "add_executable(app main.c)"));
        var attempt = 0;
        int? silent = null;
        var git = new InterceptingGitClient(bed.Kit.Harness.GitClient)
        {
            // Silent for the whole attempt that writes, once it wrote.
            ResolveCommitFails = (_, reference) => reference == "HEAD" && File.ReadAllText(bed.Config).Contains("buildOutputs", StringComparison.Ordinal) && (silent ??= attempt) == attempt,
        };
        var harness = bed.Kit.Harness;
        var legs = new Undeclared(bed.Recorded, () => File.ReadAllText(bed.Config).Contains("buildOutputs", StringComparison.Ordinal));
        var runner = new BuildStepRunner(harness.ContextLoader, harness.Platform, harness.OrchestrationStore, harness.FileSystem, harness.Output, harness.ChildSessions, legs, new TestIsolation(), harness.GraphSyncs, bed.Over(git).Fill);

        var (step, waits) = await RunOfOneStep.EndsAsync("name: flow\nsteps:\n  - name: build\n    type: build\n", runner, bed.Kit.Main, OrchestrationKit.Orchestrator, "main", begins: begun => attempt = begun);

        Assert.Equal((FlowInstanceState.Done, (string?)null), (step.State, step.Error));
        Assert.Contains(10, waits);
        var ended = Assert.Single(step.Measure!.Attempts!, one => one.N == silent);
        Assert.Equal(LegExit.InputsMoved, ended.Exit);
        Assert.StartsWith("git made the commit, which stands, and its id could not be read: ", ended.Error, StringComparison.Ordinal);
        Assert.Equal(1, bed.Reader.Asked);
    }

    /// <summary>Legs whose one leg lacks what its project declares until <paramref name="declared"/> says it does.</summary>
    private sealed class Undeclared(string records, Func<bool> declared) : IBuildLegs
    {
        /// <inheritdoc/>
        public Task<LegRunResult> RunAsync(BuildLegsRequest request, RunId run, CancellationToken cancellationToken = default)
        {
            var passed = declared();
            var leg = passed ? new LegEntry { Leg = "here", Verdict = LegVerdict.Passed } : new LegEntry { Leg = "here", Verdict = LegVerdict.Unwitnessed, Lacks = BuildLacks.Undeclared };

            return Task.FromResult(new LegRunResult("build", run, records, LedgerReport.From([leg], 0), passed ? HarnessExit.Success : LegExit.Unwitnessed, passed ? "passed" : "unwitnessed", Cancelled: false, Unfinished: [], Details: []));
        }
    }

    /// <summary>
    /// The model asked is one of the <c>fast</c> tier, once, reading alone: given the project, the repository and each system's
    /// files, its answer held to a schema of the systems asked for, its records under the step's <c>advice/1</c>.
    /// </summary>
    [Fact]
    public async Task TheModelAsked_IsOfTheFastTier_AndReadsAlone()
    {
        using var temp = new TempDirectory();
        var (kit, agents) = await AdvisorRunnerTests.ReadyAsync(temp);
        var config = HarnessFactory.ConfigPath(kit.Main);
        var ask = await AskOfAsync(kit);

        Assert.Equal("tierConfig names no 'fast' tier, so there is no model to ask", (await Reader(kit, agents).ReadAsync(ask, Token)).NotObtained);
        Assert.Empty(agents.Asked);

        File.WriteAllText(config, File.ReadAllText(config).Replace("\"tiers\": [\"best\"]", "\"tiers\": [\"best\", \"fast\"]", StringComparison.Ordinal).Replace("\"best\": [\"claude-opus-5-5\"]", "\"best\": [\"claude-opus-5-5\"], \"fast\": [\"claude-opus-5-5\"]", StringComparison.Ordinal));
        agents.Answer = _ => new AgentRunResult(AgentRunStatus.Completed, StructuredOutput: """{"entries":[{"system":"linux","path":"bin/app","file":"CMakeLists.txt","line":1,"text":"add_executable(app main.c)"}]}""") { Model = "claude-opus-5-5" };

        var answered = await Reader(kit, agents).ReadAsync(await AskOfAsync(kit), Token);

        Assert.Equal((null, "claude-opus-5-5"), (answered.NotObtained, answered.Model));
        Assert.Equal([new BuildOutputsProposed("linux", "bin/app", "CMakeLists.txt", 1, "add_executable(app main.c)")], answered.Entries);

        var asked = Assert.Single(agents.Asked);
        Assert.Equal(("fast", "build/advice/1", 0), (asked.Tier, asked.StepInstance, asked.Output!.MaxRepairs));
        Assert.Equal([asked.Workspace.WorkDirectory], asked.Ground!.WritableRoots);
        Assert.Empty(JsonSchemaSubset.SubsetProblems(JsonNode.Parse(asked.Output.Schema)!));
        Assert.Contains("""["linux","windows"]""", asked.Output.Schema, StringComparison.Ordinal);
        Assert.StartsWith($"Say which file each build of project `app` makes.\n\nThe repository is at `{kit.Main}`. The project is of type `cmake`, at `.` in it.\n", asked.Prompt, StringComparison.Ordinal);
        Assert.Contains("### linux\n\nbin/app\n\n### windows\n\nNo build ran there in this step, so there is no list.\n", asked.Prompt, StringComparison.Ordinal);

        // A whole number however it is written, as the schema takes one; one no line has is no line, never a defect.
        foreach (var (written, line) in new[] { ("7.0", 7), ("1e20", 0) })
        {
            agents.Answer = _ => new AgentRunResult(AgentRunStatus.Completed, StructuredOutput: $$"""{"entries":[{"system":"linux","path":"bin/app","file":"CMakeLists.txt","line":{{written}},"text":"x"}]}""") { Model = "claude-opus-5-5" };
            Assert.Equal(line, Assert.Single((await Reader(kit, agents).ReadAsync(await AskOfAsync(kit), Token)).Entries).Line);
        }

        agents.Answer = _ => throw new HarnessException(HarnessExit.CommandFailed, "the provider is gone");
        Assert.Equal((0, "the provider is gone"), ((await Reader(kit, agents).ReadAsync(ask with { Context = await kit.Harness.ContextLoader.LoadAsync(kit.Main, Token) }, Token)) is var failed ? (failed.Entries.Count, failed.NotObtained!) : default));

        static BuildOutputsReader Reader(OrchestrationKit kit, AdvisorRunnerTests.Agents agents)
            => new(agents, kit.Harness.FileSystem, kit.Harness.OrchestrationStore, new AgentKeyStore(kit.Harness.FileSystem, kit.Harness.FilePermissions, kit.Harness.Platform), new TestIsolation());

        static async Task<BuildOutputsAsk> AskOfAsync(OrchestrationKit kit)
            => new(
                Run(kit, 1, []),
                await kit.Harness.ContextLoader.LoadAsync(kit.Main, Token),
                kit.Layout,
                null,
                new Core.Configuration.ProjectConfig { Name = "app", Type = "cmake", Path = "." },
                [new BuildOutputsSystem("linux", [new BuiltFile("bin/app", true)]), new BuildOutputsSystem("windows", null)]);
    }

    private static FlowStepRun Run(OrchestrationKit kit, int attempt, IReadOnlyList<FlowAnswerGiven> answers, string instance = "build", bool writes = true)
        => new(Definition.Steps[0], instance, attempt, FlowValue.Missing, null, null, answers, FlowRunEvents.None, Place: new FlowRunPlace(kit.Main, OrchestrationKit.Orchestrator, null, Definition, "main")) { Held = SpeltRun.HeldAmong(OrchestrationKit.Spelt), WritesConfig = writes };

    /// <summary>A model as a test answers it, counting what it was asked.</summary>
    private sealed class Model : IBuildOutputsReader
    {
        public int Asked { get; private set; }

        public IReadOnlyList<BuildOutputsProposed> Entries { get; set; } = [];

        public Task<BuildOutputsProposal> ReadAsync(BuildOutputsAsk ask, CancellationToken cancellationToken)
        {
            Asked++;
            return Task.FromResult(new BuildOutputsProposal(Entries, "the-model"));
        }
    }

    /// <summary>A repository whose one CMake project declares no outputs, built by a leg on each system, of which the first ran and left its list.</summary>
    private sealed class Bed(OrchestrationKit kit, BuildOutputsFill fill, Model reader)
    {
        public OrchestrationKit Kit => kit;

        public Model Reader => reader;

        public BuildOutputsFill Fill => fill;

        public string Recorded => Records;

        public string Config => HarnessFactory.ConfigPath(kit.Main);

        private string Records => Path.Combine(kit.Main, ".harness-config", "runs", "r1");

        public static async Task<Bed> MadeAsync(TempDirectory temp, params string[] systems)
        {
            var kit = await OrchestrationKit.PrepareAsync(temp);
            var model = new Model();
            var fill = new BuildOutputsFill(model, kit.Harness.ConfigStore, kit.Harness.GitClient, kit.Harness.GitPublisher, kit.Harness.FileSystem, new TestIsolation(), new FoldLedger(kit.Harness.OrchestrationStore, kit.Harness.FileSystem, TimeProvider.System));
            var bed = new Bed(kit, fill, model);
            var legs = systems.Select((system, at) => $"\"{(at == 0 ? "here" : system)}\": {{ \"os\": \"{system}\", \"processor\": \"x86_64\", \"toolchain\": \"gcc\", \"config\": \"release\" }}");

            File.WriteAllText(
                bed.Config,
                "{\n  // a person's word on it\n  \"worktrees\": { \"root\": \".worktrees\" },\n  \"projects\": [{ \"name\": \"app\", \"type\": \"cmake\", \"path\": \".\" }],\n"
                + $"  \"toolchains\": {{ \"gcc\": {{ \"env\": {{ \"CC\": \"gcc\" }} }} }},\n  \"buildConfigs\": {{ \"release\": {{ \"cmakeBuildType\": \"Release\" }} }},\n  \"legs\": {{ {string.Join(", ", legs)} }}\n}}\n");
            temp.WriteFile("CMakeLists.txt", Makefile);
            await kit.GitAsync(kit.Main, "checkout", "-q", "-B", "main");
            await kit.Harness.CommitAllAsync(kit.Main, "a project", Token);
            OrchestrationKit.Write(bed.Records, Path.Combine("here", "outputs.log"), List);
            Assert.Empty(await bed.LinesAsync("status", "--porcelain"));

            return bed;
        }

        /// <summary>The same bed, its fill asking <paramref name="git"/>.</summary>
        public Bed Over(DssHarness.Core.Git.IGitClient git)
            => new(kit, new BuildOutputsFill(reader, kit.Harness.ConfigStore, git, new DssHarness.Core.Git.GitPublisher(git, new DssHarness.Core.Ci.GhProcess(kit.Harness.ProcessRunner, kit.Harness.LocalVariables)), kit.Harness.FileSystem, new TestIsolation(), new FoldLedger(kit.Harness.OrchestrationStore, kit.Harness.FileSystem, TimeProvider.System)), reader);

        /// <summary>The same bed, its commit's hooks held by <paramref name="isolation"/>.</summary>
        public Bed Under(TestIsolation isolation)
            => new(kit, new BuildOutputsFill(reader, kit.Harness.ConfigStore, kit.Harness.GitClient, kit.Harness.GitPublisher, kit.Harness.FileSystem, isolation, new FoldLedger(kit.Harness.OrchestrationStore, kit.Harness.FileSystem, TimeProvider.System)), reader);

        public void Finds(params (string System, string Path, string File, int Line, string Text)[] entries)
            => reader.Entries = [.. entries.Select(entry => new BuildOutputsProposed(entry.System, entry.Path, entry.File, entry.Line, entry.Text))];

        /// <summary>Has the leg that ran leave <paramref name="list"/> in the place of its list.</summary>
        public void Left(string list, string leg = "here") => OrchestrationKit.Write(Records, Path.Combine(leg, "outputs.log"), list);

        /// <summary>Has git run <paramref name="script"/> before each commit's message is taken.</summary>
        public void Hook(string script)
        {
            var hook = Path.Combine(kit.Main, ".git", "hooks", "commit-msg");
            Directory.CreateDirectory(Path.GetDirectoryName(hook)!);
            File.WriteAllText(hook, "#!/bin/sh\n" + script);

            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(hook, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }
        }

        public async Task<FlowStepResult?> BeganAsync(string instance = "build", bool writes = true)
        {
            var run = Run(kit, 1, [], instance, writes);

            return await fill.BeganAsync(run, run.Place!, await ContextAsync(), kit.Layout, Token);
        }

        public async Task<FlowStepResult?> FillAsync(HarnessContext? read = null, string instance = "build", bool writes = true, params string[] legs)
        {
            var report = LedgerReport.From([.. (legs.Length > 0 ? legs : ["here"]).Select(leg => new LegEntry { Leg = leg, Verdict = LegVerdict.Unwitnessed, Lacks = BuildLacks.Undeclared })], durationWarningFactor: 0);

            return await fill.FillAsync(Run(kit, 1, [], instance, writes), Run(kit, 1, []).Place!, read ?? await ContextAsync(), kit.Layout, report.Lines, Records, Token);
        }

        /// <summary>The step beginning again with <paramref name="given"/> as the answer it goes on with.</summary>
        public async Task<FlowStepResult?> GivenAsync(FlowAnswerGiven given)
        {
            var run = Run(kit, 1, [given]);

            return await fill.BeganAsync(run, run.Place!, await ContextAsync(), kit.Layout, Token);
        }

        public async Task<FlowStepResult?> AnsweredAsync(string question, string text, string instance = "build")
        {
            var run = Run(kit, 1, [new FlowAnswerGiven(question, FlowQuestions.Choose, text, FlowQuestions.BuildOutputs, 1)], instance);

            return await fill.BeganAsync(run, run.Place!, await ContextAsync(), kit.Layout, Token);
        }

        /// <summary>Declares <paramref name="compilerId"/> on the one toolchain, committed.</summary>
        public async Task DeclareAsync(string compilerId)
        {
            File.WriteAllText(Config, File.ReadAllText(Config).Replace("\"env\": { \"CC\": \"gcc\" }", $"\"env\": {{ \"CC\": \"gcc\" }}, \"compilerId\": {compilerId}", StringComparison.Ordinal));
            await kit.Harness.CommitAllAsync(kit.Main, "a compiler", Token);
        }

        /// <summary>What a step asks whose legs CMake configured with these compilers for C, its ledger kept as its legs' run keeps it.</summary>
        public async Task<FlowQuestion> CompilersAsync(params (string Leg, string Id)[] legs)
        {
            var report = LedgerReport.From([.. legs.Select(leg => new LegEntry { Leg = leg.Leg, Verdict = LegVerdict.Failed, Compilers = [new CompilerFact("C", leg.Id, "13.2.0"), new CompilerFact("CXX", "GNU", "13.2.0")] })], durationWarningFactor: 0);
            var context = await ContextAsync();

            OrchestrationKit.Write(kit.Layout.InstanceDirectory("build", agent: null), OrchestratorLayout.StepLedgerFileName, report.ToJson(cancelled: false, unfinished: [], runDirectory: Records));
            Assert.Equal(legs.Select(leg => leg.Leg).ToHashSet(), fill.Compilers.LegsOf(context, kit.Main, report.Lines));

            return CompilerIdFill.Asked(Run(kit, 1, []), context, report.Lines).Asked!;
        }

        public async Task<FlowStepResult?> TakenAsync(int attempt = 1)
        {
            var run = Run(kit, attempt, [new FlowAnswerGiven("q1", FlowQuestions.Yes, null, FlowQuestions.CompilerId, 1)]);

            return await fill.Compilers.AnsweredAsync(run, run.Place!, await ContextAsync(), kit.Layout, Token);
        }

        private Task<HarnessContext> ContextAsync() => kit.Harness.ContextLoader.LoadAsync(kit.Main, Token);

        /// <summary>What the project declares now, as JSON; null where nothing.</summary>
        public string? Outputs()
            => JsonNode.Parse(File.ReadAllText(Config), documentOptions: new() { CommentHandling = System.Text.Json.JsonCommentHandling.Skip })!["projects"]![0]!["buildOutputs"]?.ToJsonString();

        public async Task<string> HeadAsync() => (await kit.Harness.GitClient.ResolveCommitAsync(kit.Main, "HEAD", Token))!;

        /// <summary>The last commit's message, without the sign-off every commit here ends with, as the configuration's <c>commit.signOff</c> says.</summary>
        public async Task<string> MessageAsync()
        {
            var message = (await kit.Harness.RunGitAsync(kit.Main, ["log", "-1", "--format=%B"], Token)).StandardOutput;
            var signed = message.IndexOf("\nSigned-off-by: ", StringComparison.Ordinal);
            Assert.True(signed > 0, message);

            return message[..signed];
        }

        public async Task<IReadOnlyList<string>> LinesAsync(params string[] git)
            => [.. (await kit.Harness.RunGitAsync(kit.Main, git, Token)).StandardOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries)];
    }
}
