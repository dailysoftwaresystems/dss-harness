using DssHarness.Core.Codebase;
using DssHarness.Core.Codebase.Languages;

namespace DssHarness.Tests;

/// <summary>A function of a Dart library a test calls.</summary>
internal sealed class DartOlderSide : OlderSide
{
    /// <inheritdoc/>
    public override string Language => DartExtractor.Name;

    /// <inheritdoc/>
    public override IReadOnlyList<(string Path, string Text)> Files =>
    [
        ("lib/shop.dart", Shop("int price(int cents) => cents;\n")),
        ("test/shop_test.dart", "import 'package:shop/shop.dart';\nimport 'package:test/test.dart';\n\nvoid main() {\n  test('prices', () { price(1); });\n  test('keeps', () { kept(); });\n}\n"),
    ];

    /// <inheritdoc/>
    public override string Changed => "lib/shop.dart";

    /// <inheritdoc/>
    public override (string Removed, string Renamed, string Retyped) Newer => (Shop(string.Empty), Shop("int cost(int cents) => cents;\n"), Shop("String price(String cents) => cents;\n"));

    /// <inheritdoc/>
    public override string Test => "test/shop_test.dart.main.'prices'";

    /// <inheritdoc/>
    public override string? Missing => DartTree.Missing(new HarnessFactory().ProcessRunner);

    /// <inheritdoc/>
    public override async Task<CodebaseGraphTree> TreeAsync((string Path, string Text)[] files)
    {
        var tree = await CodebaseGraphTree.CreateAsync();

        tree.Over([.. CodeGraphExtractors.OfThisBuild.All]);

        foreach (var (path, text) in files)
        {
            tree.Write(path, text);
        }

        tree.WithDart("shop");
        await tree.CommitAsync();
        await tree.SyncAsync();
        return tree;
    }

    private static string Shop(string price) => $"{price}int kept() => 1;\n";
}
