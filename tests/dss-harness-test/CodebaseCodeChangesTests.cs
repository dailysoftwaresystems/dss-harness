using DssHarness.Core;
using DssHarness.Core.Codebase;

namespace DssHarness.Tests;

/// <summary>
/// What of the code a change changed (<see cref="CodebaseCodeChanges"/>): each declaration by its symbol with its own tokens
/// before and after, and by what its references bind to - never by lines and never by file - and the tests that then run.
/// </summary>
public sealed class CodebaseCodeChangesTests
{
    private const string Cart = "src/Cart.cs";
    private const string Part = "src/Cart.Part.cs";
    private const string Usings = "src/Usings.cs";

    private const string CartText = """
        using System;
        using System.Text;

        namespace Shop
        {
            /// <summary>A cart.</summary>
            [Obsolete("no more")]
            public partial class Cart
            {
                private int _count = 1;

                private int _held;

                /// <summary>Adds.</summary>
                public int Add(int more)
                {
                    var text = new StringBuilder("a");
                    return _count + more + text.Length;
                }

                public int Total() => _held;

        #if DEBUG
                public int Newer() => 10;
        #endif
            }

            public class Basket(int size)
            {
                public int Size() => size;
            }

            public enum Kind { First, Second = 4, Third }

            public static class Money
            {
                public static int Paid() => Pay.Now();

                public static int Free() => 0;
            }
        }

        namespace Shop.Near { public static class Coin { public static int Now() => 1; } }

        namespace Shop.Far { public static class Coin { public static int Now() => 2; } }

        """;

    private const string PartText = "namespace Shop;\n\npublic partial class Cart\n{\n    public int Held() => 3;\n}\n";

    private const string UsingsText = "global using Pay = Shop.Near.Coin;\n";

    private const string TestsText = """
        using Shop;

        public class CartTests
        {
            private readonly Cart _cart = new();

            [Fact] public void Adds() => Assert.Equal(1, _cart.Add(1));
            [Fact] public void Totals() => Assert.Equal(1, _cart.Total());
            [Fact] public void Holds() => Assert.Equal(1, _cart.Held());
            [Fact] public void Newer() => Assert.Equal(1, _cart.Newer());
        }

        public class OtherTests
        {
            [Fact] public void Sizes() => Assert.Equal(1, new Basket(1).Size());
            [Fact] public void Pays() => Assert.Equal(1, Money.Paid());
            [Fact] public void Frees() => Assert.Equal(1, Money.Free());
            [Fact] public void Seconds() => Assert.Equal(4, (int)Kind.Second);
            [Fact] public void Thirds() => Assert.Equal(5, (int)Kind.Third);
        }

        """;

    private static readonly Lazy<AffectedTree> Shop = new(() => AffectedTree.Bound((Cart, CartText.ReplaceLineEndings("\n")), (Part, PartText), (Usings, UsingsText), ("tests/CartTests.cs", TestsText.ReplaceLineEndings("\n"))));

    /// <summary>Edits of the shop that change none of its code, each by its name.</summary>
    private static readonly Dictionary<string, Func<(string Path, string Text)[]>> Same = new(StringComparer.Ordinal)
    {
        ["a comment"] = () => [(Cart, Edited("            return _count", "            // Why.\n            return /* so */ _count"))],
        ["a doc comment"] = () => [(Cart, Edited("<summary>A cart.</summary>", "<summary>A cart that holds.</summary>\n    /// <remarks>More.</remarks>"))],
        ["a doc comment of a member"] = () => [(Cart, Edited("        /// <summary>Adds.</summary>\n", string.Empty))],
        ["white space and line ends"] = () => [(Cart, Edited("        private int _held;\n", "\n\n        private   int _held ;  \n\n").Replace("\n", "\r\n", StringComparison.Ordinal))],
        ["a line broken elsewhere"] = () => [(Cart, Edited("_count + more + text.Length", "_count\n                + more\n                + text.Length"))],
        ["a region"] = () => [(Cart, Edited("        public int Total() => _held;\n", "        #region Totals\n        public int Total() => _held;\n        #endregion\n"))],
        ["a pragma"] = () => [(Cart, Edited("        public int Total() => _held;\n", "        #pragma warning disable CS0169\n        public int Total() => _held;\n        #pragma warning restore CS0169\n"))],
        ["a nullable directive"] = () => [(Cart, $"#nullable disable\n{Text}")],
        ["usings added, sorted and taken out"] = () => [(Cart, Edited("using System;\nusing System.Text;\n", "using System.Text;\nusing System.Linq;\nusing System;\n")), (Part, "using System.IO;\n\n" + PartText)],
        ["members moved within the type"] = () => [(Cart, Edited("        public int Total() => _held;\n", string.Empty).Replace("        private int _count = 1;\n", "        public int Total() => _held;\n\n        private int _count = 1;\n", StringComparison.Ordinal))],
        ["a member moved to another part"] = () => [(Cart, Edited("        public int Total() => _held;\n", string.Empty)), (Part, PartText.Replace("}\n", "    public int Total() => _held;\n}\n", StringComparison.Ordinal))],
        ["a member moved to a part of its own"] = () => [(Cart, Edited("        public int Total() => _held;\n", string.Empty)), ("src/Cart.Total.cs", "namespace Shop;\n\npublic partial class Cart\n{\n    public int Total() => _held;\n}\n")],
        ["a type moved to another file"] = () => [(Cart, Edited(Basket, string.Empty)), ("src/Basket.cs", $"namespace Shop\n{{\n{Basket}}}\n")],
        ["a block namespace for a file-scoped one"] = () => [(Part, "namespace Shop\n{\n    public partial class Cart\n    {\n        public int Held() => 3;\n    }\n}\n")],
        ["a literal spelt otherwise"] = () => [(Cart, Edited("new StringBuilder(\"a\")", "new StringBuilder(\"\\u0061\")"))],
    };

    /// <summary>Edits of the shop that change some of its code, each by its name, with the declarations changed and the tests that then run.</summary>
    private static readonly Dictionary<string, (Func<(string Path, string Text)[]> Made, string[] Changed, string[] Tests)> Otherwise = new(StringComparer.Ordinal)
    {
        // The edit of the one commit measured: a comment of the class every test makes, and one of its methods.
        ["a comment and one method"] = (() => [(Cart, Edited("<summary>A cart.</summary>", "<summary>Another.</summary>").Replace("_count + more", "_count - more", StringComparison.Ordinal))], ["Shop.Cart.Add own"], ["CartTests.Adds"]),
        ["a signature"] = (() => [(Cart, Edited("public int Total() => _held;", "public long Total() => _held;"))], ["Shop.Cart.Total own"], ["CartTests.Totals"]),
        ["an attribute of a member"] = (() => [(Cart, Edited("public int Total()", "[Obsolete] public int Total()"))], ["Shop.Cart.Total own"], ["CartTests.Totals"]),
        ["a member added"] = (() => [(Cart, Edited("        public int Total()", "        public int More() => 1;\n\n        public int Total()"))], ["Shop.Cart.More own"], []),
        ["a field with no value"] = (() => [(Cart, Edited("private int _held;", "private volatile int _held;"))], ["Shop.Cart._held own"], ["CartTests.Totals"]),
        ["an initializer"] = (() => [(Cart, Edited("_count = 1", "_count = 2"))], ["Shop.Cart._count"], ["CartTests.Adds", "CartTests.Holds", "CartTests.Newer", "CartTests.Totals"]),
        ["an attribute of a field with a value"] = (() => [(Cart, Edited("private int _count = 1", "[NonSerialized] private int _count = 1"))], ["Shop.Cart._count own"], ["CartTests.Adds"]),
        ["a type's attribute"] = (() => [(Cart, Edited("[Obsolete(\"no more\")]", "[Obsolete(\"some\")]"))], ["Shop.Cart"], ["CartTests.Adds", "CartTests.Holds", "CartTests.Newer", "CartTests.Totals"]),
        ["a primary constructor"] = (() => [(Cart, Edited("Basket(int size)", "Basket(int size = 2)"))], ["Shop.Basket making"], ["OtherTests.Sizes"]),
        ["a member under a condition"] = (() => [(Cart, Edited("Newer() => 10", "Newer() => 11"))], ["Shop.Cart.Newer own"], ["CartTests.Newer"]),
        ["a member of an enum before others"] = (() => [(Cart, Edited("Second = 4", "Second = 5"))], ["Shop.Kind.Second own", "Shop.Kind.Third own"], ["OtherTests.Seconds", "OtherTests.Thirds"]),
        ["a global using"] = (() => [(Usings, "global using Pay = Shop.Far.Coin;\n")], ["Shop.Money.Paid own rebound"], ["OtherTests.Pays"]),
    };

