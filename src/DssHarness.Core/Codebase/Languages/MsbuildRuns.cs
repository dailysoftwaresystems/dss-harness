using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using DssHarness.Core.Repository;
using DssHarness.Core.Text;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// What an MSBuild project builds to run, rather than to call its code, told as its reader goes through it - each element
/// it opens (<see cref="Open"/>), the text it holds (<see cref="Add"/>), its end (<see cref="Close"/>) - and, once the
/// whole of it is read (<see cref="End"/>): each project a <c>ProjectReference</c> takes no assembly of
/// (<c>ReferenceOutputAssembly</c> false), and each an <c>MSBuild</c> task builds for the path of what it builds (its
/// <c>GetTargetPath</c> or <c>Build</c> target, or - where it names no target - the targets that project builds by default,
/// read where that project's own file is: <see cref="ExtractRun.ByDefault"/>), with the key of the assembly's metadata that
/// path is given under: an
/// <c>AssemblyMetadata</c> item, or an <c>AssemblyAttribute</c> of <c>AssemblyMetadataAttribute</c>, whose value names
/// the item or the property the task's output is put in. Each key the assembly's metadata gives by a name the file writes
/// is a key of the project's that code reads by that name. And of the project itself, the targets it builds where it is
/// built with none named (<see cref="DefaultTargets"/>), which a task of another project that names none builds.
/// </summary>
/// <remarks>
/// A path or a name written through a property, an item list or an item's metadata is not seen: such a project runs
/// nothing here, and such a key is none.
/// </remarks>
internal sealed class MsbuildRuns
{
    /// <summary>The attribute whose key and value an assembly carries as its metadata, as an <c>AssemblyAttribute</c> names it.</summary>
    private static readonly string[] MetadataAttributes = ["System.Reflection.AssemblyMetadataAttribute", "AssemblyMetadataAttribute"];

    /// <summary>The targets whose output is the path of what a project builds.</summary>
    private static readonly string[] PathTargets = ["GetTargetPath", "Build"];

    /// <summary>The <c>DefaultTargets</c> its <c>Project</c> element writes; <see langword="null"/> where it writes none.</summary>
    private string? _defaults;

    /// <summary>Whether the file's root is a <c>Project</c>: only a project builds anything by default.</summary>
    private bool _project;

    /// <summary>Whether it is built with an SDK - its <c>Project</c>'s <c>Sdk</c>, an <c>Sdk</c> element, or an <c>Import</c> of one - whose targets build by default.</summary>
    private bool _sdk;

    /// <summary>Whether it imports a file that is no SDK, whose own default targets would be taken where it writes none.</summary>
    private bool _imports;

    /// <summary>The name of the first target it declares; <see langword="null"/> where it declares none.</summary>
    private string? _first;

    /// <summary>A list of items a value names (<c>@(Name)</c>, <c>@(Name->'...')</c>), or a property (<c>$(Name)</c>), by its name.</summary>
    private static readonly Regex Named = LinearRegex.Compile(@"(?<kind>[@$])\(\s*(?<name>[A-Za-z_][A-Za-z0-9_.\-]*)");

    /// <summary>The projects the references say the project runs, each with its line.</summary>
    private readonly List<(string Project, int Line)> _referenced = [];

    /// <summary>The projects whose path each item list or property an <c>MSBuild</c> task's output is put in holds, by its kind's mark and its name, as often as a task puts it there.</summary>
    private readonly Dictionary<string, List<(string Project, bool ByDefault)>> _outputs = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Each key the assembly's metadata gives, with its value as written and its line.</summary>
    private readonly List<(string Key, string Value, int Line)> _metadata = [];

    /// <summary>The element being read that says something of what the project runs; <see langword="null"/> where none is open.</summary>
    private Element? _open;

    /// <summary>What an element being read is.</summary>
    private enum Kind
    {
        /// <summary>A <c>ProjectReference</c>.</summary>
        Reference,

        /// <summary>An <c>MSBuild</c> task that asks the path of what a project builds.</summary>
        Task,

        /// <summary>An <c>AssemblyMetadata</c> item.</summary>
        Metadata,

        /// <summary>An <c>AssemblyAttribute</c> of <c>AssemblyMetadataAttribute</c>.</summary>
        Attribute,
    }

