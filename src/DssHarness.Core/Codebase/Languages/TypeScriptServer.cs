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
/// A project's own TypeScript, asked through the server it ships (<see cref="TypeScriptCompiler"/>): version 6 by its
/// <c>tsserver</c>, which Node runs, from 7 its language server. What it answers is what its compiler bound, by the
/// configuration its own rules give a file; none of its questions that guess is asked.
/// </summary>
/// <remarks>
/// A project's configuration may name plugins, code that changes what the server answers. Version 7 runs none. Version 6's
/// server looks for them from where its own files stand, up through every folder above, so it is run from a copy of them
/// that no <c>node_modules</c> stands above (<see cref="Copied"/>): it finds none, and answers all else as from its own place.
/// It is told to fetch no types of its own accord, for the graph asks no network; and to leave the watching of files to who asked,
/// which watches none: a bind is over before a file it holds is written again.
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
            // Files no configuration includes are one project, as version 7 makes them: scripts of one page name each other's globals, and one program is made and not one a file.
            arguments = copy is null ? ["--lsp", "--stdio"] : [Copied(fileSystem, compiler, copy.Path, cancellationToken), "--disableAutomaticTypingAcquisition", "--suppressDiagnosticEvents", "--canUseWatchEvents", "--useSingleInferredProject"];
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
    /// <param name="written">The ending of a file of the language it is written in, where that is another than its name says: <c>.js</c> of a JavaScript one, whose types its comments say. Null where its name says it.</param>
    public void Open(string file, string text, string? written = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(file);
        ArgumentNullException.ThrowIfNull(text);

        if (SpeaksProtocol)
        {
            _server.Tell("textDocument/didOpen", new JsonObject { ["textDocument"] = new JsonObject { ["uri"] = AddressOf(file), ["languageId"] = LanguageOf(written ?? file), ["version"] = 1, ["text"] = text } });
        }
        else
        {
            lock (_opening)
            {
                _opening.Add((file, text, written));
            }
        }
    }

    /// <summary>
    /// The files opened and not yet told, which <c>tsserver</c> is told together before the next question: it works its program out anew after each
    /// message that opens one, a step for every file of the project, so files told one by one would cost the square of them.
    /// </summary>
    private readonly List<(string File, string Text, string? Written)> _opening = [];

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
        List<(string File, string Text, string? Written)> opening;

        lock (_opening)
        {
            opening = [.. _opening];
            _opening.Clear();
        }

        var told = new List<Task>();
        var files = new JsonArray();
        var length = 0L;

        foreach (var (file, text, written) in opening)
        {
            Work.Step();
            var opened = new JsonObject { ["file"] = Written(file), ["fileContent"] = text };

            if (written is not null)
            {
                opened["scriptKindName"] = written.TrimStart('.').ToUpperInvariant();
            }

            files.Add(opened);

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
    /// does, which it binds in a project of its own making.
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
    /// them, as its own command line lists them (<c>--listFilesOnly</c>): full paths, as it writes them. It is asked as one that writes nothing (<see cref="WritingNothing"/>).
    /// Where it finds an error in what it reads - code that does not parse, an option it takes no more - it says so before them and ends as failed, and lists them all the same.
    /// </summary>
    /// <param name="configuration">The configuration's full path.</param>
    /// <param name="cancellationToken">Stops it.</param>
    /// <exception cref="ToolServerException">It lists none, with why.</exception>
    public async Task<TypeScriptListing> FilesOfAsync(string configuration, CancellationToken cancellationToken = default)
    {
        var (result, failed) = await RanAsync(configuration, ["--listFilesOnly", .. WritingNothing], cancellationToken).ConfigureAwait(false);

        // It ends 1 or 2 with an error to tell; any other end cut it off, whatever it wrote before.
        IReadOnlyList<string> listed = result is { TimedOut: false, ExitCode: 0 or 1 or 2 } ? [.. result.StandardOutput.Split('\n').Select(line => line.TrimEnd()).Where(IsFile)] : [];

        return failed is null || listed.Count > 0
            ? new(listed, failed) { Faulty = failed is null ? [] : [.. result!.StandardOutput.Split('\n').Where(line => line.Contains(Fault, StringComparison.Ordinal)).Select(FaultyFile)] }
            : throw Unread(configuration, failed);

        // An error names its file first too, whole where the compiler ran from another drive.
        static bool IsFile(string line) => Path.IsPathFullyQualified(line) && !line.Contains(Fault, StringComparison.Ordinal);
    }

    /// <summary>What stands before the number of an error the command line tells, after where it found it.</summary>
    private const string Fault = "error TS";

    /// <summary>The file <paramref name="line"/>, an error the command line tells, was found in, <c>src/a.ts(3,5): error TS1005: ...</c>; null where it names none.</summary>
    private static string? FaultyFile(string line)
        => line.IndexOf("): " + Fault, StringComparison.Ordinal) is var end and > 0 && line.LastIndexOf('(', end) is var at and > 0 ? line[..at] : null;

    /// <summary>
    /// The files compiled with <paramref name="file"/> by the configuration at <paramref name="configuration"/>, whatever git ignores, as the compiler writes them: <c>tsserver</c> holds them already, and
    /// version 7's command line listed them where it wrote the declarations.
    /// </summary>
    /// <param name="configuration">The configuration's full path.</param>
    /// <param name="file">A file it compiles, as the compiler is shown it.</param>
    /// <param name="cancellationToken">Stops it.</param>
    /// <exception cref="ToolServerException">It lists none, with why: refused where it answers of other files all the same.</exception>
    public async Task<TypeScriptListing> ProgramOfAsync(string configuration, string file, CancellationToken cancellationToken = default)
    {
        try
        {
            if (SpeaksProtocol)
            {
                return _listed.TryGetValue(configuration, out var listed) ? listed : _listed[configuration] = await FilesOfAsync(configuration, cancellationToken).ConfigureAwait(false);
            }

            return await AskAsync("projectInfo", Projected(file, new JsonObject { ["file"] = Written(file), ["needFileNameList"] = true }), cancellationToken).ConfigureAwait(false) is { ValueKind: JsonValueKind.Object } body
                && body.TryGetProperty("fileNames", out var names) && names.ValueKind == JsonValueKind.Array ? new([.. names.EnumerateArray().Select(name => name.GetString()).OfType<string>()], null) : new([], null);
        }
        catch (ToolServerException ex) when (SpeaksProtocol && ex.Refused is null)
        {
            // A run of the command line of its own: the server, which others are asked of, stands.
            throw new ToolServerException(ex.Message, ex) { Refused = ex.Message };
        }
    }

    /// <summary>The files version 7 listed for each configuration.</summary>
    private readonly Dictionary<string, TypeScriptListing> _listed = new(StringComparer.Ordinal);

    /// <summary>The configuration at <paramref name="configuration"/> as the compiler reads it, all it extends worked in (<c>--showConfig</c>).</summary>
    /// <param name="configuration">The configuration's full path.</param>
    /// <param name="cancellationToken">Stops it.</param>
    /// <exception cref="ToolServerException">It does not read, with why.</exception>
    /// <exception cref="JsonException">What is shown is no JSON.</exception>
    public async Task<JsonPart> ShownAsync(string configuration, CancellationToken cancellationToken = default)
        => JsonDepth.ParseDocument(await RunAsync(configuration, ["--showConfig"], cancellationToken).ConfigureAwait(false)).RootElement;

    /// <summary>
    /// Has <paramref name="files"/>, which no configuration the compiler looks for leads to, asked by the configuration at
    /// <paramref name="configuration"/> from now on, as opened by their own (<see cref="Open"/>) or before it. A language
    /// server is told the <c>tsconfig.json</c> beside that one references it; <c>tsserver</c> is given one of ours that stands for it.
    /// Nothing is written into the project.
    /// </summary>
    /// <param name="configuration">The configuration's full path.</param>
    /// <param name="files">Each file's full path.</param>
    /// <param name="cancellationToken">Stops it.</param>
    /// <param name="shown">Those of them that are opened where no file stands, which the configuration's own words include none of: the compiler is told each is one of its.</param>
    /// <exception cref="ToolServerException">The configuration does not read, with why.</exception>
    public async Task OpenByAsync(string configuration, IEnumerable<string> files, CancellationToken cancellationToken = default, IReadOnlyList<string>? shown = null)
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

            var written = await StandingAsync(configuration, cancellationToken, also: shown).ConfigureAwait(false);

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

    /// <summary>Writes the configuration of ours that stands for <paramref name="configuration"/> into the copy <c>tsserver</c> runs from, and has it opened; its name, as the server is told it. It compiles <paramref name="also"/> too, files opened where none stands.</summary>
    /// <exception cref="ToolServerException">The configuration does not read, with why.</exception>
    private async Task<string> StandingAsync(string configuration, CancellationToken cancellationToken, IReadOnlyDictionary<string, JsonNode?>? writing = null, IReadOnlyList<string>? also = null)
    {
        try
        {
            JsonPart shown;

            try
            {
                shown = await ShownAsync(configuration, cancellationToken).ConfigureAwait(false);
            }
            catch (ToolServerException ex) when (also is not null && ex.Message.Contains(NoInputs, StringComparison.Ordinal))
            {
                // It includes components alone, no file the compiler sees, which it then shows nothing of: what it is built on is kept by extending it, but for a folder named by where it stands.
                shown = (await ReadAsync(configuration, cancellationToken).ConfigureAwait(false)).Contains("${configDir}", StringComparison.Ordinal) ? throw new ToolServerException(ex.Message, ex) : JsonDepth.ParseDocument("{}").RootElement;
            }

            var standing = Path.Combine(_copy!.Path, "configured", (Interlocked.Increment(ref _standing) - 1).ToString(CultureInfo.InvariantCulture), "tsconfig.json");
            _fileSystem.CreateDirectory(Path.GetDirectoryName(standing)!);
            _fileSystem.WriteAtomic(standing, stream => stream.Write(Encoding.UTF8.GetBytes(TypeScriptConfigurations.StandingFor(configuration, shown, _fileSystem.IsDirectoryOrRaise, writing, also))), cancellationToken);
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

    /// <summary>
    /// Where the code of what the name at a place of <paramref name="file"/>, one opened, is bound to stands, where its declaration is one written for JavaScript: the compiler's own way from the one to the
    /// other. None where it finds none.
    /// </summary>
    /// <param name="file">The file's absolute path.</param>
    /// <param name="line">The line, from 0.</param>
    /// <param name="character">The character of it the name begins at, from 0.</param>
    /// <param name="cancellationToken">Stops the wait.</param>
    public Task<IReadOnlyList<TypeScriptPlace>> SourceAtAsync(string file, int line, int character, CancellationToken cancellationToken = default)
        => AskPlacesAsync(SpeaksProtocol ? "custom/textDocument/sourceDefinition" : "findSourceDefinition", file, line, character, cancellationToken);

    /// <summary>What has the compiler write declarations alone, whatever the project has it write: each type worked out, each member an internal one or not, and no comment.</summary>
    private static Dictionary<string, JsonNode?> Declaring() => new(StringComparer.Ordinal)
    {
        ["declaration"] = true,
        ["emitDeclarationOnly"] = true,
        ["declarationMap"] = false,
        ["noEmit"] = false,
        ["noEmitOnError"] = false,
        ["composite"] = false,
        ["incremental"] = false,
        ["isolatedDeclarations"] = false,
        ["stripInternal"] = false,
        ["removeComments"] = true,
    };

    /// <summary>What the command line wrote of each configuration's files (<see cref="WrittenAsync"/>), by it: once a server, whose files stand as they are until it ends.</summary>
    private readonly Dictionary<string, IReadOnlyDictionary<string, string>> _written = new(StringComparer.Ordinal);

    /// <summary>
    /// The declarations the compiler writes of <paramref name="files"/> by the configuration at <paramref name="configuration"/>, by the file as it is given: what each shows the files that import it,
    /// inferred types worked out. One it writes none of, as where a type of it cannot be named, is not among them. Nothing is written into the project.
    /// </summary>
    /// <param name="configuration">The configuration's full path.</param>
    /// <param name="files">Each file's full path.</param>
    /// <param name="root">The tree's root, full.</param>
    /// <param name="named">The file each module's name that is no path is led to, as the server is shown it and a command line is not; null where that is not one file each, and nothing is then told by a command line.</param>
    /// <param name="cancellationToken">Stops it.</param>
    public async Task<IReadOnlyDictionary<string, string>> DeclarationsAsync(string configuration, IReadOnlyCollection<string> files, string root, IReadOnlyDictionary<string, string>? named, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(configuration);
        ArgumentNullException.ThrowIfNull(files);

        var declared = new Dictionary<string, string>(StringComparer.Ordinal);

        if (_copy is null)
        {
            if (named is not null && !_written.ContainsKey(configuration))
            {
                _written[configuration] = await WrittenAsync(configuration, root, named, cancellationToken).ConfigureAwait(false);
            }

            foreach (var file in files)
            {
                Work.Step();

                if (_written.TryGetValue(configuration, out var written) && written.TryGetValue(Path.GetRelativePath(root, file), out var text))
                {
                    declared[file] = text;
                }
            }

            return declared;
        }

        string standing;

        try
        {
            standing = await StandingAsync(configuration, cancellationToken, Declaring()).ConfigureAwait(false);
        }
        catch (ToolServerException) when (!cancellationToken.IsCancellationRequested)
        {
            return declared;
        }

        var asked = files.Select(file => (File: file, Answer: EmittedAsync(file))).ToList();
        await Task.WhenAll(asked.Select(one => one.Answer)).ConfigureAwait(false);

        foreach (var (file, answer) in asked)
        {
            if (await answer.ConfigureAwait(false) is { } text)
            {
                declared[file] = text;
            }
        }

        // It holds every file asked by its own configuration too, and is to answer for none of them.
        await AskAsync("closeExternalProject", new JsonObject { ["projectFileName"] = $"{standing}.asked" }, cancellationToken).ConfigureAwait(false);
        return declared;

        async Task<string?> EmittedAsync(string file)
        {
            try
            {
                return await AskAsync("emit-output", new JsonObject { ["file"] = Written(file), ["projectFileName"] = standing }, cancellationToken).ConfigureAwait(false) is { ValueKind: JsonValueKind.Object } body
                    && body.TryGetProperty("outputFiles", out var outputs) && outputs.ValueKind == JsonValueKind.Array
                    && outputs.EnumerateArray().Where(output => TextOf(output, "name") is { } name && name.EndsWith("ts", StringComparison.Ordinal)).ToList() is [var one] ? TextOf(one, "text") : null;
            }
            catch (ToolServerException ex) when (ex.Refused is not null)
            {
                return null;
            }
        }
    }

    /// <summary>
    /// What the compiler's own command line writes of every file of <paramref name="configuration"/>, by the file's path from the root, for it may write a drive another way than it was given: by a configuration of ours in a folder of ours, where it writes them too.
    /// None where a source it would write of stands outside the tree, whose declarations would be written beside it.
    /// </summary>
    private async Task<IReadOnlyDictionary<string, string>> WrittenAsync(string configuration, string root, IReadOnlyDictionary<string, string> named, CancellationToken cancellationToken)
    {
        var written = new Dictionary<string, string>(StringComparer.Ordinal);
        var folder = GraphToolchain.WrittenIn(_fileSystem).Below($"typescript-{Guid.NewGuid():N}");
        folder.Fresh();

        try
        {
            var (ours, into) = (Path.Combine(folder.Path, "tsconfig.json"), folder.Below("written"));
            var shown = await ShownAsync(configuration, cancellationToken).ConfigureAwait(false);
            var settings = new Dictionary<string, JsonNode?>(Declaring(), StringComparer.Ordinal)
            {
                ["rootDir"] = Written(root),
                ["outDir"] = Written(into.Path),
                ["declarationDir"] = Written(into.Path),
                ["skipLibCheck"] = true,
                ["noCheck"] = true,
                ["paths"] = PathsOf(configuration, shown, root, named),
            };
            _fileSystem.WriteAtomic(ours, stream => stream.Write(Encoding.UTF8.GetBytes(TypeScriptConfigurations.StandingFor(configuration, shown, _fileSystem.IsDirectoryOrRaise, settings))), cancellationToken);
            var listing = await FilesOfAsync(ours, cancellationToken).ConfigureAwait(false);
            var sources = listing.Files;

            // One with an error to tell is asked by the project's own configuration, which that is of, where it is asked for the files alone.
            if (listing.Said is null)
            {
                _listed[configuration] = listing;
            }

            if (sources.Any(file => !file.Contains("/node_modules/", StringComparison.Ordinal) && !IsDeclaration(file) && Path.GetRelativePath(root, file) is var path && (path.StartsWith("..", StringComparison.Ordinal) || Path.IsPathFullyQualified(path))))
            {
                return written;
            }

            // It ends as failed where it has anything to say of the code, and writes what it can all the same.
            await ResolverChildren.RunAsync(_runner, _started with { Arguments = ["-p", ours] }, cancellationToken).ConfigureAwait(false);

            foreach (var of in sources.Where(file => !IsDeclaration(file)).GroupBy(DeclaredAs, StringComparer.Ordinal).Where(of => of.Count() == 1))
            {
                Work.Step();

                if (into.Below(Path.GetDirectoryName(of.Key)!).Read(Path.GetFileName(of.Key)) is { } bytes)
                {
                    written[Path.GetRelativePath(root, of.First())] = Encoding.UTF8.GetString(bytes);
                }
            }

            return written;

            string DeclaredAs(string file)
            {
                var path = Path.GetRelativePath(root, file);
                var ending = Path.GetExtension(path);
                return path[..^ending.Length] + ending switch { ".mts" or ".mjs" => ".d.mts", ".cts" or ".cjs" => ".d.cts", _ => ".d.ts" };
            }
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested && (ex is ToolServerException or JsonException || KnownCauses.FileFailure(ex)))
        {
            return written;
        }
        finally
        {
            folder.Remove();
        }

        static bool IsDeclaration(string file) => file.EndsWith(".d.ts", StringComparison.Ordinal) || file.EndsWith(".d.mts", StringComparison.Ordinal) || file.EndsWith(".d.cts", StringComparison.Ordinal) || file.EndsWith(".json", StringComparison.Ordinal);
    }

    /// <summary>What the names of modules that are no path mean to <paramref name="configuration"/>, each file and folder whole: each of <paramref name="named"/> its file, and what the project maps besides.</summary>
    private static JsonObject PathsOf(string configuration, JsonPart shown, string root, IReadOnlyDictionary<string, string> named)
    {
        var paths = new JsonObject();
        var folders = new List<string>();

        for (var from = Path.GetDirectoryName(Path.GetFullPath(configuration)); from is not null && from.Length >= root.TrimEnd(Path.DirectorySeparatorChar).Length; from = Path.GetDirectoryName(from))
        {
            folders.Add(from);
        }

        if (shown.TryGetProperty("compilerOptions", out var options) && options.ValueKind == JsonValueKind.Object && options.TryGetProperty("paths", out var mapped) && mapped.ValueKind == JsonValueKind.Object)
        {
            foreach (var map in mapped.EnumerateObject().Where(map => map.Value.ValueKind == JsonValueKind.Array))
            {
                // One is written from the configuration that holds it, which this one may extend: each folder it may be is tried, the nearest first.
                paths[map.Name] = new JsonArray([.. map.Value.EnumerateArray().Where(target => target.ValueKind == JsonValueKind.String)
                    .SelectMany(target => folders.Select(folder => Written(Path.GetFullPath(Path.Combine(folder, target.GetString()!))))).Distinct(StringComparer.Ordinal).Select(target => (JsonNode)target)]);
            }
        }

        foreach (var (name, file) in named)
        {
            paths[name] = new JsonArray(Written(file));
        }

        return paths;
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

    /// <summary>What the compiler says of a configuration that includes no file it sees.</summary>
    private const string NoInputs = "TS18003";

    /// <summary>
    /// Has the command line compile as one that writes nothing: one that would write is refused for where it would, over a source or into a folder it is not told the root of, though all it is asked is
    /// which files it reads. A project whose code another tool builds has no need to say it.
    /// </summary>
    private static readonly string[] WritingNothing = ["--noEmit"];

    /// <summary>What the project's own command line writes of <paramref name="configuration"/>, asked <paramref name="question"/>: it compiles nothing and writes no file.</summary>
    private async Task<string> RunAsync(string configuration, IReadOnlyList<string> question, CancellationToken cancellationToken)
    {
        var (result, failed) = await RanAsync(configuration, question, cancellationToken).ConfigureAwait(false);

        return result is not null && failed is null ? result.StandardOutput : throw Unread(configuration, failed);
    }

    /// <summary>The run of that question, and what it said where it failed.</summary>
    private Task<(ProcessResult? Result, string? Failed)> RanAsync(string configuration, IReadOnlyList<string> question, CancellationToken cancellationToken)
    {
        IReadOnlyList<string> asked = ["-p", configuration, .. question];
        return ResolverChildren.RunAsync(
            _runner,
            _started with { Arguments = _copy is null ? asked : [Path.Combine(_copy.Path, "typescript", "lib", "tsc.js"), .. asked] },
            cancellationToken);
    }

    /// <summary>What says that the compiler does not read <paramref name="configuration"/>, with <paramref name="failed"/>, the error it told.</summary>
    internal static ToolServerException Unread(string configuration, string? failed) => new($"TypeScript does not read '{configuration}': {failed}");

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

                // Shown a file no configuration includes it would else have npm fetch declarations for what the file takes, as tsserver is told by its own word not to.
                ["initializationOptions"] = new JsonObject { ["userPreferences"] = new JsonObject { ["disableAutomaticTypeAcquisition"] = true } },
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
                question.Contains('/', StringComparison.Ordinal) ? question : $"textDocument/{question}",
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

/// <summary>The files a compiler lists of a configuration (<see cref="TypeScriptServer.FilesOfAsync"/>).</summary>
/// <param name="Files">Them, full, as it writes them.</param>
/// <param name="Said">The error it told beside them; null for none.</param>
internal sealed record TypeScriptListing(IReadOnlyList<string> Files, string? Said)
{
    /// <summary>The file each error was found in, as the compiler writes it - from the folder it ran in, or whole -, null for one of no file: an option it does not take.</summary>
    public IReadOnlyList<string?> Faulty { get; init; } = [];
}
