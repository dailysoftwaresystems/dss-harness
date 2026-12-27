using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Xml;
using DssHarness.Core.Codebase.MSBuild;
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
/// <param name="sdk">The folder of the SDK whose MSBuild answers.</param>
/// <param name="own">Whether each question is asked from the folder this program was started in: it is then a run of its own, and nothing it evaluates is by another's folder.</param>
internal sealed class MSBuildCalls(string sdk, bool own)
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

        _session ??= new Session(sdk, own);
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
    private sealed class Session(string sdk, bool own) : IDisposable
    {
        /// <summary>
        /// The metadata MSBuild gives every item of the times of the file it names: each is a look at the disk as it is read, and nothing here reads one but a project whose file names it, to make an item's name of it. So
        /// they are answered for such a project alone; the SDK's own files read them for a target's property.
        /// </summary>
        private static readonly string[] Times = ["ModifiedTime", "CreatedTime", "AccessedTime"];

        /// <summary>
        /// How much deeper than the deepest folder that asks the one is that an evaluation is compared in (<see cref="ApartOf"/>): one deeper is enough for those, and a tree whose projects each lie a little deeper
        /// than the last would have each compared anew at every depth. More than a tree has folders in each other, as a rule; one that has more is compared once again.
        /// </summary>
        private const int Beyond = 20;

        private readonly ProjectCollection _projects = new();
        private readonly Heard _heard = new();
        private (Question Of, Project Project)? _last;
        private bool _building;

        /// <summary>
        /// What <c>dotnet</c> itself gives a build of a project that is no file: MSBuild's task looks for the file of each project a target names, NuGet's restore naming the very one, and takes one that is held in memory where
        /// it is told so; and it then takes none that is asked for a target it may lack.
        /// </summary>
        private static readonly KeyValuePair<string, string>[] Unlooked = [new("_BuildNonexistentProjectsByDefault", bool.TrueString), new("RestoreUseSkipNonexistentTargets", bool.FalseString)];

        /// <summary>Each project known that is no file, by its path, with its text: MSBuild finds it by that path, wherever one is named, while it is held here.</summary>
        private readonly Dictionary<string, (string Text, ProjectRootElement Root)> _unfiled = [];

        /// <summary>How many evaluations the comparison by folder made (<see cref="ApartOf"/>), told with each build's answer.</summary>
        private int _compared;

        /// <summary>Of each file read, by its path: whether it is not the SDK's, whether it names <see cref="StartedFrom"/>, whether it may read by the folder it is evaluated in, by a function (<see cref="CSharpFunctions.ReadsByFolder"/>) or a time of an item's file, whether it names a time of an item's file (<see cref="Times"/>), and each folder a <c>\</c> of its follows (<see cref="Standing"/>). The SDK's own do none but the last for what this asks. Of a workload's, which .NET ships beside the SDK (<see cref="_shipped"/>), <c>Ships</c> says so: the functions, and a <c>\</c> after what it reads of an item, count as little, and the rest as a project's own.</summary>
        private readonly Dictionary<string, (bool Own, bool Ships, bool StartedFrom, bool Calls, bool Times, HashSet<string> Folders)> _files = [];

        /// <summary>The folders .NET's own files are in (<see cref="CSharpSdkReads.Shipped"/>): the functions one calls, and the <c>\</c> it writes after what it reads of an item, are the SDK's own reading, as those of a file in the SDK's folder.</summary>
        private readonly IReadOnlyList<string> _shipped = [.. CSharpSdkReads.Shipped(sdk, Environment.GetEnvironmentVariable).Select(folder => Path.TrimEndingDirectorySeparator(folder) + Path.DirectorySeparatorChar)];

        /// <summary>The names of the folders in each folder asked of.</summary>
        private readonly Dictionary<string, List<string>> _folders = [];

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
                project.CreateProjectInstance(), question.Target!.Split(';'), null, BuildRequestDataFlags.ProvideProjectStateAfterBuild | BuildRequestDataFlags.ReplaceExistingProjectInstance));
            var result = asked.Execute();

            if (result.OverallResult != BuildResultCode.Success || result.ProjectStateAfterBuild is not { } state)
            {
                return _heard.Of(asked.SubmissionId) ?? result.Exception?.Message ?? $"its target '{question.Target}' failed, saying no error";
            }

            // What it took of a project it refers to is that project's evaluation, which MSBuild made here.
            var asking = (project.FullPath, Under(project.GlobalProperties));

            foreach (var (built, given) in _heard.Built(asked.SubmissionId).Where(built => !own && built.Key != asking))
            {
                if (ApartOf(built.Path, given, question.From, project.GetPropertyValue(StartedFrom)) is { } apart)
                {
                    return apart;
                }
            }

            Write(to, question.Properties, state.GetPropertyValue);
            to.WriteNumber("Compared", _compared);
            _compared = 0;
            to.WriteStartObject("Items");
            var times = project.Imports.Select(import => import.ImportedProject.FullPath).Prepend(project.FullPath).Any(file => ReadOf(file).Times);

            foreach (var type in question.Items)
            {
                to.WriteStartArray(type);

                foreach (var item in state.GetItems(type))
                {
                    to.WriteStartObject();
                    to.WriteString("Identity", item.EvaluatedInclude);

                    foreach (var name in ((ITaskItem)item).MetadataNames.Cast<string>().Where(name => name != "Identity" && (times || !Times.Contains(name, StringComparer.OrdinalIgnoreCase))))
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

            foreach (var (path, text) in question.Unfiled.Where(one => _unfiled.GetValueOrDefault(one.Key).Text != one.Value))
            {
                using var reader = XmlReader.Create(new StringReader(text));
                var root = ProjectRootElement.Create(reader, _projects);
                root.FullPath = path;
                _unfiled[path] = (text, root);
            }

            var project = _unfiled.TryGetValue(question.Project, out var held) ? new Project(held.Root, new Dictionary<string, string>(question.Given.Concat(Unlooked), StringComparer.OrdinalIgnoreCase), null, _projects) : _projects.LoadProject(question.Project, question.Given, null);
            _last = (question, project);
            return project;
        }

        private static bool Same(Dictionary<string, string> one, Dictionary<string, string> other)
            => one.Count == other.Count && one.All(set => other.TryGetValue(set.Key, out var value) && value == set.Value);

        /// <summary>
        /// Why the evaluation MSBuild made here of the project at <paramref name="path"/>, which the one asked refers to, is not the one a run of its own would make: it was made in the folder the first build
        /// was begun from (<paramref name="first"/>), or in the project's own where it was asked itself, and a run of the asked one's own makes it in <paramref name="from"/>. What it is made of may read by that folder
        /// anywhere - a function given a relative path, one of the SDK's given a value the project wrote - so the evaluations themselves are compared, each made once in each folder; and first with one made in a folder
        /// deeper than each, which tells of them all at once where nothing is by the folder. A value that differs counts where what was built could read it (<see cref="Reads"/>). Null where none does.
        /// </summary>
        private string? ApartOf(string path, IDictionary<string, string> given, string from, string first)
        {
            var referred = Referring(path, given);

            var others = referred.Stood.Prepend(first).Where(folder => folder != from).Distinct().ToList();
            var deepest = others.Append(from).Max(folder => DepthOf(folder, from));

            if (deepest <= referred.AlikeTo && others.TrueForAll(folder => Standing(referred, folder) == Standing(referred, from)))
            {
                return null;
            }

            if (referred.First is null)
            {
                (referred.First, referred.Files) = EvaluatedIn(first, from, path, given);
            }

            if (MovedOf(path, given, () => referred.Files) is { } moved)
            {
                return moved;
            }

            if (others.Count == 0)
            {
                return null;
            }

            if (AlikeWherever() && others.TrueForAll(folder => Standing(referred, folder) == Standing(referred, from)))
            {
                // On Windows compared with nothing more, but by one that stands deeper.
                referred.First = OperatingSystem.IsWindows() ? null : referred.First;
                return null;
            }

            var here = ApartIn(from);

            foreach (var folder in others)
            {
                var there = ApartIn(folder);

                if (here.Keys.Concat(there.Keys).Where(name => In(here, name) != In(there, name) && Reads(path, referred, name.Named)).ToList() is { Count: > 0 } apart && OfTheFolder(apart) is { Kind: not Kind.None } name)
                {
                    return $"'{path}', which it is built with, reads something by a relative path: its {name} is another evaluated in '{folder}', as here, and in '{from}', as by a run of this project's own";
                }
            }

            return null;

            // Whether, but for the folders that stand in it (Standing), the evaluation is one in every folder no deeper than one made for it, deeper than each asked of, with the first's such folders alone. Two paths made whole of one relative path from folders of two depths are two, unless it goes
            // up to the root from both - and then it does from each folder less deep. So one alike in both, of whose files none but the SDK's reads by the folder in another way, is alike in all of those.
            bool AlikeWherever()
            {
                if (referred.ByFolder ??= referred.Files.Any(file => ReadOf(file).Calls))
                {
                    return false;
                }

                if (deepest <= referred.AlikeTo)
                {
                    return true;
                }

                var made = Directory.CreateTempSubdirectory("dssharness-buildtool-").FullName;

                try
                {
                    var folder = made;
                    int depth;

                    while ((depth = DepthOf(folder, from)) < deepest + Beyond)
                    {
                        folder = Directory.CreateDirectory(Path.Combine(folder, "d")).FullName;
                    }

                    foreach (var name in Standing(referred, first).Split('\0', StringSplitOptions.RemoveEmptyEntries))
                    {
                        Directory.CreateDirectory(Path.Combine(folder, name));
                    }

                    var alike = Differing(referred.First, EvaluatedIn(folder, from, path, given).Values).Count == 0;
                    referred.ByFolder = !alike;
                    referred.AlikeTo = alike ? depth : referred.AlikeTo;
                    return alike;
                }
                finally
                {
                    Directory.Delete(made, recursive: true);
                }
            }

            // What the evaluation in the folder leaves otherwise than the one in the first folder does, null for what it leaves none of.
            IReadOnlyDictionary<Left, string?> ApartIn(string folder)
            {
                // One that reads nothing by the folder but which folders stand in it is one in all in which the same do.
                var of = referred.ByFolder == true ? folder : Standing(referred, folder);

                if (of == (referred.ByFolder == true ? first : Standing(referred, first)))
                {
                    return new Dictionary<Left, string?>();
                }

                if (!referred.Apart.TryGetValue(of, out var apart))
                {
                    var (values, _) = EvaluatedIn(folder, from, path, given);
                    referred.Apart[of] = apart = Differing(referred.First, values);
                }

                return apart;
            }

            string? In(IReadOnlyDictionary<Left, string?> apart, Left name) => apart.TryGetValue(name, out var value) ? value : referred.First.GetValueOrDefault(name);

            // The first that is the folder's own: a value that is another each time it is made - a time, a new id - is told by making the first folder's again, and known from then on.
            Left OfTheFolder(List<Left> apart)
            {
                if (apart.Exists(name => !referred.EachTime.Contains(name)))
                {
                    referred.EachTime.UnionWith(Differing(referred.First, EvaluatedIn(first, from, path, given).Values).Keys);
                }

                return apart.Find(name => !referred.EachTime.Contains(name));
            }

            static Dictionary<Left, string?> Differing(Dictionary<Left, string> one, Dictionary<Left, string> other)
                => one.Keys.Concat(other.Keys).Distinct().Where(name => one.GetValueOrDefault(name) != other.GetValueOrDefault(name)).ToDictionary(name => name, name => other.GetValueOrDefault(name));
        }

        /// <summary>
        /// The names of the folders in <paramref name="folder"/> by which MSBuild may read the project's files otherwise there, on every system but Windows: it takes a value with a <c>\</c> for a path, and writes each as
        /// <c>/</c>, where the value's first name is a folder's in the one it stands in (dotnet/msbuild main's <c>FileUtilities.MaybeAdjustFilePath</c>) - <c>obj\</c> is <c>obj/</c> once that folder is there. Those of its folders that a
        /// <c>\</c> follows in one of the project's files, or that a value of a property or of an item's metadata begins with, for such a value may be made of that one; and, where one of its own files, no workload's, writes a <c>\</c> after what it reads of an item
        /// (<see cref="OfAnItem"/>), what each metadata MSBuild gives an item itself may begin with (<see cref="BeginsOf"/>). None on Windows, which reads both alike.
        /// </summary>
        private string Standing(Referred referred, string folder)
        {
            if (OperatingSystem.IsWindows())
            {
                return string.Empty;
            }

            if (!referred.Standing.TryGetValue(folder, out var standing))
            {
                if (!_folders.TryGetValue(folder, out var names))
                {
                    _folders[folder] = names = [.. Directory.EnumerateDirectories(folder).Select(one => Path.GetFileName(one)).Order(StringComparer.Ordinal)];
                }

                referred.Begins ??= BeginsOf(referred.First!, referred.Files.Any(file => ReadOf(file) is { Own: true, Ships: false } own && own.Folders.Contains(OfAnItem)) ? referred.Files : null);
                referred.Standing[folder] = standing = string.Join('\0', names.Where(name => referred.Begins.Contains(name) || referred.Files.Any(file => ReadOf(file).Folders.Contains(name))));
            }

            return standing;
        }

        /// <summary>What <see cref="FoldersOf"/> says of a text that writes a <c>\</c> after a metadata's value or an item list's, as <c>%(RecursiveDir)\</c> or <c>@(Kept)\</c>: no folder is named so.</summary>
        private const string OfAnItem = "%(";

        /// <summary>What each value of a property, and of a metadata of an item or of its type, begins with in <paramref name="values"/> (<see cref="EvaluatedIn"/>), up to a separator; and, where <paramref name="files"/>, the project's and those it imports, are given,
        /// each metadata MSBuild gives an item itself: each part of the item's name (<c>RelativeDir</c>, <c>RecursiveDir</c>), the last without its ending (<c>Filename</c>) and that ending (<c>Extension</c>), and the same two of each file, which may be the one that names the
        /// item (<c>DefiningProjectName</c>, <c>DefiningProjectExtension</c>). The folder <c>Directory</c> begins with, the first of the project's own path, a property's value tells (<c>MSBuildProjectDirectoryNoRoot</c>); the others begin with a separator.</summary>
        private static HashSet<string> BeginsOf(Dictionary<Left, string> values, IReadOnlyList<string>? files)
        {
            var begins = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var (left, value) in values)
            {
                if (left.Kind is Kind.Property or Kind.Given or Kind.Metadata)
                {
                    foreach (var one in value.Split(';'))
                    {
                        var trimmed = one.Trim();
                        begins.Add(trimmed.IndexOfAny(['/', '\\']) is var end and > 0 ? trimmed[..end] : trimmed);
                    }
                }
                else if (left.Kind == Kind.Item && files is not null)
                {
                    // Where nothing writes a \ after what it reads of an item it counts for nothing, or each folder of a project's own would.
                    begins.UnionWith(value.Split('/', '\\'));
                    OfTheName(value);
                }
            }

            files?.ToList().ForEach(OfTheName);

            return begins;

            void OfTheName(string path)
            {
                var name = path[(path.LastIndexOfAny(['/', '\\']) + 1)..];
                begins.Add(Path.GetFileNameWithoutExtension(name));
                begins.Add(Path.GetExtension(name));
            }
        }

        /// <summary>
        /// Each name a <c>\</c> follows in <paramref name="text"/>: what stands before it back to a mark no first name of a path of MSBuild's holds; and <see cref="OfAnItem"/> where one follows a metadata's value or an item list's.
        /// </summary>
        private static HashSet<string> FoldersOf(string text)
        {
            var folders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var (begins, read) = (0, 0);

            for (var at = 0; at < text.Length; at++)
            {
                if (text[at] == '\\' && text[begins..at].Trim() is { Length: > 0 } name)
                {
                    folders.Add(name);
                }
                else if (text[at] == '\\' && at > 0 && text[at - 1] == ')' && text.LastIndexOf('(', at - 1, at - 1 - read) is var opens and > 0 && text[opens - 1] is '%' or '@')
                {
                    folders.Add(OfAnItem);
                }

                if (text[at] is '\\' or '/' or ';' or '\'' or '"' or '`' or '<' or '>' or '=' or '(' or ')' or ',' or '|' or '\r' or '\n')
                {
                    begins = at + 1;
                    read = text[at] == '\\' ? at : read;
                }
            }

            return folders;
        }

        /// <summary>How deep <paramref name="folder"/> is as a process that stands in it is told, past every link; after it the process stands in <paramref name="from"/> again.</summary>
        private static int DepthOf(string folder, string from)
        {
            Directory.SetCurrentDirectory(folder);

            try
            {
                return Directory.GetCurrentDirectory().Count(character => character == Path.DirectorySeparatorChar);
            }
            finally
            {
                Directory.SetCurrentDirectory(from);
            }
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
        /// and what each type gives its own, the imports, the targets it begins with and the tasks its files that are not the SDK's name, each by what it is (<see cref="Left"/>). After it the process stands in <paramref name="from"/> again, where the question does.
        /// </summary>
        private (Dictionary<Left, string> Values, IReadOnlyList<string> Files) EvaluatedIn(string folder, string from, string path, IDictionary<string, string> given)
        {
            Directory.SetCurrentDirectory(folder);
            _compared++;

            try
            {
                var evaluated = ProjectInstance.FromFile(path, new ProjectOptions { GlobalProperties = given, ProjectCollection = _projects });
                IReadOnlyList<string> files = [path, .. evaluated.ImportPaths];
                var values = new Dictionary<Left, string>
                {
                    [new(Kind.List, "imports")] = string.Join('\0', files),
                    [new(Kind.List, "initial targets")] = string.Join('\0', evaluated.InitialTargets),
                    [new(Kind.List, "default targets")] = string.Join('\0', evaluated.DefaultTargets),
                };

                foreach (var property in evaluated.Properties)
                {
                    values[new(Kind.Property, property.Name, property.Name)] = property.EvaluatedValue;
                }

                foreach (var (type, definition) in evaluated.ItemDefinitions)
                {
                    foreach (var one in definition.Metadata)
                    {
                        values[new(Kind.Given, one.Name, type)] = one.EvaluatedValue;
                    }
                }

                foreach (var type in evaluated.Items.GroupBy(item => item.ItemType, StringComparer.OrdinalIgnoreCase))
                {
                    // Each a value of its own, so one that is another each time hides none beside it.
                    var at = 0;

                    foreach (var item in type)
                    {
                        values[new(Kind.Item, type.Key, type.Key, ++at)] = item.EvaluatedInclude;

                        foreach (var one in item.Metadata)
                        {
                            values[new(Kind.Metadata, one.Name, type.Key, at)] = one.EvaluatedValue;
                        }
                    }
                }

                foreach (var task in files.Where(file => ReadOf(file).Own).SelectMany(file => ProjectRootElement.Open(file, _projects).UsingTasks))
                {
                    var name = evaluated.ExpandString(task.TaskName);
                    values[new(Kind.Task, $"'{name}' named in {task.Location.LocationString}", name[(name.LastIndexOf('.') + 1)..])] = evaluated.ExpandString($"{task.AssemblyFile}\0{task.AssemblyName}\0{task.Condition}");
                }

                return (values, files);
            }
            finally
            {
                Directory.SetCurrentDirectory(from);
            }
        }

        private Referred Referring(string path, IDictionary<string, string> given)
        {
            var evaluated = (path, Under(given));
            return _referred.TryGetValue(evaluated, out var referred) ? referred : _referred[evaluated] = new Referred();
        }

        private (bool Own, bool Ships, bool StartedFrom, bool Calls, bool Times, HashSet<string> Folders) ReadOf(string file)
        {
            if (!_files.TryGetValue(file, out var read))
            {
                var written = !file.StartsWith(sdk, StringComparison.OrdinalIgnoreCase);
                var ships = _shipped.Any(folder => file.StartsWith(folder, StringComparison.OrdinalIgnoreCase));
                var unfiled = _unfiled.GetValueOrDefault(file).Text;
                var text = unfiled ?? (written && File.Exists(file) ? File.ReadAllText(file) : string.Empty);
                var times = Times.Any(time => text.Contains(time, StringComparison.OrdinalIgnoreCase));

                // The time of an item's file, asked as the project is evaluated, is of what is at its path from the folder MSBuild stands in.
                // Those of the SDK's own files too: they are read whole for it, once.
                var folders = OperatingSystem.IsWindows() || (unfiled is null && !File.Exists(file)) ? [] : FoldersOf(written ? text : File.ReadAllText(file));
                _files[file] = read = (written, ships, text.Contains(StartedFrom, StringComparison.OrdinalIgnoreCase), times || (!ships && CSharpFunctions.ReadsByFolder(text)), times, folders);
            }

            return read;
        }

        /// <summary>
        /// Why the evaluation is not the one a run of its own would make: a file it is made of reads the folder MSBuild was started from (<see cref="StartedFrom"/>),
        /// this program's for every project. The SDK's own read it for what a command line gives a restore alone. Null where none does. Each file read once.
        /// </summary>
        private string? Moved(Project project) => own ? null : MovedOf(project.FullPath, project.GlobalProperties, () => project.Imports.Select(import => import.ImportedProject.FullPath));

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

    /// <summary>What a value an evaluation leaves is of.</summary>
    private enum Kind
    {
        /// <summary>Of nothing.</summary>
        None,

        /// <summary>A list of the project's own: its imports, or the targets it begins with.</summary>
        List,

        /// <summary>A property.</summary>
        Property,

        /// <summary>A metadata a type gives its items.</summary>
        Given,

        /// <summary>The name of an item.</summary>
        Item,

        /// <summary>A metadata of an item.</summary>
        Metadata,

        /// <summary>A task a file of the project's names.</summary>
        Task,
    }

    /// <summary>
    /// One value an evaluation leaves a build, by what it is of: <paramref name="Named"/> is the name a target reads it by, null where the build is of it whoever reads; <paramref name="At"/> the place of an item among
    /// those of its type, from 1. An item is a value of its own, and each of its metadata another.
    /// </summary>
    private readonly record struct Left(Kind Kind, string Name, string? Named = null, int At = 0)
    {
        /// <summary>What it is said as.</summary>
        public override string ToString() => Kind switch
        {
            Kind.List => $"list of {Name}",
            Kind.Property => $"property '{Name}'",
            Kind.Given => $"'{Name}' every '{Named}' item is given",
            Kind.Item => $"'{Name}' item {At}",
            Kind.Metadata => $"'{Name}' of '{Named}' item {At}",
            _ => $"task {Name}",
        };
    }

    /// <summary>What a session knows of the evaluation of a project another refers to, under one set of properties.</summary>
    private sealed class Referred
    {
        /// <summary>The folders MSBuild was handed its evaluation from, beside the one it evaluates in itself: the project's own, once it is asked itself.</summary>
        public HashSet<string> Stood { get; } = [];

        /// <summary>What its evaluation in the first folder left; null before it was made.</summary>
        public Dictionary<Left, string>? First { get; set; }

        /// <summary>What its evaluation in each folder left otherwise than <see cref="First"/>; in one of those that have the same folders, by their names (<see cref="Standing"/>), where nothing else is by the folder (<see cref="ByFolder"/>).</summary>
        public Dictionary<string, IReadOnlyDictionary<Left, string?>> Apart { get; } = [];

        /// <summary>Of each folder asked of, the names <see cref="Session.Standing"/> tells of it.</summary>
        public Dictionary<string, string> Standing { get; } = [];

        /// <summary>What a value of each of its properties begins with, up to a separator; null before it is asked for.</summary>
        public HashSet<string>? Begins { get; set; }

        /// <summary>What is another each time it is evaluated, wherever.</summary>
        public HashSet<Left> EachTime { get; } = [];

        /// <summary>Its targets by their names, once asked for.</summary>
        public ILookup<string, ProjectTargetElement>? Targets { get; set; }

        /// <summary>Those of its targets run whose words <see cref="Read"/> holds.</summary>
        public HashSet<string> Ran { get; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Every word of what its builds read once it was evaluated.</summary>
        public HashSet<string> Read { get; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>The files it is made of.</summary>
        public IReadOnlyList<string> Files { get; set; } = [];

        /// <summary>How deep a folder may be for it to be alike in it as in every other no deeper with the same folders (<see cref="Standing"/>); -1 where that is not known.</summary>
        public int AlikeTo { get; set; } = -1;

        /// <summary>Whether it may be another by the folder, so that each folder's own is compared: a file of its own reads by it, or it was another in a folder made to tell; null before it is known.</summary>
        public bool? ByFolder { get; set; }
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
