using DssHarness.Core.Build;

namespace DssHarness.Tests;

/// <summary>What CMake's makefiles say of their compiles, as CMake 4.3.2 generates them for GNU make and for NMake.</summary>
public sealed class MakeCompilesTests
{
    /// <summary>A build whose directory's name holds a space, with a target at its top and one below.</summary>
    private const string BuildName = "the build";

    [Theory]
    [InlineData("Unix Makefiles", true)]
    [InlineData("NMake Makefiles JOM", true)]
    [InlineData("MinGW Makefiles", true)]
    [InlineData("Ninja", false)]
    [InlineData("Visual Studio 18 2026", false)]
    [InlineData(null, false)]
    public void Generates_IsOfEachGeneratorOfMakefiles(string? generator, bool makefiles) => Assert.Equal(makefiles, MakeCompiles.Generates(generator));

    /// <summary>
    /// What gcc writes is read as make reads it: names a line goes on with after a backslash, or that hold a space after
    /// one, a <c>$</c> that is doubled, and a colon that one can hold; not what is made, whether a space comes after its
    /// colon or not, nor the rules without anything that keep a header which is gone from being asked for. Each is from the
    /// directory its compile ran in, and what is made, and what says that, from the top.
    /// </summary>
    [Fact]
    public void WhatGccReads_IsReadAsMakeReadsIt()
    {
        using var temp = new TempDirectory();
        var source = Slashed(temp.Combine("my src", "l.cpp"));

        Target(temp, "sub/CMakeFiles/lib.dir", $"""
            set(CMAKE_DEPENDS_LANGUAGES
              )
            set(CMAKE_DEPENDS_DEPENDENCY_FILES
              "{source}" "sub/CMakeFiles/lib.dir/l.cpp.o" "gcc" "sub/CMakeFiles/lib.dir/l.cpp.o.d"
              "" "gen.txt" "custom" "gen.d"
              )
            """);
        temp.WriteFile(
            Path.Combine(BuildName, "sub", "CMakeFiles", "lib.dir", "l.cpp.o.d"),
            $"sub/CMakeFiles/lib.dir/l.cpp.o: \\\r\n {source.Replace(" ", "\\ ", StringComparison.Ordinal)} \\\n ../rel/rel.h a$$b.h \\\n  c\\#d.h\n\n../rel/rel.h:\n\na$$b.h:\n");
        temp.WriteFile(Path.Combine(BuildName, "gen.d"), "gen\\:a.txt C:/gen.txt:first.in extra.in\n");

        var (lib, gen) = (Compiles(temp)[0], Compiles(temp)[1]);

        Assert.Equal((Built(temp, "sub/CMakeFiles/lib.dir/l.cpp.o"), temp.Combine("my src", "l.cpp"), Built(temp, "sub"), false), (lib.Output, lib.Source, lib.Directory, lib.AsCl));
        Assert.Equal([temp.Combine("my src", "l.cpp"), Built(temp, "rel/rel.h"), Built(temp, "sub/a$b.h"), Built(temp, "sub/c#d.h")], lib.Read);
        Assert.Equal((Built(temp, "gen.txt"), null, false), (gen.Output, gen.Source, gen.AsCl));
        Assert.Equal([Built(temp, "sub/first.in"), Built(temp, "sub/extra.in")], gen.Read);
        Assert.False(lib.Scanned || gen.Scanned);
    }

    /// <summary>
    /// What a rule is made from comes after its first colon that is no part of a name: one that is escaped is, and one of a
    /// drive, which is a letter alone before a separator. Nothing need come before it, or after; and a line that has none
    /// goes on from one before it, and is all of it names.
    /// </summary>
    [Theory]
    [InlineData("out: xy\\:z.h", "xy:z.h")]
    [InlineData("C:/b/x.o: a.h", "a.h")]
    [InlineData("a.o C:/b/x.o: a.h", "a.h")]
    [InlineData("out:/abs/in.h", "/abs/in.h")]
    [InlineData("a:b.h c.h", "b.h c.h")]
    [InlineData("x y:\nout: a.h", "a.h")]
    [InlineData(":a.h", "a.h")]
    [InlineData("a.h b.h", "a.h b.h")]
    public void ARule_IsReadFromTheColonThatIsNoPartOfAName(string rule, string names)
    {
        using var temp = new TempDirectory();

        Target(temp, "CMakeFiles/app.dir", "set(CMAKE_DEPENDS_DEPENDENCY_FILES \"/a.c\" \"a.o\" \"gcc\" \"a.d\")");
        temp.WriteFile(Path.Combine(BuildName, "a.d"), rule);

        Assert.Equal(names.Split(' ').Select(name => Path.GetFullPath(name, temp.Combine(BuildName))), Assert.Single(Compiles(temp)).Read!);
    }

