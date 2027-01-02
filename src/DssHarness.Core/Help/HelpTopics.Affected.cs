using System.Text;
using DssHarness.Core.Execution;
using DssHarness.Core.Hosts;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;
using DssHarness.Core.Runs;
using DssHarness.Core.Testing;
using DssHarness.Core.Testing.Affected;
using DssHarness.Core.Testing.Shards;

namespace DssHarness.Core.Help;

public static partial class HelpTopics
{
    /// <summary>The topic <c>affected</c>: a person's <c>test --affected</c>.</summary>
    private static string RenderAffected()
    {
        var builder = new StringBuilder();
        var test = $"{ToolPackage.Command} {TestService.CommandName} {AffectedSince.Option}";

        builder.AppendLine("Affected tests: only the tests what you changed affects");
        builder.AppendLine();
        builder.AppendLine($"  {test}                    since your branch left the default branch");
        builder.AppendLine($"  {test} HEAD               what is not committed");
        builder.AppendLine($"  {test} v1.2 --legs a,b    since a commit, tag or branch, on two legs");
        builder.AppendLine();
        AppendWrapped(
            builder,
            $"{AffectedSince.Option} [ref] compares the checkout, committed or not, with the commit where its history left the ref's: "
            + "what the other branch did since is none of your changes. With no ref it is the remote's default branch, or main or master "
            + $"here where there is no remote; where none is found, or HEAD names no commit, the command is refused ({HarnessExit.Refused}), "
            + $"and a ref that names no commit, or shares no history with HEAD, ends it {HarnessExit.CommandFailed}. A file git does not "
            + "follow yet counts, and a changed one marked assume-unchanged or skip-worktree does as any other, one it ignores does not, and a repository inside the checkout, a submodule among them, is not read. A leg that "
            + "names a worktree is given what that worktree changed, compared with the same ref.");
        builder.AppendLine();
        AppendWrapped(
            builder,
            "The changes are asked of the checkout's own codebase graph ('help codebase-graph'), kept in "
            + $"{HarnessLayout.CodebaseGraphDirectoryRelative} and brought up to date first, no workflow or run needed. Each leg then "
            + "builds and chooses, of the tests its own runner lists, those the changes reach - here, in WSL and on an ssh host "
            + "alike: a host is sent the answer made here and never asks its copy. A test is chosen only by references known to be of one "
            + "declaration, member by member - in C# as the compiler bound them, in any other language as its code's own names and imports lead to it: one that reads a changed file, or finds what it runs by a name, is not - but one of "
            + "ctest's whose command names the changed file by its path. A program a test starts by a path or a command it writes as a text is followed in no language, "
            + "for no compiler says which file that is: a change of that program chooses the tests that import its code and no other. In C#, a type a library is given is taken as made where the "
            + "library's signature says it makes one, as a container's registration and a deserializer do, and where the library is known to make one, as a "
            + "test framework does a fixture; what else a library makes by reflection chooses no test. C# is bound by the compiler of the .NET SDK its build "
            + "runs, from .NET SDK 10 on: that is the SDK that builds it, and a project may still target net8.0 or .NET Framework. Where a global.json names an older SDK, nothing says what the code names, as below, and the "
            + "leg's line names that SDK. What a test file of JavaScript, TypeScript, Python, Dart or Pest runs as it is loaded, as a describe's body, may stop every test of it alike: where the changes come to such code and to none "
            + "of the file's tests, the first of them runs, one its code says may be skipped only where no other is. A test of a runner another leg has is that leg's.");
        builder.AppendLine();
        AppendWrapped(
            builder,
            "Where what binds a language is not installed here, or fails, nothing says what the code of a project names - or, where it fails on a "
            + "changed file as it was before, what named what the change took away. Where a file of such a "
            + "project changed, or one of a project it is built on, at any remove, every test of it runs, and every test of each project built on "
            + "it, as the project files say; so does a project whose files do not tell the whole of what it is built on, as where a file it imports "
            + "holds a reference, unless its build told it. So too of a changed file of code that could not be read, as one another program holds, and of what builds a changed file through a link of the tree. The leg says so once, naming what is missing, what to do about it and which projects it "
            + "took whole. A changed file that no project builds, though one may take it in as data, runs whole each leg whose project builds its language, or whose project's folder holds "
            + "it where the project's type names no language; any other leg says so and runs nothing for it. A project no change comes to runs none "
            + "of its tests for it, nor does a project that is bound and not built on one: a file or a reference that is not known there chooses no test.");
        builder.AppendLine();
        AppendWrapped(
            builder,
            "A test of ctest's may be a program of its own, with a main and no framework. It runs where that main comes to what "
            + "changed: CMake says which files each program is compiled from and which libraries it links, one of which may hold its "
            + "main, and ctest which program each test starts. Of several definitions of one function it runs the one its linker takes, "
            + "and it runs what a shared library it links does as it loads. A test that says neither is named on the leg's record with what would "
            + "tell; so is a program no test starts, and a file a main is in that CMake makes no program of. None is chosen for any.");
        builder.AppendLine();
        AppendWrapped(
            builder,
            "What a changed CMakeLists.txt, .cmake file, preset file or .in template changes, or any other file CMake says it configured the leg's build from, is never read of its text. On a leg of ctest's that ninja or make builds, the tree as it was before "
            + "the change is configured beside the leg's build, in its own build directory, and not built, and the two are held against each other: a test that is new, or whose command or properties are "
            + "others, runs; so does each whose program is compiled or linked otherwise, or made of what is. A source that a static library gains, or compiles otherwise, counts for a program that "
            + "refers to a name it defines, as every program does to its main, and for each that links the library where it is linked whole, where the objects' symbols or a library the link names cannot be read, or where a source went; one of a shared library "
            + "for all that link it. What the build makes no otherwise chooses no test. Said by name, choosing none: a program or a loaded library made otherwise that no test's command names, and a changed file of CMake's that neither configure read. "
            + "CMake does not say what a project reads by file(READ), file(STRINGS) or a program it runs, so such a file alone, changed, is not known to be one; nor is an object that gave a name before, gives it no more, and is another's now. Every test runs, saying why, where another generator builds the leg, or the tree as it was cannot be configured or told.");
        builder.AppendLine();
        AppendWrapped(
            builder,
            "A changed file that a custom command of CMake's takes in, a schema or a grammar, runs on a leg that ninja, make or Visual Studio's generator builds the tests of what the command makes of it, as the leg's build says it: by its DEPENDS, "
            + "by its name in the command, or by what its DEPFILE said it read. So does a change a program of the project's own runs, where a command runs that program to make files. So too of a file a link takes in, as a linker script or a library the tree holds, and of what a command before or after one copies, as POST_BUILD copies data beside a program: the tests of that program run. Said by name, choosing none: one whose command names no file it makes, and one in a directory a command names, where nothing says what it reads there and it is not CMake's copy_directory. "
            + "Of a Visual Studio build that is told by what MSBuild recorded that each compile and link read; where a record is not there, a change a command may take in, or of a program it runs, runs every test, saying why. "
            + "Of any other generator's build, of a command that says what it read only as it runs, and of a target of another language's, so does each changed file that is no source a compiler reads, and of a source the leg says that a command may take it in unread. A build by ninja runs the tests of it alone. "
            + "A leg whose tests are a program's own that the build makes, as one of GoogleTest, Catch2, doctest or Boost.Test, is told by its build in the same way, of a changed file of CMake's too: where a command or how it is made makes "
            + "that program otherwise, all its tests run, for the build does not say which of them; what its code alone changed chooses by that code.");
        builder.AppendLine();
        AppendWrapped(
            builder,
            "A leg whose changes reach no test ends skipped-not-selected, unbuilt where none of the changes reaches any, and does not fail the command; one whose tests are a program's own that CMake builds is built only where its last build does not say that no command of it takes a "
            + "changed file in, its line saying why where none of its tests runs then; and one of ctest's is built "
            + "whatever changed, for its build alone says what its tests run. "
            + "A leg nothing can choose on runs whole, its line saying why: its runner is one no shard way serves ('help shards'), as cargo's and go's, it "
            + "could not list its tests, or what a worktree changed could not be told. The tests are chosen by the tree as it stood when "
            + "the command began.");
        builder.AppendLine();
        AppendWrapped(
            builder,
            $"--exclude, --label, {ShardSplit.ShardsOption} and --no-build work as without it. --filter beside it is refused ({HarnessExit.UsageError}), for "
            + $"nothing says whether it adds tests or takes them away, and so are {ShardSplit.ProveOption} and --use-staged.");
        builder.AppendLine();
        builder.AppendLine("What was chosen, and why");
        builder.AppendLine();
        AppendWrapped(
            builder,
            "Of a unit that holds several tests the runner is given the ones the changes reach, and those named for the item, where it can be given one alone: a .NET runner its methods. "
            + "A name that is the unit's own names all of it. Where the runner is given no less than the unit - a file, as jest is, or a class, as PHPUnit is - or lists no test by the name the graph knows, all of the unit runs, and the leg's line says of how many units that is so, and why.");
        builder.AppendLine();
        AppendWrapped(
            builder,
            "Each leg's line says how many of its units were chosen of how many it listed, and how many of its tests run, "
            + "or that it ran whole, and why. The list is read a page at a time, while the run works and after:");
        builder.AppendLine();
        builder.AppendLine($"  {ToolPackage.Command} {RunStateService.CommandName} <run> --raw {RunStateService.RawAffected} [--legs a,b] [--lines 50] [--from <next>]");
        builder.AppendLine();
        AppendWrapped(
            builder,
            "It gives each test chosen, the changed member that brought it and each step between, and says where the next page "
            + "begins; --json gives the same as objects. The records it is made of are in the run's "
            + $"directory: {OrchestratorLayout.AffectedAskFileName} holds each test reached with the path "
            + "from the change to it, and each change that reaches none; <leg>/affected.json what the leg chose, unit by unit, each "
            + $"with the changes that chose it, and for a leg another machine ran <leg>/{LegRecords.HostLedgerFile}. A leg "
            + $"that acts on a worktree has an answer of its own, <leg>-{OrchestratorLayout.AffectedAskFileName}. --json gives the same of each leg "
            + "as 'affected': chosenTests of listedTests, units of listed, whole and wholeBecause.");

        return builder.ToString();
    }
}
