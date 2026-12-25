using System.Text;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>What an update of a repository's copies of a shipped workflow is asked.</summary>
/// <param name="DryRun">Whether what it would do is said, and nothing done.</param>
/// <param name="RemoveRetired">Whether a file this version ships no more, that nobody edited and no declared workflow names, is taken out.</param>
public sealed record ShippedUpdateRequest(bool DryRun, bool RemoveRetired);

/// <summary>How a repository's copy of one shipped workflow stands, as <c>validate-workflow</c> and <c>init</c> say it.</summary>
/// <param name="Workflow">The workflow.</param>
/// <param name="Older">How many of its files are as an earlier release shipped them.</param>
/// <param name="Edited">How many are edited, with a newer one of them to be had.</param>
/// <param name="By">The version that wrote it, where that is a newer one than this.</param>
/// <param name="Said">All that in a line; <see langword="null"/> where there is nothing to say.</param>
public sealed record ShippedTold(string Workflow, int Older, int Edited, string? By, string? Said);

/// <summary>
/// <c>init --update-workflows</c>: brings the files nobody edited of a repository's shipped workflow to what this version
/// ships, and puts this version's beside each edited one, which it never writes over.
/// </summary>
/// <remarks>
/// The workflow is held as it would stand before a word of it is written, and with it each other declared workflow, for one
/// may use it: an edited definition, and prompts and schemas of another version under it, may no longer hold together, and
/// then, or where that could not be looked at to its end, nothing is written over and the problems are said. A run
/// reads its prompts, its agents and its schemas from the main checkout as it goes, and goes on only under the definition it
/// began with; so in the main checkout a run that is not done, and reads the workflow, stops the update.
/// </remarks>
/// <param name="fileSystem">Reads and writes the files.</param>
/// <param name="platform">Tells a worktree from the main checkout, and compares paths.</param>
/// <param name="validation">Holds the workflows as they would stand.</param>
/// <param name="store">Reads the repository's runs.</param>
/// <param name="tool">The version of this tool.</param>
public sealed class ShippedCopiesUpdate(IFileSystem fileSystem, IHostPlatform platform, IWorkflowValidationService validation, OrchestrationStore store, IToolIdentityProvider tool) : DssHarness.Core.Application.IUseCase
{
    /// <summary>The option of <c>init</c> that asks for the update, without its dashes.</summary>
    public const string UpdateOption = "update-workflows";

    /// <summary>The option that has the update say what it would do alone.</summary>
    public const string DryRunOption = "dry-run";

    /// <summary>The option that has the update take out what is shipped no more.</summary>
    public const string RemoveRetiredOption = "remove-retired";

    private readonly ShippedCopies _copies = new(fileSystem, ShippedCopies.VersionOf(tool));

    /// <summary>How the files stand of each workflow a check found declared that this tool ships.</summary>
    /// <param name="report">What the check found.</param>
    public IReadOnlyList<ShippedTold> Told(WorkflowValidationReport report)
    {
        ArgumentNullException.ThrowIfNull(report);

        return
        [
            .. report.Workflows
                .Where(workflow => WorkflowTemplates.ShippedWorkflows.Contains(workflow.Name, StringComparer.Ordinal))
                .Select(workflow => Told(report.WorkflowsDirectory, workflow.Name)),
        ];
    }

    /// <summary>How the files of <paramref name="workflow"/> stand.</summary>
    /// <param name="workflowsDirectory">The tree's workflows directory.</param>
    /// <param name="workflow">One of <see cref="WorkflowTemplates.ShippedWorkflows"/>.</param>
    public ShippedTold Told(string workflowsDirectory, string workflow)
    {
        var copies = _copies.Read(Path.Combine(workflowsDirectory, workflow), workflow);
        var (older, edited) = ShippedCopies.Counts(copies);

        return new ShippedTold(workflow, older, edited, ShippedCopies.NewerThanThis(copies), _copies.Told(workflow, copies));
    }

