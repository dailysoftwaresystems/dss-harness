using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using DssHarness.Core.Anchors;
using DssHarness.Core.Ci;
using DssHarness.Core.Agents.Policy;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Help;
using DssHarness.Core.Hosts;
using DssHarness.Core.Legs;
using DssHarness.Core.Mutations;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Orchestration.Flow;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Runners;
using DssHarness.Core.Runs;
using DssHarness.Core.Sync;

namespace DssHarness.Tests;

public sealed partial class HelpTests
{
    /// <summary>
    /// An agent's model that looks for how to use its tools finds a topic of its own among those it is offered: every tool by its name and what it does, short, with what they share; what is installed on a host is a topic whose name
    /// says so, which its old name still opens.
    /// </summary>
    [Fact]
    public void AnAgentsTools_HaveATopicOfTheirOwn_AndTheHostsAreNamedSo()
    {
        var said = HelpText.Of("agent-tools").StandardOutput;

        foreach (var tool in DssHarness.Core.Agents.Runtime.AgentTools.Registry)
        {
            Assert.Matches($"(?m)^  {tool.Name}  [A-Z]", said);
        }

        // What a tool is for, not its own way of saying it: that measure runs tests, and what the graph answers.
        var words = Prose.Words(said);
        Assert.Contains("measure Runs tests on a leg and answers how each came out. ", words, StringComparison.Ordinal);
        Assert.Contains("graph Answers where a name is declared, what uses it and what a change of it reaches. ", words, StringComparison.Ordinal);
        Assert.InRange(said.Length, 1, 6_000);
        Assert.Contains("There is no shell: run_program starts one program", Prose.Words(said), StringComparison.Ordinal);
        Assert.Contains(HelpTopicNames.AgentTools, HelpTopicNames.All);
        Assert.DoesNotContain("tools", HelpTopicNames.All);
        Assert.Equal(HelpText.Of("host-tools").StandardOutput, HelpText.Of("tools").StandardOutput);
    }

    /// <summary>
    /// The tools topic shows how tools is written, an entry of each kind, and config.json reads it as it is shown.
    /// </summary>
    [Fact]
    public void TheToolsTopic_ShowsHowToolsIsWritten_AnEntryOfEachKind()
    {
        var sample = DssHarness.Core.Help.HelpTopics.ToolsSample.ReplaceLineEndings("\n");
        var said = HelpText.Of("tools").StandardOutput.ReplaceLineEndings("\n");

        Assert.All(sample.Split('\n'), line => Assert.Contains($"  {line}\n", said, StringComparison.Ordinal));

        // Read as config.json reads it, and each kind among them.
        using var temp = new TempDirectory();
        var tools = new HarnessFactory().ConfigStore.Load(temp.WriteFile(
            "config.json",
            $$"""
            { "buildConfigs": { "debug": {} },
              "toolchains": { "msvc": { "platforms": ["windows"], "env": { "CC": "cl" } } },
              "legs": { "win": { "os": "windows", "processor": "x86_64", "config": "debug", "toolchain": "msvc" } },
              {{sample}} }
            """)).Tools;

        Assert.Contains(tools, tool => tool.Install.Values.Any(install => install.Manager is not null) && tool is { MinVersion: not null, Probe.Regex: not null });
        Assert.Contains(tools, tool => tool.Install.Values.Any(install => install.Command is not null));
        Assert.Contains(tools, tool => tool.Install.Count == 0 && tool is { Platforms: null, Toolchains: null });
        Assert.Contains(tools, tool => tool is { Platforms: not null, Toolchains: not null });
    }

