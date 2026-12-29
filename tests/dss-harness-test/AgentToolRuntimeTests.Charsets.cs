using System.Text;
using DssHarness.Core.Agents;
using DssHarness.Core.Agents.Runtime;
using DssHarness.Core.Codebase;
using DssHarness.Core.Codebase.Languages;

namespace DssHarness.Tests;

public sealed partial class AgentToolRuntimeTests
{
    /// <summary>
    /// A C++ source of the character set its tree's builds name is viewed, searched, read at a commit and edited as any other, each edit written back in the set with every line it did not change in the bytes it had; and a
    /// letter the set does not hold is refused, naming its line, with nothing written.
    /// </summary>
    [Theory]
    [InlineData("CP932", "shift_jis", "\u8868", new byte[] { 0x95, 0x5C })]
    [InlineData("CP1252", "windows-1252", "\u00e9", new byte[] { 0xE9 })]
    public async Task ASourceOfAnotherCharacterSet_IsViewedSearchedAndEdited_InItsSet(string given, string set, string character, byte[] bytes)
    {
        using var tree = await new ClangResolverTests().CharsetTreeAsync(bytes, given);
        var runtime = await OverCharsetsAsync(tree);
        var file = Path.Combine(tree.Tree, "src", "shop.hpp");
        var inIts = $", in '{set}', the character set its tree's builds name";
        var refusal = $"holds '\uD55C' (U+D55C), which '{set}', the character set the tree's builds name, does not hold";

        var viewed = await View(runtime, "src/shop.hpp");
        Assert.True(viewed.Ok, viewed.Text);
        Assert.Contains($"return \"{character}\"; }}", viewed.Text, StringComparison.Ordinal);
        Assert.Contains($"return \"{character}\"; }}", (await Call(runtime, AgentTools.SearchFiles, ("pattern", character), ("path", "src"))).Text, StringComparison.Ordinal);
        Assert.Contains($"return \"{character}\"; }}", (await Call(runtime, AgentTools.GitHistory, ("op", "file"), ("commit", AtRef("HEAD")), ("path", "src/shop.hpp"))).Text, StringComparison.Ordinal);

        Assert.Contains($"return \"{character}\"; }}", (await Call(runtime, AgentTools.GitHistory, ("op", "blame"), ("commit", AtRef("HEAD")), ("path", "src/shop.hpp"))).Text, StringComparison.Ordinal);

        var edited = await Replace(runtime, "src/shop.hpp", "return 2;", "return 3;");
        Assert.True(edited.Ok, edited.Text);
        Assert.EndsWith(inIts, edited.Text, StringComparison.Ordinal);
        Assert.Equal(ClangResolverTests.Shop(bytes, two: 3), await File.ReadAllBytesAsync(file, Token));

        var diff = (await Call(runtime, AgentTools.GitHistory, ("op", "diff"))).Text;
        Assert.Contains($"return \"{character}\"; }}", diff, StringComparison.Ordinal);
        Assert.Contains("+inline int two() { return 3; }", diff, StringComparison.Ordinal);

        // What was written is what the agent knows: the next edit needs no view.
        var refused = await Call(runtime, AgentTools.InsertInFile, ("path", "src/shop.hpp"), ("line", 2), ("text", "// \uD55C"));
        Assert.False(refused.Ok);
        Assert.Contains($"line 2 {refusal}", refused.Text, StringComparison.Ordinal);
        Assert.Equal(ClangResolverTests.Shop(bytes, two: 3), await File.ReadAllBytesAsync(file, Token));

        Assert.True((await Call(runtime, AgentTools.InsertInFile, ("path", "src/shop.hpp"), ("line", 1), ("text", $"// {character}"))).Ok);
        Assert.Equal(Held("// ", bytes, ClangResolverTests.Shop(bytes, two: 3)), await File.ReadAllBytesAsync(file, Token));

        // Written over whole, it stays in its set.
        var over = await Call(runtime, AgentTools.CreateFile, ("path", "src/shop.hpp"), ("content", "// a\n// \uD55C\n"), ("overwrite", true));
        Assert.False(over.Ok);
        Assert.Contains($"line 2 {refusal}", over.Text, StringComparison.Ordinal);
        over = await Call(runtime, AgentTools.CreateFile, ("path", "src/shop.hpp"), ("content", $"// a\n// {character}\n"), ("overwrite", true));
        Assert.EndsWith(inIts, over.Text, StringComparison.Ordinal);
        Assert.Equal(Held("// a\n// ", bytes, []), await File.ReadAllBytesAsync(file, Token));
    }

