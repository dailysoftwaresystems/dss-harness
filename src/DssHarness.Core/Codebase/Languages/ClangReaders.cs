using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using DssHarness.Core.Json;
using DssHarness.Core.Processes;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>An installed clang whose library reads C and C++.</summary>
/// <param name="Library">The path of its libclang.</param>
/// <param name="Resources">The folder of its own headers (<c>lib/clang/&lt;version&gt;</c>).</param>
internal sealed record ClangInstall(string Library, string Resources)
{
    /// <summary>The system's headers installed beside it, where a compiler of its is told them by what starts it and a library by nobody: macOS's SDK; null where it finds them itself.</summary>
    public string? Sdk { get; init; }

    /// <summary>
    /// The clang installed whole with the library, in the folder of programs beside it: what makes the file of a C++20 module, which the library has no call for. Never one a project or the PATH names; of another build than the library, the library refuses
    /// what it made, and says so.
    /// </summary>
    public string Program => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Library)!, "..", "bin", OperatingSystem.IsWindows() ? "clang.exe" : "clang"));
}

/// <summary>What a reading of files came to.</summary>
/// <param name="Clang">The clang that read them, as it says itself; null where none loaded.</param>
/// <param name="Problem">Why nothing was read; null where the library loaded.</param>
internal sealed record ClangReadings(string? Clang, string? Problem);

/// <summary>
/// Reads C and C++ files through libclang in children of the tool itself (<see cref="ClangReadExec"/>), each reading many. A child
/// that dies takes the one file it was reading with it: that file is left out, named with how the child ended, and another
/// child goes on with the rest - so a file is asked for once, whatever it does to clang, and the work is one reading a file.
/// Each answer is handed on as it comes and kept by none here, so no more are held at once than there are children.
/// What a child answers is held to its form (<see cref="ClangUnit.Read"/>), as it comes from a process that read an agent's code.
/// </summary>
/// <param name="runner">Starts the children.</param>
/// <param name="self">This tool's program, and what it is given before its own command line.</param>
/// <param name="own">The names of the tool's environment; the process's own where none are given.</param>
internal sealed class ClangReaders(IProcessRunner runner, (string Program, IReadOnlyList<string> Prefix) self, IEnumerable<string>? own = null)
{
    /// <summary>
    /// The variables whose value clang takes for options of its own, or for places to look for headers in, beside those it is given: a
    /// child has none of them, so what reads a file is what the let-through list let through (<see cref="ClangOptions"/>) and what the
    /// build says, whatever environment the tool was started in.
    /// </summary>
    internal static readonly IReadOnlyList<string> Options =
    [
        "CL", "_CL_", "CCC_OVERRIDE_OPTIONS", "CCC_ADD_ARGS", "CLANG_CONFIG_FILE_SYSTEM_DIR", "CLANG_CONFIG_FILE_USER_DIR",
        "CPATH", "C_INCLUDE_PATH", "CPLUS_INCLUDE_PATH", "INCLUDE", "EXTERNAL_INCLUDE", "SDKROOT",
    ];

    /// <summary>Reads <paramref name="questions"/> with <paramref name="clang"/>, by <paramref name="children"/> of them at once.</summary>
    /// <param name="clang">The clang.</param>
    /// <param name="root">The tree's root, whole.</param>
    /// <param name="questions">The files.</param>
    /// <param name="files">The files the graph links, by their paths from the root: what clang says of any other is not told; every file below the root where it is null.</param>
    /// <param name="answered">Told what each file came to as it is known, by its order among the questions: one after another, never two at once.</param>
    /// <param name="children">How many children read at once.</param>
    /// <param name="cancellationToken">Stops them.</param>
    public async Task<ClangReadings> ReadAsync(ClangInstall clang, string root, IReadOnlyList<ClangQuestion> questions, IReadOnlyList<string>? files, Action<int, ClangAnswer> answered, int children, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(clang);
        ArgumentNullException.ThrowIfNull(answered);
        ArgumentNullException.ThrowIfNull(questions);
        ArgumentOutOfRangeException.ThrowIfLessThan(children, 1);

        var state = new State(questions, ClangQuestion.LineOf(files), answered);
        await Task.WhenAll(Enumerable.Range(0, Math.Min(children, questions.Count)).Select(_ => GoOnAsync(clang, root, state, cancellationToken))).ConfigureAwait(false);

        return state.Problem is { } problem && state.Clang is null
            ? new(null, problem)
            : Left(state);
    }

    /// <summary>Why <paramref name="clang"/> is not read with, as a child says it that loads its library in <paramref name="root"/> and is asked for no file; null where it is.</summary>
    public async Task<string?> RefusalAsync(ClangInstall clang, string root, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(clang);

        var lines = new ChildLines();
        lines.End();
        var ready = false;
        var (_, failed) = await RunAsync(clang, root, lines, _ => ready = true, cancellationToken).ConfigureAwait(false);

        return ready ? null : Refused(clang, failed);
    }

