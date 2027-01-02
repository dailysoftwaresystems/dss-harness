using DssHarness.Core.Testing.Affected;

namespace DssHarness.Core.Testing.Shards;

/// <summary>The units of a .NET runner's tests: a class each, over every assembly it is in.</summary>
internal static class DotnetClasses
{
    /// <summary>
    /// A unit for each class of <paramref name="tests"/>. Classes whose names differ by case alone are dealt as one: VSTest
    /// reads no difference in what it is given by name, so in two shards each would run the tests of both. A step for each key
    /// a class shares (<see cref="Work.Step"/>).
    /// </summary>
    /// <param name="tests">The tests of every assembly, each with its class.</param>
    /// <param name="marks">
    /// What the marks of each assembly say of the classes it holds tests of (<see cref="DotnetMarks"/>), none where they are not
    /// asked: classes two of which never run beside each other are dealt as one, and one that runs beside nothing runs alone, with all it is dealt with.
    /// </param>
    public static IReadOnlyList<TestUnit> Of(IEnumerable<(string Class, ListedTest Test)> tests, IReadOnlyList<(DotnetMarks Marks, IEnumerable<string> Classes)>? marks = null)
    {
        ArgumentNullException.ThrowIfNull(tests);

        var classes = tests.GroupBy(test => test.Class, test => test.Test, StringComparer.Ordinal).ToList();
        var ties = new Ties();
        var alike = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var besideNothing = new HashSet<string>(StringComparer.Ordinal);

        foreach (var named in classes)
        {
            if (!alike.TryAdd(named.Key, named.Key))
            {
                ties.Tie(named.Key, alike[named.Key]);
            }
        }

        // What two assemblies name alike they never share: each runs in a process of its own.
        foreach (var (of, held) in marks ?? [])
        {
            var tiedBy = new Dictionary<string, string>(StringComparer.Ordinal);

            foreach (var name in held.Distinct(StringComparer.Ordinal))
            {
                var said = of.Of(name);

                if (said.BesideNothing)
                {
                    besideNothing.Add(name);
                }

                foreach (var key in said.Keys)
                {
                    Work.Step();

                    if (!tiedBy.TryAdd(key, name))
                    {
                        ties.Tie(name, tiedBy[key]);
                    }
                }
            }
        }

        var groups = classes.Select(named => named.Key).GroupBy(ties.Of, StringComparer.Ordinal).ToDictionary(group => group.Key, group => group.ToList(), StringComparer.Ordinal);
        var alone = besideNothing.Select(ties.Of).ToHashSet(StringComparer.Ordinal);

        return
        [
            .. classes.Select(named => new TestUnit(named.Key, [.. named])
            {
                Together = groups[ties.Of(named.Key)] is { Count: > 1 } group ? group[0] : null,
                Alone = alone.Contains(ties.Of(named.Key)),
            }),
        ];
    }

    /// <summary>
    /// The units of <paramref name="listing"/> that hold <paramref name="test"/>: the class that runs it, by the name a .NET
    /// runner lists a class by - its namespace and a dot, then the names of the types around it and its own, each after a
    /// <c>+</c> (<c>Alpha.Outer+Inner</c>) - and each it is listed as run with arguments: a generic class's types, an NUnit
    /// fixture's values (<see cref="Declared"/>). None where no type runs it, and none where the listing names the class
    /// nowhere.
    /// </summary>
    /// <param name="listing">A .NET runner's listing, its units classes.</param>
    /// <param name="test">A test the codebase graph says a change reaches.</param>
    public static IEnumerable<TestUnit> Holding(TestListing listing, AffectedTest test)
    {
        ArgumentNullException.ThrowIfNull(listing);
        ArgumentNullException.ThrowIfNull(test);

        return NameOf(test) is { } name ? Named(listing, name) : [];
    }

    /// <summary>The name <paramref name="unit"/>, a class, lists <paramref name="test"/> by: the class and the method; <see langword="null"/> of one code gives its name (<see cref="ITestShardStrategy.NameIn"/>).</summary>
    /// <param name="unit">The class.</param>
    /// <param name="test">A test it holds.</param>
    public static string? NameIn(TestUnit unit, AffectedTest test)
    {
        ArgumentNullException.ThrowIfNull(unit);
        ArgumentNullException.ThrowIfNull(test);

        return test.Name is { Length: > 0 } method ? $"{unit.Name}.{method}" : null;
    }

    /// <summary>The units of <paramref name="listing"/> of a class the projects <paramref name="lack"/> has taken whole declare (<see cref="ITestShardStrategy.OfProjects"/>).</summary>
    /// <param name="listing">A .NET runner's listing, its units classes.</param>
    /// <param name="lack">What was lacking, with the projects' types.</param>
    public static IEnumerable<TestUnit> OfProjects(TestListing listing, AffectedLack lack)
    {
        ArgumentNullException.ThrowIfNull(listing);
        ArgumentNullException.ThrowIfNull(lack);

        return Work.Each(lack.Types).SelectMany(type => Named(listing, NameOf(type.Scope, type.Types))).Distinct<TestUnit>(ReferenceEqualityComparer.Instance);
    }

    private static IEnumerable<TestUnit> Named(TestListing listing, string name) => ListingIndex.Keyed(listing, nameof(DotnetClasses), unit => [Declared(unit.Name)], name);

