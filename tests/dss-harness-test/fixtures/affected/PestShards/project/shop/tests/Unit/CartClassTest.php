<?php

namespace Tests\Unit;

use App\Cart;
use PHPUnit\Framework\Attributes\DataProvider;
use PHPUnit\Framework\TestCase;

final class CartClassTest extends TestCase
{
    public static function amounts(): array
    {
        return ['one' => [1], 'a|b (c)' => [2]];
    }

    #[DataProvider('amounts')]
    public function testAdds(int $amount): void
    {
        $cart = new Cart;
        $cart->add($amount);
        $this->assertGreaterThan(0, $cart->count());
    }

    public function testWaits(): void
    {
        $this->markTestSkipped('not today');
    }
}
