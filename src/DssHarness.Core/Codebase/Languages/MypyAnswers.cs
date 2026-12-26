using System.Text.Json;
using System.Text.Json.Serialization;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Json;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// One reference mypy bound, as its <c>--export-ref-info</c> writes it: where the expression that ends in the name begins - the
/// line from 1, the column from 0, counted in bytes of UTF-8 - and the whole name it reaches; a member of a value whose type mypy
/// does not know is written <c>*.name</c>, which is <see cref="Bound"/> to nothing.
/// </summary>
/// <param name="Line">The line, from 1.</param>
/// <param name="Column">The column the whole expression begins at, from 0, in bytes of UTF-8.</param>
/// <param name="Target">The whole name.</param>
internal readonly record struct MypyReference(int Line, int Column, string Target)
{
    /// <summary>Whether mypy knows what it reaches.</summary>
    public bool Bound => !Target.StartsWith("*.", StringComparison.Ordinal);

    /// <summary>The name the code writes: the last of the whole name.</summary>
    public string Name => Target[(Target.LastIndexOf('.') + 1)..];
}

/// <summary>A declaration mypy's records hold: the module that declares it, that module's file as mypy was given it, and its name in the module.</summary>
/// <param name="Module">The module's whole name.</param>
/// <param name="Path">The module's file, as mypy names it.</param>
/// <param name="Name">The declaration's name from the module, its classes before it, joined by dots; empty for the module itself.</param>
internal sealed record MypyDeclaration(string Module, string Path, string Name);

/// <summary>What mypy's own record of a module it checked says, but for the names it declares: kept while the record stands as it did, so a run that checked one module again has that one's read alone.</summary>
internal sealed record MypyCheckedModule
{
    /// <summary>How its records of the cache stood as it was read.</summary>
    public string Stamp { get; init; } = string.Empty;

    /// <summary>The file mypy read it from, as mypy names it.</summary>
    public string Path { get; init; } = string.Empty;

    /// <summary>The modules it imports, as mypy found them.</summary>
    public IReadOnlyList<string> Imports { get; init; } = [];

    /// <summary>What tells one checking of it from another (<see cref="MypyAnswers.KeyOf"/>); null where that was not asked.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Key { get; init; }

    /// <summary>What tells one state of what it declares from another (<see cref="MypyAnswers.DeclaredBy"/>); null where its record does not say it.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Declared { get; init; }

    /// <summary>The modules its classes are built on (<see cref="MypyAnswers.BasedOn"/>); null where that was not asked.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? Based { get; init; }
}

/// <summary>An answer of mypy's in a shape this reader does not know: nothing is read of it, never a part.</summary>
/// <param name="file">The file of its cache.</param>
/// <param name="why">What is not as it is known.</param>
internal sealed class MypyAnswerException(string file, string why) : Exception($"mypy's '{file}' is not written as this reader knows it: {why}");

/// <summary>
/// What a run of mypy answered, read from the JSON its cache holds: the references of a module (<c>.refs.json</c>), and the
/// declaration a whole name is of, looked for in the records of the modules' own names (<c>.data.json</c>), a class's member along
/// the order mypy says its bases are looked through. A member no class of that order declares, which mypy writes as the class's
/// all the same, is of no declaration. Each module's record is read once, when it is first asked for, and not at all where what an earlier read of it said is at hand and its files stand
/// as they did; and what it declares, the most of it, only when a name of it is. A file in any other
/// shape than the one known is refused whole (<see cref="MypyAnswerException"/>).
/// </summary>
/// <param name="read">The bytes of a file of the cache, by its path from the cache's folder of the Python version with forward separators; null where none is.</param>
/// <param name="stampOf">How a file of the cache stands, by the same path: another text wherever it was written since; null where none is.</param>
/// <param name="kept">What an earlier read said of each module, by its name.</param>
internal sealed class MypyAnswers(Func<string, byte[]?> read, Func<string, string?> stampOf, Func<string, MypyCheckedModule?> kept)
{
    private readonly Dictionary<string, Module?> _modules = new(StringComparer.Ordinal);

