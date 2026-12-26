using DssHarness.Core.Build;
using DssHarness.Core.Codebase.Languages;

namespace DssHarness.Tests;

/// <summary>
/// What a build's own compile hands to clang's reading of its file: each option that says what the code means, none that
/// says only what is made of it, and no reading at all by one that is not known - a plugin's, a response file's.
/// </summary>
public sealed class ClangOptionsTests
{
    private static ClangOptions Of(bool cl, params string[] words) => ClangOptions.Of([cl ? "cl.exe" : "g++", .. words], cl, word => word == "a.cpp");

    /// <summary>What a compile by gcc or clang says of the code is handed on in its order, and what it writes, warns of and debugs is not.</summary>
    [Fact]
    public void AGnuCompile_KeepsWhatTheCodeMeans_AndNothingItWrites()
    {
        var options = Of(false, "-DA=1", "-D", "B", "-Iinc", "-I", "more", "-isystem", "sys", "-isystemjoined", "-std=gnu++20", "-fno-exceptions", "-O2", "-m64",
            "-g", "-Wall", "-Werror", "-MD", "-MT", "a.o", "-MF", "a.d", "-fvisibility=hidden", "-pipe", "-o", "a.o", "-c", "a.cpp");

        Assert.Null(options.Refused);
        Assert.Equal(["-DA=1", "-D", "B", "-Iinc", "-I", "more", "-isystem", "sys", "-isystemjoined", "-std=gnu++20", "-fno-exceptions", "-O2", "-m64"], options.Given);
    }

    /// <summary>cl's own options are read alike, begun by either sign.</summary>
    [Fact]
    public void AClCompile_KeepsWhatTheCodeMeans_AndNothingItWrites()
    {
        var options = Of(true, "/nologo", "/TP", "-DA=1", "/D", "B", "-Iinc", "-external:Isys", "-external:W0", "/FIfirst.h", "/EHsc", "/std:c++20", "-MDd", "/Zc:__cplusplus",
            "/utf-8", "/permissive-", "/Zi", "/Ob0", "/RTC1", "/W4", "/wd4996", "/Yupch.hxx", "/Fppch.pch", "/Foa.obj", "/Fda.pdb", "/FS", "-c", "a.cpp");

        Assert.Null(options.Refused);
        Assert.Equal(["/TP", "-DA=1", "/D", "B", "-Iinc", "-external:Isys", "/FIfirst.h", "/EHsc", "/std:c++20", "-MDd", "/Zc:__cplusplus", "/utf-8", "/permissive-"], options.Given);
    }

    /// <summary>
    /// A word that may load code, take options from a file, hand one to another program or choose another set of headers
    /// leaves the file unread, by its name: nothing let through beside it.
    /// </summary>
    [Theory]
    [InlineData(false, "-fplugin=evil.so")]
    [InlineData(false, "-fpass-plugin=evil.so")]
    [InlineData(false, "-Xclang", "-load", "-Xclang", "evil.so")]
    [InlineData(false, "-load")]
    [InlineData(false, "-Wp,-MD,a.d")]
    [InlineData(false, "@options.rsp")]
    [InlineData(false, "--config=evil.cfg")]
    [InlineData(false, "-fmodules")]
    [InlineData(false, "-resource-dir=evil")]
    [InlineData(false, "-specs=evil")]
    [InlineData(false, "b.cpp")]
    [InlineData(false, "-I")]
    [InlineData(true, "/clang:-fplugin=evil.dll")]
    [InlineData(true, "-Xclang", "-load", "-Xclang", "evil.dll")]
    [InlineData(true, "/winsysroot", "evil")]
    [InlineData(true, "@options.rsp")]
    [InlineData(true, "/clr")]
    [InlineData(true, "/analyze")]
    [InlineData(true, "b.cpp")]
    public void AnOptionThatIsNotKnown_LeavesTheFileUnread_ByItsName(bool cl, params string[] words)
    {
        var options = Of(cl, ["-DA=1", .. words]);

        Assert.Equal(words[0], options.Refused);
        Assert.Empty(options.Given);
    }

