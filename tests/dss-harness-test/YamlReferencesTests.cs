using System.Globalization;
using DssHarness.Core.Codebase;
using DssHarness.Core.Codebase.Languages;

namespace DssHarness.Tests;

/// <summary>The files, the folders and the patterns a YAML file refers to: by a member any data file may hold, and by what its own format defines.</summary>
public sealed class YamlReferencesTests
{
    /// <summary>
    /// What refers to another file in JSON does in YAML, in a string or a list, as written or as an alias - an
    /// <c>extends</c> as it is, with no extension it leaves out - each reference once where it is written, and on that line;
    /// a path anywhere else names none. The address the first document gives as its own is its file's.
    /// </summary>
    [Fact]
    public void AMemberAnyDataFileMayHold_IsAReference_AsAnAliasOfItIs()
    {
        var extract = Read("api/openapi.yaml", """
            $schema: ../schemas/openapi.json
            shared: &shared ["common.yaml#/a", "other.yaml#/b"]
            one: &one
              $ref: 'item.yaml#/Item'
            paths:
              /orders:
                $ref: paths/orders.yaml
                again: *one
              extends: *shared
              more: { extends: *shared }
              base: { extends: base }
            discriminator:
              mapping:
                cat: pets/cat.yaml
            example:
              externalValue: /examples/one.txt
            readme: docs/readme.md
            files: [docs/readme.md]
            """);

        Assert.Equal(
            [
                ("../schemas/openapi.json", 1, false), ("item.yaml", 4, false), ("paths/orders.yaml", 7, false), ("common.yaml", 2, false), ("other.yaml", 2, false),
                ("base", 11, false), ("pets/cat.yaml", 14, false),
            ],
            Files(extract));
        Assert.Equal([new ExtractPath("examples/one.txt", 16)], extract.Paths);
        Assert.Empty(extract.AddressRoots);

        var addressed = Read("api/a.yaml", "$id: https://example.com/v1/a.yaml\n$ref: b.yaml\n---\n$id: https://example.com/v1/c.yaml\n");

        Assert.Equal([new ExtractAddressRoot("https://example.com/v1/a.yaml", "a.yaml") { Whole = true }], addressed.AddressRoots);
        // The reference beside the file, and - standing in for it - the same reference read from the file's own address, kept as
        // written (<see cref="CodeImportForms.RelativeAddress"/>): the linker reads it from the address the extract holds once.
        Assert.Equal([(CodeImportForms.Relative, "b.yaml", 2, false), (CodeImportForms.RelativeAddress, "b.yaml", 2, true)], addressed.Imports.Select(import => (import.Form, import.Target, import.Line, import.Fallback)));
    }

    /// <summary>The schema a file's first comments name is a reference on its comment's line, as editors read it; one after anything else is written is a comment alone.</summary>
    [Fact]
    public void ASchemaNamedInTheFirstComments_IsAReference()
    {
        Assert.Equal(
            [("../schema.json", 3, false)],
            Files(Read("a/b.yml", "# The shop's settings.\n\n#  yaml-language-server:  $schema=../schema.json and more\n---\na: 1\n# yaml-language-server: $schema=never.json\n")));
        Assert.Equal([("other.json", 2, false)], Files(Read("a/b.yml", "---\n# yaml-language-server: $schema=other.json\na: 1\n")));
        Assert.Equal([(CodeImportForms.Address, "https://example.com/a.json")], Read("a/b.yml", "# yaml-language-server: $schema=https://example.com/a.json\n").Imports.Select(import => (import.Form, import.Target)));
        Assert.Empty(Files(Read("a/b.yml", "a: 1 # yaml-language-server: $schema=never.json\n")));
        Assert.Empty(Files(Read("a/b.yml", "# yaml-language-server: schema=never.json\n# schema: $schema=never.json\n")));
    }

