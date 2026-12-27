using DssHarness.Core.Codebase;
using DssHarness.Core.Codebase.Languages;

namespace DssHarness.Tests;

/// <summary>
/// What a call or a read of PHP's is bound to: what PHP's own rules of names and the types the code declares settle, and
/// nothing else. Each row's code calls a method only the comment beside a call says is reached, so a call with no comment
/// bound to anything, or one with a comment bound to anything else, fails it.
/// </summary>
public sealed class PhpBindingTests
{
    /// <summary>Two classes whose methods are named alike, so a call bound by its name alone is seen to be.</summary>
    private const string Classes = """
        <?php
        namespace App;
        interface Sends { public function send(): static; }
        class Mailer implements Sends
        {
            public ?Mailer $next = null;
            public static ?Mailer $last = null;
            public $loose;
            public function send(): static { return $this; }
            public function pick(): Printer { return new Printer(); }
            public function maybe(): ?Printer { return null; }
            public function either(): Printer|Mailer { return $this; }
            /** @return Printer */
            public function told() { return new Printer(); }
            public static function make(): self { return new self(); }
            public static function fresh(): static { return new static(); }
        }
        class Loud extends Mailer { public function shout(): void {} }
        class Printer { public function send(): void {} public function print(): void {} }
        enum Kind { case One; const Printer P = new Printer(); public function label(): string { return ''; } }
        function printer(): Printer { return new Printer(); }
        """;

    /// <summary>
    /// What a call gives is of the type its declaration returns, <c>self</c> the class that declares it, <c>static</c> what it
    /// was called on; a property and an enum's case of theirs, a chain of any of them through each in turn, in parentheses or
    /// cloned. A union, a type only a comment writes, none, and an element of an array are of no type said.
    /// </summary>
    [Fact]
    public void AReceiver_IsOfTheTypeItsDeclarationSays() => Holds("""
        function go(Mailer $m, Loud $loud, ?Mailer $maybe, Mailer|Printer $either, array $list, Mailer ...$many): void
        {
            $m->send(); // Mailer.send
            $m->send()->send(); // Mailer.send Mailer.send
            $m->pick()->print(); // Mailer.pick Printer.print
            $m->maybe()?->print(); // Mailer.maybe Printer.print
            $m->either()->send(); // Mailer.either
            $m->told()->print(); // Mailer.told
            $loud->send()->shout(); // Mailer.send Loud.shout
            $m->send()->shout(); // Mailer.send
            Mailer::make()->pick(); // Mailer.make Mailer.pick
            Loud::fresh()->shout(); // Mailer.fresh Loud.shout
            printer()->send(); // printer Printer.send
            \App\printer()->send(); // printer Printer.send
            (new Mailer())->send(); // Mailer.send
            (new Mailer)->send(); // Mailer.send
            new Mailer()->pick()->send(); // Mailer.pick Printer.send
            (clone $m)->send(); // Mailer.send
            ((($m)))->send(); // Mailer.send
            $m->next->next->pick(); // Mailer.pick
            Mailer::$last->pick(); // Mailer.pick
            Kind::One->label(); // Kind.label
            $m->loose->send();
            $maybe->send(); // Mailer.send
            $either->send();
            $list[0]->send();
            $many->send();
            $m::make(); // Mailer.make
            $unknown->send();
            unknown()->send();
            $m->send(...)->send(); // Mailer.send
            ($m ?? $loud)->send();
            "{$m->send()} {$loud->shout()}"; // Mailer.send Loud.shout
            "{$list[array_map(fn (Printer $m) => $m->print(), $list)]}";
        }
        """);

    /// <summary>
    /// A variable is what it was last given: what a declared call, a property, another variable or a clone gives, read as it was
    /// before while it is being given another; nothing said where an operator joins several, a list is taken apart, or a
    /// function of PHP's own writes it.
    /// </summary>
    [Fact]
    public void AVariable_IsWhatItWasLastGiven() => Holds("""
        function go(Mailer $m, $rows): void
        {
            $a = $m->pick(); // Mailer.pick
            $a->print(); // Printer.print
            $a = $a->unknown();
            $a->print();
            $b = $m;
            $c = clone $b;
            $c->pick(); // Mailer.pick
            $d = $m->next;
            $d->pick(); // Mailer.pick
            $m = $m->pick(); // Mailer.pick
            $m->print(); // Printer.print
            $b->pick(); // Mailer.pick
            $e = $b ?: $c;
            $e->pick();
            $f = $g = new Mailer();
            $g->pick(); // Mailer.pick
            [$g, 'k' => $b] = $rows;
            $g->pick();
            $b->pick();
            list($c) = $rows;
            $c->pick();
            $d = new Mailer();
            preg_match('/x/', 'x', $d);
            $d->pick();
            $h = new Mailer();
            unset($h);
            $h->pick();
            $i = printer(...); // printer
            $i->print();
            $j = new Mailer();
            $j->next = null;
            $j->pick(); // Mailer.pick
            $j == $rows;
            $j->pick(); // Mailer.pick
        }
        """);

    /// <summary>Past a branch a variable is of a class only where every way to there leaves it of that class: an <c>if</c>, with braces, without, and in the alternative syntax; a <c>switch</c>'s cases; a <c>try</c> left half-way; a condition's own.</summary>
    [Fact]
    public void AVariableABranchMayGiveAnotherValue_IsOfNoClassPastIt() => Holds("""
        function go(bool $c, Mailer $m, Mailer $n, Mailer $o, Mailer $p, Mailer $q, Mailer $r, Mailer $s, Mailer $t): void
        {
            if ($c) {
                $m = new Printer();
                $m->send(); // Printer.send
                $n = new Mailer();
            }
            $m->send();
            $n->send(); // Mailer.send
            if ($c) $n = new Printer();
            $n->send();
            if ($c):
                $x = 1;
                $o = new Printer();
                $o->send(); // Printer.send
            else:
                $o->pick();
            endif;
            $o->send();
            switch ($c) {
                case 1:
                    foo();
                    $p = new Printer();
                    $p->send(); // Printer.send
                    break;
                default:
                    $p->send();
            }
            try {
                $q = new Printer();
                $q = new Mailer();
            } catch (Loud $e) {
                $q->send();
                $e->shout(); // Loud.shout
            }
            $c && $r = new Printer();
            $r->send();
            if ($c) { $only = new Mailer(); }
            $only->pick(); // Mailer.pick
            { $s = new Printer(); }
            while ($c) { if ($c) { $s = new Mailer(); } }
            $s->send();
            $y = $c ? $t = new Printer() : 1;
            $t->send();
            $t = new Mailer();
            $t->send(); // Mailer.send
        }
        """);

    /// <summary>
    /// A test, <c>instanceof</c>, proves the class of a variable where the code runs only when it held: past <c>&amp;&amp;</c>, in the
    /// middle of a conditional operator, in the block of its <c>if</c>, its <c>elseif</c> or its <c>while</c>, with braces, without, and in the
    /// alternative syntax. Nowhere past those, nor where <c>||</c>, another operator or a call takes what it gives.
    /// </summary>
    [Fact]
    public void ATestThatHeld_ProvesTheClass_WhereItHeldAlone() => Holds("""
        function go($x, $y, $z, bool $c, array $rows): void
        {
            if ($x instanceof Mailer) {
                $x->send(); // Mailer.send
                foreach ($rows as $row) { $x->pick(); } // Mailer.pick
            }
            $x->send();
            if ($c && ($x instanceof Mailer) && ($y instanceof Printer && $x->send())) { // Mailer.send
                $x->pick(); // Mailer.pick
                $y->print(); // Printer.print
            } else { $x->pick(); }
            if ($x instanceof Mailer || $c) { $x->pick(); }
            if ($x instanceof Mailer || $x->pick()) { }
            $v = $x instanceof Mailer ? $x->pick() : $x->send(); // Mailer.pick
            $v = $x instanceof Mailer ?: $x->pick();
            $v = $c && $x instanceof Mailer ? $x->pick() : 1; // Mailer.pick
            $x->pick();
            if ($c) { } elseif ($x instanceof Mailer) { $x->pick(); } else { $x->pick(); } // Mailer.pick
            while ($x instanceof Mailer) { $x->pick(); $x = $z; } // Mailer.pick
            if ($x instanceof Mailer) $x->pick(); // Mailer.pick
            $x->pick();
            if ($x instanceof Mailer):
                $x->pick(); // Mailer.pick
            endif;
            $x->pick();
            if (($x instanceof Mailer) === $c) { $x->pick(); }
            if (foo($x instanceof Mailer)) { $x->pick(); }
            if (($w = foo()) instanceof Mailer) { $w->pick(); } // Mailer.pick
            if ($x instanceof Mailer and $c) { $x->pick(); }
            if ($rows[0] instanceof Mailer) { $rows->pick(); }
            if ((string) $x instanceof Mailer) { $x->pick(); }
            $f = $x instanceof Mailer ? fn () => $x->pick() : null; // Mailer.pick
            $x instanceof Mailer && $x->pick(); // Mailer.pick
            $x->pick();
            return $x instanceof Mailer && $x->pick(); // Mailer.pick
        }
        """);

