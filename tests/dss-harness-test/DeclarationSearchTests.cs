using System.Text;
using DssHarness.Core.Codebase;

namespace DssHarness.Tests;

/// <summary>
/// What a file's text is asked for to tell whether it may still declare a symbol, where no graph answers
/// (<see cref="CodebaseGraphQueries.DeclarationSearchWithNoGraph"/>): what a source must write of the symbol's last name,
/// however the graph, a plan or a record spells it.
/// </summary>
public sealed class DeclarationSearchTests
{
    /// <summary>
    /// A text that may still declare the symbol is never told to hold none of it, and one that writes nothing of it is never
    /// told to hold it: an operator with white space or none before its sign, never a longer operator; an indexer, with its
    /// parameters or none; a setter without its <c>=</c>; an unnamed constructor by its type's name; a name with its
    /// parameters, its type arguments or its database's quotes; a name that holds a double underscore; and a node's id. A file's
    /// text read by position as the check reads a deleted site's, a block of two characters at a time, is asked alike, so every
    /// name, key path and spaced name runs across a block's end, and an operator's sign on the line after its <c>operator</c> is
    /// held as it is written: red where the text read so is searched by another rule than a line's, or a form that runs across a
    /// block is lost.
    /// </summary>
    /// <param name="symbol">The symbol as a record writes it.</param>
    /// <param name="text">The file's text.</param>
    /// <param name="held">What of the symbol the text holds, the text's own span of it, white space as it stands there; null where it holds none.</param>
    [Theory]
    [InlineData("Box.operator==", "bool operator ==(Object other) => false;", "operator ==")]
    [InlineData("Vec::operator ==", "bool operator==(Vec other);", "operator==")]
    [InlineData("Money.operator +", "public static Money operator+(Money a, Money b) => a;", "operator+")]
    [InlineData("Money.operator +(Money,Money)", "operator\n  +(Money a, Money b)", "operator\n  +")]
    [InlineData("Money.operator -", "public static Money operator\r\n    -(Money a) => a;", "operator\r\n    -")]
    [InlineData("Cart.new", "final make = Cart\n    .new;", "Cart\n    .new")]
    [InlineData("Vec::operator=", "bool operator==(Vec other);", null)]
    [InlineData("Vec::operator<", "Vec operator<<(int by);", null)]
    [InlineData("Vec::operator+", "int operators = a + b;", null)]
    [InlineData("Vec::operator+", "template<> Vec operator+<int>(Vec a, Vec b);", "operator+")]
    [InlineData("Vec::operator[]", "struct Vec { double x; };", null)]
    [InlineData("Vec::operator[]", "double operator [] (int at) const;", "operator []")]
    [InlineData("Box.operator[]", "void operator []=(int at, int value) {}", null)]
    [InlineData("Vec::operator()(int)", "int operator()(int at);", "operator()")]
    [InlineData("Vec::operator()", "int plan(); int operator_plan();", null)]
    [InlineData("Money.explicit operator int", "public static explicit operator  int(Money a) => 1;", "operator  int")]
    [InlineData("Money.operator int", "operator integer(", null)]
    [InlineData("Pool::operator new[]", "void* operator new [](size_t size);", "operator new []")]
    [InlineData("Canvas.this[]", "public int this [int at] => at;", "this [")]
    [InlineData("Canvas.this[int]", "public int this[int at] => at;", "this[")]
    [InlineData("Canvas.this[]", "return this.Plan;", null)]
    [InlineData("Box.current=", "set current(int value) {}", "current")]
    [InlineData("Box.current=", "int get currently => 1;", null)]
    [InlineData("Cart.new", "const Cart({this.total});", "Cart(")]
    [InlineData("Cart.new", "class Cart {}", null)]
    [InlineData("operatorKind.new", "final kind = operatorKind();", "operatorKind(")]
    [InlineData("Cart.new", "final make = Cart . new;", "Cart . new")]
    [InlineData("Cart.~Cart", "~ Cart();", "~ Cart")]
    [InlineData("Old.Rate(int)", "public int Rate(int days) => 1;", "Rate")]
    [InlineData(" Rate ", "public int Rate(int days) => 1;", "Rate")]
    [InlineData("Cache<T>.Get<TKey>(TKey)", "public T Get<TKey>(TKey key)", "Get")]
    [InlineData("Rates.Cache`1", "public class Cache<T>", "Cache")]
    [InlineData("dbo.[OldRates]", "CREATE TABLE OldRates (Rate int);", "OldRates")]
    [InlineData("dbo.\"OldRates\"", "CREATE TABLE OldRates (Rate int);", "OldRates")]
    [InlineData("dbo.stg_stripe__payments", "CREATE TABLE stg_stripe__payments (id int);", "stg_stripe__payments")]
    [InlineData("Foo.__validate", "def __validate(self):", "__validate")]
    [InlineData("Retry.RETRY__LIMIT", "public const int RETRY__LIMIT = 3;", "RETRY__LIMIT")]
    [InlineData("Payments__TimeoutSeconds", "\"TimeoutSeconds\": 30", "TimeoutSeconds")]
    [InlineData("Payments:TimeoutSeconds", "ENV Payments__TimeoutSeconds=30", "Payments__TimeoutSeconds")]
    [InlineData("Foo.__validate", "def revalidate(self):", null)]
    [InlineData("\\Foo\\Bar", "final class Bar {}", "Bar")]
    [InlineData("settings[\"a(b)\"]", "{ \"a(b)\": 1 }", "a(b)")]
    [InlineData("csharp:/Rates/Rates.Old.Rate(System.Int32)", "public int Rate(int days) => 1;", "Rate")]
    [InlineData("python:app/foo.py#total", "def total():", "total")]
    public async Task AText_IsAskedForWhatASourceWritesOfTheSymbol(string symbol, string text, string? held)
    {
        // Read as a file Dart reads, which decides a search for Dart's unnamed constructor (GraphSitesSearch.OfFile) and compares
        // names as written: no search answers a text before the file it is asked of decides its forms.
        var search = CodebaseGraphQueries.DeclarationSearchWithNoGraph(symbol).OfFile("lib/site.dart");
        using var file = await CodeText.OpenAsync(() => new MemoryStream(Encoding.UTF8.GetBytes(text)), "site.txt", CodeText.FewestBlockCharacters, TestContext.Current.CancellationToken);

        Assert.Equal(held, search.HeldIn(text));
        Assert.Equal(held, search.HeldIn(file));
    }

