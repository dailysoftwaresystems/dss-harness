using DssHarness.Core.Build;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;

namespace DssHarness.Tests;

/// <summary>
/// Which compilers CMake configured a build directory with, read from its file API - and why nothing
/// was read, where nothing was.
/// </summary>
public sealed class CMakeToolchainReaderTests
{
    /// <summary>The queries every configure answers, at the paths the file API reads them from, written once.</summary>
    [Fact]
    public void Ask_WritesTheQueries_WhereCMakeReadsThem()
    {
        using var temp = new TempDirectory();
        var build = temp.Combine("build", "x86_64-gcc-debug");

        Reader().Ask(build);
        Reader().Ask(build);

        Assert.Equal(
            ["cmakeFiles-v1", "codemodel-v2", "toolchains-v1"],
            Directory.GetFiles(Path.Combine(build, ".cmake", "api", "v1", "query")).Select(Path.GetFileName).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// The files a configure read are each one its answer names, whole, wherever it is: from the source directory, where
    /// it is in it. CMake's own are none of them, nor are those it made in the build directory. Only its own answer is
    /// read, never an earlier one's.
    /// </summary>
    [Fact]
    public void ConfiguredFrom_NamesEachFileTheConfigureRead_WhereverItIs()
    {
        using var temp = new TempDirectory();
        var source = temp.Combine("source");
        var outside = temp.Combine("outside", "shared.inc");
        var build = WriteFilesReply(temp, "index-1.json", source, """{ "path": "before.txt" }""");
        var asked = Reader().Ask(build);

        Assert.Null(Reader().ConfiguredFrom(build, asked));

        WriteFilesReply(
            temp,
            "index-0.json",
            source,
            $$"""
            { "path": "CMakeLists.txt" }, { "path": "cmake/version.txt", "isCMake": false }, { "path": "cmake/version.txt" },
            { "isExternal": true, "path": "{{outside.Replace('\\', '/')}}" },
            { "isCMake": true, "isExternal": true, "path": "/share/cmake/Modules/CMakeCXXInformation.cmake" },
            { "isGenerated": true, "path": "{{build.Replace('\\', '/')}}/CMakeFiles/4.3.2/CMakeCXXCompiler.cmake" }
            """);

        Assert.Equal(
            [Path.Combine(source, "CMakeLists.txt"), Path.Combine(source, "cmake", "version.txt"), outside],
            Reader().ConfiguredFrom(build, asked));
    }

    /// <summary>
    /// What a target is built as outside the build directory is no leg's alone, and each is named, of whichever
    /// configuration it is: of what is in the tree only what is there, as what nothing has built is in the answer too, and
    /// of anything else each, as whether one is there is not for a build to tell. What else is said to be outside is named
    /// too, where CMake answered nothing as well, which says nothing by itself.
    /// </summary>
    [Fact]
    public void NotKept_NamesWhatIsBuiltOutsideTheBuildDirectory()
    {
        using var temp = new TempDirectory();
        using var elsewhere = new TempDirectory();
        var cmake = new ProjectConfig { Name = "app", Type = "cmake" };
        var build = temp.Combine("build");
        var replies = Path.Combine(build, ".cmake", "api", "v1", "reply");
        var one = temp.WriteFile("b.exe");
        var two = temp.WriteFile("a.lib");
        var gone = elsewhere.Combine("gone.exe");

        string? NotKept(params string[] others) => Reader().NotKept(cmake, temp.Path, build, others);

        Assert.Null(NotKept());
        Assert.StartsWith($"its build makes {one} outside ", NotKept(one), StringComparison.Ordinal);

        WriteReply(temp, "index-1.json", "toolchains-v1-a.json", ("GNU", "13.2.0"));
        Assert.Null(NotKept());

        WriteModelReply(replies, "index-2.json", [["bin/app.exe", "app.pdb"], []], [[]]);
        Assert.Null(NotKept());

        WriteModelReply(replies, "index-3.json", [["bin/app.exe", one], []], [["lib/a.lib", one.Replace('\\', '/'), two], [temp.Combine("gone.exe")]]);

        Assert.Equal(
            $"its build makes {two}, {one} outside the leg's build directory, where one from clean leaves what it finds, and any "
            + "other build can make it again: whatever sets CMAKE_RUNTIME_OUTPUT_DIRECTORY, the directory of another kind of "
            + "output, or one of a project of ExternalProject's, is to name one below CMAKE_BINARY_DIR, with no link on the way "
            + "that leads out of it",
            NotKept());
        Assert.StartsWith($"its build makes {two}, {one}, {gone} outside ", NotKept(gone, one), StringComparison.Ordinal);

        File.Delete(Path.Combine(replies, "target-0-0-index-3.json"));
        Assert.StartsWith("what CMake says its build makes could not be read: ", NotKept(), StringComparison.Ordinal);

        WriteModelReply(replies, "index-4.json", [[one]]);
        Assert.StartsWith($"its build makes {one} outside ", NotKept(), StringComparison.Ordinal);

        WriteModelReply(replies, "index-5.json", [[gone]]);
        Assert.StartsWith($"its build makes {gone} outside ", NotKept(), StringComparison.Ordinal);

        WriteModelReply(replies, "index-4.json", [[one]]);
        File.Delete(Path.Combine(replies, "index-5.json"));

        File.WriteAllText(Path.Combine(replies, "codemodel-v2-index-4.json"), """{ "configurations": [ {} ] }""");
        Assert.StartsWith("what CMake says its build makes could not be read: ", NotKept(), StringComparison.Ordinal);
    }

    /// <summary>
    /// The files a build makes are the one CMake names as each target's own, of the targets ninja's build files say a build of
    /// what it asks for makes: not a target nobody asks for, nor what a link leaves beside its file, nor an object library's
    /// objects. The project's own targets, where it names some, are what it asks for.
    /// </summary>
    [Fact]
    public void Makes_NamesTheFileOfEachTargetTheBuildMakes()
    {
        using var temp = new TempDirectory();
        var build = temp.Combine("build");
        var asked = Reader().Ask(build);

        WriteTargets(build, "index-1.json", ("app.exe", ["bin/app.exe", "bin/app.pdb"]), ("a.lib", ["lib/a.lib"]), ("unasked.exe", ["unasked.exe"]), (null, ["obj/part.o"]));
        File.WriteAllText(
            Path.Combine(build, "build.ninja"),
            "rule link\n  command = link\nbuild obj/part.o: link part.c\nbuild lib/a.lib: link a.o\nbuild bin/app.exe | bin/app.pdb: link app.o || lib/a.lib obj/part.o\n"
            + "build unasked.exe: link unasked.o\nbuild app: phony bin/app.exe\nbuild all: phony app\n");

        BuildMakes Makes(params string[] targets)
            => Reader().Makes(new ProjectConfig { Name = "app", Type = "cmake", Targets = targets.Length == 0 ? null : [.. targets] }, build, asked);

        Assert.Equal((null, "bin/app.exe lib/a.lib"), (Makes().Why, string.Join(' ', Makes().Files)));
        Assert.Equal((null, "unasked.exe"), (Makes("unasked.exe").Why, string.Join(' ', Makes("unasked.exe").Files)));
    }

    /// <summary>
    /// A target's name on the disk can hold directories, and a framework's name one ninja only stands for the file the link
    /// writes: each is held to its file as any other, never dropped beside the rest. One whose file nothing tells leaves
    /// the build told of none, naming it - save one nobody asks for, which ninja has lines for the build does not run.
    /// </summary>
    [Fact]
    public void Makes_HoldsATargetWhoseNameHoldsADirectory_AndSaysOneItCannotPlace()
    {
        using var temp = new TempDirectory();
        var build = temp.Combine("build");
        var asked = Reader().Ask(build);
        var project = new ProjectConfig { Name = "app", Type = "cmake" };

        File.WriteAllText(
            Path.Combine(Directory.CreateDirectory(build).FullName, "build.ninja"),
            "rule link\n  command = link\nbuild app: link app.o\nbuild lib/pkg/_core.so: link core.o\n"
            + "build Foo.framework/Versions/A/Foo: link foo.o\nbuild Foo.framework/Foo: phony Foo.framework/Versions/A/Foo\n"
            + "build Un.framework/Versions/A/Un: link un.o\nbuild Un.framework/Un: phony Un.framework/Versions/A/Un\nbuild other/odd: link odd.o\n"
            + "build all: phony app lib/pkg/_core.so Foo.framework/Foo\n");

        BuildMakes Makes(params (string? NameOnDisk, string[] Artifacts)[] targets)
        {
            WriteTargets(build, "index-1.json", [("app", ["app"]), .. targets]);

            return Reader().Makes(project, build, asked);
        }

        Assert.Equal(["app", "lib/pkg/_core.so"], Makes(("pkg/_core.so", ["lib/pkg/_core.so"])).Files);
        Assert.Equal(["Foo.framework/Versions/A/Foo", "app"], Makes(("Foo.framework/Foo", ["Foo.framework/Foo"])).Files);
        Assert.Equal(["Foo.framework/Versions/A/Foo", "app"], Makes(("Foo", ["Foo.framework/Foo"])).Files);

        // Nobody asks for these: ninja has a line for each, and the build runs none of them.
        Assert.Equal(["app"], Makes(("Un.framework/Un", ["Un.framework/Un"]), ("odd.bin", ["other/odd"])).Files);

        var unplaced = Makes(("gone", ["lib/gone"]), ("_core", ["lib/pkg/_core.so"]), ("bare", []));

        Assert.Empty(unplaced.Files);
        Assert.Equal("CMake names targets whose files ninja's build files do not tell (_core, bare, gone)", unplaced.Why);
    }

    /// <summary>
    /// What CMake and ninja say of each file: made, where ninja's lines say the build makes it, whatever CMake calls it; their
    /// own, an object, a cache or a subdirectory's install file; and nothing of any other. With another generator CMake's own
    /// name of each target's file says it, and where neither can be read nothing is said to be made.
    /// </summary>
    [Fact]
    public void KindsIn_TellsWhatTheBuildMakes_FromTheToolsOwn()
    {
        using var temp = new TempDirectory();
        var build = temp.Combine("build");
        var project = new ProjectConfig { Name = "app", Type = "cmake" };
        string[] files = ["bin/app", "firmware.bin", "CMakeFiles/app.dir/main.c.o", "CMakeCache.txt", "sub/cmake_install.cmake", "build.ninja", ".ninja_log", "notes.txt"];
        string Kinds() => string.Join(' ', files.Select(Reader().KindsIn(project, build)));

        Directory.CreateDirectory(build);
        Assert.Equal("Unsaid Unsaid Own Own Own Own Own Unsaid", Kinds());

        WriteTargets(build, "index-1.json", ("app", ["bin/app"]), (null, ["CMakeFiles/part.dir/part.c.o"]));
        Assert.Equal("Made Unsaid Own Own Own Own Own Unsaid", Kinds());

        File.WriteAllText(
            Path.Combine(build, "build.ninja"),
            "rule link\n  command = link\nbuild CMakeFiles/app.dir/main.c.o: link main.c\nbuild bin/app: link CMakeFiles/app.dir/main.c.o\nbuild firmware.bin: link bin/app\nbuild all: phony firmware.bin\n");
        Assert.Equal("Made Made Own Own Own Own Own Unsaid", Kinds());
    }

    /// <summary>
    /// Nothing is told, and why is said, where what CMake and ninja say is not of this build or not whole: no configure of the
    /// build's own, an answer that was there before it, a configure that failed since, several configurations, another
    /// generator, a file of ninja's that is not read, a target no line builds, and targets that make no file of their own -
    /// so an empty list is never a build held to nothing.
    /// </summary>
    [Fact]
    public void Makes_TellsNothing_AndSaysWhy_WhereTheAnswerIsNotOfThisBuildOrNotWhole()
    {
        using var temp = new TempDirectory();
        var build = temp.Combine("build");
        var ninja = Path.Combine(build, "build.ninja");
        const string Manifest = "rule link\n  command = link\nbuild app.exe: link app.o\nbuild all: phony app.exe\n";
        var project = new ProjectConfig { Name = "app", Type = "cmake" };

        BuildMakes Makes(CompilerQuestion? asked, string? target = null)
        {
            var makes = Reader().Makes(target is null ? project : new ProjectConfig { Name = "app", Type = "cmake", Targets = [target] }, build, asked);

            Assert.Empty(makes.Files);

            return makes;
        }

        var before = Reader().Ask(build);
        Assert.Equal("this build ran no configure, so nothing CMake says is of it", Makes(null).Why);
        Assert.Equal("this configure did not say what its targets make", Makes(before).Why);

        WriteTargets(build, "index-1.json", ("app.exe", ["app.exe"]));
        Assert.Equal("its generator is not Ninja, whose build files alone say which targets a build makes", Makes(before).Why);

        File.WriteAllText(ninja, Manifest);
        Assert.Equal(["app.exe"], Reader().Makes(project, build, before).Files);
        Assert.Equal("no line of ninja's build files builds gone", Makes(before, "gone").Why);
        Assert.Equal("this configure did not say what its targets make", Makes(Reader().Ask(build)).Why);

        File.WriteAllText(ninja, Manifest + "include gone.ninja\n");
        Assert.StartsWith("ninja's '", Makes(before).Why, StringComparison.Ordinal);
        Assert.EndsWith(", so which targets the build makes is not all told", Makes(before).Why, StringComparison.Ordinal);
        File.WriteAllText(ninja, Manifest);

        WriteTargets(build, "index-1.json", (null, ["obj/part.o"]), (null, []));
        Assert.Equal("no target it builds makes a program or a library, by what CMake says of each", Makes(before).Why);

        WriteModelReply(Path.Combine(build, ".cmake", "api", "v1", "reply"), "index-1.json", [["app.exe"]], [["app.exe"]]);
        Assert.Equal("its build directory holds 2 configurations, and nothing says which of them the build made", Makes(before).Why);

        WriteTargets(build, "index-1.json", ("app.exe", ["app.exe"]));
        File.WriteAllText(Path.Combine(build, ".cmake", "api", "v1", "reply", "error-2.json"), "{}");
        Assert.Equal("a configure failed in its build directory after the last one that answered", Makes(before).Why);
    }

    /// <summary>
    /// Each program CMake's build makes, whole, with the files it is compiled from, as CMake 4.3.2 answers of Ninja
    /// Multi-Config: its own sources, and once those of an object library whose objects are among them, by the path the
    /// library makes each by - never a static library's, nor what a target that makes no program is made of. The
    /// configuration asked for is the one told, whatever case it is spelled in; where none is, the one that is built there,
    /// as the cache says it; and where that says none, or one that is not there is asked for, each is. Where CMake answered nothing, why says what would tell.
    /// </summary>
    [Fact]
    public void Programs_AreToldWithTheFilesEachIsCompiledFrom()
    {
        using var temp = new TempDirectory();
        var source = temp.Combine("source");
        var build = temp.Combine("source", "build");
        var untold = Reader().Programs(build, null);

        Assert.Empty(untold.Made);
        Assert.Equal($"CMake said nothing of the programs '{build}' makes: a build of the leg configures it asking", untold.Why);

        var replies = Directory.CreateDirectory(Path.Combine(build, ".cmake", "api", "v1", "reply")).FullName;

        foreach (var configuration in new[] { "Debug", "Release" })
        {
            var made = $"CMakeFiles/parts.dir/{configuration}/tests";

            Write($"t1-{configuration}.json", new { name = "t1", type = "EXECUTABLE", nameOnDisk = "t1.exe", artifacts = Paths($"{configuration}/t1.pdb", $"{configuration}/t1.exe"), sources = Paths("tests/t1.c", $"build/{made}/a.c.obj", $"build/{made}/b.c.obj") });
            Write($"parts-{configuration}.json", new { name = "parts", type = "OBJECT_LIBRARY", artifacts = Paths($"{made}/a.c.obj", $"{made}/b.c.obj"), sources = Paths("tests/a.c", "tests/b.c") });
            Write($"calc-{configuration}.json", new { name = "calc", type = "STATIC_LIBRARY", nameOnDisk = "calc.lib", artifacts = Paths($"{configuration}/calc.lib"), sources = Paths("src/calc.c") });
            Write($"docs-{configuration}.json", new { name = "docs", type = "UTILITY", sources = Paths("docs.md") });
        }

        Write("model.json", new
        {
            paths = new { source, build },
            configurations = new[] { "Debug", "Release" }.Select(name => new { name, targets = new[] { "t1", "parts", "calc", "docs" }.Select(target => new { jsonFile = $"{target}-{name}.json" }) }),
        });
        File.WriteAllText(Path.Combine(replies, "index-1.json"), """{ "reply": { "codemodel-v2": { "jsonFile": "model.json" } } }""");

        var debug = Reader().Programs(build, "debug");
        var program = Assert.Single(debug.Made);

        Assert.Null(debug.Why);
        Assert.Equal(("t1", Path.Combine(build, "Debug", "t1.exe")), (program.Target, program.File));
        Assert.Equal([Path.Combine(source, "tests", "t1.c"), Path.Combine(source, "tests", "a.c"), Path.Combine(source, "tests", "b.c")], program.Sources);

        foreach (var each in new[] { null, "RelWithDebInfo" })
        {
            Assert.Equal([Path.Combine(build, "Debug", "t1.exe"), Path.Combine(build, "Release", "t1.exe")], Reader().Programs(build, each).Made.Select(one => one.File));
        }

        // What is built there: what the harness's build was told, or else what build.ninja includes the steps of; never what a project set in the cache for itself.
        const string Several = "CMAKE_GENERATOR:INTERNAL=Ninja Multi-Config\nCMAKE_BUILD_TYPE:STRING=Debug\nCMAKE_CONFIGURATION_TYPES:STRING=Debug;Release\n";
        const string Studio = "CMAKE_GENERATOR:INTERNAL=Visual Studio 18 2026\nCMAKE_BUILD_TYPE:STRING=Debug\n";
        string[] both = ["Debug", "Release"];

        // A command of the project's own makes a file of each configuration, and one that is the same for both.
        Directory.CreateDirectory(Path.Combine(build, "CMakeFiles"));
        File.WriteAllText(Path.Combine(build, "CMakeFiles", "TargetDirectories.txt"), $"{build.Replace('\\', '/')}/CMakeFiles/gen.dir\n");
        File.WriteAllText(
            Path.Combine(build, "gen.vcxproj"),
            $"<Project><ItemGroup><CustomBuild Include=\"gen.rule\">{string.Concat(both.Select(name => $"<Outputs Condition=\"'$(Configuration)|$(Platform)'=='{name}|x64'\">{Path.Combine(build, name, "gen.txt")};{Path.Combine(build, "Debug", "same.txt")}</Outputs>"))}</CustomBuild>"
                + $"<CustomBuild Include=\"one.rule\"><Outputs Condition=\"'$(Configuration)|$(Platform)'=='Debug|x64'\">{Path.Combine(build, "Debug", "one.txt")}</Outputs></CustomBuild></ItemGroup></Project>");

