namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// What a change moves of what files show one another (<see cref="ExtractShape"/>): from each name that moved to each made of it, in its file and through the files that give it on, and so to the
/// files whose code takes one - those alone may be bound otherwise. A step each name and each use of one, whatever is asked how often.
/// </summary>
internal sealed class TypeScriptMoves
{
    private readonly Dictionary<string, Dictionary<string, List<(string Path, string? Row)>>> _uses = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<string>> _givenOn = new(StringComparer.Ordinal);
    private readonly Dictionary<string, HashSet<string>> _exports = new(StringComparer.Ordinal);
    private readonly HashSet<(string Path, string Name)> _moved = [];
    private readonly HashSet<string> _whole = new(StringComparer.Ordinal);
    private readonly HashSet<string> _taking = new(StringComparer.Ordinal);
    private readonly Queue<(string Path, string? Name)> _open = new();
    private readonly IReadOnlySet<string> _adding;

    /// <summary>
    /// Whether one that adds to what another file or a package declares moved: what is of that one names neither, as its members are found by the compiler alone, so whatever reaches the change may be.
    /// </summary>
    public bool Added { get; private set; }

    /// <summary>Of <paramref name="files"/>, each that reaches a changed one, with what it showed when it was last bound; null where that is not told, which moves whole.</summary>
    /// <param name="files">The files, by their paths from the root.</param>
    /// <param name="adding">Those of them that add to what others declare (<see cref="TypeScriptImports.AddsToOthers"/>).</param>
    public TypeScriptMoves(IEnumerable<KeyValuePair<string, ExtractShape?>> files, IReadOnlySet<string>? adding = null)
    {
        _adding = adding ?? new HashSet<string>();

        foreach (var (path, shape) in files)
        {
            Work.Step();

            if (shape is null)
            {
                _taking.Add(path);
                Move(path, null);
                continue;
            }

            Hold(path, shape);
        }
    }

    /// <summary>Each file found since the last asking to take a name that moved, in ordinal order.</summary>
    public IReadOnlyList<string> Taking()
    {
        Spread();
        IReadOnlyList<string> taking = [.. _taking.Order(StringComparer.Ordinal)];
        _taking.Clear();
        return taking;
    }

    /// <summary>Has the file at <paramref name="path"/> show <paramref name="now"/> where it showed <paramref name="was"/>; null of either where that is not told, or there is no such file.</summary>
    /// <param name="path">The file's path from the root.</param>
    /// <param name="was">What it showed.</param>
    /// <param name="now">What it shows.</param>
    public void Show(string path, ExtractShape? was, ExtractShape? now)
    {
        if (was?.Rows is not { } before || now?.Rows is not { } after || !(was.Stars ?? []).SequenceEqual(now.Stars ?? [], StringComparer.Ordinal))
        {
            Move(path, null);
        }
        else
        {
            var held = before.ToDictionary(row => row.Name, StringComparer.Ordinal);

            foreach (var row in after)
            {
                Work.Step();

                if (!held.Remove(row.Name, out var stood) || stood.Digest != row.Digest || !stood.Of.SequenceEqual(row.Of, StringComparer.Ordinal))
                {
                    Move(path, row.Name);
                }
            }

            foreach (var gone in held.Keys)
            {
                Move(path, gone);
            }
        }

        if (now is not null)
        {
            Hold(path, now);
        }
    }

    /// <summary>Holds what <paramref name="shape"/> is made of; what was held of the file before stays, as what it was made of may have moved it.</summary>
    private void Hold(string path, ExtractShape shape)
    {
        foreach (var row in shape.Rows ?? [])
        {
            Use(path, row.Name, row.Of);
        }

        Use(path, null, shape.Takes);

        foreach (var star in shape.Stars ?? [])
        {
            (_givenOn.TryGetValue(star, out var by) ? by : _givenOn[star] = []).Add(path);
        }

        _exports[path] = [.. (shape.Rows ?? []).Select(row => row.Name).Where(name => name[0] == '>')];

        if (shape.Rows is null)
        {
            _untold.Add(path);
        }
    }

    /// <summary>The files that say nothing of what they show: each moves whole with any file it takes of.</summary>
    private readonly HashSet<string> _untold = new(StringComparer.Ordinal);

    private void Use(string path, string? row, IReadOnlyList<string> of)
    {
        foreach (var named in of)
        {
            Work.Step();

            // Every file here reaches a changed one, so what may be of any file it reaches may be of that.
            if (named == ExtractShape.Untold)
            {
                Used(path, row);
                continue;
            }

            var (file, name) = ExtractShape.Read(named) is { } other ? (other.Path, ExtractShape.Exported(other.Name)) : (path, named);
            var uses = _uses.TryGetValue(file, out var held) ? held : _uses[file] = new(StringComparer.Ordinal);
            (uses.TryGetValue(name, out var by) ? by : uses[name] = []).Add((path, row));

            if (_whole.Contains(file) || _moved.Contains((file, name)) || (name == ">" && _moved.Any(moved => moved.Path == file)))
            {
                Used(path, row);
            }
        }
    }

    private void Used(string path, string? row)
    {
        if (row is not null)
        {
            Move(path, row);
            return;
        }

        _taking.Add(path);

        if (_untold.Contains(path))
        {
            Move(path, null);
        }
    }

    private void Move(string path, string? name)
    {
        if (name is null ? _whole.Add(path) : !_whole.Contains(path) && _moved.Add((path, name)))
        {
            _open.Enqueue((path, name));
            Added |= _adding.Contains(path);
        }
    }

    private void Spread()
    {
        while (_open.TryDequeue(out var moved))
        {
            Work.Step();
            var (path, name) = moved;
            var uses = _uses.GetValueOrDefault(path);

            // One that gives a value whole gives every name as a member of it.
            if (name is null || name == ExtractShape.Exported(TypeScriptDeclarations.Whole))
            {
                foreach (var (by, row) in (uses?.Values ?? Enumerable.Empty<List<(string, string?)>>()).SelectMany(by => by).ToList())
                {
                    Used(by, row);
                }

                foreach (var on in _givenOn.GetValueOrDefault(path) ?? [])
                {
                    Move(on, null);
                }

                continue;
            }

            foreach (var (by, row) in (uses?.GetValueOrDefault(name) ?? []).ToList())
            {
                Used(by, row);
            }

            if (name[0] != '>')
            {
                continue;
            }

            foreach (var (by, row) in (uses?.GetValueOrDefault(">") ?? []).ToList())
            {
                Used(by, row);
            }

            // A default is given on by no star, and a name the file exports itself hides one given on.
            foreach (var on in name == ExtractShape.Exported("default") ? [] : _givenOn.GetValueOrDefault(path) ?? [])
            {
                if (!_exports.GetValueOrDefault(on, []).Contains(name))
                {
                    Move(on, name);
                }
            }
        }
    }
}
