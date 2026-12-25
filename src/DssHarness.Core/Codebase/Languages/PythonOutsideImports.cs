namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// What a Python file's imports name of modules by the path Python looks them up by from its roots: the qualified name - <c>msvcrt.getwch</c>,
/// <c>typing_extensions.TypeIs</c> - of what a reference of the file reaches through one, but of a module of the
/// repository's, which its import was linked to. An import by a path from the file names none, nor one that takes every name a module gives.
/// </summary>
internal sealed class PythonOutsideImports
{
    /// <summary>What each prefix an import binds stands for, by it: a module, or one name of a module.</summary>
    private readonly Dictionary<string, string> _prefixes = new(StringComparer.Ordinal);

    /// <summary>What each name an import makes visible by itself is.</summary>
    private readonly Dictionary<string, string> _names = new(StringComparer.Ordinal);

    /// <param name="imports">The file's imports.</param>
    /// <param name="imported">The files of the tree they were linked to, by the line of each.</param>
    public PythonOutsideImports(IEnumerable<ExtractImport> imports, ILookup<int, string> imported)
    {
        foreach (var import in imports)
        {
            Work.Step();

            // Of the places one import may name, the module's own file from a root says its name as Python writes it.
            if (import.Form != CodeImportForms.Rooted || !import.Target.EndsWith(".py", StringComparison.Ordinal) || import.Target.EndsWith("__init__.py", StringComparison.Ordinal))
            {
                continue;
            }

            if (imported[import.Line].Any(path => IsOf(path, import.Target[..^3])))
            {
                continue;
            }

            var module = import.Target[..^3].Replace('/', '.');

            if (import.Prefix is { } prefix)
            {
                _prefixes.TryAdd(prefix, import is { Binds: true, Show: [var only] } ? $"{module}.{only}" : module);
                continue;
            }

            foreach (var name in import.Show ?? [])
            {
                _names.TryAdd(name, $"{module}.{name}");
            }
        }
    }

    /// <summary>Whether the file at <paramref name="path"/> is the module <paramref name="module"/>, a path with no ending, or a package around it: its own path ends with that, or with the beginning of it.</summary>
    private static bool IsOf(string path, string module)
    {
        var file = path.EndsWith("/__init__.py", StringComparison.Ordinal) ? path[..^"/__init__.py".Length] : Path.ChangeExtension(path, null);

        for (var at = 0; at >= 0; at = file.IndexOf('/', at) is var slash and >= 0 ? slash + 1 : -1)
        {
            Work.Step();
            var tail = file[at..];

            if (module.StartsWith(tail, StringComparison.Ordinal) && (module.Length == tail.Length || module[tail.Length] == '/'))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The qualified name of what <paramref name="reference"/> names through an import; null where it names nothing through one.</summary>
    public string? NameOf(ExtractReference reference)
    {
        if (reference.Qualifier is not { } qualifier)
        {
            return _names.GetValueOrDefault(reference.Name) ?? _prefixes.GetValueOrDefault(reference.Name);
        }

        if (qualifier.Name?.Whole() is not { } written)
        {
            return null;
        }

        // The longest beginning of what it is written through that an import binds, at a place of it.
        for (var end = written.Length; end > 0; end = written.LastIndexOf('.', end - 1))
        {
            if ((_prefixes.GetValueOrDefault(written[..end]) ?? _names.GetValueOrDefault(written[..end])) is { } bound)
            {
                return $"{bound}{written[end..]}.{reference.Name}";
            }
        }

        return null;
    }
}