    /// <summary>
    /// A file's text is asked for the symbol as the file's language compares its names, told by the file's name: SQL's every name
    /// and PHP's - its classes', functions' and methods' - in any case, said as the text writes it, a whole word and a key path and
    /// a name written with white space alike, and a C# name as it is written; in a line, and in a file's text read by position, a
    /// block of two characters at a time and across the end of a window its search reads; Nim's underscores within a name passed
    /// over wherever they stand - within a word, after it, within a name written with white space and within a key path - each
    /// form said from where its first character is written to where its last is. Red where a text is searched as written
    /// whatever its language, so <c>dbo.oldrates</c> passed as gone over <c>CREATE TABLE OldRates</c>; where what it holds is said
    /// folded, never as it is written; or where a reader steps onto a place Nim's fold leaves out, or tells where a form begins by
    /// its length alone.
    /// </summary>
    /// <param name="path">The file the text is of.</param>
    /// <param name="symbol">The symbol as a record writes it.</param>
    /// <param name="text">The file's text, after <paramref name="lead"/> spaces.</param>
    /// <param name="held">What of the symbol the text holds, as it writes it; null where it holds none.</param>
    /// <param name="lead">How many spaces stand before the text.</param>
    [Theory]
    [InlineData("db/rates.sql", "dbo.oldrates", "CREATE TABLE OldRates (Rate int);", "OldRates", 0)]
    [InlineData("db/rates.sql", "dbo.oldrates", "CREATE TABLE OldRates (Rate int);", "OldRates", CodeText.BlockCharacters - 16)]
    [InlineData("db/rates.sql", "dbo.oldrates", "CREATE TABLE OldRatesKept (Rate int);", null, 0)]
    [InlineData("db/RATES.SQL", "dbo.OLDRATES", "create table oldrates (rate int);", "oldrates", 0)]
    [InlineData("db/rates.sql", "Payments:timeoutSeconds", "SET @PAYMENTS__TIMEOUTSECONDS = 30;", "PAYMENTS__TIMEOUTSECONDS", 0)]
    [InlineData("db/carts.sql", "Cart.new", "final make = CART . NEW;", "CART . NEW", 0)]
    [InlineData("src/Payments.php", "Payments.refund", "public function Refund() {}", "Refund", 0)]
    [InlineData("src/Payments.cs", "Payments.refund", "public void Refund() {}", null, 0)]
    [InlineData("src/rates.nim", "rates.oldRate", "let r = old_RATE() + 1", "old_RATE", 0)]
    [InlineData("src/rates.nim", "rates.oldRate", "let r = old_RATE() + 1", "old_RATE", CodeText.BlockCharacters - 12)]
    [InlineData("src/rates.nim", "rates.old_rate", "proc oldRate*(): int = 1", "oldRate", 0)]
    [InlineData("src/rates.nim", "rates.oldRate", "proc OldRate*(): int = 1", null, 0)]
    [InlineData("src/rates.nim", "rates.oldRate", "let r = x_oldRate()", null, 0)]
    [InlineData("src/rates.nim", "rates.oldRate", "let r = old_RATE_ + 1", "old_RATE", 0)]
    [InlineData("src/carts.nim", "Cart.new", "let c = Cart . ne_w_ + 1", "Cart . ne_w", 0)]
    [InlineData("src/carts.nim", "Cart.new", "let c = Cart . ne_w_ + 1", "Cart . ne_w", CodeText.BlockCharacters - 6)]
    [InlineData("src/rates.nim", "Payments:TimeoutSeconds", "let v = getEnv(\"Payments__Timeout_Seconds\")", "Payments__Timeout_Seconds", 0)]
    [InlineData("src/rates.nim", "Payments:TimeoutSeconds", "let v = getEnv(\"Payments__Timeout_Seconds\")", "Payments__Timeout_Seconds", CodeText.BlockCharacters - 12)]
    public async Task AText_IsAskedAsItsFilesLanguageComparesNames(string path, string symbol, string text, string? held, int lead)
    {
        var search = CodebaseGraphQueries.DeclarationSearchWithNoGraph(symbol).OfFile(path);
        var whole = new string(' ', lead) + text;
        using var file = await CodeText.OpenAsync(() => new MemoryStream(Encoding.UTF8.GetBytes(whole)), path, CodeText.FewestBlockCharacters, TestContext.Current.CancellationToken);

        Assert.Equal(held, search.HeldIn(whole));
        Assert.Equal(held, search.HeldIn(file));
        Assert.Equal(held, search.HeldIn(CodeText.Of(whole)));
    }

    /// <summary>
    /// A last name a language gives a constructor its source calls by its type's name alone - Dart's <c>new</c> - is read so only
    /// in a file Dart reads: there <c>Cart.new</c> is held by <c>Cart(</c> and never by the word <c>new</c> a comment or another
    /// type's <c>Foo.new</c> holds; in a file of any other language a member named <c>new</c> - Rust's, Python's, PHP's,
    /// TypeScript's, a JSON key's - is held by its own name whole, as by <c>Cart::new</c>. Red where the unnamed constructor's
    /// reading is taken in every language, so a deleted <c>Cart::new</c> passed while <c>fn new</c> still stood.
    /// </summary>
    /// <param name="path">The file the text is of.</param>
    /// <param name="symbol">The symbol as a record writes it.</param>
    /// <param name="text">The file's text.</param>
    /// <param name="held">What of the symbol the text holds; null where it holds none.</param>
    [Theory]
    [InlineData("lib/cart.dart", "Cart.new", "/// Creates a new cart.\nfinal other = Foo.new;", null)]
    [InlineData("lib/cart.dart", "Cart.new", "final cart = Cart(3);", "Cart(")]
    [InlineData("src/cart.rs", "Cart::new", "impl Cart { pub fn new() -> Self { Self { items: Vec::new() } } }", "new")]
    [InlineData("src/main.rs", "Cart::new", "let cart = Cart::new();", "Cart::new")]
    [InlineData("app/cart.py", "Cart.new", "class Cart:\n    @classmethod\n    def new(cls):\n        return cls()\n", "new")]
    [InlineData("src/Cart.php", "Cart::new", "class Cart { public static function new() { return new static(); } }", "new")]
    [InlineData("src/cart.ts", "Cart.new", "class Cart { static new(): Cart { return new Cart(); } }", "new")]
    [InlineData("config/labels.json", "labels.new", "{ \"labels\": { \"new\": \"New\" } }", "new")]
    public void AnUnnamedConstructor_IsDartsAlone_AsTheFileSearchedSays(string path, string symbol, string text, string? held)
    {
        var search = CodebaseGraphQueries.DeclarationSearchWithNoGraph(symbol).OfFile(path);

        Assert.Equal(held, search.HeldIn(text));
        Assert.Equal(held, search.HeldIn(CodeText.Of(text)));
    }