    /// <summary>
    /// The units of <paramref name="listing"/> that may be an NUnit fixture run under a name of its source's own
    /// (<c>[TestFixture(TestName = "eu")]</c>), which NUnit lists in the place of the class's after its namespace, or a case
    /// whose own name holds a dot (<c>[TestCase(TestName = "1.5 rounds")]</c>), which reads as a class of its own: of those
    /// told to hold no test the graph knows, each whose name begins with a class the changes reach a test of, or - where
    /// it begins with none the graph knows - with the namespace of one. None for a test of no framework but xUnit's and
    /// MSTest's, which list a class by its own name alone. A step for each test and each unit, and for each dot of a
    /// unit's name (<see cref="Work.Step"/>).
    /// </summary>
    /// <param name="listing">A .NET runner's listing, its units classes.</param>
    /// <param name="ask">What the changes reach there, and what else the graph knows.</param>
    public static IEnumerable<UntoldUnit> MayHold(TestListing listing, UntoldAsk ask)
    {
        ArgumentNullException.ThrowIfNull(listing);
        ArgumentNullException.ThrowIfNull(ask);

        var classes = new HashSet<TextSlice>();
        var scopes = new HashSet<TextSlice>();
        var anywhere = false;

        foreach (var test in ask.Reached)
        {
            Work.Step();

            if (test.Frameworks.Count > 0 && !test.Frameworks.Contains(Codebase.CodeTestFrameworks.NUnit, StringComparer.Ordinal))
            {
                continue;
            }

            if (NameOf(test) is { } name)
            {
                classes.Add(TextSlice.Of(name));
            }

            if (test.Scope is { Length: > 0 } scope)
            {
                scopes.Add(TextSlice.Of(scope));
            }
            else
            {
                anywhere = true;
            }
        }

        if (scopes.Count == 0 && !anywhere)
        {
            return [];
        }

        var known = new HashSet<TextSlice>();

        foreach (var test in ask.Reached.Concat(ask.Known))
        {
            Work.Step();

            if (NameOf(test) is { } name)
            {
                known.Add(TextSlice.Of(name));
            }
        }

        return
        [
            .. listing.Units
                .Where(unit => MayBe(Declared(unit.Name)))
                .Select(unit => new UntoldUnit(unit, "each is listed by a name of no class the codebase graph knows, as NUnit lists a fixture or a case given a name of its own: one listed by its class's name is told")),
        ];

        // Of the longest class the graph knows that it begins with, where it begins with one; else of a namespace, or of none.
        bool MayBe(string name)
        {
            Work.Step();

            var slices = new TextSlices(name);

            if (known.Contains(slices.Whole))
            {
                return false;
            }

            var within = anywhere;

            for (var dot = name.LastIndexOf('.'); dot > 0; dot = name.LastIndexOf('.', dot - 1))
            {
                Work.Step();

                var before = slices.Slice(0, dot);

                if (known.Contains(before))
                {
                    return classes.Contains(before);
                }

                within |= scopes.Contains(before);
            }

            return within;
        }
    }

    /// <summary>
    /// The class <paramref name="test"/> is run by, as source declares it, by its whole name - after a generic one's own a
    /// <c>`</c> and how many types it takes; <see langword="null"/> where no type is named.
    /// </summary>
    private static string? NameOf(AffectedTest test)
    {
        if (test.Types.Count == 0 || test.Types.Any(name => name.Length == 0))
        {
            return null;
        }

        return NameOf(test.Scope, test.Types);
    }

    private static string NameOf(string? scope, IReadOnlyList<string> types)
    {
        var type = string.Join('+', types);

        return scope is { Length: > 0 } ? $"{scope}.{type}" : type;
    }

    /// <summary>
    /// The class <paramref name="listed"/> names, as source declares it: what a runner prints of the arguments it runs the
    /// class with left out. NUnit prints a class's own name - each type around it before a <c>+</c> - with the types each
    /// generic one of them is given in angle brackets, commas between, and then the values its fixture is given in
    /// parentheses (<c>Ns.Outer&lt;Int32&gt;+Cart&lt;String,List&lt;Int32&gt;&gt;("eu",2)</c>; read of its own
    /// <c>TypeHelper.GetDisplayName</c>); reflection prints how many types after a <c>`</c> and which in square brackets. A
    /// name of C#'s holds none of these. Each character is read once.
    /// </summary>
    /// <param name="listed">A unit's name, as a .NET runner lists a class.</param>
    internal static string Declared(string listed)
    {
        ArgumentNullException.ThrowIfNull(listed);

        if (listed.AsSpan().IndexOfAny('(', '<', '[') < 0)
        {
            return listed;
        }

        var declared = new System.Text.StringBuilder(listed.Length);
        var (depth, angled, types) = (0, false, 0);

        foreach (var character in listed)
        {
            if (depth == 0 && character == '(')
            {
                break;
            }

            switch (character)
            {
                case '<' or '[':
                    if (depth++ == 0)
                    {
                        (angled, types) = (character == '<', 1);
                    }

                    break;

                case '>' or ']' when depth > 0:
                    if (--depth == 0 && angled)
                    {
                        declared.Append('`').Append(types.ToString(System.Globalization.CultureInfo.InvariantCulture));
                    }

                    break;

                case ',' when depth == 1:
                    types++;
                    break;

                default:
                    if (depth == 0)
                    {
                        declared.Append(character);
                    }

                    break;
            }
        }

        return declared.ToString();
    }

    /// <summary>The frameworks a runner of .NET's own runs - <c>dotnet test</c> on VSTest or Microsoft.Testing.Platform.</summary>
    public static IReadOnlyList<string> Frameworks { get; } = [Codebase.CodeTestFrameworks.XUnit, Codebase.CodeTestFrameworks.NUnit, Codebase.CodeTestFrameworks.MSTest];
}