    /// <summary>
    /// An agent whose worktree was never built views and edits a source in the character set the main checkout's build names, and a letter it gives a new one is written in that; where that build is not taken for the
    /// worktree the letter is refused, with why, and never written in UTF-8.
    /// </summary>
    [Fact]
    public async Task ASourceOfAnotherCharacterSet_InAWorktreeNeverBuilt_IsEditedInTheOneTheMainCheckoutsBuildNames()
    {
        byte[] letter = [0x95, 0x5C];
        const string InIts = ", in 'shift_jis', the character set its tree's builds name";
        var (tree, worktree) = await new ClangResolverTests().UnbuiltWorktreeAsync(letter, "CP932");
        using var held = tree;
        var tool = CodebaseGraphToolTests.Tool(tree, new CodebaseGraphQueries((await tree.CheckAsync("one", worktree)).Read), sync: false, asks: tree.Request("one", worktree));
        var runtime = OverTree(tree, new AgentGraphSupport(tool), workingIn: worktree);

        Assert.Contains("return \"\u8868\"; }", (await View(runtime, "src/shop.hpp")).Text, StringComparison.Ordinal);
        var edited = await Replace(runtime, "src/shop.hpp", "return 2;", "return 3;");
        Assert.EndsWith(InIts, edited.Text, StringComparison.Ordinal);
        Assert.Equal(ClangResolverTests.Shop(letter, two: 3), await File.ReadAllBytesAsync(Path.Combine(worktree, "src", "shop.hpp"), Token));
        Assert.Equal(ClangResolverTests.Shop(letter), await File.ReadAllBytesAsync(Path.Combine(tree.Tree, "src", "shop.hpp"), Token));
        Assert.EndsWith(InIts, (await Create("src/new.hpp")).Text, StringComparison.Ordinal);
        Assert.Equal(Held("// ", letter, []), await File.ReadAllBytesAsync(Path.Combine(worktree, "src", "new.hpp"), Token));

        CodebaseGraphTree.WriteIn(worktree, "CMakeLists.txt", "project(shop)\n# more\n");
        var refused = await Create("src/other.hpp");
        Assert.False(refused.Ok);
        Assert.Contains("the main checkout's is not taken for it, as ", refused.Text, StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(worktree, "src", "other.hpp")));

