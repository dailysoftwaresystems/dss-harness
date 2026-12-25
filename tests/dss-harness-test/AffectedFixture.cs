namespace DssHarness.Tests;

/// <summary>How a change of a file leads to a test that names nothing in it: each way has its changes in the fixtures (<see cref="AffectedFixture"/>).</summary>
internal static class AffectedBy
{
    /// <summary>The test reads it by its path.</summary>
    public const string Path = "path";

    /// <summary>The test gives its name to a helper, which reads it.</summary>
    public const string Helper = "helper";

    /// <summary>The test reads the folder it is in.</summary>
    public const string Folder = "folder";

    /// <summary>The test reads what a pattern matches.</summary>
    public const string Pattern = "pattern";

    /// <summary>What the test runs holds it, and finds it by a name of its own or as a value.</summary>
    public const string Embedded = "embedded";

    /// <summary>The project copies it, and the test reads it where that puts it.</summary>
    public const string Copied = "copied";

    /// <summary>What the test reads, or how its project is built, names it.</summary>
    public const string Link = "link";

    /// <summary>It is the project's own file.</summary>
    public const string Project = "project";
}

/// <summary>A change of one file of a tree, and the one test it selects.</summary>
/// <param name="By">How it leads to that test: one of <see cref="AffectedBy"/>.</param>
/// <param name="Path">The file.</param>
/// <param name="Test">The test: its file, a space and its name; <see langword="null"/> for a file that leads to none.</param>
/// <param name="Bound">
/// Whether what leads to the test is bound by its language or its build - an import, an <c>#embed</c>, a project - so the change
/// selects it; else a text that may be a path, or a name, leads there, which the graph shows and which selects none.
/// </param>
internal sealed record AffectedChange(string By, string Path, string? Test, bool Bound = false);

/// <summary>
/// What a change of one kind of file the graph reads selects: one for each implementation, found by its type, so a kind
/// without one is a failing test (<see cref="CodebaseAffectedFixtureTests"/>).
/// </summary>
internal abstract class AffectedFixture
{
    /// <summary>Every fixture, by its language.</summary>
    public static IReadOnlyList<AffectedFixture> All { get; } =
    [
        .. typeof(AffectedFixture).Assembly.GetTypes()
            .Where(type => !type.IsAbstract && type.IsAssignableTo(typeof(AffectedFixture)))
            .Select(type => (AffectedFixture)Activator.CreateInstance(type)!)
            .OrderBy(fixture => fixture.Language, StringComparer.Ordinal),
    ];

    /// <summary>The name of the implementation that reads its kind of file.</summary>
    public abstract string Language { get; }

    /// <summary>A file of its kind, by its name alone.</summary>
    public abstract (string Name, string Text) Sample { get; }

    /// <summary>
    /// A tree in which what files of its kind say leads from a file to its test - code that reads files, a document or
    /// data that names one, a project - none of it for a kind that says nothing the graph reads.
    /// </summary>
    public virtual IReadOnlyList<(string Path, string Text)> Files => [];

    /// <summary>The changes of that tree.</summary>
    public virtual IReadOnlyList<AffectedChange> Changes => [];
}

/// <summary>
/// A language of code: what its code reads, in each way it can, leads to its test - or, of a kind of file that holds no test,
/// to the test that makes what does - and selects it only where the language binds the file (<see cref="Binds"/>). Each test reads in one way alone, and one reads nothing.
/// </summary>
internal abstract class AffectedCodeFixture : AffectedFixture
{
    /// <inheritdoc/>
    public sealed override IReadOnlyList<(string Path, string Text)> Files =>
    [
        ("data/path.json", "{}\n"),
        ("data/helper.json", "{}\n"),
        ("data/folder/read.json", "{}\n"),
        ("data/folder/kept.json", "{}\n"),
        ("data/pattern/read.txt", "read\n"),
        ("data/pattern/kept.txt", "kept\n"),
        ("data/pattern/other.md", "# Other\n"),
        ("data/embedded.json", "{}\n"),
        ("data/other.json", "{}\n"),
        .. Code,
    ];

    /// <inheritdoc/>
    public sealed override IReadOnlyList<AffectedChange> Changes =>
    [
        new(AffectedBy.Path, "data/path.json", Test(AffectedBy.Path)),
        new(AffectedBy.Path, "data/other.json", null),
        new(AffectedBy.Helper, "data/helper.json", Test(AffectedBy.Helper)),
        new(AffectedBy.Folder, "data/folder/read.json", Test(AffectedBy.Folder)),
        new(AffectedBy.Pattern, "data/pattern/read.txt", Test(AffectedBy.Pattern)),
        new(AffectedBy.Pattern, "data/pattern/other.md", null),
        new(AffectedBy.Embedded, "data/embedded.json", Embeds ? Test(AffectedBy.Embedded) : null, Binds),
    ];

