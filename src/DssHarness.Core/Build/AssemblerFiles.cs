using System.Text;
using System.Text.RegularExpressions;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;
using DssHarness.Core.Text;
using DssHarness.Core.Waiting;

namespace DssHarness.Core.Build;

/// <summary>
/// Asks the assembler of gcc or clang which files it takes in as it makes an object, by the object's own command run again into a directory of its own: an <c>.include</c>, an <c>.incbin</c>, and what a macro puts together of either are the
/// assembler's to read, so the dependency file a compiler writes names none of them.
/// </summary>
/// <remarks>
/// <para>
/// GNU's assembler says it, asked with <c>--MD</c>: measured with gcc 13.2 and 15.2, each file it opened, whatever way it was named, one taken in by another too.
/// </para>
/// <para>
/// Clang's own takes no such option. It looks a statement's name up among the macros before the directives, and tells a macro's case, where it tells none of a directive's: so ahead of the source stands a macro of each spelling of the two directives but one,
/// which prints the file and hands it on by the spelling left over. Measured with Apple's clang 21 and LLVM's: every file is printed, one taken in by another and one a macro names too, and the object is the same. That the macros were read as told is seen by two
/// files of its own, taken in ahead of the source; an assembler that passes them over prints neither, and has answered nothing.
/// </para>
/// </remarks>
/// <param name="processRunner">Runs the assembler.</param>
/// <param name="fileSystem">Reads the source, and holds what the assembler writes.</param>
/// <param name="system">The system ninja runs the build on, whose way of splitting a command line its commands are written for.</param>
/// <param name="clock">Times the wait.</param>
internal sealed class AssemblerFiles(IProcessRunner processRunner, IFileSystem fileSystem, PlatformId system, TimeProvider clock)
{
    private const string Include = ".include";
    private const string Incbin = ".incbin";

    /// <summary>The spelling of each directive that no macro is made of: the one the macros hand on by.</summary>
    private const string IncludeLeft = ".INCLUDe";
    private const string IncbinLeft = ".INCBIn";

    /// <summary>What each line that names a file is printed with ahead of it.</summary>
    private const string Mark = "dssharness-takes-in:";

    /// <summary>The names of what is written for one asking, in a directory of its own.</summary>
    private const string Listed = "files.d";
    private const string Object = "made.o";
    private const string Known = "known.inc";
    private const string Purpose = "assembler";
    private const string Told = "told";

    /// <summary>The macros, and the two files taken in to see that they are read.</summary>
    private static readonly Lazy<string> Macros = new(() =>
    {
        var text = new StringBuilder($".macro dssharness_takes_in file:req, rest:vararg\n.print \"{Mark}\\file\"\n.endm\n");

        foreach (var (directive, left) in new[] { (Include, IncludeLeft), (Incbin, IncbinLeft) })
        {
            foreach (var spelling in Spellings(directive).Where(spelling => spelling != left))
            {
                text.Append($".macro {spelling} given:vararg\ndssharness_takes_in \\given\n{left} \\given\n.endm\n");
            }
        }

        return text.ToString();
    });

    /// <summary>What a source has that the macros do not hold for: one of them taken away, or the spelling left over.</summary>
    private static readonly Regex PastTheMacros = LinearRegex.Compile(@"\.INCLUDe\b|\.INCBIn\b|\.(?i:purgem\s+\.inc(?:lude|bin))\b");

    /// <summary>The programs whose assembler was found to take no <c>--MD</c>, asked for none again.</summary>
    private readonly HashSet<string> _without = new(StringComparer.Ordinal);

