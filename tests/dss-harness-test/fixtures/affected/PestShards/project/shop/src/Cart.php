<?php

namespace App;

final class Cart
{
    private int $count = 0;

    public function add(int $amount): void
    {
        $this->count += $amount;
    }

    public function remove(): void
    {
        $this->count = 0;
    }

    public function count(): int
    {
        return $this->count;
    }
}
