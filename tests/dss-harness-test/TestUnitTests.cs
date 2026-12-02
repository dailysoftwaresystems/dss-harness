using DssHarness.Core.Testing.Shards;

namespace DssHarness.Tests;

/// <summary>
/// The source files a unit's tests are in: the one a unit that is a file is named by, and every one a unit of several
/// files is given (<see cref="TestUnit.Sources"/>).
/// </summary>
public sealed class TestUnitTests
{
    /// <summary>
    /// A unit whose listing names one file has it as its one source without being told, from the six strategies that name
    /// one; one given several has those alone; and one whose listing names none has none.
    /// </summary>
    [Fact]
    public void A_unit_of_one_file_has_it_as_its_one_source_and_one_given_several_has_those_alone()
    {
        Assert.Equal(["tests/test_cart.py"], new TestUnit("tests/test_cart.py::test_adds", []) { Source = "tests/test_cart.py" }.Sources);
        Assert.Equal(["test/a.test.mjs"], new TestUnit("test/a.test.mjs", []) { Source = "test/a.test.mjs", Given = "test/a.test.mjs" }.Sources);
        Assert.Equal(["A.cs", "B.cs"], new TestUnit("Tests.A", []) { Sources = ["A.cs", "B.cs"] }.Sources);
        Assert.Equal(["B.cs"], new TestUnit("Tests.A", []) { Source = "A.cs", Sources = ["B.cs"] }.Sources);
        Assert.Empty(new TestUnit("adds", [new ListedTest("adds", "adds")]) { Given = "adds" }.Sources);
    }
}
