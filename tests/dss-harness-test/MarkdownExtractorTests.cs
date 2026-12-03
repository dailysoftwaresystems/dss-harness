using DssHarness.Core.Codebase;
using DssHarness.Core.Codebase.Languages;

namespace DssHarness.Tests;

/// <summary>Markdown's outline and its links, held to the contract's kit, and the rules of the outline the kit does not name (its links': <see cref="MarkdownLinksTests"/>).</summary>
public sealed class MarkdownExtractorTests : CodeGraphExtractorContractTests<MarkdownExtractor>
{
    private const string Guide = """
        Guide
        =====

        The guide says how to use it. More text follows.

        ## Install

        Run the tool.

        ```sh
        # not a heading
        ```

        ## Usage

        ### Options

        Pass flags.

        ### Options

        Again.

        Notes
        -----

        Last words.

        """;

    private const string Readme = """
        # Title #

        What it is!  And more.

        #

            # indented, so code

        ~~~~
        ## fenced
        ```
        still fenced
        ~~~~~

        ## After the fence ##
        """;

    private const string Notes = """
        ---
        title: Notes
        # not a heading
        ---

        Intro
        =====

        - item
        ---

        > quoted
        ---

        | a | b |
        ---

        ```one `two`
        ---

        ```text
        ## fenced
        ```

        ## End
        """;

    private const string Links = """
        ---
        title: Links
        ---

        # Links

        See the [guide](guide.md#install "How to"), ![its picture](img/guide.png) and
        > - [every part](parts/), [the title][readme] or <a href="notes.md">the notes</a>,
        not `[this](never.md)` nor <!-- [this](never.md) --> <https://example.com/never.md>.

            [nor](never.md)

        [readme]: </README.md>
          (from the root)
        """;

    /// <inheritdoc/>
    public override IReadOnlyList<CodeGraphFixture> Fixtures { get; } =
    [
        new("docs/guide.md", Guide)
        {
            Nodes =
            [
                new("markdown:docs/guide.md#Guide", CodeNodeKinds.Section, (1, 27)),
                new("markdown:docs/guide.md#Guide/Install", CodeNodeKinds.Section, (6, 13)),
                new("markdown:docs/guide.md#Guide/Usage", CodeNodeKinds.Section, (14, 23)),
                new("markdown:docs/guide.md#Guide/Usage/Options", CodeNodeKinds.Section, (16, 19)),
                new("markdown:docs/guide.md#Guide/Usage/Options~2", CodeNodeKinds.Section, (20, 23)),
                new("markdown:docs/guide.md#Guide/Notes", CodeNodeKinds.Section, (24, 27)),
            ],
            Edges =
            [
                new("file:docs/guide.md", "markdown:docs/guide.md#Guide", CodeEdgeKinds.Contains, 1, CodeConfidences.Exact),
                new("markdown:docs/guide.md#Guide", "markdown:docs/guide.md#Guide/Usage", CodeEdgeKinds.Contains, 14, CodeConfidences.Exact),
                new("markdown:docs/guide.md#Guide/Usage", "markdown:docs/guide.md#Guide/Usage/Options~2", CodeEdgeKinds.Contains, 20, CodeConfidences.Exact),
            ],
        },
        new("README.md", Readme)
        {
            Nodes =
            [
                new("markdown:README.md#Title", CodeNodeKinds.Section, (1, 4)),
                new("markdown:README.md#(untitled)", CodeNodeKinds.Section, (5, 15)),
                new("markdown:README.md#(untitled)/After the fence", CodeNodeKinds.Section, (15, 15)),
            ],
        },
        new("docs/notes.md", Notes)
        {
            Nodes =
            [
                new("markdown:docs/notes.md#Intro", CodeNodeKinds.Section, (6, 25)),
                new("markdown:docs/notes.md#Intro/```one `two`", CodeNodeKinds.Section, (18, 24)),
                new("markdown:docs/notes.md#Intro/End", CodeNodeKinds.Section, (25, 25)),
            ],
        },
        new("docs/links.md", Links)
        {
            Nodes = [new("markdown:docs/links.md#Links", CodeNodeKinds.Section, (5, 14))],
            Edges =
            [
                new("file:docs/links.md", "file:docs/guide.md", CodeEdgeKinds.Imports, 7, CodeConfidences.Exact),
                new("file:docs/links.md", "files:docs/parts/**", CodeEdgeKinds.Reads, 8, CodeConfidences.Exact),
                new("file:docs/links.md", "file:docs/notes.md", CodeEdgeKinds.Imports, 8, CodeConfidences.Exact),
                new("file:docs/links.md", "file:README.md", CodeEdgeKinds.Imports, 13, CodeConfidences.Exact),
            ],
        },
        new("docs/parts/one.md", "# One\n\nBack to [the links](../links.md).\n")
        {
            Edges = [new("file:docs/parts/one.md", "file:docs/links.md", CodeEdgeKinds.Imports, 3, CodeConfidences.Exact)],
        },

        // One file linked twice on a line, which names it once: a change of how a link named again is kept is a change of the
        // stored extract.
        new("docs/parts/two.md", "# Two\n\nSee [one](one.md), and [one again](one.md).\n"),
    ];

