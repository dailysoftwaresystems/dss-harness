using DssHarness.Core.Codebase;
using DssHarness.Core.Codebase.Languages;
using DssHarness.Core.Yaml;

namespace DssHarness.Tests;

/// <summary>A YAML data file, held to the contract's kit, and the rules of its own the kit does not name.</summary>
public sealed class YamlExtractorTests : CodeGraphExtractorContractTests<YamlExtractor>
{
    private const string Values = """
        base: &base
          level: info
          retries: 3
        service:
          <<: *base
          name: billing
        targets:
          x64:
            callingConvention: cdecl
        steps:
          - run: dotnet build
            name: build
          - run: dotnet test
        """;

    private const string Workflow = """
        name: ci
        on:
          push:
            branches: [ main ]
        jobs:
          build:
            runs-on: ubuntu-latest
            steps:
              - uses: actions/checkout@v4
              - name: deploy
                uses: ./.github/actions/deploy
                with:
                  target: production
        """;

    private const string Action = """
        name: deploy
        runs:
          using: node20
        """;

    private const string Compose = """
        services:
          web:
            extends: { file: base.yaml, service: web }
            volumes:
              - ./conf.d:/etc/conf.d
        """;

    /// <inheritdoc/>
    public override IReadOnlyList<CodeGraphFixture> Fixtures { get; } =
    [
        new("values.yml", Values)
        {
            Nodes =
            [
                new("yaml:values.yml#base.level", CodeNodeKinds.Member, (2, 2)),
                new("yaml:values.yml#service.name", CodeNodeKinds.Member, (6, 6)),
                new("yaml:values.yml#targets.x64.callingConvention", CodeNodeKinds.Member, (9, 9)),
                new("yaml:values.yml#steps[0].name", CodeNodeKinds.Member, (12, 12)),
            ],
        },
        new(".github/workflows/ci.yaml", Workflow)
        {
            Nodes =
            [
                new("yaml:.github/workflows/ci.yaml#jobs.build", CodeNodeKinds.Section, (6, 13)),
            ],
            Edges =
            [
                new("file:.github/workflows/ci.yaml", "file:.github/actions/deploy/action.yml", CodeEdgeKinds.Imports, 11, CodeConfidences.Exact),
            ],
        },
        new(".github/actions/deploy/action.yml", Action),
        new(".github/workflows/anchored.yml", Anchored)
        {
            Nodes =
            [
                new("yaml:.github/workflows/anchored.yml#jobs.build.steps[0]", CodeNodeKinds.Section, (6, 7)),
                new("yaml:.github/workflows/anchored.yml#jobs.test", CodeNodeKinds.Section, (9, 13)),
                new("yaml:.github/workflows/anchored.yml#jobs.test.steps[0]", CodeNodeKinds.Member, (12, 12)),
                new("yaml:.github/workflows/anchored.yml#jobs.copy", CodeNodeKinds.Member, (16, 16)),
                new("yaml:.github/workflows/anchored.yml#description", CodeNodeKinds.Member, (17, 17)),
            ],
            Edges =
            [
                new("yaml:.github/workflows/anchored.yml#jobs.test.steps[0]", "yaml:.github/workflows/anchored.yml#jobs.build.steps[0]", CodeEdgeKinds.Uses, 12, CodeConfidences.Exact),
                new("yaml:.github/workflows/anchored.yml#jobs.copy", "yaml:.github/workflows/anchored.yml#jobs.again", CodeEdgeKinds.Uses, 16, CodeConfidences.Exact),
            ],
        },
        new("deploy/ingress.yml", Ingress)
        {
            Nodes =
            [
                new("yaml:deploy/ingress.yml#metadata.annotations[\"nginx.ingress.kubernetes.io/rewrite-target\"]", CodeNodeKinds.Member, (3, 3)),
                new("yaml:deploy/ingress.yml#[\".defaults\"]", CodeNodeKinds.Section, (5, 6)),
                new("yaml:deploy/ingress.yml#environment[\"Logging__LogLevel__Microsoft.AspNetCore\"]", CodeNodeKinds.Member, (10, 10)),
                new("yaml:deploy/ingress.yml#ratios[\"1.5\"]", CodeNodeKinds.Member, (12, 12)),
            ],
            Edges =
            [
                new("yaml:deploy/ingress.yml#job", "yaml:deploy/ingress.yml#[\".defaults\"]", CodeEdgeKinds.Uses, 8, CodeConfidences.Exact),
            ],
        },
        new("deploy/compose.yaml", Compose)
        {
            Edges =
            [
                new("file:deploy/compose.yaml", "file:deploy/base.yaml", CodeEdgeKinds.Imports, 3, CodeConfidences.Exact),
                new("file:deploy/compose.yaml", "files:deploy/conf.d/**", CodeEdgeKinds.Reads, 5, CodeConfidences.Exact),
            ],
        },
        new("deploy/base.yaml", "services:\n  web:\n    image: nginx\n"),
        new("deploy/conf.d/site.yml", "host: shop\n"),

        // A runner's configuration the reader stops in, so a change of what it says of such a stop is a change of its stored
        // extract.
        new("api/.mocharc.yml", "require:\n  - ./test/setup.js\nfile: [./test/first.js\n"),

        // The configurations of no extension their tools read as YAML, which the reader claims by their names.
        new("app/.eslintrc", "{\n  // shared\n  \"root\": true\n}\n")
        {
            Nodes = [new("yaml:app/.eslintrc#root", CodeNodeKinds.Member, (3, 3))],
        },
        new(".stylelintrc", "rules:\n  indentation: 2\n")
        {
            Nodes = [new("yaml:.stylelintrc#rules.indentation", CodeNodeKinds.Member, (2, 2))],
        },
        new("web/.config/stylelintrc", "rules:\n  indentation: 2\n")
        {
            Nodes = [new("yaml:web/.config/stylelintrc#rules.indentation", CodeNodeKinds.Member, (2, 2))],
        },
    ];

