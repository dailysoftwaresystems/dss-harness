namespace DssHarness.Core.Results;

/// <summary>A test a structured results file says was reported, whatever it came to: passed, red, skipped or disabled.</summary>
/// <param name="Name">The test, or the method of it where <paramref name="Class"/> says the class.</param>
/// <param name="Class">The class it is of; <see langword="null"/> where the file names none beside it.</param>
/// <param name="Seconds">How long it took; <see langword="null"/> where the file says nothing that is a time.</param>
public sealed record ReportedTest(string Name, string? Class, double? Seconds)
{
    /// <summary>The test by its class and its name, where it has a class.</summary>
    public string Full => Class is null ? Name : $"{Class}.{Name}";
}
