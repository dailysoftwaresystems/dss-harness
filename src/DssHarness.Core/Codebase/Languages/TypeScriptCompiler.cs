using System.Globalization;
using System.Text.Json;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Json;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// The TypeScript a project has installed (<see cref="TypeScriptCompilers"/>): the one whose answers bind its files, never
/// one the tool ships or another project's.
/// </summary>
/// <param name="Version">Its version, as its package says it.</param>
/// <param name="Package">Its package's folder, full, with no link in its path.</param>
/// <param name="Program">
/// The program its own language server is, from version 7, which its package for this system holds; null of 6, whose server
/// is JavaScript that Node runs (<see cref="TypeScriptServer"/>).
/// </param>
internal sealed record TypeScriptCompiler(string Version, string Package, string? Program);

/// <summary>What a project's TypeScript was found to be: a compiler, or none with why.</summary>
/// <param name="Compiler">The compiler; null where there is none to ask.</param>
/// <param name="Missing">Why there is none, and how the project gets one; null where there is.</param>
internal readonly record struct TypeScriptFound(TypeScriptCompiler? Compiler, string? Missing);

/// <summary>
/// Finds the TypeScript a project has installed: the nearest <c>node_modules/typescript</c> from the project's folder up to
/// the tree's root, as Node looks for it - and on to the root of a checkout that holds the tree, as the main checkout holds its worktrees, whose
/// packages are what a build in the tree runs - and no further: what stands above is not the repository's. One found that
/// cannot be asked is no reason to look higher: a build there would run that one too.
/// </summary>
/// <param name="fileSystem">Looks at the folders and reads the packages.</param>
/// <param name="system">The system the compiler runs on.</param>
/// <param name="processor">The processor it runs on (<see cref="PlatformNames.ForArchitecture"/>).</param>
internal sealed class TypeScriptCompilers(IFileSystem fileSystem, PlatformId system, string processor)
{
    /// <summary>How a project gets the compiler its files are bound by.</summary>
    internal const string Installing = "install it as the project does, as with 'npm install --save-dev typescript'";

    /// <summary>The first version whose package holds its compiler as a program of each system's own.</summary>
    private const int Native = 7;

    /// <summary>The least version served: a project on an older one is lacking, which says so, and every test of it runs.</summary>
    internal const int Oldest = 6;

    /// <summary>The newest version served: what a package of the tree gives by a range of versions is read by it, for the package's file names no project and so no compiler.</summary>
    internal static readonly Version Newest = new(7, 0, 2);

    /// <summary>Finds the Vue tools a project has installed beside its compiler.</summary>
    public VueToolsFinder Vue => field ??= new(fileSystem, this);

    /// <summary>The TypeScript of the project in <paramref name="folder"/> of the tree at <paramref name="root"/>.</summary>
    /// <param name="root">The tree's root, full.</param>
    /// <param name="folder">The project's folder from the root, with forward separators; empty for the root itself.</param>
    public TypeScriptFound Find(string root, string folder)
    {
        ArgumentException.ThrowIfNullOrEmpty(root);
        ArgumentNullException.ThrowIfNull(folder);

        for (var from = folder; ; from = from.LastIndexOf('/') is var cut and >= 0 ? from[..cut] : string.Empty)
        {
            Work.Step();
            var modules = from.Length == 0 ? "node_modules/typescript" : $"{from}/node_modules/typescript";
            var package = Path.GetFullPath(Path.Combine(root, modules));

            if (fileSystem.IsDirectoryOrRaise(package))
            {
                return Read(package, modules);
            }

            if (from.Length == 0)
            {
                break;
            }
        }

        var above = Above(root);

        foreach (var from in above)
        {
            var package = Path.Combine(from, "node_modules", "typescript");

            if (fileSystem.IsDirectoryOrRaise(package))
            {
                return Read(package, package);
            }
        }

        var top = above.Count == 0 ? "the tree's root" : $"'{above[^1]}', the checkout the tree stands in,";
        return new(null, $"no TypeScript is installed for it: no node_modules from '{(folder.Length == 0 ? "." : folder)}' up to {top} holds one - {Installing}");
    }

