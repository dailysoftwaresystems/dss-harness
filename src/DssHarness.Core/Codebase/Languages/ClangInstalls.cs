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
    internal static string Missing(PlatformId system) => $"no installed clang with its library, libclang, was found. {Needed(system)}";

    /// <summary>Which clang C and C++ are read with, and what installs one on <paramref name="system"/>.</summary>
    internal static string Needed(PlatformId system) => $"C and C++ are read with clang {ClangLibrary.Oldest.ToString(System.Globalization.CultureInfo.InvariantCulture)} or a later one: " + system switch
    {
        PlatformId.Windows => "LLVM's own installer has it, and a Visual Studio whose component 'C++ Clang Compiler for Windows' is that new, as Visual Studio 2022's is not",
        PlatformId.MacOs => "a newer Xcode or its Command Line Tools have it; Apple numbers its clang otherwise, so the one there is asked what it tells, and not judged by its number",
        _ => $"a distribution's libclang package of that version has it, as Ubuntu's libclang1-{ClangLibrary.Oldest.ToString(System.Globalization.CultureInfo.InvariantCulture)} beside libclang-common-{ClangLibrary.Oldest.ToString(System.Globalization.CultureInfo.InvariantCulture)}-dev: clang 18, Ubuntu 24.04's own, is too old",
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
    /// alike. So where it is too old (<see cref="ClangLibrary.TooOld"/>) each other is too, for the numbers of one system's clangs are of one maker. A folder with no library, or with no headers of its own, holds none.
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
                // Debian's and Ubuntu's packages name it by its version alone since 20.
                _ => [Path.Combine("lib", "libclang.so.1"), Path.Combine("lib", $"libclang-{Path.GetFileName(folder)[(Path.GetFileName(folder).LastIndexOf('-') + 1)..]}.so.1"), Path.Combine("lib", "libclang.so")],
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
