using DssHarness.Core.Build;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;

namespace DssHarness.Tests;

/// <summary>Which compiles a file that came, or is gone, leaves in doubt though none of them read it.</summary>
public sealed class IncludeSearchTests
{
    /// <summary>The command of a compile that looks in <c>early</c> and then in <c>inc</c>, one of them relative to its directory.</summary>
    private const string Looks = "g++ -I{T}/early -I../inc -c {T}/src/app.cpp";

    /// <summary>
    /// What came is in doubt where a name that a compile's text holds leads to it from a directory the compile looks in,
    /// the one it runs in among them, or, in quotes, from beside that text or another that it read: whatever the name is
    /// there for, however much of the path it holds, and whichever file holds it. What is gone is, where that name is in a
    /// question whether the file is there.
    /// </summary>
    /// <param name="text">What the source holds; or, after <c>inc:</c>, the header it includes from <c>inc</c>.</param>
    /// <param name="changed">What came, after <c>+</c>, or is gone, after <c>-</c>.</param>
    /// <param name="inDoubt">Whether the compile is in doubt for it.</param>
    [Theory]
    [InlineData("#include \"config.h\"", "+early/config.h", true)]
    [InlineData("#include <config.h>", "+early/config.h", true)]
    [InlineData("inc:#include <config.h>", "+early/config.h", true)]
    [InlineData("inc:#include \"config.h\"", "+inc/config.h", true)]
    [InlineData("inc:#include \"config.h\"", "+src/config.h", true)]
    [InlineData("inc:#include <config.h>", "+src/config.h", false)]
    [InlineData("#include \"config.h\"", "+src/config.h", true)]
    [InlineData("#include <config.h>", "+build/config.h", true)]
    [InlineData("#include <lib/config.h>", "+build/lib/config.h", true)]
    [InlineData("#include <config.h>", "+src/config.h", false)]
    [InlineData("#include \"config.h\"", "+other/config.h", false)]
    [InlineData("#include \"config.h\"", "+config.h", false)]
    [InlineData("#include \"config.h\"", "+early/sub/config.h", false)]
    [InlineData("#include \"config.h\"", "-early/config.h", false)]
    [InlineData("#include \"config.h\"", "+early/config.hpp", false)]
    [InlineData("#include \"config.h\"", "+early/myconfig.h", false)]
    [InlineData("#include <lib/config.h>", "+early/lib/config.h", true)]
    [InlineData("#include <lib\\config.h>", "+early/lib/config.h", true)]
    [InlineData("#include <./lib//x/../config.h>", "+early/lib/config.h", true)]
    [InlineData("#include <lib/config.h>", "+early/config.h", false)]
    [InlineData("#include <lib/config.h>", "+early/x/lib/config.h", false)]
    [InlineData("#include <lib/config.h>", "+early/other/config.h", false)]
    [InlineData("#include \"../inc/config.h\"", "+inc/config.h", true)]
    [InlineData("#include \"../lib/config.h\"", "+early/lib/config.h", true)]
    [InlineData("#include \"../../lib/config.h\"", "+x/lib/config.h", true)]
    [InlineData("#include \"../lib/config.h\"", "+early/config.h", false)]
    [InlineData("#include \"{T}/other/config.h\"", "+other/config.h", true)]
    [InlineData("#include <{T}/other/config.h>", "+early/config.h", false)]
    [InlineData("#include <{T}/other/config.h>", "+other/config.h", true)]
    [InlineData("#include < config.h >", "+early/config.h", true)]
    [InlineData("%include \"macros.inc\"", "+early/macros.inc", true)]
    [InlineData("      include 'common.f90'", "+early/common.f90", true)]
    [InlineData("import \"a/b.proto\";", "+early/a/b.proto", true)]
    [InlineData("constexpr char of[] = {\n#embed <data.bin>\n};", "+early/data.bin", true)]
    [InlineData("// don't include \"config.h\" if it's there", "+early/config.h", true)]
    [InlineData("#include config.h", "+early/config.h", false)]
    [InlineData("// config.h", "+early/config.h", false)]
    [InlineData("#if __has_include(\"config.h\")", "+early/config.h", true)]
    [InlineData("#if __has_include(\"config.h\")", "-early/config.h", true)]
    [InlineData("#if __has_include( <config.h> )", "-early/config.h", true)]
    [InlineData("inc:#if __has_include_next(<config.h>)", "-early/config.h", true)]
    [InlineData("inc:#if __has_include_next(\"config.h\")", "-early/config.h", true)]
    [InlineData("#if __has_embed(<data.bin>)", "-early/data.bin", true)]
    [InlineData("#if __has_embed(\"data.bin\" limit(1))", "-src/data.bin", true)]
    [InlineData("#if __has_include(\"config.h\")", "-other/config.h", false)]
    [InlineData("#if __has_include(CONFIG)", "-early/config.h", false)]
    public void ACompileIsInDoubt_WhereANameInWhatItReadLeadsToWhatChanged(string text, string changed, bool inDoubt)
    {
        using var temp = new TempDirectory();

        Assert.Equal(inDoubt ? changed[1..] : null, InDoubt(temp, text, Looks, changed));
    }

    /// <summary>
    /// A quoted name that is there beside the file that includes it, or asks for it, is always that one. Not where the
    /// include goes on from where that one is found, nor for a resource compiler, which looks elsewhere first, nor for an
    /// include of another language.
    /// </summary>
    [Theory]
    [InlineData("#include \"own.h\"", "app.cpp", false)]
    [InlineData("#  import\t\"own.h\"", "app.cpp", false)]
    [InlineData("#embed \"own.h\"", "app.cpp", false)]
    [InlineData("#if __has_include (\"own.h\")", "app.cpp", false)]
    [InlineData("#include <own.h>", "app.cpp", true)]
    [InlineData("#include_next \"own.h\"", "app.cpp", true)]
    [InlineData("#if __has_include_next(\"own.h\")", "app.cpp", true)]
    [InlineData("%include \"own.h\"", "app.asm", true)]
    [InlineData("#include \"own.h\"", "app.rc", true)]
    public void AQuotedNameThatIsBesideItsFile_IsThatOne(string text, string source, bool inDoubt)
    {
        using var temp = new TempDirectory();

        temp.WriteFile(Path.Combine("src", "own.h"));

        Assert.Equal(inDoubt ? "early/own.h" : null, InDoubt(temp, text, Looks, "+early/own.h", source: source));
    }

