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
using DssHarness.Core.Waiting;
using DssHarness.Core.Worktrees;

namespace DssHarness.Core.Help;

public static partial class HelpTopics
{
    private static string RenderLegs()
    {
        var builder = new StringBuilder();

        builder.AppendLine("Legs and hosts");
        builder.AppendLine();
        builder.AppendLine("A leg says what it needs, never where it runs:");
        builder.AppendLine($"  os          {string.Join(", ", PlatformNames.OperatingSystems)}");
        builder.AppendLine($"  processor   {string.Join(", ", PlatformNames.Processors)}");
        builder.AppendLine("  emulator    optional: the emulator it runs through on a host with another");
        builder.AppendLine("              processor; a leg naming one never runs natively, and a leg naming");
        builder.AppendLine("              none runs only natively");
        builder.AppendLine();
        builder.AppendLine("A toolchain declares the platforms it exists on, and a leg naming one absent from");
        builder.AppendLine("its own operating system is refused when config.json is read - not skipped later as");
        builder.AppendLine("a missing compiler. Nothing about that needs measuring: a leg says which system it");
        builder.AppendLine("needs, and it only ever runs on a host that provides it.");
        builder.AppendLine();
        builder.AppendLine("A toolchain CMake builds with also names its compiler - CC or CXX under env,");
        builder.AppendLine("CMAKE_C_COMPILER, CMAKE_CXX_COMPILER or CMAKE_TOOLCHAIN_FILE under cacheVars, or the");
        builder.AppendLine("compilerId below - and one naming none is refused the same way: CMake would take");
        builder.AppendLine("whatever compiler it found first. One only .NET or Dart builds with names none. A");
        builder.AppendLine("build directory is then held to the compiler it was configured with by the file that");
        builder.AppendLine("compiler starts on the build's own PATH, and by its name only where that PATH holds");
        builder.AppendLine("no such program, so a second gcc earlier on the PATH is refused rather than mixed");
        builder.AppendLine("into the objects of the first.");
        builder.AppendLine();

        var ownCompiler = string.Join(", ", Build.BuildAdapters.All.Where(adapter => adapter.PicksItsOwnCompiler).Select(adapter => adapter.Type));

        builder.AppendLine($"A leg of a project whose build picks its own compiler ({ownCompiler}) needs no");
        builder.AppendLine("toolchain: naming none, and its project none for its system, it builds as its");
        builder.AppendLine("project type - in build/<processor>-dotnet-<config> for .NET - which is what init");
        builder.AppendLine("writes for one. A leg of any other naming none cannot be built, and says so.");
        builder.AppendLine();
        builder.AppendLine("A build is read of CMake 3.28 or later, Ubuntu 24.04's: one an older CMake configured");
        builder.AppendLine("fails, saying so. Every configure is asked which compilers it resolved - its file API's");
        builder.AppendLine("toolchains-v1 answer - and each leg's line names");
        builder.AppendLine("them, 'compiler: MSVC 19.51.36231 (C, CXX)', whatever its verdict, and as compilers in");
        builder.AppendLine("--json. A toolchain may hold them to what it means:");
        builder.AppendLine();
        builder.AppendLine("  \"compilerId\": { \"C\": \"MSVC\", \"CXX\": \"MSVC\" }   CMake's own ids, by language");
        builder.AppendLine();
        builder.AppendLine("A build CMake configured with another compiler fails before anything is built with");
        builder.AppendLine("it; one CMake identified no compiler for is unwitnessed, saying why. A language only a");
        builder.AppendLine("subproject enables - C, where a C++ project fetches googletest - comes with no id in");
        builder.AppendLine("CMake's answer, and is identified from CMake's own record of it, the one enabling it");
        builder.AppendLine("loaded: CMakeFiles/<version>/CMake<language>Compiler.cmake - where the record names");
        builder.AppendLine("the compiler the answer names and no configure has failed since that answer - which");
        builder.AppendLine("the error index CMake 4 writes in an answer's place says - since a configure that");
        builder.AppendLine("identified the compiler again and then failed leaves a record of one nothing built with.");
        builder.AppendLine("Never by when either was written, which a clock that steps gets wrong; before CMake 4 a");
        builder.AppendLine("failed configure leaves nothing of itself, and the record is read as it names it.");
        builder.AppendLine("test --no-build holds the directory it tests to it the same way. A configure that");
        builder.AppendLine("fails names no compiler, never the one an earlier configure resolved.");
        builder.AppendLine();
        builder.AppendLine("A toolchain may name the developer environment its legs start in, declared once");
        builder.AppendLine("under developerEnvironments:");
        builder.AppendLine();
        builder.AppendLine("  \"developerEnvironments\": { \"visualStudio\": { \"kind\": \"visualStudio\" } }");
        builder.AppendLine("  \"toolchains\": { \"msvc\": { ..., \"developerEnvironment\": \"visualStudio\" } }");
        builder.AppendLine();
        builder.AppendLine("Every host a leg might land on is asked whether it can set it up - for Visual");
        builder.AppendLine("Studio, whether its installer's vswhere names an instance with requiresComponent,");
        builder.AppendLine("the C++ build tools by default - and a host without one turns the leg away as a");
        builder.AppendLine("tool missing, saying why; one that could not look, as unavailable. On the host that");
        builder.AppendLine("runs the leg, the instance its survey found has its vcvarsall.bat run for the leg's");
        builder.AppendLine("processor, cross-compiling where the host's differs, and what it set - cl, link and");
        builder.AppendLine("the Windows SDK on PATH, INCLUDE, LIB - is what every process of the leg starts");
        builder.AppendLine("with, so cl builds from a plain shell. One that fails, reports an [ERROR, or sets up");
        builder.AppendLine("another processor fails the leg before anything of it starts. The programs the leg");
        builder.AppendLine("starts are then looked for on the PATH it set up, and one missing there skips the");
        builder.AppendLine("leg as a tool missing, named, before anything of it starts. Each leg's line names it:");
        builder.AppendLine("'developer environment: visualStudio (Visual Studio 18.0.11205.157, MSVC 14.50.35717,");
        builder.AppendLine("amd64)', and developerEnvironment in --json. A sync starts nothing there, and needs none.");
        builder.AppendLine();
        builder.AppendLine("toolsVersion, optional, holds an environment's legs to one MSVC toolset, named as");
        builder.AppendLine(@"VC\Tools\MSVC names its toolsets: by two numbers, for the newest of that line, or");
        builder.AppendLine("by all three, for that one - for a compiler such as a CUDA toolkit's nvcc, which");
        builder.AppendLine("refuses an MSVC newer than it knows. Left out, vcvarsall.bat sets up the instance's");
        builder.AppendLine("default toolset. Only its form is checked when the file is read: no toolset is built");
        builder.AppendLine("into this tool. The survey then takes the newest instance holding a toolset it names,");
        builder.AppendLine("with the newest of those, and a host with none turns the leg away as a tool missing,");
        builder.AppendLine("naming what each instance holds. vcvarsall.bat is run with -vcvars_ver= and that");
        builder.AppendLine("toolset, and one that sets up another fails the leg; the leg's line names the MSVC");
        builder.AppendLine("set up. Two environments of one kind keep two toolsets apart on one machine:");
        builder.AppendLine();
        builder.AppendLine("  \"developerEnvironments\": { \"visualStudio\": { \"kind\": \"visualStudio\" },");
        builder.AppendLine("    \"cuda\": { \"kind\": \"visualStudio\", \"toolsVersion\": \"14.44\" } }");
        builder.AppendLine();
        builder.AppendLine("Selected legs run at once and the command waits for all of them, reporting each");
        builder.AppendLine("live. Legs are chunked by the PHYSICAL machine they run on: this machine and every");
        builder.AppendLine("WSL distribution are one machine, because a distribution runs on it, and each ssh");
        builder.AppendLine("host is its own. defaults.maxParallelLegs caps how many run at once on any one");
        builder.AppendLine("machine, so a busy laptop is not asked for more than it has while the remote hosts");
        builder.AppendLine("sit idle; defaults.maxParallelLegsTotal caps the whole fleet on top of that, for");
        builder.AppendLine("what it shares even when its machines do not - a license server, a network share.");
        builder.AppendLine("Both are counted by one command; where a machine declares admission, its heavy legs");
        builder.AppendLine("take its slots, and claim its room, across every command this user runs there");
        builder.AppendLine("('help admission').");
        builder.AppendLine("Every line says which leg it came from, and a child's own output under --verbose");
        builder.AppendLine("is tagged '<leg>/<phase>:', so several hosts building at once stay readable.");
        builder.AppendLine();
        builder.AppendLine("Hosts are this machine, the WSL distributions under hosts.wsl and the ssh hosts");
        builder.AppendLine("under hosts.ssh. Before anything runs, hosts are measured, never assumed: their");
        builder.AppendLine("operating system, their processor, and whether each emulator the legs use works");
        builder.AppendLine("there. This machine is measured first, and other hosts only for the legs it cannot");
        builder.AppendLine("take or would keep waiting. The first host that can take a leg is - its operating system, its");
        builder.AppendLine("processor, and its emulator where it names one: this machine, then the WSL");
        builder.AppendLine("distributions, for a Linux leg only, then the ssh hosts, each in the order the");
        builder.AppendLine("configuration declares them - and is turned away there when that host lacks a");
        builder.AppendLine("program its command starts. A leg that sets \"wsl\" or \"ssh\" runs on that host and");
        builder.AppendLine("nowhere else.");
        builder.AppendLine();
        AppendWrapped(
            builder,
            "A leg that names no host and builds or tests goes where it ends first. Where the first host that can take it would "
            + "keep it waiting for a slot ('help admission'), the others that can take it are measured too, and each is weighed: the heavy "
            + "legs that hold and wait for its slots, by what each is expected to take, and how long this leg took there before, a build "
            + "from nothing apart from one over a build that is there. It leaves the first host only for one that ends it sooner, and "
            + "its line says so with every host's estimate (placed in --json). They are estimates: a time from another host is said "
            + "as a guess, and the leg's next run there corrects it; where nothing says how long it takes it stays; a wait for memory is not counted, "
            + "since nothing says how long one lasts. --in-place and --local-copy keep it on this machine, and so does a sweep, which admits each arm by itself.");
        builder.AppendLine();
        AppendWrapped(
            builder,
            "A command that uses what an earlier one left goes to the host that holds it, and to no other: test --no-build and clean to the "
            + "newest build of the leg, --use-staged and sync --pull to the copy last made of its tree. Where that host does not answer or cannot take "
            + "the leg, the leg is refused, naming it, why, and the command that builds or copies it elsewhere: an older build is never "
            + "tested in its place. A clean is refused until that host takes the leg, and passes over one declared no more. A plain sync refreshes that host's copy where it can. This machine remembers it, for every "
            + "command it runs, in small files beside its dispatch queue's records.");
        builder.AppendLine();
        builder.AppendLine("Where a leg works");
        builder.AppendLine();
        builder.AppendLine("A leg a host runs works in that host's copy of its tree, whatever anything else");
        builder.AppendLine("says. A leg this machine runs itself works where the first of these says anything:");
        builder.AppendLine("--local-copy or --in-place on the command, for that run (build, test, run); a");
        builder.AppendLine("runner's writesTree, which is in place ('help runners'); the leg's own localCopy,");
        builder.AppendLine("true or false; defaults.localCopy, a default for every leg of the repository; and,");
        builder.AppendLine("where none says, its tree itself. A runner that writes the tree refuses");
        builder.AppendLine("--local-copy, and a run check whose runner writes it is refused wherever the leg it");
        builder.AppendLine("checks would work in a copy. A copy is kept in the tree's own");
        builder.AppendLine($"{HarnessLayout.LegsDirectoryName} slot, <tree>/.legs/<key>, one per tree and variant, made");
        builder.AppendLine("from the run's one reading of the tree and kept warm between runs: a write the tree");
        builder.AppendLine("receives while the leg runs - a fold, a commit, an edit - ends nothing of the leg's,");
        builder.AppendLine("and the leg ends on the tree its run read. The first build in a copy starts cold, and");
        builder.AppendLine("files git ignores are not in it. A build made in the tree is not the copy's:");
        builder.AppendLine("--no-build tests what is built in the copy, and --use-staged runs it on its copy as");
        builder.AppendLine("the last sync left it. A tree where git does not ignore what a copy would make in");
        builder.AppendLine($".legs refuses the run ({HarnessExit.Refused}), naming init, with nothing made.");
        builder.AppendLine();
        builder.AppendLine($"  {ToolPackage.Command} legs                          every declared leg");
        builder.AppendLine($"  {ToolPackage.Command} legs --legs a,b gate          legs a and b, and the legs of set gate");
        builder.AppendLine($"  {ToolPackage.Command} host-exec --ssh vps -- verify-git");
        builder.AppendLine($"  {ToolPackage.Command} host-exec --wsl -- list-worktree");
        builder.AppendLine();
        builder.AppendLine("Every cmake build also has its dependency records read, with 'ninja -t deps'.");
        builder.AppendLine("An object that recorded no header dependencies is never rebuilt when a header it");
        builder.AppendLine("includes changes, so the next build links yesterday's object and reports success.");
        builder.AppendLine("Only an object built under deps = msvc can record none legitimately: cl reports");
        builder.AppendLine("headers, never the source, and ninja drops the ones under 'program files' or");
        builder.AppendLine("'microsoft visual studio' as the system's, and a unit built from a precompiled");
        builder.AppendLine("header under /Yu never reports a header the precompiled header holds and guards.");
        builder.AppendLine("Such a zero is excused only where ninja rebuilds the object all the same for every");
        builder.AppendLine("header it surely includes - what its command force-includes with /FI, and what its");
        builder.AppendLine("source and those headers include by a quoted include beside them that ninja keeps,");
        builder.AppendLine("outside every comment, in no #if block its language may not compile: through its");
        builder.AppendLine("build line's inputs, and what built them recorded, as a unit built from a");
        builder.AppendLine("precompiled header is through the object compiling it. Another object's record");
        builder.AppendLine("never excuses it: an older build, or a compiler cache, may have written that one.");
        builder.AppendLine("No compiler records what an assembler's source, a .s or a .S, takes in by .include,");
        builder.AppendLine(".incbin or a macro. Where one may, its assembler, gcc's or clang's, is asked which");
        builder.AppendLine("files it reads; once one of them holds something else, the next build removes the");
        builder.AppendLine("object, so that ninja makes it and all that is made of it again, and says so with the");
        builder.AppendLine("line that has ninja see to it by itself:");
        builder.AppendLine("  set_source_files_properties(a.s PROPERTIES OBJECT_DEPENDS ${CMAKE_SOURCE_DIR}/a.inc)");
        builder.AppendLine("The affected tests know those files too. The leg fails only where the assembler does");
        builder.AppendLine("not say what it reads, or the build writes such a file after the object, each time.");
        builder.AppendLine("How each object is built is read as ninja reads it, across the files build.ninja");
        builder.AppendLine("includes - CMake keeps its rules in CMakeFiles/rules.ninja - with its escapes");
        builder.AppendLine("undone and its variables evaluated, so its command is the one cl was given.");
        builder.AppendLine("A build whose records cannot be read is 'unmeasured' rather than passed, because a");
        builder.AppendLine("check that did not run has established nothing. A build directory that is not");
        builder.AppendLine("ninja's is skipped and says so.");
        builder.AppendLine();
        AppendFailedUnits(builder);
        builder.AppendLine();
        AppendRedTests(builder);
        builder.AppendLine();
        builder.AppendLine("A leg no host can run is a warning that names it and says why; the other legs");
        builder.AppendLine("still go ahead. The check fails when a leg named with --legs cannot run, or when");
        builder.AppendLine("no selected leg can - and, with exit 70, when whether a leg can run was never");
        builder.AppendLine("established, through a defect in this tool, named or not. --legs given without a");
        builder.AppendLine("name is refused, not taken for every leg.");
        builder.AppendLine();
        builder.AppendLine("A WSL distribution is available when this machine runs Windows, wsl.exe exists,");
        builder.AppendLine("and a program starts in the distribution; --wsl with no name is WSL's default.");
        builder.AppendLine("An ssh host is available when .harness-config/sshItems/<name>/ holds its connection");
        builder.AppendLine("data, named under sshItems and keyed the same way by hosts.ssh, ssh connects in batch");
        builder.AppendLine("mode, so without ever waiting at a prompt, and DssHarness runs there. An .env other");
        builder.AppendLine("users can change is refused, since whoever can change it can send the harness");
        builder.AppendLine("elsewhere, and a key they can read, ssh ignores; both are checked before connecting.");
        builder.AppendLine($"Run '{ToolPackage.Command} help secrets' for the layout.");
        builder.AppendLine();
        builder.AppendLine("The ssh that runs is the first on the PATH. It is asked first what it would do, with");
        builder.AppendLine("ssh -G, and the name it would look up - the address declared, or a HostName its own");
        builder.AppendLine("configuration gives it - is looked up here, retrying; a name that does not resolve is");
        builder.AppendLine("refused before ssh starts. Every call the run makes is then given the address it");
        builder.AppendLine("resolved to as ssh's HostName, with the host's key still checked under the name, not");
        builder.AppendLine("the address. Each still goes to the address declared, so every Host block written for");
        builder.AppendLine("it applies. So a name that answers only now and then - a Mac in a dark wake - or an");
        builder.AppendLine("ssh that looks names up by other means - Git for Windows' own resolves no mDNS .local");
        builder.AppendLine("name - fails no run part way while that address keeps answering. Nothing is pinned");
        builder.AppendLine("where ssh reaches the host through a ProxyJump or a ProxyCommand, which do their own");
        builder.AppendLine("lookup, or where the address would change anything else ssh does; and an address that");
        builder.AppendLine("stops taking the connection, or shows a key the name is not known by, is dropped, and");
        builder.AppendLine("ssh looks the name up itself. For a host whose name is looked up here, no reason,");
        builder.AppendLine("relayed line or document names an address the name resolved to: wherever ssh, or a");
        builder.AppendLine("program there, names one as a word, it reads as the address declared. The name is");
        builder.AppendLine("looked up again, afresh, before every call that lets ssh look it up itself - one");
        builder.AppendLine("never pinned, though not through a ProxyJump or a ProxyCommand, or once its pin is");
        builder.AppendLine("dropped - so an address it has moved to is withheld too, wherever this machine's own");
        builder.AppendLine("lookup finds it as well.");
        builder.AppendLine();
        builder.AppendLine("A host that sleeps between commands can be given hosts.ssh.<name>.wakeWaitSeconds.");
        builder.AppendLine($"Its name is then looked up again, and a connection nothing took or that timed out");
        builder.AppendLine($"tried again, every {SshWakeWindow.DefaultPollDelay.TotalSeconds:0} seconds until that many seconds have passed, before its");
        builder.AppendLine("legs are skipped; a key or a login the host refuses is never waited on. Reached,");
        builder.AppendLine("its report says how long it took to wake; not reached, its reason names the window,");
        builder.AppendLine("and for as long again as the window lasts the command is refused it at once rather");
        builder.AppendLine("than waiting again. A name its DNS server says does not exist ends the lookups at");
        builder.AppendLine("once, window or none; no answer of this tool's own is kept, the system's resolver");
        builder.AppendLine("keeping what its answers allow. Left at 0, a name that brought no answer is looked");
        builder.AppendLine("up once more, and never waited for. Never for a host that is simply off, which");
        builder.AppendLine("would then cost the window on every command. The window is kept again by each");
        builder.AppendLine("request of a sync, and by each try made of an ssh host lost under a leg's work (below).");
        builder.AppendLine();
        builder.AppendLine("Every WSL distribution and ssh host runs DssHarness itself, installed as a global");
        builder.AppendLine($".NET tool from nuget.org, so it needs the .NET {ToolPackage.MinimumSdkMajor} SDK. It must be this machine's build:");
        builder.AppendLine("a host that is behind is installed or updated to this version, never downgraded,");
        builder.AppendLine($"and a host that is ahead stops everything ({HarnessExit.Refused}) until this machine is updated. The");
        builder.AppendLine("version and a hash of the tool's own assembly are both compared, because a build");
        builder.AppendLine("from source reports the same version as the published package. An install or update");
        builder.AppendLine("is said with whether the host then answered as this build ('updated DssHarness A to B,");
        builder.AppendLine("and it answers as B'), and what stopped it answering after one is said as coming after");
        builder.AppendLine("it ('updated DssHarness A to B, then the host could not be reached: ...').");
        builder.AppendLine("A host where DssHarness is at work is not updated, each one named by its process and");
        builder.AppendLine("command; one that only keeps the host awake between commands (holdAwakeSeconds) is");
        builder.AppendLine("ended first, whatever version left it, and waited for.");
        builder.AppendLine();
        AppendWrapped(
            builder,
            $"A build of {ToolPackage.Id} that is not from nuget.org - one you packed, a beta, or one of another feed, told by its package "
            + "holding no signature of nuget.org's - is copied to the host over the connection, checked there by its SHA-256, and "
            + $"installed from that copy alone in '~/{string.Join('/', OwnBuildPlace.Directories)}/', a folder for each build and each machine that hands it over. The {ToolPackage.Id} installed on the "
            + "host is neither read nor changed by that, and one newer than this build stops nothing. The host needs no network for it, and the "
            + $".NET {ToolPackage.MinimumSdkMajor} SDK all the same. The {OwnBuildPlace.Kept} builds a machine handed over last stay there, and any a command of that machine still uses, or a run that may be taken up used last, or a process there runs from; the next one handed over takes that machine's others away. A build "
            + "installed from no package, as one run from its build directory, is given to no host: pack it, and install it from the "
            + "folder it was packed to (dotnet tool install --tool-path <directory> --source <folder>).");
        builder.AppendLine();
        AppendWrapped(
            builder,
            $"A build handed to a host keeps its records there in '{OwnBuildPlace.RecordsDirectory}/' of its own folder, whatever {UserState.Variable} names, and they go with the "
            + "folder: the heavy legs let start and what they took, the set-ups held, what its launches write in git directories. So nothing it writes stops the "
            + $"{ToolPackage.Id} installed there, which refuses a record it cannot read. The cost is that the two do not count each other's heavy legs: while both "
            + "run on that host, together they can take more slots and more memory than its rule allows, so do not run legs with both at once where that matters. They still "
            + "share the machine's settings file, the holds on the host's copies, by which one waits for the other's leg in the same copy, and the journal of held runs.");
        builder.AppendLine();
        AppendWrapped(
            builder,
            $"A leg whose host's {ToolPackage.Id} ends with exit {LegExit.InputsMoved} or {HarnessExit.FileFailed} and no line for it - the "
            + "machine's failure there before the leg had its line: a file of its copy that could not be read, written or removed, "
            + $"a child whose output could be read no more, a file its {ToolPackage.Id} met that the disk or the system refused - is "
            + "unmeasured, its line naming the host, the code and what the host said; its check there before admission is read "
            + "the same way. "
            + $"A leg whose host's {ToolPackage.Id} fails as a defect (exit {HarnessExit.InternalError}) with no line for it is poisoned - the "
            + "harness failing, never a host that could not be reached - its line naming the host, the code and what the host "
            + "said. Where it failed so before anything ran there - no run named, no note written, and no ledger, or one with no "
            + "line, no run and no set-up left running - the leg is started there again, which is safe since nothing ran: a "
            + "runtime or a tool replaced there while it started fails that way once. It is started again for each cause not "
            + "met before - the code and what the failure line said - after a pause that begins at "
            + $"{LedgerReport.FormatDuration(Waits.LooksAgainEvery)} and doubles, to {Waits.SaidEvery.TotalMinutes.ToString(CultureInfo.InvariantCulture)} "
            + "minutes at most, each pause said as it begins; a start that fails of a cause met before ends the starts. "
            + "A start that then answers is the leg's line, which says what each failed start said ('retried once: ...', and "
            + "retried in --json); one that fails of a cause met before is poisoned, saying it was retried; and one that ends with "
            + "no line for the leg says it in what ends it. Once anything ran there, the leg is never started again. A WSL "
            + "distribution asked to check a heavy leg before this machine takes its slot is asked once more alike - a check "
            + "runs nothing - and one that fails of a cause met before is the leg's poisoned line, with no slot waited for; what "
            + "its failed starts said is said on whatever line the leg then reaches, before what its run's own starts said. "
            + "A defect the host's command met in its own end, once the leg had its line, leaves the leg its verdict - poisoned "
            + $"among them, whose exit {HarnessExit.InternalError} is the same - and is said on its line after its own words as "
            + $"'<host>: <defect>', as its --json document says each, in {Application.CommandSession.MetAtItsEnd}.");
        builder.AppendLine();
        AppendWrapped(
            builder,
            "An ssh host lost under a leg's work - the connection ended, or ssh or the machine went, with no word from the host "
            + $"of how the work finished - is tried again {HostOutages.Chained(LedgerReport.FormatDuration)}, each wait said as it "
            + "begins, as a warning naming the legs that wait: the leg's run there - a build "
            + "and its tests, a clean, a sweep - its check before this machine takes its slot, the sync of its copy and of the "
            + "copy its own copy is kept in, and the read of a log brought back; and so is what a host is asked before any leg's work "
            + "there - which shell answers, where its programs are, what its DssHarness says - asked again from its start, the wait naming the "
            + "host, and hosts lost at once waiting beside each other. A host that never answers at first is not: only its "
            + $"wakeWaitSeconds waits for it. Nor is one lost while {ToolPackage.Id} was being installed or updated there, which may go on "
            + "there still: it is lost for the command. A run is taken up where it was - reattached "
            + "where it went on, its result read where it ended meanwhile, started again from its start where nothing of it "
            + "runs - each said, and a try that found it going on or ended and handed on lines of it, or its end, starts the "
            + "waits over, so a connection that comes and goes is followed for as long as the run lasts; one that handed on "
            + "nothing, or started the run again, waits the next wait, so a host that finds the run and cannot relay it spends "
            + $"the tries. A run is started again at most {ReportText.Times(HostOutages.Schedule.Count)} in a stage, counted for the whole stage "
            + "whatever the waits did: found gone once more, the leg is unavailable, the try recorded as gone-again. A piece of a file a sync or "
            + "a log's read carries, or a file a sync carries whole, that arrives otherwise than it was sent - its bytes hashing otherwise, cut "
            + "short, out of its turn, or reading back otherwise where they landed - is the "
            + "connection's alike, never the leg's failure: over a WSL distribution the leg is unavailable at once. A sync, or a log's read, is made again whole once the request "
            + "lost before it has ended on the host. A run found gone after its host restarted under it has the leg's build "
            + "directory cleared before it starts again, said, since an object its build was cut short writing may look newer "
            + "than its source; one gone on the same boot keeps it, as a stopped build does. A restart is told on every system "
            + "alike, by the boot it names: Linux's boot id, macOS's boot session, Windows' boot count. A build or a test that "
            + "failed, crashed or aborted on its own is a result, and is never tried again; nor is the host's own "
            + $"{ToolPackage.Id} failing as a defect with no report - the runtime saying an exception ended it after the agent's "
            + "own started line, whatever the code, or, where the program there gave a code of its own (over ssh none above 128), "
            + $"anywhere, or exit {HarnessExit.InternalError} - which is said "
            + "at once, in its words; nor host-exec, nor work in a WSL "
            + "distribution. A later try that meets an end no waiting changes - that defect, ssh refusing the host's key or "
            + "the host its login, the host's agent ending before it served the work - ends the leg as that end always did, "
            + "recorded as final with what ended it, never counted as a time the host was lost. A command stopped while a leg waits to try its host again ends the wait at once, with no try after "
            + "it, the stop the leg's last try; its run there stays held until its hold ends, or until this machine next asks "
            + "that host a run of the same leg in the same copy, or one into the same room (below). Lost on every try, the leg is "
            + $"skipped-unavailable, every try said, and the run exits {HarnessExit.Incomplete} where nothing failed, though no other leg ran. Each try is on "
            + "the leg's line - 'lost the host twice (sync started-again, run reattached), its tries in ...' - beneath it "
            + "in --json, as outages: its stage ("
            + Names.All(HostOutageWords.StageWords)
            + "), its try, the wait before it (waitedSeconds), how it lost the host, or what ended the work where it came to final "
            + "(cause) and what it came to ("
            + Names.All(HostOutageWords.CameWords)
            + ") - and in the run's records as it is made, one line of JSON to a try, in "
            + $"<run>/<leg>/{LegRecords.OutagesFile}, which the run's closing lines ('outages of <leg>: ...') and --json "
            + "(outageRecords) name on every exit, for a leg stopped with no line too - as does the run's own record, "
            + $"{RunLog.FileName}, as its legs run, from each leg's first try kept, and every ledger read back as the run saved it.");
        builder.AppendLine();

        // The hold, from the settings and the schedule it is worked out from, so no sentence here can say another.
        var defaults = new SshHostConfig { RepositoryPath = string.Empty };
        var held = HostOutages.HoldSeconds(new HostConnection
        {
            Host = HostId.Ssh("host"),
            ConnectTimeoutSeconds = defaults.ConnectTimeoutSeconds,
            KeepAliveSeconds = defaults.KeepAliveSeconds,
            WakeWaitSeconds = defaults.WakeWaitSeconds,
        });

        AppendWrapped(
            builder,
            "A leg's run on an ssh host - a build and its tests, a clean, a sweep, and its check before this machine's slot - "
            + "is served there by a keeper of its own, apart from the connection it was asked over, so a connection lost while "
            + $"it works ends nothing of it: the host holds it for {held.ToString(CultureInfo.InvariantCulture)} seconds with the "
            + "defaults, and stops it as any run whose machine has gone only once no machine has come back for it within that "
            + "time. The hold is this machine's to work out, from the host's own settings, so that it outlasts every try: two "
            + "keep-alives (keepAliveSeconds), for this machine may notice the loss that much after the host; the "
            + $"{HostOutages.Schedule.Sum(wait => wait.TotalSeconds).ToString(CultureInfo.InvariantCulture)} seconds the waits "
            + $"between tries add up to; and for each of the {HostOutages.Schedule.Count} tries the wake window (wakeWaitSeconds) "
            + $"and {HostOutages.ConnectsPerTry} connect timeouts (connectTimeoutSeconds) - a pinned address, the name once its "
            + "pin is dropped, and the name's own lookup. A command interrupted or stopped here stops the run at once all the "
            + "same: the stop is written to the run, then its input is ended, so the host's agent ends whether or not the host "
            + "answers - nothing here waits for the run's end, no try follows, and the host forgets the run once its hold has "
            + "passed. A run whose dispatcher was killed is held, and "
            + "stopped at once, said, before the next run this machine asks that host starts: one of the same leg in the same "
            + "copy, or one into the same room - the filesystem the leg's build fills there; one that has ended meanwhile is "
            + "passed over, and one whose stop the host cannot write ends the connection, the next try asking again. A held "
            + "run names the process that "
            + "asked it, and the host's survey names the runs it holds, so this machine names to the host those a process of "
            + "its own left as it ended, never another machine's; one left after a command's survey is named by the next "
            + "command's. Each agent that "
            + "relays the run says first that it serves it, then how it found it, and relays each stream from the line this "
            + "machine last read, each of the run's lines framed by its length and the agent's name, so ssh's own words, which "
            + "travel beside the run's errors, are never taken for one, and each line reaches this machine once; this machine "
            + "acknowledges the run's end once it has "
            + "read both streams to it, and the host then forgets it. A Windows host's ssh server may end the keeper with its "
            + "connection, so a run there may be found gone and started again from its start rather than taken up. A keeper that "
            + "ends with no result while its run is relayed - killed, or stopped by the host - ends that connection there and "
            + "then, so the next try finds the run gone and starts it again; a run whose keeper wrote its result is read, after "
            + "the host restarted too, and never run again; and a keeper's own defect, recorded where its journal can still take "
            + "it, or an end it recorded that the host cannot read, is said as the run's end, never started again - one met once "
            + "the run wrote its result is said after that result, which is read, whether this machine relayed the run then or "
            + "takes it up later; a defect its journal cannot take is recorded nowhere, so a run that wrote its result is read as "
            + "that result, and any other is found gone and started again; a keeper whose record the "
            + "host cannot read is never taken for "
            + "one that ended, nor a run whose output it cannot read for one that ended with no result, so the connection ends "
            + "and the next try finds how the run stands; nor is an earlier run whose "
            + "keeper's record or request the host cannot read taken for one that is not there: the host reads each field that "
            + "decides it alone, so one another build wrote is judged as any other, and only a new run that a field it cannot "
            + "read even so may concern is not started beside it, the connection ending with which run, why and where its "
            + "journal is - which may be removed once nothing of that run runs - and the next try asks again. A run's journal "
            + "the host cannot remove - a file of it held elsewhere - is kept and said, with where it is and why, and the host "
            + "removes it later, once nothing of that run runs: it never fails what the host was doing. A run's journal is "
            + "seen there whole or not at all: made under another name and moved into place with what names its run, so a try "
            + "that comes meanwhile never finds the run gone while it may yet start; one the host cannot make ends the "
            + "connection, the next try asking again. A keeper the host's journal cannot take up - its record or its streams "
            + "refused, or its journal removed once it read the run's request, which nothing makes again - ends as the host's file "
            + "failure (exit 15); one whose journal was removed before it read that request finds no run kept there and ends so "
            + "(exit 10); and one whose streams fail as it serves the run ends in its own; none is its own defect, nor recorded, so "
            + "the next try finds "
            + "the run gone and starts it again - unless it then meets a defect as it ends, recorded as the run's end where its "
            + "journal can still take it, which is never started again - where it cannot, nothing is recorded, and the run is "
            + "found gone and started again. A keeper whose journal refuses the record of its run's stop records its own defect in that "
            + "record's place, where the journal takes that, so the run is said as that defect, never started again. A keeper that ends with no "
            + "report while the agent that started it relays it is said by that agent with how it ended - its exit code and the "
            + "last line it said, read off its own standard error, a failure its work raised said there last, in the code that "
            + "failure comes to - so the try is recorded with that cause, in outages.jsonl and "
            + "the ledger, and the leg's reason names it once the tries are spent. A keeper the host's agent "
            + "started that has not recorded itself yet is untold: a new run of its leg in its copy is not started beside it, nor "
            + "is its run found gone - the try ends as the host's, and is tried again - until it has recorded itself, or the agent "
            + "that started it has ended and nobody has written to the run's journal for its hold.");
        builder.AppendLine();
        AppendWrapped(
            builder,
            $"This machine's own {ToolPackage.Id} is updated through '{ToolPackage.Command} {ToolUpdateService.CommandName}', never by a "
            + $"'dotnet tool update' typed beside running commands: an update beside a running {ToolPackage.Id} fails on Windows after "
            + "taking the tool away for ten seconds, and takes its files from under it elsewhere, and whatever anybody types "
            + $"meanwhile finds no tool (127, from the shell). {ToolUpdateService.CommandName} moves the installation up to the "
            + $"newest release nuget.org lists, from nuget.org alone, only while no other {ToolPackage.Id} process runs on the machine: "
            + $"with one running it changes nothing and names each by its process and command ({HarnessExit.Refused}), and with "
            + $"{ToolUpdateService.WaitOption} it waits for them to end, saying who it waits for as it starts and every "
            + $"{ToolUpdateService.SaidAgainEvery.TotalMinutes.ToString(CultureInfo.InvariantCulture)} minutes - but for a wait asked from inside "
            + $"a running {ToolPackage.Id}, which would never end and is refused, as is one where the process table names no "
            + "process's parent. The process that only keeps this machine awake between commands (holdAwakeSeconds) keeps no "
            + "update: once nothing else runs its hold is ended and its process waited for. Two updates of one place never change it together: the change holds a machine-wide lock on the "
            + "directory the tool is kept in, and an update that finds it held - two run beside the installed tool are each the program "
            + $"dotnet, and neither counts the other - changes nothing and is refused ({HarnessExit.Refused}), with "
            + $"{ToolUpdateService.WaitOption} or without, since it read the machine before the other changed it. "
            + "Once the update has begun this command does not stop it, interrupted or not, and reads back what it left: "
            + "it says the update done only once the tool is listed as that release, and a failure with what dotnet said and what "
            + $"is listed since, or why that is not known ({HarnessExit.CommandFailed}). dotnet is waited for to its end, however long "
            + $"it takes, and said every {Waits.SaidEvery.TotalMinutes.ToString(CultureInfo.InvariantCulture)} minutes while it lasts. Where "
            + "nuget.org does not say which release is the newest it says why - no route to it, a refusal, an answer it cannot read - "
            + "and changes nothing, "
            + "unless the copy asking is itself a release newer than the installed one, which it then moves to, saying so. A tool "
            + $"installed with dotnet's --tool-path is named with {ToolUpdateService.ToolPathOption}.");
        builder.AppendLine();
        AppendWrapped(
            builder,
            $"{ToolPackage.Id} runs on .NET {ToolPackage.MinimumSdkMajor}, and is installed and updated by its SDK or a newer one. The first dotnet "
            + "that has one makes the update - on the PATH, then in each directory an installer puts one - run in the home directory, so "
            + "no repository's global.json chooses it; with none new enough the update is refused, naming the SDKs there are "
            + $"({HarnessExit.ToolMissing}). Before the installed tool is replaced, the new release is put in a directory of its own, started "
            + "there and taken away: its program looks for .NET as the installed one's does - in the directory DOTNET_ROOT names, else where the "
            + "system registers one, else where the system's installer puts it, never in ~/.dotnet by itself - and where it does not "
            + $"start, nothing is replaced and .NET's own words are said ({HarnessExit.ToolMissing}). A host is updated the same way, or its legs "
            + $"are refused ({HarnessExit.HostUnavailable}) with its old {ToolPackage.Id} left as it was. A leg's build is no part of this: it runs the "
            + "dotnet and the SDK its repository chooses.");
        builder.AppendLine();
        AppendWrapped(
            builder,
            $"Windows replaces no program while it runs, and '{ToolPackage.Command} {ToolUpdateService.CommandName}' is itself a "
            + $"{ToolPackage.Id} running: there it changes nothing and says the command that does, with the options it was typed "
            + "with - the door on every system, which is the newest release run beside the installed one, without installing it, "
            + $"its exit code the update's. With {ToolUpdateService.WaitOption}:");
        builder.AppendLine();
        builder.AppendLine($"  {ToolUpdateService.FromBeside(new ToolUpdateRequest(Wait: true))}");
        builder.AppendLine();
        builder.AppendLine("The DssHarness on a host is reached through a hidden host-agent command, with the");
        builder.AppendLine("request on standard input, held open while the host works: interrupting host-exec");
        builder.AppendLine("ends it, and the host cancels the command. The command line ssh hands a remote");
        builder.AppendLine("shell holds only fixed words, after a mark the shell writes first so that what its");
        builder.AppendLine("startup files print is dropped, and no argument is ever reinterpreted by sh, cmd or");
        builder.AppendLine("PowerShell. host-exec runs in the host's copy of the tree it is typed in, which");
        builder.AppendLine($"'{ToolPackage.Command} sync' creates and keeps in step with that tree - its files, and the");
        builder.AppendLine("commit its git HEAD names ('help config').");
        builder.AppendLine();
        // From the numbers both ends count by, so no sentence here can come to say another time than the host keeps.
        var beat = TimeSpan.FromSeconds(HostAgentProtocol.BeatSeconds);
        var silence = beat * HostAgentProtocol.BeatsMissed;

        static string Seconds(TimeSpan span) => span.TotalSeconds.ToString(CultureInfo.InvariantCulture);

        AppendWrapped(
            builder,
            "No host-exec, sync's operation or leg's work in a WSL distribution that a host runs for this machine outlives the "
            + "command that asked for it, whatever carries it there; only what holds a host awake between commands "
            + "(holdAwakeSeconds) is started to outlast one, and a leg's run on an ssh host outlasts a connection lost under it "
            + "by its hold (above). The host stops it when the input held open ends, which is how a command "
            + "interrupted or stopped here ends it at once; and, since an input that never ends says nothing, when the beat "
            + $"this machine writes on it every {Seconds(beat)} seconds has gone unheard for {Seconds(silence)}, which the host "
            + $"looks for every {Seconds(silence / HostAgentProtocol.SilenceLooks)}: a dispatcher killed where nothing closes "
            + "its end of the connection leaves what it asked cancelled within "
            + $"{Seconds(silence + (silence / HostAgentProtocol.SilenceLooks))} seconds of its last beat - but for a leg's run on "
            + "an ssh host, which is held from then - and the host says why where this machine would read it. On Linux and "
            + "macOS a session hung up "
            + "cancels it the same way. What the host started is then waited for while anything it started still runs, however "
            + $"long that takes to stop, and said every {Waits.SaidEvery.TotalMinutes.ToString(CultureInfo.InvariantCulture)} minutes "
            + "where this machine would read it; once nothing it started runs and it still has not ended - a command reading "
            + "the output of something its child left running, or writing a line nobody reads - it is ended, and the host's "
            + "DssHarness with it, so the host is never held by a run nobody reads, as it is where the host's DssHarness is "
            + "itself stopped meanwhile. A command that finishes what it began - a deletion, a fold, a hand-over - is waited "
            + "for to its end, as it is where it is typed and interrupted. Where this machine cannot write to the connection while a host works, "
            + "it says so here, with why: a host that hears no more of it stops what it was asked. To end a run on its hosts, "
            + "stop the command that dispatched it.");
        builder.AppendLine();
        builder.AppendLine("A host answering this machine writes its home as ~: in every line of DssHarness's");
        builder.AppendLine("own - a leg's reason, a lock or free-space message, a failure quoting git or the");
        builder.AppendLine("system - and in the paths its ledger holds, runDirectory and space among them, so");
        builder.AppendLine("this machine's 'logs of <leg> on <host>:' line names no account either. On a Windows");
        builder.AppendLine("host the separator after it stays the host's own, as in ~\\src\\app. A program's own");
        builder.AppendLine("lines, a phase's last lines among them, keep the home as it printed it; a command");
        builder.AppendLine("typed on the host names its paths in full; and under host-exec a document other than");
        builder.AppendLine("a ledger is written as the host prints it - but for an address the host's name");
        builder.AppendLine("resolved to, which reads as the address declared. A copy's path this machine builds");
        builder.AppendLine($"from repositoryPath, or an item's {HostSecretsStore.RepositoryPathKey}, is said as that is written:");
        builder.AppendLine("'~/src/app' keeps the account out of it.");
        builder.AppendLine();
        builder.AppendLine("A host keeps a copy of each tree whose legs it runs: the main checkout's at its");
        builder.AppendLine($"repositoryPath - or the {HostSecretsStore.RepositoryPathKey} its item's .env sets, which wins ('help");
        builder.AppendLine($"secrets') - and each worktree's beside it, at <repositoryPath>{HostCopies.WorktreeSuffix}<name>,");
        builder.AppendLine("named for the worktree's directory - or, for a copy a run makes in its own temp, for the");
        builder.AppendLine("run and that copy, and removed there once the run takes it away. 'legs' names, for each host, where it keeps the");
        builder.AppendLine("copy of the tree it was typed in, and what set that; a host running legs finds its");
        builder.AppendLine("main copy beside the copy it was sent, never from config.json. So worktrees do not");
        builder.AppendLine("share a copy on a host, or the lock on it, and their legs there run side by side;");
        builder.AppendLine("each worktree's first sync to a host carries its whole tree. A worktree made");
        builder.AppendLine("elsewhere, under the name of one that has a copy, is refused that copy while the");
        builder.AppendLine("other exists. This machine records which hosts hold a copy of which worktree, in");
        builder.AppendLine($"{HarnessLayout.HostCopiesDirectoryRelative} in the main checkout, and delete-worktree asks each of");
        builder.AppendLine("them to remove it. A copy's own marker says which tree of which machine it is a copy");
        builder.AppendLine("of: a sync from another tree - a separate clone of the repository, its own main");
        builder.AppendLine("checkout, names the main checkout's copy - is refused (13), naming that tree, and");
        builder.AppendLine($"{HostSecretsStore.RepositoryPathKey} in the clone's item for the host keeps a copy of its own. A copy");
        builder.AppendLine("whose marker names no tree, as a release before trees were recorded left it, or a");
        builder.AppendLine("tree of this machine seen to be gone, becomes the syncing tree's, said. A tree is told");
        builder.AppendLine("by which it is, never by its spelling: one checkout synced from Windows and from its");
        builder.AppendLine("WSL - D:\\work\\repo and /mnt/d/work/repo - is one tree, WSL's mount of the drive");
        builder.AppendLine("telling its place on Windows, and one machine, told by that machine's own MachineGuid,");
        builder.AppendLine("which WSL asks it for through its interop (powershell.exe), never by a name: a");
        builder.AppendLine("wsl.conf hostname splits nothing. Where WSL cannot ask it, the tree is its own");
        builder.AppendLine("system's; where Windows cannot read its own MachineGuid, the tree is recorded under");
        builder.AppendLine("the machine's name, saying why - a name WSL never records for it; either way a copy");
        builder.AppendLine("the other marked is refused it, saying why. The record of which");
        builder.AppendLine("hosts hold a copy of which worktree tells its trees so too: a worktree's copy synced");
        builder.AppendLine("from Windows is its own to a sync from its WSL, and the other way round. The sync");
        builder.AppendLine("command holds each copy it writes as a run's legs hold it, before any host is written, until it");
        builder.AppendLine("ends: one a run works in, or another sync writes, is refused (13), naming its");
        builder.AppendLine("holder, and nothing is changed; a dry run takes nothing and exits so too. Each write");
        builder.AppendLine("into a copy holds the copy's place for as long as it writes: a worktree's deletion");
        builder.AppendLine($"holding that place refuses the write ({HarnessExit.Refused}) part way through the sync,");
        builder.AppendLine("naming the deletion; what it wrote");
        builder.AppendLine("before stays, and a dry run, which writes nothing, cannot see it. Where the disk has");
        builder.AppendLine("no room to record the place and nothing holds it, the write goes on unheld, warned.");
        builder.AppendLine("A copy's");
        builder.AppendLine("place is held in the record of the system whose files it lies on, as that system");
        builder.AppendLine("spells it: from Windows, a copy under \\\\wsl$ or \\\\wsl.localhost in the record its WSL");
        builder.AppendLine("distribution keeps, which wsl.exe asks the distribution where its user's records live");
        builder.AppendLine("and which machine-id names it - as a program wsl.exe starts there is given them, no");
        builder.AppendLine("shell's start-up file read; from WSL, a copy in the mount of a Windows drive in the");
        builder.AppendLine("record its Windows machine keeps - so Windows and its WSL holding one copy meet, and");
        builder.AppendLine("one reached through a junction, a link, a short name or a drive letter standing for a");
        builder.AppendLine("folder or a share is the copy it leads to, to both. Where");
        builder.AppendLine("that record cannot be named - from Windows, the distribution cannot be reached, or");
        builder.AppendLine("tells no machine-id or home, or not where the copy leads; from WSL, what is mounted");
        builder.AppendLine("cannot be read, or not told which place of Windows it is (a virtiofs mount, or a");
        builder.AppendLine("drive letter or a short name not told), or Windows cannot be asked through interop,");
        builder.AppendLine("tells no identifier or");
        builder.AppendLine("directory, or keeps that directory on no drive mounted there - the write is refused");
        builder.AppendLine($"({HarnessExit.Refused}), naming the copy and why, and nothing is changed; a run's take of such a copy");
        builder.AppendLine("is refused alike. A run, test or");
        builder.AppendLine("build whose legs reach a host says, before anything syncs and whether or not --legs");
        builder.AppendLine("named them, each leg and where it works: a host's leg the tree here and the copy on");
        builder.AppendLine("that host it syncs to, as 'legs' says the copy's place, one here the tree it works");
        builder.AppendLine("in; --json carries them as copies beside the legs.");
        builder.AppendLine();
        builder.AppendLine("An emulator declares the hosts it runs on (hostOs, hostProcessor), the processor it");
        builder.AppendLine("runs programs for, the launcher placed in front of each program (such as");
        builder.AppendLine("qemu-aarch64 -L <sysroot>, or arch -x86_64; none for Prism and binfmt), what it");
        builder.AppendLine("requires, the phases it runs (test by default), and a witness: a program run");
        builder.AppendLine("through it whose output must match a pattern, proving it really runs programs for");
        builder.AppendLine("that processor. A launcher and a required file are each a program name, looked up");
        builder.AppendLine("on the host's PATH, or an absolute path. So is a witness with no launcher; behind a");
        builder.AppendLine("launcher a witness is an absolute path, since the launcher finds it, not the PATH.");
        builder.AppendLine();
        builder.AppendLine("legs and host-exec run what config.json declares: legs runs the witness of each");
        builder.AppendLine("emulator the selected legs use, and both run DssHarness itself on WSL distributions");
        builder.AppendLine("and ssh hosts, which they install or update there from nuget.org, and from nuget.org");
        builder.AppendLine("only. That is the trust building the repository already asks for. An ssh host is");
        builder.AppendLine("reached only when the main checkout holds its directory under sshItems, so a");
        builder.AppendLine("config.json arriving through git cannot point the harness at a machine nobody set up.");
        builder.AppendLine();
        builder.AppendLine("A host's own copy of the tree holds none of that connection data: it is gitignored, so");
        builder.AppendLine("a sync never carries it, and a host keeps no key of its own. A command typed in a copy");
        builder.AppendLine("therefore reaches no other machine, and a leg naming a host is placed by the machine");
        builder.AppendLine("that syncs to that host and dispatches the work there. Typed in a copy, a command");
        builder.AppendLine("refused any host says so, and a sync that reaches none of the hosts its legs need");
        builder.AppendLine($"fails, exit {HarnessExit.HostUnavailable}, rather than reporting that no host needed a copy.");
        builder.AppendLine();
        builder.AppendLine("Wherever it is typed, a sync fails as legs does when a leg named with --legs could not be");
        builder.AppendLine("placed on any host, or no selected leg could be: after putting in step every host it");
        builder.AppendLine("reached, it names the legs no copy was made for.");
        builder.AppendLine();
        AppendWrapped(
            builder,
            $"sync --dry-run exits as the sync would: {HarnessExit.Refused} with each refusal of a host the sync would refuse - one whose "
            + "directory the harness did not create, one whose deletions are over sync.maxDeleteFraction - also where a later host ended the "
            + "dry run, lost or refused, which is said after them. A copy a run works in, or another sync writes, is asked of every host "
            + $"first: one held ends it before any host is listed, naming each holder, {HarnessExit.Refused} too.");
        builder.AppendLine();
        builder.AppendLine($"A host's {ToolPackage.Id} is brought to its dispatcher's version when that machine next");
        builder.AppendLine("reaches it, and not before, so a command typed in a copy in between runs the old build.");
        builder.AppendLine("Typed there, a command asks nuget.org which listed release is newest - an unlisted one");
        builder.AppendLine("is withdrawn, and no dispatcher is brought to it - and warns when the build running is");
        builder.AppendLine("older; it waits for nuget.org's answer as long as it takes, said every");
        builder.AppendLine($"{Waits.SaidEvery.TotalMinutes.ToString(CultureInfo.InvariantCulture)} minutes, and says nothing when nuget.org cannot be asked.");
        builder.AppendLine("A command the host agent runs for another machine asks nothing.");
        builder.AppendLine();
        builder.AppendLine("Exit codes");
        builder.AppendLine($"  {HarnessExit.Success,3}  legs: every named leg can run and every host answered");
        builder.AppendLine($"  {HarnessExit.Incomplete,3}  legs: the legs that answered can run, and a host did not answer");
        builder.AppendLine("       a command that runs legs: a leg's ssh host was lost on every try, and nothing failed");
        builder.AppendLine($"  {LegsExit.Unavailable,3}  legs, sync: a leg named with --legs cannot run, or no selected leg can");
        builder.AppendLine($"  {HarnessExit.Incomplete,3}  legs, sync: so, and a host of such a leg was lost as it was asked: run it again");
        builder.AppendLine($"  {HarnessExit.InternalError,3}  legs, sync: whether a leg can run was never established, through a defect in this tool");
        builder.AppendLine($"  {LegExit.InputsMoved,3}  sync: a file of the tree or of a copy could not be read, written or removed, here or at a host,");
        builder.AppendLine("       whichever way it was carried: synced, pulled - named or listed - or an artifact carried");
        builder.AppendLine($"  {HarnessExit.UsageError,3}  --legs names something that is neither a leg nor a leg set, or no name at all");
        builder.AppendLine($"  {HarnessExit.Refused,3}  a host runs a newer {ToolPackage.Id} than this machine");
        builder.AppendLine($"  {HarnessExit.HostUnavailable,3}  host-exec: the host cannot run {ToolPackage.Id}, has no copy of the tree it is typed in,");
        builder.AppendLine("       or the command never reported how it finished, so it may have run only in part,");
        builder.AppendLine("       which is never tried again");
        builder.AppendLine($"  {HarnessExit.FileFailed,3}  host-exec: the host could not look at its copy of the tree, and nothing ran");
        builder.AppendLine($"  {HarnessExit.Refused,3}  host-exec: a link leads that copy past a place the host cannot look in, and nothing ran");
        builder.AppendLine("       host-exec otherwise returns the exit code of the command it ran");

        return builder.ToString();
    }

