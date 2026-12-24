using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using DssHarness.Core.Agents.Isolation;
using DssHarness.Core.Build;
using DssHarness.Core.Configuration;
using DssHarness.Core.Execution;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Git;
using DssHarness.Core.Output;
using DssHarness.Core.Platform;
using DssHarness.Core.Repository;
using DssHarness.Core.Results;

namespace DssHarness.Core.Orchestration.Flow;

/// <summary>
/// Fills in the <c>buildOutputs</c> of a project whose build nothing witnessed because its configuration names no file it
/// makes. A model is asked once in a run for each project (<see cref="IBuildOutputsReader"/>), and each file it names is
/// checked here: it stands in the list of what every leg of that system left, as one the build tool says the build makes and
/// that build wrote (<see cref="BuiltFile.Witnesses"/>); and the committed line it cites is there, says what the model wrote and
/// names the file. Of a system no leg ran on there is no list: the line names the file, and says its directory or the file of a
/// system that has a list stands in the same one. What does not hold is dropped and never asked for again. Once every system a leg builds the project on has its file, they are written into
/// config.json, that file alone is committed on the run's branch, and the step runs again. What the repository does not
/// show is a person's to say, one system at a time, with what was found already said beside it.
/// </summary>
/// <remarks>
/// Nothing is written until every system has a file, for the configuration's reader refuses an entry that leaves out a system
/// a declared leg builds on; until then what was found is kept in the run (<see cref="BuildOutputsRecord"/>). It is written
/// into the file as it stands then, under the main tree's lock, that one value alone (<see cref="ConfigText"/>) - and not at
/// all over edits of the file nobody committed, or where the project has come to declare them. The attempt that writes holds the
/// main tree whole (<see cref="FlowStepRun.WritesConfig"/>), so one that found the files without holding it leaves the write to
/// the next. A step asks for the projects its own legs lacked alone, and where another step asks for the same file already it
/// waits on that question (<see cref="FlowStepResult.AskedBy"/>).
/// </remarks>
/// <param name="reader">Asks the model.</param>
/// <param name="configs">Reads the configuration.</param>
/// <param name="git">Reads the main tree's branch, status and commits.</param>
/// <param name="publisher">Commits the configuration.</param>
/// <param name="fileSystem">Reads the lists, and keeps what was found.</param>
/// <param name="isolation">Decides the isolation the commit's hooks run inside.</param>
/// <param name="ledger">Keeps the commit among the run's.</param>
public sealed class BuildOutputsFill(IBuildOutputsReader reader, IConfigStore configs, IGitClient git, IGitPublisher publisher, IFileSystem fileSystem, IAgentIsolation isolation, FoldLedger ledger)
{
    /// <summary>How many files of a list a question shows; the list it names holds every one.</summary>
    private const int Shown = 30;

    /// <summary>Why no file the build tool keeps for itself is taken.</summary>
    private const string ToolsOwn = "it is one the build tool keeps for itself, there whatever was built";

    private readonly ConfigCommit _commit = new(configs, git, publisher, fileSystem, isolation, ledger);

    /// <summary>What a run does where CMake configured a build with another compiler than its toolchain declares.</summary>
    internal CompilerIdFill Compilers { get; } = new(new ConfigCommit(configs, git, publisher, fileSystem, isolation, ledger), configs, fileSystem);

    /// <summary>One at a time in this process, for two steps may build one project side by side and only one is to ask of it.</summary>
    private readonly SemaphoreSlim _turn = new(1, 1);

