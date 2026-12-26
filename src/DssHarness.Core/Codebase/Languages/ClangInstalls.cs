using DssHarness.Core.Configuration;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// Finds the clang C and C++ are read with: the newest installed whose library, libclang, stands beside it. Looked for where
/// a system's installers put one and nowhere else - never in the tree, and never by the PATH, whose directories an agent's
/// work may write - since what is loaded from there runs as this tool. A clang installed without its library is none.
/// </summary>
/// <param name="platform">Says which system this machine is.</param>
/// <param name="fileSystem">Looks at the places.</param>
/// <param name="visualStudio">Asks Visual Studio's installer which instance holds its clang.</param>
internal sealed class ClangInstalls(IHostPlatform platform, IFileSystem fileSystem, DeveloperEnvironmentProbe visualStudio)
{
    /// <summary>The component of Visual Studio's installer that is its clang.</summary>
    internal const string Component = "Microsoft.VisualStudio.Component.VC.Llvm.Clang";

    /// <summary>What a machine without one is told: what is lacking, and what installs it.</summary>
    internal static string Missing(PlatformId system) => "no installed clang with its library, libclang, was found: " + system switch
    {
        PlatformId.Windows => "LLVM's own installer has it, and Visual Studio's component 'C++ Clang Compiler for Windows' where it holds libclang.dll",
        PlatformId.MacOs => "Xcode and its Command Line Tools have it",
        _ => "a distribution's libclang package has it, as Ubuntu's libclang1 with its version, beside that version's libclang-common",
    };

    /// <summary>The clang to read with; null where this machine has none.</summary>
    /// <param name="cancellationToken">Stops the look.</param>
    public async Task<ClangInstall?> FindAsync(CancellationToken cancellationToken)
    {
        var folders = platform.Current switch
        {
            PlatformId.Windows => await OnWindowsAsync(cancellationToken).ConfigureAwait(false),
            PlatformId.MacOs => ["/Applications/Xcode.app/Contents/Developer/Toolchains/XcodeDefault.xctoolchain/usr", "/Library/Developer/CommandLineTools/usr"],
            _ => Versions("/usr/lib", "llvm-"),
        };

        return Newest(folders, platform.Current);
    }

    /// <summary>
    /// The newest clang of <paramref name="folders"/>, by the version its own headers' folder is named for; the first of two
    /// alike. A folder with no library, or with no headers of its own, holds none.
    /// </summary>
    /// <param name="folders">Each folder a clang is installed whole in.</param>
    /// <param name="system">The system, whose name for the library is looked for.</param>
    internal ClangInstall? Newest(IEnumerable<string> folders, PlatformId system)
    {
        ClangInstall? newest = null;
        var version = new Version(0, 0);

        foreach (var folder in folders)
        {
            string[] names = system switch
            {
                PlatformId.Windows => [Path.Combine("bin", "libclang.dll")],
                PlatformId.MacOs => [Path.Combine("lib", "libclang.dylib")],
                _ => [Path.Combine("lib", "libclang.so.1"), Path.Combine("lib", "libclang.so")],
            };

            if (names.Select(name => Path.Combine(folder, name)).FirstOrDefault(fileSystem.FileExists) is not { } library)
            {
                continue;
            }

            foreach (var headers in Versions(Path.Combine(folder, "lib", "clang"), string.Empty))
            {
                if (VersionOf(Path.GetFileName(headers)) is { } own && own > version && fileSystem.DirectoryExists(Path.Combine(headers, "include")))
                {
                    (newest, version) = (new(library, headers) { Sdk = system == PlatformId.MacOs ? SdkOf(folder) : null }, own);
                }
            }
        }

        return newest;
    }

    /// <summary>The SDK beside the clang installed in <paramref name="folder"/>, by where the Command Line Tools keep theirs and Xcode its own; null where neither is there.</summary>
    private string? SdkOf(string folder)
        => new[] { Path.Combine(folder, "..", "SDKs", "MacOSX.sdk"), Path.Combine(folder, "..", "..", "..", "Platforms", "MacOSX.platform", "Developer", "SDKs", "MacOSX.sdk") }
            .Select(Path.GetFullPath).FirstOrDefault(fileSystem.DirectoryExists);

    private async Task<IReadOnlyList<string>> OnWindowsAsync(CancellationToken cancellationToken)
    {
        var folders = new List<string> { Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "LLVM") };
        var found = await visualStudio
            .CheckAsync(new DeveloperEnvironmentConfig { Kind = DeveloperEnvironmentKinds.VisualStudio, RequiresComponent = Component }, cancellationToken)
            .ConfigureAwait(false);

        if (found is { CanSetUp: true, InstallationPath: { } instance })
        {
            folders.Add(Path.Combine(instance, "VC", "Tools", "Llvm", platform.Processor == "arm64" ? "ARM64" : "x64"));
        }

        return folders;
    }

    /// <summary>Each folder of <paramref name="directory"/> whose name begins with <paramref name="prefix"/>; none where it is not there or is not listed.</summary>
    private List<string> Versions(string directory, string prefix)
    {
        try
        {
            return fileSystem.DirectoryExists(directory)
                ? [.. fileSystem.EnumerateDirectories(directory).Where(folder => Path.GetFileName(folder).StartsWith(prefix, StringComparison.Ordinal)).Order(StringComparer.Ordinal)]
                : [];
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            return [];
        }
    }

    /// <summary>The version a folder of clang's headers is named for, its major alone since clang 16.</summary>
    private static Version? VersionOf(string name) => Version.TryParse(name.Contains('.', StringComparison.Ordinal) ? name : name + ".0", out var version) ? version : null;
}
