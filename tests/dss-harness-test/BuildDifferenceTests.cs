using DssHarness.Core.Build;
using DssHarness.Core.FileSystem;

namespace DssHarness.Tests;

/// <summary>Which links a source a static library gains counts for, as two manifests of ninja's and the objects say it (<see cref="BuildDifference"/>).</summary>
public sealed class BuildDifferenceTests
{
    /// <summary>
    /// A file may say how CMake makes a build where it is of a kind that says what there is to build, or a template
    /// <c>configure_file</c> fills in, and no other: one with no extension is none.
    /// </summary>
    [Theory]
    [InlineData("CMakeLists.txt", true)]
    [InlineData("lib/CMakeLists.txt", true)]
    [InlineData("cmake/find.cmake", true)]
    [InlineData("cmake/package.cmake.in", true)]
    [InlineData("CMakePresets.json", true)]
    [InlineData("CMakeUserPresets.json", true)]
    [InlineData("src/version.h.in", true)]
    [InlineData("src/version.h", false)]
    [InlineData("lib/presets.json", false)]
    [InlineData("notes.txt", false)]
    [InlineData("LICENSE", false)]
    public void AFile_MaySayHowCMakeMakesABuild_ByItsKind(string path, bool may) => Assert.Equal(may, FileBefore.MaySay(path));

    /// <summary>
    /// A library that gains an object no part of a program refers to is linked by it as before. It is not where the link takes libraries whole, nor where a library it names by its name alone
    /// refers to the object, nor where that one is not found - unless the compiler links it by itself. A library of that name that refers to none of it changes nothing.
    /// </summary>
    [Theory]
    [InlineData("", false)]
    [InlineData("-Wl,--whole-archive", true)]
    [InlineData("-Wl,-force_load,libcalc.a", true)]
    [InlineData("/WHOLEARCHIVE:libcalc.a", true)]
    [InlineData("-Lext -lcalls", true)]
    [InlineData("-Wl,-Lext,-lcalls", true)]
    [InlineData("-LIBPATH:ext calls.lib", true)]
    [InlineData("-Lext -lother", false)]
    [InlineData("-lcalls", true)]
    [InlineData("-lsystem", false)]
    [InlineData("-lfound", false)]
    [InlineData("-Wl,-u,added", true)]
    [InlineData("/ENTRY:added", true)]
    [InlineData("-Wl,--wrap=used", true)]
    public void ALibrarysNewObject_CountsForALink_ThatMayTakeItIn(string options, bool counts)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var (now, before) = (temp.Combine("now"), temp.Combine("before"));

        Manifest(before, "a.o");
        Manifest(now, "a.o b.o");
        Write("main.o", ObjectSymbolsTests.Coff("main", "used"));
        Write("a.o", ObjectSymbolsTests.Coff("used", "printf"));
        Write("b.o", ObjectSymbolsTests.Coff("added", "printf"));
        Write("ext/libcalls.a", ObjectSymbolsTests.Library(ObjectSymbolsTests.Coff("calls", "added")));
        Write("ext/calls.lib", ObjectSymbolsTests.Library(ObjectSymbolsTests.Coff("calls", "added")));
        Write("ext/libother.a", ObjectSymbolsTests.Library(ObjectSymbolsTests.Coff("other", "printf")));
        Write("system/libfound.a", ObjectSymbolsTests.Library(ObjectSymbolsTests.Coff("found", "printf")));

        var changes = BuildDifference.Of(
            harness.FileSystem,
            (now, now),
            (before, temp.Combine("wrote")),
            new BuildPlaces(harness.FileSystem, StringComparison.Ordinal, (before, "{build}"), (now, "{build}")),
            harness.Platform.Current,
            [],
            new CompilersLibraries([Path.Combine(now, "system")], ["system"]),
            [],
            new Dictionary<string, bool>());

        Assert.Null(changes.Why);
        Assert.Contains(Path.Combine(now, "libcalc.a"), changes.Made.Keys);
        Assert.Equal(counts, changes.Made.ContainsKey(Path.Combine(now, "app")));

        void Manifest(string directory, string objects)
        {
            Directory.CreateDirectory(directory);
            File.WriteAllText(
                Path.Combine(directory, "build.ninja"),
                $"rule C_STATIC_LIBRARY_LINKER__calc_Debug\n  command = ar qc $out $in\nrule C_EXECUTABLE_LINKER__app_Debug\n  command = cc $in -o $out libcalc.a $LIBS\n"
                + $"build libcalc.a: C_STATIC_LIBRARY_LINKER__calc_Debug {objects}\nbuild app: C_EXECUTABLE_LINKER__app_Debug main.o | libcalc.a\n  LIBS = {options}\n");
        }

