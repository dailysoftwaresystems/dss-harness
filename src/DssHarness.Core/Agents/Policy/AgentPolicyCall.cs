using System.Collections.Concurrent;

namespace DssHarness.Core.Agents.Policy;

/// <summary>
/// One call of a tool by an agent: every policy asked while it is answered decides by where the places no action reaches lead as
/// the call began, walked once for each policy, whatever they were as the agent started and however many paths the call asks of.
/// </summary>
internal sealed class AgentPolicyCall
{
    private static readonly AsyncLocal<AgentPolicyCall?> Ambient = new();

    private readonly ConcurrentDictionary<object, Lazy<object>> _told = new(ReferenceEqualityComparer.Instance);

    private AgentPolicyCall()
    {
    }

    /// <summary>The call being answered in this flow; null outside one, where a policy decides by what it was made with.</summary>
    public static AgentPolicyCall? Current => Ambient.Value;

    /// <summary>Begins one in this flow, until the answer is disposed.</summary>
    public static IDisposable Begin()
    {
        var before = Ambient.Value;
        Ambient.Value = new AgentPolicyCall();

        return new Left(before);
    }

    /// <summary>What <paramref name="told"/> says for <paramref name="policy"/>, asked once in the call.</summary>
    /// <param name="policy">The policy.</param>
    /// <param name="told">Tells it.</param>
    public T Of<T>(object policy, Func<T> told)
        where T : class
        => (T)_told.GetOrAdd(policy, _ => new Lazy<object>(told)).Value;

    private sealed class Left(AgentPolicyCall? before) : IDisposable
    {
        public void Dispose() => Ambient.Value = before;
    }
}
