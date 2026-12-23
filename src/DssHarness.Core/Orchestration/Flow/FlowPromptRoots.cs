using DssHarness.Core.Output;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// The names a prompt asked in no place of the flow is given - the advisor's, and the reporter's two - by the root each
/// starts with: the one table of them, asked by the definition's check of each read such a prompt makes, and by the fill of
/// each, which hands a root outside it nothing. So a root no fill gives never passes the check to fail where the agent is
/// asked, and the two never hold different names.
/// </summary>
internal sealed class FlowPromptRoots
{
    /// <summary>What the advisor's prompt is given: its question, the inputs, the bar, the texts and the run's own.</summary>
    public static readonly FlowPromptRoots Advisor = new("the advisor's prompt", ["question", "input", "recommendations", FlowRefusedReads.TextRoot, FlowRunValues.Root]);

    /// <summary>What the reporter's prompts are given: the status alone.</summary>
    public static readonly FlowPromptRoots Reporter = new("the reporter's prompts", ["status"]);

    private readonly string _prompt;
    private readonly IReadOnlyList<string> _roots;

    private FlowPromptRoots(string prompt, IReadOnlyList<string> roots)
    {
        _prompt = prompt;
        _roots = roots;
    }

    /// <summary>Whether the prompt is given the names under <paramref name="root"/>.</summary>
    /// <param name="root">A read's first name.</param>
    public bool Gives(string root) => _roots.Contains(root, StringComparer.Ordinal);

    /// <summary>Why a read of a root the prompt is not given is refused, as what follows the read itself.</summary>
    public string Ungiven => $"which {_prompt} may not read, given {ReportText.Listed(_roots.Select(root => $"'{root}'"), "and")} alone";

    /// <summary>What <paramref name="path"/> yields in the prompt's fill: what <paramref name="given"/> says of a root it is given, and nothing of any other.</summary>
    /// <param name="path">The path being read.</param>
    /// <param name="given">Reads a path of a root the table holds.</param>
    public FlowExpression.PathRead Read(FlowExpression.Path path, Func<FlowExpression.Path, FlowExpression.PathRead> given)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(given);

        return Gives(path.Root) ? given(path) : new(FlowValue.Missing, 0);
    }
}