    /// <summary>
    /// Nim's fold is its own: a name's first character as it is written, every other in any case, and an underscore within it
    /// left out - of a name and of a text alike, so a word's edges stand where they stood - read in one pass. Red where the fold
    /// folds a name's first character, or leaves an underscore in.
    /// </summary>
    [Fact]
    public void NimsFold_KeepsAFirstCharacter_AndLeavesOutAnUnderscoreWithinAName()
    {
        Assert.Equal(("foobar", "Foobar", "_x x.Yz"), (NameCase.Styled.Fold("foo_Bar"), NameCase.Styled.Fold("FooBar"), NameCase.Styled.Fold("_x x.Y_Z")));

        // Any other fold keeps every character, a name's first among them folded.
        Assert.Equal(("foo_bar", "foobar"), (NameCase.Caseless.Fold("foo_Bar"), NameCase.Caseless.Fold("FooBar")));
        Assert.True(NameCase.Styled.Same("old_rate", "oldRate"));
        Assert.False(NameCase.Styled.Same("oldRate", "OldRate"));
        Assert.Same(NameCase.Styled, NameCase.OfFile("src/rates.nim"));
        Assert.Equal(NameCase.Key("Old_Rate"), NameCase.Key("oldrate"));
    }

    /// <summary>
    /// A run of underscores Nim's fold leaves out, longer than two windows a search copies, is passed over as the window is
    /// copied - within a name and within a key path, whose search holds as many characters as its longest key path has past
    /// every place left out - and what holds the name is said whole as it is written, in a line and in a file's text alike. Red
    /// where a window holds a count of places rather than of the characters the fold keeps, or a reader steps onto a place left
    /// out.
    /// </summary>
    [Fact]
    public async Task ARunNimsFoldLeavesOut_LongerThanAWindow_IsPassedOverAsItIsCopied()
    {
        var run = new string('_', 2 * CodeText.BlockCharacters + 7);
        var name = $"old{run}Rate";
        var path = $"Payments{run}Timeout_Seconds";
        var whole = $"let r = {name}() + getEnv(\"{path}\")";
        using var file = await CodeText.OpenAsync(() => new MemoryStream(Encoding.UTF8.GetBytes(whole)), "src/rates.nim", CodeText.FewestBlockCharacters, TestContext.Current.CancellationToken);

        foreach (var (symbol, held) in new[] { ("rates.oldRate", name), ("Payments:TimeoutSeconds", path) })
        {
            var search = CodebaseGraphQueries.DeclarationSearchWithNoGraph(symbol).OfFile("src/rates.nim");

            Assert.Equal(held, search.HeldIn(whole));
            Assert.Equal(held, search.HeldIn(file));
            Assert.Equal(held, search.HeldIn(CodeText.Of(whole)));
        }
    }

    /// <summary>
    /// A run's edges are read past the places a fold leaves out, before it and after it alike, through the text's one step: of
    /// <c>x__ab__y</c>, held whole among the letters <c>a</c> and <c>b</c> and the underscore, Nim's fold sees <c>x</c> before
    /// <c>ab</c> and <c>y</c> after it, which part it from what is beside it, while the text as written holds an underscore at each.
    /// Red where an edge is read at the place beside the run, whatever the fold leaves out.
    /// </summary>
    [Fact]
    public void ARunsEdges_AreReadPastThePlacesAFoldLeavesOut()
    {
        var runs = new EdgedRuns(new HeldAmong(character => character is 'a' or 'b' or '_'), ["ab"]);
        const string Text = "x__ab__y";

        Assert.Equal([(0, 3L, 5L)], runs.In(new FoldedText<SpanText>(new SpanText(Text), NameCase.Styled)));
        Assert.Empty(runs.In(new SpanText(Text)));
    }

    /// <summary>
    /// Each language's case rule is where it is owed: MSBuild's property keys in any case - a project's own, in the scope a
    /// PropertyGroup is, and each key the XML reading makes of a .props, every one a PropertyGroup's child - never an assembly's
    /// metadata key, in no scope, nor a .config's key, read from the rule its reading compares them by; AppleScript's names in
    /// any case; and a file whose name says no language
    /// read by what its first line says runs it, PowerShell's names in any case; a literal's value as it is written in any file.
    /// Red where MSBuild and AppleScript compare every name as written, a .props is searched as written or a .config in any case,
    /// a key in no scope is folded as a property, a file's first line is never read for its language, or a literal is folded
    /// where its file's names are.
    /// </summary>
    [Fact]
    public void EachLanguagesCaseRule_IsReadWhereItIsOwed()
    {
        Assert.True(NameCase.OfFile("src/App.csproj").IgnoresCaseOf(CodeNodeKinds.Member, CodeSubKinds.Key, "PropertyGroup"));
        Assert.False(NameCase.OfFile("src/App.csproj").IgnoresCaseOf(CodeNodeKinds.Member, CodeSubKinds.Key, null));
        Assert.True(NameCase.OfFile("build/Directory.Build.props").IgnoresCaseOf(CodeNodeKinds.Member, CodeSubKinds.Key, null));
        Assert.False(NameCase.OfFile("src/app.config").IgnoresAny);
        Assert.Equal("oldflag", CodebaseGraphQueries.DeclarationSearchWithNoGraph("OldFlag").OfFile("build/Directory.Build.props").HeldIn("<oldflag>true</oldflag>"));
        Assert.Null(CodebaseGraphQueries.DeclarationSearchWithNoGraph("Timeout").OfFile("src/app.config").HeldIn("<add key=\"timeout\" value=\"5\" />"));
        Assert.True(NameCase.OfFile("scripts/build.applescript").IgnoresAny);
        Assert.False(NameCase.OfFile("bin/rates").IgnoresAny);

        using var text = CodeText.Of("#!/usr/bin/env pwsh\nfunction getrate { 1 }\n");

        Assert.True(NameCase.OfFile("bin/rates", text).IgnoresAny);
        Assert.Equal("getrate", CodebaseGraphQueries.DeclarationSearchWithNoGraph("GetRate").OfFile("bin/rates", text).HeldIn(text));
        Assert.Null(CodebaseGraphQueries.DeclarationSearchWithNoGraph("GetRate").OfFile("bin/rates").HeldIn(text));

        // A literal's value is held as it is written, whatever the file's language compares names by.
        Assert.Equal("orders", CodebaseGraphQueries.DeclarationSearchWithNoGraph("ORDERS").OfFile("db/rates.sql").HeldIn("select * from orders;"));
        Assert.Null(GraphSitesSearch.Literal("ORDERS").OfFile("db/rates.sql").HeldIn("select * from orders;"));
    }