    /// <summary>Opens the element <paramref name="reader"/> stands on, named <paramref name="element"/>, and leaves it there.</summary>
    /// <param name="reader">The file's reader.</param>
    /// <param name="element">The element's name.</param>
    /// <param name="depth">How many elements hold it.</param>
    /// <param name="line">The line it is written on.</param>
    public void Open(XmlReader reader, string element, int depth, int line)
    {
        ArgumentNullException.ThrowIfNull(reader);

        if (_open is { } holder)
        {
            // What an element it says something of holds directly: what a task puts its output in, and else the metadata
            // whose text is read.
            if (depth == holder.Depth + 1 && holder.Kind == Kind.Task && element == "Output" && Attribute(reader, "TaskParameter") is { } parameter
                && string.Equals(parameter.Trim(), "TargetOutputs", StringComparison.OrdinalIgnoreCase))
            {
                Output('@', Attribute(reader, "ItemName"), holder);
                Output('$', Attribute(reader, "PropertyName"), holder);
            }
            else if (depth == holder.Depth + 1 && holder.Kind != Kind.Task)
            {
                holder.Child = element;
                holder.Text.Clear();
            }

            return;
        }

        // What the project builds where it is built with no target named, as MSBuild takes it: its own DefaultTargets, an
        // SDK's - whose targets build - or else the first target of all it reads, its own first where it imports nothing.
        switch (element)
        {
            case "Project" when depth == 0:
                _project = true;
                _defaults = Attribute(reader, "DefaultTargets");
                _sdk |= !string.IsNullOrWhiteSpace(Attribute(reader, "Sdk"));
                break;
            case "Sdk":
                _sdk = true;
                break;
            case "Import" when !string.IsNullOrWhiteSpace(Attribute(reader, "Sdk")):
                _sdk = true;
                break;
            case "Import":
                _imports = true;
                break;
            case "Target" when _first is null:
                _first = Attribute(reader, "Name") ?? string.Empty;
                break;
        }

        Kind? kind = element switch
        {
            "ProjectReference" => Kind.Reference,
            "MSBuild" when Attribute(reader, "Targets") is not { } targets || BuildsItsPath(targets.Split(';')) => Kind.Task,
            "AssemblyMetadata" => Kind.Metadata,
            "AssemblyAttribute" when Attribute(reader, "Include")?.Trim() is { } attribute && MetadataAttributes.Contains(attribute, StringComparer.Ordinal) => Kind.Attribute,
            _ => null,
        };

        if (kind is null)
        {
            return;
        }

        var opened = new Element(kind.Value, depth, line);
        _open = opened;

        for (var more = reader.MoveToFirstAttribute(); more; more = reader.MoveToNextAttribute())
        {
            opened.Said[reader.LocalName] = reader.Value;
        }

        reader.MoveToElement();
    }

    /// <summary>Adds <paramref name="text"/> to the metadata being read, where one is.</summary>
    /// <param name="text">Text the file writes there, a comment none of it.</param>
    public void Add(string text)
    {
        if (_open is { Child: not null } open)
        {
            open.Text.Append(text);
        }
    }

    /// <summary>Closes the element that is <paramref name="depth"/> elements deep: what it says is kept once it ends.</summary>
    /// <param name="depth">How many elements hold it.</param>
    public void Close(int depth)
    {
        if (_open is not { } open)
        {
            return;
        }

        if (depth == open.Depth + 1 && open.Child is { } child)
        {
            open.Said[child] = open.Text.ToString();
            open.Child = null;
            return;
        }

        if (depth != open.Depth)
        {
            return;
        }

        _open = null;

        switch (open.Kind)
        {
            case Kind.Reference when string.Equals(open.Said.GetValueOrDefault("ReferenceOutputAssembly")?.Trim(), "false", StringComparison.OrdinalIgnoreCase):
                _referenced.AddRange(Projects(open.Said.GetValueOrDefault("Include")).Select(project => (project, open.Line)));
                break;

            case Kind.Metadata:
                Metadata(open.Said.GetValueOrDefault("Include"), open.Said.GetValueOrDefault("Value"), open.Line);
                break;

            case Kind.Attribute:
                Metadata(open.Said.GetValueOrDefault("_Parameter1"), open.Said.GetValueOrDefault("_Parameter2"), open.Line);
                break;
        }
    }

    /// <summary>
    /// The keys the assembly's metadata gives by a name the file writes, each once with the line it is first given on, and
    /// the programs the project runs, each once for each key a path to what it builds is given under - and once with none,
    /// where a reference says it runs it and no key gives its path - in the order written.
    /// </summary>
    public (IReadOnlyList<(string Key, int Line)> Keys, IReadOnlyList<ExtractRun> Runs) End()
    {
        var keys = new List<(string Key, int Line)>();
        var runs = new List<ExtractRun>();
        var named = new HashSet<string>(StringComparer.Ordinal);
        var ran = new HashSet<(string Project, string? Key)>();

        foreach (var (written, value, line) in _metadata)
        {
            if (ProjectFiles.Name(written) is not { } key || IsComputed(key))
            {
                continue;
            }

            if (named.Add(key))
            {
                keys.Add((key, line));
            }

            foreach (Match output in Named.Matches(value))
            {
                // A list's transform follows its name with "->", whose hyphen no name ends with.
                var name = output.Groups["name"].Value;
                var end = output.Index + output.Length;
                name = name.EndsWith('-') && end < value.Length && value[end] == '>' ? name[..^1] : name;

                foreach (var (project, byDefault) in _outputs.GetValueOrDefault($"{output.Groups["kind"].Value}{name}") ?? [])
                {
                    if (ran.Add((project, key)))
                    {
                        runs.Add(new ExtractRun(project, line) { Key = key, ByDefault = byDefault });
                    }
                }
            }
        }

        // A program a key gives the path of is run with that key, whatever reference also says it is run.
        var keyed = runs.Select(run => run.Project).ToHashSet(StringComparer.Ordinal);

        foreach (var (project, line) in _referenced)
        {
            if (!keyed.Contains(project) && ran.Add((project, null)))
            {
                runs.Add(new ExtractRun(project, line));
            }
        }

        return (keys, runs);
    }