    /// <summary>
    /// A local tag whose first word is <c>include</c> or <c>import</c>, whatever its case and whatever follows the word,
    /// beside an anchor or alone, includes what it is written on - a file or a folder, a pattern's matches, or each item of
    /// a list - from its line. Another tag, what a mapping under one holds, and a text that only says one include none.
    /// </summary>
    [Fact]
    public void ALocalIncludeTag_IncludesWhatItIsWrittenOn()
    {
        var extract = Read("config/main.yaml", """
            automation: !include automations.yaml
            script: !include_dir_merge_list scripts/
            light: &lights !include 'lights/all.yaml'
            scene: !Include-Raw
              scenes.yaml
            list:
              - !import parts/one.yml
            both: !include [a.yml, b.yml]
            every: !include parts/*.yml
            mapped: !include { file: never.yml }
            secret: !secret never.yml
            imported: !importer never.yml
            text: "!include never.yml"
            """);

        Assert.Equal(
            [("automations.yaml", 1, false), ("lights/all.yaml", 3, false), ("scenes.yaml", 4, false), ("parts/one.yml", 7, false), ("a.yml", 8, false), ("b.yml", 8, false)],
            Files(extract));
        Assert.Equal(
            [
                ("automations.yaml", "**", 1), ("scripts", "**", 2), ("lights/all.yaml", "**", 3), ("scenes.yaml", "**", 4), ("parts/one.yml", "**", 7), ("a.yml", "**", 8),
                ("b.yml", "**", 8), ("parts", "*.yml", 9),
            ],
            Folders(extract));
    }

    /// <summary>An action's metadata names its scripts or its Dockerfile beside it, never a registry's image, and the local actions its steps use from the tree's root; the same keys in a file of another name name none.</summary>
    [Fact]
    public void AnAction_NamesItsScripts_ItsDockerfile_AndItsStepsLocalActions()
    {
        const string Node = "runs:\n  using: node20\n  main: dist/index.js\n  pre: ./setup.js\n  post: cleanup.js\n";

        Assert.Equal([("dist/index.js", 3, false), ("setup.js", 4, false), ("cleanup.js", 5, false)], Files(Read("tools/deploy/action.yml", Node)));
        Assert.Equal(3, Files(Read("tools/deploy/action.yaml", Node)).Count());
        Assert.Empty(Files(Read("tools/deploy/other.yml", Node)));
        Assert.Equal([("Dockerfile", 2, false)], Files(Read("action.yml", "runs:\n  image: Dockerfile\n")));
        Assert.Empty(Files(Read("action.yml", "runs:\n  image: docker://alpine:3.20\n")));
        Assert.Equal(
            [("../../tools/other/action.yml", 3, false), ("../../tools/other/action.yaml", 3, true)],
            Files(Read("tools/deploy/action.yml", "runs:\n  steps:\n    - uses: ./tools/other\n    - uses: actions/checkout@v4\n    - run: ./never.sh\n")));
    }

    /// <summary>
    /// A kustomization names each thing it takes in - a file, or the kustomization of the folder it is - what its patches
    /// and its replacements are read from, its generators' files, each past its key, and its charts' values; another
    /// host's, an inline patch, a literal and an image name none, nor do those keys in a file of another name.
    /// </summary>
    [Fact]
    public void AKustomization_NamesWhatItTakesIn_AndWhatItIsMadeFrom()
    {
        const string Text = """
            resources:
              - ../base
              - deployment.yaml
              - https://example.com/crd.yaml
            components: [../parts/]
            patches:
              - path: patch.yaml
                target: { kind: Deployment }
              - patch: |-
                  - op: replace
            patchesStrategicMerge: [strategic.yaml]
            replacements:
              - path: replacement.yaml
            openapi:
              path: schema.json
            configMapGenerator:
              - name: settings
                files: [app.properties, key=config/other.properties]
                envs: [first.env]
                literals: [a=never.env]
            secretGenerator:
              - env: second.env
            helmCharts:
              - name: chart
                valuesFile: values.yaml
                additionalValuesFiles: [more.yaml]
            images:
              - name: never.yaml
            """;

        static IEnumerable<(string, int, bool)> Taken(string name, int line)
            => [(name, line, false), ($"{name}/kustomization.yaml", line, true), ($"{name}/kustomization.yml", line, true), ($"{name}/Kustomization", line, true)];

        Assert.Equal(
            [
                .. Taken("../base", 2),
                .. Taken("deployment.yaml", 3),
                .. Taken("../parts", 5),
                ("patch.yaml", 7, false),
                .. Taken("strategic.yaml", 11),
                ("replacement.yaml", 13, false),
                ("schema.json", 15, false),
                ("app.properties", 18, false),
                ("config/other.properties", 18, false),
                ("first.env", 19, false),
                ("second.env", 22, false),
                ("values.yaml", 25, false),
                ("more.yaml", 26, false),
            ],
            Files(Read("k8s/overlay/kustomization.yaml", Text)));
        Assert.Equal(Files(Read("k8s/overlay/kustomization.yaml", Text)), Files(Read("k8s/overlay/kustomization.yml", Text)));
        Assert.Empty(Files(Read("k8s/overlay/other.yaml", Text)));
        Assert.Empty(Folders(Read("k8s/overlay/kustomization.yaml", Text)));
    }