    /// <summary>
    /// A section's level, its parent, where its body begins and its summary - the first sentence of its first text - are
    /// what an agent is served before the section itself; a heading inside a fence or indented as code is none.
    /// </summary>
    [Fact]
    public void ASection_KnowsItsLevel_ItsParent_ItsBody_AndItsSummary()
    {
        var guide = Extractor.Extract(new CodeFileInput("docs/guide.md", Guide)).Nodes.ToDictionary(node => node.Id);
        var readme = Extractor.Extract(new CodeFileInput("README.md", Readme)).Nodes;

        var top = guide["markdown:docs/guide.md#Guide"];
        Assert.Equal(("h1", null, 3, "The guide says how to use it.", "Guide", "docs/guide.md#Guide"), (top.SubKind, top.Parent, top.BodyStart, top.Summary, top.Signature, top.Qualified));

        var install = guide["markdown:docs/guide.md#Guide/Install"];
        Assert.Equal(("h2", top.Id, 7, "Run the tool.", "## Install"), (install.SubKind, install.Parent, install.BodyStart, install.Summary, install.Signature));

        // A section whose first line under it is a heading of its own says nothing of itself.
        Assert.Null(guide["markdown:docs/guide.md#Guide/Usage"].Summary);
        Assert.Equal("h3", guide["markdown:docs/guide.md#Guide/Usage/Options~2"].SubKind);
        Assert.Equal("Options", guide["markdown:docs/guide.md#Guide/Usage/Options~2"].Name);

        Assert.Equal(["Title", "(untitled)", "After the fence"], readme.Select(node => node.Name));
        Assert.Equal("What it is!", readme[0].Summary);
        Assert.Equal("# Title #", readme[0].Signature);
    }