    /// <summary>
    /// What cl read is one name to a line, and can be none. An object that is made with a header which is compiled once is
    /// in as many rows as that has, and read that too.
    /// </summary>
    [Fact]
    public void WhatClReads_IsOneNameToALine()
    {
        using var temp = new TempDirectory();

        Target(temp, "CMakeFiles/pre.dir", $"""
            set(CMAKE_DEPENDS_DEPENDENCY_FILES
              "{Slashed(temp.Combine("a.cpp"))}" "CMakeFiles/pre.dir/a.cpp.obj" "msvc" "CMakeFiles/pre.dir/a.cpp.obj.d"
              "{Slashed(Built(temp, "cmake_pch.hxx"))}" "CMakeFiles/pre.dir/a.cpp.obj" "msvc" "CMakeFiles/pre.dir/a.cpp.obj.d"
              "{Slashed(temp.Combine("b.cpp"))}" "CMakeFiles/pre.dir/b.cpp.obj" "msvc" "CMakeFiles/pre.dir/b.cpp.obj.d"
              )
            set(CMAKE_MULTIPLE_OUTPUT_PAIRS
              "pre.pch" "CMakeFiles/pre.dir/cmake_pch.cxx.obj"
              )
            """);
        temp.WriteFile(Path.Combine(BuildName, "CMakeFiles", "pre.dir", "a.cpp.obj.d"), $"{Slashed(temp.Combine("my src", "util.h"))}\r\n../rel.h\r\n");
        temp.WriteFile(Path.Combine(BuildName, "CMakeFiles", "pre.dir", "b.cpp.obj.d"));

        var compiles = Compiles(temp);

        Assert.Equal([temp.Combine("a.cpp"), temp.Combine("b.cpp")], compiles.Select(one => one.Source));
        Assert.Equal([temp.Combine("my src", "util.h"), temp.Combine("rel.h"), Built(temp, "cmake_pch.hxx")], compiles[0].Read);
        Assert.Equal([], compiles[1].Read!);
        Assert.All(compiles, one => Assert.True(one.AsCl));
    }

    /// <summary>
    /// Where CMake looks through a source itself, what it found is what its compile read, by what is made of it, from the
    /// top of the build: that of another, or where nothing of one is there, is none, and nor is a comment, wherever it is.
    /// </summary>
    [Fact]
    public void WhatCMakeFoundItself_IsWhatItsCompileRead()
    {
        using var temp = new TempDirectory();

        Target(temp, "sub/CMakeFiles/asm.dir", $"""
            set(CMAKE_DEPENDS_LANGUAGES
              "ASM"
              )
            set(CMAKE_DEPENDS_CHECK_ASM
              "{Slashed(temp.Combine("a.S"))}" "{Slashed(Built(temp, "sub/CMakeFiles/asm.dir/a.S.o"))}"
              "{Slashed(temp.Combine("b.S"))}" "{Slashed(Built(temp, "sub/CMakeFiles/asm.dir/b.S.o"))}"
              "{Slashed(temp.Combine("c.S"))}" "{Slashed(Built(temp, "sub/CMakeFiles/asm.dir/c.S.o"))}"
              )
            set(CMAKE_DEPENDS_DEPENDENCY_FILES
              )
            """);
        temp.WriteFile(
            Path.Combine(BuildName, "sub", "CMakeFiles", "asm.dir", "depend.internal"),
            $"""
            # CMAKE generated file: DO NOT EDIT!
            # Generated by "Unix Makefiles" Generator, CMake Version 4.3

            sub/CMakeFiles/asm.dir/a.S.o
            # What it found.
             {Slashed(temp.Combine("a.S"))}
             {Slashed(temp.Combine("my inc", "first.h"))}
            sub/CMakeFiles/asm.dir/b.S.o
             {Slashed(temp.Combine("b.S"))}
            """);

        var compiles = Compiles(temp);

        Assert.Equal([temp.Combine("a.S"), temp.Combine("my inc", "first.h")], compiles[0].Read);
        Assert.Equal([temp.Combine("b.S")], compiles[1].Read);
        Assert.Null(compiles[2].Read);
        Assert.All(compiles, one => Assert.True(one.Scanned));
    }

