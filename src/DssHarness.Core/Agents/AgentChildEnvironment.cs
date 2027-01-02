using System.Globalization;
using System.Text.RegularExpressions;
using DssHarness.Core.Configuration;
using DssHarness.Core.Text;

namespace DssHarness.Core.Agents;

/// <summary>
/// What the configuration says of an agent's children, under <c>agentPolicy</c> - the <c>claude</c> child and the verb
/// <c>harness_read</c> runs: the secret-shaped names a child is given back. No agent runs a command line, so nothing here
/// bounds one: a leg tool's run is bounded as a leg step's is.
/// </summary>
/// <param name="KeepEnvironment">The secret-shaped names a child keeps (<c>agentPolicy.keepEnvironment</c>); empty where none is given back.</param>
public sealed record AgentChildSettings(IReadOnlyList<string> KeepEnvironment)
{
    /// <summary>What holds where the configuration says nothing: no name given back.</summary>
    public static AgentChildSettings Default { get; } = new([]);

    /// <summary>What <paramref name="policy"/> says: no name given back where it gives none.</summary>
    /// <param name="policy">The configuration's <c>agentPolicy</c>; null where it has none.</param>
    public static AgentChildSettings Of(AgentPolicyConfig? policy) => new(policy?.KeepEnvironment ?? []);
}

/// <summary>
/// The environment a child of an agent is given, on every client: the verb <c>harness_read</c> runs, and the <c>claude</c>
/// child, which loses the same before its own names are set. It loses every name the configuration appoints a value of
/// the slot for - a provider's keys, a client's settings, whether or not the tool's own environment holds them - and every
/// secret-shaped name (<see cref="SecretSuffixes"/>), less those <c>agentPolicy.keepEnvironment</c> gives back; an
/// appointed name is never given back. So another company's key or a deployment token is not handed to what an agent
/// runs. The one rule of it; and the one rule of the secret-shaped names alone (<see cref="WithoutSecrets"/>), which the
/// children a language's resolver starts lose too (<see cref="Codebase.ResolverChildren"/>).
/// </summary>
public static class AgentChildEnvironment
{
    /// <summary>What a secret-shaped name ends with, in any case: such a name is taken from a child unless it is given back.</summary>
    public static IReadOnlyList<string> SecretSuffixes { get; } = ["_API_KEY", "_SECRET", "_SECRET_KEY", "_ACCESS_KEY", "_PRIVATE_KEY", "_PASSWORD", "_TOKEN"];

    /// <summary>The shape of a name <c>agentPolicy.keepEnvironment</c> may give: a variable's name, as every system spells one.</summary>
    public const string NameShape = "[A-Za-z_][A-Za-z0-9_]*";

    /// <summary>
    /// The name every child of an agent is given, set: what tells a command of this tool that it runs under an agent -
    /// started by one, however named - whatever its program is called. <c>run-side-task</c> refuses itself where it is set.
    /// </summary>
    public const string AgentMarker = "DSSHARNESS_UNDER_AGENT";

    /// <summary>
    /// The tool's own environment, every name it holds with its value: what a child of an agent or of a language's resolver
    /// would inherit, before <see cref="Of"/> or <see cref="WithoutSecrets"/> says what it loses. The one read of it for those
    /// children, its names found as the system finds them (<see cref="Platform.EnvironmentVariables.NamesOn"/>): in any case
    /// on Windows, exactly elsewhere.
    /// </summary>
    public static IReadOnlyDictionary<string, string> Own()
        => Read(System.Environment.GetEnvironmentVariables(), StringComparer.FromComparison(Platform.EnvironmentVariables.NamesOn(new Platform.HostPlatform().Current)));

    /// <summary>
    /// <paramref name="variables"/>, each name with its value, its names compared by <paramref name="names"/>: a name the
    /// block holds twice in two cases - which a Windows block handed down may - is read once, the first.
    /// </summary>
    /// <param name="variables">An environment, as <see cref="System.Environment.GetEnvironmentVariables()"/> gives one.</param>
    /// <param name="names">How its names compare.</param>
    internal static IReadOnlyDictionary<string, string> Read(System.Collections.IDictionary variables, StringComparer names)
    {
        ArgumentNullException.ThrowIfNull(variables);

        var own = new Dictionary<string, string>(names);

        foreach (System.Collections.DictionaryEntry entry in variables)
        {
            own.TryAdd((string)entry.Key, entry.Value as string ?? string.Empty);
        }

        return own;
    }

    /// <summary>Whether <paramref name="name"/> is secret-shaped: it ends with one of <see cref="SecretSuffixes"/>, in any case.</summary>
    /// <param name="name">A variable's name.</param>
    public static bool SecretShaped(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return SecretSuffixes.Any(suffix => name.Length > suffix.Length && name.EndsWith(suffix, Platform.EnvironmentVariables.ConfiguredComparison));
    }