    /// <summary>
    /// What a leg whose tests failed says of each test its run reported red (<see cref="Testing.LegRed"/>): every one, by its
    /// name, however many, why which are red is not known where it is not, and which runners say whether a failure is its red
    /// tests' alone (<see cref="Testing.Shards.ITestShardStrategy.Tells"/>) and which leave it untold.
    /// </summary>
    private static void AppendRedTests(StringBuilder builder)
    {
        builder.AppendLine("Tests a run reported red");
        builder.AppendLine();
        AppendWrapped(
            builder,
            "A leg whose tests failed names each test its run reported red, by its name - its class and its name where its "
            + "report says both, else the file that holds it and its name where its report says that file - however many there are, read from every report of each test it wrote - a TRX's, JUnit's, "
            + "Catch2's, doctest's, Boost.Test's, jest's and vitest's, Playwright's, Mocha's and Dart's: one its report says "
            + "failed, errored, timed out or crashed, by the rule the digest reads that form's failures by where it reads them; "
            + "of Playwright's, as its last try ended, so a pass on a retry is none; of Dart's, one an error names after it "
            + "ended in success too; of jest's and vitest's, a file that failed of itself, none of its tests red, by the file's "
            + "name. Tests in shards, or chosen by a work item's changes, name with each the unit of the leg's listing "
            + "that holds it and the shard that ran it, and a test a TRX names, the project whose program holds it. The leg's line counts them, with 'maybe more' where its run may have failed beyond them, and they are listed beneath it, but for those what the leg digested has named above, and --json carries every one on the leg "
            + "as red: tests, each one's name, class, source and project as its report named it, its unit and its shard, and "
            + "unknown, which says why which tests are red is not known, "
            + $"or not all of it - '{Testing.LegRed.NoReport}', no report written where its results name one, a report that could not be read whole, a unit a shard did not report "
            + "whole, a failure a report names by no test its runner can be given, as Mocha's for a hook that threw, which is no "
            + "red test, or a process, a shard or the whole command that failed though its reports name no red test - never that "
            + "none was. The digest beside them keeps every failure for a reader; the list --json carries cuts none either.");
        builder.AppendLine();
        AppendWrapped(
            builder,
            "A process, a shard or the whole command that failed and whose reports name red tests may have failed beyond them, "
            + "and --json carries that on the leg as red: beyond - the part, and why, and shown where how it ended or what it reported shows that more failed, which the text says whole too - beside told, which every "
            + "line this release writes holds: a red read back without it that names red tests, an earlier release's, is read as one "
            + "whose run may have failed beyond them. The one strategy that "
            + "serves its runner says whether that failure is theirs alone, by what the runner itself defines - its exit codes, "
            + "its report's own fields - read of that run where the runner reads it, and nothing else; anything it leaves unread "
            + "leaves it untold, naming what: "
            + string.Join("; ", Testing.Shards.TestShardStrategies.All.Where(strategy => strategy.Tells is not null).Select(strategy => $"{strategy.Runner} by {strategy.Tells}"))
            + ". Every other leaves it untold, naming why: "
            + string.Join(", ", Testing.Shards.TestShardStrategies.All.Where(strategy => strategy.Tells is null).Select(strategy => strategy.Runner))
            + "; and where no one strategy serves a runner, nothing it defines is read. A leg whose run may have failed beyond the "
            + "tests it named is never held as red before a work item's changes ('help workflows').");
        builder.AppendLine();
        AppendWrapped(
            builder,
            "A leg's red tests can be run again, to tell who broke them: the leg lists its tests on its own build and runs only "
            + "the units that hold them, each found in its listing by the names its runner lists a test its report named by; one "
            + "no unit holds is absent, and never given to the runner; it runs whole where no strategy serves its runner. Where "
            + "nothing names a red test of it - its build failed, or which of its tests are red is not known whole - the leg itself "
            + "is the one red test, and it runs again as the run that found it red ran it, never more, so a red elsewhere in the "
            + "leg never stands for it: the units that run chose, each found by its name and dealt as a shard of them is, those "
            + "named for its work item found again in its listing as they were named, and those it listed under a filter as a "
            + "person wrote it listed under that filter again, as written, so one listed only so is found again - none of its "
            + "tests runs where none of them is listed now, or they cannot be chosen so - or every test the filter it was given "
            + "chooses, or every test where it ran whole. Its line says it ran its red tests again, they are listed beneath the table with how "
            + "each came out - passed, red, skipped, absent, or unreported where it ran and no report named it - and --json carries "
            + "them on the leg as again: each one's name, unit and came.");
        builder.AppendLine();
        AppendWrapped(
            builder,
            "A leg whose tests ran under a filter given their runner as written keeps, whatever it came to, every test its reports "
            + "named, each once by its name - what that filter selected, known from its own run, for no listing is run for it - "
            + "and --json carries them on the leg as reported: tests; skipped, those every report that named them says did not "
            + "run - skipped, disabled, or left for a run that asks for them - where any is; and unknown, which says why they may "
            + "not be every test it ran - a run a bound stopped, naming the bound, for what it had still to run went unreported, "
            + $"'{Testing.LegReported.NoReport}', a report that could not be read whole, a shard that did not report what it was "
            + "dealt whole or ran alone here, a run that failed though its reports name no red test or may have failed beyond its "
            + "red tests - a crash of its tests' process among them - or one that neither passed nor failed. A run stopped by the "
            + "harness or by the user reaches no verdict, and its leg has no line to keep them. A work item's own run of a leg keeps "
            + "them the same way, whatever it chose of its tests - its changes' choice, units given by name, or every test, the leg "
            + "run whole - so a test of a unit, or of a leg run whole, that passed in a work item's own run, or was red there by other "
            + "tests alone, is judged at the gate by how the test itself came out there: skipped where its reports said it did not "
            + "run, and not known, saying why, where they do not say it ran - its tests write no report of each test among them - "
            + "never passed from its unit's pass nor red from its unit's red.");
    }

