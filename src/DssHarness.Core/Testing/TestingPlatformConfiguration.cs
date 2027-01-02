using System.Text.Json;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Json;
using DssHarness.Core.Platform;

namespace DssHarness.Core.Testing;

/// <summary>
/// The configuration file of a test application of Microsoft.Testing.Platform, as the platform reads it: the one
/// <see cref="Option"/> names, or else the one beside the application (<see cref="Beside"/>). The one reader of it, for
/// whatever reads what it gives an application; of a response file it is given (<see cref="ResponseFileLines"/>); and of
/// the variables it reads as its configuration (<see cref="OptionOf"/>).
/// </summary>
/// <remarks>
/// The platform reads it as JSON with comments and trailing commas, an object whose sections and names it reads in any case;
/// a section that is no object gives nothing. Measured with Microsoft.Testing.Platform 2.5.1: what an application's
/// <see cref="OptionsSection"/> gives it, it takes as it takes an option of its command line, and one the command line gives
/// too is read there alone; nothing that <c>commandLineOptionDefaults</c> held changed what an application did (read of
/// 2.5.1's code: one reader alone consults that section, the terminal's <c>--show-test-results</c>). <see cref="VariablesSection"/>
/// is another matter. Read of the code of 2.3.3, 2.4.0 and 2.5.1: the platform sets each of its variables on the process that
/// runs the tests, whichever of them it is - and on 2.3.3 the exit codes passed over are that process's own to say.
/// </remarks>
internal static class TestingPlatformConfiguration
{
    /// <summary>The option that names an application's configuration file in place of the one beside it.</summary>
    public const string Option = "--" + Shards.DotnetOptions.ConfigFileName;

    /// <summary>The section whose options are an application's as its command line's are, each named without its dashes.</summary>
    public const string OptionsSection = "commandLineOptions";

    /// <summary>The section whose entries are environment variables, each set on the process that runs the application's tests.</summary>
    public const string VariablesSection = "environmentVariables";

    /// <summary>What the configuration file beside an application ends with, in place of the application's own ending.</summary>
    private const string Kind = ".testconfig.json";

    /// <summary>
    /// The configuration file beside <paramref name="application"/>, as the platform itself names it (<c>JsonConfigurationSource</c>,
    /// read of 2.3.3, 2.4.0 and 2.5.1 alike): the application's name with its last extension taken off, whatever that
    /// extension is, and <see cref="Kind"/> after. So <c>T.dll</c> and <c>Suite.Tests.exe</c> have <c>T.testconfig.json</c> and
    /// <c>Suite.Tests.testconfig.json</c>, and <c>Suite.Tests</c> - an executable with no extension, as a Linux apphost - has
    /// <c>Suite.testconfig.json</c>: the last of its dots is taken for an extension.
    /// </summary>
    /// <param name="application">The application, as it is started.</param>
    public static string Beside(string application)
    {
        ArgumentNullException.ThrowIfNull(application);

        return Path.ChangeExtension(application, Kind);
    }

