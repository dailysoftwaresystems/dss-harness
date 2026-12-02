using DssHarness.Core.Json;
using DssHarness.Core.Testing;
using DssHarness.Core.Testing.Affected;
using DssHarness.Core.Testing.Shards;

namespace DssHarness.Tests;

/// <summary>
/// Which of ctest's entries holds a test a change reaches, as ctest 4.3.2 listed a project of every kind of entry
/// (<c>fixtures/shards/ctest/programs-show-only.json</c>) and as its doctest program listed itself
/// (<c>doc-list.xml</c>): an entry's program is asked by the one strategy that knows its command, and says itself which
/// tests it holds; an entry no strategy knows makes every test a doubt.
/// </summary>
public sealed class CtestHoldingTests : IDisposable, IListsItsFixture<CtestShards>
{
    private readonly TempDirectory _temp = new();
    private readonly CtestShards _strategy = new();

    /// <inheritdoc/>
    public void Dispose() => _temp.Dispose();

    /// <summary>
    /// An entry whose command names no framework's own option - the bare program, as <c>add_test(NAME doc COMMAND
    /// doc_units)</c> declares it, which would run its tests if asked another framework's listing option - a script, one of
    /// another language, and one its framework's strategy would refuse (<c>--no-run</c>) are unknown, and the listing names
    /// each; with any of them, no entry is answered for any test - a doubt, so the leg runs whole, never a wrong pass. Each
    /// known command is asked once, by its own strategy's listing alone: two entries of one command and one directory share
    /// an answer.
    /// </summary>
    [Fact]
    public async Task An_entry_no_strategy_knows_makes_every_test_a_doubt()
    {
        var asked = new List<TestCommand>();
        var listing = await _strategy.ListAsync(Tests(ShardFixtures.Text("ctest", "programs-show-only.json"), asked), TestContext.Current.CancellationToken);

        Assert.Equal(
            [
                "4.3.2", $"{CtestShards.Unknown}doc", $"{CtestShards.Unknown}doc_no_run", $"{CtestShards.Unknown}plain", $"{CtestShards.Unknown}script",
                $"{CtestShards.Unknown}python",
            ],
            listing.About);
        Assert.Equal(["doc_one", "doc_none", "fails", "from_a_directory", "disabled", "will_fail"], Entries(listing.Programs.Keys));
        Assert.All(listing.Programs.Values, programs => Assert.IsType<DoctestShards>(Assert.Single(programs).Strategy));
        Assert.Equal(
            [
                "--test-case=in* --list-test-cases",
                "--test-case=matches_nothing --list-test-cases",
                "--test-case=fails --list-test-cases",
                "--test-case=adds --list-test-cases",
                "--test-case=adds --list-test-cases",
            ],
            asked.Skip(2).Select(command => string.Join(' ', command.Arguments.TakeWhile(argument => argument != "--reporters=xml"))));
        Assert.Empty(_strategy.Holding(listing, Doctest("adds")));
    }

    /// <summary>
    /// Where every entry's program is known, an entry holds a test where its program's own strategy says what it listed
    /// holds it - doctest's, by the test's name - and a test no program lists is held by none, which is a doubt. The entry
    /// is the capture's <c>doc</c>, given an option of doctest's own that chooses nothing (<c>--no-colors</c>), so its
    /// program lists itself as the capture shows.
    /// </summary>
    [Fact]
    public async Task An_entry_holds_a_test_where_its_programs_own_strategy_says_so()
    {
        var listing = await ((IListsItsFixture)this).ListedAsync(TestContext.Current.CancellationToken);

        Assert.Equal(["4.3.2"], listing.About);
        Assert.Equal(["doc"], _strategy.Holding(listing, Doctest("adds")).Select(unit => unit.Name));
        Assert.Equal(["doc"], _strategy.Holding(listing, Doctest("sizes", cases: true)).Select(unit => unit.Name));
        Assert.Empty(_strategy.Holding(listing, Doctest("is listed by no program")));
    }

    /// <inheritdoc/>
    /// <remarks>
    /// ctest lists the capture's <c>doc</c> entry alone, given doctest's <c>--no-colors</c>, and its program lists itself as
    /// its capture shows: the program is built of the fixture's project, wherever it is.
    /// </remarks>
    Task<TestListing> IListsItsFixture.ListedAsync(CancellationToken cancellationToken)
        => _strategy.ListAsync(Tests(Only(ShardFixtures.Text("ctest", "programs-show-only.json"), "doc"), []), cancellationToken);

    /// <inheritdoc/>
    IReadOnlyList<(string Path, string Text)> IListsItsFixture.Project => AffectedProjects.OnDisk(nameof(CtestShards));

    /// <summary>A graph test of doctest's of no suite the graph names.</summary>
    private static AffectedTest Doctest(string name, bool cases = false)
        => new($"units.cpp:{name}", name, "tests/units.cpp", 1, 2, ["doctest"]) { Name = name, Cases = cases };

    /// <summary>The entries of the capture among <paramref name="names"/>, in their order there.</summary>
    private static IEnumerable<string> Entries(IEnumerable<string> names)
    {
        string[] order = ["doc", "doc_one", "doc_none", "doc_no_run", "plain", "script", "fails", "python", "from_a_directory", "disabled", "will_fail"];

        return names.OrderBy(name => Array.IndexOf(order, name));
    }

    /// <summary>ctest's description of its entries with only the one named <paramref name="name"/> kept, given doctest's <c>--no-colors</c> as well.</summary>
    private static string Only(string described, string name)
    {
        var document = JsonDepth.ParseNode(described)!;
        var tests = document["tests"]!.AsArray();

        foreach (var entry in tests.Where(entry => entry!["name"]!.GetValue<string>() != name).ToList())
        {
            tests.Remove(entry);
        }

        tests.Single()!["command"]!.AsArray().Add("--no-colors");
        return document.ToJsonString();
    }

    /// <summary>
    /// ctest's leg, answering ctest as 4.3.2 did and the entries' doctest program as it listed itself, its listing written where
    /// it is asked to; every other command is no question it was measured to answer.
    /// </summary>
    private SplitTests Tests(string described, List<TestCommand> asked)
        => Shards.Tests(
            _temp.Path,
            Ctest.Program,
            _ => ["--test-dir", "build"],
            new Answers((command, _) =>
            {
                asked.Add(command);

                if (command.Program == Ctest.Program)
                {
                    return command.Arguments is ["--version"]
                        ? new ShardAnswer(0, "ctest version 4.3.2\n\nCMake suite maintained and supported by Kitware (kitware.com/cmake).\n", string.Empty)
                        : new ShardAnswer(0, described, string.Empty);
                }

                Assert.Equal("doc_units.exe", Path.GetFileName(command.Program));
                File.WriteAllText(command.Arguments.Single(argument => argument.StartsWith("--out=", StringComparison.Ordinal))["--out=".Length..], ShardFixtures.Text("ctest", "doc-list.xml"));

                return new ShardAnswer(0, string.Empty, string.Empty);
            }));
}
