using DssHarness.Core.FileSystem;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// Tells which calls of a runner's files make tests though no framework names what they call: a value the project makes of a framework's
/// own - <c>const authed = test.extend({ ... })</c> - or a function that calls one, however many files lie between. Each name is followed
/// to where the compiler says it is declared, and on by what it is given there; none by its spelling. A step each declaration and
/// each name of it, however many calls lead there.
/// </summary>
/// <param name="files">The tree's files.</param>
/// <param name="ask">What the compiler answers of the name at a place of a file.</param>
internal sealed class TypeScriptTests(TypeScriptFiles files, Func<TypeScriptFile, long, CancellationToken, Task<IReadOnlyList<TypeScriptPlace>>> ask)
{
    /// <summary>A name followed, or a declaration it led to.</summary>
    /// <param name="Path">The file it stands in.</param>
    /// <param name="At">Where.</param>
    /// <param name="Declared">Whether it is a declaration.</param>
    private readonly record struct Step(string Path, long At, bool Declared);

    /// <summary>What led to each step, and whether the title a call gives is still the test's there: not where a function's code is between.</summary>
    private readonly Dictionary<Step, List<(Step From, bool Keeps)>> _from = [];

    private readonly List<(Step At, JsMade Made)> _found = [];
    private readonly HashSet<Step> _untold = [];

    /// <summary>Each name declared in a package no framework is known by: a library's own, which may be built on one.</summary>
    private readonly HashSet<Step> _library = [];

    /// <summary>What each candidate of <paramref name="paths"/> makes, by its file and where the name it calls stands; none of one that makes no test.</summary>
    /// <param name="paths">The files, each read.</param>
    /// <param name="cancellationToken">Stops the compiler.</param>
    public async Task<ILookup<string, (long At, JsMade Made)>> MadeAsync(IEnumerable<string> paths, CancellationToken cancellationToken)
    {
        var candidates = new List<(Step At, JsCandidate Candidate)>();

        foreach (var path in paths)
        {
            if (await files.ReadAsync(path, cancellationToken).ConfigureAwait(false) is { EndsLinesApart: false } file)
            {
                candidates.AddRange(file.Asked.Candidates.Select(candidate => (new Step(path, candidate.At, false), candidate)));
            }
        }

        for (var wave = candidates.Select(candidate => candidate.At).Where(at => _from.TryAdd(at, [])).ToList(); wave.Count > 0;)
        {
            wave = await FollowAsync(wave, cancellationToken).ConfigureAwait(false);
        }

        var made = Made();
        Lead(candidates.Select(candidate => candidate.At));
        return candidates
            .Select(candidate => (candidate.At, Made: made.GetValueOrDefault(candidate.At) ?? Untold(candidate.At, candidate.Candidate)))
            .Where(candidate => candidate.Made is not null)
            .ToLookup(candidate => candidate.At.Path, candidate => (candidate.At.At, candidate.Made!), StringComparer.Ordinal);
    }

    /// <summary>Each other file whose code was read to tell what the calls of one make, by that one's path, in ordinal order; none of one whose calls lead to no other.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> Through => _through;

    private readonly Dictionary<string, IReadOnlyList<string>> _through = new(StringComparer.Ordinal);

    /// <summary>Tells the files the calls at <paramref name="candidates"/> were followed through: a step each step of each file's.</summary>
    private void Lead(IEnumerable<Step> candidates)
    {
        var onward = _from.SelectMany(to => to.Value.Select(from => (from.From, To: to.Key))).ToLookup(step => step.From, step => step.To);

        foreach (var file in candidates.GroupBy(at => at.Path, StringComparer.Ordinal))
        {
            var (met, open) = (new HashSet<Step>(file), new Queue<Step>(file));

            while (open.TryDequeue(out var at))
            {
                foreach (var to in onward[at])
                {
                    Work.Step();

                    if (met.Add(to))
                    {
                        open.Enqueue(to);
                    }
                }
            }

            if (met.Select(at => at.Path).Where(path => path != file.Key).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList() is { Count: > 0 } through)
            {
                _through[file.Key] = through;
            }
        }
    }

    /// <summary>What a candidate that leads to no framework's word makes, where nothing says it makes no test: one with no title told; null where it makes none.</summary>
    private JsMade? Untold(Step at, JsCandidate candidate)
        => candidate.Own && _untold.Contains(at) ? new JsMade("test", null) { Titled = false }
            : (candidate.Own || candidate.OfWord) && _library.Contains(at) ? new JsMade("test", null) { Titled = false, Library = true }
            : null;

    /// <summary>What each step that leads to a framework's word makes: the nearest one's, where a title is kept all the way before any where it is not.</summary>
    private Dictionary<Step, JsMade> Made()
    {
        var made = new Dictionary<Step, JsMade>();
        var (kept, changed) = (new Queue<(Step, JsMade)>(), new Queue<(Step, JsMade)>());

        // What makes both a group and a test makes a test: its group is around it.
        foreach (var one in _found.OrderBy(one => JsTests.IsGroup(one.Made.Made)))
        {
            (one.Made.Titled ? kept : changed).Enqueue(one);
        }

        while (kept.TryDequeue(out var one) || changed.TryDequeue(out one))
        {
            Work.Step();
            var (at, what) = one;

            if (!made.TryAdd(at, what))
            {
                continue;
            }

            foreach (var (from, keeps) in _from[at])
            {
                Work.Step();
                (keeps && what.Titled ? kept : changed).Enqueue((from, what with { Titled = keeps && what.Titled }));
            }
        }

        return made;
    }

