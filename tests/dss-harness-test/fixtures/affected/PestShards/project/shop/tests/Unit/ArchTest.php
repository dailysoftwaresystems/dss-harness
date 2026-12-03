<?php

// An arch test: Pest's arch plugin runs it, where Pest's Composer plugin has registered its plugins, as it had where
// this project was measured.
arch('the cart is final')
    ->expect('App\Cart')
    ->toBeFinal();
