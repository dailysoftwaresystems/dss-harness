namespace DssHarness.Tests;

/// <summary>
/// A header a C++ test takes in, whose tests clang reads as a build of the tree compiles them: the test calls what the header declares while it does, and a
/// template of its own once it does not, so its file compiles on either side.
/// </summary>
internal abstract class ClangOlderSide : OlderSide
{
    /// <summary>The file of the tests.</summary>
    protected const string Tests = "tests/shop_test.cpp";

    /// <summary>How the header's language writes a function each file that takes it in has.</summary>
    protected abstract string Inline { get; }

    /// <inheritdoc/>
    public override IReadOnlyList<(string Path, string Text)> Files =>
    [
        (Changed, Shop($"{Inline} int price(int cents) {{ return cents; }}\n")),
        (Tests, $"#include <gtest/gtest.h>\n#include \"../{Changed}\"\n\ntemplate <class T> int price(T) {{ return 1; }}\n\nTEST(Shop, Prices) {{ EXPECT_EQ(1, price(1)); }}\n\nTEST(Shop, Keeps) {{ EXPECT_EQ(1, kept()); }}\n"),
    ];

    /// <inheritdoc/>
    public override (string Removed, string Renamed, string Retyped) Newer => (
        Shop(string.Empty),
        Shop($"{Inline} int cost(int cents) {{ return cents; }}\n"),
        Shop($"{Inline} long price(long cents) {{ return cents; }}\n"));

    /// <inheritdoc/>
    public override string Test => "Shop.Prices";

    /// <inheritdoc/>
    public override string? Missing => ClangReadersTests.FoundAsync().GetAwaiter().GetResult() is null ? ClangReadersTests.Missing : null;

    /// <inheritdoc/>
    public override async Task<CodebaseGraphTree> TreeAsync((string Path, string Text)[] files)
    {
        var tree = await CodebaseGraphTree.CreateAsync();
        tree.Over([.. Core.Codebase.CodeGraphExtractors.OfThisBuild.All]).Resolving(ClangTrees.Resolver(await ClangReadersTests.FoundAsync()));

        foreach (var (path, text) in files.Append((".gitignore", "build/\n")))
        {
            tree.Write(path, text);
        }

        foreach (var (path, text) in ClangFrameworks.Headers)
        {
            tree.Write($"build/frameworks/{path}", text);
        }

        await tree.CommitAsync();
        tree.Write($"{ClangTrees.Build}/compile_commands.json", ClangTrees.CompilesOf(tree.Tree, (Tests, ["-isystem", Path.Combine(tree.Tree, "build", "frameworks")])));
        await tree.SyncAsync();
        return tree;
    }

    private string Shop(string price) => $"{price}{Inline} int kept(void) {{ return 1; }}\n";
}

/// <summary>An inline function of a header of C++'s.</summary>
internal sealed class CppOlderSide : ClangOlderSide
{
    /// <inheritdoc/>
    public override string Language => "cpp";

    /// <inheritdoc/>
    public override string Changed => "src/shop.hpp";

    /// <inheritdoc/>
    protected override string Inline => "inline";
}

/// <summary>A function of a header of C's, which a test of C++ calls: C has no framework whose tests are told.</summary>
internal sealed class COlderSide : ClangOlderSide
{
    /// <inheritdoc/>
    public override string Language => "c";

    /// <inheritdoc/>
    public override string Changed => "src/shop.h";

    /// <inheritdoc/>
    protected override string Inline => "static inline";
}

/// <summary>An inline function of a header of C++'s that a place of another header comes to through an instance of a template alone.</summary>
internal sealed class CppInstanceOlderSide : ClangOlderSide
{
    /// <inheritdoc/>
    public override string Language => "cpp";

    /// <inheritdoc/>
    public override string Name => "cpp, through an instance";

    /// <inheritdoc/>
    public override string Changed => "src/shop.hpp";

    /// <inheritdoc/>
    protected override string Inline => "inline";

    /// <inheritdoc/>
    public override IReadOnlyList<(string Path, string Text)> Files =>
    [
        .. base.Files.Where(file => file.Path == Changed),
        ("src/place.hpp", "#pragma once\n#include \"shop.hpp\"\ntemplate <class T> int price(T) { return 1; }\ntemplate <class T> int shown(T of) { return price(of); }\ninline int place() { return shown(1); }\n"),
        (Tests, "#include <gtest/gtest.h>\n#include \"../src/place.hpp\"\n\nTEST(Shop, Prices) { EXPECT_EQ(1, place()); }\n\nTEST(Shop, Keeps) { EXPECT_EQ(1, kept()); }\n"),
    ];
}
