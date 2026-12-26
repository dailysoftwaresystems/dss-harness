using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;

namespace DssHarness.Tests;

/// <summary>
/// <c>update-tool</c>, the one door a machine's installed DssHarness is updated through: it moves the installation up to
/// the newest release only while no DssHarness runs on the machine, names each that does, waits for them where asked,
/// and never has the installed tool replace itself where the operating system does not let a running program be replaced.
/// No test reaches nuget.org, lists this machine's tools or reads its process table.
/// </summary>
public sealed class ToolUpdateServiceTests
{
    private const string Source = "https://api.nuget.org/v3/index.json";

    private const string Global = "this user's global tools";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// What a stop of dotnet listing its SDKs and the installed tools could not reach or end is said under the update, by the command
    /// line, once (<see cref="UnreachedSaying"/>).
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhatAStopOfTheListingCouldNotReachOrEnd_IsSaidUnderTheUpdate(bool stopped)
    {
        var kit = new Kit(installed: "0.6.13", newest: "0.6.13");

        var (said, _) = await UnreachedSaid.ByAsync(
            () => string.Join('\n', kit.Said()),
            stopped,
            (stop, token) =>
            {
                kit.Runs = dotnet => UnreachingRunner.For(stop, request => dotnet.RunAsync(request, token).GetAwaiter().GetResult());
                return kit.Service().RunAsync(new ToolUpdateRequest(), token);
            });

        // The look at the SDKs comes first, and a stop of it is the command's.
        string[] ran = stopped ? ["'dotnet --list-sdks'"] : ["'dotnet --list-sdks'", "'dotnet tool list --global --format json'"];
        Assert.Equal(ran.Select(one => UnreachedSaid.Warned(ToolUpdateService.CommandName, one)), said);
    }

    /// <summary>
    /// A tool behind the newest release, on a machine running no DssHarness, is updated to exactly that release from
    /// nuget.org alone, and said updated only once it is listed as that release - the one reading that is not the
    /// installer's word.
    /// </summary>
    [Fact]
    public async Task AToolBehindTheNewestRelease_IsUpdatedToIt_FromNugetOrgAlone_AndSaidOnceItIsListedSo()
    {
        var kit = new Kit(installed: "0.6.12", newest: "0.6.13");

        var outcome = await kit.Service().RunAsync(new ToolUpdateRequest(), Token);

        Assert.Equal(
            (HarnessExit.Success, $"updated DssHarness in {Global} from 0.6.12 to 0.6.13, and it is listed there as 0.6.13 since"),
            (outcome.ExitCode, outcome.Message));
        Assert.Equal(
            [
                "dotnet tool list --global --format json",
                $"dotnet tool update --global DssHarness --version 0.6.13 --source {Source}",
                "dotnet tool list --global --format json",
            ],
            kit.Dotnet.Ran);
    }

    /// <summary>A tool at the newest release, or ahead of it, is left as it is: versions only move up, and nothing is run.</summary>
    [Theory]
    [InlineData("0.6.13", "0.6.13")]
    [InlineData("0.7.0", "0.6.13")]
    public async Task AToolAtTheNewestRelease_IsLeftAsItIs(string installed, string newest)
    {
        // A DssHarness running beside it changes nothing of that: there is nothing to refuse.
        var kit = new Kit(installed, newest) { Table = new ScriptedTable([[Tool(7, "run")]]) };

        var outcome = await kit.Service().RunAsync(new ToolUpdateRequest(), Token);

        Assert.Equal(
            (HarnessExit.Success, $"DssHarness {installed} in {Global} is the newest release: nothing to update"),
            (outcome.ExitCode, outcome.Message));
        Assert.Equal(["dotnet tool list --global --format json"], kit.Dotnet.Ran);
    }

    /// <summary>A machine that has no DssHarness installed is given the newest release, installed rather than updated.</summary>
    [Fact]
    public async Task AToolNotInstalled_IsInstalledAtTheNewestRelease()
    {
        var kit = new Kit(installed: null, newest: "0.6.13");

        var outcome = await kit.Service().RunAsync(new ToolUpdateRequest(), Token);

        Assert.Equal(
            (HarnessExit.Success, $"installed DssHarness 0.6.13 in {Global}, and it is listed there as 0.6.13 since"),
            (outcome.ExitCode, outcome.Message));
        Assert.Contains($"dotnet tool install --global DssHarness --version 0.6.13 --source {Source}", kit.Dotnet.Ran);
    }

    /// <summary>
    /// A tool kept in a directory of its own is listed, updated and read back there, and every line says where.
    /// </summary>
    [Fact]
    public async Task AToolKeptInADirectoryOfItsOwn_IsUpdatedThere()
    {
        var kit = new Kit(installed: "0.6.12", newest: "0.6.13");

        var outcome = await kit.Service().RunAsync(new ToolUpdateRequest(ToolPath: "/opt/tools"), Token);

        Assert.Equal(
            (HarnessExit.Success, "updated DssHarness in '/opt/tools' from 0.6.12 to 0.6.13, and it is listed there as 0.6.13 since"),
            (outcome.ExitCode, outcome.Message));
        Assert.Equal(
            [
                "dotnet tool list --tool-path /opt/tools --format json",
                $"dotnet tool update --tool-path /opt/tools DssHarness --version 0.6.13 --source {Source}",
                "dotnet tool list --tool-path /opt/tools --format json",
            ],
            kit.Dotnet.Ran);
    }

    /// <summary>
    /// Two updates of one place at once make one change. Two copies run beside the installed tool are each the program
    /// dotnet, so neither counts the other as a running DssHarness; the second, finding the place's machine-wide lock held
    /// while the first's change runs, changes nothing, says nothing of updating, and is refused - asked to wait or not,
    /// since what it would wait for is a change it read the machine before. The first goes on to its end, and lets the
    /// lock go: the next update takes it.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TwoUpdatesOfOnePlaceAtOnce_MakeOneChange_TheSecondRefusedWhileTheFirstsRuns(bool wait)
    {
        var first = new Kit(installed: "0.6.12", newest: "0.6.13");
        var second = new Kit(installed: "0.6.12", newest: "0.6.13", home: first.Home);
        var changing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        first.Dotnet.Changing = () =>
        {
            changing.SetResult();
            return finish.Task;
        };

        var updating = Task.Run(() => first.Service().RunAsync(new ToolUpdateRequest(), Token), Token);

        await changing.Task.WaitAsync(Token);

        var refused = await second.Service().RunAsync(new ToolUpdateRequest(wait), Token);

        finish.SetResult();

        var updated = await updating;

        Assert.Equal(
            (HarnessExit.Refused,
                $"DssHarness in {Global} was not updated from 0.6.12 to 0.6.13: another update is changing {Global} on this machine, and "
                + "two at once would each write over what the other is writing. Nothing was changed."),
            (refused.ExitCode, refused.Message));
        Assert.Equal(["Run again once it has ended."], refused.Details);
        Assert.Equal(["dotnet tool list --global --format json"], second.Dotnet.Ran);
        Assert.Empty(second.Said());
        Assert.False(second.Program.LoadedWhole);
        Assert.Equal(TimeSpan.Zero, second.Waited);

        Assert.Equal(
            (HarnessExit.Success, $"updated DssHarness in {Global} from 0.6.12 to 0.6.13, and it is listed there as 0.6.13 since"),
            (updated.ExitCode, updated.Message));
        Assert.Equal(
            [
                "dotnet tool list --global --format json",
                $"dotnet tool update --global DssHarness --version 0.6.13 --source {Source}",
                "dotnet tool list --global --format json",
            ],
            first.Dotnet.Ran);

        var next = new Kit(installed: "0.6.12", newest: "0.6.13", home: first.Home);

        Assert.Equal(HarnessExit.Success, (await next.Service().RunAsync(new ToolUpdateRequest(), Token)).ExitCode);
    }

