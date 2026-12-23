using System.Globalization;
using System.Text.Json;
using NSubstitute;
using DssHarness.Core.Configuration;
using DssHarness.Core.Hosts;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;
using DssHarness.Core.Runners;
using DssHarness.Core.SetUps;

namespace DssHarness.Tests;

/// <summary>
/// <c>up &lt;name&gt;</c> and <c>down &lt;name&gt;</c>: the commands for this machine's platform, run in turn at the root of
/// the tree, each a program and its arguments, and every refusal met before anything runs.
/// </summary>
public sealed partial class SetUpServiceTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// What a stop of a set-up's command could not reach or end is said under its direction, naming the set-up, once
    /// (<see cref="UnreachedSaying"/>).
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhatAStopOfASetUpsLineCouldNotReachOrEnd_IsSaidUnderItsDirection(bool stopped)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var config = new HarnessConfig { SetUp = { ["db"] = SetUpScripts.SetUp("db") } };

        SetUpScripts.Write(temp.Path);

        var (said, _) = await UnreachedSaid.ByAsync(
            harness,
            stopped,
            (stop, token) =>
            {
                var runner = UnreachingRunner.For(stop);

                return new SetUpService(
                        HostDoubles.Loader(config, temp.Path, temp.Path),
                        runner,
                        harness.Platform,
                        new ActionToolPolicy(harness.Platform),
                        HostDoubles.Floors(harness.Platform, runner),
                        new SetUpHolds(harness.FileSystem, harness.Output, harness.Identity, harness.Platform, () => Path.Combine(temp.Path, ".holds", "setups.json")),
                        harness.Output,
                        AdmissionKit.ForCommands(harness, temp.Combine(".state", "admission.json")))
                    .RunAsync(temp.Path, SetUpDirection.Up, "db", NoInputs, token);
            });

        Assert.Equal([UnreachedSaid.Warned(SetUpService.CommandName(SetUpDirection.Up), "'db'")], said);
    }

    /// <summary>
    /// A set-up's command runs at the root of the tree the command is given a directory of, whichever directory inside it
    /// that is: this platform's command from the map, a word holding a space reaching the script as one word, the name
    /// matched ignoring case and reported as declared.
    /// </summary>
    [Fact]
    public async Task Up_RunsThisPlatformsCommand_AtTheRootOfTheTree_AWordWithASpaceAsOneArgument()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var service = Service(harness, temp, new HarnessConfig { SetUp = { ["e2e"] = new SetUpConfig { Up = SetUpScripts.Line("up e2e"), Down = SetUpScripts.Line("down") } } });
        var inside = Directory.CreateDirectory(Path.Combine(temp.Path, "src", "deep")).FullName;

        SetUpScripts.Write(temp.Path);

        var report = await service.RunAsync(inside, SetUpDirection.Up, "E2E", NoInputs, Token);

        Assert.Equal("e2e", report.Name);
        Assert.Equal(harness.Platform.PlatformKey, report.Platform);
        Assert.True(report.Succeeded, $"the command exited {Assert.Single(report.Ran).ExitCode}");
        Assert.Equal(["up e2e"], SetUpScripts.Logged(temp.Path));
        Assert.Empty(SetUpScripts.Logged(inside));
        Assert.Contains("up: 'e2e' in '", harness.StandardOutput.ToString() + harness.StandardError.ToString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// A line's program is found as a leg on this machine finds what it starts, each declared tool held to its minimum
    /// version: the directory of a copy that meets it, behind an older one on the PATH, goes ahead of the PATH the line
    /// runs with, so a program the line starts by that tool's name is the one a leg would start too.
    /// </summary>
    [Fact]
    public async Task ALinesPrograms_AreFoundAsALegFindsThem_EachDeclaredToolHeldToItsMinimum()
    {
        using var temp = new TempDirectory();
        var first = Directory.CreateDirectory(Path.Combine(temp.Path, "first")).FullName;
        var second = Directory.CreateDirectory(Path.Combine(temp.Path, "second")).FullName;
        var older = Path.Combine(first, "python3");
        var newer = Path.Combine(second, "python3");
        File.WriteAllText(older, string.Empty);
        File.WriteAllText(newer, string.Empty);
        var platform = HostDoubles.Platform(PlatformId.Linux, "x86_64");
        var permissions = Substitute.For<IFilePermissions>();
        permissions.IsExecutable(Arg.Any<string>()).Returns(call => File.Exists(call.Arg<string>()));
        var requests = new List<ProcessRequest>();
        var processes = Substitute.For<IProcessRunner>();
        processes.RunAsync(Arg.Do<ProcessRequest>(requests.Add), Arg.Any<CancellationToken>()).Returns(call => Task.FromResult(
            call.Arg<ProcessRequest>().FileName == older ? HostResults.Ok("Python 3.9.6\n")
                : call.Arg<ProcessRequest>().FileName == newer ? HostResults.Ok("Python 3.13.1\n")
                : HostResults.Ok(string.Empty)));
        var config = new HarnessConfig
        {
            Tools = [new ToolConfig { Name = "python3", MinVersion = "3.12.0", Probe = new ToolProbe { Args = ["--version"], Regex = @"(\d+\.\d+\.\d+)" } }],
            SetUp = { ["db"] = new SetUpConfig { Up = SetUpLine.Keyed([new("all", SetUpSequence.Of("python3", "seed.py"))]), Down = SetUpLine.Keyed([new("all", SetUpSequence.Of("python3", "drop.py"))]) } },
        };
        var harness = new HarnessFactory();
        var service = new SetUpService(
            HostDoubles.Loader(config, temp.Path, temp.Path),
            processes,
            platform,
            new ActionToolPolicy(platform),
            new ProgramFloors(new LocalProgramResolver(platform, permissions, () => string.Join(Path.PathSeparator, first, second)), processes, platform),
            Holds(harness, temp),
            harness.Output,
            AdmissionKit.ForCommands(harness, temp.Combine(".state", "admission.json")));

        await service.RunAsync(temp.Path, SetUpDirection.Up, "db", NoInputs, Token);

        var line = Assert.Single(requests, request => request.FileName == "python3");
        Assert.Equal([second], line.ProgramDirectories.Raised);
        Assert.Equal(["seed.py"], line.Arguments);
    }

    /// <summary>
    /// A command that exits anything but zero is the command failing, 20, saying the set-up, the direction, the command's
    /// words and the code; under --json the document says the same, alone, each command that ran with its words as a list.
    /// </summary>
    [Fact]
    public async Task ACommandExitingNonZero_IsTheCommandFailing_SayingItsWordsAndItsCode()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var service = Service(harness, temp, new HarnessConfig { SetUp = { ["e2e"] = SetUpScripts.SetUp("e2e", downExit: 3) } });

        SetUpScripts.Write(temp.Path);

        var report = await service.RunAsync(temp.Path, SetUpDirection.Down, "e2e", NoInputs, Token);
        var ran = Assert.Single(report.Ran);
        var script = OperatingSystem.IsWindows() ? "scripts/mark.cmd" : "scripts/mark.sh";
        var text = SetUpReports.Render(report, json: false);
        var json = SetUpReports.Render(report, json: true);

        Assert.Equal([script, "down-e2e", "3"], ran.Command);
        Assert.Equal(3, ran.ExitCode);
        Assert.Empty(report.NotRun);
        Assert.Equal(HarnessExit.CommandFailed, text.ExitCode);
        Assert.Equal($"'e2e' down: [\"{script}\", \"down-e2e\", \"3\"] exited 3", text.Message);
        Assert.Equal(HarnessExit.CommandFailed, json.ExitCode);
        Assert.True(json.Quiet, "a document is written alone");

        using var document = JsonDocument.Parse(Assert.Single(json.Data));
        var root = document.RootElement;

        Assert.Equal(
            ["down", "e2e", harness.Platform.PlatformKey],
            new[] { "direction", "name", "platform" }.Select(name => root.GetProperty(name).GetString()));

        var entry = Assert.Single(root.GetProperty("ran").EnumerateArray());

        Assert.Equal(["command", "exitCode", "durationSeconds"], entry.EnumerateObject().Select(member => member.Name));
        Assert.Equal([script, "down-e2e", "3"], entry.GetProperty("command").EnumerateArray().Select(word => word.GetString()));
        Assert.Equal(3, entry.GetProperty("exitCode").GetInt32());
        Assert.Empty(root.GetProperty("notRun").EnumerateArray());
        Assert.Equal(["down-e2e"], SetUpScripts.Logged(temp.Path));
    }

    /// <summary>A name setUp does not declare is a usage error, naming what is declared; nothing runs.</summary>
    [Fact]
    public async Task ANameNothingDeclares_IsAUsageError_NamingWhatIs()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var service = Service(harness, temp, new HarnessConfig { SetUp = { ["e2e"] = SetUpScripts.SetUp("e2e"), ["db"] = SetUpScripts.SetUp("db") } });

        var refused = await Assert.ThrowsAsync<HarnessException>(() => service.RunAsync(temp.Path, SetUpDirection.Up, "nope", NoInputs, Token));

        Assert.Equal(HarnessExit.UsageError, refused.ExitCode);
        Assert.Equal("'nope' is not declared under setUp. Declared: db, e2e.", refused.Message);
        Assert.Empty(SetUpScripts.Logged(temp.Path));
    }

    /// <summary>
    /// A set-up whose commands name no other platform than this machine's is refused, 13, naming the platforms it does
    /// name; nothing runs.
    /// </summary>
    [Fact]
    public async Task ASetUpWithNoCommandForThisPlatform_IsRefused_NamingTheOnesItHas()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var elsewhere = harness.Platform.PlatformKey == "windows" ? "linux" : "windows";
        var service = Service(harness, temp, new HarnessConfig
        {
            SetUp = { ["e2e"] = new SetUpConfig { Up = SetUpLine.Keyed([new(elsewhere, SetUpSequence.Of("scripts/mark.sh", "up"))]), Down = SetUpScripts.Line("down") } },
        });

        SetUpScripts.Write(temp.Path);

        var refused = await Assert.ThrowsAsync<HarnessException>(() => service.RunAsync(temp.Path, SetUpDirection.Up, "e2e", NoInputs, Token));

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.Equal($"setUp 'e2e' up has no command for {harness.Platform.PlatformKey}: it names {elsewhere}. Nothing was run.", refused.Message);
        Assert.Empty(SetUpScripts.Logged(temp.Path));
    }

    /// <summary>
    /// A command's program is a tool declared under tools, or a path inside the repository: a name nothing declares, and a
    /// path outside the tree - read from the working directory the command names, where it names one - are refused, 13,
    /// naming what is declared; a declared tool runs.
    /// </summary>
    [Theory]
    [InlineData(new[] { "curl", "http://localhost" }, null, "setUp 'e2e' up 'curl' is not declared under 'tools' and is not a path inside the repository (declared: 'git'). Nothing was run.")]
    [InlineData(new[] { "../outside/up.sh" }, null, "setUp 'e2e' up '../outside/up.sh' is not declared under 'tools' and is not a path inside the repository (declared: 'git'). Nothing was run.")]
    [InlineData(new[] { "../up.sh" }, "e2e/../..", "setUp 'e2e' up '../up.sh' is not declared under 'tools' and is not a path inside the repository (declared: 'git'). Nothing was run.")]
    [InlineData(new[] { "git", "--version" }, null, null)]
    public async Task ACommandsProgram_IsADeclaredToolOrAPathInsideTheRepository(string[] words, string? directory, string? refusal)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var service = Service(harness, temp, new HarnessConfig
        {
            Tools = [new ToolConfig { Name = "git" }],
            SetUp = { ["e2e"] = new SetUpConfig { Up = SetUpLine.Everywhere(SetUpSequence.InOrder([new SetUpCommand { Command = [.. words], WorkingDirectory = directory }])), Down = SetUpLine.Of("git", "--version") } },
        });

        if (refusal is null)
        {
            Assert.True((await service.RunAsync(temp.Path, SetUpDirection.Up, "e2e", NoInputs, Token)).Succeeded);
            return;
        }

        var refused = await Assert.ThrowsAsync<HarnessException>(() => service.RunAsync(temp.Path, SetUpDirection.Up, "e2e", NoInputs, Token));

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.Equal(refusal, refused.Message);
    }

    /// <summary>
    /// A program inside the repository that is not there cannot start: the command is a tool missing, 14, naming the
    /// command and saying nothing was run - its report holding the command as not run.
    /// </summary>
    [Fact]
    public async Task AProgramThatIsNotThere_CannotStart()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var service = Service(harness, temp, new HarnessConfig { SetUp = { ["e2e"] = new SetUpConfig { Up = SetUpLine.Of("scripts/missing.sh"), Down = SetUpLine.Of("scripts/missing.sh") } } });

        var report = await service.RunAsync(temp.Path, SetUpDirection.Up, "e2e", NoInputs, Token);
        var stop = Assert.IsType<SetUpStop>(report.Stop);
        var text = SetUpReports.Render(report, json: false);

        Assert.False(report.Succeeded);
        Assert.Equal(HarnessExit.ToolMissing, stop.ExitCode);
        Assert.StartsWith("set-up 'e2e' up command [\"scripts/missing.sh\"] could not start: Executable '", stop.Summary, StringComparison.Ordinal);
        Assert.EndsWith("' does not exist. Nothing was run.", stop.Summary, StringComparison.Ordinal);
        Assert.Empty(report.Ran);
        Assert.Equal([["scripts/missing.sh"]], report.NotRun.Select(words => words.ToArray()));
        Assert.Equal((HarnessExit.ToolMissing, stop.Summary), (text.ExitCode, text.Message));
    }

    /// <summary>
    /// A command after one that ran which cannot start, cannot run, or is stopped, ends the set-up's commands in their one
    /// report: the code it ends with (14 where it cannot start, the failure's own where this tool could not run it, 130 for a
    /// stop) and a line naming it in the one wording of a set-up's causes (SetUpCauses: "could not start: {why}", "could not
    /// run: {why}"), what ran before it and what was not run - a command stopped once it had started among those that ran,
    /// with no exit code and how long it ran. Under --json the document carries that code and line before the members it has
    /// on every exit. Red where a later command's start failure, a failure of this tool's to run it or its stop escapes the
    /// report (SetUpService.RunAsync's catches), is said in another's words, or a stopped command is left out of what ran.
    /// </summary>
    [Theory]
    [InlineData("missing")]
    [InlineData("unrun")]
    [InlineData("stopped")]
    public async Task ALaterCommandThatCannotStartOrIsStopped_EndsTheCommands_SayingWhatRanBeforeIt(string how)
    {
        var stopped = how == "stopped";
        using var temp = new TempDirectory();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var clock = new ManualClock();
        var processes = Substitute.For<IProcessRunner>();
        processes.RunAsync(Arg.Any<ProcessRequest>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            if (call.Arg<ProcessRequest>().Arguments is not ["check.py"])
            {
                return Task.FromResult(HostResults.Ok(string.Empty));
            }

            if (how == "missing")
            {
                return Task.FromException<ProcessResult>(new ExecutableNotFoundException("python3"));
            }

            if (how == "unrun")
            {
                return Task.FromException<ProcessResult>(new HarnessException(HarnessExit.Refused, "its slot's records could not be read"));
            }

            clock.Advance(TimeSpan.FromSeconds(2));
            stop.Cancel();
            return Task.FromException<ProcessResult>(new ProcessStoppedException(stop.Token));
        });
        var harness = new HarnessFactory();
        var config = new HarnessConfig
        {
            Tools = [new ToolConfig { Name = "python3" }],
            SetUp =
            {
                ["db"] = new SetUpConfig
                {
                    Up = SetUpLine.Everywhere(SetUpSequence.InOrder(
                        [SetUpCommand.Of("python3", "seed.py"), SetUpCommand.Of("python3", "check.py"), SetUpCommand.Of("python3", "serve.py")])),
                    Down = SetUpLine.Of("python3", "drop.py"),
                },
            },
        };
        var service = new SetUpService(
            HostDoubles.Loader(config, temp.Path, temp.Path),
            processes,
            harness.Platform,
            new ActionToolPolicy(harness.Platform),
            HostDoubles.Floors(harness.Platform, processes),
            Holds(harness, temp),
            harness.Output,
            AdmissionKit.ForCommands(harness, temp.Combine(".state", "admission.json")))
        {
            Clock = clock,
        };

        var report = await service.RunAsync(temp.Path, SetUpDirection.Up, "db", NoInputs, stop.Token);
        var (code, said) = how switch
        {
            "stopped" => (HarnessExit.Cancelled, "was stopped before it exited."),
            "unrun" => (HarnessExit.Refused, "could not run: its slot's records could not be read."),
            _ => (HarnessExit.ToolMissing, "could not start: Executable 'python3' was not found on PATH."),
        };
        var summary = $"set-up 'db' up command [\"python3\", \"check.py\"] {said} [\"python3\", \"seed.py\"] exited 0 ran before it; [\"python3\", \"serve.py\"] was not run.";

        (string Command, int? ExitCode, TimeSpan Duration)[] ran = stopped
            ? [("python3 seed.py", 0, TimeSpan.Zero), ("python3 check.py", null, TimeSpan.FromSeconds(2))]
            : [("python3 seed.py", 0, TimeSpan.Zero)];
        string[] notRun = stopped ? ["python3 serve.py"] : ["python3 check.py", "python3 serve.py"];

        Assert.Equal(new SetUpStop(code, summary), report.Stop);
        Assert.False(report.Succeeded);
        Assert.Equal(ran, report.Ran.Select(each => (string.Join(' ', each.Command), each.ExitCode, each.Duration)));
        Assert.Equal(notRun, report.NotRun.Select(words => string.Join(' ', words)));

        var text = SetUpReports.Render(report, json: false);
        var json = SetUpReports.Render(report, json: true);

        Assert.Equal((code, summary), (text.ExitCode, text.Message));
        Assert.Equal((code, summary, true), (json.ExitCode, json.Message, json.Quiet));

        using var document = JsonDocument.Parse(Assert.Single(json.Data));
        var root = document.RootElement;

        Assert.Equal(["exitCode", "summary", "direction", "name", "inputs", "platform", "directory", "ran", "notRun"], root.EnumerateObject().Select(member => member.Name));
        Assert.Equal((code, summary, "up", "db"), (root.GetProperty("exitCode").GetInt32(), root.GetProperty("summary").GetString(), root.GetProperty("direction").GetString(), root.GetProperty("name").GetString()));
        Assert.Equal(
            ran.Select(each => $"{each.Command}|{(each.ExitCode is { } exit ? exit.ToString(CultureInfo.InvariantCulture) : "null")}|{each.Duration.TotalSeconds.ToString(CultureInfo.InvariantCulture)}"),
            root.GetProperty("ran").EnumerateArray().Select(each =>
                $"{string.Join(' ', each.GetProperty("command").EnumerateArray().Select(word => word.GetString()))}|{each.GetProperty("exitCode").GetRawText()}|{each.GetProperty("durationSeconds").GetRawText()}"));
        Assert.Equal(notRun, root.GetProperty("notRun").EnumerateArray().Select(words => string.Join(' ', words.EnumerateArray().Select(word => word.GetString()))));
    }

    /// <summary>
    /// A command that ran says how it ended as a line says it: the code it exited with, or, stopped before it exited, the one
    /// spelling of a set-up's stop once its program had started (SetUpCauses.Stopped) - never words of its own. Red where it
    /// spells the stop apart from that owner (SetUpRan.ToString).
    /// </summary>
    [Fact]
    public void ACommandThatRan_SaysHowItEnded_AStopInTheOneSpellingOfASetUpsStop()
    {
        string[] command = ["docker", "compose", "up"];

        Assert.Equal(
            ("[\"docker\", \"compose\", \"up\"] exited 3", $"[\"docker\", \"compose\", \"up\"] {SetUpCauses.Stopped(started: true)}"),
            (new SetUpRan(command, 3, TimeSpan.FromSeconds(2)).ToString(), new SetUpRan(command, ExitCode: null, TimeSpan.FromSeconds(2)).ToString()));
        Assert.Equal("was stopped before it exited", SetUpCauses.Stopped(started: true));
    }

    /// <summary>
    /// down is refused, 13, while a leg of a run on this machine still holds the set-up in that tree - naming the leg and
    /// the record - since its work would go on against what is gone; up is not, and a hold in another tree is no hold.
    /// </summary>
    [Fact]
    public async Task Down_WhileALegStillUsesTheSetUp_IsRefused_NamingTheLeg()
    {
        using var temp = new TempDirectory();
        using var state = new TempDirectory();
        var harness = new HarnessFactory();
        var holds = Holds(harness, state);
        var service = Service(harness, temp, new HarnessConfig { SetUp = { ["e2e"] = SetUpScripts.SetUp("e2e") } }, holds);

        SetUpScripts.Write(temp.Path);

        Assert.Equal(SetUpTurn.BringUp, await holds.TakeAsync("e2e", NoInputs, Path.Combine(temp.Path, "elsewhere"), "run-1", "other-tree", _ => { }, Token));
        Assert.True((await service.RunAsync(temp.Path, SetUpDirection.Down, "e2e", NoInputs, Token)).Succeeded, "a hold in another tree holds nothing here");

        Assert.Equal(SetUpTurn.BringUp, await holds.TakeAsync("e2e", NoInputs, temp.Path, "run-1", "win", _ => { }, Token));
        holds.Stood("e2e", temp.Path, "run-1", "win");

        var refused = await Assert.ThrowsAsync<HarnessException>(() => service.RunAsync(temp.Path, SetUpDirection.Down, "E2E", NoInputs, Token));

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.StartsWith($"set-up 'e2e' in '{temp.Path}' is still used by leg 'win' (", refused.Message, StringComparison.Ordinal);
        Assert.EndsWith($"the last of them brings it down as it ends (record: '{holds.Location}'). Nothing was run.", refused.Message, StringComparison.Ordinal);
        Assert.True((await service.RunAsync(temp.Path, SetUpDirection.Up, "e2e", NoInputs, Token)).Succeeded);
        Assert.Equal(["down-e2e", "up-e2e"], SetUpScripts.Logged(temp.Path));
    }

    /// <summary>
    /// down of a set-up the machine shares is refused while a leg in any tree of the repository on the machine still uses
    /// it, naming the tree that leg works in; another repository's leg holding a set-up of that name holds another.
    /// </summary>
    [Fact]
    public async Task Down_OfASetUpTheMachineShares_IsRefused_WhileALegInAnotherTreeUsesIt()
    {
        using var temp = new TempDirectory();
        using var state = new TempDirectory();
        var harness = new HarnessFactory();
        var holds = Holds(harness, state);
        var shared = SetUpScripts.SetUp("e2e");
        var elsewhere = Path.Combine(temp.Path, "elsewhere");
        var worktree = Directory.CreateDirectory(Path.Combine(temp.Path, "worktree")).FullName;
        var service = Service(harness, temp, new HarnessConfig { SetUp = { ["e2e"] = new SetUpConfig { Up = shared.Up, Down = shared.Down, Shared = SetUpConfig.SharedByMachine } } }, holds, worktree);

        SetUpScripts.Write(worktree);

        Assert.Equal(SetUpTurn.BringUp, await holds.TakeAsync("e2e", NoInputs, Path.Combine(temp.Path, "..", "another-repository"), "run-0", "another-repository", _ => { }, Token, new SetUpSharing(Path.Combine(temp.Path, "..", "another-repository"), MachineWide: true)));
        Assert.Equal(SetUpTurn.BringUp, await holds.TakeAsync("e2e", NoInputs, elsewhere, "run-1", "other-tree", _ => { }, Token, new SetUpSharing(Path.TrimEndingDirectorySeparator(Path.GetFullPath(temp.Path)), MachineWide: true)));

        var refused = await Assert.ThrowsAsync<HarnessException>(() => service.RunAsync(temp.Path, SetUpDirection.Down, "e2e", NoInputs, Token));

        Assert.Equal(HarnessExit.Refused, refused.ExitCode);
        Assert.StartsWith("set-up 'e2e' on this machine is still used by leg 'other-tree' (", refused.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("another-repository", refused.Message, StringComparison.Ordinal);
        Assert.Contains($") in '{elsewhere}': the last of them brings it down as it ends", refused.Message, StringComparison.Ordinal);
        Assert.Empty(SetUpScripts.Logged(temp.Path));
    }

    /// <summary>
    /// The commands, run as a user runs them: up and down exit as their set-up's commands do, --json writes the document
    /// alone, and a name nothing declares answers in the command's own stopped shape, 10 - the members it has on every exit,
    /// nothing in them.
    /// </summary>
    [Fact]
    public async Task TheCommands_ExitAsTheSetUpsCommandsDo_AndAnswerInTheirOwnShape()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();

        await harness.InitializeHarnessAsync(temp.Path, Token, new HarnessConfig { SetUp = { ["e2e"] = SetUpScripts.SetUp("e2e", downExit: 4) } });
        SetUpScripts.Write(temp.Path);

        var up = await CliRunner.RunAsync(["up", "e2e", "--json", "-C", temp.Path], Token);
        var down = await CliRunner.RunAsync(["down", "e2e", "-C", temp.Path], Token);
        var nope = await CliRunner.RunAsync(["down", "nope", "--json", "-C", temp.Path], Token);

        Assert.True(up.ExitCode == 0, up.StandardError);
        Assert.Equal("up", JsonDocument.Parse(up.StandardOutput).RootElement.GetProperty("direction").GetString());
        Assert.Equal(HarnessExit.CommandFailed, down.ExitCode);
        Assert.Contains("'e2e' down: [\"scripts/mark.", down.StandardOutput + down.StandardError, StringComparison.Ordinal);
        Assert.Equal(HarnessExit.UsageError, nope.ExitCode);

        var stopped = JsonDocument.Parse(nope.StandardOutput).RootElement;

        Assert.Equal(["exitCode", "summary", "direction", "name", "inputs", "platform", "directory", "ran", "notRun"], stopped.EnumerateObject().Select(member => member.Name));
        Assert.Equal(
            ["down", "null", "null", "null", "null", "[]", "[]"],
            new[] { "name", "inputs", "platform", "directory", "ran", "notRun" }.Select(name => stopped.GetProperty(name).GetRawText()).Prepend(stopped.GetProperty("direction").GetString()));
        Assert.Equal(["up-e2e", "down-e2e"], SetUpScripts.Logged(temp.Path));
    }

    /// <summary>
    /// A set-up's inputs fill in its commands, each word apart: what --input gives over the input's default, matched
    /// ignoring case. The values are said as the command runs, and in the report and its document.
    /// </summary>
    [Fact]
    public async Task Inputs_FillTheCommands_WhatIsGivenOverTheDefault()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var service = Service(harness, temp, new HarnessConfig { SetUp = { ["e2e"] = WithInputs() } });

        SetUpScripts.Write(temp.Path);

        var up = await service.RunAsync(temp.Path, SetUpDirection.Up, "e2e", new Dictionary<string, string> { ["PROFILE"] = "ci two" }, Token);
        var down = await service.RunAsync(temp.Path, SetUpDirection.Down, "e2e", NoInputs, Token);

        Assert.Equal(["up-ci two-5432", "down-dev"], SetUpScripts.Logged(temp.Path));
        Assert.Equal(new Dictionary<string, string> { ["profile"] = "ci two", ["port"] = "5432" }, up.Inputs);
        Assert.Contains("up: 'e2e' (port=5432, profile=ci two) in '", harness.StandardOutput.ToString() + harness.StandardError.ToString(), StringComparison.Ordinal);
        Assert.StartsWith("'e2e' (port=5432, profile=ci two) up: [\"scripts/mark.", SetUpReports.Render(up, json: false).Message, StringComparison.Ordinal);

        using var document = JsonDocument.Parse(Assert.Single(SetUpReports.Render(down, json: true).Data));

        Assert.Equal("dev", document.RootElement.GetProperty("inputs").GetProperty("profile").GetString());
    }

    /// <summary>
    /// A value for an input the set-up does not declare, and an input given nothing that has no default, are a usage
    /// error, 10, every one named with what the input is for; nothing runs.
    /// </summary>
    [Fact]
    public async Task InputsThatCannotBeHad_AreAUsageError_EveryOneNamed()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var setUp = WithInputs();

        setUp.Inputs["region"] = new SetUpInput { Description = "the region the services run in" };

        var service = Service(harness, temp, new HarnessConfig { SetUp = { ["e2e"] = setUp } });

        SetUpScripts.Write(temp.Path);

        var refused = await Assert.ThrowsAsync<HarnessException>(() => service.RunAsync(
            temp.Path, SetUpDirection.Up, "e2e", new Dictionary<string, string> { ["nope"] = "1", ["port"] = "1", ["PORT"] = "2" }, Token));

        Assert.Equal(HarnessExit.UsageError, refused.ExitCode);
        Assert.Equal(
            "--input gives input 'port' of set-up 'e2e' 2 values, as 'port' and 'PORT': an input is named ignoring case; "
            + "--input gives 'nope' a value, and set-up 'e2e' declares no such input: it declares profile, port, region; "
            + "--input gives input 'region' of set-up 'e2e' no value, and it has no default (the region the services run in). Nothing was run.",
            refused.Message);
        Assert.Empty(SetUpScripts.Logged(temp.Path));
    }

    /// <summary>
    /// A list of commands runs each in turn, each once the one before it exited 0: one that did not stops the rest, which
    /// the report and its document name as not run - each command that ran with its words, its code and how long it took.
    /// A command in a phase's shape runs where its workingDirectory says, read from the tree's root, given its env over
    /// what it inherits, each filled in with the set-up's inputs.
    /// </summary>
    [Fact]
    public async Task AListOfCommands_RunsEachInTurn_StoppingAtTheFirstThatFails()
    {
        using var temp = new TempDirectory();
        var requests = new List<ProcessRequest>();
        var processes = Substitute.For<IProcessRunner>();
        processes.RunAsync(Arg.Do<ProcessRequest>(requests.Add), Arg.Any<CancellationToken>()).Returns(call => Task.FromResult(
            call.Arg<ProcessRequest>().Arguments is ["check.py"] ? HostResults.Failed(4, string.Empty) : HostResults.Ok(string.Empty)));
        var harness = new HarnessFactory();
        var config = new HarnessConfig
        {
            Tools = [new ToolConfig { Name = "python3" }],
            SetUp =
            {
                ["db"] = new SetUpConfig
                {
                    Up = SetUpLine.Everywhere(SetUpSequence.InOrder(
                    [
                        new SetUpCommand { Command = ["python3", "seed.py", "{profile}"], WorkingDirectory = "e2e/{profile}", Env = { ["SEED"] = "{profile}-set" } },
                        SetUpCommand.Of("python3", "check.py"),
                        SetUpCommand.Of("python3", "serve.py"),
                    ])),
                    Down = SetUpLine.Of("python3", "drop.py"),
                    Inputs = { ["profile"] = new SetUpInput { Default = "ci" } },
                },
            },
        };
        var service = new SetUpService(
            HostDoubles.Loader(config, temp.Path, temp.Path),
            processes,
            harness.Platform,
            new ActionToolPolicy(harness.Platform),
            HostDoubles.Floors(harness.Platform, processes),
            Holds(harness, temp),
            harness.Output,
            AdmissionKit.ForCommands(harness, temp.Combine(".state", "admission.json")));

        var report = await service.RunAsync(temp.Path, SetUpDirection.Up, "db", NoInputs, Token);
        var started = requests.Where(request => request.FileName == "python3").ToList();

        Assert.Equal([["seed.py", "ci"], ["check.py"]], started.Select(request => request.Arguments.ToArray()));
        Assert.Equal([Path.GetFullPath(Path.Combine(temp.Path, "e2e", "ci")), temp.Path], started.Select(request => request.WorkingDirectory));
        Assert.Equal("ci-set", started[0].Environment["SEED"]);
        Assert.False(started[1].Environment.ContainsKey("SEED"), "a command's env is its own");
        Assert.False(report.Succeeded);
        Assert.Equal([0, 4], report.Ran.Select(ran => ran.ExitCode));
        Assert.Equal([["python3", "serve.py"]], report.NotRun.Select(words => words.ToArray()));

        var text = SetUpReports.Render(report, json: false);

        Assert.Equal(HarnessExit.CommandFailed, text.ExitCode);
        Assert.Equal(
            "'db' (profile=ci) up: [\"python3\", \"seed.py\", \"{profile}\"] exited 0, then [\"python3\", \"check.py\"] exited 4; [\"python3\", \"serve.py\"] was not run",
            text.Message);

        using var document = JsonDocument.Parse(Assert.Single(SetUpReports.Render(report, json: true).Data));

        Assert.Equal(
            [["python3", "seed.py", "{profile}"], ["python3", "check.py"]],
            document.RootElement.GetProperty("ran").EnumerateArray().Select(ran => ran.GetProperty("command").EnumerateArray().Select(word => word.GetString()).ToArray()));
        Assert.Equal(
            [["python3", "serve.py"]],
            document.RootElement.GetProperty("notRun").EnumerateArray().Select(words => words.EnumerateArray().Select(word => word.GetString()).ToArray()));
    }

    /// <summary>up and down take --input, once per input, as run does; one given twice is refused before anything runs.</summary>
    [Fact]
    public async Task TheCommands_TakeInput_OncePerInput()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();

        await harness.InitializeHarnessAsync(temp.Path, Token, new HarnessConfig { SetUp = { ["e2e"] = WithInputs() } });
        SetUpScripts.Write(temp.Path);

        var up = await CliRunner.RunAsync(["up", "e2e", "--input", "profile=ci", "--input", "port=1", "-C", temp.Path], Token);
        var twice = await CliRunner.RunAsync(["down", "e2e", "--input", "profile=a", "--input", "profile=b", "-C", temp.Path], Token);

        Assert.True(up.ExitCode == 0, up.StandardError);
        Assert.Equal(HarnessExit.UsageError, twice.ExitCode);
        Assert.Contains("--input gives 'profile' a value more than once", twice.StandardOutput + twice.StandardError, StringComparison.Ordinal);
        Assert.Equal(["up-ci-1"], SetUpScripts.Logged(temp.Path));
    }

    /// <summary>A set-up whose commands name its two inputs, one of them in the middle of a word.</summary>
    private static SetUpConfig WithInputs() => new()
    {
        Up = SetUpScripts.Line("up-{profile}-{port}", "0"),
        Down = SetUpScripts.Line("down-{profile}", "0"),
        Inputs =
        {
            ["profile"] = new SetUpInput { Default = "dev" },
            ["port"] = new SetUpInput { Default = "5432" },
        },
    };
    private static IReadOnlyDictionary<string, string> NoInputs { get; } = new Dictionary<string, string>();

    private static SetUpHolds Holds(HarnessFactory harness, TempDirectory state)
        => new(harness.FileSystem, harness.Output, harness.Identity, harness.Platform, () => state.Combine("setups.json"));

    private static SetUpService Service(HarnessFactory harness, TempDirectory temp, HarnessConfig config, SetUpHolds? holds = null, string? tree = null)
        => new(
            HostDoubles.Loader(config, tree ?? temp.Path, temp.Path),
            harness.ProcessRunner,
            harness.Platform,
            new ActionToolPolicy(harness.Platform),
            HostDoubles.Floors(harness.Platform, harness.ProcessRunner),
            holds ?? new SetUpHolds(harness.FileSystem, harness.Output, harness.Identity, harness.Platform, () => Path.Combine(temp.Path, ".holds", "setups.json")),
            harness.Output,
            AdmissionKit.ForCommands(harness, temp.Combine(".state", "admission.json")));
}