    /// <summary>
    /// The words <see cref="MakeAsync"/> has clang's own program read of a file: what a reader is told of the interface <paramref name="question"/> asks for. A module it takes in, at any remove, is a word of its own there, and a system bounds how long a command line is. Each is
    /// written as a shell of Unix reads it in quotes, which the program is told.
    /// </summary>
    internal static string Asked(ClangInstall clang, ClangQuestion question)
        => string.Concat(question.Words(clang.Program, clang.Resources).Skip(1)
            .Select(word => $"\"{word.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal)}\"\n"));

    /// <summary>
    /// Has <paramref name="clang"/>'s own program make the file of the module whose interface <paramref name="question"/> asks for, at <paramref name="made"/>, by the words of the file <paramref name="asked"/> (<see cref="Asked"/>); null where it did, else why not, in its words. It is told what a reader is told of the
    /// file and no word besides but the tool's own, so no option of a build that is not let through reaches it; and it runs as a reader does: with the tool's environment without what clang takes for options, and held as the tree's toolchain is.
    /// </summary>
    public async Task<string?> MakeAsync(ClangInstall clang, ClangQuestion question, string asked, string made, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(clang);
        ArgumentNullException.ThrowIfNull(question);

        // Asked before (ClangModuleFiles), and here, past which nothing keeps such a word from the program.
        if (OfAFile(question) is { } why)
        {
            return why;
        }

        var (result, failed) = await ResolverChildren.RunAsync(
            runner,
            new ProcessRequest
            {
                FileName = clang.Program,
                Arguments = ["--no-default-config", "--rsp-quoting=posix", $"@{asked}", "--precompile", question.File, "-o", made],
                WorkingDirectory = question.Directory,
                Environment = Environment(),
                StandardInput = string.Empty,
                OutputKept = StreamKept.Tail,
                ErrorKept = StreamKept.Tail,
                Contained = true,
            },
            cancellationToken).ConfigureAwait(false);

        return result is { Succeeded: true } ? null : failed ?? "it said nothing";
    }

    /// <summary>
    /// Why clang's own program is not started for what <paramref name="question"/> asks: it holds a word that clang's own program would put the words of a file in place of: one that begins with <c>@</c>, and one whose value does, for the program hands many a value on to its inner step as a word of its own, and
    /// that one reads it so too - the name of the file it compiles among them. The library does neither. Null where it holds none.
    /// </summary>
    internal static string? OfAFile(ClangQuestion question)
        => WordOfAFile(question) is { } word ? $"its compile holds '{word}', which clang's own program would take for a file of more words, whatever those are" : null;

    private static string? WordOfAFile(ClangQuestion question)
        => question.Options.FirstOrDefault(ClangOptions.IsOfAFile)
            ?? (Path.GetFileName(question.File) is { } name && name.StartsWith('@') ? name : null);

    /// <summary>The environment of a child: the tool's own, with no variable clang takes for an option (<see cref="Options"/>).</summary>
    private Dictionary<string, string?> Environment()
    {
        var environment = ResolverChildren.Environment(own, new Dictionary<string, string>(StringComparer.Ordinal));

        foreach (var name in Options)
        {
            environment[name] = null;
        }

        return environment;
    }

    /// <summary>What is said of <paramref name="clang"/> where a child ended before it said it loaded it.</summary>
    private static string Refused(ClangInstall clang, string? failed) => $"libclang '{clang.Library}' could not be used: {failed ?? "it said nothing"}";

    /// <summary>Runs one child that loads <paramref name="clang"/> for the tree at <paramref name="root"/>, given <paramref name="lines"/> and each line it answers handed to <paramref name="said"/>.</summary>
    private Task<(ProcessResult? Result, string? Failed)> RunAsync(ClangInstall clang, string root, ChildLines lines, Action<string> said, CancellationToken cancellationToken)
    {
        return ResolverChildren.RunAsync(
            runner,
            new ProcessRequest
            {
                FileName = self.Program,
                Arguments = [.. self.Prefix, .. ClangReadExec.Words(clang, root)],
                WorkingDirectory = root,
                Environment = Environment(),
                StandardInput = string.Empty,
                HoldStandardInputOpen = true,
                StandardInputLines = lines,
                OutputKept = StreamKept.TailOfWholeLines,
                ErrorKept = StreamKept.Tail,
                Contained = true,
                OnOutputLine = said,
            },
            cancellationToken);
    }

    /// <summary>What they came to, each file no child was left to read told so.</summary>
    private static ClangReadings Left(State state)
    {
        while (state.Waiting.TryDequeue(out var at))
        {
            state.Answer(at, new(null, state.Problem ?? "clang never read it") { Failure = ClangFailure.Unanswered });
        }

        return new(state.Clang, null);
    }

