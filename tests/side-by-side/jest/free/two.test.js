const held = require('../../held.cjs');

test('two runs', () => held.meets('two', 'one'), 90_000);