    /// <summary>
    /// An <c>assert</c> that is a statement of its own proves what its assertion, its first argument, says where it is true, from its end to the block's or the next
    /// value given, whatever its message; and one within another expression, under a condition in no braces, of what is not told, or a method of the name, nothing.
    /// </summary>
    [Fact]
    public void AnAssert_ProvesTheClass_PastIt() => Holds("""
        function go($x, $y, $z, $c, Mailer $m)
        {
            assert($x instanceof Mailer);
            $x->pick(); // Mailer.pick
            $x = $z;
            $x->pick();
            \Assert($x instanceof Mailer && !!$y instanceof Printer, "no {$x->pick()}" . $x->pick());
            $x->pick(); // Mailer.pick
            $y->print(); // Printer.print
            assert($m instanceof Loud, 'loud');
            $m->shout(); // Loud.shout
            $m->pick(); // Mailer.pick
            if ($c) { assert($z instanceof Mailer); $z->pick(); } // Mailer.pick
            $z->pick();
            if ($c) assert($z instanceof Mailer);
            $z->pick();
            assert($z instanceof Mailer || $c);
            assert(!$z instanceof Mailer);
            assert($c, $z instanceof Mailer);
            assert(($z instanceof Mailer) === $c);
            assert($c ? $z instanceof Mailer : $c);
            $c && assert($z instanceof Mailer);
            $c = assert($z instanceof Mailer);
            foo(assert($z instanceof Mailer));
            $this->assert($z instanceof Mailer);
            Other\assert($z instanceof Mailer);
            $z->pick();
            foreach ($c as $row) { $row->pick(); assert($row instanceof Mailer); $row->pick(); } // Mailer.pick
            $f = function ($x) { assert($x instanceof Mailer); return $x->pick(); }; // Mailer.pick
            switch ($c) { case 1: assert($z instanceof Mailer); $z->pick(); break; default: $z->pick(); } // Mailer.pick
            assert(assertion: $z instanceof Mailer);
        }
        """);

    /// <summary>
    /// PHPUnit's <c>assertInstanceOf(T::class, $x)</c>, a statement of its own on <c>$this</c>, <c>self</c>, <c>static</c> or PHPUnit's class by its name, proves the class past it as an <c>assert</c> does,
    /// beside what the variable was; and within another expression, under a condition in no braces, of a class or a value the code does not write there, on another's or by another name, nothing.
    /// </summary>
    [Fact]
    public void AnAssertedInstance_ProvesTheClass_PastIt() => Holds("""
        use PHPUnit\Framework\Assert as Is;
        class GoTest extends \PHPUnit\Framework\TestCase
        {
            public ?GoTest $other = null;
            public function testGo($x, $y, $z, $c, Mailer $m, $i, array $rows, $any)
            {
                $this->assertInstanceOf(Mailer::class, $x);
                $x->pick(); // Mailer.pick
                $x = $z;
                $x->pick();
                SELF::AssertInstanceOf(\App\Printer::class, $y, "no {$y->print()}");
                $y->print(); // Printer.print
                static::assertInstanceOf(Loud::class, $m,);
                $m->shout(); // Loud.shout
                $m->pick(); // Mailer.pick
                Is::assertInstanceOf(Mailer::class, $i);
                $i->pick(); // Mailer.pick
                if ($c) { $this->assertInstanceOf(Mailer::class, $z); $z->pick(); } // Mailer.pick
                $z->pick();
                if ($c) $this->assertInstanceOf(Mailer::class, $z);
                $c = $this->assertInstanceOf(Mailer::class, $z);
                $c && $this->assertInstanceOf(Mailer::class, $z);
                foo($this->assertInstanceOf(Mailer::class, $z));
                $this->assertInstanceOf('App\Mailer', $z);
                $this->assertInstanceOf($c, $z);
                $this->assertInstanceOf(Mailer::NAME, $z);
                $this->assertInstanceOf(Mailer::class, $rows[0]);
                $this->assertInstanceOf(Mailer::class, $z->next);
                $this->assertInstanceOf(Mailer::class, $z ?? $c);
                $this->assertInstanceOf(object: $z, expected: Mailer::class);
                $this->assertNotInstanceOf(Mailer::class, $z);
                $this->other->assertInstanceOf(Mailer::class, $z);
                $c->assertInstanceOf(Mailer::class, $z);
                Mailer::assertInstanceOf(Mailer::class, $z);
                Other\Assert::assertInstanceOf(Mailer::class, $z);
                assertInstanceOf(Mailer::class, $z);
                $z->pick();
                foreach ($rows as $row) { $row->pick(); $this->assertInstanceOf(Mailer::class, $row); $row->pick(); } // Mailer.pick
                array_map(function ($x) { $this->assertInstanceOf(Mailer::class, $x); return $x->pick(); }, $rows); // Mailer.pick
                (function ($x) { $this->assertInstanceOf(Mailer::class, $x); $x->pick(); })->call($c);
                $this->assertInstanceOf(Mailer::class, $any);
                $o = new class { function f($y) { $y->go(); } };
                $any->pick(); // Mailer.pick
                assert($z instanceof Mailer);
                $this->assertInstanceOf(Mailer::class, $z);
                $z->pick(); // Mailer.pick
            }
        }
        """);

    /// <summary>
    /// What an assertion of the name proves is proved where what it calls is PHPUnit's: the class inherits it from PHPUnit's own, in the tree or outside it, through any of the repository's, and no
    /// nearer class or trait has a method of the name. Where it is not, the variable is what it was, and a call on one of no class is marked.
    /// </summary>
    [Theory]
    [InlineData("class T extends \\PHPUnit\\Framework\\TestCase { GO }", true)]
    [InlineData("class T extends Middle { GO } class Middle extends Base {} abstract class Base extends \\phpunit\\framework\\testcase {}", true)]
    [InlineData("class T extends \\PHPUnit\\Framework\\Assert { GO }", true)]
    [InlineData("class T extends \\PHPUnit\\Framework\\TestCase { use Helps; GO } trait Helps { function assertSame($a, $b) {} }", true)]
    [InlineData("class T { GO }", false)]
    [InlineData("class T extends \\Lib\\TestCase { GO }", false)]
    [InlineData("class T extends \\PHPUnit\\Framework\\TestCase { use Checks; GO } trait Checks { function AssertInstanceof($a, $b) {} }", false)]
    [InlineData("class T extends Base { GO } class Base extends \\PHPUnit\\Framework\\TestCase { static function assertInstanceOf($a, $b) {} }", false)]
    [InlineData("class T extends \\PHPUnit\\Framework\\TestCase { GO function assertInstanceOf($a, $b) {} }", false)]
    [InlineData("trait T { GO }", false)]
    public void WhatAnAssertedInstanceProves_IsAskedOfTheClassItIsCalledOn(string classes, bool proves)
    {
        const string Go = "function go($x, Printer $p) {\n$this->assertInstanceOf(Mailer::class, $x);\n$this->assertInstanceOf(Mailer::class, $p);\n$x->pick();\n$p->print();\n$p->pick();\n}";
        const string PhpUnit = "<?php\nnamespace PHPUnit\\Framework;\nabstract class Assert { final public static function assertInstanceOf(string $expected, mixed $actual): void {} }\nabstract class TestCase extends Assert {}\n";
        var test = ("tests/T.php", $"<?php\nnamespace App;\n{classes.Replace("GO", Go, StringComparison.Ordinal)}\n");
        List<string> expected = proves ? ["6 Mailer.pick", "7 Printer.print", "8 Mailer.pick"] : ["7 Printer.print"];

        foreach (var linked in (CodeGraphLinked[])[Link(("src/classes.php", Classes), test), Link(("src/classes.php", Classes), ("lib/PHPUnit.php", PhpUnit), test)])
        {
            Assert.Equal(expected, linked.Edges.Where(edge => edge is { From: "php:App.T.go", Kind: CodeEdgeKinds.Calls } && !edge.To.EndsWith("InstanceOf", StringComparison.OrdinalIgnoreCase))
                .Select(edge => $"{edge.Line} {edge.To["php:App.".Length..]}").Order(StringComparer.Ordinal));
            Assert.Equal(!proves, linked.Signs.TryGetValue("php:App.T.go", out var signs) && signs.Contains(CodeGraphLimit.Untyped, StringComparer.Ordinal));
        }
    }

