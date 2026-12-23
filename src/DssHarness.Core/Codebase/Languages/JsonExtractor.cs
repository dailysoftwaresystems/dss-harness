using System.Text.Json;

namespace DssHarness.Core.Codebase.Languages;

/// <summary>
/// A JSON data file - <c>.json</c>, <c>.jsonc</c>, <c>.json5</c> and Babel's <c>.babelrc</c>, comments and trailing commas allowed - read as the
/// data it holds, its nodes made as every data file's are (<see cref="DataNodes"/>): each member that holds others a
/// <c>section</c> over its lines inside the section that holds it, and each scalar key a <c>member</c> SubKind <c>key</c>
/// named by its path (<c>targets.x64.callingConvention</c>, an item by its place <c>limits[1].value</c>, a name that is
/// empty or white space in brackets <c>packages[""].name</c>, a name holding a dot or a bracket quoted in brackets
/// <c>Logging.LogLevel["Microsoft.AspNetCore"]</c>), its value as its summary - every one, however deep. Each reference a
/// member of it makes of another file, told by the member's name, is an import of that file (<see cref="DataReferences"/>),
/// and of a file a tool reads as its configuration, what that tool finds it names - an <c>extends</c>, Babel's presets and
/// plugins among it - only where that tool reads one (<see cref="ConfigExtends.Named"/>).
/// The named manifests - <c>package.json</c>, <c>tsconfig.json</c>, <c>jsconfig.json</c>, <c>composer.json</c> - keep their
/// own extractors, an exact name winning over an extension; a runner's configuration written as JSON imports the files it has
/// the runner load (<see cref="NpmTools.LoadsOf"/>); where the file stops reading as JSON, nothing of it is read and
/// the line it stops at is marked dynamic, with the reader's reason.
/// </summary>
public sealed class JsonExtractor : ICodeGraphExtractor
{
    /// <inheritdoc/>
    public string Language => "json";

    /// <inheritdoc/>
    public int Version => 10;

    /// <inheritdoc/>
    public CodeGraphClaims Claims { get; } = new([new(ConfigExtends.BabelLegacy)], [new(".json"), new(".jsonc"), new(".json5")]);

    /// <inheritdoc/>
    public bool Outlines => true;

    /// <inheritdoc/>
    public CodeGraphExtractorHelp Help { get; } = new(
        "JSON data files (.json, .jsonc, .json5 and Babel's .babelrc, comments and trailing commas allowed): each scalar key anywhere in the file, however deep, as a key node named by its path (an item by its place, [0]; a name that is empty or white space, holds a control character, a dot or a bracket quoted in brackets, [\"\"], Logging.LogLevel[\"Microsoft.AspNetCore\"]; the key named by its own name, Microsoft.AspNetCore) with its value as its summary, each member that holds others as a section over its lines inside the one that holds it, and each reference to another file as an import of it, whichever string or list of strings it is, its # pointer and its query left out and its percent-escapes read: a $ref, a $dynamicRef, a $schema, an $include, an extends (in a file ESLint's legacy configuration, stylelint or TypeScript reads - .eslintrc.json, .stylelintrc.json, tsconfig.base.json - at each place that tool reads one alone, the file's, and for ESLint each of its overrides' however deep, for stylelint each of its own overrides', as that tool finds it, a package by its name, a directory by its package.json and a name that begins with a # by what the imports of the nearest package.json over it give that name among it; in one Babel reads - .babelrc, .babelrc.json, babel.config.json - at each place Babel reads options alone, the file's, each env's, each of its overrides' and each of those's env's, as Babel finds it; in any other, wherever it stands, tried as written, then with .json), an externalValue, an operationRef, and a member of a discriminator's mapping - the file beside this one, a path looked for anywhere where a / begins it and it has an extension, and, where the file's own $id or the reference says an address, the file whose $id it is; and, of a runner's configuration written as JSON (jest.config.json, .mocharc.json, .mocharc.jsonc, cypress.json, vitest.workspace.json), each file the strings of its setupFiles, setupFilesAfterEnv, globalSetup, globalTeardown, require, file, supportFile, testEnvironment, environment, transform, moduleNameMapper, resolver, runner, testRunner, testSequencer and snapshotResolver name, however deep, and however deep in their lists and objects - each of those inside what another loads that one's alone, each value read once - from the root the object holding it gives as its runner reads one (jest.config.json's rootDir, of that configuration or project alone; vitest.workspace.json's root, the nearest of that object and those around it), or its directory where none is given, as package.json's sections' are read, an absolute path the machine's, the tree's file there; and, of a file Babel reads, at each place it reads options, each preset and plugin it names by a string - alone or first of a list - as Babel's standardizeName names it (foo babel-plugin-foo, @babel/foo @babel/plugin-foo, @scope/foo @scope/babel-plugin-foo, @scope @scope/babel-plugin, module:foo foo, a path as it is) and Node finds it from the file's directory, and its browserslistConfigFile, a path from there",
        [
            new CodeGraphLimit("json5", "what JSON5 writes that JSON does not - an unquoted name, a single-quoted string, a hexadecimal number - and any other text that is no JSON: where the reader stops, nothing in it is read, the line it stops at marked dynamic with the reader's reason") { Signs = [DataNodes.Stop] },
            ("external-refs", "a reference that is a pointer into this file, one of an address no file of the tree gives as its $id, and one an $id below the top of a file moves"),
            ("plain-strings", "a path any other member holds, but those a runner's configuration has it load - a file is one only to the code that reads it, whose own join of it is read there: no edge from this file"),
            ("manifests", "the named manifests - package.json, tsconfig.json, jsconfig.json, composer.json - which their own extractors read"),
            new CodeGraphLimit("runner-loads", "what a runner's configuration has the runner load in a file the reader stops in, or named from a root that is no string or one from the root of a disk: marked dynamic, and no test is chosen by it") { Signs = [NpmTools.RunnerLoad] },
        ]);