    /// <summary>A chart's dependency on a chart of the tree is every file of that chart's folder; one of a repository, or of the machine, is none, nor is one in a file of another name.</summary>
    [Fact]
    public void AChartsDependencyByAPath_IsEveryFileOfItsFolder()
    {
        const string Text = "dependencies:\n  - name: common\n    repository: file://../common\n  - repository: https://example.com/charts\n  - repository: file:///srv/charts\n";

        Assert.Equal([("../common", "**", 3)], Folders(Read("charts/shop/Chart.yaml", Text)));
        Assert.Equal([("../common", "**", 3)], Folders(Read("charts/shop/requirements.yaml", Text)));
        Assert.Empty(Folders(Read("charts/shop/values.yaml", Text)));
        Assert.Empty(Files(Read("charts/shop/Chart.yaml", Text)));
    }

    /// <summary>
    /// GitLab's <c>include</c> and a job's downstream pipeline name their <c>local</c> files, and a file's own plain
    /// string, from the tree's root, a pattern among them; another project's and another host's none. In a file of another
    /// name, a string that holds a wildcard or begins with a separator is GitLab's all the same, as Compose reads neither of
    /// the tree; any other is beside the file, else from the tree's root, and a folder's none.
    /// </summary>
    [Fact]
    public void GitLabsIncludes_AreNamedFromTheTreesRoot()
    {
        var extract = Read("ci/shop.gitlab-ci.yml", """
            include:
              - local: /templates/build.yml
              - local: 'templates/*.yml'
              - ci/test.yml
              - https://example.com/far.yml
              - project: group/project
                file: /never.yml
            deploy:
              trigger:
                include: deploy/pipeline.yml
            other:
              trigger:
                include:
                  - local: other/pipeline.yml
            """);

        Assert.Equal([("../templates/build.yml", 2, false), ("../ci/test.yml", 4, false), ("../deploy/pipeline.yml", 10, false), ("../other/pipeline.yml", 14, false)], Files(extract));
        Assert.Equal([("../templates", "*.yml", 3)], Folders(extract));
        Assert.Equal([("ci/test.yml", 1, false)], Files(Read(".gitlab-ci.yaml", "include: /ci/test.yml\n")));
        Assert.Equal([("parts/a.yml", 1, false), ("../parts/a.yml", 1, true)], Files(Read("ci/other.yml", "include: parts/a.yml\n")));
        Assert.Empty(Files(Read("ci/other.yml", "in:\n  include: never.yml\n")));

        var main = Read("ci/main.yml", "include:\n  - 'templates/*.yml'\n  - /ci/a.yml\n  - parts/a.yml\n  - never/\n  - 'parts/b?.yml'\n");

        Assert.Equal([("../ci/a.yml", 3, false), ("parts/a.yml", 4, false), ("../parts/a.yml", 4, true)], Files(main));
        Assert.Equal([("../templates", "*.yml", 2), ("../parts", "b?.yml", 6)], Folders(main));
    }

