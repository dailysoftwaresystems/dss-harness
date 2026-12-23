using System.Collections.Frozen;
using System.Text;
using System.Text.Json;

using DssHarness.Core.Json;

namespace DssHarness.Core.Build;

/// <summary>
/// The one reader of what a file of CMake's - a <c>CMakeLists.txt</c>, a module, a file of presets - says of the environment:
/// the variables it names, each read of one whose name it makes of CMake's own variables, and each value it gives one of
/// those (<see cref="MadeVariables.Given"/>). Read once, a step a character.
/// </summary>
/// <remarks>
/// <para>
/// The language is cmake-language(7)'s: a command's arguments, bracket, quoted and unquoted, each reference and escape in
/// them, and its comments, which say nothing. The variables of the environment a build reads so are those of each
/// <c>$ENV{X}</c> and <c>ENV{X}</c> (<c>if(DEFINED ENV{X})</c>), but the one <c>set</c> and <c>unset</c> write; of each
/// <c>ENV X</c> where a <c>find_</c> command looks; and <c>X_DIR</c> of <c>find_package(X)</c>, which says where the package is
/// (find_package's manual; its <c>X_ROOT</c> is read of every package, <see cref="CMakeAdapter"/>). Of presets
/// (cmake-presets(7)) they are those of each <c>$env{X}</c> and <c>$penv{X}</c>, whose name runs to the first <c>}</c> and is
/// made of nothing.
/// </para>
/// <para>
/// What gives a variable a value is <c>set</c>, a cache entry, <c>option</c>, <c>project</c> and a preset's
/// <c>cacheVariables</c>; each item a <c>foreach</c> goes through; what each call of a function or macro hands its
/// parameters, <c>ARGN</c>, <c>ARGV</c> and what <c>cmake_parse_arguments</c> makes of them among it; what <c>list</c> and
/// <c>string</c> put together of those; and each item of a list a function of the tree's is called with by <c>list</c>,
/// whose variable for its answer no file names. What any other command gives one - a file's text, a program's output, what
/// one of CMake's own gives at the place its manual says or after a word that says so, a command no file of the tree
/// defines, or one called by a name that is made, that is handed the variable by its name - is a value nothing tells, and
/// so is what CMake itself, a cache loaded from another build, or a package the tree finds, gives one beside the tree's
/// files (<see cref="CMakeGlobals"/>), or a file <c>project()</c> or <c>enable_language()</c> runs that is none of those read
/// (<see cref="MadeValues.GiveOfUnread"/>).
/// </para>
/// <para>
/// A function's parameter and a loop's variable are what their own calls and loop give them where those stand, with what any
/// place that runs in that of whoever calls it gives the name they have (<see cref="MadeValues.Reached"/>): a macro, whose
/// parameters are its text alone (macro's manual); what a function gives its caller's variable, by
/// <c>PARENT_SCOPE</c> or <c>return(PROPAGATE)</c>; a file's own text, where one is included, or a package found, in a
/// function, a macro or a loop; and a <c>CMakeLists.txt</c>'s, which a directory runs in a place of its own, where a command
/// includes one. Which place calls which is not worked out, so each that holds the name is given it; nor is which place runs
/// when, so every other variable is one the whole tree over.
/// </para>
/// <para>
/// A call's argument stands at the place it is written at. One that is a variable's value can be a list, or nothing, so what
/// it holds, and what is written after it, can stand at each later place too, and is each such parameter's; a parameter is
/// told only where what is written at its own place, each list before it that can spread to it, and what a command of an
/// untold name is handed are all told (<see cref="Besides"/>).
/// </para>
/// </remarks>
internal sealed class CMakeFile
{
    /// <summary>What names where a package is, after its name (find_package's manual).</summary>
    private const string PackageDirectory = "_DIR";

    /// <summary>What begins a reference: of a variable, of the environment, of a cache entry, and of the environment as a command reads one itself.</summary>
    private static readonly string[] References = ["${", "$ENV{", "$CACHE{", "ENV{"];

    /// <summary>
    /// The commands of CMake's own that give no variable a value, though they can be handed one by its name
    /// (cmake-commands(7)), and those of its modules that only print one.
    /// </summary>
    private static readonly FrozenSet<string> GivingNone = new[]
    {
        "add_compile_definitions", "add_compile_options", "add_custom_command", "add_custom_target", "add_definitions", "add_dependencies",
        "add_executable", "add_library", "add_link_options", "add_subdirectory", "add_test", "block", "break", "cmake_file_api",
        "cmake_instrumentation", "cmake_minimum_required", "cmake_print_properties", "cmake_print_variables", "configure_file", "continue",
        "define_property", "else", "elseif", "enable_language", "enable_testing", "endblock", "endforeach", "endfunction", "endif", "endmacro",
        "endwhile", "export", "find_dependency", "find_package", "if", "include_directories", "include_external_msproject", "include_guard",
        "include_regular_expression", "install", "link_directories", "link_libraries", "mark_as_advanced", "message", "project",
        "remove_definitions", "return", "set_directory_properties", "set_property", "set_source_files_properties", "set_target_properties",
        "set_tests_properties", "source_group", "target_compile_definitions", "target_compile_features", "target_compile_options",
        "target_include_directories", "target_link_directories", "target_link_libraries", "target_link_options", "target_precompile_headers",
        "target_sources", "unset", "variable_watch", "while",
    }.ToFrozenSet(StringComparer.Ordinal);

    /// <summary>
    /// Which arguments of CMake's own commands are variables they give a value nothing here tells, by the command - with the
    /// words that say which of its forms it is, where it has several - and each argument's place, counted from the end where
    /// it is below nothing (cmake-commands(7)). The directory a deferred call is of is no word of its form.
    /// </summary>
    internal static readonly FrozenDictionary<string, int[]> Giving = new Dictionary<string, int[]>(StringComparer.Ordinal)
    {
        ["aux_source_directory"] = [1],
        ["build_command"] = [0],
        ["cmake_language defer get_call"] = [-1],
        ["cmake_language defer get_call_ids"] = [-1],
        ["cmake_language get_message_log_level"] = [1],
        ["cmake_path absolute_path"] = [1],
        ["cmake_path append"] = [1],
        ["cmake_path append_string"] = [1],
        ["cmake_path compare"] = [-1],
        ["cmake_path convert"] = [3],
        ["cmake_path get"] = [-1],
        ["cmake_path has_extension"] = [2],
        ["cmake_path has_filename"] = [2],
        ["cmake_path has_parent_path"] = [2],
        ["cmake_path has_relative_part"] = [2],
        ["cmake_path has_root_directory"] = [2],
        ["cmake_path has_root_name"] = [2],
        ["cmake_path has_root_path"] = [2],
        ["cmake_path has_stem"] = [2],
        ["cmake_path hash"] = [2],
        ["cmake_path is_absolute"] = [2],
        ["cmake_path is_prefix"] = [-1],
        ["cmake_path is_relative"] = [2],
        ["cmake_path native_path"] = [-1],
        ["cmake_path normal_path"] = [1],
        ["cmake_path relative_path"] = [1],
        ["cmake_path remove_extension"] = [1],
        ["cmake_path remove_filename"] = [1],
        ["cmake_path replace_extension"] = [1],
        ["cmake_path replace_filename"] = [1],
        ["cmake_path set"] = [1],
        ["cmake_policy get"] = [2],
        ["create_test_sourcelist"] = [0],
        ["file different"] = [1],
        ["file glob"] = [1],
        ["file glob_recurse"] = [1],
        ["file read"] = [2],
        ["file read_symlink"] = [2],
        ["file real_path"] = [2],
        ["file relative_path"] = [1],
        ["file size"] = [2],
        ["file strings"] = [2],
        ["file timestamp"] = [2],
        ["file to_cmake_path"] = [2],
        ["file to_native_path"] = [2],
        ["find_file"] = [0],
        ["find_library"] = [0],
        ["find_path"] = [0],
        ["find_program"] = [0],
        ["get_cmake_property"] = [0],
        ["get_directory_property"] = [0],
        ["get_filename_component"] = [0],
        ["get_property"] = [0],
        ["get_source_file_property"] = [0],
        ["get_target_property"] = [0],
        ["get_test_property"] = [-1],
        ["list find"] = [-1],
        ["list join"] = [-1],
        ["list length"] = [-1],
        ["math"] = [1],
        ["separate_arguments"] = [0],
        ["site_name"] = [0],
        ["string ascii"] = [-1],
        ["string compare"] = [-1],
        ["string configure"] = [2],
        ["string find"] = [3],
        ["string genex_strip"] = [2],
        ["string hex"] = [2],
        ["string join"] = [2],
        ["string length"] = [2],
        ["string make_c_identifier"] = [2],
        ["string random"] = [-1],
        ["string regex match"] = [3],
        ["string regex matchall"] = [3],
        ["string regex quote"] = [2],
        ["string regex replace"] = [4],
        ["string repeat"] = [3],
        ["string replace"] = [3],
        ["string strip"] = [2],
        ["string substring"] = [4],
        ["string tolower"] = [2],
        ["string toupper"] = [2],
        ["try_compile"] = [0],
        ["try_run"] = [0, 1],
    }.ToFrozenDictionary(StringComparer.Ordinal);

    /// <summary>
    /// The words after which a command of CMake's own names a variable it gives a value nothing here tells, by the command, beside
    /// every word that ends in <c>_VARIABLE</c> or <c>_VAR</c> (cmake-commands(7)).
    /// </summary>
    private static readonly FrozenDictionary<string, FrozenSet<string>> Naming = new Dictionary<string, string[]>(StringComparer.Ordinal)
    {
        ["cmake_host_system_information"] = ["RESULT"],
        ["file"] = ["LOG", "RESULT", "STATUS"],
        ["get_filename_component"] = ["PROGRAM_ARGS"],
        ["try_compile"] = ["COPY_FILE_ERROR"],
        ["try_run"] = ["COPY_FILE_ERROR"],
    }.ToFrozenDictionary(entry => entry.Key, entry => entry.Value.ToFrozenSet(StringComparer.Ordinal), StringComparer.Ordinal);

