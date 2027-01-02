import { test } from 'vitest';
import held from '../../held.cjs';

test('b runs alone', () => held.alone('b'));
