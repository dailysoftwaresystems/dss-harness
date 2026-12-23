namespace DssHarness.Tests;

public sealed partial class HelpTests
{
    /// <summary>
    /// Who gives a workflow's run step's input - what its template reads - is said so by each topic and document that tells
    /// of the step's inputs: one reading what an agent may have produced held as an agent's call's value is, one reading only
    /// the person's own configuration as a person's --input.
    /// </summary>
    [Fact]
    public void WhoGivesARunStepsInput_IsSaidSoWhereverTheStepsInputsAreTold()
    {
        var runners = Prose.Words(HelpText.Of("runners").StandardOutput);
        var workflows = Prose.Words(HelpText.Of("workflows").StandardOutput);
        var readme = Prose.Document("README.md");
        var architecture = Prose.Document("docs", "architecture.md");

        foreach (var (text, said) in new[]
        {
            (runners, "A workflow's run step gives an action's inputs as its own inputs' templates read them, and who gives each is what "
                + "its template reads, as the workflow's check reads every reference: one that reads what an agent may have produced"),
            (runners, "One that reads only text the template writes, the run's inputs, params, name, standing and counts, its later filterFrom "
                + "(run.laterFilterFrom) and the run facts is held as a person's --input is."),
            (workflows, "one that reads what an agent may have produced - a step's output, the work item of a forEach over one or of the "
                + "work-item group, a used workflow's input filled from one, the run's record of affected tests or its texts - is held as "
                + "an agent's run_runner call's value is"),
            (readme, "A workflow's own `run` step is held so too for each of its `inputs` whose template reads what an agent may have "
                + "produced"),
            (architecture, "and who gives each is what its template reads, decided by the definition's one reading of its references "
                + "(`WorkflowValidator.AgentMadeInputs`, every run step's read by one check of the definition the first time any is asked "
                + "and kept with the loaded definition"),
            (workflows, "One that reads only text it writes, the run's inputs, params, name, standing and counts, its later filterFrom "
                + "(run.laterFilterFrom) and the run facts is held as a person's --input is"),
            (readme, "as a person's `--input` for one that reads only the run's inputs, params, name, standing and counts, its later "
                + "`filterFrom` (`run.laterFilterFrom`) and its own facts"),
            (architecture, "one reading only its own text, the run's inputs, params, name, standing and counts, its later filterFrom "
                + "(`run.laterFilterFrom`) and the run facts as a person's"),
        })
        {
            Assert.Contains(said, text, StringComparison.Ordinal);
        }
    }
}
