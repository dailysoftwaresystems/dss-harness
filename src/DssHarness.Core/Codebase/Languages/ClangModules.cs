using DssHarness.Core.FileSystem;
using DssHarness.Core.Results;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>A module a file's text names.</summary>
/// <param name="Name">Its name whole, a part's with its module's (<c>shop.cart:part</c>).</param>
/// <param name="Line">The first line that does.</param>
internal readonly record struct ClangModuleNamed(string Name, int Line);

/// <summary>What the text of a file says of C++20 modules (<see cref="CFamilyReading.ModulesOf"/>).</summary>
/// <param name="Gives">The module it is the interface or a part of; empty of every other file.</param>
/// <param name="Takes">Each it takes in, once.</param>
internal sealed record ClangModuleText(string Gives, IReadOnlyList<ClangModuleNamed> Takes)
{
    /// <summary>What a file that names none says.</summary>
    internal static ClangModuleText None { get; } = new(string.Empty, []);
}

/// <summary>A module a unit takes in, and the unit whose file gives it.</summary>
/// <param name="Named">The module.</param>
/// <param name="Giver">The key of that unit; null where none is told.</param>
/// <param name="Why">Why none is, a clause; null where one is.</param>
internal sealed record ClangModuleTaken(ClangModuleNamed Named, string? Giver, string? Why);

/// <summary>
/// Which unit gives each C++20 module the units of a tree take in, as the build that compiles them would: one of the same build and configuration, of the same target where several do. A module is a unit as any, read of its own files; what it was read of is
/// part of what each that takes it in was, told by its identity (<see cref="Identity"/>) and never listed again - so the work is linear in the units and what each takes in, however deep modules take in each other.
/// </summary>
internal sealed class ClangModules
{
    private readonly Dictionary<string, ClangUnitAsked> _units;
    private readonly Dictionary<string, ClangModuleText> _texts = new(StringComparer.Ordinal);
    private readonly Dictionary<string, IReadOnlyList<ClangModuleTaken>> _takes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _levels = new(StringComparer.Ordinal);
    private readonly Dictionary<(string Scope, string Name), List<string>> _givers = [];
    private readonly Func<ClangUnitAsked, string> _shown;

    /// <param name="units">The units.</param>
    /// <param name="textOf">What the text of a unit's file says of modules.</param>
    /// <param name="shown">A unit's file as a person is told it.</param>
    internal ClangModules(IReadOnlyList<ClangUnitAsked> units, Func<ClangUnitAsked, ClangModuleText> textOf, Func<ClangUnitAsked, string> shown)
    {
        (_units, _shown) = (units.ToDictionary(unit => unit.Key, StringComparer.Ordinal), shown);

        foreach (var unit in units)
        {
            Work.Step();
            var text = _texts[unit.Key] = textOf(unit);

            if (text.Gives.Length > 0)
            {
                foreach (var scope in ScopesOf(unit))
                {
                    (_givers.TryGetValue((scope, text.Gives), out var giving) ? giving : _givers[(scope, text.Gives)] = []).Add(unit.Key);
                }
            }
        }

        foreach (var unit in units.Where(unit => _texts[unit.Key].Takes.Count > 0))
        {
            _takes[unit.Key] = [.. _texts[unit.Key].Takes.Select(named => Taken(unit, named))];
        }

        var order = new List<string>(units.Count);

        foreach (var ring in Rings.From(units.Select(unit => unit.Key), key => [.. TakenBy(key).Select(taken => taken.Giver).OfType<string>()], StringComparer.Ordinal))
        {
            if (ring.Count > 1 || TakenBy(ring[0]).Any(taken => taken.Giver == ring[0]))
            {
                var within = ring.ToHashSet(StringComparer.Ordinal);
                var why = ring.Count == 1 ? $"{Shown(ring[0])} takes itself in" : $"{string.Join(" and ", ring.Select(Shown).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal))} take each other in";

                foreach (var key in ring)
                {
                    _takes[key] = [.. TakenBy(key).Select(taken => taken.Giver is { } giver && within.Contains(giver) ? taken with { Giver = null, Why = why } : taken)];
                }
            }

            foreach (var key in ring)
            {
                Work.Step();
                _levels[key] = 1 + TakenBy(key).Select(taken => taken.Giver is { } giver ? _levels[giver] : -1).DefaultIfEmpty(-1).Max();
                order.Add(key);
            }
        }

        Order = order;
    }

