using System.Text.Json;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Results;

namespace DssHarness.Core.Build;

/// <summary>
/// What the tests of one project are held to where they run without building it: what its last build in a build directory
/// came to, what it was given, and what said which tests there were to build. Kept for each project apart, beside the
/// record of the directory (<see cref="BuildRecord"/>): several can be built in one, and what another's build came to says
/// nothing of what this one's made. Gone with the directory where a build starts from clean.
/// </summary>
/// <param name="Project">The project's name, for whoever reads the file.</param>
/// <param name="Given">
/// What the build was given, by its name and the hash of what it was, as <see cref="BuildRecord.Given"/> holds it, and what
/// it was asked to build.
/// </param>
internal sealed record BuildProof(string Project, IReadOnlyDictionary<string, string> Given)
{
    /// <summary>What a build directory calls the directory these are kept in, which is no part of what a build leaves.</summary>
    internal const string DirectoryName = ".harness-builds";

    /// <summary>What <see cref="Given"/> calls what the build was asked to build.</summary>
    internal const string Asked = "what it builds";

    /// <summary>What ends the name of the file each is kept in.</summary>
    private const string Kind = ".json";

    /// <summary>What the build came to, as the ledger displays it; <see langword="null"/> until it finishes.</summary>
    public string? Verdict { get; init; }

    /// <summary>
    /// Whether something in the directory has been removed since (<see cref="Remove"/>), which what it made can be: a later
    /// build of another project makes again no more than that one's.
    /// </summary>
    public bool Removed { get; init; }

    /// <summary>
    /// The content hash, by path, of each file that said which tests there were to build
    /// (<see cref="IBuildAdapter.DefinitionKinds"/>), what one of them brought in (<see cref="MadeImports"/>) among them, as
    /// the build began; <see langword="null"/> where they could not be told.
    /// </summary>
    public IReadOnlyDictionary<string, string>? Defined { get; init; }

    /// <summary>
    /// What each file the configure of a CMake build read held, as <see cref="BuildRecord.Configured"/> holds it for the
    /// last build in the directory, which can be another project's; <see langword="null"/> where that is not known.
    /// </summary>
    public IReadOnlyDictionary<string, string>? Configured { get; init; }

    /// <summary>
    /// Why what a CMake build made is not its leg's alone, as a sentence that follows another
    /// (<see cref="IBuildService.NotKept"/>); <see langword="null"/> where it is.
    /// </summary>
    public string? NotKept { get; init; }

    /// <summary>Writes it into <paramref name="buildDirectory"/>, over the one of the same project there, through no link.</summary>
    /// <param name="fileSystem">Writes it.</param>
    /// <param name="treeRoot">The tree the build directory is below.</param>
    /// <param name="buildDirectory">The build directory.</param>
    /// <exception cref="IOException">It could not be written.</exception>
    public void Write(IFileSystem fileSystem, string treeRoot, string buildDirectory)
        => WriteTo(fileSystem, treeRoot, FileOf(buildDirectory, Project));

    /// <summary>
    /// The one of <paramref name="project"/> in <paramref name="buildDirectory"/>, or <see langword="null"/> where there is
    /// none, or it cannot be read: nothing then says what its build came to.
    /// </summary>
    /// <param name="fileSystem">Reads it.</param>
    /// <param name="treeRoot">The tree the build directory is below.</param>
    /// <param name="buildDirectory">The build directory.</param>
    /// <param name="project">The project's name.</param>
    public static BuildProof? Of(IFileSystem fileSystem, string treeRoot, string buildDirectory, string project)
        => Read(fileSystem, treeRoot, FileOf(buildDirectory, project));

    /// <summary>
    /// Says of each in <paramref name="buildDirectory"/> that something there has been removed, before it is: so a stop in
    /// between leaves none that says otherwise. One that cannot be read says nothing, and goes.
    /// </summary>
    /// <param name="fileSystem">Reads and writes them.</param>
    /// <param name="treeRoot">The tree the build directory is below.</param>
    /// <param name="buildDirectory">The build directory.</param>
    /// <exception cref="IOException">One could not be written, or removed.</exception>
    /// <exception cref="UnauthorizedAccessException">This process may not write one, or remove it.</exception>
    public static void Remove(IFileSystem fileSystem, string treeRoot, string buildDirectory)
    {
        var directory = Path.Combine(buildDirectory, DirectoryName);

        foreach (var file in fileSystem.IsDirectoryOrUnlooked(directory) ? fileSystem.EnumerateFiles(directory, recursive: false).ToList() : [])
        {
            if (Path.GetExtension(file) != Kind)
            {
                continue;
            }

            if (Read(fileSystem, treeRoot, file) is { } proof)
            {
                (proof with { Removed = true }).WriteTo(fileSystem, treeRoot, file);
            }
            else
            {
                UnfollowedFiles.Delete(fileSystem, treeRoot, file);
            }
        }
    }

    /// <summary>How many projects have a build said in <paramref name="buildDirectory"/>.</summary>
    /// <param name="fileSystem">Lists them.</param>
    /// <param name="buildDirectory">The build directory.</param>
    internal static int CountIn(IFileSystem fileSystem, string buildDirectory)
        => Path.Combine(buildDirectory, DirectoryName) is var directory && fileSystem.IsDirectoryOrUnlooked(directory) ? fileSystem.EnumerateFiles(directory, recursive: false).Count(file => Path.GetExtension(file) == Kind) : 0;

    /// <summary>Whether each project's last build in <paramref name="buildDirectory"/> passed, and none has removed what it made since; not where nothing says so.</summary>
    /// <param name="fileSystem">Reads them.</param>
    /// <param name="treeRoot">The tree the build directory is below.</param>
    /// <param name="buildDirectory">The build directory.</param>
    internal static bool Passed(IFileSystem fileSystem, string treeRoot, string buildDirectory)
        => Path.Combine(buildDirectory, DirectoryName) is var directory && fileSystem.IsDirectoryOrUnlooked(directory)
            && fileSystem.EnumerateFiles(directory, recursive: false).Where(file => Path.GetExtension(file) == Kind).Select(file => Read(fileSystem, treeRoot, file)).ToList() is { Count: > 0 } proofs
            && proofs.TrueForAll(proof => proof is { Removed: false, Verdict: { } verdict } && verdict == Verdicts.Display(LegVerdict.Passed));

    private static string FileOf(string buildDirectory, string project)
        => Path.Combine(buildDirectory, DirectoryName, FileContentHash.OfText(project.ToUpperInvariant())[..16] + Kind);

    private static BuildProof? Read(IFileSystem fileSystem, string treeRoot, string file)
    {
        try
        {
            using var stream = UnfollowedFiles.OpenRead(fileSystem, treeRoot, file);

            return JsonSerializer.Deserialize<BuildProof>(stream, JsonStateFile.Options);
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex) || ex is JsonException)
        {
            return null;
        }
    }

    private void WriteTo(IFileSystem fileSystem, string treeRoot, string file)
        => UnfollowedFiles.Write(fileSystem, treeRoot, file, stream => JsonSerializer.Serialize(stream, this, JsonStateFile.Options));
}
