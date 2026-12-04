using System.Globalization;
using System.Text.Json.Serialization;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Repository;

namespace DssHarness.Core.Codebase;

/// <summary>
/// What an implementation of <see cref="ICodeGraphExtractor"/> makes of one file: language-neutral, the model of the graph
/// and nothing of any language - its declarations, the scopes they are put in, what the file imports, what an address
/// means, the references it makes by name, unresolved, the strings and the paths its code holds and what a project takes
/// in, and the marks of its declarations - a prototype, a test and what a runner lists it by, a part of a declaration
/// another file holds the rest of - of generated code and of what it cannot bind, which the core reads without knowing
/// why they were set.
/// </summary>
/// <remarks>
/// The linker resolves every reference by the same steps for every language - the qualifier's scope, the enclosing
/// scopes from the inside out, the imports in order, the repository by name and arity where the file's names are not bound
/// within it (<see cref="BoundWithin"/>), the type of a name's whole qualified name alone where the file writes them whole
/// (<see cref="WrittenWhole"/>), and a declaration of the kind a reference names alone where the file keeps its names' kinds
/// apart (<see cref="KindsApart"/>) (<see cref="CodeGraphLinker"/>) - so a language says in its extract what its scopes,
/// imports and names are, and never adds a rule to the linker.
/// <para>
/// Its record (<see cref="FileExtractJson"/>) writes each node's names against its parent's and every node a field names
/// by its place, so what is kept of a file nested any depth grows with the file, never with the square of its depth; and
/// each text and each list of texts once, a text or a list met again as its place (<see cref="StoredTexts"/>), so what is
/// kept never grows with what the file repeats either; read back, it is the extract written, each name and each text held once.
/// </para>
/// </remarks>
/// <param name="Nodes">Its declarations; the file's own node is the core's, and is not among them.</param>
[JsonConverter(typeof(FileExtractJson))]
public sealed record FileExtract(IReadOnlyList<ExtractNode> Nodes)
{
    /// <summary>An extract that holds nothing: what the fallback gives every file it lists, whose declarations nothing reads.</summary>
    public static FileExtract Empty { get; } = new([]);

    /// <summary>The named containers its declarations are put in, each by its qualified name.</summary>
    public IReadOnlyList<ExtractScope> Scopes { get; init; } = [];

    /// <summary>What the file makes visible, in the order it imports it: the order the linker looks in.</summary>
    public IReadOnlyList<ExtractImport> Imports { get; init; } = [];

    /// <summary>What an address prefix means, for every file's imports by address: declared by a project file's implementation.</summary>
    public IReadOnlyList<ExtractAddressRoot> AddressRoots { get; init; } = [];

    /// <summary>Every reference the file makes, by name, for the linker to resolve.</summary>
    public IReadOnlyList<ExtractReference> References { get; init; } = [];

    /// <summary>
    /// The scope the path of the file's directory gave what it declares, where the file declares none of its own and its
    /// language puts it in the one a directory above it names for every file under it (<see cref="ExtractImport.Namespace"/>)
    /// - a Blazor component with no <c>@namespace</c>, which Razor compiles into the nearest <c>_Imports.razor</c>'s, each
    /// directory past that one's a name after it. Its names as the dots part them, one a directory, each from the tree's
    /// root; empty for a file at the root. The linker reads every name that scope begins - the scope, what is declared in it
    /// and the scopes it is in - in the one that directory gives instead, its ids kept; where no directory above names one,
    /// as it is. <see langword="null"/> where the file's scopes are its own.
    /// </summary>
    public string? FolderScope { get; init; }

    /// <summary>
    /// Why the file is generated code, where the implementation knows a generator wrote it; <see langword="null"/> where
    /// it is not. Its declarations are then kept, its file's entry naming why it is generated, or left out under
    /// <c>codebaseGraph.generated: exclude</c>.
    /// </summary>
    public string? Generated { get; init; }

    /// <summary>
    /// Each place the implementation saw something it cannot bind - a call a macro writes, a member named by a string, the
    /// point a file stops parsing, past which nothing is read - with why.
    /// </summary>
    public IReadOnlyList<ExtractDynamic> Dynamic { get; init; } = [];

    /// <summary>
    /// The string literals the file holds, each value once however many times the file writes it, with every place it is
    /// written - its line and the node whose code holds it: the values the data of the code is written in - what the
    /// keys' join reads, a literal naming a configuration key - interpolated and template strings giving their constant
    /// parts. Every one that holds a character is kept, however many the file holds and however short, the values in the
    /// order the file first writes each; <see langword="null"/> where the file holds none.
    /// </summary>
    public IReadOnlyList<ExtractLiteral>? Literals { get; init; }

    /// <summary>
    /// The paths the file's code makes rather than writes as one string - joined by its language's path calls and its
    /// operators, begun at the file's own folder, a folder it lists, a pattern it looks for - each as far as the code
    /// says it: what the files' join reads beside the literals (<see cref="CodeFileJoin"/>). One whose names are all
    /// values the implementation does not see is not among them. <see langword="null"/> where the code makes none.
    /// </summary>
    public IReadOnlyList<ExtractPath>? Paths { get; init; }

    /// <summary>
    /// What a project file says the project takes in - what it embeds, copies, packs or takes from elsewhere - in its
    /// order: of those that embed a file the last says by what name, and of those that copy it the last says where.
    /// <see langword="null"/> where it says none.
    /// </summary>
    public IReadOnlyList<ExtractItem>? Items { get; init; }

    /// <summary>
    /// The programs a project file says its project builds to run them, rather than to call their code - each by its
    /// project, with the key of its own a path to what that builds is given under, where it says one - in its order.
    /// <see langword="null"/> where it says none.
    /// </summary>
    public IReadOnlyList<ExtractRun>? Runs { get; init; }

    /// <summary>
    /// The targets a project file says its project builds where it is built with none named - what a task of another
    /// project that names no target builds of it (<see cref="ExtractRun.ByDefault"/>) - where they give no path of what it
    /// builds, as its implementation reads them: those its <c>DefaultTargets</c> names, or its first target where it imports
    /// nothing; none where that is not to be told here - a value MSBuild computes, an import's. <see langword="null"/> where
    /// what it builds by default gives its path - an SDK's targets where it names none, or targets of its own that do - and
    /// for every file that is no project.
    /// </summary>
    public IReadOnlyList<string>? DefaultTargets { get; init; }

    /// <summary>
    /// The language of the file's code, where the fallback knows by its name that it is code no implementation reads: what
    /// is in it, its tests among it, is nothing the graph can say. <see langword="null"/> for every other file.
    /// </summary>
    public string? Unread { get; init; }

    /// <summary>
    /// The names an import of the file that takes what it publishes alone makes visible (<see cref="ExtractImport.Published"/>):
    /// what the file publishes to such an import - a Python module's <c>__all__</c> where it is a list or a tuple of string
    /// literals, else every name bound at its top that is not written with a leading underscore, as the implementation says - and,
    /// where <see cref="PublishesTaken"/>, what its own such imports take besides. <see langword="null"/> where nothing of the
    /// file's language imports it so.
    /// </summary>
    public IReadOnlyList<string>? Published { get; init; }

    /// <summary>
    /// Whether what the file publishes holds, besides <see cref="Published"/>, every name each of its own imports that takes a
    /// file's published names takes (<see cref="ExtractImport.Published"/>), those files' own taken in turn: a Python module with
    /// no literal <c>__all__</c>, whose <c>from m import *</c> binds names that are its own, so a <c>*</c> import of it binds them
    /// too. The linker walks such imports with every file visited once, so imports that come round end.
    /// </summary>
    public bool PublishesTaken { get; init; }

    /// <summary>
    /// The directories a project file says its language's layout looks a bare name up in, each relative to the file's own
    /// directory with forward separators - a Python project's <c>package-dir</c> or <c>where</c> - besides the ones the tree
    /// itself shows, the directory each outermost unit of the layout stands in (<see cref="FolderUnit"/>,
    /// <see cref="CodeImportForms.Rooted"/>). <see langword="null"/> where it names none.
    /// </summary>
    public IReadOnlyList<string>? LayoutRoots { get; init; }

    /// <summary>
    /// The directories, each relative to the file's own directory with forward separators, a test runner's configuration
    /// gives as the root it names what it loads from - every one it gives the reader reads, each once - which a configuration
    /// that merges this one in names its own loads from (<see cref="ExtractImport.RootFrom"/>). <see langword="null"/> where it
    /// gives none the reader reads; one it gives a value the reader does not read is marked, a doubt of its projects' tests.
    /// </summary>
    public IReadOnlyList<string>? RunnerRoots { get; init; }

    /// <summary>
    /// Whether a name the file's code reads that none of its scopes declares and none of its imports makes visible is bound by
    /// nothing: the linker then does not look for it among the repository's declarations, as a Python module's name is bound by
    /// its module's own names and its imports or not at all - nor, where a qualifier names a type or a scope, for the type or
    /// scope whose whole qualified name it is or whose name ends with it. False where a name bound by neither may still be one
    /// any file declares.
    /// </summary>
    public bool BoundWithin { get; init; }

    /// <summary>
    /// Whether the file's language keeps the kinds of its names apart - a function's, a value's, a type's each its own, as PHP keeps
    /// its functions, its constants and its classes: a call it makes then reaches a member that takes arguments alone, a use a value
    /// alone - a constant, a property, an enum's case - and neither a type, which a <c>new</c> (<see cref="CodeEdgeKinds.Instantiates"/>)
    /// and a type's place (<see cref="CodeEdgeKinds.References"/>) name; nor is a <c>new</c> of it ever a constructor function's.
    /// False where one name may stand for any of them, as a C# or a JavaScript name may.
    /// </summary>
    public bool KindsApart { get; init; }

    /// <summary>
    /// Whether every type or scope name the file writes - a qualifier's (<see cref="CodeQualifierKinds.Type"/>), a value's type
    /// (<see cref="ExtractNode.ValueType"/>) - is written whole, as its language resolved it: the linker then finds the type or scope
    /// whose whole qualified name it is, and no other - never one the scopes its code is in declare by that name, one an import makes
    /// visible, the repository's of its last name, nor one whose name ends with it - as PHP's reader writes every class name out by
    /// the file's <c>use</c> declarations and its namespace. False where a name may be written from where the code stands.
    /// </summary>
    public bool WrittenWhole { get; init; }

    /// <summary>
    /// Whether the file is the one that says its directory is one unit of its language's layout - a Python package's
    /// <c>__init__.py</c>, whatever it holds, an empty one among them. An import marked <see cref="ExtractImport.Layout"/> is passed
    /// over where it names a place in a unit around its file, so a bare name is looked for from the first directory above the units
    /// the file is in, as a Python import is from above the file's package; and the directory an outermost unit stands in - one
    /// whose own directory is no unit - is a root of the layout (<see cref="CodeImportForms.Rooted"/>), as <c>src/</c> is of the
    /// packages in it.
    /// </summary>
    public bool FolderUnit { get; init; }

    /// <summary>
    /// Whether every test below the file's directory runs with what the file says, though no test names it and it is no project:
    /// a test runner's configuration the runner finds by where the tests are - pytest's own, whose directory is the root pytest
    /// runs the tests under it from. A change of the file's text, or of a file it loads, is then a change of each test below its
    /// directory, whatever project holds them, or none.
    /// </summary>
    public bool TestsBelow { get; init; }

    /// <summary>
    /// The settings the file gives the reading of every file below its directory, as a tool's configuration does - pytest's,
    /// which says what names it collects tests by - where it is such a configuration: a file of an implementation that takes
    /// their kind (<see cref="ICodeGraphExtractor.Takes"/>) below it is read with them, beside those of every other
    /// configuration above it a run may take (<see cref="CodeGraphSettings"/>). <see langword="null"/> where it gives none.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ExtractSettings? Gives { get; init; }

