using System.Globalization;
using DssHarness.Core.Yaml;
using YamlDotNet.Core;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// A YAML data file - <c>.yml</c> and <c>.yaml</c>, but a Dart package's <c>pubspec.yaml</c>, which its own extractor
/// reads, and the configurations of no extension their tools read as YAML
/// (<see cref="ConfigExtends.YamlWithoutExtension"/>) - read as the data it holds, its nodes made as every data file's are (<see cref="DataNodes"/>): each member that
/// holds others a <c>section</c> over its lines inside the section that holds it, and each scalar key a <c>member</c>
/// SubKind <c>key</c> named by its path - a name holding a dot or a bracket quoted in brackets
/// <c>metadata.annotations["nginx.ingress.kubernetes.io/rewrite-target"]</c>, <c>[".defaults"]</c> - its value as its
/// summary, every one, however deep. What the file repeats by reference is read once, where it is written: an alias is a
/// key whose value is the alias, with a reference to the node its anchor names; a mapping's merge key no key of its own,
/// the mapping a reference to each mapping it merges, in order, and to a list of them an alias names, which is itself one
/// to each mapping in it, once for all that merge it - the merged keys, a key the mapping writes itself shadowing a merged
/// one's, reached through those references - and a mapping written in the merge key's place read there, at
/// <c>&lt;&lt;</c>. A file of several documents is each document a section by its place, <c>[0]</c> the first. A GitHub
/// Actions workflow - a YAML file under <c>.github/workflows/</c> - has each of its steps' sections named by the text the
/// step writes itself as its <c>name:</c>, on one line, else by its place (<c>step 1</c>), a step's <c>uses:</c> that names
/// a local action by a path of the repository an import of its <c>action.yml</c>, and a job's <c>uses:</c> that names a
/// reusable workflow of the repository an import of that workflow's file - each job and step read once, through every
/// alias and merge that reaches it. Every other reference it makes of a file, as its format defines one, is an import of
/// that file, and one of a folder or by a pattern every file of it (<see cref="YamlReferences"/>). Where the file stops
/// reading as YAML, what was read before is kept and the line is marked dynamic.
/// </summary>
public sealed class YamlExtractor : ICodeGraphExtractor
{
    /// <summary>The key a workflow names its jobs under.</summary>
    private const string Jobs = "jobs";

    /// <inheritdoc/>
    public string Language => "yaml";

    /// <inheritdoc/>
    public int Version => 10;

    /// <inheritdoc/>
    public CodeGraphClaims Claims { get; } = new([.. ConfigExtends.YamlWithoutExtension.Select(name => new CodeGraphClaim(name))], [new(".yml"), new(".yaml")]);

    /// <inheritdoc/>
    public bool Outlines => true;

