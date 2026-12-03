using DssHarness.Core.Output;

namespace DssHarness.Core.Testing;

/// <summary>One test a leg's run reported red, by its name.</summary>
/// <param name="Name">
/// The test as its report names it: by its class and its name where the report says both (<c>ReportedTest.Full</c>), else
/// by its name - for a source file whose loading failed, that file.
/// </param>
/// <param name="Unit">
/// The unit of the leg's listing that holds it, where the leg's tests were listed - in shards, or chosen by a work item's
/// changes - and a unit holds it: the one its runner lists it by (<c>ITestShardStrategy.ListedAs</c>); <see langword="null"/>
/// where the leg ran its tests whole, unlisted, or no unit of its listing holds it.
/// </param>
/// <param name="Shard">The shard that ran it, by its number from 1; <see langword="null"/> where its tests ran in one process, or it is the whole command's.</param>
public sealed record LegRedTest(string Name, string? Unit = null, int? Shard = null)
{
    /// <summary>The test as a line names it: its name, then the unit that holds it and the shard that ran it, where it has them.</summary>
    public string Describe()
        => (Unit, Shard) switch
        {
            ({ } unit, { } shard) => $"{Name} (unit '{unit}', shard {shard})",
            ({ } unit, null) => $"{Name} (unit '{unit}')",
            (null, { } shard) => $"{Name} (shard {shard})",
            _ => Name,
        };
}

/// <summary>
/// Every test a red leg's run reported red, by its name, however many - unlike the digest, which keeps the first of them for
/// a model to read - each with the unit of the leg's listing that holds it and the shard that ran it; and why which tests are
/// red is not known, or not all of it, where it is not. What tells who broke a red test runs these again by name.
/// </summary>
/// <param name="Tests">Each test reported red, in the order the reports named them: a shard's after the shard before it.</param>
/// <param name="Unknown">
/// Why which tests are red is not known, or not all of it, as a clause says it: the leg's tests wrote no report of each test
/// that the harness reads, or a report could not be read whole; <see langword="null"/> where every report was read whole.
/// Where it says something, the leg's red is more than its named tests can stand for.
/// </param>
public sealed record LegRed(IReadOnlyList<LegRedTest> Tests, string? Unknown = null)
{
    /// <summary>
    /// What a leg whose tests write no report of each test says: which tests are red is not known, so the leg is the one red
    /// test there is.
    /// </summary>
    public const string NoReport = "its tests write no report of each test that the harness reads, so which of them are red is not known";

    /// <summary>What the leg's line says of them: how many are red, and why which are is not known, or not all of it, where it is not.</summary>
    public string Describe()
    {
        var named = $"{ReportText.Counted(Tests.Count, "test")} reported red";

        return Unknown is { } unknown ? $"{named}; {unknown}" : named;
    }

    /// <summary>
    /// The red tests of a leg's run from the reports of each part of it - each shard's, and the whole command's where its
    /// shards were held to it - in order, and why which are red is not known where a part's reports could not be read whole:
    /// the first such reason.
    /// </summary>
    /// <param name="parts">Each part's red tests and why they are not known whole, in the order the parts ran.</param>
    public static LegRed Of(IEnumerable<(IReadOnlyList<LegRedTest> Red, string? Unread)> parts)
    {
        ArgumentNullException.ThrowIfNull(parts);

        var tests = new List<LegRedTest>();
        string? unknown = null;

        foreach (var (red, unread) in parts)
        {
            tests.AddRange(red);
            unknown ??= unread;
        }

        return new LegRed(tests, unknown);
    }
}
