"""Tests whose names are what an argument on the command line may read as its own."""

import unittest


class TestMore(unittest.TestCase):
    def testKeeps(self):
        self.assertTrue(True)


class Names(unittest.TestCase):
    def test_with_spaces_and_marks(self):
        self.assertTrue(True)
