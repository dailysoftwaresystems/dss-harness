using DssHarness.Core.FileSystem;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// Whether a class declared outside the repository is unittest's <c>TestCase</c> or built on it, as pyright binds the bases it and
/// each of those name in turn: a library's own test class, which a project's tests are built on, is one by its type and by no name.
/// Each class outside is asked of once.
/// </summary>
/// <param name="server">The project's pyright.</param>
/// <param name="fileSystem">Reads the files the classes stand in.</param>
internal sealed class PyrightTestCases(PyrightServer server, IFileSystem fileSystem)
{
    private readonly PythonExtractor _reader = new();
    private readonly Dictionary<string, (CodeText Text, CodePositions Positions, FileExtract Extract)?> _files = new(StringComparer.Ordinal);
    private readonly Dictionary<(string File, int Line, int Character), IReadOnlyList<(string File, int Line, int Character)>> _bases = [];
    private readonly Dictionary<(string File, int Line, int Character), bool> _known = [];

    /// <summary>Whether the class declared at <paramref name="place"/> is one.</summary>
    public async Task<bool> IsOneAsync((string File, int Line, int Character) place, CancellationToken cancellationToken)
    {
        var from = new Dictionary<(string File, int Line, int Character), (string File, int Line, int Character)?> { [place] = null };
        var pending = new Stack<(string File, int Line, int Character)>([place]);

        while (pending.TryPop(out var at))
        {
            Work.Step();

            if (!_known.TryGetValue(at, out var known) && !_bases.ContainsKey(at))
            {
                _bases[at] = await BasesOfAsync(at, cancellationToken).ConfigureAwait(false);
                known = _known.GetValueOrDefault(at);
            }

            if (known)
            {
                // It, and each the walk came to it by.
                for ((string File, int Line, int Character)? built = at; built is { } one; built = from[one])
                {
                    _known[one] = true;
                }

                return true;
            }

            foreach (var next in _bases.GetValueOrDefault(at) ?? [])
            {
                if (!(_known.TryGetValue(next, out var none) && !none) && from.TryAdd(next, at))
                {
                    pending.Push(next);
                }
            }
        }

        foreach (var none in from.Keys)
        {
            _known[none] = false;
        }

        return false;
    }

    /// <summary>Where the bases of the class at <paramref name="place"/> are declared; none of what is no class, and of <c>TestCase</c> itself, which is known at once.</summary>
    private async Task<IReadOnlyList<(string File, int Line, int Character)>> BasesOfAsync((string File, int Line, int Character) place, CancellationToken cancellationToken)
    {
        if (await FileAsync(place.File, cancellationToken).ConfigureAwait(false) is not var (text, positions, extract)
            || positions.At(place.File, place.Line, place.Character) is not { } at
            || extract.Nodes.FirstOrDefault(node => node.At == at && node.Kind == CodeNodeKinds.Type) is not { } type)
        {
            return [];
        }

        if (PyrightBinder.OutsideOf(place.File, type.Name) == CodeGraphOutside.Of("unittest", MypyBinder.TestCase))
        {
            _known[place] = true;
            return [];
        }

        var asked = Work.Each(extract.References).Where(reference => reference.From == type.Id && reference.At is not null && PyrightBinder.IsBase(reference)).Select(reference => positions.LineOf(place.File, reference.At!.Value)).ToList();
        return asked.Count == 0 ? [] : [.. (await server.DeclaredAsync(place.File, text.Slice(0, text.Length), asked, cancellationToken).ConfigureAwait(false)).SelectMany(found => found).Distinct()];
    }

    private async Task<(CodeText Text, CodePositions Positions, FileExtract Extract)?> FileAsync(string file, CancellationToken cancellationToken)
    {
        if (!_files.TryGetValue(file, out var read))
        {
            if (fileSystem.IsFileOrUnlooked(file))
            {
                var text = await CodeText.OpenAsync(() => fileSystem.OpenRead(file), file, cancellationToken).ConfigureAwait(false);
                read = (text, new CodePositions(_ => text), _reader.Extract(new CodeFileInput(PathContainment.Forward(file), text)));
            }

            _files[file] = read;
        }

        return read;
    }
}
