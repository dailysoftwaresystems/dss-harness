import { test } from 'vitest';
import held from '../../held.cjs';

test('c runs alone', () => held.alone('c'));