        foreach (var (cache, told, included, built) in new (string, string?, string?, string[])[]
        {
            (Studio, "Release", null, ["Release"]), (Studio, null, null, both), (Several, null, "Release", ["Release"]), (Several, "Debug", "Release", ["Debug"]), (Several, null, null, both),
        })
        {
            File.WriteAllText(Path.Combine(build, BuildDirectoryGuard.CMakeCacheFileName), cache);
            File.WriteAllText(Path.Combine(build, BuildRecord.FileName), new BuildRecord(null, "v", null, new Dictionary<string, string>(), new Dictionary<string, DateTime>()) { Configuration = told }.Write());
            File.WriteAllText(Path.Combine(build, "build.ninja"), $"# made\n\n{(included is null ? string.Empty : $"include CMakeFiles/impl-{included}.ninja\n")}\nbuild test: phony\n");

            // Ninja Multi-Config alone writes one for each configuration.
            foreach (var name in both)
            {
                File.Delete(Path.Combine(build, $"build-{name}.ninja"));

                if (cache == Several)
                {
                    File.WriteAllText(Path.Combine(build, $"build-{name}.ninja"), $"rule run\n  command = tool\nbuild {name}/gen.txt Debug/same.txt: run\n{(name == "Debug" ? "build Debug/one.txt: run\n" : string.Empty)}build of_{name}: phony {name}/gen.txt\n");
                }
            }

            Assert.Equal(built.Select(name => Path.Combine(build, name, "t1.exe")), Reader().Programs(build, null).Made.Select(one => one.File));
            var isNinjas = cache == Several && built.Length == 1;
            Assert.Equal(isNinjas ? ["-f", $"build-{built[0]}.ninja"] : [], NinjaManifest.Given(new HarnessFactory().FileSystem, build));
            Assert.Equal(isNinjas, NinjaManifest.Read(new HarnessFactory().FileSystem, build, PlatformId.Windows).EdgeFor($"of_{built[0]}") is not null);

            // Of what is declared, and of what ctest is told, only what CMake says is another configuration's alone.
            string At(string path) => Path.Combine([build, .. path.Split('/')]);
            var (own, others) = Reader().OfAnother(build, [At("Debug/t1.exe"), At("Release/t1.exe"), At("Debug/gen.txt"), At("Release/gen.txt"), At("Debug/same.txt"), At("Debug/one.txt"), At("deps/Debug/z.dll"), At("app.exe")]);
            var another = built is [var one] ? both.Single(name => name != one) : null;

            Assert.Equal(another is null ? null : built[0], own);
            Assert.Equal(another is null ? [] : [new(At($"{another}/t1.exe"), another), new(At($"{another}/gen.txt"), another), .. another == "Debug" ? new KeyValuePair<string, string>[] { new(At("Debug/one.txt"), another) } : []], others);

            // Where a generator's files are not read, what the targets say is told all the same.
            if (another is not null)
            {
                var projects = File.ReadAllText(Path.Combine(build, "gen.vcxproj"));
                File.Delete(Path.Combine(build, $"build-{another}.ninja"));
                File.WriteAllText(Path.Combine(build, "gen.vcxproj"), "<Project>");
                Assert.Equal([new(At($"{another}/t1.exe"), another)], Reader().OfAnother(build, [At($"{another}/t1.exe"), At($"{another}/gen.txt")]).Files);
                File.WriteAllText(Path.Combine(build, "gen.vcxproj"), projects);
            }
            Assert.Equal(another is not null, Reader().TestsOfAnother(build, another?.ToUpperInvariant() ?? "Debug")?.Contains($"is of '{built[0]}', so what it tested is another build's; write '-C', '{{buildType}}'", StringComparison.Ordinal) == true);
            Assert.Null(Reader().TestsOfAnother(build, built[0].ToLowerInvariant()));
            Assert.Null(Reader().TestsOfAnother(build, "Nightly"));
        }

        // A library the program's link does not name is the build's, and not the program's.
        Assert.Empty(program.Links);
        Assert.Equal(["calc"], debug.Libraries.Select(library => library.Target));

        File.Delete(Path.Combine(replies, "t1-Debug.json"));
        Assert.StartsWith($"what CMake says of the programs '{build}' makes could not be read: ", Reader().Programs(build, "Debug").Why, StringComparison.Ordinal);

        static object[] Paths(params string[] paths) => [.. paths.Select(path => new { path })];

