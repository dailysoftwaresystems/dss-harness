namespace DssHarness.Core.Orchestration.Flow;

/// <summary>A submodule a run changes, and where what it commits there goes: what a person is asked of, and approves.</summary>
/// <param name="Path">Its path from the main tree's root, with forward separators.</param>
/// <param name="Repository">The repository its branch is pushed to, as its remote's address names it (<see cref="SubmoduleBranches.ReadAsync"/>); null where it has no remote.</param>
/// <param name="Ssh">Where ssh takes the push instead, or that it cannot be told (<see cref="Git.SshHostNames.LeadsAsync"/>); null where it goes to the server that address names.</param>
public sealed record FlowSubmodule(string Path, string? Repository, string? Ssh = null)
{
    /// <summary>Where what is committed there goes, as a person reads it.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string To => $"{(Repository is { } at ? Output.ReportText.Printable(at) : "of no remote")}{(Ssh is { } ssh ? $", and {Output.ReportText.Printable(ssh)}" : string.Empty)}";

    /// <summary>
    /// Whether a person who approved this approved <paramref name="now"/>: the same place, or the server the address itself names, where they were told that ssh did not say which it is.
    /// </summary>
    /// <param name="now">The submodule as it is read now.</param>
    public bool Covers(FlowSubmodule now) => this == now || (Ssh == Git.SshHostNames.Untold && now == this with { Ssh = null });

    /// <summary>The submodule and its repository, as a person reads them.</summary>
    public string Said => $"'{Output.ReportText.Printable(Path)}', which is {To}";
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
