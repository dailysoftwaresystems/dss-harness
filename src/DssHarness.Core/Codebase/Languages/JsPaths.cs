using DssHarness.Core.Codebase.Languages.Scanning;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// How one JavaScript or TypeScript file's code makes a path, in names alone (<see cref="ScanPathRules"/>), by the modules
/// its own names are bound to: <c>join</c> is <c>path</c>'s only where the file takes it from there, so an array's
/// <c>join(', ')</c> and a promise's <c>resolve</c> make none. Beside them, what Node, Bun and their bundlers give a module
/// without an import: <c>__dirname</c>, <c>import.meta.url</c>, <c>URL</c>, <c>import.meta.glob</c>, <c>require.context</c>.
/// </summary>
/// <param name="file">The file's path, relative to the tree's root with forward separators.</param>
/// <param name="bound">The module a name of the file is bound to and what that module exports it by; none where it is bound to none.</param>
/// <param name="elsewhere">The names of <c>__dirname</c> and <c>__filename</c> the file gives a value of its own, which is not seen: filled before the first path is read.</param>
internal sealed class JsPaths(string file, Func<string, JsBound?> bound, IReadOnlySet<string> elsewhere)
{
    /// <summary>The modules whose calls make, list or look for paths, each by every name it is imported by.</summary>
    private static readonly Dictionary<string, JsPathModule> Modules = new(StringComparer.Ordinal)
    {
        ["path"] = JsPathModule.Path,
        ["path/posix"] = JsPathModule.Path,
        ["path/win32"] = JsPathModule.Path,
        ["pathe"] = JsPathModule.Path,
        ["url"] = JsPathModule.Url,
        ["fs"] = JsPathModule.Files,
        ["fs/promises"] = JsPathModule.Files,
        ["fs-extra"] = JsPathModule.Files,
        ["graceful-fs"] = JsPathModule.Files,
        ["glob"] = JsPathModule.Globs,
        ["fast-glob"] = JsPathModule.Globs,
        ["globby"] = JsPathModule.Globs,
        ["tinyglobby"] = JsPathModule.Globs,
    };

    /// <summary>The names of a module that are the module once more: what its default is, <c>path.posix</c>, <c>fs.promises</c>.</summary>
    private static readonly HashSet<string> Itself = new(StringComparer.Ordinal) { "default", "posix", "win32", "promises" };

    /// <summary>The calls of the glob libraries that look for files, and none of those that only read or write a pattern's text.</summary>
    private static readonly HashSet<string> Looks = new(StringComparer.Ordinal)
    {
        "glob", "globSync", "globStream", "globStreamSync", "globIterate", "globIterateSync", "Glob", "globby", "globbySync", "globbyStream",
        "sync", "async", "stream", "streamSync", "iterate", "iterateSync",
    };

    private static readonly string[] Starts = ["__dirname", "__filename", "import"];
    private static readonly HashSet<string> Concatenates = new(StringComparer.Ordinal) { "+" };
    private static readonly HashSet<string> Parts = new(StringComparer.Ordinal) { ".", "?." };
    private static readonly HashSet<string> Prefixes = new(StringComparer.Ordinal) { "new", "await" };

    /// <summary>JavaScript's words that are no operand and end none; <c>this</c>, <c>super</c>, <c>import</c> and the literals' words are operands.</summary>
    private static readonly HashSet<string> Keywords = new(StringComparer.Ordinal)
    {
        "as", "await", "break", "case", "catch", "class", "const", "continue", "debugger", "default", "delete", "do", "else", "enum",
        "export", "extends", "finally", "for", "function", "if", "in", "instanceof", "let", "new", "of", "return", "satisfies", "switch",
        "throw", "try", "typeof", "var", "void", "while", "with", "yield",
    };

    /// <summary>The rules, which read what the file's names are bound to only once a path is read.</summary>
    public ScanPathRules Rules => new(Value, Call, Member)
    {
        Starts = Starts,
        Concatenates = Concatenates,
        Parts = Parts,
        Prefixes = Prefixes,
        Keywords = Keywords,
    };

    /// <summary>
    /// What <paramref name="names"/> stands for: the file's directory and the file itself, as CommonJS, ECMAScript's modules
    /// and Bun name them, and the separator <c>path</c> gives; <see langword="null"/> for any other value - the folder the
    /// code runs in, <c>process.cwd()</c>, among them.
    /// </summary>
    /// <param name="names">A chain of names.</param>
    public string? Value(IReadOnlyList<string> names) => names switch
    {
        ["__dirname" or "__filename"] when elsewhere.Contains(names[0]) => null,
        ["__dirname"] or ["import", "meta", "dirname" or "dir"] => PathText.Here,
        ["__filename"] or ["import", "meta", "filename" or "path" or "url"] => PathText.Join(PathText.Here, CodeGraphIds.FileName(file)),
        _ => (names.Count == 1 || names[^1] == "sep") && Of(names) is (JsPathModule.Path, "sep") ? "/" : null,
    };