    /// <summary>
    /// Which of a file's declarations a written name names is read as the declaration's language compares its name: PHP's class,
    /// function and method in any case, its constant and property only as they are written - each part of a written name by
    /// the declaration that part names, so a constant's class is named in any case and the constant as written. Red where every
    /// name is compared as it is written, so <c>payments.refund</c> named nothing and the check passed its deletion; where PHP's
    /// constant is compared without regard to case too; or where a name is compared by its last part's rule alone, so
    /// <c>payments.RATE</c> and <c>payments.total</c> named nothing.
    /// </summary>
    [Fact]
    public void AFilesDeclaration_IsNamedAsItsLanguageComparesItsName()
    {
        var tree = AffectedTree.Of(("src/Payments.php", "<?php\nclass Payments\n{\n    const RATE = 1;\n    public $total = 0;\n\n    public function Refund() {}\n}\n"));
        var declared = tree.Queries.DeclarationsOf("src/Payments.php")!;

        Assert.Equal(["Refund"], [.. declared.Named("payments.refund").Select(card => card.Name)]);
        Assert.Equal(["Refund"], [.. declared.Named("PAYMENTS::REFUND").Select(card => card.Name)]);
        Assert.Equal(["Payments"], [.. declared.Named("payments").Select(card => card.Name)]);
        Assert.Empty(declared.Named("Payments.rate"));
        Assert.Empty(declared.Named("Payments.TOTAL"));
        Assert.Equal(["RATE"], [.. declared.Named("Payments.RATE").Select(card => card.Name)]);

        // Each part by the rule of the declaration it names: the class in any case, the constant and the property as written.
        var total = Assert.Single(declared.Cards, card => card.SubKind == "property");

        Assert.Equal(["RATE"], [.. declared.Named("payments.RATE").Select(card => card.Name)]);
        Assert.Empty(declared.Named("payments.rate"));
        Assert.Equal([total.Name], [.. declared.Named($"payments.{total.Name}").Select(card => card.Name)]);
        Assert.Empty(declared.Named($"PAYMENTS.{total.Name.ToUpperInvariant()}"));
    }

    /// <summary>
    /// A file's MSBuild property is named in any case, on the graph as in a text: a project's own <c>RateLimit</c> by
    /// <c>ratelimit</c>, and a <c>.props</c>'s <c>oldflag</c> by <c>OldFlag</c>, so a record that deletes either while it stands
    /// is told it still declares it; an assembly's metadata key, which code reads as it is written, only as it is written. Red
    /// where the XML reading's keys of a <c>.props</c> are compared as written - <c>OldFlag</c> named nothing and its deletion
    /// passed - or where every key of a project is folded, its metadata key among them.
    /// </summary>
    [Fact]
    public void AnMsbuildPropertyKey_IsNamedInAnyCase_AndAnAssemblysMetadataKeyAsWritten()
    {
        var tree = AffectedTree.Of(
            ("src/App.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\">\n  <PropertyGroup>\n    <RateLimit>5</RateLimit>\n  </PropertyGroup>\n  <ItemGroup>\n    <AssemblyMetadata Include=\"BuildStamp\" Value=\"today\" />\n  </ItemGroup>\n</Project>\n"),
            ("Directory.Build.props", "<Project>\n  <PropertyGroup>\n    <oldflag>true</oldflag>\n  </PropertyGroup>\n</Project>\n"));
        var project = tree.Queries.DeclarationsOf("src/App.csproj")!;
        var props = tree.Queries.DeclarationsOf("Directory.Build.props")!;

        Assert.Equal(["RateLimit"], [.. project.Named("ratelimit").Select(card => card.Name)]);
        Assert.Equal(["BuildStamp"], [.. project.Named("BuildStamp").Select(card => card.Name)]);
        Assert.Empty(project.Named("buildstamp"));
        Assert.Equal(["oldflag"], [.. props.Named("OldFlag").Select(card => card.Name)]);
    }

    /// <summary>
    /// The graph names a node as its language compares its name, after every rule that reads a name as it is written: PHP's class
    /// and method in any case, its constant as written, and Python's names as written, so <c>refund</c> resolves to PHP's
    /// <c>Refund</c> and is no definer of Python's. Red where the graph's own naming compares every name as it is written:
    /// <c>payments.refund</c> resolved to none.
    /// </summary>
    [Fact]
    public void AGraphsNode_IsNamedAsItsLanguageComparesItsName()
    {
        var tree = AffectedTree.Of(
            ("src/Payments.php", "<?php\nclass Payments\n{\n    const RATE = 1;\n\n    public function Refund() {}\n}\n"),
            ("src/orders.py", "class Orders:\n    def Refund(self):\n        pass\n"));
        var queries = tree.Queries;

        Assert.Equal("Refund", Assert.IsType<GraphResolve.Found>(queries.Resolve("payments.refund")).Card.Name);
        Assert.Equal("Payments", Assert.IsType<GraphResolve.Found>(queries.Resolve("PAYMENTS")).Card.Name);
        Assert.Equal(["src/Payments.php"], [.. queries.DefinersOf("refund").Select(card => card.Path)]);
        Assert.IsType<GraphResolve.NotFound>(queries.Resolve("orders.refund"));
        Assert.IsType<GraphResolve.NotFound>(queries.Resolve("payments.rate"));
        Assert.Equal("RATE", Assert.IsType<GraphResolve.Found>(queries.Resolve("payments.RATE")).Card.Name);

        // A name as it is written decides first: Python's Refund and PHP's are both named so.
        Assert.IsType<GraphResolve.Candidates>(queries.Resolve("Refund"));
    }

    /// <summary>
    /// PHP lowers the letters A to Z alone in a name it looks up, so a class is named in any case of those letters and never by
    /// another case of any other letter: <c>Äpfel</c> by <c>ÄPFEL</c>, never by <c>äpfel</c>, on the graph and in a text. Red
    /// where PHP's names are folded as every letter's case is: <c>äpfel</c> named the class.
    /// </summary>
    [Fact]
    public void APhpName_IsFoldedByTheLettersAToZAlone()
    {
        var tree = AffectedTree.Of(("src/Fruit.php", "<?php\nclass Äpfel\n{\n}\n"));
        var declared = tree.Queries.DeclarationsOf("src/Fruit.php")!;
        var search = CodebaseGraphQueries.DeclarationSearchWithNoGraph("Äpfel").OfFile("src/Fruit.php");

        Assert.Equal(["Äpfel"], [.. declared.Named("ÄPFEL").Select(card => card.Name)]);
        Assert.Empty(declared.Named("äpfel"));
        Assert.Equal("ÄPFEL", search.HeldIn("$fruit = new ÄPFEL();"));
        Assert.Null(search.HeldIn("$fruit = new äpfel();"));
    }

