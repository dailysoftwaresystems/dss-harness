"""A package the tests import: code a change to reaches the tests that call it."""

import unittest


class Cart:
    def __init__(self):
        self.items = []

    def add(self, item):
        self.items.append(item)

    def total(self):
        return len(self.items)


class CartCase(unittest.TestCase):
    """A base another file's test class is built on: its methods are run by each."""
