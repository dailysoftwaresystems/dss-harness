using System.Text;
using System.Text.RegularExpressions;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Output;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;
using DssHarness.Core.Text;
using DssHarness.Core.Waiting;

namespace DssHarness.Core.Build;

/// <summary>One object's dependency record, as <c>ninja -t deps</c> printed it.</summary>
/// <param name="Object">The object, as ninja named it.</param>
/// <param name="Count">How many dependencies its header line counted.</param>
/// <param name="Dependencies">The dependencies listed beneath it, each as ninja spelled it.</param>
internal sealed record DepsRecord(string Object, int Count, List<string> Dependencies)
{
    /// <summary>What its assembler took in that ninja is not told of, whole, as the harness's last build there kept it (<see cref="AssembledObjects"/>): empty where that was nothing, null of an object of no assembler's source, or where nothing says.</summary>
    public IReadOnlyList<string>? TakenIn { get; init; }
}

/// <summary>
/// A build directory's objects as ninja rebuilds them: what each one's compile surely includes,
/// and every file a change to which rebuilds it. Every path is held as the build directory
/// resolves it, and compared as the file system holding the build compares names: a header a
/// unit names in another case is, where that file system finds it by either, the one its
/// precompiled header's object recorded.
/// </summary>
internal sealed class NinjaRebuildGraph(
    string buildDirectory,
    NinjaManifest manifest,
    IReadOnlyDictionary<string, DepsRecord> records,
    IFileSystem fileSystem,
    StringComparer paths)
{
    /// <summary>
    /// A header line of <c>ninja -t deps</c>: the object, then how many dependencies it recorded.
    /// Whether the record is valid or stale is deliberately not read — a valid record of zero
    /// dependencies is exactly the broken state this looks for.
    /// </summary>
    /// <remarks>
    /// Read up to the first <c>: #deps</c>, so an object whose path holds a space is still counted;
    /// a header starts its line, and the dependencies listed beneath it are indented, so none of them
    /// is ever read as an object.
    /// </remarks>
    private static readonly Regex DepsHeader = LinearRegex.Compile(@"^(?<object>\S.*?):\s+#deps\s+(?<count>\d+)\b");

    /// <summary>A backslash ending a line, which joins it to the next before anything else is read.</summary>
    private static readonly Regex Splice = LinearRegex.Compile(@"\\\r?\n");

    /// <summary>A directive line: its name - <c>include</c>, <c>ifdef</c> - and what follows the name.</summary>
    private static readonly Regex Directive = LinearRegex.Compile(@"^\s*#\s*(?<name>\w+)(?<rest>.*)$");

    /// <summary>What a quoted include names: <c>"util.h"</c>.</summary>
    private static readonly Regex QuotedHeader = LinearRegex.Compile(@"^\s*""(?<header>[^""\r\n]+)""");

    /// <summary>A condition asking whether a name is defined: <c>defined(NAME)</c> or <c>defined NAME</c>.</summary>
    private static readonly Regex DefinedCondition = LinearRegex.Compile(@"^defined\s*\(\s*(?<name>\w+)\s*\)$|^defined\s+(?<name>\w+)$");

    /// <summary>A condition that is a decimal number: <c>0</c>, <c>1</c>.</summary>
    private static readonly Regex NumberCondition = LinearRegex.Compile(@"^(?<digits>\d+)[uUlL]*$");

    /// <summary>The name an <c>#ifdef</c> or an <c>#ifndef</c> asks about.</summary>
    private static readonly Regex AskedName = LinearRegex.Compile(@"^\s*(?<name>\w+)");

    /// <summary>The extensions cl compiles as C++ when no <c>/TP</c> or <c>/TC</c> says otherwise.</summary>
    private static readonly HashSet<string> CPlusPlusExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".cpp", ".cxx", ".cc", ".c++", ".cp", ".ixx", ".cppm",
    };

    /// <summary>
    /// Runs <c>ninja -t deps</c> in <paramref name="buildDirectory"/> as the build ran it, and reads every record it
    /// lists.
    /// </summary>
    /// <param name="processRunner">Runs ninja.</param>
    /// <param name="fileSystem">Reads what the directory was configured with, which says its manifest.</param>
    /// <param name="buildDirectory">The build directory, which ninja runs in.</param>
    /// <param name="programDirectories">The directories the build put around its PATH, which ninja is looked up on too.</param>
    /// <param name="program">The ninja the build ran, as its configuration recorded it, or <see langword="null"/> to look one up.</param>
    /// <param name="environment">The environment the build's phases ran in.</param>
    /// <param name="say">
    /// Says, through the output of the caller that owns the operation, what a stop of the program could not reach or end
    /// (<see cref="Processes.UnreachedSaying"/>).
    /// </param>
    /// <param name="told">Told where the wait for ninja stands, every <see cref="Waits.SaidEvery"/> it lasts; nothing where null.</param>
    /// <param name="clock">Times the wait: ninja is waited for to its end, however long it takes.</param>
    /// <param name="cancellationToken">Stops ninja.</param>
    /// <param name="empty">Whether an empty answer is one, where nothing need have been compiled there yet.</param>
    /// <exception cref="HarnessException">
    /// ninja could not be started, failed, or answered with nothing where <paramref name="empty"/> is false. An empty
    /// answer is then a failure and never a pass - it is indistinguishable from every object having recorded its headers,
    /// and from no object depending on anything.
    /// </exception>
    internal static async Task<IReadOnlyDictionary<string, DepsRecord>> ReadRecordsAsync(
        IProcessRunner processRunner,
        IFileSystem fileSystem,
        string buildDirectory,
        ProgramDirectories programDirectories,
        string? program,
        IReadOnlyDictionary<string, string?>? environment,
        Action<string> say,
        Action<WaitTold>? told,
        TimeProvider clock,
        CancellationToken cancellationToken,
        bool empty = false)
    {
        ArgumentNullException.ThrowIfNull(processRunner);

        ProcessResult result;

        try
        {
            result = await BuildProbes.RunAsync(
                    processRunner,
                    NinjaDependencyCheck.Request(buildDirectory, ["-C", buildDirectory, .. NinjaManifest.Given(fileSystem, buildDirectory), "-t", "deps"], programDirectories, program, environment),
                    $"'ninja -t deps' to list the dependency records of '{buildDirectory}'",
                    "'ninja -t deps'",
                    say,
                    told,
                    clock,
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (ProgramStartException ex)
        {
            // The check could not run, which says nothing about the build it was to read: reported
            // as the check that did not run, never as the build failing, and never as a pass.
            throw new HarnessException(
                HarnessExit.CommandFailed,
                $"'ninja -t deps' could not be started for '{buildDirectory}': {ReportText.Sentence(ex.Message)}",
                ex);
        }


        if (!result.Succeeded)
        {
            throw new HarnessException(
                HarnessExit.CommandFailed,
                $"'ninja -t deps' failed for '{buildDirectory}' (exit {result.ExitCode}).");
        }

        var records = ReadRecords(LineSplitter.LinesOf(result.StandardOutput));

        if (records.Count == 0 && !empty)
        {
            throw new HarnessException(
                HarnessExit.CommandFailed,
                $"'ninja -t deps' listed no objects for '{buildDirectory}'. An empty answer is "
                + "indistinguishable from every object having recorded its headers, so it is never read as one.");
        }

        var assembled = AssembledObjects.In(fileSystem, buildDirectory);

        foreach (var record in assembled.Objects.Count == 0 ? [] : records.Values.ToList())
        {
            if (SpeltPath.Whole(record.Object, buildDirectory) is { } output && assembled.Of(fileSystem, output) is { } kept)
            {
                records[NinjaManifest.Normalize(record.Object)] = record with { TakenIn = [.. kept.TakenIn.Keys] };
            }
        }

        return records;
    }

    /// <summary>
    /// <paramref name="command"/> split into arguments as cl's C runtime splits its command line: at
    /// spaces and tabs outside quotes, a quote only opening or closing quoting - two inside quotes
    /// being one - and a backslash literal except before a quote, where each pair of them is one
    /// backslash and an odd one left over makes the quote literal.
    /// </summary>
    internal static List<string> CommandLineArguments(string command)
    {
        var arguments = new List<string>();
        var argument = new StringBuilder();
        var quoted = false;
        var started = false;

        for (var index = 0; index < command.Length; index++)
        {
            var character = command[index];

            if (character == '\\')
            {
                var backslashes = 0;

                while (index < command.Length && command[index] == '\\')
                {
                    backslashes++;
                    index++;
                }

                if (index < command.Length && command[index] == '"')
                {
                    argument.Append('\\', backslashes / 2);

                    if (backslashes % 2 == 1)
                    {
                        argument.Append('"');
                    }
                    else
                    {
                        index--;
                    }
                }
                else
                {
                    argument.Append('\\', backslashes);
                    index--;
                }

                started = true;
            }
            else if (character == '"')
            {
                if (quoted && index + 1 < command.Length && command[index + 1] == '"')
                {
                    argument.Append('"');
                    index++;
                }
                else
                {
                    quoted = !quoted;
                }

                started = true;
            }
            else if (character is ' ' or '\t' && !quoted)
            {
                if (started)
                {
                    arguments.Add(argument.ToString());
                    argument.Clear();
                    started = false;
                }
            }
            else
            {
                argument.Append(character);
                started = true;
            }
        }

        if (started)
        {
            arguments.Add(argument.ToString());
        }

        return arguments;
    }

    /// <summary>
    /// The language cl compiles <paramref name="source"/> in: C++ under <c>/TP</c> and C under
    /// <c>/TC</c>, the last one given deciding; otherwise C for a <c>.c</c> file and C++ for one with a
    /// C++ extension. Unknown for any other, a resource script's among them.
    /// </summary>
    private static Language LanguageOf(IReadOnlyList<string> arguments, string source)
    {
        if (arguments.LastOrDefault(argument => argument is "/TP" or "-TP" or "/TC" or "-TC") is { } told)
        {
            return told.EndsWith('P') ? Language.CPlusPlus : Language.C;
        }

        var extension = Path.GetExtension(source);

        return string.Equals(extension, ".c", StringComparison.OrdinalIgnoreCase) ? Language.C
            : CPlusPlusExtensions.Contains(extension) ? Language.CPlusPlus
            : Language.Unknown;
    }

    /// <summary>
    /// The headers <paramref name="arguments"/> force-include: <c>/FI</c> or <c>-FI</c>, with its path
    /// joined to it or as the next argument.
    /// </summary>
    private static IEnumerable<string> ForceIncluded(IReadOnlyList<string> arguments)
    {
        for (var index = 0; index < arguments.Count; index++)
        {
            var argument = arguments[index];

            if (argument.Length < 3 || argument[0] is not ('/' or '-') || argument[1] != 'F' || argument[2] != 'I')
            {
                continue;
            }

            if (argument.Length > 3)
            {
                yield return argument[3..];
            }
            else if (index + 1 < arguments.Count)
            {
                yield return arguments[++index];
            }
        }
    }

    /// <summary>
    /// The headers <paramref name="text"/> names by a quoted include that a compile in
    /// <paramref name="language"/> surely compiles: outside every comment, and in no conditional block
    /// that may not be compiled.
    /// </summary>
    private static IEnumerable<string> SurelyCompiledQuotedIncludes(string text, Language language)
    {
        var blocks = new Stack<(Truth Compiled, Truth Taken)>();

        foreach (var line in Uncommented(text).Split('\n'))
        {
            if (Directive.Match(line) is not { Success: true } directive)
            {
                continue;
            }

            var rest = directive.Groups["rest"].Value;

            switch (directive.Groups["name"].Value)
            {
                case "if":
                    Open(Condition(rest, language));
                    break;

                case "ifdef":
                    Open(Defined(AskedName.Match(rest).Groups["name"].Value, language));
                    break;

                case "ifndef":
                    Open(Not(Defined(AskedName.Match(rest).Groups["name"].Value, language)));
                    break;

                case "elif":
                    Otherwise(Condition(rest, language));
                    break;

                case "elifdef":
                    Otherwise(Defined(AskedName.Match(rest).Groups["name"].Value, language));
                    break;

                case "elifndef":
                    Otherwise(Not(Defined(AskedName.Match(rest).Groups["name"].Value, language)));
                    break;

                case "else":
                    Otherwise(Truth.True);
                    break;

                case "endif":
                    blocks.TryPop(out _);
                    break;

                case "include" when blocks.All(block => block.Compiled == Truth.True)
                    && QuotedHeader.Match(rest) is { Success: true } include:
                    yield return include.Groups["header"].Value;
                    break;
            }
        }

        void Open(Truth condition) => blocks.Push((condition, condition));

        // A later branch is compiled where no earlier one was, and its own condition holds.
        void Otherwise(Truth condition)
        {
            if (blocks.TryPop(out var block))
            {
                var compiled = And(Not(block.Taken), condition);

                blocks.Push((compiled, Or(block.Taken, compiled)));
            }
        }
    }

    /// <summary>
    /// What an <c>#if</c> or <c>#elif</c> asks, where the language alone answers it: a decimal number;
    /// whether <c>__cplusplus</c> is defined; <c>__cplusplus</c> itself, which a C++ compile defines
    /// and a C one reads as <c>0</c>; or the negation of one of these, however many times negated. Anything else is
    /// unknown.
    /// </summary>
    /// <remarks>
    /// The negations are counted off the front in one pass, never peeled by a recursion or a copy of the rest each: a
    /// condition of a hundred thousand <c>!</c> is read in time linear in its length.
    /// </remarks>
    private static Truth Condition(string expression, Language language)
    {
        var rest = expression.AsSpan().Trim();
        var negated = false;

        while (rest.StartsWith('!'))
        {
            negated = !negated;
            rest = rest[1..].Trim();
        }

        var truth = Asked(rest.ToString());

        return negated ? Not(truth) : truth;

        Truth Asked(string condition)
        {
            if (NumberCondition.Match(condition) is { Success: true } number)
            {
                return number.Groups["digits"].Value.Trim('0').Length > 0 ? Truth.True : Truth.False;
            }

            if (DefinedCondition.Match(condition) is { Success: true } defined)
            {
                return Defined(defined.Groups["name"].Value, language);
            }

            return condition == "__cplusplus" ? Defined(condition, language) : Truth.Unknown;
        }
    }

    /// <summary>
    /// Whether <paramref name="name"/> is defined in a compile in <paramref name="language"/>, where the
    /// language alone tells: <c>__cplusplus</c> is, in C++, and is not, in C. Any other name is unknown.
    /// </summary>
    private static Truth Defined(string name, Language language)
        => name != "__cplusplus" ? Truth.Unknown
            : language switch
            {
                Language.CPlusPlus => Truth.True,
                Language.C => Truth.False,
                _ => Truth.Unknown,
            };

    private static Truth Not(Truth truth)
        => truth switch
        {
            Truth.True => Truth.False,
            Truth.False => Truth.True,
            _ => Truth.Unknown,
        };

    private static Truth And(Truth left, Truth right)
        => left == Truth.False || right == Truth.False ? Truth.False
            : left == Truth.True && right == Truth.True ? Truth.True
            : Truth.Unknown;

    private static Truth Or(Truth left, Truth right)
        => left == Truth.True || right == Truth.True ? Truth.True
            : left == Truth.False && right == Truth.False ? Truth.False
            : Truth.Unknown;

    /// <summary>
    /// <paramref name="text"/> as the preprocessor reads its directives: every line a backslash ends
    /// joined to the next first, then every comment a space. A comment opener inside a literal, a raw
    /// string or a number is none - <c>0x1'0000</c> opens no character literal - and a literal left
    /// open is closed by the end of its line; a raw string is a space, lines and all.
    /// </summary>
    private static string Uncommented(string text)
    {
        var spliced = Splice.Replace(text, string.Empty);
        var uncommented = new StringBuilder(spliced.Length);
        var index = 0;

        while (index < spliced.Length)
        {
            var character = spliced[index];
            var next = index + 1 < spliced.Length ? spliced[index + 1] : '\0';

            if (character == '/' && next == '*')
            {
                var end = spliced.IndexOf("*/", index + 2, StringComparison.Ordinal);

                index = end < 0 ? spliced.Length : end + 2;
                uncommented.Append(' ');
            }
            else if (character == '/' && next == '/')
            {
                var end = spliced.IndexOf('\n', index);

                index = end < 0 ? spliced.Length : end;
            }
            else if (character == '"' && RawStringEnd(spliced, index) is { } rawEnd)
            {
                index = rawEnd;
                uncommented.Append(' ');
            }
            else if (character is '"' or '\'')
            {
                var start = index++;

                while (index < spliced.Length && spliced[index] != character && spliced[index] != '\n')
                {
                    index += spliced[index] == '\\' && index + 1 < spliced.Length && spliced[index + 1] != '\n' ? 2 : 1;
                }

                if (index < spliced.Length && spliced[index] == character)
                {
                    index++;
                }

                uncommented.Append(spliced, start, index - start);
            }
            else if (char.IsAsciiDigit(character) && (index == 0 || !IsIdentifierCharacter(spliced[index - 1])))
            {
                var start = index++;

                while (index < spliced.Length
                    && (IsIdentifierCharacter(spliced[index])
                        || spliced[index] == '.'
                        || (spliced[index] == '\'' && index + 1 < spliced.Length && IsIdentifierCharacter(spliced[index + 1]))
                        || (spliced[index] is '+' or '-' && spliced[index - 1] is 'e' or 'E' or 'p' or 'P')))
                {
                    index++;
                }

                uncommented.Append(spliced, start, index - start);
            }
            else
            {
                uncommented.Append(character);
                index++;
            }
        }

        return uncommented.ToString();
    }

    /// <summary>
    /// Where the raw string whose opening quote is at <paramref name="quote"/> ends - <c>R"x(...)x"</c>,
    /// with any of its prefixes - or <see langword="null"/> where that quote opens no raw string.
    /// </summary>
    private static int? RawStringEnd(string text, int quote)
    {
        var prefix = quote;

        while (prefix > 0 && IsIdentifierCharacter(text[prefix - 1]))
        {
            prefix--;
        }

        var open = text.IndexOf('(', quote + 1);

        if (text[prefix..quote] is not ("R" or "u8R" or "uR" or "UR" or "LR") || open < 0 || open - quote - 1 > 16)
        {
            return null;
        }

        var delimiter = text[(quote + 1)..open];

        if (delimiter.Any(character => character is ' ' or ')' or '\\' or '\t' or '\r' or '\n' or '"'))
        {
            return null;
        }

        var close = text.IndexOf(")" + delimiter + "\"", open + 1, StringComparison.Ordinal);

        return close < 0 ? text.Length : close + delimiter.Length + 2;
    }

    private static bool IsIdentifierCharacter(char character) => char.IsAsciiLetterOrDigit(character) || character == '_';

    /// <summary>
    /// Every object <c>ninja -t deps</c> listed, keyed as ninja canonicalizes its path: the name it
    /// printed, how many dependencies it counted, and the ones it listed beneath, one to an indented line.
    /// </summary>
    internal static Dictionary<string, DepsRecord> ReadRecords(IEnumerable<string> lines)
    {
        var records = new Dictionary<string, DepsRecord>(StringComparer.Ordinal);
        DepsRecord? current = null;

        foreach (var raw in lines)
        {
            var line = raw.TrimEnd('\r');
            var match = DepsHeader.Match(line);

            if (match.Success)
            {
                current = new DepsRecord(
                    match.Groups["object"].Value,
                    int.Parse(match.Groups["count"].Value, System.Globalization.CultureInfo.InvariantCulture),
                    []);
                records[NinjaManifest.Normalize(current.Object)] = current;
            }
            else if (current is not null && line.Length > 0 && line[0] is ' ' or '\t')
            {
                current.Dependencies.Add(line.TrimStart());
            }
            else
            {
                current = null;
            }
        }

        return records;
    }

    /// <summary>The language cl compiles a unit in, which decides whether <c>__cplusplus</c> is defined.</summary>
    private enum Language
    {
        Unknown,
        C,
        CPlusPlus,
    }

    /// <summary>Whether a condition holds, where the check can tell.</summary>
    private enum Truth
    {
        False,
        True,
        Unknown,
    }

    /// <summary>What each file surely includes in each language, read once however many units read it.</summary>
    private readonly Dictionary<Language, Dictionary<string, List<string>?>> _includes = [];

    /// <summary>
    /// Everything a change to which rebuilds what each build line asked of builds, through the build lines that build its
    /// inputs: each answer worked out once, by its own walk, for the line it was asked of alone.
    /// </summary>
    private readonly Dictionary<NinjaEdge, HashSet<string>> _rebuiltFor = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// Everything a change to which rebuilds what each build line asked of builds, through the build lines that build its
    /// inputs and those that build what its build recorded: each answer worked out once, by its own walk, for the line it
    /// was asked of alone.
    /// </summary>
    private readonly Dictionary<NinjaEdge, HashSet<string>> _dependedOn = new(ReferenceEqualityComparer.Instance);

    /// <summary>The manifest the build lines are read from.</summary>
    public NinjaManifest Manifest => manifest;

    /// <summary>How the file system holding the build compares names: how every path this graph holds is compared.</summary>
    public StringComparer Paths => paths;

    /// <inheritdoc cref="NinjaManifest.EdgeFor"/>
    public NinjaEdge? EdgeFor(string output) => manifest.EdgeFor(output);

    /// <summary>
    /// Every file a change to which rebuilds what <paramref name="edge"/> builds, as <see cref="DependsOn"/> asks of one:
    /// its inputs and what its build recorded, and those of every build line producing one of them - by its inputs or by
    /// what its build recorded - however far back. Each is whole, as the build directory resolves it, and the same walk
    /// <see cref="DependsOn"/> takes, worked out once.
    /// </summary>
    /// <param name="edge">The build line.</param>
    public IReadOnlyCollection<string> ReadBy(NinjaEdge edge)
    {
        ArgumentNullException.ThrowIfNull(edge);

        return DependedOn(edge);
    }

    /// <summary>
    /// The build line other than a phony one that produces <paramref name="path"/>, read from the build directory as the
    /// manifest names its outputs, or <see langword="null"/> where none does: what such a line makes is made from what it
    /// reads, and a phony line makes nothing - CMake names the files its own configure read as phony outputs, so a missing
    /// one stops no build.
    /// </summary>
    /// <param name="path">The file, absolute, or relative to the build directory.</param>
    public NinjaEdge? Producer(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        return Resolved(path) is { } file && ProducerOf(file) is { Rule: not NinjaManifest.PhonyRule } producer ? producer : null;
    }

    /// <summary>
    /// Whether a change to <paramref name="path"/> rebuilds what <paramref name="edge"/> builds, as ninja rebuilds it: the
    /// file is an input of its build line or recorded by its build, or a change to it rebuilds a build line building one of
    /// its inputs, or one of the files its build recorded - a precompiled header holding it, a header a command generates
    /// from it - however far back. Compared as the file system holding the build compares names.
    /// </summary>
    /// <param name="edge">The build line.</param>
    /// <param name="path">The file, absolute, or relative to the build directory.</param>
    public bool DependsOn(NinjaEdge edge, string path)
    {
        ArgumentNullException.ThrowIfNull(edge);
        ArgumentNullException.ThrowIfNull(path);

        return Resolved(path) is { } file && DependedOn(edge).Contains(file);
    }

    /// <summary>
    /// The headers ninja keeps that <paramref name="edge"/>'s compile surely includes: those its
    /// command force-includes, and those <paramref name="source"/> and each of those headers
    /// include, as <see cref="SurelyCompiledQuotedIncludes"/> reads them, resolving beside them.
    /// <see langword="null"/> where one of those files is not there, or cannot be read, so its
    /// object is never excused.
    /// </summary>
    public List<string>? SurelyIncluded(NinjaEdge edge, string source)
    {
        if (Resolved(source) is not { } file)
        {
            return null;
        }

        var arguments = CommandLineArguments(edge.Command);
        var language = LanguageOf(arguments, file);
        var directory = Path.GetDirectoryName(file) ?? string.Empty;
        var forced = ForceIncluded(arguments).Select(header => Beside(directory, header)).OfType<string>().Where(Kept).ToList();
        var included = new List<string>(forced);

        foreach (var reading in forced.Prepend(file))
        {
            if (Includes(reading, language) is not { } headers)
            {
                return null;
            }

            included.AddRange(headers);
        }

        return included;
    }

    /// <summary>
    /// Whether ninja rebuilds what <paramref name="edge"/> builds for each of <paramref name="headers"/>:
    /// each is an input of its build line or recorded by its build, or is rebuilt for by what
    /// builds one of its inputs, however far back.
    /// </summary>
    public bool RebuildsFor(NinjaEdge edge, List<string> headers)
    {
        if (headers.Count == 0)
        {
            return true;
        }

        var rebuiltFor = RebuiltFor(edge);

        return headers.All(rebuiltFor.Contains);
    }

    /// <summary>Everything a change to which rebuilds what <paramref name="edge"/> builds, however far back.</summary>
    private HashSet<string> RebuiltFor(NinjaEdge edge) => Answered(_rebuiltFor, edge, Producers, Recorded);

    /// <summary>
    /// Everything a change to which rebuilds what <paramref name="edge"/> builds, however far back, through the build lines
    /// that build its inputs and those that build what its build recorded.
    /// </summary>
    private HashSet<string> DependedOn(NinjaEdge edge)
        => Answered(_dependedOn, edge, line => Producers(line).Concat(RecordedProducers(line)), RecordedOrTakenIn);

    /// <summary>
    /// Everything a change to which rebuilds what <paramref name="edge"/> builds: what it reads itself, and what each build
    /// line <paramref name="producers"/> names for it reads, and theirs, however far back - kept in <paramref name="answers"/>
    /// once worked out, so a line asked again is answered from it.
    /// </summary>
    /// <remarks>
    /// One walk back from the line, on a stack of its own, each line met once: so a chain of generated inputs however long
    /// - each built from the one before - is followed to its start in time and memory linear in the lines and the files it
    /// reaches, and a cycle, which ninja never builds, ends where it meets a line already met. Only the line asked of is
    /// answered: a set of its own for every line on the way would hold the chain once for each of them.
    /// </remarks>
    private HashSet<string> Answered(Dictionary<NinjaEdge, HashSet<string>> answers, NinjaEdge edge, Func<NinjaEdge, IEnumerable<NinjaEdge>> producers, Func<NinjaEdge, IEnumerable<string>> recorded)
    {
        if (answers.TryGetValue(edge, out var known))
        {
            return known;
        }

        var reached = new HashSet<string>(paths);
        var met = new HashSet<NinjaEdge>(ReferenceEqualityComparer.Instance) { edge };
        var waiting = new Stack<NinjaEdge>();
        waiting.Push(edge);

        while (waiting.TryPop(out var line))
        {
            reached.UnionWith(Own(line, recorded));

            foreach (var producer in producers(line))
            {
                if (met.Add(producer))
                {
                    waiting.Push(producer);
                }
            }
        }

        answers[edge] = reached;

        return reached;
    }

    /// <summary>What ninja recorded that the build of <paramref name="edge"/> read.</summary>
    private IEnumerable<string> Recorded(NinjaEdge edge) => edge.Outputs.SelectMany(output => records.GetValueOrDefault(NinjaManifest.Normalize(output))?.Dependencies ?? []);

    /// <summary>That, and what its assembler took in, for which the harness has it made again (<see cref="DepsRecord.TakenIn"/>).</summary>
    private IEnumerable<string> RecordedOrTakenIn(NinjaEdge edge) => Recorded(edge).Concat(edge.Outputs.SelectMany(output => records.GetValueOrDefault(NinjaManifest.Normalize(output))?.TakenIn ?? []));

    /// <summary>What a change to rebuilds what <paramref name="edge"/> builds by itself: its inputs, and what is <paramref name="recorded"/> of its build.</summary>
    private HashSet<string> Own(NinjaEdge edge, Func<NinjaEdge, IEnumerable<string>> recorded)
    {
        var own = new HashSet<string>(paths);

        foreach (var dependency in recorded(edge))
        {
            if (Resolved(dependency) is { } path)
            {
                own.Add(path);
            }
        }

        foreach (var input in edge.Inputs)
        {
            if (Resolved(input) is { } path)
            {
                own.Add(path);
            }
        }

        return own;
    }

    /// <summary>The build lines that build an input of <paramref name="edge"/>.</summary>
    private IEnumerable<NinjaEdge> Producers(NinjaEdge edge) => edge.Inputs.Select(manifest.EdgeFor).OfType<NinjaEdge>();

    /// <summary>
    /// The build lines that build a file <paramref name="edge"/>'s build recorded - a header a command generates, which
    /// the compile found, and ninja rebuilds the object for once it changes - each recorded path read from the build
    /// directory, as the manifest names its outputs.
    /// </summary>
    private IEnumerable<NinjaEdge> RecordedProducers(NinjaEdge edge)
        => RecordedOrTakenIn(edge)
            .Select(dependency => Resolved(dependency) is { } file ? ProducerOf(file) : null)
            .OfType<NinjaEdge>();

    /// <summary>The build line that has <paramref name="file"/> among its outputs, the manifest naming them from the build directory.</summary>
    /// <param name="file">The file, whole.</param>
    private NinjaEdge? ProducerOf(string file) => manifest.EdgeFor(FromTheBuild(file));

    /// <summary>
    /// The source <paramref name="edge"/> makes its object of, whole, where that is an assembler's and the command is of gcc's or clang's own form: a <c>.s</c>, or a <c>.S</c> or <c>.sx</c>, which is preprocessed. Null of any other: another assembler takes files
    /// in by other words.
    /// </summary>
    /// <param name="edge">The build line.</param>
    public string? AssembledFrom(NinjaEdge edge)
    {
        ArgumentNullException.ThrowIfNull(edge);

        return edge is { Source: { } source, Command: { } command } && IsAssemblers(source) && AsksForDependencies.IsMatch(command) ? Resolved(source) : null;
    }

    /// <summary>Whether <paramref name="path"/> is named as a source of an assembler's.</summary>
    /// <param name="path">The path.</param>
    public static bool IsAssemblers(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        return path.EndsWith(".s", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".sx", StringComparison.Ordinal);
    }

    /// <summary>Whether <paramref name="edge"/> has <paramref name="source"/>, an assembler's, preprocessed, which has the compiler write what it includes: never nothing. The name's case says it on every system, or the command.</summary>
    /// <param name="edge">The build line.</param>
    /// <param name="source">Its source.</param>
    public static bool Preprocesses(NinjaEdge edge, string source)
    {
        ArgumentNullException.ThrowIfNull(edge);
        ArgumentNullException.ThrowIfNull(source);

        return !source.EndsWith(".s", StringComparison.Ordinal) || edge.Command.Contains("assembler-with-cpp", StringComparison.Ordinal);
    }

    /// <summary>
    /// Whether the object <paramref name="edge"/> makes is surely assembled of <paramref name="source"/> alone, by its text: nothing in it can say that another file is taken in, nor in its command. Ninja makes it again for its source, which is all
    /// there is. False wherever that is not sure, and where the source cannot be read: then its assembler is asked (<see cref="AssemblerFiles"/>).
    /// </summary>
    /// <param name="edge">The build line.</param>
    /// <param name="source">Its source, whole (<see cref="AssembledFrom"/>).</param>
    /// <remarks>
    /// Measured with gcc 13.2 and its assembler: <c>.include</c> takes a file in, in any case, with a comment within its name (<c>.incl/**/ude</c>), and put together of what a macro, an <c>.irp</c> or an <c>.irpc</c> is given; over a line's end, or with
    /// a backslash outside those, it is no directive. The preprocessor puts names together too, by <c>##</c>, and by what the command includes or defines.
    /// </remarks>
    public bool ReadsItsSourceAlone(NinjaEdge edge, string source)
    {
        ArgumentNullException.ThrowIfNull(edge);
        ArgumentNullException.ThrowIfNull(source);

        if (SaysMore.IsMatch(edge.Command) || (Preprocesses(edge, source) && DefinesMore.IsMatch(edge.Command)))
        {
            return false;
        }

        try
        {
            return fileSystem.IsFileOrUnlooked(source) && !MayTakeInAnother.IsMatch(fileSystem.ReadAllText(source));
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            // Fails closed: a file that cannot be read excuses nothing.
            return false;
        }
    }

    /// <summary>What a command of gcc's or clang's own form has, by which CMake asks for the dependency file: another assembler's takes in files by other words.</summary>
    private static readonly Regex AsksForDependencies = LinearRegex.Compile(@"\s-MM?D\s");

    /// <summary>
    /// What may have the source read as another language than the assembler's own, or not alone: an option for that, a file of options, and a word handed to the assembler that is no option of its, which it takes for one more source.
    /// </summary>
    private static readonly Regex SaysMore = LinearRegex.Compile(@"\s[""']?(?:-x|--language|-masm=ar|-masm=au|@)|-Wa,(?:[^\s""']*,)?[^-\s]|-Xassembler\s+[""']?[^-\s""']");

    /// <summary>What has the preprocessor read a file the source does not name, or a directive the command defines.</summary>
    private static readonly Regex DefinesMore = LinearRegex.Compile(@"\s[""']?-(?:include|imacros)\b|\.inc", RegexOptions.IgnoreCase);

    /// <summary>What an assembler's source that takes another file in has: the directive's name, what it can be put together by, or a comment that joins on to a name.</summary>
    private static readonly Regex MayTakeInAnother = LinearRegex.Compile(@"include|incbin|macro|##|\bire?pc?\b|[\w.]/\*", RegexOptions.IgnoreCase);

    /// <summary>
    /// The headers ninja keeps that <paramref name="file"/> surely includes in <paramref name="language"/>,
    /// or <see langword="null"/> where it is not there or cannot be read.
    /// </summary>
    private List<string>? Includes(string file, Language language)
    {
        if (!_includes.TryGetValue(language, out var read))
        {
            _includes[language] = read = new Dictionary<string, List<string>?>(paths);
        }

        if (read.TryGetValue(file, out var known))
        {
            return known;
        }

        List<string>? headers;

        try
        {
            var directory = Path.GetDirectoryName(file) ?? string.Empty;

            headers = fileSystem.IsFileOrUnlooked(file)
                ? [.. SurelyCompiledQuotedIncludes(fileSystem.ReadAllText(file), language)
                    .Select(header => Beside(directory, header))
                    .OfType<string>()
                    .Where(Kept)]
                : null;
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            // Fails closed: a file that cannot be read excuses nothing.
            headers = null;
        }

        read[file] = headers;

        return headers;
    }

    /// <summary>Whether <paramref name="header"/> is there, and ninja keeps it when cl names it.</summary>
    private bool Kept(string header) => fileSystem.IsFileOrRaise(header) && !NinjaTakesForTheSystems(header);

    /// <summary>
    /// Whether ninja takes <paramref name="header"/> for the system's own under <c>deps = msvc</c>, and
    /// drops it from what the object records: the path ninja holds it by - relative to the build
    /// directory, where both are on one drive - names one of these, as ninja's own
    /// <c>CLParser::IsSystemInclude</c> reads it. A tree kept under <c>Program Files</c> keeps its
    /// own headers, which ninja reaches from its build directory without naming that.
    /// </summary>
    private bool NinjaTakesForTheSystems(string header) => TakenForTheSystems(FromTheBuild(header));

    /// <summary><paramref name="file"/>, whole, as it is from the build directory.</summary>
    private string FromTheBuild(string file) => SpeltPath.Relative(buildDirectory, file, PathCase.ComparisonOf(paths));

    /// <summary>Whether <paramref name="held"/>, as ninja holds a path, names one of those.</summary>
    internal static bool TakenForTheSystems(string held)
        => held.Contains("program files", StringComparison.OrdinalIgnoreCase)
            || held.Contains("microsoft visual studio", StringComparison.OrdinalIgnoreCase);

    /// <summary><paramref name="path"/> as the build directory resolves it - a record's and a build line's are relative to it.</summary>
    private string? Resolved(string path) => Beside(buildDirectory, path);

    /// <summary>
    /// <paramref name="path"/> resolved in <paramref name="directory"/>, or <see langword="null"/>
    /// where it names no path this machine can hold.
    /// </summary>
    private static string? Beside(string directory, string path) => SpeltPath.Whole(path, directory);
}