    /// <inheritdoc/>
    public IEnumerable<CodeToken>? TokensOf(CodeFileInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        return CodeTokens.Json(input.Text);
    }

    /// <inheritdoc/>
    public FileExtract Extract(CodeFileInput input)
    {
        ArgumentNullException.ThrowIfNull(input);

        var lines = input.Lines;
        var root = JsonOutline.LoadAny(input.Text, lenient: true, out var stop);
        var nodes = new DataNodes(Language, input.Path, lines.Count);
        var links = new FileLinks(input.Path, lines.Count);
        var references = new DataReferences(input.Path, links, root?[DataReferences.Id]?.NonEmpty);

        var runner = NpmTools.IsRunnerConfiguration(CodeGraphIds.FileName(input.Path));

        if (root is not null)
        {
            nodes.Walk(new Value(root));
            Refer(root, references);

            if (references.Reader != ExtendsReader.None)
            {
                references.Tooled(ConfigExtends.Named(references.Reader, root));
            }

            if (runner)
            {
                NpmTools.LoadsOf(new Value(root), CodeGraphIds.FileName(input.Path), links, nodes);
            }
        }

        if (stop is not null)
        {
            nodes.Stopped(stop.Line, stop.Detail is { } detail ? $"the file stops reading as JSON here ({detail}), and nothing of it is read" : stop.Why);

            // Nothing of a runner's configuration is read: what it has the runner load may be any file of its projects.
            if (runner)
            {
                nodes.Wide(stop.Line, "what the runner loads, in a file that stops reading as JSON", NpmTools.RunnerLoad);
            }
        }

        return new FileExtract([.. nodes.Nodes])
        {
            AddressRoots = references.Roots,
            Imports = links.Imports,
            Paths = links.Paths,
            Dynamic = nodes.Dynamic,
        };
    }

    /// <summary>
    /// Each reference anywhere in <paramref name="root"/>: each string at the place of one (<see cref="DataReferences.At"/>),
    /// its member's value or an item of the list that is, an <c>extends</c>'s only where no tool reads the file
    /// (<see cref="DataReferences.Extended"/>). Read in the order the file writes them, however deep, on a stack of its own.
    /// </summary>
    private static void Refer(JsonOutlineValue root, DataReferences references)
    {
        // Each value, then what it holds in turn before the value after it: the first written read first, so pushed last.
        // An item is of the member its list is the value of.
        var pending = new Stack<(string? Member, DataReferencePlace Place, JsonOutlineValue Value)>([(null, DataReferencePlace.Elsewhere, root)]);

        while (pending.TryPop(out var at))
        {
            if (at.Place == DataReferencePlace.Reference && at.Value.NonEmpty is { } written)
            {
                if (at.Member == DataReferences.Extends)
                {
                    references.Extended(written, at.Value.Line, ".json");
                }
                else
                {
                    references.Add(written, at.Value.Line);
                }
            }

            var held = at.Value.Properties?.Select(property => ((string?)property.Name, DataReferences.At(property.Name, at.Place), property.Value))
                ?? (at.Value.Items ?? []).Select(item => (at.Member, DataReferences.At(null, at.Place), item));

            foreach (var next in held.Reverse())
            {
                pending.Push(next);
            }
        }
    }

    /// <summary>A JSON value as a walk of its keys reads it (<see cref="IDataValue"/>).</summary>
    private sealed class Value(JsonOutlineValue value) : IDataValue
    {
        public bool Holds => value.Kind is JsonValueKind.Object or JsonValueKind.Array;

        public string? Text => value.Text;

        public string? String => value.Kind == JsonValueKind.String ? value.Text : null;

        public int End => Math.Max(value.Line, value.End);

        public IEnumerable<(DataPlace Place, int Line, IDataValue Value)> Members
            => value.Kind == JsonValueKind.Object
                ? value.Properties!.Select(property => (DataPlace.Named(property.Name), property.Line, (IDataValue)new Value(property.Value)))
                : (value.Items ?? []).Select((item, at) => (DataPlace.At(at), item.Line, (IDataValue)new Value(item)));
    }
}