    /// <summary>
    /// A setter is named by its name one way: a written <c>total</c> names the setter <c>total=</c> beside its getter, and a
    /// written <c>total=</c> the setter alone, so a deleted setter beside a getter that stands names nothing of the file. Red
    /// where the setter's own name is read without its <c>=</c> as the getter's: the deleted setter was still declared.
    /// </summary>
    [Fact]
    public void ASettersName_NamesSettersAlone_AndTheBareNameNamesBoth()
    {
        var tree = AffectedTree.Of(
            ("lib/box.dart", "class Box {\n  int get total => 0;\n}\n"),
            ("lib/pane.dart", "class Pane {\n  set current(int value) {}\n}\n"));
        var box = tree.Queries.DeclarationsOf("lib/box.dart")!;
        var pane = tree.Queries.DeclarationsOf("lib/pane.dart")!;

        Assert.Empty(box.Named("Box.total="));
        Assert.Equal(["total"], [.. box.Named("Box.total").Select(card => card.Name)]);
        Assert.Equal(["current="], [.. pane.Named("Pane.current=").Select(card => card.Name)]);
        Assert.Equal(["current="], [.. pane.Named("Pane.current").Select(card => card.Name)]);
    }

    /// <summary>
    /// A key path an environment variable writes is held in a file's text wherever it begins - before the end of a window the
    /// text is searched a window at a time in and running across it, at the window's last character, at the next one's first, or
    /// past it - as in a line. Red where the next window is searched from past its first character: one that begins there was lost.
    /// </summary>
    /// <param name="before">How many characters before the end of the first window the key path begins; below 0 past it.</param>
    [Theory]
    [InlineData(5)]
    [InlineData(1)]
    [InlineData(0)]
    [InlineData(-3)]
    public void AKeyPath_IsHeldInAFilesText_WhereverItBegins(int before)
    {
        var search = CodebaseGraphQueries.DeclarationSearchWithNoGraph("Payments:TimeoutSeconds");
        var text = new string(' ', CodeText.BlockCharacters - before) + "Payments__TimeoutSeconds=30\n";

        Assert.Equal("Payments__TimeoutSeconds", search.HeldIn(text));
        Assert.Equal("Payments__TimeoutSeconds", search.HeldIn(CodeText.Of(text)));
    }

    /// <summary>
    /// A file's text is searched by position in steps linear in it, however its characters repeat: a word that repeats its own
    /// start all but once, sought in a text of that start alone - and in one of it in another case, seen without regard to case.
    /// Red where a place whose boundaries fail is read again from its start, or the text is searched by a rule of its own that
    /// compares each place afresh.
    /// </summary>
    [Fact]
    public void AFilesText_IsSearchedInStepsLinearInIt()
    {
        LinearWork.Holds(
            size =>
            {
                var search = GraphSitesSearch.Of(new string('a', size - 1) + "b");
                var text = CodeText.Of(new string('a', 2 * size));

                return () => Assert.Null(search.HeldIn(text));
            },
            100);

        // Seen without regard to case, as SQL's names are: the same search over the text folded.
        LinearWork.Holds(
            size =>
            {
                var search = GraphSitesSearch.Of(new string('a', size - 1) + "b").ComparedAs(NameCase.Caseless);
                var text = CodeText.Of(new string('A', 2 * size));

                return () => Assert.Null(search.HeldIn(text));
            },
            100);
    }

    /// <summary>
    /// A word that repeats itself, sought in a text that holds it nowhere whole - a word character before a run of it longer than
    /// it - takes steps that grow evenly with the two, in a line and in a file's text: each place it may begin at is told by one
    /// character, and what follows compared once, by the one match. Red where the whole word is compared at each place.
    /// </summary>
    [Fact]
    public void AWordThatRepeatsItself_IsSoughtByItsFirstCharacter_InStepsLinearInTheTextAndIt()
    {
        LinearWork.Holds(
            size =>
            {
                var word = GraphWord.Whole(new string('a', size));
                var line = "x" + new string('a', 2 * size);

                return () => Assert.False(word.In(line));
            },
            100);

        LinearWork.Holds(
            size =>
            {
                var search = GraphSitesSearch.Of(new string('a', size));
                var text = CodeText.Of("x" + new string('a', 2 * size));

                return () => Assert.Null(search.HeldIn(text));
            },
            100);
    }

    /// <summary>
    /// A search of as many key paths as a file has lines, each line holding the start of one, asked line by line, takes steps that
    /// grow evenly with the two: how long the longest is is told once, as the search is made. Red where each line goes through
    /// them all for it.
    /// </summary>
    [Fact]
    public void ManyKeyPaths_AskedOfAFilesLines_CostTheLinesAndThem_NeverOneTimesTheOther()
        => LinearWork.Holds(
            size =>
            {
                var search = GraphSitesSearch.Of("zzz", Enumerable.Range(0, size).Select(at => $"key{at:D6}__value"));
                List<string> lines = [.. Enumerable.Repeat("a key", size)];

                return () => Assert.All(lines, line => Assert.Null(search.HeldIn(line)));
            },
            100);

    /// <summary>
    /// A file's text is searched in steps linear in it - each character copied, and folded where the text is seen without regard
    /// to case, once a pass, a step each, and a character read by place folded again alone, a step each - however often what
    /// is sought begins and fails: a word whose first character stands at
    /// every other place of the text, an operator whose word stands everywhere with no sign after it, and a key path found again
    /// and again where its boundaries fail; as written and folded alike, each place Nim's fold leaves out - one or a run of them,
    /// in a word, after an operator's word - passed over as it is copied and as it is stepped past. Red where a search asked again
    /// past a place it found copies and folds the text from there afresh, a name's first word is sought by a rule that compares
    /// each place afresh, or a place left out is looked for again from the window's start each time a search reads on.
    /// </summary>
    /// <param name="symbol">The symbol as a record writes it.</param>
    /// <param name="repeated">What the text repeats, as many times as the size.</param>
    /// <param name="fold">The fold the text is seen by: none, SQL's names' (caseless) or Nim's (styled), whose underscores within a name are left out.</param>
    [Theory]
    [InlineData("ab", "a ", "")]
    [InlineData("ab", "A ", "caseless")]
    [InlineData("ab", "a_ ", "styled")]
    [InlineData("ab", "a___c_ ", "styled")]
    [InlineData("Vec::operator+", "operator ", "")]
    [InlineData("Vec::operator+", "OPERATOR ", "caseless")]
    [InlineData("Vec::operator+", "operator_ ", "styled")]
    [InlineData("Payments:TimeoutSeconds", "xPayments__TimeoutSecondsx ", "")]
    [InlineData("Payments:TimeoutSeconds", "xPAYMENTS__TIMEOUTSECONDSx ", "caseless")]
    [InlineData("Payments:TimeoutSeconds", "Payments__TimeoutSecondsx ", "styled")]
    public void AFilesText_IsSearchedInStepsLinearInIt_HoweverOftenWhatIsSoughtBeginsAndFails(string symbol, string repeated, string fold)
        => LinearWork.Holds(
            size =>
            {
                var search = CodebaseGraphQueries.DeclarationSearchWithNoGraph(symbol);
                search = fold switch { "caseless" => search.ComparedAs(NameCase.Caseless), "styled" => search.ComparedAs(NameCase.Styled), _ => search };
                var text = CodeText.Of(string.Concat(Enumerable.Repeat(repeated, size)));

                return () => Assert.Null(search.HeldIn(text));
            },
            100);