    /// <summary>
    /// What a step whose legs lack their project's <c>buildOutputs</c> does: runs again, once they are written and committed;
    /// or asks its person. Null where none of the projects is without them any more and nothing was to be written - the step
    /// then ends as its legs did.
    /// </summary>
    /// <param name="run">The step.</param>
    /// <param name="place">The run.</param>
    /// <param name="context">The repository and its configuration, as the step's legs read them.</param>
    /// <param name="layout">The run's layout.</param>
    /// <param name="lines">Each line of the step's legs.</param>
    /// <param name="runDirectory">Where their records are.</param>
    /// <param name="cancellationToken">Stops the model and the wait for the main tree's lock.</param>
    public async Task<FlowStepResult?> FillAsync(FlowStepRun run, FlowRunPlace place, HarnessContext context, OrchestratorLayout layout, IReadOnlyList<LedgerLine> lines, string runDirectory, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(place);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(lines);

        await _turn.WaitAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            var known = Read(layout);
            var met = new List<string>();

            foreach (var line in lines.Where(line => line.Lacks == BuildLacks.Undeclared))
            {
                if (!context.Config.Legs.TryGetValue(line.Leg, out var leg) || VariantKey.ProjectFor(context.Config, leg) is not { } project)
                {
                    continue;
                }

                var list = new LegRecords(runDirectory, line.Leg).PhaseLog(BuildOutputsList.Phase);
                var of = known.Of(project.Name);

                known = known.With(of with
                {
                    Lists =
                    [
                        .. of.Lists.Where(listed => listed.Leg != line.Leg),
                        .. fileSystem.IsFileOrUnlooked(list)
                            ? [new BuildOutputsListed(SystemOf(leg), line.Leg, list, BuildAdapters.Find(project.Type)?.ConfigDirectoryOf(context.Config, project, VariantKey.For(context.Config, leg, leg.Os)))]
                            : Array.Empty<BuildOutputsListed>(),
                    ],
                });
                met.Add(project.Name);
            }

            return met.Count == 0
                ? null
                : await SettledAsync(run, place, context, layout, known.With(run.Instance, new([.. met.Distinct(StringComparer.OrdinalIgnoreCase)])), problem: null, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _ = _turn.Release();
        }
    }

    /// <summary>
    /// What a step does before any leg of it runs: settles a write of config.json a run that was stopped left; takes the answer a
    /// person gave the step's question, where its attempt goes on with one not taken yet - the file is kept where it holds, and
    /// asked for again, saying why, where it does not; and writes what is known, where its attempt was made to. Null where there
    /// is none of it, and the step's legs run.
    /// </summary>
    /// <param name="run">The step.</param>
    /// <param name="place">The run.</param>
    /// <param name="context">The repository and its configuration.</param>
    /// <param name="layout">The run's layout.</param>
    /// <param name="cancellationToken">Stops the wait for the main tree's lock.</param>
    public async Task<FlowStepResult?> BeganAsync(FlowStepRun run, FlowRunPlace place, HarnessContext context, OrchestratorLayout layout, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(place);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(layout);

        await _turn.WaitAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            if (_commit.IsUnsettled(layout))
            {
                if (!run.WritesConfig)
                {
                    return Again("a run that was stopped left a write of config.json unsettled, which the step settles first, holding the main tree", writes: true);
                }

                var (said, refused) = await _commit.SettledAsync(run, place, context, layout, cancellationToken).ConfigureAwait(false);

                if (refused is not null)
                {
                    return Asks(run, refused, Refusal);
                }

                if (said is not null)
                {
                    return Again($"{said}; the step runs again");
                }
            }

            var known = Read(layout);

            if (!known.Steps.TryGetValue(run.Instance, out var step))
            {
                return null;
            }

            // Its legs run, or another question's owner takes the answer: what its earlier legs lacked is not what it goes on by.
            if (!run.WritesConfig || (run.Answers.LastOrDefault() is { } given && given.Attempt == run.Attempt && given.Kind != FlowQuestions.BuildOutputs))
            {
                Keep(layout, known.With(run.Instance, step: null));
                return null;
            }

            string? problem = null;

            if (run.Answers.LastOrDefault() is { Kind: FlowQuestions.BuildOutputs, Answer: FlowQuestions.Choose, Text: { } text } answer && answer.Attempt == run.Attempt
                && !known.Taken.Contains(answer.Question, StringComparer.Ordinal) && step.Asked is { } asked)
            {
                var of = known.Of(asked.Project);
                var path = Chosen(context.Config, of, asked.System, text.Trim(), out problem);
                known = known with { Taken = [.. known.Taken, answer.Question] };

                if (path is not null && !of.Entries.Any(entry => PlatformNames.Same(entry.System, asked.System)))
                {
                    known = known.With(of with { Entries = [.. of.Entries, new BuildOutputsEntry(asked.System, path, Question: answer.Question)] });
                }
            }

            return await SettledAsync(run, place, context, layout, known.With(run.Instance, step with { Asked = null }), problem, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _ = _turn.Release();
        }
    }

