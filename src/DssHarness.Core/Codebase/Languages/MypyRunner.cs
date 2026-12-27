using System.Text;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Processes;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>What mypy answered of one run's files.</summary>
/// <param name="Modules">The files with the names mypy knows them by.</param>
/// <param name="Answers">Its answers; null where the run failed.</param>
/// <param name="Unparsed">Each file it could not parse, with its own words: bound to nothing, and an empty file to whatever names it.</param>
/// <param name="Bytes">Whether a column counts bytes of UTF-8 on every line, as the run was seen to count them; else on lines of ASCII alone, and of any other nothing is told.</param>
/// <param name="Platform">The platform the run looked at the code of, among <see cref="MypyProbe.Platforms"/>; null where it is none of them.</param>
/// <param name="Failed">Why the run answered of no file; null where it did.</param>
/// <param name="PathOf">A file as the run was given it, by the path mypy names it by: from the project's folder, a copy as the file it is of, and any other file full.</param>
internal sealed record MypyRunAnswer(IReadOnlyList<PythonRunModule> Modules, MypyAnswers? Answers, IReadOnlyDictionary<string, string> Unparsed, bool Bytes, string? Platform, string? Failed, Func<string, string> PathOf)
{
    /// <summary>Why mypy began the run from nothing, though the run is one of a project it had read; null where it went by what it kept.</summary>
    public string? Anew { get; init; }
}

/// <summary>What may be otherwise than when mypy last read a project, of which what it keeps is taken out: it takes a file of the same length written in the same second for the one it read.</summary>
/// <param name="Files">The project's files that hold another text, by their paths from its folder.</param>
/// <param name="Modules">The modules of other files that do, by the names mypy knows them by.</param>
/// <param name="Packages">Whether the packages beside mypy may be others: what it keeps of each is taken out, but of its own library.</param>
internal sealed record MypyMoved(IReadOnlySet<string> Files, IReadOnlyList<string> Modules, bool Packages)
{
    /// <summary>Each file the same mypy could not parse that holds the same text, by its path from the project's folder, with its words: read as an empty file from the first run on, so no run is made to find it again.</summary>
    public IReadOnlyDictionary<string, string> Unparsed { get; init; } = new Dictionary<string, string>(StringComparer.Ordinal);
}

/// <summary>
/// Makes one run of mypy over some of a project's files, and again where it stopped at a file it can go on without: one it cannot
/// parse, read as an empty file from then on - the first found, all others Python itself cannot compile are looked for at once
/// (<see cref="PythonCompile"/>) - or one whose name another module has, read from a copy. A cache that holds the answers of more
/// than one version of Python, as one whose environment moved to another does, is taken out and made anew by one run more. Each run
/// made again names a file, or leaves out an option, that none before it did, or is the one over an empty cache; one that names
/// nothing new fails, so the runs end.
/// </summary>
/// <param name="runner">Starts mypy.</param>
/// <param name="fileSystem">Reads its answers and writes what it is handed.</param>
/// <param name="tool">The project's mypy.</param>
internal sealed class MypyRunner(IProcessRunner runner, IFileSystem fileSystem, MypyTool tool)
{
    /// <summary>The run over <paramref name="run"/>'s files.</summary>
    /// <param name="project">The project's folder, full.</param>
    /// <param name="configuration">The file its configuration of mypy is handed it by, full; null where it has none.</param>
    /// <param name="place">The folder of the graph's own what this run is handed is kept in, full, which no child of it writes: this run's alone.</param>
    /// <param name="made">The folder it writes its cache in: this run's alone, and its children's to write.</param>
    /// <param name="run">The run.</param>
    /// <param name="shadows">Each file of the project, by its path from its folder, that another is read in the place of, by that one's full path (<see cref="MypySettings"/>).</param>
    /// <param name="platform">The platform whose code it looks at; null for the one the project's configuration says, else the machine's.</param>
    /// <param name="moved">What may be otherwise than when mypy last read the project. Null where nothing says what its cache is of, and all of that is taken out.</param>
    /// <param name="kept">What this run's records said of a module when they were last read, by its name; null of one not read.</param>
    /// <param name="cancellationToken">Stops it.</param>
    public async Task<MypyRunAnswer> AskAsync(string project, string? configuration, string place, ToolFolder made, PythonRun run, IReadOnlyDictionary<string, string> shadows, string? platform, MypyMoved? moved, Func<string, MypyCheckedModule?> kept, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(project);
        ArgumentException.ThrowIfNullOrEmpty(place);
        ArgumentNullException.ThrowIfNull(made);
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(shadows);

        var (cache, copies, empty, words) = (made.Below("cache"), Path.Combine(place, "copies"), Path.Combine(place, "empty.py"), Path.Combine(place, "arguments"));
        var modules = PythonModules.Of(run).ToList();
        var listed = modules.Select(module => module.Path).ToHashSet(StringComparer.Ordinal);
        var unparsed = Work.Each(moved?.Unparsed ?? new Dictionary<string, string>(StringComparer.Ordinal)).Where(file => listed.Contains(file.Key)).ToDictionary(StringComparer.Ordinal);
        var compiled = false;
        var forms = MypyCommand.Forms.ToList();
        var settings = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["MYPYPATH"] = string.Join(Path.PathSeparator, run.Folders.Where(folder => !folder.Contains(Path.PathSeparator, StringComparison.Ordinal)).Select(folder => Path.Combine(project, folder.Replace('/', Path.DirectorySeparatorChar)))
                .Concat(run.Beyond.Where(folder => !folder.Contains(Path.PathSeparator, StringComparison.Ordinal))).Append(copies)),
            ["MYPY_CACHE_DIR"] = null,
        };