    /// <summary>
    /// What is wrong with this extract of a file of <paramref name="lineCount"/> lines made by
    /// <paramref name="language"/>; <see langword="null"/> where nothing is. The shape alone: a node's digest is checked
    /// against the file's lines where the lines are at hand.
    /// </summary>
    /// <param name="language">The implementation that made it, whose name prefixes every id.</param>
    /// <param name="lineCount">How many lines the file has (<see cref="CodeFileText.Lines"/>).</param>
    public string? Problem(string language, int lineCount)
    {
        var ids = new Dictionary<QualifiedName, ExtractNode>();

        foreach (var node in Nodes ?? [])
        {
            Work.Step();

            if (node is null)
            {
                return "it holds a node that is null";
            }

            if (node.Problem(language, lineCount) is { } wrong)
            {
                return $"its node '{node.Id}': {wrong}";
            }

            if (!ids.TryAdd(node.Id, node))
            {
                return $"two of its nodes are '{node.Id}': a node's id is unique in its extract";
            }
        }

        foreach (var node in Nodes ?? [])
        {
            Work.Step();

            if (node.Parent is { } parent)
            {
                if (!ids.TryGetValue(parent, out var holder))
                {
                    return $"its node '{node.Id}' is declared inside '{parent}', which it holds no node of";
                }

                if (holder.Start > node.Start || holder.End < node.End)
                {
                    return $"its node '{node.Id}' (lines {Lines(node)}) is declared inside '{parent}' (lines {Lines(holder)}), whose lines do not hold it";
                }

                // A member is a test by its type where the type that holds it is: one held by anything else never is.
                if (node is { TestByType: true, Kind: CodeNodeKinds.Member } && holder.Kind != CodeNodeKinds.Type)
                {
                    return $"its node '{node.Id}' is a test by its type, and '{parent}', which holds it, is no type";
                }

                if (node is { Listed.ByType: true } && holder.Kind != CodeNodeKinds.Type)
                {
                    return $"its node '{node.Id}' is a test only a test type runs, and '{parent}', which holds it, is no type";
                }
            }
        }

        // Two nodes of one span may each say the other holds it, and one may name itself: what holds what is a tree, which
        // whatever walks it up - the type a reference is made in - ends at its root. A node found to end there is never
        // walked up again, so the whole tree is walked once, however deep it nests.
        var rooted = new HashSet<QualifiedName>();

        foreach (var node in Nodes ?? [])
        {
            var seen = new List<QualifiedName> { node.Id };
            var walked = new HashSet<QualifiedName> { node.Id };

            for (var parent = node.Parent; parent is not null && !rooted.Contains(parent); parent = ids[parent].Parent)
            {
                Work.Step();

                if (!walked.Add(parent))
                {
                    return $"its node '{node.Id}' is declared inside itself, through '{parent}'";
                }

                seen.Add(parent);
            }

            rooted.UnionWith(seen);
        }

        if (SuffixProblem(ids) is { } suffixed)
        {
            return suffixed;
        }

        var scopes = new HashSet<QualifiedName>();

        foreach (var scope in Scopes ?? [])
        {
            if (scope is null || scope.Name.WhitespaceOnly())
            {
                return "it holds a scope with no name";
            }

            if (!scopes.Add(scope.Name))
            {
                return $"it declares the scope '{scope.Name}' twice";
            }
        }

        // The keys it declares outside every scope, which a program its project runs may be given under: read once, however
        // many programs it runs.
        var keys = (Nodes ?? []).Where(node => node.SubKind == CodeSubKinds.Key && node.Scope is null).Select(node => node.Name).ToHashSet(StringComparer.Ordinal);

        return (Imports ?? []).Select(import => import?.Problem(lineCount) is { } wrong ? $"an import of '{import.Target}': {wrong}" : import is null ? "it holds an import that is null" : null).FirstOrDefault(found => found is not null)
            ?? (Imports ?? []).Select((import, at) => import.Fallback && (at == 0 || Imports![at - 1].Form == CodeImportForms.Scope)
                ? $"its import of '{import.Target}' stands in for the import before it, and no import of a file is before it" : null).FirstOrDefault(found => found is not null)
            ?? (AddressRoots ?? []).Select(root => root is null || string.IsNullOrWhiteSpace(root.Prefix) || string.IsNullOrWhiteSpace(root.Directory) ? "it holds an address root with no prefix or no directory" : null).FirstOrDefault(found => found is not null)
            ?? (References ?? []).Select(reference => reference is null ? "it holds a reference that is null"
                : !ids.ContainsKey(reference.From) ? $"a reference to '{reference.Name}' is made from '{reference.From}', which it holds no node of"
                : reference.Problem(lineCount) is { } wrong ? $"a reference to '{reference.Name}': {wrong}"
                : reference.Qualifier is { Kind: CodeQualifierKinds.Own, Name: { } own } && !ids.ContainsKey(own) ? $"a reference to '{reference.Name}' names the node '{own}' of its own file, which it holds no node of"
                : null).FirstOrDefault(found => found is not null)
            ?? (FolderScope is { Length: > 0 } folder && folder.Split('.').Any(string.IsNullOrWhiteSpace) ? $"the scope its directory gives it, '{folder}', holds a name that is empty" : null)
            ?? (Published is { } published && published.Any(string.IsNullOrWhiteSpace) ? "a name it publishes is empty" : null)
            ?? (PublishesTaken && Published is null ? "it publishes what its imports take, and publishes nothing of its own: only a file it publishes names of does" : null)
            ?? (LayoutRoots is { } layoutRoots && (layoutRoots.Count == 0 || layoutRoots.Any(string.IsNullOrWhiteSpace)) ? "a root of its layout it names is empty, or it names none" : null)
            ?? (RunnerRoots is { } runnerRoots && (runnerRoots.Count == 0 || runnerRoots.Any(root => string.IsNullOrWhiteSpace(root) || root != CodeGraphIds.Clean(root)) || runnerRoots.Distinct(StringComparer.Ordinal).Count() < runnerRoots.Count)
                ? "a root a runner names what it loads from that it gives is empty or not cleaned, or given twice, or it gives none" : null)
            ?? (Generated is { } generated && string.IsNullOrWhiteSpace(generated) ? "it says it is generated and not why" : null)
            ?? Gives?.Problem()
            ?? (Dynamic ?? []).Select(dynamic => dynamic is null || string.IsNullOrWhiteSpace(dynamic.Why) ? "it marks a line dynamic and not why"
                : dynamic.Kind is null ? $"it marks line {dynamic.Line.ToString(CultureInfo.InvariantCulture)} dynamic and names no kind of what it saw"
                : string.IsNullOrWhiteSpace(dynamic.Kind) ? $"it marks line {dynamic.Line.ToString(CultureInfo.InvariantCulture)} dynamic with a kind that is empty"
                : !Within(dynamic.Line, lineCount) ? $"it marks line {dynamic.Line.ToString(CultureInfo.InvariantCulture)} dynamic, outside its {lineCount.ToString(CultureInfo.InvariantCulture)} lines"
                : dynamic.Folder is not null && !dynamic.ProjectWide ? $"it marks line {dynamic.Line.ToString(CultureInfo.InvariantCulture)} with the tests of a folder, and not as what may load or run any file of its projects"
                : null).FirstOrDefault(found => found is not null)
            ?? LinkProblem()
            ?? LiteralProblem(ids, lineCount)
            ?? (Paths is { Count: 0 } ? "it lists no path its code makes: where there is none, the list is absent" : null)
            ?? (Paths ?? []).Select(path => path is null ? "it holds a path that is null"
                : path.Problem(lineCount) is { } wrong ? $"the path '{path.Names}' its code makes: {wrong}"
                : path.Node is { } holder && !ids.ContainsKey(holder) ? $"the path '{path.Names}' its code makes is made by '{holder}', which it holds no node of"
                : null).FirstOrDefault(found => found is not null)
            ?? (Items is { Count: 0 } ? "it lists nothing its project takes in: where there is nothing, the list is absent" : null)
            ?? (Items ?? []).Select(item => item is null ? "it holds an item that is null"
                : item.Problem(lineCount) is { } wrong ? $"what its project takes in on line {item.Line.ToString(CultureInfo.InvariantCulture)}: {wrong}"
                : null).FirstOrDefault(found => found is not null)
            ?? (Runs is { Count: 0 } ? "it lists no program its project runs: where there is none, the list is absent" : null)
            ?? (Runs ?? []).Select(run => run is null ? "it holds a program it runs that is null"
                : run.Problem(lineCount) is { } wrong ? $"the program its project runs on line {run.Line.ToString(CultureInfo.InvariantCulture)}: {wrong}"
                : run.Key is { } key && !keys.Contains(key) ?$"the program its project runs on line {run.Line.ToString(CultureInfo.InvariantCulture)} is given under the key '{key}', which is none of the keys it declares outside a scope"
                : null).FirstOrDefault(found => found is not null)
            ?? ((DefaultTargets ?? []).Any(string.IsNullOrWhiteSpace) ? "a target its project builds by default is empty" : null)
            ?? (Unread is { } unread && string.IsNullOrWhiteSpace(unread) ? "it says its code is in a language nothing reads and not which" : null)
            ?? (TagsOfTests().Any(tag => string.IsNullOrEmpty(tag.Name)) ? "a tag a test of it carries is empty" : null)
            ?? (Texts().FirstOrDefault(text => !IsWhole(text)) is { } cut ? $"it holds text that is no whole UTF-16, a surrogate cut from its pair: '{cut}'" : null);
    }

    /// <summary>
    /// The names <paramref name="qualifier"/>, the qualifier of one of this extract's references, writes, joined by dots:
    /// its own name, or - where it is a chain written as links (<see cref="ExtractQualifier.Link"/>) - the names of each
    /// link's qualifier and the link's own name, from the chain's first to its last, its links followed back from the last
    /// on a loop of their own; <see langword="null"/> where it writes none. The one reading of a chain's names.
    /// </summary>
    /// <param name="qualifier">A qualifier of one of <see cref="References"/>, or none.</param>
    public string? Written(ExtractQualifier? qualifier)
    {
        if (qualifier?.Link is not { } link)
        {
            return qualifier?.Name?.ToString();
        }

        var names = new List<string>();
        var references = References ?? [];

        // Each link's name, last first. Every link names a reference made before its own, so the walk ends; one that does
        // not - which Problem refuses - ends it there.
        for (var at = link; at >= 0 && at < references.Count;)
        {
            names.Add(references[at].Name);

            if (references[at].Qualifier is { Link: { } next } && next < at)
            {
                at = next;
                continue;
            }

            if (references[at].Qualifier is { Link: null, Name: { } first })
            {
                names.Add(first.ToString());
            }

            break;
        }

        names.Reverse();
        return string.Join('.', names);
    }

    /// <summary>
    /// What is wrong with the chains its references write as links (<see cref="ExtractQualifier.Link"/>); none where
    /// nothing is. A link names a reference made before its own, so following links always ends; a linked qualifier is a
    /// chain's - of a value, a name or a type - and names nothing itself; and the reference it links writes names of its own or
    /// links on, so the chain's names are read whole.
    /// </summary>
    private string? LinkProblem()
    {
        var references = References ?? [];

        for (var at = 0; at < references.Count; at++)
        {
            if (references[at]?.Qualifier is not { Link: { } link } qualifier)
            {
                continue;
            }

            var named = $"a reference to '{references[at].Name}'";

            if (link < 0 || link >= at)
            {
                return $"{named} links its qualifier to reference {link.ToString(CultureInfo.InvariantCulture)}, which is not one made before it";
            }

            if (qualifier.Kind is not (CodeQualifierKinds.Value or CodeQualifierKinds.Named or CodeQualifierKinds.Type))
            {
                return $"{named} links its qualifier of kind '{qualifier.Kind}', and only a chain of a value, of a name or of a type is written as links";
            }

            if (qualifier.Name is not null)
            {
                return $"{named} links its qualifier and names '{qualifier.Name}' too: a linked chain's names are its links'";
            }

            if (references[link]?.Qualifier is not { WritesNames: true })
            {
                return $"{named} links its qualifier to the reference to '{references[link]?.Name}', whose qualifier writes no name";
            }
        }

        return null;
    }

    /// <summary>What is wrong with the literals it holds: each value once, holding a character, each place on one of its lines and in one of its nodes.</summary>
    private string? LiteralProblem(Dictionary<QualifiedName, ExtractNode> ids, int lineCount)
    {
        var values = new HashSet<string>(StringComparer.Ordinal);

        foreach (var literal in Literals ?? [])
        {
            if (literal is null)
            {
                return "it holds a literal that is null";
            }

            if (string.IsNullOrEmpty(literal.Value))
            {
                return "it holds a literal of no value, and only a literal that holds a character is kept";
            }

            if (!values.Add(literal.Value))
            {
                return $"it holds the literal '{literal.Value}' twice: a value is kept once, with every place it is written";
            }

            if (literal.Places is not { Count: > 0 } places)
            {
                return $"its literal '{literal.Value}' is written nowhere";
            }

            foreach (var place in places)
            {
                if (place is null)
                {
                    return $"its literal '{literal.Value}' holds a place that is null";
                }

                if (!Within(place.Line, lineCount))
                {
                    return $"its literal '{literal.Value}' is on line {place.Line.ToString(CultureInfo.InvariantCulture)}, outside its {lineCount.ToString(CultureInfo.InvariantCulture)} lines";
                }

                if (place.Node is { } node && !ids.ContainsKey(node))
                {
                    return $"its literal '{literal.Value}' is held by '{node}', which it holds no node of";
                }
            }
        }

        return null;
    }

    /// <summary>
    /// This extract with every node's digest set from <paramref name="text"/>, the file's text it was made from: what the
    /// core does once an implementation has answered, and nothing else does - a digest an implementation set is never
    /// kept. Each is read from the text by position (<see cref="CodeGraphIds.Digest(CodeText, int, int)"/>), so a node over
    /// a whole file of any size is digested without its lines made strings. A node whose lines are not the file's is left
    /// without one, for <see cref="Problem"/> to refuse.
    /// </summary>
    /// <param name="text">The file's text.</param>
    public FileExtract WithDigests(CodeText text)
    {
        ArgumentNullException.ThrowIfNull(text);

        var count = text.LineIndex.Count;

        return this with
        {
            Nodes = [.. (Nodes ?? []).Select(node => node is null ? node! : node with
            {
                Digest = node.Start >= 1 && node.End >= node.Start && node.End <= count ? CodeGraphIds.Digest(text, node.Start, node.End) : null,
            })],
        };
    }

    /// <summary>
    /// This extract with every field that names a line given the line <paramref name="line"/> gives - each node's first
    /// and last lines and the line its body begins on, and the line of each import, reference, dynamic mark, literal,
    /// path its code makes, thing its project takes in and program it runs -
    /// the one way an extract's lines are moved: where a markup file's reader gives embedded code a text of its own whose
    /// lines are not the host's, each written where its pieces need, and says on which of the host's lines each stands.
    /// </summary>
    /// <param name="line">The line each line is given.</param>
    internal FileExtract Relined(Func<int, int> line)
    {
        ArgumentNullException.ThrowIfNull(line);
        return this with
        {
            Nodes = [.. Nodes.Select(node => node with { Start = line(node.Start), End = line(node.End), BodyStart = node.BodyStart is { } body ? line(body) : null })],
            Imports = [.. Imports.Select(import => import with { Line = line(import.Line) })],
            References = [.. References.Select(reference => reference with { Line = line(reference.Line) })],
            Dynamic = [.. Dynamic.Select(dynamic => dynamic with { Line = line(dynamic.Line) })],
            Literals = Literals is null ? null : [.. Literals.Select(literal => literal with { Places = [.. literal.Places.Select(place => place with { Line = line(place.Line) })] })],
            Paths = Paths is null ? null : [.. Paths.Select(path => path with { Line = line(path.Line) })],
            Items = Items is null ? null : [.. Items.Select(item => item with { Line = line(item.Line) })],
            Runs = Runs is null ? null : [.. Runs.Select(run => run with { Line = line(run.Line) })],
        };
    }