    /// <summary>What its record says of each module asked for, by its name: what the next read is told as kept.</summary>
    public IEnumerable<KeyValuePair<string, MypyCheckedModule>> Modules => _modules.Values.OfType<Module>().Select(module => KeyValuePair.Create(module.Name, module.About));

    /// <summary>The declaration of each whole name asked for, looked for once however many references name it.</summary>
    private readonly Dictionary<string, MypyDeclaration?> _declarations = new(StringComparer.Ordinal);

    /// <summary>The first declaration of a name in a class's order, by the class and the name (<see cref="FirstOf"/>).</summary>
    private readonly Dictionary<(Scope Type, string Name), MypyDeclaration?> _members = [];

    /// <summary>The references of the module <paramref name="module"/>, in the order mypy writes them; null where mypy checked no such module.</summary>
    /// <param name="module">The module's whole name.</param>
    public IReadOnlyList<MypyReference>? ReferencesOf(string module)
    {
        ArgumentNullException.ThrowIfNull(module);

        if (Named(module) is not { } found)
        {
            return null;
        }

        var file = $"{found.Stem}.refs.json";
        var document = Parsed(file) ?? throw new MypyAnswerException(file, "it is not there");
        var references = new List<MypyReference>();

        foreach (var item in Items(document.RootElement, file))
        {
            Work.Step();

            if (item.ValueKind != JsonValueKind.Object || item.EnumerateObject().Count() != 3
                || !Number(item, "line", out var line) || !Number(item, "column", out var column) || line < 1 || column < 0
                || Text(item, "target") is not { } target || target.LastIndexOf('.') is not (> 0 and var dot) || dot == target.Length - 1)
            {
                throw new MypyAnswerException(file, $"an entry is no line, column and target: {item.GetRawText()}");
            }

            references.Add(new(line, column, target));
        }

        return references;
    }

    /// <summary>The file mypy read the module <paramref name="module"/> from, as mypy names it; null where it checked no such module.</summary>
    /// <param name="module">The module's whole name.</param>
    public string? PathOf(string module) => Named(module)?.Path;

    /// <summary>
    /// The declaration <paramref name="target"/> is of: in the module of the longest name that begins it, each class of the name in
    /// turn, the last name in the class itself or the first of its bases that declares it, in mypy's order; null where none does.
    /// </summary>
    /// <param name="target">A whole name, as a reference says it (<see cref="MypyReference.Target"/>).</param>
    public MypyDeclaration? DeclarationOf(string target)
    {
        ArgumentNullException.ThrowIfNull(target);

        if (!_declarations.TryGetValue(target, out var declaration))
        {
            _declarations[target] = declaration = Declared(target);
        }

        return declaration;
    }

    /// <summary>
    /// The name <paramref name="target"/> of a module, which an import gave there that mypy could not follow, so its records hold it as a value of that module; null of any other. No declaration by itself
    /// (<see cref="DeclarationOf"/>).
    /// </summary>
    /// <param name="target">The whole name, as mypy's references say it.</param>
    public MypyDeclaration? ValueOf(string target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return Split(target) is var (module, names) && names is [var name] && module.Own.Suppresses(name) ? module.Own.Declares(name) : null;
    }

