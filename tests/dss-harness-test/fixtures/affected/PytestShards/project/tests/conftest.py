"""Fixtures and the two hooks that change what is collected, so that a listing shows their effect."""

import json
from pathlib import Path

import pytest

HERE = Path(__file__).parent


@pytest.fixture
def cart():
    return []


@pytest.fixture(params=[1, 2], ids=["one", "two"])
def amount(request):
    return request.param


def pytest_generate_tests(metafunc):
    if "made" in metafunc.fixturenames:
        metafunc.parametrize("made", ["a b", "x[1]", "caf\xe9"], ids=["with blank", "with brackets", "unicode"])


def pytest_collection_modifyitems(config, items):
    for item in items:
        if "slow" in item.keywords:
            item.add_marker(pytest.mark.skip(reason="not today"))


@pytest.fixture
def data(request):
    return json.loads((HERE / "data" / "amounts.json").read_text(encoding="utf-8"))