    /// <summary>
    /// The lock is the place's the tool is kept in, not the tool's: an update of a tool kept in a directory of its own
    /// runs beside one under way in this user's global tools, which it shares no file with.
    /// </summary>
    [Fact]
    public async Task AnUpdateOfAnotherPlace_RunsBesideOneUnderWay()
    {
        var first = new Kit(installed: "0.6.12", newest: "0.6.13");
        var other = new Kit(installed: "0.6.12", newest: "0.6.13", home: first.Home);
        var changing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var toolPath = Path.Combine(first.Home, "own-tools");

        first.Dotnet.Changing = () =>
        {
            changing.SetResult();
            return finish.Task;
        };

        var updating = Task.Run(() => first.Service().RunAsync(new ToolUpdateRequest(), Token), Token);

        await changing.Task.WaitAsync(Token);

        var beside = await other.Service().RunAsync(new ToolUpdateRequest(ToolPath: toolPath), Token);

        finish.SetResult();

        Assert.Equal(
            (HarnessExit.Success, $"updated DssHarness in '{toolPath}' from 0.6.12 to 0.6.13, and it is listed there as 0.6.13 since"),
            (beside.ExitCode, beside.Message));
        Assert.Equal(HarnessExit.Success, (await updating).ExitCode);
    }

    /// <summary>
    /// An update beside a DssHarness that is running is refused with nothing changed, naming each by its process and what
    /// it was asked - never the command asking, though it is a DssHarness too, nor a program of another name.
    /// </summary>
    [Fact]
    public async Task AnUpdateBesideARunningDssHarness_IsRefused_NamingEach_AndChangesNothing()
    {
        var kit = new Kit(installed: "0.6.12", newest: "0.6.13");
        kit.Table = new ScriptedTable(
        [[
            Tool(kit.Identity.CurrentId, "update-tool"),
            Tool(4242, "run", "ci", "--legs", "native"),
            new SampledProcess(5151, 1, "DSSHARNESS", null, null),
            new SampledProcess(6000, 1, "dotnet", null, "dotnet exec dssharness.dll run ci"),
        ]]);

        var outcome = await kit.Service().RunAsync(new ToolUpdateRequest(), Token);

        Assert.Equal(HarnessExit.Refused, outcome.ExitCode);
        Assert.Equal(
            $"DssHarness in {Global} was not updated from 0.6.12 to 0.6.13: 2 DssHarness processes are running on this machine, and an "
            + "update beside one fails where a running program cannot be replaced, takes its files from under it where one can, and "
            + "leaves no tool to find for whatever is typed meanwhile. Nothing was changed.",
            outcome.Message);
        Assert.Equal(
            [
                "  pid 4242 (dssharness run)",
                "  pid 5151",
                "Run again once each has ended, or with --wait to wait for them.",
            ],
            outcome.Details);
        Assert.Equal(["dotnet tool list --global --format json"], kit.Dotnet.Ran);
    }

    /// <summary>
    /// Asked to wait, the update says who holds it, looks again until each has ended - saying who still does every five
    /// minutes - and only then updates.
    /// </summary>
    [Fact]
    public async Task AnUpdateAskedToWait_SaysWhoHoldsIt_WaitsForEachToEnd_ThenUpdates()
    {
        var kit = new Kit(installed: "0.6.12", newest: "0.6.13");
        var looks = (int)(ToolUpdateService.SaidAgainEvery / ToolUpdateService.LooksEvery);

        kit.Table = new ScriptedTable(
        [
            [Tool(4242, "run"), Tool(4343, "host-agent")],
            [Tool(4242, "run"), Tool(4343, "host-agent")],
            .. Enumerable.Repeat<SampledProcess[]>([Tool(4343, "host-agent")], looks),
            [],
        ]);

        var outcome = await kit.Service().RunAsync(new ToolUpdateRequest(Wait: true), Token);

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.Equal(
            [
                $"update-tool: trying DssHarness 0.6.13 beside the installed one, in '{kit.Trial}'",
                $"update-tool: waiting to update DssHarness in {Global} from 0.6.12 to 0.6.13 until 2 DssHarness processes on this machine have ended: "
                + "pid 4242 (dssharness run), pid 4343 (dssharness host-agent)",
                $"update-tool: still waiting to update DssHarness in {Global} from 0.6.12 to 0.6.13 until 1 DssHarness process on this machine has ended: "
                + "pid 4343 (dssharness host-agent)",
                "update-tool: no DssHarness is running on this machine now",
                $"update-tool: updating DssHarness in {Global} from 0.6.12 to 0.6.13",
            ],
            kit.Said());
        Assert.Equal(TimeSpan.FromTicks(ToolUpdateService.LooksEvery.Ticks * (looks + 1)), kit.Waited);
        Assert.Contains($"dotnet tool update --global DssHarness --version 0.6.13 --source {Source}", kit.Dotnet.Ran);
    }

    /// <summary>
    /// The process that keeps this machine awake between commands is no work: its hold is ended by the hold's own owner,
    /// as 0.7.2 and 0.7.3 leave one, its process waited for as it next reads its state, and the tool updated - asked to
    /// wait or not. Measured: such an update was refused, or waited, for the hours the hold had left.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnUpdateBesideTheHoldThatStands_EndsIt_WaitsForItsProcess_ThenUpdates(bool wait)
    {
        var kit = new Kit(installed: "0.6.12", newest: "0.6.13");
        kit.Hold("0a");
        var hold = Tool(77, "host-hold", "0a");

        kit.Table = new ScriptedTable([[hold], [hold], [hold], [hold], []]) { Reading = read => Assert.Equal(read < 2, File.Exists(kit.Holds.Location)) };

        var outcome = await kit.Service().RunAsync(new ToolUpdateRequest(wait), Token);

        Assert.Equal((HarnessExit.Success, $"updated DssHarness in {Global} from 0.6.12 to 0.6.13, and it is listed there as 0.6.13 since"), (outcome.ExitCode, outcome.Message));
        Assert.Equal(
            [
                $"update-tool: trying DssHarness 0.6.13 beside the installed one, in '{kit.Trial}'",
                "update-tool: ended the hold that keeps this machine awake between commands, and waits for pid 77 (dssharness host-hold) to end",
                $"update-tool: updating DssHarness in {Global} from 0.6.12 to 0.6.13",
            ],
            kit.Said());
        Assert.Equal(HoldAwakeService.PollInterval * 3, kit.Waited);
    }

    /// <summary>
    /// Only the hold that stands for this user is passed over: another DssHarness beside it still refuses the update, named
    /// alone, and the hold is left standing; and a hold that is not this user's own - its state another's - refuses it too.
    /// </summary>
    [Fact]
    public async Task AnUpdateBesideAnyOtherDssHarness_IsStillRefused_AndTheHoldLeftStanding()
    {
        var kit = new Kit(installed: "0.6.12", newest: "0.6.13");
        kit.Hold("0a");
        kit.Table = new ScriptedTable([[Tool(77, "host-hold", "0a"), Tool(78, "host-hold", "0b"), Tool(4242, "run", "ci")]]);

        var outcome = await kit.Service().RunAsync(new ToolUpdateRequest(), Token);

        Assert.Equal(HarnessExit.Refused, outcome.ExitCode);
        Assert.Equal(
            ["  pid 78 (dssharness host-hold)", "  pid 4242 (dssharness run)", "Run again once each has ended, or with --wait to wait for them."],
            outcome.Details);
        Assert.Equal("0a", kit.Holds.Read()?.Generation);
        Assert.Equal(["dotnet tool list --global --format json"], kit.Dotnet.Ran);
    }

