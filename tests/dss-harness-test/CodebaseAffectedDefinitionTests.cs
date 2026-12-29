using DssHarness.Core.Codebase;
using DssHarness.Core.Codebase.Languages;

namespace DssHarness.Tests;

/// <summary>
/// What a change affects where several files each define one name, as two programs of a tree may in C and C++: one node of
/// the graph, and a definition each program holds, a reference being its own file's where that file holds one.
/// </summary>
public sealed class CodebaseAffectedDefinitionTests
{
    private const string Check = "c:check";
    private const string One = "tests/t1.c";
    private const string Two = "tests/t2.c";

    /// <summary>Two programs that each define a <c>check</c> and a <c>main</c>, the first's alone calling the library.</summary>
    private static readonly (string Path, string Text)[] Programs =
    [
        ("src/calc.h", "int clamp(int value);\n"),
        ("src/calc.c", "#include \"calc.h\"\nint clamp(int value) { return value > 9 ? 9 : value; }\n"),
        (One, "#include \"../src/calc.h\"\nint check(void) { return clamp(12) == 9; }\nint main(void) { return check() ? 0 : 1; }\n"),
        (Two, "int check(void) { return 1; }\nint main(void) { return check() ? 0 : 1; }\n"),
    ];

    /// <summary>A file that defines no <c>check</c> and calls one, with a <c>main</c> that comes to it: of either program.</summary>
    private static readonly (string Path, string Text)[] Shared =
    [
        .. Programs,
        ("tests/check.h", "int check(void);\n"),
        ("tests/shared.c", "#include \"check.h\"\nint shared(void) { return check(); }\n"),
        ("tests/t3.c", "int shared(void);\nint main(void) { return shared(); }\n"),
    ];

    /// <summary>A change of one definition comes to its own file's program, whichever it is; one of the library, to the program whose definition calls it.</summary>
    [Theory]
    [InlineData(One, Check, One)]
    [InlineData(Two, Check, Two)]
    [InlineData("src/calc.c", "c:clamp", One)]
    public void AChangeOfOneDefinition_ComesToItsOwnProgramAlone(string path, string id, string reached)
        => Assert.Equal([reached], Files(AffectedTree.Of(Programs).Affected(path, id)));

    /// <summary>A change of a file whole is of the definition it holds, and of no other file's.</summary>
    [Fact]
    public void AChangeOfAFileWhole_IsOfTheDefinitionItHolds()
        => Assert.Equal([Two], Files(AffectedTree.Of(Programs).Affected(Two)));

    /// <summary>The way names each definition with its file, as two of one name would read alike.</summary>
    [Fact]
    public void TheWay_NamesTheFileOfEachDefinition()
    {
        var affected = AffectedTree.Of(Programs).Affected("src/calc.c", "c:clamp");

        Assert.Equal(["clamp changed", $"check in {One} calls clamp", $"main calls check in {One}"], AffectedTree.Said(Assert.Single(affected.Files).Way));
        Assert.Equal([$"check in {Two} changed", $"main calls check in {Two}"], AffectedTree.Said(Assert.Single(AffectedTree.Of(Programs).Affected(Two, Check).Files).Way));
    }

    /// <summary>
    /// A call from a file that defines none is any definition's, for the program it is built into says which and no file
    /// does: a change of each comes to it, and the way says how many define it; a file that defines its own is not come to.
    /// </summary>
    [Theory]
    [InlineData(One)]
    [InlineData(Two)]
    public void ACallFromAFileThatDefinesNone_IsAnyDefinitions_AndSaysSo(string changed)
    {
        var affected = AffectedTree.Of(Shared).Affected(changed, Check);

        Assert.Equal([changed, "tests/t3.c"], Files(affected));
        Assert.Equal(
            [$"check in {changed} changed", $"shared calls check in {changed}, one of 2 files that define it", "main calls shared"],
            AffectedTree.Said(affected.Files.Single(file => file.Path == "tests/t3.c").Way));
    }

    /// <summary>A change of what only declares the name is of every definition.</summary>
    [Fact]
    public void AChangeOfThePrototype_IsOfEveryDefinition()
        => Assert.Equal([One, Two, "tests/t3.c"], Files(AffectedTree.Of(Shared).Affected("tests/check.h", Check)));

    /// <summary>
    /// A file that declares the name before it defines it: its own calls are bound to its own definition, and what declares it
    /// there is of that one alone.
    /// </summary>
    [Fact]
    public void ADefinitionDeclaredBeforeItInItsFile_IsItsOwnFilesAll()
    {
        var tree = AffectedTree.Of(
            (One, "int check(void);\nint main(void) { return check(); }\nint check(void) { return 1; }\n"),
            (Two, "int check(void) { return 1; }\nint main(void) { return check(); }\n"));

        Assert.Equal([One], Files(tree.Affected(One, Check)));
        Assert.Equal([One], Files(tree.Affected(One, "c:check~2")));
        Assert.Equal([Two], Files(tree.Affected(Two, Check)));
    }

    /// <summary>A definition that is weak, or stands under a condition, may give way to another file's: its own file's call is any definition's.</summary>
    [Theory]
    [InlineData("__attribute__((weak)) int check(void) { return 1; }\n")]
    [InlineData("int check(void);\n#ifdef OWN_CHECK\nint check(void) { return 1; }\n#endif\n")]
    public void ADefinitionThatMayGiveWay_LeavesItsOwnFilesCallAnyDefinitions(string definition)
    {
        var tree = AffectedTree.Of((One, definition + "int main(void) { return check(); }\n"), (Two, "int check(void) { return 2; }\nint main(void) { return check(); }\n"));

        Assert.Equal([One, Two], Files(tree.Affected(Two, Check)));
        Assert.Equal([One], Files(tree.Affected(One, Check)));
    }

