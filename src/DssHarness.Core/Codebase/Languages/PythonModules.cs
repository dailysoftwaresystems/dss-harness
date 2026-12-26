namespace DssHarness.Core.Codebase.Languages;

/// <summary>A file of a run as it is handed to the checker.</summary>
/// <param name="Path">Its path from the project's folder.</param>
/// <param name="Module">The name the checker knows it by, its classes and functions named after it.</param>
/// <param name="Copied">Whether a copy of it stands in for it, under that name.</param>
internal sealed record PythonRunModule(string Path, string Module, bool Copied);

/// <summary>
/// The name each file of a run has as a module, by the folders the run looks modules up in: its path from the nearest of them
/// above it, a dot for each slash. Two files of one name cannot be in one run. The run's plan parts those whose name a file
/// imports (<see cref="PythonRuns"/>); a name nothing imports - a <c>conftest.py</c>'s, a <c>setup.py</c>'s - says nothing, so
/// every file after the first that has it is read from a copy under a name of its own, its text and its lines the same. So is one
/// in a folder no module's name can hold, and one whose path holds a control character, which no list of files can name.
/// </summary>
internal static class PythonModules
{
    /// <summary>What the name of a copy begins with, its number after it.</summary>
    public const string Copy = "dssharness_copy_";

    /// <summary>The files of <paramref name="run"/> with their names, in its order. A step a file and a folder above it.</summary>
    /// <param name="run">The run.</param>
    public static IReadOnlyList<PythonRunModule> Of(PythonRun run)
    {
        ArgumentNullException.ThrowIfNull(run);

        var folders = run.Folders.ToHashSet(StringComparer.Ordinal);
        var prefixes = new Dictionary<string, string?>(StringComparer.Ordinal) { [string.Empty] = string.Empty };
        var held = new HashSet<string>(StringComparer.Ordinal);
        var modules = new List<PythonRunModule>();
        var copies = 0;

        foreach (var file in run.Files)
        {
            Work.Step();

            var slash = file.LastIndexOf('/');
            var stem = file[(slash + 1)..file.LastIndexOf('.')];
            var prefix = PrefixOf(slash < 0 ? string.Empty : file[..slash]);
            var name = prefix is null || file.Any(char.IsControl) || (stem != "__init__" && !IsName(stem)) ? null
                : stem != "__init__" ? prefix.Length == 0 ? stem : $"{prefix}.{stem}"
                : prefix.Length == 0 ? null
                : prefix;

            modules.Add(name is not null && held.Add(name) ? new(file, name, Copied: false) : new(file, $"{Copy}{++copies}", Copied: true));
        }

        return modules;

        // The name a folder gives the modules in it; null where it has none, one of its folders' being no name.
        string? PrefixOf(string folder)
        {
            var open = new Stack<string>();

            while (!prefixes.ContainsKey(folder))
            {
                Work.Step();

                if (folders.Contains(folder))
                {
                    prefixes[folder] = string.Empty;
                    break;
                }

                open.Push(folder);
                folder = folder.LastIndexOf('/') is var at and >= 0 ? folder[..at] : string.Empty;
            }

            var above = prefixes[folder];

            while (open.TryPop(out var below))
            {
                var own = below[(below.LastIndexOf('/') + 1)..];
                prefixes[below] = above = above is null || !IsName(own) ? null : above.Length == 0 ? own : $"{above}.{own}";
            }

            return above;
        }
    }

    /// <summary>Whether <paramref name="text"/> may be a part of a module's name: a letter or an underscore, then those and digits.</summary>
    private static bool IsName(string text)
        => text.Length > 0 && (char.IsLetter(text[0]) || text[0] == '_') && text.All(character => char.IsLetterOrDigit(character) || character == '_');
}