    /// <summary>
    /// A text only what reads the file can fill in - with a template's value, or a variable's - names nothing, nor does one
    /// that holds a control character, a mark of the reader's own among them, so none is ever looked for where its first
    /// name is not known. A <c>$</c> alone is part of a name.
    /// </summary>
    [Fact]
    public void ATextOnlyItsReaderFillsIn_OrWithAControlCharacter_NamesNothing()
    {
        var extract = Read("site/play.yml", """
            a: !include "{{ never }}/**"
            b: !include "never/{{ never }}/*.yml"
            c: !include "${NEVER}/never.yml"
            d: !include "$(never)/never.yml"
            e: !include "never-$[ never ].yml"
            f: !include "\x01/never/*.yml"
            g: !include "\x02/never.yml"
            h: !include "never\tnever.yml"
            i: !include "never.yml\n"
            j: !include "$a.yml"
            """);

        Assert.Equal([("$a.yml", 10, false)], Files(extract));
        Assert.Equal([("$a.yml", "**", 10)], Folders(extract));
    }

    /// <summary>
    /// A text is read once for each thing it may mean, where it is written, however many aliases it has: a long one that
    /// thousands of references, services, steps or lists alias is as many files and folders as it names by itself, on its
    /// own line, in work linear in the aliases (<see cref="LinearWork.Holds"/>, each a step), never by a clock.
    /// </summary>
    [Theory]
    [InlineData("a.yml", "NAME.yml", "all:\n", "  - $ref: *x\n", "", "NAME.yml")]
    [InlineData("a.yml", "NAME.yml", "extends: [", "*x, ", "]\n", "NAME.yml")]
    [InlineData("a.yml", "NAME.yml", "all: !include [", "*x, ", "]\n", "NAME.yml", "NAME.yml/**")]
    [InlineData("a.yml", "NAME.yml", "steps:\n", "  - template: *x\n", "", "NAME.yml")]
    [InlineData("a.yml", "NAME.yml", "tasks:\n", "  - import_tasks: *x\n", "", "NAME.yml")]
    [InlineData("a.yml", "NAME.yml", "vars_files: [", "[*x], ", "]\n", "NAME.yml")]
    [InlineData("a.yml", "NAME.yml", "imports:\n", "  - resource: *x\n", "", "NAME.yml", "NAME.yml/**")]
    [InlineData("ci/a.yml", "NAME.yml", "include:\n", "  - *x\n", "", "NAME.yml", "or ../NAME.yml")]
    [InlineData("ci/a.yml", "NAME.yml", "include:\n", "  - local: *x\n", "", "../NAME.yml")]
    [InlineData("a.yml", "NAME.yml", "include:\n", "  - { path: *x, env_file: [*x, { path: *x }] }\n", "", "NAME.yml")]
    [InlineData("a.yml", "NAME.yml", "secrets:\n", "  s{0}: { file: *x }\n", "", "NAME.yml")]
    [InlineData("a.yml", "NAME.yml", "services:\n", "  s{0}: { env_file: *x, label_file: [*x], extends: { file: *x } }\n", "", "NAME.yml")]
    [InlineData("a.yml", "NAME", "services:\n", "  s{0}: { build: *x }\n", "", "NAME/Dockerfile", "NAME/**")]
    [InlineData("a.yml", "NAME", "services:\n", "  s{0}: { build: { context: *x } }\n", "", "NAME/Dockerfile", "NAME/**")]
    [InlineData("a.yml", "NAME", "services:\n", "  s{0}: { build: { context: *x, dockerfile: *x } }\n", "", "NAME/NAME", "NAME/**")]
    [InlineData("a.yml", "./NAME:/data", "services:\n", "  s{0}: { volumes: [*x] }\n", "", "NAME", "NAME/**")]
    [InlineData("a.yml", "./NAME", "services:\n", "  s{0}: { volumes: [{ type: bind, source: *x }] }\n", "", "NAME", "NAME/**")]
    [InlineData("kustomization.yml", "NAME", "resources:\n", "  - *x\n", "", "NAME", "or NAME/kustomization.yaml", "or NAME/kustomization.yml", "or NAME/Kustomization")]
    [InlineData("kustomization.yml", "NAME.yml", "patches:\n", "  - path: *x\n", "", "NAME.yml")]
    [InlineData("kustomization.yml", "key=NAME.env", "configMapGenerator:\n", "  - files: [*x]\n", "", "NAME.env")]
    [InlineData("kustomization.yml", "NAME.env", "secretGenerator:\n", "  - envs: [*x]\n", "", "NAME.env")]
    [InlineData("kustomization.yml", "NAME.yml", "helmCharts:\n", "  - valuesFile: *x\n", "", "NAME.yml")]
    [InlineData("charts/Chart.yaml", "file://../NAME", "dependencies:\n", "  - repository: *x\n", "", "../NAME/**")]
    [InlineData("action.yml", "./NAME", "runs:\n  steps:\n", "    - uses: *x\n", "", "NAME/action.yml", "or NAME/action.yaml")]
    [InlineData(".github/workflows/a.yml", "./NAME", "jobs:\n  j:\n    steps:\n", "      - uses: *x\n", "", "../../NAME/action.yml", "or ../../NAME/action.yaml")]
    [InlineData(".github/workflows/a.yml", "./NAME.yml", "jobs:\n", "  j{0}: { uses: *x }\n", "", "../../NAME.yml")]
    public void ATextIsReadOnceForEachThingItMeans_HoweverManyAliasesItHas(string path, string written, string before, string each, string after, params string[] named)
    {
        const int Aliases = 5_000;
        var name = new string('n', 20_000);

        static string Text(int aliases, string written, string before, string each, string after)
            => $"x: &x {written}\n{before}"
                + string.Concat(Enumerable.Range(0, aliases).Select(at => each.Replace("{0}", at.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal))) + after;

        // A flow list is one line, digested by the piece, a step for each past the first: at half a piece's characters of aliases, of four characters or six each, every size is as many whole pieces more.
        LinearWork.Holds(aliases => () => Read(path, Text(aliases, written, before, each, after)), LineDigests.Piece / 2, $"{path}: {before.Trim()}");

        var extract = Read(path, Text(Aliases, written.Replace("NAME", name, StringComparison.Ordinal), before, each, after));

        Assert.Equal(
            named,
            Files(extract).Select(file => $"{(file.Item3 ? "or " : string.Empty)}{file.Item1}")
                .Concat(Folders(extract).Select(folder => $"{folder.Item1}/{folder.Item2}"))
                .Select(said => said.Replace(name, "NAME", StringComparison.Ordinal)));
        Assert.All(extract.Imports, import => Assert.Equal(1, import.Line));
        Assert.All(extract.Paths ?? [], folder => Assert.Equal(1, folder.Line));
    }