    /// <summary>
    /// What a machine, a sanitizer or a thing turned off is told is let through by its form, so a newer compiler's needs no name
    /// here; a profile's and a coverage's options, whose files the program made writes, are left out, as what they say is not of the code.
    /// </summary>
    [Fact]
    public void ASanitizersAMachinesAndAProfilesOptions_AreLetThroughByTheirForm()
    {
        var options = Of(
            false, "-fsanitize=address,undefined", "-fno-sanitize-recover=all", "-fprofile-instr-generate", "-fprofile-use=/a/file", "-fcoverage-mapping", "-mno-red-zone", "-mcmodel=large",
            "-fno-delete-null-pointer-checks", "-fsanitize-ignorelist=/a/file");

        Assert.Null(options.Refused);
        Assert.Equal(["-fsanitize=address,undefined", "-fno-sanitize-recover=all", "-mno-red-zone", "-mcmodel=large", "-fno-delete-null-pointer-checks"], options.Given);

        var cl = Of(true, "/fsanitize=address", "-mavx10.1");

        Assert.Null(cl.Refused);
        Assert.Equal(["-fsanitize=address", "-mavx10.1"], cl.Given);
    }

    /// <summary>The directories the options let through have clang look in are told, however they are written.</summary>
    [Fact]
    public void TheDirectoriesClangLooksIn_AreToldFromItsOptions()
    {
        Assert.Equal(["a", "b", "c"], ClangOptions.IncludedBy(["-Ia", "-isystem", "b", "-DX", "-iquotec"], cl: false));
        Assert.Equal(["a", "b", "c"], ClangOptions.IncludedBy(["/Ia", "/external:I", "b", "/imsvcc"], cl: true));
    }

    /// <summary>
    /// A precompiled header is never read in its own form, which a program made: the header it stands for is given in its
    /// place, to clang's reading itself, whose driver would take the form that stands beside it.
    /// </summary>
    [Fact]
    public void APrecompiledHeader_IsReadAsTheHeaderItIsMadeOf()
    {
        var options = Of(false, "-Xclang", "-include-pch", "-Xclang", "pch.hxx.pch", "-Xclang", "-include", "-Xclang", "pch.hxx", "-include", "other.h", "-c", "a.cpp");

        Assert.Null(options.Refused);
        Assert.Equal(["-Xclang", "-include", "-Xclang", "pch.hxx", "-Xclang", "-include", "-Xclang", "other.h"], options.Given);
    }

    /// <summary>
    /// A build's compiles are read in their order, its command split as the system that ran it splits one, its arguments
    /// taken as they are, and each file whole from the directory it is compiled in.
    /// </summary>
    [Fact]
    public void ACompileDatabase_IsReadInItsOrder()
    {
        using var temp = new TempDirectory();
        var directory = temp.Path.Replace('\\', '/');
        var json = "[{\"directory\":\"" + directory + "\",\"command\":\"g++ -DNAME=\\\\\\\"x y\\\\\\\" '-DB=1 2' -c a.cpp\",\"file\":\"a.cpp\"},"
            + "{\"directory\":\"" + directory + "\",\"arguments\":[\"cl.exe\",\"/DA=1 2\",\"b.cpp\"],\"file\":\"b.cpp\"}]";

        var (compiles, problem) = ClangCompiles.Read(json, windows: false);

        Assert.Null(problem);
        Assert.Equal([temp.Combine("a.cpp"), temp.Combine("b.cpp")], compiles.Select(compile => compile.File));
        Assert.Equal(["g++", "-DNAME=\"x", "y\"", "-DB=1 2", "-c", "a.cpp"], compiles[0].Command);
        Assert.Equal([false, true], compiles.Select(compile => compile.Cl));
        Assert.Equal(["/DA=1 2"], compiles[1].Options().Given);
    }

