using System.Text;
using DssHarness.Core.Platform;
using DssHarness.Core.Results;
using DssHarness.Core.Testing;
using DssHarness.Core.Testing.Shards;

namespace DssHarness.Tests;

/// <summary>
/// How a ctest entry's own xUnit.net filter is read of its program's one listing: as xUnit.net's own runner reads and
/// matches it, ported from 4.0.2 (<see cref="XunitFilter"/>).
/// </summary>
public sealed class XunitFilterTests : IDisposable
{
    /// <summary>
    /// Six tests as xUnit's runner lists them (<c>-list full/json</c>): two namespaces and none, a nested class, traits, and a
    /// display name of its own and one of a theory's row.
    /// </summary>
    private const string Listed = """
        [{"Assembly":"/work/bin/Tests.dll","DisplayName":"Shop.Cart.Adds","ID":"1","Class":"Shop.Cart","Method":"Adds","Explicit":false,"Traits":{"Category":["Fast"]}},
        {"Assembly":"/work/bin/Tests.dll","DisplayName":"Shop.Cart.Removes","ID":"2","Class":"Shop.Cart","Method":"Removes","Explicit":false},
        {"Assembly":"/work/bin/Tests.dll","DisplayName":"Shop.Cart+Line.Totals","ID":"3","Class":"Shop.Cart+Line","Method":"Totals","Explicit":false,"Traits":{"Category":["Fast","Slow"]}},
        {"Assembly":"/work/bin/Tests.dll","DisplayName":"prints an invoice","ID":"4","Class":"Shop.Billing.Invoice","Method":"Prints","Explicit":false,"Traits":{"Owner":["Ann"]}},
        {"Assembly":"/work/bin/Tests.dll","DisplayName":"Global.Runs","ID":"5","Class":"Global","Method":"Runs","Explicit":false},
        {"Assembly":"/work/bin/Tests.dll","DisplayName":"Other.Ledger.Adds(amount: 2)","ID":"6","Class":"Other.Ledger","Method":"Adds","Explicit":false,"Traits":{"Category":["Slow"]}}]
        """;

    /// <summary>Every class of <see cref="Listed"/>.</summary>
    private const string Every = "Global Other.Ledger Shop.Billing.Invoice Shop.Cart Shop.Cart+Line";

    private readonly TempDirectory _temp = new();

    /// <inheritdoc/>
    public void Dispose() => _temp.Dispose();

    /// <summary>
    /// A ctest entry's own filters are taken off its program with their values, as its runner pairs an option and its value -
    /// the next argument, unless it begins with a dash - the names read ignoring case, the hidden <c>-no</c> spellings among
    /// them, and a seed and a file of configuration before them kept; its report is taken off too, with its file, which no
    /// listing writes; the ids of tests are taken off as filters are. None is taken off where the entry gives its tests as xUnit serialized them or by a VSTest
    /// filter, or its file of arguments cannot be read or stands beside others, or reads the testing platform's command line: those are not read here.
    /// </summary>
    [Theory]
    [InlineData("suite|-class|A.B|-noLogo", "suite -noLogo")]
    [InlineData("suite|-class|A.B|-trx|/elsewhere/a.trx|-noLogo|-result-trx|b.trx", "suite -noLogo")]
    [InlineData("suite|:12|my.json|-CLASS|A|-trait-|x=y|-parallelMode|none", "suite :12 my.json -parallelMode none")]
    [InlineData("dotnet|bin/T.dll|-method|A.B.C|-explicit|on", "dotnet bin/T.dll -explicit on")]
    [InlineData("suite|-class|-noLogo", "suite -noLogo")]
    [InlineData("suite|-filter|/*/A|-displayName-|x|-notrait|a=b|-nomethod|M|-noclass|C|-nonamespace|N", "suite")]
    [InlineData("suite|-id|x|-noLogo|-ID|-y", "suite -noLogo")]
    [InlineData("suite|-RUN|x", null)]
    [InlineData("suite|-filterVSTest|FullyQualifiedName=A", null)]
    [InlineData("suite|@@|gone.txt", null)]
    [InlineData("suite|-noLogo|@@|gone.txt", null)]
    [InlineData("suite|--filter-class|A", null)]
    public void An_entrys_filters_are_taken_off_its_program(string command, string? unfiltered)
    {
        IReadsItsFilter reads = new XunitShards();

        Assert.Equal(unfiltered, reads.Unfiltered(Tests(command)) is { } made ? string.Join(' ', [made.Program, .. made.Arguments]) : null);
    }