    /// <summary>
    /// This extract with every field that names one of its nodes given the id <paramref name="renamed"/> gives - each
    /// node's id, the id of the node it is declared inside and of each node its name is written onto
    /// (<see cref="ExtractNode.SuffixOf"/>), the node each reference is made from and the node of its own file it names
    /// (<see cref="CodeQualifierKinds.Own"/>), and the node each literal and each path its code makes is held by - so no field is left naming a node by
    /// an id the extract no longer gives it: the one way an
    /// extract's ids are moved, where a reader gives each node its id once the file is read, where a markup file's reader
    /// tells apart the ids of the code it embeds, and where one node is folded into another.
    /// </summary>
    /// <param name="renamed">The id each id is given: itself, where it is kept.</param>
    internal FileExtract Renamed(Func<QualifiedName, QualifiedName> renamed)
    {
        ArgumentNullException.ThrowIfNull(renamed);

        return this with
        {
            Nodes = [.. Nodes.Select(node => node with
            {
                Id = renamed(node.Id),
                Parent = node.Parent is { } parent ? renamed(parent) : null,
                SuffixOf = node.SuffixOf is { } onto ? [.. onto.Select(renamed)] : null,
            })],
            References = [.. References.Select(reference => reference with
            {
                From = renamed(reference.From),
                Qualifier = reference.Qualifier is { Kind: CodeQualifierKinds.Own, Name: { } own } named ? named with { Name = renamed(own) } : reference.Qualifier,
            })],
            Literals = Literals is null ? null : [.. Literals.Select(literal => literal with { Places = [.. literal.Places.Select(place => place.Node is { } node ? place with { Node = renamed(node) } : place)] })],
            Paths = Paths is null ? null : [.. Paths.Select(path => path.Node is { } node ? path with { Node = renamed(node) } : path)],
        };
    }

    /// <summary>Whether <paramref name="line"/> is one of a file's <paramref name="lineCount"/> lines.</summary>
    internal static bool Within(int line, int lineCount) => line >= 1 && line <= lineCount;

    /// <summary>
    /// The line of a file of <paramref name="lineCount"/> lines nearest <paramref name="line"/>: what a reader's position
    /// before the file's first line or past its last is said as, so every line an extract names is the file's.
    /// </summary>
    /// <param name="line">A line a reader names, from 1.</param>
    /// <param name="lineCount">The file's lines.</param>
    public static int LineWithin(int line, int lineCount) => Math.Clamp(line, 1, Math.Max(lineCount, 1));

    /// <summary>
    /// Whether <paramref name="text"/> is whole UTF-16 - no surrogate apart from its pair - as a record is written in and
    /// read back: a cut that splits a pair is no text a store holds.
    /// </summary>
    internal static bool IsWhole(string text) => Apart(text, 0) < 0;

    /// <summary>The index of the first surrogate apart from its pair in <paramref name="text"/> from <paramref name="from"/> on; -1 where none is.</summary>
    internal static int Apart(string text, int from)
    {
        for (var at = from; at < text.Length; at++)
        {
            if (char.IsHighSurrogate(text[at]) && at + 1 < text.Length && char.IsLowSurrogate(text[at + 1]))
            {
                at++;
            }
            else if (char.IsSurrogate(text[at]))
            {
                return at;
            }
        }

        return -1;
    }

    /// <summary>
    /// What is wrong with the nodes whose names are written onto others' (<see cref="ExtractNode.SuffixOf"/>): each must
    /// name nodes of <paramref name="ids"/>, and none its own names in turn - what they stand for is read back to names of
    /// their own, which a node written onto itself never reaches. Each node is walked once, from the first that names it.
    /// </summary>
    private static string? SuffixProblem(Dictionary<QualifiedName, ExtractNode> ids)
    {
        // 1 while a node's own are being walked, 2 once they are done.
        var walked = new Dictionary<QualifiedName, int>();

        foreach (var start in ids.Values.Where(node => node.SuffixOf is not null))
        {
            if (walked.ContainsKey(start.Id))
            {
                continue;
            }

            var path = new Stack<(ExtractNode Node, int Next)>();
            path.Push((start, 0));
            walked[start.Id] = 1;

            while (path.TryPop(out var at))
            {
                var onto = at.Node.SuffixOf ?? [];

                if (at.Next == onto.Count)
                {
                    walked[at.Node.Id] = 2;
                    continue;
                }

                path.Push(at with { Next = at.Next + 1 });
                var id = onto[at.Next];

                if (!ids.TryGetValue(id, out var under))
                {
                    return $"its node '{at.Node.Id}' stands for names written onto '{id}', which it holds no node of";
                }

                switch (walked.GetValueOrDefault(id))
                {
                    case 1:
                        return $"its node '{at.Node.Id}' stands for names written onto its own, through '{id}'";

                    case 0:
                        walked[id] = 1;
                        path.Push((under, 0));
                        break;
                }
            }
        }

        return null;
    }

    /// <summary>The texts of <paramref name="node"/>'s header as a store writes them: its type and its own part where it is held so (<see cref="ExtractNode.Signed"/>), else the whole header.</summary>
    private static IEnumerable<string> HeaderOf(ExtractNode node)
        => node.Signed is { Head: { } shared } ? [shared, node.Signed.Own] : [node.Signature];

    /// <summary>
    /// Every text the extract holds, each of which a store writes. A header held in parts (<see cref="ExtractNode.Signed"/>)
    /// is its type and its own part, as a store writes them, and is not joined.
    /// </summary>
    private IEnumerable<string> Texts()
        => (Nodes ?? []).SelectMany(node => (string?[])[node.Id.ToString(), node.Kind, node.Name, node.Qualified.ToString(), .. HeaderOf(node), node.SubKind, node.Scope?.ToString(), node.Parent?.ToString(), node.Summary, node.ValueType, node.Extends, node.SeenIn?.ToString(), .. node.Modifiers ?? [], .. node.Exports ?? [], .. (node.SuffixOf ?? []).Select(id => id.ToString()), .. node.Selectors ?? [], .. node.Templates ?? []])
            .Concat((Scopes ?? []).SelectMany(scope => (string?[])[scope.Name.ToString(), scope.Parent?.ToString()]))
            .Concat((Imports ?? []).SelectMany(import => (string?[])[import.Form, import.Target, import.From, import.Under, import.RootFrom, import.Prefix, import.Serves, .. import.Show ?? [], .. import.Hide ?? []]))
            .Concat((AddressRoots ?? []).SelectMany(root => (string?[])[root.Prefix, root.Directory]))
            .Concat(Published ?? [])
            .Concat(LayoutRoots ?? [])
            .Concat(RunnerRoots ?? [])
            .Concat((References ?? []).SelectMany(reference => (string?[])[reference.From.ToString(), reference.Kind, reference.Name, reference.Qualifier?.Kind, reference.Qualifier?.Name?.ToString()]))
            .Concat((Dynamic ?? []).SelectMany(dynamic => (string?[])[dynamic.Why, dynamic.Kind, dynamic.Folder]))
            .Concat((Literals ?? []).SelectMany(literal => (string?[])[literal.Value, .. (literal.Places ?? []).Select(place => place?.Node?.ToString())]))
            .Concat((Nodes ?? []).SelectMany(node => node.Listed is { } listed ? (string?[])[.. listed.Frameworks, listed.Name, listed.Title] : []))
            .Concat(GroupsOfTests().Select(group => group.Name))
            .Concat(TagsOfTests().Select(tag => tag.Name))
            .Concat((Paths ?? []).SelectMany(path => (string?[])[path.Names, path.Within, path.Node?.ToString()]))
            .Concat((Items ?? []).SelectMany(item => (string?[])[.. item.Files, .. item.Except ?? [], item.Seen, item.Embedded]))
            .Concat((Runs ?? []).SelectMany(run => (string?[])[run.Project, run.Key]))
            .Concat(DefaultTargets ?? [])
            .Append(FolderScope)
            .Append(Generated)
            .Append(Unread)
            .OfType<string>();

    /// <summary>Each group a test of the extract is in, those around it before it, each once, however many tests are in it.</summary>
    internal IEnumerable<CodeTestNames<string?>> GroupsOfTests() => CodeTestNames<string?>.Each((Nodes ?? []).Select(node => node?.Listed?.Groups));

    /// <summary>Each tag a test of the extract carries, those it carries before it first, each once, however many tests carry the same ones.</summary>
    internal IEnumerable<CodeTestNames<string>> TagsOfTests() => CodeTestNames<string>.Each((Nodes ?? []).Select(node => node?.Listed?.Tags));

    private static string Lines(ExtractNode node)
        => string.Create(CultureInfo.InvariantCulture, $"{node.Start}-{node.End}");
}

/// <summary>
/// A declaration's header as a node holds it (<see cref="ExtractNode.Signed"/>): whole, or the type its declaration writes
/// - one text, shared by every later declarator of the declaration - and the declarator's own part. The whole text is made
/// the first time it is asked for and kept then, so a declaration of many names of a long type holds the type once and each
/// name's own part, and nothing more until a header is read. Two are equal, and hash alike, as their whole texts are.
/// </summary>
/// <param name="head">The type the declaration writes, shared by every later declarator of it; <see langword="null"/> where the header is whole (<see cref="Own"/>).</param>
/// <param name="own">The declarator's own part after the type, or the whole header where <paramref name="head"/> is <see langword="null"/>.</param>
internal sealed class HeaderText(string? head, string own) : IEquatable<HeaderText>
{
    /// <summary>The whole text, made once it is first asked for.</summary>
    private string? _whole;

    /// <summary>The type the declaration writes, shared by every later declarator of it; <see langword="null"/> where the header is whole.</summary>
    public string? Head { get; } = head;

    /// <summary>The declarator's own part after the type, or the whole header.</summary>
    public string Own { get; } = own;

    /// <summary>Whether the whole text was made: a header was read.</summary>
    public bool Joined => _whole is not null;

    /// <summary>The whole header on one line.</summary>
    public string Text => _whole ??= Head is { } shared ? string.Concat(shared, " ", Own) : Own;

    /// <summary>A header whole, as a declaration's first declarator's is.</summary>
    /// <param name="text">The whole header.</param>
    public static HeaderText Whole(string text) => new(null, text);

    /// <summary>A later declarator's header: the declaration's type and its own part.</summary>
    /// <param name="head">The type the declaration writes, one text shared by every later declarator of it.</param>
    /// <param name="own">The declarator's own part.</param>
    public static HeaderText After(string head, string own) => new(head, own);

    /// <inheritdoc/>
    public bool Equals(HeaderText? other) => other is not null && string.Equals(Text, other.Text, StringComparison.Ordinal);

    /// <inheritdoc/>
    public override bool Equals(object? obj) => obj is HeaderText other && Equals(other);

    /// <inheritdoc/>
    public override int GetHashCode() => Text.GetHashCode(StringComparison.Ordinal);

    /// <inheritdoc/>
    public override string ToString() => Text;
}

/// <summary>One declaration of a file's extract.</summary>
/// <param name="Id">
/// Its id: the implementation's <see cref="ICodeGraphExtractor.Language"/>, a colon and its qualified name, with its
/// parameters' types where it takes some - stable across syncs while the declaration keeps its name and parameters. A
/// name (<see cref="QualifiedName"/>) held as the one before it and its own part, so a declaration nested any depth
/// holds an id that grows with its own part and not with the square of its depth.
/// </param>
/// <param name="Kind">One of <see cref="CodeNodeKinds.Extracted"/>.</param>
/// <param name="Name">Its simple name, as a reference names it.</param>
/// <param name="Qualified">
/// Its name with every scope it is declared in, as a qualified reference names it - held, too, as the name before its
/// own part, the whole name made again where a text is asked for (<see cref="QualifiedName.Whole"/>).
/// </param>
/// <param name="Start">Its first line, from 1.</param>
/// <param name="End">Its last line.</param>
/// <param name="Signature">
/// Its header on one line, whole however long it is: what serves it gives a wide one in pieces. Held whole, or - for a
/// declaration's later declarator, whose header is its type and what is its own (<see cref="Signed"/>) - as a type every
/// declarator of it holds the once and its own part, joined when it is read.
/// </param>
public sealed record ExtractNode(QualifiedName Id, string Kind, string Name, QualifiedName Qualified, int Start, int End, string Signature)
{
    /// <summary>The header as it is held: whole, or a type shared with every other declarator of its declaration and the own part.</summary>
    private HeaderText? _signature = HeaderText.Whole(Signature);

    /// <summary>
    /// The header as it is held (<see cref="HeaderText"/>): whole where <see cref="HeaderText.Head"/> is <see langword="null"/>,
    /// else a type shared by every later declarator of its declaration and the declarator's own part, joined only when
    /// <see cref="Signature"/> is read - so a declaration of many names of a long type costs the type once.
    /// </summary>
    [JsonIgnore]
    internal HeaderText? Signed
    {
        get => _signature;
        init => _signature = value;
    }

    /// <summary>Its header on one line: the whole text, made where it is held in parts the first time it is read.</summary>
    public string Signature
    {
        get => (_signature ??= HeaderText.Whole(string.Empty)).Text;
        init => _signature = HeaderText.Whole(value);
    }