    /// <summary>The names of <see cref="Same"/>.</summary>
    public static TheoryData<string> OfTheSame => [.. Same.Keys];

    /// <summary>The names of <see cref="Otherwise"/>.</summary>
    public static TheoryData<string> OfOthers => [.. Otherwise.Keys];

    private static string Text => CartText.ReplaceLineEndings("\n");

    private const string Basket = "    public class Basket(int size)\n    {\n        public int Size() => size;\n    }\n";

    /// <summary>An edit that leaves every declaration's tokens as they were, and what they bind to, is no change of the code, and runs no test.</summary>
    /// <param name="edit">The edit.</param>
    [Theory]
    [MemberData(nameof(OfTheSame))]
    public void AnEditOfNoCode_IsNoChange(string edit)
    {
        var made = Same[edit]();
        Assert.Contains(made, file => !Shop.Value.Has(file.Path) || Shop.Value.TextOf(file.Path) != file.Text);

        Assert.Empty(Said(Shop.Value.BoundWith(made).ChangesSince(Shop.Value)));
    }

    /// <summary>An edit of a declaration's code is a change of that declaration alone - of what of it says otherwise - and runs the tests that reach it.</summary>
    /// <param name="edit">The edit.</param>
    [Theory]
    [MemberData(nameof(OfOthers))]
    public void AnEditOfCode_IsAChangeOfTheDeclarationsWhoseCodeItIs_AndNoOther(string edit)
    {
        var (made, changed, tests) = Otherwise[edit];
        var after = Shop.Value.BoundWith(made());
        var changes = after.ChangesSince(Shop.Value);

        Assert.Equal(changed, Said(changes));
        Assert.Equal(tests, after.AffectedSince(Shop.Value, [.. changes]).Tests.Select(test => test.Qualified).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// A member's declared type says what its initializer runs - a <c>new()</c>, a <c>[]</c>, a conversion, one of a method
    /// group -: where that is another, its tokens the same, the whole member changed, which what makes its type meets; where
    /// it is the same, only what names the member does.
    /// </summary>
    /// <param name="was">The member before.</param>
    /// <param name="made">The member now.</param>
    /// <param name="whole">Whether what makes the type runs otherwise.</param>
    [Theory]
    [InlineData("private readonly Store _held = new();", "private readonly SqlStore _held = new();", true)]
    [InlineData("private readonly Bag _held = [];", "private readonly Sack _held = [];", true)]
    [InlineData("private readonly Money _held = 5;", "private readonly Price _held = 5;", true)]
    [InlineData("private readonly System.Func<int, int> _held = Sums.Half;", "private readonly System.Func<double, double> _held = Sums.Half;", true)]
    [InlineData("private readonly Store _held = new Store();", "private readonly object _held = new Store();", false)]
    [InlineData("private readonly int _held = 1;", "private readonly long _held = 1;", false)]
    public void AMembersTypeChanged_IsMetByWhatMakesItsType_WhereItsInitializerRunsAnother(string was, string made, bool whole)
    {
        const string Kinds = """
            public class Store { public Store() { } }
            public class SqlStore { public SqlStore() { } }
            public class Bag : System.Collections.Generic.List<int> { }
            public class Sack : System.Collections.Generic.List<int> { }
            public class Money { public static implicit operator Money(int of) => new(); }
            public class Price { public static implicit operator Price(int of) => new(); }
            public static class Sums { public static int Half(int of) => of / 2; public static double Half(double of) => of / 2; }

            """;
        var before = AffectedTree.Bound(
            ("src/Kinds.cs", Kinds.ReplaceLineEndings("\n")),
            (Cart, $"public class Cart\n{{\n    {was}\n\n    public object Held() => _held;\n}}\n"),
            ("tests/CartTests.cs", "public class CartTests\n{\n    [Fact] public void Helds() => Assert.NotNull(new Cart().Held());\n    [Fact] public void Makes() => Assert.NotNull(new Cart());\n}\n"));
        var after = before.BoundWith((Cart, before.TextOf(Cart).Replace(was, made, StringComparison.Ordinal)));
        var changes = after.ChangesSince(before);

        Assert.Equal([whole ? "Cart._held" : "Cart._held own"], Said(changes));
        Assert.Equal(whole ? ["CartTests.Helds", "CartTests.Makes"] : ["CartTests.Helds"], after.AffectedSince(before, [.. changes]).Tests.Select(test => test.Qualified).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// What else changed of a member with an initializer runs what its own type's constructor does with it: one that calls the
    /// delegate it holds as one that reads it - the initializer's own run, which no code writes, being none.
    /// </summary>
    /// <param name="total">What the constructor gives.</param>
    /// <param name="tests">The tests that then run.</param>
    [Theory]
    [InlineData("_round(n)", "Makes")]
    [InlineData("_round.GetHashCode()", "Makes")]
    [InlineData("n", "")]
    public void AConstructorThatCallsWhatAMemberHolds_IsAReferenceToIt(string total, string tests)
    {
        var before = AffectedTree.Bound(
            (Cart, $"public class Cart\n{{\n    private readonly System.Func<int, int> _round = x => x / 2;\n\n    public int Total;\n\n    public Cart(int n) {{ Total = {total}; }}\n}}\n"),
            ("tests/CartTests.cs", "public class CartTests\n{\n    [Fact] public void Makes() => Assert.Equal(1, new Cart(3).Total);\n}\n"));
        var after = before.BoundWith((Cart, before.TextOf(Cart).Replace("private readonly System", "[System.NonSerialized] private readonly System", StringComparison.Ordinal)));
        var changes = after.ChangesSince(before);

        Assert.Equal(["Cart._round own"], Said(changes));
        Assert.Equal(tests, string.Join(' ', after.AffectedSince(before, [.. changes]).Tests.Select(test => test.Qualified["CartTests.".Length..])));
    }

    /// <summary>
    /// What several constructors of a type run before their own code is said once, of the type's initialization, which no file declares: an attribute of a
    /// member it gives a value runs the tests of what reads the member, as where one constructor runs it alone, and none that only makes one. Red where
    /// what is said of that initialization is looked for in the files that declare it, or in the projects' alone.
    /// </summary>
    /// <param name="code">The type, <c>_a</c> given a value.</param>
    /// <param name="other">Another part of it, in a file of its own: one a generator writes where it says so; none where that is empty.</param>
    [Theory]
    [InlineData("public class Cart { private int _a = 1; private int _b = 2; public Cart() { } public Cart(int n) { } public int A() => _a; public int B() => _b; }", "")]
    [InlineData("public class Cart { private int _a = 1; private int _b = 2; public Cart(int n) { } public int A() => _a; public int B() => _b; }", "")]
    [InlineData("public partial class Cart { private int _a = 1; public int A() => _a; public int B() => _b; }", "public partial class Cart { private int _b = 2; public Cart() { } public Cart(int n) { } }")]
    [InlineData("public class Cart(int size) { private int _a = 1; private int _b = size; public Cart() : this(1) { } public int A() => _a; public int B() => _b; }", "")]
    [InlineData("public record Cart(int Size) { private readonly int _a = 1; private readonly int _b = 2; public int A() => _a; public int B() => _b; }", "")]
    [InlineData("public partial class Cart { private int _a = 1; public int A() => _a; public int B() => 2; }", "// <auto-generated/>\npublic partial class Cart { public Cart(int n) { } }")]
    public void AnAttributeOfAMemberSeveralConstructorsInitialize_RunsWhatReadsIt_AndNothingThatOnlyMakesTheType(string code, string other)
    {
        var before = AffectedTree.Bound(
            (Cart, code),
            (other.StartsWith("//", StringComparison.Ordinal) ? "src/Cart.g.cs" : "src/Cart.More.cs", other),
            ("tests/CartTests.cs", "public class CartTests\n{\n    [Fact] public void Reads() => Assert.Equal(1, new Cart(3).A());\n    [Fact] public void Others() => Assert.Equal(2, new Cart(3).B());\n    [Fact] public void Makes() => Assert.NotNull(new Cart(3));\n}\n"));
        var after = before.BoundWith((Cart, code.Replace("private int _a", "[System.NonSerialized] private int _a", StringComparison.Ordinal).Replace("private readonly int _a", "[System.NonSerialized] private readonly int _a", StringComparison.Ordinal)));
        var changes = after.ChangesSince(before);

        Assert.Equal(["Cart._a own"], Said(changes));
        Assert.Equal(["CartTests.Reads"], after.AffectedSince(before, [.. changes]).Tests.Select(test => test.Qualified));
    }

    /// <summary>
    /// Where the link of the changed tree says not which nodes it linked otherwise, what a change moved is still told without a look at
    /// what a compiler binds: as many steps beside a file of a thousand members that did not change as beside one of ten.
    /// Red where every node of the graph is asked whose file holds it.
    /// </summary>
    [Fact]
    public void WhatChanged_IsToldInAsManySteps_HoweverMuchCodeACompilerBindsStandsBesideIt()
    {
        static long Steps(int members)
        {
            const string Code = "public class Cart { public int A() => 1; }\n";
            var before = AffectedTree.Bound((Cart, Code), ("src/Beside.cs", $"public class Beside {{ {string.Concat(Enumerable.Range(0, members).Select(at => $"public int M{at}() => {at}; "))} }}\n"));
            var after = before.BoundWith((Cart, Code.Replace("=> 1", "=> 2", StringComparison.Ordinal)));
            IReadOnlyList<GraphAffecting> changes = [];
            var steps = Work.Counted(() => changes = after.ChangesSince(before));
            Assert.Equal(["Cart.A own"], Said(changes));
            return steps;
        }

        Assert.Equal(Steps(10), Steps(1000));
    }

    /// <summary>A type whose head names another as a type argument makes none of it, by being named or by being made: a change of what the other is made with runs what makes that other alone.</summary>
    [Fact]
    public void ATypeWhoseHeadNamesAnother_MakesNoneOfIt()
    {
        const string Orders = "src/Orders.cs";
        const string Code = "public class Order { private int _n = 1; }\npublic class Check : System.IEquatable<Order> { public bool Equals(Order? other) => true; }\n";
        var before = AffectedTree.Bound(
            (Orders, Code),
            ("tests/OrderTests.cs", "public class OrderTests\n{\n    [Fact] public void Asks() => Assert.False(Is(new object()));\n    [Fact] public void Checks() => Assert.NotNull(new Check());\n    [Fact] public void Makes() => Assert.NotNull(new Order());\n    private static bool Is(object of) => of is Check;\n}\n"));
        var after = before.BoundWith((Orders, Code.Replace("_n = 1", "_n = 2", StringComparison.Ordinal)));

        Assert.Equal(["OrderTests.Makes"], after.AffectedSince(before, [.. after.ChangesSince(before)]).Tests.Select(test => test.Qualified).Order(StringComparer.Ordinal));
    }

    /// <summary>The order a record's values are declared in is what its compiler prints it by: moved, what prints one runs, at once or as a record built on it, and no test that only makes or reads one; a private one is printed by none. Where each is given a value too, what makes one runs as well, and no test that only names the type.</summary>
    /// <param name="was">What the edit takes the place of.</param>
    /// <param name="made">What it puts there.</param>
    /// <param name="changed">What is changed; none where that is empty.</param>
    /// <param name="tests">The tests that then run.</param>
    [Theory]
    [InlineData("public int A { get; init; } public int B { get; init; }", "public int B { get; init; } public int A { get; init; }", "Line printed", "Nears Prints")]
    [InlineData("private int X { get; set; } private int Y { get; set; }", "private int Y { get; set; } private int X { get; set; }", "", "")]
    [InlineData("public string C { get; init; } = string.Empty; public string D { get; init; } = string.Empty;", "public string D { get; init; } = string.Empty; public string C { get; init; } = string.Empty;", "Word making, printed", "Spells Words")]
    public void TheOrderOfARecordsValues_IsMetByWhatPrintsOne(string was, string made, string changed, string tests)
    {
        const string Lines = "src/Lines.cs";
        const string Code = "public record Line { public int A { get; init; } public int B { get; init; } private int X { get; set; } private int Y { get; set; } }\npublic record Near : Line { }\npublic record Word { public string C { get; init; } = string.Empty; public string D { get; init; } = string.Empty; }\n";
        var before = AffectedTree.Bound(
            (Lines, Code),
            ("tests/LineTests.cs", "public class LineTests\n{\n    [Fact] public void Prints() => Assert.NotNull(new Line().ToString());\n    [Fact] public void Nears() => Assert.NotNull(new Near().ToString());\n    [Fact] public void Makes() => Assert.NotNull(new Line());\n    [Fact] public void Reads() => Assert.Equal(0, new Line().A);\n    [Fact] public void Words() => Assert.NotNull(new Word().ToString());\n    [Fact] public void Spells() => Assert.NotNull(new Word());\n    [Fact] public void Asks() => Assert.False(Is(new object()));\n    private static bool Is(object of) => of is Word;\n}\n"));
        Assert.Contains(was, Code, StringComparison.Ordinal);
        var after = before.BoundWith((Lines, Code.Replace(was, made, StringComparison.Ordinal)));
        var changes = after.ChangesSince(before);

        Assert.Equal(changed, string.Join(' ', Said(changes)));
        Assert.Equal(tests, string.Join(' ', after.AffectedSince(before, [.. changes]).Tests.Select(test => test.Qualified["LineTests.".Length..]).Order(StringComparer.Ordinal)));
    }

    /// <summary>What else than its initializer changed of a record's property runs what reads it - its compiler's own <c>ToString</c> among it - and no test that only makes the record.</summary>
    [Fact]
    public void AnAttributeOfARecordsValue_IsMetByWhatItsCompilerMakesToReadIt()
    {
        const string Line = "src/Line.cs";
        const string Code = "public record Line { public int Count { get; init; } = 1; }\n";
        var before = AffectedTree.Bound(
            (Line, Code),
            ("tests/LineTests.cs", "public class LineTests\n{\n    [Fact] public void Prints() => Assert.NotNull(new Line().ToString());\n    [Fact] public void Makes() => Assert.NotNull(new Line());\n}\n"));
        var after = before.BoundWith((Line, Code.Replace("public int", "[System.Obsolete] public int", StringComparison.Ordinal)));
        var changes = after.ChangesSince(before);

        Assert.Equal(["Line.Count own"], Said(changes));
        Assert.Equal(["LineTests.Prints"], after.AffectedSince(before, [.. changes]).Tests.Select(test => test.Qualified));
    }

    /// <summary>A type's base changed is its head: what makes it and what is built on it run, and no test that only calls a member another type declares.</summary>
    [Fact]
    public void ABaseChanged_IsItsTypesHead_WhichWhatIsBuiltOnItMeets()
    {
        const string Types = "src/Types.cs";
        const string Code = "public class One { public virtual int Is() => 1; }\npublic class Two : One { }\npublic class Mid : One { }\npublic class Last : Mid { }\npublic static class Apart { public static int Is() => 3; }\n";
        var before = AffectedTree.Bound(
            (Types, Code),
            ("tests/TypeTests.cs", "public class TypeTests\n{\n    [Fact] public void Makes() => new Last();\n    [Fact] public void Another() => new Two();\n    [Fact] public void Beside() => Apart.Is();\n}\n"));
        var after = before.BoundWith((Types, Code.Replace("Mid : One", "Mid : Two", StringComparison.Ordinal)));
        var changes = after.ChangesSince(before);

        Assert.Equal(["Mid"], Said(changes).Where(change => !change.EndsWith("rebound", StringComparison.Ordinal)));
        Assert.Equal(["TypeTests.Makes"], after.AffectedSince(before, [.. changes]).Tests.Select(test => test.Qualified));
    }

    /// <summary>
    /// A static field's or property's initializer changed runs the tests whose code reads it, and never those that make a
    /// value of its type or use another member; a static constructor changed, those that read or call what it stores to - by a
    /// store, an item's, or a call made on it - and, where it stores to nothing, all that use its type.
    /// </summary>
    /// <param name="was">What the edit takes the place of.</param>
    /// <param name="made">What it puts there.</param>
    /// <param name="changed">The declaration changed.</param>
    /// <param name="tests">The tests that then run.</param>
    [Theory]
    [InlineData("Rate = 1", "Rate = 2", "Table.Rate own", "Rates")]
    [InlineData("Name { get; } = 1", "Name { get; } = 2", "Table.Name own", "Names")]
    [InlineData("Set = 3", "Set = 4", "Table.static Table own", "Adds Sets")]
    [InlineData("Fill() => 4", "Fill() => 5", "Table.Fill own", "Adds Sets")]
    [InlineData("Log.Say()", "Log.Say(2)", "Log.static Log own", "Says")]
    [InlineData("Noted = 1", "Noted = 2", "Quiet.Quiet own", "Quiets")]
    public void AStaticMembersValue_IsMetByWhatReadsIt_AndByNoOtherUseOfItsType(string was, string made, string changed, string tests)
    {
        const string Types = "src/Table.cs";
        const string Code = """
            using System.Collections.Generic;

            public class Table
            {
                public static int Rate = 1;

                public static int Name { get; } = 1;

                public static int Set;

                private static readonly Dictionary<int, int> Map = new();

                static Table()
                {
                    Set = 3;
                    Map.Add(1, Fill());
                }

                private static int Fill() => 4;

                public static int Added() => Map.Count;

                public int Size() => 1;
            }

            public static class Log
            {
                static Log() { Log.Say(); }

                public static int Say(int more = 1) => more;
            }

            public class Quiet
            {
                public Quiet() { Noted = 1; }

                public int Noted;
            }

            """;
        var before = AffectedTree.Bound(
            (Types, Code.ReplaceLineEndings("\n")),
            ("tests/TableTests.cs", "public class TableTests\n{\n    [Fact] public void Rates() => Assert.Equal(1, Table.Rate);\n    [Fact] public void Names() => Assert.Equal(1, Table.Name);\n    [Fact] public void Sets() => Assert.Equal(3, Table.Set);\n    [Fact] public void Adds() => Assert.Equal(1, Table.Added());\n    [Fact] public void Sizes() => Assert.Equal(1, new Table().Size());\n    [Fact] public void Says() => Assert.Equal(1, Log.Say());\n    [Fact] public void Quiets() => Assert.NotNull(new Quiet());\n}\n"));
        Assert.Contains(was, Code, StringComparison.Ordinal);
        var after = before.BoundWith((Types, Code.ReplaceLineEndings("\n").Replace(was, made, StringComparison.Ordinal)));
        var changes = after.ChangesSince(before);

        Assert.Equal([changed], Said(changes));
        Assert.Equal(tests.Split(' '), after.AffectedSince(before, [.. changes]).Tests.Select(test => test.Qualified["TableTests.".Length..]).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// The tokens every other language's reader reads tell its changes as C#'s do: a comment, a blank line, code laid out
    /// otherwise and an import of nothing used are none; a token of a declaration is that declaration.
    /// </summary>
    [Theory]
    [InlineData("a.py", "import os\n\n\ndef add(one):\n    return one + 1\n\n\ndef take(one):\n    return one\n", "import os\nimport sys\n\n# Adds.\ndef add(one):\n    \"\"\"Adds.\"\"\"\n    return (one +\n            1)\n\n\ndef take(one):\n    return one\n", null)]
    [InlineData("a.py", "def add(one):\n    if one:\n        one = 2\n    return one\n", "def add(one):\n    # Why.\n    if one:\n        one = 2\n\n    return one  # So.\n", "")]
    [InlineData("a.py", "def add(one):\n    if one:\n        one = 2\n        one = 3\n    return one\n", "def add(one):\n    if one:\n        one = 2\n    one = 3\n    return one\n", "add")]
    [InlineData("a.js", "import { x } from './b.js';\nexport function add(one) {\n  return one + 1;\n}\nexport function take(one) { return one; }\n", "import { x, y } from './b.js';\n// Adds.\nexport function add(one)\n{\n  /* so */\n  return one\n    + 1;\n}\nexport function take(one) { return one; }\n", "")]
    [InlineData("a.js", "export function add(one) {\n  return one + 1;\n}\nexport function take(one) { return one; }\n", "export function add(one) {\n  return one + 2;\n}\nexport function take(one) { return one; }\n", "add")]
    [InlineData("a.js", "export function add(one) {\n  return one;\n}\n", "export function add(one) {\n  return\n  one;\n}\n", "add")]
    [InlineData("a.js", "export function add(one, two) {\n  one = two\n  ++one\n}\n", "export function add(one, two) {\n  one = two++\n  one\n}\n", "add")]
    [InlineData("a.ts", "export function add(one: number): number {\n  return one + 1;\n}\n", "/** Adds. */\nexport function add(\n  one: number): number {\n  return one + 1;\n}\n", "")]
    [InlineData("a.ts", "export function add(one: number): number {\n  return one + 1;\n}\n", "export function add(one: string): number {\n  return one + 1;\n}\n", "add")]
    [InlineData("a.php", "<?php\nnamespace Shop;\nuse Shop\\One;\nfunction add($one) { return $one + 1; }\nfunction take($one) { return $one; }\n", "<?php\nnamespace Shop;\nuse Shop\\Two;\nuse Shop\\One;\n# Adds.\nfunction add($one)\n{\n    return $one + 1; // So.\n}\nfunction take($one) { return $one; }\n", "")]
    [InlineData("a.php", "<?php\nfunction add($one) { return $one + 1; }\nfunction take($one) { return $one; }\n", "<?php\nfunction add($one) { return $one + 2; }\nfunction take($one) { return $one; }\n", "add")]
    [InlineData("a.dart", "import 'dart:io';\n\nint add(int one) => one + 1;\n\nint take(int one) => one;\n", "import 'dart:async';\nimport 'dart:io';\n\n/// Adds.\nint add(int one) =>\n    one + 1;\n\nint take(int one) => one;\n", "")]
    [InlineData("a.dart", "int add(int one) => one + 1;\n\nint take(int one) => one;\n", "int add(int one) => one + 2;\n\nint take(int one) => one;\n", "add")]
    [InlineData("a.c", "#include <stdio.h>\n\nint add(int one)\n{\n    return one + 1;\n}\n\nint take(int one) { return one; }\n", "#include <stdio.h>\n#include <stdlib.h>\n\n/* Adds. */\nint add(int one) {\n    return one + 1; // So.\n}\n\nint take(int one) { return one; }\n", "")]
    [InlineData("a.cpp", "using namespace std;\n\nint add(int one)\n{\n    return one + 1;\n}\n\nint take(int one) { return one; }\n", "int add(int one)\n{\n#pragma region a\n    return one + 1;\n#pragma endregion\n}\n\nint take(int one) { return one; }\n", "")]
    [InlineData("a.cpp", "int add(int one)\n{\n    return one + 1;\n}\n\nint take(int one) { return one; }\n", "int add(int one)\n{\n    return one + 2;\n}\n\nint take(int one) { return one; }\n", "add")]
    [InlineData("a.cpp", "struct P { int x; int y; };\n", "struct P { int x; long y; };\n", "P layout P.y")]
    [InlineData("a.cpp", "struct P { int x; int y; };\n", "struct P\n{\n    int x;\n    int y;\n};\n", "")]
    [InlineData("a.cpp", "struct P { int x; };\n", "struct P { int x; int y; };\n", "P layout P.y")]
    [InlineData("a.cpp", "struct P { int x; int y; };\n", "struct P { int y; int x; };\n", "P layout")]
    [InlineData("a.cpp", "struct P {\n    int x;\n    int y;\n};\n", "struct P {\n    int y;\n    int x;\n};\n", "P layout")]
    [InlineData("a.cpp", "struct P { static int x; static int y; };\n", "struct P { static int y; static int x; };\n", "")]
    [InlineData("a.cpp", "struct P { int x; int y; };\n", "struct P final { int x; int y; };\n", "P")]
    [InlineData("a.cpp", "struct P { int x() { return 1; } int y() { return 1; } };\n", "struct P { int x() { return 1; } int y() { return 2; } };\n", "P.y")]
    [InlineData("a.cpp", "int a = 1, b = 2;\n", "int a = 1, b = 3;\n", "b")]
    [InlineData("a.cpp", "int a = 1, b = 2;\n", "int a = 1; int b = 2;\n", "")]
    [InlineData("a.cpp", "int a = 1;\n", "int a = 1, b = 2;\n", "b")]
    [InlineData("a.cpp", "int a = 1, *b = 0;\n", "long a = 1, *b = 0;\n", "a b")]
    [InlineData("a.cpp", "int a = 1, *b = 0;\n", "int a = 1, **b = 0;\n", "b")]
    [InlineData("a.cpp", "enum E { A, B };\n", "enum E { A, B = 3 };\n", "B")]
    [InlineData("a.cpp", "enum E { A, B };\n", "enum E { A, B, C };\n", "C")]
    [InlineData("a.cpp", "int f() { return 1; } int g() { return 1; }\n", "int f() { return 1; } int g() { return 2; }\n", "g")]
    [InlineData("a.c", "struct P { int x; int y; };\n", "struct P { int x; long y; };\n", "P layout P.y")]
    [InlineData("a.c", "struct P { int x; int y; };\n", "struct P { int x; };\n", "P layout P.y")]
    [InlineData("a.c", "enum E { A, B };\n", "enum E { A, C, B };\n", "B own C")]
    [InlineData("a.c", "enum E { A, B };\n", "enum E { B, A };\n", "A own B own")]
    [InlineData("a.c", "enum E { A = 1, B };\n", "enum E { A = 2, B };\n", "A B own")]
    [InlineData("a.c", "int f(void) { return 1; } int g(void) { return 1; }\n", "int f(void) { return 1; } int g(void) { return 2; }\n", "g")]
    [InlineData("a.css", ".a { color: red; }\n.b { color: red; }\n", "/* A. */\n.a { color: red; }\n\n.b { color: red; }\n", "")]
    [InlineData("a.css", ".a { color: red; }\n.b { color: red; }\n", ".a { color: blue; }\n.b { color: red; }\n", ".a")]
    [InlineData("a.json", "{ \"one\": 1, \"two\": [1, 2] }\n", "{\n  \"one\": 1,\n  \"two\": [\n    1, 2\n  ]\n}\n", "")]
    [InlineData("a.yml", "# One.\none: 1\ntwo:\n  - a\n", "one: 1\n\ntwo:\n    - a # So.\n", "")]
    [InlineData("a.props", "<Project>\n  <PropertyGroup><One>1</One></PropertyGroup>\n</Project>\n", "<Project>\n  <!-- One. -->\n  <PropertyGroup>\n    <One>1</One>\n  </PropertyGroup>\n</Project>\n", "")]
    [InlineData("a.py", "from json import loads\n\n\ndef take(one):\n    return loads(one)\n", "from simplejson import loads\n\n\ndef take(one):\n    return loads(one)\n", "take rebound")]
    [InlineData("a.js", "import { format } from 'date-fns';\nexport function take(one) { return format(one); }\nexport function add(one) { return one; }\n", "import { format } from 'date-fns/fp';\nexport function take(one) { return format(one); }\nexport function add(one) { return one; }\n", "take rebound")]
    [InlineData("a.php", "<?php\nnamespace Shop;\nuse Carbon\\Carbon;\nfunction add($one) { return new Carbon($one); }\n", "<?php\nnamespace Shop;\nuse Carbon\\CarbonImmutable as Carbon;\nfunction add($one) { return new Carbon($one); }\n", "add rebound")]
    [InlineData("a.py", "import sys; sys.path.insert(0, 'src')\n\n\ndef take(one):\n    return one\n", "import sys; sys.path.insert(0, 'lib')\n\n\ndef take(one):\n    return one\n", "(module)")]
    [InlineData("a.py", "import sys; sys.path.insert(0, 'src')\n", "import sys\nsys.path.insert(0, 'src')\n", "")]
    [InlineData("a.js", "export const map = {\n  import: './a.mjs',\n  other: './b.mjs'\n};\n", "export const map = {\n  import: './c.mjs',\n  other: './b.mjs'\n};\n", "map")]
    [InlineData("a.ts", "import Shapes = Geometry.Shapes\nexport const limit = 5\nexport const name = 'a'\n", "import Shapes = Geometry.Shapes\nexport const limit = 6\nexport const name = 'a'\n", "limit")]
    [InlineData("a.txt", "one\ntwo\n", "one\r\ntwo\r\n", "")]
    [InlineData("a.txt", "one\ntwo\n", "one\n\ntwo\n", "(file)")]
    public void TheOtherLanguages_AreToldByTheirReadersTokens(string path, string before, string after, string? changed)
    {
        var tree = AffectedTree.Of((path, before));

        // The function that alone took a pair of brackets is the one that says otherwise.
        Assert.Equal(changed ?? "add", string.Join(' ', Said(tree.With((path, after)).ChangesSince(tree))));
    }

    /// <summary>
    /// A condition changes the declarations it gives a build another code of, or takes out of it or into it, as the build that
    /// compiles the file defines its symbols and the file its own, and none where the same code compiles.
    /// </summary>
    /// <param name="path">The file edited.</param>
    /// <param name="was">What the edit takes the place of.</param>
    /// <param name="made">What it puts there.</param>
    /// <param name="changed">The declaration changed; none where that is empty.</param>
    /// <param name="tests">The tests that then run.</param>
    [Theory]
    [InlineData(Sizes, "#if DEBUG", "#if !DEBUG", "Size.X own", "Xs")]
    [InlineData(Sizes, "#if DEBUG", "#if TRACE", "", "")]
    [InlineData(Sizes, "public static class Size", "#define FOO\npublic static class Size", "Size.Y own", "Ys")]
    [InlineData(Sizes, "return 1;", "return 3;", "", "")]
    [InlineData("tests/SizeTests.cs", "#if SLOW\n", "#if DEBUG\n", "SizeTests.Later own", "Later")]
    public void ACondition_ChangesWhatABuildCompilesOtherwise_AndNothingElse(string path, string was, string made, string changed, string tests)
    {
        const string Code = "public static class Size\n{\n#if DEBUG\n    public static int X() => 1;\n#else\n    public static int X() => 2;\n#endif\n\n    public static int Y()\n    {\n#if FOO\n        return 1;\n#else\n        return 2;\n#endif\n    }\n}\n";
        const string Tests = "public class SizeTests\n{\n    [Fact] public void Xs() => Size.X();\n    [Fact] public void Ys() => Size.Y();\n#if SLOW\n    [Fact] public void Later() { }\n#endif\n}\n";
        var before = AffectedTree.Bound((Sizes, Code), ("tests/SizeTests.cs", Tests));
        var text = path == Sizes ? Code : Tests;
        Assert.Contains(was, text, StringComparison.Ordinal);
        var after = before.BoundWith((path, text.Replace(was, made, StringComparison.Ordinal)));
        var changes = after.ChangesSince(before);

        Assert.Equal(changed, string.Join(' ', Said(changes)));
        Assert.Equal(tests, string.Join(' ', after.AffectedSince(before, [.. changes]).Tests.Select(test => test.Qualified["SizeTests.".Length..])));
    }

    private const string Sizes = "src/Size.cs";

    /// <summary>
    /// The order of a type's members given a value is code: a static one now given its value before what it reads is changed,
    /// and what it reads is not; a value's own, whatever makes the type; a struct's fields, the type,
    /// as one put in, taken out or of another type does, and each type that holds it. One whose value is a
    /// literal is the same wherever it stands.
    /// </summary>
    /// <param name="was">What the edit takes the place of.</param>
    /// <param name="made">What it puts there.</param>
    /// <param name="changed">What is changed; none where that is empty.</param>
    /// <param name="tests">The tests that then run.</param>
    [Theory]
    [InlineData("public static int One = 5; public static int[] All = [One];", "public static int[] All = [One]; public static int One = 5;", "Rows.All own", "Alls")]
    [InlineData("public static int Two = 2; public static int Three = 3;", "public static int Three = 3; public static int Two = 2;", "", "")]
    [InlineData("private int _a = Rows.Next(); private int _b = Rows.Next();", "private int _b = Rows.Next(); private int _a = Rows.Next();", "Box making", "Boxes")]
    [InlineData("public int X; public byte Y;", "public byte Y; public int X;", "Pair layout", "Pairs Spans Holds Class Took")]
    [InlineData("public int X; public byte Y;", "public int X; public byte Y; public long Z;", "Pair layout Pair.Z own", "Pairs Spans Holds Class Took")]
    [InlineData("public int X; public byte Y;", "public int X;", "Pair layout Pair.Y own", "Pairs Spans Holds Class Took")]
    [InlineData("public int X; public byte Y;", "public int X; public long Y;", "Pair layout Pair.Y own", "Pairs Spans Holds Class Took")]
    [InlineData("public int X; public byte Y;", "public int X; public byte Y { get; set; }", "Pair.Y own", "")]
    [InlineData("public int X; public byte Y;", "public int X; public byte Y; public static long Z;", "Pair.Z own", "")]
    [InlineData("public int A;", "public int A; public int B;", "One layout One.B own", "OneSpans")]
    [InlineData("public int X; public byte Y;", "public int X; public byte Y; public int W;", "Pair layout Pair.W own", "Pairs Spans Holds Class Took")]
    [InlineData("Size = 4", "Size = 8", "Rest.Size own", "Sized Marshaled Inlined")]
    [InlineData("Two = 2 }", "Two = 3 }", "Count.Two own", "Counted")]
    [InlineData("Took(Pair p)", "Took(Pair p, int more)", "Took", "Took")]
    [InlineData("Base = 1", "Base = 3", "Rest.Base own", "Counts")]
    [InlineData("FieldOffset(4)", "FieldOffset(8)", "Laid layout Laid.Q own", "Laids")]
    public void TheOrderOfMembersGivenAValue_IsCode(string was, string made, string changed, string tests)
    {
        const string Path = "src/Rows.cs";
        const string Code = "public static class Rows { public static int One = 5; public static int[] All = [One]; public static int Two = 2; public static int Three = 3; public static int Next() => 1; }\npublic class Box { private int _a = Rows.Next(); private int _b = Rows.Next(); public int Sum() => _a + _b; }\npublic struct Pair { public int X; public byte Y; }\npublic class Rest { public const int Size = 4; public const int Base = 1; }\npublic enum Hue { Red = Rest.Base, Green }\n[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)] public class Classed { public Pair Has; }\npublic struct Took(Pair p) { public int Of() => p.X; }\n[System.Runtime.CompilerServices.InlineArray(Rest.Size)] public struct Inlined { private byte _at; }\npublic unsafe struct Sized { public fixed byte Data[Rest.Size]; }\npublic enum Count { Two = 2 }\npublic unsafe struct Counted { public fixed byte Data[(int)Count.Two]; }\npublic struct Marshaled { [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.ByValTStr, SizeConst = Rest.Size)] public string Text; }\npublic struct Hold { public Pair[] None; public Pair Has; }\npublic struct One { public int A; }\n[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Explicit)] public struct Laid { [System.Runtime.InteropServices.FieldOffset(0)] public int P; [System.Runtime.InteropServices.FieldOffset(4)] public int Q; }\n";
        var before = AffectedTree.Bound(
            (Path, Code),
            ("tests/RowsTests.cs", "public class RowsTests\n{\n    [Fact] public void Ones() => Assert.Equal(5, Rows.One);\n    [Fact] public void Alls() => Assert.NotNull(Rows.All);\n    [Fact] public void Boxes() => new Box().Sum();\n    [Fact] public void Pairs() => Assert.Equal(0, new Pair().X);\n    [Fact] public void Spans() => System.Runtime.CompilerServices.Unsafe.SizeOf<Pair>();\n    [Fact] public void Holds() => System.Runtime.CompilerServices.Unsafe.SizeOf<Hold>();\n    [Fact] public void Class() => System.Runtime.InteropServices.Marshal.SizeOf<Classed>();\n    [Fact] public void Took() => System.Runtime.CompilerServices.Unsafe.SizeOf<Took>();\n    [Fact] public void Sized() => System.Runtime.CompilerServices.Unsafe.SizeOf<Sized>();\n    [Fact] public void Counted() => System.Runtime.CompilerServices.Unsafe.SizeOf<Counted>();\n    [Fact] public void Marshaled() => System.Runtime.InteropServices.Marshal.SizeOf<Marshaled>();\n    [Fact] public void Inlined() => System.Runtime.CompilerServices.Unsafe.SizeOf<Inlined>();\n    [Fact] public void Counts() => Assert.Equal(2, (int)Hue.Green);\n    [Fact] public void OneSpans() => System.Runtime.CompilerServices.Unsafe.SizeOf<One>();\n    [Fact] public void Laids() => System.Runtime.CompilerServices.Unsafe.SizeOf<Laid>();\n}\n"));
        Assert.Contains(was, Code, StringComparison.Ordinal);
        var after = before.BoundWith((Path, Code.Replace(was, made, StringComparison.Ordinal)));
        var changes = after.ChangesSince(before);

        Assert.Equal(changed, string.Join(' ', Said(changes)));
        Assert.Equal(string.Join(' ', tests.Split(' ').Order(StringComparer.Ordinal)), string.Join(' ', after.AffectedSince(before, [.. changes]).Tests.Select(test => test.Qualified["RowsTests.".Length..]).Order(StringComparer.Ordinal)));
    }

    /// <summary>
    /// A module that names another's function on changes, by its import alone, the code of each file that calls it through that
    /// module; and an import of a module whose name the file uses nowhere, which runs it, is the file's own code.
    /// </summary>
    [Fact]
    public void AnImport_ChangesWhatNamesThroughIt_InAnotherFileToo_AndOneMadeToRunAModuleIsItsFiles()
    {
        var before = AffectedTree.Of(
            ("shop/__init__.py", "from .core import total\n"),
            ("shop/core.py", "def total():\n    return 1\n"),
            ("shop/fast.py", "def total():\n    return 2\n"),
            ("app.py", "from shop import total\n\n\ndef use():\n    return total()\n\n\ndef other():\n    return 1\n"));

        Assert.Equal(
            [("app.py", "python:app.use", true)],
            before.With(("shop/__init__.py", "from .fast import total\n")).ChangesSince(before).Select(change => (change.Path, change.Id, change.Rebound)));

        const string App = "import shop.fast\nfrom shop import total\n\n\ndef use():\n    return total()\n\n\ndef other():\n    return 1\n";
        Assert.Equal([new GraphAffecting("app.py")], before.With(("app.py", App)).ChangesSince(before));
    }

    /// <summary>
    /// A name of code outside the repository that another file passes on changes the code that takes it from there, however many
    /// files it is passed through; and so does one bound twice, or on a line with a module of the repository.
    /// </summary>
    /// <param name="path">The file edited.</param>
    /// <param name="was">What the edit takes the place of.</param>
    /// <param name="made">What it puts there.</param>
    /// <param name="changed">Each declaration that then binds otherwise, with its file.</param>
    [Theory]
    [InlineData("shop/compat.py", "from json import loads", "from simplejson import loads", "app.py use, far.py read")]
    [InlineData("shop/compat.py", "import yaml", "import ruamel as yaml", "app.py open")]
    [InlineData("shop/compat.py", "from json import loads", "from json import loads, dumps", "")]
    [InlineData("twice.py", "import ujson as json", "import orjson as json", "twice.py use")]
    [InlineData("line.py", "import json, shop.core", "import simplejson as json, shop.core", "line.py use")]
    [InlineData("web/compat.js", "from 'date-fns'", "from 'date-fns/fp'", "web/app.js show")]
    public void ANameFromOutside_IsFollowedThroughWhatPassesItOn(string path, string was, string made, string changed)
    {
        (string Path, string Text)[] files =
        [
            ("shop/__init__.py", "from .compat import loads\n"),
            ("shop/compat.py", "import yaml\nfrom json import loads\n"),
            ("shop/core.py", "def total():\n    return 1\n"),
            ("app.py", "from shop import compat\nfrom shop.compat import loads\n\n\ndef use(text):\n    return loads(text)\n\n\ndef open(text):\n    return compat.yaml.load(text)\n\n\ndef other():\n    return 1\n"),
            ("far.py", "from shop import loads\n\n\ndef read(text):\n    return loads(text)\n"),
            ("twice.py", "try:\n    import ujson as json\nexcept ImportError:\n    import json\n\n\ndef use(text):\n    return json.loads(text)\n"),
            ("line.py", "import json, shop.core\n\n\ndef use(text):\n    return json.loads(text)\n\n\ndef total():\n    return shop.core.total()\n"),
            ("web/compat.js", "export { format } from 'date-fns';\n"),
            ("web/app.js", "import { format } from './compat';\nexport function show(one) { return format(one); }\nexport function other(one) { return one; }\n"),
        ];
        var text = files.Single(file => file.Path == path).Text;
        Assert.Contains(was, text, StringComparison.Ordinal);
        var before = AffectedTree.Of(files);
        var changes = before.With((path, text.Replace(was, made, StringComparison.Ordinal))).ChangesSince(before);

        Assert.All(changes, change => Assert.True(change.Rebound));
        Assert.Equal(changed, string.Join(", ", changes.Select(change => $"{change.Path} {change.Id![(change.Id!.LastIndexOfAny(['.', ':']) + 1)..]}").Order(StringComparer.Ordinal)));
    }

    /// <summary>
    /// What a file's imports bind a name its code uses to is compared as a set, though the graph's link of the name is to candidates
    /// or to the first that shows it: an import under a condition or a try edited changes the code that uses its name and
    /// no other; and a module's namespace, passed on by <c>export * as</c> or by a list, is followed as any name is. Red where such an
    /// edit is told as no change.
    /// </summary>
    [Theory]
    [InlineData("chosen.py", "import posix as impl", "import posix2 as impl", "chosen.py use")]
    [InlineData("tried.py", "from slow import total", "from slower import total", "tried.py use")]
    [InlineData("tried.py", "from slow import total", "from slow import total, other", "")]
    [InlineData("passing.py", "from slow import total", "from slower import total", "taking.py use")]
    [InlineData("web/spaces.js", "* as z from 'zod'", "* as z from 'zod/v4'", "web/app.js check")]
    [InlineData("web/spaces.js", "* as api from './a'", "* as api from './b'", "web/app.js go")]
    [InlineData("web/spaces.js", "* as \"far\" from 'yup'", "* as \"far\" from 'joi'", "web/app.js reach")]
    [InlineData("web/listed.js", "from 'zod'", "from 'zod/v4'", "web/app.js listed")]
    [InlineData("web/listed.js", "from './a'", "from './b'", "web/app.js named")]
    public void WhatAnImportBindsANameTo_IsComparedAsASet(string path, string was, string made, string changed)
    {
        const string Total = "def total():\n    return 1\n\n\ndef other():\n    return 2\n";
        (string Path, string Text)[] files =
        [
            ("win.py", "def run():\n    return 1\n"),
            ("posix.py", "def run():\n    return 2\n"),
            ("posix2.py", "def run():\n    return 3\n"),
            ("fast.py", Total),
            ("slow.py", Total),
            ("slower.py", Total),
            ("chosen.py", "import sys\n\nif sys.platform == \"win32\":\n    import win as impl\nelse:\n    import posix as impl\n\n\ndef use():\n    return impl.run()\n\n\ndef other():\n    return 1\n"),
            ("tried.py", "try:\n    from fast import total\nexcept ImportError:\n    from slow import total\n\n\ndef use():\n    return total()\n\n\ndef other():\n    return 1\n"),
            ("passing.py", "try:\n    from fast import total\nexcept ImportError:\n    from slow import total\n"),
            ("taking.py", "from passing import total\n\n\ndef use():\n    return total()\n\n\ndef other():\n    return 1\n"),
            ("web/a.js", "export function run() { return 1; }\n"),
            ("web/b.js", "export function run() { return 2; }\n"),
            ("web/spaces.js", "export * as z from 'zod';\nexport * as api from './a';\nexport * as \"far\" from 'yup';\n"),
            ("web/listed.js", "import * as z from 'zod';\nimport * as api from './a';\nexport { z, api as own };\n"),
            ("web/app.js", "import { z, api, far } from './spaces';\nimport { z as zod, own } from './listed';\nexport function check() { return z.string(); }\nexport function go() { return api.run(); }\nexport function reach() { return far.string(); }\nexport function listed() { return zod.string(); }\nexport function named() { return own.run(); }\nexport function other(one) { return one; }\n"),
        ];
        var text = files.Single(file => file.Path == path).Text;
        Assert.Contains(was, text, StringComparison.Ordinal);
        var before = AffectedTree.Of(files);
        var changes = before.With((path, text.Replace(was, made, StringComparison.Ordinal))).ChangesSince(before);

        Assert.All(changes, change => Assert.True(change.Rebound));
        Assert.Equal(changed, string.Join(", ", changes.Select(change => $"{change.Path} {change.Id![(change.Id!.LastIndexOfAny(['.', ':']) + 1)..]}").Order(StringComparer.Ordinal)));
    }

    /// <summary>A module one of two imports of a name binds, moved with its code as it was, is what the name was bound to: no declaration that uses it is changed.</summary>
    [Fact]
    public void AModuleOneOfTwoImportsBinds_MovedAsItWas_ChangesNoneThatUsesIt()
    {
        const string User = "try:\n    from fast import total\nexcept ImportError:\n    from slow import total\n\n\ndef use():\n    return total()\n";
        const string Slow = "def total():\n    return 2\n";
        var before = AffectedTree.Of(("fast.py", "def total():\n    return 1\n"), ("slow.py", Slow), ("app.py", User));

        Assert.Empty(before.Without("slow.py").With(("slower.py", Slow), ("app.py", User.Replace("from slow ", "from slower ", StringComparison.Ordinal))).ChangesSince(before));
    }

    /// <summary>What names from outside come to is told in work linear in the files that pass them on: a chain of them, each taking what the one before passes.</summary>
    [Fact]
    public void WhatNamesFromOutsideAre_IsToldInWorkLinearInTheFilesThatPassThemOn()
        => LinearWork.Holds(
            size =>
            {
                var before = AffectedTree.Of([.. Enumerable.Range(0, size).Select(at => ($"m{at}.py", $"from {(at == 0 ? "json" : $"m{at - 1}")} import loads\n\n\ndef use{at}(text):\n    return loads(text)\n"))]);
                var after = before.With(("m0.py", before.TextOf("m0.py").Replace("json", "ujson", StringComparison.Ordinal)));
                return () => Assert.Equal(size, after.ChangesSince(before).Count);
            },
            50,
            "names from outside passed on");

    /// <summary>
    /// A module moved with its code the same is the same code, though what it declares is named by where it stands; one moved
    /// with a function's code otherwise is that function there and as it was, and no other.
    /// </summary>
    [Theory]
    [InlineData("one", "two", ".py", "def add(one):\n    return one + 1\n\n\ndef take(one):\n    return one\n", "one + 1", "one + 2")]
    [InlineData("one", "two", ".js", "export function add(one) { return one + 1; }\nexport function take(one) { return one; }\n", "one + 1", "one + 2")]
    [InlineData("one", "two", ".ts", "export class Cart {\n  add(one: number) { return one + 1; }\n}\n", "one + 1", "one + 2")]
    [InlineData("one", "two", ".cs", "public static class Cart\n{\n    public static int Add(int one) => one + 1;\n}\n", "one + 1", "one + 2")]
    public void AFileMovedAsItWas_IsNoChange(string from, string to, string ending, string text, string was, string made)
    {
        var tree = AffectedTree.Of((from + ending, text));
        var without = tree.Without(from + ending);

        Assert.Empty(Said(without.With((to + ending, text)).ChangesSince(tree)));
        Assert.NotEmpty(Said(without.With((to + ending, text.Replace(was, made, StringComparison.Ordinal))).ChangesSince(tree)));
        Assert.NotEmpty(Said(without.ChangesSince(tree)));
    }

    /// <summary>
    /// A type is the one its assembly and its namespace name, wherever its file stands: its file renamed is no change, and moved
    /// into another project's folder, or its namespace another, what names it binds to another type though its own words are as
    /// they were - so the test that reaches it runs, and no other.
    /// </summary>
    /// <param name="to">Where the file then stands.</param>
    /// <param name="space">The namespace it then declares its type in.</param>
    /// <param name="tests">The tests that then run.</param>
    [Theory]
    [InlineData("one/Tariff.cs", "Shop", "")]
    [InlineData("two/Rate.cs", "Shop", "ShopTests.ARate")]
    [InlineData("one/Tariff.cs", "Shop.Near", "ShopTests.ARate")]
    public void ATypeMoved_IsAnotherWhereItsAssemblyOrItsNamespaceIs(string to, string space, string tests)
    {
        static AffectedTree Shop(string path, string space) => AffectedTree.BoundByProjects(
            ("one/One.csproj", new MsbuildProject().Text),
            ("two/Two.csproj", new MsbuildProject().Text),
            ("tests/Tests.csproj", new MsbuildProject { References = ["../one/One.csproj", "../two/Two.csproj"], Packages = ["xunit.v3"] }.Text),
            ("one/Price.cs", "namespace Shop;\n\npublic static class Price { public static int Of(int cents) => cents; }\n"),
            ("two/Near.cs", "namespace Shop.Near;\n\npublic static class Near { public static int Of(int cents) => cents; }\n"),
            (path, $"namespace {space};\n\npublic static class Rate {{ public static int Of(int cents) => cents; }}\n"),
            ("tests/ShopTests.cs", "using Shop;\nusing Shop.Near;\nusing Xunit;\n\npublic class ShopTests\n{\n    [Fact] public void APrice() => Assert.Equal(5, Price.Of(5));\n    [Fact] public void ARate() => Assert.Equal(5, Rate.Of(5));\n}\n"));

        var before = Shop("one/Rate.cs", "Shop");
        var after = Shop(to, space);
        var changes = after.ChangesSince(before);

        Assert.Equal(tests.Length == 0, changes.Count == 0);
        Assert.Equal(tests, string.Join(' ', after.AffectedSince(before, [.. changes]).Tests.Select(test => test.Qualified)));
    }

    /// <summary>A program's statements at its file's top, named by where the file stands, are the same code in a file moved as it was.</summary>
    [Fact]
    public void AProgramMovedAsItWas_IsNoChange()
    {
        const string Code = "System.Console.WriteLine(1);\n";
        var tree = AffectedTree.Bound(("a/Program.cs", Code));

        Assert.Empty(Said(AffectedTree.Bound(("b/Program.cs", Code)).ChangesSince(tree)));
        Assert.NotEmpty(Said(AffectedTree.Bound(("b/Program.cs", Code.Replace('1', '2'))).ChangesSince(tree)));
    }

    /// <summary>The work is linear in what a file declares: twice as many members take twice the steps, one of them changed.</summary>
    [Fact]
    public void TheWork_IsLinearInWhatTheFilesDeclare()
    {
        var steps = new[] { 100, 200, 400 }.Select(count =>
        {
            string Code(int last) => $"public class Many\n{{\n{string.Concat(Enumerable.Range(0, count).Select(at => $"    public int M{at}() => {(at == count - 1 ? last : at)};\n"))}}}\n";
            var before = AffectedTree.Of((Cart, Code(1)));
            var after = before.With((Cart, Code(2)));
            var (sides, bound) = after.SidesSince(before);
            IReadOnlyList<GraphAffecting> told = [];
            var taken = Work.Counted(() => told = CodebaseCodeChanges.OfAsync(sides, before.Queries, after.Queries, bound, relinked: null, _ => Task.FromResult<FileExtract?>(null)).GetAwaiter().GetResult());
            Assert.Single(told);
            return taken;
        }).ToList();

        Assert.True(steps[1] > steps[0]);
        Assert.InRange(steps[2] - steps[1], 1, (2 * (steps[1] - steps[0])) + 50);
    }

    /// <summary>So it is in what a change moves and rebinds: twice as many static members put in another order, or functions that call through one import edited, take twice the steps.</summary>
    /// <param name="rebound">Whether the functions are rebound, and not the members moved.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheWork_IsLinearInWhatAChangeMovesAndRebinds(bool rebound)
    {
        var steps = new[] { 100, 200, 400 }.Select(count =>
        {
            string Rows(IEnumerable<int> order) => $"public class Many\n{{\n{string.Concat(order.Select(at => $"    public static object M{at} = new object();\n"))}}}\n";
            string Uses(string from) => $"from {from} import total\n{string.Concat(Enumerable.Range(0, count).Select(at => $"\n\ndef use{at}():\n    return total()\n"))}";
            var order = Enumerable.Range(0, count).ToList();
            var before = rebound ? AffectedTree.Of(("one.py", "def total():\n    return 1\n"), ("two.py", "def total():\n    return 2\n"), ("app.py", Uses("one"))) : AffectedTree.Of((Cart, Rows(order)));
            var after = before.With(rebound ? ("app.py", Uses("two")) : (Cart, Rows(order.AsEnumerable().Reverse())));
            var (sides, bound) = after.SidesSince(before);
            IReadOnlyList<GraphAffecting> told = [];
            var taken = Work.Counted(() => told = CodebaseCodeChanges.OfAsync(sides, before.Queries, after.Queries, bound, relinked: null, _ => Task.FromResult<FileExtract?>(null)).GetAwaiter().GetResult());
            Assert.Equal(count, told.Count);
            return taken;
        }).ToList();

        Assert.True(steps[1] > steps[0]);
        Assert.InRange(steps[2] - steps[1], 1, (2 * (steps[1] - steps[0])) + 50);
    }

    /// <summary>So it is in the modules a file imports to run them, on lines of their own or on one: twice as many take twice the steps.</summary>
    /// <param name="alone">Whether each is imported on a line of its own.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheWork_IsLinearInTheModulesAFileImportsToRun(bool alone)
    {
        var steps = new[] { 50, 100, 200 }.Select(count =>
        {
            string Imports(int last) => alone ? string.Concat(Enumerable.Range(0, last).Select(at => $"from . import m{at}\n")) : $"from . import {string.Join(", ", Enumerable.Range(0, last).Select(at => $"m{at}"))}\n";
            var before = AffectedTree.Of([("shop/__init__.py", Imports(count - 1)), .. Enumerable.Range(0, count).Select(at => ($"shop/m{at}.py", $"def use{at}():\n    return 1\n"))]);
            var after = before.With(("shop/__init__.py", Imports(count)));
            var (sides, bound) = after.SidesSince(before);
            IReadOnlyList<GraphAffecting> told = [];
            var taken = Work.Counted(() => told = CodebaseCodeChanges.OfAsync(sides, before.Queries, after.Queries, bound, relinked: null, _ => Task.FromResult<FileExtract?>(null)).GetAwaiter().GetResult());
            Assert.Equal([new GraphAffecting("shop/__init__.py")], told);
            return taken;
        }).ToList();

        Assert.True(steps[1] > steps[0]);
        Assert.InRange(steps[2] - steps[1], 1, (2 * (steps[1] - steps[0])) + 50);
    }

    /// <summary>Each change: its declaration by its name - its file alone where it is that's - what of it changed, and whether it only binds otherwise.</summary>
    private static IEnumerable<string> Said(IReadOnlyList<GraphAffecting> changes)
        => changes.Select(change => $"{(change.Id is { } id ? Name(id) : "(file)")}{(change.Part is { } part ? $" {part}" : string.Empty)}{(change.Rebound ? " rebound" : string.Empty)}").Order(StringComparer.Ordinal);

    /// <summary>The last of an id's names: past its unit or its module, less its parameters.</summary>
    private static string Name(string id)
    {
        // What a module's top does, a node of its own.
        if (id.EndsWith(".(module)", StringComparison.Ordinal))
        {
            return "(module)";
        }

        var named = id[(id.IndexOf(':', StringComparison.Ordinal) + 1)..];
        named = named.IndexOf('(', StringComparison.Ordinal) is var open and > 0 ? named[..open] : named;
        named = named.StartsWith("/Tree/", StringComparison.Ordinal) ? named["/Tree/".Length..] : named;

        foreach (var module in new[] { "a.js.", "a.ts.", "a.dart.", "a.css#", "a.c:", "Shop.add", "a." })
        {
            if (named.StartsWith(module, StringComparison.Ordinal))
            {
                return module == "Shop.add" ? "add" : named[module.Length..];
            }
        }

        return named;
    }

    private static string Edited(string was, string made)
    {
        Assert.Contains(was, Text, StringComparison.Ordinal);
        return Text.Replace(was, made, StringComparison.Ordinal);
    }
}
