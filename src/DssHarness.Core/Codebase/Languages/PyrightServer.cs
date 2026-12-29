using System.Text.Json;
using System.Text.Json.Nodes;
using DssHarness.Core.Codebase.ToolServers;
using DssHarness.Core.Json;
using DssHarness.Core.Processes;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>The pyright of a project.</summary>
/// <param name="Node">The Node.js that runs it, full.</param>
/// <param name="Server">Its language server's file, full.</param>
/// <param name="Reads">The interpreter whose packages it reads; null for the one it finds.</param>
/// <param name="Key">What tells it from another: its place, its version and the packages it reads.</param>
internal sealed record PyrightTool(string Node, string Server, string? Reads, string Key);

/// <summary>
/// pyright asked, by its own language server, where the names of a file are declared: one server a project, kept while its files are
/// asked of and ended with it. It takes the project's own configuration from the folder it is started at. A name of a value whose
/// type it does not know, or that nothing declares, has no place; one of a union has a place in each of its types that declares it.
/// </summary>
internal sealed class PyrightServer : IAsyncDisposable
{
    private readonly ToolServer _server;

    private PyrightServer(ToolServer server) => _server = server;

    /// <summary>Starts <paramref name="tool"/> for the project at <paramref name="folder"/>, and answers once it is ready to be asked.</summary>
    /// <param name="runner">Starts it.</param>
    /// <param name="tool">The project's pyright.</param>
    /// <param name="folder">The project's folder, full.</param>
    /// <param name="paths">The folders a module is looked for in before the packages of its environment, full, where the project's configuration names none.</param>
    /// <param name="temporary">The folder it writes what is of its run alone in, full, which whoever started it takes out: one ended leaves the folder it made.</param>
    /// <param name="cancellationToken">Ends it.</param>
    /// <exception cref="ToolServerException">It could not be started, or answers nothing.</exception>
    public static async Task<PyrightServer> StartAsync(IProcessRunner runner, PyrightTool tool, string folder, IReadOnlyList<string> paths, string temporary, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(tool);
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentException.ThrowIfNullOrEmpty(folder);
        ArgumentException.ThrowIfNullOrEmpty(temporary);
        var environment = ResolverChildren.NodeEnvironment(null, PythonChildren.Settings);

        // Its own name for it, and the ones a system has, which a version without that goes by.
        foreach (var name in (string[])["PYRIGHT_TMPDIR", "TMPDIR", "TEMP", "TMP"])
        {
            environment[name] = temporary;
        }

        var root = new Uri(folder.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar).AbsoluteUri.TrimEnd('/');
        var server = ToolServer.Start(
            runner,
            new ProcessRequest { FileName = tool.Node, Arguments = [tool.Server, "--stdio"], WorkingDirectory = folder, Environment = environment },
            new LanguageServerProtocol(),
            asked: (method, parameters) => method switch
            {
                // What an editor's settings say: the interpreter and where the project's own modules stand, so every other is the project's own configuration's.
                "workspace/configuration" => ToolReply.Of(new JsonArray([.. Items(parameters).Select(item => Setting(item, tool, paths))])),
                "client/registerCapability" or "client/unregisterCapability" or "window/workDoneProgress/create" => ToolReply.Of(null),
                _ => null,
            },
            cancellationToken: cancellationToken);

        try
        {
            _ = await server.AskAsync(
                "initialize",
                new JsonObject
                {
                    ["processId"] = null,
                    ["rootUri"] = root,
                    ["workspaceFolders"] = new JsonArray(new JsonObject { ["uri"] = root, ["name"] = "project" }),
                    ["capabilities"] = new JsonObject { ["workspace"] = new JsonObject { ["configuration"] = true, ["workspaceFolders"] = true } },
                },
                cancellationToken).ConfigureAwait(false);
            server.Tell("initialized", new JsonObject());
            return new(server);
        }
        catch
        {
            await server.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>
    /// Where each of <paramref name="places"/> of the file <paramref name="file"/> is declared: each a file, full, with a line and a character from 0. One with no place
    /// to ask of is not opened: pyright would read it for nothing, and whether it was still told of it before it was let go was a matter of who came first.
    /// </summary>
    /// <param name="file">The file, full.</param>
    /// <param name="text">Its text.</param>
    /// <param name="places">The line and the character of each name asked of, from 0.</param>
    /// <param name="cancellationToken">Stops the wait.</param>
    public async Task<IReadOnlyList<IReadOnlyList<(string File, int Line, int Character)>>> DeclaredAsync(string file, string text, IReadOnlyList<(int Line, int Character)> places, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(places);

        if (places.Count == 0)
        {
            return [];
        }

        var uri = new Uri(file).AbsoluteUri;
        _server.Tell("textDocument/didOpen", new JsonObject { ["textDocument"] = new JsonObject { ["uri"] = uri, ["languageId"] = "python", ["version"] = 1, ["text"] = text } });
        var answers = new List<IReadOnlyList<(string, int, int)>>(places.Count);

        foreach (var (line, character) in places)
        {
            Work.Step();
            var answer = await _server.AskAsync(
                "textDocument/definition",
                new JsonObject { ["textDocument"] = new JsonObject { ["uri"] = uri }, ["position"] = new JsonObject { ["line"] = line, ["character"] = character } },
                cancellationToken).ConfigureAwait(false);
            answers.Add([.. Read(answer)]);
        }

        _server.Tell("textDocument/didClose", new JsonObject { ["textDocument"] = new JsonObject { ["uri"] = uri } });
        return answers;
    }

    /// <summary>Tells it to end, and ends it and all it started.</summary>
    public ValueTask DisposeAsync() => _server.DisposeAsync();

    /// <summary>The places of an answer: one or a list, each a location; refused whole where one is written otherwise.</summary>
    internal static IEnumerable<(string File, int Line, int Character)> Read(JsonPart? answer)
    {
        if (answer is not { ValueKind: not JsonValueKind.Null } places)
        {
            yield break;
        }

        foreach (var place in places.ValueKind == JsonValueKind.Array ? places.EnumerateArray().ToList() : [places])
        {
            yield return place.ValueKind == JsonValueKind.Object
                && place.TryGetProperty("uri", out var uri) && uri.ValueKind == JsonValueKind.String && Uri.TryCreate(uri.GetString(), UriKind.Absolute, out var file) && file.IsFile
                && place.TryGetProperty("range", out var range) && range.ValueKind == JsonValueKind.Object && range.TryGetProperty("start", out var start)
                && Number(start, "line") is { } line && Number(start, "character") is { } character
                ? (LocalPath(file), line, character)
                : throw new ToolServerException($"pyright's answer is not written as this reader knows it: {place.GetRawText()}");
        }
    }

    /// <summary>The path of a file's address: a Windows drive's colon is written encoded, and its letter in lower case.</summary>
    private static string LocalPath(Uri file)
    {
        var path = Uri.UnescapeDataString(file.AbsolutePath);
        return path is ['/', var drive, ':', ..] && char.IsAsciiLetter(drive) ? Path.GetFullPath(path[1..]) : file.Host.Length > 0 ? $"//{file.Host}{path}" : path;
    }

    private static int? Number(JsonPart holder, string name)
        => holder.ValueKind == JsonValueKind.Object && holder.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number) && number >= 0 ? number : null;

    private static IEnumerable<string?> Items(JsonPart? parameters)
        => parameters is { ValueKind: JsonValueKind.Object } asked && asked.TryGetProperty("items", out var items) && items.ValueKind == JsonValueKind.Array
            ? items.EnumerateArray().Select(item => item.ValueKind == JsonValueKind.Object && item.TryGetProperty("section", out var section) && section.ValueKind == JsonValueKind.String ? section.GetString() : null)
            : [];

    /// <summary>What it is told where it asks for its settings: all it reads of them stand in one, of the language's name.</summary>
    private static JsonNode? Setting(string? section, PyrightTool tool, IReadOnlyList<string> paths)
    {
        var settings = new JsonObject();

        if (section == "python" && tool.Reads is { } python)
        {
            settings["pythonPath"] = python;
        }

        if (section == "python" && paths.Count > 0)
        {
            settings["analysis"] = new JsonObject { ["extraPaths"] = new JsonArray([.. paths.Select(path => (JsonNode)path)]) };
        }

        return settings;
    }
}