    /// <summary>
    /// What <paramref name="written"/> - a name, or names joined by dots - says where the code of a class's body, or of the module's,
    /// writes it: its first name the class's own, else the module's, else a builtin, as mypy's records of names say, whatever name an
    /// import gave it; each after it a name of the module or a member of the class before it. What mypy's references leave out, a
    /// name an annotation holds, is told so; null where a name is none of these, or is one an import mypy could not follow gave.
    /// </summary>
    /// <param name="module">The module the code is of.</param>
    /// <param name="type">The class whose body writes it, its classes before it, joined by dots; empty where none does.</param>
    /// <param name="written">The names.</param>
    public MypyDeclaration? DeclarationNamed(string module, string type, string written)
    {
        ArgumentNullException.ThrowIfNull(module);
        ArgumentNullException.ThrowIfNull(type);
        ArgumentNullException.ThrowIfNull(written);

        if (Named(module) is not { } held)
        {
            return null;
        }

        var end = written.IndexOf('.', StringComparison.Ordinal);
        var first = end < 0 ? written : written[..end];
        var whole = (type.Length > 0 && ClassAt(held, type.Split('.')) is { } body ? body.WholeOf(first) : null)
            ?? held.Own.WholeOf(first)
            ?? Named("builtins")?.Own.WholeOf(first);

        return whole is null ? null : DeclarationOf(whole + written[first.Length..]);
    }

    /// <summary>
    /// The member of the name of the member <paramref name="name"/> that the class <paramref name="type"/> of <paramref name="module"/>
    /// declares in place of another's: the first of its bases that declares one, in mypy's order; null where none does.
    /// </summary>
    /// <param name="module">The module.</param>
    /// <param name="type">The class, its classes before it, joined by dots.</param>
    /// <param name="name">The member's name.</param>
    public MypyDeclaration? Overridden(string module, string type, string name)
        => TypeOf(module, type) is { } held ? FirstOf(held, name, past: true) : null;

    /// <summary>Whether the class <paramref name="type"/> of <paramref name="module"/> is, or is built on, the class of the whole name <paramref name="other"/>; false where mypy knows no such class.</summary>
    /// <param name="module">The module.</param>
    /// <param name="type">The class, its classes before it, joined by dots.</param>
    /// <param name="other">The other class's whole name.</param>
    public bool IsBuiltOn(string module, string type, string other) => TypeOf(module, type)?.Order().Contains(other, StringComparer.Ordinal) == true;

    /// <summary>
    /// Which member answers a call of another's: for each class <paramref name="module"/> declares, each of its functions with the one
    /// of its bases it stands before, and - of a class built on several - each function one base gives in place of another's. A step a
    /// member of a class built on one; of a class on several, one for each member of each of its bases that is the
    /// repository's, for it is that class alone that puts one before the other: the exception to the linear rule the owner named
    /// (2026-12-25, <see cref="PythonOrders"/>). With each, the class that has it so.
    /// </summary>
    /// <param name="module">The module.</param>
    /// <param name="own">Whether a file, as mypy names it, is one of the repository's: no other's member is looked at.</param>
    public IEnumerable<(MypyDeclaration Called, MypyDeclaration Answers, string Type)> Answering(string module, Func<string, bool> own)
    {
        ArgumentNullException.ThrowIfNull(module);
        ArgumentNullException.ThrowIfNull(own);

        if (Named(module) is not { } held)
        {
            yield break;
        }

        var open = new Stack<Scope>(held.Own.Classes());

        while (open.TryPop(out var type))
        {
            foreach (var inner in type.Classes())
            {
                open.Push(inner);
            }

            if (type.Single)
            {
                foreach (var name in Work.Each(type.Names.Keys).Where(name => !PythonOrders.Makers.Contains(name) && type.IsFunction(name)))
                {
                    if (FirstOf(type, name, past: true) is { } called && own(called.Path) && IsFunction(called))
                    {
                        yield return (called, type.Declares(name), type.Type);
                    }
                }

                continue;
            }

            // The functions of each name the class's order holds, in it: each stands before the next.
            var before = new Dictionary<string, MypyDeclaration>(StringComparer.Ordinal);

            foreach (var each in type.Order().Select(ClassNamed).OfType<Scope>().Where(each => own(each.Module.Path)))
            {
                foreach (var name in Work.Each(each.Names.Keys).Where(name => !PythonOrders.Makers.Contains(name) && each.IsFunction(name)))
                {
                    var declared = each.Declares(name);

                    if (before.TryGetValue(name, out var answers))
                    {
                        yield return (declared, answers, type.Type);
                    }

                    before[name] = declared;
                }
            }
        }

        bool IsFunction(MypyDeclaration member) => member.Name.LastIndexOf('.') is > 0 and var dot && TypeOf(member.Module, member.Name[..dot])?.IsFunction(member.Name[(dot + 1)..]) == true;
    }