    /// <summary>
    /// Goes on with what is known of the projects the step's own legs lacked: a model asked of each it was not asked of; every
    /// one whose systems all have a file written and committed, by an attempt that holds the main tree, else by the next; and
    /// the first system left asked for.
    /// </summary>
    private async Task<FlowStepResult?> SettledAsync(FlowStepRun run, FlowRunPlace place, HarnessContext context, OrchestratorLayout layout, BuildOutputsRecord known, string? problem, CancellationToken cancellationToken)
    {
        Keep(layout, known);

        HarnessConfig config;

        try
        {
            config = configs.Load(context.Layout.ConfigFile);
        }
        catch (ConfigException unread)
        {
            return Asks(run, $"config.json does not read now: {ReportText.Sentence(unread.Message)} Put it right, then answer retry.", Refusal);
        }

        var undeclared = known.Steps[run.Instance].Projects
            .Select(name => config.Projects.FirstOrDefault(project => string.Equals(project.Name, name, StringComparison.OrdinalIgnoreCase)))
            .Where(project => project is { BuildOutputs.Count: 0 })
            .Select(project => project!)
            .ToList();

        if (undeclared.Count == 0)
        {
            Keep(layout, known.With(run.Instance, step: null));
            return Again("every project it built declares its buildOutputs in config.json now, so the step runs again");
        }

        foreach (var project in undeclared)
        {
            var of = known.Of(project.Name);

            if ((!of.ModelAsked || of.Proposed is not null) && Missing(config, project, of) is { Count: > 0 } systems)
            {
                if (!of.ModelAsked)
                {
                    // Said before it is asked, and what it answers before that is checked: neither is paid for twice.
                    known = known.With(of with { ModelAsked = true });
                    Keep(layout, known);
                    known = known.With(await AskedAsync(run, place, context, layout, config, project, known.Of(project.Name), systems, cancellationToken).ConfigureAwait(false));
                    Keep(layout, known);
                }

                known = known.With(await FoundAsync(place, config, known.Of(project.Name), systems, cancellationToken).ConfigureAwait(false));
                Keep(layout, known);
            }
        }

        var whole = undeclared.Where(project => Missing(config, project, known.Of(project.Name)).Count == 0).ToList();
        string? written = null;

        if (whole.Count > 0 && !run.WritesConfig)
        {
            return Again($"which file each build makes is known of {ReportText.Listed(whole.Select(project => $"'{project.Name}'"), "and")}, so the step writes it into config.json next, holding the main tree", writes: true);
        }

        if (whole.Count > 0)
        {
            var (said, refused) = await _commit.WrittenAsync(run, place, context, layout, EditOf(run, place, [.. whole.Select(project => known.Of(project.Name))]), cancellationToken).ConfigureAwait(false);

            if (refused is not null)
            {
                return Asks(run, refused, Refusal);
            }

            written = said;
        }

        if (undeclared.Except(whole).FirstOrDefault() is not { } left)
        {
            Keep(layout, known.With(run.Instance, step: null));
            return Again($"{written}; the step runs again");
        }

        var asks = new BuildOutputsAsked(left.Name, Missing(config, left, known.Of(left.Name))[0]);
        var askers = known.Steps.Where(step => step.Key != run.Instance && step.Value.Asked == asks).Select(step => step.Key).ToList();
        Keep(layout, known.With(run.Instance, known.Steps[run.Instance] with { Asked = asks }));

        return Asks(run, Question(run, known.Of(left.Name), asks.System, problem, written), FlowQuestions.OptionsOf(FlowQuestions.BuildOutputs, run.Step)) with { AskedBy = askers };
    }