    /// <summary>
    /// The kind within its kind, which the implementation names freely - a <c>class</c>, a <c>method</c> - but for the
    /// kinds of data the linker reads (<see cref="CodeSubKinds"/>): a configuration key, an element, a style rule.
    /// </summary>
    public string? SubKind { get; init; }

    /// <summary>
    /// The scope it is declared in, by its qualified name; <see langword="null"/> where it is the repository's own. A
    /// name held as the one before its own part, so a scope nested any depth is held once by each of its names.
    /// </summary>
    public QualifiedName? Scope { get; init; }

    /// <summary>The id of the node of this extract it is declared inside; <see langword="null"/> where it is the file's.</summary>
    public QualifiedName? Parent { get; init; }

    /// <summary>The line its body begins on, after its signature, where it has one.</summary>
    public int? BodyStart { get; init; }

    /// <summary>What the code says of itself: the first sentence of its documentation on one line, whole however long it runs.</summary>
    public string? Summary { get; init; }

    /// <summary>Its modifiers, as the implementation names them.</summary>
    public IReadOnlyList<string> Modifiers { get; init; } = [];

    /// <summary>The fewest arguments a call of it takes; <see langword="null"/> where it takes any number, or is called by none.</summary>
    public int? MinArity { get; init; }

    /// <summary>The most arguments a call of it takes; <see langword="null"/> beside <see cref="MinArity"/> where there is no most.</summary>
    public int? MaxArity { get; init; }

    /// <summary>Whether it is a declaration with no body - a prototype - which linking binds to the one with a body.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Prototype { get; init; }

    /// <summary>Whether it is a test, which linking gives a <c>tests</c> edge to each member it calls.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Test { get; init; }

    /// <summary>
    /// Whether it is a test where a type is a test type that its own file cannot tell is one - a type built on bases, of which
    /// one may be a type tests are built on that another file declares (<see cref="TestBase"/>), and each member such a type
    /// holds that is named as its language names a test: a type so marked is a test type where a type tests are built on is
    /// among its bases, along the bases the linker found, however many levels up and through whatever types between, and a
    /// member so marked is a test where the type that holds it is - as a Python test file's class built on a <c>TestCase</c>
    /// subclass another module declares is, with its <c>test*</c> methods. The linker gives each such test its <c>tests</c>
    /// edges as it gives a marked one (<see cref="Test"/>). Only a type and a member a type holds say it.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool TestByType { get; init; }

    /// <summary>
    /// Whether it is a test where the macro it is written by makes one, which its own file cannot tell - a use of a macro
    /// another file defines, given arguments and a body where a declaration stands (<c>MY_TEST(Cart, adds) { ... }</c>), that
    /// calls the macro: a test, listed as it says (<see cref="Listed"/>), where the linker finds the macro it calls is one whose
    /// text writes a framework's test - a macro its own file marks a test (<see cref="Test"/>), or one whose text calls such a
    /// macro, any number of macros up - and else the code it is, its
    /// listing passed over (<see cref="CodeGraphLinker.TestsByMacro"/>). The linker gives each such test its <c>tests</c>
    /// edges as it gives a marked one.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool TestByMacro { get; init; }

    /// <summary>
    /// Whether it is a type tests are built on: a type every type built on it, any number of levels down, is a test type by -
    /// a Python <c>TestCase</c> subclass, which unittest runs by its type wherever it is declared - where that type says it
    /// may be one (<see cref="TestByType"/>). The types the linker walks from to the tests by their type. Only a type says it.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool TestBase { get; init; }

    /// <summary>
    /// What a runner lists it by, where it is a test a runner runs, or is one wherever a type that holds it or is built on
    /// the one that does is a test type (<see cref="ExtractTest.ByType"/>): how a runner's own listing is matched to it.
    /// <see langword="null"/> for what only holds tests - a group of them, a type - and for everything that is none.
    /// </summary>
    public ExtractTest? Listed { get; init; }

    /// <summary>
    /// Whether a runner runs no test of the type itself, but only of the types built on it: an abstract class, a trait, a
    /// generic one no runner fills. Only a type says it.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool RunsNone { get; init; }

    /// <summary>
    /// Whether no value is made of the type itself, but only of the types built on it - an abstract class, an interface, a
    /// trait - or of none at all, as of a static class: what makes values of types it does not name makes none of it.
    /// Only a type says it.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Unmade { get; init; }

    /// <summary>
    /// Whether what makes or runs what it is declared in runs it too, and not a call of its name alone: a constructor, a
    /// finalizer, what disposes of a value, and what a test framework runs around a type's, a group's or a file's tests -
    /// a set-up, a tear-down, a fixture it takes for every test. What changes it changes what it is declared in: its type
    /// - and where it is the type's own and no value's (<see cref="CodeModifiers.Static"/>), every member of that - its
    /// group, or, where it is declared in neither, its file.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool WithHolder { get; init; }

    /// <summary>
    /// Whether it is run for a whole project, whatever names it: a module initializer, what a test framework runs once
    /// around every test of an assembly. What changes it changes the project. A member says it, or a type that is so run.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool WithProject { get; init; }

    /// <summary>
    /// Whether code no reference of the repository names may find it and call or make it: an attribute, an annotation or a
    /// decorator that hands it on says so - a route, a command, a component a container makes. Not what only describes it
    /// to its compiler or its reader, nor what marks a test or what a test framework runs with one. A type or a member
    /// says it.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Found { get; init; }

    /// <summary>
    /// Whether it stands for what its file's top does outside its declarations - a module's, a script's, a program's: what
    /// loading the file runs, so what changes it changes every file that loads this one - but where what it is declared in
    /// runs it (<see cref="WithHolder"/>), as a Vue component runs its <c>&lt;script setup&gt;</c>.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Top { get; init; }

    /// <summary>
    /// Whether it is text that takes the place of its name wherever a file that takes its own in writes it, before that
    /// code is read - a C or C++ macro - and a place no reference is read from may hold its name too: a conditional, a
    /// declaration's head. What changes it changes its whole file. Only a member says it.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Textual { get; init; }

    /// <summary>
    /// Whether a program begins at it - a C or C++ <c>main</c>; a C# <c>Main</c> the compiler takes for one, and a C# file's
    /// top statements - which a build may run as a test under a name no source says, and a test may run as a program it built.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Entry { get; init; }

    /// <summary>
    /// The names a type's own marks give a value to in each test it holds and in each test of every type built on it, any number
    /// of levels down, in place of the fixture of that name - a pytest class's <c>parametrize</c> marks, its decorators' and its
    /// <c>pytestmark</c>'s, which pytest applies to the classes built on it - those a mark routes to the fixture of the name, which
    /// the test still requires, left out. Its own file reads what it gives its own tests; for a test of a type built on it, a
    /// reference of one of these names with a fixture qualifier (<see cref="CodeQualifierKinds.Fixture"/>) is none, found nowhere
    /// and counted nowhere - the linker reads it along the bases it found, each type once. Only a type says it;
    /// <see langword="null"/> where it gives none.
    /// </summary>
    public IReadOnlyList<string>? Parametrizes { get; init; }

    /// <summary>
    /// Whether it says it is one part of a declaration another file holds the rest of - a XAML view whose
    /// <c>x:Class</c> names a C# partial type, a Blazor component and its code-behind - which the linker joins as
    /// <see cref="CodeEdgeKinds.PartOf"/> to every other part of the same qualified name that says so.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Part { get; init; }

    /// <summary>
    /// Whether members are reached from their own code by a receiver alone - <c>this</c> - and never by a name written alone,
    /// as a JavaScript class's are: said by a type of its own members, and by a member a file adds to a type from outside its
    /// body (<see cref="Extends"/>) of the members of the scope it is declared in. A name such members' code writes by itself
    /// is looked for past that scope, its bases passed over too, so a method's call of a function of the module that shares
    /// its name reaches the function, not the method. Only a type and a member that extends one say it, and the extract is
    /// refused where any other node does.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool MembersByReceiver { get; init; }

    /// <summary>
    /// The type a value of it is declared with - a field's, a property's, an event's - as a type qualifier names it, where
    /// the code says one: what a call on that value is looked for through; where the file writes its names whole
    /// (<see cref="FileExtract.WrittenWhole"/>), the type or scope of that whole qualified name alone.
    /// </summary>
    public string? ValueType { get; init; }

    /// <summary>
    /// The type it is declared to be called on though that type does not declare it - an extension method's receiver - as a
    /// type qualifier names it from its own file: a call on a value of that type, or of a type built on it, finds it where
    /// the call's file reaches it.
    /// </summary>
    public string? Extends { get; init; }

    /// <summary>
    /// Whether, a member that extends a type (<see cref="Extends"/>), it is the type's own wherever the type is - a member a
    /// prototype is given, which the assignment adds to the type itself when its file runs - and no member a file must reach to
    /// call, as an extension method is, whose namespace or library a call's file imports: a call on a value of the type, or of a
    /// type built on it, finds it wherever the call is written, whatever loaded the file that adds it - an import for its side
    /// effect alone, which binds no name, or none of the caller's. Only a member that extends a type says it.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Joined { get; init; }

    /// <summary>
    /// The scope whose declarations alone see it, by its qualified name, where it is kept to them: a declaration written in
    /// that scope, or in a scope inside it, sees it, and one anywhere else does not - a Dart library's private name, which
    /// the library's file and its parts see and no importer does. <see langword="null"/> where every declaration that
    /// reaches it sees it.
    /// </summary>
    public QualifiedName? SeenIn { get; init; }

    /// <summary>
    /// The names another file imports it by besides its own, where it is exported so - a JavaScript module's
    /// <c>default</c>, the name an <c>export { a as b }</c> gives it - and its own among them where what it is declared in keeps
    /// even that from its importers, as a member's body does what it declares (<see cref="ExtractScope"/>): an import of its
    /// file - or of a file that exports that file's names - finds it by one of them whatever scope keeps it, and nothing else
    /// finds it by one: no reference written in its own file, and none in the repository by name; <see langword="null"/> where
    /// it is exported by none.
    /// </summary>
    public IReadOnlyList<string>? Exports { get; init; }

    /// <summary>
    /// The ids of the nodes of its extract whose names its own are written onto, where it stands for one name written onto
    /// each of several - a style sheet's nested <c>&amp;-x</c> under a list of selectors: its <see cref="Name"/> is
    /// <c>&amp;</c> and the suffix it writes, and the names it stands for are each name of each of those nodes - their own,
    /// or in turn the ones they stand for - with that suffix appended, matched when linking and never written out, so a list
    /// nested in a list nested in a list is as many nodes as the sheet writes, not the product of every list. Where it is
    /// exported, each of its <see cref="Exports"/> is <c>&amp;</c> and a suffix too: the first appended to the first name
    /// each of those nodes is exported by, the second to the second, and the last of either standing for those past it.
    /// <see langword="null"/> where it is a name of its own.
    /// </summary>
    public IReadOnlyList<QualifiedName>? SuffixOf { get; init; }

    /// <summary>
    /// The names markup reaches a declaration by, each a name the repository finds it by as its own, from markup alone: an
    /// element selector a component or a directive declares itself by, as Angular's <c>@Component</c> and <c>@Directive</c>
    /// write them - <c>app-cart</c>, an element's name with a dash, so a tag markup writes (<c>&lt;app-cart&gt;</c>)
    /// instantiates the component whose selector it is - and a pipe's name after a bar, as a <c>@Pipe</c>'s <c>name</c> gives
    /// it - <c>|money</c>, so a template's <c>{{ total | money }}</c> instantiates the pipe. No code's name holds a dash or a bar,
    /// so nothing code writes reaches one (<see cref="IsSelector"/>). A selector naming a class, an attribute or a combinator, or
    /// an element with no dash, names none. <see langword="null"/> where it declares none.
    /// </summary>
    public IReadOnlyList<string>? Selectors { get; init; }

    /// <summary>
    /// The files that are a component's templates, each a path relative to its own file's directory as Angular's
    /// <c>templateUrl</c> names one: what a template's code reads by itself is a member of this declaration, as
    /// <c>this</c> reads one, wherever the template names no type of its own - the linker finds each such name on
    /// the declarations that name the template theirs (<see cref="CodeQualifierKinds.This"/>). <see langword="null"/>
    /// where it has none.
    /// </summary>
    public IReadOnlyList<string>? Templates { get; init; }

    /// <summary>
    /// The SHA-256 of its lines (<see cref="CodeGraphIds.Digest(CodeText, int, int)"/>): set by the core once the implementation has answered,
    /// never by it, and what says whether the bytes served are the ones extracted.
    /// </summary>
    public string? Digest { get; init; }

    /// <summary>Whether a call of <paramref name="arity"/> arguments may call it.</summary>
    /// <param name="arity">How many arguments the call gives; <see langword="null"/> where that is not known.</param>
    public bool TakesArity(int? arity)
        => arity is not { } given || MinArity is not { } least || (given >= least && (MaxArity is not { } most || given <= most));

