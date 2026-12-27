using System.Text;
using DssHarness.Core.Codebase;
using DssHarness.Core.Codebase.Languages;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Hosts;
using DssHarness.Core.Processes;

namespace DssHarness.Tests;

/// <summary>
/// The shapes a project of Python commonly has, each held by the real tools from an edit to the tests it affects: every test the edit is of and no other. A shape bound to nothing would choose none, and say so at best.
/// </summary>
public sealed class PythonShapesTests
{
    private const string Cart = "def make() -> int:\n    return 1\n\n\ndef other() -> int:\n    return 2\n";

    /// <summary>An edit of one file, and the names of the tests it affects, in ordinal order.</summary>
    private sealed record Edit(string Path, string Was, string Now, params string[] Tests)
    {
        /// <summary>The member of a <c>Protocol</c> the answer says the change may be reached through, no link telling; null where it says none.</summary>
        public string? By { get; init; }
    }

    /// <summary>A project, each file of it after a line of its path, held by each checker it is a shape of.</summary>
    private sealed record Shape(string Name, string[] Checkers, string Files, params Edit[] Edits);

    private static readonly Shape[] Shapes =
    [
        new(
            "one namespace in two folders pytest's configuration names",
            ["mypy", "pyright"],
            """
            --- one/acme/shop/cart.py
            def make() -> int:
                return 1


            def other() -> int:
                return 2
            --- two/acme/pay/bill.py
            from acme.shop.cart import make


            def bill() -> int:
                return make()
            --- tests/test_bill.py
            from acme.pay.bill import bill
            from acme.shop.cart import other


            def test_make():
                assert bill()


            def test_other():
                assert other()
            --- pytest.ini
            [pytest]
            pythonpath = one two
            """,
            new Edit("one/acme/shop/cart.py", "return 1", "return 3", "test_make")),
        new(
            "a workspace of several packages, none installed",
            ["mypy", "pyright"],
            """
            --- pyproject.toml
            [tool.uv.workspace]
            members = ["packages/*"]
            --- packages/a/pyproject.toml
            [project]
            name = "a"
            dependencies = [""]
            --- packages/b/pyproject.toml
            [project]
            name = "b"
            dependencies = ["a"]
            --- packages/a/src/a_lib/__init__.py
            --- packages/a/src/a_lib/cart.py
            def make() -> int:
                return 1


            def other() -> int:
                return 2
            --- packages/b/src/b_lib/__init__.py
            --- packages/b/src/b_lib/bill.py
            from a_lib.cart import make, other


            def bill() -> int:
                return make()


            def rest() -> int:
                return other()
            --- packages/a/tests/test_a.py
            from a_lib.cart import make, other


            def test_make():
                assert make()


            def test_other():
                assert other()
            --- packages/b/tests/test_b.py
            from b_lib.bill import bill, rest


            def test_bill():
                assert bill()


            def test_rest():
                assert rest()
            """,
            new Edit("packages/a/src/a_lib/cart.py", "return 1", "return 3", "test_bill", "test_make")),
        new(
            "a workspace whose packages have files of tests and fixtures of one name",
            ["mypy", "pyright"],
            """
            --- pyproject.toml
            [tool.uv.workspace]
            members = ["packages/*"]
            --- packages/a/pyproject.toml
            [project]
            name = "a"
            dependencies = [""]
            --- packages/b/pyproject.toml
            [project]
            name = "b"
            dependencies = ["a"]
            --- packages/a/src/a_lib/__init__.py
            --- packages/a/src/a_lib/cart.py
            def make() -> int:
                return 1


            def other() -> int:
                return 2
            --- packages/b/src/b_lib/__init__.py
            --- packages/b/src/b_lib/bill.py
            from a_lib.cart import make, other


            def bill() -> int:
                return make()


            def rest() -> int:
                return other()
            --- packages/a/tests/test_all.py
            from a_lib.cart import make, other


            def test_make():
                assert make()


            def test_other():
                assert other()


            def test_cart_a(cart):
                assert cart
            --- packages/b/tests/test_all.py
            from b_lib.bill import bill, rest


            def test_bill():
                assert bill()


            def test_rest():
                assert rest()


            def test_cart_b(cart):
                assert cart
            --- packages/a/tests/conftest.py
            import pytest

            from a_lib.cart import make


            @pytest.fixture
            def cart():
                return make()
            --- packages/b/tests/conftest.py
            import pytest

            from b_lib.bill import rest


            @pytest.fixture
            def cart():
                return rest()
            """,
            new Edit("packages/a/src/a_lib/cart.py", "return 1", "return 3", "test_bill", "test_cart_a", "test_make"),
            new Edit("packages/a/tests/conftest.py", "return make()", "return make() + 1", "test_cart_a")),
        new(
            "a namespace package in src, which no __init__.py says is one",
            ["mypy", "pyright"],
            """
            --- src/acme/shop/cart.py
            def make() -> int:
                return 1


            def other() -> int:
                return 2
            --- tests/test_cart.py
            from acme.shop.cart import make, other


            def test_make():
                assert make()


            def test_other():
                assert other()
            """,
            new Edit("src/acme/shop/cart.py", "return 1", "return 3", "test_make")),
        new(
            "two files of tests of one name in folders that are no packages",
            ["mypy", "pyright"],
            """
            --- src/shop/__init__.py
            --- src/shop/cart.py
            def make() -> int:
                return 1


            def other() -> int:
                return 2
            --- tests/a/conftest.py
            import pytest

            from shop.cart import make


            @pytest.fixture
            def cart():
                return make()
            --- tests/a/test_x.py
            def test_a(cart):
                assert cart
            --- tests/b/conftest.py
            import pytest

            from shop.cart import make


            @pytest.fixture
            def cart():
                return make()
            --- tests/b/test_x.py
            from shop.cart import other


            def test_b():
                assert other()


            def test_c(cart):
                assert cart
            """,
            new Edit("src/shop/cart.py", "return 1", "return 3", "test_a", "test_c"),
            new Edit("src/shop/cart.py", "return 2", "return 4", "test_b"),
            new Edit("tests/b/conftest.py", "return make()", "return make() + 1", "test_c")),
        new(
            "pytest's own configuration below the project's folder",
            ["mypy", "pyright"],
            """
            --- back/pytest.ini
            [pytest]
            pythonpath = .
            addopts = --strict-markers
            markers =
                back: of it
            --- back/app/__init__.py
            --- back/app/back_cart.py
            def make() -> int:
                return 1


            def other() -> int:
                return 2
            --- back/tests/conftest.py
            import pytest

            from app.back_cart import make


            @pytest.fixture
            def cart():
                return make()
            --- back/tests/test_back.py
            import pytest


            @pytest.mark.back
            def test_back(cart):
                assert cart


            def test_none():
                pass
            """,
            new Edit("back/app/back_cart.py", "return 1", "return 3", "test_back"),
            new Edit("back/tests/conftest.py", "return make()", "return make() + 1", "test_back")),
        new(
            "a fixture that asks for the one of its own name it stands before, by folder, module and class",
            ["mypy", "pyright"],
            """
            --- src/shop/__init__.py
            --- src/shop/cart.py
            def make() -> int:
                return 1


            def other() -> int:
                return 2
            --- tests/conftest.py
            import pytest

            from shop.cart import make


            @pytest.fixture
            def cart():
                return make()
            --- tests/a/conftest.py
            import pytest


            @pytest.fixture
            def cart(cart):
                return cart + 1
            --- tests/a/b/conftest.py
            import pytest


            @pytest.fixture
            def cart(cart):
                return cart + 1
            --- tests/a/b/test_a.py
            def test_a(cart):
                assert cart
            --- tests/a/test_m.py
            import pytest


            @pytest.fixture
            def cart(cart):
                return cart + 1


            def test_m(cart):
                assert cart


            class TestIn:
                @pytest.fixture
                def cart(self, cart):
                    return cart + 2

                def test_in(self, cart):
                    assert cart
            --- tests/test_b.py
            def test_none():
                pass
            """,
            new Edit("src/shop/cart.py", "return 1", "return 3", "test_a", "test_in", "test_m"),
            new Edit("tests/a/conftest.py", "cart + 1", "cart + 3", "test_a", "test_in", "test_m"),
            new Edit("tests/a/test_m.py", "cart + 1", "cart + 3", "test_in", "test_m")),
        new(
            "a fixture that stands before one a conftest.py takes from another file",
            ["mypy", "pyright"],
            """
            --- src/shop/__init__.py
            --- src/shop/cart.py
            def make() -> int:
                return 1


            def other() -> int:
                return 2
            --- tests/conftest.py
            from plug import *  # noqa
            --- tests/plug.py
            import pytest

            from shop.cart import make


            @pytest.fixture(name="cart")
            def made_cart():
                return make()
            --- tests/a/conftest.py
            import pytest


            @pytest.fixture
            def cart(cart):
                return cart + 1
            --- tests/a/test_a.py
            def test_a(cart):
                assert cart


            def test_none():
                pass
            --- tests/test_c.py
            def test_c(cart):
                assert cart
            """,
            new Edit("src/shop/cart.py", "return 1", "return 3", "test_a", "test_c")),
        new(
            "the examples of documentation collected, where a fixture is used for each",
            ["mypy", "pyright"],
            """"
            --- src/shop/__init__.py
            --- src/shop/cart.py
            def make() -> int:
                return 1


            def other() -> int:
                return 2
            --- conftest.py
            import pytest

            from shop.cart import other


            @pytest.fixture(autouse=True)
            def always(doctest_namespace):
                doctest_namespace["o"] = other()
            --- pytest.ini
            [pytest]
            addopts = --doctest-modules
            pythonpath = src
            --- tests/conftest.py
            import pytest

            from shop.cart import make


            @pytest.fixture
            def cart():
                return make()
            --- tests/test_b.py
            def twice(x: int) -> int:
                """Twice.

                >>> twice(2)
                4
                """
                return x * 2


            def test_b(cart):
                assert cart


            def test_twice():
                assert twice(1)
            """",
            new Edit("src/shop/cart.py", "return 1", "return 3", "test_b"),
            new Edit("src/shop/cart.py", "return 2", "return 4", "test_b", "test_twice")),
        new(
            "a decorator's inner function, and functions other decorators make",
            ["mypy", "pyright"],
            """
            --- src/shop/__init__.py
            --- src/shop/cart.py
            def make() -> int:
                return 1


            def other() -> int:
                return 2
            --- src/shop/way.py
            import functools
            from collections.abc import Callable, Iterator
            from contextlib import contextmanager


            def loud(f: Callable[[], int]) -> Callable[[], int]:
                @functools.wraps(f)
                def inner() -> int:
                    return f() + 1

                return inner


            @loud
            def said() -> int:
                return 5


            @functools.cache
            def kept() -> int:
                return 6


            @contextmanager
            def held() -> Iterator[int]:
                yield 7


            async def soon() -> int:
                return 8


            TABLE = {"kept": kept}
            --- tests/test_b.py
            import asyncio

            from shop import way


            def test_said():
                assert way.said()


            def test_kept():
                assert way.kept()


            def test_held():
                with way.held() as it:
                    assert it


            def test_soon():
                assert asyncio.run(way.soon())


            def test_table():
                assert way.TABLE["kept"]()
            """,
            new Edit("src/shop/way.py", "return 5", "return 9", "test_said"),
            new Edit("src/shop/way.py", "f() + 1", "f() + 2", "test_said"),
            new Edit("src/shop/way.py", "return 6", "return 9", "test_kept", "test_table"),
            new Edit("src/shop/way.py", "yield 7", "yield 9", "test_held"),
            new Edit("src/shop/way.py", "return 8", "return 9", "test_soon")),
        new(
            "a property and what sets it",
            ["mypy", "pyright"],
            """
            --- src/shop/__init__.py
            --- src/shop/cart.py
            def make() -> int:
                return 1


            def other() -> int:
                return 2
            --- src/shop/item.py
            class Item:
                def __init__(self) -> None:
                    self._n = 1

                @property
                def n(self) -> int:
                    return self._n + 0

                @n.setter
                def n(self, value: int) -> None:
                    self._n = value + 0
            --- tests/test_b.py
            from shop.item import Item


            def test_get():
                assert Item().n


            def test_set():
                item = Item()
                item.n = 2


            def test_make():
                assert Item()
            """,
            new Edit("src/shop/item.py", "value + 0", "value", "test_get", "test_set"),
            new Edit("src/shop/item.py", "self._n + 0", "self._n", "test_get", "test_set")),
        new(
            "a configuration of mypy's by which it says nothing of a module",
            ["mypy"],
            """
            --- src/shop/cart.py
            def make() -> int:
                return 1


            def other() -> int:
                return 2
            --- tests/test_cart.py
            from shop.cart import make, other


            def test_make():
                assert make()


            def test_other():
                assert other()
            --- src/shop/__init__.py
            --- pyproject.toml
            [tool.mypy]
            strict = true
            plugins = ["tools/plug.py"]
            html_report = "out/html"
            linecount_report = "out/lines"

            [[tool.mypy.overrides]]
            module = ["tests.*", "test_cart"]
            ignore_errors = true
            --- tools/plug.py
            from mypy.plugin import Plugin


            class Own(Plugin):
                pass


            def plugin(version: str) -> type[Plugin]:
                return Own
            """,
            new Edit("src/shop/cart.py", "return 1", "return 3", "test_make")),
        new(
            "comments by which mypy says nothing of a file",
            ["mypy"],
            """
            --- src/shop/__init__.py
            --- src/shop/cart.py
            def make() -> int:
                return 1


            def other() -> int:
                return 2
            --- src/shop/one.py
            # mypy: ignore-errors
            from shop.cart import make


            def one():
                return make()
            --- src/shop/two.py
            #!/usr/bin/env python
            # type: ignore
            from shop.cart import other


            def two():
                return other()
            --- tests/test_b.py
            from shop.one import one
            from shop.two import two


            def test_one():
                assert one()


            def test_two():
                assert two()
            """,
            new Edit("src/shop/cart.py", "return 1", "return 3", "test_one"),
            new Edit("src/shop/cart.py", "return 2", "return 4", "test_two")),
        new(
            "a function of each branch, one in place of an import that is not there",
            ["mypy"],
            """
            --- src/shop/__init__.py
            --- src/shop/way.py
            try:
                from nowhere_fast import quick
            except ImportError:
                def quick() -> int:
                    return 5

            import os

            if os.environ.get("X"):
                def pick() -> int:
                    return 6
            else:
                def pick() -> int:
                    return 7
            --- tests/test_b.py
            from shop.way import pick, quick


            def test_quick():
                assert quick()


            def test_pick():
                assert pick()
            """,
            new Edit("src/shop/way.py", "return 5", "return 8", "test_quick"),
            new Edit("src/shop/way.py", "return 6", "return 8", "test_pick"),
            new Edit("src/shop/way.py", "return 7", "return 8", "test_pick")),
        new(
            "a function of each branch",
            ["pyright"],
            """
            --- src/shop/__init__.py
            --- src/shop/way.py
            try:
                from nowhere_fast import quick
            except ImportError:
                def quick() -> int:
                    return 5

            import os

            if os.environ.get("X"):
                def pick() -> int:
                    return 6
            else:
                def pick() -> int:
                    return 7
            --- tests/test_b.py
            from shop.way import pick, quick


            def test_quick():
                assert quick()


            def test_pick():
                assert pick()
            """,
            new Edit("src/shop/way.py", "return 6", "return 8", "test_pick"),
            new Edit("src/shop/way.py", "return 7", "return 8", "test_pick")),
        new(
            "a fixture of a class that stands before one its module takes from another file",
            ["mypy", "pyright"],
            """
            --- pytest.ini
            [pytest]
            pythonpath = src
            --- src/plug.py
            import pytest


            @pytest.fixture
            def cart():
                return 1
            --- tests/conftest.py
            import pytest


            @pytest.fixture
            def cart():
                return 2
            --- tests/test_a.py
            import pytest

            from plug import cart


            class TestIn:
                @pytest.fixture
                def cart(self, cart):
                    return cart + 1

                def test_in(self, cart):
                    assert cart


            def test_out(cart):
                assert cart
            """,
            new Edit("src/plug.py", "return 1", "return 3", "test_in", "test_out")),
        new(
            "a protocol a class meets without naming it, beside one that names it",
            ["mypy", "pyright"],
            """
            --- src/shop/__init__.py
            --- src/shop/pay.py
            from typing import Protocol


            class Pays(Protocol):
                def pay(self) -> int: ...


            class Card(Pays):
                def pay(self) -> int:
                    return 1


            class Gold(Card):
                def pay(self) -> int:
                    return 2


            def total() -> int:
                return 7


            class Slip:
                def pay(self) -> int:
                    total()
                    return 3


            def run(p: Pays) -> int:
                return p.pay()
            --- tests/test_p.py
            from shop.pay import Card, Gold, Slip, run


            def test_named():
                assert run(Card()) and run(Gold())


            def test_shaped():
                assert run(Slip())
            """,
            new Edit("src/shop/pay.py", "return 1", "return 4", "test_named"),
            new Edit("src/shop/pay.py", "return 2", "return 5", "test_named"),
            new Edit("src/shop/pay.py", "return 3", "return 6") { By = "src.shop.pay.Pays.pay" },
            new Edit("src/shop/pay.py", "return 7", "return 8") { By = "src.shop.pay.Pays.pay" }),
        new(
            "a protocol a class names, an abstract base, overloads",
            ["mypy", "pyright"],
            """
            --- src/shop/__init__.py
            --- src/shop/pay.py
            from abc import ABC, abstractmethod
            from typing import Generic, Protocol, TypeVar, overload

            T = TypeVar("T")


            class Pays(Protocol):
                def pay(self) -> int: ...


            class Card(Pays):
                def pay(self) -> int:
                    return 1


            class Shape(ABC):
                @abstractmethod
                def area(self) -> int: ...


            class Square(Shape):
                def area(self) -> int:
                    return 5


            class Box(Generic[T]):
                def __init__(self, it: T) -> None:
                    self.it = it

                def get(self) -> T:
                    return self.it


            def run(p: Pays) -> int:
                return p.pay()


            def area(s: Shape) -> int:
                return s.area()


            @overload
            def same(x: int) -> int: ...
            @overload
            def same(x: str) -> str: ...
            def same(x):
                return x or 7
            --- tests/test_b.py
            from shop.pay import Box, Card, Square, area, run, same


            def test_run():
                assert run(Card())


            def test_area():
                assert area(Square())


            def test_same():
                assert same(1) and same("a")


            def test_box():
                assert Box(Card()).get().pay()
            """,
            new Edit("src/shop/pay.py", "return 1", "return 3", "test_box", "test_run"),
            new Edit("src/shop/pay.py", "return 5", "return 6", "test_area"),
            new Edit("src/shop/pay.py", "x or 7", "x or 8", "test_same"),
            new Edit("src/shop/pay.py", "return self.it", "return (self.it)", "test_box")),
    ];

