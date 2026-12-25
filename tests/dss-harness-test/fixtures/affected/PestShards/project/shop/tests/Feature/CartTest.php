<?php

use App\Cart;

it('adds in a feature', function () {
    $cart = new Cart;
    $cart->add(1);
    expect($cart->count())->toBe(1);
});

it('multiplies', function () {
    expect(2 * 3)->toBe(6);
});