    /// <summary>A deployment file whose keys are written by whatever scalar names them - a dotted annotation, a hidden job, an environment variable, a float.</summary>
    private const string Ingress = """
        metadata:
          annotations:
            nginx.ingress.kubernetes.io/rewrite-target: /
            app: billing
        .defaults: &defaults
          image: dotnet
        job:
          <<: *defaults
        environment:
          Logging__LogLevel__Microsoft.AspNetCore: Warning
        ratios:
          1.5: half
        """;

    /// <summary>
    /// A workflow whose steps and jobs alias others - a step of one job named again in another, a job copied whole - each
    /// alias a key and a uses edge to what its anchor names, and a key whose plain value is written on the line after it.
    /// </summary>
    private const string Anchored = """
        on: push
        jobs:
          build:
            runs-on: ubuntu-latest
            steps:
              - &checkout
                uses: actions/checkout@v4
              - run: make
          test:
            runs-on: ubuntu-latest
            steps:
              - *checkout
              - run: make test
          again: &again
            runs-on: ubuntu-latest
          copy: *again
        description:
          the text on the next line
        """;

    /// <summary>
    /// Each scalar key anywhere in the file is a key node named by its path with its value as its summary, and each member
    /// that holds others a section inside the one that holds it; an alias is a key whose value is the alias and a merge key
    /// no key at all, each a reference to the node it repeats, never read again where it is written; and a sequence item's
    /// path holds its place.
    /// </summary>
    [Fact]
    public void EachKeyIsANodeNamedByItsPath_AndWhatAnAnchorNamesIsReadOnce()
    {
        var extract = Read("values.yml", Values);

        Assert.Equal(
            [
                ("yaml:values.yml#base", CodeNodeKinds.Section, 1, 3, null, null),
                ("yaml:values.yml#base.level", CodeNodeKinds.Member, 2, 2, "info", "yaml:values.yml#base"),
                ("yaml:values.yml#base.retries", CodeNodeKinds.Member, 3, 3, "3", "yaml:values.yml#base"),
                ("yaml:values.yml#service", CodeNodeKinds.Section, 4, 6, null, null),
                ("yaml:values.yml#service.name", CodeNodeKinds.Member, 6, 6, "billing", "yaml:values.yml#service"),
                ("yaml:values.yml#targets", CodeNodeKinds.Section, 7, 9, null, null),
                ("yaml:values.yml#targets.x64", CodeNodeKinds.Section, 8, 9, null, "yaml:values.yml#targets"),
                ("yaml:values.yml#targets.x64.callingConvention", CodeNodeKinds.Member, 9, 9, "cdecl", "yaml:values.yml#targets.x64"),
                ("yaml:values.yml#steps", CodeNodeKinds.Section, 10, 13, null, null),
                ("yaml:values.yml#steps[0]", CodeNodeKinds.Section, 11, 12, null, "yaml:values.yml#steps"),
                ("yaml:values.yml#steps[0].run", CodeNodeKinds.Member, 11, 11, "dotnet build", "yaml:values.yml#steps[0]"),
                ("yaml:values.yml#steps[0].name", CodeNodeKinds.Member, 12, 12, "build", "yaml:values.yml#steps[0]"),
                ("yaml:values.yml#steps[1]", CodeNodeKinds.Section, 13, 13, null, "yaml:values.yml#steps"),
                ("yaml:values.yml#steps[1].run", CodeNodeKinds.Member, 13, 13, "dotnet test", "yaml:values.yml#steps[1]"),
            ],
            extract.Nodes.Select(node => (node.Id, node.Kind, node.Start, node.End, node.Summary, node.Parent)));
        Assert.Equal([("yaml:values.yml#service", "base", 5, "yaml:values.yml#base")], References(extract));
        Assert.Empty(extract.Dynamic);
    }

    /// <summary>
    /// A GitHub Actions workflow's jobs are sections over their lines and its steps sections inside them, named by the
    /// name a step gives itself, else by its place; a <c>uses:</c> naming a local action is an import of its
    /// <c>action.yml</c>, and one naming a marketplace action is not.
    /// </summary>
    [Fact]
    public void AWorkflowsJobsAndStepsAreSections_AndALocalActionIsAnImportOfItsActionYml()
    {
        var extract = Read(".github/workflows/ci.yaml", Workflow);
        var job = Assert.Single(extract.Nodes, node => node.Id == "yaml:.github/workflows/ci.yaml#jobs.build");
        var steps = Assert.Single(extract.Nodes, node => node.Id == $"{job.Id}.steps");

        Assert.Equal(
            [("step 1", 9, 9, steps.Id.Whole()), ("deploy", 10, 13, steps.Id.Whole())],
            extract.Nodes.Where(node => node.Parent == steps.Id).Select(node => (node.Name, node.Start, node.End, node.Parent?.Whole())));
        Assert.Equal((6, 13, "yaml:.github/workflows/ci.yaml#jobs"), (job.Start, job.End, job.Parent?.Whole()));
        Assert.Equal([("../../.github/actions/deploy/action.yml", 11, false), ("../../.github/actions/deploy/action.yaml", 11, true)],
            extract.Imports.Select(import => (import.Target, import.Line, import.Fallback)));
    }

