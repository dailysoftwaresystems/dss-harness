using DssHarness.Core.Repository;
using DssHarness.Core.Yaml;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// The references to other files a YAML file makes: those any data file's members make (<see cref="DataReferences"/>),
/// what a tool's configuration extends where that tool reads one (<see cref="ConfigExtends.Extended"/>), its schema's in the comment editors read, a local include tag's, and those of the formats whose own documentation says
/// which key, at which place, names a file of the same tree. A format is told by its file's name or by the members it
/// must have, never by a word that only looks like a path, and a string at any other place refers to nothing.
/// </summary>
/// <remarks>
/// Each node written - a mapping, a list or a text - is read once by a walk with a stack of its own, and once more for each
/// meaning a format gives it, where it is written, however many aliases and merges reach it there (<see cref="_read"/>). A
/// key a mapping writes over one it merges is read beside it. A Compose service's Dockerfile is named under its context
/// (<see cref="ExtractImport.Under"/>, <see cref="Build"/>): the context's names are said once, by the folder, whatever
/// services name a Dockerfile under them, and each Dockerfile costs its own name.
/// </remarks>
internal sealed class YamlReferences
{
    /// <summary>What a comment says its file's schema by.</summary>
    private const string Schema = "yaml-language-server:";

    /// <summary>The file a folder's kustomization is, in the order they are looked for.</summary>
    private static readonly string[] Kustomizations = ["kustomization.yaml", "kustomization.yml", "Kustomization"];

    /// <summary>What begins a value that only what reads the file puts in a text: a template's, or a variable's.</summary>
    private static readonly string[] Filled = ["{{", "${", "$(", "$["];

    private readonly CodeFileInput _input;

    /// <summary>The file's name.</summary>
    private readonly string _name;

    private readonly FileLinks _links;
    private readonly YamlMembers _keys;
    private readonly Func<YamlWritten, int> _lineOf;

    /// <summary>The mappings, the lists and the texts read, each with what it was read as.</summary>
    private readonly HashSet<(YamlWritten Node, string Meaning)> _read = [];

    /// <summary>The two that named each Dockerfile read: what says its folder, and what says its name.</summary>
    private readonly HashSet<(YamlWritten Folder, YamlWritten Name)> _built = [];

    /// <summary>Each folder's names a Dockerfile is named under, by those names: the services that share a context share one text.</summary>
    private readonly Dictionary<string, string> _folds = new(StringComparer.Ordinal);

    /// <summary>Reads the references of one file.</summary>
    /// <param name="input">The file.</param>
    /// <param name="links">What keeps what each names.</param>
    /// <param name="keys">The keys of its mappings.</param>
    /// <param name="lineOf">The line a node begins on.</param>
    public YamlReferences(CodeFileInput input, FileLinks links, YamlMembers keys, Func<YamlWritten, int> lineOf)
    {
        _input = input;
        _name = CodeGraphIds.FileName(input.Path);
        _links = links;
        _keys = keys;
        _lineOf = lineOf;
    }

    /// <summary>Reads the references of <paramref name="documents"/>; answers the address the first says is its own, as the one file of it.</summary>
    /// <param name="documents">The file's documents, in order.</param>
    public IReadOnlyList<ExtractAddressRoot> Read(IReadOnlyList<YamlWritten> documents)
    {
        var id = documents.Count > 0 && Mapping(documents[0]) is { } first && _keys.Find(first, DataReferences.Id) is { } said ? Text(said.Value) : null;
        var members = new DataReferences(_input.Path, _links, id);

        Commented(_input.Lines, members);

        foreach (var document in documents)
        {
            Walk(document, members);

            if (Mapping(document) is { } top)
            {
                Configured(top, members);
                Format(top);
            }
        }

        return members.Roots;
    }

    /// <summary>
    /// What a <c>uses:</c> - a step's or a job's - holds, where it is a path of the repository: a job's an import of the
    /// reusable workflow's file it names, a step's of the local action's <c>action.yml</c>, with <c>action.yaml</c>
    /// standing in for it where that is the one the tree holds. A text is read once as each, on its own line.
    /// </summary>
    /// <param name="uses">The key's value; <see langword="null"/> where there is none.</param>
    /// <param name="workflow">Whether it is a job's, which names a file.</param>
    public void Used(YamlWritten? uses, bool workflow)
    {
        if (Once(uses, workflow ? "workflow" : "action") is not (['.', _, ..] named, var line))
        {
            return;
        }

        var path = named.Split('@')[0];
        string[] files = workflow ? [path] : [$"{path}/action.yml", $"{path}/action.yaml"];

        _links.File(line, files.Select(FileAddress.OfPath).OfType<FileAddress>().Where(address => !address.Folder).Select(address => _links.FromRoot(address.Names)));
    }