    /// <summary>
    /// A wide list many aliases name, and a wide mapping many merge, are each looked through once for each thing they may
    /// mean, however many reach them: in work linear in the width, each node, member and item a counted step
    /// (<see cref="LinearWork.Holds"/>), never by a clock. The list names a file beside its own, never the file that holds it:
    /// a file's own name refers to nothing else (<see cref="FileLinks"/>); named again and again on its line, it is kept once.
    /// </summary>
    [Fact]
    public void AWideListManyAliasesName_AndAWideMappingManyMerge_AreEachLookedThroughOnce()
    {
        const int Wide = 5_000;

        static string Listed(int wide) => $"x: &x [{string.Join(", ", Enumerable.Repeat("a.yml", wide))}]\nall:\n" + string.Concat(Enumerable.Repeat("  - extends: *x\n", wide));

        static string Merged(int wide)
            => "x: &x\n" + string.Concat(Enumerable.Range(0, wide).Select(at => $"  k{at}: {at}\n")) + $"  env_file: a.env\nservices:\n"
                + string.Concat(Enumerable.Range(0, wide).Select(at => $"  s{at}: {{ <<: *x }}\n"));

        LinearWork.Holds(wide => () => Read("all.yml", Listed(wide)), 1_000, "the wide list");
        LinearWork.Holds(wide => () => Read("compose.yml", Merged(wide)), 1_000, "the wide mapping merged");

        var listed = Read("all.yml", Listed(Wide));

        Assert.Equal([("a.yml", 1, false)], Files(listed));

        var merged = Read("compose.yml", Merged(Wide));

        Assert.Equal([("a.env", Wide + 2, false)], Files(merged));
    }