    /// <summary>
    /// A hold of this user's just replaced, or just ended by a command's own keepAwake, goes at its process's next look: it is
    /// looked at once more before it is called work. One left between the look and the end is ended with the one that stood.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AHoldOnItsWayOut_OrLeftAsTheOneThatStoodWasEnded_KeepsNoUpdate(bool onItsWayOut)
    {
        var kit = new Kit(installed: "0.6.12", newest: "0.6.13");
        kit.Hold("0b");
        var older = Tool(77, "host-hold", "0a");
        var newer = Tool(78, "host-hold", "0b");

        if (!onItsWayOut)
        {
            kit.Hold("0a");
        }

        kit.Table = onItsWayOut
            ? new ScriptedTable([[older, newer], [newer], [newer], []])
            : new ScriptedTable([[older], [older], [older, newer], []]);
        kit.HoldsLookedAt = looks =>
        {
            if (!onItsWayOut && looks == 2)
            {
                kit.Hold("0b");
            }
        };

        var outcome = await kit.Service().RunAsync(new ToolUpdateRequest(), Token);

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.False(File.Exists(kit.Holds.Location));

        // Tried first, whichever look let the update through.
        Assert.Contains($"{Path.Combine(kit.Trial, "dssharness")} --version", kit.Dotnet.Tried);
    }

    /// <summary>Asked to wait, the update waits for the work to end first, and only then ends the hold.</summary>
    [Fact]
    public async Task AnUpdateAskedToWait_EndsTheHold_OnlyOnceNothingElseRuns()
    {
        var kit = new Kit(installed: "0.6.12", newest: "0.6.13");
        kit.Hold("0a");
        var hold = Tool(77, "host-hold", "0a");

        kit.Table = new ScriptedTable([[hold, Tool(4242, "run")], [hold, Tool(4242, "run")], [hold], []]) { Reading = read => Assert.Equal(read < 3, File.Exists(kit.Holds.Location)) };

        var outcome = await kit.Service().RunAsync(new ToolUpdateRequest(Wait: true), Token);

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.Equal(
            [
                $"update-tool: trying DssHarness 0.6.13 beside the installed one, in '{kit.Trial}'",
                $"update-tool: waiting to update DssHarness in {Global} from 0.6.12 to 0.6.13 until 1 DssHarness process on this machine has ended: pid 4242 (dssharness run)",
                "update-tool: no DssHarness but the one that keeps this machine awake between commands is running on it now",
                "update-tool: ended the hold that keeps this machine awake between commands, and waits for pid 77 (dssharness host-hold) to end",
                $"update-tool: updating DssHarness in {Global} from 0.6.12 to 0.6.13",
            ],
            kit.Said());
    }

    /// <summary>A hold that cannot be ended refuses the update, saying why, with nothing changed.</summary>
    [Fact]
    public async Task AnUpdateWhoseHoldCannotBeEnded_IsRefused_SayingWhy()
    {
        var kit = new Kit(installed: "0.6.12", newest: "0.6.13");
        kit.Hold("0a");
        using var open = new FileStream(kit.Holds.Location, FileMode.Open, FileAccess.Read, FileShare.Read);

        Assert.SkipUnless(OperatingSystem.IsWindows(), "elsewhere a file open in another program is removed all the same");

        kit.Table = new ScriptedTable([[Tool(77, "host-hold", "0a")]]);

        var outcome = await kit.Service().RunAsync(new ToolUpdateRequest(), Token);

        Assert.Equal(
            (HarnessExit.Refused,
                $"DssHarness in {Global} was not updated from 0.6.12 to 0.6.13: pid 77 (dssharness host-hold) keeps this machine awake between commands, "
                + $"and its hold could not be ended: {kit.Holds.End()}. Nothing was changed."),
            (outcome.ExitCode, outcome.Message));
        Assert.Equal(["dotnet tool list --global --format json"], kit.Dotnet.Ran);
    }

    /// <summary>
    /// A wait asked from inside a DssHarness that is running - a step of its run - would never end, since what it waits
    /// for is waiting for it: so it is refused, saying so, and nothing is changed.
    /// </summary>
    [Fact]
    public async Task AWaitAskedFromInsideARunningDssHarness_IsRefused_SinceItWouldNeverEnd()
    {
        var kit = new Kit(installed: "0.6.12", newest: "0.6.13");
        kit.Table = new ScriptedTable(
        [[
            new SampledProcess(kit.Identity.CurrentId, 900, "dotnet", null, "dotnet exec dssharness.dll update-tool --wait"),
            new SampledProcess(900, 800, "bash", null, "bash -c step"),
            Tool(800, "run", "ci"),
            Tool(4242, "test"),
        ]]);

        var outcome = await kit.Service().RunAsync(new ToolUpdateRequest(Wait: true), Token);

        Assert.Equal(
            (HarnessExit.Refused,
                $"DssHarness in {Global} was not updated from 0.6.12 to 0.6.13: this command was started by a DssHarness that is still "
                + "running, pid 800 (dssharness run), which an update would take the files of, and which a wait from inside it would never "
                + "see end. Nothing was changed: run it once that command has ended."),
            (outcome.ExitCode, outcome.Message));
        Assert.Equal(TimeSpan.Zero, kit.Waited);
        Assert.Equal(["dotnet tool list --global --format json"], kit.Dotnet.Ran);
    }

    /// <summary>
    /// On Windows, where no program is replaced while it runs, the installed tool asked to update itself changes nothing
    /// and says the one command that does: this release run beside the installed one, without installing it - with the
    /// options it was given, naming the newest release, and with who that command would wait for.
    /// </summary>
    [Theory]
    [InlineData(false, null, "dotnet tool exec DssHarness@0.6.13 --yes --no-http-cache --source https://api.nuget.org/v3/index.json -- update-tool")]
    [InlineData(true, null, "dotnet tool exec DssHarness@0.6.13 --yes --no-http-cache --source https://api.nuget.org/v3/index.json -- update-tool --wait")]
    [InlineData(true, @"C:\tools", @"dotnet tool exec DssHarness@0.6.13 --yes --no-http-cache --source https://api.nuget.org/v3/index.json -- update-tool --tool-path C:\tools --wait")]
    [InlineData(false, @"C:\My Tools", @"dotnet tool exec DssHarness@0.6.13 --yes --no-http-cache --source https://api.nuget.org/v3/index.json -- update-tool --tool-path ""C:\My Tools""")]
    public async Task OnWindows_TheInstalledToolChangesNothing_AndSaysTheCommandThatUpdatesItFromBesideIt(bool wait, string? toolPath, string command)
    {
        var kit = new Kit(installed: "0.6.12", newest: "0.6.13", PlatformId.Windows, program: @"C:\Users\dev\.dotnet\tools\dssharness.exe");
        kit.Table = new ScriptedTable([[Tool(kit.Identity.CurrentId, "update-tool"), Tool(4242, "run")]]);

        var outcome = await kit.Service().RunAsync(new ToolUpdateRequest(wait, toolPath), Token);
        var where = toolPath is null ? Global : $"'{toolPath}'";

        Assert.Equal(
            (HarnessExit.Refused,
                $"DssHarness in {where} was not updated from 0.6.12 to 0.6.13: Windows replaces no program while it runs, and this command "
                + "is itself a DssHarness running on this machine. Nothing was changed."),
            (outcome.ExitCode, outcome.Message));
        Assert.Equal(
            [
                "Run the update from a copy of the newest release beside the installed one, which this does without installing it:",
                "  " + command,
                "Type it in a directory with no global.json at or above it that names an SDK older than 11.",
                "1 DssHarness process is running on this machine, which that command waits for with --wait, and is refused by without it:",
                "  pid 4242 (dssharness run)",
            ],
            outcome.Details);
        Assert.Equal(TimeSpan.Zero, kit.Waited);
        Assert.DoesNotContain(kit.Dotnet.Ran, ran => ran.Contains(" update ", StringComparison.Ordinal));
    }

