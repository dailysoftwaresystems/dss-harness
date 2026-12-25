"""Tests in a directory that is not a package: discovery of a namespace package."""

import unittest


class WithoutInit(unittest.TestCase):
    def test_here(self):
        self.assertTrue(True)