    public static TheoryData<string, string> Rows() => [.. Shapes.SelectMany(shape => shape.Checkers.Select(checker => (shape.Name, checker)))];

    /// <summary>Each edit of a shape affects the tests that reach it and no other, by either checker.</summary>
    [Theory]
    [MemberData(nameof(Rows))]
    public async Task AnEditOfAShape_AffectsTheTestsThatReachIt(string name, string checker)
    {
        var shape = Shapes.Single(one => one.Name == name);
        var python = await PythonTools.WithAsync("pytest");
        await HoldsAsync(FilesOf(shape.Files, checker), new PythonTools.Machine(python, checker == "pyright" ? PythonTools.Pyright() : null), shape.Edits);
    }

    /// <summary>
    /// A project installed to be edited, by a file that names its folder, is found there though nothing else says where it stands; one whose copy is installed instead is still read where the tree has it; and an environment git does
    /// not ignore is none of the project's code, and what is named of it is bound alike before a change and after.
    /// </summary>
    [Theory]
    [InlineData("mypy", "edited")]
    [InlineData("pyright", "edited")]
    [InlineData("pyright", "copied")]
    [InlineData("mypy", "listed")]
    public async Task AnEnvironmentOfTheProjects_LeadsToItsOwnCode(string checker, string installed)
    {
        var python = await PythonTools.WithAsync("pytest");
        var from = PackagesOf(Path.GetDirectoryName(Path.GetDirectoryName(python))!);
        List<(string Path, string Text)> files =
        [
            ("code/shop/__init__.py", string.Empty), ("code/shop/cart.py", Cart),
            ("tests/conftest.py", "import pytest\n\nfrom shop.cart import make\n\n\n@pytest.fixture\ndef cart():\n    return make()\n"),
            ("tests/test_cart.py", "from shop.cart import make, other\n\n\ndef test_make():\n    assert make()\n\n\ndef test_other():\n    assert other()\n\n\ndef test_cart(cart):\n    assert cart\n"),
            (checker == "pyright" ? "pyrightconfig.json" : "mypy.ini", checker == "pyright" ? "{}\n" : "[mypy]\n"),
        ];

        if (installed != "listed")
        {
            files.Add((".gitignore", "env/\n"));
        }

        await HoldsAsync(
            files,
            new Bare(checker == "pyright" ? PythonTools.Pyright() : null),
            [new("code/shop/cart.py", "return 1", "return 3", "test_cart", "test_make"), new("code/shop/cart.py", "return 2", "return 4", "test_other"),
                // One the checker checks each importer again for: what those name in the environment is then as it was.
                new("code/shop/cart.py", "other() -> int:\n    return 2", "other() -> str:\n    return \"2\"", "test_other")],
            async tree =>
            {
                var environment = Path.Combine(tree, "env");
                Assert.True((await PythonTools.Runner.RunAsync(new ProcessRequest { FileName = python, Arguments = ["-m", "venv", "--without-pip", environment] }, TestContext.Current.CancellationToken)).Succeeded);
                File.Delete(Path.Combine(environment, ".gitignore"));
                var to = PackagesOf(environment);

                // What is installed there is the machine's own, but for what puts a folder on the path.
                foreach (var file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
                {
                    var within = Path.GetRelativePath(from, file);

                    if (!within.Contains("__pycache__", StringComparison.Ordinal) && !within.EndsWith(".pth", StringComparison.Ordinal))
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(to, within))!);
                        File.Copy(file, Path.Combine(to, within));
                    }
                }

                if (installed == "copied")
                {
                    Directory.CreateDirectory(Path.Combine(to, "shop"));
                    await File.WriteAllTextAsync(Path.Combine(to, "shop", "__init__.py"), string.Empty, TestContext.Current.CancellationToken);
                    await File.WriteAllTextAsync(Path.Combine(to, "shop", "py.typed"), string.Empty, TestContext.Current.CancellationToken);
                    await File.WriteAllTextAsync(Path.Combine(to, "shop", "cart.py"), Cart, TestContext.Current.CancellationToken);
                }
                else
                {
                    await File.WriteAllTextAsync(Path.Combine(to, "shop.pth"), Path.Combine(tree, "code") + "\n", TestContext.Current.CancellationToken);
                }
            });
    }

    /// <summary>
    /// A function and a fixture that move to another file of a namespace's second folder, given back where they stood, are followed there: whoever takes them is bound anew, and an edit of either affects the tests that reach it.
    /// </summary>
    [Theory]
    [InlineData("mypy")]
    [InlineData("pyright")]
    public async Task WhatMovesInTheSecondFolderOfANamespace_IsFollowed(string checker)
    {
        const string Bill = "def bill() -> int:\n    return 1\n";
        const string Plug = "import pytest\n\n\n@pytest.fixture\ndef card():\n    return 1\n";
        using var kept = new TempDirectory();
        using var tree = await SyncedAsync(
            FilesOf($"--- pytest.ini\n[pytest]\npythonpath = one two\n--- one/acme/shop/cart.py\n{Cart}--- two/acme/pay/bill.py\n{Bill}--- two/acme/pay/plug.py\n{Plug}"
                + "--- tests/conftest.py\nfrom acme.pay.plug import *\n--- tests/test_bill.py\nfrom acme.pay.bill import bill\n\n\ndef test_bill():\n    assert bill()\n\n\ndef test_card(card):\n    assert card\n", checker),
            new PythonTools.Machine(await PythonTools.WithAsync("pytest"), checker == "pyright" ? PythonTools.Pyright() : null));

        tree.Write("two/acme/pay/bill.py", "from acme.pay.other import bill as bill\n");
        tree.Write("two/acme/pay/other.py", Bill);
        tree.Write("two/acme/pay/plug.py", "from acme.pay.more import *\n");
        tree.Write("two/acme/pay/more.py", Plug);
        await tree.CommitAsync();
        await tree.SyncAsync();

        await AffectsAsync(tree, kept, new("two/acme/pay/other.py", "return 1", "return 3", "test_bill"), Bill);
        await AffectsAsync(tree, kept, new("two/acme/pay/more.py", "return 1", "return 3", "test_card"), Plug);
    }

    /// <summary>What no checker binds is no silence: the line that reaches it says so.</summary>
    [Theory]
    [InlineData("mypy", "from .cart import *\nfrom . import cart\n\n__all__ = [*cart.__all__]\n", "from shop import *\n\n\ndef test_make():\n    assert make()\n", "make, bound to nothing: mypy says nothing of it")]
    [InlineData("pyright", "try:\n    from nowhere_fast import quick\nexcept ImportError:\n    def quick() -> int:\n        return 5\n", "from shop import quick\n\n\ndef test_quick():\n    assert quick()\n", "quick, bound to nothing: pyright says no place it is declared at")]
    public async Task WhatNoCheckerBinds_IsSaid(string checker, string package, string test, string why)
    {
        using var tree = await SyncedAsync(
            FilesOf($"--- src/shop/__init__.py\n{package}--- src/shop/cart.py\n__all__ = [\"make\"]\n\n\n{Cart}--- tests/test_b.py\n{test}", checker),
            new PythonTools.Machine(await PythonTools.WithAsync("mypy"), checker == "pyright" ? PythonTools.Pyright() : null));

        Assert.Contains(new ExtractDynamic(5, why, MypyBinder.Untyped), (await CodebaseGraphToolTests.QueriesAsync(tree)).ExtractOf("tests/test_b.py")!.Dynamic);
    }

    private static async Task HoldsAsync(IReadOnlyList<(string Path, string Text)> files, IProcessRunner machine, IReadOnlyList<Edit> edits, Func<string, Task>? prepared = null)
    {
        using var kept = new TempDirectory();
        using var tree = await SyncedAsync(files, machine, prepared);
        var queries = await CodebaseGraphToolTests.QueriesAsync(tree);
        Assert.All(files.Where(file => file.Path.EndsWith(".py", StringComparison.Ordinal)), file => Assert.Null(queries.ExtractOf(file.Path)!.Lack?.Why));

        foreach (var edit in edits)
        {
            await AffectsAsync(tree, kept, edit, files.Single(file => file.Path == edit.Path).Text);
        }
    }

    /// <summary>The tests <paramref name="edit"/> of a file that holds <paramref name="before"/> affects, and no other; the file is put back after.</summary>
    private static async Task AffectsAsync(CodebaseGraphTree tree, TempDirectory kept, Edit edit, string before)
    {
        var after = before.Replace(edit.Was, edit.Now, StringComparison.Ordinal);
        Assert.NotEqual(before, after);
        tree.Write(edit.Path, after);
        await tree.SyncAsync();
        var now = new CodeFileSide.Bytes(kept.WriteFile("after.py", after), FileContentHash.Of(Encoding.UTF8.GetBytes(after)));
        var was = new CodeFileSide.Blob((await tree.RunGitAsync("rev-parse", $"HEAD:{edit.Path}")).Trim());
        var compared = await tree.Service.CompareAsync(tree.Request(), [new CodeFileSides(edit.Path, was, now)], reach: true, TestContext.Current.CancellationToken);
        Assert.Null(compared.Unheld);
        var affected = CodebaseAffected.Of(await CodebaseGraphToolTests.QueriesAsync(tree), [.. compared.Before!.Changes.Select(change => change.Change)], [compared.Before]);
        var chosen = affected.Tests.DistinctBy(test => test.Listed.Name).OrderBy(test => test.Listed.Name, StringComparer.Ordinal).ToList();

        Assert.Equal(edit.By is null ? [] : [edit.By], affected.Doubts.Where(doubt => doubt.Why.Contains("may be reached through", StringComparison.Ordinal)).Select(doubt => doubt.Why.Split('\'')[3]));

        // Where it is another choice, why each was chosen, and what was not told.
        Assert.True(
            edit.Tests.SequenceEqual(chosen.Select(test => test.Listed.Name!)),
            $"""
            '{edit.Was}' of {edit.Path} is to choose {string.Join(' ', edit.Tests)}, and chose:
            {string.Join('\n', chosen.Select(test => $"{test.Listed.Name}: {string.Join("; ", affected.PathOf(test).Select(step => $"{step.Name} {step.Said}"))}"))}
            changes: {string.Join(' ', affected.Changes.Select(change => $"{change.Id}{(change.Rebound ? " (bound otherwise)" : null)}"))}
            lacking: {string.Join('\n', affected.Lacking)}
            doubts: {string.Join('\n', affected.Doubts.Select(doubt => $"{doubt.Kind} {doubt.Path} {doubt.Why}"))}
            """);
        tree.Write(edit.Path, before);
    }

    private static async Task<CodebaseGraphTree> SyncedAsync(IReadOnlyList<(string Path, string Text)> files, IProcessRunner machine, Func<string, Task>? prepared = null)
    {
        var tree = await CodebaseGraphTree.CreateAsync();

        foreach (var (path, text) in files)
        {
            tree.Write(path, text);
        }

        await tree.CommitAsync();
        await (prepared?.Invoke(tree.Tree) ?? Task.CompletedTask);
        tree.Over([.. CodeGraphExtractors.OfThisBuild.All]).Resolving(new PythonResolver(machine, tree.Harness.FileSystem, tree.Store, () => new PythonInstalls(tree.Harness.FileSystem, OperatingSystem.IsWindows(), machine)));
        await tree.SyncAsync();
        return tree;
    }

    /// <summary>The files <paramref name="text"/> holds, each after a line of its path, with a configuration of <paramref name="checker"/> where it is not the one a project is bound by unasked.</summary>
    private static List<(string Path, string Text)> FilesOf(string text, string checker)
    {
        var files = $"\n{text.ReplaceLineEndings("\n")}".Split("\n--- ").Skip(1).Select(file => file.Split('\n', 2)).Select(file => (file[0], file.Length > 1 && file[1].Length > 0 ? file[1].TrimEnd('\n') + "\n" : string.Empty)).ToList();
        return checker == "pyright" ? [.. files, ("pyrightconfig.json", "{}\n")] : files;
    }

    private static string PackagesOf(string environment)
        => OperatingSystem.IsWindows() ? Path.Combine(environment, "Lib", "site-packages") : Path.Combine(Assert.Single(Directory.GetDirectories(Path.Combine(environment, "lib"))), "site-packages");

    /// <summary>A machine whose PATH names no tool of Python's but <paramref name="pyright"/>, and which was started in no environment.</summary>
    private sealed class Bare(string? pyright) : IProcessRunner
    {
        public Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken = default) => PythonTools.Runner.RunAsync(request, cancellationToken);

        public ProgramLocation Locate(string command) => command == "node" ? PythonTools.Runner.Locate(command) : command == "pyright-langserver" && pyright is not null ? new(command, ProgramFound.OnPath, pyright) : new(command, ProgramFound.Nowhere);

        public ProgramLocation Locate(string command, string startsIn) => Locate(command);

        public IReadOnlyDictionary<string, string?> Sees(IReadOnlyDictionary<string, string?> environment) => new Dictionary<string, string?>(StringComparer.Ordinal);
    }
}
