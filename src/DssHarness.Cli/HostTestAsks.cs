using System.CommandLine;
using DssHarness.Core.Application.Legs;
using DssHarness.Core.Testing;
using DssHarness.Core.Testing.Affected;

namespace DssHarness.Cli;

/// <summary>
/// The hidden options of <c>test</c> the machine that asked gives a host running one leg of a test step, each typed by
/// nobody: what the step asks of the leg's tests, each read into the request it names. One owner, so the options a host is
/// given and their reading stay together, apart from the options a person types.
/// </summary>
internal static class HostTestAsks
{
    /// <summary>
    /// The hidden option that carries a work item's ask, as the bytes it is kept as read as their base64 text
    /// (<see cref="AffectedAsk.Option"/>).
    /// </summary>
    private static readonly Option<string?> AffectedOption = new(AffectedAsk.Option)
    {
        Hidden = true,
    };

    /// <summary>
    /// The hidden option that carries the red tests of the leg a host runs to run again, as the bytes they are kept as read
    /// as their base64 text (<see cref="AgainAsk.Option"/>).
    /// </summary>
    private static readonly Option<string?> AgainOption = new(AgainAsk.Option)
    {
        Hidden = true,
    };

    /// <summary>
    /// The hidden option that carries what the run's work items kept on a leg, as the bytes it is kept as read as their base64
    /// text, given to a host running one leg of a step that runs them together (<see cref="AffectedTogether.Option"/>).
    /// </summary>
    private static readonly Option<string?> TogetherOption = new(AffectedTogether.Option)
    {
        Hidden = true,
    };

    /// <summary>
    /// The hidden option that asks each leg for its listing on its own build, none of its tests run
    /// (<see cref="LegListedUnit.Option"/>).
    /// </summary>
    private static readonly Option<bool> ListTestsOption = new(LegListedUnit.Option)
    {
        Hidden = true,
    };

    /// <summary>
    /// The hidden option that carries the tests named to run on the leg a host runs, as the bytes they are kept as read as their
    /// base64 text (<see cref="NamedTestsAsk.Option"/>).
    /// </summary>
    private static readonly Option<string?> TestsOption = new(NamedTestsAsk.Option)
    {
        Hidden = true,
    };

    /// <summary>
    /// The hidden option that asks each leg's line to keep every test its reports named, whatever chooses its tests, given to
    /// a host running one leg of a work item's own test step (<see cref="LegReported.Option"/>).
    /// </summary>
    private static readonly Option<bool> EachTestOption = new(LegReported.Option)
    {
        Hidden = true,
    };

    /// <summary>Adds each hidden option to <paramref name="command"/>.</summary>
    internal static void AddTo(Command command)
    {
        command.Options.Add(AffectedOption);
        command.Options.Add(AgainOption);
        command.Options.Add(TogetherOption);
        command.Options.Add(TestsOption);
        command.Options.Add(ListTestsOption);
        command.Options.Add(EachTestOption);
    }

    /// <summary>
    /// <paramref name="request"/> with what each hidden option <paramref name="arguments"/> give asks of the legs: a host runs
    /// the one leg it was given, so what is carried for a leg is that leg's, whichever it is asked of.
    /// </summary>
    internal static TestLegsRequest Into(ParseResult arguments, TestLegsRequest request) => request with
    {
        Affected = arguments.GetValue(AffectedOption) is { } carried ? AffectedAsk.OfCarried(carried) : null,
        Together = arguments.GetValue(TogetherOption) is { } kept ? EveryLeg(AffectedTogether.OfCarried(kept)) : null,
        Again = arguments.GetValue(AgainOption) is { } again ? EveryLeg<AgainAsk?>(AgainAsk.OfCarried(again)) : null,
        Tests = arguments.GetValue(TestsOption) is { } named ? NamedTestsAsk.OfCarried(named) : null,
        ListTests = arguments.GetValue(ListTestsOption),
        EachTest = arguments.GetValue(EachTestOption),
    };

    /// <summary>What a host's one leg is given: <paramref name="given"/>, whatever leg it is asked of.</summary>
    private static Func<string, T> EveryLeg<T>(T given) => _ => given;
}
