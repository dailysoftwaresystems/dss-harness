using DssHarness.Core.Codebase;

namespace DssHarness.Tests;

/// <summary>
/// What runs where a group's body gives a variable of its file another value as the file is loaded (<see cref="CodebaseAffectedLoaded"/>):
/// each test that reads the variable, and no other; and nothing by what a hook or a test gives one.
/// </summary>
public sealed class LoadedAffectedTests
{
    private const string Head = "import { test, expect } from '@playwright/test';\n\nlet mode = 'a';\nlet count = 0;\nfunction set() { mode = 'b'; }\nfunction through() { set(); }\n";
    private const string Rest = "test('reads', () => { expect(mode).toBe('a'); });\ntest('gives', () => { mode = 'c'; });\ntest('counts', () => { expect(count).toBe(0); });\ntest('reads none', () => {});\n";

    /// <summary>What a file of Playwright's runs, changed from <paramref name="was"/> to <paramref name="now"/> above the tests that read.</summary>
    /// <param name="was">The group before; empty for none.</param>
    /// <param name="now">The group after; empty for none.</param>
    /// <param name="runs">The names of the tests chosen.</param>
    [Theory]
    [InlineData("test.describe('g', () => { mode = 'b'; test('one', () => {}); });", "", "'reads'")]
    [InlineData("", "test.describe('g', () => { mode = 'b'; test('one', () => {}); });", "'one', 'reads'")]
    [InlineData("test.describe('g', () => { mode = 'b'; test('one', () => {}); });", "test.describe('g', () => { test('one', () => {}); });", "'one', 'reads'")]
    [InlineData("test.describe('g', () => { mode = 'b'; test('one', () => {}); });", "test.describe('g', () => { mode = 'd'; test('one', () => {}); });", "'one', 'reads'")]
    [InlineData("test.describe('g', () => { set(); test('one', () => {}); });", "", "'reads'")]
    [InlineData("test.describe('g', () => { through(); test('one', () => {}); });", "", "'reads'")]
    [InlineData("test.describe('g', () => { count++; test('one', () => {}); });", "", "'counts'")]
    [InlineData("test.describe('g', () => { count += 2; test('one', () => {}); });", "", "'counts'")]
    [InlineData("test.describe('g', () => { ++count; test('one', () => {}); });", "", "'counts'")]
    [InlineData("test.describe('g', () => { count >>>= 2; test('one', () => {}); });", "", "'counts'")]
    [InlineData("test.describe('g', () => { count ??= 2; test('one', () => {}); });", "", "'counts'")]
    [InlineData("test.describe('g', () => { if (count <= 2 || count >= 3) { String(1 + +count); } test('one', () => {}); });", "", "'reads'")]
    [InlineData("test.describe('g', () => { mode.at = 'b'; test('one', () => {}); });", "", "'reads'")]
    [InlineData("test.describe('g', () => { mode = 'b'\n  test('one', () => {})\n});", "test.describe('g', () => { mode = 'b'\n  test('one', () => { String(1) })\n});", "'one'")]
    [InlineData("test.describe('g', () => { mode = 'b'; test('one', () => {}); });", "test.describe('g', () => { mode = 'b'; test('one', () => { String(1); }); });", "'one'")]
    [InlineData("test.describe('g', () => { mode = 'b'; test.beforeAll(() => {}); test('one', () => {}); });", "test.describe('g', () => { mode = 'b'; test.beforeAll(() => { String(1); }); test('one', () => {}); });", "'one'")]
    [InlineData("test.describe('g', () => { test.beforeAll(() => { mode = 'b'; }); test('one', () => {}); });", "", "'reads'")]
    [InlineData("test('writes', () => { mode = 'b'; });", "", "")]
    [InlineData("test.describe('g', () => { let mode = 'x'; mode = 'b'; test('one', () => {}); });", "", "'reads'")]
    [InlineData("test.describe('g', () => { if (mode === 'b') { String(1); } test('one', () => {}); });", "", "'reads'")]
    public void WhatAGroupGivesAVariableAtLoad_RunsWhatReadsIt_AndNothingElse(string was, string now, string runs)
    {
        var before = AffectedTree.Of(("e2e/a.spec.ts", $"{Head}{was}\n{Rest}"));
        var after = before.With(("e2e/a.spec.ts", $"{Head}{now}\n{Rest}"));

        Assert.Equal(
            runs.Split(", ", StringSplitOptions.RemoveEmptyEntries).Order(StringComparer.Ordinal),
            after.AffectedSince(before, [.. after.ChangesSince(before)]).Tests.Select(test => $"'{test.Listed.Name}'").Order(StringComparer.Ordinal));
    }

    /// <summary>In Python a class's body runs as its module is loaded, and what it gives a variable of the module every test that reads it meets.</summary>
    /// <param name="was">What stands above the tests before.</param>
    /// <param name="now">What stands there after.</param>
    /// <param name="runs">The names of the tests chosen.</param>
    [Theory]
    [InlineData("class TestG:\n    mode['at'] = 'b'\n\n    def test_one(self):\n        assert True", "", "test_reads, test_gives")]
    [InlineData("class TestG:\n    mode['at'] = 'b'\n\n    def test_one(self):\n        assert True", "class TestG:\n    mode['at'] = 'd'\n\n    def test_one(self):\n        assert True", "test_one, test_reads, test_gives")]
    [InlineData("class TestG:\n    set_mode()\n\n    def test_one(self):\n        assert True", "", "test_reads, test_gives")]
    [InlineData("class TestG:\n    set_count()\n\n    def test_one(self):\n        assert True", "", "test_counts")]
    [InlineData("class TestG:\n    mode['at'] = 'b'\n\n    def test_one(self):\n        assert True", "class TestG:\n    mode['at'] = 'b'\n\n    def test_one(self):\n        assert 1", "test_one")]
    [InlineData("class TestG:\n    def test_one(self):\n        mode['at'] = 'b'", "", "test_reads")]
    [InlineData("class TestG:\n    mode = {}\n    mode['at'] = 'b'\n\n    def test_one(self):\n        assert True", "", "test_reads")]
    [InlineData("class TestG:\n    kept = dict(mode=1)\n\n    def test_one(self):\n        assert True", "", "test_reads")]
    public void WhatAPythonClassGivesAVariableAtLoad_RunsWhatReadsIt_AndNothingElse(string was, string now, string runs)
    {
        const string Above = "mode = {'at': 'a'}\ncount = 0\n\n\ndef set_mode():\n    mode['at'] = 'b'\n\n\ndef set_count():\n    global count\n    count = 1\n\n\n";
        const string Below = "\n\n\ndef test_reads():\n    assert mode['at'] == 'a'\n\n\ndef test_counts():\n    assert count == 0\n\n\ndef test_gives():\n    mode['at'] = 'c'\n\n\ndef test_none():\n    assert True\n";

        Assert.Equal(Names(runs), Chosen("tests/test_a.py", Above + was + Below, Above + now + Below));
    }

    /// <summary>Pest runs a <c>describe</c>'s body as the file is loaded, as measured with 5.3.7: what it gives a static property every test that reads it meets.</summary>
    /// <param name="was">The group before.</param>
    /// <param name="now">The group after.</param>
    /// <param name="runs">The names of the tests chosen.</param>
    [Theory]
    [InlineData("describe('g', function () {\n  Mode::$at = 'b';\n  it('one', function () {});\n});", "", "it reads")]
    [InlineData("describe('g', function () {\n  Mode::$at = 'b';\n  it('one', function () {});\n});", "describe('g', function () {\n  Mode::$at = 'd';\n  it('one', function () {});\n});", "it one, it reads")]
    [InlineData("describe('g', function () {\n  set_mode();\n  it('one', function () {});\n});", "", "it reads")]
    [InlineData("describe('g', function () {\n  Mode::$count++;\n  it('one', function () {});\n});", "", "it counts")]
    [InlineData("describe('g', function () {\n  beforeEach(function () { Mode::$at = 'b'; });\n  it('one', function () {});\n});", "", "it reads")]
    [InlineData("describe('g', function () {\n  it('one', function () { Mode::$at = 'b'; });\n});", "", "it reads")]
    [InlineData("describe('g', function () {\n  Other::$at = 'b';\n  it('one', function () {});\n});", "", "it reads")]
    public void WhatADescribeOfPestsGivesAStaticAtLoad_RunsWhatReadsIt_AndNothingElse(string was, string now, string runs)
    {
        const string Above = "<?php\n\nclass Mode { public static string $at = 'a'; public static int $count = 0; }\nclass Other { public static string $at = 'a'; }\nfunction set_mode() { Mode::$at = 'b'; }\n\n";
        const string Below = "\n\nit('reads', function () { expect(Mode::$at)->toBe('a'); });\nit('counts', function () { expect(Mode::$count)->toBe(0); });\nit('reads none', function () { expect(true)->toBeTrue(); });\n";

        Assert.Equal(Names(runs), Chosen("tests/ATest.php", Above + was + Below, Above + now + Below));
    }

    /// <summary>A group's body of Dart's runs as <c>main</c> does, before any test: what it gives a variable of the library every test that reads it meets.</summary>
    /// <param name="was">The group before.</param>
    /// <param name="now">The group after.</param>
    /// <param name="runs">The names of the tests chosen.</param>
    [Theory]
    [InlineData("group('g', () {\n    mode = 'b';\n    test('one', () {});\n  });", "", "reads")]
    [InlineData("group('g', () {\n    setMode();\n    test('one', () {});\n  });", "", "reads")]
    [InlineData("group('g', () {\n    count += 1;\n    test('one', () {});\n  });", "", "counts")]
    [InlineData("group('g', () {\n    setUp(() { mode = 'b'; });\n    test('one', () {});\n  });", "", "reads")]
    [InlineData("group('g', () {\n    test('one', () { mode = 'b'; });\n  });", "", "reads")]
    [InlineData("group('g', () {\n    if (mode == 'b') { print(1); }\n    test('one', () {});\n  });", "", "reads")]
    public void WhatAGroupOfDartsGivesAVariableAtLoad_RunsWhatReadsIt_AndNothingElse(string was, string now, string runs)
    {
        const string Above = "import 'package:test/test.dart';\n\nString mode = 'a';\nint count = 0;\nvoid setMode() { mode = 'b'; }\n\nvoid main() {\n  ";
        const string Below = "\n  test('reads', () { expect(mode, 'a'); });\n  test('counts', () { expect(count, 0); });\n  test('reads none', () {});\n}\n";

        Assert.Equal(Names(runs), Chosen("test/a_test.dart", Above + was + Below, Above + now + Below));
    }