    /// <summary>
    /// The folders above the tree at <paramref name="root"/> whose packages are the repository's too, nearest first: up to the root of the farthest checkout
    /// that holds the tree, told by the <c>.git</c> there; none where none does. Looked at once a tree.
    /// </summary>
    /// <param name="root">The tree's root, full.</param>
    public IReadOnlyList<string> Above(string root)
    {
        lock (_above)
        {
            if (_above.TryGetValue(root, out var held))
            {
                return held;
            }

            var folders = new List<string>();
            var last = 0;

            for (var from = Path.GetDirectoryName(Path.GetFullPath(root)); from is not null; from = Path.GetDirectoryName(from))
            {
                Work.Step();
                folders.Add(from);
                var git = Path.Combine(from, ".git");
                last = fileSystem.IsDirectoryOrRaise(git) || fileSystem.IsFileOrRaise(git) ? folders.Count : last;
            }

            return _above[root] = folders[..last];
        }
    }

    private readonly Dictionary<string, IReadOnlyList<string>> _above = new(StringComparer.Ordinal);

    /// <summary>The compiler the package at <paramref name="package"/>, said as <paramref name="said"/>, is.</summary>
    private TypeScriptFound Read(string package, string said)
    {
        string? version;
        string real;

        try
        {
            // The package manager may keep the package elsewhere and link it here: Node looks for what it needs from where it stands.
            real = fileSystem.ResolveLinks(package);
            using var stream = fileSystem.OpenRead(Path.Combine(real, "package.json"));
            var manifest = JsonDepth.ParseDocument(stream);
            version = manifest.RootElement is { ValueKind: JsonValueKind.Object } held && held.TryGetProperty("version", out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
        }
        catch (Exception ex) when (ex is JsonException || KnownCauses.FileFailure(ex))
        {
            return new(null, $"the TypeScript at '{said}' does not read: {ex.Message.TrimEnd('.')} - {Installing}");
        }

        if (version is null || !int.TryParse(version.AsSpan(0, Math.Max(0, version.IndexOf('.'))), NumberStyles.None, CultureInfo.InvariantCulture, out var major))
        {
            return new(null, $"the TypeScript at '{said}' says no version of its own - {Installing}");
        }

        if (major < Oldest)
        {
            return new(null, $"the TypeScript {version} at '{said}' is older than {Oldest}, the least that is asked - {Installing}");
        }

        if (major >= Native)
        {
            return Program(real) is { } program
                ? new(new(version, real, program), null)
                : new(null, $"the TypeScript {version} at '{said}' has no compiler for this system: its package '{Platform}' is not installed - install the project's packages on this system, its optional ones among them");
        }

        return fileSystem.IsFileOrRaise(Path.Combine(real, "lib", "tsserver.js"))
            ? new(new(version, real, null), null)
            : new(null, $"the TypeScript {version} at '{said}' holds no 'lib/tsserver.js', the server that is asked - {Installing}");
    }

    /// <summary>The package of the compiler for this system, as TypeScript names it (its <c>lib/getExePath.js</c>): by Node's names of the system and the processor.</summary>
    private string Platform { get; } = "@typescript/typescript-"
        + system switch { PlatformId.Windows => "win32", PlatformId.MacOs => "darwin", _ => "linux" }
        + "-"
        + processor switch { PlatformNames.X64 => "x64", "x86" => "ia32", "loongarch64" => "loong64", "ppc64le" => "ppc64", _ => processor };

    /// <summary>The compiler's program for this system, looked for from <paramref name="package"/> up as Node does; null where none stands there.</summary>
    private string? Program(string package)
    {
        for (var from = package; from is not null; from = Path.GetDirectoryName(from))
        {
            Work.Step();
            var program = Path.Combine(from, "node_modules", Platform.Replace('/', Path.DirectorySeparatorChar), "lib", system == PlatformId.Windows ? "tsc.exe" : "tsc");

            if (fileSystem.IsFileOrRaise(program))
            {
                return program;
            }
        }

        return null;
    }
}
