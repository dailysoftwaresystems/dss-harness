<?php

use App\Cart;

it('holds an amount', function (int $amount) {
    expect($amount)->toBeGreaterThan(0);
})->with('amounts');

it('holds a pair', function (string $name, int $amount) {
    expect($name)->toBeString();
    expect($amount)->toBeGreaterThan(0);
})->with('pairs');

it('holds a named set', function (int $amount) {
    expect($amount)->toBeGreaterThan(0);
})->with('named');

it('holds a given set', function (string $name) {
    expect($name)->toBeString();
})->with([['x'], ['y']]);

it('repeats', function () {
    expect(true)->toBeTrue();
})->repeat(2);

it('depends on another', function () {
    expect(new Cart)->toBeInstanceOf(Cart::class);
})->depends('it adds');

it('is of a dataset by its chain', function (int $amount) {
    expect($amount)->toBeGreaterThan(0);
})->with([3, 4])->group('datasets');
