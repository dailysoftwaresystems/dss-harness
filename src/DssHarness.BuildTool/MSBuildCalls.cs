using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Microsoft.Build.Construction;
using Microsoft.Build.Definition;
using Microsoft.Build.Evaluation;
using Microsoft.Build.Execution;
using Microsoft.Build.Framework;

namespace DssHarness.BuildTool;

/// <summary>
/// Every call this program makes of MSBuild, in this file alone: what an older SDK's lacks is met in one question's answer
/// (<see cref="MissingMethodException"/>, <see cref="TypeLoadException"/>), never before.
/// </summary>
internal sealed class MSBuildCalls(string sdk)
{
    /// <summary>What MSBuild's reserved property for the folder it was started from is named: this program's own, where a run of its own would be the project's.</summary>
    private const string StartedFrom = "MSBuildStartupDirectory";

    private Session? _session;

    /// <summary>Writes what <paramref name="question"/> asks, as members of the object begun; or why MSBuild does not answer it.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public string? Answer(Question question, Utf8JsonWriter to)
    {
        if (question.Method == "renew")
        {
            _session?.Dispose();
            _session = null;
            return null;
        }

        _session ??= new Session(sdk);
        return question.Method switch
        {
            "evaluate" => _session.Evaluate(question, to),
            "preprocess" => _session.Preprocess(question),
            "build" => _session.Build(question, to),
            var other => $"'{other}' is not answered here",
        };
    }

    /// <summary>
    /// What questions share until the files they are of may have moved: each file of an import read once, and each target of a
    /// project others refer to built once for all that ask the same of it.
    /// </summary>
    private sealed class Session(string sdk) : IDisposable
    {
        private readonly ProjectCollection _projects = new();
        private readonly Heard _heard = new();
        private (Question Of, Project Project)? _last;
        private bool _building;

        /// <summary>Of each file read, by its path: whether it is not the SDK's, whether it names <see cref="StartedFrom"/>, and whether it calls a function of a type's, which may read by the folder it is evaluated in. The SDK's own do neither for what this asks.</summary>
        private readonly Dictionary<string, (bool Own, bool StartedFrom, bool Calls)> _files = [];

        /// <summary>What is known of the evaluation of each project another refers to, by its path and what it was given (<see cref="Under"/>).</summary>
        private readonly Dictionary<(string Path, string Under), Referred> _referred = [];

        /// <summary>What <see cref="MovedOf"/> told of each evaluation, by the project's path and what it was given (<see cref="Under"/>).</summary>
        private readonly Dictionary<(string Path, string Under), string?> _moved = [];

        /// <summary>The values of the properties asked, as the evaluation leaves them.</summary>
        public string? Evaluate(Question question, Utf8JsonWriter to)
        {
            var project = Evaluated(question);
            Write(to, question.Properties, project.GetPropertyValue);
            return Moved(project);
        }

