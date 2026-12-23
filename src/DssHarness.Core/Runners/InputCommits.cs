using DssHarness.Core.Agents.Runtime;
using DssHarness.Core.Git;

namespace DssHarness.Core.Runners;

/// <summary>
/// The commits a run's inputs name, each resolved to the full id of the one commit of a tree it begins
/// (<see cref="AgentCommit.ResolveIdAsync"/>): once for the whole run where the values are given, so every leg - a host's
/// copy, a shallow one among them - is handed the same commit (<see cref="GivenAsync"/>), and on the machine a leg runs on,
/// of the tree it runs in, for every value whoever gave it (<see cref="HeldAsync"/>) - each refusal said one way.
/// </summary>
public static class InputCommits
{
    /// <summary>
    /// <paramref name="value"/>, of <paramref name="input"/>'s commit kind - or a list of commits - with each id the full id
    /// of the one commit of the tree at <paramref name="root"/> it begins, a list's written as a list is
    /// (<see cref="ActionInput.ListValue"/>); or each id that begins none, or several, as a refusal says it.
    /// </summary>
    /// <param name="git">The harness's own git.</param>
    /// <param name="root">The root of the tree, which git is asked in.</param>
    /// <param name="input">The input, whose kind - or whose items' - is a commit's.</param>
    /// <param name="value">Its value, one its kind takes.</param>
    /// <param name="named">The input as a refusal names it.</param>
    /// <param name="cancellationToken">Stops git.</param>
    /// <returns>The value with full ids, null where an id was refused; and each refusal, none where every id resolved.</returns>
    public static async Task<(string? Held, IReadOnlyList<string> Unheld)> HeldAsync(
        IGitClient git,
        string root,
        ActionInput input,
        string value,
        string named,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(value);

        var ids = new List<string>();
        var unheld = new List<string>();

        foreach (var id in input.Kind == InputKind.List ? ActionInput.ListItems(value) : [value])
        {
            var (full, refusal) = await AgentCommit.ResolveIdAsync(git, root, id, cancellationToken).ConfigureAwait(false);

            if (full is null)
            {
                unheld.Add($"{named} names the commit '{id}' in the tree at '{root}', which {refusal}");
            }
            else
            {
                ids.Add(full);
            }
        }

        // Each a full id git named, so one word: a list of them is never refused.
        return (unheld.Count == 0 ? ActionInput.ListValue(ids, out _) : null, unheld);
    }

    /// <summary>
    /// <paramref name="given"/> with each value given to a commit - an input of the commit kind, or a list of commits, under
    /// every declaration of its name <paramref name="file"/> holds, the action's and each step's - the full ids of the commits
    /// of the tree at <paramref name="root"/> it begins (<see cref="HeldAsync"/>): resolved once where the run's values are
    /// given, so every leg is handed the one commit, and none resolves a start of an id against a history of its own. A name
    /// one declaration takes as a commit and another as something else keeps its value as given, each leg resolving it where
    /// it runs, since a full id would change what the other declaration is given.
    /// </summary>
    /// <param name="git">The harness's own git.</param>
    /// <param name="root">The root of the tree the run's legs are synced from.</param>
    /// <param name="file">The steps the run runs.</param>
    /// <param name="given">The values given, each one its input takes.</param>
    /// <param name="cancellationToken">Stops git.</param>
    /// <returns>The values, each commit's full; and each refusal of an id that begins no commit of the tree, or several.</returns>
    public static async Task<(IReadOnlyDictionary<string, string> Given, IReadOnlyList<string> Unheld)> GivenAsync(
        IGitClient git,
        string root,
        ActionFile file,
        IReadOnlyDictionary<string, string> given,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(given);

        var declared = file.Inputs.Select(input => (Input: input, Step: (string?)null))
            .Concat(file.Steps.SelectMany(step => step.Inputs.Select(input => (Input: input, Step: (string?)step.Name))))
            .ToLookup(declaration => declaration.Input.Name, StringComparer.Ordinal);
        Dictionary<string, string>? held = null;
        var unheld = new List<string>();

        foreach (var (name, value) in given)
        {
            if (declared[name].ToList() is not [var first, ..] declarations
                || declarations.Any(declaration => declaration.Input.FormKind != InputKind.Commit))
            {
                continue;
            }

            var (full, refused) = await HeldAsync(git, root, first.Input, value, ActionInputs.Named(name, first.Step), cancellationToken).ConfigureAwait(false);

            unheld.AddRange(refused);

            if (full is not null && full != value)
            {
                (held ??= new Dictionary<string, string>(given, StringComparer.Ordinal))[name] = full;
            }
        }

        return (held ?? given, unheld);
    }
}