    /// <summary>
    /// A compile is asked of clang by whose options it takes, never by its program's path, beside which an agent may have put
    /// a file of options; a C++ compiler's file is C++ whatever its name says.
    /// </summary>
    [Fact]
    public void AQuestion_NamesNoProgramOfTheCommands()
    {
        using var temp = new TempDirectory();
        var compile = new ClangCompile(temp.Path, temp.Combine("a.c"), [temp.Combine("tools", "g++"), "-DA", "a.c"]);

        var (question, refused) = compile.Question();

        Assert.Null(refused);
        Assert.Equal((temp.Combine("a.c"), temp.Path, false), (question!.File, question.Directory, question.Cl));
        Assert.Equal(["-x", "c++", "-DA"], question.Options);
        Assert.Equal((null, "-fplugin=x"), (compile with { Command = ["gcc", "-fplugin=x"] }).Question());
    }

    /// <summary>
    /// Clang reads the headers of the installation the build's compiler is of, never those it finds by itself: a toolset of
    /// Visual Studio by the folder cl stands in, a MinGW and a system's gcc by the directory it links from.
    /// </summary>
    [Theory]
    [InlineData("MSVC", "C:/VS/VC/Tools/MSVC/14.52.1/bin/Hostx64/x64/cl.exe", "", "--target=x86_64-pc-windows-msvc|/vctoolsdir|C:/VS/VC/Tools/MSVC/14.52.1|/TP|/D|A=1")]
    [InlineData("MSVC", "C:/VS/VC/Tools/MSVC/14.52.1/bin/Hostx64/arm64/cl.exe", "", "--target=aarch64-pc-windows-msvc|/vctoolsdir|C:/VS/VC/Tools/MSVC/14.52.1|/TP|/D|A=1")]
    [InlineData("GNU", "C:/mingw/bin/g++.exe", "C:/mingw/lib/gcc/x86_64-w64-mingw32/13.2.0", "--target=x86_64-w64-mingw32|--sysroot=C:/mingw|-x|c++|-x|c++|-D|A=1")]
    [InlineData("GNU", "/usr/bin/c++", "/usr/lib/gcc/x86_64-linux-gnu/13", "--target=x86_64-linux-gnu|--gcc-install-dir=/usr/lib/gcc/x86_64-linux-gnu/13|-x|c++|-x|c++|-D|A=1")]
    [InlineData("Clang", "/usr/bin/clang++", "/usr/lib/gcc/x86_64-linux-gnu/13", "-x|c++|-x|c++|-D|A=1")]
    public void ACMakeCompile_IsReadWithTheHeadersOfItsOwnCompiler(string id, string path, string links, string options)
    {
        using var temp = new TempDirectory();
        var cl = id == "MSVC";
        var compile = ClangCompile.Of(
            new CMakeCompile("lib", "Debug", temp.Combine("a.cpp"), "CXX", new(path, id, cl, links.Length == 0 ? [] : [links]), [cl ? "/D" : "-D", "A=1"]), temp.Path);

        Assert.Equal(options.Split('|'), compile.Question().Question!.Options);
    }

    /// <summary>One that does not read leaves no compile, with why: none is passed over in silence.</summary>
    [Theory]
    [InlineData("{}", "it is no list of compiles")]
    [InlineData("[{\"directory\":\"/b\",\"file\":\"a.c\",\"arguments\":[\"cc\",\"a.c\"]},{\"directory\":\"/b\",\"file\":\"b.c\"}]", "its compile 2 says no directory, file or command")]
    [InlineData("[{\"directory\":\"/b\",\"file\":\"a.c\",\"arguments\":[\"cc\",1]}]", "its compile 1 says no directory, file or command")]
    public void ACompileDatabaseThatDoesNotRead_SaysWhy(string json, string why)
    {
        var (compiles, problem) = ClangCompiles.Read(json, windows: false);

        Assert.Empty(compiles);
        Assert.Equal(why, problem);
    }
}