        fileSystem.CreateDirectory(copies);
        await WriteAsync(empty, string.Empty).ConfigureAwait(false);
        await WriteAsync(Path.Combine(copies, $"{MypyProbe.Module}.py"), MypyProbe.Text).ConfigureAwait(false);
        var from = moved is null ? "nothing says what it kept of it" : Versions(cache).Count == 0 ? $"it kept nothing yet of a run {(platform is null ? string.Empty : $"of the code of {platform} ")}over {(run.Folders.Count == 0 ? "its folder alone" : $"the folders {string.Join(", ", run.Folders.Select(name => $"'{name}'"))}")}" : null;
        Forget(cache, moved is null ? null : [.. modules.Where(module => moved.Files.Contains(module.Path)).Select(module => module.Module), .. moved.Modules]);

        if (moved is { Packages: true })
        {
            ForgetPackages(cache);
        }

        var anew = false;

        foreach (var module in modules.Where(module => module.Copied))
        {
            await CopyAsync(module).ConfigureAwait(false);
        }

        while (true)
        {
            Work.Step();

            var arguments = MypyCommand.Arguments(configuration, cache.Path, tool.Reads, platform, [Path.Combine(copies, $"{MypyProbe.Module}.py"), .. modules.Select(module => module.Copied ? CopyOf(module) : module.Path)], forms, [.. unparsed.Keys.Select(file => (file, empty)), .. Work.Each(shadows).Where(file => !unparsed.ContainsKey(file.Key)).Select(file => (file.Key, file.Value))]);
            await WriteAsync(words, string.Join('\n', arguments) + "\n").ConfigureAwait(false);
            var (result, failed) = await PythonChildren.RunAsync(runner, tool.Program, [.. tool.Leading, $"@{words}"], project, settings, cancellationToken).ConfigureAwait(false);

            if (result is null)
            {
                return Failed(failed ?? "mypy did not end");
            }

            if (MypyCommand.Untaken(result.ExitCode, result.StandardError) is { } untaken)
            {
                if (untaken.Contains(MypyCommand.Export, StringComparer.Ordinal))
                {
                    return Failed($"this mypy does not take '{MypyCommand.Export}', by which it says what each reference is bound to");
                }

                if (forms.RemoveAll(form => untaken.Contains(form, StringComparer.Ordinal)) == 0)
                {
                    return Failed($"this mypy does not take {string.Join(", ", untaken.Select(option => $"'{option}'"))}");
                }

                continue;
            }

            switch (MypyCommand.Read(result.ExitCode, result.StandardOutput, result.StandardError))
            {
                case MypyOutcome.Checked:
                    if (Versions(cache).Count > 1 && !anew)
                    {
                        Forget(cache, null);
                        from = "it is checked for another version of Python than what it kept is of";
                        anew = true;
                        break;
                    }

                    var answers = Answers(cache, kept, cancellationToken);
                    var (bytes, looked) = MypyProbe.Read(answers);
                    return new(modules, answers, unparsed, bytes, looked, null, Named) { Anew = from };

                case MypyOutcome.Unparsed({ } file):
                    var broken = Named(file.Path);

                    if (broken.Any(char.IsControl) || !unparsed.TryAdd(broken, Said(file)))
                    {
                        return Failed($"mypy stopped at '{broken}', which it cannot go on without: {file.Said}");
                    }

                    // The first found by this run, every other one is looked for at once.
                    foreach (var other in compiled ? [] : await BrokenAsync().ConfigureAwait(false))
                    {
                        unparsed.TryAdd(other, "Python cannot compile it");
                    }

                    compiled = true;

                    break;

                case MypyOutcome.Named({ } file):
                    var path = Named(file.Path);

                    if (modules.FindIndex(module => module.Path == path && !module.Copied) is not (>= 0 and var at))
                    {
                        return Failed($"mypy stopped at '{path}': {file.Said}");
                    }

                    modules[at] = new(path, $"{PythonModules.Copy}{modules.Count(module => module.Copied) + 1}", Copied: true);
                    await CopyAsync(modules[at]).ConfigureAwait(false);
                    break;

                case MypyOutcome.Failed({ } why):
                    return Failed(why);
            }
        }

