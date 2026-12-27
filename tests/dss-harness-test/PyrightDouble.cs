using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using DssHarness.Core.Codebase.Languages;
using DssHarness.Core.Codebase.ToolServers;
using DssHarness.Core.Hosts;
using DssHarness.Core.Processes;

namespace DssHarness.Tests;

/// <summary>
/// pyright's language server at the process seam, for the tests: it answers where a name is declared by what it is told of the
/// places (<see cref="Declared"/>), and keeps each file it was asked of. What the real one answers is no row of these.
/// </summary>
internal sealed class PyrightDouble : IProcessRunner, IDisposable
{
    private readonly TempDirectory _installed = new();

    public PyrightDouble()
    {
        _installed.WriteFile("node_modules/pyright/langserver.index.js", string.Empty);
        _installed.WriteFile("node_modules/pyright/package.json", """{"version": "1.1.414"}""");
        _installed.WriteFile("pyright-langserver.cmd", string.Empty);
    }

    /// <summary>Where the name at each place - <c>use.py:4:10</c>, a line and a character from 0 - is declared, each so written; one with no entry has no place.</summary>
    public Dictionary<string, string[]> Declared { get; } = new(StringComparer.Ordinal);

    /// <summary>The files it was asked of, in order, those of each start apart.</summary>
    public List<List<string>> Asked { get; } = [];

    /// <summary>Whether a mypy is on the PATH beside it, which fails as it is run.</summary>
    public bool WithMypy { get; init; }

    /// <summary>Whether a mypy was run.</summary>
    public bool RanMypy { get; private set; }

    /// <summary>Each server started.</summary>
    public List<ProcessRequest> Started { get; } = [];

    /// <summary>Whether the server ends as it is asked its first question.</summary>
    public bool Ends { get; set; }

    /// <summary>The place it breaks off at as it is asked where the name there is declared, written as <see cref="Declared"/>'s are; null for none.</summary>
    public string? BreaksAt { get; set; }

    /// <summary>A resolver that binds by it, which keeps what it binds from in <paramref name="store"/>, the tree's own where none is given.</summary>
    public PythonResolver Resolver(CodebaseGraphTree tree, DssHarness.Core.Orchestration.OrchestrationStore? store = null)
    {
        ArgumentNullException.ThrowIfNull(tree);
        return new(this, tree.Harness.FileSystem, store ?? tree.Store, () => new PythonInstalls(tree.Harness.FileSystem, windows: true, this));
    }

    public Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        Started.Add(request);

        if (request.FileName != "node")
        {
            RanMypy = true;
            return Task.FromResult(new ProcessResult(2, string.Empty, "it is none\n", TimeSpan.Zero, TimedOut: false));
        }

        if (Ends)
        {
            return Task.FromResult(new ProcessResult(1, string.Empty, "it broke\n", TimeSpan.Zero, TimedOut: false));
        }

        Asked.Add([]);
        return Task.Run(
            () =>
            {
                request.StandardInput!.WriteTo(new Taken(ToolFraming.ContentLength.Read(message => Answer(request, message))), cancellationToken);
                return new ProcessResult(0, string.Empty, string.Empty, TimeSpan.Zero, TimedOut: false);
            },
            CancellationToken.None);
    }

    public ProgramLocation Locate(string command) => command switch
    {
        "node" => new(command, ProgramFound.OnPath, "node"),
        "pyright-langserver" => new(command, ProgramFound.OnPath, _installed.Combine("pyright-langserver.cmd")),
        "mypy" when WithMypy => new(command, ProgramFound.OnPath, _installed.Combine("bin", "mypy")),
        _ => new(command, ProgramFound.Nowhere),
    };

    public ProgramLocation Locate(string command, string startsIn) => Locate(command);

    public IReadOnlyDictionary<string, string?> Sees(IReadOnlyDictionary<string, string?> environment) => environment;

    public void Dispose() => _installed.Dispose();

    private void Answer(ProcessRequest request, ReadOnlyMemory<byte> message)
    {
        using var read = JsonDocument.Parse(message);
        var asked = read.RootElement;

        if (!asked.TryGetProperty("method", out var method) || !asked.TryGetProperty("id", out var id))
        {
            if (method.ValueKind == JsonValueKind.String && method.GetString() == "textDocument/didOpen")
            {
                Asked[^1].Add(Named(asked, request));
            }

            return;
        }

        if (method.GetString() == "textDocument/definition" && BreaksAt == $"{Named(asked, request)}:{Position(asked)}")
        {
            throw new IOException("the pipe is closed");
        }

        JsonNode? result = method.GetString() == "textDocument/definition"
            ? new JsonArray([.. (Declared.GetValueOrDefault($"{Named(asked, request)}:{Position(asked)}") ?? []).Select(place => Location(place, request))])
            : new JsonObject();
        request.StandardOutputTo!.Write(ToolFraming.ContentLength.Framed(Encoding.UTF8.GetBytes(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id.GetInt64(), ["result"] = result }.ToJsonString())));
    }

    private static string Position(JsonElement asked)
        => asked.GetProperty("params").GetProperty("position") is var position ? $"{position.GetProperty("line").GetInt32()}:{position.GetProperty("character").GetInt32()}" : string.Empty;

    private static string Named(JsonElement asked, ProcessRequest request)
        => Path.GetRelativePath(request.WorkingDirectory!, new Uri(asked.GetProperty("params").GetProperty("textDocument").GetProperty("uri").GetString()!).LocalPath).Replace('\\', '/');

    private static JsonObject Location(string place, ProcessRequest request)
    {
        var parts = place.Split(':');
        var at = new JsonObject { ["line"] = int.Parse(parts[^2], System.Globalization.CultureInfo.InvariantCulture), ["character"] = int.Parse(parts[^1], System.Globalization.CultureInfo.InvariantCulture) };
        return new JsonObject { ["uri"] = new Uri(Path.Combine(request.WorkingDirectory!, parts[0])).AbsoluteUri, ["range"] = new JsonObject { ["start"] = at, ["end"] = at.DeepClone() } };
    }

    /// <summary>What the client writes, handed on as it is written.</summary>
    private sealed class Taken(ToolFraming.Reader reader) : MemoryStream
    {
        public override void Write(byte[] buffer, int offset, int count) => reader.Take(buffer.AsSpan(offset, count));

        public override void Write(ReadOnlySpan<byte> buffer) => reader.Take(buffer);
    }
}
