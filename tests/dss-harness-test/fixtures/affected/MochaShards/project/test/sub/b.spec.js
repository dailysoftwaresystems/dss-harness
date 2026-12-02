const assert = require('node:assert/strict');

// Pending by name and at run time: what a dry run lists, and what it says of them.
describe('pending', function () {
  it('is pending by name', function () {
    // A title says nothing of pending: the test runs.
    assert.fail('it ran');
  });

  xit('is pending by xit', function () { assert.fail('it ran'); });

  it('skips itself', function () { this.skip(); assert.fail('it ran'); });

  it('multiplies', function () { assert.equal(2 * 3, 6); });
});

xdescribe('a pending group', function () {
  it('never runs', function () { assert.fail('it ran'); });
});

describe('rows', function () {
  for (const row of ['a|b', 'c & d']) {
    it('holds ' + row, function () { assert.ok(row.length > 0); });
  }
});