        Task<AgentToolCallResult> Create(string path) => Call(runtime, AgentTools.CreateFile, ("path", path), ("content", "// \u8868\n"));
    }

    /// <summary>
    /// In a worktree never built, whose main checkout's builds name no character set, a letter beyond ASCII is written in UTF-8 though none of them is taken for the worktree: configured from another file, with nothing that says
    /// what the configure was given, or only listing what it compiles. One that only lists it and does name a set has the letter refused.
    /// </summary>
    [Theory]
    [InlineData("another", null)]
    [InlineData("ungiven", null)]
    [InlineData("listed", null)]
    [InlineData("listed", "CP932")]
    public async Task ALetterBeyondAscii_InAWorktreeNeverBuilt_IsWrittenInUtf8_WhereNoBuildNotTakenNamesASet(string how, string? charset)
    {
        var (tree, worktree) = await new ClangResolverTests().UnbuiltWorktreeAsync([(byte)'e'], charset, isGivenKept: how != "ungiven");
        using var held = tree;

        if (how == "another")
        {
            CodebaseGraphTree.WriteIn(worktree, "CMakeLists.txt", "project(shop)\n# more\n");
        }
        else if (how == "listed")
        {
            Directory.Delete(Path.Combine(tree.Tree, "build"), recursive: true);
            tree.Write($"build/x/{ClangCompiles.FileName}", ClangTrees.CompilesOf(tree.Tree, ("main.cpp", charset is null ? [] : [$"-finput-charset={charset}"])));
        }

        var tool = CodebaseGraphToolTests.Tool(tree, new CodebaseGraphQueries((await tree.CheckAsync("one", worktree)).Read), sync: false, asks: tree.Request("one", worktree));
        var runtime = OverTree(tree, new AgentGraphSupport(tool), workingIn: worktree);
        var made = await Call(runtime, AgentTools.CreateFile, ("path", "src/new.hpp"), ("content", "// \u8868\n"));
        var file = Path.Combine(worktree, "src", "new.hpp");

        if (charset is null)
        {
            Assert.True(made.Ok, made.Text);
            Assert.Equal(Encoding.UTF8.GetBytes("// \u8868\n"), await File.ReadAllBytesAsync(file, Token));
        }
        else
        {
            Assert.Contains("the main checkout's is not taken for it, as 'build/x' does not say by which files it was configured", made.Text, StringComparison.Ordinal);
            Assert.False(File.Exists(file));
        }
    }

    /// <summary>
    /// A source that says no encoding of its own - one of ASCII alone, and a new one - takes a letter beyond ASCII in the one set its tree's builds name, which the answer says, and in UTF-8 where they name none; where they
    /// name several it is written in ASCII alone, and such a letter is refused with the sets named. What no build compiles is written in UTF-8 whatever they name, and a source in a set none is told of is not viewed or
    /// written over, with why.
    /// </summary>
    [Fact]
    public async Task ALetterBeyondAscii_IsWrittenInTheSetTheBuildsName_OrRefused()
    {
        using var tree = await new ClangResolverTests().CharsetTreeAsync([0xE9], "CP1252");
        var runtime = await OverCharsetsAsync(tree);
        const string InIts = ", in 'windows-1252', the character set its tree's builds name";
        const string Several = "the builds of its tree name several character sets, 'windows-1251', 'windows-1252'";

        Assert.EndsWith(InIts, (await Create("src/new.hpp", "// \u00e9\n")).Text, StringComparison.Ordinal);
        Assert.Equal(Held("// ", [0xE9], []), await Bytes("src/new.hpp"));
        Assert.DoesNotContain("character set", (await Create("src/plain.hpp", "// e\n")).Text, StringComparison.Ordinal);
        _ = await Create("notes.md", "\u00e9\n");
        Assert.Equal(Encoding.UTF8.GetBytes("\u00e9\n"), await Bytes("notes.md"));

        Assert.EndsWith(InIts, (await Call(runtime, AgentTools.InsertInFile, ("path", "src/plain.hpp"), ("line", 2), ("text", "// \u00e9"))).Text, StringComparison.Ordinal);
        Assert.Equal(Held("// e\n// ", [0xE9], []), await Bytes("src/plain.hpp"));

        ClangResolverTests.CompilesIn(tree, "y", "CP1251");
        var refused = await Create("src/other.hpp", "// a\n// \u00e9\n");
        Assert.False(refused.Ok);
        Assert.Contains($"line 2 holds '\u00e9' (U+00E9) of the text given, which is beyond ASCII, and {Several}", refused.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("on purpose", refused.Text, StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(tree.Tree, "src", "other.hpp")));
        Assert.True((await Create("src/other.hpp", "// a\n")).Ok);

        Assert.Contains(Several, (await View(runtime, "src/shop.hpp")).Text, StringComparison.Ordinal);
        // The refusal says how it is replaced on purpose, which does it.
        var over = await Create("src/shop.hpp", "// a\n");
        Assert.Contains(Several, over.Text, StringComparison.Ordinal);
        Assert.EndsWith(". Its letters could not be read, so it is not written over unseen: delete_file and then create_file replaces it on purpose", over.Text, StringComparison.Ordinal);
        Assert.Equal(ClangResolverTests.Shop([0xE9]), await Bytes("src/shop.hpp"));
        Assert.True((await Call(runtime, AgentTools.DeleteFile, ("path", "src/shop.hpp"))).Ok);
        Assert.True((await Create("src/shop.hpp", "// a\n")).Ok);
        Assert.Equal(Encoding.ASCII.GetBytes("// a\n"), await Bytes("src/shop.hpp"));

        Directory.Delete(Path.Combine(tree.Tree, "build", "y"), recursive: true);
        ClangResolverTests.CompilesIn(tree, "x", null);
        Assert.True((await Create("src/last.hpp", "// \u00e9\n")).Ok);
        Assert.Equal(Encoding.UTF8.GetBytes("// \u00e9\n"), await Bytes("src/last.hpp"));

        Task<AgentToolCallResult> Create(string path, string content) => Call(runtime, AgentTools.CreateFile, ("path", path), ("content", content), ("overwrite", true));

        Task<byte[]> Bytes(string path) => File.ReadAllBytesAsync(Path.Combine(tree.Tree, path), Token);
    }

    /// <summary>
    /// A page of a large C file after the first reads the page's own bytes and no more of the file, whether anything says a character set or not: that it is UTF-8 is told once while it stands as it did. One of another set is
    /// turned once, and its later pages read none of it.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ALaterPageOfALargeSource_ReadsItsOwnBytesAlone(bool inAnotherSet)
    {
        using var tree = await new ClangResolverTests().CharsetTreeAsync([0xE9], "CP1252");
        await tree.SyncAsync();
        var text = string.Concat(Enumerable.Range(1, 30_000).Select(line => $"// line {line} of a large source\n")) + "// \u00e9\n";
        var bytes = inAnotherSet ? Encoding.Latin1.GetBytes(text) : Encoding.UTF8.GetBytes(text);
        await File.WriteAllBytesAsync(Path.Combine(tree.Tree, "src", "large.c"), bytes, Token);
        var files = new LogReadOnTests.BytesRead(tree.Harness.FileSystem);
        var runtime = OverTree(tree, new AgentGraphSupport(CodebaseGraphToolTests.Tool(tree, await CodebaseGraphToolTests.QueriesAsync(tree))), files);

        var first = await Page(1);
        Assert.True(first.Ok, first.Text);
        Assert.InRange(files.Count, bytes.Length, long.MaxValue);
        files.Count = 0;
        var second = await Page(2);
        Assert.True(second.Ok, second.Text);
        Assert.InRange(files.Count, inAnotherSet ? 0 : 1, bytes.Length / 4);

        // Changed, it is read through again, and what it holds now is given.
        await File.WriteAllBytesAsync(Path.Combine(tree.Tree, "src", "large.c"), [.. Encoding.ASCII.GetBytes("// first now\n"), .. bytes], Token);
        Assert.Contains("// first now", (await Page(1)).Text, StringComparison.Ordinal);

        Task<AgentToolCallResult> Page(int page) => Call(runtime, AgentTools.ViewFile, ("path", "src/large.c"), ("page", page));
    }

    /// <summary>
    /// A call that reads several files reads what the builds say of their character set once, however many they are: a search, which reads each again for the declarations its hits stand in, and the graph's answers that give the lines
    /// of several files, their bodies and the lines that name a node.
    /// </summary>
    [Theory]
    [InlineData("search", "needle \u00e9")]
    [InlineData("{\"op\":\"body\",\"symbols\":[\"a\",\"b\",\"c\"]}", "return two();")]
    [InlineData("{\"op\":\"related\",\"symbol\":\"two\",\"relation\":\"callers\",\"path\":\"src\"}", "return two();")]
    public async Task ACallThatReadsSeveralFiles_AsksTheBuildsOfTheirCharacterSetOnce(string call, string holds)
    {
        using var tree = await new ClangResolverTests().CharsetTreeAsync([0xE9], "CP1252");

        foreach (var name in new[] { "a", "b", "c" })
        {
            await File.WriteAllBytesAsync(Path.Combine(tree.Tree, "src", $"{name}.hpp"), Held("// needle ", [0xE9], Encoding.ASCII.GetBytes($"#include \"shop.hpp\"\ninline int {name}() {{ return two(); }}\n")), Token);
        }

        await File.AppendAllTextAsync(Path.Combine(tree.Tree, "tests", "shop_test.cpp"), "#include \"../src/a.hpp\"\n#include \"../src/b.hpp\"\n#include \"../src/c.hpp\"\n", Token);
        await tree.SyncAsync();
        var asked = 0;
        var tool = CodebaseGraphToolTests.Tool(tree, await CodebaseGraphToolTests.QueriesAsync(tree), charsetsAsked: () => asked++);
        var text = call == "search"
            ? (await Call(OverTree(tree, new AgentGraphSupport(tool)), AgentTools.SearchFiles, ("pattern", holds), ("path", "src"))).Text
            : (await CodebaseGraphToolTests.AskAsync(tool, call)).Text;

        Assert.True(text.Split(holds).Length == 4, text);
        Assert.Equal(1, asked);
    }

    /// <summary>
    /// A C file no character set reads ends no search and no reading of a commit: the others' hits are given, and it is passed over, counted, or, where its first lines read, gives their hits and says why no set reads it further.
    /// </summary>
    /// <param name="second">The set a second build of the tree names; null where none of its builds names one.</param>
    /// <param name="why">Why no set reads the files.</param>
    [Theory]
    [InlineData(null, "no build of its tree names the character set it is written in")]
    [InlineData("CP1251", "the builds of its tree name several character sets, 'windows-1251', 'windows-1252'")]
    public async Task ASourceNoSetReads_EndsNoSearch(string? second, string why)
    {
        using var tree = await new ClangResolverTests().CharsetTreeAsync([(byte)'e'], second is null ? null : "CP1252");

        if (second is not null)
        {
            ClangResolverTests.CompilesIn(tree, "y", second);
        }

        await File.WriteAllBytesAsync(Path.Combine(tree.Tree, "src", "odd.c"), Held("// needle ", [0xE9], []), Token);
        await File.WriteAllBytesAsync(Path.Combine(tree.Tree, "src", "long.c"), Held("// needle\n" + string.Concat(Enumerable.Repeat("// more of it\n", 20_000)), [0xE9], []), Token);
        await File.WriteAllTextAsync(Path.Combine(tree.Tree, "src", "plain.c"), "// needle\n", Token);
        await tree.CommitAsync();
        var runtime = await OverCharsetsAsync(tree);

        foreach (var search in new[] { await Call(runtime, AgentTools.SearchFiles, ("pattern", "needle"), ("path", "src")), await Call(runtime, AgentTools.GitHistory, ("op", "grep"), ("commit", AtRef("HEAD")), ("pattern", "needle"), ("path", "src")) })
        {
            Assert.True(search.Ok, search.Text);
            Assert.Contains("src/long.c:1: // needle", search.Text, StringComparison.Ordinal);
            Assert.Contains("src/plain.c:1: // needle", search.Text, StringComparison.Ordinal);
            Assert.Contains("[1 file(s) passed over: binary, or no text this tool reads]", search.Text, StringComparison.Ordinal);
            Assert.Matches($"it stopped reading as text after its first hits, which are given: .+; {System.Text.RegularExpressions.Regex.Escape(why)}", search.Text);
        }

        var file = await Call(runtime, AgentTools.GitHistory, ("op", "file"), ("commit", AtRef("HEAD")), ("path", "src/odd.c"));
        Assert.False(file.Ok);
        Assert.Contains($"; {why}", file.Text, StringComparison.Ordinal);
    }

    /// <summary>A line that ends with <paramref name="letter"/>, after <paramref name="before"/>, and what follows it.</summary>
    private static byte[] Held(string before, byte[] letter, byte[] after) => [.. Encoding.ASCII.GetBytes(before), .. letter, (byte)'\n', .. after];

    /// <summary>A step's runtime over <paramref name="tree"/>, synced, with its graph's tool.</summary>
    private async Task<AgentToolRuntime> OverCharsetsAsync(CodebaseGraphTree tree)
    {
        await tree.SyncAsync();
        return OverTree(tree, new AgentGraphSupport(CodebaseGraphToolTests.Tool(tree, await CodebaseGraphToolTests.QueriesAsync(tree))));
    }
}