    /// <summary>
    /// Has the record beside <paramref name="workflow"/> say what stands there (<see cref="ShippedCopies.Record"/>), and
    /// <paramref name="lines"/> that it was written, where it was; nothing where its directory leads out.
    /// </summary>
    /// <param name="layout">The tree.</param>
    /// <param name="workflow">One of <see cref="WorkflowTemplates.ShippedWorkflows"/>.</param>
    /// <param name="lines">Takes the line.</param>
    public void Record(HarnessLayout layout, string workflow, ICollection<string> lines)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(lines);

        if (ShippedCopies.LeadsOut(fileSystem, layout.WorkflowsDirectory, workflow, [], platform.PathComparison) is null)
        {
            Record(layout.WorkflowDirectory(workflow), workflow, [], lines);
        }
    }

    /// <summary>Updates the files of <paramref name="workflow"/>, or says what that would do.</summary>
    /// <param name="layout">The tree.</param>
    /// <param name="workflow">One of <see cref="WorkflowTemplates.ShippedWorkflows"/>, declared by the tree's configuration.</param>
    /// <param name="declared">Every workflow the configuration declares.</param>
    /// <param name="request">What is asked.</param>
    /// <param name="lines">Takes a line for each file as it is done, so what was done before a failure is said with it.</param>
    /// <param name="cancellationToken">Stops it between two files; each is written whole or not at all, and the next update does the rest.</param>
    /// <returns>Why it stopped with files left to update; <see langword="null"/> where it did not.</returns>
    /// <exception cref="HarnessException">A file could not be read or written (<see cref="HarnessExit.FileFailed"/>), naming it; what was written before it stays.</exception>
    public async Task<string?> UpdateAsync(
        HarnessLayout layout,
        string workflow,
        IReadOnlyList<string> declared,
        ShippedUpdateRequest request,
        ICollection<string> lines,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentException.ThrowIfNullOrWhiteSpace(workflow);
        ArgumentNullException.ThrowIfNull(declared);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(lines);

        var directory = layout.WorkflowDirectory(workflow);
        var there = _copies.Read(directory, workflow);
        var ships = WorkflowTemplates.FilesOf(workflow);
        var lacking = ships.Except(there.Select(copy => copy.File), StringComparer.Ordinal).ToList();

        // Nothing of the workflow is there: what follows writes it whole, as this version ships it.
        if (there.Count == 0)
        {
            if (request.DryRun)
            {
                lines.Add(Would($"write {Shown(workflow)}/, {ReportText.Counted(lacking.Count, "file")}"));
            }

            return null;
        }

        if (ShippedCopies.NewerThanThis(there) is { } newer)
        {
            return $"{Shown(workflow)}/ was written by version {newer}, and this is {_copies.Version}: updating it needs {ToolPackage.Command} {newer} or later. Nothing of it was written.";
        }

        if (ShippedCopies.LeadsOut(fileSystem, layout.WorkflowsDirectory, workflow, ships.Concat(there.Select(copy => copy.File)), platform.PathComparison) is { } outside)
        {
            return $"{outside}. Nothing of it was written.";
        }

        var older = there.Where(copy => copy is { Ships: true, Standing: ShippedStanding.Older }).ToList();
        var edited = there.Where(copy => copy is { Ships: true, Standing: ShippedStanding.Edited }).ToList();
        var retired = there.Where(copy => !copy.Ships).ToList();
        var held = older.Count + lacking.Count + retired.Count == 0 ? Held.Nothing
            : await HeldAsync(layout, workflow, declared, [.. older.Select(copy => copy.File), .. lacking], request.DryRun, lines, cancellationToken).ConfigureAwait(false);

        if (held.Problems.Count > 0)
        {
            // Nothing a run reads is touched: only files of a new name are written.
            Beside(directory, workflow, edited, request.DryRun, lines, cancellationToken);

            var mend = there.Any(copy => copy is { Ships: true, Standing: ShippedStanding.Edited or ShippedStanding.EditedFromThis })
                ? "bring what this version's of each edited file says over to yours"
                : "mend what it names";

            return $"the {workflow} workflow {(held.Whole ? "would not hold" : "could not be looked at to its end")} with its {ReportText.Counted(older.Count, "unedited file")} brought to version {_copies.Version}, "
                + $"so none was written over; {mend}, then run it again:{Listed(held.Problems)}";
        }

        var untouched = retired.Where(copy => copy.Standing == ShippedStanding.Older && held.Told && !held.Named.Contains(copy.File)).ToList();
        var removed = request.RemoveRetired ? untouched : [];
        var missing = lacking.Where(held.Named.Contains).ToList();

        if (missing.FirstOrDefault(file => fileSystem.KindOf(ShippedCopies.PathOf(directory, file)) != PathKind.None) is { } taken)
        {
            return $"'{Shown(workflow, taken)}' is no file, and the definition names a file there, which this version ships: move away what is there. Nothing of the workflow was written.";
        }

        if (older.Count + removed.Count + missing.Count > 0 && Unfinished(layout, workflow) is [_, ..] runs)
        {
            return $"{ReportText.Counted(runs.Count, "run")} not done would go on under files that changed: a run reads its prompts, agents and schemas from the main checkout as it goes, and goes on only under the "
                + $"definition it began with. No file of the {workflow} workflow was written; let each end, or delete it, or run this in a worktree, whose merge changes them the same:{Listed(runs)}";
        }

        // What a definition names before it, and the workflow's own last, so whatever ends this leaves a definition that names
        // what is there.
        foreach (var (file, was) in older.Select(copy => (copy.File, Was: (string?)copy.Digest)).Concat(missing.Select(file => (File: file, Was: (string?)null))).OrderBy(entry => Rank(workflow, entry.File)))
        {
            cancellationToken.ThrowIfCancellationRequested();

            var shown = Shown(workflow, file);

            if (request.DryRun)
            {
                lines.Add(Would(was is null ? $"write {shown}, which the definition names" : $"update {shown}"));
            }
            else if (Put(directory, file, shown, WorkflowTemplates.TextOf(file, workflow)!, was, cancellationToken))
            {
                lines.Add($"{(was is null ? "created" : "updated")} {shown}");
            }
            else
            {
                Record(directory, workflow, [], lines);

                return $"'{shown}' was changed while this ran, and is left as it is now; what was written before it stays, and the same command looks at it all again.";
            }
        }

        Beside(directory, workflow, edited, request.DryRun, lines, cancellationToken);

        foreach (var copy in removed)
        {
            cancellationToken.ThrowIfCancellationRequested();
            lines.Add(Remove(directory, workflow, copy, request.DryRun));
        }

        foreach (var copy in retired.Except(removed))
        {
            lines.Add($"note    {Shown(workflow, copy.File)} is shipped no more" + (untouched.Contains(copy)
                ? $", nobody edited it and no declared workflow names it: 'init --{UpdateOption} --{RemoveRetiredOption}' takes it out"
                : copy.Standing != ShippedStanding.Older ? ", and is left: it is edited"
                : held.Told ? ", and is left: a declared workflow names it"
                : ", and is left: what every declared workflow names cannot be told"));
        }

        if (held.Told && lacking.Except(missing).ToList() is [_, ..] unnamed)
        {
            lines.Add($"note    this version ships {ReportText.Counted(unnamed.Count, "file")} the definition of {Shown(workflow)}/ does not name, not written: {string.Join(", ", unnamed)}");
        }

        if (older.Count + edited.Count == 0)
        {
            lines.Add($"kept    {Shown(workflow)}/ (no file of it is behind version {_copies.Version})");
        }

        if (older.Count > 0 && layout.IsWorktree(platform))
        {
            lines.Add("note    this is a worktree: a run reads the main checkout's files, so a run not done as this is merged there goes on under changed files, or not at all where a definition changed");
        }

        if (!request.DryRun)
        {
            Record(directory, workflow, [], lines);
        }

        return null;
    }

    /// <summary>What holding the workflows as they would stand came to.</summary>
    /// <param name="Problems">Each problem one would have that it does not have now, or that kept it from being looked at to its end.</param>
    /// <param name="Whole">Whether every look that found a problem went to its end.</param>
    /// <param name="Told">Whether what every declared workflow names of this one's files is known.</param>
    /// <param name="Named">The files of this one that a declared workflow would name.</param>
    private sealed record Held(IReadOnlyList<string> Problems, bool Whole, bool Told, IReadOnlySet<string> Named)
    {
        /// <summary>Nothing to hold, for nothing would change.</summary>
        public static Held Nothing { get; } = new([], Whole: true, Told: true, new HashSet<string>());
    }

    /// <summary>The order a workflow's files are written in: what definitions name, those of the workflows it uses, its own.</summary>
    private static int Rank(string workflow, string file)
        => file == $"{workflow}{HarnessLayout.WorkflowFileExtension}" ? 2 : file.EndsWith(HarnessLayout.WorkflowFileExtension, StringComparison.Ordinal) ? 1 : 0;

    private static string Shown(string workflow, string? file = null) => $"{HarnessLayout.WorkflowsDirectoryRelative}/{workflow}{(file is null ? string.Empty : $"/{file}")}";

    private static string Would(string what) => $"would   {what}";

    private static string Listed(IEnumerable<string> entries) => string.Concat(entries.Select(entry => $"{Environment.NewLine}  - {entry}"));

    /// <summary>
    /// Holds <paramref name="workflow"/>, and each other declared one that uses it, as they would stand with this version's of
    /// <paramref name="changed"/> written. Which use it is told with every remote use left as written, for no remote workflow
    /// uses a local one, so nothing is fetched to tell; and a dry run fetches nothing at all, saying what it could not hold.
    /// </summary>
    private async Task<Held> HeldAsync(
        HarnessLayout layout,
        string workflow,
        IReadOnlyList<string> declared,
        IReadOnlyList<string> changed,
        bool dryRun,
        ICollection<string> lines,
        CancellationToken cancellationToken)
    {
        var directory = layout.WorkflowDirectory(workflow);
        var planned = changed.ToDictionary(file => ShippedCopies.PathOf(directory, file), file => WorkflowTemplates.TextOf(file, workflow)!, StringComparer.Ordinal);
        var named = new HashSet<string>(StringComparer.Ordinal);
        var told = true;

        string? TextOf(string file)
        {
            var path = ShippedCopies.PathOf(directory, file);

            return planned.GetValueOrDefault(path) ?? (fileSystem.IsFileOrRaise(path) ? fileSystem.ReadAllText(path) : null);
        }

        foreach (var name in declared.Where(name => name != workflow).Prepend(workflow))
        {
            var own = name == workflow;

            if (!own)
            {
                if (await ResolvedAsync(layout, name, planned: null).ConfigureAwait(false) is not { } uses)
                {
                    // It does not read, or uses what does not resolve: it holds no more now than after, and what it names is unknown.
                    told = false;
                    continue;
                }

                if (!Uses(uses, workflow))
                {
                    continue;
                }
            }

            if (dryRun && await ResolvedAsync(layout, name, planned).ConfigureAwait(false) is { } local && WorkflowFiles.Steps(local).Any(placed => placed.Step.UseSource is not null))
            {
                lines.Add($"note    '{name}' uses a remote workflow, and a dry run fetches nothing: whether it would hold is told as the update is made");
                named.UnionWith(WorkflowFiles.AllUnder(local, TextOf, workflow).Files);
                continue;
            }

            var then = await CheckAsync(name, planned).ConfigureAwait(false);

            if (then.Looked is { } definition)
            {
                named.UnionWith(WorkflowFiles.AllUnder(definition, TextOf, workflow).Files);
            }

            if (then.Holds)
            {
                continue;
            }

            // The workflow itself must have been looked at to its end: what a look that stopped did not reach, nobody knows.
            if (own && then.Looked is null)
            {
                return new Held(then.Lines, Whole: false, Told: false, named);
            }

            var now = await CheckAsync(name, null).ConfigureAwait(false);

            // A problem it has already - a runner the configuration does not declare - is none the update makes; but only
            // two looks that both went to their end say that by their lines.
            var problems = now.Holds || (now.Looked is null) != (then.Looked is null) ? then.Lines : [.. then.Lines.Except(now.Lines, StringComparer.Ordinal)];

            if (problems.Count > 0)
            {
                return new Held(problems, Whole: then.Looked is not null, Told: false, named);
            }

            told &= then.Looked is not null;
        }

        if (named.Count > 0)
        {
            named.Add($"{workflow}{HarnessLayout.WorkflowFileExtension}");
        }

        return new Held([], Whole: true, told, named);

        async Task<WorkflowCheck> CheckAsync(string name, IReadOnlyDictionary<string, string>? with)
            => (with is null
                ? await validation.CheckAsync(layout.RepositoryRoot, name, cancellationToken).ConfigureAwait(false)
                : await validation.CheckAsync(layout.RepositoryRoot, name, with, cancellationToken).ConfigureAwait(false)).Workflows.Single();
    }

    /// <summary>
    /// The declared workflow <paramref name="name"/> with each local use resolved and each remote one left as written, as it
    /// stands or as it would with <paramref name="planned"/> written; <see langword="null"/> where it does not read or a use does not resolve.
    /// </summary>
    private async Task<WorkflowDefinition?> ResolvedAsync(HarnessLayout layout, string name, IReadOnlyDictionary<string, string>? planned)
    {
        var file = $"{name}/{name[(name.LastIndexOf('/') + 1)..]}{HarnessLayout.WorkflowFileExtension}";

        string? Read(string relative)
        {
            var path = ShippedCopies.PathOf(layout.WorkflowsDirectory, relative);

            return planned?.GetValueOrDefault(path) ?? (fileSystem.IsFileOrRaise(path) ? fileSystem.ReadAllText(path) : null);
        }

        if (Read(file) is not { } text)
        {
            return null;
        }

        try
        {
            var (definition, problems, _) = await WorkflowResolver
                .ResolveAsync(WorkflowFileParser.Parse(file, text), name, new WorkflowResolution(Read, PathComparison: platform.PathComparison, RemoteLeftAsWritten: true))
                .ConfigureAwait(false);

            return problems.Count == 0 ? definition : null;
        }
        catch (HarnessException unread) when (KnownCauses.Answerable(unread))
        {
            return null;
        }
    }

    /// <summary>Whether <paramref name="definition"/> uses <paramref name="workflow"/>, or a workflow in its folder.</summary>
    private static bool Uses(WorkflowDefinition definition, string workflow)
        => FlowScope.Declared(definition).Any(step => step.Step.Use is { } use && WorkflowFiles.PlaceOf(workflow, use.Name) is not null);

    /// <summary>
    /// Puts <paramref name="text"/> at <paramref name="file"/> while what stands there is still what was looked at: of the
    /// digest <paramref name="was"/>, or nothing where that is null (<see cref="IFileSystem.WriteAtomicOver"/>).
    /// </summary>
    /// <returns>Whether it was put there: false where something else stands there now, left as it is.</returns>
    private bool Put(string directory, string file, string shown, string text, string? was, CancellationToken cancellationToken)
    {
        var path = ShippedCopies.PathOf(directory, file);
        var put = false;

        Changed(shown, () => put = fileSystem.WriteAtomicOver(
            path,
            stream => stream.Write(Encoding.UTF8.GetBytes(text)),
            () => was is null ? fileSystem.KindOf(path) == PathKind.None : _copies.DigestAt(directory, file) == was,
            cancellationToken));

        return put;
    }

    /// <summary>
    /// Puts this version's of each edited file beside it, under a name that ends in no extension a workflow, an agent, a prompt
    /// or a schema is named by, and notes it as given; what is there under that name stays, whatever it is.
    /// </summary>
    private void Beside(string directory, string workflow, IReadOnlyList<ShippedCopy> edited, bool dryRun, ICollection<string> lines, CancellationToken cancellationToken)
    {
        if (edited.Count == 0)
        {
            return;
        }

        foreach (var copy in edited)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var beside = $"{copy.File}.shipped-{_copies.Version}";
            var path = ShippedCopies.PathOf(directory, beside);
            var shown = Shown(workflow, copy.File);

            if (fileSystem.KindOf(path) != PathKind.None)
            {
                lines.Add($"kept    {shown} (edited: left as it is, and so is {Shown(workflow, beside)}, there already)");
            }
            else if (dryRun)
            {
                lines.Add(Would($"write {Shown(workflow, beside)}, this version's, beside {shown}, which is edited and stays"));
            }
            else
            {
                Changed(Shown(workflow, beside), () => fileSystem.WriteAllTextAtomic(path, WorkflowTemplates.TextOf(copy.File, workflow)!, CancellationToken.None));
                lines.Add($"created {Shown(workflow, beside)}: this version's, to compare with {shown}, which is edited and was left as it is; delete it once you have");
            }
        }

        if (!dryRun)
        {
            Record(directory, workflow, [.. edited.Select(copy => copy.File)], lines);
        }
    }

    private string Remove(string directory, string workflow, ShippedCopy copy, bool dryRun)
    {
        var shown = Shown(workflow, copy.File);

        if (dryRun)
        {
            return Would($"remove {shown}, which is shipped no more and nobody edited");
        }

        if (_copies.DigestAt(directory, copy.File) != copy.Digest)
        {
            return $"kept    {shown} (it changed while this ran)";
        }

        Changed(shown, () => fileSystem.DeleteFile(ShippedCopies.PathOf(directory, copy.File)));

        return $"removed {shown} (shipped no more, and nobody edited it)";
    }

    private void Record(string directory, string workflow, IReadOnlyCollection<string> given, ICollection<string> lines)
    {
        var stood = false;
        var written = false;
        var shown = Shown(workflow, ShippedCopies.RecordName);

        Changed(shown, () =>
        {
            stood = fileSystem.IsFileOrRaise(ShippedCopies.PathOf(directory, ShippedCopies.RecordName));
            written = _copies.Record(directory, workflow, given);
        });

        var said = $" {shown} (what this tool wrote there, by which a later version tells a file nobody edited; commit it)";

        // Said once, as what was done to it first: an update writes it more than once.
        if (written && !lines.Any(line => line.EndsWith(said, StringComparison.Ordinal)))
        {
            lines.Add((stood ? "updated" : "created") + said);
        }
    }

    /// <summary>Does <paramref name="change"/>, a file failure of it said naming <paramref name="shown"/>, in that failure's code.</summary>
    private static void Changed(string shown, Action change)
    {
        try
        {
            change();
        }
        catch (Exception refused) when (KnownCauses.FileFailure(refused))
        {
            throw KnownCauses.UnplacedInOtherWords(refused, why => $"'{shown}' could not be changed: {ReportText.Sentence(why)} What was written before it, each named above, stays, and the same command does the rest.");
        }
    }

    /// <summary>
    /// Each run of the repository's that is not done and reads <paramref name="workflow"/> - runs it, or one that uses it or a
    /// workflow in its folder - in the words the refusal names it by; none in a worktree, whose files no run reads.
    /// </summary>
    private List<string> Unfinished(HarnessLayout layout, string workflow)
    {
        var runs = new List<string>();

        if (layout.IsWorktree(platform))
        {
            return runs;
        }

        foreach (var run in store.Orchestrators(layout))
        {
            var ways = $"'{ToolPackage.Command} {FlowService.ResumeCommand} {run.Name}' goes on with it, '{ToolPackage.Command} {OrchestratorService.DeleteCommand} {run.Name}' deletes it";

            try
            {
                var state = store.ReadFlowState(run);

                // One that has its definition and no state yet is beginning. An orchestrator made by hand has neither.
                if (state?.Status != nameof(FlowRunStatus.Done) && (state?.Definition == workflow || Reads(run, workflow)))
                {
                    runs.Add($"{run.Name}, {state?.Status.ToLowerInvariant() ?? "begun and with no state yet"}: {ways}");
                }
            }
            catch (HarnessException unread) when (KnownCauses.Answerable(unread))
            {
                runs.Add($"{run.Name}, whose state does not read, so whether it is done cannot be told ({unread.Message.TrimEnd('.')}): {ways}");
            }
        }

        return runs;
    }

    private bool Reads(OrchestratorLayout run, string workflow)
        => store.ReadDefinition(run) is { } frozen && (frozen.Name == workflow || Uses(frozen, workflow));
}