    /// <summary>
    /// A file that stops reading as YAML keeps what it read before the place it stops - a template's <c>{{ }}</c> among
    /// such places - and that line is marked dynamic with the reader's reason; an empty file, or one of comments, stopped
    /// nowhere; a pubspec is not this extractor's.
    /// </summary>
    [Fact]
    public void AFileThatStopsReading_KeepsWhatCameBefore_AndTheLineMarked_AndAPubspecIsAnotherExtractors()
    {
        var extract = Read("broken.yml", "first: 1\nsecond:\n  third: 3\nfourth: @{{ .Values.x }}\nfifth: 5\n");

        Assert.Equal(
            [("yaml:broken.yml#first", "1"), ("yaml:broken.yml#second", null), ("yaml:broken.yml#second.third", "3")],
            extract.Nodes.Select(node => (node.Id.Whole(), node.Summary)));
        Assert.Equal([4], extract.Dynamic.Select(mark => mark.Line));
        Assert.StartsWith("the file stops reading as YAML here (", Assert.Single(extract.Dynamic).Why, StringComparison.Ordinal);

        // A fault the reader says no place of is said past the last place it read.
        var placeless = Read("tag.yml", "x: 1\ny: !<> b\nz: 3\n");

        Assert.Equal(["yaml:tag.yml#x"], placeless.Nodes.Select(node => node.Id.Whole()));
        Assert.Equal([new ExtractDynamic(2, "the file stops reading as YAML past here (Tag value must not be empty. (Parameter 'value')), and nothing after it is read", DataNodes.Stop) { Unread = true }], placeless.Dynamic);

        foreach (var text in new[] { string.Empty, "# a file of comments\n\n# and more\n", "---\n...\n" })
        {
            var empty = Read("empty.yml", text);

            Assert.Empty(empty.Nodes);
            Assert.Empty(empty.Dynamic);
        }

        Assert.Equal("pubspec", CodeGraphExtractors.OfThisBuild.Route("pubspec.yaml", string.Empty).Extractor?.Language);
        Assert.Equal("yaml", CodeGraphExtractors.OfThisBuild.Route("values.yaml", string.Empty).Extractor?.Language);
    }

    /// <summary>
    /// Aliases that repeat one another - a few hundred bytes standing for ten million keys - are each a reference to the
    /// node their anchor names: what each anchor names is read once, where it is written, so the file is as many nodes as it
    /// writes, in work linear in them - each node known, read and walked a counted step (<see cref="LinearWork.Holds"/>),
    /// never by a clock - and marked nowhere.
    /// </summary>
    [Fact]
    public void AliasesThatRepeatEachOther_AreEachAReferenceToTheirAnchor_ReadOnce()
    {
        static string Bomb(int levels)
        {
            var text = new System.Text.StringBuilder("a: &a [1, 1, 1, 1, 1, 1, 1, 1, 1, 1]\n");
            var names = Enumerable.Range(0, levels).Select(at => ((char)('a' + at)).ToString()).ToArray();

            for (var at = 1; at < names.Length; at++)
            {
                text.Append($"{names[at]}: &{names[at]} [{string.Join(", ", Enumerable.Repeat($"*{names[at - 1]}", 10))}]\n");
            }

            return text.ToString();
        }

        LinearWork.Holds(levels => () => Read("bomb.yml", Bomb(levels)), 3, "aliases that repeat one another");

        var names = new[] { "a", "b", "c", "d", "e", "f", "g" };
        var extract = Read("bomb.yml", Bomb(names.Length));

        // Each list a section and each of its ten items a key: the first's of 1, every other's an alias of the list before.
        Assert.Equal(
            [.. names.SelectMany(name => new[] { name }.Concat(Enumerable.Range(0, 10).Select(item => $"{name}[{item}]")))],
            extract.Nodes.Select(node => { var qualified = node.Qualified.Whole(); return qualified[(qualified.IndexOf('#', StringComparison.Ordinal) + 1)..]; }));
        Assert.Equal(
            [.. names.Skip(1).SelectMany((name, at) => Enumerable.Range(0, 10).Select(item => ($"yaml:bomb.yml#{name}[{item}]", names[at], at + 2, $"yaml:bomb.yml#{names[at]}")))],
            References(extract));
        Assert.Empty(extract.Dynamic);
    }

    /// <summary>
    /// What a runner's configuration has it load, given one anchor many keys alias, is read once, where the anchor writes it:
    /// imported once at each of its lines however many keys reach it, in work linear in what is written
    /// (<see cref="LinearWork.Holds"/>), never a walk of the anchor for each key.
    /// </summary>
    [Fact]
    public void WhatManyKeysLoadByOneAnchor_IsReadOnce()
    {
        static string Config(int paths, int keys)
            => "x-setup: &setup\n" + string.Concat(Enumerable.Range(0, paths).Select(at => $"  - ./t/s{at}.js\n"))
                + string.Concat(Enumerable.Range(0, keys).Select(at => $"k{at}:\n  require: *setup\n"));

        Assert.Equal(Read(".mocharc.yml", Config(3, 1)).Imports, Read(".mocharc.yml", Config(3, 4)).Imports);
        Assert.Equal(3, Read(".mocharc.yml", Config(3, 4)).Imports.Count(import => !import.Fallback));
        LinearWork.Holds(count => () => Read(".mocharc.yml", Config(count, count)), 200, "keys that load one anchor");
    }

    /// <summary>
    /// An alias of one wide anchor written again and again is a reference each time, the anchor's items never read again: a
    /// list of aliases of it is a key and a reference each, in work linear in what is written (<see cref="LinearWork.Holds"/>),
    /// never by a clock.
    /// </summary>
    [Fact]
    public void AnAliasOfAWideAnchorWrittenAgainAndAgain_IsAReferenceEachTime()
    {
        static string Wide(int lists, int aliases) => $"a: &a [{string.Join(", ", Enumerable.Repeat("[]", lists))}]\nb: [{string.Join(", ", Enumerable.Repeat("*a", aliases))}]\n";

        LinearWork.Holds(lists => () => Read("wide.yml", Wide(lists, 2 * lists)), 2_000, "an alias of a wide anchor written again and again");

        const int Lists = 5_001;
        const int Aliases = 10_000;
        var extract = Read("wide.yml", Wide(Lists, Aliases));

        Assert.Equal((1 + Lists + 1 + Aliases, Aliases), (extract.Nodes.Count, extract.References.Count));
        Assert.All(extract.References, reference => Assert.Equal(new ExtractQualifier(CodeQualifierKinds.Own, "yaml:wide.yml#a"), reference.Qualifier));
        Assert.Equal(("*a", "yaml:wide.yml#b"), (extract.Nodes[^1].Summary, extract.Nodes[^1].Parent));
        Assert.Empty(extract.Dynamic);
    }

