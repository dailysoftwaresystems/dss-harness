using System.Text;
using System.Text.Json.Nodes;
using DssHarness.Core.Codebase.Languages;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Processes;

namespace DssHarness.Tests;

/// <summary>
/// mypy at the process seam, for the tests: a run of it writes the records of the modules it is given (<see cref="Of"/>) into the
/// cache it is handed, as mypy 2.5.0 writes them, or ends as it is told; and the environment it is installed in, which is the one
/// the harness was started in. What it answers a test says; what the real one does is another row's
/// (<see cref="MypyRunnerTests"/>).
/// </summary>
internal sealed class MypyDouble : IProcessRunner, IDisposable
{
    private readonly TempDirectory _environment = new();
    private readonly Dictionary<string, MypyModule> _modules = new(StringComparer.Ordinal);

    public MypyDouble()
    {
        _environment.WriteFile("pyvenv.cfg", "home = none\n");
        _environment.WriteFile("Scripts/python.exe", string.Empty);
        _environment.WriteFile("Lib/site-packages/mypy/__main__.py", string.Empty);
        _environment.WriteFile("Lib/site-packages/mypy-2.5.0.dist-info/METADATA", string.Empty);
        _ = Of("builtins", "/typeshed/builtins.pyi").Class("object", []);
    }

    /// <summary>The words each run was handed.</summary>
    public List<string[]> Runs { get; } = [];

    /// <summary>Each child started, of mypy and of Python alike.</summary>
    public List<ProcessRequest> Started { get; } = [];

    /// <summary>What a run ends as in place of checking; null where it checks.</summary>
    public ProcessResult? Ends { get; set; }

    /// <summary>What a run of the environment's pytest ends as; it is there where this is set (<see cref="WithPytest"/>).</summary>
    public Func<ProcessRequest, ProcessResult> Pytest { get; set; } = _ => new(0, "collected 0 items\n", string.Empty, TimeSpan.Zero, TimedOut: false);

    /// <summary>Puts a pytest in the environment, or takes it out.</summary>
    public bool WithPytest
    {
        set
        {
            if (value)
            {
                _environment.WriteFile("Lib/site-packages/pytest/__main__.py", string.Empty);
            }
            else if (_environment.Combine("Lib/site-packages/pytest/__main__.py") is var program && File.Exists(program))
            {
                File.Delete(program);
            }
        }
    }

    /// <summary>What a run of the machine's platform, Windows, or of <paramref name="platform"/> answers of the graph's own file beside the project's.</summary>
    public static MypyModule Probe(string platform = "win32", int column = 10)
        => new MypyModule(MypyProbe.Module, $"{MypyProbe.Module}.py").Function("told").At(3, column, $"{MypyProbe.Module}.told").At(4 + MypyProbe.Platforms.ToList().IndexOf(platform), 28, $"{MypyProbe.Module}.told");

    /// <summary>The records of the module <paramref name="name"/> of the file <paramref name="path"/>, empty, in place of what they were.</summary>
    public MypyModule Of(string name, string path) => _modules[name] = new(name, path);

    /// <summary>Installs or takes out a package of the environment, by its record's name.</summary>
    public void Install(string record) => _environment.WriteFile($"Lib/site-packages/{record}/METADATA", string.Empty);

    /// <summary>Takes mypy out of the environment, or puts it back.</summary>
    public bool Installed
    {
        set
        {
            var program = _environment.Combine("Lib/site-packages/mypy/__main__.py");

            if (value)
            {
                File.WriteAllText(program, string.Empty);
            }
            else
            {
                File.Delete(program);
            }
        }
    }

    /// <summary>A resolver that binds by it.</summary>
    public PythonResolver Resolver(CodebaseGraphTree tree, IFileSystem? over = null)
    {
        ArgumentNullException.ThrowIfNull(tree);
        return new(this, over ?? tree.Harness.FileSystem, over is null ? tree.Store : new(over, tree.Output), () => new PythonInstalls(tree.Harness.FileSystem, windows: true, this));
    }

    public Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        Started.Add(request);

        if (request.Arguments.Contains("compileall"))
        {
            return Task.FromResult(new ProcessResult(0, string.Empty, string.Empty, TimeSpan.Zero, TimedOut: false));
        }

        if (request.Arguments.Contains("pytest"))
        {
            return Task.FromResult(Pytest(request));
        }

        var words = File.ReadAllText(request.Arguments[^1][1..], Encoding.UTF8).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Runs.Add(words);

        if (Ends is { } end)
        {
            return Task.FromResult(end);
        }

        var cache = Path.Combine(words.Single(word => word.StartsWith("--cache-dir=", StringComparison.Ordinal))["--cache-dir=".Length..], "3.14");
        Directory.CreateDirectory(cache);

        var platform = words.SingleOrDefault(word => word.StartsWith("--platform=", StringComparison.Ordinal))?["--platform=".Length..] ?? "win32";

        foreach (var module in _modules.Values.Append(Probe(platform)))
        {
            module.Write(cache, request.WorkingDirectory!, _modules, platform);
        }

        return Task.FromResult(new ProcessResult(0, string.Empty, string.Empty, TimeSpan.Zero, TimedOut: false));
    }

    public ProgramLocation Locate(string command) => new(command, ProgramFound.Nowhere);

    public ProgramLocation Locate(string command, string startsIn) => Locate(command);

    public IReadOnlyDictionary<string, string?> Sees(IReadOnlyDictionary<string, string?> environment) => new Dictionary<string, string?>(environment, StringComparer.Ordinal) { ["VIRTUAL_ENV"] = _environment.Path };

    public void Dispose() => _environment.Dispose();
}

