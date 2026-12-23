namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// What a run found out about the projects of its configuration that declare no <c>buildOutputs</c>
/// (<see cref="OrchestratorLayout.BuildOutputsFile"/>): each entry a model found in the repository or a person named, and the
/// list of files each was chosen from - kept until every system a leg builds the project on has one, for the configuration's
/// reader refuses an entry that leaves one out.
/// </summary>
/// <param name="Schema">The form of the file.</param>
/// <param name="Projects">Each such project, in the order it was met.</param>
/// <param name="Steps">What each step's own legs lacked, and what its question asks for, by the step's instance, until it is written.</param>
/// <param name="Taken">The questions whose answers were taken.</param>
public sealed record BuildOutputsRecord(int Schema, IReadOnlyList<BuildOutputsOfProject> Projects, IReadOnlyDictionary<string, BuildOutputsOfStep> Steps, IReadOnlyList<string> Taken)
{
    /// <summary>The form this build writes and reads.</summary>
    public const int CurrentSchema = 1;

    /// <summary>A record that holds nothing yet.</summary>
    public static BuildOutputsRecord None { get; } = new(CurrentSchema, [], new Dictionary<string, BuildOutputsOfStep>(), []);

    /// <summary>What is known of <paramref name="project"/>, nothing where it was not met.</summary>
    /// <param name="project">The project's name.</param>
    public BuildOutputsOfProject Of(string project)
        => Projects.FirstOrDefault(known => Same(known.Project, project)) ?? new BuildOutputsOfProject(project, [], []);

    /// <summary>This record with <paramref name="project"/> in the place of what it knew of it.</summary>
    /// <param name="project">What is known of a project now.</param>
    public BuildOutputsRecord With(BuildOutputsOfProject project)
    {
        ArgumentNullException.ThrowIfNull(project);

        return this with
        {
            Projects = Projects.Any(known => Same(known.Project, project.Project))
                ? [.. Projects.Select(known => Same(known.Project, project.Project) ? project : known)]
                : [.. Projects, project],
        };
    }

    /// <summary>This record with what step <paramref name="instance"/> lacks and asks for, or with nothing of it where <paramref name="step"/> is null.</summary>
    /// <param name="instance">The step's instance.</param>
    /// <param name="step">What it lacks; null for nothing any more.</param>
    public BuildOutputsRecord With(string instance, BuildOutputsOfStep? step)
    {
        var steps = new Dictionary<string, BuildOutputsOfStep>(Steps, StringComparer.Ordinal);

        if (step is null)
        {
            _ = steps.Remove(instance);
        }
        else
        {
            steps[instance] = step;
        }

        return this with { Steps = steps };
    }

    private static bool Same(string one, string other) => string.Equals(one, other, StringComparison.OrdinalIgnoreCase);
}

/// <summary>What one step's legs lacked: it asks for these projects alone, never for another step's.</summary>
/// <param name="Projects">The projects, by name, in the order its legs named them.</param>
/// <param name="Asked">What its question asks for; null where it asks nothing.</param>
public sealed record BuildOutputsOfStep(IReadOnlyList<string> Projects, BuildOutputsAsked? Asked = null);

/// <summary>What a step's question asks for: the file that witnesses a project's build on one system.</summary>
/// <param name="Project">The project.</param>
/// <param name="System">The operating system.</param>
public sealed record BuildOutputsAsked(string Project, string System);

/// <summary>What is known of one project that declares no <c>buildOutputs</c>.</summary>
/// <param name="Project">The project's name.</param>
/// <param name="Entries">The file found for each system so far.</param>
/// <param name="Lists">The files each leg's build directory held, where its list was kept.</param>
/// <param name="ModelAsked">Whether a model was asked, which it is once for the run.</param>
/// <param name="Proposed">What the model answered, kept before anything of it is checked and until it was: one git did not answer the checking of is checked again, never asked again.</param>
/// <param name="Unfound">Why the model's answer left a system out, where it was asked and did; null otherwise.</param>
public sealed record BuildOutputsOfProject(string Project, IReadOnlyList<BuildOutputsEntry> Entries, IReadOnlyList<BuildOutputsListed> Lists, bool ModelAsked = false, string? Unfound = null, BuildOutputsProposal? Proposed = null);

/// <summary>One file, for one system, and who named it.</summary>
/// <param name="System">The operating system.</param>
/// <param name="Path">The file, by its path in the build directory.</param>
/// <param name="Model">The model that found it; null for a person's.</param>
/// <param name="File">The file of the repository whose line shows it; null for a person's.</param>
/// <param name="Line">That line, from one.</param>
/// <param name="Text">What the line says.</param>
/// <param name="Question">The question a person named it by; null for a model's.</param>
public sealed record BuildOutputsEntry(string System, string Path, string? Model = null, string? File = null, int? Line = null, string? Text = null, string? Question = null)
{
    /// <summary>Who named it, and what shows it, as a line says both.</summary>
    public string By => Question is { } question ? $"named by a person ({question})" : $"{File}:{Line?.ToString(global::System.Globalization.CultureInfo.InvariantCulture)}, found by {Model ?? "a model"}";
}

/// <summary>The list of one leg's build directory.</summary>
/// <param name="System">The operating system the leg ran on.</param>
/// <param name="Leg">The leg.</param>
/// <param name="File">The list (<see cref="Build.BuildOutputsList"/>).</param>
/// <param name="ConfigDirectory">The directory the project's build system names for the leg's configuration; null where it names none.</param>
public sealed record BuildOutputsListed(string System, string Leg, string File, string? ConfigDirectory = null);