    /// <summary>The systems among <paramref name="systems"/> a model may be asked of, and those whose list holds no file it could be believed on: one the build tool says the build makes, and that build wrote.</summary>
    private (List<string> Readable, List<string> Barren) Askable(BuildOutputsOfProject of, IReadOnlyList<string> systems)
    {
        var barren = systems.Where(system => ListOf(of, system) is { } listed && !FilesOf(listed).Any(file => file.Witnesses)).ToList();

        return ([.. systems.Except(barren)], barren);
    }

    /// <summary>What the model answers of <paramref name="project"/>, unchecked; asked of nothing where there is nothing to ask of.</summary>
    private async Task<BuildOutputsOfProject> AskedAsync(FlowStepRun run, FlowRunPlace place, HarnessContext context, OrchestratorLayout layout, HarnessConfig config, ProjectConfig project, BuildOutputsOfProject of, IReadOnlyList<string> systems, CancellationToken cancellationToken)
    {
        var readable = Askable(of, systems).Readable;

        return of with
        {
            Proposed = readable.Count == 0
                ? new BuildOutputsProposal([])
                : await reader.ReadAsync(
                    new BuildOutputsAsk(
                        run,
                        context with { Config = config },
                        layout,
                        place.Definition.HandoffSeconds,
                        project,
                        [.. readable.Select(system => new BuildOutputsSystem(system, ListOf(of, system) is { } listed ? [.. FilesOf(listed).Where(file => file.Witnesses)] : null))]),
                    cancellationToken).ConfigureAwait(false),
        };
    }

    /// <summary>What the model's answer finds, each file it names kept where it holds and dropped, saying why, where it does not.</summary>
    private async Task<BuildOutputsOfProject> FoundAsync(FlowRunPlace place, HarnessConfig config, BuildOutputsOfProject of, IReadOnlyList<string> systems, CancellationToken cancellationToken)
    {
        var proposal = of.Proposed!;
        var (readable, barren) = Askable(of, systems);
        List<string> dropped = [.. barren.Select(system => $"no file the build left on {system} is one its build tool says it makes and it wrote")];
        of = of with { Proposed = null };

        if (readable.Count == 0)
        {
            return of with { Unfound = ReportText.Apart(dropped) };
        }

        if (proposal.NotObtained is { } why)
        {
            return of with { Unfound = $"no model could be asked what the repository shows: {why}" };
        }

        var head = await git.ResolveCommitAsync(place.Repository, "HEAD", cancellationToken).ConfigureAwait(false);
        var entries = of.Entries.ToList();

        // Those with a list first: what is found there says where the same build puts its file on a system with none.
        foreach (var system in readable.OrderBy(system => ListOf(of, system) is null))
        {
            var proposed = proposal.Entries.Where(entry => PlatformNames.Same(entry.System, system)).ToList();

            if (proposed.Count != 1)
            {
                dropped.Add(proposed.Count == 0 ? $"nothing it read shows the file on {system}" : $"it named {proposed.Count.ToString(CultureInfo.InvariantCulture)} files for {system}, and one is taken");
                continue;
            }

            var one = proposed[0];

            if (Held(config, of, system, one.Path, person: false, out var unheld) is not { } path)
            {
                dropped.Add($"for {system} it named '{one.Path}', and {unheld}");
            }
            else if (await UnshownAsync(place.Repository, head, one, path, listed: ListOf(of, system) is not null, [.. entries.Where(entry => ListOf(of, entry.System) is not null).Select(entry => DirectoryOf(entry.Path))], cancellationToken).ConfigureAwait(false) is { } unshown)
            {
                dropped.Add($"for {system} it named '{one.Path}', and {unshown}");
            }
            else
            {
                entries.Add(new BuildOutputsEntry(system, path, proposal.Model, one.File, one.Line, Spaced(one.Text)));
            }
        }

        return of with { Entries = entries, Unfound = dropped.Count == 0 ? null : $"a model read the repository's build files: {ReportText.Apart(dropped)}" };
    }

