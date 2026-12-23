using System.Globalization;
using System.Text.Json;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Results;

namespace DssHarness.Core.Testing.Affected;

/// <summary>
/// The tests a call names to run on a leg, each exactly as the leg's own listing names it - a unit's name, or a test's its
/// runner lists (<see cref="Shards.TestUnit.Names"/>) - as an agent's <c>measure</c> names them: the leg lists its tests on
/// its own build by the one strategy that serves its runner, and runs only the units that hold the names, each with the
/// units it must run in one process with; where its listing holds a name neither as a unit's nor as a test's, none of its
/// tests runs, and its line names each such name (<see cref="AffectedTests.Asked"/>). A name is matched as it is written,
/// never read as a runner's filter or pattern, and what runs is given its runner as a shard of its units is
/// (<see cref="Shards.ITestShardStrategy.Give"/>). A leg whose runner no strategy serves takes no named tests. Storable, so
/// it travels to a host that runs the leg.
/// </summary>
/// <param name="Tests">The names, in the order given, each as the leg's listing names it.</param>
public sealed record NamedTestsAsk(IReadOnlyList<string> Tests)
{
    /// <summary>The record's schema this build writes.</summary>
    public const int CurrentSchema = 1;

    /// <summary>
    /// The hidden option of <c>test</c> that carries it, as the bytes it is kept as read as their base64 text, to the host that
    /// runs the leg for the machine that asked (<see cref="Carried"/>): typed by nobody.
    /// </summary>
    public const string Option = "--tests";

    /// <summary>The record's schema.</summary>
    public int Schema { get; init; } = CurrentSchema;

    /// <summary>It as the bytes a dispatch carries to a host that runs the leg (<see cref="Option"/>): its record's own shape on one line.</summary>
    public byte[] Carried() => JsonSerializer.SerializeToUtf8Bytes(this, JsonStateFile.LineOptions);

    /// <summary>The ask <paramref name="carried"/> holds, as a host reads what the machine that asked gave it as <see cref="Option"/>.</summary>
    /// <param name="carried">The base64 text of the bytes <see cref="Carried"/> made.</param>
    /// <exception cref="HarnessException">It is no ask this build reads, saying why: nothing was run.</exception>
    public static NamedTestsAsk OfCarried(string carried)
    {
        ArgumentNullException.ThrowIfNull(carried);

        NamedTestsAsk? ask;

        try
        {
            ask = JsonSerializer.Deserialize<NamedTestsAsk>(Convert.FromBase64String(carried), JsonStateFile.Options);
        }
        catch (Exception ex) when (ex is FormatException or JsonException)
        {
            throw Refused(ex.Message, ex);
        }

        return ask is null ? throw Refused("it holds nothing", null)
            : ask.Problem() is { } problem ? throw Refused(problem, null)
            : ask;

        static HarnessException Refused(string why, Exception? inner)
            => new(HarnessExit.UsageError, $"{Option} carries no tests named to run this build reads, so no test was run: {why}.", inner);
    }

    /// <summary>What is wrong with it; <see langword="null"/> where nothing is.</summary>
    public string? Problem()
        => new SchemaAlone(Schema).Problem(CurrentSchema)
            ?? (Tests is null || Tests.Count == 0 ? "it names no test"
            : Tests.Any(string.IsNullOrWhiteSpace) ? "it names a test by nothing"
            : null);
}