    /// <summary>
    /// Every question of one file asked of its text together, and each asked of it alone as a line, finds what a comparison of each
    /// form at every place of the text finds, the text's own span of it, whatever the questions seek - a word, an operator, an
    /// indexer, a destructor, a constructor written by its type, a key path, a selector, a literal, one within another - and
    /// however the file's language compares names: over texts made of the parts they are written of, whole and broken.
    /// </summary>
    /// <param name="path">The file, whose name says how its names compare.</param>
    [Theory]
    [InlineData("src/site.cs")]
    [InlineData("lib/site.dart")]
    [InlineData("db/site.sql")]
    [InlineData("src/site.nim")]
    [InlineData("web/site.php")]
    public void AFilesQuestions_AskedTogether_FindWhatAComparisonAtEachPlaceFinds(string path)
    {
        // A word held whole among a word's characters, a name written with white space or none between its words and signs, and a
        // selector as a rule and as a class list writes it.
        static (string Form, char Kind)[] Words(params string[] forms) => [.. forms.Select(form => (form, 'w'))];
        static (string Form, char Kind)[] Spaced(params string[] forms) => [.. forms.Select(form => (form, ' '))];
        var dart = path.EndsWith(".dart", StringComparison.Ordinal);
        (string Symbol, (string Form, char Kind)[] Forms)[] asked =
        [
            ("Rates", Words("Rates")), ("Old.Rates", Words("Rates")), ("Rate", Words("Rate")), ("box.current=", Words("current")), ("42", Words("42")),
            ("\"Rates\"", Words("Rates")), ("\"a+b\"", Words("a+b")),
            ("Vec::operator+", Spaced("operator+")), ("Vec::operator+=", Spaced("operator+=")), ("Vec::operator new", Spaced("operator new")),
            ("Vec::operator Rates", Spaced("operator Rates")), ("Canvas.this[]", Spaced("this[")), ("Vec::~Vec", Spaced("~Vec")), ("Vec::~Ve", Spaced("~Ve")),
            ("Cart.new", dart ? Spaced("Cart(", "Cart.new") : [.. Spaced("Cart.new", "Cart::new"), .. Words("new")]),
            ("Car.new", dart ? Spaced("Car(", "Car.new") : [.. Spaced("Car.new", "Car::new"), .. Words("new")]),
            ("Payments:Rate", Words("Rate")), ("Payments:Rate:Old", Words("Old")), ("Old:Rate", Words("Rate")),
            (".btn", [(".btn", '.'), ("btn", '"')]), (".btn-old", [(".btn-old", '.'), ("btn-old", '"')]), ("#btn", [("#btn", '.'), ("btn", '"')]),
        ];
        string[] parts =
        [
            "Rates", "rates", "Rate", "Ra_te", "operator", "Operator", "+", "=", "new", "ne", "w", "this", "[", "]", "~", "Vec", "Ve", "Cart", "Car", "(", ".", "::", "current",
            "Payments__Rate", "payments__rate__old", "Old__Rate", "__", ".btn", "btn", "-", "old", "#btn", "\"", "'", " ", " ", " ", "\n", "a+b", "42", "x", "_",
        ];
        var random = new Random(7);
        var found = 0;

        for (var round = 0; round < 400; round++)
        {
            var written = string.Concat(Enumerable.Range(0, random.Next(1, 40)).Select(_ => parts[random.Next(parts.Length)]));
            var text = CodeText.Of(written);
            List<GraphSitesSearch> searches =
            [
                .. asked.Select(one => (CodebaseGraphQueries.LiteralValue(one.Symbol) is { } value ? GraphSitesSearch.Literal(value) : CodebaseGraphQueries.DeclarationSearchWithNoGraph(one.Symbol)).OfFile(path, text)),
            ];
            List<string?> expected =
            [
                .. asked.Select((one, at) => Compared(written, CodebaseGraphQueries.LiteralValue(one.Symbol) is null ? NameCase.OfFile(path) : NameCase.Exact, one.Forms, [.. searches[at].Spellings])),
            ];

            Assert.Equal(expected, GraphSitesSearch.HeldIn(text, searches));
            Assert.Equal(expected, searches.Select(search => search.HeldIn(written)));
            found += expected.Count(held => held is not null);
        }

        Assert.True(found > 400, $"the texts held what was sought {found} times");
    }

    /// <summary>
    /// What of <paramref name="forms"/>, else of <paramref name="paths"/>, <paramref name="written"/> holds, each compared at every
    /// place: the first form held, where it first stands; else the key path that begins first, the shortest of those.
    /// </summary>
    private static string? Compared(string written, NameCase names, (string Form, char Kind)[] forms, string[] paths)
    {
        // The text as the fold sees it: each character it keeps, folded, with its place.
        var kept = new List<(char Character, int Place)>();

        for (var at = 0; at < written.Length; at++)
        {
            var inWord = at > 0 && Word(written[at - 1]);

            if (!names.IgnoresAny || !names.Drops(written[at], inWord))
            {
                kept.Add((names.IgnoresAny ? names.Fold(written[at], inWord) : written[at], at));
            }
        }

        string? First(string form, char kind, out int begins)
        {
            var sought = names.IgnoresAny ? names.Fold(form) : form;

            for (begins = 0; begins < kept.Count; begins++)
            {
                if (EndOf(sought, kind, begins) is { } end)
                {
                    return written[kept[begins].Place..(kept[end - 1].Place + 1)];
                }
            }

            return null;
        }

        // Where the form ends that stands whole at a place kept: past its last character; null where it does not.
        int? EndOf(string form, char kind, int from)
        {
            Func<char, bool> inside = kind switch
            {
                '.' => character => Word(character) || character == '-',
                '"' => character => !char.IsWhiteSpace(character) && character is not ('"' or '\'' or '`'),
                _ => Word,
            };
            var at = from;

            for (var index = 0; index < form.Length; index++)
            {
                if (kind == ' ' && index > 0)
                {
                    // White space stands between words and signs, never within a word; and does between two words.
                    var parted = at;

                    while (at < kept.Count && char.IsWhiteSpace(kept[at].Character))
                    {
                        at++;
                    }

                    if (at > parted ? Word(form[index - 1]) && Word(form[index]) : char.IsWhiteSpace(form[index]))
                    {
                        return null;
                    }

                    if (char.IsWhiteSpace(form[index]))
                    {
                        index++;
                    }
                }

                if (at == kept.Count || kept[at].Character != form[index])
                {
                    return null;
                }

                at++;
            }

            var goesOn = kind == ' ' && form.StartsWith("operator", StringComparison.Ordinal) && at < kept.Count && form[^1] == '+' && kept[at].Character is '+' or '=';

            return (inside(form[0]) && from > 0 && inside(kept[from - 1].Character)) || (inside(form[^1]) && at < kept.Count && inside(kept[at].Character)) || goesOn ? null : at;
        }

        foreach (var (form, kind) in forms)
        {
            if (First(form, kind, out _) is { } held)
            {
                return held;
            }
        }

        return paths.Select(path => (Held: First(path, 'w', out var begins), Begins: begins)).Where(path => path.Held is not null)
            .OrderBy(path => path.Begins).ThenBy(path => path.Held!.Length).Select(path => path.Held).FirstOrDefault();

        static bool Word(char character) => char.IsLetterOrDigit(character) || character == '_';
    }

