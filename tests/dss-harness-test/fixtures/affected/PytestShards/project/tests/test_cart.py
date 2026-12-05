"""Tests of pytest 9.2.0: functions, classes, nested classes, parametrize in each form, unittest's classes, mixins."""

import unittest

import pytest

from shop.cart import Cart, CartCase


def add(a, b):
    return a + b


def test_adds():
    assert add(1, 2) == 3


async def test_waits():
    assert True


@pytest.mark.parametrize("value", [1, 2])
def test_value(value):
    assert value > 0


@pytest.mark.parametrize("value", ["a b", "x[1]", "a-b", "caf\xe9"])
def test_named_by_value(value):
    assert value


@pytest.mark.parametrize("value", [1, 2], ids=["first", "second"])
def test_named_by_ids(value):
    assert value > 0


@pytest.mark.parametrize("value", [pytest.param(1, id="one"), pytest.param(2, id="two")])
def test_named_by_param(value):
    assert value > 0


@pytest.mark.parametrize("x", [1, 2])
@pytest.mark.parametrize("y", ["a", "b"])
def test_stacked(x, y):
    assert x > 0 and y


@pytest.mark.parametrize("value", [pytest.param(1, id="a][b"), pytest.param(2, id="c,d")])
def test_ids_with_what_a_node_id_reads(value):
    assert value > 0


@pytest.mark.skip(reason="not today")
def test_skips():
    assert False


@pytest.mark.xfail
def test_expected_failure():
    assert False


@pytest.mark.slow
def test_slow():
    assert True


def test_fails():
    assert 1 == 2


def test_made(made):
    assert made


def test_amount(amount):
    assert amount > 0


def test_data(data):
    assert data


class TestCart:
    def test_total(self):
        assert Cart().total() == 0

    def test_built(self, cart):
        assert cart == []

    class Nested:
        def test_deep(self):
            assert True


class CartTest(unittest.TestCase):
    def testKept(self):
        self.assertTrue(True)


class Built(CartCase):
    def test_by_type(self):
        self.assertTrue(True)


class Mixin:
    def test_shared(self):
        self.assertTrue(True)


class WithMixin(Mixin, unittest.TestCase):
    pass