    /// <summary>What an <c>assert</c> proved stays where an assertion past it is not PHPUnit's, of the same class or of another; and where it is, the more derived of the two answers.</summary>
    [Theory]
    [InlineData("\\Lib\\TestCase", "6 Loud.shout", "7 Mailer.pick", "10 Mailer.pick")]
    [InlineData("\\PHPUnit\\Framework\\TestCase", "6 Loud.shout", "7 Mailer.pick", "10 Mailer.pick", "11 Loud.shout")]
    public void WhatTheCodeAloneProves_StaysPastAnAssertedInstance(string built, params string[] links)
    {
        var linked = Link(("src/classes.php", Classes), ("tests/T.php", $"<?php\nnamespace App;\nclass T extends {built} {{ function go(Sends $m, Sends $n) {{\nassert($m instanceof Loud);\n$this->assertInstanceOf(Loud::class, $m);\n"
            + "$m->shout();\n$m->pick();\nassert($n instanceof Mailer);\n$this->assertInstanceOf(Loud::class, $n);\n$n->pick();\n$n->shout();\n} }\n"));

        Assert.Equal(links, linked.Edges.Where(edge => edge is { From: "php:App.T.go", Kind: CodeEdgeKinds.Calls }).OrderBy(edge => edge.Line).Select(edge => $"{edge.Line} {edge.To["php:App.".Length..]}"));
    }

    /// <summary>A base that comes to declare the assertion itself, to extend another class, or to go takes away, synced again, what it proved in a test that did not change, and gives it back.</summary>
    [Fact]
    public async Task WhatAnAssertedInstanceProves_IsWhatTheBaseSaysNow()
    {
        using var graph = await CodebaseGraphTree.CreateAsync();
        graph.Over(new PhpExtractor(), new ListedExtractor());
        graph.Write("src/Cart.php", "<?php\nclass Cart { function add() {} }\n");
        graph.Write("tests/Base.php", "<?php\nclass Base extends PHPUnit\\Framework\\TestCase {}\n");
        graph.Write("tests/use.php", "<?php\nclass Uses extends Base { function go($x) {\n$this->assertInstanceOf(Cart::class, $x);\n$x->add();\n} }\n");
        await graph.CommitAsync();
        await graph.SyncAsync();
        Assert.Equal(["4 Cart.add"], Said());

        await Becomes("<?php\nclass Base extends PHPUnit\\Framework\\TestCase { function assertInstanceOf($a, $b) {} }\n", ["3 Base.assertInstanceOf"]);
        await Becomes("<?php\nclass Base extends PHPUnit\\Framework\\TestCase {}\n", ["4 Cart.add"]);
        await Becomes("<?php\nclass Base extends Other {}\n", []);
        await Becomes("<?php\nclass Base extends \\PHPUnit\\Framework\\Assert {}\n", ["4 Cart.add"]);
        await Becomes("<?php\n", []);

        async Task Becomes(string text, string[] links)
        {
            graph.Write("tests/Base.php", text);
            Assert.Equal(1, (await graph.SyncAsync()).Extracted);
            Assert.Equal(links, Said());
            await graph.SyncAsync(rebuild: true);
            Assert.Equal(links, Said());
        }

        List<string> Said() => [.. graph.Symbols().Edges.Where(edge => edge.Kind == CodeEdgeKinds.Calls).Select(edge => $"{edge.Line} {edge.To[4..]}").Order(StringComparer.Ordinal)];
    }

    /// <summary>
    /// A test denied proves the class where it did not hold: past <c>||</c>, in the last of a conditional operator, in the branches past
    /// its <c>if</c>'s; and past the <c>if</c> itself where its block always leaves, and it is a statement nothing else leads past.
    /// </summary>
    [Fact]
    public void ATestDenied_ProvesTheClass_WhereItFailed() => Holds("""
        function go($x, $y, bool $c, array $rows): void
        {
            if (!$x instanceof Mailer || $x->pick()) { $x->send(); } else { $x->send(); } // Mailer.pick Mailer.send
            if (!($x instanceof Mailer)) { $x->pick(); } elseif ($x->send()) { $x->pick(); } else { $x->pick(); } // Mailer.pick Mailer.send
            $x->pick();
            $v = !$x instanceof Mailer ? $x->send() : $x->pick(); // Mailer.pick
            if (!!$x instanceof Mailer) { $x->pick(); } // Mailer.pick
            if (!($x instanceof Mailer && $y instanceof Printer)) { return; }
            $x->pick(); // Mailer.pick
            $y->print(); // Printer.print
        }
        function loop(array $rows, bool $c, $x): void
        {
            foreach ($rows as $row) {
                if (!$row instanceof Mailer) continue;
                $row->pick(); // Mailer.pick
                if ($c) { if (!$x instanceof Mailer) { throw foo(); } $x->pick(); } // Mailer.pick
                $x->pick();
            }
            if ($c) if (!$x instanceof Mailer) return;
            $x->pick();
            if ($c) { return; } elseif (!$x instanceof Mailer) { return; }
            $x->pick();
            if ($c) { foo(); } elseif (!$x instanceof Mailer) { return; }
            $x->pick();
            if (!$x instanceof Mailer) { if ($c) { return; } }
            $x->pick();
            if (!$x instanceof Mailer): return; endif;
            $x->pick(); // Mailer.pick
            $x = foo();
            $x->pick();
        }
        """);

    /// <summary>
    /// An <c>else</c> is the innermost <c>if</c>'s it can be of, as PHP reads it where no braces say: what a condition proves holds in
    /// its own branches alone; and each case of a <c>switch</c> is a block a <c>break</c> leaves.
    /// </summary>
    [Fact]
    public void ABranchInNoBraces_IsTheInnermostIfs() => Holds("""
        function go($x, bool $c): void
        {
            if (!$x instanceof Mailer) if ($c) foo(); else $x->pick();
            if (!$x instanceof Mailer) while ($c) foo(); else $x->pick(); // Mailer.pick
            if ($x instanceof Mailer) if ($c) foo(); else $x->pick(); // Mailer.pick
            if ($c) if (!$x instanceof Mailer) foo(); else $x->pick(); else $x->send(); // Mailer.pick
            if (!$x instanceof Mailer) foo(); else if ($c) $x->pick(); else $x->pick(); // Mailer.pick
            if (!$x instanceof Mailer) { foo(); } elseif ($c) { $x->pick(); } else { $x->pick(); } // Mailer.pick
            $x->pick();
            if ($c) if (!$x instanceof Mailer) { foo(); } else { $x->pick(); } else { $x->send(); } // Mailer.pick
            if (!$x instanceof Mailer) if ($c) { foo(); } else { $x->pick(); }
            $x->pick();
            switch ($c) {
                case 1:
                    if (!$x instanceof Mailer) { break; }
                    $x->pick(); // Mailer.pick
                case 2:
                    $x->pick();
            }
            $x->pick();
        }
        """);

    /// <summary>
    /// What is proved of a variable holds until it is given another value, beside what it was: a method the type proved does not declare is
    /// the declared type's, of two that do the more derived one's; and past the block the variable is what it was before.
    /// </summary>
    [Fact]
    public void WhatIsProved_IsBesideWhatIsDeclared_UntilAnAssignment() => Holds("""
        function go(Mailer $m, Loud $loud, Sends $s, Mailer $n, bool $c, Mailer $o): void
        {
            if ($m instanceof Loud) {
                $m->shout(); // Loud.shout
                $m->pick(); // Mailer.pick
                $m = foo();
                $m->shout();
            }
            $m->pick();
            if ($n instanceof Loud) { $n->shout(); } // Loud.shout
            $n->pick(); // Mailer.pick
            $n->shout();
            if ($n instanceof \Countable) { $n->pick(); } // Mailer.pick
            if ($n instanceof Sends) { $n->send(); } // Mailer.send
            if ($s instanceof Printer) { $s->print(); $s->send(); } // Printer.print Printer.send
            if ($n instanceof Loud) { if ($n instanceof \Countable) { $n->shout(); $n->pick(); } $n->shout(); } // Mailer.pick Loud.shout
            while ($n instanceof Loud) { $n->pick(); $n = $loud; } // Mailer.pick
            if ($o instanceof Loud) { if ($c) { $o = new Mailer(); } $o->pick(); } // Mailer.pick
            $o->pick(); // Mailer.pick
        }
        """);