    /// <summary>
    /// What a value given at load is made of moves it: what its statement names, wherever that is declared, the conditions and the
    /// loops around it, what the names it reads were given in the same group, and what a function that gives it is called with; and
    /// a call made on the variable, or handed it, gives it one. What stands beside it moves none.
    /// </summary>
    /// <param name="group">The groups of the file.</param>
    /// <param name="from">What changes, in either file.</param>
    /// <param name="to">What it changes to.</param>
    /// <param name="runs">The names of the tests chosen: each that names the variable where what it is made of is declared otherwise, as with any declaration.</param>
    [Theory]
    [InlineData("test.describe('g', () => { mode = make(); test('one', () => {}); });", "return 'b'", "return 'c'", "one, reads, gives")]
    [InlineData("test.describe('g', () => { mode = far(); test('one', () => {}); });", "'far'", "'further'", "one, reads, gives")]
    [InlineData("test.describe('g', () => { state.at = make(); test('one', () => {}); });", "return 'b'", "return 'c'", "one, reads state")]
    [InlineData("test.describe('g', () => { cases[0] = make(); test('one', () => {}); });", "return 'b'", "return 'c'", "one, lists")]
    [InlineData("test.describe('g', () => { mode ??= make(); test('one', () => {}); });", "return 'b'", "return 'c'", "one, reads, gives")]
    [InlineData("test.describe('g', () => { [mode, count] = make(); test('one', () => {}); });", "return 'b'", "return 'c'", "one, reads, gives, counts")]
    [InlineData("test.describe('g', () => { ({ at: mode } = make()); test('one', () => {}); });", "return 'b'", "return 'c'", "one, reads, gives")]
    [InlineData("test.describe('g', () => { if (on) { mode = 'b'; } test('one', () => {}); });", "on = true", "on = false", "one, reads, gives")]
    [InlineData("test.describe('g', () => { if (on) mode = 'b'; test('one', () => {}); });", "on = true", "on = false", "one, reads, gives")]
    [InlineData("test.describe('g', () => { if (!on) { return; } mode = 'b'; test('one', () => {}); });", "on = true", "on = false", "one, reads, gives")]
    [InlineData("test.describe('g', () => { for (const at of make()) { mode = at; } test('one', () => {}); });", "return 'b'", "return 'c'", "one, reads, gives")]
    [InlineData("test.describe('g', () => { const held = make(); const more = held; mode = more; test('one', () => {}); });", "return 'b'", "return 'c'", "one, reads, gives")]
    [InlineData("test.describe('g', () => { give(make()); test('one', () => {}); });", "return 'b'", "return 'c'", "one, reads, gives")]
    [InlineData("test.describe('g', () => { beforeEach(() => { mode = make(); }); test('one', () => {}); });", "return 'b'", "return 'c'", "one")]
    [InlineData("test.describe('g', () => { mode = 'b'; make(); test('one', () => {}); });", "return 'b'", "return 'c'", "one")]
    [InlineData("test.describe('g', () => { const held = 'b'; mode = held; test('one', () => {}); });", "held = 'b'", "held = 'd'", "one, reads")]
    [InlineData("test.describe('g', () => { if (1 > 0) { mode = 'b'; } test('one', () => {}); });", "1 > 0", "1 > 2", "one, reads")]
    [InlineData("test.describe('g', () => { if (1 > 0) { count = 2; } else { mode = 'b'; } test('one', () => {}); });", "1 > 0", "1 > 2", "one, reads, counts")]
    [InlineData("test.describe('g', () => { give('b'); test('one', () => {}); });", "give('b')", "give('d')", "one, reads")]
    [InlineData("test.describe('g', () => { cases.push('x'); test('one', () => {}); });", "push('x')", "push('y')", "one, lists")]
    [InlineData("test.describe('g', () => { Object.assign(state, { at: 'x' }); test('one', () => {}); });", "at: 'x'", "at: 'y'", "one, reads state")]
    [InlineData("test.describe('g', () => { [mode, count] = ['b', 2]; test('one', () => {}); });", "['b', 2]", "['b', 3]", "one, reads, counts")]
    [InlineData("test.describe('g', () => { for (const at of ['b']) { mode = at; } test('one', () => {}); });", "of ['b']", "of ['d']", "one, reads")]
    [InlineData("test.describe('g', () => { ['b'].forEach((at) => { mode = at; }); test('one', () => {}); });", "['b']", "['d']", "one, reads")]
    [InlineData("test.describe.each([['b']])('%s', (at) => { mode = at; test('one', () => {}); });", "[['b']]", "[['d']]", "one, reads")]
    [InlineData("test.describe('g', () => { const label = 'x'; mode = 'b'; test('one', () => {}); });", "label = 'x'", "label = 'y'", "one")]
    [InlineData("test.describe('g', () => { mode = 'b'; cases.map(at => at); test('one', () => {}); });", "at => at)", "at => 1)", "one, lists")]
    [InlineData("test.describe('g', () => { const held = 'b'; mode = held; test('one', () => {}); });\ntest.describe('h', () => { const held = 'b'; test('two', () => { String(held); }); });", "'h', () => { const held = 'b'", "'h', () => { const held = 'd'", "two")]
    [InlineData("test.describe('g', () => { mode = 'b'; test('one', () => {}); });", "describe('g'", "describe('other'", "one")]
    [InlineData("test.describe('g', () => { const held = 'b'; mode = `x-${held}`; test('one', () => {}); });", "held = 'b'", "held = 'd'", "one, reads")]
    [InlineData("test.describe('g', () => { const held = 'b'; mode = `x-${on ? `y-${held}` : ''}`; test('one', () => {}); });", "held = 'b'", "held = 'd'", "one, reads")]
    [InlineData("test.describe('g', () => { function own() { return 'b2'; } mode = own(); test('one', () => {}); });", "'b2'", "'d'", "one, reads")]
    [InlineData("test.describe('g', () => { const own = () => 'b2'; mode = own(); test('one', () => {}); });", "'b2'", "'d'", "one, reads")]
    [InlineData("test.describe('g', () => { const held: string = 'b'; mode = held; test('one', () => {}); });", "held: string = 'b'", "held: string = 'd'", "one, reads")]
    [InlineData("test.describe('g', () => { let held = 'b'; if (on) { held = held + 'x'; mode = held; } test('one', () => {}); });", "held = 'b'", "held = 'd'", "one, reads")]
    [InlineData("test.describe('g', () => { let held = 'b'; if (on) held = 'x'; mode = held; test('one', () => {}); });", "held = 'b'", "held = 'd'", "one, reads")]
    [InlineData("test.describe('g', () => { let held = 'b'; for (const at of cases) { mode = held; held = 'x'; } test('one', () => {}); });", "held = 'b'", "held = 'd'", "one, reads")]
    [InlineData("test.describe('g', () => { let held = 1; ++held; mode = held; test('one', () => {}); });", "held = 1", "held = 2", "one, reads")]
    [InlineData("test.describe('g', () => { cases.push({ name: 'x' }); test('one', () => {}); });", "'x'", "'y'", "one, lists")]
    [InlineData("test.describe('g', () => { if (on) cases.push('x'); test('one', () => {}); });", "'x'", "'y'", "one, lists")]
    [InlineData("test.describe('g', () => { for (const at of cases) { mode = at; if (1 > 0) break; } test('one', () => {}); });", "1 > 0", "1 > 2", "one, reads, lists")]
    [InlineData("test.describe('g', () => { for (const at of cases) { if (1 > 0) break; } mode = 'b'; test('one', () => {}); });", "1 > 0", "1 > 2", "one")]
    [InlineData("test.describe('g', () => { const held = 'z'; mode = 'b'; cases.map((held) => held); test('one', () => {}); });", "held = 'z'", "held = 'y'", "one, lists")]
    [InlineData("test.describe('g', () => { switch (1) { case 1: mode = 'b'; } test('one', () => {}); });", "mode = 'b'; }", "mode = 'd'; }", "one, reads")]
    [InlineData("function later() { mode = make(); }\ntest.describe('g', () => {  test('one', () => { later(); }); });", "return 'b'", "return 'c'", "one")]
    [InlineData("test.describe('g', () => { const match = 'b2'; mode = match; test('one', () => {}); });", "'b2'", "'d'", "one, reads")]
    [InlineData("test.describe('g', () => { let late = 'x'; late = 'b2'; mode = late; test('one', () => {}); });", "'b2'", "'d'", "one, reads")]
    [InlineData("test.describe('g', () => { const { match } = { match: 'b2' }; mode = match; test('one', () => {}); });", "'b2'", "'d'", "one, reads")]
    [InlineData("test.describe('g', () => { new String('b2'); mode = new String('x'); test('one', () => {}); });", "'b2'", "'d'", "one")]
    [InlineData("test.describe('g', () => { function own() { return 'b2'; } mode = 'b'; test('one', () => {}); });", "'b2'", "'d'", "one")]
    [InlineData("test.describe('outer', () => { const held = { kind: 'b2' }; test.describe('g', () => { held.at = 'x'; mode = held.kind; test('one', () => {}); }); });", "'b2'", "'d'", "one, reads")]
    [InlineData("test.describe('outer', () => { const held = ['b2', 'c']; test.describe('g', () => { held[1] = 'x'; mode = held[0]; test('one', () => {}); }); });", "'b2'", "'d'", "one, reads")]
    [InlineData("test.describe('outer', () => { let held = 'b2'; test.describe('g', () => { let held = 'x'; mode = held; test('one', () => {}); }); });", "'b2'", "'d'", "one")]
    [InlineData("test.describe('g', () => { (state as any).at = 'x'; test('one', () => {}); });", "'x'", "'y'", "one, reads state")]
    [InlineData("test.describe('g', () => { [state.at, count] = ['x', 1]; test('one', () => {}); });", "'x'", "'y'", "one, reads state, counts")]
    [InlineData("test.describe('g', () => { cases.at(0).kind = 'b2'; test('one', () => {}); });", "'b2'", "'d'", "one, lists")]
    [InlineData("test.describe('g', () => { Object(state).kind = 'b2'; test('one', () => {}); });", "'b2'", "'d'", "one, reads state")]
    [InlineData("test.describe('g', () => { (state.inner as any).kind = 'b2'; test('one', () => {}); });", "'b2'", "'d'", "one, reads state")]
    [InlineData("test.describe('g', () => { (cases[0] as Item).kind = 'b2'; test('one', () => {}); });", "'b2'", "'d'", "one, lists")]
    [InlineData("test.describe('g', () => { (<any>state).kind = 'b2'; test('one', () => {}); });", "'b2'", "'d'", "one, reads state")]
    [InlineData("test.describe('g', () => { (<{ a: string; b: string }>state).kind = 'b2'; test('one', () => {}); });", "'b2'", "'d'", "one, reads state")]
    [InlineData("test.describe('g', () => { delete state[`b2`]; test('one', () => {}); });", "`b2`", "`d`", "one, reads state")]
    [InlineData("test.describe('g', () => { const held = state; held.at = 'b2'; test('one', () => {}); });", "'b2'", "'d'", "one, reads state")]
    [InlineData("test.describe('g', () => { const { inner } = state; inner.at = 'b2'; test('one', () => {}); });", "'b2'", "'d'", "one, reads state")]
    [InlineData("test.describe('g', () => { for (const at of cases) { at.kind = 'b2'; } test('one', () => {}); });", "'b2'", "'d'", "one, lists")]
    [InlineData("test.describe('g', () => { [1].map(() => { mode = 'b2'; }); test('one', () => {}); });", "'b2'", "'d'", "one, reads")]
    [InlineData("test.describe('g', () => { const own = () => { mode = 'b2'; }; own(); test('one', () => {}); });", "'b2'", "'d'", "one, reads")]
    [InlineData("test.describe('g', () => { function own(at) { mode = at; } own('b2'); test('one', () => {}); });", "'b2'", "'d'", "one, reads")]
    [InlineData("test.describe('g', () => { [1].forEach(set2); test('one', () => {}); });\nfunction set2() { mode = 'b2'; }", "'b2'", "'d'", "one, reads")]
    [InlineData("test.describe('g', () => { cases.map(() => set2()); test('one', () => {}); });\nfunction set2() { mode = 'b2'; }", "'b2'", "'d'", "one, reads, gives, lists")]
    [InlineData("test.describe('g', () => { Kept.at = 'b2'; test('one', () => {}); });\nclass Kept { static at = 'a'; }\ntest('kept', () => { expect(Kept.at).toBe('a'); });", "'b2'", "'d'", "one, kept")]
    [InlineData("test.describe('g', () => { Kept.put('b2'); test('one', () => {}); });\nclass Kept { static at = 'a'; static put(to) { Kept.at = to; } }\ntest('kept', () => { expect(Kept.at).toBe('a'); });", "'b2'", "'d'", "one, kept")]
    [InlineData("test.describe('g', () => { String(`${cases.push('b2')}`); test('one', () => {}); });", "'b2'", "'d'", "one, lists")]
    [InlineData("test.describe('g', () => { if (cases.push('b2')) { } test('one', () => {}); });", "'b2'", "'d'", "one, lists")]
    [InlineData("test.describe('g', () => { on ? mode = 'b2' : 0; test('one', () => {}); });", "'b2'", "'d'", "one, reads")]
    [InlineData("test.describe('g', () => { on && (mode = 'b2'); test('one', () => {}); });", "'b2'", "'d'", "one, reads")]
    [InlineData("test.describe('g', () => { cases.forEach((at) => { test(`t ${at}`, () => { String('b2'); }); }); test('one', () => {}); });", "'b2'", "'d'", "one, typescript:e2e/a.spec.ts.'g'.`t ${at}`")]
    [InlineData("test.describe('g', () => { const held = mode + 'b2'; String(held); test('one', () => {}); });", "'b2'", "'d'", "one")]
    [InlineData("test.describe('g', () => { if (mode === 'b2') { count = 1; } test('one', () => {}); });", "'b2'", "'d'", "one, counts")]
    [InlineData("test.describe('g', () => { beforeEach(() => { state.at = 'b2'; }); test('one', () => {}); });", "'b2'", "'d'", "one")]
    [InlineData("test.describe('g', () => { state << 'b2'; test('one', () => {}); });", "'b2'", "'d'", "one, reads state")]
    [InlineData("test.describe('g', () => { while (count < 3 && mode > 'b2') { count = 1; } test('one', () => {}); });", "'b2'", "'d'", "one, counts")]
    [InlineData("test.describe('g', () => { if (on) [mode, count] = ['b2', 1]; test('one', () => {}); });", "'b2'", "'d'", "one, reads, counts")]
    [InlineData("test.describe('g', () => { let held; held = on ? state : 0; held.at = 'b2'; test('one', () => {}); });", "'b2'", "'d'", "one, reads state")]
    [InlineData("test.describe('g', () => { Kept.put('b2'); test('one', () => {}); });\nclass Kept { static at = 'a'; static put(to) { this.at = to; } static read() { return this.at; } }\nclass More extends Kept { constructor(to) { super(); mode = to; } own(to) { mode = to; } }\ntest('kept', () => { expect(Kept.read()).toBe('a'); });", "'b2'", "'d'", "one, kept")]
    [InlineData("test.describe('g', () => { More.at = 'b2'; test('one', () => {}); });\nclass Kept { static at = 'a'; static put(to) { this.at = to; } static read() { return this.at; } }\nclass More extends Kept { constructor(to) { super(); mode = to; } own(to) { mode = to; } }\ntest('kept', () => { expect(Kept.read()).toBe('a'); });", "'b2'", "'d'", "one, kept")]
    [InlineData("test.describe('g', () => { new More('b2'); test('one', () => {}); });\nclass Kept { static at = 'a'; static put(to) { this.at = to; } static read() { return this.at; } }\nclass More extends Kept { constructor(to) { super(); mode = to; } own(to) { mode = to; } }\ntest('kept', () => { expect(Kept.read()).toBe('a'); });", "'b2'", "'d'", "one, reads")]
    [InlineData("test.describe('g', () => { more.own('b2'); test('one', () => {}); });\nclass Kept { static at = 'a'; static put(to) { this.at = to; } static read() { return this.at; } }\nclass More extends Kept { constructor(to) { super(); mode = to; } own(to) { mode = to; } }\ntest('kept', () => { expect(Kept.read()).toBe('a'); });\nconst more = new More('a');", "'b2'", "'d'", "one, reads")]
    [InlineData("test.describe('g', () => { helper.set('b2'); test('one', () => {}); });\nconst helper = { set(to) { mode = to; } };", "'b2'", "'d'", "one, reads")]
    [InlineData("test.describe('g', () => { set2('b2'); test('one', () => {}); });\nconst set2 = (to) => { mode = to; };", "'b2'", "'d'", "one, reads")]
    [InlineData("test.describe('g', () => {\n  const kind = on ? 'a' : 'c'\n  cases.push('b2')\n  mode = 'x'\n  test('one', () => {})\n})", "'b2'", "'d'", "one, lists")]
    [InlineData("test.describe('g', () => {\n  const kind = on ? 'a' : 'c'\n  cases.push('b')\n  mode = 'x2'\n  test('one', () => {})\n})", "'x2'", "'d'", "one, reads")]
    [InlineData("test.describe('g', () => {\n  let held: string\n  cases.push('b2')\n  mode = 'x'\n  test('one', () => {})\n})", "'b2'", "'d'", "one, lists")]
    [InlineData("test.describe('g', () => {\n  let held = on ? 0 : mode = 'b2'\n  test('one', () => {})\n})", "'b2'", "'d'", "one, reads")]
    [InlineData("test.describe('g', () => {\n  if (far(cases.push('b2'))) { String(1) }\n  cases.push('x')\n  test('one', () => {})\n})", "'b2'", "'d'", "one, lists")]
    [InlineData("test.describe('g', () => { let held; if (held = state) { held.at = 'b2'; } test('one', () => {}); });", "'b2'", "'d'", "one, reads state")]
    [InlineData("test.describe('g', () => { let held; if (on && (held = state)) { held.at = 'b2'; } test('one', () => {}); });", "'b2'", "'d'", "one, reads state")]
    [InlineData("test.describe('g', () => { let held; while ((held = on ? state : null)) { held.at = 'b2'; } test('one', () => {}); });", "'b2'", "'d'", "one, reads state")]
    [InlineData("test.describe('g', () => { if (on && mode) { String('b2'); } test('one', () => {}); });", "'b2'", "'d'", "one")]
    [InlineData("test.describe('g', () => { if ('x' in state) { String('b2'); } test('one', () => {}); });", "'b2'", "'d'", "one")]
    [InlineData("test.describe('g', () => { change`${state}`; test('one', () => {}); });\nfunction change(strings, held) { held.at = 'b2'; }", "'b2'", "'d'", "one, reads state")]
    [InlineData("test.describe('g', () => { String(`${state}`, 'b2'); test('one', () => {}); });", "'b2'", "'d'", "one")]
    [InlineData("test.describe.each(cases)('g', (at) => { at.kind = 'b2'; test('one', () => {}); });", "'b2'", "'d'", "one, lists")]
    [InlineData("test.describe('g', () => { beforeEach(prepare(cases, 'b2')); test('one', () => {}); });\nfunction prepare(all, to) { all.push(to); }", "'b2'", "'d'", "one, lists")]
    [InlineData("test.describe('g', () => { const list = make2(); list.after(() => { mode = 'b2'; }); test('one', () => {}); });", "'b2'", "'d'", "one, reads")]
    [InlineData("test.describe('g', () => { test.beforeEach(() => { mode = 'b2'; }); test('one', () => {}); });", "'b2'", "'d'", "one")]
    [InlineData("test.describe('g', () => { beforeEach(set2); test('one', () => {}); });\nfunction set2() { mode = 'b2'; }", "'b2'", "'d'", "one")]
    [InlineData("test.describe('g', () => { let held = 'b2'; switch (count) { case 1: held = 'x'; break; default: mode = held; } test('one', () => {}); });", "'b2'", "'d'", "one, reads")]
    [InlineData("test.describe('g', () => { get().push('b2'); test('one', () => {}); });\nfunction get() { if (on) return count && cases; return []; }", "'b2'", "'d'", "one, lists")]
    [InlineData("test.describe('g', () => { set2 = () => {}; set2(); test('one', () => {}); });\nlet set2 = () => { mode = 'b2'; };", "set2 = () => {};", "", "one, reads")]
    [InlineData("test.describe('g', () => { set2 = far; set2(); test('one', () => {}); });\nlet set2 = () => { mode = 'b2'; };", "'far'", "'further'", "one, reads, gives")]
    [InlineData("test.describe('g', () => { let a = 'x'; let b = 'y'; while (on) { a = b; b = a; } /**/ mode = a + 1; test('one', () => {}); });", "/**/", "count = b + 1;", "one, counts")]
    public void WhatAValueGivenAtLoadIsMadeOf_RunsWhatReadsIt_AndNothingElse(string group, string from, string to, string runs)
    {
        var file = $$"""
            import { test, expect, beforeEach } from '@playwright/test';
            import { far } from './far';

            let mode = 'a';
            let count = 0;
            let on = true;
            const state = { at: 'a' };
            const cases = [];
            function make() { return 'b'; }
            function give(value) { mode = value; }

            {{group}}

            test('reads', () => { expect(mode).toBe('a'); });
            test('gives', () => { mode = 'c'; });
            test('counts', () => { expect(count).toBe(0); });
            test('reads state', () => { expect(state.at).toBe('a'); });
            test('lists', () => { expect(cases).toHaveLength(0); });
            test('reads none', () => {});

            """;
        const string Far = "export function far() { return 'far'; }\n";

        Assert.Equal(Names(runs), Chosen([("e2e/a.spec.ts", file), ("e2e/far.ts", Far)], from, to));
    }