    /// <summary>The schema the file's first comments - before anything else is written, but a document's start - say it is written by, as editors read it: <c># yaml-language-server: $schema=x.json</c>.</summary>
    private static void Commented(IReadOnlyList<string> lines, DataReferences members)
    {
        for (var at = 0; at < lines.Count && lines[at].Trim() is var line && (line.Length == 0 || line[0] is '#' or '%' || line == "---"); at++)
        {
            if (line.TrimStart('#', ' ', '\t') is var said && line.StartsWith('#') && said.StartsWith(Schema, StringComparison.Ordinal)
                && said[Schema.Length..].TrimStart() is var schema && schema.StartsWith("$schema=", StringComparison.Ordinal))
            {
                members.Add(schema["$schema=".Length..].Split(' ', 2)[0], at + 1);
            }
        }
    }

    /// <summary>Every member and item <paramref name="document"/> writes: a reference by its member's name, what an include tag includes, and what a key of a format any of whose files may hold it names.</summary>
    private void Walk(YamlWritten document, DataReferences members)
    {
        // An item is of the member its list is the value of.
        var pending = new Stack<(DataReferencePlace Place, string? Member, YamlWritten Node, bool Included)>([(DataReferencePlace.Elsewhere, null, document, false)]);

        while (pending.TryPop(out var at))
        {
            Work.Step();
            var included = at.Included || IsInclude(at.Node);

            if (included)
            {
                Name(at.Node, folder: true);
            }
            else if (at.Place == DataReferencePlace.Reference)
            {
                // A list's items are read as the walk comes to them, but an alias's.
                foreach (var item in at.Node.Kind == YamlWrittenKind.Alias ? Items(at.Node, "reference") : [at.Node])
                {
                    if (Once(item, "reference") is (var written, var line))
                    {
                        if (at.Member == DataReferences.Extends)
                        {
                            members.Extended(written, line, null);
                        }
                        else
                        {
                            members.Add(written, line);
                        }
                    }
                }
            }

            // What it holds is read in the order it is written: the first pushed last.
            if (at.Node.Kind == YamlWrittenKind.Sequence)
            {
                for (var item = at.Node.Children.Count - 1; item >= 0; item--)
                {
                    pending.Push((DataReferences.At(null, at.Place), at.Member, at.Node.Children[item], included));
                }
            }

            // A mapping the file stops in may end with a key that has no value.
            for (var pair = (at.Node.Children.Count / 2) - 1; at.Node.Kind == YamlWrittenKind.Mapping && pair >= 0; pair--)
            {
                var name = at.Node.Children[2 * pair] is { Kind: YamlWrittenKind.Scalar, Value: { } said } ? said : string.Empty;

                pending.Push((DataReferences.At(name, at.Place), name, at.Node.Children[(2 * pair) + 1], false));
            }

            if (at.Node.Kind == YamlWrittenKind.Mapping)
            {
                foreach (var (key, value) in YamlNodes.Entries(at.Node))
                {
                    Keyed(key.Value!, value);
                }
            }
        }
    }

    /// <summary>
    /// What <paramref name="top"/>, a document's mapping, extends where a tool reads the file as its configuration
    /// (<see cref="DataReferences.Reader"/>): at each place that tool reads one (<see cref="ConfigExtends.Extended"/>), the keys
    /// a mapping merges among its own (<see cref="YamlMembers.Find"/>), an alias what its anchor names, and each text read once.
    /// </summary>
    private void Configured(YamlWritten top, DataReferences members)
    {
        if (members.Reader != ExtendsReader.None)
        {
            members.Tooled(ConfigExtends.Extended(
                members.Reader,
                top,
                (value, name) => value.Kind == YamlWrittenKind.Mapping ? YamlNodes.Resolve(_keys.Find(value, name)?.Value) : null,
                value => value.Kind == YamlWrittenKind.Sequence ? value.Children.Select(Item).OfType<YamlWritten>() : null,
                value => Once(value, DataReferences.Extends)));
        }

        // Each item read a step of the work a list costs.
        static YamlWritten? Item(YamlWritten written)
        {
            Work.Step();
            return YamlNodes.Resolve(written);
        }
    }