/// <summary>The records of one module, as a test says them.</summary>
internal sealed class MypyModule(string name, string path)
{
    private readonly JsonObject _names = new() { [".class"] = "SymbolTable" };
    private readonly List<(JsonObject Said, string? Platform)> _references = [];
    private readonly List<string> _imports = [];

    /// <summary>A class of it - <c>Outer.Inner</c>, one in another - with the whole names of its order after itself, and its functions.</summary>
    public MypyModule Class(string type, string[] order, params string[] functions)
    {
        ArgumentNullException.ThrowIfNull(type);
        ArgumentNullException.ThrowIfNull(order);
        return Several(type, order.Length == 0 ? [] : [order[0]], order, functions);
    }

    /// <summary>A class of it built on each of <paramref name="bases"/>, with the whole names of its order after itself, and its functions.</summary>
    public MypyModule Several(string type, string[] bases, string[] order, params string[] functions)
    {
        ArgumentNullException.ThrowIfNull(type);
        ArgumentNullException.ThrowIfNull(functions);

        var members = new JsonObject { [".class"] = "SymbolTable" };

        foreach (var function in functions)
        {
            members[function] = Symbol("FuncDef");
        }

        In(type)[type[(type.LastIndexOf('.') + 1)..]] = new JsonObject
        {
            [".class"] = "SymbolTableNode",
            ["node"] = new JsonObject { [".class"] = "TypeInfo", ["bases"] = Listed(bases), ["mro"] = Listed([$"{name}.{type}", .. order]), ["names"] = members },
        };

        return this;
    }

    /// <summary>A function of its top.</summary>
    public MypyModule Function(string function)
    {
        _names[function] = Symbol("FuncDef");
        return this;
    }

    /// <summary>A name an import gave it, of the whole name <paramref name="other"/>; null for one mypy could not follow.</summary>
    public MypyModule Import(string local, string? other, string? module = null)
    {
        _names[local] = other is null
            ? new JsonObject { [".class"] = "SymbolTableNode", ["node"] = new JsonObject { [".class"] = "Var", ["flags"] = Listed(["is_suppressed_import"]) } }
            : new JsonObject { [".class"] = "SymbolTableNode", ["cross_ref"] = other };

        if (module is not null)
        {
            _imports.Add(module);
        }

        return this;
    }

    /// <summary>A reference: the line, the column its whole expression begins at, and what it reaches, by a run of <paramref name="platform"/>, or of any where it is null.</summary>
    public MypyModule At(int line, int column, string target, string? platform = null)
    {
        _references.Add((new JsonObject { ["line"] = line, ["column"] = column, ["target"] = target }, platform));
        return this;
    }

    /// <summary>Writes its records into <paramref name="cache"/>, each module it imports by a digest of what that declares.</summary>
    public void Write(string cache, string project, IReadOnlyDictionary<string, MypyModule> modules, string platform = "win32")
    {
        ArgumentNullException.ThrowIfNull(modules);

        var stem = Path.Combine(cache, name.Replace('.', Path.DirectorySeparatorChar) + (path.EndsWith("/__init__.py", StringComparison.Ordinal) ? $"{Path.DirectorySeparatorChar}__init__" : string.Empty));
        Directory.CreateDirectory(Path.GetDirectoryName(stem)!);
        var full = Path.Combine(project, path);
        var about = new JsonObject
        {
            ["id"] = name,
            ["path"] = path,
            ["hash"] = File.Exists(full) ? FileContentHash.OfText(File.ReadAllText(full)) : "none",
            ["interface_hash"] = Declares(),
            ["dependencies"] = Listed([.. _imports]),
            ["dep_hashes"] = Listed([.. _imports.Select(import => modules[import].Declares())]),
            ["suppressed"] = new JsonArray(),
            ["options"] = new JsonObject(),
            ["version_id"] = "2.5.0",
        };

        Put("meta", about.ToJsonString());
        Put("data", new JsonObject { [".class"] = "MypyFile", ["_fullname"] = name, ["names"] = _names.DeepClone() }.ToJsonString());
        Put("refs", new JsonArray([.. _references.Where(reference => reference.Platform is null || reference.Platform == platform).Select(reference => reference.Said.DeepClone())]).ToJsonString());

        // As mypy does: a record that says what it said stays as it was written.
        void Put(string kind, string text)
        {
            var file = $"{stem}.{kind}.json";

            if (!File.Exists(file) || File.ReadAllText(file) != text)
            {
                File.WriteAllText(file, text);
            }
        }
    }

    private string Declares() => FileContentHash.OfText(_names.ToJsonString());

    /// <summary>The names the class <paramref name="type"/> is declared among.</summary>
    private JsonObject In(string type)
    {
        var names = _names;

        foreach (var outer in type.Split('.')[..^1])
        {
            names = names[outer]!["node"]!["names"]!.AsObject();
        }

        return names;
    }

    private static JsonObject Symbol(string kind) => new() { [".class"] = "SymbolTableNode", ["node"] = new JsonObject { [".class"] = kind } };

    private static JsonArray Listed(IEnumerable<string> values) => new([.. values.Select(value => JsonValue.Create(value))]);
}