    /// <inheritdoc/>
    public CodeGraphExtractorHelp Help { get; } = new(
        "YAML data files (.yml, .yaml, and the configurations of no extension their tools read as YAML: ESLint's .eslintrc, its comments blanked first as ESLint blanks them, and stylelint's .stylelintrc and .config/stylelintrc): each scalar key anywhere in the file, however deep, as a key node named by its path with its value as its summary (a name holding a dot or a bracket quoted in brackets, metadata.annotations[\"nginx.ingress.kubernetes.io/rewrite-target\"], [\".defaults\"]), each member that holds others as a section over its lines inside the one that holds it, an alias as a key whose value is the alias with a uses edge to the node its anchor names, a mapping with a merge key as a uses edge to each mapping it merges, and to a list of them an alias names, which is one to each mapping in it - what an anchor names read once, where it is written - each document of a file of several as a section by its place ([0] the first), a GitHub Actions workflow's steps named by the text each writes as its own name:, else by their place, a step's uses: naming a local action as an import of its action.yml, and a job's uses: naming a reusable workflow of the repository as an import of its file; and each other reference its format defines as an import of the file it names, a read of every file of a folder it names, or of what a pattern matches: the members JSON's reader reads ($ref, $dynamicRef, $schema, $include, extends, externalValue, operationRef, a discriminator's mapping, and the file's own $id) - an extends in a file ESLint's legacy configuration or stylelint reads (.eslintrc.yml, .eslintrc.yaml and .eslintrc; .stylelintrc.yml, .stylelintrc.yaml and .stylelintrc, and the three under .config with no leading dot) at each place that tool reads one alone and as it finds it, as JSON's reader reads one, and in any other file wherever it stands, as written - the schema a # yaml-language-server: $schema= comment names at the file's start, what a local tag whose word is include or import names (!include, !include_dir_list), an action's scripts, its Dockerfile and its steps' local actions (action.yml), GitLab's include: and trigger: include: of a local: or a path of its own (in a file of another name than .gitlab-ci.yml, one with a wildcard or that begins with a / from the tree's root, and any other beside the file, else from the root), Compose's include:, and its services' extends: file:, env_file:, label_file:, build: (its context, and its dockerfile or the Dockerfile there) and the volumes: whose host path begins with a dot, and its configs:' and secrets:' file:, Kustomize's resources, bases, components and the rest it takes in, patches, replacements, generators' files and charts' values (kustomization.yaml), a Helm chart's file:// dependencies (Chart.yaml), an Azure pipeline's template:, Ansible's import_playbook, import_tasks, include_tasks and vars_files, Symfony's imports: resource:, and what a runner's configuration written as YAML (.mocharc.yml, .mocharc.yaml) has the runner load - each string of its require, file, setupFiles and the like, however deep in their lists and objects, an alias as the value its anchor names, as package.json's sections' are read, an absolute path the machine's, the tree's file there",
        [
            ("pubspec", "pubspec.yaml, which the pubspec extractor reads"),
            ("alias-keys", "a key reached only through an alias or a merge, as a node of its own where the alias is written: it is the anchor's node, which the uses edge reaches, and a key path written through the alias reaches it through that edge"),
            ("top-merges", "a merge key at a file's top, which no node holds: what it merges is reached by its keys' names alone"),
            ("complex-keys", "a key that is no scalar - a list or a mapping written as a key: no node of it"),
            new CodeGraphLimit("broken-yaml", "what follows the point a file stops reading as YAML - a template's {{ }} among it, and, in the YAML reader's own fault (YamlDotNet 18.1), an anchored scalar written as the value of a flow mapping's entry before another entry, { x: &x w, y: z }, which is valid YAML: what came before is read, the line it stops at marked dynamic") { Signs = [DataNodes.Stop] },
            ("foreign-actions", "a uses: that names an action or a workflow of a marketplace or of another repository by its owner: no import of it, as of no template, pipeline or base of another repository"),
            ("external-refs", "a reference that is a pointer into this file, and one of an address no file of the tree gives as its $id"),
            ("other-references", "a reference of a format not said here (a site's nav:, a Taskfile's includes:), one an include tag's mapping writes, one a variable's ${ }, $( ) or $[ ] or a template's {{ }} is part of, a build's context that is the file's own folder or one above it, and the files a command in run:, script: or command: names"),
            ("plain-strings", "a path any other key holds - a file is one only to the code that reads it, whose own join of it is read there: no edge from this file"),
            new CodeGraphLimit("runner-loads", "what a runner's configuration has the runner load past where the file stops reading, or given an alias whose anchor the file does not hold - as a value of what it loads, or merged anywhere in the file: marked dynamic, and no test is chosen by it") { Signs = [NpmTools.RunnerLoad] },
        ]);

    /// <inheritdoc/>
    public IEnumerable<CodeToken>? TokensOf(CodeFileInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        return CodeTokens.Yaml(input.Text);
    }

