using DssHarness.Core.Mutations;
using DssHarness.Core.Results;

namespace DssHarness.Tests;

/// <summary>
/// The judge of an arm (<see cref="AffectedProof.RedOutside"/>): every test the whole run says reddened must have run in the
/// selected run, each red one that did not named once, in the order the whole run named them.
/// </summary>
public sealed class AffectedProofJudgeTests
{
    /// <summary>
    /// A red test the selection ran, by either spelling of a nested class, is caught; one it did not run, one it named but
    /// did not run, and a red loading of a file it never loaded are each outside, once; a file whose loading is red, which
    /// the selection loaded too, is caught as its tests are; and a test that stayed green is never outside.
    /// </summary>
    [Fact]
    public void EachRedTestTheSelectionDidNotRun_IsOutside_Once_AndARedLoadingCountsWhereItWasLoaded()
    {
        IReadOnlyList<ReportedTest> whole =
        [
            new ReportedTest("Ran", "Shop.Cart", 0.1) { Red = true },
            new ReportedTest("Ran", "Shop.Outer+Inner", 0.1) { Red = true },
            new ReportedTest("Missed", "Shop.Tax", 0.1) { Red = true },
            new ReportedTest("Missed", "Shop.Tax", 0.1) { Red = true },
            new ReportedTest("Skipped", "Shop.Price", 0.1) { Red = true },
            new ReportedTest("Green", "Shop.Report", 0.1),
            new ReportedTest("test/a_test.dart", null, 0, Ran: false) { Loaded = true, Red = true },
            new ReportedTest("test/b_test.dart", null, 0, Ran: false) { Loaded = true, Red = true },
        ];
        IReadOnlyList<ReportedTest> selected =
        [
            new ReportedTest("Ran", "Shop.Cart", 0.1) { Red = true },
            new ReportedTest("Ran", "Shop.Outer.Inner", 0.1) { Red = true },
            new ReportedTest("Skipped", "Shop.Price", 0, Ran: false),
            new ReportedTest("test/a_test.dart", null, 0, Ran: false) { Loaded = true, Red = true },
        ];

        Assert.Equal(["Shop.Tax.Missed", "Shop.Price.Skipped", "test/b_test.dart"], AffectedProof.RedOutside(whole, selected));
        Assert.Empty(AffectedProof.RedOutside(whole, whole.Select(test => test with { Ran = true })));
    }
}