    /// <summary>
    /// A variable given to a function of the repository's that takes it by reference may be anything past the call: whichever file declares the
    /// function, by its name in any case, at that argument, by a parameter's name, past a spread, a method's of whichever type, a
    /// constructor's, or of what the code computes; in a loop, before the call too. Given to one that does not, it is what it was.
    /// </summary>
    [Fact]
    public void AVariableTakenByReference_IsOfNoClassPastTheCall()
    {
        Holds("""
            function changes(int $n, &$x): void {}
            function all(&...$rest): void {}
            class Changer { public function __construct(&$x) {} public function change(&$x): void {} public function keep($x): void {} }
            function go(Mailer $m, Mailer $a, Mailer $b, Mailer $c, Mailer $d, Mailer $e, Mailer $f, Mailer $g, Mailer $h, Mailer $i, array $rows, $any): void
            {
                foo($m, $any->keep($m));
                $m->pick(); // Mailer.pick
                $any->change(foo($m), $m);
                changes($m);
                strlen(($m));
                $m->pick(); // Mailer.pick
                CHANGES(1, $m);
                $m->pick();
                $m = new Mailer();
                $m->pick(); // Mailer.pick
                changes(1, $any, $a); $a->pick(); // changes Mailer.pick
                all(1, 2, $a); $a->pick(); // all
                changes(x: $b, n: 1); $b->pick(); // changes
                $any->Change($c); $c->pick();
                new Changer($d); $d->pick();
                new Mailer($d2 = new Mailer()); new Mailer($d2); $d2->pick(); // Mailer.pick
                new class($d2) { public function __construct(&$x) {} }; $d2->pick();
                $rows['f']($e); $e->pick();
                $any($f); $f->pick();
                foreach ($rows as $row) { $g->pick(); changes(1, $g); } // changes
                if ($any) { changes(1, $h); } $h->pick(); // changes
                $i->pick(changes(1, $i), $i->send()); // changes Mailer.pick
                $j = $i;
                $i->pick();
                $j->pick();
            }
            """, ("CHANGES(1, $m);", "changes"), ("changes($m);", "changes"));
    }

    /// <summary>
    /// <c>$this</c>, <c>static</c> and <c>self</c> in a closure bound to another are what the expression it stands in says, and of no class where that
    /// says none: of <c>Closure::bind</c>, <c>bindTo</c>, <c>call</c>, of a variable the code binds, of a call of what it computes, or of a function
    /// of the repository's that binds what it is given there; and those around it in every other, one given to a function that does not among them.
    /// </summary>
    [Fact]
    public void AClosureBoundToAnother_IsOfWhatTheExpressionSays() => Holds("""
        function binds(int $n, \Closure $c): void { $c->bindTo(new Mailer())(); }
        class Boot
        {
            public function send() {}
            public static function make() {}
            public function go(Mailer $m, Loud $loud, $any): void
            {
                \Closure::bind(function () { $this->send(); self::make(); }, $m, Mailer::class)(); // Mailer.send Mailer.make
                Closure::bind(function () { $this->send(); self::make(); }, $any, $any); foo();
                Closure::bind(fn () => $this->send(), $m); // Mailer.send
                Closure::bind(function () { self::make(); }, null, Loud::class); // Mailer.make
                (function () { $this->shout(); self::make(); })->call($loud); // Loud.shout Mailer.make
                (function () { $this->send(); self::make(); })->bindTo($any); // Boot.make
                (static fn () => $this->shout())->bindTo(new Loud()); // Loud.shout
                (function () { array_map(function () { $this->shout(); }, []); })->call($loud); // Loud.shout
                $f = function () { $this->send(); };
                $f->bindTo($m);
                $g = function () { $this->send(); }; // Boot.send
                $any(function () { $this->send(); });
                foo(function () { $this->send(); self::make(); }); // Boot.send Boot.make
                binds(1, function () { $this->send(); self::make(); }); // binds
                binds(c: function () { $this->send(); }, n: 1); // binds
                binds(function () { $this->send(); }, 1); // binds Boot.send
                $h = function () { $this->send(); };
                binds(1, $h); // binds
                $i = fn () => $this->send(); // Boot.send
                binds($i, 1); // binds
                $j = static function () { self::make(); };
                $k = $j;
                foreach ([1] as $n) { binds($n, $k); } // binds
                $l = function () { $this->send(); };
                $any($l);
            }
        }
        """);

    /// <summary>What a base's method called through <c>parent::</c> gives as <c>static</c> is of the class the code is in, which PHP calls it on.</summary>
    [Fact]
    public void WhatParentGives_IsOfTheClassTheCodeIsIn() => Holds("""
        class Fast extends Mailer
        {
            public function shout(): void {}
            public function go(): void
            {
                parent::send()->shout(); // Mailer.send Fast.shout
                parent::fresh()->shout(); // Mailer.fresh Fast.shout
                parent::make()->shout(); // Mailer.make
            }
        }
        """);

    /// <summary>
    /// A variable of a file's top it may be given a value is of no class past that, since the file that includes this one may have given it another; and
    /// one that a name the code computes may write, <c>${$name} = 1</c> or <c>$$name = 1</c>, is of none.
    /// </summary>
    [Fact]
    public void AVariableAnIncluderOrAComputedNameMayGive_IsOfNoClass() => Holds("""
        $a ??= new Mailer();
        $a->pick();
        if (!isset($b)) { $b = new Mailer(); $b->pick(); } // Mailer.pick
        $b->pick();
        if (!isset($c)) $c = new Mailer();
        $c->pick();
        $d = new Mailer();
        $d->pick(); // Mailer.pick
        function go(string $name): void
        {
            if ($name) { $x = new Mailer(); }
            $x->pick(); // Mailer.pick
            ${$name} = 1;
            $x->pick();
        }
        """);