        void Write(string name, object answer) => File.WriteAllText(Path.Combine(replies, name), System.Text.Json.JsonSerializer.Serialize(answer));
    }

    /// <summary>
    /// The libraries a program links are those its link names by their files, as CMake 4.3.2 was measured to answer: from the
    /// build directory by Ninja, and by MinGW Makefiles from the target's own; one of a name with a blank in quotes, one behind
    /// an option of the linker's, and a shared one's own libraries by that one's link. One it is only built after is among its
    /// dependencies and in no link, and is none.
    /// </summary>
    [Theory]
    [InlineData("lib/my lib/")]
    [InlineData("../lib/my lib/")]
    public void Programs_AreToldWithTheLibrariesEachLinks(string from)
    {
        using var temp = new TempDirectory();
        var build = temp.Combine("build");
        var replies = Directory.CreateDirectory(Path.Combine(build, ".cmake", "api", "v1", "reply")).FullName;

        Write("t1", "EXECUTABLE", "tests", "tests/t1.exe", "tests/t1.c", $"\"{from}libtestmain.a\"", $"\"{from}libouter.dll.a\"", $"-Wl,-force_load,\"{from}libwhole.a\"", "-lkernel32 -luser32", "-Wl,--pop-state");
        Write("testmain", "STATIC_LIBRARY", "lib/my lib", "lib/my lib/libtestmain.a", "lib/main.c");
        Write("whole", "STATIC_LIBRARY", "lib/my lib", "lib/my lib/libwhole.a", "lib/whole.c");
        Write("outer", "SHARED_LIBRARY", "lib/my lib", "lib/my lib/libouter.dll.a", "lib/outer.c", from.StartsWith("..", StringComparison.Ordinal) ? "libinner.dll.a" : $"\"{from}libinner.dll.a\"");
        Write("inner", "SHARED_LIBRARY", "lib/my lib", "lib/my lib/libinner.dll.a", "lib/inner.c");
        Write("after", "STATIC_LIBRARY", "lib/my lib", "lib/my lib/libafter.a", "lib/after.c");
        File.WriteAllText(
            Path.Combine(replies, "model.json"),
            System.Text.Json.JsonSerializer.Serialize(new { paths = new { source = temp.Path, build }, configurations = new[] { new { name = "", targets = new[] { "t1", "testmain", "whole", "outer", "inner", "after" }.Select(target => new { jsonFile = $"{target}.json" }) } } }));
        File.WriteAllText(Path.Combine(replies, "index-1.json"), """{ "reply": { "codemodel-v2": { "jsonFile": "model.json" } } }""");

        var told = Reader().Programs(build, null);
        var program = Assert.Single(told.Made);

        Assert.Null(told.Why);
        Assert.Equal(["testmain", "outer", "whole"], program.Links.Select(library => library.Target));
        Assert.Equal(["inner"], program.Links[1].Links.Select(library => library.Target));
        Assert.Empty(program.Unnamed);
        Assert.Equal([temp.Combine("lib", "main.c")], program.Links[0].Sources);
        Assert.Equal(["after", "inner", "outer", "testmain", "whole"], told.Libraries.Select(library => library.Target).Order(StringComparer.Ordinal));

        void Write(string name, string type, string directory, string artifact, string source, params string[] link)
            => File.WriteAllText(
                Path.Combine(replies, $"{name}.json"),
                System.Text.Json.JsonSerializer.Serialize(new
                {
                    name,
                    type,
                    nameOnDisk = Path.GetFileName(artifact),
                    paths = new { build = directory, source = directory },
                    artifacts = new[] { new { path = artifact } },
                    sources = new[] { new { path = source } },
                    id = $"{name}::@1",
                    dependencies = name == "after" ? [] : new[] { new { id = "after::@1", backtrace = 0 } },
                    backtraceGraph = new { commands = new[] { "add_dependencies" }, nodes = new[] { new { command = 0 } } },
                    link = new { commandFragments = link.Select(fragment => new { fragment, role = "libraries" }) },
                }));
    }

    /// <summary>
    /// A library with a version is joined to what links it by what CMake says of both: its answer of a small build on Linux, as CMake
    /// 4.3.2 wrote it for Ninja (<c>fixtures/cmake-versioned</c>), whose artifacts are <c>libcalc.so</c>, <c>libbase.so</c> and
    /// <c>lib/libplainly.so</c>, and whose links name <c>libcalc.so.1</c>, <c>libbase.so.3.2.1</c> and
    /// <c>lib/libplainly.so.2.0</c>. One a program is only built after, and a module library, are linked by none, and nothing is
    /// left untold.
    /// </summary>
    [Fact]
    public void Programs_OfVersionedLibraries_AreToldAsCMakeAnswersThem()
    {
        using var temp = new TempDirectory();
        var build = temp.Combine("build");
        var replies = Directory.CreateDirectory(Path.Combine(build, ".cmake", "api", "v1", "reply")).FullName;

        foreach (var file in Directory.EnumerateFiles(Path.Combine(Prose.RepositoryRoot(), "tests", "dss-harness-test", "fixtures", "cmake-versioned")))
        {
            File.WriteAllText(
                Path.Combine(replies, Path.GetFileName(file)),
                File.ReadAllText(file).Replace("{build}", build.Replace('\\', '/'), StringComparison.Ordinal).Replace("{source}", temp.Path.Replace('\\', '/'), StringComparison.Ordinal));
        }

        var told = Reader().Programs(build, null);

        Assert.Null(told.Why);
        Assert.Equal(
            ["t: calc, base", "u: plain, outer, core"],
            told.Made.Select(program => $"{program.Target}: {string.Join(", ", program.Links.Select(library => library.Target))}").Order(StringComparer.Ordinal));
        Assert.All(told.Made, program => Assert.Empty(program.Unnamed));

        var libraries = told.Libraries.ToDictionary(library => library.Target);

        Assert.Equal(["base", "core"], libraries["calc"].Links.Select(library => library.Target));
        Assert.Equal([temp.Combine("src", "calc.c")], libraries["calc"].Sources);
        Assert.Equal((CMakeLibraryKind.Shared, CMakeLibraryKind.Static, CMakeLibraryKind.Module), (libraries["base"].Kind, libraries["outer"].Kind, libraries["plug"].Kind));
        Assert.All(told.Libraries, library => Assert.Empty(library.Unnamed));
    }

    /// <summary>
    /// A shared library's file as a link names it on macOS - with its version before its ending, or among a framework's versions - is
    /// the one CMake says the library makes, where the program depends on it; another file of a name that only begins alike, or of
    /// another directory, is not. One a program depends on that no word of its link names is said.
    /// </summary>
    [Theory]
    [InlineData("libcalc.dylib", "libcalc.3.2.dylib", true)]
    [InlineData("Calc.framework/Calc", "Calc.framework/Versions/A/Calc", true)]
    [InlineData("libcalc.so", "libcalcs.so.1", false)]
    [InlineData("libcalc.so", "elsewhere/libcalc.so.1", false)]
    public void Programs_AreToldTheLibraryALinkNamesByItsVersion_OrThatNoneDoes(string artifact, string named, bool linked)
    {
        using var temp = new TempDirectory();
        var build = temp.Combine("build");
        var replies = Directory.CreateDirectory(Path.Combine(build, ".cmake", "api", "v1", "reply")).FullName;

        Write("calc", new { name = "calc", id = "calc::@1", type = "SHARED_LIBRARY", artifacts = new[] { new { path = artifact } }, sources = new[] { new { path = "src/calc.c" } } });
        Write("t", new
        {
            name = "t",
            id = "t::@1",
            type = "EXECUTABLE",
            nameOnDisk = "t",
            artifacts = new[] { new { path = "t" } },
            sources = new[] { new { path = "t.c" } },
            dependencies = new[] { new { id = "calc::@1", backtrace = 0 } },
            backtraceGraph = new { commands = new[] { "target_link_libraries" }, nodes = new[] { new { command = 0 } } },
            link = new { commandFragments = new[] { new { fragment = named, role = "libraries" } } },
        });
        Write("model", new { paths = new { source = temp.Path, build }, configurations = new[] { new { name = "", targets = new[] { new { jsonFile = "calc.json" }, new { jsonFile = "t.json" } } } } });
        Write("index-1", new { reply = new Dictionary<string, object> { ["codemodel-v2"] = new { jsonFile = "model.json" } } });

        var program = Assert.Single(Reader().Programs(build, null).Made);

        Assert.Equal(linked ? ["calc"] : [], program.Links.Select(library => library.Target));
        Assert.Equal(linked ? [] : ["calc"], program.Unnamed.Select(library => library.Target));

        void Write(string name, object answer) => File.WriteAllText(Path.Combine(replies, $"{name}.json"), System.Text.Json.JsonSerializer.Serialize(answer));
    }

    /// <summary>What is behind a shared library is told once, of it: as many programs as link one that heads a chain of as many are told in work linear in both.</summary>
    [Fact]
    public void Programs_ThatLinkTheHeadOfAChain_AreToldInWorkLinearInBoth()
    {
        using var temp = new TempDirectory();

        LinearWork.Holds(
            size =>
            {
                var build = temp.Combine($"build{size}");
                var replies = Directory.CreateDirectory(Path.Combine(build, ".cmake", "api", "v1", "reply")).FullName;
                var names = new List<string>();

                for (var at = 0; at < size; at++)
                {
                    Write($"l{at}", "SHARED_LIBRARY", $"libl{at}.so", at + 1 < size ? at + 1 : null);
                    Write($"t{at}", "EXECUTABLE", $"t{at}", 0);
                }

                Save("model", new { paths = new { source = temp.Path, build }, configurations = new[] { new { name = "", targets = names.Select(name => new { jsonFile = $"{name}.json" }) } } });
                Save("index-1", new { reply = new Dictionary<string, object> { ["codemodel-v2"] = new { jsonFile = "model.json" } } });

                return () =>
                {
                    var told = Reader().Programs(build, null);

                    Assert.Equal(size, told.Made.Count);
                    Assert.All(told.Made, program => Assert.Equal("l0", Assert.Single(program.Links).Target));
                };

                void Write(string name, string type, string artifact, int? linked)
                {
                    names.Add(name);
                    Save(name, new
                    {
                        name,
                        id = $"{name}::@1",
                        type,
                        nameOnDisk = artifact,
                        artifacts = new[] { new { path = artifact } },
                        sources = new[] { new { path = $"{name}.c" } },
                        dependencies = linked is null ? [] : new[] { new { id = $"l{linked}::@1" } },
                        link = new { commandFragments = linked is null ? [] : new[] { new { fragment = $"libl{linked}.so.1", role = "libraries" } } },
                    });
                }

                void Save(string name, object answer) => File.WriteAllText(Path.Combine(replies, $"{name}.json"), System.Text.Json.JsonSerializer.Serialize(answer));
            },
            10,
            "what programs that link the head of a chain of shared libraries link");
    }

    /// <summary>Writes what CMake answers of one configuration's targets: each by the name of its file on the disk, where it has one, and its artifacts.</summary>
    private static void WriteTargets(string build, string index, params (string? NameOnDisk, string[] Artifacts)[] targets)
    {
        var replies = Directory.CreateDirectory(Path.Combine(build, ".cmake", "api", "v1", "reply")).FullName;

        for (var at = 0; at < targets.Length; at++)
        {
            Write($"target-{at}.json", new { nameOnDisk = targets[at].NameOnDisk, artifacts = targets[at].Artifacts.Select(path => new { path }) });
        }

        Write("model.json", new { configurations = new[] { new { targets = targets.Select((_, at) => new { jsonFile = $"target-{at}.json" }) } } });
        File.WriteAllText(Path.Combine(replies, index), """{ "reply": { "codemodel-v2": { "jsonFile": "model.json" } } }""");

        void Write(string name, object answer) => File.WriteAllText(Path.Combine(replies, name), System.Text.Json.JsonSerializer.Serialize(answer));
    }

    /// <summary>
    /// What one of the leg's own targets is built as, inside the tree and outside the build directory, is there where a link
    /// to nothing stands at its name, as itself: judged as what a build below makes is (red where the look follows the link,
    /// <see cref="CMakeToolchainReader.NotKept"/>). A directory there is none of it, and nothing there was not built.
    /// </summary>
    [Fact]
    public void NotKept_CountsALinkToNothing_AsWhatATargetOfItsOwnIsBuiltAs()
    {
        using var temp = new TempDirectory();
        var cmake = new ProjectConfig { Name = "app", Type = "cmake" };
        var build = temp.Combine("build");
        var replies = Directory.CreateDirectory(Path.Combine(build, ".cmake", "api", "v1", "reply")).FullName;
        var app = temp.Combine("out", "app");
        var files = new PhysicalFileSystem(FilePermissionsFactory.Create());

        WriteModelReply(replies, "index-1.json", [[app]]);
        Assert.Null(Reader().NotKept(cmake, temp.Path, build, []));

        Assert.StartsWith(
            $"its build makes {app} outside the leg's build directory, ",
            new CMakeToolchainReader(new LinkToNothingAt(files, app), new HostPlatform()).NotKept(cmake, temp.Path, build, []),
            StringComparison.Ordinal);

        Directory.CreateDirectory(app);
        Assert.Null(Reader().NotKept(cmake, temp.Path, build, []));
    }

    /// <summary>
    /// What says that a project of ExternalProject's has its directories is among what its target makes, by the rule that
    /// does: where it is outside the build directory, it is named. No other rule or source is. Where what is made is
    /// reached through a link, it is where that leads; and so is the build directory.
    /// </summary>
    [Fact]
    public void NotKept_NamesWhatIsRecordedOutside_AndGoesByWhereALinkLeads()
    {
        using var temp = new TempDirectory();
        using var elsewhere = new TempDirectory();
        var build = temp.Combine("build");
        var replies = Directory.CreateDirectory(Path.Combine(build, ".cmake", "api", "v1", "reply")).FullName;

        string? NotKept(string target, string? by = null)
        {
            File.WriteAllText(Path.Combine(replies, "target.json"), target.Replace("{at}", elsewhere.Path.Replace('\\', '/'), StringComparison.Ordinal));

            return Reader().NotKept(new ProjectConfig { Name = "app", Type = "cmake" }, temp.Path, by ?? build, []);
        }

        File.WriteAllText(Path.Combine(replies, "index-1.json"), """{ "reply": { "codemodel-v2": { "jsonFile": "model.json" } } }""");
        File.WriteAllText(Path.Combine(replies, "model.json"), """{ "configurations": [ { "targets": [ { "jsonFile": "target.json" } ] } ] }""");

        const string Generated = "\"isGenerated\": true";

        Assert.Null(NotKept($$"""{ "sources": [ { "path": "{at}/one-build.rule", {{Generated}} }, { "path": "{at}/one-mkdir.rule" }, { "path": "{at}/one-mkdir", {{Generated}} } ] }"""));
        Assert.StartsWith(
            $"its build makes {elsewhere.Combine("one-mkdir")} outside ",
            NotKept($$"""{ "sources": [ { "path": "{at}/one-mkdir.rule", {{Generated}} } ] }"""),
            StringComparison.Ordinal);

        const string Linked = """{ "artifacts": [ { "path": "link/app" } ], "sources": [ { "path": "BUILD/link/a.cpp", "isGenerated": true } ] }""";

        Directory.CreateDirectory(Path.Combine(build, "kept"));
        TestLinks.DirectoryLink(Path.Combine(build, "link"), Path.Combine(build, "kept"));
        Assert.Null(NotKept(Linked));

        Directory.Delete(Path.Combine(build, "link"));
        TestLinks.DirectoryLink(Path.Combine(build, "link"), elsewhere.Path);
        Assert.Null(NotKept(Linked));
        elsewhere.WriteFile("app");
        Assert.StartsWith($"its build makes {Path.Combine(build, "link", "app")} outside ", NotKept(Linked), StringComparison.Ordinal);
        Assert.Equal(
            [Path.Combine(build, "link", "a.cpp")],
            NotKept(Linked.Replace("BUILD", build.Replace('\\', '/'), StringComparison.Ordinal)) is null
                ? []
                : Reader().GeneratedOutside(new ProjectConfig { Name = "app", Type = "cmake" }, build));

        TestLinks.DirectoryLink(temp.Combine("reached"), build);
        temp.WriteFile(Path.Combine("build", "kept", "app"));
        Assert.Null(NotKept("""{ "artifacts": [ { "path": "kept/app" } ] }""", temp.Combine("reached")));
    }

    /// <summary>
    /// Of what is outside the build directory, only what ninja builds counts, where its manifest says all of it: with every
    /// target, or with those the project names, and what each of them is only ordered after. Each counts of what it says
    /// nothing of, as where another file of it cannot be read, or where the target is not one of its own; and a name of
    /// other targets makes nothing.
    /// </summary>
    [Theory]
    [InlineData("build all: phony app\nbuild app: link a.o || {tool}\nbuild {tool}: link t.o\nbuild {asked}: link u.o\n", null, "tool")]
    [InlineData("build all: phony app\nbuild app: link a.o |@ {tool}\nbuild {tool}: link t.o\nbuild {asked}: link u.o\n", null, "tool")]
    [InlineData("build all: phony app\nbuild app: link a.o | {tool}\nbuild {tool}: link t.o\nbuild {asked}: link u.o\n", null, "tool")]
    [InlineData("build all: phony {tool}\nbuild {tool}: link t.o\nbuild {asked}: link u.o\n", "{asked}", "asked")]
    [InlineData("build all: phony {tool} {asked}\nbuild {tool}: link t.o\nbuild {asked}: phony t.o\n", null, "tool")]
    [InlineData("build all: phony app\nbuild app: link a.o\n", null, "")]
    [InlineData("build all: phony app\nbuild app: link a.o\ninclude gone.ninja\n", null, "asked,tool")]
    [InlineData("build {tool}: link t.o\n", null, "asked,tool")]
    public void OfWhatIsOutside_OnlyWhatNinjaBuildsCounts(string manifest, string? target, string counted)
    {
        using var temp = new TempDirectory();
        var build = temp.Combine("build");
        var tool = temp.WriteFile("tool").Replace('\\', '/');
        var asked = temp.WriteFile("asked").Replace('\\', '/');

        string Spelled(string text) => text
            .Replace("{tool}", tool.Replace(":", "$:", StringComparison.Ordinal).Replace(" ", "$ ", StringComparison.Ordinal), StringComparison.Ordinal)
            .Replace("{asked}", asked.Replace(":", "$:", StringComparison.Ordinal).Replace(" ", "$ ", StringComparison.Ordinal), StringComparison.Ordinal);

        WriteReply(temp, "index-1.json", "toolchains-v1-a.json", ("GNU", "13.2.0"));
        WriteModelReply(Path.Combine(build, ".cmake", "api", "v1", "reply"), "index-2.json", [[tool], [asked]]);
        File.WriteAllText(Path.Combine(build, NinjaDependencyCheck.ManifestFileName), Spelled(manifest));

        var project = new ProjectConfig { Name = "app", Type = "cmake", Targets = target is null ? [] : [target.Replace("{asked}", asked, StringComparison.Ordinal)] };
        var said = Reader().NotKept(project, temp.Path, build, []);

        Assert.Equal(counted.Length == 0 ? [] : counted.Split(','), new[] { "asked", "tool" }.Where(name => said?.Contains(temp.Combine(name), StringComparison.Ordinal) == true));
        Assert.Equal(counted.Length == 0, said is null);
    }

    /// <summary>
    /// A source that is generated outside the build directory is told of whole, from where the sources are: no other, and
    /// none where that cannot be read.
    /// </summary>
    [Fact]
    public void GeneratedOutside_NamesTheSourcesThatAreGenerated()
    {
        using var temp = new TempDirectory();
        var cmake = new ProjectConfig { Name = "app", Type = "cmake" };
        var build = temp.Combine("build");
        var replies = Directory.CreateDirectory(Path.Combine(build, ".cmake", "api", "v1", "reply")).FullName;
        var source = temp.Combine("source").Replace('\\', '/');
        var whole = temp.Combine("other", "b.cpp").Replace('\\', '/');

        Assert.Empty(Reader().GeneratedOutside(cmake, build));

        File.WriteAllText(Path.Combine(replies, "index-1.json"), """{ "reply": { "codemodel-v2": { "jsonFile": "model.json" } } }""");
        File.WriteAllText(
            Path.Combine(replies, "model.json"),
            $$"""{ "paths": { "source": "{{source}}" }, "configurations": [ { "targets": [ { "jsonFile": "target.json" }, { "jsonFile": "target.json" } ] } ] }""");
        File.WriteAllText(
            Path.Combine(replies, "target.json"),
            $$"""
            { "sources": [ { "path": "app.cpp" }, { "path": "a.cpp", "isGenerated": true }, { "path": "c.cpp", "isGenerated": false },
                           { "path": "{{whole}}", "isGenerated": true }, { "path": "{{build.Replace('\\', '/')}}/d.cpp", "isGenerated": true } ] }
            """);

        Assert.Equal([temp.Combine("other", "b.cpp"), temp.Combine("source", "a.cpp")], Reader().GeneratedOutside(cmake, build));

        File.WriteAllText(Path.Combine(replies, "target.json"), "{ not json");
        Assert.Empty(Reader().GeneratedOutside(cmake, build));
    }

    /// <summary>
    /// Where a source CMake says it generates, or keeps, outside the build directory leads past a place the walk could not see
    /// past, neither what is generated outside nor what is not the leg's alone is told as none, nor read as spelt: it is
    /// raised, naming that place, for the build that asked to refuse.
    /// </summary>
    [Fact]
    public void ASourceGeneratedPastAnUntoldPlace_IsRaised_NeverToldAsNone()
    {
        using var temp = new TempDirectory();
        var cmake = new ProjectConfig { Name = "app", Type = "cmake" };
        var build = temp.Combine("build");
        var replies = Directory.CreateDirectory(Path.Combine(build, ".cmake", "api", "v1", "reply")).FullName;
        Directory.CreateDirectory(temp.Combine("elsewhere"));
        TestLinks.DirectoryLink(temp.Combine("other"), temp.Combine("elsewhere"));
        var untold = new UntoldPast(new PhysicalFileSystem(FilePermissionsFactory.Create()), temp.Combine("other"));
        var reader = new CMakeToolchainReader(untold, new HostPlatform());
        var source = temp.Combine("source").Replace('\\', '/');
        var generated = temp.Combine("other", "b.cpp").Replace('\\', '/');

        File.WriteAllText(Path.Combine(replies, "index-1.json"), """{ "reply": { "codemodel-v2": { "jsonFile": "model.json" } } }""");
        File.WriteAllText(
            Path.Combine(replies, "model.json"),
            $$"""{ "paths": { "source": "{{source}}" }, "configurations": [ { "targets": [ { "jsonFile": "target.json" } ] } ] }""");
        File.WriteAllText(
            Path.Combine(replies, "target.json"),
            $$"""{ "artifacts": [ { "path": "{{generated}}" } ], "sources": [ { "path": "{{generated}}", "isGenerated": true } ] }""");

        Assert.Equal(untold.Message(temp.Combine("other")), Assert.Throws<UntoldPathException>(() => reader.GeneratedOutside(cmake, build)).Message);
        Assert.Equal(untold.Message(temp.Combine("other")), Assert.Throws<UntoldPathException>(() => reader.NotKept(cmake, temp.Path, build, [])).Message);
    }

    /// <summary>The directories each compiler looks in by itself are those CMake's record of it names, under each version of CMake's.</summary>
    [Fact]
    public void LooksIn_NamesWhereEachCompilerLooksByItself()
    {
        using var temp = new TempDirectory();

        Assert.Empty(Reader().LooksIn(temp.Combine("build")));

        temp.WriteFile(Path.Combine("build", "CMakeFiles", "4.3.2", "CMakeCCompiler.cmake"), "set(CMAKE_C_IMPLICIT_INCLUDE_DIRECTORIES \"/usr/lib/gcc/13/include;/usr/include\")\n");
        temp.WriteFile(Path.Combine("build", "CMakeFiles", "4.3.2", "CMakeCXXCompiler.cmake"), "set(CMAKE_CXX_COMPILER \"c++\")\nset(CMAKE_CXX_IMPLICIT_INCLUDE_DIRECTORIES \"/usr/include/c++/13;/usr/include\")\n");
        temp.WriteFile(Path.Combine("build", "CMakeFiles", "4.2.0", "CMakeCXXCompiler.cmake"), "set(CMAKE_CXX_IMPLICIT_INCLUDE_DIRECTORIES \"\")\n");
        temp.WriteFile(Path.Combine("build", "CMakeFiles", "4.3.2", "CMakeSystem.cmake"), "set(CMAKE_C_IMPLICIT_INCLUDE_DIRECTORIES \"/none\")\n");

        Assert.Equal(
            ["/usr/include", "/usr/include/c++/13", "/usr/lib/gcc/13/include"],
            Reader().LooksIn(temp.Combine("build")).Order(StringComparer.Ordinal));
    }

    /// <summary>Writes what CMake answers of what it builds: each configuration's targets, each by what it is built as.</summary>
    private static void WriteModelReply(string replies, string index, params string[][][] configurations)
    {
        var models = new List<object>();

        for (var configuration = 0; configuration < configurations.Length; configuration++)
        {
            var targets = new List<object>();

            foreach (var artifacts in configurations[configuration])
            {
                var name = $"target-{configuration}-{targets.Count}-{index}";

                Write(name, artifacts.Length == 0 ? new { type = "UTILITY" } : new { artifacts = artifacts.Select(path => new { path }) });
                targets.Add(new { name = "t", jsonFile = name });
            }

            models.Add(new { targets });
        }

        Write("codemodel-v2-" + index, new { configurations = models });
        File.WriteAllText(Path.Combine(replies, index), $$"""{ "reply": { "codemodel-v2": { "jsonFile": "codemodel-v2-{{index}}" } } }""");

        void Write(string name, object answer) => File.WriteAllText(Path.Combine(replies, name), System.Text.Json.JsonSerializer.Serialize(answer));
    }

    /// <summary>Where a configure did not say which files it read, or said it in words that cannot be read, none are known.</summary>
    [Theory]
    [InlineData("failed")]
    [InlineData("another")]
    [InlineData("error")]
    [InlineData("gone")]
    [InlineData("nowhere")]
    [InlineData("none")]
    [InlineData("malformed")]
    public void ConfiguredFrom_SaysNothing_WhereTheConfigureDidNot(string state)
    {
        using var temp = new TempDirectory();
        var build = temp.Combine("build");
        var asked = Reader().Ask(build);
        var replies = Path.Combine(build, ".cmake", "api", "v1", "reply");

        WriteFilesReply(temp, "index-1.json", temp.Combine("source"), """{ "path": "CMakeLists.txt" }""");
        Assert.Single(Reader().ConfiguredFrom(build, asked)!);

        var answer = Path.Combine(replies, "cmakeFiles-v1-index-1.json");

        switch (state)
        {
            case "failed":
                File.Move(Path.Combine(replies, "index-1.json"), Path.Combine(replies, "error-1.json"));
                break;
            case "another":
                WriteReply(temp, "index-2.json", "toolchains-v1-a.json", ("GNU", "13.2.0"));
                break;
            case "error":
                temp.WriteFile(Path.Combine(replies, "index-1.json"), """{ "reply": { "cmakeFiles-v1": { "error": "unknown request kind" } } }""");
                break;
            case "gone":
                File.Delete(answer);
                break;
            case "nowhere":
                File.WriteAllText(answer, """{ "inputs": [ { "path": "CMakeLists.txt" } ] }""");
                break;
            case "none":
                File.WriteAllText(answer, """{ "paths": { "source": "/source" } }""");
                break;
            default:
                File.WriteAllText(answer, "{ not json");
                break;
        }

        Assert.Null(Reader().ConfiguredFrom(build, asked));
    }

    /// <summary>
    /// The reply CMake 4.3 wrote for a C and C++ project, read back one compiler per language; the
    /// resource compiler it lists with no id is no compiler a build can be held to.
    /// </summary>
    [Fact]
    public void Read_ReadsEachLanguagesCompiler_FromTheReplyCMakeWrote()
    {
        using var temp = new TempDirectory();
        var build = WriteReply(temp, "index-2026-09-19T16-16-05-0385.json", "toolchains-v1-e005b0ba7508d5391e6e.json", ("GNU", "13.2.0"));

        var reading = Reader().Read(build);

        Assert.Null(reading.Unread);
        Assert.Equal([new CompilerFact("C", "GNU", "13.2.0"), new CompilerFact("CXX", "GNU", "13.2.0")], reading.Compilers);
    }

    /// <summary>
    /// The reply CMake 4.3 wrote for a C++ project whose C only a subproject enables - as googletest's
    /// own project() enables it - measured with MSVC: C with the compiler's path and no id, which CMake
    /// identified in that subdirectory alone. C is identified from CMake's own record of it, which names
    /// the same compiler; the resource compiler, which CMake never identifies, is named unidentified,
    /// with why, and never read as a compiler.
    /// </summary>
    [Fact]
    public void Read_IdentifiesALanguageOnlyASubprojectEnabled_FromCMakesOwnRecordOfIt()
    {
        using var temp = new TempDirectory();
        var build = WriteSubprojectReply(temp);

        WriteRecord(build, "C", $"set(CMAKE_C_COMPILER \"{Cl}\")\nset(CMAKE_C_COMPILER_ARG1 \"\")\nset(CMAKE_C_COMPILER_ID \"MSVC\")\nset(CMAKE_C_COMPILER_VERSION \"19.51.36257.0\")\r\n");
        WriteRecord(build, "RC", $"set(CMAKE_RC_COMPILER \"{Rc}\")\nset(CMAKE_RC_COMPILER_ARG1 \"\")\n");

        var reading = Reader().Read(build);

        Assert.Null(reading.Unread);
        Assert.Equal([new CompilerFact("C", "MSVC", "19.51.36257.0"), new CompilerFact("CXX", "MSVC", "19.51.36257.0")], reading.Compilers);
        Assert.Equal("RC", Assert.Single(reading.Unidentified).Key);
        Assert.EndsWith("names no id either", reading.Unidentified["RC"], StringComparison.Ordinal);
    }

    /// <summary>
    /// Such a language is identified from a record of the compiler the answer names, however the answer
    /// names it: under a Visual Studio generator it names no compiler for the language at all, measured
    /// with Visual Studio 18 2026, and a toolchain file's value is kept in the answer as written, where
    /// the record holds what CMake made of it - a path tidied of .. and doubled separators, a list's first
    /// item, and a name alone found as a program, dotted or not.
    /// </summary>
    [Theory]
    [InlineData(null, Cl, "MSVC", "19.51.36257.0")]
    [InlineData("gcc", "/usr/bin/gcc", "GNU", "13.2.0")]
    [InlineData("x86_64-w64-mingw32-gcc-13.2.0", "/usr/bin/x86_64-w64-mingw32-gcc-13.2.0", "GNU", "13.2.0")]
    [InlineData("/opt/gcc/bin/../bin/gcc", "/opt/gcc/bin/gcc", "GNU", "13.2.0")]
    [InlineData("/opt/gcc/bin//gcc", "/opt/gcc/bin/gcc", "GNU", "13.2.0")]
    [InlineData("/opt/gcc/bin/gcc;-m64", "/opt/gcc/bin/gcc", "GNU", "13.2.0")]
    public void Read_IdentifiesSuchALanguage_FromARecordOfTheCompilerTheAnswerNames(string? answered, string recorded, string id, string version)
    {
        using var temp = new TempDirectory();
        var build = WriteSubprojectReply(temp, c: answered);

        WriteRecord(build, "C", $"set(CMAKE_C_COMPILER \"{recorded}\")\nset(CMAKE_C_COMPILER_ID \"{id}\")\nset(CMAKE_C_COMPILER_VERSION \"{version}\")\n");

        Assert.Equal(new CompilerFact("C", id, version), Reader().Read(build).Compilers[0]);
    }

    /// <summary>
    /// What CMake makes of a Windows toolchain file's compiler, measured with CMake 4.3 and MinGW gcc: a
    /// path with the backslashes Windows takes for separators, and one with a doubled separator, each
    /// spelled with forward slashes in the record, its drive in the case written; and a name alone - dotted
    /// or not - found as the program with .exe after it. The record identifies the language each time where the platform
    /// seam says Windows, whatever runs the test, and none of these but a doubled separator where it says another system,
    /// which takes a backslash for a character of a name and adds nothing to one: there a name holding one is a name alone,
    /// found as the program of that name, and on Windows it is a path to another. Red where the machine's own system is
    /// asked in the seam's place, on every system.
    /// </summary>
    /// <param name="answeredInJson">The compiler the answer names, as its JSON spells it.</param>
    /// <param name="recorded">The compiler the record names.</param>
    /// <param name="onWindows">Whether Windows reads the two as one.</param>
    /// <param name="elsewhere">Whether Linux and macOS do.</param>
    [Theory]
    [InlineData(@"C:\\Strawberry\\c\\bin\\gcc.exe", "C:/Strawberry/c/bin/gcc.exe", true, false)]
    [InlineData("c:/Strawberry/c/bin//gcc.exe", "c:/Strawberry/c/bin/gcc.exe", true, true)]
    [InlineData("gcc", "C:/Strawberry/c/bin/gcc.exe", true, false)]
    [InlineData("x86_64-w64-mingw32-gcc-13.2.0", "C:/Strawberry/c/bin/x86_64-w64-mingw32-gcc-13.2.0.exe", true, false)]
    [InlineData(@"/opt\\gcc/bin/gcc", "/opt/gcc/bin/gcc", true, false)]
    [InlineData(@"bin\\gcc", @"/usr/bin/bin\gcc", false, true)]
    public void Read_IdentifiesSuchALanguage_AsCMakeMakesACompilerOfAWindowsToolchainFile(string answeredInJson, string recorded, bool onWindows, bool elsewhere)
    {
        using var temp = new TempDirectory();

        // The answer's JSON, which escapes each backslash.
        var build = WriteSubprojectReply(temp, c: answeredInJson);

        WriteRecord(build, "C", $"set(CMAKE_C_COMPILER \"{recorded}\")\nset(CMAKE_C_COMPILER_ID \"GNU\")\nset(CMAKE_C_COMPILER_VERSION \"13.2.0\")\n");

        foreach (var system in Enum.GetValues<PlatformId>())
        {
            var read = new CMakeToolchainReader(new PhysicalFileSystem(FilePermissionsFactory.Create()), new SaidPlatform(system)).Read(build);

            if (system == PlatformId.Windows ? onWindows : elsewhere)
            {
                Assert.Equal(new CompilerFact("C", "GNU", "13.2.0"), read.Compilers[0]);
            }
            else
            {
                Assert.Equal(["CXX"], read.Compilers.Select(compiler => compiler.Language));
                Assert.EndsWith($"names '{recorded}', another compiler", read.Unidentified["C"], StringComparison.Ordinal);
            }
        }
    }

    /// <summary>
    /// A name alone is found as a program as CMake's find_program finds it on the system the platform seam says CMake ran
    /// on, whatever runs the test: on Windows with .com or .exe after it, so a record naming either identifies the language;
    /// elsewhere of exactly that name, so such a record names another program. Red where the machine's own system is asked
    /// in the seam's place.
    /// </summary>
    /// <param name="system">The system the seam says.</param>
    /// <param name="recorded">The compiler the record names.</param>
    [Theory]
    [InlineData(PlatformId.Windows, "/usr/bin/gcc.exe")]
    [InlineData(PlatformId.Windows, "/usr/bin/gcc.com")]
    [InlineData(PlatformId.Linux, "/usr/bin/gcc.exe")]
    [InlineData(PlatformId.Linux, "/usr/bin/gcc.com")]
    [InlineData(PlatformId.MacOs, "/usr/bin/gcc.exe")]
    public void Read_FindsANameAloneWithAnExtension_OnlyWhereTheSeamSaysWindows(PlatformId system, string recorded)
    {
        using var temp = new TempDirectory();
        var build = WriteSubprojectReply(temp, c: "gcc");

        WriteRecord(build, "C", $"set(CMAKE_C_COMPILER \"{recorded}\")\nset(CMAKE_C_COMPILER_ID \"GNU\")\nset(CMAKE_C_COMPILER_VERSION \"13.2.0\")\n");

        var read = new CMakeToolchainReader(new PhysicalFileSystem(FilePermissionsFactory.Create()), new SaidPlatform(system)).Read(build);

        if (system == PlatformId.Windows)
        {
            Assert.Equal(new CompilerFact("C", "GNU", "13.2.0"), read.Compilers[0]);
        }
        else
        {
            Assert.Equal(["CXX"], read.Compilers.Select(compiler => compiler.Language));
            Assert.EndsWith($"names '{recorded}', another compiler", read.Unidentified["C"], StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// An answer whose path holds a NUL names no file, and ties no record to itself: the language is
    /// unidentified, and the rest of the answer is still read.
    /// </summary>
    [Fact]
    public void Read_TiesNoRecordToAPathHoldingANul()
    {
        using var temp = new TempDirectory();

        // The answer's JSON, which escapes the NUL.
        var build = WriteSubprojectReply(temp, c: "/opt/gcc\\u0000/bin/gcc");

        WriteRecord(build, "C", "set(CMAKE_C_COMPILER \"/opt/gcc/bin/gcc\")\nset(CMAKE_C_COMPILER_ID \"GNU\")\n");

        var reading = Reader().Read(build);

        Assert.Equal(["CXX"], reading.Compilers.Select(compiler => compiler.Language));
        Assert.EndsWith("names '/opt/gcc/bin/gcc', another compiler", reading.Unidentified["C"], StringComparison.Ordinal);
    }

    /// <summary>
    /// A record nothing ties to the answer identifies nothing, as a configure after the answer's can leave
    /// one - one that identified another compiler and then failed writes no answer: a record of another
    /// compiler than the answer names, by path or by a toolchain file's program name, and one naming none.
    /// </summary>
    [Theory]
    [InlineData("C:/Strawberry/c/bin/gcc.exe", Cl, $"names '{Cl}', another compiler")]
    [InlineData("gcc", "C:/Program Files/LLVM/bin/clang.exe", "names 'C:/Program Files/LLVM/bin/clang.exe', another compiler")]
    [InlineData(Cl, null, "names no compiler")]
    public void Read_IdentifiesNothingFromARecordNothingTiesToTheAnswer(string? answered, string? recorded, string expected)
    {
        using var temp = new TempDirectory();
        var build = WriteSubprojectReply(temp, c: answered);
        var names = recorded is null ? string.Empty : $"set(CMAKE_C_COMPILER \"{recorded}\")\n";

        WriteRecord(build, "C", $"{names}set(CMAKE_C_COMPILER_ID \"MSVC\")\nset(CMAKE_C_COMPILER_VERSION \"19.51.36257.0\")\n");

        var reading = Reader().Read(build);

        Assert.Equal(["CXX"], reading.Compilers.Select(compiler => compiler.Language));
        Assert.StartsWith($"its answer names {(answered is null ? "no compiler" : $"'{answered}'")} for C and no id, and its record of identifying C's compiler, ", reading.Unidentified["C"], StringComparison.Ordinal);
        Assert.EndsWith(expected, reading.Unidentified["C"], StringComparison.Ordinal);
    }

    /// <summary>
    /// A record is tied to the answer by the compiler it names, never by when either was written: a host
    /// whose clock steps forward for a moment stamps the configure's own record after its answer - measured
    /// on a WSL host, two files written a fraction of a second apart dated 24 seconds apart - and a phase
    /// that starts and ends outside the step measures no drift. Identified for the configure it asked, and
    /// for a directory read afresh, whether or not the answer names a compiler.
    /// </summary>
    [Theory]
    [InlineData(true, "/usr/bin/gcc")]
    [InlineData(false, "/usr/bin/gcc")]
    [InlineData(true, null)]
    [InlineData(false, null)]
    public void Read_IdentifiesALanguage_FromARecordAClockStepDatedAfterTheAnswer(bool asked, string? answered)
    {
        using var temp = new TempDirectory();
        var reader = Reader();
        var question = asked ? reader.Ask(temp.Combine("build")) : null;
        var build = WriteSubprojectReply(temp, c: answered);

        WriteRecord(build, "C", "set(CMAKE_C_COMPILER \"/usr/bin/gcc\")\nset(CMAKE_C_COMPILER_ID \"GNU\")\nset(CMAKE_C_COMPILER_VERSION \"13.3.0\")\n", Answered.AddSeconds(24));

        var reading = reader.Read(build, question);

        Assert.False(reading.Unidentified.ContainsKey("C"), reading.Unidentified.GetValueOrDefault("C"));
        Assert.Equal(new CompilerFact("C", "GNU", "13.3.0"), reading.Compilers[0]);
    }

    /// <summary>
    /// A configure that failed since the answer can have identified the compiler again, whatever it
    /// identified: CMake 4 leaves its error index beside the last answer, where a configure that answers
    /// removes every one before it, and a record beside one identifies nothing for a directory read afresh,
    /// even a record of the compiler the answer names. A configure this build asked is read for what it
    /// answered alone, beside whatever error index was there before it.
    /// </summary>
    [Fact]
    public void Read_IdentifiesNothingFromARecord_WhereAConfigureFailedSinceTheAnswer()
    {
        using var temp = new TempDirectory();
        var reader = Reader();
        var build = WriteSubprojectReply(temp);
        var replies = Path.Combine(build, ".cmake", "api", "v1", "reply");
        const string Failed = "error-2026-09-22T12-01-00-0000.json";

        WriteRecord(build, "C", $"set(CMAKE_C_COMPILER \"{Cl}\")\nset(CMAKE_C_COMPILER_ID \"MSVC\")\nset(CMAKE_C_COMPILER_VERSION \"19.51.36257.0\")\n");
        temp.WriteFile(Path.Combine(replies, Failed), """{ "reply": { "toolchains-v1": { "error": "no buildsystem generated" } } }""");

        var afresh = reader.Read(build);

        Assert.Equal(["CXX"], afresh.Compilers.Select(compiler => compiler.Language));
        Assert.EndsWith($"can be a later configure's: CMake's '{Failed}' says one failed since that answer", afresh.Unidentified["C"], StringComparison.Ordinal);

        var asked = reader.Ask(build);
        WriteSubprojectReply(temp, index: "index-2026-09-22T12-02-00-0000.json");

        Assert.Equal(new CompilerFact("C", "MSVC", "19.51.36257.0"), reader.Read(build, asked).Compilers[0]);
    }

    /// <summary>
    /// A language the answer names no id for, where CMake's record does not identify it, is named
    /// unidentified with why - never read as any compiler: no record, one with no id, and an index
    /// naming no version to find it under - saying what the answer named, or that it named nothing.
    /// </summary>
    [Theory]
    [InlineData("missing", Cl, "is not there")]
    [InlineData("missing", null, "is not there")]
    [InlineData("no-id", Cl, "names no id either")]
    [InlineData("no-version", Cl, "its index names no CMake version, which its record of identifying C's compiler is kept under")]
    public void Read_NamesALanguageItCannotIdentify_WithWhy(string state, string? answered, string expected)
    {
        using var temp = new TempDirectory();
        var build = WriteSubprojectReply(temp, version: state == "no-version" ? null : "4.3.2", c: answered);

        if (state is "no-id" or "no-version")
        {
            WriteRecord(build, "C", $"set(CMAKE_C_COMPILER \"{Cl}\")\nset(CMAKE_C_COMPILER_ID \"\")\n");
        }

        var reading = Reader().Read(build);

        Assert.Equal(["CXX"], reading.Compilers.Select(compiler => compiler.Language));
        Assert.StartsWith($"its answer names {(answered is null ? "no compiler" : $"'{answered}'")} for C and no id, and ", reading.Unidentified["C"], StringComparison.Ordinal);
        Assert.EndsWith(expected, reading.Unidentified["C"], StringComparison.Ordinal);
    }

    /// <summary>
    /// A declared language CMake's answer lists without identifying its compiler is unwitnessed, saying
    /// what the answer named for it and why that is no id - never that CMake named none - beside one the
    /// answer does not list at all; a language it identified as declared answers for itself.
    /// </summary>
    [Fact]
    public void HeldTo_SaysWhyALanguageCMakeListedIsUnidentified_ApartFromOneItNamedNothingFor()
    {
        var config = new HarnessConfig { Toolchains = { ["msvc"] = new ToolchainConfig { CompilerId = { ["C"] = "MSVC", ["CXX"] = "MSVC" } } } };
        var why = $"its answer names '{Cl}' for C and no id, and its record of identifying that compiler, 'CMakeCCompiler.cmake', is not there";
        var reading = new CompilerReading([new CompilerFact("CXX", "MSVC", "19.51.36257.0")], null)
        {
            Unidentified = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["C"] = why },
        };

        var alone = CompilerFacts.HeldTo(config, "msvc", reading);

        Assert.Equal((LegVerdict.Unwitnessed, BuildLacks.Compiler), (alone!.Verdict, alone.Lacks));
        Assert.Equal(
            $"toolchain 'msvc' declares the compiler for C, and CMake identified none for it: {why}; nothing established which compiler this build used",
            alone.Detail);

        config.Toolchains["msvc"].CompilerId["CUDA"] = "NVIDIA";

        var both = CompilerFacts.HeldTo(config, "msvc", reading);

        Assert.Equal(
            $"toolchain 'msvc' declares the compiler for C and CUDA, and CMake named none for CUDA; CMake identified none for C: {why}; "
            + "nothing established which compiler this build used",
            both!.Detail);
    }

    /// <summary>
    /// Two declared languages CMake's answer does not list, beside one it lists unidentified, are named as one list - its
    /// last apart behind "and", never a run of commas - and never "them", which says every language the toolchain declares
    /// and CMake left unanswered.
    /// </summary>
    [Fact]
    public void HeldTo_NamesTwoLanguagesCMakeNamedNothingFor_AsOneList_BesideOneItListedUnidentified()
    {
        var config = new HarnessConfig
        {
            Toolchains = { ["msvc"] = new ToolchainConfig { CompilerId = { ["C"] = "MSVC", ["CXX"] = "MSVC", ["CUDA"] = "NVIDIA", ["Fortran"] = "Intel" } } },
        };
        const string Why = "its answer names no compiler for Fortran and no id, and its record of identifying that compiler, 'CMakeFortranCompiler.cmake', is not there";
        var reading = new CompilerReading([new CompilerFact("CXX", "MSVC", "19.51.36257.0")], null)
        {
            Unidentified = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["Fortran"] = Why },
        };

        var held = CompilerFacts.HeldTo(config, "msvc", reading);

        Assert.Equal(LegVerdict.Unwitnessed, held!.Verdict);
        Assert.Equal(
            $"toolchain 'msvc' declares the compiler for C, CUDA and Fortran, and CMake named none for C and CUDA; CMake identified none for Fortran: {Why}; "
            + "nothing established which compiler this build used",
            held.Detail);
    }

    /// <summary>
    /// The newest index answers: named for the moment it was written, it sorts last. An older one
    /// left beside it describes a configure that no longer holds.
    /// </summary>
    [Fact]
    public void Read_TakesTheNewestIndex()
    {
        using var temp = new TempDirectory();
        WriteReply(temp, "index-2026-09-18T09-00-00-0000.json", "toolchains-v1-old.json", ("Clang", "17.0.6"));
        var build = WriteReply(temp, "index-2026-09-19T16-16-05-0385.json", "toolchains-v1-new.json", ("MSVC", "19.51.36231"));

        Assert.All(Reader().Read(build).Compilers, compiler => Assert.Equal("MSVC", compiler.Id));
    }

    /// <summary>
    /// Every way CMake said nothing is said as that, with why - never as a compiler, and never as an
    /// empty list nobody can tell from "none were configured".
    /// </summary>
    [Theory]
    [InlineData("none", "CMake wrote no file API answer there, as where no build of the leg configured it")]
    [InlineData("no-index", "CMake wrote no file API answer there, as where no build of the leg configured it")]
    [InlineData("no-answer", "CMake's file API index holds no answer about the compilers")]
    [InlineData("error", "CMake answered that it could not say: unknown request kind")]
    [InlineData("missing-file", "CMake's answer about the compilers names 'toolchains-v1-gone.json', which is not there")]
    [InlineData("malformed", "CMake's file API answer could not be read")]
    public void Read_SaysWhyItReadNothing(string state, string expected)
    {
        using var temp = new TempDirectory();
        var build = temp.Combine("build");
        var replies = Path.Combine(build, ".cmake", "api", "v1", "reply");

        switch (state)
        {
            case "none":
                Directory.CreateDirectory(build);
                break;
            case "no-index":
                Directory.CreateDirectory(replies);
                break;
            case "no-answer":
                temp.WriteFile(Path.Combine(replies, "index-1.json"), """{ "reply": {} }""");
                break;
            case "error":
                temp.WriteFile(Path.Combine(replies, "index-1.json"), """{ "reply": { "toolchains-v1": { "error": "unknown request kind" } } }""");
                break;
            case "missing-file":
                temp.WriteFile(Path.Combine(replies, "index-1.json"), """{ "reply": { "toolchains-v1": { "jsonFile": "toolchains-v1-gone.json" } } }""");
                break;
            default:
                temp.WriteFile(Path.Combine(replies, "index-1.json"), "{ not json");
                break;
        }

        var reading = Reader().Read(build);

        Assert.Empty(reading.Compilers);
        Assert.StartsWith(expected, reading.Unread, StringComparison.Ordinal);
    }

    /// <summary>
    /// A build an older CMake than the least configured fails, naming both and what to install, whatever its toolchain declares;
    /// one of the least, or of any version its number is read of, is read. Red where the version is not weighed.
    /// </summary>
    [Theory]
    [InlineData("3.27.9", true)]
    [InlineData("3.22.1", true)]
    [InlineData("3.28.0-rc1", false)]
    [InlineData("3.28.3", false)]
    [InlineData("3.31.6-msvc6", false)]
    [InlineData("4.3.2", false)]
    public void ABuildAnOlderCMakeConfigured_Fails_NamingTheLeast(string version, bool older)
    {
        using var temp = new TempDirectory();
        var reading = Reader().Read(WriteSubprojectReply(temp, version));
        var held = CompilerFacts.HeldTo(new HarnessConfig(), "any", reading);

        Assert.Equal(older, reading.Compilers.Count == 0);
        Assert.Equal(
            older ? (LegVerdict.Failed, $"CMake {version} configured this build, and 3.28 is the least whose builds are read: install CMake 3.28 or a later one, where the leg finds it first") : null,
            held is null ? ((LegVerdict, string?)?)null : (held.Verdict, held.Detail));
    }

    /// <summary>
    /// What a leg testing a build it does not make was configured with: read for a CMake project,
    /// and nothing for one CMake never configures.
    /// </summary>
    [Fact]
    public void Configured_ReadsACMakeProjectsDirectory_AndNothingForAnotherKind()
    {
        using var temp = new TempDirectory();
        var build = WriteReply(temp, "index-1.json", "toolchains-v1-a.json", ("GNU", "13.2.0"));

        Assert.NotEmpty(Reader().Configured(new ProjectConfig { Name = "app", Type = "cmake", Path = "." }, build)!.Compilers);
        Assert.Null(Reader().Configured(new ProjectConfig { Name = "app", Type = "dotnet", Path = "." }, build));
        Assert.Null(Reader().Configured(null, build));
    }

    /// <summary>
    /// Read for a configure it asked, only what that configure answered: an answer the directory held
    /// before is an earlier configure's, whatever the times in the names say. A configure that failed
    /// says why, in CMake's words where it wrote its error index; one that wrote nothing says that.
    /// </summary>
    [Fact]
    public void Read_ForAConfigureItAsked_TakesOnlyWhatThatConfigureAnswered()
    {
        using var temp = new TempDirectory();
        var build = WriteReply(temp, "index-2026-09-19T16-16-05-0385.json", "toolchains-v1-a.json", ("GNU", "13.2.0"));
        var replies = Path.Combine(build, ".cmake", "api", "v1", "reply");
        var reader = Reader();

        var silent = reader.Read(build, reader.Ask(build));

        Assert.Empty(silent.Compilers);
        Assert.Equal("this configure wrote no file API answer, which every CMake from version 3.28 does", silent.Unread);

        var asked = reader.Ask(build);
        temp.WriteFile(Path.Combine(replies, "error-2026-09-19T16-17-00-0001.json"), """{ "reply": { "toolchains-v1": { "error": "no buildsystem generated" } } }""");

        var failed = reader.Read(build, asked);

        Assert.Empty(failed.Compilers);
        Assert.Equal("CMake answered that it could not say: no buildsystem generated", failed.Unread);
        Assert.Equal("GNU", Assert.Single(reader.Read(build).Compilers, compiler => compiler.Language == "C").Id);

        // A newer answer is read even where the clock that named it had stepped back.
        asked = reader.Ask(build);
        WriteReply(temp, "index-2026-01-01T00-00-00-0000.json", "toolchains-v1-b.json", ("Clang", "17.0.6"));

        Assert.All(reader.Read(build, asked).Compilers, compiler => Assert.Equal("Clang", compiler.Id));
    }

    /// <summary>
    /// A leg's line names each compiler once, with the languages it serves - C and C++ from one MSVC
    /// are one compiler - and a version CMake did not report is left out rather than guessed.
    /// </summary>
    [Fact]
    public void Describe_NamesEachCompilerOnce_WithTheLanguagesItServes()
    {
        Assert.Equal(
            "compiler: MSVC 19.51.36231 (C, CXX)",
            CompilerFacts.Describe([new("C", "MSVC", "19.51.36231"), new("CXX", "MSVC", "19.51.36231")]));
        Assert.Equal(
            "compiler: GNU 13.2.0 (C), Clang 17.0.6 (CXX), GNU (Fortran)",
            CompilerFacts.Describe([new("C", "GNU", "13.2.0"), new("CXX", "Clang", "17.0.6"), new("Fortran", "GNU", string.Empty)]));
        Assert.Null(CompilerFacts.Describe([]));
    }

    /// <summary>
    /// The compilers the next configure builds with are read from CMake's records of identifying them,
    /// under the version that last answered: each one's path, id and version, the words recorded after
    /// its path, and whether it takes MSVC's options - as its record says, or, where the record predates
    /// saying, as MSVC's own compiler does.
    /// </summary>
    [Fact]
    public void Identified_ReadsTheRecordsTheNextConfigureLoads()
    {
        using var temp = new TempDirectory();
        var build = WriteSubprojectReply(temp);

        WriteRecord(build, "CXX", $"""
            set(CMAKE_CXX_COMPILER "{Cl}")
            set(CMAKE_CXX_COMPILER_ARG1 "")
            set(CMAKE_CXX_COMPILER_ID "MSVC")
            set(CMAKE_CXX_COMPILER_VERSION "19.51.36257.0")
            set(CMAKE_CXX_COMPILER_FRONTEND_VARIANT "MSVC")
            """);
        WriteRecord(build, "C", """
            set(CMAKE_C_COMPILER "/usr/bin/ccache")
            set(CMAKE_C_COMPILER_ARG1 " clang-cl  -m64")
            set(CMAKE_C_COMPILER_ID "Clang")
            set(CMAKE_C_COMPILER_VERSION "18.1.3")
            set(CMAKE_C_COMPILER_FRONTEND_VARIANT "MSVC")
            """);

        var (compilers, unread) = Reader().Identified(build);

        Assert.Empty(unread);
        Assert.Collection(
            compilers,
            c =>
            {
                Assert.Equal(("C", "Clang", "18.1.3", "/usr/bin/ccache"), (c.Language, c.Id, c.Version, c.Program));
                Assert.Equal(["clang-cl", "-m64"], c.Arguments);
                Assert.True(c.MsvcOptions);
            },
            cxx =>
            {
                Assert.Equal(("CXX", "MSVC", "19.51.36257.0", Cl), (cxx.Language, cxx.Id, cxx.Version, cxx.Program));
                Assert.Empty(cxx.Arguments);
                Assert.True(cxx.MsvcOptions);
            });
    }

    /// <summary>
    /// A GNU compiler takes GCC's options, and a setting the record gives as empty comes back empty rather than as a record that
    /// could not be read: which compilers can be asked is the asker's to decide.
    /// </summary>
    [Fact]
    public void Identified_ReadsGccsOptions_AndWhatARecordGivesAsEmpty()
    {
        using var temp = new TempDirectory();
        var build = WriteSubprojectReply(temp);

        WriteRecord(build, "CXX", """
            set(CMAKE_CXX_COMPILER "/usr/bin/c++")
            set(CMAKE_CXX_COMPILER_ID "GNU")
            set(CMAKE_CXX_COMPILER_VERSION "13.3.0")
            set(CMAKE_CXX_COMPILER_FRONTEND_VARIANT "GNU")
            """);
        WriteRecord(build, "C", """
            set(CMAKE_C_COMPILER "/usr/bin/cc")
            set(CMAKE_C_COMPILER_ID "GNU")
            set(CMAKE_C_COMPILER_VERSION "")
            """);

        var (compilers, unread) = Reader().Identified(build);

        Assert.Empty(unread);
        Assert.Collection(
            compilers,
            c =>
            {
                Assert.Equal(("C", "GNU", string.Empty, "/usr/bin/cc"), (c.Language, c.Id, c.Version, c.Program));
                Assert.Empty(c.Arguments);
                Assert.False(c.MsvcOptions);
            },
            cxx =>
            {
                Assert.Equal(("CXX", "GNU", "13.3.0"), (cxx.Language, cxx.Id, cxx.Version));
                Assert.False(cxx.MsvcOptions);
            });
    }

    /// <summary>
    /// A record missing a line CMake writes in every record of a compiler - its path, id or version, each
    /// empty where CMake identified nothing - was not written whole by CMake, and is named among what could
    /// not be read: skipped in silence, the check for a compiler changed in place would be off for its
    /// directory without a word.
    /// </summary>
    [Theory]
    [InlineData("set(CMAKE_C_COMPILER_ID \"GNU\")\nset(CMAKE_C_COMPILER_VERSION \"13.3.0\")\n")]
    [InlineData("set(CMAKE_C_COMPILER \"/usr/bin/cc\")\nset(CMAKE_C_COMPILER_VERSION \"13.3.0\")\n")]
    [InlineData("set(CMAKE_C_COMPILER \"/usr/bin/cc\")\nset(CMAKE_C_COMPILER_ID \"GNU\")\n")]
    public void Identified_NamesARecordMissingALineCMakeAlwaysWrites_AsUnread(string record)
    {
        using var temp = new TempDirectory();
        var build = WriteSubprojectReply(temp);

        WriteRecord(build, "C", record);

        var (compilers, unread) = Reader().Identified(build);

        Assert.Empty(compilers);
        Assert.Contains("lacks a line CMake writes in every record of a compiler", Assert.Single(unread), StringComparison.Ordinal);
    }

    /// <summary>
    /// A compiler CMake could not identify comes back as recorded - an empty id and version, as CMake
    /// records one - and a language with no record under the answering version not at all. Named among
    /// what could not be read, the first would be warned about on every build, though no id-less compiler
    /// is ever asked anything.
    /// </summary>
    [Fact]
    public void Identified_ReturnsACompilerCMakeCouldNotIdentify_AsItWasRecorded()
    {
        using var temp = new TempDirectory();
        var build = WriteSubprojectReply(temp);

        WriteRecord(build, "C", """
            set(CMAKE_C_COMPILER "/opt/sdk/bin/xcc")
            set(CMAKE_C_COMPILER_ARG1 "")
            set(CMAKE_C_COMPILER_ID "")
            set(CMAKE_C_COMPILER_VERSION "")
            """);

        var (compilers, unread) = Reader().Identified(build);

        Assert.Empty(unread);

        var c = Assert.Single(compilers);
        Assert.Equal(("C", string.Empty, string.Empty, "/opt/sdk/bin/xcc"), (c.Language, c.Id, c.Version, c.Program));
    }

    /// <summary>A directory CMake never answered in holds nothing a configure would load, and says so by naming none.</summary>
    [Fact]
    public void Identified_NamesNone_WhereCMakeNeverAnswered()
    {
        using var temp = new TempDirectory();
        var build = temp.Combine("build");

        WriteRecord(build, "CXX", $"""
            set(CMAKE_CXX_COMPILER "{Cl}")
            set(CMAKE_CXX_COMPILER_ID "MSVC")
            set(CMAKE_CXX_COMPILER_VERSION "19.51.36257.0")
            """);

        var (compilers, unread) = Reader().Identified(build);

        Assert.Empty(compilers);
        Assert.Empty(unread);
    }

    /// <summary>
    /// A line naming a leg's compiler is filled in with the program CMake's record of identifying it names, whole, as
    /// this machine spells a path - CMake writes one with '/' on every system - and a path that is no whole path here
    /// as its record names it. A compiler CMake recorded and could not identify is still what built the leg.
    /// </summary>
    [Fact]
    public void Named_GivesEachLanguageTheProgramItsRecordNames_AsThisMachineSpellsAPath()
    {
        using var temp = new TempDirectory();
        var build = WriteSubprojectReply(temp);

        WriteRecord(build, "CXX", $"""
            set(CMAKE_CXX_COMPILER "{Cl}")
            set(CMAKE_CXX_COMPILER_ARG1 "")
            set(CMAKE_CXX_COMPILER_ID "MSVC")
            set(CMAKE_CXX_COMPILER_VERSION "19.51.36257.0")
            """);
        WriteRecord(build, "C", """
            set(CMAKE_C_COMPILER "/opt/sdk/bin/../bin/xcc")
            set(CMAKE_C_COMPILER_ARG1 "")
            set(CMAKE_C_COMPILER_ID "")
            set(CMAKE_C_COMPILER_VERSION "")
            """);

        var named = Reader().Named(build);

        Assert.Equal(["C", "CXX"], named.Keys.Order(StringComparer.Ordinal));
        Assert.Null(named["C"].Problem);
        Assert.Null(named["CXX"].Problem);

        if (OperatingSystem.IsWindows())
        {
            Assert.Equal(Cl.Replace('/', '\\'), named["CXX"].Program);
            Assert.Equal("/opt/sdk/bin/../bin/xcc", named["C"].Program);
        }
        else
        {
            Assert.Equal(Cl, named["CXX"].Program);
            Assert.Equal("/opt/sdk/bin/xcc", named["C"].Program);
        }
    }

    /// <summary>
    /// A compiler its build runs with words after it - a launcher given its compiler, a compiler given options - fills
    /// no name in: the name is a program alone, and the program alone is not what built the leg. Said naming the
    /// program and the words, never filled in with either half.
    /// </summary>
    [Fact]
    public void Named_GivesNoProgram_WhereTheBuildRunsItWithWordsAfterIt_NamingThem()
    {
        using var temp = new TempDirectory();
        var build = WriteSubprojectReply(temp);

        WriteRecord(build, "C", """
            set(CMAKE_C_COMPILER "/usr/bin/ccache")
            set(CMAKE_C_COMPILER_ARG1 " clang-cl  -m64")
            set(CMAKE_C_COMPILER_ID "Clang")
            set(CMAKE_C_COMPILER_VERSION "18.1.3")
            """);
        WriteRecord(build, "CXX", """
            set(CMAKE_CXX_COMPILER "/usr/bin/g++")
            set(CMAKE_CXX_COMPILER_ARG1 "-m32")
            set(CMAKE_CXX_COMPILER_ID "GNU")
            set(CMAKE_CXX_COMPILER_VERSION "13.3.0")
            """);

        var named = Reader().Named(build);

        Assert.Null(named["C"].Program);
        Assert.Equal(
            "its build runs its C compiler as '/usr/bin/ccache' followed by 'clang-cl -m64' - a launcher given a compiler, or a compiler "
            + "given options - while the name is filled in with a program alone, which would start something other than what built "
            + "the leg. Take those words out of the toolchain's compiler, or write the line's program and words as they are",
            named["C"].Problem);
        Assert.Null(named["CXX"].Program);
        Assert.StartsWith("its build runs its CXX compiler as '/usr/bin/g++' followed by '-m32' - ", named["CXX"].Problem, StringComparison.Ordinal);
    }

    /// <summary>
    /// A language the build identified no compiler for fills no name in, saying which case it is: no record of one in
    /// the build directory, a record that could not be read - naming it and why - or one naming no program a path can
    /// hold.
    /// </summary>
    [Fact]
    public void Named_SaysWhy_WhereNoProgramFillsALanguageIn()
    {
        using var temp = new TempDirectory();
        var build = WriteSubprojectReply(temp);

        WriteRecord(build, "CXX", "set(CMAKE_CXX_COMPILER \"\")\nset(CMAKE_CXX_COMPILER_ID \"\")\nset(CMAKE_CXX_COMPILER_VERSION \"\")\n");

        var absent = Reader().Named(build);

        Assert.Equal($"its build identified no C compiler: '{build}' holds no record of CMake identifying one", absent["C"].Problem);
        Assert.Equal("CMake's record of its build's CXX compiler names no program", absent["CXX"].Problem);

        WriteRecord(build, "CXX", "set(CMAKE_CXX_COMPILER \"/usr/bin/g\0+\")\nset(CMAKE_CXX_COMPILER_ID \"\")\nset(CMAKE_CXX_COMPILER_VERSION \"\")\n");

        Assert.Equal("CMake's record of its build's CXX compiler names no program", Reader().Named(build)["CXX"].Problem);

        WriteRecord(build, "C", "set(CMAKE_C_COMPILER_ID \"GNU\")\nset(CMAKE_C_COMPILER_VERSION \"13.3.0\")\n");
        WriteRecord(build, "CXX", "set(CMAKE_CXX_COMPILER \"/usr/bin/g++\")\nset(CMAKE_CXX_COMPILER_ID \"GNU\")\nset(CMAKE_CXX_COMPILER_VERSION \"13.3.0\")\n");

        var unread = Reader().Named(build);

        Assert.StartsWith("which C compiler its build identified could not be read: '", unread["C"].Problem, StringComparison.Ordinal);
        Assert.Contains("lacks a line CMake writes in every record of a compiler", unread["C"].Problem, StringComparison.Ordinal);
        Assert.Null(unread["CXX"].Problem);

        // A record that could not be read is its own language's: another with no record at all is said as that.
        File.Delete(Path.Combine(build, "CMakeFiles", "4.3.2", "CMakeCXXCompiler.cmake"));

        var apart = Reader().Named(build);

        Assert.StartsWith("which C compiler its build identified could not be read: '", apart["C"].Problem, StringComparison.Ordinal);
        Assert.Equal($"its build identified no CXX compiler: '{build}' holds no record of CMake identifying one", apart["CXX"].Problem);

        // An answer that could not be read says nothing of either language.
        var replies = Path.Combine(build, ".cmake", "api", "v1", "reply");

        File.WriteAllText(Directory.EnumerateFiles(replies, "index-*.json").Single(), "{ not json");

        Assert.All(Reader().Named(build), pair => Assert.StartsWith(
            $"which {pair.Key} compiler its build identified could not be read: CMake's file API answer could not be read: ",
            pair.Value.Problem,
            StringComparison.Ordinal));

        // A directory CMake never answered in holds no record a build could have left.
        var never = temp.Combine("never");

        Assert.All(Reader().Named(never), pair => Assert.Equal($"its build identified no {pair.Key} compiler: '{never}' holds no record of CMake identifying one", pair.Value.Problem));
    }

    /// <summary>
    /// A record of a compiler that is there and cannot be read - held by another process, or not this user's to read -
    /// is said as unread, naming it and why, for the language whose record it is: the other language's, read whole, is
    /// its compiler all the same.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ARecordThatCannotBeRead_IsUnreadForItsOwnLanguage_SayingWhy(bool denied)
    {
        using var temp = new TempDirectory();
        var build = WriteSubprojectReply(temp);
        var record = Path.Combine(build, "CMakeFiles", "4.3.2", "CMakeCCompiler.cmake");

        WriteRecord(build, "C", "set(CMAKE_C_COMPILER \"/usr/bin/cc\")\nset(CMAKE_C_COMPILER_ID \"GNU\")\nset(CMAKE_C_COMPILER_VERSION \"13.3.0\")\n");
        WriteRecord(build, "CXX", "set(CMAKE_CXX_COMPILER \"/usr/bin/g++\")\nset(CMAKE_CXX_COMPILER_ID \"GNU\")\nset(CMAKE_CXX_COMPILER_VERSION \"13.3.0\")\n");

        var reader = new CMakeToolchainReader(new Held(new PhysicalFileSystem(FilePermissionsFactory.Create()), record, denied), new HostPlatform());
        var (compilers, unread) = reader.Identified(build);

        Assert.Equal(["CXX"], compilers.Select(compiler => compiler.Language));
        Assert.Equal([$"'{record}' could not be read: {Held.Why}"], unread);

        var named = reader.Named(build);

        Assert.Equal($"which C compiler its build identified could not be read: '{record}' could not be read: {Held.Why}", named["C"].Problem);
        Assert.Null(named["CXX"].Problem);
    }

    /// <summary>
    /// Only a build CMake configures identifies a compiler: a leg that builds nothing, and one whose project another
    /// tool builds, have none - known from the configuration alone, so said before any build, and after one alike. A
    /// project CMake builds has what its build directory holds, read only once a line names a compiler - and ahead of
    /// its build, nothing yet.
    /// </summary>
    [Fact]
    public void OnlyAProjectCMakeBuilds_HasACompilerItsBuildIdentified()
    {
        using var temp = new TempDirectory();
        var build = WriteSubprojectReply(temp);
        var cmake = new ProjectConfig { Name = "engine", Type = "CMake" };
        var dotnet = new ProjectConfig { Name = "app", Type = "dotnet" };
        var unknown = new ProjectConfig { Name = "site", Type = "hugo" };

        const string Nothing = "its leg builds nothing, so no build identifies a compiler";
        const string Dotnet = "project 'app' is built by dotnet, which identifies no compiler: only a build CMake configures records one";
        const string Unknown = "project 'site' is built by 'hugo', which identifies no compiler: only a build CMake configures records one";

        Assert.Null(CMakeToolchainReader.IdentifiesNone(cmake));
        Assert.Equal(Nothing, CMakeToolchainReader.IdentifiesNone(null));
        Assert.Equal(Dotnet, CMakeToolchainReader.IdentifiesNone(dotnet));
        Assert.Equal(Unknown, CMakeToolchainReader.IdentifiesNone(unknown));

        Assert.Null(CMakeToolchainReader.BeforeTheBuild(cmake).For("C"));
        Assert.Equal(Nothing, CMakeToolchainReader.BeforeTheBuild(null).For("C")!.Problem);
        Assert.Equal(Dotnet, CMakeToolchainReader.BeforeTheBuild(dotnet).For("CXX")!.Problem);

        Assert.Equal(Nothing, Reader().NamedFor(null, build).For("C")!.Problem);
        Assert.Equal(Dotnet, Reader().NamedFor(dotnet, build).For("CXX")!.Problem);

        // Nothing is read until a line names a compiler: the record written after the names were made is the one read.
        var named = Reader().NamedFor(cmake, build);

        WriteRecord(build, "C", "set(CMAKE_C_COMPILER \"/usr/bin/cc\")\nset(CMAKE_C_COMPILER_ID \"GNU\")\nset(CMAKE_C_COMPILER_VERSION \"13.3.0\")\n");

        Assert.Equal(Reader().Named(build)["C"].Program, named.For("C")!.Program);
        Assert.NotNull(named.For("C")!.Program);
        Assert.Equal($"its build identified no CXX compiler: '{build}' holds no record of CMake identifying one", named.For("CXX")!.Problem);
    }

    /// <summary>The C and C++ compiler CMake 4.3 named in the measured reply, as it spelled it.</summary>
    private const string Cl ="C:/Program Files/Microsoft Visual Studio/18/Enterprise/VC/Tools/MSVC/14.51.36231/bin/Hostx64/x64/cl.exe";

    /// <summary>The resource compiler it named beside them.</summary>
    private const string Rc = "C:/Program Files (x86)/Windows Kits/10/bin/10.0.26100.0/x64/rc.exe";

    /// <summary>When the measured reply's index was written, as its name says.</summary>
    private static readonly DateTime Answered = new(2026, 9, 22, 12, 0, 0, DateTimeKind.Utc);

    private static CMakeToolchainReader Reader() => new(new PhysicalFileSystem(FilePermissionsFactory.Create()), new HostPlatform());

    /// <summary>
    /// Writes the index and toolchains answer CMake 4.3 wrote, measured, for a C++ project whose C a
    /// subproject enables: C with no id - the path <paramref name="c"/>, or none - C++ identified, and
    /// the resource compiler with its path alone. The <paramref name="index"/> names the CMake
    /// <paramref name="version"/> that answered, or none, and was written at <see cref="Answered"/>.
    /// </summary>
    private static string WriteSubprojectReply(TempDirectory temp, string? version = "4.3.2", string? c = Cl, string index = "index-2026-09-22T12-00-00-0000.json")
    {
        var build = temp.Combine("build");
        var replies = Path.Combine(build, ".cmake", "api", "v1", "reply");
        var cmake = version is null ? string.Empty : $$""" "cmake": { "version": { "major": 4, "minor": 3, "patch": 2, "string": "{{version}}", "suffix": "" } }, """;
        var indexFile = Path.Combine(replies, index);

        temp.WriteFile(indexFile, $$"""
            { {{cmake}} "reply": { "toolchains-v1": { "jsonFile": "toolchains-v1-a.json", "kind": "toolchains", "version": { "major": 1, "minor": 1 } } } }
            """);
        File.SetLastWriteTimeUtc(indexFile, Answered);
        temp.WriteFile(Path.Combine(replies, "toolchains-v1-a.json"), $$"""
            {
              "kind": "toolchains",
              "version": { "major": 1, "minor": 1 },
              "toolchains": [
                { "language": "C", "compiler": { {{(c is null ? string.Empty : $"\"path\": \"{c}\", ")}}"implicit": {} } },
                { "language": "CXX", "compiler": { "id": "MSVC", "version": "19.51.36257.0", "path": "{{Cl}}", "implicit": {} } },
                { "language": "RC", "compiler": { "path": "{{Rc}}", "implicit": {} } }
              ]
            }
            """);

        return build;
    }

    /// <summary>
    /// Writes CMake's record of identifying <paramref name="language"/>'s compiler, where CMake 4.3.2 keeps
    /// it, as written at <paramref name="written"/> - by default before <see cref="Answered"/>, as the
    /// configure that answered wrote it.
    /// </summary>
    private static void WriteRecord(string build, string language, string text, DateTime? written = null)
    {
        var record = Path.Combine(build, "CMakeFiles", "4.3.2", $"CMake{language}Compiler.cmake");

        Directory.CreateDirectory(Path.GetDirectoryName(record)!);
        File.WriteAllText(record, text);
        File.SetLastWriteTimeUtc(record, written ?? Answered.AddSeconds(-5));
    }

    /// <summary>
    /// Writes an index and the toolchains answer it names, in the shape CMake 4.3 wrote them: C and
    /// C++ from <paramref name="compiler"/>, and a resource compiler with no id.
    /// </summary>
    private static string WriteReply(TempDirectory temp, string index, string answer, (string Id, string Version) compiler)
    {
        var build = temp.Combine("build");
        var replies = Path.Combine(build, ".cmake", "api", "v1", "reply");

        temp.WriteFile(Path.Combine(replies, index), $$"""
            {
              "objects": [ { "jsonFile": "{{answer}}", "kind": "toolchains", "version": { "major": 1, "minor": 1 } } ],
              "reply": { "toolchains-v1": { "jsonFile": "{{answer}}", "kind": "toolchains", "version": { "major": 1, "minor": 1 } } }
            }
            """);

        temp.WriteFile(Path.Combine(replies, answer), $$"""
            {
              "kind": "toolchains",
              "version": { "major": 1, "minor": 1 },
              "toolchains": [
                { "language": "C", "compiler": { "id": "{{compiler.Id}}", "version": "{{compiler.Version}}", "path": "C:/Strawberry/c/bin/gcc.exe", "implicit": {} } },
                { "language": "CXX", "compiler": { "id": "{{compiler.Id}}", "version": "{{compiler.Version}}", "path": "C:/Strawberry/c/bin/c++.exe", "implicit": {} } },
                { "language": "RC", "compiler": { "path": "C:/Strawberry/c/bin/windres.exe", "implicit": {} } }
              ]
            }
            """);

        return build;
    }

    /// <summary>
    /// Writes what CMake 4.3 answers of the files a configure read: <paramref name="inputs"/>, as it lists them, beside the
    /// source directory they are from.
    /// </summary>
    private static string WriteFilesReply(TempDirectory temp, string index, string source, string inputs)
    {
        var build = temp.Combine("build");
        var replies = Path.Combine(build, ".cmake", "api", "v1", "reply");

        temp.WriteFile(Path.Combine(replies, index), $$"""{ "reply": { "cmakeFiles-v1": { "jsonFile": "cmakeFiles-v1-{{index}}", "kind": "cmakeFiles" } } }""");
        temp.WriteFile(Path.Combine(replies, "cmakeFiles-v1-" + index), $$"""
            {
              "kind": "cmakeFiles",
              "paths": { "build": "{{build.Replace('\\', '/')}}", "source": "{{source.Replace('\\', '/')}}" },
              "inputs": [ {{inputs}} ]
            }
            """);

        return build;
    }
}