        MypyRunAnswer Failed(string why) => new(modules, null, unparsed, false, null, why, Named);

        static string Said(MypyBlocked file) => file.Line > 0 ? $"line {file.Line}: {file.Said}" : file.Said;

        string CopyOf(PythonRunModule module) => Path.Combine(copies, $"{module.Module}.py");

        Task WriteAsync(string path, string text) => fileSystem.WriteAllBytesAtomicAsync(path, Encoding.UTF8.GetBytes(text), cancellationToken);

        // The file's own bytes, whatever they are written in, but for a comment by which mypy says nothing of it.
        async Task CopyAsync(PythonRunModule module)
        {
            var from = shadows.GetValueOrDefault(module.Path) ?? Path.Combine(project, module.Path.Replace('/', Path.DirectorySeparatorChar));
            await fileSystem.WriteAllBytesAtomicAsync(CopyOf(module), await fileSystem.ReadAllBytesAsync(from, cancellationToken).ConfigureAwait(false), cancellationToken).ConfigureAwait(false);
        }

        // A file as the run was given it, however mypy writes its path: from the project's folder, or a copy's own.
        string Named(string said)
        {
            var full = Path.GetFullPath(said, project);
            var relative = PathContainment.Forward(Path.GetRelativePath(project, full));

            return listed.Contains(relative) ? relative
                : modules.Find(module => module.Copied && string.Equals(CopyOf(module), full, StringComparison.Ordinal)) is { } copy ? copy.Path
                : relative.StartsWith("../", StringComparison.Ordinal) ? full : relative;
        }

