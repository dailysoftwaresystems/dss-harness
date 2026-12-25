using System.Text;
using DssHarness.Core.Codebase.Languages;

namespace DssHarness.Tests;

/// <summary>What is read of the files mypy's cache holds, and that nothing is read of one in another shape (<see cref="MypyAnswers"/>).</summary>
public sealed class MypyAnswersTests
{
    /// <summary>A module's references are read in mypy's order, one to a member of a value of no known type bound to nothing.</summary>
    [Fact]
    public void AModulesReferences_AreReadInOrder_OneOfNoKnownTypeBoundToNothing()
    {
        var references = Answers().ReferencesOf("shop.use");

        Assert.Equal([new MypyReference(3, 4, "shop.cart.Sub.lonely"), new MypyReference(4, 11, "*.lonely")], references);
        Assert.Equal([(true, "lonely"), (false, "lonely")], references!.Select(reference => (reference.Bound, reference.Name)));
    }

    /// <summary>A module mypy did not check has no references, which is no module with none.</summary>
    [Fact]
    public void AModuleMypyDidNotCheck_HasNoAnswer() => Assert.Null(Answers().ReferencesOf("shop.gone"));

    /// <summary>A member is the first class's in mypy's order that declares it, an override before what it overrides.</summary>
    [Fact]
    public void AMember_IsOfTheFirstClassOfTheOrderThatDeclaresIt()
    {
        var answers = Answers();

        Assert.Equal(new MypyDeclaration("shop.cart", "src/shop/cart.py", "Sub.lonely"), answers.DeclarationOf("shop.cart.Sub.lonely"));
        Assert.Equal(new MypyDeclaration("shop.cart", "src/shop/cart.py", "Cart.add"), answers.DeclarationOf("shop.cart.Sub.add"));
        Assert.Equal(new MypyDeclaration("shop.cart", "src/shop/cart.py", "Cart.Meta.kind"), answers.DeclarationOf("shop.cart.Cart.Meta.kind"));
    }

    /// <summary>A function, a class and a module are each of the module of the longest name; a package is its <c>__init__</c>'s file.</summary>
    [Fact]
    public void AName_IsOfTheModuleOfTheLongestNameThatBeginsIt()
    {
        var answers = Answers();

        Assert.Equal(new MypyDeclaration("shop.cart", "src/shop/cart.py", "make"), answers.DeclarationOf("shop.cart.make"));
        Assert.Equal(new MypyDeclaration("shop.cart", "src/shop/cart.py", ""), answers.DeclarationOf("shop.cart"));
        Assert.Equal(new MypyDeclaration("shop", "src/shop/__init__.py", "cart_of"), answers.DeclarationOf("shop.cart_of"));
    }

    /// <summary>
    /// mypy writes a member no class declares as the class's all the same, and what it could not import as a name of the importing
    /// module's; neither is a declaration, though another class of the module declares the name.
    /// </summary>
    [Fact]
    public void ANameNothingDeclares_IsOfNoDeclaration()
    {
        var answers = Answers();

        Assert.Null(answers.DeclarationOf("shop.cart.Other.lonely"));
        Assert.Null(answers.DeclarationOf("shop.cart.nothing"));
        Assert.Null(answers.DeclarationOf("shop.cart.make.lonely"));
        Assert.Null(answers.DeclarationOf("requests.get"));
    }

    /// <summary>A class whose order holds one mypy's records do not: which class declares the member first cannot be told past it.</summary>
    [Fact]
    public void AMemberPastAClassThatIsNotFound_IsOfNoDeclaration()
        => Assert.Null(Answers(("shop/cart.data.json", Cart.Replace("\"shop.cart.Sub\", \"shop.cart.Cart\"", "\"shop.cart.Sub\", \"gone.Base\", \"shop.cart.Cart\"", StringComparison.Ordinal))).DeclarationOf("shop.cart.Sub.add"));

    /// <summary>An answer in a shape not known is refused whole, naming its file and what is not as it is known.</summary>
    [Theory]
    [InlineData("""{"line": 1}""", "a list is none")]
    [InlineData("""[{"line": 1, "column": 0, "target": "a.b"}, {"line": 1, "column": 0}]""", """an entry is no line, column and target: {"line": 1, "column": 0}""")]
    [InlineData("""[{"line": 1, "column": 0, "target": "a.b", "end": 3}]""", """an entry is no line, column and target: {"line": 1, "column": 0, "target": "a.b", "end": 3}""")]
    [InlineData("""[{"line": 0, "column": 0, "target": "a.b"}]""", """an entry is no line, column and target: {"line": 0, "column": 0, "target": "a.b"}""")]
    [InlineData("""[{"line": 1, "column": "0", "target": "a.b"}]""", """an entry is no line, column and target: {"line": 1, "column": "0", "target": "a.b"}""")]
    [InlineData("""[{"line": 1, "column": 0, "target": "alone"}]""", """an entry is no line, column and target: {"line": 1, "column": 0, "target": "alone"}""")]
    public void ReferencesInAnotherShape_AreRefusedWhole(string references, string why)
        => Assert.Equal(
            $"mypy's 'shop/use.refs.json' is not written as this reader knows it: {why}",
            Assert.Throws<MypyAnswerException>(() => Answers(("shop/use.refs.json", references)).ReferencesOf("shop.use")).Message);

