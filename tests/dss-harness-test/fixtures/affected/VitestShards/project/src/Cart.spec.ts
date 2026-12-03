import { readFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';

import { Cart } from './cart';

describe('Cart', () => {
  it('adds', () => {
    const cart = new Cart();

    cart.add(1);

    expect(cart.total()).toBe(1);
  });

  it('the component names its button', () => {
    // The component's markup, read by its path: a change to the file alone reaches this test.
    const text = readFileSync(fileURLToPath(new URL('./Cart.vue', import.meta.url)), 'utf8');

    expect(text).toContain('<button');
  });
});
