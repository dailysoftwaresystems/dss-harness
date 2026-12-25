"""Tests under a package of their own: the node id's path is the package's."""

from shop.cart import Cart


def test_adds():
    cart = Cart()
    cart.add(1)
    assert cart.total() == 1


class TestMore:
    def test_keeps(self):
        assert True