    /// <summary>The modules <paramref name="module"/> imports, as mypy found them; none where it checked no such module.</summary>
    /// <param name="module">The module's whole name.</param>
    public IReadOnlyList<string> ImportsOf(string module) => Named(module)?.About.Imports ?? [];

    /// <summary>
    /// What tells one checking of the module <paramref name="module"/> from another: a digest of what mypy's own records say it was
    /// checked by - its file, its text's hash, each module it depends on with the hash of what that declares, and what it was checked
    /// with - and by nothing that a run writes anew where none of it moved. Null where it checked no such module. Reads the
    /// records of that module alone, and none of its names.
    /// </summary>
    /// <param name="module">The module's whole name.</param>
    public string? KeyOf(string module)
    {
        ArgumentNullException.ThrowIfNull(module);

        if (Named(module) is not { } found)
        {
            return null;
        }

        if (found.About.Key is null)
        {
            var about = found.Record;

            if (Keyed.Any(name => !about.TryGetProperty(name, out _)))
            {
                throw new MypyAnswerException($"{found.Stem}.meta.json", "it does not say all a module is checked by");
            }

            found.About = found.About with { Key = FileContentHash.OfText($"{string.Join('\n', Keyed.Select(name => about.GetProperty(name).GetRawText()))}\n{Parsed($"{found.Stem}.meta_ex.json")?.RootElement.GetRawText()}") };
        }

        return found.About.Key;
    }

    /// <summary>
    /// The modules, but <paramref name="module"/> itself, that declare what the classes of it are built on: of a class built on one, that
    /// one's, as its own order goes on from there; of one built on several, each of its order's. What answers a call of a member, and
    /// what a member stands in place of, moves with what those declare, whether or not mypy checks the module again for it: it does
    /// not for a member a class farther up its line now declares. A step a class, and one for each of the order of one built on several.
    /// </summary>
    /// <param name="module">The module's whole name.</param>
    public IReadOnlyList<string> BasedOn(string module)
    {
        ArgumentNullException.ThrowIfNull(module);

        if (Named(module) is not { } found)
        {
            return [];
        }

        if (found.About.Based is { } known)
        {
            return known;
        }

        var based = new SortedSet<string>(StringComparer.Ordinal);
        var open = new Stack<Scope>(found.Own.Classes());

        while (open.TryPop(out var type))
        {
            Work.Step();

            foreach (var inner in type.Classes())
            {
                open.Push(inner);
            }

            foreach (var whole in type.Order().Skip(1).Take(type.Single ? 1 : int.MaxValue).Where(whole => !whole.StartsWith("builtins.", StringComparison.Ordinal)))
            {
                Work.Step();

                if (Split(whole) is var (holder, _) && holder.Name != module)
                {
                    based.Add(holder.Name);
                }
            }
        }

        found.About = found.About with { Based = [.. based] };
        return found.About.Based!;
    }

    /// <summary>What tells one state of what the module <paramref name="module"/> declares from another, as mypy's records say it; empty where it checked no such module. Reads its record alone.</summary>
    /// <param name="module">The module's whole name.</param>
    public string DeclaredBy(string module)
    {
        ArgumentNullException.ThrowIfNull(module);
        return Named(module) is not { } found ? string.Empty
            : found.About.Declared ?? throw new MypyAnswerException($"{found.Stem}.meta.json", "it does not say all a module is checked by");
    }

    /// <summary>What of a module's record says what it was checked by.</summary>
    private static readonly string[] Keyed = ["id", "path", "hash", "interface_hash", "dependencies", "dep_hashes", "suppressed", "options", "version_id"];