    /// <summary>Markup hands on what its code gives, and so may what draws it change that.</summary>
    [Fact]
    public void WhatMarkupIsHandedAtLoad_MayBeChangedThere()
        => Assert.Equal(["lists", "one"], Chosen(
            [("e2e/a.spec.tsx", "import { test, expect } from '@playwright/test';\nconst cases = [];\ntest.describe('g', () => { render(<App items={cases} />, 'b2'); test('one', () => {}); });\ntest('lists', () => { expect(cases).toHaveLength(0); });\ntest('none', () => {});\n")],
            "'b2'",
            "'d'"));

    /// <summary>The same in Python, of a class's body.</summary>
    /// <param name="group">The class.</param>
    /// <param name="from">What changes.</param>
    /// <param name="to">What it changes to.</param>
    /// <param name="runs">The names of the tests chosen.</param>
    [Theory]
    [InlineData("class TestG:\n    mode['at'] = make()\n", "return 'b'", "return 'd'", "test_reads, test_gives")]
    [InlineData("class TestG:\n    if on:\n        mode['at'] = 'b'\n", "on = True", "on = False", "test_reads, test_gives")]
    [InlineData("class TestG:\n    if on:\n        pass\n    else:\n        mode['at'] = 'b'\n", "on = True", "on = False", "test_reads, test_gives")]
    [InlineData("class TestG:\n    for at in make():\n        mode['at'] = at\n", "return 'b'", "return 'd'", "test_reads, test_gives")]
    [InlineData("class TestG:\n    give(make())\n", "return 'b'", "return 'd'", "test_counts")]
    [InlineData("class TestG:\n    def test_one(self):\n        mode['at'] = make()\n", "return 'b'", "return 'd'", "test_one")]
    [InlineData("class TestG:\n    held = 'b'\n    mode['at'] = held\n", "held = 'b'", "held = 'd'", "test_reads, test_gives")]
    [InlineData("class TestG:\n    give(1)\n", "give(1)", "give(2)", "test_counts")]
    [InlineData("class TestG:\n    cases.append('x')\n", "append('x')", "append('y')", "test_lists")]
    [InlineData("class TestG:\n    label = 'x'\n    mode['at'] = 'b'\n", "label = 'x'", "label = 'y'", "test_reads")]
    [InlineData("class TestG:\n    held = 'b'\n    mode['at'] = f'x-{held}'\n", "held = 'b'", "held = 'd'", "test_reads, test_gives")]
    [InlineData("class TestG:\n    def own():\n        return 'b2'\n\n    mode['at'] = own()\n", "'b2'", "'d'", "test_reads, test_gives")]
    [InlineData("class TestG:\n    held: str = 'b'\n    mode['at'] = held\n", "held: str = 'b'", "held: str = 'd'", "test_reads, test_gives")]
    [InlineData("class TestG:\n    if on: mode['at'] = 'b'\n", "mode['at'] = 'b'", "mode['at'] = 'd'", "test_reads, test_gives")]
    [InlineData("class TestG:\n    if on:\n        cases.append({'at': 'x'})\n", "'x'", "'y'", "test_lists")]
    [InlineData("class TestG:\n    both(1)\n", "both(1)", "both(2)", "test_counts, test_lists")]
    [InlineData("class TestG:\n    cases.at(0).kind = 'b2'\n", "'b2'", "'d'", "test_lists")]
    [InlineData("class TestG:\n    held = cases\n    held.append('b2')\n", "'b2'", "'d'", "test_lists")]
    [InlineData("class TestG:\n    dict(*cases, at='b2')\n", "'b2'", "'d'", "test_lists")]
    [InlineData("class TestG:\n    for mode['at'] in ['b2']:\n        pass\n", "'b2'", "'d'", "test_reads, test_gives")]
    [InlineData("class TestG:\n    del cases['b2':]\n", "'b2'", "'d'", "test_lists")]
    [InlineData("class TestG:\n    loops('b2')\n", "'b2'", "'d'", "test_counts")]
    [InlineData("class Kept:\n    at = 'a'\n\n    def __init__(self, to):\n        Kept.at = to\n\n    @classmethod\n    def put(cls, to):\n        cls.at = to\n\n    @staticmethod\n    def read():\n        return Kept.at\n\n\nclass TestG:\n    Kept.at = 'b2'\n\n\ndef test_kept():\n    assert Kept.read() == 'a'\n", "'b2'", "'d'", "test_kept")]
    [InlineData("class Kept:\n    at = 'a'\n\n    def __init__(self, to):\n        Kept.at = to\n\n    @classmethod\n    def put(cls, to):\n        cls.at = to\n\n    @staticmethod\n    def read():\n        return Kept.at\n\n\nclass TestG:\n    Kept('b2')\n\n\ndef test_kept():\n    assert Kept.read() == 'a'\n", "'b2'", "'d'", "test_kept")]
    [InlineData("class Kept:\n    at = 'a'\n\n    def __init__(self, to):\n        Kept.at = to\n\n    @classmethod\n    def put(cls, to):\n        cls.at = to\n\n    @staticmethod\n    def read():\n        return Kept.at\n\n\nclass TestG:\n    Kept.put('b2')\n\n\ndef test_kept():\n    assert Kept.read() == 'a'\n", "'b2'", "'d'", "test_kept")]
    [InlineData("class TestG:\n    nests('b2')\n", "'b2'", "'d'", "test_counts")]
    [InlineData("class TestG:\n    if (held := cases):\n        held.append('b2')\n", "'b2'", "'d'", "test_lists")]
    [InlineData("class TestG:\n    match cases:\n        case [first]:\n            first.append('b2')\n", "'b2'", "'d'", "test_lists")]
    [InlineData("class TestG:\n    assert [at.append('b2') for at in cases]\n", "'b2'", "'d'", "test_lists")]
    [InlineData("class TestG:\n    for at in cases + []:\n        at['kind'] = 'b2'\n", "'b2'", "'d'", "test_lists")]
    [InlineData("class TestG:\n    held = mode | {}\n    held['inner']['at'] = 'b2'\n", "'b2'", "'d'", "test_reads, test_gives")]
    [InlineData("class TestG:\n    held = 'b2'\n    match on:\n        case True: held = 'x'\n        case _: mode['at'] = held\n", "'b2'", "'d'", "test_reads, test_gives")]
    [InlineData("class TestG:\n    label = mode['at'] + 'b2'\n", "'b2'", "'d'", "test_reads")]
    [InlineData("class TestG:\n    if cases == ['b2']:\n        pass\n", "'b2'", "'d'", "test_reads")]
    [InlineData("class TestG:\n    assert (count := 'b2')\n", "'b2'", "'d'", "test_reads")]
    [InlineData("class TestG:\n    assert (mode := make2('b2'))\n", "'b2'", "'d'", "test_reads")]
    [InlineData("def get():\n    if on: return count or cases\n    return []\n\n\nclass TestG:\n    get().append('b2')\n", "'b2'", "'d'", "test_lists, test_counts")]
    public void WhatAValueAPythonClassGivesIsMadeOf_RunsWhatReadsIt_AndNothingElse(string group, string from, string to, string runs)
    {
        const string Above = "mode = {'at': 'a'}\ncount = 0\non = True\ncases = []\n\n\ndef make():\n    return 'b'\n\n\ndef give(value):\n    global count\n    count = value\n\n\ndef both(value):\n    global count, cases\n    cases, count = [value], value\n\n\ndef loops(value):\n    global count\n    for count in [value]:\n        pass\n\n\ndef nests(value):\n    def inner():\n        global count\n        count = value\n    inner()\n\n\n";
        const string Below = "\n\ndef test_reads():\n    assert mode['at'] == 'a'\n\n\ndef test_counts():\n    assert count == 0\n\n\ndef test_lists():\n    assert not cases\n\n\ndef test_gives():\n    mode['at'] = 'c'\n\n\ndef test_none():\n    assert True\n";

        Assert.Equal(Names(runs), Chosen([("tests/test_a.py", Above + group + Below)], from, to));
    }