    /// <summary>
    /// Many questions of one text are asked of it in steps that grow with the text and the questions together: as many symbols as
    /// the text has words, none it holds - words, operators' names, destructors', key paths and selectors alike. Red where each
    /// question is a pass over the text of its own: the steps grow with the questions times the text.
    /// </summary>
    /// <param name="form">How each symbol is written, its number in place of the <c>*</c>.</param>
    [Theory]
    [InlineData("Old.q*z")]
    [InlineData("Vec::~q*z")]
    [InlineData("Rates:q*z")]
    [InlineData(".q*z")]
    public void AFilesQuestions_AskedTogether_TakeStepsLinearInTheTextAndThem(string form)
        => LinearWork.Holds(
            size =>
            {
                List<GraphSitesSearch> searches = [.. Enumerable.Range(0, size).Select(at => CodebaseGraphQueries.DeclarationSearchWithNoGraph(form.Replace("*", $"{at:D6}", StringComparison.Ordinal)))];
                var text = CodeText.Of(string.Concat(Enumerable.Repeat("x q1 ~q1 .q1 Rates__q1 ", size)));

                return () => Assert.All(GraphSitesSearch.HeldIn(text, searches), Assert.Null);
            },
            100);

    /// <summary>
    /// A name a source writes with white space or none that repeats how it begins, sought in a text of that beginning alone, takes
    /// steps that grow evenly with the two: one match carried over the text with its white space passed over. Red where the name is
    /// read on again from each place its first word or sign stands at: the text times the name.
    /// </summary>
    /// <param name="holder">What the type a constructor is written after repeats; empty for a destructor's name, whose tilde is repeated.</param>
    /// <param name="repeated">What the text repeats.</param>
    [Theory]
    [InlineData("", "~ ")]
    [InlineData("a.", "a . ")]
    public void ASpacedNameThatRepeatsHowItBegins_IsSoughtInStepsLinearInTheTextAndIt(string holder, string repeated)
        => LinearWork.Holds(
            size =>
            {
                var search = holder.Length == 0 ? GraphSitesSearch.Named(new string('~', size) + "x", holder: null, typed: null, written: null, [])
                    : GraphSitesSearch.Named("new", string.Concat(Enumerable.Repeat(holder, size)) + "b", typed: true, written: null, []);
                var text = CodeText.Of(string.Concat(Enumerable.Repeat(repeated, 2 * size)));

                return () => Assert.Null(Assert.Single(GraphSitesSearch.HeldIn(text, [search])));
            },
            100);

    /// <summary>
    /// A name a source writes with white space is held by its words whole: white space stands between its words and signs, never
    /// within a word, and words the name parts are parted in the text too - as the language folds them, each word's first character
    /// Nim's own. Red where a word cut in two is taken for the name, where two words run together are, or where a fold reads the
    /// name's words as one.
    /// </summary>
    /// <param name="path">The file, whose name says how its names compare.</param>
    /// <param name="symbol">The symbol as a record writes it.</param>
    /// <param name="text">The file's text.</param>
    /// <param name="held">What of the symbol the text holds; null where it holds none.</param>
    [Theory]
    [InlineData("src/vec.cpp", "Vec::operator unsigned int", "operator  unsigned\n int() const;", "operator  unsigned\n int")]
    [InlineData("src/vec.cpp", "Vec::operator unsigned int", "operator unsignedint() const;", null)]
    [InlineData("src/vec.cpp", "Vec::operator bool", "operator bo ol() const;", null)]
    [InlineData("src/vec.cpp", "Vec::operator bool", "operatorbool() const;", null)]
    [InlineData("src/vec.cpp", "Vec::operator<<", "operator < <(int by);", "operator < <")]
    [InlineData("src/rates.nim", "Vec::operator Rates", "let r = operator Ra_tes + 1", "operator Ra_tes")]
    [InlineData("src/rates.nim", "Vec::operator Rates", "let r = operator rates + 1", null)]
    public void ASpacedName_IsHeldByItsWordsWhole(string path, string symbol, string text, string? held)
        => Assert.Equal(held, Assert.Single(GraphSitesSearch.HeldIn(CodeText.Of(text), [CodebaseGraphQueries.DeclarationSearchWithNoGraph(symbol).OfFile(path)])));

    /// <summary>
    /// A file's lines asked each on its own of a search seen by Nim's fold, as the <c>sites</c> search asks them, cost the lines,
    /// however long the key path sought is: where a run found begins is kept of the last places stepped to as many as the text
    /// has, when it has fewer than the longest run (SteppedPlaces), each kept place a step as it is made - here in lines the word
    /// begins in and runs on. Red where each line keeps
    /// as many as the longest key path holds, lines times the key path's length.
    /// </summary>
    [Fact]
    public void ANimFilesShortLines_AskedEachOnItsOwn_CostTheLines_HoweverLongTheKeyPathSought()
        => LinearWork.Holds(
            size =>
            {
                var search = GraphSitesSearch.Of("zzz", [$"{new string('k', size)}__value"]).ComparedAs(NameCase.Styled);
                List<string> lines = [.. Enumerable.Repeat("zzz_a", size)];

                return () => Assert.All(lines, line => Assert.Null(search.HeldIn(line)));
            },
            100);