    /// <summary>
    /// A service's Dockerfile is named under its context, by its own name: two services that share one of the two and differ
    /// in the other are built by two files, and two that share both by one. The context's names are one text whatever services
    /// name a Dockerfile under them (<see cref="ExtractImport.Under"/>), and the linker finds each file in the tree's place of
    /// the folder. A context anchored where a service first writes it is written in the block style, where the reader reads
    /// an anchored scalar (<see cref="YamlExtractorTests.AnAnchoredScalarAsAValueOfAFlowMapping_BeforeAnotherEntry_StopsTheReading"/>).
    /// </summary>
    [Fact]
    public void ADockerfile_IsReadOnceForEachContextAndNameOfIt()
    {
        const string Compose = """
            web: &web web
            one: &one one
            services:
              a: { build: { context: *web, dockerfile: *one } }
              b: { build: { context: *web, dockerfile: *one } }
              c:
                build:
                  context: &api api
                  dockerfile: *one
              d: { build: { context: *web, dockerfile: two } }
              e: { build: *api }
            """;
        var dockerfiles = Read("compose.yaml", Compose).Imports.ToList();

        Assert.Equal(
            [("one", 2, false, "web"), ("one", 2, false, "api"), ("two", 10, false, "web"), ("Dockerfile", 8, false, "api")],
            dockerfiles.Select(import => (import.Target, import.Line, import.Fallback, import.Under)));
        Assert.Same(dockerfiles[0].Under, dockerfiles[2].Under);

        // Each is the file under its context's place in the tree.
        Assert.Equal(
            [("file:compose.yaml", "file:api/one", 2), ("file:compose.yaml", "file:web/one", 2), ("file:compose.yaml", "file:api/Dockerfile", 8), ("file:compose.yaml", "file:web/two", 10)],
            CodeGraphLinker.Link(
            [
                new("compose.yaml", "yaml", Read("compose.yaml", Compose)),
                .. new[] { "web/one", "api/one", "web/two", "api/Dockerfile" }.Select(path => new CodeGraphFile(path, "dockerfile", Read(path, ""))),
            ], TreeRoots.Any).Edges.Where(edge => edge.Kind == CodeEdgeKinds.Imports).OrderBy(edge => edge.Line).Select(edge => (edge.From, edge.To, edge.Line)));
    }

