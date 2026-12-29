using DssHarness.Core.Codebase;

namespace DssHarness.Tests;

/// <summary>
/// A member that says nothing of where it stands, and is what it is by it: an enumerator with no value, an enum's case, a field of a class whose values are given by
/// place. One put before it, taken out or swapped with it changes it, or its type, though its own tokens are the same.
/// </summary>
public sealed class MembersByPlaceTests
{
    /// <summary>What changed is told, and no member that stands as it did.</summary>
    /// <param name="path">The file, by the language that reads it.</param>
    /// <param name="was">Its text before.</param>
    /// <param name="made">Its text now.</param>
    /// <param name="changed">The declarations changed, each by its name with what of it changed.</param>
    [Theory]
    [InlineData("a.ts", "export enum E { A, B }\n", "export enum E { A, X, B }\n", "E.B own, E.X")]
    [InlineData("a.ts", "export enum E { A, X, B }\n", "export enum E { A, B }\n", "E.B own, E.X")]
    [InlineData("a.ts", "export enum E { A, B }\n", "export enum E { B, A }\n", "E.A own, E.B own")]
    [InlineData("a.ts", "export const enum E { A = 1, B, C = 7, D }\n", "export const enum E { A = 2, B, C = 7, D }\n", "E.A, E.B own")]
    [InlineData("a.ts", "export enum E { A, B = 5, C }\n", "export enum E { A, X, B = 5, C }\n", "E.X")]
    [InlineData("a.ts", "export function f() {\n  return\n  1;\n}\nexport enum E { A, B }\nexport function g() {\n  return\n  1;\n}\n", "export function f() {\n  return\n  1;\n}\nexport enum E { A, X, B }\nexport function g() {\n  return\n  1;\n}\n", "E.B own, E.X")]
    [InlineData("a.ts", "export enum E { A = 'a', B = 'b' }\n", "export enum E { B = 'b', A = 'a' }\n", "")]
    [InlineData("a.ts", "export enum E { A, B }\n", "export enum E {\n  // First.\n  A,\n  B,\n}\n", "")]
    [InlineData("a.dart", "enum E { a, b }\n", "enum E { a, x, b }\n", "E.b own, E.values, E.x")]
    [InlineData("a.dart", "enum E { a, b }\n", "enum E { b, a }\n", "E.a own, E.b own, E.values")]
    [InlineData("a.dart", "enum E {\n  a(1), b(2);\n  final int at;\n  const E(this.at);\n}\n", "enum E {\n  b(2), a(1);\n  final int at;\n  const E(this.at);\n}\n", "E.a own, E.b own, E.values")]
    [InlineData("a.dart", "enum E { a, b }\n", "enum E {\n  // First.\n  a,\n  b,\n}\n", "")]
    [InlineData("a.php", "<?php\nenum E {\n    case A;\n    case B;\n}\n", "<?php\nenum E {\n    case B;\n    case A;\n}\n", "E.cases")]
    [InlineData("a.php", "<?php\nenum E: string {\n    case A = 'a';\n    case B = 'b';\n}\n", "<?php\nenum E: string {\n    case B = 'b';\n    case A = 'a';\n}\n", "E.cases")]
    [InlineData("a.php", "<?php\nenum E {\n    case A;\n    case B;\n}\n", "<?php\nenum E {\n    case A;\n    case X;\n    case B;\n}\n", "E.X, E.cases")]
    [InlineData("a.php", "<?php\nenum E {\n    case A;\n    case X;\n    case B;\n}\n", "<?php\nenum E {\n    case A;\n    case B;\n}\n", "E.X, E.cases")]
    [InlineData("a.php", "<?php\nenum E {\n    case A;\n    case B;\n}\n", "<?php\nenum E\n{\n    // First.\n    case A;\n    case B;\n}\n", "")]
    [InlineData("a.php", "<?php\nenum E {\n}\n", "<?php\nenum E {\n    case A;\n}\n", "E.A, E.cases")]
    [InlineData("a.php", "<?php\nenum E: string {\n    case A = 'a';\n}\n", "<?php\nenum E: string {\n    case A = 'a';\n    case X = 'x';\n}\n", "E.X, E.cases, E.from, E.tryFrom")]
    [InlineData("a.php", "<?php\nclass C {\n    const A = 1;\n    const B = 2;\n}\n", "<?php\nclass C {\n    const B = 2;\n    const A = 1;\n}\n", "")]
    [InlineData("a.py", "from dataclasses import dataclass\n\n\n@dataclass\nclass P:\n    x: int\n    y: int\n", "from dataclasses import dataclass\n\n\n@dataclass\nclass P:\n    y: int\n    x: int\n", "P making")]
    [InlineData("a.py", "import dataclasses as d\n\n\n@d.dataclass(frozen=True)\nclass P:\n    x: int = 1\n    y: int = 2\n", "import dataclasses as d\n\n\n@d.dataclass(frozen=True)\nclass P:\n    y: int = 2\n    x: int = 1\n", "P making")]
    [InlineData("a.py", "from typing import NamedTuple\n\n\nclass P(NamedTuple):\n    x: int\n    y: int\n", "from typing import NamedTuple\n\n\nclass P(NamedTuple):\n    y: int\n    x: int\n", "P making")]
    [InlineData("a.py", "from typing import ClassVar, NamedTuple\n\n\nclass P(NamedTuple):\n    x: int\n    y: ClassVar[int] = 1\n", "from typing import ClassVar, NamedTuple\n\n\nclass P(NamedTuple):\n    y: ClassVar[int] = 1\n    x: int\n", "")]
    [InlineData("a.py", "from enum import Enum, auto\n\n\nclass E(Enum):\n    RED = auto()\n    GREEN = auto()\n", "from enum import Enum, auto\n\n\nclass E(Enum):\n    GREEN = auto()\n    RED = auto()\n", "E")]
    [InlineData("a.py", "class E:\n    RED = 1\n    GREEN = 2\n", "class E:\n    GREEN = 2\n    RED = 1\n", "")]
    [InlineData("a.py", "class P:\n    x: int = 1\n    y: int = 2\n", "class P:\n    y: int = 2\n    x: int = 1\n", "")]
    [InlineData("a.py", "from mine import dataclass\n\n\n@dataclass\nclass P:\n    x: int\n    y: int\n", "from mine import dataclass\n\n\n@dataclass\nclass P:\n    # First.\n    x: int\n    y: int\n", "")]
    public void AMemberThatIsWhatItIsByItsPlace_IsTold(string path, string was, string made, string changed)
    {
        var before = AffectedTree.Of((path, was));

        Assert.Equal(changed, Said(before.With((path, made)).ChangesSince(before)));
    }