    /// <inheritdoc/>
    public FileExtract Extract(CodeFileInput input)
    {
        ArgumentNullException.ThrowIfNull(input);

        var lines = new Lines(input.Text.LineIndex, input.Lines.Count, input.Text.Length);
        var read = YamlReading.Written(ConfigExtends.BlanksComments(input.Path) ? new JsonCommentsBlanked(input.Text.Reader()) : input.Text.Reader());
        var nodes = new DataNodes(Language, input.Path, input.Lines.Count);
        var links = new FileLinks(input.Path, input.Lines.Count);
        var keys = new YamlMembers();
        var references = new YamlReferences(input, links, keys, node => lines.Of(node.Start));
        var known = Know(read.Documents, lines);
        var runner = NpmTools.IsRunnerConfiguration(CodeGraphIds.FileName(input.Path));

        // A file of several documents is each document by its place; one of one, that document.
        IDataValue? root = read.Documents.Count switch
        {
            0 => null,
            1 => new Node(read.Documents[0], known),
            _ => new Documents(read.Documents, known),
        };

        if (root is not null)
        {
            var walk = nodes.Walk(root);

            if (read.Documents.Count == 1 && IsWorkflow(input.Path))
            {
                Workflow(read.Documents[0], walk, nodes, keys, references);
            }

            // A runner's configuration written as YAML - Mocha's .mocharc.yml - imports what it has the runner load.
            if (read.Documents.Count == 1 && runner)
            {
                NpmTools.LoadsOf(root, CodeGraphIds.FileName(input.Path), links, nodes);
            }
        }

        var roots = references.Read(read.Documents);

        foreach (var stop in read.Stops)
        {
            nodes.Stopped(lines.Of(stop.At), stop.Why);
        }

        // What follows the place a runner's configuration stops reading at is not read: what it has the runner load there may
        // be any file of its projects.
        if (runner && read.Stops is [var first, ..])
        {
            nodes.Wide(lines.Of(first.At), "what the runner loads, past where the file stops reading as YAML", NpmTools.RunnerLoad);
        }

        return new FileExtract([.. nodes.Nodes])
        {
            AddressRoots = roots,
            References = nodes.References,
            Imports = links.Imports,
            Paths = links.Paths,
            Dynamic = nodes.Dynamic,
        };
    }

    /// <summary>Whether <paramref name="path"/> is a GitHub Actions workflow: a YAML file under <c>.github/workflows/</c>.</summary>
    private static bool IsWorkflow(string path)
        => path.StartsWith(".github/workflows/", StringComparison.Ordinal) && (path.EndsWith(".yml", StringComparison.Ordinal) || path.EndsWith(".yaml", StringComparison.Ordinal));

    /// <summary>
    /// A workflow's jobs and steps, each read once however many aliases and merges reach it: each step written in a job's
    /// list of steps has its section named by the text it writes itself as its <c>name:</c>, else <c>step</c> and its place
    /// - a name merged or an alias's is read where it is written, and named by no other step; a step's <c>uses:</c>
    /// naming a local action an import of its <c>action.yml</c>, a job's naming a reusable workflow of the repository an
    /// import of its file, each path once, on the line it is written on, however many steps or jobs reach it.
    /// </summary>
    private static void Workflow(YamlWritten root, DataWalk walk, DataNodes nodes, YamlMembers keys, YamlReferences references)
    {
        if (YamlNodes.Resolve(keys.Find(root, Jobs)?.Value) is not { Kind: YamlWrittenKind.Mapping } jobs)
        {
            return;
        }

        var read = new HashSet<YamlWritten>(ReferenceEqualityComparer.Instance);

        foreach (var (_, written) in YamlNodes.Entries(jobs))
        {
            if (YamlNodes.Resolve(written) is not { Kind: YamlWrittenKind.Mapping } job || !read.Add(job))
            {
                continue;
            }

            references.Used(keys.Find(job, "uses")?.Value, workflow: true);

            if (YamlNodes.Resolve(keys.Find(job, "steps")?.Value) is not { Kind: YamlWrittenKind.Sequence } steps)
            {
                continue;
            }

            for (var at = 0; at < steps.Children.Count; at++)
            {
                if (YamlNodes.Resolve(steps.Children[at]) is not { Kind: YamlWrittenKind.Mapping } step || !read.Add(step))
                {
                    continue;
                }

                // A step written where an alias names it elsewhere keeps the name of the place it is written at.
                if (steps.Children[at].Kind == YamlWrittenKind.Mapping && walk.Made.TryGetValue(step, out var section))
                {
                    var own = YamlNodes.Entries(step).Where(entry => entry.Key.Value == "name").Select(entry => entry.Value).FirstOrDefault();

                    nodes.Rename(section, (own is { Kind: YamlWrittenKind.Scalar, Value: { } name } ? ExtractText.Value(name) : null) ?? $"step {(at + 1).ToString(CultureInfo.InvariantCulture)}");
                }

                references.Used(keys.Find(step, "uses")?.Value, workflow: false);
            }
        }
    }

