<?php

use App\Cart;

it('adds', function () {
    $cart = new Cart;
    $cart->add(1);
    expect($cart->count())->toBe(1);
});

it('removes', function () {
    $cart = new Cart;
    $cart->add(2);
    $cart->remove();
    expect($cart->count())->toBe(0);
});

it('fails', function () {
    expect(1)->toBe(2);
});

it('skips', function () {
    expect(true)->toBeTrue();
})->skip('not today');

it('is a todo', function () {
    expect(true)->toBeFalse();
})->todo();

it('waits', function () {
    expect(true)->toBeTrue();
})->group('slow');

// What a filter reads as its own, in a description.
it('adds a/b (c) d.e f+ g* h? i|j $k ^l \\m [n]', function () {
    expect(true)->toBeTrue();
});

test('is the same by test()', function () {
    expect(true)->toBeTrue();
});

describe('cart', function () {
    it('holds', function () {
        expect(new Cart)->toBeInstanceOf(Cart::class);
    });

    describe('deeply', function () {
        it('holds too', function () {
            expect(true)->toBeTrue();
        });
    });
})->group('cart');
