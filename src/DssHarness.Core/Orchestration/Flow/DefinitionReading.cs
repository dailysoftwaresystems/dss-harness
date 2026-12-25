using DssHarness.Core.Agents.Policy;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// How a workflow's file or an agent's file is read: as one a person edits now (<see cref="Edited"/>) - the repository's own
/// workflows and their agents, and a remote workflow resolved afresh - whose retired settings are refused, naming what to
/// delete; or as one an earlier release kept (<see cref="Kept"/>) - a remote workflow at the commit a run began with, and
/// the agents' files beside it, read from the run's own copy - which nobody edits, so its retired settings are read as a
/// run's frozen definition's are (<see cref="FrozenDefinition"/>): dropped, each in the one sentence
/// (<see cref="FrozenDefinition.Dropped"/>), never refused, for the refusal's remedy - deleting the line - is not there to
/// take.
/// </summary>
public sealed class DefinitionReading
{
    /// <summary>What the reading dropped and said, where the file is kept; null where it is edited, which drops nothing.</summary>
    private readonly Dropping? _dropped;

    private DefinitionReading(bool kept) => _dropped = kept ? new Dropping() : null;

    /// <summary>A file a person edits now: each retired setting refused where it stands.</summary>
    public static DefinitionReading Edited { get; } = new(kept: false);

    /// <summary>Whether the file is one an earlier release kept.</summary>
    public bool IsKept => _dropped is not null;

    /// <summary>Each retired setting dropped so far, in the one sentence, each once in the order first met; none where the file is edited.</summary>
    public IReadOnlyList<string> Dropped => _dropped?.Said ?? [];

    /// <summary>A file an earlier release kept: each retired setting dropped and said (<see cref="Dropped"/>).</summary>
    public static DefinitionReading Kept() => new(kept: true);

    /// <summary>
    /// How a run reads a file of <paramref name="workflow"/>: a remote workflow's from the run's own copy, kept - a file this
    /// build checked when the run began drops nothing, and one an earlier release kept drops what it retired since - and the
    /// repository's own as a person edits it.
    /// </summary>
    /// <param name="workflow">The workflow whose file is read; null for the run's own.</param>
    public static DefinitionReading OfRun(string? workflow) => workflow is not null && WorkflowRemote.Is(workflow) ? Kept() : Edited;

    /// <summary>
    /// Why <paramref name="rule"/> is no rule the file may declare (<see cref="AgentRule.Problem(string?)"/>), or null: a
    /// retired rule is none where the file is kept, for it is dropped instead (<see cref="Rules"/>).
    /// </summary>
    /// <param name="rule">The rule as the file writes it.</param>
    public string? RuleProblem(string? rule) => IsKept && AgentRule.IsRetired(rule) ? null : AgentRule.Problem(rule);

    /// <summary>
    /// The rules <paramref name="where"/> declares, as they are read: each of them where the file is edited - a retired
    /// one was refused already (<see cref="RuleProblem"/>) - and where it is kept, each retired one dropped and said.
    /// </summary>
    /// <param name="rules">The rules as the file lists them, each one that reads.</param>
    /// <param name="where">What declares them, as a sentence names it: <c>step 'fix'</c>.</param>
    public IReadOnlyList<string> Rules(IReadOnlyList<string> rules, string where)
    {
        ArgumentNullException.ThrowIfNull(rules);

        if (_dropped is not { } dropped)
        {
            return rules;
        }

        foreach (var rule in rules.Where(AgentRule.IsRetired))
        {
            dropped.Say(FrozenDefinition.Dropped(where, $"the restriction '{rule.Trim()}'", AgentRule.RetiredWhy));
        }

        return [.. rules.Where(rule => !AgentRule.IsRetired(rule))];
    }

    /// <summary>
    /// Whether the key <paramref name="key"/> of <paramref name="where"/>, which this build retired for
    /// <paramref name="why"/>, is dropped as it is read: where the file is kept, and then said; where it is edited it is
    /// not, and is refused naming why.
    /// </summary>
    /// <param name="where">What holds the key, as a sentence names it: <c>'advisor'</c>.</param>
    /// <param name="key">The key.</param>
    /// <param name="why">Why it no longer applies, the reason it is refused with where the file is edited.</param>
    public bool DropsKey(string where, string key, string why)
    {
        if (_dropped is not { } dropped)
        {
            return false;
        }

        dropped.Say(FrozenDefinition.Dropped(where, $"the key '{key}'", why));
        return true;
    }

    /// <summary>The sentences a kept file's reading said of what it dropped: each once, in the order first said.</summary>
    private sealed class Dropping
    {
        private readonly List<string> _said = [];
        private readonly HashSet<string> _known = new(StringComparer.Ordinal);

        /// <summary>Each sentence said, once, in the order first said.</summary>
        public IReadOnlyList<string> Said => _said;

        /// <summary>Keeps <paramref name="sentence"/> where it is not kept already.</summary>
        /// <param name="sentence">The sentence.</param>
        public void Say(string sentence)
        {
            if (_known.Add(sentence))
            {
                _said.Add(sentence);
            }
        }
    }
}
