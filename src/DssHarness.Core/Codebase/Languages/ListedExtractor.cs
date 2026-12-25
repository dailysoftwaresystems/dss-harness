namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// The fallback: every file no other implementation claims is a node of the graph, with its size and its lines, so an
/// agent finds it by its name and knows how large it is before it reads it - and nothing in it is read. Where its name
/// says it is code, or what a build or a generator is told by, its extract says in which language
/// (<see cref="FileExtract.Unread"/>, <see cref="UnreadCodeFiles"/>): what it declares, uses and tests is nothing the graph
/// can say.
/// </summary>
public sealed class ListedExtractor : ICodeGraphExtractor
{
    /// <summary>
    /// How the name of a snapshot a test runner finds by the name of its test ends - with a <see cref="UnreadCodeFiles.Any"/>
    /// where at least one character comes before - as the <c>snapshots</c> limit says them: data, which nothing is seen to
    /// read, whatever its first line says. The one list of them: the limit's words, the first-line rule and help read it.
    /// </summary>
    internal static IReadOnlyList<string> Snapshots { get; } = [".snap", "*.verified.txt"];

    /// <inheritdoc/>
    IReadOnlyList<string> ICodeGraphExtractor.Snapshots => Snapshots;

    /// <summary>Whether a file named <paramref name="name"/> is a snapshot (<see cref="Snapshots"/>), its case aside.</summary>
    /// <param name="name">The file's name, without its directory.</param>
    internal static bool IsSnapshot(string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        return Snapshots.Any(snapshot => snapshot.TrimStart(UnreadCodeFiles.Any) is var ends && name.Length > ends.Length && name.EndsWith(ends, StringComparison.OrdinalIgnoreCase));
    }

    /// <inheritdoc/>
    public string Language => "listed";

    /// <inheritdoc/>
    public int Version => 2;

    /// <inheritdoc/>
    public CodeGraphClaims Claims => CodeGraphClaims.OfFallback;

    /// <inheritdoc/>
    public bool Outlines => false;

    /// <inheritdoc/>
    public CodeGraphExtractorHelp Help { get; } = new(
        "every file no other implementation claims: a node with its size and its lines, nothing in it read - and, where its name says it, or the program a file with no extension, or with one that says no language, names on its first line (#!), the language of code no implementation reads: a program's (Java, Go with go.mod, go.work and go.sum, Rust with Cargo.toml and Cargo.lock, Ruby, F#, Swift and the rest), a script's and a query's (shell, PowerShell, batch, SQL), a shader's, a build's (CMake, Make, Gradle, Bazel, Docker, Terraform, .sln and the MSBuild projects nothing else reads), a schema's, a grammar's or a template's that code is made from (Protocol Buffers, GraphQL, ANTLR, T4, Jinja), a component's (Svelte, Astro, MDX), a notebook's, or a test's (Gherkin, Bats, Robot Framework). A change of one may change any test of the tree, so the tests it affects are every test of a leg, but where code the graph reads names the file: then they are what follows from that code. A text, a document, data, an image, a font, a licence and any other lock file change only the tests of what reads them",
        [
            ("contents", "anything inside such a file: an agent reads it whole, or searches it"),
            ("unnamed-code", "code under a name and an extension other files are known by too - a .txt, a .conf, a .template - or under none, either with no #! line, and code of a language the graph is told not to read: nothing says what it is"),
            ("snapshots", $"a snapshot a test runner finds by the name of its test ({string.Join(", ", Snapshots)}): data, which nothing is seen to read, whatever its first line says"),
        ]);

    /// <inheritdoc/>
    /// <remarks>
    /// The rule of the language of code no implementation reads that the file is in, as its name says it, or, where its name
    /// says none, as its first line does (<see cref="UnreadCodeFiles.NameCaseOf"/>).
    /// </remarks>
    public NameCase NameCaseOf(string path, CodeText? text = null) => UnreadCodeFiles.NameCaseOf(path, text);

    /// <inheritdoc/>
    public FileExtract Extract(CodeFileInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        return UnreadCodeFiles.LanguageOf(input) is { } language ? new FileExtract([]) { Unread = language } : FileExtract.Empty;
    }
}