    /// <summary>
    /// What a build makes is what the steps of each target there is now make, from where they run, whether any of it is
    /// there: not what those of one that is no more did, and nothing of one that runs something alone, nor before anything
    /// is generated; and no name that can be no file's. Nor what the configure does, as what it names is what the last one
    /// wrote: the first named here is of the one that made the cache, and the second of one over it. What says otherwise
    /// than it is known to is refused.
    /// </summary>
    [Fact]
    public void WhatIsMade_IsWhatEachTargetThereIsMakes()
    {
        using var temp = new TempDirectory();
        var fileSystem = new HarnessFactory().FileSystem;

        IReadOnlyList<string> Made() => MakeCompiles.MadeIn(fileSystem, temp.Combine(BuildName));

        string Clean(string target, string says) => temp.WriteFile(Path.Combine([BuildName, .. target.Split('/'), "cmake_clean.cmake"]), says);

        Clean("CMakeFiles/app.dir", "file(REMOVE_RECURSE\n  \"CMakeFiles/app.dir/a.o\"\n  \"app\"\n)\n\n# Per-language\nforeach(lang C)\n  include(x OPTIONAL)\nendforeach()\n");
        Clean("CMakeFiles/old.dir", "file(REMOVE_RECURSE\n  \"old\"\n)\n");
        Clean("sub/CMakeFiles/lib.dir", $"file(REMOVE_RECURSE\n  \"my lib.a\"\n  \"no\0ne\"\n  \"{Slashed(temp.Combine("elsewhere.h"))}\"\n)\n");
        Clean("sub/CMakeFiles/none.dir", "file(REMOVE_RECURSE\n)\n");
        Assert.Empty(Made());

        Targets(temp, "CMakeFiles/app.dir", "CMakeFiles/edit_cache.dir", "sub/CMakeFiles/lib.dir", "sub/CMakeFiles/none.dir");

        foreach (var products in new[]
        {
            "  \"CMakeFiles/4.3.2/CMakeSystem.cmake\"\n  \"CMakeFiles/4.3.2/CMakeCXXCompiler.cmake\"\n  \"once.txt\"\n  \"each.txt\"\n",
            "  \"each.txt\"\n  \"CMakeFiles/CMakeDirectoryInformation.cmake\"\n",
        })
        {
            temp.WriteFile(Path.Combine(BuildName, "CMakeFiles", "Makefile.cmake"), $"set(CMAKE_MAKEFILE_PRODUCTS\n{products}  )\n");
            Assert.Equal(
                [Built(temp, "CMakeFiles/app.dir/a.o"), Built(temp, "app"), Built(temp, "sub/my lib.a"), temp.Combine("elsewhere.h")],
                Made());
        }

        Clean("sub/CMakeFiles/none.dir", "file(REMOVE \"a\")\n");
        Assert.Contains("cmake_clean.cmake' does not name what is made as it is known to", Assert.Throws<IOException>(Made).Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// Each step is what a rule makes, and all that its rules name, from the top: not what one that is no more does, what
    /// only names what make is told, what sets a variable or includes a file, or what a step runs. The configure is run
    /// again for what it read, the cache among that, where anything is generated.
    /// </summary>
    [Fact]
    public void EachStep_IsWhatARuleMakes_AndWhatItIsRunAgainFor()
    {
        using var temp = new TempDirectory();
        var source = Slashed(temp.Combine("my src", "a.cpp"));

        IReadOnlyList<BuildStep> Steps() => MakeCompiles.StepsIn(new HarnessFactory().FileSystem, temp.Combine(BuildName));

        temp.WriteFile(Path.Combine(BuildName, "CMakeFiles", "old.dir", "build.make"), "old: old.in\n");
        Assert.Empty(Steps());

        Target(
            temp,
            "sub/CMakeFiles/app.dir",
            string.Empty,
            $"""
            # Delete rule output on recipe failure.
            .DELETE_ON_ERROR:
            SHELL = /bin/sh
            CMAKE_COMMAND = "C:\cmake\bin\cmake.exe"
            CMAKE_BINARY_DIR = C:\the build
            # Include any dependencies: those of this target.
            include sub/CMakeFiles/app.dir/depend.make
            sub/my\ app: sub/CMakeFiles/app.dir/a.o
            sub/my\ app: sub/lib$$.a
            	cd sub && link: it
             $(OBJECTS) /OUT:it
            sub/CMakeFiles/app.dir/a.o: {source.Replace(" ", "\\ ", StringComparison.Ordinal)}
            """);
        Targets(temp, "sub/CMakeFiles/app.dir", "CMakeFiles/edit_cache.dir");

        Assert.Equal(
            [
                (Built(temp, "sub/my app"), string.Join('|', Built(temp, "sub/CMakeFiles/app.dir/a.o"), Built(temp, "sub/lib$.a"))),
                (Built(temp, "sub/CMakeFiles/app.dir/a.o"), temp.Combine("my src", "a.cpp")),
            ],
            Steps().Where(step => step.From.Count > 0).Select(step => (Assert.Single(step.Makes), string.Join('|', step.From))));
        Assert.DoesNotContain(Steps(), step => step.Configures);

        temp.WriteFile(
            Path.Combine(BuildName, "CMakeFiles", "Makefile.cmake"),
            $"set(CMAKE_MAKEFILE_DEPENDS\n  \"CMakeCache.txt\"\n  \"{source}\"\n  )\n\nset(CMAKE_MAKEFILE_OUTPUTS\n  \"Makefile\"\n  )\n");

        var configures = Assert.Single(Steps(), step => step.Configures);

        Assert.Equal([Built(temp, "Makefile")], configures.Makes);
        Assert.Equal([Built(temp, "CMakeCache.txt"), temp.Combine("my src", "a.cpp")], configures.From);
    }

    /// <summary>
    /// A step's command holds all its rule runs: what NMake is given in the makefile itself, and what runs after that. What a step makes in a directory whose name begins with a dot is made by a step as any
    /// file is, what make is told of itself by none, and a link that says what it read is no compile.
    /// </summary>
    [Fact]
    public void AStep_IsAllItsRuleRuns_WhateverItsFileIsNamed()
    {
        using var temp = new TempDirectory();

        Target(
            temp,
            "CMakeFiles/app.dir",
            "set(CMAKE_DEPENDS_DEPENDENCY_FILES\n  \"/src/app.c\" \"CMakeFiles/app.dir/app.c.obj\" \"gcc\" \"CMakeFiles/app.dir/app.c.obj.d\"\n  \"\" \"app.exe\" \"gcc\" \"CMakeFiles/app.dir/link.d\"\n  )\n",
            """
            .SUFFIXES: .hpux_make_needs_suffix_list
            CMAKE_COMMAND = cmake
            .gen/schema.h: /src/schema.in
            	cmake -E copy /src/schema.in .gen/schema.h

            CMakeFiles/app.dir/app.c.obj: /src/app.c
            	cl.exe @<<
             /nologo /FoCMakeFiles/app.dir/app.c.obj -c /src/app.c
            <<

            app.exe: CMakeFiles/app.dir/app.c.obj
            app.exe: CMakeFiles/app.dir/build.make
            app.exe: calc.lib
            	link.exe /nologo @<<
             /out:app.exe calc.lib
            <<
            	cmake -E copy /src/data.txt data.txt

            CMakeFiles/app.dir/build: app.exe
            .PHONY : CMakeFiles/app.dir/build
            """);
        Targets(temp, "CMakeFiles/app.dir");

        var steps = MakeCompiles.EdgesIn(new HarnessFactory().FileSystem, temp.Combine(BuildName)).Where(edge => edge.Rule != NinjaManifest.PhonyRule)
            .ToDictionary(edge => edge.Outputs[0], edge => (edge.Rule, Inputs: string.Join(' ', edge.Inputs), Words: string.Join(' ', edge.Command.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))), StringComparer.Ordinal);

        Assert.Equal([".gen/schema.h", "CMakeFiles/app.dir/app.c.obj", "app.exe"], steps.Keys.Order(StringComparer.Ordinal));
        Assert.Equal((OwnSteps.Rule, "/src/schema.in", "cmake -E copy /src/schema.in .gen/schema.h"), steps[".gen/schema.h"]);
        Assert.Equal(("CXX_COMPILER__app", "/src/app.c", "cl.exe @<< /nologo /FoCMakeFiles/app.dir/app.c.obj -c /src/app.c"), steps["CMakeFiles/app.dir/app.c.obj"]);
        Assert.Equal(("CXX_EXECUTABLE_LINKER__app", "CMakeFiles/app.dir/app.c.obj calc.lib", "link.exe /nologo @<< /out:app.exe calc.lib cmake -E copy /src/data.txt data.txt"), steps["app.exe"]);
    }

    /// <summary>
    /// What makes a file is what its rule runs, after every line that says what it is made from and up to the next, in the
    /// target that has the name before the last hyphen: none of another's, nor of one that makes another file, though what
    /// that runs ends with the name; nor of one that has no rules.
    /// </summary>
    [Fact]
    public void WhatMakesAFile_IsWhatItsRuleRuns()
    {
        using var temp = new TempDirectory();

        string? Recipe(string file) => MakeCompiles.RecipeOf(new HarnessFactory().FileSystem, temp.Combine(BuildName), Built(temp, file));

        const string Rules = """
            my-one-prefix/src/my-one-stamp/my-one-configure: my-one-prefix/src/my-one-stamp/my-one-mkdir
            my-one-prefix/src/my-one-stamp/my-one-configure: my-one-prefix/tmp/options
            	configure my-one-build
            my-one-prefix/src/my-one-stamp/my-one-mkdir:
            	cmake -E make_directory a$$b
            	touch my-one-mkdir

            CMakeFiles/my-one: my-one-prefix/src/my-one-stamp/my-one-mkdir
            	none
            """;

        Target(temp, "CMakeFiles/my-one.dir", string.Empty, Rules);
        Assert.Null(Recipe("my-one-prefix/src/my-one-stamp/my-one-mkdir"));

        Targets(temp, "sub/CMakeFiles/my-one.dir", "CMakeFiles/my-one.dir", "CMakeFiles/edit_cache.dir");
        Assert.Equal("\tcmake -E make_directory a$b\n\ttouch my-one-mkdir", Recipe("my-one-prefix/src/my-one-stamp/my-one-mkdir"));
        Assert.Equal("\tconfigure my-one-build", Recipe("my-one-prefix/src/my-one-stamp/my-one-configure"));
        Assert.Null(Recipe("my-one-prefix/src/my-one-stamp/my-one-build"));
        Assert.Null(Recipe("one-prefix/src/one-stamp/one-mkdir"));
        Assert.Null(Recipe("mkdir"));
    }

    /// <summary>
    /// A target is asked of by the name that CMake gives its directory: where a link is on the way to it, which no list of
    /// files goes through, and where that is called by a short name, as it runs in what holds the directory of them.
    /// </summary>
    [Fact]
    public void ATarget_IsFoundThroughALink_AndByAShortName()
    {
        using var temp = new TempDirectory();

        Directory.CreateDirectory(temp.Combine("elsewhere"));
        Directory.CreateDirectory(temp.Combine(BuildName));
        TestLinks.DirectoryLink(Built(temp, "sub"), temp.Combine("elsewhere"));

        foreach (var target in new[] { "sub/CMakeFiles/app.dir", "other/.o/0a1b2c" })
        {
            Target(temp, target, $"set(CMAKE_DEPENDS_DEPENDENCY_FILES \"/a.c\" \"{target}/a.o\" \"gcc\" \"{target}/a.d\")");
            temp.WriteFile(Path.Combine([BuildName, .. target.Split('/'), "a.d"]), "a.o: a.h\n");
            temp.WriteFile(Path.Combine([BuildName, .. target.Split('/'), "cmake_clean.cmake"]), "file(REMOVE_RECURSE\n  \"app\"\n)\n");
        }

        Targets(temp, "sub/CMakeFiles/app.dir", "other/.o/0a1b2c");

        Assert.Equal(
            [(Built(temp, "sub"), Built(temp, "sub/a.h")), (Built(temp, "other"), Built(temp, "other/a.h"))],
            MakeCompiles.In(new HarnessFactory().FileSystem, temp.Combine(BuildName), Text).Select(one => (one.Directory, Assert.Single(one.Read!))));
        Assert.Equal([Built(temp, "sub/app"), Built(temp, "other/app")], MakeCompiles.MadeIn(new HarnessFactory().FileSystem, temp.Combine(BuildName)));
    }

    /// <summary>
    /// Nothing says what a compile read where what CMake found by looking through its source is not there, where what would
    /// say it is not there, cl's as well as gcc's, or is of a kind that is not known, or where gcc's says nothing, as it
    /// always names the source.
    /// </summary>
    [Fact]
    public void WhatNothingSaysTheReadsOf_CanHaveReadAnything()
    {
        using var temp = new TempDirectory();
        var whole = Built(temp, "CMakeFiles/app.dir/a.S.o");

        Target(temp, "CMakeFiles/app.dir", $"""
            set(CMAKE_DEPENDS_CHECK_ASM
              "{Slashed(temp.Combine("a.S"))}" "{Slashed(whole)}"
              )
            set(CMAKE_ASM_COMPILER_ID "GNU")
            set(CMAKE_DEPENDS_DEPENDENCY_FILES
              "{Slashed(temp.Combine("gone.c"))}" "CMakeFiles/app.dir/gone.c.o" "gcc" "CMakeFiles/app.dir/gone.c.o.d"
              "{Slashed(temp.Combine("new.c"))}" "CMakeFiles/app.dir/new.c.o" "another" "CMakeFiles/app.dir/new.c.o.d"
              "{Slashed(temp.Combine("empty.c"))}" "CMakeFiles/app.dir/empty.c.o" "gcc" "CMakeFiles/app.dir/empty.c.o.d"
              "{Slashed(temp.Combine("cl.c"))}" "CMakeFiles/app.dir/cl.c.o" "msvc" "CMakeFiles/app.dir/cl.c.o.d"
              )
            """);
        temp.WriteFile(Path.Combine(BuildName, "CMakeFiles", "app.dir", "new.c.o.d"), "new.c.o: new.c\n");
        temp.WriteFile(Path.Combine(BuildName, "CMakeFiles", "app.dir", "empty.c.o.d"), "\n");

        var compiles = Compiles(temp);

        Assert.Equal(
            [(whole, "a.S"), (Built(temp, "CMakeFiles/app.dir/gone.c.o"), "gone.c"), (Built(temp, "CMakeFiles/app.dir/new.c.o"), "new.c"), (Built(temp, "CMakeFiles/app.dir/empty.c.o"), "empty.c"), (Built(temp, "CMakeFiles/app.dir/cl.c.o"), "cl.c")],
            compiles.Select(one => (one.Output, Path.GetFileName(one.Source!))));
        Assert.All(compiles, one => Assert.Null(one.Read));
    }

    /// <summary>
    /// What a target's steps run is every command its makefile has, with what NMake puts in a file for one, and the flags
    /// its compiles share: where it has any. A comment is none of it, nor is what is made of what; and each compile of it
    /// has the same.
    /// </summary>
    [Fact]
    public void WhatATargetRuns_IsItsCommands_AndItsFlags()
    {
        using var temp = new TempDirectory();

        Target(
            temp,
            "CMakeFiles/app.dir",
            """
            set(CMAKE_DEPENDS_DEPENDENCY_FILES
              "/a.c" "a.o" "gcc" "a.d"
              "/b.c" "b.o" "gcc" "b.d"
              )
            """,
            "# don't\r\nCMAKE_SOURCE_DIR = /none\r\na.o: /none/a.c\r\n\tcd sub\r\n\tcl @<<\r\n $(C_FLAGS) \"-I../own\" -I$$HOME\r\n<<\r\n",
            "# compile C with cc\nC_FLAGS = -Iflags\n\n# Custom options: a = b\n");
        Target(temp, "CMakeFiles/run.dir", "set(CMAKE_DEPENDS_DEPENDENCY_FILES\n  \"\" \"r\" \"custom\" \"r.d\"\n  )\n", "r:\n\tsh run\n", flags: null);

        var compiles = Compiles(temp);

        Assert.Equal("\tcd sub\n\tcl @<<\n $(C_FLAGS) \"-I../own\" -I$HOME\nC_FLAGS = -Iflags", compiles[0].Command);
        Assert.Same(compiles[0].Command, compiles[1].Command);
        Assert.Equal("\tsh run", compiles[2].Command);
    }

    /// <summary>A target that makes nothing of these has no compile, whatever else is beside what says so; nor has one that has none of it.</summary>
    [Fact]
    public void ATargetThatMakesNothing_HasNoCompile()
    {
        using var temp = new TempDirectory();

        temp.WriteFile(Path.Combine(BuildName, "none", "CMakeFiles", "none.dir", "DependInfo.cmake"), "set(CMAKE_DEPENDS_DEPENDENCY_FILES\n  )");
        Assert.Empty(Compiles(temp));
        Assert.Empty(MakeCompiles.In(new HarnessFactory().FileSystem, temp.Combine(BuildName), Text));
        Targets(temp, "CMakeFiles/edit_cache.dir");
        Assert.Empty(MakeCompiles.In(new HarnessFactory().FileSystem, temp.Combine(BuildName), Text));

        Target(temp, "CMakeFiles/app.dir", "set(CMAKE_DEPENDS_DEPENDENCY_FILES \"\" \"app\" \"gcc\" \"link.d\")");
        Assert.Equal([Built(temp, "app")], Compiles(temp).Select(one => one.Output));
    }

    /// <summary>What CMake generated is not read as anything it is not known to be.</summary>
    [Theory]
    [InlineData("CMakeFiles/app.dir", "set(CMAKE_DEPENDS_DEPENDENCY_FILES \"a\" \"b\" \"gcc\")", "in rows of 4")]
    [InlineData("CMakeFiles/a\0.dir", "", "can be no file")]
    [InlineData("CMakeFiles/app.dir", "set(CMAKE_DEPENDS_CHECK_C \"a\" \"b\" \"c\")", "in rows of 2")]
    public void WhatIsNotAsItIsKnownToBe_IsRefused(string target, string says, string refusal)
    {
        using var temp = new TempDirectory();

        if (target.Contains('\0', StringComparison.Ordinal))
        {
            Targets(temp, target);
            Assert.Contains(refusal, Assert.Throws<IOException>(() => MakeCompiles.In(new HarnessFactory().FileSystem, temp.Combine(BuildName), Text)).Message, StringComparison.Ordinal);
            return;
        }

        Target(temp, target, says);

        Assert.Contains(refusal, Assert.Throws<IOException>(() => Compiles(temp)).Message, StringComparison.Ordinal);
    }

    /// <summary>A name that holds a quote or a backslash is spelled with one before it, and one that no path can be makes nothing.</summary>
    [Fact]
    public void AName_IsReadAsCMakeSpellsIt()
    {
        using var temp = new TempDirectory();

        Target(temp, "CMakeFiles/app.dir", "set(CMAKE_DEPENDS_DEPENDENCY_FILES \"\" \"a\\$b\" \"gcc\" \"d\"\n  \"\" \"a\0b\" \"gcc\" \"d\")");

        Assert.Equal([Built(temp, "a$b")], Compiles(temp).Select(one => one.Output));
    }

    /// <summary>The compiles there are where each directory that holds what says a target's is one's.</summary>
    private static IReadOnlyList<CompileRead> Compiles(TempDirectory temp)
    {
        Targets(
            temp,
            [.. Directory.GetFiles(temp.Combine(BuildName), "DependInfo.cmake", SearchOption.AllDirectories)
                .Select(info => Path.GetRelativePath(temp.Combine(BuildName), Path.GetDirectoryName(info)!))
                .Order(StringComparer.Ordinal)]);

        return MakeCompiles.In(new HarnessFactory().FileSystem, temp.Combine(BuildName) + Path.DirectorySeparatorChar, Text);
    }

    private static string? Text(string file) => File.Exists(file) ? File.ReadAllText(file) : null;

    /// <summary>Writes which targets CMake says there are, each by its directory in the build.</summary>
    private static void Targets(TempDirectory temp, params string[] targets)
        => temp.WriteFile(
            Path.Combine(BuildName, "CMakeFiles", "TargetDirectories.txt"),
            string.Concat(targets.Select(target => Slashed(Built(temp, string.Empty)) + "/" + Slashed(target) + "\n")));

    /// <summary>Writes what CMake keeps of a target in <paramref name="directory"/> of the build.</summary>
    private static void Target(TempDirectory temp, string directory, string info, string makefile = "", string? flags = "")
    {
        var target = Path.Combine([BuildName, .. directory.Split('/')]);

        temp.WriteFile(Path.Combine(target, "DependInfo.cmake"), info);
        temp.WriteFile(Path.Combine(target, "build.make"), makefile);

        if (flags is not null)
        {
            temp.WriteFile(Path.Combine(target, "flags.make"), flags);
        }
    }

    private static string Built(TempDirectory temp, string name) => Path.TrimEndingDirectorySeparator(temp.Combine([BuildName, .. name.Split('/')]));

    private static string Slashed(string path) => path.Replace('\\', '/');
}