        /// <summary>The project with each import in its place, written to the file asked, as <c>-preprocess</c> writes it.</summary>
        public string? Preprocess(Question question)
        {
            var project = Evaluated(question);
            using var text = new StreamWriter(question.Into!, append: false, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            project.SaveLogicalProject(text);
            return Moved(project);
        }

        /// <summary>
        /// The values and the items asked, as the build of the target leaves them. The project is evaluated here and handed over: one MSBuild evaluates itself for a build stands
        /// in the folder its first build was begun from, where a run of its own stands in the project's, so a file a property's function reads by a relative path would be another's, or none.
        /// </summary>
        public string? Build(Question question, Utf8JsonWriter to)
        {
            var project = Evaluated(question);

            if (Moved(project) is { } moved)
            {
                return moved;
            }

            if (!_building)
            {
                BuildManager.DefaultBuildManager.BeginBuild(new BuildParameters(_projects) { MaxNodeCount = 1, EnableNodeReuse = false, Loggers = [_heard] });
                _building = true;
            }

            _ = Referring(project.FullPath, project.GlobalProperties).Stood.Add(question.From);
            var asked = BuildManager.DefaultBuildManager.PendBuildRequest(new BuildRequestData(
                project.CreateProjectInstance(), [question.Target!], null, BuildRequestDataFlags.ProvideProjectStateAfterBuild | BuildRequestDataFlags.ReplaceExistingProjectInstance));
            var result = asked.Execute();

            if (result.OverallResult != BuildResultCode.Success || result.ProjectStateAfterBuild is not { } state)
            {
                return _heard.Of(asked.SubmissionId) ?? result.Exception?.Message ?? $"its target '{question.Target}' failed, saying no error";
            }

            // What it took of a project it refers to is that project's evaluation, which MSBuild made here.
            var asking = (project.FullPath, Under(project.GlobalProperties));

            foreach (var (built, given) in _heard.Built(asked.SubmissionId).Where(built => built.Key != asking))
            {
                if (ApartOf(built.Path, given, question.From, project.GetPropertyValue(StartedFrom)) is { } apart)
                {
                    return apart;
                }
            }

            Write(to, question.Properties, state.GetPropertyValue);
            to.WriteStartObject("Items");

            foreach (var type in question.Items)
            {
                to.WriteStartArray(type);

                foreach (var item in state.GetItems(type))
                {
                    to.WriteStartObject();
                    to.WriteString("Identity", item.EvaluatedInclude);

                    foreach (var name in ((ITaskItem)item).MetadataNames.Cast<string>().Where(name => name != "Identity"))
                    {
                        to.WriteString(name, item.GetMetadataValue(name));
                    }

                    to.WriteEndObject();
                }

                to.WriteEndArray();
            }

            to.WriteEndObject();
            return null;
        }

        /// <inheritdoc/>
        public void Dispose()
        {
            if (_building)
            {
                BuildManager.DefaultBuildManager.EndBuild();
                BuildManager.DefaultBuildManager.ResetCaches();
            }

            _projects.UnloadAllProjects();
            _projects.Dispose();
        }

        /// <summary>The project evaluated under what the question gives it: the last one's own where it is asked again, which is let go once another is.</summary>
        private Project Evaluated(Question question)
        {
            if (_last is { } last)
            {
                if (last.Of.Project == question.Project && last.Of.From == question.From && Same(last.Of.Given, question.Given) && Same(last.Of.Environment, question.Environment))
                {
                    return last.Project;
                }

                _last = null;
                _projects.UnloadProject(last.Project);
            }

            var project = _projects.LoadProject(question.Project, question.Given, null);
            _last = (question, project);
            return project;
        }

        private static bool Same(Dictionary<string, string> one, Dictionary<string, string> other)
            => one.Count == other.Count && one.All(set => other.TryGetValue(set.Key, out var value) && value == set.Value);

        /// <summary>
        /// Why the evaluation MSBuild made here of the project at <paramref name="path"/>, which the one asked refers to, is not the one a run of its own would make: it was made in the folder the first build
        /// was begun from (<paramref name="first"/>), or in the project's own where it was asked itself, and a run of the asked one's own makes it in <paramref name="from"/>. What it is made of may read by that folder
        /// anywhere - a function given a relative path, one of the SDK's given a value the project wrote - so the evaluations themselves are compared, each made once in each folder. One alike in two folders, of
        /// whose files none but the SDK's calls a function, is alike in every other. A value that differs counts where what was built could read it (<see cref="Reads"/>). Null where none does.
        /// </summary>
        private string? ApartOf(string path, IDictionary<string, string> given, string from, string first)
        {
            var referred = Referring(path, given);

            if (referred.Alike)
            {
                return null;
            }

            if (referred.First is null)
            {
                (referred.First, referred.Files) = EvaluatedIn(first, from, path, given);
                referred.Apart[first] = new Dictionary<string, (string? Named, string? Value)>();
            }

            var here = ApartIn(from);

            if (MovedOf(path, given, () => referred.Files) is { } moved)
            {
                return moved;
            }

            foreach (var folder in referred.Stood.Prepend(first).Where(folder => folder != from).Distinct())
            {
                var there = ApartIn(folder);

                if (here.Count == 0 && there.Count == 0)
                {
                    referred.Alike = !referred.Files.Any(file => ReadOf(file).Calls);

                    if (referred.Alike)
                    {
                        // Compared with nothing more.
                        referred.First = null;
                        return null;
                    }
                }
                else if (here.Keys.Concat(there.Keys).Where(name => In(here, name) != In(there, name) && Reads(path, referred, (here.TryGetValue(name, out var value) ? value : there[name]).Named)).ToList() is { Count: > 0 } apart && OfTheFolder(apart) is { } name)
                {
                    return $"'{path}', which it is built with, reads something by a relative path: its {name} is another evaluated in '{folder}', as here, and in '{from}', as by a run of this project's own";
                }
            }

            return null;

            // What the evaluation in the folder leaves otherwise than the one in the first folder does, null for what it leaves none of.
            IReadOnlyDictionary<string, (string? Named, string? Value)> ApartIn(string folder)
            {
                if (!referred.Apart.TryGetValue(folder, out var apart))
                {
                    var (values, _) = EvaluatedIn(folder, from, path, given);
                    referred.Apart[folder] = apart = Differing(referred.First, values);
                }

                return apart;
            }

            string? In(IReadOnlyDictionary<string, (string? Named, string? Value)> apart, string name) => apart.TryGetValue(name, out var value) ? value.Value : referred.First.GetValueOrDefault(name).Value;

            // The first that is the folder's own: a value that is another each time it is made - a time, a new id - is told by making the first folder's again, and known from then on.
            string? OfTheFolder(List<string> apart)
            {
                if (apart.Exists(name => !referred.EachTime.Contains(name)))
                {
                    referred.EachTime.UnionWith(Differing(referred.First, EvaluatedIn(first, from, path, given).Values).Keys);
                }

                return apart.Find(name => !referred.EachTime.Contains(name));
            }

            static Dictionary<string, (string? Named, string? Value)> Differing(Dictionary<string, (string? Named, string Value)> one, Dictionary<string, (string? Named, string Value)> other)
                => one.Keys.Concat(other.Keys).Distinct().Where(name => one.GetValueOrDefault(name).Value != other.GetValueOrDefault(name).Value).ToDictionary(name => name, name => (one.TryGetValue(name, out var had) ? had.Named : other[name].Named, (string?)other.GetValueOrDefault(name).Value));
        }

        /// <summary>
        /// Whether what a build of the project at <paramref name="path"/> read once it was evaluated names <paramref name="named"/>: a target it ran, anywhere in it, or what says whether and when any
        /// other runs. The SDK makes some values by the folder it is evaluated in that no target of these reads, and a project referred to is asked a few targets alone. Each target is read once, as it is first run.
        /// </summary>
        private bool Reads(string path, Referred referred, string? named)
        {
            if (named is null)
            {
                return true;
            }

            referred.Targets ??= referred.Files.SelectMany(file => ProjectRootElement.Open(file, _projects).Targets).ToLookup(target => target.Name, StringComparer.OrdinalIgnoreCase);

            if (referred.Read.Count == 0)
            {
                referred.Read.UnionWith(referred.Targets.SelectMany(targets => targets).SelectMany(target => Words(string.Join(' ', target.Condition, target.DependsOnTargets, target.BeforeTargets, target.AfterTargets))));
            }

            foreach (var ran in _heard.Ran(path).Where(referred.Ran.Add))
            {
                referred.Read.UnionWith(referred.Targets[ran].SelectMany(target => Words(target.OuterElement)));
            }

            return referred.Read.Contains(named);
        }

        /// <summary>The names written in a text: each run of what a name of MSBuild's is made of.</summary>
        private static IEnumerable<string> Words(string text)
        {
            for (int at = 0, end; at < text.Length; at = end + 1)
            {
                for (end = at; end < text.Length && (char.IsLetterOrDigit(text[end]) || text[end] is '_' or '-'); end++)
                {
                }

                if (end > at)
                {
                    yield return text[at..end];
                }
            }
        }

        /// <summary>
        /// All an evaluation leaves a build where the project is evaluated anew, as MSBuild evaluates one another refers to, standing in <paramref name="folder"/>, and the files it is made of: its properties, its items
        /// and what each type gives its own, the imports, the targets it begins with and the tasks its files that are not the SDK's name, each by what it is said as, with the name a target reads it by; none where the
        /// build is of it whoever reads. After it the process stands in <paramref name="from"/> again, where the question does.
        /// </summary>
        private (Dictionary<string, (string? Named, string Value)> Values, IReadOnlyList<string> Files) EvaluatedIn(string folder, string from, string path, IDictionary<string, string> given)
        {
            Directory.SetCurrentDirectory(folder);

            try
            {
                var evaluated = ProjectInstance.FromFile(path, new ProjectOptions { GlobalProperties = given, ProjectCollection = _projects });
                IReadOnlyList<string> files = [path, .. evaluated.ImportPaths];
                var values = new Dictionary<string, (string? Named, string Value)>(StringComparer.Ordinal)
                {
                    ["list of imports"] = (null, string.Join('\0', files)),
                    ["list of initial targets"] = (null, string.Join('\0', evaluated.InitialTargets)),
                    ["list of default targets"] = (null, string.Join('\0', evaluated.DefaultTargets)),
                };

                foreach (var property in evaluated.Properties)
                {
                    values[$"property '{property.Name}'"] = (property.Name, property.EvaluatedValue);
                }

                foreach (var (type, definition) in evaluated.ItemDefinitions)
                {
                    values[$"definition of '{type}' items"] = (type, Told(definition.Metadata));
                }

                foreach (var type in evaluated.Items.GroupBy(item => item.ItemType, StringComparer.OrdinalIgnoreCase))
                {
                    values[$"list of '{type.Key}' items"] = (type.Key, string.Join('\0', type.Select(item => $"{item.EvaluatedInclude}\0{Told(item.Metadata)}")));
                }

                foreach (var task in files.Where(file => ReadOf(file).Own).SelectMany(file => ProjectRootElement.Open(file, _projects).UsingTasks))
                {
                    var name = evaluated.ExpandString(task.TaskName);
                    values[$"task '{name}' named in {task.Location.LocationString}"] = (name[(name.LastIndexOf('.') + 1)..], evaluated.ExpandString($"{task.AssemblyFile}\0{task.AssemblyName}\0{task.Condition}"));
                }

                return (values, files);
            }
            finally
            {
                Directory.SetCurrentDirectory(from);
            }

            static string Told(IEnumerable<ProjectMetadataInstance> metadata)
                => string.Join('\0', metadata.OrderBy(one => one.Name, StringComparer.OrdinalIgnoreCase).Select(one => $"{one.Name}={one.EvaluatedValue}"));
        }

        private Referred Referring(string path, IDictionary<string, string> given)
        {
            var evaluated = (path, Under(given));
            return _referred.TryGetValue(evaluated, out var referred) ? referred : _referred[evaluated] = new Referred();
        }

        private (bool Own, bool StartedFrom, bool Calls) ReadOf(string file)
        {
            if (!_files.TryGetValue(file, out var read))
            {
                var own = !file.StartsWith(sdk, StringComparison.OrdinalIgnoreCase);
                var text = own && File.Exists(file) ? File.ReadAllText(file) : string.Empty;
                _files[file] = read = (own, text.Contains(StartedFrom, StringComparison.OrdinalIgnoreCase), text.Contains("]::", StringComparison.Ordinal));
            }

            return read;
        }

        /// <summary>
        /// Why the evaluation is not the one a run of its own would make: a file it is made of reads the folder MSBuild was started from (<see cref="StartedFrom"/>),
        /// this program's for every project. The SDK's own read it for what a command line gives a restore alone. Null where none does. Each file read once.
        /// </summary>
        private string? Moved(Project project) => MovedOf(project.FullPath, project.GlobalProperties, () => project.Imports.Select(import => import.ImportedProject.FullPath));

        /// <summary>The same of the project at <paramref name="path"/> evaluated under <paramref name="given"/>, whose imports are asked for where it was not told of so yet: what it imports may be by the framework.</summary>
        private string? MovedOf(string path, IDictionary<string, string> given, Func<IEnumerable<string>> imported)
        {
            var evaluated = (path, Under(given));

            if (_moved.TryGetValue(evaluated, out var told))
            {
                return told;
            }

            foreach (var file in imported().Prepend(path))
            {
                if (ReadOf(file).StartedFrom)
                {
                    return _moved[evaluated] = $"'{file}' reads '{StartedFrom}', the folder the build tool is started from, which is this program's own";
                }
            }

            return _moved[evaluated] = null;
        }

        private static void Write(Utf8JsonWriter to, List<string> names, Func<string, string> valueOf)
        {
            to.WriteStartObject("Properties");

            foreach (var name in names)
            {
                to.WriteString(name, valueOf(name));
            }

            to.WriteEndObject();
        }
    }

