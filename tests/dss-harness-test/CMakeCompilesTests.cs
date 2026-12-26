using DssHarness.Core.Build;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;

namespace DssHarness.Tests;

/// <summary>
/// How a CMake build compiles each file, read from the answers its file API gives under every generator: held to answers of
/// the shape CMake 4 wrote under Visual Studio, which writes no list of its compiles.
/// </summary>
public sealed class CMakeCompilesTests
{
    private static CMakeToolchainReader Reader() => new(new PhysicalFileSystem(FilePermissionsFactory.Create()), new HostPlatform());

    private static void Answer(TempDirectory build, string source)
    {
        const string Reply = ".cmake/api/v1/reply/";
        build.WriteFile(Reply + "index-2026-01-01T00-00-00-0000.json",
            """{"cmake":{"version":{"string":"4.3.2"}},"reply":{"codemodel-v2":{"jsonFile":"codemodel.json"},"toolchains-v1":{"jsonFile":"toolchains.json"}}}""");
        build.WriteFile(Reply + "toolchains.json", """
            {"toolchains":[
              {"language":"CXX","compiler":{"id":"MSVC","path":"C:/VS/VC/Tools/MSVC/14.52.1/bin/Hostx64/x64/cl.exe","implicit":{"linkDirectories":[]}}},
              {"language":"RC","compiler":{"path":"rc","implicit":{}}}]}
            """);
        build.WriteFile(Reply + "codemodel.json", """
            {"paths":{"source":"SOURCE"},"configurations":[
              {"name":"Debug","targets":[{"jsonFile":"lib-Debug.json"}]},
              {"name":"Release","targets":[{"jsonFile":"lib-Release.json"}]}]}
            """.Replace("SOURCE", source.Replace('\\', '/'), StringComparison.Ordinal));

        foreach (var configuration in new[] { "Debug", "Release" })
        {
            build.WriteFile(Reply + $"lib-{configuration}.json", """
                {"name":"lib","sources":[{"path":"lib.cpp"},{"path":"lib.rc"},{"path":"lib.h"}],"compileGroups":[
                  {"language":"CXX","sourceIndexes":[0],"defines":[{"define":"NAME=\"x y\""}],
                   "includes":[{"path":"C:/src/my inc"},{"path":"C:/src/sys","isSystem":true}],
                   "compileCommandFragments":[{"fragment":"/DWIN32 /EHsc -FLAG"},{"fragment":"/FIC:/b/cmake_pch.hxx"}]},
                  {"language":"RC","sourceIndexes":[1]}]}
                """.Replace("FLAG", configuration == "Debug" ? "MDd" : "MD", StringComparison.Ordinal));
        }
    }

    /// <summary>
    /// Each file of C and C++ is said with the target and the configuration it is compiled for, its compiler, and its options:
    /// a define and a directory of a blank whole, as CMake says them, and a fragment in its words. A resource script is none.
    /// </summary>
    [Fact]
    public void EachCompileOfAVisualStudioBuild_IsSaidWithItsTarget()
    {
        using var source = new TempDirectory();
        using var build = new TempDirectory();
        Answer(build, source.Path);

        var (compiles, untold) = Reader().Compiles(build.Path, "debug");

        Assert.Null(untold);
        var compile = Assert.Single(compiles);
        Assert.Equal(("lib", "Debug", source.Combine("lib.cpp"), "CXX"), (compile.Target, compile.Configuration, compile.File, compile.Language));
        Assert.Equal(("C:/VS/VC/Tools/MSVC/14.52.1/bin/Hostx64/x64/cl.exe", "MSVC", true), (compile.Compiler.Path, compile.Compiler.Id, compile.Compiler.AsCl));
        Assert.Equal(["/D", "NAME=\"x y\"", "/I", "C:/src/my inc", "/external:I", "C:/src/sys", "/DWIN32", "/EHsc", "-MDd", "/FIC:/b/cmake_pch.hxx"], compile.Options);
        Assert.Equal(["Debug", "Release"], Reader().Compiles(build.Path, null).Compiles.Select(one => one.Configuration));
    }

    /// <summary>A build directory CMake answered nothing in says so, and gives no compile.</summary>
    [Fact]
    public void ABuildCMakeAnsweredNothingIn_SaysSo()
    {
        using var build = new TempDirectory();

        var (compiles, untold) = Reader().Compiles(build.Path, null);

        Assert.Empty(compiles);
        Assert.Equal($"CMake said nothing of how '{build.Path}' is compiled: a build of the leg configures it asking, which CMake answers from version 3.20", untold);
    }
}