    /// <summary>
    /// A Compose file names the files it includes, with their variables', and of each service the file it extends, its
    /// variables' and labels' files, the folder it is built from - but the file's own - with the Dockerfile there or the one
    /// it says, unless it writes one in place, and what it mounts by a path that begins with a dot; and the file of each
    /// config and secret. A volume's name and the machine's path name none.
    /// </summary>
    [Fact]
    public void AComposeFile_NamesWhatItsServicesAreMadeOf()
    {
        var extract = Read("deploy/compose.yaml", """
            include:
              - path: [one.yaml, two.yaml]
                env_file: shared.env
            services:
              web:
                extends: { file: base.yaml, service: web }
                env_file: [web.env, { path: more.env, required: false }]
                label_file: web.labels
                build:
                  context: ../web
                  dockerfile: docker/Dockerfile.dev
                volumes:
                  - ./config:/etc/web:ro
                  - data:/var/lib/web
                  - /etc/hosts:/etc/hosts
                  - { type: bind, source: ../certs, target: /certs }
                  - { type: volume, source: data, target: /data }
                  - ./lonely
              api:
                build: ../api
              db:
                build:
                  dockerfile_inline: FROM postgres
              cache:
                build:
                  context: .
              far:
                build: https://example.com/never.git
            configs:
              nginx: { file: ./nginx.conf }
            secrets:
              token: { file: token.txt }
              other: { environment: never.txt }
            """);

        Assert.Equal(
            [
                ("one.yaml", 2, false), ("two.yaml", 2, false), ("shared.env", 3, false), ("base.yaml", 6, false), ("web.env", 7, false), ("more.env", 7, false),
                ("web.labels", 8, false), ("../web/docker/Dockerfile.dev", 11, false), ("config", 13, false), ("../certs", 16, false), ("../api/Dockerfile", 20, false),
                ("Dockerfile", 26, false), ("nginx.conf", 30, false), ("token.txt", 32, false),
            ],
            Files(extract));
        Assert.Equal([("../web", "**", 10), ("config", "**", 13), ("../certs", "**", 16), ("../api", "**", 20)], Folders(extract));

        // Each Dockerfile is named under its context, by the context's names beside the file.
        Assert.Equal([("../web", 11), ("../api", 20), (".", 26)], extract.Imports.Where(import => import.Under is not null).Select(import => (import.Under, import.Line)));

        // A context that is the directory above, by itself, is a climb: the Dockerfile is named under it, which names no folder.
        Assert.Equal(
            [("Dockerfile", 3, false, "..")],
            Read("deploy/compose.yaml", "services:\n  parent:\n    build: ..\n").Imports.Select(import => (import.Target, import.Line, import.Fallback, import.Under)));

        // What services merge is read once, where it is written, and what one writes itself beside it.
        Assert.Equal(
            [("base.env", 2, false), ("own.env", 5, false)],
            Files(Read("compose.yaml", "x-base: &base\n  env_file: base.env\nservices:\n  a: { <<: *base }\n  b: { <<: *base, env_file: own.env }\n")));
    }

    /// <summary>
    /// An Azure pipeline's <c>template</c> names a YAML file beside it, or from the tree's root after a separator, of this
    /// repository alone; Ansible's imports, includes and variables' files are beside their file, under their short names or
    /// their whole ones; and Symfony's imports name a file, a folder or a pattern's matches.
    /// </summary>
    [Fact]
    public void AzuresTemplates_AnsiblesIncludes_AndSymfonysImports_NameTheirFiles()
    {
        Assert.Equal(
            [("templates/base.yml", 2, false), ("../shared/steps.yaml", 4, false), ("own.yml", 5, false)],
            Files(Read("pipelines/azure.yml", "extends:\n  template: templates/base.yml\nsteps:\n- template: /shared/steps.yaml\n- template: own.yml@self\n- template: never.yml@other\n- template: never.html\n")));
        Assert.Equal(
            [
                ("common.yml", 1, false), ("vars/main.yml", 4, false), ("vars/first.yml", 5, false), ("vars/second.yml", 5, false), ("tasks/one.yml", 7, false),
                ("tasks/two.yml", 8, false), ("tasks/three.yml", 9, false),
            ],
            Files(Read("site/play.yml", """
                - import_playbook: common.yml
                - hosts: all
                  vars_files:
                    - vars/main.yml
                    - [vars/first.yml, vars/second.yml]
                  tasks:
                    - include_tasks: tasks/one.yml
                    - ansible.builtin.import_tasks: tasks/two.yml
                    - ansible.builtin.include_tasks: { file: tasks/three.yml, apply: { tags: never.yml } }
                    - include_vars: never.yml
                    - include_tasks: /srv/never.yml
                """)));

        var symfony = Read("config/services.yaml", "imports:\n  - { resource: parts/a.yaml }\n  - { resource: 'parts/*.yaml' }\n  - resource: legacy/\n  - resource: /etc/never.yaml\n");

        Assert.Equal([("parts/a.yaml", 2, false)], Files(symfony));
        Assert.Equal([("parts/a.yaml", "**", 2), ("parts", "*.yaml", 3), ("legacy", "**", 4)], Folders(symfony));
    }