        void Write(string file, byte[] held)
        {
            var at = Path.GetFullPath(file, now);
            Directory.CreateDirectory(Path.GetDirectoryName(at)!);
            File.WriteAllBytes(at, held);
        }
    }

    /// <summary>What nothing of use takes in is said: a program a target that makes no file waits on, and a library its own link of another version leads to; not a library linked by such a link.</summary>
    [Theory]
    [InlineData("build CMakeFiles/check: CUSTOM_COMMAND app\nbuild check: phony CMakeFiles/check app\n", true)]
    [InlineData("build app.1: CMAKE_SYMLINK_LIBRARY app\n", true)]
    [InlineData("build app.1: CMAKE_SYMLINK_LIBRARY app\nbuild made: CUSTOM_COMMAND app.1\n", false)]
    [InlineData("build made: CUSTOM_COMMAND app\n", false)]
    public void WhatIsMadeOtherwise_AndTakenInByNothingOfUse_IsSaid(string steps, bool isSaid)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var (now, before) = (temp.Combine("now"), temp.Combine("before"));

        foreach (var (directory, flags) in new[] { (before, string.Empty), (now, "-DSLOW") })
        {
            Directory.CreateDirectory(directory);
            File.WriteAllText(
                Path.Combine(directory, "build.ninja"),
                "rule C_EXECUTABLE_LINKER__app_Debug\n  command = cc $FLAGS $in -o $out\nrule CUSTOM_COMMAND\n  command = run $in\nrule CMAKE_SYMLINK_LIBRARY\n  command = link $in $out\n"
                + $"build app: C_EXECUTABLE_LINKER__app_Debug main.o\n  FLAGS = {flags}\n{steps}");
        }

        File.WriteAllText(Path.Combine(now, "app"), "made");
        File.WriteAllText(Path.Combine(now, "made"), "made");

        var changes = BuildDifference.Of(
            harness.FileSystem,
            (now, now),
            (before, temp.Combine("wrote")),
            new BuildPlaces(harness.FileSystem, StringComparison.Ordinal, (before, "{build}"), (now, "{build}")),
            harness.Platform.Current,
            [],
            new CompilersLibraries([], []),
            [],
            new Dictionary<string, bool>());

        Assert.Equal(isSaid, changes.Unread.Contains(Path.Combine(now, "app")));
    }

    /// <summary>What a program's start asks for, its <c>main</c>, is taken in of a library that holds it, weakly too, though no object refers to it; and so is what that alone refers to.</summary>
    [Theory]
    [InlineData("main", "run_tests", true)]
    [InlineData("main", "run_tests", true, true)]
    [InlineData("other", "run_tests", false)]
    public void ALibrarysMain_IsOfEachProgramThatLinksIt(string gives, string needs, bool counts, bool isWeak = false)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var (now, before) = (temp.Combine("now"), temp.Combine("before"));

        foreach (var (directory, flags) in new[] { (before, string.Empty), (now, "-DSLOW") })
        {
            Directory.CreateDirectory(directory);
            File.WriteAllText(
                Path.Combine(directory, "build.ninja"),
                "rule C_COMPILER__testmain_Debug\n  command = cc $FLAGS -c $in -o $out\nrule C_STATIC_LIBRARY_LINKER__testmain_Debug\n  command = ar qc $out $in\n"
                + "rule C_EXECUTABLE_LINKER__cart_Debug\n  command = cc $in -o $out libtestmain.a\nrule C_MODULE_LIBRARY_LINKER__plugin_Debug\n  command = cc -shared $in -o $out\n"
                + $"build main.o: C_COMPILER__testmain_Debug main.c\n  FLAGS = {flags}\nbuild libtestmain.a: C_STATIC_LIBRARY_LINKER__testmain_Debug main.o\n"
                + "build cart: C_EXECUTABLE_LINKER__cart_Debug cart.o | libtestmain.a\nbuild plugin.so: C_MODULE_LIBRARY_LINKER__plugin_Debug main.o\n");
        }

        File.WriteAllBytes(Path.Combine(now, "main.o"), ObjectSymbolsTests.Coff(gives, needs, isWeak: isWeak));
        File.WriteAllBytes(Path.Combine(now, "cart.o"), ObjectSymbolsTests.Coff("run_tests", "printf"));

        var changes = BuildDifference.Of(
            harness.FileSystem,
            (now, now),
            (before, temp.Combine("wrote")),
            new BuildPlaces(harness.FileSystem, StringComparison.Ordinal, (before, "{build}"), (now, "{build}")),
            harness.Platform.Current,
            [],
            new CompilersLibraries([], []),
            [],
            new Dictionary<string, bool>());

        Assert.Equal(counts, changes.Made.ContainsKey(Path.Combine(now, "cart")));

        // What links and nothing takes in is said, a library a program loads as it runs among it.
        Assert.Equal(counts ? ["cart", "plugin.so"] : ["plugin.so"], changes.Unread.Select(Path.GetFileName).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// A changed file that a step of the project's own takes in, by its inputs or by what it said it read as it ran, makes what that makes otherwise, and what is made of it; one whose step names no file it
    /// makes is said, where a build of all runs that step; what a link takes of the tree, or a command after it copies, a file, all of a directory or by a script of CMake's, makes the program otherwise; and Qt's own step counts for a form and never for a header a compile reads, with each file it writes and does not name.
    /// </summary>
    [Theory]
    [InlineData("a.def", "gen.h main.o app", "a.def", "")]
    [InlineData("b.def", "gen.h main.o app", "b.def", "")]
    [InlineData("c.def", "", "c.def", "c.def: hides")]
    [InlineData("d.def", "", "", "")]
    [InlineData("dialog.ui", "app_autogen/timestamp app_autogen/include/ui_dialog.h form.o app", "dialog.ui", "")]
    [InlineData("form.h", "", "", "")]
    [InlineData("named.def", "named.txt", "named.def", "")]
    [InlineData("proto/common.proto", "", "proto/common.proto", "proto/common.proto: from.h, proto")]
    [InlineData("other/common.proto", "", "", "")]
    [InlineData("data/limit.txt", "app", "data/limit.txt", "")]
    [InlineData("assets/deep/one.png", "app", "assets/deep/one.png", "")]
    [InlineData("app.ld", "app", "app.ld", "")]
    [InlineData("data/long.txt", "app", "data/long.txt", "")]
    [InlineData("data/other.txt", "", "", "")]
    [InlineData("rooted/list.txt", "listed.txt", "rooted/list.txt", "")]
    public void AStepOfTheProjectsOwn_ThatTakesInAChangedFile_MakesWhatItMakesOtherwise(string changed, string made, string taken, string hidden)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var (build, tree) = (temp.Combine("tree", "build"), temp.Combine("tree"));

        temp.WriteFile(
            "tree/build/build.ninja",
            "rule CUSTOM_COMMAND\n  command = run $in $GIVEN\nrule C_COMPILER__app_Debug\n  command = cc -c $in -o $out\nrule C_EXECUTABLE_LINKER__app_Debug\n  command = cc $in -o $out && $POST_BUILD\n"
            + "build gen.h: CUSTOM_COMMAND ../a.def\n  deps = gcc\nbuild hides: CUSTOM_COMMAND ../c.def\nbuild check: CUSTOM_COMMAND ../d.def ../form.h\n"
            + "build app_autogen/timestamp: CUSTOM_COMMAND ../form.h ../dialog.ui\n"
            + "build main.o: C_COMPILER__app_Debug ../main.c\nbuild form.o: C_COMPILER__app_Debug ../form.c\nbuild app: C_EXECUTABLE_LINKER__app_Debug main.o form.o | ../app.ld\n"
            + "  POST_BUILD = cmake -E copy ../data/limit.txt limit.txt && cmake -E copy_directory_if_different ../assets assets && sh CMakeFiles/app.dir/post-build-1.sh\nbuild all: phony app hides from.h named.txt listed.txt\n"
            + "build from.h: CUSTOM_COMMAND ../proto/a.proto\n  GIVEN = -I../proto a.proto\nbuild named.txt: CUSTOM_COMMAND ../a.proto\n  GIVEN = --from=../named.def\n"
            + "build listed.txt: CUSTOM_COMMAND ../a.proto\n  GIVEN = && cd .. && list rooted/list.txt\n");

        // What CMake writes in place of commands too long for a line.
        temp.WriteFile("tree/build/CMakeFiles/app.dir/post-build-1.sh", "set -e\n\ncd .\ncmake -E copy ../data/long.txt long.txt\n");

        foreach (var file in new[] { "gen.h", "from.h", "named.txt", "listed.txt", "app_autogen/timestamp", "app_autogen/include/ui_dialog.h", "main.o", "form.o", "app" })
        {
            temp.WriteFile($"tree/build/{file}", "made");
        }

        var manifest = NinjaManifest.Read(harness.FileSystem, build, harness.Platform.Current);
        var paths = PathCase.In(harness.FileSystem, build);

        Assert.True(new OwnSteps(harness.FileSystem, manifest, (build, tree), harness.Platform.Current, paths).MayTake([changed]));

        var changes = BuildDifference.OfItsOwnSteps(
            harness.FileSystem,
            (build, tree),
            paths,
            harness.Platform.Current,
            manifest,
            [
                new CompiledSource(Path.Combine(tree, "main.c"), [Path.Combine(tree, "main.c"), Path.Combine(build, "gen.h")]) { Made = Path.Combine(build, "main.o") },
                new CompiledSource(Path.Combine(tree, "form.h"), [Path.Combine(tree, "form.h"), Path.Combine(tree, "dialog.ui")]) { Made = Path.Combine(build, "app_autogen", "timestamp") },
                new CompiledSource(Path.Combine(tree, "form.c"), [Path.Combine(tree, "form.h"), Path.Combine(build, "app_autogen", "include", "ui_dialog.h")]) { Made = Path.Combine(build, "form.o") },
            ],
            [new CompileRead("gen.h", Path.Combine(tree, "a.def"), ["../a.def", "../b.def"], null, build, false)],
            new CompilersLibraries([], []),
            [changed],
            []);

        Assert.Null(changes.Why);
        Assert.Equal(
            made.Split(' ', StringSplitOptions.RemoveEmptyEntries).Order(StringComparer.Ordinal),
            changes.Made.Keys.Select(file => Path.GetRelativePath(build, file).Replace('\\', '/')).Where(file => file != "all").Order(StringComparer.Ordinal));
        Assert.Equal(taken, string.Join(' ', changes.Taken));
        Assert.Equal(hidden, string.Join(' ', changes.Hidden.Select(one => $"{one.File}: {one.Step}{(one.Directory is null ? string.Empty : $", {one.Directory}")}")));
    }

    /// <summary>A command that names the tree's root may read any file of it, but one that only runs there none for that; a relative name is one from where its command runs.</summary>
    [Theory]
    [InlineData("run --from=..", "notes.txt", ".")]
    [InlineData("cd .. && run", "notes.txt", null)]
    [InlineData("cd ../src && run", "src/notes.txt", "src")]
    [InlineData("cd ../src && run .", "src/notes.txt", "src")]
    [InlineData("cd ../src && run", "notes.txt", null)]
    [InlineData("cmake -D TEST_WORKING_DIR=.. -P /cmake/GoogleTestAddTests.cmake", "notes.txt", null)]
    [InlineData("cmake -D TEST_WORKING_DIR=.. -P /cmake/CatchAddTests.cmake", "notes.txt", null)]
    [InlineData("cmake -D TEST_WORKING_DIR=.. -P /cmake/doctestAddTests.cmake", "notes.txt", null)]
    [InlineData("cmake -D TEST_WORKING_DIR=.. -P /cmake/other.cmake", "notes.txt", ".")]
    public void ADirectoryACommandNamesOrRunsIn_HoldsAChangedFile(string command, string changed, string? holding)
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var (build, tree) = (temp.Combine("tree", "build"), temp.Combine("tree"));

        temp.WriteFile("tree/build/build.ninja", $"rule CUSTOM_COMMAND\n  command = {command}\nbuild gen.h: CUSTOM_COMMAND\n");

        var own = new OwnSteps(harness.FileSystem, NinjaManifest.Read(harness.FileSystem, build, harness.Platform.Current), (build, tree), harness.Platform.Current, PathCase.In(harness.FileSystem, build));

        Assert.Equal(holding, own.Holding(changed)?.Directory);
        Assert.Empty(own.Taking(changed));
    }

    /// <summary>A changed file is the one a step takes in by another way to it, through a link of the tree, as the tree's own files are told.</summary>
    [Fact]
    public void AChangedFile_IsTakenInByAStep_ThatNamesItThroughALink()
    {
        using var temp = new TempDirectory();
        var harness = new HarnessFactory();
        var (build, tree) = (temp.Combine("tree", "build"), temp.Combine("tree"));

        temp.WriteFile("tree/schema/a.def", "a");
        temp.WriteFile("tree/build/build.ninja", "rule CUSTOM_COMMAND\n  command = run $in\nbuild gen.h: CUSTOM_COMMAND ../led/a.def\n");
        TestLinks.OrSkip(() => Directory.CreateSymbolicLink(Path.Combine(tree, "led"), Path.Combine(tree, "schema")));

        var own = new OwnSteps(harness.FileSystem, NinjaManifest.Read(harness.FileSystem, build, harness.Platform.Current), (build, tree), harness.Platform.Current, PathCase.In(harness.FileSystem, build));

        Assert.Equal(["gen.h"], Assert.Single(own.Taking("schema/a.def")).Outputs);
        Assert.Empty(own.Taking("schema/b.def"));
    }
}
