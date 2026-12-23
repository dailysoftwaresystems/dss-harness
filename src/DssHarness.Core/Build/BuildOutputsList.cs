using System.Globalization;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Results;

namespace DssHarness.Core.Build;

/// <summary>What the tool that built a directory says of a file in it.</summary>
public enum BuiltFileKind
{
    /// <summary>A file it says the build makes: the only kind that is taken as a witness on a model's word.</summary>
    Made,

    /// <summary>A file it says nothing of.</summary>
    Unsaid,

    /// <summary>One it keeps for itself, an object among them, which no build is held to: it is there whatever was built.</summary>
    Own,
}

/// <summary>One file of a build directory.</summary>
/// <param name="Path">Its path from the build directory, with forward separators: as a <c>buildOutputs</c> entry names it.</param>
/// <param name="Written">Whether the build that listed it wrote it, by when it was last written.</param>
/// <param name="Kind">What the build tool says of it.</param>
public sealed record BuiltFile(string Path, bool Written, BuiltFileKind Kind = BuiltFileKind.Made)
{
    /// <summary>Whether it may be taken as what witnesses the build without a person: its build tool says the build makes it, and this build wrote it.</summary>
    public bool Witnesses => Kind == BuiltFileKind.Made && Written;
}

/// <summary>
/// The files a build directory holds after a build nothing witnessed, kept among its leg's records as the log of a phase
/// (<see cref="Phase"/>) - so it is listed, named and brought back from a host as every log is - for whoever chooses the one
/// that witnesses it. The files the build tool says the build makes come first, those it says nothing of next and its own
/// last; in each, those this build wrote before the others, and the shallowest first.
/// </summary>
/// <remarks>One line to a file: its number, <c>written</c> or <c>before</c>, <c>made</c>, <c>unsaid</c> or <c>own</c>, and its path, a tab between each.</remarks>
public static class BuildOutputsList
{
    /// <summary>The phase the list is kept as the log of.</summary>
    public const string Phase = "outputs";

    private const string WrittenWord = "written";
    private const string BeforeWord = "before";

    /// <summary>What a line calls each kind.</summary>
    private static readonly IReadOnlyDictionary<BuiltFileKind, string> Words = new Dictionary<BuiltFileKind, string>
    {
        [BuiltFileKind.Made] = "made",
        [BuiltFileKind.Unsaid] = "unsaid",
        [BuiltFileKind.Own] = "own",
    };

    /// <summary>
    /// Keeps the list of <paramref name="buildDirectory"/> among <paramref name="records"/>. Where a file's failure keeps it
    /// from being written, none is there, and the leg's line stands as it is: it says how to declare an output by hand.
    /// </summary>
    /// <param name="fileSystem">Lists the directory, and writes the list.</param>
    /// <param name="records">The leg's records.</param>
    /// <param name="buildDirectory">The build directory.</param>
    /// <param name="began">When the build began writing in it.</param>
    /// <param name="kindOf">What the build tool says of a file, by its path from the build directory with forward separators.</param>
    public static void Keep(IFileSystem fileSystem, LegRecords records, string buildDirectory, DateTime began, Func<string, BuiltFileKind> kindOf)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentNullException.ThrowIfNull(records);
        ArgumentNullException.ThrowIfNull(kindOf);

        try
        {
            // A name with a line end or a tab in it could not be told from the list's own, and no configuration names one.
            var files = fileSystem.EnumerateWrittenFiles(buildDirectory)
                .Select(file => new BuiltFile(PathContainment.Forward(Path.GetRelativePath(buildDirectory, file.Path)), file.LastWriteTimeUtc >= began))
                .Where(file => !file.Path.Any(char.IsControl) && Path.GetFileName(file.Path) is not (Mutations.NinjaLog.FileName or NinjaDependencyCheck.RecordsFileName or BuildRecord.FileName))
                .Select(file => file with { Kind = kindOf(file.Path) })
                .OrderBy(file => file.Kind)
                .ThenByDescending(file => file.Written)
                .ThenBy(file => file.Path.Count(letter => letter == '/'))
                .ThenBy(file => file.Path, StringComparer.Ordinal);

            fileSystem.CreateDirectory(records.Directory);
            fileSystem.WriteAllTextAtomic(
                records.PhaseLog(Phase),
                string.Concat(files.Select((file, at) => $"{(at + 1).ToString(CultureInfo.InvariantCulture)}\t{(file.Written ? WrittenWord : BeforeWord)}\t{Words[file.Kind]}\t{file.Path}\n")),
                CancellationToken.None);
        }
        catch (Exception unkept) when (KnownCauses.FileFailure(unkept))
        {
        }
    }

    /// <summary>The files the list <paramref name="text"/> holds, in its order, so a file's number is its place from one.</summary>
    /// <param name="text">The list, as it was kept.</param>
    public static IReadOnlyList<BuiltFile> Read(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        return
        [
            .. text.Split('\n', StringSplitOptions.RemoveEmptyEntries)
                .Select(line => line.TrimEnd('\r').Split('\t'))
                .Where(parts => parts.Length == 4)
                .Select(parts => new BuiltFile(
                    parts[3],
                    parts[1] == WrittenWord,
                    parts[2] == Words[BuiltFileKind.Made] ? BuiltFileKind.Made : parts[2] == Words[BuiltFileKind.Unsaid] ? BuiltFileKind.Unsaid : BuiltFileKind.Own)),
        ];
    }
}
