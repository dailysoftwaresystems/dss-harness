using System.Text.Json;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Json;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>A Dart SDK on this machine, whose own analyzer binds a package.</summary>
/// <param name="Folder">Its folder, absolute.</param>
/// <param name="Version">Its version, as its own <c>version</c> file says it.</param>
internal sealed record DartSdk(string Folder, string Version);

/// <summary>Which SDK a package's own build runs, or what is lacking for it (<see cref="DartSdks.Of"/>): one of the two.</summary>
/// <param name="Sdk">The SDK; null where there is none.</param>
/// <param name="Lacks">What is not there and how the package gets it; null where the SDK is there.</param>
internal readonly record struct DartSdkFound(DartSdk? Sdk, string? Lacks);

/// <summary>
/// The Dart SDK a package pins, found on the machine and never fetched: the Flutter version FVM pins for it (<c>.fvmrc</c>, or
/// <c>.fvm/fvm_config.json</c>, beside it or in a folder above it up to the tree's root) in FVM's cache, or where the project's own link
/// to it leads; else the Flutter its packages were resolved with, which <c>package_config.json</c> names; else the one on the
/// PATH. A pinned version that is not there is lacking, never another taken in its place. Nothing is started to tell it.
/// </summary>
internal sealed class DartSdks(IProcessRunner runner, IFileSystem fileSystem, PlatformId system)
{
    /// <summary>The variables FVM's cache is named by, the newer first.</summary>
    private static readonly string[] CacheVariables = ["FVM_CACHE_PATH", "FVM_HOME"];

    /// <summary>Each file FVM pins a project's version in, with the member that names it.</summary>
    private static readonly (string File, string Member)[] Pins = [(".fvmrc", "flutter"), (".fvm/fvm_config.json", "flutterSdkVersion")];

    /// <summary>What was found, by the folder it was looked for from.</summary>
    private readonly Dictionary<string, DartSdkFound> _found = new(StringComparer.Ordinal);

    private DartSdkFound? _onPath;

    /// <summary>The program of <paramref name="sdk"/> that starts its tools.</summary>
    /// <param name="sdk">The SDK.</param>
    public string ProgramOf(DartSdk sdk) => Path.Combine(sdk.Folder, "bin", system == PlatformId.Windows ? "dart.exe" : "dart");

    /// <summary>The SDK of the package in <paramref name="folder"/>.</summary>
    /// <param name="root">The tree's root, absolute.</param>
    /// <param name="folder">The package's folder, from the root; empty for the root itself.</param>
    /// <param name="config">What its packages were resolved to; null where they were not.</param>
    public DartSdkFound Of(string root, string folder, DartPackageConfig? config)
    {
        for (var at = folder; ; at = CodeGraphIds.DirectoryOf(at))
        {
            if (Pinned(Path.Combine(root, at)) is { } pinned)
            {
                return pinned;
            }

            if (at.Length == 0)
            {
                break;
            }
        }

        return config?.FlutterRoot is { } flutter ? _found.TryGetValue(flutter, out var held) ? held : _found[flutter] = OfFlutter(flutter) : _onPath ??= OnPath();
    }

    /// <summary>The SDK FVM pins in <paramref name="folder"/>; null where it pins none there.</summary>
    private DartSdkFound? Pinned(string folder)
    {
        if (_found.TryGetValue(folder, out var held))
        {
            return held;
        }

        foreach (var (file, member) in Pins)
        {
            var path = Path.Combine(folder, file);

            if (!fileSystem.IsFileOrUnlooked(path))
            {
                continue;
            }

            return _found[folder] = PinOf(path, member) is { } version
                ? IsVersion(version) ? OfPin(folder, version, path)
                    : new(null, $"'{path}' pins the Flutter '{version}', which is no version's name FVM keeps one by: run 'fvm use' with the version the project is built with")
                : new(null, $"'{path}' is where FVM pins a project's Flutter, and it names none: run 'fvm use' with the version the project is built with");
        }

        return null;
    }

