const assert = require('node:assert/strict');
const { test, describe } = require('node:test');

// A subtest made while its parent runs: what the reporter says of nesting.
describe('order', () => {
  test('holds rows', async (t) => {
    for (const row of ['a|b', 'c & d']) {
      await t.test(row, () => {
        assert.ok(row.length > 0);
      });
    }
  });

  test('multiplies', () => {
    assert.equal(2 * 3, 6);
  });
});