    /// <summary>
    /// A large CI file of a template every job merges - with a second mapping that shares two of its names, and a key of
    /// the template each job writes itself - is each job's own keys and a reference to each mapping it merges, in order: the
    /// template's keys read once, where it is written, and the file marked nowhere.
    /// </summary>
    [Fact]
    public void ALargeFileOfMerges_IsAReferenceToEachMappingMerged_TheTemplateReadOnce()
    {
        static System.Text.StringBuilder Merges(int jobs)
        {
            var text = new System.Text.StringBuilder(".defaults: &defaults\n");

            for (var at = 0; at < 25; at++)
            {
                text.Append($"  k{at}: v{at}\n");
            }

            text.Append(".docker: &docker\n  k23: x\n  k24: y\n  image: dotnet\n  services: db\n  tags: linux\n");

            for (var at = 0; at < jobs; at++)
            {
                text.Append($"job{at}:\n  <<: [*defaults, *docker]\n  k0: own\n  script: run {at}\n");
            }

            return text;
        }

        LinearWork.Holds(jobs => () => Read(".gitlab-ci.yml", Merges(jobs).ToString()), 500, "a large file of merges");

        const int Jobs = 2500;
        var text = Merges(Jobs);

        var extract = Read(".gitlab-ci.yml", text.ToString());

        // The two templates and their keys, then each job's section and the two keys it writes itself.
        Assert.Equal(1 + 25 + 1 + 5 + (Jobs * 3), extract.Nodes.Count);
        Assert.Equal(
            [.. Enumerable.Range(0, Jobs).SelectMany(at => new[] { ($"yaml:.gitlab-ci.yml#job{at}", "defaults", 34 + (at * 4), "yaml:.gitlab-ci.yml#[\".defaults\"]"), ($"yaml:.gitlab-ci.yml#job{at}", "docker", 34 + (at * 4), "yaml:.gitlab-ci.yml#[\".docker\"]") })],
            References(extract));
        Assert.Empty(extract.Dynamic);
    }

    /// <summary>
    /// Aliases that each nest the one before - a chain thousands long - are each a reference to the list before, read on
    /// a stack of the reader's own; and a file that nests thousands of levels deep is read whole on a thread whose stack is
    /// a fraction of what reading it by recursion would take.
    /// </summary>
    [Fact]
    public void AChainOfAliases_AndAFileNestedThousandsDeep_AreReadWhole()
    {
        var text = new System.Text.StringBuilder("a0: &a0 [1]\n");

        for (var at = 1; at <= 5000; at++)
        {
            text.Append($"a{at}: &a{at} [*a{at - 1}]\n");
        }

        var chain = Read("chain.yml", text.ToString());

        Assert.Equal(5001 * 2, chain.Nodes.Count);
        Assert.Equal([.. Enumerable.Range(1, 5000).Select(at => ($"yaml:chain.yml#a{at}[0]", $"a{at - 1}", at + 1, $"yaml:chain.yml#a{at - 1}"))], References(chain));
        Assert.Empty(chain.Dynamic);
        Assert.Null(chain.WithDigests(text.ToString()).Problem("yaml", CodeFileText.Lines(text.ToString()).Count));

        const int Depth = 3000;
        var deep = string.Concat(Enumerable.Repeat("{a: ", Depth)) + "1" + new string('}', Depth);
        var nested = TestThread.Run(() => Read("deep.yml", deep), 256 * 1024);

        Assert.Equal((Depth, Depth - 1), (nested.Nodes.Count, nested.Nodes.Count(node => node.Kind == CodeNodeKinds.Section)));
        Assert.Equal((string.Join('.', Enumerable.Repeat("a", Depth)), "1"), (nested.Nodes[^1].Qualified, nested.Nodes[^1].Summary));
        Assert.Empty(nested.Dynamic);
    }

    /// <summary>
    /// An alias is a key on its own line, inside its own section, whose value is the alias; a workflow whose jobs alias
    /// each other is its written jobs' sections and a key for each alias, the anchor's steps named once, where they are
    /// written - an extract the core holds.
    /// </summary>
    [Fact]
    public void AnAlias_IsAKeyOnItsOwnLine_InsideItsSection()
    {
        const string Workflow = """
            on: push
            jobs:
              build: &job
                runs-on: ubuntu-latest
                steps:
                  - run: make
              test: *job
            """;
        var workflow = Read(".github/workflows/twice.yml", Workflow);

        Assert.Equal(
            [("jobs", 2, 7), ("build", 3, 6), ("steps", 5, 6), ("step 1", 6, 6)],
            workflow.Nodes.Where(node => node.Kind == CodeNodeKinds.Section).Select(node => (node.Name, node.Start, node.End)));
        Assert.Equal(
            ("*job", 7, "yaml:.github/workflows/twice.yml#jobs"),
            Assert.Single(workflow.Nodes, node => node.Id == "yaml:.github/workflows/twice.yml#jobs.test") is var test ? (test.Summary, test.Start, test.Parent) : default);
        Assert.Equal([("yaml:.github/workflows/twice.yml#jobs.test", "job", 7, "yaml:.github/workflows/twice.yml#jobs.build")], References(workflow));
        Assert.Null(workflow.WithDigests(Workflow).Problem("yaml", CodeFileText.Lines(Workflow).Count));
    }

