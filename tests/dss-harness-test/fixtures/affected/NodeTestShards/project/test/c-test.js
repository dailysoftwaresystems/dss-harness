const assert = require('node:assert/strict');
const { test } = require('node:test');

// A file another default pattern finds, with a bare test of its own name.
test('counts', () => {
  assert.equal([1, 2].length, 2);
});