    private MypyDeclaration? Declared(string target)
        => Split(target) is not var (module, names) ? null
            : names.Length == 0 ? new(module.Name, module.Path, string.Empty)
            : ClassAt(module, names.AsSpan(0, names.Length - 1)) is not { } scope ? null
            : names.Length > 1 ? FirstOf(scope, names[^1], past: false)
            : scope.Has(names[0]) ? scope.Declares(names[0])
            : null;

    /// <summary>
    /// The member <paramref name="name"/> of the class <paramref name="type"/>, by the first class of its order that declares it -
    /// <paramref name="past"/>, of those after itself; null where none does, or where a class of the order is not found, past which
    /// the first cannot be told. What a class built on one alone declares not itself is that one's answer, kept, so a line of
    /// classes is gone through once a name however many of them ask.
    /// </summary>
    private MypyDeclaration? FirstOf(Scope type, string name, bool past)
    {
        var passed = new List<(Scope, string)>();
        MypyDeclaration? found = null;

        while (true)
        {
            Work.Step();

            if (!past && _members.TryGetValue((type, name), out found))
            {
                break;
            }

            if (!past)
            {
                passed.Add((type, name));

                if (type.Has(name))
                {
                    found = type.Declares(name);
                    break;
                }
            }

            past = false;

            if (type.Single && type.Order() is [_, var next, ..])
            {
                if (ClassNamed(next) is not { } one)
                {
                    break;
                }

                type = one;
                continue;
            }

            foreach (var whole in type.Order().Skip(1))
            {
                Work.Step();

                if (ClassNamed(whole) is not { } held)
                {
                    break;
                }

                if (held.Has(name))
                {
                    found = held.Declares(name);
                    break;
                }
            }

            break;
        }

        foreach (var each in passed)
        {
            _members[each] = found;
        }

        return found;
    }

    /// <summary>The class of the whole name <paramref name="whole"/>; null where mypy's records hold none.</summary>
    private Scope? ClassNamed(string whole) => Split(whole) is var (module, names) && names.Length > 0 ? ClassAt(module, names) : null;

    /// <summary>The class <paramref name="type"/> of <paramref name="module"/>; null where there is none.</summary>
    private Scope? TypeOf(string module, string type) => Named(module) is { } held && type.Length > 0 ? ClassAt(held, type.Split('.')) : null;

    /// <summary>The names of the class <paramref name="names"/> name in <paramref name="module"/>, each in the one before it - the module's own where they name none; null where one is no class declared there.</summary>
    private static Scope? ClassAt(Module module, ReadOnlySpan<string> names)
    {
        var scope = module.Own;

        foreach (var name in names)
        {
            Work.Step();

            if (scope.ClassOf(name) is not { } type)
            {
                return null;
            }

            scope = type;
        }

        return scope;
    }

    /// <summary><paramref name="whole"/> as the module of the longest name that begins it and the names after that; null where no module's does.</summary>
    private (Module Module, string[] Names)? Split(string whole)
    {
        for (var end = whole.Length; end > 0; end = whole.LastIndexOf('.', end - 1))
        {
            Work.Step();

            if (Named(whole[..end]) is { } module)
            {
                return (module, end == whole.Length ? [] : whole[(end + 1)..].Split('.'));
            }
        }

        return null;
    }

    /// <summary>The module named <paramref name="name"/>, read the first time it is asked for; null where mypy checked none.</summary>
    private Module? Named(string name)
    {
        if (!_modules.TryGetValue(name, out var module))
        {
            var stem = name.Replace('.', '/');
            _modules[name] = module = ReadOf(name, $"{stem}/__init__") ?? ReadOf(name, stem);
        }

        return module;
    }