    /// <summary>
    /// A compile looks in each directory that its command names, however it does, from where it runs or from wherever the
    /// command goes first; or that a response file of it names, or a command in one word, for a shell; or what it is given
    /// beside that, be it a list or the words of a command.
    /// </summary>
    [Theory]
    [InlineData("g++ -I {T}/my/early", null, true)]
    [InlineData("g++ -isystem{T}/my/early/", null, true)]
    [InlineData("g++ -iquote ../my/early", null, true)]
    [InlineData("g++ -I../my/x/../early/.", null, true)]
    [InlineData("g++ \"-I{T}/my/early\"", null, true)]
    [InlineData("g++ -I'{T}/my/early'", null, true)]
    [InlineData("g++ -Wp,-I,{T}/my/early,-DX", null, true)]
    [InlineData("cl /external:I{T}\\my\\early", null, true)]
    [InlineData("clang --include-directory={T}/my/early", null, true)]
    [InlineData("g++ @flags.rsp", null, true)]
    [InlineData("g++ -I{T}/my", "/usr/include;{T}/my/early", true)]
    [InlineData("g++ -I{T}/my", "-O2 -I{T}/my/early", true)]
    [InlineData("g++", "{T}/my/early;/usr/include", true)]
    [InlineData("g++", "-I{T}/my/early -O2", true)]
    [InlineData("g++", "-I{T}\\my\\early -O2", true)]
    [InlineData("g++", "'-I{T}/my/early' -O2", true)]
    [InlineData("g++ -I{T}/my -I{T}/my/early/more -I{T}/early", "/usr/include", false)]
    [InlineData("g++ -Iearly -c x", null, false)]
    [InlineData("cd ../my && g++ -Iearly -c x", null, true)]
    [InlineData("chdir ../my && g++ -Iearly -c x", null, true)]
    [InlineData("pushd ../my && g++ -Iearly -c x", null, true)]
    [InlineData("cd .. && cd my && g++ -Iearly -c x", null, true)]
    [InlineData("cd /d {T}/my && cl -Iearly -c x", null, true)]
    [InlineData("CD /D {T}/my && cl -Iearly -c x", null, true)]
    [InlineData("cd ../my && g++ @there.rsp", null, true)]
    [InlineData("cd ../my && g++ @flags.rsp", null, true)]
    [InlineData("sh -c \"g++ -I../my/early -c x\"", null, true)]
    [InlineData(null, null, true)]
    public void ACompileLooksInEachDirectoryThatIsNamed(string? command, string? given, bool looks)
    {
        using var temp = new TempDirectory();

        temp.WriteFile(Path.Combine("build", "flags.rsp"), "-O2\n@more.rsp @flags.rsp");
        temp.WriteFile(Path.Combine("build", "more.rsp"), Spelled("\"-I{T}/my/early\"", temp));
        temp.WriteFile(Path.Combine("my", "there.rsp"), Spelled("-I{T}/my/early", temp));

        Assert.Equal(looks ? "my/early/config.h" : null, InDoubt(temp, "#include <config.h>", Here(command), "+my/early/config.h", given: Here(given)));

        // Where a separator is one of a shell's escapes, no command has it.
        static string? Here(string? said) => Path.DirectorySeparatorChar == '\\' ? said : said?.Replace('\\', '/');
    }

    /// <summary>What a value says is each directory of the list it can be, and each word of the command it can be, as cl splits one and as a shell does.</summary>
    [Fact]
    public void WhatAValueSays_IsEachOfAList_AndEachWordOfACommand()
        => Assert.Equal(
            [
                "a b", "'c d'", "e", "f",
                "a", "b", ";;", "'c", $"d'\ne{Path.PathSeparator}f",
                "a", "b", ";;", "c d", $"e{Path.PathSeparator}f",
            ],
            IncludeSearch.WordsIn($"a b ;; 'c d'\ne{Path.PathSeparator}f"));

    /// <summary>
    /// A root is a directory that a compile can be told to look in, as any other is. A separator that ends a word names
    /// one only where there is no other that it could be of, as there is one for each drive.
    /// </summary>
    [Fact]
    public void ACompileLooksInARootThatIsNamed()
    {
        using var temp = new TempDirectory();
        var root = Path.GetPathRoot(temp.Path)!;
        var came = Path.Combine(root, "none-is-there", "config.h");

        Assert.Equal(came, Found($"g++ -I{root}"));
        Assert.Equal(Path.IsPathFullyQualified("/") ? came : null, Found("g++ -Iinc/"));

        string? Found(string command)
            => Of(temp, StringComparer.Ordinal)
                .InDoubt([Compile(temp, "app.cpp", "#include <none-is-there/config.h>", command)], [came], [], TestContext.Current.CancellationToken)
                .Select(one => one.File)
                .SingleOrDefault();
    }

    /// <summary>
    /// A directory on the share that a compile runs on is looked in, by its whole name too, as is one on a drive of this
    /// machine from there, and the root of either; and however many separators come after that. So is a file there by its
    /// whole name. The drive is the test's own: a letter with no device behind it is another machine's, and is not looked in
    /// (<see cref="SpeltPathTests.ADriveLetter_IsAnotherMachines_UnlessItsDeviceIsADisks"/>); <c>Q:</c> stands for it here.
    /// </summary>
    [Theory]
    [InlineData(@"cl /I\\machine.invalid\share\early\lib", "#include <config.h>", @"\\machine.invalid\share\held\config.h")]
    [InlineData(@"cl /I..\early\lib", "#include <config.h>", @"\\machine.invalid\share\held\config.h")]
    [InlineData("cl /I//machine.invalid/share", "#include <early/lib/config.h>", @"\\machine.invalid\share\held\config.h")]
    [InlineData("cl /I//MACHINE.invalid/Share", "#include <early/lib/config.h>", @"\\machine.invalid\share\held\config.h")]
    [InlineData(@"cl /IQ:\early\lib", "#include <config.h>", @"Q:\held\config.h")]
    [InlineData("cl /IQ://early/lib", "#include <config.h>", @"Q:\held\config.h")]
    [InlineData("cl /IQ:/", "#include <early/lib/config.h>", @"Q:\held\config.h")]
    [InlineData("cl", "#include \"//machine.invalid/share/early/lib/config.h\"", @"\\machine.invalid\share\held\config.h")]
    public void ADirectoryIsLookedIn_OnItsOwnShare_AndOnADrive(string command, string text, string came)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows has a share or a drive be the root of a path.");

        using var temp = new TempDirectory();
        var drive = Path.GetPathRoot(temp.Path)![..1];
        command = command.Replace("Q:", drive + ":", StringComparison.Ordinal);
        came = came.Replace("Q:", drive + ":", StringComparison.Ordinal);
        var compile = new CompileRead(
            @"\\machine.invalid\share\build\app.o",
            @"\\machine.invalid\share\src\app.cpp",
            [],
            command,
            @"\\machine.invalid\share\build",
            AsCl: false);