    /// <summary>What is wrong with this node of an extract of <paramref name="lineCount"/> lines; <see langword="null"/> where nothing is.</summary>
    internal string? Problem(string language, int lineCount)
        => Id.WhitespaceOnly() ? "it has no id"
            : !Id.StartsWith(language + ":") ? $"its id does not begin '{language}:', its implementation's name"
            : !CodeNodeKinds.Extracted.Contains(Kind, StringComparer.Ordinal) ? $"its kind is '{Kind}', which is none of {string.Join(", ", CodeNodeKinds.Extracted)}"
            : string.IsNullOrWhiteSpace(Name) || Qualified.WhitespaceOnly() ? "it has no name"
            : Name.AsSpan().IndexOfAny('\r', '\n') >= 0 || Qualified.Whole().AsSpan().IndexOfAny('\r', '\n') >= 0 ? "its name is not one line"
            : !FileExtract.Within(Start, lineCount) || End < Start || End > lineCount ? string.Create(CultureInfo.InvariantCulture, $"its lines {Start}-{End} are not lines of the file's {lineCount}")
            : BodyStart is { } body && (body < Start || body > End) ? string.Create(CultureInfo.InvariantCulture, $"its body begins on line {body}, outside its lines {Start}-{End}")
            : Signature is null || Signature.AsSpan().IndexOfAny('\r', '\n') >= 0 ? "its signature is not one line"
            : Summary is { } summary && summary.AsSpan().IndexOfAny('\r', '\n') >= 0 ? "its summary is not one line"
            : MinArity is < 0 || (MaxArity is { } most && (MinArity is not { } least || most < least)) ? "its arity is no range of argument counts"
            : ValueType is { } valueType && string.IsNullOrWhiteSpace(valueType) ? "its value's type is empty"
            : Extends is { } extends && string.IsNullOrWhiteSpace(extends) ? "the type it extends is empty"
            : Joined && Extends is null ? "it is the own member of the type it extends, and it extends none"
            : SeenIn is { } seenIn && seenIn.WhitespaceOnly() ? "the scope it is seen in is empty"
            : Exports is { } exports && (exports.Count == 0 || exports.Any(string.IsNullOrWhiteSpace)) ? "a name it is exported by is empty, or it lists none"
            : SuffixOf is { } suffixOf && (suffixOf.Count == 0 || suffixOf.Any(id => string.IsNullOrWhiteSpace(id.Whole()))) ? "a node its names are written onto is empty, or it names none"
            : SuffixOf is not null && Name is not ['&', _, ..] ? "it stands for names written onto others', and its name is no & and the suffix it writes"
            : SuffixOf is not null && Exports is { } suffixes && suffixes.Any(exported => exported is not ['&', ..]) ? "it stands for names written onto others', and a name it is exported by is no & and a suffix"
            : TestByType && Kind is not (CodeNodeKinds.Type or CodeNodeKinds.Member) ? $"it is a test by its type, and a node of kind '{Kind}' is neither a type nor a member a type holds"
            : TestByType && Kind == CodeNodeKinds.Member && Parent is null ? "it is a member that is a test by its type, and no type holds it"
            : TestBase && Kind != CodeNodeKinds.Type ? $"it is a type tests are built on, and a node of kind '{Kind}' is no type"
            : Parametrizes is { } parametrizes && (parametrizes.Count == 0 || parametrizes.Any(string.IsNullOrWhiteSpace)) ? "a name it parametrizes tests by is empty, or it names none"
            : Parametrizes is not null && Kind != CodeNodeKinds.Type ? $"it parametrizes the tests of the types built on it, and a node of kind '{Kind}' is no type"
            : MembersByReceiver && Kind != CodeNodeKinds.Type && (Kind != CodeNodeKinds.Member || Extends is null) ? $"its members are reached by a receiver alone, and a node of kind '{Kind}' is no type, nor a member that extends one"
            : Selectors is { } selectors && (selectors.Count == 0 || !selectors.All(IsSelector)) ? "a selector it declares names no element with a dash and no pipe after a bar, or it declares none"
            : Templates is { } templates && (templates.Count == 0 || templates.Any(string.IsNullOrWhiteSpace)) ? "a template it names is empty, or it names none"
            : TestByMacro && (Kind != CodeNodeKinds.Member || Listed is null) ? "it is a test by the macro it is written by, and it is no member a runner lists"
            : Listed is { } test && (Kind != CodeNodeKinds.Member || (test.ByType ? Parent is null : !Test && !TestByType && !TestByMacro)) ? "it says what a runner lists it by, and it is no member that is a test, nor one a test type or its macro makes one"
            : Listed?.Problem() is { } listed ? listed
            : RunsNone && Kind != CodeNodeKinds.Type ? $"a runner runs no test of it but of the types built on it, and a node of kind '{Kind}' is no type"
            : Unmade && Kind != CodeNodeKinds.Type ? $"no value is made of it itself, and a node of kind '{Kind}' is no type"
            : (WithProject || Found) && Kind is not (CodeNodeKinds.Type or CodeNodeKinds.Member) ? $"its project runs it, or code that does not name it may find it, and a node of kind '{Kind}' is neither a type nor a member"
            : WithHolder && Kind != CodeNodeKinds.Member ? $"what makes or runs what it is declared in runs it, and a node of kind '{Kind}' is no member"
            : (Top || Textual || Entry) && Kind != CodeNodeKinds.Member ? $"it stands for what its file's top does, it is text that takes its name's place, or a program begins at it, and a node of kind '{Kind}' is no member"
            : Digest is { } digest && !OrchestrationRules.IsDigest(digest) ? "its digest is no SHA-256"
            : null;

    /// <summary>
    /// Whether <paramref name="selector"/> is one a declaration may be reached by from markup (<see cref="Selectors"/>): an element's
    /// name - an ASCII letter, then letters, digits and dashes - holding a dash; or a bar, then a name of ASCII letters, digits,
    /// <c>_</c> and <c>$</c> that does not begin with a digit.
    /// </summary>
    internal static bool IsSelector(string selector)
        => selector is ['|', var first, .. var rest] ? (char.IsAsciiLetter(first) || first is '_' or '$') && rest.All(character => char.IsAsciiLetterOrDigit(character) || character is '_' or '$')
            : selector.Length > 0 && char.IsAsciiLetter(selector[0]) && selector.Contains('-', StringComparison.Ordinal) && selector.All(character => char.IsAsciiLetterOrDigit(character) || character == '-');
}

/// <summary>One named container a file's declarations are put in.</summary>
/// <param name="Name">
/// Its qualified name, held as the name before its own part (<see cref="QualifiedName"/>), so a scope nested any depth
/// is held once by each of its names and never whole by each.
/// </param>
/// <param name="Open">
/// Whether other files contribute to it - a namespace, a library and its parts - so that its name is one scope for every
/// file that declares it; a closed scope is its file's alone, and what is declared in it - and the type or scope it is
/// the scope of - is seen from no other file.
/// </param>
/// <remarks>
/// A closed scope a file declares under the qualified name of one of its members - no type's and no namespace's - is that
/// member's body: what the member declares inside it is put in it, and a reference the member makes is looked for from it
/// first, then from its parent, save one made around the member (<see cref="ExtractReference.Around"/>) - as a Python
/// function's body is, whose parent is the function or the module around it and never a class, which encloses no
/// function's body. What is declared in a body is seen from it and the scopes inside it alone, whatever
/// <see cref="ExtractNode.SeenIn"/> says: no other code of its file finds it, by its name or through a qualifier, and an
/// importer by a name it is exported by alone (<see cref="ExtractNode.Exports"/>).
/// </remarks>
public sealed record ExtractScope(QualifiedName Name, bool Open)
{
    /// <summary>The scope it is declared in, by its qualified name, which the linker looks in next; <see langword="null"/> where none is.</summary>
    public QualifiedName? Parent { get; init; }
}

/// <summary>What a file imports: how the linker finds what it makes visible.</summary>
/// <param name="Form">How <paramref name="Target"/> is read: one of <see cref="CodeImportForms"/>.</param>
/// <param name="Target">A scope's qualified name, a path relative to the file, an address, an address relative to the file's own, or a path's ending.</param>
/// <param name="Line">The line it is written on.</param>
public sealed record ExtractImport(string Form, string Target, int Line)
{
    /// <summary>
    /// The directory, from the file's own, that <see cref="Target"/> is looked for in first, and then in each above it up
    /// to the tree's root: the import is of the nearest one's, as MSBuild's <c>GetPathOfFileAbove</c> finds one.
    /// <see langword="null"/> where it names one place. Only an import by a relative path says it.
    /// </summary>
    public string? From { get; init; }

    /// <summary>
    /// The folder, relative to the file's own, that <see cref="Target"/> stands under: a Compose service's Dockerfile, under
    /// the context its build names - which the extract holds once as a folder (<see cref="FileExtract.Paths"/>), whatever
    /// services name a file under it. Only an import by a relative path says it, and it names one file.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Under { get; init; }

    /// <summary>
    /// The test runner's configuration, relative to the file's own directory, that this one - a configuration too - merges
    /// in, from whose root (<see cref="FileExtract.RunnerRoots"/>) <see cref="Target"/> is named: Vitest names what its own
    /// configuration loads from the root of a Vite configuration it merges in. From this file's own directory where that
    /// configuration gives none; none where it is no file of the tree, so an import standing in for this one is taken. Only
    /// an import by a relative path says it.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? RootFrom { get; init; }

    /// <summary>
    /// Whether <see cref="Target"/> is looked for in the file's own directory and in each above it up to the tree's root,
    /// and every one that holds it is imported, as tools that read each level's settings find them: one import, whose text
    /// is one name however deep the file stands. Only an import by a path relative to the file says it, of no nearest one
    /// (<see cref="From"/>) and no place of a layout.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool EveryLevel { get; init; }

    /// <summary>
    /// The name the import is reached by, where it has one (<c>as p</c>, an alias): its names are then seen only through it,
    /// and an import of a scope by it is that scope wherever its prefix is written as a type's or a scope's name.
    /// </summary>
    public string? Prefix { get; init; }

    /// <summary>The only names it makes visible, where it names some (<c>show</c>).</summary>
    public IReadOnlyList<string>? Show { get; init; }

    /// <summary>Names it does not make visible (<c>hide</c>).</summary>
    public IReadOnlyList<string>? Hide { get; init; }

    /// <summary>Whether it is made by every file of the implementation's language in the repository, as a C# <c>global using</c> is.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Global { get; init; }

    /// <summary>
    /// Whether it stands in for the import before it, of a file: it is taken only where that one - and each that one
    /// stands in for in turn - names no file of the tree, so a run of imports is one import, the first of them that names a
    /// file - as <c>#include "x.h"</c> looks beside its file, then anywhere in the tree.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Fallback { get; init; }

    /// <summary>
    /// Whether it is an export: what the file it names makes visible - its filters applied - is made visible to every file
    /// that imports this one, and not to this file itself, as Dart's <c>export</c> and JavaScript's <c>export ... from</c>.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Export { get; init; }

    /// <summary>
    /// Whether the names it binds in the file that makes it are that file's importers's too, and not only its own: a module's
    /// own imported names are names of the module, so an importer of the module reaches them through it - <c>from pkg import
    /// a</c> reaches what a package's <c>__init__.py</c> binds by <c>from .x import a</c>, by the name it binds it under, and what it
    /// binds by <c>from .x import *</c> where <c>x</c> publishes it. One by a prefix that shows nothing is reached by its prefix as the
    /// file it names, whose own open scopes are what the name stands for: <c>from . import views</c> in a package's
    /// <c>__init__.py</c> makes the module <c>views</c> a name of the package.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Reexports { get; init; }

    /// <summary>
    /// Whether it makes visible the names the file it names publishes alone (<see cref="FileExtract.Published"/>), and none of
    /// its others: an import that takes every name the module gives, as a Python <c>from m import *</c> does.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Published { get; init; }

    /// <summary>
    /// Whether it names one place a bare name of the file's language is looked for - in the file's own directory or in one above
    /// it, each further place standing in for the one before it - and is passed over where that directory is a unit of the layout
    /// around the file (<see cref="FileExtract.FolderUnit"/>): the first directory above the units the file is in is tried first.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Layout { get; init; }

    /// <summary>
    /// Whether its prefix stands for the one name it shows, rather than for the file it names: what the code reaches through the
    /// prefix is a member of what the file makes visible by that name - a Python <c>from m import a</c> where <c>a</c> is no module
    /// of <c>m</c>'s but a class <c>m</c> binds, so <c>a.f()</c> reaches the class's <c>f</c>. Its <see cref="Show"/> is that one name.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Binds { get; init; }

    /// <summary>
    /// Whether it is one of two places its run's name may stand at that its file cannot tell apart: where it names a file of the
    /// tree, the next place of its run that names one is taken beside it, and what each makes visible is a candidate - a Python
    /// file in a directory that is no package, whose bare import is its own directory's module when the file is run as a script
    /// and the one above when it is imported as a module of a namespace package.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Either { get; init; }

    /// <summary>
    /// The kind of qualifier whose references alone it serves (<see cref="CodeQualifierKinds"/>), and no other reference of the
    /// files it is made for: a <c>conftest.py</c>'s fixtures, which pytest gives every test under its directory by a parameter's
    /// name (<see cref="CodeQualifierKinds.Fixture"/>) and no other name of a test file reaches. Only an import of the
    /// <see cref="CodeImportForms.Directory"/> form that is not every file's (<see cref="Global"/>) serves one, and the extract is
    /// refused where any other does. <see langword="null"/> where it serves every reference.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Serves { get; init; }

    /// <summary>
    /// Whether the file it names shares its imports with this one: what that file imports - each import's filters and
    /// prefix with it - this file imports too, after its own, as a Dart part does its library's. What the file it names
    /// shares in turn is not followed.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Shares { get; init; }

    /// <summary>
    /// Whether it is, besides an import of a directory's every file, the scope those files are declared in where one
    /// declares none of its own (<see cref="FileExtract.FolderScope"/>) - a Blazor <c>_Imports.razor</c>'s
    /// <c>@namespace</c> - each directory between a file and this one's a name after it, as Razor names one. The nearest
    /// directory's decides, and the first of a file's.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Namespace { get; init; }

    /// <summary>Whether the import makes <paramref name="name"/> visible, by its filters.</summary>
    /// <param name="name">A simple name.</param>
    public bool Lets(string name)
        => (Show is null || Show.Contains(name, StringComparer.Ordinal)) && (Hide is null || !Hide.Contains(name, StringComparer.Ordinal));

