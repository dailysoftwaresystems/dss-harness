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
    [Theory]
    [InlineData(false, "-I/m/src -I /m/inc -isystem /m/lib -iquote/m/q -idirafter /m/after -F/m/f --sysroot=/m/root -Xclang -include -Xclang /m/first.h", "-I/w/src -I /w/inc -isystem /w/lib -iquote/w/q -idirafter /w/after -F/w/f --sysroot=/w/root -Xclang -include -Xclang /w/first.h")]
    [InlineData(false, "-DAT=/m/src -D -I/m/src -U /m/src -std=/m/src -x /m/src", "-DAT=/m/src -D -I/m/src -U /m/src -std=/m/src -x /m/src")]
    [InlineData(true, "/I/m/src /external:I/m/lib /I /m/inc /imsvc /m/ms /FI/m/first.h /clang:-isystem/m/lib", "/I/w/src /external:I/w/lib /I /w/inc /imsvc /w/ms /FI/w/first.h /clang:-isystem/w/lib")]
    [InlineData(true, "/DAT=/m/src /D /I/m/src /std:/m/src", "/DAT=/m/src /D /I/m/src /std:/m/src")]
    public void APathAnOptionTakes_IsPlacedElsewhere_AndNothingThatOnlyLooksLikeOne(bool cl, string given, string placed)
        => Assert.Equal(placed, string.Join(' ', ClangOptions.Placed(given.Split(' '), cl, path => path.StartsWith("/m/", StringComparison.Ordinal) ? $"/w/{path[3..]}" : path)));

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
    [InlineData(false, "-Xclang", "--dependent-libraries")]
    [InlineData(false, "-Xclang", "-gcodeview-command-line")]
    [InlineData(false, "-Xclang")]
    [InlineData(false, "-load")]
    [InlineData(false, "-Wp,-DA,-fplugin=evil.so")]
    [InlineData(false, "@options.rsp")]
    [InlineData(false, "--config=evil.cfg")]
    [InlineData(false, "-fmodules")]
    [InlineData(false, "-resource-dir=evil")]
    [InlineData(false, "-specs=evil")]
    [InlineData(false, "--specs=./nano.specs")]
    [InlineData(true, "--specs=nano.specs")]
    [InlineData(false, "b.cpp")]
    [InlineData(false, "-I")]
    [InlineData(true, "/clang:-fplugin=evil.dll")]
    [InlineData(true, "/clang:-I")]
    [InlineData(true, "-Xclang", "-load", "-Xclang", "evil.dll")]
    [InlineData(true, "/winsysroot", "evil")]
    [InlineData(true, "@options.rsp")]
    [InlineData(true, "/clr")]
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

    /// <summary>
    /// What projects often tell their compiler of its warnings, its optimizer, its linker and its assembler is left out, asked for or against, gcc's own that clang would refuse a compile for among it; what
    /// they hand the preprocessor by gcc, or clang by cl's way, is let through as the command's own words are.
    /// </summary>
    [Fact]
    public void WhatProjectsOftenSay_LeavesNoFileUnread()
    {
        var gnu = Of(
            false, "-fmax-errors=5", "-ftemplate-backtrace-limit=0", "-fconstexpr-ops-limit=100000000", "-fno-gnu-unique", "-fno-ipa-sra", "-ftree-vectorize", "-fno-tree-vectorize", "-falign-functions=32",
            "-fno-canonical-system-headers", "-fno-var-tracking-assignments", "-ftls-model=initial-exec", "-ffp-contract=off", "-ftrapv", "-pg", "-static", "-shared", "-Wa,-mbig-obj", "-Wl,-z,now",
            "-Wp,-D_FORTIFY_SOURCE=2,-MD,a.d", "-fmodules-ts", "-fmodule-mapper=a.modmap", "-fdeps-format=p1689r5", "-fmodule-file=shop=shop.pcm", "-fmodule-output=shop.pcm", "-fprebuilt-module-path=made", "-fopenmp-simd", "-fno-rtti", "a.cpp");

        Assert.Null(gnu.Refused);
        Assert.Equal(["-D_FORTIFY_SOURCE=2", "-fopenmp-simd", "-fno-rtti"], gnu.Given);

        var cl = Of(
            true, "/analyze", "/analyze:external-", "/Brepro", "/external:anglebrackets", "/volatile:iso", "/experimental:external", "/execution-charset:utf-8", "/validate-charset", "/Zm200", "/d2FH4-", "/Qvec-report:1", "/await",
            "-fcolor-diagnostics", "-flto=thin", "-gcodeview", "/clang:-O3", "/clang:-Wall", "/clang:-DB=1", "/constexpr:steps1000", "a.cpp");

        Assert.Null(cl.Refused);
        Assert.Equal(["/clang:-O3", "/clang:-DB=1", "/constexpr:steps1000"], cl.Given);
    }

    /// <summary>
    /// A driver's compile is handed on, whose macro and whose want of exceptions and of types at run time clang knows by the same word; gcc's hardened one as what it stands for, before what the command
    /// says of any of it itself, and the checks of the C library's calls only where the code is optimized.
    /// </summary>
    [Fact]
    public void ADriversCompile_AndAHardenedOne_AreReadByWhatTheyStandFor()
    {
        Assert.Equal(["/kernel", "/DA"], Of(true, "/kernel", "/DA", "a.cpp").Given);
        Assert.Equal(["-fPIE", "-D_GLIBCXX_ASSERTIONS", "-D_FORTIFY_SOURCE=3", "-O2", "-U_FORTIFY_SOURCE"], Of(false, "-O2", "-U_FORTIFY_SOURCE", "-fhardened", "a.cpp").Given);
        Assert.Equal(["-fPIE", "-D_GLIBCXX_ASSERTIONS", "-DA"], Of(false, "-fhardened", "-DA", "a.cpp").Given);
        Assert.Equal(["-fPIE", "-D_GLIBCXX_ASSERTIONS", "-O2", "-O0"], Of(false, "-O2", "-O0", "-fhardened", "a.cpp").Given);
        Assert.Equal("-fhardened", Of(true, "/fhardened", "a.cpp").Refused?.Replace('/', '-'));
    }

    /// <summary>
    /// The character set of the sources is told by a name .NET has, however cl or iconv names it, and handed to clang by none of its words; that of what the program holds says nothing of what is
    /// read. One that is not known leaves the file unread.
    /// </summary>
    [Theory]
    [InlineData(true, "/source-charset:.1252", "windows-1252")]
    [InlineData(true, "-source-charset:shift_jis", "shift_jis")]
    [InlineData(true, "/source-charset:utf-8", null)]
    [InlineData(true, "/execution-charset:.932", null)]
    [InlineData(false, "-finput-charset=CP932", "shift_jis")]
    [InlineData(false, "-finput-charset=SJIS", "shift_jis")]
    [InlineData(false, "-finput-charset=ISO8859-15", "iso-8859-15")]
    [InlineData(false, "-finput-charset=latin1", "iso-8859-1")]
    [InlineData(false, "-finput-charset=UTF-8", null)]
    [InlineData(false, "-fexec-charset=CP1252", null)]
    [InlineData(false, "-finput-charset=none-such", null, true)]
    [InlineData(true, "/source-charset:.1", null, true)]
    [InlineData(true, "/source-charset:", null, true)]
    public void ACharacterSet_IsToldByItsName(bool cl, string word, string? charset, bool isRefused = false)
    {
        var options = Of(cl, word, "a.cpp");

        Assert.Empty(options.Given);
        Assert.Equal((charset, isRefused ? word : null), (options.Charset, options.Refused));
    }

    /// <summary>The directories the options let through have clang look in are told, however they are written.</summary>
    [Fact]
    public void TheDirectoriesClangLooksIn_AreToldFromItsOptions()
    {
        Assert.Equal(["a", "b", "c"], ClangOptions.IncludedBy(["-Ia", "-isystem", "b", "-DX", "-iquotec"], cl: false));
        Assert.Equal(["a", "b", "c"], ClangOptions.IncludedBy(["/Ia", "/external:I", "b", "/imsvcc"], cl: true));
        Assert.Equal(["a", "b", "c"], ClangOptions.IncludedBy(["/clang:-Ia", "/clang:-isystemb", "/clang:-DI", "-Ic"], cl: true));
    }

    /// <summary>
    /// The files of an embedded gcc's own that say what a program is linked of say nothing of the code, and that of its C library's small build says one folder of headers: beside the gcc the
    /// build names, else beside the program itself. Where neither says where that is, the word leaves the file unread.
    /// </summary>
    [Theory]
    [InlineData("/opt/arm/bin/arm-none-eabi-g++", "--specs=nosys.specs", "-x|c++|-DA")]
    [InlineData("/opt/arm/bin/arm-none-eabi-g++", "-specs=rdimon.specs", "-x|c++|-DA")]
    [InlineData("/opt/arm/bin/arm-none-eabi-g++", "--specs=nano.specs", "-x|c++|-DA|-isystem|/opt/arm/arm-none-eabi/include/newlib-nano")]
    [InlineData("arm-none-eabi-g++", "--specs=nano.specs", null)]
    [InlineData("/usr/bin/g++", "--specs=nano.specs", null)]
    public void AnEmbeddedGccsOwnSpecs_AreLetThrough_WithTheFolderOneSays(string program, string specs, string? options)
    {
        using var temp = new TempDirectory();

        var (question, refused) = new ClangCompile(temp.Path, temp.Combine("a.cpp"), [program, specs, "-DA", "a.cpp"]).Question();

        Assert.Equal((options, options is null ? specs : null), (question is null ? null : string.Join('|', question.Options), refused));
    }

    /// <summary>What CMake hands clang's own reading for every compile on Windows - the C runtime's library, the debug data's form, a static one's visibility - says nothing of the code, and leaves no file unread.</summary>
    [Theory]
    [InlineData("-O3 -DNDEBUG -std=c++23 -D_DLL -D_MT -Xclang --dependent-lib=msvcrt", "-O3 -DNDEBUG -std=c++23 -D_DLL -D_MT")]
    [InlineData("-O0 -D_DEBUG -D_DLL -D_MT -Xclang --dependent-lib=msvcrtd -g -Xclang -gcodeview", "-O0 -D_DEBUG -D_DLL -D_MT")]
    [InlineData("-D_DEBUG -Xclang -flto-visibility-public-std -D_MT -Xclang --dependent-lib=libcmtd", "-D_DEBUG -D_MT")]
    public void WhatCMakeHandsClangOnWindows_IsLeftOut_AndTheFileRead(string words, string given)
    {
        var options = Of(false, [.. words.Split(' '), "-c", "a.cpp"]);

        Assert.Null(options.Refused);
        Assert.Equal(given.Split(' '), options.Given);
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

        var (compiles, problem) = ClangCompiles.Read(json, temp.Path, windows: false, _ => null);

        Assert.Null(problem);
        Assert.Equal([temp.Combine("a.cpp"), temp.Combine("b.cpp")], compiles.Select(compile => compile.File));
        Assert.Equal(["g++", "-DNAME=\"x", "y\"", "-DB=1 2", "-c", "a.cpp"], compiles[0].Command);
        Assert.Equal([false, true], compiles.Select(compile => compile.Cl));
        Assert.Equal(["/DA=1 2"], compiles[1].Options().Given);
    }

    /// <summary>
    /// A directory that is no full path is one from the folder the list stands in, made whole once: the file, the word of the command
    /// that names it and the question go by the one directory. One from the root that says no drive is of that folder's, on Windows.
    /// </summary>
    [Theory]
    [InlineData(".", "")]
    [InlineData("../sub/./deep", "../sub/deep")]
    [InlineData("/proj/build", "/proj/build")]
    public void ADirectoryThatIsNotWhole_IsTakenFromTheListsOwnFolder(string directory, string whole)
    {
        using var temp = new TempDirectory();
        var build = temp.Combine("build", "leg");
        var expected = whole.StartsWith('/') ? Path.Combine(Path.GetPathRoot(build)!, "proj", "build") : Path.GetFullPath(Path.Combine(build, whole));

        var (compiles, problem) = ClangCompiles.Read($$"""[{"directory":"{{directory}}","file":"src/a.cpp","arguments":["g++","-Iinc","-c","src/a.cpp"]}]""", build, windows: OperatingSystem.IsWindows(), _ => null);

        Assert.Null(problem);
        var (question, refused) = Assert.Single(compiles).Question();
        Assert.Null(refused);
        Assert.Equal((Path.Combine(expected, "src", "a.cpp"), expected), (question!.File, question.Directory));
        Assert.Equal(["-x", "c++", "-Iinc"], question.Options);
    }

    /// <summary>
    /// The words of a file a command names stand in its place, those of a file that one names too, taken from the directory of the compile. Where one is missing, names itself, or holds a word
    /// that is not let through, the file is what leaves the source unread, and nothing it holds is told.
    /// </summary>
    [Theory]
    [InlineData("g++", "-Iinc \"-DA=1 2\"\n@more.rsp", "-DB", "-Iinc|-DA=1 2|-DB")]
    [InlineData("cl.exe", "/Iinc \"/DA=1 2\"\n@more.rsp", "/DB", "/Iinc|/DA=1 2|/DB")]
    [InlineData("g++", "-Iinc", null, "-Iinc")]
    [InlineData("g++", "-Iinc @more.rsp", null, null)]
    [InlineData("g++", "-Iinc @flags.rsp", null, null)]
    [InlineData("g++", "[a secret]", null, null)]
    public void AFileOfWords_IsReadInItsPlace_OrIsWhatLeavesTheSourceUnread(string program, string words, string? more, string? given)
    {
        using var temp = new TempDirectory();
        var texts = new Dictionary<string, string?>(StringComparer.Ordinal) { [temp.Combine("flags.rsp")] = words, [temp.Combine("more.rsp")] = more };

        var (compiles, problem) = ClangCompiles.Read($$"""[{"directory":".","file":"a.cpp","arguments":["{{program}}","@flags.rsp","-c","a.cpp"]}]""", temp.Path, windows: false, path => texts[path]);

        Assert.Null(problem);
        var options = Assert.Single(compiles).Options();
        Assert.Equal((given ?? string.Empty, given is null ? "@flags.rsp" : null), (string.Join('|', options.Given), options.Refused));
    }

    /// <summary>A file of words that stands and does not read leaves its own source unread by its name, and every other compile of the list as it is.</summary>
    [Fact]
    public void AFileOfWordsThatDoesNotRead_LeavesItsOwnSourceUnreadAlone()
    {
        using var temp = new TempDirectory();

        var (compiles, problem) = ClangCompiles.Read(
            """[{"directory":".","file":"a.cpp","arguments":["g++","@flags.rsp","a.cpp"]},{"directory":".","file":"b.cpp","arguments":["g++","-DB","b.cpp"]}]""",
            temp.Path, windows: false, _ => throw new UnauthorizedAccessException("denied"));

        Assert.Null(problem);
        Assert.Equal(["@flags.rsp", null], compiles.Select(compile => compile.Options().Refused));
        Assert.Equal(["-DB"], compiles[1].Options().Given);
    }

    /// <summary>A word that is no path, a null character in it, leaves its own source unread by its name, wherever it stands; a list that says such a directory or file does not read.</summary>
    [Fact]
    public void AWordThatIsNoPath_LeavesItsOwnSourceUnreadAlone()
    {
        using var temp = new TempDirectory();

        var (compiles, problem) = ClangCompiles.Read(
            """[{"directory":".","file":"a.cpp","arguments":["g++","@a\u0000b","a.cpp"]},{"directory":".","file":"b.cpp","arguments":["g++","-Ia\u0000b","b.cpp"]},{"directory":".","file":"c.cpp","arguments":["g++","-DC","c.cpp"]}]""",
            temp.Path, windows: false, _ => string.Empty);

        Assert.Null(problem);
        Assert.Equal(["@a\0b", "-Ia\0b", null], compiles.Select(compile => compile.Options().Refused));
        Assert.Equal(["-DC"], compiles[2].Options().Given);

        foreach (var entry in new[] { """{"directory":"a\u0000b","file":"a.cpp","arguments":["g++","a.cpp"]}""", """{"directory":".","file":"a\u0000b.cpp","arguments":["g++","a.cpp"]}""" })
        {
            Assert.Equal("its compile 1 says no directory, file or command", ClangCompiles.Read($"[{entry}]", temp.Path, windows: false, _ => null).Problem);
        }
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
    [InlineData("GNU", "/usr/bin/c++", "/usr/lib/gcc/x86_64-linux-gnu/13", "--target=x86_64-linux-gnu|--gcc-install-dir=/usr/lib/gcc/x86_64-linux-gnu/13|-stdlib=libstdc++|-x|c++|-x|c++|-D|A=1")]
    [InlineData("GNU", "arm-none-eabi-g++", "/opt/arm/lib/gcc/arm-none-eabi/13.2.1", "--target=arm-none-eabi|--gcc-install-dir=/opt/arm/lib/gcc/arm-none-eabi/13.2.1|-stdlib=libstdc++|-x|c++|-x|c++|-D|A=1|-isystem|/opt/arm/arm-none-eabi/include/newlib-nano", "--specs=nano.specs")]
    [InlineData("Clang", "/usr/bin/clang++", "/usr/lib/gcc/x86_64-linux-gnu/13", "-x|c++|-x|c++|-D|A=1")]
    public void ACMakeCompile_IsReadWithTheHeadersOfItsOwnCompiler(string id, string path, string links, string options, params string[] more)
    {
        using var temp = new TempDirectory();
        var cl = id == "MSVC";
        var compile = ClangCompile.Of(
            new CMakeCompile("lib", "Debug", temp.Combine("a.cpp"), "CXX", new(path, id, cl, links.Length == 0 ? [] : [links]), [cl ? "/D" : "-D", "A=1", .. more]), temp.Path);

        Assert.Equal(options.Split('|'), compile.Question().Question!.Options);
    }

    /// <summary>One that does not read leaves no compile, with why: none is passed over in silence.</summary>
    [Theory]
    [InlineData("{}", "it is no list of compiles")]
    [InlineData("[{\"directory\":\"/b\",\"file\":\"a.c\",\"arguments\":[\"cc\",\"a.c\"]},{\"directory\":\"/b\",\"file\":\"b.c\"}]", "its compile 2 says no directory, file or command")]
    [InlineData("[{\"directory\":\"/b\",\"file\":\"a.c\",\"arguments\":[\"cc\",1]}]", "its compile 1 says no directory, file or command")]
    public void ACompileDatabaseThatDoesNotRead_SaysWhy(string json, string why)
    {
        var (compiles, problem) = ClangCompiles.Read(json, Path.GetTempPath(), windows: false, _ => null);

        Assert.Empty(compiles);
        Assert.Equal(why, problem);
    }
}
