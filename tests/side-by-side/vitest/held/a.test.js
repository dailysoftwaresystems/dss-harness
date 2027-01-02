import { test } from 'vitest';
import held from '../../held.cjs';

test('a runs alone', () => held.alone('a'));