    /// <summary>The test that uses the place is chosen, where nothing it names was written otherwise.</summary>
    /// <param name="path">The file of the type.</param>
    /// <param name="was">Its text before.</param>
    /// <param name="made">Its text now.</param>
    /// <param name="test">The test's file.</param>
    /// <param name="code">The test's text.</param>
    /// <param name="chosen">What of the tests is chosen, by the last of each name.</param>
    [Theory]
    [InlineData(
        "src/color.ts", "export enum Color { Red, Green }\n", "export enum Color { Red, Blue, Green }\n",
        "tests/color.test.ts", "import { test, expect } from 'vitest';\nimport { Color } from '../src/color';\ntest('green', () => { expect(Color.Green).toBe(1); });\ntest('red', () => { expect(Color.Red).toBe(0); });\n", "green")]
    [InlineData(
        "src/Suit.php", "<?php\nenum Suit {\n    case Hearts;\n    case Spades;\n}\n", "<?php\nenum Suit {\n    case Spades;\n    case Hearts;\n}\n",
        "tests/SuitTest.php", "<?php\nuse PHPUnit\\Framework\\TestCase;\nclass SuitTest extends TestCase {\n    public function testAll(): void { $this->assertCount(2, Suit::cases()); }\n    public function testNone(): void { $this->assertTrue(true); }\n}\n", "testAll")]
    [InlineData(
        "point.py", "from dataclasses import dataclass\n\n\n@dataclass\nclass Point:\n    x: int\n    y: int\n", "from dataclasses import dataclass\n\n\n@dataclass\nclass Point:\n    y: int\n    x: int\n",
        "test_point.py", "from point import Point\n\n\ndef test_first():\n    assert Point(1, 2).x == 1\n\n\ndef test_none():\n    assert True\n", "test_first")]
    [InlineData(
        "point.py", "from typing import NamedTuple\n\n\nclass Point(NamedTuple):\n    x: int\n    y: int\n", "from typing import NamedTuple\n\n\nclass Point(NamedTuple):\n    z: int\n    x: int\n    y: int\n",
        "test_point.py", "from point import Point\n\n\ndef test_first():\n    assert Point(1, 2, 3)[1] == 2\n\n\ndef test_none():\n    assert True\n", "test_first")]
    [InlineData(
        "color.py", "from enum import Enum, auto\n\n\nclass Color(Enum):\n    RED = auto()\n    GREEN = auto()\n", "from enum import Enum, auto\n\n\nclass Color(Enum):\n    GREEN = auto()\n    RED = auto()\n",
        "test_color.py", "from color import Color\n\n\ndef test_red():\n    assert Color.RED.value == 1\n\n\ndef test_none():\n    assert True\n", "test_red")]
    [InlineData(
        "src/Suit.php", "<?php\nenum Suit {\n    case Hearts;\n    case Spades;\n}\n", "<?php\nenum Suit {\n    case Hearts;\n    case Spades;\n    case Clubs;\n}\n",
        "tests/SuitTest.php", "<?php\nuse PHPUnit\\Framework\\TestCase;\nclass SuitTest extends TestCase {\n    public function testAll(): void { $this->assertCount(2, Suit::cases()); }\n    public function testHearts(): void { $this->assertNotNull(Suit::Hearts); }\n}\n", "testAll")]
    public void WhatUsesThePlace_IsTested(string path, string was, string made, string test, string code, string chosen)
    {
        var before = AffectedTree.Of((path, was), (test, code), ("composer.json", "{ \"name\": \"acme/shop\" }\n"), ("phpunit.xml", "<phpunit>\n</phpunit>\n"));
        var after = before.With((path, made));
        var tests = after.AffectedSince(before, [.. after.ChangesSince(before)]).Tests;

        Assert.Equal([chosen], tests.Select(one => one.Qualified.Trim('\'').Split('.', '\'')[^1]));
    }