    /// <summary>
    /// Where no release is known to be the newest, the command has dotnet ask nuget.org for it: without
    /// <c>--no-http-cache</c> the .NET 11 SDK runs the newest release already downloaded. README and the
    /// release notes of the first release on .NET 11 say that very line.
    /// </summary>
    [Fact]
    public void TheCommandFromBeside_AsksNugetOrgForTheNewest_AndIsTheOneReadmeSays()
    {
        var line = ToolUpdateService.FromBeside(new ToolUpdateRequest(Wait: true));

        Assert.Equal("dotnet tool exec DssHarness --yes --no-http-cache --source https://api.nuget.org/v3/index.json -- update-tool --wait", line);
        Assert.Contains(line, Prose.Document("README.md"), StringComparison.Ordinal);
        Assert.Contains(line, Prose.Document("docs", "releasing.md"), StringComparison.Ordinal);
    }

    /// <summary>
    /// The release is put in a directory of its own by the dotnet that would update the tool, started there, and taken away,
    /// before anything installed is changed; and every dotnet is run in the home directory, so the global.json of the
    /// repository the command is typed in chooses none of them.
    /// </summary>
    [Fact]
    public async Task TheRelease_IsStartedInADirectoryOfItsOwn_BeforeTheInstalledOneIsReplaced()
    {
        var kit = new Kit(installed: "0.6.12", newest: "0.6.13");
        string[] tried = [];
        kit.Dotnet.Running = ran => tried = ran.Contains(" update ", StringComparison.Ordinal) ? [.. kit.Dotnet.Tried] : tried;

        var outcome = await kit.Service().RunAsync(new ToolUpdateRequest(), Token);

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.Equal(4, tried.Length);
        Assert.Equal("dotnet --list-sdks", tried[0]);

        var directory = tried[1].Split(' ')[4];
        Assert.Equal(Path.Combine(kit.Home, ".dotnet", "dssharness-trial"), Path.GetDirectoryName(directory));
        Assert.StartsWith("0.6.13-", Path.GetFileName(directory), StringComparison.Ordinal);
        Assert.Equal($"dotnet tool update --tool-path {directory} DssHarness --version 0.6.13 --source {Source}", tried[1]);
        Assert.Equal($"{Path.Combine(directory, "dssharness")} --version", tried[2]);
        Assert.Equal($"dotnet tool uninstall --tool-path {directory} DssHarness", tried[3]);
        Assert.Equal([kit.Home], kit.Dotnet.RanIn);
    }

    /// <summary>
    /// A machine whose every SDK is older than the tool runs on is refused before anything is put anywhere, naming what it has
    /// and what to install; a dotnet with no SDK at all, whose tools cannot be listed, alike.
    /// </summary>
    [Theory]
    [InlineData("8.0.404 [/usr/lib/dotnet/sdk]\n10.0.116 [/usr/lib/dotnet/sdk]\n", "8.0.404, 10.0.116", true)]
    [InlineData("", "none", false)]
    public async Task AMachineWithNoSdkNewEnough_IsRefused_NamingWhatToInstall_AndTheOldToolStays(string sdks, string has, bool lists)
    {
        var kit = new Kit(installed: "0.6.12", newest: "0.6.13");
        kit.Dotnet.Sdks = _ => new(0, sdks, string.Empty, TimeSpan.Zero, TimedOut: false);
        kit.Dotnet.List = lists ? null : new(145, string.Empty, "No .NET SDKs were found.\n", TimeSpan.Zero, TimedOut: false);

        var outcome = await kit.Service().RunAsync(new ToolUpdateRequest(), Token);

        Assert.Equal(
            (HarnessExit.ToolMissing,
                $"DssHarness in {Global} was not updated{(lists ? " from 0.6.12 to 0.6.13" : string.Empty)}: it needs the .NET 11 SDK, and this machine has {has}. Nothing was changed."),
            (outcome.ExitCode, outcome.Message));
        Assert.Equal([InstallNet], outcome.Details);
        Assert.Equal(["dotnet tool list --global --format json"], kit.Dotnet.Ran);
        Assert.Equal(["dotnet --list-sdks"], kit.Dotnet.Tried);
    }

    private const string InstallNet =
        "To update it, install the .NET 11 SDK or newer (https://dotnet.microsoft.com/download) with the system's own installer, or in the directory "
        + "DOTNET_ROOT names, and run this again.";

    /// <summary>
    /// The first dotnet on the PATH being older than the tool runs on - Homebrew's, ahead of the .NET installer's on a Mac -
    /// the first after it that is new enough lists, tries and updates the tool; none after that one is asked.
    /// </summary>
    [Fact]
    public async Task WhereThePathsFirstDotnetIsTooOld_TheFirstNewEnoughUpdatesTheTool()
    {
        const string Newer = "/usr/local/share/dotnet/dotnet";
        var kit = new Kit(installed: "0.6.12", newest: "0.6.13") { Dotnets = ["/opt/homebrew/bin/dotnet", Newer, "/usr/lib/dotnet/dotnet"] };
        kit.Dotnet.Sdks = dotnet => new(0, dotnet == Newer ? "10.0.116 [/x/sdk]\n11.0.101 [/x/sdk]\n" : "10.0.105 [/y/sdk]\n", string.Empty, TimeSpan.Zero, TimedOut: false);

        var outcome = await kit.Service().RunAsync(new ToolUpdateRequest(), Token);

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.Equal(["/opt/homebrew/bin/dotnet --list-sdks", $"{Newer} --list-sdks"], kit.Dotnet.Tried.Where(ran => ran.EndsWith("--list-sdks", StringComparison.Ordinal)));
        Assert.All(kit.Dotnet.Ran, ran => Assert.StartsWith(Newer + " tool ", ran, StringComparison.Ordinal));
        Assert.All(kit.Dotnet.Tried.Where(ran => ran.Contains(" tool ", StringComparison.Ordinal)), ran => Assert.StartsWith(Newer, ran, StringComparison.Ordinal));
    }

    /// <summary>
    /// On the machine this suite runs on, which built it with an SDK the tool runs on, that SDK is found, wherever its dotnet
    /// stands among those there: behind an older one of the PATH's too.
    /// </summary>
    [Fact]
    public async Task OnThisMachine_ADotnetTheToolRunsOnIsFound_WhicheverThePathNamesFirst()
    {
        var platform = new HostPlatform();
        var permissions = FilePermissionsFactory.Create();
        var runner = new ProcessRunner(platform, permissions);
        var copies = new DotnetCopies(new LocalProgramResolver(platform, permissions), platform).Here();

        Assert.NotEmpty(copies);

        var chosen = await DotnetSdks<string>.ChooseAsync(
            copies[0],
            () => Task.FromResult<IReadOnlyList<string>>([.. copies.Skip(1)]),
            dotnet => runner.RunAsync(new ProcessRequest { FileName = dotnet, Arguments = ["--list-sdks"], WorkingDirectory = platform.HomeDirectory }, Token));

        TestContext.Current.TestOutputHelper?.WriteLine($"of {string.Join(", ", copies)}: {chosen.Dotnet}, {chosen.Versions}");
        Assert.True(chosen.Enough, $"none of {string.Join(", ", copies)} has the SDK: {chosen.Versions}");
    }

