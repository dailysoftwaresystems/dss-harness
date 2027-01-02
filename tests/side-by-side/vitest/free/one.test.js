import { test } from 'vitest';
import held from '../../held.cjs';

test('one runs', () => held.meets('one', 'two'), 90_000);
