using System.Globalization;
using System.Text;
using DssHarness.Core.Ci;
using DssHarness.Core.Anchors;
using DssHarness.Core.Agents.Runtime;
using DssHarness.Core.Codebase;
using DssHarness.Core.Build;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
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
using DssHarness.Core.Secrets;
using DssHarness.Core.SetUps;
using DssHarness.Core.Sync;
using DssHarness.Core.Tools;
using DssHarness.Core.Worktrees;

namespace DssHarness.Core.Help;

public static partial class HelpTopics
{
    /// <summary>
    /// How <c>tools</c> is written in config.json, an entry of each kind: one a package manager installs, one a command
    /// installs, one only looked for, and one only some legs need. Read by a row as the configuration's own reader reads it.
    /// </summary>
    internal const string ToolsSample = """
        "tools": [
          { "name": "ninja", "minVersion": "1.11.0",
            "probe": { "args": ["--version"], "regex": "(\\d+\\.\\d+\\.\\d+)" },
            "install": { "windows": { "manager": "winget", "id": "Ninja-build.Ninja" },
                         "linux": { "manager": "apt", "id": "ninja-build" },
                         "macos": { "manager": "brew", "id": "ninja" } } },
          { "name": "uv", "install": { "all": { "command": ["python3", "-m", "pip", "install", "uv"] } } },
          { "name": "node", "why": "the browser tests start it" },
          { "name": "cl", "platforms": ["windows"], "toolchains": ["msvc"] }
        ]
        """;

