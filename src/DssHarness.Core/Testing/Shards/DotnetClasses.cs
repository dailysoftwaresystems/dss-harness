namespace DssHarness.Core.Testing.Shards;

/// <summary>The units of a .NET runner's tests: a class each, over every assembly it is in.</summary>
internal static class DotnetClasses
{
    /// <summary>
    /// A unit for each class of <paramref name="tests"/>. Classes whose names differ by case alone are dealt as one: VSTest
    /// reads no difference in what it is given by name, so in two shards each would run the tests of both.
    /// </summary>
    /// <param name="tests">The tests of every assembly, each with its class.</param>
    public static IReadOnlyList<TestUnit> Of(IEnumerable<(string Class, ListedTest Test)> tests)
    {
        ArgumentNullException.ThrowIfNull(tests);

        var classes = tests.GroupBy(test => test.Class, test => test.Test, StringComparer.Ordinal).ToList();
        var alike = classes
            .GroupBy(named => named.Key, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Skip(1).Any())
            .ToDictionary(group => group.Key, group => group.First().Key, StringComparer.OrdinalIgnoreCase);

        return [.. classes.Select(named => new TestUnit(named.Key, [.. named]) { Together = alike.GetValueOrDefault(named.Key) })];
    }
}