    /// <summary>
    /// A file of several documents is each document a section by its place - a Kubernetes file's Deployment and its
    /// Service each its keys - and a merge key of a list is a reference to each mapping it merges, in order, a mapping
    /// written in the list read where it is, at <c>&lt;&lt;</c> and its place.
    /// </summary>
    [Fact]
    public void EachDocumentIsASectionByItsPlace_AndAMergeOfAListRefersToEach()
    {
        var documents = Read("deploy.yaml", "kind: Deployment\nreplicas: 2\n---\nkind: Service\nport: 80\n");

        Assert.Equal(
            [
                ("yaml:deploy.yaml#[0]", 1, 2),
                ("yaml:deploy.yaml#[0].kind", 1, 1),
                ("yaml:deploy.yaml#[0].replicas", 2, 2),
                ("yaml:deploy.yaml#[1]", 4, 5),
                ("yaml:deploy.yaml#[1].kind", 4, 4),
                ("yaml:deploy.yaml#[1].port", 5, 5),
            ],
            documents.Nodes.Select(node => (node.Id.Whole(), node.Start, node.End)));

        var merged = Read("merge.yml", "a: &a { timeout: 1, retries: 2 }\nb: &b { timeout: 3, level: x }\nc:\n  <<: [*a, *b, { own: 1 }]\n  retries: 9\n");

        Assert.Equal(
            [("c", null), ("c.<<", null), ("c.<<[2]", null), ("c.<<[2].own", "1"), ("c.retries", "9")],
            merged.Nodes.Where(node => node.Signature.StartsWith('c')).Select(node => (node.Signature, node.Summary)));
        Assert.Equal(
            [("yaml:merge.yml#c", "a", 4, "yaml:merge.yml#a"), ("yaml:merge.yml#c", "b", 4, "yaml:merge.yml#b"), ("yaml:merge.yml#c", "<<", 4, "yaml:merge.yml#c.<<[2]")],
            References(merged));
    }

    /// <summary>
    /// A list of mappings that others merge by an alias is read once, where it is written: each that merges it is one
    /// reference to the list, and the list one to each mapping in it - one written in a merge key's place, of aliases
    /// alone, a section there for it - so a type a reader binds the document to reaches, through the list, each key it
    /// merges, at the member the merging place comes to. A thousand mappings that merge a thousand are so many references,
    /// and a list that no mapping merges refers to none.
    /// </summary>
    [Fact]
    public void AListMergedByAnAlias_IsOneReference_AndItselfOneToEachMappingInIt()
    {
        var merged = Read("merge.yml", "a: &a { timeout: 1 }\nb: &b { level: x }\nboth: &both [*a, *b, *a, { own: 1 }, [*a]]\nc: { <<: *both }\nd: { <<: [*b, *both] }\ne: { <<: &kept [*a] }\nf: { <<: *kept }\nplain: [*a]\n");

        Assert.Equal(
            [
                ("both", "a", 3, "a"), ("both", "b", 3, "b"), ("both", "<<", 3, "both[3]"), ("c", "both", 4, "both"), ("d", "b", 5, "b"),
                ("e", "a", 6, "a"), ("e.<<", "a", 6, "a"), ("f", "kept", 7, "e.<<"),
            ],
            References(merged).Where(reference => !reference.From.EndsWith(']'))
                .Select(reference => (reference.From["yaml:merge.yml#".Length..], reference.Name, reference.Line, reference.To?["yaml:merge.yml#".Length..])));

        const string Reader = """
            using YamlDotNet.Serialization;

            class Section { public int Timeout { get; set; } public int Own { get; set; } }

            class Root { public Section C { get; set; } public Section F { get; set; } }

            class Reader
            {
                Root Read() => new Deserializer().Deserialize<Root>(Text("merge.yml"));

                static string Text(string name) => name;
            }
            """;
        var code = new CSharpExtractor().Extract(new CodeFileInput("Reader.cs", Reader));
        var linked = CodeGraphLinker.Link([new CodeGraphFile("merge.yml", "yaml", merged), new CodeGraphFile("Reader.cs", "csharp", code)], TreeRoots.Any);

        // c merges both, which holds a and an own mapping, and f merges kept, which holds a: each key merged is read where it is.
        Assert.Equal(
            [("csharp:Section.Own", "yaml:merge.yml#both[3].own"), ("csharp:Section.Timeout", "yaml:merge.yml#a.timeout")],
            linked.Edges.Where(edge => edge.Kind == CodeEdgeKinds.Uses && edge.From.StartsWith("csharp:Section.", StringComparison.Ordinal)).Select(edge => (edge.From, edge.To)).Distinct().Order());

        const int Wide = 1_000;
        var wide = Read(
            ".github/workflows/wide.yml",
            string.Concat(Enumerable.Range(0, Wide).Select(at => $"m{at}: &m{at} {{ k{at}: 1 }}\n")) + "last: &last { uses: ./actions/last }\n"
                + $"all: &all [{string.Concat(Enumerable.Range(0, Wide).Select(at => $"*m{at}, "))}*last]\njobs:\n  build:\n    steps:\n"
                + string.Concat(Enumerable.Repeat("      - <<: *all\n", Wide)));

        // Each alias in the list refers to its mapping, as any does, and the list to each; each step to the list.
        Assert.Equal((Wide + 1) + (Wide + 1) + Wide, wide.References.Count);
        Assert.Equal([("../../actions/last/action.yml", Wide + 1), ("../../actions/last/action.yaml", Wide + 1)], wide.Imports.Select(import => (import.Target, import.Line)));
    }