    /// <summary>The module <paramref name="name"/> whose files of the cache begin with <paramref name="stem"/>; null where there are none.</summary>
    private Module? ReadOf(string name, string stem)
    {
        var (meta, data) = ($"{stem}.meta.json", $"{stem}.data.json");

        if (stampOf(meta) is not { } standing)
        {
            return null;
        }

        var stamp = $"{meta[(meta.LastIndexOf('/') + 1)..]} {standing} {stampOf($"{stem}.meta_ex.json")}";
        JsonPart? record = null;
        var about = kept(name) is { } held && held.Stamp == stamp ? held : Read(Record());

        return about is null ? null : new Module(name, stem, about, () => Record() ?? throw new MypyAnswerException(meta, "it is not there"), module =>
        {
            var held = (Parsed(data) ?? throw new MypyAnswerException(data, "it is not there")).RootElement;

            return held.ValueKind == JsonValueKind.Object && Text(held, ".class") == "MypyFile" && Text(held, "_fullname") == name ? new Scope(module, string.Empty, held, data)
                : throw new MypyAnswerException(data, $"it is not the names of the module '{name}'");
        });

        JsonPart? Record() => record ??= Parsed(meta)?.RootElement;

        MypyCheckedModule? Read(JsonPart? said)
            => said is not { } root ? null
                : root.ValueKind != JsonValueKind.Object || Text(root, "id") != name || Text(root, "path") is not { } path ? throw new MypyAnswerException(meta, $"it is not the record of the module '{name}' and its file")
                : new()
                {
                    Stamp = stamp,
                    Path = path,
                    Declared = Text(root, "interface_hash"),
                    Imports = root.TryGetProperty("dependencies", out var imports) ? [.. Items(imports, meta).Select(import => import.ValueKind == JsonValueKind.String ? import.GetString()! : throw new MypyAnswerException(meta, "a module it imports is no name"))] : [],
                };
    }

    /// <summary>The JSON of the file <paramref name="file"/>; null where there is none.</summary>
    private JsonText? Parsed(string file)
    {
        if (read(file) is not { } bytes)
        {
            return null;
        }

        try
        {
            return JsonDepth.ParseDocument(bytes);
        }
        catch (JsonException ex)
        {
            throw new MypyAnswerException(file, ex.Message);
        }
    }

    private static IEnumerable<JsonPart> Items(JsonPart array, string file)
        => array.ValueKind == JsonValueKind.Array ? array.EnumerateArray() : throw new MypyAnswerException(file, "a list is none");

    private static bool Number(JsonPart holder, string name, out int value)
    {
        value = 0;
        return holder.TryGetProperty(name, out var element) && element.ValueKind == JsonValueKind.Number && element.TryGetInt32(out value);
    }

    private static string? Text(JsonPart holder, string name)
        => holder.TryGetProperty(name, out var element) && element.ValueKind == JsonValueKind.String ? element.GetString() : null;

    /// <summary>A module mypy checked: its name, what its files of the cache begin with, what its record says, that record, read when first asked, and its own names, as theirs are.</summary>
    private sealed class Module(string name, string stem, MypyCheckedModule about, Func<JsonPart> record, Func<Module, Scope> own)
    {
        private Scope? _own;

        public MypyCheckedModule About { get; set; } = about;

        public JsonPart Record => record();

        public string Name { get; } = name;

        public string Path => About.Path;

        public string Stem { get; } = stem;

        /// <summary>Its own names.</summary>
        public Scope Own => _own ??= own(this);
    }

    /// <summary>The names a module or a class declares, by the name, each read once.</summary>
    private sealed class Scope
    {
        private readonly JsonPart _holder;
        private readonly string _file;
        private readonly Dictionary<string, Scope?> _classes = new(StringComparer.Ordinal);
        private IReadOnlyList<string>? _order;

        /// <summary>The names <paramref name="holder"/>, the record in <paramref name="file"/> of <paramref name="module"/> or of its class <paramref name="type"/>, holds.</summary>
        public Scope(Module module, string type, JsonPart holder, string file)
        {
            if (!holder.TryGetProperty("names", out var names) || names.ValueKind != JsonValueKind.Object || Text(names, ".class") != "SymbolTable")
            {
                throw new MypyAnswerException(file, "a module or a class says no names");
            }

            (Module, Type, _holder, _file) = (module, type, holder, file);
            var held = new Dictionary<string, JsonPart>(StringComparer.Ordinal);

            foreach (var name in Work.Each(names.EnumerateObject()))
            {
                held[name.Name] = name.Value;
            }

            Names = held;
        }

