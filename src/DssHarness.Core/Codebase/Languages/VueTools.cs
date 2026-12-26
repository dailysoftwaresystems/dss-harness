using System.Globalization;
using System.Text.Json;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Json;
using DssHarness.Core.Results;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>Vue's own tools as a project has installed them: what makes the TypeScript of a component that TypeScript checks (<c>@vue/language-core</c>).</summary>
/// <param name="Version">Their version, as their package says it.</param>
/// <param name="Package">Their package's folder, full, with no link in its path.</param>
/// <param name="TypeScript">The folder of the TypeScript they read a script with, full, with no link in its path: one that Node loads, which from version 7 TypeScript's own is not.</param>
/// <param name="TypeScriptVersion">Its version.</param>
internal sealed record VueTools(string Version, string Package, string TypeScript, string TypeScriptVersion);

/// <summary>What a project's Vue tools were found to be: the tools, or none with why.</summary>
/// <param name="Tools">The tools; null where there are none to ask.</param>
/// <param name="Missing">Why there are none, and how the project gets them; null where there are.</param>
internal readonly record struct VueFound(VueTools? Tools, string? Missing);

/// <summary>
/// Finds the Vue tools a project has installed: those its <c>vue-tsc</c>, which checks its components, loads itself, as Node looks for them from where
/// that one stands - another package may bring other ones to the root. A project with none has the package itself in the nearest <c>node_modules</c> from
/// its folder up, or, where a package manager lays there only what the project names, beside the editor's plugin, which brings it. No further up than the project's TypeScript is looked for (<see cref="TypeScriptCompilers.Above"/>).
/// </summary>
/// <param name="fileSystem">Looks at the folders and reads the packages.</param>
/// <param name="compilers">Tells how far up a tree's packages stand.</param>
internal sealed class VueToolsFinder(IFileSystem fileSystem, TypeScriptCompilers compilers)
{
    /// <summary>The package of the tools.</summary>
    internal const string Package = "@vue/language-core";

    /// <summary>The first version whose tools are asked: an earlier one names a file of its types in the project's packages, which only those who call it write.</summary>
    internal static readonly Version Oldest = new(3, 2);

    /// <summary>The TypeScript the tools read a component's script with: the least served, the last whose compiler Node loads.</summary>
    private const int Loaded = TypeScriptCompilers.Oldest;

    /// <summary>How a project gets the tools its components are bound by.</summary>
    internal const string Installing = "install them as the project does, as with 'npm install --save-dev vue-tsc'";

    /// <summary>The command that checks a project's components, by the tools it brings with it.</summary>
    private const string Checking = "vue-tsc";

    /// <summary>The editor's plugin, which brings the tools too.</summary>
    private const string Editing = "@vue/typescript-plugin";

    /// <summary>The Vue tools of the project in <paramref name="folder"/> of the tree at <paramref name="root"/>.</summary>
    /// <param name="root">The tree's root, full.</param>
    /// <param name="folder">The project's folder from the root, with forward separators; empty for the root itself.</param>
    public VueFound Find(string root, string folder)
    {
        ArgumentException.ThrowIfNullOrEmpty(root);
        ArgumentNullException.ThrowIfNull(folder);

        List<string> folders = [.. TypeScriptProjects.UpFrom(folder).Select(from => Path.GetFullPath(Path.Combine(root, from.Replace('/', Path.DirectorySeparatorChar)))), .. compilers.Above(root)];

        // What brings them stands where the package manager keeps it, and they below it, beside it or above.
        string? LoadedBy(string bringing) => Nearest(UpFrom(fileSystem.ResolveLinks(bringing)), Package);

        var checking = Nearest(folders, Checking);
        var package = checking;

        try
        {
            package = checking is null ? Nearest(folders, Package) ?? (Nearest(folders, Editing) is { } editing ? LoadedBy(editing) : null) : LoadedBy(checking);

            if (package is null)
            {
                return new(null, checking is not null ? $"the '{Checking}' at '{checking}' finds no '{Package}', which it loads - {Installing}" : $"no Vue tools are installed for it: no node_modules from '{(folder.Length == 0 ? "." : folder)}' up holds '{Package}', nor a package that brings it - {Installing}");
            }

            var real = fileSystem.ResolveLinks(package);

            if (VersionOf(real) is not { } version || MajorOf(version) is not { } major || MinorOf(version) is not { } minor)
            {
                return new(null, $"the Vue tools at '{package}' say no version of their own - {Installing}");
            }

            if (major < Oldest.Major || (major == Oldest.Major && minor < Oldest.Minor))
            {
                return new(null, $"the Vue tools at '{package}' are {version}, and the graph asks version {Oldest} or later - {Installing}");
            }

            // The project's own first, for its scripts are written for it; else the one the tools stand beside.
            string? standing = null;

            foreach (var typescript in ((string?[])[Nearest(folders, "typescript"), Nearest(UpFrom(real), "typescript")]).OfType<string>())
            {
                var at = fileSystem.ResolveLinks(typescript);

                if (VersionOf(at) is { } held && MajorOf(held) is { } compiler)
                {
                    if (compiler == Loaded)
                    {
                        return new(new VueTools(version, real, at, held), null);
                    }

                    standing ??= held;
                }
            }

            return new(null, standing is null
                ? $"the Vue tools {version} at '{package}' find no TypeScript to read a component's script with - {TypeScriptCompilers.Installing}"
                : $"the Vue tools {version} read a component's script with TypeScript {Loaded}, which {standing} is not - install it as the project's 'typescript', as with 'npm install --save-dev typescript@6'");
        }
        catch (Exception ex) when (ex is JsonException || KnownCauses.FileFailure(ex))
        {
            return new(null, $"the Vue tools at '{package}' do not read: {ex.Message.TrimEnd('.')} - {Installing}");
        }
    }

    /// <summary>The package <paramref name="name"/> in the first <c>node_modules</c> of <paramref name="folders"/> that holds it; null where none does.</summary>
    private string? Nearest(IEnumerable<string> folders, string name)
    {
        foreach (var folder in folders)
        {
            Work.Step();
            var package = Path.GetFullPath(Path.Combine(folder, "node_modules", name));

            if (fileSystem.IsDirectoryOrRaise(package))
            {
                return package;
            }
        }

        return null;
    }

    /// <summary>The folder of <paramref name="package"/> and each above it.</summary>
    private static IEnumerable<string> UpFrom(string package)
    {
        for (var from = package; from is not null; from = Path.GetDirectoryName(from))
        {
            yield return from;
        }
    }

    private string? VersionOf(string package)
    {
        using var stream = fileSystem.OpenRead(Path.Combine(package, "package.json"));
        return JsonDepth.ParseDocument(stream).RootElement is { ValueKind: JsonValueKind.Object } held && held.TryGetProperty("version", out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    }

    private static int? MajorOf(string version)
        => int.TryParse(version.AsSpan(0, Math.Max(0, version.IndexOf('.'))), NumberStyles.None, CultureInfo.InvariantCulture, out var major) ? major : null;

    private static int? MinorOf(string version) => version.Split('.') is [_, var minor, ..] && int.TryParse(minor, NumberStyles.None, CultureInfo.InvariantCulture, out var told) ? told : null;
}
