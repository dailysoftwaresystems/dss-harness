import { test } from 'vitest';
import held from '../../held.cjs';

test('two runs', () => held.meets('two', 'one'), 90_000);