    /// <summary>The same in Pest, of a <c>describe</c>'s body and a static property.</summary>
    /// <param name="group">The group.</param>
    /// <param name="from">What changes.</param>
    /// <param name="to">What it changes to.</param>
    /// <param name="runs">The names of the tests chosen.</param>
    [Theory]
    [InlineData("describe('g', function () {\n  Mode::$at = make();\n  it('one', function () {});\n});", "return 'b'", "return 'd'", "it one, it reads")]
    [InlineData("describe('g', function () {\n  if (on()) {\n    Mode::$at = 'b';\n  }\n  it('one', function () {});\n});", "return true", "return false", "it one, it reads")]
    [InlineData("describe('g', function () {\n  foreach (make() as $at) {\n    Mode::$at = $at;\n  }\n  it('one', function () {});\n});", "return 'b'", "return 'd'", "it one, it reads")]
    [InlineData("describe('g', function () {\n  give(make());\n  it('one', function () {});\n});", "return 'b'", "return 'd'", "it one, it reads")]
    [InlineData("describe('g', function () {\n  [Mode::$at, Mode::$count] = make();\n  it('one', function () {});\n});", "return 'b'", "return 'd'", "it one, it reads, it counts")]
    [InlineData("describe('g', function () {\n  beforeEach(function () { Mode::$at = make(); });\n  it('one', function () {});\n});", "return 'b'", "return 'd'", "it one")]
    [InlineData("describe('g', function () {\n  $held = 'b';\n  Mode::$at = $held;\n  it('one', function () {});\n});", "$held = 'b'", "$held = 'd'", "it one, it reads")]
    [InlineData("describe('g', function () {\n  give('b');\n  it('one', function () {});\n});", "give('b')", "give('d')", "it one, it reads")]
    [InlineData("describe('g', function () {\n  $held = &Mode::$at;\n  $held = 'b';\n  it('one', function () {});\n});", "$held = 'b'", "$held = 'd'", "it one, it reads")]
    [InlineData("describe('g', function () {\n  array_push(Mode::$cases, 'x');\n  it('one', function () {});\n});", "'x'", "'y'", "it one, it lists")]
    [InlineData("describe('g', function () {\n  Mode::$cases[] = 'x';\n  it('one', function () {});\n});", "'x'", "'y'", "it one, it lists")]
    [InlineData("describe('g', function () {\n  $label = 'x';\n  Mode::$at = 'b';\n  it('one', function () {});\n});", "'x'", "'y'", "it one")]
    [InlineData("describe('g', function () {\n  $held = 'b';\n  Mode::$at = \"x-$held\";\n  it('one', function () {});\n});", "$held = 'b'", "$held = 'd'", "it one, it reads")]
    [InlineData("describe('g', function () {\n  $held = 'b';\n  Mode::$at = \"x-{$held}\";\n  it('one', function () {});\n});", "$held = 'b'", "$held = 'd'", "it one, it reads")]
    [InlineData("describe('g', function () {\n  $own = fn (): string => 'b2';\n  Mode::$at = $own();\n  it('one', function () {});\n});", "'b2'", "'d'", "it one, it reads")]
    [InlineData("describe('g', function () {\n  foreach (['k' => 'v'] as $key => $at) {\n    Mode::$at = $key;\n  }\n  it('one', function () {});\n});", "'k'", "'l'", "it one, it reads")]
    [InlineData("describe('g', function () {\n  foreach (Mode::$cases as &$at) {\n    $at = 'x';\n  }\n  it('one', function () {});\n});", "'x'", "'y'", "it one, it lists")]
    [InlineData("describe('g', function () {\n  $held = &Mode::$cases;\n  array_push($held, 'x');\n  it('one', function () {});\n});", "'x'", "'y'", "it one, it lists")]
    [InlineData("describe('g', function () {\n  $held = &Mode::$at;\n  $more = &$held;\n  $more .= 'b';\n  it('one', function () {});\n});", ".= 'b'", ".= 'd'", "it one, it reads")]
    [InlineData("describe('g', function () {\n  $held = &Mode::$at;\n  $held = &$other;\n  $held = 'b';\n  it('one', function () {});\n});", "$held = 'b'", "$held = 'd'", "it one, it reads")]
    [InlineData("describe('g', function () {\n  if (on('b2')) { $held = &Mode::$at; } $held = 'x';\n  it('one', function () {});\n});", "'b2'", "'d'", "it one, it reads")]
    [InlineData("describe('g', function () {\n  foreach ([1] as [Mode::$at => $x]) { }\n  $label = 'b2';\n  it('one', function () {});\n});", "'b2'", "'d'", "it one")]
    [InlineData("describe('g', function () {\n  $held = 'x' . Mode::$at . 'b2';\n  it('one', function () {});\n});", "'b2'", "'d'", "it one")]
    [InlineData("describe('g', function () {\n  Mode::$cases[0]->put('b2');\n  it('one', function () {});\n});", "'b2'", "'d'", "it one, it lists")]
    [InlineData("describe('g', function () {\n  Kept::put('b2');\n  it('one', function () {});\n});\nclass Kept { public static string $at = 'a'; public static function put($to) { self::$at = $to; } public static function read() { return static::$at; } }\nclass More extends Kept { public function __construct($to) { parent::$at = $to; } }\nit('kept', function () { expect(Kept::read())->toBe('a'); });", "'b2'", "'d'", "it one, it kept")]
    [InlineData("describe('g', function () {\n  More::$at = 'b2';\n  it('one', function () {});\n});\nclass Kept { public static string $at = 'a'; public static function put($to) { self::$at = $to; } public static function read() { return static::$at; } }\nclass More extends Kept { public function __construct($to) { parent::$at = $to; } }\nit('kept', function () { expect(Kept::read())->toBe('a'); });", "'b2'", "'d'", "it one, it kept")]
    [InlineData("describe('g', function () {\n  new More('b2');\n  it('one', function () {});\n});\nclass Kept { public static string $at = 'a'; public static function put($to) { self::$at = $to; } public static function read() { return static::$at; } }\nclass More extends Kept { public function __construct($to) { parent::$at = $to; } }\nit('kept', function () { expect(Kept::read())->toBe('a'); });", "'b2'", "'d'", "it one, it kept")]
    [InlineData("describe('g', function () {\n  if ($held = Mode::$cases) { $held->at = 'b2'; }\n  it('one', function () {});\n});", "'b2'", "'d'", "it one, it lists")]
    [InlineData("describe('g', function () {\n  $held = Mode::$cases + []; $held[0]->at = 'b2';\n  it('one', function () {});\n});", "'b2'", "'d'", "it one, it lists")]
    public void WhatAValueADescribeOfPestsGivesIsMadeOf_RunsWhatReadsIt_AndNothingElse(string group, string from, string to, string runs)
    {
        const string Above = "<?php\n\nclass Mode { public static string $at = 'a'; public static int $count = 0; public static array $cases = []; }\nfunction make() { return 'b'; }\nfunction on() { return true; }\nfunction give($value) { Mode::$at = $value; }\n\n";
        const string Below = "\n\nit('reads', function () { expect(Mode::$at)->toBe('a'); });\nit('counts', function () { expect(Mode::$count)->toBe(0); });\nit('lists', function () { expect(Mode::$cases)->toBe([]); });\nit('reads none', function () { expect(true)->toBeTrue(); });\n";

        Assert.Equal(Names(runs), Chosen([("tests/ATest.php", Above + group + Below)], from, to));
    }