    /// <summary>
    /// The targets the project builds where it is built with no target named, as its own file says them, where they give
    /// no path of what it builds: those its <c>DefaultTargets</c> names, or its first target where it imports nothing and
    /// names none; none - not to be told here - where its default is a value MSBuild computes, an import's, or nothing at
    /// all. <see langword="null"/> where what it builds by default gives its path (<see cref="BuildsItsPath"/>) - an SDK's
    /// targets where it names none, which build, or targets of its own that do - and where the file is no project: so what
    /// reads it asks no rule of MSBuild's.
    /// </summary>
    public IReadOnlyList<string>? DefaultTargets()
    {
        if (!_project)
        {
            return null;
        }

        IReadOnlyList<string>? targets;

        if (_defaults is { } written)
        {
            IReadOnlyList<string> named = [.. written.Split(';').Select(target => target.Trim()).Where(target => target.Length > 0)];

            targets = named.Count == 0 || named.Any(IsComputed) ? [] : named;
        }
        else
        {
            targets = _sdk ? null : !_imports && _first is { Length: > 0 } first && !IsComputed(first) ? [first] : [];
        }

        return targets is { Count: > 0 } && BuildsItsPath(targets) ? null : targets;
    }

    /// <summary>
    /// Whether building <paramref name="targets"/> gives the path of what a project builds: one of them is its
    /// <c>GetTargetPath</c> or its <c>Build</c> - the one rule, for a task's targets and a project's default ones alike.
    /// </summary>
    /// <param name="targets">The targets, as written.</param>
    internal static bool BuildsItsPath(IEnumerable<string> targets)
        => targets.Any(target => PathTargets.Contains(target.Trim(), StringComparer.OrdinalIgnoreCase));

    /// <summary>Keeps what the task <paramref name="task"/> builds as what the item list or the property <paramref name="name"/> holds, where it names one.</summary>
    private void Output(char kind, string? name, Element task)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return;
        }

        // A task that names no target builds what each project builds by default, read where that project's file is.
        var byDefault = !task.Said.ContainsKey("Targets");
        var held = _outputs.TryGetValue($"{kind}{name.Trim()}", out var known) ? known : _outputs[$"{kind}{name.Trim()}"] = [];
        held.AddRange(Projects(task.Said.GetValueOrDefault("Projects")).Select(project => (project, byDefault)));
    }

    /// <summary>Keeps the key <paramref name="key"/> of the assembly's metadata, given <paramref name="value"/>, where both are written.</summary>
    private void Metadata(string? key, string? value, int line)
    {
        if (key is not null)
        {
            _metadata.Add((key, value ?? string.Empty, line));
        }
    }

    /// <summary>The projects <paramref name="written"/>, a list of paths from the project file's folder, names: each seen whole, cleaned.</summary>
    private static IEnumerable<string> Projects(string? written)
        => (written ?? string.Empty).Split(';')
            .Select(entry => entry.Trim().Replace('\\', '/'))
            .Where(entry => entry.Length > 0 && !IsComputed(entry) && !GlobPattern.IsPattern(entry) && entry[0] != '/' && (entry.Length == 1 || entry[1] != ':'))
            .Select(CodeGraphIds.Clean)
            .Where(entry => entry != ".")
            .Distinct(StringComparer.Ordinal);

    /// <summary>Whether <paramref name="text"/> is made by MSBuild as it runs - a property, an item list, an item's metadata - and is not seen whole.</summary>
    private static bool IsComputed(string text)
        => text.Contains("$(", StringComparison.Ordinal) || text.Contains("@(", StringComparison.Ordinal) || text.Contains("%(", StringComparison.Ordinal);

    /// <summary>The value of the attribute <paramref name="name"/> of the element <paramref name="reader"/> stands on; <see langword="null"/> where it has none.</summary>
    private static string? Attribute(XmlReader reader, string name) => reader.GetAttribute(name);

    /// <summary>An element being read, and what it says: its attributes, and each element it holds whose text is read.</summary>
    private sealed class Element(Kind kind, int depth, int line)
    {
        public Kind Kind => kind;

        public int Depth => depth;

        public int Line => line;

        public Dictionary<string, string> Said { get; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>The element it holds whose text is being read; <see langword="null"/> where none is.</summary>
        public string? Child { get; set; }

        public StringBuilder Text { get; } = new();
    }
}
