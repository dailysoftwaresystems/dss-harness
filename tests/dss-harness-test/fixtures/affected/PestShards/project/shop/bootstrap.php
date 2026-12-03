<?php

// The installed tree has no autoloader for a project beside it (Composer is never run here): load this project's
// code by hand, as PHPUnit's `bootstrap` is for. A test case class is none: Pest reads tests/Pest.php first.
require_once __DIR__ . '/src/Cart.php';
