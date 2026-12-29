using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;

namespace DssHarness.Core.Build;

/// <summary>What a compiler links by itself, as CMake found it: where it looks for a library, and which it links unasked, by the names it says them by.</summary>
/// <param name="Directories">Each directory it looks in.</param>
/// <param name="Own">Each library it, or CMake for it, links in every program.</param>
public sealed record CompilersLibraries(IReadOnlyList<string> Directories, IReadOnlyList<string> Own);

/// <summary>
/// The files of the libraries a link's command names with no place - <c>-lcalls</c>, <c>calls.lib</c> - which ninja's manifest holds none of: looked for as a linker looks, in the directories the command
/// names, then those its compiler looks in, and in the first that holds one.
/// </summary>
/// <param name="files">Looks for them.</param>
/// <param name="system">The system the command runs on.</param>
/// <param name="build">The build directory the command runs in.</param>
/// <param name="compiler">What the compiler links by itself.</param>
internal sealed class NamedLibraries(IFileSystem files, PlatformId system, string build, CompilersLibraries compiler)
{
    private readonly HashSet<string> _own = [.. compiler.Own.Select(NameOf).OfType<string>().Concat(compiler.Own)];
    private readonly Dictionary<(string Name, string In), IReadOnlyList<string>> _found = [];

    /// <summary>Each file <paramref name="command"/> may link by such a name, and whether that is one its compiler links by itself; null where the file of one that is not cannot be found.</summary>
    /// <param name="command">The link's command.</param>
    internal IReadOnlyList<(string File, bool Own)>? Of(string command)
    {
        var words = WordsOf(command, system);
        List<string> given = [.. words.Select(DirectoryOf).OfType<string>().Select(directory => SpeltPath.Whole(directory, build)).OfType<string>()];
        var held = new List<(string, bool)>();

        foreach (var name in words.Select(NameOf).OfType<string>().Distinct(StringComparer.Ordinal))
        {
            var isOwn = _own.Contains(name);
            var found = given.Prepend(build).Concat(compiler.Directories).Select(directory => In(name, directory)).FirstOrDefault(found => found.Count > 0);

            if (found is null && !isOwn)
            {
                return null;
            }

            held.AddRange((found ?? []).Select(file => (file, isOwn)));
        }

        return held;
    }

    /// <summary>The words of a step's command, those a shell's one word holds - on Windows all of it is <c>cmd</c>'s - and those a compiler hands its linker each by itself.</summary>
    internal static IReadOnlyList<string> WordsOf(string command, PlatformId system)
    {
        return [.. Split(command).SelectMany(word => word.Any(char.IsWhiteSpace) ? (IEnumerable<string>)[word, .. Split(word)] : [word]).SelectMany(word => word.StartsWith("-Wl,", StringComparison.Ordinal) ? word[4..].Split(',') : [word])];

        IEnumerable<string> Split(string text) => Work.Each(system == PlatformId.Windows ? NinjaRebuildGraph.CommandLineArguments(text) : IncludeSearch.ShellWords(text));
    }

    /// <summary>What a word names a library by, with no place: <c>calls</c>, or a whole name; null for any other word.</summary>
    private static string? NameOf(string word)
        => word.StartsWith("-l", StringComparison.Ordinal) && word.Length > 2 && word != "-link" ? word[2..]
            : word.EndsWith(".lib", StringComparison.OrdinalIgnoreCase) && word.IndexOfAny(['/', '\\', ':', '=']) < 0 ? ":" + word
            : null;

    private static string? DirectoryOf(string word)
        => word.StartsWith("-L", StringComparison.Ordinal) && word.Length > 2 ? word[2..]
            : word.Length > 9 && word[0] is '/' or '-' && word[1..].StartsWith("LIBPATH:", StringComparison.OrdinalIgnoreCase) ? word[9..]
            : null;

    private IReadOnlyList<string> In(string name, string directory)
    {
        if (!_found.TryGetValue((name, directory), out var found))
        {
            string[] names = name[0] == ':' ? [name[1..]]
                : [$"lib{name}.so", $"lib{name}.a", $"lib{name}.dll.a", $"lib{name}.dylib", $"lib{name}.tbd", $"{name}.dll.a", $"lib{name}.lib", $"{name}.lib", $"lib{name}.dll", $"{name}.dll"];
            _found[(name, directory)] = found = [.. Work.Each(names).Select(one => Path.Combine(directory, one)).Where(files.IsFileOrUnlooked)];
        }

        return found;
    }
}
