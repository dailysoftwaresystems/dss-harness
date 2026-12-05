namespace DssHarness.Core.Codebase.Languages;

/// <summary>What a macro of a C++ test framework declares.</summary>
internal enum CFamilyTestForm
{
    /// <summary>A test, its body after the macro: <c>TEST(StackTest, Pops) { ... }</c>.</summary>
    Test,

    /// <summary>A test that runs a function declared elsewhere: <c>METHOD_AS_TEST_CASE(Stack::pops, "pops")</c>, <c>BOOST_TEST_CASE(&amp;pops)</c>.</summary>
    Registers,

    /// <summary>A function for such a test to run, its body after the macro: <c>BOOST_TEST_CASE_TEMPLATE_FUNCTION(pops, T) { ... }</c>.</summary>
    Defines,

    /// <summary>
    /// What the tests of one name, in whatever file, are made cases with - values, types, and what names them:
    /// <c>INSTANTIATE_TEST_SUITE_P(Small, PrimeTest, Values(2, 3));</c>.
    /// </summary>
    Gives,

    /// <summary>A suite whose tests are in the braces after the macro: doctest's <c>TEST_SUITE("stack") { ... }</c>.</summary>
    Holds,

    /// <summary>A suite that every test after the macro is in, as far as its end: <c>BOOST_AUTO_TEST_SUITE(stack)</c>.</summary>
    Begins,

    /// <summary>The end of the suite begun last.</summary>
    Ends,

    /// <summary>What says more of the test or the suite whose macro comes next: <c>BOOST_TEST_DECORATOR(* label("slow"))</c>.</summary>
    Decorates,

    /// <summary>What the whole program's tests are run with: <c>BOOST_TEST_GLOBAL_FIXTURE(Database);</c>.</summary>
    Global,

    /// <summary>Nothing that runs, and nothing to read: <c>FRIEND_TEST(StackTest, Pops);</c>.</summary>
    Nothing,
}

/// <summary>
/// One macro of a C++ test framework: what it declares, and which of its arguments says what - each by its place among
/// them, -1 where none does.
/// </summary>
/// <param name="Form">What it declares.</param>
/// <param name="Frameworks">The frameworks that have it.</param>
internal sealed record CFamilyTestMacro(CFamilyTestForm Form, IReadOnlyList<string> Frameworks)
{
    /// <summary>Whether the name alone does not say whose the macro is: several of <see cref="Frameworks"/> have it, or a framework that is none of them, or a project's own code may.</summary>
    public bool Common { get; init; }

    /// <summary>The argument that is GoogleTest's suite: a name, written before the test's own.</summary>
    public int Suite { get; init; } = -1;

    /// <summary>The argument that names what the macro declares: a name, or a text where it is <see cref="Titled"/>.</summary>
    public int Name { get; init; } = -1;

    /// <summary>Whether <see cref="Name"/> is a text, as Catch2 and doctest name their tests.</summary>
    public bool Titled { get; init; }

    /// <summary>Whether it declares a scenario: each runner prints something of its own before that text (<see cref="CFamilyTests.Printed"/>).</summary>
    public bool Scenario { get; init; }

    /// <summary>Whether the argument after <see cref="Name"/> is the text of its tags.</summary>
    public bool Tagged { get; init; }

    /// <summary>The argument that is the type the body is a member of a type built on.</summary>
    public int Fixture { get; init; } = -1;

    /// <summary>The argument that is the function a test runs.</summary>
    public int Function { get; init; } = -1;

    /// <summary>The argument that declares the names the body is compiled with, once for each type it is given.</summary>
    public int Types { get; init; } = -1;

    /// <summary>The name the framework itself gives each of those types; <see langword="null"/> where it gives none.</summary>
    public string? TypeName { get; init; }

    /// <summary>The first of the arguments that each name a value the body is given.</summary>
    public int Values { get; init; } = -1;