    /// <summary>
    /// The program is asked which xUnit it runs on and is listed once, as JSON, its filters taken off: the listing's units
    /// are its classes, and what it says beside them is the JSON.
    /// </summary>
    [Fact]
    public async Task A_program_is_listed_once()
    {
        IReadsItsFilter reads = new XunitShards();
        var answers = Answer(Listed, "4.0.2");
        var listing = await reads.ProgramAsync(Tests("suite|-noLogo", answers), TestContext.Current.CancellationToken);

        Assert.Equal([["-assemblyInfo"], ["-noLogo", "-list", "full/json"]], answers.Asked.Select(command => command.Arguments));
        Assert.Equal(Every.Split(' '), listing.Units.Select(unit => unit.Name).Order(StringComparer.Ordinal));
        Assert.Equal([Listed], listing.About);
    }

    /// <summary>
    /// Each filter xUnit.net's runner documents in its help - a class by its whole name, a nested one after a <c>+</c>, a
    /// method with its class, a namespace, a trait as <c>name=value</c>, a display name, each with <c>*</c> at its start, its
    /// end or both and ignoring case; several of one option choosing what any does, of several options what all do, and
    /// each exclusion leaving out what it matches - and its query language, <c>/assembly/namespace/class/method[trait]</c>
    /// with <c>!</c>, <c>|</c>, <c>&amp;</c> and parentheses, several queries choosing what any does, chooses the classes
    /// of the tests its runner would run. A trait's brackets begin a segment of their own, as its parser reads them.
    /// <c>&amp;#x</c>, hexadecimal digits and <c>;</c> stand for the character they
    /// number, read again until none is left; a seed and a file of configuration may stand first, and other options among
    /// the filters.
    /// </summary>
    [Theory]
    [InlineData("-class~Shop.Cart", "Shop.Cart")]
    [InlineData("-class~shop.CART", "Shop.Cart")]
    [InlineData("-class~Shop.Cart+Line", "Shop.Cart+Line")]
    [InlineData("-class~Shop.Cart*", "Shop.Cart Shop.Cart+Line")]
    [InlineData("-class~*Invoice", "Shop.Billing.Invoice")]
    [InlineData("-class~*cart*", "Shop.Cart Shop.Cart+Line")]
    [InlineData("-class~Shop.Cart~-class~Global", "Global Shop.Cart")]
    [InlineData("-class-~Shop.Cart", "Global Other.Ledger Shop.Billing.Invoice Shop.Cart+Line")]
    [InlineData("-class-~Shop.Cart~-class-~Global", "Other.Ledger Shop.Billing.Invoice Shop.Cart+Line")]
    [InlineData("-noclass~Shop*", "Global Other.Ledger")]
    [InlineData("-method~Shop.Cart.Adds", "Shop.Cart")]
    [InlineData("-method~*.Adds", "Other.Ledger Shop.Cart")]
    [InlineData("-method-~*.Adds", "Global Shop.Billing.Invoice Shop.Cart Shop.Cart+Line")]
    [InlineData("-namespace~Shop", "Shop.Cart Shop.Cart+Line")]
    [InlineData("-namespace~Shop*", "Shop.Billing.Invoice Shop.Cart Shop.Cart+Line")]
    [InlineData("-namespace-~Shop*", "Global Other.Ledger")]
    [InlineData("-trait~Category=Fast", "Shop.Cart Shop.Cart+Line")]
    [InlineData("-trait~category=FAST", "Shop.Cart Shop.Cart+Line")]
    [InlineData("-trait~Category=S*", "Other.Ledger Shop.Cart+Line")]
    [InlineData("-trait~*=Ann", "Shop.Billing.Invoice")]
    [InlineData("-trait-~Category=Fast", "Global Other.Ledger Shop.Billing.Invoice Shop.Cart")]
    [InlineData("-namespace~Shop*~-trait~Category=Slow", "Shop.Cart+Line")]
    [InlineData("-displayName~prints*", "Shop.Billing.Invoice")]
    [InlineData("-displayName-~*(amount: 2)", "Global Shop.Billing.Invoice Shop.Cart Shop.Cart+Line")]
    [InlineData("-filter~/*/Shop/*/*", "Shop.Cart Shop.Cart+Line")]
    [InlineData("-filter~/*/*/Cart+Line", "Shop.Cart+Line")]
    [InlineData("-filter~/*/*/*/Adds", "Other.Ledger Shop.Cart")]
    [InlineData("-filter~/Tests", Every)]
    [InlineData("-filter~/Other", "")]
    [InlineData("-filter~//Shop", "Shop.Cart Shop.Cart+Line")]
    [InlineData("-filter~/*/*/*/*/[Category=Fast]", "Shop.Cart Shop.Cart+Line")]
    [InlineData("-filter~/*/*/*/*/[Category!=Fast]", "Global Other.Ledger Shop.Billing.Invoice Shop.Cart")]
    [InlineData("-filter~/*/Shop/*/*/[Category=Slow]", "Shop.Cart+Line")]
    [InlineData("-filter~/[(Category=Slow)|(Owner=Ann)]", "Other.Ledger Shop.Billing.Invoice Shop.Cart+Line")]
    [InlineData("-filter~/*/*/*/(Adds)|(Runs)", "Global Other.Ledger Shop.Cart")]
    [InlineData("-filter~/*/*/*/!Adds", "Global Shop.Billing.Invoice Shop.Cart Shop.Cart+Line")]
    [InlineData("-filter~/*/Shop/(Cart*)&(!Cart+Line)", "Shop.Cart")]
    [InlineData("-filter~/*/Shop/*/*~-filter~/*/*/*/Runs", "Global Shop.Cart Shop.Cart+Line")]
    [InlineData("-class~Shop.Cart&#x2B;Line", "Shop.Cart+Line")]
    [InlineData("-class~Shop&#x2e;Cart", "Shop.Cart")]
    [InlineData("-class~Shop.Cart&#x26;#x2B;Line", "Shop.Cart+Line")]
    [InlineData("-class~Shop.Cart&#x2B&#x3B;Line", "Shop.Cart+Line")]
    [InlineData("-CLASS~Shop.Cart", "Shop.Cart")]
    [InlineData(":5~config.json~-class~Global", "Global")]
    [InlineData("-noLogo~-class~Global", "Global")]
    [InlineData("-id~1", "Shop.Cart")]
    [InlineData("-id~3~-ID~6~-id~none", "Other.Ledger Shop.Cart+Line")]
    [InlineData("-id~1~-id~5~-class~Shop*", "Shop.Cart")]
    [InlineData("-id~1~-filter~/*/*/*/Runs", "")]
    [InlineData("-id~none", "")]
    [InlineData("", Every)]
    public async Task Each_filter_xunits_help_shows_chooses_what_its_runner_runs(string args, string chosen)
        => Assert.Equal(chosen.Split(' ', StringSplitOptions.RemoveEmptyEntries), (await ChooserAsync())(Entry(args))!.Order(StringComparer.Ordinal));

