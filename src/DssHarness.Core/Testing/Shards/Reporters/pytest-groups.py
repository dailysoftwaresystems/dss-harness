"""The plugin the harness gives pytest as it lists tests (-p dssharness_groups), because no listing of pytest's says
which tests pytest-xdist's groups keep in one process (@pytest.mark.xdist_group). It writes exactly one file, where
DSSHARNESS_REPORT names: a JSON object of each marked test's node id and its groups' names, read as pytest-xdist 3.8.0
reads them: the mark's first argument, else its name, else "default"."""
import json
import os


def pytest_collection_finish(session):
    groups = {}
    for item in session.items:
        named = [mark.args[0] if mark.args else mark.kwargs.get("name", "default") for mark in item.iter_markers("xdist_group")]
        if named:
            groups[item.nodeid] = [str(name) for name in named]
    with open(os.environ["DSSHARNESS_REPORT"], "w", encoding="utf-8") as out:
        json.dump(groups, out)