    /// <summary>Whether what is built of its files can hold others.</summary>
    protected virtual bool Embeds => true;

    /// <summary>Whether its language itself takes in what it embeds, by an import or an <c>#embed</c>, rather than its code by a name.</summary>
    protected virtual bool Binds => false;

    /// <summary>Its code and its tests. A helper puts the name its caller gives it after where the program runs, which no code says.</summary>
    protected abstract IReadOnlyList<(string Path, string Text)> Code { get; }

    /// <summary>The test that reads a file in the way <paramref name="by"/> says, as a change names it.</summary>
    /// <param name="by">One of <see cref="AffectedBy"/>.</param>
    protected abstract string Test(string by);

    /// <summary><paramref name="by"/> as a name of a declaration begins or goes on: <c>Path</c>.</summary>
    /// <param name="by">One of <see cref="AffectedBy"/>.</param>
    protected static string Named(string by) => char.ToUpperInvariant(by[0]) + by[1..];
}

/// <summary>A kind of document or data: what a file names that a test reads by its path, a text of the test's, which selects none.</summary>
internal abstract class AffectedLinkFixture : AffectedFixture
{
    /// <inheritdoc/>
    public sealed override IReadOnlyList<(string Path, string Text)> Files =>
    [
        ($"docs/{From.Name}", From.Text),
        ($"docs/{To.Name}", To.Text),
        ("docs/other.txt", "other\n"),
        ("tests/LinkTests.cs", $$"""
            public class LinkTests
            {
                [Fact] public void Reads() { System.IO.File.ReadAllText("docs/{{From.Name}}"); }
                [Fact] public void Nothing() { }
            }
            """),
    ];

    /// <inheritdoc/>
    public sealed override IReadOnlyList<AffectedChange> Changes =>
    [
        new(AffectedBy.Link, $"docs/{To.Name}", ToReaches),
        new(AffectedBy.Link, "docs/other.txt", null),
    ];

    /// <summary>
    /// The test a change of <see cref="To"/> leads to: the one that reads <see cref="From"/>, which takes in what it names -
    /// but where <see cref="From"/> only links to it, as a document does, and what reads it reads its own text alone.
    /// </summary>
    protected virtual string? ToReaches => "tests/LinkTests.cs Reads";

    /// <summary>A file of its kind, by its name alone, that names <see cref="To"/>.</summary>
    protected abstract (string Name, string Text) From { get; }

    /// <summary>The file beside it that it names, by its name alone.</summary>
    protected abstract (string Name, string Text) To { get; }
}

/// <summary>A kind of project: its own file, and a file it is built or tested with, are each of its tests' and of no other project's.</summary>
internal abstract class AffectedProjectFixture : AffectedFixture
{
    /// <inheritdoc/>
    public sealed override IReadOnlyList<(string Path, string Text)> Files =>
    [
        ($"a/{Of("A").Name}", Of("A").Text),
        ($"b/{Of("B").Name}", Of("B").Text),
        BuiltWith,
        .. Tests,
        .. Other.Files,
    ];

    /// <inheritdoc/>
    public sealed override IReadOnlyList<AffectedChange> Changes =>
    [
        new(AffectedBy.Project, $"a/{Of("A").Name}", Test("A"), Bound: true),
        new(AffectedBy.Project, $"b/{Of("B").Name}", Test("B"), Bound: true),
        new(AffectedBy.Link, BuiltWith.Path, Test("A"), Bound: true),
        .. Other.Changes,
    ];

    /// <summary>The project's file, by its name alone, of the project in <c>a/</c>, for <c>A</c>, and of the one in <c>b/</c>, for <c>B</c>.</summary>
    /// <param name="project">One of those.</param>
    protected abstract (string Name, string Text) Of(string project);

    /// <summary>A file <c>a/</c>'s project is built or tested with.</summary>
    protected abstract (string Path, string Text) BuiltWith { get; }

    /// <summary>The files of the projects' tests, one test in each project.</summary>
    protected abstract IReadOnlyList<(string Path, string Text)> Tests { get; }

    /// <summary>What else its kind of project does with files: those, and their changes.</summary>
    protected virtual (IReadOnlyList<(string Path, string Text)> Files, IReadOnlyList<AffectedChange> Changes) Other => ([], []);

    /// <summary>The test of the project <paramref name="project"/> says, as a change names it.</summary>
    /// <param name="project">One of those <see cref="Of"/> is asked of.</param>
    protected abstract string Test(string project);
}