    /// <summary>What is wrong with this import; <see langword="null"/> where nothing is.</summary>
    internal string? Problem(int lineCount)
        => !CodeImportForms.All.Contains(Form, StringComparer.Ordinal) ? $"its form is '{Form}', which is none of {string.Join(", ", CodeImportForms.All)}"
            : string.IsNullOrWhiteSpace(Target) ? "it names nothing"
            : !FileExtract.Within(Line, lineCount) ? string.Create(CultureInfo.InvariantCulture, $"it is on line {Line}, outside the file's {lineCount}")
            : From is { } from && string.IsNullOrWhiteSpace(from) ? "the directory it is looked for from is empty"
            : From is not null && (Form != CodeImportForms.Relative || Layout) ? "it is looked for in the directories above one, which only a path relative to the file, and no place of a layout, is"
            : EveryLevel && (Form != CodeImportForms.Relative || Layout || From is not null || Fallback) ? "it is looked for at every level above the file, which only a path relative to the file is, of no nearest one, no place of a layout, and standing in for no other"
            : Under is not null && Form != CodeImportForms.Relative ? "it stands under a folder, which only an import by a relative path does"
            : Under is { Length: 0 } ? "the folder it stands under is empty"
            : Under is { } under && under != CodeGraphIds.Clean(under) ? "the folder it stands under is not cleaned"
            : RootFrom is not null && (Form != CodeImportForms.Relative || Under is not null || From is not null || EveryLevel || Layout) ? "it is named from the root of a configuration merged in, which only an import by a relative path of one place is"
            : RootFrom is { } rootFrom && (string.IsNullOrWhiteSpace(rootFrom) || rootFrom != CodeGraphIds.Clean(rootFrom)) ? "the configuration it is named from the root of is empty or not cleaned"
            : Prefix is { } prefix && string.IsNullOrWhiteSpace(prefix) ? "its prefix is empty"
            : Fallback && Form is CodeImportForms.Scope or CodeImportForms.Directory ? "it is of a scope, and stands in for another import: only an import of a file does"
            : Export && Form is CodeImportForms.Scope or CodeImportForms.Directory ? "it is of a scope, and is an export: only an import of a file is exported"
            : Export && Prefix is not null ? "it is an export with a prefix: an export makes names visible by themselves"
            : Published && (Prefix is not null || Show is not null || Hide is not null || Export || Binds) ? "it takes the names a file publishes, and so names no prefix, filters none and stands for nothing else"
            : Published && Form is CodeImportForms.Scope or CodeImportForms.Directory ? "it is of a scope, and takes the names a file publishes: only an import of a file does"
            : Layout && Form != CodeImportForms.Relative ? "it names a place of a layout, which only a path relative to the file does"
            : Layout && Export ? "it names a place a name is looked for, which is no export: an export names a file"
            : Binds && (Prefix is null || Show is not [_] || Hide is not null) ? "its prefix stands for the one name it shows, and so it has a prefix and shows one name, hiding none"
            : Binds && (Export || Form is CodeImportForms.Scope or CodeImportForms.Directory) ? "its prefix stands for a name a file shows, which only an import of a file that is no export does"
            : Either && (Export || Form is CodeImportForms.Scope or CodeImportForms.Directory) ? "it is one of two places a name may stand at, which only an import of a file that is no export is"
            : Serves is { } serves && !CodeQualifierKinds.All.Contains(serves, StringComparer.Ordinal) ? $"it serves the references of the qualifier '{serves}', which is none of {string.Join(", ", CodeQualifierKinds.All)}"
            : Serves is not null && (Form != CodeImportForms.Directory || Global) ? "it serves one qualifier's references, which only an import of a directory's every file, made for that directory's files alone, does"
            : Shares && Form is CodeImportForms.Scope or CodeImportForms.Directory ? "it is of a scope, and shares its imports: only a file's are shared"
            : Shares && (Export || Prefix is not null || Show is not null || Hide is not null) ? "it shares its imports, and is an export or has a prefix or a filter: what is shared is the file's imports as they are"
            : Namespace && (Form != CodeImportForms.Directory || Prefix is not null || Show is not null || Hide is not null) ? "it is the scope a directory's files are declared in, and is no import of a directory's whole scope"
            : null;
}

/// <summary>How an import names what it imports.</summary>
public static class CodeImportForms
{
    /// <summary>A scope, by its qualified name: a namespace, a type's members.</summary>
    public const string Scope = "scope";

    /// <summary>A file, by a path relative to the importing file's directory.</summary>
    public const string Relative = "relative";

    /// <summary>A file, by an address an address root gives a meaning (<see cref="ExtractAddressRoot"/>): a directory its prefix stands for, or the one file a whole address is.</summary>
    public const string Address = "address";

    /// <summary>
    /// A file, by an address read from the importing file's own, which its address roots say whole (<see cref="ExtractAddressRoot.Whole"/>):
    /// a document's <c>$id</c>, as JSON Schema reads a <c>$ref</c> from it. Kept as written, its fragment left out, and read by the
    /// linker from that address - so the address is held once and each reference costs its own characters alone.
    /// </summary>
    public const string RelativeAddress = "relativeAddress";

    /// <summary>A file, by the ending of its path: every file of the tree whose path ends so.</summary>
    public const string Ending = "ending";

    /// <summary>
    /// A scope, by its qualified name, that every file of the implementation's language under the declaring file's
    /// directory - the whole subtree - imports: a Razor <c>_ViewImports.cshtml</c>'s and Blazor's <c>_Imports.razor</c>'s
    /// <c>@using</c>.
    /// </summary>
    public const string Directory = "directory";

    /// <summary>
    /// A file, by its path under a root of the layout the importing file's language looks a bare name up by: the directory each
    /// outermost unit of the layout stands in - a unit whose own directory is no unit (<see cref="FileExtract.FolderUnit"/>), as
    /// <c>src/</c> holds a Python package's top - and each directory a project file declares one (<see cref="FileExtract.LayoutRoots"/>).
    /// Every root that holds it: one a <c>unique</c> place, several each a candidate.
    /// </summary>
    public const string Rooted = "rooted";

    /// <summary>Every form.</summary>
    public static IReadOnlyList<string> All { get; } = [Scope, Relative, Address, RelativeAddress, Ending, Directory, Rooted];
}

/// <summary>
/// What an address prefix means, as a project file declares it: <c>package:foo/</c> is the directory <c>lib/</c> beside
/// it, and every address it begins is a path under that directory - or, where it is <see cref="Whole"/>, one address alone
/// is one file, as an npm package's name is its entry. An address is the first root's that matches it and names a file of
/// the tree: first the <see cref="Local"/> roots of the files in whose directories the importing file is, the nearest
/// file's first; then every other; in each, the longest prefix first, roots of one prefix in the order their files declare
/// them, the files in their paths' order.
/// </summary>
/// <param name="Prefix">The prefix of an address, or the whole address of one file.</param>
/// <param name="Directory">The directory it stands for - the file, for a whole address - relative to the declaring file's own, with forward separators.</param>
public sealed record ExtractAddressRoot(string Prefix, string Directory)
{
    /// <summary>Whether <see cref="Prefix"/> is a whole address, which <see cref="Directory"/> - a file - is the one file of.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Whole { get; init; }

    /// <summary>
    /// Whether it gives its meaning to the addresses only the files in its file's directory, or below it, import - a
    /// TypeScript project's path mappings, which its own files resolve by, before any other way - rather than to every
    /// file's, as a package's name is everyone's.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Local { get; init; }
}

/// <summary>One reference a file makes, by name, for the linker to resolve into an edge.</summary>
/// <param name="From">The id of the node of the extract it is made in.</param>
/// <param name="Kind">The edge it becomes: one of <see cref="CodeEdgeKinds.Referenced"/>.</param>
/// <param name="Name">The simple name it names.</param>
/// <param name="Line">The line it is written on.</param>
public sealed record ExtractReference(QualifiedName From, string Kind, string Name, int Line)
{
    /// <summary>How many arguments a call gives; <see langword="null"/> where it is no call, or that is not known.</summary>
    public int? Arity { get; init; }

    /// <summary>Where the name is looked for, and nowhere else, where the code says: a receiver's type or value, a type's name, <c>this</c>, an import's prefix, a scope.</summary>
    public ExtractQualifier? Qualifier { get; init; }

    /// <summary>
    /// Whether it asks whether a declaration is there rather than naming one the code depends on: where none is, that is no doubt -
    /// never counted an external callee of the node it is made from, so it makes no node unsure - as a method's name asked of its
    /// type's bases is in a language where no word says it overrides, and a decorator an import of a package binds is, which is that
    /// package's where the repository declares none; where one is, an edge is made as of any reference.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Probe { get; init; }

    /// <summary>
    /// Whether it is made around the node it is made from rather than in that node's body - a function's decorator, a
    /// parameter's annotation or default, a fixture a parameter names - where the body is a scope of its own: a closed scope
    /// the file declares under the node's qualified name (<see cref="ExtractScope"/>), which every other reference the node
    /// makes is looked for from first, and that scope's parent after it, as a Python function's body is looked up, which the
    /// class around it does not enclose. One made around the node is looked for from where the node itself is declared, as
    /// Python evaluates a function's header where the function is defined. Of a node whose body is no scope of its own, it
    /// changes nothing.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Around { get; init; }

    /// <summary>What is wrong with this reference; <see langword="null"/> where nothing is.</summary>
    internal string? Problem(int lineCount)
        => !CodeEdgeKinds.Referenced.Contains(Kind, StringComparer.Ordinal) ? $"its kind is '{Kind}', which is none of {string.Join(", ", CodeEdgeKinds.Referenced)}"
            : string.IsNullOrWhiteSpace(Name) ? "it names nothing"
            : !FileExtract.Within(Line, lineCount) ? string.Create(CultureInfo.InvariantCulture, $"it is on line {Line}, outside the file's {lineCount}")
            : Arity is < 0 ? "its arity is below zero"
            : Qualifier is { } qualifier && !CodeQualifierKinds.All.Contains(qualifier.Kind, StringComparer.Ordinal) ? $"its qualifier's kind is '{qualifier.Kind}', which is none of {string.Join(", ", CodeQualifierKinds.All)}"
            : Qualifier is { Kind: CodeQualifierKinds.Named or CodeQualifierKinds.Type or CodeQualifierKinds.Prefix or CodeQualifierKinds.Own or CodeQualifierKinds.Module } named && (named.Name is not { } namedName || namedName.WhitespaceOnly())
                && named is not { Kind: CodeQualifierKinds.Named or CodeQualifierKinds.Type, Name: null, Link: not null } ? "its qualifier names nothing"
            : Qualifier is { Kind: CodeQualifierKinds.Value or CodeQualifierKinds.This or CodeQualifierKinds.Scope or CodeQualifierKinds.Key, Name: { } value } && value.WhitespaceOnly() ? "its qualifier's name is empty"
            : null;
}

/// <summary>Where a reference's name is looked for first.</summary>
/// <param name="Kind">One of <see cref="CodeQualifierKinds"/>.</param>
/// <param name="Name">
/// The type, scope, prefix, value or chain of names it names, where its kind names one and it writes them itself - a
/// name as a whole, or a node of its own file named by its id - none where it is a chain written as links
/// (<see cref="Link"/>).
/// </param>
public sealed record ExtractQualifier(string Kind, QualifiedName? Name = null)
{
    /// <summary>
    /// Where the qualifier is a chain of two names or more - a receiver's <c>a.b.c</c> - of a value, of a name or of a type
    /// (<see cref="CodeQualifierKinds.Value"/>, <see cref="CodeQualifierKinds.Named"/>, <see cref="CodeQualifierKinds.Type"/>,
    /// as a type a module's names write past an import's prefix, <c>models.Cart.Line</c>): the place, among its extract's
    /// references, of the reference made for the chain's last name - <c>c</c>'s - which is made before this one and whose
    /// own qualifier writes the names before it, by a name or by a link in turn. So a chain of n names is n references of
    /// one name each, never each name written again by every reference after it, and the linker reads each link once
    /// whatever follows it. <see cref="FileExtract.Written"/> reads the chain's names. <see langword="null"/> where the
    /// qualifier writes its names itself.
    /// </summary>
    public int? Link { get; init; }

    /// <summary>
    /// Whether it writes names - a name of its own, or a link to a reference whose qualifier writes them in turn - so a chain
    /// may go on as a link to the reference it qualifies: the one rule the extract holds every link to, and every reader asks
    /// before it writes one, so no reader writes a link the extract refuses.
    /// </summary>
    internal bool WritesNames => Link is not null || Name is not null;
}

/// <summary>The kinds of qualifier.</summary>
public static class CodeQualifierKinds
{
    /// <summary>
    /// The type the reference is written in, and its bases. With a name, a value of that type by the names the code writes after
    /// <c>this</c> - <c>this.cart.lines</c> - each a member of what the one before is, the reference looked for in the type the last
    /// is declared with, by its name alone where nothing says that type, or where a name the chain passes through is none the type
    /// it comes to declares - a member the code adds at run time, or one a base the repository does not hold gives - never by
    /// nothing: what a receiver reaches through <c>this</c>, never a name written alone, which a type whose members are reached by
    /// a receiver alone does not answer (<see cref="ExtractNode.MembersByReceiver"/>).
    /// </summary>
    public const string This = "this";

    /// <summary>The bases of the type the reference is written in, and not the type itself.</summary>
    public const string Base = "base";

    /// <summary>
    /// A name the code writes before a member that may be a type's, a scope's or a value's - a type's name before a static
    /// call, a member of a base by its name: a value the scopes hold nearer than any type or scope of its name, and the
    /// call through its type, a chain of names through each one's in turn; else a type or a scope found as a name is.
    /// </summary>
    public const string Named = "named";

