namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// What looks at each engine a run's service makes (<see cref="FlowService.Looks"/>), where the registrations give it: a
/// test's holds, given to the service the registrations a test builds in process make, as to every service a test makes
/// by hand. A released tool's registrations give none, and nothing looks at its engines.
/// </summary>
public sealed class FlowServiceLooks
{
    /// <summary>What makes the looks of each engine, one for each (<see cref="FlowLooks"/>).</summary>
    /// <param name="make">Makes what looks at one engine.</param>
    internal FlowServiceLooks(Func<FlowLooks> make)
    {
        ArgumentNullException.ThrowIfNull(make);
        Make = make;
    }

    /// <summary>Makes what looks at one engine.</summary>
    internal Func<FlowLooks> Make { get; }
}
