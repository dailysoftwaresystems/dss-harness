using System.Text.Json;
using System.Text.Json.Nodes;
using DssHarness.Core.Codebase.ToolServers;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Json;
using DssHarness.Core.Processes;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>What a configuration says of the components it compiles.</summary>
/// <param name="Files">Each file it includes, a component's among them, full, as TypeScript writes it.</param>
/// <param name="References">Each configuration it references, full.</param>
/// <param name="Scripts">Whether it compiles JavaScript.</param>
internal sealed record VueConfiguration(IReadOnlyList<string> Files, IReadOnlyList<string> References, bool Scripts);

/// <summary>
/// A project's own Vue tools, asked for the TypeScript they make of a component, with where each part of it stands in the component's file
/// (<see cref="VueMade"/>): the same text <c>vue-tsc</c> has TypeScript check.
/// </summary>
/// <remarks>
/// They are a library of Node's with no command that writes that text, so they are called by <see cref="Program"/>: the one program in another
/// language than C# this tool holds. It calls them and hands out what they answer, and nothing else: every rule of what is asked and of what an
/// answer means is here and in what asks. It is given to Node as an argument, written into no file, and runs as every tool of the
/// graph's does, held as the tree's own code is (<see cref="GraphToolchain.Held"/>), for the packages it loads are the project's.
/// </remarks>
internal sealed class VueCompiler : IAsyncDisposable
{
    /// <summary>
    /// What Node runs, given the folder of Vue's tools and that of TypeScript: it answers a question a line, in the shape of TypeScript's
    /// own server's (<see cref="TypeScriptServerProtocol"/>). They are given no way to write: version 2 would lay a file of types in the project's packages, and with none it writes them into the first component a plugin of its makes. So
    /// each component is given one of its own: what is made of it hangs on no other. A configuration's plugins are the project's code, and may write what they
    /// please to the console, which is not where the answers go.
    /// </summary>
    internal const string Program = """
        const [tools, compiler] = process.argv.slice(-2);
        console.log = console.info = console.debug = console.error;
        const vue = require(tools), ts = require(compiler), { dirname } = require('node:path'), held = new Map(), host = { ...ts.sys, writeFile: undefined };
        const project = file => {
          if (!held.has(file)) {
            const { options, vueOptions } = file ? vue.createParsedCommandLine(ts, host, file) : { options: {}, vueOptions: vue.getDefaultCompilerOptions() };
            const others = vue.getAllExtensions(vueOptions).map(ending => ({ extension: ending.slice(1), isMixedContent: true, scriptKind: ts.ScriptKind.Deferred }));
            const read = file ? ts.parseJsonConfigFileContent(ts.readConfigFile(file, ts.sys.readFile).config, ts.sys, dirname(file), {}, file, undefined, others) : { fileNames: [] };
            held.set(file, { read, options, vueOptions });
          }
          return held.get(file);
        };
        const answers = {
          configuration({ file }) {
            const { read } = project(file);
            return { files: read.fileNames, references: (read.projectReferences ?? []).map(ts.resolveProjectReferencePath), scripts: !!read.options.allowJs };
          },
          component({ configuration, file, text }) {
            const { options, vueOptions } = project(configuration), plugin = vue.createVueLanguagePlugin(ts, options, vueOptions, name => name), made = plugin.createVirtualCode(file, 'vue', ts.ScriptSnapshot.fromString(text));
            const { extension, code } = plugin.typescript.getServiceScript(made), { snapshot, mappings } = code;
            const places = mappings.flatMap(({ data, sourceOffsets, generatedOffsets, lengths, generatedLengths }) => data.navigation ? sourceOffsets.map((at, n) => [at, lengths[n], generatedOffsets[n], (generatedLengths ?? lengths)[n]]) : []);
            plugin.disposeVirtualCode?.(file, made);
            return { extension, text: snapshot.getText(0, snapshot.getLength()), places };
          },
          loaded: () => ({ files: Object.keys(require.cache) }),
        };
        require('node:readline').createInterface({ input: process.stdin }).on('line', line => {
          const { seq, command, arguments: asked } = JSON.parse(line), answer = { type: 'response', request_seq: seq, success: true };
          try { answer.body = answers[command](asked); } catch (error) { answer.success = false; answer.message = String(error?.message ?? error); }
          const said = Buffer.from(JSON.stringify(answer));
          process.stdout.write(`Content-Length: ${said.length}\r\n\r\n`);
          process.stdout.write(said);
        });
        """;