        Directory.CreateDirectory(temp.Combine("early"));
        Directory.CreateDirectory(temp.Combine("held"));
        TestLinks.DirectoryLink(temp.Combine("early", "lib"), temp.Combine("held"));

        Assert.Equal(
            [(compile.Output, came)],
            new IncludeSearch(new ShareAndDrive(temp.Path), StringComparer.OrdinalIgnoreCase, _ => text, [], [], WindowsDouble.Disks())
                .InDoubt([compile], [came], [], TestContext.Current.CancellationToken));
    }

    /// <summary>
    /// A share and a drive that are both one directory here: what is asked of either is asked of that, and nothing is
    /// asked of any other place. The drive is the one <paramref name="directory"/> is on, a disk of this machine's as its
    /// device says.
    /// </summary>
    private sealed class ShareAndDrive(string directory) : PassThroughFileSystem(new HarnessFactory().FileSystem)
    {
        private readonly string[] _roots = [@"\\machine.invalid\share\", Path.GetPathRoot(directory)!];

        public override bool FileExists(string path) => Here(path) is { } here && base.FileExists(here);

        public override bool DirectoryExists(string path) => Here(path) is { } here && base.DirectoryExists(here);

        public override PathKind KindOf(string path) => Here(path) is { } here ? base.KindOf(here) : PathKind.None;

        public override string ResolveLinks(string path) => There(path, base.ResolveLinks(Here(path)!));

        public override IEnumerable<string> EnumerateFiles(string path, bool recursive)
            => base.EnumerateFiles(Here(path)!, recursive).Select(found => There(path, found));

        public override IEnumerable<string> EnumerateDirectories(string path)
            => base.EnumerateDirectories(Here(path)!).Select(found => There(path, found));

        private string? RootOf(string path) => Array.Find(_roots, root => (path + '\\').StartsWith(root, StringComparison.OrdinalIgnoreCase));

        private string? Here(string path) => RootOf(path) is { } root ? Path.Combine(directory, (path + '\\')[root.Length..].Trim('\\')) : null;

        private string There(string path, string found) => Path.Combine(RootOf(path)!, Path.GetRelativePath(directory, found));
    }

    /// <summary>
    /// Windows's short names are in no listing, so a word that starts with one is looked for, whatever the directory it is
    /// said from holds.
    /// </summary>
    [Fact]
    public void AShortName_IsLookedFor_ThoughNoListingHoldsIt()
    {
        using var temp = new TempDirectory();

        Directory.CreateDirectory(temp.Combine("build", "early"));
        Directory.CreateDirectory(temp.Combine("held"));
        TestLinks.DirectoryLink(temp.Combine("build", "early", "lib"), temp.Combine("held"));

        Assert.Equal("held/config.h", InDoubt(temp, "#include <config.h>", "g++ -IEARLY~1/lib", "+held/config.h", fileSystem: new ShortNamed()));
        Assert.Null(InDoubt(temp, "#include <config.h>", "g++ -IEARLY~1/lib", "+held/config.h"));
    }

    /// <summary>The real file system, where <c>EARLY~1</c> is also <c>early</c>, as Windows's short name of one is.</summary>
    private sealed class ShortNamed() : PassThroughFileSystem(new HarnessFactory().FileSystem)
    {
        public override bool DirectoryExists(string path) => base.DirectoryExists(Long(path));

        public override PathKind KindOf(string path) => base.KindOf(Long(path));

        public override string ResolveLinks(string path) => base.ResolveLinks(Long(path));

        private static string Long(string path) => path.Replace("EARLY~1", "early", StringComparison.Ordinal);
    }

    /// <summary>A directory whose name holds a space is named in quotes, or with what has a shell take that for no end of it.</summary>
    [Theory]
    [InlineData("g++ \"-I{T}/my early\"")]
    [InlineData("g++ -I\"{T}/my early\"")]
    [InlineData("g++ -I'../my early'")]
    [InlineData("g++ -I../my\\ early")]
    public void ADirectoryWithASpace_IsNamedInAnyShellsWords(string command)
    {
        using var temp = new TempDirectory();

        Assert.Equal("my early/config.h", InDoubt(temp, "#include <config.h>", command, "+my early/config.h"));
    }

    /// <summary>
    /// A name a macro spells is in no text: where one includes by a macro, or the command itself includes, what came is in
    /// doubt by the name of a file the compile read, where one name can lead to both. Not by that of its own source.
    /// </summary>
    [Theory]
    [InlineData("#include CONFIG", Looks, "+early/config.h", true)]
    [InlineData("#include CONFIG", Looks, "+src/config.h", true)]
    [InlineData("#include CONFIG", Looks, "+other/config.h", false)]
    [InlineData("#include CONFIG", Looks, "-early/config.h", false)]
    [InlineData("#include CONFIG", Looks, "+early/lib/config.h", false)]
    [InlineData("#include CONFIG", Looks, "+early/app.cpp", false)]
    [InlineData("int none;", Looks, "+early/config.h", false)]
    [InlineData("int none;", Looks + " -include config.h", "+early/config.h", true)]
    [InlineData("int none;", "cl /FIconfig.h /I{T}/early", "+early/config.h", true)]
    [InlineData("int none;", "cl /FIconfig.h /I{T}/other", "+early/config.h", false)]
    [InlineData("int none;", null, "+early/config.h", true)]
    public void ANameNoTextHolds_IsThatOfAFileThatWasRead(string text, string? command, string changed, bool inDoubt)
    {
        using var temp = new TempDirectory();

        Assert.Equal(inDoubt ? changed[1..] : null, InDoubt(temp, text, command, changed, read: ["inc/config.h"]));
    }

    /// <summary>Where one name that goes through a directory of both can lead to each, what came is in doubt from above that.</summary>
    [Fact]
    public void ANameNoTextHolds_CanBeAnyPartOfAPath()
    {
        using var temp = new TempDirectory();

        Assert.Equal("early/lib/config.h", InDoubt(temp, "#include CONFIG", Looks, "+early/lib/config.h", read: ["inc/lib/config.h"]));
        Assert.Null(InDoubt(temp, "#include CONFIG", Looks, "+early/other/config.h", read: ["inc/lib/config.h"]));
    }

    /// <summary>What a compile read is none that a name no text holds can lead it to otherwise, whatever else of that name it read.</summary>
    [Fact]
    public void ANameNoTextHolds_IsNotThatOfWhatWasRead()
    {
        using var temp = new TempDirectory();

        Assert.Null(InDoubt(temp, "#include CONFIG", Looks, "+early/config.h", read: ["early/config.h", "inc/config.h"]));
    }

    /// <summary>
    /// What is alike of two paths, for a name that no text holds, is told by how both are spelt, and by where both really
    /// are: each alone is enough.
    /// </summary>
    /// <param name="leads">Where <c>early/lib</c>, by which the file came, leads: <c>inc/alias</c> leads to <c>inc/x</c>.</param>
    /// <param name="command">The compile's command.</param>
    /// <param name="read">The file of its name that the compile read.</param>
    [Theory]
    [InlineData("held", "g++ -I{T}/early", "inc/lib/config.h")]
    [InlineData("held/x", "g++ -I{T}/held", "inc/alias/config.h")]
    public void ANameNoTextHolds_IsToldByHowBothAreSpelt_OrByWhereBothAre(string leads, string command, string read)
    {
        using var temp = new TempDirectory();

        Directory.CreateDirectory(temp.Combine("early"));
        Directory.CreateDirectory(temp.Combine("held", "x"));
        Directory.CreateDirectory(temp.Combine("inc", "x"));
        TestLinks.DirectoryLink(temp.Combine("early", "lib"), temp.Combine(leads.Split('/')));
        TestLinks.DirectoryLink(temp.Combine("inc", "alias"), temp.Combine("inc", "x"));

        Assert.Equal("early/lib/config.h", InDoubt(temp, "#include CONFIG", command, "+early/lib/config.h", read: [read]));
    }

    /// <summary>
    /// What cl prints leaves the system's own headers out, as ninja does those of any directory that a command names by one
    /// of their names: what came is in doubt where one of them has the name that leads to it.
    /// </summary>
    [Fact]
    public void OfWhatClRead_ItsOwnHeadersAreLookedFor()
    {
        using var temp = new TempDirectory();
        var system = temp.Combine("sdk", "include");
        var named = temp.Combine("Program Files", "lib");

        temp.WriteFile(Path.Combine("sdk", "include", "time.h"));
        temp.WriteFile(Path.Combine("sdk", "include", "sys", "types.h"));
        temp.WriteFile(Path.Combine("Program Files", "lib", "lib.h"));

        string? Found(string changed, bool asCl = true, string text = "int none;", string[]? read = null)
            => InDoubt(
                temp,
                text,
                $"cl -I{{T}}/early \"-I{named}\" -c {{T}}/src/app.cpp",
                changed,
                asCl: asCl,
                read: read,
                systems: [system, temp.Combine("nowhere")]);

        Assert.Equal("early/time.h", Found("+early/time.h"));
        Assert.Equal("early/sys/types.h", Found("+early/sys/types.h"));
        Assert.Null(Found("+early/types.h"));
        Assert.Null(Found("+early/sys/none.h"));
        Assert.Null(Found("+other/time.h"));
        Assert.Null(Found("-early/time.h"));
        Assert.Null(Found("+early/time.h", asCl: false));
        Assert.Null(Found("+early/time.h", read: ["early/time.h"]));

        // Which a path names as Windows spells one.
        Assert.Equal(Path.DirectorySeparatorChar == '\\' ? "early/lib.h" : null, Found("+early/lib.h"));
    }

    /// <summary>Of two compiles with one command, the one whose reads cl did not print says which of the system's own headers it read.</summary>
    [Fact]
    public void TheSystemsOwnHeaders_AreLookedForOfWhatClReadAlone()
    {
        using var temp = new TempDirectory();
        var other = Compile(temp, "app.cpp", "int none;", "cl -I{T}/early");
        var ofCl = other with { Output = temp.Combine("build", "cl.o"), AsCl = true };
        var came = temp.Combine("early", "time.h");

        temp.WriteFile(Path.Combine("sdk", "time.h"));

        Assert.Equal(
            [(ofCl.Output, came)],
            Of(temp, StringComparer.Ordinal, systems: [temp.Combine("sdk")]).InDoubt([other, ofCl], [came], [], TestContext.Current.CancellationToken));
    }

    /// <summary>
    /// What came is found by every way that leads to it: through a link that the name goes on by, one that a directory is
    /// named by, or one that the file that came is itself; whichever of them it is told by. Beside what one leads to is
    /// another place, and what nothing leads to is never found.
    /// </summary>
    [Theory]
    [InlineData("#include <lib/config.h>", "g++ -I{T}/early", "+held/config.h", true)]
    [InlineData("#include <lib/config.h>", "g++ -I{T}/early", "+early/lib/config.h", true)]
    [InlineData("#include <config.h>", "g++ -I{T}/early/lib", "+held/config.h", true)]
    [InlineData("#include <config.h>", "g++ -I../early/lib", "+held/config.h", true)]
    [InlineData("#include <config.h>", "g++ -I{T}/held", "+early/lib/config.h", true)]
    [InlineData("#include \"lib/config.h\"", "g++", "+held/config.h", false)]
    [InlineData("#include \"../early/lib/config.h\"", "g++", "+held/config.h", true)]
    [InlineData("#include \"{T}/early/lib/config.h\"", "g++", "+held/config.h", true)]
    [InlineData("#include <lib/sub/config.h>", "g++ -I{T}/early", "+held/sub/config.h", true)]
    [InlineData("#include <lib/config.h>", "g++ -I{T}/early", "+held/sub/config.h", false)]
    [InlineData("#include <again/config.h>", "g++ -I{T}/early", "+held/config.h", true)]
    [InlineData("#include <round/config.h>", "g++ -I{T}/early", "+held/config.h", false)]
    [InlineData("#include <config.h>", "g++ -I{T}/early", "+held/config.h", false)]
    [InlineData("#if __has_include(<lib/config.h>)", "g++ -I{T}/early", "-held/config.h", true)]
    [InlineData("#include <held/config.h>", "g++ -I{T}", "+early/lib/config.h", true)]
    [InlineData("#include \"../lib/config.h\"", "g++", "+early/lib/config.h", true)]
    [InlineData("#include <lib/config.h>", null, "+held/other/config.h", true)]
    [InlineData("#include <lib/config.h>", null, "+held/other.h", false)]
    [InlineData("#include <{T}/other/config.h>", null, "+held/config.h", false)]
    public void WhatCame_IsFoundThroughEachLinkThatLeadsToIt(string text, string? command, string changed, bool inDoubt)
    {
        using var temp = new TempDirectory();

        Directory.CreateDirectory(temp.Combine("held", "sub"));
        Directory.CreateDirectory(temp.Combine("early"));
        TestLinks.DirectoryLink(temp.Combine("early", "lib"), temp.Combine("held"));
        TestLinks.DirectoryLink(temp.Combine("early", "again"), temp.Combine("early", "lib"));

        if (text.Contains("round", StringComparison.Ordinal))
        {
            TestLinks.OrSkip(() =>
            {
                Directory.CreateSymbolicLink(temp.Combine("early", "round"), temp.Combine("early", "back"));
                Directory.CreateSymbolicLink(temp.Combine("early", "back"), temp.Combine("early", "round"));
            });
        }

        Assert.Equal(inDoubt ? changed[1..] : null, InDoubt(temp, text, command, changed));
    }

    /// <summary>
    /// What came is found through a link in the directory a compile runs in, which nothing names; one that what each compile
    /// is given names; and, by a name in quotes alone, one beside another file that it read.
    /// </summary>
    [Theory]
    [InlineData("build/lib", "#include <lib/config.h>", null, true)]
    [InlineData("early/lib", "#include <config.h>", "{T}/early/lib", true)]
    [InlineData("src/lib", "inc:#include \"lib/config.h\"", null, true)]
    [InlineData("src/lib", "inc:#include <lib/config.h>", null, false)]
    public void WhatCame_IsFoundThroughALinkInEachDirectoryThatIsLookedIn(string link, string text, string? given, bool inDoubt)
    {
        using var temp = new TempDirectory();
        var linked = temp.Combine(link.Split('/'));

        Directory.CreateDirectory(Path.GetDirectoryName(linked)!);
        Directory.CreateDirectory(temp.Combine("held"));
        TestLinks.DirectoryLink(linked, temp.Combine("held"));

        Assert.Equal(inDoubt ? "held/config.h" : null, InDoubt(temp, text, "g++", "+held/config.h", given: given));
    }

    /// <summary>A file that is a link itself is found where it is, through one on the way to it, and by one that leads to it.</summary>
    [Fact]
    public void AFileThatIsALink_IsFoundWhereItIs_AndWhatItLeadsToByIt()
    {
        using var temp = new TempDirectory();
        var real = temp.WriteFile("real.h");
        var other = temp.WriteFile(Path.Combine("held", "other.h"));

        Directory.CreateDirectory(temp.Combine("early"));
        TestLinks.DirectoryLink(temp.Combine("early", "lib"), temp.Combine("held"));
        TestLinks.OrSkip(() =>
        {
            File.CreateSymbolicLink(temp.Combine("held", "config.h"), real);
            File.CreateSymbolicLink(temp.Combine("early", "other.h"), other);
        });

        Assert.Equal("held/config.h", InDoubt(temp, "#include <lib/config.h>", "g++ -I{T}/early", "+held/config.h"));
        Assert.Equal("held/other.h", InDoubt(temp, "#include <other.h>", "g++ -I{T}/early", "+held/other.h"));
    }

    /// <summary>What cannot be looked at, followed or listed is as what is not there, whether it fails or is refused, and ends no search.</summary>
    [Theory]
    [InlineData("early/closed", "#include <closed/config.h>", "g++ -I{T}/early")]
    [InlineData("early/unread", "#include <unread/config.h>", "g++ -I{T}/early")]
    [InlineData("build/unlisted/lib", "#include <config.h>", "cd unlisted && g++ -Ilib")]
    public void WhatCannotBeLookedAt_IsAsWhatIsNotThere(string link, string text, string command)
    {
        using var temp = new TempDirectory();
        var linked = temp.Combine(link.Split('/'));

        Directory.CreateDirectory(Path.GetDirectoryName(linked)!);
        Directory.CreateDirectory(temp.Combine("held"));
        TestLinks.DirectoryLink(linked, temp.Combine("held"));

        Assert.Equal("held/config.h", InDoubt(temp, text, command, "+held/config.h"));
        Assert.Null(InDoubt(temp, text, command, "+held/config.h", fileSystem: new Refusing(() => new IOException("it fails"))));
        Assert.Null(InDoubt(temp, text, command, "+held/config.h", fileSystem: new Refusing(() => new UnauthorizedAccessException("it is refused"))));
    }

    /// <summary>The real file system, but for what one thing cannot be done with, as its name says.</summary>
    private sealed class Refusing(Func<Exception> refusal) : PassThroughFileSystem(new HarnessFactory().FileSystem)
    {
        public override PathKind KindOf(string path) => Path.GetFileName(path) == "closed" ? throw refusal() : base.KindOf(path);

        public override string ResolveLinks(string path) => Path.GetFileName(path) == "unread" ? throw refusal() : base.ResolveLinks(path);

        public override IEnumerable<string> EnumerateFiles(string path, bool recursive)
            => Path.GetFileName(path) == "unlisted" ? throw refusal() : base.EnumerateFiles(path, recursive);
    }

    /// <summary>What is at each place is asked once, whether something is there or not, however many names and compiles go through it.</summary>
    [Fact]
    public void WhatIsAtEachPlace_IsAskedOnce()
    {
        using var temp = new TempDirectory();
        var asked = new Asked();
        var app = Compile(temp, "app.cpp", "#include <Foo/a.h>\n#include <Foo/b.h>", Looks);
        var other = Compile(temp, "other.cpp", "#include \"Foo/a.h\"\n#include <Foo/b.h>", Looks);

        Directory.CreateDirectory(temp.Combine("early"));
        Directory.CreateDirectory(temp.Combine("inc"));

        Assert.Empty(new IncludeSearch(asked, StringComparer.Ordinal, File.ReadAllText, [], [], WindowsDouble.Disks()).InDoubt(
            [app, other],
            [temp.Combine("other", "Foo", "a.h"), temp.Combine("other", "Foo", "b.h")],
            [],
            TestContext.Current.CancellationToken));
        Assert.Contains(temp.Combine("early", "Foo.framework"), asked.Kinds);
        Assert.Equal(asked.Kinds.Distinct(), asked.Kinds);
    }

    /// <summary>A file that a compile read through a link is the one it leads to: what came there is none it could find otherwise.</summary>
    [Fact]
    public void WhatWasReadThroughALink_IsWhatItLeadsTo()
    {
        using var temp = new TempDirectory();

        Directory.CreateDirectory(temp.Combine("held"));
        Directory.CreateDirectory(temp.Combine("early"));
        TestLinks.DirectoryLink(temp.Combine("early", "lib"), temp.Combine("held"));

        Assert.Null(InDoubt(temp, "#include <lib/config.h>", "g++ -I{T}/early", "+held/config.h", read: ["early/lib/config.h"]));
        Assert.Equal("held/config.h", InDoubt(temp, "#include <lib/config.h>", "g++ -I{T}/early", "+held/config.h", read: ["inc/config.h"]));

        // So is the directory that a name no text holds can be from.
        Assert.Equal("held/config.h", InDoubt(temp, "#include CONFIG", "g++ -I{T}/early/lib", "+held/config.h", read: ["inc/config.h"]));
        Assert.Null(InDoubt(temp, "#include CONFIG", "g++ -I{T}/early", "+held/config.h", read: ["inc/config.h"]));
    }

    /// <summary>
    /// What a framework holds is found as Apple's compilers find it: by its name, from each directory a compile looks in,
    /// among its headers and its private ones, whichever of its versions it keeps them in; and one that another holds,
    /// from what that one does. Not by the same name elsewhere.
    /// </summary>
    [Theory]
    [InlineData("#include <Foo/Bar.h>", "clang -F{T}/early", "+early/Foo.framework/Headers/Bar.h", true)]
    [InlineData("#include \"Foo/Bar.h\"", "clang -F {T}/early", "+early/Foo.framework/PrivateHeaders/Bar.h", true)]
    [InlineData("#import <Foo/sub/Bar.h>", "clang -iframework../early", "+early/Foo.framework/Headers/sub/Bar.h", true)]
    [InlineData("#include <Foo/Bar.h>", "clang -F{T}/early", "+early/Foo.framework/Versions/A/Headers/Bar.h", true)]
    [InlineData("#if __has_include(<Foo/Bar.h>)", "clang -F{T}/early", "-early/Foo.framework/Headers/Bar.h", true)]
    [InlineData("#include <Foo/Bar.h>", "clang -F{T}/early", "+early/Other.framework/Headers/Bar.h", false)]
    [InlineData("#include <Foo/Bar.h>", "clang -F{T}/early", "+early/Foo.framework/Resources/Bar.h", false)]
    [InlineData("#include <Foo/Bar.h>", "clang -F{T}/early", "+other/Foo.framework/Headers/Bar.h", false)]
    [InlineData("#include \"Foo/Bar.h\"", "clang -F{T}/early", "+src/Foo.framework/Headers/Bar.h", false)]
    [InlineData("#include <Bar.h>", "clang -F{T}/early", "+early/Foo.framework/Headers/Bar.h", false)]
    [InlineData("#include <Sub/Bar.h>", "clang -F{T}/early", "+early/Foo.framework/Frameworks/Sub.framework/Headers/Bar.h", false)]
    [InlineData("held:#include <Sub/Bar.h>", "clang -F{T}/early", "+early/Foo.framework/Frameworks/Sub.framework/Headers/Bar.h", true)]
    public void WhatAFrameworkHolds_IsFoundByItsName(string text, string command, string changed, bool inDoubt)
    {
        using var temp = new TempDirectory();
        var framework = temp.Combine("early", "Foo.framework");

        Directory.CreateDirectory(Path.Combine(framework, "Versions", "A", "Headers"));

        if (changed.Contains("Versions", StringComparison.Ordinal))
        {
            TestLinks.DirectoryLink(Path.Combine(framework, "Versions", "Current"), Path.Combine(framework, "Versions", "A"));
            TestLinks.DirectoryLink(Path.Combine(framework, "Headers"), Path.Combine(framework, "Versions", "Current", "Headers"));
        }

        var holds = text.StartsWith("held:", StringComparison.Ordinal);

        if (holds)
        {
            temp.WriteFile(Path.Combine("early", "Foo.framework", "Headers", "Foo.h"), text[5..]);
        }

        Assert.Equal(inDoubt ? changed[1..] : null, InDoubt(temp, holds ? "#include <Foo/Foo.h>" : text, command, changed, read: holds ? ["early/Foo.framework/Headers/Foo.h"] : null));
    }

    /// <summary>
    /// A framework is found through any link: one that it is itself, whatever that leads to is called; one to what it keeps
    /// its headers in, and to the version of them; and one that it holds, or the directory it holds that in, is. So is one
    /// that holds the text, by how the text is spelt or by where it is. Not through one where no framework is looked for,
    /// nor by what a framework does not keep its headers in.
    /// </summary>
    /// <param name="links">Each link, with where it leads after <c>=</c>.</param>
    /// <param name="text">What the source holds; or, after the file that the compile also read and <c>|</c>, what that does.</param>
    /// <param name="changed">What came, after <c>+</c>, or is gone, after <c>-</c>.</param>
    /// <param name="inDoubt">Whether the compile is in doubt for it.</param>
    [Theory]
    [InlineData("early/Foo.framework=held", "#include <Foo/Bar.h>", "+held/Headers/Bar.h", true)]
    [InlineData("early/Foo.framework=held", "#include \"Foo/Bar.h\"", "+held/PrivateHeaders/Bar.h", true)]
    [InlineData("early/Foo.framework=held", "#import <Foo/sub/Bar.h>", "+held/Headers/sub/Bar.h", true)]
    [InlineData("early/Foo.framework=held", "#if __has_include(<Foo/Bar.h>)", "-held/Headers/Bar.h", true)]
    [InlineData("early/Foo.framework=held", "#include <Foo/Bar.h>", "-held/Headers/Bar.h", false)]
    [InlineData("early/Foo.framework=held", "#include <Foo/Bar.h>", "+held/Bar.h", false)]
    [InlineData("early/Foo.framework=held", "#include <Foo/Bar.h>", "+held/Resources/Bar.h", false)]
    [InlineData("early/Foo.framework=held", "#include <Other/Bar.h>", "+held/Headers/Bar.h", false)]
    [InlineData("early/Foo.framework=held", "#include <Bar.h>", "+held/Headers/Bar.h", false)]
    [InlineData("other/Foo.framework=held", "#include <Foo/Bar.h>", "+held/Headers/Bar.h", false)]
    [InlineData("src/Foo.framework=held", "#include \"Foo/Bar.h\"", "+held/Headers/Bar.h", false)]
    [InlineData("early/Foo.framework/PrivateHeaders=held", "#include <Foo/Bar.h>", "+held/Bar.h", true)]
    [InlineData(
        "early/Foo.framework=held;held/Versions/Current=held/Versions/A;held/Headers=held/Versions/Current/Headers",
        "#include <Foo/Bar.h>",
        "+held/Versions/A/Headers/Bar.h",
        true)]
    [InlineData("early/Foo.framework=held", "early/Foo.framework/Headers/Foo.h|#include <Sub/Bar.h>", "+held/Frameworks/Sub.framework/Headers/Bar.h", true)]
    [InlineData("early/Foo.framework=held", "#include <Sub/Bar.h>", "+held/Frameworks/Sub.framework/Headers/Bar.h", false)]
    [InlineData(
        "early/Foo.framework=held;held/Frameworks/Sub.framework=sub",
        "early/Foo.framework/Headers/Foo.h|#include <Sub/Bar.h>",
        "+sub/Headers/Bar.h",
        true)]
    [InlineData("early/Foo.framework=held;held/Frameworks/Sub.framework=sub", "#include <Sub/Bar.h>", "+sub/Headers/Bar.h", false)]
    [InlineData("early/Foo.framework/Frameworks=held", "early/Foo.framework/Headers/Foo.h|#include <Sub/Bar.h>", "+held/Sub.framework/Headers/Bar.h", true)]
    [InlineData("inc/alias=early/Foo.framework/Headers", "inc/alias/Foo.h|#include <Sub/Bar.h>", "+early/Foo.framework/Frameworks/Sub.framework/Headers/Bar.h", true)]
    [InlineData("inc/alias=early/Foo/Headers", "inc/alias/Foo.h|#include <Sub/Bar.h>", "+early/Foo/Frameworks/Sub.framework/Headers/Bar.h", false)]
    public void WhatAFrameworkHolds_IsFoundThroughAnyLink(string links, string text, string changed, bool inDoubt)
    {
        using var temp = new TempDirectory();

        foreach (var link in links.Split(';').Select(one => one.Split('=')))
        {
            var linked = temp.Combine(link[0].Split('/'));
            var leads = temp.Combine(link[1].Split('/'));

            Directory.CreateDirectory(Path.GetDirectoryName(linked)!);
            Directory.CreateDirectory(leads);
            TestLinks.DirectoryLink(linked, leads);
        }

        var holds = text.Split('|');

        if (holds.Length == 2)
        {
            temp.WriteFile(Path.Combine(holds[0].Split('/')), holds[1]);
        }

        Assert.Equal(
            inDoubt ? changed[1..] : null,
            InDoubt(temp, holds.Length == 2 ? "int none;" : text, "clang -F{T}/early", changed, read: holds.Length == 2 ? [holds[0]] : null));
    }

    /// <summary>
    /// What CMake found by looking through a compile's texts is what it read, unless one includes by a macro, or as none of
    /// C's languages does: it can have read anything then.
    /// </summary>
    [Theory]
    [InlineData("#include \"a.h\"", false)]
    [InlineData("# include <a.h> // include more", false)]
    [InlineData("included from a.h", false)]
    [InlineData("#include CONFIG", true)]
    [InlineData("#  include CONFIG", true)]
    [InlineData("#include_next CONFIG", true)]
    [InlineData("#import CONFIG", true)]
    [InlineData("#embed CONFIG", true)]
    [InlineData("\t.include \"a.inc\"", true)]
    [InlineData(". include \"a.inc\"", true)]
    [InlineData("nop\n%include 'a.inc'", true)]
    [InlineData("INCLUDE a.inc", true)]
    [InlineData("\n  .incbin \"a.bin\"", true)]
    [InlineData("inc:.include \"a.inc\"", true)]
    public void WhatCMakeFound_IsWhatACompileRead_UnlessATextIncludesOtherwise(string text, bool inDoubt)
    {
        using var temp = new TempDirectory();

        Assert.Equal(inDoubt ? "other/any.txt" : null, InDoubt(temp, text, Looks, "+other/any.txt", scanned: true));
        Assert.Null(InDoubt(temp, text, Looks, "+other/any.txt"));
        Assert.Equal("early/config.h", InDoubt(temp, "#include <config.h>", Looks, "+early/config.h", scanned: true));
    }

    /// <summary>
    /// A word that ends as another machine's name does has no such machine asked for anything, unless it is said on that
    /// one; nor has what a text has in quotes, which can start as one does.
    /// </summary>
    [Theory]
    [InlineData("cl -DURL=https://machine.invalid/early", "int none;")]
    [InlineData("cl /I\\\\machine.invalid\\early\\x", "int none;")]
    [InlineData("cl @//machine.invalid/flags/x", "int none;")]
    [InlineData("cl", "auto at = \"//machine.invalid/share/x/config.h\";")]
    [InlineData("cl", "#include \"//machine.invalid/share/x/config.h\"")]
    [InlineData("cl", "#include <//machine.invalid/share/x/config.h>")]
    public void NothingIsAskedOfAnotherMachine(string command, string text)
    {
        using var temp = new TempDirectory();
        var asked = new Asked();
        var compile = Compile(temp, "app.cpp", text + "\n#include <config.h>", command + " -I{T}/early");
        var search = new IncludeSearch(asked, StringComparer.OrdinalIgnoreCase, file => file == compile.Source ? File.ReadAllText(file) : string.Empty, [], [], WindowsDouble.Disks());

        Directory.CreateDirectory(temp.Combine("early"));

        Assert.Empty(search.InDoubt([compile], [temp.Combine("other", "config.h")], [], TestContext.Current.CancellationToken));
        Assert.Contains(temp.Combine("early"), asked.Kinds);
        Assert.DoesNotContain(asked.Of, path => SpeltPath.Machine(path, WindowsDouble.Disks()) is not null);
    }

    /// <summary>
    /// What ends a word is looked for where the first name of it is there, whichever root it is from and however many
    /// separators come after that: a word has as many ends as it has characters.
    /// </summary>
    [Fact]
    public void AnEndOfAWord_IsLookedFor_WhereItsFirstNameIsThere()
    {
        using var temp = new TempDirectory();
        var asked = new Asked();
        var root = Path.GetPathRoot(temp.Path)!;
        var compile = Compile(temp, "app.cpp", "#include <config.h>", $"g++ -I{root}/none-is-there/lib -Inone-is-there/lib -I{{T}}/early");

        Directory.CreateDirectory(temp.Combine("early"));

        Assert.Empty(new IncludeSearch(asked, StringComparer.Ordinal, File.ReadAllText, [], [], WindowsDouble.Disks())
            .InDoubt([compile], [temp.Combine("other", "config.h")], [], TestContext.Current.CancellationToken));
        Assert.Contains(temp.Combine("early"), asked.Of);
        Assert.DoesNotContain(Path.Combine(root, "none-is-there", "lib"), asked.Of);
        Assert.DoesNotContain(temp.Combine("build", "none-is-there", "lib"), asked.Of);
    }

    /// <summary>The real file system, which says what it was asked of, and asks nothing of another machine.</summary>
    private sealed class Asked() : PassThroughFileSystem(new HarnessFactory().FileSystem)
    {
        /// <summary>Each path that was asked of in any way.</summary>
        public List<string> Of { get; } = [];

        /// <summary>Each that was asked what is at it.</summary>
        public List<string> Kinds { get; } = [];

        public override bool FileExists(string path) => IsHere(path) && base.FileExists(path);

        public override bool DirectoryExists(string path) => IsHere(path) && base.DirectoryExists(path);

        public override PathKind KindOf(string path)
        {
            Kinds.Add(path);

            return IsHere(path) ? base.KindOf(path) : PathKind.None;
        }

        private bool IsHere(string path)
        {
            Of.Add(path);

            return SpeltPath.Machine(path, WindowsDouble.Disks()) is null;
        }
    }

    /// <summary>
    /// Names compare as the file system they are on compares them; and each compile in doubt is told of with the first by
    /// name of what it is in doubt for, whatever is asked of the rest, and nothing is where nothing changed or was compiled.
    /// </summary>
    [Fact]
    public void EachCompileInDoubt_IsToldOfWithTheFirst()
    {
        using var temp = new TempDirectory();
        var app = Compile(temp, "app.cpp", "#include \"Config.h\"\n#include <b.h>\n#include <a.h>", Looks);
        var other = Compile(temp, "other.cpp", "#include <b.h>", Looks);
        var plain = Compile(temp, "plain.cpp", "int none;", Looks);
        var unsaid = plain with { Output = temp.Combine("build", "unsaid.o"), Read = null };
        string[] came = [temp.Combine("early", "b.h"), temp.Combine("early", "a.h")];

        IReadOnlyList<(string Output, string File)> Search(StringComparer paths, IReadOnlyList<CompileRead> compiles, IReadOnlyCollection<string> files, IReadOnlyCollection<string>? gone = null)
            => Of(temp, paths).InDoubt(compiles, files, gone ?? [], TestContext.Current.CancellationToken);

        Assert.Equal(
            [(app.Output, came[0]), (other.Output, came[0]), (unsaid.Output, came[1])],
            Search(StringComparer.Ordinal, [app, other, plain, unsaid], came));
        Assert.Empty(Search(StringComparer.Ordinal, [plain, unsaid], []));
        Assert.Empty(Search(StringComparer.Ordinal, [], came));
        Assert.Equal([(unsaid.Output, came[0])], Search(StringComparer.Ordinal, [app, other, unsaid], [], [came[0]]));

        string[] config = [temp.Combine("early", "config.h")];

        Assert.Empty(Search(StringComparer.Ordinal, [app], config));
        Assert.Equal([(app.Output, config[0])], Search(StringComparer.OrdinalIgnoreCase, [app], config));
        Assert.Empty(Search(StringComparer.OrdinalIgnoreCase, [app with { Read = [temp.Combine("EARLY", "config.h")] }], config));
        Assert.Empty(Search(StringComparer.OrdinalIgnoreCase, [app with { Read = [temp.Combine("early", "CONFIG.H")] }], config));

        var forced = Compile(temp, "forced.cpp", "int none;", "cl /FICONFIG.H /I{T}/early");

        forced = forced with { Read = [.. forced.Read!, temp.Combine("inc", "config.h")] };

        Assert.Empty(Search(StringComparer.Ordinal, [forced], config));
        Assert.Equal([(forced.Output, config[0])], Search(StringComparer.OrdinalIgnoreCase, [forced], config));
    }

    /// <summary>The words of a command as a POSIX shell splits it.</summary>
    [Fact]
    public void ShellWords_AreSplitAsAShellSplitsThem()
        => Assert.Equal(
            ["a", "b c", "d\"e", "f g", "\\h", "$i", "j\\k", "", "l", "m\\\"n"],
            IncludeSearch.ShellWords("a 'b c'\t\"d\\\"e\"\n f\\ g '\\h' \"\\$i\" \"j\\k\" '' l 'm\\\"n'"));

    /// <summary>What came, or is gone, from where a compile of <paramref name="text"/> is in doubt for it; <see langword="null"/> where it is not.</summary>
    private static string? InDoubt(
        TempDirectory temp,
        string text,
        string? command,
        string changed,
        string source = "app.cpp",
        bool asCl = false,
        string? given = null,
        string[]? read = null,
        string[]? systems = null,
        bool scanned = false,
        IFileSystem? fileSystem = null)
    {
        var header = text.StartsWith("inc:", StringComparison.Ordinal);
        var compile = Compile(temp, source, header ? "#include \"held.h\"" : text, command);

        temp.WriteFile(Path.Combine("inc", "held.h"), Spelled(header ? text[4..] : string.Empty, temp));

        var file = temp.Combine(changed[1..].Split('/'));
        var found = Of(temp, StringComparer.Ordinal, given is null ? [] : [.. IncludeSearch.WordsIn(Spelled(given, temp))], systems, fileSystem).InDoubt(
            [
                compile with
                {
                    AsCl = asCl,
                    Scanned = scanned,
                    Read = [.. compile.Read!, temp.Combine("inc", "held.h"), .. (read ?? []).Select(one => temp.Combine(one.Split('/')))],
                },
            ],
            changed[0] == '+' ? [file] : [],
            changed[0] == '-' ? [file] : [],
            TestContext.Current.CancellationToken);

        return found.Select(one => Path.GetRelativePath(temp.Path, one.File).Replace('\\', '/')).SingleOrDefault();
    }

    /// <summary>A compile of a source in <c>src</c> that holds <paramref name="text"/>, run in <c>build</c>, which read that alone.</summary>
    private static CompileRead Compile(TempDirectory temp, string source, string text, string? command)
    {
        var file = temp.WriteFile(Path.Combine("src", source), Spelled(text, temp));

        Directory.CreateDirectory(temp.Combine("build"));

        return new(temp.Combine("build", source + ".o"), file, [file], command is null ? null : Spelled(command, temp), temp.Combine("build"), AsCl: false);
    }

    private static IncludeSearch Of(
        TempDirectory temp,
        StringComparer paths,
        IReadOnlyCollection<string>? everywhere = null,
        IReadOnlyCollection<string>? systems = null,
        IFileSystem? fileSystem = null)
        => new(
            fileSystem ?? new HarnessFactory().FileSystem,
            paths,
            file => File.Exists(file) ? File.ReadAllText(file) : string.Empty,
            everywhere ?? [],
            systems ?? [],
            WindowsDouble.Disks());

    private static string Spelled(string text, TempDirectory temp) => text.Replace("{T}", temp.Path.Replace('\\', '/'), StringComparison.Ordinal);
}