    /// <summary>
    /// What a build that failed says of the units it failed to build, and how <see cref="KeepGoing.Option"/> has each build
    /// tool go on past them: every way, from the adapters' own (<see cref="IBuildAdapter.KeepGoingWays"/>), so help names no
    /// way the code does not go by.
    /// </summary>
    private static void AppendFailedUnits(StringBuilder builder)
    {
        builder.AppendLine("Units a build failed");
        builder.AppendLine();
        AppendWrapped(
            builder,
            "A leg whose build its own tool failed names each unit it failed to build: by its source, as ninja's manifest "
            + "names the source a failed step compiles - a step that links or runs a command by its output - or by the "
            + "target make says failed, which is the object it was building. Its line says how many, they are listed "
            + "beneath the table, and --json carries them as failedUnits: each unit's source and step, the count, the tool, "
            + "whether its tool went on past failing units, how many failing lines could not be told its own, and how far it "
            + "got. Only the build's own steps are units: ninja's FAILED line directly after a status line of its own - one "
            + "printing what a build line of its manifest prints, at a count no lower than the build stands at and no more "
            + "than one higher, two after a console step's FAILED line, whose end has no status, and any higher while a "
            + "console step runs, for ninja holds back every other step's lines until it ends and then writes only some of "
            + "their statuses - and its last such status for how far it got, one more where a console step's FAILED line or "
            + "start came after it, and not said where a console step that did not fail was followed by statuses of its own, "
            + "which it may have ended before or after; samurai's failed jobs whose commands a build line runs, and its last "
            + "status of its own - written as each step starts, none for one it starts while a console step runs - for how far "
            + "it got, never one more for a console step's end, and not said where that status is a console step's start before "
            + "the last step it planned; make's failing step of a target's own makefile, and a failure of CMake's driving "
            + "makefiles that no deeper failure of its target explains, read by its structure in any language - the makefile "
            + "and line parted from the target as each catalog writes the colon, French's ' : ' and Simplified Chinese's "
            + "full-width one among them - and whatever signal ended it. A build nested in a step - an external project's - is "
            + "that step's unit, never its own lines: a failing line ninja wrote is a nested build's only within a failed step's "
            + "output, before the nested build's own end, and a failure make wrote only where a shallower step known to be the "
            + "build's own failed after it - its makefile read and none of the driving ones, or, where no failure names a "
            + "makefile, as make before 4 writes them, its target no driving makefile's goal. One that cannot be told the "
            + "build's own or a nested build's - after a status line not its own, "
            + "as every one is where NINJA_STATUS spells the status otherwise - is counted on the line as perhaps a unit of its "
            + "own, never read as clean; and check-mutations judges an arm's build by the same reading: its own failing steps "
            + "and every one that cannot be told apart, a nested build's alone left out. Where which units failed is not read "
            + "- MSBuild's, dotnet's and dart's output is not, nor a log that could not be read back, nor one in which no line of the "
            + "build's own named a failed unit - the line says so and why, never that none failed. ninja and make stop at "
            + "their first failures, so the line of a build of theirs not kept going says that every unit it never reached "
            + "was not built and says nothing of the code, and - where ninja's own [run/planned] status says it - how many "
            + "of the steps it had to run it ran: 'ran 22 of the 1093 steps it had to run'.");
        builder.AppendLine();
        AppendWrapped(
            builder,
            $"{KeepGoing.Option}, on build, test and run - and keepGoing on a workflow's build, test and run steps - has each "
            + "leg's build go on past its failing units, so its line names every one. Each build tool goes on its own way, "
            + "by the generator the leg's toolchain names or its project's type:");
        builder.AppendLine();

        foreach (var way in BuildAdapters.All.SelectMany(adapter => adapter.KeepGoingWays))
        {
            var how = way.How switch
            {
                KeepGoingHow.WhenTold => $"given {string.Join(' ', way.Arguments)}",
                KeepGoingHow.ByItself => "given nothing",
                _ => $"refused ({HarnessExit.Refused})",
            };

            builder.AppendLine($"  {way.Builds}");
            AppendWrapped(builder, $"{how}: {way.Said}.", lead: "    ");
        }

        builder.AppendLine();
        AppendWrapped(
            builder,
            $"A toolchain that names no generator - CMake would pick its build tool as it configures - and a generator no way "
            + $"is known for, Xcode's among them, refuse {KeepGoing.Option} for each leg they build before anything runs "
            + $"({HarnessExit.Refused}), naming every one; and a run that builds none of its legs refuses it too ({HarnessExit.UsageError}). "
            + "A leg that builds in a copy of its tree builds by the copy's configuration, so where the copy's gives its "
            + $"tool no way, its build is refused before it starts ({HarnessExit.Refused}): no tool is run without its way "
            + "while the build was asked for it. Whether a tool went on is read from what its build ran with, and a ninja "
            + "told to go on ended its build only where its last word says so - 'cannot make progress due to previously "
            + "encountered errors', or an error of its own - a failed step, ninja's FAILED line or samurai's failed job, never "
            + "being its last word: killed after a step failed, it says nothing, and the build is stopped, never one whose "
            + "unrun steps need one that failed. check-mutations takes none: an arm's build is judged by whether, and where, "
            + "it fails.");
    }
}
