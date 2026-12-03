const assert = require('node:assert/strict');

// Nested groups, a test and its aliases, hooks, an async test, a failing test.
describe('cart', function () {
  let cart;

  before(function () { cart = []; });
  beforeEach(function () { cart = []; });
  afterEach(function () { cart = []; });

  it('adds', function () { cart.push(1); assert.equal(cart.length, 1); });

  it('removes', function () { assert.equal(cart.length, 0); });

  context('when empty', function () {
    it('counts nothing', function () { assert.equal(cart.length, 0); });

    describe('deeply', function () {
      it('counts nothing', function () { assert.equal(cart.length, 0); });
    });
  });

  it('waits', async function () { await Promise.resolve(); assert.ok(true); });

  it('fails', function () { assert.equal(1, 2); });
});

// The same title under another group: the same test name, another full title.
describe('order', function () {
  it('adds', function () { assert.ok(true); });
});

// Titles with what a regular expression reads as its own.
describe('special (chars) [here] + * ? ^ $ | \\ /', function () {
  it('a.b|c (d) [e] f+ g* h? i$ j^ k\\l /m', function () { assert.ok(true); });
  it('adds', function () { assert.ok(true); });
  it('adds more', function () { assert.ok(true); });
  it('caf\u00e9 \u2713', function () { assert.ok(true); });
});
