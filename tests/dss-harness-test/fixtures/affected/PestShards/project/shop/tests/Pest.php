<?php

// No `uses()->extend(...)`: the installed tree has no autoloader for a project beside it, and Pest reads this file
// before PHPUnit's bootstrap, so a base test case of this project could not be found. Plain closures need none.

dataset('amounts', [1, 2]);

dataset('pairs', [['a', 1], ['b', 2]]);

dataset('named', ['first' => [1], 'a|b (c)' => [2]]);
