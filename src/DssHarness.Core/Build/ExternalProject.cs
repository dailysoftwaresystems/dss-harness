using System.Text.RegularExpressions;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Text;

namespace DssHarness.Core.Build;

/// <summary>A project that CMake's ExternalProject builds in another's build directory, as what it writes there says.</summary>
/// <param name="Name">What it was added as.</param>
/// <param name="Said">The file that says so, whole: it can be below the directory it is built in.</param>
/// <param name="Directories">
/// The directories made for it, whole, as CMake lists them: its sources', the one it is built in, the one it is installed
/// in, its own files' and its stamps', and then others. None, where nothing says which they are. The second is none that
/// is used where it is built in its sources.
/// </param>
/// <param name="Binary">Where it is built, with its cache where CMake configures it; <see langword="null"/> where nothing says.</param>
/// <param name="Configured">
/// The files that say it is configured: where they are gone, as they are while its configure fails, the next build
/// configures it, and then builds it.
/// </param>
/// <param name="Built">Those that say it is built, likewise: none of one that every build builds.</param>
/// <remarks>
/// It is configured again, over the cache it has, where its command changed or it was fetched again, and otherwise never:
/// an option it is no longer given, and one whose default a newer version changes, is as it was. Nor is it built again for
/// a change of its sources. Measured with CMake 4.3.2, whose <c>&lt;name&gt;-mkdirs.cmake</c> names its directories, as
/// those of 3.29.2 and 4.0.3 do; with 3.22.1, which has none, the step that makes them names them in its commands. One given
/// <c>BUILD_IN_SOURCE</c> is listed as built where one that is not would be, and is configured, built and installed in its
/// sources, as those steps' commands say first.
/// </remarks>
internal sealed record ExternalProject(
    string Name,
    string Said,
    IReadOnlyList<string> Directories,
    string? Binary,
    IReadOnlyList<string> Configured,
    IReadOnlyList<string> Built)
{
    /// <summary>How many of <see cref="Directories"/> come before those that nothing is made in: where it is fetched to, and its logs.</summary>
    private const int Ordered = 5;

    private const string MakesDirectories = "-mkdirs.cmake";

    private const string HasDirectories = "-mkdir";

    private const string IsConfigured = "-configure";

    private const string IsBuilt = "-build";

    /// <summary>How a command names a directory: in quotes, or with a shell's escapes, where it has a space.</summary>
    private const string Spelled = @"(?:""(?<quoted>[^""\r\n]+)""|(?<bare>(?:\\ |[^\s""&|;])+))";

    private static readonly Regex Quoted = LinearRegex.Compile(@"""(?<path>[^""\r\n]+)""");

    /// <summary>What makes one directory, in a command: its path is in quotes, or a shell's escapes, where it has a space.</summary>
    private static readonly Regex Makes = LinearRegex.Compile("-E make_directory " + Spelled);

    /// <summary>What goes to one, to run something there: cmd's takes <c>/d</c> before it, but nmake's, which is a line of its own.</summary>
    private static readonly Regex Goes = LinearRegex.Compile(@"(?:^|[\s""])cd (?:/[dD] )?" + Spelled);

    /// <summary>Where its sources are; <see langword="null"/> where nothing says.</summary>
    public string? Source => Directories.Count > 0 ? Directories[0] : null;

    /// <summary>The directories that hold what its steps make, or what says that they have run: its sources', where it is built there.</summary>
    public IEnumerable<string> Kept => Directories.Take(Ordered).Skip(1).Append(Binary).OfType<string>().Distinct(StringComparer.Ordinal);

    /// <summary>Those that <paramref name="files"/> say there are, configured yet or not.</summary>
    /// <param name="fileSystem">Reads them.</param>
    /// <param name="files">Every file of the build directory, whole.</param>
    /// <param name="paths">How paths compare there.</param>
    /// <param name="recipeOf">What is run to make a file, as the rules there say; <see langword="null"/> where they do not.</param>
    /// <exception cref="IOException">One could not be read.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not read one.</exception>
    public static IReadOnlyList<ExternalProject> Among(
        IFileSystem fileSystem,
        IReadOnlyCollection<string> files,
        StringComparer paths,
        Func<string, string?> recipeOf)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(recipeOf);

        var byName = files.ToLookup(file => Path.GetFileName(file), StringComparer.Ordinal);
        var holding = new Lazy<HashSet<string>>(() => Holding(files, paths));
        var named = files.Where(file => file.EndsWith(MakesDirectories, StringComparison.Ordinal)).Select(Of).ToLookup(project => project.Name, StringComparer.Ordinal);

        return
        [
            .. named.SelectMany(projects => projects),
            .. files
                .Where(file => file.EndsWith(HasDirectories, StringComparison.Ordinal)
                    && !named[Path.GetFileName(file)[..^HasDirectories.Length]].Any(project => IsOf(file, project.Directories)))
                .Select(Older)
                .OfType<ExternalProject>(),
        ];

        ExternalProject Of(string file)
        {
            var name = Path.GetFileName(file)[..^MakesDirectories.Length];
            var text = fileSystem.ReadAllText(file);
            var said = Quoted.Matches(text)
                .Select(match => match.Groups["path"].Value)
                .Where(Path.IsPathRooted)
                .Select(path => SpeltPath.Whole(path, Path.GetDirectoryName(file)))
                .ToList();

            // Its sources' is made only where it is not there, as one it may not change can be, and so is there twice.
            if (said.Count > 0 && text.Contains("NOT EXISTS", StringComparison.Ordinal))
            {
                said.RemoveAt(0);
            }

            var directories = InOrder(said);

            string[] configured = [.. byName[name + IsConfigured].Where(SaysSo)];
            string[] built = [.. byName[name + IsBuilt].Where(SaysSo)];

            return new(name, file, directories, BuiltIn(file, directories, configured, built, directories.Count == 0 ? null : Path.Combine(directories[Ordered - 1], name)), configured, built);

            bool SaysSo(string says) => IsOf(says, directories);
        }

        // As an older CMake leaves it: what says that its directories are made is beside what says the rest.
        ExternalProject? Older(string file)
        {
            var stamps = file[..^HasDirectories.Length];
            var directories = recipeOf(file) is { } recipe
                ? InOrder([.. Makes.Matches(recipe).Select(match => SpeltPath.Whole(Named(match), Path.GetDirectoryName(file)))])
                : [];
            string[] configured = [.. byName[Path.GetFileName(stamps) + IsConfigured].Where(says => paths.Equals(says, stamps + IsConfigured))];
            string[] built = [.. byName[Path.GetFileName(stamps) + IsBuilt].Where(says => paths.Equals(says, stamps + IsBuilt))];

            // A name alone says nothing.
            return directories.Count > 0 || (configured.Length > 0 && built.Length > 0)
                ? new(Path.GetFileName(stamps), file, directories, BuiltIn(file, directories, configured, built, stamps), configured, built)
                : null;
        }

        // What lists its directories does not say that it is built in its sources, and names another. What its steps run
        // does, and where nothing says what that is, that nothing is in the one that is named, as it is made all the same.
        string? BuiltIn(string file, IReadOnlyList<string> directories, string[] configured, string[] built, string? stamps)
            => configured.Concat(built).Concat(stamps is null ? [] : [stamps + IsConfigured, stamps + IsBuilt])
                .Select(recipeOf)
                .OfType<string>()
                .Select(recipe => Goes.Match(recipe))
                .Where(match => match.Success && Path.IsPathFullyQualified(Named(match)))
                .Select(match => SpeltPath.Whole(Named(match), Path.GetDirectoryName(file)))
                .OfType<string>()
                .FirstOrDefault(fileSystem.IsDirectoryOrUnlooked)
                ?? (directories.Count == 0 ? null : holding.Value.Contains(directories[1]) ? directories[1] : directories[0]);

        static string Named(Match match)
            => match.Groups["quoted"] is { Success: true } quoted ? quoted.Value : match.Groups["bare"].Value.Replace("\\ ", " ", StringComparison.Ordinal);

        // Where a generator builds several configurations, each has a directory of its own for what says that. Where
        // nothing says which directories there are, each can be.
        bool IsOf(string says, IReadOnlyList<string> directories)
            => directories.Count == 0
                || (Path.GetDirectoryName(says) is { } directory
                    && (directories.Contains(directory, paths) || directories.Contains(Path.GetDirectoryName(directory) ?? string.Empty, paths)));

        // Which is which is told by the order alone, and what is not known to be in it says nothing. Each is there, once
        // they are made.
        static IReadOnlyList<string> InOrder(List<string?> said)
            => said.Count < Ordered || said.Take(Ordered).Contains(null) ? [] : [.. said.OfType<string>()];
    }

    /// <summary>Each directory that one of <paramref name="files"/> is below.</summary>
    private static HashSet<string> Holding(IEnumerable<string> files, StringComparer paths)
    {
        var holding = new HashSet<string>(paths);

        foreach (var file in files)
        {
            var above = Path.GetDirectoryName(file);

            while (above is not null && holding.Add(above))
            {
                above = Path.GetDirectoryName(above);
            }
        }

        return holding;
    }
}
