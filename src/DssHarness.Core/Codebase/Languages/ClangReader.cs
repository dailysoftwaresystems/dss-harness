using System.Text.RegularExpressions;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Results;
using DssHarness.Core.Text;
using Kinds = DssHarness.Core.Codebase.Languages.ClangLibrary.Kinds;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// Reads one unit through libclang (<see cref="ClangLibrary"/>): each declaration of the tree's files the unit holds, and
/// each place of them with what clang bound it to. A file that is none of the graph's - a system's header, a library a build
/// fetched - is read by clang and never walked here. Nothing is taken by its name: a place clang bound to nothing is said so.
/// What stands in braces, and which specialization a name is of, clang's own index of the unit says. What its library gives no place of - what making, copying and ending a value runs of its type's bases and fields, what
/// a loop over a range calls - is told from the classes clang says. A unit clang found an error in is left out whole, with
/// clang's own words, for what it goes on to bind after one is its guess of what was meant.
/// </summary>
/// <param name="library">The library.</param>
/// <param name="resources">The folder of the clang's own headers, which a library asked by another program does not always find.</param>
/// <param name="programs">The folder the library stands in, whose clang it is.</param>
/// <param name="tree">The graph's files.</param>
internal sealed class ClangReader(ClangLibrary library, string resources, string programs, ClangTreeFiles tree)
{
    /// <summary>The kinds of a declaration that is one of the graph's; a variable is one where it is no function's own.</summary>
    private static readonly HashSet<int> Declared =
    [
        Kinds.Struct, Kinds.Union, Kinds.Class, Kinds.Enum, Kinds.Field, Kinds.EnumConstant, Kinds.Function, Kinds.Variable, Kinds.Typedef, Kinds.Method,
        Kinds.Constructor, Kinds.Destructor, Kinds.Conversion, Kinds.FunctionTemplate, Kinds.ClassTemplate, Kinds.PartialSpecialization, Kinds.TypeAlias, Kinds.MacroDefinition,
        Kinds.AliasTemplate, Kinds.Concept,
    ];

    /// <summary>The kinds of a declaration a call runs.</summary>
    private static readonly HashSet<int> Callable = [Kinds.Function, Kinds.Method, Kinds.Constructor, Kinds.Destructor, Kinds.Conversion, Kinds.FunctionTemplate];

    /// <summary>The kinds of a name no other file means and no graph holds: a parameter, a template's, a namespace, a label.</summary>
    private static readonly HashSet<int> Own = [Kinds.Parameter, Kinds.TypeParameter, Kinds.ValueParameter, Kinds.TemplateParameter, Kinds.Namespace, Kinds.NamespaceAlias, Kinds.Label];

    /// <summary>The kinds of a place that names something.</summary>
    private static readonly HashSet<int> Naming =
    [
        Kinds.TypeRef, Kinds.Base, Kinds.TemplateRef, Kinds.MemberRef, Kinds.OverloadedRef, Kinds.VariableRef, Kinds.NameUse, Kinds.MemberUse, Kinds.Call,
    ];

    /// <summary>What each file outside the graph asks for by <c>__has_include</c>: read once, however many units read the file.</summary>
    private readonly Dictionary<string, IReadOnlyList<string>> _asks = new(StringComparer.Ordinal);

    /// <summary>What ends the problem of a file clang refuses for a C++20 module it takes in: who asked says in its place which module, and why it was not there (<see cref="ClangModules"/>).</summary>
    internal const string TakesIn = "; it takes in a C++20 module";

    /// <summary>What clang says of <paramref name="question"/>, or why its file is left out.</summary>
    /// <param name="question">The file, and how the build compiles it.</param>
    /// <param name="crashed">Whether libclang said it crashed as it read the file, and caught it: what it holds is then no longer to be trusted.</param>
    internal ClangAnswer Read(ClangQuestion question, out bool crashed)
    {
        crashed = false;
        Directory.SetCurrentDirectory(question.Directory);

        // Named beside the library, as the clang it is of: clang reads a file of options beside the program it is named as, so
        // it is never named by the path a build's command writes, which may stand where an agent writes.
        // For Visual Studio's targets clang leaves the body of a template no code of the unit uses unread, and says nothing of
        // it: asked to read each, unless the build's own options, which follow, ask otherwise.
        // What clang warns of is the build's compiler's to say, and some of it clang takes for an error where that one goes on - a function of C no declaration
        // says, a value narrowed in braces -, so all of it is left out: an error is what clang cannot make sense of.
        string[] words = [.. question.Words(Path.Combine(programs, question.Cl ? "clang-cl" : "clang"), resources), question.File];
        var index = library.CreateIndex(0, 0);
        var texts = new Dictionary<string, string>(question.Texts ?? new Dictionary<string, string>(), StringComparer.Ordinal);
        var turned = new Dictionary<string, (string Digest, bool IsUtf8)>(StringComparer.Ordinal);
        int ended;
        IntPtr unit;

        // Which files the unit is of clang alone says: each that is written in another character set is turned into UTF-8, and all read again with it so, until none is left.
        do
        {
            ended = library.Parse(index, words, ClangLibrary.DetailedPreprocessingRecord, texts, out unit);
        }
        while (ended == 0 && unit != IntPtr.Zero && question.Charset is { } charset && Turn(unit, ClangCharsets.Of(charset)!, question.Directory, texts, turned));

        if (ended != 0 || unit == IntPtr.Zero)
        {
            // CXError_Crashed.
            crashed = ended == 2;
            return crashed
                ? new(null, "clang crashed reading it") { Failure = ClangFailure.Unanswered }
                : new(null, string.Create(System.Globalization.CultureInfo.InvariantCulture, $"clang could not read it (its error {ended})")) { Failure = ClangFailure.Lacking };
        }

        try
        {
            var laid = ClangTexts.ByPath(question.Laid ?? new Dictionary<string, string>());
            var walk = new Walk(library, tree, index, unit) { AsksOutside = _asks, Laid = laid, Turned = turned, At = question.Directory, Options = question.Options, Included = question.Included().Select(PathContainment.Whole).ToHashSet(StringComparer.Ordinal) };
            _ = walk.Files();
            var (asked, outside) = walk.Asked();
            var sought = walk.Sought(question);

            return Errors(unit, question.Directory, laid) is { } said
                ? new(null, said.Words) { Failure = said.Own ? ClangFailure.Own : ClangFailure.Lacking, Read = walk.Files(), Trees = walk.Trees, Held = walk.Contents(), Missing = walk.Missing(), Asked = asked, AskedOutside = outside, Sought = sought, Links = walk.Links }
                : new(walk.Read(), null) { Asked = asked, AskedOutside = outside, Sought = sought, Links = walk.Links };
        }
        catch (Exception ex) when (KnownCauses.FileFailureOrUntoldPlace(ex))
        {
            // A place on the way to one of its files could not be looked at, so which files it reads is not known: said in the failure's words, and of this unit alone.
            return new(null, KnownCauses.Words(ex)) { Failure = ClangFailure.Unanswered };
        }
        finally
        {
            library.DisposeUnit(unit);
        }
    }

    /// <summary>
    /// Puts each file <paramref name="unit"/> was read of that holds what is no UTF-8 in <paramref name="texts"/>, turned into it from <paramref name="charset"/>, and what it holds, digested, with whether that is UTF-8 all the same, in
    /// <paramref name="turned"/>, by the name clang has of it; whether there was one, the unit then let go.
    /// </summary>
    private bool Turn(IntPtr unit, System.Text.Encoding charset, string directory, Dictionary<string, string> texts, Dictionary<string, (string Digest, bool IsUtf8)> turned)
    {
        var found = false;
        ClangLibrary.InclusionVisitor included = (file, _, _, _) =>
        {
            var name = Named(library, file, directory);

            if (!texts.ContainsKey(name) && library.FileContents(unit, file, out var length) is var held && held != IntPtr.Zero
                && Bytes(held, length) is var bytes && ClangCharsets.Turned(bytes, charset) is { } text)
            {
                (texts[name], turned[name], found) = (text, (FileContentHash.Of(bytes), System.Text.Unicode.Utf8.IsValid(bytes)), true);
            }
        };
        library.Inclusions(unit, included, IntPtr.Zero);
        GC.KeepAlive(included);

        if (found)
        {
            library.DisposeUnit(unit);
        }

        return found;
    }

    private static byte[] Bytes(IntPtr held, nuint length)
    {
        var bytes = new byte[checked((int)length)];
        System.Runtime.InteropServices.Marshal.Copy(held, bytes, 0, bytes.Length);
        return bytes;
    }