    /// <summary>
    /// A type, by its name as the code writes it where the code says it is a type's - a variable's declared type, a type
    /// made or cast, a type named in a declaration, a name C++ writes before <c>::</c>: looked for as a type or a scope alone,
    /// never as a value; where the file
    /// writes its names whole (<see cref="FileExtract.WrittenWhole"/>), the type or scope of that whole qualified name alone.
    /// </summary>
    public const string Type = "type";

    /// <summary>An import's prefix: the name is looked for in what that import makes visible, and nowhere else.</summary>
    public const string Prefix = "prefix";

    /// <summary>
    /// A value whose type the code does not say where the call is written - a variable given a call's result, a member of
    /// another file - by the name it is written as, where it is a name: the name is looked for as a member of the scopes the
    /// call is written in, nearest first, and its call through the type that member is declared with - a chain of names
    /// through each one's type in turn, a type the repository does not declare holding nothing it declares - else in the
    /// repository by name and arity alone, where nothing is known of its type - never in those scopes as a call of their own.
    /// A name no such member has that an import of the file is reached by is that import's prefix: the call is looked for
    /// where <see cref="Prefix"/> looks, as a file that shares another's imports writes that file's prefixes.
    /// </summary>
    public const string Value = "value";

    /// <summary>
    /// A scope by its qualified name, and past it the repository's own top: the name is looked for as that scope declares
    /// it, else as a declaration in no scope, and nowhere else - as PHP finds a function or a constant its namespace declares,
    /// else the global one; with no name, among the declarations in no scope alone - a name PHP writes from its global namespace,
    /// or after a leading <c>\</c>. Either is looked for among the declarations of the reference's own language alone.
    /// </summary>
    public const string Scope = "scope";

    /// <summary>
    /// A selector, as markup writes one - <c>.class</c>, <c>#id</c>, an element - and a sheet's <c>@extend</c>,
    /// <c>@apply</c> and <c>composes</c> do: the name looked for among rules alone (<see cref="CodeSubKinds.Rule"/>),
    /// nearest first, as every name a style sheet's syntax says the kind of is - what the reference's own file declares,
    /// what each file it imports or links declares, then the repository's - a rule that stands for a suffix written onto
    /// several (<see cref="ExtractNode.SuffixOf"/>) found where it writes the name; a rule a file keeps to itself - a CSS
    /// module's class, a scoped style block's - seen from that file alone.
    /// </summary>
    public const string Selector = "selector";

    /// <summary>
    /// A configuration key, by its name, as an MSBuild project's <c>$(Name)</c> writes one: the name looked for among keys
    /// alone (<see cref="CodeSubKinds.Key"/>), wherever the repository declares them - and its own file's, where it keeps
    /// them to itself; with a name, among the keys of the language it names alone - MSBuild's for a project's own
    /// properties, the xml extractor's for an imported <c>.props</c> file's.
    /// </summary>
    public const string Key = "key";

    /// <summary>
    /// A style sheet's variable, as a value names one - <c>var(--x)</c>, <c>$x</c>, <c>@x</c>: the name looked for among
    /// style variables alone (<see cref="CodeSubKinds.StyleVariable"/>), nearest first as a selector is - the sheet's own,
    /// what it imports by no namespace, else the repository's.
    /// </summary>
    public const string StyleVariable = CodeSubKinds.StyleVariable;

    /// <summary>
    /// A Sass mixin, as an <c>@include</c> names one: the name looked for among mixins alone
    /// (<see cref="CodeSubKinds.StyleMixin"/>), nearest first as a variable is.
    /// </summary>
    public const string StyleMixin = CodeSubKinds.StyleMixin;

    /// <summary>
    /// A style sheet's function, as a value's call names one - <c>rem(2px)</c>: the name looked for among functions alone
    /// (<see cref="CodeSubKinds.StyleFunction"/>), nearest first as a variable is.
    /// </summary>
    public const string StyleFunction = CodeSubKinds.StyleFunction;

    /// <summary>
    /// An animation's keyframes, as an <c>animation</c> or <c>animation-name</c> value names them: the name looked for
    /// among keyframes alone (<see cref="CodeSubKinds.Keyframes"/>), nearest first as a selector is.
    /// </summary>
    public const string Keyframes = CodeSubKinds.Keyframes;

    /// <summary>
    /// A font's face, as a <c>font-family</c> or a <c>font</c> names its family - in lower case, as CSS matches one: the
    /// name looked for among font faces alone (<see cref="CodeSubKinds.FontFace"/>), nearest first as a selector is.
    /// </summary>
    public const string FontFace = CodeSubKinds.FontFace;

    /// <summary>
    /// A node of the reference's own file, by its id, which its implementation names where it knows it: the one node it
    /// names, exact, of whatever kind - a YAML alias to the node its anchor names, a mapping to each mapping its merge key
    /// merges, a Python method's <c>cls(...)</c> or <c>type(self)(...)</c> to the class its receiver is. The file reads what it
    /// repeats once, and each reference to it is this.
    /// </summary>
    public const string Own = "own";

    /// <summary>
    /// What a CSS module of the reference's own file exports by the reference's name, as a binding of the module reads it
    /// - a Vue component's <c>$style.red</c>, which its <c>&lt;style module&gt;</c> binds: with the name of the scope the
    /// module keeps its own names to (<see cref="ExtractNode.SeenIn"/>), each class, id and keyframes of it exported by
    /// that name, a suffix written onto others' by the names it writes, exact - and nothing else of that name.
    /// </summary>
    public const string Module = "module";

    /// <summary>
    /// A fixture a test is given a parameter by, as pytest names one - by the parameter's name alone, never by an import: the
    /// name is looked for among the fixtures (<see cref="ExtractNode.SubKind"/> <c>fixture</c>) the test's own scopes declare -
    /// its class, its module - then among those of each import made for the test's file that serves fixtures alone
    /// (<see cref="ExtractImport.Serves"/>), the nearest directory's first - a conftest.py's, which pytest gives every test under its
    /// directory and no test imports - the first that holds one deciding, exact; and nowhere else, so a fixture a plugin provides
    /// names nothing the repository declares. The node the reference is made from is never what it reaches: a fixture that asks for
    /// its own name is given the one a level out, which it overrides. With a name, a language's: a fixture of that language
    /// by its name, wherever the repository declares one, and nothing else - what a test says it shares by a name alone, as
    /// xUnit's <c>[Collection("Db")]</c> names the definition of that collection.
    /// </summary>
    public const string Fixture = "fixture";

    /// <summary>
    /// A member of an anonymous type the extract holds no node of - an anonymous class's, in the body of one - which
    /// <c>$this</c>, <c>self</c> and <c>static</c> name there: found nowhere, for no node is that type's, and never in the type
    /// the code around the body is written in.
    /// </summary>
    public const string Anonymous = "anonymous";

    /// <summary>Every kind.</summary>
    public static IReadOnlyList<string> All { get; } = [This, Base, Named, Type, Prefix, Value, Scope, Selector, Key, StyleVariable, StyleMixin, StyleFunction, Keyframes, FontFace, Own, Module, Fixture, Anonymous];
}

/// <summary>
/// The settings of one kind a configuration file gives the reading of every file below its directory (<see cref="FileExtract.Gives"/>):
/// a file of an implementation that takes the kind (<see cref="ICodeGraphExtractor.Takes"/>) is read with those of each directory
/// above it, its own first, that holds a file giving the kind - of the files there, the one of the lowest rank alone, as a tool
/// takes one configuration of a directory and no other - each whole, for a run takes the first it finds from where it starts; a
/// setting one of them does not set is the tool's default where a run takes it (<see cref="CodeGraphSettings"/>).
/// </summary>
/// <param name="Kind">The kind, which what reads them names: lower-case letters, digits and dashes.</param>
/// <param name="Rank">Its place among the files of one directory that give the kind, the lowest the one taken: zero or more.</param>
/// <param name="Values">
/// Each setting it sets, by its name, with its words in the order the file writes them - none where it sets an empty list; one it
/// does not set is absent.
/// </param>
public sealed record ExtractSettings(string Kind, int Rank, IReadOnlyDictionary<string, IReadOnlyList<string>> Values)
{
    /// <summary>
    /// Whether <paramref name="kind"/> is a kind's name: lower-case letters, digits and dashes - what an extract gives and what an
    /// implementation says it takes or gives (<see cref="ICodeGraphExtractor.Takes"/>, <see cref="ICodeGraphExtractor.Gives"/>).
    /// </summary>
    /// <param name="kind">The name.</param>
    public static bool IsKind(string? kind)
        => !string.IsNullOrEmpty(kind) && kind.All(character => char.IsAsciiLetterLower(character) || char.IsAsciiDigit(character) || character == '-');

    /// <summary>What is wrong with these settings; <see langword="null"/> where nothing is.</summary>
    public string? Problem()
        => !IsKind(Kind) ? $"it gives settings of the kind '{Kind}', which is no kind's name"
            : Rank < 0 ? $"it gives settings of '{Kind}' at the rank {Rank.ToString(CultureInfo.InvariantCulture)}, below zero"
            : Values is null || Values.Any(value => string.IsNullOrWhiteSpace(value.Key) || value.Value is null || value.Value.Any(word => word is null)) ? $"it gives a setting of '{Kind}' with no name, or with no words"
            : null;
}

/// <summary>A place an implementation saw something it cannot bind, or stopped reading, and the kind of thing it saw there.</summary>
/// <param name="Line">The line.</param>
/// <param name="Why">What it saw: a call a macro writes, a member named by a string to reflection, a call through a pointer, a file that stops parsing there.</param>
/// <param name="Kind">
/// The kind of thing it saw: the sign of the limit of its implementation's help that says it (<see cref="CodeGraphLimit.Signs"/>),
/// the same word in that limit and in every mark of the kind, so an answer says in full of a file the limits its marks show. Every
/// mark has one, a constant of the reader that makes it: a reader marks nothing its help says no limit of.
/// </param>
public sealed record ExtractDynamic(int Line, string Why, string Kind)
{
    /// <summary>
    /// Whether what it marks finds or makes declarations while it runs, by their names or by what they are built on -
    /// reflection, a scan of a program's types - rather than calling something it was handed: the code there may make
    /// each type built on a type it names.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Reflects { get; init; }

    /// <summary>
    /// Whether code written there, or from there on, is no part of the extract: a file that stops parsing, a branch of a
    /// conditional that is not read, code a macro writes. A change of the file may be one of what is not read.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Unread { get; init; }

    /// <summary>
    /// Whether what the code there loads or runs, by a value its implementation does not read, may be any file of the projects
    /// its file is built with - a runner's set-up file a variable names, a test bound to a value no name says: a change of any
    /// file below the folder of one of those projects - the tree's root, where the file is built with none - may be of it, and
    /// is in doubt for their tests.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool ProjectWide { get; init; }

    /// <summary>
    /// Of a mark that is <see cref="ProjectWide"/>, the folder whose tests run with what the code there loads or runs, in place
    /// of the tests of its file's projects - a test runner's configuration naming tests outside its own directory - by its path
    /// from the tree's root, as the file names it: one that climbs out of the tree keeps its <c>..</c>, and one written from a
    /// disk's root is as written. A change below the file's projects' folders meets it still, and the doubt is of the projects
    /// of the tests below the folder - of every test where the graph sees none there, as outside the tree.
    /// <see langword="null"/> for any other mark.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Folder { get; init; }
}

/// <summary>
/// One string value a file's literals hold, kept once however many literals of it the file writes, with every place one
/// is written: a value a minified bundle writes a million times costs its characters once.
/// </summary>
/// <param name="Value">
/// The literal's value as its language reads it, in every language alike: what its opener and closer hold - a prefix, a
/// raw string's delimiter, a triple quote and a heredoc's label and closing indentation no part of it - its escapes
/// decoded, a raw one's text as written, its line endings one newline; a constant part of an interpolated or template
/// string, each part a literal of its own.
/// </param>
/// <param name="Places">Each place a literal of the value is written, in the order its reader read them.</param>
public sealed record ExtractLiteral(string Value, IReadOnlyList<ExtractLiteralPlace> Places);

/// <summary>One place a file writes a string literal.</summary>
/// <param name="Line">The line its value begins on.</param>
public sealed record ExtractLiteralPlace(int Line)
{
    /// <summary>
    /// The id of the node of the extract whose code holds it - the innermost declaration it is written in, or the node of
    /// what a file's top does outside its declarations; <see langword="null"/> where none does, and the file's own holds it.
    /// </summary>
    public QualifiedName? Node { get; init; }

    /// <summary>
    /// Whether its text is part of a path the code makes there (<see cref="FileExtract.Paths"/>) - an argument of a path
    /// call, an operand joined to others, a pattern a folder is read by - so that it names no file of its own:
    /// <c>README.md</c> in <c>Path.Combine("docs", "README.md")</c> is never the root's.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Joined { get; init; }
}

/// <summary>
/// One path a file's code makes rather than writes as one string: what its language's path calls and its operators join,
/// what begins at the file's own folder, a folder the code lists, a pattern it looks for. What the code says of it, and
/// nothing of the tree: the files' join finds what it can mean (<see cref="CodeFileJoin"/>).
/// </summary>
/// <param name="Names">
/// The names the code says, whole, joined by forward separators and cleaned (<see cref="CodeGraphIds.Clean"/>) - those
/// after a first value the implementation does not see, which may be any folder, and before a later one - a <c>..</c>
/// kept only where it climbs from where the path begins; <c>.</c> where it says none.
/// </param>
/// <param name="Line">The line it begins on.</param>
public sealed record ExtractPath(string Names, int Line)
{
    /// <summary>The id of the node of the extract whose code makes it, as a literal's is (<see cref="ExtractLiteralPlace.Node"/>); <see langword="null"/> for the file's own.</summary>
    public QualifiedName? Node { get; init; }

