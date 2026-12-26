using DssHarness.Core.Codebase.Languages;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;

namespace DssHarness.Tests;

/// <summary>Which installed clang C and C++ are read with: the newest that holds its library and its own headers.</summary>
public sealed class ClangInstallsTests
{
    private static ClangInstalls Installs()
    {
        var files = new PhysicalFileSystem(FilePermissionsFactory.Create());
        var platform = new HostPlatform();
        return new(platform, files, new DeveloperEnvironmentProbe(platform, new ProcessRunner(platform, FilePermissionsFactory.Create(), CliRunner.CliProgram), files));
    }

    private static string Install(TempDirectory root, string name, string version, string? library)
    {
        root.WriteFile(Path.Combine(name, "lib", "clang", version, "include", "stddef.h"), string.Empty);

        if (library is not null)
        {
            root.WriteFile(Path.Combine(name, library), string.Empty);
        }

        return root.Combine(name);
    }

    /// <summary>
    /// The newest is taken by its number, never by its name's order, and a newer one without its library is passed over: on
    /// each system by that system's name for the library.
    /// </summary>
    [Theory]
    [InlineData(PlatformId.Windows, "bin/libclang.dll")]
    [InlineData(PlatformId.MacOs, "lib/libclang.dylib")]
    [InlineData(PlatformId.Linux, "lib/libclang.so.1")]
    public void TheNewestWithItsLibrary_IsTaken(PlatformId system, string library)
    {
        using var root = new TempDirectory();
        IReadOnlyList<string> folders =
        [
            Install(root, "a", "9.0.1", library), Install(root, "b", "21", library), Install(root, "c", "15.0.7", library), Install(root, "d", "23", null), root.Combine("none"),
        ];

        var found = Installs().Newest(folders, system)!;

        Assert.Equal(Path.GetFullPath(root.Combine("b", library)), Path.GetFullPath(found.Library));
        Assert.Equal(root.Combine("b", "lib", "clang", "21"), found.Resources);
        Assert.Null(Installs().Newest([root.Combine("d"), root.Combine("none")], system));
    }

    /// <summary>
    /// On macOS the SDK beside the clang is read, the Command Line Tools' or Xcode's by where each keeps it, as nothing tells a library of
    /// the system's headers what starts a compiler tells that; a compile that names its own keeps it.
    /// </summary>
    [Fact]
    public void AMacsClang_IsReadWithTheSdkBesideIt()
    {
        using var root = new TempDirectory();
        const string Library = "lib/libclang.dylib";
        var tools = Install(root, Path.Combine("CommandLineTools", "usr"), "17", Library);
        var xcode = Install(root, Path.Combine("Xcode", "Toolchains", "Default.xctoolchain", "usr"), "21", Library);
        Directory.CreateDirectory(root.Combine("CommandLineTools", "SDKs", "MacOSX.sdk"));
        var own = Directory.CreateDirectory(root.Combine("Xcode", "Platforms", "MacOSX.platform", "Developer", "SDKs", "MacOSX.sdk")).FullName;

        Assert.Equal(root.Combine("CommandLineTools", "SDKs", "MacOSX.sdk"), Installs().Newest([tools], PlatformId.MacOs)!.Sdk);
        Assert.Equal(own, Installs().Newest([tools, xcode], PlatformId.MacOs)!.Sdk);

        var question = new ClangQuestion("a.c", root.Path, false, ["-DA"]);
        Assert.Equal(["-isysroot", own, "-DA"], question.In(own).Options);
        Assert.Equal(["-DA"], question.In(null).Options);
        Assert.Equal(["-isysroot", "/its/own"], (question with { Options = ["-isysroot", "/its/own"] }).In(own).Options);
    }

    /// <summary>A machine without one is told what installs it, on each system by its own means.</summary>
    [Fact]
    public void AMachineWithNone_IsToldWhatInstallsIt()
    {
        const string None = "no installed clang with its library, libclang, was found: ";

        Assert.Equal(None + "LLVM's own installer has it, and Visual Studio's component 'C++ Clang Compiler for Windows' where it holds libclang.dll", ClangInstalls.Missing(PlatformId.Windows));
        Assert.Equal(None + "Xcode and its Command Line Tools have it", ClangInstalls.Missing(PlatformId.MacOs));
        Assert.Equal(None + "a distribution's libclang package has it, as Ubuntu's libclang1 with its version, beside that version's libclang-common", ClangInstalls.Missing(PlatformId.Linux));
    }
}