    /// <summary>
    /// Front matter is data, and no heading is read in it; a list item, a quote or a table's row under a rule is no heading,
    /// and a section's summary is its first text; a backtick line whose info string holds a backtick opens no fence, and
    /// is a heading's title under an underline.
    /// </summary>
    [Fact]
    public void FrontMatter_ListsQuotesAndTablesUnderARule_AndBacktickSpans_AreNoHeadingsOrFences()
    {
        var notes = Extractor.Extract(new CodeFileInput("docs/notes.md", Notes)).Nodes;

        Assert.Equal(["Intro", "```one `two`", "End"], notes.Select(node => node.Name));
        Assert.Equal(("h1", "- item"), (notes[0].SubKind, notes[0].Summary));
        Assert.Equal(("h2", notes[0].Id), (notes[1].SubKind, notes[1].Parent));

        // A rule right under a heading's underline is a rule, never a heading of the underline; nor is one under a rule.
        Assert.Equal(["Title"], Extractor.Extract(new CodeFileInput("rule.md", "Title\n===\n---\n")).Nodes.Select(node => node.Name));
        Assert.Equal(["Top"], Extractor.Extract(new CodeFileInput("rules.md", "# Top\n\n---\n---\n\n***\n---\n\n___\n---\n\n* * *\n---\n")).Nodes.Select(node => node.Name));

        // A first line --- with no closing one is no front matter: a rule, under which the document is read.
        Assert.Equal(["Top"], Extractor.Extract(new CodeFileInput("open.md", "---\n# Top\n")).Nodes.Select(node => node.Name));
        Assert.Equal(["Top"], Extractor.Extract(new CodeFileInput("dots.md", "---\na: 1\n...\n# Top\n")).Nodes.Select(node => node.Name));
    }

    /// <summary>
    /// A long heading is the section's signature whole, and its summary the whole first sentence of its first paragraph,
    /// however many lines the sentence runs over - each one line, of whole characters, in an extract the core takes.
    /// </summary>
    [Fact]
    public void ALongHeadingAndSummary_AreKeptWhole()
    {
        var words = string.Join(' ', Enumerable.Repeat("word", 800));
        var paragraph = string.Join('\n', Enumerable.Repeat(string.Join(' ', Enumerable.Repeat("word", 20)), 40));
        var text = $"# {words}\n\n{paragraph}. A second sentence.\nStill the paragraph.\n\nAnother paragraph.\n";
        var input = new CodeFileInput("long.md", text);
        var extract = Extractor.Extract(input);
        var node = Assert.Single(extract.Nodes);

        Assert.Equal($"# {words}", node.Signature);
        Assert.Equal(paragraph.Replace('\n', ' ') + ".", node.Summary);
        Assert.Null(extract.WithDigests(input.Text).Problem(Extractor.Language, input.Lines.Count));

        // A character written as a surrogate pair is whole in both.
        var faces = string.Concat(Enumerable.Repeat("\U0001F600", 200));
        var written = $"# {faces}\n\n{faces}\n";
        var face = Assert.Single(Extractor.Extract(new CodeFileInput("faces.md", written)).Nodes);

        Assert.Equal(($"# {faces}", faces), (face.Signature, face.Summary));
    }

    /// <summary>
    /// A heading's title is whole, whichever way it is written, and is held once, however many headings its section holds:
    /// the names of one inside it hold no more than the mark that parts them and its own title.
    /// </summary>
    [Fact]
    public void AHeadingsTitle_IsWhole_AndHeldOnceWhateverItsSectionHolds()
    {
        var title = new string('t', 10_000);
        var extract = Extractor.Extract(new CodeFileInput("deep.md", $"# {title}\n" + string.Concat(Enumerable.Range(0, 100).Select(at => $"## s{at}\n"))));

        Assert.Equal(
            [.. Enumerable.Range(0, 100).Select(at => ($"markdown:deep.md#{title}/s{at}", $"deep.md#{title}/s{at}"))],
            extract.Nodes.Skip(1).Select(node => (node.Id.Whole(), node.Qualified.Whole())));
        Assert.All(extract.Nodes.Skip(1), node => Assert.Equal((node.Name.Length + 1, node.Name.Length + 1), (node.Id.Held, node.Qualified.Held)));

        const char Cut = (char)0xD800;
        const char Whole = (char)0xFFFD;

        var text = $"# a{Cut}b\n\nc{Cut}d\n---\n";
        var input = new CodeFileInput("cut.md", text);
        var cut = Extractor.Extract(input);

        Assert.Equal([$"a{Whole}b", $"c{Whole}d"], cut.Nodes.Select(node => node.Name));
        Assert.Null(cut.WithDigests(input.Text).Problem(Extractor.Language, input.Lines.Count));
    }
}