    /// <summary>
    /// A static value of C#'s is what the calls before it left where its own call finds it: one of the same source put in before it, taken out or written otherwise changes it. One
    /// put after it does not, nor one of a source that keeps nothing, or that only gives what it is given. What an instance keeps counts where one static value holds it for both.
    /// </summary>
    /// <param name="was">The members before.</param>
    /// <param name="made">The members now.</param>
    /// <param name="changed">What is changed.</param>
    /// <param name="tests">The tests that then run.</param>
    [Theory]
    [InlineData("public static int A = Next(); public static int C = Next();", "public static int A = Next(); public static int B = Next(); public static int C = Next();", "B own, C own", "Cs")]
    [InlineData("public static int C = Next();", "public static int B = Next(); public static int C = Next();", "B own, C own", "Cs")]
    [InlineData("public static int A = Next(); public static int C = Next();", "public static int C = Next();", "A own, C own", "Cs")]
    [InlineData("public static int A = Next(); public static int C = Next();", "public static int A = 1; public static int C = Next();", "A own, C own", "Cs")]
    [InlineData("public static int A = Next(); public static int C = Through();", "public static int A = Next(); public static int B = Through(); public static int C = Through();", "B own, C own", "Cs")]
    [InlineData("public static int C = Next();", "public static int C = Next(); public static int B = Next();", "B own", "")]
    [InlineData("public static int A = Twice(1); public static int C = Twice(2);", "public static int A = Twice(1); public static int B = Twice(3); public static int C = Twice(2);", "B own", "")]
    [InlineData("public static int A = Next(); public static int C = 7;", "public static int C = 7;", "A own", "")]
    [InlineData("public static int A = Ids.Take(); public static int C = Ids.Take();", "public static int A = Ids.Take(); public static int B = Ids.Take(); public static int C = Ids.Take();", "B own, C own", "Cs")]
    [InlineData("public static int A = Ids.Take(); public static int C = Others.Take();", "public static int A = Ids.Take(); public static int B = Ids.Take(); public static int C = Others.Take();", "B own", "")]
    [InlineData("public static int A = Ids.Same(); public static int C = Ids.Same();", "public static int A = Ids.Same(); public static int B = Ids.Same(); public static int C = Ids.Same();", "B own", "")]
    public void AStaticValue_IsWhatTheCallsBeforeItLeft(string was, string made, string changed, string tests)
    {
        const string Path = "src/S.cs";
        static string Code(string members) => $"public sealed class Counter {{ private int _at; private readonly int _same = 4; public int Take() => ++_at; public int Same() => _same; }}\npublic static class S {{ private static int _last; private static readonly Counter Ids = new(); private static readonly Counter Others = new(); {members} public static int Next() => ++_last; public static int Through() => Next(); public static int Twice(int of) => of * 2; }}\n";
        var before = AffectedTree.Bound((Path, Code(was)), ("tests/CTests.cs", "public class CTests\n{\n    [Fact] public void Cs() => Assert.Equal(2, S.C);\n    [Fact] public void Twices() => Assert.Equal(4, S.Twice(2));\n}\n"));
        var after = before.BoundWith((Path, Code(made)));
        var changes = after.ChangesSince(before);

        Assert.Equal(changed, string.Join(", ", changes.Select(change => $"{change.Id![(change.Id!.LastIndexOf('.') + 1)..]} {change.Part}").Order(StringComparer.Ordinal)));
        Assert.Equal(tests, string.Join(' ', after.AffectedSince(before, [.. changes]).Tests.Select(test => test.Qualified["CTests.".Length..])));
    }

    private static string Said(IReadOnlyList<GraphAffecting> changes)
        => string.Join(", ", changes.Select(change => (change.Id is { } id ? Name(id) : "(file)") + (change.Part is { } part ? $" {part}" : string.Empty)).Order(StringComparer.Ordinal));

    /// <summary>An id's name from its type on, past the file or the module it is in.</summary>
    private static string Name(string id) => string.Join('.', id.Split('.', ':').SkipWhile(name => name is not ("C" or "E" or "P")));
}