    private static string RenderTools()
    {
        var builder = new StringBuilder();

        builder.AppendLine("Installing what a host is missing");
        builder.AppendLine();
        builder.AppendLine("'install-missing-tools' runs over every declared leg, or those --legs names, on the");
        builder.AppendLine("host each leg names with wsl or ssh, and on this machine otherwise. 'init");
        builder.AppendLine("--install-tools' runs it too; plain init installs nothing and says how.");
        builder.AppendLine();
        builder.AppendLine("--dry-run reaches and asks every host as a run does, and installs no tool: each tool");
        builder.AppendLine("it would install or update says 'would install' or 'would update' with the command");
        builder.AppendLine("that would run, sudo and all, and nobody is asked for a password or whether one is");
        builder.AppendLine("needed. It exits 1 while anything is missing, as a run that could not install it does.");
        builder.AppendLine();
        builder.AppendLine("Each host is asked about its tools by its own survey, the one 'legs' runs there,");
        builder.AppendLine("so a tool is installed exactly where a leg would be turned away over it, and never");
        builder.AppendLine("a second time where a leg there finds it. The survey runs the DssHarness on the host,");
        builder.AppendLine("put there at this machine's version as 'legs' puts it, and needs its .NET SDK: a host");
        builder.AppendLine("whose survey cannot run - one a dry run finds with no SDK yet - has every tool");
        builder.AppendLine("unknown, saying why, and nothing is installed there.");
        builder.AppendLine();
        builder.AppendLine($"Every WSL distribution and ssh host gets the .NET {ToolPackage.MinimumSdkMajor} SDK when no dotnet of it has one, under");
        builder.AppendLine("the home directory, where no login-free PATH names it - which is why every command");
        builder.AppendLine("the harness runs there spells the resolved absolute path rather than a bare name.");
        builder.AppendLine("The package manager an install runs is started the same way, where the search found");
        builder.AppendLine("it - brew in /opt/homebrew/bin, which no login-free PATH on macOS names - save one run");
        builder.AppendLine("through sudo, which sudo looks up on a PATH of its own. A copy is started by its bare");
        builder.AppendLine("name only where the PATH of a command run there names that same copy, never in place");
        builder.AppendLine("of the one the survey found: one whose path a command line to an ssh host cannot carry");
        builder.AppendLine("as its program - a space, a quote, an '=' - is refused as it starts, naming the path");
        builder.AppendLine("and why; move it to a path of letters, digits and any of '._-/:+' alone.");
        builder.AppendLine();
        builder.AppendLine("tools is a list of objects, one for each program, its name the one key it must have.");
        builder.AppendLine("Here one a package manager installs, one a command installs, one only looked for, and one");
        builder.AppendLine("only the legs of one toolchain need, on one platform:");
        builder.AppendLine();

        foreach (var line in ToolsSample.ReplaceLineEndings("\n").Split('\n'))
        {
            builder.AppendLine("  " + line);
        }

        builder.AppendLine();
        builder.AppendLine("Each entry under tools that carries an install is probed with probe.args and");
        builder.AppendLine("probe.regex, compared against minVersion, and installed or updated through it. An");
        builder.AppendLine("entry with no install is an allowlist entry: probed if it declares a probe,");
        builder.AppendLine("reported when missing, never installed. That is how a program shipping with the");
        builder.AppendLine("platform, or with the repository, is allowed to appear in a runner's steps.");
        builder.AppendLine();
        builder.AppendLine("A minVersion holds every copy of the tool a leg could start: the first one - on the");
        builder.AppendLine("PATH, then in the searched directories - whose version meets it is the one a leg");
        builder.AppendLine("there starts (see 'Where a program is found'). The tool is current where such a copy");
        builder.AppendLine("exists, named with the copy it is started ahead of, and installed or updated where");
        builder.AppendLine("every copy said an older version. Where the copy that meets it is behind an older one");
        builder.AppendLine("a directory raised for another tool holds, the tool is outdated, naming both, and");
        builder.AppendLine("nothing is installed: an install would not change which copy a leg starts. Where none");
        builder.AppendLine("met it and a copy's version could not be read, or a place a copy could be could not");
        builder.AppendLine("be looked in, the tool is unknown and nothing is installed: nothing says it is behind.");
        builder.AppendLine("A minVersion is written major.minor.patch and needs a probe to read versions with;");
        builder.AppendLine("brew installs and updates with 'brew install', which upgrades a formula that is there");
        builder.AppendLine("and older, since 'brew upgrade' touches only what brew put there - never the system's");
        builder.AppendLine("own copy that fell below.");
        builder.AppendLine();
        builder.AppendLine("An entry may name the platforms it is needed on:");
        builder.AppendLine();
        builder.AppendLine("  { \"name\": \"cl\", \"platforms\": [\"windows\"] }");
        builder.AppendLine();
        builder.AppendLine("A host whose platform an entry does not name is never asked about it, so it is");
        builder.AppendLine("neither probed there nor counted against that host's legs. Left out, a tool is");
        builder.AppendLine("needed everywhere. Without this a repository could not declare both a Windows");
        builder.AppendLine("compiler and a POSIX one: each was reported missing on the other's hosts.");
        builder.AppendLine();
        builder.AppendLine("It may narrow that to the legs that need it; every scope it names must hold:");
        builder.AppendLine();
        builder.AppendLine("  \"toolchains\": [\"msvc\"]        legs whose variant builds with one of these");
        builder.AppendLine("  \"legs\": [\"win-arm\", \"gate\"]   these legs, or the legs of these leg sets");
        builder.AppendLine("  \"processors\": [\"arm64\"]       legs built for one of these: the leg's processor,");
        builder.AppendLine("                                which under an emulator is not the host's");
        builder.AppendLine("  \"emulators\": [\"qemu-arm64\"]   legs run under one of these emulators - how to");
        builder.AppendLine("                                scope what the emulating host needs, such as the");
        builder.AppendLine("                                emulator itself, which a native arm64 host does not");
        builder.AppendLine();
        builder.AppendLine("Two legs on one host share what is installed there, and each is told only about");
        builder.AppendLine("the tools it needs: cl scoped to msvc is never missing on a MinGW leg of the same");
        builder.AppendLine("machine. Each is told about a tool as it will find it: a leg whose toolchain names");
        builder.AppendLine("a developer environment, on the PATH that environment sets up for its processor -");
        builder.AppendLine("set up on the leg's host for the look, by the DssHarness there, so cl is found where");
        builder.AppendLine("Visual Studio keeps it - and any other leg on its host's own PATH. An install runs");
        builder.AppendLine("once on a host, whichever leg asked first, and each is then told what it finds. Where");
        builder.AppendLine("the environment could not be looked at or set up, a tool its legs need is unknown,");
        builder.AppendLine("saying why, and nothing is installed for it. A tool no selected leg on a host needs");
        builder.AppendLine("is not looked for there at all. A scope naming nothing declared, or one");
        builder.AppendLine("covering no declared leg, is refused.");
        builder.AppendLine();
        builder.AppendLine("A privileged install takes its credential from that host's own item, on standard");
        builder.AppendLine("input only: it reaches no argument list, no log and no error message. A second run");
        builder.AppendLine("reports 'already current' and changes nothing. An unreachable host is named, and");
        builder.AppendLine("the other legs still go ahead.");
        builder.AppendLine();
        builder.AppendLine("Where a program is found");
        builder.AppendLine();
        builder.AppendLine("A command run over ssh or with wsl.exe reads no login profile, so its PATH is not the");
        builder.AppendLine("one a terminal shows: on macOS it lacks /opt/homebrew/bin. A program is looked for on");
        builder.AppendLine("that PATH first, then in the searched directories - on macOS and Linux:");
        builder.AppendLine();
        builder.AppendLine("  " + string.Join(" ", ToolSearchDirectories.Posix));
        builder.AppendLine();
        builder.AppendLine("and on Windows none, whose installers put a program on the machine PATH. A login");
        builder.AppendLine("shell is not asked instead: a profile that replaces PATH was measured making");
        builder.AppendLine("'command -v' answer wrongly over ssh.");
        builder.AppendLine();
        builder.AppendLine("  \"toolSearchDirectories\": { \"macos\": [\"/opt/local/bin\", \"~/bin\"] }");
        builder.AppendLine();
        builder.AppendLine("replaces the searched directories for a platform, or for 'all', when its list names");
        builder.AppendLine("something that platform can search; naming only another platform's directories, the");
        builder.AppendLine("built-in list stays there, and given empty it is refused. Each entry is '~/' for the");
        builder.AppendLine("home directory of whoever searches, or absolute for its platform: a drive or a share");
        builder.AppendLine("on Windows, a leading '/' elsewhere. Under 'all', an entry only one kind of machine");
        builder.AppendLine("can name is searched where it can be. The harness's own .NET SDK is always looked for");
        builder.AppendLine("in the built-in list, so a repository's list cannot hide it.");
        builder.AppendLine();
        builder.AppendLine("The search runs on the machine that runs the leg, and 'legs' and the leg's own run");
        builder.AppendLine("ask it through one function there. The directory each program was found in, on the");
        builder.AppendLine("PATH or off it, is appended to the PATH of every process the leg starts - even one");
        builder.AppendLine("whose environment sets PATH itself - so the run finds what the survey found, and a");
        builder.AppendLine("build tool's own children, ninja and the compilers cmake starts, are found where it");
        builder.AppendLine("was. Appended: a name the PATH already answers for keeps that answer - save a");
        builder.AppendLine("declared tool whose first copy is older than its minVersion. That tool is found where");
        builder.AppendLine("its first copy that meets it is, and that copy's directory goes ahead of the PATH of");
        builder.AppendLine("every process every leg on that host starts - one whose environment, or developer");
        builder.AppendLine("environment, sets PATH included - every other program in it with it, as a shell");
        builder.AppendLine("Homebrew set up puts /opt/homebrew/bin first. A leg the tool is declared for is turned");
        builder.AppendLine("away where every copy is older, naming each copy, what it said, and - where the tool");
        builder.AppendLine("declares an install there - the install-missing-tools command that would install one;");
        builder.AppendLine("where the copy that meets it is behind an older one in a directory raised for another");
        builder.AppendLine("tool, naming both - only where no order of the raised directories, nor a further copy");
        builder.AppendLine("of a tool in the way, keeps both on copies that meet them; and where no copy could be");
        builder.AppendLine("shown to meet it, as unknown,");
        builder.AppendLine("'skipped-unavailable'. A leg in a developer environment holds the copy that");
        builder.AppendLine("environment's PATH names to it, once set up. install-missing-tools asks the same");
        builder.AppendLine("survey, on the host's own PATH and on the PATH each developer environment its legs");
        builder.AppendLine("start in sets up there; a tool the survey could not establish is unknown rather than");
        builder.AppendLine("missing, and nothing is installed for it.");
        builder.AppendLine();
        builder.AppendLine("A leg goes to the first of its hosts that can take it - the right machine, reached -");
        builder.AppendLine("or to one that ends it sooner, or to the one that holds what the command uses ('help");
        builder.AppendLine("legs'). It is turned away there when that host lacks a program its command will");
        builder.AppendLine("start:");
        builder.AppendLine();
        builder.AppendLine("  build   the project's build program, ninja for a Ninja generator, and the");
        builder.AppendLine("          compilers CC and CXX name");
        builder.AppendLine("  test    those, and the test runner; with --no-build, the runner alone");
        builder.AppendLine("  run     what the runner's steps start, and the build's too on a leg it builds:");
        builder.AppendLine("          where the runner, or a runner its run checks name, requires the build or");
        builder.AppendLine("          runs a step or phase naming {product}, {buildDir} or a compiler on that");
        builder.AppendLine("          leg's system");
        builder.AppendLine("  sync    nothing: a copy starts no program");
        builder.AppendLine("  clean   nothing: removing a directory starts no program");
        builder.AppendLine("  legs    what build and test start");
        builder.AppendLine("  check-mutations");
        builder.AppendLine("          what build starts: each worker, and each arm, is built as the leg builds");
        builder.AppendLine();
        builder.AppendLine("A missing program never moves a leg to another host: that would measure a machine");
        builder.AppendLine("nobody chose. To run a leg elsewhere, name the host in the leg ('ssh' or 'wsl').");
        builder.AppendLine();
        builder.AppendLine("Not every declared tool - a tool one runner needs does not make every other leg on");
        builder.AppendLine("a host without it unrunnable. A program is looked for when it is named by name, or");
        builder.AppendLine("by a path absolute on the leg's platform. CC and CXX are read as CMake reads them");
        builder.AppendLine("where the value alone can say: the whole value when it holds no space, else its");
        builder.AppendLine("first word when that is a name; any other value is left to CMake. The rest is the");
        builder.AppendLine("run's to find: a relative path, read from the directory its phase starts in; and a");
        builder.AppendLine("name with a placeholder in it. A program started under an environment the");
        builder.AppendLine("configuration declares that sets PATH - the build's, the test invocation's, the");
        builder.AppendLine("runner's, a phase's or a step's - is looked for too, so its directory reaches that");
        builder.AppendLine("PATH, and never turns a leg away: that PATH is where it is found when it starts, a");
        builder.AppendLine("directory raised for a minVersion ahead of it. A PATH among a runner's values is not");
        builder.AppendLine("seen before the run; name its directory under toolSearchDirectories instead.");
        builder.AppendLine();
        builder.AppendLine("A leg turned away for a missing program, or for one below its minVersion, is");
        builder.AppendLine($"'skipped-tool-missing', and the run is incomplete, exit {HarnessExit.Incomplete} - or exit {LegsExit.Unavailable} when");
        builder.AppendLine($"no selected leg can run at all, save of check-mutations, which stays {MutationService.NothingRuns}: its {LegsExit.Unavailable}");
        builder.AppendLine("is an arm violated. A leg that is already running when a program will not start");
        builder.AppendLine("has 'failed', naming the program and the reason the system gave: no survey could");
        builder.AppendLine("have required it - a file the build was to make, a binary for another processor.");
        builder.AppendLine("Neither is 'poisoned', which is kept for a defect in this tool.");
        builder.AppendLine();
        builder.AppendLine($"A project's packages. '{ToolPackage.Command} {Packages.PackageLook.CommandName} --dry-run' says of each project whether the");
        builder.AppendLine("packages it needs stand on this machine, and changes nothing: done; due, with why");
        builder.AppendLine("and the command that installs them; or cannot be done, with what is in the way. A");
        builder.AppendLine("project is each lock file of npm, pnpm and Yarn 2 and later that git lists beside a");
        builder.AppendLine("package.json, and each .NET project config.json declares. What makes one due is its");
        builder.AppendLine("lock file, what its package.json files say an install goes by - never a script - its");
        builder.AppendLine("manager's settings, the manager's version or Node's, and a part of an install that");
        builder.AppendLine($"has gone. It exits {HarnessExit.ToolMissing} where a manager is not here and {HarnessExit.Refused} where the project's own files");
        builder.AppendLine("are in the way, by the first such project.");

        return builder.ToString();
    }
}
