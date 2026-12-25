import assert from 'node:assert/strict';
import { describe, it } from 'node:test';

// Nested suites, hooks, an async test, a failing test, names with what a pattern reads as its own.
describe('cart', () => {
  it('adds', () => {
    assert.equal([1].length, 1);
  });

  it('removes', () => {
    assert.equal([].length, 0);
  });

  describe('when empty', () => {
    it('counts nothing', () => {
      assert.equal([].length, 0);
    });

    it('is pending by option', { skip: 'not today' }, () => {
      assert.fail('it ran');
    });

    it('is a todo', { todo: true }, () => {
      assert.fail('it ran');
    });
  });

  it('waits', async () => {
    await Promise.resolve();
    assert.ok(true);
  });

  it('fails', () => {
    assert.equal(1, 2);
  });

  it('skips itself', (context) => {
    context.skip();
    assert.fail('it ran');
  });
});

describe('special (chars) [here] + * ? ^ $ | \\ /', () => {
  it('a.b|c (d) [e] f+ g* h? i$ j^ k\\l /m', () => {
    assert.ok(true);
  });

  it('adds', () => {
    assert.ok(true);
  });

  it('caf\u00e9 \u2713', () => {
    assert.ok(true);
  });
});
