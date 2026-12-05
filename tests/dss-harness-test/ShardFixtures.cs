namespace DssHarness.Tests;

/// <summary>
/// What the runners a leg's tests are sharded over really printed and wrote (<c>fixtures/shards</c>): captured with .NET
/// SDK 10.0.115 and 11.0.100, xUnit 2.9.3 on VSTest, xUnit v3 3.2.2 and 4.0.2, ctest 4.3.2, vitest 4.1.12, Playwright
/// 1.65.1 and jest 30.5.2 on Node.js 22.12.0, Dart's <c>test</c> 1.31.1 on Dart 3.11.1, Flutter 3.47.2, PHPUnit 13.4.8
/// and 10.5.67 on PHP 8.4.28, GoogleTest 1.18.0, Catch2 3.16.1, doctest 2.5.3 and Boost.Test 1.92.0 built by MSVC 14.52,
/// Mocha 12.0.3, Jasmine 7.0.0 and <c>node --test</c> on Node.js 22.12.0, Pest 5.3.7 on PHPUnit 13.4.7 and PHP 8.4.28, and
/// pytest 9.2.0 on Python 3.14.3, with the machine's paths and names taken out (<see cref="ShardCapturesTests"/>).
/// </summary>
internal static class ShardFixtures
{
    /// <summary>Where the captures are.</summary>
    public static string Folder => Path.Combine(Prose.RepositoryRoot(), "tests", "dss-harness-test", "fixtures", "shards");

    /// <summary>A capture's path.</summary>
    /// <param name="below">Its runner's directory, and its name there.</param>
    public static string PathOf(params string[] below) => Path.Combine([Folder, .. below]);

    /// <summary>A capture's text.</summary>
    /// <param name="below">Its runner's directory, and its name there.</param>
    public static string Text(params string[] below) => File.ReadAllText(PathOf(below));
}