    /// <summary>Each file the assembler takes in as <paramref name="edge"/> makes its object of <paramref name="source"/>, whole, and none of its sources; or why that is not known, as a clause.</summary>
    /// <param name="edge">The build line, whose command is of gcc's form.</param>
    /// <param name="source">Its source, whole.</param>
    /// <param name="buildDirectory">The build directory, which the command runs in.</param>
    /// <param name="programDirectories">The directories the build put around its PATH.</param>
    /// <param name="environment">The environment the build's phases ran in.</param>
    /// <param name="say">Says what a stop of the assembler could not reach or end.</param>
    /// <param name="told">Told where the wait stands; nothing where null.</param>
    /// <param name="cancellationToken">Stops the asking.</param>
    /// <exception cref="HarnessException">What is asked with could not be written in the build directory.</exception>
    public async Task<(IReadOnlyList<string> Files, string? Untold)> TakenInAsync(
        NinjaEdge edge,
        string source,
        string buildDirectory,
        ProgramDirectories programDirectories,
        IReadOnlyDictionary<string, string?>? environment,
        Action<string> say,
        Action<WaitTold>? told,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(edge);

        if (CommandOf(edge, source, buildDirectory) is not { } command)
        {
            return ([], "its command is not one whose compiler can be told from what starts it");
        }

        // In the build directory, where the build's own isolation lets the compiler write, and by a name with nothing in it an option would be parted at.
        using var scratch = new ScratchDirectory(fileSystem, Purpose, say, buildDirectory);
        var place = Path.GetFileName(scratch.Path);

        try
        {
            fileSystem.CreateDirectory(scratch.Path);

            if (!_without.Contains(command.Program))
            {
                var listing = Path.Combine(scratch.Path, Listed);
                var asked = await RunAsync(command, command.Source, [$"-Wa,--MD,{place}/{Listed}"]).ConfigureAwait(false);

                if (asked.Succeeded && fileSystem.IsFileOrUnlooked(listing))
                {
                    return (OfTheList(MakeCompiles.Listed(fileSystem.ReadAllText(listing)), source, buildDirectory, scratch.Path), null);
                }

                _without.Add(command.Program);
            }

            var bytes = fileSystem.ReadAllBytes(source);

            if (PastTheMacros.IsMatch(Encoding.Latin1.GetString(bytes)))
            {
                return ([], "it spells a directive as nothing that asks its assembler can tell");
            }

            // By its own extension, which says whether it is preprocessed; what it includes beside itself is found where it stands.
            var ahead = $"{Macros.Value}{Include} \"{place}/{Known}\"\n{Incbin} \"{place}/{Known}\"\n";
            var given = $"{place}/{Told}{Path.GetExtension(source)}";
            await fileSystem.WriteAllBytesAtomicAsync(Path.Combine(scratch.Path, Known), [], cancellationToken).ConfigureAwait(false);
            await fileSystem.WriteAllBytesAtomicAsync(Path.Combine(buildDirectory, given), [.. Encoding.ASCII.GetBytes(ahead), .. bytes], cancellationToken).ConfigureAwait(false);

            var printed = await RunAsync(command, given, NinjaRebuildGraph.Preprocesses(edge, source) ? ["-iquote", Path.GetDirectoryName(source)!] : []).ConfigureAwait(false);
            var names = LineSplitter.LinesOf(printed.StandardOutput)
                .Where(line => line.StartsWith(Mark, StringComparison.Ordinal))
                .Select(line => line[Mark.Length..])
                .ToList();

            return printed.Succeeded && names.Count >= 2 && names.Take(2).All(name => name == $"{place}/{Known}")
                ? ([.. names.Skip(2).Distinct(StringComparer.Ordinal).Select(name => Found(name, command.Directories, buildDirectory))], null)
                : ([], $"its assembler, '{command.Program}', does not say which");
        }
        catch (ProgramStartException ex)
        {
            return ([], $"its assembler could not be asked: {ex.Message.TrimEnd('.')}");
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            throw KnownCauses.InALegsPlace(ex, why => $"What the assembler of '{source}' takes in could not be asked in '{scratch.Path}': {why}");
        }

        Task<ProcessResult> RunAsync(AssemblerCommand asked, string from, IReadOnlyList<string> more)
            => this.RunAsync(asked, from, more, place, source, buildDirectory, programDirectories, environment, say, told, cancellationToken);
    }