    /// <summary>Follows each of <paramref name="wave"/> one step; answers the steps none met before.</summary>
    private async Task<List<Step>> FollowAsync(List<Step> wave, CancellationToken cancellationToken)
    {
        var next = new List<Step>();
        var asking = new List<(Step At, TypeScriptFile File, JsMade? Word, Task<IReadOnlyList<TypeScriptPlace>> Answer)>();

        foreach (var at in wave)
        {
            Work.Step();

            if (await files.ReadAsync(at.Path, cancellationToken).ConfigureAwait(false) is not { EndsLinesApart: false } file)
            {
                continue;
            }

            if (at.Declared)
            {
                Into(at, file);
            }
            else if (file.Asked.Words.GetValueOrDefault(at.At) is { Sure: true } word)
            {
                _found.Add((at, word));
            }
            else
            {
                asking.Add((at, file, file.Asked.Words.GetValueOrDefault(at.At), ask(file, at.At, cancellationToken)));
            }
        }

        await Task.WhenAll(asking.Select(one => one.Answer)).ConfigureAwait(false);

        foreach (var (at, file, word, answer) in asking)
        {
            var told = false;

            foreach (var place in (await answer.ConfigureAwait(false)).Where(place => files.Stands(place.File)))
            {
                Work.Step();

                if (files.PathOf(place.File) is not { } path)
                {
                    told = true;

                    if (await OutsideAsync(place, cancellationToken).ConfigureAwait(false) is { } framework)
                    {
                        _found.Add((at, framework));
                    }
                    else if (JsTests.Declaring(PathContainment.Forward(place.File)) is null)
                    {
                        _library.Add(at);
                    }
                }
                else if (files.IsLinked(path) && files.IsHere(place.File) && await files.ReadAsync(path, cancellationToken).ConfigureAwait(false) is { EndsLinesApart: false } declaring
                    && declaring.At(place.Line, place.Character) is { } stands && (path != at.Path || stands != at.At))
                {
                    told |= Tells(declaring, stands);
                    Lead(at, new Step(path, stands, true), keeps: true);
                }
            }

            if (told)
            {
                continue;
            }

            // With its types not installed, a framework's word is declared by nothing.
            if (word is not null)
            {
                _found.Add((at, word));
            }
            else
            {
                _untold.Add(at);
            }
        }

        return next;

        void Into(Step at, TypeScriptFile file)
        {
            if (file.Asked.Shapes.Given.TryGetValue(at.At, out var given))
            {
                Lead(at, new Step(at.Path, given, false), keeps: true);
            }
            else if (file.Asked.Shapes.Values.TryGetValue(at.At, out var value) && !value.Function)
            {
                foreach (var name in value.Names)
                {
                    Lead(at, new Step(at.Path, name, false), keeps: true);
                }
            }
            else if ((value is not null ? (value.Start, value.End) : file.Asked.Places.Where(place => place.At == at.At && place.End > place.Start).Select(place => ((long, long)?)(place.Start, place.End)).FirstOrDefault()) is var (start, end))
            {
                foreach (var name in file.CalledIn(start, end))
                {
                    Lead(at, new Step(at.Path, name, false), keeps: false);
                }
            }
        }

        void Lead(Step from, Step to, bool keeps)
        {
            if (!_from.TryGetValue(to, out var held))
            {
                _from[to] = held = [];
                next.Add(to);
            }

            held.Add((from, keeps));
        }
    }

    /// <summary>Whether the file says what the declaration at <paramref name="at"/> of it is; not of a parameter, which its callers give.</summary>
    private static bool Tells(TypeScriptFile file, long at)
        => file.Asked.Shapes.Given.ContainsKey(at) || file.Asked.Shapes.Values.ContainsKey(at) || file.Asked.Places.Any(place => place.At == at);

    /// <summary>What a framework's package declares at <paramref name="place"/>, where it is one's word for what makes tests.</summary>
    private async Task<JsMade?> OutsideAsync(TypeScriptPlace place, CancellationToken cancellationToken)
    {
        if (JsTests.Declaring(PathContainment.Forward(place.File)) is not { } framework)
        {
            return null;
        }

        var line = await files.LineAsync(place.File, place.Line, cancellationToken).ConfigureAwait(false) ?? string.Empty;
        var end = Math.Min(place.Character, line.Length);

        while (end < line.Length && (char.IsLetterOrDigit(line[end]) || line[end] is '_' or '$'))
        {
            end++;
        }

        var word = line[Math.Min(place.Character, line.Length)..end];
        return JsTests.Makes(word) ? new JsMade(word, framework) : null;
    }
}
