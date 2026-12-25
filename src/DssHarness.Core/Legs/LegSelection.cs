using DssHarness.Core.Configuration;
using DssHarness.Core.Results;

namespace DssHarness.Core.Legs;

/// <summary>A leg chosen for a command.</summary>
/// <param name="Name">The leg's name, as the configuration declares it.</param>
/// <param name="Leg">The leg.</param>
public sealed record SelectedLeg(string Name, LegConfig Leg);

/// <summary>Which legs a command acts on.</summary>
/// <param name="Legs">The legs, in the order they were named, or in the configuration's order when none were.</param>
/// <param name="Named">Whether they were named with <c>--legs</c>, rather than being every declared leg.</param>
public sealed record LegSelection(IReadOnlyList<SelectedLeg> Legs, bool Named)
{
    /// <summary>The option a command is given its legs by.</summary>
    public const string Option = "--legs";

    /// <summary>
    /// What every command that acts on legs says where the configuration declares none: said once, so a build, a test and
    /// the survey of the legs name one cause and one way out of it.
    /// </summary>
    public const string NoneDeclared = "no legs are declared; add them under \"legs\"";

    /// <summary>
    /// Why <paramref name="name"/> is no one name <c>--legs</c> selects by: it is empty, or holds a comma, which parts the
    /// names of a value, or a space, which parts the words of a command line; null where it is one. A leg's, a leg set's
    /// and a set-up's declared name is held to it, and so is each name an agent gives.
    /// </summary>
    /// <param name="name">The name.</param>
    public static string? NameProblem(string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        return name.Length == 0 ? "a name is never empty"
            : name.Any(character => character == ',' || char.IsWhiteSpace(character)) ? "a name holds no comma and no space, which part names"
            : null;
    }

    /// <summary>
    /// Resolves what <c>--legs</c> was given. A value may hold several names separated by commas, so
    /// <c>--legs a,b</c>, <c>--legs a, b</c> and <c>--legs a b</c> select the same two legs, and a leg
    /// set's name selects its legs. <c>--legs</c> left out, passed as <see langword="null"/>, selects every
    /// declared leg.
    /// </summary>
    /// <param name="config">The configuration declaring the legs and leg sets.</param>
    /// <param name="values">What was given, or <see langword="null"/> where nothing was.</param>
    /// <param name="given">
    /// What gave the names, as a refusal says it: <c>--legs</c>, or another place that names legs in its syntax, such
    /// as a mutation arm's S row.
    /// </param>
    /// <exception cref="HarnessException">
    /// A name is neither a leg nor a leg set, or <c>--legs</c> was given no name at all. Raised before any
    /// host is measured, so a typo never costs a connection attempt, let alone a run.
    /// </exception>
    public static LegSelection Resolve(HarnessConfig config, IReadOnlyList<string>? values, string given = Option)
    {
        ArgumentNullException.ThrowIfNull(config);

        if (values is null)
        {
            return new LegSelection([.. config.Legs.Select(pair => new SelectedLeg(pair.Key, pair.Value))], Named: false);
        }

        var names = values
            .SelectMany(value => value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            .ToList();

        // Given without a name, as --legs "$GATE" is when the variable was never set, it is not "every leg":
        // that would check every leg under the rule for legs nobody asked for, and pass a gate meant to fail.
        if (names.Count == 0)
        {
            throw new HarnessException(
                HarnessExit.UsageError,
                $"{given} was given no leg or leg set name; leave it out to select every leg");
        }

        var unknown = names
            .Where(name => !config.Legs.ContainsKey(name) && !config.LegSets.ContainsKey(name))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (unknown.Count > 0)
        {
            var declared = config.Legs.Count == 0 ? "no legs are declared" : $"declared legs: {string.Join(", ", config.Legs.Keys)}";

            throw new HarnessException(
                HarnessExit.UsageError,
                $"{given} names {string.Join(", ", unknown.Select(name => $"'{name}'"))}, which is neither a leg nor a leg set; {declared}");
        }

        var selected = new List<SelectedLeg>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var name in names)
        {
            IEnumerable<string> legNames = config.LegSets.TryGetValue(name, out var set) ? set : [name];

            foreach (var legName in legNames)
            {
                // Reported under the name the configuration declares, whatever case it was typed in. A leg set
                // naming a leg that is not declared is refused when the configuration is read.
                var declaredName = DeclaredName.In(config.Legs.Keys, legName)
                    ?? throw new InvalidOperationException($"'{name}' names leg '{legName}', which the configuration does not declare.");

                if (seen.Add(declaredName))
                {
                    selected.Add(new SelectedLeg(declaredName, config.Legs[declaredName]));
                }
            }
        }

        return new LegSelection(selected, Named: true);
    }
}
