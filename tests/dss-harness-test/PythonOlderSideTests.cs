namespace DssHarness.Tests;

/// <summary>A function of a module a test calls, bound by the real mypy.</summary>
internal sealed class PythonOlderSide : OlderSide
{
    /// <inheritdoc/>
    public override string Language => "python";

    /// <inheritdoc/>
    public override IReadOnlyList<(string Path, string Text)> Files =>
    [
        ("shop.py", Shop("def price(cents: int) -> int:\n    return cents\n\n\n")),
        ("test_shop.py", "import shop\n\n\ndef test_prices():\n    assert shop.price(1)\n\n\ndef test_keeps():\n    assert shop.kept()\n"),
    ];

    /// <inheritdoc/>
    public override string Changed => "shop.py";

    /// <inheritdoc/>
    public override (string Removed, string Renamed, string Retyped) Newer => (Shop(string.Empty), Shop("def cost(cents: int) -> int:\n    return cents\n\n\n"), Shop("def price(cents: str) -> str:\n    return cents\n\n\n"));

    /// <inheritdoc/>
    public override string Test => "test_shop.test_prices";

    /// <inheritdoc/>
    public override async Task<CodebaseGraphTree> TreeAsync((string Path, string Text)[] files)
    {
        var machine = new PythonTools.Machine(await PythonTools.WithAsync("mypy"), null);
        var tree = await CodebaseGraphTree.CreateAsync();

        foreach (var (path, text) in files)
        {
            tree.Write(path, text);
        }

        await tree.CommitAsync();
        _ = tree.Over([.. Core.Codebase.CodeGraphExtractors.OfThisBuild.All]).Resolving(machine.Resolver(tree));
        await tree.SyncAsync();
        return tree;
    }

    private static string Shop(string price) => $"{price}def kept() -> int:\n    return 1\n";
}
