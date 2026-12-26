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

/// <summary>What a change of a Dart package's own files asks for, whose older side is bound with the packages as they are resolved now.</summary>
public sealed class DartOlderSideTests
{
    /// <summary>
    /// A package's <c>pubspec.yaml</c> changed asks for every test of the package, whatever its code names, so nothing is lost by the older side read with
    /// the packages of now; its <c>analysis_options.yaml</c>, which Dart reads as it runs a test nowhere, asks for none.
    /// </summary>
    [Theory]
    [InlineData("pubspec.yaml", "name: shop\nversion: 2.0.0\nenvironment: {sdk: ^3.5.0}\n", "test/shop_test.dart.main test/shop_test.dart.main.'keeps' test/shop_test.dart.main.'prices'")]
    [InlineData("analysis_options.yaml", "analyzer:\n  enable-experiment: [macros]\n", "")]
    public async Task APackagesOwnFileChanged_AsksForItsTests_WhereItSaysHowTheyRun(string path, string text, string tests)
    {
        var side = new DartOlderSide();
        Assert.SkipUnless(side.Missing is null, side.Missing ?? string.Empty);
        using var tree = await side.TreeAsync([.. side.Files, ("analysis_options.yaml", "analyzer:\n")]);
        tree.Write(path, text);

        var answer = (await OlderSideTests.AskAsync(tree, path)).Answer;

        Assert.Empty(answer.Lacking);
        Assert.Equal(tests, string.Join(' ', answer.Tests.Select(reached => reached.Test.Qualified).Order(StringComparer.Ordinal)));
    }

    /// <summary>
    /// A language taken away with its translations, and a configuration of them taken away beside a change of code, leave the older side bound: the test that named what is gone is
    /// chosen, whose file no change touched. Red where what the change deleted is opened as though it stood, and what the change reaches is not known.
    /// </summary>
    [Theory]
    [InlineData("lib/words/words_fr.arb", "lib/words/words_fr.dart", "greets")]
    [InlineData("l10n.yaml", "lib/shop.dart", "prices")]
    public async Task ATranslationOrItsConfigurationTakenAway_LeavesTheOlderSideBound(string gone, string changed, string test)
    {
        var side = new DartOlderSide();

        if (side.Missing is { } missing)
        {
            BuildTools.LacksRunner(missing);
        }

        using var tree = await side.TreeAsync(
        [
            .. side.Files,
            ("l10n.yaml", "arb-dir: lib/words\ntemplate-arb-file: words_en.arb\noutput-localization-file: words.dart\n"),
            ("lib/words/words_en.arb", "{\"title\": \"Shop\"}\n"),
            ("lib/words/words_fr.arb", "{\"title\": \"Magasin\"}\n"),
            ("lib/words/words_en.dart", "String title() => 'Shop';\n"),
            ("lib/words/words_fr.dart", "String title() => 'Magasin';\n"),
            ("test/words_test.dart", "import 'package:shop/words/words_fr.dart';\nimport 'package:test/test.dart';\n\nvoid main() {\n  test('greets', () { title(); });\n}\n"),
        ]);
        File.Delete(Path.Combine(tree.Tree, gone));

        if (changed == side.Changed)
        {
            tree.Write(changed, side.Newer.Removed);
        }
        else
        {
            File.Delete(Path.Combine(tree.Tree, changed));
        }

        var answer = (await OlderSideTests.AskAsync(tree, gone, changed)).Answer;

        Assert.Empty(answer.Lacking);
        Assert.Contains(answer.Tests, reached => reached.Test.Qualified.EndsWith($".'{test}'", StringComparison.Ordinal));
    }
}