    /// <summary>
    /// The overrides that take every secret-shaped name of <paramref name="own"/> from a child, each given as null - a name
    /// told in any case, as the runner takes a name away in every spelling: what two kinds of child are started with - an
    /// agent's (<see cref="Of"/>, which takes more), and each toolchain command a language's resolver runs
    /// (<see cref="Codebase.ResolverChildren"/>).
    /// </summary>
    /// <param name="own">The names the tool's own environment holds, which the child would otherwise inherit.</param>
    public static Dictionary<string, string?> WithoutSecrets(IEnumerable<string> own)
    {
        ArgumentNullException.ThrowIfNull(own);

        var environment = new Dictionary<string, string?>(StringComparer.Ordinal);

        foreach (var name in own.Where(SecretShaped))
        {
            environment[name] = null;
        }

        return environment;
    }

    /// <summary>
    /// The names of <paramref name="own"/> that what the agents wrote is built, tested and run without, by the same rule (<see cref="Of"/>): every one the
    /// configuration appoints, and every secret-shaped one that <c>agentPolicy.keepEnvironment</c> does not give back. What the configuration sets for the work on purpose is set after.
    /// </summary>
    /// <param name="own">The names the tool's own environment holds.</param>
    /// <param name="config">The configuration.</param>
    public static IReadOnlyList<string> Taken(IEnumerable<string> own, HarnessConfig config)
    {
        ArgumentNullException.ThrowIfNull(own);
        ArgumentNullException.ThrowIfNull(config);

        var appointed = AgentProviders.Resolve(config).Providers?.Appointed().Select(key => key.Name).ToHashSet(Platform.EnvironmentVariables.ConfiguredNames) ?? [];
        var kept = AgentChildSettings.Of(config.AgentPolicy).KeepEnvironment;

        return [.. own.Where(name => appointed.Contains(name) || (SecretShaped(name) && !kept.Contains(name, Platform.EnvironmentVariables.ConfiguredNames))).Order(StringComparer.Ordinal)];
    }

    /// <summary>
    /// The overrides a child of an agent is started with, each name taken away given as null: every appointed name, and
    /// every secret-shaped name <paramref name="own"/> holds that <paramref name="kept"/> does not give back - a name told
    /// in any case, as the runner takes a name away in every spelling - and <see cref="AgentMarker"/> set, which every
    /// child passes on to what it starts.
    /// </summary>
    /// <param name="own">The names the tool's own environment holds, which the child would otherwise inherit.</param>
    /// <param name="withheld">Every name the configuration appoints: never given, whatever <paramref name="kept"/> says.</param>
    /// <param name="kept">The secret-shaped names given back (<c>agentPolicy.keepEnvironment</c>).</param>
    public static Dictionary<string, string?> Of(IEnumerable<string> own, IReadOnlyList<string> withheld, IReadOnlyList<string> kept)
    {
        ArgumentNullException.ThrowIfNull(own);
        ArgumentNullException.ThrowIfNull(withheld);
        ArgumentNullException.ThrowIfNull(kept);

        var environment = WithoutSecrets(own.Where(name => !kept.Contains(name, Platform.EnvironmentVariables.ConfiguredNames)));

        foreach (var name in withheld)
        {
            environment[name] = null;
        }

        environment[AgentMarker] = "1";

        return environment;
    }

    /// <summary>
    /// Every problem <paramref name="policy"/>'s <c>keepEnvironment</c> holds, each by its key: given empty, or naming what
    /// is no variable's name, no secret-shaped name - which nothing takes away - or a name the configuration appoints,
    /// which is never given.
    /// </summary>
    /// <param name="policy">The configuration's <c>agentPolicy</c>; null where it has none.</param>
    /// <param name="appointed">Every name the configuration appoints.</param>
    public static IReadOnlyList<string> Problems(AgentPolicyConfig? policy, IReadOnlyList<string> appointed)
    {
        ArgumentNullException.ThrowIfNull(appointed);

        if (policy is null)
        {
            return [];
        }

        var problems = new List<string>();

        if (policy.KeepEnvironment is { Count: 0 })
        {
            problems.Add("agentPolicy.keepEnvironment is given empty: leave the key out to give no name back");
        }

        foreach (var (name, at) in (policy.KeepEnvironment ?? []).Select((name, at) => (name, at.ToString(CultureInfo.InvariantCulture))))
        {
            if (name is null || !Name.IsMatch(name))
            {
                problems.Add($"agentPolicy.keepEnvironment[{at}] '{name}' is no variable's name ({NameShape})");
            }
            else if (appointed.Contains(name, Platform.EnvironmentVariables.ConfiguredNames))
            {
                problems.Add($"agentPolicy.keepEnvironment[{at}] '{name}' is a name the configuration appoints a value of the slot for, which no child of an agent is ever given");
            }
            else if (!SecretShaped(name))
            {
                problems.Add($"agentPolicy.keepEnvironment[{at}] '{name}' gives back nothing: a child loses only the names the configuration appoints and those ending {string.Join(", ", SecretSuffixes)}");
            }
        }

        return problems;
    }

    /// <summary>A variable's name, whole (<see cref="NameShape"/>).</summary>
    private static readonly Regex Name = LinearRegex.Compile("^" + NameShape + "$");
}