    /// <summary>What a key no other format's files give another meaning names: an Azure pipeline's <c>template</c>, Ansible's imports and includes and its variables' files.</summary>
    private void Keyed(string name, YamlWritten value)
    {
        switch (name.StartsWith("ansible.builtin.", StringComparison.Ordinal) ? name["ansible.builtin.".Length..] : name)
        {
            // Of another repository where it says its name; else beside this one, or from the tree's root after a separator.
            case "template" when Once(value, "template") is (var written, var line) && written.Split('@', 2) is [var path, .. var repository] && path.TrimEnd() is var template
                && (template.EndsWith(".yml", StringComparison.Ordinal) || template.EndsWith(".yaml", StringComparison.Ordinal)) && repository is [] or ["self"]:
                Name(template, line, fromRoot: template.StartsWith('/'));
                break;

            case "import_playbook" or "import_tasks" or "include_tasks":
                foreach (var file in Mapping(value) is null ? [value] : Values(value, "file"))
                {
                    Name(file);
                }

                break;

            case "vars_files":
                // An item is a file, or a list of them, the first there is of which is read.
                foreach (var file in Items(value, "vars_files").SelectMany(item => Items(item, "vars_files[]")))
                {
                    Name(file);
                }

                break;
        }
    }

    /// <summary>What the members at <paramref name="top"/>, a document's, name where they or the file's name say its format.</summary>
    private void Format(YamlWritten top)
    {
        if (_name is "action.yml" or "action.yaml")
        {
            Action(top);
        }
        else if (_name is "kustomization.yaml" or "kustomization.yml")
        {
            Kustomization(top);
        }
        else if (_name is "Chart.yaml" or "requirements.yaml")
        {
            foreach (var chart in Values(top, "dependencies").SelectMany(listed => Items(listed, "dependencies")).SelectMany(chart => Values(chart, "repository")))
            {
                if (Once(chart, "repository") is (var repository, var line) && repository.StartsWith("file://", StringComparison.Ordinal))
                {
                    Name($"{repository["file://".Length..]}/", line, folder: true);
                }
            }
        }

        foreach (var (name, value) in Members(top, "top"))
        {
            switch (name)
            {
                case "include":
                    Include(value);
                    break;

                case "services":
                    foreach (var (_, service) in Members(value, "services"))
                    {
                        Service(service);
                    }

                    break;

                // Compose's, each a file of its own.
                case "configs" or "secrets":
                    foreach (var file in Members(value, name).SelectMany(one => Values(one.Value, "file")))
                    {
                        Name(file);
                    }

                    break;

                // Symfony's.
                case "imports":
                    foreach (var resource in Items(value, name).SelectMany(one => Values(one, "resource")))
                    {
                        Name(resource, folder: true);
                    }

                    break;

                // A GitLab job's downstream pipeline.
                default:
                    foreach (var pipeline in Values(value, "trigger").SelectMany(trigger => Values(trigger, "include")))
                    {
                        Include(pipeline);
                    }

                    break;
            }
        }
    }

    /// <summary>
    /// GitLab's and Compose's <c>include</c>: GitLab's <c>local</c> from the tree's root, Compose's <c>path</c> and
    /// <c>env_file</c> beside this file, and a string either's. It is GitLab's, from the tree's root, in a file of its name,
    /// and wherever it holds a wildcard or begins with a separator: Compose reads no pattern, and its path that begins so is
    /// the machine's. Any other is Compose's, and where that is no file, GitLab's. GitLab's files of another project
    /// (<c>project</c>, with its <c>file</c>), its templates and its components are none of the tree's.
    /// </summary>
    private void Include(YamlWritten value)
    {
        var ofGitLab = _name.EndsWith(".gitlab-ci.yml", StringComparison.Ordinal) || _name.EndsWith(".gitlab-ci.yaml", StringComparison.Ordinal);

        foreach (var item in Items(value, "include"))
        {
            if (Once(item, "include") is (var path, var line) && FileAddress.OfPath(path) is { } address)
            {
                if (ofGitLab || address.Rooted || GlobPattern.IsPattern(address.Names))
                {
                    Name(path, line, fromRoot: true);
                }
                else if (!address.Folder)
                {
                    _links.File(line, address.Names, _links.FromRoot(address.Names));
                }
            }

            foreach (var (name, named) in Members(item, "include"))
            {
                if (name == "local")
                {
                    Name(named, fromRoot: true);
                }
                else if (name is "path" or "env_file")
                {
                    Files(named, name);
                }
            }
        }
    }

    /// <summary>What a Compose service names: a file it extends, its variables' and its labels' files, what builds it, and what of the tree it is given.</summary>
    private void Service(YamlWritten service)
    {
        foreach (var (name, value) in Members(service, "service"))
        {
            switch (name)
            {
                case "extends":
                    foreach (var file in Values(value, "file"))
                    {
                        Name(file);
                    }

                    break;

                case "env_file" or "label_file":
                    Files(value, name);
                    break;

                case "build":
                    Build(value);
                    break;

                case "volumes":
                    foreach (var volume in Items(value, name))
                    {
                        // host:container:mode, whose host path is told from a volume's name by how it begins.
                        if (Once(volume, "volume") is (var mount, var line) && mount.Split(':') is [['.', ..] host, _, ..])
                        {
                            Name(host, line, folder: true);
                        }

                        foreach (var source in Values(volume, "source"))
                        {
                            if (Once(source, "source") is (['.', ..] path, var at))
                            {
                                Name(path, at, folder: true);
                            }
                        }
                    }

                    break;
            }
        }
    }

    /// <summary>
    /// What a Compose service's <c>build</c> names: the folder it is built from, every file in it - but this file's own and
    /// those above it, of which the file it is built by says what it takes - and that file under the folder: its
    /// <c>dockerfile</c>, or the one called <c>Dockerfile</c>, where it writes none in place (<see cref="ExtractImport.Under"/>).
    /// The folder is read once for each text that says it, and the file once for each two that do.
    /// </summary>
    private void Build(YamlWritten build)
    {
        var mapping = Mapping(build);

        if (mapping is not null && !_read.Add((mapping, "build")))
        {
            return;
        }

        var context = mapping is null ? build : _keys.Find(mapping, "context")?.Value;

        // What says the folder: its text, or the mapping that writes none, which is built from the file's own.
        if (YamlNodes.Resolve(context ?? build) is not { } folder)
        {
            return;
        }

        if (context is not null && Once(context, "context") is (var path, var line))
        {
            Name($"{path}/", line, folder: true);
        }

        if (mapping is not null && _keys.Find(mapping, "dockerfile_inline") is not null)
        {
            return;
        }

        var dockerfile = mapping is null ? null : _keys.Find(mapping, "dockerfile")?.Value;
        var name = dockerfile is null ? folder : YamlNodes.Resolve(dockerfile) ?? dockerfile;

        if (_built.Add((folder, name))
            && (context is null ? "." : Text(context)) is { } from
            && (dockerfile is null ? "Dockerfile" : Text(dockerfile)) is { } file
            && FileAddress.OfPath($"{from}/{file}") is { } addressed)
        {
            // One the machine's root names is none of the tree's, and a pattern is read as one.
            if (addressed.Rooted)
            {
                return;
            }

            if (GlobPattern.IsPattern(addressed.Names))
            {
                _links.Pattern(addressed.Names, _lineOf(name));
                return;
            }

            // Under its context: the context's names once, by the folder, whatever services name a file under them. The folder
            // is what is left of the whole path past the file's own names, so one the file climbs out of is the file's beside.
            var own = FileAddress.OfPath(file)?.Names ?? file;
            var under = FileAddress.OfPath($"{from}/")?.Names
                ?? (addressed.Names.Length > own.Length && addressed.Names.EndsWith(own, StringComparison.Ordinal) ? addressed.Names[..^own.Length].TrimEnd('/') : ".");

            _links.Under(under.Length == 0 ? "." : _folds.TryGetValue(under, out var held) ? held : _folds[under] = under, own, _lineOf(name));
        }
    }

    /// <summary>What an action's metadata names: its scripts and its Dockerfile, beside it, and the local actions its steps use.</summary>
    private void Action(YamlWritten top)
    {
        foreach (var (name, value) in Values(top, "runs").SelectMany(runs => Members(runs, "runs")))
        {
            // An image of a registry is an address (docker://).
            if (name is "main" or "pre" or "post" or "image")
            {
                Name(value);
            }
            else if (name == "steps")
            {
                foreach (var step in Items(value, name).Where(step => step.Kind == YamlWrittenKind.Mapping))
                {
                    Used(_keys.Find(step, "uses")?.Value, workflow: false);
                }
            }
        }
    }

    /// <summary>
    /// What a kustomization names: each file it takes in, or the kustomization of a folder it does; what its patches and
    /// its replacements are read from; the files its generators make maps of, each after its key where it is given one; and
    /// its charts' values.
    /// </summary>
    private void Kustomization(YamlWritten top)
    {
        foreach (var (name, value) in Members(top, "kustomization"))
        {
            switch (name)
            {
                case "resources" or "bases" or "components" or "crds" or "configurations" or "generators" or "transformers" or "validators" or "patchesStrategicMerge":
                    foreach (var item in Items(value, name))
                    {
                        if (Once(item, "resource") is (var resource, var line) && FileAddress.OfPath(resource) is { Rooted: false } address)
                        {
                            _links.File(line, Kustomizations.Select(file => $"{address.Names}/{file}").Prepend(address.Names));
                        }
                    }

                    break;

                case "patches" or "patchesJson6902" or "replacements" or "openapi":
                    foreach (var path in Items(value, name).SelectMany(one => Values(one, "path")))
                    {
                        Name(path);
                    }

                    break;

                case "configMapGenerator" or "secretGenerator":
                    foreach (var (key, files) in Items(value, name).SelectMany(one => Members(one, name)))
                    {
                        foreach (var file in key is "files" or "envs" or "env" ? Items(files, key) : [])
                        {
                            if (key != "files")
                            {
                                Name(file);
                            }
                            else if (Once(file, "key=file") is (var keyed, var line))
                            {
                                Name(keyed[(keyed.IndexOf('=', StringComparison.Ordinal) + 1)..], line);
                            }
                        }
                    }

                    break;

                case "helmCharts":
                    foreach (var (key, files) in Items(value, name).SelectMany(one => Members(one, name)))
                    {
                        if (key is "valuesFile" or "additionalValuesFiles")
                        {
                            Files(files, key);
                        }
                    }

                    break;
            }
        }
    }

    /// <summary>Adds each file <paramref name="value"/> names: one, or a list of them, each by itself or as a <c>path</c> with what is said of it.</summary>
    private void Files(YamlWritten value, string place)
    {
        foreach (var item in Items(value, place))
        {
            Name(item);

            foreach (var path in Values(item, "path"))
            {
                Name(path);
            }
        }
    }

    /// <summary>Adds what the path <paramref name="value"/> writes names, as <see cref="Name(string, int, bool, bool)"/> does, once in each way; nothing where it writes no path (<see cref="Text"/>).</summary>
    private void Name(YamlWritten? value, bool folder = false, bool fromRoot = false)
    {
        if (Once(value, (folder ? "folder" : "file") + (fromRoot ? " of the tree" : string.Empty)) is (var path, var line))
        {
            Name(path, line, folder, fromRoot);
        }
    }

    /// <summary>
    /// Adds what <paramref name="path"/> names: a file, what it matches where it holds a wildcard, and - where
    /// <paramref name="folder"/> - the folder it may be, whose every file is read. It begins at this file's folder, where
    /// one that begins with a separator is the machine's and none of the tree's, or <paramref name="fromRoot"/>.
    /// </summary>
    private void Name(string path, int line, bool folder = false, bool fromRoot = false)
    {
        if (FileAddress.OfPath(path) is not { } address || (address.Rooted && !fromRoot))
        {
            return;
        }

        var names = fromRoot ? _links.FromRoot(address.Names) : address.Names;

        if (GlobPattern.IsPattern(names))
        {
            _links.Pattern(names, line);
            return;
        }

        if (!address.Folder)
        {
            _links.File(line, names);
        }

        if (folder)
        {
            _links.Folder(names, line);
        }
    }

    /// <summary>The mapping <paramref name="value"/> is, by itself or as an alias; <see langword="null"/> where it is none.</summary>
    private static YamlWritten? Mapping(YamlWritten? value) => YamlNodes.Resolve(value) is { Kind: YamlWrittenKind.Mapping } mapping ? mapping : null;

    /// <summary>
    /// The text <paramref name="value"/> writes, by itself or as an alias; <see langword="null"/> where it is blank, holds a
    /// control character, as no path does - a line break, or a mark of this reader's own (<see cref="PathText"/>) - or a
    /// value only what reads the file puts there.
    /// </summary>
    private static string? Text(YamlWritten? value)
        => YamlNodes.Resolve(value) is { Kind: YamlWrittenKind.Scalar, Value: { } text } && !string.IsNullOrWhiteSpace(text)
            && !text.Any(character => character < ' ') && !Filled.Any(mark => text.Contains(mark, StringComparison.Ordinal)) ? text : null;

    /// <summary>
    /// The text <paramref name="value"/> writes (<see cref="Text"/>), with the line it is written on, the first time it is
    /// read as <paramref name="meaning"/>; <see langword="null"/> each time after that, whatever reaches it, its text not
    /// looked through again.
    /// </summary>
    private (string Text, int Line)? Once(YamlWritten? value, string meaning)
        => YamlNodes.Resolve(value) is { Kind: YamlWrittenKind.Scalar } written && _read.Add((written, meaning)) && Text(written) is { } text
            ? (text, Line(written))
            : null;

    /// <summary>The line <paramref name="written"/> is on: a step of the work a reference costs.</summary>
    /// <param name="written">The scalar read.</param>
    private int Line(YamlWritten written)
    {
        Work.Step();
        return _lineOf(written);
    }

    /// <summary>
    /// The members of the mapping <paramref name="value"/> is, those of what it merges after its own, in order
    /// (<see cref="YamlNodes.MergesOf"/>): each mapping's once at each <paramref name="place"/>, and each list's it merges
    /// by an alias; none where it is no mapping.
    /// </summary>
    private IEnumerable<(string Name, YamlWritten Value)> Members(YamlWritten? value, string place)
    {
        var pending = new Stack<YamlWritten>();

        if (Mapping(value) is { } mapping)
        {
            pending.Push(mapping);
        }

        while (pending.TryPop(out var looked))
        {
            if (!_read.Add((looked, place)))
            {
                continue;
            }

            foreach (var (key, held) in YamlNodes.Entries(looked))
            {
                Work.Step();
                yield return (key.Value!, held);
            }

            foreach (var (merged, _, _) in YamlNodes.MergesOf(looked).Reverse())
            {
                pending.Push(merged);
            }
        }
    }

    /// <summary>The value of the key <paramref name="name"/> of the mapping <paramref name="value"/> is, and of each it merges that has one: each mapping's once for each name.</summary>
    private IEnumerable<YamlWritten> Values(YamlWritten? value, string name)
        => Members(value, $"{name}:").Where(member => member.Name == name).Select(member => member.Value);

    /// <summary>The items of the list <paramref name="value"/> is, each what it is by itself or as an alias, the list's once at each <paramref name="place"/>; what it is, where it is no list.</summary>
    private IEnumerable<YamlWritten> Items(YamlWritten? value, string place)
    {
        if (YamlNodes.Resolve(value) is not { } node)
        {
            return [];
        }

        return node.Kind != YamlWrittenKind.Sequence ? [node]
            : _read.Add((node, $"{place}[]")) ? node.Children.Select(child =>
            {
                Work.Step();
                return YamlNodes.Resolve(child);
            }).OfType<YamlWritten>()
            : [];
    }

    /// <summary>
    /// Whether <paramref name="node"/> is written with a local tag that includes a file, whatever the program that reads it
    /// names it after the word (<c>!include</c>, <c>!include_dir_list</c>, <c>!import</c>): a node begins at its properties,
    /// an anchor and a tag in either order, each up to a blank.
    /// </summary>
    private bool IsInclude(YamlWritten node)
    {
        var text = _input.Text;
        var at = Math.Clamp(node.Start.Index, 0, text.Length);

        for (var properties = 0; properties < 2 && at < text.Length && text[at] is '&' or '!'; properties++)
        {
            var tag = text[at] == '!';
            var word = ++at;

            while (at < text.Length && char.IsAsciiLetter(text[at]))
            {
                at++;
            }

            if (tag && text.Slice(word, Math.Min(at, word + 8)).ToLowerInvariant() is "include" or "import")
            {
                return true;
            }

            while (at < text.Length && !char.IsWhiteSpace(text[at]))
            {
                at++;
            }

            while (at < text.Length && char.IsWhiteSpace(text[at]))
            {
                at++;
            }
        }

        return false;
    }
}
