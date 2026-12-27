using DssHarness.Core.Codebase;

namespace DssHarness.Tests;

/// <summary>A method of a PHP class a test calls on a value whose class its <c>new</c> says. No tool binds it: PHP is bound by its own rules, on either side.</summary>
internal sealed class PhpOlderSide : OlderSide
{
    /// <inheritdoc/>
    public override string Language => "php";

    /// <inheritdoc/>
    public override IReadOnlyList<(string Path, string Text)> Files =>
    [
        ("composer.json", "{ \"name\": \"acme/shop\", \"autoload\": { \"psr-4\": { \"Acme\\\\\": \"src/\" } } }\n"),
        ("phpunit.xml", "<phpunit>\n</phpunit>\n"),
        ("src/Shop.php", Shop("    public function price(int $cents): int { return $cents; }\n")),
        ("tests/ShopTest.php", "<?php\nuse Acme\\Shop;\nuse PHPUnit\\Framework\\TestCase;\n\nclass ShopTest extends TestCase\n{\n    public function testPrices(): void { $shop = new Shop(); $shop->price(1); }\n\n    public function testKeeps(): void { $shop = new Shop(); $shop->kept(); }\n}\n"),
    ];

    /// <inheritdoc/>
    public override string Changed => "src/Shop.php";

    /// <inheritdoc/>
    public override (string Removed, string Renamed, string Retyped) Newer => (Shop(string.Empty), Shop("    public function cost(int $cents): int { return $cents; }\n"), Shop("    public function price(string $cents): string { return $cents; }\n"));

    /// <inheritdoc/>
    public override string Test => "ShopTest.testPrices";

    /// <inheritdoc/>
    public override async Task<CodebaseGraphTree> TreeAsync((string Path, string Text)[] files)
    {
        var tree = await CodebaseGraphTree.CreateAsync();

        tree.Over([.. CodeGraphExtractors.OfThisBuild.All]);

        foreach (var (path, text) in files)
        {
            tree.Write(path, text);
        }

        await tree.CommitAsync();
        await tree.SyncAsync();
        return tree;
    }

    private static string Shop(string price) => $"<?php\nnamespace Acme;\n\nclass Shop\n{{\n{price}    public function kept(): int {{ return 1; }}\n}}\n";
}