    /// <summary>Each unit, by its key, after every one whose module it takes in.</summary>
    internal IReadOnlyList<string> Order { get; }

    /// <summary>What the unit <paramref name="key"/> takes in.</summary>
    internal IReadOnlyList<ClangModuleTaken> TakenBy(string key) => _takes.GetValueOrDefault(key) ?? [];

    /// <summary>What the text of the unit <paramref name="key"/> says.</summary>
    internal ClangModuleText TextOf(string key) => _texts[key];

    /// <summary>The unit <paramref name="key"/> names.</summary>
    internal ClangUnitAsked UnitOf(string key) => _units[key];

    /// <summary>What names a module as it was read, with all it takes in: empty of one that stands for nothing, or is not known.</summary>
    internal static string Identity(string key, ClangUnitRecord? record) => record is { Stands.Length: > 0 } ? ClangRecords.Digest([key, record.Stands, record.Through]) : string.Empty;

    /// <summary>What the modules the unit <paramref name="key"/> takes in were read of, by what each came to (<paramref name="recordOf"/>), digested; empty where it takes in none, null where one stands for nothing.</summary>
    internal string? Through(string key, Func<string, ClangUnitRecord?> recordOf)
    {
        var taken = TakenBy(key);

        if (taken.Count == 0)
        {
            return string.Empty;
        }

        var read = new List<string>(taken.Count);

        foreach (var one in taken)
        {
            Work.Step();
            var of = one.Giver is { } giver ? Identity(giver, recordOf(giver)) : one.Why!;

            if (of.Length == 0)
            {
                return null;
            }

            read.Add($"{one.Named.Name}\0{of}");
        }

        return ClangRecords.Digest(read);
    }

    /// <summary>The units <paramref name="asked"/>, and each whose module one of them takes in at any remove, so that each comes after what it takes in and those of one step need nothing of each other.</summary>
    internal IEnumerable<(IReadOnlyList<ClangUnitAsked> Asked, IReadOnlyList<string> Needed)> Steps(IReadOnlyList<ClangUnitAsked> asked)
    {
        var needed = new HashSet<string>(StringComparer.Ordinal);
        var left = new Stack<string>(asked.Select(unit => unit.Key));

        while (left.TryPop(out var key))
        {
            foreach (var giver in TakenBy(key).Select(taken => taken.Giver).OfType<string>())
            {
                Work.Step();

                if (needed.Add(giver))
                {
                    left.Push(giver);
                }
            }
        }

        var reading = asked.ToLookup(unit => _levels[unit.Key]);
        var making = needed.Order(StringComparer.Ordinal).ToLookup(key => _levels[key]);
        return reading.Select(step => step.Key).Union(making.Select(step => step.Key)).Order().Select(level => ((IReadOnlyList<ClangUnitAsked>)[.. reading[level]], (IReadOnlyList<string>)[.. making[level]]));
    }

    private ClangModuleTaken Taken(ClangUnitAsked unit, ClangModuleNamed named)
    {
        List<string> givers = [.. ScopesOf(unit).SelectMany(scope => _givers.GetValueOrDefault((scope, named.Name)) ?? []).Distinct(StringComparer.Ordinal)];

        // One interface may be compiled for several targets, each by its own options: of its own target's.
        if (givers.Count > 1 && givers.Where(giver => _units[giver].Targets.Overlaps(unit.Targets)).ToList() is [var own])
        {
            givers = [own];
        }

        return givers.Count switch
        {
            1 => new(named, givers[0], null),
            0 => new(named, null, "no file its build compiles gives it"),
            _ => new(named, null, givers.Select(Shown).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList() is { Count: > 1 } files
                ? $"{string.Join(" and ", files)} both give it" : $"its build compiles {Shown(givers[0])} in several ways, and which of them it takes is not told"),
        };
    }

    private string Shown(string key) => $"'{_shown(_units[key])}'";