    /// <summary>
    /// Whether <paramref name="version"/> is a name FVM keeps a Flutter by, below the folder of its versions: words of letters, digits and <c>. _ - + @</c>, a
    /// fork's before its version's (<c>acme/3.24.0</c>), none of dots alone. Any other would make a path that leads elsewhere, to a program the project's own files choose.
    /// </summary>
    private static bool IsVersion(string version)
        => version.Split('/').All(word => word.Any(char.IsAsciiLetterOrDigit) && word.All(letter => char.IsAsciiLetterOrDigit(letter) || letter is '.' or '_' or '-' or '+' or '@'));

    /// <summary>The version the file at <paramref name="path"/> pins by <paramref name="member"/>; null where it does not read, or names none.</summary>
    private string? PinOf(string path, string member)
    {
        try
        {
            using var stream = fileSystem.OpenRead(path);
            var read = JsonDepth.ParseDocument(stream);
            return read.RootElement.ValueKind == JsonValueKind.Object && read.RootElement.TryGetProperty(member, out var version) && version.ValueKind == JsonValueKind.String && version.GetString() is { Length: > 0 } named ? named : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>The SDK of the version <paramref name="version"/> the file <paramref name="pin"/> of <paramref name="folder"/> pins: in FVM's cache, as FVM itself runs it, else where the project's link leads.</summary>
    private DartSdkFound OfPin(string folder, string version, string pin)
    {
        var sees = runner.Sees(new Dictionary<string, string?>(StringComparer.Ordinal));
        var home = sees.GetValueOrDefault(system == PlatformId.Windows ? "USERPROFILE" : "HOME");
        var cache = CacheVariables.Select(sees.GetValueOrDefault).FirstOrDefault(named => !string.IsNullOrEmpty(named)) ?? (string.IsNullOrEmpty(home) ? null : Path.Combine(home, "fvm"));
        var cached = cache is null ? null : Path.Combine(cache, "versions", version);

        // The link stands for the version last used here, which is the one pinned only where the cache is somewhere no setting says.
        foreach (var flutter in new[] { cached, Path.Combine(folder, ".fvm", "versions", version), Path.Combine(folder, ".fvm", "flutter_sdk") }.OfType<string>())
        {
            if (fileSystem.IsDirectoryOrRaise(flutter))
            {
                return OfFlutter(fileSystem.ResolveLinks(flutter));
            }
        }

        return new(null, $"FVM pins Flutter {version} for it in '{pin}', and that version is not on this machine: run 'fvm install' in '{folder}'");
    }

    /// <summary>The SDK the Flutter in <paramref name="flutter"/> brings.</summary>
    private DartSdkFound OfFlutter(string flutter)
        => At(Path.Combine(flutter, "bin", "cache", "dart-sdk")) is { } sdk ? new(sdk, null)
            : new(null, $"the Flutter in '{flutter}' holds no Dart SDK yet: run its 'flutter --version' once, which fetches it");

    /// <summary>The SDK of the first of <c>dart</c> and <c>flutter</c> the PATH finds that stands in one.</summary>
    private DartSdkFound OnPath()
    {
        foreach (var program in new[] { "dart", "flutter" })
        {
            if (runner.Locate(program) is not { There: true, Path: { } path } || Path.GetDirectoryName(fileSystem.ResolveLinks(path)) is not { } bin || Path.GetDirectoryName(bin) is not { } folder)
            {
                continue;
            }

            if ((At(folder) ?? At(Path.Combine(bin, "cache", "dart-sdk"))) is { } sdk)
            {
                return new(sdk, null);
            }
        }

        return new(null, "no Dart SDK is found on this machine: neither 'dart' nor 'flutter' of one is on the PATH, and nothing of the project names one - install the Dart or the Flutter SDK the project is built with, or pin it with FVM");
    }

    /// <summary>The SDK in <paramref name="folder"/>; null where none is: it holds its version and its core library.</summary>
    private DartSdk? At(string folder)
    {
        var version = Path.Combine(folder, "version");

        if (!fileSystem.IsFileOrUnlooked(version) || !fileSystem.IsFileOrRaise(Path.Combine(folder, "lib", "core", "core.dart")))
        {
            return null;
        }

        using var reading = new StreamReader(fileSystem.OpenRead(version));
        return new(folder, reading.ReadToEnd().Trim());
    }
}