    /// <summary>A C++ function is told by its parameters too, and a variable two programs each define as a function is.</summary>
    [Fact]
    public void ACppFunction_AndAVariable_AreEachFilesOwn()
    {
        var tree = AffectedTree.Of(
            ("tests/a.cpp", "int limit = 1;\nint check(int value) { return value; }\nint main() { return check(limit); }\n"),
            ("tests/b.cpp", "int limit = 2;\nint check(int value) { return value; }\nint main() { return check(limit); }\n"));

        Assert.Equal(["tests/a.cpp"], Files(tree.Affected("tests/a.cpp", "cpp:check(int)")));
        Assert.Equal(["tests/b.cpp"], Files(tree.Affected("tests/b.cpp", "cpp:check(int)")));
        Assert.Equal(["tests/b.cpp"], Files(tree.Affected("tests/b.cpp", "cpp:limit")));
    }

    /// <summary>
    /// A definition a change takes out, or adds beside another file's, is that file's: the other's program is not come to.
    /// </summary>
    [Fact]
    public void ADefinitionTakenOutOrAdded_IsItsOwnFiles()
    {
        var before = AffectedTree.Of(Shared);
        var without = before.With((Two, "int main(void) { return 0; }\n"));
        var change = new GraphAffecting(Two) { Id = Check };

        // What called the one taken out is come to: its own file's main, and the file that defines none, which may have been bound to it.
        Assert.Equal([Two, "tests/t3.c"], Files(without.AffectedSince(before, change)));
        Assert.Equal([Two, "tests/t3.c"], Files(before.AffectedSince(without, change)));
    }

    /// <summary>The <c>node</c> answer names each file that defines what it is asked of; one a single file defines says none.</summary>
    [Fact]
    public async Task TheNodeAnswer_NamesEachFileThatDefinesIt()
    {
        using var tree = await CodebaseGraphTree.CreateAsync();
        tree.Over(new CExtractor(), new ListedExtractor());

        foreach (var (path, text) in Programs)
        {
            tree.Write(path, text);
        }

        await tree.CommitAsync();
        await tree.SyncAsync();
        var tool = CodebaseGraphToolTests.Tool(tree, await CodebaseGraphToolTests.QueriesAsync(tree));

        var check = (await CodebaseGraphToolTests.AskAsync(tool, """{"op":"node","symbol":"check"}""")).Text;

        Assert.Contains("defined in 2 file(s), each a definition of its own", check, StringComparison.Ordinal);
        Assert.Contains($"\n  {One}:2-2\n  {Two}:1-1", check, StringComparison.Ordinal);
        Assert.DoesNotContain("each a definition of its own", (await CodebaseGraphToolTests.AskAsync(tool, """{"op":"node","symbol":"clamp"}""")).Text, StringComparison.Ordinal);
    }

    /// <summary>However many files define one name and call it, and however many that define none do, what a change of one comes to is told in work linear in them.</summary>
    [Fact]
    public void HoweverManyFilesDefineOneName_TheWorkIsLinearInThem()
        => LinearWork.Holds(
            size =>
            {
                var tree = AffectedTree.Of(
                [
                    ("src/calc.c", "int clamp(int value) { return value; }\n"),
                    ("tests/check.h", "int check(void);\nint clamp(int value);\n"),
                    .. Enumerable.Range(0, size).SelectMany(at => new[]
                    {
                        ($"tests/t{at}.c", $"#include \"check.h\"\n{new string('\n', at)}int check(void) {{ return clamp({at}); }}\nint main(void) {{ return check(); }}\n"),
                        ($"tests/u{at}.c", $"#include \"check.h\"\nint main(void) {{ return check(); }}\n"),
                    }),
                ]);

                return () => Assert.Equal(size * 2, tree.Affected("src/calc.c", "c:clamp").Files.Count);
            },
            100,
            "what a change comes to through a name many files define");

    /// <summary>However many files declare one type with a field that points to another, what a change of the other comes to is told in work linear in them: whether each part of the field lies by it is asked once.</summary>
    [Theory]
    [InlineData("struct node { struct list *next; };", 0)]
    [InlineData("struct node { struct list next; };", 1)]
    public void HoweverManyFilesDeclareOneType_TheWorkIsLinearInThem(string node, int each)
        => LinearWork.Holds(
            size =>
            {
                var tree = AffectedTree.Of(
                [
                    ("src/list.h", "struct list { int size; };\n"),
                    .. Enumerable.Range(0, size).Select(at => ($"tests/t{at}.c", $"#include \"../src/list.h\"\n{node}\nint main(void) {{ struct node one; return sizeof(one); }}\n")),
                ]);

                return () => Assert.Equal(size * each, tree.Affected("src/list.h", "c:list").Files.Count(file => file.Path.StartsWith("tests/", StringComparison.Ordinal)));
            },
            100,
            "what a type comes to through a field many files declare");

    /// <summary>The files the changes come to where a program begins, in order.</summary>
    private static IReadOnlyList<string> Files(CodebaseAffected affected) => [.. affected.Files.Where(file => file.Begins).Select(file => file.Path).Order(StringComparer.Ordinal)];
}