    /// <summary>The build and configuration of each target <paramref name="unit"/> is compiled for: a list of compiles names a build alone.</summary>
    private static IEnumerable<string> ScopesOf(ClangUnitAsked unit)
        => unit.Targets.Select(target => target.LastIndexOf('\0') is > 0 and var end ? target[..end] : target).Distinct(StringComparer.Ordinal);
}

/// <summary>
/// The file made of each C++20 module clang takes in, by the clang whose library reads the tree (<see cref="ClangReaders.MakeAsync"/>): one for each interface as one set of options compiles it, named by all it was made of, so it is made once however
/// many take it in and again only where one of those moved. What clang writes is written where every child of a tree's toolchain writes and taken from there into a folder no child writes. It asks the machine for one of its process slots as it makes the
/// first and gives it back as it is let go of, whichever way that is; it waits for none, for whoever holds one may wait for the graph this is made for.
/// </summary>
/// <param name="readers">Runs clang.</param>
/// <param name="files">Keeps the files.</param>
/// <param name="clang">The clang.</param>
/// <param name="root">The tree's root.</param>
/// <param name="folder">Where the files are kept.</param>
/// <param name="modules">Which unit gives which module.</param>
/// <param name="heavy">Asks for the slot, and says what a person waits for.</param>
internal sealed class ClangModuleFiles(ClangReaders readers, IFileSystem files, ClangInstall clang, string root, string folder, ClangModules modules, CodeGraphHeavyWork heavy) : IDisposable
{
    /// <summary>What each kept file's name ends with.</summary>
    private const string Ending = ".pcm";

    /// <summary>The file of each module, by its unit's key; or why there is none.</summary>
    private readonly Dictionary<string, (string? File, string? Why)> _made = new(StringComparer.Ordinal);

    /// <summary>Those clang's program made no file of, by their units' keys: it may the next time, though nothing of the tree moved, so nothing is kept as read by that.</summary>
    private readonly HashSet<string> _failed = new(StringComparer.Ordinal);

    private readonly long _began = TimeProvider.System.GetTimestamp();
    private IDisposable? _slot;
    private bool _asked;
    private string? _without;
    private string? _refused;
    private int _count;

    /// <summary>Where the files another holds are found first, each copied before it is read, as that one may take it out; null where this folder is the only place.</summary>
    internal string? Elsewhere { get; init; }

    /// <summary>What an interface is asked by where a file is made of it, in place of what its reader is.</summary>
    internal Func<ClangQuestion, ClangUnitRecord, (ClangQuestion Question, string? Why)> Making { get; init; } = (question, _) => (question, null);

    /// <summary>Told of each module made, by its name.</summary>
    internal Action<string, string, long> Touching { get; init; } = (_, _, _) => { };