    /// <summary>Has one child after another read, each from where the one before it died, until no file is left.</summary>
    private async Task GoOnAsync(ClangInstall clang, string root, State state, CancellationToken cancellationToken)
    {
        while (state.Problem is null && !state.Waiting.IsEmpty)
        {
            var lines = new ChildLines();
            var ready = false;
            int? reading = null;

            void Next()
            {
                if (state.Waiting.TryDequeue(out var at))
                {
                    reading = at;
                    lines.Write(state.Questions[at].Line());
                }
                else
                {
                    reading = null;
                    lines.End();
                }
            }

            var (result, failed) = await RunAsync(
                clang,
                root,
                lines,
                line =>
                {
                    if (!ready)
                    {
                        ready = true;
                        state.Loaded(Version(line));
                        lines.Write(state.Files);
                    }
                    else if (reading is { } at)
                    {
                        var (answer, ends) = Answer(line);
                        reading = null;
                        state.Answer(at, answer);

                        if (ends)
                        {
                            lines.End();
                            return;
                        }
                    }
                    else
                    {
                        return;
                    }

                    Next();
                },
                cancellationToken).ConfigureAwait(false);

            if (!ready)
            {
                state.Problem = Refused(clang, failed);
                return;
            }

            // It ended with a file in its hand: that file ended it, or its answer to it was never whole.
            if (reading is { } last)
            {
                state.Answer(last, new(null, string.Create(CultureInfo.InvariantCulture, $"clang ended reading it (exit code {result?.ExitCode})")) { Failure = ClangFailure.Unanswered });
            }
        }
    }

    /// <summary>The clang a child says it loaded.</summary>
    private static string Version(string line) => Document(line, answer => answer.GetProperty("clang").GetString()) ?? "a clang that says no version";

    /// <summary>What a child answered of a file, and whether it ends with that answer.</summary>
    private static (ClangAnswer Answer, bool Ends) Answer(string line)
    {
        var ends = false;
        var answered = Document(
            line,
            answer =>
            {
                if (answer.TryGetProperty("problem", out var problem))
                {
                    ends = answer.GetProperty("ends").GetBoolean();
                    var refused = new ClangAnswer(null, problem.GetString() ?? "clang said nothing of it")
                    {
                        Failure = answer.GetProperty("failure").GetInt32() is var failure and >= 0 and <= (int)ClangFailure.Unanswered ? (ClangFailure)failure : throw new FormatException(),
                        Read = ClangUnit.TextsOf(answer, "files"),
                        Trees = ClangUnit.TextsOf(answer, "trees"),
                        Held = ClangUnit.TextsOf(answer, "contents"),
                        Missing = ClangUnit.TextsOf(answer, "missing"),
                    };

                    return refused.Trees.Count == refused.Read.Count && refused.Held.Count == refused.Read.Count ? Asking(refused) : null;
                }

                return ClangUnit.Read(answer) is { } unit ? Asking(new ClangAnswer(unit, null)) : null;

                ClangAnswer Asking(ClangAnswer of) => of with { Asked = ClangUnit.TextsOf(answer, "asked"), AskedOutside = ClangUnit.TextsOf(answer, "askedOutside"), Sought = Of("sought"), Links = Of("through") };

                Dictionary<string, string> Of(string name) => ClangUnit.TextsOf(answer, name).Zip(ClangUnit.TextsOf(answer, $"{name}Of")).ToDictionary(at => at.First, at => at.Second, StringComparer.Ordinal);
            });

        return (answered ?? new ClangAnswer(null, "what clang's reader answered of it does not read") { Failure = ClangFailure.Unanswered }, ends);
    }

    private static T? Document<T>(string line, Func<JsonPart, T?> read)
        where T : class
    {
        try
        {
            var document = JsonDepth.ParseDocument(line);
            return document.RootElement.ValueKind == JsonValueKind.Object ? read(document.RootElement) : null;
        }
        catch (Exception ex) when (ex is JsonException or FormatException or InvalidOperationException or KeyNotFoundException)
        {
            return null;
        }
    }

    /// <summary>What the children share: the files not asked for yet, and who is told what each came to.</summary>
    private sealed class State(IReadOnlyList<ClangQuestion> questions, string files, Action<int, ClangAnswer> answered)
    {
        private string? _clang;

        internal IReadOnlyList<ClangQuestion> Questions { get; } = questions;

        internal ConcurrentQueue<int> Waiting { get; } = new(Enumerable.Range(0, questions.Count));

        /// <summary>The line that says which files the graph links.</summary>
        internal string Files { get; } = files;

        internal string? Clang => _clang;

        internal string? Problem { get; set; }

        /// <summary>Tells what the file asked <paramref name="at"/> came to.</summary>
        internal void Answer(int at, ClangAnswer answer)
        {
            lock (_told)
            {
                answered(at, answer);
            }
        }

        private readonly Lock _told = new();

        internal void Loaded(string clang) => Interlocked.CompareExchange(ref _clang, clang, null);
    }
}