    /// <summary>
    /// What a call of <paramref name="names"/> means. A directory that is read gives everything in it: whether the call
    /// reads it whole is an option's to say (<c>{ recursive: true }</c>), and code walks down by itself where it is not.
    /// </summary>
    /// <param name="names">A chain of names.</param>
    public ScanPathMeaning? Call(IReadOnlyList<string> names) => names switch
    {
        // Its pattern is relative to the file, the project's root or an alias, all looked for alike.
        ["import", "meta", "glob" or "globEager"] => ScanPathMeaning.Matches,
        ["require", "context"] when bound("require") is null => ScanPathMeaning.Lists,
        ["URL"] when bound("URL") is null => ScanPathMeaning.Beside,
        _ => Of(names) switch
        {
            (JsPathModule.Path, "join" or "resolve" or "normalize") => ScanPathMeaning.Joins,
            (JsPathModule.Path, "dirname") => ScanPathMeaning.Directory,
            (JsPathModule.Path, "toNamespacedPath") => ScanPathMeaning.Keeps,
            (JsPathModule.Url, "fileURLToPath" or "pathToFileURL") => ScanPathMeaning.Keeps,
            (JsPathModule.Url, "URL") => ScanPathMeaning.Beside,
            (JsPathModule.Files, "readdir" or "readdirSync" or "opendir" or "opendirSync") => ScanPathMeaning.Lists,
            (JsPathModule.Files, "glob" or "globSync") => ScanPathMeaning.Matches,
            (JsPathModule.Files, "realpath" or "realpathSync") => ScanPathMeaning.Keeps,
            (JsPathModule.Globs, null) => ScanPathMeaning.Matches,
            (JsPathModule.Globs, { } call) when Looks.Contains(call) => ScanPathMeaning.Matches,
            _ => null,
        },
    };

    /// <summary>The members of a URL that are the same path as text; no name that another value's member has.</summary>
    private static ScanPathMeaning? Member(string name, bool called)
        => (name, called) is ("pathname" or "href", false) or ("toString", true) ? ScanPathMeaning.Keeps : null;

    /// <summary>
    /// The module of these <paramref name="names"/> begins at, as the file binds the first of them, and the one name of it
    /// they end at - none where they are the module itself; <see langword="null"/> where they begin at no such module, or go
    /// on past a name of it.
    /// </summary>
    /// <remarks>
    /// Its names are gone through from the last back, and no further than one more name than the module once more: so where
    /// each of a chain's first names is asked in turn (<see cref="Value"/>), a run of those is gone through by the one ask
    /// that ends just past it, and a chain costs what it writes: each name looked at a step the chain counts.
    /// </remarks>
    private (JsPathModule Module, string? Name)? Of(IReadOnlyList<string> names)
    {
        if (bound(names[0]) is not { } binding || !Modules.TryGetValue(binding.Module, out var module))
        {
            return null;
        }

        string? name = null;

        // What the binding exports stands before the names after the first.
        for (var at = names.Count - 1; at >= 0; at--)
        {
            if ((at > 0 ? names[at] : binding.Export) is not { } part || Itself.Contains(part))
            {
                continue;
            }

            if (name is not null)
            {
                return null;
            }

            name = part;
        }

        return (module, name);
    }

    /// <summary>What a module's calls do with a path.</summary>
    private enum JsPathModule
    {
        /// <summary>Node's <c>path</c>.</summary>
        Path,

        /// <summary>Node's <c>url</c>.</summary>
        Url,

        /// <summary>Node's <c>fs</c>, and what stands in for it.</summary>
        Files,

        /// <summary>A library that looks for files by a glob.</summary>
        Globs,
    }
}

/// <summary>What a name of a file is bound to: the module it is taken from, and what that module exports it by.</summary>
/// <param name="Module">The module, as the file names it, without the <c>node:</c> that marks one of Node's own.</param>
/// <param name="Export">The name the module exports it by, <c>default</c> among them; none where it is the module itself.</param>
internal readonly record struct JsBound(string Module, string? Export)
{
    /// <summary>What <paramref name="specifier"/> exports by <paramref name="export"/>.</summary>
    /// <param name="specifier">The module, as the file names it.</param>
    /// <param name="export">The name the module exports it by; none for the module itself.</param>
    public static JsBound Of(string specifier, string? export)
        => new(specifier.StartsWith("node:", StringComparison.Ordinal) ? specifier["node:".Length..] : specifier, export);
}