    /// <summary>Whether a runner makes several cases of it.</summary>
    public bool Cases { get; init; }

    /// <summary>The argument that names both the tests that are made cases and what they are made cases with (<see cref="CFamilyTestForm.Gives"/>).</summary>
    public int Shared { get; init; } = -1;

    /// <summary>The first argument that is code to read, as each after it is unless it is one of those above; none is where no argument is so far on.</summary>
    public int Code { get; init; } = int.MaxValue;

    /// <summary>Whether the argument at <paramref name="place"/> is code to read.</summary>
    /// <param name="place">Its place among the macro's arguments.</param>
    public bool Reads(int place)
        => place >= Code && place != Fixture && place != Function && place != Types && place != Shared && (Values < 0 || place < Values);
}

/// <summary>
/// The macros of C++'s test frameworks - GoogleTest, Catch2, doctest and Boost.Test - by their names, and what tells
/// which framework a file uses where a name alone does not: a header it includes, and the names only one of them has.
/// What a macro's arguments and its body say is <see cref="CFamilyReading"/>'s to read.
/// </summary>
internal static class CFamilyTests
{
    /// <summary>The names of Catch2's macros that are no test's, and that doctest has none of.</summary>
    private static readonly HashSet<string> OfCatch2Alone = new(StringComparer.Ordinal)
    {
        "REQUIRE_THAT", "CHECK_THAT", "DYNAMIC_SECTION", "UNSCOPED_INFO", "GENERATE", "GENERATE_COPY", "GENERATE_REF",
    };

    /// <summary>What each framework's runner prints before a scenario's text: doctest's begins with two spaces, which put it in line with the scenario's steps.</summary>
    private static readonly Dictionary<string, string> Scenarios = new(StringComparer.Ordinal)
    {
        [CodeTestFrameworks.Catch2] = "Scenario: ",
        [CodeTestFrameworks.Doctest] = "  Scenario: ",
    };

    private static readonly Dictionary<string, CFamilyTestMacro> Macros = All();

    /// <summary>The macro <paramref name="name"/> names; <see langword="null"/> where no framework has it.</summary>
    /// <param name="name">A name.</param>
    public static CFamilyTestMacro? Find(string name) => Macros.GetValueOrDefault(name);

    /// <summary>The framework whose header an <c>#include</c> names, where the macros alone may not say which it is; <see langword="null"/> where it names none of theirs.</summary>
    /// <param name="target">The path the <c>#include</c> writes, with forward separators.</param>
    public static string? IncludedBy(string target)
    {
        var names = target.Split('/');
        var file = names[^1];

        return file.StartsWith("gtest", StringComparison.Ordinal) || file.StartsWith("gmock", StringComparison.Ordinal) || names.Any(name => name is "gtest" or "gmock") ? CodeTestFrameworks.GoogleTest
            : file == "catch.hpp" || (file.StartsWith("catch_", StringComparison.Ordinal) && file.EndsWith(".hpp", StringComparison.Ordinal)) || names.Any(name => name == "catch2") ? CodeTestFrameworks.Catch2
            : file.StartsWith("doctest", StringComparison.Ordinal) || names.Any(name => name == "doctest") ? CodeTestFrameworks.Doctest
            : null;
    }

    /// <summary>The framework a file that writes <paramref name="name"/> uses, where only one has a macro of that name; <see langword="null"/> where none has, or several.</summary>
    /// <param name="name">A name the file's code writes.</param>
    public static string? ShownBy(string name)
        => Find(name) is { } macro ? (macro is { Common: false, Frameworks: [var only] } ? only : null)
            : name.StartsWith("EXPECT_", StringComparison.Ordinal) || name.StartsWith("GTEST_", StringComparison.Ordinal) ? CodeTestFrameworks.GoogleTest
            : name.StartsWith("CATCH_", StringComparison.Ordinal) || OfCatch2Alone.Contains(name) ? CodeTestFrameworks.Catch2
            : name.StartsWith("DOCTEST_", StringComparison.Ordinal) || name == "SUBCASE" ? CodeTestFrameworks.Doctest
            : null;

