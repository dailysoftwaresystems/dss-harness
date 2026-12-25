using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using DssHarness.Core.Codebase.ToolServers;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Json;
using DssHarness.Core.Processes;
using DssHarness.Core.Results;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>A place TypeScript's server names, whichever server: the line and the character, each from 0, in UTF-16 characters.</summary>
/// <param name="File">The file's absolute path, as the server writes it.</param>
/// <param name="Line">The line, from 0.</param>
/// <param name="Character">The character of it, from 0.</param>
internal readonly record struct TypeScriptPlace(string File, int Line, int Character);

/// <summary>
/// A project's own TypeScript, asked through the server it ships (<see cref="TypeScriptCompiler"/>): up to version 6 its
/// <c>tsserver</c>, which Node runs, from 7 its language server. What it answers is what its compiler bound, by the
/// configuration its own rules give a file; none of its questions that guess is asked.
/// </summary>
/// <remarks>
/// A project's configuration may name plugins, code that changes what the server answers. Version 7 runs none. Up to 6 the
/// server looks for them from where its own files stand, up through every folder above, so it is run from a copy of them
/// that no <c>node_modules</c> stands above (<see cref="Copied"/>): it finds none, and answers all else as from its own place.
/// It is told to fetch no types of its own accord, for the graph asks no network; and to leave the watching of files to who asked (from
/// 5.4, an older one watching each itself), which watches none: a bind is over before a file it holds is written again.
/// </remarks>
internal sealed class TypeScriptServer : IAsyncDisposable
{
    /// <summary>How the name of a project of no configuration, which <c>tsserver</c> makes up for a file none includes, begins.</summary>
    private const string MadeUp = "/dev/null/";

    private readonly ToolServer _server;
    private readonly IProcessRunner _runner;
    private readonly IFileSystem _fileSystem;

    /// <summary>How it was started: what the compiler's own command line is started by too (<see cref="RunAsync"/>).</summary>
    private readonly ProcessRequest _started;

    /// <summary>The name of the project each file is asked in that is opened by a configuration of ours (<see cref="OpenByAsync"/>), by its path.</summary>
    private readonly ConcurrentDictionary<string, string> _projects = new(StringComparer.Ordinal);

    /// <summary>What stands for each configuration whose project the server turned off for the size of its JavaScript (<see cref="SizedAsync"/>), by the configuration's name as the server gives it: made once.</summary>
    private readonly ConcurrentDictionary<string, Lazy<Task<string>>> _sized = new(StringComparer.Ordinal);

    /// <summary>What a language server was told each <c>tsconfig.json</c> holds, by its path, and how often it was told (<see cref="OpenByAsync"/>).</summary>
    private readonly Dictionary<string, (int Version, string Text)> _referencing = new(StringComparer.Ordinal);

    /// <summary>The copy <c>tsserver</c> runs from; null of a language server, which runs from its own place.</summary>
    private readonly ScratchDirectory? _copy;

    private TypeScriptServer(ToolServer server, IProcessRunner runner, IFileSystem fileSystem, ProcessRequest started, ScratchDirectory? copy, Limits limits)
        => (_server, _runner, _fileSystem, _started, _copy, _limits) = (server, runner, fileSystem, started, copy, limits);

    private readonly Limits _limits;

    /// <summary>How many configurations of ours were written into the copy.</summary>
    private int _standing;

    /// <summary>Whether it speaks the language server protocol, as from version 7.</summary>
    private bool SpeaksProtocol => _copy is null;

