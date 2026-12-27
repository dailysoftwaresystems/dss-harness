namespace DssHarness.Core.Results;

/// <summary>A test a structured results file says was reported, whatever it came to: passed, red, skipped or disabled.</summary>
/// <param name="Name">The test, or the method of it where <paramref name="Class"/> says the class, as the file writes it.</param>
/// <param name="Class">The class it is of, as the file writes it beside the name; <see langword="null"/> where the file names none.</param>
/// <param name="Seconds">How long it took; <see langword="null"/> where the file says nothing that is a time.</param>
/// <param name="Ran">Whether it ran: false where the file says it was skipped, disabled, or left for a run that asks for it by name.</param>
public sealed record ReportedTest(string Name, string? Class, double? Seconds, bool Ran = true)
{
    /// <summary>What parts a file from the test in it, and a project from its file, in a test's whole name: as Playwright's own lines part them.</summary>
    public const string Parts = " › ";

    /// <summary>
    /// The test's whole name, the one it is told and looked up by: its class and its name where it has a class; else, where
    /// the file says which source file holds it, that file and its name, for two files may share a title, behind the
    /// project it ran in where that has a name; else its name. A file's own word (<see cref="Loaded"/>), and a test whose
    /// name is its file, is its name alone.
    /// </summary>
    public string Full => Class is null && !Loaded && Source is { } source && source != Name ? FilePrefix(Project, source) + Name : Joined;

    /// <summary>The test as the results file itself names it, whatever file holds it: its class and its name where it has a class, else its name.</summary>
    public string Joined => Class is null ? Name : $"{Class}.{Name}";

    /// <summary>
    /// What a runner that lists each test by its class and its name may have listed it by: <see cref="Joined"/>, or, where
    /// it has no class, its name twice, which a JUnit report of a test named as its class is holds no differently.
    /// </summary>
    public IEnumerable<string> Fulls => Class is null ? [Name, $"{Name}.{Name}"] : [Joined];

    /// <summary>What stands before a test's own name in its whole name (<see cref="Full"/>) where its file is part of it.</summary>
    /// <param name="project">The project it ran in; empty or <see langword="null"/> where it has no name.</param>
    /// <param name="source">The file that holds it.</param>
    public static string FilePrefix(string? project, string source)
        => string.IsNullOrEmpty(project) ? source + Parts : $"[{project}]{Parts}{source}{Parts}";

    /// <summary>
    /// The source file that holds it, for the runners whose tests are told by it - jest's family, Playwright and Dart - as
    /// the results file names it, whole where that says what it is below; <see langword="null"/> for every other.
    /// </summary>
    public string? Source { get; init; }

    /// <summary>The one of its runner's projects it ran in - of a TRX, the name of the program that holds it - which may have no name; <see langword="null"/> where the file says none.</summary>
    public string? Project { get; init; }

    /// <summary>
    /// Whether this is no test, but the file's word that <see cref="Source"/> was loaded, with what that took beside its
    /// tests - a source file none of whose tests was chosen is reported by nothing else - or, red, its word of a failure it
    /// names no test by: what the file set up or tore down threw (a hook of Mocha's).
    /// </summary>
    public bool Loaded { get; init; }

    /// <summary>
    /// Whether the file says it did not pass - it failed, errored, timed out or crashed, or, where the form says it of a
    /// source file's loading (Dart's), that loading failed - by the same rule a reader of the form's failures gathers a
    /// failure by, where the form has one; false for one that passed, was skipped or did not run. Each is named, however
    /// many: as in the digest, nothing here is cut.
    /// </summary>
    public bool Red { get; init; }

    /// <summary>
    /// Whether the file names what stood inside a test by the test's name, a <c>/</c> and its own, as Catch2 writes a section
    /// and doctest a subcase in a JUnit report: its <see cref="Name"/> may then be no test's, but begin with one's.
    /// </summary>
    public bool Within { get; init; }

    /// <summary>
    /// What a runner that lists each test by its name may have listed it by: its <see cref="Name"/>, then, where that may
    /// begin with the test's (<see cref="Within"/>), what stands before each <c>/</c> of it, the longest first.
    /// </summary>
    public IEnumerable<string> Names
    {
        get
        {
            yield return Name;

            for (var at = Within ? Name.LastIndexOf('/') : -1; at > 0; at = Name.LastIndexOf('/', at - 1))
            {
                yield return Name[..at];
            }
        }
    }

    /// <summary>What it came to: red where the file says so, whether or not it says it ran, and skipped where it did not run.</summary>
    public TestOutcome Outcome => Red ? TestOutcome.Failed : Ran ? TestOutcome.Passed : TestOutcome.Skipped;
}
