namespace DssHarness.Tests;

/// <summary>
/// What the runners a leg's tests are sharded over really printed and wrote (<c>fixtures/shards</c>): captured with .NET
/// SDK 10.0.115 and 11.0.100, xUnit 2.9.3 on VSTest, xUnit v3 3.2.2 and 4.0.2, ctest 4.3.2, vitest 4.1.12, Playwright
/// 1.65.1 and jest 30.5.2 on Node.js 22.12.0, Dart's <c>test</c> 1.31.1 on Dart 3.11.1, Flutter 3.47.2, and PHPUnit 13.4.8
/// and 10.5.67 on PHP 8.4.28, with the machine's paths and names taken out. Of GoogleTest and Catch2 none is captured yet,
/// and the tests of what they write wait for it (<see cref="ShardCapturesTests"/>).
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