    /// <summary>
    /// The name a runner prints of the test <paramref name="macro"/> declares by <paramref name="text"/>: that text, after
    /// what its framework puts before a scenario's; <see langword="null"/> where it may be of several frameworks that print
    /// different names.
    /// </summary>
    /// <param name="macro">The macro.</param>
    /// <param name="frameworks">Each framework the test may be of.</param>
    /// <param name="text">The text it is given, as its name.</param>
    public static string? Printed(CFamilyTestMacro macro, IReadOnlyList<string> frameworks, string text)
        => !macro.Scenario ? text
            : frameworks.Select(framework => Scenarios[framework]).Distinct(StringComparer.Ordinal).ToList() is [var before] ? before + text
            : null;

    /// <summary>The tags a Catch2 test's second text holds, in its order: what each pair of square brackets holds; <see langword="null"/> where it holds none.</summary>
    /// <param name="text">The text.</param>
    public static IReadOnlyList<string>? Tags(string text)
    {
        var tags = new List<string>();
        var open = text.IndexOf('[');

        while (open >= 0 && text.IndexOf(']', open) is var close and >= 0)
        {
            if (close > open + 1)
            {
                tags.Add(text[(open + 1)..close]);
            }

            open = text.IndexOf('[', close);
        }

        return tags.Count > 0 ? tags : null;
    }

    private static Dictionary<string, CFamilyTestMacro> All()
    {
        var all = new Dictionary<string, CFamilyTestMacro>(StringComparer.Ordinal);

        foreach (var (name, macro) in OfGoogleTest().Concat(OfBoost()))
        {
            all.Add(name, macro);
        }

        // Catch2 and doctest each have every one of their macros by a name of a prefix of their own too.
        foreach (var (name, macro) in OfCatch2())
        {
            all.Add(name, macro);
            all.Add($"CATCH_{name}", macro);
        }

        // Catch2 registers both by these names, whatever prefix its other macros are given.
        all.Add("CATCH_REGISTER_LISTENER", new CFamilyTestMacro(CFamilyTestForm.Global, [CodeTestFrameworks.Catch2]) { Fixture = 0 });
        all.Add("CATCH_REGISTER_REPORTER", new CFamilyTestMacro(CFamilyTestForm.Global, [CodeTestFrameworks.Catch2]) { Code = 0 });

        foreach (var (name, macro) in OfDoctest())
        {
            // A name both have - TEST_CASE, SCENARIO - is either's.
            if (!all.TryAdd(name, macro))
            {
                all[name] = all[name] with { Frameworks = [.. all[name].Frameworks, .. macro.Frameworks], Common = true };
            }

            all.Add($"DOCTEST_{name}", macro with { Common = false });
        }

        return all;
    }