    /// <summary>
    /// What a trait gives stands in the place of what the class's base declares, its method with no body in the place of none: a call is linked to the one
    /// that runs, and what the base declares, and the trait's with no body, lead to it by a <c>dispatches</c> edge - a trait's of another trait, and the
    /// method a rule makes, among them; a private method of the base's, which its own code runs, does not.
    /// </summary>
    [Fact]
    public void ATraitsMethod_StandsInTheBases_AndOneWithNoBodyInNones()
    {
        var linked = Link(("src/all.php", """
            <?php
            namespace App;
            abstract class Job { abstract function handle(); function Tell() {} private function own() {} function run() { $this->handle(); $this->tell(); $this->own(); } }
            trait Deep { function tell() {} }
            trait Sends { use Deep; function handle() {} function own() {} }
            trait Greets { abstract function name(): string; function greet() { return $this->name(); } }
            trait Other { function handle() {} }
            class Base { function name(): string { return ''; } }
            class Mail extends Job { use Sends; }
            class Own extends Job { use Sends; function handle() {} }
            class Ruled extends Job { use Sends, Other { Other::handle insteadof Sends; Sends::handle as run; } }
            class Person extends Base { use Greets; }
            function go(Person $p, Mail $m) { $p->name(); $m->tell(); }

            """));

        Assert.Equal(
            [
                "App.Greets.name dispatches App.Base.name", "App.Job.Tell dispatches App.Deep.tell", "App.Job.handle dispatches App.Own.handle", "App.Job.handle dispatches App.Ruled.handle",
                "App.Job.handle dispatches App.Sends.handle", "App.Job.run overrides-by App.Ruled.run", "App.Other.handle dispatches App.Ruled.handle", "App.Sends.handle dispatches App.Own.handle",
                "App.Sends.handle dispatches App.Ruled.handle", "App.go calls App.Base.name", "App.go calls App.Deep.tell",
            ],
            linked.Edges.Where(edge => edge.Confidence == CodeConfidences.Exact && (edge.Kind == CodeEdgeKinds.Dispatches || edge.From == "php:App.go" || (edge.Kind == CodeEdgeKinds.Overrides && edge.From == "php:App.Ruled.run")))
                .Where(edge => edge.Kind != CodeEdgeKinds.References)
                .Select(edge => edge.Kind == CodeEdgeKinds.Overrides ? $"{edge.To[4..]} overrides-by {edge.From[4..]}" : $"{edge.From[4..]} {edge.Kind} {edge.To[4..]}").Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// What a trait's own code calls is what the class that takes it runs by the name, whichever trait declares it and in whatever order the class
    /// names them: its own method, the one a rule chooses, that of a trait which uses another.
    /// </summary>
    [Theory]
    [InlineData("class P { use A, B; function hi() {} }", "App.A.hi dispatches App.P.hi", "App.B.hi dispatches App.P.hi")]
    [InlineData("class P { use B, A; function hi() {} }", "App.A.hi dispatches App.P.hi", "App.B.hi dispatches App.P.hi")]
    [InlineData("class P { use A, B { A::hi insteadof B; } }", "App.A.hi dispatches App.P.hi", "App.B.hi dispatches App.P.hi")]
    [InlineData("class P { use A, B { B::hi insteadof A; } }", "App.A.hi dispatches App.P.hi", "App.B.hi dispatches App.P.hi")]
    [InlineData("trait C { use B; function hi() {} } class P { use C; }", "App.B.hi dispatches App.C.hi")]
    [InlineData("trait C { use B; } class P { use A, C; function HI() {} }", "App.A.hi dispatches App.P.HI", "App.B.hi dispatches App.P.HI")]
    public void EveryTraitsMethod_LeadsToTheOneTheClassRuns(string code, params string[] edges)
    {
        var linked = Link(("src/all.php", $"<?php\nnamespace App;\ntrait A {{ function hi() {{}} }}\ntrait B {{ function hi() {{}} function go() {{ $this->hi(); }} }}\n{code}\n"));

        Assert.Equal(edges, linked.Edges.Where(edge => edge is { Kind: CodeEdgeKinds.Dispatches, Confidence: CodeConfidences.Exact }).Select(edge => $"{edge.From[4..]} dispatches {edge.To[4..]}").Order(StringComparer.Ordinal));
        Assert.Contains(linked.Edges, edge => edge is { From: "php:App.B.go", To: "php:App.B.hi", Kind: CodeEdgeKinds.Calls });
    }

    /// <summary>An interface's method is answered by what the class inherits or takes from a trait of that name, in any case and whatever more it takes, as PHP lets it.</summary>
    [Fact]
    public void AnInterfacesMethod_IsAnsweredByTheNameAlone()
    {
        var linked = Link(("src/all.php", """
            <?php
            interface Finds { function find(int $id); function list(); }
            trait Lists { function LIST(...$more) {} }
            class Rows { function Find(int $id, bool $fresh = false) {} }
            class Users extends Rows implements Finds { use Lists; }

            """));

        Assert.Equal(["Finds.find Rows.Find", "Finds.list Lists.LIST"], linked.Edges.Where(edge => edge.Kind == CodeEdgeKinds.Dispatches).Select(edge => $"{edge.From[4..]} {edge.To[4..]}").Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// Synced again, a file that did not change is not read again, and its links are what the files it uses say now - a method gone, a trait's in a base's place, a
    /// parameter taken by reference, a global named - as a graph made anew says; so are they where nothing changed, and where a file is gone.
    /// </summary>
    [Fact]
    public async Task SyncedAgain_AFileThatDidNotChange_IsLinkedToWhatTheOthersSayNow()
    {
        using var graph = await CodebaseGraphTree.CreateAsync();
        graph.Over(new PhpExtractor(), new ListedExtractor());
        graph.Write("src/Cart.php", "<?php\nclass Cart { function add() {} function name() {} }\n");
        graph.Write("src/Names.php", "<?php\ntrait Names { function name() {} }\n");
        graph.Write("src/set.php", "<?php\nfunction set($x) {}\n");
        graph.Write("src/use.php", "<?php\nclass Big extends Cart { use Names; }\n$top = new Cart();\nset(1);\n$top->add();\nfunction go(Cart $c, Big $b) {\n$b->name();\nset($c);\n$c->add();\n}\n");
        await graph.CommitAsync();
        await graph.SyncAsync();

        Assert.Equal(["4 set", "5 Cart.add", "7 Names.name", "8 set", "9 Cart.add", "Cart.name dispatches Names.name"], await Links(read: null));
        Assert.Equal(["4 set", "5 Cart.add", "7 Names.name", "8 set", "9 Cart.add", "Cart.name dispatches Names.name"], await Links(read: 0));

        graph.Write("src/set.php", "<?php\nfunction set(&$x) { global $top; }\n");
        Assert.Equal(["4 set", "7 Names.name", "8 set", "Cart.name dispatches Names.name"], await Links(read: 1));

        graph.Write("src/Names.php", "<?php\ntrait Names { abstract function name(); }\n");
        Assert.Equal(["4 set", "7 Cart.name", "8 set", "Names.name dispatches Cart.name"], await Links(read: 1));

        System.IO.File.Delete(Path.Combine(graph.Tree, "src", "set.php"));
        Assert.Equal(["5 Cart.add", "7 Cart.name", "9 Cart.add", "Names.name dispatches Cart.name"], await Links(read: 0));

        graph.Write("src/Cart.php", "<?php\nclass Cart { function name() {} }\n");
        Assert.Equal(["7 Cart.name", "Names.name dispatches Cart.name"], await Links(read: 1));

        // The links once synced again, which are those of a graph made anew.
        async Task<List<string>> Links(int? read)
        {
            if (read is { } files)
            {
                Assert.Equal(files, (await graph.SyncAsync()).Extracted);
            }

            var links = Said();
            await graph.SyncAsync(rebuild: true);
            Assert.Equal(links, Said());
            return links;
        }

        List<string> Said() => [.. graph.Symbols().Edges.Where(edge => edge.Kind is CodeEdgeKinds.Calls or CodeEdgeKinds.Dispatches)
            .Select(edge => edge.Kind == CodeEdgeKinds.Calls ? $"{edge.Line} {edge.To[4..]}" : $"{edge.From[4..]} dispatches {edge.To[4..]}").Order(StringComparer.Ordinal)];
    }

    /// <summary>A value of a class whose whole name is a namespace's too is of the class, whichever file declares the namespace, and wherever it stands among them.</summary>
    [Theory]
    [InlineData("src/a.php")]
    [InlineData("src/z.php")]
    public void AClassNamedAsANamespace_IsTheClass(string path)
    {
        var linked = Link(
            ("src/m.php", "<?php\nnamespace App;\nclass Expr { function m() {} }\nfunction go(Expr $e, \\APP\\expr $f) {\n$e->m();\n$f->m();\nExpr\\inner();\n}\n"),
            (path, "<?php\nnamespace App\\Expr;\nfunction inner() {}\n"));

        Assert.Equal(["5 App.Expr.m", "6 App.Expr.m", "7 App.Expr.inner"], linked.Edges.Where(edge => edge.Kind == CodeEdgeKinds.Calls).Select(edge => $"{edge.Line} {edge.To[4..]}").Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// A call that finds no method on a type of the tree, while the tree declares one of that name, is marked as one no declaration says: of a trait on the class that takes
    /// it, of a value only a check that is not followed proves, of an anonymous class. One of a name the tree declares no method by, of a type outside the tree, or of a base's constructor there, is not.
    /// </summary>
    [Fact]
    public void ACallOfAMethodItsTypeDoesNotDeclare_IsMarked_WhereTheTreeDeclaresTheName()
    {
        var linked = Link(("src/classes.php", Classes), ("src/go.php", """
            <?php
            namespace App;
            trait Uses { function byTrait() { $this->pick(); } function byStatic() { static::PICK(); } function none() { $this->nowhere(); } }
            class Late extends \Outside { function __construct() { parent::__construct(); } function made() { return new class extends Loud { function a() { $this->shout(); } }; } }
            function asserted(Mailer $m) { if (get_class($m) === Loud::class) { $m->shout(); } }
            function linked(Mailer $m) { $m->send()->shout(); }
            function outside(\DateTime $d, Mailer $m) { $d->pick(); $m->nowhere(); $m->pick(); }

            """));

        Assert.Equal(
            ["php:App.Late.made", "php:App.Uses.byStatic", "php:App.Uses.byTrait", "php:App.asserted", "php:App.linked"],
            linked.Signs.Where(signs => signs.Value.Contains(CodeGraphLimit.Untyped, StringComparer.Ordinal) && !signs.Key.StartsWith("php:App.Mailer", StringComparison.Ordinal)).Select(signs => signs.Key).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// In an agent's worktree a class is the worktree's own, whatever the main checkout holds of its name; and what a package's folder holds in the main checkout alone, which git
    /// ignores and the worktree lacks, is of the library: linked to nothing, in either.
    /// </summary>
    [Fact]
    public async Task InAWorktree_AClassIsTheWorktreesOwn_AndAPackagesFolderIsNoneOfIt()
    {
        using var graph = await CodebaseGraphTree.CreateAsync();
        graph.Over(new PhpExtractor(), new ListedExtractor());
        graph.Write(".gitignore", "vendor/\n");
        graph.Write("src/Cart.php", "<?php\nnamespace App;\nclass Cart { function add() {} }\n");
        graph.Write("src/use.php", "<?php\nnamespace App;\nfunction go(Cart $c, \\Lib\\Kit $k) {\n$c->add();\n$k->add();\n}\n");
        await graph.CommitAsync();
        graph.Write("vendor/lib/kit/Kit.php", "<?php\nnamespace Lib;\nclass Kit { function add() {} }\n");
        graph.Write("vendor/composer/autoload_psr4.php", "<?php\nreturn array('Lib\\\\' => array('vendor/lib/kit'), 'App\\\\' => array('src'));\n");
        await graph.SyncAsync();
        var worktree = await graph.WorktreeAsync("w");
        CodebaseGraphTree.WriteIn(worktree, "src/Base.php", "<?php\nnamespace App;\nclass Base { function add() {} }\n");
        CodebaseGraphTree.WriteIn(worktree, "src/Cart.php", "<?php\nnamespace App;\nclass Cart extends Base {}\n");
        await graph.SyncViewAsync("w", worktree);

        Assert.Equal(["4 php:App.Cart.add"], Calls(graph.Symbols().Edges));
        Assert.Equal(["4 php:App.Base.add"], Calls((await graph.CheckAsync("w", worktree, "src/use.php")).Read.Symbols.Edges));

        static IEnumerable<string> Calls(IEnumerable<CodeEdge> edges) => edges.Where(edge => edge is { From: "php:App.go", Kind: CodeEdgeKinds.Calls }).Select(edge => $"{edge.Line} {edge.To}");
    }

    /// <summary>
    /// <c>class_alias</c> of two names the code writes gives the class a second: what is called through it is the class's. Of a name the code computes it is
    /// marked; and where the file writes a type of the second name, a stub for a tool, that is the type.
    /// </summary>
    [Fact]
    public void AClassAlias_IsTheClassItNames()
    {
        var linked = Link(
            ("src/classes.php", Classes),
            ("src/alias.php", "<?php\nnamespace App;\nclass_alias(Mailer::class, 'Shop\\Cart');\nclass_alias('App\\Printer', \\Old_Printer::class);\nclass_alias(Loud::class, 'App\\Quiet');\nif (false) { class Quiet extends Loud {} }\n"),
            ("src/go.php", "<?php\nfunction go(\\Shop\\Cart $c) {\n$c->pick()->print();\n(new Old_Printer())->print();\n(new \\App\\Quiet())->shout();\n}\n"));

        Assert.Equal(
            ["3 App.Mailer.pick exact", "3 App.Printer.print exact", "4 App.Printer.print exact", "5 App.Loud.shout exact"],
            linked.Edges.Where(edge => edge.From == "php:go" && edge.Kind == CodeEdgeKinds.Calls).Select(edge => $"{edge.Line} {edge.To[4..]} {edge.Confidence}").Order(StringComparer.Ordinal));
        Assert.Contains(linked.Edges, edge => edge is { From: "php:Shop.Cart", To: "php:App.Mailer", Kind: CodeEdgeKinds.Inherits });

        Assert.Equal([(2, PhpReading.VariableCall)], Read("src/a.php", "<?php\nclass_alias($name, 'X');\n").Dynamic.Select(mark => (mark.Line, mark.Kind)));
    }

    /// <summary>A variable of a file's top that a function of any file names as a global is of no class once anything has run since it was given its value; one no function names keeps its own.</summary>
    [Theory]
    [InlineData("function set() { global $m; $m = null; }", false)]
    [InlineData("function set() { $GLOBALS['m'] = null; }", false)]
    [InlineData("function set($n) { $GLOBALS[$n] = null; }", false)]
    [InlineData("function set() { global $other; $m = null; $GLOBALS['n'] = 1; }", true)]
    public void AVariableOfTheTop_AFunctionMayChange_IsOfNoClassOnceAnythingRan(string other, bool kept)
    {
        CodeGraphFile[] files = [File("src/classes.php", Classes), File("src/top.php", "<?php\nnamespace App;\n$m = new Mailer();\n$m->pick();\n$m->pick();\nfunction own(Mailer $m) { run(); $m->pick(); }\n")];
        var whole = CodeGraphLinker.Link(files, TreeRoots.Any);

        // The function comes in another file, and goes: the links follow it, as a whole link's do.
        var with = CodeGraphLinkerTests.Stood(CodeGraphLinker.RelinkChange(whole, [File("src/set.php", $"<?php\nnamespace Other;\n{other}\n")], [], TreeRoots.Any));
        var without = CodeGraphLinkerTests.Stood(CodeGraphLinker.RelinkChange(with, [], ["src/set.php"], TreeRoots.Any));

        Assert.Equal([4, 5, 6], Of(whole));
        Assert.Equal(kept ? [4, 5, 6] : [4, 6], Of(with));
        Assert.Equal([4, 5, 6], Of(without));

        static IEnumerable<int> Of(CodeGraphLinked linked) => linked.Edges.Where(edge => edge is { To: "php:App.Mailer.pick", Kind: CodeEdgeKinds.Calls }).Select(edge => edge.Line).Order();
    }

    /// <summary>In a loop a variable may be what a later statement of it gave it the time before; not where the loop itself gives it anew first, nor past the loop's last statement.</summary>
    [Fact]
    public void AVariableALoopGivesAnotherValue_IsOfNoClassInItBeforeThat() => Holds("""
        function go(array $rows, Mailer $m, Mailer $n, Mailer $o, Mailer $p, Mailer $q, Mailer $r): void
        {
            foreach ($rows as $row) {
                $m->send();
                $made = new Mailer();
                $made->send(); // Mailer.send
                $made = other();
                $m = other();
            }
            while ($n->send()) {
                foreach ($rows as $n) { }
            }
            do { $o->send(); } while ($o = other());
            for ($i = 0; $i < 9; $p = other()) { $p->send(); }
            foreach ($rows as $row): $q->send(); $q = other(); endforeach;
            foreach ($rows as $row) $r->send() && $r = other();
            foreach ($rows as [$a, $b]) { $a->send(); }
            $s = new Mailer();
            while ($rows) { $s->send(); } // Mailer.send
            $s->send(); // Mailer.send
        }
        """);

    /// <summary>A variable another name may change, or code that writes variables by a name it computes, is of no class: from a reference anywhere in its function, a <c>global</c>, a <c>static</c>; past <c>extract</c>, <c>$$name</c>, <c>eval</c> and an inclusion, until it is given a value again; and anywhere in code that jumps.</summary>
    [Fact]
    public void AVariableAnotherNameMayChange_IsOfNoClass() => Holds("""
        function one(Mailer $m, Mailer &$byRef, Mailer $n, array $rows, Mailer $o): void
        {
            $m->send();
            $alias = &$m;
            $byRef->send();
            global $n;
            $n->send();
            static $kept = new Mailer();
            $kept->send();
            foreach ($rows as &$row) { }
            $o->send(); // Mailer.send
            $x = $rows & $o;
            $o->send(); // Mailer.send
        }
        function two(Mailer $m, string $name): void
        {
            $m->send(); // Mailer.send
            extract([]);
            $m->send();
            $m = new Mailer();
            $m->send(); // Mailer.send
            $$name = 1;
            $m->send();
            $m = new Mailer();
            include 'x.php';
            $m->send();
        }
        function three(Mailer $m): void
        {
            again:
            $m->send();
            $m = new Printer();
            goto again;
        }
        function four(Mailer $m, array $rows): void
        {
            foreach ($rows as $row) { $m->send(); eval($row); }
        }
        function five(Mailer $m): void { "{$m->send($m = new Printer())}"; $m->send(); }
        """);

    /// <summary>A closure's variables are its own: what it is given, and what it takes of the code around it as that was where the closure is made; an arrow function reads the code around it, and gives none of it a value. A function or a class written in the code sees none of its variables.</summary>
    [Fact]
    public void AClosuresVariables_AreItsOwn() => Holds("""
        function go(Mailer $m, Mailer $n, array $rows, Mailer $r): void
        {
            $f = function (Printer $m) use ($n) {
                $m->print(); // Printer.print
                $n->pick(); // Mailer.pick
                $rows->send();
                $n = new Printer();
                $n->print(); // Printer.print
            };
            $m->pick(); // Mailer.pick
            $n->pick(); // Mailer.pick
            $g = fn (Printer $p) => $p->print() && $m->pick() && $m = $p; // Printer.print Mailer.pick
            $m->pick(); // Mailer.pick
            $h = function () use (&$r) { $r = 1; };
            $r->pick();
            $k = function () { $n->pick(); };
            $l = new class { public $n = 1; public function go() { $n->pick(); } };
            $n->pick(); // Mailer.pick
            array_map(static fn (Mailer $row): Printer => $row->pick(), $rows); // Mailer.pick
            $o = fn () => fn () => $n->pick(); // Mailer.pick
        }
        """);

    /// <summary>
    /// What a trait's use says of its methods is what a call reaches: the one <c>insteadof</c> chooses, the one <c>as</c> names again;
    /// a class's own before either. <c>parent</c> is the class extended, and never a trait's; <c>self</c> of a trait whichever class uses it.
    /// </summary>
    [Fact]
    public void ATraitsRules_AndParent_AreReadAsPhpReadsThem()
    {
        var linked = Link(("src/t.php", """
            <?php
            namespace App;
            trait A { public function hi(): void {} public function own(): void {} public static function made(): self { return new self(); } }
            trait B { public function hi(): void {} public function own(): void {} }
            class Top { public function hi(): void {} public function up(): void {} }
            class Both extends Top
            {
                use A, B { B::hi insteadof A; A::hi as protected ay; A::own insteadof B; up as private; }
                public function own(): void { parent::hi(); }
                public function go(): void { $this->hi(); $this->ay(); $this->own(); $this->made()->go(); }
            }
            """));

        Assert.Equal(
            [
                ("App.Both.ay", "App.A.hi", 8, "exact"), ("App.Both.go", "App.A.made", 10, "exact"), ("App.Both.go", "App.Both.ay", 10, "exact"), ("App.Both.go", "App.Both.go", 10, "exact"),
                ("App.Both.go", "App.Both.hi", 10, "exact"), ("App.Both.go", "App.Both.own", 10, "exact"), ("App.Both.hi", "App.B.hi", 8, "exact"), ("App.Both.own", "App.Top.hi", 9, "exact"),
            ],
            linked.Edges.Where(edge => edge.Kind == CodeEdgeKinds.Calls).Select(edge => (edge.From[4..], edge.To[4..], edge.Line, edge.Confidence)).OrderBy(edge => edge.Item1, StringComparer.Ordinal).ThenBy(edge => edge.Item2, StringComparer.Ordinal));

        // Whichever class uses the trait is made, and never the trait.
        Assert.DoesNotContain(linked.Edges, edge => edge.Kind == CodeEdgeKinds.Instantiates);
    }

    /// <summary>
    /// A method overrides its bases' of its name with no mark - so a change of it is one for what calls the base's - but a private
    /// one's; an interface's is answered by each class that implements it, itself or through a base.
    /// </summary>
    [Fact]
    public void AMethodOfABasesName_OverridesIt_AndAnInterfacesIsAnswered()
    {
        var linked = Link(("src/o.php", """
            <?php
            namespace App;
            interface Sends { public function send(): void; }
            class Base { public function send(): void {} public function run(): void {} private function hid(): void {} }
            class Mail extends Base implements Sends { public function run(): void {} public function hid(): void {} }
            function go(Sends $s, Base $b): void { $s->send(); $b->run(); }
            """));

        Assert.Equal(
            [("App.Mail.run", "App.Base.run", CodeEdgeKinds.Overrides), ("App.Sends.send", "App.Base.send", CodeEdgeKinds.Dispatches), ("App.go", "App.Base.run", CodeEdgeKinds.Calls), ("App.go", "App.Sends.send", CodeEdgeKinds.Calls)],
            linked.Edges.Where(edge => edge.Kind is CodeEdgeKinds.Calls or CodeEdgeKinds.Overrides or CodeEdgeKinds.Dispatches).Select(edge => (edge.From[4..], edge.To[4..], edge.Kind)).Order());
    }

    /// <summary>What a class inherits runs, and an interface only says there is one: the class's method answers a call whichever stands nearer, and the interface's where no class has it.</summary>
    [Fact]
    public void AClassesInheritedMethod_AnswersBeforeAnInterfaces()
    {
        var linked = Link(("src/i.php", """
            <?php
            interface Says { public function m(): void; public function late(): void; }
            interface More extends Says {}
            class Top { public function m(): void {} }
            class Middle extends Top {}
            abstract class Near extends Middle implements Says {}
            abstract class Even extends Middle implements More {}
            function go(Near $n, Even $e): void { $n->m(); $e->m(); $n->late(); }
            """));

        Assert.Equal([("php:Says.late", CodeConfidences.Exact), ("php:Top.m", CodeConfidences.Exact)], linked.Edges.Where(edge => edge is { From: "php:go", Kind: CodeEdgeKinds.Calls }).Select(edge => (edge.To, edge.Confidence)).Order());
    }

    /// <summary>Classes, functions and methods are found in any case of the letters A to Z, constants and properties in their own: and the nearest class that declares one decides, whatever case it writes it in.</summary>
    [Fact]
    public void ANameInAnotherCase_IsFoundAsPhpFindsIt()
    {
        var linked = Link(
            ("src/a.php", """
                <?php
                namespace App\Lib;
                class Mailer { const LIMIT = 1; public ?Mailer $next = null; public function Send(): static { return $this; } }
                class Quick extends Mailer { public function SEND(): static { return $this; } }
                function helper(): Mailer { return new Mailer(); }
                """),
            ("src/b.php", """
                <?php
                namespace App\Lib;
                function go(MAILER $m, \app\lib\quick $q): void
                {
                    $m->send();
                    $q->send();
                    HELPER()->sEND();
                    new mailer();
                    echo Mailer::limit;
                    $m->Next->send();
                }
                """),
            ("src/c.php", "<?php\nfunction top() {}\nTOP();\n"));

        Assert.Equal(
            [
                ("App.Lib.go", "App.Lib.Mailer.Send", 5), ("App.Lib.go", "App.Lib.Quick.SEND", 6), ("App.Lib.go", "App.Lib.Mailer.Send", 7), ("App.Lib.go", "App.Lib.helper", 7),
                ("App.Lib.go", "App.Lib.Mailer", 8), ("src/c.php.(script)", "top", 3),
            ],
            linked.Edges.Where(edge => edge.Line > 0 && edge.From[4..] is "App.Lib.go" or "src/c.php.(script)" && edge.Kind is CodeEdgeKinds.Calls or CodeEdgeKinds.Instantiates or CodeEdgeKinds.Uses)
                .Where(edge => !edge.From.EndsWith("Send", StringComparison.Ordinal) && !edge.From.EndsWith("helper", StringComparison.Ordinal))
                .Select(edge => (edge.From[4..], edge.To[4..], edge.Line)).OrderBy(edge => edge.Item1, StringComparer.Ordinal).ThenBy(edge => edge.Line).ThenBy(edge => edge.Item2, StringComparer.Ordinal));
    }

    /// <summary>A call reaches the one method of its name whatever it is given - PHP passes over what is too much - and never a base's in its place.</summary>
    [Fact]
    public void ACallOfMoreArguments_ReachesTheNearestMethodAllTheSame()
    {
        var linked = Link(("src/n.php", "<?php\nclass A { public function m($a = 0) {} }\nclass B extends A { public function m() {} }\nfunction go(B $b) { $b->m(1); }\n"));

        Assert.Equal(["php:B.m"], linked.Edges.Where(edge => edge is { From: "php:go", Kind: CodeEdgeKinds.Calls }).Select(edge => edge.To));
    }

    /// <summary>
    /// A value of a type outside the tree reaches the methods of the classes built on that very type, and never on another of its
    /// last name; a call not bound says so of its file, and its method's name is looked for nowhere. What is
    /// made of that type, its own name and <c>parent</c> of it are that type alone, and reach nothing.
    /// </summary>
    [Fact]
    public void AnOutsideTypesValue_IsAnsweredByWhatIsBuiltOnIt_AndACallNotBoundIsSaid()
    {
        var linked = Link(
            ("src/log.php", "<?php\nnamespace App;\nclass Files implements \\Psr\\Log { public function log(): void {} }\nclass Other implements \\Lib\\Log { public function log(): void {} }\n"),
            ("src/go.php", "<?php\nnamespace App;\nfunction go(\\Psr\\Log $log): void { $log->log(); }\nfunction made(): void { (new \\Psr\\Log)->log(); \\Psr\\Log::log(); }\nclass Up extends \\Psr\\Log { function log(): void { parent::log(); } }\n"),
            ("src/un.php", "<?php\nnamespace App;\nfunction un($log): void { $log->log(); }\n"));

        Assert.Equal([("php:App.go", "php:App.Files.log"), ("php:App.go", "php:App.Up.log")], linked.Edges.Where(edge => edge.Kind == CodeEdgeKinds.Calls).Select(edge => (edge.From, edge.To)));
        Assert.Equal([("php:App.un", CodeGraphLimit.Untyped)], linked.Signs.SelectMany(file => file.Value.Where(sign => sign == CodeGraphLimit.Untyped).Select(sign => (file.Key, sign))));
        Assert.Contains(CodeGraphLimit.Untyped, Assert.Single(new PhpExtractor().Help.DoesNotSee, limit => limit.Name == "undeclared-types").Signs);
    }

    /// <summary>
    /// Of two classes of one name, one declared where a condition holds and one where it does not, only one is loaded: a member one
    /// of them alone declares is a candidate, reached by its name or through a class built on it, and exact from its own code;
    /// one both declare is a candidate of each.
    /// </summary>
    [Fact]
    public void AMemberOfOneOfTwoClassesOfAName_IsACandidate()
    {
        var linked = Link(
            ("src/two.php", "<?php\nif (PHP_VERSION_ID >= 80000) {\n    class Two extends \\PhpToken {}\n    return;\n}\nclass Two { public function m(): void { $this->n(); } private function n(): void {} }\nclass Own extends Two {}\n"),
            ("src/go.php", "<?php\nfunction go(Two $t, Own $o): void {\n    $t->m();\n    $o->m();\n}\n"));

        Assert.Equal(
            [("php:Two.m", 6, CodeConfidences.Exact), ("php:go", 3, CodeConfidences.Candidates), ("php:go", 4, CodeConfidences.Candidates)],
            linked.Edges.Where(edge => edge.Kind == CodeEdgeKinds.Calls && edge.Line > 0).Select(edge => (edge.From, edge.Line, edge.Confidence)));
    }

    /// <summary>
    /// A type another file declares a method to return is read by the update of a change, as by a whole link: the call on what
    /// it gives follows it, the calling file unchanged.
    /// </summary>
    [Fact]
    public void AReturnedTypeEdited_MovesTheCallOnIt_ByTheUpdateAlone()
    {
        CodeGraphFile[] files = [File("src/classes.php", Classes), File("src/go.php", "<?php\nnamespace App;\nfunction go(Mailer $m) { $m->pick()->send(); }\n")];
        var changed = File("src/classes.php", Classes.Replace("pick(): Printer", "pick(): Mailer", StringComparison.Ordinal));
        var whole = CodeGraphLinker.Link(files, TreeRoots.Any);
        var moved = CodeGraphLinkerTests.Stood(CodeGraphLinker.RelinkChange(whole, [changed], [], TreeRoots.Any));

        Assert.Equal(["php:App.Mailer.pick", "php:App.Printer.send"], Of(whole));
        Assert.Equal(["php:App.Mailer.pick", "php:App.Mailer.send"], Of(moved));

        static IEnumerable<string> Of(CodeGraphLinked linked) => linked.Edges.Where(edge => edge is { From: "php:App.go", Kind: CodeEdgeKinds.Calls }).Select(edge => edge.To).OrderDescending(StringComparer.Ordinal).OrderBy(to => to.EndsWith("send", StringComparison.Ordinal));
    }

    /// <summary>Code of many variables, branches, loops and calls costs its length: blocks nested, a variable read and given again and again in one loop, a chain of calls, and a value given to many at once.</summary>
    [Theory]
    [InlineData("if (1) { $x = new A();", "$x->m(); }")]
    [InlineData("while (1) { $x->m(); $x = new A();", "}")]
    [InlineData("$f = fn () => ", "1;")]
    [InlineData("$x = ", "1;")]
    [InlineData("$x = f(", ")")]
    [InlineData("(", ")")]
    [InlineData("($x instanceof A && ", ")")]
    [InlineData("!(!$x instanceof A || ", ")")]
    [InlineData("$x instanceof A ? $x->m() : (", ")")]
    [InlineData("$x instanceof A && ", "1;")]
    [InlineData("assert($x instanceof A); $x->m(); ", "")]
    [InlineData("assert($x instanceof A && ", "1);")]
    [InlineData("if ($x instanceof A) { f($x); $x->m();", "}")]
    [InlineData("if (!$x instanceof A) ", "1;")]
    [InlineData("while (f($x)) { $x->m(); ", "}")]
    [InlineData("f($x, ", ")")]
    [InlineData("$f = function () { $this->m(); }; f($f); $g = $f; ", "f($g);")]
    [InlineData("f(function () { $this->m(); ", "});")]
    public void TheVariablesOfCode_AreReadInWorkLinearInIt(string open, string close)
        => LinearWork.Holds(many => () => Read("src/a.php", $"<?php function go(A $x) {{ {string.Concat(Enumerable.Repeat(open, many))} $x {string.Concat(Enumerable.Repeat(close, close == "1;" ? 1 : many))}; }}"), 500, $"{open} nested");

    /// <summary>Statements one after another are read, and linked, in work linear in them.</summary>
    [Fact]
    public void ManyStatementsOfOneVariable_AreReadInWorkLinearInThem()
        => LinearWork.Holds(many => () => Read("src/a.php", $"<?php function go(A $x) {{ foreach ($r as $s) {{ {string.Concat(Enumerable.Repeat("$x->m(); $y = $x; f($x, $y); if ($x instanceof B) { $x->b(); } elseif (!$x instanceof C) { continue; } else { $x->c(); } $x = $x->n(); if ($s) { $x = new A(); } ", many))} }} }}"), 500, "statements of one variable");

    /// <summary>
    /// Holds each call <paramref name="code"/> makes beside <see cref="Classes"/> to the targets the comment that ends its line names,
    /// each exact, and every other to none; and each line <paramref name="also"/> names to its targets, which only a line of its own could say.
    /// </summary>
    private static void Holds(string code, params (string Line, string Targets)[] also)
    {
        var text = $"<?php\nnamespace App;\n{code.ReplaceLineEndings("\n")}\n";
        var said = text.Split('\n').SelectMany((line, at) => (line.Split("// ") is [_, var beside] ? beside : Array.Find(also, one => line.Trim() == one.Line).Targets) is { } targets ? targets.Split(' ').Select(target => $"{at + 1} App.{target} exact") : []).Distinct();
        var made = Link(("src/classes.php", Classes), ("src/go.php", text)).Edges
            .Where(edge => edge.Kind == CodeEdgeKinds.Calls && !Array.Exists(["php:App.Mailer.", "php:App.Loud.", "php:App.Printer.", "php:App.printer", "php:App.Kind."], own => edge.From.StartsWith(own, StringComparison.Ordinal)))
            .Select(edge => $"{edge.Line} {edge.To[4..]} {edge.Confidence}");

        Assert.Equal(said.Order(StringComparer.Ordinal), made.Order(StringComparer.Ordinal));
    }

    private static FileExtract Read(string path, string text) => new PhpExtractor().Extract(new CodeFileInput(path, text));

    private static CodeGraphFile File(string path, string text) => new(path, "php", Read(path, text));

    private static CodeGraphLinked Link(params (string Path, string Text)[] files)
        => CodeGraphLinkerTests.Stood(CodeGraphLinker.Link([.. files.Select(file => File(file.Path, file.Text))], TreeRoots.Any));
}
