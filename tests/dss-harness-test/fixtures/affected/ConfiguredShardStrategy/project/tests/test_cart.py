"""Tests of unittest (Python 3.14.3): classes, nested classes, subtests, skips, expected failures, docstrings."""

import unittest

from shop.cart import Cart, CartCase


class CartTest(unittest.TestCase):
    """A test class with a docstring."""

    def testAdds(self):
        """A test with a docstring: the verbose line has two lines."""
        cart = Cart()
        cart.add(1)
        self.assertEqual(cart.total(), 1)

    def test_removes(self):
        cart = Cart()
        cart.add(1)
        cart.items.clear()
        self.assertEqual(cart.total(), 0)

    def test_subtests(self):
        for amount in (1, 2):
            with self.subTest(amount=amount):
                self.assertGreater(amount, 0)
        amount = 0
        with self.subTest(amount=amount):
            self.assertGreater(amount, 0)

    @unittest.skip("not today")
    def test_skips(self):
        self.fail("it ran")

    @unittest.skipIf(True, "never here")
    def test_skips_if(self):
        self.fail("it ran")

    @unittest.expectedFailure
    def test_expected_failure(self):
        self.assertEqual(1, 2)

    def test_fails(self):
        self.assertEqual(1, 2)

    def test_waits(self):
        self.assertTrue(True)


class Built(CartCase):
    def test_by_type(self):
        self.assertTrue(True)


class Nested(CartTest):
    """Built on the test class: every test of it again, under its own name."""

    def test_deep(self):
        self.assertTrue(True)
