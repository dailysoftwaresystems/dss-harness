const held = require('../../held.cjs');

test('one runs', () => held.meets('one', 'two'), 90_000);
