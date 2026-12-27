using DssHarness.Core.Build;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Json;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// The resolver of C and C++: binds each file of a tree as clang reads it by each way a build of the tree compiles it
/// (<see cref="ClangReaders"/>), a header by every unit that includes it. A name is linked to the body of what clang says it is,
/// in whatever file a unit holds it, to its declarations where none does, and to nothing where clang binds it to nothing. A unit
/// clang finds an error in binds nothing: a file only such units read is bound to nothing with clang's words, and what imports it is
/// what a change of it takes; one others read too is marked bound in part. A unit this machine could not have read - an option not
/// handed on, headers made for another clang, a child that gave no answer - is what its project lacks.
/// </summary>
/// <param name="readers">Has clang read the units.</param>
/// <param name="find">The clang to read with; null where the machine has none.</param>
/// <param name="toolchains">Says how each CMake build compiles its files.</param>
/// <param name="files">Reads the tree's build directories.</param>
/// <param name="system">The system this machine is.</param>
/// <param name="hold">Holds the resolver's place of a tree across the machine's processes (<see cref="Orchestration.OrchestrationStore.HoldGraphResolvedAsync"/>), until it is disposed.</param>
internal sealed class ClangResolver(
    ClangReaders readers,
    Func<CancellationToken, Task<ClangInstall?>> find,
    CMakeToolchainReader toolchains,
    IFileSystem files,
    PlatformId system,
    Func<string, CancellationToken, Task<IDisposable>> hold) : ICodeGraphResolver
{
    /// <summary>What begins the tag of every file it answers; a change of what it makes of clang's answers changes it.</summary>
    internal const string Tag = "clang:13:";

    /// <summary>Why no file of a tree none of whose builds is there is bound, and what to do about it.</summary>
    internal static readonly string NoBuild = $"no build of the tree says how its C and C++ files are compiled: run '{ToolPackage.Command} build --legs <leg>' in it once, naming a leg of its project, whose CMake is {Build.CMakeToolchainReader.Oldest} or later";

    /// <summary>Why a file no compile reads is bound to nothing.</summary>
    internal const string NotCompiled = "no build of the tree compiles it, nor a file that includes it";

    /// <summary>Told each file clang is about to be asked for: what a test counts the work by.</summary>
    internal Action<IEnumerable<string>> Asking { get; init; } = _ => { };

    /// <summary>Told of what is read and written of the units' records (<see cref="ClangRecords.Touching"/>).</summary>
    internal Action<string, string, long> Touching { get; init; } = (_, _, _) => { };

    /// <inheritdoc/>
    public string Language => "cpp";

    /// <inheritdoc/>
    public IReadOnlyList<string> Languages => Bound;

    /// <summary>The languages it binds.</summary>
    internal static IReadOnlyList<string> Bound { get; } = ["cpp", "c"];

    /// <summary>None: a build of the tree configures it, which runs the project's own code and is a leg's to do.</summary>
    public IResolverPreparationEntry? Preparation => null;

    /// <inheritdoc/>
    /// <remarks>
    /// A clang with its library, new enough, where a file is one of C's or C++'s by its name. On Windows Visual Studio's own installer is
    /// asked where its clang is, and a child of the tool loads the library found, reading no file; nothing of the tree is started. That no build is there yet is no lack of the
    /// machine's, and is said by a sync alone.
    /// </remarks>
    public async Task<IReadOnlyList<ExtractLack>> LackingAsync(string root, IReadOnlyList<string> files, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(files);

        if (!files.Any(IsSource))
        {
            return [];
        }

        var why = await find(cancellationToken).ConfigureAwait(false) is { } clang
            ? await readers.RefusalAsync(clang, root, cancellationToken).ConfigureAwait(false)
            : ClangInstalls.Missing(system);

        return why is null ? [] : [new ExtractLack(Language, why)];
    }

    /// <summary>Whether the name of <paramref name="file"/> is one a file of C or C++ has.</summary>
    private static bool IsSource(string file) => Sources.Contains(Path.GetExtension(file));

    // A .def alone may be a linker's, of a tree with no C.
    private static readonly HashSet<string> Sources = CFamilyReading.CppSources.Concat(CFamilyReading.CppHeaders).Except([CFamilyReading.ListEnding]).Append(".c").Append(".h").ToHashSet(StringComparer.OrdinalIgnoreCase);

    /// <inheritdoc/>
    public async Task<CodeGraphJudgement> JudgeAsync(CodeGraphTree tree, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(tree);

        var (clang, units, untold) = await UnitsAsync(tree, cancellationToken).ConfigureAwait(false);
        var records = new ClangRecords(files, tree, Languages) { Touching = Touching };
        var before = records.Kept();
        var standing = Standing(records, units, before);
        var of = OfBefore(tree);
        var programs = new ClangPrograms(toolchains, files, units.ToDictionary(unit => unit.Key, StringComparer.Ordinal));
        var binding = new ClangBinding(records, standing, untold, programs) { Names = (_, _) => [] };
        var configured = Configured(tree.Root);

        return new Judgement(clang, units, untold, records, before, standing, of, programs, configured)
        {
            KeptOfAnother = standing.Count < units.Count || before.Count > units.Count || of is not { } bound || bound.Tree != tree.DigestFor(Languages) || bound.Elsewhere != Named(binding)
                || (bound.Configured != configured && binding.Around.Any()),
        };
    }

    /// <summary>What is kept of each of <paramref name="units"/> all of which stands as it was read, with what it is compiled for now.</summary>
    private static Dictionary<string, ClangUnitRecord> Standing(ClangRecords records, IReadOnlyList<ClangUnitAsked> units, IReadOnlyDictionary<string, ClangUnitRecord?> before)
    {
        var standing = new Dictionary<string, ClangUnitRecord>(StringComparer.Ordinal);

        foreach (var unit in units)
        {
            Work.Step();

            if (before.GetValueOrDefault(unit.Key) is { } record && records.IsStanding(unit, record))
            {
                standing[unit.Key] = record.Targets.SetEquals(unit.Targets) ? record : record with { Targets = unit.Targets };
            }
        }

        return standing;
    }

    /// <inheritdoc/>
    /// <remarks>
    /// Clang is asked of each unit that moved alone, and by the records of those before and after it is told which files may be bound
    /// otherwise: a file is bound again where one of its shares is another, or what it leaves open is, and where it changed itself, and
    /// nothing is read for any other. Every file is bound where nothing kept says what the last sync bound - the first, one after a
    /// sync that stopped, and one a build came or went before that says how files are compiled.
    /// </remarks>
    public async Task<IReadOnlyDictionary<string, CodeGraphBoundFile>> BindAsync(CodeGraphResolveRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var tree = request.Tree;

        // No other process writes the place, nor takes it out, while this bind reads and writes what is kept there; what one wrote
        // since the judgement read it - or had begun to, the tree then said bound by none - is judged by again.
        using var place = await hold(tree.Place, cancellationToken).ConfigureAwait(false);
        var judged = (Judgement)request.Judged;

        if (OfBefore(tree) != judged.Bound || (judged.Bound is null && new ClangRecords(files, tree, Languages).Any()))
        {
            judged = (Judgement)(await request.JudgedAsync(true, cancellationToken).ConfigureAwait(false)).Judged;
        }

        var records = judged.Records;
        var units = new Dictionary<string, ClangUnitRecord>(judged.Standing, StringComparer.Ordinal);
        var read = new ClangShares(request.Held);
        await AskAsync(tree, judged, read, units, [.. judged.Units.Where(unit => !units.ContainsKey(unit.Key))], cancellationToken).ConfigureAwait(false);

        // Until the whole is written, nothing says the tree is bound: whoever stops before leaves the next sync to bind it whole.
        if (units.Any(unit => !ReferenceEquals(judged.Before.GetValueOrDefault(unit.Key), unit.Value)) || judged.Before.Count > units.Count)
        {
            files.DeleteFile(RecordOf(tree));
        }

        var linked = tree.Linked(Languages);
        var bound = new Dictionary<string, CodeGraphBoundFile>(StringComparer.Ordinal);
        var whole = request.Changed is null || judged.Bound is not { } last || tree.SinceDigest is not { } since || last.Tree != since || judged.Before.Values.Contains(null);

        while (true)
        {
            var binding = new ClangBinding(records, units, judged.Untold, judged.Programs) { Names = (path, extract) => NamesOf(tree, path, extract, null) };
            whole |= Named(binding) != judged.Bound?.Elsewhere;
            var moved = whole ? linked
                : binding.Moved(new(records, judged.Before.ToDictionary(unit => unit.Key, unit => unit.Value!, StringComparer.Ordinal), judged.Untold, judged.Programs) { Names = (_, _) => [] })
                    .Concat(judged.Bound?.Configured != judged.Configured ? binding.Around : []).Concat(request.Changed!).Where(linked.Contains).ToHashSet(StringComparer.Ordinal);

            foreach (var path in moved.Order(StringComparer.Ordinal))
            {
                Work.Step();
                cancellationToken.ThrowIfCancellationRequested();

                if (request.Held(path) is not { } extract)
                {
                    continue;
                }

                var file = binding.Of(path, extract);
                var tag = Tag + ClangRecords.Digest(ClangBinding.Said(file));

                if (request.Changed is null || request.Changed.Contains(path) || request.Entries[path].Settings != tag)
                {
                    bound[path] = new(file, tag);
                }
                else
                {
                    _ = bound.Remove(path);
                }
            }

            // What does not read is no more than what was never read: asked again, once each, and what it says bound again.
            if (binding.Unread.Count == 0)
            {
                break;
            }

            await AskAsync(tree, judged, read, units, [.. judged.Units.Where(unit => binding.Unread.Contains(unit.Key))], cancellationToken).ConfigureAwait(false);
        }

        records.Write(units, judged.Before, whole, cancellationToken);
        files.CreateDirectory(tree.Place);
        files.WriteAllTextAtomic(RecordOf(tree), $"{tree.DigestWith(Languages, bound)}\n{Named(new(records, units, judged.Untold, judged.Programs) { Names = (_, _) => [] })}\n{judged.Configured}\n", cancellationToken);
        return bound;
    }

    /// <summary>The names the code of the file at <paramref name="path"/> writes: as it stands in <paramref name="tree"/>, or as <paramref name="text"/> holds it. None of one that is gone since it was read, which the next sync reads again.</summary>
    private IReadOnlyList<ExtractReference> NamesOf(CodeGraphTree tree, string path, FileExtract extract, CodeGraphSideText? text)
    {
        var file = Path.Combine(tree.Root, path);
        var held = text is not null ? text.Read : files.IsFileOrUnlooked(file) ? files.ReadAllText(file) : null;

        if (held is null || tree.Entries.GetValueOrDefault(path)?.Language is not { } language)
        {
            return [];
        }

        using var code = CodeText.Of(held);
        return new CFamilyReading(language, path, code, language == new CppExtractor().Language).Names(extract);
    }

    /// <summary>Has clang read each of <paramref name="asked"/> and puts what each came to in <paramref name="units"/>: what clang answers of one is held no longer than it takes to say it of each file.</summary>
    /// <exception cref="CodeGraphLackingException">Clang could not be used.</exception>
    private async Task AskAsync(CodeGraphTree tree, Judgement judged, ClangShares read, Dictionary<string, ClangUnitRecord> units, IReadOnlyList<ClangUnitAsked> asked, CancellationToken cancellationToken)
    {
        foreach (var unit in asked.Where(unit => unit.Question.Refused is not null))
        {
            units[unit.Key] = judged.Records.Stood(unit, judged.Records.Made(unit, NotLetThrough(unit), null));
        }

        asked = [.. asked.Where(unit => unit.Question.Refused is null)];

        if (asked.Count == 0)
        {
            return;
        }

        var held = new IReadOnlyList<(string, string)>[asked.Count];
        var clang = await ReadAsync(judged.Clang!, tree, tree.Linked(Languages).Order(StringComparer.Ordinal), [.. asked.Select(unit => unit.Question)], (at, answer) =>
        {
            units[asked[at].Key] = judged.Records.Made(asked[at], answer, answer.Unit is { } unit ? read.Of(unit) : null);
            held[at] = ReadOf(answer);
        }, cancellationToken).ConfigureAwait(false);

        var listed = await judged.Records.ReadAsListedAsync(held, cancellationToken).ConfigureAwait(false);

        foreach (var (at, unit) in asked.Index())
        {
            var record = Lacking(judged.Records, units[unit.Key], unit, clang);

            // One that gave no answer may give one the next time, though nothing moved.
            units[unit.Key] = listed[at] && !(record.Problem is not null && record.Failure == ClangFailure.Unanswered) ? judged.Records.Stood(unit, record) : record;
        }
    }

    /// <summary>Each graph file <paramref name="answer"/> was read of, by its path from the root, and what that held.</summary>
    private static IReadOnlyList<(string File, string Content)> ReadOf(ClangAnswer answer)
    {
        var (read, held) = answer.Unit is { } unit ? (unit.Trees, unit.Contents) : (answer.Trees, answer.Held);
        return [.. read.Zip(held).Where(file => file.Second.Length > 0)];
    }

    /// <summary>
    /// <paramref name="record"/>, its problem said with the clang and the file where it is what the project lacks: an <c>#include</c> clang
    /// found nothing for too, for what a build makes is there once it ran, whatever else of the tree bears its name.
    /// </summary>
    private static ClangUnitRecord Lacking(ClangRecords records, ClangUnitRecord record, ClangUnitAsked unit, string? clang)
    {
        var lacks = record.Problem is null ? null : records.Lacks(record);

        return record.Problem is { } problem && (lacks is not null || record.Failure != ClangFailure.Own)
            ? record with
            {
                Failure = lacks is not null ? ClangFailure.Lacking : record.Failure,
                Problem = $"{clang ?? "clang"} could not read '{(record.Main.Length > 0 ? record.Main : unit.Question.File)}' as the build compiles it: {problem}"
                    + (lacks is { } lacked ? $"; {(lacked.Held ? "none of the folders the build names holds it" : "the tree holds no file of that name")}, so where a build makes it, run '{ToolPackage.Command} build --legs <leg>' in it" : string.Empty),
            }
            : record;
    }

    private async Task<string?> ReadAsync(ClangInstall clang, CodeGraphTree tree, IEnumerable<string> linked, IReadOnlyList<ClangQuestion> questions, Action<int, ClangAnswer> answered, CancellationToken cancellationToken)
    {
        Asking(questions.Select(question => question.File));
        var readings = await readers
            .ReadAsync(clang, tree.Root, questions, [.. linked], answered, CodebaseGraphService.ReadTogether, cancellationToken)
            .ConfigureAwait(false);

        return readings.Problem is { } problem ? throw new CodeGraphLackingException(problem) : readings.Clang;
    }

    /// <inheritdoc/>
    /// <remarks>
    /// Each unit that reads a file of the version, or did, is read again by clang with the version's texts in place of what stands,
    /// compiled as the tree's builds compile it, and nothing of it is kept; every other unit answers as it was kept. Answered are the
    /// version's files and each other whose links that moves. One no build
    /// compiles now - a source the change took out - is bound to nothing and says so.
    /// </remarks>
    public async Task<IReadOnlyDictionary<string, FileExtract>> BindVersionAsync(CodeGraphVersion version, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(version);

        var tree = version.Tree;
        var linked = version.Side.Linked(Languages);
        var (clang, units, untold) = await UnitsAsync(tree, cancellationToken).ConfigureAwait(false);
        var programs = new ClangPrograms(toolchains, files, units.ToDictionary(unit => unit.Key, StringComparer.Ordinal));
        var records = new ClangRecords(files, tree, Languages) { Touching = Touching };
        var before = Standing(records, units, records.Kept());
        // What a link of the tree held before is a place, not a text of the language: which file a unit read by it is not known here.
        if (version.Texts.Keys.Order(StringComparer.Ordinal).FirstOrDefault(path => tree.Entries.GetValueOrDefault(path)?.State == CodeFileStates.Link) is { } link)
        {
            throw new CodeGraphLackingException($"clang cannot read the older side of the change: '{link}' is a link, and where it led is not told");
        }

        // One that stands is read as the text given by whichever path clang comes to it, since the system says which file a path is; one that is gone by its path alone, so it is laid at each that leads to it.
        var stands = version.Texts.Keys.Where(path => files.IsFileOrUnlooked(Path.Combine(tree.Root, path))).ToHashSet(StringComparer.Ordinal);
        var texts = version.Texts.Where(text => text.Value.Read is not null && stands.Contains(text.Key)).ToDictionary(text => Path.GetFullPath(Path.Combine(tree.Root, text.Key)), text => text.Value.Read!, StringComparer.Ordinal);
        List<string> gone = [.. version.Texts.Where(text => text.Value.Read is not null && !stands.Contains(text.Key)).Select(text => text.Key).Order(StringComparer.Ordinal)];
        using var older = new ClangTexts(files, path => version.Texts[path].Read!);
        older.Lay(gone.SelectMany(path => records.PathsOf(path).Select(at => KeyValuePair.Create(at, path))), cancellationToken);
        var there = units.Where(unit => records.MainOf(unit).Path is not { } path || !version.Texts.TryGetValue(path, out var text) || text.Read is not null).ToList();
        var after = there.Where(unit => before.ContainsKey(unit.Key)).ToDictionary(unit => unit.Key, unit => before[unit.Key], StringComparer.Ordinal);
        var read = new ClangShares(version.Held);
        var bound = new Dictionary<string, FileExtract>(StringComparer.Ordinal);
        var isMoved = records.MovedBy([.. version.Texts.Keys], version.Texts.Where(text => stands.Contains(text.Key) != (text.Value.Read is not null)).Select(text => text.Key));
        var asked = there.Where(unit => !after.TryGetValue(unit.Key, out var record) || isMoved(record)).ToList();

        while (true)
        {
            foreach (var unit in asked.Where(unit => unit.Question.Refused is not null))
            {
                after[unit.Key] = records.Made(unit, NotLetThrough(unit), null);
            }

            asked = [.. asked.Where(unit => unit.Question.Refused is null)];
            List<ClangUnitAsked> sought = [];

            if (asked.Count > 0)
            {
                var answers = new ClangAnswer[asked.Count];
                var questions = asked.Select(unit => unit.Question with { Options = [.. older.Options, .. unit.Question.Options], Texts = texts, Laid = older.Laid }).ToList();
                var name = await ReadAsync(clang!, tree, linked.Order(StringComparer.Ordinal).Concat(tree.Linked(Languages).Order(StringComparer.Ordinal)).Distinct(StringComparer.Ordinal), questions, (at, answer) => answers[at] = answer, cancellationToken).ConfigureAwait(false);

                // One that names a file that is gone by a link in the tree is read again with it laid there; each time by a path it was not laid at.
                var again = answers.Select(answer => answer.Sought.Keys.Any(at => !older.Laid.ContainsKey(at))).ToList();
                older.Lay(answers.SelectMany(answer => answer.Sought), cancellationToken);

                foreach (var (at, answer) in answers.Index().Where(answer => !again[answer.Index]))
                {
                    after[asked[at].Key] = records.Made(asked[at], answer, answer.Unit is { } unit ? read.Of(unit) : null);
                }

                sought = [.. asked.Where((_, at) => again[at])];
                asked = [.. asked.Where((_, at) => !again[at])];

                foreach (var unit in asked)
                {
                    after[unit.Key] = Lacking(records, after[unit.Key], unit, name);

                    // Clang is given a text in place of a file's, and cannot be told that a file which stands is not there.
                    if (after[unit.Key].Read.FirstOrDefault(path => version.Texts.TryGetValue(path, out var text) && text.Read is null) is { } come)
                    {
                        throw new CodeGraphLackingException($"clang cannot read the older side of the change: '{records.MainOf(unit).Path ?? unit.Question.File}' takes in '{come}' there, a file that side does not have");
                    }
                }
            }

            if (sought.Count > 0)
            {
                asked = sought;
                continue;
            }

            var binding = new ClangBinding(records, after, untold, programs) { Names = (path, extract) => NamesOf(version.Side, path, extract, version.Texts.GetValueOrDefault(path)) };
            var of = new ClangBinding(records, before, untold, programs) { Names = (_, _) => [] };
            var moved = binding.Elsewhere != of.Elsewhere ? linked : binding.Moved(of).Concat(version.Texts.Keys).Where(linked.Contains).ToHashSet(StringComparer.Ordinal);

            foreach (var path in moved.Order(StringComparer.Ordinal))
            {
                Work.Step();
                cancellationToken.ThrowIfCancellationRequested();

                if (version.Held(path) is not { } extract)
                {
                    continue;
                }

                var file = binding.Of(path, extract);

                if (version.Texts.ContainsKey(path) || version.Was?.Invoke(path) is not { } was || !ClangBinding.Said(was).SequenceEqual(ClangBinding.Said(file)))
                {
                    bound[path] = file;
                }
                else
                {
                    _ = bound.Remove(path);
                }
            }

            if (binding.Unread.Count == 0)
            {
                return bound;
            }

            asked = [.. there.Where(unit => binding.Unread.Contains(unit.Key))];
        }
    }

    /// <summary>What a unit whose compile holds a word that is not let through comes to: never read, it stands for nothing but that word.</summary>
    private static ClangAnswer NotLetThrough(ClangUnitAsked unit)
        => new(null, $"'{Path.GetFileName(unit.Question.File)}' is compiled with '{unit.Question.Refused}', which this tool does not know to be safe to hand clang") { Failure = ClangFailure.Lacking };

    /// <summary>Each way a build of <paramref name="tree"/> compiles a file, once, with the clang that is asked; or why none is told.</summary>
    /// <exception cref="CodeGraphLackingException">The machine has no clang with its library, or the one it has stands where agents write.</exception>
    private async Task<(ClangInstall? Clang, IReadOnlyList<ClangUnitAsked> Units, string? Untold)> UnitsAsync(CodeGraphTree tree, CancellationToken cancellationToken)
    {
        if (await find(cancellationToken).ConfigureAwait(false) is not { } clang)
        {
            throw new CodeGraphLackingException(ClangInstalls.Missing(system));
        }

        // Only a child inside the isolation loads it, and one an agent wrote would still answer for their work as it likes.
        using (var library = files.OpenRead(clang.Library))
        {
            if (GraphToolchain.KeptOut(files, library, clang.Library) is { } kept)
            {
                throw new CodeGraphLackingException(kept);
            }
        }

        var asked = $"{Tag}\0{new CppExtractor().Version}\0{new CExtractor().Version}\0{clang.Library}\0{files.StandingOf(clang.Library)}\0{clang.Resources}";
        var units = new Dictionary<string, (ClangQuestion Question, HashSet<string> Targets)>(StringComparer.Ordinal);
        string? untold = null;

        foreach (var (compile, target) in Compiles(tree.Root, why => untold ??= why))
        {
            Work.Step();
            var (question, refused) = compile.Question();

            // Asked as it is, with the word that leaves it unread, so the file says why.
            question ??= new ClangQuestion(compile.File, compile.Directory, compile.Cl, []) { Refused = refused };
            question = question.In(clang.Sdk);
            var key = ClangRecords.Digest([asked, question.Line()]);

            if (!units.TryGetValue(key, out var unit))
            {
                units[key] = unit = (question, new(StringComparer.Ordinal));
            }

            _ = unit.Targets.Add(target);
        }

        return (clang, [.. units.OrderBy(unit => unit.Key, StringComparer.Ordinal).Select(unit => new ClangUnitAsked(unit.Key, unit.Value.Question, unit.Value.Targets))], untold);
    }

    /// <summary>
    /// Each compile of the builds the legs of the tree at <paramref name="root"/> keep (<see cref="VariantKey.BuildRootName"/>), with
    /// the target it is for: by CMake's file API where it answered, else by the list the build wrote of them. The file CMake writes
    /// a precompiled header by is none, whose header each file that uses it reads; the one it writes to compile several sources
    /// together is one as any other, and each of those sources is bound in it.
    /// </summary>
    private IEnumerable<(ClangCompile Compile, string Target)> Compiles(string root, Action<string> untold)
    {
        var builds = Path.Combine(root, VariantKey.BuildRootName);

        if (!files.IsDirectoryOrUnlooked(builds))
        {
            yield break;
        }

        foreach (var build in files.EnumerateDirectories(builds).Order(StringComparer.Ordinal))
        {
            if (files.IsDirectoryOrUnlooked(Path.Combine(build, ".cmake", "api", "v1", "reply")))
            {
                var (compiles, why) = toolchains.Compiles(build, null);

                foreach (var compile in compiles.Where(compile => !IsPrecompiled(compile.File)))
                {
                    yield return (ClangCompile.Of(compile, build), $"{build}\0{compile.Configuration}\0{compile.Target}");
                }

                if (why is null)
                {
                    continue;
                }

                untold(why);
            }

            var list = Path.Combine(build, ClangCompiles.FileName);

            if (files.IsFileOrUnlooked(list))
            {
                var (compiles, why) = ClangCompiles.Read(files.ReadAllText(list), build, system == PlatformId.Windows, path => files.IsFileOrUnlooked(path) ? files.ReadAllText(path) : null);

                if (why is not null)
                {
                    untold($"'{list}' does not say how the files are compiled: {why}");
                }

                foreach (var compile in compiles.Where(compile => !IsPrecompiled(compile.File)))
                {
                    // The list names no target: what one build compiles is taken together.
                    yield return (compile, build);
                }
            }
        }
    }

    /// <summary>Which configure of each build of the tree at <paramref name="root"/> answered last: what each program is made of is what that one says.</summary>
    private string Configured(string root)
        => Path.Combine(root, VariantKey.BuildRootName) is var builds && files.IsDirectoryOrUnlooked(builds)
            ? ClangRecords.Digest(files.EnumerateDirectories(builds).Order(StringComparer.Ordinal).Select(build => $"{build}\0{toolchains.Answered(build)}")) : string.Empty;

    /// <summary>Whether <paramref name="file"/> is what CMake compiles a precompiled header by.</summary>
    private static bool IsPrecompiled(string file) => Path.GetFileNameWithoutExtension(file) == "cmake_pch" && SpeltPath.WindowsForward(file).Contains("/CMakeFiles/", StringComparison.Ordinal);

    /// <summary>The tree the last bind of the tree's place made, what it said of the files no unit reads, and which configures it read the programs of; null where none did, or one stopped.</summary>
    private (string Tree, string Elsewhere, string Configured)? OfBefore(CodeGraphTree tree)
        => files.IsFileOrUnlooked(RecordOf(tree)) && files.ReadAllText(RecordOf(tree)).Split('\n') is [var digest, var elsewhere, var configured, ..] ? (digest, elsewhere, configured) : null;

    private static string RecordOf(CodeGraphTree tree) => Path.Combine(tree.Place, "bound");

    private static string Named(ClangBinding binding) => ClangRecords.Digest([binding.Elsewhere]);

    /// <summary>What a judgement read, which its bind takes.</summary>
    private sealed class Judgement(
        ClangInstall? clang, IReadOnlyList<ClangUnitAsked> units, string? untold, ClangRecords records, IReadOnlyDictionary<string, ClangUnitRecord?> before, IReadOnlyDictionary<string, ClangUnitRecord> standing, (string Tree, string Elsewhere, string Configured)? bound,
        ClangPrograms programs, string configured)
        : CodeGraphJudgement([])
    {
        internal ClangInstall? Clang { get; } = clang;

        internal IReadOnlyList<ClangUnitAsked> Units { get; } = units;

        internal string? Untold { get; } = untold;

        internal ClangRecords Records { get; } = records;

        /// <summary>Each record kept, by its unit's key; null for one that does not read.</summary>
        internal IReadOnlyDictionary<string, ClangUnitRecord?> Before { get; } = before;

        /// <summary>Those of the units there are whose files all stand.</summary>
        internal IReadOnlyDictionary<string, ClangUnitRecord> Standing { get; } = standing;

        internal (string Tree, string Elsewhere, string Configured)? Bound { get; } = bound;

        internal ClangPrograms Programs { get; } = programs;

        internal string Configured { get; } = configured;
    }
}