    /// <summary>The same in Dart, of a group's body.</summary>
    /// <param name="group">The group.</param>
    /// <param name="from">What changes.</param>
    /// <param name="to">What it changes to.</param>
    /// <param name="runs">The names of the tests chosen.</param>
    [Theory]
    [InlineData("group('g', () {\n    mode = make();\n    test('one', () {});\n  });", "=> 'b'", "=> 'd'", "one, reads")]
    [InlineData("group('g', () {\n    if (on) {\n      mode = 'b';\n    }\n    test('one', () {});\n  });", "on = true", "on = false", "one, reads")]
    [InlineData("group('g', () {\n    for (final at in [make()]) {\n      mode = at;\n    }\n    test('one', () {});\n  });", "=> 'b'", "=> 'd'", "one, reads")]
    [InlineData("group('g', () {\n    give(make());\n    test('one', () {});\n  });", "=> 'b'", "=> 'd'", "one, reads")]
    [InlineData("group('g', () {\n    setUp(() { mode = make(); });\n    test('one', () {});\n  });", "=> 'b'", "=> 'd'", "one")]
    [InlineData("group('g', () {\n    final held = 'b';\n    mode = held;\n    test('one', () {});\n  });", "held = 'b'", "held = 'd'", "one, reads")]
    [InlineData("group('g', () {\n    give('b');\n    test('one', () {});\n  });", "give('b')", "give('d')", "one, reads")]
    [InlineData("group('g', () {\n    cases.add('x');\n    test('one', () {});\n  });", "'x'", "'y'", "one, lists")]
    [InlineData("group('g', () {\n    cases..add('x');\n    test('one', () {});\n  });", "'x'", "'y'", "one, lists")]
    [InlineData("group('g', () {\n    mode ??= 'b';\n    test('one', () {});\n  });", "??= 'b'", "??= 'd'", "one, reads")]
    [InlineData("group('g', () {\n    final label = 'x';\n    mode = 'b';\n    test('one', () {});\n  });", "'x'", "'y'", "one")]
    [InlineData("group('g', () {\n    final held = 'b';\n    mode = 'x-$held';\n    test('one', () {});\n  });", "held = 'b'", "held = 'd'", "one, reads")]
    [InlineData("group('g', () {\n    String own() => 'b2';\n    mode = own();\n    test('one', () {});\n  });", "'b2'", "'d'", "one, reads")]
    [InlineData("group('g', () {\n    String own() { return 'b2'; }\n    mode = own();\n    test('one', () {});\n  });", "'b2'", "'d'", "one, reads")]
    [InlineData("group('g', () {\n    if (on) cases.add('x');\n    test('one', () {});\n  });", "'x'", "'y'", "one, lists")]
    [InlineData("group('g', () {\n    cases..first = 'b2'..length = 1;\n    test('one', () {});\n  });", "'b2'", "'d'", "one, lists")]
    [InlineData("group('g', () {\n    final (kind: held) = (kind: 'b2'); mode = held;\n    test('one', () {});\n  });", "'b2'", "'d'", "one, reads")]
    [InlineData("group('g', () {\n    final (:held) = make2('b2'); mode = held;\n    test('one', () {});\n  });", "'b2'", "'d'", "one, reads")]
    [InlineData("group('g', () {\n    (cases as dynamic).first = 'b2';\n    test('one', () {});\n  });", "'b2'", "'d'", "one, lists")]
    [InlineData("group('g', () {\n    Kept.put('b2');\n    test('one', () {});\n  });", "'b2'", "'d'", "one, kept")]
    [InlineData("group('g', () {\n    Kept.at = 'b2';\n    test('one', () {});\n  });", "'b2'", "'d'", "one, kept")]
    [InlineData("group('g', () {\n    Kept('b2');\n    test('one', () {});\n  });", "'b2'", "'d'", "one, kept")]
    [InlineData("group('g', () {\n    setter = 'b2';\n    test('one', () {});\n  });", "'b2'", "'d'", "one, reads")]
    [InlineData("group('g', () {\n    if (cases case [final first, ...]) first.add('b2');\n    test('one', () {});\n  });", "'b2'", "'d'", "one, lists")]
    [InlineData("group('g', () {\n    switch (cases) { case [final first]: first.add('b2'); }\n    test('one', () {});\n  });", "'b2'", "'d'", "one, lists")]
    [InlineData("group('g', () {\n    for (final at in cases + []) { at.kind = 'b2'; }\n    test('one', () {});\n  });", "'b2'", "'d'", "one, lists")]
    [InlineData("group('g', () {\n    final label = mode! + 'b2';\n    test('one', () {});\n  });", "'b2'", "'d'", "one")]
    public void WhatAValueAGroupOfDartsGivesIsMadeOf_RunsWhatReadsIt_AndNothingElse(string group, string from, string to, string runs)
    {
        const string Above = "import 'package:test/test.dart';\n\nString? mode = 'a';\nbool on = true;\nList<String> cases = [];\nString make() => 'b';\nvoid give(String value) { mode = value; }\nset setter(String value) { mode = value; }\nclass Kept { static String at = 'a'; Kept(String to) { at = to; } static void put(String to) { at = to; } static String read() => at; }\n\nvoid main() {\n  ";
        const string Below = "\n  test('reads', () { expect(mode, 'a'); });\n  test('lists', () { expect(cases, isEmpty); });\n  test('kept', () { expect(Kept.at, 'a'); });\n  test('reads none', () {});\n}\n";

        Assert.Equal(Names(runs), Chosen([("test/a_test.dart", Above + group + Below)], from, to));
    }