    /// <summary>
    /// Why the line <paramref name="proposed"/> cites does not show its file: read as HEAD holds it, so no file git does not
    /// keep is ever quoted. Null where it is there, says what was written and names the file (<see cref="NamesTheFile"/>) - and, of a
    /// system with no list, says its directory too, or that is one of <paramref name="directories"/>.
    /// </summary>
    /// <param name="main">The main checkout.</param>
    /// <param name="head">The commit it is read at.</param>
    /// <param name="proposed">What the model named.</param>
    /// <param name="held">Its path as config.json is to hold it (<see cref="Held"/>), as <paramref name="directories"/> are.</param>
    /// <param name="listed">Whether a leg left a list of the system.</param>
    /// <param name="directories">Where the project's file stands on each system a list was read of.</param>
    /// <param name="cancellationToken">Stops git.</param>
    private async Task<string?> UnshownAsync(string main, string? head, BuildOutputsProposed proposed, string held, bool listed, IReadOnlyList<string> directories, CancellationToken cancellationToken)
    {
        var file = PathPatterns.Slashed(proposed.File);

        if (head is null || file.Length == 0 || file.StartsWith('/') || file.Contains(':', StringComparison.Ordinal) || file.Split('/').Contains("..")
            || await git.ReadFileAtCommitAsync(main, head, file, cancellationToken).ConfigureAwait(false) is not { } text)
        {
            return $"no commit of the run's branch holds the file it cites, '{proposed.File}'";
        }

        var at = text.Split('\n');
        var cited = $"{proposed.File}:{proposed.Line.ToString(CultureInfo.InvariantCulture)}";

        if (proposed.Line < 1 || proposed.Line > at.Length || Spaced(proposed.Text) is not { Length: > 0 } said || !string.Equals(Spaced(at[proposed.Line - 1]), said, StringComparison.Ordinal))
        {
            return $"{cited} does not say what it wrote";
        }

        if (!NamesTheFile(said, proposed.Path))
        {
            return $"{cited} does not name it";
        }

        var path = PathPatterns.Slashed(proposed.Path);

        return listed || directories.Contains(DirectoryOf(held), StringComparer.Ordinal) || HasWord(PathPatterns.Slashed(said), path)
            ? null
            : $"no build ran there, and nothing shows its directory";
    }

    /// <summary>
    /// Whether <paramref name="line"/> names the file at <paramref name="path"/>: by its name, or by that with no ending - and,
    /// of a library, no <c>lib</c> before it - as a word of its own. <c>main.c</c> is no naming of <c>main</c>, nor
    /// <c>src/app/main.c</c> of <c>app</c>: each names another file.
    /// </summary>
    internal static bool NamesTheFile(string line, string path)
    {
        var file = PathPatterns.Slashed(path).Split('/')[^1];
        var stem = Path.GetFileNameWithoutExtension(file);

        return HasWord(line, file)
            || (stem.Length > 0 && HasWord(line, stem))
            || (stem.StartsWith("lib", StringComparison.Ordinal) && stem.Length > 3 && HasWord(line, stem[3..]));
    }

