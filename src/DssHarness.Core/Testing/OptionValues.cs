using DssHarness.Core.Testing.Shards;

namespace DssHarness.Core.Testing;

/// <summary>
/// How a test invocation's filterArg, excludeArg and labelArg give their runner a value: in the argument after the option,
/// or in the option's own where it ends with <c>=</c>, for a runner that reads one nowhere else. The one owner of that
/// rule, and of which of the two the runners the harness knows read.
/// </summary>
internal static class OptionValues
{
    /// <summary>What ends an option that is given its value in its own argument.</summary>
    private const char Joins = '=';

    private const string FilterKey = "filterArg";

    /// <summary>The arguments that give a value by an option.</summary>
    /// <param name="option">The option, as the invocation declares it.</param>
    /// <param name="value">The value.</param>
    public static IReadOnlyList<string> Of(string option, string value)
    {
        ArgumentNullException.ThrowIfNull(option);

        return option.EndsWith(Joins) ? [option + value] : [option, value];
    }

    /// <summary>
    /// <paramref name="arguments"/> without every value <paramref name="option"/> gives in them (<see cref="Of"/>): each
    /// argument it begins, where it ends with <c>=</c>, else each of it and the argument after it.
    /// </summary>
    /// <param name="arguments">The arguments.</param>
    /// <param name="option">The option, as the invocation declares it.</param>
    public static IReadOnlyList<string> Without(IReadOnlyList<string> arguments, string option)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        ArgumentNullException.ThrowIfNull(option);

        var kept = new List<string>(arguments.Count);

        for (var at = 0; at < arguments.Count; at++)
        {
            if (option.EndsWith(Joins) ? arguments[at].StartsWith(option, StringComparison.Ordinal) : arguments[at] == option)
            {
                at += option.EndsWith(Joins) ? 0 : 1;
                continue;
            }

            kept.Add(arguments[at]);
        }

        return kept;
    }

    /// <summary>An option as its runner names it, without the <c>=</c> that ends it.</summary>
    /// <param name="option">The option, as the invocation declares it.</param>
    public static string NameOf(string option)
    {
        ArgumentNullException.ThrowIfNull(option);

        return option.EndsWith(Joins) ? option[..^1] : option;
    }

    /// <summary>
    /// What is wrong with how <paramref name="invocation"/>'s options give their values to a runner this knows, as the
    /// file's reader says it. GoogleTest reads a value only after a <c>=</c>: given one apart it prints its help, runs no
    /// test and exits 0, and its filter chooses tests, whatever it is declared for. One of ctest's options, or the filter
    /// option of a runner <see cref="FilterUnits"/> knows by its command, is known by its own name alone, and by that name
    /// every other rule of it is held: one that ends with a <c>=</c> would pass them all by.
    /// </summary>
    /// <param name="invocation">The invocation, merged for one operating system.</param>
    public static IEnumerable<string> Misread(ResolvedTestInvocation invocation)
    {
        ArgumentNullException.ThrowIfNull(invocation);

        IReadOnlyList<(string Key, string? Option)> options =
            [(FilterKey, invocation.FilterArg), ("excludeArg", invocation.ExcludeArg), ("labelArg", invocation.LabelArg)];

        foreach (var (key, option) in options)
        {
            if (option is null)
            {
                continue;
            }

            var name = NameOf(option);

            if (key != FilterKey && name == GoogleTestShards.Filter)
            {
                yield return $"{key} '{option}' chooses tests by name to GoogleTest, so "
                    + (key == "labelArg" ? "--label would read a label as a name" : "--exclude would run only the tests it names")
                    + "; leave it out, for GoogleTest has no option of its own for that";
            }
            else if (GoogleTestShards.Joined.Contains(option))
            {
                yield return $"{key} '{option}' is an option of GoogleTest's, which reads its value only after a '{Joins}': given it "
                    + $"apart, it prints its help, runs no test and exits 0; declare '{option}{Joins}'";
            }
            else if (name != option
                && (Ctest.SelectionOf(invocation.Runner, name) is not null || (key == FilterKey && FilterUnits.Of(invocation with { FilterArg = name }) is not null)))
            {
                yield return $"{key} '{option}' ends with a '{Joins}', which is for a runner that reads a value only after one, and this "
                    + $"one's option is known as '{name}' alone, which it reads a value after; declare '{name}'";
            }
        }
    }
}