        async Task<IReadOnlyCollection<string>> BrokenAsync()
        {
            if (tool.Python is not { } python)
            {
                return [];
            }

            var list = Path.Combine(place, "files");
            await WriteAsync(list, string.Join('\n', modules.Select(module => module.Path)) + "\n").ConfigureAwait(false);
            var (result, _) = await PythonChildren.RunAsync(runner, python, PythonCompile.Arguments(made.Below("compiled").Path, list), project, new Dictionary<string, string?>(StringComparer.Ordinal), cancellationToken).ConfigureAwait(false);

            // A pass that could not be made names none: mypy names each itself, one a run.
            return result is null ? [] : [.. PythonCompile.Broken(result.StandardOutput).Where(listed.Contains)];
        }
    }

    /// <summary>The versions of Python the cache <paramref name="cache"/> holds the answers of.</summary>
    private static List<string> Versions(ToolFolder cache) => [.. cache.Folders().Where(name => char.IsAsciiDigit(name[0]))];

    /// <summary>Takes out of the cache <paramref name="cache"/> what mypy keeps of each of <paramref name="modules"/>, which it then reads again; all of it where they are null.</summary>
    private static void Forget(ToolFolder cache, IReadOnlyList<string>? modules)
    {
        if (modules is null)
        {
            cache.Remove();
            return;
        }

        foreach (var (version, module) in Versions(cache).SelectMany(version => modules.Select(module => (version, module))))
        {
            Work.Step();
            var names = module.Split('.');
            var holder = names[..^1].Aggregate(cache.Below(version), (folder, name) => folder.Below(name));
            holder.Remove($"{names[^1]}.meta.json");
            holder.Below(names[^1]).Remove("__init__.meta.json");
        }
    }

    /// <summary>
    /// Takes out of <paramref name="cache"/> what mypy keeps of each package beside it, told by the file the package's own record names: a full path that is not
    /// in mypy's library, of which mypy keeps the version itself. A step a name at the cache's top, one record of each read.
    /// </summary>
    private static void ForgetPackages(ToolFolder cache)
    {
        foreach (var held in Versions(cache).Select(cache.Below))
        {
            foreach (var name in Work.Each(held.Folders()).Where(name => IsPackage(held.Below(name).Read("__init__.meta.json")) || IsPackage(held.Read($"{name}.meta.json"))))
            {
                held.Remove(name);
            }

            foreach (var file in Work.Each(held.Files()).Where(file => file.EndsWith(".meta.json", StringComparison.Ordinal) && IsPackage(held.Read(file))))
            {
                held.Remove(file);
            }
        }

        static bool IsPackage(byte[]? record)
        {
            try
            {
                return record is not null && Json.JsonDepth.ParseDocument(record).RootElement is { ValueKind: System.Text.Json.JsonValueKind.Object } about && about.TryGetProperty("path", out var path) && path.ValueKind == System.Text.Json.JsonValueKind.String
                    && CodeGraphIds.Slashed(path.GetString()!) is var file && Path.IsPathRooted(file) && !file.Contains("/mypy/typeshed/", StringComparison.Ordinal);
            }
            catch (System.Text.Json.JsonException)
            {
                // One mypy cannot read either, which it makes anew.
                return true;
            }
        }
    }

    /// <summary>What the cache <paramref name="cache"/> says for the one Python version it holds the answers of. A look at each of its files, none opened.</summary>
    private static MypyAnswers Answers(ToolFolder cache, Func<string, MypyCheckedModule?> kept, CancellationToken cancellationToken)
    {
        var versions = Versions(cache);

        if (versions is not [var version])
        {
            throw new MypyAnswerException(cache.Path, versions.Count == 0 ? "it holds the answers of no version of Python" : $"it holds the answers of more than one version of Python: {string.Join(", ", versions)}");
        }

        var held = cache.Below(version);

        var standing = held.Standings(name => name.EndsWith(".meta.json", StringComparison.Ordinal) || name.EndsWith(".meta_ex.json", StringComparison.Ordinal), cancellationToken);

        return new(
            file =>
            {
                var names = file.Split('/');

                // mypy makes names of its own - of a class met by two, "<subclass of ...>" - that no file is of.
                return !Array.TrueForAll(names, HeldDirectory.IsOneName) ? null : names[..^1].Aggregate(held, (folder, name) => folder.Below(name)).Read(names[^1]);
            },
            standing.GetValueOrDefault,
            kept);
    }
}

/// <summary>
/// A file of the graph's own each run of mypy checks beside the project's, whose answers say what no option and no version of mypy
/// is known to: in what its columns count, and which platform's code it looked at, of which it passes by every other's.
/// </summary>
internal static class MypyProbe
{
    /// <summary>The name of its module.</summary>
    public const string Module = "dssharness_probe";

    /// <summary>The platforms a condition on <c>sys.platform</c> tells apart where the harness runs.</summary>
    public static readonly IReadOnlyList<string> Platforms = ["win32", "linux", "darwin"];

    /// <summary>What <c>told</c> is called after on the line of the columns: a character of two bytes and one of four in quotes, a semicolon and a space, so ten bytes.</summary>
    private const string Before = "'\u00e9\U0001d4b3'; ";

    /// <summary>Its text: a line that says what a column counts, then a call for each platform, looked at on it alone.</summary>
    public static string Text { get; } = string.Join('\n', ["import sys", "def told(): pass", $"{Before}told()", .. Platforms.Select((platform, at) => $"{(at == 0 ? "if" : "elif")} sys.platform == '{platform}': told()"), string.Empty]);

    /// <summary>Whether the run counts its columns in bytes, and the platform it looked at the code of; null where that is none of them.</summary>
    /// <param name="answers">The run's answers.</param>
    /// <exception cref="MypyAnswerException">It answered nothing of the file.</exception>
    public static (bool Bytes, string? Platform) Read(MypyAnswers answers)
    {
        ArgumentNullException.ThrowIfNull(answers);

        var told = (answers.ReferencesOf(Module) ?? throw new MypyAnswerException(Module, "mypy checked no such module")).Where(reference => reference.Target == $"{Module}.told").ToList();

        return told.Find(reference => reference.Line == 3) is { Line: 3 } columns
            ? (columns.Column == System.Text.Encoding.UTF8.GetByteCount(Before), told.Find(reference => reference.Line > 3) is { Line: > 3 } looked ? Platforms[looked.Line - 4] : null)
            : throw new MypyAnswerException(Module, "it says nothing of a call it holds");
    }
}