    private static IEnumerable<(string Name, CFamilyTestMacro Macro)> OfGoogleTest()
    {
        IReadOnlyList<string> frameworks = [CodeTestFrameworks.GoogleTest];
        var test = new CFamilyTestMacro(CFamilyTestForm.Test, frameworks) { Suite = 0, Name = 1 };
        var gives = new CFamilyTestMacro(CFamilyTestForm.Gives, frameworks);
        var nothing = new CFamilyTestMacro(CFamilyTestForm.Nothing, frameworks);

        yield return ("TEST", test with { Common = true });
        yield return ("GTEST_TEST", test);
        yield return ("TEST_F", test with { Fixture = 0 });
        yield return ("GTEST_TEST_F", test with { Fixture = 0 });
        yield return ("TEST_P", test with { Fixture = 0, Cases = true, Shared = 0 });
        yield return ("TYPED_TEST", test with { Fixture = 0, Cases = true, Shared = 0, TypeName = "TypeParam" });
        yield return ("TYPED_TEST_P", test with { Fixture = 0, Cases = true, Shared = 0, TypeName = "TypeParam" });
        yield return ("FRIEND_TEST", nothing);
        yield return ("GTEST_ALLOW_UNINSTANTIATED_PARAMETERIZED_TEST", nothing);

        // A suite was a test case, and each of these has a name of both.
        foreach (var suite in new[] { "SUITE", "CASE" })
        {
            yield return ($"INSTANTIATE_TEST_{suite}_P", gives with { Name = 0, Shared = 1, Code = 2 });
            yield return ($"INSTANTIATE_TYPED_TEST_{suite}_P", gives with { Name = 0, Shared = 1, Code = 2 });
            yield return ($"TYPED_TEST_{suite}", gives with { Shared = 0, Code = 1 });

            // What follows the suite is its tests' names, which are no code's.
            yield return ($"REGISTER_TYPED_TEST_{suite}_P", gives with { Shared = 0 });
            yield return ($"TYPED_TEST_{suite}_P", nothing);
        }
    }

    private static IEnumerable<(string Name, CFamilyTestMacro Macro)> OfCatch2()
    {
        var test = new CFamilyTestMacro(CFamilyTestForm.Test, [CodeTestFrameworks.Catch2]) { Name = 0, Titled = true, Tagged = true, Code = 0 };
        var method = test with { Fixture = 0, Name = 1 };
        var registers = test with { Form = CFamilyTestForm.Registers, Function = 0, Name = 1 };

        yield return ("TEST_CASE", test);
        yield return ("SCENARIO", test with { Scenario = true });
        yield return ("TEST_CASE_METHOD", method);
        yield return ("TEST_CASE_PERSISTENT_FIXTURE", method);
        yield return ("SCENARIO_METHOD", method with { Scenario = true });
        yield return ("ANON_TEST_CASE", test with { Name = -1 });
        yield return ("METHOD_AS_TEST_CASE", registers);
        yield return ("REGISTER_TEST_CASE", registers);

        foreach (var kind in new[] { "", "PRODUCT_", "LIST_" })
        {
            yield return ($"TEMPLATE_{kind}TEST_CASE", test with { Cases = true, TypeName = "TestType" });
            yield return ($"TEMPLATE_{kind}TEST_CASE_METHOD", method with { Cases = true, TypeName = "TestType" });

            // The signature after the tags declares the names the body is compiled with.
            if (kind != "LIST_")
            {
                yield return ($"TEMPLATE_{kind}TEST_CASE_SIG", test with { Cases = true, TypeName = "TestType", Types = 2 });
                yield return ($"TEMPLATE_{kind}TEST_CASE_METHOD_SIG", method with { Cases = true, TypeName = "TestType", Types = 3 });
            }
        }
    }

    private static IEnumerable<(string Name, CFamilyTestMacro Macro)> OfDoctest()
    {
        IReadOnlyList<string> frameworks = [CodeTestFrameworks.Doctest];
        var test = new CFamilyTestMacro(CFamilyTestForm.Test, frameworks) { Name = 0, Titled = true, Code = 0 };
        var gives = new CFamilyTestMacro(CFamilyTestForm.Gives, frameworks) { Shared = 0, Code = 1 };
        var global = new CFamilyTestMacro(CFamilyTestForm.Global, frameworks) { Common = true, Code = 0 };

        foreach (var kind in new[] { "TEST_CASE", "SCENARIO" })
        {
            var named = test with { Scenario = kind == "SCENARIO" };

            yield return (kind, named);
            yield return ($"{kind}_CLASS", named);
            yield return ($"{kind}_TEMPLATE", named with { Cases = true, Types = 1 });
            yield return ($"{kind}_TEMPLATE_DEFINE", named with { Cases = true, Types = 1, Shared = 2 });
        }

        yield return ("TEST_CASE_FIXTURE", test with { Fixture = 0, Name = 1 });
        yield return ("TEST_CASE_TEMPLATE_INVOKE", gives);
        yield return ("TEST_CASE_TEMPLATE_APPLY", gives);
        yield return ("TEST_CASE_TEMPLATE_INSTANTIATE", gives);
        yield return ("TEST_SUITE", test with { Form = CFamilyTestForm.Holds });
        yield return ("TEST_SUITE_BEGIN", test with { Form = CFamilyTestForm.Begins });
        yield return ("TEST_SUITE_END", new CFamilyTestMacro(CFamilyTestForm.Ends, frameworks));
        yield return ("REGISTER_LISTENER", global);
        yield return ("REGISTER_REPORTER", global);
    }