    /// <summary>
    /// A step is named by the text it writes itself as its <c>name:</c>, on one line however it is written, and by its
    /// place where it writes none, a blank one, or one only an alias or a merge gives it, which is read where it is written.
    /// </summary>
    [Fact]
    public void AStepIsNamedByTheTextItWritesItself_OnOneLine()
    {
        const string Text = """
            title: &title Shared
            base: &base { name: Merged }
            jobs:
              build:
                steps:
                  - name: *title
                  - <<: *base
                  - name: |
                      Build and
                      test
                  - name: " "
                  - name: own
            """;
        var extract = Read(".github/workflows/names.yml", Text);

        Assert.Equal(
            ["step 1", "step 2", "Build and test", "step 4", "own"],
            extract.Nodes.Where(node => node.Parent == "yaml:.github/workflows/names.yml#jobs.build.steps").Select(node => node.Name));
        Assert.Null(extract.WithDigests(Text).Problem("yaml", CodeFileText.Lines(Text).Count));
    }

    /// <summary>
    /// A job's <c>uses:</c> naming a reusable workflow of the repository is an import of that workflow's file - no
    /// <c>action.yml</c> - and a step's naming a local action an import of its <c>action.yml</c>; a job or a step reached
    /// through an alias or a merge is read once, on the line its <c>uses:</c> is written on, and a step is named where it is
    /// written in a job's steps alone.
    /// </summary>
    [Fact]
    public void AJobsUses_IsAnImportOfTheReusableWorkflowsFile()
    {
        var extract = Read(".github/workflows/ci.yml", """
            on: push
            jobs:
              call:
                uses: ./.github/workflows/build.yml
              remote:
                uses: octo/repo/.github/workflows/x.yml@v1
            """);

        Assert.Equal([("../../.github/workflows/build.yml", 4, false)], extract.Imports.Select(import => (import.Target, import.Line, import.Fallback)));

        var anchored = Read(".github/workflows/anchored.yml", """
            x-deploy: &deploy
              uses: ./.github/actions/deploy
            jobs:
              one:
                steps:
                  - *deploy
                  - <<: *deploy
                    name: again
              two:
                steps:
                  - *deploy
            """);

        Assert.Equal(
            [("../../.github/actions/deploy/action.yml", 2, false), ("../../.github/actions/deploy/action.yaml", 2, true)],
            anchored.Imports.Select(import => (import.Target, import.Line, import.Fallback)));

        // A step is named where it is written in a job's steps: what an alias of it names keeps the name of its own place.
        Assert.Equal(
            ["x-deploy", "jobs", "one", "steps", "again", "two", "steps"],
            anchored.Nodes.Where(node => node.Kind == CodeNodeKinds.Section).Select(node => node.Name));
    }

    /// <summary>
    /// The lines are the core's - CR, LF and CR LF alone - whatever the YAML reader breaks a line at: a quoted value
    /// holding a line or paragraph separator leaves every key after it on the line the file has it on.
    /// </summary>
    [Fact]
    public void TheLinesAreTheCores_ThoughAValueHoldsALineSeparator()
    {
        // Each separator ends a line of the quoted value for the YAML reader, which reads the value on as it goes on, a space
        // in.
        var extract = Read("sep.yml", "a: \"x\u2028 y\u2029 z\u0085 w\"\nb: 1\n");

        Assert.Equal([("a", 1), ("b", 2)], extract.Nodes.Select(node => (node.Name, node.Start)));
    }

    /// <summary>
    /// A key whose name holds a dot is one place of its path, quoted in brackets, whatever scalar writes it - an annotation's
    /// name, a hidden job's, an environment variable's, a float - and named by its own name, where a leading dot was lost
    /// before, <c>.defaults</c> reading as <c>defaults</c>.
    /// </summary>
    [Fact]
    public void AKeyWhoseNameHoldsADot_IsOnePlaceQuotedInBrackets_WhateverScalarWritesIt()
    {
        var extract = Read("deploy/ingress.yml", Ingress);

        Assert.Equal(
            [
                ("yaml:deploy/ingress.yml#metadata", "metadata", "deploy/ingress.yml#metadata", (string?)null),
                ("yaml:deploy/ingress.yml#metadata.annotations", "annotations", "deploy/ingress.yml#metadata.annotations", null),
                ("yaml:deploy/ingress.yml#metadata.annotations[\"nginx.ingress.kubernetes.io/rewrite-target\"]", "nginx.ingress.kubernetes.io/rewrite-target", "metadata.annotations[\"nginx.ingress.kubernetes.io/rewrite-target\"]", "/"),
                ("yaml:deploy/ingress.yml#metadata.annotations.app", "app", "metadata.annotations.app", "billing"),
                ("yaml:deploy/ingress.yml#[\".defaults\"]", ".defaults", "deploy/ingress.yml#[\".defaults\"]", null),
                ("yaml:deploy/ingress.yml#[\".defaults\"].image", "image", "[\".defaults\"].image", "dotnet"),
                ("yaml:deploy/ingress.yml#job", "job", "deploy/ingress.yml#job", null),
                ("yaml:deploy/ingress.yml#environment", "environment", "deploy/ingress.yml#environment", null),
                ("yaml:deploy/ingress.yml#environment[\"Logging__LogLevel__Microsoft.AspNetCore\"]", "Logging__LogLevel__Microsoft.AspNetCore", "environment[\"Logging__LogLevel__Microsoft.AspNetCore\"]", "Warning"),
                ("yaml:deploy/ingress.yml#ratios", "ratios", "deploy/ingress.yml#ratios", null),
                ("yaml:deploy/ingress.yml#ratios[\"1.5\"]", "1.5", "ratios[\"1.5\"]", "half"),
            ],
            extract.Nodes.Select(node => (node.Id.Whole(), node.Name, node.Qualified.Whole(), node.Summary)));
    }