    /// <summary>
    /// What <paramref name="file"/> holds, read through no link (<see cref="UnfollowedFiles"/>): one below
    /// <paramref name="tree"/> from the tree's root, and any other from its volume's, for a process of the leg's tests may
    /// have put a link anywhere it writes.
    /// </summary>
    /// <param name="fileSystem">Reads it.</param>
    /// <param name="tree">The tree of the leg whose tests it configures.</param>
    /// <param name="file">The file, whole.</param>
    /// <param name="comparison">How paths compare where the tree is.</param>
    /// <exception cref="IOException">
    /// A link stands on the way to it or at it, or it is not there, is no regular file, or is from a root its text cannot
    /// place (<see cref="UnfollowedFiles.OpenReadFrom"/>).
    /// </exception>
    /// <exception cref="UnauthorizedAccessException">This process may not read it.</exception>
    public static byte[] Read(IFileSystem fileSystem, string tree, string file, StringComparison comparison)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentException.ThrowIfNullOrWhiteSpace(tree);
        ArgumentException.ThrowIfNullOrWhiteSpace(file);

        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(tree));

        using var stream = UnfollowedFiles.OpenReadFrom(fileSystem, root, file, comparison);
        using var copy = new MemoryStream();

        stream.CopyTo(copy);

        return copy.ToArray();
    }

    /// <summary>
    /// The arguments a response file holds - one named after <c>@</c> - as <c>dotnet</c>'s own command line reads one (the .NET
    /// SDK's <c>Parser.TokenPerLine</c>, read of 10.0.115): parted at each line's end, each line trimmed and one argument
    /// whole, and none that is blank or starts with a <c>#</c>. The one reader of them, for whatever reads what a response
    /// file gives <c>dotnet test</c>; an application reads one by the words of its lines (<see cref="ResponseFileWords"/>).
    /// </summary>
    /// <param name="held">What the file holds, decoded.</param>
    public static IEnumerable<string> ResponseFileLines(string held)
    {
        ArgumentNullException.ThrowIfNull(held);

        return Lines(held).Select(line => line.Trim()).Where(line => line.Length > 0 && line[0] != '#');
    }

    /// <summary>
    /// The arguments a test application of the platform reads of a response file - one named after <c>@</c>: each line
    /// trimmed, none of one that is blank or starts with a <c>#</c>, and each line parted into words at white space, but
    /// where a double quote holds it, each quote left out of the word it is in (2.5.1's <c>ResponseFileHelper</c>, read). A
    /// word that names a file after <c>@</c> is the application's to read in turn. The one reader of them, for whatever reads
    /// what a response file gives an application.
    /// </summary>
    /// <param name="held">What the file holds, decoded.</param>
    /// <exception cref="FormatException">A line holds a quote it does not close, which the application refuses.</exception>
    public static IReadOnlyList<string> ResponseFileWords(string held)
    {
        ArgumentNullException.ThrowIfNull(held);

        var words = new List<string>();

        foreach (var line in ResponseFileLines(held))
        {
            words.AddRange(Words(line));
        }

        return words;
    }

    /// <summary>The lines of <paramref name="held"/>, as .NET reads a file's: parted at a carriage return, a line feed, or both.</summary>
    private static string[] Lines(string held) => held.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n');

    /// <summary>
    /// The words of <paramref name="line"/>, trimmed, as the platform parts one: at white space, but where a double quote
    /// holds it; a quote that starts a word ends it where it closes, one inside a word only keeps white space in it, and
    /// each is left out of the word (2.5.1's <c>ResponseFileHelper.SplitCommandLine</c>, read).
    /// </summary>
    /// <exception cref="FormatException">The line holds a quote it does not close.</exception>
    private static List<string> Words(string line)
    {
        var words = new List<string>();
        var start = 0;
        var inWord = false;
        var quoted = false;

        for (var at = 0; at < line.Length; at++)
        {
            var character = line[at];

            if (char.IsWhiteSpace(character))
            {
                if (!quoted)
                {
                    if (inWord)
                    {
                        words.Add(Word(at));
                        inWord = false;
                    }

                    start = at;
                }
            }
            else if (character == '"')
            {
                if (inWord)
                {
                    quoted = !quoted;
                }
                else if (quoted)
                {
                    words.Add(Word(at));
                    start = at;
                    quoted = false;
                }
                else
                {
                    start = at + 1;
                    quoted = true;
                }
            }
            else if (!inWord && !quoted)
            {
                inWord = true;
                start = at;
            }
        }

        if (quoted)
        {
            throw new FormatException("a line of a response file holds a quote it does not close");
        }

        if (inWord)
        {
            words.Add(Word(line.Length));
        }

        return words;

        string Word(int end) => line[start..end].Replace("\"", string.Empty, StringComparison.Ordinal);
    }

    /// <summary>
    /// The entry of <see cref="OptionsSection"/> the variable <paramref name="name"/> gives a test application, as the platform
    /// reads every variable it is started with as its configuration - by its name in any case, each <c>__</c> a <c>:</c>,
    /// after its command line and before its file (2.5.1's <c>EnvironmentVariablesConfigurationProvider</c>, read):
    /// <c>commandLineOptions__report-xunit-trx</c> turns that option on as the file's entry does, <c>false</c> turns it off,
    /// and an index after an option's name names one of its arguments. The one reader of them, for whatever reads what a
    /// variable gives an application. <see langword="null"/> for a variable that names no option.
    /// </summary>
    /// <param name="name">The variable's name, in any case.</param>
    /// <param name="value">What it holds; <see langword="null"/> where that is not known, as of a project's, which is never said - taken to turn its option on.</param>
    public static Entry? OptionOf(string name, string? value)
    {
        ArgumentNullException.ThrowIfNull(name);

        var key = name.Replace("__", ":", StringComparison.Ordinal);
        var section = OptionsSection + ":";

        return key.StartsWith(section, EnvironmentVariables.ConfiguredComparison)
            ? new Entry(OptionsSection, key[section.Length..].Split(':')[0], value is null || !(bool.TryParse(value, out var on) && !on), value)
            : null;
    }

    /// <summary>Every entry of each section of <paramref name="held"/> that is an object, in the order the file has them.</summary>
    /// <param name="held">What the file holds.</param>
    /// <exception cref="JsonException">It is no JSON object.</exception>
    public static IReadOnlyList<Entry> Entries(byte[] held)
    {
        ArgumentNullException.ThrowIfNull(held);

        using var stream = new MemoryStream(held);
        var document = JsonDepth.ParseDocument(stream, JsonDepth.Document with { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });

        if (document.RootElement.ValueKind != JsonValueKind.Object)
        {
            throw new JsonException("a test application's configuration is no object");
        }

        return
        [
            .. document.RootElement
                .EnumerateObject()
                .Where(section => section.Value.ValueKind == JsonValueKind.Object)
                .SelectMany(section => section.Value.EnumerateObject().Select(entry => new Entry(section.Name, entry.Name, IsOn(entry.Value), ScalarOf(entry.Value)))),
        ];
    }

    /// <summary>
    /// Every scalar of <paramref name="held"/>, however many sections it is in: by the name the platform gives it, those of its
    /// sections before its own and <c>:</c> between, as the frameworks read their settings of it (<c>mstest:parallelism:workers</c>).
    /// </summary>
    /// <param name="held">What the file holds.</param>
    /// <exception cref="JsonException">It is no JSON object.</exception>
    public static IReadOnlyList<(string Name, string Value)> Scalars(byte[] held)
    {
        ArgumentNullException.ThrowIfNull(held);

        using var stream = new MemoryStream(held);
        var scalars = new List<(string, string)>();
        var asked = new Stack<(string Name, JsonPart Value)>([(string.Empty, JsonDepth.ParseDocument(stream, JsonDepth.Document with { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip }).RootElement)]);

        while (asked.TryPop(out var one))
        {
            Work.Step();

            if (one.Value.ValueKind == JsonValueKind.Object)
            {
                foreach (var part in one.Value.EnumerateObject())
                {
                    asked.Push((one.Name.Length == 0 ? part.Name : $"{one.Name}:{part.Name}", part.Value));
                }
            }
            else if (one.Name.Length == 0)
            {
                throw new JsonException("a test application's configuration is no object");
            }
            else if (ScalarOf(one.Value) is { } scalar)
            {
                scalars.Add((one.Name, scalar));
            }
        }

        return scalars;
    }

    /// <summary>
    /// Whether a value turns its option on, as the platform reads one of <see cref="OptionsSection"/>: anything but
    /// <c>false</c>, as a boolean or as text, or an array of none.
    /// </summary>
    private static bool IsOn(JsonPart value)
        => value.ValueKind == JsonValueKind.Array ? value.GetArrayLength() > 0 : !(ScalarOf(value) is { } scalar && bool.TryParse(scalar, out var on) && !on);

    /// <summary>What a value says as the platform reads a scalar; <see langword="null"/> for one that is none.</summary>
    private static string? ScalarOf(JsonPart value)
        => value.ValueKind switch
        {
            JsonValueKind.String => value.GetString(),
            JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False => value.GetRawText(),
            _ => null,
        };

    /// <summary>One entry of a section of a configuration file.</summary>
    /// <param name="Section">The section's name, as the file spells it.</param>
    /// <param name="Name">The entry's name, as the file spells it.</param>
    /// <param name="On">Whether it turns its option on, were it one of <see cref="OptionsSection"/>.</param>
    /// <param name="Scalar">What it says as a scalar; <see langword="null"/> where it is none.</param>
    public sealed record Entry(string Section, string Name, bool On, string? Scalar);
}