    /// <summary>
    /// A filter its runner refuses - queries beside other filters, a trait that is no <c>name=value</c>, a misplaced or lone
    /// wildcard, a missing value, a query that does not begin with <c>/</c>, has too many segments, mixes <c>|</c> and
    /// <c>&amp;</c>, negates every test, leaves a bracket open or joins what is not in parentheses - is not read here, and
    /// neither is a segment that holds a <c>[</c> after its start, which 4.0.2's parser reads as part of a name and its help
    /// as a trait's after a method's name, a pattern beyond ASCII, a choice by tests xUnit serialized or by a VSTest filter, a file of
    /// arguments that is not there or stands beside others, nor the testing platform's filter options: the entry lists itself by its own command, and fails where its
    /// runner refuses it.
    /// </summary>
    [Theory]
    [InlineData("-class~Shop.Cart~-filter~/*")]
    [InlineData("-trait~Category")]
    [InlineData("-trait~a=b=c")]
    [InlineData("-class~**")]
    [InlineData("-class~Sh*op")]
    [InlineData("-class")]
    [InlineData("-class~-noLogo")]
    [InlineData("-filter~Shop")]
    [InlineData("-filter~/a/b/c/d/e")]
    [InlineData("-filter~/*/*/*/(Adds)|(Runs)&(Prints)")]
    [InlineData("-filter~/*/*/*/(Adds)|Runs")]
    [InlineData("-filter~/*/*/*/(Adds)|xRuns)")]
    [InlineData("-filter~/*/*/*/!*")]
    [InlineData("-filter~/[Category=Slow")]
    [InlineData("-filter~/*/*/*/*[Category=Fast]")]
    [InlineData("-filter~/*/*/*/(Adds)|(Runs[Category=Fast])")]
    [InlineData("-class~Café")]
    [InlineData("-class~Caf&#xE9;")]
    [InlineData("-id")]
    [InlineData("-run~1")]
    [InlineData("-filterVSTest~FullyQualifiedName=Shop.Cart.Adds")]
    [InlineData("@@~gone.txt")]
    [InlineData("-class~Shop.Cart~@@~gone.txt")]
    [InlineData("--filter-class~Shop.Cart")]
    public async Task A_filter_its_runner_refuses_or_not_read_here_is_not_read(string args)
        => Assert.Null((await ChooserAsync())(Entry(args)));