    /// <summary>
    /// A release that was put beside the installed one and does not start - its program finds no .NET it runs on, though the
    /// dotnet that put it there has one - replaces nothing: refused in .NET's own words, naming what to install, and taken away.
    /// </summary>
    [Fact]
    public async Task AReleaseThatDoesNotStartHere_ReplacesNothing_AndSaysWhy()
    {
        var kit = new Kit(installed: "0.6.12", newest: "0.6.13");
        kit.Dotnet.Started = new(131, string.Empty, "You must install or update .NET to run this application.\n", TimeSpan.Zero, TimedOut: false);

        var outcome = await kit.Service().RunAsync(new ToolUpdateRequest(), Token);

        Assert.Equal(
            (HarnessExit.ToolMissing,
                $"DssHarness in {Global} was not updated from 0.6.12 to 0.6.13: it was put beside the installed one and does not run on this machine, "
                + "so nothing was changed (exit 131): You must install or update .NET to run this application."),
            (outcome.ExitCode, outcome.Message));
        Assert.Equal([InstallNet], outcome.Details);
        Assert.Contains(kit.Dotnet.Tried, ran => ran.StartsWith("dotnet tool uninstall --tool-path ", StringComparison.Ordinal));
        Assert.DoesNotContain(kit.Dotnet.Ran, ran => ran.Contains(" update ", StringComparison.Ordinal));
    }

    /// <summary>
    /// A release built for a newer .NET than the SDK is told by the name of the file that SDK does not find, whatever language
    /// it speaks, and is never said a fault of the package's; any other failure of putting it there is said in dotnet's words.
    /// </summary>
    [Theory]
    [InlineData("O arquivo de configurações 'DotnetToolSettings.xml' não foi encontrado no pacote.", HarnessExit.ToolMissing, "it is built for a newer .NET than the SDK 'dotnet' runs. Nothing was changed.")]
    [InlineData("error NU1301: no route", HarnessExit.CommandFailed, "putting it beside the installed one to try it failed, and nothing was changed (exit 1): error NU1301: no route")]
    public async Task AReleaseThatCannotBePutOnTrial_ReplacesNothing_AndSaysWhy(string said, int exit, string why)
    {
        var kit = new Kit(installed: "0.6.12", newest: "0.6.13");
        kit.Dotnet.Put = new(1, string.Empty, said + "\n", TimeSpan.Zero, TimedOut: false);

        var outcome = await kit.Service().RunAsync(new ToolUpdateRequest(), Token);

        Assert.Equal((exit, $"DssHarness in {Global} was not updated from 0.6.12 to 0.6.13: {why}"), (outcome.ExitCode, outcome.Message));
        Assert.DoesNotContain(kit.Dotnet.Ran, ran => ran.Contains(" update ", StringComparison.Ordinal));
    }

    /// <summary>A DssHarness started while the release was tried stops the update as one running before it does.</summary>
    [Fact]
    public async Task ADssHarnessStartedWhileTheReleaseWasTried_StopsTheUpdate()
    {
        var kit = new Kit(installed: "0.6.12", newest: "0.6.13") { Table = new ScriptedTable([[], [Tool(4242, "test")]]) };

        var outcome = await kit.Service().RunAsync(new ToolUpdateRequest(), Token);

        Assert.Equal(HarnessExit.Refused, outcome.ExitCode);
        Assert.Contains("  pid 4242 (dssharness test)", outcome.Details!);
        Assert.DoesNotContain(kit.Dotnet.Ran, ran => ran.Contains(" update ", StringComparison.Ordinal));
    }

    /// <summary>
    /// On Windows, a copy run beside the installed tool - by <c>dotnet tool exec</c>, as the program <c>dotnet</c> - holds
    /// none of its files, and updates it.
    /// </summary>
    [Fact]
    public async Task OnWindows_ACopyRunBesideTheInstalledTool_UpdatesIt()
    {
        var kit = new Kit(installed: "0.6.12", newest: "0.6.13", PlatformId.Windows, program: @"C:\Program Files\dotnet\dotnet.exe");

        var outcome = await kit.Service().RunAsync(new ToolUpdateRequest(), Token);

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.Contains($"dotnet tool update --global DssHarness --version 0.6.13 --source {Source}", kit.Dotnet.Ran);
        Assert.False(kit.Program.LoadedWhole);
    }

    /// <summary>
    /// Off Windows the installed tool updates itself, its files replaced under it while it runs: so it loads the whole
    /// of itself first, and what it has left to do once they are gone asks nothing of a file that is no longer there.
    /// </summary>
    [Theory]
    [InlineData(PlatformId.Linux)]
    [InlineData(PlatformId.MacOs)]
    public async Task OffWindows_TheInstalledToolLoadsItselfWhole_BeforeItsFilesAreReplaced(PlatformId platform)
    {
        var kit = new Kit(installed: "0.6.12", newest: "0.6.13", platform, program: "/home/dev/.dotnet/tools/dssharness");
        var loadedBeforeTheUpdate = false;

        kit.Dotnet.Running = ran => loadedBeforeTheUpdate |= ran.Contains(" update ", StringComparison.Ordinal) && kit.Program.LoadedWhole;

        var outcome = await kit.Service().RunAsync(new ToolUpdateRequest(), Token);

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.True(loadedBeforeTheUpdate, "The installed tool replaced its own files before it had loaded the whole of itself.");
    }

    /// <summary>
    /// An update that fails says what dotnet said, each DssHarness that started while it ran - which is what stops one -
    /// and what is listed since, which is what the machine now runs.
    /// </summary>
    [Fact]
    public async Task AnUpdateThatFails_SaysWhatDotnetSaid_WhoStartedWhileItRan_AndWhatIsListedSince()
    {
        var kit = new Kit(installed: "0.6.12", newest: "0.6.13");
        kit.Dotnet.Change = new ProcessResult(1, string.Empty, "Access to the path 'dssharness.dll' is denied.\n", TimeSpan.FromSeconds(10), TimedOut: false);
        kit.Dotnet.Listed = ["0.6.12", "0.6.12"];
        kit.Table = new ScriptedTable([[], [], [Tool(4242, "test")]]);

        var outcome = await kit.Service().RunAsync(new ToolUpdateRequest(), Token);

        Assert.Equal(
            (HarnessExit.CommandFailed,
                $"updating DssHarness in {Global} from 0.6.12 to 0.6.13 failed (exit 1): Access to the path 'dssharness.dll' is denied."),
            (outcome.ExitCode, outcome.Message));
        Assert.Equal(
            [
                "1 DssHarness process started on this machine while it ran, which is what stops an update:",
                "  pid 4242 (dssharness test)",
                "DssHarness is listed there as 0.6.12 since.",
                "Run again once each has ended, or with --wait to wait for them.",
            ],
            outcome.Details);
    }

