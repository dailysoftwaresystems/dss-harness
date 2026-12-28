namespace DssHarness.Core.Orchestration.Flow;

/// <summary>A submodule a run changes, and where what it commits there goes: what a person is asked of, and approves.</summary>
/// <param name="Path">Its path from the main tree's root, with forward separators.</param>
/// <param name="Repository">The repository its branch is pushed to (<see cref="SubmoduleBranches.RepositoryAsync"/>); null where it has no remote.</param>
public sealed record FlowSubmodule(string Path, string? Repository)
{
    /// <summary>The submodule and its repository, as a person reads them.</summary>
    public string Said => $"'{Output.ReportText.Printable(Path)}', which is {(Repository is { } at ? Output.ReportText.Printable(at) : "of no remote")}";
}

/// <summary>Which submodules an answer to a question lets the run change, kept with the question: the one record of what a person approved.</summary>
/// <param name="Answers">The answers of the question that let it.</param>
/// <param name="Submodules">The submodules the question showed.</param>
public sealed record FlowApproves(IReadOnlyList<string> Answers, IReadOnlyList<FlowSubmodule> Submodules)
{
    /// <summary>
    /// The submodules a person approved by their answers to <paramref name="questions"/>, as each answer stands now. One the workflow or the run's input gave
    /// approves none: the question that names the repository was shown to nobody.
    /// </summary>
    /// <param name="questions">The run's questions.</param>
    public static IReadOnlyList<FlowSubmodule> By(IEnumerable<FlowQuestion> questions)
        => [.. questions
            .Where(asked => asked is { State: "answered", Approves: { } approves, Given: [.., { By: "person" } last] } && approves.Answers.Contains(last.Answer, StringComparer.Ordinal))
            .SelectMany(asked => asked.Approves!.Submodules)
            .Distinct()];
}