    /// <summary>
    /// An entry that gives its program a file of arguments is known by what the file holds, as its runner reads it - a line each, its blanks cut, an empty one passed over, from where the entry starts - and its filters are
    /// read of it; so is one that gives its tests by their ids alone, which are SHA-256 digests: another program's <c>-id</c> is not taken for xUnit's.
    /// </summary>
    [Fact]
    public async Task An_entrys_file_of_arguments_and_its_ids_are_read_as_its_runner_reads_them()
    {
        var strategy = new XunitShards();
        var id = new string('a', 64);
        var file = Entry("@@~sub/args.txt");

        _temp.WriteFile("sub/args.txt", "  -noLogo\r\n\r\n-class \n Shop.Cart\n");

        Assert.True(strategy.Matches(file));
        Assert.Equal(["-noLogo"], ((IReadsItsFilter)strategy).Unfiltered(file)!.Arguments);
        Assert.Equal(["Shop.Cart"], (await ChooserAsync())(file)!);
        Assert.False(strategy.Matches(Entry("@@~gone.txt")));

        _temp.WriteFile("sub/args.txt", "--port\n80\n");

        Assert.False(strategy.Matches(file));
        Assert.True(strategy.Matches(Entry($"-id~{id}")));
        Assert.False(strategy.Matches(Entry("-id~7")));
        Assert.False(strategy.Matches(Entry($"--name~{id}")));
        Assert.Equal(["Shop.Cart"], (await ChooserAsync(Listed.Replace("\"ID\":\"1\"", $"\"ID\":\"{id}\"", StringComparison.Ordinal)))(Entry($"-id~{id}"))!);
    }

    /// <summary>A program on an xUnit older than the least is asked no listing: it is refused, naming the least, so its entry is known to none.</summary>
    [Theory]
    [InlineData("3.2.2", "3.2.2")]
    [InlineData("3.0.0-pre.1+abc", "3.0.0")]
    public async Task A_program_of_an_older_xunit_is_refused(string version, string said)
        => Assert.Equal(
            $"'suite' runs on xUnit v3 {said}, and 4.0 is the least whose own runner is asked: give its project xunit.v3 4.0 or a later one. No test was run.",
            (await Assert.ThrowsAsync<HarnessException>(() => ChooserAsync(version: version))).Message);

    /// <summary>
    /// A query's assembly is the file its runner names it by, without <c>.dll</c>: after the last separator of the paths of
    /// the system the program runs on, so a backslash parts a path on Windows only.
    /// </summary>
    [Fact]
    public async Task A_querys_assembly_is_its_file_as_its_system_names_it()
    {
        var listed = Listed.Replace("/work/bin/Tests.dll", @"C:\\work\\bin\\Tests.dll", StringComparison.Ordinal);

        Assert.Equal(Every.Split(' '), (await ChooserAsync(listed, platform: PlatformNames.Windows))(Entry("-filter~/Tests"))!.Order(StringComparer.Ordinal));
        Assert.Empty((await ChooserAsync(listed))(Entry("-filter~/Tests"))!);
    }

