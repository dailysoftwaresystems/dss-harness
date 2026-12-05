using DssHarness.Core.Testing.Affected;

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

    /// <summary>
    /// The unit of <paramref name="listing"/> that holds <paramref name="test"/>: the class that runs it, by the name a .NET
    /// runner lists a class by - its namespace and a dot, then the names of the types around it and its own, each after a
    /// <c>+</c> (<c>Alpha.Outer+Inner</c>). None where no type runs it, and none where a name is of a generic type, whose
    /// arguments the runner prints and the graph does not: the strategy cannot tell which unit runs it, a doubt. None too
    /// where the listing holds the class run with arguments - an NUnit fixture given them, listed with them after its name
    /// (<c>Ns.Cart("eu")</c>): how NUnit names every instance of such a fixture is not read here from NUnit itself, so which
    /// of the class's units run the test is not told, a doubt that runs the leg whole.
    /// </summary>
    /// <param name="listing">A .NET runner's listing, its units classes.</param>
    /// <param name="test">A test the codebase graph says a change reaches.</param>
    public static IEnumerable<TestUnit> Holding(TestListing listing, AffectedTest test)
    {
        ArgumentNullException.ThrowIfNull(listing);
        ArgumentNullException.ThrowIfNull(test);

        if (test.Types.Count == 0 || test.Types.Any(name => name.Length == 0 || name.IndexOfAny(Generic) >= 0))
        {
            return [];
        }

        var type = string.Join('+', test.Types);
        var name = test.Scope is { Length: > 0 } scope ? $"{scope}.{type}" : type;

        return ListingIndex.Keyed(listing, nameof(DotnetClasses), Given, name).Any() ? [] : ListingIndex.Named(listing, name);

        // A class run with arguments, by its name before them: a name of C#'s holds no parenthesis.
        static IEnumerable<string> Given(TestUnit unit)
            => unit.Name.IndexOf('(', StringComparison.Ordinal) is var open and > 0 ? [unit.Name[..open]] : [];
    }

    /// <summary>What a type's name holds that a runner prints of it otherwise than the graph names it: its arguments, its arity.</summary>
    private static readonly char[] Generic = ['<', '>', '`', '[', ']', '+', '.'];

    /// <summary>The frameworks a runner of .NET's own runs - <c>dotnet test</c> on VSTest or Microsoft.Testing.Platform.</summary>
    public static IReadOnlyList<string> Frameworks { get; } = [Codebase.CodeTestFrameworks.XUnit, Codebase.CodeTestFrameworks.NUnit, Codebase.CodeTestFrameworks.MSTest];
}