    /// <summary>
    /// A search read by many files is made once a decision its files are read by - the fold their language compares names by,
    /// and Dart's unnamed constructor's forms where they are undecided - and handed back for every file read so
    /// (GraphSitesSearch.OfFile): steps linear in the files and the key paths together. Red where each file's read folds the
    /// forms and builds the key paths' search afresh, as many files as key paths taking their product.
    /// </summary>
    /// <param name="name">The name searched.</param>
    /// <param name="holder">Its holder, where it is one a language may call by its type's name alone; empty where it has none.</param>
    /// <param name="extension">The extension of every file it is asked of.</param>
    [Theory]
    [InlineData("zzz", "", ".sql")]
    [InlineData("new", "Cart", ".dart")]
    [InlineData("new", "Cart", ".py")]
    public void ASearchReadByManyFiles_IsMadeOnceADecision_InStepsLinearInTheFilesAndTheKeyPaths(string name, string holder, string extension)
        => LinearWork.Holds(
            size =>
            {
                var search = GraphSitesSearch.Named(name, holder.Length == 0 ? null : holder, typed: null, written: null, [.. Enumerable.Range(0, size).Select(at => $"key{at}__value")]);
                List<string> files = [.. Enumerable.Range(0, size).Select(at => $"src/file{at}{extension}")];

                return () => Assert.All(files, file => Assert.False(search.OfFile(file).Holds("x")));
            },
            10);

    /// <summary>
    /// A last name that holds a double underscore is looked for as one more form of the name, never as a key path an environment
    /// variable writes: the search's key paths are key paths alone, so what counts them counts no name among them. Red where the
    /// name is put among the key paths.
    /// </summary>
    [Fact]
    public void ALastNameThatHoldsADoubleUnderscore_IsAFormOfTheName_NeverAKeyPath()
    {
        var search = CodebaseGraphQueries.DeclarationSearchWithNoGraph("dbo.stg_stripe__payments");

        Assert.Equal("stg_stripe__payments", search.HeldIn("CREATE TABLE stg_stripe__payments (id int);"));
        Assert.DoesNotContain("stg_stripe__payments", search.Spellings);
        Assert.NotEmpty(search.Spellings);
    }

    /// <summary>
    /// A symbol that leaves nothing a source writes - a separator alone, a file's line however its file is written, nothing -
    /// holds no name, and is looked for by nothing: asked of one, the search refuses it, never ends a command as a defect
    /// later. Red where a file's line with no separator or dot before its colon, <c>Dockerfile:14</c>, is read as a name.
    /// </summary>
    /// <param name="symbol">The symbol as a record writes it.</param>
    [Theory]
    [InlineData("::")]
    [InlineData("\\")]
    [InlineData(".")]
    [InlineData("()")]
    [InlineData(" ")]
    [InlineData("src/Old.cs:14")]
    [InlineData("Dockerfile:14")]
    public void ASymbolThatHoldsNoName_IsLookedForByNothing(string symbol)
    {
        Assert.True(CodebaseGraphQueries.HoldsNoName(symbol));
        Assert.Equal("symbol", Assert.Throws<ArgumentException>(() => CodebaseGraphQueries.DeclarationSearchWithNoGraph(symbol)).ParamName);
    }

    /// <summary>
    /// A file's line is one reading wherever it is asked: digits alone after the last colon and something before it, the file
    /// the part before it; and a name, a key path a colon parts or a line left with no file is none. Asked whether the part
    /// before it is a file, a key path such as .NET's configuration writes one is no line.
    /// </summary>
    [Fact]
    public void AFilesLine_IsOneReading()
    {
        Assert.Equal(("Dockerfile", "14"), CodebaseGraphQueries.FileLine("Dockerfile:14"));
        Assert.Equal(("src/Old.cs", "14"), CodebaseGraphQueries.FileLine("src/Old.cs:14"));
        Assert.Null(CodebaseGraphQueries.FileLine(":14"));
        Assert.Null(CodebaseGraphQueries.FileLine("Old:"));
        Assert.Null(CodebaseGraphQueries.FileLine("Payments:TimeoutSeconds"));
        Assert.Null(CodebaseGraphQueries.FileLine("Servers:0", file => file.Contains('/', StringComparison.Ordinal)));
        Assert.True(CodebaseGraphQueries.NamesAFile("Dockerfile:14"));
        Assert.False(CodebaseGraphQueries.HoldsNoName("Payments:TimeoutSeconds"));

        // Where the part before the colon is asked whether it is a file, one that is none is a key path whose last place is
        // digits, its digits however many: a name, searched as one.
        Assert.True(CodebaseGraphQueries.HoldsNoName("Old:99999999999"));
        Assert.False(CodebaseGraphQueries.HoldsNoName("Old:99999999999", file => file == "src/Old.cs"));
        Assert.NotNull(CodebaseGraphQueries.DeclarationSearchWithNoGraph("Old:99999999999", file => file == "src/Old.cs"));
    }

    /// <summary>
    /// A literal is read as a source writes one - its value in its quotes, single or double, or a number, a sign or a point
    /// before its digits, read whole - and a name, a name with digits in it, a key path a configuration's separator parts
    /// that begins with a digit, or quotes round white space alone, is none. Red where a symbol that begins with a digit is
    /// read as a number whatever follows it: <c>2FA:Enabled</c>, <c>2FA</c> and <c>2FA.Enabled</c> were.
    /// </summary>
    /// <param name="symbol">The symbol as a record writes it.</param>
    /// <param name="value">The literal's value; null where it writes none.</param>
    [Theory]
    [InlineData("\"application/json\"", "application/json")]
    [InlineData(" 'Home' ", "Home")]
    [InlineData("30", "30")]
    [InlineData("-1.5", "-1.5")]
    [InlineData(".5", ".5")]
    [InlineData("Rate2", null)]
    [InlineData("2FA:Enabled", null)]
    [InlineData("2FA__Enabled", null)]
    [InlineData("2FA", null)]
    [InlineData("2FA.Enabled", null)]
    [InlineData("1__000", null)]
    [InlineData("1_000", "1_000")]
    [InlineData("1e-5", "1e-5")]
    [InlineData("0x1F", "0x1F")]
    [InlineData("30L", "30L")]
    [InlineData("1.5f", "1.5f")]
    [InlineData("100u64", "100u64")]
    [InlineData("1usize", "1usize")]
    [InlineData("\"  \"", null)]
    [InlineData("\"", null)]
    [InlineData("-", null)]
    public void ALiteral_IsReadAsASourceWritesOne(string symbol, string? value)
        => Assert.Equal(value, CodebaseGraphQueries.LiteralValue(symbol));
}