    /// <summary>A record of a module's names in a shape not known, or not there, is refused, never read as a module that declares nothing.</summary>
    [Fact]
    public void ARecordOfNamesInAnotherShape_IsRefused()
    {
        Assert.Equal("mypy's 'shop/cart.data.json' is not written as this reader knows it: it is not the names of the module 'shop.cart'", Refused("""{".class": "Other"}"""));
        Assert.Equal("mypy's 'shop/cart.data.json' is not written as this reader knows it: a module or a class says no names", Refused("""{".class": "MypyFile", "_fullname": "shop.cart"}"""));
        Assert.Equal("mypy's 'shop/cart.data.json' is not written as this reader knows it: it is not there", Refused(null));
        Assert.Equal(
            "mypy's 'shop/cart.data.json' is not written as this reader knows it: a class says no order its bases are looked through in",
            Refused(Cart.Replace("\"mro\"", "\"order\"", StringComparison.Ordinal)));

        static string Refused(string? names) => Assert.Throws<MypyAnswerException>(() => Answers(("shop/cart.data.json", names)).DeclarationOf("shop.cart.Sub.add")).Message;
    }

    /// <summary>Each module's record is read once, however many names ask for it.</summary>
    [Fact]
    public void AModulesRecord_IsReadOnce()
    {
        var read = new List<string>();
        var files = Files();
        var answers = new MypyAnswers(file =>
        {
            read.Add(file);
            return files.TryGetValue(file, out var text) ? Encoding.UTF8.GetBytes(text) : null;
        });

        foreach (var name in new[] { "shop.cart.Sub.add", "shop.cart.Sub.lonely", "shop.cart.make", "shop.cart.Cart.add", "shop.cart.Sub.add" })
        {
            Assert.NotNull(answers.DeclarationOf(name));
        }

        Assert.Single(read, "shop/cart.data.json");
    }

    private const string Cart = """
        {".class": "MypyFile", "_fullname": "shop.cart", "names": {".class": "SymbolTable",
          "Cart": {".class": "SymbolTableNode", "kind": "Gdef", "node": {".class": "TypeInfo", "mro": ["shop.cart.Cart", "builtins.object"], "names": {".class": "SymbolTable",
            "add": {".class": "SymbolTableNode", "kind": "Mdef", "node": {".class": "FuncDef"}},
            "lonely": {".class": "SymbolTableNode", "kind": "Mdef", "node": {".class": "FuncDef"}},
            "Meta": {".class": "SymbolTableNode", "kind": "Mdef", "node": {".class": "TypeInfo", "mro": ["shop.cart.Cart.Meta", "builtins.object"], "names": {".class": "SymbolTable",
              "kind": {".class": "SymbolTableNode", "kind": "Mdef", "node": {".class": "Var"}}}}}}}},
          "Sub": {".class": "SymbolTableNode", "kind": "Gdef", "node": {".class": "TypeInfo", "mro": ["shop.cart.Sub", "shop.cart.Cart", "builtins.object"], "names": {".class": "SymbolTable",
            "lonely": {".class": "SymbolTableNode", "kind": "Mdef", "node": {".class": "FuncDef"}}}}},
          "Other": {".class": "SymbolTableNode", "kind": "Gdef", "node": {".class": "TypeInfo", "mro": ["shop.cart.Other", "builtins.object"], "names": {".class": "SymbolTable"}}},
          "make": {".class": "SymbolTableNode", "kind": "Gdef", "node": {".class": "FuncDef"}}}}
        """;

    private static Dictionary<string, string> Files() => new(StringComparer.Ordinal)
    {
        ["builtins.meta.json"] = """{"id": "builtins", "path": "builtins.pyi"}""",
        ["builtins.data.json"] = """{".class": "MypyFile", "_fullname": "builtins", "names": {".class": "SymbolTable", "object": {"node": {".class": "TypeInfo", "mro": ["builtins.object"], "names": {".class": "SymbolTable"}}}}}""",
        ["shop/__init__.meta.json"] = """{"id": "shop", "path": "src/shop/__init__.py"}""",
        ["shop/__init__.data.json"] = """{".class": "MypyFile", "_fullname": "shop", "names": {".class": "SymbolTable", "cart_of": {"node": {".class": "FuncDef"}}}}""",
        ["shop/cart.meta.json"] = """{"id": "shop.cart", "path": "src/shop/cart.py"}""",
        ["shop/cart.data.json"] = Cart,
        ["shop/use.meta.json"] = """{"id": "shop.use", "path": "src/shop/use.py"}""",
        ["shop/use.data.json"] = """{".class": "MypyFile", "_fullname": "shop.use", "names": {".class": "SymbolTable"}}""",
        ["shop/use.refs.json"] = """[{"line": 3, "column": 4, "target": "shop.cart.Sub.lonely"}, {"line": 4, "column": 11, "target": "*.lonely"}]""",
    };

    /// <summary>The answers of a cache that holds <see cref="Files"/>, each file of <paramref name="other"/> in its place, or none where it holds none.</summary>
    private static MypyAnswers Answers(params (string File, string? Text)[] other)
    {
        var files = Files();

        foreach (var (file, text) in other)
        {
            if (text is null)
            {
                files.Remove(file);
            }
            else
            {
                files[file] = text;
            }
        }

        return new(file => files.TryGetValue(file, out var text) ? Encoding.UTF8.GetBytes(text) : null);
    }
}
