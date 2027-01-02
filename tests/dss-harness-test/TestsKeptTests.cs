using System.Text.Json.Nodes;
using DssHarness.Core.Orchestration;

namespace DssHarness.Tests;

/// <summary>What a change did to the tests that were there, told of the files' texts, and what its builder is sent back for.</summary>
public sealed class TestsKeptTests
{
    /// <summary>Every framework's way to pass a test over is told, by the test and the line that does it, and nothing is told of a test beside it.</summary>
    [Theory]
    [InlineData("    [Fact]\n    public void Kept()\n    {\n        Assert.True(a);\n    }", "[Fact]", "[Fact(Skip = \"not here\")]", "Kept")]
    [InlineData("    [Theory]\n    [InlineData(1)]\n    public async Task Kept(int a)\n    {\n        Assert.Equal(1, a);\n    }", "        Assert.Equal", "        Assert.SkipWhen(Inside, \"not in a container\");\n        Assert.Equal", "Kept")]
    [InlineData("    [Test]\n    public void Kept()\n    {\n        Assert.That(a);\n    }", "    [Test]", "    [Test]\n    [Ignore(\"red\")]", "Kept")]
    [InlineData("def test_kept():\n    assert a", "    assert a", "    pytest.skip('red')\n    assert a", "test_kept")]
    [InlineData("TEST(Suite, Kept) {\n  EXPECT_EQ(1, a);\n}", "  EXPECT_EQ", "  GTEST_SKIP();\n  EXPECT_EQ", "Suite, Kept")]
    [InlineData("it('is kept', () => {\n  expect(a).toBe(1);\n});", "it('is kept'", "it.skip('is kept'", "is kept")]
    [InlineData("func TestKept(t *testing.T) {\n\tassert.True(t, a)\n}", "\tassert", "\tt.Skip(\"red\")\n\tassert", "TestKept")]
    [InlineData("  public function testKept(): void {\n    $this->assertTrue($a);\n  }", "    $this->assertTrue", "    $this->markTestSkipped('red');\n    $this->assertTrue", "testKept")]
    [InlineData("test('is kept', () {\n  expect(a, 1);\n});", "});", "}, skip: 'red');", "is kept")]
    public void ASkipAChangeAdds_IsToldByItsTestAndItsLine(string before, string line, string with, string test)
    {
        var told = Assert.Single(TestsKept.Of([new("tests/a", before, before.Replace(line, with, StringComparison.Ordinal))]));

        Assert.Equal(("tests/a", test, TestsKept.Skipped), (told.Path, told.Test, told.What));
        Assert.NotEmpty(told.Line);
        Assert.Empty(TestsKept.Of([new("tests/a", before, before)]));
    }

    private const string Two = "    [Fact]\n    public void First()\n    {\n        Assert.True(a);\n        Assert.Equal(1, b);\n    }\n\n    [Fact]\n    public void Second()\n    {\n        Assert.True(c);\n    }\n";

    /// <summary>A test taken out and an assertion taken from one are told; a test that moved to another file of the change, one added, one that asserts more and one whose other lines moved are not.</summary>
    [Fact]
    public void ATestTakenOutOrLoosened_IsTold_AndOneMovedAddedOrStrengthenedIsNot()
    {
        var second = Two[Two.LastIndexOf("    [Fact]", StringComparison.Ordinal)..];
        var first = Two[..^second.Length];

        Assert.Equal([new TestChanged("a", "Second", TestsKept.Gone, string.Empty)], TestsKept.Of([new("a", Two, first)]));
        Assert.Equal([new TestChanged("a", "First", TestsKept.Loosened, "Assert.Equal(1, b);")], TestsKept.Of([new("a", Two, Two.Replace("        Assert.Equal(1, b);\n", string.Empty, StringComparison.Ordinal))]));
        Assert.Equal([new TestChanged("a", "First", TestsKept.Loosened, "Assert.Equal(1, b);")], TestsKept.Of([new("a", Two, Two.Replace("Equal(1, b)", "Equal(2, b)", StringComparison.Ordinal))]));
        Assert.Equal(2, TestsKept.Of([new("a", Two, null)]).Count);

        Assert.Empty(TestsKept.Of([new("a", Two, first), new("b", null, second)]));
        Assert.Empty(TestsKept.Of([new("a", first, Two)]));
        Assert.Empty(TestsKept.Of([new("a", Two, Two.Replace("        Assert.True(a);\n", "        var x = 1;\n        Assert.True(a);\n        Assert.True(x);\n", StringComparison.Ordinal))]));
    }

    /// <summary>A builder is sent back for each its answer leaves out and each it says its item does not ask for; one the item asks for passes, and is shown to the reviewers with its reason all the same.</summary>
    [Fact]
    public void ABuilderIsSentBack_ForWhatItDoesNotSay_AndForWhatItsItemDoesNotAskFor()
    {
        IReadOnlyList<TestChanged> changed = [new("a", "First", TestsKept.Skipped, "Assert.Skip(\"red\");")];

        Assert.Contains("does not say it", Assert.Single(TestsKept.Problems(changed, null)), StringComparison.Ordinal);
        Assert.Contains("did not ask for it", Assert.Single(TestsKept.Problems(changed, Named(asked: false))), StringComparison.Ordinal);
        Assert.Empty(TestsKept.Problems(changed, Named(asked: true)));
        Assert.Equal(["the test 'First' of 'a' is skipped now, by 'Assert.Skip(\"red\");'; its builder says the item asks for it: the words change."], TestsKept.Shown(changed, Named(asked: true)));

        static JsonArray Named(bool asked) => [new JsonObject { ["test"] = "Some.Tests.First", ["why"] = "the words change", ["asked"] = asked }];
    }
}