    /// <summary>
    /// A test reads the variable whatever stands before it in what it calls: an object's brace or a function's gives nothing after it
    /// a value, and only what a function takes is its own.
    /// </summary>
    /// <param name="path">The file.</param>
    /// <param name="read">The test's code.</param>
    [Theory]
    [InlineData("e2e/a.spec.ts", "check({ a: 1 }, mode);")]
    [InlineData("e2e/a.spec.ts", "check(() => 1, mode);")]
    [InlineData("e2e/a.spec.ts", "check((at) => { return at; }, mode);")]
    [InlineData("e2e/a.spec.ts", "const { a = mode } = {};")]
    [InlineData("e2e/a.spec.ts", "check((at = mode) => at);")]
    [InlineData("e2e/a.spec.js", "check({ a: 1 }, mode);")]
    [InlineData("tests/ATest.php", "check(['a' => 1, 'b' => fn () => 1], Mode::$at);")]
    [InlineData("tests/ATest.php", "check(function ($at) { return 1; }, Mode::$at);")]
    [InlineData("test/a_test.dart", "check({'a': 1}, mode);")]
    [InlineData("test/a_test.dart", "check(() { return 1; }, mode);")]
    [InlineData("tests/test_a.py", "check({'a': 1}, mode['at'])")]
    [InlineData("tests/test_a.py", "check(lambda at: at, mode['at'])")]
    [InlineData("e2e/a.spec.ts", "check(mode).value = 'x';")]
    [InlineData("e2e/a.spec.ts", "check(1)[mode] = 'x';")]
    [InlineData("e2e/a.spec.ts", "const own = {}; own[check(mode, 1)] = 2;")]
    [InlineData("e2e/a.spec.ts", "const { [mode]: picked } = {};")]
    [InlineData("e2e/a.spec.ts", "let own = {}, x; [own[mode], x] = [1, 2];")]
    [InlineData("e2e/a.spec.ts", "let x; [check(mode).at, x] = [1, 2];")]
    [InlineData("e2e/a.spec.ts", "let x; ({ at: check(mode).at, x } = {});")]
    [InlineData("e2e/a.spec.ts", "for (check(mode).at of [1]) { }")]
    [InlineData("e2e/a.spec.js", "check(mode).value = 'x';")]
    [InlineData("tests/ATest.php", "check(Mode::$at)->value = 1;")]
    [InlineData("tests/ATest.php", "$own[check(Mode::$at, 1)] = 2;")]
    [InlineData("tests/ATest.php", "[$own[Mode::$at], $x] = [1, 2];")]
    [InlineData("test/a_test.dart", "check(mode, 1).value = 2;")]
    [InlineData("test/a_test.dart", "own[check(mode, 1)] = 2;")]
    [InlineData("tests/test_a.py", "check(mode['at']).value = 1")]
    [InlineData("tests/test_a.py", "own = {}\n    own[mode['at'], 0] = 1")]
    [InlineData("tests/test_a.py", "own = {}\n    own[mode['at']], x = 1, 2")]
    [InlineData("tests/test_a.py", "check(mode['at']).at, x = 1, 2")]
    public void WhatStandsPastAnObjectOrAFunction_IsRead(string path, string read)
    {
        var text = Path.GetExtension(path) switch
        {
            ".php" => $"<?php\n\nclass Mode {{ public static string $at = 'a'; }}\nfunction check(...$all) {{ }}\n\ndescribe('g', function () {{\n  Mode::$at = 'b';\n}});\n\nit('reads', function () {{ {read} }});\nit('none', function () {{ }});\n",
            ".dart" => $"import 'package:test/test.dart';\n\nString mode = 'a';\nvoid check(Object? a, Object? b) {{ }}\n\nvoid main() {{\n  group('g', () {{ mode = 'b'; }});\n  test('reads', () {{ {read} }});\n  test('none', () {{ }});\n}}\n",
            ".py" => $"mode = {{'at': 'a'}}\n\n\ndef check(*args):\n    pass\n\n\nclass TestG:\n    mode['at'] = 'b'\n\n\ndef test_reads():\n    {read}\n\n\ndef test_none():\n    pass\n",
            _ => $"import {{ test }} from '@playwright/test';\n\nlet mode = 'a';\nfunction check(...all) {{}}\ntest.describe('g', () => {{ mode = 'b'; }});\ntest('reads', () => {{ {read} }});\ntest('none', () => {{}});\n",
        };

        Assert.EndsWith("reads", Assert.Single(Chosen([(path, text)], "= 'b'", "= 'd'")), StringComparison.Ordinal);
    }