    /// <summary>Starts the server of <paramref name="compiler"/> for a tree.</summary>
    /// <param name="runner">Starts it.</param>
    /// <param name="fileSystem">Copies its files, where it runs from a copy.</param>
    /// <param name="compiler">The project's compiler.</param>
    /// <param name="root">The tree's root, full, which it runs in.</param>
    /// <param name="environment">Its environment (<see cref="ResolverChildren.Environment"/>).</param>
    /// <param name="warn">Says that its copy could not be removed.</param>
    /// <param name="cancellationToken">Ends it.</param>
    /// <exception cref="ToolServerException">It cannot be started, with why.</exception>
    public static async Task<TypeScriptServer> StartAsync(
        IProcessRunner runner,
        IFileSystem fileSystem,
        TypeScriptCompiler compiler,
        string root,
        IReadOnlyDictionary<string, string?> environment,
        Action<string> warn,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentNullException.ThrowIfNull(compiler);
        ArgumentException.ThrowIfNullOrEmpty(root);

        var copy = compiler.Program is null ? new ScratchDirectory(fileSystem, "typescript", warn, GraphToolchain.OutsideTreesIn(fileSystem)) : null;
        IReadOnlyList<string> arguments;

        try
        {
            arguments = copy is null ? ["--lsp", "--stdio"] : [Copied(fileSystem, compiler, copy.Path, cancellationToken), "--disableAutomaticTypingAcquisition", "--suppressDiagnosticEvents", "--canUseWatchEvents"];
        }
        catch
        {
            copy?.Dispose();
            throw;
        }

        var limits = new Limits();
        var request = new ProcessRequest { FileName = compiler.Program ?? "node", Arguments = arguments, WorkingDirectory = root, Environment = environment };
        TypeScriptServer server;

        try
        {
            server = new TypeScriptServer(
                ToolServer.Start(runner, request, copy is null ? new LanguageServerProtocol() : new TypeScriptServerProtocol(), limits.Told, asked: Answered, cancellationToken: cancellationToken),
                runner,
                fileSystem,
                request,
                copy,
                limits);
        }
        catch
        {
            copy?.Dispose();
            throw;
        }

        try
        {
            await server.BeginAsync(root, cancellationToken).ConfigureAwait(false);
            return server;
        }
        catch
        {
            await server.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>Opens <paramref name="file"/> as holding <paramref name="text"/>, which every place of it is of until it is closed.</summary>
    /// <param name="file">The file's absolute path.</param>
    /// <param name="text">What it holds.</param>
    public void Open(string file, string text)
    {
        ArgumentException.ThrowIfNullOrEmpty(file);
        ArgumentNullException.ThrowIfNull(text);

        if (SpeaksProtocol)
        {
            _server.Tell("textDocument/didOpen", new JsonObject { ["textDocument"] = new JsonObject { ["uri"] = AddressOf(file), ["languageId"] = LanguageOf(file), ["version"] = 1, ["text"] = text } });
        }
        else
        {
            lock (_opening)
            {
                _opening.Add((file, text));
            }
        }
    }

    /// <summary>
    /// The files opened and not yet told, which <c>tsserver</c> is told together before the next question: it works its program out anew after each
    /// message that opens one, a step for every file of the project, so files told one by one would cost the square of them.
    /// </summary>
    private readonly List<(string File, string Text)> _opening = [];

    /// <summary>How many characters of files' texts one message holds before another is begun: a text of all of them may be longer than any string is.</summary>
    private const int Told = 1 << 26;

    /// <summary>Asks <paramref name="method"/>, once the server is told every file opened before.</summary>
    private async Task<JsonPart?> AskAsync(string method, JsonNode? parameters, CancellationToken cancellationToken)
    {
        // Each is written as it is asked, in this order, and answered in it.
        List<Task> asked = [.. Opened(cancellationToken)];
        var answer = _server.AskAsync(method, parameters, cancellationToken);
        await Task.WhenAll(asked.Append(answer)).ConfigureAwait(false);
        return await answer.ConfigureAwait(false);
    }

    private List<Task> Opened(CancellationToken cancellationToken)
    {
        List<(string File, string Text)> opening;

        lock (_opening)
        {
            opening = [.. _opening];
            _opening.Clear();
        }

        var told = new List<Task>();
        var files = new JsonArray();
        var length = 0L;

        foreach (var (file, text) in opening)
        {
            Work.Step();
            files.Add(new JsonObject { ["file"] = Written(file), ["fileContent"] = text });

            if ((length += text.Length) >= Told)
            {
                Tell();
            }
        }

        Tell();
        return told;

        void Tell()
        {
            if (files.Count > 0)
            {
                told.Add(_server.AskAsync("updateOpen", new JsonObject { ["openFiles"] = files, ["changedFiles"] = new JsonArray(), ["closedFiles"] = new JsonArray() }, cancellationToken));
                (files, length) = (new JsonArray(), 0);
            }
        }
    }

    /// <summary>Has <paramref name="file"/>, one opened, hold <paramref name="text"/> from now on.</summary>
    /// <param name="file">The file's absolute path.</param>
    /// <param name="text">What it holds.</param>
    public void Change(string file, string text)
    {
        ArgumentException.ThrowIfNullOrEmpty(file);
        ArgumentNullException.ThrowIfNull(text);

        if (SpeaksProtocol)
        {
            var version = _versions[file] = _versions.GetValueOrDefault(file, 1) + 1;
            _server.Tell("textDocument/didChange", new JsonObject { ["textDocument"] = new JsonObject { ["uri"] = AddressOf(file), ["version"] = version }, ["contentChanges"] = new JsonArray(new JsonObject { ["text"] = text }) });
        }
        else
        {
            // One opened again holds what it is opened with from then on.
            Open(file, text);
        }
    }

    /// <summary>How often a language server was told a file's text, by its path, where it was more than once.</summary>
    private readonly Dictionary<string, int> _versions = new(StringComparer.Ordinal);

    /// <summary>Closes <paramref name="file"/>, one opened.</summary>
    /// <param name="file">The file's absolute path.</param>
    public void Close(string file)
    {
        ArgumentException.ThrowIfNullOrEmpty(file);

        if (SpeaksProtocol)
        {
            _server.Tell("textDocument/didClose", new JsonObject { ["textDocument"] = new JsonObject { ["uri"] = AddressOf(file) } });
        }
        else
        {
            _server.Tell("close", new JsonObject { ["file"] = Written(file) });
        }
    }

    /// <summary>
    /// The configuration <paramref name="file"/>, one opened, is bound by, as the compiler's own rules give it - the nearest
    /// <c>tsconfig.json</c> or <c>jsconfig.json</c> that includes it, or one such a configuration references; null where none
    /// does, whose options would be the server's own and no project's.
    /// </summary>
    /// <param name="file">The file's absolute path.</param>
    /// <param name="cancellationToken">Stops the wait.</param>
    public async Task<string?> ConfigurationOfAsync(string file, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(file);

        var said = SpeaksProtocol
            ? TextOf(await AskAsync("custom/projectInfo", new JsonObject { ["textDocument"] = new JsonObject { ["uri"] = AddressOf(file) } }, cancellationToken).ConfigureAwait(false), "configFilePath")
            : TextOf(await AskAsync("projectInfo", Projected(file, new JsonObject { ["file"] = Written(file), ["needFileNameList"] = false }), cancellationToken).ConfigureAwait(false), "configFileName");

        if (string.IsNullOrEmpty(said) || said.StartsWith(MadeUp, StringComparison.Ordinal))
        {
            return null;
        }

        await SizedAsync(file, said, cancellationToken).ConfigureAwait(false);
        return said;
    }

    /// <summary>
    /// Has <paramref name="file"/> asked by a configuration of ours that stands for <paramref name="configuration"/> and lifts the limit, where <c>tsserver</c> turned that one's project off, as it does one
    /// of more than 20 MB of JavaScript: it answers nothing of it then, and the compiler takes any size.
    /// </summary>
    private async Task SizedAsync(string file, string configuration, CancellationToken cancellationToken)
    {
        if (_limits.IsOff(configuration))
        {
            _projects[file] = await _sized.GetOrAdd(configuration, of => new(() => StandingAsync(of, cancellationToken))).Value.ConfigureAwait(false);
        }
    }

    /// <summary>
    /// The files the compiler compiles by the configuration at <paramref name="configuration"/>, the ones they import among
    /// them, as its own command line lists them (<c>--listFilesOnly</c>): full paths, as it writes them.
    /// </summary>
    /// <param name="configuration">The configuration's full path.</param>
    /// <param name="cancellationToken">Stops it.</param>
    /// <exception cref="ToolServerException">It lists none, with why.</exception>
    public async Task<IReadOnlyList<string>> FilesOfAsync(string configuration, CancellationToken cancellationToken = default)
        => [.. (await RunAsync(configuration, "--listFilesOnly", cancellationToken).ConfigureAwait(false)).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Where(Path.IsPathFullyQualified)];

    /// <summary>The configuration at <paramref name="configuration"/> as the compiler reads it, all it extends worked in (<c>--showConfig</c>).</summary>
    /// <param name="configuration">The configuration's full path.</param>
    /// <param name="cancellationToken">Stops it.</param>
    /// <exception cref="ToolServerException">It does not read, with why.</exception>
    /// <exception cref="JsonException">What is shown is no JSON.</exception>
    public async Task<JsonPart> ShownAsync(string configuration, CancellationToken cancellationToken = default)
        => JsonDepth.ParseDocument(await RunAsync(configuration, "--showConfig", cancellationToken).ConfigureAwait(false)).RootElement;

    /// <summary>
    /// Has <paramref name="files"/>, which no configuration the compiler looks for leads to, asked by the configuration at
    /// <paramref name="configuration"/> from now on, as opened by their own (<see cref="Open"/>) or before it. A language
    /// server is told the <c>tsconfig.json</c> beside that one references it; <c>tsserver</c> is given one of ours that stands for it.
    /// Nothing is written into the project.
    /// </summary>
    /// <param name="configuration">The configuration's full path.</param>
    /// <param name="files">Each file's full path.</param>
    /// <param name="cancellationToken">Stops it.</param>
    /// <exception cref="ToolServerException">The configuration does not read, with why.</exception>
    public async Task OpenByAsync(string configuration, IEnumerable<string> files, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(configuration);
        ArgumentNullException.ThrowIfNull(files);

        try
        {
            if (_copy is null)
            {
                var beside = Path.Combine(Path.GetDirectoryName(configuration)!, "tsconfig.json");
                var told = _referencing.TryGetValue(beside, out var before);
                var text = told ? before.Text : _fileSystem.IsFileOrRaise(beside) ? await ReadAsync(beside, cancellationToken).ConfigureAwait(false) : null;
                var (version, referencing) = _referencing[beside] = (before.Version + 1, TypeScriptConfigurations.Referencing(text, Path.GetFileName(configuration)));
                var document = new JsonObject { ["uri"] = AddressOf(beside), ["version"] = version };

                if (told)
                {
                    _server.Tell("textDocument/didChange", new JsonObject { ["textDocument"] = document, ["contentChanges"] = new JsonArray(new JsonObject { ["text"] = referencing }) });
                }
                else
                {
                    (document["languageId"], document["text"]) = ("jsonc", referencing);
                    _server.Tell("textDocument/didOpen", new JsonObject { ["textDocument"] = document });
                }

                return;
            }

            var written = await StandingAsync(configuration, cancellationToken).ConfigureAwait(false);

            foreach (var file in files)
            {
                _projects[file] = written;
            }
        }
        catch (Exception ex) when (ex is JsonException || KnownCauses.FileFailure(ex))
        {
            throw new ToolServerException($"'{configuration}' does not read as a configuration: {ex.Message.TrimEnd('.')}", ex);
        }
    }

    /// <summary>Writes the configuration of ours that stands for <paramref name="configuration"/> into the copy <c>tsserver</c> runs from, and has it opened; its name, as the server is told it.</summary>
    /// <exception cref="ToolServerException">The configuration does not read, with why.</exception>
    private async Task<string> StandingAsync(string configuration, CancellationToken cancellationToken)
    {
        try
        {
            var shown = await ShownAsync(configuration, cancellationToken).ConfigureAwait(false);
            var standing = Path.Combine(_copy!.Path, "configured", (Interlocked.Increment(ref _standing) - 1).ToString(CultureInfo.InvariantCulture), "tsconfig.json");
            _fileSystem.CreateDirectory(Path.GetDirectoryName(standing)!);
            _fileSystem.WriteAtomic(standing, stream => stream.Write(Encoding.UTF8.GetBytes(TypeScriptConfigurations.StandingFor(configuration, shown, _fileSystem.IsDirectoryOrRaise))), cancellationToken);
            await AskAsync("openExternalProject", new JsonObject { ["projectFileName"] = $"{Written(standing)}.asked", ["rootFiles"] = new JsonArray(new JsonObject { ["fileName"] = Written(standing) }) }, cancellationToken).ConfigureAwait(false);
            return Written(standing);
        }
        catch (Exception ex) when (ex is JsonException || KnownCauses.FileFailure(ex))
        {
            throw new ToolServerException($"'{configuration}' does not read as a configuration: {ex.Message.TrimEnd('.')}", ex);
        }
    }

    /// <summary>
    /// Where what the name at a place of <paramref name="file"/>, one opened, is bound to is declared, each place once; none
    /// where the compiler binds it to nothing. A name of the file's own is answered with its own place.
    /// </summary>
    /// <param name="file">The file's absolute path.</param>
    /// <param name="line">The line, from 0.</param>
    /// <param name="character">The character of it the name begins at, from 0.</param>
    /// <param name="called">
    /// Whether the name is a member called. Of a value of several types the compiler answers a call with the first type's member
    /// alone, so where that is one, the declarations of the type of what is called - each type's member - are asked too.
    /// </param>
    /// <param name="cancellationToken">Stops the wait.</param>
    public async Task<IReadOnlyList<TypeScriptPlace>> DeclaredAtAsync(string file, int line, int character, bool called, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(file);

        var declared = AskPlacesAsync("definition", file, line, character, cancellationToken);

        if (!called)
        {
            return await declared.ConfigureAwait(false);
        }

        var typed = AskPlacesAsync("typeDefinition", file, line, character, cancellationToken);
        await Task.WhenAll(declared, typed).ConfigureAwait(false);
        var (members, types) = (await declared.ConfigureAwait(false), await typed.ConfigureAwait(false));

        // A field that holds a function is declared where it is, and its type elsewhere: what the type names is no member of the value's.
        return members.Any(types.Contains) ? [.. members.Union(types)] : members;
    }

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        try
        {
            await _server.DisposeAsync().ConfigureAwait(false);
        }
        finally
        {
            _copy?.Dispose();
        }
    }

    /// <summary>
    /// Copies the server's own files into <paramref name="folder"/> - its package's manifest and each file its <c>lib</c> holds
    /// itself, not its messages in other languages - and answers the copy's <c>tsserver.js</c>.
    /// </summary>
    /// <exception cref="ToolServerException">A <c>node_modules</c> stands above the folder, whose plugins would run, or the files cannot be copied.</exception>
    private static string Copied(IFileSystem fileSystem, TypeScriptCompiler compiler, string folder, CancellationToken cancellationToken)
    {
        for (var above = folder; above is not null; above = Path.GetDirectoryName(above))
        {
            var modules = Path.Combine(above, "node_modules");

            if (fileSystem.IsDirectoryOrRaise(modules))
            {
                throw new ToolServerException($"TypeScript {compiler.Version} is not started: '{modules}' stands above the temporary folder, and it would run the plugins a tsconfig names from there - remove it, or name another temporary folder");
            }
        }

        try
        {
            var (from, to) = (Path.Combine(compiler.Package, "lib"), Path.Combine(folder, "typescript", "lib"));
            fileSystem.CreateDirectory(to);
            fileSystem.CopyFile(Path.Combine(compiler.Package, "package.json"), Path.Combine(folder, "typescript", "package.json"));

            foreach (var file in fileSystem.EnumerateFiles(from, recursive: false))
            {
                cancellationToken.ThrowIfCancellationRequested();
                Work.Step();

                fileSystem.CopyFile(file, Path.Combine(to, Path.GetFileName(file)));
            }

            return Path.Combine(to, "tsserver.js");
        }
        catch (Exception ex) when (KnownCauses.FileFailure(ex))
        {
            throw new ToolServerException($"TypeScript {compiler.Version} is not started: its files could not be copied to '{folder}': {ex.Message.TrimEnd('.')}", ex);
        }
    }

    /// <summary>What the project's own command line writes of <paramref name="configuration"/>, asked <paramref name="question"/>: it compiles nothing and writes no file.</summary>
    private async Task<string> RunAsync(string configuration, string question, CancellationToken cancellationToken)
    {
        IReadOnlyList<string> asked = ["-p", configuration, question];
        var (result, failed) = await ResolverChildren.RunAsync(
            _runner,
            _started with { Arguments = _copy is null ? asked : [Path.Combine(_copy.Path, "typescript", "lib", "tsc.js"), .. asked] },
            cancellationToken).ConfigureAwait(false);

        return result is not null && failed is null ? result.StandardOutput : throw new ToolServerException($"TypeScript does not read '{configuration}': {failed}");
    }

    private async Task<string> ReadAsync(string path, CancellationToken cancellationToken)
    {
        using var reader = new StreamReader(_fileSystem.OpenRead(path), Encoding.UTF8);
        return await reader.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary><paramref name="asked"/> of <paramref name="file"/>, in the project it is opened by where that is one of ours.</summary>
    private JsonObject Projected(string file, JsonObject asked)
    {
        if (_projects.TryGetValue(file, out var project))
        {
            asked["projectFileName"] = project;
        }

        return asked;
    }

    /// <summary>Says what this client is, where its server is a language server's, which answers nothing before.</summary>
    private async Task BeginAsync(string root, CancellationToken cancellationToken)
    {
        if (!SpeaksProtocol)
        {
            return;
        }

        var said = await AskAsync(
            "initialize",
            new JsonObject
            {
                ["processId"] = null,
                ["rootUri"] = AddressOf(root),
                ["capabilities"] = new JsonObject
                {
                    ["general"] = new JsonObject { ["positionEncodings"] = new JsonArray("utf-16") },
                    ["textDocument"] = new JsonObject { ["definition"] = Linked(), ["typeDefinition"] = Linked() },
                },
            },
            cancellationToken).ConfigureAwait(false);

        if (said is { ValueKind: JsonValueKind.Object } begun && begun.TryGetProperty("capabilities", out var able) && TextOf(able, "positionEncoding") is { } encoding && encoding != "utf-16")
        {
            throw new ToolServerException($"it counts characters in '{encoding}', and was asked to in utf-16");
        }

        _server.Tell("initialized", new JsonObject());

        static JsonObject Linked() => new() { ["linkSupport"] = true };
    }

    /// <summary>What a language server's question of its own is answered: no setting for each it asks of, and that what it tells it may watch or report is taken; null of any other, which nothing here answers.</summary>
    private static ToolReply? Answered(string method, JsonPart? parameters) => method switch
    {
        "workspace/configuration" when parameters is { ValueKind: JsonValueKind.Object } asked && asked.TryGetProperty("items", out var items) && items.ValueKind == JsonValueKind.Array
            => ToolReply.Of(new JsonArray([.. items.EnumerateArray().Select(_ => (JsonNode?)null)])),
        "client/registerCapability" or "client/unregisterCapability" or "window/workDoneProgress/create" => ToolReply.Of(null),
        _ => null,
    };

    /// <summary>The places the server answers <paramref name="question"/> with, each once, in its order.</summary>
    private async Task<IReadOnlyList<TypeScriptPlace>> AskPlacesAsync(string question, string file, int line, int character, CancellationToken cancellationToken)
    {
        var answer = await AskedAsync().ConfigureAwait(false);

        // With its language service off it answers by the grammar of one file: nothing it says then is what a name is bound to. One opened since its project's was asked is asked by what stands for that.
        if (_limits.AnyOff && !_projects.ContainsKey(file) && await ConfigurationOfAsync(file, cancellationToken).ConfigureAwait(false) is not null && _projects.ContainsKey(file))
        {
            answer = await AskedAsync().ConfigureAwait(false);
        }

        return answer switch
        {
            null => [],
            { ValueKind: JsonValueKind.Array } many => [.. many.EnumerateArray().Select(PlaceOf).Distinct()],
            { } one => [PlaceOf(one)],
        };

        async Task<JsonPart?> AskedAsync() => SpeaksProtocol
            ? await AskAsync(
                $"textDocument/{question}",
                new JsonObject { ["textDocument"] = new JsonObject { ["uri"] = AddressOf(file) }, ["position"] = new JsonObject { ["line"] = line, ["character"] = character } },
                cancellationToken).ConfigureAwait(false)
            : await AskAsync(question, Projected(file, new JsonObject { ["file"] = Written(file), ["line"] = line + 1, ["offset"] = character + 1 }), cancellationToken).ConfigureAwait(false);

    }

    /// <summary>The place one of the server's answers says: where the declaration's name begins, or the declaration where it has none.</summary>
    /// <exception cref="ToolServerException">It says none.</exception>
    private TypeScriptPlace PlaceOf(JsonPart answer)
    {
        if (!SpeaksProtocol)
        {
            return TextOf(answer, "file") is { } file && NumbersOf(answer, "start", "line", "offset") is var (line, offset)
                ? new(file, line - 1, offset - 1)
                : throw new ToolServerException("it answered a declaration with no place");
        }

        // A link names the declaration's name apart from the whole of it; a location, the name alone.
        var range = answer.TryGetProperty("targetSelectionRange", out var link) ? link : answer.TryGetProperty("range", out var location) ? location : default;

        return (TextOf(answer, "targetUri") ?? TextOf(answer, "uri")) is { } address && NumbersOf(range, "start", "line", "character") is var (from, character)
            ? new(FileOf(address), from, character)
            : throw new ToolServerException("it answered a declaration with no place");
    }

    /// <summary>The two numbers the member <paramref name="of"/> of <paramref name="value"/> holds; null where it holds none.</summary>
    private static (int First, int Second)? NumbersOf(JsonPart value, string of, string first, string second)
        => value.ValueKind == JsonValueKind.Object && value.TryGetProperty(of, out var held) && held.ValueKind == JsonValueKind.Object
            && held.TryGetProperty(first, out var one) && one.TryGetInt32(out var from) && held.TryGetProperty(second, out var other) && other.TryGetInt32(out var to)
                ? (from, to)
                : null;

    private static string? TextOf(JsonPart? value, string member)
        => value is { ValueKind: JsonValueKind.Object } held && held.TryGetProperty(member, out var text) && text.ValueKind == JsonValueKind.String ? text.GetString() : null;

    /// <summary><paramref name="file"/> with the separators TypeScript writes on every system.</summary>
    private static string Written(string file) => PathContainment.Forward(file);

    /// <summary>The address of <paramref name="file"/>, an absolute path, each of its names escaped whole.</summary>
    private static string AddressOf(string file) => $"file:///{string.Join('/', Written(file).TrimStart('/').Split('/').Select(Uri.EscapeDataString))}";

    /// <summary>The path <paramref name="address"/> is of: a drive's from its letter, any other from the root.</summary>
    private static string FileOf(string address)
    {
        var path = Uri.UnescapeDataString(address.StartsWith("file://", StringComparison.Ordinal) ? address["file://".Length..] : address);
        return path is ['/', var drive, ':', ..] && char.IsAsciiLetter(drive) ? path[1..] : path;
    }

    /// <summary>What the language server protocol calls the language of <paramref name="file"/>, by its ending, which tells it whether the file holds markup.</summary>
    private static string LanguageOf(string file) => Path.GetExtension(file).ToLowerInvariant() switch
    {
        ".tsx" => "typescriptreact",
        ".jsx" => "javascriptreact",
        ".js" or ".mjs" or ".cjs" => "javascript",
        _ => "typescript",
    };

    /// <summary>What <c>tsserver</c> says it no longer does.</summary>
    private sealed class Limits
    {
        private readonly ConcurrentDictionary<string, bool> _off = new(StringComparer.Ordinal);

        /// <summary>Whether it turned the language service of a project off for its size.</summary>
        public bool AnyOff => !_off.IsEmpty;

        /// <summary>Whether it turned the project of <paramref name="configuration"/> off so.</summary>
        /// <param name="configuration">Its name, as the server gives it.</param>
        public bool IsOff(string configuration) => _off.ContainsKey(configuration);

        /// <summary>Takes an event of it.</summary>
        public void Told(string name, JsonPart? body)
        {
            if (name == "projectLanguageServiceState" && body is { ValueKind: JsonValueKind.Object } state && state.TryGetProperty("languageServiceEnabled", out var enabled) && enabled.ValueKind == JsonValueKind.False)
            {
                _off[TextOf(body, "projectName") ?? string.Empty] = true;
            }
        }
    }
}