        /// <summary>The module the names are of.</summary>
        public Module Module { get; }

        /// <summary>The class they are of, its classes before it, joined by dots; empty for the module's own.</summary>
        public string Type { get; }

        /// <summary>What each name is.</summary>
        public IReadOnlyDictionary<string, JsonPart> Names { get; }

        /// <summary>Whether the class is built on one alone, whose order its own is after itself.</summary>
        public bool Single => _holder.TryGetProperty("bases", out var bases) && bases.ValueKind == JsonValueKind.Array && bases.GetArrayLength() == 1;

        /// <summary>Whether <paramref name="name"/> is declared here: not one an import gave that mypy could not follow, which its records hold as a value of its own.</summary>
        public bool Has(string name)
            => Names.ContainsKey(name) && !Suppresses(name);

        /// <summary>Whether an import gave <paramref name="name"/> here that mypy could not follow.</summary>
        public bool Suppresses(string name)
            => Names.TryGetValue(name, out var entry) && Node(entry) is { } node && node.TryGetProperty("flags", out var flags) && flags.ValueKind == JsonValueKind.Array
                && flags.EnumerateArray().Any(flag => flag.ValueKind == JsonValueKind.String && flag.GetString() == "is_suppressed_import");

        /// <summary>The declaration of <paramref name="name"/> here.</summary>
        public MypyDeclaration Declares(string name) => new(Module.Name, Module.Path, Under(name));

        /// <summary>The whole name of what <paramref name="name"/> is here - of what an import gave it, where one did; null where it is none (<see cref="Has"/>).</summary>
        public string? WholeOf(string name)
            => !Has(name) ? null : Names[name] is { ValueKind: JsonValueKind.Object } entry && Text(entry, "cross_ref") is { } other ? other : $"{Module.Name}.{Under(name)}";

        /// <summary>Whether <paramref name="name"/> is a function here, decorated or not.</summary>
        public bool IsFunction(string name) => Names.TryGetValue(name, out var entry) && Node(entry) is { } node && Text(node, ".class") is "FuncDef" or "OverloadedFuncDef" or "Decorator";

        /// <summary>The classes declared here.</summary>
        public IEnumerable<Scope> Classes() => Names.Keys.Select(ClassOf).OfType<Scope>();

        private string Under(string name) => Type.Length == 0 ? name : $"{Type}.{name}";

        private static JsonPart? Node(JsonPart entry) => entry.ValueKind == JsonValueKind.Object && entry.TryGetProperty("node", out var node) && node.ValueKind == JsonValueKind.Object ? node : null;

        /// <summary>The names of the class <paramref name="name"/> declares here; null where it declares none.</summary>
        public Scope? ClassOf(string name)
        {
            if (!_classes.TryGetValue(name, out var type))
            {
                _classes[name] = type = Names.TryGetValue(name, out var entry) && Node(entry) is { } node && Text(node, ".class") == "TypeInfo" ? new Scope(Module, Under(name), node, _file) : null;
            }

            return type;
        }

        /// <summary>The whole names of the classes a member of this class is looked for in, itself first, in mypy's order.</summary>
        public IReadOnlyList<string> Order()
        {
            if (_order is null)
            {
                var order = _holder.TryGetProperty("mro", out var mro) && mro.ValueKind == JsonValueKind.Array ? mro.EnumerateArray().ToList() : [];

                _order = order.Count > 0 && order.TrueForAll(one => one.ValueKind == JsonValueKind.String)
                    ? [.. order.Select(one => one.GetString()!)]
                    : throw new MypyAnswerException(_file, "a class says no order its bases are looked through in");
            }

            return _order;
        }
    }
}