    /// <summary>
    /// Whether <paramref name="edge"/>'s command, run again into a place of its own, makes of what is there now what <paramref name="output"/> holds, byte for byte: then that is made of it, whenever it was made. False where they differ, which an object that
    /// holds its own name or a date does too, and where the command could not be run.
    /// </summary>
    /// <param name="edge">The build line, whose command is of gcc's form.</param>
    /// <param name="source">Its source, whole.</param>
    /// <param name="output">The object, whole.</param>
    /// <param name="buildDirectory">The build directory, which the command runs in.</param>
    /// <param name="programDirectories">The directories the build put around its PATH.</param>
    /// <param name="environment">The environment the build's phases ran in.</param>
    /// <param name="say">Says what a stop of the assembler could not reach or end.</param>
    /// <param name="told">Told where the wait stands; nothing where null.</param>
    /// <param name="cancellationToken">Stops the asking.</param>
    /// <remarks>Measured with gcc 13.2 on Windows: made at another moment and by another name, an object is the same, with <c>-g</c> too.</remarks>
    /// <exception cref="HarnessException">Nothing could be made in the build directory.</exception>
    public async Task<bool> MakesAsync(
        NinjaEdge edge,
        string source,
        string output,
        string buildDirectory,
        ProgramDirectories programDirectories,
        IReadOnlyDictionary<string, string?>? environment,
        Action<string> say,
        Action<WaitTold>? told,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(edge);

        if (CommandOf(edge, source, buildDirectory) is not { } command)
        {
            return false;
        }

        using var scratch = new ScratchDirectory(fileSystem, Purpose, say, buildDirectory);

        try
        {
            fileSystem.CreateDirectory(scratch.Path);
            var made = await RunAsync(command, command.Source, [], Path.GetFileName(scratch.Path), source, buildDirectory, programDirectories, environment, say, told, cancellationToken).ConfigureAwait(false);

            return made.Succeeded && fileSystem.ReadAllBytes(Path.Combine(scratch.Path, Object)).AsSpan().SequenceEqual(fileSystem.ReadAllBytes(output));
        }
        catch (ProgramStartException)
        {
            return false;
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            throw KnownCauses.InALegsPlace(ex, why => $"What '{output}' is made of could not be asked in '{scratch.Path}': {why}");
        }
    }

    private Task<ProcessResult> RunAsync(
        AssemblerCommand asked,
        string from,
        IReadOnlyList<string> more,
        string place,
        string source,
        string buildDirectory,
        ProgramDirectories programDirectories,
        IReadOnlyDictionary<string, string?>? environment,
        Action<string> say,
        Action<WaitTold>? told,
        CancellationToken cancellationToken)
        => BuildProbes.RunAsync(
            processRunner,
            NinjaDependencyCheck.Request(buildDirectory, [.. asked.Options, .. more, "-o", $"{place}/{Object}", "-c", from], programDirectories, asked.Program, environment),
            $"the assembler of '{source}'",
            "the assembler",
            say,
            told,
            clock,
            cancellationToken);

    /// <summary>
    /// The files of a list <c>--MD</c> had written, whole, without what the assembler was given: the source, or, of one that is preprocessed, a file of the compiler's own, which is gone once it is done, or stands beside what is made here under
    /// <c>-save-temps</c>, or is none under <c>-pipe</c>.
    /// </summary>
    private List<string> OfTheList(IReadOnlyList<string> named, string source, string buildDirectory, string place)
    {
        var paths = PathCase.In(fileSystem, buildDirectory);
        var comparison = PathCase.ComparisonOf(paths);

        return [.. named.Select(name => SpeltPath.Whole(name, buildDirectory) ?? name).Distinct(paths)
            .Where(file => !paths.Equals(file, source) && !PathContainment.IsBelow(place, file, comparison) && fileSystem.IsFileOrUnlooked(file))];
    }