    private static IEnumerable<(string Name, CFamilyTestMacro Macro)> OfBoost()
    {
        IReadOnlyList<string> frameworks = [CodeTestFrameworks.Boost];

        // What follows the name is the test's decorators, but for what the macro's own form puts between.
        var test = new CFamilyTestMacro(CFamilyTestForm.Test, frameworks) { Name = 0, Code = 1 };
        var registers = new CFamilyTestMacro(CFamilyTestForm.Registers, frameworks) { Function = 0, Name = 0 };
        var global = new CFamilyTestMacro(CFamilyTestForm.Global, frameworks) { Fixture = 0 };
        var nothing = new CFamilyTestMacro(CFamilyTestForm.Nothing, frameworks);

        yield return ("BOOST_AUTO_TEST_CASE", test);
        yield return ("BOOST_FIXTURE_TEST_CASE", test with { Fixture = 1 });
        yield return ("BOOST_AUTO_TEST_CASE_TEMPLATE", test with { Cases = true, Types = 1 });
        yield return ("BOOST_FIXTURE_TEST_CASE_TEMPLATE", test with { Cases = true, Types = 1, Fixture = 3 });
        yield return ("BOOST_DATA_TEST_CASE", test with { Cases = true, Values = 2 });
        yield return ("BOOST_DATA_TEST_CASE_F", test with { Cases = true, Fixture = 0, Name = 1, Code = 2, Values = 3 });
        yield return ("BOOST_AUTO_TEST_SUITE", test with { Form = CFamilyTestForm.Begins });
        yield return ("BOOST_FIXTURE_TEST_SUITE", test with { Form = CFamilyTestForm.Begins, Fixture = 1 });
        yield return ("BOOST_AUTO_TEST_SUITE_END", new CFamilyTestMacro(CFamilyTestForm.Ends, frameworks));
        yield return ("BOOST_TEST_DECORATOR", new CFamilyTestMacro(CFamilyTestForm.Decorates, frameworks));
        yield return ("BOOST_TEST_CASE", registers);
        yield return ("BOOST_TEST_CASE_NAME", registers with { Name = 1, Titled = true });

        // One more argument than the function: the list of the types it is run with, each a case.
        yield return ("BOOST_TEST_CASE_TEMPLATE", registers with { Cases = true });
        yield return ("BOOST_TEST_CASE_TEMPLATE_FUNCTION", new CFamilyTestMacro(CFamilyTestForm.Defines, frameworks) { Name = 0, Types = 1 });
        yield return ("BOOST_CLASS_TEST_CASE", registers);
        yield return ("BOOST_PARAM_TEST_CASE", registers with { Cases = true });
        yield return ("BOOST_PARAM_CLASS_TEST_CASE", registers with { Cases = true });
        yield return ("BOOST_TEST_GLOBAL_FIXTURE", global);
        yield return ("BOOST_GLOBAL_FIXTURE", global);
        yield return ("BOOST_TEST_GLOBAL_CONFIGURATION", global);
        yield return ("BOOST_AUTO_TEST_CASE_EXPECTED_FAILURES", nothing);
        yield return ("BOOST_TEST_DONT_PRINT_LOG_VALUE", nothing);
    }
}