    private readonly ToolServer _server;

    private VueCompiler(ToolServer server) => _server = server;

    /// <summary>Starts <paramref name="tools"/>, and answers at once: ones that cannot be started say so to their first question.</summary>
    /// <param name="runner">Starts Node.</param>
    /// <param name="tools">The project's Vue tools.</param>
    /// <param name="root">The tree's root, full, which they run in.</param>
    /// <param name="environment">Their environment (<see cref="ResolverChildren.Environment"/>).</param>
    /// <param name="cancellationToken">Ends them.</param>
    public static VueCompiler Start(IProcessRunner runner, VueTools tools, string root, IReadOnlyDictionary<string, string?> environment, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(tools);
        ArgumentException.ThrowIfNullOrEmpty(root);

        return new(ToolServer.Start(
            runner,
            new ProcessRequest { FileName = "node", Arguments = ["-e", Program, "--", tools.Package, tools.TypeScript], WorkingDirectory = root, Environment = environment },
            new TypeScriptServerProtocol(),
            cancellationToken: cancellationToken));
    }

    /// <summary>What the configuration at <paramref name="file"/> says.</summary>
    /// <param name="file">Its full path.</param>
    /// <param name="cancellationToken">Stops the wait.</param>
    /// <exception cref="ToolServerException">It does not read, or the tools answer nothing more, with why.</exception>
    public async Task<VueConfiguration> ConfigurationAsync(string file, CancellationToken cancellationToken = default)
    {
        var said = Object(await _server.AskAsync("configuration", new JsonObject { ["file"] = PathContainment.Forward(file) }, cancellationToken).ConfigureAwait(false));
        return new([.. Texts("files")], [.. Texts("references")], said.GetProperty("scripts").ValueKind == JsonValueKind.True);

        IEnumerable<string> Texts(string name) => said.GetProperty(name).EnumerateArray().Select(text => text.GetString()!);
    }

    /// <summary>Each file Node loaded for what was asked so far, full: the tools' own, and those of the project's plugins of them.</summary>
    /// <param name="cancellationToken">Stops the wait.</param>
    /// <exception cref="ToolServerException">The tools answer nothing more, with why.</exception>
    public async Task<IReadOnlyList<string>> LoadedAsync(CancellationToken cancellationToken = default)
        => [.. Object(await _server.AskAsync("loaded", new JsonObject(), cancellationToken).ConfigureAwait(false)).GetProperty("files").EnumerateArray().Select(file => file.GetString()!)];

    /// <summary>The TypeScript the tools make of the component <paramref name="text"/> is, by its project's configuration.</summary>
    /// <param name="configuration">The configuration's full path; null of a component none compiles, made as Vue does by default.</param>
    /// <param name="path">The component's path from the root.</param>
    /// <param name="holding">The folder, by its path from the root, a file beside the component finds the package of that name from (<see cref="VueShown.Of"/>).</param>
    /// <param name="file">Its full path.</param>
    /// <param name="text">What it holds, each line ended by one line feed.</param>
    /// <param name="cancellationToken">Stops the wait.</param>
    /// <exception cref="ToolServerException">They make none of it, or answer nothing more, with why.</exception>
    public async Task<VueMade> MakeAsync(string? configuration, string path, Func<string, string> holding, string file, string text, CancellationToken cancellationToken = default)
    {
        var said = Object(await _server.AskAsync(
            "component",
            new JsonObject { ["configuration"] = configuration is null ? string.Empty : PathContainment.Forward(configuration), ["file"] = PathContainment.Forward(file), ["text"] = text },
            cancellationToken).ConfigureAwait(false));

        return VueShown.Of(
            path,
            holding,
            said.GetProperty("extension").GetString()!,
            said.GetProperty("text").GetString()!,
            [.. said.GetProperty("places").EnumerateArray().Select(place => place.EnumerateArray().Select(number => number.GetInt32()).ToArray()).Select(place => new VuePlace(place[0], place[1], place[2], place[3]))]);
    }

    /// <inheritdoc/>
    public ValueTask DisposeAsync() => _server.DisposeAsync();

    private static JsonPart Object(JsonPart? said) => said is { ValueKind: JsonValueKind.Object } answer ? answer : throw new ToolServerException("Vue's tools answered nothing");
}