    /// <summary>
    /// dotnet is waited for to its end, however long an update over a slow link takes: neither the change nor a listing
    /// carries a bound of the code's own. Held to ten minutes, an update still downloading was cut off part way, and the
    /// machine left with half a tool.
    /// </summary>
    [Fact]
    public async Task AnUpdate_AndEveryListing_AreWaitedForToTheirEnd()
    {
        var kit = new Kit(installed: "0.6.12", newest: "0.6.13");

        var outcome = await kit.Service().RunAsync(new ToolUpdateRequest(), Token);

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
        Assert.True(kit.Dotnet.Bounds.Count >= 3, "the update and the listings before and after it were run");
        Assert.All(kit.Dotnet.Bounds, bound => Assert.Null(bound));
    }

    /// <summary>An update dotnet called done that is not listed as the release it was moved to is a failure, saying what is listed.</summary>
    [Fact]
    public async Task AnUpdateSaidDone_ThatIsNotListedAsTheReleaseSince_IsAFailure()
    {
        var kit = new Kit(installed: "0.6.12", newest: "0.6.13");
        kit.Dotnet.Listed = ["0.6.12", "0.6.12"];

        var outcome = await kit.Service().RunAsync(new ToolUpdateRequest(), Token);

        Assert.Equal(
            (HarnessExit.CommandFailed,
                $"dotnet said it updated DssHarness in {Global} from 0.6.12 to 0.6.13, and it is listed there as 0.6.12 since"),
            (outcome.ExitCode, outcome.Message));
    }

    /// <summary>
    /// What is listed since an update is told apart as dotnet's own listing tells it, whether dotnet called the update
    /// done or not: a listing read whole that does not hold the tool says it is not listed there - which is what the
    /// machine now runs - and a listing this build cannot read leaves what is listed not known. The two were once said as
    /// one, and a tool gone from a listing read whole was said not to be known.
    /// </summary>
    [Theory]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public async Task AToolGoneFromAListingReadWhole_IsSaidNotListed_AndAListingNotRead_IsSaidNotKnown(bool changed, bool unread)
    {
        var kit = new Kit(installed: "0.6.12", newest: "0.6.13");
        const string NotListed = "not listed there since";
        const string NotKnown = "hat is listed there since is not known: what dotnet listed is not something this build reads";

        if (unread)
        {
            var banner = new ProcessResult(0, "Welcome to .NET!\n", string.Empty, TimeSpan.Zero, TimedOut: false);

            kit.Dotnet.Running = ran => kit.Dotnet.List = ran.Contains(" update ", StringComparison.Ordinal) ? banner : kit.Dotnet.List;
        }
        else
        {
            kit.Dotnet.Listed = ["0.6.12", null];
        }

        if (!changed)
        {
            kit.Dotnet.Change = new ProcessResult(1, string.Empty, "Access is denied.\n", TimeSpan.Zero, TimedOut: false);
        }

        var outcome = await kit.Service().RunAsync(new ToolUpdateRequest(), Token);

        Assert.Equal(HarnessExit.CommandFailed, outcome.ExitCode);

        if (changed)
        {
            Assert.Equal(
                $"dotnet said it updated DssHarness in {Global} from 0.6.12 to 0.6.13, and {(unread ? $"w{NotKnown}" : $"it is {NotListed}")}",
                outcome.Message);
        }
        else
        {
            Assert.Equal($"updating DssHarness in {Global} from 0.6.12 to 0.6.13 failed (exit 1): Access is denied.", outcome.Message);
            Assert.Equal([unread ? $"W{NotKnown}." : $"DssHarness is {NotListed}."], outcome.Details);
        }
    }

    /// <summary>
    /// A feed that does not say which release is newest leaves nothing to move the tool to, and nothing is changed, with
    /// why it did not - unless the copy running is itself a release newer than the installed one, which is then the
    /// release it is moved to, and said to be, with why the feed named none: the tool is moved to a release nobody
    /// named. A copy that is no release is never that: nuget.org, the one place the tool is installed from, holds none.
    /// </summary>
    [Theory]
    [InlineData("0.6.12", null)]
    [InlineData("0.6.11", null)]
    [InlineData("0.6.14-beta.1", null)]
    [InlineData("0.6.13", "0.6.13")]
    public async Task AFeedThatDoesNotAnswer_ChangesNothing_UnlessTheCopyRunningIsAReleaseNewerThanTheInstalledOne(string running, string? movedTo)
    {
        var kit = new Kit(installed: "0.6.12", newest: null, running: running);

        var outcome = await kit.Service().RunAsync(new ToolUpdateRequest(), Token);

        if (movedTo is not null)
        {
            Assert.Equal(HarnessExit.Success, outcome.ExitCode);
            Assert.Contains($"dotnet tool update --global DssHarness --version {movedTo} --source {Source}", kit.Dotnet.Ran);
            Assert.Equal(
                "update-tool: nuget.org did not say which release of DssHarness is the newest - it could not be reached: no such host is known - "
                + $"so the release this copy is, {movedTo}, is the one the 0.6.12 installed is moved to",
                kit.Said()[0]);
            return;
        }

        Assert.Equal(
            (HarnessExit.CommandFailed,
                "nuget.org did not say which release of DssHarness is the newest - it could not be reached: no such host is known - so nothing "
                + $"was changed: DssHarness 0.6.12 is installed in {Global}"),
            (outcome.ExitCode, outcome.Message));
        Assert.Equal(["dotnet tool list --global --format json"], kit.Dotnet.Ran);
    }

    /// <summary>
    /// Where neither what is installed nor the copy asking has a version a release can be told newer than, the feed is
    /// never asked, and that is what is said: not that nuget.org did not answer, which it was never given the chance to.
    /// </summary>
    [Theory]
    [InlineData(null, "DssHarness is not installed in this user's global tools, and this copy's own version, 'dev', is not one a release can be told newer than")]
    [InlineData("odd", "DssHarness odd is installed in this user's global tools, and neither 'odd' nor this copy's own version, 'dev', is one a release can be told newer than")]
    public async Task VersionsNoReleaseCanBeToldNewerThan_AreSaidAsThat_AndTheFeedIsNeverAsked(string? installed, string why)
    {
        var kit = new Kit(installed, newest: "0.6.13", running: "dev");

        var outcome = await kit.Service().RunAsync(new ToolUpdateRequest(), Token);

        Assert.Equal(
            (HarnessExit.CommandFailed, $"which release of DssHarness is the newest was not asked of nuget.org, so nothing was changed: {why}"),
            (outcome.ExitCode, outcome.Message));
        Assert.Equal(0, kit.Feed.Asked);
        Assert.Equal(["dotnet tool list --global --format json"], kit.Dotnet.Ran);
    }

    /// <summary>
    /// A process table read by names alone still tells which processes are a DssHarness, so an update beside one is
    /// refused as ever - saying that what each was asked could not be read, and why, where its line would otherwise
    /// look like a process asked nothing. It names no process's parent, so a wait is refused too: one asked from inside
    /// a running DssHarness could not be told from one that ends, and would be waited on for good without a word.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ATableReadByNamesAlone_StillRefusesAnUpdateBesideARunningDssHarness_AndNeverWaits(bool wait)
    {
        var kit = new Kit(installed: "0.6.12", newest: "0.6.13");

        // Gone by a second look, so a wait that was let through would end, and update.
        kit.Table = new ScriptedTable([.. Enumerable.Repeat<SampledProcess[]>([new SampledProcess(4242, null, "dssharness", null, null)], wait ? 2 : 1), []]) { Degraded = "the query was refused." };

        var outcome = await kit.Service().RunAsync(new ToolUpdateRequest(wait), Token);

        Assert.Equal(HarnessExit.Refused, outcome.ExitCode);
        Assert.Equal(TimeSpan.Zero, kit.Waited);
        Assert.Equal(["dotnet tool list --global --format json"], kit.Dotnet.Ran);

        if (wait)
        {
            Assert.Equal(
                $"DssHarness in {Global} was not updated from 0.6.12 to 0.6.13: 1 DssHarness process is running on this machine, and which "
                + "process started which could not be read - the query was refused - so a wait asked from inside one of them could not be told "
                + "from one that ends. Nothing was changed.",
                outcome.Message);
            Assert.Equal(["  pid 4242", "Run again once each has ended."], outcome.Details);
        }
        else
        {
            Assert.Equal(
                ["  pid 4242", "What each was asked could not be read: the query was refused.", "Run again once each has ended, or with --wait to wait for them."],
                outcome.Details);
        }
    }