    /// <summary>
    /// Whether it begins at the folder of its own file - JavaScript's <c>__dirname</c>, Python's
    /// <c>Path(__file__).parent</c>, PHP's <c>__DIR__</c> - and so names one place, and none elsewhere; where not, it
    /// begins wherever the code runs, or at a value that may be any folder.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Beside { get; init; }

    /// <summary>
    /// The glob of what is read below the folder <see cref="Names"/> names (<see cref="CodeFileSet.Pattern"/>'s grammar):
    /// the pattern the code gives, or what follows a value the implementation does not see - <c>**</c> where nothing does.
    /// <see langword="null"/> where the names are the whole path: a file's, or a folder's, which is every file in it.
    /// </summary>
    public string? Within { get; init; }

    /// <summary>What is wrong with it in a file of <paramref name="lineCount"/> lines; <see langword="null"/> where nothing is.</summary>
    internal string? Problem(int lineCount)
        => string.IsNullOrEmpty(Names) ? "it has no names: a path that says none is '.'"
            : Names != CodeGraphIds.Clean(Names) ? "its names are not cleaned"
            : Within is null && Names.Split('/').All(name => name is "." or "..") ? "it names nothing, and says nothing of what is read where it begins"
            : Within is { } within && GlobPattern.Problem(within) is { } wrong ? $"what is read below it, '{within}', {wrong}"
            : !FileExtract.Within(Line, lineCount) ? string.Create(CultureInfo.InvariantCulture, $"it begins on line {Line}, outside the file's {lineCount}")
            : null;
}

/// <summary>
/// Files a project file says its project takes in: what it embeds, copies, packs or takes from elsewhere, by path or by
/// pattern. The files' join makes the project include them, and gives each the names it is found by where the project
/// puts it (<see cref="CodeFileNames"/>).
/// </summary>
/// <param name="Files">
/// The files, each a path or a glob relative to the project file's own folder, cleaned (<see cref="CodeGraphIds.Clean"/>),
/// a <c>..</c> kept only where it climbs above that folder. A path is the file of that path alone, never a folder's
/// files, which a project that takes them in names by a glob of them (<c>data/**</c>).
/// </param>
/// <param name="Line">The line it is written on.</param>
/// <remarks>
/// A name it gives each file is a template, its parts in braces filled for each: <c>{dir}</c>, the folders between the
/// one the glob begins with - its names before the first that holds a wildcard - and the file, each followed by a
/// separator, and none where it holds no wildcard; <c>{name}</c> and <c>{ext}</c>, the file's
/// name without its last extension and that extension with its dot; and, in <see cref="Embedded"/>, <c>{path}</c>, where
/// the project sees the file, and <c>{dotted}</c>, the folders of that, each made an identifier and followed by a dot.
/// </remarks>
public sealed record ExtractItem(IReadOnlyList<string> Files, int Line)
{
    /// <summary>What is left out of <see cref="Files"/>, each as they are written; <see langword="null"/> where nothing is.</summary>
    public IReadOnlyList<string>? Except { get; init; }

    /// <summary>
    /// The template of where, below its own folder, the project sees each file, where it says so - an MSBuild item's
    /// <c>Link</c>; <see langword="null"/> where it sees it where it stands, and one outside its folder as
    /// <c>{dir}{name}{ext}</c>.
    /// </summary>
    public string? Seen { get; init; }

    /// <summary>Whether the project puts a copy of each file beside what it builds, where it sees it: what code that is run there finds it by.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Copies { get; init; }

    /// <summary>The template of the name the project embeds each file by; <see langword="null"/> where it embeds none.</summary>
    public string? Embedded { get; init; }

    /// <summary>
    /// Whether the build makes something of the files, rather than carrying them along for code to read - each
    /// <c>.proto</c> below a folder - so that they are part of how the project is built, and the project file imports
    /// them, whichever they are.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Builds { get; init; }

    /// <summary>What is wrong with it in a file of <paramref name="lineCount"/> lines; <see langword="null"/> where nothing is.</summary>
    internal string? Problem(int lineCount)
        => Files is not { Count: > 0 } ? "it names no file"
            : Except is { Count: 0 } ? "it leaves nothing out, and lists what it does"
            : Files.Concat(Except ?? []).FirstOrDefault(file => string.IsNullOrEmpty(file) || file != CodeGraphIds.Clean(file)) is { } unclean ? $"'{unclean}' is not cleaned"
            : Files.Concat(Except ?? []).Select(file => (File: file, Wrong: GlobPattern.Problem(Below(file)))).FirstOrDefault(file => file.File != "." && file.Wrong is not null) is ({ } pattern, { } wrong) ? $"'{pattern}' {wrong}"
            : Seen is { Length: 0 } || Embedded is { Length: 0 } ? "a name it gives each file is empty"
            : Seen is { } seen && (seen.Contains("{path}", StringComparison.Ordinal) || seen.Contains("{dotted}", StringComparison.Ordinal)) ? "where the project sees a file is told from where it sees it"
            : !FileExtract.Within(Line, lineCount) ? string.Create(CultureInfo.InvariantCulture, $"it is on line {Line}, outside the file's {lineCount}")
            : null;

    /// <summary><paramref name="file"/> past the climbs it begins with.</summary>
    private static string Below(string file)
    {
        while (file.StartsWith("../", StringComparison.Ordinal))
        {
            file = file[3..];
        }

        return file;
    }
}

/// <summary>
/// A program a project file says its project builds to run it, rather than to call its code: what a test that runs the
/// program as a process stands on (<see cref="ExtractNode.Entry"/>), which no edge of code reaches.
/// </summary>
/// <param name="Project">
/// The file of the program's project, relative to the project file's own folder, cleaned
/// (<see cref="CodeGraphIds.Clean"/>), a <c>..</c> kept only where it climbs above that folder.
/// </param>
/// <param name="Line">The line it is written on.</param>
public sealed record ExtractRun(string Project, int Line)
{
    /// <summary>
    /// The name of the key the project gives a path to what the program's project builds under - one the file declares
    /// (<see cref="CodeSubKinds.Key"/>) in no scope, which code finds the program by; <see langword="null"/> where it gives
    /// none, so what finds the program is not seen.
    /// </summary>
    public string? Key { get; init; }

    /// <summary>
    /// Whether the task that builds it names no target, and so builds what the program's project builds by default
    /// (<see cref="FileExtract.DefaultTargets"/>), as MSBuild takes it: whether that gives the program's path is read where
    /// the program's project file is, and where it cannot be told the program is in doubt.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool ByDefault { get; init; }

    /// <summary>What is wrong with it in a file of <paramref name="lineCount"/> lines; <see langword="null"/> where nothing is.</summary>
    internal string? Problem(int lineCount)
        => string.IsNullOrEmpty(Project) || Project != CodeGraphIds.Clean(Project) || Project == "." ? $"'{Project}' is no cleaned path of a file"
            : Key is { Length: 0 } ? "the key it is given under is empty"
            : !FileExtract.Within(Line, lineCount) ? string.Create(CultureInfo.InvariantCulture, $"it is on line {Line}, outside the file's {lineCount}")
            : null;
}

/// <summary>
/// What a runner lists a test by, said by the implementation that reads it in no runner's terms: with the types its node
/// is declared in, its scope and its lines, all that says which unit of a runner's own listing holds it.
/// </summary>
/// <param name="Frameworks">
/// The framework it is written for (<see cref="CodeTestFrameworks"/>) - each it may be, where the file and what it
/// imports do not say which; empty where nothing says any.
/// </param>
public sealed record ExtractTest(IReadOnlyList<string> Frameworks)
{
    /// <summary>
    /// The names a runner prints before its own besides the types it is declared in, outermost first - the titles of the
    /// groups around it, a GoogleTest suite, Boost's suites - a <see langword="null"/> where code makes one;
    /// <see langword="null"/> where there is none. Held with those of every other test in the same groups
    /// (<see cref="CodeTestNames{T}"/>), however deep they nest.
    /// </summary>
    public IReadOnlyList<string?>? Groups
    {
        get => _groups;
        init => _groups = CodeTestNames<string?>.Of(value);
    }

    private readonly CodeTestNames<string?>? _groups;

    /// <summary>Its own name: a method's or a function's, a macro's argument, the title it is given; <see langword="null"/> where code makes it.</summary>
    public string? Name { get; init; }

    /// <summary>The title a runner prints in the place of its name, where its marks give it one - a <c>DisplayName</c>; <see langword="null"/> where they give none, or code makes it.</summary>
    public string? Title { get; init; }

    /// <summary>
    /// Whether a runner makes several cases of it, each printed by its name and what its framework adds - a theory, a
    /// <c>parametrize</c>, an <c>each</c>, a data provider, a value- or type-parameterized test.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Cases { get; init; }

    /// <summary>
    /// Whether only a test type runs it - a type that holds it, or is built on the one that does, and is marked a test or
    /// is one by its type (<see cref="ExtractNode.Test"/>, <see cref="ExtractNode.TestByType"/>): a <c>test_*</c> method of
    /// a mixin, a base class's <c>[TestMethod]</c>. Where not, every such type runs it, but for one a runner runs none of
    /// (<see cref="ExtractNode.RunsNone"/>).
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool ByType { get; init; }

    /// <summary>
    /// Whether only a type built on the one that holds it runs it, never that one, where only a test type runs it
    /// (<see cref="ByType"/>): a method of a test class that no run of its own file names, that a run of another file - where a
    /// class built on it may stand - does (pytest's python_functions of another configuration).
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool BuiltOn { get; init; }

    /// <summary>
    /// The tags it carries, as its framework names them, where a filter may need them to name it - those of what holds it
    /// first; <see langword="null"/> where it carries none. Held, as <see cref="Groups"/> are, with those of every other
    /// test that carries the same ones.
    /// </summary>
    public IReadOnlyList<string>? Tags
    {
        get => _tags;
        init => _tags = CodeTestNames<string>.Of(value);
    }

    private readonly CodeTestNames<string>? _tags;

    /// <summary>What is wrong with it, but for its groups and its tags, which are its whole extract's; <see langword="null"/> where nothing is.</summary>
    internal string? Problem()
        => Frameworks is null || Frameworks.FirstOrDefault(framework => !CodeTestFrameworks.All.Contains(framework, StringComparer.Ordinal)) is not null ? $"the frameworks a runner lists it by are not all ones of {string.Join(", ", CodeTestFrameworks.All)}"
            : Name is { Length: 0 } || Title is { Length: 0 } ? "a name a runner lists it by is empty"
            : BuiltOn && !ByType ? "it is run only by a type built on the one that holds it, and not only by a test type"
            : null;
}

/// <summary>
/// The test frameworks an implementation reads tests of: the one vocabulary a test says its own by
/// (<see cref="ExtractTest.Frameworks"/>), and a runner's strategy reads.
/// </summary>
public static class CodeTestFrameworks
{
    /// <summary>xUnit, of .NET.</summary>
    public const string XUnit = "xunit";

    /// <summary>NUnit, of .NET.</summary>
    public const string NUnit = "nunit";

    /// <summary>MSTest, of .NET.</summary>
    public const string MSTest = "mstest";

    /// <summary>GoogleTest, of C++.</summary>
    public const string GoogleTest = "googletest";

    /// <summary>Catch2, of C++.</summary>
    public const string Catch2 = "catch2";

    /// <summary>doctest, of C++.</summary>
    public const string Doctest = "doctest";

    /// <summary>Boost.Test, of C++.</summary>
    public const string Boost = "boost";

    /// <summary>Jest, of JavaScript and TypeScript.</summary>
    public const string Jest = "jest";

    /// <summary>Vitest, of JavaScript and TypeScript.</summary>
    public const string Vitest = "vitest";

    /// <summary>Playwright Test, of JavaScript and TypeScript.</summary>
    public const string Playwright = "playwright";

    /// <summary>Mocha, of JavaScript and TypeScript.</summary>
    public const string Mocha = "mocha";

    /// <summary>Jasmine, of JavaScript and TypeScript.</summary>
    public const string Jasmine = "jasmine";

    /// <summary>Node's own runner, <c>node:test</c>.</summary>
    public const string Node = "node";

    /// <summary>Cypress, of JavaScript and TypeScript.</summary>
    public const string Cypress = "cypress";

    /// <summary>
    /// The configuration files Cypress looks for where its project is, in the order it looks: Cypress 16.5.0's
    /// <c>packages/data-context/src/data/ProjectLifecycleManager.ts</c>, read - it takes the one it finds, and stops a run that
    /// finds more than one with its <c>CONFIG_FILES_LANGUAGE_CONFLICT</c> error. The one list of them, which the codebase graph
    /// looks for above a package and Cypress's shards read.
    /// </summary>
    public static IReadOnlyList<string> CypressConfigurations { get; } =
        ["cypress.config.ts", "cypress.config.mjs", "cypress.config.cjs", "cypress.config.js", "cypress.config.mts", "cypress.config.cts"];

    /// <summary>Dart's <c>package:test</c>, and Flutter's on it.</summary>
    public const string Dart = "dart";

    /// <summary>PHPUnit.</summary>
    public const string PhpUnit = "phpunit";

    /// <summary>Pest, of PHP.</summary>
    public const string Pest = "pest";

    /// <summary>pytest, of Python.</summary>
    public const string Pytest = "pytest";

    /// <summary>Python's own unittest.</summary>
    public const string Unittest = "unittest";

    /// <summary>Every framework a test may say is its own.</summary>
    public static IReadOnlyList<string> All { get; } =
    [
        XUnit, NUnit, MSTest, GoogleTest, Catch2, Doctest, Boost, Jest, Vitest, Playwright, Mocha, Jasmine, Node, Cypress, Dart, PhpUnit, Pest, Pytest, Unittest,
    ];
}