    /// <summary>
    /// The words after which a command of CMake's own names a prefix that, with an underscore and what follows, begins each
    /// variable it gives a value nothing here tells, by the command: <c>file(GET_RUNTIME_DEPENDENCIES)</c>'s for each file
    /// found in several places (file's manual).
    /// </summary>
    private static readonly FrozenDictionary<string, string> Prefixing = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["file"] = "CONFLICTING_DEPENDENCIES_PREFIX",
    }.ToFrozenDictionary(StringComparer.Ordinal);

    /// <summary>The commands of CMake's own whose forms say which variables they give, so that a form not among them gives none.</summary>
    private static readonly FrozenSet<string> Forms = new[]
    {
        "cmake_host_system_information", "cmake_language", "cmake_path", "cmake_policy", "execute_process", "file", "include", "list", "string",
    }.ToFrozenSet(StringComparer.Ordinal);

    /// <summary>Says, of a command's name (<see cref="MadeValues.Key"/>), that the tree's files define it.</summary>
    private const string Command = "command";

    /// <summary>Says, of what runs in the place of whoever calls it (<see cref="MadeValues.Key"/>), that some does in one that can hold a name for itself.</summary>
    private const string Runs = "runs";

    /// <summary>The file of a directory, which <c>add_subdirectory</c> runs in a place of its own.</summary>
    private const string Directory = "CMakeLists.txt";

    /// <summary>Says, of a directory's file (<see cref="MadeValues.Key"/>), that it can run more than once (<see cref="_again"/>).</summary>
    private const string RunsAgain = "runs again";

    /// <summary>
    /// Says, of nothing (<see cref="MadeValues.Key"/>: a key of its own, which no file's name spells), that the configured
    /// project's own top can run more than once (<see cref="TopAgain"/>).
    /// </summary>
    private const string TopRunsAgain = "the top runs again";

    /// <summary>What runs in the place of whoever calls it: a macro, and what a function gives its caller's variable.</summary>
    private const string Called = "called";

    /// <summary>The same of a file that is included, or that a package is found by.</summary>
    private const string Included = "included";

    /// <summary>Says, of the toolchain's file (<see cref="MadeValues.Key"/>), what the environment of a preset that gives it no other way does, which stands only where no <c>-D</c> gives one.</summary>
    private const string Environmental = "of the environment";

    /// <summary>The same of what the environment of a preset gives it below that preset's own entry, which one that inherits it can take away (<see cref="TakenAway"/>).</summary>
    private const string PassedOver = "passed over";

    /// <summary>Says, of the toolchain's file, that a preset takes away the entry one it inherits gives it: an entry of its own that is null.</summary>
    private const string TakenAway = "taken away";

    /// <summary>The file's text.</summary>
    private readonly string _text;

    /// <summary>Where its reads go, and what it gives.</summary>
    private readonly MadeVariables _made;

    /// <summary>What it gives each variable.</summary>
    private readonly MadeValues _given;

    /// <summary>The variables of the environment it names, in order.</summary>
    private readonly List<string> _named = [];

    /// <summary>What each place read now stands in, the innermost last: a loop's own variables, or what stood before a function's.</summary>
    private readonly Stack<(IReadOnlyList<string>? Loop, Dictionary<string, Stack<(string Key, bool Text)>> Own, (string Name, int Parameters, bool Macro)? Function)> _places = [];

    /// <summary>What says that the file's own text runs in a place that can hold a name for itself.</summary>
    private readonly string _runs;

    /// <summary>
    /// What says that the file itself can run more than once, so what follows a command in it can run before that too: always
    /// where it is none of a directory, which any command can include again; a directory's its own key, defined once every
    /// file is read (<see cref="OfRun"/>) for each but the configured project's own top, which <c>add_subdirectory</c> can enter
    /// again with another binary directory - whether one does is not worked out, as each call runs again with the file it
    /// stands in, and a module of CMake's own can make one (<c>FetchContent_MakeAvailable</c>) -; and for that top where
    /// something can run it again (<see cref="TopAgain"/>), whether it is the tree's root's or not.
    /// </summary>
    private readonly string _again;

    /// <summary>The file's own name, which what CMake gives a variable here is of (<see cref="MadeValues.Set"/>).</summary>
    private readonly string _file;

    /// <summary>Where the command read now stands among the calls that can run a text of the tree's own (<see cref="MadeValues.Calls"/>).</summary>
    private int _call;

    /// <summary>
    /// The names the place read now holds for itself - its function's parameters, its loops' variables - each with what it is,
    /// the innermost last, and whether it is a macro's parameter, whose value stands in its text where it is read, and which no
    /// command names.
    /// </summary>
    private Dictionary<string, Stack<(string Key, bool Text)>> _own = new(StringComparer.Ordinal);

    /// <summary>The function or macro read now, how many parameters it names, and whether it is a macro; none outside one.</summary>
    private (string Name, int Parameters, bool Macro)? _function;

    /// <summary>
    /// Of each variable the commands read in a row here last wrote - <c>set</c>'s and <c>list</c>'s, none between them that can
    /// change a variable another way but where the tree defines one of their names or watches a variable
    /// (<see cref="MadeValues.Left"/>) - the key that holds its value as it stands now, read in statement order
    /// (<see cref="ValueNow"/>): one forward pass, each command's work the same however long the file. Any other command - a
    /// block's begin or end, a call, an include, one that gives a value nothing tells - lets every one go, so a read after it
    /// takes the variable's whole value, whatever writes it anywhere: what the variable's own key holds is never changed by it.
    /// </summary>
    private Dictionary<string, Kept> _versions = new(StringComparer.Ordinal);

    /// <summary>Where the last <c>set</c> or <c>list</c> read in a row here stands among those of every row (<see cref="MadeValues.InRow"/>).</summary>
    private int _row = -1;

    /// <summary>Where, among those, the last <c>list</c> stands that takes items of a list whose name is made: any a row before it wrote.</summary>
    private int _lessened = -1;

    /// <summary>Whether the command read now runs what nothing here reads, and is said so (<see cref="RunsUnread"/>).</summary>
    private bool _unread;

    /// <summary>Whether the command read now is one <c>cmake_language(DEFER)</c> calls: it runs later, out of the row (<see cref="_versions"/>).</summary>
    private bool _deferred;

    /// <summary>
    /// The variables the file's statements, read in order, say CMake has given a value by now, each with what a read of it here
    /// is of - that value alone, never none (<see cref="MadeValues.Set"/>, <see cref="Standing"/>): those CMake sets on entering
    /// a directory (<see cref="CMakeGlobals.AlwaysSet"/>) from its CMakeLists.txt's start - an included file holds none - and
    /// where its project stands, from the <c>project()</c> it runs at its own level - in no function, macro, loop, condition or block, and not deferred - on, up to the first command that can take one away: one
    /// that gives it a value or unsets it (<see cref="Changes"/>), or one that runs a text that is none of the file's own
    /// statements (<see cref="RunsOthers"/>). The same forward pass as the rest, each command's work the same however long the file.
    /// </summary>
    private Dictionary<string, string> _set = new(StringComparer.Ordinal);

    /// <summary>
    /// Each name of <see cref="_set"/>, by each start of it an underscore ends (<c>PROJECT</c> of <c>PROJECT_SOURCE_DIR</c>,
    /// <c>_x</c> of <c>_x_SOURCE_DIR</c>: an underscore it starts with ends none), so a value given to every variable a
    /// prefix begins lets go of those it begins alone, looked up (<see cref="ChangesBegun"/>); one let go of since kept, and
    /// passed over there. A tree of the words the underscores part, each start a node, so a name is filed by one pass over
    /// it and a prefix found by one over the prefix: linear in their length, no start of a name copied.
    /// </summary>
    private NameStarts _setBegun = new();

    /// <summary>The name of the directory a macro of presets that names one of the tree's stands for; none before one is read (<see cref="Below"/>).</summary>
    private string? _directory;

    /// <summary>How many loops - <c>foreach</c>, <c>while</c> - are open where the file is read now: a command in one can run again after any later in it.</summary>
    private int _loops;

    /// <summary>
    /// Whether the argument evaluated now is one CMake evaluates out of the statements' order - a <c>while</c>'s condition, a
    /// deferred call's words (<see cref="Later"/>, <see cref="Deferring"/>) - decided before it is evaluated, so a read in it is
    /// never of what the statements before it gave alone (<see cref="Standing"/>).
    /// </summary>
    private bool _unordered;

    /// <summary>How many conditions and blocks - <c>if</c>, <c>block</c> - are open where the file is read now: a command in one may not run, or not for what follows it.</summary>
    private int _blocks;

    /// <summary>
    /// The commands of CMake's own that run a text none of the file's own statements is - a file, a package's, a directory's, a
    /// command a variable is watched by, one made of words - which can take away what CMake gave a variable here (<see cref="_set"/>).
    /// </summary>
    private static readonly FrozenSet<string> RunsOthers = new[]
    {
        "add_subdirectory", "cmake_language", "find_dependency", "find_package", "include", "load_cache", "variable_watch",
    }.ToFrozenSet(StringComparer.Ordinal);

    /// <summary>A file's text, to be read.</summary>
    private CMakeFile(string text, MadeVariables made)
    {
        (_text, _made, _given) = (text, made, made.Given);
        var directory = IsDirectorys(made.File);
        _runs = _given.Key(Runs, directory ? Directory : Included);
        _again = directory ? _given.Key(RunsAgain, made.File) : _given.Key(Runs, Called);
        _given.Define(_given.Key(Runs, Called));
        _file = _given.New();

        if (_given.Define(_given.Key("paths", string.Empty)))
        {
            foreach (var place in CMakeGlobals.Places)
            {
                _given.Give(place, new(CMakeGlobals.OfSource.Contains(place) ? TreePath() : FullPath()));
            }
        }

        // Those CMake sets on entering a directory, a full path, stand set as its CMakeLists.txt starts - the top's and each
        // one add_subdirectory enters, which CMake sets all four of again then, whatever the directory above took away
        // (cmState.cxx's CreateBuildsystemDirectorySnapshot, cmStateSnapshot.cxx's SetDirectoryDefinitions) - read in statement
        // order as where a project stands is from its project() on (_set): never none where a read is of them so, and let
        // go of by the same take-away - unset, a value given, list removals, a name made, a text none of the file's own. An
        // included file, which runs in its includer's scope, CMake setting none of them on entering it, holds none - one of
        // that name too, so where a command of the tree can include one (_runs, OfRun), no such file's stand.
        if (directory)
        {
            foreach (var place in CMakeGlobals.AlwaysSet)
            {
                SetAs(place, _given.Set(CMakeGlobals.OfSource.Contains(place) ? TreePath() : FullPath(), _file, _again, unless: _runs));
            }
        }
    }

    /// <summary>Whose variable a command gives a value.</summary>
    private enum Place
    {
        /// <summary>The variable the place read now has by the name.</summary>
        Here,

        /// <summary>The one whoever called it has.</summary>
        Caller,

        /// <summary>The cache's entry.</summary>
        Cache,
    }

    /// <summary>A full path nothing here tells: no variable has its name but one a <c>/</c> stands in.</summary>
    private MadeText FullPath()
    {
        var (begins, ends) = (_given.New(), _given.New());

        _given.Rooted(begins);
        return new([(string.Empty, begins), ("/", null), (string.Empty, ends)]);
    }

    /// <summary>The same of a directory of the tree, so that a file named from it is the tree's (<see cref="MadeValues.InTree"/>).</summary>
    private MadeText TreePath()
    {
        var directory = _given.New();

        _given.Give(directory, new(FullPath()));
        _given.InTree(directory);
        return MadeText.ValueOf(directory);
    }

    /// <summary>How an argument is written.</summary>
    private enum Form
    {
        /// <summary>As it is, each item of it an argument.</summary>
        Unquoted,

        /// <summary>Between double quotes: one argument.</summary>
        Quoted,

        /// <summary>Between brackets: one argument, nothing in it evaluated.</summary>
        Bracket,
    }

    /// <summary>Reads a file, and answers the variables of the environment it names, in order.</summary>
    /// <param name="text">What the file holds.</param>
    /// <param name="made">Where each read whose variable the text does not tell goes, with each value the file gives.</param>
    public static IReadOnlyList<string> Read(string text, MadeVariables made)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(made);

        var file = new CMakeFile(text, made);

        // A file of presets is a JSON object, which no command of CMake's language begins as.
        if (text.AsSpan().TrimStart().StartsWith("{"))
        {
            file.Presets();
        }
        else
        {
            file.Commands();
        }

        return file._named;
    }

    /// <summary>Adds the value a configure is given of a cache entry: <c>-D&lt;name&gt;[:&lt;type&gt;]=&lt;value&gt;</c>.</summary>
    /// <param name="made">What the tree's files give.</param>
    /// <param name="name">The entry's name, with its type where it is given one.</param>
    /// <param name="value">Its value.</param>
    public static void Cached(MadeVariables made, string name, string value)
    {
        ArgumentNullException.ThrowIfNull(made);
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(value);

        Give(made.Given, Untyped(name), Items(value));
    }

    /// <summary>Whether a cache entry is the toolchain's file (<see cref="CMakeAdapter.ToolchainFile"/>), given a type or not.</summary>
    /// <param name="name">The entry's name, with its type where it is given one.</param>
    public static bool IsToolchain(string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        return Untyped(name) == CMakeAdapter.ToolchainFile;
    }

    /// <summary>
    /// Has the toolchain's file be the one the environment names (CMAKE_TOOLCHAIN_FILE's environment variable page) - the
    /// build's, and each preset's of the tree that gives it no other way - where no <c>-D</c> of the configure gives one. What a
    /// preset's gives below that preset's own entry counts too where a preset takes away the entry it inherits (a null one), for
    /// which inherits which is not worked out; never below a <c>toolchainFile</c>, which none takes away: an empty one inherits
    /// as none does (cmCMakePresetsGraph.cxx's InheritString).
    /// </summary>
    /// <param name="made">What the tree's files give.</param>
    /// <param name="toolchain">What the build's environment holds of it; none, or nothing, where it names none.</param>
    public static void OfEnvironment(MadeVariables made, string? toolchain)
    {
        ArgumentNullException.ThrowIfNull(made);

        if (toolchain is { Length: > 0 })
        {
            Cached(made, CMakeAdapter.ToolchainFile, toolchain);
        }

        foreach (var what in made.Given.Defines(made.Given.Key(TakenAway, CMakeAdapter.ToolchainFile)) ? (string[])[Environmental, PassedOver] : [Environmental])
        {
            if (made.Given.Key(what, CMakeAdapter.ToolchainFile) is var presets && made.Given.Defines(presets))
            {
                made.Given.Give(CMakeAdapter.ToolchainFile, new(MadeText.ValueOf(presets)));
            }
        }
    }

    /// <summary>
    /// Has a directory's file be one a command of the tree can include where a <c>project()</c> or an <c>enable_language()</c> runs
    /// one whose name can be that (<see cref="CanBeADirectorysFile"/>), as an <c>include</c> of it has: it runs so in the place of
    /// whoever calls it, CMake setting none of the places of a directory on entering it, and the configured project's own top
    /// can run again. Has each directory's file read but that top be one that can run again (<see cref="_again"/>), and that top
    /// where something can run it again (<see cref="TopAgain"/>) - an <c>add_subdirectory</c> whose source a name that holds no
    /// place begins, then names below it, decided here (<see cref="MadeValues.EntersAbove"/>) -; and, where a file a command of CMake's runs is, or can be, none
    /// of those read (<see cref="MadeValues.GiveOfUnread"/>), what its text can do (<see cref="OfUnread"/>). Told once every file
    /// is read.
    /// </summary>
    /// <param name="made">What the tree's files give.</param>
    /// <param name="directory">
    /// The configured project's directory, from the tree's root as its files are named, by <c>/</c>: <c>.</c> for the root, a
    /// <c>/</c> it ends with none of its name.
    /// </param>
    /// <param name="paths">How the tree's paths compare: as its file system finds names (<see cref="FileSystem.PathCase.In"/>).</param>
    public static void OfRun(MadeVariables made, string directory, StringComparison paths)
    {
        ArgumentNullException.ThrowIfNull(made);
        ArgumentNullException.ThrowIfNull(directory);

        var given = made.Given;
        var at = directory.TrimEnd('/');
        var tops = new List<string>();

        at = at == "." ? string.Empty : at;

        foreach (var file in Work.Each(made.Named))
        {
            if (!IsDirectorys(file))
            {
                continue;
            }

            if (file.AsSpan(0, file.Length - Path.GetFileName(file).Length).TrimEnd('/').Equals(at, paths))
            {
                tops.Add(file);
            }
            else
            {
                given.Define(given.Key(RunsAgain, file));
            }
        }

        if (!given.Defines(TopAgain(given)) && given.EntersAbove(CMakeGlobals.Gives))
        {
            given.Define(TopAgain(given));
        }

        Top();

        if (given.RunsAny(CanBeADirectorysFile, CMakeGlobals.Gives))
        {
            given.Define(given.Key(Runs, Directory));
            given.Define(TopAgain(given));
            Top();
        }

        if (given.GiveOfUnread(made.Named, made.Files, CMakeGlobals.Gives))
        {
            OfUnread(given);
            Top();
        }

        void Top()
        {
            if (given.Defines(TopAgain(given)))
            {
                foreach (var top in tops)
                {
                    given.Define(given.Key(RunsAgain, top));
                }
            }
        }
    }

    /// <summary>
    /// What says that the configured project's own top can run more than once, so what follows a command in it can run before
    /// that too: a key of its own, which no file's name spells, the root's own <see cref="Directory"/> among them. Defined where
    /// something can run that top again: an <c>include</c> of a directory's file, an <c>add_subdirectory</c> whose source
    /// climbs, is rooted or is made, but for one strictly below a place a name holds (<see cref="Enters"/>), a file a
    /// <c>project()</c> runs that can be a directory's,
    /// and a text nothing here reads (<see cref="RunsAnyText"/>); read once every file is read (<see cref="OfRun"/>).
    /// </summary>
    private static string TopAgain(MadeValues given) => given.Key(TopRunsAgain, string.Empty);

    /// <summary>Whether <paramref name="file"/>, a file's path, names a directory's own file (<see cref="Directory"/>), in whatever case it is written.</summary>
    private static bool IsDirectorys(string file) => Path.GetFileName(file).Equals(Directory, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Has a file that is none read (<see cref="MadeValues.GiveOfUnread"/>) be one that can call any function or macro of the
    /// tree's, so each place of those is handed a value nothing tells; and do what any text nothing here reads can
    /// (<see cref="RunsAnyText"/>).
    /// </summary>
    private static void OfUnread(MadeValues given)
    {
        given.Give(Handed(given), new(null));
        RunsAnyText(given, given.New());
    }

    /// <summary>
    /// Has a text nothing here reads run in <paramref name="file"/>: it can define any command, so every call after can be of one
    /// (<see cref="MadeValues.DefinesAnyCommand"/>), watch any variable (<see cref="MadeValues.Watches"/>), and run the configured
    /// project's own top again (<see cref="TopAgain"/>) - <c>add_subdirectory(${CMAKE_SOURCE_DIR} again)</c> -; the one owner
    /// of what such a text can do.
    /// </summary>
    private static void RunsAnyText(MadeValues given, string file)
    {
        given.DefinesAnyCommand();
        given.Watches(file);
        given.Define(TopAgain(given));
    }

    /// <summary>A cache entry's name, without the type it is given.</summary>
    private static string Untyped(string name) => name.IndexOf(':', StringComparison.Ordinal) is >= 0 and var type ? name[..type] : name;

    /// <summary>Gives a variable the items of a value, one item or a list of them.</summary>
    private static void Give(MadeValues given, string name, IEnumerable<MadeText?> items)
    {
        var count = 0;

        given.Define(name);

        foreach (var item in items)
        {
            given.Give(name, new(item));
            count++;
        }

        if (count > 1)
        {
            given.List(name);
        }
    }

    /// <summary>The items of a value written whole.</summary>
    private static IEnumerable<MadeText?> Items(string value) => value.Split(';').Select(MadeText.Writes);

    /// <summary>
    /// Reads a file of presets: each <c>$env{X}</c> and <c>$penv{X}</c> any string of it holds, and what each configure
    /// preset's <c>cacheVariables</c> gives each entry - and the toolchain's, which its <c>toolchainFile</c> names above that
    /// entry (cmake-presets(7): it "takes precedence over any CMAKE_TOOLCHAIN_FILE value"), and its <c>environment</c> where
    /// neither does (<see cref="OfEnvironment"/>). What it says before it stops being JSON stands.
    /// </summary>
    private void Presets()
    {
        var tokens = new JsonTokens(new MemoryStream(Encoding.UTF8.GetBytes(_text)));
        string? section = null, member = null, entry = null, part = null;

        // What the preset read now gives the toolchain's file, each above the next: its toolchainFile, its entry, its environment.
        var toolchains = new IReadOnlyList<MadeText?>?[3];

        try
        {
            while (tokens.Read())
            {
                Work.Step();

                if (tokens.GetString() is { } text)
                {
                    var written = Macros(text);

                    if (tokens.TokenType == JsonTokenType.PropertyName)
                    {
                        // The document's members, a preset's, a cache entry's name, and the members of one written as an object.
                        switch (tokens.CurrentDepth)
                        {
                            case 1:
                                section = text;
                                break;
                            case 3:
                                member = text;
                                break;
                            case 4:
                                entry = text;
                                break;
                            case 5:
                                part = text;
                                break;
                        }
                    }
                    else if (Entry() is { } name)
                    {
                        Gives(name, written ? Items(text) : [Below(text)], named: text.Length > 0);
                    }
                }
                else if (tokens.TokenType is JsonTokenType.True or JsonTokenType.False && Entry() is { } name)
                {
                    Gives(name, [MadeText.Writes(tokens.TokenType == JsonTokenType.True ? "TRUE" : "FALSE")], named: true);
                }
                else if (tokens.TokenType == JsonTokenType.Null && Entry() == CMakeAdapter.ToolchainFile)
                {
                    Gives(CMakeAdapter.ToolchainFile, [], named: false);
                }
                else if (tokens.TokenType == JsonTokenType.EndObject && tokens.CurrentDepth == 2)
                {
                    Toolchain();
                }
            }
        }
        catch (JsonException)
        {
            // CMake reads no such file either.
        }

        Toolchain();

        // Gives an entry what a preset says of it: the toolchain's once the whole preset is read, a toolchainFile or a variable
        // of the environment that names none saying nothing of it, as an entry that is null - but that the entry the preset
        // inherits is not its.
        void Gives(string name, IEnumerable<MadeText?> items, bool named)
        {
            if (name != CMakeAdapter.ToolchainFile)
            {
                Give(_given, name, items);
            }
            else if (items.ToList() is var given && (named || (member == "cacheVariables" && given.Count > 0)))
            {
                toolchains[member switch { "toolchainFile" => 0, "cacheVariables" => 1, _ => 2 }] = given;
            }
            else if (member == "cacheVariables")
            {
                _given.Define(_given.Key(TakenAway, CMakeAdapter.ToolchainFile));
            }
        }

        // Has the toolchain's file be the one the preset read to its end gives, its environment's kept beside its entry's
        // (OfEnvironment), which one that inherits it can take away, as it can no toolchainFile.
        void Toolchain()
        {
            if ((toolchains[0] ?? toolchains[1]) is { } given)
            {
                Give(_given, CMakeAdapter.ToolchainFile, given);
            }

            if (toolchains[0] is null && toolchains[2] is { } environment)
            {
                Give(_given, _given.Key(toolchains[1] is null ? Environmental : PassedOver, CMakeAdapter.ToolchainFile), environment);
            }

            Array.Clear(toolchains);
        }

        // The cache entry the token read last is the value of; none where it is none's.
        string? Entry() => (section, member, tokens.CurrentDepth) switch
        {
            ("configurePresets", "cacheVariables", 4) => entry,
            ("configurePresets", "cacheVariables", 5) when part == "value" => entry,
            ("configurePresets", "toolchainFile", 3) => CMakeAdapter.ToolchainFile,
            ("configurePresets", "environment", 4) when entry == CMakeAdapter.ToolchainFile => entry,
            _ => null,
        };
    }

    /// <summary>
    /// What a preset's string that holds a macro comes to: a path written below the directory of the tree one at its start
    /// names - the project's, or the file of presets' own (cmake-presets(7)'s <c>${sourceDir}</c> and <c>${fileDir}</c>) -
    /// another macro in it left as written, so it names no file read; none where it begins otherwise, which nothing here tells.
    /// </summary>
    private MadeText? Below(string text)
    {
        foreach (var macro in (string[])["${sourceDir}", "${fileDir}"])
        {
            if (text.StartsWith(macro, StringComparison.Ordinal))
            {
                return new([.. MadeText.ValueOf(_directory ??= TreePath().Only!).Terms, .. MadeText.Writes(text[macro.Length..]).Terms]);
            }
        }

        return null;
    }

    /// <summary>
    /// Names each variable of the environment the macros of a preset's string read, and answers whether the string holds no
    /// macro, so that it is what it writes: a macro is a <c>$</c>, the letters of its kind, and a name between braces, to the
    /// first that closes (CMake's <c>ExpandMacros</c>, Source/cmCMakePresetsGraph.cxx).
    /// </summary>
    private bool Macros(string text)
    {
        var none = true;

        for (var at = text.IndexOf('$', StringComparison.Ordinal); at >= 0; at = text.IndexOf('$', at))
        {
            var kind = ++at;

            while (at < text.Length && char.IsAsciiLetter(text[at]))
            {
                Work.Step();
                at++;
            }

            if (at == text.Length || text[at] != '{')
            {
                continue;
            }

            if (text.IndexOf('}', at) is not (>= 0 and var close))
            {
                break;
            }

            none = false;

            if (text[kind..at] is "env" or "penv" && close > at + 1)
            {
                _named.Add(text[(at + 1)..close]);
            }

            at = close;
        }

        return none;
    }

    /// <summary>Reads each command of the file.</summary>
    private void Commands()
    {
        for (var at = 0; at < _text.Length;)
        {
            Work.Step();

            if (Comment(ref at))
            {
                continue;
            }

            if (!char.IsAsciiLetter(_text[at]) && _text[at] != '_')
            {
                at++;
                continue;
            }

            var start = at;

            while (at < _text.Length && (char.IsAsciiLetterOrDigit(_text[at]) || _text[at] == '_'))
            {
                Work.Step();
                at++;
            }

            var command = _text[start..at];

            while (at < _text.Length && _text[at] is ' ' or '\t')
            {
                Work.Step();
                at++;
            }

            if (at < _text.Length && _text[at] == '(')
            {
                at++;

                // What set and unset are given first is what they write, whatever place it has.
                var writes = command.ToLowerInvariant() is "set" or "unset";
                var raw = Arguments(ref at);
                var evaluated = new Argument[raw.Count];
                var later = Later(command) ? 0 : raw.Count;
                var deferring = new Deferring(command);
                List<(int From, Func<string> Said)>? told = null;

                // Each argument evaluated in turn, those CMake evaluates out of the statements' order read so (Standing):
                // whether a call is deferred decided word by word as CMake reads its evaluated words before the call.
                for (var place = 0; place < raw.Count; place++)
                {
                    _unordered = place >= later;
                    evaluated[place] = Evaluated(raw[place], writes && place == 0);

                    if (deferring.Reads && Known(evaluated[place]) is var (word, given))
                    {
                        var (first, last) = (raw[deferring.Names ? place - 1 : place].Start, raw[place].End);

                        evaluated[place] = word;
                        (told ??= []).Add((given, () => $"{command}({_text[first..last]})"));
                    }

                    later = deferring.After(evaluated[place].Word, place) ?? later;
                }

                // A deferred call's own reads by name - of a list it is handed the name of - are out of order too.
                _unordered = deferring.Deferred;
                _unread = false;

                // Each word told by the set before it is a read that is not told where a text of the tree's own can have run
                // since - before what the call runs does anything, a watch it begins among it - said as RunsUnread says one, but
                // where this call is said so already.
                var read = told is null ? null : _given.Tells(told.Min(word => word.From), _file, Again);

                Run(command, evaluated, deferring);
                _unordered = false;

                if (told is not null && !_unread)
                {
                    foreach (var (_, said) in told)
                    {
                        _made.Add(read, said);
                    }
                }
            }
        }
    }

    /// <summary>
    /// Whether CMake evaluates every argument of <paramref name="command"/> out of the statements' order: a <c>while</c>'s
    /// condition - and its <c>endwhile</c>'s, which repeats it - evaluated again after each pass of its body (CMake's while
    /// page). A deferred call's are decided as they are evaluated (<see cref="Deferring"/>).
    /// </summary>
    private static bool Later(string command)
        => command.Equals("while", StringComparison.OrdinalIgnoreCase) || command.Equals("endwhile", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The one decision of whether a <c>cmake_language</c> defers the call it makes, read word by word as CMake reads the
    /// evaluated words before the call (cmCMakeLanguageCommand.cxx): its first word <c>DEFER</c>, past its options and their
    /// values (<c>DIRECTORY</c>, <c>ID</c>, <c>ID_VAR</c>), to its <c>CALL</c>, whose name and words are evaluated "at the
    /// time the deferred call is executed" (CMake's cmake_language page) - quoted or made, as CMake evaluates each before it
    /// compares it; a <c>CALL</c> of <c>cmake_language</c> itself read again so, a deferred one's too. A word whose value is
    /// untold where the decision stands leaves every word after it out of order, and the call deferred: the cautious side.
    /// </summary>
    private sealed class Deferring(string command)
    {
        private enum Reading
        {
            Subcommand,
            Options,
            Value,
            Name,
            Seeking,
            Passing,
            Done,
        }

        private Reading _reading = command.Equals("cmake_language", StringComparison.OrdinalIgnoreCase) ? Reading.Subcommand : Reading.Done;

        /// <summary>Whether the call is deferred, or may be: nothing read after the word that says so clears it, so one a deferred call makes is too.</summary>
        public bool Deferred { get; private set; }

        /// <summary>Whether the word that stands next is one the decision is made by, or the name of the command called.</summary>
        public bool Reads => _reading is not (Reading.Value or Reading.Passing or Reading.Done);

        /// <summary>Whether the word that stands next is the name of the command called, right after its <c>CALL</c>.</summary>
        public bool Names => _reading == Reading.Name;

        /// <summary>Where each <c>CALL</c> it reads as one stands, a <c>cmake_language</c> it calls read again: in turn, the one decision of its calls.</summary>
        public List<int> Calls { get; } = [];

        /// <summary>
        /// Where the first word whose value is untold stands that its subcommand or an option is read of, so it can do anything
        /// (<see cref="RunsUnread"/>) - and call the command after a <c>CALL</c> past it, where one stands
        /// (<see cref="Calls"/>); none where each is told.
        /// </summary>
        public int? Untold { get; private set; }

        /// <summary>Whether, past such a word, no <c>CALL</c> stands, so the call it may make is any.</summary>
        public bool Open { get; private set; }

        /// <summary>
        /// Reads the evaluated word at <paramref name="place"/>: where the arguments CMake evaluates later begin, where it
        /// tells that, the next on; none where it does not.
        /// </summary>
        /// <param name="word">The word, where its value is told.</param>
        /// <param name="place">Where it stands.</param>
        public int? After(string? word, int place)
        {
            Work.Step();

            if (_reading == Reading.Done)
            {
                return null;
            }

            if (_reading == Reading.Passing)
            {
                _reading = Reading.Seeking;
                return null;
            }

            if (_reading == Reading.Seeking)
            {
                // The value of an option names no call, a CALL that is an ID's among them.
                if (word is "DIRECTORY" or "ID" or "ID_VAR")
                {
                    _reading = Reading.Passing;
                }
                else if (word == "CALL")
                {
                    Calls.Add(place);
                    (Open, _reading) = (false, Reading.Name);
                }

                return null;
            }

            if (word is null && _reading != Reading.Value)
            {
                // A made name of a call not deferred is read where it is called (Run).
                if (_reading == Reading.Name)
                {
                    _reading = Reading.Done;
                    return null;
                }

                (Deferred, Untold, Open, _reading) = (true, Untold ?? place, true, Reading.Seeking);
                return place + 1;
            }

            switch (_reading)
            {
                case Reading.Subcommand:
                    _reading = word == "CALL" ? Reading.Name : word == "DEFER" ? Reading.Options : Reading.Done;
                    Deferred |= word == "DEFER";

                    if (word == "CALL")
                    {
                        Calls.Add(place);
                    }

                    return null;

                // The name of what it calls is read on, as a call not deferred's is: a cmake_language reads its own words again.
                case Reading.Options when word == "CALL":
                    _reading = Reading.Name;
                    Calls.Add(place);
                    return place + 1;

                case Reading.Options:
                    _reading = word is "DIRECTORY" or "ID" or "ID_VAR" ? Reading.Value : Reading.Done;
                    return null;

                case Reading.Value:
                    _reading = Reading.Options;
                    return null;

                default:
                    _reading = word!.Equals("cmake_language", StringComparison.OrdinalIgnoreCase) ? Reading.Subcommand : Reading.Done;
                    return null;
            }
        }
    }

    /// <summary>Goes past a comment, where one begins at <paramref name="at"/>: to its bracket's close, or its line's end.</summary>
    private bool Comment(ref int at)
    {
        if (_text[at] != '#')
        {
            return false;
        }

        if (Bracket(at + 1) is { } bracket)
        {
            at = bracket.Past;
            return true;
        }

        while (at < _text.Length && _text[at] != '\n')
        {
            Work.Step();
            at++;
        }

        return true;
    }

    /// <summary>
    /// What stands between the brackets that begin at <paramref name="at"/>, and where what follows them does: none where no
    /// bracket does. One never closed holds the rest of the file.
    /// </summary>
    private (int Start, int End, int Past)? Bracket(int at)
    {
        if (at >= _text.Length || _text[at] != '[')
        {
            return null;
        }

        var open = at + 1;

        while (open < _text.Length && _text[open] == '=')
        {
            Work.Step();
            open++;
        }

        if (open >= _text.Length || _text[open] != '[')
        {
            return null;
        }

        var closing = $"]{_text[(at + 1)..open]}]";
        var start = open + 1;
        var end = _text.IndexOf(closing, start, StringComparison.Ordinal);

        return end < 0 ? (start, _text.Length, _text.Length) : (start, end, end + closing.Length);
    }

    /// <summary>
    /// The arguments of the command whose parenthesis stands right before <paramref name="at"/>, which is left past the one
    /// that closes it: a parenthesis among them is an argument of its own.
    /// </summary>
    private List<(int Start, int End, Form Form)> Arguments(ref int at)
    {
        var arguments = new List<(int Start, int End, Form Form)>();
        var depth = 1;

        while (at < _text.Length)
        {
            Work.Step();

            var character = _text[at];

            if (char.IsWhiteSpace(character))
            {
                at++;
            }
            else if (character is '(' or ')')
            {
                depth += character == '(' ? 1 : -1;
                at++;

                if (depth == 0)
                {
                    return arguments;
                }

                arguments.Add((at - 1, at, Form.Bracket));
            }
            else if (character == '"')
            {
                var start = ++at;

                Quoted(ref at);
                arguments.Add((start, Math.Min(at, _text.Length), Form.Quoted));
                at++;
            }
            else if (Bracket(at) is { } bracket)
            {
                arguments.Add((bracket.Start, bracket.End, Form.Bracket));
                at = bracket.Past;
            }
            else if (!Comment(ref at))
            {
                var start = at;

                Unquoted(ref at);
                arguments.Add((start, Math.Min(at, _text.Length), Form.Unquoted));
            }
        }

        return arguments;
    }

    /// <summary>Goes to the double quote that closes the one right before <paramref name="at"/>.</summary>
    private void Quoted(ref int at)
    {
        while (at < _text.Length && _text[at] != '"')
        {
            Work.Step();
            at += _text[at] == '\\' ? 2 : 1;
        }
    }

    /// <summary>
    /// Goes past an unquoted argument: to a blank, a parenthesis or a comment, but where a piece of it stands between double
    /// quotes, as one written for make does (<c>-Da="b c"</c>), or is one of make's own variables (<c>$(NAME)</c>).
    /// </summary>
    private void Unquoted(ref int at)
    {
        while (at < _text.Length && !char.IsWhiteSpace(_text[at]) && _text[at] is not ('(' or ')' or '#'))
        {
            Work.Step();

            if (_text[at] == '"')
            {
                at++;
                Quoted(ref at);
                at++;
            }
            else if (_text[at] == '$' && at + 1 < _text.Length && _text[at + 1] == '(')
            {
                var close = at + 2;

                while (close < _text.Length && (char.IsAsciiLetterOrDigit(_text[close]) || _text[close] == '_'))
                {
                    Work.Step();
                    close++;
                }

                at = close < _text.Length && _text[close] == ')' ? close + 1 : at + 1;
            }
            else
            {
                at += _text[at] == '\\' ? 2 : 1;
            }
        }
    }

    /// <summary>
    /// What an argument comes to: each item of it as what it is made of, a <c>;</c> it writes parting two. Each read of the
    /// environment in it goes where the file's do, one in a bracket argument too, whose text a command can evaluate, or
    /// configure, once it runs; but not the one it is, where the command writes it (<paramref name="writes"/>).
    /// </summary>
    private Argument Evaluated((int Start, int End, Form Form) argument, bool writes)
    {
        var (start, end, form) = argument;
        var items = new List<MadeText?>();
        var open = new Stack<(MadeTextWriter Outer, int Start, string Opens)>();
        var text = new MadeTextWriter();
        var (within, spreads, cached) = (0, false, false);

        for (var at = start; at < end; at++)
        {
            Work.Step();

            var character = _text[at];

            if (character == '\\' && form != Form.Bracket && at + 1 < end)
            {
                Escaped(text, _text[++at]);
            }
            else if (Opens(at, start, end) is { } opens)
            {
                open.Push((text, at, opens));
                within += Environment(opens) ? 1 : 0;
                text = new();
                at += opens.Length - 1;
            }
            else if (character == '}' && open.TryPop(out var closed))
            {
                var name = text.Take();

                text = closed.Outer;
                spreads = true;

                if (!Environment(closed.Opens))
                {
                    // A cache entry is the tree's, whatever the place read now holds of its name.
                    cached |= closed.Opens == "$CACHE{";
                    text.Write(closed.Opens == "$CACHE{" ? _given.Read(name) : ValueOf(name));
                    continue;
                }

                // One in another's name is said with it, as that one, made of what this one reads, is always said.
                within--;
                text.Write((MadeText?)null);

                if (!writes || closed.Start != start)
                {
                    var read = (closed.Start, End: at + 1);

                    Reads(name, string.Empty, within == 0 ? () => _text[read.Start..read.End] : null);
                }
            }
            else if (character == ';' && open.Count == 0)
            {
                Item();
            }
            else
            {
                text.Write(character);
            }
        }

        // A reference never closed is of no file CMake reads.
        while (open.TryPop(out var never))
        {
            text = never.Outer;
            text.Write((MadeText?)null);
        }

        Item();

        if (form == Form.Bracket)
        {
            items = [.. Items(_text[start..end])];
        }
        else if (form == Form.Quoted && items.Count == 0)
        {
            items.Add(MadeText.Empty);
        }

        return new(start, end, items, spreads && form == Form.Unquoted) { Cached = cached };

        static bool Environment(string opens) => opens.EndsWith("ENV{", StringComparison.Ordinal);

        void Item()
        {
            if (!text.Empty)
            {
                items.Add(text.Take());
            }
        }
    }

    /// <summary>What begins a reference at <paramref name="at"/>, of a variable, a cache entry or the environment; none where none does.</summary>
    private string? Opens(int at, int start, int end)
    {
        // Written with no $ it is read by what it is handed to (if(DEFINED ENV{X})), where it ends no other word.
        if (_text[at] != '$' && (_text[at] != 'E' || (at > start && (char.IsLetterOrDigit(_text[at - 1]) || _text[at - 1] == '_'))))
        {
            return null;
        }

        foreach (var opens in References)
        {
            if (_text.AsSpan(at, end - at).StartsWith(opens, StringComparison.Ordinal))
            {
                return opens;
            }
        }

        return null;
    }

    /// <summary>Writes the character a backslash and <paramref name="character"/> are: none of a line's end, which goes on.</summary>
    private static void Escaped(MadeTextWriter text, char character)
    {
        if (character is not ('\r' or '\n'))
        {
            text.Write(character switch { 't' => '\t', 'r' => '\r', 'n' => '\n', _ => character });
        }
    }

    /// <summary>What the value of the variable a reference names by <paramref name="name"/> comes to is made of.</summary>
    private MadeText? ValueOf(MadeText? name) => name?.Text is { } written ? MadeText.ValueOf(Standing(Of(written))) : _given.Read(name);

    /// <summary>What the value of the variable a command is handed by its name comes to is made of.</summary>
    private MadeText? ValueOfNamed(MadeText? name) => name?.Text is { } written ? MadeText.ValueOf(Standing(Variable(written))) : _given.Read(name);

    /// <summary>
    /// What a read here of <paramref name="variable"/> is of: where the statements read in order say CMake has given it a value
    /// by now (<see cref="_set"/>), that value, never none (<see cref="MadeValues.Set"/>); else the variable, which can be none
    /// too. A read in a function or a macro runs where it is called, one in a loop - a <c>while</c>'s condition among them,
    /// evaluated again after each pass - after what follows it in the loop, and one in a deferred call's words at the end of
    /// the directory (<see cref="_unordered"/>), which statement order here does not tell. What a read of that value is of
    /// holds it where no text of the tree's own has run since it was given (<see cref="MadeValues.Standing"/>).
    /// </summary>
    private string Standing(string variable)
        => _function is null && _loops == 0 && !_unordered && _set.TryGetValue(variable, out var set) ? _set[variable] = _given.Standing(set, variable) : variable;

    /// <summary>
    /// Lets go of what the statements read in order say CMake gave the variable <paramref name="name"/> names (<see cref="_set"/>),
    /// where a command here gives it a value or unsets it: of every one, where its name is made. A command in a function or a
    /// macro runs where it is called, which a call lets go of every one for.
    /// </summary>
    private void Changes(MadeText? name)
    {
        if (_function is not null)
        {
            return;
        }

        if (name?.Text is { } written)
        {
            _set.Remove(written);
        }
        else if (_set.Count > 0)
        {
            (_set, _setBegun) = (new(StringComparer.Ordinal), new());
        }
    }

    /// <summary>Has <paramref name="name"/> stand set, a read of it here of <paramref name="key"/> (<see cref="_set"/>), each start of it an underscore ends kept (<see cref="_setBegun"/>).</summary>
    private void SetAs(string name, string key)
    {
        _set[name] = key;

        var node = _setBegun;
        var from = 0;

        for (var at = NameStarts.Next(name, 0); at >= 0; at = NameStarts.Next(name, at))
        {
            node = node.Below(name.AsSpan(from, at - from));
            node.Names.Add(name);
            from = at + 1;
        }
    }

    /// <summary>
    /// The names held set, by each start of them an underscore ends (<see cref="_setBegun"/>): a node for each word the
    /// underscores part, the names whose start ends there kept by it.
    /// </summary>
    private sealed class NameStarts
    {
        private readonly Dictionary<string, NameStarts> _below = new(StringComparer.Ordinal);

        /// <summary>The names this start begins, and an underscore after it.</summary>
        public List<string> Names { get; } = [];

        /// <summary>The underscore after <paramref name="at"/> in <paramref name="text"/> - one it starts with none - or -1.</summary>
        public static int Next(string text, int at)
            => at + 1 < text.Length ? text.IndexOf('_', at + 1) : -1;

        /// <summary>The node of this start and <paramref name="word"/> after it, made where none is: a step for the word, and one a character of it.</summary>
        public NameStarts Below(ReadOnlySpan<char> word)
        {
            Work.Steps(word.Length + 1);

            if (_below.GetAlternateLookup<ReadOnlySpan<char>>().TryGetValue(word, out var below))
            {
                return below;
            }

            below = new NameStarts();
            _below[word.ToString()] = below;
            return below;
        }

        /// <summary>The node of <paramref name="prefix"/>, read word by word as a name is filed; none where no name begins with it.</summary>
        public NameStarts? Of(string prefix)
        {
            var node = this;
            var from = 0;

            for (var at = Next(prefix, 0); ; at = Next(prefix, at))
            {
                var end = at < 0 ? prefix.Length : at;

                Work.Steps(end - from + 1);

                if (!node._below.GetAlternateLookup<ReadOnlySpan<char>>().TryGetValue(prefix.AsSpan(from, end - from), out var below))
                {
                    return null;
                }

                if (at < 0)
                {
                    return below;
                }

                (node, from) = (below, at + 1);
            }
        }
    }

    /// <summary>
    /// Lets go of what <see cref="_set"/> says of each variable <paramref name="prefix"/> and an underscore begin, given a value
    /// here by a command that gives each it begins one (<c>DISTRIB_INFO</c>, <c>CONFLICTING_DEPENDENCIES_PREFIX</c>) - each
    /// looked up by the prefix, of every one where the prefix is made; and, as <see cref="Changes"/>, of none in a function or
    /// a macro. Whose place it is given in is looked up apart (<see cref="When"/>).
    /// </summary>
    private void ChangesBegun(MadeText? prefix)
    {
        if (_function is not null)
        {
            return;
        }

        if (prefix?.Text is not { } written)
        {
            Changes(null);
            return;
        }

        // Each kept name gone through once: the prefix's list let go of with them.
        if (_setBegun.Of(written) is { } begun)
        {
            foreach (var name in begun.Names)
            {
                Work.Step();
                _set.Remove(name);
            }

            begun.Names.Clear();
        }
    }

    /// <summary>
    /// What the value of the variable a command is handed by its name is as it stands at that command: what this place's
    /// writes in a row before it left it (<see cref="_versions"/>) - and its whole value too where a text of the tree's own can
    /// have run since, told once every file is read (<see cref="MadeValues.Left"/>) - else its whole value
    /// (<see cref="ValueOfNamed"/>).
    /// </summary>
    private MadeText? ValueNow(MadeText? name)
        => name?.Text is { } written && Variable(written) is var variable && _versions.TryGetValue(variable, out var now)
            ? MadeText.ValueOf(_given.Left(now.Key, variable, now.From, _file, Again))
            : ValueOfNamed(name);

    /// <summary>What says that what follows the command read now in the file can run before it too: always in a loop, a function or a macro, else where the file can run again.</summary>
    private string Again => _function is not null || _loops > 0 ? _given.Key(Runs, Called) : _again;

    /// <summary>
    /// Keeps what the variable <paramref name="target"/> names here holds once this command has written it - its value as
    /// it stood before, where the command adds to it (<paramref name="adds"/>), and <paramref name="items"/> - for the
    /// commands after it in a row (<see cref="_versions"/>). A variable whose name is made can be any: every one is let go.
    /// </summary>
    private void Version(Argument target, IEnumerable<MadeText?> items, bool adds)
    {
        if (_deferred || target.Name?.Text is not { } written)
        {
            LetGo();
            return;
        }

        var variable = Variable(written);
        var version = _given.New();
        MadeText?[] before = adds ? [ValueNow(target.Name)] : [];

        Give(_given, version, [.. before, .. items]);
        _versions[variable] = new(version, _row);
    }

    /// <summary>
    /// Has what this place's writes in a row left the variable <paramref name="name"/> names be possibly less than it says: a
    /// <c>list</c> took items of it, and can have left none. A read of it as a list goes on with it, as all it can be
    /// (<see cref="ValueNow"/>); no word is told by it (<see cref="Known"/>). Of each written before here, where the name is made.
    /// </summary>
    private void Lessened(MadeText? name)
    {
        if (name?.Text is not { } written)
        {
            _lessened = _row;
        }
        else if (Variable(written) is var variable && _versions.TryGetValue(variable, out var version))
        {
            _versions[variable] = version with { Less = true };
        }
    }

    /// <summary>
    /// Lets go of what every write in a row left (<see cref="_versions"/>): a read takes each variable's whole value. A new,
    /// empty table in place of one that holds any, so letting go costs the same however many a row once held.
    /// </summary>
    private void LetGo()
    {
        if (_versions.Count > 0)
        {
            _versions = new(StringComparer.Ordinal);
        }
    }

    /// <summary>Lets go of what this place's writes in a row left the variable <paramref name="target"/> names: a read takes its whole value.</summary>
    private void Unversioned(Argument target)
    {
        if (target.Name?.Text is { } written)
        {
            _versions.Remove(Variable(written));
        }
        else
        {
            LetGo();
        }
    }

    /// <summary>The variable a command of the place read now has by the name <paramref name="name"/>: as of a reference, but a macro's parameter, which is none.</summary>
    private string Variable(string name) => _own.TryGetValue(name, out var own) && own.Peek().Text ? name : Of(name);

    /// <summary>Adds a read of the variable of the environment <paramref name="name"/> and <paramref name="after"/> make.</summary>
    private void Reads(MadeText? name, string after, Func<string>? said)
    {
        if (name?.Text is not { } written)
        {
            _made.Add(name is null ? null : new([.. name.Terms, .. MadeText.Writes(after).Terms]), said);
        }
        else if (written.Length > 0)
        {
            _named.Add(written + after);
        }
    }

    /// <summary>
    /// The variable <paramref name="name"/> is where it is read or written now: a loop's own, a parameter, or what a function
    /// is called with besides (<c>ARGN</c>, <c>ARGV</c>, <c>ARGV0</c>); else the tree's of that name.
    /// </summary>
    private string Of(string name)
    {
        if (_own.TryGetValue(name, out var own))
        {
            return own.Peek().Key;
        }

        if (_function is not { } function || !name.StartsWith("ARG", StringComparison.Ordinal))
        {
            return name;
        }

        if (name is "ARGN" or "ARGV")
        {
            return From(function.Name, name == "ARGN" ? function.Parameters : 0);
        }

        if (!name.StartsWith("ARGV", StringComparison.Ordinal) || !int.TryParse(name.AsSpan(4), System.Globalization.NumberStyles.None, null, out var at))
        {
            return name;
        }

        var argument = At(function.Name, at);

        // A place some call has is given what stands past it already (Places); one none has, what stands past any, every list
        // before it - which of the two is known only once every file is read.
        if (_given.Define(_given.Key($"read {at}", function.Name)))
        {
            var read = _given.Key($"read past {at}", function.Name);

            _given.GiveUnless(_given.Key($"place {at}", function.Name), read, _given.Key("past any", function.Name));
            Besides(argument, read);
        }

        return argument;
    }

    /// <summary>What <paramref name="function"/> is called with at a place.</summary>
    private string At(string function, int at) => _given.Key($"argument {at}", function);

    /// <summary>What <paramref name="function"/> is called with from a place on.</summary>
    private string From(string function, int at) => _given.Key($"from {at}", function);

    /// <summary>What <paramref name="function"/> is called with that can stand at a place and at each after it.</summary>
    private string Past(string function, int at) => _given.Key($"past {at}", function);

    /// <summary>What is handed to a command whose name a call makes: any the tree defines can be it.</summary>
    private string Anyone => _given.Key("handed", "any");

    /// <summary>What a file nothing here reads hands each place of a function or a macro of the tree's, which it can call (<see cref="OfUnread"/>).</summary>
    private static string Handed(MadeValues given) => given.Key("handed", "by one unread");

    /// <summary>Has <paramref name="function"/> have each place up to <paramref name="to"/>: each made once, however many calls have it.</summary>
    private void Places(string function, int to)
    {
        for (var at = to; at >= 0 && _given.Define(_given.Key($"place {at}", function)); at--)
        {
            var (here, from, past) = (At(function, at), From(function, at), Past(function, at));

            _given.Give(from, new(MadeText.ValueOf(here), Whole: false));
            _given.Give(from, new(MadeText.ValueOf(From(function, at + 1))));
            _given.Define(From(function, at + 1));
            _given.List(from);

            Besides(here, past);
            _given.Give(past, new(MadeText.ValueOf(at > 0 ? Past(function, at - 1) : Anyone)));
            _given.Define(Anyone);
            _given.Give(_given.Key("past any", function), new(MadeText.ValueOf(past)));
        }
    }

    /// <summary>
    /// Gives <paramref name="place"/>, one of a function's or a macro's, what can stand there besides what a call of the tree's
    /// writes for it: what <paramref name="past"/> is - an item of a list handed before it, or what is handed to a command whose
    /// name a call makes - and what a file nothing here reads, which can call it, hands it (<see cref="OfUnread"/>). CMake can
    /// call it with any of them, so where one is not told, neither is the place. The one owner of both, whether a call of the
    /// tree's has the place (<see cref="Places"/>) or a read alone names it (<see cref="Of"/>): then what stands past each place
    /// any call has, where none has this one, which is known once every file is read.
    /// </summary>
    private void Besides(string place, string past)
    {
        _given.Give(place, new(MadeText.ValueOf(past), Whole: false));
        _given.Define(past);
        _given.Give(place, new(MadeText.ValueOf(Handed(_given)), Whole: false));
        _given.Define(Handed(_given));
    }

    /// <summary>
    /// Adds what <paramref name="arguments"/> hand <paramref name="function"/>, wherever it is defined: each at its place, and,
    /// from the first that is a variable's value on, at each after that too (<see cref="Argument.Spreads"/>).
    /// </summary>
    private void Hands(string function, IReadOnlyList<Argument> arguments)
    {
        string? past = null;

        for (var at = 0; at < arguments.Count; at++)
        {
            var argument = arguments[at];

            Places(function, at);
            past ??= argument.Spreads ? Past(function, at) : null;

            Hands(At(function, at), argument);

            if (past is not null)
            {
                Hands(past, argument);
            }
        }
    }

    /// <summary>Gives <paramref name="place"/>, of a function's call, what <paramref name="argument"/> comes to.</summary>
    private void Hands(string place, Argument argument)
    {
        foreach (var item in argument.Items)
        {
            _given.Give(place, new(item, Whole: !argument.Spreads));
        }

        if (argument.Items.Count > 1 && !argument.Spreads)
        {
            _given.List(place);
        }
    }

    /// <summary>
    /// The variable a command gives a value by the name <paramref name="name"/>, and what says that it can be one a place that
    /// calls this one holds for itself (<see cref="MadeValues.Named"/>): none where it can be no other place's. A name made of
    /// others' values can be one this place holds itself, which is reached as any other.
    /// </summary>
    private (MadeText? Name, string? When) Given(MadeText? name, Place place)
    {
        // What CMake gave it here may be gone after this, the cache's and the caller's too: a cache entry given a value can
        // remove the variable of its name (policy CMP0126), and whose place the caller's is, in a file included, is not worked out.
        Changes(name);

        if (place == Place.Here && name?.Text is { } written && Variable(written) is var variable && variable != written)
        {
            return (MadeText.Writes(variable), null);
        }

        return (name, When(name, place));
    }

    /// <summary>
    /// Whose place a variable <paramref name="name"/> names gets a value given at <paramref name="place"/> (<see cref="MadeValues.Named"/>'s
    /// when), looked up alone: what the value takes away is <see cref="Given"/>'s, or, where a command runs a text none of the
    /// file's own, <see cref="RunsOthers"/>'.
    /// </summary>
    private string? When(MadeText? name, Place place) => place switch
    {
        Place.Cache => null,
        Place.Caller => _given.Key(Runs, Called),
        _ when _function is { Macro: true } || (name?.Text is null && _own.Count > 0) => _given.Key(Runs, Called),
        _ => _function is null ? _runs : null,
    };

    /// <summary>The variable <paramref name="argument"/> names, to be given a value, whose <paramref name="place"/> says.</summary>
    private string Target(Argument argument, Place place = Place.Here)
    {
        var (name, when) = Given(argument.Name, place);

        return _given.Named(name, when: when);
    }

    /// <summary>
    /// Reads what one command says, its arguments evaluated; one <c>cmake_language</c> calls, now or later, as the call it is.
    /// </summary>
    /// <param name="command">Its name, as written.</param>
    /// <param name="arguments">Its arguments.</param>
    /// <param name="deferring">Whether the call it makes is deferred, or may be, and where its calls stand (<see cref="Deferring"/>, the one decision of it).</param>
    private void Run(string command, ArraySegment<Argument> arguments, Deferring deferring)
    {
        _deferred = deferring.Deferred;
        var offset = 0;

        // One whose subcommand or option is untold can evaluate any text.
        if (deferring.Untold is { } word)
        {
            RunsUnread(command, _text[arguments[word].Start..arguments[word].End]);
        }

        // Each call it makes, where the one decision read it (a cmake_language it calls read again); one whose subcommand or
        // option is untold, no CALL past it, can be any call.
        for (var level = 0; level <= deferring.Calls.Count; level++)
        {
            var untold = level == deferring.Calls.Count && deferring.Open;

            if (level == deferring.Calls.Count && !untold)
            {
                break;
            }

            var calls = untold ? arguments.Count : deferring.Calls[level] - offset;

            if (!untold && calls + 1 >= arguments.Count)
            {
                break;
            }

            var rest = untold ? arguments : arguments[(calls + 2)..];

            // What its own words before the call give: the variable a deferred call's id is given (ID_VAR).
            if (!untold)
            {
                Gives("cmake_language", arguments[..calls]);
            }

            // Of a command whose name is untold, what it is handed is each the tree defines can be; and each of CMake's own can
            // be it too, which gives a variable it is handed by its name a value nothing tells.
            if (untold || arguments[calls + 1].Word is not { } called)
            {
                if (!untold)
                {
                    RunsUnread(command, _text[arguments[calls].Start..arguments[calls + 1].End]);
                }

                foreach (var argument in rest)
                {
                    Hands(Anyone, argument);
                }

                GivesUnless(_given.New(), rest);
                LetGo();
                Changes(null);
                return;
            }

            (command, arguments, offset) = (called, rest, deferring.Calls[level] + 2);
        }

        var name = command.ToLowerInvariant();

        Hands(name, arguments);

        // A command the tree defines over one of CMake's is that one's still by its name after an underscore.
        var own = name.TrimStart('_');

        var before = own == "project" ? ProjectIncludes(arguments, "_BEFORE") : [];
        var after = own == "project" ? [.. ProjectIncludes(arguments, string.Empty), .. LanguageIncludes(arguments, 1, project: true)]
            : own == "enable_language" ? LanguageIncludes(arguments, 0, project: false)
            : [];

        // Wherever it runs, a file one of those names that is none read can give any variable a value (GiveOfUnread).
        _given.Runs([.. before, .. after], When(null, Place.Here));

        // Run where it stands, a call can run a text of the tree's own: the command, where the tree defines one of its name
        // (macro(add_library)), and each file project() includes, before it sets where the project stands and after, where
        // the variable that names it can name a file (CMake's project page, MadeValues.Settled.Run, as the values settle) - the top's, the toolchain's and the rules'
        // overrides among those after, read as it enables its languages, as enable_language() reads them too
        // (LanguageIncludes); a watch of a variable runs its command at each read of it from then on.
        if (_function is null)
        {
            if (own == "project")
            {
                _given.Calls(null, before);
            }

            _call = _given.Calls(_given.Key(Command, name), after);
        }

        if (own == "variable_watch")
        {
            _given.Watches(_file);
        }

        // Only set and list run now keep what the writes in a row left (each says what it changes) - where the tree defines none
        // of its name, which a word told by one of them, and a read by the next, is asked of once every file is read
        // (MadeValues.Tells, MadeValues.Left); any other can change a variable another way, or begins or ends a block whose
        // commands do not run in this order.
        if (_deferred || own is not ("set" or "list"))
        {
            LetGo();
        }
        else
        {
            _row = _given.InRow(_given.Key(Command, name));
        }

        // A text that runs here and is none of the file's statements can take away what CMake gave a variable (_set).
        if (RunsOthers.Contains(own))
        {
            Changes(null);
        }

        // Where a loop, a condition or a block opens or closes; a foreach's are its own place's (Goes).
        switch (own)
        {
            case "while":
                _loops++;
                break;
            case "endwhile" when _loops > 0:
                _loops--;
                break;
            case "if" or "block":
                _blocks++;
                break;
            case "endif" or "endblock" when _blocks > 0:
                _blocks--;
                break;
        }

        string? Word(int at) => at >= 0 && at < arguments.Count ? arguments[at].Word : null;

        switch (own)
        {
            case "function" or "macro":
                Opened(arguments, macro: own == "macro");
                return;

            case "endfunction" or "endmacro" when _places.TryPeek(out var place) && place.Loop is null:
                (_, _own, _function) = _places.Pop();
                return;

            case "foreach":
                Goes(arguments);
                _loops++;
                return;

            case "endforeach" when _places.TryPeek(out var loop) && loop.Loop is { } held:
                _places.Pop();
                _loops--;

                foreach (var variable in held)
                {
                    _own[variable].Pop();

                    if (_own[variable].Count == 0)
                    {
                        _own.Remove(variable);
                    }
                }

                return;

            case "set" when arguments.Count > 0:
                Set(arguments);
                return;

            // What it removes from the environment is no variable's.
            case "unset" when arguments.Count > 0:
                if (!_text.AsSpan(arguments[0].Start, arguments[0].End - arguments[0].Start).StartsWith("ENV{", StringComparison.Ordinal))
                {
                    Changes(arguments[0].Name);
                }

                return;

            case "set_property" when arguments.Count > 0 && Word(0) is null or "CACHE":
                Entries(arguments);
                return;

            case "option" when arguments.Count > 0:
                Give(_given, Target(arguments[0], Place.Cache), arguments.Count > 2 ? arguments[2].Items : [MadeText.Writes("OFF")]);
                return;

            case "project" when arguments.Count > 0:
                Projected(arguments);
                return;

            case "list" when arguments.Count > 1 && Listed(Word(0)?.ToUpperInvariant(), arguments):
                return;

            case "string" when arguments.Count > 1 && Put(Word(0)?.ToUpperInvariant(), arguments):
                return;

            case "cmake_parse_arguments":
                Parsed(arguments);
                return;

            case "load_cache" when arguments.Count > 0:
                Loaded(arguments);
                return;

            // A function's own variables, given its caller's of their names (return's manual).
            case "return" when Word(0) == "PROPAGATE":
                foreach (var variable in arguments.Skip(1))
                {
                    _given.Give(Target(variable, Place.Caller), new(ValueOfNamed(variable.Name)));
                }

                return;

            case "include" when arguments.Count > 0:
                if (CanBeADirectorysFile(arguments[0].Name))
                {
                    _given.Define(_given.Key(Runs, Directory));
                    _given.Define(TopAgain(_given));
                }

                RunsFiles();
                break;

            case "add_subdirectory" when arguments.Count > 0:
                Enters(arguments[0]);
                break;

            // What it evaluates is a text of commands, which nothing here reads as one.
            case "cmake_language" when Word(0) == "EVAL":
                RunsUnread(command, "EVAL");
                return;

            case "find_package" or "find_dependency" when arguments.Count > 0:
                var package = arguments[0];

                Reads(package.Name, PackageDirectory, () => $"{command}({_text[package.Start..package.End]})");

                // What finds it gives variables that begin as its name does values of its own (cmake-developer(7)), here - what
                // that takes away taken by the text it runs (RunsOthers).
                _given.GiveBegun(package.Name, "_", When(null, Place.Here));
                RunsFiles();
                break;
        }

        // Says that a file's own text can run where a name is held.
        void RunsFiles()
        {
            if (_places.Count > 0)
            {
                _given.Define(_given.Key(Runs, Included));
            }
        }

        if (own.StartsWith("find_", StringComparison.Ordinal))
        {
            for (var at = 2; at < arguments.Count; at++)
            {
                if (Word(at - 1) == "ENV")
                {
                    var (start, end) = (arguments[at - 1].Start, arguments[at].End);

                    Reads(arguments[at].Name, string.Empty, () => _text[start..end]);
                }
            }
        }

        // A form of set or list read as none of those above gives its variables a value nothing tells here; every other command
        // let go before it ran (the one owner of that, above).
        if (own is "set" or "list")
        {
            LetGo();
        }

        if (!GivingNone.Contains(own))
        {
            Gives(own, arguments);
        }
    }

    /// <summary>
    /// What a call of <paramref name="command"/> that runs a text, or a command, nothing here reads does, the one owner of it
    /// - <c>cmake_language</c>'s <c>EVAL</c>, one whose subcommand is untold, so that it can be that, and a <c>CALL</c> of a
    /// command whose name is: what it reads is said as a read that is not told, and it can define any command and watch any
    /// variable (<see cref="RunsAnyText"/>).
    /// One whose word the <c>set</c> before it tells does the same where a text of the tree's own can have run between, which is
    /// told once every file is read (<see cref="MadeValues.Tells"/>).
    /// </summary>
    /// <param name="command">The call's command, as written.</param>
    /// <param name="words">Those of its words that say so, as written.</param>
    private void RunsUnread(string command, string words)
    {
        _unread = true;
        _made.Add(null, () => $"{command}({words})");
        RunsAnyText(_given, _file);
    }

    /// <summary>
    /// <paramref name="argument"/> as the word it is told to be here, with where the <c>set</c> that gave it stands
    /// (<see cref="Kept.From"/>): where it is one variable's value alone, which that <c>set</c> left one word and no
    /// <c>list</c> after it in the row can have taken any of (<see cref="_versions"/>); none else, as where it is evaluated out
    /// of the statements' order (<see cref="_unordered"/>), and what the variable holds then is not told, or where it is a
    /// cache entry's value (<c>$CACHE{c}</c>), which a <c>set</c> of the variable of its name does not give. Whether a text of
    /// the tree's own can have run since is told once every file is read (<see cref="MadeValues.Tells"/>).
    /// </summary>
    private (Argument Word, int From)? Known(Argument argument)
        => !_unordered && !argument.Cached && argument.Items is [{ Only: { } of }]
            && _versions.TryGetValue(of, out var version) && !version.Less && version.From > _lessened
            && _given.Of(version.Key) is [{ Text: { Text.Length: > 0 } told }]
            ? (argument with { Items = [told], Spreads = false }, version.From)
            : null;

    /// <summary>What the commands in a row left a variable (<see cref="_versions"/>).</summary>
    /// <param name="Key">The key that holds its value.</param>
    /// <param name="From">Where the one that wrote it last stands among those of every row (<see cref="MadeValues.InRow"/>).</param>
    /// <param name="Less">Whether one after that can have taken items of it, so it may hold less than its value, or none.</param>
    private readonly record struct Kept(string Key, int From, bool Less = false);

    /// <summary>
    /// Gives each variable a command no other reading here tells gives one a value nothing tells: of CMake's own, those its
    /// manual says (<see cref="Giving"/>); each written after a word that says so (<c>OUTPUT_VARIABLE x</c>,
    /// <see cref="Naming"/>), and each a prefix so written begins (<see cref="Prefixing"/>; and of the system's facts, those of
    /// the file that tells which system it is, <c>DISTRIB_INFO</c>); and, of a command that is none of CMake's, each it is
    /// handed by its name, however that is made, unless the tree's files define that command, whose own text says what it gives.
    /// </summary>
    private void Gives(string command, IReadOnlyList<Argument> arguments)
    {
        // The directory a deferred call is of says nothing of which of its forms it is.
        IReadOnlyList<Argument> form = command == "cmake_language" && arguments is [{ Word: "DEFER" }, { Word: "DIRECTORY" }, _, ..]
            ? [arguments[0], .. arguments.Skip(3)]
            : arguments;

        string Words(int count) => string.Join(' ', form.Take(count).Select(argument => argument.Word?.ToLowerInvariant()).Prepend(command));

        var first = form.Count > 0 ? form[0].Word : null;
        var known = Giving.GetValueOrDefault(command) ?? Giving.GetValueOrDefault(Words(1)) ?? Giving.GetValueOrDefault(Words(2));
        var places = known ?? (command, first) switch
        {
            // A hash, whose variable a file's follows and a string's stands before.
            ("string", not null) => [1],
            ("file", { } hash) when hash.StartsWith("MD5", StringComparison.OrdinalIgnoreCase) || hash.StartsWith("SHA", StringComparison.OrdinalIgnoreCase) => [2],
            _ => [],
        };

        // What it makes of a path goes to another variable, where it names one, and the path's own keeps what it held.
        if (command == "cmake_path" && arguments.Any(argument => argument.Word == "OUTPUT_VARIABLE"))
        {
            places = [];
        }

        // The files a pattern finds are named by their whole paths, but where a word asks for another form.
        var value = known is not null && command == "file" && first!.StartsWith("GLOB", StringComparison.OrdinalIgnoreCase)
            && !arguments.SelectMany(argument => argument.Items).Any(item => item is null or { Only: not null } or { Text: "RELATIVE" }) ? FullPath() : null;

        foreach (var at in places.Select(at => at < 0 ? form.Count + at : at).Where(at => at >= 0 && at < form.Count))
        {
            _given.Give(Target(form[at]), new(value));
        }

        var naming = Naming.GetValueOrDefault(command);
        var prefixing = Prefixing.GetValueOrDefault(command);

        for (var at = 1; at < arguments.Count; at++)
        {
            if (arguments[at - 1].Word is not { } word)
            {
                continue;
            }

            if (word.EndsWith("_VARIABLE", StringComparison.Ordinal) || word.EndsWith("_VAR", StringComparison.Ordinal) || naming?.Contains(word) == true)
            {
                _given.Give(Target(arguments[at]), new(null));
            }
            else if (word == prefixing)
            {
                // Any variable its prefix begins, which may be one CMake gave here.
                ChangesBegun(arguments[at].Name);
                _given.GiveBegun(arguments[at].Name, "_", When(null, Place.Here));
            }
        }

        // What the file that tells which system it is says, each by its name after the variable's and an underscore.
        if (command == "cmake_host_system_information" && arguments is [{ Word: "RESULT" }, var result, ..] && arguments.Any(argument => argument.Word == "DISTRIB_INFO"))
        {
            ChangesBegun(result.Name);
            _given.GiveBegun(result.Name, "_", When(null, Place.Here));
        }

        if (known is not null || Forms.Contains(command))
        {
            return;
        }

        // None of CMake's own: a function or a macro of the tree's, whose text can take away what CMake gave a variable here.
        Changes(null);
        GivesUnless(_given.Key(Command, command), arguments);
    }

    /// <summary>Has each variable <paramref name="arguments"/> name be given a value nothing tells, unless the tree's files define <paramref name="unless"/>.</summary>
    private void GivesUnless(string unless, IEnumerable<Argument> arguments)
    {
        foreach (var item in arguments.SelectMany(argument => argument.Items))
        {
            var (name, when) = Given(item, Place.Here);

            _given.GiveUnless(unless, name, when);
        }
    }

    /// <summary>
    /// Reads what <c>load_cache</c> gives: each entry it names a variable its prefix begins, of a value nothing here tells; or,
    /// in its other form, any entry of another build's cache, so any variable (load_cache's manual).
    /// </summary>
    private void Loaded(IReadOnlyList<Argument> arguments)
    {
        if (arguments.Count > 2 && arguments[1].Word == "READ_WITH_PREFIX")
        {
            foreach (var entry in arguments.Skip(3).SelectMany(argument => argument.Items))
            {
                _given.Give(Named(arguments[2].Name, entry, between: string.Empty), new(null));
            }

            return;
        }

        _given.Give(_given.Named(null), new(null));
    }

    /// <summary>
    /// Hands the function of the tree's files that <c>list</c> calls after <paramref name="word"/> what each call is given
    /// (list's manual): <paramref name="items"/> items of the list, each at its place, and the name of its caller's variable it
    /// is to give what it makes, which no file names. A function whose name is made is any the tree defines. What it calls can
    /// give any variable of this place's a value (<c>PARENT_SCOPE</c>), or unset one: none of what the writes in a row left stands
    /// after it, nor what CMake gave a variable (<see cref="_set"/>).
    /// </summary>
    /// <param name="arguments">The command's arguments.</param>
    /// <param name="word">The word the function's name follows.</param>
    /// <param name="items">How many items each call is handed.</param>
    /// <param name="list">The list as it stands at the command, in statement order (<see cref="ValueNow"/>): never what the command gives it.</param>
    private void Calls(IReadOnlyList<Argument> arguments, string word, int items, MadeText? list)
    {
        var by = Enumerable.Range(2, Math.Max(arguments.Count - 2, 0)).FirstOrDefault(at => arguments[at - 1].Word == word);

        if (by == 0)
        {
            return;
        }

        var (item, made) = (new MadeValue(list, Whole: false), new MadeValue(MadeText.Writes(_given.New())));

        LetGo();
        Changes(null);

        if (arguments[by].Word?.ToLowerInvariant() is not { } function)
        {
            _given.Give(Anyone, item);
            _given.Give(Anyone, made);
            return;
        }

        Places(function, items);

        for (var at = 0; at < items; at++)
        {
            _given.Give(At(function, at), item);
        }

        _given.Give(At(function, items), made);
    }

    /// <summary>Goes into a function, or a macro: its parameters are its own, each what its calls hand it.</summary>
    private void Opened(IReadOnlyList<Argument> arguments, bool macro)
    {
        var parameters = arguments.Skip(1).Select(argument => argument.Word).ToList();

        _places.Push((null, _own, _function));
        _own = new(StringComparer.Ordinal);

        // One whose own name is made is called by a name no call is known by.
        var name = (arguments.Count > 0 ? arguments[0].Word?.ToLowerInvariant() : null) ?? _given.New();
        var called = arguments.Count > 0 && arguments[0].Word is not null;

        _function = (name, parameters.Count, macro);
        Places(name, parameters.Count);
        _given.Define(_given.Key(Command, name));

        // One whose name is made can be any command, every call of which can then run it.
        if (!called)
        {
            _given.DefinesAnyCommand();
        }

        for (var at = 0; at < parameters.Count; at++)
        {
            if (!called)
            {
                _given.Give(At(name, at), new(null));
            }

            if (parameters[at] is { } parameter)
            {
                Holds(parameter, At(name, at), macro);
            }
        }
    }

    /// <summary>Has the place read now hold <paramref name="name"/> for itself, as <paramref name="key"/>, which each place that runs in this one can give a value, but where it is a macro's parameter (<paramref name="text"/>).</summary>
    private void Holds(string name, string key, bool text = false)
    {
        if (!_own.TryGetValue(name, out var own))
        {
            _own[name] = own = [];
        }

        own.Push((key, text));
        _given.Give(_given.Key(MadeValues.Held, name), new(MadeText.ValueOf(key)));

        if (!text)
        {
            _given.Give(key, new(MadeText.ValueOf(_given.Reached(name))));
        }
    }

    /// <summary>Goes into a loop: its variable is its own, each item it goes through.</summary>
    private void Goes(ArraySegment<Argument> arguments)
    {
        var loop = new List<string>();

        _places.Push((loop, _own, _function));

        if (arguments.Count == 0)
        {
            return;
        }

        var lists = Enumerable.Range(1, arguments.Count - 1).FirstOrDefault(at => arguments[at].Word == "ZIP_LISTS" && arguments[at - 1].Word == "IN");

        if (lists > 0)
        {
            var zipped = arguments.Skip(lists + 1).ToList();

            for (var at = 0; at < zipped.Count; at++)
            {
                if ((lists == 2 ? $"{arguments[0].Word}_{at}" : at < lists - 1 ? arguments[at].Word : null) is { } each)
                {
                    Each(each, [ValueOfNamed(zipped[at].Name)]);
                }
            }

            return;
        }

        var items = new List<MadeText?>();

        if (arguments.Count > 1 && arguments[1].Word == "RANGE")
        {
            items.Add(null);
        }
        else
        {
            var within = arguments.Count > 1 && arguments[1].Word == "IN" ? string.Empty : "ITEMS";

            foreach (var argument in arguments.Skip(within.Length == 0 ? 2 : 1))
            {
                if (within != "ITEMS" && argument.Word is "LISTS" or "ITEMS")
                {
                    within = argument.Word;
                }
                else
                {
                    items.AddRange(within == "ITEMS" ? argument.Items : argument.Items.Select(ValueOfNamed));
                }
            }
        }

        if (arguments[0].Word is { } variable)
        {
            Each(variable, items);
        }
        else
        {
            Items(Target(arguments[0]), items);
        }

        void Each(string name, IEnumerable<MadeText?> through)
        {
            var key = _given.New();

            // What the loop leaves a variable of its variable's name, once it ends, is not worked out.
            Changes(MadeText.Writes(name));
            Items(key, through);
            Holds(name, key);
            loop.Add(name);
        }

        void Items(string name, IEnumerable<MadeText?> through)
        {
            _given.Define(name);

            foreach (var item in through)
            {
                _given.Give(name, new(item, Whole: false));
            }
        }
    }

    /// <summary>Reads what <c>set</c> gives a variable, here or where the function is called, or a cache entry; what it writes to the environment gives none.</summary>
    private void Set(IReadOnlyList<Argument> arguments)
    {
        const string Cache = "CACHE{";

        var first = arguments[0];
        var written = _text.AsSpan(first.Start, first.End - first.Start);

        if (written.StartsWith("ENV{", StringComparison.Ordinal))
        {
            return;
        }

        if (written.StartsWith(Cache, StringComparison.Ordinal) && written.EndsWith("}"))
        {
            var entry = Evaluated((first.Start + Cache.Length, first.End - 1, Form.Quoted), writes: true);

            Give(_given, Target(entry, Place.Cache), arguments.SkipWhile(argument => argument.Word != "VALUE").Skip(1).SelectMany(argument => argument.Items));
            LetGo();
            return;
        }

        // Its last words say where, as CMake reads them: PARENT_SCOPE, or CACHE with a type and a text, and FORCE after those.
        var caller = arguments.Count > 1 && arguments[^1].Word == "PARENT_SCOPE";
        var cache = arguments.Count - (arguments[^1].Word == "FORCE" ? 4 : 3);
        var cached = !caller && cache > 0 && arguments[cache].Word == "CACHE";
        var items = arguments.Take(cached ? cache : caller ? arguments.Count - 1 : arguments.Count).Skip(1).SelectMany(argument => argument.Items).ToList();

        Give(_given, Target(first, caller ? Place.Caller : cached ? Place.Cache : Place.Here), items);

        // What it leaves here, for the commands after it in a row; a cache entry or the caller's variable can change what is
        // read here another way. A set with no value removes the variable as unset does (set's manual), so the next read
        // takes its whole value - the cache entry of the name among it - never a version holding nothing.
        if (caller || cached)
        {
            LetGo();
        }
        else if (arguments.Count == 1)
        {
            Unversioned(first);
        }
        else
        {
            Version(first, items, adds: false);
        }
    }

    /// <summary>
    /// Reads what <c>set_property</c> gives cache entries, each the list of words past <c>VALUE</c>: in place of what it
    /// held, after its items, or written on to it (set_property's manual). A call whose own words a variable's value holds
    /// can give each it names any value. The words are read once, however many entries they are given.
    /// </summary>
    private void Entries(IReadOnlyList<Argument> arguments)
    {
        var property = Enumerable.Range(1, arguments.Count - 1).FirstOrDefault(at => arguments[at].Word == "PROPERTY");
        var told = property > 0 && property + 1 < arguments.Count;

        if (told && arguments[property + 1].Word is not (null or "VALUE"))
        {
            return;
        }

        var value = _given.New();
        var entries = arguments.Take(told ? property : arguments.Count).Skip(1).ToList();

        Give(_given, value, told ? arguments.Skip(property + 2).SelectMany(argument => argument.Items) : [null]);

        var (appends, writesOn) = (entries.Any(entry => entry.Word == "APPEND"), entries.Any(entry => entry.Word == "APPEND_STRING"));

        foreach (var entry in entries.Where(entry => entry.Word is not ("APPEND" or "APPEND_STRING")))
        {
            var target = Target(entry, Place.Cache);

            _given.Give(target, new(writesOn ? _given.Read(entry.Name) is { } held ? new([.. held.Terms, .. MadeText.ValueOf(value).Terms]) : null : MadeText.ValueOf(value)));

            if (appends)
            {
                _given.List(target);
            }
        }
    }

    /// <summary>Reads what <c>list</c> gives a variable, where that is of the items a list holds or is given; answers whether it is.</summary>
    private bool Listed(string? does, IReadOnlyList<Argument> arguments)
    {
        switch (does)
        {
            case "APPEND" or "PREPEND" or "INSERT":
                var list = Target(arguments[1]);
                var added = arguments.Skip(does == "INSERT" ? 3 : 2).SelectMany(argument => argument.Items).ToList();

                Give(_given, list, added);
                _given.List(list);

                // What it holds now: what it held, and these.
                Version(arguments[1], added, adds: true);
                return true;

            case "GET" or "SUBLIST" when arguments.Count > 3:
                _given.Give(Target(arguments[^1]), new(ValueNow(arguments[1].Name), Whole: does == "SUBLIST" || arguments.Count > 4));
                Unversioned(arguments[^1]);
                return true;

            // What these take of a list leaves it holding some of what it held: what it holds now still says all it can be.
            case "POP_BACK" or "POP_FRONT":
                var popped = ValueNow(arguments[1].Name);

                Changes(arguments[1].Name);
                Lessened(arguments[1].Name);

                foreach (var item in arguments.Skip(2))
                {
                    _given.Give(Target(item), new(popped, Whole: false));
                    Unversioned(item);
                }

                return true;

            // Its functions are handed each item of the list as it stands here (Calls), before what it makes is given.
            case "TRANSFORM":
                var into = Enumerable.Range(2, arguments.Count - 2).FirstOrDefault(at => arguments[at - 1].Word == "OUTPUT_VARIABLE");

                var transformed = ValueNow(arguments[1].Name);

                Calls(arguments, "APPLY", items: 1, transformed);
                Calls(arguments, "PREDICATE", items: 1, transformed);
                _given.Give(Target(arguments[into > 0 ? into : 1]), new(null));
                Unversioned(arguments[into > 0 ? into : 1]);
                return true;

            // What these leave of a list is of what it held; a function of the tree's can judge its items, or two of them.
            case "FILTER" or "SORT":
                Calls(arguments, does == "SORT" ? "COMPARATOR" : "PREDICATE", items: does == "SORT" ? 2 : 1, ValueNow(arguments[1].Name));
                Changes(arguments[1].Name);

                if (does == "FILTER")
                {
                    Lessened(arguments[1].Name);
                }

                return true;

            // The first two can leave the list holding none of its items, which is none; the others each of one it holds.
            case "REMOVE_AT" or "REMOVE_ITEM" or "REMOVE_DUPLICATES" or "REVERSE":
                Changes(arguments[1].Name);

                if (does is "REMOVE_AT" or "REMOVE_ITEM")
                {
                    Lessened(arguments[1].Name);
                }

                return true;

            default:
                return false;
        }
    }

    /// <summary>Reads what <c>string</c> gives a variable, where that is the texts it is given put together; answers whether it is.</summary>
    private bool Put(string? does, IReadOnlyList<Argument> arguments)
    {
        if (does is not ("APPEND" or "PREPEND" or "CONCAT"))
        {
            return false;
        }

        var target = Target(arguments[1]);
        var given = arguments.Skip(2).Select(argument => argument.Items);
        IReadOnlyList<MadeText?> itself = [ValueOfNamed(arguments[1].Name)];
        var text = new MadeTextWriter();
        var items = new List<MadeText?>();

        // The last item of each stands in one with the first of the next.
        foreach (var pieces in does == "APPEND" ? given.Prepend(itself) : does == "PREPEND" ? given.Append(itself) : given)
        {
            for (var at = 0; at < pieces.Count; at++)
            {
                if (at > 0)
                {
                    items.Add(text.Take());
                }

                text.Write(pieces[at]);
            }
        }

        items.Add(text.Take());
        Give(_given, target, items);
        return true;
    }

    /// <summary>
    /// Whether the file <paramref name="name"/> names can be a directory's own (<see cref="Directory"/>), which runs where it
    /// is included as it does where its directory is added: where it is written whole, ends so; where a value it is made of
    /// - which nothing here reads as written - ends it, or nothing can tell what it is made of, it can be; where what it
    /// writes ends it after such a value, it can where that writing ends so or ends that name.
    /// </summary>
    /// <param name="name">The name, as what it is made of; none where that cannot be told.</param>
    private static bool CanBeADirectorysFile(MadeText? name) => name?.Terms switch
    {
        null or [.., { Property: not null }] => true,
        [] => false,
        [{ Literal: var whole }] => whole.EndsWith(Directory, StringComparison.OrdinalIgnoreCase),
        [.., { Literal: var ends }] => ends.EndsWith(Directory, StringComparison.OrdinalIgnoreCase) || Directory.EndsWith(ends, StringComparison.OrdinalIgnoreCase),
    };

    /// <summary>
    /// Has an <c>add_subdirectory</c> whose source directory is <paramref name="source"/> run the configured project's own top
    /// again where that source can be one above the file's, the top among them (<see cref="TopAgain"/>): where it climbs
    /// (<c>..</c>), is rooted, or is made of what nothing here reads as written - but a name that holds a place, then names
    /// below it, none <c>..</c> (<c>${CMAKE_CURRENT_SOURCE_DIR}/src</c>), which is strictly below that place, so never the top
    /// where the name holds it: decided once every file is read (<see cref="MadeValues.EntersBelow"/>, <see cref="OfRun"/>).
    /// </summary>
    private void Enters(Argument source)
    {
        if (source.Word is { } word)
        {
            if (MadeValues.IsRooted(word) || MadeValues.Climbs(word))
            {
                _given.Define(TopAgain(_given));
            }
        }
        else if (source.Name?.Terms is [{ Property: { } place }, { Property: null, Literal: var below }] && MadeValues.GoesBelow(below))
        {
            _given.EntersBelow(place);
        }
        else
        {
            _given.Define(TopAgain(_given));
        }
    }

    /// <summary>
    /// Reads what <c>project</c> gives each variable it does (<see cref="CMakeGlobals"/>): the project's name; what each of its
    /// words says of it, or nothing where the call has none; the parts of its version - it and each part also as CMake writes
    /// it back where a part has leading zeros (<see cref="CMakeGlobals.AsANumberWrittenBack"/>), or not told where a part is
    /// above what that writing holds; and where it stands, which nothing here tells, but that it is set from the call on, where
    /// the file runs it as it stands (<see cref="_set"/>). All but the name is given to a variable by the project's own name too.
    /// </summary>
    private void Projected(IReadOnlyList<Argument> arguments)
    {
        var after = arguments.Skip(1).ToList();

        // A word the call does not write can be one of what another's value spreads to.
        var none = after.Any(argument => argument.Spreads) ? null : MadeText.Empty;

        IReadOnlyList<MadeText?> Says(string word)
            => after.FindIndex(argument => argument.Word == word) is >= 0 and var at && at + 1 < after.Count ? after[at + 1].Items : [none];

        Give(_given, CMakeGlobals.OfProject + CMakeGlobals.Name, arguments[0].Items);
        Give(_given, CMakeGlobals.OfTopProject + CMakeGlobals.Name, arguments[0].Items);

        foreach (var word in CMakeGlobals.ProjectWords)
        {
            Gives(word, Says(word));
        }

        var version = Says(CMakeGlobals.Version) is [{ Text: { } written }] ? written.Split('.') : null;
        var numbers = version?.Select(CMakeGlobals.AsANumberWrittenBack).ToArray();

        // Where a part has leading zeros, the version and that part are given as CMake writes them back too (CMakeGlobals);
        // where one is above what that writing holds, what it writes back is not told.
        if (numbers is not null && !numbers.SequenceEqual(version!, StringComparer.Ordinal))
        {
            Gives(CMakeGlobals.Version, [numbers.Contains(null) ? null : MadeText.Writes(string.Join('.', numbers))]);
        }

        foreach (var (at, part) in CMakeGlobals.VersionParts.Index())
        {
            Gives(part, [version is null ? null : MadeText.Writes(version.ElementAtOrDefault(at) ?? string.Empty)]);

            if (numbers is not null && at < numbers.Length && !string.Equals(numbers[at], version![at], StringComparison.Ordinal))
            {
                Gives(part, [numbers[at] is { } number ? MadeText.Writes(number) : null]);
            }
        }

        Gives(CMakeGlobals.ProjectIsTop, [null], top: false);

        var places = CMakeGlobals.ProjectPlaces.Select(place => (Place: place, Path: place == CMakeGlobals.ProjectSource ? TreePath() : FullPath())).ToList();

        foreach (var (place, path) in places)
        {
            Gives(place, [path], top: false);
        }

        // From here on, read in statement order, where the project stands is set - by the project's name too, where that is
        // written - where the call runs at the file's own level, as it stands: never deferred, nor in a function, a macro, a loop,
        // a condition or a block, which may run it elsewhere, later, or not at all (_set).
        if (_function is null && _loops == 0 && _blocks == 0 && !_deferred)
        {
            foreach (var (place, path) in places)
            {
                var set = _given.Set(path, _file, _again, _call);

                SetAs(CMakeGlobals.OfProject + place, set);

                if (arguments[0].Word is { } project)
                {
                    SetAs($"{project}_{place}", set);
                }
            }
        }

        void Gives(string of, IReadOnlyList<MadeText?> items, bool top = true)
        {
            Give(_given, CMakeGlobals.OfProject + of, items);
            Give(_given, Named(arguments[0].Name, MadeText.Writes(of)), items);

            if (top)
            {
                Give(_given, CMakeGlobals.OfTopProject + of, items);
            }
        }
    }

    /// <summary>
    /// The variables that name the files a <c>project()</c> call of <paramref name="arguments"/> includes, each name ended by
    /// <paramref name="ending"/>: of every project's, and of the project's by its name - each it can be, where that name is
    /// made (CMake's CMAKE_PROJECT_INCLUDE and CMAKE_PROJECT_&lt;PROJECT-NAME&gt;_INCLUDE pages).
    /// </summary>
    private static RunsFiles[] ProjectIncludes(IReadOnlyList<Argument> arguments, string ending)
    {
        var spelt = $"{CMakeGlobals.OfTopProject}<PROJECT-NAME>_INCLUDE{ending}";

        return
        [
            new($"{CMakeGlobals.OfTopProject}INCLUDE{ending}"),
            arguments.Count > 0 && arguments[0].Word is { } project
                ? new($"{CMakeGlobals.OfTopProject}{project}_INCLUDE{ending}", Spelt: spelt)
                : new(CMakeGlobals.OfTopProject, $"_INCLUDE{ending}", spelt),
        ];
    }

    /// <summary>
    /// The variables naming files CMake runs as it enables languages, after <c>project()</c> sets where the project stands
    /// (cmGlobalGenerator's EnableLanguage): the toolchain's, the rules' override, and each language's, of C and C++, which
    /// it enables where none is named, and of each word from <paramref name="from"/> on, which can name one - one made can
    /// name any; and <c>project()</c>'s the top's (CMAKE_PROJECT_TOP_LEVEL_INCLUDES: the files the first <c>project()</c>
    /// includes, after the toolchain's is read and before any language is enabled, CMake's variable page). A word that names no language names a variable no file
    /// gives, which runs nothing.
    /// </summary>
    private static RunsFiles[] LanguageIncludes(IReadOnlyList<Argument> arguments, int from, bool project)
    {
        const string Override = "CMAKE_USER_MAKE_RULES_OVERRIDE";
        const string OfLanguage = Override + "_<LANG>";
        var names = new List<RunsFiles> { new(CMakeAdapter.ToolchainFile), new(Override), new($"{Override}_C", Spelt: OfLanguage), new($"{Override}_CXX", Spelt: OfLanguage) };

        if (project)
        {
            names.Add(new(CMakeGlobals.OfTopProject + "TOP_LEVEL_INCLUDES"));
        }

        for (var at = from; at < arguments.Count; at++)
        {
            Work.Step();
            names.Add(arguments[at].Word is { } word ? new($"{Override}_{word}", Spelt: OfLanguage) : new($"{Override}_", string.Empty, OfLanguage));
        }

        return [.. names];
    }

    /// <summary>
    /// Reads what <c>cmake_parse_arguments</c> gives each variable its prefix and its words make: an item of what it parses,
    /// each of them where a word takes several, or whether it stood there. Where the words are a variable's value, it gives
    /// so each variable the prefix begins.
    /// </summary>
    private void Parsed(IReadOnlyList<Argument> arguments)
    {
        var called = arguments.Count > 1 && arguments[0].Word == "PARSE_ARGV";
        var prefix = called ? 2 : 0;

        if (arguments.Count < prefix + 4)
        {
            return;
        }

        var parsed = _given.New();

        _given.Define(parsed);
        _given.List(parsed);

        if (called && _function is { } function)
        {
            var from = int.TryParse(arguments[1].Word, System.Globalization.NumberStyles.None, null, out var at) && at <= function.Parameters ? at : 0;

            _given.Give(parsed, new(MadeText.ValueOf(From(function.Name, from))));
        }

        foreach (var item in arguments.Skip(prefix + 4).SelectMany(argument => argument.Items))
        {
            _given.Give(parsed, new(item));
        }

        for (var words = 1; words <= 3; words++)
        {
            foreach (var word in arguments[prefix + words].Items)
            {
                if (words == 1)
                {
                    Gives(word, new(MadeText.Writes("TRUE")));
                    Gives(word, new(MadeText.Writes("FALSE")));
                }
                else
                {
                    Gives(word, new(MadeText.ValueOf(parsed), Whole: words == 3));
                }
            }
        }

        Gives(MadeText.Writes("UNPARSED_ARGUMENTS"), new(MadeText.ValueOf(parsed)));

        void Gives(MadeText? word, MadeValue value) => _given.Give(Named(arguments[prefix].Name, word, whole: true), value);
    }

    /// <summary>The variable a command names by a prefix, an underscore and a word.</summary>
    /// <param name="prefix">The prefix, as what it is made of.</param>
    /// <param name="word">The word, likewise.</param>
    /// <param name="whole">Whether the command gives every variable the prefix begins, where the word is not told (<see cref="MadeValues.Named"/>).</param>
    /// <param name="between">What stands between the two, where it is not an underscore.</param>
    private string Named(MadeText? prefix, MadeText? word, bool whole = false, string between = "_")
    {
        var name = new MadeTextWriter();

        name.Write(prefix);
        name.Write(between.AsSpan());
        name.Write(word);

        var made = name.Take();

        var (named, when) = Given(made, Place.Here);

        return _given.Named(named, whole, when);
    }

    /// <summary>An argument of a command, evaluated.</summary>
    /// <param name="Start">Where it begins, without its quote or bracket.</param>
    /// <param name="End">Where it ends, likewise.</param>
    /// <param name="Items">Each item it comes to, as what it is made of; none where that cannot be told.</param>
    /// <param name="Spreads">Whether it is written unquoted and holds a variable's value, so that it can be any number of arguments.</param>
    private sealed record Argument(int Start, int End, IReadOnlyList<MadeText?> Items, bool Spreads)
    {
        /// <summary>The text it is, where it writes one whole; none where it is made of a variable's value, or of several items.</summary>
        public string? Word => Items is [{ Text: { } word }] ? word : null;

        /// <summary>What it names, where it names something: its first item.</summary>
        public MadeText? Name => Items.Count > 0 ? Items[0] : MadeText.Empty;

        /// <summary>Whether a cache entry is read in it (<c>$CACHE{X}</c>), which is none of the place's variable of that name.</summary>
        public bool Cached { get; init; }
    }
}
