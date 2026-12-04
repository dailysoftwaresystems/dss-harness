namespace DssHarness.Core.Results;

/// <summary>A test a structured results file says was reported, whatever it came to: passed, red, skipped or disabled.</summary>
/// <param name="Name">The test, or the method of it where <paramref name="Class"/> says the class.</param>
/// <param name="Class">The class it is of; <see langword="null"/> where the file names none beside it.</param>
/// <param name="Seconds">How long it took; <see langword="null"/> where the file says nothing that is a time.</param>
/// <param name="Ran">Whether it ran: false where the file says it was skipped, disabled, or left for a run that asks for it by name.</param>
public sealed record ReportedTest(string Name, string? Class, double? Seconds, bool Ran = true)
{
    /// <summary>The test by its class and its name, where it has a class.</summary>
    public string Full => Class is null ? Name : $"{Class}.{Name}";

    /// <summary>
    /// What a runner that lists each test by its class and its name may have listed it by: <see cref="Full"/>, or, where
    /// it has no class, its name twice, which a JUnit report of a test named as its class is holds no differently.
    /// </summary>
    public IEnumerable<string> Fulls => Class is null ? [Name, $"{Name}.{Name}"] : [Full];

    /// <summary>
    /// The source file that holds it, for the runners whose tests are told by it - jest's family, Playwright and Dart - as
    /// the results file names it, whole where that says what it is below; <see langword="null"/> for every other.
    /// </summary>
    public string? Source { get; init; }

    /// <summary>The one of its runner's projects it ran in, which may have no name; <see langword="null"/> where the file says none.</summary>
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
    /// many: unlike the digest, which keeps the first of them for a model to read, nothing here is cut.
    /// </summary>
    public bool Red { get; init; }
}