    /// <summary>
    /// What a mapping merges is looked in once for each name, however many merge it: a workflow's steps that all merge one
    /// wide mapping are read in work linear in the width, each node, member and item a counted step
    /// (<see cref="LinearWork.Holds"/>), never by a clock - as a file that stops inside a mapping, its last key with no
    /// value, keeps what it read before.
    /// </summary>
    [Fact]
    public void AWideMappingMergedByEveryStep_IsLookedInOnce()
    {
        const int Wide = 8_000;

        static string Workflow(int wide)
            => "base: &base\n" + string.Concat(Enumerable.Range(0, wide).Select(at => $"  k{at}: {at}\n"))
                + "  uses: ./actions/last\njobs:\n  build:\n    steps:\n" + string.Concat(Enumerable.Repeat("      - <<: *base\n", wide));

        LinearWork.Holds(wide => () => Read(".github/workflows/wide.yml", Workflow(wide)), 1_000, "a mapping merged by every step");

        var extract = Read(".github/workflows/wide.yml", Workflow(Wide));

        Assert.Equal([("../../actions/last/action.yml", Wide + 2, false), ("../../actions/last/action.yaml", Wide + 2, true)], Files(extract));
        Assert.Equal((Wide + 2) + 3 + Wide, extract.Nodes.Count);

        Assert.Equal([("a.yml", 1, false)], Files(Read("stops.yml", "$ref: a.yml\nextends: !<> b.yml\n")));
    }

    /// <summary>
    /// A run of imports a file names again - an import and the fallbacks after it, each alike - is kept once, where it stands
    /// first, the last run as any other; one that differs in any of them is its own, so a fallback never stands in for
    /// another run's import.
    /// </summary>
    [Fact]
    public void ARunOfImportsNamedAgain_IsKeptOnce()
    {
        var links = new FileLinks("a.yml", 9);
        links.File(1, "x.js", "x.ts");
        links.File(2, "y.js");
        links.File(1, "x.js", "x.ts");
        links.File(1, "x.js", "x.mjs");
        links.File(2, "y.js");
        links.File(1, "x.js", "x.ts");

        Assert.Equal(
            [("x.js", 1, false), ("x.ts", 1, true), ("y.js", 2, false), ("x.js", 1, false), ("x.mjs", 1, true)],
            links.Imports.Select(import => (import.Target, import.Line, import.Fallback)));

        // A folder or a pattern named again is kept once too.
        links.Folder("lib", 3);
        links.Pattern("*.js", 4);
        links.Folder("lib", 3);
        links.Pattern("*.js", 4);
        links.Folder("lib", 5);

        Assert.Equal([3, 4, 5], links.Paths!.Select(path => path.Line));
    }

    /// <summary>What <paramref name="text"/> is read as, a file at <paramref name="path"/>: a sound extract.</summary>
    private static FileExtract Read(string path, string text)
    {
        var input = new CodeFileInput(path, text);
        var extract = new YamlExtractor().Extract(input);

        Assert.Null(extract.WithDigests(input.Text).Problem("yaml", input.Lines.Count));
        return extract;
    }

    /// <summary>The files an extract names, each with its line and whether it stands in for the one before it.</summary>
    /// <summary>The files an extract names, each with its line - a Dockerfile named under its context (<see cref="ExtractImport.Under"/>) by the path it is.</summary>
    private static IEnumerable<(string, int, bool)> Files(FileExtract extract) => extract.Imports.Select(import => (import.Under is { } under && under != "." ? $"{under}/{import.Target}" : import.Target, import.Line, import.Fallback));

    /// <summary>The folders beside its file an extract names, each with what of it is read and its line.</summary>
    private static IEnumerable<(string, string?, int)> Folders(FileExtract extract)
    {
        Assert.All(extract.Paths ?? [], path => Assert.True(path.Beside));
        return (extract.Paths ?? []).Select(path => (path.Names, path.Within, path.Line));
    }
}