    /// <summary>
    /// The help says the spelling a key's path takes where its own name holds a dot or a bracket - one place quoted in
    /// brackets, named as its file writes it - so a later wording change to it is held as the extract is.
    /// </summary>
    [Fact]
    public void TheHelp_SaysTheSpellingANameHoldingADotOrABracketTakes()
    {
        Assert.Contains(
            "(a name holding a dot or a bracket quoted in brackets, metadata.annotations[\"nginx.ingress.kubernetes.io/rewrite-target\"], [\".defaults\"])",
            new YamlExtractor().Help.Reads,
            StringComparison.Ordinal);
    }

    /// <summary>Why a data file stops being read is whole text, though its parser repeats in it a surrogate the file cuts from its pair.</summary>
    [Fact]
    public void WhyReadingStopped_IsWholeText()
    {
        var nodes = new DataNodes("yaml", "a.yml", 1);

        nodes.Stopped(1, $"it holds '{(char)0xD800}'");

        Assert.Equal($"it holds '{(char)0xFFFD}'", Assert.Single(nodes.Dynamic).Why);
    }

    /// <summary>
    /// The YAML reader (YamlDotNet 18.1) stops reading at an anchored scalar written as the value of a flow mapping's entry
    /// before another entry - <c>{ x: &amp;x w, y: z }</c>, whatever the scalar's form or the blanks after the anchor - and reads
    /// one in the block style, one in a flow sequence, one on a key and an anchored collection in a flow mapping: what stood
    /// before is kept, and the rest is said unread. Named where it is seen, so the limit is gone when the reader no longer has it.
    /// </summary>
    [Fact]
    public void AnAnchoredScalarAsAValueOfAFlowMapping_BeforeAnotherEntry_StopsTheReading()
    {
        const string Why = "the file stops reading as YAML here (While parsing a flow mapping, did not find expected ',' or '}'), and nothing after it is read";

        Assert.Equal([Why], YamlReading.Written(new StringReader("m: { x: &x w, y: z }\n")).Stops.Select(stop => stop.Why));
        Assert.Equal([Why], YamlReading.Written(new StringReader("m: { x: &x 'w', y: z }\n")).Stops.Select(stop => stop.Why));
        Assert.Equal([Why], YamlReading.Written(new StringReader("m: { x: &x !!str w, y: z }\n")).Stops.Select(stop => stop.Why));

        foreach (var read in new[] { "m: { x: &x w }\n", "m: [&x w, z]\n", "m: { &x w: z, y: z }\n", "m: { x: &x [w], y: z }\n", "m: { x: &x { a: w }, y: z }\n", "m:\n  x: &x w\n  y: z\n" })
        {
            Assert.Empty(YamlReading.Written(new StringReader(read)).Stops);
        }
    }

    /// <summary>
    /// An <c>extends</c> of a YAML file ESLint's legacy configuration or stylelint reads is found as that tool finds it, as
    /// JSON's reader finds one - ESLint's a package its prefix makes and a path tried as Node tries one, its own configuration
    /// none; stylelint's a package's name given no prefix, with Node's endings after it - and one of any other file is the
    /// file named as written alone, never as a tool would find it.
    /// </summary>
    [Fact]
    public void AnExtendsOfAYamlFileAToolReads_IsFoundAsThatToolFindsIt_AndOfAnyOtherAsWritten()
    {
        static IEnumerable<(string, string, int, bool)> Imports(string path, string text)
            => Read(path, text).Imports.Select(import => (import.Form, ProjectExtracts.Target(import.Target, import.Through), import.Line, import.Fallback));

        Assert.Equal(
            [
                (CodeImportForms.Address, "eslint-config-airbnb", 2, false),
                (CodeImportForms.Relative, "base", 3, false),
                (CodeImportForms.Relative, "base.js", 3, true),
                (CodeImportForms.Relative, "base.json", 3, true),
                (CodeImportForms.Relative, "base/package.json by main", 3, true),
                (CodeImportForms.Relative, "base/index.js", 3, true),
                (CodeImportForms.Relative, "base/index.json", 3, true),
            ],
            Imports("app/.eslintrc.yml", "extends:\n  - airbnb\n  - ./base\n  - eslint:recommended\n"));
        Assert.Equal(
            [
                (CodeImportForms.Address, "stylelint-config-standard", 1, false),
                (CodeImportForms.Address, "stylelint-config-standard.js", 1, true),
                (CodeImportForms.Address, "stylelint-config-standard.json", 1, true),
                (CodeImportForms.Address, "stylelint-config-standard/index.js", 1, true),
                (CodeImportForms.Address, "exports:stylelint-config-standard/index.js", 1, true),
                (CodeImportForms.Address, "stylelint-config-standard/index.json", 1, true),
                (CodeImportForms.Address, "exports:stylelint-config-standard/index.json", 1, true),
            ],
            Imports(".stylelintrc.yaml", "extends: stylelint-config-standard\n"));
        Assert.Equal([(CodeImportForms.Relative, "base", 1, false)], Imports("ci/other.yml", "extends: base\n"));
    }