    /// <summary>The file <paramref name="name"/>, whole, as the assembler finds it: from the directory it runs in, then from each it is told; from the first where it stands in none.</summary>
    private string Found(string name, IReadOnlyList<string> directories, string buildDirectory)
        => directories.Select(directory => SpeltPath.Whole(directory, buildDirectory)).OfType<string>().Prepend(buildDirectory).Select(directory => SpeltPath.Whole(name, directory)).OfType<string>().FirstOrDefault(fileSystem.IsFileOrUnlooked)
            ?? SpeltPath.Whole(name, buildDirectory) ?? name;

    /// <summary>A compile's command, parted: its compiler, without what starts it - a compiler cache, which would answer of an earlier run -, its options but those that say what is written and where, its source, and the directories a file is looked for in.</summary>
    private sealed record AssemblerCommand(string Program, IReadOnlyList<string> Options, string Source, IReadOnlyList<string> Directories);

    /// <summary>The command of <paramref name="edge"/>, parted; null where it is not one compile of gcc's form of <paramref name="source"/>.</summary>
    private AssemblerCommand? CommandOf(NinjaEdge edge, string source, string buildDirectory)
    {
        IReadOnlyList<string> words = system == PlatformId.Windows ? NinjaRebuildGraph.CommandLineArguments(edge.Command) : [.. IncludeSearch.ShellWords(edge.Command)];

        // CMake runs a check of the code ahead of the compile, which '--' parts from it.
        var parted = words.ToList().LastIndexOf("--") + 1;
        var first = words.Skip(parted).TakeWhile(word => !word.StartsWith('-') && !word.StartsWith('@')).Count() + parted;

        if (first == parted || first == words.Count || words.Any(word => word is "&&" or "||" or "|" or ";" or ">"))
        {
            return null;
        }

        var paths = PathCase.In(fileSystem, buildDirectory);
        var options = new List<string>();
        var sources = new List<string>();
        var isPlaced = false;

        for (var at = first; at < words.Count; at++)
        {
            var word = words[at];

            if (word is "-o" or "-MT" or "-MQ" or "-MF")
            {
                isPlaced |= word == "-o";
                at++;
            }
            else if (!word.StartsWith('-') && SpeltPath.Whole(word, buildDirectory) is { } file && paths.Equals(file, source))
            {
                sources.Add(word);
            }
            else if (word is not ("-MD" or "-MMD" or "-c"))
            {
                options.Add(word);
            }
        }

        return isPlaced && sources is [var from] ? new(words[first - 1], options, from, DirectoriesOf(options)) : null;
    }

    /// <summary>Each directory <paramref name="options"/> have a file looked for in, <c>-I</c>, the assembler's own too.</summary>
    private static List<string> DirectoriesOf(List<string> options)
    {
        var words = options.SelectMany(option => option.StartsWith("-Wa,", StringComparison.Ordinal) ? option.Split(',').Skip(1) : [option]).Where(word => word != "-Xassembler").ToList();
        var directories = new List<string>();

        for (var at = 0; at < words.Count; at++)
        {
            if (words[at] == "-I" && at + 1 < words.Count)
            {
                directories.Add(words[++at]);
            }
            else if (words[at].StartsWith("-I", StringComparison.Ordinal) && words[at].Length > 2)
            {
                directories.Add(words[at][2..]);
            }
        }

        return directories;
    }

    /// <summary>Every spelling of <paramref name="directive"/> by the case of its letters, after its dot.</summary>
    private static IEnumerable<string> Spellings(string directive)
    {
        var letters = directive.Length - 1;

        return Enumerable.Range(0, 1 << letters)
            .Select(upper => "." + string.Concat(directive.Skip(1).Select((letter, at) => (upper >> at & 1) == 1 ? char.ToUpperInvariant(letter) : letter)));
    }
}