    /// <summary>Whether <paramref name="word"/> stands in <paramref name="line"/> with no part of a name before it, and neither one nor a separator after it: a name a separator follows is a directory's.</summary>
    private static bool HasWord(string line, string word)
    {
        for (var at = line.IndexOf(word, StringComparison.Ordinal); at >= 0; at = line.IndexOf(word, at + 1, StringComparison.Ordinal))
        {
            if ((at == 0 || !IsNamePart(line[at - 1])) && (at + word.Length == line.Length || !(IsNamePart(line[at + word.Length]) || line[at + word.Length] is '/' or '\\')))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsNamePart(char letter) => char.IsLetterOrDigit(letter) || letter is '_' or '-' or '.';

    private static string DirectoryOf(string path) => path.LastIndexOf('/') is >= 0 and var end ? path[..end] : string.Empty;

    /// <summary>The file a person's <paramref name="text"/> names for <paramref name="system"/>: by its number in the list the question showed, or its path.</summary>
    private string? Chosen(HarnessConfig config, BuildOutputsOfProject of, string system, string text, out string? problem)
    {
        if (int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var number) && ListOf(of, system) is { } listed)
        {
            var files = FilesOf(listed);

            if (number < 1 || number > files.Count)
            {
                problem = $"the list has no number {text}: it holds {ReportText.Counted(files.Count, "file")}";
                return null;
            }

            text = files[number - 1].Path;
        }

        var path = Held(config, of, system, text, person: true, out var why);
        problem = path is null ? $"'{text}' was not taken: {why}" : null;
        return path;
    }

    /// <summary>
    /// <paramref name="path"/> as config.json is to hold it, where every list of <paramref name="system"/> holds it - the
    /// directory a build system names for a leg's configuration written as the placeholder that is filled for each leg - or
    /// why it does not hold: a file the build tool keeps for itself, whoever names it; and, on a model's word, one the tool does
    /// not say the build makes, or that the build did not write. A system with no list holds any path below a build
    /// directory but one CMake and its generators keep for themselves.
    /// </summary>
    private string? Held(HarnessConfig config, BuildOutputsOfProject of, string system, string path, bool person, out string? why)
    {
        var spelt = PathPatterns.Slashed(path);
        why = null;

        if (spelt.Length == 0 || spelt.StartsWith('/') || spelt.Contains(':', StringComparison.Ordinal) || spelt.Any(char.IsControl) || spelt.Split('/').Any(part => part is "" or "." or ".."))
        {
            why = "it is no path from the build directory";
            return null;
        }

        var lists = of.Lists.Where(listed => PlatformNames.Same(listed.System, system)).ToList();

        if (lists.Count == 0 && CMakeBuilds.IsTheToolsOwn(spelt))
        {
            why = ToolsOwn;
            return null;
        }

        // The placeholder is read by every leg of the project, so it is written only where each has a directory; and by the
        // directories the system's own legs build in, whether one of them left a list or not. The pivot the SDK names a
        // directory by begins with it, before an underscore (DotnetAdapter.AssemblyOutput).
        var directories = ConfigDirectoriesOf(config, of.Project);

        if (directories.TrueForAll(one => one.Directory is not null))
        {
            foreach (var directory in directories.Where(one => PlatformNames.Same(one.System, system)).Select(one => one.Directory!).Distinct(StringComparer.Ordinal).OrderByDescending(directory => directory.Length))
            {
                spelt = string.Join('/', spelt.Split('/').Select(part =>
                    part == directory || part.StartsWith(directory + "_", StringComparison.Ordinal) ? BuildOutput.ConfigDirectoryPlaceholder + part[directory.Length..] : part));
            }
        }

        var compared = PlatformNames.Same(system, PlatformNames.Windows) ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

        foreach (var listed in lists)
        {
            var filled = spelt.Replace(BuildOutput.ConfigDirectoryPlaceholder, listed.ConfigDirectory, StringComparison.Ordinal);

            if (FilesOf(listed).FirstOrDefault(file => string.Equals(file.Path, filled, compared)) is not { } file)
            {
                why = $"the build of leg '{listed.Leg}' left no '{filled}'";
                return null;
            }

            if (file.Kind == BuiltFileKind.Own || (!person && !file.Witnesses))
            {
                why = file.Kind == BuiltFileKind.Own ? ToolsOwn
                    : file.Kind == BuiltFileKind.Unsaid ? "its build tool does not say the build makes it"
                    : $"the build of leg '{listed.Leg}' did not write it";
                return null;
            }
        }

        return spelt;
    }

    /// <summary>The directory each leg of <paramref name="project"/> builds its configuration in (<see cref="IBuildAdapter.ConfigDirectoryOf"/>), with its system.</summary>
    private static List<(string System, string? Directory)> ConfigDirectoriesOf(HarnessConfig config, string project)
        => [.. config.Legs.Values
            .Select(leg => (Leg: leg, Project: VariantKey.ProjectFor(config, leg)))
            .Where(one => string.Equals(one.Project?.Name, project, StringComparison.OrdinalIgnoreCase))
            .Select(one => (SystemOf(one.Leg), BuildAdapters.Find(one.Project!.Type)?.ConfigDirectoryOf(config, one.Project, VariantKey.For(config, one.Leg, one.Leg.Os))))];

    /// <summary>What <paramref name="found"/> writes into config.json: the entry of each project that declares none.</summary>
    private static ConfigEdit EditOf(FlowStepRun run, FlowRunPlace place, IReadOnlyList<BuildOutputsOfProject> found)
        => new(
            $"the buildOutputs of {string.Join("; ", found.Select(of => $"'{of.Project}' on {string.Join(", ", of.Entries.Select(entry => $"{entry.System}: {entry.Path} ({entry.By})"))}"))}",
            (file, config) => found.Aggregate(file, (text, of) => ConfigText.With(
                text,
                [new("projects"), new(null, config.Projects.FindIndex(project => string.Equals(project.Name, of.Project, StringComparison.OrdinalIgnoreCase))), new("buildOutputs")],
                ValueOf(of))),
            MessageOf(run, place, found),
            "retry");

    /// <summary>The value config.json is to hold: one path where every system has the same, else one for each system.</summary>
    private static JsonArray ValueOf(BuildOutputsOfProject of)
        => of.Entries.Select(entry => entry.Path).Distinct(StringComparer.Ordinal).Count() == 1
            ? [of.Entries[0].Path]
            : [new JsonObject(of.Entries.Select(entry => KeyValuePair.Create(entry.System, (JsonNode?)entry.Path)))];

    /// <summary>The commit's message: what was added, for which system, who named it and what shows it, and the run that did.</summary>
    private static string MessageOf(FlowStepRun run, FlowRunPlace place, IReadOnlyList<BuildOutputsOfProject> found)
    {
        var said = new StringBuilder($"Declare the buildOutputs of {ReportText.Listed(found.Select(of => of.Project), "and")}\n");

        foreach (var of in found)
        {
            _ = said.Append(CultureInfo.InvariantCulture, $"\n{of.Project}:\n");

            foreach (var entry in of.Entries)
            {
                _ = said.Append(CultureInfo.InvariantCulture, $"- {entry.System}: {entry.Path}, {entry.By}\n");

                if (entry.Text is { } line)
                {
                    _ = said.Append(CultureInfo.InvariantCulture, $"  {line}\n");
                }
            }
        }

        return said.Append(CultureInfo.InvariantCulture, $"\nStep '{run.Spelling}' of run '{place.Run}' found none declared. A build is held to the files named here:\nchange them in {HarnessLayout.ConfigFileRelative} where they are not what it is for.\n").ToString();
    }

    /// <summary>What the person is asked: the one file, on the one system, with why it is asked, what is found already and what there is to choose from.</summary>
    private string Question(FlowStepRun run, BuildOutputsOfProject of, string system, string? problem, string? written)
    {
        var said = new StringBuilder();

        if (problem is not null)
        {
            _ = said.Append(ReportText.Sentence(problem)).Append('\n');
        }

        if (written is not null)
        {
            _ = said.Append(ReportText.Sentence(written)).Append('\n');
        }

        _ = said.Append(CultureInfo.InvariantCulture, $"'{run.Spelling}' built project '{of.Project}', which declares no buildOutputs, so nothing shows that the build made anything. Which file does it make on {system}?");

        if (of.Unfound is { } unfound)
        {
            _ = said.Append(CultureInfo.InvariantCulture, $"\nWhy you are asked: {ReportText.Sentence(unfound)}");
        }

        if (of.Entries.Count > 0)
        {
            _ = said.Append(CultureInfo.InvariantCulture, $"\nFound already: {string.Join("; ", of.Entries.Select(entry => $"{entry.System}: {entry.Path} ({entry.By})"))}.");
        }

        if (ListOf(of, system) is not { } listed)
        {
            return said.Append(CultureInfo.InvariantCulture, $"\nNo leg left a list of its files on {system}: give the path from the build directory, as bin/app. The first build there checks it.").ToString();
        }

        var files = FilesOf(listed);
        _ = said.Append(CultureInfo.InvariantCulture, $"\nGive a number, or a path from the build directory. What leg '{listed.Leg}' left, the files its build tool says it makes first:");

        // Its own files stand last in the list, and none of them is an answer.
        var offered = files.Count(file => file.Kind != BuiltFileKind.Own);

        foreach (var (file, at) in files.Take(Math.Min(Shown, offered)).Select((file, at) => (file, at + 1)))
        {
            _ = said.Append(CultureInfo.InvariantCulture, $"\n{at,4}  {file.Path}{(file.Written ? string.Empty : " (there before)")}");
        }

        return (offered > Shown ? said.Append(CultureInfo.InvariantCulture, $"\nThese are the first {Shown} of {offered}; every one, with its number, is in '{listed.File}'.") : said).ToString();
    }

    /// <summary>The systems a leg builds <paramref name="project"/> on that have no file yet, in the order the legs are declared.</summary>
    private static List<string> Missing(HarnessConfig config, ProjectConfig project, BuildOutputsOfProject of)
        => [.. config.Legs.Values
            .Where(leg => ReferenceEquals(VariantKey.ProjectFor(config, leg), project))
            .Select(SystemOf)
            .Distinct(PlatformNames.Comparer)
            .Where(system => !of.Entries.Any(entry => PlatformNames.Same(entry.System, system)))];

    /// <summary>A leg's system, in the one spelling a configuration's reader reads it by.</summary>
    private static string SystemOf(LegConfig leg)
        => PlatformNames.OperatingSystems.FirstOrDefault(system => PlatformNames.Same(system, leg.Os)) ?? leg.Os;

    private BuildOutputsListed? ListOf(BuildOutputsOfProject of, string system)
        => of.Lists.FirstOrDefault(listed => PlatformNames.Same(listed.System, system) && fileSystem.IsFileOrUnlooked(listed.File));

    private IReadOnlyList<BuiltFile> FilesOf(BuildOutputsListed listed)
        => fileSystem.IsFileOrUnlooked(listed.File) ? BuildOutputsList.Read(fileSystem.ReadAllText(listed.File)) : [];

    private static string Spaced(string text) => string.Join(' ', text.Split([' ', '\t', '\r'], StringSplitOptions.RemoveEmptyEntries));

    private BuildOutputsRecord Read(OrchestratorLayout layout)
        => fileSystem.IsFileOrUnlooked(layout.BuildOutputsFile) ? JsonStateFile.Read<BuildOutputsRecord>(fileSystem, layout.BuildOutputsFile) ?? BuildOutputsRecord.None : BuildOutputsRecord.None;

    private void Keep(OrchestratorLayout layout, BuildOutputsRecord known)
        => JsonStateFile.Write(fileSystem, layout.BuildOutputsFile, known, CancellationToken.None);

    private static IReadOnlyList<string> Refusal => ["retry", "abort"];

    private static FlowStepResult Again(string said, bool writes = false)
        => new() { Asked = null, Passed = false, Exit = Verdicts.ExitCodeFor(LegVerdict.Unwitnessed), Again = said, ThenWrites = writes };

    private static FlowStepResult Asks(FlowStepRun run, string problem, IReadOnlyList<string> options)
        => new() { Asked = new FlowQuestion(FlowQuestions.BuildOutputs, FlowQuestions.BuildOutputs, run.Instance, problem, options), Passed = false, Exit = Verdicts.ExitCodeFor(LegVerdict.Unwitnessed) };
}