    /// <summary>A table read by names alone that names no DssHarness holds nothing up: the names are what an update turns on.</summary>
    [Fact]
    public async Task ATableReadByNamesAlone_ThatNamesNoDssHarness_HoldsNothingUp()
    {
        var kit = new Kit(installed: "0.6.12", newest: "0.6.13");
        kit.Table = new ScriptedTable([[new SampledProcess(4242, null, "dotnet", null, null)]]) { Degraded = "the query was refused." };

        var outcome = await kit.Service().RunAsync(new ToolUpdateRequest(Wait: true), Token);

        Assert.Equal(HarnessExit.Success, outcome.ExitCode);
    }

    /// <summary>
    /// Once the update has begun the command stops neither it nor the reading of what it left: interrupted as the update
    /// starts, it lets it run to its end and says what is listed since. Cut off part way it left a machine with no tool,
    /// or half of one, and a command that said nothing of which.
    /// </summary>
    [Fact]
    public async Task OnceTheUpdateHasBegun_TheCommandStopsNeitherIt_NorTheReadingOfWhatItLeft()
    {
        var kit = new Kit(installed: "0.6.12", newest: "0.6.13");
        using var interrupted = CancellationTokenSource.CreateLinkedTokenSource(Token);

        kit.Dotnet.Running = ran =>
        {
            if (ran.Contains(" update ", StringComparison.Ordinal))
            {
                interrupted.Cancel();
            }
        };

        var outcome = await kit.Service().RunAsync(new ToolUpdateRequest(), interrupted.Token);

        Assert.Equal(
            (HarnessExit.Success, $"updated DssHarness in {Global} from 0.6.12 to 0.6.13, and it is listed there as 0.6.13 since"),
            (outcome.ExitCode, outcome.Message));

        // The first listing may be stopped, since nothing has been changed by then; nothing after it may.
        Assert.Equal([true, false, false], kit.Dotnet.Stoppable);
    }

    /// <summary>
    /// An update whose reading back fails says so in dotnet's own words, whether dotnet called the update done or not:
    /// what the machine now runs is then not known, and "could not be listed" alone sent nobody anywhere.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnUpdateThatCannotBeReadBack_SaysWhyInDotnetsOwnWords(bool changed)
    {
        var kit = new Kit(installed: "0.6.12", newest: "0.6.13");
        var unlisted = new ProcessResult(1, string.Empty, "The tools manifest is locked.\n", TimeSpan.Zero, TimedOut: false);

        kit.Dotnet.Running = ran => kit.Dotnet.List = ran.Contains(" update ", StringComparison.Ordinal) ? unlisted : kit.Dotnet.List;

        if (!changed)
        {
            kit.Dotnet.Change = new ProcessResult(1, string.Empty, "Access is denied.\n", TimeSpan.Zero, TimedOut: false);
        }

        var outcome = await kit.Service().RunAsync(new ToolUpdateRequest(), Token);

        const string Unknown = "hat is listed there since is not known: its tools could not be listed (exit 1): The tools manifest is locked";

        Assert.Equal(HarnessExit.CommandFailed, outcome.ExitCode);

        if (changed)
        {
            Assert.Equal($"dotnet said it updated DssHarness in {Global} from 0.6.12 to 0.6.13, and w{Unknown}.", outcome.Message);
        }
        else
        {
            Assert.Equal($"updating DssHarness in {Global} from 0.6.12 to 0.6.13 failed (exit 1): Access is denied.", outcome.Message);
            Assert.Equal([$"W{Unknown}."], outcome.Details);
        }
    }

    /// <summary>Tools that cannot be listed are a failure saying what dotnet said, with nothing changed.</summary>
    [Fact]
    public async Task ToolsThatCannotBeListed_AreAFailure_AndNothingIsChanged()
    {
        var kit = new Kit(installed: "0.6.12", newest: "0.6.13");
        kit.Dotnet.List = new ProcessResult(1, string.Empty, "dotnet: command not understood\n", TimeSpan.Zero, TimedOut: false);

        var outcome = await kit.Service().RunAsync(new ToolUpdateRequest(), Token);

        Assert.Equal(
            (HarnessExit.CommandFailed, $"the .NET tools in {Global} could not be listed, so nothing was changed (exit 1): dotnet: command not understood"),
            (outcome.ExitCode, outcome.Message));
        Assert.Single(kit.Dotnet.Ran);
    }

    /// <summary>
    /// What a running DssHarness was asked is read from its command line as the word after its program - quoted or not,
    /// whatever directory it was started from - and nothing else of that line is repeated: an input's value is on it.
    /// </summary>
    [Theory]
    [InlineData("dssharness run ci --input token=s3cret", "run")]
    [InlineData("\"C:\\Users\\a b\\.dotnet\\tools\\dssharness.exe\" host-agent", "host-agent")]
    [InlineData("/home/dev/.dotnet/tools/dssharness  check-mutations --arms a", "check-mutations")]
    [InlineData("dssharness -C /src test", null)]
    [InlineData("dssharness", null)]
    [InlineData(null, null)]
    public void WhatARunningDssHarnessWasAsked_IsTheWordAfterItsProgram_AndNothingElseOfItsLine(string? commandLine, string? verb)
        => Assert.Equal(verb, ToolUpdateService.AskedOf(commandLine));

    /// <summary>A DssHarness process the table lists, asked <paramref name="arguments"/>.</summary>
    private static SampledProcess Tool(int id, params string[] arguments)
        => new(id, 1, "dssharness", null, string.Join(' ', ["dssharness", .. arguments]));