    /// <summary>
    /// The tools topic says a minVersion holds every copy a leg could start, the one that meets it raised ahead of the
    /// PATH and a leg with none turned away; that install-missing-tools judges a tool by the host's own survey, a shadowed
    /// one outdated and one it could not establish unknown, installing neither; and that the package manager an install
    /// runs is started where it was found.
    /// </summary>
    [Fact]
    public async Task TheToolsTopic_SaysAMinVersionHoldsEveryCopy_AndAManagerRunsWhereItWasFound()
    {
        var tools = Prose.Words((HelpText.Of("tools")).StandardOutput);

        foreach (var text in new[]
        {
            "A project's packages. 'dssharness prebuild --dry-run' says of each project whether the packages it needs stand on this machine, and "
                + "changes nothing: done; due, with why and the command that installs them; or cannot be done, with what is in the way. A project is "
                + "each lock file of npm, pnpm and Yarn 2 and later that git lists beside a package.json, and each .NET project config.json declares. What makes one due is "
                + "its lock file, what its package.json files say an install goes by - never a script - its manager's settings, the manager's version "
                + "or Node's, and a part of an install that has gone. It exits 14 where a manager is not here and 13 where the project's own files "
                + "are in the way, by the first such project.",
            "The package manager an install runs is started the same way, where the search found it - brew in /opt/homebrew/bin, "
                + "which no login-free PATH on macOS names - save one run through sudo, which sudo looks up on a PATH of its own.",
            "A copy is started by its bare name only where the PATH of a command run there names that same copy, never in place of the one "
                + "the survey found: one whose path a command line to an ssh host cannot carry as its program - a space, a quote, an '=' - is "
                + "refused as it starts, naming the path and why; move it to a path of letters, digits and any of '._-/:+' alone.",
            "A minVersion holds every copy of the tool a leg could start: the first one - on the PATH, then in the searched "
                + "directories - whose version meets it is the one a leg there starts",
            "That tool is found where its first copy that meets it is, and that copy's directory goes ahead of the PATH of every "
                + "process every leg on that host starts - one whose environment, or developer environment, sets PATH included",
            "A leg the tool is declared for is turned away where every copy is older, naming each copy, what it said, and - where "
                + "the tool declares an install there - the install-missing-tools command that would install one; where the copy that "
                + "meets it is behind an older one in a "
                + "directory raised for another tool, naming both - only where no order of the raised directories, nor a further "
                + "copy of a tool in the way, keeps both on copies that meet them; and where no copy could be shown to meet it, as "
                + "unknown, 'skipped-unavailable'.",
            "Where the copy that meets it is behind an older one a directory raised for another tool holds, the tool is outdated, "
                + "naming both, and nothing is installed: an install would not change which copy a leg starts.",
            "Where none met it and a copy's version could not be read, or a place a copy could be could not be looked in, the "
                + "tool is unknown and nothing is installed: nothing says it is behind.",
            "Each host is asked about its tools by its own survey, the one 'legs' runs there, so a tool is installed exactly "
                + "where a leg would be turned away over it, and never a second time where a leg there finds it.",
            "a host whose survey cannot run - one a dry run finds with no SDK yet - has every tool unknown, saying why, and "
                + "nothing is installed there.",
            "install-missing-tools asks the same survey, on the host's own PATH and on the PATH each developer environment its "
                + "legs start in sets up there; a tool the survey could not establish is unknown rather than missing, and nothing "
                + "is installed for it.",
            "A minVersion is written major.minor.patch and needs a probe to read versions with; brew installs and updates with "
                + "'brew install'",
            "A leg in a developer environment holds the copy that environment's PATH names to it, once set up.",
            "A leg turned away for a missing program, or for one below its minVersion, is 'skipped-tool-missing'",
        })
        {
            Assert.Contains(text, tools, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// The tools topic says what --dry-run does, that init installs only when asked, how a tool
    /// narrows the legs that need it, and that a leg in a developer environment is told about a tool
    /// as the PATH it sets up on the leg's host holds it; the layout topic says init writes the tree it
    /// runs in and names a rule by git's own answer.
    /// </summary>
    [Fact]
    public async Task ToolsAndLayoutTopics_SayWhatInitAndInstallMissingToolsDo()
    {
        var tools = HelpText.Of("tools");
        var layout = HelpText.Of("layout");

        foreach (var text in new[]
        {
            "--install-tools' runs it too; plain init installs nothing and says how.",
            "--dry-run reaches and asks every host as a run does, and installs no tool",
            "\"toolchains\": [\"msvc\"]",
            "\"legs\": [\"win-arm\", \"gate\"]",
            "\"processors\": [\"arm64\"]",
            "\"emulators\": [\"qemu-arm64\"]",
            "a developer environment, on the PATH that environment sets up for its processor -",
            "set up on the leg's host for the look, by the DssHarness there, so cl is found where",
            "the environment could not be looked at or set up, a tool its legs need is unknown,",
            "covering no declared leg, is refused.",
            "  check-mutations",
            "          what build starts: each worker, and each arm, is built as the leg builds",
        })
        {
            Assert.Contains(text, tools.StandardOutput, StringComparison.Ordinal);
        }

        foreach (var text in new[]
        {
            "block on later runs and leaving every other rule untouched. It then asks git which",
            "overrules does nothing there - named only where taking it out would take from git",
            "configuration, a placeholder, an action's files, an anchor registry - and no",
            "the slot a placeholder is kept in is overruled for the slot's contents and needed",
            "init writes the tree it runs in, a worktree's own included",
            $"('{GitIgnoreManager.RetiredBeginMarker}') is the managed block too: init",
            "rewrites it in place under the current markers and says so, and none of its lines",
        })
        {
            Assert.Contains(text, layout.StandardOutput, StringComparison.Ordinal);
        }
    }
}