    /// <summary>What clang said of the unit's errors - the first in its words, and how many more - and whether that first is in what the tree writes; null where it has none.</summary>
    private (string Words, bool Own)? Errors(IntPtr unit, string directory, IReadOnlyDictionary<string, string> laid)
    {
        string? first = null;
        var own = false;
        var takes = false;
        var isOfOne = false;
        var more = 0;
        var taking = new Dictionary<IntPtr, IReadOnlyList<(int First, int Last, bool Takes)>>();
        var macros = new Lazy<IReadOnlySet<string>>(() => MacrosTakingModules(unit, directory, laid));

        for (uint at = 0, count = library.Diagnostics(unit); at < count; at++)
        {
            var diagnostic = library.Diagnostic(unit, at);

            if (library.Severity(diagnostic) >= ClangLibrary.Error)
            {
                if (first is null)
                {
                    // CXDiagnostic_DisplaySourceLocation: the file and the line before the words.
                    first = library.Take(library.Format(diagnostic, 1));
                    own = IsOwn(diagnostic, directory, laid);
                }
                else
                {
                    more++;
                }

                foreach (var statement in OfModules(unit, diagnostic, directory, laid, macros, taking))
                {
                    takes |= statement.Takes;
                    isOfOne |= !statement.Takes;
                }
            }

            library.DisposeDiagnostic(diagnostic);
        }

        return first is null ? null
            : ((more == 0 ? first : string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{first} (and {more} more)")) + (takes ? TakesIn : isOfOne ? "; it is of a C++20 module, which this clang does not read as it is compiled" : string.Empty), own && !takes && !isOfOne);
    }

    /// <summary>
    /// The statements of the tree's about a module that <paramref name="diagnostic"/> stands on (<see cref="CFamilyReading.StatementsOfModules"/>), whatever clang's words for it. One that takes in a module needs what a build's compiler made
    /// of it, that compiler's alone to read; and one that says what module the file is of errs where clang knows no modules, as Apple's does not. Each is what the machine lacks and no fault of the source.
    /// </summary>
    private IEnumerable<(int First, int Last, bool Takes)> OfModules(IntPtr unit, IntPtr diagnostic, string directory, IReadOnlyDictionary<string, string> laid, Lazy<IReadOnlySet<string>> macros, Dictionary<IntPtr, IReadOnlyList<(int First, int Last, bool Takes)>> taking)
    {
        library.Expansion(library.DiagnosticPlace(diagnostic), out var file, out var line, out _, out _);

        if (file == IntPtr.Zero || !IsBelow(diagnostic, directory, laid))
        {
            return [];
        }

        if (!taking.TryGetValue(file, out var lines))
        {
            taking[file] = lines = TextOf(unit, file) is { } text ? CFamilyReading.StatementsOfModules(text, macros.Value) : [];
        }

        return lines.Where(statement => statement.First <= line && line <= statement.Last);
    }

    /// <summary>The macros of the tree's files <paramref name="unit"/> was read of that write such a statement.</summary>
    private HashSet<string> MacrosTakingModules(IntPtr unit, string directory, IReadOnlyDictionary<string, string> laid)
    {
        var macros = new HashSet<string>(StringComparer.Ordinal);
        ClangLibrary.InclusionVisitor included = (file, _, _, _) =>
        {
            if (tree.Of(Named(library, file, directory), laid).Path is not null && TextOf(unit, file) is { } text)
            {
                macros.UnionWith(CFamilyReading.MacrosTakingModules(text));
            }
        };
        library.Inclusions(unit, included, IntPtr.Zero);
        GC.KeepAlive(included);
        return macros;
    }

    private CodeText? TextOf(IntPtr unit, IntPtr file)
        => library.FileContents(unit, file, out var length) is var held && held != IntPtr.Zero ? CodeText.Of(System.Text.Encoding.UTF8.GetString(Bytes(held, length))) : null;

    /// <summary>
    /// Whether <paramref name="diagnostic"/> is of what the tree writes: it stands in a file of the tree, or a note under it does,
    /// as of a library's template the tree's code asks for wrongly. One no line of the tree is said for - a header made for
    /// another clang, an option this one does not know - is of what reads the unit here.
    /// </summary>
    private bool IsOwn(IntPtr diagnostic, string directory, IReadOnlyDictionary<string, string> laid)
    {
        if (IsBelow(diagnostic, directory, laid))
        {
            return true;
        }

        var notes = library.Notes(diagnostic);

        for (uint at = 0, count = notes == IntPtr.Zero ? 0 : library.NoteCount(notes); at < count; at++)
        {
            var note = library.Note(notes, at);

            // Who takes the file in is said as a note is, and asks nothing of it.
            if (!library.Take(library.DiagnosticText(note)).StartsWith("in file included from", StringComparison.Ordinal) && IsBelow(note, directory, laid))
            {
                return true;
            }
        }

        return false;
    }

    private bool IsBelow(IntPtr diagnostic, string directory, IReadOnlyDictionary<string, string> laid)
    {
        library.Expansion(library.DiagnosticPlace(diagnostic), out var file, out _, out _, out _);
        return file != IntPtr.Zero && tree.Of(Named(library, file, directory), laid).Path is not null;
    }

    /// <summary>The name clang gives <paramref name="file"/>, whole, from the <paramref name="directory"/> the unit is compiled in, and no more: its dots are the system's to take (<see cref="ClangTreeFiles"/>).</summary>
    private static string Named(ClangLibrary library, IntPtr file, string directory) => Path.Combine(directory, library.Take(library.FileName(file)));

    /// <summary>What clang names a type by that has no name: where it stands, whole, which is this machine's.</summary>
    private static readonly Regex Closure = LinearRegex.Compile(@"\((lambda|(?:unnamed|anonymous)[^()]*?) at .*?:\d+:\d+\)");

    /// <summary>A parameter of a template where it is declared: a word after another, or after the dots of a pack, before what ends it.</summary>
    private static readonly Regex Parameter = LinearRegex.Compile(@"(?:\w\s+|\.\.\.\s*)(?<name>[A-Za-z_]\w*)\s*[,=>]");

    /// <summary>A piece of C++ text: a comment, a directive, a text, a number, a word or an opening brace, the last two in groups.</summary>
    private static readonly Regex Pieces = LinearRegex.Compile(@"//[^\n]*|#[^\n]*|/\*[\s\S]*?\*/|""(?:\\.|[^""\\\n])*""|'(?:\\.|[^'\\\n])*'|\d[\w.']*|(?<word>[A-Za-z_]\w*)|(?<brace>\{)");

    /// <summary>
    /// One walk of a unit's tree. What is left of it is kept here and never on the thread's stack, for a tree is as deep as
    /// what an agent wrote nests: libclang gives a cursor's own children alone, and nothing of it is asked within its calls.
    /// </summary>
    private sealed class Walk
    {
        private readonly ClangLibrary _library;
        private readonly ClangTreeFiles _tree;
        private readonly IntPtr _index;
        private readonly IntPtr _unit;
        private readonly ClangLibrary.Visitor _visitor;
        private readonly Dictionary<IntPtr, int> _handles = [];
        private readonly Dictionary<string, int> _paths = new(StringComparer.Ordinal);
        private readonly List<string> _files = [];
        private readonly List<string> _trees = [];
        private readonly Dictionary<string, int> _ids = new(StringComparer.Ordinal);
        private readonly List<ClangSymbol> _symbols = [];

        /// <summary>Of a symbol that is an instance's or a specialization's, the template's, among the unit's symbols.</summary>
        private readonly Dictionary<int, int> _templates = [];

        /// <summary>The column each symbol's name is at.</summary>
        private readonly List<int> _columns = [];
        private readonly HashSet<ClangDeclaration> _declarations = [];

        /// <summary>The symbols of the compiler's own functions, which stand in no file but where code declares one itself.</summary>
        private readonly HashSet<int> _builtIn = [];
        private readonly HashSet<ClangLink> _links = [];
        private readonly HashSet<ClangUnbound> _unbound = [];
        private readonly Dictionary<string, Members> _members = new(StringComparer.Ordinal);
        private readonly Dictionary<(string Type, Ran What), IReadOnlyList<(ClangLibrary.Cursor Called, ClangLinkKind Kind)>> _runs = [];

        /// <summary>Each template code writes a specialization of.</summary>
        private readonly HashSet<string> _specialized = new(StringComparer.Ordinal);

        /// <summary>By an alias, the templates it names (<see cref="NamedBy"/>).</summary>
        private readonly Dictionary<string, IReadOnlySet<string>> _named = new(StringComparer.Ordinal);

        /// <summary>The classes of the tree's the answer a library's class is goes by, by its name (<see cref="Answered"/>).</summary>
        private readonly Dictionary<string, IReadOnlyList<int>> _answered = new(StringComparer.Ordinal);

        /// <summary>What each function named comes to where the compiler makes its body (<see cref="Comparing"/>).</summary>
        private readonly Dictionary<ClangLibrary.Cursor, (IReadOnlyList<int> Types, IReadOnlyList<(ClangLibrary.Cursor Called, ClangLinkKind Kind)> Runs)> _comparing = [];

        /// <summary>The classes of the tree's a value of each class asked of lies by, by its name (<see cref="LaidBy"/>).</summary>
        private readonly Dictionary<string, IReadOnlyList<int>> _laidBy = new(StringComparer.Ordinal);

        /// <summary>Each alignment code writes, with where it stands (<see cref="Align"/>).</summary>
        private readonly List<(ClangLibrary.Cursor Cursor, int File, int Line, int Column, int Within)> _aligned = [];

        /// <summary>Each place outside an instance clang's index says the meaning of, with that.</summary>
        private readonly List<(ClangLibrary.Cursor Named, ClangLibrary.Cursor? Within, int File, int Line, int Column)> _said = [];

        /// <summary>Where in the text each of those stands.</summary>
        private readonly HashSet<(IntPtr File, uint At)> _placed = [];

        /// <summary>Each template of a type's other name and each concept: clang makes no instance of either, so no other place says what its words mean.</summary>
        private readonly List<ClangLibrary.Cursor> _bare = [];

        /// <summary>Each declaration of every other template of the tree's, and of each function of a template's class: what its head means may be in no body.</summary>
        private readonly List<ClangLibrary.Cursor> _heads = [];

        /// <summary>By where a template of the tree's is first declared, the name of each thing of the tree's the bodies of its instances mean.</summary>
        private readonly Dictionary<(IntPtr File, uint At), HashSet<string>> _covered = [];

        /// <summary>By a class, whether it holds a value of one of the graph's, or of an instance of a library's (<see cref="IsTold"/>).</summary>
        private readonly Dictionary<string, bool> _holding = new(StringComparer.Ordinal);

        /// <summary>By a range's class and whether the range may change, what a loop over it calls (<see cref="Ranging"/>).</summary>
        private readonly Dictionary<(string Type, bool IsConstant), (IReadOnlyList<ClangLibrary.Cursor> Called, IReadOnlyList<string> Open)> _ranges = [];

        /// <summary>By its name, the last definition of each macro of the unit; null until one is asked for.</summary>
        private Dictionary<string, ClangLibrary.Cursor>? _defined;

        /// <summary>By where a macro is used, its definition.</summary>
        private readonly Dictionary<(IntPtr File, uint At), ClangLibrary.Cursor> _expanded = [];

        /// <summary>By file, where each declaration of the graph's begins and ends, and which of them it stands within.</summary>
        private readonly Dictionary<IntPtr, List<ClangSpan>> _spans = [];

        /// <summary>The innermost of those around the cursor looked at; null for none.</summary>
        private ClangSpan? _span;

        /// <summary>By an enumeration, the last of its constants looked at.</summary>
        private readonly Dictionary<ClangLibrary.Cursor, int> _counted = [];

        /// <summary>By a file, each a directive of it takes in.</summary>
        private Dictionary<int, List<int>>? _included;

        /// <summary>By a file, each it takes in at any remove, itself too.</summary>
        private readonly Dictionary<int, HashSet<int>> _reached = [];

        /// <summary>Each place that names a class clang made of a template, as its index says: the walk says the template.</summary>
        private readonly List<(ClangLibrary.Cursor Class, ClangLibrary.Cursor? Within, int File, int Line, int Column)> _shaped = [];

        /// <summary>By where a name stands, each class of a template clang's index says it names, and whether what it is given depends on another template's parameters.</summary>
        private readonly Dictionary<(IntPtr File, uint At), List<(ClangLibrary.Cursor Entity, bool IsDependent)>> _indexed = [];

        /// <summary>Each constructor clang's index says runs, the declaration it does in, and where.</summary>
        private readonly List<(ClangLibrary.Cursor Called, ClangLibrary.Cursor Place, ClangLibrary.Cursor? Within, int File, int Line, int Column)> _constructed = [];

        /// <summary>Each place that uses an instance of a template's function.</summary>
        private readonly List<(string Called, int File, int Line, int Column, int Within)> _used = [];

        /// <summary>What the names of a class's value and of what it is made of end with, as no name of clang's does.</summary>
        private const string Value = " value";
        private const string Shape = " type";

        /// <summary>By an instance of a template's class, what comes with a value of it and no call names: the members it overrides others by, and what ends it.</summary>
        private readonly Dictionary<string, HashSet<string>> _born = new(StringComparer.Ordinal);

        /// <summary>The name each is held under, and how many are of one name of clang's (<see cref="NameOf"/>).</summary>
        private readonly Dictionary<ClangLibrary.Cursor, string> _names = [];
        private readonly Dictionary<string, int> _alike = new(StringComparer.Ordinal);

        /// <summary>By an instance, each thing clang's index says its code means: a constructor braces run and the class made of a template among them, which its body names nowhere so.</summary>
        private readonly Dictionary<string, HashSet<ClangLibrary.Cursor>> _meant = new(StringComparer.Ordinal);

        /// <summary>Each instance met, by clang's name of it, and what is none.</summary>
        private readonly HashSet<string> _others = new(StringComparer.Ordinal);
        private readonly Dictionary<string, ClangLibrary.Cursor> _instances = new(StringComparer.Ordinal);

        /// <summary>Each place that gives a template what depends on another's parameters.</summary>
        private readonly List<(string Template, int File, int Line, int Column)> _untold = [];

        /// <summary>The bytes of each file asked for what stands at a place of it.</summary>
        private readonly Dictionary<IntPtr, byte[]> _texts = [];

        /// <summary>The children of the cursor being visited.</summary>
        private List<ClangLibrary.Cursor> _given = [];

        /// <summary>What is left to look at, the next last: a cursor, or the way out of one looked at.</summary>
        private readonly List<Step> _steps = [];

        /// <summary>The call whose callee's name is not met yet: the first name below it bound to what it calls is that call's.</summary>
        private Called? _call;

        /// <summary>The innermost declaration of the graph's around the cursor looked at, among the unit's symbols; -1 for none.</summary>
        private int _within = -1;

        /// <summary>The member whose code is looked at; null within none.</summary>
        private ClangLibrary.Cursor? _member;

        /// <summary>Where the innermost lambda around that holds a copy of what it names begins; null within none.</summary>
        private (IntPtr File, uint At)? _copying;

        internal Walk(ClangLibrary library, ClangTreeFiles tree, IntPtr index, IntPtr unit)
        {
            (_library, _tree, _index, _unit) = (library, tree, index, unit);
            _visitor = Given;
        }

        /// <summary>What making, copying, assigning or ending a value of a type runs.</summary>
        private enum Ran
        {
            /// <summary>Its constructor of no argument.</summary>
            Default,

            /// <summary>What makes it a copy of another.</summary>
            Copy,

            /// <summary>What makes it of another it takes over: what copies, where nothing does that.</summary>
            Move,

            /// <summary>What assigns a copy of another to it.</summary>
            Assign,

            /// <summary>What assigns another it takes over to it: what assigns a copy, where nothing does that.</summary>
            MoveAssign,

            /// <summary>Its destructor.</summary>
            End,
        }

        /// <summary>Of each file, the graph's path of it; empty of one that is none of the graph's.</summary>
        internal IReadOnlyList<string> Trees => _trees;

        /// <summary>Each file the unit is read of.</summary>
        internal IReadOnlyList<string> Files()
        {
            var handles = new List<IntPtr>();
            ClangLibrary.InclusionVisitor included = (file, _, _, _) => handles.Add(file);
            _library.Inclusions(_unit, included, IntPtr.Zero);
            GC.KeepAlive(included);

            // And each an #include says, though it is read by another name already: that one may come to name another file.
            foreach (var file in handles.Concat(Inclusions().Select(directive => _library.IncludedFile(directive)).Where(file => file != IntPtr.Zero)))
            {
                _ = FileOf(file);
            }

            return _files;
        }

        /// <summary>Each <c>#include</c> of the unit.</summary>
        private List<ClangLibrary.Cursor> Inclusions() => _inclusions ??= [.. Children(_library.UnitCursor(_unit)).Where(child => child.Kind == Kinds.Inclusion)];

        private List<ClangLibrary.Cursor>? _inclusions;

        /// <summary>Of each name the unit reads a file of the graph's by that is not the file's own path, as through a link in the tree, the file.</summary>
        internal IReadOnlyDictionary<string, string> Links => _through;

        private readonly Dictionary<string, string> _through = new(StringComparer.Ordinal);

        /// <summary>What each file held as clang read it, digested; empty of one that is none of the graph's, whose standing says enough.</summary>
        internal IReadOnlyList<string> Contents()
        {
            var contents = Enumerable.Repeat(string.Empty, _files.Count).ToArray();

            foreach (var (handle, at) in _handles)
            {
                if (_trees[at].Length > 0 && _library.FileContents(_unit, handle, out var length) is var held && held != IntPtr.Zero)
                {
                    contents[at] = Turned.GetValueOrDefault(Named(_library, handle, At)).Digest ?? FileContentHash.Of(Bytes(held, length));
                }
            }

            return contents;
        }

        /// <summary>What each <c>#include</c> clang found no file for names, as it is written.</summary>
        internal IReadOnlyList<string> Missing()
            => [.. Inclusions().Where(child => _library.IncludedFile(child) == IntPtr.Zero).Select(child => _library.Take(_library.Spelling(child))).Distinct(StringComparer.Ordinal)];

        /// <summary>The directory the build compiles the unit in, which clang names a file from where it names it by no whole path.</summary>
        internal required string At { get; init; }

        /// <summary>The options the build compiles the unit with.</summary>
        internal required IReadOnlyList<string> Options { get; init; }

        /// <summary>Each directory the unit's options have clang look for headers in, whole.</summary>
        internal required IReadOnlySet<string> Included { get; init; }

        /// <summary>What each file that was turned into UTF-8 for clang holds as it stands, digested, by the name clang has of it, and whether that is UTF-8 all the same.</summary>
        internal required IReadOnlyDictionary<string, (string Digest, bool IsUtf8)> Turned { get; init; }

        /// <summary>The graph's file of each path one that is gone is laid at.</summary>
        internal required IReadOnlyDictionary<string, string> Laid { get; init; }

        /// <summary>What each file outside the graph asks for, kept from unit to unit.</summary>
        internal required Dictionary<string, IReadOnlyList<string>> AsksOutside { get; init; }

        /// <summary>
        /// Each name a file asks for by <c>__has_include</c> or <c>__has_embed</c>, found or not, as it is written - of the graph's, and of every other: clang says neither which it asked for nor what came of it.
        /// </summary>
        internal (IReadOnlyList<string> Own, IReadOnlyList<string> Outside) Asked()
        {
            return (Of(isOwn: true), Of(isOwn: false));

            IReadOnlyList<string> Of(bool isOwn)
                => [.. _handles.Where(file => _trees[file.Value].Length > 0 == isOwn).SelectMany(file => AsksOf(file.Key, file.Value)).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
        }

        /// <summary>
        /// Each path, with the file, by which an <c>#include</c> of the unit, or what asks for one, may name a file that stands no more and leads to it by a link on the way: clang finds such a file only where it is laid at that very path.
        /// </summary>
        internal IReadOnlyDictionary<string, string> Sought(ClangQuestion question)
        {
            var sought = new Dictionary<string, string>(StringComparer.Ordinal);

            if (Laid.Count == 0)
            {
                return sought;
            }

            var paths = Laid.Values.ToHashSet(StringComparer.Ordinal);
            var names = paths.Select(NameOf).ToHashSet(StringComparer.OrdinalIgnoreCase);
            List<string> named = [.. Inclusions().Select(child => _library.Take(_library.Spelling(child)))
                .Concat(_handles.SelectMany(file => AsksOf(file.Key, file.Value))).Where(name => names.Contains(NameOf(name))).Distinct(StringComparer.Ordinal)];

            if (named.Count == 0)
            {
                return sought;
            }

            // Where one is looked for: the directories the build names, and the folder of the file that includes it - for Visual Studio's targets, of each on the way to that one too.
            var folders = question.Included()
                .Concat(_handles.Keys.Select(file => Path.GetDirectoryName(Named(_library, file, At)) ?? At))
                .Distinct(StringComparer.Ordinal).ToList();

            // The system takes a link before a '..' after it, and clang's overlay takes the text alone: laid at its text made whole, and told with the file, which that text may not lead to.
            foreach (var spelt in named.SelectMany(name => folders.Select(folder => Path.Combine(folder, name))))
            {
                // Where another file stands at that text, laying this one there would hide it.
                if (_tree.Of(spelt) is { Stands: false, Path: { } path } && paths.Contains(path) && Path.GetFullPath(spelt) is var at && !_tree.Of(at).Stands)
                {
                    _ = sought.TryAdd(at, path);
                }
            }

            return sought;

            static string NameOf(string path) => path[(path.LastIndexOfAny(['/', '\\']) + 1)..];
        }

        private IReadOnlyList<string> AsksOf(IntPtr handle, int at)
        {
            var isOwn = _trees[at].Length > 0;

            if (!isOwn && AsksOutside.TryGetValue(_files[at], out var known))
            {
                return known;
            }

            IReadOnlyList<string> asks = _library.FileContents(_unit, handle, out var length) is var held && held != IntPtr.Zero
                ? [.. AsksFor.Matches(System.Text.Encoding.UTF8.GetString(Bytes(held, length))).Select(match => match.Groups[1].Value)]
                : [];
            return isOwn ? asks : AsksOutside[_files[at]] = asks;
        }

        private static readonly System.Text.RegularExpressions.Regex AsksFor = LinearRegex.Compile("__has_(?:include(?:_next)?|embed)[ \\t]*\\([ \\t]*[\"<]([^\">\\r\\n]+)[\">]");

        internal ClangUnit Read()
        {
            _ = Files();
            Index();
            Below(_library.UnitCursor(_unit));

            while (_steps.Count > 0)
            {
                var step = _steps[^1];
                _steps.RemoveAt(_steps.Count - 1);

                if (step.Out is { } left)
                {
                    Leave(left);
                }
                else
                {
                    Look(step.Cursor, step.Parent, step.Leads);
                }
            }

            Construct();
            Align();
            Close();
            var (instances, uses) = Run();
            Tell();

            Macros();
            _unbound.UnionWith(_untold.Where(use => _specialized.Contains(use.Template)).Select(use => new ClangUnbound(use.File, use.Line, use.Column, ClangUnboundKind.Specialized, string.Empty)));
            _unbound.UnionWith(_handles.Where(file => _trees[file.Value].Length > 0 && Turned.GetValueOrDefault(Named(_library, file.Key, At)).IsUtf8).Select(file => new ClangUnbound(file.Value, 1, 1, ClangUnboundKind.Charset, string.Empty)));

            return Settled(instances, uses);
        }

        /// <summary>
        /// Takes from clang's index of the unit what its walk does not say: which constructor each item of braces runs, for the walk gives braces as
        /// they are written and the index as clang understood them; and which specialization each name of a template is of, of which the walk says the template.
        /// </summary>
        private void Index()
        {
            var action = _library.CreateAction(_index);

            // Clang tells all that stands in one function one after another.
            ClangLibrary.Cursor? around = null;
            string? holder = null;
            var isMade = false;
            ClangLibrary.IndexReference told = (_, at) =>
            {
                var reference = System.Runtime.InteropServices.Marshal.PtrToStructure<ClangLibrary.Indexed>(at);
                _library.IndexedAt(reference.Place, IntPtr.Zero, out var handle, out var line, out var column, out var offset);

                if (reference.Entity == IntPtr.Zero)
                {
                    return;
                }

                var entity = System.Runtime.InteropServices.Marshal.PtrToStructure<ClangLibrary.IndexedEntity>(reference.Entity).Cursor;
                ClangLibrary.Cursor? parent = reference.Parent == IntPtr.Zero ? null : System.Runtime.InteropServices.Marshal.PtrToStructure<ClangLibrary.IndexedEntity>(reference.Parent).Cursor;

                // What an instance runs is told of each use of it (Run), wherever it is written.
                if (parent != around)
                {
                    (around, holder) = (parent, parent is { } held ? Hold(held) : null);

                    // Its fields the compiler compares, and no code names there (Children).
                    isMade = parent is { Kind: Kinds.Function } function && MadeBody(function, All(function)) is not null;
                }

                if (holder is not null)
                {
                    if (_library.Referenced(reference.Cursor) is var meant)
                    {
                        (_meant.TryGetValue(holder, out var all) ? all : _meant[holder] = []).Add(_library.IsNull(meant) == 0 ? meant : entity);
                    }

                    return;
                }

                if (isMade || !_handles.TryGetValue(handle, out var file) || _trees[file].Length == 0)
                {
                    return;
                }

                _placed.Add((handle, offset));
                _said.Add((_library.Referenced(reference.Cursor) is var one && _library.IsNull(one) == 0 && one.Kind != Kinds.OverloadedRef ? one : entity, parent, file, (int)line, (int)column));

                if (entity.Kind == Kinds.Constructor || entity.Kind == Kinds.FunctionTemplate)
                {
                    _constructed.Add((entity, reference.Cursor, parent, file, (int)line, (int)column));
                }
                else if (entity.Kind is Kinds.Struct or Kinds.Class or Kinds.Union or Kinds.ClassTemplate or Kinds.PartialSpecialization)
                {
                    if (_library.Referenced(reference.Cursor) is var named && IsInstanceOfClass(named))
                    {
                        _shaped.Add((named, parent, file, (int)line, (int)column));
                    }

                    (_indexed.TryGetValue((handle, offset), out var said) ? said : _indexed[(handle, offset)] = []).Add((entity, reference.Cursor.Kind == Kinds.TemplateRef));
                }
            };

            try
            {
                _library.IndexUnit(action, _unit, told);
            }
            finally
            {
                _library.DisposeAction(action);
            }
        }

        /// <summary>Links each constructor clang's index says to where it runs, with what that runs: those the walk gave a call of are linked so already.</summary>
        private void Construct()
        {
            foreach (var (called, place, parent, file, line, column) in _constructed)
            {
                if (called.Kind == Kinds.FunctionTemplate && _library.TemplatedKind(called) != Kinds.Constructor)
                {
                    continue;
                }

                _within = parent is { } around ? SymbolOf(around) : -1;
                var made = MadeOf(called);

                if (SymbolOf(called) is var symbol and >= 0)
                {
                    _links.Add(new(file, line, column, ClangLinkKind.Call, symbol, _within));
                }

                Runs(called, made, file, line, column, _within);
                Use(_library.Referenced(place), file, line, column);
            }

            foreach (var (type, parent, file, line, column) in _shaped)
            {
                _used.Add((Shaped(type), file, line, column, parent is { } around ? SymbolOf(around) : -1));
            }

            _within = -1;
        }

        /// <summary>
        /// Links each alignment code writes to what its words name, which clang's library gives no cursor of: the one declaration of the graph's in the unit a word may be of; one of
        /// several is marked, for nothing here says which.
        /// </summary>
        private void Align()
        {
            if (_aligned.Count == 0)
            {
                return;
            }

            var declared = Work.Each(_declarations).Select(declaration => declaration.Symbol).Distinct()
                .Where(symbol => _symbols[symbol].Kind is ClangSymbolKind.Type or ClangSymbolKind.Value or ClangSymbolKind.Function).ToLookup(symbol => _symbols[symbol].Name, StringComparer.Ordinal);

            foreach (var (cursor, file, line, column, within) in _aligned)
            {
                var extent = _library.Extent(cursor);
                _library.Expansion(_library.Start(extent), out var handle, out _, out _, out var start);
                _library.Expansion(_library.End(extent), out var ends, out _, out _, out var end);

                if (handle != ends || end <= start || TextOf(handle) is not { } text || text.Length < end)
                {
                    continue;
                }

                foreach (var word in Pieces.Matches(System.Text.Encoding.Latin1.GetString(text, (int)start, Closed(text, (int)end) - (int)start)).Where(piece => piece.Groups["word"].Success).Select(piece => piece.Value).Distinct(StringComparer.Ordinal))
                {
                    Work.Step();

                    switch (declared[word].Take(2).ToList())
                    {
                        case [var only]:
                            _links.Add(new(file, line, column, ClangLinkKind.Use, only, within));

                            if (_symbols[only].Kind == ClangSymbolKind.Type)
                            {
                                _links.Add(new(file, line, column, ClangLinkKind.Layout, only, within));
                            }

                            break;

                        case { Count: > 1 }:
                            _unbound.Add(new(file, line, column, ClangUnboundKind.Dependent, word));
                            break;

                        default:
                            break;
                    }
                }
            }

            // Clang says an alignas stands where its word does alone, so what is in the round brackets after it is found from there.
            static int Closed(byte[] text, int end)
            {
                var at = end;

                while (at < text.Length && text[at] is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n')
                {
                    Work.Step();
                    at++;
                }

                for (var open = 0; at < text.Length; at++)
                {
                    Work.Step();
                    open += text[at] == '(' ? 1 : text[at] == ')' ? -1 : 0;

                    if (open <= 0)
                    {
                        return open == 0 && text[at] == ')' ? at + 1 : end;
                    }
                }

                return end;
            }
        }

        /// <summary>Whether a word after <paramref name="before"/> names what something else holds.</summary>
        private static bool IsMember(ReadOnlySpan<char> before)
        {
            before = before.TrimEnd();
            return before.EndsWith("::", StringComparison.Ordinal) || before.EndsWith("->", StringComparison.Ordinal) || (before.EndsWith('.') && !before.EndsWith("...", StringComparison.Ordinal));
        }

        /// <summary>Whether <paramref name="cursor"/> is a declaration of a template with instances - a class's, a function's, a variable's - or of a function of a template's class.</summary>
        private bool IsHeaded(ClangLibrary.Cursor cursor)
        {
            if (cursor.Kind is Kinds.FunctionTemplate or Kinds.ClassTemplate or Kinds.PartialSpecialization || IsTemplatedVariable(cursor))
            {
                return true;
            }

            var around = Callable.Contains(cursor.Kind) ? _library.ParentOf(cursor) : cursor;

            while (around.Kind is Kinds.Struct or Kinds.Class or Kinds.Union && Callable.Contains(cursor.Kind))
            {
                around = _library.ParentOf(around);
            }

            return Callable.Contains(cursor.Kind) && around.Kind is Kinds.ClassTemplate or Kinds.PartialSpecialization;
        }

        /// <summary>Whether the file <paramref name="from"/> is <paramref name="file"/> or takes it in, at any remove, by the directives clang says of the unit: each by its place among the unit's files, for clang may hold one file under two handles.</summary>
        private bool Reaches(int from, int file)
        {
            if (from == file)
            {
                return true;
            }

            if (_included is null)
            {
                _included = [];

                foreach (var directive in Inclusions())
                {
                    if (Written(directive).File is var handle && handle != IntPtr.Zero && _library.IncludedFile(directive) is var taken && taken != IntPtr.Zero)
                    {
                        var holder = FileOf(handle);
                        (_included.TryGetValue(holder, out var held) ? held : _included[holder] = []).Add(FileOf(taken));
                    }
                }
            }

            if (!_reached.TryGetValue(from, out var reached))
            {
                reached = _reached[from] = [from];
                var left = new Queue<int>([from]);

                while (left.TryDequeue(out var next))
                {
                    foreach (var taken in (_included.GetValueOrDefault(next) ?? []).Where(reached.Add))
                    {
                        left.Enqueue(taken);
                    }
                }
            }

            return reached.Contains(file);
        }

        /// <summary>
        /// Marks, by its name, each word that clang names nothing at and no instance covers: of another name's template and a concept, of which clang makes none,
        /// each; of the head of each other - its parameters' defaults, what it requires - those no instance's body means where they stand past its name - before that no body says any -, whether the head is what keeps it from having one or not.
        /// </summary>
        private void Tell()
        {
            var linked = _links.Select(link => (link.File, link.Line, link.Column)).ToHashSet();
            var marks = new HashSet<ClangUnbound>();

            foreach (var bare in _bare)
            {
                Words(bare, isHead: false, []);
            }

            foreach (var template in Work.Each(_heads))
            {
                Words(template, isHead: true, _covered.GetValueOrDefault(Written(template.Kind == Kinds.Unexposed ? template : _library.Canonical(template))) ?? []);
            }

            _unbound.UnionWith(marks);

            void Words(ClangLibrary.Cursor template, bool isHead, HashSet<string> covered)
            {
                var (file, _, _) = PlaceOf(template);
                var name = Written(template);
                var extent = _library.Extent(template);
                _library.Expansion(_library.Start(extent), out var handle, out var line, out var column, out var start);
                _library.Expansion(_library.End(extent), out var ends, out _, out _, out var end);
                var known = new HashSet<uint> { name.At };

                // Its own, and no member's.
                var parameters = Children(template).Where(child => child.Kind is Kinds.Parameter or Kinds.TypeParameter or Kinds.ValueParameter or Kinds.TemplateParameter)
                    .Select(child => _library.Take(_library.Spelling(child))).ToHashSet(StringComparer.Ordinal);
                var left = new Stack<ClangLibrary.Cursor>(Children(template));
                var isClass = isHead && template.Kind is Kinds.ClassTemplate or Kinds.PartialSpecialization;

                while (left.TryPop(out var below))
                {
                    var at = Written(below);

                    if (isHead && below.Kind == Kinds.Compound)
                    {
                        // The body of a function: its instances are gone through.
                        _library.Expansion(_library.Start(_library.Extent(below)), out var body, out _, out _, out var opens);
                        end = body == handle && opens >= start ? Math.Min(end, opens) : end;
                        continue;
                    }

                    // One of several functions, which its arguments say, is named by none.
                    if (at.File == handle && (Naming.Contains(below.Kind) || below.Kind == Kinds.NamespaceRef ? _library.Referenced(below) is var means && _library.IsNull(means) == 0 && means.Kind != Kinds.OverloadedRef : !IsExpression(below)))
                    {
                        _ = known.Add(at.At);
                    }

                    foreach (var child in Children(below))
                    {
                        left.Push(child);
                    }
                }

                // Written by a macro, it has no text of its own.
                if (file < 0 || handle != name.File || ends != handle || end <= start || TextOf(handle) is not { } held || held.Length < end)
                {
                    return;
                }

                // By bytes, as clang counts.
                var text = System.Text.Encoding.Latin1.GetString(held, (int)start, (int)(end - start));
                var last = 0;

                // Of a variable's template clang's library gives no parameter.
                if (template.Kind == Kinds.Unexposed && name.At > start)
                {
                    parameters.UnionWith(Parameter.Matches(text[..(int)Math.Min(name.At - start, (uint)text.Length)]).Select(match => match.Groups["name"].Value));
                }

                foreach (Match piece in Pieces.Matches(text))
                {
                    for (; last < piece.Index; last++)
                    {
                        (line, column) = text[last] == '\n' ? (line + 1, 1u) : (line, column + 1);
                    }

                    var offset = start + (uint)piece.Index;

                    if (isClass && piece.Groups["brace"].Success && offset > name.At)
                    {
                        break;
                    }

                    if (piece.Groups["word"].Success && !CFamilyPaths.Keywords.Contains(piece.Value) && piece.Value is not ("nullptr" or "true" or "false" or "this") && !(offset > name.At && covered.Contains(piece.Value)) && !(parameters.Contains(piece.Value) && !IsMember(text.AsSpan(0, piece.Index))) && !known.Contains(offset)
                        && !_placed.Contains((handle, offset)) && !linked.Contains((file, (int)line, (int)column)))
                    {
                        _ = marks.Add(new(file, (int)line, (int)column, ClangUnboundKind.Dependent, piece.Value));
                    }
                }
            }
        }

        /// <summary>
        /// Links each place clang's index says the meaning of and the walk neither linked nor marked, so that none is lost whatever the walk gives no name of:
        /// a member of a template's class named by the template's parameter, which clang finds in the template.
        /// </summary>
        private void Close()
        {
            int Base(int symbol)
            {
                while (symbol >= 0 && _templates.TryGetValue(symbol, out var template))
                {
                    symbol = template;
                }

                return symbol;
            }

            var linked = _links.Select(link => (link.File, link.Line, Base(link.Symbol))).ToHashSet();
            var marked = _unbound.Select(place => (place.File, place.Line, place.Column)).ToHashSet();

            foreach (var (named, around, file, line, column) in _said)
            {
                if ((!Declared.Contains(named.Kind) && !IsTemplatedVariable(named)) || IsClosures(named) || marked.Contains((file, line, column)) || SymbolOf(MadeOf(named) ?? named) is not (var symbol and >= 0))
                {
                    continue;
                }

                // A class names itself where it declares its constructor or its destructor, which clang tells of either.
                var from = around is { } within ? SymbolOf(within) : -1;
                var isOwn = around is { } holder && (Base(SymbolOf(holder)) == Base(symbol) || Base(SymbolOf(_library.ParentOf(holder))) == Base(symbol));

                // An item of braces that a constructor the compiler makes makes: what that one runs no word says, whatever else the line names of the type.
                if (!isOwn && named.Kind == Kinds.Constructor)
                {
                    Runs(named, MadeOf(named), file, line, column, from);
                }

                if (!isOwn && linked.Add((file, line, Base(symbol))))
                {
                    _links.Add(new(file, line, column, ClangLinkKind.Use, symbol, from));
                    Use(named, file, line, column);
                }
            }
        }

        /// <summary>
        /// Clang's name of <paramref name="cursor"/> where it is an instance of a template's function, or of its variable, held under it; null of any other. One of a class that a
        /// value of the class brings with it - what overrides another, what ends it - is told of the class too, for a library calls it by a name that is not its.
        /// </summary>
        private string? Hold(ClangLibrary.Cursor cursor)
        {
            if (!Callable.Contains(cursor.Kind) && cursor.Kind is not (Kinds.Variable or Kinds.TypeAlias or Kinds.Typedef or Kinds.EnumConstant) && !IsTemplatedVariable(cursor))
            {
                return null;
            }

            var id = NameOf(cursor);

            if (_instances.ContainsKey(id))
            {
                return id;
            }

            if (_others.Contains(id))
            {
                return null;
            }

            if (!IsInstance(cursor))
            {
                _ = _others.Add(id);
                return null;
            }

            _instances[id] = cursor;

            if (cursor.Kind == Kinds.Destructor || (cursor.Kind == Kinds.Method && _library.IsVirtual(cursor) != 0))
            {
                var type = NameOf(_library.ParentOf(cursor));
                _ = (_born.TryGetValue(type, out var born) ? born : _born[type] = new(StringComparer.Ordinal)).Add(id);
            }

            return id;
        }

        /// <summary>
        /// The name <paramref name="cursor"/> is held under: clang's own, whatever names it. Clang makes none of an instance given a value of a class, and one name of
        /// several given types that have none: each of those is told apart by its order in the unit.
        /// </summary>
        private string NameOf(ClangLibrary.Cursor cursor)
        {
            var one = _library.Canonical(cursor);

            if (_names.TryGetValue(one, out var known))
            {
                return known;
            }

            var id = _library.Take(_library.Symbol(one));
            id = id.Length > 0 ? id : $"{_library.Take(_library.DisplayName(one))} of {_library.Take(_library.Symbol(_library.Template(one)))}";
            var count = _alike[id] = _alike.GetValueOrDefault(id) + 1;
            return _names[one] = count == 1 ? id : string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{id} {count}");
        }

        /// <summary>The instances <paramref name="called"/> leads to where it is named: itself; of a class, what it is made of; with a constructor, the class it makes a value of (<see cref="_born"/>).</summary>
        private IEnumerable<string> LedBy(ClangLibrary.Cursor called)
        {
            if (Hold(called) is { } id)
            {
                yield return id;
            }

            if (called.Kind == Kinds.Constructor)
            {
                yield return Born(_library.ParentOf(called));
            }
            else if (IsInstanceOfClass(called))
            {
                yield return Shaped(called);
            }
        }

        /// <summary>The name a value of the class <paramref name="type"/> is gone through under, no function's.</summary>
        private string Born(ClangLibrary.Cursor type)
        {
            var id = $"{NameOf(type)}{Value}";
            _ = _instances.TryAdd(id, type);
            return id;
        }

        /// <summary>The name what the class <paramref name="type"/> is made of - its bases, its fields - is gone through under.</summary>
        private string Shaped(ClangLibrary.Cursor type)
        {
            var id = $"{NameOf(type)}{Shape}";
            _ = _instances.TryAdd(id, type);
            return id;
        }

        /// <summary>Notes the instances of templates that <paramref name="called"/>, called where it stands, leads to; nothing of any other.</summary>
        private void Use(ClangLibrary.Cursor called, int file, int line, int column)
            => _used.AddRange(LedBy(called).Select(id => (id, file, line, column, _within)));

        /// <summary>
        /// The instances of templates the unit's places lead to that come to the tree's own code: `EXPECT_EQ(a, b)` to the instance of the framework's template
        /// that compares the two, and that to their operator. Each is one by clang's own name of it, with its arguments, so what another instance of the
        /// template runs is none of it; its body is gone through once, and what it runs and which instances it calls is told of it alone, however many
        /// places use it and whatever calls whatever in a ring. One that comes to nothing of the tree's is left out.
        /// </summary>
        private (List<ClangInstance> Instances, List<ClangInstanceUse> Uses) Run()
        {
            var said = _links.Select(link => (link.Within, link.Symbol)).ToHashSet();
            var bodies = new Dictionary<string, Body>(StringComparer.Ordinal);
            Reach(_used.Select(use => use.Called));

            // One a source makes for others, which its template is declared for and written in no file they take in, is named by them as the template: it is that template's
            // own, whatever of the source's leads to it too. So is one no place leads to.
            foreach (var id in _instances.Keys.ToList())
            {
                if (_instances[id] is var asked && PatternOf(asked) is { } pattern && PlaceOf(pattern) is { File: >= 0 } at && SymbolOf(pattern) is var within and >= 0
                    && (!bodies.ContainsKey(id) || !Reaches(PlaceOf(_library.Canonical(pattern)).File, at.File)))
                {
                    _used.Add((id, at.File, at.Line, at.Column, within));
                    Reach([id]);
                }
            }

            // What leads to one that runs code of the tree's, from those back.
            var before = Work.Each(bodies).SelectMany(body => body.Value.Next.Select(next => (next, body.Key))).ToLookup(pair => pair.next, pair => pair.Key, StringComparer.Ordinal);
            var places = new Dictionary<string, int>(StringComparer.Ordinal);
            var left = new Queue<string>(bodies.Where(body => body.Value.Own.Count + body.Value.Open.Count + body.Value.Measured.Count > 0).Select(body => body.Key));

            while (left.TryDequeue(out var id))
            {
                if (places.TryAdd(id, places.Count))
                {
                    foreach (var one in before[id])
                    {
                        left.Enqueue(one);
                    }
                }
            }

            return (
                [.. places.Keys.Select(id => Told(id, bodies[id]))],
                [.. _used.Where(use => places.ContainsKey(use.Called)).Select(use => new ClangInstanceUse(use.File, use.Line, use.Within, places[use.Called])).Distinct()]);

            void Reach(IEnumerable<string> from)
            {
                var ahead = new Queue<string>(from);

                while (ahead.TryDequeue(out var id))
                {
                    if (!bodies.ContainsKey(id))
                    {
                        Work.Step();
                        var body = bodies[id] = BodyOf(id);

                        foreach (var next in body.Next)
                        {
                            ahead.Enqueue(next);
                        }
                    }
                }
            }

            ClangInstance Told(string id, Body body)
            {
                var at = _instances[id];
                var names = new List<string>();

                for (var around = at; _library.ParentOf(around) is var holds && _library.IsNull(holds) == 0; around = holds)
                {
                    names.Add(Closure.Replace(_library.Take(Callable.Contains(around.Kind) ? _library.Spelling(around) : _library.DisplayName(around)), "($1)"));
                }

                names.Reverse();

                // Of what only its own file sees, two files may give one name.
                return new(_library.Linkage(at) is 2 or 3 ? $"{id}@{PathOf(_library.Canonical(at))}" : id, string.Join("::", names.Where(name => name.Length > 0)), _library.Take(_library.Spelling(at)), [.. body.Own], [.. body.Next.Where(places.ContainsKey).Select(next => places[next])], [.. body.Open.Order(StringComparer.Ordinal)], [.. body.Measured]);
            }

            Body BodyOf(string instance)
            {
                var at = _instances[instance];
                var body = new Body([], new(StringComparer.Ordinal), new(StringComparer.Ordinal), []);
                var led = new List<ClangLibrary.Cursor>();
                var several = new HashSet<string>(StringComparer.Ordinal);
                var isTrees = PlaceOf(at).File >= 0;

                if (at.Kind is not (Kinds.Struct or Kinds.Class or Kinds.Union or Kinds.ClassTemplate or Kinds.PartialSpecialization))
                {
                    var pattern = PatternOf(at) is { } from ? SymbolOf(from) : -1;
                    var written = _library.Definition(at) is var whole && _library.IsNull(whole) == 0 ? whole : at;
                    Runs(Framed(written));
                    body.Measured.UnionWith(Compared(at));
                    Through(written, pattern);

                    foreach (var meant in Work.Each(_meant.GetValueOrDefault(instance) ?? []))
                    {
                        Lead(meant, pattern);
                    }

                    // The compiler is asked to write it: what that runs no code says.
                    if (at.Kind is Kinds.Constructor or Kinds.Destructor || (at.Kind == Kinds.Method && IsAssignment(at)))
                    {
                        Runs(_library.IsDefaulted(at) != 0 ? RunOf(_library.ParentOf(at), AsksOf(at), []) : []);
                    }

                    Cover(at);

                    // Which of several functions is meant is said by the expression around their name; of one that says none, the name is told.
                    if (several.Count > 0)
                    {
                        body.Open.UnionWith(several.Except(led.Select(one => _library.Take(_library.Spelling(one))), StringComparer.Ordinal));
                    }

                    return body;
                }

                if (instance.EndsWith(Shape, StringComparison.Ordinal))
                {
                    foreach (var part in Held(_library.VisitBases, at).Concat(Held(_library.VisitFields, at)))
                    {
                        Through(part, -1);
                    }

                    Cover(at);
                    return body;
                }

                // Asked of the class, each function of it is held, and those a value brings are told of it.
                foreach (var member in Held(_library.VisitMethods, at))
                {
                    _ = Hold(member);
                }

                foreach (var born in _born.GetValueOrDefault(NameOf(at)) ?? [])
                {
                    _ = body.Next.Add(born);

                    // No call names it, so nothing else leads to what the template writes there.
                    if (PatternOf(_instances[born]) is { } written && PlaceOf(written).File >= 0 && SymbolOf(written) is var symbol and >= 0)
                    {
                        _ = body.Own.Add(symbol);
                    }
                }

                // A value holds one of each base and each field, which no word may say; of a class code writes, its own code says what those are.
                body.Next.UnionWith(Held(_library.VisitBases, at).Select(from => ClassOf(_library.Type(from))).OfType<ClangLibrary.Cursor>()
                    .Concat(Held(_library.VisitFields, at).Select(field => ClassOf(_library.Type(field))).OfType<ClangLibrary.Cursor>()).Select(Born));

                if (IsInstanceOfClass(at))
                {
                    _ = body.Next.Add(Shaped(at));
                }

                return body;

                void Cover(ClangLibrary.Cursor one)
                {
                    // A variable's template clang says nowhere: its instance stands where it does.
                    if (one.Kind is Kinds.TypeAlias or Kinds.Typedef or Kinds.EnumConstant || (PatternOf(one) ?? (one.Kind == Kinds.Unexposed ? one : null)) is not { } template || PlaceOf(template).File < 0)
                    {
                        return;
                    }

                    var key = one.Kind == Kinds.Unexposed ? Written(template) : Written(_library.Canonical(template));
                    var names = _covered.TryGetValue(key, out var held) ? held : _covered[key] = new(StringComparer.Ordinal);
                    names.UnionWith(led.Where(named => PlaceOf(named).File >= 0).Select(named => _library.Take(_library.Spelling(named))));
                }

                void Runs(IEnumerable<(ClangLibrary.Cursor Called, ClangLinkKind Kind)> runs)
                {
                    foreach (var (called, _) in runs)
                    {
                        body.Next.UnionWith(LedBy(called));
                        body.Own.UnionWith(PlaceOf(called).File >= 0 && SymbolOf(called) is var symbol and >= 0 ? [symbol] : []);
                    }
                }

                // Every place below it, each told once.
                void Through(ClangLibrary.Cursor whole, int pattern)
                {
                    var left = new Stack<(ClangLibrary.Cursor, (IntPtr, uint)?)>([(whole, null)]);

                    while (left.TryPop(out var one))
                    {
                        var (above, copying) = one;

                        foreach (var child in Children(above))
                        {
                            Work.Step();
                            var (copies, holder) = child.Kind == Kinds.Lambda ? Holding(child, whole) : (false, null);
                            left.Push((child, copies ? Written(child) : copying));
                            Runs(holder is { } held ? RunBy(held, Ran.Copy) : child.Kind == Kinds.NameUse ? Captured(child, copying) : []);
                            Runs(child.Kind == Kinds.Lambda ? Framed(child) : []);
                            body.Measured.UnionWith(Measured(child, above, at, isTrees));

                            if (child.Kind == Kinds.RangeFor)
                            {
                                var (called, open) = Ranging(child);
                                Runs(called.Select(one => (one, ClangLinkKind.Call)));
                                body.Open.UnionWith(open);
                            }
                            else if (child.Kind == Kinds.InitializerList)
                            {
                                body.Next.UnionWith(ClassOf(_library.Type(child)) is { } made ? [Born(made)] : []);
                                Runs(Copied(child));
                            }
                            else if (child.Kind == Kinds.Unexposed)
                            {
                                body.Own.UnionWith(TakenApart(child));
                            }

                            // A using names several and means none.
                            if (Naming.Contains(child.Kind) && above.Kind != Kinds.Using)
                            {
                                Lead(_library.Referenced(child), pattern);
                            }
                        }
                    }
                }

                // What it names is one of the library's own, the instance's alone, the template's to say, linked - or open, whose name is told: nothing falls between.
                void Lead(ClangLibrary.Cursor called, int pattern)
                {
                    if (_library.IsNull(called) != 0)
                    {
                        return;
                    }

                    if (called.Kind == Kinds.OverloadedRef)
                    {
                        _ = several.Add(_library.Take(_library.Spelling(called)));
                        return;
                    }

                    led.Add(called);

                    var (types, runs) = Comparing(called);
                    body.Measured.UnionWith(types);
                    Runs(runs);
                    body.Next.UnionWith(LedBy(called));

                    if (MadeOf(called) is { } type)
                    {
                        Runs(RunBy(type, AsksOf(called)));
                        return;
                    }

                    if (PlaceOf(called).File < 0 || Own.Contains(called.Kind) || IsClosures(called) || (called.Kind is Kinds.Variable or Kinds.Unexposed && _library.Linkage(called) <= 1))
                    {
                        return;
                    }

                    if (RunIn(called, pattern, said) is { } run)
                    {
                        body.Own.UnionWith(run);
                    }
                    else if (_library.Take(_library.Spelling(called)) is { Length: > 0 } name)
                    {
                        _ = body.Open.Add(name);
                    }
                }
            }
        }

        /// <summary>What an instance's code comes to.</summary>
        /// <param name="Own">What it names of the tree's, but what its template is linked to.</param>
        /// <param name="Next">The instances it leads to.</param>
        /// <param name="Open">The name of each other thing of the tree's it means: what nothing here says which it is.</param>
        /// <param name="Measured">The types of the tree's whose layout it goes by.</param>
        private sealed record Body(HashSet<int> Own, HashSet<string> Next, HashSet<string> Open, HashSet<int> Measured);

        /// <summary>
        /// What the name of <paramref name="called"/>, the tree's, in an instance of <paramref name="pattern"/> is linked to: it.
        /// Nothing where the template itself is linked to it: whoever uses the instance reaches that by it. Null where the graph holds no such thing.
        /// </summary>
        private IEnumerable<int>? RunIn(ClangLibrary.Cursor called, int pattern, HashSet<(int Within, int Symbol)> said)
        {
            return !Declared.Contains(called.Kind) && !IsTemplatedVariable(called) ? null
                : SymbolOf(called) is not (var symbol and >= 0) ? null
                : pattern >= 0 && (said.Contains((pattern, symbol)) || (PatternOf(called) is { } made && said.Contains((pattern, SymbolOf(made))))) ? [] : [symbol];
        }

        /// <summary>Whether <paramref name="cursor"/> is one clang made of a template (<see cref="PatternOf"/>); a variable's own template, which clang says no template of, is told by its name's arguments, and what a class declares - an alias, an enumerator - by the class.</summary>
        private bool IsInstance(ClangLibrary.Cursor cursor) => cursor.Kind switch
            {
                Kinds.Unexposed => _library.Take(_library.Symbol(cursor)).Contains(">#", StringComparison.Ordinal),
                Kinds.TypeAlias or Kinds.Typedef => IsInstanceOfClass(_library.ParentOf(cursor)),
                Kinds.EnumConstant => IsInstanceOfClass(_library.ParentOf(_library.ParentOf(cursor))),
                _ => PatternOf(cursor) is not null,
            };

        /// <summary>Whether the class <paramref name="cursor"/> is one clang made of a template, and no specialization code writes.</summary>
        private bool IsInstanceOfClass(ClangLibrary.Cursor cursor)
            => cursor.Kind is Kinds.Struct or Kinds.Class or Kinds.Union && PatternOf(cursor) is not null;

        /// <summary>
        /// The template the function or the variable <paramref name="cursor"/> is made of, whose body is its own; null of any other, a specialization code writes among
        /// them, which has a body of its own. The bodies are what is held together, for a template may be declared in one place and written in another; and
        /// a template's member that is one too is made of its class's first, which holds no body.
        /// </summary>
        private ClangLibrary.Cursor? PatternOf(ClangLibrary.Cursor cursor)
        {
            var body = Whole(cursor);

            if (_library.IsNull(body) != 0)
            {
                return null;
            }

            for (var template = _library.Template(cursor); _library.IsNull(template) == 0; template = _library.Template(template))
            {
                if (Whole(template) is var pattern && _library.IsNull(pattern) == 0)
                {
                    return Written(pattern) == Written(body) ? pattern : null;
                }
            }

            return null;

            // A constant of a class may be given its value where it is declared, and defined nowhere; and what the compiler is asked to write has no body but that word.
            ClangLibrary.Cursor Whole(ClangLibrary.Cursor one)
                => _library.Definition(one) is var held && _library.IsNull(held) != 0 && (one.Kind == Kinds.Variable || (Callable.Contains(one.Kind) && _library.IsDefaulted(one) != 0)) ? one : held;
        }

        /// <summary>
        /// The unit, each place bound to what the tree declares: an instance of a template that no code writes is what the template
        /// writes - by clang's own word where it says of what, else by where clang says it is written, which is where the template writes it.
        /// </summary>
        private ClangUnit Settled(IReadOnlyList<ClangInstance> instances, IReadOnlyList<ClangInstanceUse> uses)
        {
            var declared = _declarations.Select(declaration => declaration.Symbol).ToHashSet();
            var written = _declarations.ToLookup(declaration => (declaration.File, declaration.Line, declaration.Column), declaration => declaration.Symbol);
            var settled = new int[_symbols.Count];
            var kept = new List<ClangSymbol>();
            Array.Fill(settled, -1);

            int Final(int symbol)
            {
                var at = symbol;

                while (!declared.Contains(at) && _templates.TryGetValue(at, out var template))
                {
                    at = template;
                }

                if (declared.Contains(at))
                {
                    return at;
                }

                var said = _symbols[symbol];
                return written[(said.File, said.Line, _columns[symbol])].Where(other => _symbols[other].Kind == said.Kind && _symbols[other].Name == said.Name).DefaultIfEmpty(symbol).First();
            }

            int Settle(int symbol)
            {
                if (symbol < 0)
                {
                    return -1;
                }

                var at = Final(symbol);

                if (settled[at] < 0)
                {
                    settled[at] = kept.Count;
                    kept.Add(_symbols[at]);

                    // A type is held before the constructor that makes it is done with, and never the other way.
                    kept[settled[at]] = _symbols[at] with { Of = Settle(_symbols[at].Of), File = _builtIn.Contains(at) && !declared.Contains(at) ? -1 : _symbols[at].File };
                }

                return settled[at];
            }

            var declarations = _declarations.Select(declaration => declaration with { Symbol = Settle(declaration.Symbol) }).ToList();
            var links = _links.Select(link => link with { Symbol = Settle(link.Symbol), Within = Settle(link.Within) }).Distinct().ToList();
            var ran = instances.Select(instance => instance with { Runs = [.. instance.Runs.Select(Settle).Distinct()], Measures = [.. instance.Measures.Select(Settle).Distinct()] }).ToList();
            var used = uses.Select(use => use with { Within = Settle(use.Within) }).Distinct().ToList();
            return new(_files, _trees, Contents(), kept, declarations, links, [.. _unbound], ran, used);
        }

        /// <summary>Puts the children of <paramref name="cursor"/> before all that is left, in their order.</summary>
        private void Below(ClangLibrary.Cursor cursor)
        {
            var children = Children(cursor);

            // What the cursor is of, before what that is given: of a base, the first name of its class.
            var root = cursor.Kind == Kinds.Base ? Root(_library.Referenced(cursor)) : null;
            var leads = children.FindIndex(child => child.Kind is Kinds.TypeRef or Kinds.TemplateRef && (root is null || Root(_library.Referenced(child)) == root));

            for (var at = children.Count - 1; at >= 0; at--)
            {
                _steps.Add(new(children[at], cursor, null) { Leads = at == leads });
            }
        }

        /// <summary>
        /// What stands right within <paramref name="cursor"/>. Not the body the compiler makes for a comparison it is asked to write, which no code uses the fields in: of a friend's it stands in the class, and that is no user of its own fields for it. Who
        /// compares goes by the class's layout and runs what that body calls (<see cref="Comparing"/>).
        /// </summary>
        private List<ClangLibrary.Cursor> Children(ClangLibrary.Cursor cursor)
        {
            var children = All(cursor);

            if (MadeBody(cursor, children) is not null)
            {
                children.RemoveAt(children.Count - 1);
            }

            return children;
        }

        /// <summary>The body the compiler makes for the function <paramref name="cursor"/>, the last of its <paramref name="children"/>; null of one that has none such.</summary>
        private ClangLibrary.Cursor? MadeBody(ClangLibrary.Cursor cursor, List<ClangLibrary.Cursor> children)
            => cursor.Kind == Kinds.Function && children is [.., { Kind: Kinds.Compound } body] && !IsWritten(body) ? body : null;

        private List<ClangLibrary.Cursor> All(ClangLibrary.Cursor cursor)
        {
            var children = _given = [];
            _ = _library.Visit(cursor, _visitor, IntPtr.Zero);
            return children;
        }

        /// <summary>One child, by libclang's own walk, which 1 has go on to the next and not below it.</summary>
        private int Given(ClangLibrary.Cursor cursor, ClangLibrary.Cursor parent, IntPtr data)
        {
            _given.Add(cursor);
            return 1;
        }

        private void Look(ClangLibrary.Cursor cursor, ClangLibrary.Cursor parent, bool leads)
        {
            var (file, line, column) = PlaceOf(cursor);

            if (file < 0)
            {
                // What no word stands for - the member a conversion is run by, where none is written - has no place, and what it is run on has one.
                if (IsUnplaced(cursor))
                {
                    Below(cursor);
                }

                return;
            }

            var outer = _within;
            var span = _span;
            var (member, copying) = (_member, _copying);

            if ((Declared.Contains(cursor.Kind) || IsTemplatedVariable(cursor)) && Declare(cursor, file, line, column) is var declared and >= 0)
            {
                _within = declared;
                _member = Callable.Contains(cursor.Kind) ? cursor : _member;

                // One of a type a function writes for itself is no name of the graph's: what goes by that type there goes through its fields (LaidBy).
                if (cursor.Kind == Kinds.Field && _member is null)
                {
                    Laying(cursor, _library.ParentOf(cursor), file, line, column);
                }

                Tell(Framed(cursor), file, line, column, declared);
                Span(cursor, declared);

                if (cursor.Kind == Kinds.EnumConstant)
                {
                    Counted(cursor, declared, file, line, column);
                }
            }

            var around = _call;

            if (Naming.Contains(cursor.Kind))
            {
                Name(cursor, parent, leads, file, line, column);
            }

            if (cursor.Kind == Kinds.Base && _member is null)
            {
                Laying(cursor, parent, file, line, column);
            }

            foreach (var type in Measured(cursor, parent, null, isTrees: true).Concat(Compared(cursor)))
            {
                _links.Add(new(file, line, column, ClangLinkKind.Layout, type, _within));
            }

            if (cursor.Kind == Kinds.NameUse)
            {
                Tell(Captured(cursor, _copying), file, line, column, _within);

                var (types, runs) = Comparing(_library.Referenced(cursor));
                _links.UnionWith(types.Select(type => new ClangLink(file, line, column, ClangLinkKind.Layout, type, _within)));
                Tell(runs, file, line, column, _within);
            }
            else if (cursor.Kind == Kinds.Lambda)
            {
                var (copies, holder) = Holding(cursor, _member);
                _copying = copies ? Written(cursor) : _copying;
                Tell(holder is { } held ? RunBy(held, Ran.Copy) : [], file, line, column, _within);
                Tell(Framed(cursor), file, line, column, _within);
            }

            if (cursor.Kind == Kinds.Call || _within != outer || _span != span || _copying != copying)
            {
                _steps.Add(new(cursor, parent, new(outer, span, around, cursor.Kind == Kinds.Call ? _call : null, file, line, column, member, copying)));
            }

            if (IsHeaded(cursor))
            {
                _heads.Add(cursor);
            }

            switch (cursor.Kind)
            {
                case Kinds.AliasTemplate or Kinds.Concept:
                    _bare.Add(cursor);
                    break;

                case Kinds.RangeFor:
                    Ranged(cursor, file, line, column);
                    break;

                case Kinds.Unexposed:
                    Taken(cursor, file, line, column);
                    break;

                case Kinds.Alignment:
                    _aligned.Add((cursor, file, line, column, _within));
                    break;

                case Kinds.InitializerList:
                    Listed(cursor, parent, file, line, column);
                    break;

                default:
                    break;
            }

            Below(cursor);
        }

        /// <summary>Keeps where <paramref name="cursor"/>, which declares <paramref name="symbol"/>, is written, for what a macro's name within it is told by.</summary>
        private void Span(ClangLibrary.Cursor cursor, int symbol)
        {
            if (cursor.Kind == Kinds.MacroDefinition)
            {
                return;
            }

            var extent = _library.Extent(cursor);
            _library.Expansion(_library.Start(extent), out var handle, out _, out _, out var start);
            _library.Expansion(_library.End(extent), out var ends, out _, out _, out var end);

            if (handle != IntPtr.Zero && handle == ends)
            {
                _span = new(start, end, symbol, _span);
                (_spans.TryGetValue(handle, out var held) ? held : _spans[handle] = []).Add(_span);
            }
        }

        /// <summary>A constant given no value of its own is one more than the one before it, so what changes that one changes it.</summary>
        private void Counted(ClangLibrary.Cursor cursor, int symbol, int file, int line, int column)
        {
            var holder = _library.ParentOf(cursor);

            if (_counted.TryGetValue(holder, out var before) && before != symbol && !Children(cursor).Exists(child => child.Kind is >= Kinds.FirstExpression and <= Kinds.LastExpression))
            {
                _links.Add(new(file, line, column, ClangLinkKind.Use, before, symbol));
            }

            _counted[holder] = symbol;
        }

        /// <summary>
        /// Links each place of the graph's files that may use a macro of theirs, and marks each macro whose name may be used elsewhere, or be made of others' (<see cref="ClangMacroText"/>): told by what the
        /// files hold and never by clang's record of the uses, which holds none within another macro's text, nor of a name joined there. The record says where each use begins and ends, and which definition it is of.
        /// </summary>
        private void Macros()
        {
            var own = new Dictionary<string, List<ClangLibrary.Cursor>>(StringComparer.Ordinal);
            var uses = new Dictionary<IntPtr, List<(uint Start, uint End, ClangLibrary.Cursor Macro)>>();

            foreach (var child in Children(_library.UnitCursor(_unit)))
            {
                if (child.Kind == Kinds.MacroDefinition && PlaceOf(child).File >= 0)
                {
                    Work.Step();
                    var name = ClangMacroText.Of(System.Text.Encoding.UTF8.GetBytes(_library.Take(_library.Spelling(child))));
                    (own.TryGetValue(name, out var held) ? held : own[name] = []).Add(child);
                }
                else if (child.Kind == Kinds.MacroUse)
                {
                    Work.Step();
                    var (handle, start) = Written(child);
                    _library.Expansion(_library.End(_library.Extent(child)), out _, out _, out _, out var end);
                    (uses.TryGetValue(handle, out var held) ? held : uses[handle] = []).Add((start, end, _library.Referenced(child)));
                }
            }

            if (own.Count == 0)
            {
                return;
            }

            var named = own.GetAlternateLookup<ReadOnlySpan<char>>();
            var untold = new HashSet<string>(StringComparer.Ordinal);
            var pieces = new ClangMacroPieces();

            // What the build's own options define, before any file.
            foreach (var text in Defined())
            {
                Meet(text, isOwn: false, [], default, at: -1);
            }

            foreach (var (handle, at) in _handles)
            {
                if (TextOf(handle) is not { } bytes)
                {
                    untold.UnionWith(own.Keys);
                    continue;
                }

                Meet(ClangMacroText.Of(bytes), _trees[at].Length > 0, uses.GetValueOrDefault(handle) ?? [], handle, at);
            }

            foreach (var macro in own.Where(macro => untold.Contains(macro.Key) || pieces.Make(macro.Key)).SelectMany(macro => macro.Value))
            {
                var (file, line, column) = PlaceOf(macro);
                _ = _unbound.Add(new(file, line, column, ClangUnboundKind.Macro, string.Empty));
            }

            void Meet(string text, bool isOwn, List<(uint Start, uint End, ClangLibrary.Cursor Macro)> used, IntPtr handle, int at)
            {
                var spans = ClangSpan.Together(text, [.. used.Select(use => (use.Start, use.End))]);
                var record = isOwn ? used.ToLookup(use => use.Start, use => use.Macro) : null;
                var places = new List<(uint Start, uint End, ClangWord Word, IReadOnlyList<ClangLibrary.Cursor> Macros)>();
                var next = 0;

                foreach (var word in ClangMacroText.Words(text))
                {
                    Work.Step();

                    while (next < spans.Count && spans[next].End <= word.At)
                    {
                        next++;
                    }

                    var isGiven = next < spans.Count && spans[next].Start <= word.At;
                    var letters = text.AsSpan(word.At, word.Length);

                    if (isGiven || word.Kind is ClangWordKind.Text or ClangWordKind.Joining)
                    {
                        pieces.Add(letters, word.Kind);
                    }

                    if (word.Kind is ClangWordKind.Defined or ClangWordKind.Joining || !named.TryGetValue(letters, out var macros))
                    {
                        continue;
                    }

                    if (!isOwn)
                    {
                        _ = untold.Add(letters.ToString());
                    }

                    // The names within another macro's text are linked to it by its reader.
                    else if (word.Kind != ClangWordKind.Text)
                    {
                        IReadOnlyList<ClangLibrary.Cursor> said = [.. record![(uint)word.At].Where(macro => _library.IsNull(macro) == 0)];

                        if (said.Count > 0 || isGiven || word.Kind == ClangWordKind.Directive)
                        {
                            places.Add((isGiven ? spans[next].Start : (uint)word.At, isGiven ? spans[next].End : (uint)(word.At + word.Length), word, said.Count > 0 ? said : macros));
                        }
                    }
                }

                foreach (var ((_, _, word, macros), symbols) in places.Zip(ClangSpan.Around(_spans.GetValueOrDefault(handle) ?? [], [.. places.Select(place => (place.Start, place.End))])))
                {
                    foreach (var symbol in macros.Select(SymbolOf).Where(symbol => symbol >= 0))
                    {
                        _links.UnionWith((symbols.Count > 0 ? symbols : [-1]).Select(within => new ClangLink(at, word.Line, word.Column, ClangLinkKind.Macro, symbol, within)));
                    }
                }
            }

            IEnumerable<string> Defined()
            {
                foreach (var (option, following) in Options.Zip(Options.Skip(1).Append(string.Empty)))
                {
                    if ((option.StartsWith("-D", StringComparison.Ordinal) || option.StartsWith("/D", StringComparison.Ordinal))
                        && (option.Length > 2 ? option[2..] : following).Split('=', 2) is [var name, var text])
                    {
                        yield return ClangMacroText.Of(System.Text.Encoding.UTF8.GetBytes($"#define {name} {text}"));
                    }
                }
            }
        }

        /// <summary>Takes back what stood around a cursor, all below it looked at.</summary>
        private void Leave(Left left)
        {
            (_within, _span, _call, _member, _copying) = (left.Within, left.Span, left.Around, left.Member, left.Copying);

            // Called by no word of its own: a constructor, a conversion.
            if (left.Call is { Named: false, Symbol: >= 0 } call)
            {
                _links.Add(new(left.File, left.Line, left.Column, call.Kind, call.Symbol, _within));
            }
        }

        /// <summary>The declaration <paramref name="cursor"/> is, and what it overrides: its symbol, -1 where it is none of the graph's.</summary>
        private int Declare(ClangLibrary.Cursor cursor, int file, int line, int column)
        {
            // One that asks for a template's instance writes nothing of it.
            if (IsInstantiation(cursor) || SymbolOf(cursor) is not (var symbol and >= 0))
            {
                return -1;
            }

            _library.Expansion(_library.End(_library.Extent(cursor)), out _, out var end, out _, out _);
            var defines = cursor.Kind is Kinds.MacroDefinition or Kinds.Unexposed or Kinds.AliasTemplate or Kinds.Concept || _library.IsDefinition(cursor) != 0;
            _declarations.Add(new(symbol, file, line, column, Math.Max(line, (int)end), defines));

            if (_library.Template(cursor) is var template && _library.IsNull(template) == 0 && cursor.Kind is Kinds.Struct or Kinds.Class or Kinds.Union or Kinds.PartialSpecialization)
            {
                _ = _specialized.Add(Root(template));
            }

            // A base has no name of its own for its constructor's change to be met by.
            if (defines && cursor.Kind is Kinds.Struct or Kinds.Class or Kinds.ClassTemplate or Kinds.PartialSpecialization && MembersOf(cursor) is { Constructors.Count: 0, Bases.Count: > 0 } built)
            {
                Tell(built.Bases.SelectMany(from => new[] { Ran.Default, Ran.Copy, Ran.Move }.SelectMany(what => RunBy(from, what))).Distinct(), file, line, column, symbol);
            }

            // A value of a class that writes no constructor may leave out any field, by braces however deep, and runs its initializer then: said once, of the class.
            if (defines && cursor.Kind is Kinds.Struct or Kinds.Class or Kinds.Union or Kinds.ClassTemplate or Kinds.PartialSpecialization && MembersOf(cursor) is { Constructors.Count: 0 } members)
            {
                foreach (var field in members.Fields.Where(field => field.Initialized))
                {
                    if (PlaceOf(field.Cursor) is { File: >= 0 } at && SymbolOf(field.Cursor) is var held and >= 0)
                    {
                        _links.Add(new(at.File, at.Line, at.Column, ClangLinkKind.Use, held, symbol));
                    }
                }
            }

            if (((defines || _library.IsDefaulted(cursor) != 0) && (cursor.Kind is Kinds.Constructor or Kinds.Destructor || (cursor.Kind == Kinds.Method && _library.IsDefaulted(cursor) != 0 && IsAssignment(cursor)))) || (cursor.Kind == Kinds.FunctionTemplate && _library.TemplatedKind(cursor) == Kinds.Constructor))
            {
                Made(cursor, symbol, file, line);
            }

            if (cursor.Kind is not (Kinds.Method or Kinds.Destructor or Kinds.Conversion))
            {
                return symbol;
            }

            _library.Overridden(cursor, out var overridden, out var count);

            if (overridden == IntPtr.Zero)
            {
                return symbol;
            }

            var size = System.Runtime.InteropServices.Marshal.SizeOf<ClangLibrary.Cursor>();

            for (var at = 0; at < count; at++)
            {
                var one = System.Runtime.InteropServices.Marshal.PtrToStructure<ClangLibrary.Cursor>(overridden + (at * size));

                if (SymbolOf(one) is var over and >= 0)
                {
                    _links.Add(new(file, line, 0, ClangLinkKind.Override, over, symbol));
                }

                // A library calls it by a name of its own, wherever it is given a value of the class: said once, of the class, where it declares it.
                if (PlaceOf(one).File < 0 && Written(_library.Canonical(cursor)) == Written(cursor) && SymbolOf(_library.ParentOf(cursor)) is var type and >= 0)
                {
                    _links.Add(new(file, line, column, ClangLinkKind.Call, symbol, type));
                }
            }

            _library.DisposeOverridden(overridden);
            return symbol;
        }

        /// <summary>What the place <paramref name="cursor"/> is bound to, or that it is to nothing.</summary>
        private void Name(ClangLibrary.Cursor cursor, ClangLibrary.Cursor parent, bool leads, int file, int line, int column)
        {
            // A using names each of the overloads, none of which it chooses.
            if (cursor.Kind == Kinds.OverloadedRef && parent.Kind == Kinds.Using)
            {
                foreach (var overload in Enumerable.Range(0, _library.Overloads(cursor)).Select(at => SymbolOf(_library.Overload(cursor, (uint)at))).Where(overload => overload >= 0))
                {
                    _links.Add(new(file, line, column, ClangLinkKind.Use, overload, _within));
                }

                return;
            }

            var named = _library.Referenced(cursor);

            if (_library.IsNull(named) != 0 || named.Kind == Kinds.OverloadedRef || cursor.Kind == Kinds.OverloadedRef)
            {
                if (cursor.Kind is Kinds.Call or Kinds.NameUse or Kinds.MemberUse or Kinds.OverloadedRef)
                {
                    _unbound.Add(new(file, line, column, ClangUnboundKind.Dependent, string.Empty));
                }

                if (cursor.Kind == Kinds.Call)
                {
                    _call = null;
                }

                return;
            }

            Use(named, file, line, column);

            // What a lambda does is the code it is written in.
            if (IsClosures(named))
            {
                if (cursor.Kind == Kinds.Call)
                {
                    _call = null;
                }

                return;
            }

            var made = MadeOf(named);
            var symbol = made is { } type && named.Kind != Kinds.Constructor ? SymbolOf(type)
                : Declared.Contains(named.Kind) || IsTemplatedVariable(named) ? SymbolOf(named) : -1;

            if (cursor.Kind == Kinds.Call)
            {
                _call = Callable.Contains(named.Kind)
                    ? new(symbol, made is not null && named.Kind != Kinds.Constructor ? ClangLinkKind.Use : _library.IsDispatched(cursor) != 0 ? ClangLinkKind.DispatchedCall : ClangLinkKind.Call)
                    : null;
                Runs(named, made, file, line, column, _within);
                return;
            }

            if (symbol < 0)
            {
                return;
            }

            if (cursor.Kind == Kinds.NameUse && named.Kind == Kinds.Function && IsBuiltIn(cursor))
            {
                _ = _builtIn.Add(symbol);
            }

            var kind = cursor.Kind switch
            {
                Kinds.Base => ClangLinkKind.Base,
                _ => ClangLinkKind.Use,
            };

            // The base is said by the place around it, which this is a part of.
            if (cursor.Kind is Kinds.TypeRef or Kinds.TemplateRef && parent.Kind == Kinds.Base && leads)
            {
                return;
            }

            if (cursor.Kind == Kinds.TemplateRef && named.Kind is Kinds.ClassTemplate or Kinds.AliasTemplate)
            {
                Templated(cursor, named, symbol, leads ? parent : null, file, line, column);
                return;
            }

            if (cursor.Kind is Kinds.NameUse or Kinds.MemberUse && _call is { Named: false } call && call.Symbol == symbol)
            {
                call.Named = true;
                kind = call.Kind;
            }

            _links.Add(new(file, line, column, kind, symbol, _within));
        }

        /// <summary>
        /// Whether the function <paramref name="name"/> names is the compiler's own: clang gives the name a type that is no function's, and where no code
        /// declares it says it is declared where it is first named, whatever file that is in.
        /// </summary>
        private bool IsBuiltIn(ClangLibrary.Cursor name) => _library.CanonicalType(_library.Type(name)).Kind == ClangLibrary.TypeKinds.Unexposed;

        /// <summary>
        /// Links the place <paramref name="cursor"/> that names the template <paramref name="named"/> to what is made of it there, a specialization
        /// code writes or the template, as clang's index says wherever it stands. Of what the index says no more than the template - another name of
        /// one, one whose arguments are left out - the type of what is declared there says it, where it is no argument of another; else, where code specializes it, the place is marked.
        /// </summary>
        private void Templated(ClangLibrary.Cursor cursor, ClangLibrary.Cursor named, int symbol, ClangLibrary.Cursor? parent, int file, int line, int column)
        {
            var said = _indexed.GetValueOrDefault(Written(cursor)) ?? [];
            var isAlias = named.Kind == Kinds.AliasTemplate;
            var root = Root(named);
            var told = isAlias ? [] : said.Where(one => !one.IsDependent && Root(one.Entity) == root).Select(one => SymbolOf(one.Entity)).Where(one => one >= 0).ToList();

            if (told.Count > 0)
            {
                foreach (var one in told)
                {
                    Link(one);
                }

                return;
            }

            var roots = isAlias ? NamedBy(named) : new HashSet<string>(StringComparer.Ordinal) { root };

            if (parent is { } declares && MadeAt(declares) is { } made && roots.Contains(Root(made)) && SymbolOf(made) is var held and >= 0)
            {
                Link(held);

                if (isAlias)
                {
                    Link(symbol);
                }

                return;
            }

            Link(symbol);
            _untold.AddRange(roots.Select(one => (one, file, line, column)));

            void Link(int to) => _links.Add(new(file, line, column, ClangLinkKind.Use, to, _within));
        }

        /// <summary>The class made of a template that what <paramref name="parent"/> declares is of, points to, refers to or holds; null where it is of none.</summary>
        private ClangLibrary.Cursor? MadeAt(ClangLibrary.Cursor parent)
        {
            var type = _library.CanonicalType(parent.Kind is Kinds.Typedef or Kinds.TypeAlias ? _library.AliasedType(parent) : _library.Type(parent));

            // Of these alone: clang says of a type it has yet to find - an auto of a template's - that it points to itself.
            while (type.Kind is ClangLibrary.TypeKinds.Pointer or ClangLibrary.TypeKinds.Reference or ClangLibrary.TypeKinds.MovedReference)
            {
                type = _library.CanonicalType(_library.PointeeType(type));
            }

            return ClassOf(type) is { } made && _library.IsNull(_library.Template(made)) == 0 ? made : null;
        }

        /// <summary>The templates the alias <paramref name="alias"/> is another name of, or gives to one, through any number of aliases, told once.</summary>
        private IReadOnlySet<string> NamedBy(ClangLibrary.Cursor alias)
        {
            var id = _library.Take(_library.Symbol(alias));

            if (_named.TryGetValue(id, out var known))
            {
                return known;
            }

            var found = new HashSet<string>(StringComparer.Ordinal);
            var seen = new HashSet<string>(StringComparer.Ordinal) { id };
            var left = new Queue<ClangLibrary.Cursor>([alias]);

            while (left.TryDequeue(out var next))
            {
                foreach (var name in Children(next).Where(child => child.Kind == Kinds.TypeAlias).SelectMany(Children).Where(child => child.Kind == Kinds.TemplateRef).Select(child => _library.Referenced(child)))
                {
                    if (name.Kind == Kinds.ClassTemplate)
                    {
                        _ = found.Add(Root(name));
                    }
                    else if (name.Kind == Kinds.AliasTemplate && seen.Add(_library.Take(_library.Symbol(name))))
                    {
                        left.Enqueue(name);
                    }
                }
            }

            return _named[id] = found;
        }

        /// <summary>Whether <paramref name="cursor"/> is the call operator of a lambda's own type, which stands where the lambda does as its type does.</summary>
        private bool IsClosures(ClangLibrary.Cursor cursor)
            => cursor.Kind is Kinds.Method or Kinds.FunctionTemplate && _library.Take(_library.Spelling(cursor)) == "operator()"
                && _library.ParentOf(cursor) is var type && _library.IsNull(type) == 0 && Written(type) == Written(cursor);

        /// <summary>Whether <paramref name="cursor"/>, a class, only asks for the instance of a template (<c>template struct Of&lt;int&gt;;</c>), which clang's library gives as it does one code writes: told by what it holds, of which clang says each member code writes and none of an instance's; one that holds nothing, by the words it begins with.</summary>
        private bool IsInstantiation(ClangLibrary.Cursor cursor)
        {
            if (cursor.Kind is not (Kinds.Struct or Kinds.Class or Kinds.Union) || _library.IsNull(_library.Template(cursor)) != 0)
            {
                return false;
            }

            if (Children(cursor).Any(child => child.Kind is not (Kinds.TypeRef or Kinds.TemplateRef or Kinds.NamespaceRef) && !IsExpression(child) && child.Kind is < Kinds.FirstAttribute or > Kinds.LastAttribute))
            {
                return false;
            }

            if (Held(_library.VisitFields, cursor).Count > 0 || Held(_library.VisitBases, cursor).Count > 0 || Held(_library.VisitMethods, cursor).Any(member => _library.IsNull(_library.Template(member)) == 0))
            {
                return true;
            }

            var start = _library.Start(_library.Extent(cursor));
            _library.Expansion(start, out var handle, out _, out _, out var offset);
            _library.WrittenAt(start, out var writes, out _, out _, out var at);

            // What stands after a macro that writes the class whole is another declaration's.
            if (!WritesClass(MacroAt(handle, offset)) && (Asks(TextOf(handle), offset, isPlace: true) ?? Asks(TextOf(writes), at, isPlace: false)) is { } said)
            {
                return said;
            }

            // Xcode's 21 says no place within a macro's text, but the macro's own: so what the macro writes is read of its definition, and of that of one it begins with.
            return Written(MacroAt(handle, offset)).Select(text => Asks(text, 0, isPlace: false)).FirstOrDefault(asks => asks is not null) ?? false;
        }

        /// <summary>Whether <paramref name="macro"/>, or one its text begins with, writes the word of a class.</summary>
        private bool WritesClass(ClangLibrary.Cursor? macro) => Written(macro).Any(text => ClassWord.IsMatch(System.Text.Encoding.UTF8.GetString(text)));

        private static readonly Regex ClassWord = LinearRegex.Compile(@"\b(?:struct|class|union)\b");

        /// <summary>What <paramref name="macro"/> writes, its name and its parameters left out, and what each macro writes that such a text begins with, one after another.</summary>
        private IEnumerable<byte[]> Written(ClangLibrary.Cursor? macro)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);

            while (macro is { } held && seen.Add(_library.Take(_library.Spelling(held))))
            {
                _library.Expansion(_library.Start(_library.Extent(held)), out var file, out _, out _, out var from);
                _library.Expansion(_library.End(_library.Extent(held)), out _, out _, out _, out var to);

                if (TextOf(file) is not { } words || words.Length < to || from >= to)
                {
                    yield break;
                }

                var name = _library.Take(_library.Spelling(held));
                var body = (int)from + System.Text.Encoding.UTF8.GetByteCount(name);

                // Its parameters, which hold no parenthesis of their own.
                body = body < to && words[body] == (byte)'(' && words.AsSpan(body, (int)to - body).IndexOf((byte)')') is var closes and >= 0 ? body + closes + 1 : body;
                var text = words[body..(int)to];
                yield return text;

                var rest = text.AsSpan().TrimStart(Between);
                var length = rest.IndexOfAnyExcept(Letters);
                macro = _defined!.TryGetValue(System.Text.Encoding.UTF8.GetString(length < 0 ? rest : rest[..length]), out var next) ? next : null;
            }
        }

        /// <summary>What may stand between two words of a macro's text.</summary>
        private static ReadOnlySpan<byte> Between => " \t\r\n\\"u8;

        private static readonly System.Buffers.SearchValues<byte> Letters = System.Buffers.SearchValues.Create("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789_"u8);

        /// <summary>
        /// Whether <paramref name="text"/> asks from <paramref name="offset"/> on for an instance of a template; false where it writes a template or a specialization, null where it says neither.
        /// Where a declaration stands (<paramref name="isPlace"/>), any words may stand before, a macro's that says how it is seen by others.
        /// </summary>
        private static bool? Asks(byte[]? text, uint offset, bool isPlace)
        {
            var rest = (text ?? []).AsSpan(Math.Min((int)offset, text?.Length ?? 0)).TrimStart(Between);

            while (true)
            {
                var length = rest.IndexOfAnyExcept(Letters) is var ends and >= 0 ? ends : rest.Length;
                var word = rest[..length];
                rest = rest[length..].TrimStart(Between);

                if (word.SequenceEqual("template"u8))
                {
                    return !rest.StartsWith("<"u8);
                }

                if (length == 0 || !(isPlace || word.SequenceEqual("extern"u8)))
                {
                    return null;
                }
            }
        }

        /// <summary>The macro used at <paramref name="offset"/> of the file <paramref name="handle"/>, by its definition; null where none is.</summary>
        private ClangLibrary.Cursor? MacroAt(IntPtr handle, uint offset)
        {
            if (_defined is null)
            {
                _defined = new(StringComparer.Ordinal);

                foreach (var child in Children(_library.UnitCursor(_unit)))
                {
                    if (child.Kind == Kinds.MacroDefinition)
                    {
                        _defined[_library.Take(_library.Spelling(child))] = child;
                    }
                    else if (child.Kind == Kinds.MacroUse && _library.Referenced(child) is var macro && _library.IsNull(macro) == 0)
                    {
                        _ = _expanded.TryAdd(Written(child), macro);
                    }
                }
            }

            return _expanded.TryGetValue((handle, offset), out var used) ? used : null;
        }

        /// <summary>The symbol of the template <paramref name="cursor"/> is made from, however many partial ones are between; its own where it is made from none.</summary>
        private string Root(ClangLibrary.Cursor cursor)
        {
            while (_library.Template(cursor) is var template && _library.IsNull(template) == 0)
            {
                cursor = template;
            }

            return _library.Take(_library.Symbol(cursor));
        }

        /// <summary>What the file <paramref name="handle"/> held as clang read it; null where clang holds none of it.</summary>
        private byte[]? TextOf(IntPtr handle)
            => _texts.TryGetValue(handle, out var text) ? text
                : handle != IntPtr.Zero && _library.FileContents(_unit, handle, out var length) is var held && held != IntPtr.Zero ? _texts[handle] = Bytes(held, length) : null;

        private bool IsAssignment(ClangLibrary.Cursor cursor) => _library.Take(_library.Spelling(cursor)) == "operator=";

        /// <summary>Whether the assignment <paramref name="cursor"/> takes what it is given over, and does not copy it.</summary>
        private bool Moves(ClangLibrary.Cursor cursor) => _library.Arguments(cursor) == 1 && _library.Type(_library.Argument(cursor, 0)).Kind == ClangLibrary.TypeKinds.MovedReference;

        /// <summary>The type whose member <paramref name="cursor"/> is where the compiler makes that member - no code writes it, so clang gives it the type's own place; null of any other.</summary>
        private ClangLibrary.Cursor? MadeOf(ClangLibrary.Cursor cursor)
        {
            if (cursor.Kind is not (Kinds.Constructor or Kinds.Destructor or Kinds.Method))
            {
                return null;
            }

            var type = _library.ParentOf(cursor);

            // What a macro writes stands where the macro does, the type and its members alike: those are among what the type holds.
            return _library.IsNull(type) == 0 && Written(type) == Written(cursor) && _library.IsNull(_library.Template(cursor)) != 0
                && !MembersOf(type).Written.Contains(_library.Take(_library.Symbol(cursor))) ? type : null;
        }

        /// <summary>
        /// Links the place where <paramref name="called"/> is called to what that runs and no code says: of one the compiler makes
        /// for the type <paramref name="made"/>, the members of its bases and fields it calls, any number of them down; of a value
        /// made, what ends it.
        /// </summary>
        private void Runs(ClangLibrary.Cursor called, ClangLibrary.Cursor? made, int file, int line, int column, int within)
        {
            if (called.Kind is not (Kinds.Constructor or Kinds.Method) || (called.Kind == Kinds.Method && made is null))
            {
                return;
            }

            var type = made ?? _library.ParentOf(called);

            if (called.Kind == Kinds.Method)
            {
                Link(AsksOf(called));
                return;
            }

            if (made is not null)
            {
                Link(AsksOf(called));
            }
            else if (Inherited(called, type) is var inherited and >= 0)
            {
                _links.Add(new(file, line, column, ClangLinkKind.Call, inherited, within));
                Link(Ran.Default);
            }

            Link(Ran.End);

            void Link(Ran what) => Tell(RunBy(type, what), file, line, column, within);
        }

        /// <summary>Links the place to each of <paramref name="runs"/> that is the tree's, and to the instances each leads to.</summary>
        private void Tell(IEnumerable<(ClangLibrary.Cursor Called, ClangLinkKind Kind)> runs, int file, int line, int column, int within)
        {
            foreach (var (called, kind) in runs)
            {
                if (PlaceOf(called).File >= 0 && SymbolOf(called) is var symbol and >= 0)
                {
                    _links.Add(new(file, line, column, kind, symbol, within));
                }

                _used.AddRange(LedBy(called).Select(id => (id, file, line, column, within)));
            }
        }

        /// <summary>The constructor of a base that <paramref name="called"/> is, one the type <paramref name="type"/> takes over by a <c>using</c>, as clang's own name of both says its parameters; -1 of one the type writes.</summary>
        private int Inherited(ClangLibrary.Cursor called, ClangLibrary.Cursor type)
        {
            var id = _library.Take(_library.Symbol(called));
            var signature = id.LastIndexOf("@F@", StringComparison.Ordinal);

            if (signature < 0 || _library.Take(_library.Spelling(called)) == _library.Take(_library.Spelling(type)))
            {
                return -1;
            }

            return MembersOf(type).Bases.SelectMany(from => MembersOf(from).Constructors)
                .Where(constructor => _library.Take(_library.Symbol(constructor)).EndsWith(id[signature..], StringComparison.Ordinal))
                .Select(SymbolOf).DefaultIfEmpty(-1).First();
        }

        /// <summary>What the constructor, destructor or assignment <paramref name="cursor"/> asks of the bases and fields of its class where the compiler writes it.</summary>
        private Ran AsksOf(ClangLibrary.Cursor cursor)
            => cursor.Kind switch
            {
                Kinds.Constructor => WhatOf(cursor),
                Kinds.Destructor => Ran.End,
                _ => Moves(cursor) ? Ran.MoveAssign : Ran.Assign,
            };

        /// <summary>What the constructor <paramref name="cursor"/> makes a value of.</summary>
        private Ran WhatOf(ClangLibrary.Cursor cursor) => _library.IsCopyConstructor(cursor) != 0 ? Ran.Copy : _library.IsMoveConstructor(cursor) != 0 ? Ran.Move : Ran.Default;

        /// <summary>
        /// What the constructor, destructor or assignment <paramref name="cursor"/>, which code writes, runs that no word of it says: of each
        /// base and field it names no way to make, the constructor of no argument - of a copy the compiler is asked to write, the
        /// one that copies - and the field's own initializer; of a destructor, theirs; of an assignment the compiler is asked to write, theirs.
        /// </summary>
        private void Made(ClangLibrary.Cursor cursor, int symbol, int file, int line)
        {
            var type = _library.ParentOf(cursor);

            if (_library.IsNull(type) != 0 || Declared.Contains(type.Kind) is false)
            {
                return;
            }

            var ends = cursor.Kind == Kinds.Destructor;
            var what = cursor.Kind == Kinds.Constructor && _library.IsDefaulted(cursor) == 0 ? Ran.Default : AsksOf(cursor);
            var said = new HashSet<string>(StringComparer.Ordinal);

            foreach (var child in ends ? [] : Children(cursor).Where(child => child.Kind is Kinds.MemberRef or Kinds.Call))
            {
                var named = _library.Referenced(child);

                if (_library.IsNull(named) == 0)
                {
                    _ = said.Add(NameOf(child.Kind == Kinds.Call ? _library.ParentOf(named) : named));
                }
            }

            // One that hands on to another of its own type leaves all of it to that one.
            if (said.Contains(NameOf(type)))
            {
                return;
            }

            Tell(RunOf(type, what, said), file, line, 0, symbol);
        }

        /// <summary>What <paramref name="what"/> of a value of <paramref name="type"/> runs: the type's own where code writes it, else what the compiler's own runs of its bases and fields.</summary>
        private IReadOnlyList<(ClangLibrary.Cursor Called, ClangLinkKind Kind)> RunBy(ClangLibrary.Cursor type, Ran what)
        {
            var key = (NameOf(type), what);

            if (_runs.TryGetValue(key, out var known))
            {
                return known;
            }

            var runs = new HashSet<(ClangLibrary.Cursor, ClangLinkKind)>();
            var seen = new HashSet<(string, Ran)> { key };
            var left = new Queue<(ClangLibrary.Cursor, Ran)>([(type, what)]);

            while (left.TryDequeue(out var asked))
            {
                var (next, run) = asked;
                var own = MembersOf(next).By(run);

                if (own.Count > 0)
                {
                    runs.UnionWith(own.Select(member => (member, ClangLinkKind.Call)));
                    continue;
                }

                // The compiler makes none of no argument beside those code writes.
                if (run == Ran.Default && MembersOf(next).Constructors.Count > 0)
                {
                    continue;
                }

                Under(next, MembersOf(next).Below(run), [], runs, (held, of) =>
                {
                    if (seen.Add((NameOf(held), of)))
                    {
                        left.Enqueue((held, of));
                    }
                });
            }

            return _runs[key] = [.. runs];
        }

        /// <summary>What <paramref name="what"/> runs of each base and field of <paramref name="type"/> but those <paramref name="said"/> names.</summary>
        private List<(ClangLibrary.Cursor Called, ClangLinkKind Kind)> RunOf(ClangLibrary.Cursor type, Ran what, HashSet<string> said)
        {
            var runs = new HashSet<(ClangLibrary.Cursor, ClangLinkKind)>();
            Under(type, what, said, runs, (held, of) => runs.UnionWith(RunBy(held, of)));
            return [.. runs];
        }

        private void Under(ClangLibrary.Cursor type, Ran what, HashSet<string> said, HashSet<(ClangLibrary.Cursor, ClangLinkKind)> runs, Action<ClangLibrary.Cursor, Ran> each)
        {
            var members = MembersOf(type);

            foreach (var from in members.Bases.Where(from => !said.Contains(NameOf(from))))
            {
                each(from, what);
            }

            foreach (var field in members.Fields.Where(field => !said.Contains(NameOf(field.Cursor))))
            {
                if (what == Ran.Default && field.Initialized)
                {
                    _ = runs.Add((field.Cursor, ClangLinkKind.Use));
                }
                else if (field.Type is { } held)
                {
                    // What may not change is copied, never taken over.
                    each(held, what == Ran.Move && _library.IsConstType(_library.CanonicalType(_library.Type(field.Cursor))) != 0 ? Ran.Copy : what);
                }
            }
        }

        /// <summary>What <paramref name="visit"/> of clang's tells of the class <paramref name="type"/>.</summary>
        private List<ClangLibrary.Cursor> Held(ClangLibrary.MemberFunction visit, ClangLibrary.Cursor type)
        {
            var members = new List<ClangLibrary.Cursor>();
            _ = visit(_library.Type(type), (member, _) => { members.Add(member); return 1; }, IntPtr.Zero);
            return members;
        }

        /// <summary>
        /// What clang says the class <paramref name="type"/> holds: of an instance of a template no code writes, what the instance does, a library's too, for that may
        /// hold a value of the graph's. Nothing of any other that is none of the graph's.
        /// </summary>
        private Members MembersOf(ClangLibrary.Cursor type)
        {
            var id = NameOf(type);

            if (_members.TryGetValue(id, out var known))
            {
                return known;
            }

            var members = _members[id] = new Members();
            var definition = _library.Definition(type);
            var from = _library.IsNull(definition) == 0 ? definition : type;

            var pattern = IsInstanceOfClass(from) ? PatternOf(from) : null;
            var isOurs = PlaceOf(from).File >= 0;

            if (!isOurs && pattern is null)
            {
                return members;
            }

            var written = Children(pattern ?? from);

            // An instance holds an initializer once something ran it; its template always does.
            var initialized = written.Where(child => child.Kind == Kinds.Field && Children(child).Any(IsExpression)).Select(child => _library.Take(_library.Spelling(child))).ToHashSet(StringComparer.Ordinal);
            var children = pattern is null ? written
                : [
                    .. Held(_library.VisitBases, from),
                    .. Held(_library.VisitFields, from),
                    .. Held(_library.VisitMethods, from).Where(member => _library.IsNull(_library.Template(member)) == 0),
                    .. written.Where(child => child.Kind == Kinds.FunctionTemplate),
                ];

            foreach (var child in children)
            {
                if (child.Kind is Kinds.Constructor or Kinds.Destructor or Kinds.Method)
                {
                    _ = members.Written.Add(_library.Take(_library.Symbol(child)));
                }

                switch (child.Kind)
                {
                    case Kinds.Base:
                        if (ClassOf(_library.Type(child)) is { } built)
                        {
                            members.Bases.Add(built);
                        }

                        break;

                    case Kinds.Field:
                        members.Fields.Add((child, ClassOf(_library.Type(child)), _library.IsBitField(child) == 0 && !IsArray(_library.Type(child)) && initialized.Contains(_library.Take(_library.Spelling(child)))));
                        break;

                    case Kinds.Constructor:
                        members.Constructors.Add(child);

                        if (_library.IsDefaultConstructor(child) != 0)
                        {
                            members.Of(Ran.Default).Add(child);
                        }
                        else if (WhatOf(child) is var run and not Ran.Default)
                        {
                            members.Of(run).Add(child);
                        }

                        break;

                    case Kinds.FunctionTemplate when _library.TemplatedKind(child) == Kinds.Constructor:
                        members.Constructors.Add(child);
                        break;

                    case Kinds.Destructor:
                        members.Of(Ran.End).Add(child);
                        break;

                    case Kinds.Method:
                        if (IsAssignment(child))
                        {
                            members.Of(Moves(child) ? Ran.MoveAssign : Ran.Assign).Add(child);
                        }

                        members.Methods.Add(child);
                        break;

                    default:
                        break;
                }
            }

            return members;
        }

        private static bool IsExpression(ClangLibrary.Cursor cursor) => cursor.Kind is >= Kinds.FirstExpression and <= Kinds.LastExpression;

        private static bool IsArray(ClangLibrary.NativeType type) => type.Kind is ClangLibrary.TypeKinds.ConstantArray or ClangLibrary.TypeKinds.IncompleteArray;

        /// <summary>The class a value of <paramref name="type"/> is of, or each item of it where it is an array; null where it is of none.</summary>
        private ClangLibrary.Cursor? ClassOf(ClangLibrary.NativeType type)
        {
            var whole = _library.CanonicalType(type);

            while (IsArray(whole))
            {
                whole = _library.CanonicalType(_library.ElementType(whole));
            }

            var declaration = _library.TypeDeclaration(whole);
            return declaration.Kind is Kinds.Struct or Kinds.Union or Kinds.Class or Kinds.ClassTemplate or Kinds.PartialSpecialization ? declaration : null;
        }

        /// <summary>
        /// Links the braces <paramref name="cursor"/>, which stand in <paramref name="parent"/> and make a value of a class with no
        /// constructor of its own or an array of them, to what ends it. Which constructors code writes make its parts is clang's index's to say (<see cref="Index"/>), what copies a value
        /// into one of them by a constructor the compiler makes is told by the value (<see cref="Copied"/>), and what a field's own initializer runs is said once, where its class is declared.
        /// </summary>
        private void Listed(ClangLibrary.Cursor cursor, ClangLibrary.Cursor parent, int file, int line, int column)
        {
            if (ClassOf(_library.Type(cursor)) is not { } made)
            {
                return;
            }

            _used.Add((Born(made), file, line, column, _within));
            Tell(Copied(cursor), file, line, column, _within);

            if (parent.Kind == Kinds.InitializerList)
            {
                return;
            }

            Tell(RunBy(made, Ran.End), file, line, column, _within);
        }

        /// <summary>What takes over each value the coroutine <paramref name="function"/>, a lambda or a function, is given, which it keeps as long as it runs: no word of it says so, nor does clang's library. Nothing of any other function.</summary>
        private IEnumerable<(ClangLibrary.Cursor Called, ClangLinkKind Kind)> Framed(ClangLibrary.Cursor function)
        {
            // Clang's library tells of no parameter of a lambda but where it stands.
            var parameters = function.Kind == Kinds.Lambda ? Children(function).Where(child => child.Kind == Kinds.Parameter)
                : Callable.Contains(function.Kind) && _library.IsDefinition(function) != 0 ? Enumerable.Range(0, Math.Max(0, _library.Arguments(function))).Select(at => _library.Argument(function, (uint)at)) : [];

            if (parameters.Select(parameter => ClassOf(_library.Type(parameter))).OfType<ClangLibrary.Cursor>().ToList() is not { Count: > 0 } given)
            {
                return [];
            }

            var extent = _library.Extent(function);
            _library.Expansion(_library.Start(extent), out var handle, out _, out _, out var start);
            _library.Expansion(_library.End(extent), out var ends, out _, out _, out var end);

            return handle == ends && start < end && TextOf(handle) is { } text && text.Length >= end && Coroutine.IsMatch(System.Text.Encoding.Latin1.GetString(text, (int)start, (int)(end - start)))
                ? given.SelectMany(made => RunBy(made, Ran.Move)) : [];
        }

        private static readonly Regex Coroutine = LinearRegex.Compile(@"\bco_(?:await|return|yield)\b");

        /// <summary>
        /// Whether the lambda <paramref name="lambda"/> holds a copy of each variable it names that it says nothing else of, <c>[=]</c>, and the class it holds a copy of the object of, <c>[*this]</c>, that of
        /// <paramref name="member"/>, whose code it stands in: neither of which clang's library tells of, as it does what the brackets name. One a macro writes, whose brackets have no place of their own, may do both.
        /// </summary>
        private (bool Copies, ClangLibrary.Cursor? Holder) Holding(ClangLibrary.Cursor lambda, ClangLibrary.Cursor? member)
        {
            var (handle, start) = Written(lambda);
            var held = TextOf(handle) is { } text && text.Length > start && text[start] == (byte)'[' ? text.AsSpan((int)start + 1) : default;
            var depth = 1;
            var ends = 0;

            for (; ends < held.Length && depth > 0; ends++)
            {
                Work.Step();
                depth += held[ends] switch { (byte)'[' => 1, (byte)']' => -1, _ => 0 };
            }

            var said = held[..ends];
            var isUntold = said.Length == 0;
            return (isUntold || said.TrimStart(Between).StartsWith("="u8), (isUntold || said.IndexOf("*this"u8) >= 0) && member is { Kind: Kinds.Method or Kinds.Constructor or Kinds.Destructor or Kinds.Conversion } of ? _library.ParentOf(of) : null);
        }

        /// <summary>What copies the variable, or the part of a value taken apart, that <paramref name="name"/> names into the lambda that begins at <paramref name="lambda"/> and holds copies: nothing where it is none, nor of a variable declared in it, or that no function holds.</summary>
        private IEnumerable<(ClangLibrary.Cursor Called, ClangLinkKind Kind)> Captured(ClangLibrary.Cursor name, (IntPtr File, uint At)? lambda)
            => lambda is { } from && _library.Referenced(name) is { Kind: Kinds.Variable or Kinds.Parameter or Kinds.Unexposed } variable && _library.Linkage(variable) == 1
                && Written(variable) is var at && (at.File != from.File || at.At < from.At) && ClassOf(_library.Type(name)) is { } made ? RunBy(made, Ran.Copy) : [];

        /// <summary>Whether <paramref name="value"/> is a variable's name, or a member, any number of them down, of one or of the object the code is of: what stands on, and is never taken over. A call's own value may be.</summary>
        private bool IsNamed(ClangLibrary.Cursor value)
        {
            while (value.Kind == Kinds.MemberUse && Children(value).Where(IsExpression).ToList() is [var of, ..])
            {
                value = of;
            }

            return value.Kind is Kinds.NameUse or Kinds.MemberUse;
        }

        /// <summary>
        /// What makes an item of the braces <paramref name="list"/> of a value of a class they are given: what copies it where a name stands for it or a call gives it by reference, what takes it over
        /// where a call gives it so, and nothing where a call makes it there. Of any other expression, whose value clang's library does not say to be one or the other, both.
        /// </summary>
        private IEnumerable<(ClangLibrary.Cursor Called, ClangLinkKind Kind)> Copied(ClangLibrary.Cursor list)
        {
            foreach (var item in Children(list).Where(child => IsExpression(child) && child.Kind != Kinds.InitializerList))
            {
                var type = _library.Type(item);

                if (IsArray(_library.CanonicalType(type)) || ClassOf(type) is not { } made)
                {
                    continue;
                }

                IEnumerable<Ran> runs = item.Kind switch
                {
                    Kinds.NameUse or Kinds.MemberUse when IsNamed(item) => [Ran.Copy],
                    Kinds.Call => _library.Referenced(item) is var called && _library.IsNull(called) == 0 ? _library.CanonicalType(_library.ResultType(called)).Kind switch
                    {
                        ClangLibrary.TypeKinds.Reference => [Ran.Copy],
                        ClangLibrary.TypeKinds.MovedReference => [Ran.Move],
                        _ => [],
                    } : [Ran.Copy, Ran.Move],
                    _ => [Ran.Copy, Ran.Move],
                };

                foreach (var run in runs.SelectMany(what => RunBy(made, what)))
                {
                    yield return run;
                }
            }
        }

        /// <summary>
        /// Links the loop <paramref name="cursor"/> to what it calls of the range it goes over and clang's library says nowhere: its
        /// <c>begin</c> and <c>end</c>, and the operators its iterator is compared and moved on by, a library's that holds one of the graph's too. What is a member of neither is
        /// marked, as a function found by its arguments' types; a range that holds nothing of the graph's calls nothing of it.
        /// </summary>
        private void Ranged(ClangLibrary.Cursor cursor, int file, int line, int column)
        {
            if (RangeOf(cursor) is { } type && !IsArray(type) && ClassOf(type) is null && type.Kind is ClangLibrary.TypeKinds.Unexposed or ClangLibrary.TypeKinds.Dependent)
            {
                _unbound.Add(new(file, line, column, ClangUnboundKind.Dependent, string.Empty));
                return;
            }

            var (called, open) = Ranging(cursor);

            Tell(called.Select(one => (one, ClangLinkKind.Call)), file, line, column, _within);

            foreach (var name in open)
            {
                _unbound.Add(new(file, line, column, ClangUnboundKind.Range, name));
            }
        }

        /// <summary>The type of what the loop <paramref name="cursor"/> goes over; null where clang says none.</summary>
        private ClangLibrary.NativeType? RangeOf(ClangLibrary.Cursor cursor)
            // The range stands before the loop's body, which may be an expression too.
            => Children(cursor).Where(IsExpression).Select(child => (ClangLibrary.NativeType?)_library.CanonicalType(_library.Type(child))).FirstOrDefault();

        /// <summary>What the loop <paramref name="cursor"/> calls of the range it goes over, and the name of each it calls that is a member of neither the range nor its iterator (<see cref="Ranged"/>).</summary>
        private (IReadOnlyList<ClangLibrary.Cursor> Called, IReadOnlyList<string> Open) Ranging(ClangLibrary.Cursor cursor)
        {
            if (RangeOf(cursor) is not { } type || IsArray(type) || ClassOf(type) is not { } of || !IsGoneThrough(of))
            {
                return ([], []);
            }

            var key = (NameOf(of), _library.IsConstType(type) != 0);
            return _ranges.TryGetValue(key, out var known) ? known : _ranges[key] = Looped(of, key.Item2);
        }

        /// <summary>Whether <paramref name="type"/> has members to tell that may come to the graph's code: it is the graph's, or an instance of a library's, whatever that holds and however.</summary>
        private bool IsGoneThrough(ClangLibrary.Cursor type) => PlaceOf(type).File >= 0 || IsInstanceOfClass(type);

        /// <summary>What a loop over a value of the class <paramref name="of"/> calls. What is not found is told where the graph's code is held there, so a loop over a library's alone says nothing.</summary>
        private (IReadOnlyList<ClangLibrary.Cursor> Called, IReadOnlyList<string> Open) Looped(ClangLibrary.Cursor of, bool isConstant)
        {
            var called = new List<ClangLibrary.Cursor>();
            var open = new List<string>();
            var begins = Operators(of, "begin", 0, isConstant);

            if (!Calls(begins))
            {
                // Found by its argument: what it gives, and what that is moved and compared by, is not said either.
                return ([], IsTold(of) ? ["begin", "end", "operator++", "operator!=", "operator=="] : []);
            }

            if (!Calls(Operators(of, "end", 0, isConstant)) && IsTold(of))
            {
                open.Add("end");
            }

            foreach (var iterator in begins.Select(begin => ClassOf(_library.ResultType(begin))).OfType<ClangLibrary.Cursor>().Where(IsGoneThrough).ToList())
            {
                if (!Calls(Operators(iterator, "operator++", 0, null)) && IsTold(iterator))
                {
                    open.Add("operator++");
                }

                if (!Calls(Operators(iterator, "operator!=", 1, null)) && !Calls(Operators(iterator, "operator==", 1, null)) && IsTold(iterator))
                {
                    open.AddRange(["operator!=", "operator=="]);
                }
            }

            return (called, open);

            bool Calls(IReadOnlyList<ClangLibrary.Cursor> some)
            {
                called.AddRange(some);
                return some.Count > 0;
            }
        }

        /// <summary>
        /// Whether what a loop calls of the range or iterator <paramref name="type"/> may come to code of the graph's: it is the graph's, or a library's that holds a value of one that is, however deep.
        /// </summary>
        private bool IsTold(ClangLibrary.Cursor type)
        {
            var key = NameOf(type);

            if (_holding.TryGetValue(key, out var known))
            {
                return known;
            }

            var seen = new HashSet<string>(StringComparer.Ordinal);
            var left = new Queue<ClangLibrary.Cursor>([type]);

            while (left.TryDequeue(out var next))
            {
                if (PlaceOf(next).File >= 0)
                {
                    return _holding[key] = true;
                }

                if (seen.Add(NameOf(next)))
                {
                    foreach (var held in MembersOf(next) is var members ? members.Bases.Concat(members.Fields.Select(field => field.Type).OfType<ClangLibrary.Cursor>()) : [])
                    {
                        left.Enqueue(held);
                    }
                }
            }

            return _holding[key] = false;
        }

        /// <summary>The members <paramref name="name"/> of <paramref name="type"/>, else of its nearest bases that have it, that take <paramref name="arguments"/>: of one for a value that may change and one for one that may not, that of <paramref name="constant"/>.</summary>
        private IReadOnlyList<ClangLibrary.Cursor> Operators(ClangLibrary.Cursor type, string name, int arguments, bool? constant)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var left = new Queue<ClangLibrary.Cursor>([type]);
            var found = new List<ClangLibrary.Cursor>();

            while (left.TryDequeue(out var next))
            {
                if (!seen.Add(NameOf(next)))
                {
                    continue;
                }

                var own = MembersOf(next).Methods.Where(method => _library.Take(_library.Spelling(method)) == name && _library.Arguments(method) == arguments).ToList();
                found.AddRange(own);

                foreach (var from in own.Count > 0 ? [] : MembersOf(next).Bases)
                {
                    left.Enqueue(from);
                }
            }

            // Of an instance's own, the one that runs has a body: one a requirement keeps from being called has none, whatever its value may do.
            if (found.Where(method => _library.IsNull(_library.Template(method)) != 0 || IsInstance(method)).ToList() is { Count: > 0 } made)
            {
                found = made;
            }

            var meant = constant is { } wanted ? found.Where(method => _library.IsConstMethod(method) != 0 == wanted).ToList() : [];
            return meant.Count > 0 ? meant : found;
        }

        /// <summary>Links the structured binding <paramref name="cursor"/> to each field of the class it takes apart, which clang's library names nowhere.</summary>
        private void Taken(ClangLibrary.Cursor cursor, int file, int line, int column)
        {
            foreach (var symbol in TakenApart(cursor))
            {
                _links.Add(new(file, line, column, ClangLinkKind.Use, symbol, _within));
            }
        }

        /// <summary>The fields the structured binding <paramref name="cursor"/> names; none of what is no such binding.</summary>
        private IEnumerable<int> TakenApart(ClangLibrary.Cursor cursor)
            => _library.Take(_library.Spelling(cursor)).StartsWith('[') && ClassOf(_library.Type(cursor)) is { } type
                ? MembersOf(type).Fields.Where(field => PlaceOf(field.Cursor).File >= 0).Select(field => SymbolOf(field.Cursor)).Where(symbol => symbol >= 0) : [];

        /// <summary>
        /// The types of the tree's whose layout the expression <paramref name="cursor"/> goes by: the size or the alignment of a value it asks, an offset, the fields it gives a value by
        /// their order, the bytes it reads as another type's, and a field of a union, which lies where the others do. Nothing of what only names a type, points to one or names a field. A
        /// pointer to nothing known may be read as bytes by whoever is given it, and is counted as that; so is what a library answers of a type's shape, and bytes it gives of a value.
        /// Of a library's own template (<paramref name="isTrees"/> false) only what it does with the fields' order or bytes: that it asks a size says nothing its user goes by.
        /// </summary>
        /// <param name="cursor">What the walk is at.</param>
        /// <param name="parent">What it stands in.</param>
        /// <param name="instance">The instance of a template whose code it is, whose arguments a size of a parameter is of; null of code that is none's.</param>
        /// <param name="isTrees">Whether the code is the tree's.</param>
        private IEnumerable<int> Measured(ClangLibrary.Cursor cursor, ClangLibrary.Cursor parent, ClangLibrary.Cursor? instance, bool isTrees)
        {
            switch (cursor.Kind)
            {
                case Kinds.Measure or Kinds.UnexposedExpression when isTrees:
                    // Clang's library gives an offset, and the next of a function's open arguments, no kind of its own: a type written right within one is of those.
                    var asked = Children(cursor);
                    var types = asked.Where(child => child.Kind == Kinds.TypeRef).Where(child => !IsPointedTo(child, cursor)).Select(child => _library.Type(child));

                    if (cursor.Kind == Kinds.UnexposedExpression)
                    {
                        return types.SelectMany(LaidBy).Concat(IsFreed(cursor, parent) ? [] : Recast(cursor, implied: true));
                    }

                    // Of one a parameter of the template makes - an array of it, a library's holder - the words name no class: it is by what the instance is given.
                    return OrGiven([.. types.Concat(asked.Where(IsExpression).Select(child => _library.Type(child))).SelectMany(LaidBy)]);

                case Kinds.Alignment when isTrees && instance is not null:
                    return OrGiven([]);

                case Kinds.NameUse when isTrees && _library.Referenced(cursor) is { Kind: Kinds.Variable or Kinds.Unexposed or Kinds.EnumConstant } said && PlaceOf(said).File < 0 && Children(cursor) is { Count: > 0 } named:
                    return OrGiven([.. named.Where(child => child.Kind == Kinds.TypeRef).SelectMany(child => LaidBy(_library.Type(child)))]);

                case Kinds.Call or Kinds.FunctionalCast when isTrees:
                    return Answered(_library.Type(cursor)).Concat(cursor.Kind == Kinds.Call ? Bared(cursor) : []);

                case Kinds.InitializerList or Kinds.ParenthesesList:
                    return IsByOrder(cursor) ? LaidBy(_library.Type(cursor)) : isTrees ? Answered(_library.Type(cursor)) : [];

                case Kinds.BitCast:
                    return Children(cursor).Where(IsExpression).Select(child => _library.Type(child)).Append(_library.Type(cursor)).SelectMany(LaidBy);

                case Kinds.Cast or Kinds.ReinterpretCast or Kinds.StaticCast when isTrees:
                    return Recast(cursor, implied: cursor.Kind == Kinds.StaticCast);

                case Kinds.Unexposed when _library.Take(_library.Spelling(cursor)).StartsWith('['):
                    return LaidBy(_library.Type(cursor));

                case Kinds.NameUse or Kinds.MemberUse when isTrees && _library.Referenced(cursor) is { Kind: Kinds.Field } field && _library.ParentOf(field) is { Kind: Kinds.Union } union:
                    return HoldersOf(union);

                default:
                    return [];
            }

            IEnumerable<int> OrGiven(IReadOnlyList<int> of) => of.Count > 0 || instance is not { } one ? of : Given(one).SelectMany(LaidBy);

            static IEnumerable<ClangLibrary.NativeType> None() => [];

            // What the templates of a function and of the classes around it are given.
            IEnumerable<ClangLibrary.NativeType> Given(ClangLibrary.Cursor one)
            {
                var given = None();

                for (var around = one; _library.IsNull(around) == 0 && around.Kind is not (Kinds.Namespace or 0); around = _library.ParentOf(around))
                {
                    var held = around;
                    given = given.Concat(Enumerable.Range(0, Math.Max(0, _library.GivenArguments(held))).Select(at => _library.GivenArgument(held, (uint)at)));
                }

                return given;
            }
        }

        /// <summary>The classes of the tree's a field of <paramref name="one"/> lies in a value of: itself, and where it has no name the class around it.</summary>
        private IEnumerable<int> HoldersOf(ClangLibrary.Cursor one)
        {
            while (one.Kind is Kinds.Struct or Kinds.Union or Kinds.Class or Kinds.ClassTemplate or Kinds.PartialSpecialization)
            {
                if (PlaceOf(one).File >= 0 && SymbolOf(one) is var symbol and >= 0)
                {
                    yield return symbol;
                }

                if (_library.Take(_library.Spelling(one)) is { Length: > 0 } name && !name.Contains('(', StringComparison.Ordinal))
                {
                    yield break;
                }

                one = _library.ParentOf(one);
            }
        }

        /// <summary>
        /// Links each class <paramref name="part"/> lies in a value of to what a value of the part lies by (<see cref="LaidBy"/>); where what it is of waits for what a template is given, to each
        /// class its type names.
        /// </summary>
        /// <param name="part">A field, or a base.</param>
        /// <param name="around">The class that declares the field or names the base.</param>
        /// <param name="file">The file it stands in.</param>
        /// <param name="line">Its line.</param>
        /// <param name="column">Its column.</param>
        private void Laying(ClangLibrary.Cursor part, ClangLibrary.Cursor around, int file, int line, int column)
        {
            var type = _library.Type(part);
            var laid = Item(type).Kind is ClangLibrary.TypeKinds.Dependent or ClangLibrary.TypeKinds.Unexposed || ClassOf(type) is { Kind: Kinds.ClassTemplate or Kinds.PartialSpecialization }
                ? LaidBy(type).Concat(Children(part).Where(child => child.Kind == Kinds.TypeRef).SelectMany(child => LaidBy(_library.Type(child)))).Distinct().ToList() : LaidBy(type);

            if (laid.Count == 0)
            {
                return;
            }

            foreach (var holder in HoldersOf(around))
            {
                foreach (var by in laid.Where(by => by != holder))
                {
                    Work.Step();
                    _links.Add(new(file, line, column, ClangLinkKind.Layout, by, holder));
                }
            }
        }

        /// <summary>
        /// The class whose fields the comparison <paramref name="cursor"/> goes through where the compiler is asked to write it; none of any other function. Clang's library says a member is
        /// one asked for, and of a friend only that it is defined there, with no body (<see cref="Children"/>).
        /// </summary>
        private IEnumerable<int> Compared(ClangLibrary.Cursor cursor)
            => cursor.Kind is not (Kinds.Method or Kinds.Function) || _library.Take(_library.Spelling(cursor)) is not ("operator==" or "operator<=>") ? []
                : cursor.Kind == Kinds.Method ? (_library.IsDefaulted(cursor) != 0 && SymbolOf(_library.ParentOf(cursor)) is var symbol and >= 0 ? [symbol] : [])
                : _library.IsDefinition(cursor) != 0 && _library.Arguments(cursor) == 2 && !Children(cursor).Exists(child => child.Kind == Kinds.Compound)
                    && _library.CanonicalType(_library.Type(_library.Argument(cursor, 0))) is var taken ? LaidBy(taken.Kind == ClangLibrary.TypeKinds.Reference ? _library.PointeeType(taken) : taken) : [];

        /// <summary>
        /// What whoever calls <paramref name="called"/> goes by and runs, where that is a function whose body the compiler makes, a comparison it is asked to write: the classes whose fields it goes through, and the comparisons of those fields and of the bases that
        /// code writes, past each that is made so too. Nothing of any other. Gone through once.
        /// </summary>
        private (IReadOnlyList<int> Types, IReadOnlyList<(ClangLibrary.Cursor Called, ClangLinkKind Kind)> Runs) Comparing(ClangLibrary.Cursor called)
        {
            if (called.Kind != Kinds.Function)
            {
                return ([], []);
            }

            if (_comparing.TryGetValue(called, out var known))
            {
                return known;
            }

            var types = new HashSet<int>();
            var runs = new List<(ClangLibrary.Cursor, ClangLinkKind)>();
            var seen = new HashSet<ClangLibrary.Cursor> { called };
            var made = new Stack<ClangLibrary.Cursor>([called]);

            while (made.TryPop(out var one))
            {
                types.UnionWith(Compared(one));

                if (MadeBody(one, All(one)) is not { } body)
                {
                    if (!one.Equals(called))
                    {
                        runs.Add((one, ClangLinkKind.Call));
                    }

                    continue;
                }

                var left = new Stack<ClangLibrary.Cursor>([body]);

                while (left.TryPop(out var part))
                {
                    foreach (var child in All(part))
                    {
                        Work.Step();
                        left.Push(child);

                        if (child.Kind is Kinds.NameUse or Kinds.MemberUse && _library.Referenced(child) is var meant && _library.IsNull(meant) == 0 && Callable.Contains(meant.Kind) && seen.Add(meant))
                        {
                            made.Push(meant);
                        }
                    }
                }
            }

            return _comparing[called] = ([.. types], runs);
        }

        /// <summary>
        /// What the classes a library's class <paramref name="type"/> is given lie by, where a value of it is an answer about them: one built on <c>integral_constant</c>, as each trait of a type is.
        /// </summary>
        private IReadOnlyList<int> Answered(ClangLibrary.NativeType type)
        {
            if (ClassOf(type) is not { } made || PlaceOf(made).File >= 0)
            {
                return [];
            }

            if (_answered.TryGetValue(NameOf(made), out var known))
            {
                return known;
            }

            var seen = new HashSet<string>(StringComparer.Ordinal);
            var left = new Stack<ClangLibrary.Cursor>([made]);
            var isAnswer = false;

            while (!isAnswer && left.TryPop(out var next))
            {
                Work.Step();
                isAnswer = _library.Take(_library.Spelling(next)) == "integral_constant";

                foreach (var from in seen.Add(NameOf(next)) ? MembersOf(next).Bases : [])
                {
                    left.Push(from);
                }
            }

            return _answered[NameOf(made)] = isAnswer ? [.. ArgumentsOf(made).SelectMany(LaidBy).Distinct()] : [];
        }

        /// <summary>What the values given to the library's function <paramref name="call"/> calls lie by, where it gives them back as bytes: what it answers is of <c>std::byte</c>, or points to bytes.</summary>
        private IEnumerable<int> Bared(ClangLibrary.Cursor call)
        {
            var type = _library.CanonicalType(_library.Type(call));

            if (_library.Referenced(call) is not { Kind: Kinds.Function } called || PlaceOf(called).File >= 0 || !(IsOfBytes(type) || (ClassOf(type) is { } holder && ArgumentsOf(holder).Any(IsByte))))
            {
                return [];
            }

            return Enumerable.Range(0, Math.Max(_library.Arguments(call), 0)).Select(at => _library.Type(_library.Argument(call, (uint)at)))
                .SelectMany(given => LaidBy(given).Concat(ClassOf(given) is { } held && PlaceOf(held).File < 0 ? ArgumentsOf(held).SelectMany(LaidBy) : []).Concat(Pointed(given) is { } behind ? LaidBy(behind) : []));

            bool IsOfBytes(ClangLibrary.NativeType whole) => Pointed(whole) is { } item && IsByte(item);
        }

        /// <summary>What each parameter of the template <paramref name="made"/> is an instance of is given, of those that are types.</summary>
        private IEnumerable<ClangLibrary.NativeType> ArgumentsOf(ClangLibrary.Cursor made)
        {
            var whole = _library.CanonicalType(_library.Type(made));
            return Enumerable.Range(0, Math.Max(_library.TypeArguments(whole), 0)).Select(at => _library.TypeArgument(whole, (uint)at));
        }

        /// <summary>What <paramref name="type"/> points or refers to; null of what does neither.</summary>
        private ClangLibrary.NativeType? Pointed(ClangLibrary.NativeType type)
        {
            var whole = _library.CanonicalType(type);
            return whole.Kind is ClangLibrary.TypeKinds.Pointer or ClangLibrary.TypeKinds.Reference or ClangLibrary.TypeKinds.MovedReference ? _library.CanonicalType(_library.PointeeType(whole)) : null;
        }

        /// <summary>Whether <paramref name="type"/> is one bytes are read as: a character's, or <c>std::byte</c>.</summary>
        private bool IsByte(ClangLibrary.NativeType type)
            => _library.CanonicalType(type) is var whole && (whole.Kind is ClangLibrary.TypeKinds.Char or ClangLibrary.TypeKinds.UnsignedChar or ClangLibrary.TypeKinds.PlainChar or ClangLibrary.TypeKinds.SignedChar
                || _library.Take(_library.Spelling(_library.TypeDeclaration(whole))) == "byte");

        /// <summary>Whether <paramref name="cursor"/> is a pointer handed to the library's <c>free</c>, which reads nothing behind it.</summary>
        private bool IsFreed(ClangLibrary.Cursor cursor, ClangLibrary.Cursor parent)
            => parent.Kind == Kinds.Call && !cursor.Equals(parent) && _library.Referenced(parent) is { Kind: Kinds.Function } called && PlaceOf(called).File < 0 && _library.Take(_library.Spelling(called)) == "free";

        /// <summary>
        /// The classes of the tree's a value of <paramref name="type"/> lies by, where it is of one, or of an array of them, or of an instance of a template that holds one by its value, at any
        /// remove - what it only points to it does not lie by, as a list its items -: those held within one no template makes are the graph's to say. Of an instance that keeps bytes of no type,
        /// in which a value may be made, each class it is given, or, given none, each its holder is.
        /// </summary>
        private IReadOnlyList<int> LaidBy(ClangLibrary.NativeType type)
        {
            if (ClassOf(type) is not { } first)
            {
                return [];
            }

            if (_laidBy.TryGetValue(NameOf(first), out var known))
            {
                return known;
            }

            var found = new HashSet<int>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var left = new Stack<(ClangLibrary.Cursor Class, IReadOnlyList<ClangLibrary.Cursor> Given)>([(first, [])]);

            while (left.TryPop(out var next))
            {
                Work.Step();

                if (!seen.Add(NameOf(next.Class)))
                {
                    continue;
                }

                if (PlaceOf(next.Class).File >= 0 && SymbolOf(next.Class) is var symbol and >= 0)
                {
                    _ = found.Add(symbol);
                }

                var whole = _library.CanonicalType(_library.Type(next.Class));
                var given = Enumerable.Range(0, Math.Max(_library.TypeArguments(whole), 0)).Select(at => ClassOf(_library.TypeArgument(whole, (uint)at))).OfType<ClangLibrary.Cursor>().ToList();
                given = given.Count > 0 ? given : [.. next.Given];
                var members = MembersOf(next.Class);

                foreach (var part in members.Bases.Concat(members.Fields.Select(field => field.Type).OfType<ClangLibrary.Cursor>()).Concat(members.Fields.Exists(field => IsOfBytes(_library.Type(field.Cursor))) ? given : []))
                {
                    left.Push((part, given));
                }
            }

            return _laidBy[NameOf(first)] = [.. found];

            bool IsOfBytes(ClangLibrary.NativeType held)
            {
                return IsArray(_library.CanonicalType(held)) && IsByte(Item(held));
            }
        }

        /// <summary><paramref name="type"/>, or what each item is of where it is an array.</summary>
        private ClangLibrary.NativeType Item(ClangLibrary.NativeType type)
        {
            var whole = _library.CanonicalType(type);

            while (IsArray(whole))
            {
                whole = _library.CanonicalType(_library.ElementType(whole));
            }

            return whole;
        }

        /// <summary>Whether the type <paramref name="named"/> names in <paramref name="cursor"/> is one pointed to there, by what is written behind it.</summary>
        private bool IsPointedTo(ClangLibrary.Cursor named, ClangLibrary.Cursor cursor)
        {
            _library.Expansion(_library.End(_library.Extent(named)), out var handle, out _, out _, out var from);
            _library.Expansion(_library.End(_library.Extent(cursor)), out var ends, out _, out _, out var to);
            return handle == ends && from < to && TextOf(handle) is { } text && text.Length >= to
                && System.Text.Encoding.Latin1.GetString(text, (int)from, (int)(to - from)).Replace("const", string.Empty, StringComparison.Ordinal).TrimStart().StartsWith('*');
        }

        /// <summary>Whether the body <paramref name="cursor"/> is one code writes, and none the compiler makes, which stands where the word <c>default</c> ends that asks for it.</summary>
        private bool IsWritten(ClangLibrary.Cursor cursor)
        {
            _library.Expansion(_library.End(_library.Extent(cursor)), out var handle, out _, out _, out var to);
            return TextOf(handle) is not { } text || text.Length < to || !text.AsSpan(0, (int)to).EndsWith("default"u8);
        }

        /// <summary>Whether <paramref name="cursor"/> is the number 0 as it is written.</summary>
        private bool IsZero(ClangLibrary.Cursor cursor)
        {
            var extent = _library.Extent(cursor);
            _library.Expansion(_library.Start(extent), out var handle, out _, out _, out var from);
            _library.Expansion(_library.End(extent), out _, out _, out _, out var to);
            return cursor.Kind == Kinds.IntegerLiteral && to == from + 1 && TextOf(handle) is { } text && text.Length > from && text[from] == '0';
        }

        /// <summary>
        /// Whether the braces or parentheses <paramref name="cursor"/> give a class's fields their values by the fields' order: not where each is named, nor where they are empty or hold a
        /// single 0, which leaves every field zero whatever they are, nor where one value of the class is copied; of an array's, where its items' own fields are given with no braces of theirs.
        /// </summary>
        private bool IsByOrder(ClangLibrary.Cursor cursor)
        {
            var type = _library.CanonicalType(_library.Type(cursor));
            var given = Children(cursor).Where(IsExpression).ToList();

            if (ClassOf(type) is not { } made || given.Count == 0 || (given.Count == 1 && IsZero(given[0])))
            {
                return false;
            }

            if (IsArray(type))
            {
                return given.Any(child => child.Kind is not (Kinds.InitializerList or Kinds.ParenthesesList) && !IsSame(child) && !IsNamed(child) && !Children(child).Exists(below => below.Kind == Kinds.InitializerList));
            }

            return !(given.Count == 1 && IsSame(given[0])) && given.Exists(child => !IsNamed(child));

            bool IsSame(ClangLibrary.Cursor child) => ClassOf(_library.Type(child)) is { } other && NameOf(other) == NameOf(made);

            bool IsNamed(ClangLibrary.Cursor child) => child.Kind == Kinds.UnexposedExpression && Children(child) is [{ Kind: Kinds.MemberRef }, ..];
        }

        /// <summary>
        /// The classes whose bytes the cast <paramref name="cursor"/> reads as another type's, or another's as theirs; a pointer made one to nothing known, <c>void *</c>, or of one, too, for
        /// clang tells of neither what is read behind it. An offset is taken of a class at 0.
        /// </summary>
        /// <param name="cursor">The cast, or the expression a conversion no word says stands around.</param>
        /// <param name="implied">Whether it is one that reads no bytes but by way of <c>void *</c>: a conversion no word says, a <c>static_cast</c>.</param>
        private IEnumerable<int> Recast(ClangLibrary.Cursor cursor, bool implied)
        {
            if (Children(cursor).FindLast(IsExpression) is not { Kind: not 0 } source)
            {
                return [];
            }

            var (to, from) = (Behind(_library.Type(cursor)), Behind(_library.Type(source)));

            if (to is null && cursor.Kind == Kinds.ReinterpretCast)
            {
                // To a reference.
                (to, from) = (_library.Type(cursor), _library.Type(source));
            }

            return to is not { } target ? []
                : target.Kind == ClangLibrary.TypeKinds.Void ? (from is { } known ? LaidBy(known) : [])
                : from is { Kind: ClangLibrary.TypeKinds.Void } ? LaidBy(target)
                : implied ? []
                : from is not { } read ? (IsZero(source) ? LaidBy(target) : [])
                : (ClassOf(target) is { } made && ClassOf(read) is { } held && NameOf(made) == NameOf(held)) ? []
                : LaidBy(target).Concat(LaidBy(read));

            ClangLibrary.NativeType? Behind(ClangLibrary.NativeType type)
            {
                var whole = _library.CanonicalType(type);
                return whole.Kind is ClangLibrary.TypeKinds.Pointer or ClangLibrary.TypeKinds.Reference or ClangLibrary.TypeKinds.MovedReference ? _library.CanonicalType(_library.PointeeType(whole))
                    : IsArray(whole) ? _library.CanonicalType(_library.ElementType(whole)) : null;
            }
        }

        /// <summary>Whether <paramref name="cursor"/> is a variable's template, which clang's library gives no kind of its own: it alone of what has none is known to other files by a name of clang's.</summary>
        private bool IsTemplatedVariable(ClangLibrary.Cursor cursor)
            => cursor.Kind == Kinds.Unexposed && _library.Linkage(cursor) is 2 or 3 or 4 && _library.Take(_library.Spelling(cursor)) is { Length: > 0 } name && (char.IsLetter(name[0]) || name[0] == '_')
                && _library.Take(_library.Symbol(cursor)).Length > 0;

        /// <summary>
        /// The symbol <paramref name="cursor"/> declares, among the unit's. -1 of what is no name of the graph's: a function's own
        /// variable, one with no name of clang's.
        /// </summary>
        private int SymbolOf(ClangLibrary.Cursor cursor)
        {
            // CXLinkage: 1 none, 2 internal, 3 of an unnamed namespace, 4 external.
            var linkage = _library.Linkage(cursor);

            if (cursor.Kind == Kinds.Variable && linkage == 1)
            {
                return -1;
            }

            var id = _library.Take(_library.Symbol(cursor));

            if (id.Length == 0)
            {
                // Of an instance given a value of a class clang makes no name: it is what its template writes.
                return _library.Template(cursor) is var from && _library.IsNull(from) == 0 ? SymbolOf(from) : -1;
            }

            if (linkage is 2 or 3 || cursor.Kind == Kinds.MacroDefinition)
            {
                id = $"{id}@{PathOf(_library.Canonical(cursor))}";
            }

            if (_ids.TryGetValue(id, out var known))
            {
                return known;
            }

            _library.Expansion(_library.Location(cursor), out var handle, out var line, out var column, out _);
            var at = _ids[id] = _symbols.Count;
            var kind = KindOf(cursor);
            var name = _library.Take(_library.Spelling(cursor));

            // Of a template's class, clang spells these with its parameters, which no code writes there.
            if ((kind == ClangSymbolKind.Constructor || cursor.Kind == Kinds.Destructor) && name.IndexOf('<', StringComparison.Ordinal) is var parameters and > 0)
            {
                name = name[..parameters];
            }

            var symbol = new ClangSymbol(id, name, handle == IntPtr.Zero ? -1 : FileOf(handle), (int)line, kind, -1, Sharing(cursor, linkage));
            _symbols.Add(symbol);
            _columns.Add((int)column);

            // Told after it is held: a type's own constructor names the type, and never the other way.
            if (_library.Template(cursor) is var template && _library.IsNull(template) == 0 && SymbolOf(template) is var of and >= 0 && of != at)
            {
                _templates[at] = of;
            }

            if (kind == ClangSymbolKind.Constructor)
            {
                _symbols[at] = symbol with { Of = SymbolOf(_library.ParentOf(cursor)) };
            }

            return at;
        }

        /// <summary>Whether another unit may hold the body of <paramref name="cursor"/>: not where each that uses it has to.</summary>
        private ClangSharing Sharing(ClangLibrary.Cursor cursor, int linkage)
            => linkage != 4 || cursor.Kind is not (Kinds.Function or Kinds.Method or Kinds.Constructor or Kinds.Destructor or Kinds.Conversion or Kinds.Variable or Kinds.FunctionTemplate) || _library.IsInlined(cursor) != 0 ? ClangSharing.None
                : cursor.Kind == Kinds.FunctionTemplate || _library.ParentOf(cursor).Kind is Kinds.ClassTemplate or Kinds.PartialSpecialization ? ClangSharing.Template
                : ClangSharing.Body;

        /// <summary>What <paramref name="cursor"/>, one of <see cref="Declared"/>, declares.</summary>
        private ClangSymbolKind KindOf(ClangLibrary.Cursor cursor) => cursor.Kind switch
        {
            Kinds.Constructor => ClangSymbolKind.Constructor,
            Kinds.FunctionTemplate when _library.TemplatedKind(cursor) == Kinds.Constructor => ClangSymbolKind.Constructor,
            Kinds.Function or Kinds.Method or Kinds.Destructor or Kinds.Conversion or Kinds.FunctionTemplate => ClangSymbolKind.Function,
            Kinds.MacroDefinition => ClangSymbolKind.Macro,
            Kinds.Field or Kinds.EnumConstant or Kinds.Variable or Kinds.Unexposed or Kinds.Concept => ClangSymbolKind.Value,
            _ => ClangSymbolKind.Type,
        };

        /// <summary>What tells the file <paramref name="cursor"/> stands in from another of its name (<see cref="Apart"/>); empty where it stands in none.</summary>
        private string PathOf(ClangLibrary.Cursor cursor)
        {
            _library.Expansion(_library.Location(cursor), out var handle, out _, out _, out _);
            return handle == IntPtr.Zero ? string.Empty : Apart(FileOf(handle));
        }

        private readonly Dictionary<int, string> _apart = [];
        private readonly Dictionary<string, int> _apartBy = new(StringComparer.Ordinal);

        /// <summary>
        /// What tells the file <paramref name="at"/> of the unit from every other, and says nothing of where the tree or a library stands: one of the graph's by its path from the root, a header by its path
        /// below the nearest directory clang is told to look in, any other below the root by its path from that. One of none of these, the system's own, by its path; and of two of one name in the unit,
        /// the later with its number. Of two units each may read another of one name so, and then they share an id: it is only of what one names outside the graph, and what is joined of several units - a body, what
        /// is left open - goes by names a linker sees, which hold no file.
        /// </summary>
        private string Apart(int at)
        {
            if (!_apart.TryGetValue(at, out var placed))
            {
                var file = _files[at];
                placed = _trees[at].Length > 0 ? _trees[at]
                    : Nearest(PathContainment.Whole(file)) is { } directory ? PathContainment.Forward(Path.GetRelativePath(directory, file))
                    : _tree.Of(file, Laid).Path ?? PathContainment.Forward(file);
                var nth = _apartBy[placed] = _apartBy.GetValueOrDefault(placed) + 1;
                _apart[at] = placed = nth == 1 ? placed : string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{placed}#{nth}");
            }

            return placed;
        }

        /// <summary>The nearest folder of <paramref name="file"/>, a whole path, that clang is told to look for headers in; null where none is. Its folders are walked, however many directories clang is told of.</summary>
        private string? Nearest(string file)
        {
            for (var folder = Path.GetDirectoryName(file); folder is not null; folder = Path.GetDirectoryName(folder))
            {
                Work.Step();

                if (Included.Contains(Path.TrimEndingDirectorySeparator(folder)))
                {
                    return folder;
                }
            }

            return null;
        }

        /// <summary>Where <paramref name="cursor"/> is written, whatever file that is.</summary>
        private (IntPtr File, uint At) Written(ClangLibrary.Cursor cursor)
        {
            _library.Expansion(_library.Location(cursor), out var handle, out _, out _, out var offset);
            return (handle, offset);
        }

        /// <summary>Where <paramref name="cursor"/> stands: its file is -1 where that is none of the graph's.</summary>
        private (int File, int Line, int Column) PlaceOf(ClangLibrary.Cursor cursor)
        {
            _library.Expansion(_library.Location(cursor), out var handle, out var line, out var column, out _);
            return handle != IntPtr.Zero && FileOf(handle) is var file && _trees[file].Length > 0 ? (file, (int)line, (int)column) : (-1, 0, 0);
        }

        /// <summary>Whether <paramref name="cursor"/> stands nowhere, not even in a file that is none of the graph's.</summary>
        private bool IsUnplaced(ClangLibrary.Cursor cursor)
        {
            _library.Expansion(_library.Location(cursor), out var handle, out _, out _, out _);
            return handle == IntPtr.Zero;
        }

        private int FileOf(IntPtr handle)
        {
            if (_handles.TryGetValue(handle, out var known))
            {
                return known;
            }

            var name = Named(_library, handle, At);
            var file = _tree.Of(name, Laid);
            var tree = file.IsListed ? file.Path! : string.Empty;

            if (tree.Length > 0 && file.Stands && _tree.Through(name, tree) is { } through)
            {
                _through[through] = tree;
            }

            // One of the graph's is one however it is spelt; any other is kept by the name it was asked by, which may lead to another by the next sync.
            var path = tree.Length > 0 ? file.Whole : _tree.Named(name);

            if (!_paths.TryGetValue(tree.Length > 0 ? tree : path, out var at))
            {
                at = _paths[tree.Length > 0 ? tree : path] = _files.Count;
                _files.Add(path);
                _trees.Add(tree);
            }

            return _handles[handle] = at;
        }

        /// <summary>What a class holds that making, copying or ending a value of it, or going over it, runs.</summary>
        private sealed class Members
        {
            private readonly Dictionary<Ran, List<ClangLibrary.Cursor>> _of = [];

            internal List<ClangLibrary.Cursor> Bases { get; } = [];

            internal List<(ClangLibrary.Cursor Cursor, ClangLibrary.Cursor? Type, bool Initialized)> Fields { get; } = [];

            internal List<ClangLibrary.Cursor> Constructors { get; } = [];

            internal List<ClangLibrary.Cursor> Methods { get; } = [];

            /// <summary>Clang's names of the constructors, the destructor and the methods code writes.</summary>
            internal HashSet<string> Written { get; } = new(StringComparer.Ordinal);

            /// <summary>Those code writes that <paramref name="what"/> runs.</summary>
            internal List<ClangLibrary.Cursor> Of(Ran what) => _of.TryGetValue(what, out var held) ? held : _of[what] = [];

            /// <summary>Those that run where <paramref name="what"/> is asked: what copies, of a type that writes that and nothing that takes over.</summary>
            internal List<ClangLibrary.Cursor> By(Ran what)
                => what switch
                {
                    Ran.Move when Of(what).Count == 0 => Of(Ran.Copy),
                    Ran.MoveAssign when Of(what).Count == 0 => Of(Ran.Assign),
                    _ => Of(what),
                };

            /// <summary>What <paramref name="what"/>, by the compiler's own, asks of the bases and fields: a type that writes how it is ended, copied or assigned has nothing that takes over, and is copied.</summary>
            internal Ran Below(Ran what)
                => what switch
                {
                    Ran.Move when Writes(Ran.End, Ran.Copy, Ran.Assign, Ran.MoveAssign) => Ran.Copy,
                    Ran.MoveAssign when Writes(Ran.End, Ran.Copy, Ran.Assign, Ran.Move) => Ran.Assign,
                    _ => what,
                };

            private bool Writes(params ReadOnlySpan<Ran> any)
            {
                foreach (var one in any)
                {
                    if (Of(one).Count > 0)
                    {
                        return true;
                    }
                }

                return false;
            }
        }

        /// <summary>A cursor to look at, given as a child of <paramref name="Parent"/>, or the way out of it.</summary>
        private readonly record struct Step(ClangLibrary.Cursor Cursor, ClangLibrary.Cursor Parent, Left? Out)
        {
            /// <summary>Whether it names what the parent is of, and not what that is given.</summary>
            internal bool Leads { get; init; }
        }

        /// <summary>What stood around a declaration or a call as it was looked at, and the call it is, with where it stands.</summary>
        private sealed record Left(int Within, ClangSpan? Span, Called? Around, Called? Call, int File, int Line, int Column, ClangLibrary.Cursor? Member, (IntPtr File, uint At)? Copying);

        /// <summary>A call, and whether the name of what it calls was met.</summary>
        private sealed class Called(int symbol, ClangLinkKind kind)
        {
            internal int Symbol { get; } = symbol;

            internal ClangLinkKind Kind { get; } = kind;

            internal bool Named { get; set; }
        }
    }
}