    /// <summary>
    /// What a walk of the keys of <paramref name="documents"/> knows of their nodes. The last line each is written on is a
    /// scalar's or an alias's own, a flow container's closing bracket's, and a block container's - whose own end is where
    /// the next thing begins - the last of what it holds; each node told once, what it holds before it, in an order of the
    /// reader's own rather than the call's.
    /// </summary>
    private static Known Know(IReadOnlyList<YamlWritten> documents, Lines lines)
    {
        // Each node before what it holds; read back from the end, what it holds before it.
        var order = new List<YamlWritten>();
        var pending = new Stack<YamlWritten>(documents);
        var lists = new HashSet<YamlWritten>(ReferenceEqualityComparer.Instance);

        while (pending.TryPop(out var node))
        {
            Work.Step();
            order.Add(node);

            if (node.Kind == YamlWrittenKind.Mapping)
            {
                lists.UnionWith(YamlNodes.MergesOf(node).Select(merge => merge.Merged).Where(merged => merged.Kind == YamlWrittenKind.Sequence));
            }

            foreach (var child in node.Children)
            {
                pending.Push(child);
            }
        }

        var last = new Dictionary<YamlWritten, int>(ReferenceEqualityComparer.Instance);

        for (var at = order.Count - 1; at >= 0; at--)
        {
            var node = order[at];
            var start = lines.Of(node.Start);

            last[node] = node.Kind is YamlWrittenKind.Scalar or YamlWrittenKind.Alias || node.Flow ? Math.Max(start, lines.Before(node.End))
                : node.Children.Count == 0 ? start
                : Math.Max(start, node.Children.Max(child => last[child]));
        }

        return new Known(lines, last, lists);
    }

    /// <summary>What a walk of a file's keys knows of its nodes.</summary>
    /// <param name="Lines">The file's lines.</param>
    /// <param name="Last">The last line each node is written on.</param>
    /// <param name="Lists">The lists mappings merge by an alias.</param>
    private sealed record Known(Lines Lines, Dictionary<YamlWritten, int> Last, HashSet<YamlWritten> Lists);

    /// <summary>The file's lines, as the core counts them: a mark of the reader's told as the line its character is on.</summary>
    /// <param name="index">Where the file's lines begin.</param>
    /// <param name="count">How many lines the file has.</param>
    /// <param name="length">How long its text is.</param>
    private sealed class Lines(CodeLineIndex index, int count, long length)
    {
        /// <summary>The line <paramref name="mark"/> begins on, within the file's.</summary>
        public int Of(Mark mark) => FileExtract.LineWithin(index.LineAt(Math.Clamp(mark.Index, 0, length)), count);

        /// <summary>The line the character before <paramref name="mark"/> is on: where what ends there ends.</summary>
        public int Before(Mark mark) => FileExtract.LineWithin(index.LineAt(Math.Clamp(mark.Index - 1, 0, length)), count);
    }

    /// <summary>A file's documents, each by its place, as a walk of its keys reads them.</summary>
    private sealed class Documents(IReadOnlyList<YamlWritten> documents, Known known) : IDataValue
    {
        public bool Holds => true;

        public string? Text => null;

        public int End => documents.Max(document => known.Last[document]);

        public IEnumerable<(DataPlace Place, int Line, IDataValue Value)> Members
            => documents.Select((document, at) => (DataPlace.At(at), known.Lines.Of(document.Start), (IDataValue)new Node(document, known)));
    }