    /// <summary>
    /// What a tool's configuration written as YAML extends is read through its aliases and its merges, as js-yaml gives them to the
    /// tool: a list or a text an alias names, an override that is one, and an <c>extends</c> a mapping merges - each on the line its
    /// text is written on, once however many places reach it, so the work is linear in the aliases of a wide list and of wide
    /// overrides alike (<see cref="LinearWork.Holds"/>). Red where an alias or a merge is not followed - each reaches a file no
    /// other does - or is read again at each.
    /// </summary>
    [Fact]
    public void WhatAToolsYamlExtends_IsReadThroughItsAliasesAndMerges_EachOnce()
    {
        static string[] Named(string text) => [.. ProjectExtracts.Imports(Read("app/.eslintrc.yml", text).Imports).Select(run => run.Split(" | ")[0])];

        Assert.Equal(
            ["1: a.js", "1: b.js", "2: m.js", "4: w.js", "3: t.js"],
            Named("""
                x: &list [./a.js, ./b.js]
                y: &base { extends: ./m.js }
                z: &text ./t.js
                w: &whole { extends: ./w.js }
                extends: *list
                overrides:
                  - <<: *base
                  - extends: *list
                  - *whole
                  - extends: [*text]
                  - settings: { extends: ./no.js }
                """));

        static string Lists(int wide) => $"x: &x [{string.Join(", ", Enumerable.Repeat("./a.js", wide))}]\noverrides:\n" + string.Concat(Enumerable.Repeat("  - extends: *x\n", wide));
        static string Overrides(int wide) => "x: &x\n" + string.Concat(Enumerable.Repeat("  - extends: ./a.js\n", wide)) + "overrides:\n" + string.Concat(Enumerable.Repeat("  - overrides: *x\n", wide));

        LinearWork.Holds(wide => () => Read("app/.eslintrc.yml", Lists(wide)), 500, "a wide list many overrides extend");
        LinearWork.Holds(wide => () => Read("app/.eslintrc.yml", Overrides(wide)), 500, "wide overrides many overrides hold");
    }

    /// <summary>
    /// A configuration of no extension its tool reads as YAML is the YAML reader's - ESLint's .eslintrc, stylelint's .stylelintrc
    /// and .config/stylelintrc - its extends found as that tool finds it: ESLint's read once its comments are blanked, so one
    /// written as JSON with comments reads as ESLint reads it.
    /// </summary>
    [Fact]
    public void AConfigurationOfNoExtensionItsToolReadsAsYaml_IsReadAsThatToolReadsIt()
    {
        Assert.Equal(
            ["yaml", "yaml", "yaml"],
            new[] { "app/.eslintrc", ".stylelintrc", "web/.config/stylelintrc" }.Select(path => CodeGraphExtractors.OfThisBuild.ClaimantsOf(path)[0].Extractor.Language));

        static IEnumerable<(string, string, int, bool)> Imports(string path, string text)
            => Read(path, text).Imports.Select(import => (import.Form, ProjectExtracts.Target(import.Target, import.Through), import.Line, import.Fallback));

        Assert.Equal(
            [
                (CodeImportForms.Relative, "base.json", 4, false),
                (CodeImportForms.Relative, "base.json.js", 4, true),
                (CodeImportForms.Relative, "base.json.json", 4, true),
                (CodeImportForms.Relative, "base.json/package.json by main", 4, true),
                (CodeImportForms.Relative, "base.json/index.js", 4, true),
                (CodeImportForms.Relative, "base.json/index.json", 4, true),
                (CodeImportForms.Address, "eslint-config-airbnb", 4, false),
            ],
            Imports("app/.eslintrc", "{\n  // a \"quote\n  \"extends\": [/* a\n  block */ \"./base.json\", \"airbnb\"],\n  \"settings\": { \"url\": \"http://x//y\" }\n}\n"));
        Assert.Equal(
            [
                (CodeImportForms.Address, "stylelint-config-standard", 1, false),
                (CodeImportForms.Address, "stylelint-config-standard.js", 1, true),
                (CodeImportForms.Address, "stylelint-config-standard.json", 1, true),
                (CodeImportForms.Address, "stylelint-config-standard/index.js", 1, true),
                (CodeImportForms.Address, "exports:stylelint-config-standard/index.js", 1, true),
                (CodeImportForms.Address, "stylelint-config-standard/index.json", 1, true),
                (CodeImportForms.Address, "exports:stylelint-config-standard/index.json", 1, true),
            ],
            Imports("web/.config/stylelintrc", "extends: stylelint-config-standard\n"));
    }

    /// <summary>
    /// ESLint's .eslintrc is read with its comments blanked as strip-json-comments 3.1.1 blanks them: a // to its line's end and
    /// a /* to its */ or the text's end, outside a "..." string no odd run of backslashes escapes the quote of - a quote in a
    /// comment opening none, a single quote none - each character but white space, as JavaScript's \s says it, a space, so
    /// every character keeps its place.
    /// </summary>
    [Fact]
    public void TheCommentsOfAnEslintrc_AreBlanked_AsStripJsonCommentsBlanksThem()
    {
        static string Blanked(string text) => new JsonCommentsBlanked(new StringReader(text)).ReadToEnd();

        (string Text, string Blanked)[] cases =
        [
            ("a // b\nc", "a     \nc"),
            ("x//y\r\nz", "x   \r\nz"),
            ("a/* \tb\u00a0\nc */d", "a   \t \u00a0\n    d"),
            ("\"http://x\" // c", "\"http://x\"     "),
            ("\"a\\\"//b\" //c", "\"a\\\"//b\"    "),
            ("\"a\\\\\"//b", "\"a\\\\\"   "),
            ("'http://x'", "'http:    "),
            ("a/*b", "a   "),
            ("// \"x\ny//z", "     \ny   "),
            ("/*\ufeff*/", "  \ufeff  "),
            ("/*\u0085*/", "     "),
        ];

        Assert.Equal(cases.Select(one => one.Blanked), cases.Select(one => Blanked(one.Text)));
    }

    private static FileExtract Read(string path, string text) => new YamlExtractor().Extract(new CodeFileInput(path, text));

    /// <summary>Each reference an extract makes, by where it is made from, the name it repeats, its line and the node of its own file it names.</summary>
    private static IEnumerable<(string From, string Name, int Line, string? To)> References(FileExtract extract)
        => extract.References.Select(reference => (reference.From.Whole(), reference.Name, reference.Line, reference.Qualifier?.Kind == CodeQualifierKinds.Own ? reference.Qualifier.Name?.Whole() : null));
}