    /// <summary>
    /// What a name of a group's code binds to has a say in what the group makes, whichever file changes it: a member taken out of a type that has its base's then, a file that passes
    /// another file's function on, or another package's. A variable made of none of it is read by nothing chosen, and where the group says otherwise too it is the same.
    /// </summary>
    /// <param name="from">What changes, in one of the files.</param>
    /// <param name="to">What it changes to.</param>
    /// <param name="runs">The names of the tests chosen.</param>
    /// <param name="also">Whether the group's own code changes as well.</param>
    [Theory]
    [InlineData("size() { return 2; }", "", "one, reads, gives", false)]
    [InlineData("far } from './a'", "far } from './b'", "one, reads far, gives far", false)]
    [InlineData("out } from 'one'", "out } from 'two'", "one, reads out, gives out", false)]
    [InlineData("far } from './a'", "far } from './b'", "one, reads far, gives far, counts", true)]
    [InlineData("size() { return 2; }", "", "one, reads, gives, counts", true)]
    public void WhatANameOfAGroupBindsToOtherwise_RunsWhatReadsWhatItMakes(string from, string to, string runs, bool also)
    {
        const string Test = """
            import { test, expect } from '@playwright/test';
            import { Sub } from './lib';
            import { far, near, out } from './barrel';

            let held = 0;
            let heldFar = 0;
            let heldNear = 0;
            let heldOut = 0;
            let count = 0;

            test.describe('g', () => {
              held = new Sub().size();
              heldFar = far(1);
              heldNear = near(1);
              heldOut = out(1);
              count = 1;
              test('one', () => {});
            });

            test('reads', () => { expect(held).toBe(0); });
            test('gives', () => { held = 3; });
            test('reads far', () => { expect(heldFar).toBe(0); });
            test('gives far', () => { heldFar = 3; });
            test('reads near', () => { expect(heldNear).toBe(0); });
            test('reads out', () => { expect(heldOut).toBe(0); });
            test('gives out', () => { heldOut = 3; });
            test('counts', () => { expect(count).toBe(0); });
            test('reads none', () => {});

            """;
        (string Path, string Text)[] files =
        [
            ("e2e/a.spec.ts", Test),
            ("e2e/lib.ts", "export class Base { size() { return 1; } }\nexport class Sub extends Base { size() { return 2; } }\n"),
            ("e2e/barrel.ts", "export { far } from './a';\nexport { near } from './a';\nexport { out } from 'one';\n"),
            ("e2e/a.ts", "export function far(at) { return at; }\nexport function near(at) { return at; }\n"),
            ("e2e/b.ts", "export function far(at) { return at; }\n"),
        ];
        var before = AffectedTree.Of(files);
        var (path, text) = files.Single(file => file.Text.Contains(from, StringComparison.Ordinal));
        var after = before.With([(path, text.Replace(from, to, StringComparison.Ordinal)), .. also ? new[] { ("e2e/a.spec.ts", Test.Replace("count = 1;", "count = 2;", StringComparison.Ordinal)) } : []]);

        Assert.Equal(Names(runs), after.AffectedSince(before, [.. after.ChangesSince(before)]).Tests.Select(test => test.Listed.Name ?? test.Id).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// What a file runs as it is loaded may stop it from being loaded, which each of its tests meets alike: one of them runs where nothing else of the change chooses any, whatever
    /// a group of no test, a value nothing reads or a type's body does there, wherever what it calls is declared; and one that runs by the change already is enough.
    /// </summary>
    /// <param name="path">The file with the tests.</param>
    /// <param name="text">Its text.</param>
    /// <param name="from">What changes, in it or in the file beside it.</param>
    /// <param name="to">What it changes to.</param>
    /// <param name="runs">The names of the tests chosen.</param>
    [Theory]
    [InlineData("src/a.test.js", "import { far } from './far';\nlet kept;\ndescribe('g', () => { kept = 1; });\nit('one', () => {});\nit('two', () => {});\n", "kept = 1", "kept = 2", "one")]
    [InlineData("src/a.test.js", "import { far } from './far';\ndescribe('g', () => { far(); });\nit('one', () => {});\nit('two', () => {});\n", "'far'", "'further'", "one")]
    [InlineData("src/a.test.js", "import { far } from './far';\ndescribe('g', () => { far(); });\nit('one', () => {});\nit('two', () => {});\n", "describe('g', () => { far(); });", "", "one")]
    [InlineData("src/a.test.js", "import { far } from './far';\nconst kept = far();\nit('one', () => {});\nit('two', () => {});\n", "'far'", "'further'", "one")]
    [InlineData("src/a.test.js", "import { far } from './far';\nclass Kept { static at = far(); }\nit('one', () => {});\nit('two', () => {});\n", "'far'", "'further'", "one")]
    [InlineData("src/a.test.js", "import { far } from './far';\ndescribe('g', () => { far(); it('three', () => {}); });\nit('one', () => {});\nit('two', () => {});\n", "'far'", "'further'", "three")]
    [InlineData("src/a.test.js", "import { far } from './far';\nconst kept = () => far();\nit('one', () => {});\nit('two', () => {});\n", "'far'", "'further'", "")]
    [InlineData("src/a.test.js", "import { far } from './far';\ndescribe('g', () => { far(); });\nit.skip('one', () => {});\nit('two', () => {});\n", "'far'", "'further'", "two")]
    [InlineData("src/a.test.js", "import { far } from './far';\ndescribe('g', () => { far(); });\nit('one', () => { test.skip(on, 'why'); });\ndescribe.skip('h', () => { it('three', () => {}); });\nit('two', () => {});\n", "'far'", "'further'", "two")]
    [InlineData("src/a.test.js", "import { far } from './far';\ndescribe('g', () => { far(); });\nit.todo('one');\nit.skip('two', () => {});\n", "'far'", "'further'", "one")]
    [InlineData("tests/test_a.py", "import pytest\nfrom far import far\n\n\nclass Kept:\n    at = far()\n\n\n@pytest.mark.skipif(True, reason='x')\ndef test_one():\n    pass\n\n\n@pytest.mark.skip\nclass TestH:\n    def test_three(self):\n        pass\n\n\ndef test_two():\n    pass\n", "'far'", "'further'", "test_two")]
    [InlineData("test/a_test.dart", "import 'package:test/test.dart';\nimport 'far.dart';\n\nvoid main() {\n  group('g', () { far(); });\n  test('one', () {}, skip: true);\n  group('h', () { test('three', () {}); }, skip: 'why');\n  test('two', () {});\n}\n", "'far'", "'further'", "two")]
    [InlineData("tests/ATest.php", "<?php\n\ndescribe('g', function () { far(); });\nit('one', function () {})->skip();\ndescribe('h', function () { it('three', function () {}); })->skip();\nit('two', function () {});\n", "'far'", "'further'", "it two")]
    [InlineData("tests/test_a.py", "from far import far\n\n\nclass Kept:\n    at = far()\n\n\ndef test_one():\n    pass\n\n\ndef test_two():\n    pass\n", "'far'", "'further'", "test_one")]
    [InlineData("tests/test_a.py", "from far import far\n\n\nclass TestG:\n    far()\n\n\nclass TestH:\n    def test_one(self):\n        pass\n\n    def test_two(self):\n        pass\n", "'far'", "'further'", "test_one")]
    [InlineData("test/a_test.dart", "import 'package:test/test.dart';\nimport 'far.dart';\n\nvoid main() {\n  group('g', () { far(); });\n  test('one', () {});\n  test('two', () {});\n}\n", "'far'", "'further'", "one")]
    [InlineData("tests/ATest.php", "<?php\n\ndescribe('g', function () { far(); });\nit('one', function () {});\nit('two', function () {});\n", "'far'", "'further'", "it one")]
    public void WhatAFileRunsAsItIsLoaded_RunsOneOfItsTestsAtLeast(string path, string text, string from, string to, string runs)
    {
        (string Path, string Text) far = System.IO.Path.GetExtension(path) switch
        {
            ".py" => ("tests/far.py", "def far():\n    return 'far'\n"),
            ".dart" => ("test/far.dart", "String far() => 'far';\n"),
            ".php" => ("tests/far.php", "<?php\n\nfunction far() { return 'far'; }\n"),
            _ => ("src/far.js", "export function far() { return 'far'; }\n"),
        };

        Assert.Equal(Names(runs), Chosen([(path, text), far], from, to));
    }

    /// <summary>
    /// A test that only gives a variable a value runs by what a group gave it where giving it one may meet the one it had: in PHP and Python any, whose own code runs as nothing holds it any
    /// more, and of Dart's one that may be given one but once.
    /// </summary>
    /// <param name="path">The file with the tests.</param>
    /// <param name="text">Its text.</param>
    /// <param name="runs">The names of the tests chosen.</param>
    [Theory]
    [InlineData("src/a.test.js", "let mode = 1;\ndescribe('g', () => { mode = 5; it('one', () => {}); });\nit('gives', () => { mode = 3; });\n", "one")]
    [InlineData("test/a_test.dart", "import 'package:test/test.dart';\n\nint mode = 1;\n\nvoid main() {\n  group('g', () { mode = 5; test('one', () {}); });\n  test('gives', () { mode = 3; });\n}\n", "one")]
    [InlineData("test/a_test.dart", "import 'package:test/test.dart';\n\nlate final int mode;\n\nvoid main() {\n  group('g', () { mode = 5; test('one', () {}); });\n  test('gives', () { mode = 3; });\n}\n", "gives, one")]
    [InlineData("tests/test_a.py", "mode = 1\n\n\ndef give(to):\n    global mode\n    mode = to\n\n\nclass TestG:\n    give(5)\n\n    def test_one(self):\n        pass\n\n\ndef test_gives():\n    global mode\n    mode = 3\n", "test_gives, test_one")]
    [InlineData("tests/ATest.php", "<?php\n\nclass Mode { public static $at = 1; }\n\ndescribe('g', function () { Mode::$at = 5; it('one', function () {}); });\nit('gives', function () { Mode::$at = 3; });\n", "it gives, it one")]
    public void WhatOnlyGivesAVariableAValue_RunsWhereThatMeetsTheOneItHad(string path, string text, string runs)
        => Assert.Equal(Names(runs), Chosen(path, text, text.Replace("5", "6", StringComparison.Ordinal)));

    /// <summary>What a file's variables are made of is told by work that grows as the file does: many statements that give one a value, many that each read what the one before gave, many objects of one, many that may leave.</summary>
    /// <param name="line">One of the lines, with its number.</param>
    [Theory]
    [InlineData("cases.push('x#');")]
    [InlineData("cases.push({ name: 'x#', at: cases });")]
    [InlineData("if (on) { count += #; }")]
    [InlineData("let held# = count; count = held#;")]
    [InlineData("if (cases.length > #) return;")]
    [InlineData("else if (cases.length > #) { count = #; }")]
    [InlineData("{ a: # },")]
    [InlineData("mode = `${mode}-#`;")]
    public void TheWork_IsLinearInTheStatements(string line)
    {
        Assert.InRange(Steps(400), 1, 5 * Steps(100));

        long Steps(int lines)
        {
            var body = string.Join('\n', Enumerable.Range(0, lines).Select(at => line.Replace("#", $"{at}", StringComparison.Ordinal)));
            var file = $"import {{ test }} from '@playwright/test';\n\nlet mode = 'a';\nlet count = 0;\nlet on = true;\nconst cases = [];\ntest.describe('g', () => {{\n{(line[0] == '{' ? $"cases.push({body});" : line.StartsWith("else", StringComparison.Ordinal) ? $"if (on) {{ count = 1; }}\n{body}" : body)}\nmode = 'b';\n}});\ntest('reads', () => {{ String(cases); }});\n";
            FileExtract? extract = null;
            var steps = DssHarness.Core.Work.Counted(() => extract = new DssHarness.Core.Codebase.Languages.TypeScriptExtractor().Extract(new CodeFileInput("e2e/a.spec.ts", file)));

            Assert.Contains(extract!.Nodes, node => node.AtLoad is not null);
            return steps;
        }
    }

    /// <summary>
    /// Many variables made of the same code share the ways of it: twice as many of them, over twice as many statements, are twice the work
    /// and twice what the extract keeps, never four times - each made of the one before, all of the same conditions, all of the calls of one
    /// function, all given by one statement, each deeper than the one before.
    /// </summary>
    /// <param name="line">One of the group's lines, with its number, and that of the one before.</param>
    /// <param name="first">The line before them.</param>
    /// <param name="last">What ends each, after them all.</param>
    [Theory]
    [InlineData("v# = far(v@);", "", "")]
    [InlineData("if (far(#)) return; v# = 1;", "", "")]
    [InlineData("give(far(#), () => { v# = 1; });", "", "")]
    [InlineData("v# = far(#); all(v#);", "", "")]
    [InlineData("v#,", "[", "] = far(1);")]
    [InlineData("far(() => { v# = far(#);", "", "});")]
    [InlineData("{ at: far(#), of:", "v1 = far(1); v2 = ", "2 };")]
    [InlineData("give(far(#), () => {}),", "all([", "]);")]
    [InlineData("give#(far(#)),", "all([", "]);")]
    [InlineData("if (far(#)) { v# = held;", "let held = far(1);", "}")]
    public void WhatManyVariablesAreMadeOf_IsKeptOnce(string line, string first, string last)
    {
        var (few, many) = (Of(100), Of(200));

        Assert.InRange(many.Steps, 1, 5 * few.Steps / 2);
        Assert.InRange(many.Kept, 1, 5 * few.Kept / 2);

        (long Steps, int Kept) Of(int count)
        {
            var numbers = Enumerable.Range(1, count).ToList();
            var body = string.Join('\n', numbers.Select(at => line.Replace("#", $"{at}", StringComparison.Ordinal).Replace("@", $"{at - 1}", StringComparison.Ordinal)));
            var ends = last.StartsWith(']') ? last : string.Concat(numbers.Select(_ => last.Length == 0 ? "" : last + "\n"));
            ends = last.StartsWith('2') ? "2" + string.Concat(numbers.Select(_ => " }")) + ";" : ends;
            var file = $"import {{ test }} from '@playwright/test';\nimport {{ far }} from './far';\n\nlet v0 = 0;\n{string.Join('\n', numbers.Select(at => $"let v{at} = 0;"))}\nfunction all(to) {{ {string.Join(' ', numbers.Select(at => $"v{at} = to;"))} }}\nfunction give(to, run) {{ run(to); v1 = to; }}\n{string.Join('\n', numbers.Select(at => $"function give{at}(to) {{ v{at} = to; }}"))}\ntest.describe('g', () => {{\n{first}{body}\n{ends}\n}});\ntest('reads', () => {{ String(v1); }});\n";
            FileExtract? extract = null;
            var steps = DssHarness.Core.Work.Counted(() => extract = new DssHarness.Core.Codebase.Languages.TypeScriptExtractor().Extract(new CodeFileInput("e2e/a.spec.ts", file)));

            Assert.NotNull(extract!.Ways);
            return (steps, extract.References.Count + extract.Ways!.Sum(way => 1 + (way.To?.Count ?? 0) + (way.Variables?.Count ?? 0)) + extract.Nodes.Sum(node => node.AtLoad?.Count ?? 0));
        }
    }

    /// <summary>
    /// It is so where the language's own tool binds the file, whose references are made of what that says: a value made of another
    /// file's function moves with it, one another statement gives runs what reads it, and never what gives it one alone.
    /// </summary>
    /// <param name="name">The language, by its side (<see cref="OlderSide"/>).</param>
    /// <param name="made">Whether the function it is made of changes, else the statement.</param>
    [Theory]
    [InlineData("typescript", true)]
    [InlineData("typescript", false)]
    [InlineData("javascript", true)]
    [InlineData("javascript", false)]
    [InlineData("dart", true)]
    [InlineData("dart", false)]
    [InlineData("python", true)]
    [InlineData("python", false)]
    public async Task WhereTheLanguagesToolBindsTheFile_ItIsTheSame(string name, bool made)
    {
        var side = OlderSide.All.Single(side => side.Name == name);
        await side.NeedAsync();
        var (path, text) = name switch
        {
            "dart" => ("test/load_test.dart", "import 'package:shop/shop.dart';\nimport 'package:test/test.dart';\n\nint mode = 0;\n\nvoid main() {\n  group('g', () { mode = price(1); test('one', () {}); });\n  test('reads', () { expect(mode, 0); });\n  test('gives', () { mode = 3; });\n  test('none', () {});\n}\n"),
            "python" => ("test_load.py", "import shop\n\nmode = {'at': 0}\n\n\nclass TestG:\n    mode['at'] = shop.price(1)\n\n    def test_one(self):\n        assert True\n\n\ndef test_reads():\n    assert mode['at'] == 0\n\n\ndef test_none():\n    assert True\n"),
            _ => ($"src/load.test.{(name == "typescript" ? "ts" : "js")}", "import { area } from './area.js';\nlet mode = 0;\ndescribe('g', () => { mode = area(1); it('one', () => {}); });\nit('reads', () => { String(mode); });\nit('gives', () => { mode = 3; });\nit('none', () => {});\n"),
        };
        using var tree = await side.TreeAsync([.. side.Files, (path, text), .. name.EndsWith("script", StringComparison.Ordinal) ? new[] { ("src/groups.d.ts", "declare function describe(name: string, run: () => void): void;\n") } : []]);
        var changed = made ? side.Changed : path;
        var was = made ? side.Files.Single(file => file.Path == side.Changed).Text : text;
        tree.Write(changed, name switch
        {
            _ when !made => was.Replace("(1)", "(2)", StringComparison.Ordinal),
            "dart" => was.Replace("=> cents", "=> cents + 1", StringComparison.Ordinal),
            "python" => was.Replace("return cents", "return cents + 1", StringComparison.Ordinal),
            _ => was.Replace("side * side", "side + side", StringComparison.Ordinal),
        });

        var answer = (await OlderSideTests.AskAsync(tree, changed)).Answer;

        Assert.Empty(answer.Lacking);
        var chosen = answer.Tests.Where(reached => reached.Test.Path == path).Select(reached => reached.Test.Qualified[(reached.Test.Qualified.LastIndexOf('.') + 1)..].Trim('\'')).Order(StringComparer.Ordinal);
        Assert.Equal(name == "python" ? "test_one test_reads" : made ? "gives one reads" : "one reads", string.Join(' ', chosen));
    }

    /// <summary>What a name of a group's code binds to by another file moves what the group makes where the language's own tool binds it too, and the file with the tests stands as it was.</summary>
    /// <param name="name">The language, by its side (<see cref="OlderSide"/>).</param>
    [Theory]
    [InlineData("typescript")]
    [InlineData("javascript")]
    [InlineData("python")]
    public async Task WhereTheLanguagesToolBindsANameOtherwise_WhatReadsWhatItMakesRuns(string name)
    {
        var side = OlderSide.All.Single(side => side.Name == name);
        await side.NeedAsync();
        var extension = name == "typescript" ? "ts" : "js";
        (string Path, string Text)[] files = name switch
        {
            "python" =>
            [
                ("one.py", "def far(at: int) -> int:\n    return at\n"), ("two.py", "def far(at: int) -> int:\n    return at\n"), ("barrel.py", "from one import far as far\n"),
                ("test_load.py", "import barrel\n\nmode = {'at': 0}\n\n\nclass TestG:\n    mode['at'] = barrel.far(1)\n\n    def test_one(self):\n        assert True\n\n\ndef test_reads():\n    assert mode['at'] == 0\n\n\ndef test_none():\n    assert True\n"),
            ],
            _ =>
            [
                ($"src/one.{extension}", $"export function far(at{(extension == "ts" ? ": number" : "")}) {{ return at; }}\n"), ($"src/two.{extension}", $"export function far(at{(extension == "ts" ? ": number" : "")}) {{ return at; }}\n"),
                ($"src/barrel.{extension}", "export { far } from './one.js';\n"),
                ($"src/load.test.{extension}", "import { far } from './barrel.js';\nlet mode = 0;\ndescribe('g', () => { mode = far(1); it('one', () => {}); });\nit('reads', () => { String(mode); });\nit('none', () => {});\n"),
                ("src/groups.d.ts", "declare function describe(name: string, run: () => void): void;\n"),
            ],
        };
        using var tree = await side.TreeAsync([.. side.Files, .. files]);
        var (barrel, was) = files[2];
        tree.Write(barrel, was.Replace("one", "two", StringComparison.Ordinal));

        var answer = (await OlderSideTests.AskAsync(tree, barrel)).Answer;

        Assert.Empty(answer.Lacking);
        var chosen = answer.Tests.Where(reached => reached.Test.Path == files[3].Path).Select(reached => reached.Test.Qualified[(reached.Test.Qualified.LastIndexOf('.') + 1)..].Trim('\'')).Order(StringComparer.Ordinal);
        Assert.Equal(name == "python" ? "test_one test_reads" : "one reads", string.Join(' ', chosen));
    }

    /// <summary>The names of the tests chosen in <paramref name="files"/>, where the one place that says <paramref name="from"/> comes to say <paramref name="to"/>.</summary>
    private static IReadOnlyList<string> Chosen((string Path, string Text)[] files, string from, string to)
    {
        var (path, text) = Assert.Single(files, file => file.Text.Contains(from, StringComparison.Ordinal));
        Assert.Equal(text.IndexOf(from, StringComparison.Ordinal), text.LastIndexOf(from, StringComparison.Ordinal));
        var before = AffectedTree.Of(files);
        var after = before.With((path, text.Replace(from, to, StringComparison.Ordinal)));
        return [.. after.AffectedSince(before, [.. after.ChangesSince(before)]).Tests.Select(test => test.Listed.Name ?? test.Id).Order(StringComparer.Ordinal)];
    }

    /// <summary>The names of the tests of the file at <paramref name="path"/> chosen by its change from one text to the other, in order.</summary>
    private static IReadOnlyList<string> Chosen(string path, string was, string now)
    {
        var before = AffectedTree.Of((path, was));
        var after = before.With((path, now));
        return [.. after.AffectedSince(before, [.. after.ChangesSince(before)]).Tests.Select(test => test.Listed.Name ?? test.Id).Order(StringComparer.Ordinal)];
    }

    private static IReadOnlyList<string> Names(string runs) => [.. runs.Split(", ", StringSplitOptions.RemoveEmptyEntries).Order(StringComparer.Ordinal)];

    /// <summary>The path to a test that reads such a variable says by what.</summary>
    [Fact]
    public void WhyItRuns_IsSaid()
    {
        var before = AffectedTree.Of(("e2e/a.spec.ts", $"{Head}test.describe('g', () => {{ mode = 'b'; }});\n{Rest}"));
        var after = before.With(("e2e/a.spec.ts", $"{Head}{Rest}"));
        var affected = after.AffectedSince(before, [.. after.ChangesSince(before)]);

        Assert.Equal(
            ["typescript:e2e/a.spec.ts.'g' taken out", "e2e/a.spec.ts.'reads' reads a variable that loading the file leaves another value in, by what typescript:e2e/a.spec.ts.'g' did there or does"],
            AffectedTree.Said(affected.PathOf(Assert.Single(affected.Tests))));
    }
}