    /// <summary>What a session knows of the evaluation of a project another refers to, under one set of properties.</summary>
    private sealed class Referred
    {
        /// <summary>The folders MSBuild was handed its evaluation from, beside the one it evaluates in itself: the project's own, once it is asked itself.</summary>
        public HashSet<string> Stood { get; } = [];

        /// <summary>What its evaluation in the first folder left, by what each is said as, with the name a target reads it by; null before it was made.</summary>
        public Dictionary<string, (string? Named, string Value)>? First { get; set; }

        /// <summary>What its evaluation in each folder left otherwise than <see cref="First"/>.</summary>
        public Dictionary<string, IReadOnlyDictionary<string, (string? Named, string? Value)>> Apart { get; } = [];

        /// <summary>What is another each time it is evaluated, wherever.</summary>
        public HashSet<string> EachTime { get; } = [];

        /// <summary>Its targets by their names, once asked for.</summary>
        public ILookup<string, ProjectTargetElement>? Targets { get; set; }

        /// <summary>Those of its targets run whose words <see cref="Read"/> holds.</summary>
        public HashSet<string> Ran { get; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Every word of what its builds read once it was evaluated.</summary>
        public HashSet<string> Read { get; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>The files it is made of.</summary>
        public IReadOnlyList<string> Files { get; set; } = [];

        /// <summary>Whether it is alike in whichever folder.</summary>
        public bool Alike { get; set; }
    }

    /// <summary>The global properties an evaluation is given, as one text, whatever the order and the case of their names.</summary>
    private static string Under(IDictionary<string, string> given)
        => string.Join('\0', given.OrderBy(set => set.Key, StringComparer.OrdinalIgnoreCase).Select(set => $"{set.Key.ToUpperInvariant()}={set.Value}"));

    /// <summary>What the builds said: the errors each question's raised, in order, the projects it was of, and the targets run of each.</summary>
    private sealed class Heard : ILogger
    {
        private readonly Dictionary<int, List<string>> _said = [];

        /// <summary>Each project a question's build evaluated or took an answer of, with the global properties it did it under.</summary>
        private readonly Dictionary<int, Dictionary<(string Path, string Under), IDictionary<string, string>>> _built = [];

        /// <summary>The targets run of each project, by its path, under whatever properties.</summary>
        private readonly Dictionary<string, HashSet<string>> _ran = [];

        /// <inheritdoc/>
        public LoggerVerbosity Verbosity { get; set; } = LoggerVerbosity.Quiet;

        /// <inheritdoc/>
        public string? Parameters { get; set; }

        /// <summary>What the build <paramref name="submission"/> raised; null where it raised none.</summary>
        public string? Of(int submission)
        {
            lock (_said)
            {
                return _said.Remove(submission, out var said) ? string.Join('\n', said) : null;
            }
        }

        /// <summary>The projects the build <paramref name="submission"/> was of, the one asked among them, once under each set of properties it was evaluated under.</summary>
        public IReadOnlyDictionary<(string Path, string Under), IDictionary<string, string>> Built(int submission)
        {
            lock (_said)
            {
                return _built.Remove(submission, out var built) ? built : [];
            }
        }

        /// <summary>The targets every build so far ran of the project at <paramref name="path"/>.</summary>
        public IReadOnlySet<string> Ran(string path)
        {
            lock (_said)
            {
                return _ran.TryGetValue(path, out var ran) ? new HashSet<string>(ran, ran.Comparer) : [];
            }
        }

        /// <inheritdoc/>
        public void Initialize(IEventSource eventSource)
        {
            eventSource.ErrorRaised += (_, error) =>
            {
                lock (_said)
                {
                    var submission = error.BuildEventContext?.SubmissionId ?? BuildEventContext.InvalidSubmissionId;
                    (_said.TryGetValue(submission, out var said) ? said : _said[submission] = []).Add($"{error.File}({error.LineNumber},{error.ColumnNumber}): error {error.Code}: {error.Message}");
                }
            };

            eventSource.TargetStarted += (_, started) =>
            {
                lock (_said)
                {
                    _ = (_ran.TryGetValue(started.ProjectFile, out var ran) ? ran : _ran[started.ProjectFile] = new(StringComparer.OrdinalIgnoreCase)).Add(started.TargetName);
                }
            };

            eventSource.ProjectStarted += (_, started) =>
            {
                lock (_said)
                {
                    if (started is { ProjectFile: { Length: > 0 } file, BuildEventContext.SubmissionId: var submission })
                    {
                        var given = started.GlobalProperties ?? new Dictionary<string, string>();
                        (_built.TryGetValue(submission, out var built) ? built : _built[submission] = []).TryAdd((file, Under(given)), given);
                    }
                }
            };
        }

        /// <inheritdoc/>
        public void Shutdown()
        {
        }
    }
}