    /// <summary>
    /// A runtime may fold a dotless i or a long s to ASCII, or not, as its own tables say: where one of a program's names holds
    /// either, what a filter chooses of it is not read here; an entry with no filter still holds every class.
    /// </summary>
    [Fact]
    public async Task A_filter_of_a_program_a_runtime_may_fold_otherwise_is_not_read()
    {
        var choose = await ChooserAsync(Listed.Replace("Global.Runs\"", "Global.Runs \u0131\"", StringComparison.Ordinal));

        Assert.Null(choose(Entry("-class~Global")));
        Assert.Equal(Every.Split(' '), choose(Entry(string.Empty))!.Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// The filters of a program's entries that each name a method whole are read in work linear in the entries: each name is
    /// looked up, and no entry asks every test of the listing.
    /// </summary>
    [Fact]
    public void Entries_filters_of_whole_names_are_read_in_work_linear_in_the_entries()
        => LinearWork.Holds(
            size =>
            {
                IReadsItsFilter reads = new XunitShards();
                var classes = Enumerable.Range(0, size).Select(at => $"Cart.C{at}").ToList();
                var json = "[" + string.Join(',', classes.Select(name => $$"""{"Assembly":"/w/T.dll","DisplayName":"{{name}}.Test","ID":"{{name}}","Class":"{{name}}","Method":"Test"}""")) + "]";
                var program = Tests("suite");
                var listing = new TestListing([.. classes.Select(name => new TestUnit(name, []))], json);
                var entries = classes.Select(name => Entry($"-method~{name}.Test")).ToList();

                return () =>
                {
                    var choose = reads.Chooser(program, listing);

                    foreach (var entry in entries)
                    {
                        Assert.Single(choose(entry)!);
                    }
                };
            },
            100,
            "xUnit's filters of whole names");

    /// <summary>
    /// A query whose groups nest tens of thousands deep - each pair of parentheses around the last group and joined to one
    /// more, by <c>|</c> and <c>&amp;</c> in turn, so no group folds into the one around it - is read, and chooses each test,
    /// with no recursion, in steps linear in its depth: each group still open is kept on a stack of its own, as the query is
    /// read. Counted by its steps, never by a clock; a recursion that deep ends the process.
    /// </summary>
    [Fact]
    public void A_query_nested_any_depth_is_read_and_chooses_in_steps_linear_in_its_depth()
    {
        XunitCase[] tests =
        [
            new("Tests", "Shop.Cart", "Adds", "Shop.Cart.Adds", [], "1"),
            new("Tests", "Shop.Cart", "Removes", "Shop.Cart.Removes", [], "2"),
        ];

        LinearWork.Holds(
            depth =>
            {
                // ((Adds)|(Removes))&(Removes) and on: Adds is left out by the second group, Removes chosen by the first.
                var query = new StringBuilder("/*/*/*/").Append('(', depth).Append("Adds");

                for (var level = 1; level <= depth; level++)
                {
                    query.Append(level % 2 == 1 ? ")|(" : ")&(").Append("Removes)");
                }

                string[] own = ["-filter", query.ToString()];

                return () =>
                {
                    var filter = XunitFilter.Read(own);

                    Assert.NotNull(filter);
                    Assert.Equal([false, true], tests.Select(filter.Chooses));
                };
            },
            20_000,
            "a query nested deep");
    }

    /// <summary>What an xUnit program answers: <paramref name="listed"/> as its listing, and its version as its assembly's.</summary>
    private static Answers Answer(string listed, string version)
        => new((command, _) => command.Arguments.Contains("-assemblyInfo")
            ? new ShardAnswer(0, $$"""{"core-framework":"{{version}}"}""", string.Empty)
            : new ShardAnswer(0, listed, string.Empty));

    /// <summary>What each entry of the program <paramref name="listed"/> lists chooses of it, on <paramref name="platform"/>.</summary>
    private async Task<Func<SplitTests, IReadOnlySet<string>?>> ChooserAsync(string listed = Listed, string version = "4.0.2", string platform = PlatformNames.Linux)
    {
        IReadsItsFilter reads = new XunitShards();
        var program = Tests("suite", Answer(listed, version)) with { Platform = platform };

        return reads.Chooser(program, await reads.ProgramAsync(program, TestContext.Current.CancellationToken));
    }

    /// <summary>An entry that starts the program with <paramref name="args"/>, apart at <c>~</c>.</summary>
    private SplitTests Entry(string args) => Tests(args.Length == 0 ? "suite" : $"suite~{args}", separator: '~');

    /// <summary>A command apart at <paramref name="separator"/>, its program first; nothing is asked of it unless <paramref name="answers"/> answer.</summary>
    private SplitTests Tests(string command, Answers? answers = null, char separator = '|')
    {
        var words = command.Split(separator);

        return Shards.Tests(_temp.Path, words[0], _ => words[1..], answers ?? new Answers((_, _) => throw new InvalidOperationException("Nothing is asked.")));
    }
}