    /// <summary>The service, with everything it asks of the machine scripted.</summary>
    private sealed class Kit(
        string? installed,
        string? newest,
        PlatformId platform = PlatformId.Linux,
        string program = "/usr/share/dotnet/dotnet",
        string running = "0.6.12",
        string? home = null)
    {
        private readonly HarnessFactory _harness = new();

        /// <summary>
        /// This user's home, under which the global tools are kept and locked: one no other kit shares unless a test
        /// gives it, so no two tests - nor two runs of this suite - contend for one lock unasked.
        /// </summary>
        public string Home { get; } = home ?? Path.Combine(TestHost.TemporaryRoot, "home-" + Guid.NewGuid().ToString("N"));

        public ScriptedDotnet Dotnet { get; } = new(installed, newest);

        public PublishedVersionsDouble Feed { get; } = new(newest);

        public ScriptedTable Table { get; set; } = new([[]]);

        public OwnProgramDouble Program { get; } = new(program);

        public IProcessIdentity Identity => _harness.Identity;

        /// <summary>Where this user's hold between commands is kept.</summary>
        public HoldAwakeStore Holds => new(new LookedAt(new PhysicalFileSystem(FilePermissionsFactory.Create()), looks => HoldsLookedAt?.Invoke(looks)), Path.Combine(Home, "state", "hold-awake.json"));

        /// <summary>Called after each read of the hold, with how many there were.</summary>
        public Action<int>? HoldsLookedAt { get; set; }

        private sealed class LookedAt(IFileSystem inner, Action<int> looked) : PassThroughFileSystem(inner)
        {
            private int _looks;

            public override Stream OpenRead(string path)
            {
                using var file = base.OpenRead(path);
                var read = new MemoryStream();
                file.CopyTo(read);
                file.Dispose();
                read.Position = 0;
                looked(++_looks);
                return read;
            }
        }

        /// <summary>Leaves the state of the hold <paramref name="generation"/>, as the released 0.7.2 and 0.7.3 write one.</summary>
        public void Hold(string generation)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Holds.Location)!);
            File.WriteAllText(
                Holds.Location,
                $$"""{"generation":"{{generation}}","until":"2099-12-25T05:39:54+00:00","keepAwake":["caffeinate","-dimsu","-w","{pid}"],"environment":{"RH_HOST":"mac"},"programDirectories":["/usr/bin"]}""");
        }

        /// <summary>How long the service has waited, by its own count.</summary>
        public TimeSpan Waited { get; private set; }

        /// <summary>Where the release was put to be tried, as dotnet was told.</summary>
        public string Trial => Dotnet.Tried.Select(ran => ran.Split(" --tool-path ")).First(told => told.Length == 2)[1].Split($" {ToolPackage.Id} ")[0];

        /// <summary>Every dotnet on the machine, in the order it is asked.</summary>
        public IReadOnlyList<string> Dotnets { get; set; } = ["dotnet"];

        private sealed class DotnetsHere(Func<IReadOnlyList<string>> copies) : IDotnetCopies
        {
            public IReadOnlyList<string> Here() => copies();
        }

        /// <summary>What runs the service's programs, given the scripted dotnet: that dotnet where nothing else is given.</summary>
        public Func<IProcessRunner, IProcessRunner> Runs { get; set; } = dotnet => dotnet;

        public ToolUpdateService Service()
            => new(
                Table,
                Runs(Dotnet),
                Feed,
                new RunningToolDouble(running),
                _harness.Identity,
                Program,
                new DotnetsHere(() => Dotnets),
                HostDoubles.Platform(platform, home: Home),
                _harness.Output,
                Holds,
                (span, _) =>
                {
                    Waited += span;
                    return Task.CompletedTask;
                });

        /// <summary>Every line the command wrote as it went.</summary>
        public string[] Said()
            => (_harness.StandardOutput.ToString() + _harness.StandardError)
                .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }

    /// <summary>A process table that reads as each of <paramref name="readings"/> in turn, and as the last of them from then on.</summary>
    private sealed class ScriptedTable(SampledProcess[][] readings) : IProcessTable
    {
        private int _read;

        /// <summary>Called with how many readings were made before this one.</summary>
        public Action<int>? Reading { get; init; }

        /// <summary>Why every reading is less than it should be, where a test says it is.</summary>
        public string? Degraded { get; init; }

        public Task<ProcessTableReading> ReadAsync(CancellationToken cancellationToken = default)
        {
            Reading?.Invoke(_read);

            var reading = readings[Math.Min(_read++, readings.Length - 1)];

            return Task.FromResult(new ProcessTableReading(reading, Degraded));
        }
    }

    /// <summary>
    /// A <c>dotnet</c> that lists the tool as installed at each of <see cref="Listed"/> in turn - at first as the kit
    /// says, and after a change as the release it was moved to - and records every command it was given.
    /// </summary>
    private sealed class ScriptedDotnet(string? installed, string? newest) : IProcessRunner
    {
        private int _listed;

        public List<string> Ran { get; } = [];

        /// <summary>Every look at a dotnet's SDKs, and every command of a release put on trial, apart from what lists and changes the installed tool.</summary>
        public List<string> Tried { get; } = [];

        /// <summary>The directory each command, of either kind, was run in.</summary>
        public HashSet<string?> RanIn { get; } = [];

        /// <summary>What the dotnet of a path lists as its SDKs.</summary>
        public Func<string, ProcessResult> Sdks { get; set; } = _ => new(0, "11.0.101 [/usr/share/dotnet/sdk]\n", string.Empty, TimeSpan.Zero, TimedOut: false);

        /// <summary>What putting a release on trial answers with.</summary>
        public ProcessResult Put { get; set; } = new(0, string.Empty, string.Empty, TimeSpan.Zero, TimedOut: false);

        /// <summary>What the release put on trial answers its <c>--version</c> with.</summary>
        public ProcessResult Started { get; set; } = new(0, (newest ?? "0.6.13") + "\n", string.Empty, TimeSpan.Zero, TimedOut: false);

        /// <summary>What taking the release tried away answers with.</summary>
        public ProcessResult Over { get; set; } = new(0, string.Empty, string.Empty, TimeSpan.Zero, TimedOut: false);

        /// <summary>Whether each command, in turn, was given a token that can stop it.</summary>
        public List<bool> Stoppable { get; } = [];

        /// <summary>The bound each command, in turn, carried.</summary>
        public List<TimeSpan?> Bounds { get; } = [];

        /// <summary>What each listing says is installed, in turn; the last from then on.</summary>
        public string?[] Listed { get; set; } = [installed, newest ?? "0.6.13"];

        /// <summary>What a listing answers with instead, where set.</summary>
        public ProcessResult? List { get; set; }

        /// <summary>What an install or an update answers with.</summary>
        public ProcessResult Change { get; set; } = new(0, "Tool 'dssharness' was successfully updated.\n", string.Empty, TimeSpan.Zero, TimedOut: false);

        /// <summary>Called with each command as it starts.</summary>
        public Action<string>? Running { get; set; }

        /// <summary>What an install or an update waits for before it answers, where a test holds it part way.</summary>
        public Func<Task>? Changing { get; set; }

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command) => new(command, DssHarness.Core.Hosts.ProgramFound.OnPath, command);

        public DssHarness.Core.Hosts.ProgramLocation Locate(string command, string startsIn) => Locate(command);

        public async Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
        {
            var ran = string.Join(' ', [request.FileName, .. request.Arguments]);

            RanIn.Add(request.WorkingDirectory);

            if (request.Arguments is ["--list-sdks"])
            {
                Tried.Add(ran);
                return Sdks(request.FileName);
            }

            if (ran.Contains("dssharness-trial", StringComparison.Ordinal))
            {
                Tried.Add(ran);
                return request.Arguments is ["--version"] ? Started : request.Arguments[1] == "uninstall" ? Over : Put;
            }

            Ran.Add(ran);
            Stoppable.Add(cancellationToken.CanBeCanceled);
            Bounds.Add(request.Timeout);
            Running?.Invoke(ran);

            if (!ran.Contains(" list ", StringComparison.Ordinal))
            {
                if (Changing is not null)
                {
                    await Changing();
                }

                return Change;
            }

            if (List is not null)
            {
                return List;
            }

            var version = Listed[Math.Min(_listed++, Listed.Length - 1)];
            var data = version is null ? string.Empty : $$"""{"packageId":"dssharness","version":"{{version}}","commands":["dssharness"]}""";

            return new ProcessResult(0, $$"""{"version":1,"data":[{{data}}]}""", string.Empty, TimeSpan.Zero, TimedOut: false);
        }
    }

    /// <summary>The program a test says this process is.</summary>
    private sealed class OwnProgramDouble(string path) : IOwnProgram
    {
        public string? Path { get; } = path;

        public bool LoadedWhole { get; private set; }

        public void LoadWhole() => LoadedWhole = true;
    }
}