    /// <summary>The question of <paramref name="unit"/> with the file of each module it takes in, at any remove, that there is.</summary>
    internal ClangQuestion Of(ClangUnitAsked unit)
    {
        var taken = new Dictionary<string, string>(StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var left = new Stack<string>([unit.Key]);

        while (left.TryPop(out var key))
        {
            foreach (var one in modules.TakenBy(key))
            {
                Work.Step();

                if (one.Giver is { } giver && seen.Add(giver) && _made.GetValueOrDefault(giver).File is { } file)
                {
                    taken[one.Named.Name] = file;
                    left.Push(giver);
                }
            }
        }

        return unit.Question with
        {
            Modules = taken.Count > 0 ? taken.OrderBy(one => one.Key, StringComparer.Ordinal).ToDictionary(StringComparer.Ordinal) : null,
            GivesModule = !unit.Question.Cl && modules.TextOf(unit.Key).Gives.Length > 0,
        };
    }

    /// <summary>
    /// <paramref name="answer"/> of the unit <paramref name="key"/>, said by which module it takes in was not there and why, where that is what clang refused it for (<see cref="ClangReader.TakesIn"/>); and that cause alone, which is the one of what takes this one in.
    /// </summary>
    internal (ClangAnswer Answer, string? Cause) Said(string key, ClangAnswer answer)
    {
        if (answer.Problem?.EndsWith(ClangReader.TakesIn, StringComparison.Ordinal) != true)
        {
            return (answer, null);
        }

        foreach (var taken in modules.TakenBy(key))
        {
            if ((taken.Why ?? (taken.Giver is { } giver ? _made.GetValueOrDefault(giver).Why : null)) is { } why)
            {
                var cause = why.StartsWith(Lacking, StringComparison.Ordinal) ? why : $"{Lacking}'{taken.Named.Name}' could not be made: {why}";
                return (answer with { Problem = $"{answer.Problem[..^ClangReader.TakesIn.Length]}; {(cause == why ? $"it takes in '{taken.Named.Name}', and " : string.Empty)}{cause}" }, cause);
            }
        }

        // A module it names was made, and clang refuses it, as one made by other options of the language, or by a clang of another build: its own words say so.
        if (modules.TakenBy(key).Count > 0)
        {
            return (answer with { Problem = answer.Problem[..^ClangReader.TakesIn.Length] }, null);
        }

        return (answer with { Problem = answer.Problem + " by words a macro or a header of it writes, or a header as one, and this tool makes none of those" }, null);
    }

    private const string Lacking = "the C++20 module ";

    /// <summary>Makes the file of each of <paramref name="needed"/>, by its unit's key, that is not kept: side by side where the machine gave a slot, or this runs in one; else one after another, which is said.</summary>
    /// <param name="needed">Units that take nothing in of each other, each read, and what they take in made.</param>
    /// <param name="recordOf">What each came to.</param>
    /// <param name="moved">Told of one whose files moved since they were listed: what it was made of is not what it was read of. Answers whether they did.</param>
    /// <param name="cancellationToken">Stops it.</param>
    internal async Task MakeAsync(IReadOnlyList<string> needed, Func<string, ClangUnitRecord> recordOf, Func<string, CancellationToken, Task<bool>> moved, CancellationToken cancellationToken)
    {
        var making = new List<(string Key, ClangQuestion Question, string Kept)>();

        foreach (var key in needed.Where(key => !_made.ContainsKey(key)))
        {
            Work.Step();
            cancellationToken.ThrowIfCancellationRequested();
            var (unit, record) = (modules.UnitOf(key), recordOf(key));
            var identity = ClangModules.Identity(key, record);

            if (WhyNot(unit.Question, record) is { } why)
            {
                _made[key] = (null, why);
                continue;
            }

            var kept = identity.Length > 0 ? Path.Combine(folder, identity + Ending) : string.Empty;

            if (kept.Length > 0 && (files.IsFileOrUnlooked(kept) || Took(identity, kept, cancellationToken)))
            {
                _made[key] = (kept, null);
                continue;
            }

            var (question, unmade) = Making(Of(unit), record);

            if (unmade is null)
            {
                making.Add((key, question, kept));
            }
            else
            {
                _made[key] = (null, unmade);
            }
        }

        if (making.Count == 0)
        {
            return;
        }

        if (!_asked)
        {
            _asked = true;
            (_slot, _without) = await heavy.TakeAsync(root, "the files of C++20 modules", "one of a large library takes hundreds of MB while it is made", cancellationToken).ConfigureAwait(false);
        }

        heavy.Say($"making the files of {Counted(making.Count)} for the graph{(_without is null ? string.Empty : $", one after another, without one of this machine's process slots: {_without}")}");
        files.CreateDirectory(folder);
        var made = new (string? File, string? Why)[making.Count];

        await Parallel.ForEachAsync(
            Enumerable.Range(0, making.Count),
            new ParallelOptions { MaxDegreeOfParallelism = _without is null ? CodebaseGraphService.ReadTogether : 1, CancellationToken = cancellationToken },
            async (at, token) =>
            {
                Work.Step();
                var (key, question, kept) = making[at];
                var name = $"dssharness-module-{Guid.NewGuid():N}";
                using var output = new ToolOutput(files, name + Ending);
                var asked = Path.Combine(GraphToolchain.AskedIn(files), name + ".rsp");

                try
                {
                    files.WriteAtomic(asked, stream => stream.Write(System.Text.Encoding.UTF8.GetBytes(ClangReaders.Asked(clang, question))), token);

                    if (await readers.MakeAsync(clang, question, asked, output.Path, token).ConfigureAwait(false) is { } why)
                    {
                        made[at] = (null, why);
                        return;
                    }
                }
                finally
                {
                    files.DeleteFile(asked);
                }

                var taken = output.Taken();

                if (!files.IsFileOrUnlooked(taken))
                {
                    made[at] = (null, "clang wrote no file of it");
                    return;
                }

                // Made of a file that moved since it was read, it is of this bind alone, and named as nothing kept is.
                var to = kept.Length > 0 && !await moved(key, token).ConfigureAwait(false) ? kept : Path.Combine(folder, $"{Guid.NewGuid():N}{Ending}");
                Copy(taken, to, token);
                made[at] = (to, null);
            }).ConfigureAwait(false);

        foreach (var (at, one) in making.Index())
        {
            _made[one.Key] = made[at];

            if (made[at].File is null)
            {
                _ = _failed.Add(one.Key);
            }

            Touching("module", modules.TextOf(one.Key).Gives, 0);
        }

        _count += making.Count;
    }

    /// <summary>What the module of the unit <paramref name="key"/> came to, for what is kept of who takes it in: null, as of nothing, where its file could not be made this time.</summary>
    internal ClangUnitRecord? Lasting(string key, ClangUnitRecord? record) => _failed.Contains(key) ? null : record;

    /// <summary>What was made and how long that and the reading beside it took, as a sentence with no full stop; null where nothing was.</summary>
    internal string? Told()
        => _count == 0 ? null : $"the files of {Counted(_count)} were made for clang to read what takes them in, {Execution.LedgerReport.SaidDuration(TimeProvider.System.GetElapsedTime(_began))} with the reading of their files";

    /// <summary>Takes out each kept file but those of <paramref name="identities"/>.</summary>
    internal static void Keep(IFileSystem files, string folder, IReadOnlySet<string> identities)
    {
        if (!files.IsDirectoryOrUnlooked(folder))
        {
            return;
        }

        foreach (var file in files.EnumerateFiles(folder, recursive: false).Where(file => !identities.Contains(Path.GetFileNameWithoutExtension(file))).ToList())
        {
            Work.Step();
            files.DeleteFile(file);
        }
    }

    /// <summary>Gives the slot back.</summary>
    public void Dispose()
    {
        _slot?.Dispose();
        _slot = null;
    }

    private static string Counted(int count) => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{count} C++20 module{(count == 1 ? string.Empty : "s")}");

    /// <summary>Why no file is made of the interface <paramref name="question"/> asks for, before clang is asked; null where one is.</summary>
    private string? WhyNot(ClangQuestion question, ClangUnitRecord record)
        => record.Cause ?? record.Problem
            ?? (question.Cl ? "its build is Visual Studio's, whose modules this tool does not make yet"
            : ClangReaders.OfAFile(question) is { } file ? file
            : question.Charset is { } charset ? $"it is compiled as written in '{charset}', and clang's own program reads UTF-8 alone"
            : Refused());

    /// <summary>Why clang's own program is not run: it is not there, or stands where agents write.</summary>
    private string? Refused()
    {
        if (_refused is null)
        {
            if (!files.FileExists(clang.Program))
            {
                _refused = $"'{clang.Program}' is not installed, the program of the clang whose library reads the files";
            }
            else
            {
                using var opened = files.OpenRead(clang.Program);
                _refused = GraphToolchain.KeptOut(files, opened, clang.Program) ?? string.Empty;
            }
        }

        return _refused.Length > 0 ? _refused : null;
    }

    /// <summary>Whether the file <paramref name="identity"/> names was found <see cref="Elsewhere"/>, and is at <paramref name="kept"/> now.</summary>
    private bool Took(string identity, string kept, CancellationToken cancellationToken)
    {
        if (Elsewhere is null || Path.Combine(Elsewhere, identity + Ending) is var there && !files.IsFileOrUnlooked(there))
        {
            return false;
        }

        try
        {
            files.CreateDirectory(folder);
            Copy(there, kept, cancellationToken);
            return true;
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            // Taken out meanwhile by who keeps it: made here.
            return false;
        }
    }

    private void Copy(string from, string to, CancellationToken cancellationToken)
    {
        using var opened = files.OpenRead(from);
        files.WriteAtomic(to, opened.CopyTo, cancellationToken);
    }
}