    /// <summary>
    /// A YAML node as a walk of its keys reads it, where the text writes it: an alias as a reference to the node its anchor
    /// names, never that node again; a mapping's merge keys as a reference to each thing they merge
    /// (<see cref="YamlNodes.MergesOf"/>), and a list mappings merge by an alias as one to each mapping in it, so a key's
    /// path that runs on past any of those mappings runs on through the list. A mapping written in a merge key's place is a
    /// member there, at <c>&lt;&lt;</c>, and so is a list written there, of what is written in it alone, since its aliases
    /// are what the mapping merges: one of aliases alone is none, but where a mapping merges it by an alias.
    /// </summary>
    /// <param name="written">The node as the text writes it.</param>
    /// <param name="known">What is known of the file's nodes.</param>
    /// <param name="merging">Whether it is a list a merge key holds, whose aliases are merged and no members of it.</param>
    private sealed class Node(YamlWritten written, Known known, bool merging = false) : IDataValue
    {
        public bool Holds => written.Kind is YamlWrittenKind.Mapping or YamlWrittenKind.Sequence;

        public string? Text => written.Kind == YamlWrittenKind.Scalar ? written.Value : null;

        public int End => known.Last[written];

        public object Identity => written;

        public (object? Target, string Name)? Alias => written.Kind == YamlWrittenKind.Alias ? (written.Target, written.Value!) : null;

        public IEnumerable<(object Target, string Name, int Line)> Merges
            => written.Kind == YamlWrittenKind.Sequence && !known.Lists.Contains(written) ? []
                : YamlNodes.MergesOf(written).Select(merge => ((object)merge.Merged, merge.Name, known.Lines.Of(merge.At.Start)));

        // A merge key's alias, or an alias of the list a merge key holds, that names nothing.
        public IEnumerable<(string Name, int Line)> Unmerged
            => written.Kind != YamlWrittenKind.Mapping ? []
                : Enumerable.Range(0, written.Children.Count / 2)
                    .Select(pair => (Key: written.Children[2 * pair], Value: written.Children[(2 * pair) + 1]))
                    .Where(pair => YamlNodes.IsMerge(pair.Key))
                    .SelectMany(pair => pair.Value.Kind == YamlWrittenKind.Sequence ? pair.Value.Children : [pair.Value])
                    .Where(merged => merged is { Kind: YamlWrittenKind.Alias, Target: null })
                    .Select(merged => (merged.Value!, known.Lines.Of(merged.Start)));

        public IEnumerable<(DataPlace Place, int Line, IDataValue Value)> Members
        {
            get
            {
                if (written.Kind == YamlWrittenKind.Sequence)
                {
                    for (var at = 0; at < written.Children.Count; at++)
                    {
                        Work.Step();

                        if (!merging || written.Children[at].Kind != YamlWrittenKind.Alias)
                        {
                            yield return (DataPlace.At(at), known.Lines.Of(written.Children[at].Start), new Node(written.Children[at], known));
                        }
                    }

                    yield break;
                }

                if (written.Kind != YamlWrittenKind.Mapping)
                {
                    yield break;
                }

                for (var at = 0; at + 1 < written.Children.Count; at += 2)
                {
                    Work.Step();

                    if (written.Children[at] is not { Kind: YamlWrittenKind.Scalar, Value: { } name } key)
                    {
                        continue;
                    }

                    var value = written.Children[at + 1];

                    // A merge key is no key: what it holds written in its place is read there, and what an alias names is
                    // merged by reference alone.
                    if (!YamlNodes.IsMerge(key))
                    {
                        yield return (DataPlace.Named(name), known.Lines.Of(key.Start), new Node(value, known));
                    }
                    else if (value.Kind == YamlWrittenKind.Mapping
                        || (value.Kind == YamlWrittenKind.Sequence && (known.Lists.Contains(value) || value.Children.Any(item => item.Kind != YamlWrittenKind.Alias))))
                    {
                        yield return (DataPlace.Named(YamlNodes.MergeKey), known.Lines.Of(key.Start), new Node(value, known, merging: value.Kind == YamlWrittenKind.Sequence));
                    }
                }
            }
        }
    }
}
